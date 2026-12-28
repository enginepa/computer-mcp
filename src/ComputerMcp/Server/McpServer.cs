using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
#if WINDOWS_GUI
using ComputerMcp.Gui;
#endif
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
    private readonly IGuiBackend _guiBackend;
    private readonly HashSet<string> _guiToolNames;
    private readonly IReadOnlyDictionary<string, IMcpUpstream> _upstreams;
    private readonly EnvironmentProbe _envProbe;
    private readonly RuntimeSettings _settings;
    private readonly WorkerBindingStore _workerBindings;
    private readonly ApprovalQueue? _approvalQueue;
    private readonly ConcurrentDictionary<string, string> _sessionClientNames = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _sessionClientVersions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _sessionEnvEpochs = new(StringComparer.Ordinal);
    private int _activeCallCount;

    public McpServer(
        ProcessJobManager? jobManager = null,
        WorkspaceRulesInjector? rulesInjector = null,
        Core.AuditLogger? auditLogger = null,
        IGuiBackend? guiServer = null,
        IReadOnlyDictionary<string, IMcpUpstream>? upstreams = null,
        TokenMetricsCollector? tokenMetrics = null,
        EnvironmentProbe? envProbe = null,
        RuntimeSettings? settings = null,
        WorkerBindingStore? workerBindings = null,
        ApprovalQueue? approvalQueue = null)
    {
        _jobManager = jobManager ?? new ProcessJobManager();
        _rulesInjector = rulesInjector ?? new WorkspaceRulesInjector();
        _auditLogger = auditLogger ?? new Core.AuditLogger();
        _tokenMetrics = tokenMetrics ?? new TokenMetricsCollector();
#if WINDOWS_GUI
        _guiBackend = guiServer ?? new GuiServer();
#else
        _guiBackend = guiServer ?? (AndroidRootGuiBackend.IsAvailableOnCurrentHost()
            ? new AndroidRootGuiBackend()
            : new NullGuiBackend());
#endif
        _guiToolNames = ExtractGuiToolNames(_guiBackend);
        _upstreams = upstreams ?? new Dictionary<string, IMcpUpstream>(StringComparer.OrdinalIgnoreCase);
        _envProbe = envProbe ?? EnvironmentProbe.Current;
        _settings = settings ?? RuntimeSettings.Current;
        _workerBindings = workerBindings ?? new WorkerBindingStore(WorkerBindingStore.ResolveDefaultPersistPath());
        _approvalQueue = approvalQueue;
        if (_approvalQueue is not null)
        {
            _jobManager.OnJobCompleted += info => _approvalQueue.SyncSpawnedProcessCompletion(info);
        }
        _settings.Changed += data =>
        {
            if (data.Paused)
            {
                _jobManager.KillAllActive("runtime_paused");
            }
        };
        _tokenMetrics.RecordRouteSchema("/computer", GetAllToolDefinitions());
    }

    public TokenMetricsCollector TokenMetrics => _tokenMetrics;
    public int ActiveCallCount => Volatile.Read(ref _activeCallCount);
    public IGuiBackend GuiBackend => _guiBackend;
#if WINDOWS_GUI
    public StrategyCache? StrategyCache => (_guiBackend as GuiServer)?.SnapshotEngine.StrategyCache;
#endif
    public WorkerBindingStore WorkerBindings => _workerBindings;

    public void ClearSession(string sessionId)
    {
        _rulesInjector.ClearSession(sessionId);
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            _sessionClientNames.TryRemove(sessionId, out _);
            _sessionClientVersions.TryRemove(sessionId, out _);
        }
    }

    public string? GetClientName(string sessionId) =>
        !string.IsNullOrWhiteSpace(sessionId) && _sessionClientNames.TryGetValue(sessionId, out string? name)
            ? name
            : null;

    public string ResolveModule(string toolName) => toolName switch
    {
        "read_file" or "write_file" or "edit_file" or "list_dir" or "fs_ops" => "file",
        "grep_code" or "find_files" => "search",
        "run_cmd" or "job_ctl" => "shell",
        "dispatch_worker" => "worker",
        "upstream_tools" or "upstream_call" => "upstream",
        _ when _guiToolNames.Contains(toolName) => "gui",
        _ => "gui",
    };

    public IReadOnlyDictionary<string, string[]> GetToolsByModule()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string mod in EndpointGroupConfig.ValidModules)
        {
            map[mod] = [];
        }
        JsonArray all = GetAllToolDefinitions();
        foreach (JsonNode? t in all)
        {
            string? name = t?["name"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name)) continue;
            string mod = ResolveModule(name);
            if (!map.TryGetValue(mod, out var list))
            {
                list = [];
                map[mod] = list;
            }
            list.Add(name);
        }
        return map.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<JsonObject?> HandleMessageAsync(
        JsonObject msg,
        string sessionId = "stdio-default",
        string origin = "local",
        EndpointGroupConfig? group = null,
        string? userAgent = null)
    {
        JsonNode? idNode = msg["id"];
        bool hasId = idNode is not null;
        string method = msg["method"]?.GetValue<string>() ?? string.Empty;
        JsonObject? paramsObj = msg["params"] as JsonObject;

        switch (method)
        {
            case "initialize":
            {
                if (paramsObj?["clientInfo"] is JsonObject clientInfoObj)
                {
                    string? clientName = GetString(clientInfoObj, "name")?.Trim();
                    string? clientVer = GetString(clientInfoObj, "version")?.Trim();
                    if (!string.IsNullOrWhiteSpace(sessionId) && !string.IsNullOrWhiteSpace(clientName))
                    {
                        _sessionClientNames[sessionId] = clientName;
                        if (!string.IsNullOrWhiteSpace(clientVer))
                        {
                            _sessionClientVersions[sessionId] = clientVer;
                        }
                        else
                        {
                            _sessionClientVersions.TryRemove(sessionId, out _);
                        }
                    }
                }
                string reqVer = paramsObj?["protocolVersion"]?.GetValue<string>() ?? string.Empty;
                string ver = SupportedProtocolVersions.Contains(reqVer) ? reqVer : "2025-03-26";
                string envSummary = _envProbe.BuildCompactSummary(_settings);
                if (!string.IsNullOrWhiteSpace(sessionId))
                {
                    _sessionEnvEpochs[sessionId] = _envProbe.EnvEpoch;
                }
                return hasId ? Ok(idNode!, new
                {
                    protocolVersion = ver,
                    capabilities = new { tools = new { } },
                    serverInfo = new { name = "computer-mcp", version = AppVersion.Current },
                    instructions = $"Prefer L1 (run_cmd/read_file/edit_file/grep_code/find_files/dispatch_worker) -> L2 (get_screen_snapshot/click_element/type_into_element) -> L3 (find_icon) -> L4 (take_screenshot/mouse/keyboard). Workspace rules auto-inject once per dir. {envSummary}",
                }) : null;
            }

            case "notifications/initialized":
            case "notifications/cancelled":
                return null;

            case "ping":
                return hasId ? Ok(idNode!, new { }) : null;

            case "tools/list":
                return hasId ? Ok(idNode!, new { tools = FilterToolsForGroup(GetAllToolDefinitions(), group) }) : null;

            case "resources/list":
                return hasId ? Ok(idNode!, new { resources = Array.Empty<object>() }) : null;

            case "prompts/list":
                return hasId ? Ok(idNode!, new { prompts = Array.Empty<object>() }) : null;

            case "tools/call":
                if (!hasId) return null;
                return await HandleToolCallAsync(idNode!, paramsObj, sessionId, origin, group, userAgent);

            default:
                return hasId ? Error(idNode!, -32601, $"Method not found: {method}") : null;
        }
    }

    private JsonArray FilterToolsForGroup(JsonArray allTools, EndpointGroupConfig? group)
    {
        if (group is null) return allTools;
        var filtered = new JsonArray();
        foreach (JsonNode? t in allTools)
        {
            string? tName = t?["name"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(tName)) continue;
            string mod = ResolveModule(tName);
            if (group.IsToolAllowed(tName, mod))
            {
                filtered.Add(t!.DeepClone());
            }
        }
        return filtered;
    }

    private string? ResolveCallerClient(string sessionId, string? userAgent)
    {
        string? known = GetClientName(sessionId);
        if (!string.IsNullOrWhiteSpace(known))
        {
            if (_sessionClientVersions.TryGetValue(sessionId, out string? ver) && !string.IsNullOrWhiteSpace(ver))
            {
                return $"{known}/{ver}";
            }
            return known;
        }
        if (string.IsNullOrWhiteSpace(userAgent)) return null;
        string clean = Core.AuditLogger.RedactSensitiveText(userAgent.Replace('\r', ' ').Replace('\n', ' ').Trim());
        return clean.Length <= 64 ? clean : clean[..61] + "...";
    }

    private static readonly Dictionary<string, string[]> L1AllowedParams = new(StringComparer.Ordinal)
    {
        ["run_cmd"] = ["command", "shell", "cwd", "timeoutMs", "background", "confirmToken"],
        ["job_ctl"] = ["action", "jobId", "input", "appendNewline", "waitMs", "tailLines", "confirmToken"],
        ["read_file"] = ["path", "paths", "offset", "length", "lineNumbers"],
        ["write_file"] = ["path", "content", "append"],
        ["edit_file"] = ["path", "oldText", "newText", "expectedOccurrences", "edits", "files", "verifyCmd", "verify_cmd", "cwd", "confirmToken"],
        ["list_dir"] = ["path", "depth", "includeIgnored", "maxEntries"],
        ["grep_code"] = ["pattern", "patterns", "path", "glob", "ignoreCase", "maxResults", "contextLines"],
        ["find_files"] = ["path", "pattern", "extension", "maxResults", "includeIgnored"],
        ["fs_ops"] = ["action", "path", "destination", "recursive", "confirmToken"],
        ["dispatch_worker"] = ["workdir", "taskSpec", "task_spec", "allowedPaths", "allowed_paths", "verifyCmd", "verify_cmd", "tier", "channel", "model", "resumeSessionId", "fromJobId", "from_job_id", "timeoutMs", "background", "confirmToken"],
        ["upstream_tools"] = ["route", "filter", "includeSchema"],
        ["upstream_call"] = ["route", "tool", "arguments"],
    };

    private static readonly HashSet<string> MutatingL1Tools = new(StringComparer.Ordinal)
    {
        "run_cmd", "write_file", "edit_file", "fs_ops", "dispatch_worker", "job_ctl", "upstream_call",
    };

    private static void ValidateL1Arguments(string name, JsonObject args)
    {
        if (!L1AllowedParams.TryGetValue(name, out string[]? allowed)) return;
        var allowedSet = new HashSet<string>(allowed, StringComparer.Ordinal);
        List<string>? unknown = null;
        foreach (var kv in args)
        {
            if (!allowedSet.Contains(kv.Key))
            {
                unknown ??= new List<string>();
                unknown.Add(kv.Key);
            }
        }
        if (unknown is not null)
        {
            throw new ArgumentException(ParameterMatcher.FormatUnknownParamsMessage(name, unknown, allowed));
        }
    }

    private async Task<JsonObject> HandleToolCallAsync(
        JsonNode idNode,
        JsonObject? paramsObj,
        string sessionId,
        string origin,
        EndpointGroupConfig? group = null,
        string? userAgent = null)
    {
        string name = paramsObj?["name"]?.GetValue<string>() ?? string.Empty;
        JsonObject args = paramsObj?["arguments"] as JsonObject ?? new JsonObject();
        string tier = ResolveTier(name);
        string routePath = group?.Path ?? "/computer";
        bool safetyEnabled = group?.SafetyGuardEnabled ?? true;
        bool injectRules = group?.InjectWorkspaceRules ?? true;
        string? callerClient = ResolveCallerClient(sessionId, userAgent);
        var attribution = new CallerAttribution(
            CallerClient: callerClient,
            EndpointGroup: routePath,
            ToolName: name);
        int estInTokens = TokenEstimator.EstimateTextTokens(name) + TokenEstimator.EstimateJsonTokens(args);
        var sw = Stopwatch.StartNew();

        Interlocked.Increment(ref _activeCallCount);
        _auditLogger.LogStart(name, args, tier, origin);

        try
        {
            if (group is not null && !string.IsNullOrWhiteSpace(name))
            {
                string module = ResolveModule(name);
                if (!group.IsToolAllowed(name, module))
                {
                    throw new UnauthorizedAccessException($"[ERR_TOOL_DISABLED_IN_GROUP] 工具 '{name}' 未在分组 '{group.Path}' 中启用（模块: {module}）。");
                }
            }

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
                JsonObject? guiResp = await _guiBackend.HandleMessageAsync(guiReq);
                sw.Stop();
                JsonObject finalGuiResp = guiResp ?? Ok(idNode, MakeTextResult(new { ok = true }));
                bool guiOk = finalGuiResp["error"] is null && finalGuiResp["result"]?["isError"]?.GetValue<bool>() != true;
                string? guiErr = guiOk ? null : ExtractRpcErrorMessage(finalGuiResp);
                var (outTextTok, outImgTok) = TokenEstimator.EstimateMcpResponseTokens(finalGuiResp);
                int savedImgTok = guiOk && name == "get_screen_snapshot" && outImgTok == 0
                    ? TokenEstimator.EstimateSavedImageTokens()
                    : 0;
                _tokenMetrics.RecordToolCall(routePath, name, sessionId, origin, sw.ElapsedMilliseconds, guiOk, estInTokens, outTextTok, outImgTok, savedImgTok);
                _auditLogger.LogDone(name, args, sw.ElapsedMilliseconds, guiOk, tier, error: guiErr, originOverride: origin, estInTokens: estInTokens, estOutTokens: outTextTok, estImgTokens: outImgTok);
                return finalGuiResp;
            }

            ValidateL1Arguments(name, args);

            if (_settings.Paused && MutatingL1Tools.Contains(name))
            {
                bool isReadOnlyFsStat = name == "fs_ops" && string.Equals(GetString(args, "action"), "stat", StringComparison.OrdinalIgnoreCase);
                bool isAllowedJobCtl = name == "job_ctl" && !string.Equals(GetString(args, "action"), "send_input", StringComparison.OrdinalIgnoreCase);
                if (!isReadOnlyFsStat && !isAllowedJobCtl)
                {
                    throw new UnauthorizedAccessException("ERR_PAUSED: ComputerMcp 当前处于暂停/急停状态，请在托盘或 /ui 恢复后再执行变更操作。");
                }
            }

            // Bridge calls to configured gateway upstreams (/upstream-a, /tools, etc.)
            if (name == "upstream_call")
            {
                JsonObject upResp = await HandleUpstreamCallAsync(idNode, args);
                sw.Stop();
                bool upOk = upResp["error"] is null && upResp["result"]?["isError"]?.GetValue<bool>() != true;
                string? upErr = upOk ? null : ExtractRpcErrorMessage(upResp);
                var (upTextTok, upImgTok) = TokenEstimator.EstimateMcpResponseTokens(upResp);
                string upRoute = args["route"]?.GetValue<string>() ?? "upstream";
                string upTool = args["tool"]?.GetValue<string>() ?? name;
                _tokenMetrics.RecordToolCall($"/{upRoute.TrimStart('/')}", upTool, sessionId, origin, sw.ElapsedMilliseconds, upOk, estInTokens, upTextTok, upImgTok);
                _auditLogger.LogDone(name, args, sw.ElapsedMilliseconds, upOk, tier, error: upErr, originOverride: origin, estInTokens: estInTokens, estOutTokens: upTextTok, estImgTokens: upImgTok);
                return upResp;
            }

            // L1 tools with automatic session-deduplicated workspace rule injection
            string? injectedRules = null;
            if (injectRules)
            {
                string? contextPath = ExtractContextPath(name, args);
                IEnumerable<string>? excludeRulePaths = string.Equals(name, "read_file", StringComparison.Ordinal)
                    ? ExtractReadFileTargets(args)
                    : null;
                injectedRules = _rulesInjector.CollectNewRulesForPath(
                    sessionId,
                    contextPath,
                    excludeRulePaths,
                    _settings.GlobalRuleFilenames,
                    _settings.TrustedWorkspaceRoots);
            }

            string? envDeltaNote = CollectSessionEnvDelta(sessionId);
            if (!string.IsNullOrWhiteSpace(envDeltaNote))
            {
                injectedRules = string.IsNullOrWhiteSpace(injectedRules)
                    ? envDeltaNote
                    : $"{envDeltaNote}\n{injectedRules}";
            }

            using IDisposable fileSessionScope = FileTools.BeginSessionScope(sessionId);
            object payload = name switch
            {
                "run_cmd" => await HandleRunCmdAsync(args, sessionId, safetyEnabled, attribution),
                "job_ctl" => await HandleJobCtlAsync(args, sessionId, safetyEnabled, attribution),
                "read_file" => HandleReadFile(args, group),
                "write_file" => HandleWriteFile(args),
                "edit_file" => await HandleEditFileAsync(args, sessionId, safetyEnabled, attribution),
                "list_dir" => HandleListDir(args, group),
                "grep_code" => await HandleGrepCodeAsync(args, group),
                "find_files" => await HandleFindFilesAsync(args, group),
                "fs_ops" => await HandleFsOpsAsync(args, sessionId, safetyEnabled, attribution),
                "dispatch_worker" => await HandleDispatchWorkerAsync(args, sessionId, group, safetyEnabled, attribution),
                "upstream_tools" => await HandleUpstreamToolsAsync(args),
                _ => throw new ArgumentException($"未知工具: {name}"),
            };

            sw.Stop();
            bool execOk = IsPayloadExecutionOk(payload);
            string? l1Err = execOk ? null : ExtractPayloadErrorMessage(payload);
            JsonObject l1Resp = Ok(idNode, FormatL1Result(payload, injectedRules));
            var (l1TextTok, l1ImgTok) = TokenEstimator.EstimateMcpResponseTokens(l1Resp);
            _tokenMetrics.RecordToolCall(routePath, name, sessionId, origin, sw.ElapsedMilliseconds, ok: execOk, estInTokens, l1TextTok, l1ImgTok);
            _auditLogger.LogDone(name, args, sw.ElapsedMilliseconds, ok: execOk, tier, error: l1Err, originOverride: origin, estInTokens: estInTokens, estOutTokens: l1TextTok, estImgTokens: l1ImgTok);
            return l1Resp;
        }
        catch (ApprovalPendingException aprEx)
        {
            sw.Stop();
            ApprovalCheckResult apr = aprEx.Result;
            bool hasDeferredJob = !string.IsNullOrWhiteSpace(apr.JobId);
            var pendingPayload = new
            {
                status = "awaiting_approval",
                code = apr.Code ?? "ERR_APPROVAL_REQUIRED",
                jobId = apr.JobId,
                approvalId = apr.ApprovalId,
                approveUrl = apr.ApproveUrl,
                expiresAt = apr.ExpiresAtUtc?.ToString("O"),
                hint = hasDeferredJob
                    ? $"Hand approveUrl to the user. Once approved, the server auto-executes jobId=\"{apr.JobId}\" in background (inspect with job_ctl status; do not poll more than twice). Legacy fallback: confirmToken=\"approval:{apr.ApprovalId}\"."
                    : $"Approve in /ui/approve then retry with confirmToken=\"approval:{apr.ApprovalId}\"",
            };
            JsonObject aprResp = Ok(idNode, new
            {
                isError = true,
                content = new object[]
                {
                    new { type = "text", text = JsonSerializer.Serialize(pendingPayload, JsonOpts) }
                },
                structuredContent = pendingPayload,
            });
            var (aprOutTok, aprImgTok) = TokenEstimator.EstimateMcpResponseTokens(aprResp);
            _tokenMetrics.RecordToolCall(routePath, name, sessionId, origin, sw.ElapsedMilliseconds, ok: false, estInTokens, aprOutTok, aprImgTok);
            _auditLogger.LogDone(name, args, sw.ElapsedMilliseconds, ok: false, tier, error: aprEx.Message, originOverride: origin, estInTokens: estInTokens, estOutTokens: aprOutTok, estImgTokens: aprImgTok);
            return aprResp;
        }
        catch (Exception ex)
        {
            sw.Stop();
            string errMsg = EgressDlp.RedactOutput($"工具执行失败 ({name}): {ex.Message}", _settings);
            int errTok = TokenEstimator.EstimateTextTokens(errMsg);
            _tokenMetrics.RecordToolCall(routePath, name, sessionId, origin, sw.ElapsedMilliseconds, ok: false, estInTokens, errTok, 0);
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
        finally
        {
            Interlocked.Decrement(ref _activeCallCount);
        }
    }

    internal static bool IsPayloadExecutionOk(object? payload)
    {
        if (payload is null) return true;
        if (payload is CommandRunResult cmdRes)
        {
            return !string.Equals(cmdRes.Status, "failed", StringComparison.OrdinalIgnoreCase)
                && (cmdRes.ExitCode is null || cmdRes.ExitCode == 0);
        }

        var type = payload.GetType();
        var statusProp = type.GetProperty("status");
        if (statusProp?.GetValue(payload) is string status &&
            string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var okProp = type.GetProperty("ok");
        if (okProp?.GetValue(payload) is bool okVal && !okVal)
        {
            return false;
        }

        return true;
    }

    internal static string? ExtractRpcErrorMessage(JsonObject? resp)
    {
        if (resp is null) return "empty response";
        string? errMsg = resp["error"]?["message"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(errMsg)) return errMsg.Trim();
        if (resp["error"] is JsonNode errNode)
        {
            string raw = errNode.ToJsonString();
            if (!string.IsNullOrWhiteSpace(raw)) return raw;
        }
        if (resp["result"]?["content"] is JsonArray contentArr)
        {
            foreach (JsonNode? item in contentArr)
            {
                if (item is JsonObject obj &&
                    string.Equals(obj["type"]?.GetValue<string>(), "text", StringComparison.OrdinalIgnoreCase))
                {
                    string? txt = obj["text"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(txt)) return txt.Trim();
                }
            }
            foreach (JsonNode? item in contentArr)
            {
                string? txt = item?["text"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(txt)) return txt.Trim();
            }
        }
        return "tool returned isError=true";
    }

    internal static string? ExtractPayloadErrorMessage(object? payload)
    {
        if (payload is null) return "execution failed";

        if (payload is CommandRunResult cmdRes)
        {
            string? tail = GetLastNonEmptyLine(cmdRes.Stderr) ?? GetLastNonEmptyLine(cmdRes.Stdout);
            string codePart = cmdRes.ExitCode.HasValue ? $"exitCode={cmdRes.ExitCode.Value}" : $"status={cmdRes.Status}";
            return string.IsNullOrWhiteSpace(tail) ? codePart : $"{codePart}: {tail}";
        }

        Type type = payload.GetType();
        string? directErr = GetStringProperty(type, payload, "error")
            ?? GetStringProperty(type, payload, "message")
            ?? GetStringProperty(type, payload, "reason")
            ?? GetStringProperty(type, payload, "note");
        if (!string.IsNullOrWhiteSpace(directErr))
        {
            return directErr.Trim();
        }

        string? stderrTail = GetLastNonEmptyLine(
            GetStringProperty(type, payload, "stderrTail")
            ?? GetStringProperty(type, payload, "workerStderr")
            ?? GetStringProperty(type, payload, "stderr"));
        string? stdoutTail = GetLastNonEmptyLine(
            GetStringProperty(type, payload, "stdoutTail")
            ?? GetStringProperty(type, payload, "workerStdout")
            ?? GetStringProperty(type, payload, "stdout"));
        string? bestLine = stderrTail ?? stdoutTail;

        PropertyInfo? exitCodeProp = type.GetProperty("exitCode", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        object? exitCodeVal = exitCodeProp?.GetValue(payload);
        string? statusVal = GetStringProperty(type, payload, "status");

        if (exitCodeVal is int ec)
        {
            return string.IsNullOrWhiteSpace(bestLine) ? $"exitCode={ec}" : $"exitCode={ec}: {bestLine}";
        }
        if (!string.IsNullOrWhiteSpace(bestLine))
        {
            return string.IsNullOrWhiteSpace(statusVal) ? bestLine : $"status={statusVal}: {bestLine}";
        }
        if (!string.IsNullOrWhiteSpace(statusVal))
        {
            return $"status={statusVal}";
        }

        return "execution failed";
    }

    private static string? GetStringProperty(Type type, object instance, string propName)
    {
        PropertyInfo? prop = type.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        return prop?.GetValue(instance) as string;
    }

    private static string? GetLastNonEmptyLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string[] lines = text.Split('\n');
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            string line = lines[i].TrimEnd('\r').Trim();
            if (line.Length > 0) return line;
        }
        return null;
    }

    private async Task<object> HandleRunCmdAsync(JsonObject args, string sessionId, bool safetyEnabled, CallerAttribution attribution)
    {
        string command = RequireString(args, "command");
        var check = safetyEnabled
            ? SafetyGuard.CheckCommand(command)
            : SafetyGuard.CheckHardPowerControl(command);
        if (!check.Allowed)
        {
            throw new UnauthorizedAccessException($"[{check.Code}] {check.Reason} 建议：{check.Alternative}");
        }

        string? cwd = GetString(args, "cwd");
        string effectiveCwd = string.IsNullOrWhiteSpace(cwd) ? Environment.CurrentDirectory : cwd;
        string? explicitShell = GetString(args, "shell");
        string shell = string.IsNullOrWhiteSpace(explicitShell) ? _settings.DefaultShell : explicitShell;
        int defaultTimeout = _settings.DefaultRunCmdTimeoutMs > 0 ? _settings.DefaultRunCmdTimeoutMs : ProcessJobManager.DefaultTimeoutMs;
        int timeoutMs = ResolveEffectiveSyncTimeoutMs(args, sessionId, defaultTimeout, isWorker: false);
        bool background = GetBool(args, "background", false);

        string? consumedApprovalId = null;
        if (safetyEnabled)
        {
            consumedApprovalId = await EnsureHighRiskApprovedAsync(
                "run_cmd",
                command,
                GetString(args, "confirmToken"),
                sessionId,
                effectiveCwd,
                attribution,
                deferredExecutor: async () => await _jobManager.RunAsync(command, shell, cwd, timeoutMs, background: true, attribution: attribution, sessionId: sessionId));
        }

        try
        {
            CommandRunResult runRes = await _jobManager.RunAsync(command, shell, cwd, timeoutMs, background, attribution: attribution, sessionId: sessionId);
            if (consumedApprovalId is not null)
            {
                _approvalQueue?.MarkExecutionCompleted(consumedApprovalId, runRes);
            }
            return runRes;
        }
        catch (Exception ex)
        {
            if (consumedApprovalId is not null)
            {
                _approvalQueue?.MarkExecutionFailed(consumedApprovalId, ex.Message);
            }
            throw;
        }
    }

    private sealed class ApprovalPendingException(ApprovalCheckResult result)
        : UnauthorizedAccessException($"[{result.Code}] {result.Reason}")
    {
        public ApprovalCheckResult Result { get; } = result;
    }

    internal int ResolveEffectiveSyncTimeoutMs(JsonObject args, string sessionId, int defaultTimeoutMs, bool isWorker)
    {
        int explicitOrDefault = GetInt(args, "timeoutMs", defaultTimeoutMs);
        ClientTimeoutOverride? ov = _settings.MatchClientTimeoutOverride(GetClientName(sessionId));
        int? clientCap = isWorker ? ov?.WorkerTimeoutMs : ov?.RunCmdTimeoutMs;
        if (clientCap.HasValue && clientCap.Value > 0)
        {
            return Math.Min(explicitOrDefault, clientCap.Value);
        }
        return explicitOrDefault;
    }

    private TimeSpan ResolveApprovalWaitTimeout(string sessionId)
    {
        ClientTimeoutOverride? ov = _settings.MatchClientTimeoutOverride(GetClientName(sessionId));
        int capMs = Math.Clamp(_settings.ApprovalSyncWaitMs, 0, 60_000);
        if (ov?.RunCmdTimeoutMs is int rc && rc > 0) capMs = Math.Min(capMs, rc);
        if (ov?.WorkerTimeoutMs is int wk && wk > 0) capMs = Math.Min(capMs, wk);
        return TimeSpan.FromMilliseconds(capMs);
    }

    private async Task<string?> EnsureHighRiskApprovedAsync(
        string tool,
        string targetOrCommand,
        string? confirmToken,
        string sessionId,
        string? cwd,
        CallerAttribution? attribution = null,
        Func<Task<object>>? deferredExecutor = null)
    {
        if (!_settings.HighRiskConfirmEnabled) return null;

        string? riskLabel = SafetyGuard.MatchHighRiskLabel(tool, targetOrCommand);
        if (riskLabel is null) return null;

        if (_approvalQueue is not null)
        {
            ApprovalCheckResult apr = await _approvalQueue.CheckOrEnqueueAsync(
                tool,
                targetOrCommand,
                riskLabel,
                confirmToken,
                sessionId,
                cwd,
                attribution: attribution,
                waitTimeoutOverride: ResolveApprovalWaitTimeout(sessionId),
                deferredExecutor: deferredExecutor);
            if (!apr.Allowed)
            {
                if (string.Equals(apr.Status, "awaiting_approval", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ApprovalPendingException(apr);
                }
                throw new UnauthorizedAccessException($"[{apr.Code}] {apr.Reason}");
            }
            if (_settings.Paused)
            {
                const string pauseReason = "ERR_PAUSED: ComputerMcp 当前处于暂停/急停状态，已阻止高危操作执行。";
                if (!string.IsNullOrWhiteSpace(apr.ApprovalId))
                {
                    _approvalQueue.MarkExecutionFailed(apr.ApprovalId, pauseReason);
                }
                throw new UnauthorizedAccessException("[ERR_PAUSED] ComputerMcp 当前处于暂停/急停状态，已阻止高危操作执行。");
            }
            return apr.ApprovalId;
        }

        var confirmCheck = SafetyGuard.CheckHighRiskConfirmation(tool, targetOrCommand, confirmToken, sessionId, cwd);
        if (!confirmCheck.Allowed)
        {
            throw new UnauthorizedAccessException($"[{confirmCheck.Code}] {confirmCheck.Reason} {confirmCheck.Alternative}");
        }
        return null;
    }

    private static void EnsureApprovalJobOwnership(ApprovalRecord aprRec, string sessionId)
    {
        if (string.Equals(aprRec.SessionId, "*", StringComparison.Ordinal))
        {
            return;
        }
        string normSession = string.IsNullOrWhiteSpace(sessionId) ? "*" : sessionId.Trim();
        if (!string.Equals(aprRec.SessionId, normSession, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"[ERR_APPROVAL_MISMATCH] 任务 {aprRec.DeferredJobId} 属于其他会话，当前会话无权访问。");
        }
    }

    private async Task<object> HandleJobCtlAsync(JsonObject args, string sessionId, bool safetyEnabled, CallerAttribution attribution)
    {
        string action = (GetString(args, "action") ?? "list").Trim().ToLowerInvariant();
        if (action == "send_input")
        {
            string jobId = RequireString(args, "jobId");
            if (_approvalQueue?.GetByJobId(jobId) is ApprovalRecord aprTarget)
            {
                EnsureApprovalJobOwnership(aprTarget, sessionId);
                ApprovalExecutionSnapshot snap = _approvalQueue.GetExecutionSnapshot(aprTarget);
                if (string.IsNullOrWhiteSpace(snap.SpawnedProcessJobId))
                {
                    throw new InvalidOperationException($"任务 {aprTarget.DeferredJobId} 当前状态为 {snap.ExecutionStatus}，暂无可交互的后台进程。");
                }
                jobId = snap.SpawnedProcessJobId;
            }
            string input = args["input"]?.GetValue<string>() ?? throw new ArgumentException("send_input 缺少 input 参数");
            var cmdCheck = safetyEnabled
                ? SafetyGuard.CheckCommand(input)
                : SafetyGuard.CheckHardPowerControl(input);
            if (!cmdCheck.Allowed)
            {
                throw new UnauthorizedAccessException($"[{cmdCheck.Code}] {cmdCheck.Reason} 建议：{cmdCheck.Alternative}");
            }
            bool appendNewline = GetBool(args, "appendNewline", true);
            int waitMs = GetInt(args, "waitMs", 500);
            int tailLines = GetInt(args, "tailLines", 80);
            string? consumedApprovalId = null;
            if (safetyEnabled)
            {
                consumedApprovalId = await EnsureHighRiskApprovedAsync(
                    "job_ctl:send_input",
                    input,
                    GetString(args, "confirmToken"),
                    sessionId,
                    null,
                    attribution,
                    deferredExecutor: () => _jobManager.SendInputAsync(jobId, input, appendNewline, waitMs, tailLines, sessionId: sessionId));
            }
            try
            {
                object sendRes = await _jobManager.SendInputAsync(jobId, input, appendNewline, waitMs, tailLines, sessionId: sessionId);
                if (consumedApprovalId is not null)
                {
                    _approvalQueue?.MarkExecutionCompleted(consumedApprovalId, sendRes);
                }
                return sendRes;
            }
            catch (Exception ex)
            {
                if (consumedApprovalId is not null)
                {
                    _approvalQueue?.MarkExecutionFailed(consumedApprovalId, ex.Message);
                }
                throw;
            }
        }

        if (action is "status" or "read_output")
        {
            string jobId = RequireString(args, "jobId");
            int tailLines = GetInt(args, "tailLines", 80);
            if (_approvalQueue?.GetByJobId(jobId) is ApprovalRecord aprRec)
            {
                EnsureApprovalJobOwnership(aprRec, sessionId);
                return BuildApprovalJobStatusPayload(aprRec, tailLines, sessionId);
            }
            return _jobManager.GetJobStatus(jobId, tailLines, sessionId);
        }

        if (action == "kill")
        {
            string jobId = RequireString(args, "jobId");
            if (_approvalQueue?.GetByJobId(jobId) is ApprovalRecord aprRec)
            {
                EnsureApprovalJobOwnership(aprRec, sessionId);
                ApprovalExecutionSnapshot snap = _approvalQueue.GetExecutionSnapshot(aprRec);
                if (snap.Status == ApprovalStatus.Pending)
                {
                    if (_approvalQueue.TryDecide(aprRec.Id, approve: false, decidedBy: "job_ctl:kill"))
                    {
                        return new { jobId = aprRec.DeferredJobId, approvalId = aprRec.Id, killed = true, status = "denied" };
                    }
                    snap = _approvalQueue.GetExecutionSnapshot(aprRec);
                }
                if (!string.IsNullOrWhiteSpace(snap.SpawnedProcessJobId))
                {
                    return _jobManager.KillJob(snap.SpawnedProcessJobId, sessionId);
                }
                return new { jobId = aprRec.DeferredJobId, approvalId = aprRec.Id, killed = false, status = snap.ExecutionStatus };
            }
            return _jobManager.KillJob(jobId, sessionId);
        }

        return action switch
        {
            "list" => _jobManager.ListJobs(sessionId),
            _ => throw new ArgumentException($"不支持的 job_ctl action: {action}（允许: list | status | read_output | send_input | kill）"),
        };
    }

    private object BuildApprovalJobStatusPayload(ApprovalRecord rec, int tailLines, string sessionId)
    {
        ApprovalExecutionSnapshot snap = _approvalQueue!.GetExecutionSnapshot(rec);
        if (snap.Status == ApprovalStatus.Pending)
        {
            int pollCount = rec.IncrementPollCount();
            bool stopPolling = pollCount > 2;
            return new
            {
                jobId = rec.DeferredJobId,
                approvalId = rec.Id,
                tool = rec.Tool,
                riskLabel = rec.RiskLabel,
                status = "awaiting_approval",
                approveUrl = _approvalQueue.BuildApproveUrl(rec),
                expiresAt = rec.ExpiresAtUtc.ToString("O"),
                pollCount,
                stopPolling,
                nextAction = stopPolling ? "hand_off_approve_url_to_user" : "wait_for_user_approval",
                hint = stopPolling
                    ? "已轮询待审批任务超过 2 次，请立即停止轮询并将 approveUrl 交给用户审批；用户批准后服务端会自动在后台执行。"
                    : "任务正在等待用户审批；用户批准后服务端会自动执行，请勿高频轮询。",
            };
        }

        if (snap.Status is ApprovalStatus.Denied or ApprovalStatus.Expired)
        {
            return new
            {
                jobId = rec.DeferredJobId,
                approvalId = rec.Id,
                tool = rec.Tool,
                status = snap.Status.ToString().ToLowerInvariant(),
                stopPolling = true,
                nextAction = "inform_user",
                decidedBy = snap.DecidedBy,
                decidedAt = snap.DecidedAtUtc?.ToString("O"),
            };
        }

        if (snap.Status == ApprovalStatus.Approved && !snap.HasDeferredExecutor)
        {
            return new
            {
                jobId = rec.DeferredJobId,
                approvalId = rec.Id,
                tool = rec.Tool,
                status = "approved_awaiting_retry",
                stopPolling = true,
                nextAction = "retry_with_confirm_token",
                decidedBy = snap.DecidedBy,
                decidedAt = snap.DecidedAtUtc?.ToString("O"),
                hint = $"审批单 {rec.Id} 已批准；该操作不支持后台自动执行，请携带 confirmToken=\"approval:{rec.Id}\" 重试原请求。",
            };
        }

        if (!string.IsNullOrWhiteSpace(snap.SpawnedProcessJobId)
            && _jobManager.TryGetJobStatusSnapshot(snap.SpawnedProcessJobId, tailLines, out var liveSnap, sessionId)
            && liveSnap is not null)
        {
            if (!string.Equals(liveSnap.Status, "running", StringComparison.OrdinalIgnoreCase)
                && string.Equals(snap.ExecutionStatus, "running", StringComparison.OrdinalIgnoreCase))
            {
                _approvalQueue.SyncSpawnedProcessSnapshot(rec.Id, liveSnap);
            }
            return new
            {
                jobId = rec.DeferredJobId,
                spawnedJobId = liveSnap.JobId,
                approvalId = rec.Id,
                tool = rec.Tool,
                label = liveSnap.Label,
                cwd = liveSnap.Cwd,
                status = liveSnap.Status,
                exitCode = liveSnap.ExitCode,
                startedAt = liveSnap.StartedAt,
                endedAt = liveSnap.EndedAt,
                elapsedMs = liveSnap.ElapsedMs,
                stdoutTail = liveSnap.StdoutTail,
                stderrTail = liveSnap.StderrTail,
            };
        }

        if (string.Equals(snap.ExecutionStatus, "completed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(snap.ExecutionStatus, "killed", StringComparison.OrdinalIgnoreCase))
        {
            if (snap.ExecutionResult is CommandRunResult cmdRes)
            {
                return new
                {
                    jobId = rec.DeferredJobId,
                    approvalId = rec.Id,
                    tool = rec.Tool,
                    status = cmdRes.Status,
                    exitCode = cmdRes.ExitCode,
                    stdout = cmdRes.Stdout,
                    stderr = cmdRes.Stderr,
                    durationMs = cmdRes.DurationMs,
                    truncated = cmdRes.Truncated,
                    shellUsed = cmdRes.ShellUsed,
                    startedAt = snap.ExecutionStartedAtUtc?.ToString("O"),
                    endedAt = snap.ExecutionEndedAtUtc?.ToString("O"),
                };
            }

            return new
            {
                jobId = rec.DeferredJobId,
                approvalId = rec.Id,
                tool = rec.Tool,
                status = snap.ExecutionStatus,
                startedAt = snap.ExecutionStartedAtUtc?.ToString("O"),
                endedAt = snap.ExecutionEndedAtUtc?.ToString("O"),
                result = snap.ExecutionResult,
            };
        }

        if (string.Equals(snap.ExecutionStatus, "failed", StringComparison.OrdinalIgnoreCase))
        {
            return new
            {
                jobId = rec.DeferredJobId,
                approvalId = rec.Id,
                tool = rec.Tool,
                status = "failed",
                error = snap.ExecutionError,
                startedAt = snap.ExecutionStartedAtUtc?.ToString("O"),
                endedAt = snap.ExecutionEndedAtUtc?.ToString("O"),
            };
        }

        return new
        {
            jobId = rec.DeferredJobId,
            approvalId = rec.Id,
            tool = rec.Tool,
            status = "running",
            startedAt = snap.ExecutionStartedAtUtc?.ToString("O"),
        };
    }

    private static object HandleReadFile(JsonObject args, EndpointGroupConfig? group = null)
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
                    if (group is not null)
                    {
                        var groupCheck = EgressDlp.CheckReadPath(p, group);
                        if (!groupCheck.Allowed)
                        {
                            throw new InvalidOperationException($"[{groupCheck.Code}] {groupCheck.Reason} 建议：{groupCheck.Alternative}");
                        }
                    }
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
        if (group is not null)
        {
            var groupCheck = EgressDlp.CheckReadPath(path, group);
            if (!groupCheck.Allowed)
            {
                throw new InvalidOperationException($"[{groupCheck.Code}] {groupCheck.Reason} 建议：{groupCheck.Alternative}");
            }
        }
        return FileTools.ReadFile(path, offset, length, lineNumbers);
    }

    private static object HandleWriteFile(JsonObject args)
    {
        string path = RequireString(args, "path");
        string content = args["content"]?.GetValue<string>() ?? throw new ArgumentException("缺少 content 参数");
        bool append = GetBool(args, "append", false);
        return FileTools.WriteFile(path, content, append);
    }

    private async Task<object> HandleEditFileAsync(JsonObject args, string sessionId, bool safetyEnabled, CallerAttribution attribution)
    {
        string? verifyCmd = GetString(args, "verifyCmd") ?? GetString(args, "verify_cmd");
        string? cwd = GetString(args, "cwd");
        bool hasFiles = args["files"] is JsonArray;

        if (hasFiles)
        {
            List<FileEditSpec> specs = FileTools.ParseFileEdits(args);
            bool verifyCmdApprovedMulti = !safetyEnabled;
            string? consumedApprovalIdMulti = null;
            if (!string.IsNullOrWhiteSpace(verifyCmd) && _approvalQueue is not null)
            {
                var cmdCheck = safetyEnabled
                    ? SafetyGuard.CheckCommand(verifyCmd)
                    : SafetyGuard.CheckHardPowerControl(verifyCmd);
                if (!cmdCheck.Allowed)
                {
                    throw new UnauthorizedAccessException($"[{cmdCheck.Code}] {cmdCheck.Reason} 建议：{cmdCheck.Alternative}");
                }
                if (safetyEnabled)
                {
                    string effectiveCwd = string.IsNullOrWhiteSpace(cwd)
                        ? (Path.GetDirectoryName(Path.GetFullPath(specs[0].Path)) ?? Environment.CurrentDirectory)
                        : cwd;
                    consumedApprovalIdMulti = await EnsureHighRiskApprovedAsync("run_cmd", verifyCmd, GetString(args, "confirmToken"), sessionId, effectiveCwd, attribution);
                    verifyCmdApprovedMulti = true;
                }
            }
            try
            {
                object multiRes = await FileTools.EditFilesAsync(specs, verifyCmd, cwd, _jobManager, verifyCmdApprovedMulti);
                if (consumedApprovalIdMulti is not null)
                {
                    _approvalQueue?.MarkExecutionCompleted(consumedApprovalIdMulti, multiRes);
                }
                return multiRes;
            }
            catch (Exception ex)
            {
                if (consumedApprovalIdMulti is not null)
                {
                    _approvalQueue?.MarkExecutionFailed(consumedApprovalIdMulti, ex.Message);
                }
                throw;
            }
        }

        string path = RequireString(args, "path");
        var edits = FileTools.ParseEdits(args);
        bool verifyCmdApproved = !safetyEnabled;
        string? consumedApprovalId = null;
        if (!string.IsNullOrWhiteSpace(verifyCmd) && _approvalQueue is not null)
        {
            var cmdCheck = safetyEnabled
                ? SafetyGuard.CheckCommand(verifyCmd)
                : SafetyGuard.CheckHardPowerControl(verifyCmd);
            if (!cmdCheck.Allowed)
            {
                throw new UnauthorizedAccessException($"[{cmdCheck.Code}] {cmdCheck.Reason} 建议：{cmdCheck.Alternative}");
            }
            if (safetyEnabled)
            {
                string effectiveCwd = string.IsNullOrWhiteSpace(cwd)
                    ? (Path.GetDirectoryName(Path.GetFullPath(path)) ?? Environment.CurrentDirectory)
                    : cwd;
                consumedApprovalId = await EnsureHighRiskApprovedAsync("run_cmd", verifyCmd, GetString(args, "confirmToken"), sessionId, effectiveCwd, attribution);
                verifyCmdApproved = true;
            }
        }
        try
        {
            object singleRes = await FileTools.EditFileAsync(path, edits, verifyCmd, cwd, _jobManager, verifyCmdApproved);
            if (consumedApprovalId is not null)
            {
                _approvalQueue?.MarkExecutionCompleted(consumedApprovalId, singleRes);
            }
            return singleRes;
        }
        catch (Exception ex)
        {
            if (consumedApprovalId is not null)
            {
                _approvalQueue?.MarkExecutionFailed(consumedApprovalId, ex.Message);
            }
            throw;
        }
    }

    private static object HandleListDir(JsonObject args, EndpointGroupConfig? group = null)
    {
        string path = RequireString(args, "path");
        int depth = GetInt(args, "depth", 2);
        bool includeIgnored = GetBool(args, "includeIgnored", false);
        int maxEntries = GetInt(args, "maxEntries", 200);
        return FileTools.ListDir(path, depth, includeIgnored, maxEntries, group);
    }

    private static async Task<object> HandleGrepCodeAsync(JsonObject args, EndpointGroupConfig? group = null)
    {
        string path = RequireString(args, "path");
        string? glob = GetString(args, "glob");
        bool ignoreCase = GetBool(args, "ignoreCase", true);
        int maxResults = GetInt(args, "maxResults", 100);
        int contextLines = GetInt(args, "contextLines", 0);

        if (args["patterns"] is JsonArray patArr && patArr.Count > 0)
        {
            var patterns = patArr
                .Select(n => n?.GetValue<string>() ?? string.Empty)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
            return await SearchTools.GrepCodeBatchAsync(patterns, path, glob, ignoreCase, maxResults, contextLines, group);
        }

        string pattern = RequireString(args, "pattern");
        return await SearchTools.GrepCodeAsync(pattern, path, glob, ignoreCase, maxResults, contextLines, group);
    }

    private static async Task<object> HandleFindFilesAsync(JsonObject args, EndpointGroupConfig? group = null)
    {
        string path = RequireString(args, "path");
        string? pattern = GetString(args, "pattern");
        string? extension = GetString(args, "extension");
        int maxResults = GetInt(args, "maxResults", 150);
        bool includeIgnored = GetBool(args, "includeIgnored", false);
        return await SearchTools.FindFilesAsync(path, pattern, extension, maxResults, includeIgnored, group);
    }

    private async Task<object> HandleFsOpsAsync(JsonObject args, string sessionId, bool safetyEnabled, CallerAttribution attribution)
    {
        string action = RequireString(args, "action");
        string path = RequireString(args, "path");
        string? destination = GetString(args, "destination");
        bool recursive = GetBool(args, "recursive", false);
        string? consumedApprovalId = null;
        if (safetyEnabled && string.Equals(action, "delete", StringComparison.OrdinalIgnoreCase) && recursive)
        {
            consumedApprovalId = await EnsureHighRiskApprovedAsync(
                "fs_ops:delete_recursive",
                path,
                GetString(args, "confirmToken"),
                sessionId,
                null,
                attribution,
                deferredExecutor: () => Task.FromResult(FileTools.FsOps(action, path, destination, recursive)));
        }
        try
        {
            object fsRes = FileTools.FsOps(action, path, destination, recursive);
            if (consumedApprovalId is not null)
            {
                _approvalQueue?.MarkExecutionCompleted(consumedApprovalId, fsRes);
            }
            return fsRes;
        }
        catch (Exception ex)
        {
            if (consumedApprovalId is not null)
            {
                _approvalQueue?.MarkExecutionFailed(consumedApprovalId, ex.Message);
            }
            throw;
        }
    }

    private async Task<object> HandleDispatchWorkerAsync(
        JsonObject args,
        string sessionId,
        EndpointGroupConfig? group,
        bool safetyEnabled,
        CallerAttribution attribution)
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
        bool verifyCmdApproved = !safetyEnabled;
        string? consumedApprovalId = null;
        string? tier = GetString(args, "tier");
        string channel = GetString(args, "channel") ?? "auto";

        if (group is not null && group.AllowedModelPools is { Count: > 0 })
        {
            if (!string.IsNullOrWhiteSpace(tier))
            {
                if (!group.IsModelPoolAllowed(tier))
                {
                    throw new UnauthorizedAccessException($"[ERR_WORKER_POOL_NOT_ALLOWED_IN_GROUP] 分组 '{group.Path}' 不允许使用模型池 '{tier}'（允许: {string.Join(", ", group.AllowedModelPools)}）。");
                }
            }
            else if (string.Equals(channel.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
            {
                tier = group.AllowedModelPools[0];
            }
            else
            {
                WorkerPolicySettings policy = _settings.WorkerPolicy;
                bool allowedViaPool = group.AllowedModelPools.Any(poolName =>
                {
                    WorkerTierRoute? pool = policy.FindTier(poolName);
                    return pool is not null && pool.Targets.Any(t =>
                        string.Equals(t.Channel, channel.Trim(), StringComparison.OrdinalIgnoreCase));
                });
                if (!allowedViaPool)
                {
                    throw new UnauthorizedAccessException($"[ERR_WORKER_POOL_NOT_ALLOWED_IN_GROUP] 分组 '{group.Path}' 不允许使用通道 '{channel}'（仅限模型池: {string.Join(", ", group.AllowedModelPools)}）。");
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(verifyCmd) && _approvalQueue is not null)
        {
            var cmdCheck = safetyEnabled
                ? SafetyGuard.CheckCommand(verifyCmd)
                : SafetyGuard.CheckHardPowerControl(verifyCmd);
            if (!cmdCheck.Allowed)
            {
                throw new UnauthorizedAccessException($"[{cmdCheck.Code}] {cmdCheck.Reason} 建议：{cmdCheck.Alternative}");
            }
            if (safetyEnabled)
            {
                string effectiveCwd = Path.GetFullPath(workdir);
                consumedApprovalId = await EnsureHighRiskApprovedAsync("run_cmd", verifyCmd, GetString(args, "confirmToken"), sessionId, effectiveCwd, attribution);
                verifyCmdApproved = true;
            }
        }

        string? model = GetString(args, "model");
        string? resumeSessionId = GetString(args, "resumeSessionId");
        string? fromJobId = GetString(args, "fromJobId") ?? GetString(args, "from_job_id");
        int defaultWorkerTimeout = _settings.DefaultWorkerTimeoutMs > 0 ? _settings.DefaultWorkerTimeoutMs : WorkerTools.DefaultTimeoutMs;
        int timeoutMs = ResolveEffectiveSyncTimeoutMs(args, sessionId, defaultWorkerTimeout, isWorker: true);
        bool background = GetBool(args, "background", false);

        try
        {
            object workerRes = await WorkerTools.DispatchWorkerAsync(
                workdir,
                taskSpec,
                allowedPaths,
                verifyCmd,
                channel,
                timeoutMs,
                _jobManager,
                model,
                resumeSessionId,
                fromJobId,
                _workerBindings,
                _settings.WorkerBindings,
                verifyCmdApproved,
                background,
                workerPolicy: _settings.WorkerPolicy,
                tier: tier,
                attribution: attribution,
                safetyGuardEnabled: safetyEnabled,
                sessionId: sessionId);
            if (consumedApprovalId is not null)
            {
                _approvalQueue?.MarkExecutionCompleted(consumedApprovalId, workerRes);
            }
            return workerRes;
        }
        catch (Exception ex)
        {
            if (consumedApprovalId is not null)
            {
                _approvalQueue?.MarkExecutionFailed(consumedApprovalId, ex.Message);
            }
            throw;
        }
    }

    private static List<string> ExtractReadFileTargets(JsonObject args)
    {
        var list = new List<string>();
        string? single = GetString(args, "path");
        if (!string.IsNullOrWhiteSpace(single)) list.Add(single);
        if (args["paths"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                string? s = item?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(s)) list.Add(s);
            }
        }
        return list;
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

    private string? CollectSessionEnvDelta(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return null;
        _ = _envProbe.GetReport();
        long currentEpoch = _envProbe.EnvEpoch;
        if (!_sessionEnvEpochs.TryGetValue(sessionId, out long lastEpoch))
        {
            _sessionEnvEpochs[sessionId] = currentEpoch;
            return null;
        }
        if (lastEpoch == currentEpoch) return null;
        EnvironmentDelta? delta = _envProbe.CheckDrift(lastEpoch);
        _sessionEnvEpochs[sessionId] = currentEpoch;
        return delta is not null && !string.IsNullOrWhiteSpace(delta.Summary)
            ? $"[_env_delta] epoch {delta.PreviousEpoch}->{delta.CurrentEpoch}: {delta.Summary}"
            : null;
    }

    private object FormatL1Result(object payload, string? injectedRules)
    {
        // Check if payload is a single image from read_file
        JsonNode? node = JsonSerializer.SerializeToNode(payload, JsonOpts);
        if (node is JsonObject obj && obj["isImage"]?.GetValue<bool>() == true)
        {
            string b64 = obj["base64"]?.GetValue<string>() ?? string.Empty;
            string mime = obj["mimeType"]?.GetValue<string>() ?? "image/png";
            string metaJson = EgressDlp.RedactOutput(
                JsonSerializer.Serialize(new { path = obj["path"]?.GetValue<string>(), sizeBytes = obj["sizeBytes"]?.GetValue<long>() }, JsonOpts),
                _settings);
            var contentBlocks = new List<object>
            {
                new { type = "image", data = b64, mimeType = mime },
                new { type = "text", text = metaJson },
            };
            if (!string.IsNullOrWhiteSpace(injectedRules))
            {
                contentBlocks.Add(new { type = "text", text = $"[_workspace_rules]\n{EgressDlp.RedactOutput(injectedRules, _settings)}" });
            }
            return new { content = contentBlocks };
        }

        string json = EgressDlp.RedactOutput(JsonSerializer.Serialize(payload, JsonOpts), _settings);
        var (clamped, _) = ProcessJobManager.TruncateOutput(json, MaxTextResultChars);

        var blocks = new List<object>();
        if (!string.IsNullOrWhiteSpace(injectedRules))
        {
            blocks.Add(new { type = "text", text = $"[_workspace_rules]\n{EgressDlp.RedactOutput(injectedRules, _settings)}" });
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
        "edit_file" => GetString(args, "path") ?? (args["files"] is JsonArray f && f.Count > 0 ? (f[0] as JsonObject)?["path"]?.GetValue<string>() : null),
        "write_file" or "list_dir" or "grep_code" or "find_files" or "fs_ops" => GetString(args, "path"),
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
        JsonObject? guiResp = _guiBackend.HandleMessage(guiListReq);
        if (guiResp?["result"]?["tools"] is JsonArray guiTools)
        {
            foreach (JsonNode? t in guiTools)
            {
                string? tName = t?["name"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(tName)) continue;
                all.Add(t!.DeepClone());
            }
        }

        return all;
    }

    private static HashSet<string> ExtractGuiToolNames(IGuiBackend guiBackend)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        JsonObject? resp = guiBackend.HandleMessage(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 0, ["method"] = "tools/list" });
        if (resp?["result"]?["tools"] is JsonArray arr)
        {
            foreach (JsonNode? t in arr)
            {
                string? name = t?["name"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(name)) set.Add(name);
            }
        }
        return set;
    }

    private static object Annot(bool readOnly, bool destructive, bool idempotent) => new
    {
        readOnlyHint = readOnly,
        destructiveHint = destructive,
        idempotentHint = idempotent,
    };

    private object[] GetL1ToolDefinitions()
    {
        string shortHint = _envProbe.BuildShortRuntimeHint(_settings);
        return
        [
        new
        {
            name = "run_cmd",
            description = $"L1 shell cmd (UTF-8, auto-bg). [{shortHint}]",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                required = new[] { "command" },
                properties = new
                {
                    command = new { type = "string" },
                    shell = new
                    {
                        type = "string",
                        @enum = OperatingSystem.IsWindows()
                            ? new[] { "bash", "cmd", "direct", "pwsh" }
                            : new[] { "bash", "sh", "zsh", "direct", "pwsh" },
                    },
                    cwd = new { type = "string" },
                    timeoutMs = new { type = "integer" },
                    background = new { type = "boolean" },
                    confirmToken = new { type = "string" },
                }
            }
        },
        new
        {
            name = "job_ctl",
            description = "Background jobs.",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                required = new[] { "action" },
                properties = new
                {
                    action = new { type = "string", @enum = new[] { "list", "status", "read_output", "send_input", "kill" } },
                    jobId = new { type = "string" },
                    input = new { type = "string" },
                    appendNewline = new { type = "boolean" },
                    waitMs = new { type = "integer" },
                    tailLines = new { type = "integer" },
                    confirmToken = new { type = "string" },
                }
            }
        },
        new
        {
            name = "read_file",
            description = "Read file(s) (lines/tail/img).",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    path = new { type = "string" },
                    paths = new { type = "array", items = new { type = "string" } },
                    offset = new { type = "integer" },
                    length = new { type = "integer" },
                    lineNumbers = new { type = "boolean" },
                }
            }
        },
        new
        {
            name = "write_file",
            description = "Atomic UTF-8 write/append.",
            annotations = Annot(false, true, true),
            inputSchema = new
            {
                type = "object",
                required = new[] { "path", "content" },
                properties = new
                {
                    path = new { type = "string" },
                    content = new { type = "string" },
                    append = new { type = "boolean" },
                }
            }
        },
        new
        {
            name = "edit_file",
            description = "Atomic replace + verifyCmd.",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    path = new { type = "string" },
                    oldText = new { type = "string" },
                    newText = new { type = "string" },
                    expectedOccurrences = new { type = "integer" },
                    edits = new
                    {
                        type = "array",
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
                    files = new
                    {
                        type = "array",
                        items = new { type = "object" },
                        description = "[{path, edits|oldText, newText}]",
                    },
                    verifyCmd = new { type = "string" },
                    cwd = new { type = "string" },
                    confirmToken = new { type = "string" },
                }
            }
        },
        new
        {
            name = "list_dir",
            description = "List directory tree.",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                required = new[] { "path" },
                properties = new
                {
                    path = new { type = "string" },
                    depth = new { type = "integer" },
                    includeIgnored = new { type = "boolean" },
                    maxEntries = new { type = "integer" },
                }
            }
        },
        new
        {
            name = "grep_code",
            description = "Search code (rg/regex; supports pattern or patterns[]).",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                required = new[] { "path" },
                properties = new
                {
                    pattern = new { type = "string" },
                    patterns = new { type = "array", items = new { type = "string" } },
                    path = new { type = "string" },
                    glob = new { type = "string" },
                    ignoreCase = new { type = "boolean" },
                    maxResults = new { type = "integer" },
                    contextLines = new { type = "integer" },
                }
            }
        },
        new
        {
            name = "find_files",
            description = "Find files (fd/walk).",
            annotations = Annot(true, false, true),
            inputSchema = new
            {
                type = "object",
                required = new[] { "path" },
                properties = new
                {
                    path = new { type = "string" },
                    pattern = new { type = "string" },
                    extension = new { type = "string" },
                    maxResults = new { type = "integer" },
                    includeIgnored = new { type = "boolean" },
                }
            }
        },
        new
        {
            name = "fs_ops",
            description = "stat/mkdir/move/delete.",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                required = new[] { "action", "path" },
                properties = new
                {
                    action = new { type = "string", @enum = new[] { "stat", "mkdir", "move", "delete" } },
                    path = new { type = "string" },
                    destination = new { type = "string" },
                    recursive = new { type = "boolean" },
                    confirmToken = new { type = "string" },
                }
            }
        },
        new
        {
            name = "dispatch_worker",
            description = "CLI worker (tier; pass fromJobId to resume agy).",
            annotations = Annot(false, true, false),
            inputSchema = new
            {
                type = "object",
                required = new[] { "workdir", "taskSpec" },
                properties = new
                {
                    workdir = new { type = "string" },
                    taskSpec = new { type = "string" },
                    allowedPaths = new { type = "array", items = new { type = "string" } },
                    verifyCmd = new { type = "string" },
                    tier = new { type = "string", description = "coding|deep|free" },
                    channel = new { type = "string", @enum = new[] { "auto", "agy", "dsh", "opencode", "claude" } },
                    model = new { type = "string" },
                    resumeSessionId = new { type = "string" },
                    fromJobId = new { type = "string" },
                    timeoutMs = new { type = "integer" },
                    background = new { type = "boolean" },
                    confirmToken = new { type = "string" },
                }
            }
        },
        ];
    }

    private object[] GetUpstreamBridgeToolDefinitions()
    {
        string routesHint = FormatAvailableRoutes();
        return
        [
            new
            {
                name = "upstream_tools",
                description = $"List mounted upstream routes/tools ({routesHint}).",
                annotations = Annot(true, false, true),
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        route = new { type = "string" },
                        filter = new { type = "string" },
                        includeSchema = new { type = "boolean" },
                    }
                }
            },
            new
            {
                name = "upstream_call",
                description = $"Call tool on upstream MCP route ({routesHint}).",
                annotations = Annot(false, true, false),
                inputSchema = new
                {
                    type = "object",
                    required = new[] { "route", "tool" },
                    properties = new
                    {
                        route = new { type = "string" },
                        tool = new { type = "string" },
                        arguments = new { type = "object" },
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
