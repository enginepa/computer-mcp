# ComputerMcp

[English](README.md) | **简体中文**

基于 `.NET 11` 构建的统一 Model Context Protocol 运行时。在 Windows（`net11.0-windows10.0.19041.0`）上，它将代码与命令行原语、文本优先的桌面自动化、非 CDP 浏览器扩展桥接与单端口多路由 OAuth 2.1 网关收敛进单个可执行程序；在 Linux、macOS 与已 Root 的 Android（`net11.0` 无头目标）上，同源编译即可运行完整的 `L1` CLI/文件/搜索/派单与统一网关。

## 为什么是 ComputerMcp？

大多数桌面 Agent 方案把本地电脑拆成一堆彼此孤立的无状态封装：一个服务管 Shell，一个管文件，一个管截图，一个管浏览器，外面再套一层反向代理做鉴权。每一层都看不到彼此的状态、安全边界和 Token 开销。

ComputerMcp 把本地工作站收拢为一个单进程托管的 Agent 运行时。执行、桌面感知、规则注入、安全门禁、审计观测与远程路由共享同一个控制面，彼此协同而不互相打架。

### 核心设计

- **逐级升级的交互模型**：优先在 `L1` 用确定性的 CLI 和文件工具完成任务；需要桌面交互时升级到 `L2` 的 `UIAutomation + WinRT OCR` 融合文本快照，以短元素 ID 和差分模式定位；仅在语义树缺失时才退回 `L3–L4` 的局部物理像素截图或灰度模板匹配。
- **统一控制面**：通过本地中英双语 `/ui` 控制台热重载运行时配置，即时生效默认 Shell、安全策略、受保护目录、Worker 会话上限与完成通知，无需重启。开启 `Paused` 急停时，同时阻断 `L1` 与 GUI 的新写入并立即终止在途后台进程树。
- **一致的安全与审计边界**：`SafetyGuard` 统一覆盖文件写入、`run_cmd` 与 `verifyCmd` 钩子，提供命令黑名单、符号链接与 NTFS 联接点真实路径校验以及绑定会话和工作目录的高危确认。所有调用均进入带凭据脱敏和 `10MB x 5` 轮转的 JSONL `AuditLogger` 与实时 Token 监控。
- **服务端接管上下文纪律**：`EnvironmentProbe` 在 `initialize` 阶段直接声明真实系统、Shell 与 CLI 基线；`WorkspaceRulesInjector` 按最近目录优先并去重注入规则，同时为全局规则预留独立预算，避免不可信项目文件挤占全局防线；`WorkerBindingStore` 管理 `agy` 持久化会话绑定并按缓存收益自动轮换。
- **面向人类共用的真实桌面**：GUI 交互默认走无焦点优先路径，优先使用 UIA ControlPattern、后台 `PostMessage` 提交和按窗口离屏采集的 `PrintWindow` 防遮挡抓图，尽量不抢前台焦点与鼠标。物理输入时由穿透式 `EdgeGlowOverlay` 边缘灯提示状态，也可通过 `COMPUTER_MCP_USER_GUARD_MS` 按需开启 `UserInputWatchdog`，在人工操作键鼠时立即让权。

### 安全边界与规划

- **当前定位**：ComputerMcp 提供的是**应用层防误操作与常规越权防护栏**，而非操作系统或容器级强隔离沙箱。高危操作默认走带外 `/ui/approve`（可配 15s 同步短挂起，超时降级为带入参快照的 `jobId` 并在用户批准后由服务端自动后台执行，配套 `job_ctl` 确定性防轮询硬门禁），同时集成 Egress DLP（拦截文件与 Shell 读取私钥正文，精细放行公钥/配置及 `ssh`/`scp`/`rsync -i`、出站脱敏与子进程环境变量清洗）、单管理员 PBKDF2 控制面鉴权与 SQLite WAL 状态库（`computermcp.db`）。
- **后续规划**：个人多设备轻量网关聚合（`v2.0`）、MCP `2026-07-28` `server/discover` 适配，以及实验性 Android Root 原生 L2–L4 后端。版本变更记录见 [`CHANGELOG.md`](CHANGELOG.md)。

## 实测 Token 与耗时基线

| 能力面 / 路径 | 实测基线 | 对比与说明 |
| :--- | :---: | :--- |
| **`tools/list`（Windows L1–L4，25 工具）** | **4,959 tokens** | 较精简前 14,307 tokens 下降 65%（仅占 200k 上下文的 2.48%）。 |
| **`tools/list`（无头 `net11.0`，10 个 L1 工具）** | **1,619 tokens** | 已在 Linux / macOS / Android Root `linux-bionic-arm64` `--probe` 实测。 |
| **L2 `get_screen_snapshot`（UIA + OCR 文本）** | **0 图像 tokens** | 短元素 ID + `diffFromLast` 增量差分，避免反复传全屏截图。 |
| **L1 `run_cmd` / 审批短挂起** | **15s 同步 → 自动后台** | 短指令同轮返回；长任务或超时审批自动降级为 `jobId`，不撞 20s 网关超时。 |

## 核心能力

| 层级 | 工具数 | 能力概览 |
| :--- | :---: | :--- |
| **L1 · CLI、文件与派单** | 10 + 2 | 同步优先 `run_cmd`，默认 UTF-8 Git Bash、超时自动转后台并由 `job_ctl` 交互管理；支持多编码与 >4 MB / 64 位 >2 GB 流式读取及 NTFS 共享重试的 `read_file`；支持多块替换、失配 15 行上下文提示与落盘前 `verifyCmd` 校验的原子 `edit_file`；`write_file`、`list_dir`、`fs_ops`；原生 `rg`/`fd` 封装 `grep_code` 批量 `patterns[]` 与 `find_files` `includeIgnored`；多通道 `dispatch_worker` 及网关桥接 `upstream_tools`、`upstream_call`。 |
| **L2–L4 · Windows GUI** | 15 | 融合 `UIAutomation + WinRT OCR`、包围盒去重、`rootWebAreaOnly` 与 `diffFromLast` 增量模式的 `get_screen_snapshot`；支持 1–25 步批量预校验执行与 `wait_for_ui` 的 `run_steps`；默认无焦点优先的 `click_element` 与 `type_into_element`；多尺度灰度模板匹配 `find_icon`；支持按窗口防遮挡 `PrintWindow` 与局部 1:1 物理像素裁剪的 `take_screenshot` 并附带 `captureSource` 与体积元数据；`list_windows`、`focus_window`、`annotate_screen` 及 Win32 `SendInput` 兜底。 |
| **非 CDP 浏览器桥接** | 扩展 | 位于 `extensions/browser-bridge/server/index.mjs` 的 Manifest V3 扩展与本地 stdio MCP 服务，零 CDP 与 `chrome.debugger` 依赖，支持本地 Token 鉴权、AI 标签组隔离、可选只读模式、重复列表聚类、反蜜罐过滤与 DOM 差分。 |
| **单端口统一网关** | `--gateway` | 内置 OAuth 2.1、PKCE `S256`、RFC 7591 DCR、RFC 9728 受保护资源元数据、CSRF 防护、`Host` DNS 重绑定守卫、暴力破解锁定与 SHA-256 持久化令牌。同端口暴露动态端点分组（`/computer`、`/gui` 与自定义 `/<slug>`，支持按分组控制工具子集、安全护栏开关与可用模型池）及隔离的外部 `stdio`/`http` 上游路由、Token 统计 `GET /metrics/tokens`、带调用方来源归属的完成与审批通知、Windows 原生托盘图标与本地 5 页签中英双语控制面板 `GET /ui`。 |

## 快速开始

### Windows 一键安装（预编译便携包）

```powershell
# 交互式安装：支持选择内置运行时（免装 .NET）或不内置运行时，
# 并可选择普通用户权限、管理员权限（可操作提权窗口）或纯便携解压模式：
irm https://raw.githubusercontent.com/enginepa/computer-mcp/main/scripts/install.ps1 | iex
```

### 从源码构建

```bash
# 构建与测试（Windows 全功能 L1–L4 + net11.0 无头）
dotnet build ComputerMcp.slnx -c Release
dotnet test ComputerMcp.slnx -c Release

# Linux / macOS 无头构建与测试
dotnet build src/ComputerMcp/ComputerMcp.csproj -f net11.0 -c Release
dotnet test tests/ComputerMcp.Tests/ComputerMcp.Tests.csproj -f net11.0 -c Release

# Android Root（arm64 bionic）自包含目录发布
dotnet publish src/ComputerMcp/ComputerMcp.csproj -f net11.0 -c Release \
  -r linux-bionic-arm64 --self-contained true -p:PublishSingleFile=false -o ./publish/android-arm64

# 环境自检
dotnet run --project src/ComputerMcp -f net11.0 -- --probe

# 以 stdio MCP Server 模式运行
ComputerMcp --stdio

# 以单端口统一鉴权网关模式运行
ComputerMcp --gateway --config gateway.json
```

网关配置模板请参考 [`gateway.example.json`](gateway.example.json)，内含 `extensions/browser-bridge/server/index.mjs` 等 `stdio` 与 `http` 上游示例。启动后访问 `http://127.0.0.1:8090/ui` 可一键复制 **Gemini / Claude / Cursor** 客户端接入配置。

## 许可证

GPL-3.0-only
