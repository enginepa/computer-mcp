const I18N = {
  zh: {
    title: 'ComputerMcp 控制台',
    stateRunning: '运行中',
    statePaused: '已暂停',
    btnPause: '暂停',
    btnResume: '恢复',
    btnRefresh: '刷新',
    btnLogout: '退出',
    btnInitAdminShort: '初始化账号',
    navGroupMonitor: '监控',
    navGroupRouting: '路由',
    navGroupSystem: '系统',
    tabOverview: '概览',
    tabJobs: '任务',
    tabLogs: '日志',
    tabGroups: '分组',
    tabModels: '模型',
    tabStrategy: '决策',
    tabSettings: '设置',
    safetyGuardStripText: '安全护栏已关闭',
    btnInspectGroups: '检查分组',
    approvalIdleText: '当前无待审批请求 · 护栏运行正常',
    secApprovalsTitle: '待审批',
    secApprovalsSub: '高危操作确认队列，单次有效',
    btnApprove: '允许',
    btnDeny: '拒绝',
    noPendingApprovals: '暂无待审批',
    approvalApproved: '已允许执行',
    approvalDenied: '已拒绝执行',
    approvalFailed: '审批操作失败: ',
    kpiCalls: '累计调用',
    kpiErrors: '错误数',
    kpiTotalTok: '估算 Token',
    kpiSavedTok: '省下图像 Token',
    kpiSchemaTok: 'Schema 开销',
    secActiveGroupsTitle: '端点分组',
    btnManageGroups: '管理分组',
    secQuickConnectTitle: '快速接入',
    btnCopySnippet: '复制',
    btnCopied: '已复制',
    btnCopyUrl: '复制地址',
    secAuditTitle: '近期调用',
    btnViewAll: '全部',
    secRoutesAndWorkers: '上游与 Worker',
    btnManageModels: '模型',
    subRouteTok: '路由用量',
    secRouteTokSub: '按路径统计 Token 分布与图像省流',
    secGroupsTitle: '端点分组',
    btnNewGroup: '新建',
    hdrCreateGroup: '创建新分组',
    lblGroupPath: '路径',
    lblGroupName: '显示名称',
    lblGroupQuick: '预设模块',
    presetFull: '全部',
    presetCode: '代码',
    presetGui: 'GUI',
    presetReadonly: '只读',
    btnCreate: '创建',
    btnCreateAndEdit: '创建并编辑',
    btnCancel: '取消',
    btnSave: '保存',
    btnDelete: '删除',
    btnExportJson: '导出',
    btnImportJson: '导入',
    btnDoImport: '导入',
    hdrImportGroups: '导入分组 JSON',
    lblImportGroupsReplace: '替换现有分组',
    noGroups: '暂无端点分组',
    badgeDefaultEndpoint: '默认主端',
    statusEnabled: '启用',
    statusDisabled: '禁用',
    statusGuardOff: '护栏关',
    statusReady: '就绪',
    statusMissing: '缺失',
    statusAvailable: '可用',
    statusOk: '成功',
    statusErr: '失败',
    lblEnabledModules: '启用模块',
    lblDisabledTools: '禁用指定工具',
    phDisabledTools: '逗号分隔，如 fs_ops, run_cmd',
    lblSafetyGuard: '安全护栏',
    hintSafetyGuard: '软性命令拦截与人工审批门禁',
    lblInjectRules: '注入工作区规则',
    hintInjectRules: '自动注入 AGENTS.md / GEMINI.md',
    lblAllowedPools: '允许的模型池',
    hintAllowedPools: '不选代表允许全部模型池',
    safetyGuardWarning: '安全护栏已关闭：将跳过软性命令拦截与人工审批门禁，仅保留电源控制硬拦截与密钥脱敏。请仅用于自带安全钩子的外部 Agent 引擎。',
    modFileDesc: '读写与编辑文件',
    modSearchDesc: '检索代码与路径',
    modShellDesc: '命令与脚本执行',
    modWorkerDesc: '派发子 Agent 任务',
    modGuiDesc: 'UIA / OCR / 视觉',
    modUpstreamDesc: '挂载上游 MCP',
    secWorkerHealth: '通道健康状态',
    btnRefreshAllModels: '刷新模型',
    btnFetchModels: '刷新',
    btnSaveWorkerPolicy: '保存策略',
    lblRefreshing: '刷新中...',
    secPoolsTitle: '模型池',
    secPoolsSub: '按顺序回退执行',
    btnNewPool: '新建池',
    hdrImportPools: '导入模型池 JSON',
    lblImportPoolsReplace: '替换现有模型池',
    lblPoolName: '名称',
    lblPoolDesc: '说明',
    btnAddTarget: '添加节点',
    phPoolDescInline: '池说明',
    phDefaultModelOpt: '默认模型（可留空）',
    ariaMoveUp: '上移目标',
    ariaMoveDown: '下移目标',
    ariaRemoveTarget: '移除目标',
    badgeDefaultPool: '默认',
    badgeCustomPool: '自定义',
    noPools: '暂无模型池',
    noTargetsHint: '暂无候选目标，点击「添加节点」配置回退链路',
    subGlobalPatterns: '全局禁用规则',
    globalPatternsHint: '逗号分隔，支持 * 通配符，命中直接拦截',
    subUpstreamApps: '上游路由',
    secModelCatalog: '模型目录',
    phCatalogFilter: '筛选模型...',
    noCachedModelsHint: '暂无缓存模型',
    noUpstreams: '无上游路由',
    lblLastRefresh: '上次刷新 ',
    workerPolicySaved: '模型策略与模型池已保存',
    modelsRefreshed: '模型列表已刷新',
    modelsRefreshPartial: '部分模型刷新失败: ',
    btnClearCache: '清空全部',
    hdrImportStrategy: '导入决策规则 JSON',
    lblImportReplace: '覆盖现有规则',
    thWinSig: '进程 / 窗口类 / 控件',
    thRanked: '学习排序',
    thStats: '成功率 / 统计',
    thPin: '手动锁定',
    thActions: '操作',
    noMatchingStrategy: '暂无匹配的策略记录',
    lblAutoMethod: '自动',
    lblWindowLevel: '窗口级',
    lblControlPrefix: '控件: ',
    lblDemoted: '已降级',
    btnReset: '重置',
    logSourceAudit: '审计日志',
    logSourceGateway: '网关日志',
    lblAutoRefresh: '自动刷新',
    noLogs: '暂无日志',
    logsLoadFailed: '加载日志失败: ',
    logDetailTitle: '详情',
    jobsSubRunning: '后台任务',
    jobsSubProcs: '已拉起进程',
    secJobsTitle: '任务列表',
    selectJobHint: '选择左侧任务查看输出',
    lblStdout: '标准输出',
    lblStderr: '标准错误',
    lblWindowedOnly: '仅窗口',
    thProcName: '进程',
    thProcTitle: '窗口标题',
    thProcMem: '内存',
    thProcStarted: '启动时间',
    noJobs: '暂无后台任务',
    noProcs: '暂无子进程',
    noOutput: '（无输出）',
    btnKill: '终止',
    btnEndProc: '结束',
    jobStatusRunning: '运行中',
    jobStatusCompleted: '已完成',
    jobStatusFailed: '失败',
    jobStatusKilled: '已终止',
    jobFilterAll: '全部',
    jobFilterAgent: 'Agent',
    jobFilterRunning: '运行中',
    btnJumpLatest: '回到最新',
    jobLivePolling: '实时 1s',
    modalConfirmTitle: '确认操作',
    modalCancel: '取消',
    modalConfirm: '确认',
    confirmDeleteGroup: '确认删除分组 ',
    confirmDeletePool: '确认删除模型池 ',
    confirmResetStrategy: '确认清空所有策略缓存规则？',
    jobKillConfirm: '确认终止该任务？',
    procKillConfirm: '确认结束该进程及其子进程？',
    jobsLoadFailed: '加载任务失败: ',
    procsLoadFailed: '加载进程失败: ',
    setSubRuntime: '运行与护栏',
    setSubEnv: '环境探测',
    setSubNotify: '通知与推送',
    setSubIcons: '图标库',
    setSubSecurity: '安全与账号',
    secGeneralTitle: '运行与护栏',
    secGeneralSub: '保存后写入 runtime-settings.json 并即时生效',
    btnSaveSettings: '保存设置',
    subSwitches: '安全与视觉开关',
    subCapture: '截图与输入参数',
    subTimeoutsRules: '超时与规则文件',
    lblHighRisk: '高危操作确认',
    hintHighRisk: '危险命令与敏感操作先进入待审批队列',
    lblDoubleEsc: '双击 Esc 急停',
    hintDoubleEsc: 'GUI 执行过程中连续两次按 Esc 立即中止',
    lblEdgeGlow: '边缘提示灯',
    hintEdgeGlow: '受控操作期间在屏幕边缘显示微弱指示',
    lblCoachOverlay: '引导标注层',
    hintCoachOverlay: '在 UI 元素操作时叠加目标轮廓标注',
    lblHoldMs: '点击驻留毫秒',
    lblScreenshotFormat: '默认截图格式',
    lblScreenshotMaxWidth: '最大宽度 (px)',
    hintMaxWidth: '设为 0 保留原始分辨率',
    lblScreenshotQuality: 'JPEG 质量 (30-95)',
    lblRunCmdTimeout: '命令同步超时 (ms)',
    lblWorkerTimeout: 'Worker 同步超时 (ms)',
    lblWorkerBindingIdleTtl: 'Worker 会话空闲 TTL (min)',
    lblGlobalRuleFiles: '全局规则文件',
    hintRuleFiles: '逗号分隔的文件名列表',
    lblProtectedDirs: '受保护目录',
    hintProtectedDirs: '每行一个目录路径',
    secEnvTitle: '环境探测',
    loadingProbe: '加载中...',
    btnReprobe: '重新探测',
    subShell: '默认 Shell',
    hintShell: 'run_cmd 未指定时使用的解释器',
    subRuntime: '脚本运行时',
    hintRuntime: '首选脚本执行环境',
    lblAvailablePoolsShort: '可用模型池',
    subCli: 'CLI 工具',
    subTools: '加速工具',
    secNotifyTitle: '多通道出站通知',
    secNotifySub: '凭据仅填写环境变量名',
    btnTestAll: '测试全部',
    btnSaveNotify: '保存通知',
    lblNotifyEnabled: '启用通知',
    lblNotifyMinSec: '最小耗时阈值 (秒)',
    subEvents: '触发事件',
    evtCompleted: '任务完成',
    evtFailed: '任务失败或终止',
    subWebPush: '浏览器离线推送',
    wpChecking: '正在检查浏览器推送状态...',
    btnWpSubscribe: '开启推送',
    btnWpUnsubscribe: '取消订阅',
    btnWpTest: '发送测试',
    wpHint: '需通过 HTTPS 或本机 localhost 打开控制台。支持高危审批直达与后台任务完成提醒。',
    subNotifyChannels: '通知通道',
    btnAddChannel: '+ 添加通道',
    btnTest: '测试',
    noChannels: '暂无通知通道',
    toastHint: '本机托盘气泡提醒（无托盘时自动降级日志）',
    lblUpstreamRoute: '上游路由',
    lblToolName: '工具名',
    lblArgsTemplate: '参数 JSON 模板',
    lblMethod: '方法',
    lblAuthHeader: '鉴权头名',
    lblAuthEnv: '凭据环境变量',
    lblAuthPrefix: '前缀',
    lblBodyTemplate: '请求体模板',
    secIconsTitle: '图标库',
    secIconsSub: 'find_icon 使用的 PNG 模板',
    dropzoneTitle: '拖入或选择 PNG 模板上传',
    dropzoneHint: '支持 PNG 格式，最大 256 KB',
    lblPickPng: '选择文件',
    btnUploadIcon: '上传',
    noIcons: '暂无图标',
    sourceBuiltin: '内置',
    sourceCustom: '自定义',
    iconUploaded: '图标已上传',
    iconDeleted: '图标已删除',
    iconDeleteConfirm: '确认删除自定义图标 ',
    iconInvalidFile: '请选择 PNG 图片文件',
    iconTooLarge: 'PNG 文件不能超过 256 KB',
    iconsLoadFailed: '加载图标库失败: ',
    secSecurityTitle: '安全与账号',
    secSecuritySub: '访问控制、目录白名单与管理员密码',
    btnSaveSecurity: '保存安全设置',
    subAccessControl: '访问控制',
    lblRequireLoopbackLogin: '本机访问也需要登录',
    lblTrustedRoots: '信任工作区目录',
    lblEgressDlp: '启用敏感读取拦截与出站脱敏',
    lblDenyReadPaths: '不可读取路径规则',
    hintDenyPaths: '支持目录或通配符，每行一条',
    subAdminAccount: '管理员账号',
    adminSetupHint: '创建本地管理员账号，密码至少 8 位',
    btnInitAdmin: '创建管理员',
    lblCurrentPassword: '当前密码',
    lblNewPassword: '新密码',
    hintPwRotate: '更新后其他已登录会话将自动失效',
    btnUpdatePassword: '更新密码',
    secAuthNetTitle: '网关与鉴权状态',
    authTitleLogin: '管理员登录',
    authSubLogin: '输入管理员账号和密码以访问控制台',
    lblUsername: '用户名',
    lblPassword: '密码',
    lblPasswordConfirm: '确认密码',
    btnLogin: '登录',
    btnSkipSetup: '暂不设置',
    phPasswordMin: '至少 8 位',
    phPasswordConfirm: '再次输入密码',
    phGroupPath: '/code',
    phGroupName: '代码研发端',
    phGroupsImport: '[{"path":"/code","name":"代码端","enabled":true,"enabledModules":["file","search","shell"]}]',
    phPoolName: 'fast-review',
    phPoolDesc: '快速代码评审池',
    phPoolsImport: '[{"name":"fast","description":"快速池","targets":[{"channel":"dsh"}]}]',
    phGlobalPatterns: '*claude*, *carbon*',
    phStratSearch: '搜索进程 / 窗口类 / 控件...',
    phStratImport: '{"app.exe|MainWnd|Button":{"processName":"app.exe","windowClass":"MainWnd","controlType":"Button"}}',
    phLogsQuery: '过滤关键字...',
    phProcsQuery: '过滤进程或 PID...',
    phGlobalRuleFiles: 'GEMINI.md, AGENTS.md',
    phProtectedDirs: 'e.g. C:\\Data\\Important',
    phTrustedRoots: 'e.g. ~/Projects',
    phDenyReadPaths: '~/.ssh\n*.vault',
    phIconName: 'my_button',
    copiedText: '已复制 ',
    copyPrompt: '请手动复制',
    noneText: '无',
    noCalls: '暂无调用',
    noAuditRecords: '暂无审计记录',
    auditTotal: '总',
    auditErrors: '错',
    auditBlocked: '拦',
    kvListen: '监听地址',
    kvExternalUrl: '外部访问地址',
    kvOauthConfigured: 'OAuth 密码已配置',
    kvOauthClients: '已注册客户端',
    kvActiveTokensSessions: '活跃 Token / 会话',
    kvProcessIl: '进程权限等级',
    kvUptime: '运行时间',
    yesText: '是',
    noText: '否',
    ilHigh: 'High-IL (管理员)',
    ilMedium: 'Medium-IL (普通)',
    updatedAt: '同步于 ',
    callsUnit: '次',
    savedShort: '省流',
    modelsUnit: '模型',
    profilesUnit: '条规则',
    pinnedUnit: '已锁定',
    expiresIn: '剩余'
  },
  en: {
    title: 'ComputerMcp Console',
    stateRunning: 'Running',
    statePaused: 'Paused',
    btnPause: 'Pause',
    btnResume: 'Resume',
    btnRefresh: 'Refresh',
    btnLogout: 'Logout',
    btnInitAdminShort: 'Init Admin',
    navGroupMonitor: 'Monitor',
    navGroupRouting: 'Routing',
    navGroupSystem: 'System',
    tabOverview: 'Overview',
    tabJobs: 'Jobs',
    tabLogs: 'Logs',
    tabGroups: 'Groups',
    tabModels: 'Models',
    tabStrategy: 'Strategy',
    tabSettings: 'Settings',
    safetyGuardStripText: 'Safety guard disabled',
    btnInspectGroups: 'Inspect Groups',
    approvalIdleText: 'No pending approvals · Guard active',
    secApprovalsTitle: 'Approvals',
    secApprovalsSub: 'Single-use high-risk confirmation queue',
    btnApprove: 'Allow',
    btnDeny: 'Deny',
    noPendingApprovals: 'No pending approvals',
    approvalApproved: 'Approval granted',
    approvalDenied: 'Approval denied',
    approvalFailed: 'Approval failed: ',
    kpiCalls: 'Calls',
    kpiErrors: 'Errors',
    kpiTotalTok: 'Total Tokens',
    kpiSavedTok: 'Saved Image Tokens',
    kpiSchemaTok: 'Schema Overhead',
    secActiveGroupsTitle: 'Active Endpoints',
    btnManageGroups: 'Groups',
    secQuickConnectTitle: 'Quick Connect',
    btnCopySnippet: 'Copy',
    btnCopied: 'Copied',
    btnCopyUrl: 'Copy URL',
    secAuditTitle: 'Live Audit',
    btnViewAll: 'View all',
    secRoutesAndWorkers: 'Upstreams & Workers',
    btnManageModels: 'Models',
    subRouteTok: 'Route Token Breakdown',
    secRouteTokSub: 'Call volume and image token savings by route',
    secGroupsTitle: 'Endpoints',
    btnNewGroup: 'New',
    hdrCreateGroup: 'New Endpoint Group',
    lblGroupPath: 'Path',
    lblGroupName: 'Display Name',
    lblGroupQuick: 'Preset',
    presetFull: 'Full',
    presetCode: 'Coding',
    presetGui: 'GUI',
    presetReadonly: 'Read-only',
    btnCreate: 'Create',
    btnCreateAndEdit: 'Create & Edit',
    btnCancel: 'Cancel',
    btnSave: 'Save',
    btnDelete: 'Delete',
    btnExportJson: 'Export',
    btnImportJson: 'Import',
    btnDoImport: 'Import',
    hdrImportGroups: 'Import Groups JSON',
    lblImportGroupsReplace: 'Replace existing groups',
    noGroups: 'No endpoint groups',
    badgeDefaultEndpoint: 'Default',
    statusEnabled: 'Enabled',
    statusDisabled: 'Disabled',
    statusGuardOff: 'Guard Off',
    statusReady: 'Ready',
    statusMissing: 'Missing',
    statusAvailable: 'Available',
    statusOk: 'OK',
    statusErr: 'Error',
    lblEnabledModules: 'Module Matrix',
    lblDisabledTools: 'Disabled Tools',
    phDisabledTools: 'Comma-separated, e.g. fs_ops, run_cmd',
    lblSafetyGuard: 'Safety Guard',
    hintSafetyGuard: 'Soft command blocking and approval gates',
    lblInjectRules: 'Workspace Rules',
    hintInjectRules: 'Inject AGENTS.md / GEMINI.md automatically',
    lblAllowedPools: 'Allowed Model Pools',
    hintAllowedPools: 'Leave empty to allow all pools',
    safetyGuardWarning: 'Safety guard is disabled: soft command blocking and human approval gates are bypassed (only power hard-blocks and secret redaction remain).',
    modFileDesc: 'Read & edit files',
    modSearchDesc: 'Text & glob search',
    modShellDesc: 'Shell & script exec',
    modWorkerDesc: 'Dispatch sub-agents',
    modGuiDesc: 'UIA / OCR / vision',
    modUpstreamDesc: 'Upstream MCP routes',
    secWorkerHealth: 'Worker Channels',
    btnRefreshAllModels: 'Refresh Models',
    btnFetchModels: 'Refresh',
    btnSaveWorkerPolicy: 'Save Policy',
    lblRefreshing: 'Refreshing...',
    secPoolsTitle: 'Model Pools',
    secPoolsSub: 'Ordered fallback pipelines',
    btnNewPool: 'New Pool',
    hdrImportPools: 'Import Pools JSON',
    lblImportPoolsReplace: 'Replace existing pools',
    lblPoolName: 'Name',
    lblPoolDesc: 'Description',
    btnAddTarget: 'Add Target',
    phPoolDescInline: 'Pool description',
    phDefaultModelOpt: 'Default model (optional)',
    ariaMoveUp: 'Move target up',
    ariaMoveDown: 'Move target down',
    ariaRemoveTarget: 'Remove target',
    badgeDefaultPool: 'Default',
    badgeCustomPool: 'Custom',
    noPools: 'No model pools',
    noTargetsHint: 'No targets yet — add a target to build fallback chain',
    subGlobalPatterns: 'Global Deny Rules',
    globalPatternsHint: 'Comma-separated wildcards (* supported), enforced server-side',
    subUpstreamApps: 'Upstream Routes',
    secModelCatalog: 'Model Catalog',
    phCatalogFilter: 'Filter models...',
    noCachedModelsHint: 'No cached models',
    noUpstreams: 'No upstreams',
    lblLastRefresh: 'Refreshed ',
    workerPolicySaved: 'Model policy and pools saved',
    modelsRefreshed: 'Models refreshed',
    modelsRefreshPartial: 'Partial refresh errors: ',
    btnClearCache: 'Reset All',
    hdrImportStrategy: 'Import Strategy Rules JSON',
    lblImportReplace: 'Overwrite existing rules',
    thWinSig: 'Process / Class / Control',
    thRanked: 'Learned Order',
    thStats: 'Success / Stats',
    thPin: 'Method Pin',
    thActions: 'Actions',
    noMatchingStrategy: 'No matching strategy records',
    lblAutoMethod: 'Auto',
    lblWindowLevel: 'Window level',
    lblControlPrefix: 'Control: ',
    lblDemoted: 'demoted',
    btnReset: 'Reset',
    logSourceAudit: 'Audit',
    logSourceGateway: 'Gateway',
    lblAutoRefresh: 'Auto tail',
    noLogs: 'No log entries',
    logsLoadFailed: 'Failed to load logs: ',
    logDetailTitle: 'Detail',
    jobsSubRunning: 'Background Jobs',
    jobsSubProcs: 'Spawned Processes',
    secJobsTitle: 'Jobs',
    selectJobHint: 'Select a job to inspect output',
    lblStdout: 'Stdout',
    lblStderr: 'Stderr',
    lblWindowedOnly: 'Windowed only',
    thProcName: 'Process',
    thProcTitle: 'Window Title',
    thProcMem: 'Memory',
    thProcStarted: 'Started',
    noJobs: 'No background jobs',
    noProcs: 'No spawned processes',
    noOutput: '(no output)',
    btnKill: 'Kill',
    btnEndProc: 'End',
    jobStatusRunning: 'Running',
    jobStatusCompleted: 'Completed',
    jobStatusFailed: 'Failed',
    jobStatusKilled: 'Killed',
    jobFilterAll: 'All',
    jobFilterAgent: 'Agent',
    jobFilterRunning: 'Running',
    btnJumpLatest: 'Latest',
    jobLivePolling: 'LIVE 1s',
    modalConfirmTitle: 'Confirm Action',
    modalCancel: 'Cancel',
    modalConfirm: 'Confirm',
    confirmDeleteGroup: 'Delete endpoint group ',
    confirmDeletePool: 'Delete model pool ',
    confirmResetStrategy: 'Reset all StrategyCache rules?',
    jobKillConfirm: 'Terminate this job?',
    procKillConfirm: 'End this process tree?',
    jobsLoadFailed: 'Failed to load jobs: ',
    procsLoadFailed: 'Failed to load processes: ',
    setSubRuntime: 'Runtime & Guardrails',
    setSubEnv: 'Environment Probe',
    setSubNotify: 'Notifications & WebPush',
    setSubIcons: 'Icon Library',
    setSubSecurity: 'Admin Security',
    secGeneralTitle: 'Runtime & Guardrails',
    secGeneralSub: 'Persisted to runtime-settings.json and applied live',
    btnSaveSettings: 'Save Settings',
    subSwitches: 'Safety & Visual Controls',
    subCapture: 'Capture & Input',
    subTimeoutsRules: 'Timeouts & Rule Files',
    lblHighRisk: 'High-Risk Approval Gate',
    hintHighRisk: 'Route risky commands to the approval queue',
    lblDoubleEsc: 'Double-Esc Abort',
    hintDoubleEsc: 'Press Esc twice to stop active GUI actions',
    lblEdgeGlow: 'Edge Glow Indicator',
    hintEdgeGlow: 'Show subtle screen border while automated',
    lblCoachOverlay: 'Coach Overlay',
    hintCoachOverlay: 'Draw target outline during UI automation',
    lblHoldMs: 'Click Hold (ms)',
    lblScreenshotFormat: 'Screenshot Format',
    lblScreenshotMaxWidth: 'Max Width (px)',
    hintMaxWidth: 'Set 0 to keep native resolution',
    lblScreenshotQuality: 'JPEG Quality (30-95)',
    lblRunCmdTimeout: 'Command Timeout (ms)',
    lblWorkerTimeout: 'Worker Timeout (ms)',
    lblWorkerBindingIdleTtl: 'Worker Idle TTL (min)',
    lblGlobalRuleFiles: 'Global Rule Files',
    hintRuleFiles: 'Comma-separated filenames',
    lblProtectedDirs: 'Protected Directories',
    hintProtectedDirs: 'One path per line',
    secEnvTitle: 'Environment Probe',
    loadingProbe: 'Loading probe report...',
    btnReprobe: 'Re-probe',
    subShell: 'Default Shell',
    hintShell: 'Interpreter used when run_cmd omits shell',
    subRuntime: 'Script Runtime',
    hintRuntime: 'Preferred scripting environment',
    lblAvailablePoolsShort: 'Available Pools',
    subCli: 'CLI Tools',
    subTools: 'Acceleration Tools',
    secNotifyTitle: 'Notifications & WebPush',
    secNotifySub: 'Use environment variable names for secrets',
    btnTestAll: 'Test All',
    btnSaveNotify: 'Save Notifications',
    lblNotifyEnabled: 'Enable Notifications',
    lblNotifyMinSec: 'Min Elapsed (sec)',
    subEvents: 'Events',
    evtCompleted: 'job_completed',
    evtFailed: 'job_failed',
    subWebPush: 'Browser Push (Web Push)',
    wpChecking: 'Checking browser push status...',
    btnWpSubscribe: 'Enable Push',
    btnWpUnsubscribe: 'Unsubscribe',
    btnWpTest: 'Test Push',
    wpHint: 'Requires HTTPS or localhost. Delivers approval links and completed jobs even when /ui is closed.',
    subNotifyChannels: 'Channels',
    btnAddChannel: 'Add Channel',
    btnTest: 'Test',
    noChannels: 'No notification channels',
    toastHint: 'Local desktop toast notification (falls back to logs if unavailable)',
    lblUpstreamRoute: 'Upstream Route',
    lblToolName: 'Tool Name',
    lblArgsTemplate: 'Arguments JSON Template',
    lblMethod: 'Method',
    lblAuthHeader: 'Auth Header',
    lblAuthEnv: 'Secret Env Var',
    lblAuthPrefix: 'Prefix',
    lblBodyTemplate: 'Body Template',
    secIconsTitle: 'Icon Library',
    secIconsSub: 'PNG templates used by find_icon',
    dropzoneTitle: 'Drop or select a PNG template',
    dropzoneHint: 'PNG format, up to 256 KB',
    lblPickPng: 'Choose PNG',
    btnUploadIcon: 'Upload',
    noIcons: 'No icons',
    sourceBuiltin: 'builtin',
    sourceCustom: 'custom',
    iconUploaded: 'Icon uploaded',
    iconDeleted: 'Icon deleted',
    iconDeleteConfirm: 'Delete custom icon ',
    iconInvalidFile: 'Please select a PNG image file',
    iconTooLarge: 'PNG file must be <= 256 KB',
    iconsLoadFailed: 'Failed to load icons: ',
    secSecurityTitle: 'Admin Security',
    secSecuritySub: 'Access control, workspace roots, and password rotation',
    btnSaveSecurity: 'Save Security',
    subAccessControl: 'Access Control',
    lblRequireLoopbackLogin: 'Require Login on Loopback',
    lblTrustedRoots: 'Trusted Workspace Roots',
    lblEgressDlp: 'Sensitive Read Blocking & Redaction',
    lblDenyReadPaths: 'Deny Read Path Rules',
    hintDenyPaths: 'Directories or globs, one per line',
    subAdminAccount: 'Admin Account',
    adminSetupHint: 'Create a local admin account (minimum 8 characters)',
    btnInitAdmin: 'Create Admin',
    lblCurrentPassword: 'Current Password',
    lblNewPassword: 'New Password',
    hintPwRotate: 'Other signed-in sessions are revoked after rotation',
    btnUpdatePassword: 'Update Password',
    secAuthNetTitle: 'Gateway & Auth Telemetry',
    authTitleLogin: 'Admin Login',
    authSubLogin: 'Sign in with your administrator credentials',
    lblUsername: 'Username',
    lblPassword: 'Password',
    lblPasswordConfirm: 'Confirm Password',
    btnLogin: 'Sign In',
    btnSkipSetup: 'Skip for Now',
    phPasswordMin: 'At least 8 chars',
    phPasswordConfirm: 'Re-enter password',
    phGroupPath: '/code',
    phGroupName: 'Coding Endpoint',
    phGroupsImport: '[{"path":"/code","name":"Code","enabled":true,"enabledModules":["file","search","shell"]}]',
    phPoolName: 'fast-review',
    phPoolDesc: 'Fast code review pool',
    phPoolsImport: '[{"name":"fast","description":"Fast pool","targets":[{"channel":"dsh"}]}]',
    phGlobalPatterns: '*claude*, *carbon*',
    phStratSearch: 'Search process / class / control...',
    phStratImport: '{"app.exe|MainWnd|Button":{"processName":"app.exe","windowClass":"MainWnd","controlType":"Button"}}',
    phLogsQuery: 'Filter keyword...',
    phProcsQuery: 'Filter process or PID...',
    phGlobalRuleFiles: 'GEMINI.md, AGENTS.md',
    phProtectedDirs: 'e.g. C:\\Data\\Important',
    phTrustedRoots: 'e.g. ~/Projects',
    phDenyReadPaths: '~/.ssh\n*.vault',
    phIconName: 'my_button',
    copiedText: 'Copied ',
    copyPrompt: 'Copy manually',
    noneText: 'None',
    noCalls: 'No calls yet',
    noAuditRecords: 'No audit entries',
    auditTotal: 'Total',
    auditErrors: 'Err',
    auditBlocked: 'Blocked',
    kvListen: 'Listen Address',
    kvExternalUrl: 'External URL',
    kvOauthConfigured: 'OAuth Password Set',
    kvOauthClients: 'Registered Clients',
    kvActiveTokensSessions: 'Active Tokens / Sessions',
    kvProcessIl: 'Process Integrity',
    kvUptime: 'Uptime',
    yesText: 'Yes',
    noText: 'No',
    ilHigh: 'High-IL (Admin)',
    ilMedium: 'Medium-IL (Standard)',
    updatedAt: 'Synced ',
    callsUnit: 'calls',
    savedShort: 'saved',
    modelsUnit: 'models',
    profilesUnit: 'profiles',
    pinnedUnit: 'pinned',
    expiresIn: 'ttl'
  }
};

let curLang = (localStorage.getItem('cmcp_lang') || ((navigator.language || '').toLowerCase().startsWith('zh') ? 'zh' : 'en'));
if (!I18N[curLang]) curLang = 'zh';
let curTab = 'overview';
let curSettingsSub = 'runtime';
let curJobOutputTab = 'stdout';
let curLogsSource = 'audit';
let selectedGroupIdx = 0;
let groupInspectorMode = 'inspect'; // 'inspect' | 'new' | 'import'
let expandedLogKeys = new Set();

let curSettings = null;
let curEnv = null;
let curOverview = null;
let curAuditRecent = null;
let curApprovals = [];
let curGroupsMeta = { groups: [], modules: ['file', 'search', 'shell', 'worker', 'gui', 'upstream'], toolsByModule: {}, modelPools: [], reservedPaths: [] };
let curWorkerOverview = null;
let curStrategy = { items: [], knownMethods: ['uia_invoke', 'uia_value', 'bg_message', 'physical_click', 'ocr_fallback'] };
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
  trash: '<polyline points="3 6 5 6 21 6"/><path d="M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6"/><path d="M10 11v6"/><path d="M14 11v6"/><path d="M9 6V4a1 1 0 0 1 1-1h4a1 1 0 0 1 1 1v2"/>',
  reset: '<polyline points="1 4 1 10 7 10"/><path d="M3.51 15a9 9 0 1 0 2.13-9.36L1 10"/>',
  file: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/>',
  search: '<circle cx="11" cy="11" r="7"/><line x1="21" y1="21" x2="16.65" y2="16.65"/>',
  shell: '<polyline points="4 17 10 11 4 5"/><line x1="12" y1="19" x2="20" y2="19"/>',
  worker: '<rect x="5" y="5" width="14" height="14" rx="2"/><rect x="9.5" y="9.5" width="5" height="5" rx="0.5"/>',
  gui: '<rect x="2" y="3" width="20" height="14" rx="2"/><line x1="8" y1="21" x2="16" y2="21"/><line x1="12" y1="17" x2="12" y2="21"/>',
  upstream: '<circle cx="6" cy="6" r="2.5"/><circle cx="18" cy="6" r="2.5"/><circle cx="12" cy="18" r="2.5"/><path d="M8.5 6h7"/><path d="M7.2 8.2L10.8 15.8"/><path d="M16.8 8.2L13.2 15.8"/>',
  shield: '<path d="M12 3l7 3v6c0 4.5-3 7.5-7 9-4-1.5-7-4.5-7-9V6l7-3z"/>'
};

const MOD_DESC_KEYS = {
  file: 'modFileDesc',
  search: 'modSearchDesc',
  shell: 'modShellDesc',
  worker: 'modWorkerDesc',
  gui: 'modGuiDesc',
  upstream: 'modUpstreamDesc'
};

const TAB_TITLE_KEYS = {
  overview: 'tabOverview',
  jobs: 'tabJobs',
  logs: 'tabLogs',
  groups: 'tabGroups',
  models: 'tabModels',
  strategy: 'tabStrategy',
  settings: 'tabSettings'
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
function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c])); }
function fmtNum(n) {
  const v = Number(n ?? 0);
  return Number.isFinite(v) ? v.toLocaleString() : '0';
}
function fmtCompact(n) {
  const v = Number(n ?? 0);
  if (!Number.isFinite(v)) return '0';
  const abs = Math.abs(v);
  const trim = (s) => s.replace(/\.0+$/, '').replace(/(\.\d*?)0+$/, '$1');
  if (abs >= 1e9) return trim((v / 1e9).toFixed(2)) + 'B';
  if (abs >= 1e6) return trim((v / 1e6).toFixed(2)) + 'M';
  if (abs >= 1e4) return trim((v / 1e3).toFixed(1)) + 'K';
  return v.toLocaleString();
}
function setKpiNum(id, n) {
  const el = document.getElementById(id);
  if (!el) return null;
  el.textContent = fmtCompact(n);
  el.title = fmtNum(n);
  return el;
}
function fmtUptime(sec) {
  const s = Math.max(0, Number(sec || 0));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  return h > 0 ? `${h}h ${m}m` : `${m}m`;
}
function fmtCountdown(iso) {
  if (!iso) return '-';
  const ms = new Date(iso).getTime() - Date.now();
  if (!Number.isFinite(ms)) return '-';
  if (ms <= 0) return '0s';
  const totalSec = Math.ceil(ms / 1000);
  const m = Math.floor(totalSec / 60);
  const s = totalSec % 60;
  return m > 0 ? `${m}m ${s}s` : `${s}s`;
}

function toast(msg, isError = false) {
  const el = document.getElementById('toast');
  if (!el) return;
  el.textContent = msg;
  el.classList.toggle('error', !!isError);
  el.classList.add('show');
  clearTimeout(window.__toastTimer);
  window.__toastTimer = setTimeout(() => el.classList.remove('show'), 3000);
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

async function copyText(text, btnEl = null) {
  let ok = false;
  try {
    await navigator.clipboard.writeText(text);
    toast(`${t('copiedText')}${text}`);
    ok = true;
  } catch {
    prompt(t('copyPrompt'), text);
  }
  if (ok && btnEl) {
    if (!btnEl.dataset.copying) {
      btnEl._origHtml = btnEl.innerHTML;
      btnEl.dataset.copying = '1';
    }
    const hasLabel = !!btnEl.querySelector('.btn-label');
    btnEl.innerHTML = hasLabel
      ? `${svgIcon('check', 16)}<span class="btn-label">${esc(t('btnCopied'))}</span>`
      : `${svgIcon('check', 16)}`;
    clearTimeout(btnEl._copyTimer);
    btnEl._copyTimer = setTimeout(() => {
      if (btnEl._origHtml) btnEl.innerHTML = btnEl._origHtml;
      delete btnEl.dataset.copying;
    }, 1500);
  }
}

// ==================== Auth Overlay ====================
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
      btnAdminAuth.classList.toggle('hide', !!curAuthStatus.authenticated);
      setBtnLabel(
        btnAdminAuth,
        curAuthStatus.initialized ? (curLang === 'zh' ? '管理员登录' : t('btnLogin')) : t('btnInitAdminShort')
      );
    }
    const setupBox = document.getElementById('adminSetupBox');
    const pwBox = document.getElementById('adminPasswordBox');
    if (setupBox && pwBox) {
      setupBox.classList.toggle('hide', !!curAuthStatus.initialized);
      pwBox.classList.toggle('hide', !curAuthStatus.initialized);
    }
    const autoPromptSetup = !curAuthStatus.initialized && !sessionStorage.getItem('cmcp_skip_setup');
    const needAuth = !curAuthStatus.authenticated && (curAuthStatus.authRequired || forceShow || autoPromptSetup);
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
      ? (zh ? '首次使用请创建管理员密码（PBKDF2-SHA256 存储）' : t('adminSetupHint'))
      : (zh ? '输入管理员账号和密码以访问控制台' : t('authSubLogin'));
    document.getElementById('authConfirmWrap').classList.toggle('hide', authMode !== 'setup');
    document.getElementById('authSubmitBtn').textContent = authMode === 'setup'
      ? (zh ? '创建并进入' : t('btnInitAdmin'))
      : t('btnLogin');
    const skipBtn = document.getElementById('authSkipBtn');
    if (skipBtn) {
      skipBtn.classList.toggle('hide', !!curAuthStatus.authRequired);
      skipBtn.textContent = authMode === 'setup' ? (zh ? '暂不设置' : t('btnSkipSetup')) : t('btnCancel');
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
  if (authMode === 'setup' && password !== document.getElementById('authPassConfirm').value) {
    errEl.textContent = curLang === 'zh' ? '两次输入的密码不一致' : 'Passwords do not match';
    return;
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
    if (!res.ok) {
      errEl.textContent = data.error || `HTTP ${res.status}`;
      return;
    }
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

// ==================== Shell, Rail & I18N ====================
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
  const bl = document.getElementById('btnLang');
  if (bl) setBtnLabel(bl, curLang === 'zh' ? 'EN' : '中文');
  const topTitle = document.getElementById('topbarTitle');
  const titleKey = TAB_TITLE_KEYS[curTab] || 'tabOverview';
  if (topTitle) {
    topTitle.setAttribute('data-i18n', titleKey);
    topTitle.textContent = t(titleKey);
  }
  document.querySelectorAll('.rail-nav .nav-item').forEach(btn => {
    const key = TAB_TITLE_KEYS[btn.dataset.tab];
    if (key) btn.setAttribute('title', t(key));
  });
  updateHeaderState();
  updateGlobalGuardStrip();
}

function toggleLang() {
  curLang = curLang === 'zh' ? 'en' : 'zh';
  localStorage.setItem('cmcp_lang', curLang);
  applyI18n();
  renderApprovals();
  if (curOverview) renderOverviewData(curOverview);
  if (curAuditRecent) renderAuditRecentData(curAuditRecent);
  renderGroups();
  renderWorkers();
  renderPools();
  renderModelCatalog();
  renderStrategyTable();
  renderEnv();
  renderNotifyChannels();
  refreshWebPushStatus();
  renderIcons();
  if (curLogsData) renderLogs(curLogsData);
  renderJobs();
  renderSpawnedProcs();
}

function toggleRailCollapse() {
  const shell = document.getElementById('appShell');
  if (!shell) return;
  const collapsed = shell.classList.toggle('rail-collapsed');
  localStorage.setItem('cmcp_rail_collapsed', collapsed ? '1' : '0');
  const btn = document.getElementById('btnRailCollapse');
  if (btn) btn.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
}

function openMobileRail() {
  const shell = document.getElementById('appShell');
  if (!shell) return;
  shell.classList.add('rail-open');
  document.getElementById('btnMobileMenu')?.setAttribute('aria-expanded', 'true');
}

function closeMobileRail() {
  const shell = document.getElementById('appShell');
  if (!shell) return;
  shell.classList.remove('rail-open');
  document.getElementById('btnMobileMenu')?.setAttribute('aria-expanded', 'false');
}

function initShell() {
  const shell = document.getElementById('appShell');
  if (shell && localStorage.getItem('cmcp_rail_collapsed') === '1') {
    shell.classList.add('rail-collapsed');
    document.getElementById('btnRailCollapse')?.setAttribute('aria-expanded', 'false');
  }
  document.addEventListener('keydown', (ev) => {
    if (ev.key === 'Escape') closeMobileRail();
  });
  initIconDropzone();
}

function switchTab(name) {
  curTab = name;
  document.querySelectorAll('.rail-nav .nav-item').forEach(b => {
    const active = b.dataset.tab === name;
    b.classList.toggle('active', active);
    b.setAttribute('aria-selected', active ? 'true' : 'false');
  });
  document.querySelectorAll('.view-pane').forEach(p => {
    p.classList.toggle('active', p.id === 'pane-' + name);
  });
  const titleKey = TAB_TITLE_KEYS[name] || 'tabOverview';
  const topTitle = document.getElementById('topbarTitle');
  if (topTitle) {
    topTitle.setAttribute('data-i18n', titleKey);
    topTitle.textContent = t(titleKey);
  }
  closeMobileRail();
  if (name === 'groups') loadGroups();
  if (name === 'models') loadWorkerOverview();
  if (name === 'strategy') loadStrategy();
  if (name === 'logs') loadLogs();
  if (name === 'jobs') refreshJobsPane();
  if (name === 'settings') {
    loadIcons();
    refreshWebPushStatus();
  }
  if (name === 'overview') {
    loadOverview();
    loadAuditRecent();
    loadApprovals();
  }
}

function switchSettingsSub(sub) {
  curSettingsSub = sub;
  document.querySelectorAll('.settings-subnav .subnav-item').forEach(btn => {
    btn.classList.toggle('active', btn.dataset.sub === sub);
  });
  document.querySelectorAll('.settings-pane').forEach(pane => {
    pane.classList.toggle('active', pane.id === 'set-' + sub);
  });
  if (sub === 'icons') loadIcons();
  if (sub === 'notify') refreshWebPushStatus();
}

function updateHeaderState() {
  const paused = !!curSettings?.paused;
  const dot = document.getElementById('hdrDot');
  const st = document.getElementById('hdrState');
  const bp = document.getElementById('btnPause');
  const bpIcon = document.getElementById('btnPauseIcon');
  if (dot) dot.className = 'status-dot rail-live-dot ' + (paused ? 'warn' : 'ok');
  if (st) {
    st.textContent = paused ? t('statePaused') : t('stateRunning');
    st.className = 'status-pill ' + (paused ? 'warn' : 'ok');
  }
  if (bp) {
    const label = paused ? t('btnResume') : t('btnPause');
    setBtnLabel(bp, label);
    bp.setAttribute('aria-label', label);
    bp.className = 'btn small ' + (paused ? 'primary' : 'warn');
  }
  if (bpIcon) bpIcon.innerHTML = svgIcon(paused ? 'play' : 'pause', 16);
}

function updateGlobalGuardStrip() {
  const strip = document.getElementById('globalGuardStrip');
  const pathsEl = document.getElementById('globalGuardStripPaths');
  const textEl = document.getElementById('globalGuardStripText');
  if (!strip) return;
  const groups = (draftGroups.length ? draftGroups : (curOverview?.groups || []));
  const off = groups.filter(g => g && g.enabled !== false && g.safetyGuardEnabled === false);
  strip.classList.toggle('hide', off.length === 0);
  if (textEl) textEl.textContent = t('safetyGuardStripText');
  if (pathsEl) pathsEl.textContent = off.map(g => g.path).join(', ');
}

// ==================== VIEW 1: Overview & Approvals ====================
function renderApprovals() {
  const pending = (curApprovals || []).filter(i => i && i.status === 'pending');
  const card = document.getElementById('approvalsCard');
  const emptyBar = document.getElementById('approvalsEmptyBar');
  const activeWrap = document.getElementById('approvalsActiveWrap');
  const badge = document.getElementById('approvalPendingCount');
  const tabBadge = document.getElementById('tabApprovalBadge');
  const listEl = document.getElementById('approvalsList');
  const hasPending = pending.length > 0;

  if (card) {
    card.classList.toggle('is-empty', !hasPending);
    card.classList.toggle('has-pending', hasPending);
  }
  emptyBar?.classList.toggle('hide', hasPending);
  activeWrap?.classList.toggle('hide', !hasPending);
  if (badge) badge.textContent = String(pending.length);
  if (tabBadge) {
    tabBadge.textContent = String(pending.length);
    tabBadge.className = hasPending ? 'count-pill warn' : 'count-pill hide';
  }
  if (!listEl) return;
  if (!hasPending) {
    listEl.innerHTML = '';
    return;
  }
  listEl.innerHTML = pending.map(item => {
    const src = [item.callerClient, item.endpointGroup].filter(Boolean).join(' · ') || '-';
    const rawTarget = String(item.target || '');
    const ttl = fmtCountdown(item.expiresAtUtc);
    return `<div class="approval-item">
      <div class="approval-item-main">
        <div class="approval-item-meta">
          <span class="status-pill warn">${esc(item.riskLabel)}</span>
          <span class="mono-pill">${esc(item.tool)}</span>
          <span class="status-pill info mono">${esc(src)}</span>
          <span class="mono-meta">${esc(item.id)}</span>
        </div>
        <code class="approval-cmd" title="${esc(rawTarget)}">${esc(rawTarget)}</code>
      </div>
      <div class="approval-item-side">
        <span class="approval-expiry">${esc(t('expiresIn'))} ${esc(ttl)}</span>
        <div class="approval-actions">
          <button type="button" class="btn primary small" onclick="decideApproval('${esc(item.id)}', true)">${esc(t('btnApprove'))}</button>
          <button type="button" class="btn danger small" onclick="decideApproval('${esc(item.id)}', false)">${esc(t('btnDeny'))}</button>
        </div>
      </div>
    </div>`;
  }).join('');
}

async function loadApprovals() {
  try {
    curApprovals = (await api('/api/approvals')).items || [];
    renderApprovals();
  } catch {}
}

async function decideApproval(id, approve) {
  try {
    await api(`/api/approvals/${encodeURIComponent(id)}/decide`, {
      method: 'POST',
      body: JSON.stringify({ approve: !!approve })
    });
    toast(approve ? t('approvalApproved') : t('approvalDenied'));
    await loadApprovals();
  } catch (e) {
    toast(t('approvalFailed') + e.message, true);
  }
}

function renderOverviewData(data) {
  const health = data.health || {};
  const tok = data.tokens || {};
  const totals = tok.totals || {};
  const schema = tok.schemaOverhead || {};

  const verEl = document.getElementById('hdrVersion');
  if (verEl) verEl.textContent = 'v' + (health.version || '__CMCP_VERSION__');
  const ilEl = document.getElementById('hdrIl');
  if (ilEl) {
    ilEl.textContent = data.elevated ? 'High-IL' : 'Med-IL';
    ilEl.className = 'mono-pill ' + (data.elevated ? 'warn' : 'ok');
  }

  const calls = Number(totals.calls ?? 0);
  const errors = Number(totals.errors ?? 0);
  const totalTok = Number(totals.totalTokens ?? 0);
  const savedTok = Number(totals.savedImageTokens ?? 0);
  const grossTok = totalTok + savedTok;
  const savedPct = grossTok > 0 ? Math.min(100, Math.round((savedTok / grossTok) * 100)) : 0;
  const errPct = calls > 0 ? ((errors / calls) * 100).toFixed(2) : '0';

  setKpiNum('kpiCalls', calls);
  document.getElementById('kpiCallsMeta').textContent = `up ${fmtUptime(health.uptimeSec)}`;
  const errEl = setKpiNum('kpiErrors', errors);
  if (errEl) errEl.className = 'metric-value mono' + (errors > 0 ? ' is-bad' : '');
  document.getElementById('kpiErrorsMeta').textContent = `${errPct}% rate`;
  setKpiNum('kpiTotalTok', totalTok);
  document.getElementById('kpiTotalTokMeta').textContent = `${Object.keys(tok.byRoute || {}).length} routes`;
  setKpiNum('kpiSavedTok', savedTok);
  document.getElementById('kpiSavedPct').textContent = `${savedPct}%`;
  const bar = document.getElementById('kpiSavedBar');
  const track = document.getElementById('kpiSavedTrack');
  if (bar) bar.style.width = `${savedPct}%`;
  if (track) track.setAttribute('aria-valuenow', String(savedPct));
  setKpiNum('kpiSchemaTok', schema.totalEstimatedTokens ?? 0);
  document.getElementById('kpiSchemaPct').textContent = `${schema.context200kPercent ?? 0}% of 200k`;

  const syncStamp = new Date().toLocaleTimeString();
  const topSync = document.getElementById('topbarSync');
  if (topSync) topSync.textContent = `${t('updatedAt')}${syncStamp}`;
  const metricsStamp = document.getElementById('metricsUpdated');
  if (metricsStamp) metricsStamp.textContent = `${t('updatedAt')}${syncStamp}`;

  // Endpoint interactive rows
  const groups = data.groups || [];
  const cntEl = document.getElementById('ovRoutesCount');
  if (cntEl) cntEl.textContent = `${groups.length} routes`;
  const epWrap = document.getElementById('ovEndpointRows');
  if (epWrap) {
    epWrap.innerHTML = groups.map(g => {
      const url = `${location.origin}${g.path}`;
      const dotCls = g.enabled === false ? 'bad' : (g.safetyGuardEnabled === false ? 'warn' : 'ok');
      const mods = (g.enabledModules || []).slice(0, 6).map(m => `<span class="tag-quiet">${esc(m)}</span>`).join('');
      const guardTag = g.safetyGuardEnabled === false ? `<span class="status-pill bad">${esc(t('statusGuardOff'))}</span>` : '';
      return `<div class="endpoint-row">
        <div class="endpoint-row-main">
          <span class="status-dot ${dotCls}" aria-hidden="true"></span>
          <div class="endpoint-path-wrap">
            <span class="endpoint-path">${esc(g.path)} ${guardTag}</span>
            <span class="endpoint-name">${esc(g.name)}</span>
          </div>
        </div>
        <div class="endpoint-mods">${mods}</div>
        <button type="button" class="btn ghost small" onclick="copyText('${esc(url)}', this)" aria-label="${esc(t('btnCopyUrl'))}">
          ${svgIcon('copy', 16)}
          <span class="btn-label">${esc(t('btnCopyUrl'))}</span>
        </button>
      </div>`;
    }).join('') || `<div class="empty-state">${esc(t('noGroups'))}</div>`;
  }

  // Upstreams mini strip
  const upWrap = document.getElementById('ovUpstreamStrip');
  if (upWrap) {
    const routes = Object.entries(health.routes || {});
    upWrap.innerHTML = routes.map(([p, r]) => {
      const dotCls = r.state === 'connected' ? 'ok' : (r.state === 'disabled' ? 'warn' : 'bad');
      return `<span class="mini-health-chip"><span class="status-dot ${dotCls}" aria-hidden="true"></span><span class="mono">${esc(p)}</span><span class="muted">${esc(r.mode)}</span></span>`;
    }).join('') || `<span class="muted">${esc(t('noneText'))}</span>`;
  }

  // Route Token Breakdown horizontal bars
  const barWrap = document.getElementById('routeTokBars');
  if (barWrap) {
    const entries = Object.entries(tok.byRoute || {});
    const maxTotal = Math.max(1, ...entries.map(([, r]) =>
      Number(r.inputTokens || 0) + Number(r.outputTextTokens || 0) + Number(r.outputImageTokens || 0) + Number(r.savedImageTokens || 0)
    ));
    barWrap.innerHTML = entries.map(([route, r]) => {
      const textTok = Number(r.inputTokens || 0) + Number(r.outputTextTokens || 0);
      const imgTok = Number(r.outputImageTokens || 0);
      const svTok = Number(r.savedImageTokens || 0);
      const pUsed = Math.max(textTok > 0 ? 1 : 0, (textTok / maxTotal) * 100);
      const pImg = (imgTok / maxTotal) * 100;
      const pSaved = (svTok / maxTotal) * 100;
      return `<div class="route-bar-row">
        <div class="route-bar-label">
          <span class="route-bar-path">${esc(route)}</span>
          <span class="route-bar-calls">${esc(fmtNum(r.calls ?? 0))} ${esc(t('callsUnit'))}</span>
        </div>
        <div class="route-bar-track" title="text=${fmtNum(textTok)} img=${fmtNum(imgTok)} saved=${fmtNum(svTok)}">
          ${pUsed > 0 ? `<div class="route-bar-seg used" style="width:${pUsed.toFixed(2)}%"></div>` : ''}
          ${pImg > 0 ? `<div class="route-bar-seg img" style="width:${pImg.toFixed(2)}%"></div>` : ''}
          ${pSaved > 0 ? `<div class="route-bar-seg saved" style="width:${pSaved.toFixed(2)}%"></div>` : ''}
        </div>
        <div class="route-bar-stats">${esc(fmtNum(textTok + imgTok))} tok${svTok > 0 ? ` · <span class="route-bar-saved">-${esc(fmtNum(svTok))}</span>` : ''}</div>
      </div>`;
    }).join('') || `<div class="empty-state">${esc(t('noCalls'))}</div>`;
  }

  // Quick Connect & Auth/Net telemetry
  window._qcBaseUrl = (health.externalUrl || location.origin || 'http://127.0.0.1:8090').replace(/\/+$/, '');
  window._qcRoutePath = health.computerRoutePath || '/computer';
  renderQuickConnect();

  const oauth = data.oauth || {};
  const authInfo = document.getElementById('authNetInfo');
  if (authInfo) {
    authInfo.innerHTML = [
      [t('kvListen'), health.listen],
      [t('kvExternalUrl'), health.externalUrl],
      [t('kvOauthConfigured'), oauth.passwordConfigured ? t('yesText') : t('noText')],
      [t('kvOauthClients'), oauth.registeredClients ?? 0],
      [t('kvActiveTokensSessions'), `${oauth.activeTokens ?? 0} / ${oauth.activeSessions ?? 0}`],
      [t('kvProcessIl'), data.elevated ? t('ilHigh') : t('ilMedium')],
      [t('kvUptime'), fmtUptime(health.uptimeSec)]
    ].map(([k, v]) => `<div class="kv-row"><span class="kv-row-k">${esc(k)}</span><span class="kv-row-v">${esc(v)}</span></div>`).join('');
  }

  updateGlobalGuardStrip();
}

async function loadOverview() {
  try {
    curOverview = await api('/api/overview');
    renderOverviewData(curOverview);
  } catch {}
}

let _qcClient = 'gemini';
function setQuickConnectClient(client) {
  _qcClient = client;
  for (const k of ['gemini', 'claude', 'cursor']) {
    const btn = document.getElementById('qcBtn' + k[0].toUpperCase() + k.slice(1));
    if (btn) {
      const act = k === client;
      btn.classList.toggle('active', act);
      btn.setAttribute('aria-selected', act ? 'true' : 'false');
    }
  }
  renderQuickConnect();
}

function buildQuickConnectSnippet(client) {
  const base = (window._qcBaseUrl || location.origin || 'http://127.0.0.1:8090').replace(/\/+$/, '');
  const routePath = '/' + String(window._qcRoutePath || '/computer').replace(/^\/+/, '');
  const url = base + routePath;
  if (client === 'gemini') return JSON.stringify({ mcpServers: { 'computer-mcp': { httpUrl: url } } }, null, 2);
  if (client === 'claude') return `claude mcp add --transport http computer-mcp "${url}"`;
  return JSON.stringify({ mcpServers: { 'computer-mcp': { url } } }, null, 2);
}

function renderQuickConnect() {
  const el = document.getElementById('quickConnectCode');
  const fileEl = document.getElementById('qcFileLabel');
  const langEl = document.getElementById('qcLangLabel');
  const hintEl = document.getElementById('qcEndpointHint');
  if (el) el.textContent = buildQuickConnectSnippet(_qcClient);
  if (hintEl) hintEl.textContent = window._qcRoutePath || '/computer';
  if (fileEl) {
    fileEl.textContent = _qcClient === 'gemini'
      ? '~/.gemini/settings.json'
      : (_qcClient === 'claude' ? 'shell' : '.cursor/mcp.json');
  }
  if (langEl) langEl.textContent = _qcClient === 'claude' ? 'sh' : 'json';
}

function copyQuickConnect() {
  copyText(buildQuickConnectSnippet(_qcClient), document.getElementById('qcCopyBtn'));
}

function renderAuditRecentData(data) {
  const stats = document.getElementById('auditSummaryBadges');
  if (stats) {
    stats.innerHTML =
      `<span>${esc(t('auditTotal'))} ${esc(data.total ?? 0)}</span>` +
      `<span>${esc(t('auditErrors'))} ${esc(data.errors ?? 0)}</span>` +
      `<span>${esc(t('auditBlocked'))} ${esc(data.blocked ?? 0)}</span>`;
  }
  const wrap = document.getElementById('auditTimeline');
  if (!wrap) return;
  const items = (data.items || []).slice(0, 7);
  if (!items.length) {
    wrap.innerHTML = `<div class="empty-state">${esc(t('noAuditRecords'))}</div>`;
    return;
  }
  wrap.innerHTML = items.map(it => {
    const tm = it.ts ? new Date(it.ts).toLocaleTimeString() : '-';
    const dotCls = it.ok ? 'ok' : 'bad';
    const detail = it.error || it.target || it.origin || (it.ok ? 'completed' : 'error');
    return `<div class="audit-event">
      <div class="audit-rail-node"><span class="status-dot ${dotCls}" aria-hidden="true"></span></div>
      <div class="audit-event-body">
        <div class="audit-event-top">
          <span class="audit-tool">${esc(it.tool || '-')}</span>
          <span class="audit-time">${esc(tm)}</span>
        </div>
        <div class="audit-detail ${it.ok ? '' : 'is-err'}" title="${esc(detail)}">${esc(detail)}</div>
      </div>
      <span class="audit-dur">${esc(it.elapsedMs ?? 0)}ms</span>
    </div>`;
  }).join('');
}

async function loadAuditRecent() {
  try {
    curAuditRecent = await api('/api/audit/recent?limit=30');
    renderAuditRecentData(curAuditRecent);
  } catch {}
}

// ==================== VIEW 2: Groups (Master-Detail Route Workbench) ====================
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
    allowedReadRoots: Array.isArray(g.allowedReadRoots) ? g.allowedReadRoots.slice() : []
  };
}

async function loadGroups() {
  try {
    curGroupsMeta = await api('/api/groups');
    draftGroups = (curGroupsMeta.groups || []).map(cloneGroup);
    if (selectedGroupIdx >= draftGroups.length) selectedGroupIdx = 0;
    renderGroups();
    updateGlobalGuardStrip();
  } catch (e) {
    toast(e.message, true);
  }
}

function selectGroup(idx) {
  selectedGroupIdx = idx;
  groupInspectorMode = 'inspect';
  renderGroups();
}

function openNewGroupPanel() {
  groupInspectorMode = 'new';
  renderGroups();
}

function openGroupsImportPanel() {
  groupInspectorMode = 'import';
  renderGroups();
}

function closeGroupPanel() {
  groupInspectorMode = 'inspect';
  renderGroups();
}

async function createGroup() {
  let path = (document.getElementById('newGrpPath')?.value || '').trim();
  if (!path) return;
  if (!path.startsWith('/')) path = '/' + path;
  const name = (document.getElementById('newGrpName')?.value || '').trim() || path.slice(1);
  const preset = document.getElementById('newGrpPreset')?.value || 'full';
  const presetMods = {
    full: ['file', 'search', 'shell', 'worker', 'gui', 'upstream'],
    code: ['file', 'search', 'shell', 'worker'],
    gui: ['gui'],
    readonly: ['file', 'search']
  }[preset] || ['file', 'search', 'shell', 'worker', 'gui', 'upstream'];
  try {
    await api('/api/groups', {
      method: 'POST',
      body: JSON.stringify({
        path, name, enabled: true, enabledModules: presetMods,
        disabledTools: [], safetyGuardEnabled: true, injectWorkspaceRules: true,
        allowedModelPools: [], allowedReadRoots: []
      })
    });
    groupInspectorMode = 'inspect';
    toast(`+ ${path}`);
    await loadGroups();
    const newIdx = draftGroups.findIndex(g => g.path === path);
    if (newIdx >= 0) selectedGroupIdx = newIdx;
    renderGroups();
    await loadOverview();
  } catch (e) {
    toast(e.message, true);
  }
}

async function exportGroupsJson() {
  try {
    const data = await api('/api/groups/export');
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = 'endpoint-groups.json';
    a.click();
    URL.revokeObjectURL(a.href);
    toast('endpoint-groups.json');
  } catch (e) {
    toast(e.message, true);
  }
}

async function importGroupsJson() {
  try {
    const raw = (document.getElementById('groupsImportText')?.value || '').trim();
    const parsed = JSON.parse(raw);
    const replace = !!document.getElementById('groupsImportReplace')?.checked;
    const res = await api('/api/groups/import', { method: 'POST', body: JSON.stringify({ groups: parsed, replace }) });
    toast(`Imported ${res.imported ?? 0}`);
    groupInspectorMode = 'inspect';
    await loadGroups();
    await loadOverview();
  } catch (e) {
    toast(e.message, true);
  }
}

function toggleGroupModule(idx, mod, checked) {
  const g = draftGroups[idx];
  if (!g) return;
  const set = new Set((g.enabledModules || []).map(x => x.toLowerCase()));
  if (checked) set.add(mod); else set.delete(mod);
  g.enabledModules = Array.from(set);
  renderGroups();
}

function toggleGroupPool(idx, poolName, checked) {
  const g = draftGroups[idx];
  if (!g) return;
  const key = poolName.toLowerCase();
  const set = new Set((g.allowedModelPools || []).map(x => x.toLowerCase()));
  if (checked) set.add(key); else set.delete(key);
  g.allowedModelPools = Array.from(set);
  renderGroups();
}

function updateGroupField(idx, field, val) {
  if (!draftGroups[idx]) return;
  draftGroups[idx][field] = val;
  if (field === 'safetyGuardEnabled' || field === 'enabled') {
    renderGroups();
    updateGlobalGuardStrip();
  }
}

async function saveGroup(idx) {
  const g = draftGroups[idx];
  if (!g) return;
  const disEl = document.getElementById('grpDisToolsInput');
  if (disEl) {
    g.disabledTools = disEl.value.split(',').map(x => x.trim()).filter(Boolean);
  }
  try {
    await api(`/api/groups/${encodeURIComponent(g.path.replace(/^\/+/, ''))}`, {
      method: 'PUT',
      body: JSON.stringify(g)
    });
    toast(`${g.path} saved`);
    await loadGroups();
    await loadOverview();
  } catch (e) {
    toast(e.message, true);
  }
}

async function deleteGroup(path) {
  if (!await uiConfirm(`${t('confirmDeleteGroup')}${path}?`)) return;
  try {
    await api(`/api/groups/${encodeURIComponent(path.replace(/^\/+/, ''))}`, { method: 'DELETE' });
    selectedGroupIdx = 0;
    toast(`Deleted ${path}`);
    await loadGroups();
    await loadOverview();
  } catch (e) {
    toast(e.message, true);
  }
}

function renderGroups() {
  const listEl = document.getElementById('groupsList');
  const inspEl = document.getElementById('groupInspector');
  const cntEl = document.getElementById('groupsCount');
  if (cntEl) cntEl.textContent = String(draftGroups.length);
  if (!listEl || !inspEl) return;

  listEl.innerHTML = draftGroups.map((g, idx) => {
    const active = groupInspectorMode === 'inspect' && idx === selectedGroupIdx;
    const dotCls = g.enabled === false ? 'bad' : (g.safetyGuardEnabled === false ? 'warn' : 'ok');
    return `<button type="button" class="route-nav-item ${active ? 'active' : ''}" onclick="selectGroup(${idx})">
      <span class="route-nav-left">
        <span class="status-dot ${dotCls}" aria-hidden="true"></span>
        <span class="route-nav-copy">
          <span class="route-nav-path">${esc(g.path)}</span>
          <span class="route-nav-name">${esc(g.name || g.path)}</span>
        </span>
      </span>
      <span class="mono-pill ${g.safetyGuardEnabled === false ? 'bad' : ''}">${(g.enabledModules || []).length}</span>
    </button>`;
  }).join('') || `<div class="empty-state">${esc(t('noGroups'))}</div>`;

  if (groupInspectorMode === 'new') {
    inspEl.innerHTML = `
      <div class="inspector-head">
        <h3 class="panel-title">${esc(t('hdrCreateGroup'))}</h3>
        <button type="button" class="btn ghost icon-btn small" onclick="closeGroupPanel()" aria-label="Close">${svgIcon('x', 16)}</button>
      </div>
      <div class="field-grid-3">
        <div class="field">
          <label for="newGrpPath">${esc(t('lblGroupPath'))}</label>
          <input id="newGrpPath" type="text" class="mono-input" placeholder="${esc(t('phGroupPath'))}" />
        </div>
        <div class="field">
          <label for="newGrpName">${esc(t('lblGroupName'))}</label>
          <input id="newGrpName" type="text" placeholder="${esc(t('phGroupName'))}" />
        </div>
        <div class="field">
          <label for="newGrpPreset">${esc(t('lblGroupQuick'))}</label>
          <select id="newGrpPreset">
            <option value="full">${esc(t('presetFull'))}</option>
            <option value="code">${esc(t('presetCode'))}</option>
            <option value="gui">${esc(t('presetGui'))}</option>
            <option value="readonly">${esc(t('presetReadonly'))}</option>
          </select>
        </div>
      </div>
      <div class="actions">
        <button type="button" class="btn primary small" onclick="createGroup()">${esc(t('btnCreateAndEdit'))}</button>
        <button type="button" class="btn ghost small" onclick="closeGroupPanel()">${esc(t('btnCancel'))}</button>
      </div>`;
    return;
  }

  if (groupInspectorMode === 'import') {
    inspEl.innerHTML = `
      <div class="inspector-head">
        <h3 class="panel-title">${esc(t('hdrImportGroups'))}</h3>
        <button type="button" class="btn ghost icon-btn small" onclick="closeGroupPanel()" aria-label="Close">${svgIcon('x', 16)}</button>
      </div>
      <textarea id="groupsImportText" class="mono-textarea" style="min-height:140px" placeholder="${esc(t('phGroupsImport'))}"></textarea>
      <div class="inline-panel-actions spread">
        <label class="switch-inline"><input id="groupsImportReplace" type="checkbox" /><span class="switch-track"></span><span>${esc(t('lblImportGroupsReplace'))}</span></label>
        <div class="actions">
          <button type="button" class="btn primary small" onclick="importGroupsJson()">${esc(t('btnDoImport'))}</button>
          <button type="button" class="btn ghost small" onclick="closeGroupPanel()">${esc(t('btnCancel'))}</button>
        </div>
      </div>`;
    return;
  }

  const g = draftGroups[selectedGroupIdx];
  if (!g) {
    inspEl.innerHTML = `<div class="empty-state">${esc(t('noGroups'))}</div>`;
    return;
  }
  const idx = selectedGroupIdx;
  const fullUrl = `${location.origin}${g.path}`;
  const isDefault = g.path === '/computer';
  const allMods = curGroupsMeta.modules || ['file', 'search', 'shell', 'worker', 'gui', 'upstream'];
  const pools = curGroupsMeta.modelPools || [];

  const tiles = allMods.map(m => {
    const active = (g.enabledModules || []).some(x => x.toLowerCase() === m.toLowerCase());
    const iconName = ICONS[m] ? m : 'worker';
    const descKey = MOD_DESC_KEYS[m];
    return `<label class="module-tile ${active ? 'is-active' : ''}">
      <input type="checkbox" ${active ? 'checked' : ''} onchange="toggleGroupModule(${idx},'${esc(m)}',this.checked)" />
      <span class="module-tile-left">
        <span class="module-tile-icon">${svgIcon(iconName, 16)}</span>
        <span class="module-tile-copy">
          <span class="module-tile-name">${esc(m)}</span>
          ${descKey ? `<span class="module-tile-desc">${esc(t(descKey))}</span>` : ''}
        </span>
      </span>
      <span class="status-dot ${active ? 'accent' : ''}" aria-hidden="true"></span>
    </label>`;
  }).join('');

  const poolPills = pools.length ? pools.map(p => {
    const active = (g.allowedModelPools || []).some(x => x.toLowerCase() === String(p.name).toLowerCase());
    return `<label class="chip-check ${active ? 'is-active' : ''}">
      <input type="checkbox" ${active ? 'checked' : ''} onchange="toggleGroupPool(${idx},'${esc(p.name)}',this.checked)" />
      <span class="mono">${esc(p.name)}</span>
    </label>`;
  }).join('') : `<span class="muted">${esc(t('noPools'))}</span>`;

  const warnHtml = g.safetyGuardEnabled === false
    ? `<div class="warn-strip">${svgIcon('alert', 16)}<span>${esc(t('safetyGuardWarning'))}</span></div>`
    : '';

  inspEl.innerHTML = `
    <div class="inspector-head">
      <div class="inspector-id">
        <div class="inspector-path-row">
          <span class="inspector-path">${esc(g.path)}</span>
          ${isDefault ? `<span class="status-pill info">${esc(t('badgeDefaultEndpoint'))}</span>` : ''}
          <button type="button" class="btn ghost icon-btn small" onclick="copyText('${esc(fullUrl)}', this)" aria-label="${esc(t('btnCopyUrl'))}" title="${esc(t('btnCopyUrl'))}">${svgIcon('copy', 16)}</button>
        </div>
        <span class="inspector-url">${esc(fullUrl)}</span>
      </div>
      <div class="actions">
        <label class="switch-inline"><input type="checkbox" ${g.enabled ? 'checked' : ''} onchange="updateGroupField(${idx},'enabled',this.checked)" /><span class="switch-track"></span><span>${esc(t('statusEnabled'))}</span></label>
        <button type="button" class="btn primary small" onclick="saveGroup(${idx})">${esc(t('btnSave'))}</button>
        ${isDefault ? '' : `<button type="button" class="btn danger icon-btn small" onclick="deleteGroup('${esc(g.path)}')" aria-label="${esc(t('btnDelete'))}" title="${esc(t('btnDelete'))}">${svgIcon('trash', 16)}</button>`}
      </div>
    </div>

    ${warnHtml}

    <div class="field">
      <label for="grpNameInput">${esc(t('lblGroupName'))}</label>
      <input id="grpNameInput" type="text" class="input-wide" value="${esc(g.name)}" oninput="updateGroupField(${idx},'name',this.value)" />
    </div>

    <div class="field">
      <label>${esc(t('lblEnabledModules'))}</label>
      <div class="module-matrix">${tiles}</div>
    </div>

    <div class="policy-rows">
      <div class="setting-row">
        <div class="setting-info">
          <span class="setting-label">${esc(t('lblSafetyGuard'))}</span>
          <span class="setting-hint">${esc(t('hintSafetyGuard'))}</span>
        </div>
        <label class="switch-ctl"><input type="checkbox" ${g.safetyGuardEnabled !== false ? 'checked' : ''} onchange="updateGroupField(${idx},'safetyGuardEnabled',this.checked)" /><span class="switch-track"></span></label>
      </div>
      <div class="setting-row">
        <div class="setting-info">
          <span class="setting-label">${esc(t('lblInjectRules'))}</span>
          <span class="setting-hint">${esc(t('hintInjectRules'))}</span>
        </div>
        <label class="switch-ctl"><input type="checkbox" ${g.injectWorkspaceRules !== false ? 'checked' : ''} onchange="updateGroupField(${idx},'injectWorkspaceRules',this.checked)" /><span class="switch-track"></span></label>
      </div>
      <div class="setting-row">
        <div class="setting-info">
          <span class="setting-label">${esc(t('lblAllowedPools'))}</span>
          <span class="setting-hint">${esc(t('hintAllowedPools'))}</span>
        </div>
        <div class="pill-choice-row">${poolPills}</div>
      </div>
      <div class="setting-row">
        <div class="setting-info">
          <label for="grpDisToolsInput">${esc(t('lblDisabledTools'))}</label>
        </div>
        <input id="grpDisToolsInput" type="text" class="input-wide mono-input" value="${esc((g.disabledTools || []).join(', '))}" placeholder="${esc(t('phDisabledTools'))}" />
      </div>
    </div>`;
}

// ==================== VIEW 3: Models & Pools ====================
function defaultWorkerTiers() {
  return [
    { name: 'coding', description: '主力编码', targets: [{ channel: 'agy', model: null }, { channel: 'dsh', model: null }, { channel: 'claude', model: null }] },
    { name: 'deep', description: '深度推理', targets: [{ channel: 'agy', model: null }, { channel: 'claude', model: null }] },
    { name: 'free', description: '批量检查', targets: [{ channel: 'dsh', model: null }, { channel: 'opencode', model: null }] }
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

function openNewPoolForm() { document.getElementById('newPoolBox')?.classList.remove('hide'); }
function closeNewPoolForm() { document.getElementById('newPoolBox')?.classList.add('hide'); }
function togglePoolsImportBox() { document.getElementById('poolsImportBox')?.classList.toggle('hide'); }

async function exportPoolsJson() {
  try {
    const data = await api('/api/workers/pools/export');
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = 'model-pools.json';
    a.click();
    URL.revokeObjectURL(a.href);
    toast('model-pools.json');
  } catch (e) {
    toast(e.message, true);
  }
}

async function importPoolsJson() {
  try {
    const raw = (document.getElementById('poolsImportText')?.value || '').trim();
    const parsed = JSON.parse(raw);
    const replace = !!document.getElementById('poolsImportReplace')?.checked;
    const res = await api('/api/workers/pools/import', { method: 'POST', body: JSON.stringify({ pools: parsed, replace }) });
    toast(`Imported ${res.imported ?? 0}`);
    togglePoolsImportBox();
    await loadWorkerOverview();
  } catch (e) {
    toast(e.message, true);
  }
}

async function createPool() {
  const name = (document.getElementById('newPoolName')?.value || '').trim().toLowerCase();
  const description = (document.getElementById('newPoolDesc')?.value || '').trim();
  if (!name) return;
  try {
    await api('/api/workers/pools', { method: 'POST', body: JSON.stringify({ name, description, targets: [{ channel: 'dsh', model: null }] }) });
    closeNewPoolForm();
    document.getElementById('newPoolName').value = '';
    document.getElementById('newPoolDesc').value = '';
    toast(`+ ${name}`);
    await loadWorkerOverview();
    await loadGroups();
  } catch (e) {
    toast(e.message, true);
  }
}

async function savePool(idx) {
  const p = draftWorkerPolicy.tiers[idx];
  if (!p) return;
  try {
    await api(`/api/workers/pools/${encodeURIComponent(p.name)}`, { method: 'PUT', body: JSON.stringify(p) });
    toast(`${p.name} saved`);
    await loadWorkerOverview();
    await loadGroups();
  } catch (e) {
    toast(e.message, true);
  }
}

async function deletePool(idx) {
  const p = draftWorkerPolicy.tiers[idx];
  if (!p || !await uiConfirm(`${t('confirmDeletePool')}${p.name}?`)) return;
  try {
    await api(`/api/workers/pools/${encodeURIComponent(p.name)}`, { method: 'DELETE' });
    toast(`Deleted ${p.name}`);
    await loadWorkerOverview();
    await loadGroups();
  } catch (e) {
    toast(e.message, true);
  }
}

function addPoolTarget(pIdx) {
  draftWorkerPolicy.tiers[pIdx]?.targets.push({ channel: 'agy', model: null });
  renderPools();
}

function removePoolTarget(pIdx, tIdx) {
  draftWorkerPolicy.tiers[pIdx]?.targets.splice(tIdx, 1);
  renderPools();
}

function movePoolTarget(pIdx, tIdx, dir) {
  const targets = draftWorkerPolicy.tiers[pIdx]?.targets;
  if (!targets) return;
  const next = tIdx + dir;
  if (next < 0 || next >= targets.length) return;
  [targets[tIdx], targets[next]] = [targets[next], targets[tIdx]];
  renderPools();
}

const customPoolModelRows = new Set();

function getKnownModelsForChannel(ch) {
  const key = String(ch || '').toLowerCase();
  const cached = draftWorkerPolicy.discoveredModelsCache?.[key];
  if (Array.isArray(cached) && cached.length) return cached;
  const chObj = (curWorkerOverview?.channels || []).find(c => String(c.channel || '').toLowerCase() === key);
  return Array.isArray(chObj?.models) ? chObj.models : [];
}

function updatePoolTarget(pIdx, tIdx, field, val) {
  const tgt = draftWorkerPolicy.tiers[pIdx]?.targets?.[tIdx];
  if (!tgt) return;
  if (field === 'channel') {
    tgt.channel = val.trim().toLowerCase();
    customPoolModelRows.delete(`${pIdx}:${tIdx}`);
    renderPools();
    return;
  }
  tgt[field] = field === 'model' ? (val.trim() || null) : val.trim().toLowerCase();
}

function onPoolModelSelect(pIdx, tIdx, val) {
  const rowKey = `${pIdx}:${tIdx}`;
  if (val === '__custom__') {
    customPoolModelRows.add(rowKey);
    renderPools();
    const inp = document.getElementById(`poolModelInput-${pIdx}-${tIdx}`);
    if (inp) inp.focus();
    return;
  }
  customPoolModelRows.delete(rowKey);
  updatePoolTarget(pIdx, tIdx, 'model', val);
}

function renderPools() {
  const wrap = document.getElementById('poolsList');
  if (!wrap) return;
  const knownCh = ['agy', 'claude', 'dsh', 'opencode'];
  const customOptLabel = curLang === 'en' ? 'Custom model ID…' : '自定义输入模型…';
  wrap.innerHTML = (draftWorkerPolicy.tiers || []).map((pool, pIdx) => {
    const isDef = ['coding', 'deep', 'free'].includes(pool.name);
    const steps = (pool.targets || []).map((tg, tIdx) => {
      const chModels = getKnownModelsForChannel(tg.channel);
      const rowKey = `${pIdx}:${tIdx}`;
      const curModel = String(tg.model || '');
      const useSelect = chModels.length > 0 && !customPoolModelRows.has(rowKey);
      let modelControl = '';
      if (useSelect) {
        const hasCur = !curModel || chModels.some(m => String(m.id || '') === curModel);
        const opts = [
          `<option value="" ${!curModel ? 'selected' : ''}>${esc(t('phDefaultModelOpt'))}</option>`,
          ...chModels.map(m => {
            const id = String(m.id || '');
            const label = m.displayName && m.displayName !== id ? `${id} (${m.displayName})` : id;
            return `<option value="${esc(id)}" ${curModel === id ? 'selected' : ''}>${esc(label)}</option>`;
          }),
          ...(!hasCur ? [`<option value="${esc(curModel)}" selected>${esc(curModel)}</option>`] : []),
          `<option value="__custom__">${esc(customOptLabel)}</option>`
        ].join('');
        modelControl = `<select class="mono-select" onchange="onPoolModelSelect(${pIdx},${tIdx},this.value)" aria-label="Model">${opts}</select>`;
      } else {
        modelControl = `<input id="poolModelInput-${pIdx}-${tIdx}" type="text" class="mono-input" value="${esc(curModel)}" placeholder="${esc(t('phDefaultModelOpt'))}" oninput="updatePoolTarget(${pIdx},${tIdx},'model',this.value)" aria-label="Model" />`;
      }
      return `
      <div class="pipeline-step">
        <span class="step-idx">${tIdx + 1}</span>
        <select onchange="updatePoolTarget(${pIdx},${tIdx},'channel',this.value)" aria-label="Channel">
          ${knownCh.map(c => `<option value="${c}" ${tg.channel === c ? 'selected' : ''}>${c}</option>`).join('')}
        </select>
        ${modelControl}
        <div class="step-actions">
          <button type="button" class="btn ghost icon-btn small" onclick="movePoolTarget(${pIdx},${tIdx},-1)" ${tIdx === 0 ? 'disabled' : ''} aria-label="${esc(t('ariaMoveUp'))}">${svgIcon('arrowUp', 16)}</button>
          <button type="button" class="btn ghost icon-btn small" onclick="movePoolTarget(${pIdx},${tIdx},1)" ${tIdx === pool.targets.length - 1 ? 'disabled' : ''} aria-label="${esc(t('ariaMoveDown'))}">${svgIcon('arrowDown', 16)}</button>
          <button type="button" class="btn danger icon-btn small" onclick="removePoolTarget(${pIdx},${tIdx})" aria-label="${esc(t('ariaRemoveTarget'))}">${svgIcon('x', 16)}</button>
        </div>
      </div>`;
    }).join('');
    return `<div class="pipeline-card">
      <div class="pipeline-head">
        <div class="pipeline-id">
          <span class="pipeline-name">${esc(pool.name)}</span>
          <span class="mono-pill ${isDef ? 'ok' : ''}">${esc(isDef ? t('badgeDefaultPool') : t('badgeCustomPool'))}</span>
          <input type="text" class="pipeline-desc-input" value="${esc(pool.description || '')}" placeholder="${esc(t('phPoolDescInline'))}" oninput="draftWorkerPolicy.tiers[${pIdx}].description=this.value" aria-label="${esc(t('lblPoolDesc'))}" />
        </div>
        <div class="actions">
          <button type="button" class="btn ghost small" onclick="addPoolTarget(${pIdx})">${svgIcon('plus', 16)}<span>${esc(t('btnAddTarget'))}</span></button>
          <button type="button" class="btn primary small" onclick="savePool(${pIdx})">${esc(t('btnSave'))}</button>
          <button type="button" class="btn danger icon-btn small" onclick="deletePool(${idxSafe(pIdx)})" aria-label="${esc(t('btnDelete'))}">${svgIcon('trash', 16)}</button>
        </div>
      </div>
      <div class="pipeline-chain">${steps || `<div class="muted">${esc(t('noTargetsHint'))}</div>`}</div>
    </div>`;
  }).join('') || `<div class="empty-state">${esc(t('noPools'))}</div>`;
}

function idxSafe(i) { return Number(i) || 0; }

function parsePatternInput(raw) {
  const seen = new Set();
  const out = [];
  for (const part of String(raw || '').split(',')) {
    const tr = part.trim();
    if (!tr) continue;
    const k = tr.toLowerCase();
    if (seen.has(k)) continue;
    seen.add(k);
    out.push(tr);
  }
  return out;
}

function matchesWildcard(value, pattern) {
  if (!value || !pattern) return false;
  const v = String(value).toLowerCase();
  const p = String(pattern).toLowerCase();
  if (!p.includes('*')) return v === p;
  const escPat = p.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*');
  return new RegExp(`^${escPat}$`, 'i').test(v);
}

function onGlobalPatternsInput() {
  draftWorkerPolicy.globalDisabledModelPatterns = parsePatternInput(document.getElementById('optGlobalDisabledPatterns')?.value);
  renderModelCatalog();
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
  if (next.length) draftWorkerPolicy.disabledModels[ch] = next;
  else delete draftWorkerPolicy.disabledModels[ch];
  renderModelCatalog();
}

function renderWorkers() {
  if (!curWorkerOverview) return;
  const channels = curWorkerOverview.channels || [];
  const routesEl = document.getElementById('workerUpstreamRoutes');
  const lastEl = document.getElementById('workerLastRefresh');
  const stripEl = document.getElementById('workerHealthStrip');
  const ovStrip = document.getElementById('ovWorkerStrip');

  if (routesEl) {
    const routes = curWorkerOverview.upstreamRoutes || [];
    routesEl.innerHTML = routes.length
      ? routes.map(r => `<span class="mini-health-chip"><span class="status-dot ok" aria-hidden="true"></span><span class="mono">/${esc(r)}</span></span>`).join('')
      : `<span class="muted">${esc(t('noUpstreams'))}</span>`;
  }
  if (lastEl) {
    const ts = draftWorkerPolicy.lastModelRefreshUtc || curWorkerOverview.lastModelRefreshUtc;
    lastEl.textContent = ts ? `${t('lblLastRefresh')}${new Date(ts).toLocaleTimeString()}` : '';
  }

  if (ovStrip) {
    ovStrip.innerHTML = channels.map(c => {
      const ch = String(c.channel || '').toLowerCase();
      const en = !draftWorkerPolicy.disabledChannels.includes(ch);
      const cls = !en ? 'bad' : (c.available ? 'ok' : 'warn');
      return `<span class="mini-health-chip"><span class="status-dot ${cls}" aria-hidden="true"></span><span class="mono">${esc(ch)}</span></span>`;
    }).join('') || `<span class="muted">-</span>`;
  }

  if (stripEl) {
    stripEl.innerHTML = channels.map(c => {
      const ch = String(c.channel || '').toLowerCase();
      const en = !draftWorkerPolicy.disabledChannels.includes(ch);
      const models = (draftWorkerPolicy.discoveredModelsCache[ch]?.length ? draftWorkerPolicy.discoveredModelsCache[ch] : c.models) || [];
      const dotCls = !en ? 'bad' : (c.available ? 'ok' : 'warn');
      const stTxt = !en ? t('statusDisabled') : (c.available ? t('statusReady') : t('statusMissing'));
      return `<div class="channel-health-card ${en ? '' : 'is-disabled'}">
        <div class="channel-health-top">
          <div class="channel-health-id">
            <span class="status-dot ${dotCls}" aria-hidden="true"></span>
            <span class="channel-health-name">${esc(c.displayName || ch)}</span>
          </div>
          <label class="switch-ctl"><input type="checkbox" ${en ? 'checked' : ''} onchange="toggleWorkerChannel('${esc(ch)}',this.checked)" aria-label="${esc(ch)}" /><span class="switch-track"></span></label>
        </div>
        <div class="channel-health-meta">
          <span class="mono">${esc(ch)} · ${models.length} ${esc(t('modelsUnit'))}</span>
          <div class="actions">
            <span>${esc(stTxt)}</span>
            <button type="button" id="btnFetchModel-${esc(ch)}" class="btn ghost icon-btn small" onclick="refreshWorkerModels('${esc(ch)}')" aria-label="${esc(t('btnFetchModels'))}" title="${esc(t('btnFetchModels'))}">${svgIcon('refresh', 16)}</button>
          </div>
        </div>
      </div>`;
    }).join('');
  }

  renderModelCatalog();
}

function renderModelCatalog() {
  const wrap = document.getElementById('modelCatalogList');
  if (!wrap || !curWorkerOverview) return;
  const q = (document.getElementById('catalogFilter')?.value || '').trim().toLowerCase();
  const channels = curWorkerOverview.channels || [];
  wrap.innerHTML = channels.map(c => {
    const ch = String(c.channel || '').toLowerCase();
    const models = ((draftWorkerPolicy.discoveredModelsCache[ch]?.length ? draftWorkerPolicy.discoveredModelsCache[ch] : c.models) || [])
      .filter(m => !q || String(m.id || '').toLowerCase().includes(q) || String(m.displayName || '').toLowerCase().includes(q) || ch.includes(q));
    if (!models.length && q) return '';
    const chips = models.map(m => {
      const mid = m.id || '';
      const chDis = (draftWorkerPolicy.disabledModels[ch] || []).some(r => matchesWildcard(mid, r));
      const gRule = (draftWorkerPolicy.globalDisabledModelPatterns || []).find(pat => matchesWildcard(mid, pat));
      return `<label class="model-chip ${(chDis || gRule) ? 'is-blocked' : ''}" title="${esc(gRule ? `Blocked by ${gRule}` : (m.displayName || mid))}">
        <input type="checkbox" ${!chDis ? 'checked' : ''} onchange="toggleWorkerModel('${esc(ch)}','${esc(mid)}',this.checked)" />
        <span>${esc(mid)}</span>
      </label>`;
    }).join('');
    return `<div class="catalog-group">
      <div class="catalog-group-head">
        <span>${esc(ch)}</span>
        <span>${models.length}</span>
      </div>
      <div class="catalog-chips">${chips || `<span class="muted">${esc(t('noCachedModelsHint'))}</span>`}</div>
    </div>`;
  }).join('') || `<div class="empty-state">${esc(t('noCachedModelsHint'))}</div>`;
}

async function loadWorkerOverview() {
  try {
    curWorkerOverview = await api('/api/workers/overview');
    syncDraftWorkerPolicy(curWorkerOverview.policy);
    renderWorkers();
  } catch (e) {
    toast(e.message, true);
  }
}

async function refreshWorkerModels(channel) {
  const btn = channel ? document.getElementById('btnFetchModel-' + channel.toLowerCase()) : document.getElementById('btnRefreshAllModels');
  if (btn) btn.disabled = true;
  try {
    const url = channel ? `/api/workers/models/refresh?channel=${encodeURIComponent(channel)}` : '/api/workers/models/refresh';
    const data = await api(url, { method: 'POST', body: JSON.stringify(channel ? { channel } : {}) });
    curWorkerOverview = data;
    if (data.policy) syncDraftWorkerPolicy(data.policy);
    renderWorkers();
    const errs = Object.entries(data.refreshErrors || {});
    toast(errs.length ? `${t('modelsRefreshPartial')}${errs.map(([k, v]) => `${k}: ${v}`).join('; ')}` : t('modelsRefreshed'), errs.length > 0);
  } catch (e) {
    toast(e.message, true);
  } finally {
    if (btn) btn.disabled = false;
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
  } catch (e) {
    toast(e.message, true);
  }
}

// ==================== VIEW 4: Strategy (Hairline Data Grid) ====================
async function loadStrategy() {
  try {
    curStrategy = await api('/api/strategy');
    renderStrategyTable();
  } catch (e) {
    toast(e.message, true);
  }
}

function renderStrategyTable() {
  const q = (document.getElementById('stratSearch')?.value || '').trim().toLowerCase();
  const all = curStrategy.items || [];
  const items = q
    ? all.filter(it => [it.key, it.processName, it.windowClass, it.controlType].some(s => String(s || '').toLowerCase().includes(q)))
    : all;
  const pinnedCount = all.filter(it => !!it.lockedMethod).length;
  const methods = curStrategy.knownMethods || ['uia_invoke', 'uia_value', 'bg_message', 'physical_click', 'ocr_fallback'];

  const cnt = document.getElementById('stratCount');
  if (cnt) cnt.textContent = `${items.length}/${all.length}`;
  const sp = document.getElementById('stratSummaryProfiles');
  if (sp) sp.textContent = `${items.length}/${all.length} ${t('profilesUnit')}`;
  const spn = document.getElementById('stratSummaryPinned');
  if (spn) spn.textContent = `${pinnedCount} ${t('pinnedUnit')}`;

  const wrap = document.getElementById('stratRows');
  if (!wrap) return;
  if (!items.length) {
    wrap.innerHTML = `<div class="empty-state">${esc(t('noMatchingStrategy'))}</div>`;
    return;
  }
  const arrow = `<span class="method-arrow">${svgIcon('chevronRight', 16)}</span>`;
  wrap.innerHTML = items.map(it => {
    const demoted = new Set((it.demotedMethods || []).map(x => x.toLowerCase()));
    const chain = (it.rankedMethods || []).map(m => {
      const locked = it.lockedMethod && it.lockedMethod.toLowerCase() === m.toLowerCase();
      const dem = demoted.has(m.toLowerCase());
      return `<span class="method-pill ${locked ? 'is-locked' : (dem ? 'is-demoted' : '')}">${locked ? svgIcon('lock', 16) : ''}${esc(m)}</span>`;
    }).join(arrow);
    const statsRows = Object.entries(it.methods || {}).map(([m, s]) => {
      const rate = Math.round(Number(s.emaSuccessRate ?? 0) * 100);
      const cls = rate >= 80 ? 'ok' : (rate >= 40 ? 'warn' : 'bad');
      return `<div class="ema-row"><span>${esc(m)}</span><span class="ema-rate ${cls}">${s.successes}/${s.failures} (${rate}%)</span></div>`;
    }).join('');
    const opts = [`<option value="" ${!it.lockedMethod ? 'selected' : ''}>${esc(t('lblAutoMethod'))}</option>`]
      .concat(methods.map(m => `<option value="${esc(m)}" ${it.lockedMethod && it.lockedMethod.toLowerCase() === m.toLowerCase() ? 'selected' : ''}>${esc(m)}</option>`))
      .join('');
    return `<div class="hairline-row strat-cols" role="row">
      <div>
        <div class="strat-target-main">${esc(it.processName || '*')} · ${esc(it.windowClass || '*')}</div>
        <div class="strat-target-sub">${it.controlType ? `${esc(t('lblControlPrefix'))}${esc(it.controlType)}` : esc(t('lblWindowLevel'))} · hold ${esc(it.recommendedHoldMs ?? 35)}ms</div>
      </div>
      <div class="method-chain">${chain || '-'}</div>
      <div class="ema-cell">${statsRows || '-'}</div>
      <div><select class="compact-select" style="width:100%" onchange="pinStrategy('${esc(it.key)}', this.value)" aria-label="${esc(t('thPin'))}">${opts}</select></div>
      <div class="align-right"><button type="button" class="btn ghost icon-btn small" onclick="resetStrategyEntry('${esc(it.key)}')" aria-label="${esc(t('btnReset'))}" title="${esc(t('btnReset'))}">${svgIcon('reset', 16)}</button></div>
    </div>`;
  }).join('');
}

async function pinStrategy(key, method) {
  try {
    await api('/api/strategy/pin', { method: 'POST', body: JSON.stringify({ key, lockedMethod: method || null }) });
    toast(method ? `${key} -> ${method}` : `${key} unpinned`);
    await loadStrategy();
  } catch (e) {
    toast(e.message, true);
  }
}

async function resetStrategyEntry(key) {
  try {
    await api('/api/strategy/reset', { method: 'POST', body: JSON.stringify({ key }) });
    toast(`Reset ${key}`);
    await loadStrategy();
  } catch (e) {
    toast(e.message, true);
  }
}

async function resetAllStrategy() {
  if (!await uiConfirm(t('confirmResetStrategy'))) return;
  try {
    await api('/api/strategy/reset', { method: 'POST', body: JSON.stringify({ all: true }) });
    toast('StrategyCache cleared');
    await loadStrategy();
  } catch (e) {
    toast(e.message, true);
  }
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
    toast('strategy-cache.json');
  } catch (e) {
    toast(e.message, true);
  }
}

function toggleImportBox() { document.getElementById('stratImportBox')?.classList.toggle('hide'); }

async function importStrategy() {
  const raw = (document.getElementById('stratImportText')?.value || '').trim();
  const replace = !!document.getElementById('stratImportReplace')?.checked;
  if (!raw) return;
  try {
    const res = await api('/api/strategy/import', { method: 'POST', body: JSON.stringify({ json: raw, replace }) });
    toast(`Imported ${res.imported} (${res.total} total)`);
    toggleImportBox();
    await loadStrategy();
  } catch (e) {
    toast(e.message, true);
  }
}

// ==================== VIEW 5: Logs (Live-Tail Dark Terminal) ====================
let curLogsData = null;
let logsSearchTimer = null;
let logsAutoTimer = null;

function setLogsSource(source) {
  curLogsSource = source;
  const sel = document.getElementById('logsSource');
  if (sel) sel.value = source;
  const btnA = document.getElementById('logsBtnAudit');
  const btnG = document.getElementById('logsBtnGateway');
  btnA?.classList.toggle('active', source === 'audit');
  btnA?.setAttribute('aria-selected', source === 'audit' ? 'true' : 'false');
  btnG?.classList.toggle('active', source === 'gateway');
  btnG?.setAttribute('aria-selected', source === 'gateway' ? 'true' : 'false');
  expandedLogKeys.clear();
  loadLogs();
}

function scheduleLogsSearch() {
  clearTimeout(logsSearchTimer);
  logsSearchTimer = setTimeout(() => loadLogs(), 220);
}

async function loadLogs() {
  const source = document.getElementById('logsSource')?.value || curLogsSource || 'audit';
  const limit = document.getElementById('logsLimit')?.value || '100';
  const q = (document.getElementById('logsQuery')?.value || '').trim();
  const errEl = document.getElementById('logsError');
  errEl?.classList.add('hide');
  const url = `/api/logs?source=${encodeURIComponent(source)}&limit=${encodeURIComponent(limit)}${q ? '&q=' + encodeURIComponent(q) : ''}`;
  try {
    curLogsData = await api(url);
    renderLogs(curLogsData);
  } catch (e) {
    if (errEl) {
      errEl.textContent = t('logsLoadFailed') + (e?.message || e);
      errEl.classList.remove('hide');
    }
  }
}

function toggleLogRow(key) {
  if (expandedLogKeys.has(key)) expandedLogKeys.delete(key);
  else expandedLogKeys.add(key);
  if (curLogsData) renderLogs(curLogsData);
}

function classifyLogLine(line) {
  const s = String(line || '');
  const tsMatch = s.match(/\[(\d{4}-\d{2}-\d{2}T[^\]]+)\]/);
  const lvlMatch = s.match(/\[(INF|WRN|ERR|DBG)\]/i);
  const ts = tsMatch ? tsMatch[1].replace('T', ' ').slice(0, 19) : '-';
  const lvl = lvlMatch ? lvlMatch[1].toUpperCase() : 'LOG';
  const sev = lvl === 'ERR' ? 'sev-err' : (lvl === 'WRN' ? 'sev-warn' : 'sev-ok');
  const body = s.replace(/^\[[^\]]+\]\s*\[[^\]]+\]\s*/, '');
  return { ts, lvl, sev, body };
}

function renderLogs(data) {
  const stream = document.getElementById('logsStream');
  const cnt = document.getElementById('logsCount');
  if (cnt) cnt.textContent = String(data?.count ?? 0);
  if (!stream) return;

  if ((data?.source || 'audit') === 'gateway') {
    const lines = Array.isArray(data?.lines) ? data.lines : [];
    if (!lines.length) {
      stream.innerHTML = `<div class="empty-state">${esc(t('noLogs'))}</div>`;
      return;
    }
    stream.innerHTML = lines.map((line, idx) => {
      const key = `gw-${idx}`;
      const info = classifyLogLine(line);
      const isOpen = expandedLogKeys.has(key);
      const stCls = info.lvl === 'ERR' ? 'err' : (info.lvl === 'WRN' ? 'warn' : 'ok');
      return `<div class="log-line-wrap">
        <button type="button" class="log-line is-raw ${info.sev}" onclick="toggleLogRow('${key}')">
          <span class="log-ts">${esc(info.ts)}</span>
          <span class="log-status ${stCls}">${esc(info.lvl)}</span>
          <span class="log-origin">${esc(info.body)}</span>
        </button>
        ${isOpen ? `<div class="log-inspector">
          <div class="log-inspector-head"><span>${esc(t('logDetailTitle'))}</span><button type="button" class="btn ghost small" onclick="copyText('${esc(line).replace(/'/g, "\\'")}', this)">${esc(t('btnCopySnippet'))}</button></div>
          <pre class="log-inspector-pre">${esc(line)}</pre>
        </div>` : ''}
      </div>`;
    }).join('');
    return;
  }

  const items = Array.isArray(data?.items) ? data.items : [];
  if (!items.length) {
    stream.innerHTML = `<div class="empty-state">${esc(t('noLogs'))}</div>`;
    return;
  }
  stream.innerHTML = items.map((it, idx) => {
    const key = `au-${idx}`;
    const ts = String(it.ts || '').replace('T', ' ').slice(0, 19);
    const sev = it.ok === true ? 'sev-ok' : (it.ok === false ? 'sev-err' : 'sev-info');
    const stCls = it.ok === true ? 'ok' : (it.ok === false ? 'err' : 'warn');
    const stTxt = it.ok === true ? t('statusOk') : (it.ok === false ? t('statusErr') : (it.phase || '-'));
    const isOpen = expandedLogKeys.has(key);
    const rawJson = JSON.stringify(it, null, 2);
    return `<div class="log-line-wrap">
      <button type="button" class="log-line ${sev}" onclick="toggleLogRow('${key}')">
        <span class="log-ts">${esc(ts)}</span>
        <span class="log-tool">${esc(it.tool || it.event || '-')}</span>
        <span class="mono-pill">${esc(it.tier || '-')}</span>
        <span class="log-dur">${it.elapsedMs != null ? `${esc(it.elapsedMs)}ms` : '-'}</span>
        <span class="log-status ${stCls}">${esc(stTxt)}</span>
        <span class="log-origin">${esc(it.error || it.origin || '-')}</span>
      </button>
      ${isOpen ? `<div class="log-inspector">
        <div class="log-inspector-head"><span>${esc(t('logDetailTitle'))}</span></div>
        <pre class="log-inspector-pre">${esc(rawJson)}</pre>
      </div>` : ''}
    </div>`;
  }).join('');
}

document.addEventListener('change', (ev) => {
  if (ev.target?.id === 'logsAutoRefresh') {
    clearInterval(logsAutoTimer);
    logsAutoTimer = null;
    if (ev.target.checked) logsAutoTimer = setInterval(() => { if (curTab === 'logs') loadLogs(); }, 3000);
  }
});

// ==================== VIEW 6: Jobs & Processes ====================
let curJobsSub = 'jobs';
let curJobsList = [];
let curProcsList = [];
let selectedJobId = null;
let selectedJobStatus = '';
let curJobsFilter = 'all';
let procsSearchTimer = null;
let jobFastPollInFlight = false;

function isAgentJob(j) {
  return String(j?.label || '').toLowerCase().startsWith('worker:');
}

function setJobsFilter(mode) {
  curJobsFilter = mode;
  ['all', 'agent', 'running'].forEach(m => {
    const id = 'jobFilterBtn' + m[0].toUpperCase() + m.slice(1);
    const btn = document.getElementById(id);
    if (!btn) return;
    btn.classList.toggle('active', m === mode);
    btn.setAttribute('aria-selected', m === mode ? 'true' : 'false');
  });
  renderJobs();
}

function getActiveJobOutputEl() {
  return document.getElementById(curJobOutputTab === 'stderr' ? 'jobStderr' : 'jobStdout');
}

function isNearBottom(el) {
  if (!el) return true;
  return (el.scrollHeight - el.scrollTop - el.clientHeight) <= 44;
}

function updateJobJumpBtn() {
  const btn = document.getElementById('jobJumpBottomBtn');
  if (!btn) return;
  const el = getActiveJobOutputEl();
  const show = !!el && (el.scrollHeight > el.clientHeight + 48) && !isNearBottom(el);
  btn.classList.toggle('hide', !show);
}

function jumpJobOutputBottom() {
  const el = getActiveJobOutputEl();
  if (el) el.scrollTop = el.scrollHeight;
  updateJobJumpBtn();
}

function scrollJobOutputsToBottom() {
  ['jobStdout', 'jobStderr'].forEach(id => {
    const el = document.getElementById(id);
    if (el) el.scrollTop = el.scrollHeight;
  });
  updateJobJumpBtn();
}

function formatJobStreamText(raw) {
  if (!raw) return '';
  const lines = String(raw).split(/\r?\n/);
  const out = [];
  for (const line of lines) {
    const trimmed = line.trim();
    if (trimmed.startsWith('{') && trimmed.endsWith('}')) {
      try {
        const obj = JSON.parse(trimmed);
        const type = obj.type || obj.event || '';
        const body = obj.text || obj.delta || obj.content || obj.message || obj.part?.text || obj.part?.delta || '';
        if (type && body) {
          out.push(`[${type}] ${typeof body === 'string' ? body : JSON.stringify(body)}`);
          continue;
        }
      } catch {}
    }
    out.push(line);
  }
  return out.join('\n');
}

function updateJobLiveBadge() {
  const liveEl = document.getElementById('jobLiveBadge');
  if (!liveEl) return;
  const isLive = curTab === 'jobs'
    && curJobsSub === 'jobs'
    && !!document.getElementById('jobsAutoRefresh')?.checked
    && !!selectedJobId
    && selectedJobStatus === 'running';
  liveEl.classList.toggle('hide', !isLive);
}

function switchJobsSub(sub) {
  curJobsSub = sub;
  document.getElementById('jobsSubBtnJobs')?.classList.toggle('active', sub === 'jobs');
  document.getElementById('jobsSubBtnJobs')?.setAttribute('aria-selected', sub === 'jobs' ? 'true' : 'false');
  document.getElementById('jobsSubBtnProcs')?.classList.toggle('active', sub === 'procs');
  document.getElementById('jobsSubBtnProcs')?.setAttribute('aria-selected', sub === 'procs' ? 'true' : 'false');
  document.getElementById('jobsSubRunningPane')?.classList.toggle('hide', sub !== 'jobs');
  document.getElementById('jobsSubProcsPane')?.classList.toggle('hide', sub !== 'procs');
  document.getElementById('procsFilterBar')?.classList.toggle('hide', sub !== 'procs');
  updateJobLiveBadge();
  if (sub === 'jobs') loadJobs();
  else loadSpawnedProcs();
}

function setJobOutputTab(tab) {
  curJobOutputTab = tab;
  document.getElementById('jobOutBtnStdout')?.classList.toggle('active', tab === 'stdout');
  document.getElementById('jobOutBtnStderr')?.classList.toggle('active', tab === 'stderr');
  document.getElementById('jobStdout')?.classList.toggle('hide', tab !== 'stdout');
  document.getElementById('jobStderr')?.classList.toggle('hide', tab !== 'stderr');
  updateJobJumpBtn();
}

function refreshJobsPane() {
  loadJobs();
  loadSpawnedProcs();
}

function scheduleProcsSearch() {
  clearTimeout(procsSearchTimer);
  procsSearchTimer = setTimeout(() => loadSpawnedProcs(), 220);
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
  if (s === 'failed' || s === 'killed') return 'bad';
  return '';
}

async function loadJobs() {
  const errEl = document.getElementById('jobsError');
  try {
    const res = await fetch('/api/jobs', { credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const data = await res.json();
    curJobsList = Array.isArray(data?.jobs) ? data.jobs : [];
    errEl?.classList.add('hide');
    if (!selectedJobId && curJobsList.length) {
      const runningFirst = curJobsList.find(j => String(j.status || '').toLowerCase() === 'running');
      selectedJobId = (runningFirst || curJobsList[0]).jobId;
    }
    renderJobs();
    if (selectedJobId && curTab === 'jobs' && curJobsSub === 'jobs') {
      await loadJobDetail(selectedJobId, false);
    }
  } catch (e) {
    if (errEl) {
      errEl.textContent = t('jobsLoadFailed') + e.message;
      errEl.classList.remove('hide');
    }
  }
}

function renderJobs() {
  const running = curJobsList.filter(j => String(j.status || '').toLowerCase() === 'running').length;
  const badge = document.getElementById('jobsCountBadge');
  if (badge) {
    badge.textContent = String(running);
    badge.className = 'count-pill ' + (running > 0 ? 'warn' : '');
  }
  const navBadge = document.getElementById('tabJobsBadge');
  if (navBadge) {
    navBadge.textContent = String(running);
    navBadge.className = running > 0 ? 'count-pill warn' : 'count-pill hide';
  }
  const listEl = document.getElementById('jobsList');
  if (!listEl) return;
  const filtered = curJobsList.filter(j => {
    if (curJobsFilter === 'agent') return isAgentJob(j);
    if (curJobsFilter === 'running') return String(j.status || '').toLowerCase() === 'running';
    return true;
  });
  if (!filtered.length) {
    listEl.innerHTML = `<div class="empty-state">${esc(t('noJobs'))}</div>`;
    return;
  }
  listEl.innerHTML = filtered.map(j => {
    const st = String(j.status || '').toLowerCase();
    const cls = jobStatusClass(st);
    const started = j.startedAt ? String(j.startedAt).replace('T', ' ').slice(11, 19) : '-';
    const active = selectedJobId === j.jobId;
    const agent = isAgentJob(j);
    return `<div class="job-row ${active ? 'active' : ''}" onclick="loadJobDetail('${esc(j.jobId)}', true)">
      <div class="job-row-main">
        <div class="job-row-top">
          <span class="status-dot ${cls}" aria-hidden="true"></span>
          <span class="job-id">${esc(j.jobId)}</span>
          ${agent ? `<span class="mono-pill ok">AGENT</span>` : ''}
          <span class="status-pill ${cls}">${esc(jobStatusText(st))}</span>
        </div>
        <div class="job-cmd" title="${esc(j.label || '')}">${esc(j.label || '-')}</div>
        <div class="job-meta">
          <span>${esc(j.cwd || '-')}</span>
          <span>${esc(started)}</span>
        </div>
      </div>
      ${st === 'running' ? `<button type="button" class="btn danger small" onclick="event.stopPropagation();killJob('${esc(j.jobId)}')">${esc(t('btnKill'))}</button>` : ''}
    </div>`;
  }).join('');
}

async function loadJobDetail(jobId, reRenderList = true) {
  const switchedJob = selectedJobId !== jobId;
  selectedJobId = jobId;
  if (reRenderList) renderJobs();
  try {
    const res = await fetch('/api/jobs/' + encodeURIComponent(jobId) + '?tailLines=500', { credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const d = await res.json();
    const prevStatus = selectedJobStatus;
    const st = String(d.status || '').toLowerCase();
    selectedJobStatus = st;
    document.getElementById('jobDetailTitle').textContent = d.jobId || jobId;
    const sb = document.getElementById('jobDetailStatus');
    if (sb) {
      sb.textContent = jobStatusText(st);
      sb.className = 'status-pill ' + jobStatusClass(st);
    }
    const meta = document.getElementById('jobDetailMeta');
    const elapsed = typeof d.elapsedMs === 'number' ? `  ·  ${(d.elapsedMs / 1000).toFixed(1)}s` : '';
    if (meta) meta.textContent = `${d.label || ''}  ·  ${d.cwd || ''}${elapsed}`;
    const outText = formatJobStreamText(d.stdoutTail) || t('noOutput');
    const errText = formatJobStreamText(d.stderrTail) || t('noOutput');
    const outEl = document.getElementById('jobStdout');
    const errEl = document.getElementById('jobStderr');
    const outSticky = switchedJob || isNearBottom(outEl);
    const errSticky = switchedJob || isNearBottom(errEl);
    if (outEl && outEl.textContent !== outText) {
      outEl.textContent = outText;
      if (outSticky) outEl.scrollTop = outEl.scrollHeight;
    }
    if (errEl && errEl.textContent !== errText) {
      errEl.textContent = errText;
      if (errSticky) errEl.scrollTop = errEl.scrollHeight;
    }
    updateJobJumpBtn();
    document.getElementById('jobKillHeaderBtn')?.classList.toggle('hide', st !== 'running');
    updateJobLiveBadge();
    if (prevStatus === 'running' && st !== 'running') {
      loadJobs();
    }
  } catch (e) {
    const errEl = document.getElementById('jobsError');
    if (errEl) {
      errEl.textContent = t('jobsLoadFailed') + e.message;
      errEl.classList.remove('hide');
    }
  }
}

async function killSelectedJob() {
  if (selectedJobId) await killJob(selectedJobId);
}

async function killJob(jobId) {
  if (!await uiConfirm(t('jobKillConfirm'))) return;
  try {
    const res = await fetch('/api/jobs/' + encodeURIComponent(jobId) + '/kill', { method: 'POST', credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    await loadJobs();
  } catch (e) {
    const errEl = document.getElementById('jobsError');
    if (errEl) {
      errEl.textContent = t('jobsLoadFailed') + e.message;
      errEl.classList.remove('hide');
    }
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
    errEl?.classList.add('hide');
    renderSpawnedProcs();
  } catch (e) {
    if (errEl) {
      errEl.textContent = t('procsLoadFailed') + e.message;
      errEl.classList.remove('hide');
    }
  }
}

function renderSpawnedProcs() {
  const badge = document.getElementById('procsCountBadge');
  if (badge) badge.textContent = String(curProcsList.length);
  const body = document.getElementById('procsBody');
  if (!body) return;
  if (!curProcsList.length) {
    body.innerHTML = `<div class="empty-state">${esc(t('noProcs'))}</div>`;
    return;
  }
  body.innerHTML = curProcsList.map(p => {
    const started = p.startedAt ? String(p.startedAt).replace('T', ' ').slice(0, 19) : '-';
    return `<div class="hairline-row procs-cols" role="row">
      <span class="mono">${esc(p.pid)}</span>
      <span class="mono" style="color:var(--text-primary)">${esc(p.name || '-')}</span>
      <span class="muted">${esc(p.windowTitle || '-')}</span>
      <span class="mono align-right">${esc(p.memoryMb)} MB</span>
      <span class="mono muted">${esc(started)}</span>
      <div class="align-right"><button type="button" class="btn danger small" onclick="killSpawnedProc(${Number(p.pid)})">${esc(t('btnEndProc'))}</button></div>
    </div>`;
  }).join('');
}

async function killSpawnedProc(pid) {
  if (!await uiConfirm(t('procKillConfirm'))) return;
  try {
    const res = await fetch('/api/processes/' + pid + '/kill', { method: 'POST', credentials: 'same-origin' });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    await loadSpawnedProcs();
  } catch (e) {
    const errEl = document.getElementById('procsError');
    if (errEl) {
      errEl.textContent = t('procsLoadFailed') + e.message;
      errEl.classList.remove('hide');
    }
  }
}

// ==================== VIEW 7: Settings ====================
function renderEnv() {
  if (!curEnv) return;
  const sum = document.getElementById('envSummary');
  if (sum) sum.textContent = curEnv.compactSummary || '';

  const activeSh = curSettings?.defaultShell || 'bash';
  const shEl = document.getElementById('shellRadios');
  if (shEl) {
    shEl.innerHTML = (curEnv.shells || []).map(s =>
      `<label class="chip-check ${s.name === activeSh ? 'is-active' : ''} ${!s.available ? 'is-disabled' : ''}">
        <input type="radio" name="defShell" value="${esc(s.name)}" ${s.name === activeSh ? 'checked' : ''} ${!s.available ? 'disabled' : ''} onchange="quickPatch({defaultShell:'${esc(s.name)}'})" />
        <span class="mono">${esc(s.name)}</span>
      </label>`
    ).join('');
  }

  const activeRt = curSettings?.preferredScriptRuntime || 'python';
  const rtEl = document.getElementById('runtimeRadios');
  if (rtEl) {
    rtEl.innerHTML = (curEnv.scriptRuntimes || []).map(r =>
      `<label class="chip-check ${r.name === activeRt ? 'is-active' : ''} ${!r.available ? 'is-disabled' : ''}">
        <input type="radio" name="defRt" value="${esc(r.name)}" ${r.name === activeRt ? 'checked' : ''} ${!r.available ? 'disabled' : ''} onchange="quickPatch({preferredScriptRuntime:'${esc(r.name)}'})" />
        <span class="mono">${esc(r.name)}</span>
      </label>`
    ).join('');
  }

  const poolsEl = document.getElementById('workerPools');
  if (poolsEl) {
    const pools = curEnv.availableWorkerPools || [];
    poolsEl.innerHTML = pools.length
      ? pools.map(p => `<span class="mono-pill ok">${esc(p)}</span>`).join('')
      : `<span class="muted">${esc(t('noneText'))}</span>`;
  }

  const cliGrid = document.getElementById('cliPillGrid');
  if (cliGrid) {
    cliGrid.innerHTML = (curEnv.clis || []).map(c =>
      `<div class="probe-pill">
        <div class="probe-pill-left"><span class="status-dot ${c.available ? 'ok' : 'bad'}" aria-hidden="true"></span><span class="probe-pill-name">${esc(c.name)}</span></div>
        <span class="probe-pill-meta">${esc(c.available ? (c.version || t('statusReady')) : t('statusMissing'))}</span>
      </div>`
    ).join('');
  }

  const toolsGrid = document.getElementById('toolsPillGrid');
  if (toolsGrid) {
    toolsGrid.innerHTML = (curEnv.tools || []).map(tl =>
      `<div class="probe-pill" title="${esc(tl.available ? (tl.version || '') : (tl.impactWhenMissing || ''))}">
        <div class="probe-pill-left"><span class="status-dot ${tl.available ? 'ok' : 'warn'}" aria-hidden="true"></span><span class="probe-pill-name">${esc(tl.name)}</span></div>
        <span class="probe-pill-meta">${esc(tl.available ? (tl.version || t('statusAvailable')) : t('statusMissing'))}</span>
      </div>`
    ).join('');
  }
}

async function refreshEnv() {
  try {
    curEnv = await api('/api/env/refresh', { method: 'POST' });
    renderEnv();
    toast('Environment re-probed');
  } catch (e) {
    toast(e.message, true);
  }
}

function cloneChannel(ch) {
  return {
    id: ch.id || '',
    name: ch.name || '',
    type: (ch.type || 'toast').toLowerCase(),
    enabled: ch.enabled !== false,
    route: ch.route || '',
    toolName: ch.toolName || '',
    argsTemplate: ch.argsTemplate || '',
    url: ch.url || '',
    method: (ch.method || 'POST').toUpperCase() === 'PUT' ? 'PUT' : 'POST',
    authHeaderName: ch.authHeaderName || '',
    authEnv: ch.authEnv || '',
    authPrefix: ch.authPrefix || '',
    headersText: ch.headers && Object.keys(ch.headers).length ? JSON.stringify(ch.headers, null, 2) : '',
    bodyTemplate: ch.bodyTemplate || ''
  };
}

function renderNotifyChannels() {
  const wrap = document.getElementById('notifyChannels');
  if (!wrap) return;
  if (!draftChannels.length) {
    wrap.innerHTML = `<div class="empty-state">${esc(t('noChannels'))}</div>`;
    return;
  }
  wrap.innerHTML = draftChannels.map((ch, idx) => {
    let extra = '';
    if (ch.type === 'toast') {
      extra = `<div class="field-hint">${esc(t('toastHint'))}</div>`;
    } else if (ch.type === 'mcp') {
      extra = `<div class="channel-fields">
        <div class="field"><label>${esc(t('lblUpstreamRoute'))}</label><input type="text" class="mono-input" value="${esc(ch.route)}" oninput="draftChannels[${idx}].route=this.value" /></div>
        <div class="field span-2"><label>${esc(t('lblToolName'))}</label><input type="text" class="mono-input" value="${esc(ch.toolName)}" oninput="draftChannels[${idx}].toolName=this.value" /></div>
        <div class="field span-3"><label>${esc(t('lblArgsTemplate'))}</label><textarea class="mono-textarea" oninput="draftChannels[${idx}].argsTemplate=this.value">${esc(ch.argsTemplate)}</textarea></div>
      </div>`;
    } else {
      extra = `<div class="channel-fields">
        <div class="field span-2"><label>URL</label><input type="text" class="mono-input" value="${esc(ch.url)}" oninput="draftChannels[${idx}].url=this.value" /></div>
        <div class="field"><label>${esc(t('lblMethod'))}</label><select onchange="draftChannels[${idx}].method=this.value"><option value="POST" ${ch.method === 'POST' ? 'selected' : ''}>POST</option><option value="PUT" ${ch.method === 'PUT' ? 'selected' : ''}>PUT</option></select></div>
        <div class="field"><label>${esc(t('lblAuthHeader'))}</label><input type="text" class="mono-input" value="${esc(ch.authHeaderName)}" oninput="draftChannels[${idx}].authHeaderName=this.value" /></div>
        <div class="field"><label>${esc(t('lblAuthEnv'))}</label><input type="text" class="mono-input" value="${esc(ch.authEnv)}" oninput="draftChannels[${idx}].authEnv=this.value" /></div>
        <div class="field"><label>${esc(t('lblAuthPrefix'))}</label><input type="text" class="mono-input" value="${esc(ch.authPrefix)}" oninput="draftChannels[${idx}].authPrefix=this.value" /></div>
        <div class="field span-3"><label>${esc(t('lblBodyTemplate'))}</label><textarea class="mono-textarea" oninput="draftChannels[${idx}].bodyTemplate=this.value">${esc(ch.bodyTemplate)}</textarea></div>
      </div>`;
    }
    return `<div class="channel-card">
      <div class="channel-head">
        <label class="switch-ctl"><input type="checkbox" ${ch.enabled ? 'checked' : ''} onchange="draftChannels[${idx}].enabled=this.checked" aria-label="${esc(t('statusEnabled'))}" /><span class="switch-track"></span></label>
        <input type="text" class="mono-input" value="${esc(ch.id)}" oninput="draftChannels[${idx}].id=this.value" aria-label="Channel ID" />
        <input type="text" value="${esc(ch.name)}" oninput="draftChannels[${idx}].name=this.value" aria-label="Name" />
        <select onchange="draftChannels[${idx}].type=this.value;renderNotifyChannels()" aria-label="Channel Type">
          <option value="toast" ${ch.type === 'toast' ? 'selected' : ''}>toast</option>
          <option value="mcp" ${ch.type === 'mcp' ? 'selected' : ''}>mcp</option>
          <option value="webhook" ${ch.type === 'webhook' ? 'selected' : ''}>webhook</option>
          <option value="http" ${ch.type === 'http' ? 'selected' : ''}>http</option>
        </select>
        <button type="button" class="btn small" onclick="testChannel(${idx})">${esc(t('btnTest'))}</button>
        <button type="button" class="btn danger icon-btn small" onclick="draftChannels.splice(${idx},1);renderNotifyChannels()" aria-label="${esc(t('btnDelete'))}">${svgIcon('trash', 16)}</button>
      </div>
      ${extra}
    </div>`;
  }).join('');
}

function addNotifyChannel() {
  draftChannels.push(cloneChannel({ id: `webhook-${draftChannels.length + 1}`, name: `Channel ${draftChannels.length + 1}`, type: 'webhook', enabled: true }));
  renderNotifyChannels();
}

function syncEventChipClasses() {
  ['evtJobCompleted', 'evtJobFailed'].forEach(id => {
    const el = document.getElementById(id);
    if (el?.parentElement) el.parentElement.classList.toggle('is-active', !!el.checked);
  });
}

document.addEventListener('change', (ev) => {
  if (ev.target?.id === 'evtJobCompleted' || ev.target?.id === 'evtJobFailed') syncEventChipClasses();
});

function collectNotifications() {
  const events = [];
  if (document.getElementById('evtJobCompleted')?.checked) events.push('job_completed');
  if (document.getElementById('evtJobFailed')?.checked) events.push('job_failed');
  return {
    enabled: !!document.getElementById('optNotifyEnabled')?.checked,
    minElapsedSec: Number(document.getElementById('optNotifyMinSec')?.value || 0),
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
        ? `当前环境不支持 Web Push（需 HTTPS 或 localhost），服务端已有 ${total} 台订阅设备`
        : `Web Push unavailable (requires HTTPS or localhost). Server has ${total} device(s).`;
      if (btnSub) btnSub.disabled = true;
      btnUnsub?.classList.add('hide');
      return;
    }
    if (btnSub) btnSub.disabled = false;
    const reg = await navigator.serviceWorker.getRegistration('/');
    const sub = reg ? await reg.pushManager.getSubscription() : null;
    if (sub) {
      stEl.textContent = zh ? `当前浏览器已订阅推送（共 ${total} 台设备）` : `Subscribed in this browser (${total} total)`;
      btnSub?.classList.add('hide');
      btnUnsub?.classList.remove('hide');
    } else {
      stEl.textContent = zh ? `当前浏览器未开启（服务端已有 ${total} 台设备）` : `Not subscribed (${total} device(s) on server)`;
      btnSub?.classList.remove('hide');
      btnUnsub?.classList.add('hide');
    }
  } catch (e) {
    stEl.textContent = e.message;
  }
}

async function subscribeWebPush() {
  const zh = curLang === 'zh';
  try {
    const perm = await Notification.requestPermission();
    if (perm !== 'granted') {
      toast(zh ? '未授予通知权限' : 'Permission denied', true);
      return;
    }
    if (!wpVapidKey) wpVapidKey = (await api('/api/webpush/status')).vapidPublicKey || '';
    const reg = await navigator.serviceWorker.register('/ui/sw.js', { scope: '/' });
    await navigator.serviceWorker.ready;
    const existing = await reg.pushManager.getSubscription();
    const sub = existing || await reg.pushManager.subscribe({
      userVisibleOnly: true,
      applicationServerKey: urlBase64ToUint8Array(wpVapidKey)
    });
    const subJson = sub.toJSON();
    await api('/api/webpush/subscribe', { method: 'POST', body: JSON.stringify({ endpoint: subJson.endpoint, keys: subJson.keys }) });
    toast(zh ? '浏览器推送已开启' : 'Push enabled');
    await refreshWebPushStatus();
  } catch (e) {
    toast(e.message, true);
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
    toast(zh ? '已取消订阅' : 'Unsubscribed');
    await refreshWebPushStatus();
  } catch (e) {
    toast(e.message, true);
  }
}

async function testWebPush() {
  try {
    const data = await api('/api/webpush/test', { method: 'POST', body: '{}' });
    toast(`WebPush sent=${data.sent}, failed=${data.failed}`);
    await refreshWebPushStatus();
  } catch (e) {
    toast(e.message, true);
  }
}

async function sendTestNotifyAll() {
  try {
    const res = await fetch('/api/notify', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ title: 'ComputerMcp Test', text: 'Connectivity test from /ui', event: 'manual' })
    });
    const data = await res.json();
    toast(`dispatched=${data.dispatched ?? 0}`, !data.ok);
  } catch (e) {
    toast(e.message, true);
  }
}

async function testChannel(idx) {
  const ch = draftChannels[idx];
  if (!ch?.id) return;
  try {
    const res = await fetch('/api/notify', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ title: 'ComputerMcp Test', text: `Channel ${ch.id}`, channelId: ch.id, event: 'manual' })
    });
    const data = await res.json();
    toast(data.ok ? `${ch.id} OK` : `${ch.id} failed`, !data.ok);
  } catch (e) {
    toast(e.message, true);
  }
}

function renderSettings() {
  if (!curSettings) return;
  document.getElementById('optHighRisk').checked = !!curSettings.highRiskConfirmEnabled;
  document.getElementById('optDoubleEsc').checked = !!curSettings.doubleEscStopEnabled;
  document.getElementById('optEdgeGlow').checked = !!curSettings.edgeGlowEnabled;
  document.getElementById('optCoachOverlay').checked = !!curSettings.coachOverlayEnabled;
  document.getElementById('optHoldMs').value = curSettings.defaultClickHoldMs ?? 35;
  document.getElementById('optScreenshotFormat').value = (curSettings.screenshotFormat || 'jpeg').toLowerCase() === 'png' ? 'png' : 'jpeg';
  document.getElementById('optScreenshotMaxWidth').value = curSettings.screenshotMaxWidth ?? 960;
  document.getElementById('optScreenshotQuality').value = curSettings.screenshotQuality ?? 75;
  document.getElementById('optRunCmdTimeout').value = curSettings.defaultRunCmdTimeoutMs ?? 15000;
  document.getElementById('optWorkerTimeout').value = curSettings.defaultWorkerTimeoutMs ?? 12000;
  document.getElementById('optWorkerBindingIdleTtl').value = curSettings.workerBindings?.idleTtlMinutes ?? 45;
  document.getElementById('optGlobalRuleFiles').value = (curSettings.globalRuleFilenames || ['GEMINI.md', 'AGENTS.md']).join(', ');
  document.getElementById('optProtectedDirs').value = (curSettings.protectedDirectories || []).join('\n');
  document.getElementById('optRequireLoginOnLoopback').checked = !!curSettings.requireLoginOnLoopback;
  document.getElementById('optTrustedWorkspaceRoots').value = (curSettings.trustedWorkspaceRoots || []).join('\n');
  document.getElementById('optEgressDlpEnabled').checked = curSettings.egressDlpEnabled !== false;
  document.getElementById('optSensitiveReadDenyPaths').value = (curSettings.sensitiveReadDenyPaths || []).join('\n');

  const notif = curSettings.notifications || {};
  document.getElementById('optNotifyEnabled').checked = notif.enabled !== false;
  document.getElementById('optNotifyMinSec').value = notif.minElapsedSec ?? 20;
  const evts = (notif.events || []).map(x => String(x).toLowerCase());
  document.getElementById('evtJobCompleted').checked = evts.includes('job_completed');
  document.getElementById('evtJobFailed').checked = evts.includes('job_failed');
  syncEventChipClasses();
  draftChannels = (notif.channels || []).map(cloneChannel);
  renderNotifyChannels();
  updateHeaderState();
  if (!wpStatusLoaded) {
    wpStatusLoaded = true;
    refreshWebPushStatus();
  }
}

async function quickPatch(patch) {
  try {
    curSettings = await api('/api/settings', { method: 'POST', body: JSON.stringify(patch) });
    renderSettings();
    renderEnv();
    toast(curLang === 'zh' ? '已保存并热生效' : 'Saved & applied');
  } catch (e) {
    toast(e.message, true);
  }
}

async function togglePause() {
  await quickPatch({ paused: !(curSettings?.paused) });
}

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
  } catch (e) {
    toast(e.message, true);
  }
}

async function saveNotifySettings() {
  try {
    await quickPatch({ notifications: collectNotifications() });
  } catch (e) {
    toast(e.message, true);
  }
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
  if (!currentPassword || !newPassword) return;
  try {
    await api('/api/admin/auth/password', { method: 'POST', body: JSON.stringify({ currentPassword, newPassword }) });
    document.getElementById('pwCurrent').value = '';
    document.getElementById('pwNew').value = '';
    toast(curLang === 'zh' ? '密码已更新，其他会话已失效' : 'Password updated');
    await checkAdminAuth();
  } catch (e) {
    toast(e.message, true);
  }
}

// ==================== Icon Library ====================
let curIcons = [];
let droppedIconFile = null;

function initIconDropzone() {
  const dz = document.getElementById('iconUploadForm');
  if (!dz) return;
  ['dragenter', 'dragover'].forEach(evt => dz.addEventListener(evt, e => {
    e.preventDefault();
    dz.classList.add('is-dragover');
  }));
  ['dragleave', 'drop'].forEach(evt => dz.addEventListener(evt, e => {
    e.preventDefault();
    dz.classList.remove('is-dragover');
  }));
  dz.addEventListener('drop', e => {
    const file = e.dataTransfer?.files?.[0];
    if (file) {
      droppedIconFile = file;
      const lbl = document.getElementById('iconFileLabel');
      if (lbl) lbl.textContent = `${file.name} (${Math.round(file.size / 1024)} KB)`;
      const nameEl = document.getElementById('iconUploadName');
      if (nameEl && !nameEl.value) {
        nameEl.value = file.name.replace(/\.png$/i, '').toLowerCase().replace(/[^a-z0-9_-]/g, '_').slice(0, 64);
      }
    }
  });
}

function onIconFilePicked(input) {
  const file = input?.files?.[0];
  droppedIconFile = null;
  const lbl = document.getElementById('iconFileLabel');
  if (file && lbl) lbl.textContent = `${file.name} (${Math.round(file.size / 1024)} KB)`;
}

async function loadIcons() {
  const errEl = document.getElementById('iconsError');
  errEl?.classList.add('hide');
  try {
    const res = await api('/api/icons');
    curIcons = Array.isArray(res?.items) ? res.items : [];
    renderIcons();
  } catch (e) {
    if (errEl) {
      errEl.textContent = t('iconsLoadFailed') + (e?.message || e);
      errEl.classList.remove('hide');
    }
  }
}

function renderIcons() {
  const grid = document.getElementById('iconsGrid');
  const cnt = document.getElementById('iconsCount');
  if (cnt) cnt.textContent = String(curIcons.length);
  if (!grid) return;
  if (!curIcons.length) {
    grid.innerHTML = `<div class="empty-state">${esc(t('noIcons'))}</div>`;
    return;
  }
  grid.innerHTML = curIcons.map(item => {
    const isCustom = item.source === 'custom';
    const srcLabel = isCustom ? t('sourceCustom') : t('sourceBuiltin');
    return `<div class="icon-tile">
      ${isCustom ? `<button type="button" class="icon-tile-del" onclick="deleteIcon('${esc(item.name)}')" aria-label="${esc(t('btnDelete'))}" title="${esc(t('btnDelete'))}">${svgIcon('trash', 15)}</button>` : ''}
      <div class="icon-thumb-box"><img src="${esc(item.thumbnailDataUri || '')}" alt="${esc(item.name)}" /></div>
      <div class="icon-tile-name" title="${esc(item.name)}">${esc(item.name)}</div>
      <div class="icon-tile-meta">
        <span class="mono-pill ${isCustom ? 'ok' : ''}">${esc(srcLabel)}</span>
        <span>${esc(item.width)}x${esc(item.height)}</span>
      </div>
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
  const file = droppedIconFile || fileEl?.files?.[0];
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
    droppedIconFile = null;
    if (nameEl) nameEl.value = '';
    if (fileEl) fileEl.value = '';
    const lbl = document.getElementById('iconFileLabel');
    if (lbl) lbl.textContent = t('dropzoneHint');
    await loadIcons();
  } catch (e) {
    toast(e?.message || String(e), true);
  }
}

async function deleteIcon(name) {
  if (!await uiConfirm(t('iconDeleteConfirm') + name + '?')) return;
  try {
    await api('/api/icons/' + encodeURIComponent(name), { method: 'DELETE' });
    toast(t('iconDeleted'));
    await loadIcons();
  } catch (e) {
    toast(e?.message || String(e), true);
  }
}

// ==================== Bootstrap & Polling ====================
async function refreshAll() {
  const ok = await checkAdminAuth();
  if (!ok) return;
  try {
    const [settings, env] = await Promise.all([api('/api/settings'), api('/api/env')]);
    curSettings = settings;
    curEnv = env;
    renderSettings();
    renderEnv();
    await Promise.all([
      loadOverview(),
      loadApprovals(),
      loadAuditRecent(),
      loadWorkerOverview(),
      loadGroups(),
      loadStrategy(),
      loadIcons(),
      loadJobs()
    ]);
  } catch (e) {
    toast(e.message, true);
  }
}

// ==================== Custom Confirm Modal & Custom Select ====================
let _confirmResolve = null;
function uiConfirm(message, opts = {}) {
  const modal = document.getElementById('cmcpConfirmModal');
  const titleEl = document.getElementById('cmcpModalTitle');
  const msgEl = document.getElementById('cmcpModalMsg');
  const okBtn = document.getElementById('cmcpModalOk');
  const cancelBtn = document.getElementById('cmcpModalCancel');
  if (!modal || !msgEl || !okBtn || !cancelBtn) return Promise.resolve(false);
  if (titleEl) titleEl.textContent = opts.title || t('modalConfirmTitle');
  msgEl.textContent = String(message || '');
  okBtn.textContent = opts.confirmText || t('modalConfirm');
  cancelBtn.textContent = opts.cancelText || t('modalCancel');
  okBtn.className = 'btn small ' + (opts.danger === false ? 'primary' : 'danger');
  modal.classList.remove('hide');
  return new Promise(resolve => {
    _confirmResolve = resolve;
    const finish = (val) => {
      if (!_confirmResolve) return;
      const fn = _confirmResolve;
      _confirmResolve = null;
      modal.classList.add('hide');
      document.removeEventListener('keydown', onKey);
      fn(val);
    };
    const onKey = (ev) => {
      if (ev.key === 'Escape') { ev.preventDefault(); finish(false); }
      else if (ev.key === 'Enter') { ev.preventDefault(); finish(true); }
    };
    okBtn.onclick = () => finish(true);
    cancelBtn.onclick = () => finish(false);
    modal.onclick = (ev) => { if (ev.target === modal) finish(false); };
    document.addEventListener('keydown', onKey);
    okBtn.focus();
  });
}

let _activeCSelect = null;
let _activeCMenu = null;

function closeActiveCSelect() {
  if (_activeCMenu) {
    _activeCMenu.remove();
    _activeCMenu = null;
  }
  if (_activeCSelect) {
    _activeCSelect.wrap.classList.remove('open');
    _activeCSelect.trigger.setAttribute('aria-expanded', 'false');
    _activeCSelect = null;
  }
}

function syncCustomSelectLabel(sel) {
  const wrap = sel._cselectWrap;
  if (!wrap) return;
  const lbl = wrap.querySelector('.cselect-label');
  const opt = sel.options[sel.selectedIndex];
  const txt = opt ? opt.textContent : '';
  if (lbl && lbl.textContent !== txt) lbl.textContent = txt;
}

function openCustomSelect(sel) {
  const wrap = sel._cselectWrap;
  const trigger = sel._cselectTrigger;
  if (!wrap || !trigger || sel.disabled) return;
  if (_activeCSelect && _activeCSelect.sel === sel) {
    closeActiveCSelect();
    return;
  }
  closeActiveCSelect();
  wrap.classList.add('open');
  trigger.setAttribute('aria-expanded', 'true');
  const menu = document.createElement('div');
  menu.className = 'cselect-menu' + (sel.classList.contains('mono-select') ? ' is-mono' : '');
  menu.setAttribute('role', 'listbox');
  const opts = Array.from(sel.options);
  opts.forEach((o, idx) => {
    const btn = document.createElement('button');
    btn.type = 'button';
    const isSel = idx === sel.selectedIndex;
    btn.className = 'cselect-opt' + (isSel ? ' is-selected' : '');
    btn.setAttribute('role', 'option');
    btn.setAttribute('aria-selected', isSel ? 'true' : 'false');
    btn.innerHTML = `<span class="cselect-opt-text">${esc(o.textContent || '')}</span>${isSel ? '<svg class="cselect-opt-check" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2"><polyline points="20 6 9 17 4 12"/></svg>' : ''}`;
    btn.onclick = (ev) => {
      ev.stopPropagation();
      const changed = sel.value !== o.value;
      sel.value = o.value;
      syncCustomSelectLabel(sel);
      closeActiveCSelect();
      if (changed || o.value === '__custom__') {
        sel.dispatchEvent(new Event('change', { bubbles: true }));
      }
      trigger.focus();
    };
    menu.appendChild(btn);
  });
  document.body.appendChild(menu);
  const rect = trigger.getBoundingClientRect();
  const menuW = Math.max(rect.width, 160);
  menu.style.width = Math.min(menuW, window.innerWidth - 16) + 'px';
  const menuH = Math.min(menu.scrollHeight + 10, 280);
  const spaceBelow = window.innerHeight - rect.bottom - 8;
  const top = (spaceBelow >= menuH || spaceBelow >= rect.top) ? (rect.bottom + 4) : Math.max(8, rect.top - menuH - 4);
  const left = Math.min(rect.left, window.innerWidth - menuW - 8);
  menu.style.top = top + 'px';
  menu.style.left = Math.max(8, left) + 'px';
  _activeCSelect = { sel, wrap, trigger };
  _activeCMenu = menu;
}

function enhanceCustomSelects(root = document) {
  const selects = root.querySelectorAll ? root.querySelectorAll('select:not(.sr-only):not(.cselect-native)') : [];
  selects.forEach(sel => {
    if (sel._cselectWrap) { syncCustomSelectLabel(sel); return; }
    const wrap = document.createElement('div');
    wrap.className = 'cselect';
    if (sel.classList.contains('compact-select') || sel.classList.contains('input-compact')) wrap.classList.add('is-compact');
    if (sel.classList.contains('mono-select')) wrap.classList.add('is-mono');
    if (sel.style.width === '100%' || sel.closest('.pipeline-step') || sel.closest('.field')) wrap.classList.add('is-full');
    const trigger = document.createElement('button');
    trigger.type = 'button';
    trigger.className = 'cselect-trigger';
    trigger.setAttribute('aria-haspopup', 'listbox');
    trigger.setAttribute('aria-expanded', 'false');
    const al = sel.getAttribute('aria-label');
    if (al) trigger.setAttribute('aria-label', al);
    trigger.innerHTML = `<span class="cselect-label"></span><svg class="cselect-caret" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><polyline points="6 9 12 15 18 9"/></svg>`;
    trigger.onclick = (ev) => { ev.stopPropagation(); openCustomSelect(sel); };
    trigger.onkeydown = (ev) => {
      if (ev.key === 'ArrowDown' || ev.key === 'Enter' || ev.key === ' ') {
        ev.preventDefault(); openCustomSelect(sel);
      }
    };
    sel.parentNode.insertBefore(wrap, sel);
    wrap.appendChild(sel);
    wrap.appendChild(trigger);
    sel.classList.add('cselect-native');
    sel.tabIndex = -1;
    sel._cselectWrap = wrap;
    sel._cselectTrigger = trigger;
    sel.addEventListener('change', () => syncCustomSelectLabel(sel));
    syncCustomSelectLabel(sel);
  });
}

document.addEventListener('click', (ev) => {
  if (_activeCMenu && !_activeCMenu.contains(ev.target) && !_activeCSelect?.wrap.contains(ev.target)) {
    closeActiveCSelect();
  }
});
document.addEventListener('keydown', (ev) => {
  if (ev.key === 'Escape' && _activeCMenu) closeActiveCSelect();
});
window.addEventListener('resize', closeActiveCSelect);
window.addEventListener('scroll', (ev) => {
  if (_activeCMenu && ev.target !== _activeCMenu) closeActiveCSelect();
}, true);

let _cselectQueued = false;
const _cselectObserver = new MutationObserver((mutations) => {
  if (_cselectQueued) return;
  let hasElementAdd = false;
  for (const m of mutations) {
    for (const n of m.addedNodes) {
      if (n.nodeType === 1 && !n.classList?.contains('cselect-menu')) {
        hasElementAdd = true;
        break;
      }
    }
    if (hasElementAdd) break;
  }
  if (!hasElementAdd) return;
  _cselectQueued = true;
  requestAnimationFrame(() => {
    _cselectQueued = false;
    _cselectObserver.disconnect();
    try {
      enhanceCustomSelects(document);
      document.querySelectorAll('select.cselect-native').forEach(syncCustomSelectLabel);
    } finally {
      _cselectObserver.observe(document.body, { childList: true, subtree: true });
    }
  });
});
_cselectObserver.observe(document.body, { childList: true, subtree: true });

['jobStdout', 'jobStderr'].forEach(id => {
  document.getElementById(id)?.addEventListener('scroll', updateJobJumpBtn, { passive: true });
});

initShell();
applyI18n();
enhanceCustomSelects(document);
refreshAll();

setInterval(() => {
  if (!document.getElementById('authOverlay')?.classList.contains('hide')) return;
  loadOverview();
  loadApprovals();
  loadAuditRecent();
}, 5000);

setInterval(() => {
  updateJobLiveBadge();
  if (curTab === 'jobs' && document.getElementById('jobsAutoRefresh')?.checked) {
    if (curJobsSub === 'jobs') loadJobs();
    else loadSpawnedProcs();
  }
}, 3000);

setInterval(async () => {
  updateJobLiveBadge();
  if (jobFastPollInFlight) return;
  if (curTab !== 'jobs' || curJobsSub !== 'jobs') return;
  if (!document.getElementById('jobsAutoRefresh')?.checked) return;
  if (!selectedJobId || selectedJobStatus !== 'running') return;
  jobFastPollInFlight = true;
  try {
    await loadJobDetail(selectedJobId, false);
  } finally {
    jobFastPollInFlight = false;
  }
}, 1000);
