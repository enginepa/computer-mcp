// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ComputerMcp.Core;

public sealed record NotificationPayload(
    string Title,
    string Text,
    string Event = "manual",
    string? Status = null,
    string? JobLabel = null,
    double? ElapsedSec = null,
    int? ExitCode = null,
    IReadOnlyDictionary<string, string>? ExtraVars = null);

public sealed record NotificationChannelResult(
    string ChannelId,
    string Type,
    bool Ok,
    int? StatusCode = null,
    string? Error = null);

public sealed record NotificationDispatchResult(
    bool Ok,
    int Dispatched,
    IReadOnlyList<NotificationChannelResult> Results);

/// <summary>
/// Generic multi-channel outbound notification engine supporting toast, mcp, webhook, and http adapters.
/// </summary>
public sealed class JobNotifier : IDisposable
{
    public const int MaxSummaryChars = 600;
    public const int MaxTitleChars = 120;
    public const int MaxLabelChars = 80;
    public const int MaxTailLines = 5;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(12);
    public static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(500);
    private const int MaxTransientRetries = 1;

    private static readonly Regex TemplateTokenRegex = new(
        @"\{\{\s*([a-zA-Z0-9_.-]+)\s*\}\}",
        RegexOptions.Compiled);

    private static readonly Regex AnsiEscapeRegex = new(
        @"(?:\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)|[PX^_][^\x1B]*\x1B\\|[@-Z\\-_])|\x9B[0-?]*[ -/]*[@-~])",
        RegexOptions.Compiled);

    private static readonly Regex HighSignalErrorRegex = new(
        @"(?:error|exception|\bfailed\b|\bfatal\b|\bunhandled\b|\berr_|\btraceback\b|\bpanic\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SeparatorOnlyRegex = new(
        @"^[\s=\-_*#~.|/\\─━═█▓▒░▪▫●○·•\[\]()<>+:;]+$",
        RegexOptions.Compiled);

    private static readonly Regex ProgressNoiseRegex = new(
        @"^(?:[\s\[\](){}|=#>\-\.\*█▓▒░/\\]*\d{1,3}(?:\.\d+)?%(?:\s*[\[\](){}|=#>\-\.\*█▓▒░/\\]*|\s+[\d.]+\s*[KMGTP]?i?B(?:/s)?.*|\s*\([^)]*\))?|(?:downloading|fetching|receiving|resolving|unpacking|extracting|uploading|progress)\b.*\b\d{1,3}(?:\.\d+)?%.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RestoreNoiseRegex = new(
        @"^(?:Determining projects to restore\.{0,3}|All projects are up-to-date for restore\.?|Restored\s+.+|Nothing to do\.\s+None of the projects.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly JsonSerializerOptions TemplateJsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private readonly RuntimeSettings _settings;
    private readonly Func<string, string, JsonObject, CancellationToken, Task<JsonObject?>>? _sendUpstreamToolAsync;
    private readonly HttpClient _httpClient;
    private readonly Action<string> _logError;
    private readonly TimeSpan _timeout;
    private Action<string, string, string?>? _toastHandler;
    private bool _disposed;

    public JobNotifier(
        RuntimeSettings settings,
        Func<string, string, JsonObject, CancellationToken, Task<JsonObject?>>? sendUpstreamToolAsync = null,
        Action<string, string>? showToast = null,
        HttpMessageHandler? httpHandler = null,
        Action<string>? logError = null,
        TimeSpan? timeout = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _sendUpstreamToolAsync = sendUpstreamToolAsync;
        _toastHandler = showToast is null ? null : (title, text, _) => showToast(title, text);
        _httpClient = httpHandler is not null
            ? new HttpClient(httpHandler, disposeHandler: false)
            : new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }, disposeHandler: true);
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        _logError = logError ?? (msg => Console.Error.WriteLine(msg));
        _timeout = timeout ?? DefaultTimeout;
    }

    public void SetToastHandler(Action<string, string>? handler) =>
        Volatile.Write(ref _toastHandler, handler is null ? null : (title, text, _) => handler(title, text));

    public void SetToastHandler(Action<string, string, string?>? handler) =>
        Volatile.Write(ref _toastHandler, handler);

    public static (string Title, string Text) FormatJobCompletion(JobCompletionInfo info)
    {
        bool ok = info.Status == JobStatus.Completed;
        string title = ok ? "ComputerMcp 任务完成" : "ComputerMcp 任务失败";
        string statusText = info.Status switch
        {
            JobStatus.Completed => "完成",
            JobStatus.Killed => "已终止",
            _ => "失败",
        };

        string safeLabel = SanitizeLabel(info.Label, info.JobId);
        string elapsedText = info.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s";
        string exitText = info.ExitCode.HasValue ? info.ExitCode.Value.ToString(CultureInfo.InvariantCulture) : "N/A";

        var header = new StringBuilder();
        header.AppendLine($"状态：{statusText}");
        string? sourceLine = FormatSourceLine(info.Attribution);
        if (!string.IsNullOrEmpty(sourceLine))
        {
            header.AppendLine(sourceLine);
        }
        header.AppendLine($"任务：{safeLabel}");
        string? workerLine = FormatWorkerLine(info.Attribution);
        if (!string.IsNullOrEmpty(workerLine))
        {
            header.AppendLine(workerLine);
        }
        if (!string.IsNullOrWhiteSpace(info.Attribution?.TaskPreview))
        {
            string safePreview = SanitizeLabel(info.Attribution.TaskPreview, string.Empty);
            if (safePreview.Length > 0 && !string.Equals(safePreview, safeLabel, StringComparison.Ordinal))
            {
                header.AppendLine($"摘要：{safePreview}");
            }
        }
        header.AppendLine($"耗时：{elapsedText} | 退出码：{exitText}");

        var tailLines = CollectLastNonEmptyLines(info.StdoutTail, info.StderrTail, ok, MaxTailLines);
        if (tailLines.Count == 0)
        {
            string bodyOnly = header.ToString().TrimEnd();
            return (title, ClampChars(bodyOnly, MaxSummaryChars));
        }

        int remaining = MaxSummaryChars - header.Length - "输出摘要：\n".Length;
        if (remaining <= 16)
        {
            return (title, ClampChars(header.ToString().TrimEnd(), MaxSummaryChars));
        }

        string summaryBlock = string.Join('\n', tailLines);
        summaryBlock = AuditLogger.RedactSensitiveText(summaryBlock);
        summaryBlock = ok
            ? ClampTailChars(summaryBlock, remaining)
            : ClampChars(summaryBlock, remaining);

        header.AppendLine("输出摘要：");
        header.Append(summaryBlock);

        return (title, ClampChars(header.ToString().TrimEnd(), MaxSummaryChars));
    }

    public static string? FormatSourceLine(CallerAttribution? attr)
    {
        if (attr is null) return null;
        string? client = string.IsNullOrWhiteSpace(attr.CallerClient) ? null : AuditLogger.RedactSensitiveText(attr.CallerClient.Trim());
        string? group = string.IsNullOrWhiteSpace(attr.EndpointGroup) ? null : attr.EndpointGroup.Trim();
        if (client is null && group is null) return null;
        if (client is not null && group is not null) return $"来源：{client} ({group})";
        return $"来源：{client ?? group}";
    }

    public static string? FormatWorkerLine(CallerAttribution? attr)
    {
        if (attr is null) return null;
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(attr.WorkerChannel)) parts.Add($"通道：{attr.WorkerChannel.Trim()}");
        if (!string.IsNullOrWhiteSpace(attr.WorkerTier)) parts.Add($"池：{attr.WorkerTier.Trim()}");
        if (!string.IsNullOrWhiteSpace(attr.BindingAlias)) parts.Add($"绑定：{attr.BindingAlias.Trim()}");
        return parts.Count > 0 ? string.Join(" | ", parts) : null;
    }

    public static string RenderJsonTemplate(string template, NotificationPayload payload)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;

        var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = payload.Title ?? string.Empty,
            ["text"] = payload.Text ?? string.Empty,
            ["event"] = payload.Event ?? string.Empty,
            ["status"] = payload.Status ?? string.Empty,
            ["jobLabel"] = payload.JobLabel ?? string.Empty,
            ["elapsedSec"] = payload.ElapsedSec.HasValue
                ? payload.ElapsedSec.Value.ToString("0.0", CultureInfo.InvariantCulture)
                : string.Empty,
            ["exitCode"] = payload.ExitCode.HasValue
                ? payload.ExitCode.Value.ToString(CultureInfo.InvariantCulture)
                : string.Empty,
        };

        if (payload.ExtraVars is not null)
        {
            foreach (var kv in payload.ExtraVars)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                {
                    vars[kv.Key.Trim()] = kv.Value ?? string.Empty;
                }
            }
        }

        return TemplateTokenRegex.Replace(template, match =>
        {
            string key = match.Groups[1].Value;
            return vars.TryGetValue(key, out string? raw)
                ? EscapeJsonStringValue(raw)
                : string.Empty;
        });
    }

    public void NotifyJobCompletedFireAndForget(JobCompletionInfo info)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await NotifyJobCompletedAsync(info).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                SafeLogError($"[JobNotifier] Unexpected error in fire-and-forget notification: {ex.Message}");
            }
        });
    }

    public async Task<bool> NotifyJobCompletedAsync(JobCompletionInfo info, CancellationToken ct = default)
    {
        if (!info.IsBackground) return false;

        NotificationSettings cfg = _settings.GetSnapshot().Notifications ?? new NotificationSettings();
        if (!cfg.Enabled) return false;
        if (info.Elapsed.TotalSeconds < cfg.MinElapsedSec) return false;

        string eventName = info.Status == JobStatus.Completed ? "job_completed" : "job_failed";
        if (cfg.Events is null || !cfg.Events.Contains(eventName, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        if (cfg.Channels is null || !cfg.Channels.Any(c => c.Enabled))
        {
            return false;
        }

        var (title, text) = FormatJobCompletion(info);
        string statusCode = info.Status switch
        {
            JobStatus.Completed => "completed",
            JobStatus.Killed => "killed",
            _ => "failed",
        };
        var extraVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (info.Attribution is not null)
        {
            if (!string.IsNullOrWhiteSpace(info.Attribution.CallerClient)) extraVars["callerClient"] = info.Attribution.CallerClient;
            if (!string.IsNullOrWhiteSpace(info.Attribution.EndpointGroup)) extraVars["endpointGroup"] = info.Attribution.EndpointGroup;
            if (!string.IsNullOrWhiteSpace(info.Attribution.ToolName)) extraVars["toolName"] = info.Attribution.ToolName;
            if (!string.IsNullOrWhiteSpace(info.Attribution.WorkerChannel)) extraVars["workerChannel"] = info.Attribution.WorkerChannel;
            if (!string.IsNullOrWhiteSpace(info.Attribution.WorkerTier)) extraVars["workerTier"] = info.Attribution.WorkerTier;
            if (!string.IsNullOrWhiteSpace(info.Attribution.BindingAlias)) extraVars["bindingAlias"] = info.Attribution.BindingAlias;
            if (!string.IsNullOrWhiteSpace(info.Attribution.TaskPreview)) extraVars["taskPreview"] = info.Attribution.TaskPreview;
        }
        var payload = new NotificationPayload(
            Title: title,
            Text: text,
            Event: eventName,
            Status: statusCode,
            JobLabel: SanitizeLabel(info.Label, info.JobId),
            ElapsedSec: Math.Round(info.Elapsed.TotalSeconds, 1),
            ExitCode: info.ExitCode,
            ExtraVars: extraVars.Count > 0 ? extraVars : null);

        NotificationDispatchResult result = await DispatchAsync(payload, channelId: null, ct).ConfigureAwait(false);
        return result.Dispatched > 0 && result.Ok;
    }

    public Task<NotificationDispatchResult> SendAsync(
        string? title,
        string? text,
        string? channelId = null,
        string? eventName = null,
        IReadOnlyDictionary<string, string>? vars = null,
        CancellationToken ct = default)
    {
        var payload = new NotificationPayload(
            Title: string.IsNullOrWhiteSpace(title) ? "ComputerMcp 通知" : title,
            Text: text ?? string.Empty,
            Event: string.IsNullOrWhiteSpace(eventName) ? "manual" : eventName,
            ExtraVars: vars);
        return DispatchAsync(payload, channelId, ct);
    }

    public async Task<NotificationDispatchResult> DispatchAsync(
        NotificationPayload payload,
        string? channelId = null,
        CancellationToken ct = default)
    {
        string trimmedText = (payload.Text ?? string.Empty).Trim();
        if (trimmedText.Length == 0)
        {
            return new NotificationDispatchResult(false, 0, []);
        }

        NotificationPayload safePayload = SanitizePayload(payload, trimmedText);
        NotificationSettings cfg = _settings.GetSnapshot().Notifications ?? new NotificationSettings();
        List<NotificationChannelConfig> allChannels = cfg.Channels ?? [];

        List<NotificationChannelConfig> targets;
        if (!string.IsNullOrWhiteSpace(channelId))
        {
            string wantedId = channelId.Trim();
            NotificationChannelConfig? matched = allChannels.FirstOrDefault(
                c => string.Equals(c.Id, wantedId, StringComparison.OrdinalIgnoreCase));
            if (matched is null)
            {
                return new NotificationDispatchResult(
                    Ok: false,
                    Dispatched: 0,
                    Results: [new NotificationChannelResult(wantedId, "unknown", false, Error: $"未找到通知通道: '{wantedId}'")]);
            }
            targets = [matched];
        }
        else
        {
            targets = allChannels.Where(c => c.Enabled).ToList();
        }

        if (targets.Count == 0)
        {
            return new NotificationDispatchResult(Ok: true, Dispatched: 0, Results: []);
        }

        Task<NotificationChannelResult>[] tasks = targets
            .Select(ch => DispatchSingleChannelSafeAsync(ch, safePayload, ct))
            .ToArray();
        NotificationChannelResult[] results = await Task.WhenAll(tasks).ConfigureAwait(false);
        bool allOk = results.All(r => r.Ok);
        return new NotificationDispatchResult(allOk, results.Length, results);
    }

    private async Task<NotificationChannelResult> DispatchSingleChannelSafeAsync(
        NotificationChannelConfig ch,
        NotificationPayload payload,
        CancellationToken ct)
    {
        string type = (ch.Type ?? string.Empty).Trim().ToLowerInvariant();
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(_timeout);

                    return type switch
                    {
                        "toast" => DispatchToast(ch, payload),
                        "mcp" => await DispatchMcpAsync(ch, payload, timeoutCts.Token).ConfigureAwait(false),
                        "webhook" or "http" => await DispatchHttpAsync(ch, type, payload, timeoutCts.Token).ConfigureAwait(false),
                        _ => new NotificationChannelResult(ch.Id, type, false, Error: $"不支持的通知通道类型: '{type}'"),
                    };
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    if (attempt < MaxTransientRetries)
                    {
                        SafeLogError($"[JobNotifier] Channel '{ch.Id}' ({type}) timed out (>{_timeout.TotalSeconds:0.#}s); retrying once in {(int)DefaultRetryDelay.TotalMilliseconds}ms...");
                        await Task.Delay(DefaultRetryDelay, ct).ConfigureAwait(false);
                        continue;
                    }

                    string msg = $"通知发送超时（>{_timeout.TotalSeconds:0.#}s，channel={ch.Id}）";
                    SafeLogError($"[JobNotifier] {msg}");
                    return new NotificationChannelResult(ch.Id, type, false, Error: msg);
                }
                catch (HttpRequestException ex) when (attempt < MaxTransientRetries && !ct.IsCancellationRequested)
                {
                    string safeErr = AuditLogger.RedactSensitiveText(ex.Message);
                    SafeLogError($"[JobNotifier] Channel '{ch.Id}' ({type}) transient HTTP error ({safeErr}); retrying once in {(int)DefaultRetryDelay.TotalMilliseconds}ms...");
                    await Task.Delay(DefaultRetryDelay, ct).ConfigureAwait(false);
                    continue;
                }
            }
        }
        catch (Exception ex)
        {
            string safeErr = AuditLogger.RedactSensitiveText(ex.Message);
            SafeLogError($"[JobNotifier] Channel '{ch.Id}' ({type}) failed: {safeErr}");
            return new NotificationChannelResult(ch.Id, type, false, Error: safeErr);
        }
    }

    private NotificationChannelResult DispatchToast(NotificationChannelConfig ch, NotificationPayload payload)
    {
        Action<string, string, string?>? handler = Volatile.Read(ref _toastHandler);
        if (handler is null)
        {
            SafeLogError($"[JobNotifier] Toast fallback (no tray): {payload.Title} | {payload.Text.Replace('\r', ' ').Replace('\n', ' ')}");
            return new NotificationChannelResult(ch.Id, "toast", true);
        }

        string? clickUrl = null;
        if (payload.ExtraVars is not null)
        {
            if (payload.ExtraVars.TryGetValue("clickUrl", out string? rawUrl) && !string.IsNullOrWhiteSpace(rawUrl))
            {
                clickUrl = rawUrl.Trim();
            }
            else if (payload.ExtraVars.TryGetValue("clickPath", out string? rawPath) && !string.IsNullOrWhiteSpace(rawPath))
            {
                clickUrl = rawPath.Trim();
            }
        }

        handler(payload.Title, payload.Text, clickUrl);
        return new NotificationChannelResult(ch.Id, "toast", true);
    }

    private async Task<NotificationChannelResult> DispatchMcpAsync(
        NotificationChannelConfig ch,
        NotificationPayload payload,
        CancellationToken ct)
    {
        string route = (ch.Route ?? string.Empty).Trim();
        string toolName = (ch.ToolName ?? string.Empty).Trim();
        if (route.Length == 0 || toolName.Length == 0)
        {
            return new NotificationChannelResult(ch.Id, "mcp", false, Error: "mcp 通道缺少 route 或 toolName，已跳过");
        }

        if (_sendUpstreamToolAsync is null)
        {
            return new NotificationChannelResult(ch.Id, "mcp", false, Error: "未配置 MCP 上游发送器");
        }

        JsonObject args;
        if (string.IsNullOrWhiteSpace(ch.ArgsTemplate))
        {
            args = new JsonObject
            {
                ["title"] = payload.Title,
                ["text"] = payload.Text,
            };
        }
        else
        {
            string rendered = RenderJsonTemplate(ch.ArgsTemplate, payload);
            JsonNode? parsedNode;
            try
            {
                parsedNode = JsonNode.Parse(rendered);
            }
            catch (JsonException ex)
            {
                return new NotificationChannelResult(ch.Id, "mcp", false, Error: $"argsTemplate 不是合法 JSON: {ex.Message}");
            }

            if (parsedNode is not JsonObject parsedObj)
            {
                return new NotificationChannelResult(ch.Id, "mcp", false, Error: "argsTemplate 必须渲染为 JSON 对象");
            }
            args = parsedObj;
        }

        JsonObject? resp = await _sendUpstreamToolAsync(route, toolName, args, ct).ConfigureAwait(false);
        if (resp is null)
        {
            return new NotificationChannelResult(ch.Id, "mcp", true);
        }

        if (resp["error"] is JsonNode errNode)
        {
            string errMsg = errNode["message"]?.GetValue<string>() ?? errNode.ToJsonString();
            SafeLogError($"[JobNotifier] MCP channel '{ch.Id}' ({route}/{toolName}) failed: {AuditLogger.RedactSensitiveText(errMsg)}");
            return new NotificationChannelResult(ch.Id, "mcp", false, Error: AuditLogger.RedactSensitiveText(errMsg));
        }

        if (resp["result"]?["isError"]?.GetValue<bool>() == true)
        {
            string errMsg = ExtractResultText(resp["result"]) ?? "upstream returned isError=true";
            SafeLogError($"[JobNotifier] MCP channel '{ch.Id}' ({route}/{toolName}) returned error: {AuditLogger.RedactSensitiveText(errMsg)}");
            return new NotificationChannelResult(ch.Id, "mcp", false, Error: AuditLogger.RedactSensitiveText(errMsg));
        }

        return new NotificationChannelResult(ch.Id, "mcp", true);
    }

    private async Task<NotificationChannelResult> DispatchHttpAsync(
        NotificationChannelConfig ch,
        string type,
        NotificationPayload payload,
        CancellationToken ct)
    {
        string rawUrl = (ch.Url ?? string.Empty).Trim();
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new NotificationChannelResult(ch.Id, type, false, Error: $"无效的 {type} URL");
        }

        HttpMethod method = string.Equals(ch.Method, "PUT", StringComparison.OrdinalIgnoreCase)
            ? HttpMethod.Put
            : HttpMethod.Post;

        string bodyJson;
        if (string.IsNullOrWhiteSpace(ch.BodyTemplate))
        {
            var defaultBody = new JsonObject
            {
                ["title"] = payload.Title,
                ["text"] = payload.Text,
                ["event"] = payload.Event,
                ["status"] = payload.Status,
                ["jobLabel"] = payload.JobLabel,
                ["elapsedSec"] = payload.ElapsedSec,
                ["exitCode"] = payload.ExitCode,
            };
            bodyJson = defaultBody.ToJsonString(TemplateJsonOpts);
        }
        else
        {
            bodyJson = RenderJsonTemplate(ch.BodyTemplate, payload);
        }

        using var req = new HttpRequestMessage(method, uri)
        {
            Content = new StringContent(bodyJson, Encoding.UTF8, "application/json"),
        };

        if (ch.Headers is not null)
        {
            foreach (var kv in ch.Headers)
            {
                string key = (kv.Key ?? string.Empty).Trim();
                if (key.Length == 0) continue;

                string? resolved = ResolveEnvValue(kv.Value);
                if (resolved is null) continue;

                if (!req.Headers.TryAddWithoutValidation(key, resolved))
                {
                    req.Content.Headers.TryAddWithoutValidation(key, resolved);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(ch.AuthEnv))
        {
            string envName = ch.AuthEnv.Trim();
            if (!IsAllowedNotifyEnvVar(envName))
            {
                SafeLogError($"[JobNotifier] Channel '{ch.Id}' ({type}) authEnv '{envName}' rejected: only CMCP_* or COMPUTER_MCP_NOTIFY_* env vars are permitted.");
            }
            else
            {
                string? secret = Environment.GetEnvironmentVariable(envName);
                if (!string.IsNullOrWhiteSpace(secret))
                {
                    string headerName = string.IsNullOrWhiteSpace(ch.AuthHeaderName)
                        ? "Authorization"
                        : ch.AuthHeaderName.Trim();
                    string prefix = (ch.AuthPrefix ?? string.Empty).Trim();
                    string headerVal = prefix.Length > 0 ? $"{prefix} {secret}" : secret;
                    req.Headers.Remove(headerName);
                    req.Headers.TryAddWithoutValidation(headerName, headerVal);
                }
                else
                {
                    SafeLogError($"[JobNotifier] Channel '{ch.Id}' ({type}) authEnv '{envName}' is not set; sending without auth header.");
                }
            }
        }

        using HttpResponseMessage resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        int statusCode = (int)resp.StatusCode;
        if (resp.IsSuccessStatusCode)
        {
            return new NotificationChannelResult(ch.Id, type, true, statusCode);
        }

        string errBody = string.Empty;
        try
        {
            errBody = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch { }

        string errMsg = string.IsNullOrWhiteSpace(errBody)
            ? $"HTTP {statusCode}"
            : $"HTTP {statusCode}: {ClampChars(AuditLogger.RedactSensitiveText(errBody.Trim()), 200)}";
        SafeLogError($"[JobNotifier] Channel '{ch.Id}' ({type}) failed: {errMsg}");
        return new NotificationChannelResult(ch.Id, type, false, statusCode, errMsg);
    }

    internal static bool IsAllowedNotifyEnvVar(string varName)
    {
        if (string.IsNullOrWhiteSpace(varName)) return false;
        return varName.StartsWith("CMCP_", StringComparison.OrdinalIgnoreCase)
            || varName.StartsWith("COMPUTER_MCP_NOTIFY_", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ResolveEnvValue(string? rawValue)
    {
        if (rawValue is null) return null;
        string trimmed = rawValue.Trim();
        if (trimmed.StartsWith("env:", StringComparison.OrdinalIgnoreCase))
        {
            string varName = trimmed[4..].Trim();
            if (!IsAllowedNotifyEnvVar(varName)) return null;
            string? val = Environment.GetEnvironmentVariable(varName);
            return string.IsNullOrEmpty(val) ? null : val;
        }
        return trimmed;
    }

    private static NotificationPayload SanitizePayload(NotificationPayload payload, string trimmedText)
    {
        string safeTitle = string.IsNullOrWhiteSpace(payload.Title)
            ? "ComputerMcp 通知"
            : ClampChars(AuditLogger.RedactSensitiveText(payload.Title.Trim()), MaxTitleChars);
        string safeText = ClampChars(AuditLogger.RedactSensitiveText(trimmedText), MaxSummaryChars);
        string safeEvent = string.IsNullOrWhiteSpace(payload.Event)
            ? "manual"
            : payload.Event.Trim().ToLowerInvariant();
        string? safeLabel = payload.JobLabel is null
            ? null
            : ClampChars(AuditLogger.RedactSensitiveText(payload.JobLabel.Replace('\r', ' ').Replace('\n', ' ').Trim()), MaxLabelChars);

        Dictionary<string, string>? safeVars = null;
        if (payload.ExtraVars is not null && payload.ExtraVars.Count > 0)
        {
            safeVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in payload.ExtraVars)
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                safeVars[kv.Key.Trim()] = AuditLogger.RedactSensitiveText(kv.Value ?? string.Empty);
            }
        }

        return new NotificationPayload(
            Title: safeTitle,
            Text: safeText,
            Event: safeEvent,
            Status: payload.Status,
            JobLabel: safeLabel,
            ElapsedSec: payload.ElapsedSec,
            ExitCode: payload.ExitCode,
            ExtraVars: safeVars);
    }

    private static string SanitizeLabel(string? label, string fallback)
    {
        string safeLabel = AuditLogger.RedactSensitiveText(label ?? string.Empty)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();
        if (safeLabel.Length == 0) safeLabel = fallback;
        if (safeLabel.Length > MaxLabelChars)
        {
            safeLabel = safeLabel[..(MaxLabelChars - 3)] + "...";
        }
        return safeLabel;
    }

    private static string EscapeJsonStringValue(string value)
    {
        string encoded = JsonSerializer.Serialize(value, TemplateJsonOpts);
        return encoded.Length >= 2 ? encoded[1..^1] : string.Empty;
    }

    private static List<string> CollectLastNonEmptyLines(string stdoutTail, string stderrTail, bool ok, int maxLines)
    {
        var rawPrimary = SplitNonEmptyLines(ok ? stdoutTail : stderrTail);
        var rawSecondary = SplitNonEmptyLines(ok ? stderrTail : stdoutTail);

        var filteredPrimary = FilterNoiseLines(rawPrimary);
        var filteredSecondary = FilterNoiseLines(rawSecondary);

        if (ok)
        {
            var source = filteredPrimary.Count > 0
                ? filteredPrimary
                : (rawPrimary.Count > 0
                    ? rawPrimary
                    : (filteredSecondary.Count > 0 ? filteredSecondary : rawSecondary));

            int start = Math.Max(0, source.Count - maxLines);
            return source.GetRange(start, source.Count - start);
        }

        List<string> primary = filteredPrimary.Count > 0
            ? filteredPrimary
            : (filteredSecondary.Count == 0 ? rawPrimary : []);
        List<string> secondary = filteredSecondary.Count > 0
            ? filteredSecondary
            : (filteredPrimary.Count == 0 ? rawSecondary : []);

        var lines = new List<string>(maxLines);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Prioritize high-signal error lines (stderr first, then stdout), deduplicated preserving order
        foreach (string line in primary.Concat(secondary))
        {
            if (lines.Count >= maxLines) break;
            if (HighSignalErrorRegex.IsMatch(line) && seen.Add(line))
            {
                lines.Add(line);
            }
        }

        // Supplement with tail context lines up to maxLines
        if (lines.Count < maxLines)
        {
            var contextPrimary = primary.Count > 0 ? primary : secondary;
            AppendTailContext(lines, seen, contextPrimary, maxLines);

            if (lines.Count < maxLines && primary.Count > 0 && secondary.Count > 0)
            {
                AppendTailContext(lines, seen, secondary, maxLines);
            }
        }

        return lines;
    }

    private static void AppendTailContext(List<string> target, HashSet<string> seen, List<string> pool, int maxLines)
    {
        var extra = new List<string>();
        for (int i = pool.Count - 1; i >= 0 && target.Count + extra.Count < maxLines; i--)
        {
            string line = pool[i];
            if (seen.Add(line))
            {
                extra.Add(line);
            }
        }
        extra.Reverse();
        target.AddRange(extra);
    }

    private static List<string> FilterNoiseLines(List<string> lines)
    {
        var filtered = new List<string>(lines.Count);
        foreach (string line in lines)
        {
            if (!IsNoiseLine(line))
            {
                filtered.Add(line);
            }
        }
        return filtered;
    }

    private static bool IsNoiseLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return true;
        if (HighSignalErrorRegex.IsMatch(line)) return false;
        return SeparatorOnlyRegex.IsMatch(line)
            || ProgressNoiseRegex.IsMatch(line)
            || RestoreNoiseRegex.IsMatch(line);
    }

    private static string StripAnsi(string text) =>
        string.IsNullOrEmpty(text) ? string.Empty : AnsiEscapeRegex.Replace(text, string.Empty);

    private static List<string> SplitNonEmptyLines(string? text)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return list;

        string normalized = text.Replace("\r\n", "\n");
        foreach (string raw in normalized.Split('\n'))
        {
            string clean;
            if (raw.IndexOf('\r') >= 0)
            {
                clean = string.Empty;
                string[] segments = raw.Split('\r');
                for (int i = segments.Length - 1; i >= 0; i--)
                {
                    string candidate = StripAnsi(segments[i]).Trim();
                    if (candidate.Length > 0)
                    {
                        clean = candidate;
                        break;
                    }
                }
            }
            else
            {
                clean = StripAnsi(raw).Trim();
            }

            if (clean.Length > 0) list.Add(clean);
        }
        return list;
    }

    private static string? ExtractResultText(JsonNode? result)
    {
        if (result?["content"] is JsonArray arr)
        {
            foreach (JsonNode? item in arr)
            {
                string? txt = item?["text"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(txt)) return txt.Trim();
            }
        }
        return null;
    }

    private static string ClampChars(string text, int maxLen)
    {
        if (text.Length <= maxLen) return text;
        if (maxLen <= 3) return text[..Math.Max(0, maxLen)];
        return text[..(maxLen - 3)] + "...";
    }

    private static string ClampTailChars(string text, int maxLen)
    {
        if (text.Length <= maxLen) return text;
        if (maxLen <= 3) return text[^Math.Max(0, maxLen)..];
        return "..." + text[^(maxLen - 3)..];
    }

    private void SafeLogError(string message)
    {
        try { _logError(message); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _httpClient.Dispose();
    }
}
