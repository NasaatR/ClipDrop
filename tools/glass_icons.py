"""Render ClipDrop's glass icons. Requires Pillow and NumPy for authoring only."""
from math import cos, pi, sin
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

SIZE = 384
OUT = 256
GRID = SIZE / 100
Y, X = np.mgrid[0:SIZE, 0:SIZE].astype(np.float32) / GRID
DEST = Path(__file__).resolve().parents[1] / "src/ClipDrop.Windows/Assets/Glass"

BLUE = (12, 126, 255)
AZURE = (62, 156, 255)
CYAN = (15, 205, 255)
TEAL = (0, 231, 200)
GREEN = (31, 232, 113)
LIME = (146, 222, 43)
VIOLET = (164, 95, 255)
INDIGO = (109, 114, 255)
PINK = (255, 76, 171)
RED = (255, 45, 75)
CORAL = (255, 86, 100)
ORANGE = (255, 119, 9)
HOT_ORANGE = (255, 107, 3)
AMBER = (255, 166, 26)
GOLD = (255, 205, 38)

DISC_RADIUS = 9.3

def mask():
    return Image.new("L", (SIZE, SIZE))

def draw_shape(target, command, fill=255):
    draw = ImageDraw.Draw(target)
    mode, coords, *params = command
    box = tuple(round(value * GRID) for value in coords)
    if mode == "rect":
        draw.rounded_rectangle(box, round(params[0] * GRID), fill)
    elif mode == "ellipse":
        draw.ellipse(box, fill)
    elif mode == "polygon":
        draw.polygon(box, fill)
    elif mode == "line":
        width = params[0] * GRID
        draw.line(box, fill, round(width), joint="curve")
        radius = width / 2
        for position in range(0, len(box), 2):
            xx, yy = box[position:position + 2]
            draw.ellipse((xx-radius, yy-radius, xx+radius, yy+radius), fill)
    elif mode == "arc":
        start, end, width = params
        draw.arc(box, start, end, fill, round(width * GRID))
        ax, ay, bx, by = coords
        for angle in (start, end):
            a = angle * pi / 180
            xx = (ax+bx)/2 + ((bx-ax)/2-width/2)*cos(a)
            yy = (ay+by)/2 + ((by-ay)/2-width/2)*sin(a)
            dot(draw, xx, yy, width/2, fill)

def rect(a, b, c, d, radius=6):
    return ("rect", (a, b, c, d), radius)

def ellipse(a, b, c, d):
    return ("ellipse", (a, b, c, d))

def line(width, *points):
    return ("line", points, width)

def poly(*points):
    return ("polygon", points)

def arc(a, b, c, d, start, end, width=8):
    return ("arc", (a, b, c, d), start, end, width)

def dot(draw, x, y, radius, fill):
    draw.ellipse(tuple(round(v * GRID) for v in (x-radius, y-radius, x+radius, y+radius)), fill)

def stencil(additions, cuts=()):
    surface = mask()
    for command in additions:
        draw_shape(surface, command)
    for command in cuts:
        draw_shape(surface, command, 0)
    return surface

def light(x, y, sigma):
    return np.exp(-((X-x)**2+(Y-y)**2)/(2*sigma*sigma))

def image(rgb, alpha):
    plane = np.broadcast_to(rgb, (SIZE, SIZE, 3))
    pixels = np.dstack((plane, alpha))
    return Image.fromarray(np.clip(np.rint(pixels), 0, 255).astype(np.uint8))

def tint(values, lamp, intensity):
    return values[..., None] + lamp[..., None] * np.array(intensity)

def matte(surface, scatter, accent, depth, lift, warmth):
    coverage = np.asarray(surface).astype(np.float32)
    bevel = np.asarray(surface.filter(ImageFilter.GaussianBlur(2.3 * GRID))).astype(np.float32)
    edge = np.maximum(0, coverage - bevel) / 255
    upper = np.pad(coverage, ((3, 0), (1, 0)))[:SIZE, :SIZE]
    rim = np.maximum(0, coverage - upper) / 255
    base = (80 + lift - Y * .47 + light(27, 20, 27)*16 + edge*43 + rim*21) * depth
    # The glass sees a blurred emitter, without inheriting its sharp outer edge.
    glass = tint(base, scatter, accent * .38)
    if warmth:
        glass *= 1 - warmth + warmth * accent * (1.2 / 255)
    return image(glass, coverage)

def framed(outer, inner):
    return ([outer], [inner])

def gear():
    points = []
    for i in range(8):
        for offset, r in [(-22.5, 25), (-13, 25), (-11, 32), (11, 32), (13, 25)]:
            a = (i*45 + offset)*pi/180
            points += [50+cos(a)*r, 50+sin(a)*r]
    return ([poly(*points)], [ellipse(39,39,61,61)])

def folder():
    return [([rect(18, 29, 58, 47, 6), rect(18, 38, 82, 73, 6)], []),
            ([rect(19, 47, 81, 75, 6)], [])]

def page():
    return ([poly(31, 20, 60, 20, 75, 35, 75, 79, 26, 79, 26, 25)],
            [poly(61, 23, 72, 35, 61, 35)])

def clipboard():
    return [framed(rect(24, 26, 76, 80, 8), rect(33, 36, 67, 71, 3)),
            ([rect(38, 19, 62, 35, 6)], [])]

def pin():
    return ([line(7,50,55,50,76), rect(30,44,70,57,6), rect(40,24,60,51,5), rect(34,22,66,32,5)], [])

# Place each emitter on a silhouette edge; part of the circle is always underneath.
ICONS = {
    "Save": (BLUE, (24, 33), [([rect(23,18,80,81,6)],
        [poly(64,17,81,17,81,34),rect(34,24,63,42,2),rect(34,61,69,74,3)])]),
    "Settings": (VIOLET, (68, 25), [gear()]),
    "Library": (CYAN, (53, 24), [([rect(24,26,38,74,4),rect(44,24,58,74,4),poly(62,27,73,24,84,71,72,74)], [])]),
    "Link": (TEAL, (68, 29), [([line(10,48,43,60,31,71,31,77,40,65,53),
        line(10,52,57,40,69,29,69,23,60,35,47),line(8,41,59,59,41)], [])]),
    "Pin": (GREEN, (58, 22), [pin()]),
    "Close": (CORAL, (69, 27), [([line(12,31,31,69,69),line(12,69,31,31,69)], [])]),
    "Plus": (LIME, (75, 48), [([line(12,50,25,50,75),line(12,25,50,74,50)], [])]),
    "Paste": (INDIGO, (55, 21), clipboard()+[([line(8,42,53,58,53),line(8,42,65,55,65)], [])]),
    "Copy": (AZURE, (71, 33), [([line(9,55,23,25,23,25,63)], []),
        framed(rect(37,33,77,78,7),rect(47,42,67,69,3))]),
    "Edit": (GOLD, (69, 31), [([line(13,34,66,68,32),poly(26,76,28,62,40,73)], [])]),
    "Trash": (RED, (66, 29), [([poly(28,40,72,40,67,78,33,78)], [line(5,43,50,44,66),line(5,57,50,56,66)]),
        ([line(8,24,33,76,33),line(7,41,32,41,23,59,23,59,32)], [])]),
    "Text": (GOLD, (33, 26), [([line(9,27,29,73,29),line(10,50,30,50,71),line(8,39,72,61,72)], [])]),
    "Image": (PINK, (63, 34), [framed(rect(19,24,81,76,9),rect(28,33,72,67,3)),
        ([poly(27,69,43,49,52,59,62,48,75,69)], [])]),
    "File": (AZURE, (67, 28), [page()]),
    "Folder": (AMBER, (43, 29), folder()),
    "Clipboard": (VIOLET, (43, 24), clipboard()+[([line(9,42,54,58,54)], [])]),
    "Video": (GREEN, (76, 39), [([rect(19,33,62,69,8),poly(61,43,79,34,83,37,83,65,79,68,61,58)], [])]),
    "Reveal": (CYAN, (70, 27), [([line(9,25,47,25,75,64,75,64,59),
        line(10,40,59,72,27),line(9,51,27,72,27,72,49)], [])]),
    "Restore": (TEAL, (32, 30), [([arc(21,23,79,80,218,539,9),line(8,25,27,25,44,42,44)], [])]),
    "Grip": (AZURE, (25, 48), [([line(8,24,50,76,50),line(8,37,36,23,50,37,64),line(8,63,36,77,50,63,64)], [])]),
    "Hide": (VIOLET, (70, 37), [([poly(16,50,29,34,44,28,56,28,71,34,84,50,71,66,56,72,44,72,29,66)],
        [ellipse(36,36,64,64)]), ([ellipse(45,45,55,55)], [])]),
    "Keep": (RED, (58, 22), [pin()]),
    "SaveBookmark": (BLUE, (60, 24), [([poly(29,25,71,25,71,78,50,64,29,78),rect(29,21,71,35,5)], [])]),
    "Select": (LIME, (68, 38), [framed(rect(21,21,79,79,9),rect(30,30,70,70,5)),
        ([line(9,36,51,46,61,67,39)], [])]),
    "Panels": (PINK, (66, 29), [([line(8,24,56,24,24,67,24)], []),
        framed(rect(33,34,79,78,8),rect(41,45,71,70,3)),
        ([line(5,56,44,56,70),line(5,41,57,71,57)], [])]),
    "Downloads": (ORANGE, (62, 36), [([rect(39,15,61,55,7),
        poly(41,44,25,44,22,48,23,53,47,80,50,82,53,80,77,53,78,48,75,44,59,44)], [])]),
    "DownloadsFolder": (HOT_ORANGE, (39, 31), [
        ([rect(16,34,50,54,6),rect(16,43,84,77,7)], [rect(45,47,55,62,2),poly(36,58,64,58,50,73)]),
        ([rect(17,49,83,78,7)], [rect(45,47,55,62,2),poly(36,58,64,58,50,73)])]),
    "ShowFolder": (HOT_ORANGE, (30, 30), [
        ([rect(16,33,49,53,6),rect(16,42,84,76,8)], []),
        ([rect(17,49,83,77,7)], []),
        ([line(9,51,59,75,35),line(8,60,35,76,35,76,49)], [])]),
    "Play": (GREEN, (65, 45), [([poly(34,23,77,50,34,77),line(6,34,24,34,76)], [])]),
    "Pause": (AMBER, (66, 23), [([rect(31,23,46,77,5),rect(55,23,70,77,5)], [])]),
}

def render(accent, position, layers, lift=0, disc_radius=DISC_RADIUS, warmth=0):
    x, y = position
    color = np.asarray(accent, dtype=np.float32)
    tile = stencil([rect(1.5, 1.5, 98.5, 98.5, 23)])
    inset = stencil([rect(2.3, 2.3, 97.7, 97.7, 22.2)])
    tile_coverage = np.asarray(tile) / 255
    rim = tile_coverage - np.asarray(inset)/255
    value = 8 + np.maximum(0, 1-Y/72)*8 + light(21,14,26)*7 + rim*(31-Y*.19)
    canvas = image(tint(value, light(x,y,17), color*.15), np.asarray(tile))
    surfaces = [stencil(*layer) for layer in layers]

    for surface in surfaces:
        shadow = surface.filter(ImageFilter.GaussianBlur(2.6*GRID))
        canvas.alpha_composite(image((0,0,0), np.asarray(shadow)*.43), (0, round(1.6*GRID)))

    # Emit from between the tile and the foreground panels.
    disc = mask()
    dot(ImageDraw.Draw(disc), x, y, disc_radius, 255)
    disc_alpha = np.asarray(disc)
    foreground = np.maximum.reduce([np.asarray(surface) for surface in surfaces])
    covered = (foreground > 127) & (disc_alpha > 127)
    ratio = np.count_nonzero(covered) / np.count_nonzero(disc_alpha)
    if not .18 < ratio < .83:
        raise ValueError(f"Emitter at {position} is {ratio:.0%} behind glass")
    canvas.alpha_composite(image(color, disc_alpha))
    scattered = np.asarray(disc.filter(ImageFilter.GaussianBlur(5.1*GRID))) / 255
    scatter = np.minimum(1, scattered * .94 + light(x, y, 16)*.33)
    for i, surface in enumerate(surfaces):
        canvas.alpha_composite(matte(surface, scatter, color, .84 if i+1 < len(surfaces) else 1.0, lift, warmth))
    return canvas.resize((OUT, OUT), Image.Resampling.LANCZOS)

def main():
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--preview", type=Path)
    parser.add_argument("--only", nargs="+", choices=tuple(ICONS), help="Render selected roles without rebuilding the Windows app icon")
    args = parser.parse_args()
    DEST.mkdir(parents=True, exist_ok=True)
    assets = {}
    for key in args.only or ICONS:
        values = ICONS[key]
        style = {"lift": 32, "disc_radius": 11} if key in ("Save", "Downloads") else {}
        if key in ("DownloadsFolder", "ShowFolder"):
            style = {"lift": 46, "disc_radius": 11, "warmth": .85}
        try:
            icon = render(*values, **style)
        except ValueError as error:
            raise ValueError(f"{key}: {error}") from error
        assets[key] = icon
        icon.save(DEST / f"{key}.png", optimize=True)
    if not args.only:
        assets["Save"].save(DEST.parent / "ClipDrop.ico", sizes=[(n,n) for n in (16,24,32,48,64,128,256)])
    if args.preview:
        if tuple(assets) == ("Save", "Downloads", "DownloadsFolder", "ShowFolder"):
            labels = ("Save Clipboard", "Downloads · Arrow", "Downloads · Folder", "Show in Explorer")
            sheet = Image.new("RGBA", (874, 315), "#08090b")
            d = ImageDraw.Draw(sheet)
            d.text((24, 18), "ClipDrop", fill="#e2e4eb", font=ImageFont.truetype("DejaVuSans.ttf", 22))
            font = ImageFont.truetype("DejaVuSans.ttf", 14)
            for column, (icon, label) in enumerate(zip(assets.values(), labels)):
                x = 24 + column*216
                sheet.alpha_composite(icon.resize((138,138), Image.Resampling.LANCZOS), (x,62))
                d.text((x, 216), label, fill="#e2e4eb", font=font)
                for offset, size in ((0,16), (51,24), (103,32)):
                    left = x + offset
                    sheet.alpha_composite(icon.resize((size,size), Image.Resampling.LANCZOS), (left,272-size))
                    d.text((left, 281), f"{size} px", fill="#a1a8b7", font=font)
        else:
            columns = min(len(assets), 7)
            rows = (len(assets) + columns-1)//columns
            sheet = Image.new("RGBA", (50+columns*130, 93+rows*143), "#08090b")
            d = ImageDraw.Draw(sheet)
            font = ImageFont.truetype("DejaVuSans.ttf", 15)
            d.text((27, 20), "ClipDrop   /   Frosted glass icons", fill="#e2e4eb", font=ImageFont.truetype("DejaVuSans.ttf", 24))
            for index, (key, icon) in enumerate(assets.items()):
                x, y = 32+(index%columns)*130, 77+(index//columns)*143
                sheet.alpha_composite(icon.resize((84,84), Image.Resampling.LANCZOS), (x,y))
                sheet.alpha_composite(icon.resize((16,16), Image.Resampling.LANCZOS), (x+90,y+66))
                d.text((x+42, y+94), key, anchor="mt", fill="#bfc4d0", font=font)
        args.preview.parent.mkdir(parents=True, exist_ok=True)
        sheet.convert("RGB").save(args.preview, optimize=True)

if __name__ == "__main__":
    main()
