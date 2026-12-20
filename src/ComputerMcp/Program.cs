using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gui;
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

    [STAThread]
    public static int Main(string[] args)
    {
        Console.InputEncoding = Utf8NoBom;
        Console.OutputEncoding = Utf8NoBom;
        NativeInput.EnsureDpiAwareness();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => InputGuard.ReleaseAllHeldInputs();

        if (args.Contains("--probe", StringComparer.OrdinalIgnoreCase))
        {
            return RunProbe();
        }

        if (args.Contains("--gateway", StringComparer.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("[ComputerMcp] --gateway mode is scheduled for Phase 2 (v0.2.0).");
            return 2;
        }

        return RunStdioAsync().GetAwaiter().GetResult();
    }

    private static int RunProbe()
    {
        var server = new McpServer();
        var listResp = server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
        }).GetAwaiter().GetResult();

        int toolCount = listResp?["result"]?["tools"] is JsonArray arr ? arr.Count : 0;
        var probe = new
        {
            status = "ok",
            version = "0.1.0",
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            toolCount,
            cli = new
            {
                gitBash = ProcessJobManager.ResolveGitBashPath(),
                rg = ProcessJobManager.FindOnPath("rg.exe"),
                fd = ProcessJobManager.FindOnPath("fd.exe"),
                git = ProcessJobManager.FindOnPath("git.exe"),
                gh = ProcessJobManager.FindOnPath("gh.exe"),
                dsh = ProcessJobManager.FindOnPath("dsh.exe") ?? ProcessJobManager.FindOnPath("dsh.cmd"),
                opencode = ProcessJobManager.FindOnPath("opencode.exe") ?? ProcessJobManager.FindOnPath("opencode.cmd"),
                claude = ProcessJobManager.FindOnPath("claude.exe") ?? ProcessJobManager.FindOnPath("claude.cmd"),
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
