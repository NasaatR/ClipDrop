"""Apply the two verified source deletions that an overlay ZIP cannot express."""
import hashlib
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
RETIRED = {
    "src/ClipDrop.Windows/Services/EmojiGlyphs.cs": "4794c6047c53eeb11a1faf472c38665f9de5320879a1a3fb2f1aa9f71e37ef9a",
    "tools/glass_icons.py": "c030478ddb449168b13bfc102784cd0ed8e005b3ff820eef6244e5ff9713b609",
}


def cleanup(root):
    pending = []
    for name, digest in RETIRED.items():
        path = root / name
        if path.is_symlink() or path.resolve() != path:
            raise ValueError(f"Redirected source path, kept {name}")
        if path.exists():
            data = path.read_bytes()
            if hashlib.sha256(data.replace(b"\r\n", b"\n")).hexdigest() != digest:
                raise ValueError(f"Local changes found, kept {name}. Review before removing it manually.")
            pending.append(path)
    for path in pending:
        path.unlink()
        print("Removed", path.relative_to(root))


if __name__ == "__main__":
    cleanup(ROOT)
