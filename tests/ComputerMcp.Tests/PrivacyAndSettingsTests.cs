// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

using System.Drawing;
using ComputerMcp.Core;
using ComputerMcp.Gui;
using Xunit;

namespace ComputerMcp.Tests;

[Collection("RuntimeSettingsSerial")]
public sealed class PrivacyAndSettingsTests : IDisposable
{
    private readonly string _tempDir;
    private readonly RuntimeSettings _previousSettings;

    public PrivacyAndSettingsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp_privacy_settings_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _previousSettings = RuntimeSettings.Current;
    }

    public void Dispose()
    {
        RuntimeSettings.Current = _previousSettings;
        UserInputWatchdog.SystemTickProvider = () => unchecked((uint)Environment.TickCount);
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore temp cleanup failure
        }
    }

    [Fact]
    public void PrivacyWindowGuard_NullEmptyAndBlankBlocklist_ReturnsFalse()
    {
        Assert.False(PrivacyWindowGuard.Matches("1Password", "1Password", null, out string? rule1));
        Assert.Null(rule1);

        Assert.False(PrivacyWindowGuard.Matches("1Password", "1Password", [], out string? rule2));
        Assert.Null(rule2);

        Assert.False(PrivacyWindowGuard.Matches("1Password", "1Password", ["", "   ", "\t"], out string? rule3));
        Assert.Null(rule3);
    }

    [Fact]
    public void PrivacyWindowGuard_EmptyTitleAndProcess_ReturnsFalseEvenWithWildcard()
    {
        Assert.False(PrivacyWindowGuard.Matches(null, null, ["*"], out string? rule));
        Assert.Null(rule);

        Assert.False(PrivacyWindowGuard.Matches("", "", ["*"], out string? rule2));
        Assert.Null(rule2);
    }

    [Theory]
    [InlineData("My KeePass Vault", "explorer", "keepass", "keepass")]
    [InlineData("Untitled", "1Password", "1password", "1password")]
    [InlineData("Bank Login - Browser", "chrome", "*Bank*", "*Bank*")]
    [InlineData("Notes", "SecretAppHost", "secret*", "secret*")]
    [InlineData("   Password Manager   ", "pwmgr", "  manager  ", "manager")]
    public void PrivacyWindowGuard_SubstringAndWildcard_MatchesTitleOrProcess(
        string title,
        string processName,
        string rawRule,
        string expectedMatchedRule)
    {
        bool matched = PrivacyWindowGuard.Matches(title, processName, ["   ", rawRule], out string? matchedRule);
        Assert.True(matched);
        Assert.Equal(expectedMatchedRule, matchedRule);
    }

    [Fact]
    public void PrivacyWindowGuard_NonMatchingRule_ReturnsFalse()
    {
        bool matched = PrivacyWindowGuard.Matches(
            "Visual Studio Code",
            "Code",
            ["1Password", "KeePass", "*Bitwarden*"],
            out string? matchedRule);
        Assert.False(matched);
        Assert.Null(matchedRule);
    }

    [Fact]
    public void RuntimeSettings_AllSevenFields_PersistClampCloneAndNotify()
    {
        string path = Path.Combine(_tempDir, "runtime-settings.json");
        var settings = new RuntimeSettings(path, persistOnChange: true);

        Assert.Equal(0, settings.UserGuardMs);
        Assert.False(settings.SessionProbeEnabled);
        Assert.True(settings.StripSensitiveChildEnvVars);
        Assert.Empty(settings.CustomRedactionKeywords);
        Assert.Empty(settings.PrivacyWindowBlocklist);
        Assert.Empty(settings.ClientTimeoutOverrides);

        int changeCount = 0;
        RuntimeSettingsData? lastEventSnap = null;
        settings.Changed += snap =>
        {
            changeCount++;
            lastEventSnap = snap;
        };

        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            UserGuardMs = 2500,
            SessionProbeEnabled = true,
            ApprovalSyncWaitMs = 22_000,
            StripSensitiveChildEnvVars = false,
            CustomRedactionKeywords = ["  CORP_TOKEN  ", "corp_token", "", "SECRET_KEY"],
            PrivacyWindowBlocklist = ["  1Password ", "1password", "   ", "*KeePass*"],
            ClientTimeoutOverrides = new Dictionary<string, ClientTimeoutOverride>
            {
                ["Claude"] = new() { RunCmdTimeoutMs = 45_000, WorkerTimeoutMs = 500 }, // worker clamped to 1_000
                ["claude desktop"] = new() { RunCmdTimeoutMs = 999_999, WorkerTimeoutMs = null }, // runCmd clamped to 300_000
                ["   "] = new() { RunCmdTimeoutMs = 5_000 },
                ["empty"] = new() { RunCmdTimeoutMs = null, WorkerTimeoutMs = null },
            },
        });

        Assert.Equal(1, changeCount);
        Assert.NotNull(lastEventSnap);

        var reloaded = new RuntimeSettings(path, persistOnChange: false);
        Assert.Equal(2500, reloaded.UserGuardMs);
        Assert.True(reloaded.SessionProbeEnabled);
        Assert.Equal(22_000, reloaded.ApprovalSyncWaitMs);
        Assert.False(reloaded.StripSensitiveChildEnvVars);
        Assert.Equal(["CORP_TOKEN", "SECRET_KEY"], reloaded.CustomRedactionKeywords);
        Assert.Equal(["1Password", "*KeePass*"], reloaded.PrivacyWindowBlocklist);

        Assert.Equal(2, reloaded.ClientTimeoutOverrides.Count);
        Assert.Equal(45_000, reloaded.ClientTimeoutOverrides["Claude"].RunCmdTimeoutMs);
        Assert.Equal(1_000, reloaded.ClientTimeoutOverrides["Claude"].WorkerTimeoutMs);
        Assert.Equal(300_000, reloaded.ClientTimeoutOverrides["claude desktop"].RunCmdTimeoutMs);
        Assert.Null(reloaded.ClientTimeoutOverrides["claude desktop"].WorkerTimeoutMs);

        var bestMatch = reloaded.MatchClientTimeoutOverride("My Claude Desktop App");
        Assert.NotNull(bestMatch);
        Assert.Equal(300_000, bestMatch!.RunCmdTimeoutMs);

        var cloned = reloaded.GetSnapshot().Clone();
        Assert.Equal(2500, cloned.UserGuardMs);
        Assert.True(cloned.SessionProbeEnabled);
        Assert.Equal(22_000, cloned.ApprovalSyncWaitMs);
        Assert.False(cloned.StripSensitiveChildEnvVars);
        Assert.Equal(["CORP_TOKEN", "SECRET_KEY"], cloned.CustomRedactionKeywords);
        Assert.Equal(["1Password", "*KeePass*"], cloned.PrivacyWindowBlocklist);
        Assert.Equal(2, cloned.ClientTimeoutOverrides.Count);

        // Out-of-range clamps on ApplyPatch
        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            UserGuardMs = 999_999,
            ApprovalSyncWaitMs = 999_999,
        });
        Assert.Equal(30_000, settings.UserGuardMs);
        Assert.Equal(60_000, settings.ApprovalSyncWaitMs);

        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            UserGuardMs = -500,
            ApprovalSyncWaitMs = -10,
        });
        Assert.Equal(0, settings.UserGuardMs);
        Assert.Equal(0, settings.ApprovalSyncWaitMs);

        // Out-of-range values written directly to disk must be clamped on load
        File.WriteAllText(path, """
        {
          "userGuardMs": 55000,
          "sessionProbeEnabled": true,
          "approvalSyncWaitMs": 95000
        }
        """);
        var clampedReload = new RuntimeSettings(path, persistOnChange: false);
        Assert.Equal(30_000, clampedReload.UserGuardMs);
        Assert.True(clampedReload.SessionProbeEnabled);
        Assert.Equal(60_000, clampedReload.ApprovalSyncWaitMs);

        File.WriteAllText(path, """
        {
          "userGuardMs": -100,
          "approvalSyncWaitMs": -5
        }
        """);
        var negativeReload = new RuntimeSettings(path, persistOnChange: false);
        Assert.Equal(0, negativeReload.UserGuardMs);
        Assert.Equal(ApprovalQueue.DefaultWaitTimeoutMs, negativeReload.ApprovalSyncWaitMs);
    }

    [Fact]
    public void UserInputWatchdog_UsesRuntimeSettingsUserGuardMs()
    {
        var rs = new RuntimeSettings(persistPath: null, persistOnChange: false);
        rs.ApplyPatch(new RuntimeSettingsPatch { UserGuardMs = 2000 });
        RuntimeSettings.Current = rs;

        var origLastInput = UserInputWatchdog.LastInputTickProvider;
        try
        {
            UserInputWatchdog.SystemTickProvider = () => 10_000u;
            UserInputWatchdog.LastInputTickProvider = () => 9_500u; // idle 500ms < 2000ms

            var ex = Assert.Throws<SnapshotException>(() => UserInputWatchdog.EnsureUserIdle());
            Assert.Equal(SnapshotErrorCodes.UserControl, ex.Code);

            // Explicit override 0 disables the guard even if runtime setting is > 0
            UserInputWatchdog.EnsureUserIdle(overrideGuardMs: 0);

            // Runtime setting 0 allows idle check to pass (unless env var overrides)
            rs.ApplyPatch(new RuntimeSettingsPatch { UserGuardMs = 0 });
            UserInputWatchdog.EnsureUserIdle(overrideGuardMs: 0);
        }
        finally
        {
            UserInputWatchdog.LastInputTickProvider = origLastInput;
        }
    }

    [Fact]
    public void SnapshotEngine_PrivacyBlockedWindow_ThrowsBeforeUiaRead()
    {
        var rs = new RuntimeSettings(persistPath: null, persistOnChange: false);
        rs.ApplyPatch(new RuntimeSettingsPatch
        {
            PrivacyWindowBlocklist = ["*KeePass*"],
        });
        RuntimeSettings.Current = rs;

        bool uiaCalled = false;
        var engine = new SnapshotEngine(
            new ThrowingTreeReader(() => uiaCalled = true),
            new NoOpOcrProvider(),
            new StubWindowResolver(new TargetWindowInfo(0, "My KeePass Vault", 1.0, new Rectangle(0, 0, 800, 600))));

        var ex = Assert.Throws<SnapshotException>(() => engine.GetSnapshotResult(new SnapshotOptions()));
        Assert.Equal(SnapshotErrorCodes.PrivacyBlocked, ex.Code);
        Assert.False(uiaCalled);
    }

    private sealed class ThrowingTreeReader(Action onCall) : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd)
        {
            onCall();
            throw new InvalidOperationException("UIA should not be read for privacy-blocked windows");
        }
    }

    private sealed class StubWindowResolver(TargetWindowInfo target) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => target;
    }

    private sealed class NoOpOcrProvider : IOcrProvider
    {
        public OcrRecognitionResult Recognize(Rectangle screenBounds) => new(OcrProvider.StatusSkipped, []);
    }
}
