using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ComputerMcp.Gateway;

public sealed record OAuthClientRecord(
    string ClientId,
    string ClientName,
    List<string> RedirectUris,
    DateTimeOffset CreatedAt);

public sealed record AuthCodeRecord(
    string Code,
    string ClientId,
    string RedirectUri,
    string CodeChallenge,
    DateTimeOffset ExpiresAt);

public sealed record StoredTokenRecord(
    string AccessTokenHash,
    string RefreshTokenHash,
    string ClientId,
    DateTimeOffset AccessExpiresAt,
    DateTimeOffset RefreshExpiresAt);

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
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly object _persistLock = new();
    private readonly string _stateFilePath;
    private readonly string? _password;
    private readonly string? _staticBearerToken;

    private readonly ConcurrentDictionary<string, OAuthClientRecord> _clients = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AuthCodeRecord> _codes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, StoredTokenRecord> _tokensByAccessHash = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _refreshHashToAccessHash = new(StringComparer.Ordinal);

    public OAuthStore(string dataDir, string? password, string? staticBearerToken = null)
    {
        string fullDataDir = Path.GetFullPath(dataDir);
        Directory.CreateDirectory(fullDataDir);
        _stateFilePath = Path.Combine(fullDataDir, "oauth-state.json");
        _password = password;
        _staticBearerToken = staticBearerToken;
        LoadFromDisk();
    }

    public int RegisteredClientCount => _clients.Count;
    public int ActiveTokenCount => _tokensByAccessHash.Values.Count(t => t.AccessExpiresAt > DateTimeOffset.UtcNow);
    public bool PasswordConfigured => !string.IsNullOrWhiteSpace(_password);

    public bool VerifyPassword(string? input)
    {
        if (string.IsNullOrEmpty(_password) || string.IsNullOrEmpty(input)) return false;
        byte[] expected = SHA256.HashData(Utf8NoBom.GetBytes(_password));
        byte[] actual = SHA256.HashData(Utf8NoBom.GetBytes(input));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    public static bool IsValidRedirectUri(string? rawUri)
    {
        if (string.IsNullOrWhiteSpace(rawUri)) return false;
        if (!Uri.TryCreate(rawUri, UriKind.Absolute, out Uri? uri)) return false;
        if (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return true;
        if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
            (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.Equals("::1", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }
        return false;
    }

    public (OAuthClientRecord? Client, string? Error) RegisterClient(string? clientName, List<string> redirectUris)
    {
        if (_clients.Count >= MaxRegisteredClients)
        {
            return (null, "client_registration_limit_reached");
        }

        if (redirectUris.Count == 0 || redirectUris.Any(u => !IsValidRedirectUri(u)))
        {
            return (null, "invalid_redirect_uri");
        }

        string clientId = "mcp_" + GenerateRandomUrlToken(18);
        var record = new OAuthClientRecord(
            ClientId: clientId,
            ClientName: string.IsNullOrWhiteSpace(clientName) ? "MCP Client" : clientName.Trim(),
            RedirectUris: redirectUris.Distinct(StringComparer.Ordinal).ToList(),
            CreatedAt: DateTimeOffset.UtcNow);
        _clients[clientId] = record;
        SaveToDisk();
        return (record, null);
    }

    public bool ValidateClientRedirect(string? clientId, string? redirectUri)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(redirectUri)) return false;
        if (!_clients.TryGetValue(clientId, out var client)) return false;
        return client.RedirectUris.Contains(redirectUri, StringComparer.Ordinal);
    }

    public static bool IsValidPkceChallenge(string? challenge, string? method)
    {
        if (string.IsNullOrWhiteSpace(challenge) || challenge.Length < 43 || challenge.Length > 128) return false;
        return string.Equals(method, "S256", StringComparison.OrdinalIgnoreCase);
    }

    public string IssueAuthorizationCode(string clientId, string redirectUri, string codeChallenge)
    {
        PruneExpiredCodes();
        string code = GenerateRandomUrlToken(24);
        _codes[code] = new AuthCodeRecord(
            Code: code,
            ClientId: clientId,
            RedirectUri: redirectUri,
            CodeChallenge: codeChallenge,
            ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(5));
        return code;
    }

    public (IssuedTokenPair? Token, string? Error) ExchangeAuthorizationCode(
        string code,
        string? clientId,
        string? redirectUri,
        string? codeVerifier)
    {
        if (!_codes.TryRemove(code, out var record))
            return (null, "invalid_grant");

        if (record.ExpiresAt < DateTimeOffset.UtcNow)
            return (null, "invalid_grant");

        if (string.IsNullOrWhiteSpace(clientId) || !string.Equals(record.ClientId, clientId, StringComparison.Ordinal))
            return (null, "invalid_client");

        if (string.IsNullOrWhiteSpace(redirectUri) || !string.Equals(record.RedirectUri, redirectUri, StringComparison.Ordinal))
            return (null, "invalid_grant");

        // Mandatory OAuth 2.1 PKCE S256 verification
        if (string.IsNullOrWhiteSpace(codeVerifier))
            return (null, "invalid_grant");

        string computed = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(record.CodeChallenge),
                Encoding.ASCII.GetBytes(computed)))
        {
            return (null, "invalid_grant");
        }

        var token = CreateAndStoreToken(record.ClientId);
        return (token, null);
    }

    public (IssuedTokenPair? Token, string? Error) RefreshAccessToken(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return (null, "invalid_grant");

        string refreshHash = HashToken(refreshToken);
        if (!_refreshHashToAccessHash.TryGetValue(refreshHash, out string? oldAccessHash))
            return (null, "invalid_grant");

        if (!_tokensByAccessHash.TryGetValue(oldAccessHash, out var existing))
            return (null, "invalid_grant");

        if (existing.RefreshExpiresAt < DateTimeOffset.UtcNow)
        {
            _tokensByAccessHash.TryRemove(oldAccessHash, out _);
            _refreshHashToAccessHash.TryRemove(refreshHash, out _);
            SaveToDisk();
            return (null, "invalid_grant");
        }

        _tokensByAccessHash.TryRemove(oldAccessHash, out _);
        _refreshHashToAccessHash.TryRemove(refreshHash, out _);
        var fresh = CreateAndStoreToken(existing.ClientId);
        return (fresh, null);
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
            byte[] a = SHA256.HashData(Utf8NoBom.GetBytes(_staticBearerToken));
            byte[] b = SHA256.HashData(Utf8NoBom.GetBytes(token));
            if (CryptographicOperations.FixedTimeEquals(a, b)) return true;
        }

        string accessHash = HashToken(token);
        if (_tokensByAccessHash.TryGetValue(accessHash, out var record))
        {
            return record.AccessExpiresAt > DateTimeOffset.UtcNow;
        }

        return false;
    }

    private IssuedTokenPair CreateAndStoreToken(string clientId)
    {
        var now = DateTimeOffset.UtcNow;
        string rawAccess = "at_" + GenerateRandomUrlToken(32);
        string rawRefresh = "rt_" + GenerateRandomUrlToken(32);
        string accessHash = HashToken(rawAccess);
        string refreshHash = HashToken(rawRefresh);

        var stored = new StoredTokenRecord(
            AccessTokenHash: accessHash,
            RefreshTokenHash: refreshHash,
            ClientId: clientId,
            AccessExpiresAt: now.AddHours(24),
            RefreshExpiresAt: now.AddDays(90));

        _tokensByAccessHash[accessHash] = stored;
        _refreshHashToAccessHash[refreshHash] = accessHash;
        SaveToDisk();

        return new IssuedTokenPair(rawAccess, rawRefresh, clientId, stored.AccessExpiresAt, stored.RefreshExpiresAt);
    }

    private void PruneExpiredCodes()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in _codes)
        {
            if (kv.Value.ExpiresAt < now) _codes.TryRemove(kv.Key, out _);
        }
    }

    private void LoadFromDisk()
    {
        if (!File.Exists(_stateFilePath)) return;
        try
        {
            string json = File.ReadAllText(_stateFilePath, Utf8NoBom);
            var state = JsonSerializer.Deserialize<PersistedOAuthState>(json);
            if (state is null) return;

            var now = DateTimeOffset.UtcNow;
            foreach (var kv in state.Clients) _clients[kv.Key] = kv.Value;
            foreach (var kv in state.TokensByAccessHash)
            {
                if (kv.Value.RefreshExpiresAt > now)
                {
                    _tokensByAccessHash[kv.Key] = kv.Value;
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
        try
        {
            var snapshot = new PersistedOAuthState
            {
                Clients = new Dictionary<string, OAuthClientRecord>(_clients, StringComparer.Ordinal),
                TokensByAccessHash = new Dictionary<string, StoredTokenRecord>(_tokensByAccessHash, StringComparer.Ordinal),
                RefreshHashToAccessHash = new Dictionary<string, string>(_refreshHashToAccessHash, StringComparer.Ordinal),
            };
            string json = JsonSerializer.Serialize(snapshot, JsonOpts);
            lock (_persistLock)
            {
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
        Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(rawToken)));

    public static string GenerateRandomUrlToken(int numBytes)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(numBytes);
        return Base64UrlEncode(bytes);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
