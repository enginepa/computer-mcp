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

    public AuditLogger(string? logPath = null, string serverId = "computer-mcp", string origin = "local")
    {
        _logPath = string.IsNullOrWhiteSpace(logPath)
            ? Environment.GetEnvironmentVariable("COMPUTER_MCP_AUDIT_LOG")
            : logPath;
        _serverId = serverId;
        _origin = origin;
    }

    public string? LogPath => _logPath;

    public void LogStart(string tool, JsonObject? arguments, string? tier = null, string? originOverride = null)
    {
        WriteRecord(new
        {
            ts = DateTimeOffset.UtcNow.ToString("O"),
            level = "info",
            component = "mcp",
            @event = "tool_call",
            phase = "start",
            origin = originOverride ?? _origin,
            server = _serverId,
            tool,
            tier,
            arguments = SanitizeArgs(arguments),
        });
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
        WriteRecord(new
        {
            ts = DateTimeOffset.UtcNow.ToString("O"),
            level = ok ? "info" : "error",
            component = "mcp",
            @event = "tool_call",
            phase = ok ? "done" : "error",
            origin = originOverride ?? _origin,
            server = _serverId,
            tool,
            tier,
            captureMode,
            elapsedMs,
            ok,
            estInTokens,
            estOutTokens,
            estImgTokens,
            error = error is null ? null : TruncateString(RedactSensitiveText(error), 400),
            arguments = SanitizeArgs(arguments),
        });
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
                        result[kv.Key] = TruncateString(RedactSensitiveText(s), MaxArgStringLen);
                    }
                }
                else if (jv.TryGetValue<long>(out var l)) result[kv.Key] = l;
                else if (jv.TryGetValue<double>(out var d)) result[kv.Key] = d;
                else if (jv.TryGetValue<bool>(out var b)) result[kv.Key] = b;
                else result[kv.Key] = TruncateString(jv.ToJsonString(), MaxArgStringLen);
            }
            else if (kv.Value is JsonArray arr)
            {
                result[kv.Key] = $"[array:{arr.Count}]";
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

    private static string? TruncateString(string? text, int maxLen)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (text.Length <= maxLen) return text;
        return string.Concat(text.AsSpan(0, maxLen - 14), "...[truncated]");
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
