using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace ComputerMcp.Core;

public enum JobStatus
{
    Running,
    Completed,
    Failed,
    Killed,
}

public sealed record CallerAttribution(
    string? CallerClient = null,
    string? EndpointGroup = null,
    string? ToolName = null,
    string? WorkerChannel = null,
    string? WorkerTier = null,
    string? BindingAlias = null,
    string? TaskPreview = null);

public sealed record JobCompletionInfo(
    string JobId,
    string Label,
    string WorkingDirectory,
    JobStatus Status,
    int? ExitCode,
    TimeSpan Elapsed,
    string StdoutTail,
    string StderrTail,
    bool IsBackground,
    CallerAttribution? Attribution = null);

public sealed record CommandRunResult(
    string Status,
    int? ExitCode,
    string Stdout,
    string Stderr,
    long DurationMs,
    bool Truncated,
    string? JobId = null,
    string? ShellUsed = null);

public sealed record JobBackgroundCompletion(
    string JobId,
    JobStatus Status,
    int? ExitCode,
    string Stdout,
    string Stderr);

public sealed record ManagedJobStatusSnapshot(
    string JobId,
    string Label,
    string Cwd,
    string Status,
    int? ExitCode,
    string StartedAt,
    string? EndedAt,
    long ElapsedMs,
    string StdoutTail,
    string StderrTail,
    object? Binding = null);

public sealed class ManagedJob
{
    private readonly object _bufLock = new();
    private readonly StringBuilder _stdout = new();
    private readonly StringBuilder _stderr = new();
    private readonly TaskCompletionSource _finalizerDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Action<JobBackgroundCompletion>? _finalizer;
    private object? _bindingSummary;
    private int _isBackground;
    private int _exitObserved;
    private int _completionFired;
    private int _finalizerExecuted;

    public required string JobId { get; init; }
    public required string Label { get; init; }
    public required string WorkingDirectory { get; init; }
    public required Process Process { get; init; }
    public string SessionId { get; init; } = "*";
    public CallerAttribution? Attribution { get; init; }
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAt { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Running;
    public int? ExitCode { get; set; }
    internal Task? OutputDrainTask { get; set; }

    public object? BindingSummary
    {
        get => Volatile.Read(ref _bindingSummary);
        set => Volatile.Write(ref _bindingSummary, value);
    }

    public bool IsBackground => Volatile.Read(ref _isBackground) == 1;
    internal bool HasFinalizer => Volatile.Read(ref _finalizer) is not null;
    internal bool MarkBackground()
    {
        Volatile.Write(ref _isBackground, 1);
        return Volatile.Read(ref _exitObserved) == 1;
    }
    internal void MarkExitObserved() => Volatile.Write(ref _exitObserved, 1);
    internal bool TryClaimCompletionEvent() => Interlocked.CompareExchange(ref _completionFired, 1, 0) == 0;

    internal bool TryRegisterFinalizer(Action<JobBackgroundCompletion> finalizer)
    {
        Volatile.Write(ref _finalizer, finalizer);
        return Volatile.Read(ref _exitObserved) == 1;
    }

    internal void ExecuteFinalizerOnce()
    {
        Action<JobBackgroundCompletion>? fn = Volatile.Read(ref _finalizer);
        if (fn is null)
        {
            return;
        }
        if (Interlocked.Exchange(ref _finalizerExecuted, 1) != 0)
        {
            return;
        }

        try
        {
            var (stdout, stderr) = SnapshotOutput();
            fn(new JobBackgroundCompletion(JobId, Status, ExitCode, stdout, stderr));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ProcessJobManager] Job finalizer failed for {JobId}: {ex.Message}");
        }
        finally
        {
            _finalizerDone.TrySetResult();
        }
    }

    internal void WaitForFinalizerIfNeeded(int timeoutMs = 2000)
    {
        if (Status == JobStatus.Running || !HasFinalizer || _finalizerDone.Task.IsCompleted)
        {
            return;
        }
        try
        {
            _finalizerDone.Task.Wait(timeoutMs);
        }
        catch
        {
            // Best-effort wait; never block status queries indefinitely
        }
    }

    public void AppendStdout(string? line)
    {
        if (line is null) return;
        lock (_bufLock)
        {
            if (_stdout.Length < 512 * 1024) _stdout.AppendLine(line);
        }
    }

    public void AppendStderr(string? line)
    {
        if (line is null) return;
        lock (_bufLock)
        {
            if (_stderr.Length < 256 * 1024) _stderr.AppendLine(line);
        }
    }

    public (string Stdout, string Stderr) SnapshotOutput()
    {
        lock (_bufLock)
        {
            return (_stdout.ToString(), _stderr.ToString());
        }
    }
}

public sealed class ProcessJobManager
{
    public const int DefaultTimeoutMs = 15_000;
    public const int DefaultMaxOutputChars = 16_000;

    private readonly ConcurrentDictionary<string, ManagedJob> _jobs = new(StringComparer.Ordinal);
    private int _seq;

    public event Action<JobCompletionInfo>? OnJobCompleted;

    public static string? ResolveGitBashPath()
    {
        string? envPath = Environment.GetEnvironmentVariable("COMPUTER_MCP_BASH_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath)) return envPath;

        if (!OperatingSystem.IsWindows())
        {
            string? bashOnPath = FindOnPath("bash");
            if (!string.IsNullOrWhiteSpace(bashOnPath)) return bashOnPath;

            string[] unixCandidates =
            [
                "/bin/bash",
                "/usr/bin/bash",
                "/usr/local/bin/bash",
                "/opt/homebrew/bin/bash",
                "/data/data/com.termux/files/usr/bin/bash",
            ];
            foreach (string c in unixCandidates)
            {
                if (File.Exists(c)) return c;
            }
            return null;
        }

        // Discover bash.exe relative to git.exe in PATH (works for Scoop, Git for Windows, portable installs)
        string? gitExe = FindOnPath("git.exe");
        if (!string.IsNullOrWhiteSpace(gitExe))
        {
            string? gitDir = Path.GetDirectoryName(gitExe);
            if (!string.IsNullOrWhiteSpace(gitDir))
            {
                string[] candidates =
                [
                    Path.Combine(gitDir, "bash.exe"),
                    Path.GetFullPath(Path.Combine(gitDir, "..", "bin", "bash.exe")),
                    Path.GetFullPath(Path.Combine(gitDir, "..", "usr", "bin", "bash.exe")),
                    Path.GetFullPath(Path.Combine(gitDir, "..", "..", "bin", "bash.exe")),
                    Path.GetFullPath(Path.Combine(gitDir, "..", "..", "usr", "bin", "bash.exe")),
                ];
                foreach (string c in candidates)
                {
                    if (File.Exists(c)) return c;
                }
            }
        }

        string programFilesBash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
        if (File.Exists(programFilesBash)) return programFilesBash;

        return null;
    }

    public static string? ResolvePosixShellPath()
    {
        if (OperatingSystem.IsWindows()) return ResolveGitBashPath();

        string? shOnPath = FindOnPath("sh");
        if (!string.IsNullOrWhiteSpace(shOnPath)) return shOnPath;

        string[] candidates =
        [
            "/bin/sh",
            "/usr/bin/sh",
            "/system/bin/sh",
            "/data/data/com.termux/files/usr/bin/sh",
        ];
        foreach (string c in candidates)
        {
            if (File.Exists(c)) return c;
        }
        return null;
    }

    public static string? ResolveZshPath()
    {
        if (OperatingSystem.IsWindows()) return null;

        string? zshOnPath = FindOnPath("zsh");
        if (!string.IsNullOrWhiteSpace(zshOnPath)) return zshOnPath;

        string[] candidates = ["/bin/zsh", "/usr/bin/zsh", "/usr/local/bin/zsh", "/opt/homebrew/bin/zsh"];
        foreach (string c in candidates)
        {
            if (File.Exists(c)) return c;
        }
        return null;
    }

    public static string? FindExecutableOnPath(params string[] baseNames)
    {
        foreach (string rawName in baseNames)
        {
            if (string.IsNullOrWhiteSpace(rawName)) continue;
            string name = rawName.Trim();

            if (OperatingSystem.IsWindows())
            {
                if (Path.HasExtension(name))
                {
                    string? exact = FindOnPath(name);
                    if (!string.IsNullOrWhiteSpace(exact)) return exact;
                }
                else
                {
                    string? found = FindOnPath(name + ".exe")
                        ?? FindOnPath(name + ".cmd")
                        ?? FindOnPath(name + ".bat")
                        ?? FindOnPath(name);
                    if (!string.IsNullOrWhiteSpace(found)) return found;
                }
            }
            else
            {
                string unixName = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(name)
                    : name;

                string? found = FindOnPath(unixName);
                if (!string.IsNullOrWhiteSpace(found)) return found;

                // Optional Termux toolchain fallback when running as Android root
                string termuxCandidate = "/data/data/com.termux/files/usr/bin/" + unixName;
                if (File.Exists(termuxCandidate)) return termuxCandidate;
            }
        }

        return null;
    }

    public static string? FindOnPath(string executableName)
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) return null;

        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                string candidate = Path.Combine(dir, executableName);
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // Ignore invalid PATH segments
            }
        }

        return null;
    }

    public async Task<CommandRunResult> RunAsync(
        string command,
        string shell = "bash",
        string? cwd = null,
        int timeoutMs = DefaultTimeoutMs,
        bool background = false,
        Dictionary<string, string>? extraEnv = null,
        string? label = null,
        CallerAttribution? attribution = null,
        string? sessionId = null)
    {
        string workDir = string.IsNullOrWhiteSpace(cwd) ? Environment.CurrentDirectory : Path.GetFullPath(cwd);
        if (!Directory.Exists(workDir))
        {
            throw new DirectoryNotFoundException($"工作目录不存在: {workDir}");
        }

        var (psi, resolvedShell) = BuildStartInfo(command, shell, workDir, extraEnv);
        var sw = Stopwatch.StartNew();

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        string jobId = $"job-{Interlocked.Increment(ref _seq)}-{Random.Shared.Next(1000, 9999)}";
        var job = new ManagedJob
        {
            JobId = jobId,
            Label = label ?? TruncateSingleLine(command, 80),
            WorkingDirectory = workDir,
            Process = proc,
            SessionId = string.IsNullOrWhiteSpace(sessionId) ? "*" : sessionId.Trim(),
            Attribution = attribution,
        };
        if (background)
        {
            job.MarkBackground();
        }

        var exitTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stdoutEof = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrEof = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        job.OutputDrainTask = Task.WhenAll(stdoutEof.Task, stderrEof.Task);
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) stdoutEof.TrySetResult();
            else job.AppendStdout(e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) stderrEof.TrySetResult();
            else job.AppendStderr(e.Data);
        };
        proc.Exited += (_, _) =>
        {
            job.EndedAt = DateTimeOffset.UtcNow;
            try { job.ExitCode = proc.ExitCode; } catch { job.ExitCode = -1; }
            if (job.Status == JobStatus.Running)
            {
                job.Status = job.ExitCode == 0 ? JobStatus.Completed : JobStatus.Failed;
            }
            job.MarkExitObserved();
            exitTcs.TrySetResult(job.ExitCode ?? -1);
            if (job.IsBackground)
            {
                ScheduleCompletionNotification(job, stdoutEof.Task, stderrEof.Task);
            }
        };

        if (!proc.Start())
        {
            throw new InvalidOperationException($"无法启动子进程 ({resolvedShell})");
        }

        _jobs[jobId] = job;
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        if (background)
        {
            Task bgCompleted = await Task.WhenAny(exitTcs.Task, Task.Delay(150));
            if (bgCompleted == exitTcs.Task)
            {
                try { await Task.WhenAny(Task.WhenAll(stdoutEof.Task, stderrEof.Task), Task.Delay(500)).ConfigureAwait(false); } catch { }
                sw.Stop();
                var (doneOut, doneErr) = job.SnapshotOutput();
                var (tDoneOut, truncDone1) = TruncateOutput(doneOut, DefaultMaxOutputChars);
                var (tDoneErr, truncDone2) = TruncateOutput(doneErr, DefaultMaxOutputChars / 2);
                string doneStatus = job.Status switch
                {
                    JobStatus.Completed => "completed",
                    JobStatus.Killed => "killed",
                    _ => "failed",
                };
                return new CommandRunResult(doneStatus, job.ExitCode, tDoneOut, tDoneErr, sw.ElapsedMilliseconds, truncDone1 || truncDone2, jobId, resolvedShell);
            }
            var (outSnap, errSnap) = job.SnapshotOutput();
            var (tOut, trunc1) = TruncateOutput(outSnap, DefaultMaxOutputChars);
            var (tErr, trunc2) = TruncateOutput(errSnap, DefaultMaxOutputChars / 2);
            return new CommandRunResult("running", null, tOut, tErr, sw.ElapsedMilliseconds, trunc1 || trunc2, jobId, resolvedShell);
        }

        int effectiveTimeout = Math.Clamp(timeoutMs, 1000, 300_000);
        Task completed = await Task.WhenAny(exitTcs.Task, Task.Delay(effectiveTimeout));

        if (completed != exitTcs.Task)
        {
            // Auto-transition to background job rather than killing or timing out the remote MCP call
            if (job.MarkBackground())
            {
                ScheduleCompletionNotification(job, stdoutEof.Task, stderrEof.Task);
            }
            var (outSnap, errSnap) = job.SnapshotOutput();
            var (tOut, trunc1) = TruncateOutput(outSnap, DefaultMaxOutputChars);
            var (tErr, trunc2) = TruncateOutput(errSnap, DefaultMaxOutputChars / 2);
            return new CommandRunResult("running", null, tOut, tErr, sw.ElapsedMilliseconds, trunc1 || trunc2, jobId, resolvedShell);
        }

        // Wait for async stdout/stderr EOF so fast-exiting commands never lose trailing output under load
        try { await Task.WhenAny(Task.WhenAll(stdoutEof.Task, stderrEof.Task), Task.Delay(1000)).ConfigureAwait(false); } catch { }
        try { proc.WaitForExit(500); } catch { }
        sw.Stop();

        var (stdout, stderr) = job.SnapshotOutput();
        var (finalOut, trOut) = TruncateOutput(stdout, DefaultMaxOutputChars);
        var (finalErr, trErr) = TruncateOutput(stderr, DefaultMaxOutputChars / 2);

        // Clean up finished synchronous job from active map after keeping recent history bounded
        PruneOldFinishedJobs();

        return new CommandRunResult(
            job.ExitCode == 0 ? "completed" : "failed",
            job.ExitCode,
            finalOut,
            finalErr,
            sw.ElapsedMilliseconds,
            trOut || trErr,
            null,
            resolvedShell);
    }

    private static void EnsureJobOwnership(ManagedJob job, string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }
        if (string.Equals(job.SessionId, "*", StringComparison.Ordinal))
        {
            return;
        }
        if (!string.Equals(job.SessionId, sessionId.Trim(), StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"[ERR_APPROVAL_MISMATCH] 任务 {job.JobId} 属于其他会话，当前会话无权访问。");
        }
    }

    public void SetJobBindingSummary(string jobId, object? bindingSummary)
    {
        if (_jobs.TryGetValue(jobId, out ManagedJob? job))
        {
            job.BindingSummary = bindingSummary;
        }
    }

    public void RegisterJobFinalizer(string jobId, Action<JobBackgroundCompletion> finalizer)
    {
        if (!_jobs.TryGetValue(jobId, out ManagedJob? job))
        {
            try
            {
                finalizer(new JobBackgroundCompletion(jobId, JobStatus.Failed, -1, string.Empty, string.Empty));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[ProcessJobManager] Immediate finalizer failed for missing job {jobId}: {ex.Message}");
            }
            return;
        }

        if (job.TryRegisterFinalizer(finalizer))
        {
            Task drain = job.OutputDrainTask ?? Task.CompletedTask;
            if (!drain.IsCompleted)
            {
                try { drain.Wait(1000); } catch { }
            }
            job.ExecuteFinalizerOnce();
        }
    }

    public bool TryGetJobStatusSnapshot(string jobId, int tailLines, out ManagedJobStatusSnapshot? snapshot, string? sessionId = null)
    {
        if (!_jobs.TryGetValue(jobId, out var job))
        {
            snapshot = null;
            return false;
        }

        EnsureJobOwnership(job, sessionId);
        job.WaitForFinalizerIfNeeded();
        var (stdout, stderr) = job.SnapshotOutput();
        snapshot = new ManagedJobStatusSnapshot(
            job.JobId,
            job.Label,
            job.WorkingDirectory,
            job.Status.ToString().ToLowerInvariant(),
            job.ExitCode,
            job.StartedAt.ToString("O"),
            job.EndedAt?.ToString("O"),
            (long)((job.EndedAt ?? DateTimeOffset.UtcNow) - job.StartedAt).TotalMilliseconds,
            TailLines(stdout, tailLines),
            TailLines(stderr, Math.Max(20, tailLines / 2)),
            job.BindingSummary);
        return true;
    }

    public object GetJobStatus(string jobId, int tailLines = 80, string? sessionId = null)
    {
        if (!TryGetJobStatusSnapshot(jobId, tailLines, out var snap, sessionId) || snap is null)
        {
            throw new KeyNotFoundException($"未找到后台任务: {jobId}");
        }

        return new
        {
            jobId = snap.JobId,
            label = snap.Label,
            cwd = snap.Cwd,
            status = snap.Status,
            exitCode = snap.ExitCode,
            startedAt = snap.StartedAt,
            endedAt = snap.EndedAt,
            elapsedMs = snap.ElapsedMs,
            binding = snap.Binding,
            stdoutTail = snap.StdoutTail,
            stderrTail = snap.StderrTail,
        };
    }

    public object KillJob(string jobId, string? sessionId = null)
    {
        if (!_jobs.TryGetValue(jobId, out var job))
        {
            throw new KeyNotFoundException($"未找到后台任务: {jobId}");
        }

        EnsureJobOwnership(job, sessionId);

        try
        {
            if (!job.Process.HasExited)
            {
                job.Process.Kill(entireProcessTree: true);
            }
            job.Status = JobStatus.Killed;
            job.EndedAt = DateTimeOffset.UtcNow;
            if (job.Process.HasExited)
            {
                job.MarkExitObserved();
                if (job.IsBackground)
                {
                    ScheduleCompletionNotification(job, job.OutputDrainTask ?? Task.CompletedTask, Task.CompletedTask);
                }
            }
            return new { jobId, killed = true };
        }
        catch (Exception ex)
        {
            return new { jobId, killed = false, error = ex.Message };
        }
    }

    public int KillAllActive(string reason = "paused")
    {
        int killedCount = 0;
        foreach (var job in _jobs.Values)
        {
            if (job.Status != JobStatus.Running) continue;
            try
            {
                if (!job.Process.HasExited)
                {
                    job.Process.Kill(entireProcessTree: true);
                }
                job.Status = JobStatus.Killed;
                job.EndedAt = DateTimeOffset.UtcNow;
                if (job.Process.HasExited)
                {
                    job.MarkExitObserved();
                    if (job.IsBackground)
                    {
                        ScheduleCompletionNotification(job, job.OutputDrainTask ?? Task.CompletedTask, Task.CompletedTask);
                    }
                }
                killedCount++;
            }
            catch
            {
                // Best-effort process tree termination
            }
        }
        return killedCount;
    }

    public object ListJobs(string? sessionId = null)
    {
        string? normSession = string.IsNullOrWhiteSpace(sessionId)
            ? null
            : sessionId.Trim();
        return new
        {
            jobs = _jobs.Values
                .Where(j => normSession is null
                    || string.Equals(j.SessionId, "*", StringComparison.Ordinal)
                    || string.Equals(j.SessionId, normSession, StringComparison.Ordinal))
                .OrderByDescending(j => j.StartedAt)
                .Take(30)
                .Select(j => new
                {
                    jobId = j.JobId,
                    label = j.Label,
                    cwd = j.WorkingDirectory,
                    status = j.Status.ToString().ToLowerInvariant(),
                    exitCode = j.ExitCode,
                    startedAt = j.StartedAt.ToString("O"),
                })
                .ToArray()
        };
    }

    public int[] GetTrackedActivePids()
    {
        var pids = new HashSet<int>();
        foreach (var job in _jobs.Values)
        {
            if (job.Status != JobStatus.Running) continue;
            try
            {
                if (!job.Process.HasExited)
                {
                    int pid = job.Process.Id;
                    if (pid > 4) pids.Add(pid);
                }
            }
            catch
            {
                // Best-effort; process may have exited or been disposed
            }
        }
        return [.. pids];
    }

    public async Task<object> SendInputAsync(
        string jobId,
        string input,
        bool appendNewline = true,
        int waitMs = 500,
        int tailLines = 80,
        string? sessionId = null)
    {
        if (!_jobs.TryGetValue(jobId, out ManagedJob? job))
        {
            throw new KeyNotFoundException($"未找到后台任务: {jobId}");
        }

        EnsureJobOwnership(job, sessionId);

        if (job.Status != JobStatus.Running || job.Process.HasExited)
        {
            throw new InvalidOperationException($"任务 {jobId} 已结束（status={job.Status.ToString().ToLowerInvariant()}），无法继续写入 stdin。");
        }

        var (beforeOut, beforeErr) = job.SnapshotOutput();
        string payload = appendNewline ? input + "\n" : input;
        await job.Process.StandardInput.WriteAsync(payload);
        await job.Process.StandardInput.FlushAsync();

        int clampedWait = Math.Clamp(waitMs, 0, 10_000);
        if (clampedWait > 0)
        {
            await Task.Delay(clampedWait);
        }

        var (afterOut, afterErr) = job.SnapshotOutput();
        string deltaOut = afterOut.Length >= beforeOut.Length ? afterOut[beforeOut.Length..] : afterOut;
        string deltaErr = afterErr.Length >= beforeErr.Length ? afterErr[beforeErr.Length..] : afterErr;

        return new
        {
            jobId = job.JobId,
            sent = true,
            bytesWritten = Encoding.UTF8.GetByteCount(payload),
            status = job.Status.ToString().ToLowerInvariant(),
            exitCode = job.ExitCode,
            deltaStdout = deltaOut,
            deltaStderr = deltaErr,
            stdoutTail = TailLines(afterOut, Math.Clamp(tailLines, 1, 500)),
            stderrTail = TailLines(afterErr, Math.Clamp(tailLines, 1, 500)),
        };
    }

    private static (ProcessStartInfo Psi, string ResolvedShell) BuildStartInfo(
        string command,
        string shell,
        string workDir,
        Dictionary<string, string>? extraEnv)
    {
        string normalized = (shell ?? "bash").Trim().ToLowerInvariant();
        var psi = new ProcessStartInfo
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["LANG"] = "C.UTF-8";
        psi.Environment["NO_COLOR"] = "1";
        AndroidRootGuiBackend.StripBundledLdLibraryPath(psi.Environment);

        EgressDlp.StripSensitiveEnvVars(psi.Environment, (IEnumerable<string>?)extraEnv?.Keys);

        if (extraEnv is not null)
        {
            foreach (var kv in extraEnv)
            {
                if (string.IsNullOrEmpty(kv.Value))
                    psi.Environment.Remove(kv.Key);
                else
                    psi.Environment[kv.Key] = kv.Value;
            }
        }

        string resolvedShell = normalized;
        switch (normalized)
        {
            case "bash":
            {
                string? bashPath = ResolveGitBashPath();
                if (!string.IsNullOrEmpty(bashPath))
                {
                    psi.FileName = bashPath;
                    psi.ArgumentList.Add("-lc");
                    psi.ArgumentList.Add(command);
                    resolvedShell = OperatingSystem.IsWindows() ? "git-bash" : "bash";
                }
                else if (OperatingSystem.IsWindows())
                {
                    psi.FileName = "cmd.exe";
                    psi.Arguments = $"/d /s /c \"chcp 65001>nul && {command}\"";
                    resolvedShell = "cmd (bash-fallback)";
                }
                else
                {
                    string? shPath = ResolvePosixShellPath();
                    if (string.IsNullOrEmpty(shPath))
                    {
                        throw new InvalidOperationException("未找到可用的 bash 或 POSIX sh 可执行文件");
                    }
                    psi.FileName = shPath;
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(command);
                    resolvedShell = "sh (bash-fallback)";
                }
                break;
            }
            case "sh":
            {
                string? shPath = ResolvePosixShellPath();
                if (string.IsNullOrEmpty(shPath))
                {
                    throw new InvalidOperationException("未找到可用的 POSIX sh 可执行文件");
                }
                psi.FileName = shPath;
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add(command);
                resolvedShell = "sh";
                break;
            }
            case "zsh":
            {
                string? zshPath = ResolveZshPath();
                if (string.IsNullOrEmpty(zshPath))
                {
                    throw new InvalidOperationException("未找到可用的 zsh 可执行文件");
                }
                psi.FileName = zshPath;
                psi.ArgumentList.Add("-lc");
                psi.ArgumentList.Add(command);
                resolvedShell = "zsh";
                break;
            }
            case "cmd":
            {
                if (!OperatingSystem.IsWindows())
                {
                    throw new PlatformNotSupportedException("cmd 仅在 Windows 可用，请改用 bash / sh / zsh / direct");
                }
                psi.FileName = "cmd.exe";
                psi.Arguments = $"/d /s /c \"chcp 65001>nul && {command}\"";
                resolvedShell = "cmd";
                break;
            }
            case "pwsh":
            {
                string? pwsh = OperatingSystem.IsWindows()
                    ? (FindOnPath("pwsh.exe") ?? "powershell.exe")
                    : FindExecutableOnPath("pwsh");
                if (string.IsNullOrEmpty(pwsh))
                {
                    throw new InvalidOperationException("pwsh 未在 PATH 中找到");
                }
                psi.FileName = pwsh;
                psi.ArgumentList.Add("-NoProfile");
                psi.ArgumentList.Add("-NonInteractive");
                psi.ArgumentList.Add("-Command");
                psi.ArgumentList.Add("[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; $OutputEncoding=[System.Text.Encoding]::UTF8; " + command);
                resolvedShell = Path.GetFileNameWithoutExtension(pwsh);
                break;
            }
            case "direct":
            {
                var parts = SplitCommandLine(command);
                if (parts.Count == 0) throw new ArgumentException("direct 模式命令不能为空");
                psi.FileName = parts[0];
                for (int i = 1; i < parts.Count; i++) psi.ArgumentList.Add(parts[i]);
                resolvedShell = "direct";
                break;
            }
            default:
                throw new ArgumentException($"不支持的 shell 模式: {shell}（允许: bash | sh | zsh | cmd | direct | pwsh）");
        }

        return (psi, resolvedShell);
    }

    public static (string Text, bool Truncated) TruncateOutput(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return (text, false);

        int headLen = Math.Max(500, maxChars / 5);
        int tailLen = Math.Max(1000, maxChars - headLen - 120);
        int omitted = text.Length - headLen - tailLen;
        string combined = string.Concat(
            text.AsSpan(0, headLen),
            $"\n\n... [output truncated: omitted {omitted} chars] ...\n\n",
            text.AsSpan(text.Length - tailLen));
        return (combined, true);
    }

    private static string TailLines(string text, int maxLines)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string[] lines = text.Split('\n');
        if (lines.Length <= maxLines) return text;
        return string.Join('\n', lines[^maxLines..]);
    }

    private static string TruncateSingleLine(string s, int maxLen)
    {
        string clean = s.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return clean.Length <= maxLen ? clean : clean[..(maxLen - 3)] + "...";
    }

    private void ScheduleCompletionNotification(ManagedJob job, Task stdoutEof, Task stderrEof)
    {
        if (!job.TryClaimCompletionEvent()) return;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.WhenAny(Task.WhenAll(stdoutEof, stderrEof), Task.Delay(1000)).ConfigureAwait(false);
            }
            catch { }

            job.ExecuteFinalizerOnce();

            var handler = OnJobCompleted;
            if (handler is null) return;

            try
            {
                var (stdout, stderr) = job.SnapshotOutput();
                TimeSpan elapsed = (job.EndedAt ?? DateTimeOffset.UtcNow) - job.StartedAt;
                if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

                var info = new JobCompletionInfo(
                    JobId: job.JobId,
                    Label: job.Label,
                    WorkingDirectory: job.WorkingDirectory,
                    Status: job.Status,
                    ExitCode: job.ExitCode,
                    Elapsed: elapsed,
                    StdoutTail: TailLines(stdout, 20),
                    StderrTail: TailLines(stderr, 20),
                    IsBackground: true,
                    Attribution: job.Attribution);

                handler.Invoke(info);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[ProcessJobManager] OnJobCompleted handler failed: {ex.Message}");
            }
        });
    }

    private void PruneOldFinishedJobs()
    {
        if (_jobs.Count <= 40) return;
        foreach (var old in _jobs.Values.Where(j => j.Status != JobStatus.Running).OrderBy(j => j.StartedAt).Take(20))
        {
            _jobs.TryRemove(old.JobId, out _);
        }
    }

    private static List<string> SplitCommandLine(string input)
    {
        var args = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;
        char quoteChar = '\0';

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (inQuotes)
            {
                if (c == quoteChar)
                {
                    inQuotes = false;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = c;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    args.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0) args.Add(current.ToString());
        return args;
    }
}
