// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ComputerMcp.Core;

public sealed record ShellProbeEntry(
    string Name,
    string Label,
    bool Available,
    string? Path,
    string? Version);

public sealed record CliProbeEntry(
    string Name,
    bool Available,
    string? Path,
    string? Version,
    bool IsWorkerPool = false);

public sealed record ToolProbeEntry(
    string Name,
    bool Available,
    string? Path,
    string? Version,
    string ImpactWhenMissing,
    string ScoopInstall,
    string WingetInstall);

public sealed record EnvironmentReport(
    DateTimeOffset ProbedAtUtc,
    IReadOnlyList<ShellProbeEntry> Shells,
    IReadOnlyList<ShellProbeEntry> ScriptRuntimes,
    IReadOnlyList<CliProbeEntry> Clis,
    IReadOnlyList<string> AvailableWorkerPools,
    IReadOnlyList<ToolProbeEntry> Tools,
    string CompactSummary,
    string OsSummary = "");

public sealed record EnvironmentDelta(
    long PreviousEpoch,
    long CurrentEpoch,
    string Summary);

/// <summary>
/// Three-layer local environment probe:
/// 1) Shells (execution carriers + preferred script runtimes)
/// 2) CLIs (external capability tools &amp; worker pools)
/// 3) Tools (optional accelerators with degradation impact &amp; install commands; never bundled)
/// </summary>
public sealed class EnvironmentProbe
{
    public static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromMinutes(5);
    private const int MaxEpochHistory = 16;

    private static readonly Regex VersionRegex = new(@"\d+\.\d+(?:\.\d+)?", RegexOptions.Compiled);
    private static readonly Lazy<EnvironmentProbe> SharedInstance = new(() => new EnvironmentProbe());

    private readonly Func<EnvironmentReport> _probeFunc;
    private readonly TimeSpan _cacheTtl;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly Dictionary<long, EnvironmentReport> _epochHistory = new();
    private readonly Queue<long> _epochOrder = new();
    private EnvironmentReport? _cached;
    private string? _cachedFingerprint;
    private long _lastProbedAtUtcTicks;
    private long _envEpoch;

    public static EnvironmentProbe Current => SharedInstance.Value;

    public long EnvEpoch => Interlocked.Read(ref _envEpoch);

    public EnvironmentProbe(
        Func<EnvironmentReport>? customProbe = null,
        TimeSpan? cacheTtl = null,
        Func<DateTimeOffset>? clock = null)
    {
        _probeFunc = customProbe ?? RunSystemProbe;
        _cacheTtl = cacheTtl ?? DefaultCacheTtl;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public EnvironmentReport GetReport()
    {
        EnvironmentReport? snap = Volatile.Read(ref _cached);
        if (snap is not null && !IsExpired(Volatile.Read(ref _lastProbedAtUtcTicks)))
        {
            return snap;
        }

        lock (_gate)
        {
            if (_cached is not null && !IsExpired(_lastProbedAtUtcTicks))
            {
                return _cached;
            }

            EnvironmentReport fresh = _probeFunc();
            ApplyProbeResultLocked(fresh);
            return fresh;
        }
    }

    public EnvironmentReport Refresh()
    {
        lock (_gate)
        {
            EnvironmentReport fresh = _probeFunc();
            ApplyProbeResultLocked(fresh);
            return fresh;
        }
    }

    public EnvironmentDelta? CheckDrift(long lastKnownEpoch)
    {
        long currentEpoch = EnvEpoch;
        if (lastKnownEpoch == currentEpoch) return null;

        EnvironmentReport? current;
        EnvironmentReport? previous = null;
        lock (_gate)
        {
            current = _cached;
            if (lastKnownEpoch > 0)
            {
                _epochHistory.TryGetValue(lastKnownEpoch, out previous);
            }
        }

        if (current is null) return null;

        string summary = lastKnownEpoch == 0
            ? BuildCompactSummaryForReport(current)
            : ComputeDeltaSummary(previous, current);

        return new EnvironmentDelta(lastKnownEpoch, currentEpoch, summary);
    }

    public static string ComputeDeltaSummary(EnvironmentReport? previous, EnvironmentReport current)
    {
        if (previous is null)
        {
            return BuildCompactSummaryForReport(current);
        }

        var parts = new List<string>();

        string prevOs = (previous.OsSummary ?? string.Empty).Trim();
        string currOs = (current.OsSummary ?? string.Empty).Trim();
        if (!string.Equals(prevOs, currOs, StringComparison.Ordinal))
        {
            parts.Add($"os:{prevOs}->{currOs}");
        }

        AppendEntryDiffs(
            parts,
            "shell",
            previous.Shells.Select(s => (s.Name, s.Available, s.Version)),
            current.Shells.Select(s => (s.Name, s.Available, s.Version)));
        AppendEntryDiffs(
            parts,
            "script",
            previous.ScriptRuntimes.Select(s => (s.Name, s.Available, s.Version)),
            current.ScriptRuntimes.Select(s => (s.Name, s.Available, s.Version)));
        AppendEntryDiffs(
            parts,
            "cli",
            previous.Clis.Select(c => (c.Name, c.Available, c.Version)),
            current.Clis.Select(c => (c.Name, c.Available, c.Version)));
        AppendEntryDiffs(
            parts,
            "tool",
            previous.Tools.Select(t => (t.Name, t.Available, t.Version)),
            current.Tools.Select(t => (t.Name, t.Available, t.Version)));

        var prevPools = NormalizeWorkerPools(previous.AvailableWorkerPools);
        var currPools = NormalizeWorkerPools(current.AvailableWorkerPools);
        if (!prevPools.SequenceEqual(currPools, StringComparer.Ordinal))
        {
            parts.Add($"pools=[{string.Join(",", currPools)}]");
        }

        return parts.Count == 0 ? "unchanged" : string.Join(" ", parts);
    }

    private bool IsExpired(long lastProbedUtcTicks)
    {
        if (_cacheTtl <= TimeSpan.Zero) return false;
        return _clock().UtcTicks - lastProbedUtcTicks >= _cacheTtl.Ticks;
    }

    private void ApplyProbeResultLocked(EnvironmentReport fresh)
    {
        string fingerprint = ComputeFingerprint(fresh);
        Volatile.Write(ref _lastProbedAtUtcTicks, _clock().UtcTicks);
        Volatile.Write(ref _cached, fresh);

        if (_cachedFingerprint is null || !string.Equals(_cachedFingerprint, fingerprint, StringComparison.Ordinal))
        {
            _cachedFingerprint = fingerprint;
            long epoch = Interlocked.Increment(ref _envEpoch);
            _epochHistory[epoch] = fresh;
            _epochOrder.Enqueue(epoch);
            while (_epochOrder.Count > MaxEpochHistory)
            {
                long oldest = _epochOrder.Dequeue();
                _epochHistory.Remove(oldest);
            }
        }
    }

    private static string ComputeFingerprint(EnvironmentReport report)
    {
        var sb = new System.Text.StringBuilder(256);
        sb.Append("os\u001f").Append((report.OsSummary ?? string.Empty).Trim());
        AppendFingerprintSection(sb, "shells", report.Shells.Select(s => (s.Name, s.Available, s.Version)));
        AppendFingerprintSection(sb, "scripts", report.ScriptRuntimes.Select(s => (s.Name, s.Available, s.Version)));
        AppendFingerprintSection(sb, "clis", report.Clis.Select(c => (c.Name, c.Available, c.Version)));
        AppendFingerprintSection(sb, "tools", report.Tools.Select(t => (t.Name, t.Available, t.Version)));

        sb.Append("\u001epools\u001f");
        var pools = NormalizeWorkerPools(report.AvailableWorkerPools);
        for (int i = 0; i < pools.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(pools[i]);
        }

        return sb.ToString();
    }

    private static void AppendFingerprintSection(
        System.Text.StringBuilder sb,
        string section,
        IEnumerable<(string Name, bool Available, string? Version)> entries)
    {
        sb.Append('\u001e').Append(section).Append('\u001f');
        var ordered = entries
            .Select(e => (
                Name: (e.Name ?? string.Empty).Trim().ToLowerInvariant(),
                e.Available,
                Version: e.Available ? (e.Version ?? string.Empty).Trim() : string.Empty))
            .OrderBy(e => e.Name, StringComparer.Ordinal)
            .ThenBy(e => e.Available)
            .ThenBy(e => e.Version, StringComparer.Ordinal);

        bool first = true;
        foreach (var entry in ordered)
        {
            if (!first) sb.Append('\u001d');
            first = false;
            sb.Append(entry.Name)
              .Append('\u001c')
              .Append(entry.Available ? '1' : '0')
              .Append('\u001c')
              .Append(entry.Version);
        }
    }

    private static List<string> NormalizeWorkerPools(IReadOnlyList<string> pools) =>
        pools
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

    private static void AppendEntryDiffs(
        List<string> parts,
        string dimensionPrefix,
        IEnumerable<(string Name, bool Available, string? Version)> previous,
        IEnumerable<(string Name, bool Available, string? Version)> current)
    {
        var prevMap = BuildAvailabilityMap(previous);
        var currMap = BuildAvailabilityMap(current);

        var allNames = prevMap.Keys
            .Union(currMap.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

        foreach (string name in allNames)
        {
            bool hadPrev = prevMap.TryGetValue(name, out var prevState);
            bool hasCurr = currMap.TryGetValue(name, out var currState);

            bool prevAvail = hadPrev && prevState.Available;
            bool currAvail = hasCurr && currState.Available;
            string displayName = hasCurr ? currState.DisplayName : prevState.DisplayName;

            if (!prevAvail && currAvail)
            {
                parts.Add($"+{dimensionPrefix}:{displayName}");
            }
            else if (prevAvail && !currAvail)
            {
                parts.Add($"-{dimensionPrefix}:{displayName}");
            }
            else if (prevAvail && currAvail && !string.Equals(prevState.Version, currState.Version, StringComparison.Ordinal))
            {
                string pv = string.IsNullOrEmpty(prevState.Version) ? "none" : prevState.Version;
                string cv = string.IsNullOrEmpty(currState.Version) ? "none" : currState.Version;
                parts.Add($"~{dimensionPrefix}:{displayName}:{pv}->{cv}");
            }
        }
    }

    private static Dictionary<string, (string DisplayName, bool Available, string Version)> BuildAvailabilityMap(
        IEnumerable<(string Name, bool Available, string? Version)> entries)
    {
        var map = new Dictionary<string, (string DisplayName, bool Available, string Version)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            string name = (entry.Name ?? string.Empty).Trim();
            if (name.Length == 0) continue;
            string ver = entry.Available ? (entry.Version ?? string.Empty).Trim() : string.Empty;
            map[name] = (name, entry.Available, ver);
        }
        return map;
    }

    private static string BuildCompactSummaryForReport(EnvironmentReport report)
    {
        if (!string.IsNullOrWhiteSpace(report.CompactSummary))
        {
            return report.CompactSummary;
        }

        string os = !string.IsNullOrWhiteSpace(report.OsSummary) ? report.OsSummary : DetectOsSummary();
        return BuildCompactSummary(
            report.Shells,
            report.ScriptRuntimes,
            report.Clis,
            report.AvailableWorkerPools,
            report.Tools,
            os,
            RuntimeSettings.Current.DefaultShell,
            RuntimeSettings.Current.PreferredScriptRuntime);
    }

    public string OsSummary
    {
        get
        {
            string os = GetReport().OsSummary;
            return !string.IsNullOrWhiteSpace(os) ? os : DetectOsSummary();
        }
    }

    public string BuildCompactSummary(RuntimeSettings? settings = null)
    {
        EnvironmentReport report = GetReport();
        RuntimeSettings effective = settings ?? RuntimeSettings.Current;
        string os = !string.IsNullOrWhiteSpace(report.OsSummary) ? report.OsSummary : DetectOsSummary();
        return BuildCompactSummary(
            report.Shells,
            report.ScriptRuntimes,
            report.Clis,
            report.AvailableWorkerPools,
            report.Tools,
            os,
            effective.DefaultShell,
            effective.PreferredScriptRuntime);
    }

    public string BuildShortRuntimeHint(RuntimeSettings? settings = null)
    {
        EnvironmentReport report = GetReport();
        RuntimeSettings effective = settings ?? RuntimeSettings.Current;
        string os = !string.IsNullOrWhiteSpace(report.OsSummary) ? report.OsSummary : DetectOsSummary();
        return $"{os}; default sh={effective.DefaultShell}, script={effective.PreferredScriptRuntime}";
    }

    public static string DetectOsSummary(Version? version = null, Architecture? architecture = null)
    {
        Version ver = version ?? Environment.OSVersion.Version;
        Architecture arch = architecture ?? RuntimeInformation.OSArchitecture;

        string osName;
        if (version is not null || OperatingSystem.IsWindows())
        {
            if (ver.Major == 10 && ver.Build >= 22000)
                osName = "Win11";
            else if (ver.Major == 10)
                osName = "Win10";
            else
                osName = $"Win{ver.Major}.{ver.Minor}";
        }
        else if (OperatingSystem.IsLinux())
        {
            bool isAndroid = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANDROID_ROOT"))
                || File.Exists("/system/build.prop")
                || RuntimeInformation.RuntimeIdentifier.Contains("bionic", StringComparison.OrdinalIgnoreCase);
            osName = isAndroid ? "Android" : "Linux";
        }
        else if (OperatingSystem.IsMacOS())
        {
            osName = "macOS";
        }
        else
        {
            osName = $"OS{ver.Major}.{ver.Minor}";
        }

        string archName = arch switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            Architecture.Arm => "arm",
            _ => arch.ToString().ToLowerInvariant(),
        };

        return $"{osName}-{archName}";
    }

    public static string? ResolveAgyPath(
        Func<string, string?>? findOnPath = null,
        string? localAppData = null,
        Func<string, bool>? fileExists = null)
    {
        Func<string, string?> finder = findOnPath ?? ProcessJobManager.FindOnPath;
        Func<string, bool> exists = fileExists ?? File.Exists;

        if (OperatingSystem.IsWindows() || localAppData is not null)
        {
            string? onPath = finder("agy.exe") ?? finder("agy.cmd");
            if (!string.IsNullOrWhiteSpace(onPath)) return onPath;

            string appData = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(appData)) return null;

            string fallback = Path.Combine(appData, "agy", "bin", "agy.exe");
            return exists(fallback) ? fallback : null;
        }

        string? unixOnPath = finder("agy");
        if (!string.IsNullOrWhiteSpace(unixOnPath)) return unixOnPath;

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] unixFallbacks =
        [
            string.IsNullOrWhiteSpace(home) ? string.Empty : Path.Combine(home, ".local", "bin", "agy"),
            "/data/local/tmp/agyd/bin/agy",
            "/data/data/com.termux/files/usr/bin/agy",
        ];
        foreach (string c in unixFallbacks)
        {
            if (!string.IsNullOrWhiteSpace(c) && exists(c)) return c;
        }
        return null;
    }

    public static string BuildCompactSummary(
        IReadOnlyList<ShellProbeEntry> shells,
        IReadOnlyList<CliProbeEntry> clis,
        IReadOnlyList<string> workerPools,
        IReadOnlyList<ToolProbeEntry> tools)
    {
        return BuildCompactSummary(
            shells,
            scriptRuntimes: [],
            clis,
            workerPools,
            tools,
            DetectOsSummary(),
            defaultShell: RuntimeSettings.Current.DefaultShell,
            preferredScriptRuntime: RuntimeSettings.Current.PreferredScriptRuntime);
    }

    public static string BuildCompactSummary(
        IReadOnlyList<ShellProbeEntry> shells,
        IReadOnlyList<ShellProbeEntry> scriptRuntimes,
        IReadOnlyList<CliProbeEntry> clis,
        IReadOnlyList<string> workerPools,
        IReadOnlyList<ToolProbeEntry> tools,
        string osSummary,
        string? defaultShell,
        string? preferredScriptRuntime)
    {
        string osPart = !string.IsNullOrWhiteSpace(osSummary) ? osSummary : DetectOsSummary();
        string shList = FormatActiveList(shells, defaultShell, "direct");
        string scriptPart = scriptRuntimes.Count > 0
            ? $"|script:{FormatActiveList(scriptRuntimes, preferredScriptRuntime, "none")}"
            : string.Empty;

        string cliList = string.Join("/", clis.Where(c => c.Available && !c.IsWorkerPool).Select(c => c.Name));
        string poolList = workerPools.Count > 0 ? string.Join("/", workerPools) : "none";
        string toolList = string.Join("/", tools.Where(t => t.Available).Select(t => t.Name));
        string missingTools = string.Join("/", tools.Where(t => !t.Available).Select(t => t.Name));

        string toolsPart = string.IsNullOrEmpty(missingTools)
            ? $"tools:{toolList}"
            : $"tools:{(string.IsNullOrEmpty(toolList) ? "none" : toolList)}(missing:{missingTools})";

        return $"Env[os:{osPart}|sh:{shList}{scriptPart}|cli:{(string.IsNullOrEmpty(cliList) ? "none" : cliList)}|workers:{poolList}|{toolsPart}]";
    }

    private static string FormatActiveList(IReadOnlyList<ShellProbeEntry> entries, string? activeName, string emptyFallback)
    {
        var available = entries.Where(e => e.Available).Select(e => e.Name).ToList();
        if (available.Count == 0) return emptyFallback;

        string? active = string.IsNullOrWhiteSpace(activeName)
            ? null
            : available.FirstOrDefault(n => string.Equals(n, activeName.Trim(), StringComparison.OrdinalIgnoreCase));

        if (active is null)
        {
            return string.Join("/", available);
        }

        var others = available.Where(n => !string.Equals(n, active, StringComparison.OrdinalIgnoreCase)).ToList();
        return others.Count > 0 ? $"{active}*({string.Join("/", others)})" : $"{active}*";
    }

    public static EnvironmentReport RunSystemProbe()
    {
        bool isWindows = OperatingSystem.IsWindows();
        string? bashPath = ProcessJobManager.ResolveGitBashPath();
        string? shPath = isWindows ? null : ProcessJobManager.ResolvePosixShellPath();
        string? zshPath = isWindows ? null : ProcessJobManager.ResolveZshPath();
        string? pwshPath = ProcessJobManager.FindExecutableOnPath("pwsh");
        string? cmdPath = isWindows ? ProcessJobManager.FindOnPath("cmd.exe") : null;
        string? gitPath = ProcessJobManager.FindExecutableOnPath("git");
        string? ghPath = ProcessJobManager.FindExecutableOnPath("gh");
        string? dotnetPath = ProcessJobManager.FindExecutableOnPath("dotnet");
        string? pythonPath = isWindows
            ? ProcessJobManager.FindExecutableOnPath("python", "py")
            : ProcessJobManager.FindExecutableOnPath("python3", "python");
        string? uvPath = ProcessJobManager.FindExecutableOnPath("uv");
        string? nodePath = ProcessJobManager.FindExecutableOnPath("node");
        string? agyPath = ResolveAgyPath();
        string? dshPath = ProcessJobManager.FindExecutableOnPath("dsh");
        string? opencodePath = ProcessJobManager.FindExecutableOnPath("opencode");
        string? claudePath = ProcessJobManager.FindExecutableOnPath("claude");
        string? rgPath = ProcessJobManager.FindExecutableOnPath("rg");
        string? fdPath = ProcessJobManager.FindExecutableOnPath("fd");
        string? jqPath = ProcessJobManager.FindExecutableOnPath("jq");

        // Probe versions with bounded concurrency and generous timeout so cold runtimes (dotnet/node) never drop out
        var probeSemaphore = new SemaphoreSlim(4, 4);
        Task<string?> ProbeV(string? path, string args) => TryGetVersionAsync(path, args, probeSemaphore);
        var versionTasks = new Dictionary<string, Task<string?>>(StringComparer.OrdinalIgnoreCase)
        {
            ["bash"] = ProbeV(bashPath, "--version"),
            ["zsh"] = ProbeV(zshPath, "--version"),
            ["pwsh"] = ProbeV(pwshPath, "--version"),
            ["git"] = ProbeV(gitPath, "--version"),
            ["gh"] = ProbeV(ghPath, "--version"),
            ["dotnet"] = ProbeV(dotnetPath, "--version"),
            ["python"] = ProbeV(pythonPath, "--version"),
            ["uv"] = ProbeV(uvPath, "--version"),
            ["node"] = ProbeV(nodePath, "--version"),
            ["agy"] = ProbeV(agyPath, "--version"),
            ["dsh"] = ProbeV(dshPath, "--version"),
            ["opencode"] = ProbeV(opencodePath, "--version"),
            ["claude"] = ProbeV(claudePath, "--version"),
            ["rg"] = ProbeV(rgPath, "--version"),
            ["fd"] = ProbeV(fdPath, "--version"),
            ["jq"] = ProbeV(jqPath, "--version"),
        };

        Task.WhenAll(versionTasks.Values).GetAwaiter().GetResult();
        string? V(string key) => versionTasks.TryGetValue(key, out var t) ? t.Result : null;

        var shells = new List<ShellProbeEntry>();
        if (isWindows)
        {
            shells.Add(new("bash", "Git Bash", !string.IsNullOrWhiteSpace(bashPath), bashPath, V("bash")));
            shells.Add(new("pwsh", "PowerShell 7", !string.IsNullOrWhiteSpace(pwshPath), pwshPath, V("pwsh")));
            shells.Add(new("cmd", "Command Prompt", !string.IsNullOrWhiteSpace(cmdPath), cmdPath, "system"));
            shells.Add(new("direct", "Direct Process", true, null, "builtin"));
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(zshPath) || OperatingSystem.IsMacOS())
                shells.Add(new("zsh", "Zsh", !string.IsNullOrWhiteSpace(zshPath), zshPath, V("zsh")));
            shells.Add(new("bash", "Bash", !string.IsNullOrWhiteSpace(bashPath), bashPath, V("bash")));
            shells.Add(new("sh", "POSIX sh", !string.IsNullOrWhiteSpace(shPath), shPath, "system"));
            if (!string.IsNullOrWhiteSpace(pwshPath))
                shells.Add(new("pwsh", "PowerShell 7", true, pwshPath, V("pwsh")));
            shells.Add(new("direct", "Direct Process", true, null, "builtin"));
        }

        var scriptRuntimes = new List<ShellProbeEntry>
        {
            new("python", "Python", !string.IsNullOrWhiteSpace(pythonPath), pythonPath, V("python")),
            new("node", "Node.js", !string.IsNullOrWhiteSpace(nodePath), nodePath, V("node")),
        };

        var clis = new List<CliProbeEntry>
        {
            new("git", !string.IsNullOrWhiteSpace(gitPath), gitPath, V("git")),
            new("gh", !string.IsNullOrWhiteSpace(ghPath), ghPath, V("gh")),
            new("dotnet", !string.IsNullOrWhiteSpace(dotnetPath), dotnetPath, V("dotnet")),
            new("python", !string.IsNullOrWhiteSpace(pythonPath), pythonPath, V("python")),
            new("uv", !string.IsNullOrWhiteSpace(uvPath), uvPath, V("uv")),
            new("node", !string.IsNullOrWhiteSpace(nodePath), nodePath, V("node")),
            new("agy", !string.IsNullOrWhiteSpace(agyPath), agyPath, V("agy"), IsWorkerPool: true),
            new("dsh", !string.IsNullOrWhiteSpace(dshPath), dshPath, V("dsh"), IsWorkerPool: true),
            new("opencode", !string.IsNullOrWhiteSpace(opencodePath), opencodePath, V("opencode"), IsWorkerPool: true),
            new("claude", !string.IsNullOrWhiteSpace(claudePath), claudePath, V("claude"), IsWorkerPool: true),
        };

        var workerPools = new List<string>();
        if (!string.IsNullOrWhiteSpace(dshPath)) workerPools.Add("dsh");
        if (!string.IsNullOrWhiteSpace(opencodePath)) workerPools.Add("opencode");
        if (!string.IsNullOrWhiteSpace(claudePath)) workerPools.Add("claude");
        if (!string.IsNullOrWhiteSpace(agyPath)) workerPools.Add("agy");

        var tools = new List<ToolProbeEntry>
        {
            new(
                "rg",
                !string.IsNullOrWhiteSpace(rgPath),
                rgPath,
                V("rg"),
                "缺失时 grep_code 自动降级为内置正则逐文件扫描（大仓耗时增加）",
                "scoop install ripgrep",
                "winget install BurntSushi.ripgrep.MSVC"),
            new(
                "fd",
                !string.IsNullOrWhiteSpace(fdPath),
                fdPath,
                V("fd"),
                "缺失时 find_files 自动降级为内置目录遍历（不完整解析 .gitignore）",
                "scoop install fd",
                "winget install sharkdp.fd"),
            new(
                "jq",
                !string.IsNullOrWhiteSpace(jqPath),
                jqPath,
                V("jq"),
                "缺失时命令行 JSON 过滤需改用 python/node 脚本",
                "scoop install jq",
                "winget install jqlang.jq"),
        };

        string osSummary = DetectOsSummary();
        string summary = BuildCompactSummary(
            shells,
            scriptRuntimes,
            clis,
            workerPools,
            tools,
            osSummary,
            RuntimeSettings.Current.DefaultShell,
            RuntimeSettings.Current.PreferredScriptRuntime);
        return new EnvironmentReport(
            DateTimeOffset.UtcNow,
            shells,
            scriptRuntimes,
            clis,
            workerPools,
            tools,
            summary,
            osSummary);
    }

    private static Task<string?> TryGetVersionAsync(string? executablePath, string args, SemaphoreSlim gate)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return Task.FromResult<string?>(null);
        }

        return Task.Run(async () =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                bool isCmdShim = executablePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                                 || executablePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

                var psi = isCmdShim
                    ? new ProcessStartInfo("cmd.exe", $"/d /s /c \"\"{executablePath}\" {args}\"")
                    : new ProcessStartInfo(executablePath, args);

                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;

                using var proc = Process.Start(psi);
                if (proc is null) return null;

                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();

                if (!proc.WaitForExit(3500))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    return null;
                }

                await Task.WhenAny(Task.WhenAll(outTask, errTask), Task.Delay(500)).ConfigureAwait(false);
                string stdout = outTask.IsCompletedSuccessfully ? outTask.Result : string.Empty;
                string stderr = errTask.IsCompletedSuccessfully ? errTask.Result : string.Empty;
                string combined = !string.IsNullOrWhiteSpace(stdout) ? stdout : stderr;
                return ParseVersionLine(combined);
            }
            catch
            {
                return null;
            }
            finally
            {
                gate.Release();
            }
        });
    }

    internal static string? ParseVersionLine(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        string firstLine = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
        if (firstLine.Length == 0) return null;
        Match m = VersionRegex.Match(firstLine);
        if (m.Success) return m.Value;
        return firstLine.Length > 32 ? firstLine[..32] : firstLine;
    }
}
