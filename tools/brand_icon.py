"""Rebuild the Windows application resource from the canonical monochrome SVG.

Developer dependencies only: CairoSVG and Pillow. No second, hand-maintained palette.
"""
from io import BytesIO
from pathlib import Path

import cairosvg
from PIL import Image

ASSETS = Path(__file__).resolve().parents[1] / "src/ClipDrop.Windows/Assets"
SIZES = (16, 24, 32, 48, 64, 128, 256)


def main():
    source = (ASSETS / "ClipDrop.svg").read_bytes()
    png = cairosvg.svg2png(bytestring=source, output_width=1024, output_height=1024)
    image = Image.open(BytesIO(png)).convert("RGBA")
    r, g, b, _ = image.split()
    if not r.tobytes() == g.tobytes() == b.tobytes():
        raise ValueError("ClipDrop.svg must be monochrome")
    encoded = BytesIO()
    image.resize((256, 256), Image.Resampling.LANCZOS).save(
        encoded, format="ICO", sizes=[(s, s) for s in SIZES])
    encoded.seek(0)
    with Image.open(encoded) as result:
        for size in SIZES:
            r, g, b, _ = result.ico.getimage((size, size)).convert("RGBA").split()
            if not r.tobytes() == g.tobytes() == b.tobytes():
                raise ValueError(f"Non-neutral application icon at {size}px")
    (ASSETS / "ClipDrop.ico").write_bytes(encoded.getvalue())


if __name__ == "__main__":
    main()
