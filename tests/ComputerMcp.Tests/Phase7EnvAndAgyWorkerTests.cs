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
        var pools = new List<string> { "dsh", "agy" };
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
        Assert.Equal("Env[os:Win11-x64|sh:bash*(pwsh/cmd/direct)|script:python*(node)|cli:git|workers:dsh/agy|tools:rg]", s1);
        Assert.Equal("Win11-x64; default sh=bash, script=python", probe.BuildShortRuntimeHint(settings));

        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            DefaultShell = "pwsh",
            PreferredScriptRuntime = "node",
        });

        string s2 = probe.BuildCompactSummary(settings);
        Assert.Equal("Env[os:Win11-x64|sh:pwsh*(bash/cmd/direct)|script:node*(python)|cli:git|workers:dsh/agy|tools:rg]", s2);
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
        Assert.Contains("workers:dsh/agy", instr1);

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
            Assert.Equal(jobId1, payload["binding"]!["alias"]!.GetValue<string>());
            Assert.NotNull(payload["stdoutTail"]);
            Assert.NotNull(payload["stderrTail"]);
            Assert.False(string.IsNullOrWhiteSpace(payload["note"]!.GetValue<string>()));
            Assert.True(sw.ElapsedMilliseconds < 5_000, $"Expected immediate return, took {sw.ElapsedMilliseconds}ms");

            // Lease must be held while the background worker is still running to prevent concurrent conflicts
            var respConflict = await server.HandleMessageAsync(new JsonObject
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
                        ["taskSpec"] = "concurrent background call reusing same alias",
                        ["allowedPaths"] = new JsonArray("README.md"),
                        ["channel"] = "claude",
                        ["fromJobId"] = jobId1,
                        ["background"] = true,
                    },
                },
            });
            Assert.NotNull(respConflict);
            Assert.True(respConflict!["result"]?["isError"]?.GetValue<bool>() == true);
            string conflictText = respConflict["result"]!["content"]![0]!["text"]!.GetValue<string>();
            Assert.Contains("ERR_WORKER_JOB_BUSY", conflictText);

            // Killing the first background job must release the binding lease so a subsequent call succeeds
            jobManager.KillJob(jobId1);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (DateTimeOffset.UtcNow < deadline)
            {
                string stJson = System.Text.Json.JsonSerializer.Serialize(jobManager.GetJobStatus(jobId1));
                if (!stJson.Contains("\"status\":\"running\"", StringComparison.Ordinal))
                {
                    break;
                }
                await Task.Delay(50);
            }

            var resp2 = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 12,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "dispatch_worker",
                    ["arguments"] = new JsonObject
                    {
                        ["workdir"] = tempRoot,
                        ["taskSpec"] = "second background call after first exited",
                        ["allowedPaths"] = new JsonArray("README.md"),
                        ["channel"] = "claude",
                        ["fromJobId"] = jobId1,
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
                binding: null,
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
            Assert.Equal(jobId, node["binding"]!["alias"]!.GetValue<string>());
            Assert.NotNull(node["stdoutTail"]);
            Assert.NotNull(node["stderrTail"]);
            Assert.Contains("job_ctl", node["note"]!.GetValue<string>());
            Assert.True(sw.ElapsedMilliseconds < 5000, $"Expected fast background return, took {sw.ElapsedMilliseconds}ms");

            // Binding lease must stay held while background job is running, then release after kill/exit
            Assert.False(store.TryAcquire(jobId, out IDisposable? blockedLease));
            Assert.Null(blockedLease);

            jobMgr.KillJob(jobId);
            var releaseDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
            IDisposable? nextLease = null;
            while (DateTimeOffset.UtcNow < releaseDeadline)
            {
                _ = jobMgr.GetJobStatus(jobId);
                if (store.TryAcquire(jobId, out nextLease))
                {
                    break;
                }
                await Task.Delay(50);
            }
            Assert.NotNull(nextLease);
            nextLease!.Dispose();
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

    [Fact]
    public void ParseAgyModelsOutput_ParsesTabSeparatedRowsAndSkipsNoise()
    {
        string stdout = string.Join("\r\n", [
            "Fetching available models...",
            "",
            "gemini-helium-high\tGemini Helium (High)",
            "gemini-carbon-medium\tGemini Carbon (Medium)",
            "claude-sonnet-4-6\tClaude Sonnet 4.6",
            "GEMINI-HELIUM-HIGH\tDuplicate Case Should Skip",
            "not a tab separated line",
            "Loading metadata...",
            "bad id with space\tInvalid Row",
        ]);

        List<DiscoveredModelInfo> parsed = WorkerModelDiscovery.ParseAgyModelsOutput(stdout);
        Assert.Equal(3, parsed.Count);
        Assert.Equal(new DiscoveredModelInfo("gemini-helium-high", "Gemini Helium (High)"), parsed[0]);
        Assert.Equal(new DiscoveredModelInfo("gemini-carbon-medium", "Gemini Carbon (Medium)"), parsed[1]);
        Assert.Equal(new DiscoveredModelInfo("claude-sonnet-4-6", "Claude Sonnet 4.6"), parsed[2]);
    }

    [Fact]
    public void ParseDshYamlModels_ExtractsModelEntriesAndDefaultModel()
    {
        const string yaml = """
            - id: credentials
            - id: llm-pi-ai
                providers:
                  demo:
                    models:
                      - id: deepseek-ai/DeepSeek-V4.1-Flash-1017
                        name: DeepSeek-V4.1-Flash-1017
                      - id: deepseek-ai/DeepSeek-V4.1-Flash-1214
                        name: DeepSeek-V4.1-Flash-1214
            - id: agent-default-model
                provider: demo
                model: deepseek-ai/DeepSeek-V4.1-Flash-1017
            """;

        List<DiscoveredModelInfo> parsed = WorkerModelDiscovery.ParseDshYamlModels(yaml);
        Assert.Equal(2, parsed.Count);
        Assert.Equal("deepseek-ai/DeepSeek-V4.1-Flash-1017", parsed[0].Id);
        Assert.Equal("deepseek-ai/DeepSeek-V4.1-Flash-1214", parsed[1].Id);
    }

    [Fact]
    public void WorkerPolicySettings_SupportsChannelExactWildcardAndPersistence()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-policy-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "runtime-settings.json");

        try
        {
            var settings = new RuntimeSettings(settingsPath, persistOnChange: true);
            DateTimeOffset refreshedAt = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                WorkerPolicy = new WorkerPolicySettings
                {
                    DisabledChannels = [" Claude ", "claude"],
                    DisabledModels = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["AGY"] = ["gemini-helium-low", "  "],
                    },
                    GlobalDisabledModelPatterns = [" *claude* ", "*CARBON*", "*claude*"],
                    DiscoveredModelsCache = new Dictionary<string, List<DiscoveredModelInfo>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["agy"] = [new("gemini-helium-high", "Gemini Helium (High)")],
                    },
                    LastModelRefreshUtc = refreshedAt,
                },
            });

            var reloaded = new RuntimeSettings(settingsPath, persistOnChange: true);
            WorkerPolicySettings policy = reloaded.WorkerPolicy;

            Assert.True(policy.IsChannelDisabled("claude"));
            Assert.True(policy.IsChannelDisabled("CLAUDE"));
            Assert.False(policy.IsChannelDisabled("agy"));

            Assert.True(policy.IsModelDisabled("agy", "gemini-helium-low", out string? exactRule));
            Assert.Equal("gemini-helium-low", exactRule);

            Assert.True(policy.IsModelDisabled("agy", "claude-sonnet-4-6", out string? claudeRule));
            Assert.Equal("*claude*", claudeRule);

            Assert.True(policy.IsModelDisabled("opencode", "vendor/Gemini-Carbon-Pro", out string? carbonRule));
            Assert.Equal("*CARBON*", carbonRule);

            Assert.False(policy.IsModelDisabled("agy", "gemini-helium-high", out string? noRule));
            Assert.Null(noRule);

            Assert.Equal(refreshedAt, policy.LastModelRefreshUtc);
            Assert.Single(policy.DiscoveredModelsCache["agy"]);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task DispatchWorker_HardBlocksDisabledChannelAndModel_AndAutoSkipsDisabledChannels()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-block-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var jobMgr = new ProcessJobManager();

        try
        {
            // 1. Explicit disabled channel throws ERR_WORKER_CHANNEL_DISABLED before launching process
            int invokeCount = 0;
            var chPolicy = new WorkerPolicySettings { DisabledChannels = ["claude"] };
            var chEx = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                WorkerTools.DispatchWorkerCoreAsync(
                    workdir: tempDir,
                    taskSpec: "update README.md",
                    allowedPaths: ["README.md"],
                    verifyCmd: null,
                    channel: "claude",
                    timeoutMs: 5000,
                    jobManager: jobMgr,
                    model: null,
                    resumeSessionId: null,
                    binding: null,
                    bindingStore: null,
                    bindingSettings: null,
                    verifyCmdApproved: false,
                    background: false,
                    invocationBuilder: (_, _, _, _) =>
                    {
                        invokeCount++;
                        return ("echo should-not-run", new Dictionary<string, string>(), true, null);
                    },
                    workerPolicy: chPolicy));
            Assert.Contains("ERR_WORKER_CHANNEL_DISABLED", chEx.Message);
            Assert.Equal(0, invokeCount);

            // 2. Disabled model (wildcard & exact) throws ERR_WORKER_MODEL_DISABLED before launching process
            var modelPolicy = new WorkerPolicySettings
            {
                GlobalDisabledModelPatterns = ["*claude*", "*carbon*"],
                DisabledModels = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["agy"] = ["gemini-helium-low"],
                },
            };
            var mEx1 = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                WorkerTools.DispatchWorkerCoreAsync(
                    workdir: tempDir,
                    taskSpec: "update README.md",
                    allowedPaths: ["README.md"],
                    verifyCmd: null,
                    channel: "agy",
                    timeoutMs: 5000,
                    jobManager: jobMgr,
                    model: "claude-sonnet-4-6",
                    resumeSessionId: null,
                    binding: null,
                    bindingStore: null,
                    bindingSettings: null,
                    verifyCmdApproved: false,
                    background: false,
                    invocationBuilder: (_, _, _, _) =>
                    {
                        invokeCount++;
                        return ("echo should-not-run", new Dictionary<string, string>(), true, null);
                    },
                    workerPolicy: modelPolicy));
            Assert.Contains("ERR_WORKER_MODEL_DISABLED", mEx1.Message);
            Assert.Equal(0, invokeCount);

            var mEx2 = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                WorkerTools.DispatchWorkerCoreAsync(
                    workdir: tempDir,
                    taskSpec: "update README.md",
                    allowedPaths: ["README.md"],
                    verifyCmd: null,
                    channel: "agy",
                    timeoutMs: 5000,
                    jobManager: jobMgr,
                    model: "gemini-helium-low",
                    resumeSessionId: null,
                    binding: null,
                    bindingStore: null,
                    bindingSettings: null,
                    verifyCmdApproved: false,
                    background: false,
                    invocationBuilder: (_, _, _, _) =>
                    {
                        invokeCount++;
                        return ("echo should-not-run", new Dictionary<string, string>(), true, null);
                    },
                    workerPolicy: modelPolicy));
            Assert.Contains("ERR_WORKER_MODEL_DISABLED", mEx2.Message);
            Assert.Equal(0, invokeCount);

            // 3. Auto mode skips disabled channels and records disabled_by_policy
            var autoPolicy = new WorkerPolicySettings
            {
                DisabledChannels = ["dsh"],
            };
            object autoRes = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "update README.md",
                allowedPaths: ["README.md"],
                verifyCmd: null,
                channel: "auto",
                timeoutMs: 10_000,
                jobManager: jobMgr,
                model: null,
                resumeSessionId: null,
                binding: null,
                bindingStore: null,
                bindingSettings: null,
                verifyCmdApproved: false,
                background: false,
                invocationBuilder: (ch, _, _, _) =>
                {
                    if (ch == "opencode")
                        return ("echo auto-fallback-ok", new Dictionary<string, string>(), true, null);
                    return (string.Empty, new Dictionary<string, string>(), false, "not installed");
                },
                workerPolicy: autoPolicy);
            var autoNode = System.Text.Json.JsonSerializer.SerializeToNode(autoRes)!.AsObject();
            Assert.Equal("completed", autoNode["status"]!.GetValue<string>());
            Assert.Equal("opencode", autoNode["channelUsed"]!.GetValue<string>());
            var attempts = autoNode["attempts"]!.AsArray();
            Assert.Equal("dsh", attempts[0]!["channel"]!.GetValue<string>());
            Assert.True(attempts[0]!["skipped"]!.GetValue<bool>());
            Assert.Equal("disabled_by_policy", attempts[0]!["reason"]!.GetValue<string>());

            // 4. Auto mode throws ERR_WORKER_CHANNEL_DISABLED when all candidates are disabled
            var allDisabled = new WorkerPolicySettings
            {
                DisabledChannels = ["agy", "dsh", "opencode", "claude"],
            };
            var allEx = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                WorkerTools.DispatchWorkerCoreAsync(
                    workdir: tempDir,
                    taskSpec: "update README.md",
                    allowedPaths: ["README.md"],
                    verifyCmd: null,
                    channel: "auto",
                    timeoutMs: 5000,
                    jobManager: jobMgr,
                    model: null,
                    resumeSessionId: null,
                    binding: null,
                    bindingStore: null,
                    bindingSettings: null,
                    verifyCmdApproved: false,
                    background: false,
                    invocationBuilder: (_, _, _, _) => ("echo never", new Dictionary<string, string>(), true, null),
                    workerPolicy: allDisabled));
            Assert.Contains("ERR_WORKER_CHANNEL_DISABLED", allEx.Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task DispatchWorker_TierCodingSkipsDisabledAndRateLimit_ReturnsTierUsed()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-tier-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var jobMgr = new ProcessJobManager();

        try
        {
            var policy = new WorkerPolicySettings
            {
                Tiers =
                [
                    new WorkerTierRoute(
                        "coding",
                        "coding-test",
                        [
                            new WorkerTierTarget("agy", "model-a"),
                            new WorkerTierTarget("agy", "model-b"),
                            new WorkerTierTarget("dsh"),
                            new WorkerTierTarget("opencode"),
                        ]),
                ],
                // Disable agy:model-a (first in coding) and dsh (third in coding)
                DisabledModels = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["agy"] = ["model-a"],
                },
                DisabledChannels = ["dsh"],
            };

            // 1. First candidate disabled by model policy -> second hits 429 -> third disabled by channel -> fourth (opencode) succeeds
            var called = new List<string>();
            object res = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "tier routing test",
                allowedPaths: ["README.md"],
                verifyCmd: null,
                channel: "auto",
                timeoutMs: 10_000,
                jobManager: jobMgr,
                model: null,
                resumeSessionId: null,
                binding: null,
                bindingStore: null,
                bindingSettings: null,
                verifyCmdApproved: false,
                background: false,
                invocationBuilder: (ch, _, m, _) =>
                {
                    called.Add($"{ch}:{m ?? ""}");
                    if (ch == "agy" && m == "model-b")
                        return ("echo HTTP 429 Too Many Requests", new Dictionary<string, string>(), true, null);
                    if (ch == "opencode")
                        return ("echo tier-opencode-ok", new Dictionary<string, string>(), true, null);
                    return (string.Empty, new Dictionary<string, string>(), false, "not installed");
                },
                workerPolicy: policy,
                tier: "coding");

            var node = System.Text.Json.JsonSerializer.SerializeToNode(res)!.AsObject();
            Assert.Equal("completed", node["status"]!.GetValue<string>());
            Assert.Equal("coding", node["tierUsed"]!.GetValue<string>());
            Assert.Equal("opencode", node["channelUsed"]!.GetValue<string>());
            Assert.Equal(["agy:model-b", "opencode:"], called);

            var attempts = node["attempts"]!.AsArray();
            Assert.Equal(4, attempts.Count);
            Assert.Equal("agy", attempts[0]!["channel"]!.GetValue<string>());
            Assert.True(attempts[0]!["skipped"]!.GetValue<bool>());
            Assert.Equal("model_disabled_by_policy", attempts[0]!["reason"]!.GetValue<string>());

            Assert.Equal("agy", attempts[1]!["channel"]!.GetValue<string>());
            Assert.True(attempts[1]!["rateLimited"]!.GetValue<bool>());

            Assert.Equal("dsh", attempts[2]!["channel"]!.GetValue<string>());
            Assert.True(attempts[2]!["skipped"]!.GetValue<bool>());
            Assert.Equal("disabled_by_policy", attempts[2]!["reason"]!.GetValue<string>());

            Assert.Equal("opencode", attempts[3]!["channel"]!.GetValue<string>());
            Assert.Equal(0, attempts[3]!["exitCode"]!.GetValue<int>());

            // 2. Background execution with tier also includes tierUsed
            string? bgJobId = null;
            try
            {
                object bgRes = await WorkerTools.DispatchWorkerCoreAsync(
                    workdir: tempDir,
                    taskSpec: "tier bg test",
                    allowedPaths: ["README.md"],
                    verifyCmd: null,
                    channel: "auto",
                    timeoutMs: 10_000,
                    jobManager: jobMgr,
                    model: null,
                    resumeSessionId: null,
                    binding: null,
                    bindingStore: null,
                    bindingSettings: null,
                    verifyCmdApproved: false,
                    background: true,
                    invocationBuilder: (ch, _, _, _) =>
                        ch == "opencode"
                            ? ("ping -n 6 127.0.0.1", new Dictionary<string, string>(), true, null)
                            : (string.Empty, new Dictionary<string, string>(), false, "not installed"),
                    workerPolicy: policy,
                    tier: "coding");
                var bgNode = System.Text.Json.JsonSerializer.SerializeToNode(bgRes)!.AsObject();
                Assert.Equal("running", bgNode["status"]!.GetValue<string>());
                Assert.Equal("coding", bgNode["tierUsed"]!.GetValue<string>());
                Assert.Equal("opencode", bgNode["channelUsed"]!.GetValue<string>());
                bgJobId = bgNode["jobId"]!.GetValue<string>();
            }
            finally
            {
                if (!string.IsNullOrWhiteSpace(bgJobId))
                {
                    try { jobMgr.KillJob(bgJobId); } catch { }
                }
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task DispatchWorker_TierAllDisabledThrowsExhausted_AndUnknownTierThrowsArgumentException()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-tier-err-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var jobMgr = new ProcessJobManager();

        try
        {
            // All candidates in 'free' tier (dsh, opencode) disabled
            var exhaustedPolicy = new WorkerPolicySettings
            {
                DisabledChannels = ["dsh", "opencode"],
            };
            var exExhausted = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                WorkerTools.DispatchWorkerCoreAsync(
                    workdir: tempDir,
                    taskSpec: "should exhaust",
                    allowedPaths: ["README.md"],
                    verifyCmd: null,
                    channel: "auto",
                    timeoutMs: 5000,
                    jobManager: jobMgr,
                    model: null,
                    resumeSessionId: null,
                    binding: null,
                    bindingStore: null,
                    bindingSettings: null,
                    verifyCmdApproved: false,
                    background: false,
                    invocationBuilder: (_, _, _, _) => ("echo never", new Dictionary<string, string>(), true, null),
                    workerPolicy: exhaustedPolicy,
                    tier: "free"));
            Assert.Contains("ERR_WORKER_TIER_EXHAUSTED", exExhausted.Message);

            // Unknown tier throws ArgumentException listing available tiers
            var exUnknown = await Assert.ThrowsAsync<ArgumentException>(() =>
                WorkerTools.DispatchWorkerCoreAsync(
                    workdir: tempDir,
                    taskSpec: "unknown tier",
                    allowedPaths: ["README.md"],
                    verifyCmd: null,
                    channel: "auto",
                    timeoutMs: 5000,
                    jobManager: jobMgr,
                    model: null,
                    resumeSessionId: null,
                    binding: null,
                    bindingStore: null,
                    bindingSettings: null,
                    verifyCmdApproved: false,
                    background: false,
                    invocationBuilder: (_, _, _, _) => ("echo never", new Dictionary<string, string>(), true, null),
                    workerPolicy: new WorkerPolicySettings(),
                    tier: "nonexistent"));
            Assert.Contains("coding", exUnknown.Message);
            Assert.Contains("deep", exUnknown.Message);
            Assert.Contains("free", exUnknown.Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RuntimeSettings_PersistsCustomTiersAndBackfillsDefaultsForLegacyConfig()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-tiers-cfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "runtime-settings.json");

        try
        {
            // 1. Legacy config without tiers auto-populates coding/deep/free defaults
            File.WriteAllText(settingsPath, """{"defaultShell":"bash","workerPolicy":{"disabledChannels":[]}}""");
            var legacy = new RuntimeSettings(settingsPath, persistOnChange: true);
            Assert.NotNull(legacy.WorkerPolicy.FindTier("coding"));
            Assert.NotNull(legacy.WorkerPolicy.FindTier("deep"));
            Assert.NotNull(legacy.WorkerPolicy.FindTier("free"));
            Assert.Equal(4, legacy.WorkerPolicy.FindTier("coding")!.Targets.Count);

            // 2. Empty tiers array also auto-populates defaults
            File.WriteAllText(settingsPath, """{"defaultShell":"bash","workerPolicy":{"tiers":[]}}""");
            var emptyTiers = new RuntimeSettings(settingsPath, persistOnChange: true);
            Assert.Equal(3, emptyTiers.WorkerPolicy.Tiers.Count);

            // 3. Custom tiers persist across reload with whitespace trimming and empty channel removal
            emptyTiers.ApplyPatch(new RuntimeSettingsPatch
            {
                WorkerPolicy = new WorkerPolicySettings
                {
                    Tiers =
                    [
                        new WorkerTierRoute(" Coding ", "自定义编码",
                        [
                            new WorkerTierTarget("  ", "ignored"),
                            new WorkerTierTarget(" AGY ", " gemini-4-neon-high "),
                            new WorkerTierTarget("DSH", "  "),
                        ]),
                        new WorkerTierRoute("free", "自定义免费",
                        [
                            new WorkerTierTarget("opencode", "opencode/custom:free"),
                        ]),
                    ],
                },
            });

            var reloaded = new RuntimeSettings(settingsPath, persistOnChange: true);
            var coding = reloaded.WorkerPolicy.FindTier("CODING");
            Assert.NotNull(coding);
            Assert.Equal("coding", coding!.Name);
            Assert.Equal("自定义编码", coding.Description);
            Assert.Equal(2, coding.Targets.Count);
            Assert.Equal(new WorkerTierTarget("agy", "gemini-4-neon-high"), coding.Targets[0]);
            Assert.Equal(new WorkerTierTarget("dsh", null), coding.Targets[1]);

            var free = reloaded.WorkerPolicy.FindTier("free");
            Assert.NotNull(free);
            Assert.Single(free!.Targets);
            Assert.Equal(new WorkerTierTarget("opencode", "opencode/custom:free"), free.Targets[0]);
            Assert.Null(reloaded.WorkerPolicy.FindTier("deep"));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task DispatchWorker_BackgroundAgy_PersistsBindingAndReusesResumeOnSecondDispatch()
    {
        if (!OperatingSystem.IsWindows()) return;

        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-bg-bind-{Guid.NewGuid():N}");
        string storePath = Path.Combine(tempDir, "worker-bindings.json");
        Directory.CreateDirectory(tempDir);
        string script1 = Path.Combine(tempDir, "fake-agy-1.cmd");
        string script2 = Path.Combine(tempDir, "fake-agy-2.cmd");
        File.WriteAllText(script1, "@echo off\r\nping -n 2 127.0.0.1 >nul\r\necho {\"conversation_id\":\"conv-bg-1001\",\"status\":\"success\",\"duration_seconds\":0.5,\"num_turns\":1,\"usage\":{\"input_tokens\":4200,\"output_tokens\":300,\"cache_read_tokens\":0,\"total_tokens\":4500}}\r\n");
        File.WriteAllText(script2, "@echo off\r\nping -n 2 127.0.0.1 >nul\r\necho {\"conversation_id\":\"conv-bg-1001\",\"status\":\"success\",\"duration_seconds\":0.4,\"num_turns\":1,\"usage\":{\"input_tokens\":5100,\"output_tokens\":260,\"cache_read_tokens\":3900,\"total_tokens\":5360}}\r\n");

        var jobMgr = new ProcessJobManager();
        var store = new WorkerBindingStore(storePath);
        var seenResumeIds = new List<string?>();

        try
        {
            // 1. First background dispatch (cold_start)
            object res1 = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "first background agy task",
                allowedPaths: ["README.md"],
                verifyCmd: null,
                channel: "agy",
                timeoutMs: WorkerTools.DefaultTimeoutMs,
                jobManager: jobMgr,
                model: "gemini-helium-high",
                resumeSessionId: null,
                binding: null,
                bindingStore: store,
                bindingSettings: null,
                verifyCmdApproved: false,
                background: true,
                invocationBuilder: (_, _, _, resumeId) =>
                {
                    seenResumeIds.Add(resumeId);
                    return ($"\"{script1}\"", new Dictionary<string, string>(), true, null);
                });

            JsonObject node1 = System.Text.Json.JsonSerializer.SerializeToNode(res1)!.AsObject();
            Assert.Equal("running", node1["status"]!.GetValue<string>());
            Assert.Equal("new", node1["binding"]!["status"]!.GetValue<string>());
            string jobId1 = node1["jobId"]!.GetValue<string>();

            // Lease must be held while job1 is running
            Assert.False(store.TryAcquire(jobId1, out _));

            // Wait for job1 to finish and verify job_ctl status exposes persisted binding summary
            JsonObject? status1 = null;
            var deadline1 = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline1)
            {
                status1 = System.Text.Json.JsonSerializer.SerializeToNode(jobMgr.GetJobStatus(jobId1))!.AsObject();
                if (status1["status"]!.GetValue<string>() != "running")
                {
                    break;
                }
                await Task.Delay(50);
            }

            Assert.NotNull(status1);
            Assert.Equal("completed", status1!["status"]!.GetValue<string>());
            Assert.True(status1["binding"]!["persisted"]!.GetValue<bool>());
            Assert.Equal("conv-bg-1001", status1["binding"]!["sessionId"]!.GetValue<string>());
            Assert.Equal(1, status1["binding"]!["dispatchCount"]!.GetValue<int>());

            // Verify disk persistence
            Assert.True(File.Exists(storePath));
            var reloadedStore = new WorkerBindingStore(storePath);
            WorkerBindingEntry? persistedEntry = reloadedStore.Get(jobId1);
            Assert.NotNull(persistedEntry);
            Assert.Equal("conv-bg-1001", persistedEntry!.SessionId);
            Assert.Equal(1, persistedEntry.DispatchCount);

            // 2. Second background dispatch with same binding -> reused + passes --resume session id
            object res2 = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "second background agy task",
                allowedPaths: ["README.md"],
                verifyCmd: null,
                channel: "agy",
                timeoutMs: WorkerTools.DefaultTimeoutMs,
                jobManager: jobMgr,
                model: "gemini-helium-high",
                resumeSessionId: null,
                binding: jobId1,
                bindingStore: store,
                bindingSettings: null,
                verifyCmdApproved: false,
                background: true,
                invocationBuilder: (_, _, _, resumeId) =>
                {
                    seenResumeIds.Add(resumeId);
                    var (builtCmd, _, _, _) = WorkerTools.BuildAgyInvocation("test", "gemini-helium-high", resumeId, agyExePath: "agy.exe");
                    Assert.Contains("--resume conv-bg-1001", builtCmd);
                    return ($"\"{script2}\"", new Dictionary<string, string>(), true, null);
                });

            JsonObject node2 = System.Text.Json.JsonSerializer.SerializeToNode(res2)!.AsObject();
            Assert.Equal("running", node2["status"]!.GetValue<string>());
            Assert.Equal("reused", node2["binding"]!["status"]!.GetValue<string>());
            string jobId2 = node2["jobId"]!.GetValue<string>();

            Assert.Equal(2, seenResumeIds.Count);
            Assert.Null(seenResumeIds[0]);
            Assert.Equal("conv-bg-1001", seenResumeIds[1]);

            JsonObject? status2 = null;
            var deadline2 = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline2)
            {
                status2 = System.Text.Json.JsonSerializer.SerializeToNode(jobMgr.GetJobStatus(jobId2))!.AsObject();
                if (status2["status"]!.GetValue<string>() != "running")
                {
                    break;
                }
                await Task.Delay(50);
            }

            Assert.NotNull(status2);
            Assert.Equal("completed", status2!["status"]!.GetValue<string>());
            Assert.True(status2["binding"]!["persisted"]!.GetValue<bool>());
            Assert.Equal(2, status2["binding"]!["dispatchCount"]!.GetValue<int>());
            Assert.Equal(3900L, status2["binding"]!["lastCacheReadTokens"]!.GetValue<long>());

            // Lease must be released after job2 completes
            Assert.True(store.TryAcquire(jobId1, out IDisposable? finalLease));
            finalLease?.Dispose();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task DispatchWorker_BackgroundAgy_NonZeroExitReleasesLeaseAndPreservesExistingBinding()
    {
        if (!OperatingSystem.IsWindows()) return;

        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-bg-fail-{Guid.NewGuid():N}");
        string storePath = Path.Combine(tempDir, "worker-bindings.json");
        Directory.CreateDirectory(tempDir);
        string failScript = Path.Combine(tempDir, "fake-agy-fail.cmd");
        File.WriteAllText(failScript, "@echo off\r\nping -n 2 127.0.0.1 >nul\r\necho transient failure 1>&2\r\nexit /b 1\r\n");

        var jobMgr = new ProcessJobManager();
        var store = new WorkerBindingStore(storePath);
        store.RecordSuccess("bg-fail-alias", "agy", "gemini-helium-high", tempDir, "conv-keep-me", 1000, 0, wasReused: false);

        try
        {
            object res = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "failing background agy task",
                allowedPaths: ["README.md"],
                verifyCmd: null,
                channel: "agy",
                timeoutMs: WorkerTools.DefaultTimeoutMs,
                jobManager: jobMgr,
                model: "gemini-helium-high",
                resumeSessionId: null,
                binding: "bg-fail-alias",
                bindingStore: store,
                bindingSettings: null,
                verifyCmdApproved: false,
                background: true,
                invocationBuilder: (_, _, _, _) => ($"\"{failScript}\"", new Dictionary<string, string>(), true, null));

            JsonObject node = System.Text.Json.JsonSerializer.SerializeToNode(res)!.AsObject();
            string jobId = node["jobId"]!.GetValue<string>();

            JsonObject? status = null;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                status = System.Text.Json.JsonSerializer.SerializeToNode(jobMgr.GetJobStatus(jobId))!.AsObject();
                if (status["status"]!.GetValue<string>() != "running")
                {
                    break;
                }
                await Task.Delay(50);
            }

            Assert.NotNull(status);
            Assert.Equal("failed", status!["status"]!.GetValue<string>());
            Assert.False(status["binding"]!["persisted"]!.GetValue<bool>());
            Assert.Equal("non_zero_exit", status["binding"]!["reason"]!.GetValue<string>());

            // Existing binding entry should remain intact (not overwritten) and lease must be released
            WorkerBindingEntry? existing = store.Get("bg-fail-alias");
            Assert.NotNull(existing);
            Assert.Equal("conv-keep-me", existing!.SessionId);
            Assert.True(store.TryAcquire("bg-fail-alias", out IDisposable? lease));
            lease?.Dispose();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void WorkerBindingSettings_DefaultIdleTtlIs45Minutes_AndPreservesExistingConfig()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase7-ttl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "runtime-settings.json");

        try
        {
            Assert.Equal(45, new WorkerBindingSettings().IdleTtlMinutes);

            var fresh = new RuntimeSettings(settingsPath, persistOnChange: false);
            Assert.Equal(45, fresh.WorkerBindings.IdleTtlMinutes);

            // Legacy JSON without workerBindings still deserializes cleanly with 45-min default
            File.WriteAllText(settingsPath, """{"defaultShell":"bash"}""");
            var legacy = new RuntimeSettings(settingsPath, persistOnChange: false);
            Assert.Equal(45, legacy.WorkerBindings.IdleTtlMinutes);

            // Explicit existing value is preserved
            File.WriteAllText(settingsPath, """{"workerBindings":{"idleTtlMinutes":25,"maxInputTokens":90000,"maxDispatches":10}}""");
            var custom = new RuntimeSettings(settingsPath, persistOnChange: false);
            Assert.Equal(25, custom.WorkerBindings.IdleTtlMinutes);
            Assert.Equal(90_000, custom.WorkerBindings.MaxInputTokens);
            Assert.Equal(10, custom.WorkerBindings.MaxDispatches);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task DispatchWorker_FromJobId_AutoPersistsReusesAndFallsBackCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-fromjob-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string storePath = Path.Combine(tempDir, "worker-bindings.json");
        var store = new WorkerBindingStore(storePath);
        var jobManager = new ProcessJobManager();

        try
        {
            var seenResumeIds = new List<string?>();
            (string Command, Dictionary<string, string> Env, bool Available, string? SkipReason) FakeAgy(
                string channel, string specFile, string? model, string? resumeId)
            {
                seenResumeIds.Add(resumeId);
                string convId = string.IsNullOrWhiteSpace(resumeId) ? "conv-round-1" : resumeId;
                string script = Path.Combine(tempDir, $"fake-agy-{seenResumeIds.Count}.cmd");
                File.WriteAllText(script, "@echo off\r\necho {\"conversation_id\":\"" + convId + "\",\"status\":\"SUCCESS\",\"usage\":{\"input_tokens\":1200,\"cache_read_tokens\":800}}\r\n");
                return ($"\"{script}\"", new Dictionary<string, string>(), true, null);
            }

            // Round 1: no fromJobId -> auto-persists under returned jobId
            object r1 = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "round 1",
                allowedPaths: [],
                verifyCmd: null,
                channel: "agy",
                timeoutMs: 15_000,
                jobManager: jobManager,
                model: null,
                resumeSessionId: null,
                binding: null,
                bindingStore: store,
                bindingSettings: new WorkerBindingSettings { IdleTtlMinutes = 45 },
                verifyCmdApproved: false,
                background: false,
                invocationBuilder: FakeAgy);

            using var doc1 = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(r1));
            string job1 = doc1.RootElement.GetProperty("jobId").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(job1));
            Assert.Equal("new", doc1.RootElement.GetProperty("sessionStatus").GetString());
            Assert.NotNull(store.Get(job1));

            // Round 2: pass job1 as fromJobId -> reuses conv-round-1
            object r2 = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "round 2",
                allowedPaths: [],
                verifyCmd: null,
                channel: "agy",
                timeoutMs: 15_000,
                jobManager: jobManager,
                model: null,
                resumeSessionId: null,
                binding: job1,
                bindingStore: store,
                bindingSettings: new WorkerBindingSettings { IdleTtlMinutes = 45 },
                verifyCmdApproved: false,
                background: false,
                invocationBuilder: FakeAgy);

            using var doc2 = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(r2));
            Assert.Equal("reused", doc2.RootElement.GetProperty("sessionStatus").GetString());
            Assert.Equal("conv-round-1", seenResumeIds[1]);

            // Round 3: unknown fromJobId -> fresh_fallback (not_found), never throws
            object r3 = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "round 3",
                allowedPaths: [],
                verifyCmd: null,
                channel: "agy",
                timeoutMs: 15_000,
                jobManager: jobManager,
                model: null,
                resumeSessionId: null,
                binding: "job-missing-9999",
                bindingStore: store,
                bindingSettings: new WorkerBindingSettings { IdleTtlMinutes = 45 },
                verifyCmdApproved: false,
                background: false,
                invocationBuilder: FakeAgy);

            using var doc3 = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(r3));
            Assert.Equal("fresh_fallback", doc3.RootElement.GetProperty("sessionStatus").GetString());
            Assert.Equal("not_found", doc3.RootElement.GetProperty("fallbackReason").GetString());
            Assert.Null(seenResumeIds[2]);

            // In-flight lease blocks concurrent continuation
            Assert.True(store.TryAcquire(job1, out IDisposable? held));
            try
            {
                var busyEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    WorkerTools.DispatchWorkerCoreAsync(
                        workdir: tempDir,
                        taskSpec: "concurrent",
                        allowedPaths: [],
                        verifyCmd: null,
                        channel: "agy",
                        timeoutMs: 15_000,
                        jobManager: jobManager,
                        model: null,
                        resumeSessionId: null,
                        binding: job1,
                        bindingStore: store,
                        bindingSettings: new WorkerBindingSettings { IdleTtlMinutes = 45 },
                        verifyCmdApproved: false,
                        background: false,
                        invocationBuilder: FakeAgy));
                Assert.Contains("ERR_WORKER_JOB_BUSY", busyEx.Message);
            }
            finally
            {
                held?.Dispose();
            }

            // Public MCP tool schema exposes fromJobId and omits binding
            var server = new McpServer(jobManager: jobManager, workerBindings: store);
            JsonObject? listResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/list",
            });
            JsonObject dispatchTool = listResp!["result"]!["tools"]!.AsArray()
                .OfType<JsonObject>()
                .Single(t => t["name"]?.GetValue<string>() == "dispatch_worker");
            JsonObject props = dispatchTool["inputSchema"]!["properties"]!.AsObject();
            Assert.True(props.ContainsKey("fromJobId"));
            Assert.False(props.ContainsKey("binding"));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
