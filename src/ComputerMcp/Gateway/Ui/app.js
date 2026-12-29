const I18N = {
  zh: {
    title: 'ComputerMcp 控制台', stateRunning: '运行中', statePaused: '已暂停',
    btnPause: '暂停', btnResume: '恢复', btnRefresh: '刷新', btnLogout: '退出',
    btnThemeTitle: '切换深浅主题',
    tabOverview: '概览', tabGroups: '分组', tabModels: '模型', tabStrategy: '决策', tabSettings: '设置',
    secApprovalsTitle: '待审批', secApprovalsSub: '待确认的高危操作',
    thApprovalId: 'ID', thSource: '来源', thRisk: '风险标签', thTool: '工具', thTarget: '目标预览', thExpires: '过期时间', thActions: '操作',
    btnApprove: '允许', btnDeny: '拒绝', btnJumpApprovals: '查看全部',
    globalPendingLabel: '待审批',
    noPendingApprovals: '暂无待审批',
    approvalApproved: '已允许', approvalDenied: '已拒绝', approvalFailed: '操作失败: ',
    secMetricsTitle: '运行指标', secMetricsSub: '调用量与 Token 估算',
    kpiCalls: '调用', kpiErrors: '错误', kpiTotalTok: '估算 Token', kpiSavedTok: '省下图像 Token', kpiSchemaTok: 'Schema 开销',
    secActiveGroupsTitle: '端点分组', secActiveGroupsSub: '点击复制地址', btnManageGroups: '管理分组',
    secRoutesAndWorkers: '上游与 Worker', secRoutesAndWorkersSub: '已挂载路由与本机 CLI', btnManageModels: '管理模型',
    subWorkerStatus: 'Worker CLI', subRoutes: '路由状态',
    secAuditTitle: '近期调用', secAuditSub: '最近记录',
    subRouteTok: '路由用量', secRouteTokSub: '按路径统计',
    secQuickConnectTitle: '首次接入引导', secQuickConnectSub: '选择客户端复制对应 MCP 配置片段', btnCopySnippet: '复制配置',
    thPath: '路径', thName: '名称', thModules: '模块', thStatus: '状态', thMode: '模式', thTime: '时间', thDetail: '耗时 / 错误',
    thRoute: '路由', thCalls: '调用', thIoTok: '入 / 出 / 图像', thSaved: '省流', thVersion: '版本', thImpact: '缺失影响',
    secGroupsTitle: '端点分组', secGroupsSub: '自定义 /<slug> 路径，保存即生效',
    btnNewGroup: '+ 新建分组', hdrCreateGroup: '创建新分组', lblGroupPath: '路径', lblGroupName: '名称', lblGroupQuick: '预设',
    btnCreate: '创建', btnCancel: '取消', btnSave: '保存', btnDelete: '删除', btnCopyUrl: '复制地址',
    secPoolsTitle: '模型池', secPoolsSub: '默认含 coding / deep / free，按列表顺序回退',
    btnNewPool: '+ 新建模型池', lblPoolName: '名称', lblPoolDesc: '说明',
    secWorkersTitle: 'CLI 与模型', secWorkersSub: '通道开关、禁用规则与 429 跳过',
    btnRefreshAllModels: '刷新模型', btnFetchModels: '获取模型', btnSaveWorkerPolicy: '保存策略',
    subUpstreamApps: '上游路由', subGlobalPatterns: '禁用模型通配符',
    globalPatternsHint: '逗号分隔，可用 *，命中直接拦截',
    secStratTitle: '策略表', secStratSub: '按进程、窗口类与控件记录首选操作',
    btnExportJson: '导出 JSON', btnImportJson: '导入 JSON', btnClearCache: '清空全部',
    hdrImportStrategy: '导入规则', lblImportReplace: '覆盖现有规则', btnDoImport: '导入',
    thWinSig: '进程 / 窗口类 / 控件', thRanked: '当前排序', thStats: '执行统计', thPin: '手动锁定',
    secGeneralTitle: '常规设置', secGeneralSub: '保存即生效', btnSaveSettings: '保存',
    unsavedChanges: '未保存',
    subSwitches: '开关', subTimeoutsRules: '超时与规则文件',
    lblHighRisk: '高危操作确认', lblDoubleEsc: '双击 Esc 急停',
    lblEdgeGlow: '边缘提示灯', lblCoachOverlay: '引导标注层',
    lblHoldMs: '点击驻留毫秒', lblScreenshotFormat: '默认截图格式', lblScreenshotMaxWidth: '截图最大宽 px（0=原尺寸）', lblScreenshotQuality: 'JPEG 质量 (30-95)',
    lblRunCmdTimeout: '命令同步超时（毫秒）', lblWorkerTimeout: 'Worker 同步超时（毫秒）',
    lblWorkerBindingIdleTtl: 'Worker 会话保留时长（分钟）',
    lblUserGuardMs: '人工键鼠避让时长（毫秒，0=关闭）',
    lblApprovalSyncWaitMs: '高风险审批同步等待（毫秒）',
    lblClientTimeouts: '按客户端覆盖超时',
    clientTimeoutsHint: '按客户端名称子串匹配，留空表示沿用默认值。',
    btnAddClientTimeout: '+ 添加规则',
    phTimeoutClient: '客户端名子串，如 claude',
    phTimeoutRunCmd: 'run_cmd 超时 ms',
    phTimeoutWorker: 'worker 超时 ms',
    noClientTimeouts: '暂无覆盖规则',
    unsavedBarHint: '有未保存的设置更改',
    btnDiscardChanges: '放弃修改',
    btnSaveAllSettings: '保存设置',
    lblGlobalRuleFiles: '全局规则文件', lblProtectedDirs: '受保护目录',
    secEnvTitle: '环境探测', loadingProbe: '加载中...', btnReprobe: '重新探测',
    subShell: '默认 Shell', subRuntime: '脚本运行时', subCli: 'CLI 工具', subTools: '加速工具',
    secNotifyTitle: '多通道出站通知', secNotifySub: '凭据填写环境变量名',
    btnAddChannel: '+ 添加通道', btnTestAll: '测试全部', btnSaveNotify: '保存',
    lblNotifyEnabled: '启用通知', lblNotifyMinSec: '最小耗时（秒）', subEvents: '触发事件',
    subWebPush: '浏览器离线推送', wpChecking: '正在检查浏览器推送状态...',
    btnWpSubscribe: '开启浏览器推送', btnWpUnsubscribe: '取消订阅', btnWpTest: '测试浏览器推送',
    wpHint: '需通过 HTTPS 或本机 localhost 打开。Chrome 离线推送走 FCM，Edge / Firefox 通常直连可用，iOS Safari 需先添加到主屏幕。',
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
    btnCopy: '复制', btnCopyJobId: '复制 jobId', copiedJobId: '已复制 jobId: ',
    lblContinuation: '会话续接', lblFromJobId: '续接自',
    jobStatusRunning: '运行中', jobStatusCompleted: '已完成', jobStatusFailed: '失败', jobStatusKilled: '已终止',
    jobKillConfirm: '终止该任务？', procKillConfirm: '结束该进程及其子进程？',
    jobsLoadFailed: '加载任务失败: ', procsLoadFailed: '加载进程失败: ',
    adminSetupHint: '创建本地管理员账号，密码至少 8 位。',
    authSubLogin: '输入管理员账号和密码。',
    authTitleLogin: '管理员登录',
    btnCreateAndEdit: '创建并编辑', btnExportGroups: '导出分组', btnImportGroups: '导入分组',
    btnInitAdmin: '创建管理员', btnInitAdminShort: '初始化账号', btnLogin: '登录',
    btnSaveSecurity: '保存安全设置', btnSkipSetup: '暂不设置', btnUpdatePassword: '更新密码',
    btnUploadIcon: '上传图标',
    hdrImportGroups: '导入分组', hdrImportPools: '导入模型池',
    lblAutoRefresh: '自动刷新', lblCurrentPassword: '当前密码',
    lblLogsErrorsOnly: '仅看错误', phLogsToolFilter: '按工具过滤...',
    lblIconFile: 'PNG 图标文件', lblIconName: '图标名称',
    lblImportGroupsReplace: '替换现有分组', lblImportPoolsReplace: '替换现有模型池',
    lblNewPassword: '新密码', lblPassword: '密码', lblPasswordConfirm: '确认密码',
    lblRequireLoopbackLogin: '本机访问也需要登录', lblTrustedRoots: '信任目录',
    lblEgressDlp: '启用敏感读取拦截与出站脱敏', lblDenyReadPaths: '不可读取目录 / 路径规则（每行一个）',
    lblStripEnv: '子进程剥离敏感环境变量',
    lblSessionProbe: '会话诊断探针日志',
    lblCustomRedaction: '自定义脱敏关键词（每行一条）',
    phCustomRedaction: 'INTERNAL_API_KEY\nmy-secret-token',
    lblPrivacyBlocklist: '隐私窗口屏蔽列表（每行一条，支持 * 通配符）',
    phPrivacyBlocklist: '1Password\nKeePass\n*Vault*',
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
    phStratSearch: '搜索进程 / 窗口类 / 控件...', phTrustedRoots: 'e.g. ~/Projects',
    phDenyReadPaths: '每行一个目录或通配符，如 ~/.ssh 或 *.vault',
    presetCode: '代码', presetFull: '全部', presetGui: 'GUI', presetReadonly: '只读',
    secIconsSub: 'find_icon 用的 PNG 模板', secIconsTitle: '图标库',
    secLogsSub: '审计记录与网关输出', secLogsTitle: '日志',
    secSecuritySub: '管理员账号与目录白名单', secSecurityTitle: '安全',
    subAccessControl: '访问控制', subAdminAccount: '管理员账号',
    thElapsed: '耗时', thOrigin: '来源', thTier: '层级',
    sourceBuiltin: '内置', sourceCustom: '自定义',
    iconUploaded: '图标已上传', iconDeleted: '图标已删除',
    iconDeleteConfirm: '确认删除自定义图标 ', iconInvalidFile: '请选择 PNG 图片文件',
    iconTooLarge: 'PNG 文件不能超过 256 KB',
    iconsLoadFailed: '加载图标库失败: ', logsLoadFailed: '加载日志失败: ',
    copiedText: '已复制: ', copyPrompt: '请手动复制:',
    statusOk: '成功', statusErr: '失败',
  },
  en: {
    title: 'ComputerMcp Console', stateRunning: 'Running', statePaused: 'Paused',
    btnPause: 'Pause', btnResume: 'Resume', btnRefresh: 'Refresh', btnLogout: 'Logout',
    btnThemeTitle: 'Toggle theme',
    tabOverview: 'Overview', tabGroups: 'Groups', tabModels: 'Models', tabStrategy: 'Strategy', tabSettings: 'Settings',
    secApprovalsTitle: 'Approvals', secApprovalsSub: 'Out-of-band approval queue with caller attribution (single-use)',
    thApprovalId: 'ID', thSource: 'Source', thRisk: 'Risk', thTool: 'Tool', thTarget: 'Target Preview', thExpires: 'Expires', thActions: 'Actions',
    btnApprove: 'Approve', btnDeny: 'Deny', btnJumpApprovals: 'View All',
    globalPendingLabel: 'Pending',
    noPendingApprovals: 'No pending approvals',
    approvalApproved: 'Approval granted', approvalDenied: 'Approval denied', approvalFailed: 'Approval action failed: ',
    secMetricsTitle: 'Token & Telemetry', secMetricsSub: 'Live calls, savings, and static schema overhead',
    kpiCalls: 'Total Calls', kpiErrors: 'Errors', kpiTotalTok: 'Est. Total Tokens', kpiSavedTok: 'Saved Image Tokens', kpiSchemaTok: 'Schema Overhead',
    secActiveGroupsTitle: 'Active Endpoint Groups', secActiveGroupsSub: 'Copy full MCP endpoint URL for your client', btnManageGroups: 'Manage Groups',
    secRoutesAndWorkers: 'Upstreams & Workers', secRoutesAndWorkersSub: 'Mounted upstream routes and local CLI availability', btnManageModels: 'Manage Models',
    subWorkerStatus: 'Worker CLI Channels', subRoutes: 'Route Health',
    secAuditTitle: 'Recent Audit & Blocks', secAuditSub: 'Recent records',
    subRouteTok: 'Tokens by Route', secRouteTokSub: 'Breakdown by endpoint group and upstream route',
    secQuickConnectTitle: 'Quick Connect', secQuickConnectSub: 'Pick a client and copy the MCP config snippet', btnCopySnippet: 'Copy Snippet',
    thPath: 'Path', thName: 'Name', thModules: 'Modules', thStatus: 'Status', thMode: 'Mode', thTime: 'Time', thDetail: 'Duration / Error',
    thRoute: 'Route', thCalls: 'Calls', thIoTok: 'In / Out / Img', thSaved: 'Saved', thVersion: 'Version', thImpact: 'Missing Impact',
    secGroupsTitle: 'Endpoint Groups', secGroupsSub: 'Create, edit, or delete custom /<slug> endpoints live',
    btnNewGroup: '+ New Group', hdrCreateGroup: 'Create Group', lblGroupPath: 'Path (/slug)', lblGroupName: 'Display Name', lblGroupQuick: 'Preset',
    btnCreate: 'Create', btnCancel: 'Cancel', btnSave: 'Save', btnDelete: 'Delete', btnCopyUrl: 'Copy URL',
    secPoolsTitle: 'Model Pools', secPoolsSub: 'coding / deep / free defaults; ordered fallback targets',
    btnNewPool: '+ New Pool', lblPoolName: 'Pool Name (a-z0-9_-)', lblPoolDesc: 'Description',
    secWorkersTitle: 'CLI & Model Policy', secWorkersSub: 'Live model discovery, channel/model toggles, and 429 auto-skip',
    btnRefreshAllModels: 'Refresh All', btnFetchModels: 'Fetch Models', btnSaveWorkerPolicy: 'Save Policy',
    subUpstreamApps: 'Mounted Upstream Routes', subGlobalPatterns: 'Global Disabled Patterns',
    globalPatternsHint: 'Comma-separated exact match or * wildcards (case-insensitive).',
    secStratTitle: 'StrategyCache v2', secStratSub: 'Ranking, demotions, and manual lockedMethod pin per control signature',
    btnExportJson: 'Export JSON', btnImportJson: 'Import JSON', btnClearCache: 'Clear All',
    hdrImportStrategy: 'Import Strategy Rules JSON', lblImportReplace: 'Replace all existing rules', btnDoImport: 'Import',
    thWinSig: 'Process / Class / Control', thRanked: 'Ranked Methods', thStats: 'Stats', thPin: 'Manual Pin',
    secGeneralTitle: 'General Settings', secGeneralSub: 'Persisted to runtime-settings.json and applied live', btnSaveSettings: 'Save Settings',
    unsavedChanges: 'Unsaved',
    subSwitches: 'Safety & Visual Toggles', subTimeoutsRules: 'Timeouts & Global Rule Files',
    lblHighRisk: 'High-Risk Approval Gate', lblDoubleEsc: 'Double-Esc Abort',
    lblEdgeGlow: 'EdgeGlowOverlay', lblCoachOverlay: 'CoachOverlay',
    lblHoldMs: 'Default Click Hold (ms)', lblScreenshotFormat: 'Screenshot Format', lblScreenshotMaxWidth: 'Screenshot Max Width px (0=orig)', lblScreenshotQuality: 'JPEG Quality (30-95)',
    lblRunCmdTimeout: 'run_cmd default timeout (ms)', lblWorkerTimeout: 'dispatch_worker default timeout (ms)',
    lblWorkerBindingIdleTtl: 'Worker fromJobId session idle TTL (min)',
    lblUserGuardMs: 'User Input Guard (ms, 0=off)',
    lblApprovalSyncWaitMs: 'Approval Sync Wait (ms)',
    lblClientTimeouts: 'Client Timeout Overrides',
    clientTimeoutsHint: 'Matches client name substring. Leave blank to keep default.',
    btnAddClientTimeout: '+ Add Rule',
    phTimeoutClient: 'Client substring, e.g. claude',
    phTimeoutRunCmd: 'run_cmd timeout ms',
    phTimeoutWorker: 'worker timeout ms',
    noClientTimeouts: 'No override rules',
    unsavedBarHint: 'Unsaved settings changes',
    btnDiscardChanges: 'Discard',
    btnSaveAllSettings: 'Save Settings',
    lblGlobalRuleFiles: 'Global rule filenames', lblProtectedDirs: 'Protected directories',
    secEnvTitle: 'Environment Probe', loadingProbe: 'Loading probe report...', btnReprobe: 'Re-probe',
    subShell: 'Shell', subRuntime: 'Script Runtime', subCli: 'CLI Tools', subTools: 'Acceleration Tools',
    secNotifyTitle: 'Outbound Notifications', secNotifySub: 'Secrets via CMCP_* / COMPUTER_MCP_NOTIFY_* env vars.',
    btnAddChannel: '+ Add Channel', btnTestAll: 'Test All', btnSaveNotify: 'Save Notifications',
    lblNotifyEnabled: 'Enable Notifications', lblNotifyMinSec: 'Min Elapsed (sec)', subEvents: 'Events',
    subWebPush: 'Browser Push (Web Push)', wpChecking: 'Checking browser push status...',
    btnWpSubscribe: 'Enable Browser Push', btnWpUnsubscribe: 'Unsubscribe', btnWpTest: 'Test Browser Push',
    wpHint: 'Requires HTTPS or localhost. Chrome uses FCM; Edge/Firefox usually work directly; iOS Safari requires Add to Home Screen.',
    evtCompleted: 'job_completed', evtFailed: 'job_failed',
    secAuthNetTitle: 'Auth & Network', secAuthNetSub: 'Gateway bind, external URL, OAuth 2.1, and active sessions',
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
    btnCopy: 'Copy', btnCopyJobId: 'Copy jobId', copiedJobId: 'Copied jobId: ',
    lblContinuation: 'Session', lblFromJobId: 'fromJobId',
    jobStatusRunning: 'Running', jobStatusCompleted: 'Completed', jobStatusFailed: 'Failed', jobStatusKilled: 'Killed',
    jobKillConfirm: 'Terminate this job?', procKillConfirm: 'End this process tree?',
    jobsLoadFailed: 'Failed to load jobs: ', procsLoadFailed: 'Failed to load processes: ',
    adminSetupHint: 'Create a local admin account (password >= 8 chars).',
    authSubLogin: 'Sign in with your administrator credentials.',
    authTitleLogin: 'Admin Login',
    btnCreateAndEdit: 'Create & Edit', btnExportGroups: 'Export Groups', btnImportGroups: 'Import Groups',
    btnInitAdmin: 'Create Admin', btnInitAdminShort: 'Init Account', btnLogin: 'Sign In',
    btnSaveSecurity: 'Save Security Settings', btnSkipSetup: 'Skip for Now', btnUpdatePassword: 'Update Password',
    btnUploadIcon: 'Upload Icon',
    hdrImportGroups: 'Import Groups JSON', hdrImportPools: 'Import Pools JSON',
    lblAutoRefresh: 'Auto Refresh', lblCurrentPassword: 'Current Password',
    lblLogsErrorsOnly: 'Errors only', phLogsToolFilter: 'Filter by tool...',
    lblIconFile: 'PNG Icon File', lblIconName: 'Icon Name',
    lblImportGroupsReplace: 'Replace Existing Groups', lblImportPoolsReplace: 'Replace Existing Pools',
    lblNewPassword: 'New Password', lblPassword: 'Password', lblPasswordConfirm: 'Confirm Password',
    lblRequireLoopbackLogin: 'Require Login on Loopback', lblTrustedRoots: 'Trusted Workspace Roots',
    lblEgressDlp: 'Enable Sensitive Read Blocking & Output Redaction', lblDenyReadPaths: 'Non-Readable Paths (one per line)',
    lblStripEnv: 'Strip Sensitive Child Env Vars',
    lblSessionProbe: 'Session Diagnostic Probe Log',
    lblCustomRedaction: 'Custom Redaction Keywords (one per line)',
    phCustomRedaction: 'INTERNAL_API_KEY\nmy-secret-token',
    lblPrivacyBlocklist: 'Privacy Window Blocklist (one per line, supports *)',
    phPrivacyBlocklist: '1Password\nKeePass\n*Vault*',
    lblUsername: 'Username',
    logSourceAudit: 'Audit Log', logSourceGateway: 'Gateway Log',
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
    phStratSearch: 'Search process / class / control...', phTrustedRoots: 'e.g. ~/Projects',
    phDenyReadPaths: 'One directory or glob per line, e.g. ~/.ssh or *.vault',
    presetCode: 'Coding', presetFull: 'Full Access', presetGui: 'GUI Automation', presetReadonly: 'Read-only Audit',
    secIconsSub: 'Built-in and custom PNG templates used by find_icon.', secIconsTitle: 'Icon Library',
    secLogsSub: 'Redacted local audit entries and gateway log tail', secLogsTitle: 'Logs',
    secSecuritySub: 'Local admin account and workspace access rules', secSecurityTitle: 'Security',
    subAccessControl: 'Access Control', subAdminAccount: 'Admin Account',
    thElapsed: 'Elapsed', thOrigin: 'Origin', thTier: 'Tier',
    sourceBuiltin: 'builtin', sourceCustom: 'custom',
    iconUploaded: 'Icon uploaded', iconDeleted: 'Icon deleted',
    iconDeleteConfirm: 'Delete custom icon ', iconInvalidFile: 'Please select a PNG image file',
    iconTooLarge: 'PNG file must be <= 256 KB',
    iconsLoadFailed: 'Failed to load icons: ', logsLoadFailed: 'Failed to load logs: ',
    copiedText: 'Copied: ', copyPrompt: 'Copy manually:',
    statusOk: 'OK', statusErr: 'Error',
  }
};

const VALID_TABS = ['overview', 'groups', 'models', 'strategy', 'logs', 'jobs', 'settings'];

let curLang = (localStorage.getItem('cmcp_lang') || ((navigator.language || '').toLowerCase().startsWith('zh') ? 'zh' : 'en'));
if (!I18N[curLang]) curLang = 'zh';

let curTheme = document.documentElement.getAttribute('data-theme') || 'dark';
if (curTheme !== 'light' && curTheme !== 'dark') curTheme = 'dark';

let curTab = getTabFromHash();

let curSettings = null;
let curEnv = null;
let curOverview = null;
let curApprovals = [];
let curGroupsMeta = { groups: [], modules: ['file', 'search', 'shell', 'worker', 'gui', 'upstream'], toolsByModule: {}, modelPools: [], reservedPaths: [] };
let curWorkerOverview = null;
let curStrategy = { items: [], knownMethods: ['uia_invoke', 'uia_value', 'bg_message', 'physical_click', 'ocr_fallback'] };
let draftGroups = [];
let draftChannels = [];
let draftClientTimeouts = [];
let draftWorkerPolicy = {
  disabledChannels: [],
  disabledModels: {},
  globalDisabledModelPatterns: [],
  discoveredModelsCache: {},
  lastModelRefreshUtc: null,
  tiers: []
};

// Lightweight render signatures to eliminate polling DOM flicker and preserve text selection
const lastRenderSig = {
  approvals: '',
  overview: '',
  audit: '',
  logs: '',
  logsTools: '',
  jobs: '',
  jobDetail: '',
  procs: '',
};

function shouldRender(key, sig, force = false) {
  if (!force && lastRenderSig[key] === sig) return false;
  lastRenderSig[key] = sig;
  return true;
}

function resetRenderSigs() {
  for (const k of Object.keys(lastRenderSig)) lastRenderSig[k] = '';
}

function t(k) { return (I18N[curLang] && I18N[curLang][k]) || (I18N.zh && I18N.zh[k]) || k; }
function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c])); }
const EMPTY_ICON_SVG = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="3" y="4" width="18" height="16" rx="2"/><path d="M3 10h18"/><path d="M8 15h8"/></svg>';
function emptyStateHtml(text) {
  return `<div class="empty-state">${EMPTY_ICON_SVG}<span>${esc(text)}</span></div>`;
}
function toast(msg) {
  const el = document.getElementById('toast');
  if (!el) return;
  el.textContent = msg;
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

// -------- Theme (Dark / Light) --------
function applyTheme(theme, persist = false) {
  curTheme = theme === 'light' ? 'light' : 'dark';
  document.documentElement.setAttribute('data-theme', curTheme);
  if (persist) {
    try { localStorage.setItem('cmcp_theme', curTheme); } catch {}
  }
  const btn = document.getElementById('btnTheme');
  if (btn) {
    btn.textContent = curTheme === 'dark' ? '☀' : '☾';
    btn.setAttribute('aria-label', t('btnThemeTitle'));
  }
}

function toggleTheme() {
  applyTheme(curTheme === 'dark' ? 'light' : 'dark', true);
}

// -------- URL Hash Routing --------
function getTabFromHash() {
  const raw = String(location.hash || '').replace(/^#/, '').trim().toLowerCase();
  return VALID_TABS.includes(raw) ? raw : 'overview';
}

function syncHashForTab(name) {
  const targetHash = '#' + name;
  if (location.hash === targetHash) return;
  try {
    history.replaceState(null, '', targetHash);
  } catch {
    location.hash = targetHash;
  }
}

window.addEventListener('hashchange', () => {
  const next = getTabFromHash();
  if (next !== curTab) {
    switchTab(next, { syncHash: false });
  }
});

// -------- Settings Dirty Tracking --------
const settingsDirty = { general: false, notify: false, security: false };

function setDirtyHint(id, dirty) {
  const el = document.getElementById(id);
  if (el) el.classList.toggle('hide', !dirty);
  if (id === 'settingsDirtyHint') settingsDirty.general = !!dirty;
  else if (id === 'notifyDirtyHint') settingsDirty.notify = !!dirty;
  else if (id === 'securityDirtyHint') settingsDirty.security = !!dirty;
  updateDirtySaveBar();
}

function updateDirtySaveBar() {
  const bar = document.getElementById('dirtySaveBar');
  const anyDirty = settingsDirty.general || settingsDirty.notify || settingsDirty.security;
  const showBar = anyDirty && curTab === 'settings';
  if (bar) bar.classList.toggle('hide', !showBar);
  document.body.classList.toggle('has-dirty-bar', showBar);
}

function clearAllSettingsDirty() {
  setDirtyHint('settingsDirtyHint', false);
  setDirtyHint('notifyDirtyHint', false);
  setDirtyHint('securityDirtyHint', false);
}

function discardSettingsChanges() {
  if (!curSettings) return;
  renderSettings();
  toast(curLang === 'zh' ? '已放弃未保存更改' : 'Discarded unsaved changes');
}

function bindSettingsDirtyListeners() {
  const map = [
    ['settingsGeneralCard', 'settingsDirtyHint'],
    ['settingsNotifyCard', 'notifyDirtyHint'],
    ['settingsSecurityCard', 'securityDirtyHint'],
  ];
  for (const [cardId, hintId] of map) {
    const card = document.getElementById(cardId);
    if (!card) continue;
    const mark = (ev) => {
      const tag = ev.target && ev.target.tagName;
      if (tag === 'INPUT' || tag === 'SELECT' || tag === 'TEXTAREA') {
        if (ev.target.id === 'pwCurrent' || ev.target.id === 'pwNew') return;
        setDirtyHint(hintId, true);
      }
    };
    card.addEventListener('input', mark);
    card.addEventListener('change', mark);
  }
}

// -------- Scroll Right-Edge Fade Hints --------
function updateElScrollHint(el) {
  if (!el) return;
  const hasRight = el.scrollWidth > el.clientWidth + 2 && (el.scrollLeft + el.clientWidth) < (el.scrollWidth - 2);
  el.classList.toggle('has-scroll-right', hasRight);
}

function syncScrollHints() {
  document.querySelectorAll('.tab-bar, .kv-table-scroll').forEach(updateElScrollHint);
}

function bindScrollHints() {
  const onScroll = (ev) => {
    const target = ev.target;
    if (target && target.classList && (target.classList.contains('tab-bar') || target.classList.contains('kv-table-scroll'))) {
      updateElScrollHint(target);
    }
  };
  document.addEventListener('scroll', onScroll, true);
  window.addEventListener('resize', () => requestAnimationFrame(syncScrollHints));
  setTimeout(syncScrollHints, 120);
}

// -------- Global Escape Key Handler --------
document.addEventListener('keydown', (ev) => {
  if (ev.key !== 'Escape') return;

  const jobCard = document.getElementById('jobDetailCard');
  if (jobCard && !jobCard.classList.contains('hide')) {
    closeJobDetail();
    return;
  }

  for (const boxId of ['newGroupBox', 'groupsImportBox', 'newPoolBox', 'poolsImportBox', 'stratImportBox']) {
    const box = document.getElementById(boxId);
    if (box && !box.classList.contains('hide')) {
      box.classList.add('hide');
      return;
    }
  }

  const authOv = document.getElementById('authOverlay');
  if (authOv && !authOv.classList.contains('hide') && curAuthStatus && !curAuthStatus.authRequired) {
    skipAuthOverlay();
  }
});

// -------- Admin Auth --------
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
      btnAdminAuth.textContent = curAuthStatus.initialized ? (curLang === 'zh' ? '管理员登录' : 'Admin Login') : t('btnInitAdminShort');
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
    document.getElementById('authTitle').textContent = authMode === 'setup' ? t('btnInitAdmin') : t('authTitleLogin');
    document.getElementById('authSub').textContent = authMode === 'setup'
      ? t('adminSetupHint')
      : t('authSubLogin');
    document.getElementById('authConfirmWrap').classList.toggle('hide', authMode !== 'setup');
    document.getElementById('authSubmitBtn').textContent = authMode === 'setup' ? '创建并进入' : '登录';
    const skipBtn = document.getElementById('authSkipBtn');
    if (skipBtn) {
      skipBtn.classList.toggle('hide', !!curAuthStatus.authRequired);
      skipBtn.textContent = authMode === 'setup' ? '暂不设置，先进入控制台' : '取消';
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

function collectSecurityPatch() {
  const roots = document.getElementById('optTrustedWorkspaceRoots').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
  const denyPaths = document.getElementById('optSensitiveReadDenyPaths').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
  const redactionKeywords = document.getElementById('optCustomRedactionKeywords').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
  const privacyBlocklist = document.getElementById('optPrivacyWindowBlocklist').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
  return {
    requireLoginOnLoopback: document.getElementById('optRequireLoginOnLoopback').checked,
    trustedWorkspaceRoots: roots,
    egressDlpEnabled: document.getElementById('optEgressDlpEnabled').checked,
    stripSensitiveChildEnvVars: document.getElementById('optStripSensitiveChildEnvVars').checked,
    sessionProbeEnabled: document.getElementById('optSessionProbeEnabled').checked,
    sensitiveReadDenyPaths: denyPaths,
    customRedactionKeywords: redactionKeywords,
    privacyWindowBlocklist: privacyBlocklist
  };
}

async function saveSecuritySettings() {
  await quickPatch(collectSecurityPatch());
}

async function changeAdminPassword() {
  const currentPassword = document.getElementById('pwCurrent').value;
  const newPassword = document.getElementById('pwNew').value;
  if (!currentPassword || !newPassword) { toast('请填写当前密码和新密码'); return; }
  try {
    await api('/api/admin/auth/password', { method: 'POST', body: JSON.stringify({ currentPassword, newPassword }) });
    document.getElementById('pwCurrent').value = '';
    document.getElementById('pwNew').value = '';
    toast('管理员密码已更新，其他会话已失效');
    await checkAdminAuth();
  } catch (e) { toast('更新密码失败: ' + e.message); }
}

function toggleGroupsImportBox() { document.getElementById('groupsImportBox').classList.toggle('hide'); }
async function exportGroupsJson() {
  try {
    const data = await api('/api/groups/export');
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'endpoint-groups.json'; a.click(); URL.revokeObjectURL(a.href);
    toast('已导出 endpoint-groups.json');
  } catch (e) { toast('导出失败: ' + e.message); }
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
  } catch (e) { toast('导入失败: ' + e.message); }
}

function togglePoolsImportBox() { document.getElementById('poolsImportBox').classList.toggle('hide'); }
async function exportPoolsJson() {
  try {
    const data = await api('/api/workers/pools/export');
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = 'model-pools.json'; a.click(); URL.revokeObjectURL(a.href);
    toast('已导出 model-pools.json');
  } catch (e) { toast('导出失败: ' + e.message); }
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
  } catch (e) { toast('导入失败: ' + e.message); }
}

async function copyText(text, customToast) {
  try {
    await navigator.clipboard.writeText(text);
    toast(customToast || (t('copiedText') + text));
  } catch {
    prompt(t('copyPrompt'), text);
  }
}

function copyJobId(jobId) {
  if (!jobId) return;
  copyText(jobId, t('copiedJobId') + jobId);
}

function copySelectedJobId() {
  if (selectedJobId) copyJobId(selectedJobId);
}

// -------- i18n & Tabs --------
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
  if (bl) bl.textContent = curLang === 'zh' ? 'EN' : '中文';
  applyTheme(curTheme, false);
  if (curSettings) updateHeaderState();
}

function toggleLang() {
  curLang = curLang === 'zh' ? 'en' : 'zh';
  localStorage.setItem('cmcp_lang', curLang);
  resetRenderSigs();
  applyI18n();
  renderApprovals(true);
  if (curOverview) renderOverview(curOverview, true);
  renderGroups();
  renderPools();
  renderWorkers();
  renderStrategyTable();
  renderIcons();
  if (curLogsData) renderLogs(curLogsData, true);
  renderJobs(true);
  renderSpawnedProcs(true);
}

function applyActiveTabUi(name) {
  document.querySelectorAll('.tab-btn').forEach(b => {
    const active = b.dataset.tab === name;
    b.classList.toggle('active', active);
    b.setAttribute('aria-selected', active ? 'true' : 'false');
  });
  document.querySelectorAll('.tab-pane').forEach(p => p.classList.toggle('active', p.id === 'pane-' + name));
}

function switchTab(name, opts = {}) {
  const next = VALID_TABS.includes(name) ? name : 'overview';
  curTab = next;
  applyActiveTabUi(next);
  updateDirtySaveBar();
  if (opts.syncHash !== false) {
    syncHashForTab(next);
  }
  refreshVisibleTab();
  requestAnimationFrame(syncScrollHints);
}

function refreshVisibleTab(force = false) {
  if (curTab === 'groups') loadGroups();
  else if (curTab === 'models') loadWorkerOverview();
  else if (curTab === 'strategy') { loadStrategy(); loadIcons(); }
  else if (curTab === 'logs') loadLogs(force);
  else if (curTab === 'jobs') refreshJobsPane(force);
  else if (curTab === 'overview') { loadOverview(force); loadAuditRecent(force); loadApprovals(force); }
}

function jumpToApprovals() {
  switchTab('overview');
  const card = document.getElementById('approvalsCard');
  if (card) card.scrollIntoView({ behavior: 'smooth', block: 'start' });
}

function updateHeaderState() {
  const paused = !!curSettings?.paused;
  const dot = document.getElementById('hdrDot');
  const st = document.getElementById('hdrState');
  const bp = document.getElementById('btnPause');
  if (dot) dot.className = 'brand-dot' + (paused ? ' paused' : '');
  if (st) {
    st.textContent = paused ? t('statePaused') : t('stateRunning');
    st.className = 'badge with-dot ' + (paused ? 'warn' : 'ok');
  }
  if (bp) {
    bp.textContent = paused ? t('btnResume') : t('btnPause');
    bp.className = 'btn ' + (paused ? 'primary' : 'warn');
  }
}

// -------- Overview, Global Approval Banner & Audit --------
function renderGlobalApprovalBanner(pending) {
  const banner = document.getElementById('globalApprovalBanner');
  if (!banner) return;
  if (!pending.length) {
    banner.classList.add('hide');
    banner.innerHTML = '';
    return;
  }
  const first = pending[0];
  const src = [first.callerClient, first.endpointGroup ? `(${first.endpointGroup})` : ''].filter(Boolean).join(' ');
  const rawTarget = String(first.target || '');
  const preview = rawTarget.length > 72 ? rawTarget.slice(0, 72) + '...' : rawTarget;
  const countText = curLang === 'zh'
    ? `${pending.length} 条${t('globalPendingLabel')}`
    : `${pending.length} ${t('globalPendingLabel')}`;
  banner.classList.remove('hide');
  banner.innerHTML = `<div class="global-approval-inner">
    <div class="global-approval-info">
      <span class="badge warn with-dot">${esc(countText)}</span>
      <span class="badge info">${esc(first.riskLabel || '')}</span>
      <code>${esc(first.tool || '')}</code>
      ${src ? `<span class="sub">${esc(src)}</span>` : ''}
      <span class="global-approval-summary mono" title="${esc(rawTarget)}">${esc(preview)}</span>
    </div>
    <div class="approval-actions">
      <button class="btn primary small" type="button" onclick="decideApproval('${esc(first.id)}', true)">${esc(t('btnApprove'))}</button>
      <button class="btn danger small" type="button" onclick="decideApproval('${esc(first.id)}', false)">${esc(t('btnDeny'))}</button>
      <button class="btn small" type="button" onclick="jumpToApprovals()">${esc(t('btnJumpApprovals'))}</button>
    </div>
  </div>`;
}

function renderApprovals(force = false) {
  const pending = (curApprovals || []).filter(i => i && i.status === 'pending');
  const sig = JSON.stringify([
    curLang,
    pending.map(i => [i.id, i.status, i.callerClient, i.endpointGroup, i.riskLabel, i.tool, i.target, i.expiresAtUtc])
  ]);
  if (!shouldRender('approvals', sig, force)) return;

  const badge = document.getElementById('approvalPendingCount');
  const tabBadge = document.getElementById('tabApprovalBadge');
  if (badge) {
    badge.textContent = pending.length;
    badge.className = 'badge ' + (pending.length ? 'warn with-dot' : '');
  }
  if (tabBadge) {
    tabBadge.textContent = pending.length;
    tabBadge.className = pending.length ? 'badge warn' : 'badge hide';
  }

  renderGlobalApprovalBanner(pending);

  const tbody = document.querySelector('#approvalsTable tbody');
  if (!tbody) return;
  if (!pending.length) {
    tbody.innerHTML = `<tr><td colspan="7">${emptyStateHtml(t('noPendingApprovals'))}</td></tr>`;
    requestAnimationFrame(syncScrollHints);
    return;
  }
  tbody.innerHTML = pending.map(item => {
    const src = [item.callerClient, item.endpointGroup ? `(${item.endpointGroup})` : ''].filter(Boolean).join(' ') || '-';
    const rawTarget = String(item.target || '');
    const preview = rawTarget.length > 84 ? rawTarget.slice(0, 84) + '...' : rawTarget;
    const exp = item.expiresAtUtc ? new Date(item.expiresAtUtc).toLocaleTimeString() : '-';
    return `<tr>
      <td data-label="${esc(t('thApprovalId'))}"><code>${esc(item.id)}</code></td>
      <td data-label="${esc(t('thSource'))}"><span class="badge info">${esc(src)}</span></td>
      <td data-label="${esc(t('thRisk'))}"><span class="badge warn">${esc(item.riskLabel)}</span></td>
      <td data-label="${esc(t('thTool'))}"><code>${esc(item.tool)}</code></td>
      <td data-label="${esc(t('thTarget'))}" title="${esc(rawTarget)}"><code>${esc(preview)}</code></td>
      <td data-label="${esc(t('thExpires'))}" class="muted mono">${esc(exp)}</td>
      <td data-label="${esc(t('thActions'))}"><div class="approval-actions">
        <button class="btn primary small" type="button" onclick="decideApproval('${esc(item.id)}', true)">${esc(t('btnApprove'))}</button>
        <button class="btn danger small" type="button" onclick="decideApproval('${esc(item.id)}', false)">${esc(t('btnDeny'))}</button>
      </div></td>
    </tr>`;
  }).join('');
  requestAnimationFrame(syncScrollHints);
}

async function loadApprovals(force = false) {
  try {
    curApprovals = (await api('/api/approvals')).items || [];
    renderApprovals(force);
  } catch {}
}

async function decideApproval(id, approve) {
  try {
    await api(`/api/approvals/${encodeURIComponent(id)}/decide`, { method: 'POST', body: JSON.stringify({ approve: !!approve }) });
    toast(approve ? t('approvalApproved') : t('approvalDenied'));
    await loadApprovals(true);
  } catch (e) { toast(t('approvalFailed') + e.message); }
}

function renderOverview(data, force = false) {
  if (!data) return;
  const sig = JSON.stringify([curLang, data]);
  const updatedEl = document.getElementById('metricsUpdated');
  if (updatedEl) updatedEl.textContent = t('updatedAt') + new Date().toLocaleTimeString();
  if (!shouldRender('overview', sig, force)) return;

  const health = data.health || {};
  const tok = data.tokens || {};
  const totals = tok.totals || {};
  const schema = tok.schemaOverhead || {};

  document.getElementById('hdrVersion').textContent = 'v' + (health.version || '__CMCP_VERSION__');
  const il = document.getElementById('hdrIl');
  il.textContent = data.elevated ? 'High-IL' : 'Medium-IL';
  il.className = 'badge ' + (data.elevated ? 'warn' : 'ok');

  document.getElementById('kpiCalls').textContent = totals.calls ?? 0;
  const errEl = document.getElementById('kpiErrors');
  errEl.textContent = totals.errors ?? 0;
  errEl.className = 'val ' + ((totals.errors ?? 0) > 0 ? 'bad' : '');
  document.getElementById('kpiTotalTok').textContent = totals.totalTokens ?? 0;
  document.getElementById('kpiSavedTok').textContent = totals.savedImageTokens ?? 0;
  document.getElementById('kpiSchemaTok').textContent = `${schema.totalEstimatedTokens ?? 0} (${schema.context200kPercent ?? 0}%)`;

  const groups = data.groups || [];
  const ovGrpBody = document.querySelector('#ovGroupsTable tbody');
  if (ovGrpBody) {
    ovGrpBody.innerHTML = groups.map(g => {
      const url = `${location.origin}${g.path}`;
      const mods = (g.enabledModules || []).map(m => `<code>${esc(m)}</code>`).join(' ');
      const st = g.enabled ? '<span class="badge ok with-dot">启用</span>' : '<span class="badge bad">禁用</span>';
      const guard = g.safetyGuardEnabled === false ? ' <span class="badge bad">护栏关</span>' : '';
      return `<tr>
        <td data-label="${esc(t('thPath'))}"><code>${esc(g.path)}</code></td>
        <td data-label="${esc(t('thName'))}">${esc(g.name)}</td>
        <td data-label="${esc(t('thModules'))}">${mods || '-'}</td>
        <td data-label="${esc(t('thStatus'))}">${st}${guard}</td>
        <td data-label="${esc(t('thActions'))}"><button class="btn small" type="button" onclick="copyText('${esc(url)}')">${esc(t('btnCopyUrl'))}</button></td>
      </tr>`;
    }).join('') || '<tr><td colspan="5" class="muted">-</td></tr>';
  }

  const routes = Object.entries(health.routes || {});
  document.querySelector('#routesTable tbody').innerHTML = routes.map(([p, r]) =>
    `<tr><td><code>${esc(p)}</code></td><td>${esc(r.id)}</td><td class="muted">${esc(r.mode)}</td><td><span class="badge ${r.state === 'connected' ? 'ok with-dot' : (r.state === 'disabled' ? 'warn' : 'bad')}">${esc(r.state)}</span></td></tr>`
  ).join('') || '<tr><td colspan="4" class="muted">无</td></tr>';

  const byRoute = Object.entries(tok.byRoute || {});
  document.querySelector('#routeTokTable tbody').innerHTML = byRoute.map(([p, r]) =>
    `<tr><td><code>${esc(p)}</code></td><td class="mono">${r.calls ?? 0}</td><td class="muted mono">${r.inputTokens ?? 0} / ${r.outputTextTokens ?? 0} / ${r.outputImageTokens ?? 0}</td><td class="mono" style="color:var(--ok)">${r.savedImageTokens ?? 0}</td></tr>`
  ).join('') || '<tr><td colspan="4" class="muted">暂无调用</td></tr>';

  const oauth = data.oauth || {};
  window._qcBaseUrl = (health.externalUrl || location.origin || 'http://127.0.0.1:8090').replace(/\/+$/, '');
  window._qcRoutePath = health.computerRoutePath || '/computer';
  renderQuickConnect();

  const authInfo = document.getElementById('authNetInfo');
  if (authInfo) {
    authInfo.innerHTML = [
      ['监听地址 (listen)', health.listen],
      ['外部访问地址 (externalUrl)', health.externalUrl],
      ['OAuth 密码已配置', oauth.passwordConfigured ? '是' : '否'],
      ['已注册 OAuth 客户端', oauth.registeredClients ?? 0],
      ['活跃 Token / 会话', `${oauth.activeTokens ?? 0} / ${oauth.activeSessions ?? 0}`],
      ['进程权限等级', data.elevated ? 'High-IL (管理员)' : 'Medium-IL (普通)'],
      ['运行时间', `${health.uptimeSec ?? 0}s`],
    ].map(([k, v]) => `<div class="kv-row"><span class="kv-k">${esc(k)}</span><code>${esc(v)}</code></div>`).join('');
  }
}

async function loadOverview(force = false) {
  try {
    const data = await api('/api/overview');
    curOverview = data;
    renderOverview(data, force);
  } catch {}
}

let _qcClient = 'gemini';
function setQuickConnectClient(client) {
  _qcClient = client;
  for (const k of ['gemini', 'claude', 'cursor']) {
    const btn = document.getElementById('qcBtn' + k[0].toUpperCase() + k.slice(1));
    if (btn) btn.classList.toggle('primary', k === client);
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
  copyText(buildQuickConnectSnippet(_qcClient));
}

async function loadAuditRecent(force = false) {
  try {
    const data = await api('/api/audit/recent?limit=30');
    const items = data.items || [];
    const sig = JSON.stringify([curLang, data.total, data.errors, data.blocked, items]);
    if (!shouldRender('audit', sig, force)) return;

    const badges = document.getElementById('auditSummaryBadges');
    if (badges) {
      badges.innerHTML = `<span class="badge">总 ${data.total ?? 0}</span>` +
        `<span class="badge ${(data.errors ?? 0) > 0 ? 'bad' : ''}">错 ${data.errors ?? 0}</span>` +
        `<span class="badge ${(data.blocked ?? 0) > 0 ? 'warn' : ''}">拦 ${data.blocked ?? 0}</span>`;
    }
    const tbody = document.querySelector('#auditTable tbody');
    if (!tbody) return;
    tbody.innerHTML = items.length ? items.map(it => {
      const tm = it.ts ? new Date(it.ts).toLocaleTimeString() : '-';
      const detail = it.ok ? `${it.elapsedMs ?? 0}ms` : `${it.elapsedMs ?? 0}ms · ${it.error || 'error'}`;
      return `<tr>
        <td class="muted mono">${esc(tm)}</td>
        <td><code>${esc(it.tool || '-')}</code></td>
        <td><span class="badge ${it.ok ? 'ok' : 'bad'}">${it.ok ? 'OK' : 'ERR'}</span></td>
        <td class="${it.ok ? 'muted mono' : 'mono'}" style="${it.ok ? '' : 'color:var(--err-text)'}">${esc(detail.slice(0, 120))}</td>
      </tr>`;
    }).join('') : '<tr><td colspan="4" class="muted">暂无审计记录</td></tr>';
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
  } catch (e) { toast('加载分组失败: ' + e.message); }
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
    full: ['file', 'search', 'shell', 'worker', 'gui', 'upstream'],
    code: ['file', 'search', 'shell', 'worker'],
    gui: ['gui'],
    readonly: ['file', 'search'],
  }[preset] || ['file', 'search', 'shell', 'worker', 'gui', 'upstream'];
  try {
    await api('/api/groups', {
      method: 'POST',
      body: JSON.stringify({
        path, name, enabled: true,
        enabledModules: presetMods,
        disabledTools: [],
        safetyGuardEnabled: true,
        injectWorkspaceRules: preset !== 'gui',
        allowedModelPools: []
      })
    });
    closeNewGroupForm();
    document.getElementById('newGrpPath').value = '';
    document.getElementById('newGrpName').value = '';
    toast('已创建分组 ' + path);
    await loadGroups();
    await loadOverview(true);
  } catch (e) { toast('创建失败: ' + e.message); }
}

function toggleGroupModule(idx, mod, checked) {
  const g = draftGroups[idx]; if (!g) return;
  const set = new Set((g.enabledModules || []).map(x => x.toLowerCase()));
  if (checked) set.add(mod); else set.delete(mod);
  g.enabledModules = Array.from(set);
}

function toggleGroupPool(idx, poolName, checked) {
  const g = draftGroups[idx]; if (!g) return;
  const set = new Set((g.allowedModelPools || []).map(x => x.toLowerCase()));
  if (checked) set.add(poolName.toLowerCase()); else set.delete(poolName.toLowerCase());
  g.allowedModelPools = Array.from(set);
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
    await loadOverview(true);
  } catch (e) { toast('保存失败: ' + e.message); }
}

async function deleteGroup(path) {
  if (!confirm(`确认删除端点分组 ${path} ？`)) return;
  try {
    await api(`/api/groups/${encodeURIComponent(path.replace(/^\/+/, ''))}`, { method: 'DELETE' });
    toast(`已删除分组 ${path}`);
    await loadGroups();
    await loadOverview(true);
  } catch (e) { toast('删除失败: ' + e.message); }
}

function renderGroups() {
  const wrap = document.getElementById('groupsList');
  if (!wrap) return;
  const allMods = curGroupsMeta.modules || ['file', 'search', 'shell', 'worker', 'gui', 'upstream'];
  const pools = curGroupsMeta.modelPools || [];
  wrap.innerHTML = draftGroups.map((g, idx) => {
    const fullUrl = `${location.origin}${g.path}`;
    const isDefault = g.path === '/computer';
    const modChecks = allMods.map(m => {
      const chk = (g.enabledModules || []).some(x => x.toLowerCase() === m.toLowerCase());
      return `<label class="check-pill"><input type="checkbox" ${chk ? 'checked' : ''} onchange="toggleGroupModule(${idx},'${esc(m)}',this.checked)" /><span>${esc(m)}</span></label>`;
    }).join('');
    const poolChecks = pools.length ? pools.map(p => {
      const chk = (g.allowedModelPools || []).some(x => x.toLowerCase() === String(p.name).toLowerCase());
      return `<label class="check-pill"><input type="checkbox" ${chk ? 'checked' : ''} onchange="toggleGroupPool(${idx},'${esc(p.name)}',this.checked)" /><code>${esc(p.name)}</code></label>`;
    }).join('') : '<span class="muted">暂无模型池</span>';
    const warnHtml = g.safetyGuardEnabled === false
      ? `<div class="warn-box">⚠ 安全护栏已关闭：将跳过软性命令拦截与人工审批门禁，仅保留电源控制硬拦截与密钥脱敏。请仅用于自带安全钩子的外部 Agent 引擎！</div>`
      : '';
    return `<div class="group-card ${g.enabled ? '' : 'disabled'}">
      <div class="card-head" style="margin-bottom:0">
        <div class="actions">
          <input type="checkbox" ${g.enabled ? 'checked' : ''} onchange="updateGroupField(${idx},'enabled',this.checked)" title="启用/禁用" />
          <code>${esc(g.path)}</code>
          <input type="text" value="${esc(g.name)}" style="width:160px" oninput="updateGroupField(${idx},'name',this.value)" />
          ${isDefault ? '<span class="badge info">默认主端</span>' : ''}
        </div>
        <div class="actions">
          <button class="btn small" type="button" onclick="copyText('${esc(fullUrl)}')">${esc(t('btnCopyUrl'))}</button>
          <button class="btn primary small" type="button" onclick="saveGroup(${idx})">${esc(t('btnSave'))}</button>
          ${isDefault ? '' : `<button class="btn danger small" type="button" onclick="deleteGroup('${esc(g.path)}')">${esc(t('btnDelete'))}</button>`}
        </div>
      </div>
      <div class="field">
        <label>启用模块 (enabledModules)</label>
        <div class="chip-row">${modChecks}</div>
      </div>
      <div class="field-grid">
        <div class="field">
          <label>禁用指定工具 (disabledTools，逗号分隔)</label>
          <input id="grp-dis-${idx}" type="text" value="${esc((g.disabledTools || []).join(', '))}" placeholder="e.g. fs_ops, run_cmd" />
        </div>
        <div class="field">
          <label>安全护栏与规则注入</label>
          <div class="chip-row">
            <label class="check-pill"><input type="checkbox" ${g.safetyGuardEnabled !== false ? 'checked' : ''} onchange="updateGroupField(${idx},'safetyGuardEnabled',this.checked)" /><span>安全护栏</span></label>
            <label class="check-pill"><input type="checkbox" ${g.injectWorkspaceRules !== false ? 'checked' : ''} onchange="updateGroupField(${idx},'injectWorkspaceRules',this.checked)" /><span>注入工作区规则</span></label>
          </div>
        </div>
        <div class="field">
          <label>允许的模型池 (allowedModelPools，不选=全部允许)</label>
          <div class="chip-row">${poolChecks}</div>
        </div>
      </div>
      ${warnHtml}
    </div>`;
  }).join('') || '<div class="muted">暂无端点分组</div>';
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
  if (!name) { toast('请输入池名称'); return; }
  try {
    await api('/api/workers/pools', { method: 'POST', body: JSON.stringify({ name, description, targets: [{ channel: 'dsh', model: null }] }) });
    closeNewPoolForm();
    document.getElementById('newPoolName').value = '';
    document.getElementById('newPoolDesc').value = '';
    toast(`已创建模型池 ${name}`);
    await loadWorkerOverview();
    await loadGroups();
  } catch (e) { toast('创建模型池失败: ' + e.message); }
}

async function savePool(idx) {
  const p = draftWorkerPolicy.tiers[idx]; if (!p) return;
  try {
    await api(`/api/workers/pools/${encodeURIComponent(p.name)}`, { method: 'PUT', body: JSON.stringify(p) });
    toast(`模型池 ${p.name} 已保存`);
    await loadWorkerOverview();
    await loadGroups();
  } catch (e) { toast('保存失败: ' + e.message); }
}

async function deletePool(idx) {
  const p = draftWorkerPolicy.tiers[idx]; if (!p) return;
  if (!confirm(`确认删除模型池 ${p.name} ？`)) return;
  try {
    await api(`/api/workers/pools/${encodeURIComponent(p.name)}`, { method: 'DELETE' });
    toast(`已删除模型池 ${p.name}`);
    await loadWorkerOverview();
    await loadGroups();
  } catch (e) { toast('删除失败: ' + e.message); }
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
  const knownCh = ['agy', 'dsh', 'opencode', 'claude'];
  wrap.innerHTML = (draftWorkerPolicy.tiers || []).map((pool, pIdx) => {
    const isDef = ['coding', 'deep', 'free'].includes(pool.name);
    const rows = (pool.targets || []).map((tg, tIdx) => `
      <div class="target-row">
        <select onchange="updatePoolTarget(${pIdx},${tIdx},'channel',this.value)">
          ${knownCh.map(c => `<option value="${c}" ${tg.channel === c ? 'selected' : ''}>${c}</option>`).join('')}
        </select>
        <input type="text" value="${esc(tg.model || '')}" placeholder="默认模型（可留空）" oninput="updatePoolTarget(${pIdx},${tIdx},'model',this.value)" />
        <button class="btn small" type="button" onclick="movePoolTarget(${pIdx},${tIdx},-1)" ${tIdx === 0 ? 'disabled' : ''}>↑</button>
        <button class="btn small" type="button" onclick="movePoolTarget(${pIdx},${tIdx},1)" ${tIdx === pool.targets.length - 1 ? 'disabled' : ''}>↓</button>
        <button class="btn danger small" type="button" onclick="removePoolTarget(${pIdx},${tIdx})">✕</button>
      </div>`).join('');
    return `<div class="pool-card">
      <div class="card-head" style="margin-bottom:0">
        <div class="actions">
          <code>${esc(pool.name)}</code>
          <input type="text" value="${esc(pool.description || '')}" placeholder="池说明" style="width:180px" oninput="draftWorkerPolicy.tiers[${pIdx}].description = this.value" />
          ${isDef ? '<span class="badge info">默认池</span>' : '<span class="badge">自定义</span>'}
        </div>
        <div class="actions">
          <button class="btn small" type="button" onclick="addPoolTarget(${pIdx})">+ 添加候选</button>
          <button class="btn primary small" type="button" onclick="savePool(${pIdx})">${esc(t('btnSave'))}</button>
          <button class="btn danger small" type="button" onclick="deletePool(${pIdx})">${esc(t('btnDelete'))}</button>
        </div>
      </div>
      <div style="display:grid;gap:6px">${rows || '<div class="muted">暂无候选目标，点击「+ 添加候选」</div>'}</div>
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
  if (routesEl) routesEl.innerHTML = routes.length ? routes.map(r => `<span class="badge ok"><code>/${esc(r)}</code></span>`).join('') : '<span class="muted">无上游路由</span>';
  if (lastEl) {
    const ts = draftWorkerPolicy.lastModelRefreshUtc || curWorkerOverview.lastModelRefreshUtc;
    lastEl.textContent = ts ? ('上次刷新: ' + new Date(ts).toLocaleString()) : '';
  }

  const channels = curWorkerOverview.channels || [];
  if (ovBadges) {
    ovBadges.innerHTML = channels.map(c => {
      const en = !draftWorkerPolicy.disabledChannels.includes(String(c.channel).toLowerCase());
      const cls = !en ? 'bad' : (c.available ? 'ok with-dot' : 'warn');
      const txt = !en ? '禁用' : (c.available ? '就绪' : '缺失');
      return `<span class="badge ${cls}"><code>${esc(c.channel)}</code> ${txt}</span>`;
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
            <span style="display:grid;gap:1px;min-width:0">
              <span class="model-id">${esc(mid)}${gRule ? ` <span class="badge bad">${esc(gRule)}</span>` : ''}</span>
              ${mname !== mid ? `<span class="model-name">${esc(mname)}</span>` : ''}
            </span>
          </label>`;
        }).join('')}</div>`
      : '<div class="sub muted">暂无缓存模型，点击「获取模型」实时拉取</div>';
    return `<div class="worker-card ${en ? '' : 'disabled'}">
      <div class="card-head" style="margin-bottom:0">
        <div class="actions">
          <input type="checkbox" ${en ? 'checked' : ''} onchange="toggleWorkerChannel('${esc(ch)}',this.checked)" />
          <strong>${esc(c.displayName || ch)}</strong>
          <code>${esc(ch)}</code>
          <span class="badge ${c.available ? 'ok' : 'warn'}">${c.available ? '就绪' : '缺失'}</span>
        </div>
        <button class="btn small" type="button" onclick="refreshWorkerModels('${esc(ch)}')">${esc(t('btnFetchModels'))}</button>
      </div>
      <div class="sub">${c.defaultModel ? `默认: <code>${esc(c.defaultModel)}</code>` : ''}${c.skipReason ? ` · <span style="color:var(--warn)">${esc(c.skipReason)}</span>` : ''}</div>
      ${modelsHtml}
    </div>`;
  }).join('');
}

async function loadWorkerOverview() {
  try {
    curWorkerOverview = await api('/api/workers/overview');
    syncDraftWorkerPolicy(curWorkerOverview.policy);
    renderWorkers();
  } catch (e) { toast('加载 Worker 失败: ' + e.message); }
}

async function refreshWorkerModels(channel) {
  try {
    const url = channel ? `/api/workers/models/refresh?channel=${encodeURIComponent(channel)}` : '/api/workers/models/refresh';
    const data = await api(url, { method: 'POST', body: JSON.stringify(channel ? { channel } : {}) });
    curWorkerOverview = data;
    if (data.policy) syncDraftWorkerPolicy(data.policy);
    renderWorkers();
    const errs = Object.entries(data.refreshErrors || {});
    toast(errs.length ? t('modelsRefreshPartial') + errs.map(([k, v]) => `${k}: ${v}`).join('; ') : t('modelsRefreshed'));
  } catch (e) { toast('刷新失败: ' + e.message); }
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
  } catch (e) { toast('保存失败: ' + e.message); }
}

// -------- StrategyCache v2 Tab --------
async function loadStrategy() {
  try {
    curStrategy = await api('/api/strategy');
    renderStrategyTable();
  } catch (e) { toast('加载决策表失败: ' + e.message); }
}

function renderStrategyTable() {
  const q = (document.getElementById('stratSearch')?.value || '').trim().toLowerCase();
  const all = curStrategy.items || [];
  const items = q ? all.filter(it => (it.key || '').toLowerCase().includes(q) || (it.processName || '').toLowerCase().includes(q) || (it.windowClass || '').toLowerCase().includes(q) || (it.controlType || '').toLowerCase().includes(q)) : all;
  const methods = curStrategy.knownMethods || ['uia_invoke', 'uia_value', 'bg_message', 'physical_click', 'ocr_fallback'];
  const cntEl = document.getElementById('stratCount');
  if (cntEl) cntEl.textContent = `${items.length}/${all.length}`;
  const tbody = document.querySelector('#stratTable tbody');
  if (!tbody) return;
  if (!items.length) {
    tbody.innerHTML = `<tr><td colspan="5">${emptyStateHtml(t('noStrategyRecords'))}</td></tr>`;
    requestAnimationFrame(syncScrollHints);
    return;
  }
  tbody.innerHTML = items.map(it => {
    const demotedSet = new Set((it.demotedMethods || []).map(x => x.toLowerCase()));
    const rankedHtml = (it.rankedMethods || []).map(m => {
      const locked = it.lockedMethod && it.lockedMethod.toLowerCase() === m.toLowerCase();
      const dem = demotedSet.has(m.toLowerCase());
      return `<span class="method-chip ${locked ? 'locked' : (dem ? 'demoted' : '')}">${esc(m)}${locked ? ' ★' : (dem ? ' ⚠' : '')}</span>`;
    }).join(' → ');
    const mStats = Object.entries(it.methods || {}).map(([m, s]) =>
      `<div class="mono"><code>${esc(m)}</code> ${s.successes}/${s.failures} (${((s.emaSuccessRate ?? 0) * 100).toFixed(0)}%${s.consecutiveFailures >= 2 ? ' 降级' : ''})</div>`
    ).join('');
    const tStats = Object.entries(it.tiers || {}).map(([k, s]) =>
      `<div class="mono"><code>${esc(k)}</code> ${s.successes}/${s.failures}</div>`
    ).join('');
    const options = [`<option value="" ${!it.lockedMethod ? 'selected' : ''}>自动 (auto)</option>`]
      .concat(methods.map(m => `<option value="${esc(m)}" ${it.lockedMethod && it.lockedMethod.toLowerCase() === m.toLowerCase() ? 'selected' : ''}>${esc(m)}</option>`))
      .join('');
    return `<tr>
      <td><div><code>${esc(it.processName || '*')}</code> · <code>${esc(it.windowClass || '*')}</code></div><div class="sub">${it.controlType ? `控件: <code>${esc(it.controlType)}</code>` : '窗口级'} · hold ${it.recommendedHoldMs ?? 35}ms</div></td>
      <td><div class="chip-row">${rankedHtml || '-'}</div></td>
      <td style="font-size:11px">${mStats || tStats || '-'}</td>
      <td><select onchange="pinStrategy('${esc(it.key)}', this.value)">${options}</select></td>
      <td><button class="btn danger small" type="button" onclick="resetStrategyEntry('${esc(it.key)}')">重置</button></td>
    </tr>`;
  }).join('');
}

async function pinStrategy(key, method) {
  try {
    await api('/api/strategy/pin', { method: 'POST', body: JSON.stringify({ key, lockedMethod: method || null }) });
    toast(method ? `已锁定 ${key} -> ${method}` : `已解除锁定 ${key}`);
    await loadStrategy();
  } catch (e) { toast('锁定失败: ' + e.message); }
}

async function resetStrategyEntry(key) {
  try {
    await api('/api/strategy/reset', { method: 'POST', body: JSON.stringify({ key }) });
    toast('已重置 ' + key);
    await loadStrategy();
  } catch (e) { toast('重置失败: ' + e.message); }
}

async function resetAllStrategy() {
  if (!confirm('确认清空全部 StrategyCache 规则？')) return;
  try {
    await api('/api/strategy/reset', { method: 'POST', body: JSON.stringify({ all: true }) });
    toast('已清空全部决策规则');
    await loadStrategy();
  } catch (e) { toast('清空失败: ' + e.message); }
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
  } catch (e) { toast('导出失败: ' + e.message); }
}

function toggleImportBox() { document.getElementById('stratImportBox').classList.toggle('hide'); }

async function importStrategy() {
  const raw = (document.getElementById('stratImportText').value || '').trim();
  const replace = document.getElementById('stratImportReplace').checked;
  if (!raw) { toast('请粘贴 JSON 内容'); return; }
  try {
    const res = await api('/api/strategy/import', { method: 'POST', body: JSON.stringify({ json: raw, replace }) });
    toast(`已导入 ${res.imported} 条规则（总计 ${res.total} 条）`);
    document.getElementById('stratImportBox').classList.add('hide');
    await loadStrategy();
  } catch (e) { toast('导入失败: ' + e.message); }
}

// -------- Settings / Env / Notify --------
function renderEnv() {
  if (!curEnv) return;
  document.getElementById('envSummary').textContent = curEnv.compactSummary || '';
  const activeSh = curSettings?.defaultShell || 'bash';
  document.getElementById('shellRadios').innerHTML = (curEnv.shells || []).map(s =>
    `<label class="radio-pill ${!s.available ? 'disabled' : ''}"><input type="radio" name="defShell" value="${esc(s.name)}" ${s.name === activeSh ? 'checked' : ''} ${!s.available ? 'disabled' : ''} onchange="quickPatch({defaultShell:'${esc(s.name)}'})" /><span>${esc(s.name)}</span></label>`
  ).join('');
  const activeRt = curSettings?.preferredScriptRuntime || 'python';
  document.getElementById('runtimeRadios').innerHTML = (curEnv.scriptRuntimes || []).map(r =>
    `<label class="radio-pill ${!r.available ? 'disabled' : ''}"><input type="radio" name="defRt" value="${esc(r.name)}" ${r.name === activeRt ? 'checked' : ''} ${!r.available ? 'disabled' : ''} onchange="quickPatch({preferredScriptRuntime:'${esc(r.name)}'})" /><span>${esc(r.name)}</span></label>`
  ).join('');
  const pools = curEnv.availableWorkerPools || [];
  document.getElementById('workerPools').innerHTML = `可用 Worker CLI: ${pools.length ? pools.map(p => `<code>${esc(p)}</code>`).join(' ') : '<span class="muted">无</span>'}`;
  document.querySelector('#cliTable tbody').innerHTML = (curEnv.clis || []).map(c =>
    `<tr><td><code>${esc(c.name)}</code></td><td><span class="badge ${c.available ? 'ok' : 'bad'}">${c.available ? '就绪' : '缺失'}</span></td><td class="muted mono">${esc(c.version || '-')}</td></tr>`
  ).join('');
  document.querySelector('#toolsTable tbody').innerHTML = (curEnv.tools || []).map(tl =>
    `<tr><td><code>${esc(tl.name)}</code></td><td><span class="badge ${tl.available ? 'ok' : 'warn'}">${tl.available ? '就绪' : '缺失'}</span></td><td class="muted">${esc(tl.available ? (tl.version || '可用') : tl.impactWhenMissing)}</td></tr>`
  ).join('');
}

async function refreshEnv() {
  try { curEnv = await api('/api/env/refresh', { method: 'POST' }); renderEnv(); toast('环境已重新探测'); } catch (e) { toast('探测失败: ' + e.message); }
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
  if (!draftChannels.length) { wrap.innerHTML = '<div class="subbox muted">暂无通知通道</div>'; return; }
  wrap.innerHTML = draftChannels.map((ch, idx) => {
    let extra = '';
    if (ch.type === 'toast') {
      extra = '<div class="sub">本机托盘气泡提醒（无托盘时自动降级日志）。</div>';
    } else if (ch.type === 'mcp') {
      extra = `<div class="channel-fields">
        <div class="field"><label>上游路由</label><input type="text" value="${esc(ch.route)}" oninput="draftChannels[${idx}].route=this.value" /></div>
        <div class="field span-2"><label>工具名</label><input type="text" value="${esc(ch.toolName)}" oninput="draftChannels[${idx}].toolName=this.value" /></div>
        <div class="field span-3"><label>参数 JSON 模板</label><textarea oninput="draftChannels[${idx}].argsTemplate=this.value">${esc(ch.argsTemplate)}</textarea></div>
      </div>`;
    } else {
      extra = `<div class="channel-fields">
        <div class="field span-2"><label>URL</label><input type="text" value="${esc(ch.url)}" oninput="draftChannels[${idx}].url=this.value" /></div>
        <div class="field"><label>方法</label><select onchange="draftChannels[${idx}].method=this.value"><option value="POST" ${ch.method === 'POST' ? 'selected' : ''}>POST</option><option value="PUT" ${ch.method === 'PUT' ? 'selected' : ''}>PUT</option></select></div>
        <div class="field"><label>鉴权头名</label><input type="text" value="${esc(ch.authHeaderName)}" oninput="draftChannels[${idx}].authHeaderName=this.value" /></div>
        <div class="field"><label>凭据环境变量 (authEnv)</label><input type="text" value="${esc(ch.authEnv)}" oninput="draftChannels[${idx}].authEnv=this.value" /></div>
        <div class="field"><label>前缀</label><input type="text" value="${esc(ch.authPrefix)}" oninput="draftChannels[${idx}].authPrefix=this.value" /></div>
        <div class="field span-3"><label>请求体模板 (支持 {{callerClient}} / {{endpointGroup}})</label><textarea oninput="draftChannels[${idx}].bodyTemplate=this.value">${esc(ch.bodyTemplate)}</textarea></div>
      </div>`;
    }
    return `<div class="channel-card">
      <div class="channel-head">
        <input type="checkbox" ${ch.enabled ? 'checked' : ''} onchange="draftChannels[${idx}].enabled=this.checked" />
        <input type="text" value="${esc(ch.id)}" style="width:140px" oninput="draftChannels[${idx}].id=this.value" />
        <input type="text" value="${esc(ch.name)}" style="width:160px" oninput="draftChannels[${idx}].name=this.value" />
        <select onchange="draftChannels[${idx}].type=this.value;renderNotifyChannels();setDirtyHint('notifyDirtyHint',true)">
          <option value="toast" ${ch.type === 'toast' ? 'selected' : ''}>toast</option>
          <option value="mcp" ${ch.type === 'mcp' ? 'selected' : ''}>mcp</option>
          <option value="webhook" ${ch.type === 'webhook' ? 'selected' : ''}>webhook</option>
          <option value="http" ${ch.type === 'http' ? 'selected' : ''}>http</option>
        </select>
        <button class="btn small" type="button" onclick="testChannel(${idx})">测试</button>
        <button class="btn danger small" type="button" onclick="draftChannels.splice(${idx},1);renderNotifyChannels();setDirtyHint('notifyDirtyHint',true)">删除</button>
      </div>
      ${extra}
    </div>`;
  }).join('');
}

function addNotifyChannel() {
  draftChannels.push(cloneChannel({ id: `webhook-${draftChannels.length + 1}`, name: `通知通道 ${draftChannels.length + 1}`, type: 'webhook', enabled: true }));
  renderNotifyChannels();
  setDirtyHint('notifyDirtyHint', true);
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
      toast(zh ? '当前浏览器不支持 Web Push' : 'Web Push is not supported in this browser');
      return;
    }
    const perm = await Notification.requestPermission();
    if (perm !== 'granted') {
      toast(zh ? '未授予通知权限' : 'Notification permission denied');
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
    toast((zh ? '开启失败: ' : 'Subscribe failed: ') + e.message);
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
    toast((zh ? '取消失败: ' : 'Unsubscribe failed: ') + e.message);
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
    toast((zh ? '测试失败: ' : 'Test failed: ') + e.message);
  }
}

async function sendTestNotifyAll() {
  try {
    const res = await fetch('/api/notify', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ title: 'ComputerMcp 测试通知', text: '来自 /ui 控制台的连通性测试', event: 'manual' }) });
    const data = await res.json();
    toast((data.ok ? '测试完成' : '测试失败') + `: dispatched=${data.dispatched ?? 0}`);
  } catch (e) { toast('发送失败: ' + e.message); }
}

async function testChannel(idx) {
  const ch = draftChannels[idx]; if (!ch?.id) return;
  try {
    const res = await fetch('/api/notify', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ title: 'ComputerMcp 测试通知', text: `通道 ${ch.id} 测试`, channelId: ch.id, event: 'manual' }) });
    const data = await res.json();
    toast(data.ok ? `通道 ${ch.id} 测试成功` : `通道 ${ch.id} 测试失败`);
  } catch (e) { toast('发送失败: ' + e.message); }
}

function renderClientTimeoutRows() {
  const wrap = document.getElementById('clientTimeoutRows');
  const cnt = document.getElementById('clientTimeoutsCount');
  if (cnt) cnt.textContent = String(draftClientTimeouts.length);
  if (!wrap) return;
  if (!draftClientTimeouts.length) {
    wrap.innerHTML = `<div class="sub muted">${esc(t('noClientTimeouts'))}</div>`;
    return;
  }
  wrap.innerHTML = draftClientTimeouts.map((row, idx) => `
    <div class="timeout-override-row">
      <input type="text" value="${esc(row.client || '')}" placeholder="${esc(t('phTimeoutClient'))}" oninput="updateClientTimeoutRow(${idx},'client',this.value)" />
      <input type="number" min="1000" max="300000" step="1000" value="${row.runCmdTimeoutMs ?? ''}" placeholder="${esc(t('phTimeoutRunCmd'))}" oninput="updateClientTimeoutRow(${idx},'runCmdTimeoutMs',this.value)" />
      <input type="number" min="1000" max="300000" step="1000" value="${row.workerTimeoutMs ?? ''}" placeholder="${esc(t('phTimeoutWorker'))}" oninput="updateClientTimeoutRow(${idx},'workerTimeoutMs',this.value)" />
      <button class="btn danger small" type="button" onclick="removeClientTimeoutRow(${idx})">${esc(t('btnDelete'))}</button>
    </div>`).join('');
}

function addClientTimeoutRow() {
  draftClientTimeouts.push({ client: '', runCmdTimeoutMs: '', workerTimeoutMs: '' });
  const details = document.getElementById('clientTimeoutsDetails');
  if (details) details.open = true;
  renderClientTimeoutRows();
  setDirtyHint('settingsDirtyHint', true);
}

function removeClientTimeoutRow(idx) {
  draftClientTimeouts.splice(idx, 1);
  renderClientTimeoutRows();
  setDirtyHint('settingsDirtyHint', true);
}

function updateClientTimeoutRow(idx, field, val) {
  if (!draftClientTimeouts[idx]) return;
  draftClientTimeouts[idx][field] = val;
  setDirtyHint('settingsDirtyHint', true);
}

function collectClientTimeoutOverrides() {
  const out = {};
  for (const row of draftClientTimeouts) {
    const key = String(row.client || '').trim();
    if (!key) continue;
    const runRaw = String(row.runCmdTimeoutMs ?? '').trim();
    const wrkRaw = String(row.workerTimeoutMs ?? '').trim();
    const runVal = runRaw === '' ? null : Number(runRaw);
    const wrkVal = wrkRaw === '' ? null : Number(wrkRaw);
    if ((runVal === null || !Number.isFinite(runVal)) && (wrkVal === null || !Number.isFinite(wrkVal))) continue;
    out[key] = {
      runCmdTimeoutMs: runVal !== null && Number.isFinite(runVal) ? Math.round(runVal) : null,
      workerTimeoutMs: wrkVal !== null && Number.isFinite(wrkVal) ? Math.round(wrkVal) : null,
    };
  }
  return out;
}

function collectGeneralPatch() {
  const dirs = document.getElementById('optProtectedDirs').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
  const ruleFiles = document.getElementById('optGlobalRuleFiles').value.split(',').map(x => x.trim()).filter(Boolean);
  const ugEl = document.getElementById('optUserGuardMs');
  const awEl = document.getElementById('optApprovalSyncWaitMs');
  return {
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
    userGuardMs: Number(ugEl?.value ?? 0),
    approvalSyncWaitMs: Number(awEl?.value ?? 15000),
    clientTimeoutOverrides: collectClientTimeoutOverrides(),
    workerBindings: {
      idleTtlMinutes: Number(document.getElementById('optWorkerBindingIdleTtl')?.value || 45),
      maxInputTokens: curSettings?.workerBindings?.maxInputTokens ?? 80000,
      maxDispatches: curSettings?.workerBindings?.maxDispatches ?? 8
    },
    globalRuleFilenames: ruleFiles,
    protectedDirectories: dirs,
  };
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
  const ugEl = document.getElementById('optUserGuardMs');
  if (ugEl) ugEl.value = curSettings.userGuardMs ?? 0;
  const awEl = document.getElementById('optApprovalSyncWaitMs');
  if (awEl) awEl.value = curSettings.approvalSyncWaitMs ?? 15000;
  const cto = curSettings.clientTimeoutOverrides || {};
  draftClientTimeouts = Object.entries(cto).map(([client, cfg]) => ({
    client,
    runCmdTimeoutMs: cfg?.runCmdTimeoutMs ?? '',
    workerTimeoutMs: cfg?.workerTimeoutMs ?? '',
  }));
  renderClientTimeoutRows();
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
  const stripEl = document.getElementById('optStripSensitiveChildEnvVars');
  if (stripEl) stripEl.checked = curSettings.stripSensitiveChildEnvVars !== false;
  const probeEl = document.getElementById('optSessionProbeEnabled');
  if (probeEl) probeEl.checked = !!curSettings.sessionProbeEnabled;
  const denyEl = document.getElementById('optSensitiveReadDenyPaths');
  if (denyEl) denyEl.value = (curSettings.sensitiveReadDenyPaths || []).join('\n');
  const redEl = document.getElementById('optCustomRedactionKeywords');
  if (redEl) redEl.value = (curSettings.customRedactionKeywords || []).join('\n');
  const privEl = document.getElementById('optPrivacyWindowBlocklist');
  if (privEl) privEl.value = (curSettings.privacyWindowBlocklist || []).join('\n');

  const notif = curSettings.notifications || {};
  document.getElementById('optNotifyEnabled').checked = notif.enabled !== false;
  document.getElementById('optNotifyMinSec').value = notif.minElapsedSec ?? 20;
  const evts = (notif.events || []).map(x => String(x).toLowerCase());
  document.getElementById('evtJobCompleted').checked = evts.includes('job_completed');
  document.getElementById('evtJobFailed').checked = evts.includes('job_failed');
  draftChannels = (notif.channels || []).map(cloneChannel);
  renderNotifyChannels();
  clearAllSettingsDirty();
  updateHeaderState();
  if (!wpStatusLoaded) { wpStatusLoaded = true; refreshWebPushStatus(); }
}

async function quickPatch(patch) {
  try {
    curSettings = await api('/api/settings', { method: 'POST', body: JSON.stringify(patch) });
    renderSettings();
    renderEnv();
    toast('已保存并热生效');
  } catch (e) { toast('更新失败: ' + e.message); }
}

async function togglePause() { await quickPatch({ paused: !(curSettings?.paused) }); }

async function saveSettings() {
  try {
    await quickPatch({
      ...collectGeneralPatch(),
      notifications: collectNotifications()
    });
  } catch (e) { toast('校验失败: ' + e.message); }
}

async function saveAllDirtySettings() {
  try {
    let patch = {};
    if (settingsDirty.general) patch = { ...patch, ...collectGeneralPatch() };
    if (settingsDirty.security) patch = { ...patch, ...collectSecurityPatch() };
    if (settingsDirty.notify) patch = { ...patch, notifications: collectNotifications() };
    if (!Object.keys(patch).length) return;
    await quickPatch(patch);
  } catch (e) { toast('校验失败: ' + e.message); }
}

async function saveNotifySettings() {
  try { await quickPatch({ notifications: collectNotifications() }); } catch (e) { toast('校验失败: ' + e.message); }
}

// -------- Icon Library (Strategy tab) --------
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
    grid.innerHTML = emptyStateHtml(t('noIcons'));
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
    toast(t('iconInvalidFile'));
    return;
  }
  if (file.size > 256 * 1024) {
    toast(t('iconTooLarge'));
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
    toast(e?.message || String(e));
  }
}

async function deleteIcon(name) {
  if (!confirm(t('iconDeleteConfirm') + name + '?')) return;
  try {
    await api('/api/icons/' + encodeURIComponent(name), { method: 'DELETE' });
    toast(t('iconDeleted'));
    await loadIcons();
  } catch (e) {
    toast(e?.message || String(e));
  }
}

// -------- Logs Tab --------
let curLogsData = null;
let logsSearchTimer = null;

function scheduleLogsSearch() {
  clearTimeout(logsSearchTimer);
  logsSearchTimer = setTimeout(() => loadLogs(true), 250);
}

function onLogsFilterChange() {
  if (curLogsData) renderLogs(curLogsData, true);
}

async function loadLogs(force = false) {
  const source = document.getElementById('logsSource')?.value || 'audit';
  const limit = document.getElementById('logsLimit')?.value || '100';
  const q = (document.getElementById('logsQuery')?.value || '').trim();
  const errEl = document.getElementById('logsError');
  if (errEl) { errEl.classList.add('hide'); errEl.textContent = ''; }
  const url = `/api/logs?source=${encodeURIComponent(source)}&limit=${encodeURIComponent(limit)}${q ? '&q=' + encodeURIComponent(q) : ''}`;
  try {
    curLogsData = await api(url);
    renderLogs(curLogsData, force);
  } catch (e) {
    if (errEl) { errEl.textContent = t('logsLoadFailed') + (e?.message || e); errEl.classList.remove('hide'); }
  }
}

function updateLogsToolOptions(items) {
  const dl = document.getElementById('logsToolOptions');
  if (!dl) return;
  const names = Array.from(new Set(items.map(it => String(it.tool || it.event || '').trim()).filter(Boolean))).sort();
  const sig = JSON.stringify(names);
  if (!shouldRender('logsTools', sig)) return;
  dl.innerHTML = names.map(n => `<option value="${esc(n)}"></option>`).join('');
}

function renderLogs(data, force = false) {
  const source = data?.source || 'audit';
  const errorsOnly = !!document.getElementById('logsErrorsOnly')?.checked;
  const toolFilter = (document.getElementById('logsToolFilter')?.value || '').trim().toLowerCase();
  const cnt = document.getElementById('logsCount');
  const auditWrap = document.getElementById('logsAuditWrap');
  const gwWrap = document.getElementById('logsGatewayWrap');

  if (source === 'gateway') {
    const rawLines = Array.isArray(data?.lines) ? data.lines : [];
    const lines = rawLines.filter(ln => {
      const s = String(ln || '');
      if (errorsOnly && !/\b(error|err|fail|failed|exception|fatal|blocked)\b/i.test(s)) return false;
      if (toolFilter && !s.toLowerCase().includes(toolFilter)) return false;
      return true;
    });
    const sig = JSON.stringify([curLang, source, errorsOnly, toolFilter, lines]);
    if (cnt) cnt.textContent = (errorsOnly || toolFilter) ? `${lines.length}/${rawLines.length}` : String(rawLines.length);
    auditWrap?.classList.add('hide');
    gwWrap?.classList.remove('hide');
    if (!shouldRender('logs', sig, force)) return;
    const pre = document.getElementById('logsGatewayView');
    if (pre) {
      pre.textContent = lines.length ? lines.join('\n') : t('noLogs');
    }
    return;
  }

  gwWrap?.classList.add('hide');
  auditWrap?.classList.remove('hide');
  const rawItems = Array.isArray(data?.items) ? data.items : [];
  updateLogsToolOptions(rawItems);

  const items = rawItems.filter(it => {
    if (errorsOnly) {
      const isErr = it.ok === false || Boolean(it.error) || String(it.level || '').toLowerCase() === 'error';
      if (!isErr) return false;
    }
    if (toolFilter) {
      const toolName = String(it.tool || it.event || '').toLowerCase();
      if (!toolName.includes(toolFilter)) return false;
    }
    return true;
  });

  if (cnt) cnt.textContent = (errorsOnly || toolFilter) ? `${items.length}/${rawItems.length}` : String(rawItems.length);
  const sig = JSON.stringify([curLang, source, errorsOnly, toolFilter, items]);
  if (!shouldRender('logs', sig, force)) return;

  const tbody = document.querySelector('#logsAuditTable tbody');
  if (!tbody) return;
  if (!items.length) {
    tbody.innerHTML = `<tr><td colspan="6">${emptyStateHtml(t('noLogs'))}</td></tr>`;
    requestAnimationFrame(syncScrollHints);
    return;
  }
  tbody.innerHTML = items.map(it => {
    const ts = String(it.ts || '').replace('T', ' ').slice(0, 19);
    const okVal = it.ok === true ? `<span class="badge ok">${esc(t('statusOk'))}</span>`
      : (it.ok === false ? `<span class="badge err">${esc(t('statusErr'))}</span>`
      : `<span class="badge">${esc(it.phase || '')}</span>`);
    const errLine = it.error ? `<div class="log-err-text">${esc(String(it.error).slice(0, 180))}</div>` : '';
    const elapsed = it.elapsedMs != null ? `${it.elapsedMs}ms` : '-';
    return `<tr>
      <td class="mono">${esc(ts)}</td>
      <td class="mono">${esc(it.tool || it.event || '-')}</td>
      <td>${esc(it.tier || '-')}</td>
      <td class="mono">${esc(elapsed)}</td>
      <td>${okVal}${errLine}</td>
      <td>${esc(it.origin || '-')}</td>
    </tr>`;
  }).join('');
}

// -------- Jobs & Spawned Processes Tab --------
let curJobsSub = 'jobs';
let curJobsList = [];
let curProcsList = [];
let selectedJobId = null;
let procsSearchTimer = null;

function switchJobsSub(sub) {
  curJobsSub = sub;
  document.getElementById('jobsSubBtnJobs')?.classList.toggle('primary', sub === 'jobs');
  document.getElementById('jobsSubBtnProcs')?.classList.toggle('primary', sub === 'procs');
  document.getElementById('jobsSubRunningPane')?.classList.toggle('hide', sub !== 'jobs');
  document.getElementById('jobsSubProcsPane')?.classList.toggle('hide', sub !== 'procs');
  if (sub === 'jobs') loadJobs(true);
  else loadSpawnedProcs(true);
}

function refreshJobsPane(force = false) {
  loadJobs(force);
  loadSpawnedProcs(force);
}

function scheduleProcsSearch() {
  clearTimeout(procsSearchTimer);
  procsSearchTimer = setTimeout(() => { loadSpawnedProcs(true); }, 250);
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
  if (s === 'running') return 'warn with-dot';
  if (s === 'completed') return 'ok';
  if (s === 'failed' || s === 'killed') return 'err';
  return '';
}

function renderBindingSummaryHtml(binding) {
  if (!binding || typeof binding !== 'object') return '';
  const parts = [];
  if (binding.fromJobId) {
    parts.push(`<span class="badge info">${esc(t('lblFromJobId'))}: ${esc(binding.fromJobId)}</span>`);
  }
  if (binding.status) {
    const s = String(binding.status).toLowerCase();
    const cls = s.includes('reused') ? 'ok' : (s.includes('fallback') ? 'warn' : 'info');
    parts.push(`<span class="badge ${cls}">${esc(binding.status)}</span>`);
  }
  if (binding.state) {
    const cls = binding.state === 'persisted' ? 'ok' : (binding.state === 'invalidated' ? 'bad' : '');
    parts.push(`<span class="badge ${cls}">${esc(binding.state)}</span>`);
  }
  if (binding.dispatchCount != null) {
    parts.push(`<span class="badge">#${esc(binding.dispatchCount)}</span>`);
  }
  if (binding.fallbackReason) {
    parts.push(`<span class="sub">${esc(binding.fallbackReason)}</span>`);
  }
  if (binding.note) {
    parts.push(`<span class="sub">${esc(binding.note)}</span>`);
  }
  return parts.join(' ');
}

async function loadJobs(force = false) {
  const errEl = document.getElementById('jobsError');
  try {
    const res = await fetch('/api/jobs', { credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const data = await res.json();
    curJobsList = Array.isArray(data?.jobs) ? data.jobs : [];
    if (errEl) { errEl.classList.add('hide'); errEl.textContent = ''; }
    renderJobs(force);
    if (selectedJobId && curTab === 'jobs' && curJobsSub === 'jobs') {
      await loadJobDetail(selectedJobId, force);
    }
  } catch (e) {
    if (errEl) { errEl.textContent = t('jobsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}

function renderJobs(force = false) {
  const sig = JSON.stringify([curLang, curJobsList]);
  if (!shouldRender('jobs', sig, force)) return;

  const badge = document.getElementById('jobsCountBadge');
  const running = curJobsList.filter(j => String(j.status || '').toLowerCase() === 'running').length;
  if (badge) {
    badge.textContent = running;
    badge.className = 'badge ' + (running > 0 ? 'warn with-dot' : '');
  }
  const tbody = document.getElementById('jobsBody');
  if (!tbody) return;
  if (!curJobsList.length) {
    tbody.innerHTML = `<tr><td colspan="6">${emptyStateHtml(t('noJobs'))}</td></tr>`;
    requestAnimationFrame(syncScrollHints);
    return;
  }
  tbody.innerHTML = curJobsList.map(j => {
    const st = String(j.status || '').toLowerCase();
    const started = j.startedAt ? String(j.startedAt).replace('T', ' ').slice(0, 19) : '-';
    const killBtn = st === 'running'
      ? `<button class="btn small danger" type="button" onclick="killJob('${esc(j.jobId)}')">${esc(t('btnKill'))}</button>`
      : '';
    const bindInline = j.binding ? `<div class="chip-row" style="margin-top:4px">${renderBindingSummaryHtml(j.binding)}</div>` : '';
    const copyBtn = j.jobId
      ? `<button class="btn small" type="button" onclick="copyJobId('${esc(j.jobId)}')" title="${esc(t('btnCopyJobId'))}">${esc(t('btnCopy'))}</button>`
      : '';
    return `<tr>
      <td data-label="${esc(t('thJobId'))}" class="mono"><div class="job-id-cell"><code>${esc(j.jobId)}</code>${copyBtn}</div>${bindInline}</td>
      <td data-label="${esc(t('thJobCmd'))}" class="mono" style="max-width:260px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;" title="${esc(j.label || '')}">${esc(j.label || '-')}</td>
      <td data-label="${esc(t('thStatus'))}"><span class="badge ${jobStatusClass(st)}">${esc(jobStatusText(st))}</span></td>
      <td data-label="${esc(t('thJobCwd'))}" class="mono" style="max-width:180px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;" title="${esc(j.cwd || '')}">${esc(j.cwd || '-')}</td>
      <td data-label="${esc(t('thTime'))}" class="mono">${esc(started)}</td>
      <td data-label="${esc(t('thActions'))}"><div class="actions" style="flex-wrap:nowrap">
        <button class="btn small" type="button" onclick="loadJobDetail('${esc(j.jobId)}', true)">${esc(t('btnView'))}</button>
        ${killBtn}
      </div></td>
    </tr>`;
  }).join('');
  requestAnimationFrame(syncScrollHints);
}

async function loadJobDetail(jobId, force = false) {
  selectedJobId = jobId;
  const card = document.getElementById('jobDetailCard');
  try {
    const res = await fetch('/api/jobs/' + encodeURIComponent(jobId) + '?tailLines=200', { credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const d = await res.json();
    const sig = JSON.stringify([curLang, d.jobId, d.label, d.status, d.stdoutTail, d.stderrTail, d.binding]);
    if (card) card.classList.remove('hide');
    if (!shouldRender('jobDetail', sig, force)) return;

    document.getElementById('jobDetailTitle').textContent = `${d.jobId || jobId} — ${d.label || ''}`;
    const sb = document.getElementById('jobDetailStatus');
    sb.textContent = jobStatusText(d.status);
    sb.className = 'badge ' + jobStatusClass(d.status);

    const bindBar = document.getElementById('jobDetailBinding');
    if (bindBar) {
      const bindHtml = renderBindingSummaryHtml(d.binding);
      if (bindHtml) {
        bindBar.innerHTML = `<span class="muted">${esc(t('lblContinuation'))}:</span> ${bindHtml}`;
        bindBar.classList.remove('hide');
      } else {
        bindBar.innerHTML = '';
        bindBar.classList.add('hide');
      }
    }

    document.getElementById('jobStdout').textContent = d.stdoutTail || '';
    document.getElementById('jobStderr').textContent = d.stderrTail || '';
  } catch (e) {
    const errEl = document.getElementById('jobsError');
    if (errEl) { errEl.textContent = t('jobsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}

function closeJobDetail() {
  selectedJobId = null;
  lastRenderSig.jobDetail = '';
  document.getElementById('jobDetailCard')?.classList.add('hide');
}

async function killJob(jobId) {
  if (!confirm(t('jobKillConfirm'))) return;
  try {
    const res = await fetch('/api/jobs/' + encodeURIComponent(jobId) + '/kill', { method: 'POST', credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    await loadJobs(true);
  } catch (e) {
    const errEl = document.getElementById('jobsError');
    if (errEl) { errEl.textContent = t('jobsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}

async function loadSpawnedProcs(force = false) {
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
    renderSpawnedProcs(force);
  } catch (e) {
    if (errEl) { errEl.textContent = t('procsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}

function renderSpawnedProcs(force = false) {
  const sig = JSON.stringify([curLang, curProcsList]);
  if (!shouldRender('procs', sig, force)) return;

  const badge = document.getElementById('procsCountBadge');
  if (badge) badge.textContent = curProcsList.length;
  const tbody = document.getElementById('procsBody');
  if (!tbody) return;
  if (!curProcsList.length) {
    tbody.innerHTML = `<tr><td colspan="6">${emptyStateHtml(t('noProcs'))}</td></tr>`;
    requestAnimationFrame(syncScrollHints);
    return;
  }
  tbody.innerHTML = curProcsList.map(p => {
    const started = p.startedAt ? String(p.startedAt).replace('T', ' ').slice(0, 19) : '-';
    return `<tr>
      <td data-label="PID" class="mono">${esc(p.pid)}</td>
      <td data-label="${esc(t('thProcName'))}" class="mono">${esc(p.name || '-')}</td>
      <td data-label="${esc(t('thProcTitle'))}" style="max-width:260px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;" title="${esc(p.windowTitle || '')}">${esc(p.windowTitle || '-')}</td>
      <td data-label="${esc(t('thProcMem'))}" class="mono">${esc(p.memoryMb)} MB</td>
      <td data-label="${esc(t('thProcStarted'))}" class="mono">${esc(started)}</td>
      <td data-label="${esc(t('thActions'))}"><button class="btn small danger" type="button" onclick="killSpawnedProc(${Number(p.pid)})">${esc(t('btnEndProc'))}</button></td>
    </tr>`;
  }).join('');
  requestAnimationFrame(syncScrollHints);
}

async function killSpawnedProc(pid) {
  if (!confirm(t('procKillConfirm'))) return;
  try {
    const res = await fetch('/api/processes/' + pid + '/kill', { method: 'POST', credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    await loadSpawnedProcs(true);
  } catch (e) {
    const errEl = document.getElementById('procsError');
    if (errEl) { errEl.textContent = t('procsLoadFailed') + e.message; errEl.classList.remove('hide'); }
  }
}

// -------- Smart Visibility-Aware Polling --------
let mainPollTimer = null;
let fastPollTimer = null;

function isAuthOverlayOpen() {
  const ov = document.getElementById('authOverlay');
  return ov && !ov.classList.contains('hide');
}

function stopPolling() {
  if (mainPollTimer) { clearInterval(mainPollTimer); mainPollTimer = null; }
  if (fastPollTimer) { clearInterval(fastPollTimer); fastPollTimer = null; }
}

function startPolling() {
  stopPolling();
  if (document.hidden) return;

  // Global 5s poll: always keep approvals light-polled; only poll overview & recent audit on overview tab
  mainPollTimer = setInterval(() => {
    if (document.hidden || isAuthOverlayOpen()) return;
    loadApprovals();
    if (curTab === 'overview') {
      loadOverview();
      loadAuditRecent();
    }
  }, 5000);

  // 3s poll for active logs/jobs panes when auto-refresh is enabled
  fastPollTimer = setInterval(() => {
    if (document.hidden || isAuthOverlayOpen()) return;
    if (curTab === 'logs' && document.getElementById('logsAutoRefresh')?.checked) {
      loadLogs();
    } else if (curTab === 'jobs' && document.getElementById('jobsAutoRefresh')?.checked) {
      if (curJobsSub === 'jobs') loadJobs();
      else loadSpawnedProcs();
    }
  }, 3000);
}

document.addEventListener('visibilitychange', () => {
  if (document.hidden) {
    stopPolling();
  } else {
    startPolling();
    if (!isAuthOverlayOpen()) {
      loadApprovals();
      refreshVisibleTab();
    }
  }
});

// -------- Initial Boot --------
async function refreshAll() {
  const ok = await checkAdminAuth();
  if (!ok) return;
  try {
    const [settings, env] = await Promise.all([api('/api/settings'), api('/api/env')]);
    curSettings = settings;
    curEnv = env;
    renderSettings();
    renderEnv();
    await Promise.all([loadOverview(true), loadApprovals(true), loadAuditRecent(true), loadWorkerOverview(), loadGroups(), loadStrategy()]);
    if (curTab === 'logs') await loadLogs(true);
    else if (curTab === 'jobs') refreshJobsPane(true);
    else if (curTab === 'strategy') await loadIcons();
  } catch (e) { toast('加载失败: ' + e.message); }
}

applyTheme(curTheme, false);
applyI18n();
applyActiveTabUi(curTab);
bindSettingsDirtyListeners();
bindScrollHints();
refreshAll();
startPolling();
