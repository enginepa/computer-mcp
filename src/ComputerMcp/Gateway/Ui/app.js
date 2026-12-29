const I18N = {
  zh: {
    title: 'ComputerMcp 控制台', stateRunning: '运行中', statePaused: '已暂停',
    btnPause: '暂停', btnResume: '恢复', btnRefresh: '刷新', btnLogout: '退出',
    tabOverview: '概览', tabGroups: '分组', tabModels: '模型', tabStrategy: '决策', tabSettings: '设置',
    secApprovalsTitle: '待审批', secApprovalsSub: '高危操作确认队列，单次有效',
    thApprovalId: 'ID', thSource: '来源', thRisk: '风险标签', thTool: '工具', thTarget: '目标预览', thExpires: '过期时间', thActions: '操作',
    btnApprove: '允许', btnDeny: '拒绝', noPendingApprovals: '暂无待审批',
    approvalApproved: '已允许', approvalDenied: '已拒绝', approvalFailed: '操作失败: ',
    secMetricsTitle: '运行指标', secMetricsSub: '调用量与 Token 估算',
    kpiCalls: '累计调用', kpiErrors: '错误数', kpiTotalTok: '估算 Token', kpiSavedTok: '省下图像 Token', kpiSchemaTok: 'Schema 开销',
    secActiveGroupsTitle: '端点分组', secActiveGroupsSub: '点击复制地址', btnManageGroups: '管理分组',
    secRoutesAndWorkers: '上游与 Worker', secRoutesAndWorkersSub: '已挂载路由与本机 CLI', btnManageModels: '管理模型',
    subWorkerStatus: 'Worker CLI', subRoutes: '路由状态',
    secAuditTitle: '近期调用', secAuditSub: '最近记录',
    subRouteTok: '路由用量', secRouteTokSub: '按路径统计',
    secQuickConnectTitle: '首次接入引导（Gemini / Claude / Cursor）', secQuickConnectSub: '选择客户端复制对应 MCP 配置片段', btnCopySnippet: '复制配置', btnCopied: '已复制',
    thPath: '路径', thName: '名称', thModules: '模块', thStatus: '状态', thMode: '模式', thTime: '时间', thDetail: '耗时 / 错误',
    thRoute: '路由', thCalls: '调用', thIoTok: '入 / 出 / 图像', thSaved: '省流', thVersion: '版本', thImpact: '缺失影响',
    secGroupsTitle: '端点分组', secGroupsSub: '自定义 /<slug> 路径，保存即生效',
    btnNewGroup: '新建分组', hdrCreateGroup: '创建新分组', lblGroupPath: '路径', lblGroupName: '名称', lblGroupQuick: '预设',
    btnCreate: '创建', btnCancel: '取消', btnSave: '保存', btnDelete: '删除', btnCopyUrl: '复制地址',
    secPoolsTitle: '模型池', secPoolsSub: '默认含 coding / deep / free，按列表顺序回退',
    btnNewPool: '新建模型池', lblPoolName: '名称', lblPoolDesc: '说明',
    secWorkersTitle: 'CLI 与模型', secWorkersSub: '通道开关、禁用规则与 429 跳过',
    btnRefreshAllModels: '刷新模型', btnFetchModels: '获取模型', btnSaveWorkerPolicy: '保存策略', lblRefreshing: '刷新中...',
    subUpstreamApps: '上游路由', subGlobalPatterns: '禁用模型通配符',
    globalPatternsHint: '逗号分隔，可用 *，命中直接拦截',
    secStratTitle: '策略表', secStratSub: '按进程、窗口类与控件记录首选操作',
    btnExportJson: '导出 JSON', btnImportJson: '导入 JSON', btnClearCache: '清空全部',
    hdrImportStrategy: '导入规则', lblImportReplace: '覆盖现有规则', btnDoImport: '导入',
    thWinSig: '进程 / 窗口类 / 控件', thRanked: '当前排序', thStats: '执行统计', thPin: '手动锁定',
    secGeneralTitle: '运行与安全设置', secGeneralSub: '保存后持久化至 runtime-settings.json 并即时生效', btnSaveSettings: '保存',
    subSwitches: '开关与采集参数', subTimeoutsRules: '超时与规则文件',
    lblHighRisk: '高危操作确认', lblDoubleEsc: '双击 Esc 急停',
    lblEdgeGlow: '边缘提示灯', lblCoachOverlay: '引导标注层',
    lblHoldMs: '点击驻留毫秒', lblScreenshotFormat: '默认截图格式', lblScreenshotMaxWidth: '默认截图最大宽 px（0=原尺寸）', lblScreenshotQuality: 'JPEG 压缩质量 (30-95)',
    lblRunCmdTimeout: '命令同步超时（毫秒）', lblWorkerTimeout: 'Worker 同步超时（毫秒）', lblWorkerBindingIdleTtl: 'Worker 会话绑定空闲 TTL（分钟）',
    lblGlobalRuleFiles: '全局规则文件', lblProtectedDirs: '受保护目录',
    secEnvTitle: '环境探测', loadingProbe: '加载中...', btnReprobe: '重新探测',
    subShell: '默认 Shell', subRuntime: '脚本运行时', subCli: 'CLI 工具', subTools: '加速工具',
    secNotifyTitle: 'WebPush 与通知通道', secNotifySub: '凭据仅填环境变量名（CMCP_* / COMPUTER_MCP_NOTIFY_*）',
    btnAddChannel: '添加通道', btnTestAll: '测试全部', btnSaveNotify: '保存',
    lblNotifyEnabled: '启用通知', lblNotifyMinSec: '最小耗时（秒）', subEvents: '触发事件',
    subWebPush: '浏览器离线推送（Web Push）', wpChecking: '正在检查浏览器推送状态...',
    btnWpSubscribe: '开启浏览器推送', btnWpUnsubscribe: '取消订阅', btnWpTest: '测试浏览器推送',
    wpHint: '需通过 HTTPS 打开控制台（或本机 localhost）；支持高危审批直达与后台任务完成提醒。Chrome 离线推送走 FCM（需代理），Edge / Firefox 通常直连可用，iOS Safari 需先添加到主屏幕。',
    evtCompleted: '任务完成', evtFailed: '任务失败或终止',
    secAuthNetTitle: '鉴权与网络', secAuthNetSub: '监听地址、OAuth 与会话',
    updatedAt: '更新于 ', workerPolicySaved: '模型策略与模型池已保存',
    modelsRefreshed: '模型列表已刷新', modelsRefreshPartial: '部分模型刷新失败: ',
    tabLogs: '日志', tabJobs: '任务',
    jobsSubRunning: '正在执行的任务', jobsSubProcs: '已拉起的进程',
    secJobsTitle: '正在执行的任务', secProcsTitle: '已拉起的进程', secProcsSub: '由网关或任务拉起的子进程',
    thJobId: '任务 ID', thJobCmd: '命令', thJobCwd: '目录',
    thProcName: '进程', thProcTitle: '窗口标题', thProcMem: '内存', thProcStarted: '启动时间',
    noJobs: '暂无任务', noProcs: '暂无子进程',
    lblWindowedOnly: '仅窗口', lblStdout: '标准输出', lblStderr: '标准错误',
    phProcsQuery: '过滤进程或 PID...',
    btnView: '查看', btnKill: '终止', btnEndProc: '结束', btnClose: '关闭',
    jobStatusRunning: '运行中', jobStatusCompleted: '已完成', jobStatusFailed: '失败', jobStatusKilled: '已终止',
    jobKillConfirm: '终止该任务？', procKillConfirm: '结束该进程及其子进程？',
    jobsLoadFailed: '加载任务失败: ', procsLoadFailed: '加载进程失败: ',
    adminSetupHint: '创建本地管理员账号，密码至少 8 位',
    authSubLogin: '输入管理员账号和密码',
    authTitleLogin: '管理员登录',
    btnCreateAndEdit: '创建并编辑', btnExportGroups: '导出分组', btnImportGroups: '导入分组',
    btnInitAdmin: '创建管理员', btnInitAdminShort: '初始化账号', btnLogin: '登录',
    btnSaveSecurity: '保存安全设置', btnSkipSetup: '暂不设置', btnUpdatePassword: '更新密码',
    btnUploadIcon: '上传图标',
    hdrImportGroups: '导入分组', hdrImportPools: '导入模型池',
    lblAutoRefresh: '自动刷新', lblCurrentPassword: '当前密码',
    lblIconFile: 'PNG 图标文件', lblIconName: '图标名称',
    lblImportGroupsReplace: '替换现有分组', lblImportPoolsReplace: '替换现有模型池',
    lblNewPassword: '新密码', lblPassword: '密码', lblPasswordConfirm: '确认密码',
    lblRequireLoopbackLogin: '本机访问也需要登录', lblTrustedRoots: '信任目录', lblEgressDlp: '启用敏感读取拦截与出站脱敏', lblDenyReadPaths: '不可读取目录 / 路径规则（每行一个）',
    lblUsername: '用户名',
    logSourceAudit: '审计日志', logSourceGateway: '网关日志',
    noIcons: '暂无图标', noLogs: '暂无日志', noStrategyRecords: '暂无记录',
    phGlobalPatterns: '*claude*, *carbon*', phGlobalRuleFiles: 'GEMINI.md, AGENTS.md',
    phGroupName: '代码研发端', phGroupPath: '/code',
    phGroupsImport: '[{"path":"/code","name":"代码端","enabled":true,"enabledModules":["file","search","shell"]}]',
    phIconName: 'my_button', phLogsQuery: '过滤关键字...',
    phPasswordConfirm: '再次输入密码', phPasswordMin: '至少 8 位',
    phPoolDesc: '快速代码评审池', phPoolName: 'fast-review',
    phPoolsImport: '[{"name":"fast","description":"快速池","targets":[{"channel":"dsh"}]}]',
    phProtectedDirs: 'e.g. C:\\Data\\Important',
    phStratImport: '{"app.exe|MainWnd|Button":{"processName":"app.exe","windowClass":"MainWnd","controlType":"Button"}}',
    phStratSearch: '搜索进程 / 窗口类 / 控件...', phTrustedRoots: 'e.g. ~/Projects', phDenyReadPaths: '每行一个目录或通配符，如 ~/.ssh 或 *.vault',
    presetCode: '代码', presetFull: '全部', presetGui: 'GUI', presetReadonly: '只读',
    secIconsSub: 'find_icon 用的 PNG 模板，支持上传或删除自定义图标',
    secIconsTitle: '图标模板库',
    secLogsSub: '审计记录与网关输出',
    secLogsTitle: '日志',
    secSecuritySub: '访问控制、工作区白名单与管理员密码',
    secSecurityTitle: '安全与管理员账号',
    subAccessControl: '访问控制', subAdminAccount: '管理员账号',
    thElapsed: '耗时', thOrigin: '来源', thTier: '层级',
    sourceBuiltin: '内置', sourceCustom: '自定义',
    iconUploaded: '图标已上传', iconDeleted: '图标已删除',
    iconDeleteConfirm: '确认删除自定义图标 ', iconInvalidFile: '请选择 PNG 图片文件',
    iconTooLarge: 'PNG 文件不能超过 256 KB',
    iconsLoadFailed: '加载图标库失败: ', logsLoadFailed: '加载日志失败: ',
    copiedText: '已复制: ', copyPrompt: '请手动复制:',
    statusOk: '成功', statusErr: '失败',
    statusEnabled: '启用', statusDisabled: '禁用', statusGuardOff: '护栏关',
    statusReady: '就绪', statusMissing: '缺失', statusAvailable: '可用',
    badgeDefaultEndpoint: '默认主端', badgeDefaultPool: '默认池', badgeCustomPool: '自定义',
    noneText: '无', noCalls: '暂无调用', noAuditRecords: '暂无审计记录', noGroups: '暂无端点分组',
    noPools: '暂无模型池', noUpstreams: '无上游路由', noChannels: '暂无通知通道',
    noTargetsHint: '暂无候选目标，点击「添加候选」', noCachedModelsHint: '暂无缓存模型，点击「获取模型」实时拉取',
    noMatchingStrategy: '暂无匹配的策略记录',
    lblEnabledModules: '启用模块 (enabledModules)', lblDisabledTools: '禁用指定工具 (disabledTools，逗号分隔)',
    lblSafetyAndRules: '安全护栏与规则注入', lblSafetyGuard: '安全护栏', lblInjectRules: '注入工作区规则',
    lblAllowedPools: '允许的模型池 (allowedModelPools，不选=全部允许)',
    safetyGuardWarning: '安全护栏已关闭：将跳过软性命令拦截与人工审批门禁，仅保留电源控制硬拦截与密钥脱敏。请仅用于自带安全钩子的外部 Agent 引擎。',
    btnAddTarget: '添加候选', phPoolDescInline: '池说明', phDefaultModelOpt: '默认模型（可留空）',
    ariaMoveUp: '上移目标', ariaMoveDown: '下移目标', ariaRemoveTarget: '移除目标',
    lblLastRefresh: '上次刷新: ', lblDefaultModel: '默认: ',
    lblAutoMethod: '自动 (auto)', lblWindowLevel: '窗口级', lblControlPrefix: '控件: ', lblDemoted: '降级',
    btnReset: '重置', btnTest: '测试',
    lblAvailableWorkers: '可用 Worker CLI: ',
    toastHint: '本机托盘气泡提醒（无托盘时自动降级日志）',
    lblUpstreamRoute: '上游路由', lblToolName: '工具名', lblArgsTemplate: '参数 JSON 模板',
    lblMethod: '方法', lblAuthHeader: '鉴权头名', lblAuthEnv: '凭据环境变量 (authEnv)',
    lblAuthPrefix: '前缀', lblBodyTemplate: '请求体模板 (支持 {{callerClient}} / {{endpointGroup}})',
    auditTotal: '总', auditErrors: '错', auditBlocked: '拦',
    kvListen: '监听地址 (listen)', kvExternalUrl: '外部访问地址 (externalUrl)',
    kvOauthConfigured: 'OAuth 密码已配置', kvOauthClients: '已注册 OAuth 客户端',
    kvActiveTokensSessions: '活跃 Token / 会话', kvProcessIl: '进程权限等级', kvUptime: '运行时间',
    yesText: '是', noText: '否', ilHigh: 'High-IL (管理员)', ilMedium: 'Medium-IL (普通)',
  },
  en: {
    title: 'ComputerMcp Console', stateRunning: 'Running', statePaused: 'Paused',
    btnPause: 'Pause', btnResume: 'Resume', btnRefresh: 'Refresh', btnLogout: 'Logout',
    tabOverview: 'Overview', tabGroups: 'Groups', tabModels: 'Models', tabStrategy: 'Strategy', tabSettings: 'Settings',
    secApprovalsTitle: 'Approvals', secApprovalsSub: 'Out-of-band human approval queue with caller attribution (single-use)',
    thApprovalId: 'ID', thSource: 'Source', thRisk: 'Risk', thTool: 'Tool', thTarget: 'Target Preview', thExpires: 'Expires', thActions: 'Actions',
    btnApprove: 'Approve', btnDeny: 'Deny', noPendingApprovals: 'No pending approvals',
    approvalApproved: 'Approval granted', approvalDenied: 'Approval denied', approvalFailed: 'Approval action failed: ',
    secMetricsTitle: 'Token & Telemetry', secMetricsSub: 'Live calls, savings, and static schema overhead',
    kpiCalls: 'Total Calls', kpiErrors: 'Errors', kpiTotalTok: 'Est. Total Tokens', kpiSavedTok: 'Saved Image Tokens', kpiSchemaTok: 'Schema Overhead',
    secActiveGroupsTitle: 'Active Endpoint Groups', secActiveGroupsSub: 'Copy full MCP endpoint URL for your client', btnManageGroups: 'Manage Groups',
    secRoutesAndWorkers: 'Upstreams & Workers', secRoutesAndWorkersSub: 'Mounted upstream routes and local CLI availability', btnManageModels: 'Manage Models',
    subWorkerStatus: 'Worker CLI Channels', subRoutes: 'Route Health',
    secAuditTitle: 'Recent Audit & Blocks', secAuditSub: 'Tail of redacted local JSONL audit log',
    subRouteTok: 'Tokens by Route', secRouteTokSub: 'Breakdown by endpoint group and upstream route',
    secQuickConnectTitle: 'Quick Connect (Gemini / Claude / Cursor)', secQuickConnectSub: 'Pick your client and copy the ready-to-use MCP config snippet', btnCopySnippet: 'Copy Snippet', btnCopied: 'Copied',
    thPath: 'Path', thName: 'Name', thModules: 'Modules', thStatus: 'Status', thMode: 'Mode', thTime: 'Time', thDetail: 'Duration / Error',
    thRoute: 'Route', thCalls: 'Calls', thIoTok: 'In / Out / Img', thSaved: 'Saved', thVersion: 'Version', thImpact: 'Missing Impact',
    secGroupsTitle: 'Dynamic Endpoint Groups', secGroupsSub: 'Create, edit, or delete custom /<slug> (and /<slug>/mcp) endpoints live without restart',
    btnNewGroup: 'New Group', hdrCreateGroup: 'Create Group', lblGroupPath: 'Path (/slug)', lblGroupName: 'Display Name', lblGroupQuick: 'Preset',
    btnCreate: 'Create', btnCancel: 'Cancel', btnSave: 'Save', btnDelete: 'Delete', btnCopyUrl: 'Copy URL',
    secPoolsTitle: 'Custom Named Model Pools', secPoolsSub: 'coding / deep / free remain defaults; add/edit/reorder pools referenced by group allowedModelPools',
    btnNewPool: 'New Pool', lblPoolName: 'Pool Name (a-z0-9_-)', lblPoolDesc: 'Description',
    secWorkersTitle: 'Connected CLI / Apps & Model Policy', secWorkersSub: 'Live model discovery, channel/model toggles, and 429 auto-skip',
    btnRefreshAllModels: 'Refresh All', btnFetchModels: 'Fetch Models', btnSaveWorkerPolicy: 'Save Policy', lblRefreshing: 'Refreshing...',
    subUpstreamApps: 'Mounted Upstream Routes', subGlobalPatterns: 'Global Disabled Patterns (comma-separated)',
    globalPatternsHint: 'Supports exact match and * wildcards (case-insensitive); enforced server-side',
    secStratTitle: 'StrategyCache v2 Decision Table', secStratSub: 'View ranking, demotions, and manual lockedMethod pin per (process, windowClass, controlType)',
    btnExportJson: 'Export JSON', btnImportJson: 'Import JSON', btnClearCache: 'Clear All',
    hdrImportStrategy: 'Import Strategy Rules JSON', lblImportReplace: 'Replace all existing rules (default: merge)', btnDoImport: 'Import',
    thWinSig: 'Process / Class / Control', thRanked: 'Ranked Methods', thStats: 'Stats', thPin: 'Manual Pin',
    secGeneralTitle: 'Runtime & Safety Settings', secGeneralSub: 'Persisted to runtime-settings.json and applied live', btnSaveSettings: 'Save Settings',
    subSwitches: 'Safety, Visual & Capture', subTimeoutsRules: 'Timeouts & Global Rule Files',
    lblHighRisk: 'High-Risk Approval Gate', lblDoubleEsc: 'Double-Esc Abort',
    lblEdgeGlow: 'EdgeGlowOverlay', lblCoachOverlay: 'CoachOverlay',
    lblHoldMs: 'Default Click Hold ms (0-500)', lblScreenshotFormat: 'Default Screenshot Format', lblScreenshotMaxWidth: 'Max Screenshot Width px (0 = native)', lblScreenshotQuality: 'JPEG Quality (30-95)',
    lblRunCmdTimeout: 'run_cmd default timeout (ms)', lblWorkerTimeout: 'dispatch_worker default timeout (ms)', lblWorkerBindingIdleTtl: 'Worker binding idle TTL (min)',
    lblGlobalRuleFiles: 'Global rule filenames (comma-separated)', lblProtectedDirs: 'Protected directories (one per line)',
    secEnvTitle: 'Environment Probe', loadingProbe: 'Loading probe report...', btnReprobe: 'Re-probe',
    subShell: 'Shell', subRuntime: 'Script Runtime', subCli: 'CLI Tools', subTools: 'Acceleration Tools',
    secNotifyTitle: 'WebPush & Notification Channels', secNotifySub: 'toast / mcp / webhook / http adapters (secrets via CMCP_* / COMPUTER_MCP_NOTIFY_* env vars)',
    btnAddChannel: 'Add Channel', btnTestAll: 'Test All', btnSaveNotify: 'Save Notifications',
    lblNotifyEnabled: 'Enable Notifications', lblNotifyMinSec: 'Min Elapsed (sec)', subEvents: 'Events',
    subWebPush: 'Browser Push (Web Push)', wpChecking: 'Checking browser push status...',
    btnWpSubscribe: 'Enable Browser Push', btnWpUnsubscribe: 'Unsubscribe', btnWpTest: 'Test Browser Push',
    wpHint: 'Requires HTTPS (or localhost). Pushes approval links and completed jobs even when /ui is closed. Chrome uses FCM (proxy may be needed); Edge/Firefox usually work directly; iOS Safari requires Add to Home Screen.',
    evtCompleted: 'job_completed', evtFailed: 'job_failed',
    secAuthNetTitle: 'Auth & Network Info', secAuthNetSub: 'Gateway bind, external URL, OAuth 2.1 state, and active sessions',
    updatedAt: 'Updated ', workerPolicySaved: 'Model policy and pools saved',
    modelsRefreshed: 'Models refreshed', modelsRefreshPartial: 'Partial refresh errors: ',
    tabLogs: 'Logs', tabJobs: 'Jobs',
    jobsSubRunning: 'Running Jobs', jobsSubProcs: 'Spawned Processes',
    secJobsTitle: 'Running Jobs', secProcsTitle: 'Spawned Processes', secProcsSub: 'Child processes launched by this gateway',
    thJobId: 'Job ID', thJobCmd: 'Command', thJobCwd: 'Directory',
    thProcName: 'Process', thProcTitle: 'Window Title', thProcMem: 'Memory', thProcStarted: 'Started',
    noJobs: 'No jobs', noProcs: 'No spawned processes',
    lblWindowedOnly: 'Windowed only', lblStdout: 'Stdout', lblStderr: 'Stderr',
    phProcsQuery: 'Filter process or PID...',
    btnView: 'View', btnKill: 'Kill', btnEndProc: 'End', btnClose: 'Close',
    jobStatusRunning: 'Running', jobStatusCompleted: 'Completed', jobStatusFailed: 'Failed', jobStatusKilled: 'Killed',
    jobKillConfirm: 'Terminate this job?', procKillConfirm: 'End this process tree?',
    jobsLoadFailed: 'Failed to load jobs: ', procsLoadFailed: 'Failed to load processes: ',
    adminSetupHint: 'Create a local admin account (password >= 8 chars). You can require login on loopback later in Settings.',
    authSubLogin: 'Sign in with your administrator credentials to access the control plane',
    authTitleLogin: 'Admin Login',
    btnCreateAndEdit: 'Create & Edit', btnExportGroups: 'Export Groups', btnImportGroups: 'Import Groups',
    btnInitAdmin: 'Create Admin', btnInitAdminShort: 'Init Account', btnLogin: 'Sign In',
    btnSaveSecurity: 'Save Security Settings', btnSkipSetup: 'Skip for Now', btnUpdatePassword: 'Update Password',
    btnUploadIcon: 'Upload Icon',
    hdrImportGroups: 'Import Groups JSON', hdrImportPools: 'Import Pools JSON',
    lblAutoRefresh: 'Auto Refresh', lblCurrentPassword: 'Current Password',
    lblIconFile: 'PNG Icon File', lblIconName: 'Icon Name (a-z0-9_-, max 64 chars)',
    lblImportGroupsReplace: 'Replace Existing Groups', lblImportPoolsReplace: 'Replace Existing Pools',
    lblNewPassword: 'New Password', lblPassword: 'Password', lblPasswordConfirm: 'Confirm Password',
    lblRequireLoopbackLogin: 'Require Login on Loopback', lblTrustedRoots: 'Trusted Workspace Roots', lblEgressDlp: 'Enable Sensitive Read Blocking & Output Redaction', lblDenyReadPaths: 'Non-Readable Directories / Path Rules (one per line)',
    lblUsername: 'Username',
    logSourceAudit: 'Audit Log (audit)', logSourceGateway: 'Gateway Log (gateway)',
    noIcons: 'No icons', noLogs: 'No log entries', noStrategyRecords: 'No strategy records',
    phGlobalPatterns: '*claude*, *carbon*', phGlobalRuleFiles: 'GEMINI.md, AGENTS.md',
    phGroupName: 'Coding Endpoint', phGroupPath: '/code',
    phGroupsImport: '[{"path":"/code","name":"Code","enabled":true,"enabledModules":["file","search","shell"]}]',
    phIconName: 'my_button', phLogsQuery: 'Filter keyword...',
    phPasswordConfirm: 'Re-enter password', phPasswordMin: 'At least 8 chars',
    phPoolDesc: 'Fast code review pool', phPoolName: 'fast-review',
    phPoolsImport: '[{"name":"fast","description":"Fast pool","targets":[{"channel":"dsh"}]}]',
    phProtectedDirs: 'e.g. C:\\Data\\Important',
    phStratImport: '{"app.exe|MainWnd|Button":{"processName":"app.exe","windowClass":"MainWnd","controlType":"Button"}}',
    phStratSearch: 'Search process / class / control...', phTrustedRoots: 'e.g. ~/Projects', phDenyReadPaths: 'One directory or glob per line, e.g. ~/.ssh or *.vault',
    presetCode: 'Coding', presetFull: 'Full Access', presetGui: 'GUI Automation', presetReadonly: 'Read-only Audit',
    secIconsSub: 'Browse built-in and custom PNG templates used by find_icon. Upload or delete custom icons.',
    secIconsTitle: 'Icon Template Library',
    secLogsSub: 'Inspect redacted local audit entries or gateway log tail with keyword filtering',
    secLogsTitle: 'Runtime & Audit Logs',
    secSecuritySub: 'Manage local admin account, loopback login enforcement, and trusted workspace roots',
    secSecurityTitle: 'Security & Admin Access',
    subAccessControl: 'Access Control', subAdminAccount: 'Admin Account',
    thElapsed: 'Elapsed', thOrigin: 'Origin', thTier: 'Tier',
    sourceBuiltin: 'builtin', sourceCustom: 'custom',
    iconUploaded: 'Icon uploaded', iconDeleted: 'Icon deleted',
    iconDeleteConfirm: 'Delete custom icon ', iconInvalidFile: 'Please select a PNG image file',
    iconTooLarge: 'PNG file must be <= 256 KB',
    iconsLoadFailed: 'Failed to load icons: ', logsLoadFailed: 'Failed to load logs: ',
    copiedText: 'Copied: ', copyPrompt: 'Copy manually:',
    statusOk: 'OK', statusErr: 'Error',
    statusEnabled: 'Enabled', statusDisabled: 'Disabled', statusGuardOff: 'Guard Off',
    statusReady: 'Ready', statusMissing: 'Missing', statusAvailable: 'Available',
    badgeDefaultEndpoint: 'Default', badgeDefaultPool: 'Default', badgeCustomPool: 'Custom',
    noneText: 'None', noCalls: 'No calls yet', noAuditRecords: 'No audit entries', noGroups: 'No endpoint groups',
    noPools: 'No model pools', noUpstreams: 'No upstream routes', noChannels: 'No notification channels',
    noTargetsHint: 'No targets yet — select Add Target to configure fallback order', noCachedModelsHint: 'No cached models — select Fetch Models to probe live',
    noMatchingStrategy: 'No matching strategy records',
    lblEnabledModules: 'Enabled Modules (enabledModules)', lblDisabledTools: 'Disabled Tools (disabledTools, comma-separated)',
    lblSafetyAndRules: 'Safety Guard & Rule Injection', lblSafetyGuard: 'Safety Guard', lblInjectRules: 'Inject Workspace Rules',
    lblAllowedPools: 'Allowed Model Pools (empty = all allowed)',
    safetyGuardWarning: 'Safety guard is disabled: soft command blocking and human approval gates are bypassed (only power hard-blocks and secret redaction remain). Use only with external agent engines that enforce their own safety hooks.',
    btnAddTarget: 'Add Target', phPoolDescInline: 'Pool description', phDefaultModelOpt: 'Default model (optional)',
    ariaMoveUp: 'Move target up', ariaMoveDown: 'Move target down', ariaRemoveTarget: 'Remove target',
    lblLastRefresh: 'Last refresh: ', lblDefaultModel: 'Default: ',
    lblAutoMethod: 'Auto', lblWindowLevel: 'Window level', lblControlPrefix: 'Control: ', lblDemoted: 'demoted',
    btnReset: 'Reset', btnTest: 'Test',
    lblAvailableWorkers: 'Available Worker CLI: ',
    toastHint: 'Local desktop toast notification (falls back to logs when tray is unavailable)',
    lblUpstreamRoute: 'Upstream Route', lblToolName: 'Tool Name', lblArgsTemplate: 'Arguments JSON Template',
    lblMethod: 'Method', lblAuthHeader: 'Auth Header', lblAuthEnv: 'Secret Env Var (authEnv)',
    lblAuthPrefix: 'Prefix', lblBodyTemplate: 'Body Template (supports {{callerClient}} / {{endpointGroup}})',
    auditTotal: 'Total', auditErrors: 'Err', auditBlocked: 'Blocked',
    kvListen: 'Listen Address', kvExternalUrl: 'External URL',
    kvOauthConfigured: 'OAuth Password Set', kvOauthClients: 'Registered OAuth Clients',
    kvActiveTokensSessions: 'Active Tokens / Sessions', kvProcessIl: 'Process Integrity Level', kvUptime: 'Uptime',
    yesText: 'Yes', noText: 'No', ilHigh: 'High-IL (Admin)', ilMedium: 'Medium-IL (Standard)',
  }
};

let curLang = (localStorage.getItem('cmcp_lang') || ((navigator.language || '').toLowerCase().startsWith('zh') ? 'zh' : 'en'));
if (!I18N[curLang]) curLang = 'zh';
let curTab = 'overview';

let curSettings = null;
let curEnv = null;
let curOverview = null;
let curAuditRecent = null;
let curApprovals = [];
let curGroupsMeta = { groups: [], modules: ['file','search','shell','worker','gui','upstream'], toolsByModule: {}, modelPools: [], reservedPaths: [] };
let curWorkerOverview = null;
let curStrategy = { items: [], knownMethods: ['uia_invoke','uia_value','bg_message','physical_click','ocr_fallback'] };
let draftGroups = [];
let draftChannels = [];
let draftWorkerPolicy = {
  disabledChannels: [],
  disabledModels: {},
  globalDisabledModelPatterns: [],
  discoveredModelsCache: {},
  lastModelRefreshUtc: null,
  tiers: []
};

const ICONS = {
  pause: '<rect x="6" y="4" width="4" height="16" rx="1"/><rect x="14" y="4" width="4" height="16" rx="1"/>',
  play: '<polygon points="6,4 20,12 6,20"/>',
  refresh: '<path d="M21 12a9 9 0 0 1-15.4 6.4L3 16"/><path d="M3 12a9 9 0 0 1 15.4-6.4L21 8"/><polyline points="21 3 21 8 16 8"/><polyline points="3 21 3 16 8 16"/>',
  alert: '<path d="M10.3 3.9L1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z"/><line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/>',
  check: '<polyline points="20 6 9 17 4 12"/>',
  x: '<path d="M18 6L6 18"/><path d="M6 6l12 12"/>',
  copy: '<rect x="9" y="9" width="13" height="13" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/>',
  arrowUp: '<path d="M12 19V5"/><polyline points="5 12 12 5 19 12"/>',
  arrowDown: '<path d="M12 5v14"/><polyline points="19 12 12 19 5 12"/>',
  lock: '<rect x="5" y="11" width="14" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>',
  chevronRight: '<polyline points="9 18 15 12 9 6"/>',
  plus: '<line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/>',
};
const TAB_TITLE_KEYS = {
  overview: 'tabOverview',
  groups: 'tabGroups',
  models: 'tabModels',
  strategy: 'tabStrategy',
  logs: 'tabLogs',
  jobs: 'tabJobs',
  settings: 'tabSettings',
};
function svgIcon(name, size = 16) {
  const body = ICONS[name] || '';
  const cls = size >= 18 ? 'icon icon-md' : 'icon';
  return `<svg class="${cls}" viewBox="0 0 24 24" aria-hidden="true">${body}</svg>`;
}
function setBtnLabel(el, text) {
  if (!el) return;
  const lbl = el.querySelector('.btn-label');
  if (lbl) lbl.textContent = text;
  else el.textContent = text;
  el.setAttribute('title', text);
}

function t(k) { return (I18N[curLang] && I18N[curLang][k]) || (I18N.zh && I18N.zh[k]) || k; }
function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c])); }
function fmtNum(n) {
  const v = Number(n ?? 0);
  return Number.isFinite(v) ? v.toLocaleString() : '0';
}
function toast(msg, isError = false) {
  const el = document.getElementById('toast');
  if (!el) return;
  el.textContent = msg;
  el.classList.toggle('error', !!isError);
  el.classList.add('show');
  clearTimeout(window.__t);
  window.__t = setTimeout(() => el.classList.remove('show'), 3000);
}
async function api(path, opts = {}) {
  const res = await fetch(path, {
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', ...(opts.headers || {}) },
    ...opts
  });
  if (res.status === 401 && !path.startsWith('/api/admin/auth/')) {
    await checkAdminAuth(true);
    throw new Error('401 admin_auth_required');
  }
  if (!res.ok) {
    const txt = await res.text();
    throw new Error(`${res.status} ${txt || res.statusText}`);
  }
  return res.json();
}

let curAuthStatus = null;
let authMode = 'login';
async function checkAdminAuth(forceShow = false) {
  try {
    const res = await fetch('/api/admin/auth/status', { credentials: 'same-origin' });
    if (!res.ok) return false;
    curAuthStatus = await res.json();
    const btnLogout = document.getElementById('btnLogout');
    if (btnLogout) btnLogout.classList.toggle('hide', !curAuthStatus.authenticated);
    const btnAdminAuth = document.getElementById('btnAdminAuth');
    if (btnAdminAuth) {
      const showHeaderAuth = !curAuthStatus.authenticated;
      btnAdminAuth.classList.toggle('hide', !showHeaderAuth);
      const authLabel = curAuthStatus.initialized
        ? (curLang === 'zh' ? '管理员登录' : t('btnLogin'))
        : t('btnInitAdminShort');
      setBtnLabel(btnAdminAuth, authLabel);
    }
    const setupBox = document.getElementById('adminSetupBox');
    const pwBox = document.getElementById('adminPasswordBox');
    if (setupBox && pwBox) {
      setupBox.classList.toggle('hide', !!curAuthStatus.initialized);
      pwBox.classList.toggle('hide', !curAuthStatus.initialized);
    }
    const autoPromptSetup = !curAuthStatus.initialized && !sessionStorage.getItem('cmcp_skip_setup');
    const needAuth = (!curAuthStatus.authenticated && (curAuthStatus.authRequired || forceShow || autoPromptSetup));
    const overlay = document.getElementById('authOverlay');
    if (!needAuth) {
      overlay.classList.add('hide');
      return true;
    }
    authMode = curAuthStatus.initialized ? 'login' : 'setup';
    const zh = curLang === 'zh';
    document.getElementById('authTitle').textContent = authMode === 'setup'
      ? (zh ? '初始化管理员账号' : 'Initialize Admin Account')
      : (zh ? 'ComputerMcp 管理员登录' : t('authTitleLogin'));
    document.getElementById('authSub').textContent = authMode === 'setup'
      ? (zh ? '首次使用请创建单管理员密码（PBKDF2-SHA256 哈希存储）' : t('adminSetupHint'))
      : (zh ? '请输入管理员账号与密码以访问控制台（与 MCP Bearer Token 严格隔离）' : t('authSubLogin'));
    document.getElementById('authConfirmWrap').classList.toggle('hide', authMode !== 'setup');
    document.getElementById('authSubmitBtn').textContent = authMode === 'setup'
      ? (zh ? '创建并进入' : t('btnInitAdmin'))
      : t('btnLogin');
    const skipBtn = document.getElementById('authSkipBtn');
    if (skipBtn) {
      skipBtn.classList.toggle('hide', !!curAuthStatus.authRequired);
      skipBtn.textContent = authMode === 'setup'
        ? (zh ? '暂不设置，先进入控制台' : t('btnSkipSetup'))
        : t('btnCancel');
    }
    document.getElementById('authErr').textContent = '';
    overlay.classList.remove('hide');
    return false;
  } catch {
    return false;
  }
}
async function submitAuthForm(ev) {
  ev.preventDefault();
  const username = document.getElementById('authUser').value.trim();
  const password = document.getElementById('authPass').value;
  const errEl = document.getElementById('authErr');
  errEl.textContent = '';
  if (authMode === 'setup') {
    const confirmPw = document.getElementById('authPassConfirm').value;
    if (password !== confirmPw) { errEl.textContent = '两次输入的密码不一致'; return; }
  }
  const endpoint = authMode === 'setup' ? '/api/admin/auth/setup' : '/api/admin/auth/login';
  try {
    const res = await fetch(endpoint, {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ username, password })
    });
    const data = await res.json().catch(() => ({}));
    if (!res.ok) { errEl.textContent = data.error || `请求失败 (${res.status})`; return; }
    document.getElementById('authPass').value = '';
    document.getElementById('authPassConfirm').value = '';
    document.getElementById('authOverlay').classList.add('hide');
    await refreshAll();
  } catch (e) {
    errEl.textContent = e.message;
  }
}
function skipAuthOverlay() {
  if (!curAuthStatus || curAuthStatus.authRequired) return;
  if (!curAuthStatus.initialized) sessionStorage.setItem('cmcp_skip_setup', '1');
  document.getElementById('authOverlay').classList.add('hide');
  refreshAll();
}
async function doLogout() {
  try {
    await fetch('/api/admin/auth/logout', { method: 'POST', credentials: 'same-origin' });
  } catch {}
  await checkAdminAuth(true);
}
async function saveSecuritySettings() {
  const roots = document.getElementById('optTrustedWorkspaceRoots').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
  const denyPaths = document.getElementById('optSensitiveReadDenyPaths').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
  await quickPatch({
    requireLoginOnLoopback: document.getElementById('optRequireLoginOnLoopback').checked,
    trustedWorkspaceRoots: roots,
    egressDlpEnabled: document.getElementById('optEgressDlpEnabled').checked,
    sensitiveReadDenyPaths: denyPaths
  });
}
async function changeAdminPassword() {
  const currentPassword = document.getElementById('pwCurrent').value;
  const newPassword = document.getElementById('pwNew').value;
  if (!currentPassword || !newPassword) { toast('请填写当前密码和新密码', true); return; }
  try {
    await api('/api/admin/auth/password', { method: 'POST', body: JSON.stringify({ currentPassword, newPassword }) });
    document.getElementById('pwCurrent').value = '';
    document.getElementById('pwNew').value = '';
    toast('管理员密码已更新，其他会话已失效');
    await checkAdminAuth();
  } catch (e) { toast('更新密码失败: ' + e.message, true); }
}
function toggleGroupsImportBox() { document.getElementById('groupsImportBox').classList.toggle('hide'); }
async function exportGroupsJson() {
  try {
    const data = await api('/api/groups/export');
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'endpoint-groups.json'; a.click(); URL.revokeObjectURL(a.href);
    toast('已导出 endpoint-groups.json');
  } catch (e) { toast('导出失败: ' + e.message, true); }
}
async function importGroupsJson() {
  try {
    const raw = document.getElementById('groupsImportText').value.trim();
    const parsed = JSON.parse(raw);
    const replace = document.getElementById('groupsImportReplace').checked;
    const res = await api('/api/groups/import', { method: 'POST', body: JSON.stringify({ groups: parsed, replace }) });
    toast(`已导入 ${res.imported ?? 0} 个分组`);
    toggleGroupsImportBox();
    await loadGroups();
  } catch (e) { toast('导入失败: ' + e.message, true); }
}
function togglePoolsImportBox() { document.getElementById('poolsImportBox').classList.toggle('hide'); }
async function exportPoolsJson() {
  try {
    const data = await api('/api/workers/pools/export');
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'model-pools.json'; a.click(); URL.revokeObjectURL(a.href);
    toast('已导出 model-pools.json');
  } catch (e) { toast('导出失败: ' + e.message, true); }
}
async function importPoolsJson() {
  try {
    const raw = document.getElementById('poolsImportText').value.trim();
    const parsed = JSON.parse(raw);
    const replace = document.getElementById('poolsImportReplace').checked;
    const res = await api('/api/workers/pools/import', { method: 'POST', body: JSON.stringify({ pools: parsed, replace }) });
    toast(`已导入 ${res.imported ?? 0} 个模型池`);
    togglePoolsImportBox();
    await loadWorkerOverview();
  } catch (e) { toast('导入失败: ' + e.message, true); }
}
async function copyText(text, btnEl = null) {
  let ok = false;
  try {
    await navigator.clipboard.writeText(text);
    toast(t('copiedText') + text);
    ok = true;
  } catch {
    prompt(t('copyPrompt'), text);
  }
  if (ok && btnEl) {
    if (!btnEl.dataset.copying) {
      btnEl._origHtml = btnEl.innerHTML;
      btnEl.dataset.copying = '1';
    }
    btnEl.innerHTML = `${svgIcon('check', 16)}<span class="btn-label">${esc(t('btnCopied'))}</span>`;
    clearTimeout(btnEl._copyTimer);
    btnEl._copyTimer = setTimeout(() => {
      if (btnEl._origHtml) btnEl.innerHTML = btnEl._origHtml;
      delete btnEl.dataset.copying;
    }, 1600);
  }
}

function applyI18n() {
  document.documentElement.lang = curLang === 'zh' ? 'zh-CN' : 'en';
  document.title = t('title');
  document.querySelectorAll('[data-i18n]').forEach(el => {
    const k = el.getAttribute('data-i18n');
    if (k) el.textContent = t(k);
  });
  document.querySelectorAll('[data-i18n-placeholder]').forEach(el => {
    const k = el.getAttribute('data-i18n-placeholder');
    if (k) el.setAttribute('placeholder', t(k));
  });
  document.querySelectorAll('[data-i18n-title]').forEach(el => {
    const k = el.getAttribute('data-i18n-title');
    if (k) el.setAttribute('title', t(k));
  });
  const bl = document.getElementById('btnLang');
  if (bl) setBtnLabel(bl, curLang === 'zh' ? 'EN' : '中文');
  const titleKey = TAB_TITLE_KEYS[curTab] || 'tabOverview';
  const topTitle = document.getElementById('topbarTitle');
  if (topTitle) {
    topTitle.setAttribute('data-i18n', titleKey);
    topTitle.textContent = t(titleKey);
  }
  document.querySelectorAll('.sidebar-nav .tab-btn').forEach(btn => {
    const key = TAB_TITLE_KEYS[btn.dataset.tab];
    if (key) btn.setAttribute('title', t(key));
  });
  const btnRefresh = document.getElementById('btnRefresh');
  if (btnRefresh) btnRefresh.setAttribute('title', t('btnRefresh'));
  const btnLogout = document.getElementById('btnLogout');
  if (btnLogout) btnLogout.setAttribute('title', t('btnLogout'));
  if (curSettings) updateHeaderState();
}
function toggleLang() {
  curLang = curLang === 'zh' ? 'en' : 'zh';
  localStorage.setItem('cmcp_lang', curLang);
  applyI18n();
  renderApprovals();
  if (curOverview) renderOverviewData(curOverview);
  if (curAuditRecent) renderAuditRecentData(curAuditRecent);
  renderGroups();
  renderPools();
  renderWorkers();
  renderStrategyTable();
  renderEnv();
  renderNotifyChannels();
  refreshWebPushStatus();
  renderIcons();
  if (curLogsData) renderLogs(curLogsData);
  renderJobs();
  renderSpawnedProcs();
}
function toggleSidebarCollapse() {
  const shell = document.getElementById('appShell');
  if (!shell) return;
  const collapsed = shell.classList.toggle('sidebar-collapsed');
  localStorage.setItem('cmcp_sidebar_collapsed', collapsed ? '1' : '0');
  const btn = document.getElementById('btnSidebarCollapse');
  if (btn) btn.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
}
function openMobileSidebar() {
  const shell = document.getElementById('appShell');
  if (!shell) return;
  shell.classList.add('sidebar-open');
  const btn = document.getElementById('btnMobileMenu');
  if (btn) btn.setAttribute('aria-expanded', 'true');
}
function closeMobileSidebar() {
  const shell = document.getElementById('appShell');
  if (!shell) return;
  shell.classList.remove('sidebar-open');
  const btn = document.getElementById('btnMobileMenu');
  if (btn) btn.setAttribute('aria-expanded', 'false');
}
function initShell() {
  const shell = document.getElementById('appShell');
  const collapsed = localStorage.getItem('cmcp_sidebar_collapsed') === '1';
  if (shell && collapsed) {
    shell.classList.add('sidebar-collapsed');
    const btn = document.getElementById('btnSidebarCollapse');
    if (btn) btn.setAttribute('aria-expanded', 'false');
  }
  document.addEventListener('keydown', (ev) => {
    if (ev.key === 'Escape') closeMobileSidebar();
  });
}
function switchTab(name) {
  curTab = name;
  document.querySelectorAll('.tab-btn').forEach(b => {
    const active = b.dataset.tab === name;
    b.classList.toggle('active', active);
    b.setAttribute('aria-selected', active ? 'true' : 'false');
  });
  document.querySelectorAll('.tab-pane').forEach(p => p.classList.toggle('active', p.id === 'pane-' + name));
  const titleKey = TAB_TITLE_KEYS[name] || 'tabOverview';
  const topTitle = document.getElementById('topbarTitle');
  if (topTitle) {
    topTitle.setAttribute('data-i18n', titleKey);
    topTitle.textContent = t(titleKey);
  }
  closeMobileSidebar();
  if (name === 'groups') loadGroups();
  if (name === 'models') loadWorkerOverview();
  if (name === 'strategy') loadStrategy();
  if (name === 'logs') loadLogs();
  if (name === 'jobs') refreshJobsPane();
  if (name === 'settings') { loadIcons(); refreshWebPushStatus(); }
  if (name === 'overview') { loadOverview(); loadAuditRecent(); loadApprovals(); }
}

function updateHeaderState() {
  const paused = !!curSettings?.paused;
  const dot = document.getElementById('hdrDot');
  const st = document.getElementById('hdrState');
  const bp = document.getElementById('btnPause');
  const bpIcon = document.getElementById('btnPauseIcon');
  if (dot) dot.className = 'brand-dot' + (paused ? ' paused' : '');
  if (st) { st.textContent = paused ? t('statePaused') : t('stateRunning'); st.className = 'badge ' + (paused ? 'warn' : 'ok'); }
  if (bp) {
    const label = paused ? t('btnResume') : t('btnPause');
    setBtnLabel(bp, label);
    bp.setAttribute('aria-label', label);
    bp.className = 'btn small ' + (paused ? 'primary' : 'warn');
  }
  if (bpIcon) bpIcon.innerHTML = svgIcon(paused ? 'play' : 'pause', 16);
}

// -------- Overview & Approvals & Audit --------
function renderApprovals() {
  const pending = (curApprovals || []).filter(i => i && i.status === 'pending');
  const card = document.getElementById('approvalsCard');
  const emptyBar = document.getElementById('approvalsEmptyBar');
  const activeWrap = document.getElementById('approvalsActiveWrap');
  const badge = document.getElementById('approvalPendingCount');
  const tabBadge = document.getElementById('tabApprovalBadge');
  const hasPending = pending.length > 0;

  if (card) {
    card.classList.toggle('approvals-empty', !hasPending);
    card.classList.toggle('has-pending', hasPending);
  }
  if (emptyBar) emptyBar.classList.toggle('hide', hasPending);
  if (activeWrap) activeWrap.classList.toggle('hide', !hasPending);
  if (badge) { badge.textContent = pending.length; badge.className = 'badge ' + (hasPending ? 'warn' : ''); }
  if (tabBadge) {
    tabBadge.textContent = pending.length;
    tabBadge.className = hasPending ? 'badge warn' : 'badge hide';
  }
  const tbody = document.querySelector('#approvalsTable tbody');
  if (!tbody) return;
  if (!hasPending) {
    tbody.innerHTML = `<tr><td colspan="7" class="muted">${esc(t('noPendingApprovals'))}</td></tr>`;
    return;
  }
  tbody.innerHTML = pending.map(item => {
    const src = [item.callerClient, item.endpointGroup ? `(${item.endpointGroup})` : ''].filter(Boolean).join(' ') || '-';
    const rawTarget = String(item.target || '');
    const preview = rawTarget.length > 84 ? rawTarget.slice(0, 84) + '...' : rawTarget;
    const exp = item.expiresAtUtc ? new Date(item.expiresAtUtc).toLocaleTimeString() : '-';
    return `<tr>
      <td><code>${esc(item.id)}</code></td>
      <td><span class="badge info">${esc(src)}</span></td>
      <td><span class="badge warn">${esc(item.riskLabel)}</span></td>
      <td><code>${esc(item.tool)}</code></td>
      <td class="cell-trunc" title="${esc(rawTarget)}"><code>${esc(preview)}</code></td>
      <td class="mono muted">${esc(exp)}</td>
      <td class="col-act"><div class="approval-actions">
        <button type="button" class="btn primary small" onclick="decideApproval('${esc(item.id)}', true)">${esc(t('btnApprove'))}</button>
        <button type="button" class="btn danger small" onclick="decideApproval('${esc(item.id)}', false)">${esc(t('btnDeny'))}</button>
      </div></td>
    </tr>`;
  }).join('');
}
async function loadApprovals() {
  try { curApprovals = (await api('/api/approvals')).items || []; renderApprovals(); } catch {}
}
async function decideApproval(id, approve) {
  try {
    await api(`/api/approvals/${encodeURIComponent(id)}/decide`, { method: 'POST', body: JSON.stringify({ approve: !!approve }) });
    toast(approve ? t('approvalApproved') : t('approvalDenied'));
    await loadApprovals();
  } catch (e) { toast(t('approvalFailed') + e.message, true); }
}

function renderOverviewData(data) {
  const health = data.health || {};
  const tok = data.tokens || {};
  const totals = tok.totals || {};
  const schema = tok.schemaOverhead || {};

  document.getElementById('hdrVersion').textContent = 'v' + (health.version || '__CMCP_VERSION__');
  const il = document.getElementById('hdrIl');
  il.textContent = data.elevated ? 'High-IL' : 'Medium-IL';
  il.className = 'badge ' + (data.elevated ? 'warn' : 'ok');

  document.getElementById('kpiCalls').textContent = fmtNum(totals.calls ?? 0);
  const errEl = document.getElementById('kpiErrors');
  errEl.textContent = fmtNum(totals.errors ?? 0);
  errEl.className = 'val ' + ((totals.errors ?? 0) > 0 ? 'bad' : '');
  document.getElementById('kpiTotalTok').textContent = fmtNum(totals.totalTokens ?? 0);
  document.getElementById('kpiSavedTok').textContent = fmtNum(totals.savedImageTokens ?? 0);
  const schemaEl = document.getElementById('kpiSchemaTok');
  if (schemaEl) {
    schemaEl.innerHTML = `${esc(fmtNum(schema.totalEstimatedTokens ?? 0))}<span class="val-unit">${esc(schema.context200kPercent ?? 0)}%</span>`;
  }
  document.getElementById('metricsUpdated').textContent = t('updatedAt') + new Date().toLocaleTimeString();

  const groups = data.groups || [];
  const ovGrpBody = document.querySelector('#ovGroupsTable tbody');
  if (ovGrpBody) {
    ovGrpBody.innerHTML = groups.map(g => {
      const url = `${location.origin}${g.path}`;
      const mods = (g.enabledModules || []).map(m => `<span class="tag-quiet">${esc(m)}</span>`).join(' ');
      const stDot = g.enabled ? 'ok' : 'bad';
      const stText = g.enabled ? t('statusEnabled') : t('statusDisabled');
      const guard = g.safetyGuardEnabled === false ? ` <span class="badge bad">${esc(t('statusGuardOff'))}</span>` : '';
      return `<tr>
        <td><code>${esc(g.path)}</code></td>
        <td class="cell-nowrap">${esc(g.name)}</td>
        <td><div class="chip-row">${mods || '<span class="muted">-</span>'}</div></td>
        <td><span class="cell-status"><span class="status-dot ${stDot}" aria-hidden="true"></span><span>${esc(stText)}</span></span>${guard}</td>
        <td class="col-act"><button type="button" class="btn small" onclick="copyText('${esc(url)}', this)">${svgIcon('copy', 16)}<span class="btn-label">${esc(t('btnCopyUrl'))}</span></button></td>
      </tr>`;
    }).join('') || '<tr><td colspan="5" class="muted">-</td></tr>';
  }

  const routes = Object.entries(health.routes || {});
  document.querySelector('#routesTable tbody').innerHTML = routes.map(([p, r]) => {
    const dotCls = r.state === 'connected' ? 'ok' : (r.state === 'disabled' ? 'warn' : 'bad');
    return `<tr>
      <td><code>${esc(p)}</code></td>
      <td class="mono">${esc(r.id)}</td>
      <td class="muted">${esc(r.mode)}</td>
      <td><span class="cell-status"><span class="status-dot ${dotCls}" aria-hidden="true"></span><span>${esc(r.state)}</span></span></td>
    </tr>`;
  }).join('') || `<tr><td colspan="4" class="muted">${esc(t('noneText'))}</td></tr>`;

  const byRoute = Object.entries(tok.byRoute || {});
  document.querySelector('#routeTokTable tbody').innerHTML = byRoute.map(([p, r]) =>
    `<tr>
      <td><code>${esc(p)}</code></td>
      <td class="num">${esc(fmtNum(r.calls ?? 0))}</td>
      <td class="num muted">${esc(fmtNum(r.inputTokens ?? 0))} / ${esc(fmtNum(r.outputTextTokens ?? 0))} / ${esc(fmtNum(r.outputImageTokens ?? 0))}</td>
      <td class="num cell-ok">${esc(fmtNum(r.savedImageTokens ?? 0))}</td>
    </tr>`
  ).join('') || `<tr><td colspan="4" class="muted">${esc(t('noCalls'))}</td></tr>`;

  const oauth = data.oauth || {};
  window._qcBaseUrl = (health.externalUrl || location.origin || 'http://127.0.0.1:8090').replace(/\/+$/, '');
  window._qcRoutePath = health.computerRoutePath || '/computer';
  renderQuickConnect();
  const authInfo = document.getElementById('authNetInfo');
  if (authInfo) {
    authInfo.innerHTML = [
      [t('kvListen'), health.listen],
      [t('kvExternalUrl'), health.externalUrl],
      [t('kvOauthConfigured'), oauth.passwordConfigured ? t('yesText') : t('noText')],
      [t('kvOauthClients'), oauth.registeredClients ?? 0],
      [t('kvActiveTokensSessions'), `${oauth.activeTokens ?? 0} / ${oauth.activeSessions ?? 0}`],
      [t('kvProcessIl'), data.elevated ? t('ilHigh') : t('ilMedium')],
      [t('kvUptime'), `${health.uptimeSec ?? 0}s`],
    ].map(([k, v]) => `<div class="kv-row"><span class="kv-k">${esc(k)}</span><code>${esc(v)}</code></div>`).join('');
  }
}

async function loadOverview() {
  try {
    const data = await api('/api/overview');
    curOverview = data;
    renderOverviewData(data);
  } catch {}
}

let _qcClient = 'gemini';
function setQuickConnectClient(client) {
  _qcClient = client;
  for (const k of ['gemini', 'claude', 'cursor']) {
    const btn = document.getElementById('qcBtn' + k[0].toUpperCase() + k.slice(1));
    if (btn) {
      const isAct = k === client;
      btn.classList.toggle('active', isAct);
      btn.setAttribute('aria-selected', isAct ? 'true' : 'false');
    }
  }
  renderQuickConnect();
}
function buildQuickConnectSnippet(client) {
  const base = (window._qcBaseUrl || location.origin || 'http://127.0.0.1:8090').replace(/\/+$/, '');
  const routePath = '/' + String(window._qcRoutePath || '/computer').replace(/^\/+/, '');
  const url = base + routePath;
  if (client === 'gemini') {
    return JSON.stringify({ mcpServers: { 'computer-mcp': { httpUrl: url } } }, null, 2);
  }
  if (client === 'claude') {
    return `claude mcp add --transport http computer-mcp "${url}"`;
  }
  return JSON.stringify({ mcpServers: { 'computer-mcp': { url } } }, null, 2);
}
function renderQuickConnect() {
  const el = document.getElementById('quickConnectCode');
  if (el) el.textContent = buildQuickConnectSnippet(_qcClient);
}
function copyQuickConnect() {
  const btn = document.getElementById('qcCopyBtn');
  copyText(buildQuickConnectSnippet(_qcClient), btn);
}

function renderAuditRecentData(data) {
  const badges = document.getElementById('auditSummaryBadges');
  if (badges) {
    badges.innerHTML =
      `<span class="meta-stat">${esc(t('auditTotal'))} ${esc(data.total ?? 0)}</span>` +
      `<span class="meta-stat"><span class="status-dot ${(data.errors ?? 0) > 0 ? 'bad' : ''}" aria-hidden="true"></span>${esc(t('auditErrors'))} ${esc(data.errors ?? 0)}</span>` +
      `<span class="meta-stat"><span class="status-dot ${(data.blocked ?? 0) > 0 ? 'warn' : ''}" aria-hidden="true"></span>${esc(t('auditBlocked'))} ${esc(data.blocked ?? 0)}</span>`;
  }
  const tbody = document.querySelector('#auditTable tbody');
  if (!tbody) return;
  const items = data.items || [];
  tbody.innerHTML = items.length ? items.map(it => {
    const tm = it.ts ? new Date(it.ts).toLocaleTimeString() : '-';
    const detail = it.ok ? `${it.elapsedMs ?? 0}ms` : `${it.elapsedMs ?? 0}ms · ${it.error || 'error'}`;
    return `<tr>
      <td class="mono muted">${esc(tm)}</td>
      <td><code>${esc(it.tool || '-')}</code></td>
      <td><span class="cell-status"><span class="status-dot ${it.ok ? 'ok' : 'bad'}" aria-hidden="true"></span><span class="mono">${it.ok ? 'OK' : 'ERR'}</span></span></td>
      <td class="mono ${it.ok ? 'muted' : 'cell-err'} cell-trunc" title="${esc(detail)}">${esc(detail.slice(0, 120))}</td>
    </tr>`;
  }).join('') : `<tr><td colspan="4" class="muted">${esc(t('noAuditRecords'))}</td></tr>`;
}

async function loadAuditRecent() {
  try {
    const data = await api('/api/audit/recent?limit=30');
    curAuditRecent = data;
    renderAuditRecentData(data);
  } catch {}
}

// -------- Groups Tab --------
function cloneGroup(g) {
  return {
    path: g.path || '/custom',
    name: g.name || '',
    enabled: g.enabled !== false,
    enabledModules: Array.isArray(g.enabledModules) ? g.enabledModules.slice() : [],
    disabledTools: Array.isArray(g.disabledTools) ? g.disabledTools.slice() : [],
    safetyGuardEnabled: g.safetyGuardEnabled !== false,
    injectWorkspaceRules: g.injectWorkspaceRules !== false,
    allowedModelPools: Array.isArray(g.allowedModelPools) ? g.allowedModelPools.slice() : [],
    allowedReadRoots: Array.isArray(g.allowedReadRoots) ? g.allowedReadRoots.slice() : [],
  };
}
async function loadGroups() {
  try {
    curGroupsMeta = await api('/api/groups');
    draftGroups = (curGroupsMeta.groups || []).map(cloneGroup);
    renderGroups();
  } catch (e) { toast('加载分组失败: ' + e.message, true); }
}
function openNewGroupForm() { document.getElementById('newGroupBox').classList.remove('hide'); }
function closeNewGroupForm() { document.getElementById('newGroupBox').classList.add('hide'); }
function applyNewGroupPreset() {}
async function createGroup() {
  let path = (document.getElementById('newGrpPath').value || '').trim();
  if (!path.startsWith('/')) path = '/' + path;
  const name = (document.getElementById('newGrpName').value || '').trim() || path.slice(1);
  const preset = document.getElementById('newGrpPreset').value;
  const presetMods = {
    full: ['file','search','shell','worker','gui','upstream'],
    code: ['file','search','shell','worker'],
    gui: ['gui'],
    readonly: ['file','search'],
  }[preset] || ['file','search','shell','worker','gui','upstream'];
  try {
    await api('/api/groups', {
      method: 'POST',
      body: JSON.stringify({
        path, name, enabled: true, enabledModules: presetMods,
        disabledTools: [], safetyGuardEnabled: true, injectWorkspaceRules: true,
        allowedModelPools: [], allowedReadRoots: []
      })
    });
    closeNewGroupForm();
    document.getElementById('newGrpPath').value = '';
    document.getElementById('newGrpName').value = '';
    toast('已创建分组 ' + path);
    await loadGroups();
    await loadOverview();
  } catch (e) { toast('创建失败: ' + e.message, true); }
}
function toggleGroupModule(idx, mod, checked, inputEl) {
  const g = draftGroups[idx]; if (!g) return;
  const set = new Set((g.enabledModules || []).map(x => x.toLowerCase()));
  if (checked) set.add(mod); else set.delete(mod);
  g.enabledModules = Array.from(set);
  if (inputEl && inputEl.parentElement) inputEl.parentElement.classList.toggle('checked', !!checked);
}
function toggleGroupPool(idx, poolName, checked, inputEl) {
  const g = draftGroups[idx]; if (!g) return;
  const set = new Set((g.allowedModelPools || []).map(x => x.toLowerCase()));
  if (checked) set.add(poolName.toLowerCase()); else set.delete(poolName.toLowerCase());
  g.allowedModelPools = Array.from(set);
  if (inputEl && inputEl.parentElement) inputEl.parentElement.classList.toggle('checked', !!checked);
}
function updateGroupField(idx, field, val) {
  if (!draftGroups[idx]) return;
  draftGroups[idx][field] = val;
  if (field === 'safetyGuardEnabled' || field === 'enabled') renderGroups();
}
async function saveGroup(idx) {
  const g = draftGroups[idx]; if (!g) return;
  const disEl = document.getElementById(`grp-dis-${idx}`);
  if (disEl) {
    g.disabledTools = disEl.value.split(',').map(x => x.trim()).filter(Boolean);
  }
  try {
    await api(`/api/groups/${encodeURIComponent(g.path.replace(/^\/+/, ''))}`, {
      method: 'PUT',
      body: JSON.stringify(g)
    });
    toast(`分组 ${g.path} 已保存并生效`);
    await loadGroups();
    await loadOverview();
  } catch (e) { toast('保存失败: ' + e.message, true); }
}
async function deleteGroup(path) {
  if (!confirm(`确认删除端点分组 ${path} ？`)) return;
  try {
    await api(`/api/groups/${encodeURIComponent(path.replace(/^\/+/, ''))}`, { method: 'DELETE' });
    toast(`已删除分组 ${path}`);
    await loadGroups();
    await loadOverview();
  } catch (e) { toast('删除失败: ' + e.message, true); }
}
function renderGroups() {
  const wrap = document.getElementById('groupsList');
  if (!wrap) return;
  const allMods = curGroupsMeta.modules || ['file','search','shell','worker','gui','upstream'];
  const pools = curGroupsMeta.modelPools || [];
  wrap.innerHTML = draftGroups.map((g, idx) => {
    const fullUrl = `${location.origin}${g.path}`;
    const isDefault = g.path === '/computer';
    const modChecks = allMods.map(m => {
      const chk = (g.enabledModules || []).some(x => x.toLowerCase() === m.toLowerCase());
      return `<label class="check-pill chip-toggle ${chk ? 'checked' : ''}"><input type="checkbox" ${chk ? 'checked' : ''} onchange="toggleGroupModule(${idx},'${esc(m)}',this.checked,this)" /><span class="mono">${esc(m)}</span></label>`;
    }).join('');
    const poolChecks = pools.length ? pools.map(p => {
      const chk = (g.allowedModelPools || []).some(x => x.toLowerCase() === String(p.name).toLowerCase());
      return `<label class="check-pill chip-toggle ${chk ? 'checked' : ''}"><input type="checkbox" ${chk ? 'checked' : ''} onchange="toggleGroupPool(${idx},'${esc(p.name)}',this.checked,this)" /><span class="mono">${esc(p.name)}</span></label>`;
    }).join('') : `<span class="muted">${esc(t('noPools'))}</span>`;
    const warnHtml = g.safetyGuardEnabled === false
      ? `<div class="warn-box">${svgIcon('alert', 16)}<span>${esc(t('safetyGuardWarning'))}</span></div>`
      : '';
    return `<div class="group-card ${g.enabled ? '' : 'disabled'}">
      <div class="domain-card-head">
        <div class="domain-card-identity">
          <input type="checkbox" ${g.enabled ? 'checked' : ''} onchange="updateGroupField(${idx},'enabled',this.checked)" aria-label="${esc(t('statusEnabled'))}" title="${esc(t('statusEnabled'))}" />
          <code>${esc(g.path)}</code>
          <input type="text" class="group-name-input" value="${esc(g.name)}" oninput="updateGroupField(${idx},'name',this.value)" aria-label="${esc(t('lblGroupName'))}" />
          ${isDefault ? `<span class="badge info">${esc(t('badgeDefaultEndpoint'))}</span>` : ''}
        </div>
        <div class="actions">
          <button type="button" class="btn small" onclick="copyText('${esc(fullUrl)}', this)">${svgIcon('copy', 16)}<span class="btn-label">${esc(t('btnCopyUrl'))}</span></button>
          <button type="button" class="btn primary small" onclick="saveGroup(${idx})">${esc(t('btnSave'))}</button>
          ${isDefault ? '' : `<button type="button" class="btn danger small" onclick="deleteGroup('${esc(g.path)}')">${esc(t('btnDelete'))}</button>`}
        </div>
      </div>
      <div class="field">
        <label>${esc(t('lblEnabledModules'))}</label>
        <div class="chip-row">${modChecks}</div>
      </div>
      <div class="field-grid">
        <div class="field">
          <label for="grp-dis-${idx}">${esc(t('lblDisabledTools'))}</label>
          <input id="grp-dis-${idx}" type="text" value="${esc((g.disabledTools || []).join(', '))}" placeholder="e.g. fs_ops, run_cmd" />
        </div>
        <div class="field">
          <label>${esc(t('lblSafetyAndRules'))}</label>
          <div class="chip-row">
            <label class="check-pill chip-toggle ${g.safetyGuardEnabled !== false ? 'checked' : ''}"><input type="checkbox" ${g.safetyGuardEnabled !== false ? 'checked' : ''} onchange="updateGroupField(${idx},'safetyGuardEnabled',this.checked)" /><span>${esc(t('lblSafetyGuard'))}</span></label>
            <label class="check-pill chip-toggle ${g.injectWorkspaceRules !== false ? 'checked' : ''}"><input type="checkbox" ${g.injectWorkspaceRules !== false ? 'checked' : ''} onchange="updateGroupField(${idx},'injectWorkspaceRules',this.checked)" /><span>${esc(t('lblInjectRules'))}</span></label>
          </div>
        </div>
        <div class="field">
          <label>${esc(t('lblAllowedPools'))}</label>
          <div class="chip-row">${poolChecks}</div>
        </div>
      </div>
      ${warnHtml}
    </div>`;
  }).join('') || `<div class="muted">${esc(t('noGroups'))}</div>`;
}

// -------- Models & Pools Tab --------
function defaultWorkerTiers() {
  return [
    { name: 'coding', description: '主力编码', targets: [{ channel: 'agy', model: null }, { channel: 'dsh', model: null }, { channel: 'opencode', model: null }, { channel: 'claude', model: null }] },
    { name: 'deep', description: '深度推理', targets: [{ channel: 'agy', model: null }, { channel: 'claude', model: null }] },
    { name: 'free', description: '免费批处理', targets: [{ channel: 'dsh', model: null }, { channel: 'opencode', model: null }] }
  ];
}
function syncDraftWorkerPolicy(policy) {
  const p = policy || {};
  const dm = {};
  for (const [k, v] of Object.entries(p.disabledModels || {})) dm[String(k).toLowerCase()] = Array.isArray(v) ? v.slice() : [];
  const cache = {};
  for (const [k, v] of Object.entries(p.discoveredModelsCache || {})) cache[String(k).toLowerCase()] = Array.isArray(v) ? v.slice() : [];
  const rawTiers = (Array.isArray(p.tiers) && p.tiers.length) ? p.tiers : defaultWorkerTiers();
  draftWorkerPolicy = {
    disabledChannels: Array.isArray(p.disabledChannels) ? p.disabledChannels.map(x => String(x).toLowerCase()) : [],
    disabledModels: dm,
    globalDisabledModelPatterns: Array.isArray(p.globalDisabledModelPatterns) ? p.globalDisabledModelPatterns.slice() : [],
    discoveredModelsCache: cache,
    lastModelRefreshUtc: p.lastModelRefreshUtc || null,
    tiers: rawTiers.map(tr => ({
      name: String(tr.name || '').trim().toLowerCase(),
      description: String(tr.description || '').trim(),
      targets: Array.isArray(tr.targets)
        ? tr.targets.filter(x => x && String(x.channel || '').trim()).map(x => ({ channel: String(x.channel).trim().toLowerCase(), model: x.model ? String(x.model).trim() : null }))
        : []
    }))
  };
  const inp = document.getElementById('optGlobalDisabledPatterns');
  if (inp) inp.value = draftWorkerPolicy.globalDisabledModelPatterns.join(', ');
  renderPools();
}
function openNewPoolForm() { document.getElementById('newPoolBox').classList.remove('hide'); }
function closeNewPoolForm() { document.getElementById('newPoolBox').classList.add('hide'); }
async function createPool() {
  const name = (document.getElementById('newPoolName').value || '').trim().toLowerCase();
  const description = (document.getElementById('newPoolDesc').value || '').trim();
  if (!name) { toast('请输入池名称', true); return; }
  try {
    await api('/api/workers/pools', { method: 'POST', body: JSON.stringify({ name, description, targets: [{ channel: 'dsh', model: null }] }) });
    closeNewPoolForm();
    document.getElementById('newPoolName').value = '';
    document.getElementById('newPoolDesc').value = '';
    toast(`已创建模型池 ${name}`);
    await loadWorkerOverview();
    await loadGroups();
  } catch (e) { toast('创建模型池失败: ' + e.message, true); }
}
async function savePool(idx) {
  const p = draftWorkerPolicy.tiers[idx]; if (!p) return;
  try {
    await api(`/api/workers/pools/${encodeURIComponent(p.name)}`, { method: 'PUT', body: JSON.stringify(p) });
    toast(`模型池 ${p.name} 已保存`);
    await loadWorkerOverview();
    await loadGroups();
  } catch (e) { toast('保存失败: ' + e.message, true); }
}
async function deletePool(idx) {
  const p = draftWorkerPolicy.tiers[idx]; if (!p) return;
  if (!confirm(`确认删除模型池 ${p.name} ？`)) return;
  try {
    await api(`/api/workers/pools/${encodeURIComponent(p.name)}`, { method: 'DELETE' });
    toast(`已删除模型池 ${p.name}`);
    await loadWorkerOverview();
    await loadGroups();
  } catch (e) { toast('删除失败: ' + e.message, true); }
}
function addPoolTarget(pIdx) {
  const p = draftWorkerPolicy.tiers[pIdx]; if (!p) return;
  p.targets.push({ channel: 'agy', model: null });
  renderPools();
}
function removePoolTarget(pIdx, tIdx) {
  const p = draftWorkerPolicy.tiers[pIdx]; if (!p) return;
  p.targets.splice(tIdx, 1);
  renderPools();
}
function movePoolTarget(pIdx, tIdx, dir) {
  const p = draftWorkerPolicy.tiers[pIdx]; if (!p) return;
  const next = tIdx + dir;
  if (next < 0 || next >= p.targets.length) return;
  const tmp = p.targets[tIdx];
  p.targets[tIdx] = p.targets[next];
  p.targets[next] = tmp;
  renderPools();
}
function updatePoolTarget(pIdx, tIdx, field, val) {
  const tgt = draftWorkerPolicy.tiers[pIdx]?.targets?.[tIdx]; if (!tgt) return;
  tgt[field] = field === 'model' ? (val.trim() || null) : val.trim().toLowerCase();
}
function renderPools() {
  const wrap = document.getElementById('poolsList');
  if (!wrap) return;
  const knownCh = ['agy','dsh','opencode','claude'];
  wrap.innerHTML = (draftWorkerPolicy.tiers || []).map((pool, pIdx) => {
    const isDef = ['coding','deep','free'].includes(pool.name);
    const rows = (pool.targets || []).map((tg, tIdx) => `
      <div class="target-row">
        <span class="target-idx">${tIdx + 1}</span>
        <select onchange="updatePoolTarget(${pIdx},${tIdx},'channel',this.value)" aria-label="Channel">
          ${knownCh.map(c => `<option value="${c}" ${tg.channel === c ? 'selected' : ''}>${c}</option>`).join('')}
        </select>
        <input type="text" value="${esc(tg.model || '')}" placeholder="${esc(t('phDefaultModelOpt'))}" oninput="updatePoolTarget(${pIdx},${tIdx},'model',this.value)" aria-label="Model" />
        <div class="icon-btn-group">
          <button type="button" class="btn icon-btn small" onclick="movePoolTarget(${pIdx},${tIdx},-1)" ${tIdx === 0 ? 'disabled' : ''} aria-label="${esc(t('ariaMoveUp'))}" title="${esc(t('ariaMoveUp'))}">${svgIcon('arrowUp', 16)}</button>
          <button type="button" class="btn icon-btn small" onclick="movePoolTarget(${pIdx},${tIdx},1)" ${tIdx === pool.targets.length - 1 ? 'disabled' : ''} aria-label="${esc(t('ariaMoveDown'))}" title="${esc(t('ariaMoveDown'))}">${svgIcon('arrowDown', 16)}</button>
          <button type="button" class="btn icon-btn danger small" onclick="removePoolTarget(${pIdx},${tIdx})" aria-label="${esc(t('ariaRemoveTarget'))}" title="${esc(t('ariaRemoveTarget'))}">${svgIcon('x', 16)}</button>
        </div>
      </div>`).join('');
    return `<div class="pool-card">
      <div class="domain-card-head">
        <div class="domain-card-identity">
          <code>${esc(pool.name)}</code>
          <input type="text" class="pool-desc-input" value="${esc(pool.description || '')}" placeholder="${esc(t('phPoolDescInline'))}" oninput="draftWorkerPolicy.tiers[${pIdx}].description = this.value" aria-label="${esc(t('lblPoolDesc'))}" />
          ${isDef ? `<span class="badge info">${esc(t('badgeDefaultPool'))}</span>` : `<span class="badge">${esc(t('badgeCustomPool'))}</span>`}
        </div>
        <div class="actions">
          <button type="button" class="btn small" onclick="addPoolTarget(${pIdx})">${svgIcon('plus', 16)}<span>${esc(t('btnAddTarget'))}</span></button>
          <button type="button" class="btn primary small" onclick="savePool(${pIdx})">${esc(t('btnSave'))}</button>
          <button type="button" class="btn danger small" onclick="deletePool(${pIdx})">${esc(t('btnDelete'))}</button>
        </div>
      </div>
      <div class="target-list">${rows || `<div class="muted">${esc(t('noTargetsHint'))}</div>`}</div>
    </div>`;
  }).join('');
}

function parsePatternInput(raw) {
  const seen = new Set(), out = [];
  for (const part of String(raw || '').split(',')) {
    const tr = part.trim(); if (!tr) continue;
    const k = tr.toLowerCase(); if (seen.has(k)) continue;
    seen.add(k); out.push(tr);
  }
  return out;
}
function matchesWildcard(value, pattern) {
  if (!value || !pattern) return false;
  const v = String(value).toLowerCase(), p = String(pattern).toLowerCase();
  if (!p.includes('*')) return v === p;
  const escPat = p.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*');
  return new RegExp(`^${escPat}$`, 'i').test(v);
}
function onGlobalPatternsInput() {
  const inp = document.getElementById('optGlobalDisabledPatterns');
  draftWorkerPolicy.globalDisabledModelPatterns = parsePatternInput(inp ? inp.value : '');
  renderWorkers();
}
function toggleWorkerChannel(ch, enabled) {
  const set = new Set(draftWorkerPolicy.disabledChannels);
  if (enabled) set.delete(ch); else set.add(ch);
  draftWorkerPolicy.disabledChannels = Array.from(set);
  renderWorkers();
}
function toggleWorkerModel(ch, mid, allowed) {
  const cur = Array.isArray(draftWorkerPolicy.disabledModels[ch]) ? draftWorkerPolicy.disabledModels[ch].slice() : [];
  const next = cur.filter(x => String(x).toLowerCase() !== mid.toLowerCase());
  if (!allowed) next.push(mid);
  if (next.length) draftWorkerPolicy.disabledModels[ch] = next; else delete draftWorkerPolicy.disabledModels[ch];
  renderWorkers();
}
function renderWorkers() {
  const routesEl = document.getElementById('workerUpstreamRoutes');
  const lastEl = document.getElementById('workerLastRefresh');
  const gridEl = document.getElementById('workerChannelsGrid');
  const ovBadges = document.getElementById('ovWorkerBadges');
  if (!curWorkerOverview) return;

  const routes = curWorkerOverview.upstreamRoutes || [];
  if (routesEl) {
    routesEl.innerHTML = routes.length
      ? routes.map(r => `<span class="status-pill"><span class="status-dot ok" aria-hidden="true"></span><span class="mono">/${esc(r)}</span></span>`).join('')
      : `<span class="muted">${esc(t('noUpstreams'))}</span>`;
  }
  if (lastEl) {
    const ts = draftWorkerPolicy.lastModelRefreshUtc || curWorkerOverview.lastModelRefreshUtc;
    lastEl.textContent = ts ? (t('lblLastRefresh') + new Date(ts).toLocaleString()) : '';
  }

  const channels = curWorkerOverview.channels || [];
  if (ovBadges) {
    ovBadges.innerHTML = channels.map(c => {
      const en = !draftWorkerPolicy.disabledChannels.includes(String(c.channel).toLowerCase());
      const cls = !en ? 'bad' : (c.available ? 'ok' : 'warn');
      const txt = !en ? t('statusDisabled') : (c.available ? t('statusReady') : t('statusMissing'));
      return `<span class="status-pill"><span class="status-dot ${cls}" aria-hidden="true"></span><span class="mono">${esc(c.channel)}</span><span class="status-pill-meta">${esc(txt)}</span></span>`;
    }).join('') || '<span class="muted">-</span>';
  }

  if (!gridEl) return;
  gridEl.innerHTML = channels.map(c => {
    const ch = String(c.channel || '').toLowerCase();
    const en = !draftWorkerPolicy.disabledChannels.includes(ch);
    const models = (draftWorkerPolicy.discoveredModelsCache[ch]?.length ? draftWorkerPolicy.discoveredModelsCache[ch] : c.models) || [];
    const modelsHtml = models.length
      ? `<div class="model-list">${models.map(m => {
          const mid = m.id || '', mname = m.displayName || mid;
          const chDis = (draftWorkerPolicy.disabledModels[ch] || []).some(r => matchesWildcard(mid, r));
          const gRule = (draftWorkerPolicy.globalDisabledModelPatterns || []).find(pat => matchesWildcard(mid, pat));
          return `<label class="model-item ${(chDis || gRule) ? 'blocked' : ''}">
            <input type="checkbox" ${!chDis ? 'checked' : ''} onchange="toggleWorkerModel('${esc(ch)}','${esc(mid)}',this.checked)" />
            <span class="model-item-text">
              <span class="model-id">${esc(mid)}${gRule ? ` <span class="badge bad">${esc(gRule)}</span>` : ''}</span>
              ${mname !== mid ? `<span class="model-name">${esc(mname)}</span>` : ''}
            </span>
          </label>`;
        }).join('')}</div>`
      : `<div class="sub muted">${esc(t('noCachedModelsHint'))}</div>`;
    const dotCls = !en ? 'bad' : (c.available ? 'ok' : 'warn');
    const stText = !en ? t('statusDisabled') : (c.available ? t('statusReady') : t('statusMissing'));
    return `<div class="worker-card ${en ? '' : 'disabled'}">
      <div class="domain-card-head">
        <div class="domain-card-identity">
          <input type="checkbox" ${en ? 'checked' : ''} onchange="toggleWorkerChannel('${esc(ch)}',this.checked)" aria-label="${esc(c.displayName || ch)}" />
          <span class="domain-title">${esc(c.displayName || ch)}</span>
          <code>${esc(ch)}</code>
          <span class="cell-status"><span class="status-dot ${dotCls}" aria-hidden="true"></span><span class="muted">${esc(stText)}</span></span>
        </div>
        <button type="button" id="btnFetchModel-${esc(ch)}" class="btn small" onclick="refreshWorkerModels('${esc(ch)}')">${svgIcon('refresh', 16)}<span class="btn-label">${esc(t('btnFetchModels'))}</span></button>
      </div>
      <div class="worker-meta">${c.defaultModel ? `<span>${esc(t('lblDefaultModel'))}<code>${esc(c.defaultModel)}</code></span>` : ''}${c.skipReason ? `<span class="worker-skip-reason">${esc(c.skipReason)}</span>` : ''}</div>
      ${modelsHtml}
    </div>`;
  }).join('');
}
async function loadWorkerOverview() {
  try {
    curWorkerOverview = await api('/api/workers/overview');
    syncDraftWorkerPolicy(curWorkerOverview.policy);
    renderWorkers();
  } catch (e) { toast('加载 Worker 失败: ' + e.message, true); }
}
async function refreshWorkerModels(channel) {
  const targetBtn = channel
    ? document.getElementById('btnFetchModel-' + String(channel).toLowerCase())
    : document.getElementById('btnRefreshAllModels');
  const origLabel = targetBtn?.querySelector('.btn-label')?.textContent;
  if (targetBtn) {
    targetBtn.disabled = true;
    setBtnLabel(targetBtn, t('lblRefreshing'));
  }
  try {
    const url = channel ? `/api/workers/models/refresh?channel=${encodeURIComponent(channel)}` : '/api/workers/models/refresh';
    const data = await api(url, { method: 'POST', body: JSON.stringify(channel ? { channel } : {}) });
    curWorkerOverview = data;
    if (data.policy) syncDraftWorkerPolicy(data.policy);
    renderWorkers();
    const errs = Object.entries(data.refreshErrors || {});
    toast(errs.length ? t('modelsRefreshPartial') + errs.map(([k, v]) => `${k}: ${v}`).join('; ') : t('modelsRefreshed'), errs.length > 0);
  } catch (e) {
    toast('刷新失败: ' + e.message, true);
  } finally {
    const refreshedBtn = channel
      ? document.getElementById('btnFetchModel-' + String(channel).toLowerCase())
      : document.getElementById('btnRefreshAllModels');
    if (refreshedBtn) {
      refreshedBtn.disabled = false;
      setBtnLabel(refreshedBtn, origLabel || (channel ? t('btnFetchModels') : t('btnRefreshAllModels')));
    }
  }
}
async function saveWorkerPolicy() {
  const inp = document.getElementById('optGlobalDisabledPatterns');
  if (inp) draftWorkerPolicy.globalDisabledModelPatterns = parsePatternInput(inp.value);
  try {
    curSettings = await api('/api/settings', { method: 'POST', body: JSON.stringify({ workerPolicy: draftWorkerPolicy }) });
    syncDraftWorkerPolicy(curSettings.workerPolicy);
    if (curWorkerOverview) curWorkerOverview.policy = curSettings.workerPolicy;
    renderWorkers();
    await loadGroups();
    toast(t('workerPolicySaved'));
  } catch (e) { toast('保存失败: ' + e.message, true); }
}

// -------- StrategyCache v2 Tab --------
async function loadStrategy() {
  try {
    curStrategy = await api('/api/strategy');
    renderStrategyTable();
  } catch (e) { toast('加载决策表失败: ' + e.message, true); }
}
function renderStrategyTable() {
  const q = (document.getElementById('stratSearch')?.value || '').trim().toLowerCase();
  const all = curStrategy.items || [];
  const items = q ? all.filter(it => (it.key || '').toLowerCase().includes(q) || (it.processName || '').toLowerCase().includes(q) || (it.windowClass || '').toLowerCase().includes(q) || (it.controlType || '').toLowerCase().includes(q)) : all;
  const methods = curStrategy.knownMethods || ['uia_invoke','uia_value','bg_message','physical_click','ocr_fallback'];
  document.getElementById('stratCount').textContent = `${items.length}/${all.length}`;
  const tbody = document.querySelector('#stratTable tbody');
  if (!tbody) return;
  if (!items.length) {
    tbody.innerHTML = `<tr><td colspan="5" class="muted">${esc(t('noMatchingStrategy'))}</td></tr>`;
    return;
  }
  const sep = `<span class="method-sep" aria-hidden="true">${svgIcon('chevronRight', 16)}</span>`;
  tbody.innerHTML = items.map(it => {
    const demotedSet = new Set((it.demotedMethods || []).map(x => x.toLowerCase()));
    const rankedHtml = (it.rankedMethods || []).map(m => {
      const locked = it.lockedMethod && it.lockedMethod.toLowerCase() === m.toLowerCase();
      const dem = demotedSet.has(m.toLowerCase());
      const badgeIcon = locked ? svgIcon('lock', 16) : (dem ? svgIcon('alert', 16) : '');
      return `<span class="method-chip ${locked ? 'locked' : (dem ? 'demoted' : '')}">${badgeIcon}<span>${esc(m)}</span></span>`;
    }).join(sep);
    const mStats = Object.entries(it.methods || {}).map(([m, s]) =>
      `<div><code>${esc(m)}</code> ${s.successes}/${s.failures} (${((s.emaSuccessRate ?? 0) * 100).toFixed(0)}%${s.consecutiveFailures >= 2 ? ' ' + esc(t('lblDemoted')) : ''})</div>`
    ).join('');
    const tStats = Object.entries(it.tiers || {}).map(([k, s]) =>
      `<div><code>${esc(k)}</code> ${s.successes}/${s.failures}</div>`
    ).join('');
    const options = [`<option value="" ${!it.lockedMethod ? 'selected' : ''}>${esc(t('lblAutoMethod'))}</option>`]
      .concat(methods.map(m => `<option value="${esc(m)}" ${it.lockedMethod && it.lockedMethod.toLowerCase() === m.toLowerCase() ? 'selected' : ''}>${esc(m)}</option>`))
      .join('');
    return `<tr>
      <td>
        <div><code>${esc(it.processName || '*')}</code> · <code>${esc(it.windowClass || '*')}</code></div>
        <div class="sub">${it.controlType ? `${esc(t('lblControlPrefix'))}<code>${esc(it.controlType)}</code>` : esc(t('lblWindowLevel'))} · hold ${it.recommendedHoldMs ?? 35}ms</div>
      </td>
      <td><div class="method-chain">${rankedHtml || '-'}</div></td>
      <td><div class="strat-stats-list">${mStats || tStats || '-'}</div></td>
      <td><select class="strat-pin-select" onchange="pinStrategy('${esc(it.key)}', this.value)" aria-label="${esc(t('thPin'))}">${options}</select></td>
      <td class="col-act"><button type="button" class="btn danger small" onclick="resetStrategyEntry('${esc(it.key)}')">${esc(t('btnReset'))}</button></td>
    </tr>`;
  }).join('');
}
async function pinStrategy(key, method) {
  try {
    await api('/api/strategy/pin', { method: 'POST', body: JSON.stringify({ key, lockedMethod: method || null }) });
    toast(method ? `已锁定 ${key} -> ${method}` : `已解除锁定 ${key}`);
    await loadStrategy();
  } catch (e) { toast('锁定失败: ' + e.message, true); }
}
async function resetStrategyEntry(key) {
  try {
    await api('/api/strategy/reset', { method: 'POST', body: JSON.stringify({ key }) });
    toast('已重置 ' + key);
    await loadStrategy();
  } catch (e) { toast('重置失败: ' + e.message, true); }
}
async function resetAllStrategy() {
  if (!confirm('确认清空全部 StrategyCache 规则？')) return;
  try {
    await api('/api/strategy/reset', { method: 'POST', body: JSON.stringify({ all: true }) });
    toast('已清空全部决策规则');
    await loadStrategy();
  } catch (e) { toast('清空失败: ' + e.message, true); }
}
async function exportStrategy() {
  try {
    const res = await fetch('/api/strategy/export');
    const txt = await res.text();
    const blob = new Blob([txt], { type: 'application/json' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = 'strategy-cache.json';
    a.click();
    URL.revokeObjectURL(a.href);
    toast('已导出 strategy-cache.json');
  } catch (e) { toast('导出失败: ' + e.message, true); }
}
function toggleImportBox() { document.getElementById('stratImportBox').classList.toggle('hide'); }
async function importStrategy() {
  const raw = (document.getElementById('stratImportText').value || '').trim();
  const replace = document.getElementById('stratImportReplace').checked;
  if (!raw) { toast('请粘贴 JSON 内容', true); return; }
  try {
    const res = await api('/api/strategy/import', { method: 'POST', body: JSON.stringify({ json: raw, replace }) });
    toast(`已导入 ${res.imported} 条规则（总计 ${res.total} 条）`);
    document.getElementById('stratImportBox').classList.add('hide');
    await loadStrategy();
  } catch (e) { toast('导入失败: ' + e.message, true); }
}

// -------- Settings / Env / Notify --------
function renderEnv() {
  if (!curEnv) return;
  document.getElementById('envSummary').textContent = curEnv.compactSummary || '';
  const activeSh = curSettings?.defaultShell || 'bash';
  document.getElementById('shellRadios').innerHTML = (curEnv.shells || []).map(s =>
    `<label class="radio-pill ${!s.available ? 'disabled' : ''}"><input type="radio" name="defShell" value="${esc(s.name)}" ${s.name === activeSh ? 'checked' : ''} ${!s.available ? 'disabled' : ''} onchange="quickPatch({defaultShell:'${esc(s.name)}'})" /><span class="mono">${esc(s.name)}</span></label>`
  ).join('');
  const activeRt = curSettings?.preferredScriptRuntime || 'python';
  document.getElementById('runtimeRadios').innerHTML = (curEnv.scriptRuntimes || []).map(r =>
    `<label class="radio-pill ${!r.available ? 'disabled' : ''}"><input type="radio" name="defRt" value="${esc(r.name)}" ${r.name === activeRt ? 'checked' : ''} ${!r.available ? 'disabled' : ''} onchange="quickPatch({preferredScriptRuntime:'${esc(r.name)}'})" /><span class="mono">${esc(r.name)}</span></label>`
  ).join('');
  const pools = curEnv.availableWorkerPools || [];
  document.getElementById('workerPools').innerHTML = `${esc(t('lblAvailableWorkers'))}${pools.length ? pools.map(p => `<code>${esc(p)}</code>`).join(' ') : `<span class="muted">${esc(t('noneText'))}</span>`}`;
  document.querySelector('#cliTable tbody').innerHTML = (curEnv.clis || []).map(c =>
    `<tr>
      <td><code>${esc(c.name)}</code></td>
      <td><span class="cell-status"><span class="status-dot ${c.available ? 'ok' : 'bad'}" aria-hidden="true"></span><span>${esc(c.available ? t('statusReady') : t('statusMissing'))}</span></span></td>
      <td class="mono muted">${esc(c.version || '-')}</td>
    </tr>`
  ).join('');
  document.querySelector('#toolsTable tbody').innerHTML = (curEnv.tools || []).map(tl =>
    `<tr>
      <td><code>${esc(tl.name)}</code></td>
      <td><span class="cell-status"><span class="status-dot ${tl.available ? 'ok' : 'warn'}" aria-hidden="true"></span><span>${esc(tl.available ? t('statusReady') : t('statusMissing'))}</span></span></td>
      <td class="muted">${esc(tl.available ? (tl.version || t('statusAvailable')) : tl.impactWhenMissing)}</td>
    </tr>`
  ).join('');
}
async function refreshEnv() {
  try { curEnv = await api('/api/env/refresh', { method: 'POST' }); renderEnv(); toast('环境已重新探测'); } catch (e) { toast('探测失败: ' + e.message, true); }
}

function cloneChannel(ch) {
  return {
    id: ch.id || '', name: ch.name || '', type: (ch.type || 'toast').toLowerCase(),
    enabled: ch.enabled !== false, route: ch.route || '', toolName: ch.toolName || '',
    argsTemplate: ch.argsTemplate || '', url: ch.url || '',
    method: (ch.method || 'POST').toUpperCase() === 'PUT' ? 'PUT' : 'POST',
    authHeaderName: ch.authHeaderName || '', authEnv: ch.authEnv || '', authPrefix: ch.authPrefix || '',
    headersText: ch.headers && Object.keys(ch.headers).length ? JSON.stringify(ch.headers, null, 2) : '',
    bodyTemplate: ch.bodyTemplate || ''
  };
}
function renderNotifyChannels() {
  const wrap = document.getElementById('notifyChannels');
  if (!wrap) return;
  if (!draftChannels.length) { wrap.innerHTML = `<div class="subbox muted">${esc(t('noChannels'))}</div>`; return; }
  wrap.innerHTML = draftChannels.map((ch, idx) => {
    let extra = '';
    if (ch.type === 'toast') {
      extra = `<div class="sub">${esc(t('toastHint'))}</div>`;
    } else if (ch.type === 'mcp') {
      extra = `<div class="channel-fields">
        <div class="field"><label>${esc(t('lblUpstreamRoute'))}</label><input type="text" value="${esc(ch.route)}" oninput="draftChannels[${idx}].route=this.value" /></div>
        <div class="field span-2"><label>${esc(t('lblToolName'))}</label><input type="text" value="${esc(ch.toolName)}" oninput="draftChannels[${idx}].toolName=this.value" /></div>
        <div class="field span-3"><label>${esc(t('lblArgsTemplate'))}</label><textarea oninput="draftChannels[${idx}].argsTemplate=this.value">${esc(ch.argsTemplate)}</textarea></div>
      </div>`;
    } else {
      extra = `<div class="channel-fields">
        <div class="field span-2"><label>URL</label><input type="text" value="${esc(ch.url)}" oninput="draftChannels[${idx}].url=this.value" /></div>
        <div class="field"><label>${esc(t('lblMethod'))}</label><select onchange="draftChannels[${idx}].method=this.value"><option value="POST" ${ch.method === 'POST' ? 'selected' : ''}>POST</option><option value="PUT" ${ch.method === 'PUT' ? 'selected' : ''}>PUT</option></select></div>
        <div class="field"><label>${esc(t('lblAuthHeader'))}</label><input type="text" value="${esc(ch.authHeaderName)}" oninput="draftChannels[${idx}].authHeaderName=this.value" /></div>
        <div class="field"><label>${esc(t('lblAuthEnv'))}</label><input type="text" value="${esc(ch.authEnv)}" oninput="draftChannels[${idx}].authEnv=this.value" /></div>
        <div class="field"><label>${esc(t('lblAuthPrefix'))}</label><input type="text" value="${esc(ch.authPrefix)}" oninput="draftChannels[${idx}].authPrefix=this.value" /></div>
        <div class="field span-3"><label>${esc(t('lblBodyTemplate'))}</label><textarea oninput="draftChannels[${idx}].bodyTemplate=this.value">${esc(ch.bodyTemplate)}</textarea></div>
      </div>`;
    }
    return `<div class="channel-card">
      <div class="channel-head">
        <input type="checkbox" ${ch.enabled ? 'checked' : ''} onchange="draftChannels[${idx}].enabled=this.checked" aria-label="${esc(t('statusEnabled'))}" />
        <input type="text" class="channel-id-input" value="${esc(ch.id)}" oninput="draftChannels[${idx}].id=this.value" aria-label="Channel ID" />
        <input type="text" class="channel-name-input" value="${esc(ch.name)}" oninput="draftChannels[${idx}].name=this.value" aria-label="${esc(t('thName'))}" />
        <select onchange="draftChannels[${idx}].type=this.value;renderNotifyChannels()" aria-label="Channel Type">
          <option value="toast" ${ch.type === 'toast' ? 'selected' : ''}>toast</option>
          <option value="mcp" ${ch.type === 'mcp' ? 'selected' : ''}>mcp</option>
          <option value="webhook" ${ch.type === 'webhook' ? 'selected' : ''}>webhook</option>
          <option value="http" ${ch.type === 'http' ? 'selected' : ''}>http</option>
        </select>
        <button type="button" class="btn small" onclick="testChannel(${idx})">${esc(t('btnTest'))}</button>
        <button type="button" class="btn danger small" onclick="draftChannels.splice(${idx},1);renderNotifyChannels()">${esc(t('btnDelete'))}</button>
      </div>
      ${extra}
    </div>`;
  }).join('');
}
function addNotifyChannel() {
  draftChannels.push(cloneChannel({ id: `webhook-${draftChannels.length + 1}`, name: `通知通道 ${draftChannels.length + 1}`, type: 'webhook', enabled: true }));
  renderNotifyChannels();
}
function collectNotifications() {
  const events = [];
  if (document.getElementById('evtJobCompleted').checked) events.push('job_completed');
  if (document.getElementById('evtJobFailed').checked) events.push('job_failed');
  return {
    enabled: document.getElementById('optNotifyEnabled').checked,
    minElapsedSec: Number(document.getElementById('optNotifyMinSec').value || 0),
    events,
    channels: draftChannels.map(ch => {
      let headers = {};
      if ((ch.headersText || '').trim()) headers = JSON.parse(ch.headersText);
      return { ...ch, headers };
    })
  };
}
let wpVapidKey = '';
let wpStatusLoaded = false;
function urlBase64ToUint8Array(base64String) {
  const padding = '='.repeat((4 - (base64String.length % 4)) % 4);
  const base64 = (base64String + padding).replace(/-/g, '+').replace(/_/g, '/');
  const rawData = atob(base64);
  const out = new Uint8Array(rawData.length);
  for (let i = 0; i < rawData.length; i++) out[i] = rawData.charCodeAt(i);
  return out;
}
async function refreshWebPushStatus() {
  const stEl = document.getElementById('webPushStatus');
  const btnSub = document.getElementById('btnWpSubscribe');
  const btnUnsub = document.getElementById('btnWpUnsubscribe');
  if (!stEl) return;
  const zh = curLang === 'zh';
  try {
    const srv = await api('/api/webpush/status');
    wpVapidKey = srv.vapidPublicKey || '';
    const total = srv.subscriptionCount || 0;
    if (!('serviceWorker' in navigator) || !('PushManager' in window) || !window.isSecureContext) {
      stEl.textContent = zh
        ? `当前环境不支持 Web Push（需 HTTPS 或 localhost）。服务端已有 ${total} 台已订阅设备。`
        : `Web Push unavailable in this context (requires HTTPS or localhost). Server has ${total} subscribed device(s).`;
      btnSub.disabled = true;
      btnUnsub.classList.add('hide');
      return;
    }
    btnSub.disabled = false;
    const reg = await navigator.serviceWorker.getRegistration('/');
    const sub = reg ? await reg.pushManager.getSubscription() : null;
    if (sub) {
      stEl.textContent = zh
        ? `当前浏览器已开启推送（共 ${total} 台设备已订阅）`
        : `Subscribed in this browser (${total} total subscribed device(s))`;
      btnSub.classList.add('hide');
      btnUnsub.classList.remove('hide');
    } else {
      stEl.textContent = zh
        ? `当前浏览器未开启（服务端已有 ${total} 台设备订阅）`
        : `Not subscribed in this browser (${total} device(s) subscribed on server)`;
      btnSub.classList.remove('hide');
      btnUnsub.classList.add('hide');
    }
  } catch (e) {
    stEl.textContent = (zh ? '状态获取失败: ' : 'Failed to check status: ') + e.message;
  }
}
async function subscribeWebPush() {
  const zh = curLang === 'zh';
  try {
    if (!('serviceWorker' in navigator) || !('PushManager' in window)) {
      toast(zh ? '当前浏览器不支持 Web Push' : 'Web Push is not supported in this browser', true);
      return;
    }
    const perm = await Notification.requestPermission();
    if (perm !== 'granted') {
      toast(zh ? '未授予通知权限' : 'Notification permission denied', true);
      return;
    }
    if (!wpVapidKey) {
      const srv = await api('/api/webpush/status');
      wpVapidKey = srv.vapidPublicKey || '';
    }
    const reg = await navigator.serviceWorker.register('/ui/sw.js', { scope: '/' });
    await navigator.serviceWorker.ready;
    const existing = await reg.pushManager.getSubscription();
    const sub = existing || await reg.pushManager.subscribe({
      userVisibleOnly: true,
      applicationServerKey: urlBase64ToUint8Array(wpVapidKey)
    });
    const subJson = sub.toJSON();
    await api('/api/webpush/subscribe', {
      method: 'POST',
      body: JSON.stringify({ endpoint: subJson.endpoint, keys: subJson.keys })
    });
    toast(zh ? '浏览器推送已开启' : 'Browser push enabled');
    await refreshWebPushStatus();
  } catch (e) {
    toast((zh ? '开启失败: ' : 'Subscribe failed: ') + e.message, true);
  }
}
async function unsubscribeWebPush() {
  const zh = curLang === 'zh';
  try {
    const reg = await navigator.serviceWorker.getRegistration('/');
    const sub = reg ? await reg.pushManager.getSubscription() : null;
    if (sub) {
      const endpoint = sub.endpoint;
      await sub.unsubscribe();
      await api('/api/webpush/unsubscribe', { method: 'POST', body: JSON.stringify({ endpoint }) });
    }
    toast(zh ? '已取消本机浏览器推送' : 'Browser push unsubscribed');
    await refreshWebPushStatus();
  } catch (e) {
    toast((zh ? '取消失败: ' : 'Unsubscribe failed: ') + e.message, true);
  }
}
async function testWebPush() {
  const zh = curLang === 'zh';
  try {
    const data = await api('/api/webpush/test', { method: 'POST', body: '{}' });
    toast(zh
      ? `浏览器推送测试完成：成功 ${data.sent}，失败 ${data.failed}${data.pruned ? '，清理失效 ' + data.pruned : ''}`
      : `Browser push test: sent=${data.sent}, failed=${data.failed}`);
    await refreshWebPushStatus();
  } catch (e) {
    toast((zh ? '测试失败: ' : 'Test failed: ') + e.message, true);
  }
}

async function sendTestNotifyAll() {
  try {
    const res = await fetch('/api/notify', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ title: 'ComputerMcp 测试通知', text: '来自 /ui 控制台的连通性测试', event: 'manual' }) });
    const data = await res.json();
    toast((data.ok ? '测试完成' : '测试失败') + `: dispatched=${data.dispatched ?? 0}`, !data.ok);
  } catch (e) { toast('发送失败: ' + e.message, true); }
}
async function testChannel(idx) {
  const ch = draftChannels[idx]; if (!ch?.id) return;
  try {
    const res = await fetch('/api/notify', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ title: 'ComputerMcp 测试通知', text: `通道 ${ch.id} 测试`, channelId: ch.id, event: 'manual' }) });
    const data = await res.json();
    toast(data.ok ? `通道 ${ch.id} 测试成功` : `通道 ${ch.id} 测试失败`, !data.ok);
  } catch (e) { toast('发送失败: ' + e.message, true); }
}

function renderSettings() {
  if (!curSettings) return;
  document.getElementById('optHighRisk').checked = !!curSettings.highRiskConfirmEnabled;
  document.getElementById('optDoubleEsc').checked = !!curSettings.doubleEscStopEnabled;
  document.getElementById('optEdgeGlow').checked = !!curSettings.edgeGlowEnabled;
  document.getElementById('optCoachOverlay').checked = !!curSettings.coachOverlayEnabled;
  document.getElementById('optHoldMs').value = curSettings.defaultClickHoldMs ?? 35;
  const sfEl = document.getElementById('optScreenshotFormat');
  if (sfEl) sfEl.value = (curSettings.screenshotFormat || 'jpeg').toLowerCase() === 'png' ? 'png' : 'jpeg';
  const smwEl = document.getElementById('optScreenshotMaxWidth');
  if (smwEl) smwEl.value = curSettings.screenshotMaxWidth ?? 960;
  const sqEl = document.getElementById('optScreenshotQuality');
  if (sqEl) sqEl.value = curSettings.screenshotQuality ?? 75;
  document.getElementById('optRunCmdTimeout').value = curSettings.defaultRunCmdTimeoutMs ?? 15000;
  document.getElementById('optWorkerTimeout').value = curSettings.defaultWorkerTimeoutMs ?? 12000;
  const wbTtlEl = document.getElementById('optWorkerBindingIdleTtl');
  if (wbTtlEl) wbTtlEl.value = curSettings.workerBindings?.idleTtlMinutes ?? 45;
  document.getElementById('optGlobalRuleFiles').value = (curSettings.globalRuleFilenames || ['GEMINI.md', 'AGENTS.md']).join(', ');
  document.getElementById('optProtectedDirs').value = (curSettings.protectedDirectories || []).join('\n');
  const rlEl = document.getElementById('optRequireLoginOnLoopback');
  if (rlEl) rlEl.checked = !!curSettings.requireLoginOnLoopback;
  const twEl = document.getElementById('optTrustedWorkspaceRoots');
  if (twEl) twEl.value = (curSettings.trustedWorkspaceRoots || []).join('\n');
  const dlpEl = document.getElementById('optEgressDlpEnabled');
  if (dlpEl) dlpEl.checked = curSettings.egressDlpEnabled !== false;
  const denyEl = document.getElementById('optSensitiveReadDenyPaths');
  if (denyEl) denyEl.value = (curSettings.sensitiveReadDenyPaths || []).join('\n');

  const notif = curSettings.notifications || {};
  document.getElementById('optNotifyEnabled').checked = notif.enabled !== false;
  document.getElementById('optNotifyMinSec').value = notif.minElapsedSec ?? 20;
  const evts = (notif.events || []).map(x => String(x).toLowerCase());
  document.getElementById('evtJobCompleted').checked = evts.includes('job_completed');
  document.getElementById('evtJobFailed').checked = evts.includes('job_failed');
  draftChannels = (notif.channels || []).map(cloneChannel);
  renderNotifyChannels();
  updateHeaderState();
  if (!wpStatusLoaded) { wpStatusLoaded = true; refreshWebPushStatus(); }
}

async function quickPatch(patch) {
  try {
    curSettings = await api('/api/settings', { method: 'POST', body: JSON.stringify(patch) });
    renderSettings();
    renderEnv();
    toast('已保存并热生效');
  } catch (e) { toast('更新失败: ' + e.message, true); }
}
async function togglePause() { await quickPatch({ paused: !(curSettings?.paused) }); }
async function saveSettings() {
  try {
    const dirs = document.getElementById('optProtectedDirs').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
    const ruleFiles = document.getElementById('optGlobalRuleFiles').value.split(',').map(x => x.trim()).filter(Boolean);
    await quickPatch({
      highRiskConfirmEnabled: document.getElementById('optHighRisk').checked,
      doubleEscStopEnabled: document.getElementById('optDoubleEsc').checked,
      edgeGlowEnabled: document.getElementById('optEdgeGlow').checked,
      coachOverlayEnabled: document.getElementById('optCoachOverlay').checked,
      defaultClickHoldMs: Number(document.getElementById('optHoldMs').value || 35),
      screenshotFormat: document.getElementById('optScreenshotFormat')?.value || 'jpeg',
      screenshotMaxWidth: Number(document.getElementById('optScreenshotMaxWidth')?.value ?? 960),
      screenshotQuality: Number(document.getElementById('optScreenshotQuality')?.value || 75),
      defaultRunCmdTimeoutMs: Number(document.getElementById('optRunCmdTimeout').value || 15000),
      defaultWorkerTimeoutMs: Number(document.getElementById('optWorkerTimeout').value || 12000),
      workerBindings: {
        idleTtlMinutes: Number(document.getElementById('optWorkerBindingIdleTtl')?.value || 45),
        maxInputTokens: curSettings?.workerBindings?.maxInputTokens ?? 80000,
        maxDispatches: curSettings?.workerBindings?.maxDispatches ?? 8
      },
      globalRuleFilenames: ruleFiles,
      protectedDirectories: dirs,
      notifications: collectNotifications()
    });
  } catch (e) { toast('校验失败: ' + e.message, true); }
}
async function saveNotifySettings() {
  try { await quickPatch({ notifications: collectNotifications() }); } catch (e) { toast('校验失败: ' + e.message, true); }
}

async function refreshAll() {
  const ok = await checkAdminAuth();
  if (!ok) return;
  try {
    const [settings, env] = await Promise.all([api('/api/settings'), api('/api/env')]);
    curSettings = settings;
    curEnv = env;
    renderSettings();
    renderEnv();
    await Promise.all([loadOverview(), loadApprovals(), loadAuditRecent(), loadWorkerOverview(), loadGroups(), loadStrategy(), loadIcons()]);
  } catch (e) { toast('加载失败: ' + e.message, true); }
}

// -------- Icon Library (Settings tab) --------
let curIcons = [];
async function loadIcons() {
  const errEl = document.getElementById('iconsError');
  if (errEl) { errEl.classList.add('hide'); errEl.textContent = ''; }
  try {
    const res = await api('/api/icons');
    curIcons = Array.isArray(res?.items) ? res.items : [];
    renderIcons();
  } catch (e) {
    if (errEl) { errEl.textContent = t('iconsLoadFailed') + (e?.message || e); errEl.classList.remove('hide'); }
  }
}
function renderIcons() {
  const grid = document.getElementById('iconsGrid');
  const cnt = document.getElementById('iconsCount');
  if (cnt) cnt.textContent = String(curIcons.length);
  if (!grid) return;
  if (!curIcons.length) {
    grid.innerHTML = `<div class="muted">${esc(t('noIcons'))}</div>`;
    return;
  }
  grid.innerHTML = curIcons.map(item => {
    const isCustom = item.source === 'custom';
    const badgeCls = isCustom ? 'badge ok' : 'badge';
    const srcLabel = isCustom ? t('sourceCustom') : t('sourceBuiltin');
    const delBtn = isCustom
      ? `<button type="button" class="btn small danger" onclick="deleteIcon('${esc(item.name)}')">${esc(t('btnDelete'))}</button>`
      : '';
    return `<div class="icon-card">
      <div class="icon-preview"><img src="${esc(item.thumbnailDataUri || '')}" alt="${esc(item.name)}" /></div>
      <div class="icon-name">${esc(item.name)}</div>
      <div class="icon-meta"><span class="${badgeCls}">${esc(srcLabel)}</span><span>${esc(item.width)}x${esc(item.height)}</span></div>
      ${delBtn}
    </div>`;
  }).join('');
}
function readFileAsDataUrl(file) {
  return new Promise((resolve, reject) => {
    const r = new FileReader();
    r.onload = () => resolve(String(r.result || ''));
    r.onerror = () => reject(new Error('File read failed'));
    r.readAsDataURL(file);
  });
}
async function uploadIcon(ev) {
  ev.preventDefault();
  const nameEl = document.getElementById('iconUploadName');
  const fileEl = document.getElementById('iconUploadFile');
  const name = (nameEl?.value || '').trim().toLowerCase();
  const file = fileEl?.files?.[0];
  if (!file || (file.type && file.type !== 'image/png' && !file.name.toLowerCase().endsWith('.png'))) {
    toast(t('iconInvalidFile'), true);
    return;
  }
  if (file.size > 256 * 1024) {
    toast(t('iconTooLarge'), true);
    return;
  }
  try {
    const dataUri = await readFileAsDataUrl(file);
    await api('/api/icons', { method: 'POST', body: JSON.stringify({ name, dataUri }) });
    toast(t('iconUploaded'));
    if (nameEl) nameEl.value = '';
    if (fileEl) fileEl.value = '';
    await loadIcons();
  } catch (e) {
    toast(e?.message || String(e), true);
  }
}
async function deleteIcon(name) {
  if (!confirm(t('iconDeleteConfirm') + name + '?')) return;
  try {
    await api('/api/icons/' + encodeURIComponent(name), { method: 'DELETE' });
    toast(t('iconDeleted'));
    await loadIcons();
  } catch (e) {
    toast(e?.message || String(e), true);
  }
}

// -------- Logs tab --------
let curLogsData = null;
let logsSearchTimer = null;
let logsAutoTimer = null;
function scheduleLogsSearch() {
  clearTimeout(logsSearchTimer);
  logsSearchTimer = setTimeout(() => loadLogs(), 250);
}
async function loadLogs() {
  const source = document.getElementById('logsSource')?.value || 'audit';
  const limit = document.getElementById('logsLimit')?.value || '100';
  const q = (document.getElementById('logsQuery')?.value || '').trim();
  const errEl = document.getElementById('logsError');
  if (errEl) { errEl.classList.add('hide'); errEl.textContent = ''; }
  const url = `/api/logs?source=${encodeURIComponent(source)}&limit=${encodeURIComponent(limit)}${q ? '&q=' + encodeURIComponent(q) : ''}`;
  try {
    curLogsData = await api(url);
    renderLogs(curLogsData);
  } catch (e) {
    if (errEl) { errEl.textContent = t('logsLoadFailed') + (e?.message || e); errEl.classList.remove('hide'); }
  }
}
function classifyLogLine(line) {
  const s = String(line || '');
  if (/\b(error|fail|failed|exception|fatal|crit|err)\b|\[err\]/i.test(s)) return { row: 'err', dot: 'bad' };
  if (/\b(warn|warning|timeout|retry|429)\b|\[wrn\]/i.test(s)) return { row: 'warn', dot: 'warn' };
  if (/\b(ok|started|listening|connected|ready)\b|\[inf\]/i.test(s)) return { row: '', dot: 'ok' };
  return { row: '', dot: '' };
}
function renderLogs(data) {
  const source = data?.source || 'audit';
  const cnt = document.getElementById('logsCount');
  const auditWrap = document.getElementById('logsAuditWrap');
  const gwWrap = document.getElementById('logsGatewayWrap');
  if (cnt) cnt.textContent = String(data?.count ?? 0);
  if (source === 'gateway') {
    auditWrap?.classList.add('hide');
    gwWrap?.classList.remove('hide');
    const view = document.getElementById('logsGatewayView');
    if (view) {
      const lines = Array.isArray(data?.lines) ? data.lines : [];
      view.innerHTML = lines.length
        ? lines.map(line => {
            const cls = classifyLogLine(line);
            return `<div class="log-row ${cls.row}"><span class="status-dot ${cls.dot} log-row-dot" aria-hidden="true"></span><span class="log-row-text">${esc(line)}</span></div>`;
          }).join('')
        : `<div class="log-empty">${esc(t('noLogs'))}</div>`;
    }
    return;
  }
  gwWrap?.classList.add('hide');
  auditWrap?.classList.remove('hide');
  const tbody = document.querySelector('#logsAuditTable tbody');
  if (!tbody) return;
  const items = Array.isArray(data?.items) ? data.items : [];
  if (!items.length) {
    tbody.innerHTML = `<tr><td colspan="6" class="muted">${esc(t('noLogs'))}</td></tr>`;
    return;
  }
  tbody.innerHTML = items.map(it => {
    const ts = String(it.ts || '').replace('T', ' ').slice(0, 19);
    const okVal = it.ok === true
      ? `<span class="cell-status"><span class="status-dot ok" aria-hidden="true"></span><span>${esc(t('statusOk'))}</span></span>`
      : (it.ok === false
        ? `<span class="cell-status"><span class="status-dot bad" aria-hidden="true"></span><span class="cell-err">${esc(t('statusErr'))}</span></span>`
        : `<span class="cell-status"><span class="status-dot" aria-hidden="true"></span><span class="muted">${esc(it.phase || '-')}</span></span>`);
    const elapsed = it.elapsedMs != null ? `${it.elapsedMs}ms` : '-';
    return `<tr>
      <td class="mono muted">${esc(ts)}</td>
      <td class="mono">${esc(it.tool || it.event || '-')}</td>
      <td><span class="tag-quiet">${esc(it.tier || '-')}</span></td>
      <td class="num muted">${esc(elapsed)}</td>
      <td>${okVal}</td>
      <td class="muted">${esc(it.origin || '-')}</td>
    </tr>`;
  }).join('');
}
document.addEventListener('change', (ev) => {
  if (ev.target && ev.target.id === 'logsAutoRefresh') {
    clearInterval(logsAutoTimer);
    logsAutoTimer = null;
    if (ev.target.checked) {
      logsAutoTimer = setInterval(() => { if (curTab === 'logs') loadLogs(); }, 3000);
    }
  }
});

// -------- Jobs & Spawned Processes Tab --------
let curJobsSub = 'jobs';
let curJobsList = [];
let curProcsList = [];
let selectedJobId = null;
let procsSearchTimer = null;

function switchJobsSub(sub) {
  curJobsSub = sub;
  const jobsBtn = document.getElementById('jobsSubBtnJobs');
  const procsBtn = document.getElementById('jobsSubBtnProcs');
  if (jobsBtn) {
    jobsBtn.classList.toggle('active', sub === 'jobs');
    jobsBtn.setAttribute('aria-selected', sub === 'jobs' ? 'true' : 'false');
  }
  if (procsBtn) {
    procsBtn.classList.toggle('active', sub === 'procs');
    procsBtn.setAttribute('aria-selected', sub === 'procs' ? 'true' : 'false');
  }
  document.getElementById('jobsSubRunningPane')?.classList.toggle('hide', sub !== 'jobs');
  document.getElementById('jobsSubProcsPane')?.classList.toggle('hide', sub !== 'procs');
  if (sub === 'jobs') loadJobs();
  else loadSpawnedProcs();
}
function refreshJobsPane() {
  loadJobs();
  loadSpawnedProcs();
}
function scheduleProcsSearch() {
  clearTimeout(procsSearchTimer);
  procsSearchTimer = setTimeout(() => { loadSpawnedProcs(); }, 250);
}
function jobStatusText(st) {
  const s = String(st || '').toLowerCase();
  if (s === 'running') return t('jobStatusRunning');
  if (s === 'completed') return t('jobStatusCompleted');
  if (s === 'failed') return t('jobStatusFailed');
  if (s === 'killed') return t('jobStatusKilled');
  return s || '-';
}
function jobStatusClass(st) {
  const s = String(st || '').toLowerCase();
  if (s === 'running') return 'warn';
  if (s === 'completed') return 'ok';
  if (s === 'failed' || s === 'killed') return 'err';
  return '';
}
async function loadJobs() {
  const errEl = document.getElementById('jobsError');
  try {
    const res = await fetch('/api/jobs', { credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const data = await res.json();
    curJobsList = Array.isArray(data?.jobs) ? data.jobs : [];
    if (errEl) { errEl.classList.add('hide'); errEl.textContent = ''; }
    renderJobs();
    if (selectedJobId && curTab === 'jobs' && curJobsSub === 'jobs') {
      await loadJobDetail(selectedJobId);
    }
  } catch (e) {
    if (errEl) { errEl.textContent = t('jobsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}
function renderJobs() {
  const badge = document.getElementById('jobsCountBadge');
  const running = curJobsList.filter(j => String(j.status || '').toLowerCase() === 'running').length;
  if (badge) {
    badge.textContent = running;
    badge.className = 'badge ' + (running > 0 ? 'warn' : '');
  }
  const tbody = document.getElementById('jobsBody');
  if (!tbody) return;
  if (!curJobsList.length) {
    tbody.innerHTML = `<tr><td colspan="6" class="muted">${esc(t('noJobs'))}</td></tr>`;
    return;
  }
  tbody.innerHTML = curJobsList.map(j => {
    const st = String(j.status || '').toLowerCase();
    const started = j.startedAt ? String(j.startedAt).replace('T', ' ').slice(0, 19) : '-';
    const killBtn = st === 'running'
      ? `<button type="button" class="btn small danger" onclick="killJob('${esc(j.jobId)}')">${esc(t('btnKill'))}</button>`
      : '';
    const selCls = selectedJobId === j.jobId ? 'row-selected' : '';
    return `<tr class="${selCls}">
      <td class="mono">${esc(j.jobId)}</td>
      <td class="mono cell-trunc" title="${esc(j.label || '')}">${esc(j.label || '-')}</td>
      <td><span class="badge ${jobStatusClass(st)}">${esc(jobStatusText(st))}</span></td>
      <td class="mono cell-trunc-sm muted" title="${esc(j.cwd || '')}">${esc(j.cwd || '-')}</td>
      <td class="mono muted">${esc(started)}</td>
      <td class="col-act"><div class="row-actions">
        <button type="button" class="btn small" onclick="loadJobDetail('${esc(j.jobId)}')">${esc(t('btnView'))}</button>
        ${killBtn}
      </div></td>
    </tr>`;
  }).join('');
}
async function loadJobDetail(jobId) {
  selectedJobId = jobId;
  renderJobs();
  const card = document.getElementById('jobDetailCard');
  try {
    const res = await fetch('/api/jobs/' + encodeURIComponent(jobId) + '?tailLines=200', { credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const d = await res.json();
    document.getElementById('jobDetailTitle').textContent = `${d.jobId || jobId} — ${d.label || ''}`;
    const sb = document.getElementById('jobDetailStatus');
    sb.textContent = jobStatusText(d.status);
    sb.className = 'badge ' + jobStatusClass(d.status);
    document.getElementById('jobStdout').textContent = d.stdoutTail || '';
    document.getElementById('jobStderr').textContent = d.stderrTail || '';
    if (card) card.classList.remove('hide');
  } catch (e) {
    const errEl = document.getElementById('jobsError');
    if (errEl) { errEl.textContent = t('jobsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}
function closeJobDetail() {
  selectedJobId = null;
  document.getElementById('jobDetailCard')?.classList.add('hide');
  renderJobs();
}
async function killJob(jobId) {
  if (!confirm(t('jobKillConfirm'))) return;
  try {
    const res = await fetch('/api/jobs/' + encodeURIComponent(jobId) + '/kill', { method: 'POST', credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    await loadJobs();
  } catch (e) {
    const errEl = document.getElementById('jobsError');
    if (errEl) { errEl.textContent = t('jobsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}
async function loadSpawnedProcs() {
  const errEl = document.getElementById('procsError');
  const q = (document.getElementById('procsQuery')?.value || '').trim();
  const windowed = document.getElementById('procsWindowed')?.checked ? '1' : '0';
  const url = `/api/processes?windowed=${windowed}&limit=200${q ? '&q=' + encodeURIComponent(q) : ''}`;
  try {
    const res = await fetch(url, { credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const data = await res.json();
    curProcsList = Array.isArray(data?.items) ? data.items : [];
    if (errEl) { errEl.classList.add('hide'); errEl.textContent = ''; }
    renderSpawnedProcs();
  } catch (e) {
    if (errEl) { errEl.textContent = t('procsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}
function renderSpawnedProcs() {
  const badge = document.getElementById('procsCountBadge');
  if (badge) badge.textContent = curProcsList.length;
  const tbody = document.getElementById('procsBody');
  if (!tbody) return;
  if (!curProcsList.length) {
    tbody.innerHTML = `<tr><td colspan="6" class="muted">${esc(t('noProcs'))}</td></tr>`;
    return;
  }
  tbody.innerHTML = curProcsList.map(p => {
    const started = p.startedAt ? String(p.startedAt).replace('T', ' ').slice(0, 19) : '-';
    return `<tr>
      <td class="num">${esc(p.pid)}</td>
      <td class="mono">${esc(p.name || '-')}</td>
      <td class="cell-trunc" title="${esc(p.windowTitle || '')}">${esc(p.windowTitle || '-')}</td>
      <td class="num">${esc(p.memoryMb)} MB</td>
      <td class="mono muted">${esc(started)}</td>
      <td class="col-act"><button type="button" class="btn small danger" onclick="killSpawnedProc(${Number(p.pid)})">${esc(t('btnEndProc'))}</button></td>
    </tr>`;
  }).join('');
}
async function killSpawnedProc(pid) {
  if (!confirm(t('procKillConfirm'))) return;
  try {
    const res = await fetch('/api/processes/' + pid + '/kill', { method: 'POST', credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    await loadSpawnedProcs();
  } catch (e) {
    const errEl = document.getElementById('procsError');
    if (errEl) { errEl.textContent = t('procsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}
setInterval(() => {
  if (curTab === 'jobs' && document.getElementById('jobsAutoRefresh')?.checked) {
    if (curJobsSub === 'jobs') loadJobs();
    else loadSpawnedProcs();
  }
}, 3000);

initShell();
applyI18n();
refreshAll();
setInterval(() => { if (!document.getElementById('authOverlay').classList.contains('hide')) return; loadOverview(); loadApprovals(); loadAuditRecent(); }, 5000);
