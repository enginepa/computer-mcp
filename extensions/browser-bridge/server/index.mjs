#!/usr/bin/env node
/**
 * ComputerMcp Browser Bridge (Non-CDP, Zero-Dependency)
 * - STDIO MCP Server (JSON-RPC 2.0) for ComputerMcp Gateway (/browser route)
 * - Authenticated Localhost-Only RFC6455 WebSocket Server (127.0.0.1:18923)
 *   * Strict Origin check: chrome-extension:// or extension:// only
 *   * Per-install 32-byte random Bearer token in %LOCALAPPDATA%\ComputerMcp\browser-bridge\token.json
 */

import http from "node:http";
import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import os from "node:os";
import readline from "node:readline";
import { fileURLToPath } from "node:url";

const PORT = Number.parseInt(process.env.BROWSER_BRIDGE_PORT || "18923", 10);
const HOST = "127.0.0.1";
const SERVER_INFO = { name: "computer-mcp-browser-bridge", version: "0.1.0" };

const CONTENT_SCRIPT_ACTIONS = new Set([
  "get_dom_snapshot",
  "click",
  "type",
  "select_option",
  "press_key",
  "scroll",
  "wait_for",
  "get_text",
  "eval"
]);

export const DIALOG_BLOCKED_CODE = "DIALOG_BLOCKED";
export const DIALOG_BLOCKED_HINT =
  "A native modal alert/confirm/prompt dialog or main-thread block may be holding the tab. Dismiss the dialog manually or retry with dialogPolicy ('auto_accept' or 'auto_dismiss').";

export function isContentCommandAction(action) {
  return CONTENT_SCRIPT_ACTIONS.has(String(action || ""));
}

export function createDialogBlockedError(action, timeoutMs, hint = DIALOG_BLOCKED_HINT) {
  const err = new Error(
    `[${DIALOG_BLOCKED_CODE}] Tab command '${action}' timed out after ${timeoutMs}ms. ${hint}`
  );
  err.code = DIALOG_BLOCKED_CODE;
  err.hint = hint;
  return err;
}

export function isSensitiveTypeArgs(args = {}) {
  if (!args || typeof args !== "object") return false;
  if (args.sensitive === true) return true;
  const selector = String(args.selector || "").toLowerCase();
  if (
    selector.includes("password") ||
    selector.includes("current-password") ||
    selector.includes("new-password")
  ) {
    return true;
  }
  return false;
}

export function sanitizeToolArgsForLog(toolName, args = {}) {
  if (!args || typeof args !== "object") return args;
  if (toolName === "type" && isSensitiveTypeArgs(args)) {
    return { ...args, text: "[REDACTED]", sensitive: true };
  }
  if (toolName === "run_steps" && Array.isArray(args.steps)) {
    return {
      ...args,
      steps: args.steps.map((step) =>
        step && step.action === "type" && isSensitiveTypeArgs(step)
          ? { ...step, text: "[REDACTED]", sensitive: true }
          : step
      )
    };
  }
  return { ...args };
}

export function maskTypeResult(result, args = {}) {
  if (!result || typeof result !== "object") return result;
  if (isSensitiveTypeArgs(args) || result.sensitive === true) {
    return { ...result, value: "[REDACTED]", sensitive: true };
  }
  return result;
}

export function formatToolError(err) {
  if (err && err.code === DIALOG_BLOCKED_CODE) {
    return JSON.stringify({
      ok: false,
      code: DIALOG_BLOCKED_CODE,
      error: String(err.message || err),
      hint: err.hint || DIALOG_BLOCKED_HINT
    });
  }
  return String(err?.message || err);
}

function getConfigDir() {
  if (process.env.BROWSER_BRIDGE_DATA_DIR) {
    return process.env.BROWSER_BRIDGE_DATA_DIR;
  }
  const localAppData = process.env.LOCALAPPDATA || path.join(os.homedir(), ".config");
  return path.join(localAppData, "ComputerMcp", "browser-bridge");
}

function loadOrCreateToken() {
  const dir = getConfigDir();
  fs.mkdirSync(dir, { recursive: true });
  const tokenPath = path.join(dir, "token.json");
  if (fs.existsSync(tokenPath)) {
    try {
      const parsed = JSON.parse(fs.readFileSync(tokenPath, "utf8"));
      if (parsed && typeof parsed.token === "string" && parsed.token.length >= 32) {
        return { token: parsed.token, tokenPath };
      }
    } catch {
      // regenerate below
    }
  }
  const token = crypto.randomBytes(32).toString("hex");
  const payload = {
    token,
    port: PORT,
    createdAt: new Date().toISOString()
  };
  fs.writeFileSync(tokenPath, JSON.stringify(payload, null, 2), { mode: 0o600 });
  return { token, tokenPath };
}

let BRIDGE_TOKEN = "";
let TOKEN_PATH = "";

function logErr(msg) {
  process.stderr.write(`[browser-bridge] ${msg}\n`);
}

// ---------- Minimal RFC6455 WebSocket Framing ----------

function encodeWsFrame(payloadBuf, opcode = 0x1) {
  const len = payloadBuf.length;
  let header;
  if (len < 126) {
    header = Buffer.alloc(2);
    header[0] = 0x80 | opcode;
    header[1] = len;
  } else if (len < 65536) {
    header = Buffer.alloc(4);
    header[0] = 0x80 | opcode;
    header[1] = 126;
    header.writeUInt16BE(len, 2);
  } else {
    header = Buffer.alloc(10);
    header[0] = 0x80 | opcode;
    header[1] = 127;
    header.writeBigUInt64BE(BigInt(len), 2);
  }
  return Buffer.concat([header, payloadBuf]);
}

class WsClient {
  constructor(socket, origin) {
    this.socket = socket;
    this.origin = origin;
    this.authenticated = false;
    this.meta = null;
    this.connectedAt = new Date().toISOString();
    this.buffer = Buffer.alloc(0);
    this.closed = false;
  }

  sendJson(obj) {
    if (this.closed || this.socket.destroyed) return;
    const buf = Buffer.from(JSON.stringify(obj), "utf8");
    this.socket.write(encodeWsFrame(buf, 0x1));
  }

  sendPong(payload = Buffer.alloc(0)) {
    if (this.closed || this.socket.destroyed) return;
    this.socket.write(encodeWsFrame(payload, 0xa));
  }

  close(code = 1000, reason = "") {
    if (this.closed) return;
    this.closed = true;
    try {
      const reasonBuf = Buffer.from(reason, "utf8");
      const payload = Buffer.alloc(2 + reasonBuf.length);
      payload.writeUInt16BE(code, 0);
      reasonBuf.copy(payload, 2);
      this.socket.write(encodeWsFrame(payload, 0x8));
    } catch {
      // ignore
    }
    try {
      this.socket.end();
    } catch {
      // ignore
    }
  }
}

function parseWsFrames(client, onMessage, onClose) {
  let buf = client.buffer;
  while (buf.length >= 2) {
    const b0 = buf[0];
    const b1 = buf[1];
    const fin = (b0 & 0x80) !== 0;
    const opcode = b0 & 0x0f;
    const masked = (b1 & 0x80) !== 0;
    let payloadLen = b1 & 0x7f;
    let offset = 2;

    if (payloadLen === 126) {
      if (buf.length < 4) break;
      payloadLen = buf.readUInt16BE(2);
      offset = 4;
    } else if (payloadLen === 127) {
      if (buf.length < 10) break;
      const bigLen = buf.readBigUInt64BE(2);
      if (bigLen > BigInt(16 * 1024 * 1024)) {
        client.close(1009, "Frame too large");
        return;
      }
      payloadLen = Number(bigLen);
      offset = 10;
    }

    const maskLen = masked ? 4 : 0;
    if (buf.length < offset + maskLen + payloadLen) break;

    let payload = buf.subarray(offset + maskLen, offset + maskLen + payloadLen);
    if (masked) {
      const mask = buf.subarray(offset, offset + 4);
      const unmasked = Buffer.alloc(payloadLen);
      for (let i = 0; i < payloadLen; i++) {
        unmasked[i] = payload[i] ^ mask[i & 3];
      }
      payload = unmasked;
    }

    buf = buf.subarray(offset + maskLen + payloadLen);

    if (opcode === 0x8) {
      client.close(1000, "bye");
      onClose();
      break;
    } else if (opcode === 0x9) {
      client.sendPong(payload);
    } else if (opcode === 0xa) {
      // pong
    } else if (opcode === 0x1 && fin) {
      onMessage(payload.toString("utf8"));
    }
  }
  client.buffer = buf;
}

// ---------- Bridge State & Command Dispatch ----------

let activeClient = null;
const pendingCommands = new Map();
let cmdSeq = 0;

function rejectAllPending(reason) {
  for (const [id, entry] of pendingCommands.entries()) {
    clearTimeout(entry.timer);
    entry.reject(new Error(reason));
    pendingCommands.delete(id);
  }
}

function sendExtensionCommand(action, params = {}, timeoutMs = 20000) {
  if (!activeClient || !activeClient.authenticated || activeClient.closed) {
    return Promise.reject(
      new Error(
        `浏览器扩展未连接。请在 Edge/Chrome 中加载扩展 (extensions/browser-bridge/extension)，并在扩展弹窗中填入端口 ${PORT} 和本机 Token（路径: ${TOKEN_PATH}）。`
      )
    );
  }
  const id = `cmd_${++cmdSeq}_${Date.now()}`;
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => {
      pendingCommands.delete(id);
      if (isContentCommandAction(action)) {
        reject(createDialogBlockedError(action, timeoutMs));
        return;
      }
      reject(new Error(`浏览器扩展执行超时 (${timeoutMs}ms): ${action}`));
    }, timeoutMs);
    pendingCommands.set(id, { resolve, reject, timer });
    activeClient.sendJson({ type: "command", id, action, params });
  });
}

// ---------- Localhost HTTP + WebSocket Server ----------

function isAllowedHostHeader(hostHeader) {
  const raw = String(hostHeader || "").trim().toLowerCase();
  if (!raw) return false;
  const hostOnly = raw.startsWith("[")
    ? raw.slice(0, raw.indexOf("]") + 1)
    : raw.split(":")[0];
  return hostOnly === "127.0.0.1" || hostOnly === "localhost" || hostOnly === "[::1]";
}

const httpServer = http.createServer((req, res) => {
  if (!isAllowedHostHeader(req.headers.host)) {
    res.writeHead(403, { "Content-Type": "text/plain" });
    res.end("Forbidden: disallowed Host header");
    return;
  }
  if (req.url === "/health" && req.method === "GET") {
    res.writeHead(200, { "Content-Type": "application/json; charset=utf-8" });
    res.end(
      JSON.stringify({
        status: "ok",
        connected: Boolean(activeClient && activeClient.authenticated && !activeClient.closed),
        port: PORT
      })
    );
    return;
  }
  res.writeHead(404, { "Content-Type": "text/plain" });
  res.end("Not Found");
});

httpServer.on("upgrade", (req, socket) => {
  if (!isAllowedHostHeader(req.headers.host)) {
    logErr(`Rejected WebSocket upgrade with disallowed Host: ${req.headers.host || "<empty>"}`);
    socket.write("HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n");
    socket.destroy();
    return;
  }
  const origin = String(req.headers.origin || "");
  const isAllowedOrigin =
    origin.startsWith("chrome-extension://") ||
    origin.startsWith("extension://") ||
    origin.startsWith("moz-extension://");

  if (!isAllowedOrigin) {
    logErr(`Rejected WebSocket upgrade from disallowed origin: ${origin || "<empty>"}`);
    socket.write("HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n");
    socket.destroy();
    return;
  }

  const key = req.headers["sec-websocket-key"];
  if (!key) {
    socket.write("HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n");
    socket.destroy();
    return;
  }

  const accept = crypto
    .createHash("sha1")
    .update(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")
    .digest("base64");

  socket.write(
    "HTTP/1.1 101 Switching Protocols\r\n" +
      "Upgrade: websocket\r\n" +
      "Connection: Upgrade\r\n" +
      `Sec-WebSocket-Accept: ${accept}\r\n\r\n`
  );

  const client = new WsClient(socket, origin);

  const authTimer = setTimeout(() => {
    if (!client.authenticated && !client.closed) {
      logErr(`Closing unauthenticated client from ${origin}`);
      client.close(4001, "Auth timeout");
    }
  }, 5000);

  const handleDisconnect = () => {
    clearTimeout(authTimer);
    if (activeClient === client) {
      activeClient = null;
      rejectAllPending("浏览器扩展连接已断开");
      logErr(`Extension disconnected (${origin})`);
    }
  };

  socket.on("data", (chunk) => {
    client.buffer = Buffer.concat([client.buffer, chunk]);
    parseWsFrames(
      client,
      (text) => {
        let msg;
        try {
          msg = JSON.parse(text);
        } catch {
          return;
        }
        if (!client.authenticated) {
          if (msg.type === "auth" && typeof msg.token === "string") {
            const a = Buffer.from(msg.token, "utf8");
            const b = Buffer.from(BRIDGE_TOKEN, "utf8");
            if (a.length === b.length && crypto.timingSafeEqual(a, b)) {
              clearTimeout(authTimer);
              client.authenticated = true;
              client.meta = msg.meta || {};
              if (activeClient && activeClient !== client) {
                activeClient.close(1000, "Replaced by newer connection");
              }
              activeClient = client;
              client.sendJson({ type: "auth_ok", server: SERVER_INFO });
              logErr(`Extension authenticated (${origin})`);
              return;
            }
          }
          logErr(`Invalid auth token from ${origin}`);
          client.sendJson({ type: "auth_error", error: "Invalid token" });
          client.close(4003, "Invalid token");
          return;
        }

        if (msg.type === "ping") {
          client.sendJson({ type: "pong", ts: Date.now() });
          return;
        }

        if (msg.type === "result" && msg.id && pendingCommands.has(msg.id)) {
          const entry = pendingCommands.get(msg.id);
          pendingCommands.delete(msg.id);
          clearTimeout(entry.timer);
          if (msg.ok) {
            entry.resolve(msg.data);
          } else {
            const err = new Error(msg.error || "扩展执行失败");
            if (msg.code) err.code = String(msg.code);
            if (msg.hint) err.hint = String(msg.hint);
            entry.reject(err);
          }
        }
      },
      handleDisconnect
    );
  });

  socket.on("close", handleDisconnect);
  socket.on("error", handleDisconnect);
});

httpServer.on("error", (err) => {
  logErr(`HTTP/WS server error on ${HOST}:${PORT}: ${err.message}`);
});

const DIALOG_POLICY_SCHEMA = {
  type: "string",
  enum: ["auto_accept", "auto_dismiss", "passthrough"],
  description: "可选：在 MAIN world 注入原生 alert/confirm/prompt 拦截策略，防止模态弹窗阻塞标签页。"
};

// ---------- MCP Tool Definitions ----------

export const TOOLS = [
  {
    name: "browser_status",
    description: "查看非 CDP 浏览器扩展的桥接连接状态、浏览器元信息、端口与 Token 文件路径（不输出明文 Token）。",
    inputSchema: { type: "object", properties: {} }
  },
  {
    name: "list_tabs",
    description: "列出浏览器打开的标签页（默认仅返回 ComputerMcp AI 标签组内的标签页；传 includeAllTabs=true 可查看全部）。",
    inputSchema: {
      type: "object",
      properties: {
        currentWindowOnly: { type: "boolean", description: "是否仅列出当前焦点窗口的标签页（默认 false）。" },
        includeAllTabs: { type: "boolean", description: "是否包含非 AI 标签组的用户标签页（默认 false，仅返回 ComputerMcp AI 标签组）。" }
      }
    }
  },
  {
    name: "open_tab",
    description: "在浏览器中打开一个新标签页并导航到指定 URL，可选等待页面加载完成。",
    inputSchema: {
      type: "object",
      required: ["url"],
      properties: {
        url: { type: "string", description: "目标 URL（支持 http/https/file）。" },
        active: { type: "boolean", description: "是否立即切到该标签页（默认 true）。" },
        useAiTabGroup: { type: "boolean", description: "是否自动归入独立的 ComputerMcp 蓝色标签组（默认 true）。" },
        waitUntilLoad: { type: "boolean", description: "是否等待页面 load 完成（默认 true）。" },
        timeoutMs: { type: "integer", description: "等待加载超时毫秒数（默认 15000）。" }
      }
    }
  },
  {
    name: "navigate",
    description: "将指定（或当前活动）标签页导航到新 URL 并等待加载完成。",
    inputSchema: {
      type: "object",
      required: ["url"],
      properties: {
        tabId: { type: "integer", description: "可选标签页 ID；省略时使用当前活动标签页。" },
        url: { type: "string", description: "目标 URL。" },
        waitUntilLoad: { type: "boolean", description: "是否等待页面 load 完成（默认 true）。" },
        timeoutMs: { type: "integer", description: "超时毫秒数（默认 15000）。" }
      }
    }
  },
  {
    name: "switch_tab",
    description: "切换到指定 tabId 的标签页。",
    inputSchema: {
      type: "object",
      required: ["tabId"],
      properties: {
        tabId: { type: "integer", description: "目标标签页 ID。" }
      }
    }
  },
  {
    name: "close_tab",
    description: "关闭指定 tabId 的标签页。",
    inputSchema: {
      type: "object",
      required: ["tabId"],
      properties: {
        tabId: { type: "integer", description: "要关闭的标签页 ID。" }
      }
    }
  },
  {
    name: "get_dom_snapshot",
    description: "获取网页紧凑可交互 DOM 快照（自动穿透 Open Shadow DOM 与同源 iframe），返回带短 ID (b1..bN)、角色、文本、值、状态和视口坐标的纯文本表，零 DOM 污染。",
    inputSchema: {
      type: "object",
      properties: {
        tabId: { type: "integer", description: "可选标签页 ID；省略时取当前活动标签页。" },
        selector: { type: "string", description: "可选 CSS 选择器，仅扫描指定子树。" },
        maxElements: { type: "integer", description: "最多返回的可交互元素数量（默认 120，最大 400）。" },
        includeViewportOnly: { type: "boolean", description: "是否仅保留当前视口附近元素（默认 false，保留整个页面可见元素）。" },
        clusterRepeated: { type: "boolean", description: "是否自动折叠 6 个以上同构重复列表项（保留前 3 项 + 末 1 项，默认 true）。" },
        diffFromLast: { type: "boolean", description: "为 true 时仅输出相对上次快照的 ADDED/REMOVED/CHANGED 增量差异。" },
        includeTextSummary: { type: "boolean", description: "是否附带页面正文前 1200 字摘要（默认 false）。" },
        dialogPolicy: {
          type: "string",
          enum: ["auto_accept", "auto_dismiss", "passthrough"],
          description: "可选：在 MAIN world 注入原生 alert/confirm/prompt 拦截策略，防止模态弹窗阻塞标签页。"
        }
      }
    }
  },
  {
    name: "click",
    description: "按快照短 ID (ref，如 'b3') 或 CSS selector 点击页面元素；自动滚动到视口并派发完整 pointer/mouse/click 事件链，兼容 React/Vue 组件。",
    inputSchema: {
      type: "object",
      properties: {
        tabId: { type: "integer", description: "可选标签页 ID。" },
        ref: { type: "string", description: "get_dom_snapshot 返回的元素短 ID（如 'b3'）。" },
        selector: { type: "string", description: "CSS 选择器（ref 未传时使用，支持 >>> 穿透 Shadow DOM）。" },
        doubleClick: { type: "boolean", description: "是否双击（默认 false）。" },
        dialogPolicy: {
          type: "string",
          enum: ["auto_accept", "auto_dismiss", "passthrough"],
          description: "可选：在 MAIN world 注入原生 alert/confirm/prompt 拦截策略，防止模态弹窗阻塞标签页。"
        }
      }
    }
  },
  {
    name: "type",
    description: "向指定 ref 或 selector 输入文本；使用原生属性 setter + InputEvent/change 事件链，完整兼容 React/Vue 受控输入框与 contenteditable 富文本。",
    inputSchema: {
      type: "object",
      required: ["text"],
      properties: {
        tabId: { type: "integer", description: "可选标签页 ID。" },
        ref: { type: "string", description: "元素短 ID（如 'b5'）。" },
        selector: { type: "string", description: "CSS 选择器（ref 未传时使用）。" },
        text: { type: "string", description: "要输入的文本。" },
        sensitive: { type: "boolean", description: "是否为敏感输入（如密码、Token、验证码）；为 true 时响应与日志均脱敏为 [REDACTED]。" },
        clearFirst: { type: "boolean", description: "输入前是否清空原有内容（默认 true）。" },
        submit: { type: "boolean", description: "输入后是否派发 Enter 并尝试提交表单（默认 false）。" },
        dialogPolicy: {
          type: "string",
          enum: ["auto_accept", "auto_dismiss", "passthrough"],
          description: "可选：在 MAIN world 注入原生 alert/confirm/prompt 拦截策略，防止模态弹窗阻塞标签页。"
        }
      }
    }
  },
  {
    name: "select_option",
    description: "为原生 <select> 下拉框选择指定 value 或显示文本。",
    inputSchema: {
      type: "object",
      properties: {
        tabId: { type: "integer", description: "可选标签页 ID。" },
        ref: { type: "string", description: "元素短 ID。" },
        selector: { type: "string", description: "CSS 选择器。" },
        value: { type: "string", description: "按 option.value 匹配。" },
        label: { type: "string", description: "按 option 可见文本匹配。" },
        dialogPolicy: DIALOG_POLICY_SCHEMA
      }
    }
  },
  {
    name: "press_key",
    description: "向指定元素或当前焦点元素派发键盘事件（如 Enter、Escape、ArrowDown、Tab）。",
    inputSchema: {
      type: "object",
      required: ["key"],
      properties: {
        tabId: { type: "integer", description: "可选标签页 ID。" },
        ref: { type: "string", description: "可选元素短 ID。" },
        selector: { type: "string", description: "可选 CSS 选择器。" },
        key: { type: "string", description: "KeyboardEvent.key 名称（如 'Enter'、'Escape'、'ArrowDown'）。" },
        dialogPolicy: DIALOG_POLICY_SCHEMA
      }
    }
  },
  {
    name: "scroll",
    description: "滚动整个页面或指定可滚动容器（适合动态网页无限滚动、虚拟列表或懒加载）。",
    inputSchema: {
      type: "object",
      properties: {
        tabId: { type: "integer", description: "可选标签页 ID。" },
        ref: { type: "string", description: "可选：要滚动的容器元素短 ID。" },
        selector: { type: "string", description: "可选：要滚动的容器 CSS 选择器。" },
        deltaY: { type: "integer", description: "垂直滚动像素（正数向下、负数向上，默认 600）。" },
        deltaX: { type: "integer", description: "水平滚动像素（默认 0）。" },
        toBottom: { type: "boolean", description: "为 true 时直接滚到底部。" },
        toTop: { type: "boolean", description: "为 true 时直接滚到顶部。" },
        dialogPolicy: DIALOG_POLICY_SCHEMA
      }
    }
  },
  {
    name: "wait_for",
    description: "基于 MutationObserver 的动态网页等待工具：等待 selector 出现/消失、text 出现/消失、URL 包含子串，或等待 DOM 变更静默 (idleMs) 完成 AJAX/骨架屏渲染。",
    inputSchema: {
      type: "object",
      properties: {
        tabId: { type: "integer", description: "可选标签页 ID。" },
        selector: { type: "string", description: "等待匹配的 CSS 选择器（支持 >>> 穿透 Shadow DOM）。" },
        state: { type: "string", enum: ["visible", "attached", "hidden", "detached"], description: "selector 目标状态（默认 visible）。" },
        text: { type: "string", description: "等待页面（含 Shadow DOM）出现指定文本。" },
        goneText: { type: "string", description: "等待指定文本消失（如 '加载中...'）。" },
        urlContains: { type: "string", description: "等待 SPA URL 包含指定子串。" },
        idleMs: { type: "integer", description: "等待 DOM 连续无变更的静默毫秒数（如 400）。" },
        timeoutMs: { type: "integer", description: "最大等待毫秒数（默认 10000，上限 30000）。" },
        dialogPolicy: DIALOG_POLICY_SCHEMA
      }
    }
  },
  {
    name: "get_text",
    description: "提取网页（含 Open Shadow DOM）或指定子树的可读纯文本内容。",
    inputSchema: {
      type: "object",
      properties: {
        tabId: { type: "integer", description: "可选标签页 ID。" },
        ref: { type: "string", description: "可选元素短 ID。" },
        selector: { type: "string", description: "可选 CSS 选择器。" },
        maxChars: { type: "integer", description: "最大返回字符数（默认 6000，最大 30000）。" },
        dialogPolicy: DIALOG_POLICY_SCHEMA
      }
    }
  },
  {
    name: "run_steps",
    description: "按顺序批量执行 1-25 步网页操作（click/type/select_option/press_key/scroll/wait_for/wait_ms/navigate/get_text），单次往返完成整张表单填写与提交，显著减少多步串行延迟。",
    inputSchema: {
      type: "object",
      required: ["steps"],
      properties: {
        tabId: { type: "integer", description: "可选默认标签页 ID（单步未指定 tabId 时继承）。" },
        dialogPolicy: DIALOG_POLICY_SCHEMA,
        stopOnError: { type: "boolean", description: "遇单步失败时是否立即中止后续步骤（默认 true）。" },
        includeSnapshotAfter: { type: "boolean", description: "全部步骤执行完后是否附带一次 get_dom_snapshot（默认 false）。" },
        snapshotOptions: { type: "object", description: "可选：includeSnapshotAfter=true 时透传给 get_dom_snapshot 的参数。" },
        timeoutMs: { type: "integer", description: "整批执行总超时毫秒数（默认 30000，上限 60000）。" },
        steps: {
          type: "array",
          minItems: 1,
          maxItems: 25,
          description: "待顺序执行的步骤列表（1-25 步）。",
          items: {
            type: "object",
            required: ["action"],
            properties: {
              action: {
                type: "string",
                enum: ["click", "type", "select_option", "press_key", "scroll", "wait_for", "wait_ms", "navigate", "get_text"],
                description: "步骤动作类型。"
              },
              tabId: { type: "integer" },
              ref: { type: "string" },
              selector: { type: "string" },
              doubleClick: { type: "boolean" },
              text: { type: "string" },
              sensitive: { type: "boolean" },
              clearFirst: { type: "boolean" },
              submit: { type: "boolean" },
              value: { type: "string" },
              label: { type: "string" },
              key: { type: "string" },
              deltaX: { type: "integer" },
              deltaY: { type: "integer" },
              toBottom: { type: "boolean" },
              toTop: { type: "boolean" },
              state: { type: "string", enum: ["visible", "attached", "hidden", "detached"] },
              goneText: { type: "string" },
              urlContains: { type: "string" },
              idleMs: { type: "integer" },
              timeoutMs: { type: "integer" },
              ms: { type: "integer" },
              milliseconds: { type: "integer" },
              url: { type: "string" },
              waitUntilLoad: { type: "boolean" },
              maxChars: { type: "integer" },
              dialogPolicy: DIALOG_POLICY_SCHEMA
            }
          }
        }
      }
    }
  }
];

async function handleToolCall(name, args = {}) {
  if (name === "browser_status") {
    return {
      connected: Boolean(activeClient && activeClient.authenticated && !activeClient.closed),
      port: PORT,
      host: HOST,
      tokenPath: TOKEN_PATH,
      origin: activeClient?.origin || null,
      connectedAt: activeClient?.connectedAt || null,
      browserMeta: activeClient?.meta || null
    };
  }
  const safeArgsForLog = sanitizeToolArgsForLog(name, args);
  if (process.env.BROWSER_BRIDGE_DEBUG === "1") {
    logErr(`tool=${name} args=${JSON.stringify(safeArgsForLog)}`);
  }
  const timeoutMs =
    name === "run_steps"
      ? Math.min(Math.max(Number(args.timeoutMs || 30000) + 5000, 15000), 65000)
      : Math.min(Math.max(Number(args.timeoutMs || 15000) + 5000, 10000), 40000);
  const result = await sendExtensionCommand(name, args, timeoutMs);
  if (name === "type") {
    return maskTypeResult(result, args);
  }
  if (name === "run_steps" && result && Array.isArray(result.steps) && Array.isArray(args.steps)) {
    return {
      ...result,
      steps: result.steps.map((stepRes) => {
        if (stepRes && stepRes.ok && stepRes.action === "type") {
          const origStep = args.steps[stepRes.index] || {};
          return { ...stepRes, result: maskTypeResult(stepRes.result, origStep) };
        }
        return stepRes;
      })
    };
  }
  return result;
}

// ---------- STDIO JSON-RPC 2.0 Loop ----------

function writeJsonRpc(obj) {
  process.stdout.write(JSON.stringify(obj) + "\n");
}

export function startServer() {
  const tokenInfo = loadOrCreateToken();
  BRIDGE_TOKEN = tokenInfo.token;
  TOKEN_PATH = tokenInfo.tokenPath;

  httpServer.listen(PORT, HOST, () => {
    logErr(`Listening on ws://${HOST}:${PORT} (token file: ${TOKEN_PATH})`);
  });

  const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });

  rl.on("line", async (line) => {
    const trimmed = line.trim();
    if (!trimmed) return;
    let req;
    try {
      req = JSON.parse(trimmed);
    } catch {
      return;
    }

    const { id, method, params } = req;
    if (id === undefined || id === null) {
      // Notification (e.g. notifications/initialized)
      return;
    }

    try {
      if (method === "initialize") {
        writeJsonRpc({
          jsonrpc: "2.0",
          id,
          result: {
            protocolVersion: params?.protocolVersion || "2024-11-05",
            capabilities: { tools: {} },
            serverInfo: SERVER_INFO
          }
        });
        return;
      }

      if (method === "ping") {
        writeJsonRpc({ jsonrpc: "2.0", id, result: {} });
        return;
      }

      if (method === "tools/list") {
        writeJsonRpc({ jsonrpc: "2.0", id, result: { tools: TOOLS } });
        return;
      }

      if (method === "tools/call") {
        const toolName = params?.name;
        const toolArgs = params?.arguments || {};
        const exists = TOOLS.some((t) => t.name === toolName);
        if (!exists) {
          writeJsonRpc({
            jsonrpc: "2.0",
            id,
            result: {
              isError: true,
              content: [{ type: "text", text: `未知工具: ${toolName}` }]
            }
          });
          return;
        }
        try {
          const result = await handleToolCall(toolName, toolArgs);
          const text = typeof result === "string" ? result : JSON.stringify(result);
          writeJsonRpc({
            jsonrpc: "2.0",
            id,
            result: {
              content: [{ type: "text", text }]
            }
          });
        } catch (err) {
          writeJsonRpc({
            jsonrpc: "2.0",
            id,
            result: {
              isError: true,
              content: [{ type: "text", text: formatToolError(err) }]
            }
          });
        }
        return;
      }

      writeJsonRpc({
        jsonrpc: "2.0",
        id,
        error: { code: -32601, message: `Method not found: ${method}` }
      });
    } catch (err) {
      writeJsonRpc({
        jsonrpc: "2.0",
        id,
        error: { code: -32603, message: String(err?.message || err) }
      });
    }
  });

  rl.on("close", () => {
    try {
      httpServer.close();
    } catch {
      // ignore
    }
    process.exit(0);
  });
}

const isMainModule =
  Boolean(process.argv[1]) && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMainModule) {
  startServer();
}
