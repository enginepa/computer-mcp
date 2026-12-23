using System.Drawing;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gui;
using ComputerMcp.L1;
using ComputerMcp.Server;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class V160FeaturesTests : IDisposable
{
    private readonly string _tempDir;

    public V160FeaturesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-v160-{Guid.NewGuid():N}");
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

    // ------------------------------------------------------------------
    // 1. edit_file multi-file atomic write + verifyCmd async handoff
    // ------------------------------------------------------------------

    [Fact]
    public async Task EditFile_MultiFile_SuccessAndTwoPhaseAtomicAbort()
    {
        string fileA = Path.Combine(_tempDir, "a.txt");
        string fileB = Path.Combine(_tempDir, "b.txt");
        File.WriteAllText(fileA, "alpha=1\r\nbeta=2\r\n", Encoding.UTF8);
        File.WriteAllText(fileB, "gamma=3\ndelta=4\n", Encoding.UTF8);

        var server = new McpServer();

        // Fail on fileB hunk -> fileA MUST NOT be touched on disk
        var failResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "edit_file",
                ["arguments"] = new JsonObject
                {
                    ["files"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["path"] = fileA,
                            ["oldText"] = "alpha=1",
                            ["newText"] = "alpha=100",
                        },
                        new JsonObject
                        {
                            ["path"] = fileB,
                            ["edits"] = new JsonArray
                            {
                                new JsonObject { ["oldText"] = "gamma=3", ["newText"] = "gamma=300" },
                                new JsonObject { ["oldText"] = "MISSING_TOKEN", ["newText"] = "nope" },
                            }
                        }
                    }
                }
            }
        });

        Assert.True(failResp!["result"]!["isError"]!.GetValue<bool>());
        string errText = failResp["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("files[1]", errText);
        Assert.Contains("edits[1]", errText);
        Assert.Contains("b.txt", errText);
        Assert.Equal("alpha=1\r\nbeta=2\r\n", File.ReadAllText(fileA, Encoding.UTF8));
        Assert.Equal("gamma=3\ndelta=4\n", File.ReadAllText(fileB, Encoding.UTF8));

        // Succeed across both files (including chaining two edits to fileA)
        var okResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "edit_file",
                ["arguments"] = new JsonObject
                {
                    ["files"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["path"] = fileA,
                            ["oldText"] = "alpha=1",
                            ["newText"] = "alpha=10",
                        },
                        new JsonObject
                        {
                            ["path"] = fileA,
                            ["oldText"] = "alpha=10",
                            ["newText"] = "alpha=42",
                        },
                        new JsonObject
                        {
                            ["path"] = fileB,
                            ["edits"] = new JsonArray
                            {
                                new JsonObject { ["oldText"] = "gamma=3", ["newText"] = "gamma=99" },
                            }
                        }
                    }
                }
            }
        });

        Assert.Null(okResp!["result"]!["isError"]);
        Assert.Equal("alpha=42\r\nbeta=2\r\n", File.ReadAllText(fileA, Encoding.UTF8));
        Assert.Equal("gamma=99\ndelta=4\n", File.ReadAllText(fileB, Encoding.UTF8));
        string okJson = ExtractPayloadJson(okResp);
        using var doc = JsonDocument.Parse(okJson);
        Assert.Equal(2, doc.RootElement.GetProperty("filesModified").GetInt32());
        Assert.Equal(3, doc.RootElement.GetProperty("totalHunksApplied").GetInt32());
    }

    [Fact]
    public async Task EditFile_VerifyCmd_DefaultTimeoutIs10s_AndHandsOffAsyncWithoutRollback()
    {
        Assert.Equal(10_000, FileTools.DefaultVerifyTimeoutMs);

        string target = Path.Combine(_tempDir, "async-verify.txt");
        File.WriteAllText(target, "before=1\n", Encoding.UTF8);
        var jobMgr = new ProcessJobManager();

        // Sync verify finishes quickly
        object syncObj = await FileTools.EditFileAsync(
            target,
            [new FileEditHunk("before=1", "after=2")],
            verifyCmd: "echo quick-ok",
            cwd: _tempDir,
            jobManager: jobMgr,
            verifyCmdApproved: false,
            verifyTimeoutMs: 5_000);
        using var syncDoc = JsonDocument.Parse(JsonSerializer.Serialize(syncObj));
        Assert.Equal("completed", syncDoc.RootElement.GetProperty("verifyStatus").GetString());
        Assert.Equal(JsonValueKind.Null, syncDoc.RootElement.GetProperty("verifyJobId").ValueKind);
        Assert.Equal("after=2\n", File.ReadAllText(target, Encoding.UTF8));

        // Slow verify exceeds verifyTimeoutMs -> hands off to background job without rolling back file
        object asyncObj = await FileTools.EditFileAsync(
            target,
            [new FileEditHunk("after=2", "after=3")],
            verifyCmd: "sleep 4 && echo slow-done",
            cwd: _tempDir,
            jobManager: jobMgr,
            verifyCmdApproved: false,
            verifyTimeoutMs: 1_000);
        using var asyncDoc = JsonDocument.Parse(JsonSerializer.Serialize(asyncObj));
        string? jobId = asyncDoc.RootElement.GetProperty("verifyJobId").GetString();
        string? status = asyncDoc.RootElement.GetProperty("verifyStatus").GetString();

        try
        {
            Assert.False(string.IsNullOrWhiteSpace(jobId));
            Assert.Equal("running", status);
            Assert.Equal("after=3\n", File.ReadAllText(target, Encoding.UTF8));
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(jobId)) jobMgr.KillJob(jobId);
        }
    }

    // ------------------------------------------------------------------
    // 2. grep_code optional contextLines
    // ------------------------------------------------------------------

    [Fact]
    public async Task GrepCode_ContextLines_RgAndFallbackBehaviorAndClamping()
    {
        string file = Path.Combine(_tempDir, "sample.cs");
        string[] lines =
        [
            "line 1 alpha",
            "line 2 beta",
            "line 3 NEEDLE_ONE",
            "line 4 delta",
            "line 5 epsilon",
            "line 6 zeta",
            "line 7 eta",
            "line 8 NEEDLE_TWO",
            "line 9 theta",
            "line 10 iota",
        ];
        File.WriteAllLines(file, lines, Encoding.UTF8);

        // Fallback with contextLines=0 -> only matching lines
        object fb0 = SearchTools.GrepCodeFallback("NEEDLE_", file, ignoreCase: true, maxResults: 50, contextLines: 0);
        using var fb0Doc = JsonDocument.Parse(JsonSerializer.Serialize(fb0));
        string[] fb0Matches = fb0Doc.RootElement.GetProperty("matches").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(2, fb0Matches.Length);
        Assert.DoesNotContain(fb0Matches, m => m.Contains("line 2 beta"));
        Assert.DoesNotContain(fb0Matches, m => m == "--");

        // Fallback with contextLines=1 -> match + 1 before/after + '--' separator
        object fb1 = SearchTools.GrepCodeFallback("NEEDLE_", file, ignoreCase: true, maxResults: 50, contextLines: 1);
        using var fb1Doc = JsonDocument.Parse(JsonSerializer.Serialize(fb1));
        string[] fb1Matches = fb1Doc.RootElement.GetProperty("matches").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Contains(fb1Matches, m => m.EndsWith("-2-line 2 beta"));
        Assert.Contains(fb1Matches, m => m.EndsWith(":3:line 3 NEEDLE_ONE"));
        Assert.Contains(fb1Matches, m => m.EndsWith("-4-line 4 delta"));
        Assert.Contains("--", fb1Matches);
        Assert.Contains(fb1Matches, m => m.EndsWith("-7-line 7 eta"));
        Assert.Contains(fb1Matches, m => m.EndsWith(":8:line 8 NEEDLE_TWO"));
        Assert.Contains(fb1Matches, m => m.EndsWith("-9-line 9 theta"));

        // Fallback clamping: negative -> 0, >10 -> 10 (no crash, all 10 lines returned without duplicates)
        object fbNeg = SearchTools.GrepCodeFallback("NEEDLE_ONE", file, contextLines: -5);
        using var fbNegDoc = JsonDocument.Parse(JsonSerializer.Serialize(fbNeg));
        Assert.Equal(1, fbNegDoc.RootElement.GetProperty("count").GetInt32());

        object fbHigh = SearchTools.GrepCodeFallback("NEEDLE_", file, contextLines: 99);
        using var fbHighDoc = JsonDocument.Parse(JsonSerializer.Serialize(fbHigh));
        Assert.Equal(10, fbHighDoc.RootElement.GetProperty("count").GetInt32());

        // Real GrepCodeAsync path (uses rg if present on PATH) + McpServer wiring
        var server = new McpServer();
        var grep0Resp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "grep_code",
                ["arguments"] = new JsonObject
                {
                    ["path"] = file,
                    ["pattern"] = "NEEDLE_ONE",
                }
            }
        });
        using var g0Doc = JsonDocument.Parse(ExtractPayloadJson(grep0Resp!));
        Assert.Equal(1, g0Doc.RootElement.GetProperty("count").GetInt32());

        var grep2Resp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "grep_code",
                ["arguments"] = new JsonObject
                {
                    ["path"] = file,
                    ["pattern"] = "NEEDLE_ONE",
                    ["contextLines"] = 2,
                }
            }
        });
        using var g2Doc = JsonDocument.Parse(ExtractPayloadJson(grep2Resp!));
        Assert.Equal(5, g2Doc.RootElement.GetProperty("count").GetInt32());
        string[] g2Matches = g2Doc.RootElement.GetProperty("matches").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Contains(g2Matches, m => m.Contains("line 1 alpha"));
        Assert.Contains(g2Matches, m => m.Contains("line 5 epsilon"));
    }

    // ------------------------------------------------------------------
    // 3. run_steps expectedWindow guard + semantic click_target + failure diff
    // ------------------------------------------------------------------

    [Fact]
    public void RunSteps_ExpectedWindowGuard_FailsFastWithFailureSnapshotOnDrift()
    {
        long currentFg = 0x1001;
        var root = new StubNode("Window", "Editor - Doc", 0, 0, 800, 600, [
            new StubNode("Button", "Save", 10, 10, 80, 30, canInvoke: true)
        ]);
        var clicks = new List<string>();
        var gui = CreateGui(
            root,
            () => currentFg,
            hwnd => hwnd == 0x1001
                ? new ForegroundWindowSummary(0x1001, "Editor - Doc", "notepad", "Notepad")
                : new ForegroundWindowSummary(0x2002, "Browser - Chat", "chrome", "Chrome_WidgetWin_1"),
            onClick: (x, y, btn, _) => clicks.Add($"{x},{y},{btn}"));

        // Top-level expectedWindow matches -> click succeeds
        var okResp = CallRunSteps(gui, new JsonObject
        {
            ["expectedWindow"] = "notepad",
            ["steps"] = new JsonArray
            {
                new JsonObject { ["action"] = "mouse_click", ["x"] = 20, ["y"] = 25 }
            }
        });
        Assert.Null(okResp["isError"]);
        Assert.Single(clicks);

        // Drift foreground -> fail-fast BEFORE clicking, attach failureSnapshot
        currentFg = 0x2002;
        var failResp = CallRunSteps(gui, new JsonObject
        {
            ["expectedWindow"] = "Editor",
            ["steps"] = new JsonArray
            {
                new JsonObject { ["action"] = "mouse_click", ["x"] = 50, ["y"] = 60 }
            }
        });
        Assert.True(failResp["isError"]!.GetValue<bool>());
        Assert.Single(clicks); // No second click occurred

        using var summary = JsonDocument.Parse(failResp["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(0, summary.RootElement.GetProperty("failedIndex").GetInt32());
        Assert.Equal(SnapshotErrorCodes.FocusChanged, summary.RootElement.GetProperty("steps")[0].GetProperty("errorCode").GetString());
        JsonElement snap = summary.RootElement.GetProperty("failureSnapshot");
        Assert.Equal("chrome", snap.GetProperty("foreground").GetProperty("processName").GetString());
        Assert.False(string.IsNullOrWhiteSpace(snap.GetProperty("snapshotDiff").GetString()));

        // Step-level expectedWindow overrides top-level expectedWindow
        var overrideResp = CallRunSteps(gui, new JsonObject
        {
            ["expectedWindow"] = "notepad",
            ["steps"] = new JsonArray
            {
                new JsonObject { ["action"] = "mouse_click", ["x"] = 50, ["y"] = 60, ["expectedWindow"] = "chrome" }
            }
        });
        Assert.Null(overrideResp["isError"]);
        Assert.Equal(2, clicks.Count);
    }

    [Fact]
    public void RunSteps_ClickTarget_UniqueClicks_ZeroOrAmbiguousFailWithCandidates()
    {
        var saveBtn = new StubNode("Button", "Save", 10, 10, 80, 30, canInvoke: true);
        var saveLabel = new StubNode("Text", "Save status", 100, 10, 100, 30);
        var okBtn = new StubNode("Button", "OK", 200, 10, 60, 30, canInvoke: true);
        var root = new StubNode("Window", "Dialog", 0, 0, 800, 600, [saveBtn, saveLabel, okBtn]);

        var gui = CreateGui(
            root,
            () => 0x1001,
            _ => new ForegroundWindowSummary(0x1001, "Dialog", "demo", "DemoDlg"));

        // 0 matches -> ERR_ELEMENT_NOT_FOUND + empty candidates + failureSnapshot
        var noneResp = CallRunSteps(gui, new JsonObject
        {
            ["steps"] = new JsonArray
            {
                new JsonObject { ["action"] = "click_target", ["target"] = "NonExistentButton" }
            }
        });
        Assert.True(noneResp["isError"]!.GetValue<bool>());
        using (var doc = JsonDocument.Parse(noneResp["content"]![0]!["text"]!.GetValue<string>()))
        {
            var step0 = doc.RootElement.GetProperty("steps")[0];
            Assert.Equal(SnapshotErrorCodes.ElementNotFound, step0.GetProperty("errorCode").GetString());
            Assert.Equal(0, step0.GetProperty("candidates").GetArrayLength());
            Assert.Equal("demo", doc.RootElement.GetProperty("failureSnapshot").GetProperty("foreground").GetProperty("processName").GetString());
        }

        // >= 2 matches -> ERR_AMBIGUOUS_TARGET + returns both candidate matches
        var ambResp = CallRunSteps(gui, new JsonObject
        {
            ["steps"] = new JsonArray
            {
                new JsonObject { ["action"] = "click_target", ["target"] = "Save" }
            }
        });
        Assert.True(ambResp["isError"]!.GetValue<bool>());
        using (var doc = JsonDocument.Parse(ambResp["content"]![0]!["text"]!.GetValue<string>()))
        {
            var step0 = doc.RootElement.GetProperty("steps")[0];
            Assert.Equal(SnapshotErrorCodes.AmbiguousTarget, step0.GetProperty("errorCode").GetString());
            Assert.Equal(2, step0.GetProperty("candidates").GetArrayLength());
            Assert.Equal(0, saveBtn.InvokeCount);
        }

        // Disambiguated with controlType=Button -> exactly 1 match -> invokes it
        var hitResp = CallRunSteps(gui, new JsonObject
        {
            ["steps"] = new JsonArray
            {
                new JsonObject { ["action"] = "click_target", ["target"] = "Save", ["controlType"] = "Button" }
            }
        });
        Assert.Null(hitResp["isError"]);
        Assert.Equal(1, saveBtn.InvokeCount);
    }

    // ------------------------------------------------------------------
    // 4. StrategyCache v2 (execution-method decision tree)
    // ------------------------------------------------------------------

    [Fact]
    public void StrategyCacheV2_RoutesByControlType_Persists_AndForcesFallbackAfterTwoFailures()
    {
        string cachePath = Path.Combine(_tempDir, "strategy-v2.json");
        var cache = new StrategyCache(cachePath);

        // Cold start returns default first candidate
        Assert.Equal(ExecutionMethods.UiaInvoke, cache.RecommendExecutionMethod("app.exe", "MainWnd", "Button"));
        Assert.Equal(ExecutionMethods.UiaValue, cache.RecommendExecutionMethod("app.exe", "MainWnd", "Edit", StrategyCache.DefaultTypeMethodOrder));

        // 1 failure on uia_invoke does NOT demote yet
        cache.RecordMethodOutcome("app.exe", "MainWnd", "Button", ExecutionMethods.UiaInvoke, success: false, elapsedMs: 12);
        Assert.False(cache.IsMethodDemoted("app.exe", "MainWnd", "Button", ExecutionMethods.UiaInvoke));
        Assert.Equal(ExecutionMethods.UiaInvoke, cache.RecommendExecutionMethod("app.exe", "MainWnd", "Button"));

        // 2nd consecutive failure -> forced fallback to bg_message
        cache.RecordMethodOutcome("app.exe", "MainWnd", "Button", ExecutionMethods.UiaInvoke, success: false, elapsedMs: 12);
        Assert.True(cache.IsMethodDemoted("app.exe", "MainWnd", "Button", ExecutionMethods.UiaInvoke));
        Assert.Equal(ExecutionMethods.BgMessage, cache.RecommendExecutionMethod("app.exe", "MainWnd", "Button"));

        // Edit control on the SAME window stays isolated
        Assert.False(cache.IsMethodDemoted("app.exe", "MainWnd", "Edit", ExecutionMethods.UiaInvoke));
        Assert.Equal(ExecutionMethods.UiaValue, cache.RecommendExecutionMethod("app.exe", "MainWnd", "Edit", StrategyCache.DefaultTypeMethodOrder));

        // Implicit retry negative feedback demotes bg_message after 2 consecutive retries -> physical_click
        cache.RecordImplicitRetry("app.exe", "MainWnd", "Button", ExecutionMethods.BgMessage, elapsedMs: 250);
        cache.RecordImplicitRetry("app.exe", "MainWnd", "Button", ExecutionMethods.BgMessage, elapsedMs: 300);
        Assert.Equal(ExecutionMethods.PhysicalClick, cache.RecommendExecutionMethod("app.exe", "MainWnd", "Button"));

        // Persistence round-trip + v1 lookup compatibility
        cache.RecordOutcome("app.exe", "MainWnd", "L1_UIA", true, 15, 20);
        cache.RecordOutcome("app.exe", "MainWnd", "L1_UIA", true, 14, 22);
        var reloaded = new StrategyCache(cachePath);
        Assert.Equal(ExecutionMethods.PhysicalClick, reloaded.RecommendExecutionMethod("app.exe", "MainWnd", "Button"));
        Assert.Equal("auto", reloaded.RecommendOcrMode("app.exe", "MainWnd"));

        // Local Rect visual helper
        var blank = new IconMatcher.GrayImage(16, 16, new byte[256]);
        byte[] changedPixels = new byte[256];
        for (int i = 0; i < 128; i++) changedPixels[i] = 200;
        var changed = new IconMatcher.GrayImage(16, 16, changedPixels);
        LocalRectCheckResult rDiff = StrategyCache.EvaluateLocalRectOutcome(blank, changed, changed);
        Assert.True(rDiff.Changed);
        Assert.True(rDiff.IsStable);
        LocalRectCheckResult rSame = StrategyCache.EvaluateLocalRectOutcome(blank, blank, blank);
        Assert.False(rSame.Changed);
        Assert.True(rSame.IsStable);
        Assert.True(StrategyCache.EvaluateControlStateOutcome("a", "b", patternSucceeded: true));
        Assert.False(StrategyCache.EvaluateControlStateOutcome("a", "a", patternSucceeded: false));
    }

    [Fact]
    public void GuiServer_WiresStrategyCacheV2_ForcesFallbackAfterTwoUiaFailures_AndRecordsVisualOutcome()
    {
        var btn = new StubNode("Button", "Apply", 20, 20, 80, 30, canInvoke: false);
        var root = new StubNode("Window", "Settings", 0, 0, 800, 600, [btn]);
        int physicalClicks = 0;
        int patchCalls = 0;

        var gui = CreateGui(
            root,
            () => 0x1001,
            _ => new ForegroundWindowSummary(0x1001, "Settings", "myapp", "MySettingsWnd"),
            onClick: (_, _, _, _) => physicalClicks++,
            capturePatch: (_, _, _) =>
            {
                patchCalls++;
                byte val = (byte)((patchCalls % 2 == 0) ? 200 : 10);
                return new IconMatcher.GrayImage(16, 16, Enumerable.Repeat(val, 256).ToArray());
            });

        // Take snapshot so element e1 is registered
        gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "get_screen_snapshot",
                ["arguments"] = new JsonObject { ["ocrMode"] = "off" }
            }
        });
        string elId = gui.SnapshotEngine.LastSession!.OrderedElements.First(e => e.Role == "Button").Id;

        // First 2 clicks fail TryBackgroundInvoke -> record 2 failures -> demote uia_invoke
        for (int i = 0; i < 2; i++)
        {
            var r = gui.HandleMessage(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 10 + i,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "click_element",
                    ["arguments"] = new JsonObject
                    {
                        ["elementId"] = elId,
                        ["verifyVisualChange"] = true,
                    }
                }
            });
            Assert.Null(r!["result"]!["isError"]);
        }

        Assert.Equal(2, btn.InvokeAttempts);
        Assert.Equal(2, physicalClicks);
        Assert.True(gui.SnapshotEngine.StrategyCache.IsMethodDemoted("myapp", "MySettingsWnd", "Button", ExecutionMethods.UiaInvoke));

        // 3rd click MUST skip TryBackgroundInvoke due to forced fallback
        gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 12,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "click_element",
                ["arguments"] = new JsonObject
                {
                    ["elementId"] = elId,
                    ["verifyVisualChange"] = true,
                }
            }
        });

        Assert.Equal(2, btn.InvokeAttempts); // Skipped UIA invoke on 3rd attempt
        Assert.Equal(3, physicalClicks);
        Assert.False(gui.SnapshotEngine.StrategyCache.IsMethodDemoted("myapp", "MySettingsWnd", "Button", ExecutionMethods.PhysicalClick));
    }

    // ------------------------------------------------------------------
    // 5. ZERO new top-level MCP tools
    // ------------------------------------------------------------------

    [Fact]
    public async Task McpServer_ToolsList_RemainsClosedAt25NativeTools()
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
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static string ExtractPayloadJson(JsonObject resp)
    {
        JsonArray content = resp["result"]!["content"]!.AsArray();
        return content[^1]!["text"]!.GetValue<string>();
    }

    private static JsonObject CallRunSteps(GuiServer gui, JsonObject args)
    {
        JsonObject? resp = gui.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "run_steps",
                ["arguments"] = args,
            }
        });
        return resp!["result"]!.AsObject();
    }

    private static GuiServer CreateGui(
        IUiaNode root,
        Func<long> getForeground,
        Func<long, ForegroundWindowSummary> getSummary,
        Action<int, int, string, int>? onClick = null,
        Func<int, int, int, IconMatcher.GrayImage>? capturePatch = null)
    {
        var engine = new SnapshotEngine(
            new StubTreeReader(root),
            new StubOcrProvider(),
            new StubWindowResolver(new TargetWindowInfo(0x1001, root.Name, 1.0, new Rectangle(0, 0, 800, 600))),
            strategyCache: new StrategyCache(Path.Combine(Path.GetTempPath(), $"cmcp-v160-sc-{Guid.NewGuid():N}.json")));

        return new GuiServer(
            engine,
            getForegroundWindow: getForeground,
            clickMouse: onClick ?? ((_, _, _, _) => { }),
            sleepMs: _ => { },
            elevationProbe: hwnd => new WindowTools.WindowElevationInfo(getSummary(hwnd).ProcessName, false),
            currentElevationProbe: () => false,
            capturePatch: capturePatch,
            getWindowSummary: getSummary);
    }

    private sealed class StubNode(
        string role,
        string name,
        double x,
        double y,
        double w,
        double h,
        IReadOnlyList<IUiaNode>? children = null,
        bool canInvoke = false) : IUiaNode
    {
        public int InvokeCount { get; private set; }
        public int InvokeAttempts { get; private set; }
        public string Name => name;
        public string Role => role;
        public string Value => string.Empty;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable => true;
        public double RectX => x;
        public double RectY => y;
        public double RectWidth => w;
        public double RectHeight => h;
        public IEnumerable<IUiaNode> GetChildren() => children ?? Array.Empty<IUiaNode>();

        public bool TryBackgroundInvoke(out string patternUsed)
        {
            InvokeAttempts++;
            if (canInvoke)
            {
                InvokeCount++;
                patternUsed = "InvokePattern";
                return true;
            }
            patternUsed = string.Empty;
            return false;
        }
    }

    private sealed class StubTreeReader(IUiaNode root) : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => root;
    }

    private sealed class StubWindowResolver(TargetWindowInfo info) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => info;
    }

    private sealed class StubOcrProvider : IOcrProvider
    {
        public OcrRecognitionResult Recognize(Rectangle bounds) =>
            new(OcrProvider.StatusSkipped, Array.Empty<OcrTextItem>());
    }
}
