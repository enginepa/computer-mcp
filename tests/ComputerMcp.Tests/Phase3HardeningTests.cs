using System.Drawing;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gui;
using ComputerMcp.L1;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase3HardeningTests
{
    [Fact]
    public void EdgeGlow_ResolveSystemAccentColor_ReturnsNonBlackRgb()
    {
        var (r, g, b) = EdgeGlowOverlay.ResolveSystemAccentColor();
        Assert.True(r + g + b > 24, $"Expected non-black accent color, got ({r},{g},{b})");

        var palette = EdgeGlowOverlay.DeriveLuminousPalette((0x52, 0x39, 0x7D));
        // Dark accent must be boosted into luminous range
        Assert.True(palette.Primary.R + palette.Primary.G + palette.Primary.B > 350);

        // Verify exact mathematical continuity at the Top/Left corner seam (y = thickness - 1 vs y = thickness)
        int t = EdgeGlowOverlay.ResolveStripThickness(1920, 1080);
        Assert.InRange(t, 44, 72);
        double dTopSeam = EdgeGlowOverlay.ComputeCornerContinuousDistance(10, t - 1, 1920, 1080, t);
        double dLeftSeam = EdgeGlowOverlay.ComputeCornerContinuousDistance(10, t, 1920, 1080, t);
        Assert.True(Math.Abs(dTopSeam - dLeftSeam) < 0.05, $"Corner seam discontinuity: {dTopSeam} vs {dLeftSeam}");

        // Verify DWM-accent luminous flow visibly modulates brightness between trough and crest
        var trough = EdgeGlowOverlay.SampleAccentFlowColor(0.0, phase: 0.0, palette, energy: 0.25);
        var crest = EdgeGlowOverlay.SampleAccentFlowColor(0.25, phase: 0.0, palette, energy: 1.0);
        int lumDelta = (crest.R + crest.G + crest.B) - (trough.R + trough.G + trough.B);
        Assert.True(lumDelta > 60, $"Expected visible crest luminance boost, got delta={lumDelta}");

        int[] pixels = EdgeGlowOverlay.BuildStripPixels(0, 0, 120, t, 1920, 1080, t, palette, phase: 0.5, masterScale: 1.0);
        Assert.Equal(120 * t, pixels.Length);
        uint outerPixel = unchecked((uint)pixels[60]);
        uint innerPixel = unchecked((uint)pixels[(t - 1) * 120 + 60]);
        uint cornerInterior = unchecked((uint)pixels[20 * 120 + 20]);
        Assert.True((outerPixel >> 24) > 130, "Outer ambient glow should be clearly visible");
        Assert.True((innerPixel >> 24) < 15, "Inner halo edge should feather near zero");
        Assert.True((cornerInterior >> 24) < 120, "Corner interior (20,20) must not form a solid opaque wedge");
    }

    [Fact]
    public void UserInputWatchdog_BlocksRecentHumanInput_AndAllowsAgentEchoOrForce()
    {
        var origSys = UserInputWatchdog.SystemTickProvider;
        var origLast = UserInputWatchdog.LastInputTickProvider;
        try
        {
            uint now = 100_000;
            uint lastInput = 99_700; // 300ms ago -> human active
            UserInputWatchdog.SystemTickProvider = () => now;
            UserInputWatchdog.LastInputTickProvider = () => lastInput;

            // Default guard is 0ms (disabled): human mouse/keyboard activity must NOT block AI by default
            UserInputWatchdog.EnsureUserIdle(force: false);

            // When explicitly enabled via overrideGuardMs=1500 -> must throw ERR_USER_CONTROL
            var ex = Assert.Throws<SnapshotException>(() => UserInputWatchdog.EnsureUserIdle(force: false, overrideGuardMs: 1500));
            Assert.Equal(SnapshotErrorCodes.UserControl, ex.Code);

            // force=true bypasses guard
            UserInputWatchdog.EnsureUserIdle(force: true, overrideGuardMs: 1500);

            // Agent marks its own input at 99_650 -> lastInput 99_700 is within 180ms echo window -> allowed
            now = 99_650;
            UserInputWatchdog.MarkAgentInput();
            now = 100_000;
            UserInputWatchdog.EnsureUserIdle(force: false, overrideGuardMs: 1500);

            // SendInput updated lastInput slightly BEFORE MarkAgentInput (99_695 vs 99_700) -> still within echo window -> allowed
            now = 99_700;
            UserInputWatchdog.MarkAgentInput();
            lastInput = 99_695;
            now = 100_500;
            UserInputWatchdog.EnsureUserIdle(force: false, overrideGuardMs: 1500);

            // Idle longer than guard -> allowed
            lastInput = 95_000;
            UserInputWatchdog.EnsureUserIdle(force: false, overrideGuardMs: 1500);
        }
        finally
        {
            UserInputWatchdog.SystemTickProvider = origSys;
            UserInputWatchdog.LastInputTickProvider = origLast;
        }
    }

    [Fact]
    public async Task ProcessJobManager_SendInputAsync_FeedsInteractiveStdinAndReadsDelta()
    {
        var mgr = new ProcessJobManager();
        // Start a real interactive stdin-echo process using node (cross-shell reliable)
        string script = "const rl=require('readline').createInterface({input:process.stdin});console.log('READY');rl.on('line',l=>{console.log('ECHO:'+l);if(l==='quit')process.exit(0);});";
        var started = await mgr.RunAsync($"node -e \"{script}\"", shell: "bash", background: true);
        Assert.Equal("running", started.Status);
        Assert.False(string.IsNullOrWhiteSpace(started.JobId));

        try
        {
            // Wait deterministically for node process readiness instead of a fixed sleep (prevents slow-CI flake)
            for (int i = 0; i < 60; i++)
            {
                string st = JsonSerializer.Serialize(mgr.GetJobStatus(started.JobId!, tailLines: 10));
                if (st.Contains("READY", StringComparison.Ordinal)) break;
                await Task.Delay(100);
            }
            object res1 = await mgr.SendInputAsync(started.JobId!, "hello-cmcp", appendNewline: true, waitMs: 3000);
            string json1 = JsonSerializer.Serialize(res1);
            Assert.Contains("ECHO:hello-cmcp", json1);

            object res2 = await mgr.SendInputAsync(started.JobId!, "quit", appendNewline: true, waitMs: 3000);
            string json2 = JsonSerializer.Serialize(res2);
            Assert.Contains("ECHO:quit", json2);
        }
        finally
        {
            try { mgr.KillJob(started.JobId!); } catch { }
        }
    }

    [Fact]
    public void SnapshotEngine_RootWebAreaOnly_SkipsBrowserChromeAndStartsAtDocument()
    {
        var docChildren = new List<IUiaNode>
        {
            new StubUiaNode("Button", "Page Submit", 100, 200, 120, 36, focusable: true),
            new StubUiaNode("Edit", "Search Docs", 100, 250, 260, 32, focusable: true),
        };
        var browserRoot = new StubUiaNode("Window", "Edge Browser", 0, 0, 1280, 800, children:
        [
            new StubUiaNode("TabItem", "Browser Tab 1", 10, 5, 160, 30, focusable: true),
            new StubUiaNode("Edit", "Address and search bar", 120, 45, 700, 32, focusable: true),
            new StubUiaNode("Document", "My Web Page", 0, 90, 1280, 710, children: docChildren),
        ]);

        var engine = new SnapshotEngine(
            new StubTreeReader(browserRoot),
            new StubOcrProvider(),
            new StubWindowResolver(new TargetWindowInfo(42, "Edge Browser", 1.0, new Rectangle(0, 0, 1280, 800))));

        string fullSnap = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", RootWebAreaOnly = false });
        Assert.Contains("Browser Tab 1", fullSnap);
        Assert.Contains("Address and search bar", fullSnap);
        Assert.Contains("Page Submit", fullSnap);

        string webOnlySnap = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", RootWebAreaOnly = true });
        Assert.DoesNotContain("Browser Tab 1", webOnlySnap);
        Assert.DoesNotContain("Address and search bar", webOnlySnap);
        Assert.Contains("Page Submit", webOnlySnap);
        Assert.Contains("Search Docs", webOnlySnap);
    }

    [Fact]
    public void GuiServer_WaitForUi_MatchesElementAndTimesOutWhenAbsent()
    {
        var root = new StubUiaNode("Window", "Installer Dialog", 0, 0, 600, 400, children:
        [
            new StubUiaNode("Button", "Install Now", 200, 300, 120, 36, focusable: true),
        ]);

        var engine = new SnapshotEngine(
            new StubTreeReader(root),
            new StubOcrProvider(),
            new StubWindowResolver(new TargetWindowInfo(99, "Installer Dialog", 1.0, new Rectangle(0, 0, 600, 400))));

        var server = new GuiServer(
            engine,
            getForegroundWindow: () => 99,
            sleepMs: _ => { },
            ensureUserIdle: _ => { },
            pulseOverlay: () => { },
            markAgentInput: () => { });

        var okReq = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "wait_for_ui",
                ["arguments"] = new JsonObject
                {
                    ["elementNameContains"] = "Install",
                    ["elementRole"] = "Button",
                    ["timeoutMs"] = 500,
                    ["pollIntervalMs"] = 50,
                }
            }
        };
        JsonObject? okResp = server.HandleMessage(okReq);
        string okText = okResp?["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? string.Empty;
        Assert.Contains("\"matched\":true", okText);
        Assert.Contains("Install Now", okText);

        var timeoutReq = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "wait_for_ui",
                ["arguments"] = new JsonObject
                {
                    ["elementNameContains"] = "NonExistentButton",
                    ["timeoutMs"] = 250,
                    ["pollIntervalMs"] = 50,
                }
            }
        };
        JsonObject? timeoutResp = server.HandleMessage(timeoutReq);
        Assert.True(timeoutResp?["result"]?["isError"]?.GetValue<bool>() == true);
        string errText = timeoutResp?["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? string.Empty;
        Assert.Contains("wait_for_ui 等待超时", errText);
    }

    [Fact]
    public async Task FileTools_GbkAndUtf16Le_PreservesEncodingBomAndLineEndings()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string dir = Path.Combine(Path.GetTempPath(), "ComputerMcpEncodingTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var jobMgr = new ProcessJobManager();

            // 1. GBK (CP936) round-trip
            Encoding gbk = Encoding.GetEncoding(936);
            string gbkPath = Path.Combine(dir, "gbk.txt");
            File.WriteAllText(gbkPath, "标题：中文编码测试\r\n状态=待修复\r\n", gbk);

            var gbkRead = JsonSerializer.SerializeToNode(FileTools.ReadFile(gbkPath))!.AsObject();
            Assert.Equal("gbk", gbkRead["encoding"]!.GetValue<string>());
            Assert.Contains("标题：中文编码测试", gbkRead["content"]!.GetValue<string>());

            await FileTools.EditFileAsync(gbkPath, [new FileEditHunk("待修复", "已修复")], null, dir, jobMgr);
            byte[] gbkAfter = File.ReadAllBytes(gbkPath);
            string gbkDecoded = gbk.GetString(gbkAfter);
            Assert.Equal("标题：中文编码测试\r\n状态=已修复\r\n", gbkDecoded);

            // 2. UTF-16LE + BOM + CRLF round-trip
            string utf16Path = Path.Combine(dir, "utf16.ini");
            File.WriteAllText(utf16Path, "Key=旧值\r\nMode=Fullscreen\r\n", new UnicodeEncoding(false, true));

            await FileTools.EditFileAsync(utf16Path, [new FileEditHunk("旧值", "新值")], null, dir, jobMgr);
            byte[] utf16After = File.ReadAllBytes(utf16Path);
            Assert.True(utf16After.Length >= 2 && utf16After[0] == 0xFF && utf16After[1] == 0xFE, "UTF-16LE BOM must be preserved");
            string utf16Decoded = Encoding.Unicode.GetString(utf16After, 2, utf16After.Length - 2);
            Assert.Equal("Key=新值\r\nMode=Fullscreen\r\n", utf16Decoded);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SnapshotEngine_ContainerOnlyUia_TriggersLowUiaOcrFallback()
    {
        // Simulate Electron/Office window with >= 8 named Pane/ToolBar containers + unnamed ListItems
        var children = new List<IUiaNode>();
        for (int i = 0; i < 10; i++)
        {
            children.Add(new StubUiaNode("Pane", $"Container{i}", 10, 100 + i * 30, 800, 28));
            children.Add(new StubUiaNode("ListItem", "", 10, 100 + i * 30, 60, 28));
        }
        var root = new StubUiaNode("Window", "App", 0, 0, 1200, 800, children: children);
        var ocr = new CountingOcrProvider();
        var engine = new SnapshotEngine(
            new StubTreeReader(root),
            ocr,
            new StubWindowResolver(new TargetWindowInfo(0x2222, "App", 1.0, new Rectangle(0, 0, 1200, 800))));

        string snap = engine.GetSnapshot(new SnapshotOptions { OcrMode = "auto", MinUiaNodes = 8 });
        Assert.Equal(1, ocr.CallCount);
        Assert.Contains("ocrTrigger=low_uia", snap);
        Assert.Contains("DetectedText", snap);
    }

    [Fact]
    public void GuiServer_RunStepsSchema_ExposesMouseDragButtonAndSteps()
    {
        var server = new GuiServer();
        var listResp = server.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 7,
            ["method"] = "tools/list",
        });
        var tools = listResp!["result"]!["tools"]!.AsArray();
        var runSteps = tools.First(t => t!["name"]!.GetValue<string>() == "run_steps")!.AsObject();
        var stepProps = runSteps["inputSchema"]!["properties"]!["steps"]!["items"]!["properties"]!.AsObject();
        Assert.Contains("mouse_drag", stepProps["button"]!["description"]!.GetValue<string>());
        Assert.NotNull(stepProps["steps"]);
    }

    private sealed class CountingOcrProvider : IOcrProvider
    {
        public int CallCount { get; private set; }
        public OcrRecognitionResult Recognize(Rectangle screenBounds)
        {
            CallCount++;
            return new OcrRecognitionResult(
                OcrProvider.StatusOk,
                [new OcrTextItem("DetectedText", 120, 220, 100, 24)]);
        }
    }

    private sealed class StubUiaNode : IUiaNode
    {
        private readonly IReadOnlyList<IUiaNode> _children;
        public StubUiaNode(string role, string name, double x, double y, double w, double h, bool focusable = false, IReadOnlyList<IUiaNode>? children = null)
        {
            Role = role;
            Name = name;
            RectX = x;
            RectY = y;
            RectWidth = w;
            RectHeight = h;
            IsKeyboardFocusable = focusable;
            _children = children ?? Array.Empty<IUiaNode>();
        }
        public string Name { get; }
        public string Role { get; }
        public string Value => string.Empty;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable { get; }
        public double RectX { get; }
        public double RectY { get; }
        public double RectWidth { get; }
        public double RectHeight { get; }
        public IEnumerable<IUiaNode> GetChildren() => _children;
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
        public OcrRecognitionResult Recognize(Rectangle screenBounds) => new("skipped", Array.Empty<OcrTextItem>());
    }
}
