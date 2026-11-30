import test from "node:test";
import assert from "node:assert/strict";
import {
  snapshot,
  createSync,
  QUERY,
  DEFAULT_PREFS,
  normalizePrefs,
  middleTruncateFileName,
  filterRecentItems,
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

test("popup.mjs handles numeric commits, invalid/empty drafts, extended rail, dblclick reset, filtering, and Paste & set default", async () => {
  class FakeElement {
    constructor(tag, id = "") {
      this.tagName = tag.toUpperCase();
      this.id = id;
      this.className = "";
      this.dataset = {};
      this.attributes = new Map();
      this.listeners = new Map();
      this.children = [];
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
      if (v === "") this.children = [];
    }
    setAttribute(k, v) { this.attributes.set(k, String(v)); }
    getAttribute(k) { return this.attributes.get(k) ?? null; }
    removeAttribute(k) { this.attributes.delete(k); }
    addEventListener(type, fn) {
      if (!this.listeners.has(type)) this.listeners.set(type, []);
      this.listeners.get(type).push(fn);
    }
    append(...nodes) { this.children.push(...nodes); }
    focus() { fakeDoc.activeElement = this; }
    select() {}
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
    "copyPrefs", "pastePrefs", "pasteDefault", "saveDefault", "restoreDefault",
    "jsonBoxWrap", "jsonBox", "applyJsonDefault", "applyJson", "closeJson", "prefsFeedback"
  ];
  const byId = new Map(ids.map(k => {
    const isInput = k.includes("Input") || k.includes("Filter") || k.includes("Slider") || k === "enabled";
    const el = k === "jsonBox" ? new FakeTextArea("textarea", k) : isInput ? new FakeInput("input", k) : new FakeElement("div", k);
    return [k, el];
  }));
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
      onChanged: {addListener: () => {}}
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

    const editable = new FakeElement("div");
    editable.isContentEditable = true;
    fakeDoc.activeElement = editable;
    await dispatchDocKey({key: "/", code: "Slash", shiftKey: false, ctrlKey: false, altKey: false, metaKey: false});
    assert.equal(fakeDoc.activeElement, editable);
  } finally {
    globalThis.document = prevGlobals.document;
    globalThis.chrome = prevGlobals.chrome;
    if (prevGlobals.navigator !== undefined) Object.defineProperty(globalThis, "navigator", {configurable: true, value: prevGlobals.navigator});
    globalThis.HTMLInputElement = prevGlobals.HTMLInputElement;
    globalThis.HTMLTextAreaElement = prevGlobals.HTMLTextAreaElement;
  }
});
