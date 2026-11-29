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

export function middleTruncateFileName(pathOrName, maxChars = 32) {
  const text = String(pathOrName ?? "");
  const slash = Math.max(text.lastIndexOf("\\"), text.lastIndexOf("/"));
  const name = slash >= 0 ? text.slice(slash + 1) : text;
  if (name.length <= maxChars) return name;
  const dot = name.lastIndexOf(".");
  const ext = dot > 0 && name.length - dot <= 10 ? name.slice(dot) : "";
  const stem = ext ? name.slice(0, dot) : name;
  const budget = Math.max(4, maxChars - ext.length - 1);
  const head = Math.ceil(budget * 0.6);
  const tail = Math.max(1, budget - head);
  return `${stem.slice(0, head)}…${stem.slice(Math.max(head, stem.length - tail))}${ext}`;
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
  const parsed = typeof input === "string" ? JSON.parse(input) : input;
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error("Invalid ClipDrop companion settings JSON.");
  }
  if (parsed.format !== "ClipDrop.ChromeCompanion" || parsed.version !== 1) {
    throw new Error("Unsupported companion snapshot format or version.");
  }
  const s = parsed.settings;
  if (!s || typeof s !== "object" || Array.isArray(s) || typeof s.enabled !== "boolean") {
    throw new Error("Companion snapshot is missing valid settings.");
  }
  const maxItems = Number(s.maxItems);
  if (!Number.isInteger(maxItems) || maxItems < 1 || maxItems > 200) {
    throw new Error("Max entries must be an integer between 1 and 200.");
  }
  const interval = Number(s.syncIntervalMinutes);
  if (!VALID_INTERVALS.has(interval)) {
    throw new Error("Sync interval must be 0, 1, 5, or 15 minutes.");
  }
  return {enabled: s.enabled, maxItems, syncIntervalMinutes: interval};
}

export function snapshot(items, profileId, revision, now = new Date(), maxItems = DEFAULT_PREFS.maxItems) {
  const limit = Number.isFinite(Number(maxItems)) ? Math.min(200, Math.max(1, Math.round(Number(maxItems)))) : 200;
  const seen = new Set(), encoder = new TextEncoder();
  const message = {version: 1, type: "downloads", profileId, revision, capturedUtc: now.toISOString(), files: []};
  let size = encoder.encode(JSON.stringify(message)).length;
  const candidates = items.filter(item => item.state === "complete" && item.exists !== false && !item.incognito &&
    readyDanger.has(item.danger) && typeof item.filename === "string" && item.filename.length <= 4096 &&
    /^(?:[a-z]:[\\/]|\\\\[^?.\\/])/i.test(item.filename) && !/[\u0000-\u001f]/.test(item.filename) &&
    Number.isFinite(Date.parse(item.endTime)) && Date.parse(item.endTime) <= now.getTime() + 300000)
    .sort((a, b) => Date.parse(b.endTime) - Date.parse(a.endTime));
  for (const item of candidates) {
    const key = item.filename.toLowerCase();
    if (seen.has(key)) continue;
    const entry = {path: item.filename, completedUtc: new Date(item.endTime).toISOString()};
    const added = encoder.encode(JSON.stringify(entry)).length + (message.files.length ? 1 : 0);
    if (size + added > 400 * 1024) break;
    size += added; seen.add(key); message.files.push(entry);
    if (message.files.length === limit) break;
  }
  return message;
}

export function createSync(api, randomId = () => crypto.randomUUID(), clock = () => new Date()) {
  let active, pending = false;
  async function once() {
    const state = await api.storage.local.get(["enabled", "profileId", "revision", "maxItems", "syncIntervalMinutes"]);
    const prefs = normalizePrefs(state);
    const profileId = state.profileId || randomId();
    const revision = Math.max(clock().getTime(), (state.revision || 0) + 1);
    await api.storage.local.set({profileId, revision});
    const items = !prefs.enabled ? [] : await api.downloads.search(QUERY);
    const payload = snapshot(items, profileId, revision, clock(), prefs.maxItems);
    const response = await api.runtime.sendNativeMessage(HOST, payload);
    if (response?.ok !== true) throw new Error("Native host did not acknowledge the snapshot.");
    const recentPreview = payload.files.slice(0, 5).map(f => ({
      name: middleTruncateFileName(f.path, 48),
      path: f.path,
      completedUtc: f.completedUtc
    }));
    await api.storage.local.set({
      status: !prefs.enabled
        ? "Paused · local list cleared"
        : `Connected · ${payload.files.length} ${payload.files.length === 1 ? "file" : "files"} synced`,
      lastSync: clock().toISOString(),
      syncedCount: payload.files.length,
      recentPreview
    });
    await api.action.setBadgeText({text: ""});
  }
  return function sync() {
    pending = true;
    if (!active) active = (async () => {
      let ok = true;
      while (pending) {
        pending = false;
        try { await once(); ok = true; }
        catch {
          ok = false;
          await api.storage.local.set({status: "Not connected · in ClipDrop Settings → Downloads, choose Connect Chrome"});
          await api.action.setBadgeText({text: "!"});
          await api.action.setBadgeBackgroundColor({color: "#b45309"});
        }
      }
      return {ok};
    })().finally(() => { active = undefined; });
    return active;
  };
}
