// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ComputerMcp.Core;

namespace ComputerMcp.Gui;

public static class ExecutionMethods
{
    public const string UiaInvoke = "uia_invoke";
    public const string UiaValue = "uia_value";
    public const string BgMessage = "bg_message";
    public const string PhysicalClick = "physical_click";
    public const string OcrFallback = "ocr_fallback";
}

public sealed record LocalRectCheckResult(
    bool Changed,
    double ChangedRatio,
    double MeanAbsDiff,
    bool IsStable);

public sealed class TierStats
{
    public int Successes { get; set; }
    public int Failures { get; set; }
    public int ConsecutiveFailures { get; set; }
    public double EmaSuccessRate { get; set; } = 0.5;
    public double EmaElapsedMs { get; set; } = 100.0;
    public double EmaElementCount { get; set; }
}

public sealed class WindowStrategyProfile
{
    public string ProcessName { get; set; } = string.Empty;
    public string WindowClass { get; set; } = string.Empty;
    public string ControlType { get; set; } = string.Empty;
    public int RecommendedHoldMs { get; set; } = 35;
    public string? LockedMethod { get; set; }
    public Dictionary<string, TierStats> Tiers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, TierStats> Methods { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record StrategyProfileView(
    string Key,
    string ProcessName,
    string WindowClass,
    string ControlType,
    int RecommendedHoldMs,
    string? LockedMethod,
    IReadOnlyList<string> RankedMethods,
    IReadOnlyList<string> DemotedMethods,
    IReadOnlyDictionary<string, TierStats> Methods,
    IReadOnlyDictionary<string, TierStats> Tiers,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// Lightweight local EMA strategy cache keyed by (processName, windowClass) for perception tiers
/// and (processName, windowClass, controlType) for execution-method routing (v2).
/// Immediately forces fallback to the next candidate after 2 consecutive failures.
/// </summary>
public sealed class StrategyCache
{
    private const double Alpha = 0.3;
    public const int FastRollbackFailureThreshold = 2;

    public static readonly string[] DefaultClickMethodOrder =
    [
        ExecutionMethods.UiaInvoke,
        ExecutionMethods.BgMessage,
        ExecutionMethods.PhysicalClick,
        ExecutionMethods.OcrFallback,
    ];

    public static readonly string[] DefaultTypeMethodOrder =
    [
        ExecutionMethods.UiaValue,
        ExecutionMethods.BgMessage,
        ExecutionMethods.PhysicalClick,
        ExecutionMethods.OcrFallback,
    ];

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    private readonly string? _persistPath;
    private readonly StateStore? _stateStore;
    private readonly object _fileGate = new();
    private readonly ConcurrentDictionary<string, WindowStrategyProfile> _profiles = new(StringComparer.OrdinalIgnoreCase);

    public StrategyCache(string? persistPath = null, StateStore? stateStore = null)
    {
        _stateStore = stateStore;
        _persistPath = stateStore is not null
            ? null
            : (string.IsNullOrWhiteSpace(persistPath)
                ? Environment.GetEnvironmentVariable("COMPUTER_MCP_STRATEGY_CACHE")
                : persistPath);
        if (_stateStore is not null)
        {
            TryLoadFromStateStore();
        }
        else
        {
            TryLoadFromDisk();
        }
    }

    public static string BuildKey(string? processName, string? windowClass) =>
        $"{(processName ?? string.Empty).Trim().ToLowerInvariant()}|{(windowClass ?? string.Empty).Trim().ToLowerInvariant()}";

    public static string BuildKey(string? processName, string? windowClass, string? controlType)
    {
        string baseKey = BuildKey(processName, windowClass);
        string ctrl = (controlType ?? string.Empty).Trim().ToLowerInvariant();
        if (ctrl.StartsWith("controltype.", StringComparison.Ordinal))
        {
            ctrl = ctrl["controltype.".Length..];
        }
        return string.IsNullOrEmpty(ctrl) ? baseKey : $"{baseKey}|{ctrl}";
    }

    public static LocalRectCheckResult EvaluateLocalRectOutcome(
        IconMatcher.GrayImage beforePatch,
        IconMatcher.GrayImage afterPatch,
        IconMatcher.GrayImage? settledPatch = null)
    {
        IconMatcher.VisualDiffResult diff = IconMatcher.ComputeVisualDiff(beforePatch, afterPatch);
        bool isStable = settledPatch is null || !IconMatcher.ComputeVisualDiff(afterPatch, settledPatch).Changed;
        return new LocalRectCheckResult(diff.Changed, diff.ChangedRatio, diff.MeanAbsDiff, isStable);
    }

    public static bool EvaluateControlStateOutcome(
        string? beforeValue,
        string? afterValue,
        bool patternSucceeded,
        string? expectedValue = null)
    {
        if (!patternSucceeded) return false;
        if (expectedValue is not null && afterValue is not null)
        {
            return string.Equals(afterValue, expectedValue, StringComparison.Ordinal);
        }
        if (beforeValue is not null && afterValue is not null &&
            !string.Equals(beforeValue, afterValue, StringComparison.Ordinal))
        {
            return true;
        }
        return true;
    }

    public string RecommendExecutionMethod(
        string? processName,
        string? windowClass,
        string? controlType,
        IReadOnlyList<string>? candidates = null)
    {
        IReadOnlyList<string> ranked = GetRankedExecutionMethods(processName, windowClass, controlType, candidates);
        return ranked[0];
    }

    public bool IsMethodDemoted(string? processName, string? windowClass, string? controlType, string method)
    {
        string? locked = GetLockedMethod(processName, windowClass, controlType);
        if (!string.IsNullOrWhiteSpace(locked) && string.Equals(locked, method, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        TierStats? stats = FindMethodStats(processName, windowClass, controlType, method);
        return stats is not null && stats.ConsecutiveFailures >= FastRollbackFailureThreshold;
    }

    public string? GetLockedMethod(string? processName, string? windowClass, string? controlType)
    {
        string key3 = BuildKey(processName, windowClass, controlType);
        if (_profiles.TryGetValue(key3, out WindowStrategyProfile? profile3))
        {
            lock (profile3)
            {
                if (!string.IsNullOrWhiteSpace(profile3.LockedMethod))
                    return profile3.LockedMethod.Trim();
            }
        }

        string key2 = BuildKey(processName, windowClass);
        if (!string.Equals(key2, key3, StringComparison.OrdinalIgnoreCase) &&
            _profiles.TryGetValue(key2, out WindowStrategyProfile? profile2))
        {
            lock (profile2)
            {
                if (!string.IsNullOrWhiteSpace(profile2.LockedMethod))
                    return profile2.LockedMethod.Trim();
            }
        }

        return null;
    }

    public IReadOnlyList<string> GetRankedExecutionMethods(
        string? processName,
        string? windowClass,
        string? controlType,
        IReadOnlyList<string>? candidates = null)
    {
        IReadOnlyList<string> order = (candidates is not null && candidates.Count > 0)
            ? candidates
            : DefaultClickMethodOrder;

        string? locked = GetLockedMethod(processName, windowClass, controlType);
        string? matchedLocked = null;
        if (!string.IsNullOrWhiteSpace(locked))
        {
            matchedLocked = order.FirstOrDefault(m => string.Equals(m, locked, StringComparison.OrdinalIgnoreCase));
        }

        var proven = new List<(string Method, int Index, TierStats Stats)>();
        var available = new List<(string Method, int Index)>();
        var demoted = new List<(string Method, int Index, TierStats Stats)>();

        for (int i = 0; i < order.Count; i++)
        {
            string method = order[i];
            if (matchedLocked is not null && string.Equals(method, matchedLocked, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            TierStats? stats = FindMethodStats(processName, windowClass, controlType, method);
            if (stats is null)
            {
                available.Add((method, i));
            }
            else if (stats.ConsecutiveFailures >= FastRollbackFailureThreshold)
            {
                demoted.Add((method, i, stats));
            }
            else if (stats.Successes >= 2 && stats.ConsecutiveFailures == 0 && stats.EmaSuccessRate >= 0.7)
            {
                proven.Add((method, i, stats));
            }
            else
            {
                available.Add((method, i));
            }
        }

        var result = new List<string>(order.Count);
        if (matchedLocked is not null)
        {
            result.Add(matchedLocked);
        }

        foreach (var item in proven
            .OrderByDescending(x => x.Stats.EmaSuccessRate)
            .ThenBy(x => x.Stats.EmaElapsedMs)
            .ThenBy(x => x.Index))
        {
            result.Add(item.Method);
        }

        foreach (var item in available)
        {
            result.Add(item.Method);
        }

        foreach (var item in demoted
            .OrderBy(x => x.Stats.ConsecutiveFailures)
            .ThenByDescending(x => x.Stats.EmaSuccessRate)
            .ThenBy(x => x.Index))
        {
            result.Add(item.Method);
        }

        return result;
    }

    public void RecordMethodOutcome(
        string? processName,
        string? windowClass,
        string? controlType,
        string method,
        bool success,
        double elapsedMs = 0)
    {
        if (string.IsNullOrWhiteSpace(processName) &&
            string.IsNullOrWhiteSpace(windowClass) &&
            string.IsNullOrWhiteSpace(controlType))
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(method)) return;

        string key = BuildKey(processName, windowClass, controlType);
        WindowStrategyProfile profile = _profiles.GetOrAdd(key, _ => new WindowStrategyProfile
        {
            ProcessName = (processName ?? string.Empty).Trim(),
            WindowClass = (windowClass ?? string.Empty).Trim(),
            ControlType = (controlType ?? string.Empty).Trim(),
        });

        lock (profile)
        {
            if (!profile.Methods.TryGetValue(method, out TierStats? stats))
            {
                stats = new TierStats();
                profile.Methods[method] = stats;
            }

            UpdateStats(stats, success, elapsedMs, elementCount: success ? 1 : 0);
            profile.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        TrySaveToDisk();
    }

    public void RecordImplicitRetry(
        string? processName,
        string? windowClass,
        string? controlType,
        string method,
        double elapsedMs = 0) =>
        RecordMethodOutcome(processName, windowClass, controlType, method, success: false, elapsedMs: elapsedMs);

    private TierStats? FindMethodStats(string? processName, string? windowClass, string? controlType, string method)
    {
        string key3 = BuildKey(processName, windowClass, controlType);
        if (_profiles.TryGetValue(key3, out WindowStrategyProfile? profile3))
        {
            lock (profile3)
            {
                if (profile3.Methods.TryGetValue(method, out TierStats? stats3))
                {
                    return new TierStats
                    {
                        Successes = stats3.Successes,
                        Failures = stats3.Failures,
                        ConsecutiveFailures = stats3.ConsecutiveFailures,
                        EmaSuccessRate = stats3.EmaSuccessRate,
                        EmaElapsedMs = stats3.EmaElapsedMs,
                        EmaElementCount = stats3.EmaElementCount,
                    };
                }
            }
        }

        string key2 = BuildKey(processName, windowClass);
        if (!string.Equals(key2, key3, StringComparison.OrdinalIgnoreCase) &&
            _profiles.TryGetValue(key2, out WindowStrategyProfile? profile2))
        {
            lock (profile2)
            {
                if (profile2.Methods.TryGetValue(method, out TierStats? stats2))
                {
                    return new TierStats
                    {
                        Successes = stats2.Successes,
                        Failures = stats2.Failures,
                        ConsecutiveFailures = stats2.ConsecutiveFailures,
                        EmaSuccessRate = stats2.EmaSuccessRate,
                        EmaElapsedMs = stats2.EmaElapsedMs,
                        EmaElementCount = stats2.EmaElementCount,
                    };
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the historically preferred OCR mode ("auto" or "force") for a window,
    /// or null when cold-starting or after fast rollback.
    /// </summary>
    public string? RecommendOcrMode(string? processName, string? windowClass)
    {
        string key = BuildKey(processName, windowClass);
        if (!_profiles.TryGetValue(key, out WindowStrategyProfile? profile)) return null;

        lock (profile)
        {
            if (profile.Tiers.TryGetValue("L1_UIA", out TierStats? l1) &&
                l1.Successes >= 2 &&
                l1.ConsecutiveFailures == 0 &&
                l1.EmaSuccessRate >= 0.7 &&
                l1.EmaElementCount >= 8)
            {
                return "auto";
            }

            if (profile.Tiers.TryGetValue("L2_UIA_OCR", out TierStats? l2) &&
                l2.Successes >= 2 &&
                l2.ConsecutiveFailures == 0 &&
                l2.EmaSuccessRate >= 0.7 &&
                (!profile.Tiers.TryGetValue("L1_UIA", out TierStats? l1Check) || l1Check.EmaElementCount < 4))
            {
                return "force";
            }

            return null;
        }
    }

    public void RecordOutcome(
        string? processName,
        string? windowClass,
        string tier,
        bool success,
        double elapsedMs,
        int elementCount)
    {
        if (string.IsNullOrWhiteSpace(processName) && string.IsNullOrWhiteSpace(windowClass)) return;

        string key = BuildKey(processName, windowClass);
        WindowStrategyProfile profile = _profiles.GetOrAdd(key, _ => new WindowStrategyProfile
        {
            ProcessName = (processName ?? string.Empty).Trim(),
            WindowClass = (windowClass ?? string.Empty).Trim(),
        });

        lock (profile)
        {
            if (!profile.Tiers.TryGetValue(tier, out TierStats? stats))
            {
                stats = new TierStats();
                profile.Tiers[tier] = stats;
            }

            UpdateStats(stats, success, elapsedMs, elementCount);
            profile.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        TrySaveToDisk();
    }

    private static void UpdateStats(TierStats stats, bool success, double elapsedMs, int elementCount)
    {
        if (success)
        {
            stats.Successes++;
            stats.ConsecutiveFailures = 0;
        }
        else
        {
            stats.Failures++;
            stats.ConsecutiveFailures++;
        }

        double sample = success ? 1.0 : 0.0;
        stats.EmaSuccessRate = (Alpha * sample) + ((1.0 - Alpha) * stats.EmaSuccessRate);
        stats.EmaElapsedMs = (Alpha * Math.Max(0, elapsedMs)) + ((1.0 - Alpha) * stats.EmaElapsedMs);
        stats.EmaElementCount = (Alpha * Math.Max(0, elementCount)) + ((1.0 - Alpha) * stats.EmaElementCount);

        // Fast rollback: 2 consecutive failures immediately demote this tier/method's EMA score
        if (stats.ConsecutiveFailures >= FastRollbackFailureThreshold)
        {
            stats.EmaSuccessRate = Math.Min(stats.EmaSuccessRate, 0.25);
        }
    }

    public int ProfileCount => _profiles.Count;

    public static readonly string[] AllKnownMethods =
    [
        ExecutionMethods.UiaInvoke,
        ExecutionMethods.UiaValue,
        ExecutionMethods.BgMessage,
        ExecutionMethods.PhysicalClick,
        ExecutionMethods.OcrFallback,
    ];

    public IReadOnlyDictionary<string, WindowStrategyProfile> GetProfiles() =>
        _profiles.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<StrategyProfileView> GetProfileViews(string? query = null)
    {
        string q = (query ?? string.Empty).Trim();
        var list = new List<StrategyProfileView>();

        foreach (var kv in _profiles.OrderByDescending(x => x.Value.UpdatedAtUtc))
        {
            WindowStrategyProfile p = kv.Value;
            string proc, cls, ctrl;
            int holdMs;
            string? locked;
            Dictionary<string, TierStats> methodsCopy;
            Dictionary<string, TierStats> tiersCopy;
            DateTimeOffset updated;

            lock (p)
            {
                proc = p.ProcessName;
                cls = p.WindowClass;
                ctrl = p.ControlType;
                holdMs = p.RecommendedHoldMs;
                locked = string.IsNullOrWhiteSpace(p.LockedMethod) ? null : p.LockedMethod.Trim();
                methodsCopy = p.Methods.ToDictionary(
                    m => m.Key,
                    m => new TierStats
                    {
                        Successes = m.Value.Successes,
                        Failures = m.Value.Failures,
                        ConsecutiveFailures = m.Value.ConsecutiveFailures,
                        EmaSuccessRate = m.Value.EmaSuccessRate,
                        EmaElapsedMs = m.Value.EmaElapsedMs,
                        EmaElementCount = m.Value.EmaElementCount,
                    },
                    StringComparer.OrdinalIgnoreCase);
                tiersCopy = p.Tiers.ToDictionary(
                    t => t.Key,
                    t => new TierStats
                    {
                        Successes = t.Value.Successes,
                        Failures = t.Value.Failures,
                        ConsecutiveFailures = t.Value.ConsecutiveFailures,
                        EmaSuccessRate = t.Value.EmaSuccessRate,
                        EmaElapsedMs = t.Value.EmaElapsedMs,
                        EmaElementCount = t.Value.EmaElementCount,
                    },
                    StringComparer.OrdinalIgnoreCase);
                updated = p.UpdatedAtUtc;
            }

            if (q.Length > 0 &&
                !kv.Key.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !proc.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !cls.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !ctrl.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string[] candidates = IsTypeLikeControl(ctrl) ? DefaultTypeMethodOrder : DefaultClickMethodOrder;
            IReadOnlyList<string> ranked = GetRankedExecutionMethods(proc, cls, ctrl, candidates);
            var demoted = methodsCopy
                .Where(m => m.Value.ConsecutiveFailures >= FastRollbackFailureThreshold)
                .Select(m => m.Key)
                .ToList();

            list.Add(new StrategyProfileView(
                Key: kv.Key,
                ProcessName: proc,
                WindowClass: cls,
                ControlType: ctrl,
                RecommendedHoldMs: holdMs,
                LockedMethod: locked,
                RankedMethods: ranked,
                DemotedMethods: demoted,
                Methods: methodsCopy,
                Tiers: tiersCopy,
                UpdatedAtUtc: updated));
        }

        return list;
    }

    public WindowStrategyProfile SetLockedMethod(
        string? processName,
        string? windowClass,
        string? controlType,
        string? lockedMethod)
    {
        string? normalizedMethod = string.IsNullOrWhiteSpace(lockedMethod) ? null : lockedMethod.Trim().ToLowerInvariant();
        if (normalizedMethod is not null && !AllKnownMethods.Contains(normalizedMethod, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"不支持的执行方式 '{lockedMethod}'（允许: {string.Join(", ", AllKnownMethods)}）");
        }

        string key = BuildKey(processName, windowClass, controlType);
        WindowStrategyProfile profile = _profiles.GetOrAdd(key, _ => new WindowStrategyProfile
        {
            ProcessName = (processName ?? string.Empty).Trim(),
            WindowClass = (windowClass ?? string.Empty).Trim(),
            ControlType = (controlType ?? string.Empty).Trim(),
        });

        lock (profile)
        {
            profile.LockedMethod = normalizedMethod;
            profile.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        TrySaveToDisk();
        return profile;
    }

    public WindowStrategyProfile SetLockedMethodByKey(string key, string? lockedMethod)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("key 不能为空");

        if (_profiles.TryGetValue(key.Trim(), out WindowStrategyProfile? existing))
        {
            return SetLockedMethod(existing.ProcessName, existing.WindowClass, existing.ControlType, lockedMethod);
        }

        string[] parts = key.Trim().Split('|');
        string proc = parts.Length > 0 ? parts[0] : string.Empty;
        string cls = parts.Length > 1 ? parts[1] : string.Empty;
        string ctrl = parts.Length > 2 ? parts[2] : string.Empty;
        return SetLockedMethod(proc, cls, ctrl, lockedMethod);
    }

    public bool ResetEntry(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        string k = key.Trim();
        bool removed = _profiles.TryRemove(k, out _);
        if (removed)
        {
            if (_stateStore is not null)
            {
                try { _stateStore.DeleteStrategyProfile(k); } catch { }
            }
            else
            {
                TrySaveToDisk();
            }
        }
        return removed;
    }

    public string ExportJson()
    {
        var snapshot = _profiles.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        return JsonSerializer.Serialize(snapshot, JsonOpts);
    }

    public int ImportJson(string json, bool replace = false)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("导入 JSON 不能为空");

        Dictionary<string, WindowStrategyProfile>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<Dictionary<string, WindowStrategyProfile>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
            });
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"导入 JSON 解析失败: {ex.Message}");
        }

        if (parsed is null)
            throw new ArgumentException("导入内容必须为 JSON 对象（key -> profile）");

        if (replace)
        {
            _profiles.Clear();
        }

        int imported = 0;
        foreach (var kv in parsed)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value is null) continue;
            WindowStrategyProfile p = kv.Value;
            if (!string.IsNullOrWhiteSpace(p.LockedMethod) &&
                !AllKnownMethods.Contains(p.LockedMethod.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                p.LockedMethod = null;
            }
            p.Tiers ??= new Dictionary<string, TierStats>(StringComparer.OrdinalIgnoreCase);
            p.Methods ??= new Dictionary<string, TierStats>(StringComparer.OrdinalIgnoreCase);
            p.UpdatedAtUtc = p.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : p.UpdatedAtUtc;
            _profiles[kv.Key.Trim()] = p;
            imported++;
        }

        TrySaveToDisk();
        return imported;
    }

    private static bool IsTypeLikeControl(string? controlType)
    {
        if (string.IsNullOrWhiteSpace(controlType)) return false;
        string norm = controlType.Trim().ToLowerInvariant();
        if (norm.StartsWith("controltype.", StringComparison.Ordinal)) norm = norm["controltype.".Length..];
        return norm is "edit" or "document" or "combobox" or "textbox" or "textarea";
    }

    public int Clear()
    {
        int removed = _profiles.Count;
        _profiles.Clear();
        if (_stateStore is not null)
        {
            try { _stateStore.ClearStrategyProfiles(); } catch { }
        }
        if (!string.IsNullOrWhiteSpace(_persistPath))
        {
            try
            {
                lock (_fileGate)
                {
                    if (File.Exists(_persistPath)) File.Delete(_persistPath);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }
        return removed;
    }

    private void TryLoadFromStateStore()
    {
        try
        {
            foreach (var row in _stateStore!.LoadStrategyProfiles())
            {
                Dictionary<string, TierStats> tiers;
                Dictionary<string, TierStats> methods;
                try { tiers = JsonSerializer.Deserialize<Dictionary<string, TierStats>>(row.TiersJson) ?? new(StringComparer.OrdinalIgnoreCase); }
                catch { tiers = new(StringComparer.OrdinalIgnoreCase); }
                try { methods = JsonSerializer.Deserialize<Dictionary<string, TierStats>>(row.MethodsJson) ?? new(StringComparer.OrdinalIgnoreCase); }
                catch { methods = new(StringComparer.OrdinalIgnoreCase); }

                _profiles[row.Key] = new WindowStrategyProfile
                {
                    ProcessName = row.ProcessName,
                    WindowClass = row.WindowClass,
                    ControlType = row.ControlType,
                    RecommendedHoldMs = row.RecommendedHoldMs,
                    LockedMethod = row.LockedMethod,
                    Tiers = new Dictionary<string, TierStats>(tiers, StringComparer.OrdinalIgnoreCase),
                    Methods = new Dictionary<string, TierStats>(methods, StringComparer.OrdinalIgnoreCase),
                    UpdatedAtUtc = row.UpdatedAtUtc,
                };
            }
        }
        catch { }
    }

    private void TrySaveToStateStore()
    {
        if (_stateStore is null) return;
        try
        {
            foreach (var kv in _profiles)
            {
                var p = kv.Value;
                StrategyProfileDbRow row;
                lock (p)
                {
                    row = new StrategyProfileDbRow(
                        kv.Key,
                        p.ProcessName,
                        p.WindowClass,
                        p.ControlType,
                        p.RecommendedHoldMs,
                        p.LockedMethod,
                        JsonSerializer.Serialize(p.Tiers, JsonOpts),
                        JsonSerializer.Serialize(p.Methods, JsonOpts),
                        p.UpdatedAtUtc);
                }
                _stateStore.UpsertStrategyProfile(row);
            }
        }
        catch { }
    }

    private void TryLoadFromDisk()
    {
        if (string.IsNullOrWhiteSpace(_persistPath) || !File.Exists(_persistPath)) return;
        try
        {
            string raw = File.ReadAllText(_persistPath, Utf8NoBom);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, WindowStrategyProfile>>(raw);
            if (loaded is null) return;
            foreach (var kv in loaded)
            {
                _profiles[kv.Key] = kv.Value;
            }
        }
        catch
        {
            // Corrupted cache should never break startup
        }
    }

    private void TrySaveToDisk()
    {
        if (_stateStore is not null)
        {
            TrySaveToStateStore();
            return;
        }
        if (string.IsNullOrWhiteSpace(_persistPath)) return;
        try
        {
            lock (_fileGate)
            {
                string? dir = Path.GetDirectoryName(_persistPath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                var snapshot = _profiles.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
                File.WriteAllText(_persistPath, JsonSerializer.Serialize(snapshot, JsonOpts), Utf8NoBom);
            }
        }
        catch
        {
            // Best-effort persistence
        }
    }
}
