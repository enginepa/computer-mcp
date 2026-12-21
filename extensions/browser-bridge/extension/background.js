// ComputerMcp Browser Bridge — MV3 Service Worker (Non-CDP)

const DEFAULT_CONFIG = {
  port: 18923,
  token: "",
  enabled: true,
  readOnly: false,
  denylist: [
    "1password.com",
    "bitwarden.com",
    "lastpass.com",
    "alipay.com",
    "icbc.com.cn",
    "cmbchina.com",
    "ccb.com",
    "abchina.com",
    "bankofchina.com",
    "paypal.com"
  ]
};

let config = { ...DEFAULT_CONFIG };
let ws = null;
let wsState = "disconnected"; // disconnected | connecting | connected | auth_error
let lastError = "";
let reconnectTimer = null;
let pingTimer = null;
let reconnectDelayMs = 1500;

const MUTATING_ACTIONS = new Set([
  "click",
  "type",
  "select_option",
  "press_key",
  "open_tab",
  "navigate",
  "close_tab"
]);

const AI_TAB_GROUP_TITLE = "ComputerMcp";
let aiTabGroupId = null;

async function loadConfig() {
  const stored = await chrome.storage.local.get(["port", "token", "enabled", "readOnly", "denylist"]);
  let token = typeof stored.token === "string" ? stored.token.trim() : "";
  let port = Number(stored.port) || DEFAULT_CONFIG.port;
  if (!token) {
    try {
      const resp = await fetch(chrome.runtime.getURL("local-config.json"));
      if (resp.ok) {
        const localCfg = await resp.json();
        if (localCfg && typeof localCfg.token === "string" && localCfg.token.trim()) {
          token = localCfg.token.trim();
          if (Number(localCfg.port)) port = Number(localCfg.port);
          await chrome.storage.local.set({ port, token });
        }
      }
    } catch {
      // optional local-config.json not present
    }
  }
  config = {
    port,
    token,
    enabled: stored.enabled !== undefined ? Boolean(stored.enabled) : true,
    readOnly: Boolean(stored.readOnly),
    denylist: Array.isArray(stored.denylist) ? stored.denylist : [...DEFAULT_CONFIG.denylist]
  };
  updateBadge();
}

function updateBadge() {
  if (!config.enabled) {
    chrome.action.setBadgeText({ text: "OFF" });
    chrome.action.setBadgeBackgroundColor({ color: "#6b7280" });
    return;
  }
  if (wsState === "connected") {
    if (config.readOnly) {
      chrome.action.setBadgeText({ text: "RO" });
      chrome.action.setBadgeBackgroundColor({ color: "#2563eb" });
    } else {
      chrome.action.setBadgeText({ text: "ON" });
      chrome.action.setBadgeBackgroundColor({ color: "#16a34a" });
    }
  } else if (wsState === "auth_error") {
    chrome.action.setBadgeText({ text: "KEY" });
    chrome.action.setBadgeBackgroundColor({ color: "#dc2626" });
  } else {
    chrome.action.setBadgeText({ text: "..." });
    chrome.action.setBadgeBackgroundColor({ color: "#d97706" });
  }
}

function isDeniedUrl(urlStr) {
  if (!urlStr) return true;
  if (
    urlStr.startsWith("chrome://") ||
    urlStr.startsWith("edge://") ||
    urlStr.startsWith("about:") ||
    urlStr.startsWith("chrome-extension://") ||
    urlStr.startsWith("extension://")
  ) {
    return true;
  }
  try {
    const u = new URL(urlStr);
    const host = u.hostname.toLowerCase();
    for (const entry of config.denylist) {
      const d = String(entry || "").trim().toLowerCase();
      if (!d) continue;
      if (host === d || host.endsWith("." + d)) return true;
    }
  } catch {
    return false;
  }
  return false;
}

function scheduleReconnect() {
  if (reconnectTimer) clearTimeout(reconnectTimer);
  if (!config.enabled || !config.token) return;
  reconnectTimer = setTimeout(() => {
    reconnectTimer = null;
    connect();
  }, reconnectDelayMs);
  reconnectDelayMs = Math.min(reconnectDelayMs * 1.5, 10000);
}

function stopPing() {
  if (pingTimer) {
    clearInterval(pingTimer);
    pingTimer = null;
  }
}

function startPing() {
  stopPing();
  pingTimer = setInterval(() => {
    if (ws && ws.readyState === WebSocket.OPEN) {
      try {
        ws.send(JSON.stringify({ type: "ping", ts: Date.now() }));
      } catch {
        // ignore
      }
    }
  }, 20000);
}

function disconnect() {
  stopPing();
  if (reconnectTimer) {
    clearTimeout(reconnectTimer);
    reconnectTimer = null;
  }
  if (ws) {
    try {
      ws.close();
    } catch {
      // ignore
    }
    ws = null;
  }
  wsState = "disconnected";
  updateBadge();
}

function connect() {
  if (!config.enabled) {
    disconnect();
    return;
  }
  if (!config.token) {
    wsState = "auth_error";
    lastError = "未配置本机 Bridge Token";
    updateBadge();
    return;
  }
  if (ws && (ws.readyState === WebSocket.OPEN || ws.readyState === WebSocket.CONNECTING)) {
    return;
  }

  wsState = "connecting";
  lastError = "";
  updateBadge();

  try {
    const socket = new WebSocket(`ws://127.0.0.1:${config.port}`);
    ws = socket;

    socket.onopen = () => {
      socket.send(
        JSON.stringify({
          type: "auth",
          token: config.token,
          meta: {
            extensionVersion: chrome.runtime.getManifest().version,
            userAgent: navigator.userAgent
          }
        })
      );
    };

    socket.onmessage = async (event) => {
      let msg;
      try {
        msg = JSON.parse(String(event.data || ""));
      } catch {
        return;
      }
      if (msg.type === "auth_ok") {
        wsState = "connected";
        lastError = "";
        reconnectDelayMs = 1500;
        updateBadge();
        startPing();
        return;
      }
      if (msg.type === "auth_error") {
        wsState = "auth_error";
        lastError = msg.error || "Token 校验失败";
        updateBadge();
        return;
      }
      if (msg.type === "pong") {
        return;
      }
      if (msg.type === "command" && msg.id) {
        try {
          if (!config.enabled) {
            throw new Error("扩展当前处于暂停状态");
          }
          const data = await dispatchCommand(msg.action, msg.params || {});
          socket.send(JSON.stringify({ type: "result", id: msg.id, ok: true, data }));
        } catch (err) {
          socket.send(
            JSON.stringify({
              type: "result",
              id: msg.id,
              ok: false,
              error: String(err?.message || err)
            })
          );
        }
      }
    };

    socket.onerror = () => {
      lastError = `无法连接到 ws://127.0.0.1:${config.port}`;
    };

    socket.onclose = () => {
      stopPing();
      if (ws === socket) ws = null;
      if (wsState !== "auth_error") {
        wsState = "disconnected";
      }
      updateBadge();
      scheduleReconnect();
    };
  } catch (err) {
    wsState = "disconnected";
    lastError = String(err?.message || err);
    updateBadge();
    scheduleReconnect();
  }
}

// ---------- Tab & Content Script Helpers ----------

async function resolveTab(tabId) {
  if (typeof tabId === "number") {
    const tab = await chrome.tabs.get(tabId);
    if (!tab) throw new Error(`未找到标签页 tabId=${tabId}`);
    return tab;
  }
  const [activeTab] = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
  if (activeTab) return activeTab;
  const [anyActive] = await chrome.tabs.query({ active: true });
  if (anyActive) return anyActive;
  throw new Error("当前没有可用的活动标签页");
}

function waitForTabComplete(tabId, timeoutMs = 15000) {
  return new Promise((resolve) => {
    let settled = false;
    const done = async (timedOut = false) => {
      if (settled) return;
      settled = true;
      chrome.tabs.onUpdated.removeListener(onUpdated);
      clearTimeout(timer);
      try {
        const tab = await chrome.tabs.get(tabId);
        resolve({
          tabId: tab.id,
          url: tab.url || "",
          title: tab.title || "",
          status: tab.status || "",
          timedOut
        });
      } catch {
        resolve({ tabId, timedOut });
      }
    };
    const onUpdated = (updatedId, changeInfo) => {
      if (updatedId === tabId && changeInfo.status === "complete") {
        done(false);
      }
    };
    chrome.tabs.onUpdated.addListener(onUpdated);
    const timer = setTimeout(() => done(true), timeoutMs);
    chrome.tabs.get(tabId).then((t) => {
      if (t && t.status === "complete" && t.url && t.url !== "about:blank") {
        done(false);
      }
    }).catch(() => {});
  });
}

async function ensureContentScript(tabId) {
  try {
    const ping = await chrome.tabs.sendMessage(tabId, { __cmcp: true, action: "__ping" });
    if (ping && ping.ok) return;
  } catch {
    // not injected yet
  }
  await chrome.scripting.executeScript({
    target: { tabId },
    files: ["content.js"]
  });
}

async function runInContent(tabId, action, params) {
  const tab = await resolveTab(tabId);
  if (isDeniedUrl(tab.url)) {
    throw new Error(`目标页面受保护或在敏感站点黑名单中，已拒绝操作: ${tab.url}`);
  }
  await ensureContentScript(tab.id);
  const res = await chrome.tabs.sendMessage(tab.id, {
    __cmcp: true,
    action,
    params
  });
  if (!res || !res.ok) {
    throw new Error(res?.error || `页面执行失败: ${action}`);
  }
  return {
    tabId: tab.id,
    ...res.data
  };
}

async function attachToAiTabGroup(tabId, windowId) {
  if (!chrome.tabs?.group || !chrome.tabGroups) return null;
  try {
    let targetGroupId = null;
    if (aiTabGroupId !== null) {
      try {
        const existing = await chrome.tabGroups.get(aiTabGroupId);
        if (existing && (windowId === undefined || existing.windowId === windowId)) {
          targetGroupId = existing.id;
        }
      } catch {
        aiTabGroupId = null;
      }
    }
    if (targetGroupId === null && chrome.tabGroups.query) {
      const groups = await chrome.tabGroups.query(
        windowId !== undefined ? { title: AI_TAB_GROUP_TITLE, windowId } : { title: AI_TAB_GROUP_TITLE }
      );
      if (groups && groups.length > 0) {
        targetGroupId = groups[0].id;
      }
    }
    const groupId =
      targetGroupId !== null
        ? await chrome.tabs.group({ groupId: targetGroupId, tabIds: [tabId] })
        : await chrome.tabs.group({ tabIds: [tabId] });
    await chrome.tabGroups.update(groupId, { title: AI_TAB_GROUP_TITLE, color: "blue" });
    aiTabGroupId = groupId;
    return groupId;
  } catch {
    return null;
  }
}

async function dispatchCommand(action, params) {
  if (config.readOnly && MUTATING_ACTIONS.has(action)) {
    throw new Error(`扩展当前处于只读模式 (RO)，已拦截写操作: ${action}。请在扩展弹窗关闭只读模式后重试。`);
  }
  switch (action) {
    case "list_tabs": {
      const query = params.currentWindowOnly ? { lastFocusedWindow: true } : {};
      const tabs = await chrome.tabs.query(query);
      return {
        count: tabs.length,
        tabs: tabs.map((t) => ({
          tabId: t.id,
          windowId: t.windowId,
          active: Boolean(t.active),
          title: t.title || "",
          url: t.url || "",
          status: t.status || "",
          denied: isDeniedUrl(t.url || "")
        }))
      };
    }

    case "open_tab": {
      const url = String(params.url || "").trim();
      if (!url) throw new Error("缺少 url 参数");
      if (isDeniedUrl(url)) throw new Error(`拒绝打开受保护或黑名单 URL: ${url}`);
      const tab = await chrome.tabs.create({
        url,
        active: params.active !== false
      });
      let tabGroupId = null;
      if (params.useAiTabGroup !== false) {
        tabGroupId = await attachToAiTabGroup(tab.id, tab.windowId);
      }
      if (params.waitUntilLoad !== false) {
        const loaded = await waitForTabComplete(tab.id, Number(params.timeoutMs) || 15000);
        return { ...loaded, tabGroupId };
      }
      return { tabId: tab.id, url: tab.url || url, title: tab.title || "", status: tab.status || "", tabGroupId };
    }

    case "navigate": {
      const url = String(params.url || "").trim();
      if (!url) throw new Error("缺少 url 参数");
      if (isDeniedUrl(url)) throw new Error(`拒绝导航到受保护或黑名单 URL: ${url}`);
      const tab = await resolveTab(params.tabId);
      await chrome.tabs.update(tab.id, { url });
      if (params.waitUntilLoad !== false) {
        return await waitForTabComplete(tab.id, Number(params.timeoutMs) || 15000);
      }
      return { tabId: tab.id, url };
    }

    case "switch_tab": {
      const tab = await chrome.tabs.update(Number(params.tabId), { active: true });
      if (tab.windowId) {
        await chrome.windows.update(tab.windowId, { focused: true }).catch(() => {});
      }
      return { tabId: tab.id, title: tab.title || "", url: tab.url || "" };
    }

    case "close_tab": {
      await chrome.tabs.remove(Number(params.tabId));
      return { closed: true, tabId: Number(params.tabId) };
    }

    case "get_dom_snapshot":
    case "click":
    case "type":
    case "select_option":
    case "press_key":
    case "scroll":
    case "wait_for":
    case "get_text":
      return await runInContent(params.tabId, action, params);

    default:
      throw new Error(`不支持的浏览器命令: ${action}`);
  }
}

// ---------- Popup Message Bus & Lifecycle ----------

chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
  if (msg?.type === "popup_get_state") {
    sendResponse({
      config,
      wsState,
      lastError
    });
    return true;
  }
  if (msg?.type === "popup_save_config") {
    (async () => {
      const next = {
        port: Number(msg.port) || DEFAULT_CONFIG.port,
        token: String(msg.token || "").trim(),
        enabled: Boolean(msg.enabled),
        readOnly: Boolean(msg.readOnly),
        denylist: Array.isArray(msg.denylist) ? msg.denylist : config.denylist
      };
      await chrome.storage.local.set(next);
      config = next;
      disconnect();
      if (config.enabled && config.token) {
        reconnectDelayMs = 1500;
        connect();
      } else {
        updateBadge();
      }
      sendResponse({ ok: true, config, wsState, lastError });
    })();
    return true;
  }
  if (msg?.type === "popup_reconnect") {
    disconnect();
    reconnectDelayMs = 1500;
    connect();
    sendResponse({ ok: true, wsState });
    return true;
  }
  return false;
});

chrome.alarms.create("cmcp-keepalive", { periodInMinutes: 0.5 });
chrome.alarms.onAlarm.addListener(async (alarm) => {
  if (alarm.name === "cmcp-keepalive") {
    await loadConfig();
    if (config.enabled && config.token && (!ws || ws.readyState === WebSocket.CLOSED)) {
      connect();
    }
  }
});

chrome.runtime.onStartup.addListener(async () => {
  await loadConfig();
  connect();
});

chrome.runtime.onInstalled.addListener(async () => {
  await loadConfig();
  connect();
});

// Initial boot
loadConfig().then(() => connect());
