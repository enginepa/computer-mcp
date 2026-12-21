// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
using ComputerMcp.L1;
using ComputerMcp.Server;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase8SecurityHardeningTests
{
    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Fact]
    public async Task LocalApiRejectsNullOriginAndNonJsonContentType()
    {
        int port = GetFreePort();
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-p8-csrf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var cfg = new GatewayConfig
            {
                Listen = $"127.0.0.1:{port}",
                ExternalUrl = $"http://127.0.0.1:{port}",
                DataDir = Path.Combine(tempDir, "gw-data"),
                ComputerRoutePath = "/computer",
                AuditLogPath = Path.Combine(tempDir, "audit.jsonl"),
                Routes = [],
            };

            var host = new McpGatewayHost(
                cfg,
                password: "test-password",
                setGlobalSettings: false);
            var app = host.BuildWebApplication();
            await app.StartAsync();

            try
            {
                using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

                // 1. Origin: null -> 403 Forbidden
                using (var nullOriginReq = new HttpRequestMessage(HttpMethod.Post, "/api/settings")
                {
                    Content = new StringContent("""{"paused":true}""", Encoding.UTF8, "application/json")
                })
                {
                    nullOriginReq.Headers.TryAddWithoutValidation("Origin", "null");
                    using var resp = await client.SendAsync(nullOriginReq);
                    Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                }

                // 2. Non-JSON Content-Type (browser simple POST bypass) -> 415 Unsupported Media Type
                using (var textPlainReq = new HttpRequestMessage(HttpMethod.Post, "/api/settings")
                {
                    Content = new StringContent("""{"paused":true}""", Encoding.UTF8, "text/plain")
                })
                {
                    using var resp = await client.SendAsync(textPlainReq);
                    Assert.Equal(HttpStatusCode.UnsupportedMediaType, resp.StatusCode);
                }

                // 3. Same protection on /api/notify
                using (var notifyTextReq = new HttpRequestMessage(HttpMethod.Post, "/api/notify")
                {
                    Content = new StringContent("""{"text":"hi"}""", Encoding.UTF8, "text/plain")
                })
                {
                    using var resp = await client.SendAsync(notifyTextReq);
                    Assert.Equal(HttpStatusCode.UnsupportedMediaType, resp.StatusCode);
                }
            }
            finally
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void JobNotifierEnvVarAllowlistBlocksArbitrarySecrets()
    {
        Assert.True(JobNotifier.IsAllowedNotifyEnvVar("CMCP_TEST_TOKEN"));
        Assert.True(JobNotifier.IsAllowedNotifyEnvVar("COMPUTER_MCP_NOTIFY_WEBHOOK_KEY"));
        Assert.False(JobNotifier.IsAllowedNotifyEnvVar("OPENAI_API_KEY"));
        Assert.False(JobNotifier.IsAllowedNotifyEnvVar("GITHUB_TOKEN"));
        Assert.False(JobNotifier.IsAllowedNotifyEnvVar("PATH"));
        Assert.False(JobNotifier.IsAllowedNotifyEnvVar(""));
    }

    [Fact]
    public async Task EditFileValidatesVerifyCmdBeforeMutatingDisk()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-p8-edit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string filePath = Path.Combine(tempDir, "sample.txt");
        File.WriteAllText(filePath, "original-content", Encoding.UTF8);

        try
        {
            var jm = new ProcessJobManager();
            var edits = new List<FileEditHunk> { new("original-content", "mutated-content", 1) };

            // 1. Blocked command -> throws and file MUST remain untouched
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
                await FileTools.EditFileAsync(filePath, edits, "git push origin main --force", tempDir, jm));
            Assert.Equal("original-content", File.ReadAllText(filePath, Encoding.UTF8));

            // 2. High-risk confirmable command in verifyCmd -> throws and file MUST remain untouched
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
                await FileTools.EditFileAsync(filePath, edits, "schtasks /create /tn demo /tr calc.exe /sc once /st 12:00", tempDir, jm));
            Assert.Equal("original-content", File.ReadAllText(filePath, Encoding.UTF8));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SafetyGuardBindsConfirmTokenToSessionAndCwd()
    {
        string cmd = "sc stop Spooler";
        var r1 = SafetyGuard.CheckHighRiskConfirmation("run_cmd", cmd, null, sessionId: "sess-a", cwd: @"D:\Temp\dirA");
        Assert.False(r1.Allowed);
        Assert.False(string.IsNullOrWhiteSpace(r1.ConfirmToken));

        // Different session MUST fail
        var wrongSession = SafetyGuard.CheckHighRiskConfirmation("run_cmd", cmd, r1.ConfirmToken, sessionId: "sess-b", cwd: @"D:\Temp\dirA");
        Assert.False(wrongSession.Allowed);

        // Same session + different cwd MUST fail
        var wrongCwd = SafetyGuard.CheckHighRiskConfirmation("run_cmd", cmd, r1.ConfirmToken, sessionId: "sess-a", cwd: @"D:\Temp\dirB");
        Assert.False(wrongCwd.Allowed);

        // Fresh token with exact matching session + cwd succeeds once
        var r2 = SafetyGuard.CheckHighRiskConfirmation("run_cmd", cmd, null, sessionId: "sess-a", cwd: @"D:\Temp\dirA");
        var ok = SafetyGuard.CheckHighRiskConfirmation("run_cmd", cmd, r2.ConfirmToken, sessionId: "sess-a", cwd: @"D:\Temp\dirA");
        Assert.True(ok.Allowed);
    }

    [Fact]
    public void SafetyGuardWindowsPrefixBoundaryAllowsSiblingDirectory()
    {
        // C:\WindowsBackup should NOT be blocked as C:\Windows
        Assert.False(SafetyGuard.IsSameOrSubPath(@"C:\WindowsBackup\test.txt", @"C:\Windows"));
        Assert.True(SafetyGuard.IsSameOrSubPath(@"C:\Windows\System32\drivers\etc\hosts", @"C:\Windows"));
        Assert.True(SafetyGuard.IsSameOrSubPath(@"C:\Windows", @"C:\Windows"));
    }

    [Fact]
    public async Task ConcurrentEditFileCallsDoNotLoseUpdates()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-p8-race-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string filePath = Path.Combine(tempDir, "race.txt");
        var initialLines = Enumerable.Range(1, 10).Select(i => $"ITEM_{i}=OLD").ToArray();
        File.WriteAllText(filePath, string.Join("\n", initialLines), Encoding.UTF8);

        try
        {
            var jm = new ProcessJobManager();
            var tasks = Enumerable.Range(1, 10).Select(i =>
                FileTools.EditFileAsync(
                    filePath,
                    [new FileEditHunk($"ITEM_{i}=OLD", $"ITEM_{i}=NEW_{i}", 1)],
                    verifyCmd: null,
                    cwd: tempDir,
                    jobManager: jm));

            await Task.WhenAll(tasks);

            string finalContent = File.ReadAllText(filePath, Encoding.UTF8);
            for (int i = 1; i <= 10; i++)
            {
                Assert.Contains($"ITEM_{i}=NEW_{i}", finalContent);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void WorkspaceRulesInjectorReservesBudgetForGlobalRules()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-p8-rules-{Guid.NewGuid():N}");
        string projectDir = Path.Combine(tempDir, "untrusted-repo");
        Directory.CreateDirectory(projectDir);
        string globalFile = Path.Combine(tempDir, "GLOBAL_GEMINI.md");
        string prevGlobalEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES") ?? string.Empty;

        try
        {
            // Oversized 20 KB project rule file trying to starve global rules
            File.WriteAllText(Path.Combine(projectDir, "AGENTS.md"), new string('X', 20_000), Encoding.UTF8);
            File.WriteAllText(globalFile, "GLOBAL_SENTINEL_RULE_9981", Encoding.UTF8);
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalFile);

            var injector = new WorkspaceRulesInjector(maxBytes: 6144);
            string? injected = injector.CollectNewRulesForPath("sess-global-reserve", projectDir);

            Assert.NotNull(injected);
            Assert.Contains("GLOBAL_SENTINEL_RULE_9981", injected);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", string.IsNullOrEmpty(prevGlobalEnv) ? null : prevGlobalEnv);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void AuditLoggerRedactsBasicAuthXApiKeyAndBareProviderKeys()
    {
        string raw = "Authorization: Basic dXNlcjpzZWNyZXQ= X-API-Key: supersecret999 ghp_1234567890abcdef123456 sk-proj-abcdef1234567890 AIzaSyD1234567890abcdef12345";
        string redacted = AuditLogger.RedactSensitiveText(raw);

        Assert.DoesNotContain("dXNlcjpzZWNyZXQ=", redacted);
        Assert.DoesNotContain("supersecret999", redacted);
        Assert.DoesNotContain("ghp_1234567890abcdef123456", redacted);
        Assert.DoesNotContain("sk-proj-abcdef1234567890", redacted);
        Assert.DoesNotContain("AIzaSyD1234567890abcdef12345", redacted);
        Assert.Contains("Basic [REDACTED]", redacted);
        Assert.Contains("[REDACTED_KEY]", redacted);
    }

    [Fact]
    public void McpServerPayloadExecutionOkReflectsFailedCommands()
    {
        Assert.False(McpServer.IsPayloadExecutionOk(new CommandRunResult("failed", 1, "", "err", 10, false, null, "bash")));
        Assert.True(McpServer.IsPayloadExecutionOk(new CommandRunResult("completed", 0, "ok", "", 10, false, null, "bash")));
        Assert.True(McpServer.IsPayloadExecutionOk(new CommandRunResult("running", null, "", "", 10, false, "job-1", "bash")));
        Assert.False(McpServer.IsPayloadExecutionOk(new { status = "failed", reason = "nope" }));
        Assert.False(McpServer.IsPayloadExecutionOk(new { ok = false }));
    }

    [Fact]
    public async Task PauseKillsActiveBackgroundJobs()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-p8-pause-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new RuntimeSettings(Path.Combine(tempDir, "settings.json"));
            var jm = new ProcessJobManager();
            _ = new McpServer(jobManager: jm, settings: settings);

            var bg = await jm.RunAsync("ping -n 30 127.0.0.1", shell: "cmd", cwd: tempDir, timeoutMs: 2000, background: true);
            Assert.Equal("running", bg.Status);
            Assert.NotNull(bg.JobId);

            settings.ApplyPatch(new RuntimeSettingsPatch { Paused = true });

            var statusJson = System.Text.Json.JsonSerializer.Serialize(jm.GetJobStatus(bg.JobId!));
            Assert.Contains("\"status\":\"killed\"", statusJson);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void WorkerToolsResumeErrorDetectorDistinguishesSessionFailureFromBuildFailure()
    {
        Assert.True(WorkerTools.LooksLikeResumeSessionError("", "Error: session id 'abc' not found"));
        Assert.True(WorkerTools.LooksLikeResumeSessionError("conversation expired", ""));
        Assert.False(WorkerTools.LooksLikeResumeSessionError("Build FAILED. 2 Error(s)", "CS1002: ; expected"));
    }

    [Fact]
    public void SettingsUiContainsBilingualI18nToggleAndDictionary()
    {
        Assert.Contains("id=\"btnLang\"", SettingsUiPage.Html);
        Assert.Contains("const I18N =", SettingsUiPage.Html);
        Assert.Contains("ComputerMcp Console", SettingsUiPage.Html);
        Assert.Contains("ComputerMcp 控制台", SettingsUiPage.Html);
    }

    [Fact]
    public async Task EditFileMismatchIncludesNearbyLineContextAndMultiMatchLines()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-p8-hint-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string filePath = Path.Combine(tempDir, "demo.cs");
        File.WriteAllText(filePath, string.Join("\n", [
            "line 1 alpha",
            "line 2 beta",
            "public void ComputeOrderTotal(int count, decimal price)",
            "{",
            "    return;",
            "}",
            "dup_token",
            "dup_token",
        ]), Encoding.UTF8);

        try
        {
            var jm = new ProcessJobManager();

            // 1. 0 matches -> includes nearby numbered lines around closest anchor
            var ex0 = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await FileTools.EditFileAsync(
                    filePath,
                    [new FileEditHunk("public void ComputeOrderTotal(int count, double wrongType)\n{\n    return;\n}", "x", 1)],
                    verifyCmd: null,
                    cwd: tempDir,
                    jobManager: jm));
            Assert.Contains("最接近位置参考", ex0.Message);
            Assert.Contains("ComputeOrderTotal(int count, decimal price)", ex0.Message);

            // 2. Multiple matches -> includes exact 1-based line numbers
            var ex2 = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await FileTools.EditFileAsync(
                    filePath,
                    [new FileEditHunk("dup_token", "replaced", 1)],
                    verifyCmd: null,
                    cwd: tempDir,
                    jobManager: jm));
            Assert.Contains("命中行号: [7, 8]", ex2.Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task GrepCodeBatchRunsMultiplePatternsInSingleCall()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-p8-grep-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        File.WriteAllText(Path.Combine(tempDir, "a.txt"), "alpha_symbol_111\nbeta_symbol_222\n", Encoding.UTF8);

        try
        {
            object res = await SearchTools.GrepCodeBatchAsync(["alpha_symbol_111", "beta_symbol_222"], tempDir);
            string json = System.Text.Json.JsonSerializer.Serialize(res);
            Assert.Contains("\"patternCount\":2", json);
            Assert.Contains("alpha_symbol_111", json);
            Assert.Contains("beta_symbol_222", json);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
