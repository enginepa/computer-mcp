using System.Globalization;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ComputerMcp.Core;

namespace ComputerMcp.L1;

public sealed record FileEditHunk(string OldText, string NewText, int ExpectedOccurrences = 1);

public sealed record FileEditSpec(string Path, List<FileEditHunk> Edits);

public static class FileTools
{
    public const int DefaultVerifyTimeoutMs = 10_000;

    static FileTools()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileLocks = new(StringComparer.OrdinalIgnoreCase);

    private static readonly AsyncLocal<string?> CurrentSessionId = new();
    private static readonly ConcurrentDictionary<(string SessionId, string FullPath), ReadHashEntry> SessionReadHashes =
        new(SessionFileKeyComparer.Instance);
    private const int MaxSessionReadHashes = 4096;
    private const int TrimTargetSessionReadHashes = 3072;
    private static readonly object EvictionLock = new();
    private static long _hashAccessSeq;

    private sealed record ReadHashEntry(string Sha256Hex, long LastAccessSeq);

    private sealed class SessionFileKeyComparer : IEqualityComparer<(string SessionId, string FullPath)>
    {
        public static readonly SessionFileKeyComparer Instance = new();

        public bool Equals((string SessionId, string FullPath) x, (string SessionId, string FullPath) y) =>
            string.Equals(x.SessionId, y.SessionId, StringComparison.Ordinal) &&
            string.Equals(x.FullPath, y.FullPath, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string SessionId, string FullPath) obj) =>
            HashCode.Combine(
                StringComparer.Ordinal.GetHashCode(obj.SessionId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.FullPath));
    }

    private sealed class SessionScope : IDisposable
    {
        private readonly string? _previous;
        private int _disposed;

        public SessionScope(string? previous) => _previous = previous;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                CurrentSessionId.Value = _previous;
            }
        }
    }

    /// <summary>
    /// Opens an async-local session scope for optimistic read-before-write conflict detection.
    /// Restores the previous session identifier when disposed.
    /// </summary>
    public static IDisposable BeginSessionScope(string? sessionId)
    {
        string? previous = CurrentSessionId.Value;
        CurrentSessionId.Value = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim();
        return new SessionScope(previous);
    }

    /// <summary>
    /// Clears recorded read hashes for the specified session, or for all sessions when null/whitespace.
    /// </summary>
    public static void ClearSessionReadHashes(string? sessionId = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            SessionReadHashes.Clear();
            return;
        }

        string target = sessionId.Trim();
        foreach (var key in SessionReadHashes.Keys)
        {
            if (string.Equals(key.SessionId, target, StringComparison.Ordinal))
            {
                SessionReadHashes.TryRemove(key, out _);
            }
        }
    }

    private static string? GetActiveSessionId()
    {
        string? sessionId = CurrentSessionId.Value;
        return string.IsNullOrWhiteSpace(sessionId) ? null : sessionId;
    }

    private static string ComputeSha256Hex(byte[] bytes) =>
        Convert.ToHexString(SafeSha256.HashData(bytes));

    private static string ComputeFileSha256HexWithRetry(string fullPath)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
                return Convert.ToHexString(SafeSha256.HashData(fs));
            }
            catch (Exception ex) when (attempt < 8 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(Math.Min(120, 5 * (1 << Math.Min(attempt, 4))));
            }
        }
    }

    private static void RecordSessionReadHash(string fullPath, string sha256Hex)
    {
        string? sessionId = GetActiveSessionId();
        if (sessionId is null) return;

        long seq = Interlocked.Increment(ref _hashAccessSeq);
        SessionReadHashes[(sessionId, fullPath)] = new ReadHashEntry(sha256Hex, seq);

        if (SessionReadHashes.Count > MaxSessionReadHashes)
        {
            EvictOldestReadHashes();
        }
    }

    private static void RecordSessionReadHashFromBytes(string fullPath, byte[] bytes)
    {
        if (GetActiveSessionId() is null) return;
        RecordSessionReadHash(fullPath, ComputeSha256Hex(bytes));
    }

    private static void EvictOldestReadHashes()
    {
        lock (EvictionLock)
        {
            if (SessionReadHashes.Count <= MaxSessionReadHashes) return;

            var snapshot = SessionReadHashes.ToArray();
            int removeCount = snapshot.Length - TrimTargetSessionReadHashes;
            if (removeCount <= 0) return;

            Array.Sort(snapshot, static (a, b) => a.Value.LastAccessSeq.CompareTo(b.Value.LastAccessSeq));
            for (int i = 0; i < removeCount; i++)
            {
                SessionReadHashes.TryRemove(snapshot[i].Key, out _);
            }
        }
    }

    private static void VerifySessionOptimisticLock(string fullPath, byte[]? knownDiskBytes = null)
    {
        string? sessionId = GetActiveSessionId();
        if (sessionId is null) return;

        if (!SessionReadHashes.TryGetValue((sessionId, fullPath), out ReadHashEntry? recorded))
        {
            return;
        }

        string currentHash;
        if (knownDiskBytes is not null)
        {
            currentHash = ComputeSha256Hex(knownDiskBytes);
        }
        else
        {
            if (!File.Exists(fullPath)) return;
            currentHash = ComputeFileSha256HexWithRetry(fullPath);
        }

        if (!string.Equals(recorded.Sha256Hex, currentHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException(
                $"CONFLICT: File was modified by another session or externally since last read; call read_file before writing. path={fullPath}");
        }
    }

    private static byte[] EncodeWithPreamble(string content, Encoding encoding)
    {
        byte[] preamble = encoding.GetPreamble();
        byte[] body = encoding.GetBytes(content);
        if (preamble.Length == 0) return body;

        byte[] result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    private static SemaphoreSlim GetFileLock(string fullPath) =>
        FileLocks.GetOrAdd(fullPath, _ => new SemaphoreSlim(1, 1));

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly UTF8Encoding Utf8WithBom = new(true);
    private static readonly UnicodeEncoding Utf16LeWithBom = new(bigEndian: false, byteOrderMark: true);
    private static readonly UnicodeEncoding Utf16LeNoBom = new(bigEndian: false, byteOrderMark: false);
    private static readonly UnicodeEncoding Utf16BeWithBom = new(bigEndian: true, byteOrderMark: true);
    private static readonly HashSet<string> DefaultIgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj", ".vs", "__pycache__", ".venv", "dist", ".next"
    };

    private static readonly Dictionary<string, string> ImageMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
    };

    public static object ReadFile(string path, int offset = 0, int length = 400, bool lineNumbers = true)
    {
        var dlpCheck = EgressDlp.CheckReadPath(path);
        if (!dlpCheck.Allowed)
        {
            throw new InvalidOperationException($"[{dlpCheck.Code}] {dlpCheck.Reason} 建议：{dlpCheck.Alternative}");
        }

        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"文件不存在: {fullPath}");
        }

        string ext = Path.GetExtension(fullPath);
        if (ImageMimeTypes.TryGetValue(ext, out string? mime))
        {
            byte[] imgBytes = ReadAllBytesSharedWithRetry(fullPath);
            RecordSessionReadHashFromBytes(fullPath, imgBytes);
            return new
            {
                isImage = true,
                path = fullPath,
                mimeType = mime,
                sizeBytes = imgBytes.Length,
                base64 = Convert.ToBase64String(imgBytes),
            };
        }

        // Stream large text files (> 4 MB) in O(length) memory instead of loading multi-hundred-MB
        // payloads into byte[] + string + string[] on the LOH.
        long fileLen = new FileInfo(fullPath).Length;
        if (fileLen > 4 * 1024 * 1024)
        {
            return ReadFileStreaming(fullPath, offset, length, lineNumbers);
        }

        var (rawBytes, text, encodingName, _) = ReadTextSmartWithEncodingAndBytes(fullPath);
        RecordSessionReadHashFromBytes(fullPath, rawBytes);
        string[] lines = text.Replace("\r\n", "\n").Split('\n');
        int totalLines = lines.Length;

        int startIdx;
        int count;
        if (offset < 0)
        {
            count = Math.Min(totalLines, Math.Abs(offset));
            startIdx = Math.Max(0, totalLines - count);
        }
        else
        {
            startIdx = Math.Clamp(offset, 0, Math.Max(0, totalLines));
            int maxLen = Math.Clamp(length, 1, 2000);
            count = Math.Min(maxLen, Math.Max(0, totalLines - startIdx));
        }

        var sb = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            int lineNum = startIdx + i + 1;
            if (lineNumbers)
            {
                sb.Append($"{lineNum,4} | {lines[startIdx + i]}\n");
            }
            else
            {
                sb.Append(lines[startIdx + i]).Append('\n');
            }
        }

        var (content, truncated) = ProcessJobManager.TruncateOutput(sb.ToString().TrimEnd('\n'), 20_000);
        return new
        {
            path = fullPath,
            encoding = encodingName,
            totalLines,
            startLine = count > 0 ? startIdx + 1 : 0,
            endLine = count > 0 ? startIdx + count : 0,
            remainingLines = Math.Max(0, totalLines - (startIdx + count)),
            truncated,
            content,
        };
    }

    public static object WriteFile(string path, string content, bool append = false)
    {
        var check = SafetyGuard.CheckFileMutation(path, append ? "append" : "write");
        if (!check.Allowed)
        {
            throw new UnauthorizedAccessException($"[{check.Code}] {check.Reason} 建议：{check.Alternative}");
        }

        string fullPath = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

        SemaphoreSlim fileLock = GetFileLock(fullPath);
        int bytesWritten;
        fileLock.Wait();
        try
        {
            if (append)
            {
                bytesWritten = Utf8NoBom.GetByteCount(content);
                File.AppendAllText(fullPath, content, Utf8NoBom);
            }
            else
            {
                VerifySessionOptimisticLock(fullPath);
                byte[] outBytes = Utf8NoBom.GetBytes(content);
                bytesWritten = outBytes.Length;
                string tmpPath = fullPath + $".tmp.{Guid.NewGuid():N}";
                try
                {
                    File.WriteAllBytes(tmpPath, outBytes);
                    MoveOverwriteWithRetry(tmpPath, fullPath);
                    RecordSessionReadHashFromBytes(fullPath, outBytes);
                }
                catch
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                    throw;
                }
            }
        }
        finally
        {
            fileLock.Release();
        }

        int lineCount = content.Replace("\r\n", "\n").Split('\n').Length;
        return new
        {
            path = fullPath,
            mode = append ? "append" : "rewrite",
            bytesWritten,
            lines = lineCount,
        };
    }

    public static Task<object> EditFileAsync(
        string path,
        List<FileEditHunk> edits,
        string? verifyCmd,
        string? cwd,
        ProcessJobManager jobManager,
        bool verifyCmdApproved = false) =>
        EditFileAsync(path, edits, verifyCmd, cwd, jobManager, verifyCmdApproved, DefaultVerifyTimeoutMs);

    public static async Task<object> EditFileAsync(
        string path,
        List<FileEditHunk> edits,
        string? verifyCmd,
        string? cwd,
        ProcessJobManager jobManager,
        bool verifyCmdApproved,
        int verifyTimeoutMs) =>
        await EditFilesInternalAsync(
            [new FileEditSpec(path, edits)],
            multiFileMode: false,
            verifyCmd,
            cwd,
            jobManager,
            verifyCmdApproved,
            verifyTimeoutMs).ConfigureAwait(false);

    public static Task<object> EditFilesAsync(
        IReadOnlyList<FileEditSpec> files,
        string? verifyCmd,
        string? cwd,
        ProcessJobManager jobManager,
        bool verifyCmdApproved = false,
        int verifyTimeoutMs = DefaultVerifyTimeoutMs) =>
        EditFilesInternalAsync(
            files,
            multiFileMode: true,
            verifyCmd,
            cwd,
            jobManager,
            verifyCmdApproved,
            verifyTimeoutMs);

    private sealed class PreparedFileState
    {
        public required string FullPath { get; init; }
        public required byte[] OriginalBytes { get; init; }
        public required string EncodingName { get; init; }
        public required Encoding WriteEncoding { get; init; }
        public required bool UseCrlf { get; init; }
        public required string Working { get; set; }
        public byte[]? WrittenBytes { get; set; }
        public int HunksApplied { get; set; }
        public int TotalReplacements { get; set; }
    }

    private static async Task<object> EditFilesInternalAsync(
        IReadOnlyList<FileEditSpec> fileSpecs,
        bool multiFileMode,
        string? verifyCmd,
        string? cwd,
        ProcessJobManager jobManager,
        bool verifyCmdApproved,
        int verifyTimeoutMs)
    {
        if (fileSpecs is null || fileSpecs.Count == 0)
        {
            throw new ArgumentException("files 不能为空");
        }

        // Pre-validate mutation permissions and non-empty hunks for ALL files before touching disk
        var normalizedSpecs = new List<(string FullPath, List<FileEditHunk> Edits, int FileIndex)>(fileSpecs.Count);
        for (int fileIdx = 0; fileIdx < fileSpecs.Count; fileIdx++)
        {
            FileEditSpec spec = fileSpecs[fileIdx];
            if (string.IsNullOrWhiteSpace(spec.Path))
            {
                throw new ArgumentException(multiFileMode ? $"files[{fileIdx}].path 不能为空" : "path 不能为空");
            }

            var check = SafetyGuard.CheckFileMutation(spec.Path, "edit");
            if (!check.Allowed)
            {
                throw new UnauthorizedAccessException($"[{check.Code}] {check.Reason} 建议：{check.Alternative}");
            }

            if (spec.Edits is null || spec.Edits.Count == 0)
            {
                throw new ArgumentException(multiFileMode ? $"files[{fileIdx}].edits 不能为空（file={spec.Path}）" : "edits 不能为空");
            }

            string fullPath = Path.GetFullPath(spec.Path);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    multiFileMode ? $"files[{fileIdx}] 文件不存在: {fullPath}" : $"文件不存在: {fullPath}");
            }

            normalizedSpecs.Add((fullPath, spec.Edits, fileIdx));
        }

        // Validate verifyCmd BEFORE mutating any file on disk (both blocklist and high-risk gate)
        if (!string.IsNullOrWhiteSpace(verifyCmd))
        {
            var cmdCheck = SafetyGuard.CheckCommand(verifyCmd);
            if (!cmdCheck.Allowed)
            {
                throw new UnauthorizedAccessException($"[{cmdCheck.Code}] {cmdCheck.Reason} 建议：{cmdCheck.Alternative}");
            }
            if (!verifyCmdApproved)
            {
                var confirmCheck = SafetyGuard.CheckHighRiskConfirmation("run_cmd", verifyCmd, confirmToken: null);
                if (!confirmCheck.Allowed)
                {
                    throw new UnauthorizedAccessException($"[{confirmCheck.Code}] verifyCmd 不允许直接执行高危确认命令：{confirmCheck.Reason} 请改用 run_cmd 单独执行并确认。");
                }
            }
        }

        // Acquire per-file locks in deterministic sorted order to prevent deadlocks
        string[] lockOrder = normalizedSpecs
            .Select(s => s.FullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var acquiredLocks = new List<SemaphoreSlim>(lockOrder.Length);
        var preparedOrder = new List<PreparedFileState>(lockOrder.Length);
        var preparedMap = new Dictionary<string, PreparedFileState>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (string p in lockOrder)
            {
                SemaphoreSlim fileLock = GetFileLock(p);
                await fileLock.WaitAsync().ConfigureAwait(false);
                acquiredLocks.Add(fileLock);
            }

            // Phase 1: Read and apply/validate ALL files and hunks strictly in memory
            foreach (var (fullPath, edits, fileIdx) in normalizedSpecs)
            {
                if (!preparedMap.TryGetValue(fullPath, out PreparedFileState? state))
                {
                    if (!File.Exists(fullPath))
                    {
                        throw new FileNotFoundException(
                            multiFileMode ? $"files[{fileIdx}] 文件不存在: {fullPath}" : $"文件不存在: {fullPath}");
                    }

                    var (origBytes, rawText, encName, writeEncoding) = ReadTextSmartWithEncodingAndBytes(fullPath);
                    VerifySessionOptimisticLock(fullPath, origBytes);
                    state = new PreparedFileState
                    {
                        FullPath = fullPath,
                        OriginalBytes = origBytes,
                        EncodingName = encName,
                        WriteEncoding = writeEncoding,
                        UseCrlf = rawText.Contains("\r\n", StringComparison.Ordinal),
                        Working = rawText.Replace("\r\n", "\n"),
                    };
                    preparedMap[fullPath] = state;
                    preparedOrder.Add(state);
                }

                for (int i = 0; i < edits.Count; i++)
                {
                    var hunk = edits[i];
                    if (string.IsNullOrEmpty(hunk.OldText))
                    {
                        throw new ArgumentException(
                            multiFileMode
                                ? $"files[{fileIdx}] ({fullPath}) edits[{i}].oldText 不能为空"
                                : $"edits[{i}].oldText 不能为空");
                    }

                    string normOld = hunk.OldText.Replace("\r\n", "\n");
                    string normNew = (hunk.NewText ?? string.Empty).Replace("\r\n", "\n");
                    int found = CountOccurrences(state.Working, normOld);
                    if (found != hunk.ExpectedOccurrences)
                    {
                        string hint = BuildMismatchContextHint(state.Working, normOld, found);
                        string msg = multiFileMode
                            ? $"files[{fileIdx}] ({fullPath}) edits[{i}] 匹配次数不符: 期望 {hunk.ExpectedOccurrences} 次，实际找到 {found} 次。所有文件均未被修改。{hint}"
                            : $"edits[{i}] 匹配次数不符: 期望 {hunk.ExpectedOccurrences} 次，实际找到 {found} 次。文件未被修改。{hint}";
                        throw new InvalidOperationException(msg);
                    }

                    state.Working = state.Working.Replace(normOld, normNew, StringComparison.Ordinal);
                    state.HunksApplied++;
                    state.TotalReplacements += found;
                }
            }

            // Phase 2: All validations passed — write all prepared files via temp file + atomic move
            var writtenStates = new List<PreparedFileState>(preparedOrder.Count);
            try
            {
                foreach (PreparedFileState state in preparedOrder)
                {
                    string finalContent = state.UseCrlf ? state.Working.Replace("\n", "\r\n") : state.Working;
                    byte[] finalBytes = EncodeWithPreamble(finalContent, state.WriteEncoding);
                    string tmpPath = state.FullPath + $".tmp.{Guid.NewGuid():N}";
                    try
                    {
                        File.WriteAllBytes(tmpPath, finalBytes);
                        MoveOverwriteWithRetry(tmpPath, state.FullPath);
                        state.WrittenBytes = finalBytes;
                        writtenStates.Add(state);
                    }
                    catch
                    {
                        try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                        throw;
                    }
                }
            }
            catch
            {
                // Best-effort rollback if a mid-batch disk write failed
                foreach (PreparedFileState written in writtenStates)
                {
                    string rollbackTmp = written.FullPath + $".rollback.{Guid.NewGuid():N}";
                    try
                    {
                        File.WriteAllBytes(rollbackTmp, written.OriginalBytes);
                        MoveOverwriteWithRetry(rollbackTmp, written.FullPath);
                    }
                    catch
                    {
                        try { if (File.Exists(rollbackTmp)) File.Delete(rollbackTmp); } catch { }
                    }
                }
                throw;
            }

            if (GetActiveSessionId() is not null)
            {
                foreach (PreparedFileState written in writtenStates)
                {
                    if (written.WrittenBytes is not null)
                    {
                        RecordSessionReadHashFromBytes(written.FullPath, written.WrittenBytes);
                    }
                }
            }
        }
        finally
        {
            for (int i = acquiredLocks.Count - 1; i >= 0; i--)
            {
                acquiredLocks[i].Release();
            }
        }

        CommandRunResult? verifyResult = null;
        string? verifyJobId = null;
        string? verifyStatus = null;
        if (!string.IsNullOrWhiteSpace(verifyCmd))
        {
            string firstFullPath = normalizedSpecs[0].FullPath;
            string verifyCwd = string.IsNullOrWhiteSpace(cwd)
                ? (Path.GetDirectoryName(firstFullPath) ?? Environment.CurrentDirectory)
                : cwd;
            int effectiveTimeout = verifyTimeoutMs > 0 ? verifyTimeoutMs : DefaultVerifyTimeoutMs;
            verifyResult = await jobManager.RunAsync(verifyCmd, shell: "bash", cwd: verifyCwd, timeoutMs: effectiveTimeout, sessionId: GetActiveSessionId()).ConfigureAwait(false);
            if (string.Equals(verifyResult.Status, "running", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(verifyResult.JobId))
            {
                verifyJobId = verifyResult.JobId;
                verifyStatus = "running";
            }
            else
            {
                verifyStatus = verifyResult.Status;
            }
        }

        if (!multiFileMode)
        {
            PreparedFileState single = preparedOrder[0];
            return new
            {
                path = single.FullPath,
                encoding = single.EncodingName,
                hunksApplied = single.HunksApplied,
                totalReplacements = single.TotalReplacements,
                verifyResult,
                verifyJobId,
                verifyStatus,
            };
        }

        return new
        {
            filesModified = preparedOrder.Count,
            totalHunksApplied = preparedOrder.Sum(s => s.HunksApplied),
            totalReplacements = preparedOrder.Sum(s => s.TotalReplacements),
            files = preparedOrder.Select(s => new
            {
                path = s.FullPath,
                encoding = s.EncodingName,
                hunksApplied = s.HunksApplied,
                totalReplacements = s.TotalReplacements,
            }).ToArray(),
            verifyResult,
            verifyJobId,
            verifyStatus,
        };
    }

    public static object ListDir(string path, int depth = 2, bool includeIgnored = false, int maxEntries = 200, EndpointGroupConfig? group = null)
    {
        string fullPath = Path.GetFullPath(path);
        var rootCheck = EgressDlp.CheckReadPath(fullPath, group);
        if (!rootCheck.Allowed)
        {
            throw new UnauthorizedAccessException($"[{rootCheck.Code}] {rootCheck.Reason}");
        }
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"目录不存在: {fullPath}");
        }

        int maxDepth = Math.Clamp(depth, 1, 6);
        int cap = Math.Clamp(maxEntries, 20, 1000);
        var entries = new List<string>();
        bool truncated = false;

        void Walk(string currentDir, string relPrefix, int currentDepth)
        {
            if (entries.Count >= cap)
            {
                truncated = true;
                return;
            }

            IEnumerable<string> dirs;
            IEnumerable<string> files;
            try
            {
                dirs = Directory.EnumerateDirectories(currentDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase);
                files = Directory.EnumerateFiles(currentDir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                entries.Add($"[DENIED] {relPrefix}");
                return;
            }

            foreach (string d in dirs)
            {
                if (entries.Count >= cap) { truncated = true; return; }
                string name = Path.GetFileName(d);
                if (!includeIgnored && DefaultIgnoredDirs.Contains(name)) continue;
                if (!EgressDlp.CheckReadPath(d, group).Allowed) continue;

                string rel = string.IsNullOrEmpty(relPrefix) ? name : $"{relPrefix}/{name}";
                entries.Add($"[DIR]  {rel}");
                if (currentDepth < maxDepth)
                {
                    Walk(d, rel, currentDepth + 1);
                }
            }

            foreach (string f in files)
            {
                if (entries.Count >= cap) { truncated = true; return; }
                if (!EgressDlp.CheckReadPath(f, group).Allowed) continue;
                string name = Path.GetFileName(f);
                string rel = string.IsNullOrEmpty(relPrefix) ? name : $"{relPrefix}/{name}";
                entries.Add($"[FILE] {rel}");
            }
        }

        Walk(fullPath, string.Empty, 1);

        return new
        {
            path = fullPath,
            depth = maxDepth,
            count = entries.Count,
            truncated,
            entries,
        };
    }

    public static object FsOps(string action, string path, string? destination = null, bool recursive = false)
    {
        string op = (action ?? string.Empty).Trim().ToLowerInvariant();
        string fullPath = Path.GetFullPath(path);

        if (op == "stat")
        {
            if (File.Exists(fullPath))
            {
                var fi = new FileInfo(fullPath);
                return new
                {
                    exists = true,
                    type = "file",
                    path = fullPath,
                    sizeBytes = fi.Length,
                    lastWriteUtc = fi.LastWriteTimeUtc.ToString("O"),
                };
            }
            if (Directory.Exists(fullPath))
            {
                var di = new DirectoryInfo(fullPath);
                return new
                {
                    exists = true,
                    type = "directory",
                    path = fullPath,
                    lastWriteUtc = di.LastWriteTimeUtc.ToString("O"),
                };
            }
            return new { exists = false, path = fullPath };
        }

        var check = SafetyGuard.CheckFileMutation(fullPath, op);
        if (!check.Allowed)
        {
            throw new UnauthorizedAccessException($"[{check.Code}] {check.Reason} 建议：{check.Alternative}");
        }

        switch (op)
        {
            case "mkdir":
                Directory.CreateDirectory(fullPath);
                return new { action = op, path = fullPath, ok = true };

            case "move":
                if (string.IsNullOrWhiteSpace(destination))
                {
                    throw new ArgumentException("move 操作需要 destination 参数");
                }
                var dstCheck = SafetyGuard.CheckFileMutation(destination, "move-dest");
                if (!dstCheck.Allowed)
                {
                    throw new UnauthorizedAccessException($"[{dstCheck.Code}] {dstCheck.Reason}");
                }
                string dstFull = Path.GetFullPath(destination);
                string? dstParent = Path.GetDirectoryName(dstFull);
                if (!string.IsNullOrWhiteSpace(dstParent)) Directory.CreateDirectory(dstParent);

                if (File.Exists(fullPath)) File.Move(fullPath, dstFull, overwrite: true);
                else if (Directory.Exists(fullPath)) Directory.Move(fullPath, dstFull);
                else throw new FileNotFoundException($"源路径不存在: {fullPath}");
                return new { action = op, source = fullPath, destination = dstFull, ok = true };

            case "delete":
                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                    return new { action = op, path = fullPath, type = "file", ok = true };
                }
                if (Directory.Exists(fullPath))
                {
                    Directory.Delete(fullPath, recursive);
                    return new { action = op, path = fullPath, type = "directory", recursive, ok = true };
                }
                return new { action = op, path = fullPath, ok = false, note = "路径不存在" };

            default:
                throw new ArgumentException($"不支持的 fs_ops action: {action}（允许: stat | mkdir | move | delete）");
        }
    }

    public static (string Text, string EncodingName) ReadTextSmart(string fullPath)
    {
        var (text, encodingName, _) = ReadTextSmartWithEncoding(fullPath);
        return (text, encodingName);
    }

    private static byte[] ReadAllBytesSharedWithRetry(string fullPath)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
                using var ms = new MemoryStream(fs.CanSeek && fs.Length <= int.MaxValue ? (int)fs.Length : 4096);
                fs.CopyTo(ms);
                return ms.ToArray();
            }
            catch (Exception ex) when (attempt < 8 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(Math.Min(120, 5 * (1 << Math.Min(attempt, 4))));
            }
        }
    }

    private static void MoveOverwriteWithRetry(string tmpPath, string fullPath)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(tmpPath, fullPath, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < 8 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(Math.Min(120, 5 * (1 << Math.Min(attempt, 4))));
            }
        }
    }

    private static (Encoding ReadEncoding, string EncodingName, int BomBytes) DetectEncodingFromSample(byte[] sample, int sampleLen)
    {
        if (sampleLen >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF)
            return (Encoding.UTF8, "utf-8-bom", 3);
        if (sampleLen >= 2 && sample[0] == 0xFF && sample[1] == 0xFE)
            return (Encoding.Unicode, "utf-16le", 2);
        if (sampleLen >= 2 && sample[0] == 0xFE && sample[1] == 0xFF)
            return (Encoding.BigEndianUnicode, "utf-16be", 2);

        int hLen = Math.Min(sampleLen, 512);
        int oddNulls = 0, evenNulls = 0;
        for (int i = 0; i < hLen; i++)
        {
            if (sample[i] == 0)
            {
                if ((i & 1) == 1) oddNulls++;
                else evenNulls++;
            }
        }
        if (hLen >= 8 && oddNulls > hLen / 4 && evenNulls < hLen / 16)
            return (Encoding.Unicode, "utf-16le-heuristic", 0);

        // Validate UTF-8 on sample (trimming up to 3 trailing bytes in case sample cut mid-character)
        int utf8CheckLen = sampleLen;
        int backtrack = 0;
        while (utf8CheckLen > 0 && backtrack < 3 && (sample[utf8CheckLen - 1] & 0xC0) == 0x80)
        {
            utf8CheckLen--;
            backtrack++;
        }
        if (utf8CheckLen > 0 && (sample[utf8CheckLen - 1] & 0x80) != 0 && sampleLen - utf8CheckLen < 4)
        {
            utf8CheckLen--;
        }
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            _ = strictUtf8.GetString(sample, 0, Math.Max(0, utf8CheckLen));
            return (Encoding.UTF8, "utf-8", 0);
        }
        catch (DecoderFallbackException)
        {
            bool isTruncatedSample = sampleLen == sample.Length;
            var (cpEnc, label) = ResolveLegacyFallbackEncoding(sample.AsSpan(0, sampleLen), isTruncatedSample);
            return (cpEnc, label, 0);
        }
    }

    private static (Encoding Encoding, string Label) ResolveLegacyFallbackEncoding(ReadOnlySpan<byte> sample, bool isTruncatedSample = false)
    {
        int acp = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
        int targetCp = acp is > 0 and not 65001 ? acp : 936;
        if (targetCp != 936 && LooksLikeGbk(sample, isTruncatedSample))
        {
            targetCp = 936;
        }
        try
        {
            Encoding cpEnc = Encoding.GetEncoding(targetCp);
            return (cpEnc, targetCp == 936 ? "gbk" : $"cp{targetCp}");
        }
        catch
        {
            return (Encoding.Latin1, "latin1");
        }
    }

    /// <summary>
    /// Heuristic check for GBK/GB18030 double-byte sequences on non-zh-CN systems (e.g. en-US CP1252 or Linux/macOS)
    /// after strict UTF-8 decoding has already failed.
    /// </summary>
    internal static bool LooksLikeGbk(ReadOnlySpan<byte> bytes, bool isTruncatedSample = false)
    {
        int validPairs = 0;
        int commonCjkPairs = 0;
        int invalidHighBytes = 0;

        for (int i = 0; i < bytes.Length; i++)
        {
            byte b1 = bytes[i];
            if (b1 < 0x80) continue;

            if (b1 is >= 0x81 and <= 0xFE)
            {
                if (i + 1 >= bytes.Length)
                {
                    if (isTruncatedSample) break;
                    invalidHighBytes++;
                    break;
                }
                byte b2 = bytes[i + 1];
                if (b2 is >= 0x40 and <= 0xFE && b2 != 0x7F)
                {
                    validPairs++;
                    if (b1 is >= 0xA1 and <= 0xF7 && b2 is >= 0xA1 and <= 0xFE)
                    {
                        commonCjkPairs++;
                    }
                    i++;
                    continue;
                }
            }
            invalidHighBytes++;
        }

        return validPairs >= 2 && commonCjkPairs >= 1 && invalidHighBytes == 0;
    }

    private static object ReadFileStreaming(string fullPath, int offset, int length, bool lineNumbers)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 131072, FileOptions.SequentialScan);
                byte[] sample = new byte[Math.Min(65536, (int)Math.Min(fs.Length, 65536))];
                int sampleRead = fs.Read(sample, 0, sample.Length);
                var (readEnc, encodingName, bomBytes) = DetectEncodingFromSample(sample, sampleRead);

                fs.Position = bomBytes;
                using var reader = new StreamReader(fs, readEnc, detectEncodingFromByteOrderMarks: false, bufferSize: 131072, leaveOpen: true);

                var collected = new List<string>();
                int totalLines = 0;
                int startIdx;

                if (offset < 0)
                {
                    int keep = Math.Clamp(Math.Abs(offset), 1, 2000);
                    var ring = new Queue<string>(keep);
                    string? line;
                    while ((line = reader.ReadLine()) is not null)
                    {
                        totalLines++;
                        if (ring.Count == keep) ring.Dequeue();
                        ring.Enqueue(line);
                    }
                    collected.AddRange(ring);
                    startIdx = Math.Max(0, totalLines - collected.Count);
                }
                else
                {
                    startIdx = Math.Max(0, offset);
                    int maxLen = Math.Clamp(length, 1, 2000);
                    string? line;
                    while ((line = reader.ReadLine()) is not null)
                    {
                        if (totalLines >= startIdx && collected.Count < maxLen)
                        {
                            collected.Add(line);
                        }
                        totalLines++;
                    }
                    if (startIdx > totalLines) startIdx = totalLines;
                }

                var sb = new StringBuilder();
                for (int i = 0; i < collected.Count; i++)
                {
                    int lineNum = startIdx + i + 1;
                    if (lineNumbers)
                        sb.Append($"{lineNum,4} | {collected[i]}\n");
                    else
                        sb.Append(collected[i]).Append('\n');
                }

                var (content, truncated) = ProcessJobManager.TruncateOutput(sb.ToString().TrimEnd('\n'), 20_000);
                if (GetActiveSessionId() is not null)
                {
                    fs.Position = 0;
                    RecordSessionReadHash(fullPath, Convert.ToHexString(SafeSha256.HashData(fs)));
                }
                return new
                {
                    path = fullPath,
                    encoding = encodingName,
                    totalLines,
                    startLine = collected.Count > 0 ? startIdx + 1 : 0,
                    endLine = collected.Count > 0 ? startIdx + collected.Count : 0,
                    remainingLines = Math.Max(0, totalLines - (startIdx + collected.Count)),
                    truncated,
                    content,
                };
            }
            catch (Exception ex) when (attempt < 8 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(Math.Min(120, 5 * (1 << Math.Min(attempt, 4))));
            }
        }
    }

    private static (string Text, string EncodingName, Encoding WriteEncoding) ReadTextSmartWithEncoding(string fullPath)
    {
        var (_, text, encodingName, writeEncoding) = ReadTextSmartWithEncodingAndBytes(fullPath);
        return (text, encodingName, writeEncoding);
    }

    private static (byte[] RawBytes, string Text, string EncodingName, Encoding WriteEncoding) ReadTextSmartWithEncodingAndBytes(string fullPath)
    {
        byte[] bytes = ReadAllBytesSharedWithRetry(fullPath);
        if (bytes.Length == 0) return (bytes, string.Empty, "utf-8", Utf8NoBom);

        // BOM detection
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return (bytes, Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), "utf-8-bom", Utf8WithBom);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return (bytes, Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), "utf-16le", Utf16LeWithBom);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return (bytes, Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), "utf-16be", Utf16BeWithBom);

        // Heuristic for BOM-less UTF-16LE (common in Windows PowerShell logs)
        int sampleLen = Math.Min(bytes.Length, 512);
        int oddNulls = 0;
        int evenNulls = 0;
        for (int i = 0; i < sampleLen; i++)
        {
            if (bytes[i] == 0)
            {
                if ((i & 1) == 1) oddNulls++;
                else evenNulls++;
            }
        }
        if (sampleLen >= 8 && oddNulls > sampleLen / 4 && evenNulls < sampleLen / 16)
        {
            return (bytes, Encoding.Unicode.GetString(bytes), "utf-16le-heuristic", Utf16LeNoBom);
        }

        // Strict UTF-8 check
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return (bytes, strictUtf8.GetString(bytes), "utf-8", Utf8NoBom);
        }
        catch (DecoderFallbackException)
        {
            var (cpEnc, encLabel) = ResolveLegacyFallbackEncoding(
                bytes.AsSpan(0, Math.Min(bytes.Length, 8192)),
                isTruncatedSample: bytes.Length > 8192);
            return (bytes, cpEnc.GetString(bytes), encLabel, cpEnc);
        }
    }

    private static int CountOccurrences(string source, string value)
    {
        int count = 0;
        int idx = 0;
        while ((idx = source.IndexOf(value, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += value.Length;
        }
        return count;
    }

    private static readonly HashSet<string> KeywordStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "public", "private", "protected", "internal", "static", "readonly", "sealed", "abstract",
        "class", "struct", "record", "interface", "enum", "void", "string", "bool", "double",
        "decimal", "object", "const", "function", "return", "async", "await", "task", "import",
        "export", "from", "using", "namespace", "null", "true", "false", "else", "foreach",
        "while", "catch", "finally", "throw", "override", "virtual", "this", "base", "self",
        "none", "with", "except", "pass", "yield", "break", "continue", "switch", "case", "default",
    };

    internal static string BuildMismatchContextHint(string working, string normOld, int found)
    {
        string[] fileLines = working.Split('\n');
        if (fileLines.Length == 0) return string.Empty;

        // If matched multiple times, report exact 1-based line numbers of occurrences
        if (found > 1)
        {
            var matchLines = new List<int>();
            int idx = 0;
            while (matchLines.Count < 8 && (idx = working.IndexOf(normOld, idx, StringComparison.Ordinal)) >= 0)
            {
                int lineNo = 1;
                for (int c = 0; c < idx; c++)
                {
                    if (working[c] == '\n') lineNo++;
                }
                matchLines.Add(lineNo);
                idx += normOld.Length;
            }
            return matchLines.Count > 0
                ? $" 命中行号: [{string.Join(", ", matchLines)}]。请扩大 oldText 上下文或显式指定 expectedOccurrences。"
                : string.Empty;
        }

        // If 0 matches, find the closest anchor line from oldText and return up to 15 numbered lines
        string? anchor = normOld
            .Split('\n')
            .Select(l => l.Trim())
            .OrderByDescending(l => l.Length)
            .FirstOrDefault(l => l.Length >= 4);

        if (string.IsNullOrEmpty(anchor)) return string.Empty;

        int bestIdx = -1;
        for (int i = 0; i < fileLines.Length; i++)
        {
            if (fileLines[i].Contains(anchor, StringComparison.OrdinalIgnoreCase))
            {
                bestIdx = i;
                break;
            }
        }

        if (bestIdx < 0)
        {
            string[] tokens = anchor.Split([' ', '\t', '(', ')', '{', '}', ';', '.', ',', '"', '\'', ':', '[', ']', '<', '>', '='], StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 4 && !KeywordStopWords.Contains(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (tokens.Length >= 2)
            {
                int bestScore = 0;
                for (int i = 0; i < fileLines.Length; i++)
                {
                    int score = 0;
                    foreach (string tok in tokens)
                    {
                        if (fileLines[i].Contains(tok, StringComparison.OrdinalIgnoreCase)) score++;
                    }
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestIdx = i;
                    }
                }
                // Strict high-signal threshold: >= 60% overlap and at least 2 non-keyword identifiers
                if (bestScore < 2 || (double)bestScore / tokens.Length < 0.6)
                {
                    bestIdx = -1;
                }
            }
        }

        if (bestIdx < 0) return string.Empty;

        int start = Math.Max(0, bestIdx - 6);
        int end = Math.Min(fileLines.Length - 1, start + 14);
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine($"最接近位置参考（L{start + 1}-L{end + 1}）：");
        int charBudget = 1400;
        for (int i = start; i <= end; i++)
        {
            string line = fileLines[i].Length > 180 ? fileLines[i][..180] + "…" : fileLines[i];
            string entry = $"{i + 1,5} | {line}\n";
            if (sb.Length + entry.Length > charBudget) break;
            sb.Append(entry);
        }
        return sb.ToString().TrimEnd();
    }

    public static List<FileEditSpec> ParseFileEdits(JsonObject args)
    {
        if (args["files"] is not JsonArray filesArr)
        {
            throw new ArgumentException("缺少 files 数组参数");
        }
        if (filesArr.Count == 0)
        {
            throw new ArgumentException("files 不能为空");
        }

        var specs = new List<FileEditSpec>(filesArr.Count);
        for (int i = 0; i < filesArr.Count; i++)
        {
            if (filesArr[i] is not JsonObject obj)
            {
                throw new ArgumentException($"files[{i}] 必须是 JSON 对象");
            }
            string filePath = obj["path"]?.GetValue<string>() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException($"files[{i}].path 不能为空");
            }
            List<FileEditHunk> fileEdits = ParseEdits(obj);
            if (fileEdits.Count == 0)
            {
                throw new ArgumentException($"files[{i}].edits 不能为空（file={filePath}）");
            }
            specs.Add(new FileEditSpec(filePath, fileEdits));
        }

        return specs;
    }

    public static List<FileEditHunk> ParseEdits(JsonObject args)
    {
        var list = new List<FileEditHunk>();
        if (args["edits"] is JsonArray arr && arr.Count > 0)
        {
            foreach (var item in arr)
            {
                if (item is not JsonObject obj) continue;
                string oldText = obj["oldText"]?.GetValue<string>() ?? obj["old_text"]?.GetValue<string>() ?? string.Empty;
                string newText = obj["newText"]?.GetValue<string>() ?? obj["new_text"]?.GetValue<string>() ?? string.Empty;
                int expected = obj["expectedOccurrences"]?.GetValue<int>() ?? obj["expected_occurrences"]?.GetValue<int>() ?? 1;
                list.Add(new FileEditHunk(oldText, newText, Math.Max(1, expected)));
            }
        }
        else if (args["oldText"] is not null || args["old_text"] is not null)
        {
            string oldText = args["oldText"]?.GetValue<string>() ?? args["old_text"]?.GetValue<string>() ?? string.Empty;
            string newText = args["newText"]?.GetValue<string>() ?? args["new_text"]?.GetValue<string>() ?? string.Empty;
            int expected = args["expectedOccurrences"]?.GetValue<int>() ?? args["expected_occurrences"]?.GetValue<int>() ?? 1;
            list.Add(new FileEditHunk(oldText, newText, Math.Max(1, expected)));
        }
        return list;
    }
}
