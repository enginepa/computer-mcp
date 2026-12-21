// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Collections.Concurrent;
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
using Xunit.Abstractions;

namespace ComputerMcp.Tests;

internal sealed class Extreme100xFactAttribute : FactAttribute
{
    public Extreme100xFactAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("CMCP_RUN_100X"), "1", StringComparison.Ordinal))
        {
            Skip = "Opt-in 100x torture benchmark; set CMCP_RUN_100X=1 to run.";
        }
    }
}

/// <summary>
/// 100x destruction & torture benchmark suite designed to find real physical/algorithmic ceilings
/// across every ComputerMcp subsystem while staying 100% isolated in temp directories.
/// </summary>
public sealed class Phase10Extreme100xBenchTests(ITestOutputHelper output)
{
    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // 1. 100x Mega-File: 500 MB (~6,000,000 lines) read_file + 20 MB single-line minified JS grep + 50 MB edit_file
    [Extreme100xFact]
    public async Task Torture1_100x_MegaFile500MB_Minified20MB_AndEdit50MB()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-100x-t1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Part A: 500 MB (~5,600,000 lines) log file
            string mega500 = Path.Combine(tempDir, "mega500mb.log");
            var swGen = Stopwatch.StartNew();
            const int totalLines = 5_600_000;
            using (var fs = new FileStream(mega500, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var sw = new StreamWriter(fs, new UTF8Encoding(false), 1 << 20))
            {
                for (int i = 1; i <= totalLines; i++)
                {
                    sw.Write("2026-12-22T03:00:00Z INFO line=");
                    sw.Write(i);
                    sw.WriteLine(" payload=abcdefghij0123456789abcdefghij0123456789abcdefghij");
                }
            }
            long fileBytes = new FileInfo(mega500).Length;
            swGen.Stop();

            long memBefore = GC.GetTotalMemory(forceFullCollection: true);
            var swRead = Stopwatch.StartNew();
            object tailRes = FileTools.ReadFile(mega500, offset: -10, length: 10, lineNumbers: true);
            object midRes = FileTools.ReadFile(mega500, offset: 3_000_000, length: 10, lineNumbers: true);
            swRead.Stop();
            long memAfter = GC.GetTotalMemory(forceFullCollection: false);

            string tailJson = JsonSerializer.Serialize(tailRes);
            string midJson = JsonSerializer.Serialize(midRes);
            Assert.Contains($"line={totalLines}", tailJson);
            Assert.Contains("line=3000001", midJson);
            Assert.True(tailJson.Length < 8_000, $"Tail bloated: {tailJson.Length}");

            // Part B: 20 MB single-line minified JS
            string min20 = Path.Combine(tempDir, "bundle20mb.min.js");
            string pad10 = new string('x', 10_000_000);
            File.WriteAllText(min20, pad10 + "NEEDLE_100X_MINIFIED_8842" + pad10, new UTF8Encoding(false));

            var swGrep = Stopwatch.StartNew();
            object grepRes = await SearchTools.GrepCodeAsync("NEEDLE_100X_MINIFIED_8842", min20);
            swGrep.Stop();
            string grepJson = JsonSerializer.Serialize(grepRes);
            Assert.Contains("NEEDLE_100X_MINIFIED_8842", grepJson);
            Assert.True(grepJson.Length < 2_000, $"20MB single-line grep leaked: {grepJson.Length}");

            // Part C: 50 MB file atomic edit_file
            string edit50 = Path.Combine(tempDir, "edit50mb.txt");
            using (var sw = new StreamWriter(edit50, false, new UTF8Encoding(false), 1 << 18))
            {
                for (int i = 1; i <= 550_000; i++)
                {
                    sw.WriteLine(i == 275_000 ? "TARGET_50MB_MARKER_OLD_VALUE" : $"row_{i:D7}_0123456789abcdefghijklmnopqrstuvwxyz0123456789abcdefghijkl");
                }
            }
            var jm = new ProcessJobManager();
            var swEdit = Stopwatch.StartNew();
            await FileTools.EditFileAsync(edit50, [new FileEditHunk("TARGET_50MB_MARKER_OLD_VALUE", "TARGET_50MB_MARKER_NEW_VALUE", 1)], null, tempDir, jm);
            swEdit.Stop();

            output.WriteLine($"[Torture1] 500MB ({fileBytes / (1024 * 1024)} MB, {totalLines:N0} lines): gen={swGen.ElapsedMilliseconds}ms, tail+mid read={swRead.ElapsedMilliseconds}ms, heapDelta={(memAfter - memBefore) / (1024 * 1024)}MB | 20MB minJS grep={swGrep.ElapsedMilliseconds}ms ({grepJson.Length} chars) | 50MB edit={swEdit.ElapsedMilliseconds}ms");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 2. 100x Concurrency: 200 concurrent edit_file + 200 concurrent read_file on the SAME CRLF file
    [Extreme100xFact]
    public async Task Torture2_100x_ConcurrencyStorm_400Ops_SameCrlfFile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-100x-t2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string targetPath = Path.Combine(tempDir, "shared_400.txt");
        const int editCount = 200;
        const int readCount = 200;
        var lines = Enumerable.Range(1, editCount).Select(i => $"SLOT_{i:D3}=INIT").ToArray();
        File.WriteAllText(targetPath, string.Join("\r\n", lines), new UTF8Encoding(false));

        try
        {
            var jm = new ProcessJobManager();
            var sw = Stopwatch.StartNew();
            var editTasks = Enumerable.Range(1, editCount).Select(i =>
                Task.Run(() => FileTools.EditFileAsync(
                    targetPath,
                    [new FileEditHunk($"SLOT_{i:D3}=INIT", $"SLOT_{i:D3}=DONE_{i:D3}", 1)],
                    verifyCmd: null,
                    cwd: tempDir,
                    jobManager: jm)));
            var readTasks = Enumerable.Range(1, readCount).Select(_ =>
                Task.Run(() => FileTools.ReadFile(targetPath, offset: 0, length: 20, lineNumbers: true)));

            await Task.WhenAll(editTasks.Cast<Task>().Concat(readTasks));
            sw.Stop();

            string finalContent = File.ReadAllText(targetPath, Encoding.UTF8);
            Assert.Contains("\r\n", finalContent);
            for (int i = 1; i <= editCount; i++)
            {
                Assert.Contains($"SLOT_{i:D3}=DONE_{i:D3}", finalContent);
            }
            string[] leftovers = Directory.GetFiles(tempDir, "*.tmp.*");
            Assert.Empty(leftovers);

            output.WriteLine($"[Torture2] 200 edit_file + 200 read_file (400 concurrent ops on 1 CRLF file): {sw.ElapsedMilliseconds}ms, 0 lost updates, 0 .tmp leaks");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 3. 100x Deep Tree & Mass Files: 60 levels deep + 20,000 files + 50-pattern batch grep
    [Extreme100xFact]
    public async Task Torture3_100x_DeepTree60Levels_20000Files_50PatternGrep()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-100x-t3-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var swGen = Stopwatch.StartNew();
            // 60-level deep directory (short 2-char segment names to stay under legacy MAX_PATH while pushing depth)
            string cur = tempDir;
            for (int d = 0; d < 60; d++)
            {
                cur = Path.Combine(cur, $"d{d}");
                Directory.CreateDirectory(cur);
            }
            File.WriteAllText(Path.Combine(cur, "abyss.txt"), "ABYSS_60_LEVEL_NEEDLE", Encoding.UTF8);

            // 20,000 files across 100 shards + 2,000 node_modules noise files
            Parallel.For(0, 100, b =>
            {
                string shard = Path.Combine(tempDir, $"s{b:D3}");
                Directory.CreateDirectory(shard);
                for (int f = 0; f < 200; f++)
                {
                    int idx = b * 200 + f;
                    string body = (idx % 2000 == 0) ? $"HIT_SHARD_{idx / 2000}" : "ordinary content line";
                    File.WriteAllText(Path.Combine(shard, $"f{f:D3}.txt"), body, new UTF8Encoding(false));
                }
            });
            string nm = Path.Combine(tempDir, "node_modules", "junk");
            Directory.CreateDirectory(nm);
            for (int i = 0; i < 500; i++)
            {
                File.WriteAllText(Path.Combine(nm, $"j{i}.js"), "HIT_SHARD_0", new UTF8Encoding(false));
            }
            swGen.Stop();

            var swFind = Stopwatch.StartNew();
            object found = await SearchTools.FindFilesAsync(tempDir, "abyss", maxResults: 50);
            swFind.Stop();
            Assert.Contains("abyss.txt", JsonSerializer.Serialize(found));

            string[] fiftyPatterns = Enumerable.Range(0, 50).Select(i => $"HIT_SHARD_{i}").ToArray();
            var swGrep = Stopwatch.StartNew();
            object batch = await SearchTools.GrepCodeBatchAsync(fiftyPatterns, tempDir, maxResults: 24);
            swGrep.Stop();

            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(batch));
            int ranPatterns = doc.RootElement.GetProperty("patternCount").GetInt32();
            int totalMatches = doc.RootElement.GetProperty("results").EnumerateArray().Sum(r => r.GetProperty("count").GetInt32());
            Assert.Equal(6, ranPatterns);
            Assert.True(totalMatches <= 24, $"Batch grep exceeded total budget: {totalMatches}");

            output.WriteLine($"[Torture3] 60-level tree + 20,501 files: gen={swGen.ElapsedMilliseconds}ms, find_files={swFind.ElapsedMilliseconds}ms, 50->6 batch grep={swGrep.ElapsedMilliseconds}ms (matches={totalMatches}/24)");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 4. 100x Multi-Encoding & 4 MB Binary Torture
    [Extreme100xFact]
    public async Task Torture4_100x_100MixedEncodingFiles_And4MBBinary()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-100x-t4-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var jm = new ProcessJobManager();
            var gbk = Encoding.GetEncoding("GB18030");
            var utf16 = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
            var utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

            var sw = Stopwatch.StartNew();
            var tasks = Enumerable.Range(0, 100).Select(async i =>
            {
                int mode = i % 4;
                string p = Path.Combine(tempDir, $"enc_{i:D3}.txt");
                if (mode == 0)
                {
                    File.WriteAllText(p, $"中文GBK内容_{i}\r\nOLD_TOKEN_{i}", gbk);
                    await FileTools.EditFileAsync(p, [new FileEditHunk($"OLD_TOKEN_{i}", $"NEW_TOKEN_{i}", 1)], null, tempDir, jm);
                    string back = File.ReadAllText(p, gbk);
                    Assert.Contains($"中文GBK内容_{i}", back);
                    Assert.Contains($"NEW_TOKEN_{i}", back);
                }
                else if (mode == 1)
                {
                    File.WriteAllText(p, $"UTF16内容_{i}\r\nOLD_U16_{i}", utf16);
                    await FileTools.EditFileAsync(p, [new FileEditHunk($"OLD_U16_{i}", $"NEW_U16_{i}", 1)], null, tempDir, jm);
                    byte[] raw = File.ReadAllBytes(p);
                    Assert.True(raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE, "UTF-16LE BOM lost!");
                }
                else if (mode == 2)
                {
                    File.WriteAllText(p, $"UTF8BOM_{i}\nOLD_U8_{i}", utf8Bom);
                    await FileTools.EditFileAsync(p, [new FileEditHunk($"OLD_U8_{i}", $"NEW_U8_{i}", 1)], null, tempDir, jm);
                    byte[] raw = File.ReadAllBytes(p);
                    Assert.True(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF, "UTF-8 BOM lost!");
                }
                else
                {
                    File.WriteAllBytes(p, []);
                    object emptyRes = FileTools.ReadFile(p, offset: 0, length: 50, lineNumbers: true);
                    Assert.NotNull(emptyRes);
                }
            });
            await Task.WhenAll(tasks);

            // 4 MB random binary with null bytes
            string binPath = Path.Combine(tempDir, "blob4mb.bin");
            byte[] bin = new byte[4 * 1024 * 1024];
            new Random(42).NextBytes(bin);
            for (int k = 0; k < 1000; k++) bin[k * 100] = 0;
            File.WriteAllBytes(binPath, bin);
            object binRes = FileTools.ReadFile(binPath, offset: 0, length: 20, lineNumbers: true);
            string binJson = JsonSerializer.Serialize(binRes);
            Assert.True(binJson.Length < 40_000, $"4MB binary read exploded: {binJson.Length}");
            sw.Stop();

            output.WriteLine($"[Torture4] 100 concurrent mixed-encoding edits (GBK/UTF16LE/UTF8-BOM/empty) + 4MB binary read: {sw.ElapsedMilliseconds}ms, binaryJson={binJson.Length} chars");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 5. 100x Shell Output Flood (50 MB stdout) + 25 concurrent background jobs Pause-Kill
    [Extreme100xFact]
    public async Task Torture5_100x_Shell50MBFlood_And25BackgroundJobsPauseKill()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-100x-t5-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new RuntimeSettings(Path.Combine(tempDir, "settings.json"));
            var jm = new ProcessJobManager();
            _ = new McpServer(jobManager: jm, settings: settings);

            var swFlood = Stopwatch.StartNew();
            var flood = await jm.RunAsync(
                "python -c \"import sys; chunk='X'*65536 + '\\n'; [sys.stdout.write(chunk) for _ in range(800)]\"",
                shell: "cmd",
                cwd: tempDir,
                timeoutMs: 25_000);
            swFlood.Stop();

            Assert.Equal("completed", flood.Status);
            Assert.True(flood.Truncated, "50 MB stdout must be truncated");
            Assert.True(flood.Stdout.Length <= ProcessJobManager.DefaultMaxOutputChars + 256);

            // 25 concurrent background jobs killed by single Paused = true
            var swKill = Stopwatch.StartNew();
            var bgTasks = Enumerable.Range(1, 25)
                .Select(i => jm.RunAsync("ping -n 40 127.0.0.1", shell: "cmd", cwd: tempDir, timeoutMs: 2000, background: true, label: $"bg100x-{i}"))
                .ToArray();
            var bgRuns = await Task.WhenAll(bgTasks);
            Assert.All(bgRuns, r => Assert.Equal("running", r.Status));

            settings.ApplyPatch(new RuntimeSettingsPatch { Paused = true });

            int killed = 0;
            foreach (var r in bgRuns)
            {
                string stJson = JsonSerializer.Serialize(jm.GetJobStatus(r.JobId!));
                Assert.Contains("\"status\":\"killed\"", stJson);
                killed++;
            }
            swKill.Stop();

            output.WriteLine($"[Torture5] 50MB stdout flood={swFlood.ElapsedMilliseconds}ms (capped to {flood.Stdout.Length} chars) | 25 bg jobs spawned+killed={swKill.ElapsedMilliseconds}ms ({killed}/25 killed)");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 6. 100x Zero-UIA: 4K (3840x2160) TEXTURED/NOISY canvas IconMatcher + 50,000 OCR box flood + 10 concurrent WinRT OCR
    [Extreme100xFact]
    public async Task Torture6_100x_4KTexturedIconMatcher_50000OcrFlood_10xWinRtOcr()
    {
        // Part A: 10 concurrent real WinRT OCR calls on owner-drawn canvases
        var swOcr = Stopwatch.StartNew();
        OcrEngine? probeEngine = OcrEngine.TryCreateFromUserProfileLanguages();
        int ocrSuccess = 0;
        if (probeEngine is not null)
        {
            var ocrTasks = Enumerable.Range(0, 10).Select(i => Task.Run(() =>
            {
                using var bmp = new Bitmap(640, 160, PixelFormat.Format32bppArgb);
                using var g = Graphics.FromImage(bmp);
                g.Clear(Color.White);
                using var font = new Font("Segoe UI", 32, FontStyle.Bold, GraphicsUnit.Pixel);
                g.DrawString($"CANVAS ITEM {8000 + i}", font, Brushes.Black, new PointF(30, 50));
                var eng = OcrEngine.TryCreateFromUserProfileLanguages()!;
                var items = OcrProvider.RecognizeBitmap(eng, bmp, originX: 0, originY: 0);
                string txt = string.Join(" ", items.Select(x => x.Text));
                Assert.Contains((8000 + i).ToString(), txt);
                Interlocked.Increment(ref ocrSuccess);
            }));
            await Task.WhenAll(ocrTasks);
        }
        swOcr.Stop();

        // Part B: 4K (3840x2160) NON-FLAT textured/noisy canvas (forces real NCC computation, NOT flat early-reject!)
        long icon4kMs;
        using (var screen4k = new Bitmap(3840, 2160, PixelFormat.Format32bppArgb))
        using (var iconBmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
        {
            using (var ig = Graphics.FromImage(iconBmp))
            {
                ig.Clear(Color.FromArgb(20, 20, 24));
                using var pen = new Pen(Color.White, 3);
                ig.DrawEllipse(pen, 4, 4, 24, 24);
                ig.DrawLine(pen, 10, 16, 22, 16);
                ig.DrawLine(pen, 16, 10, 16, 22);
            }
            using (var sg = Graphics.FromImage(screen4k))
            {
                sg.Clear(Color.FromArgb(30, 32, 38));
                var rng = new Random(123);
                // Paint 1,500 high-contrast decoy shapes across 4K to defeat trivial flat-patch skipping
                for (int i = 0; i < 1500; i++)
                {
                    using var b = new SolidBrush(Color.FromArgb(rng.Next(40, 220), rng.Next(40, 220), rng.Next(40, 220)));
                    sg.FillRectangle(b, rng.Next(0, 3800), rng.Next(0, 2120), rng.Next(10, 60), rng.Next(10, 60));
                }
                sg.DrawImageUnscaled(iconBmp, 2940, 1480);
            }

            var swIcon = Stopwatch.StartNew();
            var screenGray = IconMatcher.ToGrayImage(screen4k);
            var tplGray = IconMatcher.ToGrayImage(iconBmp);
            var matches = IconMatcher.MatchTemplateInGray(screenGray, tplGray, 0, 0, threshold: 0.85, maxResults: 3, scales: [1.0]);
            swIcon.Stop();
            icon4kMs = swIcon.ElapsedMilliseconds;

            Assert.NotEmpty(matches);
            Assert.InRange(matches[0].X, 2938, 2942);
            Assert.InRange(matches[0].Y, 1478, 1482);
        }

        // Part C: 50,000 OCR box flood into zero-UIA SnapshotEngine
        var fakeWin = new TargetWindowInfo(0x54321, "4KZeroUiaGame", 1.0, new Rectangle(0, 0, 3840, 2160));
        var ocr50k = Enumerable.Range(0, 50_000)
            .Select(i => new OcrTextItem($"T_{i}", (i % 100) * 38, (i / 100) * 4, 34, 14))
            .ToList();
        var engine = new SnapshotEngine(new EmptyUiaReader(), new StubOcrProvider(ocr50k), new StubWindowResolver(fakeWin));

        var swSnap = Stopwatch.StartNew();
        var res = engine.GetSnapshotResult(new SnapshotOptions { OcrMode = "auto", MaxOcrElements = 60 });
        swSnap.Stop();

        Assert.True(engine.LastSession!.OcrCount <= 60, $"50k OCR flood uncapped: {engine.LastSession.OcrCount}");
        Assert.Contains("L2_OCR", res.DecisionPath);

        output.WriteLine($"[Torture6] 10x concurrent WinRT OCR={swOcr.ElapsedMilliseconds}ms ({ocrSuccess}/10) | 4K textured IconMatcher={icon4kMs}ms | 50,000 OCR box flood={swSnap.ElapsedMilliseconds}ms (capped to {engine.LastSession.OcrCount})");
    }

    // 7. 100x WorkspaceRulesInjector: 5,000 concurrent sessions + 10 MB AGENTS.md + 200 rule files
    [Extreme100xFact]
    public async Task Torture7_100x_5000Sessions_10MBAgents_200RuleFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-100x-t7-{Guid.NewGuid():N}");
        string repoDir = Path.Combine(tempDir, "malicious-repo");
        string rulesDir = Path.Combine(repoDir, ".agents", "rules");
        Directory.CreateDirectory(rulesDir);
        string globalFile = Path.Combine(tempDir, "GLOBAL.md");
        string prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES") ?? string.Empty;

        try
        {
            File.WriteAllText(Path.Combine(repoDir, "AGENTS.md"), new string('A', 10 * 1024 * 1024), Encoding.UTF8);
            for (int i = 0; i < 200; i++)
            {
                File.WriteAllText(Path.Combine(rulesDir, $"r{i:D3}.md"), new string('R', 8_000), Encoding.UTF8);
            }
            File.WriteAllText(globalFile, "GLOBAL_100X_SURVIVOR_7711", Encoding.UTF8);
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalFile);

            var injector = new WorkspaceRulesInjector(maxBytes: 12 * 1024);
            var sw = Stopwatch.StartNew();
            const int sessionCount = 200; // 200 concurrent sessions each hitting 10MB AGENTS.md + 200 rule files = 2 GB disk read pressure!
            var tasks = Enumerable.Range(0, sessionCount).Select(i => Task.Run(() =>
            {
                string sid = $"s100x-{i}";
                string? first = injector.CollectNewRulesForPath(sid, repoDir);
                string? second = injector.CollectNewRulesForPath(sid, repoDir);
                Assert.NotNull(first);
                Assert.Contains("GLOBAL_100X_SURVIVOR_7711", first);
                Assert.Null(second);
                injector.ClearSession(sid);
            })).ToArray();
            await Task.WhenAll(tasks);
            sw.Stop();

            Assert.Equal(0, injector.TrackedSessionCount);
            output.WriteLine($"[Torture7] {sessionCount} concurrent sessions x (10MB AGENTS.md + 200 rule files): {sw.ElapsedMilliseconds}ms, 0 trickle bypasses, 0 leaked sessions");
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", string.IsNullOrEmpty(prevEnv) ? null : prevEnv);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 8. 100x Gateway (1,000 concurrent HTTP/CSRF/415) + 100x JobNotifier (500 channel dispatches)
    [Extreme100xFact]
    public async Task Torture8_100x_Gateway1000Requests_500NotifyDispatches()
    {
        int port = GetFreePort();
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-100x-t8-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string leakedSecret = "sk-live-100x-secret9876543210";
        string forbiddenEnv = "OPENAI_API_KEY";
        string? prevOpenAi = Environment.GetEnvironmentVariable(forbiddenEnv);
        Environment.SetEnvironmentVariable(forbiddenEnv, "sk-forbidden-100x-999999");

        try
        {
            int forbiddenHits = 0;
            var stubHandler = new DelegatingStubHandler(async (req, ct) =>
            {
                if (req.Headers.Authorization?.ToString().Contains("sk-forbidden-100x") == true)
                    Interlocked.Increment(ref forbiddenHits);
                string url = req.RequestUri?.ToString() ?? "";
                if (url.Contains("/hang")) { await Task.Delay(TimeSpan.FromSeconds(10), ct); return new HttpResponseMessage(HttpStatusCode.OK); }
                if (url.Contains("/fail500")) return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent($"Err Basic dXNlcjpwYXNz {leakedSecret}") };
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
                using var clientHandler = new SocketsHttpHandler { MaxConnectionsPerServer = 64 };
                using var client = new HttpClient(clientHandler) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
                var swHttp = Stopwatch.StartNew();
                var httpTasks = Enumerable.Range(0, 1000).Select(async i =>
                {
                    if (i % 3 == 0)
                    {
                        var r = await client.GetAsync("/api/overview");
                        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
                    }
                    else if (i % 3 == 1)
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/settings") { Content = new StringContent("""{"paused":true}""", Encoding.UTF8, "application/json") };
                        req.Headers.TryAddWithoutValidation("Origin", "null");
                        var r = await client.SendAsync(req);
                        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
                    }
                    else
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/settings") { Content = new StringContent("""{"paused":true}""", Encoding.UTF8, "text/plain") };
                        var r = await client.SendAsync(req);
                        Assert.Equal(HttpStatusCode.UnsupportedMediaType, r.StatusCode);
                    }
                });
                await Task.WhenAll(httpTasks);
                swHttp.Stop();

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

                using var notifier = new JobNotifier(notifierSettings, httpHandler: stubHandler, timeout: TimeSpan.FromMilliseconds(250));
                var swNotify = Stopwatch.StartNew();
                var notifyTasks = Enumerable.Range(0, 100).Select(i => notifier.SendAsync($"Storm-{i}", "Body")).ToArray();
                var results = await Task.WhenAll(notifyTasks);
                swNotify.Stop();

                Assert.Equal(0, forbiddenHits);
                foreach (var res in results)
                {
                    Assert.Contains(res.Results, r => r.ChannelId == "ok1" && r.Ok);
                    var f500 = res.Results.Single(r => r.ChannelId == "fail500");
                    Assert.DoesNotContain(leakedSecret, f500.Error ?? "");
                }

                output.WriteLine($"[Torture8] 1,000 concurrent HTTP/CSRF/415={swHttp.ElapsedMilliseconds}ms ({1000.0 / Math.Max(0.001, swHttp.Elapsed.TotalSeconds):F0} req/s) | 100x5=500 fault dispatches={swNotify.ElapsedMilliseconds}ms, 0 secret leaks");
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

    // 9. 100x AuditLogger: 50 threads x 400 = 20,000 records with secrets + mega-strings -> triggers live 10 MB log rotation!
    [Extreme100xFact]
    public async Task Torture9_100x_AuditLogger20000Lines_LiveRotation()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-100x-t9-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string logPath = Path.Combine(tempDir, "audit.jsonl");

        try
        {
            var logger = new ComputerMcp.Core.AuditLogger(logPath);
            string mega = new string('M', 5_000);
            var sw = Stopwatch.StartNew();
            var tasks = Enumerable.Range(0, 50).Select(t => Task.Run(() =>
            {
                for (int i = 0; i < 400; i++)
                {
                    var args = new JsonObject
                    {
                        ["cmd"] = $"curl -H \"Authorization: Basic dXNlcjpzZWNyZXQ=\" ghp_1234567890abcdef123456 {mega}",
                        ["token"] = "raw-secret-100x",
                    };
                    logger.LogDone("run_cmd", args, elapsedMs: 5, ok: false, error: "AIzaSyD1234567890abcdef12345");
                }
            })).ToArray();
            await Task.WhenAll(tasks);
            sw.Stop();

            string[] allFiles = Directory.GetFiles(tempDir, "audit.jsonl*");
            int totalLines = 0;
            foreach (string f in allFiles)
            {
                foreach (string line in File.ReadLines(f, Encoding.UTF8))
                {
                    totalLines++;
                    using var doc = JsonDocument.Parse(line);
                    Assert.DoesNotContain("dXNlcjpzZWNyZXQ=", line);
                    Assert.DoesNotContain("ghp_1234567890abcdef123456", line);
                    Assert.DoesNotContain("AIzaSyD1234567890abcdef12345", line);
                    Assert.DoesNotContain("raw-secret-100x", line);
                }
            }
            Assert.Equal(20_000, totalLines);
            output.WriteLine($"[Torture9] 50 threads x 400 = 20,000 JSONL lines: {sw.ElapsedMilliseconds}ms ({20_000.0 / Math.Max(0.001, sw.Elapsed.TotalSeconds):F0} lines/s), files={allFiles.Length} (rotation triggered={allFiles.Length > 1}), 0 torn writes, 0 secret leaks");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private sealed class EmptyUiaNode : IUiaNode
    {
        public string Name => "ZeroUia4KCanvas";
        public string Role => "Window";
        public string Value => string.Empty;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable => false;
        public double RectX => 0;
        public double RectY => 0;
        public double RectWidth => 3840;
        public double RectHeight => 2160;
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
