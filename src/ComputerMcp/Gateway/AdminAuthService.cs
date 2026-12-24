// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Security.Cryptography;
using System.Text;
using ComputerMcp.Core;

namespace ComputerMcp.Gateway;

/// <summary>
/// Single-admin local account and session manager backed by SQLite WAL StateStore.
/// Passwords are stored exclusively as salted PBKDF2-SHA256 hashes; session tokens are stored exclusively as SHA-256 hashes.
/// </summary>
public sealed class AdminAuthService
{
    public const string SessionCookieName = "cmcp_admin_session";
    public const int DefaultIterations = 210_000;
    public const int SaltBytes = 16;
    public const int HashBytes = 32;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 256;
    public static readonly TimeSpan SessionTtl = TimeSpan.FromHours(24);
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private readonly StateStore _store;
    private readonly object _lockoutGate = new();
    private int _failedAttempts;
    private DateTimeOffset _lockedUntilUtc = DateTimeOffset.MinValue;

    public AdminAuthService(StateStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public bool IsInitialized => _store.GetAdminAccount() is not null;

    public string? GetAdminUsername() => _store.GetAdminAccount()?.Username;

    public (bool Ok, string? Error, string? SessionToken, DateTimeOffset ExpiresAt) Setup(string? username, string? password)
    {
        if (IsInitialized)
        {
            return (false, "Admin account is already initialized.", null, DateTimeOffset.MinValue);
        }

        string normUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();
        if (normUser.Length > 64)
        {
            return (false, "Username must be at most 64 characters.", null, DateTimeOffset.MinValue);
        }

        if (!ValidatePasswordPolicy(password, out string? pwErr))
        {
            return (false, pwErr, null, DateTimeOffset.MinValue);
        }

        var (hashB64, saltB64) = HashPassword(password!, DefaultIterations);
        var now = DateTimeOffset.UtcNow;
        _store.UpsertAdminAccount(new AdminAccountRow(normUser, hashB64, saltB64, DefaultIterations, now, now));

        var (token, exp) = IssueSession(normUser);
        return (true, null, token, exp);
    }

    public (bool Ok, bool LockedOut, int RetryAfterSec, string? Error, string? SessionToken, string? Username, DateTimeOffset ExpiresAt) Login(string? username, string? password)
    {
        if (IsLockedOut(out int retrySec))
        {
            return (false, true, retrySec, "Too many failed login attempts. Try again later.", null, null, DateTimeOffset.MinValue);
        }

        var account = _store.GetAdminAccount();
        if (account is null)
        {
            return (false, false, 0, "Admin account is not initialized.", null, null, DateTimeOffset.MinValue);
        }

        if (string.IsNullOrEmpty(password))
        {
            RecordFailure();
            return (false, false, 0, "Invalid credentials.", null, null, DateTimeOffset.MinValue);
        }

        bool userOk = string.IsNullOrWhiteSpace(username)
            || string.Equals(account.Username, username.Trim(), StringComparison.OrdinalIgnoreCase);
        bool passOk = VerifyPassword(password, account.PasswordHash, account.PasswordSalt, account.Iterations);

        if (!userOk || !passOk)
        {
            RecordFailure();
            return (false, false, 0, "Invalid credentials.", null, null, DateTimeOffset.MinValue);
        }

        ResetFailures();
        var (token, exp) = IssueSession(account.Username);
        return (true, false, 0, null, token, account.Username, exp);
    }

    public (bool Ok, string? Error, string? NewSessionToken, DateTimeOffset ExpiresAt) ChangePassword(
        string? currentPassword,
        string? newPassword,
        string? keepSessionToken = null)
    {
        var account = _store.GetAdminAccount();
        if (account is null)
        {
            return (false, "Admin account is not initialized.", null, DateTimeOffset.MinValue);
        }

        if (string.IsNullOrEmpty(currentPassword) ||
            !VerifyPassword(currentPassword, account.PasswordHash, account.PasswordSalt, account.Iterations))
        {
            return (false, "Current password is incorrect.", null, DateTimeOffset.MinValue);
        }

        if (!ValidatePasswordPolicy(newPassword, out string? pwErr))
        {
            return (false, pwErr, null, DateTimeOffset.MinValue);
        }

        var (hashB64, saltB64) = HashPassword(newPassword!, DefaultIterations);
        var now = DateTimeOffset.UtcNow;
        _store.UpsertAdminAccount(new AdminAccountRow(account.Username, hashB64, saltB64, DefaultIterations, account.CreatedAtUtc, now));

        // Rotate sessions: revoke all previous sessions and issue a fresh one for the caller.
        _store.DeleteAllAdminSessions(exceptTokenHash: null);
        var (freshToken, exp) = IssueSession(account.Username);
        return (true, null, freshToken, exp);
    }

    public bool ValidateSession(string? rawToken, out string? username)
    {
        username = null;
        if (string.IsNullOrWhiteSpace(rawToken)) return false;

        string tokenHash = HashSessionToken(rawToken.Trim());
        var session = _store.GetAdminSession(tokenHash);
        if (session is null) return false;

        var now = DateTimeOffset.UtcNow;
        if (session.ExpiresAtUtc <= now)
        {
            _store.DeleteAdminSession(tokenHash);
            return false;
        }

        username = session.Username;
        return true;
    }

    public void Logout(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return;
        _store.DeleteAdminSession(HashSessionToken(rawToken.Trim()));
    }

    private (string RawToken, DateTimeOffset ExpiresAt) IssueSession(string username)
    {
        var now = DateTimeOffset.UtcNow;
        _store.PruneExpiredAdminSessions(now);

        string rawToken = OAuthStore.GenerateRandomUrlToken(32);
        string tokenHash = HashSessionToken(rawToken);
        DateTimeOffset expiresAt = now.Add(SessionTtl);

        _store.CreateAdminSession(new AdminSessionRow(tokenHash, username, now, expiresAt));
        return (rawToken, expiresAt);
    }

    public static bool ValidatePasswordPolicy(string? password, out string? error)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
        {
            error = $"Password must be at least {MinPasswordLength} characters.";
            return false;
        }
        if (password.Length > MaxPasswordLength)
        {
            error = $"Password must be at most {MaxPasswordLength} characters.";
            return false;
        }
        error = null;
        return true;
    }

    public static (string HashBase64, string SaltBase64) HashPassword(string password, int iterations = DefaultIterations)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            Utf8NoBom.GetBytes(password),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            HashBytes);
        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    public static bool VerifyPassword(string password, string expectedHashBase64, string saltBase64, int iterations)
    {
        try
        {
            byte[] salt = Convert.FromBase64String(saltBase64);
            byte[] expectedHash = Convert.FromBase64String(expectedHashBase64);
            byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(
                Utf8NoBom.GetBytes(password),
                salt,
                iterations > 0 ? iterations : DefaultIterations,
                HashAlgorithmName.SHA256,
                expectedHash.Length);
            return CryptographicOperations.FixedTimeEquals(expectedHash, actualHash);
        }
        catch
        {
            return false;
        }
    }

    public static string HashSessionToken(string rawToken) =>
        Convert.ToHexString(SafeSha256.HashData(Utf8NoBom.GetBytes(rawToken)));

    private bool IsLockedOut(out int retrySeconds)
    {
        lock (_lockoutGate)
        {
            var now = DateTimeOffset.UtcNow;
            if (now < _lockedUntilUtc)
            {
                retrySeconds = Math.Max(1, (int)(_lockedUntilUtc - now).TotalSeconds);
                return true;
            }
            retrySeconds = 0;
            return false;
        }
    }

    private void RecordFailure()
    {
        lock (_lockoutGate)
        {
            _failedAttempts++;
            if (_failedAttempts >= MaxFailedAttempts)
            {
                _lockedUntilUtc = DateTimeOffset.UtcNow.Add(LockoutDuration);
                _failedAttempts = 0;
            }
        }
    }

    private void ResetFailures()
    {
        lock (_lockoutGate)
        {
            _failedAttempts = 0;
            _lockedUntilUtc = DateTimeOffset.MinValue;
        }
    }
}
