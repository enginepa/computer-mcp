// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using ComputerMcp.Gateway;
using ComputerMcp.Gui;
using Xunit;

namespace ComputerMcp.Tests;

[Collection("IconLibrary")]
public sealed class Phase12GatewayApiTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _customIconsDir;
    private readonly string _previousIconsDir;

    public Phase12GatewayApiTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase12-{Guid.NewGuid():N}");
        _customIconsDir = Path.Combine(_tempDir, "custom-icons");
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(_customIconsDir);
        _previousIconsDir = IconMatcher.GetCustomIconsDirectory();
        IconMatcher.SetCustomIconsDirectory(_customIconsDir);
    }

    public void Dispose()
    {
        IconMatcher.SetCustomIconsDirectory(_previousIconsDir);
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static byte[] CreateSamplePngBytes(int width = 16, int height = 16)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Navy);
            using var brush = new SolidBrush(Color.White);
            g.FillRectangle(brush, 2, 2, Math.Max(1, width - 4), Math.Max(1, height - 4));
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private (McpGatewayHost Host, string BaseUrl, string AuditPath, string GatewayLogPath) CreateHost(
        string? staticBearerToken = null)
    {
        int port = GetFreePort();
        string logsDir = Path.Combine(_tempDir, $"logs-{port}");
        Directory.CreateDirectory(logsDir);
        string auditPath = Path.Combine(logsDir, "audit.jsonl");
        string gatewayLogPath = Path.Combine(logsDir, "gateway.log");

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = "https://gw.example.test",
            DataDir = Path.Combine(_tempDir, $"data-{port}"),
            AuditLogPath = auditPath,
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        var host = new McpGatewayHost(cfg, password: "mcp-" + "oauth-pass", staticBearerToken: staticBearerToken);
        return (host, $"http://127.0.0.1:{port}", auditPath, gatewayLogPath);
    }

    [Fact]
    public async Task LogsApi_ReadsAuditAndGatewayTails_WithLocking_Filter_AndRedaction()
    {
        var (host, baseUrl, auditPath, gatewayLogPath) = CreateHost();
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // Missing files return empty payloads cleanly
            var missingAudit = JsonNode.Parse(await client.GetStringAsync("/api/logs"))!.AsObject();
            Assert.Equal("audit", missingAudit["source"]!.GetValue<string>());
            Assert.Equal("audit.jsonl", missingAudit["file"]!.GetValue<string>());
            Assert.Equal(0, missingAudit["count"]!.GetValue<int>());
            Assert.Empty(missingAudit["items"]!.AsArray());

            var missingGw = JsonNode.Parse(await client.GetStringAsync("/api/logs?source=gateway"))!.AsObject();
            Assert.Equal("gateway", missingGw["source"]!.GetValue<string>());
            Assert.Equal("gateway.log", missingGw["file"]!.GetValue<string>());
            Assert.Equal(0, missingGw["count"]!.GetValue<int>());
            Assert.Empty(missingGw["lines"]!.AsArray());

            // Invalid source rejected with 400
            var badSrc = await client.GetAsync("/api/logs?source=unknown");
            Assert.Equal(HttpStatusCode.BadRequest, badSrc.StatusCode);

            // Keep active write handles open (simulating locked active logs)
            using var auditWriter = new StreamWriter(new FileStream(auditPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite));
            await auditWriter.WriteLineAsync("""{"ts":"2026-12-23T00:00:01Z","tool":"run_cmd","msg":"first line"}""");
            await auditWriter.WriteLineAsync("NOT VALID JSON {{{");
            await auditWriter.WriteLineAsync("""{"ts":"2026-12-23T00:00:02Z","tool":"read_file","password":"SuperSecretPassword123","msg":"Authorization: Bearer secret-tok-abc"}""");
            await auditWriter.WriteLineAsync("""{"ts":"2026-12-23T00:00:03Z","tool":"RUN_CMD","msg":"newest alpha"}""");
            await auditWriter.FlushAsync();

            using var gwWriter = new StreamWriter(new FileStream(gatewayLogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite));
            await gwWriter.WriteLineAsync("2026-12-23T00:00:01Z INFO Gateway started");
            string fakeKey = "sk-" + "1234567890abcdef1234567890";
            await gwWriter.WriteLineAsync($"2026-12-23T00:00:02Z WARN Token={fakeKey} failed alpha");
            await gwWriter.WriteLineAsync("2026-12-23T00:00:03Z INFO Health check Alpha ok");
            await gwWriter.FlushAsync();

            // 1. Audit default newest-first, invalid line skipped, secrets redacted
            var auditResp = JsonNode.Parse(await client.GetStringAsync("/api/logs?source=audit&limit=10"))!.AsObject();
            Assert.Equal("audit", auditResp["source"]!.GetValue<string>());
            Assert.Equal("audit.jsonl", auditResp["file"]!.GetValue<string>());
            var items = auditResp["items"]!.AsArray();
            Assert.Equal(3, auditResp["count"]!.GetValue<int>());
            Assert.Equal(3, items.Count);
            Assert.Equal("newest alpha", items[0]!["msg"]!.GetValue<string>());
            Assert.Equal("read_file", items[1]!["tool"]!.GetValue<string>());
            Assert.Equal("[REDACTED]", items[1]!["password"]!.GetValue<string>());
            Assert.DoesNotContain("secret-tok-abc", items[1]!["msg"]!.GetValue<string>());
            Assert.Contains("[REDACTED]", items[1]!["msg"]!.GetValue<string>());
            Assert.Equal("first line", items[2]!["msg"]!.GetValue<string>());

            // 2. Audit case-insensitive filter & limit
            var auditFiltered = JsonNode.Parse(await client.GetStringAsync("/api/logs?source=audit&q=run_cmd&limit=1"))!.AsObject();
            Assert.Equal(1, auditFiltered["count"]!.GetValue<int>());
            Assert.Equal("newest alpha", auditFiltered["items"]!.AsArray()[0]!["msg"]!.GetValue<string>());

            // 3. Redacted secret cannot be matched via query oracle
            var secretProbe = JsonNode.Parse(await client.GetStringAsync("/api/logs?source=audit&q=SuperSecretPassword123"))!.AsObject();
            Assert.Equal(0, secretProbe["count"]!.GetValue<int>());

            // 4. Gateway log tail + case-insensitive filter + redaction
            var gwFiltered = JsonNode.Parse(await client.GetStringAsync("/api/logs?source=gateway&q=alpha&limit=10"))!.AsObject();
            Assert.Equal("gateway", gwFiltered["source"]!.GetValue<string>());
            Assert.Equal("gateway.log", gwFiltered["file"]!.GetValue<string>());
            var lines = gwFiltered["lines"]!.AsArray();
            Assert.Equal(2, gwFiltered["count"]!.GetValue<int>());
            Assert.Equal(2, lines.Count);
            Assert.DoesNotContain(fakeKey, lines[0]!.GetValue<string>());
            Assert.Contains("[REDACTED", lines[0]!.GetValue<string>());
            Assert.Contains("Health check Alpha ok", lines[1]!.GetValue<string>());

            // 5. Gateway tail limit returns newest N matching lines in tail order
            var gwLimited = JsonNode.Parse(await client.GetStringAsync("/api/logs?source=gateway&limit=1"))!.AsObject();
            Assert.Equal(1, gwLimited["count"]!.GetValue<int>());
            Assert.Contains("Health check Alpha ok", gwLimited["lines"]!.AsArray()[0]!.GetValue<string>());
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task IconsApi_SupportsList_Upload_Delete_AndValidation()
    {
        var (host, baseUrl, _, _) = CreateHost();
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 1. List built-in icons with camelCase contract
            var list0 = JsonNode.Parse(await client.GetStringAsync("/api/icons"))!.AsObject();
            int baseCount = list0["count"]!.GetValue<int>();
            var items0 = list0["items"]!.AsArray();
            Assert.Equal(baseCount, items0.Count);
            Assert.True(baseCount >= IconMatcher.BuiltInIcons.Length);
            var sampleBuiltin = items0.First(i => i!["name"]!.GetValue<string>() == "win_start")!;
            Assert.Equal("builtin", sampleBuiltin["source"]!.GetValue<string>());
            Assert.True(sampleBuiltin["width"]!.GetValue<int>() > 0);
            Assert.True(sampleBuiltin["height"]!.GetValue<int>() > 0);
            Assert.StartsWith("data:image/png;base64,", sampleBuiltin["thumbnailDataUri"]!.GetValue<string>());

            // 2. Upload custom icon via dataUri
            byte[] png = CreateSamplePngBytes(20, 18);
            string b64 = Convert.ToBase64String(png);
            string dataUri = $"data:image/png;base64,{b64}";

            var uploadResp = await client.PostAsync(
                "/api/icons",
                new StringContent($$"""{"name":"my_custom-1","dataUri":"{{dataUri}}"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, uploadResp.StatusCode);
            var uploadJson = JsonNode.Parse(await uploadResp.Content.ReadAsStringAsync())!.AsObject();
            Assert.True(uploadJson["ok"]!.GetValue<bool>());
            Assert.Equal("my_custom-1", uploadJson["item"]!["name"]!.GetValue<string>());
            Assert.Equal("custom", uploadJson["item"]!["source"]!.GetValue<string>());

            // 3. Upload custom icon via raw base64 field
            var uploadRawResp = await client.PostAsync(
                "/api/icons",
                new StringContent($$"""{"name":"raw_icon","base64":"{{b64}}"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, uploadRawResp.StatusCode);

            // Confirm both appear in list
            var list1 = JsonNode.Parse(await client.GetStringAsync("/api/icons"))!.AsObject();
            Assert.Equal(baseCount + 2, list1["count"]!.GetValue<int>());

            // 4. Validation errors
            var emptyName = await client.PostAsync("/api/icons",
                new StringContent($$"""{"name":"  ","dataUri":"{{dataUri}}"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, emptyName.StatusCode);

            var badB64 = await client.PostAsync("/api/icons",
                new StringContent("""{"name":"bad_b64","base64":"!!!not-base64!!!"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, badB64.StatusCode);

            var svgUri = await client.PostAsync("/api/icons",
                new StringContent("""{"name":"bad_type","dataUri":"data:image/svg+xml;base64,PHN2Zz4="}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, svgUri.StatusCode);

            string nonPngB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("not a png file"));
            var nonPng = await client.PostAsync("/api/icons",
                new StringContent($$"""{"name":"not_png","base64":"{{nonPngB64}}"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, nonPng.StatusCode);

            byte[] oversized = new byte[256 * 1024 + 1];
            byte[] pngSig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            Array.Copy(pngSig, oversized, pngSig.Length);
            string oversizedB64 = Convert.ToBase64String(oversized);
            var tooLarge = await client.PostAsync("/api/icons",
                new StringContent($$"""{"name":"too_big","base64":"{{oversizedB64}}"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);

            var wrongCt = await client.PostAsync("/api/icons",
                new StringContent("{}", Encoding.UTF8, "text/plain"));
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongCt.StatusCode);

            // 5. Invalid icon name rejected with 400
            var invalidName = await client.PostAsync("/api/icons",
                new StringContent($$"""{"name":"Bad Name!","dataUri":"{{dataUri}}"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, invalidName.StatusCode);

            // 6. Delete custom icon (URL-encoded underscore)
            var delResp = await client.DeleteAsync("/api/icons/my%5Fcustom-1");
            Assert.Equal(HttpStatusCode.OK, delResp.StatusCode);
            var delJson = JsonNode.Parse(await delResp.Content.ReadAsStringAsync())!.AsObject();
            Assert.True(delJson["ok"]!.GetValue<bool>());
            Assert.True(delJson["deleted"]!.GetValue<bool>());

            // Deleting again returns 404
            var delMissing = await client.DeleteAsync("/api/icons/my_custom-1");
            Assert.Equal(HttpStatusCode.NotFound, delMissing.StatusCode);

            // Deleting builtin icon returns 400
            var delBuiltin = await client.DeleteAsync("/api/icons/win_start");
            Assert.Equal(HttpStatusCode.BadRequest, delBuiltin.StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task LogsAndIconsApis_EnforceControlPlaneAuthSeparation()
    {
        const string staticMcpToken = "cmcp-" + "data-plane-only-p12";
        var (host, baseUrl, _, _) = CreateHost(staticBearerToken: staticMcpToken);
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            var cookies = new CookieContainer();
            using var handler = new HttpClientHandler { UseCookies = true, CookieContainer = cookies };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };

            var setup = await client.PostAsync("/api/admin/auth/setup",
                new StringContent("""{"username":"admin","password":"AdminPass!234"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, setup.StatusCode);

            var toggle = await client.PostAsync("/api/settings",
                new StringContent("""{"requireLoginOnLoopback":true}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, toggle.StatusCode);

            var logout = await client.PostAsync("/api/admin/auth/logout",
                new StringContent("{}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, logout.StatusCode);

            // Unauthenticated and MCP Bearer token must both get 401 on control-plane routes
            foreach (var (method, path) in new[]
                     {
                         (HttpMethod.Get, "/api/logs"),
                         (HttpMethod.Get, "/api/icons"),
                         (HttpMethod.Post, "/api/icons"),
                         (HttpMethod.Delete, "/api/icons/sample"),
                     })
            {
                using var noAuthReq = new HttpRequestMessage(method, path);
                if (method == HttpMethod.Post)
                {
                    noAuthReq.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                }
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(noAuthReq)).StatusCode);

                using var bearerReq = new HttpRequestMessage(method, path);
                bearerReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staticMcpToken);
                if (method == HttpMethod.Post)
                {
                    bearerReq.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                }
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(bearerReq)).StatusCode);
            }

            // Admin session succeeds
            var login = await client.PostAsync("/api/admin/auth/login",
                new StringContent("""{"username":"admin","password":"AdminPass!234"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/logs")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/icons")).StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task JobsUiAndApi_ReturnsListPageAndNotFoundForUnknownJob()
    {
        var (host, baseUrl, _, _) = CreateHost();
        var app = host.BuildWebApplication();
        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            using var standaloneResp = await http.GetAsync("/ui/jobs");
            Assert.Equal(HttpStatusCode.NotFound, standaloneResp.StatusCode);

            using var uiResp = await http.GetAsync("/ui");
            Assert.Equal(HttpStatusCode.OK, uiResp.StatusCode);
            string html = await uiResp.Content.ReadAsStringAsync();
            Assert.Contains("pane-jobs", html);
            Assert.Contains("tabJobs", html);
            Assert.Contains("/api/jobs", html);
            Assert.Contains("/api/processes", html);

            using var listResp = await http.GetAsync("/api/jobs");
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            JsonObject? listJson = JsonNode.Parse(await listResp.Content.ReadAsStringAsync())?.AsObject();
            Assert.NotNull(listJson);
            Assert.NotNull(listJson!["jobs"]);

            using var detailResp = await http.GetAsync("/api/jobs/job-does-not-exist");
            Assert.Equal(HttpStatusCode.NotFound, detailResp.StatusCode);

            using var killReq = new HttpRequestMessage(HttpMethod.Post, "/api/jobs/job-does-not-exist/kill");
            killReq.Headers.TryAddWithoutValidation("Origin", baseUrl);
            using var killResp = await http.SendAsync(killReq);
            Assert.Equal(HttpStatusCode.NotFound, killResp.StatusCode);

            using var procResp = await http.GetAsync("/api/processes?limit=20");
            Assert.Equal(HttpStatusCode.OK, procResp.StatusCode);
            JsonObject? procJson = JsonNode.Parse(await procResp.Content.ReadAsStringAsync())?.AsObject();
            Assert.NotNull(procJson);
            JsonArray procItems = procJson!["items"]!.AsArray();
            Assert.DoesNotContain(procItems, node => node?["pid"]?.GetValue<int>() == Environment.ProcessId);

            using var selfKillReq = new HttpRequestMessage(HttpMethod.Post, $"/api/processes/{Environment.ProcessId}/kill");
            selfKillReq.Headers.TryAddWithoutValidation("Origin", baseUrl);
            using var selfKillResp = await http.SendAsync(selfKillReq);
            Assert.Equal(HttpStatusCode.BadRequest, selfKillResp.StatusCode);

            int nonChildPid = System.Diagnostics.Process.GetProcesses()
                .First(p => p.Id > 4 && p.Id != Environment.ProcessId)
                .Id;
            using var nonChildKillReq = new HttpRequestMessage(HttpMethod.Post, $"/api/processes/{nonChildPid}/kill");
            nonChildKillReq.Headers.TryAddWithoutValidation("Origin", baseUrl);
            using var nonChildKillResp = await http.SendAsync(nonChildKillReq);
            Assert.Equal(HttpStatusCode.Forbidden, nonChildKillResp.StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
