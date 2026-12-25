// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace ComputerMcp.Core;

public enum ApprovalStatus
{
    Pending,
    Approved,
    Denied,
    Expired,
    Consumed,
}

public sealed class ApprovalRecord
{
    public required string Id { get; init; }
    public required string Tool { get; init; }
    public required string Target { get; init; }
    public required string RiskLabel { get; init; }
    public required string SessionId { get; init; }
    public required string Cwd { get; init; }
    public required string Fingerprint { get; init; }
    public required string Signature { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public required DateTimeOffset ExpiresAtUtc { get; init; }
    public CallerAttribution? Attribution { get; init; }

    public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? DecidedBy { get; set; }

    public string DeferredJobId => "job-" + Id;
    public bool HasDeferredExecutor { get; internal set; }
    internal Func<Task<object>>? DeferredExecutor { get; set; }
    internal int SyncWaiters { get; set; }
    public string ExecutionStatus { get; internal set; } = "awaiting_approval";
    public object? ExecutionResult { get; internal set; }
    public string? ExecutionError { get; internal set; }
    public string? SpawnedProcessJobId { get; internal set; }
    public DateTimeOffset? ExecutionStartedAtUtc { get; internal set; }
    public DateTimeOffset? ExecutionEndedAtUtc { get; internal set; }

    private int _pollCount;
    private int _autoExecClaimed;

    public int PollCount => Volatile.Read(ref _pollCount);
    public int IncrementPollCount() => Interlocked.Increment(ref _pollCount);
    internal bool TryClaimAutoExecution() => Interlocked.CompareExchange(ref _autoExecClaimed, 1, 0) == 0;

    public object ToPublicView() => new
    {
        id = Id,
        jobId = DeferredJobId,
        tool = Tool,
        target = Target,
        riskLabel = RiskLabel,
        sessionId = SessionId,
        cwd = Cwd,
        callerClient = Attribution?.CallerClient,
        endpointGroup = Attribution?.EndpointGroup,
        workerChannel = Attribution?.WorkerChannel,
        workerTier = Attribution?.WorkerTier,
        bindingAlias = Attribution?.BindingAlias,
        taskPreview = Attribution?.TaskPreview,
        status = Status.ToString().ToLowerInvariant(),
        executionStatus = ExecutionStatus,
        createdAtUtc = CreatedAtUtc.ToString("O"),
        expiresAtUtc = ExpiresAtUtc.ToString("O"),
        decidedAtUtc = DecidedAtUtc?.ToString("O"),
        decidedBy = DecidedBy,
    };
}

public sealed record ApprovalExecutionSnapshot(
    ApprovalStatus Status,
    bool HasDeferredExecutor,
    string ExecutionStatus,
    object? ExecutionResult,
    string? ExecutionError,
    string? SpawnedProcessJobId,
    DateTimeOffset? ExecutionStartedAtUtc,
    DateTimeOffset? ExecutionEndedAtUtc,
    DateTimeOffset? DecidedAtUtc,
    string? DecidedBy);

public sealed record ApprovalCheckResult(
    bool Allowed,
    string? Code = null,
    string? Reason = null,
    string? ApprovalId = null,
    string? Status = null,
    string? ApproveUrl = null,
    DateTimeOffset? ExpiresAtUtc = null,
    string? JobId = null);

/// <summary>
/// Out-of-band human approval queue for high-risk actions.
/// The model receives only an opaque approvalId and can never self-approve;
/// only an explicit human decision via /ui or a signed /ui/approve link transitions Pending -> Approved/Denied.
/// </summary>
public sealed class ApprovalQueue
{
    public const string TokenPrefix = "approval:";
    public const int DefaultWaitTimeoutMs = 15_000;
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultWaitTimeout = TimeSpan.FromMilliseconds(DefaultWaitTimeoutMs);
    private const int MaxRetainedRecords = 100;

    private readonly byte[] _hmacKey;
    private readonly TimeSpan _ttl;
    private readonly TimeSpan _waitTimeout;
    private readonly Func<ApprovalRecord, string> _approveUrlBuilder;
    private readonly Func<bool> _isPausedProvider;
    private readonly StateStore? _stateStore;
    private readonly ConcurrentDictionary<string, ApprovalRecord> _records = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ApprovalStatus>> _waiters = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public event Action<ApprovalRecord>? OnCreated;

    public ApprovalQueue(
        TimeSpan? ttl = null,
        TimeSpan? waitTimeout = null,
        Func<ApprovalRecord, string>? approveUrlBuilder = null,
        StateStore? stateStore = null,
        Func<bool>? isPausedProvider = null)
    {
        _stateStore = stateStore;
        _hmacKey = LoadOrCreateHmacKey(stateStore);
        _ttl = ttl ?? DefaultTtl;
        _waitTimeout = waitTimeout ?? DefaultWaitTimeout;
        _approveUrlBuilder = approveUrlBuilder ?? (r => $"/ui/approve/{r.Id}?sig={r.Signature}");
        _isPausedProvider = isPausedProvider ?? (() => RuntimeSettings.Current.Paused);
        if (_stateStore is not null)
        {
            LoadFromStateStore();
        }
    }

    private static byte[] LoadOrCreateHmacKey(StateStore? store)
    {
        if (store is not null)
        {
            try
            {
                string? existing = store.GetMeta("approval_hmac_key");
                if (!string.IsNullOrWhiteSpace(existing))
                {
                    byte[] decoded = Convert.FromBase64String(existing);
                    if (decoded.Length == 32) return decoded;
                }
                byte[] fresh = RandomNumberGenerator.GetBytes(32);
                store.SetMeta("approval_hmac_key", Convert.ToBase64String(fresh));
                return fresh;
            }
            catch { }
        }
        return RandomNumberGenerator.GetBytes(32);
    }

    private void LoadFromStateStore()
    {
        try
        {
            foreach (var row in _stateStore!.LoadApprovals())
            {
                if (!Enum.TryParse<ApprovalStatus>(row.Status, ignoreCase: true, out var status))
                {
                    status = ApprovalStatus.Expired;
                }
                if (status == ApprovalStatus.Pending && row.ExpiresAtUtc < DateTimeOffset.UtcNow)
                {
                    status = ApprovalStatus.Expired;
                }
                CallerAttribution? attr = null;
                if (!string.IsNullOrWhiteSpace(row.AttributionJson))
                {
                    try { attr = System.Text.Json.JsonSerializer.Deserialize<CallerAttribution>(row.AttributionJson); }
                    catch { }
                }
                var rec = new ApprovalRecord
                {
                    Id = row.Id,
                    Tool = row.Tool,
                    Target = row.Target,
                    RiskLabel = row.RiskLabel,
                    SessionId = row.SessionId,
                    Cwd = row.Cwd,
                    Fingerprint = row.Fingerprint,
                    Signature = row.Signature,
                    CreatedAtUtc = row.CreatedAtUtc,
                    ExpiresAtUtc = row.ExpiresAtUtc,
                    Attribution = attr,
                    Status = status,
                    ExecutionStatus = status switch
                    {
                        ApprovalStatus.Pending => "awaiting_approval",
                        ApprovalStatus.Approved => "approved_awaiting_retry",
                        ApprovalStatus.Denied => "denied",
                        ApprovalStatus.Expired => "expired",
                        ApprovalStatus.Consumed => "completed",
                        _ => "expired",
                    },
                    DecidedAtUtc = row.DecidedAtUtc,
                    DecidedBy = row.DecidedBy,
                };
                _records[rec.Id] = rec;
                if (status == ApprovalStatus.Pending)
                {
                    _waiters[rec.Id] = new TaskCompletionSource<ApprovalStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
        }
        catch { }
    }

    private void PersistRecord(ApprovalRecord r)
    {
        if (_stateStore is null) return;
        try
        {
            string? attrJson = r.Attribution is null ? null : System.Text.Json.JsonSerializer.Serialize(r.Attribution);
            _stateStore.UpsertApproval(new ApprovalDbRow(
                r.Id, r.Tool, r.Target, r.RiskLabel, r.SessionId, r.Cwd, r.Fingerprint, r.Signature,
                attrJson, r.Status.ToString().ToLowerInvariant(), r.CreatedAtUtc, r.ExpiresAtUtc,
                r.DecidedAtUtc, r.DecidedBy));
        }
        catch { }
    }

    public static string NormalizeApprovalId(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return string.Empty;
        string trimmed = token.Trim();
        if (trimmed.StartsWith(TokenPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[TokenPrefix.Length..].Trim();
        }
        return trimmed;
    }

    public string BuildApproveUrl(ApprovalRecord record) => _approveUrlBuilder(record);

    public static string BuildFingerprint(string sessionId, string? cwd, string tool, string target)
    {
        string normSession = string.IsNullOrWhiteSpace(sessionId) ? "*" : sessionId.Trim();
        string normCwd = "*";
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            try
            {
                normCwd = Path.GetFullPath(cwd).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
            }
            catch
            {
                normCwd = cwd.Trim().ToLowerInvariant();
            }
        }
        return $"{normSession}|{normCwd}|{tool.Trim().ToLowerInvariant()}|{target.Trim()}";
    }

    private TimeSpan ResolveEffectiveWait(TimeSpan? waitTimeoutOverride)
    {
        TimeSpan effectiveWait;
        if (_waitTimeout == TimeSpan.Zero)
        {
            effectiveWait = TimeSpan.Zero;
        }
        else if (waitTimeoutOverride.HasValue)
        {
            effectiveWait = waitTimeoutOverride.Value;
        }
        else
        {
            effectiveWait = _waitTimeout;
        }
        return effectiveWait < TimeSpan.Zero ? TimeSpan.Zero : effectiveWait;
    }

    public async Task<ApprovalCheckResult> CheckOrEnqueueAsync(
        string tool,
        string target,
        string riskLabel,
        string? approvalId,
        string sessionId,
        string? cwd,
        CancellationToken ct = default,
        CallerAttribution? attribution = null,
        TimeSpan? waitTimeoutOverride = null,
        Func<Task<object>>? deferredExecutor = null)
    {
        PruneExpired();
        string fingerprint = BuildFingerprint(sessionId, cwd, tool, target);
        TimeSpan effectiveWait = ResolveEffectiveWait(waitTimeoutOverride);

        // 1. Existing approvalId provided: verify binding and consume once if Approved
        if (!string.IsNullOrWhiteSpace(approvalId))
        {
            string id = NormalizeApprovalId(approvalId);
            if (id.Length == 0 || !_records.TryGetValue(id, out ApprovalRecord? existing))
            {
                return new ApprovalCheckResult(false, "ERR_APPROVAL_NOT_FOUND", $"审批单 {id} 不存在或已过期。", id, "not_found");
            }

            bool registeredWaiter = false;
            lock (_gate)
            {
                if (!string.Equals(existing.Fingerprint, fingerprint, StringComparison.Ordinal))
                {
                    return new ApprovalCheckResult(false, "ERR_APPROVAL_MISMATCH", $"审批单 {id} 与当前会话/目录/目标操作不匹配。", id, "mismatch");
                }
                if (existing.Status == ApprovalStatus.Pending && existing.ExpiresAtUtc < DateTimeOffset.UtcNow)
                {
                    existing.Status = ApprovalStatus.Expired;
                    existing.ExecutionStatus = "expired";
                    existing.DeferredExecutor = null;
                    PersistRecord(existing);
                }
                if (existing.Status == ApprovalStatus.Approved)
                {
                    existing.Status = ApprovalStatus.Consumed;
                    existing.ExecutionStatus = "running";
                    existing.ExecutionStartedAtUtc = DateTimeOffset.UtcNow;
                    existing.DeferredExecutor = null;
                    PersistRecord(existing);
                    return new ApprovalCheckResult(true, ApprovalId: id, Status: "consumed", JobId: existing.HasDeferredExecutor ? existing.DeferredJobId : null);
                }
                if (existing.Status == ApprovalStatus.Denied)
                {
                    return new ApprovalCheckResult(false, "ERR_APPROVAL_DENIED", $"人工已拒绝审批单 {id}（{riskLabel}）。", id, "denied", JobId: existing.HasDeferredExecutor ? existing.DeferredJobId : null);
                }
                if (existing.Status == ApprovalStatus.Expired)
                {
                    return new ApprovalCheckResult(false, "ERR_APPROVAL_EXPIRED", $"审批单 {id} 已超时失效，请重新发起。", id, "expired", JobId: existing.HasDeferredExecutor ? existing.DeferredJobId : null);
                }
                if (existing.Status == ApprovalStatus.Consumed)
                {
                    return new ApprovalCheckResult(false, "ERR_APPROVAL_CONSUMED", $"审批单 {id} 已使用，不能重复放行。", id, "consumed", JobId: existing.HasDeferredExecutor ? existing.DeferredJobId : null);
                }
                if (deferredExecutor is not null && existing.DeferredExecutor is null)
                {
                    existing.DeferredExecutor = deferredExecutor;
                    existing.HasDeferredExecutor = true;
                }
                if (effectiveWait > TimeSpan.Zero && _waiters.ContainsKey(existing.Id))
                {
                    existing.SyncWaiters++;
                    registeredWaiter = true;
                }
            }

            return await WaitForDecisionAsync(existing, ct, effectiveWait, registeredWaiter);
        }

        // 2. No approvalId: deduplicate active pending record for same fingerprint, or create new
        ApprovalRecord record;
        bool created = false;
        bool registeredSyncWaiter = false;
        lock (_gate)
        {
            record = _records.Values.FirstOrDefault(r =>
                r.Status == ApprovalStatus.Pending
                && r.ExpiresAtUtc >= DateTimeOffset.UtcNow
                && string.Equals(r.Fingerprint, fingerprint, StringComparison.Ordinal))!;

            if (record is null)
            {
                string id = "apr_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
                DateTimeOffset now = DateTimeOffset.UtcNow;
                string sig = ComputeSignature(id);
                record = new ApprovalRecord
                {
                    Id = id,
                    Tool = tool,
                    Target = target.Length > 2000 ? target[..2000] : target,
                    RiskLabel = riskLabel,
                    SessionId = string.IsNullOrWhiteSpace(sessionId) ? "*" : sessionId.Trim(),
                    Cwd = string.IsNullOrWhiteSpace(cwd) ? "*" : cwd.Trim(),
                    Fingerprint = fingerprint,
                    Signature = sig,
                    CreatedAtUtc = now,
                    ExpiresAtUtc = now.Add(_ttl),
                    Attribution = attribution,
                    DeferredExecutor = deferredExecutor,
                    HasDeferredExecutor = deferredExecutor is not null,
                };
                _records[id] = record;
                _waiters[id] = new TaskCompletionSource<ApprovalStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
                PersistRecord(record);
                TrimOldRecordsLocked();
                created = true;
            }
            else if (deferredExecutor is not null && record.DeferredExecutor is null)
            {
                record.DeferredExecutor = deferredExecutor;
                record.HasDeferredExecutor = true;
            }

            // Increment SyncWaiters BEFORE OnCreated so synchronous TryDecide inside OnCreated sees the active waiter
            if (effectiveWait > TimeSpan.Zero && record.Status == ApprovalStatus.Pending && _waiters.ContainsKey(record.Id))
            {
                record.SyncWaiters++;
                registeredSyncWaiter = true;
            }
        }

        if (created)
        {
            try { OnCreated?.Invoke(record); } catch { /* notification errors never break approval gate */ }
        }

        return await WaitForDecisionAsync(record, ct, effectiveWait, registeredSyncWaiter);
    }

    private async Task<ApprovalCheckResult> WaitForDecisionAsync(
        ApprovalRecord record,
        CancellationToken ct,
        TimeSpan effectiveWait,
        bool registeredSyncWaiter)
    {
        bool externalCancelled = false;
        if (registeredSyncWaiter && effectiveWait > TimeSpan.Zero && _waiters.TryGetValue(record.Id, out var tcs))
        {
            try
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                linkedCts.CancelAfter(effectiveWait);
                await tcs.Task.WaitAsync(linkedCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Short wait elapsed; fall back to awaiting_approval jobId so short-timeout clients do not drop.
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                externalCancelled = true;
            }
        }

        Func<Task<object>>? orphanExecutor = null;
        ApprovalCheckResult? result = null;
        lock (_gate)
        {
            if (registeredSyncWaiter)
            {
                record.SyncWaiters = Math.Max(0, record.SyncWaiters - 1);
            }

            if (externalCancelled)
            {
                if (record.SyncWaiters == 0
                    && record.Status == ApprovalStatus.Approved
                    && record.DeferredExecutor is not null
                    && record.TryClaimAutoExecution())
                {
                    record.Status = ApprovalStatus.Consumed;
                    record.ExecutionStatus = "running";
                    record.ExecutionStartedAtUtc = DateTimeOffset.UtcNow;
                    orphanExecutor = record.DeferredExecutor;
                    record.DeferredExecutor = null;
                    PersistRecord(record);
                }
                else if (record.SyncWaiters == 0
                    && record.Status == ApprovalStatus.Approved
                    && !record.HasDeferredExecutor)
                {
                    record.ExecutionStatus = "approved_awaiting_retry";
                    PersistRecord(record);
                }
            }
            else
            {
                if (record.Status == ApprovalStatus.Pending && record.ExpiresAtUtc < DateTimeOffset.UtcNow)
                {
                    record.Status = ApprovalStatus.Expired;
                    record.ExecutionStatus = "expired";
                    record.DeferredExecutor = null;
                    PersistRecord(record);
                }

                string? jobIdOrNull = record.HasDeferredExecutor ? record.DeferredJobId : null;
                if (record.Status == ApprovalStatus.Approved)
                {
                    record.Status = ApprovalStatus.Consumed;
                    record.ExecutionStatus = "running";
                    record.ExecutionStartedAtUtc = DateTimeOffset.UtcNow;
                    record.DeferredExecutor = null;
                    PersistRecord(record);
                    result = new ApprovalCheckResult(true, ApprovalId: record.Id, Status: "consumed", JobId: jobIdOrNull);
                }
                else if (record.Status == ApprovalStatus.Consumed)
                {
                    result = new ApprovalCheckResult(
                        false,
                        "ERR_APPROVAL_CONSUMED",
                        $"审批单 {record.Id} 已由后台自动执行或已被使用。",
                        record.Id,
                        "consumed",
                        JobId: jobIdOrNull);
                }
                else if (record.Status == ApprovalStatus.Denied)
                {
                    result = new ApprovalCheckResult(false, "ERR_APPROVAL_DENIED", $"人工已拒绝审批单 {record.Id}（{record.RiskLabel}）。", record.Id, "denied", JobId: jobIdOrNull);
                }
                else if (record.Status == ApprovalStatus.Expired)
                {
                    result = new ApprovalCheckResult(false, "ERR_APPROVAL_EXPIRED", $"审批单 {record.Id} 已超时失效，请重新发起。", record.Id, "expired", JobId: jobIdOrNull);
                }
                else
                {
                    string approveUrl = BuildApproveUrl(record);
                    string reason = record.HasDeferredExecutor
                        ? $"[需要人工带外审批] {record.RiskLabel}。已生成待审批任务 {record.DeferredJobId}（审批单 {record.Id}）并推送通知，请将审批链接交给用户；用户批准后服务端将按入参快照自动在后台执行该任务（无需带 confirmToken 重试），可通过 job_ctl(action=\"status\", jobId=\"{record.DeferredJobId}\") 查看结果。"
                        : $"[需要人工带外审批] {record.RiskLabel}。已生成审批单 {record.Id} 并推送通知，请在 /ui/approve 或审批链接中点击允许/拒绝；获批后携带 confirmToken=\"approval:{record.Id}\" 重试原请求（5 分钟内单次有效，AI 无法自行放行）。";

                    result = new ApprovalCheckResult(
                        false,
                        "ERR_APPROVAL_REQUIRED",
                        reason,
                        record.Id,
                        "awaiting_approval",
                        approveUrl,
                        record.ExpiresAtUtc,
                        JobId: jobIdOrNull);
                }
            }
        }

        if (orphanExecutor is not null)
        {
            LaunchDeferredExecution(record, orphanExecutor);
        }

        if (externalCancelled)
        {
            ct.ThrowIfCancellationRequested();
        }

        return result!;
    }

    public bool TryDecide(string id, bool approve, string decidedBy, string? signature = null, bool requireSignature = false)
    {
        if (string.IsNullOrWhiteSpace(id) || !_records.TryGetValue(id.Trim(), out ApprovalRecord? record))
        {
            return false;
        }

        if (requireSignature && !VerifySignature(record.Id, signature))
        {
            return false;
        }

        bool transitioned = false;
        Func<Task<object>>? autoExecutor = null;
        ApprovalStatus targetStatus = approve ? ApprovalStatus.Approved : ApprovalStatus.Denied;
        lock (_gate)
        {
            if (record.Status == ApprovalStatus.Pending && record.ExpiresAtUtc < DateTimeOffset.UtcNow)
            {
                record.Status = ApprovalStatus.Expired;
                record.ExecutionStatus = "expired";
                PersistRecord(record);
                return false;
            }
            if (record.Status != ApprovalStatus.Pending)
            {
                return false;
            }

            record.Status = targetStatus;
            record.DecidedAtUtc = DateTimeOffset.UtcNow;
            record.DecidedBy = string.IsNullOrWhiteSpace(decidedBy) ? "ui" : decidedBy.Trim();

            if (approve)
            {
                if (record.SyncWaiters == 0 && record.DeferredExecutor is not null && record.TryClaimAutoExecution())
                {
                    record.Status = ApprovalStatus.Consumed;
                    record.ExecutionStatus = "running";
                    record.ExecutionStartedAtUtc = DateTimeOffset.UtcNow;
                    autoExecutor = record.DeferredExecutor;
                    record.DeferredExecutor = null;
                }
                else if (record.SyncWaiters == 0 && !record.HasDeferredExecutor)
                {
                    record.ExecutionStatus = "approved_awaiting_retry";
                }
            }
            else
            {
                record.ExecutionStatus = "denied";
                record.DeferredExecutor = null;
            }

            PersistRecord(record);
            transitioned = true;
        }

        if (transitioned && _waiters.TryGetValue(record.Id, out var tcs))
        {
            tcs.TrySetResult(targetStatus);
        }

        if (autoExecutor is not null)
        {
            LaunchDeferredExecution(record, autoExecutor);
        }

        return transitioned;
    }

    private void LaunchDeferredExecution(ApprovalRecord record, Func<Task<object>> executor)
    {
        _ = Task.Run(async () =>
        {
            if (_isPausedProvider())
            {
                lock (_gate)
                {
                    record.ExecutionError = "ERR_PAUSED: ComputerMcp 当前处于暂停/急停状态，已阻止后台自动执行。";
                    record.ExecutionStatus = "failed";
                    record.ExecutionEndedAtUtc = DateTimeOffset.UtcNow;
                    record.DeferredExecutor = null;
                }
                return;
            }

            try
            {
                object result = await executor();
                lock (_gate)
                {
                    record.ExecutionResult = result;
                    if (result is CommandRunResult cmdRes
                        && string.Equals(cmdRes.Status, "running", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(cmdRes.JobId))
                    {
                        record.SpawnedProcessJobId = cmdRes.JobId;
                        record.ExecutionStatus = "running";
                        if (_recentJobCompletions.Remove(cmdRes.JobId, out JobCompletionInfo? earlyInfo))
                        {
                            ApplySpawnedCompletionLocked(record, earlyInfo);
                        }
                    }
                    else
                    {
                        record.ExecutionStatus = "completed";
                        record.ExecutionEndedAtUtc = DateTimeOffset.UtcNow;
                    }
                    record.DeferredExecutor = null;
                }
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    record.ExecutionError = EgressDlp.RedactOutput(ex.Message);
                    record.ExecutionStatus = "failed";
                    record.ExecutionEndedAtUtc = DateTimeOffset.UtcNow;
                    record.DeferredExecutor = null;
                }
            }
        });
    }

    public ApprovalExecutionSnapshot GetExecutionSnapshot(ApprovalRecord record)
    {
        lock (_gate)
        {
            return new ApprovalExecutionSnapshot(
                record.Status,
                record.HasDeferredExecutor,
                record.ExecutionStatus,
                record.ExecutionResult,
                record.ExecutionError,
                record.SpawnedProcessJobId,
                record.ExecutionStartedAtUtc,
                record.ExecutionEndedAtUtc,
                record.DecidedAtUtc,
                record.DecidedBy);
        }
    }

    public void MarkExecutionCompleted(string approvalId, object? result)
    {
        if (string.IsNullOrWhiteSpace(approvalId) || !_records.TryGetValue(approvalId.Trim(), out ApprovalRecord? record))
        {
            return;
        }
        lock (_gate)
        {
            record.ExecutionResult = result;
            if (result is CommandRunResult cmdRes
                && string.Equals(cmdRes.Status, "running", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(cmdRes.JobId))
            {
                record.SpawnedProcessJobId = cmdRes.JobId;
                record.ExecutionStatus = "running";
                if (_recentJobCompletions.Remove(cmdRes.JobId, out JobCompletionInfo? earlyInfo))
                {
                    ApplySpawnedCompletionLocked(record, earlyInfo);
                }
            }
            else
            {
                record.ExecutionStatus = "completed";
                record.ExecutionEndedAtUtc = DateTimeOffset.UtcNow;
            }
            record.DeferredExecutor = null;
        }
    }

    public void MarkExecutionFailed(string approvalId, string error)
    {
        if (string.IsNullOrWhiteSpace(approvalId) || !_records.TryGetValue(approvalId.Trim(), out ApprovalRecord? record))
        {
            return;
        }
        lock (_gate)
        {
            record.ExecutionError = EgressDlp.RedactOutput(error);
            record.ExecutionStatus = "failed";
            record.ExecutionEndedAtUtc = DateTimeOffset.UtcNow;
            record.DeferredExecutor = null;
        }
    }

    private readonly Dictionary<string, JobCompletionInfo> _recentJobCompletions = new(StringComparer.Ordinal);
    private readonly Queue<string> _recentJobCompletionOrder = new();

    private static void ApplySpawnedCompletionLocked(ApprovalRecord record, JobCompletionInfo info)
    {
        string finalStatus = info.Status switch
        {
            JobStatus.Completed => "completed",
            JobStatus.Killed => "killed",
            _ => "failed",
        };
        record.ExecutionStatus = finalStatus;
        record.ExecutionEndedAtUtc = DateTimeOffset.UtcNow;
        record.ExecutionResult = new CommandRunResult(
            finalStatus,
            info.ExitCode,
            info.StdoutTail,
            info.StderrTail,
            (long)info.Elapsed.TotalMilliseconds,
            Truncated: false,
            JobId: info.JobId);
        if (finalStatus == "failed" && string.IsNullOrWhiteSpace(record.ExecutionError) && !string.IsNullOrWhiteSpace(info.StderrTail))
        {
            record.ExecutionError = EgressDlp.RedactOutput(info.StderrTail);
        }
    }

    public void SyncSpawnedProcessCompletion(JobCompletionInfo info)
    {
        if (string.IsNullOrWhiteSpace(info.JobId)) return;
        lock (_gate)
        {
            bool matched = false;
            foreach (var record in _records.Values)
            {
                if (!string.Equals(record.SpawnedProcessJobId, info.JobId, StringComparison.Ordinal))
                {
                    continue;
                }
                ApplySpawnedCompletionLocked(record, info);
                matched = true;
            }
            if (!matched)
            {
                if (!_recentJobCompletions.ContainsKey(info.JobId))
                {
                    _recentJobCompletionOrder.Enqueue(info.JobId);
                }
                _recentJobCompletions[info.JobId] = info;
                while (_recentJobCompletionOrder.Count > 64)
                {
                    string oldest = _recentJobCompletionOrder.Dequeue();
                    _recentJobCompletions.Remove(oldest);
                }
            }
        }
    }

    public void SyncSpawnedProcessSnapshot(string approvalId, ManagedJobStatusSnapshot liveSnap)
    {
        if (string.IsNullOrWhiteSpace(approvalId) || !_records.TryGetValue(approvalId.Trim(), out ApprovalRecord? record))
        {
            return;
        }
        lock (_gate)
        {
            record.ExecutionStatus = liveSnap.Status;
            record.ExecutionEndedAtUtc = DateTimeOffset.UtcNow;
            record.ExecutionResult = new CommandRunResult(
                liveSnap.Status,
                liveSnap.ExitCode,
                liveSnap.StdoutTail,
                liveSnap.StderrTail,
                liveSnap.ElapsedMs,
                Truncated: false,
                JobId: liveSnap.JobId);
            if (string.Equals(liveSnap.Status, "failed", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(record.ExecutionError)
                && !string.IsNullOrWhiteSpace(liveSnap.StderrTail))
            {
                record.ExecutionError = EgressDlp.RedactOutput(liveSnap.StderrTail);
            }
        }
    }

    public ApprovalRecord? GetById(string id)
    {
        PruneExpired();
        return !string.IsNullOrWhiteSpace(id) && _records.TryGetValue(id.Trim(), out var r) ? r : null;
    }

    public ApprovalRecord? GetByJobId(string jobId)
    {
        if (string.IsNullOrWhiteSpace(jobId)) return null;
        string trimmed = jobId.Trim();
        string id = trimmed.StartsWith("job-", StringComparison.OrdinalIgnoreCase)
            ? trimmed[4..]
            : trimmed;
        return GetById(id);
    }

    public bool VerifySignature(string id, string? signature)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(signature)) return false;
        string expected = ComputeSignature(id.Trim());
        byte[] a = Encoding.UTF8.GetBytes(expected);
        byte[] b = Encoding.UTF8.GetBytes(signature.Trim().ToLowerInvariant());
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public ApprovalRecord[] ListAll()
    {
        PruneExpired();
        return _records.Values
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToArray();
    }

    private string ComputeSignature(string id)
    {
        byte[] mac = SafeSha256.HmacHashData(_hmacKey, Encoding.UTF8.GetBytes(id));
        return Convert.ToHexString(mac, 0, 16).ToLowerInvariant();
    }

    private void PruneExpired()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            foreach (var r in _records.Values)
            {
                if (r.Status == ApprovalStatus.Pending && r.ExpiresAtUtc < now)
                {
                    r.Status = ApprovalStatus.Expired;
                    r.ExecutionStatus = "expired";
                    r.DeferredExecutor = null;
                    PersistRecord(r);
                    if (_waiters.TryGetValue(r.Id, out var tcs))
                    {
                        tcs.TrySetResult(ApprovalStatus.Expired);
                    }
                }
            }
        }
    }

    private void TrimOldRecordsLocked()
    {
        if (_records.Count <= MaxRetainedRecords) return;
        var drop = _records.Values
            .Where(r => r.Status != ApprovalStatus.Pending)
            .OrderBy(r => r.CreatedAtUtc)
            .Take(_records.Count - MaxRetainedRecords)
            .Select(r => r.Id)
            .ToList();
        foreach (string id in drop)
        {
            _records.TryRemove(id, out _);
            _waiters.TryRemove(id, out _);
            _stateStore?.DeleteApproval(id);
        }
    }
}
