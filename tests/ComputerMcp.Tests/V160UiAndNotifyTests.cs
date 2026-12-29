// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

using System.Net;
using System.Net.Http;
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

public sealed class V160UiAndNotifyTests : IDisposable
{
    private readonly string _tempDir;

    public V160UiAndNotifyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-v160-ui-{Guid.NewGuid():N}");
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

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private (McpGatewayHost Host, GatewayConfig Config, string BaseUrl, string Token) CreateTestGateway(
        Action<string, string>? toastSpy = null,
        string? auditLogPath = null)
    {
        int port = GetFreePort();
        string token = "tok-v160-" + Guid.NewGuid().ToString("N");
        string dataDir = Path.Combine(_tempDir, $"gw-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dataDir);
        string audit = auditLogPath ?? Path.Combine(dataDir, "audit.jsonl");

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = "https://v160.example.test",
            DataDir = dataDir,
            AuditLogPath = audit,
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        var host = new McpGatewayHost(
            cfg,
            password: "pw",
            staticBearerToken: token,
            setGlobalSettings: false,
            notifyToastSender: toastSpy);
        return (host, cfg, $"http://127.0.0.1:{port}", token);
    }

    private static async Task<JsonObject> PostMcpAsync(
        HttpClient client,
        string path,
        string token,
        JsonObject rpcBody,
        string? sessionId = null,
        string? userAgent = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(rpcBody.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (!string.IsNullOrWhiteSpace(sessionId))
            req.Headers.TryAddWithoutValidation("Mcp-Session-Id", sessionId);
        if (!string.IsNullOrWhiteSpace(userAgent))
            req.Headers.TryAddWithoutValidation("User-Agent", userAgent);

        using HttpResponseMessage resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        string raw = await resp.Content.ReadAsStringAsync();
        return JsonNode.Parse(raw)!.AsObject();
    }

    // ------------------------------------------------------------------
    // 1. Dynamic Endpoint Groups
    // ------------------------------------------------------------------

    [Fact]
    public void RuntimeSettings_DefaultGroupsAndValidation()
    {
        string path = Path.Combine(_tempDir, "settings-groups.json");
        var settings = new RuntimeSettings(path, persistOnChange: true);
        IReadOnlyList<EndpointGroupConfig> defaults = settings.EndpointGroups;

        Assert.Equal(2, defaults.Count);
        EndpointGroupConfig computer = defaults.First(g => g.Path == "/computer");
        Assert.True(computer.Enabled);
        Assert.True(computer.InjectWorkspaceRules);
        Assert.True(computer.SafetyGuardEnabled);
        Assert.Equal(6, computer.EnabledModules.Count);

        EndpointGroupConfig gui = defaults.First(g => g.Path == "/gui");
        Assert.True(gui.Enabled);
        Assert.False(gui.InjectWorkspaceRules);
        Assert.Single(gui.EnabledModules);
        Assert.Contains("gui", gui.EnabledModules);

        // Reject reserved and malformed slugs
        foreach (string bad in new[] { "/ui", "/api", "/oauth", "/health", "/approve", "/bad/nested", "/", "/UPPER!" })
        {
            Assert.False(EndpointGroupConfig.TryValidatePath(bad, out _, out _), $"Expected '{bad}' to be rejected");
        }

        Assert.True(EndpointGroupConfig.TryValidatePath("/code-1_a", out string norm, out _));
        Assert.Equal("/code-1_a", norm);

        // Persists new fields (timeouts + global rule filenames)
        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            DefaultRunCmdTimeoutMs = 22_000,
            DefaultWorkerTimeoutMs = 18_000,
            GlobalRuleFilenames = ["GEMINI.md", "CUSTOM.md", "../escape.md"],
        });

        var reloaded = new RuntimeSettings(path, persistOnChange: false);
        Assert.Equal(22_000, reloaded.DefaultRunCmdTimeoutMs);
        Assert.Equal(18_000, reloaded.DefaultWorkerTimeoutMs);
        Assert.Contains("GEMINI.md", reloaded.GlobalRuleFilenames);
        Assert.Contains("CUSTOM.md", reloaded.GlobalRuleFilenames);
        Assert.Contains("escape.md", reloaded.GlobalRuleFilenames);
    }

    [Fact]
    public async Task Gateway_DynamicEndpointGroups_CrudAndLiveEnforcement()
    {
        var (host, _, baseUrl, token) = CreateTestGateway();
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 1. Default /gui endpoint lists ONLY GUI tools & rejects run_cmd
            JsonObject guiList = await PostMcpAsync(client, "/gui", token, new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/list",
            });
            var guiToolNames = guiList["result"]!["tools"]!.AsArray()
                .Select(n => n!["name"]!.GetValue<string>()).ToList();
            Assert.Contains("get_screen_snapshot", guiToolNames);
            Assert.DoesNotContain("run_cmd", guiToolNames);
            Assert.DoesNotContain("read_file", guiToolNames);

            JsonObject guiDenied = await PostMcpAsync(client, "/gui/mcp", token, new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 2,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject { ["command"] = "echo hi" },
                }
            });
            Assert.True(guiDenied["result"]!["isError"]!.GetValue<bool>());
            Assert.Contains("ERR_TOOL_DISABLED_IN_GROUP", guiDenied["result"]!["content"]![0]!["text"]!.GetValue<string>());

            // 2. Reject reserved path on POST /api/groups
            var badCreate = await client.PostAsync("/api/groups",
                new StringContent("{\"path\":\"/ui\",\"name\":\"Bad\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, badCreate.StatusCode);

            // 3. Create custom /code group dynamically (restrict disabledTools + allowedModelPools)
            var createBody = new JsonObject
            {
                ["path"] = "/code",
                ["name"] = "代码端",
                ["enabled"] = true,
                ["enabledModules"] = new JsonArray("file", "search", "shell", "worker"),
                ["disabledTools"] = new JsonArray("fs_ops"),
                ["safetyGuardEnabled"] = false,
                ["injectWorkspaceRules"] = false,
                ["allowedModelPools"] = new JsonArray("free"),
            };
            var createResp = await client.PostAsync("/api/groups",
                new StringContent(createBody.ToJsonString(), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);

            // 4. Immediately callable on both /code and /code/mcp without restart
            JsonObject codeList = await PostMcpAsync(client, "/code/mcp", token, new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 3,
                ["method"] = "tools/list",
            });
            var codeTools = codeList["result"]!["tools"]!.AsArray()
                .Select(n => n!["name"]!.GetValue<string>()).ToList();
            Assert.Contains("read_file", codeTools);
            Assert.Contains("run_cmd", codeTools);
            Assert.Contains("dispatch_worker", codeTools);
            Assert.DoesNotContain("fs_ops", codeTools);
            Assert.DoesNotContain("get_screen_snapshot", codeTools);

            // 5. safetyGuardEnabled=false STILL blocks hard power control & secret spec
            JsonObject powerBlocked = await PostMcpAsync(client, "/code", token, new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 4,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject { ["command"] = "shutdown /r /t 0" },
                }
            });
            Assert.True(powerBlocked["result"]!["isError"]!.GetValue<bool>());
            Assert.Contains("POWER_CONTROL_BLOCKED", powerBlocked["result"]!["content"]![0]!["text"]!.GetValue<string>());

            // 6. allowedModelPools rejects disallowed pool with ERR_WORKER_POOL_NOT_ALLOWED_IN_GROUP
            JsonObject poolBlocked = await PostMcpAsync(client, "/code", token, new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 5,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "dispatch_worker",
                    ["arguments"] = new JsonObject
                    {
                        ["workdir"] = _tempDir,
                        ["taskSpec"] = "echo test",
                        ["tier"] = "deep",
                    },
                }
            });
            Assert.True(poolBlocked["result"]!["isError"]!.GetValue<bool>());
            Assert.Contains("ERR_WORKER_POOL_NOT_ALLOWED_IN_GROUP", poolBlocked["result"]!["content"]![0]!["text"]!.GetValue<string>());

            // 7. Reject deleting built-in /computer
            var delComp = await client.DeleteAsync("/api/groups/computer");
            Assert.Equal(HttpStatusCode.BadRequest, delComp.StatusCode);

            // 8. Delete custom /code -> immediately returns 404
            var delCode = await client.DeleteAsync("/api/groups/code");
            Assert.Equal(HttpStatusCode.OK, delCode.StatusCode);

            using var goneReq = new HttpRequestMessage(HttpMethod.Post, "/code")
            {
                Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"ping\"}", Encoding.UTF8, "application/json"),
            };
            goneReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var goneResp = await client.SendAsync(goneReq);
            Assert.Equal(HttpStatusCode.NotFound, goneResp.StatusCode);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task McpServer_SafetyGuardDisabled_BypassesApprovalQueue_StillBlocksPowerControlAndSecrets()
    {
        var queue = new ApprovalQueue(waitTimeout: TimeSpan.FromMilliseconds(50));
        var server = new McpServer(
            settings: new RuntimeSettings(Path.Combine(_tempDir, "sg-off.json"), persistOnChange: true),
            approvalQueue: queue);

        var unsafeGroup = new EndpointGroupConfig
        {
            Path = "/agent",
            Name = "External Agent",
            Enabled = true,
            EnabledModules = ["shell", "worker", "file"],
            SafetyGuardEnabled = false,
            InjectWorkspaceRules = false,
        };

        // Soft rule injection is disabled
        string ruleDir = Path.Combine(_tempDir, "rule-proj");
        Directory.CreateDirectory(ruleDir);
        File.WriteAllText(Path.Combine(ruleDir, "AGENTS.md"), "SECRET_RULE_MARKER", Encoding.UTF8);
        string targetFile = Path.Combine(ruleDir, "hello.txt");
        File.WriteAllText(targetFile, "world", Encoding.UTF8);

        var readResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "read_file",
                ["arguments"] = new JsonObject { ["path"] = targetFile },
            }
        }, sessionId: "s-no-rules", origin: "remote", group: unsafeGroup);

        string readText = readResp!["result"]!["content"]!.ToJsonString();
        Assert.DoesNotContain("SECRET_RULE_MARKER", readText);
        Assert.DoesNotContain("_workspace_rules", readText);

        // Hard power control block ALWAYS enforced
        var pwrResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "run_cmd",
                ["arguments"] = new JsonObject { ["command"] = "reboot" },
            }
        }, sessionId: "s-no-rules", origin: "remote", group: unsafeGroup);
        Assert.True(pwrResp!["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("POWER_CONTROL_BLOCKED", pwrResp["result"]!["content"]![0]!["text"]!.GetValue<string>());

        // Secret scanning in worker spec ALWAYS enforced
        var secResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 3,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "dispatch_worker",
                ["arguments"] = new JsonObject
                {
                    ["workdir"] = _tempDir,
                    ["taskSpec"] = "use key sk-" + "1234567890abcdefghijklmnop",
                },
            }
        }, sessionId: "s-no-rules", origin: "remote", group: unsafeGroup);
        Assert.True(secResp!["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("WORKER_SECRET_IN_SPEC", secResp["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    // ------------------------------------------------------------------
    // 2. Custom Named Model Pools
    // ------------------------------------------------------------------

    [Fact]
    public async Task Gateway_CustomModelPools_CrudAndOrdering()
    {
        var (host, _, baseUrl, token) = CreateTestGateway();
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // Defaults include coding / deep / free
            var getInit = JsonNode.Parse(await client.GetStringAsync("/api/workers/pools"))!.AsObject();
            var initNames = getInit["pools"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()).ToList();
            Assert.Contains("coding", initNames);
            Assert.Contains("deep", initNames);
            Assert.Contains("free", initNames);

            // Reject invalid pool name
            var badResp = await client.PostAsync("/api/workers/pools",
                new StringContent("{\"name\":\"bad name!\",\"targets\":[]}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

            // Create custom pool
            var postResp = await client.PostAsync("/api/workers/pools",
                new StringContent("{\"name\":\"fast-review\",\"description\":\"快速评审\",\"targets\":[{\"channel\":\"dsh\"},{\"channel\":\"agy\",\"model\":\"gemini-helium-high\"}]}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, postResp.StatusCode);
            Assert.NotNull(host.Settings.WorkerPolicy.FindTier("fast-review"));

            // Update target ordering via PUT
            var putResp = await client.PutAsync("/api/workers/pools/fast-review",
                new StringContent("{\"description\":\"已重排\",\"targets\":[{\"channel\":\"agy\",\"model\":\"gemini-helium-high\"},{\"channel\":\"opencode\"}]}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
            var updated = host.Settings.WorkerPolicy.FindTier("fast-review")!;
            Assert.Equal("已重排", updated.Description);
            Assert.Equal("agy", updated.Targets[0].Channel);
            Assert.Equal("opencode", updated.Targets[1].Channel);

            // Can reference custom pool in /api/groups
            var grpResp = await client.PostAsync("/api/groups",
                new StringContent("{\"path\":\"/review\",\"name\":\"Review\",\"enabled\":true,\"enabledModules\":[\"worker\"],\"allowedModelPools\":[\"fast-review\"]}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, grpResp.StatusCode);
            Assert.NotNull(host.Settings.FindEndpointGroup("/review"));

            // Delete custom pool
            var delResp = await client.DeleteAsync("/api/workers/pools/fast-review");
            Assert.Equal(HttpStatusCode.OK, delResp.StatusCode);
            Assert.Null(host.Settings.WorkerPolicy.FindTier("fast-review"));

            _ = token;
        }
        finally
        {
            await app.StopAsync();
        }
    }

    // ------------------------------------------------------------------
    // 3. StrategyCache v2 Decision Table API & Pinning
    // ------------------------------------------------------------------

    [Fact]
    public async Task StrategyCacheV2_PinOverridesDemotion_AndHttpApiRoundTrip()
    {
        var (host, _, baseUrl, _) = CreateTestGateway();
        host.StrategyCache.RecordMethodOutcome("demo.exe", "MainWnd", "Button", ExecutionMethods.UiaInvoke, false, 10);
        host.StrategyCache.RecordMethodOutcome("demo.exe", "MainWnd", "Button", ExecutionMethods.UiaInvoke, false, 10);
        Assert.True(host.StrategyCache.IsMethodDemoted("demo.exe", "MainWnd", "Button", ExecutionMethods.UiaInvoke));
        Assert.Equal(ExecutionMethods.BgMessage, host.StrategyCache.RecommendExecutionMethod("demo.exe", "MainWnd", "Button"));

        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // GET /api/strategy lists entry with demotedMethods
            var list1 = JsonNode.Parse(await client.GetStringAsync("/api/strategy?q=demo"))!.AsObject();
            Assert.Equal(1, list1["count"]!.GetValue<int>());
            var item0 = list1["items"]![0]!.AsObject();
            string key = item0["key"]!.GetValue<string>();
            Assert.Contains(ExecutionMethods.UiaInvoke, item0["demotedMethods"]!.AsArray().Select(n => n!.GetValue<string>()));

            // Pin uia_invoke -> honored FIRST & overrides IsMethodDemoted
            var pinResp = await client.PostAsync("/api/strategy/pin",
                new StringContent(JsonSerializer.Serialize(new { key, lockedMethod = ExecutionMethods.UiaInvoke }), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, pinResp.StatusCode);
            Assert.Equal(ExecutionMethods.UiaInvoke, host.StrategyCache.RecommendExecutionMethod("demo.exe", "MainWnd", "Button"));
            Assert.False(host.StrategyCache.IsMethodDemoted("demo.exe", "MainWnd", "Button", ExecutionMethods.UiaInvoke));

            // Export JSON
            string exported = await client.GetStringAsync("/api/strategy/export");
            Assert.Contains("lockedMethod", exported, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("uia_invoke", exported);

            // Reset single entry
            var resetOne = await client.PostAsync("/api/strategy/reset",
                new StringContent(JsonSerializer.Serialize(new { key }), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, resetOne.StatusCode);
            Assert.Equal(0, host.StrategyCache.ProfileCount);

            // Import back (merge mode)
            var importResp = await client.PostAsync("/api/strategy/import",
                new StringContent(JsonSerializer.Serialize(new { json = exported, replace = true }), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, importResp.StatusCode);
            Assert.Equal(1, host.StrategyCache.ProfileCount);
            Assert.Equal(ExecutionMethods.UiaInvoke, host.StrategyCache.RecommendExecutionMethod("demo.exe", "MainWnd", "Button"));

            // Unpin -> reverts to demoted fallback (bg_message)
            var unpinResp = await client.PostAsync("/api/strategy/pin",
                new StringContent(JsonSerializer.Serialize(new { key, lockedMethod = (string?)null }), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, unpinResp.StatusCode);
            Assert.Equal(ExecutionMethods.BgMessage, host.StrategyCache.RecommendExecutionMethod("demo.exe", "MainWnd", "Button"));

            // Reset all
            var resetAll = await client.PostAsync("/api/strategy/reset",
                new StringContent("{\"all\":true}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, resetAll.StatusCode);
            Assert.Equal(0, host.StrategyCache.ProfileCount);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    // ------------------------------------------------------------------
    // 4. 5-Tab /ui Console & Audit Summary API
    // ------------------------------------------------------------------

    [Fact]
    public async Task SettingsUi_HasFiveChineseTabs_ZeroCdn_AndAuditRecentWorks()
    {
        string html = SettingsUiPage.Html;
        Assert.Contains("ComputerMcp 控制台", html);
        Assert.Contains("ComputerMcp Console", html);
        Assert.Contains("id=\"btnLang\"", html);
        Assert.Contains("const I18N =", html);
        Assert.Contains("data-tab=\"overview\"", html);
        Assert.Contains("data-tab=\"groups\"", html);
        Assert.Contains("data-tab=\"models\"", html);
        Assert.Contains("data-tab=\"strategy\"", html);
        Assert.Contains("data-tab=\"settings\"", html);
        Assert.Contains("概览", html);
        Assert.Contains("分组", html);
        Assert.Contains("模型", html);
        Assert.Contains("决策", html);
        Assert.Contains("设置", html);
        Assert.Contains("安全护栏已关闭", html);
        Assert.DoesNotContain("https://cdn.", html, StringComparison.OrdinalIgnoreCase);

        string auditPath = Path.Combine(_tempDir, "audit-summary.jsonl");
        var logger = new ComputerMcp.Core.AuditLogger(auditPath);
        logger.LogDone("read_file", new JsonObject { ["path"] = "a.cs" }, 12, ok: true, tier: "L1_CLI");
        logger.LogDone("run_cmd", new JsonObject { ["command"] = "shutdown /r" }, 2, ok: false, tier: "L1_CLI", error: "[POWER_CONTROL_BLOCKED] token=sk-" + "secret1234567890abcdef");

        var (host, _, baseUrl, _) = CreateTestGateway(auditLogPath: auditPath);
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
            var resp = JsonNode.Parse(await client.GetStringAsync("/api/audit/recent?limit=10"))!.AsObject();
            Assert.Equal(2, resp["total"]!.GetValue<int>());
            Assert.Equal(1, resp["errors"]!.GetValue<int>());
            Assert.Equal(1, resp["blocked"]!.GetValue<int>());
            string dumped = resp.ToJsonString();
            Assert.DoesNotContain("sk-" + "secret1234567890abcdef", dumped);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    // ------------------------------------------------------------------
    // 5. Notification Caller Attribution
    // ------------------------------------------------------------------

    [Fact]
    public void JobNotifier_FormatsCallerAttributionAndTemplateVars()
    {
        var attr = new CallerAttribution(
            CallerClient: "claude-code/1.2.3",
            EndpointGroup: "/code",
            ToolName: "dispatch_worker",
            WorkerChannel: "agy",
            WorkerTier: "coding",
            BindingAlias: "dev-main",
            TaskPreview: "Refactor router with token=sk-" + "supersecret1234567890");

        var info = new JobCompletionInfo(
            JobId: "job-99",
            Label: "worker:agy",
            WorkingDirectory: _tempDir,
            Status: JobStatus.Completed,
            ExitCode: 0,
            Elapsed: TimeSpan.FromSeconds(42.3),
            StdoutTail: "done ok",
            StderrTail: "",
            IsBackground: true,
            Attribution: attr);

        var (title, text) = JobNotifier.FormatJobCompletion(info);
        Assert.Contains("完成", title);
        Assert.Contains("来源：claude-code/1.2.3 (/code)", text);
        Assert.Contains("通道：agy | 池：coding | 绑定：dev-main", text);
        Assert.Contains("摘要：", text);
        Assert.DoesNotContain("sk-" + "supersecret1234567890", text);

        var payload = new NotificationPayload(
            Title: title,
            Text: text,
            Event: "job_completed",
            ExtraVars: new Dictionary<string, string>
            {
                ["callerClient"] = "claude-code/1.2.3",
                ["endpointGroup"] = "/code",
                ["workerChannel"] = "agy",
                ["workerTier"] = "coding",
                ["bindingAlias"] = "dev-main",
            });
        string rendered = JobNotifier.RenderJsonTemplate(
            "{\"src\":\"{{callerClient}}\",\"grp\":\"{{endpointGroup}}\",\"ch\":\"{{workerChannel}}\",\"pool\":\"{{workerTier}}\",\"bind\":\"{{bindingAlias}}\"}",
            payload);
        using var doc = JsonDocument.Parse(rendered);
        Assert.Equal("claude-code/1.2.3", doc.RootElement.GetProperty("src").GetString());
        Assert.Equal("/code", doc.RootElement.GetProperty("grp").GetString());
        Assert.Equal("agy", doc.RootElement.GetProperty("ch").GetString());
        Assert.Equal("coding", doc.RootElement.GetProperty("pool").GetString());
        Assert.Equal("dev-main", doc.RootElement.GetProperty("bind").GetString());
    }

    [Fact]
    public async Task Gateway_ApprovalAndClientAttribution_EndToEnd()
    {
        var toastMessages = new List<(string Title, string Text)>();
        var tcsNotified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var (host, _, baseUrl, token) = CreateTestGateway(toastSpy: (title, text) =>
        {
            toastMessages.Add((title, text));
            tcsNotified.TrySetResult();
        });
        host.Settings.ApplyPatch(new RuntimeSettingsPatch
        {
            HighRiskConfirmEnabled = true,
            Notifications = new NotificationSettings
            {
                Enabled = true,
                MinElapsedSec = 0,
                Events = ["job_completed", "job_failed", "approval_required"],
                Channels =
                [
                    new NotificationChannelConfig { Id = "t1", Name = "Toast", Type = "toast", Enabled = true },
                ],
            },
        });

        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 1. Initialize handshake records clientInfo.name + version
            await PostMcpAsync(client, "/computer", token, new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "initialize",
                ["params"] = new JsonObject
                {
                    ["protocolVersion"] = "2025-03-26",
                    ["clientInfo"] = new JsonObject { ["name"] = "my-desktop-agent", ["version"] = "2.0.1" },
                }
            }, sessionId: "sess-attr-1");

            // 2. Trigger high-risk approval (HKLM query doesn't execute; it immediately enqueues approval)
            JsonObject aprResp = await PostMcpAsync(client, "/computer", token, new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 2,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject { ["command"] = "reg query HKLM\\Software" },
                }
            }, sessionId: "sess-attr-1");
            Assert.True(aprResp["result"]!["isError"]!.GetValue<bool>());
            Assert.Contains("ERR_APPROVAL_REQUIRED", aprResp["result"]!["content"]![0]!["text"]!.GetValue<string>());

            // Wait briefly for fire-and-forget toast notification
            await Task.WhenAny(tcsNotified.Task, Task.Delay(3000));
            Assert.NotEmpty(toastMessages);
            Assert.Contains(toastMessages, m =>
                m.Text.Contains("来源：my-desktop-agent/2.0.1 (/computer)", StringComparison.Ordinal));

            // Approval record API also exposes attribution
            var approvals = JsonNode.Parse(await client.GetStringAsync("/api/approvals"))!.AsObject();
            var item = approvals["items"]![0]!.AsObject();
            Assert.Equal("my-desktop-agent/2.0.1", item["callerClient"]!.GetValue<string>());
            Assert.Equal("/computer", item["endpointGroup"]!.GetValue<string>());
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task McpServer_Keeps25ToolsAndUnder5200TokenBudget()
    {
        var server = new McpServer();
        var resp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
        });
        JsonArray tools = resp!["result"]!["tools"]!.AsArray();
        Assert.Equal(25, tools.Count);
        var report = TokenEstimator.AnalyzeToolSchemas(tools);
        Assert.True(report.TotalEstimatedTokens < 5200,
            $"Expected TotalEstimatedTokens < 5200, got {report.TotalEstimatedTokens}");
    }

    [Fact]
    public void SettingsUi_AssembledFromEmbeddedResources_HasModernFeaturesAndCompatibility()
    {
        string html = SettingsUiPage.Html;
        Assert.False(string.IsNullOrWhiteSpace(html));
        Assert.DoesNotContain("/*__CMCP_CSS__*/", html, StringComparison.Ordinal);
        Assert.DoesNotContain("/*__CMCP_JS__*/", html, StringComparison.Ordinal);
        Assert.DoesNotContain("__CMCP_VERSION__", html, StringComparison.Ordinal);
        Assert.Contains($"v{ComputerMcp.Core.AppVersion.Current}", html, StringComparison.Ordinal);

        // Theme toggle & modern CSS polish
        Assert.Contains("data-theme=\"dark\"", html);
        Assert.Contains("[data-theme=\"light\"]", html);
        Assert.Contains("id=\"btnTheme\"", html);
        Assert.Contains("toggleTheme()", html);
        Assert.Contains("font-variant-numeric: tabular-nums", html);
        Assert.Contains("backdrop-filter: blur(12px)", html);
        Assert.Contains("scrollbar-width: none", html);

        // Hash routing
        Assert.Contains("history.replaceState", html);
        Assert.Contains("hashchange", html);

        // Global approval banner & horizontal approval buttons
        Assert.Contains("id=\"globalApprovalBanner\"", html);
        Assert.Contains(".approval-actions", html);
        Assert.Contains("flex-wrap: nowrap", html);
        Assert.Contains("<div class=\"approval-actions\">", html);

        // Logs filters
        Assert.Contains("id=\"logsErrorsOnly\"", html);
        Assert.Contains("id=\"logsToolFilter\"", html);

        // Jobs copy & fromJobId wording cleanup
        Assert.Contains("copyJobId", html);
        Assert.Contains("fromJobId", html);
        Assert.DoesNotContain("Worker 会话绑定", html);
        Assert.DoesNotContain("Worker binding idle TTL", html);

        // Visibility-aware polling & render signature anti-flicker
        Assert.Contains("visibilitychange", html);
        Assert.Contains("document.hidden", html);
        Assert.Contains("lastRenderSig", html);

        // Settings dirty hint & Escape shortcut
        Assert.Contains("id=\"settingsDirtyHint\"", html);
        Assert.Contains("'Escape'", html);
    }

    [Fact]
    public async Task SettingsUi_GetUi_ReturnsETagAndHonorsIfNoneMatch304()
    {
        Assert.False(string.IsNullOrWhiteSpace(SettingsUiPage.ETag));
        Assert.StartsWith("\"", SettingsUiPage.ETag, StringComparison.Ordinal);
        Assert.EndsWith("\"", SettingsUiPage.ETag, StringComparison.Ordinal);

        var (host, _, baseUrl, _) = CreateTestGateway();
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 1. Fresh GET /ui returns 200 with ETag and Cache-Control: no-cache
            using var resp1 = await client.GetAsync("/ui");
            Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
            Assert.NotNull(resp1.Headers.ETag);
            Assert.Equal(SettingsUiPage.ETag, resp1.Headers.ETag!.Tag);
            Assert.True(resp1.Headers.CacheControl?.NoCache == true, "Expected Cache-Control: no-cache");
            string body1 = await resp1.Content.ReadAsStringAsync();
            Assert.Contains("ComputerMcp 控制台", body1);

            // 2. Exact If-None-Match -> 304 Not Modified with Cache-Control: no-cache and empty body
            using (var req304 = new HttpRequestMessage(HttpMethod.Get, "/ui"))
            {
                req304.Headers.TryAddWithoutValidation("If-None-Match", SettingsUiPage.ETag);
                using var resp304 = await client.SendAsync(req304);
                Assert.Equal(HttpStatusCode.NotModified, resp304.StatusCode);
                Assert.True(resp304.Headers.CacheControl?.NoCache == true);
                Assert.Equal(SettingsUiPage.ETag, resp304.Headers.ETag?.Tag);
                Assert.Empty(await resp304.Content.ReadAsStringAsync());
            }

            // 3. Weak If-None-Match -> 304 Not Modified
            using (var reqWeak = new HttpRequestMessage(HttpMethod.Get, "/ui"))
            {
                reqWeak.Headers.TryAddWithoutValidation("If-None-Match", "W/" + SettingsUiPage.ETag);
                using var respWeak = await client.SendAsync(reqWeak);
                Assert.Equal(HttpStatusCode.NotModified, respWeak.StatusCode);
            }

            // 4. Non-matching If-None-Match -> 200 OK
            using (var reqMiss = new HttpRequestMessage(HttpMethod.Get, "/ui"))
            {
                reqMiss.Headers.TryAddWithoutValidation("If-None-Match", "\"deadbeef0000\"");
                using var respMiss = await client.SendAsync(reqMiss);
                Assert.Equal(HttpStatusCode.OK, respMiss.StatusCode);
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
