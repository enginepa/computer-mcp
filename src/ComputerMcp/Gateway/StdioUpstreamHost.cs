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

    private readonly ExternalRouteConfig _config;
    private readonly AuditLogger _auditLogger;
    private readonly SemaphoreSlim _startLock = new(1, 1);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonObject>> _pending = new();

    private Process? _process;
    private long _nextId = 1;
    private bool _disposed;
    private string? _lastError;
    private DateTimeOffset? _lastActivityUtc;

    public StdioUpstreamHost(ExternalRouteConfig config, AuditLogger auditLogger)
    {
        _config = config;
        _auditLogger = auditLogger;
    }

    public string Id => _config.Id;
    public string RoutePath => _config.Path;
    public string Mode => "stdio-child";
    public UpstreamState State { get; private set; } = UpstreamState.Stopped;
    public string? LastError => _lastError;
    public DateTimeOffset? LastActivityUtc => _lastActivityUtc;

    public async Task EnsureStartedAsync(CancellationToken ct = default)
    {
        if (State == UpstreamState.Connected && _process is { HasExited: false }) return;

        await _startLock.WaitAsync(ct);
        try
        {
            if (State == UpstreamState.Connected && _process is { HasExited: false }) return;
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
                State = _disposed ? UpstreamState.Stopped : UpstreamState.Offline;
                foreach (var kv in _pending)
                {
                    if (_pending.TryRemove(kv.Key, out var tcs))
                    {
                        tcs.TrySetException(new IOException($"Upstream [{Id}] exited unexpectedly."));
                    }
                }
            };

            if (!proc.Start())
            {
                State = UpstreamState.Offline;
                _lastError = $"Failed to start process: {_config.Command}";
                throw new InvalidOperationException(_lastError);
            }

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
                    ["clientInfo"] = new JsonObject { ["name"] = "computer-mcp-gateway", ["version"] = "1.7.0" },
                }
            };
            await SendInternalAsync(initReq, timeoutMs: 20_000, ct);
            await SendNotificationAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized", ["params"] = new JsonObject() }, ct);

            State = UpstreamState.Connected;
            _lastError = null;
        }
        catch (Exception ex)
        {
            State = UpstreamState.Offline;
            _lastError = ex.Message;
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
                    ["serverInfo"] = new JsonObject { ["name"] = Id, ["version"] = "1.7.0" },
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
            _lastError = ex.Message;
            if (isToolCall)
            {
                sw.Stop();
                _auditLogger.LogDone(toolName, toolArgs, sw.ElapsedMilliseconds, ok: false, tier: Id, error: ex.Message, originOverride: "remote");
            }
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = clientId!.DeepClone(),
                ["error"] = new JsonObject { ["code"] = -32000, ["message"] = $"Upstream [{Id}] error: {ex.Message}" }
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
                    Console.Error.WriteLine($"[upstream:{Id}] {line}");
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

    public void Dispose()
    {
        _disposed = true;
        State = UpstreamState.Stopped;
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
            _process?.Dispose();
        }
        catch { }
    }
}
