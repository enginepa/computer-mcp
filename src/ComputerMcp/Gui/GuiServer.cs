// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ComputerMcp.Gui;

public sealed class GuiServer
{
    private static readonly HashSet<string> SupportedProtocolVersions = new(StringComparer.Ordinal)
    {
        "2025-11-25",
        "2025-06-18",
        "2025-03-26",
        "2024-11-05",
    };

    private static readonly HashSet<string> ReadOnlyTools = new(StringComparer.Ordinal)
    {
        "get_screen_info",
        "take_screenshot",
        "get_screen_snapshot",
        "find_icon",
        "list_windows",
        "get_ui_elements",
        "wait_for_ui",
        "annotate_screen",
    };

    private static readonly HashSet<string> MutatingTools = new(StringComparer.Ordinal)
    {
        "mouse_move",
        "mouse_click",
        "mouse_drag",
        "mouse_scroll",
        "type_text",
        "key_press",
        "click_element",
        "type_into_element",
        "focus_window",
        "wait_ms",
        "run_steps",
    };

    private static readonly HashSet<string> RunStepsAllowedActions = new(StringComparer.Ordinal)
    {
        "focus_window",
        "click_element",
        "type_into_element",
        "mouse_click",
        "mouse_drag",
        "mouse_scroll",
        "type_text",
        "key_press",
        "wait_ms",
        "wait_for_ui",
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private readonly SnapshotEngine _snapshotEngine;
    private readonly AuditLogger _auditLogger;
    private readonly Func<long> _getForegroundWindow;
    private readonly Action<int, int, string, int, int> _clickMouseWithHold;
    private readonly Action<string, int> _typeText;
    private readonly Action<string, string, int, int> _typeTextWithMode;
    private readonly Action<IReadOnlyList<string>> _pressHotkey;
    private readonly Func<long, object> _focusWindow;
    private readonly Action<int> _sleepMs;
    private readonly Func<long, WindowTools.WindowElevationInfo> _elevationProbe;
    private readonly Func<bool?> _currentElevationProbe;
    private readonly Func<int, int, int, IconMatcher.GrayImage> _capturePatch;
    private readonly Action<bool> _ensureUserIdle;
    private readonly Action _pulseOverlay;
    private readonly Action _markAgentInput;
    private readonly bool _isMockedInput;

    public GuiServer()
        : this(new SnapshotEngine())
    {
    }

    internal GuiServer(
        SnapshotEngine snapshotEngine,
        Func<long>? getForegroundWindow = null,
        Action<int, int, string, int>? clickMouse = null,
        Action<string, int>? typeText = null,
        Action<IReadOnlyList<string>>? pressHotkey = null,
        Func<long, object>? focusWindow = null,
        Action<int>? sleepMs = null,
        Func<long, WindowTools.WindowElevationInfo>? elevationProbe = null,
        Func<bool?>? currentElevationProbe = null,
        Func<int, int, int, IconMatcher.GrayImage>? capturePatch = null,
        Action<string, string, int, int>? typeTextWithMode = null,
        AuditLogger? auditLogger = null,
        Action<bool>? ensureUserIdle = null,
        Action? pulseOverlay = null,
        Action? markAgentInput = null)
    {
        bool isMockedInput = clickMouse is not null || typeText is not null || typeTextWithMode is not null || pressHotkey is not null;
        _isMockedInput = isMockedInput;
        _snapshotEngine = snapshotEngine ?? throw new ArgumentNullException(nameof(snapshotEngine));
        _auditLogger = auditLogger ?? new AuditLogger();
        _getForegroundWindow = getForegroundWindow ?? WindowTools.GetForegroundWindowHandle;
        _clickMouseWithHold = clickMouse is not null
            ? (x, y, button, clicks, _) => clickMouse(x, y, button, clicks)
            : (x, y, button, clicks, holdMs) => NativeInput.ClickMouse(x, y, button, clicks, holdMs);
        _typeText = typeText ?? ((text, delayMs) => NativeInput.TypeUnicodeText(text, delayMs));
        _typeTextWithMode = typeTextWithMode ?? ((text, mode, delayMs, settleMs) =>
        {
            if (typeText is not null && string.Equals(NativeInput.NormalizeTypeMode(mode), "unicode", StringComparison.Ordinal))
            {
                typeText(text, delayMs);
            }
            else
            {
                NativeInput.TypeText(text, mode, delayMs, settleMs);
            }
        });
        _pressHotkey = pressHotkey ?? (keys => NativeInput.PressHotkey(keys));
        _focusWindow = focusWindow ?? (hwnd => WindowTools.FocusWindow(hwnd: hwnd));
        _sleepMs = sleepMs ?? Thread.Sleep;
        _elevationProbe = elevationProbe ?? WindowTools.GetWindowElevationInfo;
        _currentElevationProbe = currentElevationProbe ?? WindowTools.IsCurrentProcessElevated;
        _capturePatch = capturePatch ?? IconMatcher.CapturePatchGrayscale;
        _ensureUserIdle = ensureUserIdle ?? (isMockedInput ? static _ => { } : force => UserInputWatchdog.EnsureUserIdle(force));
        _pulseOverlay = pulseOverlay ?? (isMockedInput ? static () => { } : () => EdgeGlowOverlay.Pulse());
        _markAgentInput = markAgentInput ?? (isMockedInput ? static () => { } : UserInputWatchdog.MarkAgentInput);
    }

    public static bool IsReadOnlyTool(string name) => ReadOnlyTools.Contains(name);

    public static bool IsMutatingTool(string name) => MutatingTools.Contains(name);

    public JsonObject? HandleMessage(JsonObject msg)
    {
        JsonNode? idNode = msg["id"];
        bool hasId = idNode is not null;
        string method = msg["method"]?.GetValue<string>() ?? string.Empty;
        JsonObject? paramsObj = msg["params"] as JsonObject;

        switch (method)
        {
            case "initialize":
            {
                string reqVer = paramsObj?["protocolVersion"]?.GetValue<string>() ?? string.Empty;
                string ver = SupportedProtocolVersions.Contains(reqVer) ? reqVer : "2025-03-26";
                return hasId ? Ok(idNode!, new
                {
                    protocolVersion = ver,
                    capabilities = new { tools = new { } },
                    serverInfo = new { name = "desktop-use", version = "1.2.1" },
                }) : null;
            }

            case "notifications/initialized":
            case "notifications/cancelled":
                return null;

            case "ping":
                return hasId ? Ok(idNode!, new { }) : null;

            case "tools/list":
                return hasId ? Ok(idNode!, new { tools = GetToolDefinitions() }) : null;

            case "resources/list":
                return hasId ? Ok(idNode!, new { resources = Array.Empty<object>() }) : null;

            case "prompts/list":
                return hasId ? Ok(idNode!, new { prompts = Array.Empty<object>() }) : null;

            case "tools/call":
                if (!hasId) return null;
                return HandleToolCallScheduled(idNode!, paramsObj);

            default:
                return hasId ? Error(idNode!, -32601, $"Method not found: {method}") : null;
        }
    }

    /// <summary>
    /// Asynchronous dispatch entry point. Read-only tools never acquire the InputGuard gate,
    /// while mutating tools are serialized through it.
    /// </summary>
    public Task<JsonObject?> HandleMessageAsync(JsonObject msg) =>
        Task.Run(() => HandleMessage(msg));

    private JsonObject HandleToolCallScheduled(JsonNode idNode, JsonObject? paramsObj)
    {
        string name = paramsObj?["name"]?.GetValue<string>() ?? string.Empty;
        if (MutatingTools.Contains(name))
        {
            return InputGuard.RunSerialized(() => HandleToolCall(idNode, paramsObj));
        }

        return HandleToolCall(idNode, paramsObj);
    }

    private static readonly Lazy<Dictionary<string, HashSet<string>>> ToolAllowedParams = new(() =>
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        JsonArray? tools = JsonSerializer.SerializeToNode(GetToolDefinitions(), JsonOpts)?.AsArray();
        if (tools is null) return map;

        foreach (JsonNode? tool in tools)
        {
            string? toolName = tool?["name"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(toolName)) continue;

            var allowed = new HashSet<string>(StringComparer.Ordinal);
            if (tool?["inputSchema"]?["properties"] is JsonObject props)
            {
                foreach (var kv in props)
                {
                    allowed.Add(kv.Key);
                }
            }

            map[toolName] = allowed;
        }

        return map;
    });

    private JsonObject HandleToolCall(JsonNode idNode, JsonObject? paramsObj)
    {
        string name = paramsObj?["name"]?.GetValue<string>() ?? string.Empty;
        JsonObject args = paramsObj?["arguments"] as JsonObject ?? new JsonObject();
        var sw = Stopwatch.StartNew();
        string? captureMode = null;

        try
        {
            ValidateToolArguments(name, args);

            object resultPayload = name switch
            {
                "get_screen_info" => TextResult(ScreenCapture.GetScreenInfo()),
                "get_screen_snapshot" => HandleScreenSnapshot(args),
                "take_screenshot" => HandleScreenshot(args, out captureMode),
                "find_icon" => HandleFindIcon(args),
                "mouse_move" => HandleMouseMove(args),
                "mouse_click" => HandleMouseClick(args),
                "mouse_drag" => HandleMouseDrag(args),
                "mouse_scroll" => HandleMouseScroll(args),
                "type_text" => HandleTypeText(args),
                "key_press" => HandleKeyPress(args),
                "click_element" => HandleClickElement(args),
                "type_into_element" => HandleTypeIntoElement(args),
                "list_windows" => TextResult(new
                {
                    windows = WindowTools.ListWindows(GetBool(args, "includeEmptyTitle", false))
                }),
                "focus_window" => TextResult(WindowTools.FocusWindow(
                    GetLongNullable(args, "hwnd"),
                    GetString(args, "titleContains"))),
                "get_ui_elements" => TextResult(WindowTools.GetUiElements(
                    GetLongNullable(args, "hwnd"),
                    GetString(args, "titleContains"),
                    GetInt(args, "maxDepth", 4),
                    GetInt(args, "maxNodes", 120))),
                "wait_ms" => HandleWait(args),
                "wait_for_ui" => HandleWaitForUi(args),
                "run_steps" => HandleRunSteps(args),
                "annotate_screen" => HandleAnnotateScreen(args),
                _ => throw new ArgumentException($"未知工具: {name}"),
            };

            sw.Stop();
            WriteAudit(name, sw.ElapsedMilliseconds, ok: true, errorCode: null, captureMode: captureMode);
            return Ok(idNode, resultPayload);
        }
        catch (SnapshotException ex)
        {
            sw.Stop();
            WriteAudit(name, sw.ElapsedMilliseconds, ok: false, errorCode: ex.Code, captureMode: captureMode);
            return Ok(idNode, ErrorResult(ex));
        }
        catch (Exception ex)
        {
            sw.Stop();
            WriteAudit(name, sw.ElapsedMilliseconds, ok: false, errorCode: ex.GetType().Name, captureMode: captureMode);
            return Ok(idNode, new
            {
                isError = true,
                content = new object[]
                {
                    new { type = "text", text = $"工具执行失败 ({name}): {ex.Message}" }
                }
            });
        }
    }

    private void WriteAudit(string tool, long elapsedMs, bool ok, string? errorCode, string? captureMode)
    {
        SnapshotSession? snap = tool == "get_screen_snapshot" ? _snapshotEngine.LastSession : null;
        string? tier = tool switch
        {
            "get_screen_snapshot" => snap?.Tier,
            "get_ui_elements" => "L1_UIA",
            "find_icon" => "L2_5_ICON",
            "take_screenshot" => "L3_VISION",
            _ => null,
        };

        _auditLogger.Write(new AuditEntry(
            Ts: DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Tool: tool,
            Tier: tier,
            OcrStatus: snap?.OcrStatus,
            OcrTrigger: snap?.OcrTrigger,
            CaptureMode: captureMode,
            Uia: snap?.UiaCount,
            Ocr: snap?.OcrCount,
            ElapsedMs: elapsedMs,
            Ok: ok,
            ErrorCode: errorCode));
    }

    private static void ValidateToolArguments(string name, JsonObject args)
    {
        if (!ToolAllowedParams.Value.TryGetValue(name, out HashSet<string>? allowed))
        {
            return;
        }

        List<string>? unknown = null;
        foreach (var kv in args)
        {
            if (!allowed.Contains(kv.Key))
            {
                unknown ??= new List<string>();
                unknown.Add(kv.Key);
            }
        }

        if (unknown is not null)
        {
            string allowedText = allowed.Count == 0
                ? "无"
                : string.Join(", ", allowed.OrderBy(k => k, StringComparer.Ordinal));
            throw new ArgumentException($"未知参数: {string.Join(", ", unknown)}（工具 {name} 允许的参数: {allowedText}）");
        }
    }

    private static ScreenCapture.CaptureRegion? ParseRegion(JsonObject args)
    {
        if (args["region"] is JsonObject regionObj)
        {
            foreach (var kv in regionObj)
            {
                if (kv.Key is not ("x" or "y" or "width" or "height"))
                {
                    throw new ArgumentException($"未知 region 参数: {kv.Key}（允许: x, y, width, height）");
                }
            }

            int rx = RequireInt(regionObj, "x");
            int ry = RequireInt(regionObj, "y");
            int rw = RequireInt(regionObj, "width");
            int rh = RequireInt(regionObj, "height");
            if (rw <= 0 || rh <= 0)
            {
                throw new ArgumentException("region.width 与 region.height 必须大于 0");
            }

            return new ScreenCapture.CaptureRegion(rx, ry, rw, rh);
        }

        if (args["region"] is not null)
        {
            throw new ArgumentException("region 必须是包含 x/y/width/height 的对象");
        }

        return null;
    }

    private object HandleScreenSnapshot(JsonObject args)
    {
        ScreenCapture.CaptureRegion? region = ParseRegion(args);
        var options = new SnapshotOptions
        {
            WindowHandle = GetWindowHandleNullable(args, "windowHandle"),
            WindowTitle = GetString(args, "windowTitle"),
            MaxElements = GetInt(args, "maxElements", 300),
            MaxOcrElements = GetInt(args, "maxOcrElements", 120),
            MaxDepth = GetInt(args, "maxDepth", 15),
            TimeoutMs = GetInt(args, "timeoutMs", 2500),
            OcrMode = GetString(args, "ocrMode") ?? "auto",
            MinUiaNodes = GetInt(args, "minUiaNodes", 8),
            DiffFromLast = GetBool(args, "diffFromLast", false),
            RootWebAreaOnly = GetBool(args, "rootWebAreaOnly", false),
            SkipIfUnchanged = GetBool(args, "skipIfUnchanged", false),
            ForceRefresh = GetBool(args, "forceRefresh", false),
            OcrRegion = region is null ? null : new Rectangle(region.X, region.Y, region.Width, region.Height),
        };

        string text = _snapshotEngine.GetSnapshot(options);
        return RawTextResult(text);
    }

    private object HandleScreenshot(JsonObject args, out string captureMode)
    {
        ScreenCapture.CaptureRegion? region = ParseRegion(args);
        long? windowHandle = GetWindowHandleNullable(args, "windowHandle");
        string? aroundElementId = GetString(args, "aroundElementId");
        string? snapshotId = GetString(args, "snapshotId");
        int padding = Math.Clamp(GetInt(args, "padding", 80), 0, 600);

        int? x = GetIntNullable(args, "x");
        int? y = GetIntNullable(args, "y");
        int? width = GetIntNullable(args, "width");
        int? height = GetIntNullable(args, "height");

        if (!string.IsNullOrWhiteSpace(aroundElementId))
        {
            SnapshotElement el = _snapshotEngine.ResolveElement(aroundElementId, snapshotId);
            Rectangle rawRect = new(
                el.X - padding,
                el.Y - padding,
                Math.Max(1, el.Width + padding * 2),
                Math.Max(1, el.Height + padding * 2));
            Rectangle clamped = ScreenCapture.ClampToBounds(rawRect, System.Windows.Forms.SystemInformation.VirtualScreen);
            region = new ScreenCapture.CaptureRegion(clamped.X, clamped.Y, clamped.Width, clamped.Height);
            captureMode = "around_element";
        }
        else if (region is not null || (x.HasValue && y.HasValue && width.HasValue && height.HasValue))
        {
            captureMode = "region";
        }
        else if (windowHandle.HasValue && windowHandle.Value != 0)
        {
            captureMode = "window";
        }
        else
        {
            captureMode = "fullscreen_overview";
        }

        int? explicitMaxWidth = GetIntNullable(args, "maxWidth");
        int effectiveMaxWidth = explicitMaxWidth ?? captureMode switch
        {
            "around_element" or "region" => 0,
            "window" => 1280,
            _ => 960,
        };

        var cap = ScreenCapture.Capture(
            displayIndex: GetIntNullable(args, "displayIndex"),
            allMonitors: GetBool(args, "allMonitors", false),
            x: x,
            y: y,
            width: width,
            height: height,
            maxWidth: effectiveMaxWidth,
            format: GetString(args, "format") ?? "jpeg",
            quality: GetInt(args, "quality", 75),
            includeCursor: GetBool(args, "includeCursor", true),
            savePath: GetString(args, "savePath"),
            region: region,
            windowHandle: windowHandle);

        int imageBytes = string.IsNullOrEmpty(cap.Base64Data)
            ? 0
            : (cap.Base64Data.Length * 3 / 4)
              - (cap.Base64Data.EndsWith("==", StringComparison.Ordinal) ? 2
                 : cap.Base64Data.EndsWith("=", StringComparison.Ordinal) ? 1 : 0);

        var meta = new
        {
            captureMode,
            imageAttached = !string.IsNullOrEmpty(cap.Base64Data),
            imageBytes,
            mimeType = cap.MimeType,
            originX = cap.OriginX,
            originY = cap.OriginY,
            physicalWidth = cap.PhysicalWidth,
            physicalHeight = cap.PhysicalHeight,
            imageWidth = cap.ImageWidth,
            imageHeight = cap.ImageHeight,
            scaleX = Math.Round(cap.ScaleX, 4),
            scaleY = Math.Round(cap.ScaleY, 4),
            cursorX = cap.CursorX,
            cursorY = cap.CursorY,
            savedPath = cap.SavedPath,
            note = "L3 视觉兜底优先使用 region / aroundElementId 局部 1:1 裁剪；全屏模式默认缩至 960px 仅作粗定位，所有鼠标坐标均使用物理像素。",
        };

        return new
        {
            content = new object[]
            {
                new { type = "image", data = cap.Base64Data, mimeType = cap.MimeType },
                new { type = "text", text = JsonSerializer.Serialize(meta, JsonOpts) },
            }
        };
    }

    private static object HandleFindIcon(JsonObject args)
    {
        ScreenCapture.CaptureRegion? region = ParseRegion(args);

        string? iconName = GetString(args, "iconName");
        string? templatePath = GetString(args, "templatePath");
        int? displayIndex = GetIntNullable(args, "displayIndex");
        long? windowHandle = GetWindowHandleNullable(args, "windowHandle");
        double threshold = GetDouble(args, "threshold", 0.68);
        int maxResults = GetInt(args, "maxResults", 5);
        IReadOnlyList<double>? scales = GetDoubleList(args, "scales");
        bool? allowInverted = GetBoolNullable(args, "allowInverted");

        var res = IconMatcher.FindIcon(
            iconName: iconName,
            templatePath: templatePath,
            displayIndex: displayIndex,
            region: region,
            windowHandle: windowHandle,
            threshold: threshold,
            maxResults: maxResults,
            scales: scales,
            allowInverted: allowInverted);

        return TextResult(new
        {
            source = res.Source,
            searchedBounds = new
            {
                x = res.OriginX,
                y = res.OriginY,
                width = res.SearchWidth,
                height = res.SearchHeight,
            },
            elapsedMs = res.ElapsedMs,
            matchCount = res.Matches.Count,
            matches = res.Matches.Select(m => new
            {
                x = m.X,
                y = m.Y,
                width = m.Width,
                height = m.Height,
                centerX = m.CenterX,
                centerY = m.CenterY,
                score = m.Score,
                scale = m.Scale,
            }).ToList(),
        });
    }

    private object HandleClickElement(JsonObject args)
    {
        string elementId = RequireElementId(args);
        string? snapshotId = GetString(args, "snapshotId");
        string button = NormalizeButton(GetString(args, "button") ?? "left");
        bool doubleClick = GetBool(args, "doubleClick", false);
        bool autoRefocus = GetBool(args, "autoRefocus", false);
        bool preferBackground = GetBool(args, "preferBackground", false);
        bool force = GetBool(args, "force", false);
        bool verifyVisualChange = GetBool(args, "verifyVisualChange", false);
        int verifyDelayMs = Math.Clamp(GetInt(args, "verifyDelayMs", 180), 30, 2000);
        int verifyRadius = Math.Clamp(GetInt(args, "verifyRadius", 64), 16, 256);

        SnapshotElement element = _snapshotEngine.ResolveElement(elementId, snapshotId);
        SnapshotSession session = RequireSession();

        if (preferBackground && !doubleClick && button == "left" && !element.IsOcr &&
            session.UiaNodes.TryGetValue(element.Id, out IUiaNode? uiaNode) &&
            uiaNode.TryBackgroundInvoke(out string patternUsed))
        {
            return TextResult(new
            {
                clicked = new
                {
                    elementId = element.Id,
                    snapshotId = session.SnapshotId,
                    x = element.CenterX,
                    y = element.CenterY,
                    button,
                    doubleClick,
                },
                executionMode = "uia_background",
                uiaPattern = patternUsed,
                role = element.Role,
                name = element.Name,
            });
        }

        return InputGuard.RunSerialized(() =>
        {
            _ensureUserIdle(force);
            EnsureInputAllowed(session);
            EnsureTargetFocused(session, autoRefocus);
            _pulseOverlay();

            IconMatcher.GrayImage? beforePatch = verifyVisualChange
                ? _capturePatch(element.CenterX, element.CenterY, verifyRadius)
                : null;

            try
            {
                int holdMs = Math.Clamp(GetInt(args, "holdMs", 35), 0, 500);
                _clickMouseWithHold(element.CenterX, element.CenterY, button, doubleClick ? 2 : 1, holdMs);
                _markAgentInput();
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }

            object? visualCheck = null;
            if (verifyVisualChange && beforePatch is not null)
            {
                _sleepMs(verifyDelayMs);
                IconMatcher.GrayImage afterPatch = _capturePatch(element.CenterX, element.CenterY, verifyRadius);
                IconMatcher.VisualDiffResult diff = IconMatcher.ComputeVisualDiff(beforePatch, afterPatch);
                visualCheck = new
                {
                    changed = diff.Changed,
                    changedRatio = diff.ChangedRatio,
                    meanAbsDiff = diff.MeanAbsDiff,
                    radius = verifyRadius,
                    delayMs = verifyDelayMs,
                };
            }

            return TextResult(new
            {
                clicked = new
                {
                    elementId = element.Id,
                    snapshotId = session.SnapshotId,
                    x = element.CenterX,
                    y = element.CenterY,
                    button,
                    doubleClick,
                },
                executionMode = preferBackground ? "send_input_fallback" : "send_input",
                role = element.Role,
                name = element.Name,
                visualCheck,
            });
        });
    }

    private object HandleTypeIntoElement(JsonObject args)
    {
        string elementId = RequireElementId(args);
        string? snapshotId = GetString(args, "snapshotId");
        JsonNode? textNode = args["text"] ?? throw new ArgumentException("缺少 text 参数");
        string text = textNode.GetValue<string>();
        bool clearFirst = GetBool(args, "clearFirst", false);
        bool submit = GetBool(args, "submit", false);
        bool autoRefocus = GetBool(args, "autoRefocus", false);
        bool preferBackground = GetBool(args, "preferBackground", false);
        bool force = GetBool(args, "force", false);
        string mode = NativeInput.NormalizeTypeMode(GetString(args, "mode") ?? "unicode");
        int settleMs = GetInt(args, "settleMs", 60);

        SnapshotElement element = _snapshotEngine.ResolveElement(elementId, snapshotId);
        SnapshotSession session = RequireSession();

        if (preferBackground && !submit && !element.IsOcr &&
            session.UiaNodes.TryGetValue(element.Id, out IUiaNode? uiaNode) &&
            uiaNode.TryBackgroundSetValue(text))
        {
            return TextResult(new
            {
                typed = new
                {
                    elementId = element.Id,
                    snapshotId = session.SnapshotId,
                    textLength = text.Length,
                    mode = "uia_value_pattern",
                    clearFirst = true,
                    submit = false,
                },
                executionMode = "uia_background",
                role = element.Role,
                name = element.Name,
                x = element.CenterX,
                y = element.CenterY,
            });
        }

        return InputGuard.RunSerialized(() =>
        {
            _ensureUserIdle(force);
            EnsureInputAllowed(session);
            EnsureTargetFocused(session, autoRefocus);
            _pulseOverlay();

            try
            {
                _clickMouseWithHold(element.CenterX, element.CenterY, "left", 1, 35);
                Thread.Sleep(50);

                if (clearFirst)
                {
                    _pressHotkey(new[] { "ctrl", "a" });
                    _pressHotkey(new[] { "backspace" });
                }

                if (text.Length > 0)
                {
                    _typeTextWithMode(text, mode, 4, settleMs);
                }

                if (submit)
                {
                    _pressHotkey(new[] { "enter" });
                }
                _markAgentInput();
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }

            return TextResult(new
            {
                typed = new
                {
                    elementId = element.Id,
                    snapshotId = session.SnapshotId,
                    textLength = text.Length,
                    mode,
                    clearFirst,
                    submit,
                },
                executionMode = preferBackground ? "send_input_fallback" : "send_input",
                role = element.Role,
                name = element.Name,
                x = element.CenterX,
                y = element.CenterY,
            });
        });
    }

    private SnapshotSession RequireSession() =>
        _snapshotEngine.LastSession ?? throw new SnapshotException(
            SnapshotErrorCodes.StaleSnapshot,
            $"{SnapshotErrorCodes.StaleSnapshot}: 尚未生成快照，请重新调用 get_screen_snapshot。");

    private void EnsureInputAllowed(SnapshotSession session)
    {
        WindowTools.WindowElevationInfo info;
        try
        {
            info = _elevationProbe(session.Hwnd);
        }
        catch
        {
            return;
        }

        if (info is null || info.IsElevated != true) return;

        bool? currentElevated = null;
        try
        {
            currentElevated = _currentElevationProbe();
        }
        catch
        {
            currentElevated = null;
        }

        if (currentElevated == false)
        {
            string processName = string.IsNullOrWhiteSpace(info.ProcessName) ? "unknown" : info.ProcessName;
            throw new SnapshotException(
                SnapshotErrorCodes.ElevatedWindow,
                $"{SnapshotErrorCodes.ElevatedWindow}: 无法向高权限窗口 hwnd=0x{session.Hwnd:X8} process={processName} 发送输入，请以对等权限运行。",
                session.Hwnd,
                processName);
        }
    }

    private void EnsureTargetFocused(SnapshotSession session, bool autoRefocus)
    {
        long foreground = _getForegroundWindow();
        if (foreground == session.Hwnd) return;

        if (foreground == 0)
        {
            throw new SnapshotException(
                SnapshotErrorCodes.DesktopUnavailable,
                $"{SnapshotErrorCodes.DesktopUnavailable}: 当前没有前台窗口（可能处于锁屏或 UAC 安全桌面）。",
                session.Hwnd);
        }

        if (!autoRefocus)
        {
            throw FocusChanged(session.Hwnd, foreground, null);
        }

        string? focusError = null;
        try
        {
            _focusWindow(session.Hwnd);
        }
        catch (Exception ex)
        {
            focusError = ex.Message;
        }

        _sleepMs(30);
        foreground = _getForegroundWindow();
        if (foreground == session.Hwnd) return;

        throw FocusChanged(session.Hwnd, foreground, focusError);
    }

    private static SnapshotException FocusChanged(long snapshotHwnd, long foregroundHwnd, string? focusError)
    {
        string detail = string.IsNullOrWhiteSpace(focusError) ? string.Empty : $" focusError={focusError}";
        return new SnapshotException(
            SnapshotErrorCodes.FocusChanged,
            $"{SnapshotErrorCodes.FocusChanged}: 前台窗口已变化（快照 hwnd=0x{snapshotHwnd:X8}, 当前 foreground=0x{foregroundHwnd:X8}）{detail}，请重新调用 get_screen_snapshot 或启用 autoRefocus。",
            snapshotHwnd);
    }

    private static object ErrorResult(SnapshotException ex)
    {
        var payload = new
        {
            error = true,
            code = ex.Code,
            message = ex.Message,
            hwnd = ex.Hwnd,
            processName = ex.ProcessName,
        };

        return new
        {
            isError = true,
            code = ex.Code,
            hwnd = ex.Hwnd,
            processName = ex.ProcessName,
            content = new object[]
            {
                new { type = "text", text = ex.Message }
            },
            structuredContent = payload,
        };
    }

    private void EnsureRequiredForeground(JsonObject args)
    {
        long? requiredHwnd = GetWindowHandleNullable(args, "requireForegroundHwnd");
        if (requiredHwnd is null || requiredHwnd.Value == 0) return;

        long foreground = _getForegroundWindow();
        if (foreground == requiredHwnd.Value) return;

        if (foreground == 0)
        {
            throw new SnapshotException(
                SnapshotErrorCodes.DesktopUnavailable,
                $"{SnapshotErrorCodes.DesktopUnavailable}: 当前没有前台窗口（可能处于锁屏或 UAC 安全桌面）。",
                requiredHwnd.Value);
        }

        throw new SnapshotException(
            SnapshotErrorCodes.FocusChanged,
            $"{SnapshotErrorCodes.FocusChanged}: 前台窗口不匹配（要求 hwnd=0x{requiredHwnd.Value:X8}, 当前 foreground=0x{foreground:X8}），已拦截输入。",
            requiredHwnd.Value);
    }

    private object HandleMouseMove(JsonObject args)
    {
        EnsureRequiredForeground(args);
        int x = RequireInt(args, "x");
        int y = RequireInt(args, "y");
        NativeInput.MoveMouse(x, y);
        return TextResult(new { movedTo = new { x, y } });
    }

    private object HandleMouseClick(JsonObject args)
    {
        bool force = GetBool(args, "force", false);
        _ensureUserIdle(force);
        EnsureRequiredForeground(args);
        _pulseOverlay();
        int x = RequireInt(args, "x");
        int y = RequireInt(args, "y");
        string button = GetString(args, "button") ?? "left";
        int clicks = GetInt(args, "clicks", 1);
        int holdMs = Math.Clamp(GetInt(args, "holdMs", 35), 0, 500);
        bool verifyVisualChange = GetBool(args, "verifyVisualChange", false);
        int verifyDelayMs = Math.Clamp(GetInt(args, "verifyDelayMs", 180), 30, 2000);
        int verifyRadius = Math.Clamp(GetInt(args, "verifyRadius", 64), 16, 256);

        IconMatcher.GrayImage? beforePatch = verifyVisualChange
            ? _capturePatch(x, y, verifyRadius)
            : null;

        _clickMouseWithHold(x, y, button, clicks, holdMs);
        _markAgentInput();

        object? visualCheck = null;
        if (verifyVisualChange && beforePatch is not null)
        {
            _sleepMs(verifyDelayMs);
            IconMatcher.GrayImage afterPatch = _capturePatch(x, y, verifyRadius);
            IconMatcher.VisualDiffResult diff = IconMatcher.ComputeVisualDiff(beforePatch, afterPatch);
            visualCheck = new
            {
                changed = diff.Changed,
                changedRatio = diff.ChangedRatio,
                meanAbsDiff = diff.MeanAbsDiff,
                radius = verifyRadius,
                delayMs = verifyDelayMs,
            };
        }

        return TextResult(new { clicked = new { x, y, button, clicks }, visualCheck });
    }

    private object HandleMouseDrag(JsonObject args)
    {
        _ensureUserIdle(GetBool(args, "force", false));
        EnsureRequiredForeground(args);
        _pulseOverlay();
        int startX = RequireInt(args, "startX");
        int startY = RequireInt(args, "startY");
        int endX = RequireInt(args, "endX");
        int endY = RequireInt(args, "endY");
        string button = GetString(args, "button") ?? "left";
        int steps = GetInt(args, "steps", 12);
        NativeInput.DragMouse(startX, startY, endX, endY, button, steps);
        _markAgentInput();
        return TextResult(new { dragged = new { startX, startY, endX, endY, button } });
    }

    private object HandleMouseScroll(JsonObject args)
    {
        _ensureUserIdle(GetBool(args, "force", false));
        EnsureRequiredForeground(args);
        _pulseOverlay();
        int? x = GetIntNullable(args, "x");
        int? y = GetIntNullable(args, "y");
        int deltaY = GetInt(args, "deltaY", 0);
        int deltaX = GetInt(args, "deltaX", 0);
        NativeInput.ScrollMouse(x, y, deltaY, deltaX);
        _markAgentInput();
        return TextResult(new { scrolled = new { x, y, deltaY, deltaX } });
    }

    private object HandleTypeText(JsonObject args)
    {
        _ensureUserIdle(GetBool(args, "force", false));
        EnsureRequiredForeground(args);
        _pulseOverlay();
        string text = args["text"]?.GetValue<string>() ?? throw new ArgumentException("缺少 text 参数");
        int delayMs = GetInt(args, "delayMs", 4);
        string mode = NativeInput.NormalizeTypeMode(GetString(args, "mode") ?? "unicode");
        int settleMs = GetInt(args, "settleMs", 60);
        _typeTextWithMode(text, mode, delayMs, settleMs);
        _markAgentInput();
        return TextResult(new { typedLength = text.Length, mode });
    }

    private object HandleKeyPress(JsonObject args)
    {
        _ensureUserIdle(GetBool(args, "force", false));
        EnsureRequiredForeground(args);
        _pulseOverlay();
        var keys = new List<string>();
        if (args["keys"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                string? s = item?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(s)) keys.Add(s);
            }
        }
        string? single = GetString(args, "key");
        if (keys.Count == 0 && !string.IsNullOrWhiteSpace(single))
        {
            keys.AddRange(single.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        bool useScancode = GetBool(args, "useScancode", false);
        NativeInput.PressHotkey(keys, useScancode);
        _markAgentInput();
        return TextResult(new { pressed = keys, useScancode });
    }

    private object HandleWait(JsonObject args)
    {
        int ms = Math.Clamp(GetInt(args, "milliseconds", 500), 10, 30000);
        _sleepMs(ms);
        return TextResult(new { waitedMs = ms });
    }

    private object HandleAnnotateScreen(JsonObject args)
    {
        bool clear = GetBool(args, "clear", false);
        if (clear)
        {
            CoachOverlay.Clear();
            return TextResult(new { cleared = true });
        }

        int durationMs = Math.Clamp(GetInt(args, "durationMs", 2500), 150, 15000);
        var items = new List<ScreenAnnotation>();

        if (args["annotations"] is JsonArray arr)
        {
            foreach (JsonNode? node in arr)
            {
                if (node is not JsonObject obj) continue;
                string shape = GetString(obj, "shape") ?? "box";
                int x = RequireInt(obj, "x");
                int y = RequireInt(obj, "y");
                int w = GetInt(obj, "width", 40);
                int h = GetInt(obj, "height", 40);
                string? label = GetString(obj, "label");
                string? color = GetString(obj, "color");
                items.Add(new ScreenAnnotation(shape, x, y, w, h, label, color));
            }
        }
        else if (GetString(args, "elementId") is string elId && !string.IsNullOrWhiteSpace(elId))
        {
            SnapshotElement el = _snapshotEngine.ResolveElement(elId, GetString(args, "snapshotId"));
            items.Add(new ScreenAnnotation(
                GetString(args, "shape") ?? "box",
                el.X, el.Y, Math.Max(16, el.Width), Math.Max(16, el.Height),
                GetString(args, "label") ?? el.Name,
                GetString(args, "color")));
        }

        if (items.Count == 0)
        {
            throw new ArgumentException("annotate_screen 需要提供 annotations 数组、elementId 或 clear=true");
        }

        bool shown = _isMockedInput || CoachOverlay.ShowAnnotations(items, durationMs);
        return TextResult(new { shown, count = items.Count, durationMs });
    }

    private object HandleWaitForUi(JsonObject args)
    {
        string? windowTitleContains = GetString(args, "windowTitleContains");
        string? foregroundTitleContains = GetString(args, "foregroundTitleContains");
        string? elementNameContains = GetString(args, "elementNameContains");
        string? elementRole = GetString(args, "elementRole");
        long? windowHandle = GetWindowHandleNullable(args, "windowHandle");
        string? windowTitle = GetString(args, "windowTitle");
        int visualStableMs = Math.Clamp(GetInt(args, "visualStableMs", 0), 0, 10000);
        bool regionChanged = GetBool(args, "regionChanged", false);
        ScreenCapture.CaptureRegion? region = ParseRegion(args);
        string state = (GetString(args, "state") ?? "appeared").Trim().ToLowerInvariant();
        if (state is not ("appeared" or "disappeared"))
        {
            throw new ArgumentException($"wait_for_ui state 仅支持 appeared 或 disappeared，收到: '{state}'");
        }

        bool hasVisualCondition = visualStableMs > 0 || regionChanged;
        bool hasCondition = !string.IsNullOrWhiteSpace(windowTitleContains)
            || !string.IsNullOrWhiteSpace(foregroundTitleContains)
            || !string.IsNullOrWhiteSpace(elementNameContains)
            || hasVisualCondition;
        if (!hasCondition)
        {
            throw new ArgumentException("wait_for_ui 至少需要提供 windowTitleContains、foregroundTitleContains、elementNameContains、visualStableMs 或 regionChanged 之一");
        }

        int timeoutMs = Math.Clamp(GetInt(args, "timeoutMs", 8000), 200, 30000);
        int pollIntervalMs = Math.Clamp(GetInt(args, "pollIntervalMs", hasVisualCondition ? 50 : 200), 50, 2000);

        Rectangle visualRect = region is not null
            ? new Rectangle(region.X, region.Y, region.Width, region.Height)
            : System.Windows.Forms.SystemInformation.VirtualScreen;

        ulong? baselineHash = null;
        ulong? lastHash = null;
        long stableSinceMs = -1;
        if (hasVisualCondition && ScreenCapture.TryComputeRegionDHash(visualRect) is ulong initHash)
        {
            baselineHash = initHash;
            lastHash = initHash;
        }

        using var emergencyStop = _isMockedInput ? null : new EmergencyStopScope();
        var sw = Stopwatch.StartNew();
        while (true)
        {
            emergencyStop?.ThrowIfAborted();

            bool allMatched = true;
            WindowTools.WindowItem? matchedWindow = null;
            SnapshotElement? matchedElement = null;

            if (!string.IsNullOrWhiteSpace(windowTitleContains) || !string.IsNullOrWhiteSpace(foregroundTitleContains))
            {
                List<WindowTools.WindowItem> windows = WindowTools.ListWindows(includeEmptyTitle: false);

                if (!string.IsNullOrWhiteSpace(windowTitleContains))
                {
                    WindowTools.WindowItem? found = windows.FirstOrDefault(w =>
                        w.Title.Contains(windowTitleContains, StringComparison.OrdinalIgnoreCase) ||
                        w.ProcessName.Contains(windowTitleContains, StringComparison.OrdinalIgnoreCase));
                    bool ok = state == "appeared" ? found is not null : found is null;
                    if (!ok) allMatched = false;
                    else matchedWindow = found;
                }

                if (allMatched && !string.IsNullOrWhiteSpace(foregroundTitleContains))
                {
                    WindowTools.WindowItem? fg = windows.FirstOrDefault(w => w.IsForeground);
                    bool fgHit = fg is not null &&
                        (fg.Title.Contains(foregroundTitleContains, StringComparison.OrdinalIgnoreCase) ||
                         fg.ProcessName.Contains(foregroundTitleContains, StringComparison.OrdinalIgnoreCase));
                    if (!fgHit) allMatched = false;
                    else matchedWindow = fg;
                }
            }

            if (allMatched && !string.IsNullOrWhiteSpace(elementNameContains))
            {
                SnapshotElement? foundEl = _snapshotEngine.FindElementByCondition(
                    windowHandle,
                    windowTitle,
                    elementNameContains,
                    elementRole,
                    maxDepth: 12,
                    timeoutMs: Math.Min(1500, Math.Max(300, timeoutMs)));
                bool ok = state == "appeared" ? foundEl is not null : foundEl is null;
                if (!ok) allMatched = false;
                else matchedElement = foundEl;
            }

            if (allMatched && hasVisualCondition)
            {
                if (ScreenCapture.TryComputeRegionDHash(visualRect) is ulong curHash)
                {
                    if (regionChanged)
                    {
                        if (!baselineHash.HasValue)
                        {
                            baselineHash = curHash;
                            allMatched = false;
                        }
                        else if (ScreenCapture.HammingDistance(baselineHash.Value, curHash) <= 3)
                        {
                            allMatched = false;
                        }
                    }

                    if (allMatched && visualStableMs > 0)
                    {
                        if (lastHash.HasValue && ScreenCapture.HammingDistance(lastHash.Value, curHash) <= 2)
                        {
                            if (stableSinceMs < 0) stableSinceMs = sw.ElapsedMilliseconds;
                            if (sw.ElapsedMilliseconds - stableSinceMs < visualStableMs)
                            {
                                allMatched = false;
                            }
                        }
                        else
                        {
                            stableSinceMs = -1;
                            allMatched = false;
                        }
                    }

                    lastHash = curHash;
                }
                else
                {
                    allMatched = false;
                }
            }

            if (allMatched)
            {
                sw.Stop();
                return TextResult(new
                {
                    matched = true,
                    state,
                    elapsedMs = sw.ElapsedMilliseconds,
                    visualStableMs = visualStableMs > 0 ? visualStableMs : (int?)null,
                    regionChanged = regionChanged ? true : (bool?)null,
                    window = matchedWindow is null ? null : new { hwnd = matchedWindow.Hwnd, title = matchedWindow.Title, processName = matchedWindow.ProcessName },
                    element = matchedElement is null ? null : new
                    {
                        role = matchedElement.Role,
                        name = matchedElement.Name,
                        value = matchedElement.Value,
                        centerX = matchedElement.CenterX,
                        centerY = matchedElement.CenterY,
                    },
                });
            }

            long remaining = timeoutMs - sw.ElapsedMilliseconds;
            if (remaining <= 0)
            {
                throw new TimeoutException(
                    $"wait_for_ui 等待超时 ({timeoutMs}ms): state={state}, windowTitleContains={windowTitleContains ?? "-"}, foregroundTitleContains={foregroundTitleContains ?? "-"}, elementNameContains={elementNameContains ?? "-"}, visualStableMs={visualStableMs}, regionChanged={regionChanged}");
            }

            _sleepMs((int)Math.Min(pollIntervalMs, remaining));
        }
    }

    private object HandleRunSteps(JsonObject args)
    {
        if (args["steps"] is not JsonArray stepsArr || stepsArr.Count == 0)
        {
            throw new ArgumentException("steps 必须是非空数组（1-25 步）");
        }

        if (stepsArr.Count > 25)
        {
            throw new ArgumentException($"steps 步数超限：{stepsArr.Count}（单次最多 25 步）");
        }

        bool stopOnError = GetBool(args, "stopOnError", true);
        bool includeSnapshotAfter = GetBool(args, "includeSnapshotAfter", false);
        JsonObject? snapshotOpts = null;
        if (args["snapshotOptions"] is JsonNode snapNode)
        {
            snapshotOpts = snapNode as JsonObject
                ?? throw new ArgumentException("snapshotOptions 必须是对象");
            ValidateToolArguments("get_screen_snapshot", snapshotOpts);
        }

        // Phase 1: pre-validate every step before executing step 0
        var parsedSteps = new List<(string Action, JsonObject Args)>(stepsArr.Count);
        for (int i = 0; i < stepsArr.Count; i++)
        {
            if (stepsArr[i] is not JsonObject stepObj)
            {
                throw new ArgumentException($"steps[{i}] 必须是 JSON 对象");
            }

            string action = GetString(stepObj, "action")?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(action) || !RunStepsAllowedActions.Contains(action))
            {
                string allowed = string.Join(", ", RunStepsAllowedActions.OrderBy(a => a, StringComparer.Ordinal));
                throw new ArgumentException($"steps[{i}].action 不受支持: '{action}'（允许: {allowed}）");
            }

            var stepArgs = new JsonObject();
            foreach (var kv in stepObj)
            {
                if (string.Equals(kv.Key, "action", StringComparison.Ordinal)) continue;
                stepArgs[kv.Key] = kv.Value?.DeepClone();
            }

            try
            {
                ValidateToolArguments(action, stepArgs);
                ValidateRequiredStepParams(action, stepArgs);
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"steps[{i}] ({action}) 参数校验失败: {ex.Message}", ex);
            }

            parsedSteps.Add((action, stepArgs));
        }

        // Phase 2: execute sequentially inside InputGuard (already held by HandleToolCallScheduled)
        var stepResults = new List<object>(parsedSteps.Count);
        int completedSteps = 0;
        int? failedIndex = null;
        using var emergencyStop = _isMockedInput ? null : new EmergencyStopScope();

        for (int i = 0; i < parsedSteps.Count; i++)
        {
            var (action, stepArgs) = parsedSteps[i];
            if (emergencyStop is { WasTriggered: true })
            {
                failedIndex ??= i;
                stepResults.Add(new
                {
                    index = i,
                    action,
                    ok = false,
                    elapsedMs = 0L,
                    errorCode = SnapshotErrorCodes.UserAborted,
                    error = $"{SnapshotErrorCodes.UserAborted}: 用户双击 Esc 触发紧急中断，已中止后续步骤。",
                });
                break;
            }

            var stepSw = Stopwatch.StartNew();
            try
            {
                if (!_isMockedInput)
                {
                    TryFlashStepReticle(action, stepArgs);
                }
                object stepOut = ExecuteBatchStep(action, stepArgs);
                stepSw.Stop();
                completedSteps++;
                stepResults.Add(new
                {
                    index = i,
                    action,
                    ok = true,
                    elapsedMs = stepSw.ElapsedMilliseconds,
                    output = ExtractStepText(stepOut),
                });
            }
            catch (SnapshotException ex)
            {
                stepSw.Stop();
                failedIndex ??= i;
                stepResults.Add(new
                {
                    index = i,
                    action,
                    ok = false,
                    elapsedMs = stepSw.ElapsedMilliseconds,
                    errorCode = ex.Code,
                    error = ex.Message,
                });
                if (stopOnError) break;
            }
            catch (Exception ex)
            {
                stepSw.Stop();
                failedIndex ??= i;
                stepResults.Add(new
                {
                    index = i,
                    action,
                    ok = false,
                    elapsedMs = stepSw.ElapsedMilliseconds,
                    errorCode = ex.GetType().Name,
                    error = ex.Message,
                });
                if (stopOnError) break;
            }
        }

        bool allOk = failedIndex is null;
        string? snapshotText = null;
        if (allOk && includeSnapshotAfter)
        {
            object snapOut = HandleScreenSnapshot(snapshotOpts ?? new JsonObject());
            snapshotText = ExtractStepText(snapOut);
        }

        var summary = new
        {
            ok = allOk,
            totalSteps = parsedSteps.Count,
            completedSteps,
            failedIndex,
            steps = stepResults,
        };

        var contentBlocks = new List<object>
        {
            new { type = "text", text = JsonSerializer.Serialize(summary, JsonOpts) },
        };
        if (!string.IsNullOrEmpty(snapshotText))
        {
            contentBlocks.Add(new { type = "text", text = snapshotText });
        }

        return allOk
            ? new { content = contentBlocks }
            : new { isError = true, content = contentBlocks };
    }

    private void TryFlashStepReticle(string action, JsonObject stepArgs)
    {
        try
        {
            if (action == "mouse_click" && GetIntNullable(stepArgs, "x") is int cx && GetIntNullable(stepArgs, "y") is int cy)
            {
                CoachOverlay.FlashReticle(cx, cy, "click");
            }
            else if (action == "mouse_drag" && GetIntNullable(stepArgs, "startX") is int sx && GetIntNullable(stepArgs, "startY") is int sy)
            {
                CoachOverlay.FlashReticle(sx, sy, "drag");
            }
            else if (action == "click_element" && GetString(stepArgs, "elementId") is string elId)
            {
                SnapshotElement el = _snapshotEngine.ResolveElement(elId, GetString(stepArgs, "snapshotId"));
                CoachOverlay.FlashReticle(el.CenterX, el.CenterY, el.Id);
            }
        }
        catch
        {
            // Never block step execution for overlay rendering
        }
    }

    private object ExecuteBatchStep(string action, JsonObject stepArgs) => action switch
    {
        "focus_window" => TextResult(WindowTools.FocusWindow(
            GetLongNullable(stepArgs, "hwnd"),
            GetString(stepArgs, "titleContains"))),
        "click_element" => HandleClickElement(stepArgs),
        "type_into_element" => HandleTypeIntoElement(stepArgs),
        "mouse_click" => HandleMouseClick(stepArgs),
        "mouse_drag" => HandleMouseDrag(stepArgs),
        "mouse_scroll" => HandleMouseScroll(stepArgs),
        "type_text" => HandleTypeText(stepArgs),
        "key_press" => HandleKeyPress(stepArgs),
        "wait_ms" => HandleWait(stepArgs),
        "wait_for_ui" => HandleWaitForUi(stepArgs),
        _ => throw new ArgumentException($"不支持的批处理动作: {action}"),
    };

    private static void ValidateRequiredStepParams(string action, JsonObject stepArgs)
    {
        switch (action)
        {
            case "click_element":
                RequireElementId(stepArgs);
                break;
            case "type_into_element":
                RequireElementId(stepArgs);
                if (stepArgs["text"] is null) throw new ArgumentException("缺少 text 参数");
                break;
            case "mouse_click":
                RequireInt(stepArgs, "x");
                RequireInt(stepArgs, "y");
                break;
            case "mouse_drag":
                RequireInt(stepArgs, "startX");
                RequireInt(stepArgs, "startY");
                RequireInt(stepArgs, "endX");
                RequireInt(stepArgs, "endY");
                break;
            case "type_text":
                if (stepArgs["text"] is null) throw new ArgumentException("缺少 text 参数");
                break;
            case "wait_ms":
                RequireInt(stepArgs, "milliseconds");
                break;
            case "wait_for_ui":
                if (string.IsNullOrWhiteSpace(GetString(stepArgs, "windowTitleContains")) &&
                    string.IsNullOrWhiteSpace(GetString(stepArgs, "foregroundTitleContains")) &&
                    string.IsNullOrWhiteSpace(GetString(stepArgs, "elementNameContains")))
                {
                    throw new ArgumentException("wait_for_ui 至少需要 windowTitleContains、foregroundTitleContains 或 elementNameContains 之一");
                }
                break;
        }
    }

    private static string? ExtractStepText(object stepOut)
    {
        JsonNode? node = JsonSerializer.SerializeToNode(stepOut, JsonOpts);
        if (node?["content"] is JsonArray arr && arr.Count > 0)
        {
            return arr[0]?["text"]?.GetValue<string>();
        }
        return null;
    }

    private static object TextResult(object data) => new
    {
        content = new object[]
        {
            new { type = "text", text = JsonSerializer.Serialize(data, JsonOpts) }
        }
    };

    private static object RawTextResult(string text) => new
    {
        content = new object[]
        {
            new { type = "text", text }
        }
    };

    private static JsonObject Ok(JsonNode idNode, object result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode.DeepClone(),
        ["result"] = JsonSerializer.SerializeToNode(result, JsonOpts),
    };

    private static JsonObject Error(JsonNode idNode, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode.DeepClone(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        },
    };

    private static int RequireInt(JsonObject args, string key) =>
        args[key]?.GetValue<int>() ?? throw new ArgumentException($"缺少整数参数: {key}");

    private static string RequireElementId(JsonObject args)
    {
        JsonNode? node = args["elementId"] ?? throw new ArgumentException("缺少 elementId 参数");
        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out string? text)) return text ?? string.Empty;
            if (value.TryGetValue<int>(out int intValue)) return intValue.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<long>(out long longValue)) return longValue.ToString(CultureInfo.InvariantCulture);
        }

        return node.ToJsonString().Trim('"');
    }

    private static string NormalizeButton(string button) =>
        (button ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "left" => "left",
            "right" => "right",
            "middle" => "middle",
            _ => throw new ArgumentException("button 必须是 left、right 或 middle"),
        };

    private static int GetInt(JsonObject args, string key, int def)
    {
        try { return args[key] is null ? def : args[key]!.GetValue<int>(); } catch { return def; }
    }

    private static int? GetIntNullable(JsonObject args, string key)
    {
        try { return args[key] is null ? null : args[key]!.GetValue<int>(); } catch { return null; }
    }

    private static long? GetLongNullable(JsonObject args, string key)
    {
        try { return args[key] is null ? null : args[key]!.GetValue<long>(); } catch { return null; }
    }

    private static long? GetWindowHandleNullable(JsonObject args, string key)
    {
        JsonNode? node = args[key];
        if (node is null) return null;

        if (node is JsonValue value)
        {
            if (value.TryGetValue<long>(out long longValue)) return longValue;
            if (value.TryGetValue<int>(out int intValue)) return intValue;
            if (value.TryGetValue<string>(out string? text))
            {
                if (string.IsNullOrWhiteSpace(text)) return null;
                if (SnapshotEngine.TryParseWindowHandle(text, out long parsed)) return parsed;
                throw new ArgumentException($"无效的 windowHandle: {text}");
            }
        }

        try
        {
            return node.GetValue<long>();
        }
        catch
        {
            throw new ArgumentException("无效的 windowHandle");
        }
    }

    private static bool GetBool(JsonObject args, string key, bool def)
    {
        try { return args[key] is null ? def : args[key]!.GetValue<bool>(); } catch { return def; }
    }

    private static bool? GetBoolNullable(JsonObject args, string key)
    {
        try { return args[key] is null ? null : args[key]!.GetValue<bool>(); } catch { return null; }
    }

    private static double GetDouble(JsonObject args, string key, double def)
    {
        try { return args[key] is null ? def : args[key]!.GetValue<double>(); } catch { return def; }
    }

    private static IReadOnlyList<double>? GetDoubleList(JsonObject args, string key)
    {
        if (args[key] is not JsonArray arr || arr.Count == 0) return null;
        var list = new List<double>(arr.Count);
        foreach (var item in arr)
        {
            if (item is null) continue;
            try { list.Add(item.GetValue<double>()); } catch { }
        }
        return list.Count > 0 ? list : null;
    }

    private static string? GetString(JsonObject args, string key)
    {
        try { return args[key]?.GetValue<string>(); } catch { return null; }
    }

    internal static object[] GetToolDefinitions() =>
    [
        new
        {
            name = "get_screen_info",
            description = "获取所有物理显示器的分辨率、坐标边界、虚拟桌面大小与当前鼠标指针位置（物理像素坐标系）。",
            inputSchema = new { type = "object", properties = new { } }
        },
        new
        {
            name = "get_screen_snapshot",
            description = "Text-First 默认感知入口：遍历目标窗口 UIAutomation 树并按需融合本地 WinRT OCR，返回带短 ID、中心坐标与边界的紧凑纯文本坐标表（0 图像 Token）。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    windowHandle = new { type = new[] { "integer", "string" }, description = "可选目标窗口 HWND（十进制或 0x 十六进制）；省略时取当前前台窗口。" },
                    windowTitle = new { type = "string", description = "可选按标题子串匹配目标窗口（windowHandle 优先）。" },
                    maxElements = new { type = "integer", @default = 300, description = "最多保留元素数 1-2000（默认 300）。" },
                    maxOcrElements = new { type = "integer", @default = 120, description = "OCR 文本项上限 0-1000（默认 120，防止大屏页面 OCR 刷屏）。" },
                    maxDepth = new { type = "integer", @default = 15, description = "UIA 最大遍历深度 1-25（默认 15）。" },
                    timeoutMs = new { type = "integer", @default = 2500, description = "遍历超时预算 200-10000ms（默认 2500）。" },
                    ocrMode = new { type = "string", @enum = new[] { "auto", "force", "off" }, @default = "auto", description = "OCR 融合模式（默认 auto）。" },
                    minUiaNodes = new { type = "integer", @default = 8, description = "auto 模式触发 OCR 的 UIA 有效节点阈值（默认 8）。" },
                    diffFromLast = new { type = "boolean", @default = false, description = "为 true 时仅输出相对上次快照的 ADDED/REMOVED/CHANGED 差异。" },
                    rootWebAreaOnly = new { type = "boolean", @default = false, description = "为 true 时若窗口存在 UIA Document 网页内容根节点，则从该节点开始遍历，自动跳过浏览器标签栏与地址栏。" },
                    skipIfUnchanged = new { type = "boolean", @default = false, description = "L0 变更门控：为 true 且窗口画面/UIA 无实质变化时直接返回极短 unchanged 响应，跳过全量遍历。" },
                    forceRefresh = new { type = "boolean", @default = false, description = "为 true 时跳过 L0 变更门控与策略缓存，强制全量重新采集。" },
                    region = new
                    {
                        type = "object",
                        description = "可选物理像素 OCR 裁剪区域 {x, y, width, height}（仅对指定小文字区域做 OCR 可显著提升远控清晰度与速度）。",
                        properties = new
                        {
                            x = new { type = "integer" },
                            y = new { type = "integer" },
                            width = new { type = "integer" },
                            height = new { type = "integer" }
                        },
                        required = new[] { "x", "y", "width", "height" }
                    }
                }
            }
        },
        new
        {
            name = "take_screenshot",
            description = "L3 区域优先视觉兜底（仅在 UIA/OCR/find_icon 均无法定位时使用）：优先通过 aroundElementId 或 region 截取局部 1:1 高清区域；无区域参数时默认缩放至 960px 仅作粗定位。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    aroundElementId = new { type = "string", description = "可选：以当前快照中的元素短 ID（如 \"1\" 或 \"O1\"）为中心按 padding 裁剪局部高清截图。" },
                    snapshotId = new { type = "string", description = "可选：搭配 aroundElementId 校验快照版本，过期返回 ERR_STALE_SNAPSHOT。" },
                    padding = new { type = "integer", @default = 80, description = "搭配 aroundElementId 的四周扩展物理像素 0-600（默认 80）。" },
                    displayIndex = new { type = "integer", description = "可选显示器索引（默认主屏）。" },
                    allMonitors = new { type = "boolean", description = "为 true 时截取整个多屏虚拟桌面。" },
                    x = new { type = "integer", description = "可选区域截屏左上角 X（物理像素，旧版兼容参数）。" },
                    y = new { type = "integer", description = "可选区域截屏左上角 Y（物理像素，旧版兼容参数）。" },
                    width = new { type = "integer", description = "可选区域宽度（旧版兼容参数）。" },
                    height = new { type = "integer", description = "可选区域高度（旧版兼容参数）。" },
                    region = new
                    {
                        type = "object",
                        description = "可选物理像素裁剪区域 {x, y, width, height}（推荐优先使用，默认 1:1 原始清晰度）。",
                        properties = new
                        {
                            x = new { type = "integer" },
                            y = new { type = "integer" },
                            width = new { type = "integer" },
                            height = new { type = "integer" }
                        },
                        required = new[] { "x", "y", "width", "height" }
                    },
                    windowHandle = new { type = new[] { "integer", "string" }, description = "可选：仅截取指定窗口区域的 HWND（十进制或 0x 十六进制）。" },
                    maxWidth = new { type = "integer", @default = 1280, description = "图像最大宽度（未传时智能默认：局部裁剪 0=原生 1:1、窗口 1280、全屏 960）。" },
                    format = new { type = "string", @enum = new[] { "jpeg", "png" }, @default = "jpeg", description = "图像格式（默认 jpeg）。" },
                    quality = new { type = "integer", @default = 75, description = "JPEG 质量 30-100（默认 75，仅 jpeg 生效）。" },
                    includeCursor = new { type = "boolean", description = "是否在截图中标记当前鼠标指针位置（默认 true）。" },
                    savePath = new { type = "string", description = "可选：同时保存截图到本地文件路径。" }
                }
            }
        },
        new
        {
            name = "find_icon",
            description = "轻量多尺度灰度图标模板匹配（纯 C# 零第三方依赖，支持明暗主题自动反色）：用于定位无 UIA/无文字的通用系统图标（win_start/close/maximize/minimize/search/chevron_down/chevron_up/menu）或自定义模板图。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    iconName = new { type = "string", @enum = IconMatcher.BuiltInIcons, description = "内置通用图标名称（与 templatePath 二选一）。" },
                    templatePath = new { type = "string", description = "自定义模板图像文件路径（PNG/JPEG/BMP，与 iconName 二选一）。" },
                    displayIndex = new { type = "integer", description = "可选搜索显示器索引（默认主屏）。" },
                    windowHandle = new { type = new[] { "integer", "string" }, description = "可选：仅在指定窗口区域内匹配。" },
                    region = new
                    {
                        type = "object",
                        description = "可选搜索 ROI 物理像素区域 {x, y, width, height}（缩小 ROI 可显著提速并降低误匹配）。",
                        properties = new
                        {
                            x = new { type = "integer" },
                            y = new { type = "integer" },
                            width = new { type = "integer" },
                            height = new { type = "integer" }
                        },
                        required = new[] { "x", "y", "width", "height" }
                    },
                    threshold = new { type = "number", @default = 0.68, description = "相似度阈值 0.30-0.99（默认 0.68）。" },
                    maxResults = new { type = "integer", @default = 5, description = "最多返回匹配数 1-20（默认 5）。" },
                    scales = new { type = "array", items = new { type = "number" }, description = "可选多尺度比例数组（默认 [0.8, 1.0, 1.25]）。" },
                    allowInverted = new { type = "boolean", description = "是否允许明暗反色匹配（内置图标默认 true，自定义模板默认 false）。" }
                }
            }
        },
        new
        {
            name = "mouse_move",
            description = "将鼠标移动到指定的物理屏幕像素坐标 (x, y)。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "x", "y" },
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" }, description = "可选原子前台校验 HWND（十进制或 0x 十六进制）；不匹配时返回 ERR_FOCUS_CHANGED 并拦截输入。" }
                }
            }
        },
        new
        {
            name = "mouse_click",
            description = "在指定物理屏幕像素坐标 (x, y) 执行鼠标点击（支持 left/right/middle、单击/双击与可选点击前后画面变化校验）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "x", "y" },
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    button = new { type = "string", @enum = new[] { "left", "right", "middle" } },
                    clicks = new { type = "integer", description = "点击次数 1-3（默认 1，双击填 2）。" },
                    holdMs = new { type = "integer", @default = 35, description = "按下到抬起驻留毫秒数 0-500（默认 35ms，适配高刷/游戏窗口帧采样）。" },
                    verifyVisualChange = new { type = "boolean", @default = false, description = "为 true 时检测点击前后目标周围区域的像素变化，防止点空无响应。" },
                    verifyDelayMs = new { type = "integer", @default = 180, description = "视觉变化校验等待毫秒数 30-2000（默认 180）。" },
                    verifyRadius = new { type = "integer", @default = 64, description = "视觉变化校验采样半径 16-256 像素（默认 64）。" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" }, description = "可选原子前台校验 HWND（十进制或 0x 十六进制）；不匹配时返回 ERR_FOCUS_CHANGED 并拦截输入。" }
                }
            }
        },
        new
        {
            name = "mouse_drag",
            description = "从 (startX, startY) 按住鼠标拖拽到 (endX, endY)，支持 left/right/middle 按键（适合画布平移/框选）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "startX", "startY", "endX", "endY" },
                properties = new
                {
                    startX = new { type = "integer" },
                    startY = new { type = "integer" },
                    endX = new { type = "integer" },
                    endY = new { type = "integer" },
                    button = new { type = "string", @enum = new[] { "left", "right", "middle" } },
                    steps = new { type = "integer" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" }, description = "可选原子前台校验 HWND（十进制或 0x 十六进制）；不匹配时返回 ERR_FOCUS_CHANGED 并拦截输入。" }
                }
            }
        },
        new
        {
            name = "mouse_scroll",
            description = "在指定坐标（可选）滚动鼠标滚轮。deltaY 正值向上、负值向下；deltaX 正值向右、负值向左。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    deltaY = new { type = "integer" },
                    deltaX = new { type = "integer" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" }, description = "可选原子前台校验 HWND（十进制或 0x 十六进制）；不匹配时返回 ERR_FOCUS_CHANGED 并拦截输入。" }
                }
            }
        },
        new
        {
            name = "type_text",
            description = "输入文本：默认 unicode（本地中英文不受输入法影响）；支持 scancode（硬件扫描码，适合远控/游戏输入英文与符号）与 clipboard（备份原剪贴板→粘贴→还原，适合远控输入中文）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "text" },
                properties = new
                {
                    text = new { type = "string" },
                    mode = new { type = "string", @enum = new[] { "unicode", "scancode", "clipboard" }, @default = "unicode", description = "输入模式：unicode（默认）、scancode（远控/游戏英文）、clipboard（远控中文粘贴）。" },
                    delayMs = new { type = "integer", description = "逐字符输入间隔毫秒数（默认 4；scancode 最小 6）。" },
                    settleMs = new { type = "integer", @default = 60, description = "clipboard 同步或 scancode 尾字符冲刷等待毫秒数 20-500（默认 60）。" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" }, description = "可选原子前台校验 HWND（十进制或 0x 十六进制）；不匹配时返回 ERR_FOCUS_CHANGED 并拦截输入。" }
                }
            }
        },
        new
        {
            name = "key_press",
            description = "发送单个按键或组合热键（例如 key='ctrl+c' 或 keys=['alt','tab']、'enter'、'esc'、'win+r'），支持可选硬件扫描码模式。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    key = new { type = "string", description = "单键或用 + 连接的组合键，如 'ctrl+s'、'enter'。" },
                    keys = new { type = "array", items = new { type = "string" }, description = "按键数组，如 ['ctrl','shift','esc']。" },
                    useScancode = new { type = "boolean", @default = false, description = "为 true 时使用纯 KEYEVENTF_SCANCODE 硬件扫描码发送（适合远控与游戏窗口）。" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" }, description = "可选原子前台校验 HWND（十进制或 0x 十六进制）；不匹配时返回 ERR_FOCUS_CHANGED 并拦截输入。" }
                }
            }
        },
        new
        {
            name = "click_element",
            description = "点击最近一次 get_screen_snapshot 返回的短 ID 元素中心点（支持 left/right/middle、双击、前台变化时自动置前重试与可选点击后画面变化校验）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "elementId" },
                properties = new
                {
                    elementId = new { type = "string", description = "快照中的元素短 ID（如 '1' 或 'O1'）。" },
                    snapshotId = new { type = "string", description = "可选快照 ID；不匹配当前会话时返回 ERR_STALE_SNAPSHOT。" },
                    button = new { type = "string", @enum = new[] { "left", "right", "middle" }, @default = "left" },
                    doubleClick = new { type = "boolean", @default = false },
                    holdMs = new { type = "integer", @default = 35, description = "按下到抬起驻留毫秒数 0-500（默认 35ms）。" },
                    autoRefocus = new { type = "boolean", @default = false, description = "前台窗口变化时自动尝试置前一次并复核。" },
                    preferBackground = new { type = "boolean", @default = false, description = "为 true 时优先通过 UIA Pattern 后台直操（不移动鼠标、不抢焦点），不支持时自动降级 SendInput。" },
                    force = new { type = "boolean", @default = false, description = "为 true 时跳过人机防抢键鼠保护（ERR_USER_CONTROL）。" },
                    verifyVisualChange = new { type = "boolean", @default = false, description = "为 true 时检测点击前后目标周围区域的像素变化，防止点空无响应。" },
                    verifyDelayMs = new { type = "integer", @default = 180, description = "视觉变化校验等待毫秒数 30-2000（默认 180）。" },
                    verifyRadius = new { type = "integer", @default = 64, description = "视觉变化校验采样半径 16-256 像素（默认 64）。" }
                }
            }
        },
        new
        {
            name = "type_into_element",
            description = "向最近一次 get_screen_snapshot 返回的短 ID 元素输入文本（支持 unicode/scancode/clipboard 模式、清空、提交与前台变化自动置前重试）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "elementId", "text" },
                properties = new
                {
                    elementId = new { type = "string", description = "快照中的元素短 ID（如 '1' 或 'O1'）。" },
                    snapshotId = new { type = "string", description = "可选快照 ID；不匹配当前会话时返回 ERR_STALE_SNAPSHOT。" },
                    text = new { type = "string" },
                    mode = new { type = "string", @enum = new[] { "unicode", "scancode", "clipboard" }, @default = "unicode", description = "输入模式：unicode（默认）、scancode（远控/游戏英文）、clipboard（远控中文粘贴）。" },
                    settleMs = new { type = "integer", @default = 60, description = "clipboard 同步或 scancode 尾字符冲刷等待毫秒数 20-500（默认 60）。" },
                    clearFirst = new { type = "boolean", @default = false, description = "为 true 时先发送 Ctrl+A 与 BackSpace。" },
                    submit = new { type = "boolean", @default = false, description = "为 true 时末尾发送 Enter。" },
                    autoRefocus = new { type = "boolean", @default = false, description = "前台窗口变化时自动尝试置前一次并复核。" },
                    preferBackground = new { type = "boolean", @default = false, description = "为 true 时优先通过 UIA ValuePattern 后台设值（不抢焦点），不支持时自动降级 SendInput。" },
                    force = new { type = "boolean", @default = false, description = "为 true 时跳过人机防抢键鼠保护（ERR_USER_CONTROL）。" }
                }
            }
        },
        new
        {
            name = "list_windows",
            description = "列出当前可见的桌面顶层窗口及其 HWND、标题、进程名、物理坐标与激活状态。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    includeEmptyTitle = new { type = "boolean" }
                }
            }
        },
        new
        {
            name = "focus_window",
            description = "恢复最小化窗口并将其置前激活（可按 hwnd 或 titleContains 匹配标题/进程名）。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    hwnd = new { type = "integer" },
                    titleContains = new { type = "string" }
                }
            }
        },
        new
        {
            name = "get_ui_elements",
            description = "通过 Windows UI Automation 读取目标窗口（默认当前前台窗口）的控件树与精确中心坐标 (centerX, centerY)，辅助精准点击。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    hwnd = new { type = "integer" },
                    titleContains = new { type = "string" },
                    maxDepth = new { type = "integer", description = "遍历深度 1-8（默认 4）。" },
                    maxNodes = new { type = "integer", description = "最多返回控件数 10-400（默认 120）。" }
                }
            }
        },
        new
        {
            name = "wait_ms",
            description = "等待指定毫秒数（10-30000ms），用于等待界面动画或弹窗就绪。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "milliseconds" },
                properties = new
                {
                    milliseconds = new { type = "integer" }
                }
            }
        },
        new
        {
            name = "wait_for_ui",
            description = "桌面 UI 事件等待：轮询等待指定窗口出现/消失、前台窗口切换、或目标窗口内某个 UIA 控件出现/消失，替代固定 sleep。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    windowTitleContains = new { type = "string", description = "等待包含此标题/进程名子串的顶层窗口出现或消失。" },
                    foregroundTitleContains = new { type = "string", description = "等待当前前台窗口标题/进程名包含此子串。" },
                    elementNameContains = new { type = "string", description = "等待目标窗口内包含此名称/值的 UIA 控件出现或消失。" },
                    elementRole = new { type = "string", description = "搭配 elementNameContains 的可选 UIA 控件角色过滤（如 Button/Edit/Dialog）。" },
                    windowHandle = new { type = new[] { "integer", "string" }, description = "搭配 elementNameContains 指定目标窗口 HWND。" },
                    windowTitle = new { type = "string", description = "搭配 elementNameContains 按标题子串指定目标窗口。" },
                    state = new { type = "string", @enum = new[] { "appeared", "disappeared" }, @default = "appeared", description = "等待出现 (appeared) 或消失 (disappeared)，默认 appeared。" },
                    visualStableMs = new { type = "integer", @default = 0, description = "等待目标区域像素哈希持续稳定至少指定毫秒数（0-10000，用于动画/加载完成检测）。" },
                    regionChanged = new { type = "boolean", @default = false, description = "为 true 时等待指定区域（或全屏）相对初始画面发生像素变化。" },
                    region = new
                    {
                        type = "object",
                        description = "搭配 visualStableMs / regionChanged 的监测区域 {x, y, width, height}。",
                        properties = new
                        {
                            x = new { type = "integer" },
                            y = new { type = "integer" },
                            width = new { type = "integer" },
                            height = new { type = "integer" }
                        },
                        required = new[] { "x", "y", "width", "height" }
                    },
                    timeoutMs = new { type = "integer", @default = 8000, description = "超时毫秒数 200-30000（默认 8000）。" },
                    pollIntervalMs = new { type = "integer", @default = 200, description = "轮询间隔毫秒数 50-2000（默认 200）。" }
                }
            }
        },
        new
        {
            name = "annotate_screen",
            description = "透明点击穿透 Coach Overlay：在屏幕上高亮绘制框选/圆圈/准星与标签用于可视化引导（不抢焦点、遇独占全屏自动让路）。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    clear = new { type = "boolean", @default = false, description = "为 true 时立即清除所有标注。" },
                    durationMs = new { type = "integer", @default = 2500, description = "自动消失毫秒数 150-15000（默认 2500）。" },
                    elementId = new { type = "string", description = "可选：直接高亮当前快照中的元素短 ID。" },
                    snapshotId = new { type = "string", description = "可选：搭配 elementId 校验快照版本。" },
                    shape = new { type = "string", @enum = new[] { "box", "circle", "reticle" }, @default = "box" },
                    label = new { type = "string", description = "可选文本标签。" },
                    color = new { type = "string", description = "可选十六进制颜色（如 #00D2FF）。" },
                    annotations = new
                    {
                        type = "array",
                        description = "批量标注列表，每项包含 {shape?, x, y, width?, height?, label?, color?}。",
                        items = new
                        {
                            type = "object",
                            required = new[] { "x", "y" },
                            properties = new
                            {
                                shape = new { type = "string", @enum = new[] { "box", "circle", "reticle" } },
                                x = new { type = "integer" },
                                y = new { type = "integer" },
                                width = new { type = "integer" },
                                height = new { type = "integer" },
                                label = new { type = "string" },
                                color = new { type = "string" }
                            }
                        }
                    }
                }
            }
        },
        new
        {
            name = "run_steps",
            description = "单次调用串行执行多步 GUI 动作（1-25 步：focus_window/click_element/type_into_element/mouse_click/mouse_drag/mouse_scroll/type_text/key_press/wait_ms/wait_for_ui），执行前全量预校验参数、默认遇错即停，可选末尾自动附带最新 get_screen_snapshot，显著降低往返轮次。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "steps" },
                properties = new
                {
                    steps = new
                    {
                        type = "array",
                        description = "按顺序执行的动作列表（每项包含 action 及该动作对应的参数）。",
                        items = new
                        {
                            type = "object",
                            required = new[] { "action" },
                            properties = new
                            {
                                action = new
                                {
                                    type = "string",
                                    @enum = new[]
                                    {
                                        "focus_window",
                                        "click_element",
                                        "type_into_element",
                                        "mouse_click",
                                        "mouse_drag",
                                        "mouse_scroll",
                                        "type_text",
                                        "key_press",
                                        "wait_ms",
                                        "wait_for_ui"
                                    }
                                },
                                hwnd = new { type = "integer", description = "focus_window: 目标窗口 HWND。" },
                                titleContains = new { type = "string", description = "focus_window: 窗口标题或进程名子串。" },
                                elementId = new { type = "string", description = "click_element / type_into_element: 快照元素短 ID（如 '1' 或 'O1'）。" },
                                snapshotId = new { type = "string", description = "click_element / type_into_element: 可选快照版本号。" },
                                button = new { type = "string", @enum = new[] { "left", "right", "middle" }, description = "click_element / mouse_click / mouse_drag: 鼠标按键（默认 left）。" },
                                doubleClick = new { type = "boolean", description = "click_element / mouse_click: 是否双击。" },
                                holdMs = new { type = "integer", description = "click_element / mouse_click: 按下驻留毫秒数 0-500（默认 35）。" },
                                autoRefocus = new { type = "boolean", description = "click_element / type_into_element: 前台窗口变化时自动置前重试。" },
                                verifyVisualChange = new { type = "boolean", description = "click_element / mouse_click: 是否校验点击前后像素变化。" },
                                x = new { type = "integer", description = "mouse_click / mouse_scroll: 物理像素 X 坐标。" },
                                y = new { type = "integer", description = "mouse_click / mouse_scroll: 物理像素 Y 坐标。" },
                                startX = new { type = "integer", description = "mouse_drag: 起点 X 坐标。" },
                                startY = new { type = "integer", description = "mouse_drag: 起点 Y 坐标。" },
                                endX = new { type = "integer", description = "mouse_drag: 终点 X 坐标。" },
                                endY = new { type = "integer", description = "mouse_drag: 终点 Y 坐标。" },
                                steps = new { type = "integer", description = "mouse_drag: 拖拽插值步数（默认 12）。" },
                                deltaX = new { type = "integer", description = "mouse_scroll: 水平滚动量。" },
                                deltaY = new { type = "integer", description = "mouse_scroll: 垂直滚动量（正向上、负向下）。" },
                                text = new { type = "string", description = "type_into_element / type_text: 输入文本。" },
                                mode = new { type = "string", @enum = new[] { "unicode", "scancode", "clipboard" }, description = "type_into_element / type_text: 输入模式。" },
                                clearFirst = new { type = "boolean", description = "type_into_element: 是否先全选清空。" },
                                submit = new { type = "boolean", description = "type_into_element: 末尾是否发送 Enter。" },
                                key = new { type = "string", description = "key_press: 按键或热键组合（如 'ctrl+c'、'enter'）。" },
                                keys = new { type = "array", items = new { type = "string" }, description = "key_press: 组合键数组。" },
                                milliseconds = new { type = "integer", description = "wait_ms: 等待毫秒数（10-30000）。" },
                                windowTitleContains = new { type = "string", description = "wait_for_ui: 等待窗口标题/进程名子串。" },
                                foregroundTitleContains = new { type = "string", description = "wait_for_ui: 等待前台窗口标题/进程名子串。" },
                                elementNameContains = new { type = "string", description = "wait_for_ui: 等待 UIA 控件名称/值子串。" },
                                elementRole = new { type = "string", description = "wait_for_ui: 可选 UIA 控件角色过滤。" },
                                windowHandle = new { type = new[] { "integer", "string" }, description = "wait_for_ui: 目标窗口 HWND。" },
                                windowTitle = new { type = "string", description = "wait_for_ui: 目标窗口标题子串。" },
                                state = new { type = "string", @enum = new[] { "appeared", "disappeared" }, description = "wait_for_ui: appeared 或 disappeared。" },
                                timeoutMs = new { type = "integer", description = "wait_for_ui: 超时毫秒数。" },
                                pollIntervalMs = new { type = "integer", description = "wait_for_ui: 轮询间隔毫秒数。" }
                            }
                        }
                    },
                    stopOnError = new { type = "boolean", @default = true, description = "单步失败时是否立即中止后续步骤（默认 true）。" },
                    includeSnapshotAfter = new { type = "boolean", @default = false, description = "全部步骤成功后是否在末尾自动附带一次 get_screen_snapshot 结果。" },
                    snapshotOptions = new { type = "object", description = "可选：传给末尾 get_screen_snapshot 的参数对象。" }
                }
            }
        }
    ];
}
