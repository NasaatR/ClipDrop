import test from "node:test";
import assert from "node:assert/strict";
import {
  snapshot,
  localPath,
  createSync,
  QUERY,
  DEFAULT_PREFS,
  normalizePrefs,
  middleTruncateFileName,
  filterRecentItems,
  recentView,
  formatSettingsDiff,
  exportSettingsSnapshot,
  parseSettingsSnapshot
} from "../../browser/chrome/downloads.mjs";
import {readFile} from "node:fs/promises";
import {createHash} from "node:crypto";

const now = new Date("2026-10-30T10:00:00Z"), id = "16d39af6-474e-4b87-8bd0-634626482f45";
const file = (filename, offset = 0) => ({filename, state: "complete", exists: true, danger: "safe", incognito: false, endTime: new Date(+now + offset).toISOString(), url: "https://private.example/path"});
test("any Windows save folder, completion order, deduplication and no URL leakage", () => {
  const data = snapshot([file("D:\\Art\\image.webp", -1000), file("C:\\Elsewhere\\layout.fig"), file("d:\\Art\\image.webp", -2000)], id, 1, now);
  assert.deepEqual(data.files.map(f => f.path), ["C:\\Elsewhere\\layout.fig", "D:\\Art\\image.webp"]);
  assert.equal(JSON.stringify(data).includes("private.example"), false);
});
test("unfinished, blocked, private, deleted and invalid paths stay out", () => {
  const normal = file("C:\\x.png");
  const data = snapshot([{...normal, state: "in_progress"}, {...normal, danger: "content"}, {...normal, incognito: true}, {...normal, exists: false}, file("../oops"), file("\\\\.\\pipe\\x"), {...normal, endTime: "invalid"}], id, 1, now);
  assert.equal(data.files.length, 0);
});
test("bounded payload, Unicode and a maximum of 200 metadata references", () => {
  const data = snapshot(Array.from({length: 500}, (_, i) => file(`D:\\${"👋".repeat(1000)}${i}.webp`, -i)), id, 1, now);
  assert.ok(data.files.length > 0 && data.files.length <= 200);
  assert.ok(new TextEncoder().encode(JSON.stringify(data)).length < 512 * 1024);
});
function mock() {
  const state = {}, sent = [], badges = []; let searchCalls = 0;
  const api = {storage: {local: {get: async () => ({...state}), set: async value => Object.assign(state, value)}},
    downloads: {search: async query => { searchCalls++; assert.deepEqual(query, QUERY); return [file("D:\\Custom\\тест.png")]; }},
    runtime: {sendNativeMessage: async (host, message) => { sent.push({host, message}); return {ok: true}; }},
    action: {setBadgeText: async value => badges.push(value), setBadgeBackgroundColor: async () => {}}};
  return {api, state, sent, badges, searchCalls: () => searchCalls};
}
test("canonical Cyrillic equivalents match in the filter without rewriting file paths", () => {
  const paths = ["C:\\И\u0306ога\\Кадр.jpg", "C:\\Йога\\Кадр.jpg"];
  const rows = paths.map(path => ({path}));
  assert.deepEqual(filterRecentItems(rows, "йога").map(row => row.path), paths);
  assert.deepEqual(filterRecentItems(rows, "И\u0306ОГА").map(row => row.path), paths);
});
test("typing a decomposed Cyrillic name or folder keeps literal matches between keystrokes", () => {
  const rows = [{name: "И\u0306ога.jpg"}, {path: "C:\\И\u0306ога\\Кадр.jpg"}, {name: "Йога.jpg"}];
  assert.deepEqual(filterRecentItems(rows, "и"), rows.slice(0, 2));
  assert.deepEqual(filterRecentItems(rows, "\u0306О"), rows.slice(0, 2));
  assert.deepEqual(filterRecentItems(rows, "и\u0306"), rows);
  assert.deepEqual(filterRecentItems(rows, "ЙО"), rows);
});
test("a corrupt profile ID cannot orphan a catalog or acknowledge pause under a replacement ID", async () => {
  const m = mock();
  const replacement = "ecae94f9-3a1c-4694-964b-daec9cdb39f1";
  const catalogs = new Map();
  m.api.runtime.sendNativeMessage = async (_, message) => {
    catalogs.set(message.profileId, message.files);
    return {ok: true, changed: true, revision: message.revision};
  };
  m.state.siteSince = +now - 1000;
  assert.equal((await createSync(m.api, () => id, () => now)()).ok, true);
  assert.equal(catalogs.get(id)[0].site, "private.example");
  const revision = m.state.revision;
  let generated = 0;
  const sync = createSync(m.api, () => { generated++; return replacement; }, () => now);
  m.state.enabled = false;
  m.state.profileId = [id];
  assert.equal((await sync()).ok, false);
  assert.equal(generated, 0);
  assert.deepEqual(m.state.profileId, [id]);
  assert.equal(m.state.revision, revision);
  assert.equal(m.state.syncPending, false);
  assert.deepEqual(m.state.recentPreview, []);
  assert.match(m.state.status, /Paused.*may remain.*profile ID/i);
  assert.doesNotMatch(m.state.status, /cleared|retry queued/i);
  assert.equal(catalogs.size, 1);
  assert.equal(catalogs.get(id).length, 1);
  m.state.profileId = id;
  assert.equal((await sync()).ok, true);
  assert.match(m.state.status, /cleared/);
  assert.deepEqual(catalogs.get(id), []);
  assert.equal(generated, 0);
});
test("only a fresh profile can mint an ID, including after a worker restart", async () => {
  for (const damaged of [{profileId: null}, {profileId: ""}, {profileId: "broken"}, {profileId: [id]},
    {profileId: {}}, {revision: +now}, {lastSync: now.toISOString()}]) {
    const m = mock();
    Object.assign(m.state, damaged);
    const sync = createSync(m.api, () => id, () => now);
    assert.equal((await sync()).ok, false);
    assert.equal(m.searchCalls(), 0);
    assert.equal(m.sent.length, 0);
    assert.match(m.state.status, /profile ID/i);
    assert.equal(m.state.syncPending, false);
    assert.deepEqual(m.state.profileId, damaged.profileId);
  }
});
test("corruption during a download search stops the pending native publish", async () => {
  const m = mock();
  m.api.downloads.search = async () => { m.state.profileId = [id]; return [file("D:/image.png")]; };
  assert.deepEqual(await createSync(m.api, () => id, () => now)(), {ok: false});
  assert.equal(m.sent.length, 0);
  assert.match(m.state.status, /profile ID/i);
});
test("a storage rejection without an Error still returns a recoverable acknowledgement", async () => {
  const m = mock(), sync = createSync(m.api, () => id, () => now);
  const get = m.api.storage.local.get;
  m.api.storage.local.get = async () => { throw null; };
  assert.deepEqual(await sync(), {ok: false});
  assert.equal(m.state.syncPending, true);
  assert.equal(m.state.syncFailures, 1);
  assert.equal(m.sent.length, 0);
  m.api.storage.local.get = get;
  assert.deepEqual(await sync(), {ok: true});
  assert.equal(m.state.syncPending, false);
});
test("completed-download snapshot is acknowledged and pause clears its own profile", async () => {
  const m = mock(), sync = createSync(m.api, () => id, () => now);
  await sync(); assert.equal(m.sent[0].message.files.length, 1); assert.match(m.state.status, /Connected/);
  m.state.enabled = false; await sync(); assert.equal(m.sent[1].message.files.length, 0);
  assert.equal(m.searchCalls(), 1); assert.equal(m.sent[1].message.revision, m.sent[0].message.revision + 1);
});
test("missing host reports disconnection and a later sync recovers without losing profile identity", async () => {
  const m = mock(), sync = createSync(m.api, () => id, () => now), send = m.api.runtime.sendNativeMessage;
  m.api.runtime.sendNativeMessage = async () => { throw new Error("missing host"); };
  assert.equal((await sync()).ok, false); assert.match(m.state.status, /Not connected/); assert.equal(m.state.lastSync, undefined);
  m.api.runtime.sendNativeMessage = send; assert.equal((await sync()).ok, true); assert.equal(m.state.profileId, id);
});
test("concurrent events serialize snapshots and keep the final revision", async () => {
  const m = mock(), sync = createSync(m.api, () => id, () => now);
  await Promise.all([sync(), sync(), sync()]);
  assert.ok(m.sent.length <= 2); assert.equal(new Set(m.sent.map(s => s.message.revision)).size, m.sent.length);
});
test("queued retry succeeding after a transient failure reports ok true", async () => {
  const m = mock(), sync = createSync(m.api, () => id, () => now), send = m.api.runtime.sendNativeMessage;
  let attempt = 0;
  m.api.runtime.sendNativeMessage = async (host, message) => {
    attempt++;
    if (attempt === 1) { void sync(); throw new Error("transient"); }
    return send(host, message);
  };
  const result = await sync();
  assert.equal(result.ok, true);
  assert.equal(attempt, 2);
});
test("MV3 has no page/History/cookie permissions and a stable allowlisted extension identity", async () => {
  const manifest = JSON.parse(await readFile(new URL("../../browser/chrome/manifest.json", import.meta.url)));
  assert.equal(manifest.manifest_version, 3); assert.equal(manifest.incognito, "not_allowed");
  assert.deepEqual(manifest.permissions.sort(), ["alarms", "downloads", "nativeMessaging", "storage"]);
  assert.equal(manifest.host_permissions, undefined); assert.equal(manifest.content_scripts, undefined);
  const hash = createHash("sha256").update(Buffer.from(manifest.key, "base64")).digest("hex").slice(0, 32);
  const extensionId = [...hash].map(c => String.fromCharCode(97 + parseInt(c, 16))).join("");
  assert.equal(extensionId, "iedbmkchlbjjabmopniipnffmdjdpmmn");
});


test("native version, display label and release rollover stay aligned", async () => {
  const manifest = JSON.parse(await readFile(new URL("../../browser/chrome/manifest.json", import.meta.url)));
  const props = await readFile(new URL("../../Directory.Build.props", import.meta.url), "utf8");
  const native = props.match(/<VersionPrefix>([^<]+)<\/VersionPrefix>/)[1];
  assert.match(native, /^[1-9][0-9]*\.[0-9]\.0$/);
  assert.equal(manifest.version, native);
  assert.equal(manifest.version_name, native.split(".").slice(0, 2).join(".") + " Preview");
});

test("companion preferences normalize explicit false/zero and respect maxItems limit", async () => {
  const normalized = normalizePrefs({enabled: false, maxItems: 25, syncIntervalMinutes: 0});
  assert.deepEqual(normalized, {enabled: false, maxItems: 25, syncIntervalMinutes: 0});
  assert.deepEqual(normalizePrefs({maxItems: 999, syncIntervalMinutes: 99}), DEFAULT_PREFS);
  const items = Array.from({length: 10}, (_, i) => file(`D:\\Downloads\\shot_${i}.png`, -i * 1000));
  const capped = snapshot(items, id, 1, now, 3);
  assert.equal(capped.files.length, 3);
  assert.equal(capped.files[0].path, "D:\\Downloads\\shot_0.png");
});

test("companion settings snapshot strips paths/profileId and rejects invalid payloads", () => {
  const snap = exportSettingsSnapshot({enabled: false, maxItems: 40, syncIntervalMinutes: 15}, "Saved");
  const text = JSON.stringify(snap);
  assert.equal(snap.format, "ClipDrop.ChromeCompanion");
  assert.equal(snap.version, 1);
  assert.equal(text.includes(id), false);
  assert.deepEqual(parseSettingsSnapshot(text), {enabled: false, maxItems: 40, syncIntervalMinutes: 15});
  assert.throws(() => parseSettingsSnapshot(JSON.stringify({...snap, version: 2})));
  assert.throws(() => parseSettingsSnapshot(JSON.stringify({...snap, settings: {...snap.settings, maxItems: 0}})));
  assert.throws(() => parseSettingsSnapshot(JSON.stringify({...snap, settings: {...snap.settings, syncIntervalMinutes: 7}})));
});

test("middleTruncateFileName preserves extension and distinguishes suffixes", () => {
  const a = middleTruncateFileName("D:\\Projects\\Mosaic_campaign_moodboard_references_v01.webp", 28);
  const b = middleTruncateFileName("D:\\Projects\\Mosaic_campaign_moodboard_references_v02.webp", 28);
  assert.ok(a.endsWith(".webp") && a.includes("…") && a.length <= 28);
  assert.notEqual(a, b);
});

test("Chrome popup uses strict R=G=B neutral monochrome and accessible controls", async () => {
  const css = await readFile(new URL("../../browser/chrome/popup.css", import.meta.url), "utf8");
  const html = await readFile(new URL("../../browser/chrome/popup.html", import.meta.url), "utf8");
  assert.ok(html.includes('role="switch"') && html.includes('role="radiogroup"'));
  assert.ok(html.includes('name="color-scheme" content="dark light"'));
  assert.ok(html.includes('id="recentFilter"') && html.includes('id="pasteDefault"') && html.includes('id="applyJsonDefault"'));
  assert.ok(css.includes("min-width: 320px") && css.includes("min-height: 24px"));
  assert.ok(css.includes("@media (forced-colors: active)"));
  assert.equal(html.includes("📥"), false);
  // Check every neutral surface/text/border variable uses equal R=G=B channels
  for (const match of css.matchAll(/--(?:canvas|surface|control|hover|selected|hairline|border|ink|muted|accent|on-accent):[^;]*;/g)) {
    for (const hex of match[0].matchAll(/#([0-9a-f]{6})/gi)) {
      const h = hex[1].toLowerCase();
      assert.equal(h.slice(0, 2), h.slice(2, 4), `Expected R=G in ${hex[0]}`);
      assert.equal(h.slice(2, 4), h.slice(4, 6), `Expected G=B in ${hex[0]}`);
    }
  }
});

test("recentPreview retains up to 25 items with download id and filterRecentItems/formatSettingsDiff work accurately", async () => {
  const many = Array.from({length: 30}, (_, i) => ({...file(`D:\\Shot_${i}.png`, -i * 1000), id: 100 + i}));
  const state = {};
  const api = {
    storage: {local: {get: async () => ({...state}), set: async v => Object.assign(state, v)}},
    downloads: {search: async () => many},
    runtime: {sendNativeMessage: async () => ({ok: true})},
    action: {setBadgeText: async () => {}, setBadgeBackgroundColor: async () => {}}
  };
  const sync = createSync(api, () => id, () => now);
  await sync();
  assert.equal(state.recentPreview.length, 25);
  assert.equal(state.recentPreview[0].id, 100);
  assert.equal(JSON.stringify(state.recentPreview).includes("private.example"), false);

  const filtered = filterRecentItems(state.recentPreview, "shot_2");
  assert.ok(filtered.some(x => x.path.includes("Shot_2.png")));
  assert.ok(filtered.every(x => x.path.toLowerCase().includes("shot_2")));
  assert.equal(filterRecentItems(state.recentPreview, "").length, 25);

  const diffs = formatSettingsDiff({enabled: true, maxItems: 200, syncIntervalMinutes: 5}, {enabled: false, maxItems: 25, syncIntervalMinutes: 0});
  assert.deepEqual(diffs, ["Share: On → Off", "Interval: 5m → Manual", "Max entries: 200 → 25"]);
});

test("popup.mjs handles numeric commits, invalid/empty drafts, extended rail, dblclick reset, filtering, and Paste & set default", async t => {
  class FakeElement {
    constructor(tag, id = "") {
      this.tagName = tag.toUpperCase();
      this.id = id;
      this.className = "";
      this.dataset = {};
      this.attributes = new Map();
      this.listeners = new Map();
      this.children = [];
      this.scrollTop = 0;
      this.value = "";
      this.checked = false;
      this.disabled = false;
      this.hidden = false;
      this.tabIndex = 0;
      this.title = "";
      this._textContent = "";
    }
    get textContent() { return this._textContent; }
    set textContent(v) {
      this._textContent = String(v ?? "");
      if (v === "") { this.children = []; this.scrollTop = 0; }
    }
    setAttribute(k, v) { this.attributes.set(k, String(v)); }
    getAttribute(k) { return this.attributes.get(k) ?? null; }
    removeAttribute(k) { this.attributes.delete(k); }
    addEventListener(type, fn) {
      if (!this.listeners.has(type)) this.listeners.set(type, []);
      this.listeners.get(type).push(fn);
    }
    append(...nodes) { this.children.push(...nodes); }
    getBoundingClientRect() {
      const top = this === list ? 0 : list.children.indexOf(this) * 35 - list.scrollTop;
      return {top, bottom: top + 34};
    }
    focus() { fakeDoc.activeElement = this; }
    select() {}
    click() { return this.dispatch("click"); }
    querySelectorAll(sel) {
      if (sel === ".recent-item") return this.children.filter(c => c.className === "recent-item");
      return [];
    }
    querySelector(sel) { return this.querySelectorAll(sel)[0] ?? null; }
    async dispatch(type, extra = {}) {
      const event = {type, target: this, preventDefault() {}, stopPropagation() {}, ...extra};
      for (const fn of this.listeners.get(type) ?? []) await fn(event);
    }
  }

  class FakeInput extends FakeElement {}
  class FakeTextArea extends FakeElement {}

  const ids = [
    "enabled", "status", "stateBadge", "stateLabel", "sync", "recentFilterWrap", "recentFilter",
    "clearFilter", "recentList", "recentCount", "recentEmpty", "saveState", "resetCadence",
    "maxItemsHint", "maxItemsRow", "maxItemsSlider", "maxItemsWrap", "maxItemsInput", "resetMaxItems",
    "prefsDetails", "importPrefs", "jsonReview", "copyPrefs", "pastePrefs", "pasteDefault", "saveDefault", "restoreDefault",
    "jsonBoxWrap", "jsonBox", "applyJsonDefault", "applyJson", "closeJson", "prefsFeedback"
  ];
  const byId = new Map(ids.map(k => {
    const isInput = k.includes("Input") || k.includes("Filter") || k.includes("Slider") || k === "enabled";
    const el = k === "jsonBox" ? new FakeTextArea("textarea", k) : isInput ? new FakeInput("input", k) : new FakeElement("div", k);
    return [k, el];
  }));
  const section = {style: {}, getBoundingClientRect: () => ({height: 254})};
  const list = byId.get("recentList");
  list.closest = selector => selector === ".recent-section" ? section : null;
  let storageChanged;
  const cadenceBtns = [1, 5, 15, 0].map(interval => {
    const b = new FakeElement("button");
    b.className = "seg-btn";
    b.dataset.interval = String(interval);
    return b;
  });
  const docListeners = new Map();
  const fakeDoc = {
    activeElement: null,
    querySelector(sel) { return sel.startsWith("#") ? byId.get(sel.slice(1)) ?? null : null; },
    querySelectorAll(sel) { return sel === "#cadenceGroup .seg-btn" ? cadenceBtns : []; },
    createElement(tag) { return new FakeElement(tag); },
    addEventListener(type, fn) {
      if (!docListeners.has(type)) docListeners.set(type, []);
      docListeners.get(type).push(fn);
    }
  };

  const storageData = {
    enabled: true,
    maxItems: 200,
    syncIntervalMinutes: 5,
    status: "Connected · 2 files synced",
    syncedCount: 2,
    recentPreview: [
      {id: 1, name: "alpha_sheet.webp", path: "D:\\Art\\alpha_sheet.webp", completedUtc: now.toISOString()},
      {id: 2, name: "beta_archive.zip", path: "D:\\Work\\beta_archive.zip", completedUtc: now.toISOString()}
    ]
  };
  let clipboardText = "";
  let clipboardFail = false;
  const shownIds = [];
  const prevGlobals = {
    document: globalThis.document,
    chrome: globalThis.chrome,
    navigator: globalThis.navigator,
    HTMLInputElement: globalThis.HTMLInputElement,
    HTMLTextAreaElement: globalThis.HTMLTextAreaElement
  };
  globalThis.HTMLInputElement = FakeInput;
  globalThis.HTMLTextAreaElement = FakeTextArea;
  globalThis.document = fakeDoc;
  Object.defineProperty(globalThis, "navigator", {
    configurable: true,
    value: {
      clipboard: {
        readText: async () => clipboardText,
        writeText: async t => {
          if (clipboardFail) throw new Error("clipboard blocked");
          clipboardText = t;
        }
      }
    }
  });
  globalThis.chrome = {
    downloads: {show: id => shownIds.push(id)},
    storage: {
      local: {
        get: async keys => {
          if (Array.isArray(keys)) return Object.fromEntries(keys.filter(k => k in storageData).map(k => [k, storageData[k]]));
          return {...storageData};
        },
        set: async patch => Object.assign(storageData, patch)
      },
      onChanged: {addListener: listener => { storageChanged = listener; }}
    },
    runtime: {sendMessage: async () => ({ok: true})}
  };

  try {
    await import(`../../browser/chrome/popup.mjs?domtest=${Date.now()}`);
    await new Promise(r => setTimeout(r, 20));

    // 1. Valid numeric input + blur persists to storage (fixes Wave 1 mutation bug)
    const maxInput = byId.get("maxItemsInput");
    maxInput.focus();
    maxInput.value = "50";
    fakeDoc.activeElement = null;
    await maxInput.dispatch("blur");
    await new Promise(r => setTimeout(r, 10));
    assert.equal(storageData.maxItems, 50);

    // 2. Empty/invalid input flags aria-invalid and preserves 50
    maxInput.focus();
    maxInput.value = "";
    fakeDoc.activeElement = null;
    await maxInput.dispatch("blur");
    assert.equal(maxInput.getAttribute("aria-invalid"), "true");
    assert.equal(storageData.maxItems, 50);

    // 3. Extended value (<10) marks extended rail cleanly
    maxInput.focus();
    maxInput.value = "4";
    await maxInput.dispatch("keydown", {key: "Enter"});
    await new Promise(r => setTimeout(r, 10));
    assert.equal(storageData.maxItems, 4);
    assert.equal(byId.get("maxItemsRow").dataset.extended, "true");

    // 4. Double-click slider resets back to 200 and clears extended state
    await byId.get("maxItemsSlider").dispatch("dblclick");
    await new Promise(r => setTimeout(r, 10));
    assert.equal(storageData.maxItems, 200);
    assert.equal(byId.get("maxItemsRow").dataset.extended, "false");

    // 5. Recent filter narrows rendered items and Escape clears filter
    const filterInput = byId.get("recentFilter");
    filterInput.value = "alpha";
    await filterInput.dispatch("input");
    assert.equal(byId.get("recentList").children.length, 1);
    assert.equal(byId.get("recentCount").textContent, "1 / 2");
    await filterInput.dispatch("keydown", {key: "Escape"});
    assert.equal(filterInput.value, "");
    assert.equal(byId.get("recentList").children.length, 2);

    // 6. Paste & set default applies snapshot, promotes defaultPrefs, and outputs diff
    clipboardText = JSON.stringify(exportSettingsSnapshot({enabled: false, maxItems: 35, syncIntervalMinutes: 1}, "Saved"));
    await byId.get("pasteDefault").dispatch("click");
    await new Promise(r => setTimeout(r, 10));
    assert.equal(storageData.enabled, false);
    assert.equal(storageData.maxItems, 35);
    assert.equal(storageData.syncIntervalMinutes, 1);
    assert.deepEqual(storageData.defaultPrefs, {enabled: false, maxItems: 35, syncIntervalMinutes: 1});
    assert.match(byId.get("prefsFeedback").textContent, /Share: On → Off/);

    // 7. Paste snapshot clears stale aria-invalid from maxItemsInput
    maxInput.focus();
    maxInput.value = "0";
    fakeDoc.activeElement = null;
    await maxInput.dispatch("blur");
    assert.equal(maxInput.getAttribute("aria-invalid"), "true");
    clipboardText = JSON.stringify(exportSettingsSnapshot({enabled: true, maxItems: 120, syncIntervalMinutes: 5}, "Saved"));
    await byId.get("pastePrefs").dispatch("click");
    await new Promise(r => setTimeout(r, 10));
    assert.equal(maxInput.getAttribute("aria-invalid"), null);
    assert.equal(storageData.maxItems, 120);

    // 8. Opening JSON editor via pasteDefault returns focus to pasteDefault on Escape
    clipboardText = "";
    await byId.get("pasteDefault").dispatch("click");
    assert.equal(byId.get("jsonBoxWrap").hidden, false);
    await byId.get("jsonBox").dispatch("keydown", {key: "Escape"});
    assert.equal(byId.get("jsonBoxWrap").hidden, true);
    assert.equal(fakeDoc.activeElement, byId.get("pasteDefault"));

    // 9. Layout-independent Russian keyboard layout shortcuts (/ and Ctrl+F) + Home/End/Ctrl+C on rows
    const dispatchDocKey = async extra => {
      const ev = {target: fakeDoc.activeElement, preventDefault() {}, stopPropagation() {}, ...extra};
      for (const fn of docListeners.get("keydown") ?? []) await fn(ev);
    };
    fakeDoc.activeElement = byId.get("sync");
    await dispatchDocKey({key: ".", code: "Slash", shiftKey: false, ctrlKey: false, altKey: false, metaKey: false});
    assert.equal(fakeDoc.activeElement, filterInput);

    fakeDoc.activeElement = byId.get("sync");
    await dispatchDocKey({key: "а", code: "KeyF", ctrlKey: true, altKey: false, metaKey: false});
    assert.equal(fakeDoc.activeElement, filterInput);

    const renderedRows = byId.get("recentList").querySelectorAll(".recent-item");
    renderedRows[0].focus();
    await renderedRows[0].dispatch("keydown", {key: "End"});
    assert.equal(fakeDoc.activeElement, renderedRows[1]);
    await renderedRows[1].dispatch("keydown", {key: "Home"});
    assert.equal(fakeDoc.activeElement, renderedRows[0]);
    clipboardText = "";
    await renderedRows[0].dispatch("keydown", {key: "с", code: "KeyC", ctrlKey: true, altKey: false, metaKey: false});
    assert.equal(clipboardText, "D:\\Art\\alpha_sheet.webp");

    // 10. Child action buttons inside recent rows receive Enter without row hijack; contentEditable suppresses /
    clipboardText = "";
    const rowShowBtn = renderedRows[0].children[2]?.children?.[0];
    assert.ok(rowShowBtn && rowShowBtn.tagName === "BUTTON");
    await renderedRows[0].dispatch("keydown", {key: "Enter", target: rowShowBtn});
    assert.equal(clipboardText, "");

    // 11. Shift+Enter invokes chrome.downloads.show, ArrowDown/ArrowUp moves between filter and rows, and Ctrl+Shift+C copies path
    await renderedRows[0].dispatch("keydown", {key: "Enter", shiftKey: true});
    assert.deepEqual(shownIds, [1]);
    filterInput.focus();
    await filterInput.dispatch("keydown", {key: "ArrowDown"});
    assert.equal(fakeDoc.activeElement, renderedRows[0]);
    await renderedRows[0].dispatch("keydown", {key: "ArrowUp"});
    assert.equal(fakeDoc.activeElement, filterInput);
    clipboardText = "";
    await renderedRows[0].dispatch("keydown", {key: "C", code: "KeyC", ctrlKey: true, shiftKey: true, altKey: false, metaKey: false});
    assert.equal(clipboardText, "D:\\Art\\alpha_sheet.webp");

    // 12. Copy settings clipboard fallback opens JSON box and Escape restores focus to copyPrefs
    clipboardFail = true;
    await byId.get("copyPrefs").dispatch("click");
    assert.equal(byId.get("jsonBoxWrap").hidden, false);
    assert.equal(fakeDoc.activeElement, byId.get("jsonBox"));
    await byId.get("jsonBox").dispatch("keydown", {key: "Escape"});
    assert.equal(byId.get("jsonBoxWrap").hidden, true);
    assert.equal(fakeDoc.activeElement, byId.get("copyPrefs"));
    clipboardFail = false;

    // Import is a review step, and physical shortcuts leave AltGr and editor input alone.
    byId.get("sync").focus();
    await dispatchDocKey({key: "М", code: "KeyV", ctrlKey: true, shiftKey: true, altKey: true});
    assert.equal(byId.get("jsonBoxWrap").hidden, true);
    await dispatchDocKey({key: "М", code: "KeyV", ctrlKey: true, shiftKey: true});
    assert.equal(byId.get("prefsDetails").open, true);
    assert.equal(fakeDoc.activeElement, byId.get("jsonBox"));
    byId.get("jsonBox").value = JSON.stringify(exportSettingsSnapshot({...DEFAULT_PREFS, maxItems: 7}));
    await byId.get("jsonBox").dispatch("input");
    assert.match(byId.get("jsonReview").textContent, /120 → 7/);
    assert.equal(storageData.maxItems, 120);
    clipboardText = "untouched";
    await dispatchDocKey({key: "С", code: "KeyC", ctrlKey: true, shiftKey: true});
    assert.equal(clipboardText, "untouched");
    await byId.get("applyJson").dispatch("click");
    assert.equal(storageData.maxItems, 7);
    assert.equal(fakeDoc.activeElement, byId.get("importPrefs"));
    await dispatchDocKey({key: "С", code: "KeyC", ctrlKey: true, shiftKey: true});
    assert.equal(parseSettingsSnapshot(clipboardText).maxItems, 7);
    assert.equal(clipboardText.includes("alpha_sheet"), false);
    clipboardText = "private clipboard text";
    await byId.get("pastePrefs").dispatch("click");
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(byId.get("jsonBox").value, "");
    assert.doesNotMatch(byId.get("prefsFeedback").textContent, /private clipboard/);
    await byId.get("closeJson").dispatch("click");

    const editable = new FakeElement("div");
    editable.isContentEditable = true;
    fakeDoc.activeElement = editable;
    await dispatchDocKey({key: "/", code: "Slash", shiftKey: false, ctrlKey: false, altKey: false, metaKey: false});
    assert.equal(fakeDoc.activeElement, editable);
    await t.test("held shortcuts, IME processing and modified arrows do not re-run actions", async () => {
      const sync = byId.get("sync");
      sync.focus();
      for (const flags of [{repeat: true}, {keyCode: 229}, {isComposing: true}]) {
        await dispatchDocKey({key: "а", code: "KeyF", ctrlKey: true, ...flags});
        assert.equal(fakeDoc.activeElement, sync);
      }
      const interval = storageData.syncIntervalMinutes;
      for (const flags of [{repeat: true}, {keyCode: 229}, {ctrlKey: true}])
        await cadenceBtns[1].dispatch("keydown", {key: "ArrowRight", ...flags});
      await new Promise(resolve => setImmediate(resolve));
      assert.equal(storageData.syncIntervalMinutes, interval);
      assert.equal(fakeDoc.activeElement, sync);
      const row = list.children[0];
      let blocked = false;
      await row.dispatch("keydown", {key: "Enter", target: row.children[2].children[0],
        repeat: true, preventDefault() { blocked = true; }});
      assert.equal(blocked, true);
      await byId.get("importPrefs").dispatch("click");
      await byId.get("jsonBox").dispatch("keydown", {key: "Escape", repeat: true});
      assert.equal(byId.get("jsonBoxWrap").hidden, false);
      await byId.get("closeJson").dispatch("click");
    });
    await t.test("filtering to zero keeps the popup height and a background prepend preserves the reading position", async () => {
      filterInput.focus();
      filterInput.value = "missing";
      await filterInput.dispatch("input");
      assert.equal(list.children.length, 0);
      assert.equal(section.style.minHeight, "254px");
      await filterInput.dispatch("keydown", {key: "Escape", repeat: true});
      assert.equal(filterInput.value, "missing");
      await filterInput.dispatch("keydown", {key: "Escape"});
      assert.equal(section.style.minHeight, "");
      list.scrollTop = 35;
      const original = list.children[1].title;
      storageData.recentPreview.unshift({id: 3, name: "файл.zip", path: "D:\\файл.zip"});
      storageChanged({recentPreview: {}}, "local");
      await new Promise(resolve => setImmediate(resolve));
      assert.equal(list.children[2].title, original);
      assert.equal(list.scrollTop, 70);
      assert.equal(fakeDoc.activeElement, filterInput);
    });
    await t.test("a background clear releases the filter height even when the query did not change", async () => {
      const items = storageData.recentPreview;
      filterInput.focus();
      filterInput.value = "missing";
      await filterInput.dispatch("input");
      assert.equal(section.style.minHeight, "254px");
      storageData.recentPreview = [];
      storageChanged({recentPreview: {}}, "local");
      await new Promise(resolve => setImmediate(resolve));
      assert.equal(section.style.minHeight, "");
      assert.equal(byId.get("recentFilterWrap").hidden, true);
      assert.equal(fakeDoc.activeElement, byId.get("enabled"));
      storageData.recentPreview = items;
      filterInput.value = "";
      storageChanged({recentPreview: {}}, "local");
      await new Promise(resolve => setImmediate(resolve));
      assert.equal(list.children.length, items.length);
    });
    await t.test("a slow Apply cannot erase the next draft or steal its focus", async () => {
      const editor = byId.get("jsonBox"), local = chrome.storage.local;
      const set = local.set;
      let finish;
      const gate = new Promise(resolve => { finish = resolve; });
      local.set = async patch => { await gate; return set(patch); };
      await byId.get("importPrefs").dispatch("click");
      editor.value = JSON.stringify(exportSettingsSnapshot({...DEFAULT_PREFS, maxItems: 8}));
      await editor.dispatch("input");
      const applying = byId.get("applyJson").dispatch("click");
      await new Promise(resolve => setImmediate(resolve));
      editor.focus();
      editor.value = "next draft";
      await editor.dispatch("input");
      finish();
      await applying;
      local.set = set;
      assert.equal(storageData.maxItems, 8);
      assert.equal(byId.get("jsonBoxWrap").hidden, false);
      assert.equal(editor.value, "next draft");
      assert.equal(fakeDoc.activeElement, editor);
      await byId.get("closeJson").dispatch("click");
    });
    await t.test("missing worker reply and damaged optional status do not break a later sync", async () => {
      const sync = byId.get("sync");
      Object.assign(storageData, {status: {}, syncNotice: {}, syncFailures: 1});
      chrome.runtime.sendMessage = async () => undefined;
      await sync.dispatch("click");
      await new Promise(resolve => setImmediate(resolve));
      assert.equal(sync.getAttribute("aria-busy"), null);
      assert.match(byId.get("status").textContent, /Connect Chrome/);
      chrome.runtime.sendMessage = async () => ({ok: true});
      Object.assign(storageData, {status: "Connected · 3 files synced", syncFailures: 0});
      await sync.dispatch("click");
      await new Promise(resolve => setImmediate(resolve));
      assert.match(byId.get("status").textContent, /up to date/);
    });
  } finally {
    globalThis.document = prevGlobals.document;
    globalThis.chrome = prevGlobals.chrome;
    if (prevGlobals.navigator !== undefined) Object.defineProperty(globalThis, "navigator", {configurable: true, value: prevGlobals.navigator});
    globalThis.HTMLInputElement = prevGlobals.HTMLInputElement;
    globalThis.HTMLTextAreaElement = prevGlobals.HTMLTextAreaElement;
  }
});

test("Windows path policy handles Unicode and rejects aliases, hidden downloads and streams", () => {
  for (const path of ["C:/a/../b", "C:/a/./b", "C://a", "C:/a /b", "C:/a./b", "D:/a:stream",
    "//host/file", "D:relative", "C:/a\u0000", "C:/a\u0085", "C:/NUL .txt", "C:/conin$/a",
    "C:/com¹.txt", "C:/Lpt3/report", "C:/a.crdownload", "C:/.secret", "C:/bad\uD800", "A:/bad|path",
    "C:/bad?", "C:/trailing.", "C:/" + "a".repeat(4094)]) assert.equal(localPath(path), null, path);
  for (let i = 0; i < 1024; i++) {
    const name = "Портрет " + i + " 👨‍👩‍👧‍👦.tiff";
    assert.equal(localPath("D:/Эскизы/" + name), "D:\\Эскизы\\" + name);
    assert.equal(localPath("D:/Эскизы/" + name + ":hidden"), null);
  }
});

test("middle elision preserves whole graphemes, extensions and very small limits", () => {
  const name = "👩‍🎨".repeat(24) + ".psd";
  assert.equal(middleTruncateFileName(name, 0), "");
  assert.equal(middleTruncateFileName(name, 1), "…");
  const result = middleTruncateFileName(name, 10);
  assert.match(result, /^(👩‍🎨)+…(👩‍🎨)+\.psd$/u);
  assert.equal([...new Intl.Segmenter().segment(result)].length, 10);
});

test("snapshot import validates scope, primitive types, bounds, BOM and unknown preferences", () => {
  const base = exportSettingsSnapshot({...DEFAULT_PREFS, enabled: false, syncIntervalMinutes: 0});
  assert.deepEqual(parseSettingsSnapshot("\ufeff" + JSON.stringify(base)), base.settings);
  for (const invalid of [{enabled: 0}, {maxItems: "20"}, {maxItems: 2.5}, {syncIntervalMinutes: null},
    {syncIntervalMinutes: "5"}, {maxItems: 201}, {profileId: id}]) {
    assert.throws(() => parseSettingsSnapshot({...base, settings: {...base.settings, ...invalid}}));
  }
  assert.throws(() => parseSettingsSnapshot({...base, scope: "Desktop"}));
  assert.throws(() => parseSettingsSnapshot(" ".repeat(16384) + JSON.stringify(base)));
});

test("only the newest eligible duplicate supplies Show in folder, even with mixed separators", async () => {
  const m = mock();
  m.api.downloads.search = async () => [
    {...file("D:/Эскизы/a.psd", -100), id: 8},
    {...file("d:\\эскизы\\a.psd", -200), id: 2},
    {...file("d:\\Эскизы\\a.PSD"), id: 3, danger: "content"},
    {...file("d:\\Эскизы\\a.PSD"), id: 4, incognito: true},
    {...file("D:/future", 300001), id: 5}
  ];
  await createSync(m.api, () => id, () => now)();
  assert.equal(m.state.recentPreview.length, 1);
  assert.equal(m.state.recentPreview[0].id, 8);
  assert.equal(m.sent[0].message.files[0].path, "D:\\Эскизы\\a.psd");
  assert.deepEqual(Object.keys(m.sent[0].message.files[0]).sort(), ["completedUtc", "path"]);
});

test("pausing during a search prevents any stale native publish", async () => {
  const m = mock();
  m.api.downloads.search = async () => { m.state.enabled = false; return [file("D:/stale.txt")]; };
  const result = await createSync(m.api, () => id, () => now)();
  assert.equal(result.ok, true);
  assert.deepEqual(m.sent.map(entry => entry.message.files), [[]]);
  assert.deepEqual(m.state.recentPreview, []);
});

test("pausing during native delivery clears the desktop without republishing the old local preview", async () => {
  const m = mock(), send = m.api.runtime.sendNativeMessage, set = m.api.storage.local.set;
  const previews = [];
  m.api.runtime.sendNativeMessage = async (...args) => { m.state.enabled = false; return send(...args); };
  m.api.storage.local.set = async patch => { if (patch.recentPreview) previews.push(patch.recentPreview); return set(patch); };
  await createSync(m.api, () => id, () => now)();
  assert.deepEqual(m.sent.map(entry => entry.message.files.length), [1, 0]);
  assert.equal(m.sent[1].message.revision, m.sent[0].message.revision + 1);
  assert.ok(previews.length && previews.every(items => items.length === 0));
  assert.match(m.state.status, /cleared/);
});

test("an unavailable host during pause clears the popup and explains the pending desktop list", async () => {
  const m = mock();
  Object.assign(m.state, {enabled: false, recentPreview: [{path: "C:\\old"}], syncedCount: 1});
  m.api.runtime.sendNativeMessage = async () => { throw new Error("offline"); };
  assert.equal((await createSync(m.api, () => id, () => now)()).ok, false);
  assert.deepEqual(m.state.recentPreview, []);
  assert.equal(m.state.syncedCount, 0);
  assert.match(m.state.status, /may remain/);
});

test("a reduced cap during search restarts with only the new maximum", async () => {
  const m = mock();
  m.api.downloads.search = async () => { m.state.maxItems = 1; return [file("C:/x"), file("C:/y", -1000)]; };
  await createSync(m.api, () => id, () => now)();
  assert.deepEqual(m.sent.map(entry => entry.message.files.length), [1]);
});

test("failed storage admission prevents sending and a stale host acknowledgement cannot claim success", async () => {
  const m = mock(), set = m.api.storage.local.set;
  const sync = createSync(m.api, () => id, () => now);
  m.api.storage.local.set = async () => false;
  assert.equal((await sync()).ok, false);
  assert.equal(m.sent.length, 0);
  m.api.storage.local.set = set;
  m.api.runtime.sendNativeMessage = async () => ({ok: true, changed: false});
  assert.equal((await sync()).ok, false);
  assert.equal(m.state.lastSync, undefined);
});

test("badge API errors never turn an acknowledged write into a failed sync", async () => {
  const m = mock();
  m.api.action.setBadgeText = async () => { throw new Error("badge"); };
  assert.equal((await createSync(m.api, () => id, () => now)()).ok, true);
  assert.equal(m.sent.length, 1);
});

test("event bursts use at most two strictly ordered calls, even with a stalled native response", async () => {
  const m = mock(), send = m.api.runtime.sendNativeMessage;
  let wake, ready;
  const start = new Promise(resolve => { ready = resolve; });
  const slow = new Promise(resolve => { wake = resolve; });
  m.api.runtime.sendNativeMessage = async (...args) => { ready(); await slow; return send(...args); };
  const sync = createSync(m.api, () => id, () => now);
  const job = sync();
  await start;
  const jobs = Array.from({length: 300}, () => sync());
  assert.ok(jobs.every(task => task === job));
  wake();
  assert.equal((await job).ok, true);
  assert.equal(m.sent.length, 2);
  assert.ok(m.sent[0].message.revision < m.sent[1].message.revision);
});

test("worker restricts callers, honors pause and handles alarm API failures independently", async () => {
  const old = globalThis.chrome;
  const m = mock(), events = {}, schedules = [];
  const on = key => ({addListener: handler => { events[key] = handler; }});
  const runtime = Object.assign(m.api.runtime, {id: "local", getURL: name => "chrome-extension://local/" + name,
    onStartup: on("startup"), onInstalled: on("install"), onMessage: on("message")});
  m.state.profileId = id;
  m.api.storage.onChanged = on("storage");
  Object.assign(m.api.downloads, {onChanged: on("download"), onErased: on("erase")});
  m.api.alarms = {onAlarm: on("alarm"), clear: async name => schedules.push(["clear", name]),
    create: async (name, spec) => schedules.push([name, spec.periodInMinutes])};
  globalThis.chrome = m.api;
  const sender = {id: runtime.id, url: runtime.getURL("popup.html")};
  const command = type => new Promise(resolve => {
    assert.equal(events.message({type}, sender, resolve), true);
  });
  try {
    await import("../../browser/chrome/worker.mjs?worker-test");
    assert.equal(events.message({type: "sync"}, {...sender, url: "https://example.invalid/"}, assert.fail), false);
    assert.equal(events.message({type: "sync"}, {...sender, id: "other"}, assert.fail), false);
    assert.equal(events.message({type: "arbitrary"}, sender, assert.fail), false);
    Object.assign(m.state, {enabled: false, syncIntervalMinutes: 5});
    assert.deepEqual(await command("reconfigure"), {ok: true, alarmOk: true});
    assert.deepEqual(schedules, [["clear", "reconcile"]]);
    events.erase(); events.download({filename: {}}); events.alarm({name: "other"});
    events.storage({enabled: {}}, "sync");
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(m.sent.length, 1);
    assert.equal(m.searchCalls(), 0);
    Object.assign(m.state, {enabled: true, syncIntervalMinutes: 15});
    events.storage({enabled: {}}, "local");
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(schedules.at(-1), ["reconcile", 15]);
    assert.equal(m.searchCalls(), 1);
    m.api.alarms.create = async () => { throw new Error("schedule failed"); };
    assert.deepEqual(await command("reconfigure"), {ok: true, alarmOk: false});
    assert.equal(m.searchCalls(), 2);
  } finally { globalThis.chrome = old; }
});

test("recent view distinguishes the local 25 from the entire catalog", () => {
  const recentPreview = Array.from({length: 30}, (_, i) => ({path: "C:/Работа/Shot-" + i + ".mov"}));
  const state = {syncedCount: 117, recentPreview};
  const all = recentView(state);
  assert.equal(all.count, "Latest 25 of 117");
  assert.deepEqual(all.items, recentPreview.slice(0, 25));
  assert.equal(recentView(state, "  РАБОТА/shot-24 ").count, "1 / 25 recent");
  assert.equal(recentView(state, "shot-29").count, "0 / 25 recent");
  assert.equal(recentPreview.length, 30);
});

test("pause hides stale paths and counts even before host acknowledgement", () => {
  const stale = {enabled: false, syncedCount: 22, recentPreview: [{path:"D:/Plans/May.pdf"}]};
  assert.deepEqual(recentView(stale, "Plans"), {paused: true, items: [], filtered: [], count: ""});
  assert.equal(recentView({...stale, enabled: true}).count, "Latest 1 of 22");
});

test("partial or corrupt profile entries cannot shadow valid preview paths", () => {
  const item = {path: "D:/Кадр.webp"};
  const recentPreview = [null, {}, false, {path: 27}, {path: ""}, item];
  for (const syncedCount of [0, "35", -1, null, 2.5, Infinity]) {
    const view = recentView({syncedCount, recentPreview}, null);
    assert.deepEqual(view.filtered, [item]);
    assert.equal(view.count, "1 total");
  }
  assert.equal(recentView().count, "");
  assert.equal(recentView({recentPreview: "abc"}).count, "");
});

test("clearing a filter restores order, including case-folded folder and extension matches", () => {
  const recentPreview = [{path:"D:/A/One.JPG"}, {path:"D:/B/One.jpg"}, {path:"D:/A/Two.PSD"}];
  const state = {recentPreview, syncedCount: 3};
  assert.deepEqual(recentView(state, ".jpg").filtered, recentPreview.slice(0, 2));
  assert.equal(recentView(state, "/a/").count, "2 / 3");
  assert.deepEqual(recentView(state, "  ").filtered, recentPreview);
});

function queuedMock() {
  const m = mock();
  const alarms = new Map(), delays = [];
  m.api.alarms = {
    create: async (name, value) => alarms.set(name, value),
    clear: async name => alarms.delete(name),
    get: async name => alarms.get(name)
  };
  const makeSync = (overrides = {}) => createSync(m.api, () => id, () => now,
    {sleep: async ms => { delays.push(ms); }, ...overrides});
  return {...m, alarms, delays, makeSync};
}

test("busy native host and 199 concurrent image completions deliver all 200 files exactly once in the final catalog", async () => {
  const m = queuedMock(), sync = m.makeSync();
  const items = [file("D:/Кадры/0.webp")];
  const attempts = [], delivered = [];
  m.api.downloads.search = async () => items.slice();
  let active = 0, peak = 0;
  m.api.runtime.sendNativeMessage = async (host, message) => {
    attempts.push(structuredClone(message));
    peak = Math.max(peak, ++active);
    try {
      assert.equal(m.state.syncPending, true);
      assert.ok(m.alarms.has("retryDownloads"));
      if (attempts.length === 1) {
        for (let i = 1; i < 200; i++) {
          items.push(file("D:/Кадры/" + i + ".webp", -i));
          void sync();
        }
      }
      if (attempts.length < 4) return {ok:false, code:"busy", retryable:true};
      delivered.push(message);
      return {ok:true, changed:true, revision:message.revision};
    } finally { active--; }
  };
  assert.deepEqual(await sync(), {ok:true});
  assert.equal(peak, 1);
  assert.equal(delivered.length, 1);
  assert.deepEqual(delivered[0].files.map(item => item.path), items.map(item => localPath(item.filename)));
  assert.equal(m.state.syncedCount, 200);
  assert.match(m.state.syncNotice, /list limit/);
  assert.equal(m.state.syncPending, false);
  assert.equal(m.alarms.size, 0);
  assert.ok(attempts[0].revision < attempts[1].revision);
  assert.deepEqual(attempts[1], attempts[3]);
  assert.deepEqual(m.delays, [125, 125, 500]);
});

test("lost ACK retries identical bytes and accepts a verified duplicate only", async () => {
  const m = queuedMock(), sent = [];
  m.api.runtime.sendNativeMessage = async (host, message) => {
    sent.push(JSON.stringify(message));
    if (sent.length === 1) throw new Error("pipe closed");
    return {ok:true, changed:false, duplicate:true, revision:message.revision};
  };
  assert.equal((await m.makeSync()()).ok, true);
  assert.equal(sent.length, 2);
  assert.equal(sent[0], sent[1]);
  for (const invalid of [{changed:false, duplicate:true}, {changed:true, revision:1},
                         {changed:false, duplicate:true, revision:1}, {changed:"yes"}]) {
    const bad = queuedMock();
    bad.api.runtime.sendNativeMessage = async () => ({ok:true, ...invalid});
    assert.equal((await bad.makeSync()()).ok, false);
    assert.equal(bad.state.lastSync, undefined);
    assert.match(bad.state.status, /verify/);
  }
});

test("a stale host head rebases the next revision, never reporting a stale success", async () => {
  const m = queuedMock(), revisions = [];
  const head = +now + 9999;
  m.api.runtime.sendNativeMessage = async (host, message) => {
    revisions.push(message.revision);
    if (revisions.length === 1) return {ok:true, changed:false, duplicate:false, revision:head};
    return {ok:true, changed:true, revision:message.revision};
  };
  assert.equal((await m.makeSync()()).ok, true);
  assert.deepEqual(revisions, [+now, head + 1]);
  assert.equal(m.searchCalls(), 2);
  assert.equal(m.state.revision, head + 1);
});

test("worker replacement retries a durable intent in manual mode using fresh files and current permissions", async () => {
  const m = queuedMock(), send = m.api.runtime.sendNativeMessage;
  Object.assign(m.state, {syncIntervalMinutes:0, siteSince:+now - 1000});
  m.api.runtime.sendNativeMessage = async () => ({ok:false, code:"busy", retryable:true});
  assert.equal((await m.makeSync()()).ok, false);
  assert.equal(m.state.syncPending, true);
  assert.match(m.state.status, /busy.*queued/);
  assert.deepEqual(m.alarms.get("retryDownloads"), {delayInMinutes:0.5});
  assert.doesNotMatch(JSON.stringify(m.state), /private\.example|тест\.png/);
  m.state.siteSince = 0;
  m.api.downloads.search = async () => [file("D:/fresh.png")];
  m.api.runtime.sendNativeMessage = send;
  assert.equal((await m.makeSync()()).ok, true);
  assert.equal(m.state.syncPending, false);
  assert.deepEqual(m.sent[0].message.files, [{path:"D:\\fresh.png", completedUtc:now.toISOString()}]);
  assert.equal(m.alarms.size, 0);
});

test("retry alarm wakes a replacement worker after an offline pause without exposing the old profile", async () => {
  const old = globalThis.chrome;
  const m = queuedMock(), events = {};
  const on = key => ({addListener: handler => { events[key] = handler; }});
  Object.assign(m.state, {enabled:false, syncIntervalMinutes:0, profileId:id, revision:+now,
    recentPreview:[{path:"D:/old.png"}], syncPending:true, syncFailures:2});
  m.alarms.set("retryDownloads", {delayInMinutes:1});
  Object.assign(m.api.runtime, {onStartup:on("startup"), onInstalled:on("install"), onMessage:on("message")});
  m.api.storage.onChanged = on("storage");
  Object.assign(m.api.downloads, {onChanged:on("download"), onErased:on("erase")});
  m.api.alarms.onAlarm = on("alarm");
  globalThis.chrome = m.api;
  try {
    await import("../../browser/chrome/worker.mjs?alarm-test");
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(m.sent.length, 0);
    events.alarm({name:"retryDownloads"});
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(m.sent.length, 1);
    assert.deepEqual(m.sent[0].message.files, []);
    assert.deepEqual(m.state.recentPreview, []);
    assert.equal(m.searchCalls(), 0);
    assert.equal(m.state.syncPending, false);
    events.alarm({name:"retryDownloads"});
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(m.sent.length, 1);
  } finally { globalThis.chrome = old; }
});

test("in-flight retry rechecks consent, sharing and capacity before native delivery", async () => {
  for (const patch of [{enabled:false}, {siteSince:0}, {maxItems:1}]) {
    const m = queuedMock(), attempts = [];
    m.state.siteSince = +now - 10;
    m.api.downloads.search = async () => [file("D:/one.jpg"), file("D:/two.png", -1)];
    m.api.runtime.sendNativeMessage = async (host, message) => {
      attempts.push(structuredClone(message));
      if (attempts.length === 1) return {ok:false, code:"busy", retryable:true};
      return {ok:true, changed:true, revision:message.revision};
    };
    assert.equal((await m.makeSync({sleep:async () => Object.assign(m.state, patch)})()).ok, true);
    assert.equal(attempts.length, 2);
    assert.equal(attempts[0].files[0].site, "private.example");
    if (patch.enabled === false) assert.deepEqual(attempts[1].files, []);
    if (patch.maxItems) assert.equal(attempts[1].files.length, 1);
    if (patch.siteSince === 0) assert.ok(attempts[1].files.every(item => !Object.hasOwn(item, "site")));
  }
});

test("consent exports only a DNS hostname on eligible new downloads and stays outside settings and preview", async () => {
  const m = queuedMock();
  m.state.siteSince = +now - 100;
  const ref = "https://Art.пример.РФ.:8443/a/secret?token=abcdef#hash";
  const download = (i, referrer, finalUrl, url) => ({...file("D:/" + i + ".png", -i), referrer, finalUrl, url});
  m.api.downloads.search = async () => [
    download(0, ref, "https://cdn.example", "https://origin.test"),
    download(1, "file:///secrets", "https://cdn.example/", "https://origin.test"),
    download(2, "chrome://downloads", "blob:opaque", "https://origin.test"),
    ...["https://127.0.0.1/x", "https://[::1]/", "https://localhost/", "https://bad_.dns/",
        "https://user:password@foo.org/", "https://-bad.com", "https://a..test",
        "https://" + "a".repeat(64) + ".test", "data:image/png;base64,abc"].map((raw, i) => download(i+3, raw)),
    download(200, ref)
  ];
  assert.equal((await m.makeSync()()).ok, true);
  const files = m.sent[0].message.files;
  assert.deepEqual(files.slice(0,3).map(item => item.site), ["art.xn--e1afmkfd.xn--p1ai","cdn.example","origin.test"]);
  assert.ok(files.slice(3).every(item => !Object.hasOwn(item, "site")));
  assert.doesNotMatch(JSON.stringify(m.sent), /https?:|abcdef|secret|password|token|blob:|file:/);
  assert.doesNotMatch(JSON.stringify(m.state.recentPreview), /site|xn--|cdn\.example/);
  assert.doesNotMatch(JSON.stringify(exportSettingsSnapshot(m.state)), /siteSince|xn--|cdn\.example/);
  const snap = exportSettingsSnapshot(m.state);
  assert.throws(() => parseSettingsSnapshot({...snap, settings:{...snap.settings, siteSince:1}}));
});

test("a hung host times out, hands off to an alarm and ignores late replies", async () => {
  const m = queuedMock();
  let finish;
  m.api.runtime.sendNativeMessage = () => new Promise(resolve => { finish = resolve; });
  assert.equal((await m.makeSync({timeoutMs:10})()).ok, false);
  assert.equal(m.state.syncPending, true);
  assert.match(m.state.status, /too long/);
  finish({ok:true});
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(m.state.lastSync, undefined);
  assert.equal(m.alarms.has("retryDownloads"), true);
});

test("payload and catalog boundaries are visible and invalid requests never spin", async () => {
  const m = queuedMock();
  m.api.downloads.search = async () => Array.from({length:200}, (_,i) =>
    file("D:/" + "😅".repeat(900) + i + ".webp", -i));
  assert.equal((await m.makeSync()()).ok, true);
  assert.match(m.state.syncNotice, /skipped/);
  assert.equal(m.badges.at(-1).text, "!");
  assert.ok(Buffer.byteLength(JSON.stringify(m.sent[0].message)) < 512 * 1024);
  const bad = queuedMock();
  bad.api.runtime.sendNativeMessage = async () => ({ok:false, code:"invalid", retryable:false});
  assert.equal((await bad.makeSync()()).ok, false);
  assert.equal(bad.state.syncPending, false);
  assert.equal(bad.delays.length, 0);
  assert.match(bad.state.status, /update ClipDrop/);
});

test("popup.html and popup.css enforce frame-0 360px MV3 AutoResize width without max-width:100% clamp", async () => {
  const html = await readFile(new URL("../../browser/chrome/popup.html", import.meta.url), "utf8");
  const css = await readFile(new URL("../../browser/chrome/popup.css", import.meta.url), "utf8");
  const styleIdx = html.indexOf("<style>html,body{width:360px;margin:0;}</style>");
  const linkIdx = html.indexOf('<link rel="stylesheet" href="popup.css">');
  assert.ok(styleIdx > -1 && styleIdx < linkIdx, "frame-0 inline <style> must precede popup.css");
  const htmlRule = css.replace(/\/\*[\s\S]*?\*\//g, "").match(/(?:^|\n)html\s*\{([^}]*)\}/);
  assert.ok(htmlRule, "popup.css must declare html rule");
  assert.match(htmlRule[1], /width\s*:\s*360px\s*;/);
  assert.match(htmlRule[1], /min-width\s*:\s*320px\s*;/);
  assert.doesNotMatch(htmlRule[1], /max-width\s*:\s*100%/i);
  assert.doesNotMatch(css, /100vw|100dvh/i);
});

test("popup.mjs clamps genuine narrow viewports (160 <= innerWidth < 360) after MV3 bootstrap and cleans up on pagehide", async () => {
  class StubEl {
    constructor(tag, id = "") {
      this.tagName = tag.toUpperCase();
      this.id = id;
      this.className = "";
      this.dataset = {};
      this.value = "";
      this.checked = false;
      this.disabled = false;
      this.hidden = false;
      this.tabIndex = 0;
      this.textContent = "";
      this.children = [];
    }
    setAttribute() {}
    getAttribute() { return null; }
    removeAttribute() {}
    addEventListener() {}
    append(...nodes) { this.children.push(...nodes); }
    focus() {}
    select() {}
    querySelectorAll() { return []; }
    querySelector() { return null; }
  }
  const ids = [
    "enabled", "siteOptIn", "siteStatus", "status", "stateBadge", "stateLabel", "sync",
    "recentFilterWrap", "recentFilter", "clearFilter", "recentList", "recentCount", "recentEmpty",
    "saveState", "resetCadence", "maxItemsHint", "maxItemsRow", "maxItemsSlider", "maxItemsWrap",
    "maxItemsInput", "resetMaxItems", "prefsDetails", "importPrefs", "jsonReview", "copyPrefs",
    "pastePrefs", "pasteDefault", "saveDefault", "restoreDefault", "jsonBoxWrap", "jsonBox",
    "applyJsonDefault", "applyJson", "closeJson", "prefsFeedback"
  ];
  const byId = new Map(ids.map(k => [k, new StubEl("div", k)]));
  const rootStyle = {width: "", minWidth: ""};
  const winListeners = new Map();
  const fireWin = type => { for (const fn of [...(winListeners.get(type) ?? [])]) fn(); };
  const prev = {
    document: globalThis.document,
    chrome: globalThis.chrome,
    location: globalThis.location,
    innerWidth: Object.getOwnPropertyDescriptor(globalThis, "innerWidth"),
    addEventListener: globalThis.addEventListener,
    removeEventListener: globalThis.removeEventListener
  };
  let currentWidth = 320;
  globalThis.document = {
    activeElement: null,
    documentElement: {style: rootStyle},
    querySelector: sel => sel.startsWith("#") ? byId.get(sel.slice(1)) ?? null : null,
    querySelectorAll: () => [],
    createElement: tag => new StubEl(tag),
    addEventListener: () => {}
  };
  globalThis.location = {protocol: "chrome-extension:"};
  Object.defineProperty(globalThis, "innerWidth", {configurable: true, get: () => currentWidth});
  globalThis.addEventListener = (type, fn) => {
    if (!winListeners.has(type)) winListeners.set(type, new Set());
    winListeners.get(type).add(fn);
  };
  globalThis.removeEventListener = (type, fn) => { winListeners.get(type)?.delete(fn); };
  globalThis.chrome = {
    storage: {
      local: {get: async () => ({enabled: true, maxItems: 200, syncIntervalMinutes: 5, status: "Connected"}), set: async () => {}},
      onChanged: {addListener: () => {}}
    },
    runtime: {sendMessage: async () => ({ok: true})}
  };
  try {
    await import(`../../browser/chrome/popup.mjs?autoresize=${Date.now()}`);
    // During the 160ms MV3 AutoResize bootstrap window, do not clamp yet.
    assert.equal(rootStyle.width, "");
    fireWin("resize");
    assert.equal(rootStyle.width, "");

    // After the 160ms settle timer, genuine narrow 320px viewport clamps cleanly.
    await new Promise(r => setTimeout(r, 200));
    assert.equal(rootStyle.width, "320px");
    assert.equal(rootStyle.minWidth, "");

    // Bootstrap sizes (25px / 100px) below 160px clear any clamp so 360px intrinsic width wins.
    for (const w of [25, 100, 159]) {
      currentWidth = w;
      fireWin("resize");
      assert.equal(rootStyle.width, "", `width ${w} should not clamp`);
      assert.equal(rootStyle.minWidth, "", `width ${w} should not clamp minWidth`);
    }

    // Genuine sub-320 narrow viewport (160..319) relaxes min-width along with width.
    currentWidth = 240;
    fireWin("resize");
    assert.equal(rootStyle.width, "240px");
    assert.equal(rootStyle.minWidth, "240px");

    // Standard 360px+ restores full CSS defaults.
    currentWidth = 360;
    fireWin("resize");
    assert.equal(rootStyle.width, "");
    assert.equal(rootStyle.minWidth, "");

    // pagehide removes resize listener and prevents further mutations.
    fireWin("pagehide");
    assert.equal(winListeners.get("resize")?.size ?? 0, 0);
  } finally {
    globalThis.document = prev.document;
    globalThis.chrome = prev.chrome;
    globalThis.location = prev.location;
    if (prev.innerWidth) Object.defineProperty(globalThis, "innerWidth", prev.innerWidth);
    else delete globalThis.innerWidth;
    globalThis.addEventListener = prev.addEventListener;
    globalThis.removeEventListener = prev.removeEventListener;
  }
});
