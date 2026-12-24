using System.Drawing;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
using ComputerMcp.Gui;
using ComputerMcp.Server;
using Xunit;

namespace ComputerMcp.Tests;

[Collection("RuntimeSettingsSerial")]
public sealed class Phase5UiAndProbeTests : IDisposable
{
    private readonly string _tempDir;

    public Phase5UiAndProbeTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase5-{Guid.NewGuid():N}");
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
    public async Task SchemaSlimming_MeetsTokenBudgetAndProvidesMcpAnnotations()
    {
        var server = new McpServer();
        var listResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
        });

        JsonArray tools = listResp!["result"]!["tools"]!.AsArray();
        Assert.Equal(25, tools.Count);

        var report = TokenEstimator.AnalyzeToolSchemas(tools);
        Assert.True(report.TotalEstimatedTokens < 6500,
            $"Expected TotalEstimatedTokens < 6500, got {report.TotalEstimatedTokens} ({report.TotalBytes} bytes)");

        foreach (JsonNode? toolNode in tools)
        {
            JsonObject tool = toolNode!.AsObject();
            string name = tool["name"]!.GetValue<string>();
            JsonObject? ann = tool["annotations"] as JsonObject;
            Assert.NotNull(ann);
            Assert.NotNull(ann!["readOnlyHint"]);
            Assert.NotNull(ann["destructiveHint"]);
            Assert.NotNull(ann["idempotentHint"]);

            if (name is "read_file" or "grep_code" or "find_files" or "list_windows" or "get_screen_snapshot")
            {
                Assert.True(ann["readOnlyHint"]!.GetValue<bool>(), $"{name} should be readOnlyHint=true");
            }
            if (name is "run_cmd" or "write_file" or "fs_ops")
            {
                Assert.True(ann["destructiveHint"]!.GetValue<bool>(), $"{name} should be destructiveHint=true");
            }
        }
    }

    [Fact]
    public void SnapshotTool_SupportsCacheModeDiffModeStructuredContentAndHints()
    {
        ulong fakeHash = 0x0102_0304_0506_0708UL;
        var root = new FakeUiaNode("Window", "Main", 0, 0, 800, 600, [
            new FakeUiaNode("Button", "OK", 10, 10, 80, 30, [])
        ]);
        var engine = new SnapshotEngine(
            new FakeUiaReader(root),
            new FakeOcrProvider(),
            new FakeWindowResolver(new TargetWindowInfo(0x2001, "SparseApp", 1.0, new Rectangle(0, 0, 800, 600))),
            utcNow: () => new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc),
            monotonicMs: () => 1000L,
            strategyCache: new StrategyCache(),
            dhashProvider: _ => fakeHash);

        var gui = new GuiServer(engine, getForegroundWindow: () => 0x2001, sleepMs: _ => { });

        // 1. Sparse UIA with ocrMode=off emits structuredContent + next-step hint
        var r1 = gui.HandleMessage(Call("get_screen_snapshot", new JsonObject { ["ocrMode"] = "off" }))!;
        JsonObject sc1 = r1["result"]!["structuredContent"]!.AsObject();
        Assert.StartsWith("snap_", sc1["snapshotId"]!.GetValue<string>());
        Assert.Equal("ok", sc1["status"]!.GetValue<string>());
        Assert.Equal("L1_UIA", sc1["tier"]!.GetValue<string>());
        Assert.Equal("L1_UIA", sc1["decisionPath"]!.GetValue<string>());
        string t1 = r1["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("ocrMode", t1);

        // 2. cacheMode=skip_if_unchanged overrides legacy forceRefresh=true and short-circuits L0
        var r2 = gui.HandleMessage(Call("get_screen_snapshot", new JsonObject
        {
            ["ocrMode"] = "off",
            ["cacheMode"] = "skip_if_unchanged",
            ["forceRefresh"] = true,
        }))!;
        JsonObject sc2 = r2["result"]!["structuredContent"]!.AsObject();
        Assert.Equal("unchanged", sc2["status"]!.GetValue<string>());
        Assert.Equal("L0(unchanged)", sc2["decisionPath"]!.GetValue<string>());
        string t2 = r2["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("force_refresh", t2);

        // 3. cacheMode=force_refresh overrides legacy skipIfUnchanged=true
        var r3 = gui.HandleMessage(Call("get_screen_snapshot", new JsonObject
        {
            ["ocrMode"] = "off",
            ["cacheMode"] = "force_refresh",
            ["skipIfUnchanged"] = true,
        }))!;
        JsonObject sc3 = r3["result"]!["structuredContent"]!.AsObject();
        Assert.Equal("ok", sc3["status"]!.GetValue<string>());
        Assert.Equal("L0(force)->L1_UIA", sc3["decisionPath"]!.GetValue<string>());

        // 4. diffMode=diff works and overrides legacy diffFromLast=false
        var r4 = gui.HandleMessage(Call("get_screen_snapshot", new JsonObject
        {
            ["ocrMode"] = "off",
            ["diffMode"] = "diff",
            ["diffFromLast"] = false,
        }))!;
        string t4 = r4["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("mode=diff", t4);

        // 5. Invalid enum rejected cleanly
        var bad = gui.HandleMessage(Call("get_screen_snapshot", new JsonObject { ["cacheMode"] = "bogus" }))!;
        Assert.True(bad["result"]!["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task UnknownParams_ReturnDidYouMeanSuggestionsOnGuiAndL1()
    {
        Assert.Equal("ocrMode", ParameterMatcher.SuggestDidYouMean("ocrMod", ["ocrMode", "maxDepth", "windowTitle"]));
        Assert.Equal("command", ParameterMatcher.SuggestDidYouMean("comman", ["command", "shell", "cwd"]));

        var gui = new GuiServer(new SnapshotEngine(), getForegroundWindow: () => 0, sleepMs: _ => { });
        var guiBad = gui.HandleMessage(Call("get_screen_snapshot", new JsonObject { ["ocrMod"] = "off" }))!;
        Assert.True(guiBad["result"]!["isError"]!.GetValue<bool>());
        string guiErr = guiBad["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("did you mean 'ocrMode'", guiErr);

        var server = new McpServer();
        var l1Bad = await server.HandleMessageAsync(Call("run_cmd", new JsonObject { ["comman"] = "echo hi" }));
        Assert.True(l1Bad!["result"]!["isError"]!.GetValue<bool>());
        string l1Err = l1Bad["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("did you mean 'command'", l1Err);
    }

    [Fact]
    public void ListWindows_FiltersMinimizedGhostsAndMatchesTitleOrProcess()
    {
        var normal = new WindowTools.WindowItem(1, "Visual Studio Code", "Code", 10, 100, 100, 1280, 720, false, true);
        var minimized = new WindowTools.WindowItem(2, "Notepad", "notepad", 11, -32000, -32000, 160, 28, true, false);
        var ghost = new WindowTools.WindowItem(3, "Ghost Bar", "app", 12, 50, 50, 160, 28, false, false);
        var empty = new WindowTools.WindowItem(4, "", "helper", 13, 0, 0, 500, 500, false, false);

        // Default excludes minimized, tiny ghost bar, and empty title
        Assert.True(WindowTools.ShouldIncludeWindow(normal));
        Assert.False(WindowTools.ShouldIncludeWindow(minimized));
        Assert.False(WindowTools.ShouldIncludeWindow(ghost));
        Assert.False(WindowTools.ShouldIncludeWindow(empty));

        // includeMinimized=true keeps minimized and ghost
        Assert.True(WindowTools.ShouldIncludeWindow(minimized, includeMinimized: true));
        Assert.True(WindowTools.ShouldIncludeWindow(ghost, includeMinimized: true));

        // titleContains matches both title and process name (case-insensitive)
        Assert.True(WindowTools.ShouldIncludeWindow(normal, titleContains: "studio"));
        Assert.True(WindowTools.ShouldIncludeWindow(normal, titleContains: "CODE"));
        Assert.False(WindowTools.ShouldIncludeWindow(normal, titleContains: "firefox"));
        Assert.True(WindowTools.ShouldIncludeWindow(minimized, includeMinimized: true, titleContains: "note"));
    }

    [Fact]
    public async Task EnvironmentProbe_ReportsThreeLayersAndInjectsIntoInitializeInstructions()
    {
        int calls = 0;
        var probe = new EnvironmentProbe(() =>
        {
            calls++;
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
                new("node", "Node.js", false, null, null),
            };
            var clis = new List<CliProbeEntry>
            {
                new("git", true, "git", "2.48"),
                new("dsh", true, "dsh", "1.0", IsWorkerPool: true),
            };
            var pools = new List<string> { "dsh", "opencode" };
            var tools = new List<ToolProbeEntry>
            {
                new("rg", true, "rg", "14.1", "grep_code fallback", "scoop install ripgrep", "winget install BurntSushi.ripgrep.MSVC"),
                new("fd", false, null, null, "find_files fallback", "scoop install fd", "winget install sharkdp.fd"),
            };
            string summary = EnvironmentProbe.BuildCompactSummary(shells, clis, pools, tools);
            return new EnvironmentReport(DateTimeOffset.UtcNow, shells, runtimes, clis, pools, tools, summary);
        });

        var r1 = probe.GetReport();
        Assert.Equal(1, calls);
        Assert.Contains("os:", r1.CompactSummary);
        Assert.Contains("sh:bash*(pwsh/cmd/direct)", r1.CompactSummary);
        Assert.Contains("workers:dsh/opencode", r1.CompactSummary);
        Assert.Contains("missing:fd", r1.CompactSummary);

        // Cached on subsequent read
        _ = probe.GetReport();
        Assert.Equal(1, calls);

        // Refresh re-probes
        _ = probe.Refresh();
        Assert.Equal(2, calls);

        // Injected dynamically into MCP initialize.instructions
        var server = new McpServer(envProbe: probe);
        var init = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "initialize",
            ["params"] = new JsonObject { ["protocolVersion"] = "2025-03-26" }
        });
        string instructions = init!["result"]!["instructions"]!.GetValue<string>();
        Assert.Contains("L1", instructions);
        Assert.Contains("Env[os:", instructions);
        Assert.Contains("sh:bash*(pwsh/cmd/direct)", instructions);
        Assert.Contains("missing:fd", instructions);
    }

    [Fact]
    public async Task RuntimeSettings_PersistsHotUpdatesAndEnforcesPauseAndProtectedDirs()
    {
        string settingsPath = Path.Combine(_tempDir, "runtime-settings.json");
        var settings = new RuntimeSettings(settingsPath, persistOnChange: true);

        // Defaults when file missing
        Assert.Equal("bash", settings.DefaultShell);
        Assert.Equal("python", settings.PreferredScriptRuntime);
        Assert.True(settings.HighRiskConfirmEnabled);
        Assert.False(settings.Paused);
        Assert.Equal(35, settings.DefaultClickHoldMs);

        bool eventFired = false;
        settings.Changed += _ => eventFired = true;

        var updated = settings.ApplyPatch(new RuntimeSettingsPatch
        {
            DefaultShell = "cmd",
            PreferredScriptRuntime = "node",
            DefaultClickHoldMs = 999, // clamped to 500
            Paused = true,
            ProtectedDirectories = [Path.Combine(_tempDir, "locked")],
        });
        Assert.True(eventFired);
        Assert.Equal("cmd", updated.DefaultShell);
        Assert.Equal("node", updated.PreferredScriptRuntime);
        Assert.Equal(500, updated.DefaultClickHoldMs);
        Assert.True(updated.Paused);
        Assert.True(File.Exists(settingsPath));

        // Strict validation rejects invalid shell
        Assert.Throws<ArgumentException>(() => settings.ApplyPatch(new RuntimeSettingsPatch { DefaultShell = "fish" }));

        // Reload from disk preserves values
        var reloaded = new RuntimeSettings(settingsPath, persistOnChange: true);
        Assert.Equal("cmd", reloaded.DefaultShell);
        Assert.True(reloaded.Paused);

        // Paused McpServer blocks mutating run_cmd with ERR_PAUSED
        var server = new McpServer(settings: settings);
        var pausedResp = await server.HandleMessageAsync(Call("run_cmd", new JsonObject { ["command"] = "echo hi" }));
        Assert.True(pausedResp!["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("ERR_PAUSED", pausedResp["result"]!["content"]![0]!["text"]!.GetValue<string>());

        // Unpause -> uses RuntimeSettings.DefaultShell ("cmd") when shell omitted
        settings.ApplyPatch(new RuntimeSettingsPatch { Paused = false });
        var cmdResp = await server.HandleMessageAsync(Call("run_cmd", new JsonObject { ["command"] = "echo %COMSPEC%" }));
        Assert.Null(cmdResp!["result"]!["isError"]);
        string cmdText = cmdResp["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("cmd", cmdText, StringComparison.OrdinalIgnoreCase);

        // SafetyGuard honors RuntimeSettings.Current.ProtectedDirectories & HighRiskConfirmEnabled
        var prevGlobal = RuntimeSettings.Current;
        try
        {
            RuntimeSettings.Current = settings;
            string lockedFile = Path.Combine(_tempDir, "locked", "secret.txt");
            Assert.False(SafetyGuard.CheckFileMutation(lockedFile, "write").Allowed);

            settings.ApplyPatch(new RuntimeSettingsPatch { HighRiskConfirmEnabled = false });
            Assert.True(SafetyGuard.CheckHighRiskConfirmation("run_cmd", "netsh advfirewall set allprofiles state off", null).Allowed);
        }
        finally
        {
            RuntimeSettings.Current = prevGlobal;
        }
    }

    [Fact]
    public async Task GatewayUiAndApi_EnforcesLoopbackAndBlocksReverseProxyBypass()
    {
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";
        const string staticToken = "phase5-ui-bearer-token";

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = "https://gateway.example.test",
            DataDir = Path.Combine(_tempDir, "gw-data"),
            AuditLogPath = Path.Combine(_tempDir, "gw-audit.jsonl"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        var host = new McpGatewayHost(cfg, password: "pw", staticBearerToken: staticToken, setGlobalSettings: false);
        host.StrategyCache.RecordOutcome("demo.exe", "DemoClass", "L1_UIA", true, 20, 12);
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 1. Direct loopback GET /ui returns embedded zero-CDN HTML
            var uiResp = await client.GetAsync("/ui");
            Assert.Equal(HttpStatusCode.OK, uiResp.StatusCode);
            string html = await uiResp.Content.ReadAsStringAsync();
            Assert.Contains("ComputerMcp 控制台", html);
            Assert.DoesNotContain("https://cdn.", html, StringComparison.OrdinalIgnoreCase);

            // 2. Direct loopback GET/POST /api/settings hot-updates and rejects invalid shell
            var getSettings = JsonNode.Parse(await client.GetStringAsync("/api/settings"))!.AsObject();
            Assert.Equal("bash", getSettings["defaultShell"]!.GetValue<string>());

            var postSettings = await client.PostAsync("/api/settings",
                new StringContent("{\"defaultShell\":\"pwsh\",\"edgeGlowEnabled\":false}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, postSettings.StatusCode);
            Assert.Equal("pwsh", host.Settings.DefaultShell);
            Assert.False(host.Settings.EdgeGlowEnabled);

            var badSettings = await client.PostAsync("/api/settings",
                new StringContent("{\"defaultShell\":\"invalid_sh\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, badSettings.StatusCode);

            // 3. Direct loopback /api/env, /api/overview, and /api/strategy (GET + POST /api/strategy/reset)
            var envJson = JsonNode.Parse(await client.GetStringAsync("/api/env"))!.AsObject();
            Assert.NotNull(envJson["shells"]);
            Assert.NotNull(envJson["clis"]);
            Assert.NotNull(envJson["tools"]);

            var ovJson = JsonNode.Parse(await client.GetStringAsync("/api/overview"))!.AsObject();
            Assert.NotNull(ovJson["health"]!["routes"]);
            Assert.NotNull(ovJson["tokens"]!["totals"]);

            var scBefore = JsonNode.Parse(await client.GetStringAsync("/api/strategy"))!.AsObject();
            Assert.Equal(1, scBefore["count"]!.GetValue<int>());

            var resetResp = await client.PostAsync("/api/strategy/reset",
                new StringContent("{\"all\":true}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);
            Assert.Equal(0, host.StrategyCache.ProfileCount);

            // Deprecated /api/strategy-cache endpoints must be removed (404/405)
            var legacyGet = await client.GetAsync("/api/strategy-cache");
            Assert.Equal(HttpStatusCode.NotFound, legacyGet.StatusCode);
            var legacyDel = await client.DeleteAsync("/api/strategy-cache");
            Assert.True(legacyDel.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);

            // 4. Reverse-proxy headers MUST block unauthenticated access even from loopback IP
            foreach (string hdr in new[] { "X-Forwarded-For", "X-Real-IP", "Forwarded" })
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
                req.Headers.TryAddWithoutValidation(hdr, hdr == "Forwarded" ? "for=203.0.113.10" : "203.0.113.10");
                var proxiedResp = await client.SendAsync(req);
                Assert.Equal(HttpStatusCode.Unauthorized, proxiedResp.StatusCode);
            }

            // 5. Public Host header GET /ui serves login-capable static HTML; control-plane /api/settings requires admin session
            using (var pubReq = new HttpRequestMessage(HttpMethod.Get, "/ui"))
            {
                pubReq.Headers.Host = "gateway.example.test";
                var pubUi = await client.SendAsync(pubReq);
                Assert.Equal(HttpStatusCode.OK, pubUi.StatusCode);
                Assert.Contains("authOverlay", await pubUi.Content.ReadAsStringAsync());
            }

            // 6. Cross-origin loopback POST rejected with 403
            using (var csrfReq = new HttpRequestMessage(HttpMethod.Post, "/api/settings")
            {
                Content = new StringContent("{\"paused\":true}", Encoding.UTF8, "application/json"),
            })
            {
                csrfReq.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
                var csrfResp = await client.SendAsync(csrfReq);
                Assert.Equal(HttpStatusCode.Forbidden, csrfResp.StatusCode);
            }

            // 7. Data-plane MCP Bearer token MUST NEVER authorize control-plane /api/settings (strict auth separation)
            using (var bearerOnAdminReq = new HttpRequestMessage(HttpMethod.Get, "/api/settings"))
            {
                bearerOnAdminReq.Headers.Host = "gateway.example.test";
                bearerOnAdminReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.10");
                bearerOnAdminReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staticToken);
                var bearerOnAdminResp = await client.SendAsync(bearerOnAdminReq);
                Assert.Equal(HttpStatusCode.Unauthorized, bearerOnAdminResp.StatusCode);
            }

            // 8. Admin session cookie (from /api/admin/auth/setup) authorizes proxied /api/settings
            var setupResp = await client.PostAsync("/api/admin/auth/setup",
                new StringContent("{\"username\":\"admin\",\"password\":\"StrongAdmin!234\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, setupResp.StatusCode);
            string setCookie = setupResp.Headers.GetValues("Set-Cookie").First();
            string cookiePair = setCookie.Split(';')[0];

            using (var authedReq = new HttpRequestMessage(HttpMethod.Get, "/api/settings"))
            {
                authedReq.Headers.Host = "gateway.example.test";
                authedReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.10");
                authedReq.Headers.TryAddWithoutValidation("Cookie", cookiePair);
                var authedResp = await client.SendAsync(authedReq);
                Assert.Equal(HttpStatusCode.OK, authedResp.StatusCode);
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static JsonObject Call(string toolName, JsonObject args) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = 1,
        ["method"] = "tools/call",
        ["params"] = new JsonObject
        {
            ["name"] = toolName,
            ["arguments"] = args,
        }
    };

    private sealed class FakeUiaReader(IUiaNode root) : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => root;
    }

    private sealed class FakeWindowResolver(TargetWindowInfo info) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => info;
    }

    private sealed class FakeOcrProvider : IOcrProvider
    {
        public OcrRecognitionResult Recognize(Rectangle bounds) =>
            new(OcrProvider.StatusSkipped, Array.Empty<OcrTextItem>());
    }

    private sealed class FakeUiaNode(string role, string name, double x, double y, double w, double h, IReadOnlyList<IUiaNode> children) : IUiaNode
    {
        public string Name => name;
        public string Role => role;
        public string Value => string.Empty;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable => true;
        public double RectX => x;
        public double RectY => y;
        public double RectWidth => w;
        public double RectHeight => h;
        public IEnumerable<IUiaNode> GetChildren() => children;
    }
}
