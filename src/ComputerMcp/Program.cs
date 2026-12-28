using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
#if WINDOWS_GUI
using ComputerMcp.Gui;
#endif
using ComputerMcp.Server;

namespace ComputerMcp;

public static class Program
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions ProbeJsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

#if WINDOWS_GUI
    [STAThread]
#endif
    public static int Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Console.InputEncoding = Utf8NoBom;
        Console.OutputEncoding = Utf8NoBom;
#if WINDOWS_GUI
        NativeInput.EnsureDpiAwareness();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => InputGuard.ReleaseAllHeldInputs();
#endif

        if (args.Contains("--probe", StringComparer.OrdinalIgnoreCase))
        {
            return RunProbe();
        }

        if (args.Contains("--gateway", StringComparer.OrdinalIgnoreCase))
        {
            return RunGatewayAsync(args).GetAwaiter().GetResult();
        }

        return RunStdioAsync().GetAwaiter().GetResult();
    }

    private static async Task<int> RunGatewayAsync(string[] args)
    {
        string? configPath = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--config", StringComparison.OrdinalIgnoreCase))
            {
                configPath = args[i + 1];
                break;
            }
        }

        var cfg = GatewayConfig.Load(configPath);
        string? password = Environment.GetEnvironmentVariable("COMPUTER_MCP_GATEWAY_PASSWORD")
            ?? Environment.GetEnvironmentVariable("MCP_PROXY_PASSWORD");
        string? staticToken = Environment.GetEnvironmentVariable("COMPUTER_MCP_STATIC_TOKEN");

        if (string.IsNullOrWhiteSpace(password) && string.IsNullOrWhiteSpace(staticToken))
        {
            Console.Error.WriteLine("[ComputerMcp] ERROR: Set COMPUTER_MCP_GATEWAY_PASSWORD (or MCP_PROXY_PASSWORD) before starting --gateway.");
            return 1;
        }

        var host = new McpGatewayHost(cfg, password, staticToken, setGlobalSettings: true);
        var app = host.BuildWebApplication();
        Console.Error.WriteLine($"[ComputerMcp] Gateway v{AppVersion.Current} listening on http://{cfg.Listen} (external: {cfg.ExternalUrl}, routes: {cfg.ComputerRoutePath}, {string.Join(", ", cfg.Routes.Where(r => r.Enabled).Select(r => r.Path))})");

#if WINDOWS_GUI
        bool disableTray = args.Contains("--no-tray", StringComparer.OrdinalIgnoreCase)
            || string.Equals(Environment.GetEnvironmentVariable("COMPUTER_MCP_NO_TRAY"), "1", StringComparison.OrdinalIgnoreCase)
            || !Environment.UserInteractive;

        if (disableTray)
        {
            await app.RunAsync();
            return 0;
        }

        // Run synchronously on the calling [STAThread] main thread — never across an await!
        return RunGatewayWithTray(cfg, host, app);
#else
        await app.RunAsync();
        return 0;
#endif
    }

#if WINDOWS_GUI
    private static int RunGatewayWithTray(GatewayConfig cfg, McpGatewayHost host, Microsoft.AspNetCore.Builder.WebApplication app)
    {
        using var cts = new CancellationTokenSource();
        int port = 8090;
        if (Uri.TryCreate($"http://{cfg.Listen}", UriKind.Absolute, out Uri? listenUri) && listenUri.Port > 0)
        {
            port = listenUri.Port;
        }
        string uiUrl = $"http://127.0.0.1:{port}/ui";
        string logDir = !string.IsNullOrWhiteSpace(cfg.AuditLogPath)
            ? (Path.GetDirectoryName(Path.GetFullPath(cfg.AuditLogPath)) ?? Path.GetFullPath(cfg.DataDir))
            : Path.GetFullPath(cfg.DataDir);

        app.StartAsync(cts.Token).GetAwaiter().GetResult();

        using var tray = new TrayIconHost(
            uiUrl: uiUrl,
            port: port,
            logDir: logDir,
            settings: host.Settings,
            getActiveCalls: () => host.ActiveCallCount,
            getTokenSummary: () => host.TokenMetrics.GetQuickSummary(),
            onExitRequested: () => cts.Cancel());

        host.Notifier.SetToastHandler((title, text, clickUrl) => tray.ShowBalloonTip(title, text, clickUrl: clickUrl));

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
            tray.RequestExit();
        };
        app.Lifetime.ApplicationStopping.Register(() => tray.RequestExit());

        try
        {
            System.Windows.Forms.Application.Run(tray);
        }
        finally
        {
            host.Notifier.SetToastHandler((Action<string, string, string?>?)null);
        }

        cts.Cancel();
        try
        {
            using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            app.StopAsync(stopCts.Token).GetAwaiter().GetResult();
        }
        catch { }

        return 0;
    }
#endif

    private static int RunProbe()
    {
        var server = new McpServer();
        var listResp = server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
        }).GetAwaiter().GetResult();

        JsonArray? toolsArr = listResp?["result"]?["tools"] as JsonArray;
        int toolCount = toolsArr?.Count ?? 0;
        var schemaTokens = TokenEstimator.AnalyzeToolSchemas(toolsArr, topN: 8);
        var environment = EnvironmentProbe.Current.GetReport();
        var probe = new
        {
            status = "ok",
            version = AppVersion.Current,
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            toolCount,
            schemaTokens,
            environment,
            cli = new
            {
                gitBash = ProcessJobManager.ResolveGitBashPath(),
                sh = OperatingSystem.IsWindows() ? null : ProcessJobManager.ResolvePosixShellPath(),
                rg = ProcessJobManager.FindExecutableOnPath("rg"),
                fd = ProcessJobManager.FindExecutableOnPath("fd"),
                git = ProcessJobManager.FindExecutableOnPath("git"),
                gh = ProcessJobManager.FindExecutableOnPath("gh"),
                dsh = ProcessJobManager.FindExecutableOnPath("dsh"),
                opencode = ProcessJobManager.FindExecutableOnPath("opencode"),
                claude = ProcessJobManager.FindExecutableOnPath("claude"),
            },
            auditLog = Environment.GetEnvironmentVariable("COMPUTER_MCP_AUDIT_LOG"),
        };

        Console.WriteLine(JsonSerializer.Serialize(probe, ProbeJsonOpts));
        return 0;
    }

    private static async Task<int> RunStdioAsync()
    {
        var server = new McpServer();
        var writeLock = new SemaphoreSlim(1, 1);
        var inFlight = new List<Task>();

        string? line;
        while ((line = await Console.In.ReadLineAsync()) is not null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0) continue;

            JsonObject? msg;
            try
            {
                msg = JsonNode.Parse(trimmed) as JsonObject;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[ComputerMcp] Invalid JSON-RPC input: {ex.Message}");
                continue;
            }

            if (msg is null) continue;

            var task = Task.Run(async () =>
            {
                try
                {
                    JsonObject? response = await server.HandleMessageAsync(msg, sessionId: "stdio-default", origin: "local");
                    if (response is not null)
                    {
                        await writeLock.WaitAsync();
                        try
                        {
                            await Console.Out.WriteLineAsync(response.ToJsonString());
                            await Console.Out.FlushAsync();
                        }
                        finally
                        {
                            writeLock.Release();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[ComputerMcp] Unhandled error: {ex.Message}");
                }
            });

            lock (inFlight)
            {
                inFlight.RemoveAll(t => t.IsCompleted);
                inFlight.Add(task);
            }
        }

        Task[] remaining;
        lock (inFlight) remaining = inFlight.ToArray();
        if (remaining.Length > 0)
        {
            await Task.WhenAll(remaining);
        }

        return 0;
    }
}
