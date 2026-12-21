using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
using ComputerMcp.Gui;
using ComputerMcp.L1;

namespace ComputerMcp.Server;

public sealed class McpServer
{
    private const int MaxTextResultChars = 24_000;

    private static readonly HashSet<string> SupportedProtocolVersions = new(StringComparer.Ordinal)
    {
        "2025-11-25",
        "2025-06-18",
        "2025-03-26",
        "2024-11-05",
    };

    private static readonly HashSet<string> DroppedLegacyGuiTools = new(StringComparer.Ordinal)
    {
        "get_ui_elements",
        "mouse_move",
        "get_screen_info",
        "wait_ms",
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly ProcessJobManager _jobManager;
    private readonly WorkspaceRulesInjector _rulesInjector;
    private readonly Core.AuditLogger _auditLogger;
    private readonly TokenMetricsCollector _tokenMetrics;
    private readonly GuiServer _guiServer;
    private readonly HashSet<string> _guiToolNames;
    private readonly IReadOnlyDictionary<string, IMcpUpstream> _upstreams;

    public McpServer(
        ProcessJobManager? jobManager = null,
        WorkspaceRulesInjector? rulesInjector = null,
        Core.AuditLogger? auditLogger = null,
        GuiServer? guiServer = null,
        IReadOnlyDictionary<string, IMcpUpstream>? upstreams = null,
        TokenMetricsCollector? tokenMetrics = null)
    {
        _jobManager = jobManager ?? new ProcessJobManager();
        _rulesInjector = rulesInjector ?? new WorkspaceRulesInjector();
        _auditLogger = auditLogger ?? new Core.AuditLogger();
        _tokenMetrics = tokenMetrics ?? new TokenMetricsCollector();
        _guiServer = guiServer ?? new GuiServer();
        _guiToolNames = ExtractGuiToolNames(_guiServer);
        _upstreams = upstreams ?? new Dictionary<string, IMcpUpstream>(StringComparer.OrdinalIgnoreCase);
        _tokenMetrics.RecordRouteSchema("/computer", GetAllToolDefinitions());
    }

    public TokenMetricsCollector TokenMetrics => _tokenMetrics;

    public void ClearSession(string sessionId) => _rulesInjector.ClearSession(sessionId);

    public async Task<JsonObject?> HandleMessageAsync(JsonObject msg, string sessionId = "stdio-default", string origin = "local")
    {
        JsonNode? idNode = msg["id"];
        bool hasId = idNode is not null;
        string method = msg["method"]?.GetValue<string>() ?? string.Empty;
        JsonObject? paramsObj = msg["params"] as JsonObject;

        switch (method)
        {
            case "initialize":
            {
                string reqVer = paramsObj?["protocolVersion"]?.GetValue<string>() ?? string.Empty;
                string ver = SupportedProtocolVersions.Contains(reqVer) ? reqVer : "2025-03-26";
                return hasId ? Ok(idNode!, new
                {
                    protocolVersion = ver,
                    capabilities = new { tools = new { } },
                    serverInfo = new { name = "computer-mcp", version = "1.1.0" },
                    instructions = "Unified 4-tier Windows Computer MCP: prefer L1 (run_cmd/read_file/edit_file/grep_code/find_files/dispatch_worker) over GUI; degrade to L2 (get_screen_snapshot/click_element/type_into_element) -> L3 (find_icon) -> L4 (take_screenshot/mouse/keyboard) only when no CLI/API exists. Workspace rules are auto-injected on first directory access.",
                }) : null;
            }

            case "notifications/initialized":
            case "notifications/cancelled":
                return null;

            case "ping":
                return hasId ? Ok(idNode!, new { }) : null;

            case "tools/list":
                return hasId ? Ok(idNode!, new { tools = GetAllToolDefinitions() }) : null;

            case "resources/list":
                return hasId ? Ok(idNode!, new { resources = Array.Empty<object>() }) : null;

            case "prompts/list":
                return hasId ? Ok(idNode!, new { prompts = Array.Empty<object>() }) : null;

            case "tools/call":
                if (!hasId) return null;
                return await HandleToolCallAsync(idNode!, paramsObj, sessionId, origin);

            default:
                return hasId ? Error(idNode!, -32601, $"Method not found: {method}") : null;
        }
    }

    private async Task<JsonObject> HandleToolCallAsync(JsonNode idNode, JsonObject? paramsObj, string sessionId, string origin)
    {
        string name = paramsObj?["name"]?.GetValue<string>() ?? string.Empty;
        JsonObject args = paramsObj?["arguments"] as JsonObject ?? new JsonObject();
        string tier = ResolveTier(name);
        int estInTokens = TokenEstimator.EstimateTextTokens(name) + TokenEstimator.EstimateJsonTokens(args);
        var sw = Stopwatch.StartNew();

        _auditLogger.LogStart(name, args, tier, origin);

        try
        {
            // Delegate L2-L4 GUI tools to battle-tested GuiServer
            if (_guiToolNames.Contains(name))
            {
                var guiReq = new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = idNode.DeepClone(),
                    ["method"] = "tools/call",
                    ["params"] = new JsonObject
                    {
                        ["name"] = name,
                        ["arguments"] = args.DeepClone(),
                    },
                };
                JsonObject? guiResp = await _guiServer.HandleMessageAsync(guiReq);
                sw.Stop();
                JsonObject finalGuiResp = guiResp ?? Ok(idNode, MakeTextResult(new { ok = true }));
                bool guiOk = finalGuiResp["error"] is null && finalGuiResp["result"]?["isError"]?.GetValue<bool>() != true;
                var (outTextTok, outImgTok) = TokenEstimator.EstimateMcpResponseTokens(finalGuiResp);
                int savedImgTok = guiOk && name == "get_screen_snapshot" && outImgTok == 0
                    ? TokenEstimator.EstimateSavedImageTokens()
                    : 0;
                _tokenMetrics.RecordToolCall("/computer", name, sessionId, origin, sw.ElapsedMilliseconds, guiOk, estInTokens, outTextTok, outImgTok, savedImgTok);
                _auditLogger.LogDone(name, args, sw.ElapsedMilliseconds, guiOk, tier, originOverride: origin, estInTokens: estInTokens, estOutTokens: outTextTok, estImgTokens: outImgTok);
                return finalGuiResp;
            }

            // Bridge calls to configured gateway upstreams (/qq, /bb, etc.)
            if (name == "upstream_call")
            {
                JsonObject upResp = await HandleUpstreamCallAsync(idNode, args);
                sw.Stop();
                bool upOk = upResp["error"] is null && upResp["result"]?["isError"]?.GetValue<bool>() != true;
                var (upTextTok, upImgTok) = TokenEstimator.EstimateMcpResponseTokens(upResp);
                string upRoute = args["route"]?.GetValue<string>() ?? "upstream";
                string upTool = args["tool"]?.GetValue<string>() ?? name;
                _tokenMetrics.RecordToolCall($"/{upRoute.TrimStart('/')}", upTool, sessionId, origin, sw.ElapsedMilliseconds, upOk, estInTokens, upTextTok, upImgTok);
                _auditLogger.LogDone(name, args, sw.ElapsedMilliseconds, upOk, tier, originOverride: origin, estInTokens: estInTokens, estOutTokens: upTextTok, estImgTokens: upImgTok);
                return upResp;
            }

            // L1 tools with automatic session-deduplicated workspace rule injection
            string? contextPath = ExtractContextPath(name, args);
            string? injectedRules = _rulesInjector.CollectNewRulesForPath(sessionId, contextPath);

            object payload = name switch
            {
                "run_cmd" => await HandleRunCmdAsync(args),
                "job_ctl" => await HandleJobCtlAsync(args),
                "read_file" => HandleReadFile(args),
                "write_file" => HandleWriteFile(args),
                "edit_file" => await HandleEditFileAsync(args),
                "list_dir" => HandleListDir(args),
                "grep_code" => await HandleGrepCodeAsync(args),
                "find_files" => await HandleFindFilesAsync(args),
                "fs_ops" => HandleFsOps(args),
                "dispatch_worker" => await HandleDispatchWorkerAsync(args),
                "upstream_tools" => await HandleUpstreamToolsAsync(args),
                _ => throw new ArgumentException($"未知工具: {name}"),
            };

            sw.Stop();
            JsonObject l1Resp = Ok(idNode, FormatL1Result(payload, injectedRules));
            var (l1TextTok, l1ImgTok) = TokenEstimator.EstimateMcpResponseTokens(l1Resp);
            _tokenMetrics.RecordToolCall("/computer", name, sessionId, origin, sw.ElapsedMilliseconds, ok: true, estInTokens, l1TextTok, l1ImgTok);
            _auditLogger.LogDone(name, args, sw.ElapsedMilliseconds, ok: true, tier, originOverride: origin, estInTokens: estInTokens, estOutTokens: l1TextTok, estImgTokens: l1ImgTok);
            return l1Resp;
        }
        catch (Exception ex)
        {
            sw.Stop();
            string errMsg = $"工具执行失败 ({name}): {ex.Message}";
            int errTok = TokenEstimator.EstimateTextTokens(errMsg);
            _tokenMetrics.RecordToolCall("/computer", name, sessionId, origin, sw.ElapsedMilliseconds, ok: false, estInTokens, errTok, 0);
            _auditLogger.LogDone(name, args, sw.ElapsedMilliseconds, ok: false, tier, error: ex.Message, originOverride: origin, estInTokens: estInTokens, estOutTokens: errTok, estImgTokens: 0);
            return Ok(idNode, new
            {
                isError = true,
                content = new object[]
                {
                    new { type = "text", text = errMsg }
                }
            });
        }
    }

    private async Task<object> HandleRunCmdAsync(JsonObject args)
    {
        string command = RequireString(args, "command");
        var check = SafetyGuard.CheckCommand(command);
        if (!check.Allowed)
        {
            throw new UnauthorizedAccessException($"[{check.Code}] {check.Reason} 建议：{check.Alternative}");
        }

        var confirmCheck = SafetyGuard.CheckHighRiskConfirmation("run_cmd", command, GetString(args, "confirmToken"));
        if (!confirmCheck.Allowed)
        {
            throw new UnauthorizedAccessException($"[{confirmCheck.Code}] {confirmCheck.Reason} {confirmCheck.Alternative}");
        }

        string shell = GetString(args, "shell") ?? "bash";
        string? cwd = GetString(args, "cwd");
        int timeoutMs = GetInt(args, "timeoutMs", ProcessJobManager.DefaultTimeoutMs);
        bool background = GetBool(args, "background", false);

        return await _jobManager.RunAsync(command, shell, cwd, timeoutMs, background);
    }

    private async Task<object> HandleJobCtlAsync(JsonObject args)
    {
        string action = (GetString(args, "action") ?? "list").Trim().ToLowerInvariant();
        return action switch
        {
            "list" => _jobManager.ListJobs(),
            "status" or "read_output" => _jobManager.GetJobStatus(RequireString(args, "jobId"), GetInt(args, "tailLines", 80)),
            "send_input" => await _jobManager.SendInputAsync(
                RequireString(args, "jobId"),
                args["input"]?.GetValue<string>() ?? throw new ArgumentException("send_input 缺少 input 参数"),
                GetBool(args, "appendNewline", true),
                GetInt(args, "waitMs", 500),
                GetInt(args, "tailLines", 80)),
            "kill" => _jobManager.KillJob(RequireString(args, "jobId")),
            _ => throw new ArgumentException($"不支持的 job_ctl action: {action}（允许: list | status | read_output | send_input | kill）"),
        };
    }

    private static object HandleReadFile(JsonObject args)
    {
        int offset = GetInt(args, "offset", 0);
        int length = GetInt(args, "length", 400);
        bool lineNumbers = GetBool(args, "lineNumbers", true);

        if (args["paths"] is JsonArray arr && arr.Count > 0)
        {
            var results = new List<object>();
            foreach (var item in arr)
            {
                string? p = item?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(p)) continue;
                try
                {
                    results.Add(FileTools.ReadFile(p, offset, length, lineNumbers));
                }
                catch (Exception ex)
                {
                    results.Add(new { path = p, error = ex.Message });
                }
            }
            return new { files = results };
        }

        string path = RequireString(args, "path");
        return FileTools.ReadFile(path, offset, length, lineNumbers);
    }

    private static object HandleWriteFile(JsonObject args)
    {
        string path = RequireString(args, "path");
        string content = args["content"]?.GetValue<string>() ?? throw new ArgumentException("缺少 content 参数");
        bool append = GetBool(args, "append", false);
        return FileTools.WriteFile(path, content, append);
    }

    private async Task<object> HandleEditFileAsync(JsonObject args)
    {
        string path = RequireString(args, "path");
        var edits = FileTools.ParseEdits(args);
        string? verifyCmd = GetString(args, "verifyCmd") ?? GetString(args, "verify_cmd");
        string? cwd = GetString(args, "cwd");
        return await FileTools.EditFileAsync(path, edits, verifyCmd, cwd, _jobManager);
    }

    private static object HandleListDir(JsonObject args)
    {
        string path = RequireString(args, "path");
        int depth = GetInt(args, "depth", 2);
        bool includeIgnored = GetBool(args, "includeIgnored", false);
        int maxEntries = GetInt(args, "maxEntries", 200);
        return FileTools.ListDir(path, depth, includeIgnored, maxEntries);
    }

    private static async Task<object> HandleGrepCodeAsync(JsonObject args)
    {
        string pattern = RequireString(args, "pattern");
        string path = RequireString(args, "path");
        string? glob = GetString(args, "glob");
        bool ignoreCase = GetBool(args, "ignoreCase", true);
        int maxResults = GetInt(args, "maxResults", 100);
        return await SearchTools.GrepCodeAsync(pattern, path, glob, ignoreCase, maxResults);
    }

    private static async Task<object> HandleFindFilesAsync(JsonObject args)
    {
        string path = RequireString(args, "path");
        string? pattern = GetString(args, "pattern");
        string? extension = GetString(args, "extension");
        int maxResults = GetInt(args, "maxResults", 150);
        bool includeIgnored = GetBool(args, "includeIgnored", false);
        return await SearchTools.FindFilesAsync(path, pattern, extension, maxResults, includeIgnored);
    }

    private static object HandleFsOps(JsonObject args)
    {
        string action = RequireString(args, "action");
        string path = RequireString(args, "path");
        string? destination = GetString(args, "destination");
        bool recursive = GetBool(args, "recursive", false);
        if (string.Equals(action, "delete", StringComparison.OrdinalIgnoreCase) && recursive)
        {
            var confirmCheck = SafetyGuard.CheckHighRiskConfirmation("fs_ops:delete_recursive", path, GetString(args, "confirmToken"));
            if (!confirmCheck.Allowed)
            {
                throw new UnauthorizedAccessException($"[{confirmCheck.Code}] {confirmCheck.Reason} {confirmCheck.Alternative}");
            }
        }
        return FileTools.FsOps(action, path, destination, recursive);
    }

    private async Task<object> HandleDispatchWorkerAsync(JsonObject args)
    {
        string workdir = RequireString(args, "workdir");
        string taskSpec = GetString(args, "taskSpec") ?? GetString(args, "task_spec")
            ?? throw new ArgumentException("缺少 taskSpec 参数");
        var allowedPaths = new List<string>();
        JsonArray? allowArr = args["allowedPaths"] as JsonArray ?? args["allowed_paths"] as JsonArray;
        if (allowArr is not null)
        {
            foreach (var item in allowArr)
            {
                string? s = item?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(s)) allowedPaths.Add(s);
            }
        }
        string? verifyCmd = GetString(args, "verifyCmd") ?? GetString(args, "verify_cmd");
        string channel = GetString(args, "channel") ?? "auto";
        int timeoutMs = GetInt(args, "timeoutMs", ProcessJobManager.DefaultTimeoutMs);

        return await WorkerTools.DispatchWorkerAsync(workdir, taskSpec, allowedPaths, verifyCmd, channel, timeoutMs, _jobManager);
    }

    private IMcpUpstream ResolveUpstream(string route)
    {
        string raw = route.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            throw new ArgumentException($"route 不能为空（可用路由: {FormatAvailableRoutes()}）");
        }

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

        throw new ArgumentException($"未找到上游路由: {route}（可用路由: {FormatAvailableRoutes()}）");
    }

    private string FormatAvailableRoutes()
    {
        if (_upstreams.Count == 0) return "无";
        return string.Join(", ", _upstreams
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => $"{kv.Key.TrimStart('/')} ({kv.Value.Id})"));
    }

    private async Task<object> HandleUpstreamToolsAsync(JsonObject args)
    {
        string? route = GetString(args, "route");
        if (string.IsNullOrWhiteSpace(route))
        {
            var routes = _upstreams
                .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => new
                {
                    route = kv.Key.TrimStart('/'),
                    path = kv.Key,
                    id = kv.Value.Id,
                    mode = kv.Value.Mode,
                    state = kv.Value.State.ToString().ToLowerInvariant(),
                    lastError = kv.Value.LastError,
                })
                .ToArray();
            return new { count = routes.Length, routes };
        }

        IMcpUpstream up = ResolveUpstream(route);
        var req = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
            ["params"] = new JsonObject(),
        };
        JsonObject? resp = await up.ForwardAsync(req);
        if (resp?["error"] is JsonNode errNode)
        {
            throw new InvalidOperationException($"上游 {up.Id} tools/list 返回错误: {errNode.ToJsonString()}");
        }

        JsonArray? rawTools = resp?["result"]?["tools"] as JsonArray;
        int total = rawTools?.Count ?? 0;
        string? filter = GetString(args, "filter")?.Trim();

        var filtered = new List<JsonObject>();
        if (rawTools is not null)
        {
            foreach (JsonNode? item in rawTools)
            {
                if (item is not JsonObject toolObj) continue;
                if (!string.IsNullOrEmpty(filter))
                {
                    string tName = toolObj["name"]?.GetValue<string>() ?? string.Empty;
                    string tDesc = toolObj["description"]?.GetValue<string>() ?? string.Empty;
                    if (!tName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        && !tDesc.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                filtered.Add(toolObj);
            }
        }

        bool? explicitSchema = args["includeSchema"] is null ? null : GetBool(args, "includeSchema", false);
        bool emitSchema = explicitSchema ?? (filtered.Count <= 10);

        var toolsOut = new List<object>(filtered.Count);
        foreach (JsonObject t in filtered)
        {
            string tName = t["name"]?.GetValue<string>() ?? string.Empty;
            string tDesc = t["description"]?.GetValue<string>() ?? string.Empty;
            if (emitSchema)
            {
                toolsOut.Add(new
                {
                    name = tName,
                    description = tDesc,
                    inputSchema = t["inputSchema"]?.DeepClone(),
                });
            }
            else
            {
                toolsOut.Add(new { name = tName, description = tDesc });
            }
        }

        return new
        {
            route = up.RoutePath.TrimStart('/'),
            path = up.RoutePath,
            id = up.Id,
            total,
            matched = filtered.Count,
            includeSchema = emitSchema,
            tools = toolsOut,
        };
    }

    private async Task<JsonObject> HandleUpstreamCallAsync(JsonNode idNode, JsonObject args)
    {
        IMcpUpstream up = ResolveUpstream(RequireString(args, "route"));
        string toolName = RequireString(args, "tool");
        JsonObject toolArgs = args["arguments"] as JsonObject ?? new JsonObject();

        var fwdReq = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = idNode.DeepClone(),
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = toolName,
                ["arguments"] = toolArgs.DeepClone(),
            },
        };

        JsonObject? resp = await up.ForwardAsync(fwdReq);
        if (resp is null)
        {
            return Ok(idNode, MakeTextResult(new { ok = true, route = up.RoutePath.TrimStart('/'), tool = toolName }));
        }

        if (resp["error"] is JsonNode errNode)
        {
            string errMsg = errNode["message"]?.GetValue<string>() ?? errNode.ToJsonString();
            return Ok(idNode, new
            {
                isError = true,
                content = new object[]
                {
                    new { type = "text", text = $"上游工具调用失败 ({up.Id}/{toolName}): {errMsg}" }
                }
            });
        }

        // Clamp oversized text content blocks to protect model context
        if (resp["result"]?["content"] is JsonArray contentArr)
        {
            foreach (JsonNode? block in contentArr)
            {
                if (block is JsonObject blockObj
                    && string.Equals(blockObj["type"]?.GetValue<string>(), "text", StringComparison.OrdinalIgnoreCase)
                    && blockObj["text"] is JsonNode textNode)
                {
                    string rawText = textNode.GetValue<string>();
                    if (rawText.Length > MaxTextResultChars)
                    {
                        var (clamped, _) = ProcessJobManager.TruncateOutput(rawText, MaxTextResultChars);
                        blockObj["text"] = clamped;
                    }
                }
            }
        }

        resp["id"] = idNode.DeepClone();
        return resp;
    }

    private static object FormatL1Result(object payload, string? injectedRules)
    {
        // Check if payload is a single image from read_file
        JsonNode? node = JsonSerializer.SerializeToNode(payload, JsonOpts);
        if (node is JsonObject obj && obj["isImage"]?.GetValue<bool>() == true)
        {
            string b64 = obj["base64"]?.GetValue<string>() ?? string.Empty;
            string mime = obj["mimeType"]?.GetValue<string>() ?? "image/png";
            var contentBlocks = new List<object>
            {
                new { type = "image", data = b64, mimeType = mime },
                new { type = "text", text = JsonSerializer.Serialize(new { path = obj["path"]?.GetValue<string>(), sizeBytes = obj["sizeBytes"]?.GetValue<long>() }, JsonOpts) },
            };
            if (!string.IsNullOrWhiteSpace(injectedRules))
            {
                contentBlocks.Add(new { type = "text", text = $"[_workspace_rules]\n{injectedRules}" });
            }
            return new { content = contentBlocks };
        }

        string json = JsonSerializer.Serialize(payload, JsonOpts);
        var (clamped, _) = ProcessJobManager.TruncateOutput(json, MaxTextResultChars);

        var blocks = new List<object>();
        if (!string.IsNullOrWhiteSpace(injectedRules))
        {
            blocks.Add(new { type = "text", text = $"[_workspace_rules]\n{injectedRules}" });
        }
        blocks.Add(new { type = "text", text = clamped });
        return new { content = blocks };
    }

    private static object MakeTextResult(object data) => new
    {
        content = new object[]
        {
            new { type = "text", text = JsonSerializer.Serialize(data, JsonOpts) }
        }
    };

    private static string? ExtractContextPath(string toolName, JsonObject args) => toolName switch
    {
        "run_cmd" => GetString(args, "cwd"),
        "dispatch_worker" => GetString(args, "workdir"),
        "read_file" => GetString(args, "path") ?? (args["paths"] is JsonArray a && a.Count > 0 ? a[0]?.GetValue<string>() : null),
        "write_file" or "edit_file" or "list_dir" or "grep_code" or "find_files" or "fs_ops" => GetString(args, "path"),
        _ => null,
    };

    private string ResolveTier(string toolName) => toolName switch
    {
        "run_cmd" or "job_ctl" or "read_file" or "write_file" or "edit_file" or "list_dir" or "grep_code" or "find_files" or "fs_ops" or "dispatch_worker" => "L1_CLI",
        "upstream_tools" or "upstream_call" => "UPSTREAM",
        "list_windows" or "focus_window" or "get_screen_snapshot" or "click_element" or "type_into_element" or "wait_for_ui" or "run_steps" or "annotate_screen" => "L2_UIA",
        "find_icon" => "L3_ICON",
        _ => "L4_VISION",
    };

    private JsonArray GetAllToolDefinitions()
    {
        var all = new JsonArray();
        foreach (var def in GetL1ToolDefinitions())
        {
            all.Add(JsonSerializer.SerializeToNode(def, JsonOpts));
        }

        if (_upstreams.Count > 0)
        {
            foreach (var def in GetUpstreamBridgeToolDefinitions())
            {
                all.Add(JsonSerializer.SerializeToNode(def, JsonOpts));
            }
        }

        var guiListReq = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 0,
            ["method"] = "tools/list",
        };
        JsonObject? guiResp = _guiServer.HandleMessage(guiListReq);
        if (guiResp?["result"]?["tools"] is JsonArray guiTools)
        {
            foreach (JsonNode? t in guiTools)
            {
                string? tName = t?["name"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(tName) || DroppedLegacyGuiTools.Contains(tName)) continue;
                all.Add(t!.DeepClone());
            }
        }

        return all;
    }

    private static HashSet<string> ExtractGuiToolNames(GuiServer guiServer)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        JsonObject? resp = guiServer.HandleMessage(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 0, ["method"] = "tools/list" });
        if (resp?["result"]?["tools"] is JsonArray arr)
        {
            foreach (JsonNode? t in arr)
            {
                string? name = t?["name"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(name) && !DroppedLegacyGuiTools.Contains(name)) set.Add(name);
            }
        }
        return set;
    }

    private static object[] GetL1ToolDefinitions() =>
    [
        new
        {
            name = "run_cmd",
            description = "L1 同步优先命令执行：支持 bash(Git Bash默认)/cmd/direct/pwsh，强制 UTF-8；默认等待 25s，超时自动转后台并返回 jobId，可用 job_ctl 轮询。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "command" },
                properties = new
                {
                    command = new { type = "string", description = "要执行的命令字符串。" },
                    shell = new { type = "string", @enum = new[] { "bash", "cmd", "direct", "pwsh" }, description = "执行环境，默认 bash (Git Bash)。" },
                    cwd = new { type = "string", description = "可选工作目录绝对路径。" },
                    timeoutMs = new { type = "integer", description = "同步等待毫秒数（默认 25000，超时自动转后台）。" },
                    background = new { type = "boolean", description = "为 true 时立即后台运行并返回 jobId。" },
                    confirmToken = new { type = "string", description = "可选：高危系统命令触发 ERR_CONFIRM_REQUIRED 后，获用户明确同意并传入的一次性确认令牌。" },
                }
            }
        },
        new
        {
            name = "job_ctl",
            description = "管理后台运行中的命令或 Worker 任务（list / status / read_output / send_input / kill）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "action" },
                properties = new
                {
                    action = new { type = "string", @enum = new[] { "list", "status", "read_output", "send_input", "kill" } },
                    jobId = new { type = "string", description = "status / read_output / send_input / kill 时必填。" },
                    input = new { type = "string", description = "send_input 时要写入进程 stdin 的文本。" },
                    appendNewline = new { type = "boolean", description = "send_input 时是否在末尾自动追加换行符（默认 true）。" },
                    waitMs = new { type = "integer", description = "send_input 写入后短等增量输出的毫秒数（默认 500，范围 0-10000）。" },
                    tailLines = new { type = "integer", description = "返回输出尾部行数（默认 80）。" },
                }
            }
        },
        new
        {
            name = "read_file",
            description = "读取单个或多个文件（默认带行号，支持 offset/length 与负偏移 tail，自动识别 UTF-8/UTF-16LE/ANSI，图片直接返回图像块）。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    path = new { type = "string", description = "单文件绝对路径。" },
                    paths = new { type = "array", items = new { type = "string" }, description = "可选：批量读取多个文件绝对路径。" },
                    offset = new { type = "integer", description = "起始行（0-based）；负值表示读取最后 N 行。" },
                    length = new { type = "integer", description = "最大读取行数（默认 400）。" },
                    lineNumbers = new { type = "boolean", description = "是否附加行号前缀（默认 true）。" },
                }
            }
        },
        new
        {
            name = "write_file",
            description = "UTF-8 无 BOM 原子写入或追加文件，自动创建缺失父目录。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "path", "content" },
                properties = new
                {
                    path = new { type = "string" },
                    content = new { type = "string" },
                    append = new { type = "boolean", description = "为 true 时追加写入，默认覆盖。" },
                }
            }
        },
        new
        {
            name = "edit_file",
            description = "原子多处精确替换（支持 edits[] 批量提交），保留原文件换行风格；可选附带 verifyCmd 改完直接在本机跑编译或测试。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "path" },
                properties = new
                {
                    path = new { type = "string" },
                    oldText = new { type = "string", description = "单块替换时的原文本。" },
                    newText = new { type = "string", description = "单块替换时的新文本。" },
                    expectedOccurrences = new { type = "integer", description = "期望匹配次数（默认 1）。" },
                    edits = new
                    {
                        type = "array",
                        description = "多块替换列表，每项包含 oldText、newText、可选 expectedOccurrences。",
                        items = new
                        {
                            type = "object",
                            required = new[] { "oldText", "newText" },
                            properties = new
                            {
                                oldText = new { type = "string" },
                                newText = new { type = "string" },
                                expectedOccurrences = new { type = "integer" },
                            }
                        }
                    },
                    verifyCmd = new { type = "string", description = "可选：编辑落盘后立刻执行的验证命令。" },
                    cwd = new { type = "string", description = "可选：verifyCmd 工作目录。" },
                }
            }
        },
        new
        {
            name = "list_dir",
            description = "列出目录树，默认过滤 .git/node_modules/bin/obj 并限制条数防爆上下文。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "path" },
                properties = new
                {
                    path = new { type = "string" },
                    depth = new { type = "integer", description = "递归深度 1-6（默认 2）。" },
                    includeIgnored = new { type = "boolean" },
                    maxEntries = new { type = "integer", description = "最大返回条数（默认 200）。" },
                }
            }
        },
        new
        {
            name = "grep_code",
            description = "直调本机 rg 同步检索代码（缺失时自动降级内置正则），单轮返回 file:line:text。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "pattern", "path" },
                properties = new
                {
                    pattern = new { type = "string" },
                    path = new { type = "string" },
                    glob = new { type = "string", description = "可选文件过滤 glob（如 *.cs）。" },
                    ignoreCase = new { type = "boolean", description = "默认 true。" },
                    maxResults = new { type = "integer", description = "默认 100。" },
                }
            }
        },
        new
        {
            name = "find_files",
            description = "直调本机 fd 同步按名称或扩展名检索文件（缺失时自动降级内置遍历）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "path" },
                properties = new
                {
                    path = new { type = "string" },
                    pattern = new { type = "string" },
                    extension = new { type = "string" },
                    maxResults = new { type = "integer", description = "默认 150。" },
                    includeIgnored = new { type = "boolean", description = "是否包含隐藏及 .gitignore 忽略的文件（默认 false；仍跳过 .git 目录）。" },
                }
            }
        },
        new
        {
            name = "fs_ops",
            description = "轻量文件管理：stat / mkdir / move / delete（受 Safety Guard 保护）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "action", "path" },
                properties = new
                {
                    action = new { type = "string", @enum = new[] { "stat", "mkdir", "move", "delete" } },
                    path = new { type = "string" },
                    destination = new { type = "string", description = "move 时必填。" },
                    recursive = new { type = "boolean", description = "delete 目录时是否递归。" },
                    confirmToken = new { type = "string", description = "可选：递归删除触发 ERR_CONFIRM_REQUIRED 后传入的一次性确认令牌。" },
                }
            }
        },
        new
        {
            name = "dispatch_worker",
            description = "L1 派单引擎：将清晰 Spec 派发给本机三池 CLI Worker（dsh-1214 / dsh / opencode / claude），自动代理隔离、遇限流降级、超时转后台，完成后自动核查越界文件与执行 verifyCmd。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "workdir", "taskSpec" },
                properties = new
                {
                    workdir = new { type = "string" },
                    taskSpec = new { type = "string", description = "自包含任务规格与验收要求。" },
                    allowedPaths = new { type = "array", items = new { type = "string" }, description = "允许修改的相对路径白名单。" },
                    verifyCmd = new { type = "string", description = "可选：Worker 结束后自动执行的验收命令。" },
                    channel = new { type = "string", @enum = new[] { "auto", "dsh-1214", "dsh", "opencode", "claude" }, description = "默认 auto。" },
                    timeoutMs = new { type = "integer", description = "同步等待毫秒数（默认 25000，超时转后台）。" },
                }
            }
        },
    ];

    private object[] GetUpstreamBridgeToolDefinitions()
    {
        string routesHint = FormatAvailableRoutes();
        return
        [
            new
            {
                name = "upstream_tools",
                description = $"按需查询网关挂载的上游 MCP 路由及其工具列表（当前可用路由: {routesHint}）。不传 route 时列出所有路由状态；传 route 时返回该路由的工具清单（可用 filter 按名称/描述筛选；结果 <=10 条或 includeSchema=true 时自动附带 inputSchema）。",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        route = new { type = "string", description = "可选：上游路由名或 ID（如 'qq'、'bb'）；省略时列出全部已挂载路由。" },
                        filter = new { type = "string", description = "可选：按工具名或描述子串过滤（不区分大小写）。" },
                        includeSchema = new { type = "boolean", description = "可选：是否强制包含每个工具的 inputSchema（默认在匹配数 <= 10 时自动包含）。" },
                    }
                }
            },
            new
            {
                name = "upstream_call",
                description = $"调用网关挂载的指定上游 MCP 工具（当前可用路由: {routesHint}）。先用 upstream_tools 查询目标工具名与参数，再通过本工具直接转发执行。",
                inputSchema = new
                {
                    type = "object",
                    required = new[] { "route", "tool" },
                    properties = new
                    {
                        route = new { type = "string", description = "上游路由名或 ID（如 'qq'、'bb'）。" },
                        tool = new { type = "string", description = "目标上游工具名称（如 'get_status'）。" },
                        arguments = new { type = "object", description = "可选：透传给上游工具的参数对象。" },
                    }
                }
            },
        ];
    }

    private static JsonObject Ok(JsonNode idNode, object result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode.DeepClone(),
        ["result"] = JsonSerializer.SerializeToNode(result, JsonOpts),
    };

    private static JsonObject Error(JsonNode idNode, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode.DeepClone(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        },
    };

    private static string RequireString(JsonObject args, string key)
    {
        string? v = GetString(args, key);
        if (string.IsNullOrWhiteSpace(v)) throw new ArgumentException($"缺少必填字符串参数: {key}");
        return v;
    }

    private static string? GetString(JsonObject args, string key)
    {
        try { return args[key]?.GetValue<string>(); } catch { return null; }
    }

    private static int GetInt(JsonObject args, string key, int def)
    {
        try { return args[key] is null ? def : args[key]!.GetValue<int>(); } catch { return def; }
    }

    private static bool GetBool(JsonObject args, string key, bool def)
    {
        try { return args[key] is null ? def : args[key]!.GetValue<bool>(); } catch { return def; }
    }
}
