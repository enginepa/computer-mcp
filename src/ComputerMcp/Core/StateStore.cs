// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ComputerMcp.Core;

public sealed record AdminAccountRow(
    string Username,
    string PasswordHash,
    string PasswordSalt,
    int Iterations,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record AdminSessionRow(
    string TokenHash,
    string Username,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc);

public sealed record TokenUsageRow(
    string Timestamp,
    string DataSource,
    string AppType,
    string SessionId,
    string Origin,
    string Route,
    string ToolName,
    bool Ok,
    long ElapsedMs,
    int InputTokens,
    int OutputTextTokens,
    int OutputImageTokens,
    int SavedImageTokens);

public sealed record OAuthClientDbRow(
    string ClientId,
    string ClientName,
    List<string> RedirectUris,
    DateTimeOffset CreatedAt);

public sealed record OAuthTokenDbRow(
    string AccessTokenHash,
    string RefreshTokenHash,
    string ClientId,
    string FamilyId,
    DateTimeOffset AccessExpiresAt,
    DateTimeOffset RefreshExpiresAt);

public sealed record OAuthAuthCodeDbRow(
    string CodeHash,
    string ClientId,
    string RedirectUri,
    string CodeChallenge,
    DateTimeOffset ExpiresAt);

public sealed record StrategyProfileDbRow(
    string Key,
    string ProcessName,
    string WindowClass,
    string ControlType,
    int RecommendedHoldMs,
    string? LockedMethod,
    string TiersJson,
    string MethodsJson,
    DateTimeOffset UpdatedAtUtc);

public sealed record AuditEventDbRow(
    string Ts,
    string? Level,
    string? Component,
    string? Event,
    string? Phase,
    string? Origin,
    string? Server,
    string? Tool,
    string? Tier,
    string? CaptureMode,
    long? ElapsedMs,
    bool? Ok,
    int? EstInTokens,
    int? EstOutTokens,
    int? EstImgTokens,
    string? Error,
    string? ArgumentsJson);

public sealed record ApprovalDbRow(
    string Id,
    string Tool,
    string Target,
    string RiskLabel,
    string SessionId,
    string Cwd,
    string Fingerprint,
    string Signature,
    string? AttributionJson,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? DecidedAtUtc,
    string? DecidedBy);

public sealed record MigrationSummary(
    int TokenUsageMigrated,
    int TokenUsageSkipped,
    int OAuthClientsMigrated,
    int OAuthTokensMigrated,
    int StrategyProfilesMigrated,
    int AuditEventsMigrated,
    int AuditEventsSkipped,
    List<string> ArchivedFiles);

/// <summary>
/// Unified thread-safe SQLite WAL state store for ComputerMcp runtime state.
/// Stores token usage, OAuth clients/tokens/codes, strategy profiles, audit events,
/// approval queue, and admin account/sessions.
/// </summary>
public sealed class StateStore : IDisposable
{
    public const string DefaultDbFileName = "computermcp.db";
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private readonly object _gate = new();
    private readonly string _dbPath;
    private readonly SqliteConnection _conn;
    private bool _disposed;

    public StateStore(string dbPath)
    {
        if (string.IsNullOrWhiteSpace(dbPath))
            throw new ArgumentException("Database path cannot be empty.", nameof(dbPath));

        _dbPath = Path.GetFullPath(dbPath);
        string? dir = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        BionicSqliteResolver.EnsureInitialized();

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = 5,
        };

        _conn = new SqliteConnection(csb.ToString());
        _conn.Open();
        InitializePragmasAndSchema();
    }

    public static StateStore OpenInDataDir(string dataDir) =>
        new(Path.Combine(Path.GetFullPath(dataDir), DefaultDbFileName));

    public string DbPath => _dbPath;

    private void InitializePragmasAndSchema()
    {
        lock (_gate)
        {
            ExecuteNonQueryUnsafe("""
                PRAGMA journal_mode=WAL;
                PRAGMA synchronous=NORMAL;
                PRAGMA busy_timeout=5000;
                PRAGMA foreign_keys=ON;
                """);

            ExecuteNonQueryUnsafe("""
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    key TEXT PRIMARY KEY,
                    completed_at_utc TEXT NOT NULL,
                    details TEXT
                );

                CREATE TABLE IF NOT EXISTS app_meta (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS token_usage (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    timestamp TEXT NOT NULL,
                    data_source TEXT NOT NULL,
                    app_type TEXT NOT NULL,
                    session_id TEXT NOT NULL,
                    origin TEXT NOT NULL,
                    route TEXT NOT NULL,
                    tool_name TEXT NOT NULL,
                    ok INTEGER NOT NULL,
                    elapsed_ms INTEGER NOT NULL,
                    input_tokens INTEGER NOT NULL,
                    output_text_tokens INTEGER NOT NULL,
                    output_image_tokens INTEGER NOT NULL,
                    saved_image_tokens INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_token_usage_route ON token_usage(route);
                CREATE INDEX IF NOT EXISTS idx_token_usage_ts ON token_usage(timestamp);

                CREATE TABLE IF NOT EXISTS oauth_clients (
                    client_id TEXT PRIMARY KEY,
                    client_name TEXT NOT NULL,
                    redirect_uris_json TEXT NOT NULL,
                    created_at TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS oauth_tokens (
                    access_token_hash TEXT PRIMARY KEY,
                    refresh_token_hash TEXT NOT NULL UNIQUE,
                    client_id TEXT NOT NULL,
                    family_id TEXT NOT NULL,
                    access_expires_at TEXT NOT NULL,
                    refresh_expires_at TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_oauth_tokens_refresh ON oauth_tokens(refresh_token_hash);
                CREATE INDEX IF NOT EXISTS idx_oauth_tokens_family ON oauth_tokens(family_id);
                CREATE INDEX IF NOT EXISTS idx_oauth_tokens_client ON oauth_tokens(client_id);

                CREATE TABLE IF NOT EXISTS oauth_used_refresh_tokens (
                    refresh_token_hash TEXT PRIMARY KEY,
                    family_id TEXT NOT NULL,
                    expires_at TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_oauth_used_rt_family ON oauth_used_refresh_tokens(family_id);

                CREATE TABLE IF NOT EXISTS oauth_auth_codes (
                    code_hash TEXT PRIMARY KEY,
                    client_id TEXT NOT NULL,
                    redirect_uri TEXT NOT NULL,
                    code_challenge TEXT NOT NULL,
                    expires_at TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS strategy_profiles (
                    profile_key TEXT PRIMARY KEY,
                    process_name TEXT NOT NULL,
                    window_class TEXT NOT NULL,
                    control_type TEXT NOT NULL,
                    recommended_hold_ms INTEGER NOT NULL,
                    locked_method TEXT,
                    tiers_json TEXT NOT NULL,
                    methods_json TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS audit_events (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ts TEXT NOT NULL,
                    level TEXT,
                    component TEXT,
                    event TEXT,
                    phase TEXT,
                    origin TEXT,
                    server TEXT,
                    tool TEXT,
                    tier TEXT,
                    capture_mode TEXT,
                    elapsed_ms INTEGER,
                    ok INTEGER,
                    est_in_tokens INTEGER,
                    est_out_tokens INTEGER,
                    est_img_tokens INTEGER,
                    error TEXT,
                    arguments_json TEXT
                );
                CREATE INDEX IF NOT EXISTS idx_audit_events_phase_id ON audit_events(phase, id);

                CREATE TABLE IF NOT EXISTS approval_queue (
                    id TEXT PRIMARY KEY,
                    tool TEXT NOT NULL,
                    target TEXT NOT NULL,
                    risk_label TEXT NOT NULL,
                    session_id TEXT NOT NULL,
                    cwd TEXT NOT NULL,
                    fingerprint TEXT NOT NULL,
                    signature TEXT NOT NULL,
                    attribution_json TEXT,
                    status TEXT NOT NULL,
                    created_at_utc TEXT NOT NULL,
                    expires_at_utc TEXT NOT NULL,
                    decided_at_utc TEXT,
                    decided_by TEXT
                );

                CREATE TABLE IF NOT EXISTS admin_account (
                    id INTEGER PRIMARY KEY CHECK (id = 1),
                    username TEXT NOT NULL,
                    password_hash TEXT NOT NULL,
                    password_salt TEXT NOT NULL,
                    iterations INTEGER NOT NULL,
                    created_at_utc TEXT NOT NULL,
                    updated_at_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS admin_sessions (
                    token_hash TEXT PRIMARY KEY,
                    username TEXT NOT NULL,
                    created_at_utc TEXT NOT NULL,
                    expires_at_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS web_push_subscriptions (
                    endpoint TEXT PRIMARY KEY,
                    p256dh TEXT NOT NULL,
                    auth TEXT NOT NULL,
                    user_agent TEXT,
                    created_at_utc TEXT NOT NULL,
                    last_success_utc TEXT
                );
                """);
        }
    }

    public string? GetPragma(string pragmaName)
    {
        if (string.IsNullOrWhiteSpace(pragmaName) || !pragmaName.All(c => char.IsLetterOrDigit(c) || c == '_'))
            throw new ArgumentException("Invalid pragma name.", nameof(pragmaName));

        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"PRAGMA {pragmaName};";
            return cmd.ExecuteScalar()?.ToString();
        }
    }

    public string? GetMeta(string key)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM app_meta WHERE key = $k;";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetMeta(string key, string value)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO app_meta (key, value, updated_at_utc)
                VALUES ($k, $v, $ts)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_at_utc = excluded.updated_at_utc;
                """;
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public bool IsMigrationCompleted(string key)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM schema_migrations WHERE key = $k;";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() is not null;
        }
    }

    private void MarkMigrationCompletedUnsafe(string key, string details)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO schema_migrations (key, completed_at_utc, details)
            VALUES ($k, $ts, $d)
            ON CONFLICT(key) DO NOTHING;
            """;
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$d", details);
        cmd.ExecuteNonQuery();
    }

    public MigrationSummary RunLegacyMigrations(string dataDir, string? auditLogPath = null)
    {
        string fullDataDir = Path.GetFullPath(dataDir);
        int tokenMigrated = 0, tokenSkipped = 0;
        int oauthClientsMigrated = 0, oauthTokensMigrated = 0;
        int strategyMigrated = 0;
        int auditMigrated = 0, auditSkipped = 0;
        var archived = new List<string>();

        // 1. token-usage.jsonl
        string tokenPath = Path.Combine(fullDataDir, "token-usage.jsonl");
        if (!IsMigrationCompleted("legacy_token_usage_v1"))
        {
            if (File.Exists(tokenPath))
            {
                (tokenMigrated, tokenSkipped) = MigrateTokenUsageJsonl(tokenPath);
                string? dest = ArchiveLegacyFile(tokenPath);
                if (dest is not null) archived.Add(dest);
            }
            lock (_gate) { MarkMigrationCompletedUnsafe("legacy_token_usage_v1", $"migrated={tokenMigrated},skipped={tokenSkipped}"); }
        }

        // 2. oauth-state.json
        string oauthPath = Path.Combine(fullDataDir, "oauth-state.json");
        if (!IsMigrationCompleted("legacy_oauth_state_v1"))
        {
            if (File.Exists(oauthPath))
            {
                (oauthClientsMigrated, oauthTokensMigrated) = MigrateOAuthStateJson(oauthPath);
                string? dest = ArchiveLegacyFile(oauthPath);
                if (dest is not null) archived.Add(dest);
            }
            lock (_gate) { MarkMigrationCompletedUnsafe("legacy_oauth_state_v1", $"clients={oauthClientsMigrated},tokens={oauthTokensMigrated}"); }
        }

        // 3. strategy-cache.json
        string strategyPath = Path.Combine(fullDataDir, "strategy-cache.json");
        if (!IsMigrationCompleted("legacy_strategy_cache_v1"))
        {
            if (File.Exists(strategyPath))
            {
                strategyMigrated = MigrateStrategyCacheJson(strategyPath);
                string? dest = ArchiveLegacyFile(strategyPath);
                if (dest is not null) archived.Add(dest);
            }
            lock (_gate) { MarkMigrationCompletedUnsafe("legacy_strategy_cache_v1", $"profiles={strategyMigrated}"); }
        }

        // 4. Optional initial import of existing audit JSONL (kept on disk because AuditLogger keeps appending)
        if (!IsMigrationCompleted("legacy_audit_events_v1"))
        {
            if (!string.IsNullOrWhiteSpace(auditLogPath) && File.Exists(auditLogPath))
            {
                (auditMigrated, auditSkipped) = MigrateAuditJsonl(auditLogPath);
            }
            lock (_gate) { MarkMigrationCompletedUnsafe("legacy_audit_events_v1", $"migrated={auditMigrated},skipped={auditSkipped}"); }
        }

        return new MigrationSummary(
            tokenMigrated,
            tokenSkipped,
            oauthClientsMigrated,
            oauthTokensMigrated,
            strategyMigrated,
            auditMigrated,
            auditSkipped,
            archived);
    }

    private (int Migrated, int Skipped) MigrateTokenUsageJsonl(string path)
    {
        int migrated = 0, skipped = 0;
        lock (_gate)
        {
            ThrowIfDisposed();
            using var tx = _conn.BeginTransaction();
            try
            {
                using var cmd = _conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO token_usage (
                        timestamp, data_source, app_type, session_id, origin, route, tool_name,
                        ok, elapsed_ms, input_tokens, output_text_tokens, output_image_tokens, saved_image_tokens
                    ) VALUES (
                        $ts, $ds, $at, $sid, $orig, $rt, $tn,
                        $ok, $el, $inTok, $outTxt, $outImg, $saved
                    );
                    """;
                var pTs = cmd.Parameters.Add("$ts", SqliteType.Text);
                var pDs = cmd.Parameters.Add("$ds", SqliteType.Text);
                var pAt = cmd.Parameters.Add("$at", SqliteType.Text);
                var pSid = cmd.Parameters.Add("$sid", SqliteType.Text);
                var pOrig = cmd.Parameters.Add("$orig", SqliteType.Text);
                var pRt = cmd.Parameters.Add("$rt", SqliteType.Text);
                var pTn = cmd.Parameters.Add("$tn", SqliteType.Text);
                var pOk = cmd.Parameters.Add("$ok", SqliteType.Integer);
                var pEl = cmd.Parameters.Add("$el", SqliteType.Integer);
                var pIn = cmd.Parameters.Add("$inTok", SqliteType.Integer);
                var pOutTxt = cmd.Parameters.Add("$outTxt", SqliteType.Integer);
                var pOutImg = cmd.Parameters.Add("$outImg", SqliteType.Integer);
                var pSaved = cmd.Parameters.Add("$saved", SqliteType.Integer);

                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Utf8NoBom);
                string? line;
                while ((line = sr.ReadLine()) is not null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var r = doc.RootElement;
                        if (r.ValueKind != JsonValueKind.Object) { skipped++; continue; }

                        pTs.Value = GetJsonString(r, "timestamp") ?? DateTimeOffset.UtcNow.ToString("O");
                        pDs.Value = GetJsonString(r, "data_source") ?? "computer_mcp";
                        pAt.Value = GetJsonString(r, "app_type") ?? "mcp";
                        pSid.Value = GetJsonString(r, "session_id") ?? "default";
                        pOrig.Value = GetJsonString(r, "origin") ?? "local";
                        pRt.Value = GetJsonString(r, "route") ?? "/computer";
                        pTn.Value = GetJsonString(r, "tool_name") ?? "unknown";
                        pOk.Value = GetJsonBool(r, "ok", true) ? 1 : 0;
                        pEl.Value = Math.Max(0, GetJsonLong(r, "elapsed_ms"));
                        pIn.Value = Math.Max(0, (int)GetJsonLong(r, "input_tokens"));
                        pOutTxt.Value = Math.Max(0, (int)GetJsonLong(r, "output_text_tokens"));
                        pOutImg.Value = Math.Max(0, (int)GetJsonLong(r, "output_image_tokens"));
                        pSaved.Value = Math.Max(0, (int)GetJsonLong(r, "saved_image_tokens"));
                        cmd.ExecuteNonQuery();
                        migrated++;
                    }
                    catch
                    {
                        skipped++;
                    }
                }
                tx.Commit();
            }
            catch
            {
                tx.Rollback();
            }
        }
        return (migrated, skipped);
    }

    private (int Clients, int Tokens) MigrateOAuthStateJson(string path)
    {
        int clients = 0, tokens = 0;
        try
        {
            string json = File.ReadAllText(path, Utf8NoBom);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (0, 0);
            var root = doc.RootElement;
            var now = DateTimeOffset.UtcNow;

            lock (_gate)
            {
                ThrowIfDisposed();
                using var tx = _conn.BeginTransaction();
                if (root.TryGetProperty("Clients", out var clientsEl) || root.TryGetProperty("clients", out clientsEl))
                {
                    if (clientsEl.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in clientsEl.EnumerateObject())
                        {
                            try
                            {
                                var c = prop.Value;
                                string cid = GetJsonString(c, "ClientId") ?? GetJsonString(c, "clientId") ?? prop.Name;
                                string cname = GetJsonString(c, "ClientName") ?? GetJsonString(c, "clientName") ?? "MCP Client";
                                var uris = new List<string>();
                                if ((c.TryGetProperty("RedirectUris", out var uEl) || c.TryGetProperty("redirectUris", out uEl)) && uEl.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var u in uEl.EnumerateArray())
                                    {
                                        string? s = u.GetString();
                                        if (!string.IsNullOrWhiteSpace(s)) uris.Add(s);
                                    }
                                }
                                string createdRaw = GetJsonString(c, "CreatedAt") ?? GetJsonString(c, "createdAt") ?? now.ToString("O");
                                using var cmd = _conn.CreateCommand();
                                cmd.Transaction = tx;
                                cmd.CommandText = """
                                    INSERT INTO oauth_clients (client_id, client_name, redirect_uris_json, created_at)
                                    VALUES ($cid, $cn, $uris, $ca)
                                    ON CONFLICT(client_id) DO NOTHING;
                                    """;
                                cmd.Parameters.AddWithValue("$cid", cid);
                                cmd.Parameters.AddWithValue("$cn", cname);
                                cmd.Parameters.AddWithValue("$uris", JsonSerializer.Serialize(uris, JsonOpts));
                                cmd.Parameters.AddWithValue("$ca", createdRaw);
                                cmd.ExecuteNonQuery();
                                clients++;
                            }
                            catch { }
                        }
                    }
                }

                if (root.TryGetProperty("TokensByAccessHash", out var tokensEl) || root.TryGetProperty("tokensByAccessHash", out tokensEl))
                {
                    if (tokensEl.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in tokensEl.EnumerateObject())
                        {
                            try
                            {
                                var t = prop.Value;
                                string ah = GetJsonString(t, "AccessTokenHash") ?? GetJsonString(t, "accessTokenHash") ?? prop.Name;
                                string? rh = GetJsonString(t, "RefreshTokenHash") ?? GetJsonString(t, "refreshTokenHash");
                                string? cid = GetJsonString(t, "ClientId") ?? GetJsonString(t, "clientId");
                                string? ae = GetJsonString(t, "AccessExpiresAt") ?? GetJsonString(t, "accessExpiresAt");
                                string? re = GetJsonString(t, "RefreshExpiresAt") ?? GetJsonString(t, "refreshExpiresAt");
                                if (string.IsNullOrWhiteSpace(ah) || string.IsNullOrWhiteSpace(rh) || string.IsNullOrWhiteSpace(cid))
                                    continue;
                                if (!DateTimeOffset.TryParse(re, out var refreshExp) || refreshExp <= now)
                                    continue;
                                if (!DateTimeOffset.TryParse(ae, out var accessExp))
                                    accessExp = now;

                                using var cmd = _conn.CreateCommand();
                                cmd.Transaction = tx;
                                cmd.CommandText = """
                                    INSERT INTO oauth_tokens (access_token_hash, refresh_token_hash, client_id, family_id, access_expires_at, refresh_expires_at)
                                    VALUES ($ah, $rh, $cid, $fid, $ae, $re)
                                    ON CONFLICT(access_token_hash) DO NOTHING;
                                    """;
                                cmd.Parameters.AddWithValue("$ah", ah);
                                cmd.Parameters.AddWithValue("$rh", rh);
                                cmd.Parameters.AddWithValue("$cid", cid);
                                cmd.Parameters.AddWithValue("$fid", "fam_" + ah[..Math.Min(12, ah.Length)].ToLowerInvariant());
                                cmd.Parameters.AddWithValue("$ae", accessExp.ToString("O"));
                                cmd.Parameters.AddWithValue("$re", refreshExp.ToString("O"));
                                cmd.ExecuteNonQuery();
                                tokens++;
                            }
                            catch { }
                        }
                    }
                }
                tx.Commit();
            }
        }
        catch { }
        return (clients, tokens);
    }

    private int MigrateStrategyCacheJson(string path)
    {
        int count = 0;
        try
        {
            string json = File.ReadAllText(path, Utf8NoBom);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return 0;
            var nowStr = DateTimeOffset.UtcNow.ToString("O");

            lock (_gate)
            {
                ThrowIfDisposed();
                using var tx = _conn.BeginTransaction();
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    try
                    {
                        var p = prop.Value;
                        if (p.ValueKind != JsonValueKind.Object) continue;
                        string proc = GetJsonString(p, "ProcessName") ?? GetJsonString(p, "processName") ?? string.Empty;
                        string cls = GetJsonString(p, "WindowClass") ?? GetJsonString(p, "windowClass") ?? string.Empty;
                        string ctrl = GetJsonString(p, "ControlType") ?? GetJsonString(p, "controlType") ?? string.Empty;
                        int hold = (int)Math.Clamp(GetJsonLong(p, "RecommendedHoldMs", GetJsonLong(p, "recommendedHoldMs", 35)), 0, 500);
                        string? locked = GetJsonString(p, "LockedMethod") ?? GetJsonString(p, "lockedMethod");
                        string tiersJson = p.TryGetProperty("Tiers", out var tEl) || p.TryGetProperty("tiers", out tEl) ? tEl.GetRawText() : "{}";
                        string methodsJson = p.TryGetProperty("Methods", out var mEl) || p.TryGetProperty("methods", out mEl) ? mEl.GetRawText() : "{}";
                        string updated = GetJsonString(p, "UpdatedAtUtc") ?? GetJsonString(p, "updatedAtUtc") ?? nowStr;

                        using var cmd = _conn.CreateCommand();
                        cmd.Transaction = tx;
                        cmd.CommandText = """
                            INSERT INTO strategy_profiles (
                                profile_key, process_name, window_class, control_type,
                                recommended_hold_ms, locked_method, tiers_json, methods_json, updated_at_utc
                            ) VALUES ($k, $p, $c, $ct, $h, $l, $tj, $mj, $u)
                            ON CONFLICT(profile_key) DO NOTHING;
                            """;
                        cmd.Parameters.AddWithValue("$k", prop.Name);
                        cmd.Parameters.AddWithValue("$p", proc);
                        cmd.Parameters.AddWithValue("$c", cls);
                        cmd.Parameters.AddWithValue("$ct", ctrl);
                        cmd.Parameters.AddWithValue("$h", hold);
                        cmd.Parameters.AddWithValue("$l", (object?)locked ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("$tj", tiersJson);
                        cmd.Parameters.AddWithValue("$mj", methodsJson);
                        cmd.Parameters.AddWithValue("$u", updated);
                        cmd.ExecuteNonQuery();
                        count++;
                    }
                    catch { }
                }
                tx.Commit();
            }
        }
        catch { }
        return count;
    }

    private (int Migrated, int Skipped) MigrateAuditJsonl(string path)
    {
        int migrated = 0, skipped = 0;
        lock (_gate)
        {
            ThrowIfDisposed();
            using var tx = _conn.BeginTransaction();
            try
            {
                using var cmd = _conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO audit_events (
                        ts, level, component, event, phase, origin, server, tool, tier, capture_mode,
                        elapsed_ms, ok, est_in_tokens, est_out_tokens, est_img_tokens, error, arguments_json
                    ) VALUES (
                        $ts, $lvl, $comp, $ev, $ph, $orig, $srv, $tool, $tier, $cm,
                        $el, $ok, $inTok, $outTok, $imgTok, $err, $args
                    );
                    """;
                var pTs = cmd.Parameters.Add("$ts", SqliteType.Text);
                var pLvl = cmd.Parameters.Add("$lvl", SqliteType.Text);
                var pComp = cmd.Parameters.Add("$comp", SqliteType.Text);
                var pEv = cmd.Parameters.Add("$ev", SqliteType.Text);
                var pPh = cmd.Parameters.Add("$ph", SqliteType.Text);
                var pOrig = cmd.Parameters.Add("$orig", SqliteType.Text);
                var pSrv = cmd.Parameters.Add("$srv", SqliteType.Text);
                var pTool = cmd.Parameters.Add("$tool", SqliteType.Text);
                var pTier = cmd.Parameters.Add("$tier", SqliteType.Text);
                var pCm = cmd.Parameters.Add("$cm", SqliteType.Text);
                var pEl = cmd.Parameters.Add("$el", SqliteType.Integer);
                var pOk = cmd.Parameters.Add("$ok", SqliteType.Integer);
                var pIn = cmd.Parameters.Add("$inTok", SqliteType.Integer);
                var pOut = cmd.Parameters.Add("$outTok", SqliteType.Integer);
                var pImg = cmd.Parameters.Add("$imgTok", SqliteType.Integer);
                var pErr = cmd.Parameters.Add("$err", SqliteType.Text);
                var pArgs = cmd.Parameters.Add("$args", SqliteType.Text);

                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Utf8NoBom);
                string? line;
                while ((line = sr.ReadLine()) is not null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var r = doc.RootElement;
                        if (r.ValueKind != JsonValueKind.Object) { skipped++; continue; }

                        pTs.Value = GetJsonString(r, "ts") ?? DateTimeOffset.UtcNow.ToString("O");
                        pLvl.Value = (object?)GetJsonString(r, "level") ?? DBNull.Value;
                        pComp.Value = (object?)GetJsonString(r, "component") ?? DBNull.Value;
                        pEv.Value = (object?)GetJsonString(r, "event") ?? DBNull.Value;
                        pPh.Value = (object?)GetJsonString(r, "phase") ?? DBNull.Value;
                        pOrig.Value = (object?)GetJsonString(r, "origin") ?? DBNull.Value;
                        pSrv.Value = (object?)GetJsonString(r, "server") ?? DBNull.Value;
                        pTool.Value = (object?)GetJsonString(r, "tool") ?? DBNull.Value;
                        pTier.Value = (object?)GetJsonString(r, "tier") ?? DBNull.Value;
                        pCm.Value = (object?)GetJsonString(r, "captureMode") ?? DBNull.Value;
                        pEl.Value = r.TryGetProperty("elapsedMs", out var elEl) && elEl.TryGetInt64(out long el) ? el : DBNull.Value;
                        pOk.Value = r.TryGetProperty("ok", out var okEl) && (okEl.ValueKind == JsonValueKind.True || okEl.ValueKind == JsonValueKind.False)
                            ? (okEl.GetBoolean() ? 1 : 0) : DBNull.Value;
                        pIn.Value = r.TryGetProperty("estInTokens", out var inEl) && inEl.TryGetInt32(out int it) ? it : DBNull.Value;
                        pOut.Value = r.TryGetProperty("estOutTokens", out var outEl) && outEl.TryGetInt32(out int ot) ? ot : DBNull.Value;
                        pImg.Value = r.TryGetProperty("estImgTokens", out var imgEl) && imgEl.TryGetInt32(out int imt) ? imt : DBNull.Value;
                        pErr.Value = (object?)GetJsonString(r, "error") ?? DBNull.Value;
                        pArgs.Value = r.TryGetProperty("arguments", out var argsEl) ? argsEl.GetRawText() : DBNull.Value;
                        cmd.ExecuteNonQuery();
                        migrated++;
                    }
                    catch
                    {
                        skipped++;
                    }
                }
                tx.Commit();
            }
            catch
            {
                tx.Rollback();
            }
        }
        return (migrated, skipped);
    }

    private static string? ArchiveLegacyFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return null;
            string dest = filePath + ".migrated";
            if (File.Exists(dest))
            {
                dest = $"{filePath}.migrated.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
            }
            File.Move(filePath, dest, overwrite: false);
            return dest;
        }
        catch
        {
            return null;
        }
    }

    // ==================== Token Usage ====================
    public void InsertTokenUsage(TokenUsageRow row)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO token_usage (
                    timestamp, data_source, app_type, session_id, origin, route, tool_name,
                    ok, elapsed_ms, input_tokens, output_text_tokens, output_image_tokens, saved_image_tokens
                ) VALUES (
                    $ts, $ds, $at, $sid, $orig, $rt, $tn,
                    $ok, $el, $inTok, $outTxt, $outImg, $saved
                );
                """;
            cmd.Parameters.AddWithValue("$ts", row.Timestamp);
            cmd.Parameters.AddWithValue("$ds", row.DataSource);
            cmd.Parameters.AddWithValue("$at", row.AppType);
            cmd.Parameters.AddWithValue("$sid", row.SessionId);
            cmd.Parameters.AddWithValue("$orig", row.Origin);
            cmd.Parameters.AddWithValue("$rt", row.Route);
            cmd.Parameters.AddWithValue("$tn", row.ToolName);
            cmd.Parameters.AddWithValue("$ok", row.Ok ? 1 : 0);
            cmd.Parameters.AddWithValue("$el", Math.Max(0, row.ElapsedMs));
            cmd.Parameters.AddWithValue("$inTok", Math.Max(0, row.InputTokens));
            cmd.Parameters.AddWithValue("$outTxt", Math.Max(0, row.OutputTextTokens));
            cmd.Parameters.AddWithValue("$outImg", Math.Max(0, row.OutputImageTokens));
            cmd.Parameters.AddWithValue("$saved", Math.Max(0, row.SavedImageTokens));
            cmd.ExecuteNonQuery();
        }
    }

    public List<TokenUsageRow> LoadTokenUsageRows(int maxRows = 10_000)
    {
        var list = new List<TokenUsageRow>();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT timestamp, data_source, app_type, session_id, origin, route, tool_name,
                       ok, elapsed_ms, input_tokens, output_text_tokens, output_image_tokens, saved_image_tokens
                FROM (
                    SELECT * FROM token_usage ORDER BY id DESC LIMIT $lim
                ) sub ORDER BY id ASC;
                """;
            cmd.Parameters.AddWithValue("$lim", Math.Clamp(maxRows, 1, 100_000));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new TokenUsageRow(
                    r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                    r.GetString(4), r.GetString(5), r.GetString(6), r.GetInt32(7) != 0,
                    r.GetInt64(8), r.GetInt32(9), r.GetInt32(10), r.GetInt32(11), r.GetInt32(12)));
            }
        }
        return list;
    }

    public long GetTokenUsageCount()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM token_usage;";
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    // ==================== OAuth ====================
    public List<OAuthClientDbRow> LoadOAuthClients()
    {
        var list = new List<OAuthClientDbRow>();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT client_id, client_name, redirect_uris_json, created_at FROM oauth_clients;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                List<string> uris;
                try { uris = JsonSerializer.Deserialize<List<string>>(r.GetString(2), JsonOpts) ?? []; }
                catch { uris = []; }
                DateTimeOffset created = DateTimeOffset.TryParse(r.GetString(3), out var dt) ? dt : DateTimeOffset.UtcNow;
                list.Add(new OAuthClientDbRow(r.GetString(0), r.GetString(1), uris, created));
            }
        }
        return list;
    }

    public void UpsertOAuthClient(OAuthClientDbRow row)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO oauth_clients (client_id, client_name, redirect_uris_json, created_at)
                VALUES ($cid, $cn, $uris, $ca)
                ON CONFLICT(client_id) DO UPDATE SET
                    client_name = excluded.client_name,
                    redirect_uris_json = excluded.redirect_uris_json;
                """;
            cmd.Parameters.AddWithValue("$cid", row.ClientId);
            cmd.Parameters.AddWithValue("$cn", row.ClientName);
            cmd.Parameters.AddWithValue("$uris", JsonSerializer.Serialize(row.RedirectUris, JsonOpts));
            cmd.Parameters.AddWithValue("$ca", row.CreatedAt.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public List<OAuthTokenDbRow> LoadActiveOAuthTokens(DateTimeOffset now)
    {
        var list = new List<OAuthTokenDbRow>();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT access_token_hash, refresh_token_hash, client_id, family_id, access_expires_at, refresh_expires_at FROM oauth_tokens;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!DateTimeOffset.TryParse(r.GetString(5), out var re) || re <= now) continue;
                DateTimeOffset ae = DateTimeOffset.TryParse(r.GetString(4), out var parsedAe) ? parsedAe : now;
                list.Add(new OAuthTokenDbRow(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), ae, re));
            }
        }
        return list;
    }

    public void UpsertOAuthToken(OAuthTokenDbRow row)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO oauth_tokens (access_token_hash, refresh_token_hash, client_id, family_id, access_expires_at, refresh_expires_at)
                VALUES ($ah, $rh, $cid, $fid, $ae, $re)
                ON CONFLICT(access_token_hash) DO UPDATE SET
                    refresh_token_hash = excluded.refresh_token_hash,
                    client_id = excluded.client_id,
                    family_id = excluded.family_id,
                    access_expires_at = excluded.access_expires_at,
                    refresh_expires_at = excluded.refresh_expires_at;
                """;
            cmd.Parameters.AddWithValue("$ah", row.AccessTokenHash);
            cmd.Parameters.AddWithValue("$rh", row.RefreshTokenHash);
            cmd.Parameters.AddWithValue("$cid", row.ClientId);
            cmd.Parameters.AddWithValue("$fid", row.FamilyId);
            cmd.Parameters.AddWithValue("$ae", row.AccessExpiresAt.ToString("O"));
            cmd.Parameters.AddWithValue("$re", row.RefreshExpiresAt.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public void RotateOAuthToken(string oldAccessHash, string oldRefreshHash, string familyId, DateTimeOffset oldRefreshExpiresAt, OAuthTokenDbRow newRow)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var tx = _conn.BeginTransaction();
            using (var del = _conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM oauth_tokens WHERE access_token_hash = $ah OR refresh_token_hash = $rh;";
                del.Parameters.AddWithValue("$ah", oldAccessHash);
                del.Parameters.AddWithValue("$rh", oldRefreshHash);
                del.ExecuteNonQuery();
            }
            using (var used = _conn.CreateCommand())
            {
                used.Transaction = tx;
                used.CommandText = """
                    INSERT INTO oauth_used_refresh_tokens (refresh_token_hash, family_id, expires_at)
                    VALUES ($rh, $fid, $exp)
                    ON CONFLICT(refresh_token_hash) DO NOTHING;
                    """;
                used.Parameters.AddWithValue("$rh", oldRefreshHash);
                used.Parameters.AddWithValue("$fid", familyId);
                used.Parameters.AddWithValue("$exp", oldRefreshExpiresAt.ToString("O"));
                used.ExecuteNonQuery();
            }
            using (var ins = _conn.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText = """
                    INSERT INTO oauth_tokens (access_token_hash, refresh_token_hash, client_id, family_id, access_expires_at, refresh_expires_at)
                    VALUES ($ah, $rh, $cid, $fid, $ae, $re);
                    """;
                ins.Parameters.AddWithValue("$ah", newRow.AccessTokenHash);
                ins.Parameters.AddWithValue("$rh", newRow.RefreshTokenHash);
                ins.Parameters.AddWithValue("$cid", newRow.ClientId);
                ins.Parameters.AddWithValue("$fid", newRow.FamilyId);
                ins.Parameters.AddWithValue("$ae", newRow.AccessExpiresAt.ToString("O"));
                ins.Parameters.AddWithValue("$re", newRow.RefreshExpiresAt.ToString("O"));
                ins.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public string? FindUsedRefreshTokenFamily(string refreshHash, DateTimeOffset now)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT family_id, expires_at FROM oauth_used_refresh_tokens WHERE refresh_token_hash = $rh;";
            cmd.Parameters.AddWithValue("$rh", refreshHash);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            if (!DateTimeOffset.TryParse(r.GetString(1), out var exp) || exp <= now) return null;
            return r.GetString(0);
        }
    }

    public void DeleteOAuthToken(string accessHash)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM oauth_tokens WHERE access_token_hash = $ah;";
            cmd.Parameters.AddWithValue("$ah", accessHash);
            cmd.ExecuteNonQuery();
        }
    }

    public int DeleteOAuthTokensByFamily(string familyId)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM oauth_tokens WHERE family_id = $fid;";
            cmd.Parameters.AddWithValue("$fid", familyId);
            return cmd.ExecuteNonQuery();
        }
    }

    public int DeleteOAuthTokensByClient(string clientId)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM oauth_tokens WHERE client_id = $cid;";
            cmd.Parameters.AddWithValue("$cid", clientId);
            return cmd.ExecuteNonQuery();
        }
    }

    public void InsertAuthCode(OAuthAuthCodeDbRow row)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO oauth_auth_codes (code_hash, client_id, redirect_uri, code_challenge, expires_at)
                VALUES ($ch, $cid, $ru, $cc, $exp)
                ON CONFLICT(code_hash) DO REPLACE;
                """;
            // SQLite uses INSERT OR REPLACE
            cmd.CommandText = """
                INSERT OR REPLACE INTO oauth_auth_codes (code_hash, client_id, redirect_uri, code_challenge, expires_at)
                VALUES ($ch, $cid, $ru, $cc, $exp);
                """;
            cmd.Parameters.AddWithValue("$ch", row.CodeHash);
            cmd.Parameters.AddWithValue("$cid", row.ClientId);
            cmd.Parameters.AddWithValue("$ru", row.RedirectUri);
            cmd.Parameters.AddWithValue("$cc", row.CodeChallenge);
            cmd.Parameters.AddWithValue("$exp", row.ExpiresAt.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public OAuthAuthCodeDbRow? ConsumeAuthCode(string codeHash)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var tx = _conn.BeginTransaction();
            OAuthAuthCodeDbRow? row = null;
            using (var sel = _conn.CreateCommand())
            {
                sel.Transaction = tx;
                sel.CommandText = "SELECT code_hash, client_id, redirect_uri, code_challenge, expires_at FROM oauth_auth_codes WHERE code_hash = $ch;";
                sel.Parameters.AddWithValue("$ch", codeHash);
                using var r = sel.ExecuteReader();
                if (r.Read())
                {
                    DateTimeOffset exp = DateTimeOffset.TryParse(r.GetString(4), out var dt) ? dt : DateTimeOffset.MinValue;
                    row = new OAuthAuthCodeDbRow(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), exp);
                }
            }
            if (row is not null)
            {
                using var del = _conn.CreateCommand();
                del.Transaction = tx;
                del.CommandText = "DELETE FROM oauth_auth_codes WHERE code_hash = $ch;";
                del.Parameters.AddWithValue("$ch", codeHash);
                del.ExecuteNonQuery();
            }
            tx.Commit();
            return row;
        }
    }

    public void PruneExpiredOAuth(DateTimeOffset now)
    {
        string nowIso = now.ToString("O");
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                DELETE FROM oauth_auth_codes WHERE expires_at <= $now;
                DELETE FROM oauth_tokens WHERE refresh_expires_at <= $now;
                DELETE FROM oauth_used_refresh_tokens WHERE expires_at <= $now;
                """;
            cmd.Parameters.AddWithValue("$now", nowIso);
            cmd.ExecuteNonQuery();
        }
    }

    // ==================== Strategy Profiles ====================
    public List<StrategyProfileDbRow> LoadStrategyProfiles()
    {
        var list = new List<StrategyProfileDbRow>();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT profile_key, process_name, window_class, control_type,
                       recommended_hold_ms, locked_method, tiers_json, methods_json, updated_at_utc
                FROM strategy_profiles;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                DateTimeOffset updated = DateTimeOffset.TryParse(r.GetString(8), out var dt) ? dt : DateTimeOffset.UtcNow;
                list.Add(new StrategyProfileDbRow(
                    r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                    r.GetInt32(4), r.IsDBNull(5) ? null : r.GetString(5),
                    r.GetString(6), r.GetString(7), updated));
            }
        }
        return list;
    }

    public void UpsertStrategyProfile(StrategyProfileDbRow row)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO strategy_profiles (
                    profile_key, process_name, window_class, control_type,
                    recommended_hold_ms, locked_method, tiers_json, methods_json, updated_at_utc
                ) VALUES ($k, $p, $c, $ct, $h, $l, $tj, $mj, $u)
                ON CONFLICT(profile_key) DO UPDATE SET
                    process_name = excluded.process_name,
                    window_class = excluded.window_class,
                    control_type = excluded.control_type,
                    recommended_hold_ms = excluded.recommended_hold_ms,
                    locked_method = excluded.locked_method,
                    tiers_json = excluded.tiers_json,
                    methods_json = excluded.methods_json,
                    updated_at_utc = excluded.updated_at_utc;
                """;
            cmd.Parameters.AddWithValue("$k", row.Key);
            cmd.Parameters.AddWithValue("$p", row.ProcessName);
            cmd.Parameters.AddWithValue("$c", row.WindowClass);
            cmd.Parameters.AddWithValue("$ct", row.ControlType);
            cmd.Parameters.AddWithValue("$h", row.RecommendedHoldMs);
            cmd.Parameters.AddWithValue("$l", (object?)row.LockedMethod ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$tj", row.TiersJson);
            cmd.Parameters.AddWithValue("$mj", row.MethodsJson);
            cmd.Parameters.AddWithValue("$u", row.UpdatedAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteStrategyProfile(string key)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM strategy_profiles WHERE profile_key = $k;";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.ExecuteNonQuery();
        }
    }

    public void ClearStrategyProfiles()
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM strategy_profiles;";
            cmd.ExecuteNonQuery();
        }
    }

    // ==================== Audit Events ====================
    public void InsertAuditEvent(AuditEventDbRow row)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO audit_events (
                    ts, level, component, event, phase, origin, server, tool, tier, capture_mode,
                    elapsed_ms, ok, est_in_tokens, est_out_tokens, est_img_tokens, error, arguments_json
                ) VALUES (
                    $ts, $lvl, $comp, $ev, $ph, $orig, $srv, $tool, $tier, $cm,
                    $el, $ok, $inTok, $outTok, $imgTok, $err, $args
                );
                """;
            cmd.Parameters.AddWithValue("$ts", row.Ts);
            cmd.Parameters.AddWithValue("$lvl", (object?)row.Level ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$comp", (object?)row.Component ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ev", (object?)row.Event ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ph", (object?)row.Phase ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$orig", (object?)row.Origin ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$srv", (object?)row.Server ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$tool", (object?)row.Tool ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$tier", (object?)row.Tier ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$cm", (object?)row.CaptureMode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$el", row.ElapsedMs.HasValue ? row.ElapsedMs.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$ok", row.Ok.HasValue ? (row.Ok.Value ? 1 : 0) : DBNull.Value);
            cmd.Parameters.AddWithValue("$inTok", row.EstInTokens.HasValue ? row.EstInTokens.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$outTok", row.EstOutTokens.HasValue ? row.EstOutTokens.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$imgTok", row.EstImgTokens.HasValue ? row.EstImgTokens.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$err", (object?)row.Error ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$args", (object?)row.ArgumentsJson ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public List<AuditEventDbRow> ReadRecentAuditEvents(int limit)
    {
        var list = new List<AuditEventDbRow>();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT ts, level, component, event, phase, origin, server, tool, tier, capture_mode,
                       elapsed_ms, ok, est_in_tokens, est_out_tokens, est_img_tokens, error, arguments_json
                FROM audit_events
                WHERE phase IS NULL OR LOWER(phase) != 'start'
                ORDER BY id DESC
                LIMIT $lim;
                """;
            cmd.Parameters.AddWithValue("$lim", Math.Clamp(limit, 1, 500));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new AuditEventDbRow(
                    r.GetString(0),
                    r.IsDBNull(1) ? null : r.GetString(1),
                    r.IsDBNull(2) ? null : r.GetString(2),
                    r.IsDBNull(3) ? null : r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4),
                    r.IsDBNull(5) ? null : r.GetString(5),
                    r.IsDBNull(6) ? null : r.GetString(6),
                    r.IsDBNull(7) ? null : r.GetString(7),
                    r.IsDBNull(8) ? null : r.GetString(8),
                    r.IsDBNull(9) ? null : r.GetString(9),
                    r.IsDBNull(10) ? null : r.GetInt64(10),
                    r.IsDBNull(11) ? null : r.GetInt32(11) != 0,
                    r.IsDBNull(12) ? null : r.GetInt32(12),
                    r.IsDBNull(13) ? null : r.GetInt32(13),
                    r.IsDBNull(14) ? null : r.GetInt32(14),
                    r.IsDBNull(15) ? null : r.GetString(15),
                    r.IsDBNull(16) ? null : r.GetString(16)));
            }
        }
        return list;
    }

    // ==================== Approval Queue ====================
    public List<ApprovalDbRow> LoadApprovals()
    {
        var list = new List<ApprovalDbRow>();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, tool, target, risk_label, session_id, cwd, fingerprint, signature,
                       attribution_json, status, created_at_utc, expires_at_utc, decided_at_utc, decided_by
                FROM approval_queue
                ORDER BY created_at_utc DESC;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                DateTimeOffset created = DateTimeOffset.TryParse(r.GetString(10), out var c) ? c : DateTimeOffset.UtcNow;
                DateTimeOffset expires = DateTimeOffset.TryParse(r.GetString(11), out var e) ? e : created;
                DateTimeOffset? decided = !r.IsDBNull(12) && DateTimeOffset.TryParse(r.GetString(12), out var d) ? d : null;
                list.Add(new ApprovalDbRow(
                    r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                    r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7),
                    r.IsDBNull(8) ? null : r.GetString(8),
                    r.GetString(9), created, expires, decided,
                    r.IsDBNull(13) ? null : r.GetString(13)));
            }
        }
        return list;
    }

    public void UpsertApproval(ApprovalDbRow row)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO approval_queue (
                    id, tool, target, risk_label, session_id, cwd, fingerprint, signature,
                    attribution_json, status, created_at_utc, expires_at_utc, decided_at_utc, decided_by
                ) VALUES (
                    $id, $tool, $tgt, $rl, $sid, $cwd, $fp, $sig,
                    $attr, $st, $cr, $exp, $dec, $by
                )
                ON CONFLICT(id) DO UPDATE SET
                    status = excluded.status,
                    decided_at_utc = excluded.decided_at_utc,
                    decided_by = excluded.decided_by;
                """;
            cmd.Parameters.AddWithValue("$id", row.Id);
            cmd.Parameters.AddWithValue("$tool", row.Tool);
            cmd.Parameters.AddWithValue("$tgt", row.Target);
            cmd.Parameters.AddWithValue("$rl", row.RiskLabel);
            cmd.Parameters.AddWithValue("$sid", row.SessionId);
            cmd.Parameters.AddWithValue("$cwd", row.Cwd);
            cmd.Parameters.AddWithValue("$fp", row.Fingerprint);
            cmd.Parameters.AddWithValue("$sig", row.Signature);
            cmd.Parameters.AddWithValue("$attr", (object?)row.AttributionJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$st", row.Status);
            cmd.Parameters.AddWithValue("$cr", row.CreatedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$exp", row.ExpiresAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$dec", row.DecidedAtUtc.HasValue ? row.DecidedAtUtc.Value.ToString("O") : DBNull.Value);
            cmd.Parameters.AddWithValue("$by", (object?)row.DecidedBy ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteApproval(string id)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM approval_queue WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    // ==================== Admin Account & Sessions ====================
    public AdminAccountRow? GetAdminAccount()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT username, password_hash, password_salt, iterations, created_at_utc, updated_at_utc FROM admin_account WHERE id = 1;";
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            DateTimeOffset cr = DateTimeOffset.TryParse(r.GetString(4), out var c) ? c : DateTimeOffset.UtcNow;
            DateTimeOffset up = DateTimeOffset.TryParse(r.GetString(5), out var u) ? u : cr;
            return new AdminAccountRow(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), cr, up);
        }
    }

    public void UpsertAdminAccount(AdminAccountRow row)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO admin_account (id, username, password_hash, password_salt, iterations, created_at_utc, updated_at_utc)
                VALUES (1, $u, $h, $s, $it, $cr, $up)
                ON CONFLICT(id) DO UPDATE SET
                    username = excluded.username,
                    password_hash = excluded.password_hash,
                    password_salt = excluded.password_salt,
                    iterations = excluded.iterations,
                    updated_at_utc = excluded.updated_at_utc;
                """;
            cmd.Parameters.AddWithValue("$u", row.Username);
            cmd.Parameters.AddWithValue("$h", row.PasswordHash);
            cmd.Parameters.AddWithValue("$s", row.PasswordSalt);
            cmd.Parameters.AddWithValue("$it", row.Iterations);
            cmd.Parameters.AddWithValue("$cr", row.CreatedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$up", row.UpdatedAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public void CreateAdminSession(AdminSessionRow row)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT OR REPLACE INTO admin_sessions (token_hash, username, created_at_utc, expires_at_utc)
                VALUES ($th, $u, $cr, $exp);
                """;
            cmd.Parameters.AddWithValue("$th", row.TokenHash);
            cmd.Parameters.AddWithValue("$u", row.Username);
            cmd.Parameters.AddWithValue("$cr", row.CreatedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$exp", row.ExpiresAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public AdminSessionRow? GetAdminSession(string tokenHash)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT token_hash, username, created_at_utc, expires_at_utc FROM admin_sessions WHERE token_hash = $th;";
            cmd.Parameters.AddWithValue("$th", tokenHash);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            DateTimeOffset cr = DateTimeOffset.TryParse(r.GetString(2), out var c) ? c : DateTimeOffset.UtcNow;
            DateTimeOffset exp = DateTimeOffset.TryParse(r.GetString(3), out var e) ? e : DateTimeOffset.MinValue;
            return new AdminSessionRow(r.GetString(0), r.GetString(1), cr, exp);
        }
    }

    public void DeleteAdminSession(string tokenHash)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM admin_sessions WHERE token_hash = $th;";
            cmd.Parameters.AddWithValue("$th", tokenHash);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteAllAdminSessions(string? exceptTokenHash = null)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            if (string.IsNullOrEmpty(exceptTokenHash))
            {
                cmd.CommandText = "DELETE FROM admin_sessions;";
            }
            else
            {
                cmd.CommandText = "DELETE FROM admin_sessions WHERE token_hash != $th;";
                cmd.Parameters.AddWithValue("$th", exceptTokenHash);
            }
            cmd.ExecuteNonQuery();
        }
    }

    public void PruneExpiredAdminSessions(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM admin_sessions WHERE expires_at_utc <= $now;";
            cmd.Parameters.AddWithValue("$now", now.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public sealed record WebPushSubscriptionRow(
        string Endpoint,
        string P256dh,
        string Auth,
        string? UserAgent,
        string CreatedAtUtc,
        string? LastSuccessUtc);

    public void UpsertWebPushSubscription(string endpoint, string p256dh, string auth, string? userAgent)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO web_push_subscriptions (endpoint, p256dh, auth, user_agent, created_at_utc, last_success_utc)
                VALUES ($ep, $p256, $auth, $ua, $ts, NULL)
                ON CONFLICT(endpoint) DO UPDATE SET
                    p256dh = excluded.p256dh,
                    auth = excluded.auth,
                    user_agent = excluded.user_agent;
                """;
            cmd.Parameters.AddWithValue("$ep", endpoint);
            cmd.Parameters.AddWithValue("$p256", p256dh);
            cmd.Parameters.AddWithValue("$auth", auth);
            cmd.Parameters.AddWithValue("$ua", (object?)userAgent ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public bool DeleteWebPushSubscription(string endpoint)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM web_push_subscriptions WHERE endpoint = $ep;";
            cmd.Parameters.AddWithValue("$ep", endpoint);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    public List<WebPushSubscriptionRow> ListWebPushSubscriptions()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            var list = new List<WebPushSubscriptionRow>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT endpoint, p256dh, auth, user_agent, created_at_utc, last_success_utc FROM web_push_subscriptions ORDER BY created_at_utc DESC;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new WebPushSubscriptionRow(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
            }
            return list;
        }
    }

    public void TouchWebPushSubscriptionSuccess(string endpoint)
    {
        lock (_gate)
        {
            if (_disposed) return;
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "UPDATE web_push_subscriptions SET last_success_utc = $ts WHERE endpoint = $ep;";
            cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$ep", endpoint);
            cmd.ExecuteNonQuery();
        }
    }

    private void ExecuteNonQueryUnsafe(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string? GetJsonString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static bool GetJsonBool(JsonElement obj, string prop, bool fallback) =>
        obj.TryGetProperty(prop, out var el) && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False)
            ? el.GetBoolean()
            : fallback;

    private static long GetJsonLong(JsonElement obj, string prop, long fallback = 0) =>
        obj.TryGetProperty(prop, out var el) && el.TryGetInt64(out long v) ? v : fallback;

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                cmd.ExecuteNonQuery();
            }
            catch { }
            try { _conn.Close(); } catch { }
            try { _conn.Dispose(); } catch { }
            try { SqliteConnection.ClearAllPools(); } catch { }
        }
    }
}
