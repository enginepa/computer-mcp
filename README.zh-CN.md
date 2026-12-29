# ComputerMcp

[English](README.md) | 简体中文

基于 .NET 11 的统一 Model Context Protocol (MCP) 服务端与单端口 OAuth 2.1 网关，提供本地 CLI/文件操作、桌面 GUI 自动化、CLI Worker 派单以及非 CDP 浏览器桥接。

当前版本：`1.8.1` · 运行时：`.NET 11` · 许可证：`GPL-3.0-only`

---

## 平台能力矩阵

| 平台 | 目标框架 / 后端 | 内置工具数（无上游 / 挂载上游） | 状态与能力 |
| :--- | :--- | :---: | :--- |
| Windows 10/11 (x64) | `net11.0-windows10.0.19041.0` (`windows-uia-ocr`) | 25 / 27 | **正式支持**。完整 L1（命令/文件/搜索/Worker）+ L2–L4 GUI（UI Automation、WinRT OCR、灰度图标匹配、`PrintWindow` 离屏截屏、`SendInput`、DWM 边缘呼吸灯、点击穿透引导浮层、系统托盘、StrategyCache v2）+ 单端口 OAuth 2.1 网关与 `/ui` 控制台。 |
| Linux / macOS | `net11.0` (`headless-null`) | 10 / 12 | **正式支持（无头模式）**。完整 L1 工具 + 单端口 OAuth 2.1 网关与 `/ui` 控制台。`tools/list` 不暴露 GUI 工具，直接调用返回 JSON-RPC `-32000`；Windows 专属的 StrategyCache 与图标库 API 返回 `501` 或 `available: false`。 |
| Android Root (arm64-v8a) | `net11.0` (`linux-bionic-arm64`, `android-root-gui`) | 22 / 24 | **实验性（Root 模块）**。Magisk / KernelSU / APatch 模块（`packaging/android-module/`），新增 12 个基于 `uiautomator` / `screencap` / `input` / `wm` / `dumpsys` / `am` / `cmd clipboard` 的 Android GUI 工具。采用纯托管 FIPS 180-4 SHA-256（`SafeSha256`）并在运行时绑定 `/system/lib64/libsqlite.so`（`BionicSqliteResolver`）。`take_screenshot` 当前仅返回 PNG。 |
| 浏览器桥接（Chrome / Edge） | `extensions/browser-bridge/`（Node.js ESM + MV3） | 15（挂载于 `/browser` 或独立 STDIO） | **可选扩展**。零第三方依赖本地 WebSocket 桥接（`127.0.0.1:18923`），不依赖 `chrome.debugger` / CDP。 |

---

## 实测 Schema 开销

以下数据通过 `dotnet run --project src/ComputerMcp -f <tfm> -- --probe` 在 `.NET 11.0.1` 上实测得到（未挂载外部上游）：

| 构建目标 | 工具数 | `tools/list` 体积 | 估算 Token 占用 | 占 200k 上下文比例 |
| :--- | :---: | :---: | :---: | :---: |
| `net11.0-windows10.0.19041.0`（Windows 全功能） | 25 | 14,633 字节 | 5,192 | 2.60% |
| `net11.0`（跨平台无头 L1） | 10 | 4,592 字节 | 1,615 | 0.81% |

Windows 全功能构建中体积排名前 8 的工具：`run_steps`（717 tok）、`get_screen_snapshot`（352 tok）、`take_screenshot`（317 tok）、`wait_for_ui`（285 tok）、`find_icon`（273 tok）、`annotate_screen`（271 tok）、`dispatch_worker`（253 tok）、`edit_file`（246 tok）。

网关模式下若启用外部上游路由，会额外暴露 2 个上游桥接工具（`upstream_tools`、`upstream_call`）。通过动态端点分组（如默认 `/gui` 或自定义 `/<code>`），可按客户端需求只开放必要模块与工具。

---

## 快速开始

### 1. Windows 一键安装（网关模式）

```powershell
irm https://raw.githubusercontent.com/enginepa/computer-mcp/main/scripts/install.ps1 | iex
```

`scripts/install.ps1` 会从 GitHub Releases 下载发行包并校验 `SHA256SUMS.txt`，升级时保留已有 `gateway.json` 与 `data/`，自动生成 `.env.local`、`start-gateway.ps1`、`start-gateway.vbs`，并按选项注册开机计划任务 `ComputerMcpGateway`。

静默安装示例：

```powershell
.\scripts\install.ps1 `
  -PackageType self-contained `
  -Privilege user `
  -InstallDir "$env:LOCALAPPDATA\ComputerMcp" `
  -Port 8090 `
  -Unattended
```

- `-PackageType`：`self-contained`（内置 .NET 11 运行时，默认）或 `framework-dependent`（需预装 .NET 11 Desktop Runtime + ASP.NET Core 11 Runtime，或 .NET 11 SDK）。
- `-Privilege`：`user`（普通用户自启任务，默认）、`admin`（经 UAC 注册高权限 `Highest` 任务，可控制管理员/UAC 窗口）或 `portable`（纯便携解压，不建任务）。

### 2. 从源码构建与运行

需要安装 **.NET 11 SDK**。

```bash
# 构建全部目标（Windows 下同时构建 net11.0-windows10.0.19041.0 与 net11.0）
dotnet build ComputerMcp.slnx -c Release

# 仅构建跨平台无头目标（Linux / macOS / CI）
dotnet build src/ComputerMcp/ComputerMcp.csproj -f net11.0 -c Release

# 运行自动化测试（Windows）
dotnet test ComputerMcp.slnx -c Release

# 运行环境自检与 Schema Token 统计
dotnet run --project src/ComputerMcp -f net11.0 -- --probe
```

### 3. 运行模式

**STDIO MCP 模式（供本地 MCP 客户端直接拉起）**

```bash
ComputerMcp
```

`stdout` 严格保留给 JSON-RPC 2.0 消息，所有诊断日志输出至 `stderr` 或 `COMPUTER_MCP_AUDIT_LOG`。STDIO 与 `--probe` 模式不会创建托盘图标。

**单端口 OAuth 2.1 网关模式（供远程及本地 HTTP 客户端接入）**

复制 `gateway.example.json` 为 `gateway.json`，配置 `COMPUTER_MCP_GATEWAY_PASSWORD`（或 `COMPUTER_MCP_STATIC_TOKEN`）后启动：

```bash
export COMPUTER_MCP_GATEWAY_PASSWORD="replace-with-strong-password"
ComputerMcp --gateway --config gateway.json
```

Windows 下传 `--no-tray`（或设 `COMPUTER_MCP_NO_TRAY=1`）可关闭系统托盘。

浏览器打开 `http://127.0.0.1:8090/ui` 进入内置控制台，包含概览（含 Gemini / Claude / Cursor 快速连接配置）、分组、模型、决策表与图标库、日志、后台任务/派生进程与审批队列、运行态设置。

### 4. Android Root 模块打包（实验性）

先以 `linux-bionic-arm64` 自包含模式发布 `src/ComputerMcp/ComputerMcp.csproj`，再执行打包脚本生成 Magisk / KernelSU / APatch 可刷入 ZIP：

```bash
./packaging/android-module/build-android-module.sh <publish_dir> <output_zip> [version_tag]
```

打包脚本会自动移除 glibc 链接的 `libe_sqlite3.so`，运行期由 `BionicSqliteResolver` 回退绑定 `/system/lib64/libsqlite.so`。运行数据、`gateway.json`、`.env.local` 与日志存放于 `/data/adb/computer-mcp`，内置 KernelSU/APatch `webroot` 管理页与 `busybox flock` 进程守护。

---

## 工具清册

全部工具均做严格参数校验：传入未声明参数会被拒绝，并按编辑距离给出 `did you mean` 提示（`ParameterMatcher`）。文本结果默认在 24,000 字符处首尾保留截断（`read_file` 单文件 20,000 字符，`run_cmd` stdout 16,000 / stderr 8,000 字符）。

### L1：命令、文件、搜索与 Worker（10 个，全平台）

| 工具名 | 所属模块 | 主要参数 | 行为与限制 |
| :--- | :--- | :--- | :--- |
| `run_cmd` | `shell` | `command`（必填）、`shell`、`cwd`、`timeoutMs`（15000）、`background`（false）、`confirmToken` | 强制 UTF-8（`PYTHONUTF8=1`、`LANG=C.UTF-8`、`NO_COLOR=1`）。Windows 支持 `bash`/`cmd`/`direct`/`pwsh`，Unix 支持 `bash`/`sh`/`zsh`/`direct`/`pwsh`（默认 `bash`）。超过 `timeoutMs`（1000–300000 ms，受 `ClientTimeoutOverrides` 上限约束）自动转后台并返回 `jobId`，不中断长命令。 |
| `job_ctl` | `shell` | `action`（`list`/`status`/`read_output`/`send_input`/`kill`）、`jobId`、`input`、`appendNewline`（true）、`waitMs`（500）、`tailLines`（80）、`confirmToken` | 统一管理普通后台任务（`job-*`）与待审批延迟任务（`job-apr_*`），校验会话归属。`list` 最多返回最近 30 条。 |
| `read_file` | `file` | `path` 或 `paths[]`、`offset`（0；负值表示末尾倒数 N 行）、`length`（400，1–2000）、`lineNumbers`（true） | 自动识别 UTF-8/BOM、UTF-16LE/BE、无 BOM UTF-16LE 与 GBK/系统代码页；>4 MB 流式读取；`.png`/`.jpg`/`.jpeg`/`.gif`/`.webp` 直接返回 MCP 图片块；记录会话内文件 SHA-256 用于写前乐观锁。 |
| `write_file` | `file` | `path`、`content`（必填）、`append`（false） | UTF-8 无 BOM 原子临时文件写入并重试替换；非 append 模式检查会话读哈希，外部已改写则抛 `CONFLICT`。 |
| `edit_file` | `file` | `path` +（`oldText`/`newText` 或 `edits[]`），或 `files[]`、`expectedOccurrences`（1）、`verifyCmd`（别名 `verify_cmd`）、`cwd`、`confirmToken` | 按排序路径加锁并在内存中预校验全部文件和 hunk，任一不匹配零写入（返回命中行号或最接近的 15 行上下文）；保留原编码与 CRLF/LF；可选 `verifyCmd` 同步等 10s，超时转后台返回 `verifyJobId`。 |
| `list_dir` | `file` | `path`（必填）、`depth`（2，1–6）、`includeIgnored`（false）、`maxEntries`（200，20–1000） | 默认跳过 `.git`、`node_modules`、`bin`、`obj`、`.vs`、`__pycache__`、`.venv`、`dist`、`.next`，并过滤 DLP 禁读项。 |
| `grep_code` | `search` | `path` +（`pattern` 或 `patterns[]`）、`glob`、`ignoreCase`（true）、`maxResults`（100，1–500）、`contextLines`（0，0–10） | 优先调用 `rg`（`--null`，15s 超时，`--max-count=50`），缺失自动降级内置正则扫描；`patterns[]` 支持最多 6 个模式并发并平分结果预算；单行围绕命中处截断至 320 字符并逐行过 Egress DLP。 |
| `find_files` | `search` | `path`（必填）、`pattern`、`extension`、`maxResults`（150，1–500）、`includeIgnored`（false） | 优先调用 `fd`（15s 超时），缺失降级内置遍历（跳过符号链接）。 |
| `fs_ops` | `file` | `action`（`stat`/`mkdir`/`move`/`delete`）、`path`（必填）、`destination`、`recursive`（false）、`confirmToken` | `delete` 且 `recursive=true` 触发高危确认/审批；写操作先解析符号链接与 NTFS Junction 真实路径再做权限判定。 |
| `dispatch_worker` | `worker` | `workdir`、`taskSpec`（别名 `task_spec`）（必填）、`allowedPaths`（别名 `allowed_paths`）、`verifyCmd`（别名 `verify_cmd`）、`tier`、`channel`（`auto`/`agy`/`dsh`/`opencode`/`claude`）、`model`、`resumeSessionId`、`fromJobId`（别名 `from_job_id`）、`timeoutMs`（12000）、`background`（false）、`confirmToken` | 自动生成附带硬约束的临时 Spec（禁 `git commit`/`push`、禁改 `.local/`/`.env`、路径白名单），按档位/通道顺延回退（429 自动切换），完成后执行 `git status` 越界审计并清理临时文件。详见下方 **Worker 派单与会话续接**。 |

### 上游桥接（2 个，仅当网关启用了至少一条外部上游路由时暴露）

| 工具名 | 所属模块 | 主要参数 | 说明 |
| :--- | :--- | :--- | :--- |
| `upstream_tools` | `upstream` | `route`、`filter`、`includeSchema` | 不传 `route` 列出全部已挂载上游及状态；传 `route` 转发 `tools/list` 并支持关键字过滤（匹配 `<= 10` 条时默认附完整 schema）。 |
| `upstream_call` | `upstream` | `route`、`tool`（必填）、`arguments` | 转发 `tools/call` 到指定 `stdio` 或 `http` 上游，超长文本块截断至 24,000 字符。 |

### L2–L4：Windows 桌面 GUI（15 个，`gui` 模块）

| 工具名 | 层级 | 主要参数 | 行为与限制 |
| :--- | :---: | :--- | :--- |
| `get_screen_snapshot` | L2 | `windowHandle`、`windowTitle`、`maxElements`（300）、`maxOcrElements`（120）、`maxDepth`（15）、`timeoutMs`（2500）、`ocrMode`（`auto`/`force`/`off`）、`minUiaNodes`（8）、`cacheMode`（`auto`/`skip_if_unchanged`/`force_refresh`）、`diffMode`（`full`/`diff`）、`diffFromLast`、`rootWebAreaOnly`、`skipIfUnchanged`、`forceRefresh`、`region` | 纯文本快照（0 图片 Token）。L0 视觉 dHash（汉明距离 `<= 3`）或 UIA 摘要短路；L1 UIA 遍历；L2 WinRT OCR 融合（暗色反色、2x/3x 超分、英文互补合并）。 |
| `click_element` | L2 | `elementId`（必填）、`snapshotId`、`button`、`doubleClick`、`holdMs`（35）、`autoRefocus`、`preferBackground`（true）、`force`、`verifyVisualChange`、`verifyDelayMs`（180）、`verifyRadius`（64） | 默认无焦点优先，依次尝试 UIA `InvokePattern` / `TogglePattern` / `SelectionItemPattern` / `ExpandCollapsePattern`；失败回退 `SendInput` 并接入 StrategyCache v2，支持局部视觉差分校验。 |
| `type_into_element` | L2 | `elementId`、`text`（必填）、`snapshotId`、`mode`（`unicode`/`scancode`/`clipboard`）、`settleMs`（60）、`clearFirst`、`submit`、`autoRefocus`、`preferBackground`（true）、`force` | 默认优先 UIA `ValuePattern.SetValue`，`submit=true` 且有原生句柄时用 `PostMessageW` 发送 `VK_RETURN` 无焦点提交；失败回退点击+输入。 |
| `list_windows` | L2 | `includeEmptyTitle`（false）、`includeMinimized`（false）、`titleContains` | 枚举可见顶层窗口，默认过滤 `WS_EX_TOOLWINDOW` 与最小化幽灵矩形。 |
| `focus_window` | L2 | `hwnd`、`titleContains` | 按窗口句柄或标题/进程名子串恢复并切至前台。 |
| `wait_for_ui` | L2 | `windowTitleContains`、`foregroundTitleContains`、`elementNameContains`、`elementRole`、`windowHandle`、`windowTitle`、`state`（`appeared`/`disappeared`）、`visualStableMs`（0–10000）、`regionChanged`、`region`、`timeoutMs`（8000，上限 30000）、`pollIntervalMs` | 等待窗口、控件或局部画面稳定/变化，支持双击 Esc 急停。 |
| `annotate_screen` | L2 | `annotations[]`（上限 20）或 `elementId` 或 `clear=true`、`durationMs`（2500，150–15000）、`shape`（`box`/`circle`/`reticle`）、`label`、`color` | 点击穿透非激活 `CoachOverlay` 浮层，独占 D3D 全屏时自动隐藏。 |
| `run_steps` | L2 | `steps[]`（1–25 步）、`expectedWindow`、`stopOnError`（true）、`includeSnapshotAfter`（false）、`snapshotOptions` | 在 `InputGuard` 下顺序执行 `focus_window`/`click_element`/`click_target`/`type_into_element`/`mouse_click`/`mouse_drag`/`mouse_scroll`/`type_text`/`key_press`/`wait_ms`/`wait_for_ui`。执行前全量校验参数，支持窗口漂移拦截、准星提示、双击 Esc 急停，失败自动附 `failureSnapshot`。 |
| `find_icon` | L3 | `iconName` 或 `templatePath`、`displayIndex`、`windowHandle`、`region`、`threshold`（0.68）、`maxResults`（5）、`scales[]`、`allowInverted` | 多尺度灰度模板匹配。内置 8 个图标（`win_start`、`close`、`maximize`、`minimize`、`search`、`chevron_down`、`chevron_up`、`menu`），可通过 `/ui` 或 `/api/icons` 上传自定义 PNG。 |
| `take_screenshot` | L4 | `aroundElementId`、`snapshotId`、`padding`（80）、`displayIndex`、`allMonitors`、`x`/`y`/`width`/`height`、`region`、`windowHandle`、`maxWidth`、`format`（`jpeg`/`png`）、`quality`（75）、`includeCursor`（true）、`savePath` | 传 `windowHandle` 时优先 `PrintWindow(PW_RENDERFULLCONTENT)` 离屏截取被遮挡窗口，经 16x16 判黑帧后自动回退 `CopyFromScreen`。全屏默认缩至 `maxWidth=960` JPEG，局部 `region`/`aroundElementId` 按 1:1 采集。 |
| `mouse_click` | L4 | `x`、`y`（必填）、`button`、`clicks`（1）、`holdMs`（35）、`verifyVisualChange`、`verifyDelayMs`、`verifyRadius`、`requireForegroundHwnd` | 多屏物理坐标点击。 |
| `mouse_drag` | L4 | `startX`、`startY`、`endX`、`endY`（必填）、`button`、`steps`（12）、`requireForegroundHwnd` | 分步平滑拖拽。 |
| `mouse_scroll` | L4 | `x`、`y`、`deltaY`、`deltaX`、`requireForegroundHwnd` | 鼠标滚轮滚动（`deltaY > 0` 向上）。 |
| `type_text` | L4 | `text`（必填）、`mode`（`unicode`/`scancode`/`clipboard`）、`pasteMode`（`typing`/`clipboard`/`auto`）、`delayMs`（4）、`settleMs`（60）、`requireForegroundHwnd` | `pasteMode="auto"` 在文本超过 80 字符时自动切换原子剪贴板粘贴，粘贴后恢复原纯文本剪贴板并避免覆盖非文本剪贴板内容。 |
| `key_press` | L4 | `key` 或 `keys[]`、`useScancode`（false）、`requireForegroundHwnd` | 单键或组合键（如 `ctrl+shift+p`），`InputGuard` 跟踪按键状态确保异常或退出时全部释放。 |

### Android Root GUI（12 个，`AndroidRootGuiBackend`）

在存在 `/system/bin/uiautomator` 或 `/system/bin/input` 的 Linux 环境且 `uid=0`（或显式设 `COMPUTER_MCP_ANDROID_GUI=1`；设 `0` 可关闭）时自动启用：

`get_screen_snapshot`（`e1..eN`，`maxElements` 10–400）、`click_element`（`holdMs >= 300` 走长按 swipe）、`type_into_element`（ASCII 走 `input text`，Unicode 走 Android 12+ `cmd clipboard set-text` + 粘贴键或 `ADB_INPUT_TEXT`）、`mouse_click`、`mouse_drag`、`mouse_scroll`、`type_text`、`key_press`、`take_screenshot`（`screencap -p` PNG）、`list_windows`、`focus_window`（`cmd package resolve-activity` + `am start`，回退 `monkey`）、`run_steps`（1–25 步）。

### 非 CDP 浏览器桥接（15 个，`extensions/browser-bridge/`）

可在 `gateway.json` 中以 `stdio` 上游挂载（如 `/browser`），也可作为独立 STDIO MCP 服务运行。在 Chrome/Edge 开发者模式加载 `extensions/browser-bridge/extension/`，填入监听端口（默认 `18923`）以及本机 `%LOCALAPPDATA%\ComputerMcp\browser-bridge\token.json`（Unix 为 `~/.config/ComputerMcp/browser-bridge/token.json`）中的 32 字节随机 Token。

工具列表：`browser_status`、`list_tabs`、`open_tab`、`navigate`、`switch_tab`、`close_tab`、`get_dom_snapshot`（穿透 Open Shadow DOM 与同源 iframe，`b1..bN` 短 ID、重复项折叠、增量 diff）、`click`（支持 `>>>` 穿透 Shadow DOM）、`type`（密码选择器或 `sensitive=true` 自动脱敏为 `[REDACTED]`）、`select_option`、`press_key`、`scroll`、`wait_for`（`MutationObserver`）、`get_text`、`run_steps`（1–25 步）。

- `open_tab` 默认将新建页归入独立 `ComputerMcp` 标签组（`useAiTabGroup=true`），`list_tabs` 默认仅返回 AI 标签组内页面（传 `includeAllTabs=true` 查看全部）。
- 全部内容脚本命令支持 `dialogPolicy`（`auto_accept` / `auto_dismiss` / `passthrough`），防止原生 `alert`/`confirm`/`prompt` 阻塞标签页（超时返回结构化 `DIALOG_BLOCKED`）。
- 本地 WebSocket 仅监听 `127.0.0.1`，严格校验 `Host` 与扩展 `Origin`（`chrome-extension://`、`extension://`、`moz-extension://`）；扩展内置金融与密码管理器域名黑名单及只读开关。

---

## 核心子系统

### 网关路由、OAuth 2.1 与鉴权隔离

- **数据面与控制面鉴权严格隔离**：MCP 端点（`/{slug}`、`/{slug}/mcp`、`/state`、`/metrics/tokens` 与外部上游）使用 OAuth 2.1 Bearer 或 `COMPUTER_MCP_STATIC_TOKEN`；控制面 `/api/*` **绝不接受** MCP Bearer Token，必须持有单管理员会话 Cookie（`cmcp_admin_session`，`HttpOnly; SameSite=Strict`，24 小时有效，密码使用 PBKDF2-SHA256 210,000 次迭代加盐哈希），或在 `requireLoginOnLoopback=false` 时由本机直连回环免密访问。首次初始化管理员（`POST /api/admin/auth/setup`）仅限本机直连回环。
- **OAuth 2.1 + PKCE S256 + DCR**：提供 `/.well-known/oauth-authorization-server`、RFC 9728 `/.well-known/oauth-protected-resource`（含子路径）、`POST /register`（最多 50 个客户端，10 次/分）、双语 `GET/POST /authorize`（CSRF Cookie、5 次输错锁定 5 分钟、20 次/分）与 `POST /token`（授权码 5 分钟单次有效、Access Token 24 小时、Refresh Token 90 天轮换且检测到重放时吊销整条 Token Family、30 次/分）。
- **动态端点分组**：默认包含 `/computer`（全模块）与 `/gui`（仅 `gui` 模块，关闭工作区规则注入）。可在 `/ui` 或 `/api/groups` 实时增删改及导入导出自定义 `/{slug}`（同时支持 `/{slug}/mcp`），独立配置 `enabledModules`、`disabledTools`、`safetyGuardEnabled`、`injectWorkspaceRules`、`allowedModelPools` 与 `allowedReadRoots`。
- **边界加固**：Kestrel 请求体上限 2 MB；`Host` 头白名单（回环 + `externalUrl` 主机）防 DNS Rebinding；未认证 `/health` 仅返回 `{"status":"ok"}`；`StdioUpstreamHost` 自动剥离网关密钥环境变量；`HttpUpstreamHost` 禁止重定向、原始响应上限 4 MB，并拦截云元数据 SSRF 目标（`169.254.0.0/16`、`fe80::/10`、`fd00:ec2::254`、`metadata.google.internal`）。

### 存储、审计、通知与 Web Push

- **SQLite WAL（`data/computermcp.db`）**：包含 13 张表（`schema_migrations`、`app_meta`、`token_usage`、`oauth_clients`、`oauth_tokens`、`oauth_used_refresh_tokens`、`oauth_auth_codes`、`strategy_profiles`、`audit_events`、`approval_queue`、`admin_account`、`admin_sessions`、`web_push_subscriptions`），启用 `WAL`、`synchronous=NORMAL`、`busy_timeout=5000`，启动时自动将历史 JSON/JSONL 状态一次性迁移并归档。
- **结构化审计日志（`AuditLogger`）**：成对输出 `start` 与 `done`/`error` JSONL 记录，覆盖敏感字段脱敏、base64 擦除、320 字符参数截断、`edits` 摘要与 `10 MB x 5` 自动轮转；网关模式同步写入 SQLite。
- **出站通知与 Web Push**：`JobNotifier` 内置 `toast`、`mcp`、`webhook`、`http` 适配器（鉴权凭据仅允许引用 `CMCP_*` 或 `COMPUTER_MCP_NOTIFY_*` 环境变量），在长耗时后台任务结束（默认 `MinElapsedSec=20s`）或触发高危审批时发送通知。`WebPushService` 零第三方依赖实现 RFC 8291（`aes128gcm`）与 RFC 8292（VAPID ES256），配合 `/ui/sw.js` 提供浏览器推送。

### 工作区规则注入（`WorkspaceRulesInjector`）

- 按 MCP 会话自动注入工作区规则，默认总预算 16 KB，并为按需索引（`.agents/rules/*.md` 与 `.agents/skills/*/SKILL.md`）预留最多 3 KB、为全局规则（`~/.gemini/` 或 `COMPUTER_MCP_GLOBAL_RULES`）预留最多 4 KB，其余按近目录优先（向上最多 12 层）注入项目 `AGENTS.md` / `GEMINI.md` 正文。
- 按会话 + 文件 `(mtime, length, sha256)` 去重，且正在用 `read_file` 直接读取的规则文件不重复回显。
- 配置 `TrustedWorkspaceRoots` 后，未信任目录会完全跳过项目级规则与技能。
- 每隔 20 次调用或空闲 15 分钟自动附带 3–5 行极简路径指针提醒，避免云端上下文压缩后丢失规则入口。

### Worker 派单与会话续接（`WorkerTools` / `WorkerBindingStore`）

- 支持 `agy`、`dsh`、`opencode`、`claude` 四个 CLI 通道与自定义命名模型池（默认档位：`coding`、`deep`、`free`），支持通道禁用、通配符模型拦截与 429 自动顺延切换。
- 传入 `fromJobId` 可续接已有 `agy` 会话（`--resume <conversation_id>`），绑定状态持久化在 `data/worker-bindings.json`（上限 200 条，按最近使用时间淘汰）。
- 当目录/通道/模型漂移、空闲超过 `45 分钟`、上次输入超 `80,000 tokens` 或连续复用达 `8 次` 时自动轮换冷启（`fresh_fallback`）；同步 `--resume` 失败且工作区未改写时自动失效旧绑定并冷启重跑一次。对同一 `fromJobId` 的并发续接由互斥租约直接拦截（`ERR_WORKER_JOB_BUSY`）。非 `agy` 通道自动降级为无状态新任务（`unsupported_channel`）。

### GUI 交互与避让策略

- **键鼠避让（`UserInputWatchdog`）**：**默认关闭**（`COMPUTER_MCP_USER_GUARD_MS=0`），人工移动鼠标或敲击键盘不会打断 AI 执行。如需自动避让，可显式设置 `COMPUTER_MCP_USER_GUARD_MS`（例如 `1500`，上限 `30000`）；开启后，若人工键鼠输入在保护窗口内（排除 180 ms 自身输入回声窗口），物理键鼠操作会抛出 `ERR_USER_CONTROL`，传入 `force=true`（`click_element`/`type_into_element`/`click_target`）可覆盖。
- **双击 Esc 急停**：开启 `DoubleEscStopEnabled=true` 时，`run_steps` 与 `wait_for_ui` 以无钩子方式每 25 ms 轮询 `GetAsyncKeyState(VK_ESCAPE)`，800 ms 内双击 Esc 立即中止并释放全部按住的键鼠输入。
- **DWM 边缘呼吸灯与引导浮层**：实时读取 Windows DWM 强调色，保持点击穿透与非激活，并在 `SHQueryUserNotificationState` 检测到独占 D3D 全屏（`QUNS_RUNNING_D3D_FULL_SCREEN`）时自动隐藏。
- **Windows 系统托盘（`TrayIconHost`）**：三态图标（空闲绿 / 执行中蓝 / 暂停橙），右键支持一键暂停并终止全部活跃后台任务、快捷切换呼吸灯/引导浮层/高危确认门禁、打开 `/ui` 与日志目录；点击审批气泡可直达对应审批页。

---

## 安全模型与边界

> **安全边界说明**：ComputerMcp 提供的是**应用层防误操作与越权护栏**，用来拦截高危破坏命令、防止常见凭据外泄并把关敏感系统改动；它**不是**操作系统级、虚拟机或容器级强隔离沙箱。通过校验的 Shell 命令与 Worker CLI 均以 `ComputerMcp` 进程自身的系统权限运行。

代码内强制执行的核心护栏：

- **命令硬拦截（`SafetyGuard`）**：禁止磁盘/系统破坏命令（`format`、`diskpart`、`mkfs`、`fdisk`、`bcdedit`、`cipher`、`takeown`、`sfc`）、关机/重启（`shutdown`、`reboot`、`poweroff`、`halt`，即使分组关闭 `safetyGuardEnabled` 仍强制拦截）、注册表写入（`reg add`/`delete`）、`git push --force`/`-f`/`--force-with-lease`、`git reset --hard`、`git clean -*f` 与根目录 `rm -rf`。
- **带外人工审批（`ApprovalQueue`）**：触及 `HKLM` 注册表、Windows 防火墙、系统服务、计划任务或 `fs_ops` 递归删除时触发人工审批。网关模式下先同步短等（`ApprovalSyncWaitMs`，默认 15s），未批复则返回 `awaiting_approval`、延迟任务 `jobId`（`job-apr_*`）与 HMAC 签名的移动端审批链接 `/ui/approve/{id}?sig=...`（5 分钟有效、单次消费、绑定会话/目录/工具/目标）；用户批准后，`run_cmd`、`job_ctl:send_input` 与递归 `fs_ops:delete` 由服务端自动在后台执行，模型无法自审批。STDIO 模式回退为 60 秒单次 `confirmToken`。
- **外发脱敏与读拦截（`EgressDlp`）**：默认开启（`EgressDlpEnabled=true`、`StripSensitiveChildEnvVars=true`）。拦截读取 `~/.ssh/` 私钥（放行 `.pub`/`config`/`known_hosts`/`authorized_keys`）、`.env`/`.env.*`（放行 `.env.example`/`.sample`/`.template`）、`.pem`/`.key`/`.p12`/`.pfx`、Firefox/Chromium 凭据文件与自定义 `SensitiveReadDenyPaths`；阻止 Shell 命令打印私钥（放行 `ssh`/`scp`/`sftp`/`rsync`/`git` 通过 `-i`/`IdentityFile=` 使用）；子进程自动剥离敏感环境变量；返回内容自动擦除 PEM 私钥、AWS `AKIA*`、Provider Key、Bearer 令牌与自定义关键字。端点分组还可单独配置 `AllowedReadRoots` 强制限制读根路径。
- **写路径保护**：解析符号链接与 NTFS Junction 后，禁止改写 Windows 系统目录以及 `ProtectedDirectories` / `COMPUTER_MCP_PROTECTED_PATHS` 指定路径。
- **Claude Code High-IL 前置钩子**：`scripts/claude-pretool-guard.mjs` 可作为本地 `PreToolUse` 钩子拦截高危 `run_cmd` / `fs_ops` 并弹确认。

---

## 配置与环境变量

| 环境变量 | 默认值 | 用途 |
| :--- | :--- | :--- |
| `COMPUTER_MCP_GATEWAY_CONFIG` | — | `gateway.json` 路径（优先级低于 `--config`） |
| `COMPUTER_MCP_GATEWAY_PASSWORD` | — | OAuth 2.1 `/authorize` 授权密码（兼容 `MCP_PROXY_PASSWORD`） |
| `COMPUTER_MCP_STATIC_TOKEN` | — | 可选静态 Bearer Token（仅限 MCP 数据面） |
| `COMPUTER_MCP_LISTEN` | `127.0.0.1:8090` | 覆盖 `listen` 监听地址与端口 |
| `COMPUTER_MCP_EXTERNAL_URL` | `http://127.0.0.1:8090` | 覆盖外部访问地址 `externalUrl`（用于 OAuth 元数据与审批链接） |
| `COMPUTER_MCP_DATA_DIR` | `data` | `computermcp.db`、`runtime-settings.json`、`worker-bindings.json` 目录 |
| `COMPUTER_MCP_AUDIT_LOG` | — | JSONL 审计日志路径（`10 MB x 5` 轮转） |
| `COMPUTER_MCP_NO_TRAY` | `0` | 设 `1` 在 Windows `--gateway` 模式禁用系统托盘 |
| `COMPUTER_MCP_PROTECTED_PATHS` | — | 分号分隔的额外受保护禁止写入目录 |
| `COMPUTER_MCP_GLOBAL_RULES` | `~/.gemini/GEMINI.md`（及 `AGENTS.md`） | 指定全局规则文件路径 |
| `COMPUTER_MCP_BASH_PATH` | 自动探测 | 指定 `bash` 可执行文件路径 |
| `COMPUTER_MCP_EDGE_GLOW` | `1` | 设 `0` / `false` 禁用 DWM 边缘呼吸灯 |
| `COMPUTER_MCP_USER_GUARD_MS` | `0`（关闭） | 人工键鼠避让保护窗口毫秒数（上限 `30000`） |
| `COMPUTER_MCP_ANDROID_GUI` | Android Root 自动开启 | 设 `1` 强制开启或 `0` 禁用 `AndroidRootGuiBackend` |
| `COMPUTER_MCP_AGY_MODEL` | `gemini-helium-high` | `agy` Worker 默认模型 |
| `COMPUTER_MCP_OPENCODE_MODEL` | `opencode/deepseek-v4.1-flash-free` | `opencode` Worker 默认模型 |
| `COMPUTER_MCP_PROXY_URL` | `http://127.0.0.1:10808` | 传递给 `opencode` Worker 的代理地址 |
| `COMPUTER_MCP_TEMP_DIR` | 系统临时目录 | Worker 临时 Spec 文件目录 |
| `CMCP_*` / `COMPUTER_MCP_NOTIFY_*` | — | 出站通知鉴权 Header 唯一允许引用的环境变量前缀 |
| `BROWSER_BRIDGE_PORT` | `18923` | 浏览器桥接本地 WebSocket 端口 |

---

## 许可证

本项目遵循 [GNU General Public License v3.0 (GPL-3.0-only)](LICENSE) 开源。
