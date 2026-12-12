"""Build the Windows x64 portable bundle on a .NET-capable Windows or Linux host.

This does not build an installer or exercise WPF/ShareX on Windows. Use package.ps1
on Windows for the NSIS installer and its separate native gates.
"""
from pathlib import Path
import argparse
import hashlib
import json
import os
import runpy
import shutil
import subprocess
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]

def publish(dotnet, output):
    # This output is owned by this command; source, state and prior releases stay intact.
    if output.is_symlink() or output.parent.is_symlink() or output.resolve() != output or output not in {
        ROOT / "artifacts" / "publish", ROOT / "artifacts" / "publish-portable"
    }:
        raise ValueError("Refusing to clean an unexpected publish directory.")
    if output.exists():
        shutil.rmtree(output)
    for project in ("ClipDrop.Windows", "ClipDrop.BrowserHost"):
        subprocess.run([dotnet, "publish", str(ROOT / "src" / project), "-c", "Release", "-r", "win-x64",
                        "--self-contained", "true", "-p:PublishSingleFile=false", "--disable-build-servers", "-m:1", "-o", str(output)], check=True)
    runpy.run_path(str(ROOT / "scripts/package-chrome.py"))["stage_browser"](ROOT, output)
    manifest = {"name": "com.nasaat.clipdrop.downloads", "description": "ClipDrop recent downloads", "path": "ClipDrop.BrowserHost.exe", "type": "stdio", "allowed_origins": ["chrome-extension://iedbmkchlbjjabmopniipnffmdjdpmmn/"]}
    (output / "com.nasaat.clipdrop.downloads.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    for name in ("LICENSE", "README.md", "README.ru.md", "THIRD-PARTY-NOTICES.md"):
        shutil.copy2(ROOT / name, output / name)
    for name in ("ASTRA_CHANGES.md", "ASTRA_CHANGES_R2.md"):
        if (ROOT / name).is_file():
            shutil.copy2(ROOT / name, output / name)
    (output / "docs").mkdir(exist_ok=True)
    for name in ("RELEASE.md", "VERSIONING.md", "SHAREX.md", "BACKUP_RESTORE.md"):
        shutil.copy2(ROOT / "docs" / name, output / "docs" / name)
    shutil.copytree(ROOT / "docs" / "licenses", output / "docs" / "licenses", dirs_exist_ok=True)
    packages = Path(os.environ.get("NUGET_PACKAGES", str(Path.home() / ".nuget/packages")))
    skia = ET.parse(ROOT / "src/ClipDrop.Windows/ClipDrop.Windows.csproj").find(".//PackageReference[@Include='SkiaSharp']").attrib["Version"]
    shutil.copy2(packages / "skiasharp" / skia / "LICENSE.txt", output / "SKIASHARP-LICENSE.txt")
    shutil.copy2(packages / "skiasharp.nativeassets.win32" / skia / "THIRD-PARTY-NOTICES.txt", output / "SKIA-THIRD-PARTY-NOTICES.txt")
    deps = json.loads((output / "ClipDrop.deps.json").read_text())
    runtime = next(key.rsplit("/", 1)[1] for key in deps["libraries"] if key.startswith("runtimepack.Microsoft.NETCore.App.Runtime.win-x64/"))
    desktop = next(key.rsplit("/", 1)[1] for key in deps["libraries"] if key.startswith("runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64/"))
    shutil.copy2(packages / "microsoft.netcore.app.runtime.win-x64" / runtime / "LICENSE.TXT", output / "DOTNET-LICENSE.txt")
    shutil.copy2(packages / "microsoft.netcore.app.runtime.win-x64" / runtime / "THIRD-PARTY-NOTICES.TXT", output / "DOTNET-THIRD-PARTY-NOTICES.txt")
    shutil.copy2(packages / "microsoft.windowsdesktop.app.runtime.win-x64" / desktop / "LICENSE", output / "WINDOWSDESKTOP-LICENSE.txt")
    (output / "libSkiaSharp.pdb").unlink(missing_ok=True)
    for name in ("ClipDrop.exe", "ClipDrop.BrowserHost.exe", "libSkiaSharp.dll", "coreclr.dll", "PresentationFramework.dll", "LICENSE"):
        if not (output / name).is_file():
            raise FileNotFoundError(f"Missing runtime file: {name}")

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    args = parser.parse_args()
    label = subprocess.check_output(["python3" if os.name != "nt" else "python", str(ROOT / "scripts/release-version.py")], text=True).strip()
    output = ROOT / "artifacts" / "publish-portable"
    release = ROOT / "artifacts/release"; release.mkdir(parents=True, exist_ok=True)
    target = release / f"ClipDrop_v{label}_windows-x64_portable.zip"
    if target.exists():
        raise FileExistsError("Do not replace an issued package: " + str(target))
    publish(args.dotnet, output)
    files = sorted(path for path in output.rglob("*") if path.is_file())
    # Share the NSIS path/collision checks, including Windows device names.
    runpy.run_path(str(ROOT / "scripts/package-installer.py"))["uninstall_manifest"](output, files)
    with zipfile.ZipFile(target, "x", zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        for path in files:
            archive.write(path, f"ClipDrop_v{label}/" + path.relative_to(output).as_posix())
    with zipfile.ZipFile(target) as archive:
        if archive.testzip() is not None or len(archive.namelist()) != len(files):
            raise ValueError("Portable archive failed integrity checks.")
    checksum = hashlib.sha256()
    with target.open("rb") as package:
        for chunk in iter(lambda: package.read(1024 * 1024), b""):
            checksum.update(chunk)
    digest = checksum.hexdigest()
    (release / f"ClipDrop_v{label}_portable_SHA256.txt").write_text(f"{digest}  {target.name}\n", encoding="utf-8")
    print(f"Created {target.name}: {target.stat().st_size} bytes; SHA256 {digest}")

if __name__ == "__main__":
    main()
