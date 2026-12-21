using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gui;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase4SkydiveAndTokenTests
{
    [Fact]
    public void TokenEstimator_HandlesTextCjkImagesAndSchemas()
    {
        Assert.Equal(0, TokenEstimator.EstimateTextTokens(null));
        Assert.Equal(0, TokenEstimator.EstimateTextTokens(""));
        int ascii = TokenEstimator.EstimateTextTokens("hello world from computer mcp");
        int cjk = TokenEstimator.EstimateTextTokens("你好世界，这是一个本地桌面控制工具");
        Assert.InRange(ascii, 4, 15);
        Assert.InRange(cjk, 8, 25);

        // 1280x720 -> fits 2048, min side 720 <= 768 -> ceil(1280/512)=3, ceil(720/512)=2 -> 6*170+85=1105
        int img1280 = TokenEstimator.EstimateImageTokens(1280, 720);
        Assert.Equal(1105, img1280);
        Assert.Equal(0, TokenEstimator.EstimateImageTokens(0, 720));

        var tools = new JsonArray
        {
            new JsonObject
            {
                ["name"] = "run_cmd",
                ["description"] = "Execute shell command",
                ["inputSchema"] = new JsonObject { ["type"] = "object" }
            },
            new JsonObject
            {
                ["name"] = "get_screen_snapshot",
                ["description"] = "Capture UIA and OCR text snapshot of target window",
                ["inputSchema"] = new JsonObject { ["type"] = "object" }
            }
        };
        SchemaOverheadReport report = TokenEstimator.AnalyzeToolSchemas(tools);
        Assert.Equal(2, report.ToolCount);
        Assert.True(report.TotalEstimatedTokens > 0);
        Assert.Equal("get_screen_snapshot", report.TopHeaviest[0].Name);
    }

    [Fact]
    public void TokenMetricsCollector_AggregatesAndWritesCcSwitchJsonl()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-token-test-{Guid.NewGuid():N}");
        string ledgerPath = Path.Combine(tempDir, "token-usage.jsonl");
        try
        {
            var collector = new TokenMetricsCollector(ledgerPath);
            collector.RecordToolCall("/computer", "get_screen_snapshot", "sess-1", "remote", 42, true, 18, 210, 0, savedImageTokens: 1105);
            collector.RecordToolCall("/upstream", "send_message", "sess-1", "remote", 15, false, 30, 12, 0, savedImageTokens: 0);

            string json = JsonSerializer.Serialize(collector.GetSnapshot());
            using var doc = JsonDocument.Parse(json);
            var totals = doc.RootElement.GetProperty("totals");
            Assert.Equal(2, totals.GetProperty("calls").GetInt64());
            Assert.Equal(1, totals.GetProperty("errors").GetInt64());
            Assert.Equal(48, totals.GetProperty("inputTokens").GetInt64());
            Assert.Equal(222, totals.GetProperty("outputTextTokens").GetInt64());
            Assert.Equal(1105, totals.GetProperty("savedImageTokens").GetInt64());

            Assert.True(File.Exists(ledgerPath));
            string[] lines = File.ReadAllLines(ledgerPath);
            Assert.Equal(2, lines.Length);
            using var row0 = JsonDocument.Parse(lines[0]);
            Assert.Equal("computer_mcp", row0.RootElement.GetProperty("data_source").GetString());
            Assert.Equal("mcp", row0.RootElement.GetProperty("app_type").GetString());
            Assert.Equal(1105, row0.RootElement.GetProperty("saved_image_tokens").GetInt32());
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void DoubleEscDetector_TriggersWithinWindowAndResetsAfterTimeout()
    {
        var detector = new DoubleEscDetector(windowMs: 800);

        // First press + release + second press within 800ms -> trigger
        Assert.False(detector.Update(true, 1000));
        Assert.False(detector.Update(true, 1050)); // held key must not double-trigger
        Assert.False(detector.Update(false, 1100));
        Assert.True(detector.Update(true, 1600));
        Assert.False(detector.Update(false, 1650));

        // Second sequence spaced > 800ms -> must not trigger
        Assert.False(detector.Update(true, 3000));
        Assert.False(detector.Update(false, 3100));
        Assert.False(detector.Update(true, 4000)); // 1000ms > 800ms
    }

    [Fact]
    public void StrategyCache_LearnsTierAndRollsBackAfterTwoConsecutiveFailures()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-strat-test-{Guid.NewGuid():N}");
        string cachePath = Path.Combine(tempDir, "strategy-cache.json");
        try
        {
            var cache = new StrategyCache(cachePath);
            Assert.Null(cache.RecommendOcrMode("game.exe", "UnityWndClass"));

            // Two good L2_UIA_OCR runs with sparse L1 -> recommends "force"
            cache.RecordOutcome("game.exe", "UnityWndClass", "L1_UIA", true, 30, 1);
            cache.RecordOutcome("game.exe", "UnityWndClass", "L2_UIA_OCR", true, 120, 25);
            cache.RecordOutcome("game.exe", "UnityWndClass", "L2_UIA_OCR", true, 110, 28);
            Assert.Equal("force", cache.RecommendOcrMode("game.exe", "UnityWndClass"));

            // Reload from disk verifies persistence
            var reloaded = new StrategyCache(cachePath);
            Assert.Equal("force", reloaded.RecommendOcrMode("game.exe", "UnityWndClass"));

            // 2 consecutive failures -> immediate rollback to null (cold-start)
            reloaded.RecordOutcome("game.exe", "UnityWndClass", "L2_UIA_OCR", false, 50, 0);
            reloaded.RecordOutcome("game.exe", "UnityWndClass", "L2_UIA_OCR", false, 50, 0);
            Assert.Null(reloaded.RecommendOcrMode("game.exe", "UnityWndClass"));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SnapshotEngine_L0SkipIfUnchanged_AndForceRefresh()
    {
        ulong fakeHash = 0x1234_5678_9ABC_DEF0UL;
        var rootNode = new FakeUiaNode("Window", "Main", 0, 0, 800, 600, [
            new FakeUiaNode("Button", "Save", 10, 10, 80, 30, [])
        ]);
        var engine = new SnapshotEngine(
            new FakeUiaReader(rootNode),
            new FakeOcrProvider(),
            new FakeWindowResolver(new TargetWindowInfo(0x1001, "Editor", 1.0, new Rectangle(0, 0, 800, 600))),
            utcNow: () => new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc),
            monotonicMs: () => 1000L,
            strategyCache: new StrategyCache(),
            dhashProvider: _ => fakeHash);

        string first = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off" });
        Assert.Contains("decisionPath=L1_UIA", first);
        Assert.Contains("Button \"Save\"", first);

        // Same hash + SkipIfUnchanged -> short-circuits at L0
        string second = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", SkipIfUnchanged = true });
        Assert.Contains("status=unchanged", second);
        Assert.Contains("decisionPath=L0(unchanged)", second);
        Assert.DoesNotContain("Button \"Save\"", second);

        // ForceRefresh overrides L0 short-circuit
        string forced = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", SkipIfUnchanged = true, ForceRefresh = true });
        Assert.Contains("decisionPath=L0(force)->L1_UIA", forced);
        Assert.Contains("Button \"Save\"", forced);

        // Changed hash (>3 bits) triggers full refresh
        fakeHash = ~fakeHash;
        string changed = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", SkipIfUnchanged = true });
        Assert.Contains("decisionPath=L0(changed)->L1_UIA", changed);
        Assert.Contains("Button \"Save\"", changed);
    }

    [Fact]
    public void SafetyGuard_HighRiskConfirmation_RequiresSingleUseToken()
    {
        // Normal command passes directly
        Assert.True(SafetyGuard.CheckHighRiskConfirmation("run_cmd", "git status", null).Allowed);

        // High-risk firewall command requires confirmation token
        string cmd = "netsh advfirewall set allprofiles state off";
        SafetyCheckResult r1 = SafetyGuard.CheckHighRiskConfirmation("run_cmd", cmd, null);
        Assert.False(r1.Allowed);
        Assert.True(r1.RequiresConfirmation);
        Assert.Equal("ERR_CONFIRM_REQUIRED", r1.Code);
        Assert.False(string.IsNullOrWhiteSpace(r1.ConfirmToken));

        // Using the issued token succeeds once
        SafetyCheckResult r2 = SafetyGuard.CheckHighRiskConfirmation("run_cmd", cmd, r1.ConfirmToken);
        Assert.True(r2.Allowed);

        // Replaying the same token is rejected
        SafetyCheckResult r3 = SafetyGuard.CheckHighRiskConfirmation("run_cmd", cmd, r1.ConfirmToken);
        Assert.False(r3.Allowed);
        Assert.Equal("ERR_CONFIRM_REQUIRED", r3.Code);

        // Recursive delete also triggers gate
        SafetyCheckResult r4 = SafetyGuard.CheckHighRiskConfirmation("fs_ops:delete_recursive", @"D:\Temp\demo", null);
        Assert.False(r4.Allowed);
        Assert.Equal("ERR_CONFIRM_REQUIRED", r4.Code);
    }

    private sealed class FakeUiaReader(IUiaNode root) : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => root;
    }

    private sealed class FakeWindowResolver(TargetWindowInfo info) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => info;
    }

    private sealed class FakeOcrProvider : IOcrProvider
    {
        public OcrRecognitionResult Recognize(Rectangle bounds) =>
            new(OcrProvider.StatusSkipped, Array.Empty<OcrTextItem>());
    }

    private sealed class FakeUiaNode(string role, string name, double x, double y, double w, double h, IReadOnlyList<IUiaNode> children) : IUiaNode
    {
        public string Name => name;
        public string Role => role;
        public string Value => string.Empty;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable => true;
        public double RectX => x;
        public double RectY => y;
        public double RectWidth => w;
        public double RectHeight => h;
        public IEnumerable<IUiaNode> GetChildren() => children;
    }
}
