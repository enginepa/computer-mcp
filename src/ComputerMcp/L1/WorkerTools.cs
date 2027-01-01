using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ComputerMcp.Core;

namespace ComputerMcp.L1;

public sealed record AgyUsageInfo(
    long? InputTokens,
    long? OutputTokens,
    long? ThinkingTokens,
    long? CacheReadTokens,
    long? TotalTokens);

public sealed record AgyRunMetadata(
    string? ConversationId,
    string? Status,
    double? DurationSeconds,
    int? NumTurns,
    AgyUsageInfo? Usage);

public static class WorkerTools
{
    public const string DefaultAgyModel = "gemini-helium-high";
    public const int DefaultTimeoutMs = 12_000;

    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly Regex RateLimitRegex = new(
        @"(429|rate[_\s-]?limit|too many requests|insufficient[_\s-]?balance|quota exceeded|cooling down)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SafeSessionIdRegex = new(
        @"^[A-Za-z0-9._-]{1,128}$",
        RegexOptions.Compiled);
    private static readonly Regex SafeModelRegex = new(
        @"^[A-Za-z0-9._:/-]{1,128}$",
        RegexOptions.Compiled);

    public static Task<object> DispatchWorkerAsync(
        string workdir,
        string taskSpec,
        List<string> allowedPaths,
        string? verifyCmd,
        string channel,
        int timeoutMs,
        ProcessJobManager jobManager,
        string? model = null,
        string? resumeSessionId = null,
        string? binding = null,
        WorkerBindingStore? bindingStore = null,
        WorkerBindingSettings? bindingSettings = null,
        bool verifyCmdApproved = false,
        bool background = false,
        WorkerPolicySettings? workerPolicy = null,
        string? tier = null,
        CallerAttribution? attribution = null,
        bool safetyGuardEnabled = true,
        string? sessionId = null) =>
        DispatchWorkerCoreAsync(
            workdir,
            taskSpec,
            allowedPaths,
            verifyCmd,
            channel,
            timeoutMs,
            jobManager,
            model,
            resumeSessionId,
            binding,
            bindingStore,
            bindingSettings,
            verifyCmdApproved,
            background,
            invocationBuilder: null,
            workerPolicy: workerPolicy,
            tier: tier,
            attribution: attribution,
            safetyGuardEnabled: safetyGuardEnabled,
            sessionId: sessionId);

    internal static async Task<object> DispatchWorkerCoreAsync(
        string workdir,
        string taskSpec,
        List<string> allowedPaths,
        string? verifyCmd,
        string channel,
        int timeoutMs,
        ProcessJobManager jobManager,
        string? model,
        string? resumeSessionId,
        string? binding,
        WorkerBindingStore? bindingStore,
        WorkerBindingSettings? bindingSettings,
        bool verifyCmdApproved,
        bool background,
        Func<string, string, string?, string?, (string Command, Dictionary<string, string> Env, bool Available, string? SkipReason)>? invocationBuilder,
        WorkerPolicySettings? workerPolicy = null,
        string? tier = null,
        CallerAttribution? attribution = null,
        bool safetyGuardEnabled = true,
        string? sessionId = null)
    {
        var guard = SafetyGuard.CheckWorkerSpec(taskSpec, allowedPaths);
        if (!guard.Allowed)
        {
            throw new UnauthorizedAccessException($"[{guard.Code}] {guard.Reason} 建议：{guard.Alternative}");
        }

        string fullWorkDir = Path.GetFullPath(workdir);
        if (!Directory.Exists(fullWorkDir))
        {
            throw new DirectoryNotFoundException($"工作目录不存在: {fullWorkDir}");
        }

        string? normalizedBinding = string.IsNullOrWhiteSpace(binding)
            ? null
            : WorkerBindingStore.NormalizeAndValidateAlias(binding);

        WorkerPolicySettings? effectivePolicy = workerPolicy;
        WorkerTierRoute? resolvedTier = null;
        List<(string Channel, string? Model)> candidates;
        string? explicitModelOverride = string.IsNullOrWhiteSpace(model) ? null : model.Trim();

        if (!string.IsNullOrWhiteSpace(tier))
        {
            effectivePolicy = workerPolicy ?? new WorkerPolicySettings();
            resolvedTier = effectivePolicy.FindTier(tier);
            if (resolvedTier is null)
            {
                var availableTiers = (effectivePolicy.Tiers is null || effectivePolicy.Tiers.Count == 0)
                    ? WorkerPolicySettings.CreateDefaultTiers()
                    : effectivePolicy.Tiers;
                string tierList = string.Join(" | ", availableTiers.Select(t => t.Name));
                throw new ArgumentException($"不支持的 worker tier: '{tier}'（可用档位: {tierList}）");
            }

            candidates = resolvedTier.Targets
                .Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Channel))
                .Select(t => (
                    Channel: t.Channel.Trim().ToLowerInvariant(),
                    Model: explicitModelOverride ?? (string.IsNullOrWhiteSpace(t.Model) ? null : t.Model.Trim())))
                .ToList();
        }
        else
        {
            string normalizedChannel = (channel ?? "auto").Trim().ToLowerInvariant();
            string[] channelOrder = normalizedChannel switch
            {
                "auto" when normalizedBinding is not null => ["agy", "dsh", "opencode", "claude"],
                "auto" => ["dsh", "opencode", "claude"],
                "agy" => ["agy"],
                "dsh" => ["dsh"],
                "opencode" => ["opencode"],
                "claude" => ["claude"],
                _ => throw new ArgumentException($"不支持的 worker channel: {channel}（允许: auto | agy | dsh | opencode | claude）"),
            };

            if (effectivePolicy is not null)
            {
                if (normalizedChannel != "auto")
                {
                    if (effectivePolicy.IsChannelDisabled(normalizedChannel))
                    {
                        throw new UnauthorizedAccessException($"[ERR_WORKER_CHANNEL_DISABLED] Worker 通道 '{normalizedChannel}' 已被策略禁用，请在 /ui 控制台启用后再调用。");
                    }

                    string? explicitEffectiveModel = ResolveEffectiveModel(normalizedChannel, model);
                    if (effectivePolicy.IsModelDisabled(normalizedChannel, explicitEffectiveModel, out string? preMatchedRule))
                    {
                        throw new UnauthorizedAccessException($"[ERR_WORKER_MODEL_DISABLED] Worker 通道 '{normalizedChannel}' 的模型 '{explicitEffectiveModel}' 已被规则 '{preMatchedRule}' 禁用，已拦截调用。");
                    }
                }
                else if (channelOrder.All(effectivePolicy.IsChannelDisabled))
                {
                    throw new UnauthorizedAccessException("[ERR_WORKER_CHANNEL_DISABLED] 所有候选 Worker 通道均已被策略禁用，请在 /ui 控制台至少启用一个通道。");
                }
            }

            candidates = channelOrder.Select(ch => (Channel: ch, Model: model)).ToList();
        }

        WorkerBindingStore? activeStore = bindingStore
            ?? (WorkerBindingStore.ResolveDefaultPersistPath() is string defaultPath
                ? new WorkerBindingStore(defaultPath)
                : null);
        IDisposable? bindingLease = null;
        if (normalizedBinding is not null && activeStore is not null)
        {
            if (!activeStore.TryAcquire(normalizedBinding, out bindingLease))
            {
                throw new InvalidOperationException($"[ERR_WORKER_JOB_BUSY] 上一单 '{normalizedBinding}' 仍在执行中，禁止并发续接同一会话；请等待当前任务完成，或去掉 fromJobId 新开任务。");
            }
        }

        string? specFile = null;
        bool specOwnershipTransferred = false;
        bool bindingLeaseOwnershipTransferred = false;
        try
        {
        string tempRoot = Environment.GetEnvironmentVariable("COMPUTER_MCP_TEMP_DIR") ?? Path.GetTempPath();
        Directory.CreateDirectory(tempRoot);
        specFile = Path.Combine(tempRoot, $"worker-spec-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Random.Shared.Next(1000, 9999)}.md");

        var fullSpec = new StringBuilder();
        fullSpec.AppendLine(taskSpec.Trim());
        string? ancestorHints = BuildAncestorWorkspaceHints(fullWorkDir);
        if (!string.IsNullOrWhiteSpace(ancestorHints))
        {
            fullSpec.AppendLine();
            fullSpec.AppendLine(ancestorHints);
        }
        fullSpec.AppendLine();
        fullSpec.AppendLine("## Hard Constraints (Enforced by ComputerMcp)");
        fullSpec.AppendLine("- Do NOT run `git commit`, `git push`, or modify `.local/` or `.env` files.");
        if (allowedPaths.Count > 0)
        {
            fullSpec.AppendLine("- Only create or modify files within the following allowlist:");
            foreach (string p in allowedPaths)
            {
                fullSpec.AppendLine($"  - `{p}`");
            }
        }
        File.WriteAllText(specFile, fullSpec.ToString(), Utf8NoBom);

        var attempts = new List<object>();
        CommandRunResult? finalRun = null;
        string? channelUsed = null;
        string? modelUsed = null;
        bool hadPolicySkip = false;
        bool hadUnavailable = false;
        WorkerBindingDecision? bindingDecision = null;
        bool retriedFreshAfterResumeFailure = false;

        foreach (var (ch, candidateModel) in candidates)
        {
            if (effectivePolicy is not null && effectivePolicy.IsChannelDisabled(ch))
            {
                hadPolicySkip = true;
                attempts.Add(new { channel = ch, model = candidateModel, skipped = true, reason = "disabled_by_policy" });
                continue;
            }

            string? effectiveModel = ResolveEffectiveModel(ch, candidateModel);
            if (effectivePolicy is not null && effectivePolicy.IsModelDisabled(ch, effectiveModel, out string? matchedRule))
            {
                if (resolvedTier is not null)
                {
                    hadPolicySkip = true;
                    attempts.Add(new { channel = ch, model = effectiveModel, skipped = true, reason = "model_disabled_by_policy", rule = matchedRule });
                    continue;
                }
                throw new UnauthorizedAccessException($"[ERR_WORKER_MODEL_DISABLED] Worker 通道 '{ch}' 的模型 '{effectiveModel}' 已被规则 '{matchedRule}' 禁用，已拦截调用。");
            }

            string? effectiveResumeId = resumeSessionId;
            if (normalizedBinding is not null &&
                activeStore is not null &&
                string.IsNullOrWhiteSpace(effectiveResumeId) &&
                string.Equals(ch, "agy", StringComparison.OrdinalIgnoreCase))
            {
                string resolvedAgyModel = ResolveAgyModel(candidateModel);
                bindingDecision = activeStore.EvaluateReuse(
                    normalizedBinding,
                    "agy",
                    resolvedAgyModel,
                    fullWorkDir,
                    bindingSettings);
                effectiveResumeId = bindingDecision.ResumeSessionId;
            }

            var (cmd, env, available, skipReason) = invocationBuilder is not null
                ? invocationBuilder(ch, specFile, candidateModel, effectiveResumeId)
                : BuildWorkerInvocation(ch, specFile, candidateModel, effectiveResumeId);
            if (!available)
            {
                hadUnavailable = true;
                attempts.Add(new { channel = ch, model = effectiveModel, skipped = true, reason = skipReason });
                continue;
            }

            string? preRunGitStatus = null;
            if (!background &&
                normalizedBinding is not null &&
                activeStore is not null &&
                string.Equals(ch, "agy", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(effectiveResumeId) &&
                string.IsNullOrWhiteSpace(resumeSessionId))
            {
                var preGit = await jobManager.RunAsync("git status --short", shell: "cmd", cwd: fullWorkDir, timeoutMs: 10_000);
                preRunGitStatus = preGit.Stdout;
            }

            string taskPreview = BuildTaskPreview(taskSpec);
            CallerAttribution jobAttr = new(
                CallerClient: attribution?.CallerClient,
                EndpointGroup: attribution?.EndpointGroup,
                ToolName: attribution?.ToolName ?? "dispatch_worker",
                WorkerChannel: ch,
                WorkerTier: resolvedTier?.Name,
                BindingAlias: normalizedBinding,
                TaskPreview: taskPreview);

            var run = await jobManager.RunAsync(
                command: cmd,
                shell: "cmd",
                cwd: fullWorkDir,
                timeoutMs: timeoutMs,
                background: background,
                extraEnv: env,
                label: $"worker:{ch}",
                attribution: jobAttr,
                sessionId: sessionId);

            // If started in background or still running after timeoutMs, immediately return background handle so caller can track via job_ctl
            if (run.Status == "running" && run.JobId is not null)
            {
                IDisposable? currentJobLease = null;
                if (activeStore is not null && !string.Equals(run.JobId, normalizedBinding, StringComparison.OrdinalIgnoreCase))
                {
                    activeStore.TryAcquire(run.JobId, out currentJobLease);
                }
                IDisposable? combinedLease = CombineLeases(bindingLease, currentJobLease);

                var (bgSessionStatus, bgFallbackReason) = ClassifySessionStatus(normalizedBinding, bindingDecision, retriedFreshAfterResumeFailure: false);
                object? initialBindingSummary = activeStore is null ? null : new
                {
                    jobId = run.JobId,
                    fromJobId = normalizedBinding,
                    alias = run.JobId,
                    status = bgSessionStatus,
                    fallbackReason = bgFallbackReason,
                    rotatedReason = bindingDecision?.RotatedReason,
                    persisted = false,
                    state = "running",
                };
                if (initialBindingSummary is not null)
                {
                    jobManager.SetJobBindingSummary(run.JobId, initialBindingSummary);
                }

                RegisterBackgroundWorkerCompletion(
                    jobManager,
                    run.JobId,
                    specFile,
                    ch,
                    candidateModel,
                    fullWorkDir,
                    normalizedBinding,
                    activeStore,
                    bindingDecision,
                    effectiveResumeId,
                    resumeSessionId,
                    combinedLease);
                specOwnershipTransferred = true;
                bindingLeaseOwnershipTransferred = true;
                return new
                {
                    status = "running",
                    tierUsed = resolvedTier?.Name,
                    channelUsed = ch,
                    jobId = run.JobId,
                    fromJobId = normalizedBinding,
                    sessionStatus = bgSessionStatus,
                    fallbackReason = bgFallbackReason,
                    specFile,
                    binding = initialBindingSummary,
                    stdoutTail = run.Stdout,
                    stderrTail = run.Stderr,
                    note = background
                        ? "Worker 已在后台启动，请使用 job_ctl 轮询状态；完成后可将此 jobId 传入 fromJobId 续接上下文。"
                        : "Worker 已转入后台执行，请使用 job_ctl 轮询状态；完成后可将此 jobId 传入 fromJobId 续接上下文。",
                };
            }

            bool hitRateLimit = RateLimitRegex.IsMatch(run.Stdout) || RateLimitRegex.IsMatch(run.Stderr);
            attempts.Add(new
            {
                channel = ch,
                model = effectiveModel,
                exitCode = run.ExitCode,
                durationMs = run.DurationMs,
                rateLimited = hitRateLimit,
                resumed = !string.IsNullOrWhiteSpace(effectiveResumeId),
            });

            // Auto-invalidate and retry once cleanly ONLY when resume failed cleanly (session error or unchanged git tree)
            if (run.ExitCode != 0 &&
                !hitRateLimit &&
                normalizedBinding is not null &&
                activeStore is not null &&
                string.Equals(ch, "agy", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(effectiveResumeId) &&
                string.IsNullOrWhiteSpace(resumeSessionId))
            {
                bool isResumeSessionError = LooksLikeResumeSessionError(run.Stdout, run.Stderr);
                bool workspaceUnchanged = false;
                if (!isResumeSessionError && preRunGitStatus is not null)
                {
                    var postGit = await jobManager.RunAsync("git status --short", shell: "cmd", cwd: fullWorkDir, timeoutMs: 10_000);
                    workspaceUnchanged = string.Equals(preRunGitStatus, postGit.Stdout, StringComparison.Ordinal);
                }

                if (isResumeSessionError || workspaceUnchanged)
                {
                    activeStore.Invalidate(normalizedBinding);
                    retriedFreshAfterResumeFailure = true;
                    var (freshCmd, freshEnv, freshAvail, _) = BuildWorkerInvocation(ch, specFile, candidateModel, resumeSessionId: null);
                    if (freshAvail)
                    {
                        var retryRun = await jobManager.RunAsync(
                            command: freshCmd,
                            shell: "cmd",
                            cwd: fullWorkDir,
                            timeoutMs: timeoutMs,
                            background: false,
                            extraEnv: freshEnv,
                            label: $"worker:{ch}:fresh",
                            attribution: jobAttr,
                            sessionId: sessionId);
                        bool retryRateLimit = RateLimitRegex.IsMatch(retryRun.Stdout) || RateLimitRegex.IsMatch(retryRun.Stderr);
                        attempts.Add(new
                        {
                            channel = ch,
                            model = effectiveModel,
                            exitCode = retryRun.ExitCode,
                            durationMs = retryRun.DurationMs,
                            rateLimited = retryRateLimit,
                            resumed = false,
                            retryAfterResumeFailure = true,
                        });
                        run = retryRun;
                        hitRateLimit = retryRateLimit;
                    }
                }
            }

            if (run.ExitCode == 0 && !hitRateLimit)
            {
                finalRun = run;
                channelUsed = ch;
                modelUsed = candidateModel;
                break;
            }

            // Continue fallback chain on rate-limit or failure when in auto/tier mode
            finalRun = run;
            channelUsed = ch;
            modelUsed = candidateModel;
        }

        if (finalRun is null)
        {
            if (resolvedTier is not null)
            {
                if (hadPolicySkip && !hadUnavailable)
                {
                    throw new UnauthorizedAccessException($"[ERR_WORKER_TIER_EXHAUSTED] Worker 档位 '{resolvedTier.Name}' 的所有候选均被策略禁用，请在 /ui 控制台启用通道或调整档位/禁用规则。");
                }
                throw new InvalidOperationException($"[ERR_WORKER_TIER_EXHAUSTED] Worker 档位 '{resolvedTier.Name}' 的所有候选均不可用或被禁用，请在 /ui 控制台检查 CLI 与档位配置。");
            }

            return new
            {
                status = "failed",
                reason = "所有候选 Worker 通道均不可用，请由主模型亲自回收实现。",
                attempts,
                specFile,
            };
        }

        // Post-run Git scope audit
        var gitStatusRun = await jobManager.RunAsync("git status --short", shell: "cmd", cwd: fullWorkDir, timeoutMs: 10_000);
        var gitDiffStatRun = await jobManager.RunAsync("git diff --stat", shell: "cmd", cwd: fullWorkDir, timeoutMs: 10_000);

        var changedFiles = ParseGitStatusPaths(gitStatusRun.Stdout);
        var outOfScopeFiles = ComputeOutOfScopeFiles(changedFiles, allowedPaths);

        CommandRunResult? verifyResult = null;
        string? verifyBlocked = null;
        if (!string.IsNullOrWhiteSpace(verifyCmd))
        {
            var verifyGuard = safetyGuardEnabled
                ? SafetyGuard.CheckCommand(verifyCmd)
                : SafetyGuard.CheckHardPowerControl(verifyCmd);
            if (!verifyGuard.Allowed)
            {
                verifyBlocked = $"[{verifyGuard.Code}] {verifyGuard.Reason}";
            }
            else
            {
                var confirmGuard = (!safetyGuardEnabled || verifyCmdApproved)
                    ? SafetyCheckResult.Ok()
                    : SafetyGuard.CheckHighRiskConfirmation("run_cmd", verifyCmd, confirmToken: null);
                if (!confirmGuard.Allowed)
                {
                    verifyBlocked = $"[{confirmGuard.Code}] verifyCmd 不允许直接执行高危确认命令：{confirmGuard.Reason}";
                }
                else
                {
                    verifyResult = await jobManager.RunAsync(verifyCmd, shell: "bash", cwd: fullWorkDir, timeoutMs: 60_000, attribution: attribution, sessionId: sessionId);
                }
            }
        }

        AgyRunMetadata? agyMeta = string.Equals(channelUsed, "agy", StringComparison.OrdinalIgnoreCase)
            ? TryParseAgyJsonOutput(finalRun.Stdout)
            : null;

        string currentJobId = !string.IsNullOrWhiteSpace(finalRun.JobId)
            ? finalRun.JobId!
            : $"job-w-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 100000}-{Random.Shared.Next(100, 999)}";
        var (syncSessionStatus, syncFallbackReason) = ClassifySessionStatus(normalizedBinding, bindingDecision, retriedFreshAfterResumeFailure);

        object? bindingSummary = null;
        if (activeStore is not null)
        {
            if (string.Equals(channelUsed, "agy", StringComparison.OrdinalIgnoreCase))
            {
                string? finalRotatedReason = retriedFreshAfterResumeFailure
                    ? "上次 --resume 失败，已自动丢弃旧会话并冷启重跑。"
                    : bindingDecision?.RotatedReason;

                if (finalRun.ExitCode == 0 && !string.IsNullOrWhiteSpace(agyMeta?.ConversationId))
                {
                    bool wasReused = !retriedFreshAfterResumeFailure &&
                                     string.Equals(bindingDecision?.Status, "reused", StringComparison.Ordinal);
                    WorkerBindingEntry saved = activeStore.RecordSuccess(
                        currentJobId,
                        "agy",
                        ResolveAgyModel(modelUsed),
                        fullWorkDir,
                        agyMeta.ConversationId!,
                        agyMeta.Usage?.InputTokens,
                        agyMeta.Usage?.CacheReadTokens,
                        wasReused,
                        previousDispatchCount: bindingDecision?.PreviousDispatchCount);
                    bindingSummary = new
                    {
                        jobId = saved.Alias,
                        fromJobId = normalizedBinding,
                        alias = saved.Alias,
                        status = syncSessionStatus,
                        fallbackReason = syncFallbackReason,
                        rotatedReason = finalRotatedReason,
                        sessionId = saved.SessionId,
                        dispatchCount = saved.DispatchCount,
                        lastInputTokens = saved.LastInputTokens,
                        lastCacheReadTokens = saved.LastCacheReadTokens,
                    };
                }
                else if (normalizedBinding is not null)
                {
                    bindingSummary = new
                    {
                        jobId = currentJobId,
                        fromJobId = normalizedBinding,
                        alias = currentJobId,
                        status = syncSessionStatus,
                        fallbackReason = syncFallbackReason,
                        rotatedReason = finalRotatedReason,
                        persisted = false,
                    };
                }
            }
            else if (normalizedBinding is not null)
            {
                bindingSummary = new
                {
                    jobId = currentJobId,
                    fromJobId = normalizedBinding,
                    alias = currentJobId,
                    status = "fresh_fallback",
                    fallbackReason = "unsupported_channel",
                    note = $"通道 '{channelUsed}' 暂不支持会话续接，已自动新开无状态任务（当前仅 agy 支持）。",
                };
            }
        }

        return new
        {
            status = finalRun.ExitCode == 0 ? "completed" : "failed",
            jobId = currentJobId,
            fromJobId = normalizedBinding,
            sessionStatus = syncSessionStatus,
            fallbackReason = syncFallbackReason,
            tierUsed = resolvedTier?.Name,
            channelUsed,
            exitCode = finalRun.ExitCode,
            durationMs = finalRun.DurationMs,
            specFile,
            attempts,
            changedFiles,
            outOfScopeFiles,
            diffStat = gitDiffStatRun.Stdout.Trim(),
            verifyResult,
            verifyBlocked,
            conversationId = agyMeta?.ConversationId,
            binding = bindingSummary,
            agyUsage = agyMeta is null ? null : new
            {
                status = agyMeta.Status,
                durationSeconds = agyMeta.DurationSeconds,
                numTurns = agyMeta.NumTurns,
                inputTokens = agyMeta.Usage?.InputTokens,
                outputTokens = agyMeta.Usage?.OutputTokens,
                thinkingTokens = agyMeta.Usage?.ThinkingTokens,
                cacheReadTokens = agyMeta.Usage?.CacheReadTokens,
                totalTokens = agyMeta.Usage?.TotalTokens,
            },
            workerStdout = finalRun.Stdout,
            workerStderr = finalRun.Stderr,
        };
        }
        finally
        {
            if (!bindingLeaseOwnershipTransferred)
            {
                bindingLease?.Dispose();
            }
            if (!specOwnershipTransferred && specFile is not null)
            {
                TryDeleteTempSpecFile(specFile);
            }
        }
    }

    internal static void TryDeleteTempSpecFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            string fileName = Path.GetFileName(path);
            if (!IsTempWorkerSpecFileName(fileName)) return;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool IsTempWorkerSpecFileName(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return false;
        return fileName.StartsWith("worker-spec-", StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            && fileName.Length > "worker-spec-.md".Length;
    }

    private static void RegisterBackgroundWorkerCompletion(
        ProcessJobManager jobManager,
        string jobId,
        string specFile,
        string channel,
        string? candidateModel,
        string fullWorkDir,
        string? normalizedBinding,
        WorkerBindingStore? activeStore,
        WorkerBindingDecision? bindingDecision,
        string? effectiveResumeId,
        string? explicitResumeSessionId,
        IDisposable? bindingLease)
    {
        int finalized = 0;
        void FinalizeOnce(JobBackgroundCompletion completion)
        {
            if (Interlocked.Exchange(ref finalized, 1) != 0)
            {
                return;
            }

            try
            {
                TryDeleteTempSpecFile(specFile);

                if (activeStore is null)
                {
                    return;
                }

                var (finalStatus, finalFallbackReason) = ClassifySessionStatus(normalizedBinding, bindingDecision, retriedFreshAfterResumeFailure: false);
                if (string.Equals(channel, "agy", StringComparison.OrdinalIgnoreCase))
                {
                    string? finalRotatedReason = bindingDecision?.RotatedReason;
                    AgyRunMetadata? agyMeta = TryParseAgyJsonOutput(completion.Stdout);
                    bool hitRateLimit = RateLimitRegex.IsMatch(completion.Stdout) || RateLimitRegex.IsMatch(completion.Stderr);

                    if (completion.Status == JobStatus.Completed &&
                        completion.ExitCode == 0 &&
                        !hitRateLimit &&
                        !string.IsNullOrWhiteSpace(agyMeta?.ConversationId))
                    {
                        bool wasReused = string.Equals(bindingDecision?.Status, "reused", StringComparison.Ordinal);
                        WorkerBindingEntry saved = activeStore.RecordSuccess(
                            jobId,
                            "agy",
                            ResolveAgyModel(candidateModel),
                            fullWorkDir,
                            agyMeta.ConversationId!,
                            agyMeta.Usage?.InputTokens,
                            agyMeta.Usage?.CacheReadTokens,
                            wasReused,
                            previousDispatchCount: bindingDecision?.PreviousDispatchCount);

                        jobManager.SetJobBindingSummary(jobId, new
                        {
                            jobId = saved.Alias,
                            fromJobId = normalizedBinding,
                            alias = saved.Alias,
                            status = finalStatus,
                            fallbackReason = finalFallbackReason,
                            rotatedReason = finalRotatedReason,
                            persisted = true,
                            state = "persisted",
                            sessionId = saved.SessionId,
                            dispatchCount = saved.DispatchCount,
                            lastInputTokens = saved.LastInputTokens,
                            lastCacheReadTokens = saved.LastCacheReadTokens,
                        });
                    }
                    else
                    {
                        bool invalidated = false;
                        if (normalizedBinding is not null &&
                            completion.Status != JobStatus.Killed &&
                            completion.ExitCode != 0 &&
                            !hitRateLimit &&
                            !string.IsNullOrWhiteSpace(effectiveResumeId) &&
                            string.IsNullOrWhiteSpace(explicitResumeSessionId) &&
                            LooksLikeResumeSessionError(completion.Stdout, completion.Stderr))
                        {
                            invalidated = activeStore.Invalidate(normalizedBinding);
                        }

                        string reason = completion.Status == JobStatus.Killed
                            ? "killed"
                            : hitRateLimit
                                ? "rate_limited"
                                : completion.ExitCode != 0
                                    ? "non_zero_exit"
                                    : "missing_conversation_id";

                        jobManager.SetJobBindingSummary(jobId, new
                        {
                            jobId,
                            fromJobId = normalizedBinding,
                            alias = jobId,
                            status = finalStatus,
                            fallbackReason = finalFallbackReason,
                            rotatedReason = finalRotatedReason,
                            persisted = false,
                            state = invalidated ? "invalidated" : "not_persisted",
                            invalidated,
                            reason,
                        });
                    }
                }
                else if (normalizedBinding is not null)
                {
                    jobManager.SetJobBindingSummary(jobId, new
                    {
                        jobId,
                        fromJobId = normalizedBinding,
                        alias = jobId,
                        status = "fresh_fallback",
                        fallbackReason = "unsupported_channel",
                        persisted = false,
                        state = "unsupported_channel",
                        note = $"通道 '{channel}' 暂不支持会话续接，本次已自动新开无状态任务（当前仅 agy 支持）。",
                    });
                }
            }
            finally
            {
                bindingLease?.Dispose();
            }
        }

        jobManager.RegisterJobFinalizer(jobId, FinalizeOnce);
    }

    public static string ResolveAgyModel(string? explicitModel = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitModel)) return explicitModel.Trim();
        string? envModel = Environment.GetEnvironmentVariable("COMPUTER_MCP_AGY_MODEL");
        if (!string.IsNullOrWhiteSpace(envModel)) return envModel.Trim();
        return DefaultAgyModel;
    }

    internal static string? ResolveEffectiveModel(string channel, string? explicitModel = null)
    {
        if (string.Equals(channel, "agy", StringComparison.OrdinalIgnoreCase))
            return ResolveAgyModel(explicitModel);
        if (string.Equals(channel, "opencode", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrWhiteSpace(explicitModel)
                ? explicitModel.Trim()
                : (Environment.GetEnvironmentVariable("COMPUTER_MCP_OPENCODE_MODEL") ?? "opencode/deepseek-v4.1-flash-free");
        return string.IsNullOrWhiteSpace(explicitModel) ? null : explicitModel.Trim();
    }

    public static (string Command, Dictionary<string, string> Env, bool Available, string? SkipReason) BuildAgyInvocation(
        string prompt,
        string? model = null,
        string? resumeSessionId = null,
        string? agyExePath = null)
    {
        string resolvedModel = ResolveAgyModel(model);
        if (!SafeModelRegex.IsMatch(resolvedModel))
        {
            throw new ArgumentException($"非法 agy model 名称: '{resolvedModel}'");
        }

        string? trimmedResume = null;
        if (resumeSessionId is not null)
        {
            string candidate = resumeSessionId.Trim();
            if (candidate.Length > 0)
            {
                if (!SafeSessionIdRegex.IsMatch(candidate))
                {
                    throw new ArgumentException($"非法 resumeSessionId: '{resumeSessionId}'（仅允许字母、数字、点、下划线与连字符）");
                }
                trimmedResume = candidate;
            }
        }

        string? exe = agyExePath ?? EnvironmentProbe.ResolveAgyPath();
        if (string.IsNullOrWhiteSpace(exe))
        {
            return (string.Empty, new(), false, @"agy CLI 未在 PATH 或 %LOCALAPPDATA%\agy\bin\agy.exe 中找到");
        }

        string exeToken = exe.Contains(' ') || Path.IsPathRooted(exe) ? $"\"{exe}\"" : exe;
        string resumePart = trimmedResume is not null ? $" --resume {trimmedResume}" : string.Empty;
        string cmd = $"{exeToken} --model {resolvedModel} --mode auto --dangerously-skip-permissions --output-format json{resumePart} -p \"{prompt}\"";
        // Preserve ambient proxy/environment variables for agy
        return (cmd, new Dictionary<string, string>(), true, null);
    }

    public static AgyRunMetadata? TryParseAgyJsonOutput(string? stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return null;

        string[] lines = stdout.Split('\n');
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            string line = lines[i].Trim();
            if (line.Length < 2 || line[0] != '{' || line[^1] != '}') continue;

            try
            {
                using var doc = JsonDocument.Parse(line);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;

                bool looksLikeAgy = root.TryGetProperty("conversation_id", out _)
                    || root.TryGetProperty("status", out _)
                    || root.TryGetProperty("duration_seconds", out _)
                    || root.TryGetProperty("num_turns", out _)
                    || root.TryGetProperty("usage", out _);
                if (!looksLikeAgy) continue;

                string? conversationId = TryGetString(root, "conversation_id");
                if (string.IsNullOrWhiteSpace(conversationId)) conversationId = null;

                string? status = TryGetString(root, "status");
                double? durationSeconds = TryGetDouble(root, "duration_seconds");
                int? numTurns = TryGetInt(root, "num_turns");

                AgyUsageInfo? usage = null;
                if (root.TryGetProperty("usage", out JsonElement usageEl) && usageEl.ValueKind == JsonValueKind.Object)
                {
                    usage = new AgyUsageInfo(
                        TryGetLong(usageEl, "input_tokens"),
                        TryGetLong(usageEl, "output_tokens"),
                        TryGetLong(usageEl, "thinking_tokens"),
                        TryGetLong(usageEl, "cache_read_tokens"),
                        TryGetLong(usageEl, "total_tokens"));
                }

                return new AgyRunMetadata(conversationId, status, durationSeconds, numTurns, usage);
            }
            catch (JsonException)
            {
                // Ignore malformed JSON lines and keep scanning upward
            }
        }

        return null;
    }

    private static string? TryGetString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static int? TryGetInt(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v) ? v : null;

    private static long? TryGetLong(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out long v) ? v : null;

    private static double? TryGetDouble(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double v) ? v : null;

    private static (string Command, Dictionary<string, string> Env, bool Available, string? SkipReason) BuildWorkerInvocation(
        string channel,
        string specFile,
        string? model = null,
        string? resumeSessionId = null)
    {
        string prompt = $"Read and execute the complete task specification in `{specFile}` strictly.";
        string proxyUrl = Environment.GetEnvironmentVariable("COMPUTER_MCP_PROXY_URL") ?? "http://127.0.0.1:10808";

        switch (channel)
        {
            case "agy":
                return BuildAgyInvocation(prompt, model, resumeSessionId);
            case "dsh":
            {
                if (ProcessJobManager.FindExecutableOnPath("dsh") is null)
                    return (string.Empty, new(), false, "dsh CLI 未在 PATH 中找到");
                string cmd = $"dsh --profile headless --permission-mode workspace-write --approval-policy never \"{prompt}\"";
                return (cmd, ClearProxyEnv(), true, null);
            }
            case "opencode":
            {
                if (ProcessJobManager.FindExecutableOnPath("opencode") is null)
                    return (string.Empty, new(), false, "opencode CLI 未在 PATH 中找到");
                string openCodeModel = !string.IsNullOrWhiteSpace(model)
                    ? model.Trim()
                    : (Environment.GetEnvironmentVariable("COMPUTER_MCP_OPENCODE_MODEL") ?? "opencode/deepseek-v4.1-flash-free");
                if (!SafeModelRegex.IsMatch(openCodeModel))
                {
                    throw new ArgumentException($"非法 opencode model 名称: '{openCodeModel}'");
                }
                string nullDevice = OperatingSystem.IsWindows() ? "nul" : "/dev/null";
                string cmd = $"opencode --standalone run -m {openCodeModel} --format json \"{prompt}\" < {nullDevice}";
                var env = new Dictionary<string, string>
                {
                    ["HTTP_PROXY"] = proxyUrl,
                    ["HTTPS_PROXY"] = proxyUrl,
                };
                return (cmd, env, true, null);
            }
            case "claude":
            {
                if (ProcessJobManager.FindExecutableOnPath("claude") is null)
                    return (string.Empty, new(), false, "claude CLI 未在 PATH 中找到");
                string cmd = $"claude -p \"{prompt}\"";
                return (cmd, ClearProxyEnv(), true, null);
            }
            default:
                return (string.Empty, new(), false, $"未知通道: {channel}");
        }
    }

    private static string BuildTaskPreview(string taskSpec)
    {
        string clean = AuditLogger.RedactSensitiveText(taskSpec ?? string.Empty)
            .Replace("\r\n", " ")
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();
        return clean.Length <= 80 ? clean : clean[..77] + "...";
    }

    private static Dictionary<string, string> ClearProxyEnv() => new()
    {
        ["HTTP_PROXY"] = string.Empty,
        ["HTTPS_PROXY"] = string.Empty,
        ["http_proxy"] = string.Empty,
        ["https_proxy"] = string.Empty,
    };

    private static readonly Regex ResumeSessionErrorRegex = new(
        @"(session|conversation|resume).{0,40}(not\s+found|invalid|expired|unknown|cannot\s+resume|does\s+not\s+exist)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    internal static bool LooksLikeResumeSessionError(string? stdout, string? stderr) =>
        (!string.IsNullOrEmpty(stdout) && ResumeSessionErrorRegex.IsMatch(stdout)) ||
        (!string.IsNullOrEmpty(stderr) && ResumeSessionErrorRegex.IsMatch(stderr));

    internal static (string Status, string? FallbackReason) ClassifySessionStatus(
        string? fromJobId,
        WorkerBindingDecision? decision,
        bool retriedFreshAfterResumeFailure)
    {
        if (string.IsNullOrWhiteSpace(fromJobId))
        {
            return ("new", null);
        }
        if (retriedFreshAfterResumeFailure)
        {
            return ("fresh_fallback", "resume_failed");
        }
        if (decision is null)
        {
            return ("fresh_fallback", "not_found");
        }
        return decision.Status switch
        {
            "reused" => ("reused", null),
            "cold_start" => ("fresh_fallback", "not_found"),
            "rotated_idle_ttl" => ("fresh_fallback", "expired"),
            "rotated_drift" => ("fresh_fallback", "workdir_or_model_changed"),
            "rotated_token_budget" => ("fresh_fallback", "token_budget"),
            "rotated_max_dispatches" => ("fresh_fallback", "max_dispatches"),
            _ => ("fresh_fallback", decision.Status),
        };
    }

    private static IDisposable? CombineLeases(IDisposable? first, IDisposable? second)
    {
        if (first is null) return second;
        if (second is null) return first;
        return new CompositeLease(first, second);
    }

    private sealed class CompositeLease(IDisposable first, IDisposable second) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { first.Dispose(); } catch { }
            try { second.Dispose(); } catch { }
        }
    }

    internal static string? BuildAncestorWorkspaceHints(string workDir)
    {
        if (string.IsNullOrWhiteSpace(workDir) || !Directory.Exists(workDir)) return null;

        try
        {
            var cur = new DirectoryInfo(Path.GetFullPath(workDir));
            DirectoryInfo? gitRoot = null;
            int depth = 0;
            while (cur is not null && depth < 10)
            {
                string dotGit = Path.Combine(cur.FullName, ".git");
                if (Directory.Exists(dotGit) || File.Exists(dotGit))
                {
                    gitRoot = cur;
                    break;
                }
                cur = cur.Parent;
                depth++;
            }

            if (gitRoot?.Parent is null) return null;

            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var ancestorRules = new List<string>();
            var ancestorSkills = new List<(string Name, string Desc, string SkillFile)>();
            var seenSkillCanonical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Seed skills already visible inside the git repository so we do not duplicate them.
            var inRepo = new DirectoryInfo(Path.GetFullPath(workDir));
            while (inRepo is not null)
            {
                string inRepoSkills = Path.Combine(inRepo.FullName, ".agents", "skills");
                if (Directory.Exists(inRepoSkills))
                {
                    foreach (string sub in Directory.EnumerateDirectories(inRepoSkills))
                    {
                        seenSkillCanonical.Add(Path.GetFileName(sub));
                    }
                }
                if (string.Equals(inRepo.FullName, gitRoot.FullName, StringComparison.OrdinalIgnoreCase)) break;
                inRepo = inRepo.Parent;
            }

            var anc = gitRoot.Parent;
            int ancDepth = 0;
            while (anc is not null && ancDepth < 5)
            {
                if (anc.Parent is null) break;
                if (!string.IsNullOrWhiteSpace(userHome) &&
                    string.Equals(anc.FullName.TrimEnd('\\', '/'), userHome.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                string ancAgents = Path.Combine(anc.FullName, "AGENTS.md");
                if (File.Exists(ancAgents)) ancestorRules.Add(ancAgents);
                string ancGemini = Path.Combine(anc.FullName, "GEMINI.md");
                if (File.Exists(ancGemini)) ancestorRules.Add(ancGemini);

                string ancSkillsDir = Path.Combine(anc.FullName, ".agents", "skills");
                if (Directory.Exists(ancSkillsDir))
                {
                    foreach (string sub in Directory.EnumerateDirectories(ancSkillsDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    {
                        string skillFile = Path.Combine(sub, "SKILL.md");
                        if (!File.Exists(skillFile)) continue;
                        string folderName = Path.GetFileName(sub);
                        if (!seenSkillCanonical.Add(folderName)) continue;

                        string head = ReadFirstLinesSafe(skillFile, 25);
                        var (name, desc) = WorkspaceRulesInjector.ParseFrontmatter(head, folderName);
                        ancestorSkills.Add((name, desc, skillFile));
                    }
                }

                anc = anc.Parent;
                ancDepth++;
            }

            if (ancestorRules.Count == 0 && ancestorSkills.Count == 0) return null;

            var sb = new StringBuilder();
            sb.AppendLine("## Ancestor Workspace Rules & Skills (Above .git Root)");
            sb.AppendLine("Nested repository detected; CLI workers stop rule/skill discovery at `.git`. Read applicable files on demand:");
            foreach (string rulePath in ancestorRules)
            {
                sb.AppendLine($"- Rule: `{rulePath}`");
            }
            foreach (var (name, desc, skillFile) in ancestorSkills)
            {
                sb.AppendLine($"- Skill `{name}`: {desc} (`{skillFile}`)");
            }
            return sb.ToString().TrimEnd();
        }
        catch
        {
            return null;
        }
    }

    private static string ReadFirstLinesSafe(string path, int count)
    {
        var sb = new StringBuilder();
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        for (int i = 0; i < count; i++)
        {
            string? line = reader.ReadLine();
            if (line is null) break;
            sb.AppendLine(line);
        }
        return sb.ToString();
    }

    public static List<string> ParseGitStatusPaths(string gitStatusOutput)
    {
        var files = new List<string>();
        foreach (string raw in gitStatusOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length < 4) continue;
            string p = line[3..].Trim();
            int arrow = p.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow >= 0) p = p[(arrow + 4)..].Trim();
            p = p.Trim('"').Replace('\\', '/');
            if (!string.IsNullOrWhiteSpace(p)) files.Add(p);
        }
        return files;
    }

    public static List<string> ComputeOutOfScopeFiles(List<string> changedFiles, List<string> allowedPaths)
    {
        if (allowedPaths.Count == 0) return [];
        var normalizedAllow = allowedPaths
            .Select(p => p.Replace('\\', '/').Trim().TrimStart('.', '/'))
            .Where(p => !string.IsNullOrEmpty(p))
            .ToList();

        var outOfScope = new List<string>();
        foreach (string file in changedFiles)
        {
            string norm = file.Replace('\\', '/').TrimStart('.', '/');
            bool matched = normalizedAllow.Any(allow =>
                norm.Equals(allow, StringComparison.OrdinalIgnoreCase) ||
                norm.StartsWith(allow.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
            if (!matched) outOfScope.Add(file);
        }
        return outOfScope;
    }
}
