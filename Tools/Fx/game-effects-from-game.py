"""Every particle effect the game has in its scene, for the FX tab's list of vanilla effects (2.0.0, visual round 2).

Reads the Debug bridge's `particles-json-all` (every particle system, measured) and the game's own assets, and writes
into the editor's Resources/VanillaEffects:

  game-effects.json  "effects": one entry per effect - `path` (its topmost particle system, from the scene's root: what a
                     pack's change names), `word` (what it looks like, a text key under fx.game.word.), `systems` (that
                     system and every one under it, as the bridge measured them, without what is switched off);
                     "materials": the materials those systems draw with, by the names `systems` uses for them
  <texture>.png      each picture a system draws, whole (a sheet of frames stays a sheet)

It is deterministic: a second run writes the same bytes.

  python -P Tools/Fx/game-effects-from-game.py <test copy> <particles-json-all.jsonl> <out dir>

  <test copy>  the game folder to read the assets from (the one that holds `Starmaker Story_Data`)
  <dump>       the bridge's dump, taken with NO PACK in the test copy's Mods folder: a pack's own characters and changes
               are in the scene too, and a dump with the in-game suite's packs listed ninety systems the game does not
               have (its "drip" was one of them until 2.0.0)
  <out dir>    SMSModForge/Resources/VanillaEffects

Left out: what is not in the scene (the minigames make those as they go, so there is nothing to change when a pack loads),
and any character's effect whose bust the editor does not list - VanillaBusts says why some are not.
"""
import json
import os
import re
import sys

import UnityPy
from PIL import Image

# Textures whose shape is in the red channel only: see Tools/Ambience/ambience-from-game.py.
SHAPE_IN_RED_FORMATS = {26, 63}

# What an effect looks like, from its object's name, else from the picture it draws. First match wins.
BY_NAME = [
    (r"Rain Falling|Rain_Core", "rain"), (r"Snow Falling", "snow"), (r"Wind Trails", "wind"), (r"Firework", "fireworks"),
    (r"Sparks Rain", "sparks"), (r"Gas Leak", "gas"), (r"Water Ripples", "ripples"), (r"Fire Shield|Fire Plain|Flame|CFXR Fire", "fire"),
    (r"Electric Explosion", "explosion"), (r"Magic Explosion|EnemyDiesVFX", "explosion"), (r"Magic Poof|Lines Poof", "poof"),
    (r"Portal", "portal"), (r"Fight Ground", "fightCloud"), (r"Poison", "poisonCloud"), (r"Smoke", "smoke"), (r"Souls", "souls"),
    (r"Skull", "skulls"), (r"Aura", "aura"), (r"Resurrection Light|GodShine", "lightRays"), (r"LightGlow", "glow"),
    (r"Lightball", "orb"), (r"Iceball", "ice"), (r"Disintegrate", "ash"), (r"Loving|Racing_Hearts|Gift_Effect|Yeha", "hearts"),
    (r"Sparkles", "stars"), (r"Stun", "stars"), (r"Heal", "healing"), (r"Damage|Hit \+|HitVFX|/Hit/|/Hit$|/Miss$|HitEffect", "hit"),
    (r"EnemyEvade", "dodge"), (r"Enemy_Attacks", "attackRings"), (r"PowerupEffect", "powerUp"), (r"_AnnaHair", "hair"),
    (r"Hit_it/Ball|dancecursor", "trail"), (r"Camcorder", "recordingLight"), (r"Mood_Particle", "moodSparks"), (r"bubbles", "bubbles"), (r"LadyNoire", "bats"), (r"NyxaraLeaves", "electricity"), (r"RipPayout", "money"),
    (r"Squeeze|CumDrops|Cumspray|AnnaInShower|2_Bust_Manager/.*Particle System", "drops"),
    (r"_Winter(Village|Hotspring|Mountains)|WinterMountains", "snow"),
]
BY_TEXTURE = {
    "fogcloud1": "fog", "equip_icon_leaf": "leaves", "JapaneseFlowerParticle": "petals", "BirdFlapAnim": "birds", "BirdFlapAnim 1": "birds",
    "fx_dust1": "dust", "Default-Particle": "dust", "fx_glow1": "glow", "fx_glow2": "glow", "Icon_Gems_Glow": "glow",
    "StageFrame_06_FocusBackGlow": "glow", "Additive": "glow", "Particle Procedural Glow": "glow", "Image_Glow_Oval_02": "lightRays",
    "Button_Circle_01_White_Gradient": "drops", "Default-ParticleSystem": "dust", "cfxr water small splash stretch": "splash",
    "cfxr water foam": "spray", "cfxr stretch rain blur": "rain", "cfxr ww smoke bright": "smoke", "cfxr smoke cloud x4": "smoke",
    "cfxr smoke cloud x4 blurred": "smoke", "cfxr card heart": "hearts", "Heart": "hearts", "cfxr magic star": "stars",
    "cfxr star": "stars", "icon_skull": "skulls", "XPparticle": "stars", "cfxr electric small anim2 7x2": "electricity",
    "cfxr electric arcs fade x4": "electricity", "cfxr electric arc anim x4": "electricity", "fx_circle_line1": "attackRings",
}


def word_of(path, systems):
    for pattern, word in BY_NAME:
        if re.search(pattern, path):
            return word
    for s in systems:
        m = s["renderer"].get("material") or {}
        word = BY_TEXTURE.get(m.get("texture") or (m.get("shader") or "").split("/")[-1])
        if word:
            return word
    return "particles"


def slug(name):
    return "".join(c if c.isalnum() else "_" for c in name)


def curve(c):
    """A curve without what its form does not use."""
    mode, m = c["mode"], {}
    if mode != "Constant":
        m["mode"] = mode
    if mode == "Constant":
        m["constant"] = c["constant"]
    elif mode == "TwoConstants":
        m["constantMin"], m["constantMax"] = c["constantMin"], c["constantMax"]
        m["constant"] = c["constant"]
    else:
        m["multiplier"], m["keys"] = c["multiplier"], c["keys"]
        if c.get("keysMin"):
            m["keysMin"] = c["keysMin"]
    return m


def compact(v):
    if isinstance(v, dict):
        if "mode" in v and "constantMin" in v:
            return curve(v)
        return {k: compact(x) for k, x in v.items() if x is not None and not (isinstance(x, (dict, list)) and len(x) == 0)}
    if isinstance(v, list):
        return [compact(x) for x in v]
    if isinstance(v, float):
        r = float("%.6g" % v)
        return int(r) if r == int(r) and abs(r) < 1e9 else r
    return v


def read_system(o):
    """The fields the editor's player reads (GameParticleSystem), and nothing that is switched off."""
    t = o["transform"]
    out = {
        "path": o["path"], "gravity": o["gravity"],
        "transform": {k: t[k] for k in ("local", "localScale", "lossy", "rot", "world", "levelLocal") if t.get(k) is not None},
        "main": {k: v for k, v in o["main"].items()
                 if k not in ("startSizeX", "startSizeY", "startSizeZ") or o["main"].get("startSize3D")},
        "emission": o["emission"],
        "shape": o["shape"] if o["shape"].get("enabled") else {"enabled": False},
        "modules": {k: v for k, v in o["modules"].items() if v.get("enabled")},
        "renderer": {k: v for k, v in o["renderer"].items() if k not in ("material", "trailMaterial")},
    }
    return compact(out)


def lay_out(group):
    """A canvas nobody has opened yet is at scale nothing, and so is all it holds: those systems are given the size they
    have once it is laid out, a canvas of 1080 rows over the camera's 10.8 units."""
    top = group[0]
    if abs(top["transform"]["lossy"][0]) > 1e-6:
        return
    scales = {}
    for s in group:
        t = s["transform"]
        above = next((p for p in ("/".join(s["path"].split("/")[:i]) for i in range(s["path"].count("/"), 0, -1)) if p in scales), None)
        base, at = scales[above] if above else ([0.01] * 3, [0.0, 0.0, 0.0])
        t["lossy"] = [b * l for b, l in zip(base, t["localScale"])]
        t["world"] = [a + b * l for a, b, l in zip(at, base, t["local"])] if above else [0.0, 0.0, 0.0]
        scales[s["path"]] = (t["lossy"], t["world"])


def draws_nothing(m):
    """Whether a material without a picture draws nothing that can be told from here: words from a font (the comic "zap" of two
    explosions) and a graph's bars, which a plain square would stand in for."""
    return not m.get("texture") and re.search(r"Ubershader|Graphy", m.get("shader") or "") is not None


def read_material(m, trail, pictures):
    """A material: its picture's file and what says how it draws. Everything it names only for a trail, whose shader reads it."""
    keep = ("shader", "blend", "keywords", "textureFilter", "textureMipmaps", "tiling", "offset")
    out = {k: m[k] for k in keep if m.get(k) is not None}
    out["name"] = m["name"]
    out["floats"] = m.get("floats") or {}
    out["properties"] = {k: v for k, v in (m.get("properties") or {}).items()
                         if trail or k.startswith(("_CFXR_GLOW", "_CFXR_", "_Glow", "_Radius", "_Circle", "_Ring", "_Use", "_Cutoff", "_Color", "_Hdr", "_HDR"))
                         or "Procedural" in (m.get("shader") or "")}
    name = m.get("texture")
    if name:
        file, red, size = pictures[(name, tuple(m["textureSize"]))]
        out.update(texture=file, textureName=name, textureShapeInRed=red, textureSize=list(size))
    else:
        shader = m.get("shader") or ""
        out["procedural"] = "Procedural" in shader
        out["flat"] = "Procedural" not in shader
    if trail:
        out["textureFiles"] = {p: pictures[(i["name"], tuple(i["size"]))][0] for p, i in sorted((m.get("textureInfo") or {}).items())}
    return compact(out)


def main():
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    game, dump, out = sys.argv[1:4]
    data_dir = os.path.join(game, "Starmaker Story_Data")
    if not os.path.isdir(data_dir):
        sys.exit("no Starmaker Story_Data in " + game)
    here = os.path.dirname(os.path.abspath(__file__))
    with open(os.path.join(here, "..", "..", "Shared", "VanillaCastData.cs"), encoding="utf-8-sig") as f:
        busts = set(re.findall(r'"([^"]+)"', f.read()))

    with open(dump, encoding="utf-8") as f:
        systems = [json.loads(line) for line in f]
    failed = [s for s in systems if "main" not in s]
    if failed:
        sys.exit("%d systems the bridge could not read" % len(failed))
    scene = {}
    for s in systems:
        if s["inScene"] and not (s["path"].startswith("2_Bust_Manager/") and s["path"].split("/")[1] not in busts):
            if s["path"] in scene:
                sys.exit("two systems at " + s["path"])
            scene[s["path"]] = s

    # One effect = the topmost system and everything under it: what the plugin changes when a pack names that object.
    effects = {}
    for path in scene:
        parts = path.split("/")
        top = next("/".join(parts[:i]) for i in range(1, len(parts) + 1) if "/".join(parts[:i]) in scene)
        effects.setdefault(top, []).append(scene[path])

    wanted = {}
    for group in effects.values():
        for s in group:
            for key in ("material", "trailMaterial"):
                m = s["renderer"].get(key)
                if m and m.get("texture"):
                    wanted[(m["texture"], tuple(m["textureSize"]))] = None
                if m and key == "trailMaterial":
                    for i in (m.get("textureInfo") or {}).values():
                        wanted[(i["name"], tuple(i["size"]))] = None

    os.makedirs(out, exist_ok=True)
    names = {n for n, _ in wanted}
    files = {}
    for obj in UnityPy.load(data_dir).objects:
        if obj.type.name != "Texture2D":
            continue
        d = obj.read()
        key = (d.m_Name, (d.m_Width, d.m_Height))
        if d.m_Name not in names or key not in wanted or wanted[key] is not None:
            continue
        im = d.image.convert("RGBA")
        red = int(d.m_TextureFormat) in SHAPE_IN_RED_FORMATS
        if red:
            im = Image.merge("RGBA", (Image.new("L", im.size, 255),) * 3 + (im.getchannel("R"),))
        file = slug(d.m_Name) + ".png"
        if files.setdefault(file, key) != key:
            file = slug(d.m_Name) + "_%dx%d.png" % im.size
            files[file] = key
        im.save(os.path.join(out, file), optimize=True)
        wanted[key] = (file, red, im.size)
    missing = sorted(n for (n, _), v in wanted.items() if v is None)
    if missing:
        sys.exit("not in the game's assets: " + ", ".join(missing))

    materials, names_of = {}, {}

    def material(m, trail):
        if not m:
            return None
        made = read_material(m, trail, wanted)
        text = json.dumps(made, sort_keys=True)
        if text not in names_of:
            names_of[text] = "m%d" % len(materials)
            materials[names_of[text]] = made
        return names_of[text]

    listed = []
    for path in sorted(effects):
        group = sorted(effects[path], key=lambda s: (s["path"] != path, s["path"]))
        entry = {"path": path, "word": word_of(path, group), "systems": []}
        lay_out(group)
        for s in group:
            read = read_system(s)
            if s["renderer"].get("material") and draws_nothing(s["renderer"]["material"]) and not (s["modules"].get("trails") or {}).get("enabled"):
                read["renderer"]["enabled"] = False
            for key in ("material", "trailMaterial"):
                # A trail's material only where the system has trails on: most carry one they never draw.
                if key == "trailMaterial" and not (s["modules"].get("trails") or {}).get("enabled"):
                    continue
                name = material(s["renderer"].get(key), key == "trailMaterial")
                if name:
                    read["renderer"][key] = name
            entry["systems"].append(read)
        listed.append(entry)

    with open(os.path.join(out, "game-effects.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write('{\n"materials": {\n')
        f.write(",\n".join('"%s": %s' % (k, json.dumps(v, separators=(",", ":"), ensure_ascii=False)) for k, v in materials.items()))
        f.write('\n},\n"effects": [\n')
        f.write(",\n".join(json.dumps(e, separators=(",", ":"), ensure_ascii=False) for e in listed))
        f.write("\n]\n}\n")
    print("%d effects, %d systems, %d materials, %d pictures in %s" % (
        len(listed), sum(len(e["systems"]) for e in listed), len(materials), len(files), os.path.normpath(out)))


main()
