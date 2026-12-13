"""Adds to the vanilla level catalog where each level sprite lies in the picture it is cut from (2.0.0).

A pack can give one of the game's objects a picture of its own (one of its people, GameObjectDef.Sprite on a bound
object). A picture made from the game's own file is the size of that file, 256 or 512 square for most people, while the
catalog - and the art that comes with ModForge - knows only the part of it that is drawn (AssetRipper gives a sprite's
rect without the empty margins round it). Without the file's size such a picture would be fitted to the person's
height, margins and all, and the person would come out smaller than the game's. Shared/PictureFit lays it over the file
instead, in the editor's preview as in the game, and this is the size it needs.

    python Tools/Scenes/level-sprite-files.py SMSModForge/Resources/VanillaLevelArt/vanilla_levels.json "<extract>/Assets"

Written as "file": [width, height, x, y] (pixels; x, y the rect's bottom-left corner in the file), after "pixelSize"
and "pivot" on the same line, and only where the rect is not the whole file, so nothing else in the catalog moves.
Run again, it changes nothing. The catalog with the small pictures (Resources/VanillaArtThumbs/VanillaLevelArt) is the
same file: run it on both.
"""
from __future__ import annotations

import re
import struct
import sys
from pathlib import Path

RECT = re.compile(r"m_Rect:\s+serializedVersion: \d+\s+x: ([-\d.eE]+)\s+y: ([-\d.eE]+)\s+width: ([-\d.eE]+)\s+height: ([-\d.eE]+)")
TEXTURE = re.compile(r"\n    texture: \{fileID: \d+, guid: ([0-9a-f]{32})")
RENDERER = re.compile(r'("spriteRenderer": \{ "sprite": "((?:[^"\\]|\\.)*)".*?"pixelSize": \[(\d+), (\d+)\](?:, "pivot": \[[^\]]*\])?)( \})')


def png_size(path: Path) -> tuple[int, int] | None:
    with path.open("rb") as f:
        head = f.read(24)
    return struct.unpack(">II", head[16:24]) if head[:8] == b"\x89PNG\r\n\x1a\n" else None


def main(catalog: Path, assets: Path) -> int:
    pictures: dict[str, Path] = {}
    for meta in assets.rglob("*.png.meta"):
        m = re.search(r"guid: ([0-9a-f]{32})", meta.read_text(encoding="utf-8", errors="replace"))
        if m:
            pictures[m.group(1)] = meta.with_suffix("")
    files: dict[tuple[str, int, int], tuple[int, int, int, int] | None] = {}
    unknown: set[str] = set()

    # Two sprites whose names differ only in case ("Beach1", the level's; "beach1", a person) are told apart in the
    # export by a number: the one meant is the one of the size the catalog gives.
    numbered: dict[str, list[Path]] = {}
    for f in (assets / "Sprite").glob("*.asset"):
        for key in {f.stem.lower(), re.sub(r"_\d+$", "", f.stem).lower()}:
            numbered.setdefault(key, []).append(f)

    def file_of(name: str, w: int, h: int):
        key = (name, w, h)
        if key not in files:
            files[key] = None
            for f in sorted(numbered.get(name.lower(), []), key=lambda f: (f.stem != name, f.stem)):
                text = f.read_text(encoding="utf-8", errors="replace")
                rect, texture = RECT.search(text), TEXTURE.search(text)
                if not rect or abs(float(rect.group(3)) - w) > 1 or abs(float(rect.group(4)) - h) > 1:
                    continue
                png = pictures.get(texture.group(1)) if texture else None
                size = png_size(png) if png and png.is_file() else None
                if size:
                    files[key] = (size[0], size[1], round(float(rect.group(1))), round(float(rect.group(2))))
                    break
            else:
                unknown.add(name)
        return files[key]

    raw = catalog.read_bytes()
    eol = "\r\n" if b"\r\n" in raw else "\n"           # written back with the file's own line endings
    text = raw.decode("utf-8").replace("\r\n", "\n")
    added = 0

    def put(m: re.Match) -> str:
        nonlocal added
        head, name, w, h, tail = m.group(1), m.group(2), int(m.group(3)), int(m.group(4)), m.group(5)
        f = file_of(name.encode().decode("unicode_escape") if "\\" in name else name, w, h)
        if f is None or (f[0] - w <= 1 and f[1] - h <= 1):
            return m.group(0)
        added += 1
        return f'{head}, "file": [{f[0]}, {f[1]}, {f[2]}, {f[3]}]{tail}'

    # A line written before (with its file already) is left as it is: the pattern needs the size or the pivot right before " }".
    out = RENDERER.sub(put, text)
    if out != text:
        catalog.write_bytes(out.replace("\n", eol).encode("utf-8"))
    print(f"files added: {added} renderers of {sum(v is not None for v in files.values())} sprites known; "
          f"not found in the export: {len(unknown)} {sorted(unknown)[:12]}")
    return 0


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    sys.exit(main(Path(sys.argv[1]), Path(sys.argv[2])))
