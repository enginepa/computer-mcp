// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

namespace ComputerMcp.Core;

public static class ParameterMatcher
{
    public static string? SuggestDidYouMean(string unknown, IEnumerable<string> candidates)
    {
        if (string.IsNullOrWhiteSpace(unknown)) return null;
        string target = unknown.Trim();
        int maxDist = target.Length <= 4 ? 2 : Math.Max(2, target.Length / 2);

        string? best = null;
        int bestDist = int.MaxValue;

        foreach (string candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            int dist = LevenshteinDistance(target, candidate);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = candidate;
            }
        }

        return best is not null && bestDist <= maxDist ? best : null;
    }

    public static string FormatUnknownParamsMessage(string toolName, IReadOnlyList<string> unknownKeys, IEnumerable<string> allowedKeys)
    {
        var allowedList = allowedKeys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var suggestions = new List<string>();
        foreach (string key in unknownKeys)
        {
            string? sug = SuggestDidYouMean(key, allowedList);
            if (sug is not null)
            {
                suggestions.Add($"{key} -> did you mean '{sug}'?");
            }
        }

        string allowedText = allowedList.Count == 0 ? "无" : string.Join(", ", allowedList);
        string hintText = suggestions.Count > 0 ? $" 建议: {string.Join("; ", suggestions)}" : string.Empty;
        return $"未知参数: {string.Join(", ", unknownKeys)}（工具 {toolName} 允许的参数: {allowedText}）。{hintText}".TrimEnd();
    }

    internal static int LevenshteinDistance(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return 0;
        int n = a.Length;
        int m = b.Length;
        if (n == 0) return m;
        if (m == 0) return n;

        var prev = new int[m + 1];
        var curr = new int[m + 1];
        for (int j = 0; j <= m; j++) prev[j] = j;

        for (int i = 1; i <= n; i++)
        {
            curr[0] = i;
            char ca = char.ToLowerInvariant(a[i - 1]);
            for (int j = 1; j <= m; j++)
            {
                char cb = char.ToLowerInvariant(b[j - 1]);
                int cost = ca == cb ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(curr[j - 1] + 1, prev[j] + 1),
                    prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }

        return prev[m];
    }
}
