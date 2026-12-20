# ComputerMcp

A unified, native Windows **Model Context Protocol (MCP)** engine built on `.NET 11` (`net11.0-windows10.0.19041.0`), combining high-efficiency coding/CLI primitives (`L1`) with Text-First Windows GUI automation (`L2-L4`) and a single-port multi-path MCP gateway (`--gateway`) in a single executable.

## Key Capabilities

- **L1 — CLI, Files, Search & Worker Dispatch (10 tools)**:
  - Synchronous-first `run_cmd` (`bash` default via Git Bash, `cmd`, `direct`, `pwsh`) with forced UTF-8 and automatic timeout-to-background `jobId` transition (`job_ctl`).
  - Line-numbered multi-encoding `read_file` (`UTF-8` / `UTF-16LE` / `GBK`, negative tail offset, inline image blocks), atomic multi-hunk `edit_file` with optional post-edit `verifyCmd`, `write_file`, `list_dir`, `fs_ops`, native `rg`/`fd` wrappers (`grep_code`, `find_files` with `includeIgnored`), and CLI worker dispatch (`dispatch_worker`).
- **L2–L4 — Text-First Windows GUI Automation (14 tools)**:
  - `get_screen_snapshot`: `UIAutomation` + `WinRT OCR` fusion with short element IDs, `maxOcrElements` cap, UIA bounding-box overlap deduplication, and `diffFromLast` delta mode.
  - `run_steps`: Single-call multi-step GUI batching (1–25 steps) with upfront full pre-validation, fail-fast execution, and optional trailing `get_screen_snapshot`.
  - `click_element`, `type_into_element`, `find_icon` (multi-scale grayscale template matching with dark/light inversion), and region-first 1:1 physical-pixel `take_screenshot` (with `imageAttached`/`imageBytes` metadata) + Win32 `SendInput` fallback (`unicode` / `scancode` / `clipboard`).
- **Engine-Grade Middleware**:
  - Nearest-first, session-deduplicated `WorkspaceRulesInjector` (current project `AGENTS.md` / `GEMINI.md` > ancestor rules > global rules > skills index, with stateless HTTP token-derived session fallback).
  - Deterministic `SafetyGuard` and UTF-8 JSONL `AuditLogger` with secret redaction and 10MB x 5 rotation.
- **Single-Port Unified-Auth Multi-Path MCP Gateway (`--gateway`)**:
  - Built-in OAuth 2.1 + PKCE (`S256`) + RFC 7591 DCR + RFC 9728 Protected Resource Metadata, CSRF protection, brute-force lockout, and SHA-256 hashed persistent tokens.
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

See [`gateway.example.json`](gateway.example.json) for a sanitized gateway configuration template supporting both `stdio` and `http` upstreams.

## License

GPL-3.0-only
