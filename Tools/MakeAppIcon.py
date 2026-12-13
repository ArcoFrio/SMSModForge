"""ModForge's logo: the editor's icon, its 512 px picture, and the release picture posted on Discord.

The logo (2026-12-08, the author's pick of four drafts): Starmaker's faceted pink and purple star made on a steel
anvil, sparks flying, in a navy outline with a white rim round the whole - so it stands out on a dark taskbar, a light
one and any wallpaper. Before it the icon was a girl in a hard hat and the release picture a gear "C" with "FORGE",
and neither appeared with the other; now the icon, the start page and the release picture are one mark.

What it writes
--------------
    python Tools/MakeAppIcon.py
        SMSModForge/Resources/SMSModForge.ico   the editor's icon (and the installer's)
        SMSModForge/Resources/SMSModForge.png   the 512 px logo, shown on the start page

    python Tools/MakeAppIcon.py --release 2.0.0 [--out picture.png]
        the release picture for that version, by default "..\\Discord posts\\posts\\ModForge <version>.png"

Why each size is drawn, not shrunk
----------------------------------
A .ico is a container: Windows asks it for a size and draws the closest. At 32 px and below a shrunk logo is mush -
the sparks are a pixel each and the outline smears - so the small sizes are drawn on their own: no sparks, a bigger
star, a thicker outline and rim. Every mark is drawn on a canvas with room all round, measured, and fitted into its
size with whole pixels clear on every side (the first drafts cut the star's tip at the top), and that is checked.

Encoding: 32-bit bitmap frames (with their mask) under 256, PNG at 256. Drafts with PNG frames at every size showed a
blank page on the author's desktop after a restart; this layout showed the icon (2026-12-08).

Needs Pillow, numpy and scipy. The fonts of the release picture are Windows' own (Segoe UI).
"""

import argparse
import io
import math
import os
import struct
import sys

try:
    import numpy as np
    from PIL import Image, ImageDraw, ImageFilter, ImageFont
    from scipy.ndimage import distance_transform_edt
except ImportError:
    sys.exit("Pillow, numpy and scipy are needed: python -m pip install Pillow numpy scipy")

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
ICO = os.path.join(REPO, "SMSModForge", "Resources", "SMSModForge.ico")
PNG = os.path.join(REPO, "SMSModForge", "Resources", "SMSModForge.png")
POSTS = os.path.join(os.path.dirname(REPO), "Discord posts", "posts")

# Every size Windows asks for: 16 title bar, 20/24/40 at 125-250 % scaling, 32 taskbar, 48 desktop and Alt-Tab,
# 64/96/128 their high-DPI forms, 256 extra-large icons and the properties dialog.
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
SMALL = 32          # at and below this: no sparks, thicker lines

WORK = 1024         # the mark's own size while it is drawn
ROOM = 0.35         # room round it on its canvas, as a share of WORK

NAVY = (30, 24, 76)
PINK = (240, 78, 146)
MAGENTA = (200, 50, 140)
PURPLE = (118, 48, 156)
DEEP = (70, 32, 112)
GOLD = (255, 204, 84)
RIM = (255, 255, 255)


def star(cx, cy, R, r, rot=-90.0):
    outer, inner = [], []
    for i in range(5):
        a = math.radians(rot + i * 72)
        outer.append((cx + R * math.cos(a), cy + R * math.sin(a)))
        b = math.radians(rot + i * 72 + 36)
        inner.append((cx + r * math.cos(b), cy + r * math.sin(b)))
    return outer, inner


def faceted(d, m, cx, cy, R, r):
    """The game's star: each arm cut along its ridge, the arms facing the top left lit."""
    outer, inner = star(cx, cy, R, r)
    for i in range(5):
        left = [(cx, cy), inner[i - 1], outer[i]]
        right = [(cx, cy), outer[i], inner[i]]
        ang = math.degrees(math.atan2(outer[i][1] - cy, outer[i][0] - cx))
        if -150 < ang < 0:
            d.polygon(left, fill=PINK + (255,)); d.polygon(right, fill=PURPLE + (255,))
        else:
            d.polygon(left, fill=MAGENTA + (255,)); d.polygon(right, fill=DEEP + (255,))
    m.polygon([p for pair in zip(outer, inner) for p in pair], fill=255)


def sparkle(d, cx, cy, s, colour, thin=0.24):
    pts = []
    for i in range(8):
        a = math.radians(-90 + i * 45)
        rad = s if i % 2 == 0 else s * thin
        pts.append((cx + rad * math.cos(a), cy + rad * math.sin(a)))
    d.polygon(pts, fill=colour)


def anvil(d, m, ox, oy, S):
    """Steel lit from above: a bright face, the body going down to a cool blue-grey."""
    def P(x, y): return (ox + S * x, oy + S * y)
    y0, y1 = 0.70, 0.93
    body = [P(0.08, y0), P(0.92, y0), P(0.88, y0 + 0.07), P(0.66, y0 + 0.10), P(0.71, y1), P(0.29, y1),
            P(0.34, y0 + 0.10), P(0.20, y0 + 0.08)]
    d.polygon(body, fill=(150, 150, 204, 255))
    d.polygon([P(0.34, y0 + 0.10), P(0.66, y0 + 0.10), P(0.71, y1), P(0.29, y1)], fill=(116, 114, 178, 255))
    d.polygon([P(0.20, y0 + 0.08), P(0.34, y0 + 0.10), P(0.66, y0 + 0.10), P(0.88, y0 + 0.07), P(0.87, y0 + 0.08),
               P(0.66, y0 + 0.11), P(0.34, y0 + 0.11)], fill=(96, 92, 160, 255))
    d.polygon([P(0.08, y0), P(0.92, y0), P(0.895, y0 + 0.035), P(0.105, y0 + 0.035)], fill=(226, 228, 250, 255))
    m.polygon(body, fill=255)


def mark(small):
    """The logo, cut to what is drawn: star, anvil (and sparks unless small), navy outline, white rim."""
    stroke, rim_w = (0.07, 0.05) if small else (0.055, 0.035)
    C = int(WORK * (1 + 2 * ROOM))
    o = WORK * ROOM
    fill = Image.new("RGBA", (C, C), (0, 0, 0, 0))
    mimg = Image.new("L", (C, C), 0)
    d, m = ImageDraw.Draw(fill), ImageDraw.Draw(mimg)
    S = WORK
    anvil(d, m, o, o, S)
    if small:
        faceted(d, m, o + S * 0.5, o + S * 0.41, S * 0.39, S * 0.39 * 0.5)
    else:
        faceted(d, m, o + S * 0.5, o + S * 0.43, S * 0.33, S * 0.33 * 0.47)
        for (x, y, s) in [(0.86, 0.17, 0.075), (0.14, 0.30, 0.05), (0.80, 0.50, 0.04)]:
            sparkle(d, o + S * x, o + S * y, S * s, GOLD + (255,), 0.24)
            m.ellipse([o + S * (x - s * 0.35), o + S * (y - s * 0.35), o + S * (x + s * 0.35), o + S * (y + s * 0.35)],
                      fill=255)
    dist = distance_transform_edt(~(np.array(mimg) > 127))
    out = Image.new("RGBA", (C, C), (0, 0, 0, 0))
    for colour, reach in ((RIM, stroke + rim_w), (NAVY, stroke)):
        layer = np.zeros((C, C, 4), np.uint8)
        layer[..., :3] = colour
        layer[..., 3] = (np.clip(reach * S + 0.5 - dist, 0, 1) * 255).astype(np.uint8)
        out.alpha_composite(Image.fromarray(layer, "RGBA"))
    out.alpha_composite(fill)
    box = out.getbbox()
    if not (box[0] > 0 and box[1] > 0 and box[2] < C and box[3] < C):
        sys.exit("the logo reached the edge of the canvas it is drawn on: give it more ROOM")
    return out.crop(box)


def fit(img, size, pad):
    """`img` as large as fits in `size` with `pad` (a share of size, at least one whole pixel) clear on every side."""
    edge = max(1, round(size * pad))
    room = size - 2 * edge
    k = room / max(img.width, img.height)
    w, h = min(room, max(1, round(img.width * k))), min(room, max(1, round(img.height * k)))
    out = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    out.alpha_composite(img.resize((w, h), Image.LANCZOS), (edge + (room - w) // 2, edge + (room - h) // 2))
    return out


def clear_pixels(im):
    box = im.getbbox()
    return min(box[0], box[1], im.width - box[2], im.height - box[3])


def icon(size, big=None, small=None):
    m = small if size <= SMALL else big
    return fit(m, size, 0.06 if size >= 32 else 0.03)


def dib(im):
    """A 32-bit bitmap frame as an .ico holds one: height doubled, rows bottom-up BGRA, then a 1-bit mask."""
    s = im.width
    px = np.array(im.convert("RGBA"))
    colour = px[::-1][..., [2, 1, 0, 3]].astype(np.uint8).tobytes()
    row = ((s + 31) // 32) * 4
    mask = bytearray(row * s)
    for y in range(s):
        src = px[s - 1 - y]
        for x in range(s):
            if src[x, 3] == 0:
                mask[y * row + x // 8] |= 0x80 >> (x % 8)      # 1 = transparent, for whatever still reads it
    header = struct.pack("<IiiHHIIiiII", 40, s, s * 2, 1, 32, 0, len(colour) + len(mask), 0, 0, 0, 0)
    return header + colour + bytes(mask)


def write_ico(path, frames):
    blobs = []
    for s in sorted(frames):
        if s >= 256:
            buf = io.BytesIO(); frames[s].save(buf, "PNG", optimize=True); blobs.append((s, buf.getvalue()))
        else:
            blobs.append((s, dib(frames[s])))
    out = bytearray(struct.pack("<HHH", 0, 1, len(blobs)))
    offset = 6 + 16 * len(blobs)
    for s, blob in blobs:
        out += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
    for _, blob in blobs:
        out += blob
    with open(path, "wb") as f:
        f.write(bytes(out))


def font(name, size):
    return ImageFont.truetype(os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts", name), size)


def release_picture(version, big):
    """The picture posted with a release: the logo, STARMAKER, ModForge and the version, on the night sky."""
    W, H = 1200, 600
    yy, xx = np.mgrid[0:H, 0:W]
    t = np.clip((xx / W) * 0.55 + (yy / H) * 0.45, 0, 1)
    g = np.zeros((H, W, 4), np.uint8)
    for k, (a, b) in enumerate(zip((22, 16, 48), (64, 24, 96))):
        g[..., k] = (a + (b - a) * t).astype(np.uint8)
    g[..., 3] = 255
    bg = Image.fromarray(g, "RGBA")
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse([100, 90, 520, 510], fill=(240, 78, 146, 110))
    bg.alpha_composite(glow.filter(ImageFilter.GaussianBlur(80)))
    rnd = np.random.default_rng(7)        # the same faint stars on every release
    sd = ImageDraw.Draw(bg)
    for _ in range(46):
        x, y, s = rnd.uniform(0, W), rnd.uniform(0, H), rnd.uniform(2, 6)
        sparkle(sd, x, y, s, (255, 255, 255, int(rnd.uniform(40, 120))), 0.3)
    logo = fit(big, 400, 0.02)
    bg.alpha_composite(logo, (110, 100))
    d = ImageDraw.Draw(bg)
    d.text((548, 214), "S T A R M A K E R", font=font("seguisb.ttf", 30), fill=(255, 160, 205, 255))
    d.text((540, 246), "ModForge", font=font("seguibl.ttf", 112), fill=(255, 255, 255, 255))
    d.text((548, 392), version, font=font("seguisb.ttf", 40), fill=(120, 220, 250, 255))
    return bg.convert("RGB")


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--release", metavar="VERSION", help="write the release picture for this version instead")
    ap.add_argument("--out", help="where the release picture goes")
    args = ap.parse_args()

    big, small = mark(False), mark(True)
    if args.release:
        out = args.out or os.path.join(POSTS, "ModForge %s.png" % args.release)
        os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
        release_picture(args.release, big).save(out, optimize=True)
        print("wrote", out)
        return

    frames = {s: icon(s, big, small) for s in SIZES}
    for s, im in frames.items():
        if clear_pixels(im) < 1:
            sys.exit("the %d px icon touches its edge" % s)
    write_ico(ICO, frames)
    print("wrote %s (%s px; clear pixels %s)" % (ICO, ", ".join(map(str, SIZES)),
                                                 ", ".join(str(clear_pixels(frames[s])) for s in SIZES)))
    fit(big, 512, 0.03).save(PNG, optimize=True)
    print("wrote", PNG)


if __name__ == "__main__":
    main()
