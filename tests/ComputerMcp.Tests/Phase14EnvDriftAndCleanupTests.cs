using ComputerMcp.Core;
using ComputerMcp.L1;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase14EnvDriftAndCleanupTests
{
    private static EnvironmentReport MakeReport(
        DateTimeOffset probedAtUtc,
        string osSummary = "Win11-x64",
        IReadOnlyList<ShellProbeEntry>? shells = null,
        IReadOnlyList<ShellProbeEntry>? scriptRuntimes = null,
        IReadOnlyList<CliProbeEntry>? clis = null,
        IReadOnlyList<string>? workerPools = null,
        IReadOnlyList<ToolProbeEntry>? tools = null)
    {
        var sh = shells ??
        [
            new ShellProbeEntry("bash", "Git Bash", true, "git-bash", "5.2"),
            new ShellProbeEntry("pwsh", "PowerShell 7", true, "pwsh", "7.5"),
        ];
        var rt = scriptRuntimes ??
        [
            new ShellProbeEntry("python", "Python", true, "python", "3.12"),
        ];
        var cliList = clis ??
        [
            new CliProbeEntry("git", true, "git", "2.48"),
            new CliProbeEntry("agy", true, "agy", "1.0", IsWorkerPool: true),
        ];
        var pools = workerPools ?? ["agy"];
        var toolList = tools ??
        [
            new ToolProbeEntry("rg", true, "rg", "14.1", "fallback", "scoop install ripgrep", "winget install BurntSushi.ripgrep.MSVC"),
        ];
        string summary = EnvironmentProbe.BuildCompactSummary(sh, rt, cliList, pools, toolList, osSummary, "bash", "python");
        return new EnvironmentReport(probedAtUtc, sh, rt, cliList, pools, toolList, summary, osSummary);
    }

    [Fact]
    public void EnvironmentProbe_TtlLazyRefresh_ReprobesAfterExpiryAndTracksEpochOnFingerprintChange()
    {
        DateTimeOffset now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        int probeCount = 0;
        EnvironmentReport nextReport = MakeReport(now);

        var probe = new EnvironmentProbe(
            customProbe: () =>
            {
                probeCount++;
                return nextReport;
            },
            cacheTtl: TimeSpan.FromMinutes(5),
            clock: () => now);

        Assert.Equal(0, probe.EnvEpoch);
        Assert.Null(probe.CheckDrift(0));

        // First call populates cache and bumps epoch 0 -> 1
        EnvironmentReport r1 = probe.GetReport();
        Assert.Equal(1, probeCount);
        Assert.Equal(1, probe.EnvEpoch);
        Assert.Null(probe.CheckDrift(1));

        EnvironmentDelta? initialDrift = probe.CheckDrift(0);
        Assert.NotNull(initialDrift);
        Assert.Equal(0, initialDrift!.PreviousEpoch);
        Assert.Equal(1, initialDrift.CurrentEpoch);
        Assert.Equal(r1.CompactSummary, initialDrift.Summary);

        // Before TTL expires -> returns cached report without re-probing
        now = now.AddMinutes(4).AddSeconds(59);
        EnvironmentReport r2 = probe.GetReport();
        Assert.Same(r1, r2);
        Assert.Equal(1, probeCount);
        Assert.Equal(1, probe.EnvEpoch);

        // At TTL boundary with identical logical fingerprint (newer timestamp + different path + reordered pools)
        now = now.AddSeconds(1);
        nextReport = MakeReport(
            now,
            clis:
            [
                new CliProbeEntry("agy", true, @"C:\alt\agy.exe", "1.0", IsWorkerPool: true),
                new CliProbeEntry("git", true, @"C:\alt\git.exe", "2.48"),
            ],
            workerPools: ["AGY"]);
        EnvironmentReport r3 = probe.GetReport();
        Assert.Same(nextReport, r3);
        Assert.Equal(2, probeCount);
        Assert.Equal(1, probe.EnvEpoch);
        Assert.Null(probe.CheckDrift(1));

        // After another TTL interval with real drift: +cli:gh, -tool:rg, workerPools changed
        now = now.AddMinutes(5);
        nextReport = MakeReport(
            now,
            clis:
            [
                new CliProbeEntry("git", true, "git", "2.48"),
                new CliProbeEntry("gh", true, "gh", "2.63"),
                new CliProbeEntry("agy", true, "agy", "1.0", IsWorkerPool: true),
            ],
            workerPools: ["dsh", "agy"],
            tools:
            [
                new ToolProbeEntry("rg", false, null, null, "fallback", "scoop install ripgrep", "winget install BurntSushi.ripgrep.MSVC"),
            ]);
        EnvironmentReport r4 = probe.GetReport();
        Assert.Same(nextReport, r4);
        Assert.Equal(3, probeCount);
        Assert.Equal(2, probe.EnvEpoch);

        EnvironmentDelta? drift = probe.CheckDrift(1);
        Assert.NotNull(drift);
        Assert.Equal(1, drift!.PreviousEpoch);
        Assert.Equal(2, drift.CurrentEpoch);
        Assert.Contains("+cli:gh", drift.Summary);
        Assert.Contains("-tool:rg", drift.Summary);
        Assert.Contains("pools=[agy,dsh]", drift.Summary);
        Assert.Null(probe.CheckDrift(2));
    }

    [Fact]
    public void EnvironmentProbe_DisabledTtl_ActsAsStickyCacheUntilRefresh()
    {
        DateTimeOffset now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        int probeCount = 0;
        bool includeGh = false;

        var probe = new EnvironmentProbe(
            customProbe: () =>
            {
                probeCount++;
                var clis = includeGh
                    ? new List<CliProbeEntry>
                    {
                        new("git", true, "git", "2.48"),
                        new("gh", true, "gh", "2.63"),
                    }
                    : new List<CliProbeEntry>
                    {
                        new("git", true, "git", "2.48"),
                    };
                return MakeReport(now, clis: clis);
            },
            cacheTtl: TimeSpan.Zero,
            clock: () => now);

        probe.GetReport();
        Assert.Equal(1, probeCount);
        Assert.Equal(1, probe.EnvEpoch);

        // Advancing clock far ahead does not trigger auto-refresh when TTL <= 0
        now = now.AddHours(24);
        includeGh = true;
        probe.GetReport();
        Assert.Equal(1, probeCount);
        Assert.Equal(1, probe.EnvEpoch);

        // Refresh() updates immediately and increments epoch because gh appeared
        probe.Refresh();
        Assert.Equal(2, probeCount);
        Assert.Equal(2, probe.EnvEpoch);
        Assert.Contains("+cli:gh", probe.CheckDrift(1)!.Summary);

        // Refresh() with identical fingerprint does not increment epoch
        probe.Refresh();
        Assert.Equal(3, probeCount);
        Assert.Equal(2, probe.EnvEpoch);
        Assert.Null(probe.CheckDrift(2));
    }

    [Fact]
    public void EnvironmentProbe_ComputeDeltaSummary_CoversAllDimensions()
    {
        var t0 = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        var prev = MakeReport(
            t0,
            osSummary: "Win10-x64",
            shells:
            [
                new ShellProbeEntry("bash", "Git Bash", true, "bash", "5.2"),
                new ShellProbeEntry("pwsh", "PowerShell 7", false, null, null),
            ],
            scriptRuntimes:
            [
                new ShellProbeEntry("python", "Python", true, "python", "3.11"),
            ],
            clis:
            [
                new CliProbeEntry("git", true, "git", "2.47"),
            ],
            workerPools: ["agy"],
            tools:
            [
                new ToolProbeEntry("rg", true, "rg", "14.1", "fallback", "scoop install ripgrep", "winget install BurntSushi.ripgrep.MSVC"),
            ]);

        var curr = MakeReport(
            t0.AddMinutes(5),
            osSummary: "Win11-x64",
            shells:
            [
                new ShellProbeEntry("bash", "Git Bash", true, "bash", "5.2"),
                new ShellProbeEntry("pwsh", "PowerShell 7", true, "pwsh", "7.5"),
            ],
            scriptRuntimes:
            [
                new ShellProbeEntry("python", "Python", true, "python", "3.12"),
                new ShellProbeEntry("node", "Node.js", true, "node", "22.0"),
            ],
            clis:
            [
                new CliProbeEntry("git", true, "git", "2.48"),
                new CliProbeEntry("gh", true, "gh", "2.63"),
            ],
            workerPools: ["dsh", "agy"],
            tools:
            [
                new ToolProbeEntry("rg", false, null, null, "fallback", "scoop install ripgrep", "winget install BurntSushi.ripgrep.MSVC"),
                new ToolProbeEntry("fd", true, "fd", "10.2", "fallback", "scoop install fd", "winget install sharkdp.fd"),
            ]);

        Assert.Equal(curr.CompactSummary, EnvironmentProbe.ComputeDeltaSummary(null, curr));
        Assert.Equal("unchanged", EnvironmentProbe.ComputeDeltaSummary(prev, prev));

        string delta = EnvironmentProbe.ComputeDeltaSummary(prev, curr);
        Assert.Contains("os:Win10-x64->Win11-x64", delta);
        Assert.Contains("+shell:pwsh", delta);
        Assert.Contains("~script:python:3.11->3.12", delta);
        Assert.Contains("+script:node", delta);
        Assert.Contains("~cli:git:2.47->2.48", delta);
        Assert.Contains("+cli:gh", delta);
        Assert.Contains("-tool:rg", delta);
        Assert.Contains("+tool:fd", delta);
        Assert.Contains("pools=[agy,dsh]", delta);
    }

    [Fact]
    public async Task EnvironmentProbe_ConcurrentColdStart_ProbesOnceAndSetsEpochToOne()
    {
        int probeCount = 0;
        var baseReport = MakeReport(DateTimeOffset.UtcNow);
        var probe = new EnvironmentProbe(
            customProbe: () =>
            {
                Interlocked.Increment(ref probeCount);
                Thread.Sleep(50);
                return baseReport;
            },
            cacheTtl: TimeSpan.FromMinutes(5));

        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => probe.GetReport()))
            .ToArray();
        await Task.WhenAll(tasks);

        Assert.Equal(1, probeCount);
        Assert.Equal(1, probe.EnvEpoch);
    }

    [Fact]
    public void WorkerTools_TryDeleteTempSpecFile_OnlyDeletesMatchingWorkerSpecs()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-spec-cleanup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string matching = Path.Combine(tempDir, "worker-spec-20261224-120000-1234.md");
            string readme = Path.Combine(tempDir, "README.md");
            string notes = Path.Combine(tempDir, "notes.md");
            string prefixMismatch = Path.Combine(tempDir, "my-worker-spec-1234.md");
            string extMismatch = Path.Combine(tempDir, "worker-spec-1234.txt");
            string emptyStem = Path.Combine(tempDir, "worker-spec-.md");

            foreach (string f in new[] { matching, readme, notes, prefixMismatch, extMismatch, emptyStem })
            {
                File.WriteAllText(f, "test");
            }

            WorkerTools.TryDeleteTempSpecFile(null);
            WorkerTools.TryDeleteTempSpecFile(string.Empty);
            WorkerTools.TryDeleteTempSpecFile(Path.Combine(tempDir, "worker-spec-missing-9999.md"));
            WorkerTools.TryDeleteTempSpecFile(matching);
            WorkerTools.TryDeleteTempSpecFile(readme);
            WorkerTools.TryDeleteTempSpecFile(notes);
            WorkerTools.TryDeleteTempSpecFile(prefixMismatch);
            WorkerTools.TryDeleteTempSpecFile(extMismatch);
            WorkerTools.TryDeleteTempSpecFile(emptyStem);

            Assert.False(File.Exists(matching));
            Assert.True(File.Exists(readme));
            Assert.True(File.Exists(notes));
            Assert.True(File.Exists(prefixMismatch));
            Assert.True(File.Exists(extMismatch));
            Assert.True(File.Exists(emptyStem));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task WorkerTools_DispatchWorker_CleansUpSpecOnSyncAndAfterBackgroundExit()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-worker-spec-life-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string? prevTemp = Environment.GetEnvironmentVariable("COMPUTER_MCP_TEMP_DIR");
        Environment.SetEnvironmentVariable("COMPUTER_MCP_TEMP_DIR", tempDir);
        var jobManager = new ProcessJobManager();

        try
        {
            // 1) Synchronous completion deletes specFile immediately
            object syncResult = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "sync cleanup check",
                allowedPaths: ["README.md"],
                verifyCmd: null,
                channel: "dsh",
                timeoutMs: 10_000,
                jobManager: jobManager,
                model: null,
                resumeSessionId: null,
                binding: null,
                bindingStore: null,
                bindingSettings: null,
                verifyCmdApproved: false,
                background: false,
                invocationBuilder: (_, _, _, _) => ("echo ok", new Dictionary<string, string>(), true, null));

            string? syncSpec = syncResult.GetType().GetProperty("specFile")?.GetValue(syncResult) as string;
            Assert.False(string.IsNullOrWhiteSpace(syncSpec));
            Assert.False(File.Exists(syncSpec!));

            // 2) Unavailable candidate path also cleans up specFile
            object unavailResult = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "unavailable cleanup check",
                allowedPaths: ["README.md"],
                verifyCmd: null,
                channel: "dsh",
                timeoutMs: 10_000,
                jobManager: jobManager,
                model: null,
                resumeSessionId: null,
                binding: null,
                bindingStore: null,
                bindingSettings: null,
                verifyCmdApproved: false,
                background: false,
                invocationBuilder: (_, _, _, _) => (string.Empty, new Dictionary<string, string>(), false, "not installed"));

            string? unavailSpec = unavailResult.GetType().GetProperty("specFile")?.GetValue(unavailResult) as string;
            Assert.False(string.IsNullOrWhiteSpace(unavailSpec));
            Assert.False(File.Exists(unavailSpec!));

            // 3) Background worker keeps specFile while running, deletes it once exited
            object bgResult = await WorkerTools.DispatchWorkerCoreAsync(
                workdir: tempDir,
                taskSpec: "background cleanup check",
                allowedPaths: ["README.md"],
                verifyCmd: null,
                channel: "dsh",
                timeoutMs: 10_000,
                jobManager: jobManager,
                model: null,
                resumeSessionId: null,
                binding: null,
                bindingStore: null,
                bindingSettings: null,
                verifyCmdApproved: false,
                background: true,
                invocationBuilder: (_, _, _, _) => ("ping -n 3 127.0.0.1 >nul", new Dictionary<string, string>(), true, null));

            string? bgJobId = bgResult.GetType().GetProperty("jobId")?.GetValue(bgResult) as string;
            string? bgSpec = bgResult.GetType().GetProperty("specFile")?.GetValue(bgResult) as string;
            Assert.False(string.IsNullOrWhiteSpace(bgJobId));
            Assert.False(string.IsNullOrWhiteSpace(bgSpec));
            Assert.True(File.Exists(bgSpec!));

            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (File.Exists(bgSpec!) && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(50);
            }

            Assert.False(File.Exists(bgSpec!));
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_TEMP_DIR", prevTemp);
            jobManager.KillAllActive("test cleanup");
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
