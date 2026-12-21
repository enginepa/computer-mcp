# Changelog

All notable changes to `ComputerMcp` are documented in this file.

## [1.2.0] - 2026-12-21

### Added
- **3-Tier Environment Self-Probe (`EnvironmentProbe`)**: Automatically probes installed shells, runtimes, CLI tools, and system capabilities (`--probe` and gateway `/health`) with structured environment diagnostics.
- **Runtime Settings & Embedded `/ui` Console (`RuntimeSettings`, `SettingsUiPage`)**: Added hot-configurable runtime settings persisted to `data/runtime-settings.json` and a built-in authenticated web console at `/ui` for inspecting gateway status, token telemetry, and runtime knobs.
- **Windows System Tray Host (`TrayIconHost`)**: Added a native WinForms `NotifyIcon` tray controller in `--gateway` mode with quick links to `/ui`, live status tooltip, and clean shutdown.
- **High-IL Hardening, Skydive L0/EMA Tree & `CoachOverlay`**: Added High-IL privilege hardening, Skydive L0/EMA UIA tree scoring, MCP token telemetry (`TokenMetricsCollector`), interactive `CoachOverlay` annotations, and confirmation gating for destructive actions.
- **MCP Tool Annotations & `did-you-mean` Hints**: Added standard MCP `annotations` (`readOnlyHint`, `destructiveHint`, `idempotentHint`, `openWorldHint`) across tools, `list_windows` filtering, `get_screen_snapshot` `cacheMode`/`diffMode`/`structuredContent`, and typo-tolerant `did-you-mean` tool name suggestions.

### Changed
- **MCP Schema Slimming (-65.6% Token Footprint)**: Compacted tool descriptions and JSON schemas across all 27 tools from ~14,307 estimated tokens down to ~4,916 tokens (2.46% of a 200k context window) without dropping capability coverage.

### Fixed
- **Background Process EOF Race (`ProcessJobManager`)**: Fixed stdout/stderr asynchronous drain race condition where trailing output lines could be lost when short-lived child processes exited immediately.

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
