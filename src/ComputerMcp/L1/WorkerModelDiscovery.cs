// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ComputerMcp.Core;

namespace ComputerMcp.L1;

public sealed record DiscoveredChannelInfo(
    string Channel,
    string DisplayName,
    bool Available,
    bool Enabled,
    string? DefaultModel,
    string? ExecutablePath,
    string? SkipReason,
    IReadOnlyList<DiscoveredModelInfo> Models);

public sealed record WorkerOverview(
    IReadOnlyList<DiscoveredChannelInfo> Channels,
    IReadOnlyList<string> UpstreamRoutes,
    WorkerPolicySettings Policy,
    DateTimeOffset? LastModelRefreshUtc);

public sealed record ModelRefreshResult(
    bool Ok,
    Dictionary<string, List<DiscoveredModelInfo>> ModelsByChannel,
    Dictionary<string, string> Errors,
    DateTimeOffset RefreshedAtUtc);

/// <summary>
/// Discovers connected CLI worker channels, upstream MCP routes, and live model lists.
/// Never hardcodes machine-specific absolute paths; resolves strictly via PATH / Environment.GetFolderPath.
/// </summary>
public static class WorkerModelDiscovery
{
    public static readonly string[] KnownChannels = ["agy", "dsh", "dsh-1214", "opencode", "claude"];

    private static readonly string[] ClaudeAliases = ["sonnet", "opus", "haiku"];
    private static readonly DiscoveredModelInfo[] DefaultDshFallbackModels =
    [
        new("deepseek-ai/DeepSeek-V4.1-Flash-1017", "DeepSeek-V4.1-Flash-1017"),
        new("deepseek-ai/DeepSeek-V4.1-Flash-1214", "DeepSeek-V4.1-Flash-1214"),
    ];
    private static readonly DiscoveredModelInfo[] DefaultDsh1214FallbackModels =
    [
        new("deepseek-ai/DeepSeek-V4.1-Flash-1214", "DeepSeek-V4.1-Flash-1214"),
    ];

    private static readonly Regex YamlIdRegex = new(@"^\s*-\s*id\s*:\s*(.+?)\s*$", RegexOptions.Compiled);
    private static readonly Regex YamlNameRegex = new(@"^\s*name\s*:\s*(.+?)\s*$", RegexOptions.Compiled);
    private static readonly Regex YamlModelRegex = new(@"^\s*model\s*:\s*(.+?)\s*$", RegexOptions.Compiled);
    private static readonly Regex YamlModelsKeyRegex = new(@"^\s*models\s*:\s*$", RegexOptions.Compiled);

    public static WorkerOverview DiscoverChannels(
        WorkerPolicySettings policy,
        IReadOnlyList<string>? upstreamRoutes = null)
    {
        policy ??= new WorkerPolicySettings();
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? dshExe = ProcessJobManager.FindOnPath("dsh.exe") ?? ProcessJobManager.FindOnPath("dsh.cmd");
        string? opencodeExe = ProcessJobManager.FindOnPath("opencode.exe") ?? ProcessJobManager.FindOnPath("opencode.cmd");
        string? claudeExe = ProcessJobManager.FindOnPath("claude.exe") ?? ProcessJobManager.FindOnPath("claude.cmd");
        string? agyExe = EnvironmentProbe.ResolveAgyPath();

        string dshPatch1214 = Path.Combine(home, ".dsh", "profiles", "headless", "model-1214.yml");
        bool dsh1214Avail = !string.IsNullOrWhiteSpace(dshExe) && File.Exists(dshPatch1214);
        string? dsh1214Skip = string.IsNullOrWhiteSpace(dshExe)
            ? "dsh CLI 未在 PATH 中找到"
            : (!File.Exists(dshPatch1214) ? "未找到 model-1214.yml 配置" : null);

        string opencodeDefault = Environment.GetEnvironmentVariable("COMPUTER_MCP_OPENCODE_MODEL")
            ?? "opencode/deepseek-v4.1-flash-free";
        string? claudeDefault = TryReadClaudeDefaultModel(Path.Combine(home, ".claude", "settings.json"));

        var channels = new List<DiscoveredChannelInfo>
        {
            BuildChannelInfo("agy", "Antigravity (agy)", !string.IsNullOrWhiteSpace(agyExe), agyExe,
                string.IsNullOrWhiteSpace(agyExe) ? "agy CLI 未找到" : null,
                WorkerTools.ResolveAgyModel(null), policy),
            BuildChannelInfo("dsh", "DSH Headless", !string.IsNullOrWhiteSpace(dshExe), dshExe,
                string.IsNullOrWhiteSpace(dshExe) ? "dsh CLI 未在 PATH 中找到" : null,
                FirstCachedOrFallback(policy, "dsh", DefaultDshFallbackModels.First().Id), policy),
            BuildChannelInfo("dsh-1214", "DSH 1214", dsh1214Avail, dshExe,
                dsh1214Skip,
                FirstCachedOrFallback(policy, "dsh-1214", DefaultDsh1214FallbackModels.First().Id), policy),
            BuildChannelInfo("opencode", "OpenCode", !string.IsNullOrWhiteSpace(opencodeExe), opencodeExe,
                string.IsNullOrWhiteSpace(opencodeExe) ? "opencode CLI 未在 PATH 中找到" : null,
                opencodeDefault, policy),
            BuildChannelInfo("claude", "Claude Code", !string.IsNullOrWhiteSpace(claudeExe), claudeExe,
                string.IsNullOrWhiteSpace(claudeExe) ? "claude CLI 未在 PATH 中找到" : null,
                claudeDefault ?? "sonnet", policy),
        };

        var routes = (upstreamRoutes ?? [])
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim().TrimStart('/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new WorkerOverview(channels, routes, policy.Clone(), policy.LastModelRefreshUtc);
    }

    public static async Task<ModelRefreshResult> RefreshModelsAsync(
        string? channel = null,
        CancellationToken ct = default)
    {
        string normalized = (channel ?? string.Empty).Trim().ToLowerInvariant();
        string[] targets = normalized.Length == 0 || normalized == "all"
            ? KnownChannels
            : KnownChannels.Contains(normalized, StringComparer.OrdinalIgnoreCase)
                ? [normalized]
                : throw new ArgumentException($"不支持的 worker channel: {channel}（允许: all | {string.Join(" | ", KnownChannels)}）");

        var modelsByChannel = new Dictionary<string, List<DiscoveredModelInfo>>(StringComparer.OrdinalIgnoreCase);
        var errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var tasks = targets.Select(async ch =>
        {
            var (models, err) = await RefreshSingleChannelAsync(ch, ct).ConfigureAwait(false);
            return (ch, models, err);
        });

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        foreach (var (ch, models, err) in results)
        {
            if (!string.IsNullOrWhiteSpace(err))
            {
                errors[ch] = err;
            }
            if (models.Count > 0 || string.IsNullOrWhiteSpace(err))
            {
                modelsByChannel[ch] = models;
            }
        }

        return new ModelRefreshResult(
            Ok: errors.Count == 0,
            ModelsByChannel: modelsByChannel,
            Errors: errors,
            RefreshedAtUtc: DateTimeOffset.UtcNow);
    }

    internal static List<DiscoveredModelInfo> ParseAgyModelsOutput(string? stdout)
    {
        var list = new List<DiscoveredModelInfo>();
        if (string.IsNullOrWhiteSpace(stdout)) return list;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in stdout.Split('\n'))
        {
            string line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("Fetching ", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("Loading ", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("Available models", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("Error", StringComparison.OrdinalIgnoreCase)) continue;

            int tab = line.IndexOf('\t');
            if (tab <= 0) continue;

            string id = line[..tab].Trim();
            string displayName = line[(tab + 1)..].Trim();
            if (id.Length == 0 || id.Contains(' ')) continue;
            if (!seen.Add(id)) continue;

            list.Add(new DiscoveredModelInfo(id, displayName.Length > 0 ? displayName : id));
        }

        return list;
    }

    internal static List<DiscoveredModelInfo> ParseOpenCodeModelsOutput(string? stdout)
    {
        var list = new List<DiscoveredModelInfo>();
        if (string.IsNullOrWhiteSpace(stdout)) return list;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in stdout.Split('\n'))
        {
            string line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("Fetching ", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("Loading ", StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("Error", StringComparison.OrdinalIgnoreCase)) continue;

            string id;
            string displayName;
            int tab = line.IndexOf('\t');
            if (tab > 0)
            {
                id = line[..tab].Trim();
                displayName = line[(tab + 1)..].Trim();
            }
            else
            {
                id = line;
                displayName = line;
            }

            if (id.Length == 0 || id.Contains(' ')) continue;
            if (!seen.Add(id)) continue;

            list.Add(new DiscoveredModelInfo(id, displayName.Length > 0 ? displayName : id));
        }

        return list;
    }

    internal static List<DiscoveredModelInfo> ParseDshYamlModels(string? yamlContent)
    {
        var list = new List<DiscoveredModelInfo>();
        if (string.IsNullOrWhiteSpace(yamlContent)) return list;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string rawId, string? rawName = null)
        {
            string id = StripYamlQuotes(rawId);
            if (id.Length == 0 || !seen.Add(id)) return;
            string display = string.IsNullOrWhiteSpace(rawName) ? id : StripYamlQuotes(rawName);
            list.Add(new DiscoveredModelInfo(id, display.Length > 0 ? display : id));
        }

        string[] lines = yamlContent.Split('\n');
        bool inModelsBlock = false;
        int modelsIndent = -1;
        string? pendingId = null;

        void FlushPending()
        {
            if (!string.IsNullOrWhiteSpace(pendingId))
            {
                Add(pendingId);
                pendingId = null;
            }
        }

        foreach (string rawLine in lines)
        {
            string line = rawLine.TrimEnd('\r');
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;

            int indent = CountLeadingSpaces(line);

            if (inModelsBlock && (indent < modelsIndent || (indent == modelsIndent && !YamlIdRegex.IsMatch(line))))
            {
                FlushPending();
                inModelsBlock = false;
                modelsIndent = -1;
            }

            if (YamlModelsKeyRegex.IsMatch(line))
            {
                FlushPending();
                inModelsBlock = true;
                modelsIndent = indent;
                continue;
            }

            if (inModelsBlock)
            {
                Match idMatch = YamlIdRegex.Match(line);
                if (idMatch.Success)
                {
                    FlushPending();
                    pendingId = idMatch.Groups[1].Value;
                    continue;
                }

                Match nameMatch = YamlNameRegex.Match(line);
                if (nameMatch.Success && pendingId is not null)
                {
                    Add(pendingId, nameMatch.Groups[1].Value);
                    pendingId = null;
                    continue;
                }
            }

            Match modelMatch = YamlModelRegex.Match(line);
            if (modelMatch.Success)
            {
                Add(modelMatch.Groups[1].Value);
            }
        }

        FlushPending();
        return list;
    }

    private static async Task<(List<DiscoveredModelInfo> Models, string? Error)> RefreshSingleChannelAsync(
        string channel,
        CancellationToken ct)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        switch (channel)
        {
            case "agy":
            {
                string? exe = EnvironmentProbe.ResolveAgyPath();
                if (string.IsNullOrWhiteSpace(exe))
                    return ([], "agy CLI 未找到");

                var (ok, stdout, stderr, err) = await RunCliCaptureAsync(exe, "models", TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                if (!ok)
                    return ([], err ?? FirstNonEmptyLine(stderr) ?? "执行 agy models 失败");

                var parsed = ParseAgyModelsOutput(stdout);
                return parsed.Count > 0
                    ? (parsed, null)
                    : ([], FirstNonEmptyLine(stderr) ?? "agy models 未返回可解析的模型列表");
            }
            case "opencode":
            {
                string? exe = ProcessJobManager.FindOnPath("opencode.exe") ?? ProcessJobManager.FindOnPath("opencode.cmd");
                if (string.IsNullOrWhiteSpace(exe))
                    return ([], "opencode CLI 未在 PATH 中找到");

                var (ok, stdout, stderr, err) = await RunCliCaptureAsync(exe, "models", TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
                if (!ok)
                    return ([], err ?? FirstNonEmptyLine(stderr) ?? "执行 opencode models 失败");

                return (ParseOpenCodeModelsOutput(stdout), null);
            }
            case "dsh":
            {
                string patchPath = Path.Combine(home, ".dsh", "profiles", "headless", "cordis.patch.yml");
                var models = TryParseYamlFile(patchPath);
                if (models.Count == 0)
                {
                    models.AddRange(DefaultDshFallbackModels);
                }
                return (models, null);
            }
            case "dsh-1214":
            {
                string patchPath = Path.Combine(home, ".dsh", "profiles", "headless", "model-1214.yml");
                var models = TryParseYamlFile(patchPath);
                if (models.Count == 0)
                {
                    models.AddRange(DefaultDsh1214FallbackModels);
                }
                return (models, null);
            }
            case "claude":
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var models = new List<DiscoveredModelInfo>();
                string? configured = TryReadClaudeDefaultModel(Path.Combine(home, ".claude", "settings.json"));
                if (!string.IsNullOrWhiteSpace(configured) && seen.Add(configured))
                {
                    models.Add(new DiscoveredModelInfo(configured, $"{configured} (configured)"));
                }
                foreach (string alias in ClaudeAliases)
                {
                    if (seen.Add(alias))
                        models.Add(new DiscoveredModelInfo(alias, alias));
                }
                return (models, null);
            }
            default:
                return ([], $"未知通道: {channel}");
        }
    }

    private static List<DiscoveredModelInfo> TryParseYamlFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return [];
            return ParseDshYamlModels(File.ReadAllText(path, Encoding.UTF8));
        }
        catch
        {
            return [];
        }
    }

    private static string? TryReadClaudeDefaultModel(string settingsPath)
    {
        try
        {
            if (!File.Exists(settingsPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath, Encoding.UTF8));
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("model", out JsonElement el) &&
                el.ValueKind == JsonValueKind.String)
            {
                string? model = el.GetString()?.Trim();
                return string.IsNullOrWhiteSpace(model) ? null : model;
            }
        }
        catch
        {
            // Ignore missing or unreadable settings.json
        }
        return null;
    }

    private static async Task<(bool Ok, string Stdout, string Stderr, string? Error)> RunCliCaptureAsync(
        string exePath,
        string arguments,
        TimeSpan timeout,
        CancellationToken ct)
    {
        bool isCmd = exePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || exePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        var psi = new ProcessStartInfo
        {
            FileName = isCmd ? "cmd.exe" : exePath,
            Arguments = isCmd ? $"/c \"\"{exePath}\" {arguments}\"" : arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        try
        {
            using var proc = new Process { StartInfo = psi };
            if (!proc.Start())
            {
                return (false, string.Empty, string.Empty, $"无法启动 {Path.GetFileName(exePath)}");
            }

            Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
            Task<string> errTask = proc.StandardError.ReadToEndAsync();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);

            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (false, string.Empty, string.Empty,
                    ct.IsCancellationRequested ? "已取消模型刷新" : $"获取模型超时（>{(int)timeout.TotalSeconds}s）");
            }

            string stdout = await outTask.ConfigureAwait(false);
            string stderr = await errTask.ConfigureAwait(false);
            if (proc.ExitCode != 0)
            {
                return (false, stdout, stderr, FirstNonEmptyLine(stderr) ?? $"退出码 {proc.ExitCode}");
            }

            return (true, stdout, stderr, null);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, string.Empty, ex.Message);
        }
    }

    private static DiscoveredChannelInfo BuildChannelInfo(
        string channel,
        string displayName,
        bool available,
        string? exePath,
        string? skipReason,
        string? defaultModel,
        WorkerPolicySettings policy)
    {
        List<DiscoveredModelInfo> cached = [];
        if (policy.DiscoveredModelsCache is not null)
        {
            if (policy.DiscoveredModelsCache.TryGetValue(channel, out var direct) && direct is not null)
            {
                cached = direct.Select(m => new DiscoveredModelInfo(m.Id, m.DisplayName)).ToList();
            }
            else
            {
                foreach (var kv in policy.DiscoveredModelsCache)
                {
                    if (string.Equals(kv.Key, channel, StringComparison.OrdinalIgnoreCase) && kv.Value is not null)
                    {
                        cached = kv.Value.Select(m => new DiscoveredModelInfo(m.Id, m.DisplayName)).ToList();
                        break;
                    }
                }
            }
        }

        return new DiscoveredChannelInfo(
            Channel: channel,
            DisplayName: displayName,
            Available: available,
            Enabled: !policy.IsChannelDisabled(channel),
            DefaultModel: defaultModel,
            ExecutablePath: exePath,
            SkipReason: skipReason,
            Models: cached);
    }

    private static string? FirstCachedOrFallback(WorkerPolicySettings policy, string channel, string fallback)
    {
        if (policy.DiscoveredModelsCache is not null &&
            policy.DiscoveredModelsCache.TryGetValue(channel, out var list) &&
            list is not null &&
            list.Count > 0)
        {
            return list[0].Id;
        }
        return fallback;
    }

    private static string StripYamlQuotes(string value)
    {
        string s = value.Trim();
        if (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '\'' && s[^1] == '\'')))
        {
            s = s[1..^1].Trim();
        }
        return s;
    }

    private static int CountLeadingSpaces(string line)
    {
        int n = 0;
        while (n < line.Length && (line[n] == ' ' || line[n] == '\t')) n++;
        return n;
    }

    private static string? FirstNonEmptyLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r').Trim();
            if (line.Length > 0) return line;
        }
        return null;
    }
}
