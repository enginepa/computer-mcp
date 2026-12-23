using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase12RulesAndNotifierTests : IDisposable
{
    private readonly string _tempDir;

    public Phase12RulesAndNotifierTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase12-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void WorkspaceRulesInjector_PreservesSkillsIndexWhenRulesTotalAbout9_5Kb()
    {
        string projectDir = Path.Combine(_tempDir, "repo-9500");
        string skillDir = Path.Combine(projectDir, ".agents", "skills", "alpha-skill");
        Directory.CreateDirectory(skillDir);
        File.WriteAllText(
            Path.Combine(skillDir, "SKILL.md"),
            "---\nname: alpha-skill\ndescription: \"Preserved alongside 9.5KB rules\"\n---\n",
            Encoding.UTF8);

        // ~4.0KB project AGENTS.md + ~5.5KB global GEMINI.md = ~9.5KB total
        string agentsBody = "PROJECT_MARKER_4K\n" + new string('P', 4000);
        string globalBody = "GLOBAL_MARKER_5_5K\n" + new string('G', 5500);
        File.WriteAllText(Path.Combine(projectDir, "AGENTS.md"), agentsBody, Encoding.UTF8);

        string globalFile = Path.Combine(_tempDir, "GLOBAL_GEMINI_9500.md");
        File.WriteAllText(globalFile, globalBody, Encoding.UTF8);

        string? prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        try
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalFile);
            var injector = new WorkspaceRulesInjector();
            string? injected = injector.CollectNewRulesForPath("sess-p12-9500", projectDir);

            Assert.NotNull(injected);
            Assert.Contains("PROJECT_MARKER_4K", injected);
            Assert.Contains("GLOBAL_MARKER_5_5K", injected);
            Assert.Contains("<!-- [skills-index]", injected);
            Assert.Contains("alpha-skill: Preserved alongside 9.5KB rules", injected);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", prevEnv);
        }
    }

    [Fact]
    public void WorkspaceRulesInjector_GracefullyTruncatesOversizedSkillsIndexInsteadOfDropping()
    {
        string projectDir = Path.Combine(_tempDir, "repo-huge-skills");
        string skillsRoot = Path.Combine(projectDir, ".agents", "skills");
        for (int i = 0; i < 40; i++)
        {
            string sDir = Path.Combine(skillsRoot, $"skill-{i:D2}");
            Directory.CreateDirectory(sDir);
            string desc = $"Skill number {i:D2} description " + new string('d', 120);
            File.WriteAllText(
                Path.Combine(sDir, "SKILL.md"),
                $"---\nname: skill-{i:D2}\ndescription: \"{desc}\"\n---\n",
                Encoding.UTF8);
        }

        // Oversized project and global rules trying to consume all available budget
        File.WriteAllText(Path.Combine(projectDir, "AGENTS.md"), new string('A', 20_000), Encoding.UTF8);
        string globalFile = Path.Combine(_tempDir, "GLOBAL_HUGE.md");
        File.WriteAllText(globalFile, new string('G', 20_000), Encoding.UTF8);

        string? prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        try
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalFile);
            var injector = new WorkspaceRulesInjector();
            string? injected = injector.CollectNewRulesForPath("sess-p12-huge-skills", projectDir);

            Assert.NotNull(injected);
            Assert.Contains("<!-- [skills-index]", injected);
            Assert.Contains("skill-00:", injected);
            Assert.Contains("more skills omitted due to budget", injected);
            Assert.DoesNotContain("skill-39:", injected);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", prevEnv);
        }
    }

    [Fact]
    public void JobNotifier_DefaultTimeoutIs12Seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(12), JobNotifier.DefaultTimeout);
    }

    [Fact]
    public async Task JobNotifier_RetriesOnceOnTransientHttpRequestException()
    {
        // Unit-test stub HttpMessageHandler isolating network transport from real endpoints.
        var handler = new TransientFailHttpHandler(failuresBeforeSuccess: 1);
        var settings = new RuntimeSettings(Path.Combine(_tempDir, "notify-http.json"), persistOnChange: false);
        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            Notifications = new NotificationSettings
            {
                Enabled = true,
                MinElapsedSec = 0,
                Events = ["job_completed", "job_failed"],
                Channels =
                [
                    new NotificationChannelConfig
                    {
                        Id = "qq-http-stub",
                        Type = "webhook",
                        Enabled = true,
                        Url = "http://127.0.0.1:9/notify",
                    },
                ],
            },
        });

        using var notifier = new JobNotifier(settings, httpHandler: handler, logError: _ => { });
        NotificationDispatchResult result = await notifier.DispatchAsync(new NotificationPayload("T", "hello", "job_completed"));

        Assert.True(result.Ok);
        Assert.Equal(2, handler.Attempts);
        Assert.True(result.Results.Single().Ok);
        Assert.Equal(200, result.Results.Single().StatusCode);
    }

    [Fact]
    public async Task JobNotifier_RetriesOnceOnTransientTimeoutAndRespectsCallerCancellation()
    {
        // Unit-test stub upstream callback isolating MCP transport from live upstream services.
        int attempts = 0;
        var settings = new RuntimeSettings(Path.Combine(_tempDir, "notify-mcp.json"), persistOnChange: false);
        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            Notifications = new NotificationSettings
            {
                Enabled = true,
                MinElapsedSec = 0,
                Events = ["job_completed", "job_failed"],
                Channels =
                [
                    new NotificationChannelConfig
                    {
                        Id = "qq-me-stub",
                        Type = "mcp",
                        Enabled = true,
                        Route = "qq",
                        ToolName = "send_msg",
                    },
                ],
            },
        });

        using var notifier = new JobNotifier(
            settings,
            sendUpstreamToolAsync: async (_, _, _, ct) =>
            {
                int current = Interlocked.Increment(ref attempts);
                if (current == 1)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                }
                return new JsonObject { ["result"] = new JsonObject() };
            },
            logError: _ => { },
            timeout: TimeSpan.FromMilliseconds(100));

        NotificationDispatchResult okResult = await notifier.DispatchAsync(new NotificationPayload("T", "hello", "job_completed"));
        Assert.True(okResult.Ok);
        Assert.Equal(2, attempts);

        // When caller ct is already canceled, JobNotifier must NOT retry.
        int canceledAttempts = 0;
        using var cancelNotifier = new JobNotifier(
            settings,
            sendUpstreamToolAsync: (_, _, _, ct) =>
            {
                Interlocked.Increment(ref canceledAttempts);
                throw new OperationCanceledException(ct);
            },
            logError: _ => { },
            timeout: TimeSpan.FromSeconds(2));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        NotificationDispatchResult canceledResult = await cancelNotifier.DispatchAsync(
            new NotificationPayload("T", "hello", "job_completed"),
            ct: cts.Token);

        Assert.False(canceledResult.Ok);
        Assert.Equal(1, canceledAttempts);
    }

    private sealed class TransientFailHttpHandler(int failuresBeforeSuccess) : HttpMessageHandler
    {
        private int _attempts;
        public int Attempts => Volatile.Read(ref _attempts);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            int current = Interlocked.Increment(ref _attempts);
            if (current <= failuresBeforeSuccess)
            {
                throw new HttpRequestException("Simulated transient socket hiccup");
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
            });
        }
    }
}
