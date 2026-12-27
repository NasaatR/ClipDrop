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
  const normalized = q.normalize("NFC");
  // Keep literal prefixes while a combining mark is still being typed.
  // Only normalize comparisons, since distinct paths can share an NFC form.
  function matches(value) {
    const text = String(value ?? "").toLowerCase();
    return text.includes(q) || text.normalize("NFC").includes(normalized);
  }
  return list.filter(item => matches(item?.name) || matches(item?.path));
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

// Site consent is device-local and deliberately absent from portable settings.
// Chrome supplies URLs in DownloadItem; retain only a validated DNS hostname.
export function siteForDownload(item) {
  for (const raw of [item.referrer, item.finalUrl, item.url]) {
    if (typeof raw !== "string" || raw.length > 8192 || !/^https?:\/\//i.test(raw)) continue;
    try {
      const url = new URL(raw);
      if (url.username || url.password) continue;
      const name = url.hostname.toLowerCase().replace(/\.$/, "");
      const labels = name.split(".");
      if (name.length <= 253 && labels.length >= 2 && !/^\d+$/.test(labels.at(-1)) &&
          labels.every(label => /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/.test(label))) return name;
    } catch { /* Missing or non-public source metadata must not block a file. */ }
  }
}

export function siteConsent(state) {
  return Number.isSafeInteger(state.siteSince) && state.siteSince > 0 ? state.siteSince : 0;
}

function collect(items, profileId, revision, now, maxItems, siteSince = 0) {
  const limit = normalizePrefs({maxItems}).maxItems;
  const encoder = new TextEncoder();
  const message = {version: 1, type: "downloads", profileId, revision, capturedUtc: now.toISOString(), files: []};
  let size = encoder.encode(JSON.stringify(message)).length, oversized = 0;
  const newest = new Map(), preview = [];
  for (const item of items) {
    if (item?.state !== "complete" || item.exists !== true || item.incognito ||
        !readyDanger.has(item.danger) || typeof item.endTime !== "string") continue;
    const time = Date.parse(item.endTime);
    if (!Number.isFinite(time) || time < 0 || time > now.getTime() + 300000) continue;
    const path = localPath(item.filename);
    if (!path) continue;
    const key = path.toLowerCase(), previous = newest.get(key);
    if (!previous || previous.time < time) {
      const site = siteSince && time >= siteSince && time <= now.getTime() ? siteForDownload(item) : undefined;
      newest.set(key, {path, time, id: item.id, site});
    }
  }
  for (const {path, time, id, site} of [...newest.values()].sort((a, b) => b.time - a.time)) {
    const entry = {path, completedUtc: new Date(time).toISOString()};
    if (site) entry.site = site;
    const added = encoder.encode(JSON.stringify(entry)).length + (message.files.length ? 1 : 0);
    if (size + added > 400 * 1024) {
      oversized++;
      continue;
    }
    size += added;
    message.files.push(entry);
    // Retain the winning download ID for Show in folder, never a blocked duplicate.
    if (preview.length < 25) preview.push({path, completedUtc: entry.completedUtc, name: middleTruncateFileName(path, 48),
      ...(Number.isInteger(id) && id >= 0 ? {id} : {})});
    if (message.files.length === limit) break;
  }
  const limited = message.files.length === limit || items.length >= QUERY.limit;
  const notice = oversized ? "Frame limit · " + oversized + " skipped. Shorten long paths."
    : limited ? "Latest " + message.files.length + " files · recent list limit" : "";
  return {message, preview, notice};
}

export function snapshot(items, profileId, revision, now = new Date(), maxItems = DEFAULT_PREFS.maxItems) {
  return collect(items, profileId, revision, now, maxItems).message;
}

export async function saveLocal(storage, values) {
  if (await storage.set(values) === false) throw new Error("Profile storage is unavailable.");
}

const uuid = /^[a-f\d]{8}-(?:[a-f\d]{4}-){3}[a-f\d]{12}$/i;
export const RETRY_ALARM = "retryDownloads";
const keys = ["enabled", "maxItems", "siteSince", "profileId", "revision", "lastSync"];
const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
const fault = (code, retryable = true) => Object.assign(new Error(code), {code, retryable});

// One sendNativeMessage starts a fresh, one-frame host. A late reply cannot
// complete a different request. The host also rejects older revisions on disk.
async function send(api, message, timeoutMs) {
  let timer;
  try {
    return await Promise.race([
      api.runtime.sendNativeMessage(HOST, message),
      new Promise((_, reject) => {
        timer = setTimeout(() => reject(fault("timeout")), timeoutMs);
      })
    ]);
  } catch (error) {
    throw fault(error?.code === "timeout" ? "timeout" : "offline");
  } finally { clearTimeout(timer); }
}

function checkReply(reply, revision) {
  if (reply?.ok !== true) {
    const code = ["busy", "io", "timeout", "invalid", "profiles"].includes(reply?.code)
      ? reply.code : "offline";
    throw fault(code, reply?.retryable !== false && code !== "invalid" && code !== "profiles");
  }
  if (reply.changed === false) {
    if (reply.duplicate === true && reply.revision === revision) return;
    if (Number.isSafeInteger(reply.revision) && reply.revision >= revision &&
        reply.revision < Number.MAX_SAFE_INTEGER) {
      throw Object.assign(fault("stale"), {head: reply.revision});
    }
    throw fault("mismatch", false);
  }
  // 4.5 only replied {ok:true, changed:true}. Never accept a mismatched
  // revision or an unverified duplicate as an acknowledgement.
  if ((reply.changed !== undefined && reply.changed !== true) ||
      (reply.revision !== undefined && (reply.revision !== revision || reply.changed !== true)) ||
      reply.duplicate === true) throw fault("mismatch", false);
}

const failureMessages = {
  offline: "Not connected · choose Connect Chrome in ClipDrop Settings",
  timeout: "ClipDrop took too long to reply",
  busy: "ClipDrop is busy",
  io: "ClipDrop could not write the list",
  invalid: "Could not apply this list · update ClipDrop and its companion together",
  profiles: "Could not add another Chrome profile · check connected profiles",
  profile: "Could not verify the profile ID. Restore the original ID",
  stale: "Newer desktop list detected",
  mismatch: "Could not verify the desktop reply",
  storage: "Could not save this profile · check local storage",
  search: "Could not read recent downloads"
};

// Downloads are a bounded, replace-all catalog, not an append log. Persist
// intent before searching, never a queue of paths, URLs or domain names.
// Chrome is the source of truth after an erasure, pause or worker restart.
export function createSync(api, randomId = () => crypto.randomUUID(), clock = () => new Date(),
  {sleep = wait, timeoutMs = 18000} = {}) {
  let active, pending = false;
  const local = api.storage.local;
  async function current(prefs, consent, profileId) {
    const state = await local.get(["enabled", "maxItems", "siteSince", "profileId"]);
    if (state.profileId !== profileId) throw fault("profile", false);
    const latest = normalizePrefs(state);
    if (latest.enabled === prefs.enabled && latest.maxItems === prefs.maxItems &&
        siteConsent(state) === consent) return true;
    pending = true;
    return false;
  }
  async function badge(text, color) {
    try {
      if (text) await api.action.setBadgeBackgroundColor({color});
      await api.action.setBadgeText({text});
    } catch { /* Badge failures do not change the result of a native write. */ }
  }
  async function schedule(delayInMinutes) {
    try {
      await api.alarms.create(RETRY_ALARM, {delayInMinutes});
      return true;
    } catch { return false; }
  }
  async function once() {
    const state = await local.get(keys);
    const prefs = normalizePrefs(state);
    const consent = siteConsent(state);
    // A replacement ID would clear a different catalog and strand the original.
    // Only initialize profiles with no identity or evidence of earlier delivery.
    const fresh = !Object.hasOwn(state, "profileId") && state.revision === undefined && state.lastSync === undefined;
    const profileId = fresh ? randomId() : state.profileId;
    if (typeof profileId !== "string" || !uuid.test(profileId)) throw fault("profile", false);
    const previous = Number.isSafeInteger(state.revision) ? state.revision : 0;
    let revision = Math.max(clock().getTime(), previous + 1);
    if (!Number.isSafeInteger(revision) || revision <= 0) throw fault("mismatch", false);
    await saveLocal(local, {profileId, revision, syncPending: true,
      ...(!prefs.enabled ? {recentPreview: [], syncedCount: 0, syncNotice: "",
        status: "Paused · waiting for local list to clear"} : {})});
    // Arm a one-shot watchdog even in manual mode. On a normal acknowledgement
    // it is disarmed. If MV3 terminates this worker the next wake re-queries.
    if (api.alarms?.get) await schedule(0.5);
    async function readCatalog() {
      let items;
      try { items = prefs.enabled ? await api.downloads.search(QUERY) : []; }
      catch { throw fault("search"); }
      return collect(items, profileId, revision, clock(), prefs.maxItems, consent);
    }
    let {message, preview, notice} = await readCatalog();
    for (let attempt = 0; ; attempt++) {
      if (!await current(prefs, consent, profileId)) return;
      try {
        checkReply(await send(api, message, timeoutMs), revision);
        break;
      } catch (error) {
        if (error.head) {
          await saveLocal(local, {revision: error.head});
          revision = error.head + 1;
        }
        // Never replay cached files following a download/erase or privacy edit.
        if (!await current(prefs, consent, profileId)) return;
        if (pending) {
          // A sustained download burst must not turn a busy host into a spin loop.
          if (error.retryable) await sleep(125);
          return;
        }
        if (!error.retryable || attempt >= 2 || error.code === "timeout") throw error;
        await sleep(attempt === 0 ? 125 : 500);
        if (pending) return;
        if (error.head) {
          await saveLocal(local, {revision});
          // Only a freshly queried catalog may supersede a newer desktop list.
          ({message, preview, notice} = await readCatalog());
        }
      }
    }
    if (!await current(prefs, consent, profileId)) return;
    const count = message.files.length;
    await saveLocal(local, {
      status: prefs.enabled ? "Connected · " + count + (count === 1 ? " file" : " files") + " synced"
                            : "Paused · local list cleared",
      lastSync: clock().toISOString(), syncedCount: count, recentPreview: preview,
      syncPending: pending, syncFailures: 0, syncNotice: notice
    });
    if (!pending && api.alarms?.get) {
      try { await api.alarms.clear(RETRY_ALARM); } catch { /* A late alarm checks syncPending. */ }
    }
    await badge(notice && prefs.enabled && notice.startsWith("Frame") ? "!" : "", "#a35b05");
  }
  async function report(error) {
    const retry = error?.retryable !== false;
    let state = {};
    try { state = await local.get(["enabled", "syncFailures"]); } catch { /* Badge remains available. */ }
    const failures = 1 + (Number.isSafeInteger(state.syncFailures) ? Math.min(5, Math.max(0, state.syncFailures)) : 0);
    const scheduled = retry && await schedule(Math.min(15, 0.5 * 2 ** (failures - 1)));
    const paused = state.enabled === false;
    const reason = failureMessages[error?.code] ?? failureMessages.storage;
    const status = (paused ? "Paused · local list may remain. " : "") + reason +
      (scheduled ? " · retry queued" : " · use Sync now to retry");
    try {
      await saveLocal(local, {status, syncNotice: "", syncPending: retry, syncFailures: failures,
        ...(paused ? {recentPreview: [], syncedCount: 0} : {})});
    } catch { /* The popup can still use the returned acknowledgement. */ }
    await badge(scheduled ? "…" : "!", scheduled ? "#a35b05" : "#b32638");
  }
  async function drain() {
    let ok = false;
    try {
      while (pending) {
        pending = false;
        try { await once(); ok = true; }
        catch (error) { ok = false; await report(error); }
      }
      return {ok};
    } finally { active = undefined; }
  }
  return function sync() {
    pending = true;
    return active ??= drain();
  };
}
