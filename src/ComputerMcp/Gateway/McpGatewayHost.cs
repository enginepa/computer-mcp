using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ComputerMcp.Gateway;

public sealed class McpGatewayHost
{
    private readonly GatewayConfig _config;
    private readonly OAuthStore _oauth;
    private readonly AuditLogger _auditLogger;
    private readonly McpServer _computerServer;
    private readonly Dictionary<string, StdioUpstreamHost> _upstreams = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private long _totalRequests;

    public McpGatewayHost(GatewayConfig config, string? password, string? staticBearerToken = null)
    {
        _config = config;
        _oauth = new OAuthStore(config.DataDir, password, staticBearerToken);
        _auditLogger = new AuditLogger(config.AuditLogPath, serverId: "computer-mcp", origin: "remote");
        _computerServer = new McpServer(auditLogger: _auditLogger);

        foreach (var route in config.Routes.Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Path)))
        {
            var upAudit = new AuditLogger(config.AuditLogPath, serverId: route.Id, origin: "remote");
            _upstreams[route.Path] = new StdioUpstreamHost(route, upAudit);
        }
    }

    public WebApplication BuildWebApplication()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://{_config.Listen}");

        var app = builder.Build();

        // 1. Read-only diagnostics (dev-standards)
        app.MapGet("/health", () =>
        {
            var routeStates = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                [_config.ComputerRoutePath] = new { id = "computer-mcp", mode = "in-process", state = "connected" }
            };
            foreach (var kv in _upstreams)
            {
                routeStates[kv.Key] = new
                {
                    id = kv.Value.Id,
                    mode = "stdio-child",
                    state = kv.Value.State.ToString().ToLowerInvariant(),
                    lastError = kv.Value.LastError,
                };
            }

            return Results.Json(new
            {
                status = "ok",
                version = "0.2.0",
                uptimeSec = (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds,
                listen = _config.Listen,
                externalUrl = _config.ExternalUrl,
                routes = routeStates,
            });
        });

        app.MapGet("/state", () => Results.Json(new
        {
            version = "0.2.0",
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
        }));

        // 2. Unified Root OAuth 2.1 + PKCE + DCR + RFC 9728 discovery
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
            JsonObject? body = await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject;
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

            var rec = _oauth.RegisterClient(clientName, redirects);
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
            string clientId = ctx.Request.Query["client_id"].ToString();
            string redirectUri = ctx.Request.Query["redirect_uri"].ToString();
            string state = ctx.Request.Query["state"].ToString();
            string challenge = ctx.Request.Query["code_challenge"].ToString();
            string method = ctx.Request.Query["code_challenge_method"].ToString();

            string html = BuildAuthorizeHtml(clientId, redirectUri, state, challenge, method, error: null);
            return Results.Content(html, "text/html; charset=utf-8");
        });

        app.MapPost("/authorize", async (HttpContext ctx) =>
        {
            var form = await ctx.Request.ReadFormAsync();
            string clientId = form["client_id"].ToString();
            string redirectUri = form["redirect_uri"].ToString();
            string state = form["state"].ToString();
            string challenge = form["code_challenge"].ToString();
            string method = form["code_challenge_method"].ToString();
            string password = form["password"].ToString();

            if (!_oauth.VerifyPassword(password))
            {
                string html = BuildAuthorizeHtml(clientId, redirectUri, state, challenge, method, error: "Invalid password.");
                return Results.Content(html, "text/html; charset=utf-8", statusCode: StatusCodes.Status401Unauthorized);
            }

            if (string.IsNullOrWhiteSpace(redirectUri))
            {
                return Results.BadRequest("Missing redirect_uri");
            }

            string code = _oauth.IssueAuthorizationCode(clientId, redirectUri, challenge, method);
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

            TokenRecord? token;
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

        // 3. Multi-path Streamable HTTP MCP endpoints (/computer, /bb, /qq, etc.)
        MapMcpEndpoint(app, _config.ComputerRoutePath, isInProcessComputer: true, upstream: null);
        foreach (var kv in _upstreams)
        {
            MapMcpEndpoint(app, kv.Key, isInProcessComputer: false, upstream: kv.Value);
        }

        app.Lifetime.ApplicationStopping.Register(() =>
        {
            foreach (var up in _upstreams.Values) up.Dispose();
        });

        return app;
    }

    private void MapMcpEndpoint(WebApplication app, string routePath, bool isInProcessComputer, StdioUpstreamHost? upstream)
    {
        app.MapPost(routePath, async (HttpContext ctx) =>
        {
            if (!AuthorizeOrChallenge(ctx, routePath)) return;
            Interlocked.Increment(ref _totalRequests);

            string sessionId = ctx.Request.Headers["Mcp-Session-Id"].FirstOrDefault() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(sessionId) || !_sessions.ContainsKey(sessionId))
            {
                sessionId = "sess_" + Guid.NewGuid().ToString("N")[..16];
            }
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

            JsonObject? resp = isInProcessComputer
                ? await _computerServer.HandleMessageAsync(msg, sessionId: sessionId, origin: "remote")
                : await upstream!.ForwardAsync(msg, ctx.RequestAborted);

            if (resp is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status202Accepted;
                return;
            }

            ctx.Response.ContentType = "application/json; charset=utf-8";
            await ctx.Response.WriteAsync(resp.ToJsonString(), Encoding.UTF8);
        });

        // SSE keep-alive channel for Streamable HTTP clients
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
            string? sessionId = ctx.Request.Headers["Mcp-Session-Id"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(sessionId)) _sessions.TryRemove(sessionId, out _);
            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
        });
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

    private IResult BuildProtectedResourceMetadata(string resourceUrl) => Results.Json(new
    {
        resource = resourceUrl,
        authorization_servers = new[] { _config.ExternalUrl },
        bearer_methods_supported = new[] { "header" },
    });

    private static string BuildAuthorizeHtml(string clientId, string redirectUri, string state, string challenge, string method, string? error)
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
                <label>Gateway Password</label><br/>
                <input type="password" name="password" autofocus required style="width:100%;padding:8px;margin:8px 0 16px" />
                <button type="submit" style="padding:8px 18px">Authorize</button>
              </form>
            </body>
            </html>
            """;
    }
}
