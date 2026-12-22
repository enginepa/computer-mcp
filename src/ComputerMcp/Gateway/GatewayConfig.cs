using System.Text.Json;
using System.Text.Json.Serialization;

namespace ComputerMcp.Gateway;

public sealed class ExternalRouteConfig
{
    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = "stdio";

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("bearerTokenEnv")]
    public string? BearerTokenEnv { get; set; }

    [JsonPropertyName("bearerTokenFile")]
    public string? BearerTokenFile { get; set; }

    [JsonPropertyName("bearerTokenJsonPath")]
    public string? BearerTokenJsonPath { get; set; }

    [JsonPropertyName("command")]
    public string Command { get; set; } = string.Empty;

    [JsonPropertyName("args")]
    public List<string> Args { get; set; } = [];

    [JsonPropertyName("cwd")]
    public string? Cwd { get; set; }

    [JsonPropertyName("env")]
    public Dictionary<string, string>? Env { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("autoStart")]
    public bool AutoStart { get; set; } = false;
}

public sealed class GatewayConfig
{
    [JsonPropertyName("listen")]
    public string Listen { get; set; } = "127.0.0.1:8090";

    [JsonPropertyName("externalUrl")]
    public string ExternalUrl { get; set; } = "http://127.0.0.1:8090";

    [JsonPropertyName("dataDir")]
    public string DataDir { get; set; } = "data";

    [JsonPropertyName("auditLogPath")]
    public string? AuditLogPath { get; set; }

    [JsonPropertyName("computerRoutePath")]
    public string ComputerRoutePath { get; set; } = "/computer";

    [JsonPropertyName("routes")]
    public List<ExternalRouteConfig> Routes { get; set; } = [];

    private static readonly JsonSerializerOptions LoadJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static GatewayConfig Load(string? configPath)
    {
        GatewayConfig cfg = new();
        string? resolvedPath = !string.IsNullOrWhiteSpace(configPath)
            ? configPath
            : Environment.GetEnvironmentVariable("COMPUTER_MCP_GATEWAY_CONFIG");

        if (!string.IsNullOrWhiteSpace(resolvedPath) && File.Exists(resolvedPath))
        {
            string json = File.ReadAllText(resolvedPath);
            cfg = JsonSerializer.Deserialize<GatewayConfig>(json, LoadJsonOpts) ?? new GatewayConfig();
        }

        string? envListen = Environment.GetEnvironmentVariable("COMPUTER_MCP_LISTEN");
        if (!string.IsNullOrWhiteSpace(envListen)) cfg.Listen = envListen;

        string? envExternal = Environment.GetEnvironmentVariable("COMPUTER_MCP_EXTERNAL_URL");
        if (!string.IsNullOrWhiteSpace(envExternal)) cfg.ExternalUrl = envExternal;

        string? envData = Environment.GetEnvironmentVariable("COMPUTER_MCP_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(envData)) cfg.DataDir = envData;

        string? envAudit = Environment.GetEnvironmentVariable("COMPUTER_MCP_AUDIT_LOG");
        if (!string.IsNullOrWhiteSpace(envAudit)) cfg.AuditLogPath = envAudit;

        cfg.ExternalUrl = cfg.ExternalUrl.TrimEnd('/');
        cfg.ComputerRoutePath = NormalizeRoutePath(cfg.ComputerRoutePath);
        foreach (var r in cfg.Routes)
        {
            r.Path = NormalizeRoutePath(r.Path);
        }

        return cfg;
    }

    public static string NormalizeRoutePath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "/";
        string trimmed = raw.Trim().TrimEnd('/');
        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }
}
