// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ComputerMcp.Gui;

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
    public int RecommendedHoldMs { get; set; } = 35;
    public Dictionary<string, TierStats> Tiers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Lightweight local EMA strategy cache keyed by (processName, windowClass).
/// Learns which perception tier (L1_UIA / L2_UIA_OCR / L3_VISION) works best per app window,
/// with immediate fallback after 2 consecutive failures.
/// </summary>
public sealed class StrategyCache
{
    private const double Alpha = 0.3;
    private const int FastRollbackFailureThreshold = 2;

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    private readonly string? _persistPath;
    private readonly object _fileGate = new();
    private readonly ConcurrentDictionary<string, WindowStrategyProfile> _profiles = new(StringComparer.OrdinalIgnoreCase);

    public StrategyCache(string? persistPath = null)
    {
        _persistPath = string.IsNullOrWhiteSpace(persistPath)
            ? Environment.GetEnvironmentVariable("COMPUTER_MCP_STRATEGY_CACHE")
            : persistPath;
        TryLoadFromDisk();
    }

    public static string BuildKey(string? processName, string? windowClass) =>
        $"{(processName ?? string.Empty).Trim().ToLowerInvariant()}|{(windowClass ?? string.Empty).Trim().ToLowerInvariant()}";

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

    public int GetRecommendedHoldMs(string? processName, string? windowClass)
    {
        string key = BuildKey(processName, windowClass);
        if (_profiles.TryGetValue(key, out WindowStrategyProfile? profile))
        {
            lock (profile)
            {
                return Math.Clamp(profile.RecommendedHoldMs, 0, 500);
            }
        }
        return 35;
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

            // Fast rollback: 2 consecutive failures immediately demote this tier's EMA score
            if (stats.ConsecutiveFailures >= FastRollbackFailureThreshold)
            {
                stats.EmaSuccessRate = Math.Min(stats.EmaSuccessRate, 0.25);
            }

            profile.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        TrySaveToDisk();
    }

    public int ProfileCount => _profiles.Count;

    public IReadOnlyDictionary<string, WindowStrategyProfile> GetProfiles() =>
        _profiles.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

    public int Clear()
    {
        int removed = _profiles.Count;
        _profiles.Clear();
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
