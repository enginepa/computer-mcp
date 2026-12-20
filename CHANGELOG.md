# Changelog

All notable changes to `ComputerMcp` are documented in this file.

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
