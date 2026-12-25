// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa & ComputerMcp contributors

using System.Buffers.Binary;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ComputerMcp.Core;

public sealed record WebPushSendItemResult(
    string EndpointHost,
    bool Ok,
    int? StatusCode = null,
    bool Pruned = false,
    string? Error = null);

public sealed record WebPushBroadcastResult(
    bool Ok,
    int Sent,
    int Failed,
    int Pruned,
    IReadOnlyList<WebPushSendItemResult> Results);

/// <summary>
/// Zero-dependency RFC 8291 (aes128gcm) + RFC 8292 (VAPID ES256) Web Push sender
/// backed by <see cref="StateStore"/> for VAPID keypair and browser subscriptions.
/// </summary>
public sealed class WebPushService : IDisposable
{
    private const string MetaPublicKey = "webpush.vapid.public_key";
    private const string MetaPrivateKey = "webpush.vapid.private_key";
    private const uint RecordSize = 4096;

    private static readonly byte[] WebPushInfoPrefix = Encoding.ASCII.GetBytes("WebPush: info\0");
    private static readonly byte[] CekInfo = Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0");
    private static readonly byte[] NonceInfo = Encoding.ASCII.GetBytes("Content-Encoding: nonce\0");

    private readonly StateStore _stateStore;
    private readonly string _subject;
    private readonly HttpClient _http;
    private readonly bool _allowNonHttpsForTests;
    private readonly object _keyGate = new();
    private string? _cachedPublicKey;
    private byte[]? _cachedPrivatePkcs8;
    private bool _disposed;

    public WebPushService(
        StateStore stateStore,
        string? externalUrl = null,
        HttpMessageHandler? httpHandler = null)
    {
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _subject = ResolveSubject(externalUrl);
        _allowNonHttpsForTests = httpHandler is not null;
        _http = httpHandler is not null
            ? new HttpClient(httpHandler, disposeHandler: false)
            : new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }, disposeHandler: true);
        _http.Timeout = TimeSpan.FromSeconds(12);
    }

    public string GetPublicKey()
    {
        EnsureVapidKeys();
        return _cachedPublicKey!;
    }

    public int SubscriptionCount => _stateStore.ListWebPushSubscriptions().Count;

    public IReadOnlyList<object> ListPublicSubscriptions() =>
        _stateStore.ListWebPushSubscriptions()
            .Select(s => (object)new
            {
                endpointHost = TryGetHost(s.Endpoint),
                endpointPreview = TruncateEndpoint(s.Endpoint),
                userAgent = s.UserAgent,
                createdAtUtc = s.CreatedAtUtc,
                lastSuccessUtc = s.LastSuccessUtc,
            })
            .ToList();

    public void Subscribe(string endpoint, string p256dh, string auth, string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
            throw new ArgumentException("Push endpoint is required.", nameof(endpoint));
        if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri))
            throw new ArgumentException("Invalid push endpoint URL.", nameof(endpoint));
        if (!_allowNonHttpsForTests && !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Push endpoint must use HTTPS.", nameof(endpoint));
        if (!_allowNonHttpsForTests && (uri.IsLoopback || IsPrivateHost(uri.Host)))
            throw new ArgumentException("Push endpoint cannot target a loopback or private host.", nameof(endpoint));

        byte[] pubBytes = Base64UrlDecode(p256dh);
        byte[] authBytes = Base64UrlDecode(auth);
        if (pubBytes.Length != 65 || pubBytes[0] != 0x04)
            throw new ArgumentException("Invalid p256dh key (expected 65-byte uncompressed P-256 point).", nameof(p256dh));
        if (authBytes.Length < 16)
            throw new ArgumentException("Invalid auth secret (expected at least 16 bytes).", nameof(auth));

        string? safeUa = string.IsNullOrWhiteSpace(userAgent)
            ? null
            : (userAgent.Length > 180 ? userAgent[..180] : userAgent);
        _stateStore.UpsertWebPushSubscription(uri.ToString(), p256dh.Trim(), auth.Trim(), safeUa);
    }

    public bool Unsubscribe(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) return false;
        return _stateStore.DeleteWebPushSubscription(endpoint.Trim());
    }

    public async Task<WebPushBroadcastResult> BroadcastAsync(
        string title,
        string body,
        string url = "/ui",
        string? tag = null,
        bool requireInteraction = false,
        int ttlSeconds = 300,
        CancellationToken ct = default)
    {
        var subs = _stateStore.ListWebPushSubscriptions();
        if (subs.Count == 0)
        {
            return new WebPushBroadcastResult(Ok: true, Sent: 0, Failed: 0, Pruned: 0, Results: []);
        }

        EnsureVapidKeys();

        string safeTitle = string.IsNullOrWhiteSpace(title) ? "ComputerMcp" : (title.Length > 120 ? title[..120] : title);
        string safeBody = body.Length > 360 ? body[..360] + "..." : body;
        string json = JsonSerializer.Serialize(new
        {
            title = safeTitle,
            body = safeBody,
            url = string.IsNullOrWhiteSpace(url) ? "/ui" : url,
            tag = string.IsNullOrWhiteSpace(tag) ? "cmcp-general" : tag,
            requireInteraction,
        });
        byte[] payloadUtf8 = Encoding.UTF8.GetBytes(json);

        var tasks = subs.Select(sub => SendSingleAsync(sub, payloadUtf8, ttlSeconds, ct)).ToArray();
        WebPushSendItemResult[] results = await Task.WhenAll(tasks);

        int sent = results.Count(r => r.Ok);
        int pruned = results.Count(r => r.Pruned);
        int failed = results.Length - sent;
        return new WebPushBroadcastResult(
            Ok: sent > 0 || subs.Count == 0,
            Sent: sent,
            Failed: failed,
            Pruned: pruned,
            Results: results);
    }

    private async Task<WebPushSendItemResult> SendSingleAsync(
        StateStore.WebPushSubscriptionRow sub,
        byte[] payloadUtf8,
        int ttlSeconds,
        CancellationToken ct)
    {
        string host = TryGetHost(sub.Endpoint);
        try
        {
            if (!Uri.TryCreate(sub.Endpoint, UriKind.Absolute, out var endpointUri))
            {
                _stateStore.DeleteWebPushSubscription(sub.Endpoint);
                return new WebPushSendItemResult(host, false, null, Pruned: true, Error: "Invalid endpoint URI");
            }

            byte[] encrypted = EncryptPayloadAes128Gcm(
                payloadUtf8,
                Base64UrlDecode(sub.P256dh),
                Base64UrlDecode(sub.Auth));

            string audience = $"{endpointUri.Scheme}://{endpointUri.Authority}";
            string jwt = CreateVapidJwt(audience);

            using var req = new HttpRequestMessage(HttpMethod.Post, endpointUri);
            req.Content = new ByteArrayContent(encrypted);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            req.Content.Headers.ContentEncoding.Add("aes128gcm");
            req.Headers.TryAddWithoutValidation("TTL", Math.Clamp(ttlSeconds, 60, 86400).ToString());
            req.Headers.TryAddWithoutValidation("Urgency", "high");
            req.Headers.TryAddWithoutValidation("Authorization", $"vapid t={jwt}, k={_cachedPublicKey}");

            using var resp = await _http.SendAsync(req, ct);
            int status = (int)resp.StatusCode;
            if (resp.IsSuccessStatusCode)
            {
                _stateStore.TouchWebPushSubscriptionSuccess(sub.Endpoint);
                return new WebPushSendItemResult(host, true, status);
            }

            if (resp.StatusCode == HttpStatusCode.Gone || resp.StatusCode == HttpStatusCode.NotFound)
            {
                _stateStore.DeleteWebPushSubscription(sub.Endpoint);
                return new WebPushSendItemResult(host, false, status, Pruned: true, Error: $"Subscription expired ({status})");
            }

            string errBody = await resp.Content.ReadAsStringAsync(ct);
            if (errBody.Length > 180) errBody = errBody[..180];
            return new WebPushSendItemResult(host, false, status, Pruned: false, Error: $"HTTP {status}: {errBody}");
        }
        catch (Exception ex)
        {
            return new WebPushSendItemResult(host, false, null, Pruned: false, Error: ex.Message);
        }
    }

    internal static byte[] EncryptPayloadAes128Gcm(byte[] plaintextUtf8, byte[] uaPublic, byte[] authSecret)
    {
        if (uaPublic.Length != 65 || uaPublic[0] != 0x04)
            throw new ArgumentException("Invalid subscriber public key.");

        var peerParams = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint
            {
                X = uaPublic[1..33],
                Y = uaPublic[33..65],
            },
        };

        using var peer = ECDiffieHellman.Create(peerParams);
        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);

        byte[] asPublic = ExportUncompressedPoint(ephemeral.ExportParameters(includePrivateParameters: false));
        byte[] ecdhSecret = ephemeral.DeriveRawSecretAgreement(peer.PublicKey);

        // RFC 8291 §3.3
        byte[] prkKey = HKDF.Extract(HashAlgorithmName.SHA256, ecdhSecret, authSecret);
        byte[] keyInfo = new byte[WebPushInfoPrefix.Length + uaPublic.Length + asPublic.Length];
        Buffer.BlockCopy(WebPushInfoPrefix, 0, keyInfo, 0, WebPushInfoPrefix.Length);
        Buffer.BlockCopy(uaPublic, 0, keyInfo, WebPushInfoPrefix.Length, uaPublic.Length);
        Buffer.BlockCopy(asPublic, 0, keyInfo, WebPushInfoPrefix.Length + uaPublic.Length, asPublic.Length);
        byte[] ikm = HKDF.Expand(HashAlgorithmName.SHA256, prkKey, 32, keyInfo);

        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        byte[] cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, CekInfo);
        byte[] nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, NonceInfo);

        // RFC 8188 final record delimiter 0x02
        byte[] padded = new byte[plaintextUtf8.Length + 1];
        Buffer.BlockCopy(plaintextUtf8, 0, padded, 0, plaintextUtf8.Length);
        padded[^1] = 0x02;

        byte[] ciphertext = new byte[padded.Length];
        byte[] tag = new byte[16];
        using (var aes = new AesGcm(cek, 16))
        {
            aes.Encrypt(nonce, padded, ciphertext, tag);
        }

        // Header: salt(16) || rs(4 BE) || idlen(1=65) || asPublic(65)
        byte[] output = new byte[16 + 4 + 1 + 65 + ciphertext.Length + tag.Length];
        int offset = 0;
        Buffer.BlockCopy(salt, 0, output, offset, 16);
        offset += 16;
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(offset, 4), RecordSize);
        offset += 4;
        output[offset++] = 65;
        Buffer.BlockCopy(asPublic, 0, output, offset, 65);
        offset += 65;
        Buffer.BlockCopy(ciphertext, 0, output, offset, ciphertext.Length);
        offset += ciphertext.Length;
        Buffer.BlockCopy(tag, 0, output, offset, tag.Length);
        return output;
    }

    private string CreateVapidJwt(string audience)
    {
        EnsureVapidKeys();
        long exp = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds();
        string headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"));
        string payloadJson = JsonSerializer.Serialize(new { aud = audience, exp, sub = _subject });
        string payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        string signingInput = $"{headerB64}.{payloadB64}";

        using var ecdsa = ECDsa.Create();
        ecdsa.ImportPkcs8PrivateKey(_cachedPrivatePkcs8!, out _);
        byte[] sig = ecdsa.SignData(
            Encoding.ASCII.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{signingInput}.{Base64UrlEncode(sig)}";
    }

    private void EnsureVapidKeys()
    {
        if (_cachedPublicKey is not null && _cachedPrivatePkcs8 is not null) return;
        lock (_keyGate)
        {
            if (_cachedPublicKey is not null && _cachedPrivatePkcs8 is not null) return;
            string? pub = _stateStore.GetMeta(MetaPublicKey);
            string? priv = _stateStore.GetMeta(MetaPrivateKey);
            if (!string.IsNullOrWhiteSpace(pub) && !string.IsNullOrWhiteSpace(priv))
            {
                _cachedPublicKey = pub;
                _cachedPrivatePkcs8 = Convert.FromBase64String(priv);
                return;
            }

            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            byte[] pubPoint = ExportUncompressedPoint(ecdsa.ExportParameters(includePrivateParameters: false));
            byte[] privPkcs8 = ecdsa.ExportPkcs8PrivateKey();
            string pubB64Url = Base64UrlEncode(pubPoint);
            string privB64 = Convert.ToBase64String(privPkcs8);

            _stateStore.SetMeta(MetaPublicKey, pubB64Url);
            _stateStore.SetMeta(MetaPrivateKey, privB64);
            _cachedPublicKey = pubB64Url;
            _cachedPrivatePkcs8 = privPkcs8;
        }
    }

    private static byte[] ExportUncompressedPoint(ECParameters p)
    {
        byte[] buf = new byte[65];
        buf[0] = 0x04;
        byte[] x = p.Q.X ?? throw new InvalidOperationException("Missing EC point X.");
        byte[] y = p.Q.Y ?? throw new InvalidOperationException("Missing EC point Y.");
        Buffer.BlockCopy(x, 0, buf, 1 + (32 - x.Length), x.Length);
        Buffer.BlockCopy(y, 0, buf, 33 + (32 - y.Length), y.Length);
        return buf;
    }

    private static string ResolveSubject(string? externalUrl)
    {
        if (!string.IsNullOrWhiteSpace(externalUrl)
            && Uri.TryCreate(externalUrl.Trim(), UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)
            && !uri.IsLoopback)
        {
            return $"{uri.Scheme}://{uri.Authority}";
        }
        return "mailto:admin@computermcp.local";
    }

    private static bool IsPrivateHost(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        byte[] b = ip.GetAddressBytes();
        if (b.Length == 4)
        {
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254);
        }
        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal;
    }

    private static string TryGetHost(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var u) ? u.Host : "unknown";

    private static string TruncateEndpoint(string endpoint) =>
        endpoint.Length <= 56 ? endpoint : endpoint[..36] + "..." + endpoint[^14..];

    internal static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] Base64UrlDecode(string input)
    {
        string s = input.Trim().Replace('-', '+').Replace('_', '/');
        int mod = s.Length % 4;
        if (mod == 2) s += "==";
        else if (mod == 3) s += "=";
        else if (mod == 1) throw new FormatException("Invalid Base64Url length.");
        return Convert.FromBase64String(s);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _http.Dispose();
    }
}
