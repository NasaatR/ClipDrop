export const HOST = "com.nasaat.clipdrop.downloads";
export const QUERY = Object.freeze({state: "complete", exists: true, orderBy: ["-endTime"], limit: 200});
export const DEFAULT_PREFS = Object.freeze({enabled: true, maxItems: 200, syncIntervalMinutes: 5});
export const VALID_INTERVALS = new Set([0, 1, 5, 15]);
const readyDanger = new Set(["safe", "accepted", "allowlistedByPolicy", "deepScannedSafe"]);

export function normalizePrefs(raw = {}) {
  const enabled = raw?.enabled !== false;
  const parsedMax = Number(raw?.maxItems);
  const maxItems = Number.isFinite(parsedMax) ? Math.min(200, Math.max(1, Math.round(parsedMax))) : DEFAULT_PREFS.maxItems;
  const parsedInterval = Number(raw?.syncIntervalMinutes);
  const syncIntervalMinutes = VALID_INTERVALS.has(parsedInterval) ? parsedInterval : DEFAULT_PREFS.syncIntervalMinutes;
  return {enabled, maxItems, syncIntervalMinutes};
}

const graphemes = new Intl.Segmenter(undefined, {granularity: "grapheme"});
export function middleTruncateFileName(pathOrName, maxChars = 32) {
  const text = String(pathOrName ?? "");
  const name = text.slice(1 + Math.max(text.lastIndexOf("\\"), text.lastIndexOf("/")));
  if (name.length <= maxChars) return name;
  const chars = Array.from(graphemes.segment(name), part => part.segment);
  if (chars.length <= maxChars) return name;
  if (maxChars <= 1) return maxChars === 1 ? "…" : "";
  const dot = chars.lastIndexOf(".");
  const ext = dot > 0 && chars.length - dot <= 10 ? chars.length - dot : 0;
  const room = maxChars - 1;
  const tail = Math.min(room, Math.max(ext + 1, Math.round(room * 0.4)));
  return chars.slice(0, room - tail).join("") + "…" + chars.slice(-tail).join("");
}

export function filterRecentItems(items, query = "") {
  const list = Array.isArray(items) ? items : [];
  const q = String(query ?? "").trim().toLowerCase();
  if (!q) return list;
  return list.filter(item => {
    const name = String(item?.name ?? "").toLowerCase();
    const path = String(item?.path ?? "").toLowerCase();
    return name.includes(q) || path.includes(q);
  });
}

// Preview filtering only covers the bounded local list, never the whole catalog.
export function recentView(state = {}, query = "") {
  const paused = state.enabled === false;
  const items = !paused && Array.isArray(state.recentPreview)
    ? state.recentPreview.filter(item => item && typeof item.path === "string" && item.path.length).slice(0, 25) : [];
  const total = Number.isSafeInteger(state.syncedCount) && state.syncedCount >= items.length ? state.syncedCount : items.length;
  const filtered = filterRecentItems(items, query);
  const clipped = total > items.length;
  const count = items.length === 0 ? "" : String(query ?? "").trim()
    ? `${filtered.length} / ${items.length}${clipped ? " recent" : ""}`
    : clipped ? `Latest ${items.length} of ${total}` : `${items.length} total`;
  return {items, filtered, count, paused};
}

export function formatSettingsDiff(current, next) {
  const a = normalizePrefs(current);
  const b = normalizePrefs(next);
  const diffs = [];
  if (a.enabled !== b.enabled) diffs.push(`Share: ${a.enabled ? "On" : "Off"} → ${b.enabled ? "On" : "Off"}`);
  const fmtInt = v => (v === 0 ? "Manual" : `${v}m`);
  if (a.syncIntervalMinutes !== b.syncIntervalMinutes) diffs.push(`Interval: ${fmtInt(a.syncIntervalMinutes)} → ${fmtInt(b.syncIntervalMinutes)}`);
  if (a.maxItems !== b.maxItems) diffs.push(`Max entries: ${a.maxItems} → ${b.maxItems}`);
  return diffs;
}

export function exportSettingsSnapshot(prefs, persistence = "Saved") {
  return {
    format: "ClipDrop.ChromeCompanion",
    version: 1,
    scope: "Profile",
    persistence: persistence === "Pending" ? "Pending" : "Saved",
    units: {maxItems: "files", syncIntervalMinutes: "minutes"},
    settings: normalizePrefs(prefs)
  };
}

export function parseSettingsSnapshot(input) {
  if (typeof input === "string" && input.length > 16384) throw new Error("Companion snapshot exceeds 16K characters.");
  const parsed = typeof input === "string" ? JSON.parse(input.replace(/^\uFEFF/, "")) : input;
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error("Invalid ClipDrop companion settings JSON.");
  }
  if (parsed.format !== "ClipDrop.ChromeCompanion" || parsed.version !== 1 || parsed.scope !== "Profile") {
    throw new Error("Unsupported companion snapshot format or version.");
  }
  const s = parsed.settings;
  if (!s || typeof s !== "object" || Array.isArray(s) || typeof s.enabled !== "boolean") {
    throw new Error("Companion snapshot is missing valid settings.");
  }
  if (Object.keys(s).some(key => !Object.hasOwn(DEFAULT_PREFS, key))) throw new Error("Unknown profile preference.");
  const maxItems = s.maxItems;
  if (!Number.isInteger(maxItems) || maxItems < 1 || maxItems > 200) {
    throw new Error("Max entries must be an integer between 1 and 200.");
  }
  const interval = s.syncIntervalMinutes;
  if (!VALID_INTERVALS.has(interval)) {
    throw new Error("Sync interval must be 0, 1, 5, or 15 minutes.");
  }
  return {enabled: s.enabled, maxItems, syncIntervalMinutes: interval};
}

// Same lexical policy as BrowserDownloads.IsLocalWindowsPath. No filesystem
// probes from the extension. Normalize separators before comparing or sending.
export function localPath(name) {
  if (typeof name !== "string" || name.length > 4096 || !/^[a-z]:[\\/]/i.test(name) ||
      /[\x00-\x1f\x7f-\x9f<>:"|?*\uD800-\uDFFF]/u.test(name.slice(2))) return null;
  const parts = name.slice(3).split(/[\\/]/);
  for (const part of parts) {
    if (!part || /[ .]$/.test(part) ||
        /^(?:con|prn|aux|nul|conin\$|conout\$|clock\$|(?:com|lpt)[0-9¹²³]) *(?:\.|$)/i.test(part)) return null;
  }
  if (/^\.|\.(crdownload|part|partial|tmp|download|opdownload)$/i.test(parts.at(-1))) return null;
  return name.replaceAll("/", "\\");
}

function collect(items, profileId, revision, now, maxItems) {
  const limit = normalizePrefs({maxItems}).maxItems;
  const encoder = new TextEncoder();
  const message = {version: 1, type: "downloads", profileId, revision, capturedUtc: now.toISOString(), files: []};
  let size = encoder.encode(JSON.stringify(message)).length;
  const newest = new Map(), preview = [];
  for (const item of items) {
    if (item?.state !== "complete" || item.exists !== true || item.incognito ||
        !readyDanger.has(item.danger) || typeof item.endTime !== "string") continue;
    const time = Date.parse(item.endTime);
    if (!Number.isFinite(time) || time < 0 || time > now.getTime() + 300000) continue;
    const path = localPath(item.filename);
    if (!path) continue;
    const key = path.toLowerCase(), previous = newest.get(key);
    if (!previous || previous.time < time) newest.set(key, {path, time, id: item.id});
  }
  for (const {path, time, id} of [...newest.values()].sort((a, b) => b.time - a.time)) {
    const entry = {path, completedUtc: new Date(time).toISOString()};
    const added = encoder.encode(JSON.stringify(entry)).length + (message.files.length ? 1 : 0);
    if (size + added > 400 * 1024) continue;
    size += added;
    message.files.push(entry);
    // Retain the winning download ID for Show in folder, never a blocked duplicate.
    if (preview.length < 25) preview.push({...entry, name: middleTruncateFileName(path, 48),
      ...(Number.isInteger(id) && id >= 0 ? {id} : {})});
    if (message.files.length === limit) break;
  }
  return {message, preview};
}

export function snapshot(items, profileId, revision, now = new Date(), maxItems = DEFAULT_PREFS.maxItems) {
  return collect(items, profileId, revision, now, maxItems).message;
}

export async function saveLocal(storage, values) {
  if (await storage.set(values) === false) throw new Error("Profile storage is unavailable.");
}

const uuid = /^[a-f\d]{8}-(?:[a-f\d]{4}-){3}[a-f\d]{12}$/i;
export function createSync(api, randomId = () => crypto.randomUUID(), clock = () => new Date()) {
  let active, pending = false;
  const local = api.storage.local;
  async function current(prefs) {
    const latest = normalizePrefs(await local.get(["enabled", "maxItems"]));
    if (latest.enabled === prefs.enabled && latest.maxItems === prefs.maxItems) return true;
    pending = true;
    return false;
  }
  async function once() {
    const state = await local.get(["enabled", "profileId", "revision", "maxItems", "syncIntervalMinutes"]);
    const prefs = normalizePrefs(state);
    const profileId = uuid.test(state.profileId) ? state.profileId : randomId();
    const previous = Number.isSafeInteger(state.revision) ? state.revision : 0;
    const revision = Math.max(clock().getTime(), previous + 1);
    if (!Number.isSafeInteger(revision) || revision <= 0) throw new Error("Invalid revision.");
    await saveLocal(local, {profileId, revision, ...(!prefs.enabled ? {recentPreview: [], syncedCount: 0,
      status: "Paused · waiting for local list to clear"} : {})});
    const items = prefs.enabled ? await api.downloads.search(QUERY) : [];
    if (!await current(prefs)) return;
    const {message, preview} = collect(items, profileId, revision, clock(), prefs.maxItems);
    const response = await api.runtime.sendNativeMessage(HOST, message);
    if (response?.ok !== true || response.changed === false) throw new Error("Snapshot not applied.");
    // A pause during the host call must not republish a stale preview.
    if (!await current(prefs)) return;
    const count = message.files.length;
    await saveLocal(local, {
      status: prefs.enabled ? "Connected · " + count + (count === 1 ? " file" : " files") + " synced"
                            : "Paused · local list cleared",
      lastSync: clock().toISOString(), syncedCount: count, recentPreview: preview
    });
  }
  async function report(ok) {
    if (!ok) {
      try {
        const {enabled} = await local.get(["enabled"]);
        await saveLocal(local, enabled === false
          ? {recentPreview: [], syncedCount: 0, status: "Paused · local list may remain. Reconnect and Sync now to clear."}
          : {status: "Not connected · in ClipDrop Settings → Downloads, choose Connect Chrome"});
      } catch { /* The popup can still use the returned acknowledgement. */ }
    }
    try {
      if (!ok) await api.action.setBadgeBackgroundColor({color: "#424242"});
      await api.action.setBadgeText({text: ok ? "" : "!"});
    } catch { /* Badge failures do not change the result of a native write. */ }
  }
  async function drain() {
    let ok = false;
    try {
      while (pending) {
        pending = false;
        try { await once(); ok = true; }
        catch { ok = false; }
        await report(ok);
      }
      return {ok};
    } finally { active = undefined; }
  }
  return function sync() {
    pending = true;
    return active ??= drain();
  };
}
