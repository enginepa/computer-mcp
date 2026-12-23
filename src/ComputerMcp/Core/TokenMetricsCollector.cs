// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ComputerMcp.Core;

public sealed class TokenBucket
{
    public long Calls;
    public long Errors;
    public long TotalElapsedMs;
    public long InputTokens;
    public long OutputTextTokens;
    public long OutputImageTokens;
    public long SavedImageTokens;

    public void Add(long elapsedMs, bool ok, int inputTokens, int outputTextTokens, int outputImageTokens, int savedImageTokens)
    {
        Interlocked.Increment(ref Calls);
        if (!ok) Interlocked.Increment(ref Errors);
        Interlocked.Add(ref TotalElapsedMs, Math.Max(0, elapsedMs));
        Interlocked.Add(ref InputTokens, Math.Max(0, inputTokens));
        Interlocked.Add(ref OutputTextTokens, Math.Max(0, outputTextTokens));
        Interlocked.Add(ref OutputImageTokens, Math.Max(0, outputImageTokens));
        Interlocked.Add(ref SavedImageTokens, Math.Max(0, savedImageTokens));
    }

    public object ToDto()
    {
        long calls = Interlocked.Read(ref Calls);
        long inTok = Interlocked.Read(ref InputTokens);
        long outText = Interlocked.Read(ref OutputTextTokens);
        long outImg = Interlocked.Read(ref OutputImageTokens);
        long saved = Interlocked.Read(ref SavedImageTokens);
        long elapsed = Interlocked.Read(ref TotalElapsedMs);
        return new
        {
            calls,
            errors = Interlocked.Read(ref Errors),
            totalElapsedMs = elapsed,
            avgElapsedMs = calls > 0 ? Math.Round(elapsed / (double)calls, 1) : 0.0,
            inputTokens = inTok,
            outputTextTokens = outText,
            outputImageTokens = outImg,
            totalTokens = inTok + outText + outImg,
            savedImageTokens = saved,
        };
    }
}

/// <summary>
/// Lock-free runtime MCP token telemetry collector with local JSONL ledger persistence.
/// </summary>
public sealed class TokenMetricsCollector
{
    private const long MaxLedgerBytes = 10 * 1024 * 1024;
    private const int MaxLedgerBackups = 5;

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string? _ledgerPath;
    private readonly StateStore? _stateStore;
    private readonly object _ledgerGate = new();
    private readonly DateTimeOffset _startedAtUtc = DateTimeOffset.UtcNow;

    private readonly TokenBucket _totals = new();
    private readonly ConcurrentDictionary<string, TokenBucket> _byRoute = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TokenBucket> _byTool = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TokenBucket> _bySession = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SchemaOverheadReport> _schemas = new(StringComparer.OrdinalIgnoreCase);

    public TokenMetricsCollector(string? ledgerPath = null, StateStore? stateStore = null)
    {
        _stateStore = stateStore;
        _ledgerPath = stateStore is not null
            ? null
            : (string.IsNullOrWhiteSpace(ledgerPath)
                ? Environment.GetEnvironmentVariable("COMPUTER_MCP_TOKEN_LEDGER")
                : ledgerPath);

        if (_stateStore is not null)
        {
            HydrateFromStateStore();
        }
    }

    public string? LedgerPath => _stateStore?.DbPath ?? _ledgerPath;

    private void HydrateFromStateStore()
    {
        try
        {
            foreach (var row in _stateStore!.LoadTokenUsageRows())
            {
                string safeRoute = string.IsNullOrWhiteSpace(row.Route) ? "/computer" : row.Route;
                string safeTool = string.IsNullOrWhiteSpace(row.ToolName) ? "unknown" : row.ToolName;
                string safeSession = string.IsNullOrWhiteSpace(row.SessionId) ? "default" : row.SessionId;
                string qualifiedTool = $"{safeRoute}:{safeTool}";

                _totals.Add(row.ElapsedMs, row.Ok, row.InputTokens, row.OutputTextTokens, row.OutputImageTokens, row.SavedImageTokens);
                _byRoute.GetOrAdd(safeRoute, _ => new TokenBucket()).Add(row.ElapsedMs, row.Ok, row.InputTokens, row.OutputTextTokens, row.OutputImageTokens, row.SavedImageTokens);
                _byTool.GetOrAdd(qualifiedTool, _ => new TokenBucket()).Add(row.ElapsedMs, row.Ok, row.InputTokens, row.OutputTextTokens, row.OutputImageTokens, row.SavedImageTokens);
                _bySession.GetOrAdd(safeSession, _ => new TokenBucket()).Add(row.ElapsedMs, row.Ok, row.InputTokens, row.OutputTextTokens, row.OutputImageTokens, row.SavedImageTokens);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[TokenMetricsCollector] Failed to hydrate from SQLite: {ex.Message}");
        }
    }

    public (long Calls, long SavedImageTokens) GetQuickSummary() =>
        (Interlocked.Read(ref _totals.Calls), Interlocked.Read(ref _totals.SavedImageTokens));

    public void RecordRouteSchema(string route, JsonArray? tools)
    {
        if (string.IsNullOrWhiteSpace(route)) return;
        _schemas[route] = TokenEstimator.AnalyzeToolSchemas(tools);
    }

    public void RecordToolCall(
        string route,
        string toolName,
        string sessionId,
        string origin,
        long elapsedMs,
        bool ok,
        int inputTokens,
        int outputTextTokens,
        int outputImageTokens,
        int savedImageTokens = 0)
    {
        string safeRoute = string.IsNullOrWhiteSpace(route) ? "/computer" : route;
        string safeTool = string.IsNullOrWhiteSpace(toolName) ? "unknown" : toolName;
        string safeSession = string.IsNullOrWhiteSpace(sessionId) ? "default" : sessionId;
        string qualifiedTool = $"{safeRoute}:{safeTool}";

        _totals.Add(elapsedMs, ok, inputTokens, outputTextTokens, outputImageTokens, savedImageTokens);
        _byRoute.GetOrAdd(safeRoute, _ => new TokenBucket()).Add(elapsedMs, ok, inputTokens, outputTextTokens, outputImageTokens, savedImageTokens);
        _byTool.GetOrAdd(qualifiedTool, _ => new TokenBucket()).Add(elapsedMs, ok, inputTokens, outputTextTokens, outputImageTokens, savedImageTokens);
        _bySession.GetOrAdd(safeSession, _ => new TokenBucket()).Add(elapsedMs, ok, inputTokens, outputTextTokens, outputImageTokens, savedImageTokens);

        string safeOrigin = string.IsNullOrWhiteSpace(origin) ? "local" : origin;
        string ts = DateTimeOffset.UtcNow.ToString("O");

        if (_stateStore is not null)
        {
            try
            {
                _stateStore.InsertTokenUsage(new TokenUsageRow(
                    ts,
                    "computer_mcp",
                    "mcp",
                    safeSession,
                    safeOrigin,
                    safeRoute,
                    safeTool,
                    ok,
                    Math.Max(0, elapsedMs),
                    Math.Max(0, inputTokens),
                    Math.Max(0, outputTextTokens),
                    Math.Max(0, outputImageTokens),
                    Math.Max(0, savedImageTokens)));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[TokenMetricsCollector] Failed to write SQLite token usage: {ex.Message}");
            }
            return;
        }

        AppendLedgerRecord(new
        {
            timestamp = ts,
            data_source = "computer_mcp",
            app_type = "mcp",
            session_id = safeSession,
            origin = safeOrigin,
            route = safeRoute,
            tool_name = safeTool,
            ok,
            elapsed_ms = Math.Max(0, elapsedMs),
            input_tokens = Math.Max(0, inputTokens),
            output_text_tokens = Math.Max(0, outputTextTokens),
            output_image_tokens = Math.Max(0, outputImageTokens),
            saved_image_tokens = Math.Max(0, savedImageTokens),
        });
    }

    public object GetSnapshot()
    {
        int totalSchemaTokens = _schemas.Values.Sum(s => s.TotalEstimatedTokens);
        int totalSchemaBytes = _schemas.Values.Sum(s => s.TotalBytes);

        return new
        {
            startedAtUtc = _startedAtUtc.ToString("O"),
            uptimeSec = (long)(DateTimeOffset.UtcNow - _startedAtUtc).TotalSeconds,
            ledgerPath = _ledgerPath,
            totals = _totals.ToDto(),
            schemaOverhead = new
            {
                totalBytes = totalSchemaBytes,
                totalEstimatedTokens = totalSchemaTokens,
                context200kPercent = Math.Round((totalSchemaTokens * 100.0) / TokenEstimator.ReferenceContextWindow, 2),
                byRoute = _schemas.ToDictionary(kv => kv.Key, kv => (object)kv.Value, StringComparer.OrdinalIgnoreCase),
            },
            byRoute = _byRoute.ToDictionary(kv => kv.Key, kv => kv.Value.ToDto(), StringComparer.OrdinalIgnoreCase),
            byTool = _byTool
                .OrderByDescending(kv => Interlocked.Read(ref kv.Value.InputTokens) + Interlocked.Read(ref kv.Value.OutputTextTokens) + Interlocked.Read(ref kv.Value.OutputImageTokens))
                .ToDictionary(kv => kv.Key, kv => kv.Value.ToDto(), StringComparer.OrdinalIgnoreCase),
            bySession = _bySession.ToDictionary(kv => kv.Key, kv => kv.Value.ToDto(), StringComparer.Ordinal),
        };
    }

    private void AppendLedgerRecord(object record)
    {
        if (string.IsNullOrWhiteSpace(_ledgerPath)) return;

        try
        {
            string line = JsonSerializer.Serialize(record, JsonOpts) + "\n";
            lock (_ledgerGate)
            {
                string? dir = Path.GetDirectoryName(_ledgerPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                RotateIfNeeded(_ledgerPath);
                File.AppendAllText(_ledgerPath, line, Utf8NoBom);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[TokenMetricsCollector] Failed to write ledger: {ex.Message}");
        }
    }

    private static void RotateIfNeeded(string path)
    {
        if (!File.Exists(path)) return;
        var info = new FileInfo(path);
        if (info.Length < MaxLedgerBytes) return;

        for (int i = MaxLedgerBackups; i >= 1; i--)
        {
            string src = i == 1 ? path : $"{path}.{i - 1}";
            string dst = $"{path}.{i}";
            if (File.Exists(src))
            {
                File.Move(src, dst, overwrite: true);
            }
        }
    }
}
