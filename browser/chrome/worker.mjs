import {createSync, normalizePrefs} from "./downloads.mjs";

const sync = createSync(chrome);

async function applyAlarmSchedule() {
  const state = await chrome.storage.local.get(["syncIntervalMinutes"]);
  const {syncIntervalMinutes} = normalizePrefs(state);
  await chrome.alarms.clear("reconcile");
  if (syncIntervalMinutes > 0) {
    chrome.alarms.create("reconcile", {periodInMinutes: syncIntervalMinutes});
  }
}

// Register synchronously: a resumed MV3 worker must handle its wake event.
chrome.downloads.onChanged.addListener(delta => {
  if (delta.state || delta.filename || delta.exists || delta.danger || delta.endTime) void sync();
});
chrome.downloads.onErased.addListener(() => void sync());
chrome.runtime.onInstalled.addListener(() => { void applyAlarmSchedule(); void sync(); });
chrome.runtime.onStartup.addListener(() => { void applyAlarmSchedule(); void sync(); });
chrome.alarms.onAlarm.addListener(alarm => { if (alarm.name === "reconcile") void sync(); });
chrome.storage.onChanged.addListener((changes, area) => {
  if (area === "local" && changes.syncIntervalMinutes) void applyAlarmSchedule();
});
chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (sender.id !== chrome.runtime.id || sender.url !== chrome.runtime.getURL("popup.html")) return false;
  if (message?.type === "sync") {
    sync().then(reply, () => reply({ok: false}));
    return true;
  }
  if (message?.type === "reconfigure") {
    applyAlarmSchedule().then(() => sync()).then(reply, () => reply({ok: false}));
    return true;
  }
  return false;
});
