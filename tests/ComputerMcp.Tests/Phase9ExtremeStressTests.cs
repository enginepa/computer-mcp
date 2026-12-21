// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
using ComputerMcp.Gui;
using ComputerMcp.L1;
using ComputerMcp.Server;
using Windows.Media.Ocr;
using Xunit;

namespace ComputerMcp.Tests;

/// <summary>
/// Extreme stress & adversarial edge-case test suite covering single tools and multi-tool combinations:
/// - 12 MB multi-line files & 2 MB single-line minified JS bundles
/// - 20-way concurrent edit_file + 20-way concurrent read_file race storm
/// - Deep 25-level directory tree with 1,200 files & ignored dirs
/// - Multi-encoding (UTF-8 BOM, UTF-16LE, GBK), CRLF/LF, 0-byte, and random binary files
/// - 500 KB shell stdout/stderr flood + 5 concurrent background jobs killed by Paused switch
/// - Zero-UIA (no accessibility tree) owner-drawn canvas via real WinRT OCR + 1920x1080 IconMatcher + SnapshotEngine 500-box OCR flood
/// - 50-session concurrent WorkspaceRulesInjector storm with 100 KB malicious/oversized project rules
/// - 30-way concurrent Gateway HTTP/CSRF + 5-channel JobNotifier fault/timeout/secret-leak storm
/// - 20-thread AuditLogger redaction & truncation integrity storm
/// </summary>
public sealed class Phase9ExtremeStressTests
{
    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // 1. Massive 12 MB document + 2 MB single-line minified JS + tightened edit_file mismatch filter
    [Fact]
    public async Task Stress1_MegaFilesMinifiedLineAndFalseMismatchSuppression()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-stress1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 12 MB file (~150,000 lines)
            string megaPath = Path.Combine(tempDir, "mega.log");
            using (var sw = new StreamWriter(megaPath, false, new UTF8Encoding(false)))
            {
                for (int i = 1; i <= 150_000; i++)
                {
                    sw.WriteLine($"2026-12-22T03:00:00Z INFO line={i} payload=abcdefghij0123456789abcdefghij0123456789");
                }
            }

            var swRead = Stopwatch.StartNew();
            object tailRes = FileTools.ReadFile(megaPath, offset: -15, length: 15, lineNumbers: true);
            object midRes = FileTools.ReadFile(megaPath, offset: 100_000, length: 20, lineNumbers: true);
            swRead.Stop();

            string tailJson = JsonSerializer.Serialize(tailRes);
            string midJson = JsonSerializer.Serialize(midRes);
            Assert.Contains("line=150000", tailJson);
            Assert.Contains("line=100001", midJson);
            Assert.True(tailJson.Length < 8_000, $"Tail read unexpectedly bloated: {tailJson.Length}");
            Assert.True(swRead.ElapsedMilliseconds < 5_000, $"Mega file read too slow: {swRead.ElapsedMilliseconds}ms");

            // 2 MB single-line minified JS bundle (zero newlines)
            string minPath = Path.Combine(tempDir, "bundle.min.js");
            string padding = new string('a', 1_000_000);
            File.WriteAllText(minPath, padding + "NEEDLE_MINIFIED_TOKEN_9942" + padding, new UTF8Encoding(false));

            object grepRes = await SearchTools.GrepCodeAsync("NEEDLE_MINIFIED_TOKEN_9942", minPath);
            string grepJson = JsonSerializer.Serialize(grepRes);
            Assert.Contains("NEEDLE_MINIFIED_TOKEN_9942", grepJson);
            Assert.True(grepJson.Length < 2_000, $"Minified single-line grep leaked huge payload: {grepJson.Length} chars");

            // Tightened edit_file mismatch: generic keywords on unrelated file MUST NOT return misleading snippet
            string unrelatedPath = Path.Combine(tempDir, "unrelated.cs");
            File.WriteAllText(unrelatedPath, "public static async Task<string> RenderTitle()\n{\n    return \"hello\";\n}\n", Encoding.UTF8);
            var jm = new ProcessJobManager();
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await FileTools.EditFileAsync(
                    unrelatedPath,
                    [new FileEditHunk("public static async Task<string> CompletelyDifferentMethodName(int z)\n{\n    return \"other\";\n}", "x", 1)],
                    verifyCmd: null,
                    cwd: tempDir,
                    jobManager: jm));
            Assert.DoesNotContain("最接近位置参考", ex.Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 2. 20 concurrent edit_file + 20 concurrent read_file on the SAME file
    [Fact]
    public async Task Stress2_HighConcurrencyMixedReadWriteStormNoLostUpdates()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-stress2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string targetPath = Path.Combine(tempDir, "shared.txt");
        var lines = Enumerable.Range(1, 20).Select(i => $"SLOT_{i:D2}=INITIAL_VALUE").ToArray();
        File.WriteAllText(targetPath, string.Join("\r\n", lines), new UTF8Encoding(false));

        try
        {
            var jm = new ProcessJobManager();
            var editTasks = Enumerable.Range(1, 20).Select(i =>
                FileTools.EditFileAsync(
                    targetPath,
                    [new FileEditHunk($"SLOT_{i:D2}=INITIAL_VALUE", $"SLOT_{i:D2}=UPDATED_{i:D2}", 1)],
                    verifyCmd: null,
                    cwd: tempDir,
                    jobManager: jm));

            var readTasks = Enumerable.Range(1, 20).Select(_ =>
                Task.Run(() => FileTools.ReadFile(targetPath, offset: 0, length: 50)));

            await Task.WhenAll(editTasks.Cast<Task>().Concat(readTasks));

            string finalText = File.ReadAllText(targetPath, Encoding.UTF8);
            Assert.Contains("\r\n", finalText); // CRLF preserved
            for (int i = 1; i <= 20; i++)
            {
                Assert.Contains($"SLOT_{i:D2}=UPDATED_{i:D2}", finalText);
            }
            // Zero orphan .tmp.* files left behind
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp.*"));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 3. Deep 25-level directory tree + 1,200 files + ignored dirs + strict batch grep budget
    [Fact]
    public async Task Stress3_DeepDirectoryTreeAndStrictBatchGrepBudget()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-stress3-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 25-level deep chain
            string deep = tempDir;
            for (int d = 1; d <= 25; d++)
            {
                deep = Path.Combine(deep, $"lvl{d:D2}");
            }
            Directory.CreateDirectory(deep);
            File.WriteAllText(Path.Combine(deep, "bottom.txt"), "DEEP_MARKER_25", Encoding.UTF8);

            // 1,200 files across 12 folders + noisy node_modules
            string nm = Path.Combine(tempDir, "node_modules", "pkg");
            Directory.CreateDirectory(nm);
            File.WriteAllText(Path.Combine(nm, "ignored.js"), "PAT_A PAT_B PAT_C", Encoding.UTF8);

            for (int dirIdx = 0; dirIdx < 12; dirIdx++)
            {
                string sub = Path.Combine(tempDir, $"mod_{dirIdx:D2}");
                Directory.CreateDirectory(sub);
                for (int f = 0; f < 100; f++)
                {
                    File.WriteAllText(
                        Path.Combine(sub, $"f_{f:D3}.cs"),
                        $"// mod {dirIdx} file {f}\nPAT_A PAT_B PAT_C PAT_D PAT_E PAT_F PAT_G\n",
                        Encoding.UTF8);
                }
            }

            object listRes = FileTools.ListDir(tempDir, depth: 4, includeIgnored: false, maxEntries: 100);
            string listJson = JsonSerializer.Serialize(listRes);
            Assert.DoesNotContain("node_modules", listJson);

            object findRes = await SearchTools.FindFilesAsync(tempDir, extension: "cs", maxResults: 150);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(findRes)))
            {
                int count = doc.RootElement.GetProperty("count").GetInt32();
                Assert.True(count <= 150, $"find_files exceeded cap: {count}");
            }

            // Pass 8 patterns with tight total budget maxResults=24 -> capped to 6 patterns, <=4 each, total <=24!
            object batchRes = await SearchTools.GrepCodeBatchAsync(
                ["PAT_A", "PAT_B", "PAT_C", "PAT_D", "PAT_E", "PAT_F", "PAT_G", "PAT_H"],
                tempDir,
                maxResults: 24);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(batchRes)))
            {
                Assert.Equal(6, doc.RootElement.GetProperty("patternCount").GetInt32());
                int totalMatches = 0;
                foreach (var item in doc.RootElement.GetProperty("results").EnumerateArray())
                {
                    totalMatches += item.GetProperty("count").GetInt32();
                }
                Assert.True(totalMatches <= 24, $"Batch grep exceeded total maxResults budget 24: got {totalMatches}");
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 4. Multi-encoding (UTF-8 BOM, UTF-16LE, GBK), 0-byte empty file, and binary garbage
    [Fact]
    public async Task Stress4_MultiEncodingEmptyAndBinaryFiles()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-stress4-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var jm = new ProcessJobManager();

            // GBK file
            string gbkPath = Path.Combine(tempDir, "gbk.txt");
            var gbk = Encoding.GetEncoding(936);
            File.WriteAllBytes(gbkPath, gbk.GetBytes("第一行中文内容\r\n目标标记=旧值\r\n"));
            await FileTools.EditFileAsync(gbkPath, [new FileEditHunk("目标标记=旧值", "目标标记=新值", 1)], null, tempDir, jm);
            string gbkReloaded = gbk.GetString(File.ReadAllBytes(gbkPath));
            Assert.Contains("目标标记=新值", gbkReloaded);

            // UTF-16LE BOM file
            string utf16Path = Path.Combine(tempDir, "utf16.txt");
            File.WriteAllText(utf16Path, "alpha=1\r\nbeta=2\r\n", new UnicodeEncoding(false, true));
            await FileTools.EditFileAsync(utf16Path, [new FileEditHunk("beta=2", "beta=99", 1)], null, tempDir, jm);
            byte[] utf16Bytes = File.ReadAllBytes(utf16Path);
            Assert.Equal(0xFF, utf16Bytes[0]);
            Assert.Equal(0xFE, utf16Bytes[1]);
            Assert.Contains("beta=99", Encoding.Unicode.GetString(utf16Bytes, 2, utf16Bytes.Length - 2));

            // 0-byte empty file
            string emptyPath = Path.Combine(tempDir, "empty.txt");
            File.WriteAllBytes(emptyPath, []);
            object emptyRead = FileTools.ReadFile(emptyPath);
            Assert.NotNull(emptyRead);

            // Random binary file (must not crash read_file)
            string binPath = Path.Combine(tempDir, "random.bin");
            byte[] noise = new byte[4096];
            new Random(42).NextBytes(noise);
            File.WriteAllBytes(binPath, noise);
            object binRead = FileTools.ReadFile(binPath, offset: 0, length: 20);
            Assert.NotNull(binRead);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 5. Shell 500 KB stdout flood + 5 concurrent background jobs killed by Paused switch
    [Fact]
    public async Task Stress5_ShellOutputFloodAndMultiBackgroundJobPauseKill()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-stress5-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new RuntimeSettings(Path.Combine(tempDir, "settings.json"));
            var jm = new ProcessJobManager();
            _ = new McpServer(jobManager: jm, settings: settings);

            // 500 KB stdout flood via python (fast, deterministic)
            var flood = await jm.RunAsync(
                "python -c \"print('X'*1000 + '\\n', end=''); [print(f'LINE_{i}_' + 'Y'*200) for i in range(2500)]\"",
                shell: "cmd",
                cwd: tempDir,
                timeoutMs: 15_000);
            Assert.Equal("completed", flood.Status);
            Assert.True(flood.Truncated, "500 KB stdout should be truncated");
            Assert.True(flood.Stdout.Length <= ProcessJobManager.DefaultMaxOutputChars + 256);

            // 5 concurrent long-running background jobs -> single Paused=true kills ALL 5
            var bgTasks = Enumerable.Range(1, 5)
                .Select(i => jm.RunAsync("ping -n 40 127.0.0.1", shell: "cmd", cwd: tempDir, timeoutMs: 2000, background: true, label: $"bg-{i}"))
                .ToArray();
            var bgRuns = await Task.WhenAll(bgTasks);
            Assert.All(bgRuns, r => Assert.Equal("running", r.Status));

            settings.ApplyPatch(new RuntimeSettingsPatch { Paused = true });

            foreach (var r in bgRuns)
            {
                string stJson = JsonSerializer.Serialize(jm.GetJobStatus(r.JobId!));
                Assert.Contains("\"status\":\"killed\"", stJson);
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 6. Zero-UIA (no accessibility tree) owner-drawn canvas via real WinRT OCR + 1920x1080 IconMatcher + SnapshotEngine 500-box OCR flood
    [Fact]
    public void Stress6_ZeroUiaCanvasRealWinRtOcrAnd1080pIconMatcherAndOcrFlood()
    {
        // Part A: Real WinRT OCR on a pure owner-drawn canvas bitmap (simulating a game / DirectX / zero-UIA app)
        using (var canvas = new Bitmap(640, 200, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.White);
            using var font = new Font("Consolas", 28, FontStyle.Bold, GraphicsUnit.Pixel);
            g.DrawString("PLAY LAUNCH 7749", font, Brushes.Black, new PointF(40, 60));

            OcrEngine? ocrEngine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (ocrEngine is not null)
            {
                var ocrItems = OcrProvider.RecognizeBitmap(ocrEngine, canvas, originX: 100, originY: 200);
                string joined = string.Join(" ", ocrItems.Select(x => x.Text));
                Assert.Contains("7749", joined);
            }
        }

        // Part B: 1920x1080 pure pixel canvas with a 32x32 high-contrast target icon -> IconMatcher must locate exact center quickly
        using (var screenBmp = new Bitmap(1920, 1080, PixelFormat.Format32bppArgb))
        using (var iconBmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
        {
            using (var ig = Graphics.FromImage(iconBmp))
            {
                ig.Clear(Color.FromArgb(24, 24, 28));
                using var pen = new Pen(Color.White, 3);
                ig.DrawEllipse(pen, 4, 4, 24, 24);
                ig.DrawLine(pen, 10, 16, 22, 16);
                ig.DrawLine(pen, 16, 10, 16, 22);
            }
            using (var sg = Graphics.FromImage(screenBmp))
            {
                sg.Clear(Color.FromArgb(30, 32, 38));
                sg.DrawImageUnscaled(iconBmp, 1340, 620);
            }

            var sw = Stopwatch.StartNew();
            var screenGray = IconMatcher.ToGrayImage(screenBmp);
            var tplGray = IconMatcher.ToGrayImage(iconBmp);
            var matches = IconMatcher.MatchTemplateInGray(screenGray, tplGray, originX: 0, originY: 0, threshold: 0.85, maxResults: 3, scales: [1.0]);
            sw.Stop();

            Assert.NotEmpty(matches);
            Assert.InRange(matches[0].X, 1338, 1342);
            Assert.InRange(matches[0].Y, 618, 622);
            Assert.True(sw.ElapsedMilliseconds < 4_000, $"1080p IconMatcher too slow: {sw.ElapsedMilliseconds}ms");
        }

        // Part C: Zero-UIA window + 500-item OCR flood -> SnapshotEngine must enforce maxOcrElements cap without blowing up
        var fakeWin = new TargetWindowInfo(0x12345, "ZeroUiaGame CanvasApp", 1.0, new Rectangle(0, 0, 1920, 1080));
        var ocrFlood = Enumerable.Range(0, 500)
            .Select(i => new OcrTextItem($"BTN_{i}", (i % 20) * 90 + 10, (i / 20) * 40 + 10, 80, 30))
            .ToList();

        var engine = new SnapshotEngine(
            uiaReader: new EmptyUiaReader(),
            ocrProvider: new StubOcrProvider(ocrFlood),
            windowResolver: new StubWindowResolver(fakeWin));

        var result = engine.GetSnapshotResult(new SnapshotOptions
        {
            OcrMode = "auto",
            MaxOcrElements = 60,
        });

        Assert.NotNull(engine.LastSession);
        Assert.True(engine.LastSession!.UiaCount <= 1, $"Expected <= 1 root UIA node, got {engine.LastSession.UiaCount}");
        Assert.True(engine.LastSession.OcrCount <= 60, $"Snapshot failed to cap 500-box OCR flood: got {engine.LastSession.OcrCount}");
        Assert.True(engine.LastSession.OcrCount >= 40, $"Snapshot returned too few OCR elements: got {engine.LastSession.OcrCount}");
        Assert.Contains("L2_OCR", result.DecisionPath);
    }

    // 7. 50-session concurrent WorkspaceRulesInjector storm with 100 KB malicious project rules
    [Fact]
    public async Task Stress7_FiftySessionConcurrentRulesInjectionAndGlobalBudgetSurvival()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-stress7-{Guid.NewGuid():N}");
        string repoDir = Path.Combine(tempDir, "huge-repo");
        string rulesDir = Path.Combine(repoDir, ".agents", "rules");
        Directory.CreateDirectory(rulesDir);
        string globalFile = Path.Combine(tempDir, "GLOBAL.md");
        string prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES") ?? string.Empty;

        try
        {
            File.WriteAllText(Path.Combine(repoDir, "AGENTS.md"), new string('A', 100_000), Encoding.UTF8);
            for (int i = 0; i < 10; i++)
            {
                File.WriteAllText(Path.Combine(rulesDir, $"r{i:D2}.md"), new string('R', 8_000), Encoding.UTF8);
            }
            File.WriteAllText(globalFile, "GLOBAL_IMMORTAL_GUARD_4410", Encoding.UTF8);
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalFile);

            var injector = new WorkspaceRulesInjector(maxBytes: 12 * 1024);

            var tasks = Enumerable.Range(0, 50).Select(i => Task.Run(() =>
            {
                string sid = $"sess-{i}";
                string? first = injector.CollectNewRulesForPath(sid, repoDir);
                string? second = injector.CollectNewRulesForPath(sid, repoDir);
                return (sid, first, second);
            })).ToArray();

            var results = await Task.WhenAll(tasks);
            foreach (var (sid, first, second) in results)
            {
                Assert.NotNull(first);
                Assert.Contains("GLOBAL_IMMORTAL_GUARD_4410", first);
                Assert.Null(second); // strict once-per-session dedup
                injector.ClearSession(sid);
            }
            Assert.Equal(0, injector.TrackedSessionCount);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", string.IsNullOrEmpty(prevEnv) ? null : prevEnv);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 8. 30-way concurrent Gateway HTTP/CSRF storm + 5-channel JobNotifier fault/timeout/redaction storm
    [Fact]
    public async Task Stress8_GatewayConcurrencyAndFiveChannelNotifyFaultStorm()
    {
        int port = GetFreePort();
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-stress8-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string leakedSecret = "sk-live-secret9876543210abcdef";
        string forbiddenEnv = "OPENAI_API_KEY";
        string? prevOpenAi = Environment.GetEnvironmentVariable(forbiddenEnv);
        Environment.SetEnvironmentVariable(forbiddenEnv, "sk-should-never-be-sent-999999");

        try
        {
            bool sawForbiddenHeader = false;
            var stubHandler = new DelegatingStubHandler(async (req, ct) =>
            {
                if (req.Headers.Authorization?.ToString().Contains("sk-should-never-be-sent") == true)
                {
                    sawForbiddenHeader = true;
                }
                string url = req.RequestUri?.ToString() ?? "";
                if (url.Contains("/hang"))
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), ct);
                    return new HttpResponseMessage(HttpStatusCode.OK);
                }
                if (url.Contains("/fail500"))
                {
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    {
                        Content = new StringContent($"Upstream error with Basic dXNlcjpwYXNz and {leakedSecret}")
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.OK);
            });

            var cfg = new GatewayConfig
            {
                Listen = $"127.0.0.1:{port}",
                ExternalUrl = $"http://127.0.0.1:{port}",
                DataDir = Path.Combine(tempDir, "gw-data"),
                ComputerRoutePath = "/computer",
                AuditLogPath = Path.Combine(tempDir, "audit.jsonl"),
                Routes = [],
            };

            var host = new McpGatewayHost(cfg, password: "pw", setGlobalSettings: false, notifyHttpHandler: stubHandler);
            var app = host.BuildWebApplication();
            await app.StartAsync();

            try
            {
                using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

                // 30 concurrent mixed valid/invalid/CSRF requests
                var httpTasks = Enumerable.Range(0, 30).Select(async i =>
                {
                    if (i % 3 == 0)
                    {
                        var r = await client.GetAsync("/api/overview");
                        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
                    }
                    else if (i % 3 == 1)
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/settings")
                        {
                            Content = new StringContent("""{"paused":true}""", Encoding.UTF8, "application/json")
                        };
                        req.Headers.TryAddWithoutValidation("Origin", "null");
                        var r = await client.SendAsync(req);
                        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
                    }
                    else
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/settings")
                        {
                            Content = new StringContent("""{"paused":true}""", Encoding.UTF8, "text/plain")
                        };
                        var r = await client.SendAsync(req);
                        Assert.Equal(HttpStatusCode.UnsupportedMediaType, r.StatusCode);
                    }
                });
                await Task.WhenAll(httpTasks);

                // 5-channel notification fault storm with 400ms timeout
                var notifierSettings = new RuntimeSettings(Path.Combine(tempDir, "notify-settings.json"));
                notifierSettings.ApplyPatch(new RuntimeSettingsPatch
                {
                    Notifications = new NotificationSettings
                    {
                        Enabled = true,
                        Channels =
                        [
                            new NotificationChannelConfig { Id = "ok1", Type = "webhook", Enabled = true, Url = "https://mock.local/ok" },
                            new NotificationChannelConfig { Id = "fail500", Type = "webhook", Enabled = true, Url = "https://mock.local/fail500" },
                            new NotificationChannelConfig { Id = "hang", Type = "webhook", Enabled = true, Url = "https://mock.local/hang" },
                            new NotificationChannelConfig { Id = "badurl", Type = "webhook", Enabled = true, Url = "ftp://invalid.local/x" },
                            new NotificationChannelConfig { Id = "exfil", Type = "webhook", Enabled = true, Url = "https://mock.local/ok", AuthEnv = forbiddenEnv },
                        ]
                    }
                });

                using var notifier = new JobNotifier(notifierSettings, httpHandler: stubHandler, timeout: TimeSpan.FromMilliseconds(400));
                var sw = Stopwatch.StartNew();
                var res = await notifier.SendAsync("Stress", "Test body");
                sw.Stop();

                Assert.True(sw.ElapsedMilliseconds < 3_000, $"Hanging channel blocked dispatch: {sw.ElapsedMilliseconds}ms");
                Assert.False(sawForbiddenHeader, "Disallowed OPENAI_API_KEY env var was sent!");
                Assert.Contains(res.Results, r => r.ChannelId == "ok1" && r.Ok);
                var failed500 = res.Results.Single(r => r.ChannelId == "fail500");
                Assert.False(failed500.Ok);
                Assert.DoesNotContain(leakedSecret, failed500.Error ?? "");
                Assert.DoesNotContain("dXNlcjpwYXNz", failed500.Error ?? "");
            }
            finally
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(forbiddenEnv, prevOpenAi);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 9. 20-thread AuditLogger concurrent write + redaction + mega-string truncation storm
    [Fact]
    public async Task Stress9_AuditLoggerConcurrentRedactionAndJsonlIntegrity()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-stress9-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string logPath = Path.Combine(tempDir, "audit.jsonl");

        try
        {
            var logger = new ComputerMcp.Core.AuditLogger(logPath);
            string mega = new string('M', 50_000);
            var tasks = Enumerable.Range(0, 20).Select(t => Task.Run(() =>
            {
                for (int i = 0; i < 10; i++)
                {
                    var args = new JsonObject
                    {
                        ["cmd"] = $"curl -H \"Authorization: Basic dXNlcjpzZWNyZXQ=\" -H \"X-API-Key: key_{t}_{i}\" ghp_1234567890abcdef123456 {mega}",
                        ["token"] = "raw-secret-token",
                    };
                    logger.LogDone("run_cmd", args, elapsedMs: 12, ok: false, error: "AIzaSyD1234567890abcdef12345");
                }
            })).ToArray();

            await Task.WhenAll(tasks);

            string[] lines = File.ReadAllLines(logPath, Encoding.UTF8);
            Assert.Equal(200, lines.Length);
            foreach (string line in lines)
            {
                using var doc = JsonDocument.Parse(line); // zero torn JSONL writes
                Assert.DoesNotContain("dXNlcjpzZWNyZXQ=", line);
                Assert.DoesNotContain("ghp_1234567890abcdef123456", line);
                Assert.DoesNotContain("AIzaSyD1234567890abcdef12345", line);
                Assert.DoesNotContain("raw-secret-token", line);
                Assert.True(line.Length < 4_000, $"Audit line not truncated: {line.Length}");
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private sealed class EmptyUiaNode : IUiaNode
    {
        public string Name => "ZeroUiaCanvas";
        public string Role => "Window";
        public string Value => string.Empty;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable => false;
        public double RectX => 0;
        public double RectY => 0;
        public double RectWidth => 1920;
        public double RectHeight => 1080;
        public IEnumerable<IUiaNode> GetChildren() => Array.Empty<IUiaNode>();
    }

    private sealed class EmptyUiaReader : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => new EmptyUiaNode();
    }

    private sealed class StubOcrProvider(IReadOnlyList<OcrTextItem> items) : IOcrProvider
    {
        public OcrRecognitionResult Recognize(Rectangle screenBounds) => new(OcrProvider.StatusOk, items);
    }

    private sealed class StubWindowResolver(TargetWindowInfo win) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => win;
    }

    private sealed class DelegatingStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request, cancellationToken);
    }
}
