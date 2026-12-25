using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
using ComputerMcp.Gui;
using ComputerMcp.Server;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase15CrossPlatformTests : IDisposable
{
    private readonly string _tempDir;

    public Phase15CrossPlatformTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ComputerMcpTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public async Task NullGuiBackendReportsUnavailableAndReturnsEmptyToolsAndCleanError()
    {
        IGuiBackend backend = new NullGuiBackend();
        Assert.False(backend.IsAvailable);
        Assert.Equal("headless-null", backend.BackendName);

        JsonObject? listResp = backend.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
        });
        Assert.NotNull(listResp);
        JsonArray tools = listResp!["result"]!["tools"]!.AsArray();
        Assert.Empty(tools);

        JsonObject? callResp = await backend.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "get_screen_snapshot",
                ["arguments"] = new JsonObject(),
            },
        });
        Assert.NotNull(callResp);
        Assert.NotNull(callResp!["error"]);
        Assert.Contains("unavailable in headless/non-Windows build", callResp["error"]!["message"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(-32000, callResp["error"]!["code"]!.GetValue<int>());

        Assert.Null(backend.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "notifications/initialized",
        }));

        JsonObject? pingResp = backend.HandleMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 3,
            ["method"] = "ping",
        });
        Assert.NotNull(pingResp?["result"]);
    }

    [Fact]
    public async Task McpServerWithNullGuiBackendExposesOnlyL1ToolsAndExecutesThem()
    {
        var server = new McpServer(guiServer: new NullGuiBackend());
        Assert.False(server.GuiBackend.IsAvailable);

        JsonObject? initResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "initialize",
            ["params"] = new JsonObject { ["protocolVersion"] = "2025-03-26" },
        });
        Assert.NotNull(initResp);
        Assert.Equal("computer-mcp", initResp!["result"]!["serverInfo"]!["name"]!.GetValue<string>());

        JsonObject? listResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/list",
        });
        Assert.NotNull(listResp);
        JsonArray tools = listResp!["result"]!["tools"]!.AsArray();
        var names = tools.Select(t => t!["name"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);

        string[] expectedL1 =
        [
            "run_cmd", "job_ctl", "read_file", "write_file", "edit_file",
            "list_dir", "grep_code", "find_files", "fs_ops", "dispatch_worker",
        ];
        Assert.Equal(expectedL1.Length, names.Count);
        foreach (string toolName in expectedL1)
        {
            Assert.Contains(toolName, names);
        }

        string[] forbiddenGui =
        [
            "get_screen_snapshot", "take_screenshot", "find_icon", "click_element",
            "type_into_element", "mouse_click", "list_windows", "focus_window", "annotate_screen",
        ];
        foreach (string guiTool in forbiddenGui)
        {
            Assert.DoesNotContain(guiTool, names);
        }

        var tokenReport = TokenEstimator.AnalyzeToolSchemas(tools, topN: 5);
        Assert.True(tokenReport.TotalEstimatedTokens > 0 && tokenReport.TotalEstimatedTokens < 2000,
            $"Unexpected L1 schema token budget: {tokenReport.TotalEstimatedTokens}");

        // Real read_file execution
        string sampleFile = Path.Combine(_tempDir, "hello.txt");
        File.WriteAllText(sampleFile, "headless-ok\n");
        JsonObject? readResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 3,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "read_file",
                ["arguments"] = new JsonObject { ["path"] = sampleFile },
            },
        });
        Assert.NotNull(readResp);
        Assert.Null(readResp!["error"]);
        Assert.True(readResp["result"]?["isError"]?.GetValue<bool>() != true);
        string readText = string.Join("\n", readResp["result"]!["content"]!.AsArray().Select(c => c?["text"]?.GetValue<string>() ?? string.Empty));
        Assert.Contains("headless-ok", readText);

        // Real run_cmd execution
        JsonObject? cmdResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 4,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "run_cmd",
                ["arguments"] = new JsonObject
                {
                    ["command"] = "echo xplat-cmd-ok",
                    ["cwd"] = _tempDir,
                },
            },
        });
        Assert.NotNull(cmdResp);
        Assert.Null(cmdResp!["error"]);
        Assert.True(cmdResp["result"]?["isError"]?.GetValue<bool>() != true);
        string cmdText = string.Join("\n", cmdResp["result"]!["content"]!.AsArray().Select(c => c?["text"]?.GetValue<string>() ?? string.Empty));
        Assert.Contains("xplat-cmd-ok", cmdText);
    }

    [Fact]
    public async Task McpServerWithNullGuiBackendAndUpstreamExposesL1PlusUpstreamOnly()
    {
        var upstreams = new Dictionary<string, IMcpUpstream>(StringComparer.OrdinalIgnoreCase)
        {
            ["/mock"] = new StubUpstream("mock", "/mock"),
        };
        var server = new McpServer(guiServer: new NullGuiBackend(), upstreams: upstreams);

        JsonObject? listResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
        });
        var names = listResp!["result"]!["tools"]!.AsArray()
            .Select(t => t!["name"]!.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(12, names.Count);
        Assert.Contains("upstream_tools", names);
        Assert.Contains("upstream_call", names);
        Assert.DoesNotContain("get_screen_snapshot", names);
    }

    [Fact]
    public async Task DefaultMcpServerOnWindowsUsesGuiServerAndPreserves25Tools()
    {
        var server = new McpServer();
        Assert.True(server.GuiBackend.IsAvailable);
        Assert.Equal("windows-uia-ocr", server.GuiBackend.BackendName);
        Assert.IsType<GuiServer>(server.GuiBackend);

        JsonObject? listResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
        });
        var names = listResp!["result"]!["tools"]!.AsArray()
            .Select(t => t!["name"]!.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(25, names.Count);
        Assert.Contains("get_screen_snapshot", names);
        Assert.Contains("run_cmd", names);

        // Named guiServer argument remains backward-compatible
        var explicitServer = new McpServer(guiServer: new GuiServer());
        Assert.True(explicitServer.GuiBackend.IsAvailable);
    }

    [Fact]
    public void CrossPlatformShellDiscoveryAndValidShellsWorkAcrossPlatforms()
    {
        Assert.Contains("bash", RuntimeSettings.ValidShells);
        Assert.Contains("sh", RuntimeSettings.ValidShells);
        Assert.Contains("zsh", RuntimeSettings.ValidShells);
        Assert.Contains("direct", RuntimeSettings.ValidShells);

        if (OperatingSystem.IsWindows())
        {
            string? cmd = ProcessJobManager.FindExecutableOnPath("cmd");
            Assert.False(string.IsNullOrWhiteSpace(cmd));
            Assert.EndsWith(".exe", cmd, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            string? sh = ProcessJobManager.ResolvePosixShellPath();
            Assert.False(string.IsNullOrWhiteSpace(sh));
            Assert.True(File.Exists(sh));
        }
    }

    [Fact]
    public async Task RunCmdSchemaExposesPlatformAppropriateShellEnum()
    {
        var server = new McpServer(guiServer: new NullGuiBackend());
        JsonObject? listResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
        });

        JsonNode? runCmd = listResp!["result"]!["tools"]!.AsArray()
            .FirstOrDefault(t => t?["name"]?.GetValue<string>() == "run_cmd");
        Assert.NotNull(runCmd);

        var shells = runCmd!["inputSchema"]!["properties"]!["shell"]!["enum"]!.AsArray()
            .Select(n => n!.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("bash", shells);
        Assert.Contains("direct", shells);
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains("cmd", shells);
            Assert.DoesNotContain("sh", shells);
        }
        else
        {
            Assert.Contains("sh", shells);
            Assert.Contains("zsh", shells);
            Assert.DoesNotContain("cmd", shells);
        }
    }

    [Fact]
    public void SystemProbeReportsOsSummaryAndAvailableShell()
    {
        EnvironmentReport report = EnvironmentProbe.RunSystemProbe();
        Assert.False(string.IsNullOrWhiteSpace(report.OsSummary));
        Assert.NotEmpty(report.Shells);
        Assert.Contains(report.Shells, s => s.Available);
    }

    [Fact]
    public void SafeSha256ManagedMatchesSystemSha256AndHmacAcrossBlockBoundaries()
    {
        int[] lengths = [0, 1, 3, 55, 56, 57, 63, 64, 65, 128, 1000, 70000];
        foreach (int len in lengths)
        {
            byte[] data = new byte[len];
            for (int i = 0; i < len; i++) data[i] = (byte)((i * 31 + 17) & 0xFF);

            byte[] expected = System.Security.Cryptography.SHA256.HashData(data);
            byte[] actualSpan = SafeSha256.ComputeManaged(data);
            Assert.Equal(expected, actualSpan);

            using var ms = new MemoryStream(data, writable: false);
            byte[] actualStream = SafeSha256.ComputeManaged(ms);
            Assert.Equal(expected, actualStream);
        }

        byte[][] keys = [[], new byte[16], new byte[64], new byte[100]];
        byte[] msg = System.Text.Encoding.UTF8.GetBytes("computer-mcp-bionic-hmac-test");
        foreach (byte[] key in keys)
        {
            for (int i = 0; i < key.Length; i++) key[i] = (byte)(i + 1);
            byte[] expectedHmac = System.Security.Cryptography.HMACSHA256.HashData(key, msg);
            byte[] actualHmac = SafeSha256.ComputeManagedHmac(key, msg);
            Assert.Equal(expectedHmac, actualHmac);
        }
    }

    [Fact]
    public void FileTools_LooksLikeGbk_HandlesTruncatedSampleLeadByteAt8KbBoundary()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var gbk = System.Text.Encoding.GetEncoding(936);

        // Build >8KB GBK payload whose byte 8191 is the first byte of a 2-byte GBK character (1 ASCII prefix + 4096 CJK chars = 8193 bytes)
        string text = "A" + new string('中', 4096);
        byte[] gbkBytes = gbk.GetBytes(text);
        Assert.Equal(8193, gbkBytes.Length);

        ReadOnlySpan<byte> truncated8K = gbkBytes.AsSpan(0, 8192);
        Assert.True(ComputerMcp.L1.FileTools.LooksLikeGbk(truncated8K, isTruncatedSample: true));
        Assert.False(ComputerMcp.L1.FileTools.LooksLikeGbk(truncated8K, isTruncatedSample: false));
    }

    private sealed class StubUpstream(string id, string routePath) : IMcpUpstream
    {
        public string Id => id;
        public string RoutePath => routePath;
        public string Mode => "stub";
        public UpstreamState State => UpstreamState.Connected;
        public DateTimeOffset? LastActivityUtc => null;
        public string? LastError => null;

        public Task<JsonObject?> ForwardAsync(JsonObject request, CancellationToken ct = default) =>
            Task.FromResult<JsonObject?>(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = request["id"]?.DeepClone(),
                ["result"] = new JsonObject { ["tools"] = new JsonArray() },
            });

        public void Dispose() { }
    }
}
