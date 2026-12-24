// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ComputerMcp.Core;

namespace ComputerMcp.Gateway;

public sealed record OAuthClientRecord(
    string ClientId,
    string ClientName,
    List<string> RedirectUris,
    DateTimeOffset CreatedAt);

public sealed record AuthCodeRecord(
    string CodeHash,
    string ClientId,
    string RedirectUri,
    string CodeChallenge,
    DateTimeOffset ExpiresAt);

public sealed record StoredTokenRecord(
    string AccessTokenHash,
    string RefreshTokenHash,
    string ClientId,
    DateTimeOffset AccessExpiresAt,
    DateTimeOffset RefreshExpiresAt,
    string FamilyId = "");

public sealed record IssuedTokenPair(
    string AccessToken,
    string RefreshToken,
    string ClientId,
    DateTimeOffset AccessExpiresAt,
    DateTimeOffset RefreshExpiresAt);

internal sealed class PersistedOAuthState
{
    public Dictionary<string, OAuthClientRecord> Clients { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, StoredTokenRecord> TokensByAccessHash { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> RefreshHashToAccessHash { get; set; } = new(StringComparer.Ordinal);
}

public sealed class OAuthStore
{
    public const int MaxRegisteredClients = 50;
    public const int MaxPendingAuthCodes = 500;
    public static readonly TimeSpan AuthCodeTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan AccessTokenTtl = TimeSpan.FromHours(24);
    public static readonly TimeSpan RefreshTokenTtl = TimeSpan.FromDays(90);

    private static readonly Regex Base64UrlChallengeRegex = new(@"^[A-Za-z0-9\-_]{43,128}\z", RegexOptions.Compiled);
    private static readonly Regex PkceVerifierRegex = new(@"^[A-Za-z0-9\-._~]{43,128}\z", RegexOptions.Compiled);
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly object _persistLock = new();
    private readonly object _tokenGate = new();
    private readonly string? _stateFilePath;
    private readonly StateStore? _stateStore;
    private readonly string? _password;
    private readonly string? _staticBearerToken;
    private readonly Func<DateTimeOffset> _utcNow;

    private readonly ConcurrentDictionary<string, OAuthClientRecord> _clients = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AuthCodeRecord> _codesByHash = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, StoredTokenRecord> _tokensByAccessHash = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _refreshHashToAccessHash = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string FamilyId, DateTimeOffset ExpiresAt)> _usedRefreshHashes = new(StringComparer.Ordinal);

    public OAuthStore(
        string dataDir,
        string? password,
        string? staticBearerToken = null,
        StateStore? stateStore = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        _stateStore = stateStore;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _password = password;
        _staticBearerToken = staticBearerToken;

        if (_stateStore is not null)
        {
            _stateFilePath = null;
            LoadFromStateStore();
        }
        else
        {
            string fullDataDir = Path.GetFullPath(dataDir);
            Directory.CreateDirectory(fullDataDir);
            _stateFilePath = Path.Combine(fullDataDir, "oauth-state.json");
            LoadFromDisk();
        }
    }

    public int RegisteredClientCount => _clients.Count;
    public int ActiveTokenCount
    {
        get
        {
            var now = _utcNow();
            return _tokensByAccessHash.Values.Count(t => t.AccessExpiresAt > now);
        }
    }
    public bool PasswordConfigured => !string.IsNullOrWhiteSpace(_password);

    public bool VerifyPassword(string? input)
    {
        if (string.IsNullOrEmpty(_password) || string.IsNullOrEmpty(input)) return false;
        byte[] expected = SafeSha256.HashData(Utf8NoBom.GetBytes(_password));
        byte[] actual = SafeSha256.HashData(Utf8NoBom.GetBytes(input));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    public static bool IsValidRedirectUri(string? rawUri)
    {
        if (string.IsNullOrWhiteSpace(rawUri)) return false;
        // Reject leading/trailing whitespace, control characters, backslashes (browser authority confusion),
        // and any '#' fragment (including empty trailing '#', which Uri.Fragment reports as "").
        if (!string.Equals(rawUri, rawUri.Trim(), StringComparison.Ordinal)) return false;
        if (rawUri.Contains('\\') || rawUri.Contains('#')) return false;
        if (rawUri.Any(c => c < 0x20 || c == 0x7F)) return false;

        int schemeSep = rawUri.IndexOf("://", StringComparison.Ordinal);
        if (schemeSep <= 0) return false;
        int authStart = schemeSep + 3;
        int authEnd = rawUri.IndexOfAny(['/', '?'], authStart);
        string authority = authEnd < 0 ? rawUri[authStart..] : rawUri[authStart..authEnd];
        // Reject embedded credentials including empty userinfo (e.g. "https://@host/cb"), which Uri.UserInfo omits.
        if (authority.Contains('@')) return false;

        if (!Uri.TryCreate(rawUri, UriKind.Absolute, out Uri? uri)) return false;
        // OAuth 2.1 / RFC 6749 §3.1.2: forbid fragments, embedded credentials, and empty hosts
        if (!string.IsNullOrEmpty(uri.Fragment)) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
        if (string.IsNullOrWhiteSpace(uri.Host)) return false;

        string authorityHost = ExtractAuthorityHost(authority);
        if (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return true;
        if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
            (authorityHost.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
             authorityHost.Equals("127.0.0.1", StringComparison.Ordinal) ||
             authorityHost.Equals("::1", StringComparison.Ordinal) ||
             authorityHost.Equals("[::1]", StringComparison.Ordinal)))
        {
            return true;
        }
        return false;
    }

    private static string ExtractAuthorityHost(string authority)
    {
        if (authority.StartsWith('['))
        {
            int closeBracket = authority.IndexOf(']');
            return closeBracket > 0 ? authority[..(closeBracket + 1)] : string.Empty;
        }
        int colon = authority.IndexOf(':');
        return colon >= 0 ? authority[..colon] : authority;
    }

    public (OAuthClientRecord? Client, string? Error) RegisterClient(string? clientName, List<string> redirectUris)
    {
        if (_clients.Count >= MaxRegisteredClients)
        {
            return (null, "client_registration_limit_reached");
        }

        if (redirectUris is null || redirectUris.Count == 0 || redirectUris.Any(u => !IsValidRedirectUri(u)))
        {
            return (null, "invalid_redirect_uri");
        }

        string clientId = "mcp_" + GenerateRandomUrlToken(18);
        var record = new OAuthClientRecord(
            ClientId: clientId,
            ClientName: string.IsNullOrWhiteSpace(clientName) ? "MCP Client" : clientName.Trim(),
            RedirectUris: redirectUris.Distinct(StringComparer.Ordinal).ToList(),
            CreatedAt: _utcNow());
        _clients[clientId] = record;
        PersistClient(record);
        return (record, null);
    }

    public bool ValidateClientRedirect(string? clientId, string? redirectUri)
    {
        if (string.IsNullOrWhiteSpace(clientId) || !IsValidRedirectUri(redirectUri)) return false;
        if (!_clients.TryGetValue(clientId, out var client)) return false;
        return client.RedirectUris.Contains(redirectUri!, StringComparer.Ordinal);
    }

    public static bool IsValidPkceChallenge(string? challenge, string? method)
    {
        if (string.IsNullOrWhiteSpace(challenge) || !Base64UrlChallengeRegex.IsMatch(challenge)) return false;
        // RFC 7636 §4.3: code_challenge_method is case-sensitive "S256" (reject "plain" and downgrades).
        return string.Equals(method, "S256", StringComparison.Ordinal);
    }

    public static bool IsValidPkceVerifier(string? verifier) =>
        !string.IsNullOrWhiteSpace(verifier) && PkceVerifierRegex.IsMatch(verifier);

    public string IssueAuthorizationCode(string clientId, string redirectUri, string codeChallenge)
    {
        var now = _utcNow();
        PruneExpiredCodes(now);

        if (_codesByHash.Count >= MaxPendingAuthCodes)
        {
            foreach (var old in _codesByHash.OrderBy(kv => kv.Value.ExpiresAt).Take(_codesByHash.Count - MaxPendingAuthCodes + 1))
            {
                _codesByHash.TryRemove(old.Key, out _);
            }
        }

        string rawCode = GenerateRandomUrlToken(24);
        string codeHash = HashToken(rawCode);
        var record = new AuthCodeRecord(
            CodeHash: codeHash,
            ClientId: clientId,
            RedirectUri: redirectUri,
            CodeChallenge: codeChallenge,
            ExpiresAt: now.Add(AuthCodeTtl));

        _codesByHash[codeHash] = record;
        _stateStore?.InsertAuthCode(new OAuthAuthCodeDbRow(
            record.CodeHash, record.ClientId, record.RedirectUri, record.CodeChallenge, record.ExpiresAt));
        return rawCode;
    }

    public (IssuedTokenPair? Token, string? Error) ExchangeAuthorizationCode(
        string code,
        string? clientId,
        string? redirectUri,
        string? codeVerifier)
    {
        if (string.IsNullOrWhiteSpace(code))
            return (null, "invalid_grant");

        string codeHash = HashToken(code);
        AuthCodeRecord? record = null;

        // Single-use guarantee: ALWAYS consume atomically regardless of subsequent validation outcome.
        if (_stateStore is not null)
        {
            var dbRow = _stateStore.ConsumeAuthCode(codeHash);
            _codesByHash.TryRemove(codeHash, out _);
            if (dbRow is not null)
            {
                record = new AuthCodeRecord(dbRow.CodeHash, dbRow.ClientId, dbRow.RedirectUri, dbRow.CodeChallenge, dbRow.ExpiresAt);
            }
        }
        else if (_codesByHash.TryRemove(codeHash, out var memRec))
        {
            record = memRec;
        }

        if (record is null)
            return (null, "invalid_grant");

        if (record.ExpiresAt <= _utcNow())
            return (null, "invalid_grant");

        if (string.IsNullOrWhiteSpace(clientId) || !string.Equals(record.ClientId, clientId, StringComparison.Ordinal))
            return (null, "invalid_client");

        if (string.IsNullOrWhiteSpace(redirectUri) || !string.Equals(record.RedirectUri, redirectUri, StringComparison.Ordinal))
            return (null, "invalid_grant");

        // Mandatory OAuth 2.1 PKCE S256 verification
        if (!IsValidPkceVerifier(codeVerifier))
            return (null, "invalid_grant");

        string computed = Base64UrlEncode(SafeSha256.HashData(Encoding.ASCII.GetBytes(codeVerifier!)));
        if (!FixedTimeEqualsUtf8(record.CodeChallenge, computed))
            return (null, "invalid_grant");

        lock (_tokenGate)
        {
            string familyId = "fam_" + GenerateRandomUrlToken(12);
            var token = CreateAndStoreTokenUnsafe(record.ClientId, familyId);
            return (token, null);
        }
    }

    public (IssuedTokenPair? Token, string? Error) RefreshAccessToken(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return (null, "invalid_grant");

        string refreshHash = HashToken(refreshToken);
        var now = _utcNow();

        lock (_tokenGate)
        {
            PruneExpiredTokensUnsafe(now);

            // Reuse detection: if an already-rotated refresh token is replayed, revoke the entire token family!
            string? reusedFamily = null;
            if (_usedRefreshHashes.TryGetValue(refreshHash, out var usedEntry) && usedEntry.ExpiresAt > now)
            {
                reusedFamily = usedEntry.FamilyId;
            }
            else if (_stateStore is not null)
            {
                reusedFamily = _stateStore.FindUsedRefreshTokenFamily(refreshHash, now);
            }

            if (!string.IsNullOrEmpty(reusedFamily))
            {
                RevokeTokenFamilyUnsafe(reusedFamily);
                return (null, "invalid_grant");
            }

            if (!_refreshHashToAccessHash.TryGetValue(refreshHash, out string? oldAccessHash))
                return (null, "invalid_grant");

            if (!_tokensByAccessHash.TryGetValue(oldAccessHash, out var existing))
                return (null, "invalid_grant");

            if (existing.RefreshExpiresAt <= now)
            {
                _tokensByAccessHash.TryRemove(oldAccessHash, out _);
                _refreshHashToAccessHash.TryRemove(refreshHash, out _);
                if (_stateStore is not null) _stateStore.DeleteOAuthToken(oldAccessHash);
                else SaveToDisk();
                return (null, "invalid_grant");
            }

            string familyId = string.IsNullOrWhiteSpace(existing.FamilyId)
                ? "fam_" + GenerateRandomUrlToken(12)
                : existing.FamilyId;

            _tokensByAccessHash.TryRemove(oldAccessHash, out _);
            _refreshHashToAccessHash.TryRemove(refreshHash, out _);
            _usedRefreshHashes[refreshHash] = (familyId, existing.RefreshExpiresAt);

            var (pair, stored) = BuildTokenPair(existing.ClientId, familyId, now);
            _tokensByAccessHash[stored.AccessTokenHash] = stored;
            _refreshHashToAccessHash[stored.RefreshTokenHash] = stored.AccessTokenHash;

            if (_stateStore is not null)
            {
                _stateStore.RotateOAuthToken(
                    oldAccessHash,
                    refreshHash,
                    familyId,
                    existing.RefreshExpiresAt,
                    new OAuthTokenDbRow(stored.AccessTokenHash, stored.RefreshTokenHash, stored.ClientId, stored.FamilyId, stored.AccessExpiresAt, stored.RefreshExpiresAt));
            }
            else
            {
                SaveToDisk();
            }

            return (pair, null);
        }
    }

    public bool RevokeRefreshToken(string? refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return false;
        string refreshHash = HashToken(refreshToken);

        lock (_tokenGate)
        {
            if (!_refreshHashToAccessHash.TryRemove(refreshHash, out string? accessHash))
                return false;

            if (_tokensByAccessHash.TryRemove(accessHash, out var existing))
            {
                string familyId = string.IsNullOrWhiteSpace(existing.FamilyId) ? "fam_" + refreshHash[..12] : existing.FamilyId;
                _usedRefreshHashes[refreshHash] = (familyId, existing.RefreshExpiresAt);
                if (_stateStore is not null) _stateStore.DeleteOAuthToken(accessHash);
                else SaveToDisk();
                return true;
            }
            return false;
        }
    }

    public int RevokeAllTokensForClient(string clientId)
    {
        if (string.IsNullOrWhiteSpace(clientId)) return 0;
        lock (_tokenGate)
        {
            int removed = 0;
            foreach (var kv in _tokensByAccessHash.Where(kv => string.Equals(kv.Value.ClientId, clientId, StringComparison.Ordinal)).ToList())
            {
                if (_tokensByAccessHash.TryRemove(kv.Key, out var rec))
                {
                    _refreshHashToAccessHash.TryRemove(rec.RefreshTokenHash, out _);
                    removed++;
                }
            }
            if (_stateStore is not null)
            {
                _stateStore.DeleteOAuthTokensByClient(clientId);
            }
            else if (removed > 0)
            {
                SaveToDisk();
            }
            return removed;
        }
    }

    public bool ValidateBearerToken(string? authorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader)) return false;
        const string prefix = "Bearer ";
        if (!authorizationHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;

        string token = authorizationHeader[prefix.Length..].Trim();
        if (string.IsNullOrEmpty(token)) return false;

        if (!string.IsNullOrEmpty(_staticBearerToken))
        {
            byte[] a = SafeSha256.HashData(Utf8NoBom.GetBytes(_staticBearerToken));
            byte[] b = SafeSha256.HashData(Utf8NoBom.GetBytes(token));
            if (CryptographicOperations.FixedTimeEquals(a, b)) return true;
        }

        string accessHash = HashToken(token);
        if (_tokensByAccessHash.TryGetValue(accessHash, out var record))
        {
            return record.AccessExpiresAt > _utcNow();
        }

        return false;
    }

    private IssuedTokenPair CreateAndStoreTokenUnsafe(string clientId, string familyId)
    {
        var now = _utcNow();
        var (pair, stored) = BuildTokenPair(clientId, familyId, now);
        _tokensByAccessHash[stored.AccessTokenHash] = stored;
        _refreshHashToAccessHash[stored.RefreshTokenHash] = stored.AccessTokenHash;

        if (_stateStore is not null)
        {
            _stateStore.UpsertOAuthToken(new OAuthTokenDbRow(
                stored.AccessTokenHash, stored.RefreshTokenHash, stored.ClientId, stored.FamilyId,
                stored.AccessExpiresAt, stored.RefreshExpiresAt));
        }
        else
        {
            SaveToDisk();
        }

        return pair;
    }

    private static (IssuedTokenPair Pair, StoredTokenRecord Stored) BuildTokenPair(string clientId, string familyId, DateTimeOffset now)
    {
        string rawAccess = "at_" + GenerateRandomUrlToken(32);
        string rawRefresh = "rt_" + GenerateRandomUrlToken(32);
        string accessHash = HashToken(rawAccess);
        string refreshHash = HashToken(rawRefresh);
        var accessExp = now.Add(AccessTokenTtl);
        var refreshExp = now.Add(RefreshTokenTtl);

        var stored = new StoredTokenRecord(
            AccessTokenHash: accessHash,
            RefreshTokenHash: refreshHash,
            ClientId: clientId,
            AccessExpiresAt: accessExp,
            RefreshExpiresAt: refreshExp,
            FamilyId: familyId);

        return (new IssuedTokenPair(rawAccess, rawRefresh, clientId, accessExp, refreshExp), stored);
    }

    private void RevokeTokenFamilyUnsafe(string familyId)
    {
        bool changed = false;
        foreach (var kv in _tokensByAccessHash.Where(kv => string.Equals(kv.Value.FamilyId, familyId, StringComparison.Ordinal)).ToList())
        {
            if (_tokensByAccessHash.TryRemove(kv.Key, out var rec))
            {
                _refreshHashToAccessHash.TryRemove(rec.RefreshTokenHash, out _);
                changed = true;
            }
        }
        if (_stateStore is not null)
        {
            _stateStore.DeleteOAuthTokensByFamily(familyId);
        }
        else if (changed)
        {
            SaveToDisk();
        }
    }

    private void PruneExpiredCodes(DateTimeOffset now)
    {
        foreach (var kv in _codesByHash)
        {
            if (kv.Value.ExpiresAt <= now) _codesByHash.TryRemove(kv.Key, out _);
        }
        _stateStore?.PruneExpiredOAuth(now);
    }

    private void PruneExpiredTokensUnsafe(DateTimeOffset now)
    {
        foreach (var kv in _tokensByAccessHash)
        {
            if (kv.Value.RefreshExpiresAt <= now && _tokensByAccessHash.TryRemove(kv.Key, out var rec))
            {
                _refreshHashToAccessHash.TryRemove(rec.RefreshTokenHash, out _);
            }
        }
        foreach (var kv in _usedRefreshHashes)
        {
            if (kv.Value.ExpiresAt <= now) _usedRefreshHashes.TryRemove(kv.Key, out _);
        }
    }

    private void LoadFromStateStore()
    {
        try
        {
            var now = _utcNow();
            _stateStore!.PruneExpiredOAuth(now);
            foreach (var c in _stateStore.LoadOAuthClients())
            {
                _clients[c.ClientId] = new OAuthClientRecord(c.ClientId, c.ClientName, c.RedirectUris, c.CreatedAt);
            }
            foreach (var t in _stateStore.LoadActiveOAuthTokens(now))
            {
                _tokensByAccessHash[t.AccessTokenHash] = new StoredTokenRecord(
                    t.AccessTokenHash, t.RefreshTokenHash, t.ClientId, t.AccessExpiresAt, t.RefreshExpiresAt, t.FamilyId);
                _refreshHashToAccessHash[t.RefreshTokenHash] = t.AccessTokenHash;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[OAuthStore] Failed to load OAuth state from SQLite: {ex.Message}");
        }
    }

    private void PersistClient(OAuthClientRecord record)
    {
        if (_stateStore is not null)
        {
            _stateStore.UpsertOAuthClient(new OAuthClientDbRow(
                record.ClientId, record.ClientName, record.RedirectUris, record.CreatedAt));
        }
        else
        {
            SaveToDisk();
        }
    }

    private void LoadFromDisk()
    {
        if (string.IsNullOrWhiteSpace(_stateFilePath) || !File.Exists(_stateFilePath)) return;
        try
        {
            string json = File.ReadAllText(_stateFilePath, Utf8NoBom);
            var state = JsonSerializer.Deserialize<PersistedOAuthState>(json);
            if (state is null) return;

            var now = _utcNow();
            foreach (var kv in state.Clients) _clients[kv.Key] = kv.Value;
            foreach (var kv in state.TokensByAccessHash)
            {
                if (kv.Value.RefreshExpiresAt > now)
                {
                    string fam = string.IsNullOrWhiteSpace(kv.Value.FamilyId)
                        ? "fam_" + kv.Key[..Math.Min(12, kv.Key.Length)].ToLowerInvariant()
                        : kv.Value.FamilyId;
                    _tokensByAccessHash[kv.Key] = kv.Value with { FamilyId = fam };
                    _refreshHashToAccessHash[kv.Value.RefreshTokenHash] = kv.Key;
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[OAuthStore] Failed to load persisted OAuth state: {ex.Message}");
        }
    }

    private void SaveToDisk()
    {
        if (string.IsNullOrWhiteSpace(_stateFilePath)) return;
        try
        {
            lock (_persistLock)
            {
                var snapshot = new PersistedOAuthState
                {
                    Clients = new Dictionary<string, OAuthClientRecord>(_clients, StringComparer.Ordinal),
                    TokensByAccessHash = new Dictionary<string, StoredTokenRecord>(_tokensByAccessHash, StringComparer.Ordinal),
                    RefreshHashToAccessHash = new Dictionary<string, string>(_refreshHashToAccessHash, StringComparer.Ordinal),
                };
                string json = JsonSerializer.Serialize(snapshot, JsonOpts);
                string tmp = _stateFilePath + ".tmp";
                File.WriteAllText(tmp, json, Utf8NoBom);
                File.Move(tmp, _stateFilePath, overwrite: true);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[OAuthStore] Failed to save OAuth state: {ex.Message}");
        }
    }

    public static string HashToken(string rawToken) =>
        Convert.ToHexString(SafeSha256.HashData(Utf8NoBom.GetBytes(rawToken)));

    public static string GenerateRandomUrlToken(int numBytes)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(numBytes);
        return Base64UrlEncode(bytes);
    }

    private static bool FixedTimeEqualsUtf8(string a, string b)
    {
        byte[] ba = Utf8NoBom.GetBytes(a);
        byte[] bb = Utf8NoBom.GetBytes(b);
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
