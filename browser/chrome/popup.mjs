import {
  DEFAULT_PREFS,
  exportSettingsSnapshot,
  filterRecentItems,
  formatSettingsDiff,
  middleTruncateFileName,
  normalizePrefs,
  parseSettingsSnapshot
} from "./downloads.mjs";

const enabled = document.querySelector("#enabled");
const status = document.querySelector("#status");
const stateBadge = document.querySelector("#stateBadge");
const stateLabel = document.querySelector("#stateLabel");
const syncBtn = document.querySelector("#sync");
const recentFilterWrap = document.querySelector("#recentFilterWrap");
const recentFilter = document.querySelector("#recentFilter");
const clearFilter = document.querySelector("#clearFilter");
const recentList = document.querySelector("#recentList");
const recentCount = document.querySelector("#recentCount");
const recentEmpty = document.querySelector("#recentEmpty");
const saveState = document.querySelector("#saveState");

const cadenceButtons = [...document.querySelectorAll("#cadenceGroup .seg-btn")];
const resetCadence = document.querySelector("#resetCadence");
const maxItemsHint = document.querySelector("#maxItemsHint");
const maxItemsRow = document.querySelector("#maxItemsRow");
const maxItemsSlider = document.querySelector("#maxItemsSlider");
const maxItemsWrap = document.querySelector("#maxItemsWrap");
const maxItemsInput = document.querySelector("#maxItemsInput");
const resetMaxItems = document.querySelector("#resetMaxItems");

const copyPrefs = document.querySelector("#copyPrefs");
const pastePrefs = document.querySelector("#pastePrefs");
const pasteDefault = document.querySelector("#pasteDefault");
const saveDefault = document.querySelector("#saveDefault");
const restoreDefault = document.querySelector("#restoreDefault");
const jsonBoxWrap = document.querySelector("#jsonBoxWrap");
const jsonBox = document.querySelector("#jsonBox");
const applyJsonDefault = document.querySelector("#applyJsonDefault");
const applyJson = document.querySelector("#applyJson");
const closeJson = document.querySelector("#closeJson");
const prefsFeedback = document.querySelector("#prefsFeedback");

let currentPrefs = {...DEFAULT_PREFS};
let latestState = {};
let persistTimer = null;
let saveRevision = 0;
let suppressSliderCommitUntil = 0;
let syncInFlight = false;
let jsonPromoteDefault = false;
let jsonReturnTarget = pastePrefs;
const timeFormatter = new Intl.DateTimeFormat([], {hour: "2-digit", minute: "2-digit"});

function formatTime(iso) {
  if (!iso) return "";
  try {
    return timeFormatter.format(new Date(iso));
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

async function copyFilePath(item, button) {
  try {
    await navigator.clipboard.writeText(item.path || item.name);
    if (button) {
      button.textContent = "Copied";
      setTimeout(() => { if (button.isConnected !== false) button.textContent = "Copy"; }, 1200);
    }
    prefsFeedback.textContent = `Copied ${middleTruncateFileName(item.path || item.name, 26)}.`;
  } catch {
    prefsFeedback.textContent = "Clipboard unavailable — hover row to view full path.";
  }
}

function renderRecent(state) {
  const allItems = Array.isArray(state.recentPreview) ? state.recentPreview : [];
  const query = recentFilter.value;
  const filtered = filterRecentItems(allItems, query);

  recentFilterWrap.hidden = allItems.length === 0;
  clearFilter.hidden = query.length === 0;
  recentList.textContent = "";

  if (allItems.length === 0) {
    recentCount.textContent = "";
  } else if (query.trim().length > 0) {
    recentCount.textContent = `${filtered.length} / ${allItems.length}`;
  } else {
    recentCount.textContent = `${state.syncedCount ?? allItems.length} total`;
  }

  recentEmpty.hidden = filtered.length > 0;
  if (filtered.length === 0) {
    recentEmpty.textContent = state.enabled === false
      ? "Sharing is paused. Toggle Share above to resume."
      : allItems.length > 0
        ? "No matching synced files."
        : "Completed files from any save folder appear here after sync.";
  }

  filtered.forEach((item, index) => {
    const li = document.createElement("li");
    li.className = "recent-item";
    li.tabIndex = index === 0 ? 0 : -1;
    li.title = item.path || item.name;
    li.setAttribute("aria-label", item.name || "Synced file");

    const name = document.createElement("span");
    name.className = "recent-name";
    name.textContent = middleTruncateFileName(item.path || item.name, 28);

    const time = document.createElement("span");
    time.className = "recent-time";
    time.textContent = formatTime(item.completedUtc);

    const actions = document.createElement("span");
    actions.className = "recent-actions";

    if (Number.isInteger(item.id) && typeof chrome?.downloads?.show === "function") {
      const showBtn = document.createElement("button");
      showBtn.type = "button";
      showBtn.className = "show-path";
      showBtn.title = "Show in folder (Shift+Enter)";
      showBtn.setAttribute("aria-label", `Show ${item.name || "file"} in folder`);
      showBtn.innerHTML = '<svg class="icon-sm" viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z"/></svg>';
      showBtn.addEventListener("click", e => {
        e.stopPropagation();
        try { chrome.downloads.show(item.id); }
        catch { prefsFeedback.textContent = "Could not open folder for this file."; }
      });
      actions.append(showBtn);
    }

    const copy = document.createElement("button");
    copy.type = "button";
    copy.className = "copy-path";
    copy.textContent = "Copy";
    copy.title = "Copy full file path (Enter)";
    copy.setAttribute("aria-label", `Copy path for ${item.name || "file"}`);
    copy.addEventListener("click", async e => {
      e.stopPropagation();
      await copyFilePath(item, copy);
    });
    actions.append(copy);

    li.addEventListener("keydown", async e => {
      const rows = [...recentList.querySelectorAll(".recent-item")];
      if (e.key === "ArrowDown") {
        e.preventDefault();
        const next = rows[index + 1];
        if (next) {
          li.tabIndex = -1;
          next.tabIndex = 0;
          next.focus();
        }
      } else if (e.key === "ArrowUp") {
        e.preventDefault();
        if (index === 0) {
          recentFilter.focus();
          recentFilter.select();
        } else {
          const prev = rows[index - 1];
          li.tabIndex = -1;
          prev.tabIndex = 0;
          prev.focus();
        }
      } else if (e.key === "Home" || e.key === "End") {
        e.preventDefault();
        const target = e.key === "Home" ? rows[0] : rows[rows.length - 1];
        if (target && target !== li) {
          li.tabIndex = -1;
          target.tabIndex = 0;
          target.focus();
        }
      } else if ((e.ctrlKey || e.metaKey) && !e.altKey && (e.code === "KeyC" || e.key.toLowerCase() === "c")) {
        const selectedText = typeof globalThis.getSelection === "function" ? String(globalThis.getSelection() ?? "") : "";
        if (!selectedText) {
          e.preventDefault();
          await copyFilePath(item, copy);
        }
      } else if (e.key === "Enter") {
        const isRowButton = e.target !== li && ((typeof HTMLButtonElement === "function" && e.target instanceof HTMLButtonElement) || String(e.target?.tagName || "").toUpperCase() === "BUTTON");
        if (isRowButton) return;
        e.preventDefault();
        if (e.shiftKey) {
          if (Number.isInteger(item.id) && typeof chrome?.downloads?.show === "function") {
            try { chrome.downloads.show(item.id); }
            catch { prefsFeedback.textContent = "Could not open folder for this file."; }
          } else {
            prefsFeedback.textContent = "Folder view unavailable for this entry.";
          }
        } else {
          await copyFilePath(item, copy);
        }
      }
    });

    li.append(name, time, actions);
    recentList.append(li);
  });
}

function updateMaxItemsChrome(val) {
  const extended = val < 10;
  maxItemsRow.dataset.extended = String(extended);
  maxItemsSlider.value = String(Math.max(10, val));
  maxItemsSlider.title = extended
    ? `Extended value (${val} below 10–200 rail) · double-click to reset to 200 files`
    : "Max entries per sync · double-click to reset to 200 files";
  maxItemsHint.textContent = extended ? `Extended (${val}) · dbl-click resets` : "Double-click slider to reset";
  resetMaxItems.disabled = val === DEFAULT_PREFS.maxItems;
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
  if (document.activeElement !== maxItemsInput) {
    maxItemsInput.value = String(currentPrefs.maxItems);
    delete maxItemsWrap.dataset.invalid;
    maxItemsInput.removeAttribute("aria-invalid");
  }
  updateMaxItemsChrome(currentPrefs.maxItems);
}

async function render() {
  const state = await chrome.storage.local.get(["enabled", "status", "lastSync", "maxItems", "syncIntervalMinutes", "syncedCount", "recentPreview"]);
  latestState = state;
  renderPrefsUI(state);
  renderBadge(state);
  if (!syncInFlight) {
    status.textContent = (state.status || "In ClipDrop Settings → Downloads, choose Connect Chrome") +
      (state.lastSync ? " · " + formatTime(state.lastSync) : "");
  }
  renderRecent(state);
}

async function synchronize(type = "sync") {
  syncInFlight = true;
  syncBtn.disabled = true;
  status.textContent = "Syncing…";
  try {
    await chrome.runtime.sendMessage({type});
  } catch {
    status.textContent = "Could not sync · reopen this popup and try again";
    syncInFlight = false;
    syncBtn.disabled = false;
    return;
  }
  syncInFlight = false;
  syncBtn.disabled = false;
  await render();
}

async function persistPrefs(nextPrefs, messageType = "sync") {
  clearTimeout(persistTimer);
  const revision = ++saveRevision;
  const normalized = normalizePrefs(nextPrefs);
  saveState.textContent = "Saving…";
  try {
    await chrome.storage.local.set(normalized);
  } catch {
    if (revision === saveRevision) saveState.textContent = "Save failed";
    return false;
  }
  if (revision === saveRevision) saveState.textContent = "Saved";
  await synchronize(messageType);
  return true;
}

function queueMaxItemsSave(value, messageType = "sync") {
  clearTimeout(persistTimer);
  const revision = ++saveRevision;
  saveState.textContent = "Pending";
  persistTimer = setTimeout(() => {
    if (revision !== saveRevision) return;
    void persistPrefs({...currentPrefs, maxItems: value}, messageType);
  }, 260);
}

enabled.addEventListener("change", async () => {
  await persistPrefs({...currentPrefs, enabled: enabled.checked}, "sync");
});

syncBtn.addEventListener("click", () => void synchronize("sync"));

recentFilter.addEventListener("input", () => renderRecent(latestState));
recentFilter.addEventListener("keydown", e => {
  if (e.key === "ArrowDown") {
    const first = recentList.querySelector(".recent-item");
    if (first) {
      e.preventDefault();
      first.focus();
    }
  } else if (e.key === "Escape" && recentFilter.value.length > 0) {
    e.preventDefault();
    recentFilter.value = "";
    renderRecent(latestState);
  }
});

clearFilter.addEventListener("click", () => {
  recentFilter.value = "";
  renderRecent(latestState);
  recentFilter.focus();
});

for (let i = 0; i < cadenceButtons.length; i++) {
  const btn = cadenceButtons[i];
  btn.addEventListener("click", () => {
    const interval = Number(btn.dataset.interval);
    renderPrefsUI({...currentPrefs, syncIntervalMinutes: interval});
    void persistPrefs({...currentPrefs, syncIntervalMinutes: interval}, "reconfigure");
  });
  btn.addEventListener("keydown", e => {
    if (!["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "Home", "End"].includes(e.key)) return;
    e.preventDefault();
    const target = e.key === "Home" ? 0
      : e.key === "End" ? cadenceButtons.length - 1
      : (i + (e.key === "ArrowLeft" || e.key === "ArrowUp" ? -1 : 1) + cadenceButtons.length) % cadenceButtons.length;
    const next = cadenceButtons[target];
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
  delete maxItemsWrap.dataset.invalid;
  maxItemsInput.removeAttribute("aria-invalid");
  updateMaxItemsChrome(val);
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
  maxItemsInput.value = String(resetVal);
  delete maxItemsWrap.dataset.invalid;
  maxItemsInput.removeAttribute("aria-invalid");
  renderPrefsUI({...currentPrefs, maxItems: resetVal});
  void persistPrefs({...currentPrefs, maxItems: resetVal}, "sync");
  prefsFeedback.textContent = `Max entries reset to ${resetVal} files.`;
});

function commitNumericInput() {
  const trimmed = maxItemsInput.value.trim();
  const raw = trimmed.length === 0 ? NaN : Number(trimmed);
  if (!Number.isFinite(raw) || !Number.isInteger(raw) || raw < 1 || raw > 200) {
    maxItemsWrap.dataset.invalid = "true";
    maxItemsInput.setAttribute("aria-invalid", "true");
    prefsFeedback.textContent = "Enter a whole number between 1 and 200 files.";
    return false;
  }
  delete maxItemsWrap.dataset.invalid;
  maxItemsInput.removeAttribute("aria-invalid");
  const prev = currentPrefs.maxItems;
  const val = normalizePrefs({...currentPrefs, maxItems: raw}).maxItems;
  renderPrefsUI({...currentPrefs, maxItems: val});
  maxItemsInput.value = String(val);
  if (val !== prev || saveState.textContent !== "Saved") {
    void persistPrefs({...currentPrefs, maxItems: val}, "sync");
  }
  return true;
}

maxItemsInput.addEventListener("keydown", e => {
  if (e.key === "Enter") {
    e.preventDefault();
    commitNumericInput();
  } else if (e.key === "Escape") {
    e.preventDefault();
    e.stopPropagation();
    maxItemsInput.value = String(currentPrefs.maxItems);
    delete maxItemsWrap.dataset.invalid;
    maxItemsInput.removeAttribute("aria-invalid");
    prefsFeedback.textContent = "Kept previous max entries.";
  }
});

maxItemsInput.addEventListener("blur", () => { void commitNumericInput(); });

resetMaxItems.addEventListener("click", () => {
  clearTimeout(persistTimer);
  maxItemsInput.value = String(DEFAULT_PREFS.maxItems);
  delete maxItemsWrap.dataset.invalid;
  maxItemsInput.removeAttribute("aria-invalid");
  renderPrefsUI({...currentPrefs, maxItems: DEFAULT_PREFS.maxItems});
  void persistPrefs({...currentPrefs, maxItems: DEFAULT_PREFS.maxItems}, "sync");
  prefsFeedback.textContent = `Max entries reset to ${DEFAULT_PREFS.maxItems} files.`;
});

async function applyParsedSnapshot(text, promoteDefault) {
  const before = {...currentPrefs};
  const parsed = parseSettingsSnapshot(text);
  const diffs = formatSettingsDiff(before, parsed);
  delete maxItemsWrap.dataset.invalid;
  maxItemsInput.removeAttribute("aria-invalid");
  maxItemsInput.value = String(parsed.maxItems);
  renderPrefsUI(parsed);
  if (!await persistPrefs(parsed, "reconfigure")) {
    prefsFeedback.textContent = "Could not save companion settings.";
    return false;
  }
  if (promoteDefault) {
    await chrome.storage.local.set({defaultPrefs: parsed});
  }
  const summary = diffs.length > 0 ? diffs.join(" · ") : "no value changes";
  prefsFeedback.textContent = promoteDefault
    ? `Applied & set as profile default (${summary}).`
    : `Settings applied (${summary}).`;
  return true;
}

copyPrefs.addEventListener("click", async () => {
  const payload = JSON.stringify(exportSettingsSnapshot(currentPrefs, saveState.textContent === "Saved" ? "Saved" : "Pending"), null, 2);
  try {
    await navigator.clipboard.writeText(payload);
    prefsFeedback.textContent = "Companion settings copied to clipboard.";
  } catch {
    jsonReturnTarget = copyPrefs;
    jsonBox.value = payload;
    jsonBoxWrap.hidden = false;
    jsonBox.focus();
    jsonBox.select();
    prefsFeedback.textContent = "Clipboard blocked — copy the JSON below.";
  }
});

async function startPaste(promoteDefault) {
  jsonPromoteDefault = promoteDefault;
  jsonReturnTarget = promoteDefault ? pasteDefault : pastePrefs;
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
    prefsFeedback.textContent = promoteDefault
      ? "Paste JSON below and click Apply & default."
      : "Paste companion settings JSON below and click Apply JSON.";
    return;
  }
  try {
    await applyParsedSnapshot(text, promoteDefault);
  } catch (err) {
    jsonBox.value = text;
    jsonBoxWrap.hidden = false;
    jsonBox.focus();
    prefsFeedback.textContent = err.message;
  }
}

pastePrefs.addEventListener("click", () => void startPaste(false));
pasteDefault.addEventListener("click", () => void startPaste(true));

applyJson.addEventListener("click", async () => {
  try {
    if (await applyParsedSnapshot(jsonBox.value, jsonPromoteDefault)) closeJsonEditor();
  } catch (err) {
    prefsFeedback.textContent = err.message;
  }
});

applyJsonDefault.addEventListener("click", async () => {
  try {
    if (await applyParsedSnapshot(jsonBox.value, true)) closeJsonEditor();
  } catch (err) {
    prefsFeedback.textContent = err.message;
  }
});

function closeJsonEditor() {
  jsonBoxWrap.hidden = true;
  jsonReturnTarget.focus();
}

closeJson.addEventListener("click", closeJsonEditor);

jsonBox.addEventListener("keydown", e => {
  if (e.key === "Escape") {
    e.preventDefault();
    e.stopPropagation();
    closeJsonEditor();
  }
});

saveDefault.addEventListener("click", async () => {
  const defaults = normalizePrefs(currentPrefs);
  await chrome.storage.local.set({defaultPrefs: defaults});
  prefsFeedback.textContent = "Saved current settings as your profile default.";
});

restoreDefault.addEventListener("click", async () => {
  const stored = await chrome.storage.local.get(["defaultPrefs"]);
  const next = stored.defaultPrefs ? normalizePrefs(stored.defaultPrefs) : {...DEFAULT_PREFS};
  delete maxItemsWrap.dataset.invalid;
  maxItemsInput.removeAttribute("aria-invalid");
  maxItemsInput.value = String(next.maxItems);
  renderPrefsUI(next);
  if (await persistPrefs(next, "reconfigure")) {
    prefsFeedback.textContent = stored.defaultPrefs ? "Profile default restored." : "Factory defaults restored.";
  } else {
    prefsFeedback.textContent = "Could not save restored defaults.";
  }
});

document.addEventListener("keydown", e => {
  const isSelect = typeof HTMLSelectElement === "function" && e.target instanceof HTMLSelectElement;
  const inField = e.target instanceof HTMLInputElement || e.target instanceof HTMLTextAreaElement || isSelect || Boolean(e.target?.isContentEditable);
  const isSlash = !inField && !e.ctrlKey && !e.altKey && !e.metaKey && ((e.code === "Slash" && !e.shiftKey) || e.key === "/");
  const isFind = (e.ctrlKey || e.metaKey) && !e.altKey && (e.code === "KeyF" || e.key.toLowerCase() === "f");
  if (isSlash || isFind) {
    if (!recentFilterWrap.hidden) {
      e.preventDefault();
      recentFilter.focus();
      recentFilter.select();
    }
  } else if (e.key === "Escape") {
    if (!jsonBoxWrap.hidden) {
      e.preventDefault();
      closeJsonEditor();
    } else if (recentFilter.value.length > 0) {
      e.preventDefault();
      recentFilter.value = "";
      renderRecent(latestState);
    }
  }
});

chrome.storage.onChanged.addListener(changes => {
  const keys = Object.keys(changes || {});
  if (keys.length === 1 && keys[0] === "defaultPrefs") return;
  void render();
});
void render();
