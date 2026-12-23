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

public sealed class Phase6NotifyAndAuditTests : IDisposable
{
    private readonly string _tempDir;

    public Phase6NotifyAndAuditTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase6-{Guid.NewGuid():N}");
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
    public void RuntimeSettings_NotificationDefaultsNormalizationAndLegacyFallback()
    {
        string path = Path.Combine(_tempDir, "runtime-settings.json");
        var settings = new RuntimeSettings(path, persistOnChange: true);

        NotificationSettings defaults = settings.Notifications;
        Assert.True(defaults.Enabled);
        Assert.Equal(20, defaults.MinElapsedSec);
        Assert.Equal(new[] { "job_completed", "job_failed" }, defaults.Events);
        Assert.Single(defaults.Channels);
        Assert.Equal("local-toast", defaults.Channels[0].Id);
        Assert.Equal("Windows Toast", defaults.Channels[0].Name);
        Assert.Equal("toast", defaults.Channels[0].Type);
        Assert.True(defaults.Channels[0].Enabled);

        // Legacy JSON missing "notifications" falls back to defaults
        string legacyPath = Path.Combine(_tempDir, "legacy-settings.json");
        File.WriteAllText(legacyPath, """
            {
              "defaultShell": "pwsh",
              "paused": false
            }
            """, Encoding.UTF8);
        var legacy = new RuntimeSettings(legacyPath, persistOnChange: false);
        Assert.Equal("pwsh", legacy.DefaultShell);
        Assert.True(legacy.Notifications.Enabled);
        Assert.Equal(20, legacy.Notifications.MinElapsedSec);
        Assert.Single(legacy.Notifications.Channels);
        Assert.Equal("local-toast", legacy.Notifications.Channels[0].Id);

        // Explicit empty channel list is preserved (no fallback to fake external route)
        string emptyChannelsPath = Path.Combine(_tempDir, "empty-channels.json");
        File.WriteAllText(emptyChannelsPath, """
            {
              "notifications": {
                "enabled": true,
                "minElapsedSec": 10,
                "events": ["job_completed"],
                "channels": []
              }
            }
            """, Encoding.UTF8);
        var emptyLoaded = new RuntimeSettings(emptyChannelsPath, persistOnChange: false);
        Assert.Empty(emptyLoaded.Notifications.Channels);

        // Normalization: MinElapsedSec clamp, Type/Method case, duplicate Id dedup, env references only
        var updated = settings.ApplyPatch(new RuntimeSettingsPatch
        {
            Notifications = new NotificationSettings
            {
                Enabled = true,
                MinElapsedSec = 999_999,
                Events = ["  JOB_COMPLETED ", "job_completed", ""],
                Channels =
                [
                    new NotificationChannelConfig
                    {
                        Id = "  dup ",
                        Name = "",
                        Type = "  WEBHOOK ",
                        Enabled = true,
                        Url = "  https://hooks.example.test/a  ",
                        Method = "put",
                        AuthHeaderName = "Authorization",
                        AuthEnv = "  CMCP_TEST_TOKEN  ",
                        AuthPrefix = "Bearer",
                        Headers = new Dictionary<string, string> { [" X-Custom "] = " env:CMCP_TEST_HEADER " },
                    },
                    new NotificationChannelConfig
                    {
                        Id = "dup",
                        Name = "Second",
                        Type = "MCP",
                        Enabled = true,
                        Route = "upstream-a",
                        ToolName = "post_notice",
                        Method = "DELETE",
                    },
                ],
            },
        });

        Assert.Equal(86400, updated.Notifications.MinElapsedSec);
        Assert.Equal(new[] { "job_completed" }, updated.Notifications.Events);
        Assert.Equal(2, updated.Notifications.Channels.Count);
        Assert.Equal("dup", updated.Notifications.Channels[0].Id);
        Assert.Equal("dup", updated.Notifications.Channels[0].Name);
        Assert.Equal("webhook", updated.Notifications.Channels[0].Type);
        Assert.Equal("PUT", updated.Notifications.Channels[0].Method);
        Assert.Equal("CMCP_TEST_TOKEN", updated.Notifications.Channels[0].AuthEnv);
        Assert.Equal("env:CMCP_TEST_HEADER", updated.Notifications.Channels[0].Headers["X-Custom"]);
        Assert.Equal("dup-2", updated.Notifications.Channels[1].Id);
        Assert.Equal("mcp", updated.Notifications.Channels[1].Type);
        Assert.Equal("POST", updated.Notifications.Channels[1].Method);

        // Disk reload preserves normalized values
        var reloaded = new RuntimeSettings(path, persistOnChange: false);
        Assert.Equal(86400, reloaded.Notifications.MinElapsedSec);
        Assert.Equal("dup-2", reloaded.Notifications.Channels[1].Id);

        // Lower bound clamp & invalid type on disk load degrades to disabled http
        var low = settings.ApplyPatch(new RuntimeSettingsPatch
        {
            Notifications = new NotificationSettings
            {
                Enabled = true,
                MinElapsedSec = -10,
                Channels = [new NotificationChannelConfig { Id = "bad", Type = "UNKNOWN_TYPE", Enabled = true }],
            },
        }, validateStrict: false);
        Assert.Equal(0, low.Notifications.MinElapsedSec);
        Assert.Equal("http", low.Notifications.Channels[0].Type);
        Assert.False(low.Notifications.Channels[0].Enabled);

        // Strict validation rejects unknown type
        Assert.Throws<ArgumentException>(() => settings.ApplyPatch(new RuntimeSettingsPatch
        {
            Notifications = new NotificationSettings
            {
                Channels = [new NotificationChannelConfig { Id = "bad", Type = "unknown" }],
            },
        }, validateStrict: true));
    }

    [Fact]
    public void JobNotifier_RenderJsonTemplate_EscapesSpecialCharacters()
    {
        var payload = new NotificationPayload(
            Title: "构建 \"v1.3\" \\ {{text}}",
            Text: "第一行\r\n第二行\t含引号\"和反斜杠\\",
            Event: "job_completed",
            Status: "completed",
            JobLabel: "dotnet test \"Release\"",
            ElapsedSec: 12.5,
            ExitCode: 0,
            ExtraVars: new Dictionary<string, string>
            {
                ["chatId"] = "room-\"alpha\"\\1",
            });

        const string template = """
            {"title":"{{title}}","text":"{{text}}","event":"{{event}}","status":"{{status}}","label":"{{jobLabel}}","elapsed":"{{elapsedSec}}","code":"{{exitCode}}","room":"{{chatId}}","missing":"{{nope}}"}
            """;

        string rendered = JobNotifier.RenderJsonTemplate(template, payload);
        using var doc = JsonDocument.Parse(rendered);
        JsonElement root = doc.RootElement;

        // No double-substitution of {{text}} inside title
        Assert.Equal("构建 \"v1.3\" \\ {{text}}", root.GetProperty("title").GetString());
        Assert.Equal("第一行\r\n第二行\t含引号\"和反斜杠\\", root.GetProperty("text").GetString());
        Assert.Equal("job_completed", root.GetProperty("event").GetString());
        Assert.Equal("completed", root.GetProperty("status").GetString());
        Assert.Equal("dotnet test \"Release\"", root.GetProperty("label").GetString());
        Assert.Equal("12.5", root.GetProperty("elapsed").GetString());
        Assert.Equal("0", root.GetProperty("code").GetString());
        Assert.Equal("room-\"alpha\"\\1", root.GetProperty("room").GetString());
        Assert.Equal("", root.GetProperty("missing").GetString());
    }

    [Fact]
    public async Task JobNotifier_MultiChannelAdapters_ToastMcpWebhookHttpAndFiltering()
    {
        string authEnvName = $"CMCP_NOTIFY_AUTH_{Guid.NewGuid():N}";
        string hdrEnvName = $"CMCP_NOTIFY_HDR_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(authEnvName, "env-secret-token-value");
        Environment.SetEnvironmentVariable(hdrEnvName, "env-header-value");

        try
        {
            var settings = new RuntimeSettings(Path.Combine(_tempDir, "notify-settings.json"), persistOnChange: true);
            var toasts = new List<(string Title, string Text)>();
            var mcpCalls = new List<(string Route, string Tool, JsonObject Args)>();
            var httpCalls = new List<(HttpMethod Method, Uri Url, Dictionary<string, string> Headers, string Body)>();
            var logs = new List<string>();

            var handler = new FakeHttpMessageHandler(async req =>
            {
                string body = req.Content is null ? "" : await req.Content.ReadAsStringAsync();
                var headers = req.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
                httpCalls.Add((req.Method, req.RequestUri!, headers, body));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
                };
            });

            using var notifier = new JobNotifier(
                settings,
                sendUpstreamToolAsync: (route, tool, args, _) =>
                {
                    mcpCalls.Add((route, tool, args.DeepClone().AsObject()));
                    return Task.FromResult<JsonObject?>(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["result"] = new JsonObject() });
                },
                showToast: (title, text) => toasts.Add((title, text)),
                httpHandler: handler,
                logError: msg => logs.Add(msg));

            // 1. Empty channels -> silent no-op
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                Notifications = new NotificationSettings { Enabled = true, MinElapsedSec = 0, Channels = [] },
            });
            NotificationDispatchResult noop = await notifier.SendAsync("t", "hello");
            Assert.True(noop.Ok);
            Assert.Equal(0, noop.Dispatched);
            Assert.Empty(noop.Results);

            // 2. Configure all 4 adapter types + 1 incomplete mcp channel + 1 disabled channel
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                Notifications = new NotificationSettings
                {
                    Enabled = true,
                    MinElapsedSec = 20,
                    Events = ["job_completed", "job_failed"],
                    Channels =
                    [
                        new NotificationChannelConfig { Id = "toast-1", Type = "toast", Enabled = true },
                        new NotificationChannelConfig { Id = "mcp-default", Type = "mcp", Enabled = true, Route = "upstream-a", ToolName = "post_notice" },
                        new NotificationChannelConfig { Id = "mcp-missing", Type = "mcp", Enabled = true, Route = "", ToolName = "post_notice" },
                        new NotificationChannelConfig
                        {
                            Id = "hook-1",
                            Type = "webhook",
                            Enabled = true,
                            Url = "https://hooks.example.test/notify",
                            Method = "POST",
                            AuthHeaderName = "Authorization",
                            AuthEnv = authEnvName,
                            AuthPrefix = "Bearer",
                            Headers = new Dictionary<string, string> { ["X-Env-Key"] = $"env:{hdrEnvName}" },
                        },
                        new NotificationChannelConfig
                        {
                            Id = "http-put",
                            Type = "http",
                            Enabled = true,
                            Url = "https://api.example.test/events",
                            Method = "PUT",
                            BodyTemplate = "{\"msg\":\"{{text}}\",\"ev\":\"{{event}}\",\"who\":\"{{owner}}\"}",
                        },
                        new NotificationChannelConfig { Id = "disabled-ch", Type = "toast", Enabled = false },
                    ],
                },
            });

            // Non-background & short job filtered out
            Assert.False(await notifier.NotifyJobCompletedAsync(new JobCompletionInfo(
                "j1", "echo hi", _tempDir, JobStatus.Completed, 0, TimeSpan.FromSeconds(120), "hi", "", IsBackground: false)));
            Assert.False(await notifier.NotifyJobCompletedAsync(new JobCompletionInfo(
                "j2", "echo hi", _tempDir, JobStatus.Completed, 0, TimeSpan.FromSeconds(19.9), "hi", "", IsBackground: true)));
            Assert.Empty(toasts);
            Assert.Empty(mcpCalls);
            Assert.Empty(httpCalls);

            // Background job >= 20s dispatches with redaction & <= 600 chars
            string longStdout = string.Join('\n', Enumerable.Range(1, 12).Select(i => $"line {i}: " + new string('x', 80)))
                + "\nBearer super-secret-token-value\nAPI_KEY=sk-live-secret";
            bool sent = await notifier.NotifyJobCompletedAsync(new JobCompletionInfo(
                "j3",
                "build --token very-secret-cli-token " + new string('a', 120),
                _tempDir,
                JobStatus.Completed,
                0,
                TimeSpan.FromSeconds(42.3),
                longStdout,
                "",
                IsBackground: true));
            Assert.False(sent); // mcp-missing fails while others succeed

            Assert.Single(toasts);
            Assert.Equal("ComputerMcp 任务完成", toasts[0].Title);
            Assert.True(toasts[0].Text.Length <= 600);
            Assert.Contains("42.3s", toasts[0].Text);
            Assert.DoesNotContain("super-secret-token-value", toasts[0].Text);
            Assert.DoesNotContain("sk-live-secret", toasts[0].Text);
            Assert.Contains("[REDACTED]", toasts[0].Text);

            // MCP default args has only title + text (no hardcoded target)
            Assert.Single(mcpCalls);
            Assert.Equal("upstream-a", mcpCalls[0].Route);
            Assert.Equal("post_notice", mcpCalls[0].Tool);
            Assert.True(mcpCalls[0].Args.ContainsKey("title"));
            Assert.True(mcpCalls[0].Args.ContainsKey("text"));
            Assert.False(mcpCalls[0].Args.ContainsKey("target"));

            // Webhook + HTTP requests
            Assert.Equal(2, httpCalls.Count);
            var hookCall = httpCalls.Single(c => c.Url.Host == "hooks.example.test");
            Assert.Equal(HttpMethod.Post, hookCall.Method);
            Assert.Equal("Bearer env-secret-token-value", hookCall.Headers["Authorization"]);
            Assert.Equal("env-header-value", hookCall.Headers["X-Env-Key"]);
            using (var hookDoc = JsonDocument.Parse(hookCall.Body))
            {
                var r = hookDoc.RootElement;
                Assert.True(r.TryGetProperty("title", out _));
                Assert.True(r.TryGetProperty("text", out _));
                Assert.Equal("job_completed", r.GetProperty("event").GetString());
                Assert.Equal("completed", r.GetProperty("status").GetString());
                Assert.True(r.TryGetProperty("jobLabel", out _));
                Assert.Equal(42.3, r.GetProperty("elapsedSec").GetDouble());
                Assert.Equal(0, r.GetProperty("exitCode").GetInt32());
            }

            var putCall = httpCalls.Single(c => c.Url.Host == "api.example.test");
            Assert.Equal(HttpMethod.Put, putCall.Method);
            using (var putDoc = JsonDocument.Parse(putCall.Body))
            {
                Assert.Equal("job_completed", putDoc.RootElement.GetProperty("ev").GetString());
            }

            // Targeted dispatch sends only to specified channel with extra vars
            httpCalls.Clear();
            NotificationDispatchResult targeted = await notifier.SendAsync(
                title: "Manual",
                text: "deploy ok",
                channelId: "http-put",
                eventName: "deploy",
                vars: new Dictionary<string, string> { ["owner"] = "ops" });
            Assert.True(targeted.Ok);
            Assert.Equal(1, targeted.Dispatched);
            Assert.Single(httpCalls);
            Assert.Contains("\"who\":\"ops\"", httpCalls[0].Body);

            // Event filtering skips job_failed when only job_completed enabled
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                Notifications = new NotificationSettings
                {
                    Enabled = true,
                    MinElapsedSec = 0,
                    Events = ["job_completed"],
                    Channels = [new NotificationChannelConfig { Id = "toast-1", Type = "toast", Enabled = true }],
                },
            });
            toasts.Clear();
            Assert.False(await notifier.NotifyJobCompletedAsync(new JobCompletionInfo(
                "j4", "fail", _tempDir, JobStatus.Failed, 1, TimeSpan.FromSeconds(30), "", "err", IsBackground: true)));
            Assert.Empty(toasts);

            // Toast without delegate safely logs fallback without failing
            using var headlessNotifier = new JobNotifier(settings, logError: msg => logs.Add(msg));
            NotificationDispatchResult fallbackRes = await headlessNotifier.SendAsync("Headless", "no tray here");
            Assert.True(fallbackRes.Ok);
            Assert.Equal(1, fallbackRes.Dispatched);
            Assert.Contains(logs, l => l.Contains("Toast fallback"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(authEnvName, null);
            Environment.SetEnvironmentVariable(hdrEnvName, null);
        }
    }

    [Fact]
    public async Task JobNotifier_IsolatesChannelExceptionsAndTimeouts()
    {
        var settings = new RuntimeSettings(Path.Combine(_tempDir, "err-settings.json"), persistOnChange: false);
        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            Notifications = new NotificationSettings
            {
                Enabled = true,
                MinElapsedSec = 0,
                Events = ["job_completed", "job_failed"],
                Channels =
                [
                    new NotificationChannelConfig { Id = "boom-mcp", Type = "mcp", Enabled = true, Route = "r-boom", ToolName = "t" },
                    new NotificationChannelConfig { Id = "slow-mcp", Type = "mcp", Enabled = true, Route = "r-slow", ToolName = "t" },
                    new NotificationChannelConfig { Id = "ok-toast", Type = "toast", Enabled = true },
                ],
            },
        });

        var errors = new List<string>();
        var toasts = new List<string>();
        using var notifier = new JobNotifier(
            settings,
            sendUpstreamToolAsync: async (route, _, _, ct) =>
            {
                if (route == "r-boom") throw new InvalidOperationException("upstream down");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return null;
            },
            showToast: (_, text) => toasts.Add(text),
            logError: msg => errors.Add(msg),
            timeout: TimeSpan.FromMilliseconds(120));

        NotificationDispatchResult result = await notifier.DispatchAsync(new NotificationPayload("T", "hello", "job_completed"));
        Assert.False(result.Ok);
        Assert.Equal(3, result.Dispatched);
        Assert.Single(toasts);
        Assert.False(result.Results.Single(r => r.ChannelId == "boom-mcp").Ok);
        Assert.Contains("upstream down", result.Results.Single(r => r.ChannelId == "boom-mcp").Error);
        Assert.False(result.Results.Single(r => r.ChannelId == "slow-mcp").Ok);
        Assert.Contains("超时", result.Results.Single(r => r.ChannelId == "slow-mcp").Error);
        Assert.True(result.Results.Single(r => r.ChannelId == "ok-toast").Ok);
    }

    [Fact]
    public async Task ProcessJobManager_FiresCallbackOnlyForBackgroundAndTimeoutJobs()
    {
        var manager = new ProcessJobManager();
        var events = new List<JobCompletionInfo>();
        var bgDone = new TaskCompletionSource<JobCompletionInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeoutDone = new TaskCompletionSource<JobCompletionInfo>(TaskCreationOptions.RunContinuationsAsynchronously);

        manager.OnJobCompleted += info =>
        {
            lock (events) events.Add(info);
            if (info.Label == "bg-job") bgDone.TrySetResult(info);
            if (info.Label == "timeout-job") timeoutDone.TrySetResult(info);
        };

        var syncRes = await manager.RunAsync("echo sync-ok", shell: "cmd", cwd: _tempDir, timeoutMs: 10_000, background: false, label: "sync-job");
        Assert.Equal("completed", syncRes.Status);
        await Task.Delay(250);
        lock (events) Assert.DoesNotContain(events, e => e.Label == "sync-job");

        var bgRes = await manager.RunAsync("echo bg-hello && ping -n 2 127.0.0.1 >nul && echo bg-final", shell: "cmd", cwd: _tempDir, timeoutMs: 10_000, background: true, label: "bg-job");
        Assert.Equal("running", bgRes.Status);
        JobCompletionInfo bgInfo = await bgDone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(bgInfo.IsBackground);
        Assert.Equal(JobStatus.Completed, bgInfo.Status);
        Assert.Equal(0, bgInfo.ExitCode);
        Assert.Contains("bg-final", bgInfo.StdoutTail);

        var timeoutRes = await manager.RunAsync("ping -n 4 127.0.0.1 >nul && echo auto-bg-end", shell: "cmd", cwd: _tempDir, timeoutMs: 1000, background: false, label: "timeout-job");
        Assert.Equal("running", timeoutRes.Status);
        Assert.NotNull(timeoutRes.JobId);
        JobCompletionInfo timeoutInfo = await timeoutDone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(timeoutInfo.IsBackground);
        Assert.Equal(JobStatus.Completed, timeoutInfo.Status);
        Assert.Equal(0, timeoutInfo.ExitCode);
        Assert.Contains("auto-bg-end", timeoutInfo.StdoutTail);
    }

    [Fact]
    public async Task GatewayNotifyApi_EnforcesAuthAndDispatchesMultiChannel()
    {
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";
        const string staticToken = "phase6-notify-bearer";

        var sentMcp = new List<(string Route, string Tool, JsonObject Args)>();
        var sentToasts = new List<(string Title, string Text)>();
        var sentHttp = new List<(Uri Url, string Body)>();
        bool failUpstream = false;

        var httpHandler = new FakeHttpMessageHandler(async req =>
        {
            string body = req.Content is null ? "" : await req.Content.ReadAsStringAsync();
            sentHttp.Add((req.RequestUri!, body));
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = "https://gateway.example.test",
            DataDir = Path.Combine(_tempDir, "gw-data"),
            AuditLogPath = Path.Combine(_tempDir, "gw-audit.jsonl"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        var host = new McpGatewayHost(
            cfg,
            password: "pw",
            staticBearerToken: staticToken,
            setGlobalSettings: false,
            notifyUpstreamSender: (route, tool, args, _) =>
            {
                if (failUpstream) throw new InvalidOperationException("simulated upstream offline");
                sentMcp.Add((route, tool, args.DeepClone().AsObject()));
                return Task.FromResult<JsonObject?>(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["result"] = new JsonObject() });
            },
            notifyToastSender: (title, text) => sentToasts.Add((title, text)),
            notifyHttpHandler: httpHandler);

        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 1. /ui renders generic multi-channel panel
            string html = await client.GetStringAsync("/ui");
            Assert.Contains("多通道出站通知", html);
            Assert.Contains("+ 添加通道", html);
            Assert.Contains("authEnv", html);

            // 2. Empty text -> 400
            var badResp = await client.PostAsync("/api/notify",
                new StringContent("{\"title\":\"t\",\"text\":\"   \"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

            // 3. No enabled channels -> 200 with dispatched: 0
            host.Settings.ApplyPatch(new RuntimeSettingsPatch
            {
                Notifications = new NotificationSettings { Enabled = true, Channels = [] },
            });
            var emptyResp = await client.PostAsync("/api/notify",
                new StringContent("{\"title\":\"t\",\"text\":\"hello\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, emptyResp.StatusCode);
            using (var emptyDoc = JsonDocument.Parse(await emptyResp.Content.ReadAsStringAsync()))
            {
                Assert.True(emptyDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(0, emptyDoc.RootElement.GetProperty("dispatched").GetInt32());
                Assert.Equal(0, emptyDoc.RootElement.GetProperty("results").GetArrayLength());
            }

            // 4. Configure multi-channel setup
            host.Settings.ApplyPatch(new RuntimeSettingsPatch
            {
                Notifications = new NotificationSettings
                {
                    Enabled = true,
                    Channels =
                    [
                        new NotificationChannelConfig { Id = "local-toast", Type = "toast", Enabled = true },
                        new NotificationChannelConfig { Id = "mcp-out", Type = "mcp", Enabled = true, Route = "upstream-a", ToolName = "notify_tool" },
                        new NotificationChannelConfig
                        {
                            Id = "hook-out",
                            Type = "webhook",
                            Enabled = true,
                            Url = "https://hooks.example.test/api",
                            BodyTemplate = "{\"title\":\"{{title}}\",\"text\":\"{{text}}\",\"tag\":\"{{tag}}\"}",
                        },
                    ],
                },
            });

            // 5. Reverse-proxy headers MUST block unauthenticated /api/notify
            foreach (string hdr in new[] { "X-Forwarded-For", "X-Real-IP", "Forwarded" })
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "/api/notify")
                {
                    Content = new StringContent("{\"text\":\"hi\"}", Encoding.UTF8, "application/json"),
                };
                req.Headers.TryAddWithoutValidation(hdr, hdr == "Forwarded" ? "for=203.0.113.10" : "203.0.113.10");
                var resp = await client.SendAsync(req);
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }

            // 6. Public Host header without Bearer -> 401
            using (var pubReq = new HttpRequestMessage(HttpMethod.Post, "/api/notify")
            {
                Content = new StringContent("{\"text\":\"hi\"}", Encoding.UTF8, "application/json"),
            })
            {
                pubReq.Headers.Host = "gateway.example.test";
                var resp = await client.SendAsync(pubReq);
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }

            // 7. Cross-origin Origin on loopback -> 403
            using (var csrfReq = new HttpRequestMessage(HttpMethod.Post, "/api/notify")
            {
                Content = new StringContent("{\"text\":\"hi\"}", Encoding.UTF8, "application/json"),
            })
            {
                csrfReq.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
                var resp = await client.SendAsync(csrfReq);
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            }

            // 8. Loopback multi-channel POST dispatches all 3 channels
            var allResp = await client.PostAsync("/api/notify",
                new StringContent("{\"title\":\"构建通知\",\"text\":\"发布完成\",\"event\":\"release\",\"vars\":{\"tag\":\"v1.3\"}}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, allResp.StatusCode);
            using (var allDoc = JsonDocument.Parse(await allResp.Content.ReadAsStringAsync()))
            {
                Assert.True(allDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(3, allDoc.RootElement.GetProperty("dispatched").GetInt32());
                Assert.Equal(3, allDoc.RootElement.GetProperty("results").GetArrayLength());
            }
            Assert.Single(sentToasts);
            Assert.Single(sentMcp);
            Assert.Single(sentHttp);
            Assert.Contains("\"tag\":\"v1.3\"", sentHttp[0].Body);

            // 9. Strict Auth Separation: data-plane Bearer token rejected (401); admin session cookie succeeds
            using (var bearerReq = new HttpRequestMessage(HttpMethod.Post, "/api/notify")
            {
                Content = new StringContent("{\"title\":\"Hook\",\"text\":\"done\",\"channelId\":\"mcp-out\"}", Encoding.UTF8, "application/json"),
            })
            {
                bearerReq.Headers.Host = "gateway.example.test";
                bearerReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.10");
                bearerReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staticToken);
                var bearerResp = await client.SendAsync(bearerReq);
                Assert.Equal(HttpStatusCode.Unauthorized, bearerResp.StatusCode);
            }

            var setupResp = await client.PostAsync("/api/admin/auth/setup",
                new StringContent("{\"username\":\"admin\",\"password\":\"NotifyAdmin!234\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, setupResp.StatusCode);
            string adminCookiePair = setupResp.Headers.GetValues("Set-Cookie").First().Split(';')[0];

            sentToasts.Clear();
            sentHttp.Clear();
            using (var authedReq = new HttpRequestMessage(HttpMethod.Post, "/api/notify")
            {
                Content = new StringContent("{\"title\":\"Hook\",\"text\":\"done\",\"channelId\":\"mcp-out\"}", Encoding.UTF8, "application/json"),
            })
            {
                authedReq.Headers.Host = "gateway.example.test";
                authedReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.10");
                authedReq.Headers.TryAddWithoutValidation("Cookie", adminCookiePair);
                var resp = await client.SendAsync(authedReq);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            }
            Assert.Empty(sentToasts);
            Assert.Empty(sentHttp);
            Assert.Equal(2, sentMcp.Count);

            // 10. Unknown channelId -> 404
            var notFoundResp = await client.PostAsync("/api/notify",
                new StringContent("{\"text\":\"hi\",\"channelId\":\"does-not-exist\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.NotFound, notFoundResp.StatusCode);

            // 11. Upstream failure on targeted channel -> 502 BadGateway
            failUpstream = true;
            var errResp = await client.PostAsync("/api/notify",
                new StringContent("{\"text\":\"fail-test\",\"channelId\":\"mcp-out\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadGateway, errResp.StatusCode);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public void AuditLogger_RedactsSensitiveKeysAndInlineSecrets()
    {
        string logPath = Path.Combine(_tempDir, "audit.jsonl");
        var logger = new Core.AuditLogger(logPath, serverId: "computer-mcp", origin: "local");

        var args = new JsonObject
        {
            ["password"] = "p1",
            ["Passwd"] = "p2",
            ["apiKey"] = "k1",
            ["API_KEY"] = "k2",
            ["Authorization"] = "Bearer abc.def",
            ["Cookie"] = "sid=secret",
            ["credential"] = "cred1",
            ["command"] = "curl -H \"Authorization: Bearer jwt_secret_123\" --token cli_tok_456 --password=flag_pw MCP_PROXY_PASSWORD=proxy_pw API_KEY=ak_789 TOKEN=tk_000 SECRET=sc_111 https://example.com?token=url_tok&ok=1",
            ["jsonText"] = "{\"password\":\"inner_pw\",\"secret\":\"inner_sec\"}",
        };

        logger.LogDone(
            "run_cmd",
            args,
            elapsedMs: 12,
            ok: false,
            error: "Failed with Bearer err_tok_999 and SECRET=err_sec_888");

        string raw = File.ReadAllText(logPath, Encoding.UTF8).Trim();
        Assert.DoesNotContain("jwt_secret_123", raw);
        Assert.DoesNotContain("cli_tok_456", raw);
        Assert.DoesNotContain("flag_pw", raw);
        Assert.DoesNotContain("proxy_pw", raw);
        Assert.DoesNotContain("ak_789", raw);
        Assert.DoesNotContain("tk_000", raw);
        Assert.DoesNotContain("sc_111", raw);
        Assert.DoesNotContain("url_tok", raw);
        Assert.DoesNotContain("inner_pw", raw);
        Assert.DoesNotContain("inner_sec", raw);
        Assert.DoesNotContain("err_tok_999", raw);
        Assert.DoesNotContain("err_sec_888", raw);

        using var doc = JsonDocument.Parse(raw);
        var argElem = doc.RootElement.GetProperty("arguments");
        foreach (string key in new[] { "password", "Passwd", "apiKey", "API_KEY", "Authorization", "Cookie", "credential" })
        {
            Assert.Equal("[REDACTED]", argElem.GetProperty(key).GetString());
        }

        string cmdSanitized = argElem.GetProperty("command").GetString()!;
        Assert.Contains("Bearer [REDACTED]", cmdSanitized);
        Assert.Contains("--token [REDACTED]", cmdSanitized);
        Assert.Contains("--password=[REDACTED]", cmdSanitized);
        Assert.Contains("MCP_PROXY_PASSWORD=[REDACTED]", cmdSanitized);
        Assert.Contains("API_KEY=[REDACTED]", cmdSanitized);
        Assert.Contains("TOKEN=[REDACTED]", cmdSanitized);
        Assert.Contains("SECRET=[REDACTED]", cmdSanitized);
        Assert.Contains("ok=1", cmdSanitized);
    }

    [Fact]
    public void AuditLogger_SanitizeArgs_SummarizesEditFileEditsAndAnnotatesLongStrings()
    {
        string longOld = "const prefix = 'start'; " + new string('a', 400) + " Bearer super_secret_tok_999";
        string syntheticKey = "sk" + "-1234567890abcdef123456";
        string longNew = "const prefix = 'updated'; " + new string('b', 450) + $" API_KEY={syntheticKey}";

        var args = new JsonObject
        {
            ["path"] = "src/example.ts",
            ["oldText"] = longOld,
            ["newText"] = longNew,
            ["edits"] = new JsonArray
            {
                new JsonObject
                {
                    ["oldText"] = "let auth = 'Bearer leaked_edit_secret_1';\nline2",
                    ["newText"] = "let auth = 'API_KEY=leaked_edit_secret_2';\nline2",
                },
                new JsonObject
                {
                    ["oldText"] = new string('x', 500),
                    ["newText"] = new string('y', 600),
                },
            },
            ["otherArray"] = new JsonArray { "a", "b", "c" },
        };

        var sanitized = Core.AuditLogger.SanitizeArgs(args);

        string editsSummary = Assert.IsType<string>(sanitized["edits"]);
        Assert.NotEqual("[array:2]", editsSummary);
        Assert.Contains("edits:2", editsSummary);
        Assert.Contains("oldChars=", editsSummary);
        Assert.Contains("newChars=", editsSummary);
        Assert.Contains("first=", editsSummary);
        Assert.True(editsSummary.Length <= 320);
        Assert.DoesNotContain("leaked_edit_secret_1", editsSummary);
        Assert.DoesNotContain("leaked_edit_secret_2", editsSummary);
        Assert.Contains("[REDACTED]", editsSummary);

        string sanitizedOld = Assert.IsType<string>(sanitized["oldText"]);
        Assert.Contains("...[truncated", sanitizedOld);
        Assert.Contains($"len={longOld.Length}", sanitizedOld);
        Assert.DoesNotContain("super_secret_tok_999", sanitizedOld);
        Assert.True(sanitizedOld.Length <= 320);

        string sanitizedNew = Assert.IsType<string>(sanitized["newText"]);
        Assert.Contains("...[truncated", sanitizedNew);
        Assert.Contains($"len={longNew.Length}", sanitizedNew);
        Assert.DoesNotContain(syntheticKey, sanitizedNew);
        Assert.True(sanitizedNew.Length <= 320);

        Assert.Equal("[array:3]", sanitized["otherArray"]);
    }

    [Fact]
    public void JobNotifier_FormatJobCompletion_StripsAnsiFiltersNoiseAndPrioritizesFailureSignals()
    {
        string noisyFailedStdout = string.Join('\n', new[]
        {
            "\x1b[36mDetermining projects to restore...\x1b[0m",
            "All projects are up-to-date for restore.",
            "Restored Demo.csproj (in 42 ms).",
            "========================================",
            "Downloading 10%\rDownloading 50%\r100%",
            "\x1b[31msrc/App.cs(18,9): error CS1002: ; expected\x1b[0m",
            "\x1b[31msrc/App.cs(18,9): error CS1002: ; expected\x1b[0m", // duplicate should be deduped
            "Build FAILED.",
            "Normal summary line 1",
            "Normal summary line 2",
            "Normal summary line 3",
            "Normal summary line 4",
            "Normal summary line 5",
        });

        var (_, failText) = JobNotifier.FormatJobCompletion(new JobCompletionInfo(
            "job-fail-1",
            "dotnet build",
            _tempDir,
            JobStatus.Failed,
            ExitCode: 1,
            Elapsed: TimeSpan.FromSeconds(3.2),
            StdoutTail: noisyFailedStdout,
            StderrTail: "\x1b]0;window-title\x07\x1b[31mUnhandled exception: System.InvalidOperationException: boom\x1b[0m",
            IsBackground: true));

        Assert.DoesNotContain("\x1b[", failText);
        Assert.DoesNotContain("\x1b]", failText);
        Assert.DoesNotContain("Determining projects to restore", failText);
        Assert.DoesNotContain("All projects are up-to-date for restore", failText);
        Assert.DoesNotContain("Restored Demo.csproj", failText);
        Assert.DoesNotContain("========================================", failText);
        Assert.Contains("Unhandled exception: System.InvalidOperationException: boom", failText);
        Assert.Contains("src/App.cs(18,9): error CS1002: ; expected", failText);
        Assert.Contains("Build FAILED.", failText);
        Assert.True(failText.Length <= JobNotifier.MaxSummaryChars);

        // Deduplicated error line appears only once
        int firstIdx = failText.IndexOf("error CS1002", StringComparison.Ordinal);
        int lastIdx = failText.LastIndexOf("error CS1002", StringComparison.Ordinal);
        Assert.Equal(firstIdx, lastIdx);

        // Carriage return overwrite keeps final visible segment on success
        var (_, crText) = JobNotifier.FormatJobCompletion(new JobCompletionInfo(
            "job-ok-cr",
            "download",
            _tempDir,
            JobStatus.Completed,
            ExitCode: 0,
            Elapsed: TimeSpan.FromSeconds(1.0),
            StdoutTail: "Progress 10%\rProgress 60%\rArtifact saved successfully.",
            StderrTail: "",
            IsBackground: true));
        Assert.Contains("Artifact saved successfully.", crText);
        Assert.DoesNotContain("Progress 10%", crText);

        // All-noise output falls back to retaining original non-empty lines instead of swallowing
        var (_, fallbackText) = JobNotifier.FormatJobCompletion(new JobCompletionInfo(
            "job-ok-noise",
            "dotnet restore",
            _tempDir,
            JobStatus.Completed,
            ExitCode: 0,
            Elapsed: TimeSpan.FromSeconds(0.5),
            StdoutTail: "Determining projects to restore...\nAll projects are up-to-date for restore.",
            StderrTail: "",
            IsBackground: true));
        Assert.Contains("All projects are up-to-date for restore.", fallbackText);
    }

    [Fact]
    public async Task McpServer_LogDonePopulatesErrorOnL1NonZeroGuiFailureAndUpstreamFailure()
    {
        string logPath = Path.Combine(_tempDir, "mcp-errors-audit.jsonl");
        var auditLogger = new Core.AuditLogger(logPath, serverId: "computer-mcp", origin: "local");
        var fakeUpstream = new FailingFakeUpstream("fake-up", "/fake-up");
        var upstreams = new Dictionary<string, IMcpUpstream>(StringComparer.OrdinalIgnoreCase)
        {
            ["/fake-up"] = fakeUpstream,
        };
        var server = new McpServer(auditLogger: auditLogger, upstreams: upstreams);

        // 1. L1 run_cmd returning non-zero exit code
        var l1Resp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "run_cmd",
                ["arguments"] = new JsonObject
                {
                    ["command"] = "echo boom_err_line 1>&2 & exit /b 7",
                    ["shell"] = "cmd",
                    ["cwd"] = _tempDir,
                },
            },
        });
        Assert.NotNull(l1Resp);

        // 2. GUI tool returning failure (missing required arguments for click_element -> isError: true)
        var guiResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "click_element",
                ["arguments"] = new JsonObject(),
            },
        });
        Assert.NotNull(guiResp);
        Assert.True(guiResp!["error"] is not null || guiResp["result"]?["isError"]?.GetValue<bool>() == true);

        // 3. upstream_call returning JSON-RPC error
        var upResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 3,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "upstream_call",
                ["arguments"] = new JsonObject
                {
                    ["route"] = "fake-up",
                    ["tool"] = "broken_tool",
                },
            },
        });
        Assert.NotNull(upResp);

        var doneRecords = File.ReadAllLines(logPath, Encoding.UTF8)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => JsonNode.Parse(l)!.AsObject())
            .Where(o => o["phase"]?.GetValue<string>() == "error")
            .ToList();

        var l1Record = Assert.Single(doneRecords, r => r["tool"]?.GetValue<string>() == "run_cmd");
        Assert.False(l1Record["ok"]!.GetValue<bool>());
        string? l1Error = l1Record["error"]?.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(l1Error));
        Assert.Contains("exitCode=7", l1Error);
        Assert.Contains("boom_err_line", l1Error);

        var guiRecord = Assert.Single(doneRecords, r => r["tool"]?.GetValue<string>() == "click_element");
        Assert.False(guiRecord["ok"]!.GetValue<bool>());
        string? guiError = guiRecord["error"]?.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(guiError));

        var upRecord = Assert.Single(doneRecords, r => r["tool"]?.GetValue<string>() == "upstream_call");
        Assert.False(upRecord["ok"]!.GetValue<bool>());
        string? upError = upRecord["error"]?.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(upError));
        Assert.Contains("upstream boom", upError);
    }

    [Theory]
    [InlineData("off", true)]
    [InlineData("auto", true)]
    [InlineData("force", true)]
    [InlineData("off", false)]
    [InlineData("auto", false)]
    [InlineData("force", false)]
    public void SnapshotEngine_L0SkipIfUnchanged_ConsistentAcrossOcrModes(string ocrMode, bool provideDHash)
    {
        ulong? hash = provideDHash ? 0x1122_3344_5566_7788UL : null;
        int ocrCalls = 0;

        var root = new FakeUiaNode("Window", "Main", 0, 0, 800, 600, [
            new FakeUiaNode("Button", "OK", 10, 10, 80, 30, [])
        ]);

        var engine = new SnapshotEngine(
            new FakeUiaReader(root),
            new CountingOcrProvider(() =>
            {
                ocrCalls++;
                return new OcrRecognitionResult(
                    OcrProvider.StatusOk,
                    [new OcrTextItem("CanvasText", 100, 100, 120, 24)]);
            }),
            new FakeWindowResolver(new TargetWindowInfo(0x3001, "OcrApp", 1.0, new Rectangle(0, 0, 800, 600))),
            utcNow: () => new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc),
            monotonicMs: () => 1000L,
            strategyCache: new StrategyCache(),
            dhashProvider: _ => hash);

        var first = engine.GetSnapshotResult(new SnapshotOptions { OcrMode = ocrMode });
        Assert.Equal("ok", first.Status);
        int ocrCallsAfterFirst = ocrCalls;
        if (ocrMode is "auto" or "force")
        {
            Assert.True(ocrCallsAfterFirst > 0);
            Assert.True(engine.LastSession!.OcrCount > 0);
        }

        var second = engine.GetSnapshotResult(new SnapshotOptions
        {
            OcrMode = ocrMode,
            SkipIfUnchanged = true,
        });
        Assert.Equal("unchanged", second.Status);
        Assert.Equal("L0(unchanged)", second.DecisionPath);
        Assert.Equal(first.SnapshotId, second.SnapshotId);
        Assert.Equal(ocrCallsAfterFirst, ocrCalls);
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request);
    }

    private sealed class FakeUiaReader(IUiaNode root) : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => root;
    }

    private sealed class FakeWindowResolver(TargetWindowInfo info) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => info;
    }

    private sealed class CountingOcrProvider(Func<OcrRecognitionResult> handler) : IOcrProvider
    {
        public OcrRecognitionResult Recognize(Rectangle bounds) => handler();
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

    private sealed class FailingFakeUpstream(string id, string routePath) : IMcpUpstream
    {
        public string Id => id;
        public string RoutePath => routePath;
        public string Mode => "fake";
        public UpstreamState State => UpstreamState.Connected;
        public DateTimeOffset? LastActivityUtc => DateTimeOffset.UtcNow;
        public string? LastError => null;

        public Task<JsonObject?> ForwardAsync(JsonObject message, CancellationToken ct = default)
        {
            return Task.FromResult<JsonObject?>(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = message["id"]?.DeepClone(),
                ["error"] = new JsonObject
                {
                    ["code"] = -32000,
                    ["message"] = "upstream boom",
                },
            });
        }

        public void Dispose() { }
    }
}
