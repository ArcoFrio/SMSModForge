"""Put right the shadows and outlines of the shipped game screens (Resources/VanillaOverlays/Surfaces) from the game's scenes.

    python Tools/Ui/effects-from-scene.py <folder with CoreGameScene.unity> [--write]

Until 2.0.0 the Unity extractor wrote one of the two for an object that has both (the outline: it asked for that first), and wrote
the ones the game has switched off. 263 of the game's objects have both - the icons of the PC's desktop among them, whose shadows the
wallpaper preview drew without. The extractor writes both now; this brings the files already extracted to the same without running
it again. Every object is found by its path and place among its siblings, and its name must be the one the file has.
"""
import glob
import json
import os
import re
import sys

SHADOW, OUTLINE = "1573420865", "-900027084"   # UnityEngine.UI's Shadow and Outline


def read(raw):
    """A file's numbers with a point kept as they are written: Python would write 0.00002 as 2e-05."""
    return json.loads(raw, parse_float=lambda s: "\x01" + s)


def text(surface):
    return re.sub(r'"\\u0001([^"]*)"', r"\1", json.dumps(surface, ensure_ascii=False, separators=(",", ":")))


def plain(effect):
    return effect and {**effect, "distance": [float(v[1:]) if isinstance(v, str) else v for v in effect["distance"]]}


class Scene:
    def __init__(self, path):
        text = open(path, encoding="utf-8", errors="replace").read()
        self.names, self.parts, self.rows, self.effects = {}, {}, {}, {}
        for block in re.split(r"^--- !u!", text, flags=re.M):
            head = re.match(r"(\d+) &(-?\d+)", block)
            if not head:
                continue
            kind, fid = head.groups()
            if kind == "1":
                name = re.search(r"^  m_Name: ?(.*)$", block, re.M).group(1)
                if name[:1] == '"':
                    name = json.loads(name)
                elif name[:1] == "'":
                    name = name[1:-1].replace("''", "'")
                self.names[fid] = name
                self.parts[fid] = re.findall(r"- component: \{fileID: (-?\d+)", block)
            elif kind in ("4", "224"):
                kids = re.search(r"m_Children:(.*?)\n  m_Father: \{fileID: (-?\d+)", block, re.S)
                self.rows[fid] = (re.search(r"m_GameObject: \{fileID: (-?\d+)", block).group(1),
                                  re.findall(r"fileID: (-?\d+)", kids.group(1)), kids.group(2))
            elif kind == "114" and "m_EffectColor" in block[:1500]:
                color = [float(v) for v in re.search(r"m_EffectColor: \{r: (.*?), g: (.*?), b: (.*?), a: (.*?)\}", block).groups()]
                away = [float(v) for v in re.search(r"m_EffectDistance: \{x: (.*?), y: (.*?)\}", block).groups()]
                self.effects[fid] = (
                    re.search(r"m_Script: \{fileID: (-?\d+)", block).group(1),
                    re.search(r"m_Enabled: (\d)", block).group(1) == "1",
                    {"color": "#" + "".join("%02X" % int(round(v * 255)) for v in color),
                     "distance": [int(v) if v == int(v) else v for v in away],
                     "useGraphicAlpha": re.search(r"m_UseGraphicAlpha: (\d)", block).group(1) == "1"})

    def name(self, row):
        return self.names[self.rows[row][0]]

    def children(self, row):
        return self.rows[row][1]

    def find(self, path):
        """Every row at a path: names may repeat."""
        first, *rest = path.split("/")
        at = [r for r, (_, _, up) in self.rows.items() if up == "0" and self.name(r) == first]
        for part in rest:
            at = [c for r in at for c in self.children(r) if self.name(c) == part]
        return at

    def effect(self, row, kind):
        for part in self.parts[self.rows[row][0]]:
            found = self.effects.get(part)
            if found and found[0] == kind and found[1]:
                return found[2]
        return None


def pairs(scene, row, node):
    """Each child in the file with its row in the scene, None when it has none. What TextMeshPro made for a text's second font while
    Unity was extracting ("New Game Object", under the text) is no object of the game's, and is passed over."""
    kids = scene.children(row)
    for c in node.get("children") or []:
        if c["siblingIndex"] < len(kids):
            yield c, kids[c["siblingIndex"]]
        elif c["name"] != "New Game Object":
            yield c, None


def same(scene, row, node):
    """The scene's object and the file's are one, all the way down."""
    return scene.name(row) == node["name"] and all(at is not None and same(scene, at, c) for c, at in pairs(scene, row, node))


def put(scene, row, node, where, told):
    for key, kind in (("shadow", SHADOW), ("outline", OUTLINE)):
        was, now = plain(node.get(key)), scene.effect(row, kind)
        if was == now:
            continue
        told.append((key, "added" if was is None else "taken off" if now is None else "changed", where, was, now))
        if now is None:
            del node[key]
        else:
            node[key] = now
    for c, at in pairs(scene, row, node):
        put(scene, at, c, where + "/" + c["name"], told)


def main():
    folder, write = sys.argv[1], "--write" in sys.argv
    here = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "SMSModForge", "Resources", "VanillaOverlays", "Surfaces")
    scenes, total = {}, {}
    for path in sorted(glob.glob(os.path.join(glob.escape(here), "*.json"))):
        raw = open(path, "rb").read().decode("utf-8")
        surface = read(raw)
        if text(surface) != raw.rstrip("\n"):
            sys.exit(os.path.basename(path) + ": would not be written back as it was")
        name = surface["scene"]
        if name not in scenes:
            scenes[name] = Scene(os.path.join(folder, name + ".unity"))
        found = [r for r in scenes[name].find(surface["path"]) if same(scenes[name], r, surface["root"])]
        if len(found) != 1:
            print(f"{os.path.basename(path)}: {len(found)} objects like it in {name} - left as it was")
            continue
        told = []
        put(scenes[name], found[0], surface["root"], "", told)
        for key, what, where, was, now in told:
            total[key, what] = total.get((key, what), 0) + 1
            if what == "changed" or what == "taken off":
                print(f"  {os.path.basename(path)} {where}: {key} {what} {was} -> {now}")
        if told and write:
            end = raw[len(raw.rstrip("\n")):]
            open(path, "wb").write((text(surface) + end).encode("utf-8"))
    print(total, "written" if write else "(nothing written)")


if __name__ == "__main__":
    main()
