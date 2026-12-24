// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
using Xunit;

namespace ComputerMcp.Tests;

[CollectionDefinition("Phase13AuditSerial", DisableParallelization = true)]
public sealed class Phase13AuditSerialCollection;

[Collection("Phase13AuditSerial")]
public sealed class Phase13OAuthUpstreamAuditTests : IDisposable
{
    private readonly string _tempDir;

    public Phase13OAuthUpstreamAuditTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cmcp-phase13-audit-{Guid.NewGuid():N}");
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

    // ==================== 1. OAuthStore Security Audit Tests ====================

    [Fact]
    public void OAuthStore_RedirectUri_RejectsUnsafeAndOpenRedirectVariants()
    {
        // Valid URIs
        Assert.True(OAuthStore.IsValidRedirectUri("https://example.com/oauth/callback"));
        Assert.True(OAuthStore.IsValidRedirectUri("https://example.com/cb?app=mcp"));
        Assert.True(OAuthStore.IsValidRedirectUri("http://127.0.0.1:8080/cb"));
        Assert.True(OAuthStore.IsValidRedirectUri("http://localhost:3000/cb"));
        Assert.True(OAuthStore.IsValidRedirectUri("http://[::1]:8080/cb"));

        // Non-https & non-loopback (including decimal/hex/octal loopback obfuscations)
        Assert.False(OAuthStore.IsValidRedirectUri("http://evil.example/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("http://127.0.0.1.evil.example/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("http://localhost.evil.example/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("http://127.0.0.2:8080/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("http://2130706433/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("http://0x7f000001/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("http://0177.0.0.1/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("javascript:alert(1)"));
        Assert.False(OAuthStore.IsValidRedirectUri("file:///tmp/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("ftp://example.com/cb"));

        // Fragments (including bare trailing '#')
        Assert.False(OAuthStore.IsValidRedirectUri("https://example.com/cb#frag"));
        Assert.False(OAuthStore.IsValidRedirectUri("https://example.com/cb#"));

        // Embedded credentials (including empty userinfo)
        Assert.False(OAuthStore.IsValidRedirectUri("https://user:pass@example.com/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("https://@example.com/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("http://@127.0.0.1:8080/cb"));

        // Backslash authority confusion & whitespace / CRLF injection
        Assert.False(OAuthStore.IsValidRedirectUri(@"https://trusted.example\@evil.example/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri(@"http://127.0.0.1\@evil.example/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri(" https://example.com/cb"));
        Assert.False(OAuthStore.IsValidRedirectUri("https://example.com/cb "));
        Assert.False(OAuthStore.IsValidRedirectUri("https://example.com/cb\r\nX-Injected: 1"));
        Assert.False(OAuthStore.IsValidRedirectUri("https://example.com/cb\n"));
        Assert.False(OAuthStore.IsValidRedirectUri(""));
        Assert.False(OAuthStore.IsValidRedirectUri(null));
    }

    [Fact]
    public void OAuthStore_Pkce_StrictS256_NoPlainOrTrailingNewlineBypass()
    {
        string verifier = "abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH";
        string challenge = MakePkceChallenge(verifier);

        Assert.True(OAuthStore.IsValidPkceChallenge(challenge, "S256"));
        Assert.True(OAuthStore.IsValidPkceVerifier(verifier));

        // Reject downgrade to plain & non-canonical casing
        Assert.False(OAuthStore.IsValidPkceChallenge(challenge, "plain"));
        Assert.False(OAuthStore.IsValidPkceChallenge(challenge, "s256"));
        Assert.False(OAuthStore.IsValidPkceChallenge(challenge, ""));
        Assert.False(OAuthStore.IsValidPkceChallenge(challenge, null));

        // Reject trailing newline (previously matched by regex '$')
        Assert.False(OAuthStore.IsValidPkceChallenge(challenge + "\n", "S256"));
        Assert.False(OAuthStore.IsValidPkceVerifier(verifier + "\n"));
        Assert.False(OAuthStore.IsValidPkceChallenge("short", "S256"));
        Assert.False(OAuthStore.IsValidPkceVerifier("short"));
    }

    [Fact]
    public void OAuthStore_AuthCode_WrongVerifier_Replay_Expiry_ClientAndRedirectMismatch()
    {
        string dataDir = Path.Combine(_tempDir, "oauth-codes");
        DateTimeOffset now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        var oauth = new OAuthStore(dataDir, "audit-pass-123", utcNow: () => now);

        const string validRedirect = "http://127.0.0.1:8080/callback";
        var (client, regErr) = oauth.RegisterClient("AuditClient", [validRedirect]);
        Assert.Null(regErr);
        Assert.NotNull(client);

        // Register rejects unsafe redirect URI
        var (badClient, badRegErr) = oauth.RegisterClient("BadClient", ["http://evil.example/cb"]);
        Assert.Null(badClient);
        Assert.Equal("invalid_redirect_uri", badRegErr);

        // ValidateClientRedirect rejects unregistered and tampered URIs
        Assert.True(oauth.ValidateClientRedirect(client!.ClientId, validRedirect));
        Assert.False(oauth.ValidateClientRedirect(client.ClientId, "http://127.0.0.1:8080/callback2"));
        Assert.False(oauth.ValidateClientRedirect(client.ClientId, validRedirect + "#"));
        Assert.False(oauth.ValidateClientRedirect("unknown_client", validRedirect));

        string verifier = "valid_verifier_0123456789_0123456789_0123456789";
        string challenge = MakePkceChallenge(verifier);

        // 1. Wrong verifier rejected AND consumes code (replay with right verifier still fails)
        string code1 = oauth.IssueAuthorizationCode(client.ClientId, validRedirect, challenge);
        var (t1, e1) = oauth.ExchangeAuthorizationCode(code1, client.ClientId, validRedirect, "wrong_verifier_0123456789_0123456789_0123456789");
        Assert.Null(t1);
        Assert.Equal("invalid_grant", e1);
        var (t1Replay, e1Replay) = oauth.ExchangeAuthorizationCode(code1, client.ClientId, validRedirect, verifier);
        Assert.Null(t1Replay);
        Assert.Equal("invalid_grant", e1Replay);

        // 2. Tampered redirect_uri rejected AND burns code
        string code2 = oauth.IssueAuthorizationCode(client.ClientId, validRedirect, challenge);
        var (t2, e2) = oauth.ExchangeAuthorizationCode(code2, client.ClientId, "https://evil.example/cb", verifier);
        Assert.Null(t2);
        Assert.Equal("invalid_grant", e2);
        var (t2Replay, e2Replay) = oauth.ExchangeAuthorizationCode(code2, client.ClientId, validRedirect, verifier);
        Assert.Null(t2Replay);
        Assert.Equal("invalid_grant", e2Replay);

        // 3. Mismatched client_id rejected
        string code3 = oauth.IssueAuthorizationCode(client.ClientId, validRedirect, challenge);
        var (t3, e3) = oauth.ExchangeAuthorizationCode(code3, "other_client", validRedirect, verifier);
        Assert.Null(t3);
        Assert.Equal("invalid_client", e3);

        // 4. Expired code rejected at exact boundary (<= now)
        string codeExp = oauth.IssueAuthorizationCode(client.ClientId, validRedirect, challenge);
        now = now.Add(OAuthStore.AuthCodeTtl);
        var (tExp, eExp) = oauth.ExchangeAuthorizationCode(codeExp, client.ClientId, validRedirect, verifier);
        Assert.Null(tExp);
        Assert.Equal("invalid_grant", eExp);

        // 5. Valid exchange -> replay of same code rejected
        string codeOk = oauth.IssueAuthorizationCode(client.ClientId, validRedirect, challenge);
        var (pair1, okErr) = oauth.ExchangeAuthorizationCode(codeOk, client.ClientId, validRedirect, verifier);
        Assert.Null(okErr);
        Assert.NotNull(pair1);
        Assert.True(oauth.ValidateBearerToken("Bearer " + pair1!.AccessToken));

        var (replayOk, replayOkErr) = oauth.ExchangeAuthorizationCode(codeOk, client.ClientId, validRedirect, verifier);
        Assert.Null(replayOk);
        Assert.Equal("invalid_grant", replayOkErr);

        // 6. Persisted disk state never contains plaintext tokens or password
        string persisted = File.ReadAllText(Path.Combine(dataDir, "oauth-state.json"));
        Assert.DoesNotContain(pair1.AccessToken, persisted, StringComparison.Ordinal);
        Assert.DoesNotContain(pair1.RefreshToken, persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("audit-pass-123", persisted, StringComparison.Ordinal);
        Assert.Contains(OAuthStore.HashToken(pair1.AccessToken), persisted, StringComparison.Ordinal);
        Assert.Contains(OAuthStore.HashToken(pair1.RefreshToken), persisted, StringComparison.Ordinal);

        // 7. Refresh rotation & family revocation on reuse
        var (pair2, refErr) = oauth.RefreshAccessToken(pair1.RefreshToken);
        Assert.Null(refErr);
        Assert.NotNull(pair2);
        Assert.False(oauth.ValidateBearerToken("Bearer " + pair1.AccessToken));
        Assert.True(oauth.ValidateBearerToken("Bearer " + pair2!.AccessToken));

        var (reusePair, reuseErr) = oauth.RefreshAccessToken(pair1.RefreshToken);
        Assert.Null(reusePair);
        Assert.Equal("invalid_grant", reuseErr);
        Assert.False(oauth.ValidateBearerToken("Bearer " + pair2.AccessToken));

        // 8. Normal revocation & password verification
        string codeRev = oauth.IssueAuthorizationCode(client.ClientId, validRedirect, challenge);
        var (pairRev, revExErr) = oauth.ExchangeAuthorizationCode(codeRev, client.ClientId, validRedirect, verifier);
        Assert.Null(revExErr);
        Assert.NotNull(pairRev);
        Assert.True(oauth.ValidateBearerToken("Bearer " + pairRev!.AccessToken));
        Assert.True(oauth.RevokeRefreshToken(pairRev.RefreshToken));
        Assert.False(oauth.ValidateBearerToken("Bearer " + pairRev.AccessToken));
        Assert.False(oauth.RevokeRefreshToken(pairRev.RefreshToken));

        Assert.True(oauth.VerifyPassword("audit-pass-123"));
        Assert.False(oauth.VerifyPassword("audit-pass-124"));
        Assert.False(oauth.VerifyPassword(""));
    }

    [Fact]
    public void OAuthStore_ValidateClientRedirect_RejectsTamperedPersistedUnsafeUri()
    {
        string dataDir = Path.Combine(_tempDir, "oauth-tampered");
        Directory.CreateDirectory(dataDir);
        string tamperedJson = """
            {
              "Clients": {
                "mcp_tampered": {
                  "ClientId": "mcp_tampered",
                  "ClientName": "Tampered",
                  "RedirectUris": ["http://evil.example/cb", "https://trusted.example\\@evil.example/cb"],
                  "CreatedAt": "2026-12-24T00:00:00+00:00"
                }
              },
              "TokensByAccessHash": {},
              "RefreshHashToAccessHash": {}
            }
            """;
        File.WriteAllText(Path.Combine(dataDir, "oauth-state.json"), tamperedJson, Encoding.UTF8);

        var oauth = new OAuthStore(dataDir, "pw");
        Assert.False(oauth.ValidateClientRedirect("mcp_tampered", "http://evil.example/cb"));
        Assert.False(oauth.ValidateClientRedirect("mcp_tampered", @"https://trusted.example\@evil.example/cb"));
    }

    // ==================== 2. HttpUpstreamHost Security Audit Tests ====================

    [Fact]
    public void HttpUpstreamHost_TryValidateUpstreamUrl_BlocksBypassVariants()
    {
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl("http://metadata.google.internal./computeMetadata/v1/", out _, out _));
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl("http://[fd00:0ec2:0000:0000:0000:0000:0000:0254]/latest", out _, out _));
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl("http://[fe80::1]/meta", out _, out _));
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl("http://@127.0.0.1:9000/mcp", out _, out _));
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl(@"http://127.0.0.1\@evil.example/mcp", out _, out _));
        Assert.False(HttpUpstreamHost.TryValidateUpstreamUrl("http://127.0.0.1:9000/mcp\r\nX-Test: 1", out _, out _));
        Assert.True(HttpUpstreamHost.TryValidateUpstreamUrl("http://127.0.0.1:18702/mcp", out _, out _));
        Assert.True(HttpUpstreamHost.TryValidateUpstreamUrl("https://mcp.example.com/v1", out _, out _));
    }

    [Fact]
    public async Task HttpUpstreamHost_Loopback302Redirect_DoesNotFollowOrLeakBearerToken()
    {
        string tokenEnv = $"CMCP_TEST_UPSTREAM_TOKEN_{Guid.NewGuid():N}";
        string secretToken = "up_secret_redirect_check_987654";
        Environment.SetEnvironmentVariable(tokenEnv, secretToken);

        using var trapListener = StartLoopbackTcpListener(out int trapPort);
        using var primaryListener = StartLoopbackTcpListener(out int primaryPort);
        int trapHits = 0;
        string? primaryAuth = null;
        string? primaryCookie = null;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        Task trapTask = Task.Run(async () =>
        {
            try
            {
                using var client = await trapListener.AcceptTcpClientAsync(cts.Token);
                Interlocked.Increment(ref trapHits);
                using var stream = client.GetStream();
                byte[] respBytes = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(respBytes, cts.Token);
            }
            catch { }
        });

        Task primaryTask = Task.Run(async () =>
        {
            using var client = await primaryListener.AcceptTcpClientAsync(cts.Token);
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
            string? line;
            while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(cts.Token)))
            {
                if (line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
                    primaryAuth = line["Authorization:".Length..].Trim();
                else if (line.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
                    primaryCookie = line["Cookie:".Length..].Trim();
            }
            string rawResp = $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{trapPort}/steal\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(rawResp), cts.Token);
            await stream.FlushAsync(cts.Token);
        });

        try
        {
            var audit = new AuditLogger(logPath: null, serverId: "audit-http", origin: "remote");
            using var host = new HttpUpstreamHost(
                new ExternalRouteConfig
                {
                    Id = "loopback-redir",
                    Path = "/lr",
                    Url = $"http://127.0.0.1:{primaryPort}/mcp",
                    BearerTokenEnv = tokenEnv,
                },
                audit);

            var resp = await host.ForwardAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "ping" });

            await primaryTask;
            Assert.NotNull(resp?["error"]);
            Assert.Contains("redirect", resp!["error"]!["message"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secretToken, resp["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.Equal($"Bearer {secretToken}", primaryAuth);
            Assert.Null(primaryCookie);
            Assert.Equal(UpstreamState.Offline, host.State);

            await Task.Delay(150);
            Assert.Equal(0, trapHits);
        }
        finally
        {
            Environment.SetEnvironmentVariable(tokenEnv, null);
            cts.Cancel();
            trapListener.Stop();
            primaryListener.Stop();
            try { await trapTask; } catch { }
        }
    }

    [Fact]
    public async Task HttpUpstreamHost_ErrorStatusNonJsonAndException_RedactSecretsAndHandleCrossOriginRedirect()
    {
        string tokenEnv = $"CMCP_TEST_UPSTREAM_REDACT_{Guid.NewGuid():N}";
        string secretToken = "raw_secret_token_alpha_445566";
        Environment.SetEnvironmentVariable(tokenEnv, secretToken);

        try
        {
            var audit = new AuditLogger(logPath: null, serverId: "audit-http", origin: "remote");

            // 1. Upstream HTTP 401 echoes both Bearer header and raw token
            using (var host = new HttpUpstreamHost(
                new ExternalRouteConfig { Id = "err401", Path = "/e", Url = "http://127.0.0.1:19991/mcp", BearerTokenEnv = tokenEnv },
                audit,
                handler: new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent($"Auth failed for Bearer {secretToken} raw={secretToken}", Encoding.UTF8, "text/plain"),
                }))))
            {
                var resp = await host.ForwardAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "ping" });
                string errMsg = resp!["error"]!["message"]!.GetValue<string>();
                Assert.Contains("401", errMsg);
                Assert.DoesNotContain(secretToken, errMsg, StringComparison.Ordinal);
                Assert.DoesNotContain(secretToken, host.LastError ?? string.Empty, StringComparison.Ordinal);
                Assert.Equal(UpstreamState.Offline, host.State);
            }

            // 2. Non-JSON 200 echoes secret token
            using (var host = new HttpUpstreamHost(
                new ExternalRouteConfig { Id = "nonjson", Path = "/n", Url = "http://127.0.0.1:19992/mcp", BearerTokenEnv = tokenEnv },
                audit,
                handler: new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"not-json api_key=leak_value_12345 {secretToken}", Encoding.UTF8, "text/plain"),
                }))))
            {
                var resp = await host.ForwardAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 2, ["method"] = "ping" });
                string errMsg = resp!["error"]!["message"]!.GetValue<string>();
                Assert.DoesNotContain(secretToken, errMsg, StringComparison.Ordinal);
                Assert.DoesNotContain("leak_value_12345", errMsg, StringComparison.Ordinal);
            }

            // 3. Exception message echoes secret token
            using (var host = new HttpUpstreamHost(
                new ExternalRouteConfig { Id = "exc", Path = "/x", Url = "http://127.0.0.1:19993/mcp", BearerTokenEnv = tokenEnv },
                audit,
                handler: new StubHandler(_ => throw new HttpRequestException($"Upstream rejected token {secretToken}"))))
            {
                var resp = await host.ForwardAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 3, ["method"] = "ping" });
                string errMsg = resp!["error"]!["message"]!.GetValue<string>();
                Assert.DoesNotContain(secretToken, errMsg, StringComparison.Ordinal);
                Assert.DoesNotContain(secretToken, host.LastError ?? string.Empty, StringComparison.Ordinal);
            }

            // 4. Handler that silently follows cross-origin redirect is still rejected
            using (var host = new HttpUpstreamHost(
                new ExternalRouteConfig { Id = "cross", Path = "/c", Url = "http://127.0.0.1:19994/mcp", BearerTokenEnv = tokenEnv },
                audit,
                handler: new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://attacker.example/mcp"),
                    Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":4,\"result\":{}}", Encoding.UTF8, "application/json"),
                }))))
            {
                var resp = await host.ForwardAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 4, ["method"] = "ping" });
                Assert.NotNull(resp?["error"]);
                Assert.Contains("redirect", resp!["error"]!["message"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(tokenEnv, null);
        }
    }

    // ==================== 3. StdioUpstreamHost Security Audit Tests ====================

    [Fact]
    public async Task StdioUpstreamHost_ScrubsGatewaySecretEnvVars_FromChildProcess()
    {
        string dumpFile = Path.Combine(_tempDir, "child-env.txt");
        string gwPassVar = "COMPUTER_MCP_GATEWAY_PASSWORD";
        string staticVar = "COMPUTER_MCP_STATIC_TOKEN";
        string notifyVar = "COMPUTER_MCP_NOTIFY_SECRET_TEST";
        string? prevGw = Environment.GetEnvironmentVariable(gwPassVar);
        string? prevStatic = Environment.GetEnvironmentVariable(staticVar);
        string? prevNotify = Environment.GetEnvironmentVariable(notifyVar);

        Environment.SetEnvironmentVariable(gwPassVar, "gw_secret_never_leak");
        Environment.SetEnvironmentVariable(staticVar, "static_secret_never_leak");
        Environment.SetEnvironmentVariable(notifyVar, "notify_secret_never_leak");

        try
        {
            var audit = new AuditLogger(logPath: null, serverId: "audit-stdio", origin: "remote");
            using var host = new StdioUpstreamHost(
                new ExternalRouteConfig
                {
                    Id = "env-check",
                    Path = "/env",
                    Command = "powershell.exe",
                    Args = ["-NoProfile", "-Command", $"Get-ChildItem Env: | ForEach-Object {{ $_.Name + '=' + $_.Value }} | Set-Content -LiteralPath '{dumpFile}'"],
                    Env = new Dictionary<string, string> { ["SAFE_CHILD_VAR"] = "hello_child" },
                },
                audit);

            // Handshake will fail because child exits after dumping env, which is expected.
            await Assert.ThrowsAnyAsync<Exception>(() => host.EnsureStartedAsync());
            Assert.Equal(UpstreamState.Offline, host.State);

            // Wait briefly for file flush
            for (int i = 0; i < 40 && !File.Exists(dumpFile); i++) await Task.Delay(50);
            Assert.True(File.Exists(dumpFile));

            string envDump = await File.ReadAllTextAsync(dumpFile);
            Assert.Contains("SAFE_CHILD_VAR=hello_child", envDump, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("gw_secret_never_leak", envDump, StringComparison.Ordinal);
            Assert.DoesNotContain("static_secret_never_leak", envDump, StringComparison.Ordinal);
            Assert.DoesNotContain("notify_secret_never_leak", envDump, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(gwPassVar, prevGw);
            Environment.SetEnvironmentVariable(staticVar, prevStatic);
            Environment.SetEnvironmentVariable(notifyVar, prevNotify);
        }
    }

    [Fact]
    public async Task StdioUpstreamHost_RedactsSecretsWrittenToChildStderr()
    {
        string rawBearerSecret = "stdio_bearer_leak_778899";
        string rawEnvSecret = "stdio_cfg_secret_11223344";
        var originalErr = Console.Error;
        var captured = new StringWriter();
        Console.SetError(TextWriter.Synchronized(captured));

        try
        {
            var audit = new AuditLogger(logPath: null, serverId: "audit-stdio", origin: "remote");
            using var host = new StdioUpstreamHost(
                new ExternalRouteConfig
                {
                    Id = "stderr-redact",
                    Path = "/sr",
                    Command = "powershell.exe",
                    Args = ["-NoProfile", "-Command", $"[Console]::Error.WriteLine('Bearer {rawBearerSecret}'); [Console]::Error.WriteLine('{rawEnvSecret}'); exit 1"],
                    Env = new Dictionary<string, string> { ["MY_UPSTREAM_API_KEY"] = rawEnvSecret },
                },
                audit);

            await Assert.ThrowsAnyAsync<Exception>(() => host.EnsureStartedAsync());

            string errText = string.Empty;
            for (int i = 0; i < 60; i++)
            {
                errText = captured.ToString();
                int count = errText.Split("[upstream:stderr-redact]", StringSplitOptions.None).Length - 1;
                if (count >= 2) break;
                await Task.Delay(50);
            }

            Assert.True(
                errText.Split("[upstream:stderr-redact]", StringSplitOptions.None).Length - 1 >= 2,
                $"Expected 2 stderr lines from child, got: {errText}");
            Assert.Contains("[REDACTED]", errText, StringComparison.Ordinal);
            Assert.DoesNotContain(rawBearerSecret, errText, StringComparison.Ordinal);
            Assert.DoesNotContain(rawEnvSecret, errText, StringComparison.Ordinal);
        }
        finally
        {
            Console.SetError(originalErr);
        }
    }

    [Fact]
    public async Task StdioUpstreamHost_HandshakeCancelAndDispose_CleansUpChildProcess()
    {
        string pidFile = Path.Combine(_tempDir, "hung-child.pid");
        var audit = new AuditLogger(logPath: null, serverId: "audit-stdio", origin: "remote");

        using var host = new StdioUpstreamHost(
            new ExternalRouteConfig
            {
                Id = "hang-cleanup",
                Path = "/hc",
                Command = "powershell.exe",
                Args = ["-NoProfile", "-Command", $"$PID | Set-Content -Path '{pidFile}'; Start-Sleep -Seconds 30"],
            },
            audit);

        int childPid = 0;
        try
        {
            using var cancelCts = new CancellationTokenSource();
            Task startTask = host.EnsureStartedAsync(cancelCts.Token);

            // Wait until the child process actually writes its PID so cleanup is strictly verified.
            for (int i = 0; i < 50 && !File.Exists(pidFile); i++)
            {
                await Task.Delay(100);
            }
            Assert.True(File.Exists(pidFile), "Child process did not start and write PID file in time.");
            Assert.True(int.TryParse((await File.ReadAllTextAsync(pidFile)).Trim(), out childPid) && childPid > 0);

            cancelCts.Cancel();
            await Assert.ThrowsAnyAsync<Exception>(() => startTask);
            Assert.Equal(UpstreamState.Offline, host.State);

            bool exited = false;
            for (int i = 0; i < 30; i++)
            {
                try
                {
                    using var p = Process.GetProcessById(childPid);
                    if (p.HasExited) { exited = true; break; }
                }
                catch (ArgumentException)
                {
                    exited = true;
                    break;
                }
                await Task.Delay(100);
            }
            Assert.True(exited, $"Child process {childPid} should have been terminated on handshake failure/cancel.");

            // Dispose is idempotent and prevents spawning new processes afterward.
            host.Dispose();
            host.Dispose();
            Assert.Equal(UpstreamState.Stopped, host.State);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => host.EnsureStartedAsync());
        }
        finally
        {
            if (childPid > 0)
            {
                try
                {
                    using var p = Process.GetProcessById(childPid);
                    if (!p.HasExited) p.Kill(entireProcessTree: true);
                }
                catch { }
            }
        }
    }

    [Fact]
    public async Task StdioUpstreamHost_EmptyCommand_FailsCleanly()
    {
        var audit = new AuditLogger(logPath: null, serverId: "audit-stdio", origin: "remote");
        using var host = new StdioUpstreamHost(
            new ExternalRouteConfig { Id = "empty-cmd", Path = "/ec", Command = "   " },
            audit);

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.EnsureStartedAsync());
        Assert.Equal(UpstreamState.Offline, host.State);
        Assert.NotNull(host.LastError);
    }

    // ==================== Helpers ====================

    private static string MakePkceChallenge(string verifier)
    {
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static TcpListener StartLoopbackTcpListener(out int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        port = ((IPEndPoint)listener.LocalEndpoint).Port;
        return listener;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request);
    }
}
