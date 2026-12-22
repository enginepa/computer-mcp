# ComputerMcp Project Rules

## Architecture & Scope
- Single `.NET 11` (`net11.0-windows10.0.19041.0`) executable providing a unified four-tier Windows Computer MCP (`L1` CLI/file/search/worker + `L2-L4` UIA/OCR/icon/vision GUI) and a single-port multi-path MCP gateway (`--gateway`).
- Never hardcode machine-specific absolute paths (such as user profile paths or local drive paths) or secrets in tracked source files or documentation; resolve paths via environment variables, configuration files, or `PATH`.
- In `--stdio` mode, `stdout` is strictly reserved for JSON-RPC 2.0 messages. All diagnostics and logs must go to `stderr` or the configured UTF-8 JSONL audit file.

## Build & Verification
- Build: `dotnet build ComputerMcp.slnx -c Release`
- Test: `dotnet test ComputerMcp.slnx -c Release`
- Self-probe: `dotnet run --project src/ComputerMcp -- --probe`

## Engineering Baselines
- Structured JSONL audit logging must emit paired `start` and terminal (`done`/`error`) events with redaction, truncation, and log rotation (10MB x 5).
- Long-running commands default to synchronous short-wait (`run_cmd`: `15000ms`, `dispatch_worker`: `12000ms`, with optional `background: true`) and automatically transition to background `jobId` on timeout rather than failing or blocking indefinitely.
- Never commit `.local/`, `.env`, secrets, or runtime logs.
