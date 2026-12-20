# Changelog

All notable changes to `ComputerMcp` are documented in this file.

## [0.1.0] - 2026-12-21

### Added
- Initial `.NET 11` (`net11.0-windows10.0.19041.0`) repository skeleton and pre-commit guardrails.
- **L1 CLI, File, Search & Worker Engine** (10 tools): `run_cmd` (Git Bash / CMD / Direct / PowerShell, UTF-8 enforced, 25s timeout-to-background transition), `job_ctl`, `read_file` (line numbers, UTF-16LE/UTF-8/ANSI auto-detection, image support), `write_file`, `edit_file` (atomic multi-hunk + optional `verifyCmd`), `list_dir`, `grep_code` (`rg` + fallback), `find_files` (`fd` + fallback), `fs_ops`, and `dispatch_worker` (3-pool fallback + Git scope audit).
- **L2–L4 Windows GUI Engine** (13 tools): Migrated Text-First `UIAutomation` + `WinRT OCR` snapshot, icon template matching, and region-first 1:1 screenshot & `SendInput` modules, pruning redundant legacy tools.
- **Deterministic Middleware**: Session-deduplicated `WorkspaceRulesInjector`, `SafetyGuard`, and PulseDesk-compatible UTF-8 JSONL `AuditLogger` with redaction and 10MB x 5 rotation.
- `--probe` diagnostic CLI and automated xUnit test suite (`10` tests covering L1/middleware/protocol).
