// Copyright (C) 2026 enginepa

using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ComputerMcp.Core;

namespace ComputerMcp.L1;

public sealed class WorkerBindingEntry
{
    public string Alias { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public string Cwd { get; set; } = string.Empty;
    public int DispatchCount { get; set; }
    public long LastInputTokens { get; set; }
    public long LastCacheReadTokens { get; set; }
    public DateTimeOffset LastUsedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public WorkerBindingEntry Clone() => new()
    {
        Alias = Alias,
        Channel = Channel,
        Model = Model,
        SessionId = SessionId,
        Cwd = Cwd,
        DispatchCount = DispatchCount,
        LastInputTokens = LastInputTokens,
        LastCacheReadTokens = LastCacheReadTokens,
        LastUsedAtUtc = LastUsedAtUtc,
        UpdatedAtUtc = UpdatedAtUtc,
    };
}

public sealed record WorkerBindingDecision(
    string Status,
    string? ResumeSessionId,
    string? RotatedReason,
    int PreviousDispatchCount,
    long PreviousInputTokens);

/// <summary>
/// Thread-safe persistent store for lightweight named worker conversation bindings
/// with cache-benefit-driven auto-rotation and per-binding concurrency protection.
/// </summary>
public sealed class WorkerBindingStore
{
    private static readonly Regex SafeAliasRegex = new(@"^[A-Za-z0-9._-]{1,64}$", RegexOptions.Compiled);
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    private readonly object _gate = new();
    private readonly string? _persistPath;
    private readonly Dictionary<string, WorkerBindingEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.OrdinalIgnoreCase);

    public WorkerBindingStore(string? persistPath = null)
    {
        _persistPath = string.IsNullOrWhiteSpace(persistPath) ? null : Path.GetFullPath(persistPath);
        LoadFromDiskUnsafe();
    }

    public static string? ResolveDefaultPersistPath()
    {
        string? settingsPath = RuntimeSettings.Current.PersistPath;
        if (!string.IsNullOrWhiteSpace(settingsPath))
        {
            string? dir = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                return Path.Combine(dir, "worker-bindings.json");
            }
        }
        return null;
    }

    public static string NormalizeAndValidateAlias(string alias)
    {
        string trimmed = (alias ?? string.Empty).Trim();
        if (!SafeAliasRegex.IsMatch(trimmed))
        {
            throw new ArgumentException($"非法 binding 别名: '{alias}'（仅允许 1-64 位字母、数字、点、下划线与连字符）");
        }
        return trimmed;
    }

    public bool TryAcquire(string alias, out IDisposable? lease)
    {
        string key = NormalizeAndValidateAlias(alias);
        if (!_inFlight.TryAdd(key, 0))
        {
            lease = null;
            return false;
        }
        lease = new BindingLease(this, key);
        return true;
    }

    public WorkerBindingDecision EvaluateReuse(
        string alias,
        string channel,
        string model,
        string fullWorkDir,
        WorkerBindingSettings? settings = null,
        DateTimeOffset? nowUtc = null)
    {
        string key = NormalizeAndValidateAlias(alias);
        WorkerBindingSettings cfg = settings ?? RuntimeSettings.Current.WorkerBindings;
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        string normalizedCwd = Path.GetFullPath(fullWorkDir);

        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out WorkerBindingEntry? entry) ||
                string.IsNullOrWhiteSpace(entry.SessionId))
            {
                return new WorkerBindingDecision("cold_start", null, null, 0, 0);
            }

            if (!string.Equals(entry.Channel, channel, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(entry.Model, model, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(entry.Cwd, normalizedCwd, StringComparison.OrdinalIgnoreCase))
            {
                return new WorkerBindingDecision(
                    "rotated_drift",
                    null,
                    "工作目录、通道或模型发生变化，已自动丢弃旧会话并冷启。",
                    entry.DispatchCount,
                    entry.LastInputTokens);
            }

            TimeSpan idle = now - entry.LastUsedAtUtc;
            if (idle > TimeSpan.FromMinutes(Math.Max(1, cfg.IdleTtlMinutes)))
            {
                return new WorkerBindingDecision(
                    "rotated_idle_ttl",
                    null,
                    $"距上次派单已空闲 {idle.TotalMinutes:F1} 分钟（阈值 {cfg.IdleTtlMinutes} 分钟），Prompt Cache 已过保鲜窗，自动丢弃旧会话。",
                    entry.DispatchCount,
                    entry.LastInputTokens);
            }

            if (entry.LastInputTokens > cfg.MaxInputTokens)
            {
                return new WorkerBindingDecision(
                    "rotated_token_budget",
                    null,
                    $"上次输入上下文 {entry.LastInputTokens} tokens 超过阈值 {cfg.MaxInputTokens}，自动丢弃旧会话防止注意力稀释。",
                    entry.DispatchCount,
                    entry.LastInputTokens);
            }

            if (entry.DispatchCount >= cfg.MaxDispatches)
            {
                return new WorkerBindingDecision(
                    "rotated_max_dispatches",
                    null,
                    $"该绑定已连续复用 {entry.DispatchCount} 次（上限 {cfg.MaxDispatches}），自动轮换新会话。",
                    entry.DispatchCount,
                    entry.LastInputTokens);
            }

            return new WorkerBindingDecision(
                "reused",
                entry.SessionId,
                null,
                entry.DispatchCount,
                entry.LastInputTokens);
        }
    }

    public WorkerBindingEntry RecordSuccess(
        string alias,
        string channel,
        string model,
        string fullWorkDir,
        string sessionId,
        long? inputTokens,
        long? cacheReadTokens,
        bool wasReused,
        DateTimeOffset? nowUtc = null,
        int? previousDispatchCount = null)
    {
        string key = NormalizeAndValidateAlias(alias);
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        string normalizedCwd = Path.GetFullPath(fullWorkDir);

        lock (_gate)
        {
            int nextCount = 1;
            if (wasReused)
            {
                if (previousDispatchCount.HasValue && previousDispatchCount.Value > 0)
                {
                    nextCount = previousDispatchCount.Value + 1;
                }
                else if (_entries.TryGetValue(key, out WorkerBindingEntry? existing))
                {
                    nextCount = existing.DispatchCount + 1;
                }
            }

            var updated = new WorkerBindingEntry
            {
                Alias = key,
                Channel = channel,
                Model = model,
                SessionId = sessionId,
                Cwd = normalizedCwd,
                DispatchCount = nextCount,
                LastInputTokens = Math.Max(0, inputTokens ?? 0),
                LastCacheReadTokens = Math.Max(0, cacheReadTokens ?? 0),
                LastUsedAtUtc = now,
                UpdatedAtUtc = now,
            };

            _entries[key] = updated;
            PruneOldestUnsafe(maxEntries: 200);
            SaveToDiskUnsafe();
            return updated.Clone();
        }
    }

    private void PruneOldestUnsafe(int maxEntries)
    {
        if (_entries.Count <= maxEntries) return;
        foreach (string staleKey in _entries.Values
            .OrderByDescending(e => e.LastUsedAtUtc)
            .Skip(maxEntries)
            .Select(e => e.Alias)
            .ToList())
        {
            _entries.Remove(staleKey);
        }
    }

    public bool Invalidate(string alias)
    {
        string key = NormalizeAndValidateAlias(alias);
        lock (_gate)
        {
            bool removed = _entries.Remove(key);
            if (removed) SaveToDiskUnsafe();
            return removed;
        }
    }

    public WorkerBindingEntry? Get(string alias)
    {
        string key = NormalizeAndValidateAlias(alias);
        lock (_gate)
        {
            return _entries.TryGetValue(key, out WorkerBindingEntry? entry) ? entry.Clone() : null;
        }
    }

    private void LoadFromDiskUnsafe()
    {
        if (string.IsNullOrWhiteSpace(_persistPath) || !File.Exists(_persistPath)) return;
        try
        {
            string raw = File.ReadAllText(_persistPath, Utf8NoBom);
            var list = JsonSerializer.Deserialize<List<WorkerBindingEntry>>(raw, JsonOpts);
            if (list is null) return;
            foreach (var item in list)
            {
                if (item is not null && !string.IsNullOrWhiteSpace(item.Alias) && SafeAliasRegex.IsMatch(item.Alias))
                {
                    _entries[item.Alias] = item;
                }
            }
        }
        catch
        {
            // Ignore malformed file on startup
        }
    }

    private void SaveToDiskUnsafe()
    {
        if (string.IsNullOrWhiteSpace(_persistPath)) return;
        try
        {
            string? dir = Path.GetDirectoryName(_persistPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            string tmp = _persistPath + ".tmp";
            string json = JsonSerializer.Serialize(_entries.Values.OrderBy(e => e.Alias, StringComparer.OrdinalIgnoreCase).ToList(), JsonOpts);
            File.WriteAllText(tmp, json, Utf8NoBom);
            File.Move(tmp, _persistPath, overwrite: true);
        }
        catch
        {
            // Persistence failure should not break worker dispatch
        }
    }

    private sealed class BindingLease(WorkerBindingStore store, string key) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                store._inFlight.TryRemove(key, out _);
            }
        }
    }
}
