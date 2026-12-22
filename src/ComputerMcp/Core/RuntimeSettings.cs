// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ComputerMcp.Core;

public sealed class NotificationChannelConfig
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = "toast";
    public bool Enabled { get; set; } = true;

    // For mcp
    public string Route { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string ArgsTemplate { get; set; } = string.Empty;

    // For webhook / http (credentials strictly via env var references only)
    public string Url { get; set; } = string.Empty;
    public string Method { get; set; } = "POST";
    public string AuthHeaderName { get; set; } = string.Empty;
    public string AuthEnv { get; set; } = string.Empty;
    public string AuthPrefix { get; set; } = string.Empty;
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string BodyTemplate { get; set; } = string.Empty;

    public NotificationChannelConfig Clone() => new()
    {
        Id = Id,
        Name = Name,
        Type = Type,
        Enabled = Enabled,
        Route = Route,
        ToolName = ToolName,
        ArgsTemplate = ArgsTemplate,
        Url = Url,
        Method = Method,
        AuthHeaderName = AuthHeaderName,
        AuthEnv = AuthEnv,
        AuthPrefix = AuthPrefix,
        Headers = Headers is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(Headers, StringComparer.OrdinalIgnoreCase),
        BodyTemplate = BodyTemplate,
    };
}

public sealed class NotificationSettings
{
    public bool Enabled { get; set; } = true;
    public int MinElapsedSec { get; set; } = 20;
    public List<string> Events { get; set; } = ["job_completed", "job_failed"];
    public List<NotificationChannelConfig> Channels { get; set; } = CreateDefaultChannels();

    public static List<NotificationChannelConfig> CreateDefaultChannels() =>
    [
        new NotificationChannelConfig
        {
            Id = "local-toast",
            Name = "Windows Toast",
            Type = "toast",
            Enabled = true,
        },
    ];

    public NotificationSettings Clone() => new()
    {
        Enabled = Enabled,
        MinElapsedSec = MinElapsedSec,
        Events = new List<string>(Events ?? []),
        Channels = (Channels ?? []).Select(c => c.Clone()).ToList(),
    };
}

public sealed class WorkerBindingSettings
{
    public int IdleTtlMinutes { get; set; } = 10;
    public long MaxInputTokens { get; set; } = 80_000;
    public int MaxDispatches { get; set; } = 8;

    public WorkerBindingSettings Clone() => new()
    {
        IdleTtlMinutes = IdleTtlMinutes,
        MaxInputTokens = MaxInputTokens,
        MaxDispatches = MaxDispatches,
    };
}

public sealed record DiscoveredModelInfo(string Id, string DisplayName);

public sealed record WorkerTierTarget(string Channel, string? Model = null);

public sealed record WorkerTierRoute(string Name, string Description, List<WorkerTierTarget> Targets)
{
    public WorkerTierRoute DeepCopy() => new(
        Name ?? string.Empty,
        Description ?? string.Empty,
        (Targets ?? [])
            .Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Channel))
            .Select(t => new WorkerTierTarget(
                t.Channel.Trim().ToLowerInvariant(),
                string.IsNullOrWhiteSpace(t.Model) ? null : t.Model.Trim()))
            .ToList());
}

public sealed class WorkerPolicySettings
{
    public List<string> DisabledChannels { get; set; } = [];
    public Dictionary<string, List<string>> DisabledModels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> GlobalDisabledModelPatterns { get; set; } = [];
    public Dictionary<string, List<DiscoveredModelInfo>> DiscoveredModelsCache { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTimeOffset? LastModelRefreshUtc { get; set; }
    public List<WorkerTierRoute> Tiers { get; set; } = CreateDefaultTiers();

    public static List<WorkerTierRoute> CreateDefaultTiers() =>
    [
        new WorkerTierRoute(
            "coding",
            "主力编码",
            [
                new WorkerTierTarget("agy", "gemini-helium-high"),
                new WorkerTierTarget("agy", "gemini-4-neon-high"),
                new WorkerTierTarget("dsh-1214"),
                new WorkerTierTarget("opencode"),
            ]),
        new WorkerTierRoute(
            "deep",
            "深度推理",
            [
                new WorkerTierTarget("agy", "gemini-4-hydrogen-high"),
                new WorkerTierTarget("agy", "gemini-helium-xhigh"),
                new WorkerTierTarget("agy", "gemini-4-neon-xhigh"),
            ]),
        new WorkerTierRoute(
            "free",
            "免费批处理",
            [
                new WorkerTierTarget("dsh"),
                new WorkerTierTarget("dsh-1214"),
                new WorkerTierTarget("opencode"),
            ]),
    ];

    public WorkerTierRoute? FindTier(string? tierName)
    {
        if (string.IsNullOrWhiteSpace(tierName))
            return null;

        string target = tierName.Trim();
        List<WorkerTierRoute> routes = (Tiers is null || Tiers.Count == 0) ? CreateDefaultTiers() : Tiers;
        return routes.FirstOrDefault(r =>
            r is not null && string.Equals(r.Name?.Trim(), target, StringComparison.OrdinalIgnoreCase));
    }

    public WorkerPolicySettings Clone()
    {
        var disabledModels = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (DisabledModels is not null)
        {
            foreach (var kv in DisabledModels)
            {
                disabledModels[kv.Key] = kv.Value is null ? [] : new List<string>(kv.Value);
            }
        }

        var cache = new Dictionary<string, List<DiscoveredModelInfo>>(StringComparer.OrdinalIgnoreCase);
        if (DiscoveredModelsCache is not null)
        {
            foreach (var kv in DiscoveredModelsCache)
            {
                cache[kv.Key] = kv.Value is null
                    ? []
                    : kv.Value.Select(m => new DiscoveredModelInfo(m.Id, m.DisplayName)).ToList();
            }
        }

        var tiers = (Tiers is null || Tiers.Count == 0)
            ? CreateDefaultTiers()
            : Tiers.Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Name))
                   .Select(t => t.DeepCopy())
                   .ToList();
        if (tiers.Count == 0)
        {
            tiers = CreateDefaultTiers();
        }

        return new WorkerPolicySettings
        {
            DisabledChannels = DisabledChannels is null ? [] : new List<string>(DisabledChannels),
            DisabledModels = disabledModels,
            GlobalDisabledModelPatterns = GlobalDisabledModelPatterns is null ? [] : new List<string>(GlobalDisabledModelPatterns),
            DiscoveredModelsCache = cache,
            LastModelRefreshUtc = LastModelRefreshUtc,
            Tiers = tiers,
        };
    }

    public bool IsChannelDisabled(string channel)
    {
        if (string.IsNullOrWhiteSpace(channel) || DisabledChannels is null || DisabledChannels.Count == 0)
            return false;

        string target = channel.Trim();
        return DisabledChannels.Any(c => string.Equals(c?.Trim(), target, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsModelDisabled(string channel, string? model, out string? matchedRule)
    {
        matchedRule = null;
        if (string.IsNullOrWhiteSpace(model))
            return false;

        string candidate = model.Trim();

        if (GlobalDisabledModelPatterns is not null)
        {
            foreach (string rawPattern in GlobalDisabledModelPatterns)
            {
                string pattern = rawPattern?.Trim() ?? string.Empty;
                if (pattern.Length > 0 && MatchesWildcard(candidate, pattern))
                {
                    matchedRule = pattern;
                    return true;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(channel) && DisabledModels is not null)
        {
            List<string>? rules = null;
            if (!DisabledModels.TryGetValue(channel.Trim(), out rules))
            {
                foreach (var kv in DisabledModels)
                {
                    if (string.Equals(kv.Key?.Trim(), channel.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        rules = kv.Value;
                        break;
                    }
                }
            }

            if (rules is not null)
            {
                foreach (string rawRule in rules)
                {
                    string rule = rawRule?.Trim() ?? string.Empty;
                    if (rule.Length > 0 && MatchesWildcard(candidate, rule))
                    {
                        matchedRule = rule;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public static bool MatchesWildcard(string value, string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return false;
        if (!pattern.Contains('*'))
            return string.Equals(value, pattern, StringComparison.OrdinalIgnoreCase);

        int vi = 0;
        int pi = 0;
        int starIdx = -1;
        int matchIdx = 0;

        while (vi < value.Length)
        {
            if (pi < pattern.Length && char.ToLowerInvariant(pattern[pi]) == char.ToLowerInvariant(value[vi]))
            {
                pi++;
                vi++;
            }
            else if (pi < pattern.Length && pattern[pi] == '*')
            {
                starIdx = pi++;
                matchIdx = vi;
            }
            else if (starIdx != -1)
            {
                pi = starIdx + 1;
                vi = ++matchIdx;
            }
            else
            {
                return false;
            }
        }

        while (pi < pattern.Length && pattern[pi] == '*')
        {
            pi++;
        }

        return pi == pattern.Length;
    }
}

public sealed class RuntimeSettingsData
{
    public string DefaultShell { get; set; } = "bash";
    public string PreferredScriptRuntime { get; set; } = "python";
    public bool HighRiskConfirmEnabled { get; set; } = true;
    public List<string> ProtectedDirectories { get; set; } = [];
    public bool DoubleEscStopEnabled { get; set; } = true;
    public bool EdgeGlowEnabled { get; set; } = true;
    public bool CoachOverlayEnabled { get; set; } = true;
    public int DefaultClickHoldMs { get; set; } = 35;
    public bool Paused { get; set; } = false;
    public NotificationSettings Notifications { get; set; } = new();
    public WorkerBindingSettings WorkerBindings { get; set; } = new();
    public WorkerPolicySettings WorkerPolicy { get; set; } = new();
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public RuntimeSettingsData Clone() => new()
    {
        DefaultShell = DefaultShell,
        PreferredScriptRuntime = PreferredScriptRuntime,
        HighRiskConfirmEnabled = HighRiskConfirmEnabled,
        ProtectedDirectories = new List<string>(ProtectedDirectories ?? []),
        DoubleEscStopEnabled = DoubleEscStopEnabled,
        EdgeGlowEnabled = EdgeGlowEnabled,
        CoachOverlayEnabled = CoachOverlayEnabled,
        DefaultClickHoldMs = DefaultClickHoldMs,
        Paused = Paused,
        Notifications = (Notifications ?? new NotificationSettings()).Clone(),
        WorkerBindings = (WorkerBindings ?? new WorkerBindingSettings()).Clone(),
        WorkerPolicy = (WorkerPolicy ?? new WorkerPolicySettings()).Clone(),
        UpdatedAtUtc = UpdatedAtUtc,
    };
}

public sealed class RuntimeSettingsPatch
{
    public string? DefaultShell { get; set; }
    public string? PreferredScriptRuntime { get; set; }
    public bool? HighRiskConfirmEnabled { get; set; }
    public List<string>? ProtectedDirectories { get; set; }
    public bool? DoubleEscStopEnabled { get; set; }
    public bool? EdgeGlowEnabled { get; set; }
    public bool? CoachOverlayEnabled { get; set; }
    public int? DefaultClickHoldMs { get; set; }
    public bool? Paused { get; set; }
    public NotificationSettings? Notifications { get; set; }
    public WorkerBindingSettings? WorkerBindings { get; set; }
    public WorkerPolicySettings? WorkerPolicy { get; set; }
}

/// <summary>
/// Thread-safe, hot-reloadable runtime settings persisted to data/runtime-settings.json.
/// </summary>
public sealed class RuntimeSettings
{
    public static readonly string[] ValidShells = ["bash", "pwsh", "cmd", "direct"];
    public static readonly string[] ValidScriptRuntimes = ["python", "node"];
    public static readonly string[] ValidNotificationTypes = ["toast", "mcp", "webhook", "http"];
    public static readonly string[] ValidNotificationMethods = ["POST", "PUT"];

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private static RuntimeSettings _current = new(
        Environment.GetEnvironmentVariable("COMPUTER_MCP_RUNTIME_SETTINGS"),
        persistOnChange: !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("COMPUTER_MCP_RUNTIME_SETTINGS")));

    public static RuntimeSettings Current
    {
        get => Volatile.Read(ref _current);
        set => Volatile.Write(ref _current, value ?? throw new ArgumentNullException(nameof(value)));
    }

    private readonly object _gate = new();
    private readonly string? _persistPath;
    private readonly bool _persistOnChange;
    private RuntimeSettingsData _data = new();

    public event Action<RuntimeSettingsData>? Changed;

    public RuntimeSettings(string? persistPath = null, bool persistOnChange = true)
    {
        _persistPath = string.IsNullOrWhiteSpace(persistPath) ? null : Path.GetFullPath(persistPath);
        _persistOnChange = persistOnChange && _persistPath is not null;
        LoadFromDiskUnsafe();
    }

    public string? PersistPath => _persistPath;

    public RuntimeSettingsData GetSnapshot()
    {
        lock (_gate)
        {
            return _data.Clone();
        }
    }

    public string DefaultShell
    {
        get { lock (_gate) return _data.DefaultShell; }
    }

    public string PreferredScriptRuntime
    {
        get { lock (_gate) return _data.PreferredScriptRuntime; }
    }

    public bool HighRiskConfirmEnabled
    {
        get { lock (_gate) return _data.HighRiskConfirmEnabled; }
    }

    public IReadOnlyList<string> ProtectedDirectories
    {
        get { lock (_gate) return _data.ProtectedDirectories.ToArray(); }
    }

    public bool DoubleEscStopEnabled
    {
        get { lock (_gate) return _data.DoubleEscStopEnabled; }
    }

    public bool EdgeGlowEnabled
    {
        get { lock (_gate) return _data.EdgeGlowEnabled; }
    }

    public bool CoachOverlayEnabled
    {
        get { lock (_gate) return _data.CoachOverlayEnabled; }
    }

    public int DefaultClickHoldMs
    {
        get { lock (_gate) return _data.DefaultClickHoldMs; }
    }

    public bool Paused
    {
        get { lock (_gate) return _data.Paused; }
    }

    public NotificationSettings Notifications
    {
        get { lock (_gate) return _data.Notifications.Clone(); }
    }

    public WorkerBindingSettings WorkerBindings
    {
        get { lock (_gate) return _data.WorkerBindings.Clone(); }
    }

    public WorkerPolicySettings WorkerPolicy
    {
        get { lock (_gate) return _data.WorkerPolicy.Clone(); }
    }

    public RuntimeSettingsData ApplyPatch(RuntimeSettingsPatch patch, bool validateStrict = true)
    {
        RuntimeSettingsData snapshot;
        lock (_gate)
        {
            var next = _data.Clone();

            if (patch.DefaultShell is not null)
            {
                string norm = patch.DefaultShell.Trim().ToLowerInvariant();
                if (!ValidShells.Contains(norm, StringComparer.Ordinal))
                {
                    if (validateStrict)
                        throw new ArgumentException($"无效 defaultShell: '{patch.DefaultShell}'（允许: {string.Join(", ", ValidShells)}）");
                    norm = "bash";
                }
                next.DefaultShell = norm;
            }

            if (patch.PreferredScriptRuntime is not null)
            {
                string norm = patch.PreferredScriptRuntime.Trim().ToLowerInvariant();
                if (!ValidScriptRuntimes.Contains(norm, StringComparer.Ordinal))
                {
                    if (validateStrict)
                        throw new ArgumentException($"无效 preferredScriptRuntime: '{patch.PreferredScriptRuntime}'（允许: {string.Join(", ", ValidScriptRuntimes)}）");
                    norm = "python";
                }
                next.PreferredScriptRuntime = norm;
            }

            if (patch.HighRiskConfirmEnabled.HasValue) next.HighRiskConfirmEnabled = patch.HighRiskConfirmEnabled.Value;
            if (patch.DoubleEscStopEnabled.HasValue) next.DoubleEscStopEnabled = patch.DoubleEscStopEnabled.Value;
            if (patch.EdgeGlowEnabled.HasValue) next.EdgeGlowEnabled = patch.EdgeGlowEnabled.Value;
            if (patch.CoachOverlayEnabled.HasValue) next.CoachOverlayEnabled = patch.CoachOverlayEnabled.Value;
            if (patch.Paused.HasValue) next.Paused = patch.Paused.Value;

            if (patch.DefaultClickHoldMs.HasValue)
            {
                next.DefaultClickHoldMs = Math.Clamp(patch.DefaultClickHoldMs.Value, 0, 500);
            }

            if (patch.Notifications is not null)
            {
                next.Notifications = NormalizeNotifications(patch.Notifications, validateStrict);
            }
            if (patch.WorkerBindings is not null)
            {
                next.WorkerBindings = NormalizeWorkerBindings(patch.WorkerBindings);
            }
            if (patch.WorkerPolicy is not null)
            {
                next.WorkerPolicy = NormalizeWorkerPolicy(patch.WorkerPolicy);
            }

            if (patch.ProtectedDirectories is not null)
            {
                next.ProtectedDirectories = patch.ProtectedDirectories
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Select(p => p.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            next.UpdatedAtUtc = DateTimeOffset.UtcNow;
            _data = next;
            if (_persistOnChange)
            {
                SaveToDiskUnsafe(_data);
            }
            snapshot = _data.Clone();
        }

        Changed?.Invoke(snapshot);
        return snapshot;
    }

    public void Reload()
    {
        RuntimeSettingsData snapshot;
        lock (_gate)
        {
            LoadFromDiskUnsafe();
            snapshot = _data.Clone();
        }
        Changed?.Invoke(snapshot);
    }

    private void LoadFromDiskUnsafe()
    {
        if (string.IsNullOrWhiteSpace(_persistPath) || !File.Exists(_persistPath))
        {
            _data = new RuntimeSettingsData();
            return;
        }

        try
        {
            string raw = File.ReadAllText(_persistPath, Utf8NoBom);
            var loaded = JsonSerializer.Deserialize<RuntimeSettingsData>(raw, JsonOpts);
            _data = Normalize(loaded ?? new RuntimeSettingsData());
        }
        catch
        {
            _data = new RuntimeSettingsData();
        }
    }

    private static RuntimeSettingsData Normalize(RuntimeSettingsData data)
    {
        string shell = (data.DefaultShell ?? "bash").Trim().ToLowerInvariant();
        if (!ValidShells.Contains(shell, StringComparer.Ordinal)) shell = "bash";

        string rt = (data.PreferredScriptRuntime ?? "python").Trim().ToLowerInvariant();
        if (!ValidScriptRuntimes.Contains(rt, StringComparer.Ordinal)) rt = "python";

        return new RuntimeSettingsData
        {
            DefaultShell = shell,
            PreferredScriptRuntime = rt,
            HighRiskConfirmEnabled = data.HighRiskConfirmEnabled,
            ProtectedDirectories = (data.ProtectedDirectories ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            DoubleEscStopEnabled = data.DoubleEscStopEnabled,
            EdgeGlowEnabled = data.EdgeGlowEnabled,
            CoachOverlayEnabled = data.CoachOverlayEnabled,
            DefaultClickHoldMs = Math.Clamp(data.DefaultClickHoldMs, 0, 500),
            Paused = data.Paused,
            Notifications = NormalizeNotifications(data.Notifications, validateStrict: false),
            WorkerBindings = NormalizeWorkerBindings(data.WorkerBindings),
            WorkerPolicy = NormalizeWorkerPolicy(data.WorkerPolicy),
            UpdatedAtUtc = data.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : data.UpdatedAtUtc,
        };
    }

    private static WorkerPolicySettings NormalizeWorkerPolicy(WorkerPolicySettings? src)
    {
        if (src is null) return new WorkerPolicySettings();

        var disabledChannels = (src.DisabledChannels ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var disabledModels = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (src.DisabledModels is not null)
        {
            foreach (var kv in src.DisabledModels)
            {
                string ch = (kv.Key ?? string.Empty).Trim().ToLowerInvariant();
                if (ch.Length == 0 || kv.Value is null) continue;
                var list = kv.Value
                    .Where(m => !string.IsNullOrWhiteSpace(m))
                    .Select(m => m.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (list.Count > 0)
                {
                    if (disabledModels.TryGetValue(ch, out var existing))
                    {
                        foreach (string item in list)
                        {
                            if (!existing.Contains(item, StringComparer.OrdinalIgnoreCase))
                                existing.Add(item);
                        }
                    }
                    else
                    {
                        disabledModels[ch] = list;
                    }
                }
            }
        }

        var globalPatterns = (src.GlobalDisabledModelPatterns ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var cache = new Dictionary<string, List<DiscoveredModelInfo>>(StringComparer.OrdinalIgnoreCase);
        if (src.DiscoveredModelsCache is not null)
        {
            foreach (var kv in src.DiscoveredModelsCache)
            {
                string ch = (kv.Key ?? string.Empty).Trim().ToLowerInvariant();
                if (ch.Length == 0 || kv.Value is null) continue;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var models = new List<DiscoveredModelInfo>();
                foreach (var m in kv.Value)
                {
                    if (m is null || string.IsNullOrWhiteSpace(m.Id)) continue;
                    string id = m.Id.Trim();
                    if (!seen.Add(id)) continue;
                    string display = string.IsNullOrWhiteSpace(m.DisplayName) ? id : m.DisplayName.Trim();
                    models.Add(new DiscoveredModelInfo(id, display));
                }
                cache[ch] = models;
            }
        }

        var tiers = new List<WorkerTierRoute>();
        if (src.Tiers is not null && src.Tiers.Count > 0)
        {
            var seenTierNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tier in src.Tiers)
            {
                if (tier is null || string.IsNullOrWhiteSpace(tier.Name)) continue;
                string normName = tier.Name.Trim().ToLowerInvariant();
                if (!seenTierNames.Add(normName)) continue;

                var targets = new List<WorkerTierTarget>();
                if (tier.Targets is not null)
                {
                    foreach (var target in tier.Targets)
                    {
                        if (target is null || string.IsNullOrWhiteSpace(target.Channel)) continue;
                        string ch = target.Channel.Trim().ToLowerInvariant();
                        string? model = string.IsNullOrWhiteSpace(target.Model) ? null : target.Model.Trim();
                        targets.Add(new WorkerTierTarget(ch, model));
                    }
                }

                tiers.Add(new WorkerTierRoute(normName, (tier.Description ?? string.Empty).Trim(), targets));
            }
        }
        if (tiers.Count == 0)
        {
            tiers = WorkerPolicySettings.CreateDefaultTiers();
        }

        return new WorkerPolicySettings
        {
            DisabledChannels = disabledChannels,
            DisabledModels = disabledModels,
            GlobalDisabledModelPatterns = globalPatterns,
            DiscoveredModelsCache = cache,
            LastModelRefreshUtc = src.LastModelRefreshUtc,
            Tiers = tiers,
        };
    }

    private static WorkerBindingSettings NormalizeWorkerBindings(WorkerBindingSettings? src)
    {
        if (src is null) return new WorkerBindingSettings();
        return new WorkerBindingSettings
        {
            IdleTtlMinutes = Math.Clamp(src.IdleTtlMinutes, 1, 1440),
            MaxInputTokens = Math.Clamp(src.MaxInputTokens, 4_000, 1_000_000),
            MaxDispatches = Math.Clamp(src.MaxDispatches, 1, 100),
        };
    }

    private static NotificationSettings NormalizeNotifications(NotificationSettings? src, bool validateStrict)
    {
        if (src is null)
        {
            return new NotificationSettings();
        }

        var events = src.Events is null
            ? ["job_completed", "job_failed"]
            : src.Events
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim().ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var channels = new List<NotificationChannelConfig>();

        List<NotificationChannelConfig> rawChannels = src.Channels ?? NotificationSettings.CreateDefaultChannels();
        int idx = 0;
        foreach (NotificationChannelConfig? ch in rawChannels)
        {
            if (ch is null) continue;
            idx++;

            string type = (ch.Type ?? "toast").Trim().ToLowerInvariant();
            bool enabled = ch.Enabled;
            if (!ValidNotificationTypes.Contains(type, StringComparer.Ordinal))
            {
                if (validateStrict)
                    throw new ArgumentException($"无效通知通道 type: '{ch.Type}'（允许: {string.Join(", ", ValidNotificationTypes)}）");
                type = "http";
                enabled = false;
            }

            string method = (ch.Method ?? "POST").Trim().ToUpperInvariant();
            if (!ValidNotificationMethods.Contains(method, StringComparer.Ordinal))
            {
                method = "POST";
            }

            string baseId = (ch.Id ?? string.Empty).Trim();
            if (baseId.Length == 0)
            {
                baseId = $"{type}-{idx}";
            }

            string uniqueId = baseId;
            int suffix = 2;
            while (!seenIds.Add(uniqueId))
            {
                uniqueId = $"{baseId}-{suffix}";
                suffix++;
            }

            string name = (ch.Name ?? string.Empty).Trim();
            if (name.Length == 0) name = uniqueId;

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (ch.Headers is not null)
            {
                foreach (var kv in ch.Headers)
                {
                    string k = (kv.Key ?? string.Empty).Trim();
                    if (k.Length == 0) continue;
                    headers[k] = (kv.Value ?? string.Empty).Trim();
                }
            }

            channels.Add(new NotificationChannelConfig
            {
                Id = uniqueId,
                Name = name,
                Type = type,
                Enabled = enabled,
                Route = (ch.Route ?? string.Empty).Trim(),
                ToolName = (ch.ToolName ?? string.Empty).Trim(),
                ArgsTemplate = (ch.ArgsTemplate ?? string.Empty).Trim(),
                Url = (ch.Url ?? string.Empty).Trim(),
                Method = method,
                AuthHeaderName = (ch.AuthHeaderName ?? string.Empty).Trim(),
                AuthEnv = (ch.AuthEnv ?? string.Empty).Trim(),
                AuthPrefix = (ch.AuthPrefix ?? string.Empty).Trim(),
                Headers = headers,
                BodyTemplate = (ch.BodyTemplate ?? string.Empty).Trim(),
            });
        }

        return new NotificationSettings
        {
            Enabled = src.Enabled,
            MinElapsedSec = Math.Clamp(src.MinElapsedSec, 0, 86400),
            Events = events,
            Channels = channels,
        };
    }

    private void SaveToDiskUnsafe(RuntimeSettingsData data)
    {
        if (string.IsNullOrWhiteSpace(_persistPath)) return;
        string? dir = Path.GetDirectoryName(_persistPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

        string tmpPath = _persistPath + ".tmp";
        string json = JsonSerializer.Serialize(data, JsonOpts);
        File.WriteAllText(tmpPath, json, Utf8NoBom);
        File.Move(tmpPath, _persistPath, overwrite: true);
    }
}
