using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
#if WINDOWS_GUI
using ComputerMcp.Gui;
#endif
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
#if WINDOWS_GUI
    private readonly StrategyCache _strategyCache;
#endif
    private readonly ProcessJobManager _jobManager;
    private readonly JobNotifier _jobNotifier;
    private readonly WebPushService _webPush;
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
#if WINDOWS_GUI
        _strategyCache = new StrategyCache(stateStore: _stateStore);
#endif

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
        _webPush = new WebPushService(_stateStore, _config.ExternalUrl, httpHandler: notifyHttpHandler);
        _jobManager.OnJobCompleted += info =>
        {
            _jobNotifier.NotifyJobCompletedFireAndForget(info);
            if (_webPush.SubscriptionCount > 0)
            {
                var notifCfg = (_settings.GetSnapshot().Notifications ?? new NotificationSettings());
                if (notifCfg.Enabled && info.Elapsed.TotalSeconds >= notifCfg.MinElapsedSec)
                {
                    var (title, text) = JobNotifier.FormatJobCompletion(info);
                    _ = Task.Run(() => _webPush.BroadcastAsync(
                        title,
                        text,
                        url: "/ui",
                        tag: $"cmcp-job-{info.JobId}",
                        requireInteraction: false,
                        ttlSeconds: 3600));
                }
            }
        };

        _approvalQueue = new ApprovalQueue(
            approveUrlBuilder: req => $"{_config.ExternalUrl.TrimEnd('/')}/ui/approve/{req.Id}?sig={req.Signature}",
            stateStore: _stateStore,
            isPausedProvider: () => _settings.Paused);
        _approvalQueue.OnCreated += req =>
        {
            string approvePath = $"/ui/approve/{req.Id}?sig={req.Signature}";
            string link = $"{_config.ExternalUrl.TrimEnd('/')}{approvePath}";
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
            var notifyVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["clickPath"] = approvePath,
                ["approveUrl"] = link,
            };
            _ = Task.Run(() => _jobNotifier.SendAsync("ComputerMcp 待审批", sb.ToString(), eventName: "approval_required", vars: notifyVars));
            if (_webPush.SubscriptionCount > 0)
            {
                string pushBody = $"{req.RiskLabel} · {req.Tool}\n{preview}";
                _ = Task.Run(() => _webPush.BroadcastAsync(
                    "ComputerMcp 待审批",
                    pushBody,
                    url: approvePath,
                    tag: $"cmcp-apr-{req.Id}",
                    requireInteraction: true,
                    ttlSeconds: 300));
            }
        };

#if WINDOWS_GUI
        var guiServer = new GuiServer(new SnapshotEngine(_strategyCache));
#else
        IGuiBackend guiServer = AndroidRootGuiBackend.IsAvailableOnCurrentHost()
            ? new AndroidRootGuiBackend()
            : new NullGuiBackend();
#endif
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
#if WINDOWS_GUI
    public StrategyCache StrategyCache => _strategyCache;
#endif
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
            "[::1]",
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
                version = AppVersion.Current,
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
                version = AppVersion.Current,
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
            string lang = ResolveAuthorizeLang(ctx, ctx.Request.Query["lang"].ToString());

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

            string html = BuildAuthorizeHtml(clientId, redirectUri, state, challenge, method, csrfToken, lang, error: null);
            return Results.Content(html, "text/html; charset=utf-8");
        });

        app.MapPost("/authorize", async (HttpContext ctx) =>
        {
            ApplyOAuthSecurityHeaders(ctx);
            string headerLang = ResolveAuthorizeLang(ctx);
            if (IsLoginLockedOut(out int retrySec) || !AllowRate("authorize", maxRequests: 20, window: TimeSpan.FromMinutes(1)))
            {
                ctx.Response.Headers["Retry-After"] = Math.Max(retrySec, 60).ToString();
                string rateMsg = headerLang == "zh" ? "尝试次数过多，请稍后重试。" : "Too many attempts. Please retry later.";
                return Results.Content(rateMsg, "text/plain; charset=utf-8", statusCode: StatusCodes.Status429TooManyRequests);
            }

            var form = await ctx.Request.ReadFormAsync();
            string clientId = form["client_id"].ToString();
            string redirectUri = form["redirect_uri"].ToString();
            string state = form["state"].ToString();
            string challenge = form["code_challenge"].ToString();
            string method = form["code_challenge_method"].ToString();
            string csrfForm = form["csrf_token"].ToString();
            string lang = ResolveAuthorizeLang(ctx, form["lang"].ToString());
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
                string csrfMsg = lang == "zh"
                    ? "CSRF 校验已过期或无效，请刷新 /authorize 页面重试。"
                    : "Invalid or expired CSRF token. Reload /authorize.";
                return Results.Content(csrfMsg, "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
            }

            if (!_oauth.VerifyPassword(password))
            {
                RecordFailedLogin();
                string errText = lang == "zh"
                    ? "密码错误，请核对 COMPUTER_MCP_GATEWAY_PASSWORD 后重试。"
                    : "Invalid password. Check COMPUTER_MCP_GATEWAY_PASSWORD and try again.";
                string html = BuildAuthorizeHtml(clientId, redirectUri, state, challenge, method, csrfCookie, lang, error: errText);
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
        if (string.IsNullOrEmpty(id) || id.Length > 128 || string.Equals(id, "*", StringComparison.Ordinal)) return false;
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
            byte[] hash = SafeSha256.HashData(Encoding.UTF8.GetBytes(authHeader));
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

        app.MapGet("/ui/sw.js", (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-cache";
            ctx.Response.Headers["Service-Worker-Allowed"] = "/";
            return Results.Content(WebPushServiceWorkerJs, "application/javascript; charset=utf-8");
        });

        app.MapGet("/ui/manifest.webmanifest", (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-cache";
            return Results.Content(WebPushManifestJson, "application/manifest+json; charset=utf-8");
        });

        app.MapGet("/api/webpush/status", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: false)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            await ctx.Response.WriteAsJsonAsync(new
            {
                ok = true,
                vapidPublicKey = _webPush.GetPublicKey(),
                subscriptionCount = _webPush.SubscriptionCount,
                subscriptions = _webPush.ListPublicSubscriptions(),
            });
        });

        app.MapPost("/api/webpush/subscribe", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Content-Type must be application/json" });
                return;
            }
            WebPushSubscribeRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<WebPushSubscribeRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            if (body is null || string.IsNullOrWhiteSpace(body.Endpoint) || body.Keys is null ||
                string.IsNullOrWhiteSpace(body.Keys.P256dh) || string.IsNullOrWhiteSpace(body.Keys.Auth))
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "endpoint, keys.p256dh, and keys.auth are required." });
                return;
            }
            try
            {
                string? ua = ctx.Request.Headers.UserAgent.ToString();
                _webPush.Subscribe(body.Endpoint, body.Keys.P256dh, body.Keys.Auth, ua);
                await ctx.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    subscriptionCount = _webPush.SubscriptionCount,
                    subscriptions = _webPush.ListPublicSubscriptions(),
                });
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = ex.Message });
            }
        });

        app.MapPost("/api/webpush/unsubscribe", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (!HasJsonContentType(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Content-Type must be application/json" });
                return;
            }
            WebPushUnsubscribeRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<WebPushUnsubscribeRequest>(ctx.Request.Body, CaseInsensitiveJsonOpts, ctx.RequestAborted);
            }
            catch (Exception ex)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = $"Invalid JSON: {ex.Message}" });
                return;
            }
            bool removed = _webPush.Unsubscribe(body?.Endpoint ?? string.Empty);
            await ctx.Response.WriteAsJsonAsync(new
            {
                ok = true,
                removed,
                subscriptionCount = _webPush.SubscriptionCount,
                subscriptions = _webPush.ListPublicSubscriptions(),
            });
        });

        app.MapPost("/api/webpush/test", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (_webPush.SubscriptionCount == 0)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "No active browser push subscriptions." });
                return;
            }
            var res = await _webPush.BroadcastAsync(
                title: "ComputerMcp 测试推送",
                body: "浏览器推送通道已连通，高危审批与长耗时任务完成时将自动提醒。",
                url: "/ui",
                tag: "cmcp-test",
                requireInteraction: false,
                ttlSeconds: 300,
                ct: ctx.RequestAborted);
            await ctx.Response.WriteAsJsonAsync(new
            {
                ok = res.Ok,
                sent = res.Sent,
                failed = res.Failed,
                pruned = res.Pruned,
                results = res.Results,
            });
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
#if WINDOWS_GUI
            string? q = ctx.Request.Query["q"].FirstOrDefault();
            var items = _strategyCache.GetProfileViews(q);
            return Results.Json(new
            {
                count = items.Count,
                total = _strategyCache.ProfileCount,
                knownMethods = StrategyCache.AllKnownMethods,
                items,
            });
#else
            return Results.Json(new
            {
                count = 0,
                total = 0,
                knownMethods = Array.Empty<string>(),
                items = Array.Empty<object>(),
                available = false,
            });
#endif
        });

        app.MapPost("/api/strategy/pin", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
#if WINDOWS_GUI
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
#else
            ctx.Response.StatusCode = StatusCodes.Status501NotImplemented;
            await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "StrategyCache is unavailable in headless/non-Windows build" });
#endif
        });

        app.MapPost("/api/strategy/reset", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
#if WINDOWS_GUI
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
#else
            ctx.Response.StatusCode = StatusCodes.Status501NotImplemented;
            await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "StrategyCache is unavailable in headless/non-Windows build" });
#endif
        });

        app.MapGet("/api/strategy/export", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
#if WINDOWS_GUI
            ctx.Response.Headers["Content-Disposition"] = "attachment; filename=\"strategy-cache.json\"";
            return Results.Content(_strategyCache.ExportJson(), "application/json; charset=utf-8");
#else
            return Results.Json(new { ok = false, error = "StrategyCache is unavailable in headless/non-Windows build" }, statusCode: StatusCodes.Status501NotImplemented);
#endif
        });

        app.MapPost("/api/strategy/import", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
#if WINDOWS_GUI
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
#else
            ctx.Response.StatusCode = StatusCodes.Status501NotImplemented;
            await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "StrategyCache is unavailable in headless/non-Windows build" });
#endif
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

        // --- Phase 12: Background Jobs & Spawned Processes API (/api/jobs, /api/processes) ---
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

            HashSet<int> spawnedPids = GetSpawnedDescendantPids();
            var items = new List<(bool HasWindow, double MemoryMb, object Payload)>();
            foreach (int pid in spawnedPids)
            {
                try
                {
                    using System.Diagnostics.Process proc = System.Diagnostics.Process.GetProcessById(pid);
                    string title = string.Empty;
                    try { title = proc.MainWindowTitle ?? string.Empty; } catch { }
                    bool hasWindow = !string.IsNullOrWhiteSpace(title);
                    if (windowedOnly && !hasWindow) continue;

                    string name = proc.ProcessName;
                    if (!string.IsNullOrEmpty(q) &&
                        !name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                        !title.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                        !pid.ToString().Contains(q, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    long memBytes = 0;
                    try { memBytes = proc.WorkingSet64; } catch { }
                    double memoryMb = Math.Round(memBytes / (1024.0 * 1024.0), 1);
                    string? startedAt = null;
                    try { startedAt = proc.StartTime.ToUniversalTime().ToString("o"); } catch { }

                    items.Add((hasWindow, memoryMb, new
                    {
                        pid,
                        name,
                        windowTitle = title,
                        memoryMb,
                        startedAt
                    }));
                }
                catch
                {
                    // Ignore inaccessible / exited processes
                }
            }

            var ordered = items
                .OrderByDescending(x => x.HasWindow)
                .ThenByDescending(x => x.MemoryMb)
                .Take(limit)
                .Select(x => x.Payload)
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

            HashSet<int> spawnedPids = GetSpawnedDescendantPids();
            if (!spawnedPids.Contains(pid))
            {
                return Results.Json(new { ok = false, error = "Process was not launched by ComputerMcp", pid }, statusCode: StatusCodes.Status403Forbidden);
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
#if WINDOWS_GUI
            var items = IconMatcher.ListIcons();
            return Results.Json(new
            {
                count = items.Count,
                items,
            });
#else
            return Results.Json(new
            {
                count = 0,
                items = Array.Empty<object>(),
                available = false,
            });
#endif
        });

        app.MapPost("/api/icons", async (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return;
            ctx.Response.Headers["Cache-Control"] = "no-store";
#if WINDOWS_GUI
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
#else
            ctx.Response.StatusCode = StatusCodes.Status501NotImplemented;
            await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "Icon library is unavailable in headless/non-Windows build" });
#endif
        });

        app.MapDelete("/api/icons/{name}", (HttpContext ctx, string name) =>
        {
            if (!AuthorizeControlPlane(ctx, checkOrigin: true)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";
#if WINDOWS_GUI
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
#else
            return Results.Json(new { ok = false, error = "Icon library is unavailable in headless/non-Windows build" }, statusCode: StatusCodes.Status501NotImplemented);
#endif
        });

        app.MapGet("/api/overview", (HttpContext ctx) =>
        {
            if (!AuthorizeControlPlane(ctx)) return Results.Empty;
            ctx.Response.Headers["Cache-Control"] = "no-store";

            var routeStates = BuildRouteStates();

            return Results.Json(new
            {
#if WINDOWS_GUI
                elevated = WindowTools.IsCurrentProcessElevated() == true,
#else
                elevated = false,
#endif
                activeCalls = _computerServer.ActiveCallCount,
                health = new
                {
                    status = "ok",
                    version = AppVersion.Current,
                    uptimeSec = (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds,
                    listen = _config.Listen,
                    externalUrl = _config.ExternalUrl,
                    computerRoutePath = _config.ComputerRoutePath,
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
            ApprovalRecord? decidedRec = _approvalQueue.GetById(id);
            string title = ok ? (approve ? "已允许执行（单次有效）" : "已拒绝该操作") : "审批单已失效或已处理";
            string body = ok
                ? (approve
                    ? (decidedRec?.ExecutionStartedAtUtc is not null
                        ? $"审批单 {id} 已批准，服务端已自动启动后台任务 {decidedRec.DeferredJobId} 执行。"
                        : $"审批单 {id} 已批准，将由原请求或携带 confirmToken 重试单次放行。")
                    : $"审批单 {id} 已拒绝，AI 无法执行该操作。")
                : $"审批单 {id} 当前状态不可再次修改。";
            return Results.Content(RenderApprovalHtml(title, body, null, null, ok ? (approve ? ApprovalStatus.Approved : ApprovalStatus.Denied) : null), "text/html; charset=utf-8");
        });
    }

#if WINDOWS_GUI
    private const uint Th32csSnapProcess = 0x00000002;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
#endif

    private HashSet<int> GetSpawnedDescendantPids()
    {
        int selfPid = Environment.ProcessId;
#if WINDOWS_GUI
        var childrenMap = new Dictionary<int, List<int>>();
        IntPtr snap = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snap != InvalidHandleValue)
        {
            try
            {
                var entry = new ProcessEntry32W { dwSize = (uint)Marshal.SizeOf<ProcessEntry32W>() };
                if (Process32FirstW(snap, ref entry))
                {
                    do
                    {
                        int pid = unchecked((int)entry.th32ProcessID);
                        int ppid = unchecked((int)entry.th32ParentProcessID);
                        if (pid <= 4 || pid == ppid) continue;
                        if (!childrenMap.TryGetValue(ppid, out List<int>? list))
                        {
                            list = [];
                            childrenMap[ppid] = list;
                        }
                        list.Add(pid);
                    } while (Process32NextW(snap, ref entry));
                }
            }
            finally
            {
                CloseHandle(snap);
            }
        }

        var result = new HashSet<int>();
        var queue = new Queue<int>();
        var visited = new HashSet<int> { selfPid };
        queue.Enqueue(selfPid);

        foreach (int trackedPid in _jobManager.GetTrackedActivePids())
        {
            if (trackedPid > 4 && trackedPid != selfPid)
            {
                result.Add(trackedPid);
                if (visited.Add(trackedPid))
                {
                    queue.Enqueue(trackedPid);
                }
            }
        }

        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            if (!childrenMap.TryGetValue(cur, out List<int>? kids)) continue;
            foreach (int kid in kids)
            {
                if (kid <= 4 || kid == selfPid) continue;
                result.Add(kid);
                if (visited.Add(kid))
                {
                    queue.Enqueue(kid);
                }
            }
        }

        return result;
#else
        var result = new HashSet<int>();
        foreach (int trackedPid in _jobManager.GetTrackedActivePids())
        {
            if (trackedPid > 4 && trackedPid != selfPid)
            {
                result.Add(trackedPid);
            }
        }
        return result;
#endif
    }

    private static string RenderApprovalHtml(string heading, string detail, string? id, string? sig, ApprovalStatus? status)
    {
        static string Esc(string s) => System.Net.WebUtility.HtmlEncode(s);
        (string badgeClass, string badgeLabel) = status switch
        {
            ApprovalStatus.Pending => ("warn", "待确认"),
            ApprovalStatus.Approved => ("ok", "已允许"),
            ApprovalStatus.Denied => ("bad", "已拒绝"),
            _ => ("bad", "不可用"),
        };
        string buttons = (id is not null && sig is not null && status == ApprovalStatus.Pending)
            ? $"""
              <form method="post" action="/ui/approve/{Esc(id)}" class="approval-form">
                <input type="hidden" name="sig" value="{Esc(sig)}" />
                <button type="submit" name="decision" value="approve" class="btn btn-approve">允许执行</button>
                <button type="submit" name="decision" value="deny" class="btn btn-deny">拒绝</button>
              </form>
              """
            : string.Empty;
        return $$"""
            <!doctype html>
            <html lang="zh-CN">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width,initial-scale=1" />
              <title>ComputerMcp 审批</title>
              <style>
                *,*::before,*::after{box-sizing:border-box;}
                html{color-scheme:dark;background:#090c12;overflow-x:clip;}
                body{margin:0;min-height:100vh;padding:24px 16px;background-color:#090c12;background-image:radial-gradient(ellipse 75% 38% at 50% -12%,rgba(56,189,248,0.10),transparent 68%),radial-gradient(ellipse 46% 32% at 92% -4%,rgba(14,165,233,0.06),transparent 62%);color:#ecf1f7;font-family:"Segoe UI Variable Display","Segoe UI Variable Text","Inter","MiSans","HarmonyOS Sans SC","PingFang SC",-apple-system,BlinkMacSystemFont,"Segoe UI","Microsoft YaHei UI",sans-serif;font-size:15px;line-height:1.55;display:flex;align-items:center;justify-content:center;text-rendering:optimizeLegibility;-webkit-font-smoothing:antialiased;-moz-osx-font-smoothing:grayscale;font-feature-settings:"cv02","cv03","cv04","cv11";overflow-x:clip;}
                .card{width:100%;max-width:560px;background:linear-gradient(180deg,rgba(255,255,255,0.032) 0%,rgba(255,255,255,0) 100%),rgba(20,27,38,0.90);backdrop-filter:blur(16px) saturate(140%);-webkit-backdrop-filter:blur(16px) saturate(140%);border:1px solid rgba(255,255,255,0.12);border-radius:14px;padding:28px;box-shadow:inset 0 1px 0 rgba(255,255,255,0.09),0 18px 44px rgba(0,0,0,0.46);}
                .brand{display:flex;align-items:center;justify-content:space-between;gap:12px;padding-bottom:18px;margin-bottom:18px;border-bottom:1px solid rgba(255,255,255,0.09);}
                .brand-left{display:flex;align-items:center;gap:10px;font-size:16px;font-weight:600;letter-spacing:-0.015em;color:#f6f9fc;}
                .brand-mark{width:32px;height:32px;border-radius:8px;background:linear-gradient(180deg,rgba(56,189,248,0.16) 0%,rgba(14,165,233,0.06) 100%),#1b2432;border:1px solid rgba(56,189,248,0.32);box-shadow:inset 0 1px 0 rgba(125,211,252,0.22);display:inline-flex;align-items:center;justify-content:center;color:#7dd3fc;flex-shrink:0;}
                .badge{display:inline-flex;align-items:center;height:24px;padding:0 10px;border-radius:9999px;font-size:12px;font-weight:500;font-family:"Cascadia Code","JetBrains Mono","Fira Code","SF Mono",ui-monospace,Consolas,monospace;border:1px solid rgba(255,255,255,0.12);background:#1b2432;color:#b8c4d4;white-space:nowrap;}
                .badge.ok{color:#34d399;border-color:rgba(52,211,153,0.34);background:rgba(52,211,153,0.12);}
                .badge.warn{color:#f5b942;border-color:rgba(245,185,66,0.36);background:rgba(245,185,66,0.12);}
                .badge.bad{color:#f87171;border-color:rgba(248,113,113,0.34);background:rgba(248,113,113,0.12);}
                h1{font-size:18px;font-weight:600;letter-spacing:-0.015em;margin:0 0 14px;color:#f6f9fc;}
                pre{margin:0;white-space:pre-wrap;word-break:break-word;background:#06090f;border:1px solid rgba(255,255,255,0.09);padding:14px 18px;border-radius:10px;font-family:"Cascadia Code","JetBrains Mono","Fira Code","SF Mono",ui-monospace,Consolas,monospace;font-size:13.5px;line-height:1.6;color:#ecf1f7;max-height:50vh;overflow:auto;}
                .approval-form{display:flex;flex-wrap:nowrap;gap:12px;margin-top:22px;}
                .btn{flex:1 1 0;min-height:48px;padding:0 18px;border:1px solid transparent;border-radius:10px;font-family:inherit;font-size:15px;font-weight:600;white-space:nowrap;cursor:pointer;transition:background 140ms ease,border-color 140ms ease,box-shadow 140ms ease,transform 140ms ease;}
                .btn:active{transform:scale(0.98);}
                .btn:focus-visible,a:focus-visible{outline:none;box-shadow:0 0 0 2px #090c12,0 0 0 4px #38bdf8;}
                .btn-approve{background:linear-gradient(180deg,#047857 0%,#065f46 100%);border-color:rgba(52,211,153,0.45);box-shadow:inset 0 1px 0 rgba(255,255,255,0.20),0 4px 12px rgba(4,120,87,0.34);color:#f6f9fc;}
                .btn-approve:hover{background:linear-gradient(180deg,#059669 0%,#047857 100%);border-color:rgba(110,231,183,0.60);}
                .btn-deny{background:linear-gradient(180deg,#b91c1c 0%,#991b1b 100%);border-color:rgba(248,113,113,0.45);box-shadow:inset 0 1px 0 rgba(255,255,255,0.16),0 4px 12px rgba(185,28,28,0.32);color:#f6f9fc;}
                .btn-deny:hover{background:linear-gradient(180deg,#dc2626 0%,#b91c1c 100%);border-color:rgba(252,165,165,0.58);}
                .footer{margin-top:20px;padding-top:16px;border-top:1px solid rgba(255,255,255,0.09);text-align:center;}
                .footer a{display:inline-flex;align-items:center;gap:6px;min-height:44px;padding:0 14px;border-radius:8px;color:#b8c4d4;font-size:14px;text-decoration:none;transition:color 140ms ease,background 140ms ease;}
                .footer a:hover{color:#f6f9fc;background:rgba(255,255,255,0.06);}
                @media (prefers-reduced-motion: reduce) { *,*::before,*::after { transition-duration:0.01ms !important; animation-duration:0.01ms !important; } }
              </style>
            </head>
            <body>
              <div class="card">
                <div class="brand">
                  <div class="brand-left">
                    <span class="brand-mark" aria-hidden="true">
                      <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="16" rx="2"/><path d="M7 9l3 3-3 3"/><path d="M13 15h4"/></svg>
                    </span>
                    <span>ComputerMcp</span>
                  </div>
                  <span class="badge {{badgeClass}}">{{badgeLabel}}</span>
                </div>
                <h1>{{Esc(heading)}}</h1>
                <pre>{{Esc(detail)}}</pre>
                {{buttons}}
                <div class="footer"><a href="/ui">打开控制台 /ui</a></div>
              </div>
            </body>
            </html>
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
        if (originVals.Count != 1)
        {
            return false;
        }
        string? origin = originVals[0]?.Trim();
        // Fail closed on missing/blank/null/malformed/cross-origin Origin header
        if (string.IsNullOrWhiteSpace(origin)
            || string.Equals(origin, "null", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? originUri))
        {
            return false;
        }

        string expectedScheme = IsHttpsRequest(ctx) ? "https" : "http";
        if (!string.Equals(originUri.Scheme, expectedScheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int expectedPort = ctx.Request.Host.Port
            ?? (string.Equals(expectedScheme, "https", StringComparison.OrdinalIgnoreCase) ? 443 : 80);
        if (originUri.Port != expectedPort)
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

    private static string ResolveAuthorizeLang(HttpContext ctx, string? explicitLang = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitLang))
        {
            string norm = explicitLang.Trim().ToLowerInvariant();
            if (norm.StartsWith("zh", StringComparison.Ordinal)) return "zh";
            if (norm.StartsWith("en", StringComparison.Ordinal)) return "en";
        }

        string accept = ctx.Request.Headers.AcceptLanguage.ToString();
        if (!string.IsNullOrWhiteSpace(accept) &&
            accept.Contains("zh", StringComparison.OrdinalIgnoreCase))
        {
            return "zh";
        }
        return "en";
    }

    private static string BuildAuthorizeHtml(string clientId, string redirectUri, string state, string challenge, string method, string csrfToken, string lang, string? error)
    {
        bool zh = string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase);
        string htmlLang = zh ? "zh-CN" : "en";
        string otherLang = zh ? "en" : "zh";
        string toggleLabel = zh ? "English" : "中文";
        string toggleHref =
            $"/authorize?client_id={Uri.EscapeDataString(clientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            $"&state={Uri.EscapeDataString(state)}" +
            $"&code_challenge={Uri.EscapeDataString(challenge)}" +
            $"&code_challenge_method={Uri.EscapeDataString(method)}" +
            $"&lang={otherLang}";

        string pageTitle = zh ? "ComputerMcp 网关授权" : "ComputerMcp Gateway Auth";
        string heading = zh ? "ComputerMcp 网关授权" : "ComputerMcp Gateway";
        string subtitle = zh
            ? $"授权 MCP 客户端 <code>{WebUtility.HtmlEncode(clientId)}</code> 访问本机网关"
            : $"Authorize MCP client <code>{WebUtility.HtmlEncode(clientId)}</code> to access this gateway";
        string pwLabel = zh ? "MCP 网关授权密码" : "MCP Gateway Auth Password";
        string pwHint = zh
            ? "对应环境变量 <code>COMPUTER_MCP_GATEWAY_PASSWORD</code>（保存在 <code>.env.local</code>），与 <code>/ui</code> 控制台管理员密码不同。"
            : "Matches <code>COMPUTER_MCP_GATEWAY_PASSWORD</code> (in <code>.env.local</code>), separate from the <code>/ui</code> console admin password.";
        string submitLabel = zh ? "确认授权" : "Authorize";

        string errBlock = string.IsNullOrEmpty(error) ? string.Empty : $"<p style='color:#dc2626;margin:12px 0;font-size:14px'>{WebUtility.HtmlEncode(error)}</p>";
        return $"""
            <!doctype html>
            <html lang="{htmlLang}">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width,initial-scale=1">
              <title>{pageTitle}</title>
            </head>
            <body style="font-family:system-ui,-apple-system,sans-serif;max-width:440px;margin:64px auto;padding:24px;border:1px solid #e5e7eb;border-radius:12px;color:#111827">
              <div style="display:flex;justify-content:space-between;align-items:center;gap:12px">
                <h2 style="margin:0;font-size:20px">{heading}</h2>
                <a href="{WebUtility.HtmlEncode(toggleHref)}" style="font-size:13px;color:#2563eb;text-decoration:none;border:1px solid #d1d5db;border-radius:6px;padding:3px 9px">{toggleLabel}</a>
              </div>
              <p style="margin:12px 0 16px;font-size:14px;color:#374151">{subtitle}</p>
              {errBlock}
              <form method="post" action="/authorize">
                <input type="hidden" name="client_id" value="{WebUtility.HtmlEncode(clientId)}" />
                <input type="hidden" name="redirect_uri" value="{WebUtility.HtmlEncode(redirectUri)}" />
                <input type="hidden" name="state" value="{WebUtility.HtmlEncode(state)}" />
                <input type="hidden" name="code_challenge" value="{WebUtility.HtmlEncode(challenge)}" />
                <input type="hidden" name="code_challenge_method" value="{WebUtility.HtmlEncode(method)}" />
                <input type="hidden" name="csrf_token" value="{WebUtility.HtmlEncode(csrfToken)}" />
                <input type="hidden" name="lang" value="{(zh ? "zh" : "en")}" />
                <label style="display:block;font-weight:600;font-size:14px">{pwLabel}</label>
                <p style="margin:4px 0 10px;font-size:12px;color:#6b7280;line-height:1.5">{pwHint}</p>
                <input type="password" name="password" autofocus required style="box-sizing:border-box;width:100%;padding:9px 10px;margin:0 0 16px;border:1px solid #d1d5db;border-radius:8px;font-size:14px" />
                <button type="submit" style="padding:9px 18px;border:none;border-radius:8px;background:#111827;color:#ffffff;font-size:14px;font-weight:600;cursor:pointer">{submitLabel}</button>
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

#if WINDOWS_GUI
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
#endif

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

#if WINDOWS_GUI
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
#endif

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

#if WINDOWS_GUI
    private sealed class IconUploadRequest
    {
        public string? Name { get; set; }
        public string? DataUri { get; set; }
        public string? Base64 { get; set; }
    }
#endif

    private sealed class AdminPasswordChangeRequest
    {
        public string? CurrentPassword { get; set; }
        public string? NewPassword { get; set; }
    }

    private sealed class WebPushKeysDto
    {
        public string? P256dh { get; set; }
        public string? Auth { get; set; }
    }

    private sealed class WebPushSubscribeRequest
    {
        public string? Endpoint { get; set; }
        public WebPushKeysDto? Keys { get; set; }
    }

    private sealed class WebPushUnsubscribeRequest
    {
        public string? Endpoint { get; set; }
    }

    private const string WebPushManifestJson = """
        {
          "name": "ComputerMcp Console",
          "short_name": "ComputerMcp",
          "start_url": "/ui",
          "scope": "/",
          "display": "standalone",
          "background_color": "#0b1120",
          "theme_color": "#0b1120"
        }
        """;

    private const string WebPushServiceWorkerJs = """
        self.addEventListener('install', (event) => {
          self.skipWaiting();
        });
        self.addEventListener('activate', (event) => {
          event.waitUntil(self.clients.claim());
        });
        self.addEventListener('push', (event) => {
          let data = { title: 'ComputerMcp', body: '', url: '/ui', tag: 'cmcp-general', requireInteraction: false };
          try {
            if (event.data) {
              const parsed = event.data.json();
              data = Object.assign(data, parsed || {});
            }
          } catch (_) {
            if (event.data) data.body = event.data.text();
          }
          event.waitUntil(
            self.registration.showNotification(data.title || 'ComputerMcp', {
              body: data.body || '',
              tag: data.tag || 'cmcp-general',
              requireInteraction: !!data.requireInteraction,
              data: { url: data.url || '/ui' }
            })
          );
        });
        self.addEventListener('notificationclick', (event) => {
          event.notification.close();
          const targetUrl = (event.notification.data && event.notification.data.url) || '/ui';
          event.waitUntil(
            self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((windowClients) => {
              for (const client of windowClients) {
                try {
                  if (new URL(client.url).origin === self.location.origin) {
                    if ('navigate' in client && targetUrl && !client.url.endsWith(targetUrl)) {
                      return client.navigate(targetUrl).then((c) => (c || client).focus());
                    }
                    return client.focus();
                  }
                } catch (_) {}
              }
              return self.clients.openWindow(targetUrl);
            })
          );
        });
        """;
}
