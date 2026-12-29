# Changelog

All notable changes to `ComputerMcp` are documented in this file.

## [Unreleased]

### Added
- **Privacy Window Blocklist Enforcement (`PrivacyWindowGuard`, `SnapshotEngine`, `ScreenCapture`)**:
  - Enforced `RuntimeSettings.PrivacyWindowBlocklist` with case-insensitive substring and `*` wildcard matching on both window titles and process names.
  - `SnapshotEngine` and targeted `windowHandle` screenshots now throw `ERR_PRIVACY_BLOCKED` before UIA/OCR or pixel capture; desktop/region captures draw an opaque `PRIVACY MASKED` overlay over matching visible windows.
- **Hot-Reloadable Guard, Probe & Security Settings in `/ui` (`RuntimeSettings`, `UserInputWatchdog`, `McpGatewayHost`, `Gateway/Ui/`)**:
  - Promoted `UserGuardMs` (0–30,000 ms, default `0`, falling back to `COMPUTER_MCP_USER_GUARD_MS` when `0`) and `SessionProbeEnabled` (default `false`, OR-ed with `COMPUTER_MCP_SESSION_PROBE=1`) to hot-reloadable runtime settings.
  - Exposed `UserGuardMs`, `ApprovalSyncWaitMs`, `ClientTimeoutOverrides` (collapsible key/value editor), `StripSensitiveChildEnvVars`, `CustomRedactionKeywords`, `PrivacyWindowBlocklist`, and `SessionProbeEnabled` in `/ui`.
- **`/ui` Embedded Assets, Theme Toggle & Anti-Jitter Console (`SettingsUiPage`, `Gateway/Ui/`)**:
  - Split `SettingsUiPage.cs` into embedded `index.html`, `app.css`, and `app.js` resources with `ETag` / `304 Not Modified` caching on `GET /ui`.
  - Added dark/light theme toggle, `visibilitychange` polling pause, render-signature diff guard, sticky global approval banner, URL hash tab routing, log error/tool filters, one-click `jobId` copy, collapsible low-frequency settings cards, and a floating dirty-state save bar.
- **Conditional Rules Indexing & Compaction-Resilient Pointer Keepalive (`WorkspaceRulesInjector`)**:
  - Indexed `.agents/rules/*.md` as compact `[rules-index]` on-demand paths instead of inflating full rule bodies, with a dedicated 3 KB index reserve (when budget >= 8 KB) and graceful per-line truncation.
  - Added lightweight `[rules-reminder]` pointer keepalive emitted after 20 calls or 15 minutes idle (configurable) when a long-lived `Mcp-Session-Id` produces no new rule deltas, keeping rule/skill paths visible after context compaction without resending full bodies.
- **Configurable Screenshot Defaults (`RuntimeSettings`, `GuiServer`, `SettingsUiPage`, `AndroidRootGuiBackend`)**:
  - Added hot-reloadable `ScreenshotFormat` (`jpeg`/`png`), `ScreenshotQuality` (`30–95`), and `ScreenshotMaxWidth` (`0` or `320–3840`) settings exposed in `/ui`.
  - Wired defaults into Windows `GuiServer.take_screenshot` and accepted the parameters in `AndroidRootGuiBackend.take_screenshot` (noting PNG fallback while a native JPEG/resize encoder is not bundled on Android).
- **Dynamic Version Resolution (`AppVersion`)**:
  - Replaced hardcoded `"1.7.1"` version strings across `Program`, `McpServer`, `GuiServer`, `McpGatewayHost`, `StdioUpstreamHost`, and `SettingsUiPage` with `AppVersion.Current` derived from assembly metadata (`1.8.1`).

### Fixed
- **`/ui` Mobile Layout & Table Overflow (`Gateway/Ui/index.html`, `app.css`, `app.js`)**:
  - Removed `html, body { overflow-x: clip }`, constrained grid/card containers with `min-width: 0; max-width: 100%`, wrapped wide tables in `.kv-table-scroll` with right-edge scroll fades, converted action tables (approvals, groups, jobs, processes) to stacked cards below `640px`, balanced the 5-card KPI grid on narrow screens, and un-stuck `header` below `720px` so the tab bar docks cleanly at the top.
- **Job-ID-Based `agy` Worker Continuation (`WorkerTools`, `WorkerBindingStore`, `McpServer`, `ProcessJobManager`, `RuntimeSettings`, `SettingsUiPage`)**:
  - Replaced manual `binding` aliases on `dispatch_worker` with `fromJobId` (and snake_case alias `from_job_id`): every `agy` dispatch automatically persists `jobId -> conversationId` in `data/worker-bindings.json` (with 200-entry LRU auto-pruning and default `IdleTtlMinutes` raised from `10` to `45` minutes), switches `channel: "auto"` candidate order to `agy -> dsh -> opencode -> claude` when `fromJobId` is passed, holds in-flight concurrency leases until background exit (`ERR_WORKER_JOB_BUSY` if still running), and transparently falls back to a fresh session (`sessionStatus: "fresh_fallback"` + `fallbackReason`, including `unsupported_channel` for non-`agy` channels) when expired, missing, or when `workdir`/model changes.
  - Registered one-shot job finalizers (`RegisterJobFinalizer` / `WaitForFinalizerIfNeeded`) and persisted session summaries onto `ManagedJobStatusSnapshot.Binding` (`SetJobBindingSummary`).
- **Approval Notification Click Routing & Mobile Button Layout (`TrayIconHost`, `JobNotifier`, `McpGatewayHost`, `SettingsUiPage`, `Program`)**:
  - Extended `JobNotifier` toast handler to pass `clickPath`/`clickUrl` (`approvePath` / `approveUrl`) so clicking a Windows tray balloon opens `/ui/approve/{id}?sig=...` directly via `TrayIconHost.ResolveBalloonClickUrl`.
  - Kept Approve/Deny buttons on a single horizontal row (`flex-wrap: nowrap`, `white-space: nowrap`) on both `/ui/approve` and mobile `/ui` viewports, and added a link back to `/ui` on the approval page.
- **Android Root Module & Android 17 GUI Compatibility (`packaging/android-module/`, `AndroidRootGuiBackend`, `ProcessJobManager`)**:
  - Hardened `service.sh` with atomic `busybox flock` locking, boot-completed wait, `.env.local` loading, and 5 MB log rotation; updated `action.sh` and `uninstall.sh` with cmdline-verified PID matching and health polling.
  - Expanded `webroot/index.html` WebUI with gateway start/stop/restart controls, OAuth password copy/show/reset, and live log viewing.
  - Added `StripBundledLdLibraryPath` in both `AndroidRootGuiBackend` and `ProcessJobManager` child processes so bundled OpenSSL 3 libraries do not shadow system BoringSSL/Termux libraries; added `dumpsys window` fallback for `mCurrentFocus`; switched app launch to `cmd package resolve-activity --brief` + `am start -n` (with `/system/bin/sh /system/bin/monkey` fallback); trimmed leading `{` from `realActivity=` parsing.

### Changed
- **Copyright Header Cleanup**:
  - Unified and simplified GPL-3.0-only SPDX copyright headers across source and test files to `enginepa` (`b5ad407`, `7304634`).

## [1.8.1] - 2026-12-27

### Added
- **Zero-Dependency Web Push Notifications (`WebPushService`, `StateStore`, `McpGatewayHost`, `SettingsUiPage`)**:
  - Implemented RFC 8291 (`aes128gcm`) payload encryption and RFC 8292 (VAPID ES256) signing with persistent VAPID keys and subscriptions in SQLite (`computermcp.db`), zero third-party push SDKs.
  - Added `/ui/sw.js`, `/ui/manifest.webmanifest`, `/api/webpush/status`, `/api/webpush/subscribe`, `/api/webpush/unsubscribe`, `/api/webpush/test`, and subscription controls in `/ui`.
  - Automatic pruning on HTTP `404`/`410` push responses and SSRF/HTTPS validation on push endpoints; wired to long-running job completion and `approval_required` events.
- **Android Root GUI Backend, Bionic SQLite Resolver & Root Module (`AndroidRootGuiBackend`, `BionicSqliteResolver`, `packaging/android-module/`)**:
  - Added `AndroidRootGuiBackend` implementing `IGuiBackend` with 12 tools (`get_screen_snapshot`, `click_element`, `type_into_element`, `mouse_click`, `mouse_drag`, `mouse_scroll`, `type_text`, `key_press`, `take_screenshot`, `list_windows`, `focus_window`, `run_steps`) using native `uiautomator`, `screencap`, `input`, `wm`, `dumpsys`, and `am`/`monkey`.
  - Added `BionicSqliteResolver` to fall back to `/system/lib64/libsqlite.so` (or `/system/lib/libsqlite.so`) on Android Bionic hosts where glibc-linked `libe_sqlite3.so` cannot load.
  - Added generic Magisk / KernelSU / APatch module packaging (`packaging/android-module/build-android-module.sh`, renamed from `packaging/android-ksu/`).
- **OAuth `/authorize` Bilingual i18n (`McpGatewayHost`, `scripts/install.ps1`)**:
  - Added zh/en localization (`lang` query/form param + `Accept-Language` detection) and clearer `COMPUTER_MCP_GATEWAY_PASSWORD` hints to `/authorize` error/CSRF/rate-limit responses and the Windows installer.

### Changed
- **Windows Logon Launch Wrapper (`scripts/install.ps1`)**:
  - Switched scheduled-task startup to a zero-flash `wscript.exe` wrapper (`start-gateway.vbs`) with a 5-second logon delay (`PT5S`).
- **Release Packaging & Prerelease Gating (`.github/workflows/release.yml`)**:
  - Bundled Bionic OpenSSL 3 (`libssl.so.3` / `libcrypto.so.3`) for `linux-bionic-arm64`, handled unversioned OpenSSL 3 build outputs, and fixed `pipefail` SIGPIPE on `llvm-nm | grep -q`.
  - Auto-detected prerelease tags (`*-*` -> `--prerelease`) and gated stable releases to exclude unverified experimental assets (`*-android-module-*.zip`, `*-linux-bionic-*.tar.gz`, `*-osx-*.tar.gz`).

## [1.7.1] - 2026-12-25

### Added
- **Browser Bridge `run_steps` Batch Tool (`extensions/browser-bridge`)**:
  - Added `run_steps` (1–25 sequential browser actions: `click`, `type`, `select_option`, `press_key`, `scroll`, `wait_for`, `wait_ms`, `navigate`, `get_text`) with `stopOnError`, optional `includeSnapshotAfter`, and sensitive input redaction (15 browser-bridge tools total).
- **Dual-Package Release Workflow & Windows Installer (`.github/workflows/release.yml`, `scripts/install.ps1`)**:
  - Added automated multi-platform release packaging (`self-contained` and `framework-dependent` variants) and an interactive Windows PowerShell installer supporting standard user, elevated admin, and portable modes.
- **`/ui` Sensitive Read Blocking & Non-Readable Directories (`SettingsUiPage`, `FileTools`, `SearchTools`)**:
  - Exposed **Egress DLP toggle (`egressDlpEnabled`)** and **Non-Readable Directories / Path Rules (`sensitiveReadDenyPaths`)** directly in `/ui` under Security & Workspace Trust, giving users full control to restrict directories or allow reading keys when needed.
  - Enforced `EgressDlp.CheckReadPath` consistently across `list_dir` (including group `AllowedReadRoots`), `find_files` (with `--` separator before `fd` pattern), and `read_file` / `grep_code`.

### Fixed
- **Post-Tag Security Hardening & Clean Defaults (`4e268cd`)**:
  - Enforced per-group `AllowedReadRoots` even when `EgressDlpEnabled` is `false`, expanded `~` and normalized trailing separators in custom deny rules, passed `group` and `sessionId` consistently through `SearchTools`, `FileTools`, and `WorkerTools`, handled early spawned-job completions in `ApprovalQueue`, and enforced single `Origin` header plus scheme/port matching on mutating control-plane APIs.
  - Removed hardcoded client timeout overrides and model IDs from `RuntimeSettings` defaults (`CreateDefaultClientTimeoutOverrides` now empty; `WorkerPolicySettings` default tiers omit fixed model names).
- **Approval Queue Concurrency, Session Isolation & Paused Guard (`ApprovalQueue`, `ProcessJobManager`, `McpServer`, `McpGatewayHost`)**:
  - Replaced boolean `SyncWaitActive` with lock-protected `SyncWaiters` refcount, merged waiter decrement and decision consumption under a single lock, and handled external cancellation cleanly (`approved_awaiting_retry` for no-executor tools).
  - Bound `ManagedJob` to its originating `SessionId`, rejected wildcard `Mcp-Session-Id: *`, and enforced session ownership (`ERR_APPROVAL_MISMATCH`) across `job_ctl` (`list`/`status`/`read_output`/`send_input`/`kill`).
  - Re-checked gateway `Paused` state both on deferred background launch and immediately after synchronous short-wait approval consumption (`ERR_PAUSED`).
  - Synchronized deferred `run_cmd` completion status and cached results on exit/poll, preserved `jobId` (`job-apr_*`) and `approvalId`, prevented post-eviction `KeyNotFoundException`, and wired `MarkExecutionCompleted`/`MarkExecutionFailed` for `edit_file`, `fs_ops`, and `dispatch_worker`.
  - Honored `ApprovalSyncWaitMs > 15s` overrides, checked `TryDecide` return value in `job_ctl(kill)`, and added `confirmToken` to the `job_ctl` tool schema.
- **Cross-Platform, Encoding & CI Stability (`SafeSha256`, `FileTools`, `SearchTools`, `SettingsUiPage`, `Phase3HardeningTests`)**:
  - Wrapped `SafeSha256.Compress` in `unchecked`, zeroed HMAC key/pad stack buffers via `CryptographicOperations.ZeroMemory`, and pooled stream buffers with `ArrayPool<byte>.Shared`.
  - Capped UTF-8 trailing-byte backtrack in `FileTools.LooksLikeGbk` to 3 bytes on truncated samples.
  - Switched `SearchTools.EnumerateSafeFiles` symlink filtering to `DirectoryInfo.LinkTarget is not null` so Windows OneDrive cloud directories are not skipped.
  - Wired `/api/overview` `computerRoutePath`, fixed Quick Connect Claude CLI quoting, and stabilized interactive stdin CI tests with a `READY` handshake.

## [1.7.0] - 2026-12-25

### Added
- **Cross-Platform Headless Target (`net11.0`) & `IGuiBackend` Split**: Multi-targeted `ComputerMcp` across `net11.0-windows10.0.19041.0` (full L1–L4 desktop) and `net11.0` (headless L1 + gateway via `NullGuiBackend`), isolating Win32/UIA/WinRT OCR/tray code under `WINDOWS_GUI`.
- **Linux, macOS & Rooted Android (`linux-bionic-arm64`) Runtime Support**: Added cross-platform executable discovery (`FindExecutableOnPath` with optional Termux toolchain fallback), POSIX `sh`/`zsh`/`bash` execution in `ProcessJobManager`, Android OS detection in `EnvironmentProbe`, platform-aware `run_cmd` shell schema, `linux-bionic*` build defaults (`EventSourceSupport=false`, `ServerGarbageCollection=false`, `InvariantGlobalization=true`), and pure-managed `SafeSha256` on Android to avoid BoringSSL missing-symbol issues without requiring external OpenSSL.
- **3-OS GitHub Actions CI (`.github/workflows/ci.yml`)**: Automated build and test verification across `windows-latest`, `ubuntu-latest`, and `macos-latest`.
- **Control-Plane Auth Separation & SQLite WAL State Store (`AdminAuthService`, `StateStore`, `McpGatewayHost`)**: Added single-admin PBKDF2-SHA256 login directly inside `/ui` via `/api/admin/auth/status`, `/api/admin/auth/setup` (loopback-only initial setup with loopback setup prompt), `/api/admin/auth/login`, `/api/admin/auth/logout`, and `/api/admin/auth/password` (`cmcp_admin_session` `HttpOnly; SameSite=Strict` cookie, optional `RequireLoginOnLoopback`), split control-plane `/api/*` auth from MCP data-plane Bearer tokens, and consolidated token usage, OAuth clients/tokens/auth codes, approval queue, strategy profiles, admin auth, and audit events into a single SQLite WAL database (`computermcp.db`; worker bindings remain in `data/worker-bindings.json`).
- **7-Tab `/ui` Console — Logs, Jobs & Spawned Processes, and Icon Library (`SettingsUiPage`, `McpGatewayHost`, `IconMatcher`, `OcrProvider`)**:
  - Expanded `/ui` from 5 to 7 tabs by adding the **Logs** tab (`GET /api/logs?source=audit|gateway`) and **Jobs & Spawned Processes** tab (`GET /api/jobs`, `GET /api/jobs/{jobId}`, `POST /api/jobs/{jobId}/kill`, `GET /api/processes`, `POST /api/processes/{pid}/kill` strictly scoped to gateway-spawned descendant PIDs).
  - Added custom PNG **Icon Library** management (`GET /api/icons`, `POST /api/icons` up to 256 KB, `DELETE /api/icons/{name}`) and occluded-window `PrintWindow` capture support in `OcrProvider` and `IconMatcher`.
  - Added dedicated skills/index budget reservation in `WorkspaceRulesInjector` and transient HTTP retry (`12s` timeout, 1 retry) in `JobNotifier`.
- **Egress DLP Guardrails & Fine-Grained SSH Allowlist (`EgressDlp`)**: Added sensitive read-path blocking, output secret redaction (`PRIVATE KEY`, provider keys, custom keywords), and child-process sensitive env var stripping. Refined SSH rules to allow `~/.ssh/*.pub`, `~/.ssh/config`, `~/.ssh/known_hosts`, and `authorized_keys`, plus `ssh`/`scp`/`sftp`/`rsync`/`git` consuming keys locally via `-i` or `IdentityFile=`, while strictly blocking private key reads across file tools and shell commands (`cat`, `Get-Content`, `base64`, `python`, `scp <key> host:`, etc.).
- **Refactored Approval UX (`ApprovalQueue`, `McpServer`, `/ui/approve`)**: Increased configurable synchronous short-hold (`ApprovalSyncWaitMs`, default `15000ms`) so prompt approvals execute in the same turn; on timeout, falls back to `status: "awaiting_approval"` with a persisted `jobId` snapshot that auto-executes in background upon approval (eliminating `confirmToken` replay and `ERR_APPROVAL_MISMATCH`); added a deterministic `job_ctl` polling hard gate (`stopPolling: true`, `nextAction: "hand_off_approve_url_to_user"` after >2 polls).
- **Per-Session Optimistic File Lock, Workspace Trust, Session Probe & `/ui` Quick Connect**: Enforced read-before-write optimistic locking in `FileTools`, added trusted workspace root allowlisting for rule injection, TTL/epoch drift tracking (`[_env_delta]`) in `EnvironmentProbe`, automatic cleanup of temporary `worker-spec-*.md` files in `WorkerTools`, opt-in redacted session probe logging (`COMPUTER_MCP_SESSION_PROBE=1` -> `logs/session-probe.jsonl`), and a 1-click **Quick Connect (Gemini / Claude / Cursor)** snippet panel in `/ui`.

### Changed
- **Removed Legacy `dsh-1214` Channel**: Dropped hardcoded `dsh-1214` channel definitions from `WorkerTools`, `WorkerModelDiscovery`, `EnvironmentProbe`, `RuntimeSettings`, and `SettingsUiPage`.

### Security & Fixes
- **OAuth PKCE / Redirect, Session Isolation & Upstream Proxy Hardening**: Enforced strict PKCE `S256` and redirect URI validation, upstream SSRF/proxy isolation, distinct random `Mcp-Session-Id` assignment per `initialize` handshake (preventing cross-conversation sharing on one OAuth token), and junction/symlink skill root deduplication in `WorkspaceRulesInjector`.
- **Browser Bridge Hardening**: Added native dialog handling, scroll-container snapshots, password field redaction, and AI tab-group scoping in `extensions/browser-bridge`.
- **Cross-Platform Compatibility**: Added `LooksLikeGbk` heuristic for non-zh-CN hosts in `FileTools` and skipped dot-prefixed directories in `SearchTools.EnumerateSafeFiles` fallback without hiding root dotfiles.

## [1.6.1] - 2026-12-23

### Added
- **Per-Client Sync Timeout Overrides (`ClientTimeoutOverrides`)**: Automatically caps effective `run_cmd` and `dispatch_worker` synchronous wait timeouts based on MCP handshake `clientInfo.name` (e.g., `lumenflow` -> `8000ms` / `6000ms`) when no smaller explicit timeout is supplied.
- **Non-Blocking Out-of-Band Approval Continuation (`awaiting_approval`)**: Caps synchronous wait on approval-gated calls to a short threshold, returning structured `awaiting_approval` metadata (`approvalId`, signed `approveUrl`, `expiresAt`) and supporting single-use continuation via `confirmToken="approval:<id>"`.
- **Expired-ID Inline Diffs (`click_element` / `type_into_element`)**: Attaches lightweight foreground `failureSnapshot` diffs when targeting stale or missing element IDs, avoiding redundant snapshot round trips.
- **Atomic Clipboard Paste Mode (`type_text`)**: Added optional `pasteMode` (`"typing" | "clipboard" | "auto"`) with non-text clipboard preservation (never overwrites images/file drop lists) and delayed plain-text restoration in `finally`, plus multi-monitor negative-coordinate and mixed-DPI regression tests.

## [1.6.0] - 2026-12-23

### Added
- **5-Tab Bilingual `/ui` Console (`SettingsUiPage`)**: Redesigned the loopback-protected `/ui` control plane (zero external CDN dependencies) into five tabs: **Overview**, **Groups**, **Models**, **Decisions**, and **Settings**, with live token telemetry, endpoint URL copy, recent audit/block summaries (`GET /api/audit/recent`), and configurable global rule filenames.
- **Dynamic Endpoint Groups (`EndpointGroupConfig`, `/api/groups`, `/{slug}`)**: Create, edit, and delete dynamic MCP endpoint profiles (built-in `/computer` full access and `/gui` GUI-only with rule injection disabled) with instant hot routing, per-group module/tool filtering (`ERR_TOOL_DISABLED_IN_GROUP`), per-group workspace rule injection toggle, per-group safety guardrail toggle (for agent engines with native hooks, while always retaining hard power-control blocking and secret redaction), and per-group allowed model pools (`ERR_WORKER_POOL_NOT_ALLOWED_IN_GROUP`).
- **Custom Named Model Pools (`/api/workers/pools`)**: Upgraded fixed `coding`/`deep`/`free` routing tiers into freely creatable, editable, and reorderable named model pools integrated with endpoint group access policies.
- **StrategyCache v2 Execution-Method Decision Tree & Manual Pinning (`/api/strategy`)**: Extended `StrategyCache` to `(processName, windowClass, controlType)` triples tracking UIA Invoke/Value, background message, physical click, and OCR fallback outcomes with deterministic local-rect and control-state feedback, 5s implicit-retry negative feedback, 2-failure forced fallback, and `/api/strategy` pin/reset/export/import APIs.
- **Caller Attribution in Notifications (`CallerAttribution`, `JobNotifier`, `ApprovalQueue`)**: Captured MCP `initialize` `clientInfo.name`/version and endpoint group path per session and threaded caller metadata (client, endpoint group, worker channel/pool, binding alias, and redacted task preview) into job completion and approval notifications.
- **High-Throughput L1 & GUI Primitives (Zero New Top-Level Tools)**:
  - `edit_file`: Added two-phase memory-validated multi-file `files[]` atomic writes and `verifyCmd` 10s synchronous short-wait with seamless background `verifyJobId` handoff (no silent rollback after async handoff).
  - `grep_code`: Added optional `contextLines` (`0..10`) across both `rg -C` and the built-in fallback scanner.
  - `run_steps`: Added top-level/step-level `expectedWindow` foreground focus-drift guard, semantic `click_target` unique-match resolution (`ERR_AMBIGUOUS_TARGET` with candidate list), and lightweight `failureSnapshot` diffs attached on step failure.

## [1.5.0] - 2026-12-22

### Added
- **Connected CLI/App Overview, Live Model Discovery & Hard Disable Policy (`WorkerModelDiscovery`, `RuntimeSettings`, `WorkerTools`, `SettingsUiPage`)**: Inspect connected CLI worker channels (`agy`, `dsh`, `dsh-1214`, `opencode`, `claude`) and mounted upstream App/MCP routes directly in `/ui`, refresh live model catalogs via `POST /api/workers/models/refresh`, toggle individual channels/models, and enforce global wildcard blocklists (e.g., `*claude*`, `*carbon*`) server-side with `ERR_WORKER_CHANNEL_DISABLED` / `ERR_WORKER_MODEL_DISABLED`.
- **Tier-Based Model Routing (`WorkerTierRoute`, `dispatch_worker`)**: Added configurable `coding`, `deep`, and `free` routing tiers editable from `/ui` (`POST /api/settings`). Passing `tier` to `dispatch_worker` abstracts underlying CLI/model names from agents and automatically skips disabled or rate-limited (`429`) candidates before returning `ERR_WORKER_TIER_EXHAUSTED` if exhausted.
- **Out-of-Band Approval Queue (`ApprovalQueue`, `/ui/approve`)**: Added signed human approval links and `/ui` approvals integration with notification hooks.
- **Async Background Mode for `dispatch_worker`**: Added `background: true` to return `running` + `jobId` immediately and track via `job_ctl`, with safe `bindingLease` release.

### Changed
- **Short-Timeout Defaults for 20s Gateways**: Lowered default synchronous wait thresholds to `15000ms` for `run_cmd` (`ProcessJobManager.DefaultTimeoutMs`) and `12000ms` for `dispatch_worker` (`WorkerTools.DefaultTimeoutMs`), auto-transitioning to background `jobId` on timeout.
- **Audit & Notifier Polish**: Populated structured failure errors, summarized `edit_file` audit payloads, and reduced notifier noise.

### Security
- **Paused, Annotation & Redirect Hardening**: Blocked `job_ctl send_input` and `upstream_call` while gateway `Paused` is active, marked `job_ctl`, `upstream_call`, and mutating GUI tools with `destructiveHint=true`, and disabled automatic HTTP redirects in `HttpUpstreamHost`.

## [1.4.0] - 2026-12-22

### Added
- **Focusless-First Windows GUI Execution**: `click_element` and `type_into_element` now default to `preferBackground: true`, using UIA ControlPatterns and background `PostMessage` Enter submission before falling back to physical input. `take_screenshot` adds occluded per-window `PrintWindow` capture with a 16x16 blank-frame guard, automatic `CopyFromScreen` fallback, and `captureSource` metadata.
- **L1 Editing & Search Ergonomics**: `edit_file` returns nearest matching context lines when a hunk fails to match; `grep_code` supports batch multi-pattern search via `patterns[]`.
- **Stress, Endurance & Background MVP Test Suites**: Added unit tests for focusless GUI paths (`BackgroundParallelMvpTests`) and opt-in stress and endurance benchmarks (`Phase9ExtremeStressTests`, `Phase10Extreme100xBenchTests`, `Phase11AdversarialEnduranceTests`).

### Changed
- **Opt-In `UserInputWatchdog`**: Disabled automatic abort on human mouse movement by default so background GUI automation can share the desktop; set `COMPUTER_MCP_USER_GUARD_MS` to enable immediate yielding.
- **Streaming `read_file` & Rule Head Cache**: `read_file` streams files over 4 MB and 64-bit >2 GB offsets with NTFS sharing-violation retries; `WorkspaceRulesInjector` caches rule file heads to reduce repeated disk reads.
- **Internal Cleanup & Documentation Parity**: Consolidated duplicate Win32 P/Invokes into `Win32Native`, cached hot-path `JsonSerializerOptions`, removed unused internal helpers, and aligned `README.md` with `README.zh-CN.md`.

### Fixed
- **Rules Budget & High-DPI Icon Matching**: Fixed a global rules budget bypass in `WorkspaceRulesInjector` and 1080p scaling edge cases in `IconMatcher`.

## [1.3.1] - 2026-12-22

### Security & Hardening
- **Loopback CSRF & Notification Secret Exfiltration Defense (`McpGatewayHost` & `JobNotifier`)**: Fail closed on `Origin: null` / blank / malformed `Origin` headers for mutating local APIs; enforce `Content-Type: application/json` (`415` otherwise) on `POST /api/settings` and `POST /api/notify`; disable HTTP auto-redirects in `JobNotifier` and restrict `authEnv` / `env:<VAR>` resolution strictly to `CMCP_*` and `COMPUTER_MCP_NOTIFY_*` prefixes.
- **Pre-Mutation `verifyCmd` Gate (`FileTools` & `WorkerTools`)**: Validate `verifyCmd` against both `SafetyGuard.CheckCommand` and `CheckHighRiskConfirmation` *before* writing/moving files on disk in `edit_file`, and surface `verifyBlocked` in `dispatch_worker` instead of silently skipping blocked commands.
- **Scoped High-Risk Confirmation & Symlink/Junction Path Defense (`SafetyGuard`)**: Bind `sessionId` and normalized `cwd` into `confirmToken` fingerprints; fix `C:\Windows` prefix boundary check (`IsSameOrSubPath`) and resolve ancestor symlinks / NTFS junctions (`ResolveRealPath`) before authorizing file mutations.
- **Global Rules Budget Protection (`WorkspaceRulesInjector`)**: Reserve a dedicated budget slice for global `GEMINI.md` so oversized project/untrusted workspace rules can never starve global rules.
- **Expanded Audit Redaction (`AuditLogger`)**: Extend `RedactSensitiveText` to redact `Basic <base64>`, `X-API-Key` headers, and bare provider key prefixes (`ghp_`, `github_pat_`, `sk-`, `AIza`, `xox*`).

### Fixed
- **Concurrent `edit_file` Lost-Update Race (`FileTools`)**: Serialize `EditFileAsync` and `WriteFile` per normalized file path with `SemaphoreSlim` so concurrent edits on the same file do not silently overwrite each other.
- **Accurate Audit & Telemetry Status (`McpServer`)**: Inspect structured result payloads (`CommandRunResult`, `status: "failed"`, `ok: false`) so failed commands/workers are accurately recorded as `ok: false` in audit logs and token metrics.
- **Active Background Job Kill on Pause (`ProcessJobManager` & `McpServer`)**: Added `KillAllActive` and wired `RuntimeSettings.Changed` so enabling `Paused = true` immediately terminates active background jobs.
- **Safer Bound `agy --resume` Retry (`WorkerTools`)**: Only auto-invalidate and cold-retry after a bound `agy --resume` failure when the output indicates a session/resume error or the Git working tree is unchanged, avoiding duplicate side effects on dirty workspaces.
- **Phase 5 Efficiency & Session Hygiene**: Includes session prune cleanup (`ClearSession`), `read_file` rule self-dedup, minified `grep_code` line truncation, unnamed UIA container filtering, `run_steps` diff-by-default snapshots, and `agy` persistent conversation bindings (`WorkerBindingStore`).

## [1.3.0] - 2026-12-21

### Added
- **Generic Multi-Channel Outbound Notifications (`NotificationSettings` & `JobNotifier`)**: Replaced single-route notification fields with an orthogonal `channels[]` model supporting four adapters — **`toast`** (default zero-config Windows notification via tray balloon with safe fallback), **`mcp`** (any mounted upstream route + custom `toolName` + `argsTemplate`), **`webhook`** (generic JSON `POST`/`PUT` with `AuthEnv` reference), and **`http`** (custom headers with `env:VAR_NAME` references and `bodyTemplate`).
- **Template Engine & Fault Isolation**: Added JSON-safe `RenderJsonTemplate` (`{{title}}`, `{{text}}`, `{{event}}`, `{{status}}`, `{{jobLabel}}`, `{{elapsedSec}}`, `{{exitCode}}`), per-channel 8s timeout isolation, `enabled`/`minElapsedSec`/`events` policy gating, and secret redaction.
- **Multi-Channel `/ui` Panel & Targeted `POST /api/notify`**: Added full channel CRUD, dynamic type-specific forms, and per-channel live test buttons in `/ui`; updated `POST /api/notify` to support optional `channelId` targeting and return structured per-channel results (`{ ok, dispatched, results }`).

### Changed
- **Zero Product Specialization**: Removed all product-specific route/tool assumptions and sanitized `gateway.example.json` and inline comments to use generic upstream examples.

## [1.2.0] - 2026-12-21

### Added
- **3-Tier Environment Probe & Dual-Channel Self-Description (`EnvironmentProbe`)**: Automatically detects OS/architecture, available shells (`bash`/`pwsh`/`cmd`/`direct`) & preferred script runtimes (`python`/`node`), external CLIs & worker pools (`agy`/`dsh`/`opencode`/`claude`/`git`/`gh`/`dotnet`/`uv`), and optional acceleration tools (`rg`/`fd`/`jq` with explicit degradation notes and `scoop`/`winget` install hints — zero bundled third-party binaries). Injects a live compact summary into MCP `initialize.instructions` and a short runtime hint into `run_cmd` tool description so even clients dropping `instructions` know the active OS and default shell.
- **Native System Tray (`TrayIconHost`) & Embedded Control Panel (`GET /ui`)**: Zero-dependency WinForms `NotifyIcon` in `--gateway` mode (strictly isolated from `--stdio`/`--probe`, skip via `--no-tray` or `COMPUTER_MCP_NO_TRAY=1`) with live state indicator and quick toggles; embedded dark-mode `/ui` single-page console backed by hot-reloaded `RuntimeSettings` (`data/runtime-settings.json`) for Shell/CLI/Tools, safety/visual toggles, `StrategyCache`, token telemetry, and upstream health.
- **Built-in Background Job Auto-Notifier (`JobNotifier` & `POST /api/notify`)**: Automatically forwards completion summaries of long-running background jobs (`dispatch_worker` and async/timed-out `run_cmd`, configurable min-elapsed threshold) via the configured upstream route without agent intervention or ad-hoc scripts; exposes a loopback/Bearer-authenticated `POST /api/notify` endpoint for standalone CLI hooks.
- **First-Class `agy` Worker Pool & Session Cache Reuse**: Added `channel: "agy"` to `dispatch_worker` with optional `model` and `resumeSessionId` (`--resume`) plus structured `conversationId` and `agyUsage` (`cache_read_tokens`, `thinking_tokens`) extraction from `agy --output-format json`.
- **MCP Tool Annotations & `did-you-mean` Parameter Validation**: Added standard MCP `annotations` (`readOnlyHint`, `destructiveHint`, `idempotentHint`) across all 25 tools and Levenshtein-based unknown-parameter suggestions (`ParameterMatcher`).
- **Coach Overlay, Double-Esc Emergency Stop, Token Telemetry & High-IL Guard (`CoachOverlay`, `EmergencyStopMonitor`, `TokenMetricsCollector`, `StrategyCache`, `SafetyGuard`, `scripts/claude-pretool-guard.mjs`)**: Added the click-through `annotate_screen` overlay tool (yielding to exclusive D3D fullscreen), hookless double-Esc emergency stop (`DoubleEscDetector` / `EmergencyStopScope`), `/metrics/tokens` telemetry & `TokenEstimator`, L0 visual dHash short-circuit & EMA `StrategyCache`, single-use `confirmToken` high-risk confirmation gate, and a local Claude Code `PreToolUse` High-IL guard script.
- **Noise-Reduced `list_windows` & Converged `get_screen_snapshot`**: Added `includeMinimized` (default `false`) and `titleContains` to `list_windows`; added `cacheMode`/`diffMode` enums (backward-compatible with legacy flags), `structuredContent`, and actionable hints on unchanged/sparse snapshots.

### Changed
- **65% Schema Token Reduction**: Slimmed descriptions across all 25 MCP tools (including `run_steps` from 2,154 to 644 tokens), cutting total `tools/list` overhead from 14,307 tokens (7.15% of 200k) down to **4,959 tokens (2.48%)** while keeping all tool names and parameters backward-compatible.

### Fixed
- **L0 `skipIfUnchanged` OCR Consistency**: Unified `SnapshotEngine` L0 short-circuiting across `ocrMode=off`, `auto`, and `force`.
- **Fast-Exit Process EOF Race**: Fixed a `ProcessJobManager` stdout/stderr EOF race condition on rapidly exiting child processes under concurrency.

### Security
- **Audit Log Secret Redaction**: Enhanced `AuditLogger` to redact `Bearer` tokens, environment variable assignments (`API_KEY`/`TOKEN`/`SECRET`/`PASSWORD`), CLI secret flags, and inline JSON sensitive fields as `[REDACTED]`.
- **Loopback & Anti-Proxy Guard on `/ui` & `/api/*`**: Restricted local UI and management APIs to direct loopback connections (rejecting `X-Forwarded-For`/`X-Real-IP`/`Forwarded` reverse-proxy headers) or valid Bearer tokens, with cross-origin `Origin` checks on write endpoints.

## [1.1.0] - 2026-12-21

### Added
- **DWM Accent-Color Edge-Glow Overlay (`EdgeGlowOverlay`)**: Renders 4 non-overlapping, click-through, topmost layered edge strips with resolution-adaptive wide ambient bloom (`44–72px`), clean mitered corners, and ~50 FPS clockwise luminous marquee flow anchored to the live Windows DWM accent color (toggleable via `COMPUTER_MCP_EDGE_GLOW`).
- **Physical User Input Watchdog (`UserInputWatchdog`)**: Detects active human mouse/keyboard input via `GetLastInputInfo` and automatically yields control (`ERR_USER_CONTROL`) instead of stealing focus, while permitting agent self-input within the echo window or explicit `force: true` (configurable via `COMPUTER_MCP_USER_GUARD_MS`).
- **Event-Driven UI Waiting (`wait_for_ui`) & Background UIA Operations**: Added `wait_for_ui` (as both a standalone tool and a `run_steps` action) to poll for window/foreground/UIA control appearance or disappearance without fixed sleeps; added UIA background `InvokePattern`/`ValuePattern` paths where supported.
- **Browser-Aware Snapshot Filtering (`rootWebAreaOnly`)**: Added `rootWebAreaOnly` option to `get_screen_snapshot` to skip browser chrome (tabs/address bar) and anchor directly at the web `Document` subtree.
- **Interactive Stdin Feeding (`job_ctl` `send_input`)**: Added `send_input` action to feed stdin lines into background interactive jobs and capture incremental output.
- **Non-CDP Browser Bridge Extension (`extensions/browser-bridge`)**: Added a zero-CDP Manifest V3 Chrome/Edge extension + local stdio MCP server (`server/index.mjs`) with localhost token auth, AI tab-group isolation, read-only browsing mode, repeated list clustering, anti-honeypot visibility filtering, and DOM delta diffing.

### Fixed
- **Tool Surface Hygiene**: Fixed `run_steps` JSON schema validation and hid legacy top-level `wait_ms` (retained inside `run_steps`), keeping `/computer` focused at 26 tools (10 L1 + 14 L2–L4 + 2 upstream bridge).
- **Overlay & Watchdog Stability**: Fixed `Marshal.Copy` buffer type in `EdgeGlowOverlay` and signed tick-delta arithmetic in `UserInputWatchdog`'s agent echo window.

### Security
- **Gateway Host Header Validation**: Added strict `Host` header allowlisting (`localhost`, `127.0.0.1`, `[::1]`, and configured `externalUrl` host) to defend against DNS rebinding attacks.

## [1.0.0] - 2026-12-21

### Added
- **Multi-Step GUI Batching (`run_steps`)**: Execute 1–25 sequential GUI actions (`focus_window`, `click_element`, `type_into_element`, `mouse_click`, `mouse_drag`, `mouse_scroll`, `type_text`, `key_press`, `wait_ms`) in a single MCP tool call with upfront pre-validation, fail-fast stopping, and optional trailing `get_screen_snapshot`.
- **Streamable HTTP / SSE Upstream Proxy (`HttpMcpUpstream`)**: Gateway routes now support `type: "http"` in addition to `stdio`, including file/JSON-path Bearer token resolution (`bearerTokenFile` + `bearerTokenJsonPath`), automatic `Mcp-Session-Id` handshake/recovery, and SSE response parsing.
- **Unified Upstream Bridge Tools (`upstream_tools`, `upstream_call`)**: Single-endpoint MCP clients connected only to `/computer` can discover and invoke tools across all configured gateway upstreams with automatic schema filtering and 24KB response clamping.
- **`find_files` `includeIgnored` option**: Optional boolean flag (`false` by default) to include hidden and `.gitignore`-excluded files (while still skipping `.git`).
- **`get_screen_snapshot` `maxOcrElements` cap**: Configurable OCR item limit (default `120`, range `0–1000`) to prevent large-screen OCR floods.
- **`take_screenshot` metadata diagnostics**: Added `imageAttached`, `imageBytes`, and `mimeType` fields to the accompanying JSON metadata block while keeping standard MCP `type: "image"` blocks unchanged.

### Fixed
- **Workspace Rules Deduplication & Priority**: Fixed stateless HTTP clients (omitting `Mcp-Session-Id`) repeatedly re-injecting `_workspace_rules` by deriving a stable token-hashed session key; added per-session locking and atomic per-file `LastWriteTimeUtc` tracking; reversed the 12KB budget order to nearest-first so project `AGENTS.md` is never truncated by global rules.
- **OCR / UIA Region Deduplication**: Suppressed tiny 1-char non-CJK OCR noise and OCR items >= 65% covered by compact text-bearing UIA controls (eliminating browser tab-bar CJK/Latin OCR fragments).

### Security
- Enforced strict DCR `client_id` + exact `redirect_uri` allowlisting (`https://` or loopback `http://`, max 50 clients) and mandatory OAuth 2.1 PKCE `S256` (rejected missing challenge and `plain`).
- Added sliding-window rate limiting on `/register`, `/authorize`, and `/token`, plus 5-failure 5-minute login lockout (`429` + `Retry-After`).
- Added CSRF `HttpOnly`/`SameSite=Strict` cookie + hidden form token on `/authorize` and security headers (`X-Frame-Options: DENY`, `CSP`, `Referrer-Policy`, `Cache-Control: no-store`).
- Hardened `/health` (minimal `{"status":"ok"}` when unauthenticated; full diagnostics require Bearer) and gated `/state` behind Bearer auth for reverse-proxy / frp safety.
- Hashed all persisted access/refresh tokens with SHA-256 in `oauth-state.json`, capped request body size at 2 MB, and added 24h TTL + 200 cap on HTTP sessions.

## [0.2.0] - 2026-12-21

### Added
- **Single-Port Unified-Auth Multi-Path MCP Gateway (`--gateway`)**:
  - Built-in root OAuth 2.1 + PKCE (`S256`) + RFC 7591 Dynamic Client Registration + RFC 9728 Protected Resource Metadata (`/.well-known/oauth-protected-resource/{*subpath}`) with persistent token storage and 90-day refresh token rotation.
  - Multi-path Streamable HTTP endpoints: in-process `/computer` plus isolated external Stdio child upstreams with `env` forwarding, 24KB response clamping, resilient session auto-provisioning, and 15s SSE keep-alive pings.
  - Read-only diagnostics `/health` and `/state`.
  - Sample configuration `gateway.example.json` and full end-to-end OAuth + HTTP MCP integration tests (`Phase2GatewayTests`).

## [0.1.0] - 2026-12-21

### Added
- Initial `.NET 11` (`net11.0-windows10.0.19041.0`) repository skeleton and pre-commit guardrails.
- **L1 CLI, File, Search & Worker Engine** (10 tools): `run_cmd`, `job_ctl`, `read_file`, `write_file`, `edit_file`, `list_dir`, `grep_code`, `find_files`, `fs_ops`, and `dispatch_worker`.
- **L2–L4 Windows GUI Engine** (13 tools): Migrated Text-First `UIAutomation` + `WinRT OCR` snapshot, icon template matching, and region-first 1:1 screenshot & `SendInput` modules.
- **Deterministic Middleware**: Session-deduplicated `WorkspaceRulesInjector`, `SafetyGuard`, and UTF-8 JSONL `AuditLogger` with redaction and 10MB x 5 rotation.
