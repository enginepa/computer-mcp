// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json.Nodes;
using ComputerMcp.Gui;
using Xunit;

namespace ComputerMcp.Tests;

public class BackgroundParallelMvpTests
{
    [Fact]
    public void ScreenCapture_HasNonBlankContent_RejectsBlackAndTransparent_AcceptsRenderedPixels()
    {
        using var black = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(black)) g.Clear(Color.Black);
        Assert.False(ScreenCapture.HasNonBlankContent(black));

        using var transparent = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(transparent)) g.Clear(Color.Transparent);
        Assert.False(ScreenCapture.HasNonBlankContent(transparent));

        using var rendered = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(rendered))
        {
            g.Clear(Color.Black);
            g.FillRectangle(Brushes.SteelBlue, 16, 16, 32, 32);
        }
        Assert.True(ScreenCapture.HasNonBlankContent(rendered));
    }

    [Fact]
    public void ScreenCapture_TryCaptureWindowOffscreen_InvalidHwndReturnsFalseAndDesktopCopy()
    {
        using var target = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(target);
        bool ok = ScreenCapture.TryCaptureWindowOffscreen(IntPtr.Zero, new Rectangle(0, 0, 32, 32), g, out string source);
        Assert.False(ok);
        Assert.Equal("desktop_copy", source);
    }

    [Fact]
    public void ClickElement_DefaultsToBackgroundUia_WithoutStealingFocusOrCallingSendInput()
    {
        var btn = new BackgroundCapableUiaNode("Button", "Save", 100, 100, 80, 30, canInvoke: true);
        var root = new BackgroundCapableUiaNode("Window", "Editor", 0, 0, 800, 600, children: [btn]);
        int sendInputClicks = 0;
        int focusCalls = 0;

        var server = CreateServer(
            root,
            windowHwnd: 0x1001,
            foregroundHwnd: 0x9999, // Different foreground window (human is using another app)
            onClick: () => sendInputClicks++,
            onFocus: () => focusCalls++);

        string elementId = TakeSnapshotAndGetFirstId(server);
        JsonObject result = CallTool(server, "click_element", new JsonObject { ["elementId"] = elementId });

        Assert.Equal("uia_background", result["executionMode"]!.GetValue<string>());
        Assert.Equal("InvokePattern", result["uiaPattern"]!.GetValue<string>());
        Assert.Equal(1, btn.InvokeCount);
        Assert.Equal(0, sendInputClicks);
        Assert.Equal(0, focusCalls);
    }

    [Fact]
    public void ClickElement_ExplicitPreferBackgroundFalse_UsesSendInput()
    {
        var btn = new BackgroundCapableUiaNode("Button", "Save", 100, 100, 80, 30, canInvoke: true);
        var root = new BackgroundCapableUiaNode("Window", "Editor", 0, 0, 800, 600, children: [btn]);
        int sendInputClicks = 0;

        var server = CreateServer(
            root,
            windowHwnd: 0x1001,
            foregroundHwnd: 0x1001,
            onClick: () => sendInputClicks++);

        string elementId = TakeSnapshotAndGetFirstId(server);
        JsonObject result = CallTool(server, "click_element", new JsonObject
        {
            ["elementId"] = elementId,
            ["preferBackground"] = false,
        });

        Assert.Equal("send_input", result["executionMode"]!.GetValue<string>());
        Assert.Equal(0, btn.InvokeCount);
        Assert.Equal(1, sendInputClicks);
    }

    [Fact]
    public void TypeIntoElement_DefaultsToBackgroundUia_AndSupportsBackgroundSubmit()
    {
        var edit = new BackgroundCapableUiaNode("Edit", "Search", 50, 50, 200, 28, canSetValue: true, canSubmit: true);
        var root = new BackgroundCapableUiaNode("Window", "App", 0, 0, 800, 600, children: [edit]);
        int sendInputTypes = 0;

        var server = CreateServer(
            root,
            windowHwnd: 0x2002,
            foregroundHwnd: 0x8888, // Human holds focus elsewhere
            onType: () => sendInputTypes++);

        string elementId = TakeSnapshotAndGetFirstId(server);
        JsonObject result = CallTool(server, "type_into_element", new JsonObject
        {
            ["elementId"] = elementId,
            ["text"] = "hello world",
            ["submit"] = true,
        });

        Assert.Equal("uia_background", result["executionMode"]!.GetValue<string>());
        Assert.Equal("uia_value_pattern+post_enter", result["typed"]!["mode"]!.GetValue<string>());
        Assert.True(result["typed"]!["submit"]!.GetValue<bool>());
        Assert.Equal("hello world", edit.LastValue);
        Assert.Equal(1, edit.SubmitCount);
        Assert.Equal(0, sendInputTypes);
    }

    [Fact]
    public void TypeIntoElement_SubmitWithoutBackgroundSubmitCapability_FallsBackWithoutDoubleTyping()
    {
        var edit = new BackgroundCapableUiaNode("Edit", "Search", 50, 50, 200, 28, canSetValue: true, canSubmit: false);
        var root = new BackgroundCapableUiaNode("Window", "App", 0, 0, 800, 600, children: [edit]);
        int sendInputTypes = 0;
        int enterPresses = 0;

        var server = CreateServer(
            root,
            windowHwnd: 0x2002,
            foregroundHwnd: 0x2002,
            onType: () => sendInputTypes++,
            onHotkey: keys => { if (keys.Contains("enter")) enterPresses++; });

        string elementId = TakeSnapshotAndGetFirstId(server);
        JsonObject result = CallTool(server, "type_into_element", new JsonObject
        {
            ["elementId"] = elementId,
            ["text"] = "fallback text",
            ["submit"] = true,
        });

        Assert.Equal("send_input_fallback", result["executionMode"]!.GetValue<string>());
        Assert.Null(edit.LastValue); // Must not partially SetValue before falling back
        Assert.Equal(1, sendInputTypes);
        Assert.Equal(1, enterPresses);
    }

    private static GuiServer CreateServer(
        IUiaNode root,
        long windowHwnd,
        long foregroundHwnd,
        Action? onClick = null,
        Action? onType = null,
        Action<IReadOnlyList<string>>? onHotkey = null,
        Action? onFocus = null)
    {
        var engine = new SnapshotEngine(
            new StubTreeReader(root),
            new StubOcrProvider(),
            new StubWindowResolver(new TargetWindowInfo(windowHwnd, "Target", 1.0, new Rectangle(0, 0, 800, 600))));

        return new GuiServer(
            engine,
            getForegroundWindow: () => foregroundHwnd,
            clickMouse: (_, _, _, _) => onClick?.Invoke(),
            typeTextWithMode: (_, _, _, _) => onType?.Invoke(),
            pressHotkey: keys => onHotkey?.Invoke(keys),
            focusWindow: hwnd => { onFocus?.Invoke(); return new { focused = hwnd }; },
            sleepMs: _ => { },
            elevationProbe: _ => new WindowTools.WindowElevationInfo("app", false),
            currentElevationProbe: () => true,
            ensureUserIdle: _ => { },
            pulseOverlay: () => { },
            markAgentInput: () => { });
    }

    private static string TakeSnapshotAndGetFirstId(GuiServer server)
    {
        JsonObject resp = server.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "get_screen_snapshot",
                ["arguments"] = new JsonObject { ["ocrMode"] = "off" },
            },
        })!;
        string text = resp["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("[2] ", text);
        return "2";
    }

    private static JsonObject CallTool(GuiServer server, string toolName, JsonObject arguments)
    {
        JsonObject resp = server.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = toolName,
                ["arguments"] = arguments,
            },
        })!;
        Assert.Null(resp["error"]);
        string text = resp["result"]!["content"]![0]!["text"]!.GetValue<string>();
        return JsonNode.Parse(text)!.AsObject();
    }

    private sealed class BackgroundCapableUiaNode : IUiaNode
    {
        private readonly IReadOnlyList<IUiaNode> _children;
        private readonly bool _canInvoke;
        private readonly bool _canSetValue;
        private readonly bool _canSubmit;

        public int InvokeCount { get; private set; }
        public string? LastValue { get; private set; }
        public int SubmitCount { get; private set; }

        public BackgroundCapableUiaNode(
            string role,
            string name,
            double x,
            double y,
            double w,
            double h,
            bool canInvoke = false,
            bool canSetValue = false,
            bool canSubmit = false,
            IReadOnlyList<IUiaNode>? children = null)
        {
            Role = role;
            Name = name;
            RectX = x;
            RectY = y;
            RectWidth = w;
            RectHeight = h;
            _canInvoke = canInvoke;
            _canSetValue = canSetValue;
            _canSubmit = canSubmit;
            _children = children ?? Array.Empty<IUiaNode>();
        }

        public string Name { get; }
        public string Role { get; }
        public string Value => LastValue ?? string.Empty;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable => true;
        public double RectX { get; }
        public double RectY { get; }
        public double RectWidth { get; }
        public double RectHeight { get; }
        public IEnumerable<IUiaNode> GetChildren() => _children;

        public bool TryBackgroundInvoke(out string patternUsed)
        {
            if (_canInvoke)
            {
                InvokeCount++;
                patternUsed = "InvokePattern";
                return true;
            }
            patternUsed = string.Empty;
            return false;
        }

        public bool TryBackgroundSetValue(string text)
        {
            if (!_canSetValue) return false;
            LastValue = text;
            return true;
        }

        public bool CanBackgroundSubmit => _canSubmit;

        public bool TryBackgroundSubmit()
        {
            if (!_canSubmit) return false;
            SubmitCount++;
            return true;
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
        public OcrRecognitionResult Recognize(Rectangle screenBounds) => new("skipped", Array.Empty<OcrTextItem>());
    }
}
