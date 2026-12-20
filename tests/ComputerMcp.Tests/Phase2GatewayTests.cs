using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ComputerMcp.Gateway;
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

    [Fact]
    public async Task UnifiedOAuthPkceMultiPathGatewayEndToEnd()
    {
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";
        string auditLog = Path.Combine(_tempDir, "gateway-audit.jsonl");

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = baseUrl,
            DataDir = Path.Combine(_tempDir, "data"),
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
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };

            // 1. /health and /state
            var healthResp = await client.GetAsync("/health");
            Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
            var healthJson = JsonNode.Parse(await healthResp.Content.ReadAsStringAsync())!.AsObject();
            Assert.Equal("ok", healthJson["status"]!.GetValue<string>());
            Assert.NotNull(healthJson["routes"]!["/computer"]);

            var stateResp = await client.GetAsync("/state");
            Assert.Equal(HttpStatusCode.OK, stateResp.StatusCode);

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

            // 5. Authorize with PKCE S256 (wrong password -> 401, right password -> 302 with code)
            string verifier = "verifier-string-1234567890-abcdef";
            string challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

            var badAuth = await client.PostAsync("/authorize", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://localhost/cb",
                ["state"] = "st1",
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["password"] = "wrong-pass",
            }));
            Assert.Equal(HttpStatusCode.Unauthorized, badAuth.StatusCode);

            var goodAuth = await client.PostAsync("/authorize", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["redirect_uri"] = "http://localhost/cb",
                ["state"] = "st1",
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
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
            string freshAccess = JsonNode.Parse(await refreshResp.Content.ReadAsStringAsync())!["access_token"]!.GetValue<string>();
            Assert.NotEqual(accessToken, freshAccess);

            // 8. Authenticated MCP POST /computer (tools/list + tools/call)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", freshAccess);
            var listResp = await client.PostAsync("/computer", new StringContent(
                "{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/list\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            Assert.True(listResp.Headers.Contains("Mcp-Session-Id"));
            var listJson = JsonNode.Parse(await listResp.Content.ReadAsStringAsync())!.AsObject();
            Assert.Equal(23, listJson["result"]!["tools"]!.AsArray().Count);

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

            // /health reflects connected child upstream
            string health = await client.GetStringAsync("/health");
            Assert.Contains("\"/ext\"", health);
            Assert.Contains("\"connected\"", health);
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
