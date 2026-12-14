"""Portable checks requiring only the standard library and a source checkout."""
import hashlib
from pathlib import Path
import re
import runpy
import struct
import tempfile
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
WINDOWS = ROOT / "src/ClipDrop.Windows"
INSTALLER = runpy.run_path(str(ROOT / "scripts/package-installer.py"))
PORTABLE = runpy.run_path(str(ROOT / "scripts/package-portable.py"))
manifest = INSTALLER["uninstall_manifest"]


class PackagingTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name) / "staging"
        self.root.mkdir()

    def test_literal_manifest_removes_only_known_files_then_empty_directories(self):
        paths = ["ClipDrop.exe", "docs/чтение/текст.md", "docs/другое.txt"]
        result = manifest(self.root, [self.root / name for name in paths])
        self.assertEqual(result.splitlines(), [
            r'Delete "$INSTDIR\ClipDrop.exe"', r'Delete "$INSTDIR\docs\чтение\текст.md"',
            r'Delete "$INSTDIR\docs\другое.txt"', r'RMDir "$INSTDIR\docs\чтение"', r'RMDir "$INSTDIR\docs"'])
        self.assertNotIn("/r ", result.lower())

    def test_aliases_and_interpolation_never_reach_uninstall_source(self):
        for name in ["..", "../outside", ".git/config", ".ENV", "obj/test", "a/../b", "abc$0",
                     "*.dll", "x?", "file:stream", "path.", "bad ", "a\nb", "LPT¹.txt", "a/aux .txt"]:
            with self.subTest(path=name), self.assertRaises(ValueError):
                manifest(self.root, [self.root / name])
        with self.assertRaises(ValueError):
            manifest(self.root, [self.root / "File.dll", self.root / "file.DLL"])
        with self.assertRaises(ValueError):
            manifest(self.root, [self.root.parent / "outside.txt"])

    def test_redirected_parent_cannot_escape_staging(self):
        external = self.root.parent / "outside"
        external.mkdir()
        (external / "original.txt").write_bytes(b"untouched")
        try:
            (self.root / "docs").symlink_to(external, target_is_directory=True)
        except OSError as exc:
            self.skipTest("Creating symlinks is unavailable on this machine: " + str(exc))
        with self.assertRaises(ValueError):
            manifest(self.root, [self.root / "docs/original.txt"])
        self.assertEqual((external / "original.txt").read_bytes(), b"untouched")

    def test_unrelated_publish_directory_cannot_be_cleaned(self):
        original = self.root / "do not remove.txt"
        original.write_bytes(b"unchanged")
        with self.assertRaises(ValueError):
            PORTABLE["publish"]("unreachable-command", self.root)
        self.assertEqual(original.read_bytes(), b"unchanged")

    def test_streaming_hash_crosses_a_chunk_boundary(self):
        data = bytes(range(256)) * 4100
        path = self.root / "data.bin"
        path.write_bytes(data)
        self.assertEqual(INSTALLER["sha"](path), hashlib.sha256(data).hexdigest())

    def test_installer_and_executable_share_icon_and_dpi_contract(self):
        ico = (WINDOWS / "Assets/ClipDrop.ico").read_bytes()
        reserved, kind, count = struct.unpack_from("<HHH", ico)
        self.assertEqual((reserved, kind), (0, 1))
        sizes = set()
        for i in range(count):
            w, h, length, offset = struct.unpack_from("<BB6xII", ico, 6 + 16 * i)
            self.assertEqual(w, h)
            self.assertGreater(length, 0)
            self.assertLessEqual(offset + length, len(ico))
            sizes.add(w or 256)
        self.assertTrue({16, 32, 48, 256}.issubset(sizes))
        setup = (ROOT / "packaging/ClipDrop.nsi").read_text(encoding="utf-8")
        self.assertIn("ManifestDPIAwareness PerMonitorV2", setup)
        self.assertIn("PerMonitorV2", (WINDOWS / "app.manifest").read_text(encoding="utf-8"))
        self.assertNotRegex(setup, r"(?im)^\s*RMDir\s+/r\b")

    def test_all_icon_roles_have_geometry(self):
        roles = (WINDOWS / "Views/AppIcon.cs").read_text(encoding="utf-8").split("RoleGlyphs", 1)[0]
        names = set(re.findall(r'\("(\w+)",\s*"', roles))
        self.assertEqual(len(names), 28)
        xaml = ET.parse(WINDOWS / "Icons.xaml")
        key = "{http://schemas.microsoft.com/winfx/2006/xaml}Key"
        resources = {element.get(key) for element in xaml.getroot() if (element.text or "").strip()}
        for name in names | {"SaveBookmark", "DownloadsFolder"}:
            self.assertIn(name + "Icon", resources)
            self.assertTrue((WINDOWS / "Assets/Glass" / f"{name}.png").is_file(), f"Missing glass icon: {name}.png")

    def test_achromatic_xaml_svg_and_companion_styles(self):
        paths = [*WINDOWS.glob("*.xaml"), *WINDOWS.glob("Views/*.xaml"), *WINDOWS.glob("Assets/*.svg"),
                 ROOT / "browser/chrome/popup.css", ROOT / "browser/CONNECT-CHROME.html"]
        colors = 0
        for path in paths:
            text = path.read_text(encoding="utf-8")
            if path.suffix in {".svg", ".xaml"}:
                ET.fromstring(text)
            if path.suffix == ".html":
                text = text.split("</style>", 1)[0]
            self.assertNotRegex(text, r'(?i)border-left\s*:|BorderThickness="[1-9]\d*,0,0,0"')
            for value in re.findall(r"#([0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3})\b", text):
                rgb = value[-6:].lower()
                channels = list(rgb) if len(rgb) == 3 else [rgb[:2], rgb[2:4], rgb[4:]]
                self.assertEqual(len(set(channels)), 1, (path, value))
                colors += 1
        self.assertGreater(colors, 30)


class CompanionTests(unittest.TestCase):
    def setUp(self):
        import shutil
        self.module = runpy.run_path(str(ROOT / "scripts/package-chrome.py"))
        self.package = self.module["package"]
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        shutil.copyfile(ROOT / "Directory.Build.props", self.root / "Directory.Build.props")
        shutil.copytree(ROOT / "browser", self.root / "browser")
        self.output = self.root / "out"

    def test_exact_payload_and_checksum_match_desktop_staging(self):
        import zipfile
        (self.root / "browser/chrome/.env").write_text("never include me")
        (self.root / "browser/chrome/screenshot.png").write_bytes(b"not runtime data")
        self.module["stage_browser"](self.root, self.root / "app")
        target, digest = self.package(self.root, self.output)
        label = self.module["VERSION"]["label"](ET.parse(self.root / "Directory.Build.props").findtext(".//VersionPrefix"))
        self.assertEqual(target.name, f"ClipDrop_v{label}_chrome-companion.zip")
        self.assertEqual(target.with_suffix(".zip.sha256").read_text(), f"{digest}  {target.name}\n")
        self.assertEqual(digest, hashlib.sha256(target.read_bytes()).hexdigest())
        with zipfile.ZipFile(target) as archive:
            self.assertIsNone(archive.testzip())
            self.assertCountEqual(archive.namelist(), ["CONNECT-CHROME.html", "chrome/manifest.json", "chrome/LICENSE",
                "chrome/popup.html", "chrome/popup.css", "chrome/popup.mjs", "chrome/downloads.mjs", "chrome/worker.mjs"])
            for name in archive.namelist():
                self.assertEqual(archive.read(name), (self.root / "app/browser" / name).read_bytes())
            self.assertFalse((self.root / "app/browser/chrome/.env").exists())

    def test_determinism_and_no_overwrite_even_for_checksum_collision(self):
        import os
        target, _ = self.package(self.root, self.output)
        data = target.read_bytes()
        os.utime(self.root / "browser/chrome/popup.html", (1234567890, 1234567890))
        duplicate, _ = self.package(self.root, self.root / "other")
        self.assertEqual(data, duplicate.read_bytes())
        with self.assertRaises(FileExistsError):
            self.package(self.root, self.output)
        self.assertEqual(data, target.read_bytes())
        target.unlink()
        checksum = target.with_suffix(".zip.sha256")
        checksum.write_bytes(b"previous")
        with self.assertRaises(FileExistsError):
            self.package(self.root, self.output)
        self.assertEqual(checksum.read_bytes(), b"previous")
        self.assertFalse(target.exists())

    def test_manifest_identity_label_and_permissions_are_checked_before_writes(self):
        import json
        path = self.root / "browser/chrome/manifest.json"
        original = json.loads(path.read_text(encoding="utf-8"))
        for change in ({"version": "0.1.0"}, {"version_name": "Stale"}, {"key": "YWJj"},
                       {"host_permissions": ["<all_urls>"]}, {"permissions": ["history"]},
                       {"action": {"default_popup": "wrong.html"}}, {"incognito": "spanning"}):
            path.write_text(json.dumps({**original, **change}), encoding="utf-8")
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.package(self.root, self.output)
        self.assertFalse(self.output.exists())

    def test_missing_or_empty_runtime_file_fails_closed(self):
        path = self.root / "browser/chrome/worker.mjs"
        path.write_bytes(b"")
        with self.assertRaises(ValueError):
            self.package(self.root, self.output)
        path.unlink()
        with self.assertRaises(ValueError):
            self.package(self.root, self.output)
        self.assertFalse(self.output.exists())

    def test_redirected_companion_input_is_rejected(self):
        path = self.root / "browser/chrome/popup.html"
        path.unlink()
        try:
            path.symlink_to(self.root / "Directory.Build.props")
        except OSError as exc:
            self.skipTest(str(exc))
        with self.assertRaises(ValueError):
            self.package(self.root, self.output)
        self.assertFalse(self.output.exists())

    def test_host_probe_is_legacy_readable_and_both_shells_are_gated(self):
        data = (ROOT / "scripts/test-browser-host.ps1").read_bytes()
        self.assertTrue(data.startswith(b"\xef\xbb\xbf") or data.isascii())
        script = data.decode("utf-8-sig")
        self.assertNotIn(".ArgumentList", script)
        self.assertNotIn("$PWD", script)
        self.assertIn("[IO.Path]::GetTempPath()", script)
        self.assertEqual(len(re.findall(r"\$pipe\.Write\(\$\w+, 0, \$\w+\.Length\)", script)), 2)
        ci = (ROOT / ".github/workflows/windows.yml").read_text(encoding="utf-8")
        for shell in ["powershell", "pwsh"]:
            self.assertRegex(ci, rf"shell: {shell}\s+run: \./scripts/test-browser-host\.ps1")

    def test_cleanup_rejects_modified_source_and_allows_missing_files(self):
        script = runpy.run_path(str(ROOT / "scripts/cleanup-r2.py"))
        script["cleanup"](self.root)
        for name in script["RETIRED"]:
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b"locally modified")
            with self.assertRaises(ValueError):
                script["cleanup"](self.root)
            self.assertEqual(path.read_bytes(), b"locally modified")
            path.unlink()

    def test_cleanup_preflights_both_paths_and_accepts_windows_line_endings(self):
        module = runpy.run_path(str(ROOT / "scripts/cleanup-r2.py"))
        retired = module["RETIRED"]
        files = [self.root / name for name in retired]
        for name, path in zip(retired, files):
            path.parent.mkdir(parents=True, exist_ok=True)
            retired[name] = hashlib.sha256(b"v1\n").hexdigest()
            path.write_bytes(b"v1\r\n")
        files[-1].write_bytes(b"customized")
        with self.assertRaises(ValueError):
            module["cleanup"](self.root)
        self.assertTrue(all(path.exists() for path in files))
        files[-1].write_bytes(b"v1\n")
        module["cleanup"](self.root)
        module["cleanup"](self.root)
        self.assertFalse(any(path.exists() for path in files))

    def test_round2_probes_do_not_inject_input_or_use_the_system_clipboard(self):
        probe = (ROOT / "tests/ClipDrop.Windows.Tests/Round2Probe.cs").read_text(encoding="utf-8")
        self.assertNotRegex(probe, r"SendInput|Clipboard\.|CopyFromScreen|DllImport|SendKeys")
        program = (ROOT / "tests/ClipDrop.Windows.Tests/Program.cs").read_text(encoding="utf-8")
        self.assertIn('if (args.Contains("--round2-only"))', program)
        self.assertIn("Round2Probe.Run(", program)

    def test_no_legacy_loader_or_colored_authoring_palette(self):
        for name in runpy.run_path(str(ROOT / "scripts/cleanup-r2.py"))["RETIRED"]:
            self.assertFalse((ROOT / name).exists(), "Run python -B scripts/cleanup-r2.py after applying the overlay")
        production = [*WINDOWS.rglob("*.xaml"), *WINDOWS.rglob("*.cs"), *WINDOWS.glob("*.csproj")]
        for path in production:
            if {"bin", "obj"}.intersection(path.parts):
                continue
            source = path.read_text(encoding="utf-8")
            self.assertNotRegex(source, r"(?i)EmojiGlyphs|seguiemj\.ttf")
            self.assertNotRegex(source, r"BorderThickness\s*=\s*new(?: Thickness)?\(\s*[1-9][\d.]*\s*,\s*0\s*,\s*0\s*,\s*0\s*\)")
        self.assertEqual(len(list((WINDOWS / "Assets/Glass").glob("*.png"))), 30)
        self.assertIn("ClipDrop.svg", (ROOT / "tools/brand_icon.py").read_text(encoding="utf-8"))
        self.assertNotRegex((ROOT / "browser/chrome/popup.css").read_text(encoding="utf-8"),
                            r"(?i)border-(left|inline-start)(?:-[a-z]+)?\s*:")
