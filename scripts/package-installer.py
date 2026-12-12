"""Build the actual Windows x64 setup with NSIS, using the same per-user AppId.

The compiler can run natively on Linux or Windows; no Wine, hosted CI or user-local
developer tools are needed to use the resulting self-contained Windows installer.
"""
from pathlib import Path
import argparse
import hashlib
import json
import os
import re
import runpy
import shutil
import struct
import subprocess
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]

def sha(path):
    digest = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()

def uninstall_manifest(publish, files):
    """Emit only literal, bounded NSIS paths from a known staging tree."""
    def redirected(item):
        return item.is_symlink() or getattr(item, "is_junction", lambda: False)()

    lines = []
    directories = set()
    seen = set()
    for path in files:
        relative = path.relative_to(publish)
        if not relative.parts or any(
            part.lower() in {".git", "obj", ".env", ".", ".."} or
            re.search(r'[<>:"/\\|?*$\x00-\x1f]', part) or part.endswith((" ", ".")) or
            re.match(r"^(?:con|prn|aux|nul|conin\$|conout\$|clock\$|(?:com|lpt)[0-9¹²³]) *(?:\.|$)", part, re.I)
            for part in relative.parts
        ):
            raise ValueError(f"Unexpected package input: {relative}")
        if redirected(path) or any(redirected(publish / d) for d in relative.parents):
            raise ValueError(f"Redirected package input: {relative}")
        key = relative.as_posix().casefold()
        if key in seen:
            raise ValueError(f"Case-insensitive package collision: {relative}")
        seen.add(key)
        name = str(relative).replace("/", "\\")
        lines.append(f'Delete "$INSTDIR\\{name}"')
        directories.update(str(d).replace("/", "\\") for d in relative.parents if d.parts)
    for name in sorted(directories, key=lambda x: (x.count("\\"), x), reverse=True):
        lines.append(f'RMDir "$INSTDIR\\{name}"')
    return "\n".join(lines) + "\n"

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--makensis", default="makensis")
    parser.add_argument("--nsis-dir")
    args = parser.parse_args()
    native = ET.parse(ROOT / "Directory.Build.props").findtext(".//VersionPrefix")
    versioning = runpy.run_path(str(ROOT / "scripts/release-version.py"))
    major, minor, _ = versioning["parts"](native); label = versioning["label"](native)
    release = ROOT / "artifacts/release"; release.mkdir(parents=True, exist_ok=True)
    target = release / f"ClipDrop_v{label}_windows-x64_setup.exe"
    if target.exists():
        raise FileExistsError("Never replace an issued installer: " + str(target))
    publish = ROOT / "artifacts/publish"
    runpy.run_path(str(ROOT / "scripts/package-portable.py"))["publish"](args.dotnet, publish)
    nsis_dir = Path(args.nsis_dir) if args.nsis_dir else Path(os.environ.get("NSISDIR", str(Path(args.makensis).resolve().parent)))
    notices = nsis_dir / "Docs/AppendixI.html"
    if not notices.is_file():
        notices = nsis_dir.parents[0] / "doc/nsis/copyright" if len(nsis_dir.parents) else notices
    if notices.is_file():
        shutil.copy2(notices, publish / "NSIS-LICENSE.txt")
    # Both historical and current packaging definitions must retain one Windows
    # program identity, including the existing uninstall registry key.
    app_id = "657DCFD1-3CCB-46E7-9BB1-534F69B57C36"
    for script in (ROOT / "packaging/ClipDrop.iss", ROOT / "packaging/ClipDrop.nsi"):
        if app_id not in script.read_text(): raise ValueError("Installer identity drift: " + str(script))
    files = sorted(path for path in publish.rglob("*") if path.is_file())
    for filename in ("ClipDrop.exe", "ClipDrop.BrowserHost.exe"):
        data = (publish / filename).read_bytes(); pe = struct.unpack_from("<I", data, 0x3C)[0]
        if data[pe:pe+4] != b"PE\0\0" or struct.unpack_from("<H", data, pe + 4)[0] != 0x8664:
            raise ValueError("Not a Windows x64 executable: " + filename)
        if native.encode("utf-16le") not in data: raise ValueError("Executable version mismatch: " + filename)
    staging = ROOT / "artifacts/packaging"; staging.mkdir(parents=True, exist_ok=True)
    uninstall = staging / "uninstall-files.nsh"
    uninstall.write_text(uninstall_manifest(publish, files), encoding="utf-8-sig")
    prefix = "/" if os.name == "nt" else "-"
    values = {"MyAppVersion": native, "MyAppRelease": label, "NativeVersionMS": str((major << 16) | minor),
              "InstalledSizeKB": str((sum(p.stat().st_size for p in files) + 1023) // 1024),
              "PublishDir": str(publish), "OutputFile": str(target), "UninstallFiles": str(uninstall)}
    command = [args.makensis, prefix+"WX", prefix+"INPUTCHARSET", "UTF8", prefix+"V3"] + [prefix+"D"+k+"="+v for k,v in values.items()] + [str(ROOT / "packaging/ClipDrop.nsi")]
    environment = dict(os.environ)
    if args.nsis_dir: environment["NSISDIR"] = args.nsis_dir
    subprocess.run(command, check=True, cwd=ROOT / "packaging", env=environment)
    size = target.stat().st_size
    with target.open("rb") as binary:
        if binary.read(2) != b"MZ" or size < 10 * 1024 * 1024:
            raise ValueError("Invalid or empty installer")
    manifest = {"product": "ClipDrop " + label + " Preview", "native_version": native, "installer": target.name,
                "engine": "NSIS", "target": "Windows x64", "sha256": sha(target), "bytes": size,
                "app_id": app_id, "native_install_executed": False,
                "files": [{"path": p.relative_to(publish).as_posix(), "sha256": sha(p), "bytes": p.stat().st_size} for p in files]}
    (release / f"ClipDrop_v{label}_installer-manifest.json").write_text(json.dumps(manifest, indent=2)+"\n")
    (release / f"ClipDrop_v{label}_SHA256SUMS.txt").write_text(manifest["sha256"] + "  " + target.name + "\n")
    print(f"Created Windows installer {target.name}: {size} bytes, SHA256 {manifest['sha256']}")

if __name__ == "__main__":
    main()
