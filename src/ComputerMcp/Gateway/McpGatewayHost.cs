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
    private readonly StateStore _stateStore;
    private readonly AdminAuthService _adminAuth;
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
        _stateStore = StateStore.OpenInDataDir(config.DataDir);
        _stateStore.RunLegacyMigrations(config.DataDir, config.AuditLogPath);
        _adminAuth = new AdminAuthService(_stateStore);
        _oauth = new OAuthStore(config.DataDir, password, staticBearerToken, stateStore: _stateStore);
        _auditLogger = new Core.AuditLogger(config.AuditLogPath, serverId: "computer-mcp", origin: "remote", stateStore: _stateStore);
        _tokenMetrics = new TokenMetricsCollector(stateStore: _stateStore);
        _settings = new RuntimeSettings(Path.Combine(config.DataDir, "runtime-settings.json"), persistOnChange: true);
        if (setGlobalSettings)
        {
            RuntimeSettings.Current = _settings;
        }
        _envProbe = envProbe ?? EnvironmentProbe.Current;
        _strategyCache = new StrategyCache(stateStore: _stateStore);

        foreach (var route in config.Routes.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Path)))
        {
            var upAudit = new Core.AuditLogger(config.AuditLogPath, serverId: route.Id, origin: "remote", stateStore: _stateStore);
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

        _approvalQueue = new ApprovalQueue(
            approveUrlBuilder: req => $"{_config.ExternalUrl.TrimEnd('/')}/ui/approve/{req.Id}?sig={req.Signature}",
            stateStore: _stateStore);
        _approvalQueue.OnCreated += req =>
        {
            string link = $"{_config.ExternalUrl.TrimEnd('/')}/ui/approve/{req.Id}?sig={req.Signature}";
            string preview = Core.AuditLogger.RedactSensitiveText(req.Target.Length > 240 ? req.Target[..240] + "..." : req.Target);
            string? sourceLine = JobNotifier.FormatSourceLine(req.Attribution);
            string? workerLine = JobNotifier.FormatWorkerLine(req.Attribution);
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(sourceLine)) sb.AppendLine(sourceLine);
            sb.AppendLine($"风险: {req.RiskLabel}");
            sb.AppendLine($"工具: {req.Tool}");
            if (!string.IsNullOrEmpty(workerLine)) sb.AppendLine(workerLine);
            sb.AppendLine($"内容: {preview}");
            sb.AppendLine();
            sb.AppendLine("点此审批（5分钟有效）:");
            sb.Append(link);
            _ = Task.Run(() => _jobNotifier.SendAsync("ComputerMcp 待审批", sb.ToString(), eventName: "approval_required"));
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

    public StateStore StateStore => _stateStore;
    public AdminAuthService AdminAuth => _adminAuth;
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

            var routeStates = BuildRouteStates();

            return Results.Json(new
            {
                status = "ok",
                version = "1.7.0",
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
                version = "1.7.0",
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

        // 3. Multi-path Streamable HTTP MCP endpoints (explicit upstreams take precedence, then dynamic endpoint groups /{slug} & /{slug}/mcp)
        foreach (var kv in _upstreams)
        {
            MapMcpEndpoint(app, kv.Key, isInProcessComputer: false, upstream: kv.Value);
        }
        MapDynamicGroupEndpoints(app);

        app.Lifetime.ApplicationStopping.Register(() =>
        {
            _jobNotifier.Dispose();
            foreach (var up in _upstreams.Values) up.Dispose();
            _stateStore.Dispose();
        });

        return app;
    }

    private EndpointGroupConfig? ResolveActiveGroup(string rawSlug)
    {
        if (!EndpointGroupConfig.TryValidatePath(rawSlug, out string normPath, out _))
        {
            return null;
        }

        if (_upstreams.ContainsKey(normPath))
        {
            return null;
        }

        EndpointGroupConfig? configured = _settings.FindEndpointGroup(normPath);
        if (configured is not null)
        {
            return configured.Enabled ? configured : null;
        }

        if (string.Equals(normPath, EndpointGroupConfig.NormalizePath(_config.ComputerRoutePath), StringComparison.OrdinalIgnoreCase))
        {
            return new EndpointGroupConfig
            {
                Path = normPath,
                Name = "全能力端",
                Enabled = true,
                EnabledModules = [.. EndpointGroupConfig.ValidModules],
                DisabledTools = [],
                SafetyGuardEnabled = true,
                InjectWorkspaceRules = true,
                AllowedModelPools = [],
            };
        }

        return null;
    }

    private void MapDynamicGroupEndpoints(WebApplication app)
    {
        async Task HandlePost(HttpContext ctx, string slug)
        {
            EndpointGroupConfig? group = ResolveActiveGroup(slug);
            if (group is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                await ctx.Response.WriteAsJsonAsync(new { error = "endpoint_group_not_found" });
                return;
            }

            if (!AuthorizeOrChallenge(ctx, group.Path)) return;
            Interlocked.Increment(ref _totalRequests);
            PruneSessions();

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

            string? rpcMethod = msg["method"]?.GetValue<string>();
            string sessionId = ResolveSessionId(ctx, rpcMethod);
            _sessions[sessionId] = DateTimeOffset.UtcNow;
            ctx.Response.Headers["Mcp-Session-Id"] = sessionId;

            LogSessionProbeIfEnabled(ctx, group.Path, sessionId, msg);

            string? userAgent = ctx.Request.Headers.UserAgent.FirstOrDefault();
            JsonObject? resp = await _computerServer.HandleMessageAsync(
                msg,
                sessionId: sessionId,
                origin: "remote",
                group: group,
                userAgent: userAgent);

            if (resp is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status202Accepted;
                return;
            }

            ctx.Response.ContentType = "application/json; charset=utf-8";
            await ctx.Response.WriteAsync(resp.ToJsonString(), Encoding.UTF8);
        }

        async Task HandleGet(HttpContext ctx, string slug)
        {
            EndpointGroupConfig? group = ResolveActiveGroup(slug);
            if (group is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (!AuthorizeOrChallenge(ctx, group.Path)) return;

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
        }

        void HandleDelete(HttpContext ctx, string slug)
        {
            EndpointGroupConfig? group = ResolveActiveGroup(slug);
            if (group is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (!AuthorizeOrChallenge(ctx, group.Path)) return;
            string sessionId = ResolveSessionId(ctx);
            _sessions.TryRemove(sessionId, out _);
            _computerServer.ClearSession(sessionId);
            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
        }

        app.MapPost("/{slug}", HandlePost);
        app.MapGet("/{slug}", HandleGet);
        app.MapDelete("/{slug}", HandleDelete);
        app.MapPost("/{slug}/mcp", HandlePost);
        app.MapGet("/{slug}/mcp", HandleGet);
        app.MapDelete("/{slug}/mcp", HandleDelete);
    }

    private Dictionary<string, object> BuildRouteStates()
    {
        var routeStates = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (EndpointGroupConfig grp in _settings.EndpointGroups)
        {
            routeStates[grp.Path] = new
            {
                id = grp.Name,
                mode = "in-process",
                state = grp.Enabled ? "connected" : "disabled",
                modules = grp.EnabledModules,
                safetyGuardEnabled = grp.SafetyGuardEnabled,
                injectWorkspaceRules = grp.InjectWorkspaceRules,
            };
        }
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
        return routeStates;
    }

    private void MapMcpEndpoint(WebApplication app, string routePath, bool isInProcessComputer, IMcpUpstream? upstream)
    {
        app.MapPost(routePath, async (HttpContext ctx) =>
        {
            if (!AuthorizeOrChallenge(ctx, routePath)) return;
            Interlocked.Increment(ref _totalRequests);
            PruneSessions();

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

            string? rpcMethod = msg["method"]?.GetValue<string>();
            string sessionId = ResolveSessionId(ctx, rpcMethod);
            _sessions[sessionId] = DateTimeOffset.UtcNow;
            ctx.Response.Headers["Mcp-Session-Id"] = sessionId;

            if (isInProcessComputer)
            {
                LogSessionProbeIfEnabled(ctx, routePath, sessionId, msg);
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

    private static bool IsValidSessionId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 128) return false;
        foreach (char c in id)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c)) return false;
        }
        return true;
    }

    private string ResolveSessionId(HttpContext ctx, string? rpcMethod = null)
    {
        string explicitId = ctx.Request.Headers["Mcp-Session-Id"].FirstOrDefault()?.Trim() ?? string.Empty;
        if (IsValidSessionId(explicitId))
        {
            return explicitId;
        }

        // Every fresh MCP initialize handshake without an explicit Mcp-Session-Id receives
        // a distinct random session ID so concurrent conversations sharing one OAuth token
        // stay isolated (verified: Gemini Web & Antigravity echo Mcp-Session-Id on later calls).
        if (string.Equals(rpcMethod, "initialize", StringComparison.Ordinal))
        {
            return "sess_" + Guid.NewGuid().ToString("N")[..16];
        }

        // Fallback for truly stateless non-initialize requests that omit Mcp-Session-Id:
        // derive a stable per-token session key so workspace rule deduplication stays effective.
        string authHeader = ctx.Request.Headers.Authorization.FirstOrDefault() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(authHeader))
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(authHeader));
            return "tok_" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
        }

        return "sess_" + Guid.NewGuid().ToString("N")[..16];
    }

    private static readonly string[] SafeProbeHeaderNames =
    [
        "Mcp-Session-Id",
        "Mcp-Protocol-Version",
        "User-Agent",
        "X-Request-Id",
        "X-Correlation-Id",
        "Traceparent",
    ];

    private static readonly bool SessionProbeEnabled =
        string.Equals(Environment.GetEnvironmentVariable("COMPUTER_MCP_SESSION_PROBE"), "1", StringComparison.OrdinalIgnoreCase);

    private void LogSessionProbeIfEnabled(HttpContext ctx, string routePath, string sessionId, JsonObject msg)
    {
        if (!SessionProbeEnabled) return;

        string method = msg["method"]?.GetValue<string>() ?? "unknown";
        string? toolName = string.Equals(method, "tools/call", StringComparison.Ordinal)
            ? msg["params"]?["name"]?.GetValue<string>()
            : null;

        var headerNames = ctx.Request.Headers.Keys
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var safeHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in SafeProbeHeaderNames)
        {
            if (ctx.Request.Headers.TryGetValue(name, out var vals))
            {
                string value = vals.FirstOrDefault() ?? string.Empty;
                if (value.Length > 128) value = value[..128] + "...";
                safeHeaders[name] = value;
            }
        }

        string[] metaKeys = [];
        if (msg["params"]?["_meta"] is JsonObject metaObj)
        {
            metaKeys = metaObj.Select(kv => kv.Key)
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        string payload = JsonSerializer.Serialize(new
        {
            eventName = "session_probe",
            ts = DateTimeOffset.UtcNow,
            route = routePath,
            method,
            tool = toolName,
            sessionId,
            headerNames,
            safeHeaders,
            metaKeys,
        });
        try
        {
            string logDir = Path.GetDirectoryName(_config.AuditLogPath) ?? _config.DataDir;
            Directory.CreateDirectory(logDir);
            File.AppendAllText(Path.Combine(logDir, "session-probe.jsonl"), payload + "\n", Encoding.UTF8);
        }
        catch { }
    }

    private void MapSettingsUiRoutes(WebApplication app)
    {
        app.MapGet("/ui", (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Content(SettingsUiPage.Html, "text/html; charset=utf-8");
        });

        // --- v1.7.0: Control-Plane Single-Admin Auth API (/api/admin/auth/*) ---
        app.MapGet("/api/admin/auth/status", (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            bool isLoopback = IsDirectLoopbackRequest(ctx);
            bool requireLogin = _settings.RequireLoginOnLoopback;
            bool authenticated = TryValidateAdminSession(ctx, out string? username);
            return Results.Json(new
            {
                initialized = _adminAuth.IsInitialized,
                authenticated,
                username,
                isLoopback,
                requireLoginOnLoopback = requireLogin,
                authRequired = requireLogin || !isLoopback,
            });
        });

        app.MapPost("/api/admin/auth/setup", async (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!ValidateOriginIfPresent(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Forbidden: invalid Origin header." });
                return;
            }
            if (!IsDirectLoopbackRequest(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Initial admin setup must be performed from direct loopback." });
                return;
            }
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Content-Type must be application/json" });
                return;
            }
            AdminCredentialsRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<AdminCredentialsRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            if (body is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Empty payload" });
                return;
            }
            var (ok, err, token, exp) = _adminAuth.Setup(body.Username, body.Password);
            if (!ok)
            {
                ctx.Response.StatusCode = _adminAuth.IsInitialized ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = err });
                return;
            }
            AppendAdminSessionCookie(ctx, token!, exp);
            await ctx.Response.WriteAsJsonAsync(new { ok = true, username = _adminAuth.GetAdminUsername() });
        });

        app.MapPost("/api/admin/auth/login", async (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!ValidateOriginIfPresent(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Forbidden: invalid Origin header." });
                return;
            }
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Content-Type must be application/json" });
                return;
            }
            if (!AllowRate("admin-login", maxRequests: 20, window: TimeSpan.FromMinutes(1)))
            {
                ctx.Response.Headers["Retry-After"] = "60";
                ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "rate_limit_exceeded" });
                return;
            }
            AdminCredentialsRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<AdminCredentialsRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            var (ok, lockedOut, retrySec, err, token, username, exp) = _adminAuth.Login(body?.Username, body?.Password);
            if (!ok)
            {
                if (lockedOut)
                {
                    ctx.Response.Headers["Retry-After"] = Math.Max(1, retrySec).ToString();
                    ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                }
                else if (!_adminAuth.IsInitialized)
                {
                    ctx.Response.StatusCode = StatusCodes.Status409Conflict;
                }
                else
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                }
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = err });
                return;
            }
            AppendAdminSessionCookie(ctx, token!, exp);
            await ctx.Response.WriteAsJsonAsync(new { ok = true, username });
        });

        app.MapPost("/api/admin/auth/logout", (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!ValidateOriginIfPresent(ctx))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
            string? cookieVal = ctx.Request.Cookies[AdminAuthService.SessionCookieName];
            _adminAuth.Logout(cookieVal);
            ctx.Response.Cookies.Delete(AdminAuthService.SessionCookieName, new CookieOptions
            {
                Path = "/",
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = IsHttpsRequest(ctx),
            });
            return Results.Json(new { ok = true });
        });

        app.MapPost("/api/admin/auth/password", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Content-Type must be application/json" });
                return;
            }
            AdminPasswordChangeRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<AdminPasswordChangeRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            if (body is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Empty payload" });
                return;
            }
            string? curCookie = ctx.Request.Cookies[AdminAuthService.SessionCookieName];
            var (ok, err, newToken, exp) = _adminAuth.ChangePassword(body.CurrentPassword, body.NewPassword, curCookie);
            if (!ok)
            {
                ctx.Response.StatusCode = !_adminAuth.IsInitialized ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = err });
                return;
            }
            AppendAdminSessionCookie(ctx, newToken!, exp);
            await ctx.Response.WriteAsJsonAsync(new { ok = true });
        });

        app.MapGet("/api/settings", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(_settings.GetSnapshot());
        });

        app.MapPost("/api/settings", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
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
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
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
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(_envProbe.GetReport());
        });

        app.MapPost("/api/env/refresh", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(_envProbe.Refresh());
        });

        app.MapGet("/api/workers/overview", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(WorkerModelDiscovery.DiscoverChannels(_settings.WorkerPolicy, GetUpstreamRouteNames()));
        });

        app.MapPost("/api/workers/models/refresh", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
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

        // --- v1.6.0: Endpoint Groups API (/api/groups) ---
        app.MapGet("/api/groups", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            WorkerPolicySettings policy = _settings.WorkerPolicy;
            return Results.Json(new
            {
                groups = _settings.EndpointGroups,
                modules = EndpointGroupConfig.ValidModules,
                toolsByModule = _computerServer.GetToolsByModule(),
                modelPools = (policy.Tiers ?? WorkerPolicySettings.CreateDefaultTiers()).Select(t => new { name = t.Name, description = t.Description }).ToArray(),
                reservedPaths = EndpointGroupConfig.ReservedPaths,
            });
        });

        app.MapGet("/api/groups/export", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["Content-Disposition"] = "attachment; filename=\"endpoint-groups.json\"";
            string json = JsonSerializer.Serialize(_settings.EndpointGroups, PrettyJsonOpts);
            return Results.Content(json, "application/json; charset=utf-8");
        });

        app.MapPost("/api/groups/import", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { error = "Content-Type must be application/json" });
                return;
            }
            string rawBody;
            using (var sr = new StreamReader(ctx.Request.Body, Encoding.UTF8))
            {
                rawBody = await sr.ReadToEndAsync(ctx.RequestAborted);
            }
            try
            {
                string payload = rawBody;
                bool replace = false;
                if (JsonNode.Parse(rawBody) is JsonObject wrapper && wrapper.ContainsKey("groups"))
                {
                    payload = wrapper["groups"]!.ToJsonString();
                    replace = wrapper["replace"]?.GetValue<bool>() == true;
                }
                var imported = JsonSerializer.Deserialize<List<EndpointGroupConfig>>(payload, CaseInsensitiveJsonOpts)
                    ?? throw new ArgumentException("Groups payload must be a JSON array.");
                if (imported.Count == 0) throw new ArgumentException("Groups array cannot be empty.");

                List<EndpointGroupConfig> merged;
                if (replace)
                {
                    merged = imported;
                }
                else
                {
                    merged = _settings.EndpointGroups.ToList();
                    foreach (var g in imported)
                    {
                        if (!EndpointGroupConfig.TryValidatePath(g.Path, out string np, out string? pe))
                            throw new ArgumentException(pe ?? "Invalid group path");
                        if (_upstreams.ContainsKey(np))
                            throw new ArgumentException($"路径 '{np}' 已被上游路由占用");
                        g.Path = np;
                        int idx = merged.FindIndex(x => string.Equals(EndpointGroupConfig.NormalizePath(x.Path), np, StringComparison.OrdinalIgnoreCase));
                        if (idx >= 0) merged[idx] = g;
                        else merged.Add(g);
                    }
                }
                RuntimeSettingsData updated = _settings.ApplyPatch(new RuntimeSettingsPatch { EndpointGroups = merged }, validateStrict: true);
                await ctx.Response.WriteAsJsonAsync(new { ok = true, imported = imported.Count, groups = updated.EndpointGroups });
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
            }
        });

        app.MapPost("/api/groups", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { error = "Content-Type must be application/json" });
                return;
            }
            EndpointGroupConfig? incoming;
            try
            {
                incoming = await JsonSerializer.DeserializeAsync<EndpointGroupConfig>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            if (incoming is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = "Empty payload" });
                return;
            }
            if (!EndpointGroupConfig.TryValidatePath(incoming.Path, out string normPath, out string? pathErr))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = pathErr });
                return;
            }
            if (_upstreams.ContainsKey(normPath))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = $"路径 '{normPath}' 已被上游路由占用" });
                return;
            }
            incoming.Path = normPath;
            var groups = _settings.EndpointGroups.ToList();
            int existingIdx = groups.FindIndex(g => string.Equals(EndpointGroupConfig.NormalizePath(g.Path), normPath, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0) groups[existingIdx] = incoming;
            else groups.Add(incoming);

            try
            {
                RuntimeSettingsData updated = _settings.ApplyPatch(new RuntimeSettingsPatch { EndpointGroups = groups }, validateStrict: true);
                EndpointGroupConfig saved = updated.EndpointGroups.First(g => string.Equals(g.Path, normPath, StringComparison.OrdinalIgnoreCase));
                await ctx.Response.WriteAsJsonAsync(new { ok = true, group = saved, groups = updated.EndpointGroups });
            }
            catch (ArgumentException ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
            }
        });

        app.MapPut("/api/groups/{slug}", async (HttpContext ctx, string slug) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { error = "Content-Type must be application/json" });
                return;
            }
            if (!EndpointGroupConfig.TryValidatePath(slug, out string normPath, out string? pathErr))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = pathErr });
                return;
            }
            var groups = _settings.EndpointGroups.ToList();
            int existingIdx = groups.FindIndex(g => string.Equals(EndpointGroupConfig.NormalizePath(g.Path), normPath, StringComparison.OrdinalIgnoreCase));
            if (existingIdx < 0)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                await ctx.Response.WriteAsJsonAsync(new { error = $"未找到分组 '{normPath}'" });
                return;
            }
            EndpointGroupConfig? incoming;
            try
            {
                incoming = await JsonSerializer.DeserializeAsync<EndpointGroupConfig>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            if (incoming is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = "Empty payload" });
                return;
            }
            incoming.Path = normPath;
            groups[existingIdx] = incoming;
            try
            {
                RuntimeSettingsData updated = _settings.ApplyPatch(new RuntimeSettingsPatch { EndpointGroups = groups }, validateStrict: true);
                EndpointGroupConfig saved = updated.EndpointGroups.First(g => string.Equals(g.Path, normPath, StringComparison.OrdinalIgnoreCase));
                await ctx.Response.WriteAsJsonAsync(new { ok = true, group = saved, groups = updated.EndpointGroups });
            }
            catch (ArgumentException ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/groups/{slug}", (HttpContext ctx, string slug) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            string normPath = EndpointGroupConfig.NormalizePath(slug);
            if (string.Equals(normPath, "/computer", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = "默认主端点 /computer 不可删除，可通过编辑禁用其模块或开关。" });
            }
            var groups = _settings.EndpointGroups.ToList();
            int removed = groups.RemoveAll(g => string.Equals(EndpointGroupConfig.NormalizePath(g.Path), normPath, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
            {
                return Results.NotFound(new { error = $"未找到分组 '{normPath}'" });
            }
            RuntimeSettingsData updated = _settings.ApplyPatch(new RuntimeSettingsPatch { EndpointGroups = groups }, validateStrict: true);
            return Results.Json(new { ok = true, deleted = normPath, groups = updated.EndpointGroups });
        });

        // --- v1.6.0: Custom Named Model Pools API (/api/workers/pools) ---
        app.MapGet("/api/workers/pools", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            var policy = _settings.WorkerPolicy;
            return Results.Json(new { pools = policy.Tiers ?? WorkerPolicySettings.CreateDefaultTiers() });
        });

        app.MapGet("/api/workers/pools/export", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["Content-Disposition"] = "attachment; filename=\"model-pools.json\"";
            var policy = _settings.WorkerPolicy;
            string json = JsonSerializer.Serialize(policy.Tiers ?? WorkerPolicySettings.CreateDefaultTiers(), PrettyJsonOpts);
            return Results.Content(json, "application/json; charset=utf-8");
        });

        app.MapPost("/api/workers/pools/import", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { error = "Content-Type must be application/json" });
                return;
            }
            string rawBody;
            using (var sr = new StreamReader(ctx.Request.Body, Encoding.UTF8))
            {
                rawBody = await sr.ReadToEndAsync(ctx.RequestAborted);
            }
            try
            {
                string payload = rawBody;
                bool replace = false;
                if (JsonNode.Parse(rawBody) is JsonObject wrapper && wrapper.ContainsKey("pools"))
                {
                    payload = wrapper["pools"]!.ToJsonString();
                    replace = wrapper["replace"]?.GetValue<bool>() == true;
                }
                var incoming = JsonSerializer.Deserialize<List<PoolUpsertRequest>>(payload, CaseInsensitiveJsonOpts)
                    ?? throw new ArgumentException("Pools payload must be a JSON array.");
                if (incoming.Count == 0) throw new ArgumentException("Pools array cannot be empty.");

                WorkerPolicySettings policy = _settings.WorkerPolicy;
                var tiers = replace ? new List<WorkerTierRoute>() : (policy.Tiers ?? WorkerPolicySettings.CreateDefaultTiers()).ToList();
                int count = 0;
                foreach (var item in incoming)
                {
                    string poolName = (item?.Name ?? string.Empty).Trim().ToLowerInvariant();
                    if (!IsValidPoolName(poolName))
                        throw new ArgumentException($"无效模型池名称: '{item?.Name}'");
                    var route = new WorkerTierRoute(poolName, (item?.Description ?? string.Empty).Trim(), NormalizePoolTargets(item?.Targets));
                    int idx = tiers.FindIndex(t => string.Equals(t.Name, poolName, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0) tiers[idx] = route;
                    else tiers.Add(route);
                    count++;
                }
                policy.Tiers = tiers;
                RuntimeSettingsData updated = _settings.ApplyPatch(new RuntimeSettingsPatch { WorkerPolicy = policy }, validateStrict: true);
                await ctx.Response.WriteAsJsonAsync(new { ok = true, imported = count, pools = updated.WorkerPolicy.Tiers });
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
            }
        });

        app.MapPost("/api/workers/pools", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { error = "Content-Type must be application/json" });
                return;
            }
            PoolUpsertRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<PoolUpsertRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            string poolName = (body?.Name ?? string.Empty).Trim().ToLowerInvariant();
            if (!IsValidPoolName(poolName))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = "无效模型池名称（仅允许小写字母/数字开头，含 a-z0-9_-，长度 1-48）" });
                return;
            }
            var route = new WorkerTierRoute(poolName, (body?.Description ?? string.Empty).Trim(), NormalizePoolTargets(body?.Targets));
            WorkerPolicySettings policy = _settings.WorkerPolicy;
            var tiers = (policy.Tiers ?? WorkerPolicySettings.CreateDefaultTiers()).ToList();
            int idx = tiers.FindIndex(t => string.Equals(t.Name, poolName, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) tiers[idx] = route;
            else tiers.Add(route);
            policy.Tiers = tiers;
            RuntimeSettingsData updated = _settings.ApplyPatch(new RuntimeSettingsPatch { WorkerPolicy = policy }, validateStrict: true);
            await ctx.Response.WriteAsJsonAsync(new { ok = true, pool = route, pools = updated.WorkerPolicy.Tiers });
        });

        app.MapPut("/api/workers/pools/{name}", async (HttpContext ctx, string name) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { error = "Content-Type must be application/json" });
                return;
            }
            string poolName = name.Trim().ToLowerInvariant();
            WorkerPolicySettings policy = _settings.WorkerPolicy;
            var tiers = (policy.Tiers ?? WorkerPolicySettings.CreateDefaultTiers()).ToList();
            int idx = tiers.FindIndex(t => string.Equals(t.Name, poolName, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                await ctx.Response.WriteAsJsonAsync(new { error = $"未找到模型池 '{poolName}'" });
                return;
            }
            PoolUpsertRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<PoolUpsertRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            var route = new WorkerTierRoute(poolName, (body?.Description ?? string.Empty).Trim(), NormalizePoolTargets(body?.Targets));
            tiers[idx] = route;
            policy.Tiers = tiers;
            RuntimeSettingsData updated = _settings.ApplyPatch(new RuntimeSettingsPatch { WorkerPolicy = policy }, validateStrict: true);
            await ctx.Response.WriteAsJsonAsync(new { ok = true, pool = route, pools = updated.WorkerPolicy.Tiers });
        });

        app.MapDelete("/api/workers/pools/{name}", (HttpContext ctx, string name) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            string poolName = name.Trim().ToLowerInvariant();
            WorkerPolicySettings policy = _settings.WorkerPolicy;
            var tiers = (policy.Tiers ?? WorkerPolicySettings.CreateDefaultTiers()).ToList();
            int idx = tiers.FindIndex(t => string.Equals(t.Name, poolName, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                return Results.NotFound(new { error = $"未找到模型池 '{poolName}'" });
            }
            if (tiers.Count <= 1)
            {
                return Results.BadRequest(new { error = "至少需要保留一个模型池" });
            }
            tiers.RemoveAt(idx);
            policy.Tiers = tiers;
            RuntimeSettingsData updated = _settings.ApplyPatch(new RuntimeSettingsPatch { WorkerPolicy = policy }, validateStrict: true);
            return Results.Json(new { ok = true, deleted = poolName, pools = updated.WorkerPolicy.Tiers });
        });

        // --- v1.6.0: StrategyCache v2 Decision Table API (/api/strategy/*) ---
        app.MapGet("/api/strategy", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            string? q = ctx.Request.Query["q"].FirstOrDefault();
            var items = _strategyCache.GetProfileViews(q);
            return Results.Json(new
            {
                count = items.Count,
                total = _strategyCache.ProfileCount,
                knownMethods = StrategyCache.AllKnownMethods,
                items,
            });
        });

        app.MapPost("/api/strategy/pin", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { error = "Content-Type must be application/json" });
                return;
            }
            StrategyPinRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<StrategyPinRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            if (body is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = "Empty payload" });
                return;
            }
            try
            {
                WindowStrategyProfile profile = !string.IsNullOrWhiteSpace(body.Key)
                    ? _strategyCache.SetLockedMethodByKey(body.Key, body.LockedMethod)
                    : _strategyCache.SetLockedMethod(body.ProcessName, body.WindowClass, body.ControlType, body.LockedMethod);
                string key = StrategyCache.BuildKey(profile.ProcessName, profile.WindowClass, profile.ControlType);
                await ctx.Response.WriteAsJsonAsync(new { ok = true, key, lockedMethod = profile.LockedMethod });
            }
            catch (ArgumentException ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
            }
        });

        app.MapPost("/api/strategy/reset", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            StrategyResetRequest? body = null;
            if (HasJsonContentType(ctx))
            {
                try
                {
                    body = await JsonSerializer.DeserializeAsync<StrategyResetRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
                }
                catch (Exception ex)
                {
                    ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await ctx.Response.WriteAsJsonAsync(new { error = $"Invalid JSON: {ex.Message}" });
                    return;
                }
            }
            if (body is not null && !string.IsNullOrWhiteSpace(body.Key))
            {
                bool removed = _strategyCache.ResetEntry(body.Key);
                await ctx.Response.WriteAsJsonAsync(new { ok = true, cleared = removed ? 1 : 0, key = body.Key });
                return;
            }
            if (body?.All == true || body is null || string.IsNullOrWhiteSpace(body.Key))
            {
                int cleared = _strategyCache.Clear();
                await ctx.Response.WriteAsJsonAsync(new { ok = true, cleared });
            }
        });

        app.MapGet("/api/strategy/export", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["Content-Disposition"] = "attachment; filename=\"strategy-cache.json\"";
            return Results.Content(_strategyCache.ExportJson(), "application/json; charset=utf-8");
        });

        app.MapPost("/api/strategy/import", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { error = "Content-Type must be application/json" });
                return;
            }
            string rawBody;
            using (var sr = new StreamReader(ctx.Request.Body, Encoding.UTF8))
            {
                rawBody = await sr.ReadToEndAsync(ctx.RequestAborted);
            }
            try
            {
                string importPayload = rawBody;
                bool replace = false;
                if (JsonNode.Parse(rawBody) is JsonObject wrapper)
                {
                    if (wrapper.ContainsKey("json") && wrapper["json"] is JsonValue jsonVal && jsonVal.TryGetValue<string>(out string? innerJson))
                    {
                        importPayload = innerJson;
                        replace = wrapper["replace"]?.GetValue<bool>() == true;
                    }
                    else if (wrapper.ContainsKey("profiles") && wrapper["profiles"] is JsonObject profilesObj)
                    {
                        importPayload = profilesObj.ToJsonString();
                        replace = wrapper["replace"]?.GetValue<bool>() == true;
                    }
                }
                int imported = _strategyCache.ImportJson(importPayload, replace);
                await ctx.Response.WriteAsJsonAsync(new { ok = true, imported, total = _strategyCache.ProfileCount });
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
            }
        });

        // --- v1.6.0: Recent Audit / Block Summary API (/api/audit/recent) ---
        app.MapGet("/api/audit/recent", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            int limit = 40;
            if (int.TryParse(ctx.Request.Query["limit"].FirstOrDefault(), out int parsedLimit))
            {
                limit = Math.Clamp(parsedLimit, 1, 100);
            }
            return Results.Json(ReadRecentAuditSummary(limit));
        });

        // --- Phase 12: Background Jobs API & Page (/api/jobs, /ui/jobs) ---
        app.MapGet("/api/jobs", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(_jobManager.ListJobs());
        });

        app.MapGet("/api/jobs/{jobId}", (HttpContext ctx, string jobId) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            int tailLines = 120;
            if (int.TryParse(ctx.Request.Query["tailLines"].FirstOrDefault(), out int parsedTail))
            {
                tailLines = Math.Clamp(parsedTail, 10, 500);
            }
            try
            {
                object status = _jobManager.GetJobStatus(jobId, tailLines);
                string json = JsonSerializer.Serialize(status);
                if (json.Contains("\"status\":\"not_found\"", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Json(status, statusCode: StatusCodes.Status404NotFound);
                }
                return Results.Content(json, "application/json; charset=utf-8");
            }
            catch (Exception ex) when (ex is KeyNotFoundException or ArgumentException)
            {
                return Results.NotFound(new { error = ex.Message, jobId, status = "not_found" });
            }
        });

        app.MapPost("/api/jobs/{jobId}/kill", (HttpContext ctx, string jobId) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            try
            {
                object result = _jobManager.KillJob(jobId);
                string json = JsonSerializer.Serialize(result);
                if (json.Contains("\"status\":\"not_found\"", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Json(result, statusCode: StatusCodes.Status404NotFound);
                }
                return Results.Content(json, "application/json; charset=utf-8");
            }
            catch (Exception ex) when (ex is KeyNotFoundException or ArgumentException)
            {
                return Results.NotFound(new { error = ex.Message, jobId, status = "not_found" });
            }
        });

        app.MapGet("/ui/jobs", (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Content(RenderJobsHtml(), "text/html; charset=utf-8");
        });

        app.MapGet("/api/processes", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";

            bool windowedOnly = string.Equals(ctx.Request.Query["windowed"].FirstOrDefault(), "1", StringComparison.Ordinal)
                || string.Equals(ctx.Request.Query["windowed"].FirstOrDefault(), "true", StringComparison.OrdinalIgnoreCase);
            string? q = ctx.Request.Query["q"].FirstOrDefault()?.Trim();
            int limit = 200;
            if (int.TryParse(ctx.Request.Query["limit"].FirstOrDefault(), out int parsedLimit))
            {
                limit = Math.Clamp(parsedLimit, 1, 500);
            }

            int selfPid = Environment.ProcessId;
            var items = new List<object>();
            foreach (System.Diagnostics.Process proc in System.Diagnostics.Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        string title = string.Empty;
                        try { title = proc.MainWindowTitle ?? string.Empty; } catch { }
                        if (windowedOnly && string.IsNullOrWhiteSpace(title)) continue;

                        string name = proc.ProcessName;
                        if (!string.IsNullOrEmpty(q) &&
                            !name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                            !title.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                            !proc.Id.ToString().Contains(q, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        long memBytes = 0;
                        try { memBytes = proc.WorkingSet64; } catch { }
                        string? startedAt = null;
                        try { startedAt = proc.StartTime.ToUniversalTime().ToString("o"); } catch { }

                        items.Add(new
                        {
                            pid = proc.Id,
                            name,
                            windowTitle = title,
                            memoryMb = Math.Round(memBytes / (1024.0 * 1024.0), 1),
                            startedAt,
                            isSelf = proc.Id == selfPid
                        });
                    }
                    catch
                    {
                        // Ignore inaccessible / exited processes
                    }
                }
            }

            var ordered = items
                .OrderByDescending(x => !string.IsNullOrWhiteSpace((string?)x.GetType().GetProperty("windowTitle")?.GetValue(x)))
                .ThenByDescending(x => (double)(x.GetType().GetProperty("memoryMb")?.GetValue(x) ?? 0.0))
                .Take(limit)
                .ToList();

            return Results.Json(new { count = ordered.Count, items = ordered });
        });

        app.MapPost("/api/processes/{pid:int}/kill", (HttpContext ctx, int pid) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";

            if (pid <= 4 || pid == Environment.ProcessId)
            {
                return Results.BadRequest(new { ok = false, error = "Cannot terminate system or gateway process" });
            }

            try
            {
                using System.Diagnostics.Process proc = System.Diagnostics.Process.GetProcessById(pid);
                string name = proc.ProcessName;
                proc.Kill(entireProcessTree: true);
                return Results.Json(new { ok = true, pid, name });
            }
            catch (ArgumentException)
            {
                return Results.NotFound(new { ok = false, error = "Process not found", pid });
            }
            catch (Exception ex)
            {
                return Results.Json(new { ok = false, error = ex.Message, pid }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        // --- Phase 12: Log Tail & Icon Library API (/api/logs, /api/icons) ---
        app.MapGet("/api/logs", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";

            string rawSource = (ctx.Request.Query["source"].FirstOrDefault() ?? "audit").Trim().ToLowerInvariant();
            if (rawSource is not ("audit" or "gateway"))
            {
                return Results.BadRequest(new { error = "Invalid source. Allowed values: audit, gateway" });
            }

            int limit = 100;
            if (int.TryParse(ctx.Request.Query["limit"].FirstOrDefault(), out int parsedLimit))
            {
                limit = Math.Clamp(parsedLimit, 1, 500);
            }

            string? query = ctx.Request.Query["q"].FirstOrDefault();
            string? filter = string.IsNullOrWhiteSpace(query) ? null : query.Trim();

            return Results.Json(ReadLogTail(rawSource, limit, filter));
        });

        app.MapGet("/api/icons", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            var items = IconMatcher.ListIcons();
            return Results.Json(new
            {
                count = items.Count,
                items,
            });
        });

        app.MapPost("/api/icons", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Content-Type must be application/json" });
                return;
            }

            IconUploadRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<IconUploadRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = $"Invalid JSON: {ex.Message}" });
                return;
            }

            string name = (body?.Name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "图标名称不能为空" });
                return;
            }

            string? rawPayload = !string.IsNullOrWhiteSpace(body?.DataUri) ? body!.DataUri : body?.Base64;
            if (!TryDecodeIconPng(rawPayload, out byte[]? pngBytes, out string? decodeErr))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = decodeErr ?? "无效的 PNG base64 数据" });
                return;
            }

            try
            {
                var item = IconMatcher.SaveCustomIcon(name, pngBytes!);
                await ctx.Response.WriteAsJsonAsync(new { ok = true, item });
            }
            catch (ArgumentException ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = ex.Message });
            }
        });

        app.MapDelete("/api/icons/{name}", (HttpContext ctx, string name) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";

            string decodedName = Uri.UnescapeDataString(name ?? string.Empty);
            if (string.IsNullOrWhiteSpace(decodedName))
            {
                return Results.BadRequest(new { ok = false, error = "图标名称不能为空" });
            }
            if (IconMatcher.BuiltInIcons.Contains(decodedName, StringComparer.Ordinal))
            {
                return Results.BadRequest(new { ok = false, error = $"不能删除内置图标 '{decodedName}'" });
            }

            try
            {
                bool deleted = IconMatcher.DeleteCustomIcon(decodedName);
                if (!deleted)
                {
                    return Results.NotFound(new { ok = false, error = $"未找到自定义图标 '{decodedName}'" });
                }
                return Results.Json(new { ok = true, deleted = true });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { ok = false, error = ex.Message });
            }
        });

        app.MapGet("/api/overview", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";

            var routeStates = BuildRouteStates();

            return Results.Json(new
            {
                elevated = WindowTools.IsCurrentProcessElevated() == true,
                activeCalls = _computerServer.ActiveCallCount,
                health = new
                {
                    status = "ok",
                    version = "1.7.0",
                    uptimeSec = (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds,
                    listen = _config.Listen,
                    externalUrl = _config.ExternalUrl,
                    routes = routeStates,
                },
                tokens = _tokenMetrics.GetSnapshot(),
                pendingApprovals = _approvalQueue.ListAll().Count(r => r.Status == ApprovalStatus.Pending),
                groups = _settings.EndpointGroups,
                oauth = new
                {
                    passwordConfigured = _oauth.PasswordConfigured,
                    registeredClients = _oauth.RegisteredClientCount,
                    activeTokens = _oauth.ActiveTokenCount,
                    activeSessions = _sessions.Count,
                },
            });
        });

        app.MapGet("/api/approvals", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Json(new
            {
                items = _approvalQueue.ListAll().Select(r => r.ToPublicView()).ToArray(),
            });
        });

        app.MapPost("/api/approvals/{id}/decide", async (HttpContext ctx, string id) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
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

    private static string RenderJobsHtml() => """
<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width,initial-scale=1" />
  <title>任务</title>
  <style>
    :root { --bg:#0f1115; --card:#171a21; --border:#2a2f3a; --text:#e6e9ef; --muted:#9aa3b2; --accent:#4c8dff; --ok:#2ea043; --err:#e5534b; --warn:#d29922; }
    * { box-sizing: border-box; }
    body { margin:0; font:14px/1.5 -apple-system,BlinkMacSystemFont,"Segoe UI",Roboto,sans-serif; background:var(--bg); color:var(--text); }
    header { display:flex; align-items:center; justify-content:space-between; gap:12px; padding:14px 20px; border-bottom:1px solid var(--border); background:var(--card); flex-wrap:wrap; }
    header h1 { margin:0; font-size:16px; }
    .actions { display:flex; align-items:center; gap:8px; flex-wrap:wrap; }
    .btn { padding:6px 12px; border-radius:7px; border:1px solid var(--border); background:#222630; color:var(--text); cursor:pointer; text-decoration:none; font-size:13px; }
    .btn:hover { background:#2b303c; }
    .btn.active { border-color:var(--accent); background:rgba(76,141,255,.16); color:#fff; }
    .btn.danger { background:#3c1f22; border-color:#6b2d34; color:#ff9ea3; }
    .btn.danger:hover { background:#51272b; }
    input[type=text] { padding:6px 10px; border-radius:7px; border:1px solid var(--border); background:#11141a; color:var(--text); font-size:13px; }
    main { max-width:1180px; margin:18px auto; padding:0 16px; display:grid; gap:14px; }
    .tabs { display:flex; gap:8px; align-items:center; }
    .card { background:var(--card); border:1px solid var(--border); border-radius:10px; padding:14px; }
    .card-head { display:flex; align-items:center; justify-content:space-between; gap:10px; margin-bottom:10px; flex-wrap:wrap; }
    .muted { color:var(--muted); font-size:12px; }
    .badge { display:inline-block; padding:2px 8px; border-radius:999px; font-size:11px; border:1px solid var(--border); background:#222630; }
    .badge.ok { color:#7ee787; border-color:rgba(46,160,67,.45); background:rgba(46,160,67,.12); }
    .badge.err { color:#ffa198; border-color:rgba(229,83,75,.45); background:rgba(229,83,75,.12); }
    .badge.run { color:#e3b341; border-color:rgba(210,153,34,.45); background:rgba(210,153,34,.12); }
    table { width:100%; border-collapse:collapse; font-size:13px; }
    th, td { text-align:left; padding:8px 10px; border-bottom:1px solid var(--border); vertical-align:top; }
    th { color:var(--muted); font-weight:500; }
    tr.selected { background:rgba(76,141,255,.1); }
    tr:hover { background:rgba(255,255,255,.03); }
    tbody#jobsBody tr { cursor:pointer; }
    .mono { font-family:ui-monospace,Consolas,monospace; font-size:12px; }
    pre { margin:6px 0 0; padding:10px; background:#0b0d11; border:1px solid var(--border); border-radius:8px; max-height:280px; overflow:auto; white-space:pre-wrap; word-break:break-word; font-family:ui-monospace,Consolas,monospace; font-size:12px; }
    .hide { display:none; }
    .warn-box { padding:8px 10px; border-radius:8px; background:rgba(229,83,75,.12); border:1px solid rgba(229,83,75,.4); color:#ffa198; margin-bottom:10px; }
  </style>
</head>
<body>
  <header>
    <div class="actions">
      <a class="btn" href="/ui" id="backLink">返回控制台</a>
      <h1 id="pageTitle">任务</h1>
      <div class="tabs">
        <button class="btn active" id="tabJobsBtn" onclick="setTab('jobs')"><span id="lblTabJobs">正在执行的任务</span> <span id="jobCount" class="badge">0</span></button>
        <button class="btn" id="tabProcsBtn" onclick="setTab('procs')"><span id="lblTabProcs">打开的进程</span> <span id="procCount" class="badge">0</span></button>
      </div>
    </div>
    <div class="actions">
      <label class="muted"><input id="autoRefresh" type="checkbox" checked /> <span id="lblAuto">自动刷新</span></label>
      <button class="btn" id="btnRefresh" onclick="refreshCurrent()">刷新</button>
      <button class="btn" id="btnLang" onclick="toggleLang()">EN</button>
    </div>
  </header>
  <main>
    <div id="errBox" class="warn-box hide"></div>

    <section id="paneJobs" class="card">
      <div class="card-head">
        <label class="muted"><input id="showHistory" type="checkbox" onchange="renderJobs()" /> <span id="lblHistory">显示已结束</span></label>
      </div>
      <div style="overflow-x:auto">
        <table>
          <thead>
            <tr>
              <th id="thId">ID</th>
              <th id="thStatus">状态</th>
              <th id="thLabel">命令</th>
              <th id="thCwd">目录</th>
              <th id="thStarted">开始时间</th>
              <th id="thAct">操作</th>
            </tr>
          </thead>
          <tbody id="jobsBody"><tr><td colspan="6" class="muted">暂无任务</td></tr></tbody>
        </table>
      </div>
    </section>

    <section id="detailCard" class="card hide">
      <div class="card-head">
        <div>
          <strong class="mono" id="detId"></strong>
          <span id="detStatus" class="badge" style="margin-left:8px"></span>
        </div>
        <button id="detKill" class="btn danger hide" onclick="killJob(selectedId)">终止</button>
      </div>
      <div class="muted">stdout</div>
      <pre id="detStdout"></pre>
      <div class="muted" style="margin-top:10px">stderr</div>
      <pre id="detStderr"></pre>
    </section>

    <section id="paneProcs" class="card hide">
      <div class="card-head">
        <div class="actions">
          <input id="procQuery" type="text" placeholder="名称 / 标题 / PID" oninput="scheduleProcSearch()" />
          <label class="muted"><input id="windowedOnly" type="checkbox" onchange="loadProcs()" /> <span id="lblWindowed">只看有窗口的</span></label>
        </div>
      </div>
      <div style="overflow-x:auto">
        <table>
          <thead>
            <tr>
              <th>PID</th>
              <th id="thProcName">进程</th>
              <th id="thWinTitle">窗口标题</th>
              <th id="thMem">内存</th>
              <th id="thProcAct">操作</th>
            </tr>
          </thead>
          <tbody id="procsBody"><tr><td colspan="5" class="muted">暂无进程</td></tr></tbody>
        </table>
      </div>
    </section>
  </main>
  <script>
    const T = {
      zh: {
        back:'返回控制台', title:'任务', tabJobs:'正在执行的任务', tabProcs:'打开的进程',
        auto:'自动刷新', refresh:'刷新', history:'显示已结束', windowed:'只看有窗口的',
        id:'ID', status:'状态', label:'命令', cwd:'目录', started:'开始时间', act:'操作',
        procName:'进程', winTitle:'窗口标题', mem:'内存', phProc:'名称 / 标题 / PID',
        emptyJobs:'暂无任务', emptyProcs:'暂无进程', kill:'终止', view:'详情', self:'自身',
        confirmKillJob:'终止任务 ', confirmKillProc:'结束进程 ', lang:'EN'
      },
      en: {
        back:'Console', title:'Jobs', tabJobs:'Running Jobs', tabProcs:'Open Processes',
        auto:'Auto refresh', refresh:'Refresh', history:'Show finished', windowed:'Windowed only',
        id:'ID', status:'Status', label:'Command', cwd:'Directory', started:'Started', act:'Actions',
        procName:'Process', winTitle:'Window Title', mem:'Memory', phProc:'Name / Title / PID',
        emptyJobs:'No jobs', emptyProcs:'No processes', kill:'Kill', view:'View', self:'Self',
        confirmKillJob:'Kill job ', confirmKillProc:'Kill process ', lang:'中文'
      }
    };
    let lang = localStorage.getItem('cmcp_lang') || ((navigator.language||'').toLowerCase().startsWith('zh') ? 'zh' : 'en');
    if (!T[lang]) lang = 'zh';
    let curTab = 'jobs';
    let selectedId = null;
    let jobs = [];
    let procs = [];
    let procTimer = null;
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
    function tr(k) { return T[lang][k] || k; }
    function applyLang() {
      document.documentElement.lang = lang === 'zh' ? 'zh-CN' : 'en';
      document.title = tr('title');
      document.getElementById('backLink').textContent = tr('back');
      document.getElementById('pageTitle').textContent = tr('title');
      document.getElementById('lblTabJobs').textContent = tr('tabJobs');
      document.getElementById('lblTabProcs').textContent = tr('tabProcs');
      document.getElementById('lblAuto').textContent = tr('auto');
      document.getElementById('btnRefresh').textContent = tr('refresh');
      document.getElementById('btnLang').textContent = tr('lang');
      document.getElementById('lblHistory').textContent = tr('history');
      document.getElementById('lblWindowed').textContent = tr('windowed');
      document.getElementById('procQuery').placeholder = tr('phProc');
      document.getElementById('thId').textContent = tr('id');
      document.getElementById('thStatus').textContent = tr('status');
      document.getElementById('thLabel').textContent = tr('label');
      document.getElementById('thCwd').textContent = tr('cwd');
      document.getElementById('thStarted').textContent = tr('started');
      document.getElementById('thAct').textContent = tr('act');
      document.getElementById('thProcName').textContent = tr('procName');
      document.getElementById('thWinTitle').textContent = tr('winTitle');
      document.getElementById('thMem').textContent = tr('mem');
      document.getElementById('thProcAct').textContent = tr('act');
      document.getElementById('detKill').textContent = tr('kill');
      renderJobs();
      renderProcs();
    }
    function toggleLang() {
      lang = lang === 'zh' ? 'en' : 'zh';
      localStorage.setItem('cmcp_lang', lang);
      applyLang();
    }
    function setTab(tab) {
      curTab = tab;
      document.getElementById('tabJobsBtn').classList.toggle('active', tab === 'jobs');
      document.getElementById('tabProcsBtn').classList.toggle('active', tab === 'procs');
      document.getElementById('paneJobs').classList.toggle('hide', tab !== 'jobs');
      document.getElementById('detailCard').classList.toggle('hide', tab !== 'jobs' || !selectedId);
      document.getElementById('paneProcs').classList.toggle('hide', tab !== 'procs');
      refreshCurrent();
    }
    function refreshCurrent() {
      if (curTab === 'procs') return loadProcs();
      return loadJobs();
    }
    function badgeCls(st) {
      if (st === 'running') return 'badge run';
      if (st === 'completed') return 'badge ok';
      return 'badge err';
    }
    function showErr(msg) {
      const err = document.getElementById('errBox');
      if (!msg) { err.classList.add('hide'); err.textContent = ''; return; }
      err.textContent = msg;
      err.classList.remove('hide');
    }
    async function loadJobs() {
      showErr('');
      try {
        const res = await fetch('/api/jobs', { credentials:'same-origin' });
        if (!res.ok) throw new Error('HTTP ' + res.status);
        const data = await res.json();
        jobs = Array.isArray(data?.jobs) ? data.jobs : [];
        const runningCount = jobs.filter(j => j.status === 'running').length;
        document.getElementById('jobCount').textContent = String(runningCount);
        renderJobs();
        if (selectedId && curTab === 'jobs') await loadDetail(selectedId);
      } catch (e) {
        showErr(String(e?.message || e));
      }
    }
    function renderJobs() {
      const body = document.getElementById('jobsBody');
      const showHist = document.getElementById('showHistory').checked;
      const list = showHist ? jobs : jobs.filter(j => j.status === 'running');
      if (!list.length) {
        body.innerHTML = `<tr><td colspan="6" class="muted">${esc(tr('emptyJobs'))}</td></tr>`;
        return;
      }
      body.innerHTML = list.map(j => {
        const active = j.status === 'running';
        const ts = String(j.startedAt || '').replace('T', ' ').slice(0, 19);
        const sel = j.jobId === selectedId ? ' class="selected"' : '';
        return `<tr${sel} onclick="selectJob('${esc(j.jobId)}')">
          <td class="mono">${esc(j.jobId)}</td>
          <td><span class="${badgeCls(j.status)}">${esc(j.status)}</span></td>
          <td class="mono">${esc(j.label || '')}</td>
          <td class="mono muted">${esc(j.cwd || '')}</td>
          <td class="mono muted">${esc(ts)}</td>
          <td onclick="event.stopPropagation()">
            ${active ? `<button class="btn danger" onclick="killJob('${esc(j.jobId)}')">${esc(tr('kill'))}</button>` : `<button class="btn" onclick="selectJob('${esc(j.jobId)}')">${esc(tr('view'))}</button>`}
          </td>
        </tr>`;
      }).join('');
    }
    async function selectJob(id) {
      selectedId = id;
      renderJobs();
      await loadDetail(id);
    }
    async function loadDetail(id) {
      const card = document.getElementById('detailCard');
      const res = await fetch('/api/jobs/' + encodeURIComponent(id) + '?tailLines=200', { credentials:'same-origin' });
      if (!res.ok) return;
      const d = await res.json();
      if (curTab === 'jobs') card.classList.remove('hide');
      document.getElementById('detId').textContent = d.jobId || id;
      const st = document.getElementById('detStatus');
      st.textContent = d.status || '';
      st.className = badgeCls(d.status);
      document.getElementById('detKill').classList.toggle('hide', d.status !== 'running');
      document.getElementById('detStdout').textContent = d.stdoutTail || '';
      document.getElementById('detStderr').textContent = d.stderrTail || '';
    }
    async function killJob(id) {
      if (!id || !confirm(tr('confirmKillJob') + id + '?')) return;
      const res = await fetch('/api/jobs/' + encodeURIComponent(id) + '/kill', { method:'POST', credentials:'same-origin' });
      if (res.ok) await loadJobs();
    }
    function scheduleProcSearch() {
      clearTimeout(procTimer);
      procTimer = setTimeout(() => loadProcs(), 250);
    }
    async function loadProcs() {
      showErr('');
      const q = (document.getElementById('procQuery').value || '').trim();
      const windowed = document.getElementById('windowedOnly').checked ? '1' : '0';
      const url = `/api/processes?windowed=${windowed}&limit=200${q ? '&q=' + encodeURIComponent(q) : ''}`;
      try {
        const res = await fetch(url, { credentials:'same-origin' });
        if (!res.ok) throw new Error('HTTP ' + res.status);
        const data = await res.json();
        procs = Array.isArray(data?.items) ? data.items : [];
        document.getElementById('procCount').textContent = String(procs.length);
        renderProcs();
      } catch (e) {
        showErr(String(e?.message || e));
      }
    }
    function renderProcs() {
      const body = document.getElementById('procsBody');
      if (!procs.length) {
        body.innerHTML = `<tr><td colspan="5" class="muted">${esc(tr('emptyProcs'))}</td></tr>`;
        return;
      }
      body.innerHTML = procs.map(p => {
        const act = p.isSelf
          ? `<span class="badge">${esc(tr('self'))}</span>`
          : `<button class="btn danger" onclick="killProc(${Number(p.pid)}, '${esc(p.name)}')">${esc(tr('kill'))}</button>`;
        return `<tr>
          <td class="mono">${Number(p.pid)}</td>
          <td class="mono">${esc(p.name || '')}</td>
          <td>${esc(p.windowTitle || '')}</td>
          <td class="mono muted">${esc(p.memoryMb)} MB</td>
          <td>${act}</td>
        </tr>`;
      }).join('');
    }
    async function killProc(pid, name) {
      if (!confirm(tr('confirmKillProc') + `${name} (${pid})?`)) return;
      const res = await fetch('/api/processes/' + pid + '/kill', { method:'POST', credentials:'same-origin' });
      if (res.ok) await loadProcs();
      else {
        const txt = await res.text();
        showErr(`HTTP ${res.status}: ${txt}`);
      }
    }
    setInterval(() => { if (document.getElementById('autoRefresh').checked) refreshCurrent(); }, 3000);
    applyLang();
    loadJobs();
    loadProcs();
  </script>
</body>
</html>
""";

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

    private static readonly JsonSerializerOptions PrettyJsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    internal static bool HasJsonContentType(HttpContext ctx)
    {
        string? ct = ctx.Request.ContentType;
        return !string.IsNullOrWhiteSpace(ct)
            && ct.Contains("application/json", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsHttpsRequest(HttpContext ctx)
    {
        if (ctx.Request.IsHttps) return true;
        string? proto = ctx.Request.Headers["X-Forwarded-Proto"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(proto))
        {
            // Support comma-separated proxy chains (take leftmost client-facing proto)
            string first = proto.Split(',')[0].Trim();
            return string.Equals(first, "https", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private void AppendAdminSessionCookie(HttpContext ctx, string token, DateTimeOffset expiresAt)
    {
        ctx.Response.Cookies.Append(AdminAuthService.SessionCookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = IsHttpsRequest(ctx),
            Path = "/",
            Expires = expiresAt,
            MaxAge = AdminAuthService.SessionTtl,
        });
    }

    private bool TryValidateAdminSession(HttpContext ctx, out string? username)
    {
        username = null;
        string? cookieVal = ctx.Request.Cookies[AdminAuthService.SessionCookieName];
        return !string.IsNullOrWhiteSpace(cookieVal) && _adminAuth.ValidateSession(cookieVal, out username);
    }

    private bool ValidateOriginIfPresent(HttpContext ctx)
    {
        if (!ctx.Request.Headers.TryGetValue("Origin", out var originVals))
        {
            return true;
        }
        string? origin = originVals.FirstOrDefault()?.Trim();
        // Fail closed on missing/blank/null/malformed/cross-origin Origin header
        if (string.IsNullOrWhiteSpace(origin)
            || string.Equals(origin, "null", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? originUri))
        {
            return false;
        }

        string reqHost = ctx.Request.Host.Host ?? string.Empty;
        if (string.Equals(originUri.Host, reqHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (IsDirectLoopbackRequest(ctx) && IsLoopbackHostName(originUri.Host))
        {
            return true;
        }
        return false;
    }

    /// <summary>
    /// Control-plane authorization (strictly separated from data-plane MCP Bearer/OAuth tokens).
    /// MCP Bearer/OAuth tokens MUST NEVER authorize control-plane access.
    /// </summary>
    private bool AuthorizeControlPlane(HttpContext ctx, bool checkOrigin = false)
    {
        if (checkOrigin && !ValidateOriginIfPresent(ctx))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return false;
        }

        if (TryValidateAdminSession(ctx, out _))
        {
            return true;
        }

        if (IsDirectLoopbackRequest(ctx) && !_settings.RequireLoginOnLoopback)
        {
            return true;
        }

        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.WriteAsync(
            JsonSerializer.Serialize(new
            {
                error = "admin_auth_required",
                initialized = _adminAuth.IsInitialized,
            })).GetAwaiter().GetResult();
        return false;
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

    private static readonly System.Text.RegularExpressions.Regex PoolNameRegex = new(@"^[a-z0-9][a-z0-9_-]{0,47}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static bool IsValidPoolName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && PoolNameRegex.IsMatch(name.Trim());

    private static List<WorkerTierTarget> NormalizePoolTargets(List<WorkerTierTarget>? raw)
    {
        if (raw is null) return [];
        return raw
            .Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Channel))
            .Select(t => new WorkerTierTarget(
                t.Channel.Trim().ToLowerInvariant(),
                string.IsNullOrWhiteSpace(t.Model) ? null : t.Model.Trim()))
            .ToList();
    }

    private object ReadRecentAuditSummary(int limit)
    {
        // Primary source: SQLite WAL audit_events table
        try
        {
            var rows = _stateStore.ReadRecentAuditEvents(limit * 2);
            if (rows.Count > 0)
            {
                var dbItems = new List<object>();
                int dbErrors = 0;
                int dbBlocked = 0;
                foreach (var row in rows)
                {
                    bool ok = row.Ok != false;
                    string? err = row.Error is null ? null : Core.AuditLogger.RedactSensitiveText(row.Error);
                    if (!ok) dbErrors++;
                    if (!ok && err is not null && (err.Contains("ERR_", StringComparison.OrdinalIgnoreCase) || err.Contains("BLOCKED", StringComparison.OrdinalIgnoreCase) || err.Contains("PAUSED", StringComparison.OrdinalIgnoreCase)))
                    {
                        dbBlocked++;
                    }
                    if (dbItems.Count < limit)
                    {
                        dbItems.Add(new
                        {
                            ts = row.Ts,
                            tool = row.Tool,
                            tier = row.Tier,
                            origin = row.Origin,
                            ok,
                            elapsedMs = row.ElapsedMs ?? 0,
                            error = err,
                        });
                    }
                }
                return new { total = dbItems.Count, errors = dbErrors, blocked = dbBlocked, items = dbItems };
            }
        }
        catch { }

        string? logPath = _config.AuditLogPath;
        if (string.IsNullOrWhiteSpace(logPath) || !File.Exists(logPath))
        {
            return new { total = 0, errors = 0, blocked = 0, items = Array.Empty<object>() };
        }

        try
        {
            var tail = new Queue<string>(limit * 3);
            using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long startPos = Math.Max(0, fs.Length - 256 * 1024);
                fs.Seek(startPos, SeekOrigin.Begin);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                if (startPos > 0) sr.ReadLine(); // drop partial first line
                string? line;
                while ((line = sr.ReadLine()) is not null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (tail.Count >= limit * 3) tail.Dequeue();
                    tail.Enqueue(line);
                }
            }

            var items = new List<object>();
            int errors = 0;
            int blocked = 0;
            foreach (string raw in tail.Reverse())
            {
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    JsonElement root = doc.RootElement;
                    string? phase = root.TryGetProperty("phase", out var phEl) ? phEl.GetString() : null;
                    if (string.Equals(phase, "start", StringComparison.OrdinalIgnoreCase)) continue;

                    bool ok = !root.TryGetProperty("ok", out var okEl) || okEl.ValueKind != JsonValueKind.False;
                    string? err = root.TryGetProperty("error", out var errEl) && errEl.ValueKind == JsonValueKind.String
                        ? Core.AuditLogger.RedactSensitiveText(errEl.GetString() ?? string.Empty)
                        : null;
                    if (!ok) errors++;
                    if (!ok && err is not null && (err.Contains("ERR_", StringComparison.OrdinalIgnoreCase) || err.Contains("BLOCKED", StringComparison.OrdinalIgnoreCase) || err.Contains("PAUSED", StringComparison.OrdinalIgnoreCase)))
                    {
                        blocked++;
                    }
                    if (items.Count < limit)
                    {
                        items.Add(new
                        {
                            ts = root.TryGetProperty("ts", out var tsEl) ? tsEl.GetString() : null,
                            tool = root.TryGetProperty("tool", out var tEl) ? tEl.GetString() : null,
                            tier = root.TryGetProperty("tier", out var tiEl) ? tiEl.GetString() : null,
                            origin = root.TryGetProperty("origin", out var oEl) ? oEl.GetString() : null,
                            ok,
                            elapsedMs = root.TryGetProperty("elapsedMs", out var msEl) && msEl.TryGetInt64(out long ms) ? ms : 0,
                            error = err,
                        });
                    }
                }
                catch { }
            }

            return new { total = items.Count, errors, blocked, items };
        }
        catch
        {
            return new { total = 0, errors = 0, blocked = 0, items = Array.Empty<object>() };
        }
    }

    private sealed class RefreshModelsRequest
    {
        public string? Channel { get; set; }
    }

    private sealed class PoolUpsertRequest
    {
        public string? Name { get; set; }
        public string? Description { get; set; }
        public List<WorkerTierTarget>? Targets { get; set; }
    }

    private sealed class StrategyPinRequest
    {
        public string? Key { get; set; }
        public string? ProcessName { get; set; }
        public string? WindowClass { get; set; }
        public string? ControlType { get; set; }
        public string? LockedMethod { get; set; }
    }

    private sealed class StrategyResetRequest
    {
        public string? Key { get; set; }
        public bool All { get; set; }
    }

    private sealed class NotifyRequest
    {
        public string? Title { get; set; }
        public string? Text { get; set; }
        public string? ChannelId { get; set; }
        public string? Event { get; set; }
        public Dictionary<string, string>? Vars { get; set; }
    }

    private sealed class AdminCredentialsRequest
    {
        public string? Username { get; set; }
        public string? Password { get; set; }
    }

    private const int MaxIconPngBytes = 256 * 1024;
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static bool TryDecodeIconPng(string? rawInput, out byte[]? pngBytes, out string? error)
    {
        pngBytes = null;
        error = null;
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            error = "必须提供 dataUri 或 base64 PNG 数据";
            return false;
        }

        string trimmed = rawInput.Trim();
        string b64;
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int commaIdx = trimmed.IndexOf(',');
            if (commaIdx < 0)
            {
                error = "无效的 data URI 格式";
                return false;
            }
            string header = trimmed[..commaIdx];
            if (!header.StartsWith("data:image/png", StringComparison.OrdinalIgnoreCase)
                || !header.Contains(";base64", StringComparison.OrdinalIgnoreCase))
            {
                error = "仅支持 base64 编码的 PNG 图片 (data:image/png;base64,...)";
                return false;
            }
            b64 = trimmed[(commaIdx + 1)..];
        }
        else
        {
            b64 = trimmed;
        }

        if (string.IsNullOrWhiteSpace(b64))
        {
            error = "PNG base64 内容为空";
            return false;
        }

        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(b64);
        }
        catch (FormatException)
        {
            error = "base64 解码失败";
            return false;
        }

        if (decoded.Length == 0)
        {
            error = "PNG 数据为空";
            return false;
        }
        if (decoded.Length > MaxIconPngBytes)
        {
            error = $"PNG 图片过大（{decoded.Length} 字节，最大允许 {MaxIconPngBytes} 字节）";
            return false;
        }
        if (decoded.Length < PngSignature.Length || !decoded.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
        {
            error = "仅支持有效的 PNG 文件格式";
            return false;
        }

        pngBytes = decoded;
        return true;
    }

    private object ReadLogTail(string source, int limit, string? filter)
    {
        const long MaxTailBytes = 2 * 1024 * 1024;
        string? auditPath = !string.IsNullOrWhiteSpace(_auditLogger.LogPath) ? _auditLogger.LogPath : _config.AuditLogPath;
        string logDir = !string.IsNullOrWhiteSpace(auditPath)
            ? (Path.GetDirectoryName(Path.GetFullPath(auditPath)) ?? _config.DataDir)
            : _config.DataDir;

        string? targetPath = string.Equals(source, "gateway", StringComparison.Ordinal)
            ? Path.Combine(logDir, "gateway.log")
            : auditPath;
        string fileNameOnly = !string.IsNullOrWhiteSpace(targetPath)
            ? Path.GetFileName(targetPath)
            : (string.Equals(source, "gateway", StringComparison.Ordinal) ? "gateway.log" : string.Empty);

        if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath))
        {
            return string.Equals(source, "gateway", StringComparison.Ordinal)
                ? new { source = "gateway", file = fileNameOnly, count = 0, lines = Array.Empty<string>() }
                : new { source = "audit", file = fileNameOnly, count = 0, items = Array.Empty<object>() };
        }

        var rawLines = new List<string>();
        try
        {
            using var fs = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long startPos = Math.Max(0, fs.Length - MaxTailBytes);
            fs.Seek(startPos, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            if (startPos > 0) sr.ReadLine(); // drop partial first line
            string? line;
            while ((line = sr.ReadLine()) is not null)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    rawLines.Add(line);
                }
            }
        }
        catch
        {
            return string.Equals(source, "gateway", StringComparison.Ordinal)
                ? new { source = "gateway", file = fileNameOnly, count = 0, lines = Array.Empty<string>() }
                : new { source = "audit", file = fileNameOnly, count = 0, items = Array.Empty<object>() };
        }

        if (string.Equals(source, "gateway", StringComparison.Ordinal))
        {
            var matched = new List<string>(Math.Min(limit, rawLines.Count));
            for (int i = rawLines.Count - 1; i >= 0 && matched.Count < limit; i--)
            {
                string redacted = Core.AuditLogger.RedactSensitiveText(rawLines[i]);
                if (filter is not null && !redacted.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                matched.Add(redacted);
            }
            matched.Reverse();
            return new { source = "gateway", file = fileNameOnly, count = matched.Count, lines = matched };
        }

        var items = new List<JsonNode>(Math.Min(limit, rawLines.Count));
        for (int i = rawLines.Count - 1; i >= 0 && items.Count < limit; i--)
        {
            string redacted = Core.AuditLogger.RedactSensitiveText(rawLines[i]);
            if (filter is not null && !redacted.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            try
            {
                JsonNode? node = JsonNode.Parse(redacted);
                if (node is JsonObject)
                {
                    items.Add(node);
                }
            }
            catch (JsonException)
            {
                // Skip invalid JSONL lines gracefully
            }
        }
        return new { source = "audit", file = fileNameOnly, count = items.Count, items };
    }

    private sealed class IconUploadRequest
    {
        public string? Name { get; set; }
        public string? DataUri { get; set; }
        public string? Base64 { get; set; }
    }

    private sealed class AdminPasswordChangeRequest
    {
        public string? CurrentPassword { get; set; }
        public string? NewPassword { get; set; }
    }
}
