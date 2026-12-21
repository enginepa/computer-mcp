# ComputerMcp

A unified, native Windows **Model Context Protocol (MCP)** engine built on `.NET 11` (`net11.0-windows10.0.19041.0`), combining high-efficiency coding/CLI primitives (`L1`), Text-First Windows GUI automation (`L2-L4`), a non-CDP browser bridge extension, and a single-port multi-path MCP gateway (`--gateway`) in a single executable.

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
- **Engine-Grade Middleware & Runtime Console**:
  - Nearest-first, session-deduplicated `WorkspaceRulesInjector` (current project `AGENTS.md` / `GEMINI.md` > ancestor rules > global rules > skills index, with stateless HTTP token-derived session fallback).
  - Compact MCP tool schemas (~4.9k tokens total across all 27 tools) with standard MCP `annotations` and `did-you-mean` hints, plus 3-tier `EnvironmentProbe`, MCP token telemetry (`TokenMetricsCollector`), hot-configurable `RuntimeSettings`, embedded `/ui` console, and Windows system tray host (`TrayIconHost`).
  - Deterministic `SafetyGuard` (with High-IL hardening & confirmation gating) and UTF-8 JSONL `AuditLogger` with secret redaction and 10MB x 5 rotation.
- **Single-Port Unified-Auth Multi-Path MCP Gateway (`--gateway`)**:
  - Built-in OAuth 2.1 + PKCE (`S256`) + RFC 7591 DCR + RFC 9728 Protected Resource Metadata, CSRF protection, `Host` header DNS-rebinding guard, brute-force lockout, and SHA-256 hashed persistent tokens.
  - Exposes in-process `/computer` alongside isolated external `stdio` or `http` (Streamable HTTP / SSE) upstream routes, plus unified `/computer` bridge tools (`upstream_tools`, `upstream_call`) for single-endpoint MCP clients.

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
