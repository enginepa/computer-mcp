using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gui;
using ComputerMcp.L1;
using ComputerMcp.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ComputerMcp.Gateway;

public sealed class McpGatewayHost
{
    private const int MaxSessions = 200;
    private const int MaxFailedLogins = 5;
    private static readonly TimeSpan LoginLockoutDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SessionIdleTtl = TimeSpan.FromHours(24);
    private const string CsrfCookieName = "cmcp_csrf";

    private readonly GatewayConfig _config;
    private readonly OAuthStore _oauth;
    private readonly Core.AuditLogger _auditLogger;
    private readonly TokenMetricsCollector _tokenMetrics;
    private readonly RuntimeSettings _settings;
    private readonly EnvironmentProbe _envProbe;
    private readonly StrategyCache _strategyCache;
    private readonly ProcessJobManager _jobManager;
    private readonly JobNotifier _jobNotifier;
    private readonly ApprovalQueue _approvalQueue;
    private readonly McpServer _computerServer;
    private readonly Dictionary<string, IMcpUpstream> _upstreams = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _rateWindows = new(StringComparer.Ordinal);
    private readonly object _lockoutGate = new();
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;

    private int _consecutiveFailedLogins;
    private DateTimeOffset _lockedUntilUtc = DateTimeOffset.MinValue;
    private long _totalRequests;

    public McpGatewayHost(
        GatewayConfig config,
        string? password,
        string? staticBearerToken = null,
        bool setGlobalSettings = false,
        EnvironmentProbe? envProbe = null,
        Func<string, string, JsonObject, CancellationToken, Task<JsonObject?>>? notifyUpstreamSender = null,
        Action<string, string>? notifyToastSender = null,
        HttpMessageHandler? notifyHttpHandler = null)
    {
        _config = config;
        _oauth = new OAuthStore(config.DataDir, password, staticBearerToken);
        _auditLogger = new Core.AuditLogger(config.AuditLogPath, serverId: "computer-mcp", origin: "remote");
        _tokenMetrics = new TokenMetricsCollector(Path.Combine(config.DataDir, "token-usage.jsonl"));
        _settings = new RuntimeSettings(Path.Combine(config.DataDir, "runtime-settings.json"), persistOnChange: true);
        if (setGlobalSettings)
        {
            RuntimeSettings.Current = _settings;
        }
        _envProbe = envProbe ?? EnvironmentProbe.Current;
        _strategyCache = new StrategyCache(Path.Combine(config.DataDir, "strategy-cache.json"));

        foreach (var route in config.Routes.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Path)))
        {
            var upAudit = new Core.AuditLogger(config.AuditLogPath, serverId: route.Id, origin: "remote");
            bool isHttp = string.Equals(route.Type, "http", StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrWhiteSpace(route.Url);
            _upstreams[route.Path] = isHttp
                ? new HttpUpstreamHost(route, upAudit)
                : new StdioUpstreamHost(route, upAudit);
        }

        _jobManager = new ProcessJobManager();
        _jobNotifier = new JobNotifier(
            _settings,
            notifyUpstreamSender ?? ForwardUpstreamToolCallAsync,
            showToast: notifyToastSender,
            httpHandler: notifyHttpHandler);
        _jobManager.OnJobCompleted += info => _jobNotifier.NotifyJobCompletedFireAndForget(info);

        _approvalQueue = new ApprovalQueue();
        _approvalQueue.OnCreated += req =>
        {
            string link = $"{_config.ExternalUrl.TrimEnd('/')}/ui/approve/{req.Id}?sig={req.Signature}";
            string preview = req.Target.Length > 240 ? req.Target[..240] + "..." : req.Target;
            string msg = $"{req.RiskLabel}\n工具: {req.Tool}\n内容: {preview}\n\n点此审批（5分钟有效）:\n{link}";
            _ = Task.Run(() => _jobNotifier.SendAsync("ComputerMcp 待审批", msg, eventName: "approval_required"));
        };

        var guiServer = new GuiServer(new SnapshotEngine(_strategyCache));
        _computerServer = new McpServer(
            jobManager: _jobManager,
            auditLogger: _auditLogger,
            guiServer: guiServer,
            upstreams: _upstreams,
            tokenMetrics: _tokenMetrics,
            envProbe: _envProbe,
            settings: _settings,
            approvalQueue: _approvalQueue);
    }

    public RuntimeSettings Settings => _settings;
    public EnvironmentProbe EnvProbe => _envProbe;
    public TokenMetricsCollector TokenMetrics => _tokenMetrics;
    public StrategyCache StrategyCache => _strategyCache;
    public JobNotifier Notifier => _jobNotifier;
    public ApprovalQueue Approvals => _approvalQueue;
    internal ProcessJobManager JobManager => _jobManager;
    public int ActiveCallCount => _computerServer.ActiveCallCount;

    private async Task<JsonObject?> ForwardUpstreamToolCallAsync(
        string route,
        string toolName,
        JsonObject arguments,
        CancellationToken ct)
    {
        IMcpUpstream? up = ResolveUpstreamByRouteOrId(route);
        if (up is null)
        {
            throw new InvalidOperationException($"未找到通知上游路由: '{route}'");
        }

        var req = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = toolName,
                ["arguments"] = arguments.DeepClone(),
            },
        };
        return await up.ForwardAsync(req, ct).ConfigureAwait(false);
    }

    private IMcpUpstream? ResolveUpstreamByRouteOrId(string route)
    {
        string raw = (route ?? string.Empty).Trim();
        if (raw.Length == 0) return null;

        string withSlash = raw.StartsWith('/') ? raw : "/" + raw;
        if (_upstreams.TryGetValue(withSlash, out IMcpUpstream? matched))
        {
            return matched;
        }

        foreach (IMcpUpstream up in _upstreams.Values)
        {
            if (string.Equals(up.Id, raw, StringComparison.OrdinalIgnoreCase))
            {
                return up;
            }
        }
        return null;
    }

    public WebApplication BuildWebApplication()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://{_config.Listen}");
        builder.WebHost.ConfigureKestrel(opts =>
        {
            opts.Limits.MaxRequestBodySize = 2 * 1024 * 1024; // 2 MB cap
        });

        var app = builder.Build();

        // DNS Rebinding protection: strict Host header allowlist (loopback + configured externalUrl host)
        var allowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "127.0.0.1",
            "localhost",
            "::1",
        };
        if (Uri.TryCreate(_config.ExternalUrl, UriKind.Absolute, out Uri? extUri) && !string.IsNullOrWhiteSpace(extUri.Host))
        {
            allowedHosts.Add(extUri.Host);
        }

        // Global baseline security headers + Host validation
        app.Use(async (ctx, next) =>
        {
            string reqHost = ctx.Request.Host.Host ?? string.Empty;
            if (!allowedHosts.Contains(reqHost))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsync("Forbidden: disallowed Host header");
                return;
            }
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next();
        });

        // 1. Hardened diagnostics (frp-safe: unauthenticated /health exposes minimal status only; /state requires Bearer)
        app.MapGet("/health", (HttpContext ctx) =>
        {
            bool authed = _oauth.ValidateBearerToken(ctx.Request.Headers.Authorization.FirstOrDefault());
            if (!authed)
            {
                return Results.Json(new { status = "ok" });
            }

            var routeStates = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                [_config.ComputerRoutePath] = new { id = "computer-mcp", mode = "in-process", state = "connected" }
            };
            foreach (var kv in _upstreams)
            {
                routeStates[kv.Key] = new
                {
                    id = kv.Value.Id,
                    mode = kv.Value.Mode,
                    state = kv.Value.State.ToString().ToLowerInvariant(),
                    lastError = kv.Value.LastError,
                };
            }

            return Results.Json(new
            {
                status = "ok",
                version = "1.4.0",
                uptimeSec = (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds,
                listen = _config.Listen,
                externalUrl = _config.ExternalUrl,
                routes = routeStates,
            });
        });

        app.MapGet("/state", (HttpContext ctx) =>
        {
            if (!AuthorizeOrChallenge(ctx, _config.ComputerRoutePath)) return Results.Empty;
            PruneSessions();
            return Results.Json(new
            {
                version = "1.4.0",
                startedAt = _startedAt.ToString("O"),
                totalRequests = Interlocked.Read(ref _totalRequests),
                activeSessions = _sessions.Count,
                oauth = new
                {
                    passwordConfigured = _oauth.PasswordConfigured,
                    registeredClients = _oauth.RegisteredClientCount,
                    activeTokens = _oauth.ActiveTokenCount,
                },
                upstreams = _upstreams.Values.Select(u => new
                {
                    u.Id,
                    u.RoutePath,
                    state = u.State.ToString().ToLowerInvariant(),
                    lastActivityUtc = u.LastActivityUtc?.ToString("O"),
                    u.LastError,
                }).ToArray(),
            });
        });

        app.MapGet("/metrics/tokens", (HttpContext ctx) =>
        {
            if (!AuthorizeOrChallenge(ctx, _config.ComputerRoutePath)) return Results.Empty;
            return Results.Json(_tokenMetrics.GetSnapshot());
        });

        // 1b. Local-only (or Bearer-authorized) embedded Settings & Telemetry UI (/ui + /api/*)
        MapSettingsUiRoutes(app);

        // 2. Unified Root OAuth 2.1 + PKCE S256 + DCR + RFC 9728 discovery
        app.MapGet("/.well-known/oauth-authorization-server", () => Results.Json(new
        {
            issuer = _config.ExternalUrl,
            authorization_endpoint = $"{_config.ExternalUrl}/authorize",
            token_endpoint = $"{_config.ExternalUrl}/token",
            registration_endpoint = $"{_config.ExternalUrl}/register",
            response_types_supported = new[] { "code" },
            grant_types_supported = new[] { "authorization_code", "refresh_token" },
            code_challenge_methods_supported = new[] { "S256" },
            token_endpoint_auth_methods_supported = new[] { "none", "client_secret_post" },
        }));

        app.MapGet("/.well-known/oauth-protected-resource", () => BuildProtectedResourceMetadata(_config.ExternalUrl));
        app.MapGet("/.well-known/oauth-protected-resource/{*subpath}", (string? subpath) =>
        {
            string resource = string.IsNullOrWhiteSpace(subpath)
                ? _config.ExternalUrl
                : $"{_config.ExternalUrl}/{subpath.TrimStart('/')}";
            return BuildProtectedResourceMetadata(resource);
        });

        app.MapPost("/register", async (HttpContext ctx) =>
        {
            ApplyOAuthSecurityHeaders(ctx);
            if (!AllowRate("register", maxRequests: 10, window: TimeSpan.FromMinutes(1)))
            {
                ctx.Response.Headers["Retry-After"] = "60";
                ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await ctx.Response.WriteAsJsonAsync(new { error = "rate_limit_exceeded" });
                return;
            }

            JsonObject? body;
            try
            {
                body = await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject;
            }
            catch
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = "invalid_client_metadata" });
                return;
            }

            string? clientName = body?["client_name"]?.GetValue<string>();
            var redirects = new List<string>();
            if (body?["redirect_uris"] is JsonArray arr)
            {
                foreach (var item in arr)
                {
                    string? uri = item?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(uri)) redirects.Add(uri);
                }
            }

            var (rec, err) = _oauth.RegisterClient(clientName, redirects);
            if (rec is null)
            {
                ctx.Response.StatusCode = err == "client_registration_limit_reached"
                    ? StatusCodes.Status429TooManyRequests
                    : StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = err ?? "invalid_client_metadata" });
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status201Created;
            await ctx.Response.WriteAsJsonAsync(new
            {
                client_id = rec.ClientId,
                client_name = rec.ClientName,
                redirect_uris = rec.RedirectUris,
                token_endpoint_auth_method = "none",
                grant_types = new[] { "authorization_code", "refresh_token" },
                response_types = new[] { "code" },
            });
        });

        app.MapGet("/authorize", (HttpContext ctx) =>
        {
            ApplyOAuthSecurityHeaders(ctx);
            string clientId = ctx.Request.Query["client_id"].ToString();
            string redirectUri = ctx.Request.Query["redirect_uri"].ToString();
            string state = ctx.Request.Query["state"].ToString();
            string challenge = ctx.Request.Query["code_challenge"].ToString();
            string method = ctx.Request.Query["code_challenge_method"].ToString();

            if (!_oauth.ValidateClientRedirect(clientId, redirectUri))
            {
                return Results.BadRequest("Invalid client_id or unregistered redirect_uri.");
            }
            if (!OAuthStore.IsValidPkceChallenge(challenge, method))
            {
                return Results.BadRequest("PKCE S256 code_challenge is required.");
            }

            string csrfToken = OAuthStore.GenerateRandomUrlToken(24);
            ctx.Response.Cookies.Append(CsrfCookieName, csrfToken, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = _config.ExternalUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase),
                Path = "/authorize",
                MaxAge = TimeSpan.FromMinutes(10),
            });

            string html = BuildAuthorizeHtml(clientId, redirectUri, state, challenge, method, csrfToken, error: null);
            return Results.Content(html, "text/html; charset=utf-8");
        });

        app.MapPost("/authorize", async (HttpContext ctx) =>
        {
            ApplyOAuthSecurityHeaders(ctx);
            if (IsLoginLockedOut(out int retrySec) || !AllowRate("authorize", maxRequests: 20, window: TimeSpan.FromMinutes(1)))
            {
                ctx.Response.Headers["Retry-After"] = Math.Max(retrySec, 60).ToString();
                return Results.Content("Too many attempts. Please retry later.", "text/plain; charset=utf-8", statusCode: StatusCodes.Status429TooManyRequests);
            }

            var form = await ctx.Request.ReadFormAsync();
            string clientId = form["client_id"].ToString();
            string redirectUri = form["redirect_uri"].ToString();
            string state = form["state"].ToString();
            string challenge = form["code_challenge"].ToString();
            string method = form["code_challenge_method"].ToString();
            string csrfForm = form["csrf_token"].ToString();
            string password = form["password"].ToString();

            if (!_oauth.ValidateClientRedirect(clientId, redirectUri))
            {
                return Results.BadRequest("Invalid client_id or unregistered redirect_uri.");
            }
            if (!OAuthStore.IsValidPkceChallenge(challenge, method))
            {
                return Results.BadRequest("PKCE S256 code_challenge is required.");
            }

            string? csrfCookie = ctx.Request.Cookies[CsrfCookieName];
            if (string.IsNullOrEmpty(csrfCookie) || string.IsNullOrEmpty(csrfForm) ||
                !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(csrfCookie), Encoding.UTF8.GetBytes(csrfForm)))
            {
                return Results.Content("Invalid or expired CSRF token. Reload /authorize.", "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }

            if (!_oauth.VerifyPassword(password))
            {
                RecordFailedLogin();
                string html = BuildAuthorizeHtml(clientId, redirectUri, state, challenge, method, csrfCookie, error: "Invalid password.");
                return Results.Content(html, "text/html; charset=utf-8", statusCode: StatusCodes.Status401Unauthorized);
            }

            ResetFailedLogins();
            ctx.Response.Cookies.Delete(CsrfCookieName, new CookieOptions { Path = "/authorize" });

            string code = _oauth.IssueAuthorizationCode(clientId, redirectUri, challenge);
            string sep = redirectUri.Contains('?') ? "&" : "?";
            string target = $"{redirectUri}{sep}code={Uri.EscapeDataString(code)}";
            if (!string.IsNullOrEmpty(state))
            {
                target += $"&state={Uri.EscapeDataString(state)}";
            }
            return Results.Redirect(target);
        });

        app.MapPost("/token", async (HttpContext ctx) =>
        {
            ApplyOAuthSecurityHeaders(ctx);
            if (!AllowRate("token", maxRequests: 30, window: TimeSpan.FromMinutes(1)))
            {
                ctx.Response.Headers["Retry-After"] = "60";
                return Results.Json(new { error = "rate_limit_exceeded" }, statusCode: StatusCodes.Status429TooManyRequests);
            }

            string grantType;
            string? code = null, clientId = null, redirectUri = null, codeVerifier = null, refreshToken = null;

            if (ctx.Request.HasFormContentType)
            {
                var form = await ctx.Request.ReadFormAsync();
                grantType = form["grant_type"].ToString();
                code = form["code"].ToString();
                clientId = form["client_id"].ToString();
                redirectUri = form["redirect_uri"].ToString();
                codeVerifier = form["code_verifier"].ToString();
                refreshToken = form["refresh_token"].ToString();
            }
            else
            {
                JsonObject? body = await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject;
                grantType = body?["grant_type"]?.GetValue<string>() ?? string.Empty;
                code = body?["code"]?.GetValue<string>();
                clientId = body?["client_id"]?.GetValue<string>();
                redirectUri = body?["redirect_uri"]?.GetValue<string>();
                codeVerifier = body?["code_verifier"]?.GetValue<string>();
                refreshToken = body?["refresh_token"]?.GetValue<string>();
            }

            IssuedTokenPair? token;
            string? err;
            if (grantType == "authorization_code")
            {
                (token, err) = _oauth.ExchangeAuthorizationCode(code ?? string.Empty, clientId, redirectUri, codeVerifier);
            }
            else if (grantType == "refresh_token")
            {
                (token, err) = _oauth.RefreshAccessToken(refreshToken ?? string.Empty);
            }
            else
            {
                return Results.Json(new { error = "unsupported_grant_type" }, statusCode: 400);
            }

            if (token is null)
            {
                return Results.Json(new { error = err ?? "invalid_grant" }, statusCode: 400);
            }

            return Results.Json(new
            {
                access_token = token.AccessToken,
                token_type = "Bearer",
                expires_in = (int)(token.AccessExpiresAt - DateTimeOffset.UtcNow).TotalSeconds,
                refresh_token = token.RefreshToken,
            });
        });

        // 3. Multi-path Streamable HTTP MCP endpoints (/computer, /upstream-a, /tools, etc.)
        MapMcpEndpoint(app, _config.ComputerRoutePath, isInProcessComputer: true, upstream: null);
        foreach (var kv in _upstreams)
        {
            MapMcpEndpoint(app, kv.Key, isInProcessComputer: false, upstream: kv.Value);
        }

        app.Lifetime.ApplicationStopping.Register(() =>
        {
            _jobNotifier.Dispose();
            foreach (var up in _upstreams.Values) up.Dispose();
        });

        return app;
    }

    private void MapMcpEndpoint(WebApplication app, string routePath, bool isInProcessComputer, IMcpUpstream? upstream)
    {
        app.MapPost(routePath, async (HttpContext ctx) =>
        {
            if (!AuthorizeOrChallenge(ctx, routePath)) return;
            Interlocked.Increment(ref _totalRequests);
            PruneSessions();

            string sessionId = ResolveSessionId(ctx);
            _sessions[sessionId] = DateTimeOffset.UtcNow;
            ctx.Response.Headers["Mcp-Session-Id"] = sessionId;

            JsonObject? msg;
            try
            {
                msg = await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject;
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { jsonrpc = "2.0", error = new { code = -32700, message = $"Parse error: {ex.Message}" } });
                return;
            }

            if (msg is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            JsonObject? resp = isInProcessComputer
                ? await _computerServer.HandleMessageAsync(msg, sessionId: sessionId, origin: "remote")
                : await upstream!.ForwardAsync(msg, ctx.RequestAborted);
            sw.Stop();

            if (!isInProcessComputer && resp is not null)
            {
                string method = msg["method"]?.GetValue<string>() ?? string.Empty;
                if (method == "tools/list" && resp["result"]?["tools"] is JsonArray upTools)
                {
                    _tokenMetrics.RecordRouteSchema(routePath, upTools);
                }
                else if (method == "tools/call")
                {
                    JsonObject? callParams = msg["params"] as JsonObject;
                    string toolName = callParams?["name"]?.GetValue<string>() ?? "unknown";
                    int inTok = TokenEstimator.EstimateTextTokens(toolName) + TokenEstimator.EstimateJsonTokens(callParams?["arguments"]);
                    var (outTextTok, outImgTok) = TokenEstimator.EstimateMcpResponseTokens(resp);
                    bool ok = resp["error"] is null && resp["result"]?["isError"]?.GetValue<bool>() != true;
                    _tokenMetrics.RecordToolCall(routePath, toolName, sessionId, "remote", sw.ElapsedMilliseconds, ok, inTok, outTextTok, outImgTok);
                }
            }

            if (resp is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status202Accepted;
                return;
            }

            ctx.Response.ContentType = "application/json; charset=utf-8";
            await ctx.Response.WriteAsync(resp.ToJsonString(), Encoding.UTF8);
        });

        app.MapGet(routePath, async (HttpContext ctx) =>
        {
            if (!AuthorizeOrChallenge(ctx, routePath)) return;

            ctx.Response.Headers["Content-Type"] = "text/event-stream; charset=utf-8";
            ctx.Response.Headers["Cache-Control"] = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            await ctx.Response.WriteAsync(": connected\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);

            try
            {
                while (!ctx.RequestAborted.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), ctx.RequestAborted);
                    await ctx.Response.WriteAsync(": ping\n\n", ctx.RequestAborted);
                    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                }
            }
            catch (OperationCanceledException) { }
        });

        app.MapDelete(routePath, (HttpContext ctx) =>
        {
            if (!AuthorizeOrChallenge(ctx, routePath)) return;
            string sessionId = ResolveSessionId(ctx);
            _sessions.TryRemove(sessionId, out _);
            if (isInProcessComputer) _computerServer.ClearSession(sessionId);
            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
        });
    }

    private string ResolveSessionId(HttpContext ctx)
    {
        string explicitId = ctx.Request.Headers["Mcp-Session-Id"].FirstOrDefault()?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(explicitId))
        {
            return explicitId;
        }

        // Stateless HTTP MCP clients (e.g. Gemini Web) may omit Mcp-Session-Id across calls;
        // derive a stable per-token session key so workspace rule deduplication stays effective.
        string authHeader = ctx.Request.Headers.Authorization.FirstOrDefault() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(authHeader))
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(authHeader));
            return "tok_" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
        }

        return "sess_" + Guid.NewGuid().ToString("N")[..16];
    }

    private void MapSettingsUiRoutes(WebApplication app)
    {
        app.MapGet("/ui", (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/ui")) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Content(SettingsUiPage.Html, "text/html; charset=utf-8");
        });

        app.MapGet("/api/settings", (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/settings")) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(_settings.GetSnapshot());
        });

        app.MapPost("/api/settings", async (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/settings", checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { error = "Content-Type must be application/json" });
                return;
            }
            RuntimeSettingsPatch? patch;
            try
            {
                patch = await JsonSerializer.DeserializeAsync<RuntimeSettingsPatch>(
                    ctx.Request.Body,
                    CaseInsensitiveJsonOpts,
                    ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = $"Invalid JSON: {ex.Message}" });
                return;
            }

            if (patch is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = "Empty settings payload" });
                return;
            }

            try
            {
                RuntimeSettingsData updated = _settings.ApplyPatch(patch, validateStrict: true);
                await ctx.Response.WriteAsJsonAsync(updated);
            }
            catch (ArgumentException ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
            }
        });

        app.MapPost("/api/notify", async (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/notify", checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, dispatched = 0, results = Array.Empty<object>(), error = "Content-Type must be application/json" });
                return;
            }

            NotifyRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<NotifyRequest>(
                    ctx.Request.Body,
                    CaseInsensitiveJsonOpts,
                    ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, dispatched = 0, results = Array.Empty<object>(), error = $"Invalid JSON: {ex.Message}" });
                return;
            }

            if (body is null || string.IsNullOrWhiteSpace(body.Text))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, dispatched = 0, results = Array.Empty<object>(), error = "text 不能为空" });
                return;
            }

            NotificationDispatchResult result = await _jobNotifier.SendAsync(
                title: body.Title,
                text: body.Text,
                channelId: body.ChannelId,
                eventName: body.Event,
                vars: body.Vars,
                ct: ctx.RequestAborted);

            if (!result.Ok)
            {
                ctx.Response.StatusCode = result.Dispatched == 0 && !string.IsNullOrWhiteSpace(body.ChannelId)
                    ? StatusCodes.Status404NotFound
                    : StatusCodes.Status502BadGateway;
                await ctx.Response.WriteAsJsonAsync(new
                {
                    ok = false,
                    dispatched = result.Dispatched,
                    results = result.Results.Select(r => new
                    {
                        channelId = r.ChannelId,
                        type = r.Type,
                        ok = r.Ok,
                        statusCode = r.StatusCode,
                        error = r.Error,
                    }),
                });
                return;
            }

            await ctx.Response.WriteAsJsonAsync(new
            {
                ok = true,
                dispatched = result.Dispatched,
                results = result.Results.Select(r => new
                {
                    channelId = r.ChannelId,
                    type = r.Type,
                    ok = r.Ok,
                    statusCode = r.StatusCode,
                    error = r.Error,
                }),
            });
        });

        app.MapGet("/api/env", (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/env")) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(_envProbe.GetReport());
        });

        app.MapPost("/api/env/refresh", (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/env/refresh", checkOrigin: true)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(_envProbe.Refresh());
        });

        app.MapGet("/api/workers/overview", (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/workers/overview")) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(WorkerModelDiscovery.DiscoverChannels(_settings.WorkerPolicy, GetUpstreamRouteNames()));
        });

        app.MapPost("/api/workers/models/refresh", async (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/workers/models/refresh", checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";

            string? channel = ctx.Request.Query["channel"].FirstOrDefault()?.Trim();
            if (string.IsNullOrWhiteSpace(channel) && HasJsonContentType(ctx))
            {
                try
                {
                    using var sr = new StreamReader(ctx.Request.Body, Encoding.UTF8, leaveOpen: false);
                    string rawBody = await sr.ReadToEndAsync(ctx.RequestAborted);
                    if (!string.IsNullOrWhiteSpace(rawBody))
                    {
                        var body = JsonSerializer.Deserialize<RefreshModelsRequest>(rawBody, CaseInsensitiveJsonOpts);
                        if (!string.IsNullOrWhiteSpace(body?.Channel))
                        {
                            channel = body.Channel.Trim();
                        }
                    }
                }
                catch (Exception ex)
                {
                    ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await ctx.Response.WriteAsJsonAsync(new { ok = false, error = $"Invalid JSON: {ex.Message}" });
                    return;
                }
            }

            ModelRefreshResult refreshResult;
            try
            {
                refreshResult = await WorkerModelDiscovery.RefreshModelsAsync(channel, ctx.RequestAborted);
            }
            catch (ArgumentException ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = ex.Message });
                return;
            }

            WorkerPolicySettings mergedPolicy = _settings.WorkerPolicy;
            mergedPolicy.DiscoveredModelsCache ??= new Dictionary<string, List<DiscoveredModelInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in refreshResult.ModelsByChannel)
            {
                mergedPolicy.DiscoveredModelsCache[kv.Key] = kv.Value;
            }
            mergedPolicy.LastModelRefreshUtc = refreshResult.RefreshedAtUtc;

            RuntimeSettingsData updated = _settings.ApplyPatch(
                new RuntimeSettingsPatch { WorkerPolicy = mergedPolicy },
                validateStrict: false);

            WorkerOverview overview = WorkerModelDiscovery.DiscoverChannels(updated.WorkerPolicy, GetUpstreamRouteNames());
            await ctx.Response.WriteAsJsonAsync(new
            {
                ok = refreshResult.Ok,
                channels = overview.Channels,
                upstreamRoutes = overview.UpstreamRoutes,
                policy = overview.Policy,
                lastModelRefreshUtc = overview.LastModelRefreshUtc,
                refreshedChannels = refreshResult.ModelsByChannel.Keys.ToArray(),
                refreshErrors = refreshResult.Errors,
            });
        });

        app.MapGet("/api/strategy-cache", (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/strategy-cache")) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            var profiles = _strategyCache.GetProfiles();
            return Results.Json(new { count = profiles.Count, profiles });
        });

        app.MapDelete("/api/strategy-cache", (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/strategy-cache", checkOrigin: true)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            int cleared = _strategyCache.Clear();
            return Results.Json(new { cleared });
        });

        app.MapGet("/api/overview", (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/overview")) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";

            var routeStates = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                [_config.ComputerRoutePath] = new { id = "computer-mcp", mode = "in-process", state = "connected" }
            };
            foreach (var kv in _upstreams)
            {
                routeStates[kv.Key] = new
                {
                    id = kv.Value.Id,
                    mode = kv.Value.Mode,
                    state = kv.Value.State.ToString().ToLowerInvariant(),
                    lastError = kv.Value.LastError,
                };
            }

            return Results.Json(new
            {
                elevated = WindowTools.IsCurrentProcessElevated() == true,
                activeCalls = _computerServer.ActiveCallCount,
                health = new
                {
                    status = "ok",
                    version = "1.4.0",
                    uptimeSec = (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds,
                    listen = _config.Listen,
                    externalUrl = _config.ExternalUrl,
                    routes = routeStates,
                },
                tokens = _tokenMetrics.GetSnapshot(),
                pendingApprovals = _approvalQueue.ListAll().Count(r => r.Status == ApprovalStatus.Pending),
            });
        });

        app.MapGet("/api/approvals", (HttpContext ctx) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/approvals")) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(new
            {
                items = _approvalQueue.ListAll().Select(r => r.ToPublicView()).ToArray(),
            });
        });

        app.MapPost("/api/approvals/{id}/decide", async (HttpContext ctx, string id) =>
        {
            if (!AuthorizeLocalUiOrBearer(ctx, "/api/approvals", checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Content-Type must be application/json" });
                return;
            }
            JsonObject? body;
            try
            {
                body = await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject;
            }
            catch
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Invalid JSON body" });
                return;
            }
            bool approve = body?["approve"]?.GetValue<bool>() == true;
            bool ok = _approvalQueue.TryDecide(id, approve, decidedBy: "ui-api");
            if (!ok)
            {
                ctx.Response.StatusCode = StatusCodes.Status409Conflict;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Approval not found, expired, or already decided" });
                return;
            }
            await ctx.Response.WriteAsJsonAsync(new { ok = true, id, status = approve ? "approved" : "denied" });
        });

        // Mobile-friendly out-of-band approval page (strictly gated by per-record HMAC signature)
        app.MapGet("/ui/approve/{id}", (HttpContext ctx, string id) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            string? sig = ctx.Request.Query["sig"].FirstOrDefault();
            ApprovalRecord? rec = _approvalQueue.GetById(id);
            if (rec is null || !_approvalQueue.VerifySignature(id, sig))
            {
                return Results.Content(RenderApprovalHtml("无效或已过期的审批链接", "签名校验未通过或审批单不存在。", null, null, null), "text/html; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }
            return Results.Content(RenderApprovalHtml(rec.RiskLabel, $"工具：{rec.Tool}\n目录：{rec.Cwd}\n状态：{rec.Status}\n内容：{rec.Target}", rec.Id, sig, rec.Status), "text/html; charset=utf-8");
        });

        app.MapPost("/ui/approve/{id}", async (HttpContext ctx, string id) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            IFormCollection form = await ctx.Request.ReadFormAsync();
            string? sig = form["sig"].FirstOrDefault();
            string? decision = form["decision"].FirstOrDefault();
            if (!_approvalQueue.VerifySignature(id, sig))
            {
                return Results.Content(RenderApprovalHtml("签名校验失败", "拒绝执行未经签名的审批操作。", null, null, null), "text/html; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }
            bool approve = string.Equals(decision, "approve", StringComparison.OrdinalIgnoreCase);
            bool ok = _approvalQueue.TryDecide(id, approve, decidedBy: "mobile-link", signature: sig, requireSignature: true);
            string title = ok ? (approve ? "已允许执行（单次有效）" : "已拒绝该操作") : "审批单已失效或已处理";
            string body = ok
                ? (approve ? $"审批单 {id} 已批准，AI 重试原请求后将单次放行。" : $"审批单 {id} 已拒绝，AI 无法执行该操作。")
                : $"审批单 {id} 当前状态不可再次修改。";
            return Results.Content(RenderApprovalHtml(title, body, null, null, ok ? (approve ? ApprovalStatus.Approved : ApprovalStatus.Denied) : null), "text/html; charset=utf-8");
        });
    }

    private static string RenderApprovalHtml(string heading, string detail, string? id, string? sig, ApprovalStatus? status)
    {
        static string Esc(string s) => System.Net.WebUtility.HtmlEncode(s);
        string buttons = (id is not null && sig is not null && status == ApprovalStatus.Pending)
            ? $"""
              <form method="post" action="/ui/approve/{Esc(id)}" style="display:flex;gap:12px;margin-top:20px;">
                <input type="hidden" name="sig" value="{Esc(sig)}" />
                <button type="submit" name="decision" value="approve" style="flex:1;padding:14px;border:0;border-radius:10px;background:#16a34a;color:#fff;font-size:16px;font-weight:600;">允许执行</button>
                <button type="submit" name="decision" value="deny" style="flex:1;padding:14px;border:0;border-radius:10px;background:#dc2626;color:#fff;font-size:16px;font-weight:600;">拒绝</button>
              </form>
              """
            : string.Empty;
        return $$"""
            <!doctype html>
            <html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>ComputerMcp 审批</title>
            <style>body{margin:0;padding:20px;background:#0f172a;color:#e2e8f0;font-family:system-ui,-apple-system,sans-serif;}
            .card{max-width:520px;margin:24px auto;background:#1e293b;border:1px solid #334155;border-radius:14px;padding:20px;}
            h1{font-size:19px;margin:0 0 12px;}pre{white-space:pre-wrap;word-break:break-all;background:#0f172a;padding:12px;border-radius:8px;font-size:13px;line-height:1.5;}</style>
            </head><body><div class="card"><h1>{{Esc(heading)}}</h1><pre>{{Esc(detail)}}</pre>{{buttons}}</div></body></html>
            """;
    }

    internal static bool IsLoopbackHostName(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        return host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("::1", StringComparison.OrdinalIgnoreCase)
            || host.Equals("[::1]", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool HasReverseProxyHeaders(IHeaderDictionary headers) =>
        headers.ContainsKey("X-Forwarded-For")
        || headers.ContainsKey("X-Real-IP")
        || headers.ContainsKey("Forwarded");

    internal static bool IsDirectLoopbackRequest(HttpContext ctx)
    {
        if (ctx.Connection.RemoteIpAddress is not IPAddress remoteIp || !IPAddress.IsLoopback(remoteIp))
        {
            return false;
        }
        if (HasReverseProxyHeaders(ctx.Request.Headers))
        {
            return false;
        }
        if (!IsLoopbackHostName(ctx.Request.Host.Host))
        {
            return false;
        }
        return true;
    }

    private static readonly JsonSerializerOptions CaseInsensitiveJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    internal static bool HasJsonContentType(HttpContext ctx)
    {
        string? ct = ctx.Request.ContentType;
        return !string.IsNullOrWhiteSpace(ct)
            && ct.Contains("application/json", StringComparison.OrdinalIgnoreCase);
    }

    private bool AuthorizeLocalUiOrBearer(HttpContext ctx, string routePath, bool checkOrigin = false)
    {
        if (IsDirectLoopbackRequest(ctx))
        {
            if (checkOrigin && ctx.Request.Headers.TryGetValue("Origin", out var originVals))
            {
                string? origin = originVals.FirstOrDefault()?.Trim();
                // Fail closed on missing/blank/null/malformed/non-loopback Origin header
                if (string.IsNullOrWhiteSpace(origin)
                    || string.Equals(origin, "null", StringComparison.OrdinalIgnoreCase)
                    || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? originUri)
                    || !IsLoopbackHostName(originUri.Host))
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return false;
                }
            }
            return true;
        }

        // Non-loopback or reverse-proxied requests MUST carry a valid Bearer token
        return AuthorizeOrChallenge(ctx, routePath);
    }

    private bool AuthorizeOrChallenge(HttpContext ctx, string routePath)
    {
        if (_oauth.ValidateBearerToken(ctx.Request.Headers.Authorization.FirstOrDefault()))
        {
            return true;
        }

        string metaUrl = $"{_config.ExternalUrl}/.well-known/oauth-protected-resource{routePath}";
        ctx.Response.Headers["WWW-Authenticate"] = $"Bearer resource_metadata=\"{metaUrl}\"";
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return false;
    }

    private static void ApplyOAuthSecurityHeaders(HttpContext ctx)
    {
        ctx.Response.Headers["X-Frame-Options"] = "DENY";
        ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'";
        ctx.Response.Headers["Cache-Control"] = "no-store";
        ctx.Response.Headers["Pragma"] = "no-cache";
    }

    private bool AllowRate(string bucket, int maxRequests, TimeSpan window)
    {
        var q = _rateWindows.GetOrAdd(bucket, _ => new Queue<DateTimeOffset>());
        var now = DateTimeOffset.UtcNow;
        lock (q)
        {
            while (q.Count > 0 && now - q.Peek() > window) q.Dequeue();
            if (q.Count >= maxRequests) return false;
            q.Enqueue(now);
            return true;
        }
    }

    private bool IsLoginLockedOut(out int retrySeconds)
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

    private void RecordFailedLogin()
    {
        lock (_lockoutGate)
        {
            _consecutiveFailedLogins++;
            if (_consecutiveFailedLogins >= MaxFailedLogins)
            {
                _lockedUntilUtc = DateTimeOffset.UtcNow.Add(LoginLockoutDuration);
                _consecutiveFailedLogins = 0;
            }
        }
    }

    private void ResetFailedLogins()
    {
        lock (_lockoutGate)
        {
            _consecutiveFailedLogins = 0;
            _lockedUntilUtc = DateTimeOffset.MinValue;
        }
    }

    private void PruneSessions()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in _sessions)
        {
            if (now - kv.Value > SessionIdleTtl && _sessions.TryRemove(kv.Key, out _))
            {
                _computerServer.ClearSession(kv.Key);
            }
        }
        if (_sessions.Count > MaxSessions)
        {
            foreach (var old in _sessions.OrderBy(kv => kv.Value).Take(_sessions.Count - MaxSessions))
            {
                if (_sessions.TryRemove(old.Key, out _))
                {
                    _computerServer.ClearSession(old.Key);
                }
            }
        }
    }

    private IResult BuildProtectedResourceMetadata(string resourceUrl) => Results.Json(new
    {
        resource = resourceUrl,
        authorization_servers = new[] { _config.ExternalUrl },
        bearer_methods_supported = new[] { "header" },
    });

    private static string BuildAuthorizeHtml(string clientId, string redirectUri, string state, string challenge, string method, string csrfToken, string? error)
    {
        string errBlock = string.IsNullOrEmpty(error) ? string.Empty : $"<p style='color:#dc2626'>{WebUtility.HtmlEncode(error)}</p>";
        return $"""
            <!doctype html>
            <html lang="en">
            <head><meta charset="utf-8"><title>ComputerMcp Gateway Auth</title></head>
            <body style="font-family:system-ui,sans-serif;max-width:420px;margin:64px auto;padding:24px;border:1px solid #e5e7eb;border-radius:10px">
              <h2>ComputerMcp Gateway</h2>
              <p>Authorize MCP client <code>{WebUtility.HtmlEncode(clientId)}</code></p>
              {errBlock}
              <form method="post" action="/authorize">
                <input type="hidden" name="client_id" value="{WebUtility.HtmlEncode(clientId)}" />
                <input type="hidden" name="redirect_uri" value="{WebUtility.HtmlEncode(redirectUri)}" />
                <input type="hidden" name="state" value="{WebUtility.HtmlEncode(state)}" />
                <input type="hidden" name="code_challenge" value="{WebUtility.HtmlEncode(challenge)}" />
                <input type="hidden" name="code_challenge_method" value="{WebUtility.HtmlEncode(method)}" />
                <input type="hidden" name="csrf_token" value="{WebUtility.HtmlEncode(csrfToken)}" />
                <label>Gateway Password</label><br/>
                <input type="password" name="password" autofocus required style="width:100%;padding:8px;margin:8px 0 16px" />
                <button type="submit" style="padding:8px 18px">Authorize</button>
              </form>
            </body>
            </html>
            """;
    }

    private List<string> GetUpstreamRouteNames() =>
        _upstreams.Keys
            .Select(k => k.TrimStart('/'))
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private sealed class RefreshModelsRequest
    {
        public string? Channel { get; set; }
    }

    private sealed class NotifyRequest
    {
        public string? Title { get; set; }
        public string? Text { get; set; }
        public string? ChannelId { get; set; }
        public string? Event { get; set; }
        public Dictionary<string, string>? Vars { get; set; }
    }
}
