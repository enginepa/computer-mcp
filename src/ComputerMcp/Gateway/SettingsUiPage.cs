// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

using ComputerMcp.Core;

namespace ComputerMcp.Gateway;

/// <summary>
/// Embedded zero-CDN dark product-grade 6-tab management &amp; telemetry console served at GET /ui.
/// Tabs: 概览 (overview) / 分组 (groups) / 模型 (models) / 决策 (strategy) / 日志 (logs) / 设置 (settings).
/// </summary>
internal static class SettingsUiPage
{
    public static readonly string Html = RawHtml.Replace("__CMCP_VERSION__", AppVersion.Current, StringComparison.Ordinal);

    private const string RawHtml = """
        <!doctype html>
        <html lang="zh-CN">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width,initial-scale=1" />
          <link rel="manifest" href="/ui/manifest.webmanifest" />
          <title>ComputerMcp 控制台</title>
          <style>
            :root {
              --bg: #0b0f14;
              --panel: #131922;
              --panel-2: #19212c;
              --panel-3: #1f2937;
              --border: #2a3441;
              --border-hi: #3b495c;
              --text: #e6edf3;
              --muted: #8b98a8;
              --accent: #38bdf8;
              --accent-dim: rgba(56,189,248,.14);
              --ok: #3fb950;
              --warn: #d29922;
              --bad: #f85149;
              --radius: 10px;
              --mono: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
            }
            * { box-sizing: border-box; }
            body {
              margin: 0;
              font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", "Microsoft YaHei UI", sans-serif;
              background: var(--bg);
              color: var(--text);
              font-size: 13px;
              line-height: 1.45;
            }
            header {
              display: flex;
              align-items: center;
              justify-content: space-between;
              padding: 12px 20px;
              border-bottom: 1px solid var(--border);
              background: rgba(19, 25, 34, 0.94);
              position: sticky;
              top: 0;
              z-index: 20;
              backdrop-filter: blur(8px);
              gap: 12px;
              flex-wrap: wrap;
            }
            .brand { display: flex; align-items: center; gap: 10px; }
            .brand-dot {
              width: 9px; height: 9px; border-radius: 999px; background: var(--ok);
              box-shadow: 0 0 0 3px rgba(63,185,80,.18);
            }
            .brand-dot.paused { background: var(--warn); box-shadow: 0 0 0 3px rgba(210,153,34,.2); }
            header h1 { margin: 0; font-size: 15px; font-weight: 600; display: flex; align-items: center; gap: 8px; }
            .tab-bar {
              display: flex;
              gap: 4px;
              padding: 0 20px;
              background: var(--panel);
              border-bottom: 1px solid var(--border);
              position: sticky;
              top: 53px;
              z-index: 15;
              overflow-x: auto;
            }
            .tab-btn {
              appearance: none;
              border: none;
              border-bottom: 2px solid transparent;
              background: transparent;
              color: var(--muted);
              padding: 10px 16px;
              font-size: 13px;
              font-weight: 500;
              cursor: pointer;
              white-space: nowrap;
              display: inline-flex;
              align-items: center;
              gap: 6px;
              transition: color .15s, border-color .15s, background .15s;
            }
            .tab-btn:hover { color: var(--text); background: rgba(255,255,255,.025); }
            .tab-btn.active { color: var(--accent); border-bottom-color: var(--accent); }
            .tab-pane { display: none; gap: 16px; }
            .tab-pane.active { display: grid; }
            main { max-width: 1240px; margin: 0 auto; padding: 18px 20px 44px; }
            .badge {
              font-size: 11px;
              padding: 2px 7px;
              border-radius: 999px;
              border: 1px solid var(--border);
              color: var(--muted);
              font-family: var(--mono);
              display: inline-flex;
              align-items: center;
              gap: 4px;
              white-space: nowrap;
            }
            .badge.ok { color: var(--ok); border-color: rgba(63,185,80,.4); background: rgba(63,185,80,.1); }
            .badge.warn { color: var(--warn); border-color: rgba(210,153,34,.45); background: rgba(210,153,34,.12); }
            .badge.bad { color: var(--bad); border-color: rgba(248,81,73,.45); background: rgba(248,81,73,.12); }
            .badge.info { color: var(--accent); border-color: rgba(56,189,248,.4); background: var(--accent-dim); }
            section.card {
              background: var(--panel);
              border: 1px solid var(--border);
              border-radius: var(--radius);
              padding: 16px;
            }
            .card-head {
              display: flex;
              align-items: center;
              justify-content: space-between;
              margin-bottom: 12px;
              gap: 10px;
              flex-wrap: wrap;
            }
            .card-head h2 { margin: 0; font-size: 14px; font-weight: 600; display: flex; align-items: center; gap: 8px; }
            .sub { color: var(--muted); font-size: 12px; }
            .btn {
              background: var(--panel-2);
              color: var(--text);
              border: 1px solid var(--border);
              border-radius: 7px;
              padding: 5px 11px;
              font-size: 12px;
              cursor: pointer;
              transition: border-color .15s, background .15s;
            }
            .btn:hover { border-color: var(--accent); }
            .btn:disabled { opacity: .45; cursor: not-allowed; }
            .btn.primary { background: #0c4a6e; border-color: #0284c7; color: #e0f2fe; }
            .btn.warn { background: rgba(210,153,34,.14); border-color: rgba(210,153,34,.45); color: #f6d57a; }
            .btn.danger { background: rgba(248,81,73,.14); border-color: rgba(248,81,73,.45); color: #ffb4ae; }
            .btn.small { padding: 3px 8px; font-size: 11px; }
            .grid-3 { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; }
            .grid-2 { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
            .kpi-grid { display: grid; grid-template-columns: repeat(5, minmax(0, 1fr)); gap: 10px; }
            @media (max-width: 960px) {
              .grid-3, .grid-2 { grid-template-columns: 1fr; }
              .kpi-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
            }
            .subbox {
              background: var(--panel-2);
              border: 1px solid var(--border);
              border-radius: 8px;
              padding: 12px;
            }
            .subbox h3 { margin: 0 0 8px; font-size: 11px; color: var(--muted); text-transform: uppercase; letter-spacing: .04em; }
            .kpi {
              background: var(--panel-2);
              border: 1px solid var(--border);
              border-radius: 8px;
              padding: 11px 13px;
            }
            .kpi .label { color: var(--muted); font-size: 11px; }
            .kpi .val { font-size: 20px; font-weight: 600; font-family: var(--mono); margin-top: 3px; }
            .kpi .val.ok { color: var(--ok); }
            .kpi .val.bad { color: var(--bad); }
            .kpi .val.warn { color: var(--warn); }
            table { width: 100%; border-collapse: collapse; font-size: 12px; }
            th, td { text-align: left; padding: 7px 8px; border-bottom: 1px solid rgba(42,52,65,.75); vertical-align: top; }
            th { color: var(--muted); font-weight: 500; white-space: nowrap; }
            tr:last-child td { border-bottom: none; }
            code { font-family: var(--mono); font-size: 11px; color: #93c5fd; background: rgba(56,189,248,.08); padding: 1px 5px; border-radius: 4px; }
            .actions { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
            .approval-actions { display: inline-flex; align-items: center; gap: 6px; flex-wrap: nowrap; white-space: nowrap; }
            .approval-actions .btn { white-space: nowrap; flex-shrink: 0; }
            @media (max-width: 720px) { .approval-actions .btn { padding: 6px 12px; font-size: 12px; } }
            .switch-row {
              display: flex; align-items: center; justify-content: space-between;
              padding: 7px 0; border-bottom: 1px solid rgba(42,52,65,.55); gap: 10px;
            }
            .switch-row:last-child { border-bottom: none; }
            .switch-row input[type="checkbox"] { width: 16px; height: 16px; accent-color: var(--accent); flex-shrink: 0; }
            input[type="number"], input[type="text"], input[type="password"], select, textarea {
              background: var(--bg); color: var(--text); border: 1px solid var(--border);
              border-radius: 6px; padding: 5px 8px; font-family: var(--mono); font-size: 12px;
            }
            input[type="file"] {
              background: var(--bg); color: var(--muted); border: 1px solid var(--border);
              border-radius: 6px; padding: 4px 8px; font-size: 12px; max-width: 100%;
            }
            input[type="file"]::file-selector-button {
              background: var(--panel-2); color: var(--text); border: 1px solid var(--border);
              border-radius: 4px; padding: 2px 8px; margin-right: 8px; cursor: pointer; font-size: 11px;
            }
            input:focus, select:focus, textarea:focus { outline: none; border-color: var(--accent); }
            textarea { width: 100%; min-height: 70px; resize: vertical; }
            .radio-list { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 10px; }
            .radio-pill, .check-pill {
              display: inline-flex; align-items: center; gap: 6px;
              padding: 4px 10px; border-radius: 7px; border: 1px solid var(--border);
              cursor: pointer; background: var(--panel); font-size: 12px;
            }
            .radio-pill.disabled { opacity: .42; cursor: not-allowed; }
            .radio-pill input, .check-pill input { accent-color: var(--accent); margin: 0; }
            .warn-box {
              border: 1px solid rgba(248,81,73,.48);
              background: rgba(248,81,73,.1);
              color: #fecaca;
              border-radius: 8px;
              padding: 8px 12px;
              font-size: 12px;
              margin-top: 8px;
            }
            .group-card, .pool-card, .channel-card, .worker-card {
              background: var(--panel-2);
              border: 1px solid var(--border);
              border-radius: 9px;
              padding: 13px;
              display: grid;
              gap: 10px;
            }
            .group-card.disabled, .worker-card.disabled { border-color: rgba(248,81,73,.38); opacity: .9; }
            .group-grid { display: grid; gap: 12px; }
            .pool-grid { display: grid; gap: 10px; }
            .worker-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px; }
            @media (max-width: 960px) { .worker-grid { grid-template-columns: 1fr; } }
            .field-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 10px; }
            @media (max-width: 960px) { .field-grid { grid-template-columns: 1fr; } }
            .field { display: grid; gap: 4px; }
            .field.span-2 { grid-column: span 2; }
            .field.span-3 { grid-column: span 3; }
            @media (max-width: 960px) { .field.span-2, .field.span-3 { grid-column: span 1; } }
            .field label { color: var(--muted); font-size: 11px; }
            .field input, .field select, .field textarea { width: 100%; }
            .chip-row { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; }
            .model-list {
              display: grid;
              grid-template-columns: repeat(auto-fill, minmax(220px, 1fr));
              gap: 6px;
              max-height: 220px;
              overflow: auto;
              padding-top: 4px;
            }
            .model-item {
              display: flex; align-items: flex-start; gap: 6px;
              background: var(--panel); border: 1px solid var(--border);
              border-radius: 6px; padding: 5px 8px; cursor: pointer; min-width: 0;
            }
            .model-item.blocked { border-color: rgba(248,81,73,.45); background: rgba(248,81,73,.06); }
            .model-item input { accent-color: var(--accent); margin: 2px 0 0; flex-shrink: 0; }
            .model-id { font-family: var(--mono); font-size: 11px; word-break: break-all; }
            .model-name { color: var(--muted); font-size: 11px; word-break: break-word; }
            .target-row {
              display: grid;
              grid-template-columns: 130px minmax(0, 1fr) auto auto auto;
              gap: 6px;
              align-items: center;
            }
            @media (max-width: 720px) { .target-row { grid-template-columns: 1fr; } }
            .kv-list { display: grid; gap: 6px; }
            .kv-row { display: flex; justify-content: space-between; gap: 12px; border-bottom: 1px solid rgba(42,52,65,.45); padding-bottom: 5px; font-size: 12px; }
            .kv-row:last-child { border-bottom: none; padding-bottom: 0; }
            .kv-k { color: var(--muted); }
            .channel-list { display: grid; gap: 10px; margin-top: 10px; }
            .channel-head { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
            .channel-fields { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; }
            @media (max-width: 960px) { .channel-fields { grid-template-columns: 1fr; } }
            .event-checks { display: flex; gap: 14px; flex-wrap: wrap; align-items: center; }
            .event-checks label { display: inline-flex; align-items: center; gap: 6px; cursor: pointer; }
            .toast {
              position: fixed; right: 18px; bottom: 18px;
              background: #0c4a6e; border: 1px solid #38bdf8; color: #e0f2fe;
              padding: 8px 14px; border-radius: 8px; font-size: 12px;
              opacity: 0; pointer-events: none; transition: opacity .18s;
              max-width: 440px; word-break: break-word; z-index: 50;
            }
            .toast.show { opacity: 1; }
            .muted { color: var(--muted); }
            .hide { display: none !important; }
            .method-chip {
              font-family: var(--mono); font-size: 11px; padding: 2px 6px; border-radius: 5px;
              border: 1px solid var(--border); background: var(--panel); color: var(--text);
            }
            .method-chip.locked { border-color: var(--accent); color: var(--accent); background: var(--accent-dim); }
            .method-chip.demoted { border-color: rgba(248,81,73,.5); color: #fca5a5; background: rgba(248,81,73,.1); }
            .kv-table-scroll { overflow: auto; }
            .auth-overlay {
              position: fixed; inset: 0; z-index: 100;
              background: rgba(8, 12, 18, 0.92);
              backdrop-filter: blur(8px);
              display: flex; align-items: center; justify-content: center;
              padding: 20px;
            }
            .auth-card {
              width: 100%; max-width: 400px;
              background: var(--panel); border: 1px solid var(--border-hi);
              border-radius: 14px; padding: 24px;
              box-shadow: 0 24px 60px rgba(0, 0, 0, .55);
            }
            .auth-card h2 { margin: 0 0 6px; font-size: 18px; }
            .auth-card .sub { margin-bottom: 16px; color: var(--muted); font-size: 12px; }
            .auth-err { color: var(--bad); font-size: 12px; margin-top: 8px; min-height: 16px; }
            .log-controls { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
            .log-viewer {
              margin: 0;
              background: var(--bg);
              border: 1px solid var(--border);
              border-radius: 8px;
              padding: 10px 12px;
              font-family: var(--mono);
              font-size: 11px;
              line-height: 1.5;
              max-height: 520px;
              overflow: auto;
              white-space: pre-wrap;
              word-break: break-word;
              color: var(--text);
            }
            .log-line { padding: 1px 0; border-bottom: 1px solid rgba(42,52,65,.35); }
            .log-line:last-child { border-bottom: none; }
            .log-line.err { color: #fca5a5; }
            .log-line.warn { color: #f6d57a; }
            .log-err-text { color: #fca5a5; font-size: 11px; margin-top: 2px; word-break: break-word; }
            .icon-upload-form {
              display: flex; align-items: flex-end; gap: 8px; flex-wrap: wrap;
              background: var(--panel-2); border: 1px solid var(--border);
              border-radius: 8px; padding: 10px 12px; margin-bottom: 12px;
            }
            .icon-grid {
              display: grid;
              grid-template-columns: repeat(auto-fill, minmax(150px, 1fr));
              gap: 10px;
            }
            .icon-card {
              background: var(--panel-2);
              border: 1px solid var(--border);
              border-radius: 8px;
              padding: 10px;
              display: grid;
              gap: 6px;
              justify-items: center;
              text-align: center;
            }
            .icon-preview {
              width: 64px; height: 64px;
              border-radius: 6px;
              border: 1px solid var(--border);
              display: flex; align-items: center; justify-content: center;
              background-color: #1c2430;
              background-image:
                linear-gradient(45deg, #273242 25%, transparent 25%),
                linear-gradient(-45deg, #273242 25%, transparent 25%),
                linear-gradient(45deg, transparent 75%, #273242 75%),
                linear-gradient(-45deg, transparent 75%, #273242 75%);
              background-size: 12px 12px;
              background-position: 0 0, 0 6px, 6px -6px, -6px 0;
              overflow: hidden;
            }
            .icon-preview img { max-width: 56px; max-height: 56px; object-fit: contain; }
            .icon-name { font-family: var(--mono); font-size: 11px; word-break: break-all; color: var(--text); }
            .icon-meta { display: flex; align-items: center; justify-content: center; gap: 4px; flex-wrap: wrap; }
          </style>
        </head>
        <body>
          <div id="authOverlay" class="auth-overlay hide">
            <div class="auth-card">
              <h2 id="authTitle" data-i18n="authTitleLogin">ComputerMcp 管理员登录</h2>
              <div id="authSub" class="sub" data-i18n="authSubLogin">请输入管理员账号与密码以访问控制台。</div>
              <form id="authForm" onsubmit="submitAuthForm(event)" style="display:grid;gap:10px">
                <div class="field">
                  <label for="authUser" data-i18n="lblUsername">用户名</label>
                  <input id="authUser" type="text" autocomplete="username" value="admin" required />
                </div>
                <div class="field">
                  <label for="authPass" data-i18n="lblPassword">密码</label>
                  <input id="authPass" type="password" autocomplete="current-password" placeholder="至少 8 位" data-i18n-placeholder="phPasswordMin" required />
                </div>
                <div id="authConfirmWrap" class="field hide">
                  <label for="authPassConfirm" data-i18n="lblPasswordConfirm">确认密码</label>
                  <input id="authPassConfirm" type="password" autocomplete="new-password" placeholder="再次输入密码" data-i18n-placeholder="phPasswordConfirm" />
                </div>
                <button id="authSubmitBtn" type="submit" class="btn primary" style="margin-top:4px;justify-content:center" data-i18n="btnLogin">登录</button>
                <button id="authSkipBtn" type="button" class="btn small hide" style="justify-content:center" onclick="skipAuthOverlay()" data-i18n="btnSkipSetup">暂不设置，先进入控制台</button>
              </form>
              <div id="authErr" class="auth-err"></div>
            </div>
          </div>
          <header>
            <div class="brand">
              <span id="hdrDot" class="brand-dot"></span>
              <h1>
                <span data-i18n="title">ComputerMcp 控制台</span>
                <span id="hdrVersion" class="badge">v__CMCP_VERSION__</span>
                <span id="hdrIl" class="badge">IL</span>
                <span id="hdrState" class="badge ok" data-i18n="stateRunning">运行中</span>
              </h1>
            </div>
            <div class="actions">
              <button id="btnLang" class="btn small" onclick="toggleLang()">EN</button>
              <button id="btnAdminAuth" class="btn primary small hide" onclick="checkAdminAuth(true)" data-i18n="btnInitAdminShort">初始化管理员</button>
              <button id="btnLogout" class="btn small hide" onclick="doLogout()" data-i18n="btnLogout">退出登录</button>
              <button id="btnPause" class="btn warn" onclick="togglePause()" data-i18n="btnPause">暂停执行</button>
              <button class="btn" onclick="refreshAll()" data-i18n="btnRefresh">刷新状态</button>
            </div>
          </header>

          <nav class="tab-bar" role="tablist">
            <button class="tab-btn active" data-tab="overview" onclick="switchTab('overview')">
              <span data-i18n="tabOverview">概览</span>
              <span id="tabApprovalBadge" class="badge hide">0</span>
            </button>
            <button class="tab-btn" data-tab="groups" onclick="switchTab('groups')" data-i18n="tabGroups">分组</button>
            <button class="tab-btn" data-tab="models" onclick="switchTab('models')" data-i18n="tabModels">模型</button>
            <button class="tab-btn" data-tab="strategy" onclick="switchTab('strategy')" data-i18n="tabStrategy">决策</button>
            <button class="tab-btn" data-tab="logs" onclick="switchTab('logs')" data-i18n="tabLogs">日志</button>
            <button class="tab-btn" data-tab="jobs" onclick="switchTab('jobs')" data-i18n="tabJobs">任务</button>
            <button class="tab-btn" data-tab="settings" onclick="switchTab('settings')" data-i18n="tabSettings">设置</button>
          </nav>

          <main>
            <!-- ==================== TAB 1: 概览 ==================== -->
            <div id="pane-overview" class="tab-pane active">
              <section class="card" id="approvalsCard">
                <div class="card-head">
                  <div>
                    <h2><span data-i18n="secApprovalsTitle">待审批</span> <span id="approvalPendingCount" class="badge">0</span></h2>
                    <div class="sub" data-i18n="secApprovalsSub">高危操作带外人工确认队列（批准后单次有效，标明派单来源）</div>
                  </div>
                  <button class="btn small" onclick="loadApprovals()" data-i18n="btnRefresh">刷新状态</button>
                </div>
                <div class="kv-table-scroll">
                  <table id="approvalsTable">
                    <thead>
                      <tr>
                        <th data-i18n="thApprovalId">ID</th>
                        <th data-i18n="thSource">来源</th>
                        <th data-i18n="thRisk">风险标签</th>
                        <th data-i18n="thTool">工具</th>
                        <th data-i18n="thTarget">目标预览</th>
                        <th data-i18n="thExpires">过期时间</th>
                        <th data-i18n="thActions">操作</th>
                      </tr>
                    </thead>
                    <tbody><tr><td colspan="7" class="muted" data-i18n="noPendingApprovals">当前无待审批请求</td></tr></tbody>
                  </table>
                </div>
              </section>

              <section class="card">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secMetricsTitle">Token 与运行指标</h2>
                    <div class="sub" data-i18n="secMetricsSub">实时聚合调用统计、省流效果与 Schema 静态开销</div>
                  </div>
                  <span id="metricsUpdated" class="sub"></span>
                </div>
                <div class="kpi-grid">
                  <div class="kpi"><div class="label" data-i18n="kpiCalls">累计调用</div><div id="kpiCalls" class="val">0</div></div>
                  <div class="kpi"><div class="label" data-i18n="kpiErrors">错误数</div><div id="kpiErrors" class="val">0</div></div>
                  <div class="kpi"><div class="label" data-i18n="kpiTotalTok">估算总 Token</div><div id="kpiTotalTok" class="val">0</div></div>
                  <div class="kpi"><div class="label" data-i18n="kpiSavedTok">省下图像 Token</div><div id="kpiSavedTok" class="val ok">0</div></div>
                  <div class="kpi"><div class="label" data-i18n="kpiSchemaTok">Schema 静态开销</div><div id="kpiSchemaTok" class="val">0</div></div>
                </div>
              </section>

              <div class="grid-2">
                <section class="card">
                  <div class="card-head">
                    <div>
                      <h2 data-i18n="secActiveGroupsTitle">活跃端点分组</h2>
                      <div class="sub" data-i18n="secActiveGroupsSub">点击复制完整 MCP 地址接入客户端</div>
                    </div>
                    <button class="btn small" onclick="switchTab('groups')" data-i18n="btnManageGroups">管理分组</button>
                  </div>
                  <div class="kv-table-scroll">
                    <table id="ovGroupsTable">
                      <thead><tr><th data-i18n="thPath">路径</th><th data-i18n="thName">名称</th><th data-i18n="thModules">模块</th><th data-i18n="thStatus">状态</th><th data-i18n="thActions">操作</th></tr></thead>
                      <tbody></tbody>
                    </table>
                  </div>
                </section>

                <section class="card">
                  <div class="card-head">
                    <div>
                      <h2 data-i18n="secRoutesAndWorkers">上游 MCP 与 Worker 状态</h2>
                      <div class="sub" data-i18n="secRoutesAndWorkersSub">已挂载上游路由及本机 Worker CLI 可用性</div>
                    </div>
                    <button class="btn small" onclick="switchTab('models')" data-i18n="btnManageModels">管理模型</button>
                  </div>
                  <div class="subbox" style="margin-bottom:10px">
                    <h3 data-i18n="subWorkerStatus">Worker CLI 通道</h3>
                    <div id="ovWorkerBadges" class="chip-row"><span class="muted">-</span></div>
                  </div>
                  <div class="subbox">
                    <h3 data-i18n="subRoutes">路由健康状态</h3>
                    <table id="routesTable"><thead><tr><th data-i18n="thPath">路径</th><th>ID</th><th data-i18n="thMode">模式</th><th data-i18n="thStatus">状态</th></tr></thead><tbody></tbody></table>
                  </div>
                </section>
              </div>

              <div class="grid-2">
                <section class="card">
                  <div class="card-head">
                    <div>
                      <h2><span data-i18n="secAuditTitle">近期审计与拦截摘要</span> <span id="auditSummaryBadges" class="chip-row"></span></h2>
                      <div class="sub" data-i18n="secAuditSub">来自本地脱敏 JSONL 审计日志的最近调用记录</div>
                    </div>
                    <button class="btn small" onclick="loadAuditRecent()" data-i18n="btnRefresh">刷新状态</button>
                  </div>
                  <div class="kv-table-scroll" style="max-height:280px">
                    <table id="auditTable">
                      <thead><tr><th data-i18n="thTime">时间</th><th data-i18n="thTool">工具</th><th data-i18n="thStatus">状态</th><th data-i18n="thDetail">耗时 / 错误</th></tr></thead>
                      <tbody><tr><td colspan="4" class="muted">-</td></tr></tbody>
                    </table>
                  </div>
                </section>

                <section class="card">
                  <div class="card-head">
                    <div>
                      <h2 data-i18n="subRouteTok">按路由 Token 统计</h2>
                      <div class="sub" data-i18n="secRouteTokSub">按端点分组与上游路由拆解消耗</div>
                    </div>
                  </div>
                  <div class="kv-table-scroll" style="max-height:280px">
                    <table id="routeTokTable">
                      <thead><tr><th data-i18n="thRoute">路由</th><th data-i18n="thCalls">调用</th><th data-i18n="thIoTok">入 / 出 / 图像</th><th data-i18n="thSaved">省流</th></tr></thead>
                      <tbody></tbody>
                    </table>
                  </div>
                </section>
              </div>

              <section class="card" id="quickConnectCard">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secQuickConnectTitle">首次接入引导（Gemini / Claude / Cursor）</h2>
                    <div class="sub" data-i18n="secQuickConnectSub">选择客户端复制对应 MCP 配置片段（使用当前网关外部地址）</div>
                  </div>
                  <div class="actions">
                    <button class="btn small primary" id="qcBtnGemini" onclick="setQuickConnectClient('gemini')">Gemini</button>
                    <button class="btn small" id="qcBtnClaude" onclick="setQuickConnectClient('claude')">Claude</button>
                    <button class="btn small" id="qcBtnCursor" onclick="setQuickConnectClient('cursor')">Cursor</button>
                    <button class="btn small" onclick="copyQuickConnect()" data-i18n="btnCopySnippet">复制配置</button>
                  </div>
                </div>
                <pre id="quickConnectCode" style="margin:0;padding:10px 12px;border-radius:8px;background:var(--bg);border:1px solid var(--border);font-size:12px;overflow-x:auto;line-height:1.5;color:var(--text)"></pre>
              </section>
            </div>

            <!-- ==================== TAB 2: 分组 ==================== -->
            <div id="pane-groups" class="tab-pane">
              <section class="card">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secGroupsTitle">动态端点分组（Endpoint Profiles）</h2>
                    <div class="sub" data-i18n="secGroupsSub">创建、编辑或删除自定义 /&lt;slug&gt;（同时支持 /&lt;slug&gt;/mcp），即时生效无需重启</div>
                  </div>
                  <div class="actions">
                    <button class="btn" onclick="openNewGroupForm()" data-i18n="btnNewGroup">+ 新建分组</button>
                    <button class="btn small" onclick="loadGroups()" data-i18n="btnRefresh">刷新状态</button>
                  </div>
                </div>
                <div id="newGroupBox" class="subbox hide" style="margin-bottom:14px">
                  <h3 data-i18n="hdrCreateGroup">创建新分组</h3>
                  <div class="field-grid">
                    <div class="field"><label data-i18n="lblGroupPath">路径（/slug）</label><input id="newGrpPath" type="text" placeholder="/code" data-i18n-placeholder="phGroupPath" /></div>
                    <div class="field"><label data-i18n="lblGroupName">显示名称</label><input id="newGrpName" type="text" placeholder="代码研发端" data-i18n-placeholder="phGroupName" /></div>
                    <div class="field"><label data-i18n="lblGroupQuick">快速预设</label>
                      <select id="newGrpPreset" onchange="applyNewGroupPreset()">
                        <option value="full" data-i18n="presetFull">全能力 (L1-L4)</option>
                        <option value="code" data-i18n="presetCode">纯编码 (file/search/shell/worker)</option>
                        <option value="gui" data-i18n="presetGui">纯 GUI (gui)</option>
                        <option value="readonly" data-i18n="presetReadonly">只读调研 (file/search)</option>
                      </select>
                    </div>
                  </div>
                  <div class="actions" style="margin-top:10px">
                    <button class="btn primary small" onclick="createGroup()" data-i18n="btnCreateAndEdit">创建并编辑</button>
                    <button class="btn small" onclick="closeNewGroupForm()" data-i18n="btnCancel">取消</button>
                  </div>
                </div>
                <div class="actions" style="margin-bottom:10px">
                  <button class="btn small" onclick="exportGroupsJson()" data-i18n="btnExportGroups">导出分组 JSON</button>
                  <button class="btn small" onclick="toggleGroupsImportBox()" data-i18n="btnImportGroups">导入分组 JSON</button>
                </div>
                <div id="groupsImportBox" class="subbox hide" style="margin-bottom:12px">
                  <h3 data-i18n="hdrImportGroups">导入端点分组 JSON</h3>
                  <textarea id="groupsImportText" placeholder='[{"path":"/code","name":"代码端","enabled":true,"enabledModules":["file","search","shell"]}]' data-i18n-placeholder="phGroupsImport"></textarea>
                  <div class="actions" style="margin-top:8px">
                    <label class="check-pill"><input id="groupsImportReplace" type="checkbox" /><span data-i18n="lblImportGroupsReplace">覆盖现有全部分组（默认合并）</span></label>
                    <button class="btn primary small" onclick="importGroupsJson()" data-i18n="btnDoImport">执行导入</button>
                    <button class="btn small" onclick="toggleGroupsImportBox()" data-i18n="btnCancel">取消</button>
                  </div>
                </div>
                <div id="groupsList" class="group-grid"></div>
              </section>
            </div>

            <!-- ==================== TAB 3: 模型 ==================== -->
            <div id="pane-models" class="tab-pane">
              <section class="card">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secPoolsTitle">自定义命名模型池（Model Pools）</h2>
                    <div class="sub" data-i18n="secPoolsSub">保留 coding / deep / free 默认池，可自由增删改及调整目标顺延优先级；可被分组 allowedModelPools 引用</div>
                  </div>
                  <div class="actions">
                    <button class="btn" onclick="openNewPoolForm()" data-i18n="btnNewPool">+ 新建模型池</button>
                    <button class="btn small" onclick="exportPoolsJson()" data-i18n="btnExportJson">导出 JSON</button>
                    <button class="btn small" onclick="togglePoolsImportBox()" data-i18n="btnImportJson">导入 JSON</button>
                    <button class="btn primary" onclick="saveWorkerPolicy()" data-i18n="btnSaveWorkerPolicy">保存模型策略</button>
                  </div>
                </div>
                <div id="poolsImportBox" class="subbox hide" style="margin-bottom:12px">
                  <h3 data-i18n="hdrImportPools">导入模型池 JSON</h3>
                  <textarea id="poolsImportText" placeholder='[{"name":"fast","description":"快速池","targets":[{"channel":"dsh"}]}]' data-i18n-placeholder="phPoolsImport"></textarea>
                  <div class="actions" style="margin-top:8px">
                    <label class="check-pill"><input id="poolsImportReplace" type="checkbox" /><span data-i18n="lblImportPoolsReplace">覆盖现有全部模型池（默认合并）</span></label>
                    <button class="btn primary small" onclick="importPoolsJson()" data-i18n="btnDoImport">执行导入</button>
                    <button class="btn small" onclick="togglePoolsImportBox()" data-i18n="btnCancel">取消</button>
                  </div>
                </div>
                <div id="newPoolBox" class="subbox hide" style="margin-bottom:12px">
                  <div class="field-grid">
                    <div class="field"><label data-i18n="lblPoolName">池名称（a-z0-9_-）</label><input id="newPoolName" type="text" placeholder="fast-review" data-i18n-placeholder="phPoolName" /></div>
                    <div class="field span-2"><label data-i18n="lblPoolDesc">描述</label><input id="newPoolDesc" type="text" placeholder="快速代码评审池" data-i18n-placeholder="phPoolDesc" /></div>
                  </div>
                  <div class="actions" style="margin-top:8px">
                    <button class="btn primary small" onclick="createPool()" data-i18n="btnCreate">创建</button>
                    <button class="btn small" onclick="closeNewPoolForm()" data-i18n="btnCancel">取消</button>
                  </div>
                </div>
                <div id="poolsList" class="pool-grid"></div>
              </section>

              <section class="card">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secWorkersTitle">接入的 CLI / App 与模型管控</h2>
                    <div class="sub" data-i18n="secWorkersSub">实时探测 CLI 模型并配置通道/模型硬拦截策略与 429 自动跳过</div>
                  </div>
                  <div class="actions">
                    <button class="btn" id="btnRefreshAllModels" onclick="refreshWorkerModels()" data-i18n="btnRefreshAllModels">刷新全部模型</button>
                    <button class="btn primary" onclick="saveWorkerPolicy()" data-i18n="btnSaveWorkerPolicy">保存模型策略</button>
                  </div>
                </div>
                <div class="grid-2" style="margin-bottom:12px">
                  <div class="subbox">
                    <h3 data-i18n="subUpstreamApps">已挂载上游 App / MCP 路由</h3>
                    <div id="workerUpstreamRoutes" class="chip-row"><span class="muted">-</span></div>
                    <div id="workerLastRefresh" class="sub" style="margin-top:8px"></div>
                  </div>
                  <div class="subbox">
                    <h3 data-i18n="subGlobalPatterns">全局禁用模型通配符（逗号分隔）</h3>
                    <div class="actions">
                      <input id="optGlobalDisabledPatterns" type="text" style="flex:1;min-width:200px" placeholder="*claude*, *carbon*" data-i18n-placeholder="phGlobalPatterns" oninput="onGlobalPatternsInput()" />
                      <button class="btn primary small" onclick="saveWorkerPolicy()" data-i18n="btnSave">保存</button>
                    </div>
                    <div class="sub" style="margin-top:6px" data-i18n="globalPatternsHint">支持精确匹配与 * 通配符（大小写不敏感）；命中后服务端直接拦截。</div>
                  </div>
                </div>
                <div id="workerChannelsGrid" class="worker-grid"></div>
              </section>
            </div>

            <!-- ==================== TAB 4: 决策 ==================== -->
            <div id="pane-strategy" class="tab-pane">
              <section class="card">
                <div class="card-head">
                  <div>
                    <h2><span data-i18n="secStratTitle">StrategyCache v2 决策表</span> <span id="stratCount" class="badge">0</span></h2>
                    <div class="sub" data-i18n="secStratSub">按 (进程, 窗口类, 控件类型) 查看排序、降级状态与手动锁定方法（lockedMethod 优先级最高）</div>
                  </div>
                  <div class="actions">
                    <input id="stratSearch" type="text" placeholder="搜索进程 / 窗口类 / 控件..." data-i18n-placeholder="phStratSearch" style="width:220px" oninput="renderStrategyTable()" />
                    <button class="btn small" onclick="loadStrategy()" data-i18n="btnRefresh">刷新状态</button>
                    <button class="btn small" onclick="exportStrategy()" data-i18n="btnExportJson">导出 JSON</button>
                    <button class="btn small" onclick="toggleImportBox()" data-i18n="btnImportJson">导入 JSON</button>
                    <button class="btn danger small" onclick="resetAllStrategy()" data-i18n="btnClearCache">清空全部</button>
                  </div>
                </div>
                <div id="stratImportBox" class="subbox hide" style="margin-bottom:12px">
                  <h3 data-i18n="hdrImportStrategy">导入决策规则 JSON</h3>
                  <textarea id="stratImportText" placeholder='{"app.exe|MainWnd|Button":{"processName":"app.exe","windowClass":"MainWnd","controlType":"Button","lockedMethod":"bg_message"}}' data-i18n-placeholder="phStratImport"></textarea>
                  <div class="actions" style="margin-top:8px">
                    <label class="check-pill"><input id="stratImportReplace" type="checkbox" /><span data-i18n="lblImportReplace">覆盖现有全部规则（默认合并）</span></label>
                    <button class="btn primary small" onclick="importStrategy()" data-i18n="btnDoImport">执行导入</button>
                    <button class="btn small" onclick="toggleImportBox()" data-i18n="btnCancel">取消</button>
                  </div>
                </div>
                <div class="kv-table-scroll">
                  <table id="stratTable">
                    <thead>
                      <tr>
                        <th data-i18n="thWinSig">进程 / 窗口类 / 控件</th>
                        <th data-i18n="thRanked">当前排序</th>
                        <th data-i18n="thStats">执行统计</th>
                        <th data-i18n="thPin">手动锁定</th>
                        <th data-i18n="thActions">操作</th>
                      </tr>
                    </thead>
                    <tbody><tr><td colspan="5" class="muted" data-i18n="noStrategyRecords">暂无策略记录</td></tr></tbody>
                  </table>
                </div>
              </section>

              <section class="card" id="iconLibraryCard">
                <div class="card-head">
                  <div>
                    <h2><span data-i18n="secIconsTitle">图标库</span> <span id="iconsCount" class="badge">0</span></h2>
                    <div class="sub" data-i18n="secIconsSub">浏览内置与自定义 PNG 图标模板（供 find_icon 调用），支持上传或删除自定义图标。</div>
                  </div>
                  <button class="btn small" onclick="loadIcons()" data-i18n="btnRefresh">刷新状态</button>
                </div>
                <form id="iconUploadForm" class="icon-upload-form" onsubmit="uploadIcon(event)">
                  <div class="field" style="min-width:180px;flex:1">
                    <label for="iconUploadName" data-i18n="lblIconName">图标名称（a-z0-9_-，最多 64 位）</label>
                    <input id="iconUploadName" type="text" maxlength="64" pattern="[a-z0-9_-]{1,64}" placeholder="my_button" data-i18n-placeholder="phIconName" required />
                  </div>
                  <div class="field" style="min-width:220px;flex:1">
                    <label for="iconUploadFile" data-i18n="lblIconFile">PNG 图标文件</label>
                    <input id="iconUploadFile" type="file" accept="image/png" required />
                  </div>
                  <button id="btnUploadIcon" type="submit" class="btn primary small" data-i18n="btnUploadIcon">上传图标</button>
                </form>
                <div id="iconsError" class="warn-box hide"></div>
                <div id="iconsGrid" class="icon-grid">
                  <div class="muted" data-i18n="noIcons">暂无图标</div>
                </div>
              </section>
            </div>

            <!-- ==================== TAB 5: 日志 ==================== -->
            <div id="pane-logs" class="tab-pane">
              <section class="card">
                <div class="card-head">
                  <div>
                    <h2><span data-i18n="secLogsTitle">运行与审计日志</span> <span id="logsCount" class="badge">0</span></h2>
                    <div class="sub" data-i18n="secLogsSub">实时查看本地脱敏审计记录或网关文本日志，支持按关键字过滤</div>
                  </div>
                  <div class="log-controls">
                    <select id="logsSource" onchange="loadLogs()">
                      <option value="audit" data-i18n="logSourceAudit">审计日志 (audit)</option>
                      <option value="gateway" data-i18n="logSourceGateway">网关日志 (gateway)</option>
                    </select>
                    <select id="logsLimit" onchange="loadLogs()">
                      <option value="50">50</option>
                      <option value="100" selected>100</option>
                      <option value="200">200</option>
                    </select>
                    <input id="logsQuery" type="text" style="width:200px" placeholder="过滤关键字..." data-i18n-placeholder="phLogsQuery" oninput="scheduleLogsSearch()" onkeydown="if(event.key==='Enter'){event.preventDefault();loadLogs();}" />
                    <label class="check-pill"><input id="logsAutoRefresh" type="checkbox" /><span data-i18n="lblAutoRefresh">自动刷新</span></label>
                    <button class="btn small" onclick="loadLogs()" data-i18n="btnRefresh">刷新状态</button>
                  </div>
                </div>
                <div id="logsError" class="warn-box hide"></div>
                <div id="logsAuditWrap" class="kv-table-scroll">
                  <table id="logsAuditTable">
                    <thead>
                      <tr>
                        <th data-i18n="thTime">时间</th>
                        <th data-i18n="thTool">工具</th>
                        <th data-i18n="thTier">层级</th>
                        <th data-i18n="thElapsed">耗时</th>
                        <th data-i18n="thStatus">状态</th>
                        <th data-i18n="thOrigin">来源</th>
                      </tr>
                    </thead>
                    <tbody><tr><td colspan="6" class="muted" data-i18n="noLogs">暂无日志记录</td></tr></tbody>
                  </table>
                </div>
                <div id="logsGatewayWrap" class="hide">
                  <pre id="logsGatewayView" class="log-viewer"></pre>
                </div>
              </section>
            </div>

            <!-- ==================== TAB 6: 任务 ==================== -->
            <div id="pane-jobs" class="tab-pane">
              <div style="display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;margin-bottom:12px;">
                <div style="display:flex;gap:8px;flex-wrap:wrap;">
                  <button class="btn small primary" id="jobsSubBtnJobs" onclick="switchJobsSub('jobs')"><span data-i18n="jobsSubRunning">正在执行的任务</span> <span id="jobsCountBadge" class="badge">0</span></button>
                  <button class="btn small" id="jobsSubBtnProcs" onclick="switchJobsSub('procs')"><span data-i18n="jobsSubProcs">已拉起的进程</span> <span id="procsCountBadge" class="badge">0</span></button>
                </div>
                <div class="log-controls">
                  <label class="check-pill"><input id="jobsAutoRefresh" type="checkbox" checked /><span data-i18n="lblAutoRefresh">自动刷新</span></label>
                  <button class="btn small" onclick="refreshJobsPane()" data-i18n="btnRefresh">刷新</button>
                </div>
              </div>

              <div id="jobsSubRunningPane">
                <section class="card">
                  <div class="card-head">
                    <div>
                      <h2 data-i18n="secJobsTitle">正在执行的任务</h2>
                    </div>
                  </div>
                  <div id="jobsError" class="warn-box hide"></div>
                  <div class="kv-table-scroll">
                    <table id="jobsTable">
                      <thead>
                        <tr>
                          <th data-i18n="thJobId">任务 ID</th>
                          <th data-i18n="thJobCmd">命令</th>
                          <th data-i18n="thStatus">状态</th>
                          <th data-i18n="thJobCwd">目录</th>
                          <th data-i18n="thTime">时间</th>
                          <th data-i18n="thActions">操作</th>
                        </tr>
                      </thead>
                      <tbody id="jobsBody"><tr><td colspan="6" class="muted" data-i18n="noJobs">暂无任务</td></tr></tbody>
                    </table>
                  </div>
                </section>
                <section class="card hide" id="jobDetailCard" style="margin-top:12px;">
                  <div class="card-head">
                    <div>
                      <h2><span id="jobDetailTitle"></span> <span id="jobDetailStatus" class="badge"></span></h2>
                    </div>
                    <button class="btn small" onclick="closeJobDetail()" data-i18n="btnClose">关闭</button>
                  </div>
                  <div class="grid-2">
                    <div>
                      <div class="muted" style="margin-bottom:6px;" data-i18n="lblStdout">标准输出</div>
                      <pre id="jobStdout" class="log-viewer"></pre>
                    </div>
                    <div>
                      <div class="muted" style="margin-bottom:6px;" data-i18n="lblStderr">标准错误</div>
                      <pre id="jobStderr" class="log-viewer"></pre>
                    </div>
                  </div>
                </section>
              </div>

              <div id="jobsSubProcsPane" class="hide">
                <section class="card">
                  <div class="card-head">
                    <div>
                      <h2 data-i18n="secProcsTitle">已拉起的进程</h2>
                      <div class="sub" data-i18n="secProcsSub">由网关或任务拉起的子进程</div>
                    </div>
                    <div class="log-controls">
                      <input id="procsQuery" type="text" style="width:180px" placeholder="过滤进程或 PID..." data-i18n-placeholder="phProcsQuery" oninput="scheduleProcsSearch()" onkeydown="if(event.key==='Enter'){event.preventDefault();loadSpawnedProcs();}" />
                      <label class="check-pill"><input id="procsWindowed" type="checkbox" onchange="loadSpawnedProcs()" /><span data-i18n="lblWindowedOnly">仅窗口</span></label>
                    </div>
                  </div>
                  <div id="procsError" class="warn-box hide"></div>
                  <div class="kv-table-scroll">
                    <table id="procsTable">
                      <thead>
                        <tr>
                          <th>PID</th>
                          <th data-i18n="thProcName">进程</th>
                          <th data-i18n="thProcTitle">窗口标题</th>
                          <th data-i18n="thProcMem">内存</th>
                          <th data-i18n="thProcStarted">启动时间</th>
                          <th data-i18n="thActions">操作</th>
                        </tr>
                      </thead>
                      <tbody id="procsBody"><tr><td colspan="6" class="muted" data-i18n="noProcs">暂无子进程</td></tr></tbody>
                    </table>
                  </div>
                </section>
              </div>
            </div>

            <!-- ==================== TAB 5: 设置 ==================== -->
            <div id="pane-settings" class="tab-pane">
              <section class="card">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secGeneralTitle">通用与运行时设置</h2>
                    <div class="sub" data-i18n="secGeneralSub">修改后持久化至 runtime-settings.json 并立即热生效</div>
                  </div>
                  <button class="btn primary" onclick="saveSettings()" data-i18n="btnSaveSettings">保存设置</button>
                </div>
                <div class="grid-2">
                  <div class="subbox">
                    <h3 data-i18n="subSwitches">安全与视觉开关</h3>
                    <div class="switch-row"><label for="optHighRisk" data-i18n="lblHighRisk">高危确认门禁（HKLM / 防火墙 / 递归删除）</label><input id="optHighRisk" type="checkbox" /></div>
                    <div class="switch-row"><label for="optDoubleEsc" data-i18n="lblDoubleEsc">双击 Esc 全局急停（run_steps / wait_for_ui）</label><input id="optDoubleEsc" type="checkbox" /></div>
                    <div class="switch-row"><label for="optEdgeGlow" data-i18n="lblEdgeGlow">边缘呼吸灯（EdgeGlowOverlay）</label><input id="optEdgeGlow" type="checkbox" /></div>
                    <div class="switch-row"><label for="optCoachOverlay" data-i18n="lblCoachOverlay">引导标注浮层（CoachOverlay）</label><input id="optCoachOverlay" type="checkbox" /></div>
                    <div class="switch-row"><label for="optHoldMs" data-i18n="lblHoldMs">默认点击驻留 holdMs (0-500)</label><input id="optHoldMs" type="number" min="0" max="500" style="width:100px" /></div>
                    <div class="switch-row"><label for="optScreenshotFormat">默认截图格式（桌面 &amp; 移动端）</label><select id="optScreenshotFormat" style="width:100px"><option value="jpeg">JPEG</option><option value="png">PNG</option></select></div>
                    <div class="switch-row"><label for="optScreenshotMaxWidth">默认截图最大宽 px（0=原尺寸）</label><input id="optScreenshotMaxWidth" type="number" min="0" max="3840" style="width:100px" /></div>
                    <div class="switch-row"><label for="optScreenshotQuality">JPEG 压缩质量 (30-95)</label><input id="optScreenshotQuality" type="number" min="30" max="95" style="width:100px" /></div>
                  </div>
                  <div class="subbox">
                    <h3 data-i18n="subTimeoutsRules">超时与全局规则文件</h3>
                    <div class="switch-row"><label for="optRunCmdTimeout" data-i18n="lblRunCmdTimeout">run_cmd 默认同步超时 (ms)</label><input id="optRunCmdTimeout" type="number" min="1000" max="300000" step="1000" style="width:110px" /></div>
                    <div class="switch-row"><label for="optWorkerTimeout" data-i18n="lblWorkerTimeout">dispatch_worker 默认同步超时 (ms)</label><input id="optWorkerTimeout" type="number" min="1000" max="300000" step="1000" style="width:110px" /></div>
                    <div class="switch-row"><label for="optWorkerBindingIdleTtl" data-i18n="lblWorkerBindingIdleTtl">Worker 会话绑定空闲 TTL (分钟)</label><input id="optWorkerBindingIdleTtl" type="number" min="1" max="1440" step="1" style="width:110px" /></div>
                    <div class="field" style="margin-top:8px">
                      <label for="optGlobalRuleFiles" data-i18n="lblGlobalRuleFiles">全局规则文件名（逗号分隔，从 ~/.gemini 读取）</label>
                      <input id="optGlobalRuleFiles" type="text" placeholder="GEMINI.md, AGENTS.md" data-i18n-placeholder="phGlobalRuleFiles" />
                    </div>
                    <div class="field" style="margin-top:8px">
                      <label for="optProtectedDirs" data-i18n="lblProtectedDirs">受保护目录（每行一个路径，阻止写入/删除）</label>
                      <textarea id="optProtectedDirs" placeholder="e.g. C:\Data\Important" data-i18n-placeholder="phProtectedDirs"></textarea>
                    </div>
                  </div>
                </div>
              </section>

              <section class="card">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secEnvTitle">环境探测（Shell / CLI / Tools）</h2>
                    <div id="envSummary" class="sub" data-i18n="loadingProbe">正在加载探测结果...</div>
                  </div>
                  <button class="btn primary small" onclick="refreshEnv()" data-i18n="btnReprobe">重新探测</button>
                </div>
                <div class="grid-3">
                  <div class="subbox">
                    <h3 data-i18n="subShell">Shell 执行载体</h3>
                    <div id="shellRadios" class="radio-list"></div>
                    <h3 data-i18n="subRuntime">首选脚本运行时</h3>
                    <div id="runtimeRadios" class="radio-list"></div>
                  </div>
                  <div class="subbox">
                    <h3 data-i18n="subCli">CLI 工具</h3>
                    <div id="workerPools" class="sub" style="margin-bottom:6px"></div>
                    <table id="cliTable"><thead><tr><th data-i18n="thName">名称</th><th data-i18n="thStatus">状态</th><th data-i18n="thVersion">版本</th></tr></thead><tbody></tbody></table>
                  </div>
                  <div class="subbox">
                    <h3 data-i18n="subTools">加速工具</h3>
                    <table id="toolsTable"><thead><tr><th data-i18n="thTool">工具</th><th data-i18n="thStatus">状态</th><th data-i18n="thImpact">缺失影响</th></tr></thead><tbody></tbody></table>
                  </div>
                </div>
              </section>

              <section class="card">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secNotifyTitle">多通道出站通知</h2>
                    <div class="sub" data-i18n="secNotifySub">支持 toast / mcp / webhook / http 适配器，凭据仅填环境变量名（CMCP_* / COMPUTER_MCP_NOTIFY_*）。</div>
                  </div>
                  <div class="actions">
                    <button class="btn small" onclick="addNotifyChannel()" data-i18n="btnAddChannel">+ 添加通道</button>
                    <button class="btn small" onclick="sendTestNotifyAll()" data-i18n="btnTestAll">测试全部启用</button>
                    <button class="btn primary small" onclick="saveNotifySettings()" data-i18n="btnSaveNotify">保存通知设置</button>
                  </div>
                </div>
                <div class="grid-2">
                  <div class="subbox">
                    <div class="switch-row"><label for="optNotifyEnabled" data-i18n="lblNotifyEnabled">启用自动出站通知</label><input id="optNotifyEnabled" type="checkbox" /></div>
                    <div class="switch-row"><label for="optNotifyMinSec" data-i18n="lblNotifyMinSec">最小耗时阈值（秒）</label><input id="optNotifyMinSec" type="number" min="0" max="86400" style="width:100px" /></div>
                  </div>
                  <div class="subbox">
                    <h3 data-i18n="subEvents">触发事件</h3>
                    <div class="event-checks">
                      <label><input id="evtJobCompleted" type="checkbox" value="job_completed" /><span data-i18n="evtCompleted">job_completed（任务完成）</span></label>
                      <label><input id="evtJobFailed" type="checkbox" value="job_failed" /><span data-i18n="evtFailed">job_failed（任务失败/终止）</span></label>
                    </div>
                  </div>
                </div>
                <div class="subbox" id="webPushBox" style="margin-top:12px">
                  <div style="display:flex;justify-content:space-between;align-items:center;gap:10px;flex-wrap:wrap">
                    <div>
                      <h3 style="margin:0" data-i18n="subWebPush">浏览器离线推送（Web Push）</h3>
                      <div id="webPushStatus" style="font-size:12px;color:var(--muted);margin-top:4px" data-i18n="wpChecking">正在检查浏览器推送状态...</div>
                    </div>
                    <div class="actions">
                      <button class="btn primary small" id="btnWpSubscribe" onclick="subscribeWebPush()" data-i18n="btnWpSubscribe">开启浏览器推送</button>
                      <button class="btn small hide" id="btnWpUnsubscribe" onclick="unsubscribeWebPush()" data-i18n="btnWpUnsubscribe">取消订阅</button>
                      <button class="btn small" id="btnWpTest" onclick="testWebPush()" data-i18n="btnWpTest">测试浏览器推送</button>
                    </div>
                  </div>
                  <div style="font-size:12px;color:var(--muted);margin-top:8px;line-height:1.5" data-i18n="wpHint">需通过 HTTPS 打开控制台（或本机 localhost）；支持高危审批直达与后台任务完成提醒。Chrome 离线推送走 FCM（需代理），Edge / Firefox 通常直连可用，iOS Safari 需先添加到主屏幕。</div>
                </div>
                <div id="notifyChannels" class="channel-list"></div>
              </section>

              <section class="card">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secAuthNetTitle">鉴权与网络信息</h2>
                    <div class="sub" data-i18n="secAuthNetSub">当前网关监听地址、OAuth 2.1 状态与活跃会话摘要</div>
                  </div>
                </div>
                <div id="authNetInfo" class="kv-list"></div>
              </section>

              <section class="card">
                <div class="card-head">
                  <div>
                    <h2 data-i18n="secSecurityTitle">控制台安全与工作区信任</h2>
                    <div class="sub" data-i18n="secSecuritySub">控制面与数据面 Token 严格隔离；非回环访问始终需要管理员会话。</div>
                  </div>
                  <button class="btn primary small" onclick="saveSecuritySettings()" data-i18n="btnSaveSecurity">保存安全设置</button>
                </div>
                <div class="grid-2">
                  <div class="subbox">
                    <h3 data-i18n="subAccessControl">访问控制与工作区白名单</h3>
                    <div class="switch-row">
                      <label for="optRequireLoginOnLoopback" data-i18n="lblRequireLoopbackLogin">回环地址（127.0.0.1 / ::1）也强制登录</label>
                      <input id="optRequireLoginOnLoopback" type="checkbox" />
                    </div>
                    <div class="field" style="margin-top:8px">
                      <label for="optTrustedWorkspaceRoots" data-i18n="lblTrustedRoots">可信工作区根目录白名单（每行一个；非空时未信任目录跳过本地规则注入）</label>
                      <textarea id="optTrustedWorkspaceRoots" placeholder="e.g. ~/Projects" data-i18n-placeholder="phTrustedRoots"></textarea>
                    </div>
                    <div class="switch-row" style="margin-top:10px">
                      <label for="optEgressDlpEnabled" data-i18n="lblEgressDlp">启用敏感读取拦截与出站脱敏（关闭后允许自由读取密钥等文件）</label>
                      <input id="optEgressDlpEnabled" type="checkbox" />
                    </div>
                    <div class="field" style="margin-top:8px">
                      <label for="optSensitiveReadDenyPaths" data-i18n="lblDenyReadPaths">不可读取目录 / 路径规则（每行一个，支持目录前缀或通配符）</label>
                      <textarea id="optSensitiveReadDenyPaths" placeholder="~/.ssh&#10;*.vault" data-i18n-placeholder="phDenyReadPaths"></textarea>
                    </div>
                  </div>
                  <div class="subbox">
                    <h3 id="adminAccountHeading" data-i18n="subAdminAccount">管理员账号</h3>
                    <div id="adminSetupBox" class="hide" style="display:grid;gap:10px">
                      <div style="color:var(--muted);font-size:12px" data-i18n="adminSetupHint">尚未初始化单管理员账号。当前仅限本机回环免登；如需外网管理或开启回环登录，请先创建管理员密码。</div>
                      <div class="actions">
                        <button class="btn primary small" onclick="checkAdminAuth(true)" data-i18n="btnInitAdmin">初始化管理员账号</button>
                      </div>
                    </div>
                    <div id="adminPasswordBox" style="display:grid;gap:8px">
                      <div class="field"><label for="pwCurrent" data-i18n="lblCurrentPassword">当前密码</label><input id="pwCurrent" type="password" autocomplete="current-password" /></div>
                      <div class="field"><label for="pwNew" data-i18n="lblNewPassword">新密码（至少 8 位）</label><input id="pwNew" type="password" autocomplete="new-password" /></div>
                      <div class="actions">
                        <button class="btn small" onclick="changeAdminPassword()" data-i18n="btnUpdatePassword">更新密码</button>
                      </div>
                    </div>
                  </div>
                </div>
              </section>
            </div>
          </main>

          <div id="toast" class="toast"></div>

          <script>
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
                kpiCalls: '调用', kpiErrors: '错误', kpiTotalTok: '估算 Token', kpiSavedTok: '省下图像 Token', kpiSchemaTok: 'Schema 开销',
                secActiveGroupsTitle: '端点分组', secActiveGroupsSub: '点击复制地址', btnManageGroups: '管理分组',
                secRoutesAndWorkers: '上游与 Worker', secRoutesAndWorkersSub: '已挂载路由与本机 CLI', btnManageModels: '管理模型',
                subWorkerStatus: 'Worker CLI', subRoutes: '路由状态',
                secAuditTitle: '近期调用', secAuditSub: '最近记录',
                subRouteTok: '路由用量', secRouteTokSub: '按路径统计',
                secQuickConnectTitle: '首次接入引导（Gemini / Claude / Cursor）', secQuickConnectSub: '选择客户端复制对应 MCP 配置片段', btnCopySnippet: '复制配置',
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
                subSwitches: '开关', subTimeoutsRules: '超时与规则文件',
                lblHighRisk: '高危操作确认', lblDoubleEsc: '双击 Esc 急停',
                lblEdgeGlow: '边缘提示灯', lblCoachOverlay: '引导标注层',
                lblHoldMs: '点击驻留毫秒', lblRunCmdTimeout: '命令同步超时（毫秒）', lblWorkerTimeout: 'Worker 同步超时（毫秒）', lblWorkerBindingIdleTtl: 'Worker 会话绑定空闲 TTL（分钟）',
                lblGlobalRuleFiles: '全局规则文件', lblProtectedDirs: '受保护目录',
                secEnvTitle: '环境探测', loadingProbe: '加载中...', btnReprobe: '重新探测',
                subShell: '默认 Shell', subRuntime: '脚本运行时', subCli: 'CLI 工具', subTools: '加速工具',
                secNotifyTitle: '通知', secNotifySub: '凭据填写环境变量名',
                btnAddChannel: '+ 添加通道', btnTestAll: '测试全部', btnSaveNotify: '保存',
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
                adminSetupHint: '创建本地管理员账号，密码至少 8 位。',
                authSubLogin: '输入管理员账号和密码。',
                authTitleLogin: '管理员登录',
                btnCreateAndEdit: '创建并编辑', btnExportGroups: '导出分组', btnImportGroups: '导入分组',
                btnInitAdmin: '创建管理员', btnInitAdminShort: '初始化账号', btnLogin: '登录',
                btnSaveSecurity: '保存安全设置', btnSkipSetup: '暂不设置', btnUpdatePassword: '更新密码',
                btnUploadIcon: '上传图标', btnDelete: '删除',
                hdrImportGroups: '导入分组', hdrImportPools: '导入模型池',
                lblAutoRefresh: '自动刷新', lblCurrentPassword: '当前密码',
                lblIconFile: 'PNG 图标文件', lblIconName: '图标名称',
                lblImportGroupsReplace: '替换现有分组', lblImportPoolsReplace: '替换现有模型池',
                lblNewPassword: '新密码', lblPassword: '密码', lblPasswordConfirm: '确认密码',
                lblRequireLoopbackLogin: '本机访问也需要登录', lblTrustedRoots: '信任目录', lblEgressDlp: '启用敏感读取拦截与出站脱敏（关闭后可自由读取密钥）', lblDenyReadPaths: '不可读取目录 / 路径规则（每行一个）',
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
                secIconsSub: 'find_icon 用的 PNG 模板',
                secIconsTitle: '图标库',
                secLogsSub: '审计记录与网关输出',
                secLogsTitle: '日志',
                secSecuritySub: '管理员账号与目录白名单',
                secSecurityTitle: '安全',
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
                secQuickConnectTitle: 'Quick Connect (Gemini / Claude / Cursor)', secQuickConnectSub: 'Pick your client and copy the ready-to-use MCP config snippet', btnCopySnippet: 'Copy Snippet',
                thPath: 'Path', thName: 'Name', thModules: 'Modules', thStatus: 'Status', thMode: 'Mode', thTime: 'Time', thDetail: 'Duration / Error',
                thRoute: 'Route', thCalls: 'Calls', thIoTok: 'In / Out / Img', thSaved: 'Saved', thVersion: 'Version', thImpact: 'Missing Impact',
                secGroupsTitle: 'Dynamic Endpoint Groups', secGroupsSub: 'Create, edit, or delete custom /<slug> (and /<slug>/mcp) endpoints live without restart',
                btnNewGroup: '+ New Group', hdrCreateGroup: 'Create Group', lblGroupPath: 'Path (/slug)', lblGroupName: 'Display Name', lblGroupQuick: 'Preset',
                btnCreate: 'Create', btnCancel: 'Cancel', btnSave: 'Save', btnDelete: 'Delete', btnCopyUrl: 'Copy URL',
                secPoolsTitle: 'Custom Named Model Pools', secPoolsSub: 'coding / deep / free remain defaults; add/edit/reorder pools referenced by group allowedModelPools',
                btnNewPool: '+ New Pool', lblPoolName: 'Pool Name (a-z0-9_-)', lblPoolDesc: 'Description',
                secWorkersTitle: 'Connected CLI / Apps & Model Policy', secWorkersSub: 'Live model discovery, channel/model toggles, and 429 auto-skip',
                btnRefreshAllModels: 'Refresh All', btnFetchModels: 'Fetch Models', btnSaveWorkerPolicy: 'Save Policy',
                subUpstreamApps: 'Mounted Upstream Routes', subGlobalPatterns: 'Global Disabled Patterns (comma-separated)',
                globalPatternsHint: 'Supports exact match and * wildcards (case-insensitive); enforced server-side.',
                secStratTitle: 'StrategyCache v2 Decision Table', secStratSub: 'View ranking, demotions, and manual lockedMethod pin per (process, windowClass, controlType)',
                btnExportJson: 'Export JSON', btnImportJson: 'Import JSON', btnClearCache: 'Clear All',
                hdrImportStrategy: 'Import Strategy Rules JSON', lblImportReplace: 'Replace all existing rules (default: merge)', btnDoImport: 'Import',
                thWinSig: 'Process / Class / Control', thRanked: 'Ranked Methods', thStats: 'Stats', thPin: 'Manual Pin',
                secGeneralTitle: 'General & Runtime Settings', secGeneralSub: 'Persisted to runtime-settings.json and applied live', btnSaveSettings: 'Save Settings',
                subSwitches: 'Safety & Visual Toggles', subTimeoutsRules: 'Timeouts & Global Rule Files',
                lblHighRisk: 'High-Risk Approval Gate', lblDoubleEsc: 'Double-Esc Abort',
                lblEdgeGlow: 'EdgeGlowOverlay', lblCoachOverlay: 'CoachOverlay',
                lblHoldMs: 'Default Click Hold ms (0-500)', lblRunCmdTimeout: 'run_cmd default timeout (ms)', lblWorkerTimeout: 'dispatch_worker default timeout (ms)', lblWorkerBindingIdleTtl: 'Worker binding idle TTL (min)',
                lblGlobalRuleFiles: 'Global rule filenames (comma-separated)', lblProtectedDirs: 'Protected directories (one per line)',
                secEnvTitle: 'Environment Probe', loadingProbe: 'Loading probe report...', btnReprobe: 'Re-probe',
                subShell: 'Shell', subRuntime: 'Script Runtime', subCli: 'CLI Tools', subTools: 'Acceleration Tools',
                secNotifyTitle: 'Outbound Notifications', secNotifySub: 'toast / mcp / webhook / http adapters (secrets via CMCP_* / COMPUTER_MCP_NOTIFY_* env vars).',
                btnAddChannel: '+ Add Channel', btnTestAll: 'Test All', btnSaveNotify: 'Save Notifications',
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
                authSubLogin: 'Sign in with your administrator credentials to access the control plane.',
                authTitleLogin: 'Admin Login',
                btnCreateAndEdit: 'Create & Edit', btnExportGroups: 'Export Groups', btnImportGroups: 'Import Groups',
                btnInitAdmin: 'Create Admin', btnInitAdminShort: 'Init Account', btnLogin: 'Sign In',
                btnSaveSecurity: 'Save Security Settings', btnSkipSetup: 'Skip for Now', btnUpdatePassword: 'Update Password',
                btnUploadIcon: 'Upload Icon', btnDelete: 'Delete',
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
                secIconsTitle: 'Icon Library',
                secLogsSub: 'Inspect redacted local audit entries or gateway log tail with keyword filtering',
                secLogsTitle: 'Runtime & Audit Logs',
                secSecuritySub: 'Manage local admin account, loopback login enforcement, and trusted workspace roots',
                secSecurityTitle: 'Security & Access Control',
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

            let curLang = (localStorage.getItem('cmcp_lang') || ((navigator.language || '').toLowerCase().startsWith('zh') ? 'zh' : 'en'));
            if (!I18N[curLang]) curLang = 'zh';
            let curTab = 'overview';

            let curSettings = null;
            let curEnv = null;
            let curOverview = null;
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

            function t(k) { return (I18N[curLang] && I18N[curLang][k]) || (I18N.zh && I18N.zh[k]) || k; }
            function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c])); }
            function toast(msg) {
              const el = document.getElementById('toast');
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
                  btnAdminAuth.textContent = curAuthStatus.initialized ? '管理员登录' : '初始化管理员';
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
                document.getElementById('authTitle').textContent = authMode === 'setup' ? '初始化管理员账号' : 'ComputerMcp 管理员登录';
                document.getElementById('authSub').textContent = authMode === 'setup'
                  ? '首次使用请创建单管理员密码（PBKDF2-SHA256 哈希存储）。'
                  : '请输入管理员账号与密码以访问控制台（与 MCP Bearer Token 严格隔离）。';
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
            async function copyText(text) {
              try {
                await navigator.clipboard.writeText(text);
                toast(t('copiedText') + text);
              } catch {
                prompt(t('copyPrompt'), text);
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
              if (bl) bl.textContent = curLang === 'zh' ? 'EN' : '中文';
              if (curSettings) updateHeaderState();
            }
            function toggleLang() {
              curLang = curLang === 'zh' ? 'en' : 'zh';
              localStorage.setItem('cmcp_lang', curLang);
              applyI18n();
              renderApprovals();
              renderGroups();
              renderPools();
              renderWorkers();
              renderStrategyTable();
              renderIcons();
              if (curLogsData) renderLogs(curLogsData);
              renderJobs();
              renderSpawnedProcs();
            }
            function switchTab(name) {
              curTab = name;
              document.querySelectorAll('.tab-btn').forEach(b => b.classList.toggle('active', b.dataset.tab === name));
              document.querySelectorAll('.tab-pane').forEach(p => p.classList.toggle('active', p.id === 'pane-' + name));
              if (name === 'groups') loadGroups();
              if (name === 'models') loadWorkerOverview();
              if (name === 'strategy') { loadStrategy(); loadIcons(); }
              if (name === 'logs') loadLogs();
              if (name === 'jobs') refreshJobsPane();
              if (name === 'overview') { loadOverview(); loadAuditRecent(); loadApprovals(); }
            }

            function updateHeaderState() {
              const paused = !!curSettings?.paused;
              const dot = document.getElementById('hdrDot');
              const st = document.getElementById('hdrState');
              const bp = document.getElementById('btnPause');
              if (dot) dot.className = 'brand-dot' + (paused ? ' paused' : '');
              if (st) { st.textContent = paused ? t('statePaused') : t('stateRunning'); st.className = 'badge ' + (paused ? 'warn' : 'ok'); }
              if (bp) { bp.textContent = paused ? t('btnResume') : t('btnPause'); bp.className = 'btn ' + (paused ? 'primary' : 'warn'); }
            }

            // -------- Overview & Approvals & Audit --------
            function renderApprovals() {
              const pending = (curApprovals || []).filter(i => i && i.status === 'pending');
              const badge = document.getElementById('approvalPendingCount');
              const tabBadge = document.getElementById('tabApprovalBadge');
              if (badge) { badge.textContent = pending.length; badge.className = 'badge ' + (pending.length ? 'warn' : ''); }
              if (tabBadge) {
                tabBadge.textContent = pending.length;
                tabBadge.className = pending.length ? 'badge warn' : 'badge hide';
              }
              const tbody = document.querySelector('#approvalsTable tbody');
              if (!tbody) return;
              if (!pending.length) {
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
                  <td title="${esc(rawTarget)}"><code>${esc(preview)}</code></td>
                  <td class="muted">${esc(exp)}</td>
                  <td><div class="approval-actions">
                    <button class="btn primary small" onclick="decideApproval('${esc(item.id)}', true)">${esc(t('btnApprove'))}</button>
                    <button class="btn danger small" onclick="decideApproval('${esc(item.id)}', false)">${esc(t('btnDeny'))}</button>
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
              } catch (e) { toast(t('approvalFailed') + e.message); }
            }

            async function loadOverview() {
              try {
                const data = await api('/api/overview');
                curOverview = data;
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
                document.getElementById('metricsUpdated').textContent = t('updatedAt') + new Date().toLocaleTimeString();

                const groups = data.groups || [];
                const ovGrpBody = document.querySelector('#ovGroupsTable tbody');
                if (ovGrpBody) {
                  ovGrpBody.innerHTML = groups.map(g => {
                    const url = `${location.origin}${g.path}`;
                    const mods = (g.enabledModules || []).map(m => `<code>${esc(m)}</code>`).join(' ');
                    const st = g.enabled ? '<span class="badge ok">启用</span>' : '<span class="badge bad">禁用</span>';
                    const guard = g.safetyGuardEnabled === false ? ' <span class="badge bad">护栏关</span>' : '';
                    return `<tr>
                      <td><code>${esc(g.path)}</code></td>
                      <td>${esc(g.name)}</td>
                      <td>${mods || '-'}</td>
                      <td>${st}${guard}</td>
                      <td><button class="btn small" onclick="copyText('${esc(url)}')">${esc(t('btnCopyUrl'))}</button></td>
                    </tr>`;
                  }).join('') || '<tr><td colspan="5" class="muted">-</td></tr>';
                }

                const routes = Object.entries(health.routes || {});
                document.querySelector('#routesTable tbody').innerHTML = routes.map(([p, r]) =>
                  `<tr><td><code>${esc(p)}</code></td><td>${esc(r.id)}</td><td class="muted">${esc(r.mode)}</td><td><span class="badge ${r.state === 'connected' ? 'ok' : (r.state === 'disabled' ? 'warn' : 'bad')}">${esc(r.state)}</span></td></tr>`
                ).join('') || '<tr><td colspan="4" class="muted">无</td></tr>';

                const byRoute = Object.entries(tok.byRoute || {});
                document.querySelector('#routeTokTable tbody').innerHTML = byRoute.map(([p, r]) =>
                  `<tr><td><code>${esc(p)}</code></td><td>${r.calls ?? 0}</td><td class="muted">${r.inputTokens ?? 0} / ${r.outputTextTokens ?? 0} / ${r.outputImageTokens ?? 0}</td><td style="color:var(--ok)">${r.savedImageTokens ?? 0}</td></tr>`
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

            async function loadAuditRecent() {
              try {
                const data = await api('/api/audit/recent?limit=30');
                const badges = document.getElementById('auditSummaryBadges');
                if (badges) {
                  badges.innerHTML = `<span class="badge">总 ${data.total ?? 0}</span>` +
                    `<span class="badge ${(data.errors ?? 0) > 0 ? 'bad' : ''}">错 ${data.errors ?? 0}</span>` +
                    `<span class="badge ${(data.blocked ?? 0) > 0 ? 'warn' : ''}">拦 ${data.blocked ?? 0}</span>`;
                }
                const tbody = document.querySelector('#auditTable tbody');
                const items = data.items || [];
                tbody.innerHTML = items.length ? items.map(it => {
                  const tm = it.ts ? new Date(it.ts).toLocaleTimeString() : '-';
                  const detail = it.ok ? `${it.elapsedMs ?? 0}ms` : `${it.elapsedMs ?? 0}ms · ${it.error || 'error'}`;
                  return `<tr>
                    <td class="muted">${esc(tm)}</td>
                    <td><code>${esc(it.tool || '-')}</code></td>
                    <td><span class="badge ${it.ok ? 'ok' : 'bad'}">${it.ok ? 'OK' : 'ERR'}</span></td>
                    <td class="${it.ok ? 'muted' : ''}" style="${it.ok ? '' : 'color:#fca5a5'}">${esc(detail.slice(0, 120))}</td>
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
                full: ['file','search','shell','worker','gui','upstream'],
                code: ['file','search','shell','worker'],
                gui: ['gui'],
                readonly: ['file','search'],
              }[preset] || ['file','search','shell','worker','gui','upstream'];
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
                await loadOverview();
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
                await loadOverview();
              } catch (e) { toast('保存失败: ' + e.message); }
            }
            async function deleteGroup(path) {
              if (!confirm(`确认删除端点分组 ${path} ？`)) return;
              try {
                await api(`/api/groups/${encodeURIComponent(path.replace(/^\/+/, ''))}`, { method: 'DELETE' });
                toast(`已删除分组 ${path}`);
                await loadGroups();
                await loadOverview();
              } catch (e) { toast('删除失败: ' + e.message); }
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
                      <button class="btn small" onclick="copyText('${esc(fullUrl)}')">${esc(t('btnCopyUrl'))}</button>
                      <button class="btn primary small" onclick="saveGroup(${idx})">${esc(t('btnSave'))}</button>
                      ${isDefault ? '' : `<button class="btn danger small" onclick="deleteGroup('${esc(g.path)}')">${esc(t('btnDelete'))}</button>`}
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
              const knownCh = ['agy','dsh','opencode','claude'];
              wrap.innerHTML = (draftWorkerPolicy.tiers || []).map((pool, pIdx) => {
                const isDef = ['coding','deep','free'].includes(pool.name);
                const rows = (pool.targets || []).map((tg, tIdx) => `
                  <div class="target-row">
                    <select onchange="updatePoolTarget(${pIdx},${tIdx},'channel',this.value)">
                      ${knownCh.map(c => `<option value="${c}" ${tg.channel === c ? 'selected' : ''}>${c}</option>`).join('')}
                    </select>
                    <input type="text" value="${esc(tg.model || '')}" placeholder="默认模型（可留空）" oninput="updatePoolTarget(${pIdx},${tIdx},'model',this.value)" />
                    <button class="btn small" onclick="movePoolTarget(${pIdx},${tIdx},-1)" ${tIdx === 0 ? 'disabled' : ''}>↑</button>
                    <button class="btn small" onclick="movePoolTarget(${pIdx},${tIdx},1)" ${tIdx === pool.targets.length - 1 ? 'disabled' : ''}>↓</button>
                    <button class="btn danger small" onclick="removePoolTarget(${pIdx},${tIdx})">✕</button>
                  </div>`).join('');
                return `<div class="pool-card">
                  <div class="card-head" style="margin-bottom:0">
                    <div class="actions">
                      <code>${esc(pool.name)}</code>
                      <input type="text" value="${esc(pool.description || '')}" placeholder="池说明" style="width:180px" oninput="draftWorkerPolicy.tiers[${pIdx}].description = this.value" />
                      ${isDef ? '<span class="badge info">默认池</span>' : '<span class="badge">自定义</span>'}
                    </div>
                    <div class="actions">
                      <button class="btn small" onclick="addPoolTarget(${pIdx})">+ 添加候选</button>
                      <button class="btn primary small" onclick="savePool(${pIdx})">${esc(t('btnSave'))}</button>
                      <button class="btn danger small" onclick="deletePool(${pIdx})">${esc(t('btnDelete'))}</button>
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
                  const cls = !en ? 'bad' : (c.available ? 'ok' : 'warn');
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
                    <button class="btn small" onclick="refreshWorkerModels('${esc(ch)}')">${esc(t('btnFetchModels'))}</button>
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
              const methods = curStrategy.knownMethods || ['uia_invoke','uia_value','bg_message','physical_click','ocr_fallback'];
              document.getElementById('stratCount').textContent = `${items.length}/${all.length}`;
              const tbody = document.querySelector('#stratTable tbody');
              if (!items.length) {
                tbody.innerHTML = '<tr><td colspan="5" class="muted">暂无匹配的策略记录</td></tr>';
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
                  `<div><code>${esc(m)}</code> ${s.successes}/${s.failures} (${((s.emaSuccessRate ?? 0) * 100).toFixed(0)}%${s.consecutiveFailures >= 2 ? ' 降级' : ''})</div>`
                ).join('');
                const tStats = Object.entries(it.tiers || {}).map(([k, s]) =>
                  `<div><code>${esc(k)}</code> ${s.successes}/${s.failures}</div>`
                ).join('');
                const options = [`<option value="" ${!it.lockedMethod ? 'selected' : ''}>自动 (auto)</option>`]
                  .concat(methods.map(m => `<option value="${esc(m)}" ${it.lockedMethod && it.lockedMethod.toLowerCase() === m.toLowerCase() ? 'selected' : ''}>${esc(m)}</option>`))
                  .join('');
                return `<tr>
                  <td><div><code>${esc(it.processName || '*')}</code> · <code>${esc(it.windowClass || '*')}</code></div><div class="sub">${it.controlType ? `控件: <code>${esc(it.controlType)}</code>` : '窗口级'} · hold ${it.recommendedHoldMs ?? 35}ms</div></td>
                  <td><div class="chip-row">${rankedHtml || '-'}</div></td>
                  <td style="font-size:11px">${mStats || tStats || '-'}</td>
                  <td><select onchange="pinStrategy('${esc(it.key)}', this.value)">${options}</select></td>
                  <td><button class="btn danger small" onclick="resetStrategyEntry('${esc(it.key)}')">重置</button></td>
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
                `<tr><td><code>${esc(c.name)}</code></td><td><span class="badge ${c.available ? 'ok' : 'bad'}">${c.available ? '就绪' : '缺失'}</span></td><td class="muted">${esc(c.version || '-')}</td></tr>`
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
                    <select onchange="draftChannels[${idx}].type=this.value;renderNotifyChannels()">
                      <option value="toast" ${ch.type === 'toast' ? 'selected' : ''}>toast</option>
                      <option value="mcp" ${ch.type === 'mcp' ? 'selected' : ''}>mcp</option>
                      <option value="webhook" ${ch.type === 'webhook' ? 'selected' : ''}>webhook</option>
                      <option value="http" ${ch.type === 'http' ? 'selected' : ''}>http</option>
                    </select>
                    <button class="btn small" onclick="testChannel(${idx})">测试</button>
                    <button class="btn danger small" onclick="draftChannels.splice(${idx},1);renderNotifyChannels()">删除</button>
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
              } catch (e) { toast('更新失败: ' + e.message); }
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
              } catch (e) { toast('校验失败: ' + e.message); }
            }
            async function saveNotifySettings() {
              try { await quickPatch({ notifications: collectNotifications() }); } catch (e) { toast('校验失败: ' + e.message); }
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
                await Promise.all([loadOverview(), loadApprovals(), loadAuditRecent(), loadWorkerOverview(), loadGroups(), loadStrategy()]);
              } catch (e) { toast('加载失败: ' + e.message); }
            }

            applyI18n();
            refreshAll();
            setInterval(() => { if (!document.getElementById('authOverlay').classList.contains('hide')) return; loadOverview(); loadApprovals(); loadAuditRecent(); }, 5000);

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
            function renderLogs(data) {
              const source = data?.source || 'audit';
              const cnt = document.getElementById('logsCount');
              const auditWrap = document.getElementById('logsAuditWrap');
              const gwWrap = document.getElementById('logsGatewayWrap');
              if (cnt) cnt.textContent = String(data?.count ?? 0);
              if (source === 'gateway') {
                auditWrap?.classList.add('hide');
                gwWrap?.classList.remove('hide');
                const pre = document.getElementById('logsGatewayView');
                if (pre) {
                  const lines = Array.isArray(data?.lines) ? data.lines : [];
                  pre.textContent = lines.length ? lines.join('\n') : t('noLogs');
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
                const okVal = it.ok === true ? `<span class="badge ok">${esc(t('statusOk'))}</span>`
                  : (it.ok === false ? `<span class="badge err">${esc(t('statusErr'))}</span>`
                  : `<span class="badge">${esc(it.phase || '')}</span>`);
                const elapsed = it.elapsedMs != null ? `${it.elapsedMs}ms` : '-';
                return `<tr>
                  <td class="mono">${esc(ts)}</td>
                  <td class="mono">${esc(it.tool || it.event || '-')}</td>
                  <td>${esc(it.tier || '-')}</td>
                  <td class="mono">${esc(elapsed)}</td>
                  <td>${okVal}</td>
                  <td>${esc(it.origin || '-')}</td>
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
              document.getElementById('jobsSubBtnJobs')?.classList.toggle('primary', sub === 'jobs');
              document.getElementById('jobsSubBtnProcs')?.classList.toggle('primary', sub === 'procs');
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
                  ? `<button class="btn small danger" onclick="killJob('${esc(j.jobId)}')">${esc(t('btnKill'))}</button>`
                  : '';
                return `<tr>
                  <td class="mono">${esc(j.jobId)}</td>
                  <td class="mono" style="max-width:260px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;" title="${esc(j.label || '')}">${esc(j.label || '-')}</td>
                  <td><span class="badge ${jobStatusClass(st)}">${esc(jobStatusText(st))}</span></td>
                  <td class="mono" style="max-width:180px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;" title="${esc(j.cwd || '')}">${esc(j.cwd || '-')}</td>
                  <td class="mono">${esc(started)}</td>
                  <td style="white-space:nowrap;display:flex;gap:6px;">
                    <button class="btn small" onclick="loadJobDetail('${esc(j.jobId)}')">${esc(t('btnView'))}</button>
                    ${killBtn}
                  </td>
                </tr>`;
              }).join('');
            }
            async function loadJobDetail(jobId) {
              selectedJobId = jobId;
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
                  <td class="mono">${esc(p.pid)}</td>
                  <td class="mono">${esc(p.name || '-')}</td>
                  <td style="max-width:260px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;" title="${esc(p.windowTitle || '')}">${esc(p.windowTitle || '-')}</td>
                  <td class="mono">${esc(p.memoryMb)} MB</td>
                  <td class="mono">${esc(started)}</td>
                  <td><button class="btn small danger" onclick="killSpawnedProc(${Number(p.pid)})">${esc(t('btnEndProc'))}</button></td>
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
          </script>
        </body>
        </html>
        """;
}
