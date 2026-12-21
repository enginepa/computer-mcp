// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using System.Text;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gui;
using ComputerMcp.L1;
using ComputerMcp.Server;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase5BatchABTests : IDisposable
{
    private readonly string _tempDir;

    public Phase5BatchABTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase5-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void ReadFile_SkipsSelfEchoingRuleFile_StillClaimsVersionAndReinjectsOnEdit()
    {
        string projectDir = Path.Combine(_tempDir, "proj-self-rule");
        Directory.CreateDirectory(projectDir);
        string agentsPath = Path.Combine(projectDir, "AGENTS.md");
        File.WriteAllText(agentsPath, "# Project Rule V1\nAlways test.", new UTF8Encoding(false));

        string? prevGlobal = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        string dummyGlobal = Path.Combine(_tempDir, "nonexistent-global.md");
        Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", dummyGlobal);
        try
        {
            var injector = new WorkspaceRulesInjector();
            const string sid = "sess-self-dedup";

            // 1. Reading AGENTS.md itself: should NOT echo AGENTS.md in _workspace_rules
            string? first = injector.CollectNewRulesForPath(sid, agentsPath, excludeRulePaths: [agentsPath]);
            Assert.True(first is null || !first.Contains("Project Rule V1", StringComparison.Ordinal));

            // 2. Subsequent call in the same directory: unchanged AGENTS.md was already claimed, so still no echo
            string? second = injector.CollectNewRulesForPath(sid, projectDir);
            Assert.True(second is null || !second.Contains("Project Rule V1", StringComparison.Ordinal));

            // 3. Modify AGENTS.md on disk -> must re-inject updated rule!
            File.WriteAllText(agentsPath, "# Project Rule V2\nUpdated rule.", new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(agentsPath, DateTime.UtcNow.AddSeconds(5));
            string? third = injector.CollectNewRulesForPath(sid, projectDir);
            Assert.NotNull(third);
            Assert.Contains("Project Rule V2", third);

            // 4. ClearSession releases tracked state
            Assert.Equal(1, injector.TrackedSessionCount);
            injector.ClearSession(sid);
            Assert.Equal(0, injector.TrackedSessionCount);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", prevGlobal);
        }
    }

    [Fact]
    public void GrepCode_TruncatesOverlongMinifiedLineAroundMatchAndPreservesPrefix()
    {
        string padLeft = new string('a', 1500);
        string padRight = new string('b', 1500);
        string raw = $@"X:\sample\bundle.min.js:42:{padLeft}TARGET_SYMBOL_XYZ{padRight}";

        string truncated = SearchTools.TruncateGrepMatchLine(raw, "TARGET_SYMBOL_XYZ", ignoreCase: false, maxContentChars: 320);

        Assert.StartsWith(@"X:\sample\bundle.min.js:42:...", truncated);
        Assert.EndsWith("...", truncated);
        Assert.Contains("TARGET_SYMBOL_XYZ", truncated);
        Assert.True(truncated.Length < 400);

        string shortLine = @"X:\sample\app.cs:10:var x = TARGET_SYMBOL_XYZ;";
        Assert.Equal(shortLine, SearchTools.TruncateGrepMatchLine(shortLine, "TARGET_SYMBOL_XYZ", ignoreCase: false, maxContentChars: 320));
    }

    [Fact]
    public void SnapshotEngine_FiltersUnnamedPureContainersWhileKeepingNamedAndInteractiveNodes()
    {
        var btn = new FakeUiaNode("Button", "Save", "", new Rectangle(20, 20, 80, 30), focusable: true);
        var unnamedGroup = new FakeUiaNode("Group", "", "", new Rectangle(10, 10, 400, 300), focusable: true, children: [btn]);
        var namedGroup = new FakeUiaNode("Group", "Settings", "", new Rectangle(10, 320, 400, 100), focusable: false);
        var root = new FakeUiaNode("Window", "TestApp", "", new Rectangle(0, 0, 800, 600), focusable: true, children: [unnamedGroup, namedGroup]);

        var engine = new SnapshotEngine(
            uiaReader: new FakeUiaTreeReader(root),
            ocrProvider: new FakeOcrProvider(),
            windowResolver: new FakeWindowResolver(new TargetWindowInfo(0x1234, "TestApp", 1.0, new Rectangle(0, 0, 800, 600))),
            dhashProvider: null);

        string text = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off" });

        Assert.Contains("Button \"Save\"", text);
        Assert.Contains("Group \"Settings\"", text);
        Assert.DoesNotContain("Group \"\"", text);
    }

    [Fact]
    public void WorkerBindingStore_EnforcesCacheRotationRulesConcurrencyAndPersistence()
    {
        string persistPath = Path.Combine(_tempDir, "worker-bindings.json");
        var store = new WorkerBindingStore(persistPath);
        var settings = new WorkerBindingSettings
        {
            IdleTtlMinutes = 10,
            MaxInputTokens = 80_000,
            MaxDispatches = 3,
        };
        var t0 = new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
        string dirA = Path.Combine(_tempDir, "repo-a");
        string dirB = Path.Combine(_tempDir, "repo-b");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);

        // 1. Cold start
        var d0 = store.EvaluateReuse("reviewer", "agy", "gemini-helium-high", dirA, settings, t0);
        Assert.Equal("cold_start", d0.Status);
        Assert.Null(d0.ResumeSessionId);

        // 2. Record first success -> immediate reuse within TTL & budget
        store.RecordSuccess("reviewer", "agy", "gemini-helium-high", dirA, "conv-001", 12_000, 0, wasReused: false, nowUtc: t0);
        var d1 = store.EvaluateReuse("reviewer", "agy", "gemini-helium-high", dirA, settings, t0.AddMinutes(5));
        Assert.Equal("reused", d1.Status);
        Assert.Equal("conv-001", d1.ResumeSessionId);

        // 3. Reload from disk preserves binding
        var reloaded = new WorkerBindingStore(persistPath);
        var loadedEntry = reloaded.Get("reviewer");
        Assert.NotNull(loadedEntry);
        Assert.Equal("conv-001", loadedEntry!.SessionId);
        Assert.Equal(1, loadedEntry.DispatchCount);

        // 4. Idle TTL exceeded (> 10 min) -> auto rotate
        var dIdle = store.EvaluateReuse("reviewer", "agy", "gemini-helium-high", dirA, settings, t0.AddMinutes(11));
        Assert.Equal("rotated_idle_ttl", dIdle.Status);
        Assert.Null(dIdle.ResumeSessionId);

        // 5. Drift (different cwd or model) -> auto rotate
        var dDriftCwd = store.EvaluateReuse("reviewer", "agy", "gemini-helium-high", dirB, settings, t0.AddMinutes(2));
        Assert.Equal("rotated_drift", dDriftCwd.Status);
        var dDriftModel = store.EvaluateReuse("reviewer", "agy", "gemini-helium-medium", dirA, settings, t0.AddMinutes(2));
        Assert.Equal("rotated_drift", dDriftModel.Status);

        // 6. Token budget exceeded -> auto rotate
        store.RecordSuccess("reviewer", "agy", "gemini-helium-high", dirA, "conv-001", 85_000, 40_000, wasReused: true, nowUtc: t0.AddMinutes(3));
        var dTok = store.EvaluateReuse("reviewer", "agy", "gemini-helium-high", dirA, settings, t0.AddMinutes(4));
        Assert.Equal("rotated_token_budget", dTok.Status);
        Assert.Null(dTok.ResumeSessionId);

        // 7. Max dispatches reached -> auto rotate
        store.RecordSuccess("reviewer", "agy", "gemini-helium-high", dirA, "conv-002", 20_000, 10_000, wasReused: true, nowUtc: t0.AddMinutes(4));
        var dMax = store.EvaluateReuse("reviewer", "agy", "gemini-helium-high", dirA, settings, t0.AddMinutes(5));
        Assert.Equal("rotated_max_dispatches", dMax.Status);
        Assert.Null(dMax.ResumeSessionId);

        // 8. Per-binding concurrency lock
        Assert.True(store.TryAcquire("reviewer", out IDisposable? lease1));
        Assert.NotNull(lease1);
        Assert.False(store.TryAcquire("reviewer", out IDisposable? lease2));
        Assert.Null(lease2);
        lease1!.Dispose();
        Assert.True(store.TryAcquire("reviewer", out IDisposable? lease3));
        lease3!.Dispose();
    }

    [Fact]
    public void RuntimeSettings_NormalizesAndPersistsWorkerBindingThresholds()
    {
        string path = Path.Combine(_tempDir, "runtime-settings.json");
        var rs = new RuntimeSettings(path, persistOnChange: true);

        rs.ApplyPatch(new RuntimeSettingsPatch
        {
            WorkerBindings = new WorkerBindingSettings
            {
                IdleTtlMinutes = 15,
                MaxInputTokens = 100_000,
                MaxDispatches = 12,
            },
        });

        var reloaded = new RuntimeSettings(path, persistOnChange: false);
        Assert.Equal(15, reloaded.WorkerBindings.IdleTtlMinutes);
        Assert.Equal(100_000, reloaded.WorkerBindings.MaxInputTokens);
        Assert.Equal(12, reloaded.WorkerBindings.MaxDispatches);
    }

    private sealed class FakeWindowResolver(TargetWindowInfo info) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => info;
    }

    private sealed class FakeUiaTreeReader(IUiaNode root) : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => root;
    }

    private sealed class FakeOcrProvider : IOcrProvider
    {
        public OcrRecognitionResult Recognize(Rectangle screenBounds) =>
            new(OcrProvider.StatusOk, Array.Empty<OcrTextItem>());
    }

    private sealed class FakeUiaNode(
        string role,
        string name,
        string value,
        Rectangle rect,
        bool focusable,
        IEnumerable<IUiaNode>? children = null) : IUiaNode
    {
        public string Role => role;
        public string Name => name;
        public string Value => value;
        public double RectX => rect.X;
        public double RectY => rect.Y;
        public double RectWidth => rect.Width;
        public double RectHeight => rect.Height;
        public bool IsKeyboardFocusable => focusable;
        public bool IsOffscreen => false;
        public IEnumerable<IUiaNode> GetChildren() => children ?? Array.Empty<IUiaNode>();
        public bool TryInvoke() => false;
        public bool TrySetValue(string text) => false;
    }
}
