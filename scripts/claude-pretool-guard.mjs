#!/usr/bin/env node
/**
 * Local PreToolUse Hook for Claude Code / CLI Agents using ComputerMcp in High-IL mode.
 * Reads Claude Code PreToolUse JSON from stdin and asks for explicit confirmation (exit 2 / deny)
 * when a computer-mcp tool call targets high-risk system resources (HKLM, firewall, services,
 * scheduled tasks, or recursive deletes).
 */
import fs from 'node:fs';

const HIGH_RISK_CMD_PATTERNS = [
  { code: 'HKLM_TOUCH', re: /\b(HKLM|HKEY_LOCAL_MACHINE)\b/i, reason: '涉及 HKLM 系统级注册表' },
  { code: 'FIREWALL_CHANGE', re: /\b(netsh\s+advfirewall|New-NetFirewallRule|Set-NetFirewallProfile)\b/i, reason: '涉及 Windows 防火墙规则修改' },
  { code: 'SERVICE_CHANGE', re: /\b(sc(\.exe)?\s+(config|delete|stop)|Stop-Service|Remove-Service)\b/i, reason: '涉及系统服务变更' },
  { code: 'SCHTASKS_CHANGE', re: /\b(schtasks(\.exe)?\s+\/(create|delete|change)|Register-ScheduledTask|Unregister-ScheduledTask)\b/i, reason: '涉及计划任务变更' },
];

let raw = '';
try {
  raw = fs.readFileSync(0, 'utf8');
} catch {
  process.exit(0);
}

if (!raw.trim()) process.exit(0);

let payload;
try {
  payload = JSON.parse(raw);
} catch {
  process.exit(0);
}

const toolName = String(payload.tool_name || '');
const input = payload.tool_input || {};

if (!toolName.includes('run_cmd') && !toolName.includes('fs_ops')) {
  process.exit(0);
}

// If the caller already attached a confirmToken approved by the user, allow through
if (typeof input.confirmToken === 'string' && input.confirmToken.trim().length > 0) {
  process.exit(0);
}

if (toolName.includes('run_cmd')) {
  const cmd = String(input.command || '');
  for (const rule of HIGH_RISK_CMD_PATTERNS) {
    if (rule.re.test(cmd)) {
      const out = {
        hookSpecificOutput: {
          hookEventName: 'PreToolUse',
          permissionDecision: 'ask',
          permissionDecisionReason: `[ComputerMcp High-IL Guard/${rule.code}] ${rule.reason}，请用户确认后再继续执行。`,
        },
      };
      process.stdout.write(JSON.stringify(out));
      process.exit(0);
    }
  }
}

if (toolName.includes('fs_ops') && String(input.action || '').toLowerCase() === 'delete' && input.recursive === true) {
  const out = {
    hookSpecificOutput: {
      hookEventName: 'PreToolUse',
      permissionDecision: 'ask',
      permissionDecisionReason: `[ComputerMcp High-IL Guard/RECURSIVE_DELETE] 即将递归删除目录 ${input.path || ''}，请用户确认。`,
    },
  };
  process.stdout.write(JSON.stringify(out));
  process.exit(0);
}

process.exit(0);
