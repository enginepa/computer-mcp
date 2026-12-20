using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ComputerMcp.Core;

public sealed class WorkspaceRulesInjector
{
    private const int DefaultMaxBytes = 12 * 1024;
    private readonly ConcurrentDictionary<string, HashSet<string>> _sessionInjected = new(StringComparer.Ordinal);
    private readonly int _maxBytes;

    public WorkspaceRulesInjector(int maxBytes = DefaultMaxBytes)
    {
        _maxBytes = Math.Max(2048, maxBytes);
    }

    public string? CollectNewRulesForPath(string sessionId, string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return null;

        string? startDir = ResolveDirectory(targetPath);
        if (string.IsNullOrEmpty(startDir)) return null;

        var seen = _sessionInjected.GetOrAdd(sessionId, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var sb = new StringBuilder();
        int remaining = _maxBytes;

        // 1. Global GEMINI.md
        string? globalRulesPath = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        if (string.IsNullOrWhiteSpace(globalRulesPath))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                globalRulesPath = Path.Combine(home, ".gemini", "GEMINI.md");
            }
        }

        if (!string.IsNullOrWhiteSpace(globalRulesPath) && File.Exists(globalRulesPath))
        {
            TryAppendRuleFile(sb, seen, globalRulesPath, "global-rules", ref remaining);
        }

        // 2. Ancestor chain (from root-most down to target directory)
        var chain = BuildDirectoryChain(startDir);
        foreach (string dir in chain)
        {
            TryAppendRuleFile(sb, seen, Path.Combine(dir, "AGENTS.md"), "project-agents", ref remaining);
            TryAppendRuleFile(sb, seen, Path.Combine(dir, "GEMINI.md"), "project-gemini", ref remaining);

            string rulesDir = Path.Combine(dir, ".agents", "rules");
            if (Directory.Exists(rulesDir))
            {
                foreach (string ruleFile in Directory.EnumerateFiles(rulesDir, "*.md").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    TryAppendRuleFile(sb, seen, ruleFile, "conditional-rule", ref remaining);
                }
            }
        }

        // 3. Skills index (name + description only, never full SKILL.md body)
        var skillRoots = new List<string>();
        string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userHome))
        {
            string globalSkills = Path.Combine(userHome, ".gemini", "config", "skills");
            if (Directory.Exists(globalSkills)) skillRoots.Add(globalSkills);
        }

        foreach (string dir in chain)
        {
            string localSkills = Path.Combine(dir, ".agents", "skills");
            if (Directory.Exists(localSkills)) skillRoots.Add(localSkills);
        }

        foreach (string skillRoot in skillRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            TryAppendSkillsIndex(sb, seen, skillRoot, ref remaining);
        }

        return sb.Length > 0 ? sb.ToString().TrimEnd() : null;
    }

    public void ClearSession(string sessionId) => _sessionInjected.TryRemove(sessionId, out _);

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

    private static List<string> BuildDirectoryChain(string startDir)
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
        dirs.Reverse();
        return dirs;
    }

    private static void TryAppendRuleFile(StringBuilder sb, HashSet<string> seen, string filePath, string tag, ref int remaining)
    {
        if (remaining <= 128 || !File.Exists(filePath)) return;

        try
        {
            string content = File.ReadAllText(filePath, Encoding.UTF8);
            string hash = ComputeShortHash(content);
            string key = $"{Path.GetFullPath(filePath)}|{hash}";

            lock (seen)
            {
                if (!seen.Add(key)) return;
            }

            string header = $"<!-- [{tag}] {filePath} -->\n";
            string body = content.Trim();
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

    private static void TryAppendSkillsIndex(StringBuilder sb, HashSet<string> seen, string skillRoot, ref int remaining)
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
            string key = $"skills-index:{Path.GetFullPath(skillRoot)}|{ComputeShortHash(body)}";
            lock (seen)
            {
                if (!seen.Add(key)) return;
            }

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
