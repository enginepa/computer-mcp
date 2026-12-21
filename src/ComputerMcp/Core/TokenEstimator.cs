// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Text.Json.Nodes;

namespace ComputerMcp.Core;

public sealed record ToolSchemaCost(string Name, int Bytes, int EstimatedTokens);

public sealed record SchemaOverheadReport(
    int ToolCount,
    int TotalBytes,
    int TotalEstimatedTokens,
    double Context200kPercent,
    IReadOnlyList<ToolSchemaCost> TopHeaviest);

/// <summary>
/// Zero-dependency microsecond token estimator for MCP text payloads, JSON schemas, and vision image tiles.
/// </summary>
public static class TokenEstimator
{
    public const int ReferenceContextWindow = 200_000;

    /// <summary>
    /// Estimates token count using empirical o200k/cl100k ratios:
    /// ASCII alphanumerics (~4 chars/token), JSON/code punctuation (~2.5 chars/token), CJK/non-ASCII (~1.5 chars/token).
    /// </summary>
    public static int EstimateTextTokens(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        double tokens = 0;
        int asciiWordRun = 0;
        int punctRun = 0;

        foreach (char ch in text)
        {
            if (ch <= 0x7F)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    if (punctRun > 0)
                    {
                        tokens += Math.Ceiling(punctRun / 2.5);
                        punctRun = 0;
                    }
                    asciiWordRun++;
                }
                else if (char.IsWhiteSpace(ch))
                {
                    if (asciiWordRun > 0)
                    {
                        tokens += Math.Max(1.0, asciiWordRun / 4.0);
                        asciiWordRun = 0;
                    }
                    if (punctRun > 0)
                    {
                        tokens += Math.Ceiling(punctRun / 2.5);
                        punctRun = 0;
                    }
                }
                else
                {
                    if (asciiWordRun > 0)
                    {
                        tokens += Math.Max(1.0, asciiWordRun / 4.0);
                        asciiWordRun = 0;
                    }
                    punctRun++;
                }
            }
            else
            {
                if (asciiWordRun > 0)
                {
                    tokens += Math.Max(1.0, asciiWordRun / 4.0);
                    asciiWordRun = 0;
                }
                if (punctRun > 0)
                {
                    tokens += Math.Ceiling(punctRun / 2.5);
                    punctRun = 0;
                }
                // CJK / full-width characters average ~0.67 tokens per character (~1.5 chars/token)
                tokens += IsCjkOrFullWidth(ch) ? 0.67 : 0.5;
            }
        }

        if (asciiWordRun > 0) tokens += Math.Max(1.0, asciiWordRun / 4.0);
        if (punctRun > 0) tokens += Math.Ceiling(punctRun / 2.5);

        return Math.Max(1, (int)Math.Ceiling(tokens));
    }

    public static int EstimateJsonTokens(JsonNode? node)
    {
        if (node is null) return 0;
        return EstimateTextTokens(node.ToJsonString());
    }

    /// <summary>
    /// Standard high-detail vision tile formula: fit into 2048x2048, scale shortest side to 768,
    /// then count 512x512 tiles * 170 + 85 base tokens.
    /// </summary>
    public static int EstimateImageTokens(int width, int height)
    {
        if (width <= 0 || height <= 0) return 0;

        double w = width;
        double h = height;

        if (w > 2048 || h > 2048)
        {
            double scale = 2048.0 / Math.Max(w, h);
            w *= scale;
            h *= scale;
        }

        double minSide = Math.Min(w, h);
        if (minSide > 768)
        {
            double scale = 768.0 / minSide;
            w *= scale;
            h *= scale;
        }

        int tilesX = Math.Max(1, (int)Math.Ceiling(w / 512.0));
        int tilesY = Math.Max(1, (int)Math.Ceiling(h / 512.0));
        return tilesX * tilesY * 170 + 85;
    }

    /// <summary>
    /// Estimates image tokens saved by returning a pure-text snapshot instead of a screenshot.
    /// Defaults to a standard 1280x720 screenshot (765 tokens) when dimensions are unavailable.
    /// </summary>
    public static int EstimateSavedImageTokens(int windowWidth = 1280, int windowHeight = 720)
    {
        int w = windowWidth > 0 ? Math.Min(windowWidth, 1280) : 1280;
        int h = windowHeight > 0 ? Math.Min(windowHeight, 720) : 720;
        return EstimateImageTokens(w, h);
    }

    public static SchemaOverheadReport AnalyzeToolSchemas(JsonArray? tools, int topN = 8)
    {
        if (tools is null || tools.Count == 0)
        {
            return new SchemaOverheadReport(0, 0, 0, 0.0, Array.Empty<ToolSchemaCost>());
        }

        var costs = new List<ToolSchemaCost>(tools.Count);
        int totalBytes = 0;
        int totalTokens = 0;

        foreach (JsonNode? item in tools)
        {
            if (item is not JsonObject obj) continue;
            string name = obj["name"]?.GetValue<string>() ?? "unknown";
            string raw = obj.ToJsonString();
            int bytes = System.Text.Encoding.UTF8.GetByteCount(raw);
            int est = EstimateTextTokens(raw);
            totalBytes += bytes;
            totalTokens += est;
            costs.Add(new ToolSchemaCost(name, bytes, est));
        }

        var heaviest = costs
            .OrderByDescending(c => c.EstimatedTokens)
            .Take(Math.Clamp(topN, 1, 50))
            .ToArray();

        double pct = Math.Round((totalTokens * 100.0) / ReferenceContextWindow, 2);
        return new SchemaOverheadReport(costs.Count, totalBytes, totalTokens, pct, heaviest);
    }

    /// <summary>
    /// Extracts estimated text and image tokens from an MCP JSON-RPC response payload.
    /// </summary>
    public static (int TextTokens, int ImageTokens) EstimateMcpResponseTokens(JsonObject? response)
    {
        if (response is null) return (0, 0);

        if (response["result"]?["content"] is JsonArray contentArr)
        {
            int textTokens = 0;
            int imageTokens = 0;

            foreach (JsonNode? item in contentArr)
            {
                if (item is not JsonObject block) continue;
                string type = block["type"]?.GetValue<string>() ?? string.Empty;
                if (string.Equals(type, "text", StringComparison.OrdinalIgnoreCase))
                {
                    textTokens += EstimateTextTokens(block["text"]?.GetValue<string>());
                }
                else if (string.Equals(type, "image", StringComparison.OrdinalIgnoreCase))
                {
                    string b64 = block["data"]?.GetValue<string>() ?? string.Empty;
                    int approxBytes = (b64.Length * 3) / 4;
                    // Fallback estimate when dimensions are not explicitly passed: ~960x540 -> 765 tokens
                    imageTokens += approxBytes > 120_000 ? EstimateImageTokens(1280, 720) : EstimateImageTokens(960, 540);
                }
            }

            return (textTokens, imageTokens);
        }

        return (EstimateJsonTokens(response), 0);
    }

    private static bool IsCjkOrFullWidth(char ch) =>
        (ch >= 0x4E00 && ch <= 0x9FFF) ||
        (ch >= 0x3400 && ch <= 0x4DBF) ||
        (ch >= 0x3000 && ch <= 0x303F) ||
        (ch >= 0xFF00 && ch <= 0xFFEF);
}
