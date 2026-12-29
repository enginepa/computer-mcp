# ComputerMcp

English | [简体中文](README.zh-CN.md)

A .NET 11 Model Context Protocol (MCP) server and single-port OAuth 2.1 gateway for local CLI/file operations, desktop GUI automation, CLI worker delegation, and non-CDP browser control.

Current version: `1.8.1` · Runtime: `.NET 11` · License: `GPL-3.0-only`

---

## Platform Matrix

| Platform | Target / Backend | Built-in Tools (no upstreams / with upstreams) | Status & Capabilities |
| :--- | :--- | :---: | :--- |
| Windows 10/11 (x64) | `net11.0-windows10.0.19041.0` (`windows-uia-ocr`) | 25 / 27 | **Supported.** Full L1 CLI/files/search/workers + L2–L4 GUI (UI Automation, WinRT OCR, grayscale icon matching, `PrintWindow` offscreen capture, `SendInput`, DWM edge glow, click-through coach overlay, system tray, StrategyCache v2) + single-port OAuth 2.1 gateway & `/ui` console. |
| Linux / macOS | `net11.0` (`headless-null`) | 10 / 12 | **Supported (headless).** Full L1 tools + single-port OAuth 2.1 gateway & `/ui` console. GUI tools are omitted from `tools/list` and return JSON-RPC `-32000` if called directly; Windows-only StrategyCache and icon library APIs return `501` / `available: false`. |
| Android Root (arm64-v8a) | `net11.0` (`linux-bionic-arm64`, `android-root-gui`) | 22 / 24 | **Experimental (Root module).** Magisk / KernelSU / APatch module (`packaging/android-module/`). Adds 12 Android GUI tools over `uiautomator`, `screencap`, `input`, `wm`, `dumpsys`, `am`, and `cmd clipboard`. Uses managed FIPS 180-4 SHA-256 (`SafeSha256`) and falls back to `/system/lib64/libsqlite.so` (`BionicSqliteResolver`). `take_screenshot` currently returns PNG only. |
| Browser Bridge (Chrome / Edge) | `extensions/browser-bridge/` (Node.js ESM + MV3) | 15 (mounted on `/browser` or standalone STDIO) | **Optional extension.** Zero-dependency local WebSocket bridge (`127.0.0.1:18923`) without `chrome.debugger` / CDP. |

---

## Measured Schema Footprint

Captured with `dotnet run --project src/ComputerMcp -f <tfm> -- --probe` on .NET `11.0.1` (without external upstreams mounted):

| Build Target | Tools | `tools/list` Payload | Estimated Tokens | Share of 200k Context |
| :--- | :---: | :---: | :---: | :---: |
| `net11.0-windows10.0.19041.0` (Windows full) | 25 | 14,633 bytes | 5,192 | 2.60% |
| `net11.0` (Cross-platform headless L1) | 10 | 4,592 bytes | 1,615 | 0.81% |

Heaviest individual schemas on Windows: `run_steps` (717 tok), `get_screen_snapshot` (352 tok), `take_screenshot` (317 tok), `wait_for_ui` (285 tok), `find_icon` (273 tok), `annotate_screen` (271 tok), `dispatch_worker` (253 tok), `edit_file` (246 tok).

Mounting external upstreams in gateway mode adds 2 bridge tools (`upstream_tools`, `upstream_call`). Endpoint groups (such as the default `/gui` group or custom `/<code>` profiles) expose only their enabled modules and tools, keeping per-client tool lists small.

---

## Quick Start

### 1. Windows One-Line Installer (Gateway Mode)

```powershell
irm https://raw.githubusercontent.com/enginepa/computer-mcp/main/scripts/install.ps1 | iex
```

`scripts/install.ps1` downloads a verified release zip (`SHA256SUMS.txt` checked), preserves existing `gateway.json` and `data/`, creates `.env.local`, `start-gateway.ps1`, and `start-gateway.vbs`, and optionally registers a logon Scheduled Task (`ComputerMcpGateway`).

Common non-interactive flags:

```powershell
.\scripts\install.ps1 `
  -PackageType self-contained `
  -Privilege user `
  -InstallDir "$env:LOCALAPPDATA\ComputerMcp" `
  -Port 8090 `
  -Unattended
```

- `-PackageType`: `self-contained` (bundles .NET 11, default) or `framework-dependent` (requires .NET 11 Desktop Runtime + ASP.NET Core 11 Runtime, or .NET 11 SDK).
- `-Privilege`: `user` (standard logon task, default), `admin` (elevated `Highest` task via UAC, needed to control elevated/UAC windows), or `portable` (no task created).

### 2. Build & Run from Source

Requires the **.NET 11 SDK**.

```bash
# Build all targets (Windows builds both net11.0-windows10.0.19041.0 and net11.0)
dotnet build ComputerMcp.slnx -c Release

# Build cross-platform headless target only (Linux / macOS / CI)
dotnet build src/ComputerMcp/ComputerMcp.csproj -f net11.0 -c Release

# Run test suite (Windows)
dotnet test ComputerMcp.slnx -c Release

# Probe local environment, tool count, and schema token cost
dotnet run --project src/ComputerMcp -f net11.0 -- --probe
```

### 3. Run Modes

**STDIO MCP Mode (local MCP clients)**

```bash
ComputerMcp
```

`stdout` is strictly reserved for JSON-RPC 2.0 messages. All diagnostics go to `stderr` or `COMPUTER_MCP_AUDIT_LOG`. The Windows tray icon is never created in STDIO or `--probe` mode.

**Single-Port OAuth 2.1 Gateway Mode (remote & local HTTP clients)**

Copy `gateway.example.json` to `gateway.json`, set `COMPUTER_MCP_GATEWAY_PASSWORD` (or `COMPUTER_MCP_STATIC_TOKEN`), and start:

```bash
export COMPUTER_MCP_GATEWAY_PASSWORD="replace-with-strong-password"
ComputerMcp --gateway --config gateway.json
```

Pass `--no-tray` (or set `COMPUTER_MCP_NO_TRAY=1`) on Windows to run without the system tray icon.

Open `http://127.0.0.1:8090/ui` for the embedded control console (overview, quick-connect snippets for Gemini/Claude/Cursor, endpoint groups, worker model pools, StrategyCache v2, icon library, logs, background jobs/processes, approvals, and settings).

### 4. Android Root Module Packaging (Experimental)

Publish `src/ComputerMcp/ComputerMcp.csproj` as self-contained `linux-bionic-arm64`, then package a flashable Magisk / KernelSU / APatch ZIP:

```bash
./packaging/android-module/build-android-module.sh <publish_dir> <output_zip> [version_tag]
```

The packaging script strips glibc-linked `libe_sqlite3.so` so `BionicSqliteResolver` binds `/system/lib64/libsqlite.so` at runtime. Runtime data, `gateway.json`, `.env.local`, and logs live under `/data/adb/computer-mcp`, with a KernelSU/APatch `webroot` UI and `busybox flock` service watchdog.

---

## Tool Reference

Every tool enforces strict parameter validation: unknown keys are rejected with Levenshtein `did you mean` hints (`ParameterMatcher`). Text responses are capped at 24,000 characters (`read_file` single-file text at 20,000; `run_cmd` stdout at 16,000 and stderr at 8,000) using head+tail truncation.

### L1 — Shell, Files, Search & Workers (10 tools, all platforms)

| Tool | Module | Key Parameters | Behavior & Limits |
| :--- | :--- | :--- | :--- |
| `run_cmd` | `shell` | `command` (req), `shell`, `cwd`, `timeoutMs` (15000), `background` (false), `confirmToken` | Enforces UTF-8 (`PYTHONUTF8=1`, `LANG=C.UTF-8`, `NO_COLOR=1`). Windows shells: `bash`/`cmd`/`direct`/`pwsh`; Unix shells: `bash`/`sh`/`zsh`/`direct`/`pwsh` (default `bash`). Commands exceeding `timeoutMs` (1000–300000 ms, capped by `ClientTimeoutOverrides`) transition to background and return a `jobId` instead of failing. |
| `job_ctl` | `shell` | `action` (`list`/`status`/`read_output`/`send_input`/`kill`), `jobId`, `input`, `appendNewline` (true), `waitMs` (500), `tailLines` (80), `confirmToken` | Manages background jobs (`job-*`) and deferred high-risk approval jobs (`job-apr_*`) with per-session ownership checks. `list` returns up to 30 recent jobs. |
| `read_file` | `file` | `path` or `paths[]`, `offset` (0; negative reads last N lines), `length` (400, 1–2000), `lineNumbers` (true) | Auto-detects UTF-8/BOM, UTF-16LE/BE, heuristic BOM-less UTF-16LE, and GBK/system code page. Streams files >4 MB. Returns `.png`/`.jpg`/`.jpeg`/`.gif`/`.webp` as native MCP image blocks. Records per-session SHA-256 for optimistic write locking. |
| `write_file` | `file` | `path`, `content` (req), `append` (false) | Atomic UTF-8 (no BOM) temp-file write + retry move. Non-append mode verifies the session read hash and throws `CONFLICT` if modified externally since `read_file`. |
| `edit_file` | `file` | `path` + (`oldText`/`newText` or `edits[]`), or `files[]`, `expectedOccurrences` (1), `verifyCmd` (`verify_cmd`), `cwd`, `confirmToken` | Pre-validates all files and hunks in memory under sorted per-file locks; zero disk writes on any mismatch (returns line numbers or 15-line closest context). Preserves original encoding and CRLF/LF. Optional `verifyCmd` runs with a 10s sync wait and returns `verifyJobId` if it moves to background. |
| `list_dir` | `file` | `path` (req), `depth` (2, 1–6), `includeIgnored` (false), `maxEntries` (200, 20–1000) | Skips `.git`, `node_modules`, `bin`, `obj`, `.vs`, `__pycache__`, `.venv`, `dist`, `.next` by default and filters DLP-blocked entries. |
| `grep_code` | `search` | `path` + (`pattern` or `patterns[]`), `glob`, `ignoreCase` (true), `maxResults` (100, 1–500), `contextLines` (0, 0–10) | Uses `rg` (`--null`, 15s timeout, `--max-count=50`), falling back to built-in regex scan. `patterns[]` runs up to 6 patterns in parallel sharing `maxResults`. Truncates single lines around the match to 320 chars and filters every hit through Egress DLP. |
| `find_files` | `search` | `path` (req), `pattern`, `extension`, `maxResults` (150, 1–500), `includeIgnored` (false) | Uses `fd` (15s timeout), falling back to built-in directory walk (skips symlinks). |
| `fs_ops` | `file` | `action` (`stat`/`mkdir`/`move`/`delete`), `path` (req), `destination`, `recursive` (false), `confirmToken` | `delete` with `recursive=true` requires high-risk confirmation/approval. Mutations resolve symlinks and NTFS junctions before path checks. |
| `dispatch_worker` | `worker` | `workdir`, `taskSpec` (`task_spec`) (req), `allowedPaths` (`allowed_paths`), `verifyCmd` (`verify_cmd`), `tier`, `channel` (`auto`/`agy`/`dsh`/`opencode`/`claude`), `model`, `resumeSessionId`, `fromJobId` (`from_job_id`), `timeoutMs` (12000), `background` (false), `confirmToken` | Writes a temporary spec file with hard constraints (no `git commit`/`push`, no `.local/` or `.env` edits, path allowlist), routes across tiers/channels with 429 fallback, audits `git status` out-of-scope edits, and cleans up the temp spec. See **Worker Delegation & Session Reuse** below. |

### Upstream Bridge (2 tools, exposed when at least one gateway upstream route is enabled)

| Tool | Module | Key Parameters | Behavior |
| :--- | :--- | :--- | :--- |
| `upstream_tools` | `upstream` | `route`, `filter`, `includeSchema` | Omit `route` to list mounted upstream routes and states; pass `route` to query its `tools/list` (auto-includes schemas when matched count `<= 10`). |
| `upstream_call` | `upstream` | `route`, `tool` (req), `arguments` | Forwards `tools/call` to the target `stdio` or `http` upstream and clamps oversized text blocks to 24,000 chars. |

### L2–L4 — Windows Desktop GUI (15 tools, `gui` module)

| Tool | Tier | Key Parameters | Behavior & Limits |
| :--- | :---: | :--- | :--- |
| `get_screen_snapshot` | L2 | `windowHandle`, `windowTitle`, `maxElements` (300), `maxOcrElements` (120), `maxDepth` (15), `timeoutMs` (2500), `ocrMode` (`auto`/`force`/`off`), `minUiaNodes` (8), `cacheMode` (`auto`/`skip_if_unchanged`/`force_refresh`), `diffMode` (`full`/`diff`), `diffFromLast`, `rootWebAreaOnly`, `skipIfUnchanged`, `forceRefresh`, `region` | Text-first snapshot (0 image tokens). L0 dHash (Hamming distance `<= 3`) or UIA digest short-circuit; L1 UIA tree; L2 WinRT OCR fusion (auto-inverts dark panels, 2x/3x upscaling, en-US complement merge). |
| `click_element` | L2 | `elementId` (req), `snapshotId`, `button`, `doubleClick`, `holdMs` (35), `autoRefocus`, `preferBackground` (true), `force`, `verifyVisualChange`, `verifyDelayMs` (180), `verifyRadius` (64) | Background-first via UIA `InvokePattern` / `TogglePattern` / `SelectionItemPattern` / `ExpandCollapsePattern`; falls back to physical `SendInput` with StrategyCache v2 ranking and optional local patch visual diff. |
| `type_into_element` | L2 | `elementId`, `text` (req), `snapshotId`, `mode` (`unicode`/`scancode`/`clipboard`), `settleMs` (60), `clearFirst`, `submit`, `autoRefocus`, `preferBackground` (true), `force` | Background-first via UIA `ValuePattern.SetValue` + `PostMessageW` `VK_RETURN` when `submit=true` and native HWND exists; falls back to click + typing. |
| `list_windows` | L2 | `includeEmptyTitle` (false), `includeMinimized` (false), `titleContains` | Enumerates visible top-level windows, skipping `WS_EX_TOOLWINDOW` and minimized ghost rectangles. |
| `focus_window` | L2 | `hwnd`, `titleContains` | Restores and activates a window by handle or title/process substring. |
| `wait_for_ui` | L2 | `windowTitleContains`, `foregroundTitleContains`, `elementNameContains`, `elementRole`, `windowHandle`, `windowTitle`, `state` (`appeared`/`disappeared`), `visualStableMs` (0–10000), `regionChanged`, `region`, `timeoutMs` (8000, max 30000), `pollIntervalMs` | Polls UIA/window/dHash visual conditions. Supports double-Esc emergency abort. |
| `annotate_screen` | L2 | `annotations[]` (max 20) or `elementId` or `clear=true`, `durationMs` (2500, 150–15000), `shape` (`box`/`circle`/`reticle`), `label`, `color` | Click-through non-activating `CoachOverlay`; yields automatically to exclusive D3D fullscreen apps. |
| `run_steps` | L2 | `steps[]` (1–25), `expectedWindow`, `stopOnError` (true), `includeSnapshotAfter` (false), `snapshotOptions` | Executes sequential actions (`focus_window`, `click_element`, `click_target`, `type_into_element`, `mouse_click`, `mouse_drag`, `mouse_scroll`, `type_text`, `key_press`, `wait_ms`, `wait_for_ui`) under `InputGuard`. Pre-validates all steps, checks `expectedWindow` drift, flashes reticles, supports double-Esc abort, and attaches `failureSnapshot` on error. |
| `find_icon` | L3 | `iconName` or `templatePath`, `displayIndex`, `windowHandle`, `region`, `threshold` (0.68), `maxResults` (5), `scales[]`, `allowInverted` | Multi-scale grayscale template matching. 8 built-in icons (`win_start`, `close`, `maximize`, `minimize`, `search`, `chevron_down`, `chevron_up`, `menu`) plus custom PNGs uploaded via `/ui` or `/api/icons`. |
| `take_screenshot` | L4 | `aroundElementId`, `snapshotId`, `padding` (80), `displayIndex`, `allMonitors`, `x`/`y`/`width`/`height`, `region`, `windowHandle`, `maxWidth`, `format` (`jpeg`/`png`), `quality` (75), `includeCursor` (true), `savePath` | Prefers `PrintWindow(PW_RENDERFULLCONTENT)` for `windowHandle` with a 16x16 blank-frame check and automatic `CopyFromScreen` fallback. Fullscreen defaults to `maxWidth=960` JPEG; `region` and `aroundElementId` capture at 1:1. |
| `mouse_click` | L4 | `x`, `y` (req), `button`, `clicks` (1), `holdMs` (35), `verifyVisualChange`, `verifyDelayMs`, `verifyRadius`, `requireForegroundHwnd` | Physical pixel click across multi-monitor virtual desktop. |
| `mouse_drag` | L4 | `startX`, `startY`, `endX`, `endY` (req), `button`, `steps` (12), `requireForegroundHwnd` | Interpolated mouse drag. |
| `mouse_scroll` | L4 | `x`, `y`, `deltaY`, `deltaX`, `requireForegroundHwnd` | Mouse wheel scroll (`deltaY > 0` scrolls up). |
| `type_text` | L4 | `text` (req), `mode` (`unicode`/`scancode`/`clipboard`), `pasteMode` (`typing`/`clipboard`/`auto`), `delayMs` (4), `settleMs` (60), `requireForegroundHwnd` | `pasteMode="auto"` switches to atomic clipboard paste for text over 80 chars while preserving/restoring existing text clipboard contents and avoiding clobbering non-text clipboard data. |
| `key_press` | L4 | `key` or `keys[]`, `useScancode` (false), `requireForegroundHwnd` | Sends single keys or hotkeys (e.g. `ctrl+shift+p`); `InputGuard` tracks held keys for deterministic release on interruption or exit. |

### Android Root GUI (12 tools, `AndroidRootGuiBackend`)

Activated automatically on Linux hosts with `/system/bin/uiautomator` or `/system/bin/input` when running as `uid=0` (or `COMPUTER_MCP_ANDROID_GUI=1`, disabled via `COMPUTER_MCP_ANDROID_GUI=0`):

`get_screen_snapshot` (`e1..eN`, `maxElements` 10–400), `click_element` (`holdMs >= 300` performs long-press swipe), `type_into_element` (ASCII via `input text`, Unicode via Android 12+ `cmd clipboard set-text` + paste keyevent or `ADB_INPUT_TEXT`), `mouse_click`, `mouse_drag`, `mouse_scroll`, `type_text`, `key_press`, `take_screenshot` (`screencap -p` PNG), `list_windows`, `focus_window` (`cmd package resolve-activity` + `am start`, fallback to `monkey`), `run_steps` (1–25 steps).

### Non-CDP Browser Bridge (15 tools, `extensions/browser-bridge/`)

Mounted as a `stdio` upstream in `gateway.json` (e.g. `/browser`) or run directly as an STDIO MCP server. Load `extensions/browser-bridge/extension/` as an unpacked MV3 extension in Chrome/Edge and enter the port (`18923` by default) and the 32-byte random token from `%LOCALAPPDATA%\ComputerMcp\browser-bridge\token.json` (or `~/.config/ComputerMcp/browser-bridge/token.json`).

Tools: `browser_status`, `list_tabs`, `open_tab`, `navigate`, `switch_tab`, `close_tab`, `get_dom_snapshot` (Open Shadow DOM + same-origin iframe, `b1..bN` IDs, repeated-item clustering, incremental diff), `click` (`>>>` Shadow DOM selector support), `type` (auto-redacts password fields or `sensitive=true`), `select_option`, `press_key`, `scroll`, `wait_for` (`MutationObserver`), `get_text`, `run_steps` (1–25 steps).

- Tabs opened by `open_tab` join a dedicated `ComputerMcp` tab group by default (`useAiTabGroup=true`), and `list_tabs` hides non-AI user tabs unless `includeAllTabs=true`.
- Content commands accept `dialogPolicy` (`auto_accept` / `auto_dismiss` / `passthrough`) to prevent native `alert`/`confirm`/`prompt` modals from deadlocking a tab (returning structured `DIALOG_BLOCKED` on timeout).
- WebSocket server binds `127.0.0.1` only, validates `Host` and extension `Origin` (`chrome-extension://`, `extension://`, `moz-extension://`), and the extension includes a built-in financial/password-manager domain denylist plus a read-only toggle.

---

## Core Subsystems

### Gateway Routing, OAuth 2.1 & Auth Separation

- **Data Plane vs. Control Plane Isolation**: MCP endpoints (`/{slug}`, `/{slug}/mcp`, `/state`, `/metrics/tokens`, and mounted upstreams) authenticate via OAuth 2.1 Bearer tokens or `COMPUTER_MCP_STATIC_TOKEN`. Control-plane endpoints (`/api/*`) **never** accept MCP Bearer tokens; they require a single-admin session cookie (`cmcp_admin_session`, `HttpOnly; SameSite=Strict`, 24h TTL, PBKDF2-SHA256 210,000 iterations) or direct loopback access when `requireLoginOnLoopback=false`. Initial admin setup (`POST /api/admin/auth/setup`) is restricted to direct loopback only.
- **OAuth 2.1 + PKCE S256 + DCR**: Serves `/.well-known/oauth-authorization-server`, `/.well-known/oauth-protected-resource` (and subpath variants per RFC 9728), `POST /register` (max 50 clients, 10 req/min), bilingual `GET/POST /authorize` (CSRF cookie, 5-failure 5-minute lockout, 20 req/min), and `POST /token` (5m single-use auth code, 24h access token, 90d rotating refresh token with replay detection revoking the entire token family, 30 req/min).
- **Dynamic Endpoint Groups**: Default groups are `/computer` (all modules) and `/gui` (`gui` only, workspace rules off). Create, edit, delete, or import/export custom `/{slug}` (and `/{slug}/mcp`) profiles in `/ui` or `/api/groups` without restart, each with its own `enabledModules`, `disabledTools`, `safetyGuardEnabled`, `injectWorkspaceRules`, `allowedModelPools`, and `allowedReadRoots`.
- **Hardening**: Kestrel 2 MB body cap; `Host` header allowlist (loopback + `externalUrl` host) against DNS rebinding; unauthenticated `/health` returns `{"status":"ok"}` only; `StdioUpstreamHost` scrubs gateway secrets from child environments; `HttpUpstreamHost` blocks redirects, caps raw responses at 4 MB, and blocks cloud metadata SSRF targets (`169.254.0.0/16`, `fe80::/10`, `fd00:ec2::254`, `metadata.google.internal`).

### Storage, Audit, Notifications & Web Push

- **SQLite WAL (`data/computermcp.db`)**: 13 tables (`schema_migrations`, `app_meta`, `token_usage`, `oauth_clients`, `oauth_tokens`, `oauth_used_refresh_tokens`, `oauth_auth_codes`, `strategy_profiles`, `audit_events`, `approval_queue`, `admin_account`, `admin_sessions`, `web_push_subscriptions`) with `WAL`, `synchronous=NORMAL`, `busy_timeout=5000`, and automatic one-time migration of legacy JSON/JSONL state files.
- **Structured Audit Logging (`AuditLogger`)**: Paired `start` and `done`/`error` JSONL records with secret redaction, base64 stripping, 320-char argument truncation, `edits` summarization, and `10 MB x 5` rotation, mirrored to SQLite in gateway mode.
- **Outbound Notifications & Web Push**: `JobNotifier` supports `toast`, `mcp` (upstream tool call), `webhook`, and `http` adapters (secrets referenced only via `CMCP_*` or `COMPUTER_MCP_NOTIFY_*` env vars), firing on long-running background job completion (`MinElapsedSec`, default 20s) and approval requests. `WebPushService` implements RFC 8291 (`aes128gcm`) and RFC 8292 (VAPID ES256) with zero external dependencies, backing the `/ui` PWA service worker (`/ui/sw.js`).

### Workspace Rules Injection (`WorkspaceRulesInjector`)

- Automatically injects workspace rules once per MCP session (16 KB total budget with reserved slices: up to 3 KB for on-demand `.agents/rules/*.md` and `.agents/skills/*/SKILL.md` indexes, up to 4 KB for global rules under `~/.gemini/` or `COMPUTER_MCP_GLOBAL_RULES`, and nearest-directory-first priority for project `AGENTS.md` / `GEMINI.md` up to 12 parent levels).
- Deduplicates by `(mtime, length, sha256)` per session and skips echoing a rule file currently being read by `read_file`.
- If `TrustedWorkspaceRoots` is configured, untrusted directories skip project rules and project skills completely.
- Emits a compact 3–5 line path pointer reminder after 20 calls or 15 minutes idle so sessions remain grounded after cloud context compaction.

### Worker Delegation & Session Reuse (`WorkerTools` / `WorkerBindingStore`)

- Routes `dispatch_worker` across `agy`, `dsh`, `opencode`, and `claude` using configurable named model pools (default tiers: `coding`, `deep`, `free`) with per-channel disable flags, wildcard model blocklists, and automatic 429/rate-limit fallback.
- Passing `fromJobId` reuses an existing `agy` conversation (`--resume <conversation_id>`) persisted in `data/worker-bindings.json` (max 200 entries, LRU pruned).
- Auto-rotates to a fresh session (`fresh_fallback`) on directory/channel/model drift, idle TTL (`45 min`), input token budget (`80,000` tokens), or max dispatches (`8`), and retries once cleanly if `--resume` fails without modifying the working tree. Concurrent reuse of the same `fromJobId` is blocked via an exclusive in-flight lease (`ERR_WORKER_JOB_BUSY`). Channels other than `agy` fall back cleanly to a fresh stateless run (`unsupported_channel`).

### GUI Ergonomics & Watchdog Behavior

- **UserInputWatchdog**: **Disabled by default** (`COMPUTER_MCP_USER_GUARD_MS=0`) so mouse or keyboard movement does not interrupt AI execution. To opt in to automatic yielding when a human uses mouse/keyboard, set `COMPUTER_MCP_USER_GUARD_MS` (e.g. `1500`, max `30000`). When enabled, physical input calls within the guard window (outside the 180 ms agent echo window) throw `ERR_USER_CONTROL` unless `force=true` is passed (`click_element`, `type_into_element`, `click_target`).
- **Double-Esc Emergency Stop**: `run_steps` and `wait_for_ui` poll `GetAsyncKeyState(VK_ESCAPE)` (hookless, 25 ms interval) when `DoubleEscStopEnabled=true`; two Esc taps within 800 ms abort immediately and release all held keys/buttons.
- **DWM Edge Glow & Coach Overlay**: Follow the live Windows DWM accent color, remain click-through and non-activating, and automatically hide when `SHQueryUserNotificationState` reports exclusive D3D fullscreen (`QUNS_RUNNING_D3D_FULL_SCREEN`).
- **Windows System Tray (`TrayIconHost`)**: 3-state icon (green idle / blue active / amber paused), one-click Pause/Kill-All-Active, toggle switches for EdgeGlow / CoachOverlay / High-Risk Gate, quick `/ui` and log-folder links, and clickable approval balloon notifications.

---

## Security Model & Boundaries

> **Honest security boundary**: ComputerMcp provides **application-layer guardrails** against destructive commands, accidental secret exfiltration, and unapproved high-risk operations. It is **not** an OS-level, VM, or container isolation sandbox. Any shell command or worker CLI that passes validation executes with the OS privileges of the `ComputerMcp` process.

Key guardrails enforced in code:

- **Hard Command Denylist (`SafetyGuard`)**: Blocks disk/system formatting (`format`, `diskpart`, `mkfs`, `fdisk`, `bcdedit`, `cipher`, `takeown`, `sfc`), power control (`shutdown`, `reboot`, `poweroff`, `halt` — enforced even if a group disables `safetyGuardEnabled`), registry writes (`reg add`/`delete`), `git push --force`/`-f`/`--force-with-lease`, `git reset --hard`, `git clean -*f`, and root `rm -rf`.
- **Out-of-Band Human Approval (`ApprovalQueue`)**: High-risk actions (`HKLM` registry access, Windows firewall changes, system service edits, scheduled task edits, and recursive `fs_ops` deletion) require human approval. In gateway mode, the server waits briefly (`ApprovalSyncWaitMs`, default 15s); if not decided yet, it returns `awaiting_approval` with a deferred `jobId` (`job-apr_*`) and HMAC-signed `/ui/approve/{id}?sig=...` mobile link (5-minute TTL, single-use, bound to session + cwd + tool + target). Once approved, `run_cmd`, `job_ctl:send_input`, and recursive `fs_ops:delete` execute automatically in the background; models cannot self-approve. In STDIO mode, falls back to a 60-second single-use `confirmToken`.
- **Egress DLP (`EgressDlp`)**: Enabled by default (`EgressDlpEnabled=true`, `StripSensitiveChildEnvVars=true`). Blocks reads of `~/.ssh/` private keys (allowing `.pub`, `config`, `known_hosts`, `authorized_keys`), `.env` / `.env.*` (allowing `.env.example`/`.sample`/`.template`), `.pem`/`.key`/`.p12`/`.pfx`, Firefox/Chromium credential stores, and custom `SensitiveReadDenyPaths`; blocks shell commands dumping private keys while permitting `ssh`/`scp`/`sftp`/`rsync`/`git -i`/`IdentityFile=`; strips sensitive env vars from child processes; redacts private keys, AWS `AKIA*`, provider keys, Bearer tokens, and custom keywords from outputs. Groups can also enforce strict `AllowedReadRoots`.
- **Write Path Protection**: Blocks writes to the Windows system directory and configured `ProtectedDirectories` / `COMPUTER_MCP_PROTECTED_PATHS` after resolving symlinks and NTFS junctions.
- **Claude Code High-IL Hook**: `scripts/claude-pretool-guard.mjs` provides a local `PreToolUse` hook prompting for confirmation on high-risk `run_cmd` / `fs_ops` calls.

---

## Configuration & Environment Variables

| Variable | Default | Purpose |
| :--- | :--- | :--- |
| `COMPUTER_MCP_GATEWAY_CONFIG` | — | Path to `gateway.json` (overridden by `--config`) |
| `COMPUTER_MCP_GATEWAY_PASSWORD` | — | OAuth 2.1 `/authorize` password (also accepts `MCP_PROXY_PASSWORD`) |
| `COMPUTER_MCP_STATIC_TOKEN` | — | Optional static Bearer token for MCP data-plane requests |
| `COMPUTER_MCP_LISTEN` | `127.0.0.1:8090` | Override `listen` address/port |
| `COMPUTER_MCP_EXTERNAL_URL` | `http://127.0.0.1:8090` | Override public/tunnel `externalUrl` (used for OAuth metadata & approval links) |
| `COMPUTER_MCP_DATA_DIR` | `data` | Directory for `computermcp.db`, `runtime-settings.json`, `worker-bindings.json` |
| `COMPUTER_MCP_AUDIT_LOG` | — | Path to JSONL audit log (`10 MB x 5` rotation) |
| `COMPUTER_MCP_NO_TRAY` | `0` | Set `1` to disable Windows tray icon in `--gateway` mode |
| `COMPUTER_MCP_PROTECTED_PATHS` | — | Semicolon-separated extra read-only/protected write paths |
| `COMPUTER_MCP_GLOBAL_RULES` | `~/.gemini/GEMINI.md` (+ `AGENTS.md`) | Explicit global rules file path |
| `COMPUTER_MCP_BASH_PATH` | Auto-detected | Explicit `bash` executable path |
| `COMPUTER_MCP_EDGE_GLOW` | `1` | Set `0` / `false` to disable DWM edge glow |
| `COMPUTER_MCP_USER_GUARD_MS` | `0` (disabled) | Human mouse/keyboard yield window in ms (max `30000`) |
| `COMPUTER_MCP_ANDROID_GUI` | Auto on Android root | Set `1` to force-enable or `0` to disable `AndroidRootGuiBackend` |
| `COMPUTER_MCP_AGY_MODEL` | `gemini-helium-high` | Default model for `agy` worker channel |
| `COMPUTER_MCP_OPENCODE_MODEL` | `opencode/deepseek-v4.1-flash-free` | Default model for `opencode` worker channel |
| `COMPUTER_MCP_PROXY_URL` | `http://127.0.0.1:10808` | HTTP/HTTPS proxy passed to `opencode` worker |
| `COMPUTER_MCP_TEMP_DIR` | System temp | Directory for temporary worker spec files |
| `CMCP_*` / `COMPUTER_MCP_NOTIFY_*` | — | Only allowed env var prefixes for outbound notification auth headers |
| `BROWSER_BRIDGE_PORT` | `18923` | Localhost WebSocket port for Browser Bridge |

---

## License

Licensed under the [GNU General Public License v3.0 (GPL-3.0-only)](LICENSE).
