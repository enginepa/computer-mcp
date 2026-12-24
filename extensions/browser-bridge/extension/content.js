// ComputerMcp Browser Bridge — Content Script (Zero DOM Pollution, Shadow DOM + SPA Ready)

(() => {
  if (window.__cmcpBrowserBridgeLoaded) return;
  window.__cmcpBrowserBridgeLoaded = true;

  const refMap = new Map(); // refId ("b1") -> Element
  let snapshotVersion = 0;
  let lastSnapshotEntries = new Map(); // signatureKey -> renderedLine
  let lastSnapshotUrl = "";

  const INTERACTIVE_TAGS = new Set([
    "A",
    "BUTTON",
    "INPUT",
    "TEXTAREA",
    "SELECT",
    "OPTION",
    "SUMMARY",
    "DETAILS",
    "LABEL"
  ]);

  const INTERACTIVE_ROLES = new Set([
    "button",
    "link",
    "textbox",
    "searchbox",
    "combobox",
    "listbox",
    "option",
    "menuitem",
    "menuitemcheckbox",
    "menuitemradio",
    "tab",
    "switch",
    "checkbox",
    "radio",
    "slider",
    "spinbutton",
    "treeitem"
  ]);

  function normalizeText(str, maxLen = 100) {
    if (!str) return "";
    const cleaned = String(str).replace(/\s+/g, " ").trim();
    if (cleaned.length <= maxLen) return cleaned;
    return cleaned.slice(0, maxLen - 1) + "…";
  }

  // Deep elementsFromPoint that pierces open ShadowRoot chains
  function deepElementsFromPoint(x, y) {
    const chain = [];
    let root = document;
    const seenRoots = new Set();
    while (root && !seenRoots.has(root)) {
      seenRoots.add(root);
      const hits = typeof root.elementsFromPoint === "function" ? root.elementsFromPoint(x, y) : [];
      if (!hits || hits.length === 0) break;
      for (const h of hits) {
        if (!chain.includes(h)) chain.push(h);
      }
      const top = hits[0];
      if (top && top.shadowRoot) {
        root = top.shadowRoot;
      } else {
        break;
      }
    }
    return chain;
  }

  function isOccludedInViewport(el, rect) {
    const vw = window.innerWidth;
    const vh = window.innerHeight;
    // Only hit-test elements currently intersecting the viewport
    const visLeft = Math.max(0, rect.left);
    const visRight = Math.min(vw, rect.right);
    const visTop = Math.max(0, rect.top);
    const visBottom = Math.min(vh, rect.bottom);
    if (visRight - visLeft < 2 || visBottom - visTop < 2) return false;

    const cx = (visLeft + visRight) / 2;
    const cy = (visTop + visBottom) / 2;
    const hits = deepElementsFromPoint(cx, cy);
    if (hits.length === 0) return false;

    const top = hits[0];
    if (top === el || el.contains(top) || top.contains(el)) return false;
    // Allow clicking an associated <label> wrapping or targeting the control
    if (el.id && top.tagName === "LABEL" && top.getAttribute("for") === el.id) return false;
    return true;
  }

  function isPasswordField(el) {
    if (!el || el.nodeType !== 1) return false;
    const tag = (el.tagName || "").toUpperCase();
    if (tag !== "INPUT" && tag !== "TEXTAREA") return false;
    const type = String(el.getAttribute?.("type") || el.type || "").trim().toLowerCase();
    if (tag === "INPUT" && type === "password") return true;
    const autocomplete = String(el.getAttribute?.("autocomplete") || "").trim().toLowerCase();
    if (autocomplete.includes("current-password") || autocomplete.includes("new-password") || autocomplete.includes("password")) {
      return true;
    }
    return false;
  }

  function hasScrollableAncestor(el) {
    let cur = el.parentElement || (typeof ShadowRoot !== "undefined" && el.getRootNode?.() instanceof ShadowRoot ? el.getRootNode().host : null);
    let depth = 0;
    while (cur && cur !== document.documentElement && cur !== document.body && depth < 25) {
      depth++;
      const style = window.getComputedStyle(cur);
      if (style) {
        const ovx = style.overflowX;
        const ovy = style.overflowY;
        if (ovx === "auto" || ovx === "scroll" || ovy === "auto" || ovy === "scroll") {
          return true;
        }
      }
      cur = cur.parentElement || (typeof ShadowRoot !== "undefined" && cur.getRootNode?.() instanceof ShadowRoot ? cur.getRootNode().host : null);
    }
    return false;
  }

  function isClippedByAncestor(el, rect, includeViewportOnly = false) {
    let cur = el.parentElement || (typeof ShadowRoot !== "undefined" && el.getRootNode?.() instanceof ShadowRoot ? el.getRootNode().host : null);
    let left = rect.left;
    let right = rect.right;
    let top = rect.top;
    let bottom = rect.bottom;
    let depth = 0;
    while (cur && cur !== document.documentElement && depth < 25) {
      depth++;
      const style = window.getComputedStyle(cur);
      if (style) {
        if (style.display === "none" || style.visibility === "hidden" || parseFloat(style.opacity) === 0) {
          return true;
        }
        if (cur.hasAttribute?.("inert")) return true;
        const ovx = style.overflowX;
        const ovy = style.overflowY;
        if (ovx === "hidden" || ovx === "clip" || ovy === "hidden" || ovy === "clip") {
          const cr = cur.getBoundingClientRect();
          // Always reject collapsed / sr-only hidden wrappers even when scanning off-viewport elements
          if (cr.width < 3 || cr.height < 3) return true;
          // Only apply viewport/scroll-container clipping intersection when includeViewportOnly is true
          if (includeViewportOnly) {
            left = Math.max(left, cr.left);
            right = Math.min(right, cr.right);
            top = Math.max(top, cr.top);
            bottom = Math.min(bottom, cr.bottom);
            if (right - left < 3 || bottom - top < 3) return true;
          }
        }
        const clipPath = style.clipPath;
        if (clipPath && (clipPath.includes("inset(50%") || clipPath.includes("inset(100%") || clipPath === "circle(0px)" || clipPath === "polygon(0px 0px)")) {
          return true;
        }
      }
      cur = cur.parentElement || (typeof ShadowRoot !== "undefined" && cur.getRootNode?.() instanceof ShadowRoot ? cur.getRootNode().host : null);
    }
    return false;
  }

  // 5-layer anti-honeypot visibility & occlusion funnel
  function isElementVisible(el, options = {}) {
    if (!el || !el.isConnected) return false;
    if (el.hasAttribute?.("inert")) return false;
    const includeViewportOnly = Boolean(options.includeViewportOnly);

    // Layer 1: Native Chromium checkVisibility (handles display, visibility, ancestor opacity, content-visibility)
    if (typeof el.checkVisibility === "function") {
      try {
        if (!el.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true, contentVisibilityAuto: true })) {
          return false;
        }
      } catch {
        // fallback below
      }
    }

    const style = window.getComputedStyle(el);
    if (!style) return false;
    if (style.display === "none" || style.visibility === "hidden" || parseFloat(style.opacity) === 0) {
      return false;
    }
    const isDisabledControl = Boolean(el.disabled) || el.getAttribute?.("aria-disabled") === "true";
    if (style.pointerEvents === "none" && !isDisabledControl) return false;
    const clip = style.clip;
    if (clip && (clip === "rect(0px, 0px, 0px, 0px)" || clip === "rect(1px, 1px, 1px, 1px)")) return false;
    const clipPath = style.clipPath;
    if (clipPath && (clipPath.includes("inset(50%") || clipPath.includes("inset(100%") || clipPath === "circle(0px)")) return false;

    // Layer 2: Minimum effective size & off-document negative-coordinate trap (-9999px honeypots)
    const rect = el.getBoundingClientRect();
    if (rect.width < 4 || rect.height < 4) return false;
    const docRight = rect.right + (window.scrollX || 0);
    const docBottom = rect.bottom + (window.scrollY || 0);
    const inScrollContainer = !includeViewportOnly && hasScrollableAncestor(el);
    if (!inScrollContainer && (docRight <= 2 || docBottom <= 2)) return false;
    if (inScrollContainer && (rect.left < -5000 || rect.top < -5000)) return false;

    // Layer 3: Anti-honeypot semantic shield on form inputs
    const tag = el.tagName;
    if (tag === "INPUT" || tag === "TEXTAREA") {
      if (el.getAttribute("aria-hidden") === "true") return false;
      if (el.getAttribute("tabindex") === "-1" && (el.getAttribute("autocomplete") === "off" || el.getAttribute("autocomplete") === "new-password")) {
        return false;
      }
    }

    // Layer 4: Ancestor overflow/clip-path intersection check
    if (isClippedByAncestor(el, rect, includeViewportOnly)) return false;

    // Layer 5: Viewport hit-test occlusion check (only when includeViewportOnly is enabled)
    if (includeViewportOnly && isOccludedInViewport(el, rect)) return false;

    return true;
  }

  const INTERACTIVE_ANCESTOR_SELECTOR =
    "a, button, [role='button'], [role='link'], [role='option'], [role='menuitem'], [role='tab'], [data-action], [aria-disabled], summary, label";
  const NESTED_INTERACTIVE_SELECTOR =
    "a, button, input, textarea, select, [role='button'], [role='link'], [data-action]";

  function hasInteractiveCursorAncestor(el) {
    let cur = el.parentElement;
    let depth = 0;
    while (cur && cur !== document.body && cur !== document.documentElement && depth < 6) {
      depth++;
      const ps = window.getComputedStyle(cur);
      if (ps && ps.cursor === "pointer" && cur.childElementCount <= 12) {
        if (!cur.querySelector?.(NESTED_INTERACTIVE_SELECTOR)) {
          const pTxt = normalizeText(
            cur.innerText || cur.textContent || cur.getAttribute?.("aria-label") || cur.getAttribute?.("title") || "",
            60
          );
          if (pTxt.length > 0) return true;
        }
      }
      cur = cur.parentElement;
    }
    return false;
  }

  function isInteractive(el) {
    if (!el || el.nodeType !== 1) return false;
    const tag = el.tagName;
    if (INTERACTIVE_TAGS.has(tag)) {
      if (tag === "INPUT" && (el.type || "").toLowerCase() === "hidden") return false;
      return true;
    }
    const role = (el.getAttribute("role") || "").toLowerCase();
    if (INTERACTIVE_ROLES.has(role)) return true;
    if (el.isContentEditable) return true;
    const tabIndex = el.getAttribute("tabindex");
    if (tabIndex !== null && tabIndex !== "-1") return true;
    if (typeof el.onclick === "function" || el.hasAttribute("onclick")) return true;
    if (el.hasAttribute("data-action")) {
      if (el.parentElement?.closest?.(INTERACTIVE_ANCESTOR_SELECTOR)) return false;
      return true;
    }
    if ((tag === "DIV" || tag === "SPAN") && el.hasAttribute("aria-disabled")) {
      if (el.parentElement?.closest?.(INTERACTIVE_ANCESTOR_SELECTOR)) return false;
      return true;
    }
    const style = window.getComputedStyle(el);
    if (style && style.cursor === "pointer" && el.childElementCount <= 12) {
      // Avoid duplicating inner <span>/<mark>/<div> that merely inherit cursor:pointer from an interactive ancestor
      if (el.parentElement?.closest?.(INTERACTIVE_ANCESTOR_SELECTOR)) {
        return false;
      }
      if (hasInteractiveCursorAncestor(el)) {
        return false;
      }
      // Avoid matching a broad clickable container that already wraps a real interactive control
      if (el.querySelector?.(NESTED_INTERACTIVE_SELECTOR)) {
        return false;
      }
      const txt = normalizeText(
        el.innerText || el.textContent || el.getAttribute("aria-label") || el.getAttribute("title") || "",
        60
      );
      if (txt.length > 0) return true;
    }
    return false;
  }

  // Deep querySelector supporting ">>>" to pierce open Shadow DOM
  function deepQuerySelector(selector, root = document) {
    if (!selector) return null;
    if (selector.includes(">>>")) {
      const parts = selector.split(">>>").map((s) => s.trim()).filter(Boolean);
      let current = root;
      for (const part of parts) {
        if (!current) return null;
        const found = current.querySelector(part);
        if (!found) return null;
        current = found.shadowRoot || found;
      }
      return current instanceof ShadowRoot ? current.host : current;
    }
    const direct = root.querySelector(selector);
    if (direct) return direct;
    // Fallback: search open shadow roots
    const queue = [root];
    while (queue.length > 0) {
      const node = queue.shift();
      const all = node.querySelectorAll ? node.querySelectorAll("*") : [];
      for (const el of all) {
        if (el.shadowRoot) {
          const hit = el.shadowRoot.querySelector(selector);
          if (hit) return hit;
          queue.push(el.shadowRoot);
        }
      }
    }
    return null;
  }

  function collectDeepText(root = document.body, maxChars = 6000) {
    const chunks = [];
    let total = 0;
    const skipTags = new Set(["SCRIPT", "STYLE", "NOSCRIPT", "SVG", "TEMPLATE"]);

    function walk(node) {
      if (!node || total >= maxChars) return;
      if (node.nodeType === 3) {
        const t = node.nodeValue.replace(/\s+/g, " ").trim();
        if (t) {
          chunks.push(t);
          total += t.length + 1;
        }
        return;
      }
      if (node.nodeType === 1) {
        if (skipTags.has(node.tagName)) return;
        const style = window.getComputedStyle(node);
        if (style && (style.display === "none" || style.visibility === "hidden")) return;
        if (node.shadowRoot) {
          walk(node.shadowRoot);
        }
        if (node.tagName === "IFRAME") {
          try {
            if (node.contentDocument?.body) walk(node.contentDocument.body);
          } catch {
            // cross-origin iframe
          }
          return;
        }
      }
      const children = node.childNodes;
      if (children) {
        for (let i = 0; i < children.length && total < maxChars; i++) {
          walk(children[i]);
        }
      }
    }

    walk(root);
    const out = chunks.join("\n").trim();
    return out.length > maxChars ? out.slice(0, maxChars) + "…" : out;
  }

  function resolveElement({ ref, selector }) {
    if (ref) {
      const el = refMap.get(String(ref));
      if (!el || !el.isConnected) {
        throw new Error(`元素 ${ref} 已失效或已从 DOM 移除，请重新调用 get_dom_snapshot。`);
      }
      return el;
    }
    if (selector) {
      const el = deepQuerySelector(selector, document);
      if (!el) throw new Error(`未找到匹配选择器 "${selector}" 的元素`);
      return el;
    }
    throw new Error("必须提供 ref 或 selector 参数");
  }

  function getDomSnapshot(params = {}) {
    const maxElements = Math.min(Math.max(Number(params.maxElements) || 120, 10), 400);
    const includeViewportOnly = Boolean(params.includeViewportOnly);
    const clusterRepeated = params.clusterRepeated !== false;
    const root = params.selector ? deepQuerySelector(params.selector, document) : document.body;
    if (!root) {
      throw new Error(`未找到根节点 selector="${params.selector}"`);
    }

    refMap.clear();
    snapshotVersion++;

    const lines = [];
    const currentEntries = new Map();
    let count = 0;
    let shadowRootCount = 0;
    let iframeCount = 0;
    let foldedRepeated = 0;
    let truncated = false;
    const vw = window.innerWidth;
    const vh = window.innerHeight;

    function getStructuralSignature(el) {
      const tag = el.tagName;
      if (tag === "SCRIPT" || tag === "STYLE" || tag === "NOSCRIPT" || tag === "TEMPLATE") return "";
      const rect = el.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) return "";
      const role = el.getAttribute("role") || "";
      const cls =
        typeof el.className === "string"
          ? el.className
              .trim()
              .split(/\s+/)
              .filter((c) => c && !/^(active|selected|current|focus|hover|open|first|last|odd|even)$/i.test(c))
              .map((c) => c.replace(/\d+/g, "#"))
              .sort()
              .slice(0, 4)
              .join(".")
          : "";
      const childTags = [];
      for (let k = 0; k < el.children.length && childTags.length < 4; k++) {
        childTags.push(el.children[k].tagName);
      }
      return `${tag}|${role}|${cls}|${childTags.join(",")}`;
    }

    function visit(node, inShadow = false, inFrame = false) {
      if (!node || truncated) return;
      if (node.nodeType === 1) {
        const tag = node.tagName;
        if (tag === "SCRIPT" || tag === "STYLE" || tag === "NOSCRIPT" || tag === "TEMPLATE") return;

        if (isInteractive(node) && isElementVisible(node, { includeViewportOnly })) {
          const rect = node.getBoundingClientRect();
          const inViewport = rect.bottom >= -50 && rect.top <= vh + 50 && rect.right >= -50 && rect.left <= vw + 50;
          if (!includeViewportOnly || inViewport) {
            if (count >= maxElements) {
              truncated = true;
              return;
            }
            const ref = `b${++count}`;
            refMap.set(ref, node);

            const role = node.getAttribute("role");
            const type = node.getAttribute("type");
            const typeLower = (type || "").toLowerCase();
            const tagDesc = type ? `${tag.toLowerCase()}[${type}]` : role ? `${tag.toLowerCase()}(${role})` : tag.toLowerCase();
            const label = normalizeText(
              node.getAttribute("aria-label") ||
                node.getAttribute("title") ||
                node.getAttribute("placeholder") ||
                (tag === "INPUT" || tag === "TEXTAREA" ? "" : node.innerText || node.textContent || ""),
              80
            );
            const extras = [];
            if (node.id) extras.push(`#${node.id}`);
            if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") {
              if (isPasswordField(node)) {
                if (node.value) extras.push('val="[REDACTED]"');
              } else {
                const val = normalizeText(node.value || "", 60);
                if (val) extras.push(`val="${val}"`);
              }
              if (typeLower === "checkbox" || typeLower === "radio") extras.push(node.checked ? "checked" : "unchecked");
            }
            if (node.disabled || node.getAttribute("aria-disabled") === "true") extras.push("[disabled]");
            if (node.getAttribute("aria-expanded") !== null) extras.push(`expanded=${node.getAttribute("aria-expanded")}`);
            if (node.getAttribute("aria-selected") === "true") extras.push("selected");
            if (tag === "A" && node.getAttribute("href")) {
              extras.push(`href="${normalizeText(node.getAttribute("href"), 50)}"`);
            }
            if (inShadow) extras.push("shadow");
            if (inFrame) extras.push("iframe");

            const cx = Math.round(rect.left + rect.width / 2);
            const cy = Math.round(rect.top + rect.height / 2);
            const extraStr = extras.length ? " " + extras.join(" ") : "";
            const rendered = `[${ref}] ${tagDesc} "${label}" (${cx},${cy})${extraStr}`;
            lines.push(rendered);
            const sigKey = `${tagDesc}|${node.id || ""}|${label}|${inShadow ? "s" : ""}${inFrame ? "f" : ""}`;
            const uniqueKey = currentEntries.has(sigKey) ? `${sigKey}#${count}` : sigKey;
            currentEntries.set(uniqueKey, rendered);
          }
        }

        if (node.shadowRoot) {
          shadowRootCount++;
          visit(node.shadowRoot, true, inFrame);
        }

        if (tag === "IFRAME") {
          try {
            if (node.contentDocument?.body) {
              iframeCount++;
              visit(node.contentDocument.body, inShadow, true);
            }
          } catch {
            // cross-origin iframe
          }
          return;
        }
      }

      const children = node.children || node.childNodes;
      if (children) {
        const elemChildren = [];
        for (let i = 0; i < children.length; i++) {
          if (children[i].nodeType === 1) elemChildren.push(children[i]);
        }

        if (clusterRepeated && elemChildren.length >= 6) {
          const sigs = elemChildren.map(getStructuralSignature);
          let i = 0;
          while (i < elemChildren.length && !truncated) {
            const sig = sigs[i];
            if (!sig) {
              visit(elemChildren[i], inShadow, inFrame);
              i++;
              continue;
            }
            let j = i + 1;
            while (j < elemChildren.length && sigs[j] === sig) j++;
            const runLen = j - i;
            if (runLen >= 6) {
              visit(elemChildren[i], inShadow, inFrame);
              visit(elemChildren[i + 1], inShadow, inFrame);
              visit(elemChildren[i + 2], inShadow, inFrame);
              const folded = runLen - 4;
              foldedRepeated += folded;
              lines.push(`... (已折叠 ${folded} 个同构重复项，传 clusterRepeated=false 可展开)`);
              visit(elemChildren[j - 1], inShadow, inFrame);
            } else {
              for (let k = i; k < j && !truncated; k++) {
                visit(elemChildren[k], inShadow, inFrame);
              }
            }
            i = j;
          }
        } else {
          for (let i = 0; i < elemChildren.length && !truncated; i++) {
            visit(elemChildren[i], inShadow, inFrame);
          }
        }
      }
    }

    visit(root, false, false);

    const header =
      `# domSnapshot=d${snapshotVersion} url="${location.href}" title="${normalizeText(document.title, 80)}" ` +
      `viewport=${vw}x${vh} scroll=${Math.round(window.scrollX)},${Math.round(window.scrollY)} ` +
      `elements=${count} shadowRoots=${shadowRootCount} iframes=${iframeCount}` +
      (foldedRepeated > 0 ? ` folded=${foldedRepeated}` : "") +
      ` truncated=${truncated}`;

    const useDiff = Boolean(params.diffFromLast) && lastSnapshotEntries.size > 0 && lastSnapshotUrl === location.href;
    let bodyText;
    let diffStats = null;
    if (useDiff) {
      const added = [];
      const changed = [];
      const removed = [];
      for (const [k, line] of currentEntries.entries()) {
        if (!lastSnapshotEntries.has(k)) {
          added.push(`+ ${line}`);
        } else {
          const prev = lastSnapshotEntries.get(k);
          // Compare without ref prefix ([bN]) to avoid spurious ref-shift diffs
          const prevNoRef = prev.replace(/^\[b\d+\]\s*/, "");
          const curNoRef = line.replace(/^\[b\d+\]\s*/, "");
          if (prevNoRef !== curNoRef) changed.push(`~ ${line}`);
        }
      }
      for (const [k, line] of lastSnapshotEntries.entries()) {
        if (!currentEntries.has(k)) removed.push(`- ${line}`);
      }
      diffStats = { added: added.length, changed: changed.length, removed: removed.length };
      bodyText = [...added, ...changed, ...removed].join("\n") || "(无元素变化)";
    } else {
      bodyText = lines.join("\n");
    }

    lastSnapshotEntries = currentEntries;
    lastSnapshotUrl = location.href;

    const result = {
      snapshotVersion,
      url: location.href,
      title: document.title,
      elements: count,
      shadowRoots: shadowRootCount,
      iframes: iframeCount,
      foldedRepeated,
      truncated,
      diffMode: useDiff,
      diffStats,
      snapshot: header + (useDiff ? " mode=diff\n" : "\n") + bodyText
    };

    if (params.includeTextSummary) {
      result.textSummary = collectDeepText(root, 1200);
    }

    return result;
  }

  function clickElement(params = {}) {
    const el = resolveElement(params);
    el.scrollIntoView({ behavior: "instant", block: "center", inline: "center" });
    const rect = el.getBoundingClientRect();
    const cx = rect.left + rect.width / 2;
    const cy = rect.top + rect.height / 2;
    const opts = { bubbles: true, cancelable: true, composed: true, clientX: cx, clientY: cy, button: 0 };

    if (typeof el.focus === "function") el.focus({ preventScroll: true });
    el.dispatchEvent(new PointerEvent("pointerdown", opts));
    el.dispatchEvent(new MouseEvent("mousedown", opts));
    el.dispatchEvent(new PointerEvent("pointerup", opts));
    el.dispatchEvent(new MouseEvent("mouseup", opts));
    el.click();

    if (params.doubleClick) {
      el.dispatchEvent(new MouseEvent("dblclick", opts));
    }

    return {
      clicked: true,
      tag: el.tagName.toLowerCase(),
      text: normalizeText(el.innerText || el.textContent || el.getAttribute("aria-label") || "", 60),
      url: location.href
    };
  }

  function setNativeValue(el, value) {
    const proto =
      el instanceof HTMLTextAreaElement
        ? HTMLTextAreaElement.prototype
        : el instanceof HTMLInputElement
          ? HTMLInputElement.prototype
          : null;
    const setter = proto ? Object.getOwnPropertyDescriptor(proto, "value")?.set : null;
    if (setter) {
      setter.call(el, value);
    } else {
      el.value = value;
    }
  }

  function typeIntoElement(params = {}) {
    const el = resolveElement(params);
    const text = String(params.text ?? "");
    const clearFirst = params.clearFirst !== false;

    el.scrollIntoView({ behavior: "instant", block: "center", inline: "center" });
    el.focus({ preventScroll: true });

    if (el.isContentEditable) {
      if (clearFirst) {
        const sel = window.getSelection();
        const range = document.createRange();
        range.selectNodeContents(el);
        sel.removeAllRanges();
        sel.addRange(range);
        document.execCommand("delete", false);
      }
      document.execCommand("insertText", false, text);
      el.dispatchEvent(new InputEvent("input", { bubbles: true, composed: true, data: text, inputType: "insertText" }));
    } else {
      const nextVal = clearFirst ? text : String(el.value || "") + text;
      setNativeValue(el, nextVal);
      el.dispatchEvent(new InputEvent("input", { bubbles: true, composed: true, data: text, inputType: "insertText" }));
      el.dispatchEvent(new Event("change", { bubbles: true, composed: true }));
    }

    if (params.submit) {
      const keyOpts = { key: "Enter", code: "Enter", keyCode: 13, which: 13, bubbles: true, cancelable: true, composed: true };
      el.dispatchEvent(new KeyboardEvent("keydown", keyOpts));
      el.dispatchEvent(new KeyboardEvent("keypress", keyOpts));
      el.dispatchEvent(new KeyboardEvent("keyup", keyOpts));
      if (el.form && typeof el.form.requestSubmit === "function") {
        try {
          el.form.requestSubmit();
        } catch {
          // ignore if form submission prevented
        }
      }
    }

    const isSensitive = Boolean(params.sensitive) || isPasswordField(el);
    const rawVal = el.isContentEditable ? normalizeText(el.innerText || "", 80) : normalizeText(el.value || "", 80);
    const result = {
      typed: true,
      tag: el.tagName.toLowerCase(),
      value: isSensitive ? "[REDACTED]" : rawVal,
      submitted: Boolean(params.submit)
    };
    if (isSensitive) {
      result.sensitive = true;
    }
    return result;
  }

  function selectOption(params = {}) {
    const el = resolveElement(params);
    if (el.tagName !== "SELECT") {
      throw new Error(`目标元素不是 <select>，实际为 <${el.tagName.toLowerCase()}>`);
    }
    let matched = null;
    for (const opt of el.options) {
      if (params.value !== undefined && opt.value === String(params.value)) {
        matched = opt;
        break;
      }
      if (params.label !== undefined && normalizeText(opt.textContent, 100) === String(params.label).trim()) {
        matched = opt;
        break;
      }
    }
    if (!matched) {
      throw new Error(`未找到匹配选项 value=${params.value ?? ""} label=${params.label ?? ""}`);
    }
    el.value = matched.value;
    el.dispatchEvent(new Event("input", { bubbles: true, composed: true }));
    el.dispatchEvent(new Event("change", { bubbles: true, composed: true }));
    return { selected: true, value: matched.value, label: normalizeText(matched.textContent, 80) };
  }

  function pressKey(params = {}) {
    const key = String(params.key || "");
    if (!key) throw new Error("缺少 key 参数");
    const target = params.ref || params.selector ? resolveElement(params) : document.activeElement || document.body;
    if (typeof target.focus === "function") target.focus({ preventScroll: true });
    const opts = { key, code: key, bubbles: true, cancelable: true, composed: true };
    target.dispatchEvent(new KeyboardEvent("keydown", opts));
    target.dispatchEvent(new KeyboardEvent("keypress", opts));
    target.dispatchEvent(new KeyboardEvent("keyup", opts));
    return { pressed: true, key, targetTag: target.tagName?.toLowerCase() || "document" };
  }

  function scrollPage(params = {}) {
    const target = params.ref || params.selector ? resolveElement(params) : null;
    if (target) {
      if (params.toBottom) target.scrollTop = target.scrollHeight;
      else if (params.toTop) target.scrollTop = 0;
      else target.scrollBy(Number(params.deltaX) || 0, Number(params.deltaY ?? 600));
      target.dispatchEvent(new Event("scroll", { bubbles: false }));
      return {
        scrolled: true,
        target: target.tagName.toLowerCase(),
        scrollTop: Math.round(target.scrollTop),
        scrollHeight: Math.round(target.scrollHeight)
      };
    }
    if (params.toBottom) window.scrollTo(0, document.documentElement.scrollHeight);
    else if (params.toTop) window.scrollTo(0, 0);
    else window.scrollBy(Number(params.deltaX) || 0, Number(params.deltaY ?? 600));
    window.dispatchEvent(new Event("scroll"));
    return {
      scrolled: true,
      scrollX: Math.round(window.scrollX),
      scrollY: Math.round(window.scrollY),
      scrollHeight: Math.round(document.documentElement.scrollHeight)
    };
  }

  function waitForCondition(params = {}) {
    const timeoutMs = Math.min(Math.max(Number(params.timeoutMs) || 10000, 200), 30000);
    const state = params.state || "visible";
    const idleMs = Number(params.idleMs) || 0;
    const startTime = Date.now();

    function checkPrimaryCondition() {
      if (params.urlContains && !location.href.includes(params.urlContains)) {
        return false;
      }
      if (params.selector) {
        const el = deepQuerySelector(params.selector, document);
        if (state === "attached" && !el) return false;
        if (state === "visible" && (!el || !isElementVisible(el))) return false;
        if (state === "detached" && el) return false;
        if (state === "hidden" && el && isElementVisible(el)) return false;
      }
      if (params.text || params.goneText) {
        const fullText = collectDeepText(document.body, 25000);
        const compact = fullText.replace(/\s+/g, "");
        if (params.text) {
          const needle = String(params.text);
          if (!fullText.includes(needle) && !compact.includes(needle.replace(/\s+/g, ""))) return false;
        }
        if (params.goneText) {
          const gone = String(params.goneText);
          if (fullText.includes(gone) || compact.includes(gone.replace(/\s+/g, ""))) return false;
        }
      }
      return true;
    }

    return new Promise((resolve, reject) => {
      let finished = false;
      let idleTimer = null;
      let pollTimer = null;
      let observer = null;

      const cleanup = () => {
        finished = true;
        if (idleTimer) clearTimeout(idleTimer);
        if (pollTimer) clearInterval(pollTimer);
        if (observer) observer.disconnect();
        clearTimeout(timeoutTimer);
      };

      const succeed = (reason) => {
        if (finished) return;
        cleanup();
        resolve({
          matched: true,
          reason,
          elapsedMs: Date.now() - startTime,
          url: location.href,
          title: document.title
        });
      };

      const evaluate = (fromMutation = false) => {
        if (finished) return;
        if (!checkPrimaryCondition()) {
          if (idleTimer) {
            clearTimeout(idleTimer);
            idleTimer = null;
          }
          return;
        }
        if (idleMs > 0) {
          if (fromMutation && idleTimer) {
            clearTimeout(idleTimer);
            idleTimer = null;
          }
          if (!idleTimer) {
            idleTimer = setTimeout(() => succeed("condition_and_idle"), idleMs);
          }
        } else {
          succeed("condition_matched");
        }
      };

      observer = new MutationObserver(() => evaluate(true));
      observer.observe(document.documentElement, {
        childList: true,
        subtree: true,
        attributes: true,
        characterData: true
      });

      // Fallback interval for URL/SPA pushState or Shadow DOM mutations (does NOT reset idleTimer)
      pollTimer = setInterval(() => evaluate(false), 150);

      const timeoutTimer = setTimeout(() => {
        if (finished) return;
        cleanup();
        reject(new Error(`wait_for 超时 (${timeoutMs}ms)，当前 URL: ${location.href}`));
      }, timeoutMs);

      evaluate(false);
    });
  }

  function getTextContent(params = {}) {
    const maxChars = Math.min(Math.max(Number(params.maxChars) || 6000, 100), 30000);
    const root = params.ref || params.selector ? resolveElement(params) : document.body;
    const text = collectDeepText(root, maxChars);
    return {
      url: location.href,
      title: document.title,
      length: text.length,
      text
    };
  }

  chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
    if (!msg || !msg.__cmcp) return false;
    if (msg.action === "__ping") {
      sendResponse({ ok: true });
      return true;
    }

    (async () => {
      try {
        let data;
        switch (msg.action) {
          case "get_dom_snapshot":
            data = getDomSnapshot(msg.params);
            break;
          case "click":
            data = clickElement(msg.params);
            break;
          case "type":
            data = typeIntoElement(msg.params);
            break;
          case "select_option":
            data = selectOption(msg.params);
            break;
          case "press_key":
            data = pressKey(msg.params);
            break;
          case "scroll":
            data = scrollPage(msg.params);
            break;
          case "wait_for":
            data = await waitForCondition(msg.params);
            break;
          case "get_text":
            data = getTextContent(msg.params);
            break;
          default:
            throw new Error(`未知 content 动作: ${msg.action}`);
        }
        sendResponse({ ok: true, data });
      } catch (err) {
        sendResponse({ ok: false, error: String(err?.message || err) });
      }
    })();

    return true;
  });
})();
