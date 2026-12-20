# ComputerMcp

A unified, native Windows **Model Context Protocol (MCP)** engine built on `.NET 11` (`net11.0-windows10.0.19041.0`), combining high-efficiency coding/CLI primitives (`L1`) with Text-First Windows GUI automation (`L2-L4`) in a single executable.

## Key Capabilities

- **L1 — CLI, Files, Search & Worker Dispatch**: Synchronous-first command execution (`bash`, `cmd`, `direct`, `pwsh`) with automatic timeout-to-background job transition, line-numbered multi-encoding file reading (`UTF-8` / `UTF-16LE` / `GBK`), multi-hunk editing with optional post-edit verification, native `rg`/`fd` search wrappers, and automated CLI worker dispatch.
- **L2–L4 — Windows Desktop Automation**: Text-First `UIAutomation` + `WinRT OCR` screen snapshots with short element IDs, multi-scale grayscale icon template matching, and region-first 1:1 physical-pixel screenshot & Win32 `SendInput` fallback.
- **Engine-Grade Middleware**: Session-deduplicated workspace rule injection (`GEMINI.md` / `AGENTS.md` / skills index), deterministic Safety Guard, and UTF-8 JSONL audit logging with secret redaction and rotation.
- **Dual Mode**: Runs as a standard `--stdio` MCP server, `--probe` environment diagnostic CLI, or `--gateway` single-port unified-auth multi-path Streamable HTTP MCP gateway (OAuth 2.1 + PKCE `S256` + DCR + RFC 9728).

## Build & Test

```bash
dotnet build ComputerMcp.slnx -c Release
dotnet test ComputerMcp.slnx -c Release
dotnet run --project src/ComputerMcp -- --probe
```

## License

GPL-3.0-only
