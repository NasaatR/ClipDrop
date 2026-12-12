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
