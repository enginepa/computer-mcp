using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ComputerMcp.Gateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase2GatewayTests : IDisposable
{
    private readonly string _tempDir;

    public Phase2GatewayTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ComputerMcpGatewayTests", Guid.NewGuid().ToString("N"));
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

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string ExtractCsrfToken(string html)
    {
        var m = Regex.Match(html, @"name=""csrf_token""\s+value=""([^""]+)""");
        Assert.True(m.Success, "Expected csrf_token hidden input in /authorize HTML.");
        return WebUtility.HtmlDecode(m.Groups[1].Value);
    }

    [Fact]
    public async Task UnifiedOAuthPkceMultiPathGatewayEndToEnd()
    {
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";
        string auditLog = Path.Combine(_tempDir, "gateway-audit.jsonl");
        string dataDir = Path.Combine(_tempDir, "data");

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = baseUrl,
            DataDir = dataDir,
            AuditLogPath = auditLog,
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        const string testPassword = "unit-test-gateway-pass";
        var host = new McpGatewayHost(cfg, password: testPassword);
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = true,
                CookieContainer = new CookieContainer(),
            };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };

            // 1. Unauthenticated /health is minimal (frp-safe), /state requires Bearer
            var healthResp = await client.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
            var healthJson = JsonNode.Parse(await healthResp.Content.ReadAsStringAsync())!.AsObject();
            Assert.Equal("ok", healthJson["status"]!.GetValue<string>());
            Assert.Null(healthJson["routes"]);

            var stateResp = await client.GetAsync("/state");
            Assert.Equal(HttpStatusCode.Unauthorized, stateResp.StatusCode);

            // 2. Unauthenticated POST /computer returns 401 + RFC 9728 WWW-Authenticate
            var unauthResp = await client.PostAsync("/computer", new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);
            string wwwAuth = unauthResp.Headers.WwwAuthenticate.ToString();
            Assert.Contains("oauth-protected-resource/computer", wwwAuth);

            // 3. Discovery metadata
            var authMeta = JsonNode.Parse(await client.GetStringAsync("/.well-known/oauth-authorization-server"))!.AsObject();
            Assert.Equal($"{baseUrl}/token", authMeta["token_endpoint"]!.GetValue<string>());

            var resMeta = JsonNode.Parse(await client.GetStringAsync("/.well-known/oauth-protected-resource/computer"))!.AsObject();
            Assert.Equal(baseUrl, resMeta["authorization_servers"]![0]!.GetValue<string>());

            // 4. Dynamic Client Registration
            var regResp = await client.PostAsync("/register", new StringContent(
                "{\"client_name\":\"TestClient\",\"redirect_uris\":[\"http://localhost/cb\"]}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
            string clientId = JsonNode.Parse(await regResp.Content.ReadAsStringAsync())!["client_id"]!.GetValue<string>();

            // 5. GET /authorize to obtain CSRF cookie + hidden token
            string verifier = "verifier-string-1234567890-abcdef-9876543210-xyz";
            string challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

            var authPageResp = await client.GetAsync(
                $"/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString("http://localhost/cb")}&state=st1&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256");
            Assert.Equal(HttpStatusCode.OK, authPageResp.StatusCode);
            Assert.Equal("DENY", authPageResp.Headers.GetValues("X-Frame-Options").First());
            string csrfToken = ExtractCsrfToken(await authPageResp.Content.ReadAsStringAsync());

            // Wrong password -> 401
            var badAuth = await client.PostAsync("/authorize", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://localhost/cb",
                ["state"] = "st1",
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["csrf_token"] = csrfToken,
                ["password"] = "wrong-pass",
            }));
            Assert.Equal(HttpStatusCode.Unauthorized, badAuth.StatusCode);

            // Right password -> 302 with code
            var goodAuth = await client.PostAsync("/authorize", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://localhost/cb",
                ["state"] = "st1",
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["csrf_token"] = csrfToken,
                ["password"] = testPassword,
            }));
            Assert.Equal(HttpStatusCode.Redirect, goodAuth.StatusCode);
            string loc = goodAuth.Headers.Location!.ToString();
            string code = System.Web.HttpUtility.ParseQueryString(new Uri(loc).Query)["code"]!;
            Assert.False(string.IsNullOrWhiteSpace(code));

            // 6. Exchange code for access + refresh token
            var tokenResp = await client.PostAsync("/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://localhost/cb",
                ["code_verifier"] = verifier,
            }));
            Assert.Equal(HttpStatusCode.OK, tokenResp.StatusCode);
            var tokenJson = JsonNode.Parse(await tokenResp.Content.ReadAsStringAsync())!.AsObject();
            string accessToken = tokenJson["access_token"]!.GetValue<string>();
            string refreshToken = tokenJson["refresh_token"]!.GetValue<string>();

            // 7. Refresh token rotation
            var refreshResp = await client.PostAsync("/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
            }));
            Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
            var refreshJson = JsonNode.Parse(await refreshResp.Content.ReadAsStringAsync())!.AsObject();
            string freshAccess = refreshJson["access_token"]!.GetValue<string>();
            string freshRefresh = refreshJson["refresh_token"]!.GetValue<string>();
            Assert.NotEqual(accessToken, freshAccess);

            // Verify SQLite computermcp.db stores only SHA-256 hashes, never plaintext tokens or auth codes
            string dbPath = Path.Combine(dataDir, "computermcp.db");
            Assert.True(File.Exists(dbPath));
            using (var checkConn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;Pooling=false"))
            {
                checkConn.Open();
                using var cmd = checkConn.CreateCommand();
                cmd.CommandText = "SELECT access_token_hash, refresh_token_hash FROM oauth_tokens;";
                using var reader = cmd.ExecuteReader();
                var dumped = new StringBuilder();
                while (reader.Read())
                {
                    dumped.AppendLine(reader.GetString(0));
                    dumped.AppendLine(reader.GetString(1));
                }
                string dump = dumped.ToString();
                Assert.Contains(OAuthStore.HashToken(freshAccess), dump);
                Assert.Contains(OAuthStore.HashToken(freshRefresh), dump);
                Assert.DoesNotContain(accessToken, dump);
                Assert.DoesNotContain(refreshToken, dump);
                Assert.DoesNotContain(freshAccess, dump);
                Assert.DoesNotContain(freshRefresh, dump);
                Assert.DoesNotContain(code, dump);
            }

            // 8. Authenticated /health, /state, and MCP POST /computer
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", freshAccess);
            var authedHealth = JsonNode.Parse(await client.GetStringAsync("/health"))!.AsObject();
            Assert.NotNull(authedHealth["routes"]!["/computer"]);
            var authedState = await client.GetAsync("/state");
            Assert.Equal(HttpStatusCode.OK, authedState.StatusCode);

            var listResp = await client.PostAsync("/computer", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/list\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            Assert.True(listResp.Headers.Contains("Mcp-Session-Id"));
            var listJson = JsonNode.Parse(await listResp.Content.ReadAsStringAsync())!.AsObject();
            Assert.Equal(25, listJson["result"]!["tools"]!.AsArray().Count);

            var callResp = await client.PostAsync("/computer", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":11,\"method\":\"tools/call\",\"params\":{\"name\":\"run_cmd\",\"arguments\":{\"command\":\"echo gateway-ok\",\"shell\":\"cmd\"}}}",
                Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, callResp.StatusCode);
            string callBody = await callResp.Content.ReadAsStringAsync();
            Assert.Contains("gateway-ok", callBody);

            // Verify unified audit log recorded paired start + done with origin=remote
            string[] auditLines = File.ReadAllLines(auditLog, Encoding.UTF8);
            Assert.True(auditLines.Length >= 2);
            Assert.Contains("\"phase\":\"start\"", auditLines[0]);
            Assert.Contains("\"origin\":\"remote\"", auditLines[0]);
            Assert.Contains("\"phase\":\"done\"", auditLines[^1]);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task SecurityHardeningRejectsOpenRedirectWeakPkceCsrfAndBruteForce()
    {
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = baseUrl,
            DataDir = Path.Combine(_tempDir, "data-sec"),
            AuditLogPath = Path.Combine(_tempDir, "audit-sec.jsonl"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        var host = new McpGatewayHost(cfg, password: "correct-horse-battery");
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = true,
                CookieContainer = new CookieContainer(),
            };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };

            // 1. Reject javascript: and non-loopback http: redirect_uri on /register
            var badRegJs = await client.PostAsync("/register", new StringContent(
                "{\"client_name\":\"Evil\",\"redirect_uris\":[\"javascript:alert(1)\"]}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, badRegJs.StatusCode);

            var badRegHttp = await client.PostAsync("/register", new StringContent(
                "{\"client_name\":\"Evil\",\"redirect_uris\":[\"http://evil.example/cb\"]}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, badRegHttp.StatusCode);

            // Register a valid client
            var regResp = await client.PostAsync("/register", new StringContent(
                "{\"client_name\":\"Good\",\"redirect_uris\":[\"http://127.0.0.1/cb\"]}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
            string clientId = JsonNode.Parse(await regResp.Content.ReadAsStringAsync())!["client_id"]!.GetValue<string>();

            string verifier = "verifier-string-1234567890-abcdef-9876543210-xyz";
            string challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

            // 2. Reject unregistered redirect_uri on /authorize
            var unregRedir = await client.GetAsync(
                $"/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString("https://evil.example/steal")}&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256");
            Assert.Equal(HttpStatusCode.BadRequest, unregRedir.StatusCode);

            // 3. Reject missing PKCE or plain PKCE
            var noPkce = await client.GetAsync(
                $"/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString("http://127.0.0.1/cb")}");
            Assert.Equal(HttpStatusCode.BadRequest, noPkce.StatusCode);

            var plainPkce = await client.GetAsync(
                $"/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString("http://127.0.0.1/cb")}&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=plain");
            Assert.Equal(HttpStatusCode.BadRequest, plainPkce.StatusCode);

            // 4. Reject POST /authorize without CSRF token (403)
            var noCsrf = await client.PostAsync("/authorize", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://127.0.0.1/cb",
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["password"] = "correct-horse-battery",
            }));
            Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);

            // 5. Brute-force lockout: 5 failed logins -> 6th returns 429 + Retry-After
            var page = await client.GetAsync(
                $"/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString("http://127.0.0.1/cb")}&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256");
            string csrf = ExtractCsrfToken(await page.Content.ReadAsStringAsync());

            for (int i = 0; i < 5; i++)
            {
                var failResp = await client.PostAsync("/authorize", new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = clientId,
                    ["redirect_uri"] = "http://127.0.0.1/cb",
                    ["code_challenge"] = challenge,
                    ["code_challenge_method"] = "S256",
                    ["csrf_token"] = csrf,
                    ["password"] = $"wrong-{i}",
                }));
                Assert.Equal(HttpStatusCode.Unauthorized, failResp.StatusCode);
            }

            var lockedResp = await client.PostAsync("/authorize", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://127.0.0.1/cb",
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["csrf_token"] = csrf,
                ["password"] = "correct-horse-battery",
            }));
            Assert.Equal(HttpStatusCode.TooManyRequests, lockedResp.StatusCode);
            Assert.True(lockedResp.Headers.Contains("Retry-After"));
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task MultiPathExternalStdioRouteSharesUnifiedAuthAndForwardsEnv()
    {
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";
        string exePath = Path.Combine(AppContext.BaseDirectory, "ComputerMcp.exe");
        Assert.True(File.Exists(exePath), $"Expected ComputerMcp.exe at {exePath}");

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = baseUrl,
            DataDir = Path.Combine(_tempDir, "data2"),
            AuditLogPath = Path.Combine(_tempDir, "gateway-audit-2.jsonl"),
            ComputerRoutePath = "/computer",
            Routes =
            [
                new ExternalRouteConfig
                {
                    Path = "/ext",
                    Id = "ext-stdio",
                    Command = exePath,
                    Args = [],
                    Env = new Dictionary<string, string> { ["TEST_FORWARDED_FLAG"] = "env_ok_123" },
                    Enabled = true,
                }
            ],
        };

        const string staticToken = "test-static-unified-token";
        var host = new McpGatewayHost(cfg, password: "pw", staticBearerToken: staticToken);
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staticToken);

            // Same Bearer token works on /computer
            var r1 = await client.PostAsync("/computer", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, r1.StatusCode);

            // Same Bearer token works on isolated child Stdio route /ext AND receives forwarded env var
            var r2 = await client.PostAsync("/ext", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"run_cmd\",\"arguments\":{\"command\":\"echo %TEST_FORWARDED_FLAG%\",\"shell\":\"cmd\"}}}",
                Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
            string body2 = await r2.Content.ReadAsStringAsync();
            Assert.Contains("env_ok_123", body2);

            // Authenticated /health reflects connected child upstream
            string health = await client.GetStringAsync("/health");
            Assert.Contains("\"/ext\"", health);
            Assert.Contains("\"connected\"", health);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task HttpUpstreamRouteForwardsBearerFromJsonFileAndParsesSse()
    {
        int upstreamPort = GetFreePort();
        int gatewayPort = GetFreePort();
        string tokenFile = Path.Combine(_tempDir, "profiles.json");
        const string upstreamSecret = "local-upstream-secret-xyz";
        File.WriteAllText(tokenFile, "{\"profiles\":{\"bot\":{\"token\":\"" + upstreamSecret + "\"}}}", Encoding.UTF8);

        // Minimal local HTTP MCP upstream returning SSE data: payload and verifying Bearer token
        var upBuilder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        upBuilder.WebHost.UseUrls($"http://127.0.0.1:{upstreamPort}");
        var upApp = upBuilder.Build();
        upApp.MapPost("/mcp", async (Microsoft.AspNetCore.Http.HttpContext ctx) =>
        {
            string? auth = ctx.Request.Headers.Authorization.FirstOrDefault();
            if (auth != $"Bearer {upstreamSecret}")
            {
                ctx.Response.StatusCode = 401;
                return;
            }
            ctx.Response.Headers["Mcp-Session-Id"] = "up-sess-1";
            ctx.Response.ContentType = "text/event-stream; charset=utf-8";
            await ctx.Response.WriteAsync("event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{\"tools\":[{\"name\":\"upstream_get_status\"}]}}\n\n");
        });
        await upApp.StartAsync();

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{gatewayPort}",
            ExternalUrl = $"http://127.0.0.1:{gatewayPort}",
            DataDir = Path.Combine(_tempDir, "data-http"),
            AuditLogPath = Path.Combine(_tempDir, "audit-http.jsonl"),
            ComputerRoutePath = "/computer",
            Routes =
            [
                new ExternalRouteConfig
                {
                    Path = "/upstream-a",
                    Id = "upstream-a",
                    Type = "http",
                    Url = $"http://127.0.0.1:{upstreamPort}/mcp",
                    BearerTokenFile = tokenFile,
                    BearerTokenJsonPath = "profiles.bot.token",
                    Enabled = true,
                }
            ],
        };

        const string staticToken = "gw-http-test-token";
        var host = new McpGatewayHost(cfg, password: "pw", staticBearerToken: staticToken);
        var gwApp = host.BuildWebApplication();
        await gwApp.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{gatewayPort}") };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staticToken);

            var resp = await client.PostAsync("/upstream-a", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/list\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            string body = await resp.Content.ReadAsStringAsync();
            Assert.Contains("upstream_get_status", body);

            string health = await client.GetStringAsync("/health");
            Assert.Contains("\"/upstream-a\"", health);
            Assert.Contains("\"http-upstream\"", health);
        }
        finally
        {
            await gwApp.StopAsync();
            await upApp.StopAsync();
        }
    }

    [Fact]
    public async Task ComputerRouteBridgesUpstreamsViaUpstreamToolsAndUpstreamCall()
    {
        int upstreamPort = GetFreePort();
        int gatewayPort = GetFreePort();

        var upBuilder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        upBuilder.WebHost.UseUrls($"http://127.0.0.1:{upstreamPort}");
        var upApp = upBuilder.Build();
        upApp.MapPost("/mcp", async (Microsoft.AspNetCore.Http.HttpContext ctx) =>
        {
            using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
            string raw = await reader.ReadToEndAsync();
            var req = System.Text.Json.Nodes.JsonNode.Parse(raw)?.AsObject();
            string method = req?["method"]?.GetValue<string>() ?? string.Empty;
            var id = req?["id"]?.DeepClone() ?? 1;

            ctx.Response.ContentType = "application/json; charset=utf-8";
            if (method == "tools/list")
            {
                await ctx.Response.WriteAsync(
                    "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToJsonString() + ",\"result\":{\"tools\":[" +
                    "{\"name\":\"get_status\",\"description\":\"Check bot status\",\"inputSchema\":{\"type\":\"object\"}}," +
                    "{\"name\":\"send_message\",\"description\":\"Send chat message\",\"inputSchema\":{\"type\":\"object\",\"required\":[\"text\"]}}" +
                    "]}}");
            }
            else if (method == "tools/call")
            {
                string? calledTool = req?["params"]?["name"]?.GetValue<string>();
                string? echoText = req?["params"]?["arguments"]?["text"]?.GetValue<string>();
                await ctx.Response.WriteAsync(
                    "{\"jsonrpc\":\"2.0\",\"id\":" + id.ToJsonString() + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"called:" + calledTool + ":" + echoText + "\"}]}}");
            }
            else
            {
                await ctx.Response.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":" + id.ToJsonString() + ",\"result\":{}}");
            }
        });
        await upApp.StartAsync();

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{gatewayPort}",
            ExternalUrl = $"http://127.0.0.1:{gatewayPort}",
            DataDir = Path.Combine(_tempDir, "data-bridge"),
            AuditLogPath = Path.Combine(_tempDir, "audit-bridge.jsonl"),
            ComputerRoutePath = "/computer",
            Routes =
            [
                new ExternalRouteConfig
                {
                    Path = "/upstream-a",
                    Id = "upstream-a",
                    Type = "http",
                    Url = $"http://127.0.0.1:{upstreamPort}/mcp",
                    Enabled = true,
                }
            ],
        };

        const string staticToken = "gw-bridge-test-token";
        var host = new McpGatewayHost(cfg, password: "pw", staticBearerToken: staticToken);
        var gwApp = host.BuildWebApplication();
        await gwApp.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{gatewayPort}") };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staticToken);

            // 1. /computer tools/list exposes 27 tools (25 native + 2 upstream bridge tools)
            var listResp = await client.PostAsync("/computer", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var listJson = System.Text.Json.Nodes.JsonNode.Parse(await listResp.Content.ReadAsStringAsync())!.AsObject();
            var toolsArr = listJson["result"]!["tools"]!.AsArray();
            Assert.Equal(27, toolsArr.Count);
            Assert.Contains(toolsArr, t => t?["name"]?.GetValue<string>() == "upstream_tools");
            Assert.Contains(toolsArr, t => t?["name"]?.GetValue<string>() == "upstream_call");

            // 2. upstream_tools without route lists configured routes
            var routesResp = await client.PostAsync("/computer", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"upstream_tools\",\"arguments\":{}}}",
                Encoding.UTF8, "application/json"));
            string routesBody = await routesResp.Content.ReadAsStringAsync();
            Assert.Contains("upstream-a", routesBody);

            // 3. upstream_tools with route + filter returns matching tool with schema
            var filteredResp = await client.PostAsync("/computer", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"upstream_tools\",\"arguments\":{\"route\":\"upstream-a\",\"filter\":\"send\"}}}",
                Encoding.UTF8, "application/json"));
            string filteredBody = await filteredResp.Content.ReadAsStringAsync();
            Assert.Contains("send_message", filteredBody);
            Assert.Contains("inputSchema", filteredBody);
            Assert.DoesNotContain("get_status", filteredBody);

            // 4. upstream_call forwards tools/call to /upstream-a and returns upstream content directly
            var callResp = await client.PostAsync("/computer", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"upstream_call\",\"arguments\":{\"route\":\"upstream-a\",\"tool\":\"send_message\",\"arguments\":{\"text\":\"hi\"}}}}",
                Encoding.UTF8, "application/json"));
            string callBody = await callResp.Content.ReadAsStringAsync();
            Assert.Contains("called:send_message:hi", callBody);
        }
        finally
        {
            await gwApp.StopAsync();
            await upApp.StopAsync();
        }
    }

    [Fact]
    public async Task StatelessHttpClientWithoutMcpSessionIdDeduplicatesWorkspaceRulesByToken()
    {
        int gatewayPort = GetFreePort();
        string projDir = Path.Combine(_tempDir, "stateless-repo");
        Directory.CreateDirectory(projDir);
        File.WriteAllText(Path.Combine(projDir, "AGENTS.md"), "# Stateless Rule\nSTATELESS_DEDUP_MARKER", Encoding.UTF8);
        string sampleFile = Path.Combine(projDir, "hello.txt");
        File.WriteAllText(sampleFile, "hello world\n", Encoding.UTF8);

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{gatewayPort}",
            ExternalUrl = $"http://127.0.0.1:{gatewayPort}",
            DataDir = Path.Combine(_tempDir, "data-stateless"),
            AuditLogPath = Path.Combine(_tempDir, "audit-stateless.jsonl"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        const string staticToken = "gw-stateless-dedup-token";
        var host = new McpGatewayHost(cfg, password: "pw", staticBearerToken: staticToken);
        var gwApp = host.BuildWebApplication();
        await gwApp.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{gatewayPort}") };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staticToken);

            var payload1 = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "read_file",
                    ["arguments"] = new JsonObject { ["path"] = sampleFile }
                }
            };
            var r1 = await client.PostAsync("/computer", new StringContent(payload1.ToJsonString(), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
            string b1 = await r1.Content.ReadAsStringAsync();
            Assert.Contains("STATELESS_DEDUP_MARKER", b1);

            // Second call WITHOUT Mcp-Session-Id header must reuse token-derived session and NOT re-inject rules
            var payload2 = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 2,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "read_file",
                    ["arguments"] = new JsonObject { ["path"] = sampleFile }
                }
            };
            var r2 = await client.PostAsync("/computer", new StringContent(payload2.ToJsonString(), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
            string b2 = await r2.Content.ReadAsStringAsync();
            Assert.DoesNotContain("STATELESS_DEDUP_MARKER", b2);
            Assert.DoesNotContain("[_workspace_rules]", b2);
        }
        finally
        {
            await gwApp.StopAsync();
        }
    }

    [Fact]
    public async Task Gateway_Initialize_IssuesDistinctRandomSessions_IsolatingRuleInjection()
    {
        string projDir = Path.Combine(_tempDir, "init-session-iso");
        Directory.CreateDirectory(projDir);
        File.WriteAllText(Path.Combine(projDir, "AGENTS.md"), "# Init Isolation\nINIT_ISO_MARKER_42\n");
        string sampleFile = Path.Combine(projDir, "hello.txt");
        File.WriteAllText(sampleFile, "hi");

        int gatewayPort = GetFreePort();
        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{gatewayPort}",
            ExternalUrl = $"http://127.0.0.1:{gatewayPort}",
            DataDir = Path.Combine(_tempDir, "data-init-iso"),
            AuditLogPath = Path.Combine(_tempDir, "audit-init-iso.jsonl"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        const string staticToken = "gw-init-iso-token";
        var host = new McpGatewayHost(cfg, password: "pw", staticBearerToken: staticToken);
        var gwApp = host.BuildWebApplication();
        await gwApp.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{gatewayPort}") };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staticToken);

            var initBody = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "initialize",
                ["params"] = new JsonObject { ["protocolVersion"] = "2025-11-25" },
            };

            var init1 = await client.PostAsync("/computer", new StringContent(initBody.ToJsonString(), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, init1.StatusCode);
            string sid1 = init1.Headers.GetValues("Mcp-Session-Id").First();
            Assert.StartsWith("sess_", sid1);

            var init2 = await client.PostAsync("/computer", new StringContent(initBody.ToJsonString(), Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, init2.StatusCode);
            string sid2 = init2.Headers.GetValues("Mcp-Session-Id").First();
            Assert.StartsWith("sess_", sid2);
            Assert.NotEqual(sid1, sid2);

            async Task<string> ReadWithSession(string sid, int reqId)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "/computer");
                req.Headers.Add("Mcp-Session-Id", sid);
                req.Content = new StringContent(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = reqId,
                    ["method"] = "tools/call",
                    ["params"] = new JsonObject
                    {
                        ["name"] = "read_file",
                        ["arguments"] = new JsonObject { ["path"] = sampleFile },
                    },
                }.ToJsonString(), Encoding.UTF8, "application/json");
                var resp = await client.SendAsync(req);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                return await resp.Content.ReadAsStringAsync();
            }

            // Session 1 gets rules on first read, deduplicated on second read
            Assert.Contains("INIT_ISO_MARKER_42", await ReadWithSession(sid1, 2));
            Assert.DoesNotContain("INIT_ISO_MARKER_42", await ReadWithSession(sid1, 3));

            // Session 2 (sharing the same Bearer token) still gets rules on its own first read
            Assert.Contains("INIT_ISO_MARKER_42", await ReadWithSession(sid2, 4));
            Assert.DoesNotContain("INIT_ISO_MARKER_42", await ReadWithSession(sid2, 5));
        }
        finally
        {
            await gwApp.StopAsync();
        }
    }

    [Fact]
    public void WorkspaceRulesInjector_DeduplicatesJunctionSkillRoots()
    {
        string rootDir = Path.Combine(_tempDir, "junction-skills-root");
        string realSkills = Path.Combine(rootDir, ".agents", "skills");
        string skillDir = Path.Combine(realSkills, "demo-skill");
        Directory.CreateDirectory(skillDir);
        File.WriteAllText(Path.Combine(skillDir, "SKILL.md"), "---\nname: demo-skill\ndescription: \"Demo junction dedup skill\"\n---\n");

        string childDir = Path.Combine(rootDir, "sub");
        string childAgents = Path.Combine(childDir, ".agents");
        Directory.CreateDirectory(childAgents);
        string junctionSkills = Path.Combine(childAgents, "skills");

        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionSkills}\" \"{realSkills}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        proc.WaitForExit(5000);
        Assert.Equal(0, proc.ExitCode);

        var injector = new ComputerMcp.Core.WorkspaceRulesInjector();
        string? injected = injector.CollectNewRulesForPath("sess_junction_test", childDir, globalRuleFilenames: []);
        Assert.NotNull(injected);

        int count = System.Text.RegularExpressions.Regex.Matches(injected!, "demo-skill: Demo junction dedup skill").Count;
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task AuthorizePage_SupportsBilingualI18nAndClearPasswordHint()
    {
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";
        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = baseUrl,
            DataDir = Path.Combine(_tempDir, "data-i18n"),
            AuditLogPath = Path.Combine(_tempDir, "audit-i18n.jsonl"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        var host = new McpGatewayHost(cfg, password: "i18n-test-pw");
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            var cookies = new CookieContainer();
            using var handler = new HttpClientHandler { CookieContainer = cookies, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };

            var regResp = await client.PostAsJsonAsync("/register", new
            {
                client_name = "i18n-client",
                redirect_uris = new[] { "http://127.0.0.1/cb" },
            });
            regResp.EnsureSuccessStatusCode();
            string clientId = JsonNode.Parse(await regResp.Content.ReadAsStringAsync())!["client_id"]!.GetValue<string>();
            string challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes("i18n-verifier-0123456789abcdefghijklmnopqrstuvwxyz")))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
            string authUrl = $"/authorize?client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString("http://127.0.0.1/cb")}&state=s1&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256";

            // 1. Accept-Language: zh-CN -> renders Chinese page with clear password hint
            using var zhReq = new HttpRequestMessage(HttpMethod.Get, authUrl);
            zhReq.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            var zhResp = await client.SendAsync(zhReq);
            zhResp.EnsureSuccessStatusCode();
            string zhHtml = await zhResp.Content.ReadAsStringAsync();
            Assert.Contains("lang=\"zh-CN\"", zhHtml);
            Assert.Contains("MCP 网关授权密码", zhHtml);
            Assert.Contains("COMPUTER_MCP_GATEWAY_PASSWORD", zhHtml);
            Assert.Contains("/ui", zhHtml);
            Assert.Contains("&amp;lang=en", zhHtml);
            string csrf = ExtractCsrfToken(zhHtml);

            // 2. Explicit ?lang=en overrides Accept-Language
            using var enReq = new HttpRequestMessage(HttpMethod.Get, authUrl + "&lang=en");
            enReq.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
            var enResp = await client.SendAsync(enReq);
            enResp.EnsureSuccessStatusCode();
            string enHtml = await enResp.Content.ReadAsStringAsync();
            Assert.Contains("lang=\"en\"", enHtml);
            Assert.Contains("MCP Gateway Auth Password", enHtml);
            Assert.Contains("&amp;lang=zh", enHtml);

            // 3. Wrong password POST with lang=zh keeps Chinese error message
            // Refresh CSRF from zh page first
            var zhPage2 = await client.GetStringAsync(authUrl + "&lang=zh");
            csrf = ExtractCsrfToken(zhPage2);
            var badPost = await client.PostAsync("/authorize", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://127.0.0.1/cb",
                ["state"] = "s1",
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["csrf_token"] = csrf,
                ["lang"] = "zh",
                ["password"] = "wrong-pw",
            }));
            Assert.Equal(HttpStatusCode.Unauthorized, badPost.StatusCode);
            string errHtml = await badPost.Content.ReadAsStringAsync();
            Assert.Contains("密码错误", errHtml);
            Assert.Contains("lang=\"zh-CN\"", errHtml);
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
