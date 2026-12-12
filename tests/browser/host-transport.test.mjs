// Linux integration gate. Exercises the actual worker queue, on-wire JSON and
// Release host with isolated XDG data and a synthetic Chrome download history.
import assert from "node:assert/strict";
import test from "node:test";
import {spawn} from "node:child_process";
import {mkdtemp, mkdir, readFile, rm} from "node:fs/promises";
import {tmpdir} from "node:os";
import {join} from "node:path";
import {fileURLToPath} from "node:url";
import {randomUUID} from "node:crypto";
import {createSync, HOST} from "../../browser/chrome/downloads.mjs";

const dll = fileURLToPath(new URL("../../src/ClipDrop.BrowserHost/bin/Release/net10.0-windows/ClipDrop.BrowserHost.dll", import.meta.url));
const origin = "chrome-extension://iedbmkchlbjjabmopniipnffmdjdpmmn/";
const decode = new TextDecoder("utf-8", {fatal:true});

function exchange(message, root) {
  const bytes = Buffer.from(JSON.stringify(message), "utf8");
  const prefix = Buffer.alloc(4);
  prefix.writeUInt32LE(bytes.length);
  const child = spawn("dotnet", [dll, origin], {
    env:{...process.env, HOME:root, XDG_DATA_HOME:root}, stdio:["pipe","pipe","pipe"], timeout:30000
  });
  const reply = [], errors = [];
  child.stdout.on("data", bytes => reply.push(bytes));
  child.stderr.on("data", bytes => errors.push(bytes));
  const result = new Promise((resolve, reject) => {
    child.once("error", reject);
    child.stdin.once("error", reject);
    child.once("close", code => {
      try {
        const raw = Buffer.concat(reply);
        assert.equal(code, 0, Buffer.concat(errors).toString());
        assert.equal(raw.readUInt32LE(0), raw.length - 4);
        assert.equal(raw[4], 0x7b, "JSON object starts immediately after binary length");
        resolve(JSON.parse(decode.decode(raw.subarray(4))));
      } catch (error) { reject(error); }
    });
  });
  child.stdin.write(prefix.subarray(0, 2));
  child.stdin.write(prefix.subarray(2));
  child.stdin.end(bytes);
  return result;
}

test("actual host and companion recover a lost ACK, preserve 200 paths and clear on pause",
  {skip: process.platform !== "linux"}, async () => {
    const root = await mkdtemp(join(tmpdir(), "clipdrop-wire-"));
    const profileId = randomUUID();
    const now = new Date();
    const state = {profileId, enabled:true, maxItems:200, siteSince:now.getTime()-2000};
    const downloads = Array.from({length:200}, (_, id) => ({
      id, state:"complete", exists:true, danger:"safe", endTime:new Date(now.getTime()-id).toISOString(),
      filename:"C:\\Студия\\Кадр 🎨 " + id + ".png", referrer:"https://studio.example/private?q=never"
    }));
    const history = [];
    const api = {
      storage:{local:{get:async () => structuredClone(state), set:async v => {Object.assign(state, v);}}},
      downloads:{search:async () => downloads},
      runtime:{sendNativeMessage:async (name, message) => {
        assert.equal(name, HOST);
        const answer = await exchange(message, root);
        history.push(answer);
        if (history.length === 1) throw new Error("simulate a disconnect after durable commit");
        return answer;
      }}
    };
    try {
      await mkdir(join(root,"NasaatR","ClipDrop","browser-downloads"),{recursive:true});
      const sync = createSync(api, () => profileId, () => now);
      assert.deepEqual(await sync(), {ok:true});
      assert.equal(history.length, 2);
      assert.equal(history[0].changed, true);
      assert.equal(history[1].duplicate, true);
      assert.equal(history[1].revision, history[0].revision);
      const catalog = join(root, "NasaatR", "ClipDrop", "browser-downloads", profileId+".json");
      const contents = await readFile(catalog, "utf8");
      assert(!contents.includes("private") && !contents.includes("https:"));
      assert.deepEqual(JSON.parse(contents).files, downloads.map(d =>
        ({path:d.filename, completedUtc:d.endTime, site:"studio.example"})));
      assert.equal(state.syncedCount, 200);
      assert.equal(state.syncPending, false);
      state.enabled = false;
      assert.deepEqual(await sync(), {ok:true});
      assert.deepEqual(JSON.parse(await readFile(catalog, "utf8")).files, []);
      assert(history[2].revision > history[1].revision);
    } finally { await rm(root,{force:true,recursive:true}); }
  });
