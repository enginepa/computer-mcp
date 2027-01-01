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

    [Fact]
    public async Task JobNotifier_ForwardsClickPathToToastHandler_AndUiRendersHorizontalApprovalActions()
    {
        var settings = new RuntimeSettings(Path.Combine(_tempDir, "toast-click-settings.json"));
        settings.ApplyPatch(new RuntimeSettingsPatch
        {
            Notifications = new NotificationSettings
            {
                Enabled = true,
                Events = ["approval_required"],
                Channels = [new NotificationChannelConfig { Id = "local-toast", Type = "toast", Enabled = true }],
            },
        });

        string? gotTitle = null;
        string? gotText = null;
        string? gotClick = null;
        using var notifier = new JobNotifier(settings, logError: _ => { });
        notifier.SetToastHandler((title, text, clickUrl) =>
        {
            gotTitle = title;
            gotText = text;
            gotClick = clickUrl;
        });

        NotificationDispatchResult res = await notifier.SendAsync(
            "ComputerMcp 待审批",
            "风险: 高危命令",
            eventName: "approval_required",
            vars: new Dictionary<string, string> { ["clickPath"] = "/ui/approve/apr-123?sig=abc" });

        Assert.True(res.Ok);
        Assert.Equal("ComputerMcp 待审批", gotTitle);
        Assert.Equal("风险: 高危命令", gotText);
        Assert.Equal("/ui/approve/apr-123?sig=abc", gotClick);

#if WINDOWS_GUI
        Assert.Equal(
            "http://127.0.0.1:8090/ui/approve/apr-123?sig=abc",
            ComputerMcp.Gui.TrayIconHost.ResolveBalloonClickUrl("http://127.0.0.1:8090/ui", "http://127.0.0.1:8090", "/ui/approve/apr-123?sig=abc"));
        Assert.Equal(
            "http://127.0.0.1:8090/ui",
            ComputerMcp.Gui.TrayIconHost.ResolveBalloonClickUrl("http://127.0.0.1:8090/ui", "http://127.0.0.1:8090", null));
        Assert.Equal(
            "http://127.0.0.1:8090/ui",
            ComputerMcp.Gui.TrayIconHost.ResolveBalloonClickUrl("http://127.0.0.1:8090/ui", "http://127.0.0.1:8090", "javascript:alert(1)"));
#endif

        Assert.Contains(".approval-actions", ComputerMcp.Gateway.SettingsUiPage.Html);
        Assert.Contains("flex-wrap: nowrap", ComputerMcp.Gateway.SettingsUiPage.Html);
        Assert.Contains("<div class=\"approval-actions\">", ComputerMcp.Gateway.SettingsUiPage.Html);
    }

    [Fact]
    public void WorkspaceRulesInjector_IndexesConditionalRulesWithoutInjectingBodies()
    {
        string projectDir = Path.Combine(_tempDir, "repo-cond-index");
        string rulesDir = Path.Combine(projectDir, ".agents", "rules");
        Directory.CreateDirectory(rulesDir);

        File.WriteAllText(Path.Combine(projectDir, "AGENTS.md"), "# Required Project Rules\nALWAYS_READ_ME", Encoding.UTF8);
        File.WriteAllText(Path.Combine(rulesDir, "cpp-style.md"), "# CPP Rule\nCONDITIONAL_BODY_SHOULD_NOT_INJECT", Encoding.UTF8);
        File.WriteAllText(Path.Combine(rulesDir, "ui-style.md"), "# UI Rule\nUI_BODY_SHOULD_NOT_INJECT", Encoding.UTF8);

        string globalFile = Path.Combine(_tempDir, "GLOBAL_COND.md");
        File.WriteAllText(globalFile, "# Global Rule\nGLOBAL_REQUIRED_BODY", Encoding.UTF8);

        string? prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        try
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalFile);
            var injector = new WorkspaceRulesInjector();
            string? injected = injector.CollectNewRulesForPath("sess-cond-index", projectDir);

            Assert.NotNull(injected);
            Assert.Contains("ALWAYS_READ_ME", injected);
            Assert.Contains("GLOBAL_REQUIRED_BODY", injected);
            Assert.Contains("<!-- [rules-index]", injected);
            Assert.Contains("cpp-style", injected);
            Assert.Contains("ui-style", injected);
            Assert.DoesNotContain("CONDITIONAL_BODY_SHOULD_NOT_INJECT", injected);
            Assert.DoesNotContain("UI_BODY_SHOULD_NOT_INJECT", injected);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", prevEnv);
        }
    }

    [Fact]
    public void WorkspaceRulesInjector_EmitsLightweightPointerKeepaliveByCallCountAndIdleTime()
    {
        string parentDir = Path.Combine(_tempDir, "nested-root");
        string childDir = Path.Combine(parentDir, "sub-repo");
        string rulesDir = Path.Combine(childDir, ".agents", "rules");
        string skillDir = Path.Combine(parentDir, ".agents", "skills", "nested-skill");
        Directory.CreateDirectory(rulesDir);
        Directory.CreateDirectory(skillDir);

        string parentAgents = Path.Combine(parentDir, "AGENTS.md");
        string childAgents = Path.Combine(childDir, "AGENTS.md");
        File.WriteAllText(parentAgents, "# Parent\nPARENT_BODY_MARKER", Encoding.UTF8);
        File.WriteAllText(childAgents, "# Child\nCHILD_BODY_MARKER", Encoding.UTF8);
        File.WriteAllText(Path.Combine(rulesDir, "scoped.md"), "SCOPED_BODY", Encoding.UTF8);
        File.WriteAllText(Path.Combine(skillDir, "SKILL.md"), "---\nname: nested-skill\ndescription: \"Nested\"\n---\n", Encoding.UTF8);

        string globalFile = Path.Combine(_tempDir, "GLOBAL_KEEPALIVE.md");
        File.WriteAllText(globalFile, "# Global\nGLOBAL_BODY_MARKER", Encoding.UTF8);

        string? prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        try
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalFile);
            DateTimeOffset clock = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
            var injector = new WorkspaceRulesInjector(
                reminderEveryCalls: 3,
                reminderIdleInterval: TimeSpan.FromMinutes(15),
                utcNowProvider: () => clock);

            // 1st call: full required bodies + indexes
            string? first = injector.CollectNewRulesForPath("sess-keepalive", childDir);
            Assert.NotNull(first);
            Assert.Contains("CHILD_BODY_MARKER", first);
            Assert.Contains("PARENT_BODY_MARKER", first);
            Assert.Contains("GLOBAL_BODY_MARKER", first);

            // Next 2 calls: silent
            Assert.Null(injector.CollectNewRulesForPath("sess-keepalive", childDir));
            Assert.Null(injector.CollectNewRulesForPath("sess-keepalive", childDir));

            // 3rd silent call triggers compact pointer reminder (no rule bodies)
            string? byCalls = injector.CollectNewRulesForPath("sess-keepalive", childDir);
            Assert.NotNull(byCalls);
            Assert.Contains("<!-- [rules-reminder]", byCalls);
            Assert.Contains(childAgents, byCalls);
            Assert.Contains(parentAgents, byCalls);
            Assert.Contains(globalFile, byCalls);
            Assert.Contains(rulesDir, byCalls);
            Assert.DoesNotContain("CHILD_BODY_MARKER", byCalls);
            Assert.DoesNotContain("PARENT_BODY_MARKER", byCalls);
            Assert.DoesNotContain("GLOBAL_BODY_MARKER", byCalls);

            // Immediately after reminder, silent again
            Assert.Null(injector.CollectNewRulesForPath("sess-keepalive", childDir));

            // Advance clock past idle threshold: next call emits reminder
            clock = clock.AddMinutes(16);
            string? byIdle = injector.CollectNewRulesForPath("sess-keepalive", childDir);
            Assert.NotNull(byIdle);
            Assert.Contains("<!-- [rules-reminder]", byIdle);
            Assert.DoesNotContain("CHILD_BODY_MARKER", byIdle);

            // ClearSession resets both dedup and keepalive state
            injector.ClearSession("sess-keepalive");
            string? afterClear = injector.CollectNewRulesForPath("sess-keepalive", childDir);
            Assert.NotNull(afterClear);
            Assert.Contains("CHILD_BODY_MARKER", afterClear);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", prevEnv);
        }
    }

    [Fact]
    public void WorkspaceRulesInjector_ParsesMultilineYamlFoldedDescriptionAndRespectsLengthCap()
    {
        string folded = """
            ---
            name: folded-skill
            description: >-
              First line of folded description
              with second line and keywords (中文触发词, english trigger).
              Not for unrelated tasks.
            ---
            # Body
            """;
        var (name1, desc1) = WorkspaceRulesInjector.ParseFrontmatter(folded, "fallback");
        Assert.Equal("folded-skill", name1);
        Assert.StartsWith("First line of folded description with second line", desc1);
        Assert.True(desc1.Length <= 110, $"Expected <= 110 chars, got {desc1.Length}: {desc1}");

        string literal = """
            ---
            name: "quoted-skill"
            description: |
              Line one
              Line two
            ---
            """;
        var (name2, desc2) = WorkspaceRulesInjector.ParseFrontmatter(literal, "fallback");
        Assert.Equal("quoted-skill", name2);
        Assert.Equal("Line one Line two", desc2);
    }

    [Fact]
    public void WorkspaceRulesInjector_TruncatesChineseRuleBodiesWithinUtf8ByteBudget()
    {
        string projectDir = Path.Combine(_tempDir, "repo-cjk-cap");
        Directory.CreateDirectory(projectDir);
        // 4,000 Chinese chars = 12,000 UTF-8 bytes
        string cjkBody = new string('中', 4000);
        File.WriteAllText(Path.Combine(projectDir, "AGENTS.md"), cjkBody, Encoding.UTF8);

        string globalFile = Path.Combine(_tempDir, "GLOBAL_CJK.md");
        File.WriteAllText(globalFile, "GLOBAL_OK_MARKER", Encoding.UTF8);

        string? prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        try
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalFile);
            // Total 4096B -> globalReserve = 1365B, projectRemaining = 2731B
            var injector = new WorkspaceRulesInjector(maxBytes: 4096);
            string? injected = injector.CollectNewRulesForPath("sess-cjk-cap", projectDir);

            Assert.NotNull(injected);
            Assert.Contains("GLOBAL_OK_MARKER", injected);
            Assert.Contains("rule truncated due to 4KB cap", injected);
            int totalBytes = Encoding.UTF8.GetByteCount(injected);
            Assert.True(totalBytes <= 4300, $"UTF-8 truncated payload overshot cap: {totalBytes} bytes");
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", prevEnv);
        }
    }

    [Fact]
    public void WorkspaceRulesInjector_RealGlobalSkillsSurviveOversizedLocalSkills()
    {
        string projectDir = Path.Combine(_tempDir, "repo-starve-test");
        string skillsRoot = Path.Combine(projectDir, ".agents", "skills");
        for (int i = 0; i < 40; i++)
        {
            string sDir = Path.Combine(skillsRoot, $"local-skill-{i:D2}");
            Directory.CreateDirectory(sDir);
            File.WriteAllText(
                Path.Combine(sDir, "SKILL.md"),
                $"---\nname: local-skill-{i:D2}\ndescription: \"Local filler {new string('x', 90)}\"\n---\n",
                Encoding.UTF8);
        }

        File.WriteAllText(Path.Combine(projectDir, "AGENTS.md"), new string('A', 20_000), Encoding.UTF8);
        string globalFile = Path.Combine(_tempDir, "GLOBAL_STARVE.md");
        File.WriteAllText(globalFile, "GLOBAL_BODY_SURVIVED\n" + new string('G', 5000), Encoding.UTF8);

        string? prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        try
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalFile);
            var injector = new WorkspaceRulesInjector();
            string? injected = injector.CollectNewRulesForPath("sess-starve-test", projectDir);

            Assert.NotNull(injected);
            Assert.Contains("GLOBAL_BODY_SURVIVED", injected);
            // If host has global skills directory, global skills must also appear despite 40 local skills
            string hostGlobalSkills = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".gemini", "config", "skills");
            if (Directory.Exists(hostGlobalSkills) && Directory.EnumerateDirectories(hostGlobalSkills).Any())
            {
                Assert.Contains($"<!-- [skills-index] {hostGlobalSkills}", injected);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", prevEnv);
        }
    }

    [Fact]
    public void WorkerTools_BuildAncestorWorkspaceHints_FindsRulesAndSkillsAboveGitRoot()
    {
        string ecoRoot = Path.Combine(_tempDir, "eco-root");
        string childRepo = Path.Combine(ecoRoot, "sub-repo");
        string nestedSub = Path.Combine(childRepo, "src");
        Directory.CreateDirectory(nestedSub);
        Directory.CreateDirectory(Path.Combine(childRepo, ".git"));

        string ecoAgents = Path.Combine(ecoRoot, "AGENTS.md");
        File.WriteAllText(ecoAgents, "# Eco Rules", Encoding.UTF8);

        string ecoSkillDir = Path.Combine(ecoRoot, ".agents", "skills", "eco-guide");
        Directory.CreateDirectory(ecoSkillDir);
        string ecoSkillFile = Path.Combine(ecoSkillDir, "SKILL.md");
        File.WriteAllText(
            ecoSkillFile,
            "---\nname: eco-guide\ndescription: \"Parent ecosystem guide\"\n---\n",
            Encoding.UTF8);

        // Duplicate skill inside child repo should NOT be duplicated in ancestor hints
        string dupEcoSkill = Path.Combine(ecoRoot, ".agents", "skills", "shared-skill");
        string dupChildSkill = Path.Combine(childRepo, ".agents", "skills", "shared-skill");
        Directory.CreateDirectory(dupEcoSkill);
        Directory.CreateDirectory(dupChildSkill);
        File.WriteAllText(Path.Combine(dupEcoSkill, "SKILL.md"), "---\nname: shared-skill\ndescription: \"Parent\"\n---\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(dupChildSkill, "SKILL.md"), "---\nname: shared-skill\ndescription: \"Child\"\n---\n", Encoding.UTF8);

        string? hints = ComputerMcp.L1.WorkerTools.BuildAncestorWorkspaceHints(nestedSub);
        Assert.NotNull(hints);
        Assert.Contains("## Ancestor Workspace Rules & Skills (Above .git Root)", hints);
        Assert.Contains(ecoAgents, hints);
        Assert.Contains("eco-guide", hints);
        Assert.Contains(ecoSkillFile, hints);
        Assert.DoesNotContain("shared-skill", hints);

        // Repo without ancestor rules/skills returns null
        string standaloneRepo = Path.Combine(_tempDir, "standalone");
        Directory.CreateDirectory(Path.Combine(standaloneRepo, ".git"));
        Assert.Null(ComputerMcp.L1.WorkerTools.BuildAncestorWorkspaceHints(standaloneRepo));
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
