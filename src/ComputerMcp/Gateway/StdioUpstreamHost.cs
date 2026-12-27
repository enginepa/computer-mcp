using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using ComputerMcp.Core;

namespace ComputerMcp.Gateway;

public enum UpstreamState
{
    Stopped,
    Starting,
    Connected,
    Reconnecting,
    Offline,
}

public sealed class StdioUpstreamHost : IMcpUpstream
{
    private const int MaxResponseChars = 24_000;
    private const int MaxStderrLineChars = 2_048;

    private static readonly string[] SensitiveEnvKeyFragments =
    [
        "TOKEN", "SECRET", "PASSWORD", "PASSWD", "API_KEY", "APIKEY", "AUTH", "COOKIE", "CREDENTIAL",
    ];

    private readonly ExternalRouteConfig _config;
    private readonly AuditLogger _auditLogger;
    private readonly SemaphoreSlim _startLock = new(1, 1);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly string[] _sensitiveEnvValues;

    private Process? _process;
    private long _nextId = 1;
    private volatile bool _disposed;
    private volatile string? _lastError;
    private DateTimeOffset? _lastActivityUtc;

    public StdioUpstreamHost(ExternalRouteConfig config, AuditLogger auditLogger)
    {
        _config = config;
        _auditLogger = auditLogger;
        _sensitiveEnvValues = CollectSensitiveEnvValues(config.Env);
    }

    public string Id => _config.Id;
    public string RoutePath => _config.Path;
    public string Mode => "stdio-child";
    public UpstreamState State { get; private set; } = UpstreamState.Stopped;
    public string? LastError => _lastError;
    public DateTimeOffset? LastActivityUtc => _lastActivityUtc;

    public async Task EnsureStartedAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (State == UpstreamState.Connected && _process is { HasExited: false }) return;

        await _startLock.WaitAsync(ct);
        Process? startedProc = null;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (State == UpstreamState.Connected && _process is { HasExited: false }) return;
            if (string.IsNullOrWhiteSpace(_config.Command))
            {
                State = UpstreamState.Offline;
                _lastError = "Upstream command is empty.";
                throw new InvalidOperationException(_lastError);
            }

            // Clean up any stale/dead previous process before spawning a replacement.
            Process? stale = Interlocked.Exchange(ref _process, null);
            if (stale is not null)
            {
                TerminateAndDisposeProcess(stale);
                FailAllPending(new IOException($"Upstream [{Id}] restarted."));
            }

            State = UpstreamState.Starting;

            var psi = new ProcessStartInfo
            {
                FileName = _config.Command,
                WorkingDirectory = !string.IsNullOrWhiteSpace(_config.Cwd) ? _config.Cwd : Environment.CurrentDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
            };

            foreach (string arg in _config.Args) psi.ArgumentList.Add(arg);

            // Scrub gateway secret environment variables so child upstreams never inherit them
            foreach (string secretKey in new[]
            {
                "COMPUTER_MCP_GATEWAY_PASSWORD",
                "MCP_PROXY_PASSWORD",
                "COMPUTER_MCP_STATIC_TOKEN",
                "COMPUTER_MCP_ADMIN_PASSWORD",
            })
            {
                psi.Environment.Remove(secretKey);
            }
            foreach (string key in psi.Environment.Keys
                .Where(k => k.StartsWith("COMPUTER_MCP_NOTIFY_", StringComparison.OrdinalIgnoreCase))
                .ToList())
            {
                psi.Environment.Remove(key);
            }

            // Properly forward configured env vars to child process
            if (_config.Env is not null)
            {
                foreach (var kv in _config.Env)
                {
                    psi.Environment[kv.Key] = kv.Value;
                }
            }

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.Exited += (_, _) =>
            {
                if (!ReferenceEquals(_process, proc)) return;
                State = _disposed ? UpstreamState.Stopped : UpstreamState.Offline;
                FailAllPending(new IOException($"Upstream [{Id}] exited unexpectedly."));
            };

            if (!proc.Start())
            {
                proc.Dispose();
                State = UpstreamState.Offline;
                _lastError = $"Failed to start process: {SanitizeText(_config.Command)}";
                throw new InvalidOperationException(_lastError);
            }

            startedProc = proc;
            _process = proc;
            _ = Task.Run(() => ReadStdoutLoopAsync(proc));
            _ = Task.Run(() => ReadStderrLoopAsync(proc));

            // Handshake initialize + notifications/initialized
            var initReq = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "initialize",
                ["params"] = new JsonObject
                {
                    ["protocolVersion"] = "2025-03-26",
                    ["capabilities"] = new JsonObject(),
                    ["clientInfo"] = new JsonObject { ["name"] = "computer-mcp-gateway", ["version"] = AppVersion.Current },
                }
            };
            await SendInternalAsync(initReq, timeoutMs: 20_000, ct);
            await SendNotificationAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized", ["params"] = new JsonObject() }, ct);

            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(StdioUpstreamHost));
            }

            State = UpstreamState.Connected;
            _lastError = null;
        }
        catch (Exception ex)
        {
            if (startedProc is not null)
            {
                if (ReferenceEquals(_process, startedProc))
                {
                    Interlocked.CompareExchange(ref _process, null, startedProc);
                }
                TerminateAndDisposeProcess(startedProc);
                FailAllPending(new IOException($"Upstream [{Id}] startup failed."));
            }
            State = _disposed ? UpstreamState.Stopped : UpstreamState.Offline;
            _lastError = SanitizeText(ex.Message);
            throw;
        }
        finally
        {
            _startLock.Release();
        }
    }

    public async Task<JsonObject?> ForwardAsync(JsonObject incoming, CancellationToken ct = default)
    {
        string method = incoming["method"]?.GetValue<string>() ?? string.Empty;
        JsonNode? clientId = incoming["id"];
        bool hasId = clientId is not null;

        if (method == "notifications/initialized" || method == "notifications/cancelled")
        {
            return null;
        }

        await EnsureStartedAsync(ct);
        _lastActivityUtc = DateTimeOffset.UtcNow;

        if (method == "initialize")
        {
            string reqVer = incoming["params"]?["protocolVersion"]?.GetValue<string>() ?? "2025-03-26";
            return hasId ? new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = clientId!.DeepClone(),
                ["result"] = new JsonObject
                {
                    ["protocolVersion"] = reqVer,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = Id, ["version"] = AppVersion.Current },
                }
            } : null;
        }

        if (method == "ping")
        {
            return hasId ? new JsonObject { ["jsonrpc"] = "2.0", ["id"] = clientId!.DeepClone(), ["result"] = new JsonObject() } : null;
        }

        if (!hasId)
        {
            await SendNotificationAsync(incoming, ct);
            return null;
        }

        bool isToolCall = method == "tools/call";
        string toolName = isToolCall ? (incoming["params"]?["name"]?.GetValue<string>() ?? "unknown") : method;
        JsonObject? toolArgs = isToolCall ? incoming["params"]?["arguments"] as JsonObject : null;
        var sw = Stopwatch.StartNew();

        if (isToolCall)
        {
            _auditLogger.LogStart(toolName, toolArgs, tier: Id, originOverride: "remote");
        }

        try
        {
            JsonObject upstreamResp = await SendInternalAsync(incoming, timeoutMs: 120_000, ct);
            upstreamResp["id"] = clientId!.DeepClone();
            ClampToolTextIfNeeded(upstreamResp);

            if (isToolCall)
            {
                sw.Stop();
                bool ok = upstreamResp["error"] is null && upstreamResp["result"]?["isError"]?.GetValue<bool>() != true;
                string? err = ok ? null : ExtractRpcErrorMessage(upstreamResp);
                _auditLogger.LogDone(toolName, toolArgs, sw.ElapsedMilliseconds, ok, tier: Id, error: err, originOverride: "remote");
            }
            return upstreamResp;
        }
        catch (Exception ex)
        {
            string safeErr = SanitizeText(ex.Message);
            _lastError = safeErr;
            if (isToolCall)
            {
                sw.Stop();
                _auditLogger.LogDone(toolName, toolArgs, sw.ElapsedMilliseconds, ok: false, tier: Id, error: safeErr, originOverride: "remote");
            }
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = clientId!.DeepClone(),
                ["error"] = new JsonObject { ["code"] = -32000, ["message"] = $"Upstream [{Id}] error: {safeErr}" }
            };
        }
    }

    private async Task<JsonObject> SendInternalAsync(JsonObject req, int timeoutMs, CancellationToken ct)
    {
        if (_process is null || _process.HasExited)
            throw new IOException($"Upstream [{Id}] is not running.");

        long internalId = Interlocked.Increment(ref _nextId);
        var cloned = req.DeepClone().AsObject();
        cloned["id"] = internalId;

        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[internalId] = tcs;

        try
        {
            await _writeLock.WaitAsync(ct);
            try
            {
                await _process.StandardInput.WriteLineAsync(cloned.ToJsonString());
                await _process.StandardInput.FlushAsync(ct);
            }
            finally
            {
                _writeLock.Release();
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);
            return await tcs.Task.WaitAsync(timeoutCts.Token);
        }
        finally
        {
            _pending.TryRemove(internalId, out _);
        }
    }

    private async Task SendNotificationAsync(JsonObject msg, CancellationToken ct)
    {
        if (_process is null || _process.HasExited) return;
        await _writeLock.WaitAsync(ct);
        try
        {
            await _process.StandardInput.WriteLineAsync(msg.ToJsonString());
            await _process.StandardInput.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadStdoutLoopAsync(Process proc)
    {
        try
        {
            string? line;
            while ((line = await proc.StandardOutput.ReadLineAsync()) is not null)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                try
                {
                    if (JsonNode.Parse(trimmed) is not JsonObject obj) continue;
                    if (obj["id"] is JsonValue idVal && idVal.TryGetValue<long>(out long reqId))
                    {
                        if (_pending.TryRemove(reqId, out var tcs))
                        {
                            tcs.TrySetResult(obj);
                        }
                    }
                }
                catch
                {
                    // Ignore non-JSON stdout noise from child process
                }
            }
        }
        catch { }
        finally
        {
            if (ReferenceEquals(_process, proc))
            {
                State = _disposed ? UpstreamState.Stopped : UpstreamState.Offline;
                FailAllPending(new IOException($"Upstream [{Id}] stdout stream closed."));
            }
        }
    }

    private async Task ReadStderrLoopAsync(Process proc)
    {
        try
        {
            string? line;
            while ((line = await proc.StandardError.ReadLineAsync()) is not null)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    string safeLine = SanitizeText(line);
                    if (safeLine.Length > MaxStderrLineChars)
                    {
                        safeLine = safeLine[..MaxStderrLineChars] + "...";
                    }
                    Console.Error.WriteLine($"[upstream:{Id}] {safeLine}");
                }
            }
        }
        catch { }
    }

    private static string? ExtractRpcErrorMessage(JsonObject resp)
    {
        string? errMsg = resp["error"]?["message"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(errMsg)) return errMsg.Trim();
        if (resp["error"] is JsonNode errNode)
        {
            string raw = errNode.ToJsonString();
            if (!string.IsNullOrWhiteSpace(raw)) return raw;
        }
        if (resp["result"]?["content"] is JsonArray contentArr)
        {
            foreach (JsonNode? item in contentArr)
            {
                if (item is JsonObject obj &&
                    string.Equals(obj["type"]?.GetValue<string>(), "text", StringComparison.OrdinalIgnoreCase))
                {
                    string? txt = obj["text"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(txt)) return txt.Trim();
                }
            }
            foreach (JsonNode? item in contentArr)
            {
                string? txt = item?["text"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(txt)) return txt.Trim();
            }
        }
        return "upstream tool returned isError=true";
    }

    private static void ClampToolTextIfNeeded(JsonObject resp)
    {
        if (resp["result"]?["content"] is not JsonArray arr) return;
        foreach (JsonNode? item in arr)
        {
            if (item is JsonObject obj && obj["type"]?.GetValue<string>() == "text")
            {
                string? text = obj["text"]?.GetValue<string>();
                if (text is not null && text.Length > MaxResponseChars)
                {
                    var (clamped, _) = ProcessJobManager.TruncateOutput(text, MaxResponseChars);
                    obj["text"] = clamped;
                }
            }
        }
    }

    private string SanitizeText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string safe = AuditLogger.RedactSensitiveText(text);
        foreach (string secret in _sensitiveEnvValues)
        {
            safe = safe.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
        }
        return safe;
    }

    private static string[] CollectSensitiveEnvValues(Dictionary<string, string>? env)
    {
        if (env is null || env.Count == 0) return [];
        var values = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kv in env)
        {
            if (string.IsNullOrWhiteSpace(kv.Value) || kv.Value.Length < 6) continue;
            if (SensitiveEnvKeyFragments.Any(f => kv.Key.Contains(f, StringComparison.OrdinalIgnoreCase)))
            {
                values.Add(kv.Value);
            }
        }
        return [.. values];
    }

    private void FailAllPending(Exception ex)
    {
        foreach (var kv in _pending)
        {
            if (_pending.TryRemove(kv.Key, out var tcs))
            {
                tcs.TrySetException(ex);
            }
        }
    }

    private static void TerminateAndDisposeProcess(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch { }
        finally
        {
            try { proc.Dispose(); } catch { }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        State = UpstreamState.Stopped;
        Process? proc = Interlocked.Exchange(ref _process, null);
        if (proc is not null)
        {
            TerminateAndDisposeProcess(proc);
        }
        FailAllPending(new ObjectDisposedException(nameof(StdioUpstreamHost)));
    }
}
