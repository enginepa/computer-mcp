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
    string? CodeChallenge,
    string? CodeChallengeMethod,
    DateTimeOffset ExpiresAt);

public sealed record TokenRecord(
    string AccessToken,
    string RefreshToken,
    string ClientId,
    DateTimeOffset AccessExpiresAt,
    DateTimeOffset RefreshExpiresAt);

internal sealed class PersistedOAuthState
{
    public Dictionary<string, OAuthClientRecord> Clients { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, TokenRecord> TokensByAccess { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> RefreshToAccess { get; set; } = new(StringComparer.Ordinal);
}

public sealed class OAuthStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly object _persistLock = new();
    private readonly string _stateFilePath;
    private readonly string? _password;
    private readonly string? _staticBearerToken;

    private readonly ConcurrentDictionary<string, OAuthClientRecord> _clients = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AuthCodeRecord> _codes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TokenRecord> _tokensByAccess = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _refreshToAccess = new(StringComparer.Ordinal);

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
    public int ActiveTokenCount => _tokensByAccess.Values.Count(t => t.AccessExpiresAt > DateTimeOffset.UtcNow);
    public bool PasswordConfigured => !string.IsNullOrWhiteSpace(_password);

    public bool VerifyPassword(string? input)
    {
        if (string.IsNullOrEmpty(_password) || string.IsNullOrEmpty(input)) return false;
        byte[] expected = SHA256.HashData(Utf8NoBom.GetBytes(_password));
        byte[] actual = SHA256.HashData(Utf8NoBom.GetBytes(input));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    public OAuthClientRecord RegisterClient(string? clientName, List<string> redirectUris)
    {
        string clientId = "mcp_" + GenerateRandomUrlToken(18);
        var record = new OAuthClientRecord(
            ClientId: clientId,
            ClientName: string.IsNullOrWhiteSpace(clientName) ? "MCP Client" : clientName.Trim(),
            RedirectUris: redirectUris,
            CreatedAt: DateTimeOffset.UtcNow);
        _clients[clientId] = record;
        SaveToDisk();
        return record;
    }

    public bool TryGetClient(string clientId, out OAuthClientRecord? client) =>
        _clients.TryGetValue(clientId, out client);

    public string IssueAuthorizationCode(string clientId, string redirectUri, string? codeChallenge, string? codeChallengeMethod)
    {
        string code = GenerateRandomUrlToken(24);
        _codes[code] = new AuthCodeRecord(
            Code: code,
            ClientId: clientId,
            RedirectUri: redirectUri,
            CodeChallenge: codeChallenge,
            CodeChallengeMethod: codeChallengeMethod,
            ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(5));
        return code;
    }

    public (TokenRecord? Token, string? Error) ExchangeAuthorizationCode(
        string code,
        string? clientId,
        string? redirectUri,
        string? codeVerifier)
    {
        if (!_codes.TryRemove(code, out var record))
            return (null, "invalid_grant");

        if (record.ExpiresAt < DateTimeOffset.UtcNow)
            return (null, "invalid_grant");

        if (!string.IsNullOrWhiteSpace(clientId) && !string.Equals(record.ClientId, clientId, StringComparison.Ordinal))
            return (null, "invalid_client");

        if (!string.IsNullOrWhiteSpace(redirectUri) && !string.Equals(record.RedirectUri, redirectUri, StringComparison.Ordinal))
            return (null, "invalid_grant");

        if (!string.IsNullOrWhiteSpace(record.CodeChallenge))
        {
            if (string.IsNullOrWhiteSpace(codeVerifier))
                return (null, "invalid_grant");

            string method = (record.CodeChallengeMethod ?? "S256").ToUpperInvariant();
            string computed = method == "PLAIN"
                ? codeVerifier
                : Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(record.CodeChallenge),
                    Encoding.ASCII.GetBytes(computed)))
            {
                return (null, "invalid_grant");
            }
        }

        var token = CreateAndStoreToken(record.ClientId);
        return (token, null);
    }

    public (TokenRecord? Token, string? Error) RefreshAccessToken(string refreshToken)
    {
        if (!_refreshToAccess.TryGetValue(refreshToken, out string? oldAccess))
            return (null, "invalid_grant");

        if (!_tokensByAccess.TryGetValue(oldAccess, out var existing))
            return (null, "invalid_grant");

        if (existing.RefreshExpiresAt < DateTimeOffset.UtcNow)
        {
            _tokensByAccess.TryRemove(oldAccess, out _);
            _refreshToAccess.TryRemove(refreshToken, out _);
            SaveToDisk();
            return (null, "invalid_grant");
        }

        _tokensByAccess.TryRemove(oldAccess, out _);
        _refreshToAccess.TryRemove(refreshToken, out _);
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

        if (_tokensByAccess.TryGetValue(token, out var record))
        {
            return record.AccessExpiresAt > DateTimeOffset.UtcNow;
        }

        return false;
    }

    private TokenRecord CreateAndStoreToken(string clientId)
    {
        var now = DateTimeOffset.UtcNow;
        var token = new TokenRecord(
            AccessToken: "at_" + GenerateRandomUrlToken(32),
            RefreshToken: "rt_" + GenerateRandomUrlToken(32),
            ClientId: clientId,
            AccessExpiresAt: now.AddHours(24),
            RefreshExpiresAt: now.AddDays(90));

        _tokensByAccess[token.AccessToken] = token;
        _refreshToAccess[token.RefreshToken] = token.AccessToken;
        SaveToDisk();
        return token;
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
            foreach (var kv in state.TokensByAccess)
            {
                if (kv.Value.RefreshExpiresAt > now)
                {
                    _tokensByAccess[kv.Key] = kv.Value;
                    _refreshToAccess[kv.Value.RefreshToken] = kv.Key;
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
                TokensByAccess = new Dictionary<string, TokenRecord>(_tokensByAccess, StringComparer.Ordinal),
                RefreshToAccess = new Dictionary<string, string>(_refreshToAccess, StringComparer.Ordinal),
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

    private static string GenerateRandomUrlToken(int numBytes)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(numBytes);
        return Base64UrlEncode(bytes);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
