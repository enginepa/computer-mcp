// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ComputerMcp.Core;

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
}

/// <summary>
/// Thread-safe, hot-reloadable runtime settings persisted to data/runtime-settings.json.
/// </summary>
public sealed class RuntimeSettings
{
    public static readonly string[] ValidShells = ["bash", "pwsh", "cmd", "direct"];
    public static readonly string[] ValidScriptRuntimes = ["python", "node"];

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
            UpdatedAtUtc = data.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : data.UpdatedAtUtc,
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
