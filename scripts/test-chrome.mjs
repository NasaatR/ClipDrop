import {spawn} from "node:child_process";
import {readFile, mkdir, rm} from "node:fs/promises";
import {join, dirname} from "node:path";
import {createServer} from "node:http";
import assert from "node:assert/strict";

const [executable, extension, profile] = process.argv.slice(2), extensionId = "iedbmkchlbjjabmopniipnffmdjdpmmn";
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
async function until(get, label, timeout = 20000) {
  const end = Date.now() + timeout;
  while (Date.now() < end) { const value = await get(); if (value) return value; await delay(100); }
  throw new Error("Timed out: " + label);
}
class Cdp {
  next = 0; pending = new Map();
  constructor(socket) {
    this.socket = socket;
    socket.addEventListener("message", e => {
      const message = JSON.parse(e.data), pending = this.pending.get(message.id);
      if (!pending) return;
      this.pending.delete(message.id); clearTimeout(pending.timer);
      if (message.error) pending.reject(new Error(JSON.stringify(message.error))); else pending.resolve(message.result);
    });
  }
  call(method, params = {}, sessionId) {
    const id = ++this.next;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => { this.pending.delete(id); reject(new Error("CDP timeout: " + method)); }, 12000);
      this.pending.set(id, {resolve, reject, timer}); this.socket.send(JSON.stringify({id, method, params, sessionId}));
    });
  }
}
await mkdir(profile, {recursive: true});
const webp = Buffer.from("UklGRjYAAABXRUJQVlA4TCkAAAAvAkAAEBcwMgKBJLb9EYYRCCTRDTa5gKDouuUC3jsoBBAARRRNRP9jAAA=", "base64");
const server = createServer((request, response) => {
  const parsed = new URL(request.url ?? "/reference.webp", "http://127.0.0.1");
  const name = (parsed.searchParams.get("n") || "reference.webp").replace(/[\\/\r\n]/g, "_");
  const asciiFallback = name.replace(/[^\x20-\x7e]/g, "_").replace(/["\\]/g, "_");
  const encoded = encodeURIComponent(name);
  response.writeHead(200, {
    "Content-Type": "image/webp",
    "Content-Disposition": `attachment; filename="${asciiFallback}"; filename*=UTF-8''${encoded}`
  });
  response.end(webp);
});
await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
const browser = spawn(executable, ["--headless=new", "--no-first-run", "--disable-background-networking", "--disable-sync",
  "--remote-debugging-port=0", "--user-data-dir=" + profile, "--disable-extensions-except=" + extension, "--load-extension=" + extension, "about:blank"], {stdio: "ignore"});
let cdp, socket, catalog;
try {
  const portFile = await until(async () => { try { return await readFile(join(profile, "DevToolsActivePort"), "utf8"); } catch { return null; } }, "Chrome DevTools port");
  const [port, browserPath] = portFile.trim().split(/\r?\n/);
  socket = new WebSocket(`ws://127.0.0.1:${port}${browserPath}`);
  await new Promise((resolve, reject) => { socket.addEventListener("open", resolve, {once: true}); socket.addEventListener("error", reject, {once: true}); });
  cdp = new Cdp(socket);
  const target = await until(async () => (await cdp.call("Target.getTargets")).targetInfos.find(t => t.type === "service_worker" && t.url === `chrome-extension://${extensionId}/worker.mjs`), "MV3 service worker");
  const {sessionId} = await cdp.call("Target.attachToTarget", {targetId: target.targetId, flatten: true});
  async function evaluate(expression) {
    const result = await cdp.call("Runtime.evaluate", {expression, awaitPromise: true, returnByValue: true}, sessionId);
    if (result.exceptionDetails) throw new Error(JSON.stringify(result.exceptionDetails)); return result.result.value;
  }
  // A worker target is discoverable before its extension execution context has
  // finished initializing. Do not race the first native-download API call.
  await cdp.call("Runtime.enable", {}, sessionId);
  await until(() => evaluate("typeof globalThis.chrome === 'object' && typeof chrome.downloads?.download === 'function' && typeof chrome.storage?.local?.get === 'function'"), "MV3 extension APIs ready");
  const destination = join(dirname(profile), "Project Save As — outside Downloads"); await mkdir(destination, {recursive: true});
  await cdp.call("Browser.setDownloadBehavior", {behavior: "allow", downloadPath: destination});
  const url = `http://127.0.0.1:${server.address().port}/reference.webp`;
  await evaluate(`chrome.downloads.download({url:${JSON.stringify(url)},saveAs:false})`);
  const download = await until(async () => (await evaluate("chrome.downloads.search({state:'complete',limit:10})")).find(d => d.filename.toLowerCase().includes("reference.webp")), "actual completed Chrome download");
  assert.equal(download.filename, join(destination, "reference.webp"));
  const state = await until(async () => { const s = await evaluate("chrome.storage.local.get(['profileId','status'])"); return s.status?.startsWith("Connected") ? s : null; }, "native host acknowledgement");
  catalog = join(process.env.LOCALAPPDATA, "NasaatR", "ClipDrop", "browser-downloads", state.profileId + ".json");
  const saved = await until(async () => { try { const s = JSON.parse(await readFile(catalog, "utf8")); return s.files.some(f => f.path === download.filename) ? s : null; } catch { return null; } }, "download event persisted through native messaging");
  assert.equal(saved.version, 1); assert.ok(saved.files[0].completedUtc); assert.equal(JSON.stringify(saved).includes("127.0.0.1"), false);
  assert.deepEqual(await readFile(download.filename), webp);
  console.log("PASS Chrome for Testing loads the MV3 companion and a real WebP download to a custom Save As folder reaches the published Windows host with completion time and intact original bytes.");
  const {targetId: popupId} = await cdp.call("Target.createTarget", {url: `chrome-extension://${extensionId}/popup.html`});
  const {sessionId: popupSession} = await cdp.call("Target.attachToTarget", {targetId: popupId, flatten: true});
  const popup = async expression => {
    const result = await cdp.call("Runtime.evaluate", {expression, awaitPromise: true, returnByValue: true}, popupSession);
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description ?? "Popup evaluation failed");
    return result.result.value;
  };
  await cdp.call("Emulation.setDeviceMetricsOverride", {width: 360, height: 580, deviceScaleFactor: 1, mobile: false}, popupSession);
  await until(() => popup("Boolean(document.querySelector('.recent-item'))"), "rendered download in companion popup");
  assert.equal(await popup("document.querySelector('.recent-item').title"), download.filename);
  assert.equal(await popup("document.documentElement.scrollWidth <= innerWidth"), true);
  assert.equal(await popup("document.dispatchEvent(new KeyboardEvent('keydown',{code:'KeyF',key:'а',ctrlKey:true}));document.activeElement.id"), "recentFilter");
  assert.equal(await popup("document.querySelector('#sync').focus();document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{code:'KeyV',key:'М',ctrlKey:true,shiftKey:true,bubbles:true}));document.activeElement.id"), "jsonBox");
  assert.equal(await popup("document.querySelector('#jsonBox').value='invalid';document.querySelector('#jsonBox').dispatchEvent(new Event('input'));document.querySelector('#jsonReview').textContent.includes('complete')"), true);
  await popup("document.querySelector('#closeJson').click()");
  const burst = Array.from({length: 12}, (_, i) => "Кадр-" + String(i).padStart(2, "0") + ".webp");
  const ids = await evaluate(`Promise.all(${JSON.stringify(burst)}.map(filename => chrome.downloads.download({
    filename, url:${JSON.stringify(url)} + "?n=" + encodeURIComponent(filename), saveAs:false
  })))`);
  assert.equal(new Set(ids).size, burst.length);
  const completed = await until(async () => {
    const items = await evaluate("chrome.downloads.search({state:'complete',limit:50})");
    const matches = items.filter(item => ids.includes(item.id));
    return matches.length === ids.length ? matches : null;
  }, "Chrome completes every burst download");
  const settled = await until(async () => {
    const latest = JSON.parse(await readFile(catalog, "utf8"));
    return completed.every(d => latest.files.some(f => f.path === d.filename)) ? latest : null;
  }, "the full burst reaches the native catalog");
  assert.ok(settled.revision > saved.revision);
  assert.equal(new Set(settled.files.map(f => f.path)).size, burst.length + 1);
  assert.equal(JSON.stringify(settled).includes("127.0.0.1"), false);
  await until(() => popup(`document.querySelectorAll('.recent-item').length === ${burst.length + 1}`),
    "all burst files appear in popup");
  for (const item of completed) assert.deepEqual(await readFile(item.filename), webp);
  console.log("PASS All twelve concurrent Chrome downloads and the previous file are in the native catalog and popup.");
  const sectionHeight = () => popup("document.querySelector('.recent-section').getBoundingClientRect().height");
  const fullHeight = await sectionHeight();
  await popup("document.querySelector('#recentFilter').focus();document.activeElement.value='no-such-file';document.activeElement.dispatchEvent(new Event('input'))");
  assert.equal(await popup("document.querySelectorAll('.recent-item').length"), 0);
  assert.ok(Math.abs(await sectionHeight() - fullHeight) < 1);
  await popup("document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
  assert.equal(await popup("document.activeElement.id"), "recentFilter");
  assert.ok(Math.abs(await sectionHeight() - fullHeight) < 1);
  const anchor = await popup(`(() => {
    const list = document.querySelector('#recentList');
    list.scrollTop = 90;
    const first = [...list.children].find(row => row.getBoundingClientRect().bottom > list.getBoundingClientRect().top);
    return {path: first.title, y: first.getBoundingClientRect().top};
  })()`);
  const rows = await evaluate("chrome.storage.local.get(['recentPreview']).then(s => s.recentPreview)");
  rows.unshift(rows.pop());
  await evaluate(`chrome.storage.local.set({recentPreview:${JSON.stringify(rows)}})`);
  await until(() => popup(`document.querySelector('.recent-item').title === ${JSON.stringify(rows[0].path)}`), "background preview refresh");
  const newTop = await popup(`[...document.querySelectorAll('.recent-item')].find(row => row.title === ${JSON.stringify(anchor.path)}).getBoundingClientRect().top`);
  assert.ok(Math.abs(newTop - anchor.y) < 1);
  assert.equal(await popup("document.activeElement.id"), "recentFilter");
  console.log("PASS Empty results keep the popup height and a background reorder preserves the first visible file and filter focus.");
  await popup("document.querySelector('#enabled').click()");
  await until(() => popup("document.querySelector('.recent-item') === null && document.querySelector('#status').textContent.includes('cleared')"), "acknowledged pause from the actual switch");
  await until(async () => JSON.parse(await readFile(catalog, "utf8")).files.length === 0, "paused profile clears local list");
  await cdp.call("Page.captureScreenshot", {format: "png"}, popupSession).then(async ({data}) => {
    const {writeFile} = await import("node:fs/promises"); await mkdir("artifacts/qa", {recursive: true}); await writeFile("artifacts/qa/chrome-companion-popup.png", Buffer.from(data, "base64"));
  });
  console.log("PASS The real Chrome popup can pause sharing and its acknowledged snapshot clears only that profile's local list.");
  // Corrupt only the disposable Chrome profile. A new ID would acknowledge
  // an empty catalog while leaving the original downloads on disk.
  await popup("document.querySelector('#enabled').click()");
  await until(() => popup(`document.querySelectorAll('.recent-item').length === ${burst.length + 1}`), "resume the test profile");
  const beforePause = await readFile(catalog);
  assert.equal(JSON.parse(beforePause).files.length, burst.length + 1);
  try {
    await evaluate(`chrome.storage.local.set({profileId:[${JSON.stringify(state.profileId)}]})`);
    await popup("document.querySelector('#enabled').click()");
    await until(() => popup("/may remain.*profile ID/i.test(document.querySelector('#status').textContent)"),
      "visible profile recovery warning");
    assert.equal(await popup("document.querySelectorAll('.recent-item').length"), 0);
    assert.deepEqual(await evaluate("chrome.storage.local.get('profileId').then(s => s.profileId)"), [state.profileId]);
    assert.deepEqual(await readFile(catalog), beforePause);
  } finally {
    await evaluate(`chrome.storage.local.set({profileId:${JSON.stringify(state.profileId)}})`);
  }
  await popup("document.querySelector('#sync').click()");
  await until(() => popup("document.querySelector('#status').textContent.includes('cleared')"), "retry after restoring the original ID");
  assert.equal(JSON.parse(await readFile(catalog, "utf8")).files.length, 0);
  console.log("PASS A corrupt profile ID warns on pause and preserves the catalog until retry with the original ID.");
} finally {
  if (cdp) { try { await cdp.call("Browser.close"); } catch { } }
  socket?.close(); if (browser.exitCode === null) browser.kill();
  await new Promise(resolve => server.close(resolve)); if (catalog) await rm(catalog, {force: true});
}
