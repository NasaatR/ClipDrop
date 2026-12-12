"""Real managed host and binary pipes. Windows runs the published WinExe probe instead."""
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest
import uuid

ROOT = Path(__file__).resolve().parents[1]
HOST = ROOT / "src/ClipDrop.BrowserHost/bin/Release/net10.0-windows/ClipDrop.BrowserHost.dll"
ORIGIN = "chrome-extension://iedbmkchlbjjabmopniipnffmdjdpmmn/"


def frame(body):
    return struct.pack("<I", len(body)) + body


@unittest.skipUnless(sys.platform == "linux" and HOST.exists(),
                     "Build the Release host on Linux, or run scripts/test-browser-host.ps1 on Windows")
class HostTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.env = dict(os.environ, HOME=tmp.name, XDG_DATA_HOME=tmp.name)
        self.profile = str(uuid.uuid4())
        self.path = Path(tmp.name) / "NasaatR/ClipDrop/browser-downloads" / (self.profile + ".json")
        self.now = datetime.now(timezone.utc).isoformat()
        self.file = {"path": "C:\\Арт\\Декабрь 👩‍🎨.psd", "completedUtc": self.now}

    def body(self, revision=1, **overrides):
        data = dict(version=1, type="downloads", profileId=self.profile, revision=revision,
                    capturedUtc=self.now, files=[self.file])
        return json.dumps({**data, **overrides}, ensure_ascii=False).encode("utf-8")

    def exchange(self, raw, expected=0, origin=ORIGIN):
        proc = subprocess.run(["dotnet", str(HOST), origin], env=self.env,
                              input=raw, capture_output=True, timeout=24)
        self.assertEqual(proc.returncode, expected, proc.stderr)
        self.assertEqual(proc.stderr, b"")
        if expected == 2:
            self.assertEqual(proc.stdout, b"")
            return
        body = proc.stdout[4:]
        self.assertEqual(proc.stdout, frame(body))
        response = json.loads(body.decode("utf-8"))
        self.assertIs(response["ok"], expected == 0)
        if expected:
            self.assertNotIn(self.profile, response["error"])
            self.assertNotIn(self.file["path"], response["error"])
        return response

    def test_exact_origin(self):
        for origin in [ORIGIN[:-1], ORIGIN + "popup.html", ORIGIN.upper(), ""]:
            self.exchange(b"", 2, origin)
        self.assertFalse(self.path.exists())

    def test_unicode_replay_then_pause(self):
        body = self.body()
        self.assertTrue(self.exchange(frame(body))["changed"])
        self.assertEqual(self.path.read_bytes(), body)
        self.assertFalse(self.exchange(frame(self.body(files=[])))["changed"])
        self.assertEqual(self.path.read_bytes(), body)
        self.assertTrue(self.exchange(frame(self.body(2, files=[])))["changed"])
        self.assertEqual(json.loads(self.path.read_bytes())["files"], [])

    def test_damaged_and_unexpected_frames_leave_the_last_good_catalog_intact(self):
        original = self.body()
        self.exchange(frame(original))
        invalid = [b"", b"\x04\x00", frame(b""), struct.pack("<I", 524289),
                   frame(self.body(2))[:-1], frame(self.body(2).replace("Арт".encode(), b"\xff")),
                   frame(self.body(2).replace(b'{', b'{"revision":7,', 1)),
                   frame(self.body(2, url="https://example.invalid/")), frame(self.body("2")),
                   frame(self.body(2**53)), frame(self.body(2, files=[dict(self.file, path=r"C:\a:stream")])),
                   frame(self.body(2, files=[dict(self.file, path=r"\\server\share\x.txt")]))]
        for index, data in enumerate(invalid):
            with self.subTest(case=index):
                self.exchange(data, 1)
                self.assertEqual(self.path.read_bytes(), original)

    def test_racing_processes_keep_highest_revision(self):
        with ThreadPoolExecutor(max_workers=4) as pool:
            list(pool.map(lambda rev: self.exchange(frame(self.body(rev))), (4, 9, 2, 1, 7, 5, 6, 8)))
        self.assertEqual(self.path.read_bytes(), self.body(9))
        self.assertEqual(list(self.path.parent.glob("*.tmp")), [])

    def test_truncated_open_pipe_times_out(self):
        with subprocess.Popen(["dotnet", str(HOST), ORIGIN], env=self.env, stdin=subprocess.PIPE,
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE) as proc:
            try:
                proc.stdin.write(b"\x04")
                proc.stdin.flush()
                self.assertEqual(proc.wait(timeout=23), 1)
                output = proc.stdout.read()
                self.assertEqual(output, frame(output[4:]))
                self.assertFalse(json.loads(output[4:])["ok"])
                self.assertFalse(self.path.exists())
            finally:
                if proc.poll() is None:
                    proc.kill()
