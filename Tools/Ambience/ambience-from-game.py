"""The game's seagulls, beach sound and weather, for the editor's place preview.

Reads the Debug bridge's dumps (particles-json / audio-json, see README.md) and the game's own assets, and writes
into the editor's Resources/VanillaAmbience:

  systems.json   the eight particle systems, keyed by id, each as the bridge dumped it - except that the material's
                 `texture` names the picture FILE written beside it (null when the system draws none: see
                 `procedural` and `flat`)
  sounds.json    the five sounds, keyed by id: clip, file, length, volume, pitch, loop, group, spatialBlend,
                 rolloff, minDistance, maxDistance, listenerDistance
  <texture>.png  each picture a system's materials name (every texture property: the trail's dissolve picture too), whole
                 (a sheet of frames stays a sheet); each material's `textureFiles` maps its properties to the files
  <id>.ogg       each sound's clip (Vorbis, quality 6)

It is deterministic: a second run writes the same bytes.

  python -P Tools/Ambience/ambience-from-game.py <test copy> <dumps dir> <out dir>

  <test copy>  the game folder to read the assets from (the one that holds `Starmaker Story_Data`)
  <dumps dir>  the folder of the bridge's dump files (SMSModForge/Resources/VanillaAmbience/dumps)
  <out dir>    SMSModForge/Resources/VanillaAmbience
"""
import json
import os
import subprocess
import sys
import tempfile

import UnityPy

SYSTEMS = ["seagulls", "rainOutside", "snowOutside", "windOutside",
           "rainInside", "rainInsideDrops", "snowInside", "windInside",
           # The FX tab's game templates that are copies of other instances: vanilla:snow is the driving scene's
           # weather, vanilla:speedLines the car's wind trails. Measured 2026-12-01: each differs from the weather
           # systems above (rate, speed, shape; the car's bursts), so they are their own.
           "snowDriving", "windDriving", "windCar"]
SOUNDS = ["beach", "rainOutside", "rainInside", "snowOutside", "snowInside"]

# Textures whose shape is in the red channel only (the game's R_BC4 / R8 formats): the particle shader reads red as
# the shape. Written white with that channel as alpha, as the FX tab's pictures are (Tools/Fx).
SHAPE_IN_RED_FORMATS = {26, 63}  # R_BC4_UNorm, R8_UNorm (Unity's TextureFormat numbers: BC4 = 26, R8 = 63)


def slug(name):
    return "".join(c if c.isalnum() else "_" for c in name)


def read_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def write_json(path, value):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(value, f, indent=1, ensure_ascii=False)
        f.write("\n")


def main():
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    game, dumps, out = sys.argv[1:4]
    data_dir = os.path.join(game, "Starmaker Story_Data")
    if not os.path.isdir(data_dir):
        sys.exit("no Starmaker Story_Data in " + game)
    os.makedirs(out, exist_ok=True)

    systems = {i: read_json(os.path.join(dumps, "particles-json-" + i + ".json")) for i in SYSTEMS}
    audio = {i: read_json(os.path.join(dumps, "audio-json-" + i + ".json")) for i in SOUNDS}

    wanted_textures = {}
    for i, s in systems.items():
        for m in (s["renderer"].get("material"), s["renderer"].get("trailMaterial")):
            if m and m.get("texture"):
                wanted_textures[m["texture"]] = None
            # Every picture the material names (the inside drops' trail also has its dissolve's, _DissolveTex).
            for name in (m or {}).get("textures", {}).values():
                if name:
                    wanted_textures[name] = None
    wanted_clips = {a["clip"] for a in audio.values()}

    from PIL import Image
    env = UnityPy.load(data_dir)
    clips = {}
    for obj in env.objects:
        t = obj.type.name
        if t == "Texture2D":
            d = obj.read()
            if d.m_Name in wanted_textures and wanted_textures[d.m_Name] is None:
                im = d.image.convert("RGBA")
                shape_in_red = int(d.m_TextureFormat) in SHAPE_IN_RED_FORMATS
                if shape_in_red:
                    r = d.image.convert("RGBA").getchannel("R")
                    im = Image.merge("RGBA", (Image.new("L", im.size, 255),) * 3 + (r,))
                file = slug(d.m_Name) + ".png"
                im.save(os.path.join(out, file))
                wanted_textures[d.m_Name] = (file, shape_in_red, im.size)
        elif t == "AudioClip":
            d = obj.read()
            if d.m_Name in wanted_clips and d.m_Name not in clips:
                samples = d.samples
                if len(samples) != 1:
                    sys.exit("clip %r gave %d files" % (d.m_Name, len(samples)))
                clips[d.m_Name] = next(iter(samples.values()))

    missing = [n for n, v in wanted_textures.items() if v is None] + [c for c in wanted_clips if c not in clips]
    if missing:
        sys.exit("not in the game's assets: " + ", ".join(sorted(missing)))

    # systems.json: the material's texture is the file, the game's own name kept as textureName.
    for i in SYSTEMS:
        s = systems[i]
        for key in ("material", "trailMaterial"):
            m = s["renderer"].get(key)
            if not m:
                continue
            name = m.get("texture")
            m["textureName"] = name
            m["textureFiles"] = {prop: wanted_textures[tex][0] for prop, tex in sorted(m.get("textures", {}).items()) if tex}
            # How the game reads the picture (the editor samples it the same way): a dump from a bridge older than these
            # fields would ship without them, so it is refused.
            if name and (m.get("textureFilter") is None or m.get("textureMipmaps") is None or "properties" not in m):
                sys.exit("%s %s: the dump has no textureFilter/textureMipmaps/properties - dump it again with the current bridge" % (i, key))
            if name:
                file, shape_in_red, size = wanted_textures[name]
                m["texture"] = file
                m["textureShapeInRed"] = shape_in_red
                m["textureSize"] = list(size)
            else:
                shader = m.get("shader") or ""
                m["procedural"] = "Procedural" in shader
                m["flat"] = "Procedural" not in shader
    write_json(os.path.join(out, "systems.json"), {i: systems[i] for i in SYSTEMS})

    # sounds.json, and each clip as Vorbis.
    sounds = {}
    for i in SOUNDS:
        a = audio[i]
        file = i + ".ogg"
        with tempfile.TemporaryDirectory() as tmp:
            wav = os.path.join(tmp, "clip.wav")
            with open(wav, "wb") as f:
                f.write(clips[a["clip"]])
            # bitexact, no tags: the same bytes every run (the muxer's stream serial is otherwise random).
            subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-i", wav, "-map_metadata", "-1",
                            "-c:a", "libvorbis", "-q:a", "6", "-fflags", "+bitexact", "-flags:a", "+bitexact",
                            os.path.join(out, file)], check=True)
        sounds[i] = {
            "clip": a["clip"], "file": file, "length": a["length"], "volume": a["volume"], "pitch": a["pitch"],
            "loop": a["loop"], "group": a["group"], "spatialBlend": a["spatialBlend"], "rolloff": a["rolloff"],
            "minDistance": a["minDistance"], "maxDistance": a["maxDistance"], "listenerDistance": a["listenerDistance"],
        }
    write_json(os.path.join(out, "sounds.json"), sounds)
    print("systems.json (%d), sounds.json (%d), %d pictures, %d clips in %s"
          % (len(SYSTEMS), len(SOUNDS), len(wanted_textures), len(SOUNDS), os.path.normpath(out)))


main()
