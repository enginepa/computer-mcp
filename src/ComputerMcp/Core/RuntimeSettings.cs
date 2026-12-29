// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ComputerMcp.Core;

public sealed class EndpointGroupConfig
{
    public static readonly string[] ValidModules = ["file", "search", "shell", "worker", "gui", "upstream"];
    public static readonly string[] ReservedPaths =
    [
        "/ui",
        "/api",
        "/oauth",
        "/health",
        "/approve",
        "/state",
        "/metrics",
        "/authorize",
        "/token",
        "/register",
        "/.well-known",
    ];

    private static readonly Regex SlugRegex = new(@"^/[a-z0-9_-]+$", RegexOptions.Compiled);

    public string Path { get; set; } = "/computer";
    public string Name { get; set; } = "默认端点";
    public bool Enabled { get; set; } = true;
    public List<string> EnabledModules { get; set; } = [.. ValidModules];
    public List<string> DisabledTools { get; set; } = [];
    public bool SafetyGuardEnabled { get; set; } = true;
    public bool InjectWorkspaceRules { get; set; } = true;
    public List<string> AllowedModelPools { get; set; } = [];
    public List<string> AllowedReadRoots { get; set; } = [];

    public static string NormalizePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return string.Empty;
        string trimmed = rawPath.Trim().TrimEnd('/');
        if (!trimmed.StartsWith('/')) trimmed = "/" + trimmed;
        return trimmed.ToLowerInvariant();
    }

    public static bool TryValidatePath(string? rawPath, out string normalized, out string? error)
    {
        normalized = NormalizePath(rawPath);
        if (normalized.Length < 2 || !SlugRegex.IsMatch(normalized))
        {
            error = $"无效分组路径 '{rawPath}'（仅允许 /[a-z0-9_-]+ 单段路径）";
            return false;
        }

        foreach (string reserved in ReservedPaths)
        {
            if (string.Equals(normalized, reserved, StringComparison.OrdinalIgnoreCase))
            {
                error = $"分组路径 '{normalized}' 属于系统保留路径，禁止占用";
                return false;
            }
        }

        error = null;
        return true;
    }

    public static List<EndpointGroupConfig> CreateDefaultGroups() =>
    [
        new EndpointGroupConfig
        {
            Path = "/computer",
            Name = "全能力端",
            Enabled = true,
            EnabledModules = [.. ValidModules],
            DisabledTools = [],
            SafetyGuardEnabled = true,
            InjectWorkspaceRules = true,
            AllowedModelPools = [],
            AllowedReadRoots = [],
        },
        new EndpointGroupConfig
        {
            Path = "/gui",
            Name = "纯 GUI 端",
            Enabled = true,
            EnabledModules = ["gui"],
            DisabledTools = [],
            SafetyGuardEnabled = true,
            InjectWorkspaceRules = false,
            AllowedModelPools = [],
            AllowedReadRoots = [],
        },
    ];

    public bool IsModuleEnabled(string module)
    {
        if (string.IsNullOrWhiteSpace(module)) return false;
        return EnabledModules is not null && EnabledModules.Any(m => string.Equals(m?.Trim(), module.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public bool IsToolAllowed(string toolName, string module)
    {
        if (!IsModuleEnabled(module)) return false;
        if (DisabledTools is null || DisabledTools.Count == 0) return true;
        return !DisabledTools.Any(t => string.Equals(t?.Trim(), toolName, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsModelPoolAllowed(string poolName)
    {
        if (AllowedModelPools is null || AllowedModelPools.Count == 0) return true;
        if (string.IsNullOrWhiteSpace(poolName)) return false;
        return AllowedModelPools.Any(p => string.Equals(p?.Trim(), poolName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public EndpointGroupConfig Clone() => new()
    {
        Path = Path,
        Name = Name,
        Enabled = Enabled,
        EnabledModules = new List<string>(EnabledModules ?? []),
        DisabledTools = new List<string>(DisabledTools ?? []),
        SafetyGuardEnabled = SafetyGuardEnabled,
        InjectWorkspaceRules = InjectWorkspaceRules,
        AllowedModelPools = new List<string>(AllowedModelPools ?? []),
        AllowedReadRoots = new List<string>(AllowedReadRoots ?? []),
    };
}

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
    public int IdleTtlMinutes { get; set; } = 45;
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
                new WorkerTierTarget("agy"),
                new WorkerTierTarget("dsh"),
                new WorkerTierTarget("opencode"),
                new WorkerTierTarget("claude"),
            ]),
        new WorkerTierRoute(
            "deep",
            "深度推理",
            [
                new WorkerTierTarget("agy"),
                new WorkerTierTarget("claude"),
            ]),
        new WorkerTierRoute(
            "free",
            "免费批处理",
            [
                new WorkerTierTarget("dsh"),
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

public sealed class ClientTimeoutOverride
{
    public int? RunCmdTimeoutMs { get; set; }
    public int? WorkerTimeoutMs { get; set; }

    public ClientTimeoutOverride Clone() => new()
    {
        RunCmdTimeoutMs = RunCmdTimeoutMs,
        WorkerTimeoutMs = WorkerTimeoutMs,
    };
}

public sealed class RuntimeSettingsData
{
    public string DefaultShell { get; set; } = "bash";
    public string PreferredScriptRuntime { get; set; } = "python";
    public bool HighRiskConfirmEnabled { get; set; } = true;
    public bool EgressDlpEnabled { get; set; } = true;
    public bool StripSensitiveChildEnvVars { get; set; } = true;
    public List<string> SensitiveReadDenyPaths { get; set; } = [];
    public List<string> CustomRedactionKeywords { get; set; } = [];
    public List<string> PrivacyWindowBlocklist { get; set; } = [];
    public List<string> ProtectedDirectories { get; set; } = [];
    public bool DoubleEscStopEnabled { get; set; } = true;
    public bool EdgeGlowEnabled { get; set; } = true;
    public bool CoachOverlayEnabled { get; set; } = true;
    public int DefaultClickHoldMs { get; set; } = 35;
    public string ScreenshotFormat { get; set; } = "jpeg";
    public int ScreenshotQuality { get; set; } = 75;
    public int ScreenshotMaxWidth { get; set; } = 960;
    public int DefaultRunCmdTimeoutMs { get; set; } = 15_000;
    public int DefaultWorkerTimeoutMs { get; set; } = 12_000;
    public int UserGuardMs { get; set; } = 0;
    public bool SessionProbeEnabled { get; set; } = false;
    public int ApprovalSyncWaitMs { get; set; } = ApprovalQueue.DefaultWaitTimeoutMs;
    public Dictionary<string, ClientTimeoutOverride> ClientTimeoutOverrides { get; set; } = CreateDefaultClientTimeoutOverrides();
    public List<string> GlobalRuleFilenames { get; set; } = ["GEMINI.md", "AGENTS.md"];
    public bool RequireLoginOnLoopback { get; set; } = false;
    public List<string> TrustedWorkspaceRoots { get; set; } = [];
    public bool Paused { get; set; } = false;
    public NotificationSettings Notifications { get; set; } = new();
    public WorkerBindingSettings WorkerBindings { get; set; } = new();
    public WorkerPolicySettings WorkerPolicy { get; set; } = new();
    public List<EndpointGroupConfig> EndpointGroups { get; set; } = EndpointGroupConfig.CreateDefaultGroups();
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public static Dictionary<string, ClientTimeoutOverride> CreateDefaultClientTimeoutOverrides() =>
        new(StringComparer.OrdinalIgnoreCase);

    public RuntimeSettingsData Clone() => new()
    {
        DefaultShell = DefaultShell,
        PreferredScriptRuntime = PreferredScriptRuntime,
        HighRiskConfirmEnabled = HighRiskConfirmEnabled,
        EgressDlpEnabled = EgressDlpEnabled,
        StripSensitiveChildEnvVars = StripSensitiveChildEnvVars,
        SensitiveReadDenyPaths = new List<string>(SensitiveReadDenyPaths ?? []),
        CustomRedactionKeywords = new List<string>(CustomRedactionKeywords ?? []),
        PrivacyWindowBlocklist = new List<string>(PrivacyWindowBlocklist ?? []),
        ProtectedDirectories = new List<string>(ProtectedDirectories ?? []),
        DoubleEscStopEnabled = DoubleEscStopEnabled,
        EdgeGlowEnabled = EdgeGlowEnabled,
        CoachOverlayEnabled = CoachOverlayEnabled,
        DefaultClickHoldMs = DefaultClickHoldMs,
        ScreenshotFormat = ScreenshotFormat,
        ScreenshotQuality = ScreenshotQuality,
        ScreenshotMaxWidth = ScreenshotMaxWidth,
        DefaultRunCmdTimeoutMs = DefaultRunCmdTimeoutMs,
        DefaultWorkerTimeoutMs = DefaultWorkerTimeoutMs,
        UserGuardMs = UserGuardMs,
        SessionProbeEnabled = SessionProbeEnabled,
        ApprovalSyncWaitMs = ApprovalSyncWaitMs,
        ClientTimeoutOverrides = ClientTimeoutOverrides is null
            ? CreateDefaultClientTimeoutOverrides()
            : ClientTimeoutOverrides
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
                .ToDictionary(kv => kv.Key.Trim(), kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase),
        GlobalRuleFilenames = new List<string>(GlobalRuleFilenames ?? ["GEMINI.md", "AGENTS.md"]),
        RequireLoginOnLoopback = RequireLoginOnLoopback,
        TrustedWorkspaceRoots = new List<string>(TrustedWorkspaceRoots ?? []),
        Paused = Paused,
        Notifications = (Notifications ?? new NotificationSettings()).Clone(),
        WorkerBindings = (WorkerBindings ?? new WorkerBindingSettings()).Clone(),
        WorkerPolicy = (WorkerPolicy ?? new WorkerPolicySettings()).Clone(),
        EndpointGroups = (EndpointGroups is null || EndpointGroups.Count == 0
            ? EndpointGroupConfig.CreateDefaultGroups()
            : EndpointGroups.Select(g => g.Clone()).ToList()),
        UpdatedAtUtc = UpdatedAtUtc,
    };
}

public sealed class RuntimeSettingsPatch
{
    public string? DefaultShell { get; set; }
    public string? PreferredScriptRuntime { get; set; }
    public bool? HighRiskConfirmEnabled { get; set; }
    public bool? EgressDlpEnabled { get; set; }
    public bool? StripSensitiveChildEnvVars { get; set; }
    public List<string>? SensitiveReadDenyPaths { get; set; }
    public List<string>? CustomRedactionKeywords { get; set; }
    public List<string>? PrivacyWindowBlocklist { get; set; }
    public List<string>? ProtectedDirectories { get; set; }
    public bool? DoubleEscStopEnabled { get; set; }
    public bool? EdgeGlowEnabled { get; set; }
    public bool? CoachOverlayEnabled { get; set; }
    public int? DefaultClickHoldMs { get; set; }
    public string? ScreenshotFormat { get; set; }
    public int? ScreenshotQuality { get; set; }
    public int? ScreenshotMaxWidth { get; set; }
    public int? DefaultRunCmdTimeoutMs { get; set; }
    public int? DefaultWorkerTimeoutMs { get; set; }
    public int? UserGuardMs { get; set; }
    public bool? SessionProbeEnabled { get; set; }
    public int? ApprovalSyncWaitMs { get; set; }
    public Dictionary<string, ClientTimeoutOverride>? ClientTimeoutOverrides { get; set; }
    public List<string>? GlobalRuleFilenames { get; set; }
    public bool? RequireLoginOnLoopback { get; set; }
    public List<string>? TrustedWorkspaceRoots { get; set; }
    public bool? Paused { get; set; }
    public NotificationSettings? Notifications { get; set; }
    public WorkerBindingSettings? WorkerBindings { get; set; }
    public WorkerPolicySettings? WorkerPolicy { get; set; }
    public List<EndpointGroupConfig>? EndpointGroups { get; set; }
}

/// <summary>
/// Thread-safe, hot-reloadable runtime settings persisted to data/runtime-settings.json.
/// </summary>
public sealed class RuntimeSettings
{
    public static readonly string[] ValidShells = ["bash", "sh", "zsh", "pwsh", "cmd", "direct"];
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

    public bool EgressDlpEnabled
    {
        get { lock (_gate) return _data.EgressDlpEnabled; }
    }

    public bool StripSensitiveChildEnvVars
    {
        get { lock (_gate) return _data.StripSensitiveChildEnvVars; }
    }

    public IReadOnlyList<string> SensitiveReadDenyPaths
    {
        get { lock (_gate) return (_data.SensitiveReadDenyPaths ?? []).ToArray(); }
    }

    public IReadOnlyList<string> CustomRedactionKeywords
    {
        get { lock (_gate) return (_data.CustomRedactionKeywords ?? []).ToArray(); }
    }

    public IReadOnlyList<string> PrivacyWindowBlocklist
    {
        get { lock (_gate) return (_data.PrivacyWindowBlocklist ?? []).ToArray(); }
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

    public string ScreenshotFormat
    {
        get { lock (_gate) return _data.ScreenshotFormat; }
    }

    public int ScreenshotQuality
    {
        get { lock (_gate) return _data.ScreenshotQuality; }
    }

    public int ScreenshotMaxWidth
    {
        get { lock (_gate) return _data.ScreenshotMaxWidth; }
    }

    public int DefaultRunCmdTimeoutMs
    {
        get { lock (_gate) return _data.DefaultRunCmdTimeoutMs; }
    }

    public int DefaultWorkerTimeoutMs
    {
        get { lock (_gate) return _data.DefaultWorkerTimeoutMs; }
    }

    public int UserGuardMs
    {
        get { lock (_gate) return _data.UserGuardMs; }
    }

    public bool SessionProbeEnabled
    {
        get { lock (_gate) return _data.SessionProbeEnabled; }
    }

    public int ApprovalSyncWaitMs
    {
        get { lock (_gate) return _data.ApprovalSyncWaitMs; }
    }

    public IReadOnlyDictionary<string, ClientTimeoutOverride> ClientTimeoutOverrides
    {
        get
        {
            lock (_gate)
            {
                return NormalizeClientTimeoutOverrides(_data.ClientTimeoutOverrides);
            }
        }
    }

    public ClientTimeoutOverride? MatchClientTimeoutOverride(string? clientName)
    {
        if (string.IsNullOrWhiteSpace(clientName)) return null;
        string needle = clientName.Trim();
        lock (_gate)
        {
            if (_data.ClientTimeoutOverrides is null || _data.ClientTimeoutOverrides.Count == 0)
                return null;

            ClientTimeoutOverride? best = null;
            int bestLen = -1;
            foreach (var kv in _data.ClientTimeoutOverrides)
            {
                string pattern = kv.Key?.Trim() ?? string.Empty;
                if (pattern.Length == 0 || kv.Value is null) continue;
                if (needle.Contains(pattern, StringComparison.OrdinalIgnoreCase) && pattern.Length > bestLen)
                {
                    best = kv.Value;
                    bestLen = pattern.Length;
                }
            }
            return best?.Clone();
        }
    }

    public IReadOnlyList<string> GlobalRuleFilenames
    {
        get { lock (_gate) return _data.GlobalRuleFilenames.ToArray(); }
    }

    public bool RequireLoginOnLoopback
    {
        get { lock (_gate) return _data.RequireLoginOnLoopback; }
    }

    public IReadOnlyList<string> TrustedWorkspaceRoots
    {
        get { lock (_gate) return _data.TrustedWorkspaceRoots.ToArray(); }
    }

    public bool IsWorkspaceTrusted(string? targetPath)
    {
        IReadOnlyList<string> roots = TrustedWorkspaceRoots;
        return WorkspaceRulesInjector.IsWorkspaceTrusted(targetPath, roots);
    }

    public IReadOnlyList<EndpointGroupConfig> EndpointGroups
    {
        get
        {
            lock (_gate)
            {
                return (_data.EndpointGroups ?? []).Select(g => g.Clone()).ToList();
            }
        }
    }

    public EndpointGroupConfig? FindEndpointGroup(string? path)
    {
        string norm = EndpointGroupConfig.NormalizePath(path);
        if (norm.Length < 2) return null;
        lock (_gate)
        {
            return _data.EndpointGroups?.FirstOrDefault(g =>
                string.Equals(EndpointGroupConfig.NormalizePath(g.Path), norm, StringComparison.OrdinalIgnoreCase))?.Clone();
        }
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
            if (patch.EgressDlpEnabled.HasValue) next.EgressDlpEnabled = patch.EgressDlpEnabled.Value;
            if (patch.StripSensitiveChildEnvVars.HasValue) next.StripSensitiveChildEnvVars = patch.StripSensitiveChildEnvVars.Value;
            if (patch.SensitiveReadDenyPaths is not null)
            {
                next.SensitiveReadDenyPaths = NormalizeStringList(patch.SensitiveReadDenyPaths);
            }
            if (patch.CustomRedactionKeywords is not null)
            {
                next.CustomRedactionKeywords = NormalizeStringList(patch.CustomRedactionKeywords);
            }
            if (patch.PrivacyWindowBlocklist is not null)
            {
                next.PrivacyWindowBlocklist = NormalizeStringList(patch.PrivacyWindowBlocklist);
            }
            if (patch.DoubleEscStopEnabled.HasValue) next.DoubleEscStopEnabled = patch.DoubleEscStopEnabled.Value;
            if (patch.EdgeGlowEnabled.HasValue) next.EdgeGlowEnabled = patch.EdgeGlowEnabled.Value;
            if (patch.CoachOverlayEnabled.HasValue) next.CoachOverlayEnabled = patch.CoachOverlayEnabled.Value;
            if (patch.Paused.HasValue) next.Paused = patch.Paused.Value;

            if (patch.DefaultClickHoldMs.HasValue)
            {
                next.DefaultClickHoldMs = Math.Clamp(patch.DefaultClickHoldMs.Value, 0, 500);
            }

            if (!string.IsNullOrWhiteSpace(patch.ScreenshotFormat))
            {
                string fmt = patch.ScreenshotFormat.Trim().ToLowerInvariant();
                next.ScreenshotFormat = fmt is "png" ? "png" : "jpeg";
            }

            if (patch.ScreenshotQuality.HasValue)
            {
                next.ScreenshotQuality = Math.Clamp(patch.ScreenshotQuality.Value, 30, 95);
            }

            if (patch.ScreenshotMaxWidth.HasValue)
            {
                int mw = patch.ScreenshotMaxWidth.Value;
                next.ScreenshotMaxWidth = mw <= 0 ? 0 : Math.Clamp(mw, 320, 3840);
            }

            if (patch.DefaultRunCmdTimeoutMs.HasValue)
            {
                next.DefaultRunCmdTimeoutMs = Math.Clamp(patch.DefaultRunCmdTimeoutMs.Value, 1_000, 300_000);
            }

            if (patch.DefaultWorkerTimeoutMs.HasValue)
            {
                next.DefaultWorkerTimeoutMs = Math.Clamp(patch.DefaultWorkerTimeoutMs.Value, 1_000, 300_000);
            }

            if (patch.UserGuardMs.HasValue)
            {
                next.UserGuardMs = Math.Clamp(patch.UserGuardMs.Value, 0, 30_000);
            }

            if (patch.SessionProbeEnabled.HasValue)
            {
                next.SessionProbeEnabled = patch.SessionProbeEnabled.Value;
            }

            if (patch.ApprovalSyncWaitMs.HasValue)
            {
                next.ApprovalSyncWaitMs = Math.Clamp(patch.ApprovalSyncWaitMs.Value, 0, 60_000);
            }

            if (patch.ClientTimeoutOverrides is not null)
            {
                next.ClientTimeoutOverrides = NormalizeClientTimeoutOverrides(patch.ClientTimeoutOverrides);
            }

            if (patch.GlobalRuleFilenames is not null)
            {
                next.GlobalRuleFilenames = NormalizeGlobalRuleFilenames(patch.GlobalRuleFilenames);
            }

            if (patch.RequireLoginOnLoopback.HasValue)
            {
                next.RequireLoginOnLoopback = patch.RequireLoginOnLoopback.Value;
            }

            if (patch.TrustedWorkspaceRoots is not null)
            {
                next.TrustedWorkspaceRoots = NormalizeTrustedWorkspaceRoots(patch.TrustedWorkspaceRoots);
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
            if (patch.EndpointGroups is not null)
            {
                next.EndpointGroups = NormalizeEndpointGroups(patch.EndpointGroups, validateStrict);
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
            EgressDlpEnabled = data.EgressDlpEnabled,
            StripSensitiveChildEnvVars = data.StripSensitiveChildEnvVars,
            SensitiveReadDenyPaths = NormalizeStringList(data.SensitiveReadDenyPaths),
            CustomRedactionKeywords = NormalizeStringList(data.CustomRedactionKeywords),
            PrivacyWindowBlocklist = NormalizeStringList(data.PrivacyWindowBlocklist),
            ProtectedDirectories = (data.ProtectedDirectories ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            DoubleEscStopEnabled = data.DoubleEscStopEnabled,
            EdgeGlowEnabled = data.EdgeGlowEnabled,
            CoachOverlayEnabled = data.CoachOverlayEnabled,
            DefaultClickHoldMs = Math.Clamp(data.DefaultClickHoldMs, 0, 500),
            ScreenshotFormat = string.Equals(data.ScreenshotFormat?.Trim(), "png", StringComparison.OrdinalIgnoreCase) ? "png" : "jpeg",
            ScreenshotQuality = data.ScreenshotQuality <= 0 ? 75 : Math.Clamp(data.ScreenshotQuality, 30, 95),
            ScreenshotMaxWidth = data.ScreenshotMaxWidth <= 0 ? 0 : Math.Clamp(data.ScreenshotMaxWidth, 320, 3840),
            DefaultRunCmdTimeoutMs = data.DefaultRunCmdTimeoutMs <= 0 ? 15_000 : Math.Clamp(data.DefaultRunCmdTimeoutMs, 1_000, 300_000),
            DefaultWorkerTimeoutMs = data.DefaultWorkerTimeoutMs <= 0 ? 12_000 : Math.Clamp(data.DefaultWorkerTimeoutMs, 1_000, 300_000),
            UserGuardMs = Math.Clamp(data.UserGuardMs, 0, 30_000),
            SessionProbeEnabled = data.SessionProbeEnabled,
            ApprovalSyncWaitMs = data.ApprovalSyncWaitMs < 0 ? ApprovalQueue.DefaultWaitTimeoutMs : Math.Clamp(data.ApprovalSyncWaitMs, 0, 60_000),
            ClientTimeoutOverrides = data.ClientTimeoutOverrides is null
                ? RuntimeSettingsData.CreateDefaultClientTimeoutOverrides()
                : NormalizeClientTimeoutOverrides(data.ClientTimeoutOverrides),
            GlobalRuleFilenames = data.GlobalRuleFilenames is null
                ? ["GEMINI.md", "AGENTS.md"]
                : NormalizeGlobalRuleFilenames(data.GlobalRuleFilenames),
            RequireLoginOnLoopback = data.RequireLoginOnLoopback,
            TrustedWorkspaceRoots = NormalizeTrustedWorkspaceRoots(data.TrustedWorkspaceRoots),
            Paused = data.Paused,
            Notifications = NormalizeNotifications(data.Notifications, validateStrict: false),
            WorkerBindings = NormalizeWorkerBindings(data.WorkerBindings),
            WorkerPolicy = NormalizeWorkerPolicy(data.WorkerPolicy),
            EndpointGroups = NormalizeEndpointGroups(data.EndpointGroups, validateStrict: false),
            UpdatedAtUtc = data.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : data.UpdatedAtUtc,
        };
    }

    private static Dictionary<string, ClientTimeoutOverride> NormalizeClientTimeoutOverrides(
        IDictionary<string, ClientTimeoutOverride>? raw)
    {
        var result = new Dictionary<string, ClientTimeoutOverride>(StringComparer.OrdinalIgnoreCase);
        if (raw is null) return result;
        foreach (var kv in raw)
        {
            string key = (kv.Key ?? string.Empty).Trim();
            if (key.Length == 0 || kv.Value is null) continue;
            int? runCmdMs = kv.Value.RunCmdTimeoutMs.HasValue
                ? Math.Clamp(kv.Value.RunCmdTimeoutMs.Value, 1_000, 300_000)
                : null;
            int? workerMs = kv.Value.WorkerTimeoutMs.HasValue
                ? Math.Clamp(kv.Value.WorkerTimeoutMs.Value, 1_000, 300_000)
                : null;
            if (!runCmdMs.HasValue && !workerMs.HasValue) continue;
            result[key] = new ClientTimeoutOverride
            {
                RunCmdTimeoutMs = runCmdMs,
                WorkerTimeoutMs = workerMs,
            };
        }
        return result;
    }

    private static List<string> NormalizeGlobalRuleFilenames(IEnumerable<string>? raw)
    {
        if (raw is null) return ["GEMINI.md", "AGENTS.md"];
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string item in raw)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            string name = Path.GetFileName(item.Trim());
            if (string.IsNullOrWhiteSpace(name) || name is "." or "..") continue;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
            if (seen.Add(name)) result.Add(name);
        }
        return result;
    }

    private static List<string> NormalizeStringList(IEnumerable<string>? raw)
    {
        if (raw is null) return [];
        return raw
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> NormalizeTrustedWorkspaceRoots(IEnumerable<string>? raw)
    {
        if (raw is null) return [];
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string item in raw)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            string trimmed = item.Trim();
            string normalized;
            try
            {
                normalized = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (normalized.Length == 0) normalized = trimmed;
            }
            catch
            {
                normalized = trimmed;
            }
            if (seen.Add(normalized)) result.Add(normalized);
        }
        return result;
    }

    private static List<EndpointGroupConfig> NormalizeEndpointGroups(List<EndpointGroupConfig>? src, bool validateStrict)
    {
        if (src is null)
        {
            return EndpointGroupConfig.CreateDefaultGroups();
        }
        if (src.Count == 0)
        {
            if (validateStrict)
            {
                throw new ArgumentException("至少需要保留一个端点分组");
            }
            return EndpointGroupConfig.CreateDefaultGroups();
        }

        var result = new List<EndpointGroupConfig>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validModuleSet = new HashSet<string>(EndpointGroupConfig.ValidModules, StringComparer.OrdinalIgnoreCase);

        foreach (EndpointGroupConfig? item in src)
        {
            if (item is null) continue;
            if (!EndpointGroupConfig.TryValidatePath(item.Path, out string normPath, out string? err))
            {
                if (validateStrict)
                    throw new ArgumentException(err ?? $"无效分组路径: '{item.Path}'");
                continue;
            }
            if (!seenPaths.Add(normPath))
            {
                if (validateStrict)
                    throw new ArgumentException($"分组路径重复: '{normPath}'");
                continue;
            }

            var modules = (item.EnabledModules ?? [])
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => m.Trim().ToLowerInvariant())
                .Where(m => validModuleSet.Contains(m))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (item.EnabledModules is not null)
            {
                foreach (string rawMod in item.EnabledModules)
                {
                    string mod = rawMod?.Trim().ToLowerInvariant() ?? string.Empty;
                    if (mod.Length > 0 && !validModuleSet.Contains(mod) && validateStrict)
                    {
                        throw new ArgumentException($"分组 '{normPath}' 包含未知模块 '{rawMod}'（允许: {string.Join(", ", EndpointGroupConfig.ValidModules)}）");
                    }
                }
            }

            var disabledTools = (item.DisabledTools ?? [])
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var allowedPools = (item.AllowedModelPools ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim().ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var allowedReadRoots = NormalizeTrustedWorkspaceRoots(item.AllowedReadRoots);

            string name = string.IsNullOrWhiteSpace(item.Name) ? normPath.TrimStart('/') : item.Name.Trim();
            result.Add(new EndpointGroupConfig
            {
                Path = normPath,
                Name = name,
                Enabled = item.Enabled,
                EnabledModules = modules,
                DisabledTools = disabledTools,
                SafetyGuardEnabled = item.SafetyGuardEnabled,
                InjectWorkspaceRules = item.InjectWorkspaceRules,
                AllowedModelPools = allowedPools,
                AllowedReadRoots = allowedReadRoots,
            });
        }

        if (result.Count == 0)
        {
            return EndpointGroupConfig.CreateDefaultGroups();
        }
        return result;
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
