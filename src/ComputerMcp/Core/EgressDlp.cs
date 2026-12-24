// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Text.RegularExpressions;

namespace ComputerMcp.Core;

/// <summary>
/// Egress Data Loss Prevention (DLP) guardrails:
/// sensitive read-path blocking, output secret redaction, and child process env var stripping.
/// </summary>
public static class EgressDlp
{
    public const string SensitiveReadBlockedCode = "SENSITIVE_READ_BLOCKED";

    private static readonly HashSet<string> AllowedEnvTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        ".env.example",
        ".env.sample",
        ".env.template",
    };

    private static readonly string[] BlockedKeyExtensions = [".pem", ".key", ".p12", ".pfx"];

    private static readonly HashSet<string> BlockedKeyFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "id_rsa",
        "id_ed25519",
        "id_ecdsa",
        "id_dsa",
    };

    private static readonly HashSet<string> FirefoxSecretFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "key4.db",
        "logins.json",
    };

    private static readonly HashSet<string> ChromiumSecretFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Login Data",
        "Cookies",
        "Local State",
    };

    private static readonly Regex BrowserProfileDirRegex = new(
        @"/(?:google/chrome|chrome|chromium|microsoft/edge|edge|bravesoftware|brave|mozilla/firefox|firefox|vivaldi|opera)(?:[^/]*)/",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PemPrivateKeyRegex = new(
        @"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----",
        RegexOptions.Compiled);

    private static readonly Regex AwsAccessKeyRegex = new(
        @"\bAKIA[0-9A-Z]{16}\b",
        RegexOptions.Compiled);

    private static readonly HashSet<string> SensitiveEnvExactNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "MCP_PROXY_PASSWORD",
        "COMPUTER_MCP_ADMIN_PASSWORD",
        "COMPUTER_MCP_TOKEN",
        "COMPUTER_MCP_BEARER_TOKEN",
    };

    private static readonly string[] SensitiveEnvSuffixes =
    [
        "_API_KEY",
        "_SECRET",
        "_TOKEN",
        "_PASSWORD",
        "_PRIVATE_KEY",
    ];

    private static readonly HashSet<string> BenignEnvNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATHEXT",
        "COMSPEC",
        "SESSIONNAME",
        "PATH",
        "SYSTEMROOT",
        "WINDIR",
        "USERPROFILE",
        "HOME",
        "TEMP",
        "TMP",
        "COMPUTERNAME",
        "USERNAME",
        "OS",
        "PROCESSOR_ARCHITECTURE",
        "LANG",
        "PYTHONUTF8",
        "PYTHONIOENCODING",
        "NO_COLOR",
    };

    public static SafetyCheckResult CheckReadPath(string path, EndpointGroupConfig? group = null)
    {
        RuntimeSettings settings = RuntimeSettings.Current;
        if (!settings.EgressDlpEnabled)
        {
            return SafetyCheckResult.Ok();
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return SafetyCheckResult.Deny(SensitiveReadBlockedCode, "读取路径不能为空。", "请提供有效的文件路径。");
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            return SafetyCheckResult.Deny(SensitiveReadBlockedCode, $"无效读取路径: {ex.Message}", "请检查路径格式。");
        }

        string? resolved = SafetyGuard.ResolveRealPath(full);
        string[] candidates = resolved is not null && !string.Equals(resolved, full, StringComparison.OrdinalIgnoreCase)
            ? [full, resolved]
            : [full];

        // Optional per-group read root allowlist
        if (group?.AllowedReadRoots is { Count: > 0 })
        {
            foreach (string candidate in candidates)
            {
                bool underAllowedRoot = false;
                foreach (string rawRoot in group.AllowedReadRoots)
                {
                    if (string.IsNullOrWhiteSpace(rawRoot)) continue;
                    try
                    {
                        string rootFull = Path.GetFullPath(rawRoot);
                        if (SafetyGuard.IsSameOrSubPath(candidate, rootFull))
                        {
                            underAllowedRoot = true;
                            break;
                        }
                    }
                    catch
                    {
                        // Ignore malformed root entry
                    }
                }

                if (!underAllowedRoot)
                {
                    return SafetyCheckResult.Deny(
                        SensitiveReadBlockedCode,
                        $"路径不在分组 '{group.Path}' 允许的读取根目录内: {candidate}",
                        "请仅读取当前端点分组 AllowedReadRoots 允许目录下的文件。");
                }
            }
        }

        string? userSshDir = null;
        try
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                userSshDir = Path.Combine(userProfile, ".ssh");
            }
        }
        catch
        {
            // Ignore environment lookup failure
        }

        IReadOnlyList<string> customDenies = settings.SensitiveReadDenyPaths;

        foreach (string candidate in candidates)
        {
            string? reason = MatchDefaultSensitiveReadReason(candidate, userSshDir);
            if (reason is not null)
            {
                return SafetyCheckResult.Deny(
                    SensitiveReadBlockedCode,
                    $"Egress DLP 已阻止读取敏感文件（{reason}）: {candidate}",
                    "如需操作凭据/密钥/浏览器数据，请由用户在本机安全环境中直接处理，或在配置中显式关闭 EgressDlpEnabled。");
            }

            if (customDenies.Count > 0 && TryMatchCustomDenyPath(candidate, customDenies, out string? matchedRule))
            {
                return SafetyCheckResult.Deny(
                    SensitiveReadBlockedCode,
                    $"Egress DLP 命中自定义敏感路径黑名单 ({matchedRule}): {candidate}",
                    "请移除或调整 sensitiveReadDenyPaths 配置后再重试。");
            }
        }

        return SafetyCheckResult.Ok();
    }

    public static string RedactOutput(string text, RuntimeSettings? settings = null)
    {
        if (string.IsNullOrEmpty(text)) return text;

        RuntimeSettings effective = settings ?? RuntimeSettings.Current;
        if (!effective.EgressDlpEnabled) return text;

        string redacted = PemPrivateKeyRegex.Replace(text, "[REDACTED_PRIVATE_KEY]");
        redacted = AuditLogger.RedactSensitiveText(redacted);
        redacted = AwsAccessKeyRegex.Replace(redacted, "[REDACTED_KEY]");

        IReadOnlyList<string> keywords = effective.CustomRedactionKeywords;
        if (keywords.Count > 0)
        {
            foreach (string rawKeyword in keywords)
            {
                if (string.IsNullOrWhiteSpace(rawKeyword)) continue;
                string keyword = rawKeyword.Trim();
                if (keyword.Length > 0)
                {
                    redacted = redacted.Replace(keyword, "[REDACTED]", StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        return redacted;
    }

    public static void StripSensitiveEnvVars(
        IDictionary<string, string?> env,
        IReadOnlyDictionary<string, string?>? explicitOverrides = null)
        => StripSensitiveEnvVars(env, (IEnumerable<string>?)explicitOverrides?.Keys);

    public static void StripSensitiveEnvVars(
        IDictionary<string, string?> env,
        IEnumerable<string>? explicitOverrideKeys)
    {
        if (env is null || !RuntimeSettings.Current.StripSensitiveChildEnvVars)
        {
            return;
        }

        HashSet<string>? overrideKeys = null;
        if (explicitOverrideKeys is not null)
        {
            overrideKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string k in explicitOverrideKeys)
            {
                if (!string.IsNullOrWhiteSpace(k)) overrideKeys.Add(k);
            }
        }

        var keysToRemove = new List<string>();
        foreach (string key in env.Keys)
        {
            if (string.IsNullOrEmpty(key)) continue;
            if (overrideKeys is not null && overrideKeys.Contains(key)) continue;
            if (IsSensitiveEnvVarName(key))
            {
                keysToRemove.Add(key);
            }
        }

        foreach (string key in keysToRemove)
        {
            env.Remove(key);
        }
    }

    private static bool IsSensitiveEnvVarName(string name)
    {
        if (BenignEnvNames.Contains(name)) return false;
        if (name.StartsWith("TOKENIZER", StringComparison.OrdinalIgnoreCase)) return false;

        if (SensitiveEnvExactNames.Contains(name)) return true;

        foreach (string suffix in SensitiveEnvSuffixes)
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? MatchDefaultSensitiveReadReason(string candidate, string? userSshDir)
    {
        string fileName = Path.GetFileName(candidate);
        string normForward = candidate.Replace('\\', '/');

        // ~/.ssh/** or /.ssh/ segment
        if (userSshDir is not null && SafetyGuard.IsSameOrSubPath(candidate, userSshDir))
        {
            return "SSH 目录";
        }
        if (normForward.Contains("/.ssh/", StringComparison.OrdinalIgnoreCase)
            || normForward.EndsWith("/.ssh", StringComparison.OrdinalIgnoreCase))
        {
            return "SSH 目录";
        }

        if (string.IsNullOrEmpty(fileName)) return null;

        // .env and .env.* (except example/sample/template)
        if (fileName.Equals(".env", StringComparison.OrdinalIgnoreCase)
            || (fileName.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)
                && !AllowedEnvTemplates.Contains(fileName)))
        {
            return ".env 环境配置";
        }

        // Private keys & certificates
        if (BlockedKeyFileNames.Contains(fileName))
        {
            return "SSH 私钥文件";
        }
        foreach (string ext in BlockedKeyExtensions)
        {
            if (fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                return $"密钥/证书文件 ({ext})";
            }
        }

        // Browser credential stores
        if (FirefoxSecretFileNames.Contains(fileName))
        {
            return "浏览器凭据存储";
        }
        if (ChromiumSecretFileNames.Contains(fileName) && BrowserProfileDirRegex.IsMatch(normForward))
        {
            return "浏览器凭据存储";
        }

        return null;
    }

    private static bool TryMatchCustomDenyPath(string candidate, IReadOnlyList<string> denyEntries, out string? matchedRule)
    {
        string fileName = Path.GetFileName(candidate);
        string normCandidate = candidate.Replace('\\', '/');

        foreach (string raw in denyEntries)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string entry = raw.Trim();

            if (entry.Contains('*'))
            {
                if (entry.Contains('/') || entry.Contains('\\'))
                {
                    string normEntry = entry.Replace('\\', '/');
                    if (WorkerPolicySettings.MatchesWildcard(normCandidate, normEntry))
                    {
                        matchedRule = entry;
                        return true;
                    }
                }
                else if (WorkerPolicySettings.MatchesWildcard(fileName, entry))
                {
                    matchedRule = entry;
                    return true;
                }
            }
            else
            {
                try
                {
                    string denyFull = Path.GetFullPath(entry);
                    if (SafetyGuard.IsSameOrSubPath(candidate, denyFull))
                    {
                        matchedRule = entry;
                        return true;
                    }
                }
                catch
                {
                    // Ignore malformed path entry
                }
            }
        }

        matchedRule = null;
        return false;
    }
}
