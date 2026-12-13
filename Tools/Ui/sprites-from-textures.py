"""Make the shipped pictures of the game's screens (Resources/VanillaOverlays/Sprites) again from the game's own textures, where
the ones shipped are too dark.

    python Tools/Ui/sprites-from-textures.py <the ripped project's Assets/Texture2D> [--write]

The Unity extractor read a texture back through a linear render target, so every colour came out as its linear value kept as if it
were the colour: a mid grey of 188 became 128, and Patreon's red (249,105,82) became (240,35,22). 1.8.3 took the small pictures
from the running game and so put 380 right without knowing; the 461 larger ones stayed dark in every preview until 2.0.0. The
extractor reads them as they are now.

A picture is made again only when the one shipped is plainly the dark copy of the texture its index entry names: what is already
right, and what cannot be told, is left alone and said. The size in pixels stays as it ships (the loader brings it back to the size
in the index), and so does the palette of 256 colours, so the download stays as it is.
"""
import glob
import io
import json
import os
import sys

import numpy as np
from PIL import Image

Image.MAX_IMAGE_PIXELS = None
FOLDER = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "SMSModForge", "Resources", "VanillaOverlays", "Sprites")


def linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def apart(a, b, solid):
    return np.abs(a[solid][:, :3] - b[solid][:, :3]).mean() * 255


def main():
    textures, write = sys.argv[1], "--write" in sys.argv
    made = right = before = after = 0
    untold = []
    for entry in json.load(open(os.path.join(FOLDER, "index.json"), encoding="utf-8-sig")):
        path = os.path.join(FOLDER, entry["file"])
        shipped = Image.open(path)
        now = np.asarray(shipped.convert("RGBA")).astype(float) / 255
        x, y, w, h = (round(v) for v in entry["textureRect"])
        best = None
        # A name two textures share is ripped with a number behind the second.
        for source in [os.path.join(textures, entry["texture"] + ".png")] + glob.glob(os.path.join(textures, glob.escape(entry["texture"]) + "_[0-9].png")):
            if not os.path.exists(source):
                continue
            whole = Image.open(source)
            if x + w > whole.width + 1 or y + h > whole.height + 1:
                continue
            cut = whole.convert("RGBA").crop((x, whole.height - y - h, x + w, whole.height - y))
            # Scaled with the alpha multiplied in, so its edges keep their colour.
            fresh = cut.convert("RGBa").resize(shipped.size, Image.LANCZOS).convert("RGBA")
            new = np.asarray(fresh).astype(float) / 255
            solid = (now[..., 3] > 0.9) & (new[..., 3] > 0.9)
            if solid.sum() < 20:
                solid = (now[..., 3] > 0.3) & (new[..., 3] > 0.3)
            if solid.sum() < 20:
                continue
            same, dark = apart(now, new, solid), apart(now, linear(new), solid)
            if best is None or min(same, dark) < min(best[0], best[1]):
                best = (same, dark, fresh)
        if best is None:
            untold.append(entry["file"])
            continue
        same, dark, fresh = best
        if same <= dark + 0.5:
            right += 1
            continue
        if dark > 15:
            untold.append(f"{entry['file']} ({same:.0f} from the texture, {dark:.0f} from its dark copy)")
            continue
        packed = io.BytesIO()
        fresh.quantize(256, method=Image.Quantize.FASTOCTREE).save(packed, "PNG", optimize=True)
        before += os.path.getsize(path)
        after += packed.tell()
        made += 1
        if write:
            with open(path, "wb") as f:
                f.write(packed.getvalue())
    print(f"{made} {'made again' if write else 'to make again'} ({before // 1024} KB -> {after // 1024} KB), {right} right as they are")
    print(f"{len(untold)} left, nothing to tell them by:")
    for name in untold:
        print("  " + name)


if __name__ == "__main__":
    main()
