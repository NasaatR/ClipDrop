"""Optional Linux Chromium + .NET transport smoke test. Never touches a user profile.

Use an extension-capable Chromium executable and a Release BrowserHost build.
The message carries synthetic drive-qualified Windows paths. This specifically
exercises actual Chrome native transport and the host process, not WPF or Win32.
"""
import argparse
import datetime
import json
import os
from pathlib import Path
import shlex
import shutil
import tempfile
import uuid

from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2]
ID = "iedbmkchlbjjabmopniipnffmdjdpmmn"
HOST = "com.nasaat.clipdrop.downloads"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--browser", required=True, type=Path)
    parser.add_argument("--source", type=Path, default=ROOT / "browser/chrome")
    parser.add_argument("--host", type=Path, default=ROOT / "src/ClipDrop.BrowserHost/bin/Release/net10.0-windows/ClipDrop.BrowserHost.dll")
    options = parser.parse_args()
    dotnet = shutil.which("dotnet")
    if not dotnet or not options.host.is_file():
        raise SystemExit("Build BrowserHost in Release first and add dotnet to PATH.")
    with tempfile.TemporaryDirectory(prefix="clipdrop-native-") as tmp, sync_playwright() as pw:
        base = Path(tmp)
        local = base / "isolated"
        local.mkdir()
        host = base / "native"
        host.write_text("#!/bin/sh\nexport XDG_DATA_HOME=" + shlex.quote(str(local)) +
                        "\nexec " + shlex.join([dotnet, str(options.host.resolve())]) + ' "$@"\n', encoding="utf-8")
        host.chmod(0o700)
        profile = base / "profile"
        manifest_dir = profile / "NativeMessagingHosts"
        manifest_dir.mkdir(parents=True)
        origin = "chrome-extension://" + ID + "/"
        manifest = {"name": HOST, "type": "stdio", "path": str(host), "description": "ClipDrop transport test",
                    "allowed_origins": [origin]}
        (manifest_dir / (HOST + ".json")).write_text(json.dumps(manifest), encoding="utf-8")
        source = str(options.source.resolve())
        context = pw.chromium.launch_persistent_context(str(profile), headless=True,
            executable_path=str(options.browser.resolve()), env={**os.environ, "HOME": tmp,
            "XDG_DATA_HOME": str(local), "XDG_CONFIG_HOME": tmp},
            args=["--disable-extensions-except=" + source, "--load-extension=" + source,
                  "--disable-background-networking", "--no-first-run", "--disable-sync"])
        try:
            page = context.new_page()
            page.goto(origin + "popup.html")
            assert page.evaluate("chrome.runtime.id") == ID
            stamp = datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="milliseconds").replace("+00:00", "Z")
            pid = str(uuid.uuid4())
            message = dict(version=1, type="downloads", profileId=pid, revision=101, capturedUtc=stamp,
                files=[dict(path=fr"C:\Референсы\План {n} 🎨.webp", completedUtc=stamp, site="studio.example") for n in range(200)])
            def send(body):
                return page.evaluate("([name, body]) => chrome.runtime.sendNativeMessage(name, body)", [HOST, body])
            assert send(message) == dict(ok=True, changed=True, revision=101, duplicate=False)
            assert send(message) == dict(ok=True, changed=False, revision=101, duplicate=True)
            assert send({**message, "revision": 99, "files": []}) == dict(ok=True, changed=False, revision=101, duplicate=False)
            catalogs = list((local / "NasaatR/ClipDrop/browser-downloads").glob("*" + pid + "*.json"))
            assert len(catalogs) == 1 and json.loads(catalogs[0].read_bytes()) == message
            assert send({**message, "revision": 102, "files": []})["changed"] is True
            assert json.loads(catalogs[0].read_bytes())["files"] == []
            print("PASS Chromium MV3 → native host, 200 Unicode files, replay, stale revision, clear")
        finally:
            context.close()


if __name__ == "__main__":
    main()
