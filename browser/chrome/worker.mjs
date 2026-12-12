import {createSync, normalizePrefs} from "./downloads.mjs";

const sync = createSync(chrome);

// Keep storage events and popup reconfiguration ordered even if Chrome
// resolves their async operations out of order. Always read the latest value.
let scheduling = Promise.resolve();
function applyAlarmSchedule() {
  scheduling = scheduling.catch(() => {}).then(async () => {
    const prefs = normalizePrefs(await chrome.storage.local.get(["syncIntervalMinutes", "enabled"]));
    if (!prefs.enabled || !prefs.syncIntervalMinutes) await chrome.alarms.clear("reconcile");
    else await chrome.alarms.create("reconcile", {periodInMinutes: prefs.syncIntervalMinutes});
  });
  return scheduling;
}

async function start() {
  // A scheduler error should never block a pause or manual sync.
  const [alarm, result] = await Promise.allSettled([applyAlarmSchedule(), sync()]);
  const ok = result.status === "fulfilled" && result.value.ok;
  if (ok && alarm.status === "rejected") {
    try { await chrome.storage.local.set({status: "Synced · schedule unavailable. Retry from Settings."}); }
    catch { /* The explicit reconfigure response also reports the alarm error. */ }
  }
  return {ok, alarmOk: alarm.status === "fulfilled"};
}

// Register synchronously: a resumed MV3 worker must handle its wake event.
async function syncWhenEnabled() {
  try {
    const {enabled} = await chrome.storage.local.get(["enabled"]);
    if (enabled !== false) await sync();
  } catch { /* Next startup, event or manual sync retries. */ }
}
chrome.downloads.onChanged.addListener(delta => {
  if (delta.state || delta.filename || delta.exists || delta.danger || delta.endTime) void syncWhenEnabled();
});
chrome.downloads.onErased.addListener(() => void syncWhenEnabled());
chrome.runtime.onInstalled.addListener(() => void start());
chrome.runtime.onStartup.addListener(() => void start());
chrome.alarms.onAlarm.addListener(alarm => { if (alarm.name === "reconcile") void sync(); });
chrome.storage.onChanged.addListener((changes, area) => {
  if (area !== "local") return;
  // A popup can close between persisting an edit and messaging this worker.
  if (changes.enabled || changes.syncIntervalMinutes) void start();
  else if (changes.maxItems) void sync();
});
chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (sender.id !== chrome.runtime.id || sender.url !== chrome.runtime.getURL("popup.html")) return false;
  if (message?.type === "sync") {
    sync().then(reply, () => reply({ok: false}));
    return true;
  }
  if (message?.type === "reconfigure") {
    start().then(reply, () => reply({ok: false}));
    return true;
  }
  return false;
});
