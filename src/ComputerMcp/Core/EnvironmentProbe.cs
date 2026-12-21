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

/// <summary>
/// Three-layer local environment probe:
/// 1) Shells (execution carriers + preferred script runtimes)
/// 2) CLIs (external capability tools &amp; worker pools)
/// 3) Tools (optional accelerators with degradation impact &amp; install commands; never bundled)
/// </summary>
public sealed class EnvironmentProbe
{
    private static readonly Regex VersionRegex = new(@"\d+\.\d+(?:\.\d+)?", RegexOptions.Compiled);
    private static readonly Lazy<EnvironmentProbe> SharedInstance = new(() => new EnvironmentProbe());

    private readonly Func<EnvironmentReport> _probeFunc;
    private readonly object _gate = new();
    private EnvironmentReport? _cached;

    public static EnvironmentProbe Current => SharedInstance.Value;

    public EnvironmentProbe(Func<EnvironmentReport>? customProbe = null)
    {
        _probeFunc = customProbe ?? RunSystemProbe;
    }

    public EnvironmentReport GetReport()
    {
        EnvironmentReport? snap = Volatile.Read(ref _cached);
        if (snap is not null) return snap;
        lock (_gate)
        {
            _cached ??= _probeFunc();
            return _cached;
        }
    }

    public EnvironmentReport Refresh()
    {
        EnvironmentReport fresh = _probeFunc();
        lock (_gate)
        {
            _cached = fresh;
            return fresh;
        }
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
            osName = "Linux";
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
        string? onPath = finder("agy.exe") ?? finder("agy.cmd");
        if (!string.IsNullOrWhiteSpace(onPath)) return onPath;

        string appData = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(appData)) return null;

        string fallback = Path.Combine(appData, "agy", "bin", "agy.exe");
        Func<string, bool> exists = fileExists ?? File.Exists;
        return exists(fallback) ? fallback : null;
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
        string? bashPath = ProcessJobManager.ResolveGitBashPath();
        string? pwshPath = FindFirstOnPath("pwsh.exe");
        string? cmdPath = FindFirstOnPath("cmd.exe");
        string? gitPath = FindFirstOnPath("git.exe");
        string? ghPath = FindFirstOnPath("gh.exe");
        string? dotnetPath = FindFirstOnPath("dotnet.exe");
        string? pythonPath = FindFirstOnPath("python.exe", "py.exe");
        string? uvPath = FindFirstOnPath("uv.exe");
        string? nodePath = FindFirstOnPath("node.exe");
        string? agyPath = ResolveAgyPath();
        string? dshPath = FindFirstOnPath("dsh.exe", "dsh.cmd");
        string? opencodePath = FindFirstOnPath("opencode.exe", "opencode.cmd");
        string? claudePath = FindFirstOnPath("claude.exe", "claude.cmd");
        string? rgPath = FindFirstOnPath("rg.exe");
        string? fdPath = FindFirstOnPath("fd.exe");
        string? jqPath = FindFirstOnPath("jq.exe");

        // Probe versions with bounded concurrency and generous timeout so cold runtimes (dotnet/node) never drop out
        var probeSemaphore = new SemaphoreSlim(4, 4);
        Task<string?> ProbeV(string? path, string args) => TryGetVersionAsync(path, args, probeSemaphore);
        var versionTasks = new Dictionary<string, Task<string?>>(StringComparer.OrdinalIgnoreCase)
        {
            ["bash"] = ProbeV(bashPath, "--version"),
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

        var shells = new List<ShellProbeEntry>
        {
            new("bash", "Git Bash", !string.IsNullOrWhiteSpace(bashPath), bashPath, V("bash")),
            new("pwsh", "PowerShell 7", !string.IsNullOrWhiteSpace(pwshPath), pwshPath, V("pwsh")),
            new("cmd", "Command Prompt", !string.IsNullOrWhiteSpace(cmdPath), cmdPath, "system"),
            new("direct", "Direct Process", true, null, "builtin"),
        };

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
        if (!string.IsNullOrWhiteSpace(dshPath))
        {
            workerPools.Add("dsh-1214");
            workerPools.Add("dsh");
        }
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

    private static string? FindFirstOnPath(params string[] candidates)
    {
        foreach (string name in candidates)
        {
            string? found = ProcessJobManager.FindOnPath(name);
            if (!string.IsNullOrWhiteSpace(found)) return found;
        }
        return null;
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
