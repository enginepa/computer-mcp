# ComputerMcp

**English** | [简体中文](README.zh-CN.md)

A unified, native Windows **Model Context Protocol (MCP)** runtime built on `.NET 11` (`net11.0-windows10.0.19041.0`), combining high-efficiency coding/CLI primitives (`L1`), Text-First Windows GUI automation (`L2-L4`), a non-CDP browser bridge extension, and a single-port multi-path MCP gateway (`--gateway`) in a single executable.

## Why ComputerMcp?

Most agent setups treat a local computer as a loose collection of stateless wrappers: one server for shell commands, another for files, another for screenshots, another for browser control, and a separate proxy for remote auth. Each layer is blind to the others' state, safety boundaries, and token cost.

**ComputerMcp takes a different approach: it treats the local machine as a single managed runtime for an agent.** One process owns execution, desktop perception, context injection, safety enforcement, observability, and remote routing—so these capabilities coordinate rather than collide.

### What Makes It Different

- **Escalating Interaction Model (CLI First, Semantics Second, Pixels Last)**
  Instead of driving Windows through repeated full-screen screenshots—which are slow, coordinate-brittle, and expensive in vision tokens—the runtime enforces a tiered cost hierarchy. Agents start with deterministic CLI and file primitives (`L1`), step up to fused `UIAutomation + WinRT OCR` text snapshots with short element IDs and delta diffs (`L2`), and drop to cropped physical-pixel screenshots (`L3`) or template matching only when semantic trees are absent.
- **One Control Plane Across CLI, GUI, Background Jobs, Workers, and Gateway**
  Because every layer runs inside the same host, operational state is shared rather than fragmented:
  - **Unified runtime controls**: A single hot-reloaded `RuntimeSettings` store (managed via the local `/ui` panel) governs default shell, safety rules, protected directories, worker session limits, and notification channels without restarts.
  - **Real kill-switch & lifecycle continuity**: Long-running commands and delegated coding workers (`run_cmd`, `dispatch_worker`) wait briefly synchronously and transition automatically into tracked background jobs (`job_ctl`) with multi-channel completion notifications (`JobNotifier`). Enabling `Paused` blocks new mutations across both `L1` and GUI **and** immediately terminates active background process trees (`ProcessJobManager.KillAllActive`).
  - **Consistent safety & audit boundaries**: `SafetyGuard` (command blocklist, symlink/junction-aware path protection, and session/cwd-scoped high-risk confirmation) applies uniformly across file writes, `edit_file(verifyCmd)`, `run_cmd`, and `dispatch_worker(verifyCmd)`. Every tool call flows through one secret-redacting JSONL `AuditLogger` and live `TokenMetricsCollector`.
  - **Gateway as a unified capability hub**: External `stdio` and `http` MCP servers (including the non-CDP `browser-bridge`) sit behind the same OAuth 2.1 gateway and can be bridged directly through `/computer` (`upstream_tools` / `upstream_call`), avoiding duplicated auth proxies and client sprawl.
- **Server-Owned Context & Token Discipline**
  Traditional toolchains force the model to burn turns rediscovering the host environment, re-reading project rules, or parsing unfiltered output. ComputerMcp shifts that work to the runtime: `EnvironmentProbe` advertises the real OS/shell/CLI baseline at `initialize`, `WorkspaceRulesInjector` injects nearest-first, session-deduplicated workspace rules (with a reserved budget so untrusted project files cannot starve global rules), `edit_file` serializes per-file concurrent writes and validates `verifyCmd` before mutating disk, and `dispatch_worker` manages cache-aware persistent `agy` conversation bindings (`WorkerBindingStore`) to rotate stale sessions automatically.
- **Designed for a Shared Human Desktop**
  Automating a developer's active workstation requires yielding to the human, not fighting them. `UserInputWatchdog` immediately aborts GUI automation (`ERR_USER_CONTROL`) when physical mouse or keyboard input is detected, while the click-through `EdgeGlowOverlay` makes active desktop control visible without intercepting clicks.

### Implemented Today vs. Planned Boundaries

- **Implemented (`v1.3.1`)**: Unified `L1–L4` Windows runtime, single-port OAuth 2.1 multi-route gateway, `SafetyGuard` (with symlink/junction resolution and pre-mutation `verifyCmd` checks), per-file write locking, `ProcessJobManager` with pause-kill, cache-aware `agy` worker bindings, `WorkspaceRulesInjector` with global budget reservation, multi-channel `JobNotifier` (`toast` / `mcp` / `webhook` / `http`), redacted `AuditLogger`, live token telemetry, embedded `/ui` console, and non-CDP `browser-bridge`.
- **Explicit Boundaries & Planned**: ComputerMcp provides **application-layer guardrails** against accidental damage and common misuse—it is not an OS/container isolation sandbox. High-risk command confirmation currently relies on a session/cwd-scoped in-band `confirmToken`; **out-of-band `/ui` interactive approval**, stricter **control-plane vs. data-plane auth separation**, and **multi-profile routing** (e.g., exposing a GUI-only `/gui` subset for local coding CLIs) are planned for upcoming minor releases.

## Key Capabilities

- **L1 — CLI, Files, Search & Worker Dispatch (10 tools)**:
  - Synchronous-first `run_cmd` (`bash` default via Git Bash, `cmd`, `direct`, `pwsh`) with forced UTF-8, automatic timeout-to-background `jobId` transition, and interactive `job_ctl` (`list`, `status`, `read_output`, `send_input`, `kill`).
  - Line-numbered multi-encoding `read_file` (`UTF-8` / `UTF-16LE` / `GBK`, negative tail offset, inline image blocks), atomic multi-hunk `edit_file` with optional post-edit `verifyCmd`, `write_file`, `list_dir`, `fs_ops`, native `rg`/`fd` wrappers (`grep_code`, `find_files` with `includeIgnored`), and CLI worker dispatch (`dispatch_worker`).
- **L2–L4 — Text-First Windows GUI Automation (14 tools)**:
  - `get_screen_snapshot`: `UIAutomation` + `WinRT OCR` fusion with short element IDs, `maxOcrElements` cap, UIA bounding-box overlap deduplication, `rootWebAreaOnly` browser-document anchoring, and `diffFromLast` delta mode.
  - `run_steps` & `wait_for_ui`: Single-call multi-step GUI batching (1–25 steps, including event-driven `wait_for_ui`) with upfront full pre-validation, fail-fast execution, and optional trailing `get_screen_snapshot`.
  - `click_element`, `type_into_element`, `find_icon` (multi-scale grayscale template matching with dark/light inversion), and region-first 1:1 physical-pixel `take_screenshot` (with `imageAttached`/`imageBytes` metadata) + Win32 `SendInput` fallback (`unicode` / `scancode` / `clipboard`).
  - **Human-Friendly Safety & Visual Feedback**: `UserInputWatchdog` yields control (`ERR_USER_CONTROL`) when physical mouse/keyboard input is active (`COMPUTER_MCP_USER_GUARD_MS`), paired with a click-through Windows DWM accent-color ambient edge-glow overlay (`COMPUTER_MCP_EDGE_GLOW`).
- **Non-CDP Browser Bridge (`extensions/browser-bridge`)**:
  - Manifest V3 browser extension + local stdio MCP server (`server/index.mjs`) with zero `chrome.debugger` / CDP usage, localhost token authentication, AI tab-group isolation, optional read-only mode, repeated list clustering, anti-honeypot filtering, and DOM diffing.
- **Engine-Grade Middleware**:
  - Nearest-first, session-deduplicated `WorkspaceRulesInjector` (current project `AGENTS.md` / `GEMINI.md` > ancestor rules > global rules > skills index, with stateless HTTP token-derived session fallback).
  - Deterministic `SafetyGuard` and UTF-8 JSONL `AuditLogger` with secret redaction and 10MB x 5 rotation.
- **Single-Port Unified-Auth Multi-Path MCP Gateway (`--gateway`)**:
  - Built-in OAuth 2.1 + PKCE (`S256`) + RFC 7591 DCR + RFC 9728 Protected Resource Metadata, CSRF protection, `Host` header DNS-rebinding guard, brute-force lockout, and SHA-256 hashed persistent tokens.
  - Exposes in-process `/computer` alongside isolated external `stdio` or `http` (Streamable HTTP / SSE) upstream routes, plus unified `/computer` bridge tools (`upstream_tools`, `upstream_call`), token telemetry (`GET /metrics/tokens`), built-in background-job completion notifier (`POST /api/notify`), native Windows system tray (`NotifyIcon`), and an embedded loopback-protected control panel (`GET /ui`).

## Quick Start

```bash
# Build & test
dotnet build ComputerMcp.slnx -c Release
dotnet test ComputerMcp.slnx -c Release

# Environment self-probe
dotnet run --project src/ComputerMcp -- --probe

# Run as stdio MCP server
ComputerMcp.exe --stdio

# Run as single-port unified-auth gateway
ComputerMcp.exe --gateway --config gateway.json
```

See [`gateway.example.json`](gateway.example.json) for a sanitized gateway configuration template supporting `stdio` (including `extensions/browser-bridge/server/index.mjs`) and `http` upstreams.

## License

GPL-3.0-only
