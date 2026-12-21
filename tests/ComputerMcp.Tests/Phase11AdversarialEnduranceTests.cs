// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
using ComputerMcp.L1;
using Xunit;
using Xunit.Abstractions;

namespace ComputerMcp.Tests;

internal sealed class Endurance10000xFactAttribute : FactAttribute
{
    public Endurance10000xFactAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("CMCP_RUN_10000X"), "1", StringComparison.Ordinal))
        {
            Skip = "Opt-in 10000x adversarial & endurance suite; set CMCP_RUN_10000X=1 to run.";
        }
    }
}

/// <summary>
/// 10,000x-grade adversarial & endurance tests targeting real algorithmic, protocol, and 64-bit
/// boundaries without damaging host SSD or exhausting OS PID tables:
/// 1. ReDoS catastrophic backtracking + >260-char Windows long path + malformed Unicode/NULs
/// 2. AuditLogger full 10MB x 5 rotation + oldest-shard eviction cycle (~75 MB written across 40 threads)
/// 3. Gateway 10,000-request endurance run with GC heap & OS handle leak checks
/// 4. >2 GB (past int.MaxValue) single-file 64-bit streaming read & tail check
/// </summary>
public sealed class Phase11AdversarialEnduranceTests(ITestOutputHelper output)
{
    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // 1. ReDoS bomb + >260-char Windows long path + malformed Unicode / ZWJ / NULs
    [Endurance10000xFact]
    public async Task Endurance1_ReDoS_LongPathOver260_MalformedUnicodeAndNulls()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-10kx-e1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Part A: ReDoS catastrophic backtracking regex against worst-case input
            string redosFile = Path.Combine(tempDir, "redos.txt");
            File.WriteAllText(redosFile, new string('a', 45) + "!\nSAFE_LINE_999\n", new UTF8Encoding(false));

            var swRedos = Stopwatch.StartNew();
            object redosRes = await SearchTools.GrepCodeAsync("(a+)+$", redosFile);
            swRedos.Stop();
            Assert.NotNull(redosRes);
            Assert.True(swRedos.ElapsedMilliseconds < 5_000, $"ReDoS regex stalled grep_code: {swRedos.ElapsedMilliseconds}ms");

            // Part B: >260-char Windows long path (320+ chars)
            string longDir = tempDir;
            for (int i = 0; i < 12; i++)
            {
                longDir = Path.Combine(longDir, $"long_segment_folder_{i:D2}");
            }
            string longFile = Path.Combine(longDir, "deep_long_path_target.txt");
            Assert.True(longFile.Length > 300, $"Expected >300 char path, got {longFile.Length}");

            // WriteFile + ReadFile + EditFile + GrepCode on >300-char path
            var swLong = Stopwatch.StartNew();
            FileTools.WriteFile(longFile, "LONG_PATH_BEFORE_VALUE\nSECOND_LINE\n");
            var jm = new ProcessJobManager();
            await FileTools.EditFileAsync(longFile, [new FileEditHunk("LONG_PATH_BEFORE_VALUE", "LONG_PATH_AFTER_VALUE", 1)], null, tempDir, jm);
            string readLong = JsonSerializer.Serialize(FileTools.ReadFile(longFile, 0, 10, true));
            swLong.Stop();
            Assert.Contains("LONG_PATH_AFTER_VALUE", readLong);

            // Part C: Malformed UTF-8 bytes + NUL bytes + ZWJ emoji + zero-width space
            string weirdFile = Path.Combine(tempDir, "weird_unicode.txt");
            var rawBytes = new List<byte>();
            rawBytes.AddRange(Encoding.UTF8.GetBytes("HEADER_\u200B_ZWJ_👨‍👩‍👧‍👦_START\n"));
            rawBytes.AddRange([0xFF, 0xFE, 0x00, 0x80, 0xC0, 0xAF]); // invalid UTF-8 + NUL
            rawBytes.AddRange(Encoding.UTF8.GetBytes("\nTARGET_WEIRD_MARKER_777\n"));
            File.WriteAllBytes(weirdFile, rawBytes.ToArray());

            string weirdRead = JsonSerializer.Serialize(FileTools.ReadFile(weirdFile, 0, 20, true));
            Assert.Contains("TARGET_WEIRD_MARKER_777", weirdRead);

            output.WriteLine($"[Endurance1] ReDoS (a+)+$={swRedos.ElapsedMilliseconds}ms | LongPath ({longFile.Length} chars) R/W/Edit={swLong.ElapsedMilliseconds}ms | Malformed Unicode+NUL OK");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 2. AuditLogger full 10MB x 5 rotation + oldest-shard eviction cycle (~70+ MB written across 40 threads)
    [Endurance10000xFact]
    public async Task Endurance2_AuditLogger_Full10MBx5RotationEvictionCycle()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-10kx-e2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string logPath = Path.Combine(tempDir, "audit.jsonl");

        try
        {
            var logger = new ComputerMcp.Core.AuditLogger(logPath);
            // Each serialized line is ~650 bytes after truncation; 110,000 lines ≈ 71.5 MB -> forces >= 7 rotations (> 10MB x 5!)
            string payload = new string('P', 1200);
            const int threads = 40;
            const int perThread = 2_750; // 110,000 total records
            var sw = Stopwatch.StartNew();

            var tasks = Enumerable.Range(0, threads).Select(t => Task.Run(() =>
            {
                for (int i = 0; i < perThread; i++)
                {
                    var args = new JsonObject
                    {
                        ["cmd"] = $"curl -H \"Authorization: Basic dXNlcjpzZWNyZXQ=\" ghp_1234567890abcdef123456 {payload}",
                        ["token"] = "raw-10kx-secret",
                    };
                    logger.LogDone("run_cmd", args, elapsedMs: 3, ok: true);
                }
            })).ToArray();
            await Task.WhenAll(tasks);
            sw.Stop();

            string[] files = Directory.GetFiles(tempDir, "audit.jsonl*");
            long totalDiskBytes = files.Sum(f => new FileInfo(f).Length);
            int verifiedLines = 0;
            foreach (string f in files)
            {
                foreach (string line in File.ReadLines(f, Encoding.UTF8))
                {
                    verifiedLines++;
                    using var doc = JsonDocument.Parse(line);
                    Assert.DoesNotContain("dXNlcjpzZWNyZXQ=", line);
                    Assert.DoesNotContain("ghp_1234567890abcdef123456", line);
                    Assert.DoesNotContain("raw-10kx-secret", line);
                }
            }

            Assert.True(files.Length <= 6, $"Rotation exceeded max 10MB x 5 + active (6 files): got {files.Length}");
            Assert.True(files.Length >= 5, $"Expected full rotation cycle (>=5 files), got {files.Length}");
            Assert.True(totalDiskBytes <= 66L * 1024 * 1024, $"Disk cap exceeded: {totalDiskBytes / (1024 * 1024)} MB");

            output.WriteLine($"[Endurance2] 110,000 JSONL records across 40 threads: {sw.ElapsedMilliseconds}ms ({110_000.0 / Math.Max(0.001, sw.Elapsed.TotalSeconds):F0} lines/s) | files={files.Length}/6, disk={totalDiskBytes / (1024 * 1024)}MB, verifiedLines={verifiedLines:N0}, 0 torn writes, 0 secret leaks");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 3. Gateway 10,000-request endurance run with GC heap & OS handle leak checks
    [Endurance10000xFact]
    public async Task Endurance3_Gateway_10000Requests_MemoryAndHandleLeakCheck()
    {
        int port = GetFreePort();
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-10kx-e3-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var cfg = new GatewayConfig
            {
                Listen = $"127.0.0.1:{port}",
                ExternalUrl = $"http://127.0.0.1:{port}",
                DataDir = Path.Combine(tempDir, "gw-data"),
                ComputerRoutePath = "/computer",
                AuditLogPath = Path.Combine(tempDir, "audit.jsonl"),
                Routes = [],
            };

            var host = new McpGatewayHost(cfg, password: "pw", setGlobalSettings: false);
            var app = host.BuildWebApplication();
            await app.StartAsync();

            try
            {
                using var handler = new SocketsHttpHandler { MaxConnectionsPerServer = 64 };
                using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

                // Warmup 200 requests
                for (int w = 0; w < 200; w++)
                {
                    using var r = await client.GetAsync("/api/overview");
                    Assert.Equal(HttpStatusCode.OK, r.StatusCode);
                }

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long heapBefore = GC.GetTotalMemory(forceFullCollection: true);
                int handlesBefore = Process.GetCurrentProcess().HandleCount;

                const int totalReqs = 10_000;
                const int workers = 32;
                int completed = 0;
                var sw = Stopwatch.StartNew();

                var workerTasks = Enumerable.Range(0, workers).Select(w => Task.Run(async () =>
                {
                    int slice = totalReqs / workers;
                    for (int i = 0; i < slice; i++)
                    {
                        int kind = (w * slice + i) % 4;
                        if (kind == 0)
                        {
                            using var r = await client.GetAsync("/api/overview");
                            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
                        }
                        else if (kind == 1)
                        {
                            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/settings")
                            {
                                Content = new StringContent("""{"paused":true}""", Encoding.UTF8, "application/json")
                            };
                            req.Headers.TryAddWithoutValidation("Origin", "null");
                            using var r = await client.SendAsync(req);
                            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
                        }
                        else if (kind == 2)
                        {
                            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/settings")
                            {
                                Content = new StringContent("""{"paused":true}""", Encoding.UTF8, "text/plain")
                            };
                            using var r = await client.SendAsync(req);
                            Assert.Equal(HttpStatusCode.UnsupportedMediaType, r.StatusCode);
                        }
                        else
                        {
                            using var r = await client.GetAsync("/computer");
                            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
                        }
                        Interlocked.Increment(ref completed);
                    }
                })).ToArray();
                await Task.WhenAll(workerTasks);
                sw.Stop();

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long heapAfter = GC.GetTotalMemory(forceFullCollection: true);
                int handlesAfter = Process.GetCurrentProcess().HandleCount;

                long heapDeltaMb = (heapAfter - heapBefore) / (1024 * 1024);
                int handleDelta = handlesAfter - handlesBefore;

                Assert.True(heapDeltaMb < 64, $"Potential managed memory leak: +{heapDeltaMb} MB after {completed} requests");
                Assert.True(handleDelta < 200, $"Potential OS handle leak: +{handleDelta} handles after {completed} requests");

                output.WriteLine($"[Endurance3] {completed:N0} requests across {workers} workers: {sw.ElapsedMilliseconds}ms ({completed / Math.Max(0.001, sw.Elapsed.TotalSeconds):F0} req/s) | heapDelta={heapDeltaMb:+#;-#;0}MB | handleDelta={handleDelta:+#;-#;0}");
            }
            finally
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // 4. >2 GB (past int.MaxValue) single-file 64-bit streaming read & tail
    [Endurance10000xFact]
    public void Endurance4_Over2GB_SingleFile_64BitStreamingReadAndTail()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-10kx-e4-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string hugePath = Path.Combine(tempDir, "over_2gb.log");

        try
        {
            // Build a 4 MB block of 64-byte lines (65,536 lines per 4 MB block)
            var blockSb = new StringBuilder(4 * 1024 * 1024);
            for (int i = 0; i < 65_536; i++)
            {
                blockSb.Append("2026-12-22T04:00:00Z INFO payload=0123456789abcdefghij01234567\n");
            }
            byte[] blockBytes = Encoding.ASCII.GetBytes(blockSb.ToString());
            byte[] tailLine = Encoding.ASCII.GetBytes("OVER_2GB_FINAL_SENTINEL_LINE_999999\n");

            var swGen = Stopwatch.StartNew();
            const int blocks = 540; // 540 * 4 MB = 2,160 MB (> 2.147 GB int.MaxValue!)
            using (var fs = new FileStream(hugePath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            {
                for (int b = 0; b < blocks; b++)
                {
                    fs.Write(blockBytes, 0, blockBytes.Length);
                }
                fs.Write(tailLine, 0, tailLine.Length);
            }
            swGen.Stop();

            long actualBytes = new FileInfo(hugePath).Length;
            Assert.True(actualBytes > int.MaxValue, $"File must exceed int.MaxValue (2.147 GB), got {actualBytes:N0}");

            GC.Collect();
            long heapBefore = GC.GetTotalMemory(forceFullCollection: true);
            var swTail = Stopwatch.StartNew();
            object tailRes = FileTools.ReadFile(hugePath, offset: -5, length: 5, lineNumbers: true);
            swTail.Stop();
            long heapAfter = GC.GetTotalMemory(forceFullCollection: false);

            string tailJson = JsonSerializer.Serialize(tailRes);
            Assert.Contains("OVER_2GB_FINAL_SENTINEL_LINE_999999", tailJson);
            Assert.True(tailJson.Length < 4_000, $"2.2GB tail response bloated: {tailJson.Length}");

            long heapDeltaMb = (heapAfter - heapBefore) / (1024 * 1024);
            Assert.True(heapDeltaMb < 64, $"2.2GB streaming read allocated too much heap: {heapDeltaMb} MB");

            output.WriteLine($"[Endurance4] {actualBytes / (1024.0 * 1024.0 * 1024.0):F2} GB file ({actualBytes:N0} bytes > int.MaxValue): gen={swGen.ElapsedMilliseconds}ms, tail read={swTail.ElapsedMilliseconds}ms, heapDelta={heapDeltaMb}MB");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
