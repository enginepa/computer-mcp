using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ComputerMcp.Core;

namespace ComputerMcp.L1;

public static class SearchTools
{
    public static async Task<object> GrepCodeBatchAsync(
        IReadOnlyList<string> patterns,
        string path,
        string? glob = null,
        bool ignoreCase = true,
        int maxResults = 100,
        int contextLines = 0,
        EndpointGroupConfig? group = null)
    {
        string[] cleaned = patterns
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(6)
            .ToArray();
        if (cleaned.Length == 0)
        {
            throw new ArgumentException("patterns 不能为空");
        }

        int totalCap = Math.Clamp(maxResults, 1, 500);
        int perPatternCap = Math.Max(1, totalCap / cleaned.Length);
        int ctx = Math.Clamp(contextLines, 0, 10);
        Task<object>[] tasks = cleaned
            .Select(p => GrepCodeAsync(p, path, glob, ignoreCase, perPatternCap, ctx, group))
            .ToArray();
        object[] rawResults = await Task.WhenAll(tasks).ConfigureAwait(false);
        // Strip redundant per-item path field to save tokens
        var compactResults = rawResults.Select(r =>
        {
            var t = r.GetType();
            return new
            {
                pattern = t.GetProperty("pattern")?.GetValue(r),
                engine = t.GetProperty("engine")?.GetValue(r),
                count = t.GetProperty("count")?.GetValue(r),
                truncated = t.GetProperty("truncated")?.GetValue(r),
                matches = t.GetProperty("matches")?.GetValue(r),
            };
        }).ToArray();

        return new
        {
            path = Path.GetFullPath(path),
            patternCount = cleaned.Length,
            maxResultsBudget = totalCap,
            results = compactResults,
        };
    }

    public static async Task<object> GrepCodeAsync(
        string pattern,
        string path,
        string? glob = null,
        bool ignoreCase = true,
        int maxResults = 100,
        int contextLines = 0,
        EndpointGroupConfig? group = null)
    {
        string fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath) && !File.Exists(fullPath))
        {
            throw new FileNotFoundException($"搜索路径不存在: {fullPath}");
        }

        int cap = Math.Clamp(maxResults, 1, 500);
        int ctx = Math.Clamp(contextLines, 0, 10);

        if (!EgressDlp.CheckReadPath(fullPath, group).Allowed)
        {
            return new
            {
                engine = "dlp-filtered",
                path = fullPath,
                pattern,
                count = 0,
                truncated = false,
                matches = new List<string>(),
            };
        }

        string? rgExe = ProcessJobManager.FindExecutableOnPath("rg");

        if (!string.IsNullOrEmpty(rgExe))
        {
            var psi = new ProcessStartInfo
            {
                FileName = rgExe,
                WorkingDirectory = Directory.Exists(fullPath) ? fullPath : (Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            psi.ArgumentList.Add("--with-filename");
            psi.ArgumentList.Add("--null");
            psi.ArgumentList.Add("--line-number");
            psi.ArgumentList.Add("--no-heading");
            psi.ArgumentList.Add("--color=never");
            psi.ArgumentList.Add("--max-count=50");
            if (ctx > 0)
            {
                psi.ArgumentList.Add("-C");
                psi.ArgumentList.Add(ctx.ToString(CultureInfo.InvariantCulture));
            }
            if (ignoreCase) psi.ArgumentList.Add("-i");
            if (!string.IsNullOrWhiteSpace(glob))
            {
                psi.ArgumentList.Add("-g");
                psi.ArgumentList.Add(glob);
            }
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(pattern);
            psi.ArgumentList.Add(fullPath);

            var (stdout, stderr, exitCode) = await RunQuickProcessAsync(psi, 15_000);
            var rawLines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var lines = new List<string>();
            bool lastSkipped = false;
            foreach (string rawLine in rawLines)
            {
                string trimmed = rawLine.TrimEnd('\r');
                if (trimmed == "--")
                {
                    if (!lastSkipped && lines.Count > 0 && lines[^1] != "--")
                    {
                        lines.Add("--");
                    }
                    continue;
                }

                // Fail closed: with --with-filename --null, every non-separator line starts with "<path>\0<line><:|->..."
                int nulIdx = trimmed.IndexOf('\0');
                if (nulIdx <= 0)
                {
                    lastSkipped = true;
                    continue;
                }

                string matchedFile = trimmed[..nulIdx];
                if (!EgressDlp.CheckReadPath(matchedFile, group).Allowed)
                {
                    lastSkipped = true;
                    continue;
                }

                string rest = trimmed[(nulIdx + 1)..];
                char sep = ':';
                int d = 0;
                while (d < rest.Length && char.IsAsciiDigit(rest[d])) d++;
                if (d > 0 && d < rest.Length && rest[d] == '-')
                {
                    sep = '-';
                }

                lastSkipped = false;
                lines.Add(TruncateGrepMatchLine($"{matchedFile}{sep}{rest}", pattern, ignoreCase));
            }
            if (lines.Count > 0 && lines[^1] == "--")
            {
                lines.RemoveAt(lines.Count - 1);
            }
            bool truncated = lines.Count > cap;
            if (truncated) lines = lines.Take(cap).ToList();

            return new
            {
                engine = "rg",
                path = fullPath,
                pattern,
                count = lines.Count,
                truncated,
                exitCode,
                stderr = string.IsNullOrWhiteSpace(stderr) ? null : stderr.Trim(),
                matches = lines,
            };
        }

        // Built-in fallback when rg is unavailable
        return GrepCodeFallback(pattern, fullPath, ignoreCase, cap, ctx, group);
    }

    internal static object GrepCodeFallback(
        string pattern,
        string fullPath,
        bool ignoreCase = true,
        int maxResults = 100,
        int contextLines = 0,
        EndpointGroupConfig? group = null)
    {
        int cap = Math.Clamp(maxResults, 1, 500);
        int ctx = Math.Clamp(contextLines, 0, 10);
        var regex = new Regex(pattern, ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        var fallbackMatches = new List<string>();
        IEnumerable<string> targetFiles = File.Exists(fullPath)
            ? [fullPath]
            : EnumerateSafeFiles(fullPath, group: group);

        bool fbTruncated = false;
        foreach (string f in targetFiles)
        {
            if (fallbackMatches.Count >= cap) { fbTruncated = true; break; }
            if (!EgressDlp.CheckReadPath(f, group).Allowed) continue;
            try
            {
                if (ctx <= 0)
                {
                    int lineNo = 0;
                    foreach (string line in File.ReadLines(f, Encoding.UTF8))
                    {
                        lineNo++;
                        if (regex.IsMatch(line))
                        {
                            fallbackMatches.Add(TruncateGrepMatchLine($"{f}:{lineNo}:{line.TrimEnd()}", pattern, ignoreCase));
                            if (fallbackMatches.Count >= cap) { fbTruncated = true; break; }
                        }
                    }
                    continue;
                }

                string[] allLines = File.ReadAllLines(f, Encoding.UTF8);
                var matchIndices = new List<int>();
                for (int i = 0; i < allLines.Length && matchIndices.Count < 50; i++)
                {
                    if (regex.IsMatch(allLines[i])) matchIndices.Add(i);
                }
                if (matchIndices.Count == 0) continue;

                var matchSet = new HashSet<int>(matchIndices);
                var ranges = new List<(int Start, int End)>();
                foreach (int idx in matchIndices)
                {
                    int start = Math.Max(0, idx - ctx);
                    int end = Math.Min(allLines.Length - 1, idx + ctx);
                    if (ranges.Count > 0 && start <= ranges[^1].End + 1)
                    {
                        ranges[^1] = (ranges[^1].Start, Math.Max(ranges[^1].End, end));
                    }
                    else
                    {
                        ranges.Add((start, end));
                    }
                }

                if (fallbackMatches.Count > 0)
                {
                    fallbackMatches.Add("--");
                    if (fallbackMatches.Count >= cap) { fbTruncated = true; break; }
                }

                for (int r = 0; r < ranges.Count; r++)
                {
                    if (r > 0)
                    {
                        if (fallbackMatches.Count >= cap) { fbTruncated = true; break; }
                        fallbackMatches.Add("--");
                    }

                    var (start, end) = ranges[r];
                    for (int i = start; i <= end; i++)
                    {
                        if (fallbackMatches.Count >= cap) { fbTruncated = true; break; }
                        char sep = matchSet.Contains(i) ? ':' : '-';
                        string formatted = $"{f}{sep}{i + 1}{sep}{allLines[i].TrimEnd()}";
                        fallbackMatches.Add(TruncateGrepMatchLine(formatted, pattern, ignoreCase));
                    }

                    if (fbTruncated) break;
                }
            }
            catch
            {
                // Skip unreadable/binary files
            }
        }

        return new
        {
            engine = "builtin-fallback",
            path = fullPath,
            pattern,
            count = fallbackMatches.Count,
            truncated = fbTruncated,
            matches = fallbackMatches,
        };
    }

    private static readonly Regex GrepPrefixRegex = new(@"^(?:[A-Za-z]:)?[^:\r\n]*?(?::\d+:|-\d+-)", RegexOptions.Compiled);
    private static readonly Regex GrepMatchPathRegex = new(@"^((?:[A-Za-z]:)?[^:\r\n]+?):\d+:", RegexOptions.Compiled);
    private static readonly Regex GrepContextPathRegex = new(@"^((?:[A-Za-z]:)?[^:\r\n]+?)-\d+-", RegexOptions.Compiled);

    private static string? ExtractGrepFilePath(string line, bool allowContextFormat)
    {
        Match m = GrepMatchPathRegex.Match(line);
        if (m.Success) return m.Groups[1].Value;
        if (allowContextFormat)
        {
            Match cm = GrepContextPathRegex.Match(line);
            if (cm.Success) return cm.Groups[1].Value;
        }
        return null;
    }

    /// <summary>
    /// Truncates overlong single-line grep matches (e.g., minified JS bundles) around the first match
    /// while preserving the file:line: prefix.
    /// </summary>
    public static string TruncateGrepMatchLine(string rawLine, string pattern, bool ignoreCase, int maxContentChars = 320)
    {
        if (string.IsNullOrEmpty(rawLine) || maxContentChars < 40) return rawLine;

        Match prefixMatch = GrepPrefixRegex.Match(rawLine);
        string prefix = prefixMatch.Success ? prefixMatch.Value : string.Empty;
        string content = prefixMatch.Success ? rawLine[prefix.Length..] : rawLine;

        if (content.Length <= maxContentChars) return rawLine;

        int matchIndex = -1;
        int matchLen = 0;
        if (!string.IsNullOrEmpty(pattern))
        {
            try
            {
                var rx = new Regex(pattern, ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None, TimeSpan.FromMilliseconds(50));
                Match m = rx.Match(content);
                if (m.Success)
                {
                    matchIndex = m.Index;
                    matchLen = m.Length;
                }
            }
            catch
            {
                matchIndex = content.IndexOf(pattern, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
                matchLen = matchIndex >= 0 ? pattern.Length : 0;
            }
        }

        int start = 0;
        if (matchIndex >= 0)
        {
            int lead = Math.Min(120, maxContentChars / 3);
            start = Math.Max(0, matchIndex - lead);
            if (start + maxContentChars > content.Length)
            {
                start = Math.Max(0, content.Length - maxContentChars);
            }
            // Ensure match start is always inside the window even for very long matchLen
            if (matchIndex < start) start = matchIndex;
        }

        int sliceLen = Math.Min(maxContentChars, content.Length - start);
        string snippet = content.Substring(start, sliceLen);
        string leftEllipsis = start > 0 ? "..." : string.Empty;
        string rightEllipsis = (start + sliceLen) < content.Length ? "..." : string.Empty;
        return $"{prefix}{leftEllipsis}{snippet}{rightEllipsis}";
    }

    public static async Task<object> FindFilesAsync(
        string path,
        string? pattern = null,
        string? extension = null,
        int maxResults = 150,
        bool includeIgnored = false,
        EndpointGroupConfig? group = null)
    {
        string fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"目录不存在: {fullPath}");
        }
        var rootCheck = EgressDlp.CheckReadPath(fullPath, group);
        if (!rootCheck.Allowed)
        {
            throw new UnauthorizedAccessException($"[{rootCheck.Code}] {rootCheck.Reason}");
        }

        int cap = Math.Clamp(maxResults, 1, 500);
        string? extTrimmed = string.IsNullOrWhiteSpace(extension) ? null : extension.Trim().TrimStart('.');
        if (string.IsNullOrWhiteSpace(extTrimmed)) extTrimmed = null;
        string? fdExe = ProcessJobManager.FindExecutableOnPath("fd");

        if (!string.IsNullOrEmpty(fdExe))
        {
            var psi = new ProcessStartInfo
            {
                FileName = fdExe,
                WorkingDirectory = fullPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            psi.ArgumentList.Add("--color=never");
            psi.ArgumentList.Add("--max-results");
            psi.ArgumentList.Add((cap + 1).ToString());
            if (includeIgnored)
            {
                psi.ArgumentList.Add("--no-ignore");
                psi.ArgumentList.Add("--hidden");
                psi.ArgumentList.Add("--exclude");
                psi.ArgumentList.Add(".git");
            }
            if (extTrimmed is not null)
            {
                psi.ArgumentList.Add("-e");
                psi.ArgumentList.Add(extTrimmed);
            }
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(string.IsNullOrWhiteSpace(pattern) ? "." : pattern);
            psi.ArgumentList.Add(fullPath);

            var (stdout, stderr, exitCode) = await RunQuickProcessAsync(psi, 15_000);
            var files = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.TrimEnd('\r'))
                .Where(f => EgressDlp.CheckReadPath(f, group).Allowed)
                .ToList();
            bool truncated = files.Count > cap;
            if (truncated) files = files.Take(cap).ToList();

            return new
            {
                engine = "fd",
                path = fullPath,
                includeIgnored,
                count = files.Count,
                truncated,
                exitCode,
                stderr = string.IsNullOrWhiteSpace(stderr) ? null : stderr.Trim(),
                files,
            };
        }

        var results = new List<string>();
        bool fbTruncated = false;
        string? extNorm = extTrimmed is null ? null : "." + extTrimmed;
        foreach (string f in EnumerateSafeFiles(fullPath, includeIgnored, group))
        {
            if (!EgressDlp.CheckReadPath(f, group).Allowed) continue;
            if (extNorm is not null && !f.EndsWith(extNorm, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(pattern) && !f.Contains(pattern, StringComparison.OrdinalIgnoreCase)) continue;
            results.Add(f);
            if (results.Count >= cap) { fbTruncated = true; break; }
        }

        return new
        {
            engine = "builtin-fallback",
            path = fullPath,
            includeIgnored,
            count = results.Count,
            truncated = fbTruncated,
            files = results,
        };
    }

    private static async Task<(string Stdout, string Stderr, int ExitCode)> RunQuickProcessAsync(ProcessStartInfo psi, int timeoutMs)
    {
        using var proc = new Process { StartInfo = psi };
        proc.Start();
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();

        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
        }

        return (await outTask, await errTask, proc.HasExited ? proc.ExitCode : -1);
    }

    private static IEnumerable<string> EnumerateSafeFiles(string root, bool includeIgnored = false, EndpointGroupConfig? group = null)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir); } catch { continue; }
            foreach (string f in files) yield return f;

            IEnumerable<string> subDirs;
            try { subDirs = Directory.EnumerateDirectories(dir); } catch { continue; }
            foreach (string sub in subDirs)
            {
                string name = Path.GetFileName(sub);
                if (name.Equals(".git", StringComparison.OrdinalIgnoreCase)) continue;
                if (!includeIgnored && (name.StartsWith('.')
                    || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("bin", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("obj", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                if (!EgressDlp.CheckReadPath(sub, group).Allowed) continue;
                try
                {
                    if (new DirectoryInfo(sub).LinkTarget is not null) continue;
                }
                catch { continue; }
                stack.Push(sub);
            }
        }
    }
}
