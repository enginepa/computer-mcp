using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ComputerMcp.Core;

public sealed record SafetyCheckResult(
    bool Allowed,
    string? Code = null,
    string? Reason = null,
    string? Alternative = null,
    bool RequiresConfirmation = false,
    string? ConfirmToken = null)
{
    public static SafetyCheckResult Ok() => new(true);
    public static SafetyCheckResult Deny(string code, string reason, string alternative) => new(false, code, reason, alternative);
    public static SafetyCheckResult RequireConfirm(string token, string reason) =>
        new(false, "ERR_CONFIRM_REQUIRED", reason, $"请向用户复述上述高危影响，获明确同意后携带 confirmToken=\"{token}\" 重试（60秒内单次有效）。", RequiresConfirmation: true, ConfirmToken: token);
}

public static class SafetyGuard
{
    private static readonly (Regex Pattern, string Code, string Reason, string Alternative)[] BlockedCommandPatterns =
    [
        (new Regex(@"(^|[;&|\s])(format|diskpart|mkfs|fdisk|bcdedit|cipher|takeown|sfc)(\.exe)?(\s|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "DESTRUCTIVE_SYSTEM_CMD", "禁止执行破坏性磁盘或系统底层维护命令。", "如需系统级维护，请提示用户在管理员终端中手动确认后执行。"),
        (new Regex(@"(^|[;&|\s])(shutdown|reboot|poweroff|halt)(\.exe)?(\s|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "POWER_CONTROL_BLOCKED", "禁止通过自动化工具直接关机或重启宿主机。", "请将重启建议交由用户手动执行。"),
        (new Regex(@"\breg(\.exe)?\s+(delete|add)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "REGISTRY_WRITE_BLOCKED", "禁止直接写入或删除 Windows 注册表。", "仅允许只读查询（reg query），注册表修改需由用户确认。"),
        (new Regex(@"\bgit\s+push\s+.*(--force|-f|--force-with-lease)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "GIT_FORCE_PUSH_BLOCKED", "禁止强推覆盖远端 Git 历史。", "请使用常规推送或由用户显式确认后手动执行。"),
        (new Regex(@"\bgit\s+reset\s+--hard\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "GIT_HARD_RESET_BLOCKED", "禁止直接执行 git reset --hard 丢弃未提交工作区变更。", "请先检查 git status / git diff，或使用 git stash 保留现场。"),
        (new Regex(@"\bgit\s+clean\s+.*-[a-z]*f", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "GIT_CLEAN_BLOCKED", "禁止批量强制清理未跟踪文件。", "请先列出目标文件并仅删除本任务新建的特定临时文件。"),
        (new Regex(@"\brm\s+-[a-z]*r[a-z]*f\s+(/|[A-Za-z]:[/\\]?(\s|$))", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            "ROOT_RECURSIVE_DELETE_BLOCKED", "禁止对根目录执行递归强制删除。", "请指定精确的项目子路径。"),
    ];

    private static readonly Regex SensitiveFilePattern = new(
        @"(^|[/\\])(\.env(\.[^/\\]+)?|\.local([/\\]|$)|id_rsa|id_ed25519|credentials\.ya?ml|secrets?\.(json|ya?ml|ps1|txt))$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly (Regex Pattern, string RiskLabel)[] ConfirmableCommandPatterns =
    [
        (new Regex(@"\b(HKLM|HKEY_LOCAL_MACHINE)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "涉及 HKLM 系统级注册表操作"),
        (new Regex(@"\b(netsh\s+advfirewall|New-NetFirewallRule|Set-NetFirewallProfile|Remove-NetFirewallRule)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "涉及 Windows 防火墙规则修改"),
        (new Regex(@"\b(sc(\.exe)?\s+(config|delete|stop)|Stop-Service|Remove-Service)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "涉及 Windows 系统服务变更"),
        (new Regex(@"\b(schtasks(\.exe)?\s+/(create|delete|change)|Register-ScheduledTask|Unregister-ScheduledTask)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "涉及 Windows 计划任务变更"),
    ];

    private sealed record PendingConfirmation(string Fingerprint, DateTimeOffset ExpiresAtUtc);
    private static readonly ConcurrentDictionary<string, PendingConfirmation> PendingConfirmations = new(StringComparer.Ordinal);
    private static readonly TimeSpan ConfirmTtl = TimeSpan.FromSeconds(60);

    public static SafetyCheckResult CheckHighRiskConfirmation(string tool, string targetOrCommand, string? confirmToken)
    {
        if (!RuntimeSettings.Current.HighRiskConfirmEnabled)
        {
            return SafetyCheckResult.Ok();
        }

        PruneExpiredConfirmations();

        string? matchedRisk = null;
        if (string.Equals(tool, "run_cmd", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (pattern, label) in ConfirmableCommandPatterns)
            {
                if (pattern.IsMatch(targetOrCommand))
                {
                    matchedRisk = label;
                    break;
                }
            }
        }
        else if (string.Equals(tool, "fs_ops:delete_recursive", StringComparison.OrdinalIgnoreCase))
        {
            matchedRisk = $"即将递归删除目录: {targetOrCommand}";
        }

        if (matchedRisk is null)
        {
            return SafetyCheckResult.Ok();
        }

        string fingerprint = $"{tool.ToLowerInvariant()}|{targetOrCommand.Trim()}";
        if (!string.IsNullOrWhiteSpace(confirmToken) &&
            PendingConfirmations.TryRemove(confirmToken.Trim(), out PendingConfirmation? pending) &&
            pending.ExpiresAtUtc >= DateTimeOffset.UtcNow &&
            string.Equals(pending.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            return SafetyCheckResult.Ok();
        }

        string newToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        PendingConfirmations[newToken] = new PendingConfirmation(fingerprint, DateTimeOffset.UtcNow.Add(ConfirmTtl));
        return SafetyCheckResult.RequireConfirm(newToken, $"[高危确认门禁] {matchedRisk}。");
    }

    private static void PruneExpiredConfirmations()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (var kv in PendingConfirmations)
        {
            if (kv.Value.ExpiresAtUtc < now)
            {
                PendingConfirmations.TryRemove(kv.Key, out _);
            }
        }
    }

    public static SafetyCheckResult CheckCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return SafetyCheckResult.Deny("EMPTY_COMMAND", "命令不能为空。", "请传入有效的命令行指令。");
        }

        foreach (var rule in BlockedCommandPatterns)
        {
            if (rule.Pattern.IsMatch(command))
            {
                return SafetyCheckResult.Deny(rule.Code, rule.Reason, rule.Alternative);
            }
        }

        return SafetyCheckResult.Ok();
    }

    public static SafetyCheckResult CheckFileMutation(string path, string operation)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return SafetyCheckResult.Deny("EMPTY_PATH", "文件路径不能为空。", "请提供绝对路径。");
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            return SafetyCheckResult.Deny("INVALID_PATH", $"路径非法: {ex.Message}", "请检查路径格式。");
        }

        // Protect Windows system directories from direct mutation
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(winDir) &&
            full.StartsWith(winDir, StringComparison.OrdinalIgnoreCase))
        {
            return SafetyCheckResult.Deny("SYSTEM_DIR_PROTECTED", $"禁止对系统目录执行 {operation}: {full}", "请将操作限定在用户工作区内。");
        }

        // Protect portable app runtime data directories (configurable via COMPUTER_MCP_PROTECTED_PATHS and RuntimeSettings.ProtectedDirectories)
        var protectedEntries = new List<string>();
        string? protectedEnv = Environment.GetEnvironmentVariable("COMPUTER_MCP_PROTECTED_PATHS");
        if (!string.IsNullOrWhiteSpace(protectedEnv))
        {
            protectedEntries.AddRange(protectedEnv.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        protectedEntries.AddRange(RuntimeSettings.Current.ProtectedDirectories);

        foreach (string raw in protectedEntries)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            try
            {
                string protectedFull = Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (full.Equals(protectedFull, StringComparison.OrdinalIgnoreCase) ||
                    full.StartsWith(protectedFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    return SafetyCheckResult.Deny("PROTECTED_DATA_DIR", $"受保护目录禁止执行 {operation}: {full}", "请勿修改受保护的运行态用户数据目录。");
                }
            }
            catch
            {
                // Ignore malformed entry
            }
        }

        return SafetyCheckResult.Ok();
    }

    public static SafetyCheckResult CheckWorkerSpec(string taskSpec, IEnumerable<string>? allowedPaths)
    {
        if (allowedPaths is not null)
        {
            foreach (string p in allowedPaths)
            {
                if (SensitiveFilePattern.IsMatch(p) && !p.EndsWith(".env.example", StringComparison.OrdinalIgnoreCase))
                {
                    return SafetyCheckResult.Deny(
                        "WORKER_SENSITIVE_PATH",
                        $"禁止将敏感路径纳入公共 Worker 白名单: {p}",
                        "请移除凭据/.env/.local 路径，敏感操作由主模型在本机直接完成。");
                }
            }
        }

        if (Regex.IsMatch(taskSpec, @"(sk-[A-Za-z0-9]{20,}|gho_[A-Za-z0-9]{20,}|-----BEGIN [A-Z ]*PRIVATE KEY-----)", RegexOptions.Compiled))
        {
            return SafetyCheckResult.Deny(
                "WORKER_SECRET_IN_SPEC",
                "检测到派单 Spec 中包含疑似明文密钥或私钥，已拦截发送至外部 Worker 池。",
                "请脱敏后重试，或由主模型直接在本地安全处理。");
        }

        return SafetyCheckResult.Ok();
    }
}
