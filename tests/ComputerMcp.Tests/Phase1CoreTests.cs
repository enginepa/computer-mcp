using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.L1;
using ComputerMcp.Server;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase1CoreTests : IDisposable
{
    private readonly string _tempDir;

    public Phase1CoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ComputerMcpTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public async Task InitializeAndToolsListExposeUnified23Tools()
    {
        var server = new McpServer();
        var init = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "initialize",
            ["params"] = new JsonObject { ["protocolVersion"] = "2025-03-26" }
        });

        Assert.NotNull(init);
        Assert.Equal("computer-mcp", init!["result"]!["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Contains("L1", init["result"]!["instructions"]!.GetValue<string>());

        var list = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/list",
        });

        var tools = list!["result"]!["tools"]!.AsArray();
        var names = tools.Select(t => t!["name"]!.GetValue<string>()).ToHashSet();

        Assert.Equal(23, names.Count);
        Assert.Contains("run_cmd", names);
        Assert.Contains("dispatch_worker", names);
        Assert.Contains("get_screen_snapshot", names);
        Assert.DoesNotContain("get_ui_elements", names);
        Assert.DoesNotContain("mouse_move", names);
        Assert.DoesNotContain("get_screen_info", names);
    }

    [Fact]
    public void ReadFileHandlesUtf16LeAndNegativeTailWithLineNumbers()
    {
        string utf16Path = Path.Combine(_tempDir, "ps51.log");
        File.WriteAllText(utf16Path, "第一行\r\n第二行\r\n第三行\r\n第四行", Encoding.Unicode);

        var resJson = JsonSerializer.SerializeToNode(FileTools.ReadFile(utf16Path, offset: -2, lineNumbers: true))!.AsObject();
        Assert.StartsWith("utf-16le", resJson["encoding"]!.GetValue<string>());
        Assert.Equal(4, resJson["totalLines"]!.GetValue<int>());
        string content = resJson["content"]!.GetValue<string>();
        Assert.Contains("3 | 第三行", content);
        Assert.Contains("4 | 第四行", content);
    }

    [Fact]
    public async Task EditFileSupportsMultiHunkAtomicRollbackAndVerifyCmd()
    {
        string target = Path.Combine(_tempDir, "sample.txt");
        File.WriteAllText(target, "alpha\r\nbeta\r\ngamma\r\n", new UTF8Encoding(false));

        var jobMgr = new ProcessJobManager();

        // Atomic rollback when second hunk fails
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FileTools.EditFileAsync(
                target,
                [new FileEditHunk("alpha", "ALPHA"), new FileEditHunk("missing", "X")],
                verifyCmd: null,
                cwd: _tempDir,
                jobManager: jobMgr));
        Assert.Contains("alpha", File.ReadAllText(target));

        // Multi-hunk apply + verifyCmd
        var res = await FileTools.EditFileAsync(
            target,
            [new FileEditHunk("alpha", "ALPHA"), new FileEditHunk("gamma", "GAMMA")],
            verifyCmd: "echo verify-ok",
            cwd: _tempDir,
            jobManager: jobMgr);

        string updated = File.ReadAllText(target);
        Assert.Equal("ALPHA\r\nbeta\r\nGAMMA\r\n", updated);

        var node = JsonSerializer.SerializeToNode(res)!.AsObject();
        Assert.Equal(0, node["verifyResult"]!["ExitCode"]!.GetValue<int>());
        Assert.Contains("verify-ok", node["verifyResult"]!["Stdout"]!.GetValue<string>());
    }

    [Fact]
    public async Task RunCmdSupportsUtf8BashAndTimeoutToBackgroundJob()
    {
        var jobMgr = new ProcessJobManager();

        var fast = await jobMgr.RunAsync("echo '你好 ComputerMcp'", shell: "bash", cwd: _tempDir, timeoutMs: 10_000);
        Assert.Equal("completed", fast.Status);
        Assert.Equal(0, fast.ExitCode);
        Assert.Contains("你好 ComputerMcp", fast.Stdout);

        // Exceed short timeout -> auto transition to background jobId -> kill cleanly
        var slow = await jobMgr.RunAsync("ping -n 6 127.0.0.1", shell: "cmd", cwd: _tempDir, timeoutMs: 1000);
        Assert.Equal("running", slow.Status);
        Assert.False(string.IsNullOrWhiteSpace(slow.JobId));

        var killNode = JsonSerializer.SerializeToNode(jobMgr.KillJob(slow.JobId!))!.AsObject();
        Assert.True(killNode["killed"]!.GetValue<bool>());
    }

    [Fact]
    public async Task SearchToolsFindAndGrepRealFiles()
    {
        string sub = Path.Combine(_tempDir, "src");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "hello.cs"), "public class NeedleTarget { }\n");

        var grepNode = JsonSerializer.SerializeToNode(await SearchTools.GrepCodeAsync("NeedleTarget", _tempDir))!.AsObject();
        Assert.True(grepNode["count"]!.GetValue<int>() >= 1);

        var findNode = JsonSerializer.SerializeToNode(await SearchTools.FindFilesAsync(_tempDir, extension: "cs"))!.AsObject();
        Assert.True(findNode["count"]!.GetValue<int>() >= 1);
    }

    [Fact]
    public void SafetyGuardBlocksDestructiveCommandsAndSensitiveWorkerSpecs()
    {
        Assert.False(SafetyGuard.CheckCommand("git push origin main --force").Allowed);
        Assert.False(SafetyGuard.CheckCommand("git reset --hard HEAD~1").Allowed);
        Assert.False(SafetyGuard.CheckCommand("format C:").Allowed);
        Assert.True(SafetyGuard.CheckCommand("git status --short").Allowed);

        Assert.False(SafetyGuard.CheckWorkerSpec("do work", [".env"]).Allowed);
        string fakeKey = "sk-" + new string('9', 24);
        Assert.False(SafetyGuard.CheckWorkerSpec($"use key {fakeKey}", ["src/a.cs"]).Allowed);
        Assert.True(SafetyGuard.CheckWorkerSpec("implement helper", ["src/a.cs"]).Allowed);
    }

    [Fact]
    public void WorkspaceRulesInjectorDeduplicatesAndReinjectsOnChange()
    {
        string projDir = Path.Combine(_tempDir, "demo-repo");
        string skillDir = Path.Combine(projDir, ".agents", "skills", "demo-skill");
        Directory.CreateDirectory(skillDir);

        string agentsPath = Path.Combine(projDir, "AGENTS.md");
        File.WriteAllText(agentsPath, "# Demo Rules v1\nAlways run tests.");
        File.WriteAllText(Path.Combine(skillDir, "SKILL.md"),
            "---\nname: demo-skill\ndescription: Short demo summary\n---\n# SECRET_BODY_SHOULD_NOT_INJECT");

        var injector = new WorkspaceRulesInjector();
        string? first = injector.CollectNewRulesForPath("sess-1", projDir);
        Assert.NotNull(first);
        Assert.Contains("Demo Rules v1", first!);
        Assert.Contains("demo-skill: Short demo summary", first);
        Assert.DoesNotContain("SECRET_BODY_SHOULD_NOT_INJECT", first);

        // Second call in same session returns null
        Assert.Null(injector.CollectNewRulesForPath("sess-1", projDir));

        // After modifying AGENTS.md, only updated rule is re-injected
        File.WriteAllText(agentsPath, "# Demo Rules v2\nUpdated rule.");
        string? third = injector.CollectNewRulesForPath("sess-1", projDir);
        Assert.NotNull(third);
        Assert.Contains("Demo Rules v2", third!);
    }

    [Fact]
    public void AuditLoggerWritesPulseDeskCompatibleRedactedJsonl()
    {
        string logPath = Path.Combine(_tempDir, "audit.jsonl");
        var logger = new AuditLogger(logPath, serverId: "computer-mcp", origin: "remote");

        var args = new JsonObject
        {
            ["command"] = "git status",
            ["token"] = "super-secret-token",
            ["image"] = "base64://AAAA",
        };
        logger.LogStart("run_cmd", args, "L1_CLI");
        logger.LogDone("run_cmd", args, elapsedMs: 12, ok: true, tier: "L1_CLI");

        string[] lines = File.ReadAllLines(logPath, Encoding.UTF8);
        Assert.Equal(2, lines.Length);

        var startObj = JsonNode.Parse(lines[0])!.AsObject();
        var doneObj = JsonNode.Parse(lines[1])!.AsObject();

        Assert.Equal("start", startObj["phase"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", startObj["arguments"]!["token"]!.GetValue<string>());
        Assert.Equal("[REDACTED_BASE64]", startObj["arguments"]!["image"]!.GetValue<string>());
        Assert.Equal("done", doneObj["phase"]!.GetValue<string>());
        Assert.Equal(12, doneObj["elapsedMs"]!.GetValue<long>());
        Assert.True(doneObj["ok"]!.GetValue<bool>());
    }

    [Fact]
    public void WorkerOutOfScopeDetectionWorks()
    {
        string gitStatus = " M src/App.cs\n?? .local/notes.md\nA  tests/AppTests.cs\n";
        var changed = WorkerTools.ParseGitStatusPaths(gitStatus);
        var outOfScope = WorkerTools.ComputeOutOfScopeFiles(changed, ["src/", "tests/AppTests.cs"]);

        Assert.Single(outOfScope);
        Assert.Equal(".local/notes.md", outOfScope[0]);
    }
}
