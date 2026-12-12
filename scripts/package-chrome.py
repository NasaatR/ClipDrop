"""Build only the unpacked Chrome companion and its local connection guide."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import runpy
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
VERSION = runpy.run_path(str(ROOT / "scripts/release-version.py"))
# This list is also the entire browser payload in setup and portable builds.
FILES = ("CONNECT-CHROME.html", "chrome/LICENSE", "chrome/downloads.mjs",
         "chrome/manifest.json", "chrome/popup.css", "chrome/popup.html",
         "chrome/popup.mjs", "chrome/worker.mjs")
EXTENSION_ID = "iedbmkchlbjjabmopniipnffmdjdpmmn"


def companion_files(root):
    native = ET.parse(root / "Directory.Build.props").findtext(".//VersionPrefix")
    label = VERSION["label"](native)
    payload = {}
    for name in FILES:
        path = root / "browser" / name
        if not path.is_file() or path.is_symlink() or path.resolve() != path:
            raise ValueError(f"Missing or redirected companion input: {name}")
        data = path.read_bytes()
        if not data:
            raise ValueError(f"Empty companion input: {name}")
        payload[name] = data
    manifest = json.loads(payload["chrome/manifest.json"])
    if manifest["version"] != native or manifest["version_name"] != f"{label} Preview":
        raise ValueError("Align Chrome version and version_name with Directory.Build.props")
    key = base64.b64decode(manifest["key"], validate=True)
    identity = "".join(chr(97 + int(c, 16)) for c in hashlib.sha256(key).hexdigest()[:32])
    if identity != EXTENSION_ID or manifest["manifest_version"] != 3 or manifest["incognito"] != "not_allowed":
        raise ValueError("Unexpected Chrome companion identity or profile policy")
    if (sorted(manifest["permissions"]) != ["alarms", "downloads", "nativeMessaging", "storage"]
            or any(manifest.get(k) for k in ("host_permissions", "content_scripts", "optional_permissions", "optional_host_permissions"))
            or manifest["background"] != {"service_worker": "worker.mjs", "type": "module"}
            or manifest["action"]["default_popup"] != "popup.html"):
        raise ValueError("Review Chrome companion permissions and entry points before packaging")
    return label, payload


def stage_browser(root, output):
    _, payload = companion_files(root)
    for name, data in payload.items():
        dest = output / "browser" / name
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(data)


def package(root, release):
    label, payload = companion_files(root)
    release = Path(os.path.abspath(release))
    if release.resolve() != release:
        raise ValueError("Choose a non-redirected release directory")
    release.mkdir(parents=True, exist_ok=True)
    target = release / f"ClipDrop_v{label}_chrome-companion.zip"
    checksum = target.with_suffix(".zip.sha256")
    created = []
    try:
        # Reserve both names exclusively. A competing build or earlier release wins.
        with target.open("xb") as out:
            created.append(target)
            with zipfile.ZipFile(out, "w") as archive:
                for name, data in payload.items():
                    info = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
                    info.create_system = 3
                    info.external_attr = 0o100644 << 16
                    archive.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
        with zipfile.ZipFile(target) as archive:
            if archive.namelist() != list(payload) or any(archive.read(k) != v for k, v in payload.items()):
                raise ValueError("Companion ZIP verification failed")
        digest = hashlib.sha256(target.read_bytes()).hexdigest()
        with checksum.open("x", encoding="ascii", newline="\n") as out:
            created.append(checksum)
            out.write(f"{digest}  {target.name}\n")
    except BaseException:
        for path in reversed(created):
            path.unlink(missing_ok=True)
        raise
    return target, digest


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts/release",
                        help="Fresh output directory. Existing packages and checksums are protected.")
    args = parser.parse_args()
    path, sha256 = package(ROOT, args.output)
    print(f"Created {path} ({path.stat().st_size} bytes), SHA-256 {sha256}")
