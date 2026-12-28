import {
  DEFAULT_PREFS,
  exportSettingsSnapshot,
  recentView,
  formatSettingsDiff,
  middleTruncateFileName,
  normalizePrefs,
  parseSettingsSnapshot,
  saveLocal,
  siteConsent
} from "./downloads.mjs";

const POPUP_WIDTH = 360;
const MIN_NARROW_WIDTH = 160;
const isExtPopup = globalThis.location?.protocol === "chrome-extension:";
let boundsTimer = null;
let popupClosed = false;

// Keep 360px intrinsic width during Chrome MV3 AutoResize bootstrap (25x25 / 100x100);
// clamp only after load for genuine narrow viewports (160 <= innerWidth < 360).
function syncPopupWidth() {
  const rootStyle = document.documentElement?.style;
  if (!rootStyle) return;
  const w = Math.floor(Number(globalThis.innerWidth) || 0);
  if (w >= MIN_NARROW_WIDTH && w < POPUP_WIDTH) {
    rootStyle.width = `${w}px`;
    rootStyle.minWidth = w < 320 ? `${w}px` : "";
  } else {
    rootStyle.width = "";
    rootStyle.minWidth = "";
  }
}

const onWindowResize = () => {
  if (popupClosed || (isExtPopup && boundsTimer !== null)) return;
  syncPopupWidth();
};

if (!isExtPopup) {
  syncPopupWidth();
} else {
  boundsTimer = setTimeout(() => {
    boundsTimer = null;
    if (!popupClosed) syncPopupWidth();
  }, 160);
}
globalThis.addEventListener?.("resize", onWindowResize);
globalThis.addEventListener?.("pagehide", () => {
  popupClosed = true;
  clearTimeout(boundsTimer);
  boundsTimer = null;
  globalThis.removeEventListener?.("resize", onWindowResize);
});

const enabled = document.querySelector("#enabled");
const siteOptIn = document.querySelector("#siteOptIn");
const siteStatus = document.querySelector("#siteStatus");
let savingConsent = false;
const status = document.querySelector("#status");
const stateBadge = document.querySelector("#stateBadge");
const stateLabel = document.querySelector("#stateLabel");
const syncBtn = document.querySelector("#sync");
const recentFilterWrap = document.querySelector("#recentFilterWrap");
const recentFilter = document.querySelector("#recentFilter");
const clearFilter = document.querySelector("#clearFilter");
const recentList = document.querySelector("#recentList");
const recentSection = recentList.closest?.(".recent-section");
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
let writes = Promise.resolve();
let rendering = 0, syncing = 0;
let lastSaved = null, lastListKey = null;
let lastQuery = "";
let writing = false, sliding = false;
let pasteRequest = 0, copyRequest = 0;
const copyTimers = new WeakMap();
const prefsDetails = document.querySelector("#prefsDetails");
const importPrefs = document.querySelector("#importPrefs");
const review = document.querySelector("#jsonReview");
let saveRevision = 0;
let syncInFlight = false;
let jsonPromoteDefault = false;
let jsonReturnTarget = pastePrefs;
const timeFormatter = new Intl.DateTimeFormat([], {hour: "2-digit", minute: "2-digit"});
const composing = e => e.isComposing || e.keyCode === 229;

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
  } else if (state.syncPending) {
    stateBadge.dataset.state = "queued";
    stateLabel.textContent = state.syncFailures ? "Waiting to sync" : "Syncing";
  } else if (state.syncNotice?.startsWith("Frame")) {
    stateBadge.dataset.state = "queued";
    stateLabel.textContent = "Partial sync";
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
  if (!currentPrefs.enabled) return;
  const request = ++copyRequest;
  try {
    await navigator.clipboard.writeText(item.path || item.name);
    if (request !== copyRequest || !currentPrefs.enabled) return;
    if (button && button.isConnected !== false) {
      button.textContent = "Copied";
      clearTimeout(copyTimers.get(button));
      copyTimers.set(button, setTimeout(() => { if (button.isConnected !== false) button.textContent = "Copy"; }, 1200));
    }
    prefsFeedback.textContent = "File path copied.";
  } catch {
    if (request === copyRequest && currentPrefs.enabled) prefsFeedback.textContent = "Clipboard unavailable. Hover over the file to see its path.";
  }
}

async function reveal(item) {
  try {
    await chrome.downloads.show(item.id);
  } catch {
    prefsFeedback.textContent = "Could not open folder for this file.";
  }
}

const outlines = {
  image: '<rect x="3" y="4" width="18" height="16" rx="3"/><circle cx="9" cy="10" r="1.5"/><path d="m5 19 5-5 3 3 4-5 4 4"/>',
  video: '<rect x="3" y="4" width="18" height="16" rx="3"/><path d="m10 9 5 3-5 3z"/>',
  archive: '<rect x="3" y="4" width="18" height="4" rx="1"/><path d="M5 8v11h14V8m-9 4h4"/>',
  file: '<path d="M13 3H6a1 1 0 0 0-1 1v16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V9zM13 3v6h6M9 13h6m-6 4h4"/>'
};
function fileIcon(path) {
  const icon = document.createElement("span");
  icon.className = "file-icon";
  icon.setAttribute("aria-hidden", "true");
  const format = /\.(webp|png|jpe?g|fig|psd|psb)$/i.exec(path)?.[1].toLowerCase();
  if (format) {
    icon.className = "format-pill";
    icon.dataset.format = format === "jpeg" ? "jpg" : format;
    icon.textContent = icon.dataset.format === "webp" ? "WebP" : icon.dataset.format.toUpperCase();
    return icon;
  }
  const kind = /\.(webp|png|jpe?g|gif|bmp|tiff?|svg|avif|heic|psd)$/i.test(path) ? "image"
    : /\.(mov|avi|mp4|mkv|webm|m4v)$/i.test(path) ? "video"
    : /\.(zip|7z|rar|tar|gz)$/i.test(path) ? "archive" : "file";
  // Only constant SVG paths enter the markup. Filenames are text nodes.
  icon.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round">' + outlines[kind] + '</svg>';
  return icon;
}

// Tab visits the active row and its actions once. Arrow keys move between rows.
function setActiveRow(row) {
  for (const candidate of recentList.querySelectorAll(".recent-item")) {
    const index = candidate === row ? 0 : -1;
    candidate.tabIndex = index;
    for (const button of candidate.querySelectorAll("button")) button.tabIndex = index;
  }
}

function renderRecent(state) {
  const paused = !currentPrefs.enabled || state.enabled === false;
  if (paused) {
    recentFilter.value = "";
    copyRequest++;
    if (prefsFeedback.textContent === "File path copied.") prefsFeedback.textContent = "";
  }
  const query = recentFilter.value;
  const {items: allItems, filtered, count} = recentView({...state, enabled: !paused}, query);
  // Native revision and badge writes must not tear down the focused list.
  const key = JSON.stringify([paused, count, query, allItems]);
  if (key === lastListKey) return;
  lastListKey = key;
  const previous = document.activeElement?.closest?.(".recent-item");
  const focusPath = previous?.title;
  const action = previous && document.activeElement !== previous ? document.activeElement.className : "";
  const hadFilterFocus = document.activeElement === recentFilter || document.activeElement === clearFilter;
  const previousScroll = recentList.scrollTop;
  const sameQuery = query === lastQuery;
  if (recentSection) {
    // Keep the popup's intrinsic height stable while a query narrows the list.
    if (!allItems.length || !query) recentSection.style.minHeight = "";
    else if (!lastQuery) recentSection.style.minHeight = recentSection.getBoundingClientRect().height + "px";
  }
  lastQuery = query;
  // A background sync can prepend a row while the user is reading lower down.
  const listTop = sameQuery && previousScroll > 0 && !focusPath ? recentList.getBoundingClientRect?.().top : undefined;
  const anchor = listTop === undefined ? null : [...recentList.children].find(row => row.getBoundingClientRect().bottom > listTop);
  const anchorTop = anchor?.getBoundingClientRect().top;
  let newAnchor;
  let moveFocus;

  recentFilterWrap.hidden = allItems.length === 0;
  clearFilter.hidden = query.length === 0;
  recentList.textContent = "";

  recentCount.textContent = count;
  if (!allItems.length && hadFilterFocus) enabled.focus();
  recentEmpty.hidden = filtered.length > 0;
  if (filtered.length === 0) {
    recentEmpty.textContent = paused
      ? "Sharing is paused. Toggle Share above to resume."
      : allItems.length > 0
        ? "No matching synced files."
        : "Completed files from any save folder appear here after sync.";
  }

  filtered.forEach((item, index) => {
    const li = document.createElement("li");
    li.className = "recent-item";
    li.tabIndex = index === 0 ? 0 : -1;
    li.addEventListener("focusin", () => setActiveRow(li));
    li.title = item.path || item.name;
    li.setAttribute("aria-label", item.path || item.name || "Synced file");
    li.setAttribute("aria-keyshortcuts", "Enter Control+C Control+Shift+C Shift+Enter");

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
      showBtn.tabIndex = li.tabIndex;
      showBtn.className = "show-path";
      showBtn.title = "Show in folder (Shift+Enter)";
      showBtn.setAttribute("aria-label", `Show ${item.name || "file"} in folder`);
      showBtn.innerHTML = '<svg class="icon-sm" viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z"/></svg>';
      showBtn.addEventListener("click", e => {
        e.stopPropagation();
        void reveal(item);
      });
      actions.append(showBtn);
    }

    const copy = document.createElement("button");
    copy.type = "button";
    copy.tabIndex = li.tabIndex;
    copy.className = "copy-path";
    copy.textContent = "Copy";
    copy.title = "Copy full file path (Enter)";
    copy.setAttribute("aria-label", `Copy path for ${item.name || "file"}`);
    copy.addEventListener("click", async e => {
      e.stopPropagation();
      await copyFilePath(item, copy);
    });
    actions.append(copy);

    li.addEventListener("click", () => void copyFilePath(item, copy));
    li.addEventListener("keydown", async e => {
      if (composing(e) || e.altKey) return;
      if (e.repeat && (e.key === "Enter" || e.code === "NumpadEnter" || (e.ctrlKey || e.metaKey) && e.code === "KeyC")) {
        e.preventDefault();
        return;
      }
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
      } else if ((e.ctrlKey || e.metaKey) && !e.altKey && (e.code === "KeyC" || (!e.code && ["c", "с"].includes(e.key?.toLowerCase())))) {
        const selectedText = typeof globalThis.getSelection === "function" ? String(globalThis.getSelection() ?? "") : "";
        if (!selectedText) {
          e.preventDefault();
          await copyFilePath(item, copy);
        }
      } else if (e.key === "Enter" || e.code === "NumpadEnter") {
        const isRowButton = e.target !== li && ((typeof HTMLButtonElement === "function" && e.target instanceof HTMLButtonElement) || String(e.target?.tagName || "").toUpperCase() === "BUTTON");
        if (isRowButton) return;
        e.preventDefault();
        if (e.shiftKey) {
          if (Number.isInteger(item.id) && typeof chrome?.downloads?.show === "function") {
            await reveal(item);
          } else {
            prefsFeedback.textContent = "Folder view unavailable for this entry.";
          }
        } else {
          await copyFilePath(item, copy);
        }
      }
    });

    li.append(name, time, actions, fileIcon(item.path));
    recentList.append(li);
    if (anchor?.title === li.title) newAnchor = li;
    if (focusPath && focusPath === li.title) moveFocus = action ? li.querySelector("." + action) ?? li : li;
  });
  if (focusPath) {
    recentList.scrollTop = previousScroll;
    const fallback = allItems.length ? recentFilter : enabled;
    (moveFocus ?? fallback).focus({preventScroll: true});
    moveFocus?.scrollIntoView?.({block: "nearest"});
  } else {
    if (newAnchor) recentList.scrollTop += newAnchor.getBoundingClientRect().top - anchorTop;
    else recentList.scrollTop = sameQuery ? previousScroll : 0;
  }
}

function updateMaxItemsChrome(val) {
  const extended = val < 10;
  maxItemsRow.dataset.extended = String(extended);
  maxItemsSlider.value = String(Math.max(10, val));
  maxItemsSlider.setAttribute("aria-valuetext", val + " files" + (extended ? " (below slider range)" : ""));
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
  const request = ++rendering;
  try {
    const state = await chrome.storage.local.get(["enabled", "status", "lastSync", "maxItems", "syncIntervalMinutes",
      "syncedCount", "recentPreview", "siteSince", "syncPending", "syncFailures", "syncNotice"]);
    if (request !== rendering) return;
    if (typeof state.status !== "string") state.status = "";
    if (typeof state.syncNotice !== "string") state.syncNotice = "";
    latestState = state;
    if (siteOptIn && !savingConsent) {
      siteOptIn.checked = Boolean(siteConsent(state));
      siteOptIn.disabled = false;
    }
    if (!writing && !sliding) {
      lastSaved = normalizePrefs(state);
      renderPrefsUI(lastSaved);
    }
    const visible = {...state, enabled: currentPrefs.enabled};
    renderBadge(visible);
    if (!syncInFlight) {
      const time = formatTime(state.lastSync);
      if (!currentPrefs.enabled) {
        status.textContent = state.status?.startsWith("Paused") ? state.status.replace(/^Paused · (.)/, (_, initial) => initial.toUpperCase()) : "Clearing local list…";
      } else if (state.syncPending && !state.syncFailures) {
        status.textContent = "Updating the desktop list…";
      } else if (state.syncNotice) {
        status.textContent = state.syncNotice;
      } else if (state.status?.startsWith("Connected · schedule")) {
        status.textContent = "Synced. Could not update the schedule. Try again.";
      } else if (state.status?.startsWith("Connected")) {
        status.textContent = time ? "Last sync " + time : "Downloads are up to date";
      } else {
        status.textContent = state.status?.startsWith("Paused") ? "Waiting for sync…"
          : (state.status || "Choose Connect Chrome in ClipDrop Settings → Downloads.");
      }
    }
    if (!jsonBoxWrap.hidden) previewImport();
    renderRecent(visible);
  } catch {
    if (request === rendering) status.textContent = "Cannot read this profile. Reopen the popup to retry.";
  }
}

async function synchronize(type = "sync") {
  const request = ++syncing;
  syncInFlight = true;
  syncBtn.setAttribute("aria-disabled", "true");
  syncBtn.setAttribute("aria-busy", "true");
  status.textContent = "Syncing…";
  let response;
  try { response = await chrome.runtime.sendMessage({type}); }
  catch { response = {ok: false}; }
  if (request !== syncing) return;
  syncInFlight = false;
  syncBtn.removeAttribute("aria-disabled");
  syncBtn.removeAttribute("aria-busy");
  await render();
  if (request !== syncing) return;
  if (response?.ok !== true && !latestState.syncFailures) {
    status.textContent = currentPrefs.enabled
      ? "Sync failed. Reconnect Chrome in ClipDrop Settings → Downloads, then retry."
      : "Paused. Reconnect and Sync now to clear the desktop list.";
  } else if (response?.ok === true && response.alarmOk === false) {
    status.textContent = "Synced. Could not update the schedule. Try again.";
  }
}

async function persistPrefs(nextPrefs, messageType = "sync", promote = false) {
  const revision = ++saveRevision;
  const normalized = normalizePrefs(nextPrefs);
  const patch = {...normalized, ...(promote ? {defaultPrefs: normalized} : {})};
  writing = true;
  renderPrefsUI(normalized);
  if (!normalized.enabled) {
    renderBadge({enabled: false});
    status.textContent = "Clearing local list…";
    renderRecent({...latestState, enabled: false});
  }
  saveState.textContent = "Saving…";
  // Serialize writes only. A missing native host must not hold up the next edit.
  const write = writes.then(async () => {
    const changed = !lastSaved || formatSettingsDiff(lastSaved, normalized).length !== 0;
    if (normalized.enabled && lastSaved?.enabled === false &&
        siteConsent(await chrome.storage.local.get(["siteSince"]))) {
      // Do not retrospectively attach domains to files completed while paused.
      patch.siteSince = Date.now();
    }
    await saveLocal(chrome.storage.local, patch);
    lastSaved = normalized;
    return changed;
  });
  writes = write.catch(() => {});
  let changed;
  try {
    changed = await write;
  } catch {
    if (revision === saveRevision) {
      writing = false;
      saveState.textContent = "Save failed";
      renderPrefsUI(lastSaved ?? latestState);
      await render();
    }
    return false;
  }
  if (revision !== saveRevision) return false;
  writing = false;
  saveState.textContent = "Saved";
  // Exactly one initiator per preference change. The storage listener survives
  // popup closure. An identical write emits no event, so explicitly retry it.
  if (changed) await render();
  else await synchronize(messageType);
  return revision === saveRevision;
}

enabled.addEventListener("change", async () => {
  await persistPrefs({...currentPrefs, enabled: enabled.checked}, "sync");
});

siteOptIn?.addEventListener("change", async () => {
  const siteSince = siteOptIn.checked ? Date.now() : 0;
  savingConsent = siteOptIn.disabled = true;
  siteStatus.textContent = "Saving…";
  const write = writes.then(() => saveLocal(chrome.storage.local, {siteSince}));
  writes = write.catch(() => {});
  try {
    await write;
    siteStatus.textContent = siteSince ? "Saved · Set rules in ClipDrop → Naming & Routing."
      : "Off · The next successful sync clears shared site names.";
  } catch {
    siteOptIn.checked = Boolean(siteConsent(latestState));
    siteStatus.textContent = "Could not save your choice. Try again.";
  } finally {
    savingConsent = siteOptIn.disabled = false;
    await render();
  }
});

syncBtn.addEventListener("click", () => { if (!syncInFlight) void synchronize("sync"); });

recentFilter.addEventListener("input", () => renderRecent(latestState));
recentFilter.addEventListener("keydown", e => {
  if (composing(e) || e.altKey || e.ctrlKey || e.metaKey) return;
  if (e.repeat && e.key === "Escape") { e.preventDefault(); return; }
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
    if (composing(e) || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return;
    if (!["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "Home", "End"].includes(e.key)) return;
    e.preventDefault();
    if (e.repeat) return;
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
  sliding = true;
  const val = normalizePrefs({...currentPrefs, maxItems: maxItemsSlider.value}).maxItems;
  maxItemsInput.value = String(val);
  delete maxItemsWrap.dataset.invalid;
  maxItemsInput.removeAttribute("aria-invalid");
  updateMaxItemsChrome(val);
  saveState.textContent = "Preview";
});

maxItemsSlider.addEventListener("change", () => {
  sliding = false;
  const val = normalizePrefs({...currentPrefs, maxItems: maxItemsSlider.value}).maxItems;
  renderPrefsUI({...currentPrefs, maxItems: val});
  void persistPrefs({...currentPrefs, maxItems: val});
});

maxItemsSlider.addEventListener("dblclick", e => {
  e.preventDefault();
  sliding = false;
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
  const raw = /^[0-9]+$/.test(trimmed) ? Number(trimmed) : NaN;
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
  if (composing(e)) return;
  if (e.key === "Enter" || e.code === "NumpadEnter") {
    e.preventDefault();
    if (!e.repeat) commitNumericInput();
  } else if (e.key === "Escape") {
    e.preventDefault();
    e.stopPropagation();
    if (e.repeat) return;
    maxItemsInput.value = String(currentPrefs.maxItems);
    delete maxItemsWrap.dataset.invalid;
    maxItemsInput.removeAttribute("aria-invalid");
    prefsFeedback.textContent = "Kept previous max entries.";
  }
});

maxItemsInput.addEventListener("blur", () => { void commitNumericInput(); });

resetMaxItems.addEventListener("click", () => {
  maxItemsInput.value = String(DEFAULT_PREFS.maxItems);
  delete maxItemsWrap.dataset.invalid;
  maxItemsInput.removeAttribute("aria-invalid");
  renderPrefsUI({...currentPrefs, maxItems: DEFAULT_PREFS.maxItems});
  void persistPrefs({...currentPrefs, maxItems: DEFAULT_PREFS.maxItems}, "sync");
  prefsFeedback.textContent = `Max entries reset to ${DEFAULT_PREFS.maxItems} files.`;
});

async function applyParsedSnapshot(text, promoteDefault) {
  const request = pasteRequest;
  const before = {...currentPrefs};
  const parsed = parseSettingsSnapshot(text);
  const diffs = formatSettingsDiff(before, parsed);
  delete maxItemsWrap.dataset.invalid;
  maxItemsInput.removeAttribute("aria-invalid");
  maxItemsInput.value = String(parsed.maxItems);
  renderPrefsUI(parsed);
  const saved = await persistPrefs(parsed, "reconfigure", promoteDefault);
  if (request !== pasteRequest) return false;
  if (!saved) {
    prefsFeedback.textContent = "Could not save companion settings.";
    return false;
  }
  const summary = diffs.length > 0 ? diffs.join(" · ") : "no value changes";
  prefsFeedback.textContent = promoteDefault
    ? `Applied & set as profile default (${summary}).`
    : `Settings applied (${summary}).`;
  return true;
}

function editJson(target, text = "", promote = false) {
  jsonPromoteDefault = promote;
  jsonReturnTarget = target;
  jsonBox.value = text;
  jsonBoxWrap.hidden = false;
  applyJson.textContent = promote ? "Apply & default" : "Apply JSON";
  applyJsonDefault.hidden = promote;
  previewImport();
  jsonBox.focus();
}

function previewImport() {
  if (!review) return;
  applyJson.disabled = applyJsonDefault.disabled = true;
  jsonBox.removeAttribute("aria-invalid");
  if (!jsonBox.value.trim()) { review.textContent = "Only ClipDrop companion preferences are imported."; return; }
  try {
    const changes = formatSettingsDiff(currentPrefs, parseSettingsSnapshot(jsonBox.value));
    review.textContent = changes.join(" · ") || "No preference changes";
    applyJson.disabled = applyJsonDefault.disabled = false;
  } catch {
    jsonBox.setAttribute("aria-invalid", "true");
    review.textContent = "Enter a complete companion settings snapshot.";
  }
}

importPrefs?.addEventListener("click", () => {
  pasteRequest++;
  editJson(importPrefs);
  prefsFeedback.textContent = "Paste JSON to review changes before applying.";
});
jsonBox.addEventListener("input", () => { pasteRequest++; previewImport(); });

copyPrefs.addEventListener("click", async () => {
  const request = ++pasteRequest;
  const payload = JSON.stringify(exportSettingsSnapshot(currentPrefs, saveState.textContent === "Saved" ? "Saved" : "Pending"), null, 2);
  try {
    await navigator.clipboard.writeText(payload);
    if (request === pasteRequest) prefsFeedback.textContent = "Companion settings copied to clipboard.";
  } catch {
    if (request !== pasteRequest) return;
    editJson(copyPrefs, payload);
    jsonBox.select();
    prefsFeedback.textContent = "Clipboard blocked — copy the JSON below.";
  }
});

async function startPaste(promoteDefault) {
  const target = promoteDefault ? pasteDefault : pastePrefs;
  const request = ++pasteRequest, revision = saveRevision;
  let text = "";
  try { text = await navigator.clipboard.readText(); }
  catch { /* use the manual editor */ }
  if (request !== pasteRequest || revision !== saveRevision) return;
  if (text.trim()) {
    try {
      if (await applyParsedSnapshot(text, promoteDefault)) jsonBoxWrap.hidden = true;
      return;
    } catch { /* Never display unrelated clipboard contents or parser excerpts. */ }
  }
  editJson(target, "", promoteDefault);
  prefsFeedback.textContent = "Paste a companion settings snapshot below to review it.";
}

pastePrefs.addEventListener("click", () => void startPaste(false));
pasteDefault.addEventListener("click", () => void startPaste(true));

applyJson.addEventListener("click", async () => {
  try {
    if (await applyParsedSnapshot(jsonBox.value, jsonPromoteDefault)) closeJsonEditor();
  } catch (err) {
    prefsFeedback.textContent = err instanceof SyntaxError ? "Enter valid companion JSON." : err.message;
  }
});

applyJsonDefault.addEventListener("click", async () => {
  try {
    if (await applyParsedSnapshot(jsonBox.value, true)) closeJsonEditor();
  } catch (err) {
    prefsFeedback.textContent = err instanceof SyntaxError ? "Enter valid companion JSON." : err.message;
  }
});

function closeJsonEditor() {
  pasteRequest++;
  jsonPromoteDefault = false;
  jsonBox.value = "";
  jsonBoxWrap.hidden = true;
  jsonReturnTarget.focus();
}

closeJson.addEventListener("click", closeJsonEditor);

jsonBox.addEventListener("keydown", e => {
  if (composing(e)) return;
  if (e.key === "Escape") {
    e.preventDefault();
    e.stopPropagation();
    if (!e.repeat) closeJsonEditor();
  }
});

saveDefault.addEventListener("click", async () => {
  const defaults = normalizePrefs(currentPrefs);
  try {
    await saveLocal(chrome.storage.local, {defaultPrefs: defaults});
    prefsFeedback.textContent = "Saved current settings as your profile default.";
  } catch { prefsFeedback.textContent = "Could not save your profile default."; }
});

restoreDefault.addEventListener("click", async () => {
  const revision = saveRevision;
  let stored;
  try { stored = await chrome.storage.local.get(["defaultPrefs"]); }
  catch { prefsFeedback.textContent = "Could not load your profile default."; return; }
  if (revision !== saveRevision) return;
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
  if (e.defaultPrevented || composing(e) || e.altKey) return;
  const isSelect = typeof HTMLSelectElement === "function" && e.target instanceof HTMLSelectElement;
  const inField = e.target instanceof HTMLInputElement || e.target instanceof HTMLTextAreaElement || isSelect || Boolean(e.target?.isContentEditable);
  const kLower = e.key?.toLowerCase();
  const isCopyPrefsKey = e.code === "KeyC" || (!e.code && (kLower === "c" || kLower === "с"));
  const isImportPrefsKey = e.code === "KeyV" || (!e.code && (kLower === "v" || kLower === "м"));
  if (!inField && !e.repeat && e.ctrlKey && e.shiftKey && !e.metaKey &&
      !e.target?.closest?.(".recent-item") && (isCopyPrefsKey || isImportPrefsKey)) {
    e.preventDefault();
    if (prefsDetails) prefsDetails.open = true;
    (isCopyPrefsKey ? copyPrefs : importPrefs)?.click();
    return;
  }
  const isSlash = !inField && !e.ctrlKey && !e.altKey && !e.metaKey && !e.shiftKey && (e.code === "Slash" || (!e.code && (e.key === "/" || e.key === ".")));
  const isFind = (e.ctrlKey || e.metaKey) && !e.shiftKey && (e.code === "KeyF" || (!e.code && (kLower === "f" || kLower === "а")));
  if (isSlash || (isFind && (!inField || e.target === recentFilter))) {
    if (!recentFilterWrap.hidden) {
      e.preventDefault();
      if (e.repeat) return;
      recentFilter.focus();
      recentFilter.select();
    }
  } else if (e.key === "Escape") {
    if (e.repeat) { e.preventDefault(); return; }
    if (!jsonBoxWrap.hidden) {
      e.preventDefault();
      closeJsonEditor();
    } else if (recentFilter.value.length > 0) {
      e.preventDefault();
      recentFilter.value = "";
      renderRecent(latestState);
      recentFilter.focus();
    }
  }
});

chrome.storage.onChanged.addListener((changes, area) => {
  if (area && area !== "local") return;
  const keys = Object.keys(changes || {});
  if (keys.every(key => ["defaultPrefs", "revision", "profileId"].includes(key))) return;
  void render();
});
void render();
