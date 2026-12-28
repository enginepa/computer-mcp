# ComputerMcp

**English** | [简体中文](README.zh-CN.md)

A unified Model Context Protocol runtime built on `.NET 11` (current version: `1.8.1`, resolved dynamically via `AppVersion`). On Windows (`net11.0-windows10.0.19041.0`), it packs coding and shell primitives, text-first GUI automation, a non-CDP browser extension bridge, and a single-port multi-path OAuth 2.1 gateway into one executable. On Linux, macOS, and rooted Android (`net11.0` headless), the same codebase runs the full `L1` CLI/file/search/worker runtime and gateway without Windows GUI dependencies; rooted Android builds automatically enable the `AndroidRootGuiBackend` (12 tools) when running as root.

## Why ComputerMcp?

Most desktop agent setups glue together separate stateless wrappers: one server for shell commands, another for files, another for screenshots, another for browser automation, and an external reverse proxy for authentication. Each layer is blind to the others' state, safety boundaries, and token cost.

ComputerMcp treats the local workstation as one managed runtime. Execution, desktop perception, workspace rule injection, safety enforcement, observability, and remote routing share a single process and control plane so they coordinate instead of colliding.

### Core Design

- **Escalating Interaction Tiers**: Agents start with deterministic CLI and file tools in `L1`, step up to fused `UIAutomation + WinRT OCR` text snapshots with short element IDs and delta diffs in `L2`, and fall back to cropped physical-pixel screenshots or template matching in `L3–L4` only when semantic trees are absent.
- **Single Control Plane**: Hot-reloaded runtime settings via the bilingual `/ui` console govern default shell, safety rules, protected directories, worker session limits, and completion notifications without restarts. Toggling `Paused` blocks new `L1` and GUI mutations and immediately terminates active background process trees.
- **Consistent Safety & Observability**: `SafetyGuard` enforces command blocklists, symlink/junction-aware path protection, and session-scoped high-risk confirmation across file writes, `run_cmd`, and `verifyCmd` hooks. Every call flows through one secret-redacting JSONL `AuditLogger` with `10MB x 5` rotation and live token telemetry.
- **Server-Owned Context Discipline**: `EnvironmentProbe` advertises the real host OS, shell, and CLI baseline at `initialize`. `WorkspaceRulesInjector` injects nearest-first, session-deduplicated rule bodies with reserved budgets for global rules and on-demand indexes, emits `.agents/rules/*.md` as `[rules-index]` pointers, and sends lightweight `[rules-reminder]` keepalives (every 20 calls or 15 min idle) so compacted long sessions retain rule/skill paths. `WorkerBindingStore` automatically persists every `agy` dispatch by `jobId` so follow-up calls can pass `fromJobId` to resume the same conversation (with in-flight busy gating, transparent fresh fallback on TTL expiry or mismatch, and a 45 min default idle TTL configurable in `/ui`).
- **Built for a Shared Human Desktop**: GUI actions default to focusless background execution via UIA ControlPatterns, background `PostMessage` submission, and occluded per-window `PrintWindow` capture, avoiding foreground focus or cursor grabs whenever possible. Click-through `EdgeGlowOverlay` marks active physical input, and `UserInputWatchdog` can be enabled via `COMPUTER_MCP_USER_GUARD_MS` to abort immediately on human mouse or keyboard activity.

### Security Scope & Roadmap

- **Current Scope**: ComputerMcp provides **application-layer guardrails** against accidental damage and common misuse; it is not an OS or container isolation sandbox. High-risk operations route through out-of-band `/ui/approve` (15s configurable sync short-hold, fallback to deferred `jobId` with server-side auto-execution on approval, a deterministic `job_ctl` polling hard gate, horizontal mobile-friendly buttons, and tray balloon click-through straight to the approval URL), paired with Egress DLP (read/shell private-key blocking while permitting `ssh`/`scp`/`rsync -i`, per-group `AllowedReadRoots` enforced even when DLP is off, output redaction, child env stripping), single-admin PBKDF2 control-plane auth, and SQLite WAL persistence (`computermcp.db`).
- **Release Channels & Roadmap**: Stable releases ship verified platforms (`win-x64`, `linux-x64`, `linux-arm64`); experimental targets (`android-module`, `linux-bionic-arm64`, `osx-*`) ship on `-beta`/`-rc` prerelease tags pending full hardware verification. Roadmap items include personal multi-device lightweight gateway aggregation (`v2.0`) and MCP `2026-07-28` `server/discover`. See [`CHANGELOG.md`](CHANGELOG.md) for release history.

## Measured Token & Latency Baseline

| Surface / Path | Measured Baseline | Comparison / Note |
| :--- | :---: | :--- |
| **`tools/list` (Windows L1–L4, 25 tools)** | **4,959 tokens** | Down 65% from 14,307 tokens pre-slimming (2.48% of a 200k context); 27 tools with gateway upstreams. |
| **`tools/list` (Headless `net11.0`, 10 L1 tools)** | **1,619 tokens** | Verified on Linux / macOS / non-root Android via `--probe`; rooted Android adds 12 GUI tools (22 total, or 24 with upstreams). |
| **L2 `get_screen_snapshot` (UIA + OCR text)** | **0 image tokens** | Short element IDs + `diffFromLast` deltas instead of repeated full-screen PNGs. |
| **L1 `run_cmd` / Approval short-hold** | **15s sync → auto-bg** | Short commands finish in 1 turn; long jobs or pending approvals degrade cleanly to `jobId` without hitting 20s gateway timeouts. |

## Capabilities

| Layer | Tools | Highlights |
| :--- | :---: | :--- |
| **L1 · CLI, Files & Workers** | 10 + 2 | Synchronous-first `run_cmd` with UTF-8 Git Bash default, auto-backgrounding, and interactive `job_ctl`; multi-encoding streaming `read_file` supporting >4 MB and 64-bit >2 GB files with NTFS share-retry; atomic multi-hunk `edit_file` with mismatch context hints and pre-mutation `verifyCmd`; `write_file`, `list_dir`, `fs_ops`; native `rg`/`fd` wrappers `grep_code` with batch `patterns[]` and `find_files` with `includeIgnored`; `dispatch_worker` plus gateway bridge tools `upstream_tools` and `upstream_call`. |
| **L2–L4 · Windows GUI** | 15 | `get_screen_snapshot` with `UIAutomation + WinRT OCR` fusion, overlap deduplication, `rootWebAreaOnly`, and `diffFromLast`; `run_steps` 1–25 step batching with `wait_for_ui`; focusless-first `click_element` and `type_into_element`; `find_icon` multi-scale grayscale template matching; occluded per-window `PrintWindow` and region-first 1:1 `take_screenshot` with hot-reloadable format/width/quality defaults (`ScreenshotFormat`/`ScreenshotMaxWidth`/`ScreenshotQuality`), `captureSource`, and byte metadata; `list_windows`, `focus_window`, `annotate_screen`, and Win32 `SendInput` fallback. |
| **Android Root GUI** | 12 | `AndroidRootGuiBackend` (experimental, auto-enabled as root on Android; requires `uiautomator`/`input`/`screencap`) exposes `get_screen_snapshot`, `click_element`, `type_into_element`, `mouse_click`, `mouse_drag`, `mouse_scroll`, `type_text`, `key_press`, `take_screenshot` (PNG fallback when no native JPEG/resize encoder is bundled), `list_windows`, `focus_window` (`cmd package resolve-activity` + `am start` with `monkey` fallback for Android 17), and `run_steps`. `BionicSqliteResolver` binds Android's `/system/lib64/libsqlite.so`. Packaged as a Magisk / KernelSU / APatch module under `packaging/android-module/` with watchdog (`service.sh`), Action health check, and module WebUI. |
| **Browser Bridge** | 15 | Manifest V3 extension and local stdio MCP server at `extensions/browser-bridge/server/index.mjs` (15 tools including `run_steps` for 1–25 sequential page actions with `stopOnError` and `includeSnapshotAfter`) with zero CDP or `chrome.debugger` usage, localhost token auth, AI tab-group isolation, optional read-only mode, repeated list clustering, anti-honeypot filtering, sensitive input redaction, and DOM diffing. |
| **Unified Gateway** | `--gateway` | Built-in OAuth 2.1 with PKCE `S256`, bilingual zh/en `/authorize`, RFC 7591 DCR, RFC 9728 Protected Resource Metadata, CSRF protection, `Host` DNS-rebinding guard, brute-force lockout, and SHA-256 hashed persistent tokens. Hosts dynamic endpoint groups (`/computer`, `/gui`, and user-defined `/<slug>` profiles with per-group tool sets, safety toggles, read roots, and model pools) alongside isolated external `stdio` and `http` upstreams, `GET /metrics/tokens`, zero-dependency RFC 8291/8292 Web Push (`/ui/sw.js`, `/ui/manifest.webmanifest`, `/api/webpush/*`), caller-attributed completion and approval notifications, out-of-band `/ui/approve`, native Windows tray icon (clicking approval balloons opens the approval page directly), and the 5-tab loopback-protected bilingual `GET /ui` console. |

## Quick Start

### Windows One-Line Install (Prebuilt Release)

```powershell
# Interactive installer: choose Self-Contained (no .NET required) or Framework-Dependent,
# and choose Standard User, Administrator (elevated), or Portable-only mode:
irm https://raw.githubusercontent.com/enginepa/computer-mcp/main/scripts/install.ps1 | iex
```

### Build from Source

```bash
# Build & test (Windows full L1–L4 + net11.0 headless)
dotnet build ComputerMcp.slnx -c Release
dotnet test ComputerMcp.slnx -c Release

# Headless build & test on Linux / macOS
dotnet build src/ComputerMcp/ComputerMcp.csproj -f net11.0 -c Release
dotnet test tests/ComputerMcp.Tests/ComputerMcp.Tests.csproj -f net11.0 -c Release

# Self-contained publish for rooted Android (arm64 bionic, non-single-file)
dotnet publish src/ComputerMcp/ComputerMcp.csproj -f net11.0 -c Release \
  -r linux-bionic-arm64 --self-contained true -p:PublishSingleFile=false -o ./publish/android-arm64

# Build a flashable Magisk / KernelSU / APatch module (experimental)
./packaging/android-module/build-android-module.sh ./publish/android-arm64 ./dist/ComputerMcp-android-module-arm64.zip v1.8.1

# Environment self-probe
dotnet run --project src/ComputerMcp -f net11.0 -- --probe

# Run as stdio MCP server
ComputerMcp --stdio

# Run as single-port unified-auth gateway
ComputerMcp --gateway --config gateway.json
```

> **Android Client Access Note**: On Android, some host apps launch stdio child processes as non-root (for example, UID 2000 `shell`), which cannot directly execute binaries stored under `/data/adb`. Prefer connecting via the HTTP Gateway (`http://127.0.0.1:8090/computer` with OAuth 2.1 or a Bearer token).

See [`gateway.example.json`](gateway.example.json) for a sanitized gateway configuration template supporting `stdio` upstreams such as `extensions/browser-bridge/server/index.mjs` and `http` upstreams. Once running, open `http://127.0.0.1:8090/ui` to configure screenshot defaults, Web Push subscriptions, worker bindings, and copy ready-to-use **Gemini / Claude / Cursor** client snippets.

## License

GPL-3.0-only
