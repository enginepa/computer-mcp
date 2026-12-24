// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gui;
using ComputerMcp.Server;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class V161StabilityAndGuiTests
{
    private sealed class FakeClipboardAccessor : IClipboardAccessor
    {
        public bool NonText { get; set; }
        public string? Text { get; set; }
        public int SetTextCalls { get; private set; }
        public int ClearCalls { get; private set; }
        public List<string> SetHistory { get; } = [];

        public bool HasNonTextData() => NonText;
        public bool ContainsText() => Text is not null;
        public string? GetText() => Text;

        public void SetText(string text)
        {
            SetTextCalls++;
            SetHistory.Add(text);
            Text = text;
        }

        public void Clear()
        {
            ClearCalls++;
            Text = null;
        }
    }

    private sealed class StubUiaNode(
        string role,
        string name,
        double x,
        double y,
        double width,
        double height,
        IEnumerable<StubUiaNode>? children = null,
        string value = "",
        bool focusable = false) : IUiaNode
    {
        private readonly List<StubUiaNode> _children = children?.ToList() ?? [];

        public string Name => name;
        public string Role => role;
        public string Value => value;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable => focusable;
        public double RectX => x;
        public double RectY => y;
        public double RectWidth => width;
        public double RectHeight => height;
        public IEnumerable<IUiaNode> GetChildren() => _children;
    }

    private sealed class StubTreeReader(IUiaNode root) : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => root;
    }

    private sealed class StubWindowResolver(TargetWindowInfo target) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => target;
    }

    private sealed class NoOpOcrProvider : IOcrProvider
    {
        public OcrRecognitionResult Recognize(Rectangle bounds) =>
            new(OcrProvider.StatusSkipped, []);
    }

    // ------------------------------------------------------------------
    // 1. Per-client sync timeout policy (clientInfo.name)
    // ------------------------------------------------------------------

    [Fact]
    public void RuntimeSettings_ClientTimeoutOverrides_DefaultPersistAndMatchSubstring()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp_v161_rs_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "runtime-settings.json");

        try
        {
            var settings = new RuntimeSettings(settingsPath, persistOnChange: true);

            // Built-in default includes lumenflow
            ClientTimeoutOverride? defMatch = settings.MatchClientTimeoutOverride("LumenFlow-Cloud/1.4");
            Assert.NotNull(defMatch);
            Assert.Equal(8_000, defMatch!.RunCmdTimeoutMs);
            Assert.Equal(6_000, defMatch.WorkerTimeoutMs);

            Assert.Null(settings.MatchClientTimeoutOverride("claude-desktop"));

            // Persist custom overrides including clamping & longest-substring precedence
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                ClientTimeoutOverrides = new Dictionary<string, ClientTimeoutOverride>(StringComparer.OrdinalIgnoreCase)
                {
                    ["flow"] = new() { RunCmdTimeoutMs = 9_000, WorkerTimeoutMs = 7_000 },
                    ["lumenflow"] = new() { RunCmdTimeoutMs = 5_000, WorkerTimeoutMs = 4_000 },
                    ["tiny"] = new() { RunCmdTimeoutMs = 100, WorkerTimeoutMs = 999_999 },
                },
            });

            var reloaded = new RuntimeSettings(settingsPath, persistOnChange: false);
            ClientTimeoutOverride? longest = reloaded.MatchClientTimeoutOverride("my-lumenflow-app");
            Assert.NotNull(longest);
            Assert.Equal(5_000, longest!.RunCmdTimeoutMs);
            Assert.Equal(4_000, longest.WorkerTimeoutMs);

            ClientTimeoutOverride? shorter = reloaded.MatchClientTimeoutOverride("some-flow-client");
            Assert.NotNull(shorter);
            Assert.Equal(9_000, shorter!.RunCmdTimeoutMs);
            Assert.Equal(7_000, shorter.WorkerTimeoutMs);

            ClientTimeoutOverride? clamped = reloaded.MatchClientTimeoutOverride("TINY-client");
            Assert.NotNull(clamped);
            Assert.Equal(1_000, clamped!.RunCmdTimeoutMs);
            Assert.Equal(300_000, clamped.WorkerTimeoutMs);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task McpServer_CapsSyncTimeoutForMatchedClient_PreservesSmallerExplicit()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp_v161_to_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "runtime-settings.json");

        try
        {
            var settings = new RuntimeSettings(settingsPath, persistOnChange: false);
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                DefaultRunCmdTimeoutMs = 15_000,
                DefaultWorkerTimeoutMs = 12_000,
                ClientTimeoutOverrides = new Dictionary<string, ClientTimeoutOverride>(StringComparer.OrdinalIgnoreCase)
                {
                    ["lumenflow"] = new() { RunCmdTimeoutMs = 8_000, WorkerTimeoutMs = 6_000 },
                },
            });

            var server = new McpServer(settings: settings);
            const string lfSession = "sess-lf";
            const string otherSession = "sess-other";

            await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "initialize",
                ["params"] = new JsonObject
                {
                    ["protocolVersion"] = "2025-03-26",
                    ["clientInfo"] = new JsonObject { ["name"] = "LumenFlow/2.0" },
                },
            }, sessionId: lfSession);

            await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 2,
                ["method"] = "initialize",
                ["params"] = new JsonObject
                {
                    ["protocolVersion"] = "2025-03-26",
                    ["clientInfo"] = new JsonObject { ["name"] = "desktop-cli" },
                },
            }, sessionId: otherSession);

            // Matched client: default and larger explicit timeout get capped
            Assert.Equal(8_000, server.ResolveEffectiveSyncTimeoutMs(new JsonObject(), lfSession, 15_000, isWorker: false));
            Assert.Equal(8_000, server.ResolveEffectiveSyncTimeoutMs(new JsonObject { ["timeoutMs"] = 30_000 }, lfSession, 15_000, isWorker: false));
            Assert.Equal(3_000, server.ResolveEffectiveSyncTimeoutMs(new JsonObject { ["timeoutMs"] = 3_000 }, lfSession, 15_000, isWorker: false));

            Assert.Equal(6_000, server.ResolveEffectiveSyncTimeoutMs(new JsonObject(), lfSession, 12_000, isWorker: true));
            Assert.Equal(6_000, server.ResolveEffectiveSyncTimeoutMs(new JsonObject { ["timeoutMs"] = 25_000 }, lfSession, 12_000, isWorker: true));
            Assert.Equal(2_500, server.ResolveEffectiveSyncTimeoutMs(new JsonObject { ["timeoutMs"] = 2_500 }, lfSession, 12_000, isWorker: true));

            // Non-matching client: unchanged
            Assert.Equal(15_000, server.ResolveEffectiveSyncTimeoutMs(new JsonObject(), otherSession, 15_000, isWorker: false));
            Assert.Equal(30_000, server.ResolveEffectiveSyncTimeoutMs(new JsonObject { ["timeoutMs"] = 30_000 }, otherSession, 15_000, isWorker: false));
            Assert.Equal(12_000, server.ResolveEffectiveSyncTimeoutMs(new JsonObject(), otherSession, 12_000, isWorker: true));

            // End-to-end run_cmd transitions to background quickly under short override
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                ClientTimeoutOverrides = new Dictionary<string, ClientTimeoutOverride>(StringComparer.OrdinalIgnoreCase)
                {
                    ["fastcap"] = new() { RunCmdTimeoutMs = 1_000, WorkerTimeoutMs = 1_000 },
                },
            });
            const string fastSess = "sess-fast";
            await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 3,
                ["method"] = "initialize",
                ["params"] = new JsonObject
                {
                    ["protocolVersion"] = "2025-03-26",
                    ["clientInfo"] = new JsonObject { ["name"] = "fastcap-client" },
                },
            }, sessionId: fastSess);

            var runResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 4,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = "Start-Sleep -Seconds 5",
                        ["shell"] = "pwsh",
                        ["timeoutMs"] = 10_000,
                    },
                },
            }, sessionId: fastSess);

            string text = runResp!["result"]!["content"]![0]!["text"]!.GetValue<string>();
            using var doc = JsonDocument.Parse(text);
            Assert.Equal("running", doc.RootElement.GetProperty("status").GetString());
            string jobId = doc.RootElement.GetProperty("jobId").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(jobId));

            // Clean up background job
            await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 5,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "job_ctl",
                    ["arguments"] = new JsonObject { ["action"] = "kill", ["jobId"] = jobId },
                },
            }, sessionId: fastSess);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // ------------------------------------------------------------------
    // 2. Non-blocking awaiting_approval continuation + approval:<id>
    // ------------------------------------------------------------------

    [Fact]
    public async Task ApprovalQueue_AwaitingApprovalContinuation_SupportsApprovalPrefixAndRejectsBadStates()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp_v161_apr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "runtime-settings.json");

        try
        {
            var settings = new RuntimeSettings(settingsPath, persistOnChange: false);
            settings.ApplyPatch(new RuntimeSettingsPatch { HighRiskConfirmEnabled = true });

            var queue = new ApprovalQueue(
                ttl: TimeSpan.FromMinutes(5),
                waitTimeout: TimeSpan.FromMilliseconds(100),
                approveUrlBuilder: r => $"https://gw.example.test/ui/approve/{r.Id}?sig={r.Signature}");
            var server = new McpServer(settings: settings, approvalQueue: queue);

            const string cmd = "echo HKLM test_v161 && exit 0";
            var firstResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = cmd,
                        ["shell"] = "cmd",
                        ["cwd"] = tempDir,
                    },
                },
            }, sessionId: "sess-apr-1");

            JsonNode? structured = firstResp!["result"]?["structuredContent"];
            Assert.NotNull(structured);
            Assert.Equal("awaiting_approval", structured!["status"]!.GetValue<string>());
            string approvalId = structured["approvalId"]!.GetValue<string>();
            Assert.StartsWith("apr_", approvalId);
            Assert.Contains($"/ui/approve/{approvalId}?sig=", structured["approveUrl"]!.GetValue<string>());
            Assert.False(string.IsNullOrWhiteSpace(structured["expiresAt"]!.GetValue<string>()));
            Assert.Contains($"confirmToken=\"approval:{approvalId}\"", structured["hint"]!.GetValue<string>());

            // Prefix-only token must fail cleanly without creating a new record
            int countBefore = queue.ListAll().Length;
            var emptyPrefixResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 2,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = cmd,
                        ["shell"] = "cmd",
                        ["cwd"] = tempDir,
                        ["confirmToken"] = "approval:",
                    },
                },
            }, sessionId: "sess-apr-1");
            Assert.Contains("ERR_APPROVAL_NOT_FOUND", emptyPrefixResp!.ToJsonString());
            Assert.Equal(countBefore, queue.ListAll().Length);

            // Retrying with approval:<id> while still pending stays awaiting_approval
            var pendingRetry = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 3,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = cmd,
                        ["shell"] = "cmd",
                        ["cwd"] = tempDir,
                        ["confirmToken"] = $"approval:{approvalId}",
                    },
                },
            }, sessionId: "sess-apr-1");
            Assert.Equal("awaiting_approval", pendingRetry!["result"]!["structuredContent"]!["status"]!.GetValue<string>());

            // Approve out-of-band: server auto-executes the deferred jobId from snapshot (eliminating confirmToken replay)
            string deferredJobId = structured["jobId"]!.GetValue<string>();
            Assert.Equal("job-" + approvalId, deferredJobId);
            Assert.True(queue.TryDecide(approvalId, approve: true, decidedBy: "human-ui"));

            // Mismatched session must still be rejected if someone tries to replay confirmToken
            var mismatchResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 4,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = cmd,
                        ["shell"] = "cmd",
                        ["cwd"] = tempDir,
                        ["confirmToken"] = $"approval:{approvalId}",
                    },
                },
            }, sessionId: "sess-other-user");
            Assert.Contains("ERR_APPROVAL_MISMATCH", mismatchResp!.ToJsonString());

            // Auto-executed job completes in background and is readable via job_ctl(status)
            string statusText = "";
            for (int i = 0; i < 40; i++)
            {
                var statusResp = await server.HandleMessageAsync(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = 50 + i,
                    ["method"] = "tools/call",
                    ["params"] = new JsonObject
                    {
                        ["name"] = "job_ctl",
                        ["arguments"] = new JsonObject
                        {
                            ["action"] = "status",
                            ["jobId"] = deferredJobId,
                        },
                    },
                }, sessionId: "sess-apr-1");
                statusText = statusResp!.ToJsonString();
                if (statusText.Contains("HKLM test_v161", StringComparison.Ordinal))
                {
                    break;
                }
                await Task.Delay(50);
            }
            Assert.Contains("HKLM test_v161", statusText);

            // Replaying already-consumed token must fail
            var replayResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 6,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = cmd,
                        ["shell"] = "cmd",
                        ["cwd"] = tempDir,
                        ["confirmToken"] = $"approval:{approvalId}",
                    },
                },
            }, sessionId: "sess-apr-1");
            Assert.Contains("ERR_APPROVAL_CONSUMED", replayResp!.ToJsonString());
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ApprovalQueue_ExpiredAndDenied_RejectedCleanly()
    {
        var shortQueue = new ApprovalQueue(ttl: TimeSpan.FromMilliseconds(40), waitTimeout: TimeSpan.Zero);
        var expReq = await shortQueue.CheckOrEnqueueAsync("run_cmd", "sc stop foo", "service", null, "s1", @"D:\Work");
        Assert.Equal("awaiting_approval", expReq.Status);
        Assert.NotNull(expReq.ApproveUrl);
        Assert.NotNull(expReq.ExpiresAtUtc);

        await Task.Delay(70);
        var expRetry = await shortQueue.CheckOrEnqueueAsync("run_cmd", "sc stop foo", "service", $"approval:{expReq.ApprovalId}", "s1", @"D:\Work");
        Assert.False(expRetry.Allowed);
        Assert.Equal("ERR_APPROVAL_EXPIRED", expRetry.Code);

        var denyQueue = new ApprovalQueue(ttl: TimeSpan.FromMinutes(5), waitTimeout: TimeSpan.Zero);
        var denyReq = await denyQueue.CheckOrEnqueueAsync("run_cmd", "sc stop bar", "service", null, "s1", @"D:\Work");
        Assert.True(denyQueue.TryDecide(denyReq.ApprovalId!, approve: false, decidedBy: "human"));

        var denyRetry = await denyQueue.CheckOrEnqueueAsync("run_cmd", "sc stop bar", "service", $"approval:{denyReq.ApprovalId}", "s1", @"D:\Work");
        Assert.False(denyRetry.Allowed);
        Assert.Equal("ERR_APPROVAL_DENIED", denyRetry.Code);
    }

    // ------------------------------------------------------------------
    // 3. click_element / type_into_element expired ID inline diff
    // ------------------------------------------------------------------

    [Fact]
    public void ClickAndTypeIntoElement_MissingOrStaleId_AttachFailureSnapshotDiff()
    {
        var okBtn = new StubUiaNode("Button", "OK", 10, 20, 80, 30, focusable: true);
        var editBox = new StubUiaNode("Edit", "Input", 10, 60, 200, 30, focusable: true);
        var root = new StubUiaNode("Window", "TestWindow", 0, 0, 800, 600, [okBtn, editBox]);
        var target = new TargetWindowInfo(0x5555, "TestWindow", 1.0, new Rectangle(0, 0, 800, 600));

        var engine = new SnapshotEngine(new StubTreeReader(root), new NoOpOcrProvider(), new StubWindowResolver(target));
        engine.GetSnapshotResult();

        var gui = new GuiServer(
            engine,
            getForegroundWindow: () => 0x5555,
            clickMouse: (_, _, _, _) => { },
            typeText: (_, _) => { },
            getWindowSummary: hwnd => new ForegroundWindowSummary(hwnd, "TestWindow", "testapp", "TestWnd"));

        // click_element missing elementId -> ERR_ELEMENT_NOT_FOUND + failureSnapshot
        var clickMissing = gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "click_element",
                ["arguments"] = new JsonObject { ["elementId"] = "999" },
            },
        });
        Assert.True(clickMissing!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal(SnapshotErrorCodes.ElementNotFound, clickMissing["result"]!["code"]!.GetValue<string>());
        JsonNode? clickSnap = clickMissing["result"]!["structuredContent"]!["failureSnapshot"];
        Assert.NotNull(clickSnap);
        Assert.Equal("testapp", clickSnap!["foreground"]!["processName"]!.GetValue<string>());
        Assert.Contains("mode=diff", clickSnap["snapshotDiff"]!.GetValue<string>());

        // click_element stale snapshotId -> ERR_STALE_SNAPSHOT + failureSnapshot
        var clickStale = gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "click_element",
                ["arguments"] = new JsonObject { ["elementId"] = "1", ["snapshotId"] = "snap_0000" },
            },
        });
        Assert.True(clickStale!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal(SnapshotErrorCodes.StaleSnapshot, clickStale["result"]!["code"]!.GetValue<string>());
        Assert.NotNull(clickStale["result"]!["structuredContent"]!["failureSnapshot"]);

        // type_into_element missing elementId -> ERR_ELEMENT_NOT_FOUND + failureSnapshot
        var typeMissing = gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 3,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "type_into_element",
                ["arguments"] = new JsonObject { ["elementId"] = "999", ["text"] = "hello" },
            },
        });
        Assert.True(typeMissing!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal(SnapshotErrorCodes.ElementNotFound, typeMissing["result"]!["code"]!.GetValue<string>());
        Assert.NotNull(typeMissing["result"]!["structuredContent"]!["failureSnapshot"]);

        // type_into_element stale snapshotId -> ERR_STALE_SNAPSHOT + failureSnapshot (also present in text payload)
        var typeStale = gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 4,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "type_into_element",
                ["arguments"] = new JsonObject { ["elementId"] = "2", ["snapshotId"] = "snap_0000", ["text"] = "hello" },
            },
        });
        Assert.True(typeStale!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal(SnapshotErrorCodes.StaleSnapshot, typeStale["result"]!["code"]!.GetValue<string>());
        string textJson = typeStale["result"]!["content"]![0]!["text"]!.GetValue<string>();
        using var doc = JsonDocument.Parse(textJson);
        Assert.True(doc.RootElement.TryGetProperty("failureSnapshot", out var fs));
        Assert.Equal("testapp", fs.GetProperty("foreground").GetProperty("processName").GetString());
    }

    // ------------------------------------------------------------------
    // 4. type_text atomic clipboard paste mode + multi-monitor & DPI
    // ------------------------------------------------------------------

    [Fact]
    public void TypeText_PasteModeAutoAndClipboard_PreservesNonTextAndRestoresPlainText()
    {
        var typed = new List<string>();
        var hotkeys = new List<string>();
        var sleeps = new List<int>();
        var clipboard = new FakeClipboardAccessor();

        var dummyRoot = new StubUiaNode("Window", "W", 0, 0, 100, 100);
        var engine = new SnapshotEngine(
            new StubTreeReader(dummyRoot),
            new NoOpOcrProvider(),
            new StubWindowResolver(new TargetWindowInfo(1, "W", 1.0, new Rectangle(0, 0, 100, 100))));

        var gui = new GuiServer(
            engine,
            typeText: (t, _) => typed.Add(t),
            pressHotkey: keys => hotkeys.Add(string.Join("+", keys)),
            sleepMs: ms => sleeps.Add(ms),
            clipboardAccessor: clipboard,
            postPasteDelayMs: 150);

        // Helper checks for ShouldAutoPaste
        Assert.False(NativeInput.ShouldAutoPaste("short ascii text"));
        Assert.False(NativeInput.ShouldAutoPaste(new string('a', 79)));
        Assert.True(NativeInput.ShouldAutoPaste(new string('a', 80)));
        Assert.True(NativeInput.ShouldAutoPaste("line1\nline2"));
        Assert.True(NativeInput.ShouldAutoPaste("你好世界"));

        // Default pasteMode ("typing") keeps direct typing
        var typingResp = gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "type_text",
                ["arguments"] = new JsonObject { ["text"] = "hello world" },
            },
        });
        Assert.Null(typingResp!["result"]?["isError"]);
        Assert.Single(typed, "hello world");
        Assert.Equal(0, clipboard.SetTextCalls);
        Assert.Empty(hotkeys);

        // pasteMode="auto" on short ASCII uses direct typing
        typed.Clear();
        gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "type_text",
                ["arguments"] = new JsonObject { ["text"] = "abc", ["pasteMode"] = "auto" },
            },
        });
        Assert.Single(typed, "abc");
        Assert.Equal(0, clipboard.SetTextCalls);

        // pasteMode="auto" on non-ASCII with non-text clipboard MUST NOT overwrite clipboard
        typed.Clear();
        hotkeys.Clear();
        clipboard.NonText = true;
        clipboard.Text = null;
        var preservedResp = gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 3,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "type_text",
                ["arguments"] = new JsonObject { ["text"] = "中文测试", ["pasteMode"] = "auto" },
            },
        });
        using (var doc = JsonDocument.Parse(preservedResp!["result"]!["content"]![0]!["text"]!.GetValue<string>()))
        {
            Assert.Equal("unicode_fallback", doc.RootElement.GetProperty("mode").GetString());
            Assert.False(doc.RootElement.GetProperty("usedClipboard").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("clipboardPreserved").GetBoolean());
        }
        Assert.Equal(0, clipboard.SetTextCalls);
        Assert.Equal(0, clipboard.ClearCalls);
        Assert.Single(typed, "中文测试");
        Assert.Empty(hotkeys);

        // pasteMode="clipboard" with plain text backs up, pastes, sleeps ~150ms, restores original
        typed.Clear();
        hotkeys.Clear();
        sleeps.Clear();
        clipboard.NonText = false;
        clipboard.Text = "ORIGINAL_CLIP";
        var clipResp = gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 4,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "type_text",
                ["arguments"] = new JsonObject { ["text"] = "new line 1\nnew line 2", ["pasteMode"] = "clipboard" },
            },
        });
        using (var doc = JsonDocument.Parse(clipResp!["result"]!["content"]![0]!["text"]!.GetValue<string>()))
        {
            Assert.Equal("clipboard", doc.RootElement.GetProperty("mode").GetString());
            Assert.True(doc.RootElement.GetProperty("usedClipboard").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("clipboardPreserved").GetBoolean());
        }
        Assert.Equal(["new line 1\nnew line 2", "ORIGINAL_CLIP"], clipboard.SetHistory);
        Assert.Equal("ORIGINAL_CLIP", clipboard.Text);
        Assert.Single(hotkeys, "ctrl+v");
        Assert.Contains(150, sleeps);

        // Empty clipboard gets cleared back to empty in finally
        clipboard.Text = null;
        int clearBefore = clipboard.ClearCalls;
        NativeInput.PasteTextAtomically(
            "temp payload",
            clipboard,
            () => { },
            _ => { },
            _ => { },
            postPasteDelayMs: 150,
            settleMs: 0);
        Assert.Equal(clearBefore + 1, clipboard.ClearCalls);
        Assert.Null(clipboard.Text);

        // Exception during Ctrl+V STILL restores original clipboard text
        clipboard.Text = "MUST_RESTORE";
        Assert.Throws<InvalidOperationException>(() =>
            NativeInput.PasteTextAtomically(
                "transient",
                clipboard,
                () => throw new InvalidOperationException("inject failed"),
                _ => { },
                _ => { },
                postPasteDelayMs: 150,
                settleMs: 0));
        Assert.Equal("MUST_RESTORE", clipboard.Text);
    }

    [Theory]
    [InlineData(-1920, 0, 1920 + 1920, 1080, -1920, 0, 0, 0)]
    [InlineData(-1920, 0, 1920 + 1920, 1080, -960, 540, 16388, 32798)]
    [InlineData(-2560, -360, 2560 + 3840, 2160, -1280, 100, 13109, 13963)]
    [InlineData(-1920, 0, 4800, 1620, 0, 0, 26219, 0)] // Primary 150% monitor starts at x=0
    [InlineData(-1920, 0, 4800, 1620, 2879, 1619, 65535, 65535)] // Primary 150% bottom-right
    public void MultiMonitor_NegativeCoordsAndMixedResolution_MapAccurately(
        int vx, int vy, int vw, int vh,
        int x, int y,
        int expectedNx, int expectedNy)
    {
        var (nx, ny) = NativeInput.ToAbsoluteVirtualCoord(x, y, vx, vy, vw, vh);
        Assert.Equal(expectedNx, nx);
        Assert.Equal(expectedNy, ny);
    }

    [Theory]
    [InlineData(1.0, -1920, 0, 1920, 1080, "dpi=1")]
    [InlineData(1.5, -2880, 0, 2880, 1620, "dpi=1.5")]
    [InlineData(2.0, -3840, -120, 3840, 2160, "dpi=2")]
    public void MixedDpiAndNegativeMonitor_SnapshotAndIconMatcherPreserveCoordinates(
        double dpiScale,
        int monitorX,
        int monitorY,
        int monitorW,
        int monitorH,
        string expectedDpiHeader)
    {
        int elX = monitorX + 120;
        int elY = monitorY + 80;
        var btn = new StubUiaNode("Button", "Submit", elX, elY, 100, 40, focusable: true);
        var root = new StubUiaNode("Window", "NegMon", monitorX, monitorY, monitorW, monitorH, [btn]);
        var target = new TargetWindowInfo(0x7777, "NegMon", dpiScale, new Rectangle(monitorX, monitorY, monitorW, monitorH));

        var engine = new SnapshotEngine(new StubTreeReader(root), new NoOpOcrProvider(), new StubWindowResolver(target));
        SnapshotResult snap = engine.GetSnapshotResult();

        Assert.Contains(expectedDpiHeader, snap.Text);
        SnapshotElement resolved = engine.ResolveElement("2");
        Assert.Equal("Button", resolved.Role);
        Assert.Equal(elX, resolved.X);
        Assert.Equal(elY, resolved.Y);
        Assert.Equal(elX + 50, resolved.CenterX);
        Assert.Equal(elY + 20, resolved.CenterY);

        // ClampToBounds supports negative-origin secondary monitor
        var clamped = ScreenCapture.ClampToBounds(
            new Rectangle(monitorX - 50, monitorY + 10, 200, 100),
            new Rectangle(monitorX, monitorY, monitorW, monitorH));
        Assert.Equal(monitorX, clamped.Left);
        Assert.Equal(monitorY + 10, clamped.Top);

        // IconMatcher preserves negative originX / originY across matched coordinates
        IconMatcher.GrayImage tpl = IconMatcher.CreateBuiltInTemplate("close");
        const int hayW = 120;
        const int hayH = 120;
        byte[] pixels = new byte[hayW * hayH];
        int placeX = 30;
        int placeY = 40;
        for (int ty = 0; ty < tpl.Height; ty++)
        {
            for (int tx = 0; tx < tpl.Width; tx++)
            {
                pixels[(placeY + ty) * hayW + (placeX + tx)] = tpl.Pixels[ty * tpl.Width + tx];
            }
        }
        var hay = new IconMatcher.GrayImage(hayW, hayH, pixels);
        var matches = IconMatcher.MatchTemplateInGray(
            hay,
            tpl,
            originX: monitorX,
            originY: monitorY,
            threshold: 0.90,
            maxResults: 1,
            scales: [1.0]);

        Assert.Single(matches);
        Assert.Equal(monitorX + placeX, matches[0].X);
        Assert.Equal(monitorY + placeY, matches[0].Y);
        Assert.Equal(monitorX + placeX + tpl.Width / 2, matches[0].CenterX);
        Assert.Equal(monitorY + placeY + tpl.Height / 2, matches[0].CenterY);
    }

    // ------------------------------------------------------------------
    // 5. Native tool count & schema budget invariant
    // ------------------------------------------------------------------

    [Fact]
    public async Task ToolCountAndSchemaBudget_RemainWithinLimits()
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
}
