import {
  DEFAULT_PREFS,
  exportSettingsSnapshot,
  middleTruncateFileName,
  normalizePrefs,
  parseSettingsSnapshot
} from "./downloads.mjs";

const enabled = document.querySelector("#enabled");
const status = document.querySelector("#status");
const stateBadge = document.querySelector("#stateBadge");
const stateLabel = document.querySelector("#stateLabel");
const syncBtn = document.querySelector("#sync");
const recentList = document.querySelector("#recentList");
const recentCount = document.querySelector("#recentCount");
const recentEmpty = document.querySelector("#recentEmpty");
const saveState = document.querySelector("#saveState");

const cadenceButtons = [...document.querySelectorAll("#cadenceGroup .seg-btn")];
const resetCadence = document.querySelector("#resetCadence");
const maxItemsSlider = document.querySelector("#maxItemsSlider");
const maxItemsInput = document.querySelector("#maxItemsInput");
const resetMaxItems = document.querySelector("#resetMaxItems");

const copyPrefs = document.querySelector("#copyPrefs");
const pastePrefs = document.querySelector("#pastePrefs");
const saveDefault = document.querySelector("#saveDefault");
const restoreDefault = document.querySelector("#restoreDefault");
const jsonBoxWrap = document.querySelector("#jsonBoxWrap");
const jsonBox = document.querySelector("#jsonBox");
const applyJson = document.querySelector("#applyJson");
const closeJson = document.querySelector("#closeJson");
const prefsFeedback = document.querySelector("#prefsFeedback");

let currentPrefs = {...DEFAULT_PREFS};
let persistTimer = null;
let suppressSliderCommitUntil = 0;

function formatTime(iso) {
  if (!iso) return "";
  try {
    return new Date(iso).toLocaleTimeString([], {hour: "2-digit", minute: "2-digit"});
  } catch {
    return "";
  }
}

function renderBadge(state) {
  const paused = state.enabled === false;
  const text = state.status || "";
  if (paused) {
    stateBadge.dataset.state = "paused";
    stateLabel.textContent = "Paused";
  } else if (text.startsWith("Connected")) {
    stateBadge.dataset.state = "connected";
    stateLabel.textContent = "Connected";
  } else if (text.startsWith("Not connected") || text.startsWith("Could not")) {
    stateBadge.dataset.state = "error";
    stateLabel.textContent = "Disconnected";
  } else {
    stateBadge.dataset.state = "checking";
    stateLabel.textContent = "Checking";
  }
}

function renderRecent(state) {
  const items = Array.isArray(state.recentPreview) ? state.recentPreview : [];
  recentList.textContent = "";
  recentCount.textContent = items.length > 0 ? `${state.syncedCount ?? items.length} total` : "";
  recentEmpty.hidden = items.length > 0;
  recentEmpty.textContent = state.enabled === false
    ? "Sharing is paused. Toggle Share above to resume."
    : "Completed files from any save folder appear here after sync.";

  for (const item of items) {
    const li = document.createElement("li");
    li.className = "recent-item";
    li.title = item.path || item.name;

    const name = document.createElement("span");
    name.className = "recent-name";
    name.textContent = middleTruncateFileName(item.path || item.name, 30);

    const time = document.createElement("span");
    time.className = "recent-time";
    time.textContent = formatTime(item.completedUtc);

    const copy = document.createElement("button");
    copy.type = "button";
    copy.className = "copy-path";
    copy.textContent = "Copy";
    copy.title = "Copy full file path";
    copy.setAttribute("aria-label", `Copy path for ${item.name || "file"}`);
    copy.addEventListener("click", async () => {
      try {
        await navigator.clipboard.writeText(item.path || item.name);
        copy.textContent = "Copied";
        setTimeout(() => { copy.textContent = "Copy"; }, 1200);
      } catch {
        prefsFeedback.textContent = "Clipboard unavailable — hover row to view full path.";
      }
    });

    li.append(name, time, copy);
    recentList.append(li);
  }
}

function renderPrefsUI(prefs) {
  currentPrefs = normalizePrefs(prefs);
  enabled.checked = currentPrefs.enabled;
  for (const btn of cadenceButtons) {
    const active = Number(btn.dataset.interval) === currentPrefs.syncIntervalMinutes;
    btn.setAttribute("aria-checked", active ? "true" : "false");
    btn.tabIndex = active ? 0 : -1;
  }
  resetCadence.disabled = currentPrefs.syncIntervalMinutes === DEFAULT_PREFS.syncIntervalMinutes;
  maxItemsSlider.value = String(currentPrefs.maxItems);
  if (document.activeElement !== maxItemsInput) {
    maxItemsInput.value = String(currentPrefs.maxItems);
  }
  resetMaxItems.disabled = currentPrefs.maxItems === DEFAULT_PREFS.maxItems;
}

async function render() {
  const state = await chrome.storage.local.get(["enabled", "status", "lastSync", "maxItems", "syncIntervalMinutes", "syncedCount", "recentPreview"]);
  renderPrefsUI(state);
  renderBadge(state);
  status.textContent = (state.status || "In ClipDrop Settings → Downloads, choose Connect Chrome") +
    (state.lastSync ? " · " + formatTime(state.lastSync) : "");
  renderRecent(state);
}

async function synchronize(type = "sync") {
  syncBtn.disabled = true;
  status.textContent = "Syncing…";
  try {
    await chrome.runtime.sendMessage({type});
    await render();
  } catch {
    status.textContent = "Could not sync · reopen this popup and try again";
  } finally {
    syncBtn.disabled = false;
  }
}

async function persistPrefs(nextPrefs, messageType = "sync") {
  clearTimeout(persistTimer);
  const normalized = normalizePrefs(nextPrefs);
  saveState.textContent = "Saving…";
  await chrome.storage.local.set(normalized);
  saveState.textContent = "Saved";
  await synchronize(messageType);
}

function queueMaxItemsSave(value, messageType = "sync") {
  clearTimeout(persistTimer);
  saveState.textContent = "Pending";
  persistTimer = setTimeout(() => {
    void persistPrefs({...currentPrefs, maxItems: value}, messageType);
  }, 260);
}

enabled.addEventListener("change", async () => {
  await persistPrefs({...currentPrefs, enabled: enabled.checked}, "sync");
});

syncBtn.addEventListener("click", () => void synchronize("sync"));

for (let i = 0; i < cadenceButtons.length; i++) {
  const btn = cadenceButtons[i];
  btn.addEventListener("click", () => {
    const interval = Number(btn.dataset.interval);
    renderPrefsUI({...currentPrefs, syncIntervalMinutes: interval});
    void persistPrefs({...currentPrefs, syncIntervalMinutes: interval}, "reconfigure");
  });
  btn.addEventListener("keydown", e => {
    if (!["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown"].includes(e.key)) return;
    e.preventDefault();
    const dir = e.key === "ArrowLeft" || e.key === "ArrowUp" ? -1 : 1;
    const next = cadenceButtons[(i + dir + cadenceButtons.length) % cadenceButtons.length];
    next.focus();
    const interval = Number(next.dataset.interval);
    renderPrefsUI({...currentPrefs, syncIntervalMinutes: interval});
    void persistPrefs({...currentPrefs, syncIntervalMinutes: interval}, "reconfigure");
  });
}

resetCadence.addEventListener("click", () => {
  renderPrefsUI({...currentPrefs, syncIntervalMinutes: DEFAULT_PREFS.syncIntervalMinutes});
  void persistPrefs({...currentPrefs, syncIntervalMinutes: DEFAULT_PREFS.syncIntervalMinutes}, "reconfigure");
  prefsFeedback.textContent = "Auto-sync interval reset to 5 min.";
});

maxItemsSlider.addEventListener("input", () => {
  if (Date.now() < suppressSliderCommitUntil) return;
  const val = normalizePrefs({...currentPrefs, maxItems: maxItemsSlider.value}).maxItems;
  maxItemsInput.value = String(val);
  resetMaxItems.disabled = val === DEFAULT_PREFS.maxItems;
  saveState.textContent = "Preview";
});

maxItemsSlider.addEventListener("change", () => {
  if (Date.now() < suppressSliderCommitUntil) return;
  const val = normalizePrefs({...currentPrefs, maxItems: maxItemsSlider.value}).maxItems;
  renderPrefsUI({...currentPrefs, maxItems: val});
  queueMaxItemsSave(val);
});

maxItemsSlider.addEventListener("dblclick", e => {
  e.preventDefault();
  suppressSliderCommitUntil = Date.now() + 250;
  clearTimeout(persistTimer);
  const resetVal = DEFAULT_PREFS.maxItems;
  renderPrefsUI({...currentPrefs, maxItems: resetVal});
  void persistPrefs({...currentPrefs, maxItems: resetVal}, "sync");
  prefsFeedback.textContent = `Max entries reset to ${resetVal} files.`;
});

function commitNumericInput() {
  const raw = Number(maxItemsInput.value);
  if (!Number.isFinite(raw)) {
    maxItemsInput.value = String(currentPrefs.maxItems);
    return;
  }
  const val = normalizePrefs({...currentPrefs, maxItems: raw}).maxItems;
  renderPrefsUI({...currentPrefs, maxItems: val});
  if (val !== currentPrefs.maxItems || saveState.textContent !== "Saved") {
    void persistPrefs({...currentPrefs, maxItems: val}, "sync");
  }
}

maxItemsInput.addEventListener("keydown", e => {
  if (e.key === "Enter") {
    e.preventDefault();
    commitNumericInput();
  } else if (e.key === "Escape") {
    e.preventDefault();
    maxItemsInput.value = String(currentPrefs.maxItems);
  }
});

maxItemsInput.addEventListener("blur", commitNumericInput);

resetMaxItems.addEventListener("click", () => {
  clearTimeout(persistTimer);
  renderPrefsUI({...currentPrefs, maxItems: DEFAULT_PREFS.maxItems});
  void persistPrefs({...currentPrefs, maxItems: DEFAULT_PREFS.maxItems}, "sync");
  prefsFeedback.textContent = `Max entries reset to ${DEFAULT_PREFS.maxItems} files.`;
});

copyPrefs.addEventListener("click", async () => {
  const payload = JSON.stringify(exportSettingsSnapshot(currentPrefs, saveState.textContent === "Saved" ? "Saved" : "Pending"), null, 2);
  try {
    await navigator.clipboard.writeText(payload);
    prefsFeedback.textContent = "Companion settings copied to clipboard.";
  } catch {
    jsonBox.value = payload;
    jsonBoxWrap.hidden = false;
    jsonBox.focus();
    jsonBox.select();
    prefsFeedback.textContent = "Clipboard blocked — copy the JSON below.";
  }
});

pastePrefs.addEventListener("click", async () => {
  let text = "";
  try {
    text = await navigator.clipboard.readText();
  } catch {
    text = "";
  }
  if (!text.trim()) {
    jsonBox.value = "";
    jsonBoxWrap.hidden = false;
    jsonBox.focus();
    prefsFeedback.textContent = "Paste companion settings JSON below and click Apply JSON.";
    return;
  }
  try {
    const parsed = parseSettingsSnapshot(text);
    renderPrefsUI(parsed);
    await persistPrefs(parsed, "reconfigure");
    prefsFeedback.textContent = "Companion settings applied from clipboard.";
  } catch (err) {
    jsonBox.value = text;
    jsonBoxWrap.hidden = false;
    prefsFeedback.textContent = err.message;
  }
});

applyJson.addEventListener("click", async () => {
  try {
    const parsed = parseSettingsSnapshot(jsonBox.value);
    renderPrefsUI(parsed);
    await persistPrefs(parsed, "reconfigure");
    jsonBoxWrap.hidden = true;
    prefsFeedback.textContent = "Companion settings applied.";
  } catch (err) {
    prefsFeedback.textContent = err.message;
  }
});

closeJson.addEventListener("click", () => {
  jsonBoxWrap.hidden = true;
});

saveDefault.addEventListener("click", async () => {
  const defaults = normalizePrefs(currentPrefs);
  await chrome.storage.local.set({defaultPrefs: defaults});
  prefsFeedback.textContent = "Saved current settings as your profile default.";
});

restoreDefault.addEventListener("click", async () => {
  const stored = await chrome.storage.local.get(["defaultPrefs"]);
  const next = stored.defaultPrefs ? normalizePrefs(stored.defaultPrefs) : {...DEFAULT_PREFS};
  renderPrefsUI(next);
  await persistPrefs(next, "reconfigure");
  prefsFeedback.textContent = stored.defaultPrefs ? "Profile default restored." : "Factory defaults restored.";
});

chrome.storage.onChanged.addListener(() => void render());
void render();
