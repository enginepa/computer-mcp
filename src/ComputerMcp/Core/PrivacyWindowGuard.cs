// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

namespace ComputerMcp.Core;

/// <summary>
/// Cross-platform window privacy blocklist matcher supporting case-insensitive substrings and '*' wildcards.
/// </summary>
public static class PrivacyWindowGuard
{
    public static bool Matches(
        string? windowTitle,
        string? processName,
        IReadOnlyList<string>? blocklist,
        out string? matchedRule)
    {
        matchedRule = null;
        if (blocklist is null || blocklist.Count == 0)
            return false;

        string title = windowTitle ?? string.Empty;
        string proc = processName ?? string.Empty;
        if (title.Length == 0 && proc.Length == 0)
            return false;

        foreach (string rawRule in blocklist)
        {
            string rule = rawRule?.Trim() ?? string.Empty;
            if (rule.Length == 0)
                continue;

            bool matched;
            if (rule.Contains('*'))
            {
                matched = (title.Length > 0 && WorkerPolicySettings.MatchesWildcard(title, rule))
                          || (proc.Length > 0 && WorkerPolicySettings.MatchesWildcard(proc, rule));
            }
            else
            {
                matched = (title.Length > 0 && title.Contains(rule, StringComparison.OrdinalIgnoreCase))
                          || (proc.Length > 0 && proc.Contains(rule, StringComparison.OrdinalIgnoreCase));
            }

            if (matched)
            {
                matchedRule = rule;
                return true;
            }
        }

        return false;
    }
}
