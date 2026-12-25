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

    private static readonly HashSet<string> AllowedSshFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "config",
        "known_hosts",
        "known_hosts.old",
        "authorized_keys",
    };

    private static readonly string[] BlockedKeyExtensions = [".pem", ".key", ".p12", ".pfx"];

    private static readonly HashSet<string> BlockedKeyFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "id_rsa",
        "id_ed25519",
        "id_ecdsa",
        "id_dsa",
        "id_ed25519_sk",
        "id_ecdsa_sk",
    };

    private static readonly HashSet<string> AllowedSshKeyFlagCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "ssh",
        "ssh.exe",
        "scp",
        "scp.exe",
        "sftp",
        "sftp.exe",
        "rsync",
        "rsync.exe",
        "git",
        "git.exe",
    };

    private static readonly HashSet<string> AllowedSshKeyDirectCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "ssh-add",
        "ssh-add.exe",
        "ssh-keygen",
        "ssh-keygen.exe",
        "ssh-copy-id",
    };

    private static readonly HashSet<string> CommandWrapperPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "sudo",
        "env",
        "command",
        "nohup",
        "time",
        "timeout",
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
        if (string.IsNullOrWhiteSpace(path))
        {
            return SafetyCheckResult.Deny(SensitiveReadBlockedCode, "读取路径不能为空。", "请提供有效的文件路径。");
        }

        string full;
        try
        {
            full = Path.GetFullPath(ExpandTilde(path));
        }
        catch (Exception ex)
        {
            return SafetyCheckResult.Deny(SensitiveReadBlockedCode, $"无效读取路径: {ex.Message}", "请检查路径格式。");
        }

        string? resolved = SafetyGuard.ResolveRealPath(full);
        string[] candidates = resolved is not null && !string.Equals(resolved, full, StringComparison.OrdinalIgnoreCase)
            ? [full, resolved]
            : [full];

        // Optional per-group read root allowlist (enforced even when EgressDlpEnabled is false)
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
                        string rootFull = Path.GetFullPath(ExpandTilde(rawRoot.Trim()));
                        string? rootResolved = SafetyGuard.ResolveRealPath(rootFull);
                        if (SafetyGuard.IsSameOrSubPath(candidate, rootFull)
                            || (rootResolved is not null && SafetyGuard.IsSameOrSubPath(candidate, rootResolved)))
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

        RuntimeSettings settings = RuntimeSettings.Current;
        if (!settings.EgressDlpEnabled)
        {
            return SafetyCheckResult.Ok();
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

        // ~/.ssh/** or /.ssh/ segment: allow public keys, config, known_hosts, authorized_keys; block dir & private keys
        bool isUserSshDir = userSshDir is not null && SafetyGuard.IsSameOrSubPath(candidate, userSshDir);
        bool isSshSegment = normForward.Contains("/.ssh/", StringComparison.OrdinalIgnoreCase)
            || normForward.EndsWith("/.ssh", StringComparison.OrdinalIgnoreCase);

        if (isUserSshDir || isSshSegment)
        {
            bool isSshRootDir = normForward.EndsWith("/.ssh", StringComparison.OrdinalIgnoreCase)
                || (userSshDir is not null
                    && candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        .Equals(userSshDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase));

            if (!isSshRootDir && IsAllowedSshFile(fileName))
            {
                return null;
            }

            return isSshRootDir ? "SSH 目录" : "SSH 私钥/敏感文件";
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

    private static string ExpandTilde(string rawPath)
    {
        if (string.IsNullOrEmpty(rawPath) || rawPath[0] != '~') return rawPath;
        if (rawPath.Length > 1 && rawPath[1] != '/' && rawPath[1] != '\\') return rawPath;
        try
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(home)) return rawPath;
            return rawPath.Length == 1 ? home : Path.Combine(home, rawPath[2..]);
        }
        catch
        {
            return rawPath;
        }
    }

    private static string TrimTrailingDirSeparators(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.Length == 0) return path[..1]; // "/" or "\"
        if (trimmed.Length == 2 && trimmed[1] == ':') return trimmed + Path.DirectorySeparatorChar; // "C:\"
        return trimmed;
    }

    private static bool TryMatchCustomDenyPath(string candidate, IReadOnlyList<string> denyEntries, out string? matchedRule)
    {
        string cleanCandidate = TrimTrailingDirSeparators(candidate);
        string fileName = Path.GetFileName(cleanCandidate);
        string normCandidate = cleanCandidate.Replace('\\', '/');

        foreach (string raw in denyEntries)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string entry = raw.Trim();
            string expanded = ExpandTilde(entry);

            if (expanded.Contains('*'))
            {
                if (expanded.Contains('/') || expanded.Contains('\\'))
                {
                    string normEntry = TrimTrailingDirSeparators(expanded).Replace('\\', '/');
                    if (WorkerPolicySettings.MatchesWildcard(normCandidate, normEntry))
                    {
                        matchedRule = entry;
                        return true;
                    }
                }
                else if (WorkerPolicySettings.MatchesWildcard(fileName, expanded))
                {
                    matchedRule = entry;
                    return true;
                }
            }
            else
            {
                try
                {
                    string denyFull = Path.GetFullPath(expanded);
                    string? denyResolved = SafetyGuard.ResolveRealPath(denyFull);
                    if (SafetyGuard.IsSameOrSubPath(cleanCandidate, denyFull)
                        || (denyResolved is not null && SafetyGuard.IsSameOrSubPath(cleanCandidate, denyResolved)))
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

    /// <summary>
    /// Checks a shell command for attempts to read/dump private key files, while permitting
    /// ssh/scp/sftp/rsync remote operations that consume a key locally via -i or IdentityFile=.
    /// </summary>
    public static SafetyCheckResult CheckCommand(string command)
    {
        if (!RuntimeSettings.Current.EgressDlpEnabled || string.IsNullOrWhiteSpace(command))
        {
            return SafetyCheckResult.Ok();
        }

        foreach (string segment in SplitShellSegments(command))
        {
            List<string> tokens = TokenizeShellSegment(segment);
            if (tokens.Count == 0) continue;

            string? leadingCommand = FindLeadingCommand(tokens);
            bool allowsKeyViaFlag = leadingCommand is not null && AllowedSshKeyFlagCommands.Contains(leadingCommand);
            bool allowsKeyDirect = leadingCommand is not null && AllowedSshKeyDirectCommands.Contains(leadingCommand);

            for (int i = 0; i < tokens.Count; i++)
            {
                string rawToken = tokens[i];
                if (!TryExtractPrivateKeyReference(rawToken, out string? keyPath, out bool inlineIdentityFlag))
                {
                    continue;
                }

                if (allowsKeyDirect)
                {
                    continue;
                }

                bool precededByIdentityFlag = inlineIdentityFlag
                    || (i > 0 && IsIdentityFlagToken(tokens[i - 1]));

                if (allowsKeyViaFlag && precededByIdentityFlag)
                {
                    continue;
                }

                return SafetyCheckResult.Deny(
                    SensitiveReadBlockedCode,
                    $"禁止通过 Shell 命令读取或暴露私钥文件 ({keyPath})。",
                    "如需远程运维，请使用 ssh / scp / sftp / rsync 的 -i <私钥路径> 或 -o IdentityFile=... 参数；私钥正文不允许进入模型上下文。");
            }
        }

        return SafetyCheckResult.Ok();
    }

    private static bool IsAllowedSshFile(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return false;
        return fileName.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)
            || AllowedSshFileNames.Contains(fileName);
    }

    private static bool IsIdentityFlagToken(string token)
    {
        string trimmed = TrimQuotes(token);
        return trimmed.Equals("-i", StringComparison.Ordinal)
            || trimmed.Equals("-oIdentityFile", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("IdentityFile", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryExtractPrivateKeyReference(string rawToken, out string? keyPath, out bool inlineIdentityFlag, int depth = 0)
    {
        keyPath = null;
        inlineIdentityFlag = false;
        if (depth > 3) return false;

        string token = TrimQuotes(rawToken);
        if (string.IsNullOrEmpty(token)) return false;

        // Handle inline flags like -i~/.ssh/id_ed25519 or -oIdentityFile=~/.ssh/id_ed25519 or IdentityFile=...
        if (token.StartsWith("-i", StringComparison.Ordinal) && token.Length > 2 && !token.StartsWith("--", StringComparison.Ordinal))
        {
            inlineIdentityFlag = true;
            token = TrimQuotes(token[2..]);
        }
        else
        {
            int eqIdx = token.IndexOf("IdentityFile=", StringComparison.OrdinalIgnoreCase);
            if (eqIdx >= 0)
            {
                inlineIdentityFlag = true;
                token = TrimQuotes(token[(eqIdx + "IdentityFile=".Length)..]);
            }
            else if (token.Contains('='))
            {
                // Check RHS of key=value assignments (e.g., if=/home/u/.ssh/id_rsa or GIT_SSH_COMMAND=...)
                int splitIdx = token.IndexOf('=');
                string rhs = TrimQuotes(token[(splitIdx + 1)..]);
                if (rhs.Any(char.IsWhiteSpace))
                {
                    return TryInspectSubCommandToken(rhs, out keyPath, depth + 1);
                }
                token = rhs;
            }
        }

        // Handle quoted sub-command tokens (e.g., rsync -e "ssh -i ~/.ssh/id_ed25519" or bash -c "cat ~/.ssh/id_ed25519")
        if (token.Any(char.IsWhiteSpace))
        {
            return TryInspectSubCommandToken(token, out keyPath, depth + 1);
        }

        // Strip common shell redirection/punctuation prefixes/suffixes (e.g. <~/.ssh/id_rsa, '~/.ssh/id_rsa',)
        token = token.TrimStart('<', '>', '(').TrimEnd(')', ',', ';');
        token = TrimQuotes(token);
        if (string.IsNullOrEmpty(token)) return false;

        string norm = token.Replace('\\', '/');
        int lastSlash = norm.LastIndexOf('/');
        string fileName = lastSlash >= 0 ? norm[(lastSlash + 1)..] : norm;

        // Check .ssh path references
        if (norm.Contains("/.ssh/", StringComparison.OrdinalIgnoreCase)
            || norm.StartsWith(".ssh/", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(fileName) || IsAllowedSshFile(fileName))
            {
                return false;
            }
            keyPath = token;
            return true;
        }

        if (string.IsNullOrEmpty(fileName)) return false;

        if (BlockedKeyFileNames.Contains(fileName))
        {
            keyPath = token;
            return true;
        }

        foreach (string ext in BlockedKeyExtensions)
        {
            if (fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                keyPath = token;
                return true;
            }
        }

        return false;
    }

    private static bool TryInspectSubCommandToken(string subCommand, out string? keyPath, int depth)
    {
        keyPath = null;
        if (depth > 3) return false;

        foreach (string subSeg in SplitShellSegments(subCommand))
        {
            List<string> innerTokens = TokenizeShellSegment(subSeg);
            if (innerTokens.Count == 0) continue;
            if (innerTokens.Count == 1 && string.Equals(TrimQuotes(innerTokens[0]), subCommand, StringComparison.Ordinal))
            {
                continue;
            }

            string? innerCmd = FindLeadingCommand(innerTokens);
            bool innerAllowsFlag = innerCmd is not null && AllowedSshKeyFlagCommands.Contains(innerCmd);
            bool innerAllowsDirect = innerCmd is not null && AllowedSshKeyDirectCommands.Contains(innerCmd);
            for (int j = 0; j < innerTokens.Count; j++)
            {
                if (TryExtractPrivateKeyReference(innerTokens[j], out string? innerKey, out bool innerInline, depth))
                {
                    if (innerAllowsDirect) continue;
                    bool innerPreceded = innerInline || (j > 0 && IsIdentityFlagToken(innerTokens[j - 1]));
                    if (innerAllowsFlag && innerPreceded) continue;
                    keyPath = innerKey;
                    return true;
                }
            }
        }
        return false;
    }

    private static string? FindLeadingCommand(List<string> tokens)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            string t = TrimQuotes(tokens[i]);
            if (string.IsNullOrEmpty(t)) continue;

            // Skip env var assignments like FOO=bar
            if (t.Contains('=') && !t.StartsWith('-')) continue;
            // Skip redirections like < file
            if (t is "<" or ">" or ">>" or "2>" or "2>&1") { i++; continue; }

            string norm = t.Replace('\\', '/');
            int slash = norm.LastIndexOf('/');
            string exe = slash >= 0 ? norm[(slash + 1)..] : norm;

            if (CommandWrapperPrefixes.Contains(exe))
            {
                continue;
            }

            return exe;
        }

        return null;
    }

    private static List<string> SplitShellSegments(string command)
    {
        var segments = new List<string>();
        var current = new System.Text.StringBuilder();
        char quote = '\0';

        for (int i = 0; i < command.Length; i++)
        {
            char c = command[i];
            if (quote != '\0')
            {
                current.Append(c);
                if (c == quote && (i == 0 || command[i - 1] != '\\'))
                {
                    quote = '\0';
                }
                continue;
            }

            if (c is '\'' or '"')
            {
                quote = c;
                current.Append(c);
                continue;
            }

            if (c is ';' or '\n' or '\r' or '|')
            {
                if (current.Length > 0)
                {
                    segments.Add(current.ToString());
                    current.Clear();
                }
                if (c == '|' && i + 1 < command.Length && command[i + 1] == '|') i++;
                continue;
            }

            if (c == '&' && i + 1 < command.Length && command[i + 1] == '&')
            {
                if (current.Length > 0)
                {
                    segments.Add(current.ToString());
                    current.Clear();
                }
                i++;
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            segments.Add(current.ToString());
        }

        return segments;
    }

    private static List<string> TokenizeShellSegment(string segment)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        char quote = '\0';

        for (int i = 0; i < segment.Length; i++)
        {
            char c = segment[i];
            if (quote != '\0')
            {
                current.Append(c);
                if (c == quote && (i == 0 || segment[i - 1] != '\\'))
                {
                    quote = '\0';
                }
                continue;
            }

            if (c is '\'' or '"')
            {
                quote = c;
                current.Append(c);
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    private static string TrimQuotes(string s)
    {
        if (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '\'' && s[^1] == '\'')))
        {
            return s[1..^1];
        }
        return s;
    }
}

