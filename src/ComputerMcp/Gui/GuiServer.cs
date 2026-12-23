// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;

namespace ComputerMcp.Gui;

internal sealed record ForegroundWindowSummary(long Hwnd, string Title, string ProcessName, string WindowClass = "");

public sealed class GuiServer
{
    private static readonly HashSet<string> SupportedProtocolVersions = new(StringComparer.Ordinal)
    {
        "2025-11-25",
        "2025-06-18",
        "2025-03-26",
        "2024-11-05",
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
        "click_target",
        "type_into_element",
        "mouse_click",
        "mouse_drag",
        "mouse_scroll",
        "type_text",
        "key_press",
        "wait_ms",
        "wait_for_ui",
    };

    private static readonly HashSet<string> InputInjectingStepActions = new(StringComparer.Ordinal)
    {
        "click_element",
        "click_target",
        "type_into_element",
        "mouse_click",
        "mouse_drag",
        "mouse_scroll",
        "type_text",
        "key_press",
    };

    private static readonly HashSet<string> ClickTargetAllowedParams = new(StringComparer.Ordinal)
    {
        "target",
        "name",
        "text",
        "controlType",
        "button",
        "doubleClick",
        "holdMs",
        "autoRefocus",
        "preferBackground",
        "force",
        "verifyVisualChange",
        "verifyDelayMs",
        "verifyRadius",
    };

    private const long ImplicitRetryWindowMs = 5_000;

    private sealed record ActionAttemptRecord(
        long Hwnd,
        string TargetKey,
        string ProcessName,
        string WindowClass,
        string ControlType,
        string Method,
        long TimestampMs);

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
    private readonly Func<long, ForegroundWindowSummary> _getWindowSummary;
    private readonly Func<int, int, int, IconMatcher.GrayImage> _capturePatch;
    private readonly Action<bool> _ensureUserIdle;
    private readonly Action _pulseOverlay;
    private readonly Action _markAgentInput;
    private readonly IClipboardAccessor? _clipboardAccessor;
    private readonly int _postPasteDelayMs;
    private readonly bool _isMockedInput;
    private readonly object _attemptLock = new();
    private ActionAttemptRecord? _lastActionAttempt;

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
        Action? markAgentInput = null,
        Func<long, ForegroundWindowSummary>? getWindowSummary = null,
        IClipboardAccessor? clipboardAccessor = null,
        int postPasteDelayMs = NativeInput.DefaultPostPasteDelayMs)
    {
        bool isMockedInput = clickMouse is not null || typeText is not null || typeTextWithMode is not null || pressHotkey is not null || clipboardAccessor is not null;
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
        _getWindowSummary = getWindowSummary ?? (hwnd =>
        {
            if (hwnd == 0) return new ForegroundWindowSummary(0, string.Empty, string.Empty, string.Empty);
            string proc = string.Empty;
            string title = string.Empty;
            string winClass = string.Empty;
            try { proc = _elevationProbe(hwnd)?.ProcessName ?? string.Empty; } catch { }
            try { title = WindowTools.GetWindowTitle(hwnd); } catch { }
            try { winClass = WindowTools.GetWindowClassName(hwnd); } catch { }
            return new ForegroundWindowSummary(hwnd, title, proc, winClass);
        });
        _capturePatch = capturePatch ?? IconMatcher.CapturePatchGrayscale;
        _ensureUserIdle = ensureUserIdle ?? (isMockedInput ? static _ => { } : force => UserInputWatchdog.EnsureUserIdle(force));
        _pulseOverlay = pulseOverlay ?? (isMockedInput ? static () => { } : () => EdgeGlowOverlay.Pulse());
        _markAgentInput = markAgentInput ?? (isMockedInput ? static () => { } : UserInputWatchdog.MarkAgentInput);
        _clipboardAccessor = clipboardAccessor;
        _postPasteDelayMs = Math.Clamp(postPasteDelayMs, 0, 2000);
    }

    internal SnapshotEngine SnapshotEngine => _snapshotEngine;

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
                    serverInfo = new { name = "computer-mcp", version = "1.6.1" },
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
            if (MutatingTools.Contains(name) && RuntimeSettings.Current.Paused && !_isMockedInput)
            {
                throw new SnapshotException(
                    "ERR_PAUSED",
                    "ERR_PAUSED: ComputerMcp 当前处于暂停/急停状态，请在托盘或 /ui 恢复后再执行操作。");
            }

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
                    windows = WindowTools.ListWindows(
                        GetBool(args, "includeEmptyTitle", false),
                        GetBool(args, "includeMinimized", false),
                        GetString(args, "titleContains"))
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
        HashSet<string>? allowed;
        if (string.Equals(name, "click_target", StringComparison.Ordinal))
        {
            allowed = ClickTargetAllowedParams;
        }
        else if (!ToolAllowedParams.Value.TryGetValue(name, out allowed))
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
            throw new ArgumentException(ParameterMatcher.FormatUnknownParamsMessage(name, unknown, allowed));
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

        bool skipIfUnchanged = GetBool(args, "skipIfUnchanged", false);
        bool forceRefresh = GetBool(args, "forceRefresh", false);
        string? rawCacheMode = GetString(args, "cacheMode");
        if (!string.IsNullOrWhiteSpace(rawCacheMode))
        {
            switch (rawCacheMode.Trim().ToLowerInvariant())
            {
                case "auto":
                    skipIfUnchanged = false;
                    forceRefresh = false;
                    break;
                case "skip_if_unchanged":
                    skipIfUnchanged = true;
                    forceRefresh = false;
                    break;
                case "force_refresh":
                    skipIfUnchanged = false;
                    forceRefresh = true;
                    break;
                default:
                    throw new ArgumentException($"无效 cacheMode: '{rawCacheMode}'（允许: auto, skip_if_unchanged, force_refresh）");
            }
        }

        bool diffFromLast = GetBool(args, "diffFromLast", false);
        string? rawDiffMode = GetString(args, "diffMode");
        if (!string.IsNullOrWhiteSpace(rawDiffMode))
        {
            switch (rawDiffMode.Trim().ToLowerInvariant())
            {
                case "full":
                    diffFromLast = false;
                    break;
                case "diff":
                    diffFromLast = true;
                    break;
                default:
                    throw new ArgumentException($"无效 diffMode: '{rawDiffMode}'（允许: full, diff）");
            }
        }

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
            DiffFromLast = diffFromLast,
            RootWebAreaOnly = GetBool(args, "rootWebAreaOnly", false),
            SkipIfUnchanged = skipIfUnchanged,
            ForceRefresh = forceRefresh,
            OcrRegion = region is null ? null : new Rectangle(region.X, region.Y, region.Width, region.Height),
        };

        SnapshotResult snap = _snapshotEngine.GetSnapshotResult(options);
        return new
        {
            content = new object[]
            {
                new { type = "text", text = snap.Text }
            },
            structuredContent = new
            {
                snapshotId = snap.SnapshotId,
                status = snap.Status,
                tier = snap.Tier,
                decisionPath = snap.DecisionPath,
                hint = snap.Hint,
            },
        };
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
            if (!windowHandle.HasValue && _snapshotEngine.LastSession is { Hwnd: > 0 } activeSession)
            {
                windowHandle = activeSession.Hwnd;
            }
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
            captureSource = cap.CaptureSource,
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

    private (SnapshotElement Element, SnapshotSession Session) ResolveElementWithFailureSnapshot(
        string elementId,
        string? snapshotId,
        bool attachFailureSnapshot)
    {
        try
        {
            SnapshotElement element = _snapshotEngine.ResolveElement(elementId, snapshotId);
            SnapshotSession session = RequireSession();
            return (element, session);
        }
        catch (SnapshotException ex) when (
            attachFailureSnapshot &&
            ex.Code is SnapshotErrorCodes.ElementNotFound or SnapshotErrorCodes.StaleSnapshot)
        {
            object failureSnapshot = BuildFailureSnapshot();
            throw new SnapshotException(ex.Code, ex.Message, ex.Hwnd, ex.ProcessName, ex.Candidates, failureSnapshot);
        }
    }

    private object HandleClickElement(JsonObject args, bool attachFailureSnapshot = true)
    {
        string elementId = RequireElementId(args);
        string? snapshotId = GetString(args, "snapshotId");
        string button = NormalizeButton(GetString(args, "button") ?? "left");
        bool doubleClick = GetBool(args, "doubleClick", false);
        bool autoRefocus = GetBool(args, "autoRefocus", false);
        bool preferBackground = GetBool(args, "preferBackground", true);
        bool force = GetBool(args, "force", false);
        bool verifyVisualChange = GetBool(args, "verifyVisualChange", false);
        int verifyDelayMs = Math.Clamp(GetInt(args, "verifyDelayMs", 180), 30, 2000);
        int verifyRadius = Math.Clamp(GetInt(args, "verifyRadius", 64), 16, 256);

        var (element, session) = ResolveElementWithFailureSnapshot(elementId, snapshotId, attachFailureSnapshot);
        ForegroundWindowSummary winSummary = SafeGetWindowSummary(session.Hwnd);
        bool hasWinKey = !string.IsNullOrWhiteSpace(winSummary.ProcessName) || !string.IsNullOrWhiteSpace(winSummary.WindowClass);
        string targetKey = $"el:{element.Id}";
        RecordImplicitRetryIfRepeated(session.Hwnd, targetKey, hasWinKey);

        bool uiaInvokeDemoted = hasWinKey &&
            _snapshotEngine.StrategyCache.IsMethodDemoted(winSummary.ProcessName, winSummary.WindowClass, element.Role, ExecutionMethods.UiaInvoke);

        if (preferBackground && !doubleClick && button == "left" && !element.IsOcr && !uiaInvokeDemoted &&
            session.UiaNodes.TryGetValue(element.Id, out IUiaNode? uiaNode))
        {
            var invSw = Stopwatch.StartNew();
            bool invoked = uiaNode.TryBackgroundInvoke(out string patternUsed);
            invSw.Stop();
            if (hasWinKey)
            {
                _snapshotEngine.StrategyCache.RecordMethodOutcome(
                    winSummary.ProcessName,
                    winSummary.WindowClass,
                    element.Role,
                    ExecutionMethods.UiaInvoke,
                    invoked,
                    invSw.ElapsedMilliseconds);
            }
            if (invoked)
            {
                TrackActionAttempt(session.Hwnd, targetKey, winSummary, element.Role, ExecutionMethods.UiaInvoke, hasWinKey);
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

            var clickSw = Stopwatch.StartNew();
            try
            {
                int holdMs = Math.Clamp(GetInt(args, "holdMs", RuntimeSettings.Current.DefaultClickHoldMs), 0, 500);
                _clickMouseWithHold(element.CenterX, element.CenterY, button, doubleClick ? 2 : 1, holdMs);
                _markAgentInput();
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
            clickSw.Stop();

            string physMethod = element.IsOcr ? ExecutionMethods.OcrFallback : ExecutionMethods.PhysicalClick;
            object? visualCheck = null;
            if (verifyVisualChange && beforePatch is not null)
            {
                _sleepMs(verifyDelayMs);
                IconMatcher.GrayImage afterPatch = _capturePatch(element.CenterX, element.CenterY, verifyRadius);
                LocalRectCheckResult localOutcome = StrategyCache.EvaluateLocalRectOutcome(beforePatch, afterPatch);
                if (hasWinKey)
                {
                    _snapshotEngine.StrategyCache.RecordMethodOutcome(
                        winSummary.ProcessName,
                        winSummary.WindowClass,
                        element.Role,
                        physMethod,
                        localOutcome.Changed,
                        clickSw.ElapsedMilliseconds);
                }
                visualCheck = new
                {
                    changed = localOutcome.Changed,
                    changedRatio = localOutcome.ChangedRatio,
                    meanAbsDiff = localOutcome.MeanAbsDiff,
                    isStable = localOutcome.IsStable,
                    radius = verifyRadius,
                    delayMs = verifyDelayMs,
                };
            }
            TrackActionAttempt(session.Hwnd, targetKey, winSummary, element.Role, physMethod, hasWinKey);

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

    private object HandleClickTarget(JsonObject args)
    {
        string? query = GetString(args, "target") ?? GetString(args, "name") ?? GetString(args, "text");
        string? controlType = GetString(args, "controlType");
        if (string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(controlType))
        {
            throw new ArgumentException("click_target 至少需要提供 target、name、text 或 controlType 之一");
        }

        long fgHwnd = _getForegroundWindow();
        if (fgHwnd == 0)
        {
            throw new SnapshotException(
                SnapshotErrorCodes.DesktopUnavailable,
                $"{SnapshotErrorCodes.DesktopUnavailable}: 当前没有前台窗口（可能处于锁屏或 UAC 安全桌面）。");
        }

        string button = NormalizeButton(GetString(args, "button") ?? "left");
        bool doubleClick = GetBool(args, "doubleClick", false);
        bool autoRefocus = GetBool(args, "autoRefocus", false);
        bool preferBackground = GetBool(args, "preferBackground", true);
        bool force = GetBool(args, "force", false);
        bool verifyVisualChange = GetBool(args, "verifyVisualChange", false);
        int verifyDelayMs = Math.Clamp(GetInt(args, "verifyDelayMs", 180), 30, 2000);
        int verifyRadius = Math.Clamp(GetInt(args, "verifyRadius", 64), 16, 256);

        TargetElementMatchResult found = _snapshotEngine.FindElementsInWindow(
            fgHwnd,
            windowTitle: null,
            textOrName: query,
            controlType: controlType,
            maxDepth: 12,
            timeoutMs: 1500);

        if (found.Matches.Count == 0)
        {
            throw new SnapshotException(
                SnapshotErrorCodes.ElementNotFound,
                $"{SnapshotErrorCodes.ElementNotFound}: 未找到匹配目标（target=\"{query ?? ""}\", controlType=\"{controlType ?? ""}\"）。",
                found.Target.Hwnd,
                candidates: Array.Empty<object>());
        }

        if (found.Matches.Count >= 2)
        {
            var candidates = found.Matches
                .Take(10)
                .Select(m => (object)new
                {
                    id = m.Id,
                    role = m.Role,
                    name = m.Name,
                    value = m.Value,
                    x = m.X,
                    y = m.Y,
                    width = m.Width,
                    height = m.Height,
                    centerX = m.CenterX,
                    centerY = m.CenterY,
                })
                .ToArray();

            throw new SnapshotException(
                SnapshotErrorCodes.AmbiguousTarget,
                $"{SnapshotErrorCodes.AmbiguousTarget}: 命中 {found.Matches.Count} 个候选目标（target=\"{query ?? ""}\", controlType=\"{controlType ?? ""}\"），请细化匹配条件。",
                found.Target.Hwnd,
                candidates: candidates);
        }

        SnapshotElement element = found.Matches[0];
        ForegroundWindowSummary winSummary = SafeGetWindowSummary(found.Target.Hwnd);
        bool hasWinKey = !string.IsNullOrWhiteSpace(winSummary.ProcessName) || !string.IsNullOrWhiteSpace(winSummary.WindowClass);
        string targetKey = $"tgt:{element.Role}:{element.Name}";
        RecordImplicitRetryIfRepeated(found.Target.Hwnd, targetKey, hasWinKey);

        bool uiaInvokeDemoted = hasWinKey &&
            _snapshotEngine.StrategyCache.IsMethodDemoted(winSummary.ProcessName, winSummary.WindowClass, element.Role, ExecutionMethods.UiaInvoke);

        if (preferBackground && !doubleClick && button == "left" && !element.IsOcr && !uiaInvokeDemoted &&
            found.UiaNodes.TryGetValue(element.Id, out IUiaNode? uiaNode))
        {
            var invSw = Stopwatch.StartNew();
            bool invoked = uiaNode.TryBackgroundInvoke(out string patternUsed);
            invSw.Stop();
            if (hasWinKey)
            {
                _snapshotEngine.StrategyCache.RecordMethodOutcome(
                    winSummary.ProcessName,
                    winSummary.WindowClass,
                    element.Role,
                    ExecutionMethods.UiaInvoke,
                    invoked,
                    invSw.ElapsedMilliseconds);
            }
            if (invoked)
            {
                TrackActionAttempt(found.Target.Hwnd, targetKey, winSummary, element.Role, ExecutionMethods.UiaInvoke, hasWinKey);
                return TextResult(new
                {
                    clicked = new
                    {
                        target = query,
                        controlType = controlType ?? element.Role,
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
        }

        return InputGuard.RunSerialized(() =>
        {
            _ensureUserIdle(force);
            var tempSession = new SnapshotSession
            {
                SnapshotId = "target",
                CreatedAtUtc = DateTime.UtcNow,
                Hwnd = found.Target.Hwnd,
                WindowTitle = found.Target.Title,
                DpiScale = found.Target.DpiScale,
                Truncated = false,
                OcrStatus = OcrProvider.StatusOff,
                OrderedElements = found.Matches,
                Elements = new Dictionary<string, SnapshotElement>(StringComparer.OrdinalIgnoreCase) { [element.Id] = element },
                UiaNodes = found.UiaNodes,
            };
            EnsureInputAllowed(tempSession);
            EnsureTargetFocused(tempSession, autoRefocus);
            _pulseOverlay();

            IconMatcher.GrayImage? beforePatch = verifyVisualChange
                ? _capturePatch(element.CenterX, element.CenterY, verifyRadius)
                : null;

            var clickSw = Stopwatch.StartNew();
            try
            {
                int holdMs = Math.Clamp(GetInt(args, "holdMs", RuntimeSettings.Current.DefaultClickHoldMs), 0, 500);
                _clickMouseWithHold(element.CenterX, element.CenterY, button, doubleClick ? 2 : 1, holdMs);
                _markAgentInput();
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
            clickSw.Stop();

            string physMethod = element.IsOcr ? ExecutionMethods.OcrFallback : ExecutionMethods.PhysicalClick;
            object? visualCheck = null;
            if (verifyVisualChange && beforePatch is not null)
            {
                _sleepMs(verifyDelayMs);
                IconMatcher.GrayImage afterPatch = _capturePatch(element.CenterX, element.CenterY, verifyRadius);
                LocalRectCheckResult localOutcome = StrategyCache.EvaluateLocalRectOutcome(beforePatch, afterPatch);
                if (hasWinKey)
                {
                    _snapshotEngine.StrategyCache.RecordMethodOutcome(
                        winSummary.ProcessName,
                        winSummary.WindowClass,
                        element.Role,
                        physMethod,
                        localOutcome.Changed,
                        clickSw.ElapsedMilliseconds);
                }
                visualCheck = new
                {
                    changed = localOutcome.Changed,
                    changedRatio = localOutcome.ChangedRatio,
                    meanAbsDiff = localOutcome.MeanAbsDiff,
                    isStable = localOutcome.IsStable,
                    radius = verifyRadius,
                    delayMs = verifyDelayMs,
                };
            }
            TrackActionAttempt(found.Target.Hwnd, targetKey, winSummary, element.Role, physMethod, hasWinKey);

            return TextResult(new
            {
                clicked = new
                {
                    target = query,
                    controlType = controlType ?? element.Role,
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

    private ForegroundWindowSummary SafeGetWindowSummary(long hwnd)
    {
        try
        {
            return _getWindowSummary(hwnd);
        }
        catch
        {
            return new ForegroundWindowSummary(hwnd, string.Empty, string.Empty, string.Empty);
        }
    }

    private void RecordImplicitRetryIfRepeated(long hwnd, string targetKey, bool hasWinKey)
    {
        if (!hasWinKey) return;
        long nowMs = Environment.TickCount64;
        ActionAttemptRecord? prev;
        lock (_attemptLock)
        {
            prev = _lastActionAttempt;
        }
        if (prev is not null &&
            prev.Hwnd == hwnd &&
            string.Equals(prev.TargetKey, targetKey, StringComparison.OrdinalIgnoreCase) &&
            (nowMs - prev.TimestampMs) is >= 0 and <= ImplicitRetryWindowMs)
        {
            _snapshotEngine.StrategyCache.RecordImplicitRetry(
                prev.ProcessName,
                prev.WindowClass,
                prev.ControlType,
                prev.Method,
                nowMs - prev.TimestampMs);
        }
    }

    private void TrackActionAttempt(
        long hwnd,
        string targetKey,
        ForegroundWindowSummary winSummary,
        string controlType,
        string method,
        bool hasWinKey)
    {
        if (!hasWinKey) return;
        lock (_attemptLock)
        {
            _lastActionAttempt = new ActionAttemptRecord(
                hwnd,
                targetKey,
                winSummary.ProcessName,
                winSummary.WindowClass,
                controlType,
                method,
                Environment.TickCount64);
        }
    }

    private void EnsureExpectedWindow(string? expectedWindow)
    {
        if (string.IsNullOrWhiteSpace(expectedWindow)) return;
        string needle = expectedWindow.Trim();
        long fgHwnd = _getForegroundWindow();
        if (fgHwnd == 0)
        {
            throw new SnapshotException(
                SnapshotErrorCodes.DesktopUnavailable,
                $"{SnapshotErrorCodes.DesktopUnavailable}: 当前没有前台窗口（期望匹配 \"{needle}\"）。");
        }

        ForegroundWindowSummary fg = SafeGetWindowSummary(fgHwnd);
        bool titleHit = !string.IsNullOrEmpty(fg.Title) && fg.Title.Contains(needle, StringComparison.OrdinalIgnoreCase);
        bool procHit = !string.IsNullOrEmpty(fg.ProcessName) && fg.ProcessName.Contains(needle, StringComparison.OrdinalIgnoreCase);
        if (!titleHit && !procHit)
        {
            throw new SnapshotException(
                SnapshotErrorCodes.FocusChanged,
                $"{SnapshotErrorCodes.FocusChanged}: 前台窗口已漂移（期望匹配 \"{needle}\"，当前 title=\"{fg.Title}\" process=\"{fg.ProcessName}\" hwnd=0x{fgHwnd:X8}），已中止步骤。",
                fgHwnd,
                fg.ProcessName);
        }
    }

    private object BuildFailureSnapshot()
    {
        long fgHwnd = 0;
        ForegroundWindowSummary fg = new(0, string.Empty, string.Empty, string.Empty);
        try
        {
            fgHwnd = _getForegroundWindow();
            if (fgHwnd != 0) fg = SafeGetWindowSummary(fgHwnd);
        }
        catch { }

        string? snapshotDiff = null;
        string? snapshotStatus = null;
        if (fgHwnd != 0)
        {
            try
            {
                bool hasPrev = _snapshotEngine.LastSession is not null;
                SnapshotResult snap = _snapshotEngine.GetSnapshotResult(new SnapshotOptions
                {
                    WindowHandle = fgHwnd,
                    MaxElements = 25,
                    MaxDepth = 6,
                    TimeoutMs = 400,
                    OcrMode = "off",
                    DiffFromLast = hasPrev,
                });
                snapshotStatus = snap.Status;
                snapshotDiff = snap.Text.Length > 2000 ? snap.Text[..2000] + "\n... [truncated]" : snap.Text;
            }
            catch (Exception ex)
            {
                snapshotStatus = "unavailable";
                snapshotDiff = ex.Message;
            }
        }

        return new
        {
            foreground = new
            {
                hwnd = fgHwnd,
                title = fg.Title,
                processName = fg.ProcessName,
                windowClass = fg.WindowClass,
            },
            snapshotStatus,
            snapshotDiff,
        };
    }

    private object HandleTypeIntoElement(JsonObject args, bool attachFailureSnapshot = true)
    {
        string elementId = RequireElementId(args);
        string? snapshotId = GetString(args, "snapshotId");
        JsonNode? textNode = args["text"] ?? throw new ArgumentException("缺少 text 参数");
        string text = textNode.GetValue<string>();
        bool clearFirst = GetBool(args, "clearFirst", false);
        bool submit = GetBool(args, "submit", false);
        bool autoRefocus = GetBool(args, "autoRefocus", false);
        bool preferBackground = GetBool(args, "preferBackground", true);
        bool force = GetBool(args, "force", false);
        string mode = NativeInput.NormalizeTypeMode(GetString(args, "mode") ?? "unicode");
        int settleMs = GetInt(args, "settleMs", 60);

        var (element, session) = ResolveElementWithFailureSnapshot(elementId, snapshotId, attachFailureSnapshot);
        ForegroundWindowSummary winSummary = SafeGetWindowSummary(session.Hwnd);
        bool hasWinKey = !string.IsNullOrWhiteSpace(winSummary.ProcessName) || !string.IsNullOrWhiteSpace(winSummary.WindowClass);
        string targetKey = $"type:{element.Id}";
        RecordImplicitRetryIfRepeated(session.Hwnd, targetKey, hasWinKey);

        bool uiaValueDemoted = hasWinKey &&
            _snapshotEngine.StrategyCache.IsMethodDemoted(winSummary.ProcessName, winSummary.WindowClass, element.Role, ExecutionMethods.UiaValue);

        if (preferBackground && !element.IsOcr && !uiaValueDemoted &&
            session.UiaNodes.TryGetValue(element.Id, out IUiaNode? uiaNode) &&
            (!submit || uiaNode.CanBackgroundSubmit))
        {
            var valSw = Stopwatch.StartNew();
            bool valueOk = uiaNode.TryBackgroundSetValue(text) && (!submit || uiaNode.TryBackgroundSubmit());
            valSw.Stop();
            if (hasWinKey)
            {
                _snapshotEngine.StrategyCache.RecordMethodOutcome(
                    winSummary.ProcessName,
                    winSummary.WindowClass,
                    element.Role,
                    ExecutionMethods.UiaValue,
                    valueOk,
                    valSw.ElapsedMilliseconds);
            }
            if (valueOk)
            {
                TrackActionAttempt(session.Hwnd, targetKey, winSummary, element.Role, ExecutionMethods.UiaValue, hasWinKey);
                return TextResult(new
                {
                    typed = new
                    {
                        elementId = element.Id,
                        snapshotId = session.SnapshotId,
                        textLength = text.Length,
                        mode = submit ? "uia_value_pattern+post_enter" : "uia_value_pattern",
                        clearFirst = true,
                        submit,
                    },
                    executionMode = "uia_background",
                    role = element.Role,
                    name = element.Name,
                    x = element.CenterX,
                    y = element.CenterY,
                });
            }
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

            string fallbackMethod = element.IsOcr ? ExecutionMethods.OcrFallback : ExecutionMethods.PhysicalClick;
            TrackActionAttempt(session.Hwnd, targetKey, winSummary, element.Role, fallbackMethod, hasWinKey);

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
        object payload = ex.FailureSnapshot is not null
            ? new
            {
                error = true,
                code = ex.Code,
                message = ex.Message,
                hwnd = ex.Hwnd,
                processName = ex.ProcessName,
                failureSnapshot = ex.FailureSnapshot,
            }
            : new
            {
                error = true,
                code = ex.Code,
                message = ex.Message,
                hwnd = ex.Hwnd,
                processName = ex.ProcessName,
            };

        string contentText = ex.FailureSnapshot is not null
            ? JsonSerializer.Serialize(payload, JsonOpts)
            : ex.Message;

        return new
        {
            isError = true,
            code = ex.Code,
            hwnd = ex.Hwnd,
            processName = ex.ProcessName,
            content = new object[]
            {
                new { type = "text", text = contentText }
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
        int holdMs = Math.Clamp(GetInt(args, "holdMs", RuntimeSettings.Current.DefaultClickHoldMs), 0, 500);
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
        string? rawPasteMode = GetString(args, "pasteMode");
        string pasteMode = NativeInput.NormalizePasteMode(rawPasteMode);
        int settleMs = GetInt(args, "settleMs", 60);

        bool useClipboard = pasteMode switch
        {
            "clipboard" => true,
            "auto" => NativeInput.ShouldAutoPaste(text),
            _ => string.Equals(mode, "clipboard", StringComparison.Ordinal),
        };

        if (useClipboard && (rawPasteMode is not null || _clipboardAccessor is not null))
        {
            NativeInput.TypeTextResult res = NativeInput.PasteTextAtomically(
                text,
                _clipboardAccessor ?? NativeInput.DefaultClipboard,
                () => _pressHotkey(["ctrl", "v"]),
                t => _typeText(t, delayMs),
                _sleepMs,
                _postPasteDelayMs,
                settleMs,
                runOnSta: _clipboardAccessor is null);
            _markAgentInput();
            return TextResult(new
            {
                typedLength = text.Length,
                mode = res.EffectiveMode,
                pasteMode,
                usedClipboard = res.UsedClipboard,
                clipboardPreserved = res.ClipboardPreserved,
            });
        }

        _typeTextWithMode(text, mode, delayMs, settleMs);
        _markAgentInput();
        return TextResult(new { typedLength = text.Length, mode, pasteMode });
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

        using var emergencyStop = _isMockedInput || !RuntimeSettings.Current.DoubleEscStopEnabled ? null : new EmergencyStopScope();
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
        string? topExpectedWindow = GetString(args, "expectedWindow");
        JsonObject? snapshotOpts = null;
        if (args["snapshotOptions"] is JsonNode snapNode)
        {
            snapshotOpts = snapNode as JsonObject
                ?? throw new ArgumentException("snapshotOptions 必须是对象");
            ValidateToolArguments("get_screen_snapshot", snapshotOpts);
        }

        // Phase 1: pre-validate every step before executing step 0
        var parsedSteps = new List<(string Action, JsonObject Args, string? ExpectedWindow)>(stepsArr.Count);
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

            string? stepExpectedWindow = GetString(stepObj, "expectedWindow");
            var stepArgs = new JsonObject();
            foreach (var kv in stepObj)
            {
                if (string.Equals(kv.Key, "action", StringComparison.Ordinal)) continue;
                if (string.Equals(kv.Key, "expectedWindow", StringComparison.Ordinal)) continue;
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

            parsedSteps.Add((action, stepArgs, stepExpectedWindow));
        }

        // Phase 2: execute sequentially inside InputGuard (already held by HandleToolCallScheduled)
        var stepResults = new List<object>(parsedSteps.Count);
        int completedSteps = 0;
        int? failedIndex = null;
        using var emergencyStop = _isMockedInput || !RuntimeSettings.Current.DoubleEscStopEnabled ? null : new EmergencyStopScope();

        for (int i = 0; i < parsedSteps.Count; i++)
        {
            var (action, stepArgs, stepExpectedWindow) = parsedSteps[i];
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
                if (InputInjectingStepActions.Contains(action))
                {
                    string? effectiveExpected = !string.IsNullOrWhiteSpace(stepExpectedWindow)
                        ? stepExpectedWindow
                        : topExpectedWindow;
                    EnsureExpectedWindow(effectiveExpected);
                }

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
                    candidates = ex.Candidates,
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
        object? failureSnapshot = null;
        if (allOk && includeSnapshotAfter)
        {
            JsonObject afterOpts = snapshotOpts is not null
                ? (JsonObject)snapshotOpts.DeepClone()
                : new JsonObject();
            if (!afterOpts.ContainsKey("diffFromLast") &&
                !afterOpts.ContainsKey("diffMode") &&
                _snapshotEngine.LastSession is not null)
            {
                afterOpts["diffFromLast"] = true;
            }
            object snapOut = HandleScreenSnapshot(afterOpts);
            snapshotText = ExtractStepText(snapOut);
        }
        else if (!allOk)
        {
            failureSnapshot = BuildFailureSnapshot();
        }

        var summary = new
        {
            ok = allOk,
            totalSteps = parsedSteps.Count,
            completedSteps,
            failedIndex,
            steps = stepResults,
            failureSnapshot,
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
        "click_element" => HandleClickElement(stepArgs, attachFailureSnapshot: false),
        "click_target" => HandleClickTarget(stepArgs),
        "type_into_element" => HandleTypeIntoElement(stepArgs, attachFailureSnapshot: false),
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
            case "click_target":
                if (string.IsNullOrWhiteSpace(GetString(stepArgs, "target")) &&
                    string.IsNullOrWhiteSpace(GetString(stepArgs, "name")) &&
                    string.IsNullOrWhiteSpace(GetString(stepArgs, "text")) &&
                    string.IsNullOrWhiteSpace(GetString(stepArgs, "controlType")))
                {
                    throw new ArgumentException("click_target 至少需要 target、name、text 或 controlType 之一");
                }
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

    private static object Annot(bool readOnly, bool destructive, bool idempotent) => new
    {
        readOnlyHint = readOnly,
        destructiveHint = destructive,
        idempotentHint = idempotent,
    };

    internal static object[] GetToolDefinitions() =>
    [
        new
        {
            name = "get_screen_info",
            description = "Screen bounds & cursor (px).",
            annotations = Annot(true, false, true),
            inputSchema = new { type = "object", properties = new { } }
        },
        new
        {
            name = "get_screen_snapshot",
            description = "UIA+OCR text snapshot (short IDs, 0 img tok).",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    windowHandle = new { type = new[] { "integer", "string" } },
                    windowTitle = new { type = "string" },
                    maxElements = new { type = "integer" },
                    maxOcrElements = new { type = "integer" },
                    maxDepth = new { type = "integer" },
                    timeoutMs = new { type = "integer" },
                    ocrMode = new { type = "string", @enum = new[] { "auto", "force", "off" } },
                    minUiaNodes = new { type = "integer" },
                    cacheMode = new { type = "string", @enum = new[] { "auto", "skip_if_unchanged", "force_refresh" } },
                    diffMode = new { type = "string", @enum = new[] { "full", "diff" } },
                    diffFromLast = new { type = "boolean" },
                    rootWebAreaOnly = new { type = "boolean" },
                    skipIfUnchanged = new { type = "boolean" },
                    forceRefresh = new { type = "boolean" },
                    region = new
                    {
                        type = "object",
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
            description = "L3 screenshot; prefer region/aroundElementId.",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    aroundElementId = new { type = "string" },
                    snapshotId = new { type = "string" },
                    padding = new { type = "integer" },
                    displayIndex = new { type = "integer" },
                    allMonitors = new { type = "boolean" },
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    width = new { type = "integer" },
                    height = new { type = "integer" },
                    region = new
                    {
                        type = "object",
                        properties = new
                        {
                            x = new { type = "integer" },
                            y = new { type = "integer" },
                            width = new { type = "integer" },
                            height = new { type = "integer" }
                        },
                        required = new[] { "x", "y", "width", "height" }
                    },
                    windowHandle = new { type = new[] { "integer", "string" } },
                    maxWidth = new { type = "integer" },
                    format = new { type = "string", @enum = new[] { "jpeg", "png" } },
                    quality = new { type = "integer" },
                    includeCursor = new { type = "boolean" },
                    savePath = new { type = "string" }
                }
            }
        },
        new
        {
            name = "find_icon",
            description = "Grayscale icon match.",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    iconName = new { type = "string", @enum = IconMatcher.BuiltInIcons },
                    templatePath = new { type = "string" },
                    displayIndex = new { type = "integer" },
                    windowHandle = new { type = new[] { "integer", "string" } },
                    region = new
                    {
                        type = "object",
                        properties = new
                        {
                            x = new { type = "integer" },
                            y = new { type = "integer" },
                            width = new { type = "integer" },
                            height = new { type = "integer" }
                        },
                        required = new[] { "x", "y", "width", "height" }
                    },
                    threshold = new { type = "number" },
                    maxResults = new { type = "integer" },
                    scales = new { type = "array", items = new { type = "number" } },
                    allowInverted = new { type = "boolean" }
                }
            }
        },
        new
        {
            name = "mouse_move",
            description = "Move cursor (x,y).",
            annotations = Annot(false, false, true),
            inputSchema = new
            {
                type = "object",
                required = new[] { "x", "y" },
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" } }
                }
            }
        },
        new
        {
            name = "mouse_click",
            description = "Click (x,y).",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                required = new[] { "x", "y" },
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    button = new { type = "string", @enum = new[] { "left", "right", "middle" } },
                    clicks = new { type = "integer" },
                    holdMs = new { type = "integer" },
                    verifyVisualChange = new { type = "boolean" },
                    verifyDelayMs = new { type = "integer" },
                    verifyRadius = new { type = "integer" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" } }
                }
            }
        },
        new
        {
            name = "mouse_drag",
            description = "Drag start->end.",
            annotations = Annot(false, true, false),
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
                    requireForegroundHwnd = new { type = new[] { "integer", "string" } }
                }
            }
        },
        new
        {
            name = "mouse_scroll",
            description = "Scroll wheel (deltaY>0 up).",
            annotations = Annot(false, false, false),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    deltaY = new { type = "integer" },
                    deltaX = new { type = "integer" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" } }
                }
            }
        },
        new
        {
            name = "type_text",
            description = "Type text.",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                required = new[] { "text" },
                properties = new
                {
                    text = new { type = "string" },
                    mode = new { type = "string", @enum = new[] { "unicode", "scancode", "clipboard" } },
                    pasteMode = new { type = "string", @enum = new[] { "typing", "clipboard", "auto" } },
                    delayMs = new { type = "integer" },
                    settleMs = new { type = "integer" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" } }
                }
            }
        },
        new
        {
            name = "key_press",
            description = "Send key/hotkey.",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    key = new { type = "string" },
                    keys = new { type = "array", items = new { type = "string" } },
                    useScancode = new { type = "boolean" },
                    requireForegroundHwnd = new { type = new[] { "integer", "string" } }
                }
            }
        },
        new
        {
            name = "click_element",
            description = "Click elementId.",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                required = new[] { "elementId" },
                properties = new
                {
                    elementId = new { type = "string" },
                    snapshotId = new { type = "string" },
                    button = new { type = "string", @enum = new[] { "left", "right", "middle" } },
                    doubleClick = new { type = "boolean" },
                    holdMs = new { type = "integer" },
                    autoRefocus = new { type = "boolean" },
                    preferBackground = new { type = "boolean" },
                    force = new { type = "boolean" },
                    verifyVisualChange = new { type = "boolean" },
                    verifyDelayMs = new { type = "integer" },
                    verifyRadius = new { type = "integer" }
                }
            }
        },
        new
        {
            name = "type_into_element",
            description = "Type into elementId.",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                required = new[] { "elementId", "text" },
                properties = new
                {
                    elementId = new { type = "string" },
                    snapshotId = new { type = "string" },
                    text = new { type = "string" },
                    mode = new { type = "string", @enum = new[] { "unicode", "scancode", "clipboard" } },
                    settleMs = new { type = "integer" },
                    clearFirst = new { type = "boolean" },
                    submit = new { type = "boolean" },
                    autoRefocus = new { type = "boolean" },
                    preferBackground = new { type = "boolean" },
                    force = new { type = "boolean" }
                }
            }
        },
        new
        {
            name = "list_windows",
            description = "List visible windows.",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    includeEmptyTitle = new { type = "boolean" },
                    includeMinimized = new { type = "boolean" },
                    titleContains = new { type = "string" }
                }
            }
        },
        new
        {
            name = "focus_window",
            description = "Focus window.",
            annotations = Annot(false, false, true),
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
            description = "UIA tree.",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    hwnd = new { type = "integer" },
                    titleContains = new { type = "string" },
                    maxDepth = new { type = "integer" },
                    maxNodes = new { type = "integer" }
                }
            }
        },
        new
        {
            name = "wait_ms",
            description = "Sleep 10-30000ms.",
            annotations = Annot(true, false, true),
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
            description = "Wait for UI/visual change.",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    windowTitleContains = new { type = "string" },
                    foregroundTitleContains = new { type = "string" },
                    elementNameContains = new { type = "string" },
                    elementRole = new { type = "string" },
                    windowHandle = new { type = new[] { "integer", "string" } },
                    windowTitle = new { type = "string" },
                    state = new { type = "string", @enum = new[] { "appeared", "disappeared" } },
                    visualStableMs = new { type = "integer" },
                    regionChanged = new { type = "boolean" },
                    region = new
                    {
                        type = "object",
                        properties = new
                        {
                            x = new { type = "integer" },
                            y = new { type = "integer" },
                            width = new { type = "integer" },
                            height = new { type = "integer" }
                        },
                        required = new[] { "x", "y", "width", "height" }
                    },
                    timeoutMs = new { type = "integer" },
                    pollIntervalMs = new { type = "integer" }
                }
            }
        },
        new
        {
            name = "annotate_screen",
            description = "Click-through overlay marks.",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    clear = new { type = "boolean" },
                    durationMs = new { type = "integer" },
                    elementId = new { type = "string" },
                    snapshotId = new { type = "string" },
                    shape = new { type = "string", @enum = new[] { "box", "circle", "reticle" } },
                    label = new { type = "string" },
                    color = new { type = "string" },
                    annotations = new
                    {
                        type = "array",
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
            description = "Run 1-25 GUI steps.",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                required = new[] { "steps" },
                properties = new
                {
                    steps = new
                    {
                        type = "array",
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
                                        "click_target",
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
                                expectedWindow = new { type = "string" },
                                target = new { type = "string" },
                                name = new { type = "string" },
                                controlType = new { type = "string" },
                                preferBackground = new { type = "boolean" },
                                hwnd = new { type = "integer" },
                                titleContains = new { type = "string" },
                                elementId = new { type = "string" },
                                snapshotId = new { type = "string" },
                                button = new { type = "string", @enum = new[] { "left", "right", "middle" }, description = "mouse_drag" },
                                doubleClick = new { type = "boolean" },
                                holdMs = new { type = "integer" },
                                autoRefocus = new { type = "boolean" },
                                verifyVisualChange = new { type = "boolean" },
                                x = new { type = "integer" },
                                y = new { type = "integer" },
                                startX = new { type = "integer" },
                                startY = new { type = "integer" },
                                endX = new { type = "integer" },
                                endY = new { type = "integer" },
                                steps = new { type = "integer" },
                                deltaX = new { type = "integer" },
                                deltaY = new { type = "integer" },
                                text = new { type = "string" },
                                mode = new { type = "string", @enum = new[] { "unicode", "scancode", "clipboard" } },
                                clearFirst = new { type = "boolean" },
                                submit = new { type = "boolean" },
                                key = new { type = "string" },
                                keys = new { type = "array", items = new { type = "string" } },
                                milliseconds = new { type = "integer" },
                                windowTitleContains = new { type = "string" },
                                foregroundTitleContains = new { type = "string" },
                                elementNameContains = new { type = "string" },
                                elementRole = new { type = "string" },
                                windowHandle = new { type = new[] { "integer", "string" } },
                                windowTitle = new { type = "string" },
                                state = new { type = "string", @enum = new[] { "appeared", "disappeared" } },
                                timeoutMs = new { type = "integer" },
                                pollIntervalMs = new { type = "integer" }
                            }
                        }
                    },
                    expectedWindow = new { type = "string" },
                    stopOnError = new { type = "boolean" },
                    includeSnapshotAfter = new { type = "boolean" },
                    snapshotOptions = new { type = "object" }
                }
            }
        }
    ];
}
