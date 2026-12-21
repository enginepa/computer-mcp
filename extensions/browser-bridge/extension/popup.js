const statusBadge = document.getElementById("statusBadge");
const errorBox = document.getElementById("errorBox");
const enabledEl = document.getElementById("enabled");
const readOnlyEl = document.getElementById("readOnly");
const portEl = document.getElementById("port");
const tokenEl = document.getElementById("token");
const denylistEl = document.getElementById("denylist");
const saveBtn = document.getElementById("saveBtn");
const reconnectBtn = document.getElementById("reconnectBtn");

function renderState(res) {
  if (!res) return;
  const { config, wsState, lastError } = res;
  enabledEl.checked = Boolean(config.enabled);
  readOnlyEl.checked = Boolean(config.readOnly);
  portEl.value = config.port || 18923;
  tokenEl.value = config.token || "";
  denylistEl.value = (config.denylist || []).join("\n");
  errorBox.textContent = lastError || "";

  statusBadge.className = "badge";
  if (!config.enabled) {
    statusBadge.textContent = "已暂停";
    statusBadge.classList.add("warn");
  } else if (wsState === "connected") {
    statusBadge.textContent = config.readOnly ? "只读 (RO)" : "已连接";
    statusBadge.classList.add("ok");
  } else if (wsState === "auth_error") {
    statusBadge.textContent = "未认证";
    statusBadge.classList.add("err");
  } else {
    statusBadge.textContent = "连接中";
    statusBadge.classList.add("warn");
  }
}

function refresh() {
  chrome.runtime.sendMessage({ type: "popup_get_state" }, renderState);
}

saveBtn.addEventListener("click", () => {
  const denylist = denylistEl.value
    .split(/\r?\n/)
    .map((s) => s.trim())
    .filter(Boolean);
  chrome.runtime.sendMessage(
    {
      type: "popup_save_config",
      enabled: enabledEl.checked,
      readOnly: readOnlyEl.checked,
      port: Number(portEl.value) || 18923,
      token: tokenEl.value.trim(),
      denylist
    },
    () => {
      setTimeout(refresh, 400);
    }
  );
});

reconnectBtn.addEventListener("click", () => {
  chrome.runtime.sendMessage({ type: "popup_reconnect" }, () => {
    setTimeout(refresh, 400);
  });
});

refresh();
