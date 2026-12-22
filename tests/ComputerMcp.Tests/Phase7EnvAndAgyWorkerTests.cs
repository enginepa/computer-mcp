using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.L1;
using ComputerMcp.Server;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase7EnvAndAgyWorkerTests
{
    private static EnvironmentProbe CreateSampleProbe() => new(() =>
    {
        var shells = new List<ShellProbeEntry>
        {
            new("bash", "Git Bash", true, "git-bash", "5.2"),
            new("pwsh", "PowerShell 7", true, "pwsh", "7.5"),
            new("cmd", "CMD", true, "cmd", "system"),
            new("direct", "Direct", true, null, "builtin"),
        };
        var runtimes = new List<ShellProbeEntry>
        {
            new("python", "Python", true, "python", "3.12"),
            new("node", "Node.js", true, "node", "22.0"),
        };
        var clis = new List<CliProbeEntry>
        {
            new("git", true, "git", "2.48"),
            new("agy", true, "agy", "1.0", IsWorkerPool: true),
            new("dsh", true, "dsh", "1.0", IsWorkerPool: true),
        };
        var pools = new List<string> { "dsh-1214", "dsh", "agy" };
        var tools = new List<ToolProbeEntry>
        {
            new("rg", true, "rg", "14.1", "fallback", "scoop install ripgrep", "winget install BurntSushi.ripgrep.MSVC"),
        };
        string os = "Win11-x64";
        string summary = EnvironmentProbe.BuildCompactSummary(shells, runtimes, clis, pools, tools, os, "bash", "python");
        return new EnvironmentReport(DateTimeOffset.UtcNow, shells, runtimes, clis, pools, tools, summary, os);
    });

    [Theory]
    [InlineData(10, 0, 26100, Architecture.X64, "Win11-x64")]
    [InlineData(10, 0, 22000, Architecture.Arm64, "Win11-arm64")]
    [InlineData(10, 0, 19045, Architecture.X64, "Win10-x64")]
    [InlineData(6, 3, 9600, Architecture.X86, "Win6.3-x86")]
    public void DetectOsSummary_FormatsVersionAndArchitectureDynamically(int major, int minor, int build, Architecture arch, string expected)
    {
        string actual = EnvironmentProbe.DetectOsSummary(new Version(major, minor, build), arch);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ResolveAgyPath_PrefersPathThenFallsBackToLocalAppData()
    {
        string expectedFallback = Path.Combine(@"C:\MockLocalAppData", "agy", "bin", "agy.exe");

        // 1. PATH match wins over fallback
        string? fromPath = EnvironmentProbe.ResolveAgyPath(
            findOnPath: name => name == "agy.exe" ? @"C:\Tools\agy.exe" : null,
            localAppData: @"C:\MockLocalAppData",
            fileExists: _ => true);
        Assert.Equal(@"C:\Tools\agy.exe", fromPath);

        // 2. Fallback to %LOCALAPPDATA%\agy\bin\agy.exe when missing from PATH
        string? fromFallback = EnvironmentProbe.ResolveAgyPath(
            findOnPath: _ => null,
            localAppData: @"C:\MockLocalAppData",
            fileExists: p => string.Equals(p, expectedFallback, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(expectedFallback, fromFallback);

        // 3. Returns null when neither exists
        string? missing = EnvironmentProbe.ResolveAgyPath(
            findOnPath: _ => null,
            localAppData: @"C:\MockLocalAppData",
            fileExists: _ => false);
        Assert.Null(missing);
    }

    [Fact]
    public void EnvironmentProbe_CompactSummaryAndShortHintReflectRuntimeSettings()
    {
        var probe = CreateSampleProbe();
        var settings = new RuntimeSettings(persistPath: null, persistOnChange: false);

        Assert.Equal("Win11-x64", probe.OsSummary);

        string s1 = probe.BuildCompactSummary(settings);
        Assert.Equal("Env[os:Win11-x64|sh:bash*(pwsh/cmd/direct)|script:python*(node)|cli:git|workers:dsh-1214/dsh/agy|tools:rg]", s1);
        Assert.Equal("Win11-x64; default sh=bash, script=python", probe.BuildShortRuntimeHint(settings));

        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            DefaultShell = "pwsh",
            PreferredScriptRuntime = "node",
        });

        string s2 = probe.BuildCompactSummary(settings);
        Assert.Equal("Env[os:Win11-x64|sh:pwsh*(bash/cmd/direct)|script:node*(python)|cli:git|workers:dsh-1214/dsh/agy|tools:rg]", s2);
        Assert.Equal("Win11-x64; default sh=pwsh, script=node", probe.BuildShortRuntimeHint(settings));
    }

    [Fact]
    public async Task McpServer_InjectsDynamicRuntimeHintsIntoInitializeAndRunCmdWithinTokenBudget()
    {
        var probe = CreateSampleProbe();
        var settings = new RuntimeSettings(persistPath: null, persistOnChange: false);
        var server = new McpServer(envProbe: probe, settings: settings);

        // Initial default (bash / python)
        var init1 = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "initialize",
            ["params"] = new JsonObject { ["protocolVersion"] = "2025-03-26" },
        });
        string instr1 = init1!["result"]!["instructions"]!.GetValue<string>();
        Assert.Contains("os:Win11-x64", instr1);
        Assert.Contains("sh:bash*(pwsh/cmd/direct)|script:python*(node)", instr1);
        Assert.Contains("workers:dsh-1214/dsh/agy", instr1);

        var list1 = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/list",
        });
        JsonArray tools1 = list1!["result"]!["tools"]!.AsArray();
        JsonObject runCmd1 = tools1.First(t => t!["name"]!.GetValue<string>() == "run_cmd")!.AsObject();
        Assert.Contains("[Win11-x64; default sh=bash, script=python]", runCmd1["description"]!.GetValue<string>());

        JsonObject workerDef = tools1.First(t => t!["name"]!.GetValue<string>() == "dispatch_worker")!.AsObject();
        var channels = workerDef["inputSchema"]!["properties"]!["channel"]!["enum"]!.AsArray()
            .Select(n => n!.GetValue<string>())
            .ToList();
        Assert.Contains("agy", channels);
        Assert.NotNull(workerDef["inputSchema"]!["properties"]!["model"]);
        Assert.NotNull(workerDef["inputSchema"]!["properties"]!["resumeSessionId"]);
        Assert.NotNull(workerDef["inputSchema"]!["properties"]!["background"]);
        Assert.Equal("boolean", workerDef["inputSchema"]!["properties"]!["background"]!["type"]!.GetValue<string>());

        var report = TokenEstimator.AnalyzeToolSchemas(tools1);
        Assert.True(report.TotalEstimatedTokens < 5200,
            $"Expected TotalEstimatedTokens < 5200, got {report.TotalEstimatedTokens} ({report.TotalBytes} bytes)");

        // Hot-switch shell & script runtime
        settings.ApplyPatch(new RuntimeSettingsPatch { DefaultShell = "cmd", PreferredScriptRuntime = "node" });

        var init2 = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 3,
            ["method"] = "initialize",
            ["params"] = new JsonObject { ["protocolVersion"] = "2025-03-26" },
        });
        string instr2 = init2!["result"]!["instructions"]!.GetValue<string>();
        Assert.Contains("sh:cmd*(bash/pwsh/direct)|script:node*(python)", instr2);

        var list2 = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 4,
            ["method"] = "tools/list",
        });
        JsonObject runCmd2 = list2!["result"]!["tools"]!.AsArray()
            .First(t => t!["name"]!.GetValue<string>() == "run_cmd")!.AsObject();
        Assert.Contains("[Win11-x64; default sh=cmd, script=node]", runCmd2["description"]!.GetValue<string>());
    }

    [Fact]
    public void BuildAgyInvocation_HandlesDefaultCustomModelEnvResumeAndProxyPreservation()
    {
        string? prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_AGY_MODEL");
        try
        {
            // Default model when env is unset
            Environment.SetEnvironmentVariable("COMPUTER_MCP_AGY_MODEL", null);
            var (cmdDefault, envDefault, avail1, skip1) = WorkerTools.BuildAgyInvocation(
                prompt: "Do task",
                agyExePath: "agy");
            Assert.True(avail1);
            Assert.Null(skip1);
            Assert.Empty(envDefault); // must NOT clear proxy vars
            Assert.Equal("agy --model gemini-helium-high --mode auto --dangerously-skip-permissions --output-format json -p \"Do task\"", cmdDefault);

            // Env override when explicit model is omitted
            Environment.SetEnvironmentVariable("COMPUTER_MCP_AGY_MODEL", "gemini-2.5-pro");
            var (cmdEnv, _, _, _) = WorkerTools.BuildAgyInvocation(
                prompt: "Do task",
                agyExePath: @"C:\Local User\agy\bin\agy.exe");
            Assert.Equal("\"C:\\Local User\\agy\\bin\\agy.exe\" --model gemini-2.5-pro --mode auto --dangerously-skip-permissions --output-format json -p \"Do task\"", cmdEnv);

            // Explicit model + valid resumeSessionId override env
            var (cmdResume, _, _, _) = WorkerTools.BuildAgyInvocation(
                prompt: "Follow up",
                model: "gemini-helium-medium",
                resumeSessionId: "bbe7ccaa-4c25-4da5-99cf-630ecdae14d3",
                agyExePath: "agy");
            Assert.Equal("agy --model gemini-helium-medium --mode auto --dangerously-skip-permissions --output-format json --resume bbe7ccaa-4c25-4da5-99cf-630ecdae14d3 -p \"Follow up\"", cmdResume);

            // Blank resumeSessionId omits --resume
            var (cmdBlank, _, _, _) = WorkerTools.BuildAgyInvocation(
                prompt: "Fresh",
                model: "gemini-helium-high",
                resumeSessionId: "   ",
                agyExePath: "agy");
            Assert.DoesNotContain("--resume", cmdBlank);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_AGY_MODEL", prevEnv);
        }
    }

    [Theory]
    [InlineData("abc def")]
    [InlineData("abc;whoami")]
    [InlineData("abc&&echo pwn")]
    [InlineData("abc|cat")]
    [InlineData("abc\"quote")]
    [InlineData("abc`id`")]
    [InlineData("abc\nnew")]
    public void BuildAgyInvocation_RejectsUnsafeResumeSessionId(string badId)
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            WorkerTools.BuildAgyInvocation("prompt", resumeSessionId: badId, agyExePath: "agy"));
        Assert.Contains("resumeSessionId", ex.Message);
    }

    [Fact]
    public void BuildAgyInvocation_RejectsUnsafeModelName()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            WorkerTools.BuildAgyInvocation("prompt", model: "gemini;whoami", agyExePath: "agy"));
        Assert.Contains("model", ex.Message);
    }

    [Fact]
    public void TryParseAgyJsonOutput_ParsesLastValidJsonLineAndIgnoresNoise()
    {
        string stdout = string.Join("\r\n", [
            "INFO: initializing agy worker",
            "{not valid json}",
            """{"unrelated":"line"}""",
            """{"conversation_id":"old-id","status":"failed","duration_seconds":1.2,"num_turns":1}""",
            """{"conversation_id":"conv-1234-abcd","status":"completed","duration_seconds":18.75,"num_turns":4,"usage":{"input_tokens":12000,"output_tokens":850,"thinking_tokens":340,"cache_read_tokens":9500,"total_tokens":13190}}""",
            "",
            "   ",
        ]);

        AgyRunMetadata? meta = WorkerTools.TryParseAgyJsonOutput(stdout);
        Assert.NotNull(meta);
        Assert.Equal("conv-1234-abcd", meta!.ConversationId);
        Assert.Equal("completed", meta.Status);
        Assert.Equal(18.75, meta.DurationSeconds);
        Assert.Equal(4, meta.NumTurns);
        Assert.NotNull(meta.Usage);
        Assert.Equal(12000, meta.Usage!.InputTokens);
        Assert.Equal(850, meta.Usage.OutputTokens);
        Assert.Equal(340, meta.Usage.ThinkingTokens);
        Assert.Equal(9500, meta.Usage.CacheReadTokens);
        Assert.Equal(13190, meta.Usage.TotalTokens);

        Assert.Null(WorkerTools.TryParseAgyJsonOutput(""));
        Assert.Null(WorkerTools.TryParseAgyJsonOutput("plain log output without json"));
        Assert.Null(WorkerTools.TryParseAgyJsonOutput("""{"foo":"bar"}"""));
    }

    [Fact]
    public async Task DispatchWorker_BackgroundTrueReturnsRunningImmediatelyAndReleasesBindingLease()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-bg-{Guid.NewGuid():N}");
        string binDir = Path.Combine(tempRoot, "bin");
        Directory.CreateDirectory(binDir);
        string fakeClaude = Path.Combine(binDir, "claude.cmd");
        File.WriteAllText(fakeClaude, "@echo off\r\necho worker-bg-started\r\nping -n 8 127.0.0.1 >nul\r\n");

        string? prevPath = Environment.GetEnvironmentVariable("PATH");
        string? prevTemp = Environment.GetEnvironmentVariable("COMPUTER_MCP_TEMP_DIR");
        var jobManager = new ProcessJobManager();
        var bindingStore = new WorkerBindingStore(Path.Combine(tempRoot, "bindings.json"));
        var server = new McpServer(jobManager: jobManager, workerBindings: bindingStore);
        var createdJobs = new List<string>();
        var createdSpecs = new List<string>();

        try
        {
            Environment.SetEnvironmentVariable("PATH", $"{binDir}{Path.PathSeparator}{prevPath}");
            Environment.SetEnvironmentVariable("COMPUTER_MCP_TEMP_DIR", tempRoot);

            Assert.Equal(12_000, WorkerTools.DefaultTimeoutMs);
            Assert.Equal(15_000, ProcessJobManager.DefaultTimeoutMs);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var resp1 = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 10,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "dispatch_worker",
                    ["arguments"] = new JsonObject
                    {
                        ["workdir"] = tempRoot,
                        ["taskSpec"] = "background smoke task",
                        ["allowedPaths"] = new JsonArray("README.md"),
                        ["channel"] = "claude",
                        ["binding"] = "bg-lease-check",
                        ["background"] = true,
                    },
                },
            });
            sw.Stop();

            Assert.NotNull(resp1);
            Assert.Null(resp1!["result"]?["isError"]);
            string payloadText = resp1["result"]!["content"]!
                .AsArray()
                .Select(c => c!["text"]!.GetValue<string>())
                .First(t => t.Contains("\"jobId\"", StringComparison.Ordinal));
            var payload = JsonNode.Parse(payloadText)!.AsObject();

            Assert.Equal("running", payload["status"]!.GetValue<string>());
            Assert.Equal("claude", payload["channelUsed"]!.GetValue<string>());
            string jobId1 = payload["jobId"]!.GetValue<string>();
            string specFile1 = payload["specFile"]!.GetValue<string>();
            createdJobs.Add(jobId1);
            createdSpecs.Add(specFile1);

            Assert.False(string.IsNullOrWhiteSpace(jobId1));
            Assert.True(File.Exists(specFile1));
            Assert.Equal("bg-lease-check", payload["binding"]!["alias"]!.GetValue<string>());
            Assert.NotNull(payload["stdoutTail"]);
            Assert.NotNull(payload["stderrTail"]);
            Assert.False(string.IsNullOrWhiteSpace(payload["note"]!.GetValue<string>()));
            Assert.True(sw.ElapsedMilliseconds < 5_000, $"Expected immediate return, took {sw.ElapsedMilliseconds}ms");

            // Lease must be released after returning running handle so the alias is not permanently locked
            var resp2 = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 11,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "dispatch_worker",
                    ["arguments"] = new JsonObject
                    {
                        ["workdir"] = tempRoot,
                        ["taskSpec"] = "second background call reusing alias",
                        ["allowedPaths"] = new JsonArray("README.md"),
                        ["channel"] = "claude",
                        ["binding"] = "bg-lease-check",
                        ["background"] = true,
                    },
                },
            });
            Assert.Null(resp2!["result"]?["isError"]);
            var payload2 = JsonNode.Parse(resp2["result"]!["content"]!
                .AsArray()
                .Select(c => c!["text"]!.GetValue<string>())
                .First(t => t.Contains("\"jobId\"", StringComparison.Ordinal)))!.AsObject();
            Assert.Equal("running", payload2["status"]!.GetValue<string>());
            createdJobs.Add(payload2["jobId"]!.GetValue<string>());
            createdSpecs.Add(payload2["specFile"]!.GetValue<string>());
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", prevPath);
            Environment.SetEnvironmentVariable("COMPUTER_MCP_TEMP_DIR", prevTemp);
            foreach (string id in createdJobs)
            {
                try { jobManager.KillJob(id); } catch { }
            }
            foreach (string spec in createdSpecs)
            {
                try { if (File.Exists(spec)) File.Delete(spec); } catch { }
            }
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task DispatchWorker_RejectsUnknownChannelAndMentionsAgy()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
                WorkerTools.DispatchWorkerAsync(
                    workdir: tempDir,
                    taskSpec: "update README.md",
                    allowedPaths: ["README.md"],
                    verifyCmd: null,
                    channel: "invalid-channel",
                    timeoutMs: 1000,
                    jobManager: new ProcessJobManager()));
            Assert.Contains("agy", ex.Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task DispatchWorker_DefaultTimeoutIs12s_AndBackgroundReturnsRunningWithReleasedBinding()
    {
        Assert.Equal(12_000, WorkerTools.DefaultTimeoutMs);

        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-bg-{Guid.NewGuid():N}");
        string storePath = Path.Combine(tempDir, "bindings.json");
        Directory.CreateDirectory(tempDir);
        var jobMgr = new ProcessJobManager();
        var store = new WorkerBindingStore(storePath);
        string? jobId = null;

        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            object result = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "background test task",
                allowedPaths: ["README.md"],
                verifyCmd: null,
                channel: "agy",
                timeoutMs: WorkerTools.DefaultTimeoutMs,
                jobManager: jobMgr,
                model: "gemini-helium-high",
                resumeSessionId: null,
                binding: "bg-alias",
                bindingStore: store,
                bindingSettings: null,
                verifyCmdApproved: false,
                background: true,
                invocationBuilder: (_, _, _, _) => ("ping -n 6 127.0.0.1", new Dictionary<string, string>(), true, null));
            sw.Stop();

            var node = System.Text.Json.JsonSerializer.SerializeToNode(result)!.AsObject();
            Assert.Equal("running", node["status"]!.GetValue<string>());
            Assert.Equal("agy", node["channelUsed"]!.GetValue<string>());
            jobId = node["jobId"]!.GetValue<string>();
            Assert.False(string.IsNullOrWhiteSpace(jobId));
            Assert.False(string.IsNullOrWhiteSpace(node["specFile"]!.GetValue<string>()));
            Assert.Equal("bg-alias", node["binding"]!["alias"]!.GetValue<string>());
            Assert.NotNull(node["stdoutTail"]);
            Assert.NotNull(node["stderrTail"]);
            Assert.Contains("job_ctl", node["note"]!.GetValue<string>());
            Assert.True(sw.ElapsedMilliseconds < 5000, $"Expected fast background return, took {sw.ElapsedMilliseconds}ms");

            // Ensure binding lease was released on background return so alias is not permanently locked
            Assert.True(store.TryAcquire("bg-alias", out IDisposable? nextLease));
            nextLease?.Dispose();
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(jobId))
            {
                try { jobMgr.KillJob(jobId); } catch { }
            }
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
