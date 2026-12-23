using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ComputerMcp.Core;

public sealed class AuditLogger
{
    private const long MaxFileBytes = 10 * 1024 * 1024; // 10 MB
    private const int MaxBackups = 5;
    private const int MaxArgStringLen = 320;

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly Regex SensitiveKeyRegex = new(
        @"(token|secret|password|passwd|authorization|cookie|api[_-]?key|credential)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BearerValueRegex = new(
        @"\b(Bearer|Basic)\s+(?:""[^""]*""|'[^']*'|[^\s""',;]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex HeaderApiKeyRegex = new(
        @"\b(x-api-key\s*[:=]\s*)(?:""[^""]*""|'[^']*'|[^\s""',;]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BareProviderKeyRegex = new(
        @"\b(?:ghp_[A-Za-z0-9]{16,}|github_pat_[A-Za-z0-9_]{20,}|sk-[A-Za-z0-9_-]{16,}|AIza[0-9A-Za-z_-]{20,}|xox[baprs]-[A-Za-z0-9-]{10,})\b",
        RegexOptions.Compiled);

    private static readonly Regex EnvAssignmentSecretRegex = new(
        @"(\b[A-Z0-9_]*(?:MCP_PROXY_PASSWORD|API[_-]?KEY|TOKEN|SECRET|PASSWORD|PASSWD|COOKIE|CREDENTIAL)\s*=\s*)(?:""[^""]*""|'[^']*'|[^\s&;""',}]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CliSecretFlagRegex = new(
        @"(--(?:token|api[_-]?key|password|passwd|secret|bearer|auth-token|access-token|cookie|credential))(\s+|=)(?:""[^""]*""|'[^']*'|[^\s""',;]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InlineJsonSecretRegex = new(
        @"(""(?:password|passwd|token|secret|api[_-]?key|authorization|cookie|credential)""\s*:\s*)""[^""]*""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly object _gate = new();
    private readonly string? _logPath;
    private readonly string _serverId;
    private readonly string _origin;
    private readonly StateStore? _stateStore;

    public AuditLogger(string? logPath = null, string serverId = "computer-mcp", string origin = "local", StateStore? stateStore = null)
    {
        _logPath = string.IsNullOrWhiteSpace(logPath)
            ? Environment.GetEnvironmentVariable("COMPUTER_MCP_AUDIT_LOG")
            : logPath;
        _serverId = serverId;
        _origin = origin;
        _stateStore = stateStore;
    }

    public string? LogPath => _logPath;

    public void LogStart(string tool, JsonObject? arguments, string? tier = null, string? originOverride = null)
    {
        string ts = DateTimeOffset.UtcNow.ToString("O");
        string effectiveOrigin = originOverride ?? _origin;
        var sanitized = SanitizeArgs(arguments);
        WriteRecord(new
        {
            ts,
            level = "info",
            component = "mcp",
            @event = "tool_call",
            phase = "start",
            origin = effectiveOrigin,
            server = _serverId,
            tool,
            tier,
            arguments = sanitized,
        });
        PersistAuditEvent(new AuditEventDbRow(
            ts, "info", "mcp", "tool_call", "start", effectiveOrigin, _serverId,
            tool, tier, null, null, null, null, null, null, null,
            JsonSerializer.Serialize(sanitized, JsonOpts)));
    }

    public void LogDone(
        string tool,
        JsonObject? arguments,
        long elapsedMs,
        bool ok,
        string? tier = null,
        string? captureMode = null,
        string? error = null,
        string? originOverride = null,
        int? estInTokens = null,
        int? estOutTokens = null,
        int? estImgTokens = null)
    {
        string ts = DateTimeOffset.UtcNow.ToString("O");
        string level = ok ? "info" : "error";
        string phase = ok ? "done" : "error";
        string effectiveOrigin = originOverride ?? _origin;
        string? cleanErr = error is null ? null : TruncateString(RedactSensitiveText(error), 400);
        var sanitized = SanitizeArgs(arguments);
        WriteRecord(new
        {
            ts,
            level,
            component = "mcp",
            @event = "tool_call",
            phase,
            origin = effectiveOrigin,
            server = _serverId,
            tool,
            tier,
            captureMode,
            elapsedMs,
            ok,
            estInTokens,
            estOutTokens,
            estImgTokens,
            error = cleanErr,
            arguments = sanitized,
        });
        PersistAuditEvent(new AuditEventDbRow(
            ts, level, "mcp", "tool_call", phase, effectiveOrigin, _serverId,
            tool, tier, captureMode, elapsedMs, ok, estInTokens, estOutTokens, estImgTokens,
            cleanErr, JsonSerializer.Serialize(sanitized, JsonOpts)));
    }

    private void PersistAuditEvent(AuditEventDbRow row)
    {
        if (_stateStore is null) return;
        try
        {
            _stateStore.InsertAuditEvent(row);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[AuditLogger] Failed to write SQLite audit event: {ex.Message}");
        }
    }

    public static Dictionary<string, object?> SanitizeArgs(JsonObject? args)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (args is null) return result;

        foreach (var kv in args)
        {
            if (SensitiveKeyRegex.IsMatch(kv.Key))
            {
                result[kv.Key] = "[REDACTED]";
                continue;
            }

            if (kv.Value is null)
            {
                result[kv.Key] = null;
            }
            else if (kv.Value is JsonValue jv)
            {
                if (jv.TryGetValue<string>(out var s))
                {
                    if (s.Contains("base64,", StringComparison.OrdinalIgnoreCase) ||
                        s.StartsWith("base64://", StringComparison.OrdinalIgnoreCase))
                    {
                        result[kv.Key] = "[REDACTED_BASE64]";
                    }
                    else
                    {
                        result[kv.Key] = TruncateString(RedactSensitiveText(s), MaxArgStringLen, originalLen: s.Length);
                    }
                }
                else if (jv.TryGetValue<long>(out var l)) result[kv.Key] = l;
                else if (jv.TryGetValue<double>(out var d)) result[kv.Key] = d;
                else if (jv.TryGetValue<bool>(out var b)) result[kv.Key] = b;
                else result[kv.Key] = TruncateString(jv.ToJsonString(), MaxArgStringLen);
            }
            else if (kv.Value is JsonArray arr)
            {
                result[kv.Key] = string.Equals(kv.Key, "edits", StringComparison.OrdinalIgnoreCase)
                    ? SummarizeEditsArray(arr)
                    : $"[array:{arr.Count}]";
            }
            else
            {
                result[kv.Key] = "[object]";
            }
        }

        return result;
    }

    public static string RedactSensitiveText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        string redacted = InlineJsonSecretRegex.Replace(text, "$1\"[REDACTED]\"");
        redacted = CliSecretFlagRegex.Replace(redacted, "$1$2[REDACTED]");
        redacted = EnvAssignmentSecretRegex.Replace(redacted, "$1[REDACTED]");
        redacted = HeaderApiKeyRegex.Replace(redacted, "$1[REDACTED]");
        redacted = BearerValueRegex.Replace(redacted, "$1 [REDACTED]");
        redacted = BareProviderKeyRegex.Replace(redacted, "[REDACTED_KEY]");
        return redacted;
    }

    private static string SummarizeEditsArray(JsonArray arr)
    {
        if (arr.Count == 0) return "[edits:0]";

        int totalOldChars = 0;
        int totalNewChars = 0;
        string? firstOld = null;
        string? firstNew = null;

        foreach (JsonNode? item in arr)
        {
            if (item is not JsonObject obj) continue;
            string oldStr = TryGetJsonString(obj, "oldText") ?? TryGetJsonString(obj, "old_text") ?? string.Empty;
            string newStr = TryGetJsonString(obj, "newText") ?? TryGetJsonString(obj, "new_text") ?? string.Empty;
            totalOldChars += oldStr.Length;
            totalNewChars += newStr.Length;
            if (firstOld is null && firstNew is null)
            {
                firstOld = CompactPreview(oldStr, 60);
                firstNew = CompactPreview(newStr, 60);
            }
        }

        string previewPart = firstOld is not null || firstNew is not null
            ? $", first=\"{firstOld ?? string.Empty}\"->\"{firstNew ?? string.Empty}\""
            : string.Empty;
        string summary = $"[edits:{arr.Count}, oldChars={totalOldChars}, newChars={totalNewChars}{previewPart}]";
        return TruncateString(summary, MaxArgStringLen) ?? summary;
    }

    private static string? TryGetJsonString(JsonObject obj, string key)
    {
        try
        {
            return obj[key] is JsonValue jv && jv.TryGetValue<string>(out string? s) ? s : null;
        }
        catch
        {
            return null;
        }
    }

    private static string CompactPreview(string raw, int maxLen)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        if (raw.Contains("base64,", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("base64://", StringComparison.OrdinalIgnoreCase))
        {
            return "[REDACTED_BASE64]";
        }

        string clean = RedactSensitiveText(raw)
            .Replace("\r\n", " ")
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace('\t', ' ')
            .Trim();
        if (clean.Length <= maxLen) return clean;
        return maxLen <= 3 ? clean[..Math.Max(0, maxLen)] : string.Concat(clean.AsSpan(0, maxLen - 3), "...");
    }

    private static string? TruncateString(string? text, int maxLen, int? originalLen = null)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (text.Length <= maxLen) return text;
        int reportedLen = originalLen ?? text.Length;
        string suffix = $"...[truncated, len={reportedLen}]";
        int keep = Math.Max(0, maxLen - suffix.Length);
        return string.Concat(text.AsSpan(0, keep), suffix);
    }

    private void WriteRecord(object payload)
    {
        if (string.IsNullOrWhiteSpace(_logPath)) return;

        try
        {
            string line = JsonSerializer.Serialize(payload, JsonOpts) + "\n";
            lock (_gate)
            {
                string? dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                RotateIfNeeded(_logPath);
                File.AppendAllText(_logPath, line, Utf8NoBom);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[AuditLogger] Failed to write audit log: {ex.Message}");
        }
    }

    private static void RotateIfNeeded(string logPath)
    {
        if (!File.Exists(logPath)) return;
        var info = new FileInfo(logPath);
        if (info.Length < MaxFileBytes) return;

        for (int i = MaxBackups; i >= 1; i--)
        {
            string src = i == 1 ? logPath : $"{logPath}.{i - 1}";
            string dst = $"{logPath}.{i}";
            if (File.Exists(src))
            {
                File.Move(src, dst, overwrite: true);
            }
        }
    }
}
