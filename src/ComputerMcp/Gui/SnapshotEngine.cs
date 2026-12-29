// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using ComputerMcp.Core;
using static ComputerMcp.Gui.Win32Native;

namespace ComputerMcp.Gui;

public static class SnapshotErrorCodes
{
    public const string StaleSnapshot = "ERR_STALE_SNAPSHOT";
    public const string ElementNotFound = "ERR_ELEMENT_NOT_FOUND";
    public const string AmbiguousTarget = "ERR_AMBIGUOUS_TARGET";
    public const string FocusChanged = "ERR_FOCUS_CHANGED";
    public const string DesktopUnavailable = "ERR_DESKTOP_UNAVAILABLE";
    public const string ElevatedWindow = "ERR_ELEVATED_WINDOW";
    public const string UserControl = "ERR_USER_CONTROL";
    public const string UserAborted = "ERR_USER_ABORTED";
    public const string PrivacyBlocked = "ERR_PRIVACY_BLOCKED";
}

public sealed class SnapshotException : Exception
{
    public string Code { get; }
    public long? Hwnd { get; }
    public string? ProcessName { get; }
    public IReadOnlyList<object>? Candidates { get; }
    public object? FailureSnapshot { get; }

    public SnapshotException(
        string code,
        string message,
        long? hwnd = null,
        string? processName = null,
        IReadOnlyList<object>? candidates = null,
        object? failureSnapshot = null)
        : base(message)
    {
        Code = code;
        Hwnd = hwnd;
        ProcessName = processName;
        Candidates = candidates;
        FailureSnapshot = failureSnapshot;
    }
}

internal sealed record TargetElementMatchResult(
    TargetWindowInfo Target,
    IReadOnlyList<SnapshotElement> Matches,
    Dictionary<string, IUiaNode> UiaNodes);

public sealed record SnapshotElement(
    string Id,
    string Role,
    string Name,
    string Value,
    int X,
    int Y,
    int Width,
    int Height,
    int CenterX,
    int CenterY,
    bool IsInteractive,
    int Depth,
    bool IsOcr = false)
{
    internal static SnapshotElement CreateUia(
        string id,
        string role,
        string name,
        string value,
        int x,
        int y,
        int width,
        int height,
        bool interactive,
        int depth) =>
        new(id, role, name, value, x, y, width, height, x + width / 2, y + height / 2, interactive, depth, false);

    internal static SnapshotElement CreateOcr(string id, OcrTextItem item) =>
        new(
            id,
            "OcrText",
            item.Text,
            string.Empty,
            item.X,
            item.Y,
            item.Width,
            item.Height,
            item.CenterX,
            item.CenterY,
            false,
            0,
            true);
}

public sealed record SnapshotResult(
    string Text,
    string SnapshotId,
    string Status,
    string Tier,
    string DecisionPath,
    string? Hint = null);

public sealed class SnapshotSession
{
    public required string SnapshotId { get; init; }
    public required DateTime CreatedAtUtc { get; init; }
    public required long Hwnd { get; init; }
    public required string WindowTitle { get; init; }
    public required double DpiScale { get; init; }
    public required bool Truncated { get; init; }
    public required string OcrStatus { get; init; }
    public string OcrTrigger { get; init; } = "skipped";
    public string Tier { get; init; } = "L1_UIA";
    public string DecisionPath { get; init; } = "L1_UIA";
    public string Status { get; init; } = "ok";
    public ulong? VisualHash { get; init; }
    public string? UiaDigest { get; init; }
    public required IReadOnlyList<SnapshotElement> OrderedElements { get; init; }
    public required Dictionary<string, SnapshotElement> Elements { get; init; }
    internal Dictionary<string, IUiaNode> UiaNodes { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public int UiaCount => OrderedElements.Count(e => !e.IsOcr);
    public int OcrCount => OrderedElements.Count(e => e.IsOcr);
}

public sealed class SnapshotOptions
{
    public long? WindowHandle { get; init; }
    public string? WindowTitle { get; init; }
    public int MaxElements { get; init; } = 300;
    public int MaxOcrElements { get; init; } = 120;
    public int MaxDepth { get; init; } = 15;
    public int TimeoutMs { get; init; } = 2500;
    public string OcrMode { get; init; } = "auto";
    public int MinUiaNodes { get; init; } = 8;
    public bool DiffFromLast { get; init; }
    public bool RootWebAreaOnly { get; init; }
    public bool SkipIfUnchanged { get; init; }
    public bool ForceRefresh { get; init; }
    public Rectangle? OcrRegion { get; init; }

    internal SnapshotOptions Normalize() => new()
    {
        WindowHandle = WindowHandle,
        WindowTitle = WindowTitle,
        MaxElements = Math.Clamp(MaxElements, 1, 2000),
        MaxOcrElements = Math.Clamp(MaxOcrElements, 0, 1000),
        MaxDepth = Math.Clamp(MaxDepth, 1, 25),
        TimeoutMs = Math.Clamp(TimeoutMs, 200, 10000),
        OcrMode = NormalizeOcrMode(OcrMode),
        MinUiaNodes = Math.Clamp(MinUiaNodes, 0, 2000),
        DiffFromLast = DiffFromLast,
        RootWebAreaOnly = RootWebAreaOnly,
        SkipIfUnchanged = SkipIfUnchanged,
        ForceRefresh = ForceRefresh,
        OcrRegion = OcrRegion,
    };

    internal static string NormalizeOcrMode(string? mode) =>
        (mode ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "force" or "always" => "force",
            "off" => "off",
            _ => "auto",
        };
}

internal sealed record TargetWindowInfo(long Hwnd, string Title, double DpiScale, Rectangle ClientBounds);

internal interface IWindowResolver
{
    TargetWindowInfo Resolve(SnapshotOptions options);
}

internal interface IUiaNode
{
    string Name { get; }
    string Role { get; }
    string Value { get; }
    bool IsOffscreen { get; }
    bool IsKeyboardFocusable { get; }
    double RectX { get; }
    double RectY { get; }
    double RectWidth { get; }
    double RectHeight { get; }
    IEnumerable<IUiaNode> GetChildren();
    bool TryBackgroundInvoke(out string patternUsed) { patternUsed = string.Empty; return false; }
    bool TryBackgroundSetValue(string text) => false;
    bool CanBackgroundSubmit => false;
    bool TryBackgroundSubmit() => false;
}

internal interface IUiaTreeReader
{
    IUiaNode GetRoot(long hwnd);
}

/// <summary>
/// Text-first Tier 1 snapshot engine: UIA traversal with hard budgets, optional WinRT OCR fusion,
/// compact text formatting, snapshot session caching and incremental diff output.
/// </summary>
public sealed class SnapshotEngine
{
    private static readonly TimeSpan DiffMaxAge = TimeSpan.FromMinutes(5);

    private static readonly HashSet<string> InteractiveRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Button", "Edit", "ComboBox", "CheckBox", "RadioButton", "ListItem", "MenuItem",
        "TabItem", "Hyperlink", "Slider", "Spinner", "TreeItem", "DataItem", "SplitButton",
        "ScrollBar", "Thumb",
    };

    private static readonly HashSet<string> ContainerRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Window", "Pane", "ToolBar", "Document", "Group", "TitleBar", "MenuBar",
        "StatusBar", "Custom", "List", "Tree", "Table", "Header",
    };

    private readonly IUiaTreeReader _uiaReader;
    private readonly IOcrProvider _ocrProvider;
    private readonly IWindowResolver _windowResolver;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<long> _monotonicMs;
    private readonly StrategyCache _strategyCache;
    private readonly Func<Rectangle, ulong?>? _dhashProvider;
    private long _snapshotCounter;

    public SnapshotSession? LastSession { get; private set; }
    public StrategyCache StrategyCache => _strategyCache;

    public SnapshotEngine()
        : this(new StrategyCache())
    {
    }

    public SnapshotEngine(StrategyCache? strategyCache)
        : this(
            new AutomationUiaTreeReader(),
            new OcrProvider(),
            new Win32WindowResolver(),
            null,
            null,
            strategyCache ?? new StrategyCache(),
            DefaultDHashProvider)
    {
    }

    internal SnapshotEngine(
        IUiaTreeReader uiaReader,
        IOcrProvider ocrProvider,
        IWindowResolver windowResolver,
        Func<DateTime>? utcNow = null,
        Func<long>? monotonicMs = null,
        StrategyCache? strategyCache = null,
        Func<Rectangle, ulong?>? dhashProvider = null)
    {
        _uiaReader = uiaReader ?? throw new ArgumentNullException(nameof(uiaReader));
        _ocrProvider = ocrProvider ?? throw new ArgumentNullException(nameof(ocrProvider));
        _windowResolver = windowResolver ?? throw new ArgumentNullException(nameof(windowResolver));
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _monotonicMs = monotonicMs ?? DefaultMonotonicMs;
        _strategyCache = strategyCache ?? new StrategyCache();
        _dhashProvider = dhashProvider;
    }

    private static ulong? DefaultDHashProvider(Rectangle bounds) =>
        ScreenCapture.TryComputeRegionDHash(bounds);

    public string GetSnapshot(SnapshotOptions? options = null) => GetSnapshotResult(options).Text;

    public SnapshotResult GetSnapshotResult(SnapshotOptions? options = null)
    {
        SnapshotOptions opts = (options ?? new SnapshotOptions()).Normalize();
        SnapshotSession? previous = LastSession;
        TargetWindowInfo target = _windowResolver.Resolve(opts);
        string? procName = null;
        IReadOnlyList<string> privacyBlocklist = RuntimeSettings.Current.PrivacyWindowBlocklist;
        if (privacyBlocklist.Count > 0)
        {
            if (target.Hwnd != 0 && OperatingSystem.IsWindows())
            {
                try { procName = WindowTools.GetWindowElevationInfo(target.Hwnd).ProcessName; } catch { }
            }

            if (PrivacyWindowGuard.Matches(target.Title, procName, privacyBlocklist, out string? matchedRule))
            {
                throw new SnapshotException(
                    SnapshotErrorCodes.PrivacyBlocked,
                    $"{SnapshotErrorCodes.PrivacyBlocked}: 目标窗口命中隐私屏蔽规则 '{matchedRule}'，已拒绝采集。",
                    target.Hwnd,
                    procName);
            }
        }

        DateTime now = _utcNow();
        long startMs = _monotonicMs();

        var pathSteps = new List<string>(4);
        ulong? currentDHash = null;
        if (_dhashProvider is not null && !target.ClientBounds.IsEmpty)
        {
            try { currentDHash = _dhashProvider(target.ClientBounds); } catch { currentDHash = null; }
        }

        bool canShortCircuit = opts.SkipIfUnchanged &&
                               !opts.ForceRefresh &&
                               previous is not null &&
                               previous.Hwnd == target.Hwnd &&
                               now - previous.CreatedAtUtc <= DiffMaxAge;

        if (canShortCircuit &&
            currentDHash.HasValue &&
            previous!.VisualHash.HasValue &&
            ScreenCapture.HammingDistance(currentDHash.Value, previous.VisualHash.Value) <= 3)
        {
            return BuildUnchangedResult(previous);
        }

        if (opts.SkipIfUnchanged && !opts.ForceRefresh)
        {
            pathSteps.Add("L0(changed)");
        }
        else if (opts.ForceRefresh)
        {
            pathSteps.Add("L0(force)");
        }

        var uiaElements = new List<SnapshotElement>();
        var uiaNodes = new Dictionary<string, IUiaNode>(StringComparer.OrdinalIgnoreCase);
        bool truncated = false;
        bool uiaFailed = false;
        try
        {
            truncated = CollectUia(target.Hwnd, opts, startMs, uiaElements, uiaNodes);
            pathSteps.Add("L1_UIA");
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or Win32Exception)
        {
            // Fullscreen WM_DISPLAYCHANGE / transient UIA error: degrade gracefully to OCR fallback
            uiaFailed = true;
            pathSteps.Add("L1_UIA(degraded)");
        }

        string uiaDigest = ComputeUiaDigest(uiaElements);
        if (canShortCircuit &&
            (!currentDHash.HasValue || !previous!.VisualHash.HasValue) &&
            !uiaFailed &&
            string.Equals(previous!.UiaDigest, uiaDigest, StringComparison.Ordinal))
        {
            return BuildUnchangedResult(previous);
        }

        string? winClass = null;
        if (target.Hwnd != 0 && OperatingSystem.IsWindows())
        {
            try
            {
                if (procName is null)
                {
                    procName = WindowTools.GetWindowElevationInfo(target.Hwnd).ProcessName;
                }
                winClass = WindowTools.GetWindowClassName(target.Hwnd);
            }
            catch { }
        }

        string? cachedOcrHint = (opts.OcrMode == "auto" && !opts.ForceRefresh && !string.IsNullOrEmpty(procName))
            ? _strategyCache.RecommendOcrMode(procName, winClass)
            : null;

        string ocrStatus;
        string ocrTrigger;
        var ocrElements = new List<SnapshotElement>();
        int meaningfulUiaNodes = CountMeaningfulUiaNodes(uiaElements);
        bool hasExplicitRegion = opts.OcrRegion is Rectangle reqRegion && !reqRegion.IsEmpty;

        if (opts.OcrMode == "off")
        {
            ocrStatus = OcrProvider.StatusOff;
            ocrTrigger = "off";
        }
        else if (opts.OcrMode == "force")
        {
            ocrTrigger = hasExplicitRegion ? "region" : "forced";
            ocrStatus = RunOcrAndMerge(hasExplicitRegion ? opts.OcrRegion!.Value : target.ClientBounds, target.Hwnd, opts.MaxOcrElements, uiaElements, ocrElements, ref truncated);
            pathSteps.Add($"L2_OCR({ocrTrigger})");
        }
        else if (hasExplicitRegion)
        {
            ocrTrigger = "region";
            ocrStatus = RunOcrAndMerge(opts.OcrRegion!.Value, target.Hwnd, opts.MaxOcrElements, uiaElements, ocrElements, ref truncated);
            pathSteps.Add("L2_OCR(region)");
        }
        else if (uiaFailed)
        {
            ocrTrigger = "uia_degraded";
            ocrStatus = RunOcrAndMerge(target.ClientBounds, target.Hwnd, opts.MaxOcrElements, uiaElements, ocrElements, ref truncated);
            pathSteps.Add("L2_OCR(uia_degraded)");
        }
        else if (string.Equals(cachedOcrHint, "force", StringComparison.Ordinal))
        {
            ocrTrigger = "cache_hint";
            ocrStatus = RunOcrAndMerge(target.ClientBounds, target.Hwnd, opts.MaxOcrElements, uiaElements, ocrElements, ref truncated);
            pathSteps.Add("L2_OCR(cache_hint)");
        }
        else if (meaningfulUiaNodes < opts.MinUiaNodes)
        {
            ocrTrigger = "low_uia";
            ocrStatus = RunOcrAndMerge(target.ClientBounds, target.Hwnd, opts.MaxOcrElements, uiaElements, ocrElements, ref truncated);
            pathSteps.Add("L2_OCR(low_uia)");
        }
        else if (truncated && meaningfulUiaNodes < opts.MinUiaNodes * 2)
        {
            ocrTrigger = "truncated_sparse";
            ocrStatus = RunOcrAndMerge(target.ClientBounds, target.Hwnd, opts.MaxOcrElements, uiaElements, ocrElements, ref truncated);
            pathSteps.Add("L2_OCR(truncated_sparse)");
        }
        else if (DetectInteriorUiaVoid(target.ClientBounds, uiaElements))
        {
            ocrTrigger = "void_fallback";
            ocrStatus = RunOcrAndMerge(target.ClientBounds, target.Hwnd, opts.MaxOcrElements, uiaElements, ocrElements, ref truncated);
            pathSteps.Add("L2_OCR(void_fallback)");
        }
        else
        {
            ocrStatus = OcrProvider.StatusSkipped;
            ocrTrigger = "skipped";
        }

        string tier = ocrElements.Count > 0
            ? (uiaElements.Count > 0 ? "L2_UIA_OCR" : "L2_OCR")
            : (ocrTrigger is "forced" or "region" or "low_uia" or "truncated_sparse" or "void_fallback" or "cache_hint" or "uia_degraded" && ocrStatus == OcrProvider.StatusOk
                ? "L2_UIA_OCR"
                : "L1_UIA");

        string decisionPath = string.Join("->", pathSteps);

        var ordered = new List<SnapshotElement>(uiaElements.Count + ocrElements.Count);
        ordered.AddRange(uiaElements);
        ordered.AddRange(ocrElements);

        if (!string.IsNullOrEmpty(procName))
        {
            long elapsedMs = Math.Max(0, _monotonicMs() - startMs);
            _strategyCache.RecordOutcome(procName, winClass, tier, ordered.Count > 0, elapsedMs, ordered.Count);
        }

        var lookup = new Dictionary<string, SnapshotElement>(StringComparer.OrdinalIgnoreCase);
        foreach (SnapshotElement element in ordered)
        {
            lookup[element.Id] = element;
        }

        long sequence = Interlocked.Increment(ref _snapshotCounter);
        string snapshotId = $"snap_{sequence.ToString("D4", CultureInfo.InvariantCulture)}";

        var session = new SnapshotSession
        {
            SnapshotId = snapshotId,
            CreatedAtUtc = now,
            Hwnd = target.Hwnd,
            WindowTitle = target.Title ?? string.Empty,
            DpiScale = target.DpiScale,
            Truncated = truncated,
            OcrStatus = ocrStatus,
            OcrTrigger = ocrTrigger,
            Tier = tier,
            DecisionPath = decisionPath,
            Status = "ok",
            VisualHash = currentDHash,
            UiaDigest = uiaDigest,
            OrderedElements = ordered,
            Elements = lookup,
            UiaNodes = uiaNodes,
        };

        LastSession = session;

        string? hint = null;
        if (meaningfulUiaNodes <= 4 && ocrElements.Count == 0)
        {
            hint = opts.OcrMode == "off"
                ? "UIA 有效节点极少，建议开启 ocrMode=\"auto\"/\"force\" 或指定 region 局部 OCR。"
                : "UIA 与 OCR 节点均极少，可改用 take_screenshot(region=...) 局部视觉兜底。";
        }

        string body;
        if (!opts.DiffFromLast)
        {
            body = FormatFull(session, modeSuffix: null);
        }
        else
        {
            bool canDiff = previous is not null &&
                           previous.Hwnd == session.Hwnd &&
                           now - previous.CreatedAtUtc <= DiffMaxAge;

            body = canDiff
                ? FormatDiff(previous!, session)
                : FormatFull(session, " mode=full_fallback");
        }

        if (hint is not null)
        {
            body = $"{body}\n# hint: {hint}";
        }

        return new SnapshotResult(body, session.SnapshotId, session.Status, session.Tier, session.DecisionPath, hint);
    }

    private static SnapshotResult BuildUnchangedResult(SnapshotSession previous)
    {
        const string hint = "画面与上次无变化；如需强制刷新请传 cacheMode=\"force_refresh\"。";
        string hwndHex = (previous.Hwnd & 0xFFFFFFFFL).ToString("X8", CultureInfo.InvariantCulture);
        string dpiText = previous.DpiScale.ToString("0.##", CultureInfo.InvariantCulture);
        string text = $"# snapshotId={previous.SnapshotId} hwnd=0x{hwndHex} title=\"{Escape(previous.WindowTitle)}\" dpi={dpiText} uia={previous.UiaCount} ocr={previous.OcrCount} truncated={(previous.Truncated ? "true" : "false")} ocrStatus={previous.OcrStatus} tier={previous.Tier} ocrTrigger={previous.OcrTrigger} status=unchanged decisionPath=L0(unchanged)\n# hint: {hint}";
        return new SnapshotResult(text, previous.SnapshotId, "unchanged", previous.Tier, "L0(unchanged)", hint);
    }

    private static string ComputeUiaDigest(IReadOnlyList<SnapshotElement> elements)
    {
        var sb = new StringBuilder(elements.Count * 24);
        sb.Append(elements.Count).Append('|');
        int limit = Math.Min(elements.Count, 120);
        for (int i = 0; i < limit; i++)
        {
            var e = elements[i];
            sb.Append(e.Role).Append(':').Append(e.Name).Append(':').Append(e.Value)
              .Append('@').Append(e.X).Append(',').Append(e.Y).Append(';');
        }
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    public SnapshotElement ResolveElement(string elementId, string? snapshotId = null)
    {
        SnapshotSession? session = LastSession;
        if (session is null)
        {
            throw new SnapshotException(
                SnapshotErrorCodes.StaleSnapshot,
                $"{SnapshotErrorCodes.StaleSnapshot}: 尚未生成快照，请重新调用 get_screen_snapshot。");
        }

        if (!string.IsNullOrWhiteSpace(snapshotId) &&
            !string.Equals(snapshotId.Trim(), session.SnapshotId, StringComparison.Ordinal))
        {
            throw new SnapshotException(
                SnapshotErrorCodes.StaleSnapshot,
                $"{SnapshotErrorCodes.StaleSnapshot}: snapshotId={snapshotId} 与当前会话 {session.SnapshotId} 不匹配，请重新调用 get_screen_snapshot。",
                session.Hwnd);
        }

        string key = (elementId ?? string.Empty).Trim();
        if (key.Length > 0 && key[0] == 'o')
        {
            key = "O" + key[1..];
        }

        if (key.Length == 0 || !session.Elements.TryGetValue(key, out SnapshotElement? element))
        {
            throw new SnapshotException(
                SnapshotErrorCodes.ElementNotFound,
                $"{SnapshotErrorCodes.ElementNotFound}: elementId={elementId} 不存在于当前快照 {session.SnapshotId}，请重新调用 get_screen_snapshot。",
                session.Hwnd);
        }

        return element;
    }

    public static bool TryParseWindowHandle(string? value, out long handle)
    {
        handle = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;
        string text = value.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out handle);
        }

        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out handle);
    }

    internal SnapshotElement? FindElementByCondition(
        long? windowHandle,
        string? windowTitle,
        string nameContains,
        string? roleFilter = null,
        int maxDepth = 12,
        int timeoutMs = 1500)
    {
        var opts = new SnapshotOptions
        {
            WindowHandle = windowHandle,
            WindowTitle = windowTitle,
            MaxElements = 400,
            MaxDepth = Math.Clamp(maxDepth, 1, 20),
            TimeoutMs = Math.Clamp(timeoutMs, 200, 5000),
            OcrMode = "off",
        }.Normalize();

        TargetWindowInfo target;
        try
        {
            target = _windowResolver.Resolve(opts);
        }
        catch
        {
            return null;
        }

        long startMs = _monotonicMs();
        var elements = new List<SnapshotElement>();
        var uiaNodes = new Dictionary<string, IUiaNode>(StringComparer.OrdinalIgnoreCase);
        CollectUia(target.Hwnd, opts, startMs, elements, uiaNodes);

        foreach (SnapshotElement el in elements)
        {
            if (!string.IsNullOrWhiteSpace(roleFilter) &&
                !string.Equals(el.Role, roleFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool nameHit = !string.IsNullOrEmpty(el.Name) &&
                           el.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase);
            bool valueHit = !string.IsNullOrEmpty(el.Value) &&
                            el.Value.Contains(nameContains, StringComparison.OrdinalIgnoreCase);
            if (nameHit || valueHit)
            {
                return el;
            }
        }

        return null;
    }

    internal TargetElementMatchResult FindElementsInWindow(
        long? windowHandle,
        string? windowTitle,
        string? textOrName,
        string? controlType,
        int maxDepth = 12,
        int timeoutMs = 1500)
    {
        var opts = new SnapshotOptions
        {
            WindowHandle = windowHandle,
            WindowTitle = windowTitle,
            MaxElements = 400,
            MaxDepth = Math.Clamp(maxDepth, 1, 20),
            TimeoutMs = Math.Clamp(timeoutMs, 200, 5000),
            OcrMode = "off",
        }.Normalize();

        TargetWindowInfo target = _windowResolver.Resolve(opts);
        long startMs = _monotonicMs();
        var elements = new List<SnapshotElement>();
        var uiaNodes = new Dictionary<string, IUiaNode>(StringComparer.OrdinalIgnoreCase);
        CollectUia(target.Hwnd, opts, startMs, elements, uiaNodes);

        string query = (textOrName ?? string.Empty).Trim();
        string roleFilter = (controlType ?? string.Empty).Trim();
        if (roleFilter.StartsWith("ControlType.", StringComparison.OrdinalIgnoreCase))
        {
            roleFilter = roleFilter["ControlType.".Length..];
        }

        var matches = new List<SnapshotElement>();
        foreach (SnapshotElement el in elements)
        {
            if (roleFilter.Length > 0 &&
                !string.Equals(el.Role, roleFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (query.Length > 0)
            {
                bool nameHit = !string.IsNullOrEmpty(el.Name) &&
                               el.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
                bool valueHit = !string.IsNullOrEmpty(el.Value) &&
                                el.Value.Contains(query, StringComparison.OrdinalIgnoreCase);
                if (!nameHit && !valueHit) continue;
            }

            matches.Add(el);
        }

        return new TargetElementMatchResult(target, matches, uiaNodes);
    }

    private IUiaNode? FindDocumentRoot(IUiaNode root, int timeoutMs, long startMs)
    {
        var q = new Queue<(IUiaNode Node, int Depth)>();
        q.Enqueue((root, 0));
        IUiaNode? fallback = null;
        int visited = 0;

        while (q.Count > 0 && visited < 240)
        {
            if (_monotonicMs() - startMs >= timeoutMs) break;
            var (node, depth) = q.Dequeue();
            visited++;

            try
            {
                string role = node.Role?.Trim() ?? string.Empty;
                if (string.Equals(role, "Document", StringComparison.OrdinalIgnoreCase))
                {
                    if (!node.IsOffscreen && node.RectWidth > 0 && node.RectHeight > 0)
                    {
                        return node;
                    }
                    fallback ??= node;
                }
            }
            catch
            {
                // ignore broken node
            }

            if (depth < 8)
            {
                try
                {
                    foreach (IUiaNode child in node.GetChildren())
                    {
                        q.Enqueue((child, depth + 1));
                    }
                }
                catch
                {
                    // ignore
                }
            }
        }

        return fallback;
    }

    private bool CollectUia(long hwnd, SnapshotOptions opts, long startMs, List<SnapshotElement> elements, Dictionary<string, IUiaNode> uiaNodes)
    {
        IUiaNode root = _uiaReader.GetRoot(hwnd);
        if (opts.RootWebAreaOnly)
        {
            IUiaNode? docRoot = FindDocumentRoot(root, opts.TimeoutMs, startMs);
            if (docRoot is not null)
            {
                root = docRoot;
            }
        }

        var queue = new Queue<(IUiaNode Node, int Depth)>();
        queue.Enqueue((root, 0));
        bool truncated = false;

        while (queue.Count > 0)
        {
            if (_monotonicMs() - startMs >= opts.TimeoutMs)
            {
                truncated = true;
                break;
            }

            (IUiaNode node, int depth) = queue.Dequeue();

            bool keep = false;
            string role = "Unknown";
            string name = string.Empty;
            string value = string.Empty;
            bool interactive = false;
            int x = 0;
            int y = 0;
            int w = 0;
            int h = 0;

            try
            {
                double rx = node.RectX;
                double ry = node.RectY;
                double rw = node.RectWidth;
                double rh = node.RectHeight;
                x = (int)Math.Round(rx);
                y = (int)Math.Round(ry);
                w = (int)Math.Round(rw);
                h = (int)Math.Round(rh);

                role = string.IsNullOrWhiteSpace(node.Role) ? "Unknown" : node.Role.Trim();
                name = node.Name ?? string.Empty;
                value = node.Value ?? string.Empty;
                interactive = node.IsKeyboardFocusable || InteractiveRoles.Contains(role);

                bool validNumber = !double.IsNaN(rx) && !double.IsNaN(ry) &&
                                   !double.IsInfinity(rx) && !double.IsInfinity(ry) &&
                                   !double.IsNaN(rw) && !double.IsNaN(rh);
                bool hasArea = validNumber && rw > 0 && rh > 0 && w > 0 && h > 0;
                bool hasText = !string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(value);
                bool isUnnamedPureContainer = !hasText && ContainerRoles.Contains(role) && !InteractiveRoles.Contains(role);
                keep = !node.IsOffscreen && hasArea && (interactive || hasText) && !isUnnamedPureContainer;
            }
            catch
            {
                keep = false;
            }

            if (keep)
            {
                if (elements.Count >= opts.MaxElements)
                {
                    truncated = true;
                    break;
                }

                string id = (elements.Count + 1).ToString(CultureInfo.InvariantCulture);
                elements.Add(SnapshotElement.CreateUia(id, role, name, value, x, y, w, h, interactive, depth));
                uiaNodes[id] = node;
            }

            if (depth < opts.MaxDepth)
            {
                IEnumerable<IUiaNode>? children = null;
                try
                {
                    children = node.GetChildren();
                }
                catch
                {
                    children = null;
                }

                if (children is not null)
                {
                    try
                    {
                        foreach (IUiaNode child in children)
                        {
                            if (_monotonicMs() - startMs >= opts.TimeoutMs)
                            {
                                truncated = true;
                                break;
                            }

                            queue.Enqueue((child, depth + 1));
                        }
                    }
                    catch
                    {
                        // Ignore transient controls destroyed while traversing.
                    }

                    if (truncated)
                    {
                        break;
                    }
                }
            }
        }

        return truncated;
    }

    private string RunOcrAndMerge(
        Rectangle ocrBounds,
        long hwnd,
        int maxOcrElements,
        List<SnapshotElement> uiaElements,
        List<SnapshotElement> ocrElements,
        ref bool truncated)
    {
        OcrRecognitionResult ocrResult;
        try
        {
            ocrResult = _ocrProvider.Recognize(ocrBounds, (nint)hwnd);
        }
        catch (Win32Exception ex)
        {
            throw new SnapshotException(
                SnapshotErrorCodes.DesktopUnavailable,
                $"{SnapshotErrorCodes.DesktopUnavailable}: 无法采集目标窗口画面（可能处于锁屏或 UAC 安全桌面）: {ex.Message}",
                hwnd);
        }

        if (ocrResult.Status == OcrProvider.StatusOk && ocrResult.Items.Count > 0 && maxOcrElements > 0)
        {
            IReadOnlyList<OcrTextItem> filtered = OcrProvider.FilterAgainstUia(ocrResult.Items, uiaElements);
            int limit = Math.Min(filtered.Count, maxOcrElements);
            if (filtered.Count > maxOcrElements)
            {
                truncated = true;
            }
            for (int i = 0; i < limit; i++)
            {
                ocrElements.Add(SnapshotElement.CreateOcr($"O{i + 1}", filtered[i]));
            }
        }

        return ocrResult.Status;
    }

    internal static bool IsContainerRole(string role) => ContainerRoles.Contains(role);

    internal static int CountMeaningfulUiaNodes(IReadOnlyList<SnapshotElement> uiaElements)
    {
        int count = 0;
        foreach (SnapshotElement el in uiaElements)
        {
            if (el.IsOcr) continue;
            if (ContainerRoles.Contains(el.Role)) continue;
            if (string.IsNullOrWhiteSpace(el.Name) && string.IsNullOrWhiteSpace(el.Value)) continue;
            count++;
        }
        return count;
    }

    /// <summary>
    /// Detects windows (e.g. Electron, Chromium, Qt, GameViewer / remote-desktop streams) whose
    /// outer titlebar/chrome provides >= MinUiaNodes UIA items while the main interior content area
    /// has almost no meaningful text-bearing UIA controls.
    /// </summary>
    internal static bool DetectInteriorUiaVoid(Rectangle clientBounds, IReadOnlyList<SnapshotElement> uiaElements)
    {
        if (clientBounds.Width < 300 || clientBounds.Height < 200)
        {
            return false;
        }

        int chromeInset = Math.Min(80, clientBounds.Height / 5);
        int interiorTop = clientBounds.Top + chromeInset;
        long clientArea = (long)clientBounds.Width * clientBounds.Height;
        long rootAreaThreshold = (long)(clientArea * 0.85);

        int interiorTextNodes = 0;
        foreach (SnapshotElement el in uiaElements)
        {
            if (el.IsOcr) continue;
            if (ContainerRoles.Contains(el.Role)) continue;
            if (string.IsNullOrWhiteSpace(el.Name) && string.IsNullOrWhiteSpace(el.Value)) continue;

            long elArea = (long)el.Width * el.Height;
            if (elArea >= rootAreaThreshold) continue;

            if (el.CenterX >= clientBounds.Left && el.CenterX <= clientBounds.Right &&
                el.CenterY >= interiorTop && el.CenterY <= clientBounds.Bottom)
            {
                interiorTextNodes++;
                if (interiorTextNodes >= 3)
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static string FormatHeader(SnapshotSession session, string? modeSuffix = null)
    {
        string hwndHex = (session.Hwnd & 0xFFFFFFFFL).ToString("X8", CultureInfo.InvariantCulture);
        string dpiText = session.DpiScale.ToString("0.##", CultureInfo.InvariantCulture);
        string truncatedText = session.Truncated ? "true" : "false";
        return $"# snapshotId={session.SnapshotId} hwnd=0x{hwndHex} title=\"{Escape(session.WindowTitle)}\" dpi={dpiText} uia={session.UiaCount} ocr={session.OcrCount} truncated={truncatedText} ocrStatus={session.OcrStatus} tier={session.Tier} ocrTrigger={session.OcrTrigger} decisionPath={session.DecisionPath}{modeSuffix}";
    }

    internal static string FormatElementLine(SnapshotElement element)
    {
        var sb = new StringBuilder();
        sb.Append('[').Append(element.Id).Append("] ")
            .Append(element.Role).Append(" \"")
            .Append(Escape(element.Name)).Append("\" (")
            .Append(element.CenterX).Append(", ").Append(element.CenterY).Append(") [")
            .Append(element.X).Append(',').Append(element.Y).Append(',')
            .Append(element.Width).Append(',').Append(element.Height).Append(']');

        bool includeValue = !element.IsOcr &&
                            (element.Role.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
                             !string.IsNullOrEmpty(element.Value));
        if (includeValue)
        {
            sb.Append(" val=\"").Append(Escape(element.Value)).Append('"');
        }

        return sb.ToString();
    }

    internal static string FormatFull(SnapshotSession session, string? modeSuffix = null)
    {
        var sb = new StringBuilder();
        sb.Append(FormatHeader(session, modeSuffix));
        foreach (SnapshotElement element in session.OrderedElements)
        {
            sb.Append('\n');
            sb.Append(FormatElementLine(element));
        }

        return sb.ToString();
    }

    internal sealed record SnapshotDiff(
        IReadOnlyList<SnapshotElement> Added,
        IReadOnlyList<SnapshotElement> Removed,
        IReadOnlyList<(SnapshotElement Old, SnapshotElement New)> Changed);

    internal static SnapshotDiff ComputeDiff(SnapshotSession previous, SnapshotSession current)
    {
        Dictionary<ElementKey, List<SnapshotElement>> oldGroups = GroupElements(previous.OrderedElements);
        Dictionary<ElementKey, List<SnapshotElement>> newGroups = GroupElements(current.OrderedElements);

        var added = new List<SnapshotElement>();
        var removed = new List<SnapshotElement>();
        var changed = new List<(SnapshotElement Old, SnapshotElement New)>();

        foreach (KeyValuePair<ElementKey, List<SnapshotElement>> pair in newGroups)
        {
            if (!oldGroups.TryGetValue(pair.Key, out List<SnapshotElement>? oldList) || oldList.Count == 0)
            {
                added.AddRange(pair.Value);
                continue;
            }

            int common = Math.Min(oldList.Count, pair.Value.Count);
            for (int i = 0; i < common; i++)
            {
                if (CenterDistanceSquared(oldList[i], pair.Value[i]) > 16)
                {
                    changed.Add((oldList[i], pair.Value[i]));
                }
            }

            for (int i = common; i < pair.Value.Count; i++)
            {
                added.Add(pair.Value[i]);
            }
        }

        foreach (KeyValuePair<ElementKey, List<SnapshotElement>> pair in oldGroups)
        {
            if (!newGroups.TryGetValue(pair.Key, out List<SnapshotElement>? newList))
            {
                removed.AddRange(pair.Value);
            }
            else if (pair.Value.Count > newList.Count)
            {
                for (int i = newList.Count; i < pair.Value.Count; i++)
                {
                    removed.Add(pair.Value[i]);
                }
            }
        }

        return new SnapshotDiff(added, removed, changed);
    }

    internal static string FormatDiff(SnapshotSession previous, SnapshotSession current)
    {
        SnapshotDiff diff = ComputeDiff(previous, current);
        var sb = new StringBuilder();
        sb.Append(FormatHeader(current, " mode=diff"));

        if (diff.Added.Count > 0)
        {
            sb.Append("\nADDED");
            foreach (SnapshotElement element in diff.Added)
            {
                sb.Append('\n').Append(FormatElementLine(element));
            }
        }

        if (diff.Removed.Count > 0)
        {
            sb.Append("\nREMOVED");
            foreach (SnapshotElement element in diff.Removed)
            {
                sb.Append('\n').Append(FormatElementLine(element));
            }
        }

        if (diff.Changed.Count > 0)
        {
            sb.Append("\nCHANGED");
            foreach ((SnapshotElement oldElement, SnapshotElement newElement) in diff.Changed)
            {
                sb.Append('\n')
                    .Append('[').Append(newElement.Id).Append("] ")
                    .Append(newElement.Role).Append(" \"")
                    .Append(Escape(newElement.Name)).Append("\" (")
                    .Append(oldElement.CenterX).Append(',').Append(oldElement.CenterY)
                    .Append(")->(")
                    .Append(newElement.CenterX).Append(',').Append(newElement.CenterY).Append(')');
            }
        }

        return sb.ToString();
    }

    internal static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.ToString();
    }

    private static Dictionary<ElementKey, List<SnapshotElement>> GroupElements(IEnumerable<SnapshotElement> elements)
    {
        var groups = new Dictionary<ElementKey, List<SnapshotElement>>();
        foreach (SnapshotElement element in elements)
        {
            var key = new ElementKey(element.Role, element.Name, element.Value);
            if (!groups.TryGetValue(key, out List<SnapshotElement>? list))
            {
                list = new List<SnapshotElement>();
                groups[key] = list;
            }

            list.Add(element);
        }

        return groups;
    }

    private static long CenterDistanceSquared(SnapshotElement a, SnapshotElement b)
    {
        long dx = a.CenterX - (long)b.CenterX;
        long dy = a.CenterY - (long)b.CenterY;
        return dx * dx + dy * dy;
    }

    private static long DefaultMonotonicMs() =>
        (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);

    private readonly record struct ElementKey(string Role, string Name, string Value);

    private sealed class Win32WindowResolver : IWindowResolver
    {
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hWnd);

        public TargetWindowInfo Resolve(SnapshotOptions options)
        {
            IntPtr hwnd;
            if (options.WindowHandle is long handle && handle != 0)
            {
                hwnd = new IntPtr(handle);
                if (!IsWindow(hwnd))
                {
                    throw new InvalidOperationException($"未找到窗口 hwnd=0x{handle:X}");
                }
            }
            else if (!string.IsNullOrWhiteSpace(options.WindowTitle))
            {
                string needle = options.WindowTitle.Trim();
                var match = WindowTools.ListWindows(includeMinimized: true).FirstOrDefault(w =>
                    w.Title.Contains(needle, StringComparison.OrdinalIgnoreCase));
                if (match is null)
                {
                    throw new InvalidOperationException("未找到匹配的可见窗口");
                }

                hwnd = new IntPtr(match.Hwnd);
            }
            else
            {
                hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero)
                {
                    throw new SnapshotException(
                        SnapshotErrorCodes.DesktopUnavailable,
                        $"{SnapshotErrorCodes.DesktopUnavailable}: 当前没有前台窗口（可能处于锁屏或 UAC 安全桌面）。");
                }
            }

            string title = GetTitle(hwnd);
            double dpiScale = 1.0;
            try
            {
                uint dpi = GetDpiForWindow(hwnd);
                if (dpi > 0) dpiScale = dpi / 96.0;
            }
            catch
            {
                dpiScale = 1.0;
            }

            Rectangle clientBounds = Rectangle.Empty;
            if (GetClientRect(hwnd, out RECT rect))
            {
                var origin = new POINT { X = 0, Y = 0 };
                if (ClientToScreen(hwnd, ref origin))
                {
                    clientBounds = new Rectangle(
                        origin.X,
                        origin.Y,
                        Math.Max(0, rect.Right - rect.Left),
                        Math.Max(0, rect.Bottom - rect.Top));
                }
            }

            return new TargetWindowInfo(hwnd.ToInt64(), title, dpiScale, clientBounds);
        }

        private static string GetTitle(IntPtr hwnd)
        {
            int len = GetWindowTextLength(hwnd);
            var sb = new StringBuilder(Math.Max(len + 1, 256));
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }
    }

    private sealed class AutomationUiaTreeReader : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd)
        {
            var ptr = new IntPtr(hwnd);
            try
            {
                AutomationElement? element = AutomationElement.FromHandle(ptr);
                if (element is null)
                {
                    throw new InvalidOperationException("无法为该窗口创建 UIAutomation 元素");
                }

                return new AutomationUiaNode(element);
            }
            catch (COMException ex) when (ex.HResult == unchecked((int)0x80070005))
            {
                ThrowElevated(hwnd, ptr);
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                ThrowElevated(hwnd, ptr);
                throw;
            }
        }

        private static void ThrowElevated(long hwnd, IntPtr ptr)
        {
            string processName = "unknown";
            try
            {
                GetWindowThreadProcessId(ptr, out uint pid);
                if (pid != 0)
                {
                    processName = Process.GetProcessById((int)pid).ProcessName;
                }
            }
            catch
            {
                // Keep fallback process name.
            }

            throw new SnapshotException(
                SnapshotErrorCodes.ElevatedWindow,
                $"{SnapshotErrorCodes.ElevatedWindow}: 无法访问高权限窗口 hwnd=0x{hwnd:X8} process={processName}，请以对等权限运行。",
                hwnd,
                processName);
        }
    }

    private sealed class AutomationUiaNode : IUiaNode
    {
        private readonly AutomationElement _element;
        private bool _loaded;
        private string _name = string.Empty;
        private string _role = "Unknown";
        private string _value = string.Empty;
        private bool _isOffscreen;
        private bool _isKeyboardFocusable;
        private double _rectX;
        private double _rectY;
        private double _rectWidth;
        private double _rectHeight;

        public AutomationUiaNode(AutomationElement element)
        {
            _element = element;
        }

        public string Name { get { EnsureLoaded(); return _name; } }
        public string Role { get { EnsureLoaded(); return _role; } }
        public string Value { get { EnsureLoaded(); return _value; } }
        public bool IsOffscreen { get { EnsureLoaded(); return _isOffscreen; } }
        public bool IsKeyboardFocusable { get { EnsureLoaded(); return _isKeyboardFocusable; } }
        public double RectX { get { EnsureLoaded(); return _rectX; } }
        public double RectY { get { EnsureLoaded(); return _rectY; } }
        public double RectWidth { get { EnsureLoaded(); return _rectWidth; } }
        public double RectHeight { get { EnsureLoaded(); return _rectHeight; } }

        public bool TryBackgroundInvoke(out string patternUsed)
        {
            patternUsed = string.Empty;
            try
            {
                if (_element.TryGetCurrentPattern(InvokePattern.Pattern, out object? inv) && inv is InvokePattern invokePattern)
                {
                    invokePattern.Invoke();
                    patternUsed = "InvokePattern";
                    return true;
                }
                if (_element.TryGetCurrentPattern(TogglePattern.Pattern, out object? tog) && tog is TogglePattern togglePattern)
                {
                    togglePattern.Toggle();
                    patternUsed = "TogglePattern";
                    return true;
                }
                if (_element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object? sel) && sel is SelectionItemPattern selectionPattern)
                {
                    selectionPattern.Select();
                    patternUsed = "SelectionItemPattern";
                    return true;
                }
                if (_element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object? exp) && exp is ExpandCollapsePattern expandPattern)
                {
                    if (expandPattern.Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                        expandPattern.Expand();
                    else
                        expandPattern.Collapse();
                    patternUsed = "ExpandCollapsePattern";
                    return true;
                }
            }
            catch
            {
                // Fall back to physical SendInput
            }
            return false;
        }

        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private static readonly IntPtr VK_RETURN = new(0x0D);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        public bool TryBackgroundSetValue(string text)
        {
            try
            {
                if (_element.TryGetCurrentPattern(ValuePattern.Pattern, out object? val) && val is ValuePattern valuePattern && !valuePattern.Current.IsReadOnly)
                {
                    valuePattern.SetValue(text);
                    return true;
                }
            }
            catch
            {
                // Fall back to physical SendInput
            }
            return false;
        }

        public bool CanBackgroundSubmit
        {
            get
            {
                try
                {
                    return _element.Current.NativeWindowHandle != 0;
                }
                catch
                {
                    return false;
                }
            }
        }

        public bool TryBackgroundSubmit()
        {
            try
            {
                int nativeHwnd = _element.Current.NativeWindowHandle;
                if (nativeHwnd == 0) return false;
                IntPtr hwnd = new(nativeHwnd);
                bool down = PostMessageW(hwnd, WM_KEYDOWN, VK_RETURN, new IntPtr(0x001C0001));
                bool up = PostMessageW(hwnd, WM_KEYUP, VK_RETURN, new IntPtr(unchecked((int)0xC01C0001)));
                return down && up;
            }
            catch
            {
                return false;
            }
        }

        public IEnumerable<IUiaNode> GetChildren()
        {
            AutomationElement? child;
            try
            {
                child = TreeWalker.ControlViewWalker.GetFirstChild(_element);
            }
            catch
            {
                yield break;
            }

            while (child is not null)
            {
                yield return new AutomationUiaNode(child);
                try
                {
                    child = TreeWalker.ControlViewWalker.GetNextSibling(child);
                }
                catch
                {
                    yield break;
                }
            }
        }

        private void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;

            try
            {
                AutomationElement.AutomationElementInformation current = _element.Current;
                _name = current.Name ?? string.Empty;
                string programmatic = current.ControlType?.ProgrammaticName ?? "ControlType.Unknown";
                _role = programmatic.StartsWith("ControlType.", StringComparison.Ordinal)
                    ? programmatic["ControlType.".Length..]
                    : programmatic;
                _isOffscreen = current.IsOffscreen;
                _isKeyboardFocusable = current.IsKeyboardFocusable;

                System.Windows.Rect rect = current.BoundingRectangle;
                if (!rect.IsEmpty && !double.IsInfinity(rect.X) && !double.IsInfinity(rect.Y))
                {
                    _rectX = rect.X;
                    _rectY = rect.Y;
                    _rectWidth = rect.Width;
                    _rectHeight = rect.Height;
                }
            }
            catch
            {
                // Element may have been destroyed between traversal steps.
            }

            try
            {
                if (_element.TryGetCurrentPattern(ValuePattern.Pattern, out object pattern) &&
                    pattern is ValuePattern valuePattern)
                {
                    _value = valuePattern.Current.Value ?? string.Empty;
                }
            }
            catch
            {
                _value = string.Empty;
            }
        }
    }
}
