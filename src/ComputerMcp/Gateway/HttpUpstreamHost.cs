using System.Diagnostics;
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

    private readonly ExternalRouteConfig _config;
    private readonly AuditLogger _auditLogger;
    private readonly HttpClient _http;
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

    public HttpUpstreamHost(ExternalRouteConfig config, AuditLogger auditLogger)
    {
        _config = config;
        _auditLogger = auditLogger;
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(120),
        };
    }

    public async Task<JsonObject?> ForwardAsync(JsonObject message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_config.Url))
        {
            return BuildError(message["id"], -32603, $"HTTP upstream '{Id}' has no url configured.");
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

        try
        {
            State = State == UpstreamState.Connected ? UpstreamState.Connected : UpstreamState.Starting;
            using var req = new HttpRequestMessage(HttpMethod.Post, _config.Url);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

            string? token = ResolveBearerToken();
            if (!string.IsNullOrWhiteSpace(token))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
            if (!string.IsNullOrWhiteSpace(_upstreamSessionId))
            {
                req.Headers.TryAddWithoutValidation("Mcp-Session-Id", _upstreamSessionId);
            }

            req.Content = new StringContent(message.ToJsonString(), Encoding.UTF8, "application/json");

            using var resp = await _http.SendAsync(req, ct);
            if (resp.Headers.TryGetValues("Mcp-Session-Id", out var sessVals))
            {
                string? sid = sessVals.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(sid)) _upstreamSessionId = sid;
            }

            string raw = await resp.Content.ReadAsStringAsync(ct);
            LastActivityUtc = DateTimeOffset.UtcNow;

            if (!resp.IsSuccessStatusCode)
            {
                string errText = $"Upstream HTTP {(int)resp.StatusCode}: {Truncate(raw, 400)}";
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
                string errText = $"Upstream returned non-JSON payload: {Truncate(raw, 300)}";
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
                _auditLogger.LogDone(toolName, ok: ok, elapsedMs: sw.ElapsedMilliseconds, tier: "UPSTREAM_HTTP", error: err, arguments: toolArgs);
            }

            return parsed;
        }
        catch (Exception ex)
        {
            State = UpstreamState.Offline;
            _lastError = ex.Message;
            if (!string.IsNullOrEmpty(toolName))
            {
                _auditLogger.LogDone(toolName, ok: false, elapsedMs: sw.ElapsedMilliseconds, tier: "UPSTREAM_HTTP", error: ex.Message, arguments: toolArgs);
            }
            return hasId ? BuildError(message["id"], -32603, $"HTTP upstream '{Id}' error: {ex.Message}") : null;
        }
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

    private static JsonObject BuildError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    public void Dispose() => _http.Dispose();
}
