using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ComputerMcp.Core;

public sealed class WorkspaceRulesInjector
{
    private const int DefaultMaxBytes = 32 * 1024;
    private const int DefaultSkillsReserveBytes = 8 * 1024;
    private const int DefaultGlobalSkillsMinReserveBytes = 3584;
    private const int DefaultSkillDescMaxChars = 110;
    public const int DefaultReminderEveryCalls = 20;
    public static readonly TimeSpan DefaultReminderIdleInterval = TimeSpan.FromMinutes(15);

    private sealed record CachedRuleSnapshot(long MtimeTicks, long FileLength, string ShortHash, string HeadContent);
    private sealed class SessionKeepaliveState
    {
        public int CallsSinceLastEmit;
        public DateTimeOffset LastEmitUtc = DateTimeOffset.MinValue;
    }

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _sessionInjected = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SessionKeepaliveState> _sessionKeepalive = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _sessionLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CachedRuleSnapshot> _ruleFileCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxBytes;
    private readonly int _reminderEveryCalls;
    private readonly TimeSpan _reminderIdleInterval;
    private readonly Func<DateTimeOffset> _utcNowProvider;

    public WorkspaceRulesInjector(
        int maxBytes = DefaultMaxBytes,
        int reminderEveryCalls = DefaultReminderEveryCalls,
        TimeSpan? reminderIdleInterval = null,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        _maxBytes = Math.Max(2048, maxBytes);
        _reminderEveryCalls = Math.Max(0, reminderEveryCalls);
        _reminderIdleInterval = reminderIdleInterval ?? DefaultReminderIdleInterval;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
    }

    public static bool IsWorkspaceTrusted(string? targetPath, IEnumerable<string>? trustedWorkspaceRoots)
    {
        if (trustedWorkspaceRoots is null) return true;
        List<string> roots = trustedWorkspaceRoots
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .ToList();
        if (roots.Count == 0) return true;
        if (string.IsNullOrWhiteSpace(targetPath)) return false;

        foreach (string root in roots)
        {
            if (SafetyGuard.IsSameOrSubPath(targetPath, root))
            {
                return true;
            }
        }
        return false;
    }

    public string? CollectNewRulesForPath(
        string sessionId,
        string? targetPath,
        IEnumerable<string>? excludeRulePaths = null,
        IEnumerable<string>? globalRuleFilenames = null,
        IEnumerable<string>? trustedWorkspaceRoots = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return null;

        string? startDir = ResolveDirectory(targetPath);
        if (string.IsNullOrEmpty(startDir)) return null;

        bool isTrusted = IsWorkspaceTrusted(startDir, trustedWorkspaceRoots);

        HashSet<string>? excluded = null;
        if (excludeRulePaths is not null)
        {
            foreach (string raw in excludeRulePaths)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                try
                {
                    excluded ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    excluded.Add(Path.GetFullPath(raw));
                }
                catch { }
            }
        }

        var seen = _sessionInjected.GetOrAdd(sessionId, _ => new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var keepalive = _sessionKeepalive.GetOrAdd(sessionId, _ => new SessionKeepaliveState());
        object sessionLock = _sessionLocks.GetOrAdd(sessionId, _ => new object());
        lock (sessionLock)
        {
            return CollectNewRulesLocked(startDir, seen, keepalive, excluded, globalRuleFilenames, isTrusted);
        }
    }

    private string? CollectNewRulesLocked(
        string startDir,
        ConcurrentDictionary<string, string> seen,
        SessionKeepaliveState keepalive,
        HashSet<string>? excluded,
        IEnumerable<string>? globalRuleFilenames,
        bool isWorkspaceTrusted)
    {
        var sb = new StringBuilder();
        // Reserve dedicated budget slices for global rules and on-demand indexes so oversized workspace
        // rules or local skills can never starve high-trust global GEMINI.md or global skills-index.
        int skillsReserve = _maxBytes >= 8192 ? Math.Min(DefaultSkillsReserveBytes, _maxBytes / 4) : 0;
        int globalReserve = Math.Min(8192, (_maxBytes - skillsReserve) / 3);
        int projectRemaining = Math.Max(1024, _maxBytes - globalReserve - skillsReserve);

        // Priority order (nearest to farthest) so project-level rules are never truncated by global rules:
        // 1. Current project & ancestor AGENTS.md / GEMINI.md bodies (closest directory first).
        //    Conditional rules (.agents/rules/*.md) are indexed on-demand in step 3 to preserve body budget.
        //    Skipped completely when TrustedWorkspaceRoots is configured and this directory is untrusted.
        var chainNearestFirst = isWorkspaceTrusted ? BuildDirectoryChainNearestFirst(startDir) : [];
        var activeRuleFiles = new List<string>();
        var activeConditionalRuleDirs = new List<string>();
        if (isWorkspaceTrusted)
        {
            foreach (string dir in chainNearestFirst)
            {
                string agentsFile = Path.Combine(dir, "AGENTS.md");
                if (File.Exists(agentsFile)) activeRuleFiles.Add(agentsFile);
                TryAppendRuleFile(sb, seen, agentsFile, "project-agents", ref projectRemaining, excluded);

                string geminiFile = Path.Combine(dir, "GEMINI.md");
                if (File.Exists(geminiFile)) activeRuleFiles.Add(geminiFile);
                TryAppendRuleFile(sb, seen, geminiFile, "project-gemini", ref projectRemaining, excluded);

                string rulesDir = Path.Combine(dir, ".agents", "rules");
                if (Directory.Exists(rulesDir))
                {
                    activeConditionalRuleDirs.Add(rulesDir);
                }
            }
        }

        // 2. Global rule files (guaranteed at least globalReserve bytes + any unused project budget)
        int globalRemaining = globalReserve + Math.Max(0, projectRemaining);
        string? globalRulesPath = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        if (!string.IsNullOrWhiteSpace(globalRulesPath))
        {
            if (File.Exists(globalRulesPath))
            {
                activeRuleFiles.Add(globalRulesPath);
                TryAppendRuleFile(sb, seen, globalRulesPath, "global-rules", ref globalRemaining, excluded);
            }
        }
        else
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                string geminiDir = Path.Combine(home, ".gemini");
                IEnumerable<string> filenames = globalRuleFilenames is not null
                    ? globalRuleFilenames
                    : ["GEMINI.md"];
                foreach (string rawName in filenames)
                {
                    string fileName = Path.GetFileName((rawName ?? string.Empty).Trim());
                    if (string.IsNullOrWhiteSpace(fileName)) continue;
                    string candidate = Path.Combine(geminiDir, fileName);
                    if (File.Exists(candidate))
                    {
                        activeRuleFiles.Add(candidate);
                        TryAppendRuleFile(sb, seen, candidate, "global-rules", ref globalRemaining, excluded);
                    }
                }
            }
        }

        // 3. On-demand indexes (conditional rules + isolated local/global skills budgets so local skills
        //    can never starve high-trust global skills such as worker-dispatch or git-delivery-workflow).
        int totalIndexRemaining = skillsReserve + Math.Max(0, globalRemaining);
        int globalSkillsReserve = totalIndexRemaining >= 2048
            ? Math.Min(DefaultGlobalSkillsMinReserveBytes, totalIndexRemaining / 2)
            : 0;
        int localIndexRemaining = Math.Max(0, totalIndexRemaining - globalSkillsReserve);

        foreach (string rulesDir in activeConditionalRuleDirs)
        {
            string canonicalRulesDir = CanonicalizeDirectoryPath(rulesDir);
            TryAppendConditionalRulesIndex(sb, seen, rulesDir, canonicalRulesDir, ref localIndexRemaining);
        }

        string? globalSkillsRoot = null;
        string? canonicalGlobalSkillsRoot = null;
        string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userHome))
        {
            string globalSkills = Path.Combine(userHome, ".gemini", "config", "skills");
            if (Directory.Exists(globalSkills))
            {
                globalSkillsRoot = globalSkills;
                canonicalGlobalSkillsRoot = CanonicalizeDirectoryPath(globalSkills);
            }
        }

        var localSkillRoots = new List<string>();
        foreach (string dir in chainNearestFirst)
        {
            string localSkills = Path.Combine(dir, ".agents", "skills");
            if (!Directory.Exists(localSkills)) continue;
            string canonicalLocal = CanonicalizeDirectoryPath(localSkills);
            // Never let a user-home junction (e.g. ~/.agents/skills -> ~/.gemini/config/skills)
            // be misclassified as a local project skill root and starved by local skill budgets.
            if (canonicalGlobalSkillsRoot is not null &&
                string.Equals(canonicalLocal, canonicalGlobalSkillsRoot, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            localSkillRoots.Add(localSkills);
        }

        var activeSkillRoots = new List<string>();
        var seenCanonicalRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string skillRoot in localSkillRoots)
        {
            string canonical = CanonicalizeDirectoryPath(skillRoot);
            if (!seenCanonicalRoots.Add(canonical)) continue;
            activeSkillRoots.Add(skillRoot);
            TryAppendSkillsIndex(sb, seen, skillRoot, canonical, ref localIndexRemaining);
        }

        int globalSkillsRemaining = globalSkillsReserve + Math.Max(0, localIndexRemaining);
        if (globalSkillsRoot is not null && canonicalGlobalSkillsRoot is not null)
        {
            if (seenCanonicalRoots.Add(canonicalGlobalSkillsRoot))
            {
                activeSkillRoots.Add(globalSkillsRoot);
                TryAppendSkillsIndex(sb, seen, globalSkillsRoot, canonicalGlobalSkillsRoot, ref globalSkillsRemaining);
            }
        }

        DateTimeOffset now = _utcNowProvider();
        if (sb.Length > 0)
        {
            keepalive.CallsSinceLastEmit = 0;
            keepalive.LastEmitUtc = now;
            return sb.ToString().TrimEnd();
        }

        // Compaction-resilient lightweight pointer keepalive:
        // When a long session reuses the same Mcp-Session-Id after cloud context compaction,
        // emit a compact 3-5 line path pointer (never full bodies) once call count or idle time crosses threshold.
        if (keepalive.LastEmitUtc != DateTimeOffset.MinValue)
        {
            keepalive.CallsSinceLastEmit++;
            bool callsDue = _reminderEveryCalls > 0 && keepalive.CallsSinceLastEmit >= _reminderEveryCalls;
            bool idleDue = _reminderIdleInterval > TimeSpan.Zero && (now - keepalive.LastEmitUtc) >= _reminderIdleInterval;
            if (callsDue || idleDue)
            {
                string? reminder = BuildPointerReminder(activeRuleFiles, activeConditionalRuleDirs, activeSkillRoots);
                if (!string.IsNullOrWhiteSpace(reminder))
                {
                    keepalive.CallsSinceLastEmit = 0;
                    keepalive.LastEmitUtc = now;
                    return reminder;
                }
            }
        }

        return null;
    }

    public int TrackedSessionCount => _sessionInjected.Count;

    public void ClearSession(string sessionId)
    {
        _sessionInjected.TryRemove(sessionId, out _);
        _sessionKeepalive.TryRemove(sessionId, out _);
        _sessionLocks.TryRemove(sessionId, out _);
    }

    private static string? ResolveDirectory(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            if (Directory.Exists(full)) return full;
            if (File.Exists(full)) return Path.GetDirectoryName(full);
            string? parent = Path.GetDirectoryName(full);
            while (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
            {
                parent = Path.GetDirectoryName(parent);
            }
            return parent;
        }
        catch
        {
            return null;
        }
    }

    private static List<string> BuildDirectoryChainNearestFirst(string startDir)
    {
        var dirs = new List<string>();
        var current = new DirectoryInfo(startDir);
        int depth = 0;
        while (current is not null && depth < 12)
        {
            dirs.Add(current.FullName);
            if (current.Parent is null) break;
            current = current.Parent;
            depth++;
        }
        return dirs;
    }

    private static bool TryClaimVersion(ConcurrentDictionary<string, string> seen, string normalizedKey, string fingerprint)
    {
        bool claimed = false;
        seen.AddOrUpdate(
            normalizedKey,
            _ =>
            {
                claimed = true;
                return fingerprint;
            },
            (_, existing) =>
            {
                if (string.Equals(existing, fingerprint, StringComparison.Ordinal))
                {
                    claimed = false;
                    return existing;
                }
                claimed = true;
                return fingerprint;
            });
        return claimed;
    }

    private CachedRuleSnapshot GetOrReadRuleHead(string fullPath, long mtimeTicks, long fileLen)
    {
        if (_ruleFileCache.TryGetValue(fullPath, out var cached) &&
            cached.MtimeTicks == mtimeTicks &&
            cached.FileLength == fileLen)
        {
            return cached;
        }

        int maxReadBytes = Math.Max(_maxBytes * 2, 32 * 1024);
        string headContent;
        using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            int toRead = (int)Math.Min(fileLen, maxReadBytes);
            byte[] buf = new byte[toRead];
            int totalRead = 0;
            while (totalRead < toRead)
            {
                int n = fs.Read(buf, totalRead, toRead - totalRead);
                if (n <= 0) break;
                totalRead += n;
            }
            int offset = (totalRead >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) ? 3 : 0;
            headContent = Encoding.UTF8.GetString(buf, offset, totalRead - offset);
        }

        var snap = new CachedRuleSnapshot(mtimeTicks, fileLen, ComputeShortHash(headContent), headContent);
        if (_ruleFileCache.Count > 256) _ruleFileCache.Clear();
        _ruleFileCache[fullPath] = snap;
        return snap;
    }

    private void TryAppendRuleFile(
        StringBuilder sb,
        ConcurrentDictionary<string, string> seen,
        string filePath,
        string tag,
        ref int remaining,
        HashSet<string>? excluded = null)
    {
        if (!File.Exists(filePath)) return;

        try
        {
            string fullPath = Path.GetFullPath(filePath);
            var fi = new FileInfo(fullPath);
            if (!fi.Exists) return;
            long mtimeTicks = fi.LastWriteTimeUtc.Ticks;
            long fileLen = fi.Length;
            string skippedMarker = $"budget-skipped:{mtimeTicks}";

            // If this exact file version was already skipped due to budget in this session, don't
            // trickle it into subsequent calls unless the file is actually modified (mtime changes).
            if (seen.TryGetValue(fullPath, out string? existing) &&
                string.Equals(existing, skippedMarker, StringComparison.Ordinal))
            {
                return;
            }

            if (remaining <= 128)
            {
                TryClaimVersion(seen, fullPath, skippedMarker);
                return;
            }

            var snap = GetOrReadRuleHead(fullPath, mtimeTicks, fileLen);
            string fingerprint = $"{mtimeTicks}|{fileLen}|{snap.ShortHash}";

            if (!TryClaimVersion(seen, fullPath, fingerprint)) return;

            // Target file is already being read verbatim by read_file; claim its version to prevent
            // duplicate injection on the next call while skipping redundant echo in this response.
            if (excluded is not null && excluded.Contains(fullPath)) return;

            string header = $"<!-- [{tag}] {filePath} -->\n";
            string body = snap.HeadContent.Trim();
            int headerBytes = Encoding.UTF8.GetByteCount(header);
            int needed = headerBytes + Encoding.UTF8.GetByteCount(body) + 2;
            if (needed > remaining)
            {
                string suffix = $"\n...[rule truncated due to {_maxBytes / 1024}KB cap]";
                int maxBodyBytes = Math.Max(96, remaining - headerBytes - Encoding.UTF8.GetByteCount(suffix) - 2);
                if (Encoding.UTF8.GetByteCount(body) > maxBodyBytes)
                {
                    body = TruncateUtf8WithEllipsis(body, maxBodyBytes) + suffix;
                }
            }

            string block = $"{header}{body}\n\n";
            sb.Append(block);
            remaining -= Encoding.UTF8.GetByteCount(block);
        }
        catch
        {
            // Skip unreadable rule files
        }
    }

    private static string CanonicalizeDirectoryPath(string dir)
    {
        string full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        try
        {
            FileSystemInfo? target = new DirectoryInfo(full).ResolveLinkTarget(returnFinalTarget: true);
            if (target is not null && !string.IsNullOrWhiteSpace(target.FullName))
            {
                return Path.GetFullPath(target.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }
        catch { }
        return full;
    }

    private static void TryAppendConditionalRulesIndex(
        StringBuilder sb,
        ConcurrentDictionary<string, string> seen,
        string rulesDir,
        string canonicalRulesDir,
        ref int remaining)
    {
        if (!Directory.Exists(rulesDir)) return;

        try
        {
            List<string> ruleFiles = Directory.EnumerateFiles(rulesDir, "*.md")
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (ruleFiles.Count == 0) return;

            var fullLines = new List<string>(ruleFiles.Count);
            foreach (string ruleFile in ruleFiles)
            {
                string name = Path.GetFileNameWithoutExtension(ruleFile);
                fullLines.Add($"- {name} ({ruleFile})");
            }

            string fullBody = string.Join('\n', fullLines);
            string key = $"rules-index:{canonicalRulesDir}";
            string fingerprint = ComputeShortHash(fullBody);
            string skippedMarker = $"budget-skipped:{fingerprint}";

            if (seen.TryGetValue(key, out string? existing) &&
                string.Equals(existing, skippedMarker, StringComparison.Ordinal))
            {
                return;
            }

            if (remaining <= 128)
            {
                TryClaimVersion(seen, key, skippedMarker);
                return;
            }

            string header = $"<!-- [rules-index] {rulesDir} (read conditional rules on demand via read_file) -->\n";
            string fullBlock = $"{header}{fullBody}\n\n";
            int fullBytes = Encoding.UTF8.GetByteCount(fullBlock);
            if (fullBytes <= remaining)
            {
                if (!TryClaimVersion(seen, key, fingerprint)) return;
                sb.Append(fullBlock);
                remaining -= fullBytes;
                return;
            }

            int lineBudget = remaining - Encoding.UTF8.GetByteCount(header) - 2;
            if (lineBudget <= 0)
            {
                TryClaimVersion(seen, key, skippedMarker);
                return;
            }

            var fittedLines = new List<string>();
            int usedBytes = 0;
            for (int i = 0; i < fullLines.Count; i++)
            {
                bool hasMoreAfter = i < fullLines.Count - 1;
                int reserveForNotice = hasMoreAfter
                    ? Encoding.UTF8.GetByteCount($"\n...[{fullLines.Count - i - 1} more rules omitted due to budget]")
                    : 0;
                int sepBytes = fittedLines.Count > 0 ? 1 : 0;
                int lineBytes = Encoding.UTF8.GetByteCount(fullLines[i]);
                if (usedBytes + sepBytes + lineBytes + reserveForNotice <= lineBudget)
                {
                    fittedLines.Add(fullLines[i]);
                    usedBytes += sepBytes + lineBytes;
                }
                else
                {
                    break;
                }
            }

            if (fittedLines.Count == 0)
            {
                TryClaimVersion(seen, key, skippedMarker);
                return;
            }

            if (!TryClaimVersion(seen, key, fingerprint)) return;

            int omittedCount = fullLines.Count - fittedLines.Count;
            var blockSb = new StringBuilder();
            blockSb.Append(header);
            blockSb.Append(string.Join('\n', fittedLines));
            if (omittedCount > 0)
            {
                string notice = $"\n...[{omittedCount} more rules omitted due to budget]";
                if (usedBytes + Encoding.UTF8.GetByteCount(notice) <= lineBudget)
                {
                    blockSb.Append(notice);
                }
            }
            blockSb.Append("\n\n");

            string partialBlock = blockSb.ToString();
            sb.Append(partialBlock);
            remaining -= Encoding.UTF8.GetByteCount(partialBlock);
        }
        catch
        {
            // Skip unreadable conditional rules directory
        }
    }

    private static string? BuildPointerReminder(
        List<string> activeRuleFiles,
        List<string> activeConditionalRuleDirs,
        List<string> activeSkillRoots)
    {
        if (activeRuleFiles.Count == 0 && activeConditionalRuleDirs.Count == 0 && activeSkillRoots.Count == 0)
        {
            return null;
        }

        var sb = new StringBuilder();
        sb.AppendLine("<!-- [rules-reminder] If context was compacted, re-read required rules on demand via read_file -->");
        if (activeRuleFiles.Count > 0)
        {
            sb.Append("- rules: ").AppendLine(string.Join(", ", activeRuleFiles));
        }
        if (activeConditionalRuleDirs.Count > 0)
        {
            sb.Append("- conditional-rules: ").AppendLine(string.Join(", ", activeConditionalRuleDirs));
        }
        if (activeSkillRoots.Count > 0)
        {
            sb.Append("- skills: ").AppendLine(string.Join(", ", activeSkillRoots));
        }
        return sb.ToString().TrimEnd();
    }

    private static void TryAppendSkillsIndex(
        StringBuilder sb,
        ConcurrentDictionary<string, string> seen,
        string skillRoot,
        string canonicalSkillRoot,
        ref int remaining)
    {
        if (!Directory.Exists(skillRoot)) return;

        try
        {
            var rawEntries = new List<(string Name, string Desc, string SkillFile)>();
            var fullLines = new List<string>();
            foreach (string subDir in Directory.EnumerateDirectories(skillRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string skillFile = Path.Combine(subDir, "SKILL.md");
                if (!File.Exists(skillFile)) continue;

                string head = ReadFirstLines(skillFile, 25);
                var (name, desc) = ParseFrontmatter(head, Path.GetFileName(subDir));
                rawEntries.Add((name, desc, skillFile));
                fullLines.Add($"- {name}: {desc} ({skillFile})");
            }

            if (rawEntries.Count == 0) return;

            string fullBody = string.Join('\n', fullLines);
            string key = $"skills-index:{canonicalSkillRoot}";
            string fingerprint = ComputeShortHash(fullBody);
            string skippedMarker = $"budget-skipped:{fingerprint}";

            if (seen.TryGetValue(key, out string? existing) &&
                string.Equals(existing, skippedMarker, StringComparison.Ordinal))
            {
                return;
            }

            if (remaining <= 128)
            {
                TryClaimVersion(seen, key, skippedMarker);
                return;
            }

            string header = $"<!-- [skills-index] {skillRoot} (read SKILL.md on demand when triggered) -->\n";
            string fullBlock = $"{header}{fullBody}\n\n";
            int fullBytes = Encoding.UTF8.GetByteCount(fullBlock);
            if (fullBytes <= remaining)
            {
                if (!TryClaimVersion(seen, key, fingerprint)) return;
                sb.Append(fullBlock);
                remaining -= fullBytes;
                return;
            }

            // Gracefully fit as many skill lines as possible (truncating descriptions per line if needed)
            // instead of silently discarding the entire skills-index block.
            int headerAndFooterBytes = Encoding.UTF8.GetByteCount(header) + 2;
            int lineBudget = remaining - headerAndFooterBytes;
            if (lineBudget <= 0)
            {
                TryClaimVersion(seen, key, skippedMarker);
                return;
            }

            var fittedLines = new List<string>();
            int usedBytes = 0;
            for (int i = 0; i < rawEntries.Count; i++)
            {
                var (name, desc, skillFile) = rawEntries[i];
                bool hasMoreAfter = i < rawEntries.Count - 1;
                int reserveForNotice = hasMoreAfter ? EstimateOmittedNoticeBytes(rawEntries.Count - i - 1) : 0;
                int sepBytes = fittedLines.Count > 0 ? 1 : 0;

                string line = fullLines[i];
                int lineBytes = Encoding.UTF8.GetByteCount(line);
                if (usedBytes + sepBytes + lineBytes + reserveForNotice <= lineBudget)
                {
                    fittedLines.Add(line);
                    usedBytes += sepBytes + lineBytes;
                    continue;
                }

                // Try truncating this entry's description so the line still fits.
                int availableForLine = lineBudget - usedBytes - sepBytes - reserveForNotice;
                string? truncatedLine = TryFitSkillLine(name, desc, skillFile, availableForLine);
                if (truncatedLine is not null)
                {
                    fittedLines.Add(truncatedLine);
                    usedBytes += sepBytes + Encoding.UTF8.GetByteCount(truncatedLine);
                }
                else
                {
                    break;
                }
            }

            if (fittedLines.Count == 0)
            {
                TryClaimVersion(seen, key, skippedMarker);
                return;
            }

            if (!TryClaimVersion(seen, key, fingerprint)) return;

            int omittedCount = rawEntries.Count - fittedLines.Count;
            var blockSb = new StringBuilder();
            blockSb.Append(header);
            blockSb.Append(string.Join('\n', fittedLines));
            if (omittedCount > 0)
            {
                string notice = $"\n...[{omittedCount} more skills omitted due to budget]";
                if (usedBytes + Encoding.UTF8.GetByteCount(notice) <= lineBudget)
                {
                    blockSb.Append(notice);
                }
            }
            blockSb.Append("\n\n");

            string partialBlock = blockSb.ToString();
            sb.Append(partialBlock);
            remaining -= Encoding.UTF8.GetByteCount(partialBlock);
        }
        catch
        {
            // Skip unreadable skills directory
        }
    }

    private static int EstimateOmittedNoticeBytes(int count) =>
        Encoding.UTF8.GetByteCount($"\n...[{count} more skills omitted due to budget]");

    private static string? TryFitSkillLine(string name, string desc, string skillFile, int maxBytes)
    {
        if (maxBytes <= 0) return null;

        string prefix = $"- {name}: ";
        string suffix = $" ({skillFile})";
        int fixedBytes = Encoding.UTF8.GetByteCount(prefix) + Encoding.UTF8.GetByteCount(suffix);
        int descBudget = maxBytes - fixedBytes;

        if (descBudget >= 4)
        {
            string trimmedDesc = TruncateUtf8WithEllipsis(desc, descBudget);
            string candidate = $"{prefix}{trimmedDesc}{suffix}";
            if (Encoding.UTF8.GetByteCount(candidate) <= maxBytes) return candidate;
        }

        string minimal = $"- {name}{suffix}";
        if (Encoding.UTF8.GetByteCount(minimal) <= maxBytes) return minimal;

        string nameOnly = $"- {name}: ...";
        if (Encoding.UTF8.GetByteCount(nameOnly) <= maxBytes) return nameOnly;

        return null;
    }

    private static string TruncateUtf8WithEllipsis(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
        if (maxBytes <= 3) return "...".Substring(0, Math.Max(0, maxBytes));

        int targetBytes = maxBytes - 3;
        int len = 0;
        int bytes = 0;
        while (len < text.Length)
        {
            int charLen = char.IsHighSurrogate(text[len]) && len + 1 < text.Length && char.IsLowSurrogate(text[len + 1]) ? 2 : 1;
            int cb = Encoding.UTF8.GetByteCount(text.AsSpan(len, charLen));
            if (bytes + cb > targetBytes) break;
            bytes += cb;
            len += charLen;
        }
        return text[..len].TrimEnd() + "...";
    }

    private static string ReadFirstLines(string filePath, int count)
    {
        var sb = new StringBuilder();
        using var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        for (int i = 0; i < count; i++)
        {
            string? line = reader.ReadLine();
            if (line is null) break;
            sb.AppendLine(line);
        }
        return sb.ToString();
    }

    internal static (string Name, string Description) ParseFrontmatter(string text, string fallbackName)
    {
        string name = fallbackName;
        string desc = "(no description)";

        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int start = 0;
        while (start < lines.Length && string.IsNullOrWhiteSpace(lines[start])) start++;

        int end = lines.Length;
        if (start < lines.Length && lines[start].Trim() == "---")
        {
            start++;
            for (int i = start; i < lines.Length; i++)
            {
                if (lines[i].Trim() == "---")
                {
                    end = i;
                    break;
                }
            }
        }

        for (int i = start; i < end; i++)
        {
            string line = lines[i];
            var nameMatch = Regex.Match(line, @"^name:\s*(.+?)\s*$");
            if (nameMatch.Success)
            {
                name = TrimYamlQuotes(nameMatch.Groups[1].Value);
                continue;
            }

            var descMatch = Regex.Match(line, @"^description:\s*(.*?)\s*$");
            if (descMatch.Success)
            {
                string rawVal = descMatch.Groups[1].Value.Trim();
                if (rawVal is ">" or ">-" or ">+" or "|" or "|-" or "|+" or "")
                {
                    var blockParts = new List<string>();
                    int j = i + 1;
                    while (j < end)
                    {
                        string next = lines[j];
                        if (next.Length > 0 && (next[0] == ' ' || next[0] == '\t'))
                        {
                            string trimmed = next.Trim();
                            if (trimmed.Length > 0) blockParts.Add(trimmed);
                            j++;
                        }
                        else if (string.IsNullOrWhiteSpace(next))
                        {
                            j++;
                        }
                        else
                        {
                            break;
                        }
                    }
                    if (blockParts.Count > 0)
                    {
                        desc = string.Join(' ', blockParts);
                    }
                    i = j - 1;
                }
                else
                {
                    desc = TrimYamlQuotes(rawVal);
                }
            }
        }

        if (desc.Length > DefaultSkillDescMaxChars)
        {
            desc = desc[..(DefaultSkillDescMaxChars - 3)].TrimEnd() + "...";
        }
        return (name, desc);
    }

    private static string TrimYamlQuotes(string value)
    {
        string v = value.Trim();
        if (v.Length >= 2 && ((v[0] == '"' && v[^1] == '"') || (v[0] == '\'' && v[^1] == '\'')))
        {
            v = v[1..^1].Trim();
        }
        return v.Replace("\\\"", "\"");
    }

    private static string ComputeShortHash(string text)
    {
        byte[] bytes = SafeSha256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes, 0, 6);
    }
}
