// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa & ComputerMcp contributors

using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class WebPushTests : IDisposable
{
    private readonly string _tempDir;

    public WebPushTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "cmcp-webpush-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void EncryptPayloadAes128Gcm_RoundTripsWithSubscriberPrivateKey()
    {
        using var subscriber = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] uaPub = ExportUncompressed(subscriber.ExportParameters(false));
        byte[] authSecret = RandomNumberGenerator.GetBytes(16);
        string original = "{\"title\":\"ComputerMcp 待审批\",\"body\":\"高危命令测试\",\"url\":\"/ui/approve/apr_1\"}";
        byte[] plaintext = Encoding.UTF8.GetBytes(original);

        byte[] body = WebPushService.EncryptPayloadAes128Gcm(plaintext, uaPub, authSecret);

        // Parse RFC 8188 header: salt(16) || rs(4) || idlen(1=65) || asPub(65) || ciphertext || tag(16)
        Assert.True(body.Length > 16 + 4 + 1 + 65 + 16);
        byte[] salt = body[..16];
        uint rs = BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(16, 4));
        Assert.Equal(4096u, rs);
        Assert.Equal(65, body[20]);
        byte[] asPub = body[21..86];
        Assert.Equal(0x04, asPub[0]);
        byte[] encryptedWithTag = body[86..];
        byte[] ciphertext = encryptedWithTag[..^16];
        byte[] tag = encryptedWithTag[^16..];

        // Subscriber derives the exact same CEK & nonce and decrypts
        using var senderPub = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = asPub[1..33], Y = asPub[33..65] },
        });
        byte[] shared = subscriber.DeriveRawSecretAgreement(senderPub.PublicKey);
        byte[] prkKey = HKDF.Extract(HashAlgorithmName.SHA256, shared, authSecret);
        byte[] prefix = Encoding.ASCII.GetBytes("WebPush: info\0");
        byte[] keyInfo = [.. prefix, .. uaPub, .. asPub];
        byte[] ikm = HKDF.Expand(HashAlgorithmName.SHA256, prkKey, 32, keyInfo);
        byte[] prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        byte[] cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        byte[] nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));

        byte[] decrypted = new byte[ciphertext.Length];
        using (var aes = new AesGcm(cek, 16))
        {
            aes.Decrypt(nonce, ciphertext, tag, decrypted);
        }

        // Strip RFC 8188 trailing delimiter 0x02
        Assert.Equal(0x02, decrypted[^1]);
        string roundTripped = Encoding.UTF8.GetString(decrypted[..^1]);
        Assert.Equal(original, roundTripped);
    }

    [Fact]
    public async Task WebPushEndpoints_SubscribeTestAndPruneGoneSubscription()
    {
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";
        HttpRequestMessage? capturedReq = null;
        byte[]? capturedBody = null;
        HttpStatusCode nextPushStatus = HttpStatusCode.Created;

        using var stubHandler = new StubPushHandler(async req =>
        {
            capturedReq = req;
            capturedBody = req.Content is not null ? await req.Content.ReadAsByteArrayAsync() : null;
            return new HttpResponseMessage(nextPushStatus);
        });

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = baseUrl,
            DataDir = Path.Combine(_tempDir, "data"),
            AuditLogPath = Path.Combine(_tempDir, "audit.jsonl"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        var host = new McpGatewayHost(cfg, password: "test-pw-webpush", notifyHttpHandler: stubHandler);
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 1. Service Worker & Manifest are served with proper headers
            var swResp = await client.GetAsync("/ui/sw.js");
            swResp.EnsureSuccessStatusCode();
            Assert.Equal("/", swResp.Headers.GetValues("Service-Worker-Allowed").Single());
            string swJs = await swResp.Content.ReadAsStringAsync();
            Assert.Contains("showNotification", swJs);
            Assert.Contains("notificationclick", swJs);

            var manResp = await client.GetAsync("/ui/manifest.webmanifest");
            manResp.EnsureSuccessStatusCode();
            Assert.Contains("ComputerMcp", await manResp.Content.ReadAsStringAsync());

            // 2. Status returns VAPID public key (65-byte uncompressed P-256 base64url)
            var status1 = JsonNode.Parse(await client.GetStringAsync("/api/webpush/status"))!;
            string vapidKey = status1["vapidPublicKey"]!.GetValue<string>();
            Assert.Equal(65, WebPushService.Base64UrlDecode(vapidKey).Length);
            Assert.Equal(0, status1["subscriptionCount"]!.GetValue<int>());

            // 3. Subscribe a browser endpoint
            using var subKey = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            string p256dh = WebPushService.Base64UrlEncode(ExportUncompressed(subKey.ExportParameters(false)));
            string auth = WebPushService.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
            string fakeEndpoint = "https://fcm.googleapis.com/fcm/send/fake-sub-12345";

            var subResp = await client.PostAsJsonAsync("/api/webpush/subscribe", new
            {
                endpoint = fakeEndpoint,
                keys = new { p256dh, auth },
            });
            subResp.EnsureSuccessStatusCode();
            Assert.Equal(1, JsonNode.Parse(await subResp.Content.ReadAsStringAsync())!["subscriptionCount"]!.GetValue<int>());

            // 4. Test push sends RFC 8291 aes128gcm body + valid VAPID ES256 JWT
            var testResp = await client.PostAsync("/api/webpush/test", new StringContent("{}", Encoding.UTF8, "application/json"));
            testResp.EnsureSuccessStatusCode();
            var testJson = JsonNode.Parse(await testResp.Content.ReadAsStringAsync())!;
            Assert.True(testJson["ok"]!.GetValue<bool>());
            Assert.Equal(1, testJson["sent"]!.GetValue<int>());

            Assert.NotNull(capturedReq);
            Assert.Equal(fakeEndpoint, capturedReq!.RequestUri!.ToString());
            Assert.Contains("aes128gcm", capturedReq.Content!.Headers.ContentEncoding);
            string authHeader = capturedReq.Headers.GetValues("Authorization").Single();
            Assert.StartsWith("vapid t=", authHeader);
            Assert.Contains($", k={vapidKey}", authHeader);
            Assert.NotNull(capturedBody);
            Assert.True(capturedBody!.Length > 100);

            // Verify ES256 JWT signature against returned VAPID public key
            string jwt = authHeader["vapid t=".Length..authHeader.IndexOf(", k=", StringComparison.Ordinal)];
            string[] jwtParts = jwt.Split('.');
            Assert.Equal(3, jwtParts.Length);
            byte[] vapidPubBytes = WebPushService.Base64UrlDecode(vapidKey);
            using var verifyEcdsa = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = vapidPubBytes[1..33], Y = vapidPubBytes[33..65] },
            });
            Assert.True(verifyEcdsa.VerifyData(
                Encoding.ASCII.GetBytes($"{jwtParts[0]}.{jwtParts[1]}"),
                WebPushService.Base64UrlDecode(jwtParts[2]),
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

            // 5. 410 Gone auto-prunes dead subscription
            nextPushStatus = HttpStatusCode.Gone;
            var testGone = await client.PostAsync("/api/webpush/test", new StringContent("{}", Encoding.UTF8, "application/json"));
            testGone.EnsureSuccessStatusCode();
            var goneJson = JsonNode.Parse(await testGone.Content.ReadAsStringAsync())!;
            Assert.Equal(0, goneJson["sent"]!.GetValue<int>());
            Assert.Equal(1, goneJson["pruned"]!.GetValue<int>());

            var statusAfter = JsonNode.Parse(await client.GetStringAsync("/api/webpush/status"))!;
            Assert.Equal(0, statusAfter["subscriptionCount"]!.GetValue<int>());
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static byte[] ExportUncompressed(ECParameters p)
    {
        byte[] buf = new byte[65];
        buf[0] = 0x04;
        Buffer.BlockCopy(p.Q.X!, 0, buf, 1 + (32 - p.Q.X!.Length), p.Q.X!.Length);
        Buffer.BlockCopy(p.Q.Y!, 0, buf, 33 + (32 - p.Q.Y!.Length), p.Q.Y!.Length);
        return buf;
    }

    private static int GetFreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class StubPushHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request);
    }
}
