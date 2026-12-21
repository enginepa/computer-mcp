# ComputerMcp

[English](README.md) | **简体中文**

基于 `.NET 11`（`net11.0-windows10.0.19041.0`）构建的原生 Windows 统一 **Model Context Protocol (MCP)** 运行时：将高频 CLI/代码原语（`L1`）、文本优先的 Windows 桌面自动化（`L2-L4`）、非 CDP 浏览器扩展桥接与单端口多路由 MCP 网关（`--gateway`）收敛为单个可执行程序。

## 为什么是 ComputerMcp？

大多数 Agent 桌面方案把本地电脑拆成一堆彼此孤立的无状态封装：一个 Server 管 Shell，一个管文件，一个管截图，一个管浏览器，外面再套一层反向代理或鉴权转发。每一层都看不到彼此的状态、安全边界和 Token 开销。

**ComputerMcp 的出发点不同：它把本地电脑视为一个由单进程托管的 Agent 运行时。** 执行、桌面感知、上下文注入、安全门禁、审计观测与远程路由共享同一个进程和状态模型，从架构层面协同而不是互相打架。

### 核心差异点

- **成本递增的交互层级（CLI 优先、语义次之、像素兜底）**
  不靠反复全屏截图硬扛 Windows 桌面（延迟高、坐标脆弱、视觉 Token 消耗大），而是建立清晰的逐级升级路径：Agent 优先使用确定性的 CLI 与文件原语（`L1`）；遇到桌面交互时升级为融合 `UIAutomation + WinRT OCR` 的短 ID 语义文本快照与差分模式（`L2`）；仅当语义树缺失时才退回局部物理像素截图（`L3`）或灰度模板匹配。
- **贯穿 CLI、GUI、后台任务、Worker 与网关的单一控制面**
  所有能力运行在同一宿主内，状态天然打通：
  - **统一热重载配置**：单一 `RuntimeSettings`（通过本地 `/ui` 控制台实时管理）同时控制默认 Shell、安全开关、受保护目录、Worker 会话绑定上限与出站通知渠道，无需重启。
  - **完整的生命周期与真急停**：长耗时命令与外派编码 Worker（`run_cmd`、`dispatch_worker`）采用短同步等待 + 超时自动转后台（`job_ctl`），完成后由内置 `JobNotifier` 自动多渠道通知；开启 `Paused` 急停时，不仅阻断 `L1` 与 GUI 的新写入请求，还会立即终止在途后台进程树（`ProcessJobManager.KillAllActive`）。
  - **一致的安全与审计边界**：`SafetyGuard`（命令黑名单、支持符号链接/NTFS 联接点解析的路径保护、绑定 `sessionId` 与 `cwd` 的高危确认）统一覆盖文件写入、`edit_file(verifyCmd)`、`run_cmd` 与 `dispatch_worker(verifyCmd)`。每次调用统一进入带凭据脱敏的 JSONL `AuditLogger` 与实时 `TokenMetricsCollector`。
  - **网关作为统一能力枢纽**：外部 `stdio` 与 `http` MCP 服务（含非 CDP `browser-bridge`）挂载在同一 OAuth 2.1 网关下，可直接经由 `/computer` 的 `upstream_tools` / `upstream_call` 桥接调用，免去多套鉴权代理与客户端配置膨胀。
- **服务端接管上下文与 Token 纪律**
  传统工具链里，模型需要反复消耗轮次去探查本机环境、重读项目规范或吞吐未裁剪输出。ComputerMcp 把这部分工作收归运行时：`EnvironmentProbe` 在 `initialize` 阶段自动声明真实 OS/Shell/CLI 基线；`WorkspaceRulesInjector` 按“最近目录优先 + 会话去重”注入工作区规则，并为全局 `GEMINI.md` 预留独立预算，防止不可信项目规则挤占全局防线；`edit_file` 按文件路径加锁串行化写入并在落盘前校验 `verifyCmd`；`dispatch_worker` 通过 `WorkerBindingStore` 管理 `agy` 持久化会话绑定，按缓存收益自动轮换过期对话。
- **面向人类共用的真实桌面**
  自动化工具运行在开发者日常使用的电脑上，必须“让权”而不是抢控制权。`UserInputWatchdog` 检测到人工键鼠输入时立即中止自动化（`ERR_USER_CONTROL`）；穿透式 `EdgeGlowOverlay` 用边缘呼吸灯提示自动化正在运行，不拦截任何鼠标点击。

### 已实现能力与明确边界

- **当前已实现（`v1.3.1`）**：统一 `L1–L4` Windows 运行时、单端口 OAuth 2.1 多路由网关、`SafetyGuard`（含重解析点路径校验与 `verifyCmd` 落盘前门禁）、按文件加锁编辑、`ProcessJobManager` 急停终止、`agy` 缓存感知会话绑定、`WorkspaceRulesInjector` 全局预算保护、多渠道 `JobNotifier`（`toast` / `mcp` / `webhook` / `http`）、脱敏 `AuditLogger`、实时 Token 监控、内置中英双语 `/ui` 控制台及非 CDP `browser-bridge`。
- **明确边界与后续规划**：ComputerMcp 提供的是**应用层防误操作与常规越权防护栏**，而非 OS/容器级强隔离沙箱。当前高危命令确认采用绑定会话与工作目录的带内 `confirmToken`；**带外 `/ui` 交互式人工审批**、**控制面与数据面鉴权拆分**以及面向本地 CLI 的**多 Profile 路由**（如纯桌面 `/gui` 子集）规划在后续小版本中推进。

## 核心能力

- **L1 — CLI、文件、搜索与 Worker 派单（10 个工具）**：
  - 同步优先 `run_cmd`（默认 Git Bash，支持 `cmd` / `direct` / `pwsh`），强制 UTF-8、超时自动转后台 `jobId` 并由 `job_ctl` 交互控制（`list` / `status` / `read_output` / `send_input` / `kill`）。
  - 多编码行号读取 `read_file`（`UTF-8` / `UTF-16LE` / `GBK`、负偏移读尾部、图像内联块）、原子多块替换 `edit_file`（支持可选 `verifyCmd`）、`write_file`、`list_dir`、`fs_ops`、原生 `rg`/`fd` 封装（`grep_code`、`find_files`）与多通道 CLI Worker 派单 `dispatch_worker`。
- **L2–L4 — 文本优先的 Windows GUI 自动化（14 个工具）**：
  - `get_screen_snapshot`：`UIAutomation` + `WinRT OCR` 融合，短元素 ID、`maxOcrElements` 上限、UIA 包围盒去重、`rootWebAreaOnly` 浏览器锚定与 `diffFromLast` 增量模式。
  - `run_steps` 与 `wait_for_ui`：单次批量执行 1–25 步 GUI 操作，执行前全量预校验、遇错即停、可选附带尾部差分快照。
  - `click_element`、`type_into_element`、`find_icon`（多尺度灰度模板匹配，支持深浅色反转）、局部优先 1:1 物理像素 `take_screenshot` 与 Win32 `SendInput` 兜底（`unicode` / `scancode` / `clipboard`）。
  - `UserInputWatchdog` 人工让权守卫与 `EdgeGlowOverlay` 边缘视觉反馈。
- **非 CDP 浏览器桥接（`extensions/browser-bridge`）**：
  - Manifest V3 扩展 + 本地 stdio MCP Server（`server/index.mjs`），零 `chrome.debugger` / CDP 依赖，支持本地 Token 鉴权、AI 标签组隔离、可选只读模式、重复列表聚类、反蜜罐过滤与 DOM 差分。
- **单端口统一鉴权多路由 MCP 网关（`--gateway`）**：
  - 内置 OAuth 2.1 + PKCE（`S256`）+ RFC 7591 DCR + RFC 9728 受保护资源元数据、CSRF 防护、`Host` DNS 重绑定守卫、暴力破解锁定与 SHA-256 持久化令牌存储。
  - 同端口暴露进程内 `/computer` 与隔离的外部 `stdio` / `http` 上游路由，内置 `upstream_tools` / `upstream_call` 统一桥接、Token 监控（`GET /metrics/tokens`）、多通道任务完成通知（`POST /api/notify`）、Windows 原生托盘图标（`NotifyIcon`）与本地控制面板（`GET /ui`）。

## 快速开始

```bash
# 构建与测试
dotnet build ComputerMcp.slnx -c Release
dotnet test ComputerMcp.slnx -c Release

# 环境自检
dotnet run --project src/ComputerMcp -- --probe

# 以 stdio MCP Server 模式运行
ComputerMcp.exe --stdio

# 以单端口统一鉴权网关模式运行
ComputerMcp.exe --gateway --config gateway.json
```

网关配置模板请参考 [`gateway.example.json`](gateway.example.json)（支持 `stdio` 与 `http` 上游，含 `extensions/browser-bridge/server/index.mjs` 示例）。

## 许可证

GPL-3.0-only
