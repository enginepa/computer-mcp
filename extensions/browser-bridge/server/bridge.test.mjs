import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

import {
  TOOLS,
  DIALOG_BLOCKED_CODE,
  DIALOG_BLOCKED_HINT,
  isContentCommandAction,
  createDialogBlockedError,
  isSensitiveTypeArgs,
  sanitizeToolArgsForLog,
  maskTypeResult,
  formatToolError
} from "./index.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const EXT_DIR = path.resolve(__dirname, "..", "extension");
const CONTENT_JS = fs.readFileSync(path.join(EXT_DIR, "content.js"), "utf8");
const BACKGROUND_JS = fs.readFileSync(path.join(EXT_DIR, "background.js"), "utf8");

function makeElement(spec = {}) {
  const attrs = new Map();
  for (const [k, v] of Object.entries(spec.attrs || {})) {
    attrs.set(k.toLowerCase(), String(v));
  }
  const style = {
    display: "block",
    visibility: "visible",
    opacity: "1",
    pointerEvents: "auto",
    cursor: "default",
    overflowX: "visible",
    overflowY: "visible",
    clip: "",
    clipPath: "",
    ...(spec.style || {})
  };
  const rect = {
    left: 10,
    top: 10,
    right: 110,
    bottom: 50,
    width: 100,
    height: 40,
    ...(spec.rect || {})
  };
  const explicitText = spec.innerText ?? spec.textContent;
  const el = {
    nodeType: 1,
    tagName: (spec.tagName || "DIV").toUpperCase(),
    id: spec.id || "",
    className: spec.className || "",
    type: spec.type ?? attrs.get("type") ?? "",
    value: spec.value ?? "",
    checked: Boolean(spec.checked),
    disabled: Boolean(spec.disabled),
    isConnected: spec.isConnected !== false,
    isContentEditable: Boolean(spec.isContentEditable),
    get innerText() {
      if (explicitText !== undefined) return explicitText;
      return el.children.map((c) => c.innerText || "").join(" ").trim();
    },
    get textContent() {
      if (explicitText !== undefined) return explicitText;
      return el.children.map((c) => c.textContent || "").join(" ").trim();
    },
    parentElement: null,
    children: [],
    childNodes: [],
    shadowRoot: null,
    __style: style,
    __rect: rect,
    get childElementCount() {
      return el.children.length;
    },
    getAttribute(name) {
      const k = String(name).toLowerCase();
      return attrs.has(k) ? attrs.get(k) : null;
    },
    hasAttribute(name) {
      return attrs.has(String(name).toLowerCase());
    },
    setAttribute(name, value) {
      attrs.set(String(name).toLowerCase(), String(value));
    },
    getBoundingClientRect() {
      return { ...el.__rect };
    },
    getRootNode() {
      return el.__rootNode || { host: null };
    },
    closest(selector) {
      const parts = selector.split(",").map((s) => s.trim().toLowerCase());
      let cur = el;
      while (cur) {
        if (matchesSimpleSelector(cur, parts)) return cur;
        cur = cur.parentElement;
      }
      return null;
    },
    querySelector(selector) {
      const parts = selector.split(",").map((s) => s.trim().toLowerCase());
      const queue = [...el.children];
      while (queue.length > 0) {
        const cur = queue.shift();
        if (matchesSimpleSelector(cur, parts)) return cur;
        queue.push(...cur.children);
      }
      return null;
    },
    querySelectorAll(selector) {
      const out = [];
      const parts = selector.split(",").map((s) => s.trim().toLowerCase());
      const queue = [...el.children];
      while (queue.length > 0) {
        const cur = queue.shift();
        if (matchesSimpleSelector(cur, parts)) out.push(cur);
        queue.push(...cur.children);
      }
      return out;
    },
    scrollIntoView() {},
    focus() {},
    click() {},
    dispatchEvent() {
      return true;
    }
  };
  for (const child of spec.children || []) {
    child.parentElement = el;
    el.children.push(child);
    el.childNodes.push(child);
  }
  return el;
}

function matchesSimpleSelector(el, parts) {
  if (!el || el.nodeType !== 1) return false;
  const tag = el.tagName.toLowerCase();
  for (const p of parts) {
    if (p === tag) return true;
    if (p.startsWith("#") && el.id && `#${el.id.toLowerCase()}` === p) return true;
    const roleMatch = p.match(/^\[role=['"]?([^'"\]]+)['"]?\]$/);
    if (roleMatch && (el.getAttribute("role") || "").toLowerCase() === roleMatch[1]) return true;
    const attrPresence = p.match(/^\[([a-z-]+)\]$/);
    if (attrPresence && el.hasAttribute(attrPresence[1])) return true;
    const inputTypeMatch = p.match(/^input\[type=['"]?([^'"\]]+)['"]?\]$/);
    if (inputTypeMatch && tag === "input" && (el.type || "").toLowerCase() === inputTypeMatch[1]) return true;
  }
  return false;
}

function loadContentScriptHarness(body, { hitTestTop = null, innerWidth = 1280, innerHeight = 800 } = {}) {
  let messageListener = null;
  const document = {
    body,
    documentElement: makeElement({ tagName: "HTML", rect: { left: 0, top: 0, right: innerWidth, bottom: innerHeight, width: innerWidth, height: innerHeight } }),
    title: "Test Page",
    querySelector: (sel) => body.querySelector(sel),
    querySelectorAll: (sel) => body.querySelectorAll(sel),
    elementsFromPoint: (x, y) => {
      if (typeof hitTestTop === "function") return hitTestTop(x, y);
      return hitTestTop ? [hitTestTop] : [];
    }
  };
  body.parentElement = document.documentElement;
  const windowObj = {
    innerWidth,
    innerHeight,
    scrollX: 0,
    scrollY: 0,
    getComputedStyle: (el) => el.__style || null,
    dispatchEvent: () => true
  };
  const chrome = {
    runtime: {
      onMessage: {
        addListener(fn) {
          messageListener = fn;
        }
      }
    }
  };
  class FakeEvent {
    constructor(type, init = {}) {
      this.type = type;
      Object.assign(this, init);
    }
  }
  class FakeHTMLInputElement {}
  class FakeHTMLTextAreaElement {}
  class FakeShadowRoot {}

  const sandbox = {
    window: windowObj,
    document,
    location: { href: "https://example.test/form" },
    chrome,
    Event: FakeEvent,
    InputEvent: FakeEvent,
    KeyboardEvent: FakeEvent,
    MouseEvent: FakeEvent,
    PointerEvent: FakeEvent,
    HTMLInputElement: FakeHTMLInputElement,
    HTMLTextAreaElement: FakeHTMLTextAreaElement,
    ShadowRoot: FakeShadowRoot,
    console,
    setTimeout,
    clearTimeout,
    setInterval,
    clearInterval,
    Promise
  };
  vm.runInNewContext(CONTENT_JS, sandbox, { filename: "content.js" });

  return {
    send(action, params = {}) {
      return new Promise((resolve) => {
        messageListener({ __cmcp: true, action, params }, {}, (resp) => resolve(resp));
      });
    }
  };
}

function loadBackgroundHarness({ tabs = [], tabGroups = [], sendMessageImpl, executeScriptImpl } = {}) {
  const listeners = {
    runtimeOnMessage: null,
    tabsOnRemoved: null
  };
  const storage = {};
  let nextTabId = 100;
  let nextGroupId = 10;
  let activeSocket = null;
  const scriptCalls = [];
  const tabStore = tabs.map((t) => ({ groupId: -1, status: "complete", windowId: 1, active: false, ...t }));
  const groupStore = tabGroups.map((g) => ({ windowId: 1, color: "blue", ...g }));

  class FakeWebSocket {
    static OPEN = 1;
    static CONNECTING = 0;
    static CLOSED = 3;
    constructor(url) {
      this.url = url;
      this.readyState = FakeWebSocket.OPEN;
      this.sent = [];
      activeSocket = this;
    }
    send(data) {
      this.sent.push(JSON.parse(data));
    }
    close() {
      this.readyState = FakeWebSocket.CLOSED;
    }
  }

  const chrome = {
    runtime: {
      getManifest: () => ({ version: "0.1.0" }),
      getURL: (p) => `chrome-extension://test/${p}`,
      onMessage: { addListener: (fn) => { listeners.runtimeOnMessage = fn; } },
      onStartup: { addListener: () => {} },
      onInstalled: { addListener: () => {} }
    },
    action: {
      setBadgeText: () => {},
      setBadgeBackgroundColor: () => {}
    },
    storage: {
      local: {
        get: async () => ({ port: 18923, token: "a".repeat(64), enabled: true, readOnly: false, ...storage }),
        set: async (obj) => { Object.assign(storage, obj); }
      }
    },
    alarms: {
      create: () => {},
      onAlarm: { addListener: () => {} }
    },
    tabs: {
      query: async (q = {}) => tabStore.filter((t) => (!q.active || t.active)),
      get: async (id) => {
        const found = tabStore.find((t) => t.id === id);
        if (!found) throw new Error(`No tab with id ${id}`);
        return found;
      },
      create: async ({ url, active }) => {
        const created = { id: nextTabId++, url, title: "New", status: "complete", windowId: 1, groupId: -1, active: Boolean(active) };
        tabStore.push(created);
        return created;
      },
      update: async (id, patch) => {
        const found = tabStore.find((t) => t.id === id);
        if (!found) throw new Error(`No tab with id ${id}`);
        Object.assign(found, patch);
        return found;
      },
      remove: async (id) => {
        const idx = tabStore.findIndex((t) => t.id === id);
        if (idx >= 0) tabStore.splice(idx, 1);
        if (listeners.tabsOnRemoved) listeners.tabsOnRemoved(id);
      },
      group: async ({ groupId, tabIds }) => {
        const gid = groupId ?? nextGroupId++;
        if (!groupStore.some((g) => g.id === gid)) {
          groupStore.push({ id: gid, title: "", windowId: 1, color: "blue" });
        }
        for (const tid of tabIds) {
          const found = tabStore.find((t) => t.id === tid);
          if (found) found.groupId = gid;
        }
        return gid;
      },
      sendMessage: sendMessageImpl || (async (_tabId, msg) => ({ ok: true, data: msg.action === "__ping" ? {} : { mocked: true } })),
      onUpdated: { addListener: () => {}, removeListener: () => {} },
      onRemoved: { addListener: (fn) => { listeners.tabsOnRemoved = fn; } }
    },
    tabGroups: {
      get: async (id) => {
        const found = groupStore.find((g) => g.id === id);
        if (!found) throw new Error(`No group ${id}`);
        return found;
      },
      query: async (q = {}) => groupStore.filter((g) => (!q.title || g.title === q.title) && (q.windowId === undefined || g.windowId === q.windowId)),
      update: async (id, patch) => {
        const found = groupStore.find((g) => g.id === id);
        if (found) Object.assign(found, patch);
        return found;
      }
    },
    windows: {
      update: async () => {}
    },
    scripting: {
      executeScript: executeScriptImpl || (async (details) => {
        scriptCalls.push(details);
        return [{ result: { installed: true } }];
      })
    }
  };

  const sandbox = {
    chrome,
    WebSocket: FakeWebSocket,
    fetch: async () => ({ ok: false }),
    navigator: { userAgent: "TestBrowser/1.0" },
    URL,
    console,
    setTimeout,
    clearTimeout,
    setInterval,
    clearInterval,
    Promise
  };
  vm.runInNewContext(BACKGROUND_JS, sandbox, { filename: "background.js" });

  return {
    tabStore,
    groupStore,
    scriptCalls,
    async sendCommand(action, params = {}) {
      // Wait one tick so initial loadConfig().then(connect) completes
      await new Promise((r) => setTimeout(r, 15));
      assert.ok(activeSocket, "background socket should be initialized");
      const before = activeSocket.sent.length;
      const id = `test_${Math.random().toString(36).slice(2)}`;
      await activeSocket.onmessage({ data: JSON.stringify({ type: "command", id, action, params }) });
      const reply = activeSocket.sent.slice(before).find((m) => m.type === "result" && m.id === id);
      assert.ok(reply, `expected result message for ${action}`);
      return reply;
    }
  };
}

// ---------- server/index.mjs schema & helpers ----------

test("server/index.mjs exposes required schemas cleanly without side effects", () => {
  const listTabsTool = TOOLS.find((t) => t.name === "list_tabs");
  assert.ok(listTabsTool, "list_tabs tool should exist");
  assert.equal(listTabsTool.inputSchema.properties.includeAllTabs?.type, "boolean");

  const typeTool = TOOLS.find((t) => t.name === "type");
  assert.ok(typeTool, "type tool should exist");
  assert.equal(typeTool.inputSchema.properties.sensitive?.type, "boolean");

  for (const name of ["get_dom_snapshot", "click", "type", "select_option", "press_key", "scroll", "wait_for", "get_text"]) {
    const tool = TOOLS.find((t) => t.name === name);
    assert.ok(tool, `${name} tool should exist`);
    assert.deepEqual(
      tool.inputSchema.properties.dialogPolicy?.enum,
      ["auto_accept", "auto_dismiss", "passthrough"],
      `${name} should accept dialogPolicy enum`
    );
  }
});

test("DIALOG_BLOCKED error classification & formatting", () => {
  assert.equal(isContentCommandAction("click"), true);
  assert.equal(isContentCommandAction("get_dom_snapshot"), true);
  assert.equal(isContentCommandAction("eval"), true);
  assert.equal(isContentCommandAction("list_tabs"), false);

  const err = createDialogBlockedError("click", 12000);
  assert.equal(err.code, DIALOG_BLOCKED_CODE);
  assert.equal(err.hint, DIALOG_BLOCKED_HINT);
  assert.match(err.message, /DIALOG_BLOCKED/);
  assert.match(err.message, /alert\/confirm\/prompt/);

  const formatted = JSON.parse(formatToolError(err));
  assert.equal(formatted.ok, false);
  assert.equal(formatted.code, "DIALOG_BLOCKED");
  assert.match(formatted.hint, /dialogPolicy/);
});

test("sensitive type audit masking helpers", () => {
  assert.equal(isSensitiveTypeArgs({ text: "hello" }), false);
  assert.equal(isSensitiveTypeArgs({ text: "s3cr3t", sensitive: true }), true);
  assert.equal(isSensitiveTypeArgs({ selector: "input[type='password']", text: "pw" }), true);
  assert.equal(isSensitiveTypeArgs({ selector: "[autocomplete='new-password']", text: "pw" }), true);

  const maskedArgs = sanitizeToolArgsForLog("type", { text: "super-secret", sensitive: true });
  assert.equal(maskedArgs.text, "[REDACTED]");
  assert.equal(maskedArgs.sensitive, true);

  const maskedRes1 = maskTypeResult({ typed: true, value: "super-secret" }, { sensitive: true });
  assert.equal(maskedRes1.value, "[REDACTED]");
  assert.equal(maskedRes1.sensitive, true);

  const maskedRes2 = maskTypeResult({ typed: true, value: "super-secret", sensitive: true }, { ref: "b1" });
  assert.equal(maskedRes2.value, "[REDACTED]");
  assert.equal(maskedRes2.sensitive, true);

  const normalRes = maskTypeResult({ typed: true, value: "hello" }, { ref: "b1" });
  assert.equal(normalRes.value, "hello");
  assert.equal(normalRes.sensitive, undefined);
});

// ---------- content.js behavior via Node vm ----------

test("content.js captures div buttons with >3 children, data-action, and aria-disabled='true' without duplicating inner spans", async () => {
  const icon = makeElement({ tagName: "SPAN", innerText: "★", style: { cursor: "pointer" } });
  const labelWrap = makeElement({ tagName: "DIV", innerText: "Deploy", style: { cursor: "pointer" } });
  const subtitle = makeElement({ tagName: "SPAN", innerText: "Prod", style: { cursor: "pointer" } });
  const badge = makeElement({ tagName: "SPAN", innerText: "3", style: { cursor: "pointer" } });
  const chevron = makeElement({ tagName: "SPAN", innerText: "›", style: { cursor: "pointer" } });

  const richClickableDiv = makeElement({
    tagName: "DIV",
    id: "rich-btn",
    style: { cursor: "pointer" },
    rect: { left: 10, top: 10, right: 200, bottom: 50, width: 190, height: 40 },
    children: [icon, labelWrap, subtitle, badge, chevron]
  });

  const innerRoleSpan = makeElement({ tagName: "SPAN", innerText: "Submit", style: { cursor: "pointer" } });
  const disabledRoleDiv = makeElement({
    tagName: "DIV",
    id: "disabled-submit",
    attrs: { role: "button", "aria-disabled": "true" },
    style: { pointerEvents: "none", cursor: "not-allowed" },
    rect: { left: 10, top: 70, right: 150, bottom: 110, width: 140, height: 40 },
    children: [innerRoleSpan]
  });

  const dataActionDiv = makeElement({
    tagName: "DIV",
    id: "act-div",
    attrs: { "data-action": "open-menu" },
    innerText: "Menu",
    rect: { left: 10, top: 130, right: 120, bottom: 170, width: 110, height: 40 }
  });

  const body = makeElement({
    tagName: "BODY",
    rect: { left: 0, top: 0, right: 1280, bottom: 800, width: 1280, height: 800 },
    children: [richClickableDiv, disabledRoleDiv, dataActionDiv]
  });

  const harness = loadContentScriptHarness(body);
  const res = await harness.send("get_dom_snapshot", { includeViewportOnly: false, clusterRepeated: false });
  assert.equal(res.ok, true);
  assert.equal(res.data.elements, 3, `unexpected snapshot:\n${res.data.snapshot}`);
  assert.match(res.data.snapshot, /#rich-btn/);
  assert.match(res.data.snapshot, /#disabled-submit .*\[disabled\]/);
  assert.match(res.data.snapshot, /#act-div/);
});

test("content.js keeps form controls scrolled inside internal scroll containers when includeViewportOnly=false", async () => {
  const hiddenBlocker = makeElement({ tagName: "DIV", rect: { left: 0, top: 0, right: 1280, bottom: 800, width: 1280, height: 800 } });
  const inputAbove = makeElement({
    tagName: "INPUT",
    id: "scrolled-above",
    type: "text",
    value: "alice",
    rect: { left: 20, top: -300, right: 220, bottom: -260, width: 200, height: 40 }
  });
  const inputBelow = makeElement({
    tagName: "INPUT",
    id: "scrolled-below",
    type: "text",
    value: "bob",
    rect: { left: 20, top: 900, right: 220, bottom: 940, width: 200, height: 40 }
  });
  const scrollContainer = makeElement({
    tagName: "DIV",
    style: { overflowY: "auto" },
    rect: { left: 10, top: 100, right: 400, bottom: 400, width: 390, height: 300 },
    children: [inputAbove, inputBelow]
  });
  const overflowWrapper = makeElement({
    tagName: "DIV",
    style: { overflowY: "hidden" },
    rect: { left: 0, top: 80, right: 420, bottom: 420, width: 420, height: 340 },
    children: [scrollContainer]
  });
  const body = makeElement({
    tagName: "BODY",
    rect: { left: 0, top: 0, right: 1280, bottom: 800, width: 1280, height: 800 },
    children: [overflowWrapper]
  });

  const harness = loadContentScriptHarness(body, { hitTestTop: hiddenBlocker });

  const fullRes = await harness.send("get_dom_snapshot", { includeViewportOnly: false, clusterRepeated: false });
  assert.equal(fullRes.ok, true);
  assert.equal(fullRes.data.elements, 2, `expected both scrolled inputs:\n${fullRes.data.snapshot}`);
  assert.match(fullRes.data.snapshot, /#scrolled-above/);
  assert.match(fullRes.data.snapshot, /#scrolled-below/);

  const vpRes = await harness.send("get_dom_snapshot", { includeViewportOnly: true, clusterRepeated: false });
  assert.equal(vpRes.ok, true);
  assert.equal(vpRes.data.elements, 0, "viewport-only snapshot should exclude scrolled-out inputs");
});

test("content.js redacts password values in get_dom_snapshot and masks sensitive type responses", async () => {
  const pwInput = makeElement({
    tagName: "INPUT",
    id: "pw-field",
    type: "PASSWORD",
    value: "MyTopSecret123!"
  });
  const emptyPwInput = makeElement({
    tagName: "INPUT",
    id: "pw-empty",
    attrs: { autocomplete: "new-password" },
    type: "text",
    value: ""
  });
  const tokenInput = makeElement({
    tagName: "INPUT",
    id: "api-token",
    type: "text",
    value: "public-hint"
  });
  const body = makeElement({
    tagName: "BODY",
    children: [pwInput, emptyPwInput, tokenInput]
  });

  const harness = loadContentScriptHarness(body);
  const snapRes = await harness.send("get_dom_snapshot", { includeViewportOnly: false });
  assert.equal(snapRes.ok, true);
  assert.doesNotMatch(snapRes.data.snapshot, /MyTopSecret123!/);
  assert.match(snapRes.data.snapshot, /#pw-field val="\[REDACTED\]"/);
  assert.doesNotMatch(snapRes.data.snapshot, /#pw-empty .*val=/);

  const typePwRes = await harness.send("type", { selector: "#pw-field", text: "NewSecret!456" });
  assert.equal(typePwRes.ok, true);
  assert.equal(typePwRes.data.value, "[REDACTED]");
  assert.equal(typePwRes.data.sensitive, true);
  assert.equal(pwInput.value, "NewSecret!456");

  const typeSensitiveRes = await harness.send("type", { selector: "#api-token", text: "tok_live_999", sensitive: true });
  assert.equal(typeSensitiveRes.ok, true);
  assert.equal(typeSensitiveRes.data.value, "[REDACTED]");
  assert.equal(typeSensitiveRes.data.sensitive, true);
  assert.equal(tokenInput.value, "tok_live_999");

  const typeNormalRes = await harness.send("type", { selector: "#api-token", text: "plain-text" });
  assert.equal(typeNormalRes.ok, true);
  assert.equal(typeNormalRes.data.value, "plain-text");
  assert.equal(typeNormalRes.data.sensitive, undefined);
});

// ---------- background.js behavior via Node vm ----------

test("background.js list_tabs scopes to AI tab group by default and supports includeAllTabs=true", async () => {
  const userTab = { id: 1, title: "Bank", url: "https://example.org/private", groupId: -1, active: true };
  const harnessNoGroup = loadBackgroundHarness({ tabs: [userTab], tabGroups: [] });

  const emptyScoped = await harnessNoGroup.sendCommand("list_tabs", {});
  assert.equal(emptyScoped.ok, true);
  assert.equal(emptyScoped.data.count, 0);
  assert.equal(emptyScoped.data.totalTabs, 1);
  assert.equal(emptyScoped.data.filtered, true);
  assert.match(emptyScoped.data.hint, /includeAllTabs=true/);

  const allRes = await harnessNoGroup.sendCommand("list_tabs", { includeAllTabs: true });
  assert.equal(allRes.ok, true);
  assert.equal(allRes.data.count, 1);
  assert.equal(allRes.data.filtered, false);

  const aiTab = { id: 2, title: "Docs", url: "https://example.com/docs", groupId: 7, active: false };
  const harnessWithGroup = loadBackgroundHarness({
    tabs: [userTab, aiTab],
    tabGroups: [{ id: 7, title: "ComputerMcp", color: "blue" }]
  });

  const scopedRes = await harnessWithGroup.sendCommand("list_tabs", {});
  assert.equal(scopedRes.ok, true);
  assert.equal(scopedRes.data.filtered, true);
  assert.equal(scopedRes.data.totalTabs, 2);
  assert.equal(scopedRes.data.count, 1);
  assert.equal(scopedRes.data.tabs[0].tabId, 2);

  const allRes2 = await harnessWithGroup.sendCommand("list_tabs", { includeAllTabs: true });
  assert.equal(allRes2.ok, true);
  assert.equal(allRes2.data.filtered, false);
  assert.equal(allRes2.data.count, 2);
});

test("background.js installs MAIN world dialog hook with capped log and emits DIALOG_BLOCKED on live-tab timeout", async () => {
  const aiTab = { id: 5, title: "App", url: "https://example.com/app", groupId: 7, active: true };
  let capturedHook = null;
  let capturedPolicy = null;

  const harness = loadBackgroundHarness({
    tabs: [aiTab],
    tabGroups: [{ id: 7, title: "ComputerMcp", color: "blue" }],
    executeScriptImpl: async (details) => {
      if (details.world === "MAIN") {
        capturedHook = details.func;
        capturedPolicy = details.args[0];
      }
      return [{ result: { installed: true } }];
    },
    sendMessageImpl: async (_tabId, msg) => {
      if (msg.action === "__ping") return { ok: true };
      return new Promise(() => {
        // simulate native alert/confirm/prompt blocking content script forever
      });
    }
  });

  const res = await harness.sendCommand("click", {
    tabId: 5,
    selector: "#submit",
    dialogPolicy: "auto_accept",
    timeoutMs: 500
  });
  assert.equal(res.ok, false);
  assert.equal(res.code, "DIALOG_BLOCKED");
  assert.match(res.error, /DIALOG_BLOCKED/);
  assert.match(res.hint, /alert\/confirm\/prompt/);
  assert.equal(capturedPolicy, "auto_accept");
  assert.equal(typeof capturedHook, "function");

  // Execute the real MAIN-world hook function against a fake window and verify 20-entry cap
  const fakeWindow = {
    alert: () => { throw new Error("native alert should not fire"); },
    confirm: () => { throw new Error("native confirm should not fire"); },
    prompt: () => { throw new Error("native prompt should not fire"); }
  };
  const ctx = { window: fakeWindow, Date };
  vm.runInNewContext(`(${capturedHook.toString()})("auto_accept")`, ctx);

  for (let i = 0; i < 25; i++) {
    fakeWindow.alert(`msg-${i}`);
  }
  assert.equal(fakeWindow.__cmcpDialogLog.length, 20);
  assert.equal(fakeWindow.__cmcpDialogLog[0].message, "msg-5");
  assert.equal(fakeWindow.__cmcpDialogLog[19].message, "msg-24");
  assert.equal(fakeWindow.confirm("ok?"), true);
  assert.equal(fakeWindow.prompt("name?", "default"), "default");

  // Switch policy to auto_dismiss without double-wrapping
  vm.runInNewContext(`(${capturedHook.toString()})("auto_dismiss")`, ctx);
  assert.equal(fakeWindow.confirm("ok?"), false);
  assert.equal(fakeWindow.prompt("name?", "default"), null);
  assert.equal(fakeWindow.__cmcpDialogLog.length, 20);
});

test("server/index.mjs exposes run_steps schema and redacts sensitive type steps", () => {
  const runStepsTool = TOOLS.find((t) => t.name === "run_steps");
  assert.ok(runStepsTool, "run_steps tool must be registered");
  assert.deepEqual(runStepsTool.inputSchema.required, ["steps"]);
  const sanitized = sanitizeToolArgsForLog("run_steps", {
    tabId: 10,
    steps: [
      { action: "click", selector: "#a" },
      { action: "type", selector: "#pwd", text: "secret123", sensitive: true },
      { action: "type", selector: "#note", text: "无" }
    ]
  });
  assert.equal(sanitized.steps[1].text, "[REDACTED]");
  assert.equal(sanitized.steps[2].text, "无");
});

test("background.js run_steps executes batched actions, inherits defaults, and respects stopOnError", async () => {
  const aiTab = { id: 9, title: "Form", url: "https://example.com/form", groupId: 7, active: true };
  const calls = [];
  const harness = loadBackgroundHarness({
    tabs: [aiTab],
    tabGroups: [{ id: 7, title: "ComputerMcp", color: "blue" }],
    executeScriptImpl: async () => [{ result: { installed: true } }],
    sendMessageImpl: async (tabId, msg) => {
      if (msg.action === "__ping") return { ok: true };
      calls.push({ tabId, action: msg.action, params: msg.params });
      if (msg.action === "click" && msg.params?.selector === "#fail") {
        return { ok: false, error: "element not found" };
      }
      return { ok: true, data: { action: msg.action, ok: true } };
    }
  });

  const okRes = await harness.sendCommand("run_steps", {
    tabId: 9,
    dialogPolicy: "auto_accept",
    includeSnapshotAfter: true,
    steps: [
      { action: "click", selector: "#li_1_0" },
      { action: "type", selector: "#note", text: "无" },
      { action: "wait_ms", ms: 5 },
      { action: "click", selector: "#submitBtn" }
    ]
  });
  assert.equal(okRes.ok, true);
  assert.equal(okRes.data.ok, true);
  assert.equal(okRes.data.totalSteps, 4);
  assert.equal(okRes.data.executedSteps, 4);
  assert.equal(okRes.data.failedSteps, 0);
  assert.ok(okRes.data.snapshotAfter);
  assert.deepEqual(
    calls.map((c) => c.action),
    ["click", "type", "click", "get_dom_snapshot"]
  );
  assert.equal(calls[0].params.dialogPolicy, "auto_accept");

  const stopRes = await harness.sendCommand("run_steps", {
    tabId: 9,
    stopOnError: true,
    steps: [
      { action: "click", selector: "#fail" },
      { action: "click", selector: "#never-reached" }
    ]
  });
  assert.equal(stopRes.ok, true);
  assert.equal(stopRes.data.ok, false);
  assert.equal(stopRes.data.executedSteps, 1);
  assert.equal(stopRes.data.failedSteps, 1);

  const tooMany = await harness.sendCommand("run_steps", {
    tabId: 9,
    steps: Array.from({ length: 26 }, () => ({ action: "wait_ms", ms: 0 }))
  });
  assert.equal(tooMany.ok, false);
  assert.match(tooMany.error, /1 到 25/);
});
