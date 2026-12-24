// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using ComputerMcp.Core;

namespace ComputerMcp.Gateway;

public interface IMcpUpstream : IDisposable
{
    string Id { get; }
    string RoutePath { get; }
    string Mode { get; }
    UpstreamState State { get; }
    DateTimeOffset? LastActivityUtc { get; }
    string? LastError { get; }
    Task<JsonObject?> ForwardAsync(JsonObject message, CancellationToken ct = default);
}

public sealed class HttpUpstreamHost : IMcpUpstream
{
    private const int MaxResponseChars = 24_000;
    public const int MaxRawResponseBytes = 4 * 1024 * 1024; // 4 MB hard cap
    public const int DefaultTimeoutSeconds = 60;
    public const int MaxTimeoutSeconds = 120;
    private const int MaxSessionIdLength = 256;

    private static readonly HashSet<string> BlockedMetadataHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "169.254.169.254",
        "169.254.170.2",
        "metadata.google.internal",
        "metadata.goog",
        "fd00:ec2::254",
    };

    private static readonly IPAddress AwsIpv6MetadataIp = IPAddress.Parse("fd00:ec2::254");

    private readonly ExternalRouteConfig _config;
    private readonly AuditLogger _auditLogger;
    private readonly HttpClient _http;
    private readonly TimeSpan _requestTimeout;
    private readonly int _maxRawResponseBytes;
    private readonly object _tokenLock = new();

    private string? _cachedToken;
    private DateTime _cachedTokenWriteUtc;
    private string? _upstreamSessionId;
    private volatile string? _lastError;

    public string Id => _config.Id;
    public string RoutePath => _config.Path;
    public string Mode => "http-upstream";
    public UpstreamState State { get; private set; } = UpstreamState.Stopped;
    public DateTimeOffset? LastActivityUtc { get; private set; }
    public string? LastError => _lastError;

    public HttpUpstreamHost(
        ExternalRouteConfig config,
        AuditLogger auditLogger,
        HttpMessageHandler? handler = null,
        TimeSpan? timeout = null,
        int maxRawResponseBytes = MaxRawResponseBytes)
    {
        _config = config;
        _auditLogger = auditLogger;
        double clampedSec = Math.Clamp((timeout ?? TimeSpan.FromSeconds(DefaultTimeoutSeconds)).TotalSeconds, 1, MaxTimeoutSeconds);
        _requestTimeout = TimeSpan.FromSeconds(clampedSec);
        _maxRawResponseBytes = Math.Clamp(maxRawResponseBytes, 1024, MaxRawResponseBytes);

        HttpMessageHandler effectiveHandler = handler ?? new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
        };
        _http = new HttpClient(effectiveHandler, disposeHandler: handler is null)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public static bool TryValidateUpstreamUrl(string? rawUrl, out Uri? uri, out string? error)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            error = "Upstream URL is empty.";
            return false;
        }
        string trimmed = rawUrl.Trim();
        if (trimmed.Contains('\\') || trimmed.Any(c => c < 0x20 || c == 0x7F))
        {
            error = "Upstream URL contains disallowed control characters or backslashes.";
            return false;
        }
        int schemeSep = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeSep > 0)
        {
            int authStart = schemeSep + 3;
            int authEnd = trimmed.IndexOfAny(['/', '?', '#'], authStart);
            string authority = authEnd < 0 ? trimmed[authStart..] : trimmed[authStart..authEnd];
            if (authority.Contains('@'))
            {
                error = "Upstream URL must not embed credentials (user:pass@host).";
                return false;
            }
        }
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed))
        {
            error = $"Invalid upstream URL: '{AuditLogger.RedactSensitiveText(trimmed)}'.";
            return false;
        }
        if (!parsed.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
            !parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            error = $"Disallowed upstream URL scheme '{parsed.Scheme}' (only http/https allowed).";
            return false;
        }
        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "Upstream URL must not embed credentials (user:pass@host).";
            return false;
        }

        string host = parsed.Host.Trim('[', ']').TrimEnd('.');
        if (BlockedMetadataHosts.Contains(host))
        {
            error = $"Blocked cloud metadata upstream host '{host}' (SSRF protection).";
            return false;
        }

        if (IPAddress.TryParse(host, out IPAddress? ip))
        {
            byte[] bytes = ip.GetAddressBytes();
            // Block IPv4 link-local metadata range 169.254.0.0/16
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && bytes[0] == 169 && bytes[1] == 254)
            {
                error = $"Blocked link-local metadata IP '{ip}' (SSRF protection).";
                return false;
            }
            if (ip.IsIPv4MappedToIPv6)
            {
                byte[] mapped = ip.MapToIPv4().GetAddressBytes();
                if (mapped[0] == 169 && mapped[1] == 254)
                {
                    error = $"Blocked link-local metadata IP '{ip}' (SSRF protection).";
                    return false;
                }
            }
            // Block IPv6 link-local (fe80::/10) and expanded AWS IPv6 metadata address (fd00:ec2::254)
            if (ip.IsIPv6LinkLocal || ip.Equals(AwsIpv6MetadataIp))
            {
                error = $"Blocked cloud metadata IPv6 address '{ip}' (SSRF protection).";
                return false;
            }
        }

        uri = parsed;
        error = null;
        return true;
    }

    public async Task<JsonObject?> ForwardAsync(JsonObject message, CancellationToken ct = default)
    {
        if (!TryValidateUpstreamUrl(_config.Url, out Uri? upstreamUri, out string? urlError))
        {
            State = UpstreamState.Offline;
            _lastError = urlError;
            return BuildError(message["id"], -32603, $"HTTP upstream '{Id}' rejected: {urlError}");
        }

        string method = message["method"]?.GetValue<string>() ?? string.Empty;
        bool hasId = message.ContainsKey("id") && message["id"] is not null;
        string? toolName = method == "tools/call" ? message["params"]?["name"]?.GetValue<string>() : null;
        JsonObject? toolArgs = method == "tools/call" ? message["params"]?["arguments"] as JsonObject : null;
        var sw = Stopwatch.StartNew();

        if (!string.IsNullOrEmpty(toolName))
        {
            _auditLogger.LogStart(toolName, tier: "UPSTREAM_HTTP", arguments: toolArgs);
        }

        string? activeToken = null;
        try
        {
            State = State == UpstreamState.Connected ? UpstreamState.Connected : UpstreamState.Starting;

            // Construct a clean request — never forward gateway Authorization, Cookie, or proxy headers.
            using var req = new HttpRequestMessage(HttpMethod.Post, upstreamUri);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

            activeToken = ResolveBearerToken();
            if (!string.IsNullOrWhiteSpace(activeToken))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
            }
            if (!string.IsNullOrWhiteSpace(_upstreamSessionId))
            {
                req.Headers.TryAddWithoutValidation("Mcp-Session-Id", _upstreamSessionId);
            }

            req.Content = new StringContent(message.ToJsonString(), Encoding.UTF8, "application/json");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_requestTimeout);

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);

            // Explicitly reject redirects (including if an injected handler followed one cross-origin)
            // so credentials are never leaked to redirect targets.
            int statusCode = (int)resp.StatusCode;
            bool crossOriginRedirect = resp.RequestMessage?.RequestUri is Uri finalUri &&
                (!string.Equals(upstreamUri!.Scheme, finalUri.Scheme, StringComparison.OrdinalIgnoreCase) ||
                 !string.Equals(upstreamUri.Host, finalUri.Host, StringComparison.OrdinalIgnoreCase) ||
                 upstreamUri.Port != finalUri.Port);
            if (statusCode is >= 300 and < 400 || crossOriginRedirect)
            {
                string errText = crossOriginRedirect && statusCode is < 300 or >= 400
                    ? "Upstream cross-origin redirect rejected to prevent SSRF/header leakage."
                    : $"Upstream HTTP redirect ({statusCode}) rejected to prevent SSRF/header leakage.";
                State = UpstreamState.Offline;
                _lastError = errText;
                if (!string.IsNullOrEmpty(toolName))
                {
                    _auditLogger.LogDone(toolName, ok: false, elapsedMs: sw.ElapsedMilliseconds, tier: "UPSTREAM_HTTP", error: errText, arguments: toolArgs);
                }
                return hasId ? BuildError(message["id"], -32603, errText) : null;
            }

            if (resp.Headers.TryGetValues("Mcp-Session-Id", out var sessVals))
            {
                string? sid = SanitizeSessionId(sessVals.FirstOrDefault());
                if (!string.IsNullOrWhiteSpace(sid)) _upstreamSessionId = sid;
            }

            if (resp.Content.Headers.ContentLength is long contentLen && contentLen > _maxRawResponseBytes)
            {
                string errText = $"Upstream response exceeded size cap ({contentLen} > {_maxRawResponseBytes} bytes).";
                State = UpstreamState.Offline;
                _lastError = errText;
                if (!string.IsNullOrEmpty(toolName))
                {
                    _auditLogger.LogDone(toolName, ok: false, elapsedMs: sw.ElapsedMilliseconds, tier: "UPSTREAM_HTTP", error: errText, arguments: toolArgs);
                }
                return hasId ? BuildError(message["id"], -32603, errText) : null;
            }

            string raw = await ReadBodyCappedAsync(resp.Content, _maxRawResponseBytes, timeoutCts.Token);
            LastActivityUtc = DateTimeOffset.UtcNow;

            if (!resp.IsSuccessStatusCode)
            {
                string safeBody = SanitizeErrorText(Truncate(raw, 400), activeToken);
                string errText = $"Upstream HTTP {statusCode}: {safeBody}";
                State = UpstreamState.Offline;
                _lastError = errText;
                if (!string.IsNullOrEmpty(toolName))
                {
                    _auditLogger.LogDone(toolName, ok: false, elapsedMs: sw.ElapsedMilliseconds, tier: "UPSTREAM_HTTP", error: errText, arguments: toolArgs);
                }
                return hasId ? BuildError(message["id"], -32603, errText) : null;
            }

            State = UpstreamState.Connected;
            _lastError = null;

            if (!hasId || string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            JsonObject? parsed = ParseJsonOrSse(raw);
            if (parsed is null)
            {
                string safeBody = SanitizeErrorText(Truncate(raw, 300), activeToken);
                string errText = $"Upstream returned non-JSON payload: {safeBody}";
                if (!string.IsNullOrEmpty(toolName))
                {
                    _auditLogger.LogDone(toolName, ok: false, elapsedMs: sw.ElapsedMilliseconds, tier: "UPSTREAM_HTTP", error: errText, arguments: toolArgs);
                }
                return BuildError(message["id"], -32603, errText);
            }

            ClampLargeTextContent(parsed);
            if (!string.IsNullOrEmpty(toolName))
            {
                bool ok = !parsed.ContainsKey("error") && !(parsed["result"]?["isError"]?.GetValue<bool>() ?? false);
                string? err = parsed["error"]?["message"]?.GetValue<string>();
                string? safeErr = err is null ? null : SanitizeErrorText(err, activeToken);
                _auditLogger.LogDone(toolName, ok: ok, elapsedMs: sw.ElapsedMilliseconds, tier: "UPSTREAM_HTTP", error: safeErr, arguments: toolArgs);
            }

            return parsed;
        }
        catch (Exception ex)
        {
            string safeEx = SanitizeErrorText(ex.Message, activeToken);
            State = UpstreamState.Offline;
            _lastError = safeEx;
            if (!string.IsNullOrEmpty(toolName))
            {
                _auditLogger.LogDone(toolName, ok: false, elapsedMs: sw.ElapsedMilliseconds, tier: "UPSTREAM_HTTP", error: safeEx, arguments: toolArgs);
            }
            return hasId ? BuildError(message["id"], -32603, $"HTTP upstream '{Id}' error: {safeEx}") : null;
        }
    }

    private static async Task<string> ReadBodyCappedAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using Stream stream = await content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[8192];
        int total = 0;
        while (true)
        {
            int read = await stream.ReadAsync(buffer, ct);
            if (read <= 0) break;
            total += read;
            if (total > maxBytes)
            {
                throw new InvalidOperationException($"Upstream response exceeded size cap ({maxBytes} bytes).");
            }
            ms.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string? SanitizeSessionId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string trimmed = raw.Trim();
        if (trimmed.Length > MaxSessionIdLength) return null;
        if (trimmed.Any(c => c < 0x20 || c == 0x7F)) return null;
        return trimmed;
    }

    private string? ResolveBearerToken()
    {
        if (!string.IsNullOrWhiteSpace(_config.BearerTokenEnv))
        {
            string? envVal = Environment.GetEnvironmentVariable(_config.BearerTokenEnv);
            if (!string.IsNullOrWhiteSpace(envVal)) return envVal.Trim();
        }

        if (string.IsNullOrWhiteSpace(_config.BearerTokenFile)) return null;
        string path = Environment.ExpandEnvironmentVariables(_config.BearerTokenFile);
        if (!File.Exists(path)) return null;

        lock (_tokenLock)
        {
            DateTime writeUtc = File.GetLastWriteTimeUtc(path);
            if (_cachedToken is not null && writeUtc == _cachedTokenWriteUtc)
            {
                return _cachedToken;
            }

            string text = File.ReadAllText(path, Encoding.UTF8);
            string? resolved;
            if (string.IsNullOrWhiteSpace(_config.BearerTokenJsonPath))
            {
                resolved = text.Trim();
            }
            else
            {
                JsonNode? cur = JsonNode.Parse(text);
                foreach (string seg in _config.BearerTokenJsonPath.Split('.', StringSplitOptions.RemoveEmptyEntries))
                {
                    cur = cur is JsonObject obj ? obj[seg] : null;
                    if (cur is null) break;
                }
                resolved = cur?.GetValue<string>()?.Trim();
            }

            _cachedToken = resolved;
            _cachedTokenWriteUtc = writeUtc;
            return _cachedToken;
        }
    }

    private static JsonObject? ParseJsonOrSse(string raw)
    {
        string trimmed = raw.Trim();
        if (trimmed.StartsWith('{'))
        {
            try { return JsonNode.Parse(trimmed) as JsonObject; }
            catch { return null; }
        }

        JsonObject? last = null;
        foreach (string line in trimmed.Split('\n'))
        {
            string l = line.Trim();
            if (!l.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
            string payload = l[5..].Trim();
            if (string.IsNullOrEmpty(payload) || !payload.StartsWith('{')) continue;
            try
            {
                if (JsonNode.Parse(payload) is JsonObject obj) last = obj;
            }
            catch { }
        }
        return last;
    }

    private static void ClampLargeTextContent(JsonObject resp)
    {
        if (resp["result"]?["content"] is not JsonArray arr) return;
        foreach (var item in arr)
        {
            if (item is JsonObject obj && obj["type"]?.GetValue<string>() == "text")
            {
                string? txt = obj["text"]?.GetValue<string>();
                if (txt is not null && txt.Length > MaxResponseChars)
                {
                    obj["text"] = txt[..MaxResponseChars] + $"\n...[truncated {txt.Length - MaxResponseChars} chars by ComputerMcp Gateway]";
                }
            }
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "...";

    private static string SanitizeErrorText(string? text, string? activeToken = null)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string safe = AuditLogger.RedactSensitiveText(text);
        if (!string.IsNullOrWhiteSpace(activeToken) && activeToken.Length >= 6)
        {
            safe = safe.Replace(activeToken, "[REDACTED]", StringComparison.Ordinal);
        }
        return safe;
    }

    private static JsonObject BuildError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    public void Dispose() => _http.Dispose();
}
