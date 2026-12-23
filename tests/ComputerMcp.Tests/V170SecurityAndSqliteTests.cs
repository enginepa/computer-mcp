// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
using ComputerMcp.Gui;
using ComputerMcp.Server;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class V170SecurityAndSqliteTests : IDisposable
{
    private readonly string _tempDir;

    public V170SecurityAndSqliteTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-v170-{Guid.NewGuid():N}");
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

    private static string MakePkceChallenge(string verifier) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ==================== 1. Auth Separation + Admin Login + Loopback Toggle ====================

    [Fact]
    public async Task AuthSeparation_AdminLifecycle_LoopbackToggle_And_SecureCookie()
    {
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";
        string staticMcpToken = "cmcp-" + "data-plane-only-9876";

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = "https://gw.example.test",
            DataDir = Path.Combine(_tempDir, "auth-data"),
            AuditLogPath = Path.Combine(_tempDir, "auth-audit.jsonl"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        var host = new McpGatewayHost(cfg, password: "mcp-" + "oauth-pass", staticBearerToken: staticMcpToken);
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            var cookies = new CookieContainer();
            using var handler = new HttpClientHandler { UseCookies = true, CookieContainer = cookies };
            using var client = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };

            // 1. Initial auth status on direct loopback with requireLoginOnLoopback=false
            var st0 = JsonNode.Parse(await client.GetStringAsync("/api/admin/auth/status"))!.AsObject();
            Assert.False(st0["initialized"]!.GetValue<bool>());
            Assert.False(st0["authenticated"]!.GetValue<bool>());
            Assert.True(st0["isLoopback"]!.GetValue<bool>());
            Assert.False(st0["requireLoginOnLoopback"]!.GetValue<bool>());
            Assert.False(st0["authRequired"]!.GetValue<bool>());

            // 2. Setup rejected from non-loopback (reverse-proxied)
            using (var remoteSetup = new HttpRequestMessage(HttpMethod.Post, "/api/admin/auth/setup")
            {
                Content = new StringContent("""{"username":"admin","password":"AdminPass!234"}""", Encoding.UTF8, "application/json"),
            })
            {
                remoteSetup.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.5");
                var resp = await client.SendAsync(remoteSetup);
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            }

            // 3. Setup rejects short password (<8 chars)
            var shortPw = await client.PostAsync("/api/admin/auth/setup",
                new StringContent("""{"username":"admin","password":"short"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, shortPw.StatusCode);

            // 4. Setup succeeds on loopback and sets HttpOnly; SameSite=Strict cookie
            var setupResp = await client.PostAsync("/api/admin/auth/setup",
                new StringContent("""{"username":"admin","password":"AdminPass!234"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, setupResp.StatusCode);
            string setCookie = setupResp.Headers.GetValues("Set-Cookie").First();
            Assert.Contains("HttpOnly", setCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("SameSite=Strict", setCookie, StringComparison.OrdinalIgnoreCase);

            // Double setup rejected with 409
            var setupAgain = await client.PostAsync("/api/admin/auth/setup",
                new StringContent("""{"username":"admin","password":"AnotherPass!234"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Conflict, setupAgain.StatusCode);

            // Verify password is stored as salted PBKDF2 hash in SQLite (never plaintext)
            var accountRow = host.StateStore.GetAdminAccount();
            Assert.NotNull(accountRow);
            Assert.DoesNotContain("AdminPass!234", accountRow!.PasswordHash);
            Assert.True(accountRow.Iterations >= 100_000);

            // 5. Logout clears session
            var logoutResp = await client.PostAsync("/api/admin/auth/logout", new StringContent("{}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, logoutResp.StatusCode);

            // 6. Enable requireLoginOnLoopback=true
            var toggleResp = await client.PostAsync("/api/settings",
                new StringContent("""{"requireLoginOnLoopback":true}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, toggleResp.StatusCode);
            Assert.True(host.Settings.RequireLoginOnLoopback);

            // Loopback control-plane now requires admin session
            foreach (var endpoint in new[] { "/api/settings", "/api/groups", "/api/workers/pools", "/api/strategy", "/api/approvals", "/api/overview" })
            {
                // No auth -> 401
                var rNoAuth = await client.GetAsync(endpoint);
                Assert.Equal(HttpStatusCode.Unauthorized, rNoAuth.StatusCode);

                // Valid MCP data-plane Bearer token MUST STILL get 401 on EVERY control-plane endpoint!
                using var rBearer = new HttpRequestMessage(HttpMethod.Get, endpoint);
                rBearer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staticMcpToken);
                var bearerResp = await client.SendAsync(rBearer);
                Assert.Equal(HttpStatusCode.Unauthorized, bearerResp.StatusCode);
            }

            // Data-plane MCP endpoint STILL accepts the Bearer token
            using (var mcpReq = new HttpRequestMessage(HttpMethod.Post, "/computer")
            {
                Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", Encoding.UTF8, "application/json"),
            })
            {
                mcpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staticMcpToken);
                var mcpResp = await client.SendAsync(mcpReq);
                Assert.Equal(HttpStatusCode.OK, mcpResp.StatusCode);
            }

            // 7. Login with X-Forwarded-Proto=https sets Secure flag on session cookie
            var rawHandler = new HttpClientHandler { UseCookies = false };
            using var rawClient = new HttpClient(rawHandler) { BaseAddress = new Uri(baseUrl) };
            using (var loginHttps = new HttpRequestMessage(HttpMethod.Post, "/api/admin/auth/login")
            {
                Content = new StringContent("""{"username":"admin","password":"AdminPass!234"}""", Encoding.UTF8, "application/json"),
            })
            {
                loginHttps.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
                var resp = await rawClient.SendAsync(loginHttps);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                string httpsCookie = resp.Headers.GetValues("Set-Cookie").First();
                Assert.Contains("Secure", httpsCookie, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("HttpOnly", httpsCookie, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("SameSite=Strict", httpsCookie, StringComparison.OrdinalIgnoreCase);

                string sessionCookiePair = httpsCookie.Split(';')[0];

                // 8. Authenticated session accesses control-plane endpoint even via public Host & proxy header
                using var authedSettings = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
                authedSettings.Headers.Host = "gw.example.test";
                authedSettings.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.7");
                authedSettings.Headers.TryAddWithoutValidation("Cookie", sessionCookiePair);
                var settingsResp = await rawClient.SendAsync(authedSettings);
                Assert.Equal(HttpStatusCode.OK, settingsResp.StatusCode);

                // 9. Password change rotates/invalidates old sessions
                using var pwReq = new HttpRequestMessage(HttpMethod.Post, "/api/admin/auth/password")
                {
                    Content = new StringContent("""{"currentPassword":"AdminPass!234","newPassword":"NewStrongPass!567"}""", Encoding.UTF8, "application/json"),
                };
                pwReq.Headers.TryAddWithoutValidation("Cookie", sessionCookiePair);
                var pwResp = await rawClient.SendAsync(pwReq);
                Assert.Equal(HttpStatusCode.OK, pwResp.StatusCode);
                string freshCookiePair = pwResp.Headers.GetValues("Set-Cookie").First().Split(';')[0];

                // Old session cookie rejected now
                using var oldSessReq = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
                oldSessReq.Headers.TryAddWithoutValidation("Cookie", sessionCookiePair);
                Assert.Equal(HttpStatusCode.Unauthorized, (await rawClient.SendAsync(oldSessReq)).StatusCode);

                // Fresh session cookie works
                using var newSessReq = new HttpRequestMessage(HttpMethod.Get, "/api/settings");
                newSessReq.Headers.TryAddWithoutValidation("Cookie", freshCookiePair);
                Assert.Equal(HttpStatusCode.OK, (await rawClient.SendAsync(newSessReq)).StatusCode);
            }

            // 10. Brute-force lockout on /api/admin/auth/login -> 5 failures then 429
            for (int i = 0; i < 5; i++)
            {
                var bad = await rawClient.PostAsync("/api/admin/auth/login",
                    new StringContent("""{"username":"admin","password":"wrong-password"}""", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
            }
            var locked = await rawClient.PostAsync("/api/admin/auth/login",
                new StringContent("""{"username":"admin","password":"NewStrongPass!567"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
            Assert.True(locked.Headers.Contains("Retry-After"));
        }
        finally
        {
            await app.StopAsync();
        }
    }

    // ==================== 2. TrustedWorkspaceRoots Allowlist ====================

    [Fact]
    public void TrustedWorkspaceRoots_SkipsUntrustedLocalRules_KeepsGlobalRules()
    {
        string trustedRoot = Path.Combine(_tempDir, "trusted");
        string trustedChild = Path.Combine(trustedRoot, "repo-a");
        string siblingUntrusted = Path.Combine(_tempDir, "trusted-evil");
        string globalRuleFile = Path.Combine(_tempDir, "global-rules.md");
        Directory.CreateDirectory(trustedChild);
        Directory.CreateDirectory(siblingUntrusted);
        File.WriteAllText(Path.Combine(trustedChild, "AGENTS.md"), "TRUSTED_LOCAL_RULE_111", Encoding.UTF8);
        File.WriteAllText(Path.Combine(siblingUntrusted, "AGENTS.md"), "UNTRUSTED_LOCAL_RULE_999", Encoding.UTF8);
        File.WriteAllText(globalRuleFile, "GLOBAL_RULE_MARKER_777", Encoding.UTF8);

        string? prevEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES");
        Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", globalRuleFile);
        try
        {
            var settings = new RuntimeSettings(Path.Combine(_tempDir, "settings.json"));
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                TrustedWorkspaceRoots = [trustedRoot],
            });

            var injector = new WorkspaceRulesInjector();

            // Trusted child receives local + global rules
            string? trustedOut = injector.CollectNewRulesForPath(
                "sess-trusted",
                trustedChild,
                trustedWorkspaceRoots: settings.TrustedWorkspaceRoots);
            Assert.NotNull(trustedOut);
            Assert.Contains("TRUSTED_LOCAL_RULE_111", trustedOut);
            Assert.Contains("GLOBAL_RULE_MARKER_777", trustedOut);

            // Sibling prefix directory MUST be treated as untrusted -> local skipped, global kept
            string? untrustedOut = injector.CollectNewRulesForPath(
                "sess-untrusted",
                siblingUntrusted,
                trustedWorkspaceRoots: settings.TrustedWorkspaceRoots);
            Assert.NotNull(untrustedOut);
            Assert.DoesNotContain("UNTRUSTED_LOCAL_RULE_999", untrustedOut);
            Assert.Contains("GLOBAL_RULE_MARKER_777", untrustedOut);

            // Empty allowlist preserves default behavior (all workspaces trusted)
            string? emptyAllowOut = injector.CollectNewRulesForPath(
                "sess-default",
                siblingUntrusted,
                trustedWorkspaceRoots: []);
            Assert.NotNull(emptyAllowOut);
            Assert.Contains("UNTRUSTED_LOCAL_RULE_999", emptyAllowOut);
        }
        finally
        {
            Environment.SetEnvironmentVariable("COMPUTER_MCP_GLOBAL_RULES", prevEnv);
        }
    }

    // ==================== 3. SQLite WAL StateStore + Idempotent Auto-Migration ====================

    [Fact]
    public async Task SqliteStateStore_WalMode_IdempotentLegacyMigration_WithMalformedLines()
    {
        string dataDir = Path.Combine(_tempDir, "migrate-data");
        Directory.CreateDirectory(dataDir);

        // Seed legacy JSONL/JSON files including malformed lines
        string tokenJsonl = Path.Combine(dataDir, "token-usage.jsonl");
        File.WriteAllLines(tokenJsonl,
        [
            """{"timestamp":"2026-01-01T00:00:00Z","data_source":"computer_mcp","app_type":"mcp","session_id":"s1","origin":"remote","route":"/computer","tool_name":"read_file","ok":true,"elapsed_ms":12,"input_tokens":10,"output_text_tokens":20,"output_image_tokens":0,"saved_image_tokens":0}""",
            "{ this is malformed json line",
            """{"timestamp":"2026-01-01T00:00:01Z","data_source":"computer_mcp","app_type":"mcp","session_id":"s1","origin":"remote","route":"/computer","tool_name":"get_screen_snapshot","ok":true,"elapsed_ms":40,"input_tokens":5,"output_text_tokens":50,"output_image_tokens":0,"saved_image_tokens":1105}""",
        ], Encoding.UTF8);

        string fakeAccessHash = OAuthStore.HashToken("legacy-" + "access-sample");
        string fakeRefreshHash = OAuthStore.HashToken("legacy-" + "refresh-sample");
        string futureExp = DateTimeOffset.UtcNow.AddDays(30).ToString("O");
        string pastExp = DateTimeOffset.UtcNow.AddDays(-1).ToString("O");
        string oauthJson = Path.Combine(dataDir, "oauth-state.json");
        File.WriteAllText(oauthJson, $$"""
            {
              "Clients": {
                "mcp_legacy1": {
                  "ClientId": "mcp_legacy1",
                  "ClientName": "Legacy Client",
                  "RedirectUris": ["http://localhost/cb"],
                  "CreatedAt": "2026-01-01T00:00:00Z"
                }
              },
              "TokensByAccessHash": {
                "{{fakeAccessHash}}": {
                  "AccessTokenHash": "{{fakeAccessHash}}",
                  "RefreshTokenHash": "{{fakeRefreshHash}}",
                  "ClientId": "mcp_legacy1",
                  "AccessExpiresAt": "{{futureExp}}",
                  "RefreshExpiresAt": "{{futureExp}}"
                },
                "EXPIRED_HASH": {
                  "AccessTokenHash": "EXPIRED_HASH",
                  "RefreshTokenHash": "EXPIRED_RF",
                  "ClientId": "mcp_legacy1",
                  "AccessExpiresAt": "{{pastExp}}",
                  "RefreshExpiresAt": "{{pastExp}}"
                }
              },
              "RefreshHashToAccessHash": {}
            }
            """, Encoding.UTF8);

        string strategyJson = Path.Combine(dataDir, "strategy-cache.json");
        File.WriteAllText(strategyJson, """
            {
              "app.exe|MainWnd|Button": {
                "ProcessName": "app.exe",
                "WindowClass": "MainWnd",
                "ControlType": "Button",
                "RecommendedHoldMs": 45,
                "LockedMethod": "bg_message",
                "Tiers": {},
                "Methods": {}
              }
            }
            """, Encoding.UTF8);

        using (var store = StateStore.OpenInDataDir(dataDir))
        {
            Assert.Equal("wal", store.GetPragma("journal_mode")?.ToLowerInvariant());
            Assert.Equal("5000", store.GetPragma("busy_timeout"));

            var first = store.RunLegacyMigrations(dataDir);
            Assert.Equal(2, first.TokenUsageMigrated);
            Assert.Equal(1, first.TokenUsageSkipped);
            Assert.Equal(1, first.OAuthClientsMigrated);
            Assert.Equal(1, first.OAuthTokensMigrated);
            Assert.Equal(1, first.StrategyProfilesMigrated);

            // Legacy files safely archived (not deleted!)
            Assert.False(File.Exists(tokenJsonl));
            Assert.True(File.Exists(tokenJsonl + ".migrated"));
            Assert.True(File.Exists(oauthJson + ".migrated"));
            Assert.True(File.Exists(strategyJson + ".migrated"));

            // Re-running migration is strictly idempotent (zero duplicates)
            var second = store.RunLegacyMigrations(dataDir);
            Assert.Equal(0, second.TokenUsageMigrated);
            Assert.Equal(0, second.OAuthClientsMigrated);
            Assert.Equal(0, second.StrategyProfilesMigrated);
            Assert.Equal(2, store.GetTokenUsageCount());

            // Hydrated collectors see migrated records immediately
            var metrics = new TokenMetricsCollector(stateStore: store);
            Assert.Equal((2L, 1105L), metrics.GetQuickSummary());

            var strat = new StrategyCache(stateStore: store);
            Assert.Equal("bg_message", strat.GetLockedMethod("app.exe", "MainWnd", "Button"));

            var oauth = new OAuthStore(dataDir, "pw", stateStore: store);
            Assert.Equal(1, oauth.RegisteredClientCount);
            Assert.True(oauth.ValidateBearerToken("Bearer " + "legacy-" + "access-sample"));
        }

        // Audit & ApprovalQueue persistence across restart
        using (var store = StateStore.OpenInDataDir(dataDir))
        {
            var audit = new Core.AuditLogger(logPath: null, serverId: "srv", origin: "remote", stateStore: store);
            audit.LogStart("run_cmd", new JsonObject { ["command"] = "echo ok" }, tier: "L1_CLI");
            audit.LogDone("run_cmd", new JsonObject { ["command"] = "echo ok" }, 15, ok: true, tier: "L1_CLI");

            var recent = store.ReadRecentAuditEvents(10);
            Assert.Single(recent);
            Assert.Equal("run_cmd", recent[0].Tool);

            var q1 = new ApprovalQueue(stateStore: store);
            var res1 = await q1.CheckOrEnqueueAsync("run_cmd", "sc stop Spooler", "service-stop", null, "s1", _tempDir,
                waitTimeoutOverride: TimeSpan.FromMilliseconds(20));
            Assert.False(res1.Allowed);
            Assert.NotNull(res1.ApprovalId);

            // Re-open ApprovalQueue backed by same SQLite DB: pending approval + HMAC sig survive!
            var q2 = new ApprovalQueue(stateStore: store);
            var rec = q2.GetById(res1.ApprovalId!);
            Assert.NotNull(rec);
            Assert.True(q2.VerifySignature(rec!.Id, rec.Signature));
            Assert.True(q2.TryDecide(rec.Id, approve: true, decidedBy: "test", signature: rec.Signature, requireSignature: true));
        }
    }

    // ==================== 4. Groups & Model Pools JSON Export/Import ====================

    [Fact]
    public async Task GroupsAndPools_JsonExportImport_WorkAndPreserveLegacyCleanup()
    {
        int port = GetFreePort();
        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = $"http://127.0.0.1:{port}",
            DataDir = Path.Combine(_tempDir, "ie-data"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };
        var host = new McpGatewayHost(cfg, password: "pw");
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

            // Groups export -> import merge
            string groupsExport = await client.GetStringAsync("/api/groups/export");
            Assert.Contains("/computer", groupsExport);

            var grpImport = await client.PostAsync("/api/groups/import",
                new StringContent("""{"groups":[{"path":"/docs","name":"Docs Only","enabled":true,"enabledModules":["file","search"]}],"replace":false}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, grpImport.StatusCode);
            Assert.NotNull(host.Settings.FindEndpointGroup("/docs"));

            // Pools export -> import merge
            string poolsExport = await client.GetStringAsync("/api/workers/pools/export");
            Assert.Contains("coding", poolsExport);

            var poolImport = await client.PostAsync("/api/workers/pools/import",
                new StringContent("""{"pools":[{"name":"review","description":"Code review","targets":[{"channel":"dsh"}]}],"replace":false}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, poolImport.StatusCode);
            Assert.NotNull(host.Settings.WorkerPolicy.FindTier("review"));

            // Native tool count stays strictly 25 and under 5200 token schema budget
            var server = new McpServer();
            var list = await server.HandleMessageAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/list" });
            var tools = list!["result"]!["tools"]!.AsArray();
            Assert.Equal(25, tools.Count);
            var report = TokenEstimator.AnalyzeToolSchemas(tools);
            Assert.True(report.TotalEstimatedTokens < 5200, $"Schema budget exceeded: {report.TotalEstimatedTokens}");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    // ==================== 5. OAuthStore Hardening Regression Tests ====================

    [Fact]
    public void OAuthStore_Hardening_HashedCodes_SingleUse_Pkce_FamilyReuseRevocation_Expiry()
    {
        string dataDir = Path.Combine(_tempDir, "oauth-hard");
        DateTimeOffset fakeNow = DateTimeOffset.UtcNow;

        using var store = StateStore.OpenInDataDir(dataDir);
        var oauth = new OAuthStore(dataDir, "pass-" + "word123", stateStore: store, utcNow: () => fakeNow);

        // Redirect URI rejects fragment & userinfo
        Assert.False(OAuthStore.IsValidRedirectUri("https://example.com/cb#frag"));
        Assert.False(OAuthStore.IsValidRedirectUri("https://user:pass@example.com/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("http://evil.example/cb"));
        Assert.True(OAuthStore.IsValidRedirectUri("http://127.0.0.1:8080/cb"));

        var (client, err) = oauth.RegisterClient("Test", ["http://127.0.0.1:8080/cb"]);
        Assert.Null(err);
        Assert.NotNull(client);

        // PKCE S256 strictly validated
        string verifier = "abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH";
        string challenge = MakePkceChallenge(verifier);
        Assert.False(OAuthStore.IsValidPkceChallenge(challenge, "plain"));
        Assert.False(OAuthStore.IsValidPkceChallenge("too-short", "S256"));
        Assert.True(OAuthStore.IsValidPkceChallenge(challenge, "S256"));

        // Auth code stored strictly as SHA-256 hash in SQLite (never plaintext)
        string code1 = oauth.IssueAuthorizationCode(client!.ClientId, "http://127.0.0.1:8080/cb", challenge);
        using (var conn = new SqliteConnection($"Data Source={store.DbPath};Mode=ReadOnly;Pooling=false"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT code_hash FROM oauth_auth_codes;";
            string storedHash = cmd.ExecuteScalar()!.ToString()!;
            Assert.Equal(OAuthStore.HashToken(code1), storedHash);
            Assert.NotEqual(code1, storedHash);
        }

        // Single-use burn even on wrong verifier
        var (badEx, badErr) = oauth.ExchangeAuthorizationCode(code1, client.ClientId, "http://127.0.0.1:8080/cb", "WRONG_VERIFIER_0123456789_0123456789_0123456789");
        Assert.Null(badEx);
        Assert.Equal("invalid_grant", badErr);
        // Replaying with RIGHT verifier MUST still fail (already burned!)
        var (replayEx, replayErr) = oauth.ExchangeAuthorizationCode(code1, client.ClientId, "http://127.0.0.1:8080/cb", verifier);
        Assert.Null(replayEx);
        Assert.Equal("invalid_grant", replayErr);

        // Expired auth code rejected at exact boundary (<= now)
        string codeExp = oauth.IssueAuthorizationCode(client.ClientId, "http://127.0.0.1:8080/cb", challenge);
        fakeNow = fakeNow.Add(OAuthStore.AuthCodeTtl);
        var (expTok, expErr) = oauth.ExchangeAuthorizationCode(codeExp, client.ClientId, "http://127.0.0.1:8080/cb", verifier);
        Assert.Null(expTok);
        Assert.Equal("invalid_grant", expErr);

        // Valid exchange -> rotation -> replay of old refresh token revokes entire token family!
        string code2 = oauth.IssueAuthorizationCode(client.ClientId, "http://127.0.0.1:8080/cb", challenge);
        var (pair1, exErr) = oauth.ExchangeAuthorizationCode(code2, client.ClientId, "http://127.0.0.1:8080/cb", verifier);
        Assert.Null(exErr);
        Assert.NotNull(pair1);
        Assert.True(oauth.ValidateBearerToken("Bearer " + pair1!.AccessToken));

        var (pair2, refErr) = oauth.RefreshAccessToken(pair1.RefreshToken);
        Assert.Null(refErr);
        Assert.NotNull(pair2);
        Assert.False(oauth.ValidateBearerToken("Bearer " + pair1.AccessToken));
        Assert.True(oauth.ValidateBearerToken("Bearer " + pair2!.AccessToken));

        // Replay old refresh token -> triggers family revocation (even pair2 is invalidated!)
        var (reused, reusedErr) = oauth.RefreshAccessToken(pair1.RefreshToken);
        Assert.Null(reused);
        Assert.Equal("invalid_grant", reusedErr);
        Assert.False(oauth.ValidateBearerToken("Bearer " + pair2.AccessToken));

        // Access token strict expiry check at exact boundary
        string code3 = oauth.IssueAuthorizationCode(client.ClientId, "http://127.0.0.1:8080/cb", challenge);
        var (pair3, _) = oauth.ExchangeAuthorizationCode(code3, client.ClientId, "http://127.0.0.1:8080/cb", verifier);
        fakeNow = fakeNow.Add(OAuthStore.AccessTokenTtl);
        Assert.False(oauth.ValidateBearerToken("Bearer " + pair3!.AccessToken));
        Assert.True(oauth.RevokeRefreshToken(pair3.RefreshToken));
        Assert.False(oauth.RevokeRefreshToken(pair3.RefreshToken));
    }

    // ==================== 6. HttpUpstreamHost Hardening (SSRF / Redirect / Size Cap / Header Isolation) ====================

    [Fact]
    public async Task HttpUpstreamHost_BlocksSsrfRedirectsOversizedResponsesAndHeaderLeaks()
    {
        var audit = new Core.AuditLogger(logPath: null, serverId: "test-up", origin: "remote");

        // 1. URL validation blocks non-http schemes, embedded creds, and cloud metadata IPs
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl("file:///etc/passwd", out _, out _));
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl("http://user:pass@127.0.0.1:9000/mcp", out _, out _));
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl("http://169.254.169.254/latest/meta-data", out _, out _));
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl("http://metadata.google.internal/computeMetadata/v1/", out _, out _));
        Assert.True(HttpUpstreamHost.TryValidateUpstreamUrl("http://127.0.0.1:18702/mcp", out _, out _));

        // 2. Rejects 302 redirect without following
        int calls = 0;
        var redirectHandler = new StubHttpHandler(req =>
        {
            calls++;
            // Ensure no Cookie header is sent
            Assert.False(req.Headers.Contains("Cookie"));
            Assert.Null(req.Headers.Authorization);
            var r = new HttpResponseMessage(HttpStatusCode.Redirect);
            r.Headers.Location = new Uri("https://evil.example/steal");
            return Task.FromResult(r);
        });
        using (var host = new HttpUpstreamHost(
            new ExternalRouteConfig { Id = "redir", Path = "/redir", Url = "http://127.0.0.1:19999/mcp" },
            audit,
            handler: redirectHandler))
        {
            var resp = await host.ForwardAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "ping" });
            Assert.NotNull(resp?["error"]);
            Assert.Contains("redirect", resp!["error"]!["message"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1, calls);
        }

        // 3. Rejects oversized response exceeding cap
        var bigHandler = new StubHttpHandler(_ =>
        {
            string big = new('A', 20_000);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(big, Encoding.UTF8, "application/json"),
            });
        });
        using (var host = new HttpUpstreamHost(
            new ExternalRouteConfig { Id = "big", Path = "/big", Url = "http://127.0.0.1:19999/mcp" },
            audit,
            handler: bigHandler,
            maxRawResponseBytes: 4096))
        {
            var resp = await host.ForwardAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "ping" });
            Assert.NotNull(resp?["error"]);
            Assert.Contains("size cap", resp!["error"]!["message"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
        }

        // 4. Timeout enforcement
        var slowHandler = new StubHttpHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using (var host = new HttpUpstreamHost(
            new ExternalRouteConfig { Id = "slow", Path = "/slow", Url = "http://127.0.0.1:19999/mcp" },
            audit,
            handler: slowHandler,
            timeout: TimeSpan.FromSeconds(1)))
        {
            var resp = await host.ForwardAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "ping" });
            Assert.NotNull(resp?["error"]);
        }
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _fn;
        public StubHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn)
            => _fn = (req, _) => fn(req);
        public StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn)
            => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _fn(request, cancellationToken);
    }
}
