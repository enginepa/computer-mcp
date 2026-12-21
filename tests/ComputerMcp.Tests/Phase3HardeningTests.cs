using System.Text.Json;
using ComputerMcp.Core;
using ComputerMcp.Gui;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase3HardeningTests
{
    [Fact]
    public void EdgeGlow_ResolveSystemAccentColor_ReturnsNonBlackRgb()
    {
        var (r, g, b) = EdgeGlowOverlay.ResolveSystemAccentColor();
        Assert.True(r + g + b > 24, $"Expected non-black accent color, got ({r},{g},{b})");
    }

    [Fact]
    public void UserInputWatchdog_BlocksRecentHumanInput_AndAllowsAgentEchoOrForce()
    {
        var origSys = UserInputWatchdog.SystemTickProvider;
        var origLast = UserInputWatchdog.LastInputTickProvider;
        try
        {
            uint now = 100_000;
            uint lastInput = 99_700; // 300ms ago -> human active
            UserInputWatchdog.SystemTickProvider = () => now;
            UserInputWatchdog.LastInputTickProvider = () => lastInput;

            // Human active within 1500ms guard -> must throw ERR_USER_CONTROL
            var ex = Assert.Throws<SnapshotException>(() => UserInputWatchdog.EnsureUserIdle(force: false, overrideGuardMs: 1500));
            Assert.Equal(SnapshotErrorCodes.UserControl, ex.Code);

            // force=true bypasses guard
            UserInputWatchdog.EnsureUserIdle(force: true, overrideGuardMs: 1500);

            // Agent marks its own input at 99_650 -> lastInput 99_700 is within 180ms echo window -> allowed
            now = 99_650;
            UserInputWatchdog.MarkAgentInput();
            now = 100_000;
            UserInputWatchdog.EnsureUserIdle(force: false, overrideGuardMs: 1500);

            // Idle longer than guard -> allowed
            lastInput = 95_000;
            UserInputWatchdog.EnsureUserIdle(force: false, overrideGuardMs: 1500);
        }
        finally
        {
            UserInputWatchdog.SystemTickProvider = origSys;
            UserInputWatchdog.LastInputTickProvider = origLast;
        }
    }

    [Fact]
    public async Task ProcessJobManager_SendInputAsync_FeedsInteractiveStdinAndReadsDelta()
    {
        var mgr = new ProcessJobManager();
        // Start a real interactive stdin-echo process using node (cross-shell reliable)
        string script = "const rl=require('readline').createInterface({input:process.stdin});rl.on('line',l=>{console.log('ECHO:'+l);if(l==='quit')process.exit(0);});";
        var started = await mgr.RunAsync($"node -e \"{script}\"", shell: "bash", background: true);
        Assert.Equal("running", started.Status);
        Assert.False(string.IsNullOrWhiteSpace(started.JobId));

        try
        {
            await Task.Delay(300);
            object res1 = await mgr.SendInputAsync(started.JobId!, "hello-cmcp", appendNewline: true, waitMs: 500);
            string json1 = JsonSerializer.Serialize(res1);
            Assert.Contains("ECHO:hello-cmcp", json1);

            object res2 = await mgr.SendInputAsync(started.JobId!, "quit", appendNewline: true, waitMs: 500);
            string json2 = JsonSerializer.Serialize(res2);
            Assert.Contains("ECHO:quit", json2);
        }
        finally
        {
            try { mgr.KillJob(started.JobId!); } catch { }
        }
    }
}
