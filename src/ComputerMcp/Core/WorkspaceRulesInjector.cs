using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ComputerMcp.Core;

public sealed class WorkspaceRulesInjector
{
    private const int DefaultMaxBytes = 12 * 1024;
    private sealed record CachedRuleSnapshot(long MtimeTicks, long FileLength, string ShortHash, string HeadContent);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _sessionInjected = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _sessionLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CachedRuleSnapshot> _ruleFileCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxBytes;

    public WorkspaceRulesInjector(int maxBytes = DefaultMaxBytes)
    {
        _maxBytes = Math.Max(2048, maxBytes);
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
        object sessionLock = _sessionLocks.GetOrAdd(sessionId, _ => new object());
        lock (sessionLock)
        {
            return CollectNewRulesLocked(startDir, seen, excluded, globalRuleFilenames, isTrusted);
        }
    }

    private string? CollectNewRulesLocked(
        string startDir,
        ConcurrentDictionary<string, string> seen,
        HashSet<string>? excluded,
        IEnumerable<string>? globalRuleFilenames,
        bool isWorkspaceTrusted)
    {
        var sb = new StringBuilder();
        // Reserve a dedicated budget slice for global GEMINI.md so oversized untrusted workspace rules can never starve global rules.
        int globalReserve = Math.Min(4096, _maxBytes / 3);
        int projectRemaining = Math.Max(1024, _maxBytes - globalReserve);

        // Priority order (nearest to farthest) so project-level rules are never truncated by global rules:
        // 1. Current project & ancestor AGENTS.md / GEMINI.md / .agents/rules/*.md (closest directory first)
        //    Skipped completely when TrustedWorkspaceRoots is configured and this directory is untrusted.
        var chainNearestFirst = isWorkspaceTrusted ? BuildDirectoryChainNearestFirst(startDir) : [];
        if (isWorkspaceTrusted)
        {
            foreach (string dir in chainNearestFirst)
            {
                TryAppendRuleFile(sb, seen, Path.Combine(dir, "AGENTS.md"), "project-agents", ref projectRemaining, excluded);
                TryAppendRuleFile(sb, seen, Path.Combine(dir, "GEMINI.md"), "project-gemini", ref projectRemaining, excluded);

                string rulesDir = Path.Combine(dir, ".agents", "rules");
                if (Directory.Exists(rulesDir))
                {
                    foreach (string ruleFile in Directory.EnumerateFiles(rulesDir, "*.md").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    {
                        TryAppendRuleFile(sb, seen, ruleFile, "conditional-rule", ref projectRemaining, excluded);
                    }
                }
            }
        }

        // 2. Global rule files (guaranteed at least globalReserve bytes + any unused project budget)
        int remaining = globalReserve + projectRemaining;
        string? globalRulesPath = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        if (!string.IsNullOrWhiteSpace(globalRulesPath))
        {
            if (File.Exists(globalRulesPath))
            {
                TryAppendRuleFile(sb, seen, globalRulesPath, "global-rules", ref remaining, excluded);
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
                        TryAppendRuleFile(sb, seen, candidate, "global-rules", ref remaining, excluded);
                    }
                }
            }
        }

        // 3. Skills index (project-local nearest first, then global; name + description only)
        var skillRoots = new List<string>();
        foreach (string dir in chainNearestFirst)
        {
            string localSkills = Path.Combine(dir, ".agents", "skills");
            if (Directory.Exists(localSkills)) skillRoots.Add(localSkills);
        }

        string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userHome))
        {
            string globalSkills = Path.Combine(userHome, ".gemini", "config", "skills");
            if (Directory.Exists(globalSkills)) skillRoots.Add(globalSkills);
        }

        var seenCanonicalRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string skillRoot in skillRoots)
        {
            string canonical = CanonicalizeDirectoryPath(skillRoot);
            if (!seenCanonicalRoots.Add(canonical)) continue;
            TryAppendSkillsIndex(sb, seen, skillRoot, canonical, ref remaining);
        }

        return sb.Length > 0 ? sb.ToString().TrimEnd() : null;
    }

    public int TrackedSessionCount => _sessionInjected.Count;

    public void ClearSession(string sessionId)
    {
        _sessionInjected.TryRemove(sessionId, out _);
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
            int needed = Encoding.UTF8.GetByteCount(header) + Encoding.UTF8.GetByteCount(body) + 2;
            if (needed > remaining)
            {
                int allowedChars = Math.Max(120, (remaining - header.Length - 64) / 2);
                if (body.Length > allowedChars)
                {
                    body = body[..allowedChars] + "\n...[rule truncated due to 12KB cap]";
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

    private static void TryAppendSkillsIndex(
        StringBuilder sb,
        ConcurrentDictionary<string, string> seen,
        string skillRoot,
        string canonicalSkillRoot,
        ref int remaining)
    {
        if (remaining <= 128 || !Directory.Exists(skillRoot)) return;

        try
        {
            var entries = new List<string>();
            foreach (string subDir in Directory.EnumerateDirectories(skillRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string skillFile = Path.Combine(subDir, "SKILL.md");
                if (!File.Exists(skillFile)) continue;

                string head = ReadFirstLines(skillFile, 25);
                var (name, desc) = ParseFrontmatter(head, Path.GetFileName(subDir));
                entries.Add($"- {name}: {desc} ({skillFile})");
            }

            if (entries.Count == 0) return;

            string body = string.Join('\n', entries);
            string key = $"skills-index:{canonicalSkillRoot}";
            string fingerprint = ComputeShortHash(body);
            if (!TryClaimVersion(seen, key, fingerprint)) return;

            string block = $"<!-- [skills-index] {skillRoot} (read SKILL.md on demand when triggered) -->\n{body}\n\n";
            int bytes = Encoding.UTF8.GetByteCount(block);
            if (bytes <= remaining)
            {
                sb.Append(block);
                remaining -= bytes;
            }
        }
        catch
        {
            // Skip unreadable skills directory
        }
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

    private static (string Name, string Description) ParseFrontmatter(string text, string fallbackName)
    {
        string name = fallbackName;
        string desc = "(no description)";
        var nameMatch = Regex.Match(text, @"^name:\s*[""']?(.+?)[""']?\s*$", RegexOptions.Multiline);
        if (nameMatch.Success) name = nameMatch.Groups[1].Value.Trim();

        var descMatch = Regex.Match(text, @"^description:\s*[""']?(.+?)[""']?\s*$", RegexOptions.Multiline);
        if (descMatch.Success) desc = descMatch.Groups[1].Value.Trim();
        if (desc.Length > 180) desc = desc[..177] + "...";
        return (name, desc);
    }

    private static string ComputeShortHash(string text)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes, 0, 6);
    }
}
