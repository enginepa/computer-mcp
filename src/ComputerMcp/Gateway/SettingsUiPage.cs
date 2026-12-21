// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

namespace ComputerMcp.Gateway;

/// <summary>
/// Embedded zero-CDN dark compact single-page settings &amp; telemetry console served at GET /ui.
/// </summary>
internal static class SettingsUiPage
{
    public const string Html = """
        <!doctype html>
        <html lang="zh-CN">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width,initial-scale=1" />
          <title>ComputerMcp 控制台</title>
          <style>
            :root {
              --bg: #0d1117;
              --panel: #161b22;
              --panel-2: #1c222b;
              --border: #30363d;
              --text: #e6edf3;
              --muted: #8b949e;
              --accent: #38bdf8;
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
              padding: 14px 20px;
              border-bottom: 1px solid var(--border);
              background: rgba(22, 27, 34, 0.92);
              position: sticky;
              top: 0;
              z-index: 10;
              backdrop-filter: blur(8px);
            }
            header h1 { margin: 0; font-size: 16px; font-weight: 600; display: flex; align-items: center; gap: 10px; }
            .badge {
              font-size: 11px;
              padding: 2px 8px;
              border-radius: 999px;
              border: 1px solid var(--border);
              color: var(--muted);
              font-family: var(--mono);
            }
            .badge.ok { color: var(--ok); border-color: rgba(63,185,80,.4); background: rgba(63,185,80,.1); }
            .badge.warn { color: var(--warn); border-color: rgba(210,153,34,.45); background: rgba(210,153,34,.12); }
            .badge.bad { color: var(--bad); border-color: rgba(248,81,73,.45); background: rgba(248,81,73,.12); }
            main { max-width: 1180px; margin: 0 auto; padding: 18px 20px 36px; display: grid; gap: 16px; }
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
            .card-head h2 { margin: 0; font-size: 14px; font-weight: 600; }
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
            .btn.primary { background: #0c4a6e; border-color: #0284c7; color: #e0f2fe; }
            .btn.danger { background: rgba(248,81,73,.14); border-color: rgba(248,81,73,.45); color: #ffb4ae; }
            .btn.small { padding: 3px 8px; font-size: 11px; }
            .grid-3 { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; }
            .grid-2 { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
            .kpi-grid { display: grid; grid-template-columns: repeat(5, minmax(0, 1fr)); gap: 10px; margin-bottom: 12px; }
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
            .subbox h3 { margin: 0 0 8px; font-size: 12px; color: var(--muted); text-transform: uppercase; letter-spacing: .04em; }
            .radio-list { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 10px; }
            .radio-pill {
              display: inline-flex; align-items: center; gap: 6px;
              padding: 5px 10px; border-radius: 7px; border: 1px solid var(--border);
              cursor: pointer; background: var(--panel);
            }
            .radio-pill.disabled { opacity: .42; cursor: not-allowed; }
            .radio-pill input { accent-color: var(--accent); margin: 0; }
            table { width: 100%; border-collapse: collapse; font-size: 12px; }
            th, td { text-align: left; padding: 6px 8px; border-bottom: 1px solid rgba(48,54,61,.7); vertical-align: top; }
            th { color: var(--muted); font-weight: 500; }
            tr:last-child td { border-bottom: none; }
            code { font-family: var(--mono); font-size: 11px; color: #93c5fd; background: rgba(56,189,248,.08); padding: 1px 4px; border-radius: 4px; }
            .kpi {
              background: var(--panel-2);
              border: 1px solid var(--border);
              border-radius: 8px;
              padding: 10px 12px;
            }
            .kpi .label { color: var(--muted); font-size: 11px; }
            .kpi .val { font-size: 20px; font-weight: 600; font-family: var(--mono); margin-top: 2px; }
            .kpi .val.ok { color: var(--ok); }
            .switch-row {
              display: flex; align-items: center; justify-content: space-between;
              padding: 6px 0; border-bottom: 1px solid rgba(48,54,61,.5);
              gap: 10px;
            }
            .switch-row:last-child { border-bottom: none; }
            .switch-row input[type="checkbox"] { width: 16px; height: 16px; accent-color: var(--accent); }
            input[type="number"], input[type="text"], select, textarea {
              background: var(--bg); color: var(--text); border: 1px solid var(--border);
              border-radius: 6px; padding: 5px 8px; font-family: var(--mono); font-size: 12px;
            }
            textarea { width: 100%; min-height: 70px; resize: vertical; }
            .channel-list { display: grid; gap: 10px; margin-top: 12px; }
            .channel-card {
              background: var(--panel-2);
              border: 1px solid var(--border);
              border-radius: 8px;
              padding: 12px;
              display: grid;
              gap: 8px;
            }
            .channel-head {
              display: flex;
              align-items: center;
              gap: 8px;
              flex-wrap: wrap;
            }
            .channel-head input[type="checkbox"] { width: 16px; height: 16px; accent-color: var(--accent); }
            .channel-fields {
              display: grid;
              grid-template-columns: repeat(3, minmax(0, 1fr));
              gap: 8px;
            }
            @media (max-width: 960px) {
              .channel-fields { grid-template-columns: 1fr; }
            }
            .field { display: grid; gap: 4px; }
            .field.span-2 { grid-column: span 2; }
            .field.span-3 { grid-column: span 3; }
            @media (max-width: 960px) {
              .field.span-2, .field.span-3 { grid-column: span 1; }
            }
            .field label { color: var(--muted); font-size: 11px; }
            .field input, .field select, .field textarea { width: 100%; }
            .event-checks { display: flex; gap: 14px; flex-wrap: wrap; align-items: center; }
            .event-checks label { display: inline-flex; align-items: center; gap: 6px; cursor: pointer; }
            .toast {
              position: fixed; right: 18px; bottom: 18px;
              background: #0c4a6e; border: 1px solid #38bdf8; color: #e0f2fe;
              padding: 8px 14px; border-radius: 8px; font-size: 12px;
              opacity: 0; pointer-events: none; transition: opacity .18s;
              max-width: 420px;
              word-break: break-word;
            }
            .toast.show { opacity: 1; }
            .muted { color: var(--muted); }
            .actions { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
          </style>
        </head>
        <body>
          <header>
            <h1>
              <span>ComputerMcp 控制台</span>
              <span id="hdrVersion" class="badge">v1.3.1</span>
              <span id="hdrIl" class="badge">IL</span>
              <span id="hdrState" class="badge ok">运行中</span>
            </h1>
            <div class="actions">
              <button id="btnPause" class="btn warn" onclick="togglePause()">暂停执行</button>
              <button class="btn" onclick="refreshAll()">刷新状态</button>
            </div>
          </header>

          <main>
            <!-- Section 1: 3-Layer Environment -->
            <section class="card">
              <div class="card-head">
                <div>
                  <h2>环境三层面板（Shell / CLI / Tools）</h2>
                  <div id="envSummary" class="sub">正在加载探测结果...</div>
                </div>
                <button class="btn primary" onclick="refreshEnv()">重新探测</button>
              </div>
              <div class="grid-3">
                <div class="subbox">
                  <h3>Shell (sh 执行载体)</h3>
                  <div id="shellRadios" class="radio-list"></div>
                  <h3>首选脚本运行时</h3>
                  <div id="runtimeRadios" class="radio-list"></div>
                  <div class="sub">切换后立即热生效，缺失项已自动灰显。</div>
                </div>
                <div class="subbox">
                  <h3>CLI (能力工具 / Worker 池)</h3>
                  <div id="workerPools" class="sub" style="margin-bottom:6px"></div>
                  <table id="cliTable"><thead><tr><th>名称</th><th>状态</th><th>版本</th></tr></thead><tbody></tbody></table>
                </div>
                <div class="subbox">
                  <h3>Tools (加速工具与降级影响)</h3>
                  <table id="toolsTable"><thead><tr><th>工具</th><th>状态</th><th>缺失影响 / 安装</th></tr></thead><tbody></tbody></table>
                </div>
              </div>
            </section>

            <!-- Section 2: Safety, Visuals & StrategyCache -->
            <section class="card">
              <div class="card-head">
                <div>
                  <h2>安全与视觉设置 + StrategyCache</h2>
                  <div class="sub">修改立即持久化至 runtime-settings.json 并内存热生效</div>
                </div>
                <button class="btn primary" onclick="saveSettings()">保存设置</button>
              </div>
              <div class="grid-2">
                <div class="subbox">
                  <h3>运行开关</h3>
                  <div class="switch-row"><label for="optHighRisk">高危确认门禁（HKLM / 防火墙 / 递归删除）</label><input id="optHighRisk" type="checkbox" /></div>
                  <div class="switch-row"><label for="optDoubleEsc">双击 Esc 全局急停（run_steps / wait_for_ui）</label><input id="optDoubleEsc" type="checkbox" /></div>
                  <div class="switch-row"><label for="optEdgeGlow">边缘呼吸灯（EdgeGlowOverlay）</label><input id="optEdgeGlow" type="checkbox" /></div>
                  <div class="switch-row"><label for="optCoachOverlay">引导标注浮层（CoachOverlay）</label><input id="optCoachOverlay" type="checkbox" /></div>
                  <div class="switch-row"><label for="optHoldMs">默认点击驻留 holdMs (0-500)</label><input id="optHoldMs" type="number" min="0" max="500" style="width:90px" /></div>
                  <div style="margin-top:10px">
                    <div class="sub" style="margin-bottom:4px">受保护目录（每行一个路径，阻止写入/删除）：</div>
                    <textarea id="optProtectedDirs" placeholder="例如: C:\Data\Important"></textarea>
                  </div>
                </div>
                <div class="subbox">
                  <div class="card-head" style="margin-bottom:8px">
                    <h3 style="margin:0">StrategyCache 策略缓存 (<span id="stratCount">0</span>)</h3>
                    <button class="btn danger small" onclick="clearStrategyCache()">一键清空</button>
                  </div>
                  <div style="max-height:240px;overflow:auto">
                    <table id="stratTable"><thead><tr><th>窗口特征</th><th>holdMs</th><th>层级统计</th></tr></thead><tbody></tbody></table>
                  </div>
                </div>
              </div>
            </section>

            <!-- Section 2b: Multi-Channel Outbound Notifications -->
            <section class="card">
              <div class="card-head">
                <div>
                  <h2>多通道出站通知</h2>
                  <div class="sub">支持 toast / mcp / webhook / http 适配器。凭据仅填写环境变量名（authEnv）或在请求头中使用 env:VAR_NAME。</div>
                </div>
                <div class="actions">
                  <button class="btn" onclick="addNotifyChannel()">+ 添加通道</button>
                  <button class="btn" onclick="sendTestNotifyAll()">测试全部启用</button>
                  <button class="btn primary" onclick="saveNotifySettings()">保存通知设置</button>
                </div>
              </div>
              <div class="grid-2">
                <div class="subbox">
                  <div class="switch-row"><label for="optNotifyEnabled">启用自动出站通知</label><input id="optNotifyEnabled" type="checkbox" /></div>
                  <div class="switch-row"><label for="optNotifyMinSec">最小耗时阈值（秒，0-86400）</label><input id="optNotifyMinSec" type="number" min="0" max="86400" style="width:100px" /></div>
                </div>
                <div class="subbox">
                  <h3>触发事件</h3>
                  <div class="event-checks">
                    <label><input id="evtJobCompleted" type="checkbox" value="job_completed" /><span>job_completed（任务完成）</span></label>
                    <label><input id="evtJobFailed" type="checkbox" value="job_failed" /><span>job_failed（任务失败/终止）</span></label>
                  </div>
                  <div class="sub" style="margin-top:8px">通道列表为空或全部禁用时静默跳过，不会回退到任何默认外部路由。</div>
                </div>
              </div>
              <div id="notifyChannels" class="channel-list"></div>
            </section>

            <!-- Section 3: Token & Route Monitoring -->
            <section class="card">
              <div class="card-head">
                <div>
                  <h2>Token 与路由监控</h2>
                  <div class="sub">聚合 /metrics/tokens 与各上游路由实时状态</div>
                </div>
                <span id="metricsUpdated" class="sub"></span>
              </div>
              <div class="kpi-grid">
                <div class="kpi"><div class="label">累计调用</div><div id="kpiCalls" class="val">0</div></div>
                <div class="kpi"><div class="label">错误数</div><div id="kpiErrors" class="val">0</div></div>
                <div class="kpi"><div class="label">估算总 Token</div><div id="kpiTotalTok" class="val">0</div></div>
                <div class="kpi"><div class="label">省下图像 Token</div><div id="kpiSavedTok" class="val ok">0</div></div>
                <div class="kpi"><div class="label">Schema 静态开销</div><div id="kpiSchemaTok" class="val">0</div></div>
              </div>
              <div class="grid-2">
                <div class="subbox">
                  <h3>路由健康状态</h3>
                  <table id="routesTable"><thead><tr><th>路径</th><th>ID</th><th>模式</th><th>状态</th></tr></thead><tbody></tbody></table>
                </div>
                <div class="subbox">
                  <h3>按路由 Token 统计</h3>
                  <table id="routeTokTable"><thead><tr><th>路由</th><th>调用</th><th>入 / 出 / 图像</th><th>省流</th></tr></thead><tbody></tbody></table>
                </div>
              </div>
            </section>
          </main>

          <div id="toast" class="toast"></div>

          <script>
            let curSettings = null;
            let curEnv = null;
            let draftChannels = [];

            function toast(msg) {
              const el = document.getElementById('toast');
              el.textContent = msg;
              el.classList.add('show');
              clearTimeout(window.__t);
              window.__t = setTimeout(() => el.classList.remove('show'), 2800);
            }

            async function api(path, opts = {}) {
              const res = await fetch(path, {
                headers: { 'Content-Type': 'application/json', ...(opts.headers || {}) },
                ...opts
              });
              if (!res.ok) {
                const txt = await res.text();
                throw new Error(`${res.status} ${txt || res.statusText}`);
              }
              return res.json();
            }

            function esc(s) {
              return String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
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

            function renderEnv() {
              if (!curEnv) return;
              document.getElementById('envSummary').textContent = curEnv.compactSummary || '';

              const shWrap = document.getElementById('shellRadios');
              const activeSh = curSettings?.defaultShell || 'bash';
              shWrap.innerHTML = (curEnv.shells || []).map(s => {
                const dis = !s.available;
                const chk = s.name === activeSh ? 'checked' : '';
                return `<label class="radio-pill ${dis ? 'disabled' : ''}" title="${esc(s.path || s.label)}">
                  <input type="radio" name="defShell" value="${esc(s.name)}" ${chk} ${dis ? 'disabled' : ''} onchange="quickPatch({defaultShell:'${esc(s.name)}'})" />
                  <span>${esc(s.name)}</span>
                </label>`;
              }).join('');

              const rtWrap = document.getElementById('runtimeRadios');
              const activeRt = curSettings?.preferredScriptRuntime || 'python';
              rtWrap.innerHTML = (curEnv.scriptRuntimes || []).map(r => {
                const dis = !r.available;
                const chk = r.name === activeRt ? 'checked' : '';
                return `<label class="radio-pill ${dis ? 'disabled' : ''}" title="${esc(r.path || r.label)}">
                  <input type="radio" name="defRt" value="${esc(r.name)}" ${chk} ${dis ? 'disabled' : ''} onchange="quickPatch({preferredScriptRuntime:'${esc(r.name)}'})" />
                  <span>${esc(r.name)}</span>
                </label>`;
              }).join('');

              const pools = curEnv.availableWorkerPools || [];
              document.getElementById('workerPools').innerHTML = `可用 Worker 池: ${pools.length ? pools.map(p => `<code>${esc(p)}</code>`).join(' ') : '<span class="muted">无</span>'}`;

              document.querySelector('#cliTable tbody').innerHTML = (curEnv.clis || []).map(c =>
                `<tr>
                  <td><code>${esc(c.name)}</code></td>
                  <td><span class="badge ${c.available ? 'ok' : 'bad'}">${c.available ? '就绪' : '缺失'}</span></td>
                  <td class="muted">${esc(c.version || '-')}</td>
                </tr>`
              ).join('');

              document.querySelector('#toolsTable tbody').innerHTML = (curEnv.tools || []).map(t => {
                const extra = t.available
                  ? `<span class="muted">${esc(t.version || '可用')}</span>`
                  : `<div class="muted">${esc(t.impactWhenMissing)}</div>
                     <div style="margin-top:4px;display:flex;gap:6px;flex-wrap:wrap">
                       <button class="btn small" onclick="copyText('${esc(t.scoopInstall)}')">复制 scoop</button>
                       <button class="btn small" onclick="copyText('${esc(t.wingetInstall)}')">复制 winget</button>
                     </div>`;
                return `<tr>
                  <td><code>${esc(t.name)}</code></td>
                  <td><span class="badge ${t.available ? 'ok' : 'warn'}">${t.available ? '就绪' : '缺失'}</span></td>
                  <td>${extra}</td>
                </tr>`;
              }).join('');
            }

            function renderNotifyChannels() {
              const container = document.getElementById('notifyChannels');
              if (!draftChannels.length) {
                container.innerHTML = '<div class="subbox muted">暂无通知通道。点击「+ 添加通道」可新增 toast / mcp / webhook / http 通道。</div>';
                return;
              }

              container.innerHTML = draftChannels.map((ch, idx) => {
                let extraFields = '';
                if (ch.type === 'toast') {
                  extraFields = `<div class="sub">使用本机托盘气泡提醒（无托盘模式下自动降级为日志）。</div>`;
                } else if (ch.type === 'mcp') {
                  extraFields = `
                    <div class="channel-fields">
                      <div class="field"><label>上游路由 (route)</label><input type="text" value="${esc(ch.route)}" placeholder="upstream-a" oninput="updateChannelField(${idx},'route',this.value)" /></div>
                      <div class="field span-2"><label>工具名 (toolName)</label><input type="text" value="${esc(ch.toolName)}" placeholder="notify_tool" oninput="updateChannelField(${idx},'toolName',this.value)" /></div>
                      <div class="field span-3"><label>参数 JSON 模板 (argsTemplate，留空默认 {"title","text"})</label><textarea placeholder='{"title":"{{title}}","text":"{{text}}"}' oninput="updateChannelField(${idx},'argsTemplate',this.value)">${esc(ch.argsTemplate)}</textarea></div>
                    </div>`;
                } else {
                  extraFields = `
                    <div class="channel-fields">
                      <div class="field span-2"><label>目标 URL</label><input type="text" value="${esc(ch.url)}" placeholder="https://hooks.example.test/notify" oninput="updateChannelField(${idx},'url',this.value)" /></div>
                      <div class="field"><label>方法</label>
                        <select onchange="updateChannelField(${idx},'method',this.value)">
                          <option value="POST" ${ch.method === 'POST' ? 'selected' : ''}>POST</option>
                          <option value="PUT" ${ch.method === 'PUT' ? 'selected' : ''}>PUT</option>
                        </select>
                      </div>
                      <div class="field"><label>鉴权头名 (authHeaderName)</label><input type="text" value="${esc(ch.authHeaderName)}" placeholder="Authorization" oninput="updateChannelField(${idx},'authHeaderName',this.value)" /></div>
                      <div class="field"><label>凭据环境变量 (authEnv)</label><input type="text" value="${esc(ch.authEnv)}" placeholder="NOTIFY_API_TOKEN" oninput="updateChannelField(${idx},'authEnv',this.value)" /></div>
                      <div class="field"><label>鉴权前缀 (authPrefix)</label><input type="text" value="${esc(ch.authPrefix)}" placeholder="Bearer" oninput="updateChannelField(${idx},'authPrefix',this.value)" /></div>
                      <div class="field span-3"><label>自定义请求头 JSON（值支持 env:VAR_NAME）</label><textarea placeholder='{"X-Source":"computer-mcp","X-Key":"env:CUSTOM_KEY"}' oninput="updateChannelField(${idx},'headersText',this.value)">${esc(ch.headersText)}</textarea></div>
                      <div class="field span-3"><label>请求体 JSON 模板 (bodyTemplate，留空含 title/text/event/status/jobLabel/elapsedSec/exitCode)</label><textarea placeholder='{"title":"{{title}}","text":"{{text}}","event":"{{event}}"}' oninput="updateChannelField(${idx},'bodyTemplate',this.value)">${esc(ch.bodyTemplate)}</textarea></div>
                    </div>`;
                }

                return `<div class="channel-card">
                  <div class="channel-head">
                    <input type="checkbox" ${ch.enabled ? 'checked' : ''} onchange="updateChannelField(${idx},'enabled',this.checked)" title="启用/禁用" />
                    <input type="text" value="${esc(ch.id)}" placeholder="通道 ID" style="width:150px" oninput="updateChannelField(${idx},'id',this.value)" />
                    <input type="text" value="${esc(ch.name)}" placeholder="显示名称" style="width:180px" oninput="updateChannelField(${idx},'name',this.value)" />
                    <select onchange="changeChannelType(${idx},this.value)">
                      <option value="toast" ${ch.type === 'toast' ? 'selected' : ''}>toast</option>
                      <option value="mcp" ${ch.type === 'mcp' ? 'selected' : ''}>mcp</option>
                      <option value="webhook" ${ch.type === 'webhook' ? 'selected' : ''}>webhook</option>
                      <option value="http" ${ch.type === 'http' ? 'selected' : ''}>http</option>
                    </select>
                    <button class="btn small" onclick="testChannel(${idx})">测试</button>
                    <button class="btn danger small" onclick="removeNotifyChannel(${idx})">删除</button>
                  </div>
                  ${extraFields}
                </div>`;
              }).join('');
            }

            function updateChannelField(idx, field, val) {
              if (!draftChannels[idx]) return;
              draftChannels[idx][field] = val;
            }

            function changeChannelType(idx, nextType) {
              if (!draftChannels[idx]) return;
              draftChannels[idx].type = nextType;
              renderNotifyChannels();
            }

            function addNotifyChannel() {
              const n = draftChannels.length + 1;
              draftChannels.push(cloneChannel({
                id: `webhook-${n}`,
                name: `通知通道 ${n}`,
                type: 'webhook',
                enabled: true,
                method: 'POST'
              }));
              renderNotifyChannels();
            }

            function removeNotifyChannel(idx) {
              draftChannels.splice(idx, 1);
              renderNotifyChannels();
            }

            function collectNotifications() {
              const rawMin = document.getElementById('optNotifyMinSec').value;
              const events = [];
              if (document.getElementById('evtJobCompleted').checked) events.push('job_completed');
              if (document.getElementById('evtJobFailed').checked) events.push('job_failed');

              const channels = draftChannels.map((ch, idx) => {
                let headers = {};
                const rawHeaders = (ch.headersText || '').trim();
                if (rawHeaders) {
                  let parsed;
                  try {
                    parsed = JSON.parse(rawHeaders);
                  } catch (e) {
                    throw new Error(`通道 #${idx + 1} (${ch.id || ch.type}) 请求头不是合法 JSON`);
                  }
                  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
                    throw new Error(`通道 #${idx + 1} (${ch.id || ch.type}) 请求头必须是 JSON 对象`);
                  }
                  headers = Object.fromEntries(Object.entries(parsed).map(([k, v]) => [String(k), String(v ?? '')]));
                }

                return {
                  id: (ch.id || '').trim(),
                  name: (ch.name || '').trim(),
                  type: ch.type,
                  enabled: !!ch.enabled,
                  route: (ch.route || '').trim(),
                  toolName: (ch.toolName || '').trim(),
                  argsTemplate: (ch.argsTemplate || '').trim(),
                  url: (ch.url || '').trim(),
                  method: ch.method || 'POST',
                  authHeaderName: (ch.authHeaderName || '').trim(),
                  authEnv: (ch.authEnv || '').trim(),
                  authPrefix: (ch.authPrefix || '').trim(),
                  headers,
                  bodyTemplate: (ch.bodyTemplate || '').trim()
                };
              });

              return {
                enabled: document.getElementById('optNotifyEnabled').checked,
                minElapsedSec: rawMin === '' ? 20 : Number(rawMin),
                events,
                channels
              };
            }

            function renderSettings() {
              if (!curSettings) return;
              document.getElementById('optHighRisk').checked = !!curSettings.highRiskConfirmEnabled;
              document.getElementById('optDoubleEsc').checked = !!curSettings.doubleEscStopEnabled;
              document.getElementById('optEdgeGlow').checked = !!curSettings.edgeGlowEnabled;
              document.getElementById('optCoachOverlay').checked = !!curSettings.coachOverlayEnabled;
              document.getElementById('optHoldMs').value = curSettings.defaultClickHoldMs ?? 35;
              document.getElementById('optProtectedDirs').value = (curSettings.protectedDirectories || []).join('\n');

              const notif = curSettings.notifications || {};
              document.getElementById('optNotifyEnabled').checked = notif.enabled !== false;
              document.getElementById('optNotifyMinSec').value = notif.minElapsedSec ?? 20;
              const evts = (notif.events || []).map(x => String(x).toLowerCase());
              document.getElementById('evtJobCompleted').checked = evts.includes('job_completed');
              document.getElementById('evtJobFailed').checked = evts.includes('job_failed');
              draftChannels = (notif.channels || []).map(cloneChannel);
              renderNotifyChannels();

              const paused = !!curSettings.paused;
              const hdrState = document.getElementById('hdrState');
              hdrState.textContent = paused ? '已暂停' : '运行中';
              hdrState.className = 'badge ' + (paused ? 'warn' : 'ok');
              const btnPause = document.getElementById('btnPause');
              btnPause.textContent = paused ? '恢复执行' : '暂停执行';
              btnPause.className = 'btn ' + (paused ? 'primary' : 'warn');
            }

            async function copyText(t) {
              try {
                await navigator.clipboard.writeText(t);
                toast('已复制: ' + t);
              } catch {
                prompt('请手动复制安装命令:', t);
              }
            }

            async function quickPatch(patch) {
              try {
                curSettings = await api('/api/settings', { method: 'POST', body: JSON.stringify(patch) });
                renderSettings();
                renderEnv();
                toast('已热生效');
              } catch (e) {
                toast('更新失败: ' + e.message);
              }
            }

            async function togglePause() {
              await quickPatch({ paused: !(curSettings?.paused) });
            }

            async function saveSettings() {
              try {
                const dirs = document.getElementById('optProtectedDirs').value
                  .split(/\r?\n/).map(x => x.trim()).filter(Boolean);
                const patch = {
                  highRiskConfirmEnabled: document.getElementById('optHighRisk').checked,
                  doubleEscStopEnabled: document.getElementById('optDoubleEsc').checked,
                  edgeGlowEnabled: document.getElementById('optEdgeGlow').checked,
                  coachOverlayEnabled: document.getElementById('optCoachOverlay').checked,
                  defaultClickHoldMs: Number(document.getElementById('optHoldMs').value || 35),
                  protectedDirectories: dirs,
                  notifications: collectNotifications()
                };
                await quickPatch(patch);
              } catch (e) {
                toast('校验失败: ' + e.message);
              }
            }

            async function saveNotifySettings() {
              try {
                await quickPatch({ notifications: collectNotifications() });
              } catch (e) {
                toast('校验失败: ' + e.message);
              }
            }

            function summarizeNotifyResult(data) {
              const rows = (data.results || []).map(r => `${r.channelId}:${r.ok ? 'ok' : (r.error || 'err')}`);
              return `dispatched=${data.dispatched ?? 0}` + (rows.length ? ` (${rows.join(', ')})` : '');
            }

            async function sendTestNotifyAll() {
              try {
                const res = await fetch('/api/notify', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify({
                    title: 'ComputerMcp 测试通知',
                    text: '多通道通知连通性测试（来自 /ui 控制台）',
                    event: 'manual'
                  })
                });
                const data = await res.json();
                toast((data.ok ? '测试完成：' : '部分/全部失败：') + summarizeNotifyResult(data));
              } catch (e) {
                toast('发送失败: ' + e.message);
              }
            }

            async function testChannel(idx) {
              const ch = draftChannels[idx];
              if (!ch || !(ch.id || '').trim()) {
                toast('请先填写通道 ID 并保存通知设置');
                return;
              }
              try {
                const res = await fetch('/api/notify', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify({
                    title: 'ComputerMcp 测试通知',
                    text: `通道 ${ch.id.trim()} 连通性测试（来自 /ui 控制台）`,
                    channelId: ch.id.trim(),
                    event: 'manual'
                  })
                });
                const data = await res.json();
                if (res.status === 404) {
                  toast('未找到已保存通道，请先点击「保存通知设置」后再测试');
                  return;
                }
                toast((data.ok ? '测试成功：' : '测试失败：') + summarizeNotifyResult(data));
              } catch (e) {
                toast('发送失败: ' + e.message);
              }
            }

            async function refreshEnv() {
              try {
                curEnv = await api('/api/env/refresh', { method: 'POST' });
                renderEnv();
                toast('环境已重新探测');
              } catch (e) {
                toast('探测失败: ' + e.message);
              }
            }

            async function loadStrategyCache() {
              const data = await api('/api/strategy-cache');
              const entries = Object.entries(data.profiles || {});
              document.getElementById('stratCount').textContent = entries.length;
              const tbody = document.querySelector('#stratTable tbody');
              if (!entries.length) {
                tbody.innerHTML = '<tr><td colspan="3" class="muted">暂无缓存条目</td></tr>';
                return;
              }
              tbody.innerHTML = entries.map(([key, p]) => {
                const tiers = Object.entries(p.tiers || {}).map(([t, s]) =>
                  `<code>${esc(t)}</code> ${s.successes}/${s.failures} (${(s.emaSuccessRate * 100).toFixed(0)}%)`
                ).join(' ');
                return `<tr><td><code>${esc(key)}</code></td><td>${p.recommendedHoldMs ?? 35}ms</td><td>${tiers || '-'}</td></tr>`;
              }).join('');
            }

            async function clearStrategyCache() {
              try {
                await api('/api/strategy-cache', { method: 'DELETE' });
                await loadStrategyCache();
                toast('StrategyCache 已清空');
              } catch (e) {
                toast('清空失败: ' + e.message);
              }
            }

            async function loadOverview() {
              const data = await api('/api/overview');
              const health = data.health || {};
              const tok = data.tokens || {};
              const totals = tok.totals || {};
              const schema = tok.schemaOverhead || {};

              document.getElementById('hdrVersion').textContent = 'v' + (health.version || '1.3.1');
              const il = document.getElementById('hdrIl');
              il.textContent = data.elevated ? 'High-IL' : 'Medium-IL';
              il.className = 'badge ' + (data.elevated ? 'warn' : 'ok');

              document.getElementById('kpiCalls').textContent = totals.calls ?? 0;
              document.getElementById('kpiErrors').textContent = totals.errors ?? 0;
              document.getElementById('kpiTotalTok').textContent = totals.totalTokens ?? 0;
              document.getElementById('kpiSavedTok').textContent = totals.savedImageTokens ?? 0;
              document.getElementById('kpiSchemaTok').textContent = `${schema.totalEstimatedTokens ?? 0} (${schema.context200kPercent ?? 0}%)`;
              document.getElementById('metricsUpdated').textContent = '更新于 ' + new Date().toLocaleTimeString();

              const routes = Object.entries(health.routes || {});
              document.querySelector('#routesTable tbody').innerHTML = routes.map(([p, r]) =>
                `<tr>
                  <td><code>${esc(p)}</code></td>
                  <td>${esc(r.id)}</td>
                  <td class="muted">${esc(r.mode)}</td>
                  <td><span class="badge ${r.state === 'connected' ? 'ok' : 'bad'}">${esc(r.state)}</span></td>
                </tr>`
              ).join('') || '<tr><td colspan="4" class="muted">无</td></tr>';

              const byRoute = Object.entries(tok.byRoute || {});
              document.querySelector('#routeTokTable tbody').innerHTML = byRoute.map(([p, r]) =>
                `<tr>
                  <td><code>${esc(p)}</code></td>
                  <td>${r.calls ?? 0}</td>
                  <td class="muted">${r.inputTokens ?? 0} / ${r.outputTextTokens ?? 0} / ${r.outputImageTokens ?? 0}</td>
                  <td style="color:var(--ok)">${r.savedImageTokens ?? 0}</td>
                </tr>`
              ).join('') || '<tr><td colspan="4" class="muted">暂无调用</td></tr>';
            }

            async function refreshAll() {
              try {
                const [settings, env] = await Promise.all([api('/api/settings'), api('/api/env')]);
                curSettings = settings;
                curEnv = env;
                renderSettings();
                renderEnv();
                await Promise.all([loadStrategyCache(), loadOverview()]);
              } catch (e) {
                toast('加载失败: ' + e.message);
              }
            }

            refreshAll();
            setInterval(loadOverview, 5000);
          </script>
        </body>
        </html>
        """;
}
