"""The World Map as the game draws and moves it, for the editor's Map tab preview.

Reads the game's own CoreGameScene (`level1`) and writes into the editor's Resources/VanillaMap:

  map.json     what the preview needs that the UI extraction does not hold:
                 picture   Core/Map_Big: where it sits under Core (position, scale) and its twelve parts, each with
                           its file, pixels per unit, pivot, local position and pixel size. They are SpriteRenderers,
                           not UI, so the UI extraction (VanillaUi) has their places but not their pictures.
                 scripts   the Game Creator instructions the map runs, decoded: each district button's click and
                           hover, each ring's opening (OnEnable) and each ring's Return. Every step names what it does
                           ("scale", "move", "turn", "alpha", "wait", "show", ...), its target, its value and its
                           transition (seconds, easing, whether the list waits for it).
                 rings     each of the game's ring buttons and the level its click travels to: the click sets the
                           global number `Upcoming-Level` to the level's number, matched here to the level catalog's
                           names ("14" -> "14_Beach").
  <part>.png   each part's sprite, as the game has it.

Unity keeps no type trees in a build, so the instructions are read from their bytes: a Game Creator list is a
SerializeReference registry (rid, class/namespace/assembly, fields), and each instruction's fields are read in the
order the game's GameCreator.Runtime.Core.dll declares them (checked with ilspycmd, 1.8E). Anything that does not
read as expected stops the run rather than writing a guess.

It is deterministic: a second run writes the same bytes.

  python -P Tools/Map/map-from-game.py <test copy> <level catalog> <out dir>

  <test copy>      the game folder to read (the one that holds `Starmaker Story_Data`)
  <level catalog>  SMSModForge/Resources/VanillaArtThumbs/VanillaLevelArt/vanilla_levels.json
  <out dir>        SMSModForge/Resources/VanillaMap
"""
import json
import os
import re
import struct
import sys

import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

EASINGS = [
    "Linear", "QuadIn", "QuadOut", "QuadInOut", "QuadOutIn", "CubicIn", "CubicOut", "CubicInOut", "CubicOutIn",
    "QuartIn", "QuartOut", "QuartInOut", "QuartOutIn", "QuintIn", "QuintOut", "QuintInOut", "QuintOutIn",
    "SineIn", "SineOut", "SineInOut", "SineOutIn", "ExpoIn", "ExpoOut", "ExpoInOut", "ExpoOutIn",
    "CircIn", "CircOut", "CircInOut", "CircOutIn", "ElasticIn", "ElasticOut", "ElasticInOut", "ElasticOutIn",
    "BackIn", "BackOut", "BackInOut", "BackOutIn", "BounceIn", "BounceOut", "BounceInOut", "BounceOutIn",
]


def fail(what):
    sys.exit("map-from-game: " + what)


# ── Reading Game Creator's SerializeReference registry ──────────────────────────────────────────────────────────

def framed_strings(raw):
    """Every Unity string in the bytes: an int32 length, the characters, padding to four."""
    found = []
    for p in range(0, len(raw) - 4, 4):
        n = struct.unpack_from('<i', raw, p)[0]
        if 1 <= n <= 200 and p + 4 + n <= len(raw):
            s = raw[p + 4:p + 4 + n]
            if all(32 <= b < 127 for b in s):
                found.append((p, n, s.decode('ascii')))
    return found


def aligned_end(p, n):
    return (p + 4 + n + 3) // 4 * 4


def registry(raw):
    """rid -> (class, data start, data end), in the order the registry lists them."""
    strs = framed_strings(raw)
    at = {p: (n, s) for p, n, s in strs}
    entries = []
    for p, n, s in strs:
        end = aligned_end(p, n)
        ns = at.get(end)
        if not ns or not ns[1].startswith('GameCreator.'):
            continue
        end2 = aligned_end(end, ns[0])
        asm = at.get(end2)
        if not asm or not asm[1].startswith('GameCreator.'):
            continue
        rid = struct.unpack_from('<q', raw, p - 8)[0]
        entries.append([rid, s, aligned_end(end2, asm[0]), None, p - 8])
    for i, e in enumerate(entries):
        e[3] = entries[i + 1][4] if i + 1 < len(entries) else len(raw)
    first = entries[0][4] if entries else len(raw)
    return {e[0]: (e[1], e[2], e[3]) for e in entries}, [e[0] for e in entries], first


class Reader:
    def __init__(self, raw, names):
        self.raw = raw
        self.names = names                     # path id -> object name, for references to the scene's objects
        self.reg, self.order, self.first = registry(raw)

    def ints(self, rid, count):
        _, start, _ = self.reg[rid]
        return list(struct.unpack_from('<' + 'i' * count, self.raw, start))

    def value(self, rid):
        """A getter's value, as plain data."""
        if rid not in self.reg:
            fail('a reference to nothing (rid %d)' % rid)
        cls, start, end = self.reg[rid]
        raw = self.raw
        if cls == 'GetDecimalDecimal':
            return struct.unpack_from('<d', raw, start)[0]
        if cls == 'GetBoolValue':
            return struct.unpack_from('<i', raw, start)[0] != 0
        if cls in ('GetScaleVector3', 'GetPositionVector3'):
            return [round(v, 5) for v in struct.unpack_from('<fff', raw, start)]
        if cls == 'GetRotationEuler':
            xyz = struct.unpack_from('<qqq', raw, start)
            return [self.value(r) for r in xyz]
        if cls in ('GetGameObjectTransform', 'GetGameObjectInstance'):
            file_id, path_id = struct.unpack_from('<iq', raw, start)
            if file_id != 0:
                fail('%s points outside the scene' % cls)
            return self.names.get(path_id) or fail('%s points at an unknown object %d' % (cls, path_id))
        if cls == 'GetGameObjectSelf':
            return 'self'
        if cls == 'GetGameObjectParent':
            inner = struct.unpack_from('<q', raw, start)[0]
            return 'parent of ' + self.value(inner)
        if cls == 'GetGameObjectGlobalName':
            strs = [s for p, n, s in framed_strings(raw[start:end]) if s not in ('game-object',)]
            return 'global ' + (strs[0] if strs else '?')
        if cls == 'GetStringString':
            strs = framed_strings(raw[start:end])
            return strs[0][2] if strs else ''
        return cls

    def setter(self, rid):
        """Where a setter writes: a global variable's name."""
        cls, start, end = self.reg[rid]
        strs = [s for p, n, s in framed_strings(self.raw[start:end]) if s not in ('game-object',)]
        return ('global ' + strs[0]) if strs else cls

    def transition(self, at):
        duration, easing, time, wait = struct.unpack_from('<fiii', self.raw, at)
        if not (0 <= duration < 60) or not (0 <= easing < len(EASINGS)) or wait not in (0, 1):
            fail('a transition that does not read as one')
        return {'seconds': round(duration, 5), 'easing': EASINGS[easing], 'waits': wait == 1}

    def listed(self):
        """The list's instructions in the order the game runs them: the list's own array of references, an int32
        count and that many int64 ids, which comes before the registry. The registry holds them in another order
        (by id): read in that order, a district's click remembered its part after lighting it and waited its second
        before zooming, where the game does the opposite (measured in the running game, 2026-12-10)."""
        ins = {rid for rid in self.order if self.reg[rid][0].startswith('Instruction')}
        if not ins:
            return []
        best = None
        for p in range(0, self.first - 4, 4):
            n = struct.unpack_from('<i', self.raw, p)[0]
            if not (1 <= n <= 200) or p + 4 + 8 * n > self.first:
                continue
            rids = list(struct.unpack_from('<' + 'q' * n, self.raw, p + 4))
            if len(set(rids)) == n and all(r in ins for r in rids) and (best is None or n > len(best)):
                best = rids
        if best is None or set(best) != ins:
            fail('the order of a list\'s instructions could not be read')
        return best

    def steps(self):
        """Every instruction in the list, in the order the game runs them, decoded."""
        out = []
        for rid in self.listed():
            cls, start, end = self.reg[rid]
            raw = self.raw
            enabled = struct.unpack_from('<i', raw, start + 4)[0]
            body = start + 8
            step = None
            if cls == 'InstructionTransformChangeScale':
                target, op, value = struct.unpack_from('<qiq', raw, body)
                step = {'do': 'scale', 'target': self.value(target), 'operation': op, 'to': self.value(value)}
                step.update(self.transition(body + 20))
            elif cls == 'InstructionTransformChangePosition':
                target, space, op, value = struct.unpack_from('<qiiq', raw, body)
                step = {'do': 'move', 'target': self.value(target), 'space': space, 'operation': op,
                        'to': self.value(value)}
                step.update(self.transition(body + 24))
            elif cls == 'InstructionTransformChangeRotation':
                target, space, op, value = struct.unpack_from('<qiiq', raw, body)
                step = {'do': 'turn', 'target': self.value(target), 'space': space, 'operation': op,
                        'to': self.value(value)}
                step.update(self.transition(body + 24))
            elif cls == 'InstructionUICanvasGroupAlpha':
                target, op, value = struct.unpack_from('<qiq', raw, body)
                step = {'do': 'alpha', 'target': self.value(target), 'operation': op, 'to': self.value(value)}
                step.update(self.transition(body + 20))
            elif cls == 'InstructionCommonTimeWait':
                seconds = struct.unpack_from('<q', raw, body)[0]
                step = {'do': 'wait', 'seconds': self.value(seconds)}
            elif cls == 'InstructionGameObjectSetActive':
                target, active = struct.unpack_from('<qq', raw, body)
                step = {'do': 'show' if self.value(active) else 'hide', 'target': self.value(target)}
            elif cls == 'InstructionUICanvasGroupInteractable':
                step = {'do': 'interactable'}
            elif cls == 'InstructionRendererChangeMaterialFloat':
                target, prop, op, value = struct.unpack_from('<qqiq', raw, body)
                step = {'do': 'material', 'target': self.value(target), 'property': self.value(prop),
                        'operation': op, 'to': self.value(value)}
                step.update(self.transition(body + 28))
            elif cls == 'InstructionGameObjectSetGameObject':
                setter, source = struct.unpack_from('<qq', raw, body)
                step = {'do': 'remember', 'into': self.setter(setter), 'value': self.value(source)}
            else:
                step = {'do': cls}
            if not enabled:
                step['disabled'] = True
            out.append(step)
        return out


# ── The scene ───────────────────────────────────────────────────────────────────────────────────────────────────

def comps(go):
    for c in go.m_Component:
        yield (c.component if hasattr(c, 'component') else c[1]).deref()


def transform_of(go):
    for o in comps(go):
        if o.type.name in ('RectTransform', 'Transform'):
            return o.read()
    fail('%s has no transform' % go.m_Name)


def children(go):
    return [c.deref().read().m_GameObject.read() for c in transform_of(go).m_Children]


def lists_of(go, names):
    """Each Game Creator list on the object, by what starts it: 'click', or the event's name."""
    out = {}
    for o in comps(go):
        if o.type.name != 'MonoBehaviour':
            continue
        raw = o.get_raw_data()
        reader = Reader(raw, names)
        if not reader.reg:
            continue
        kinds = [reader.reg[r][0] for r in reader.order]
        event = next((k for k in kinds if k.startswith('Event')), None)
        key = {'EventOnEnable': 'enable', 'EventUIOnHoverEnter': 'hoverEnter',
               'EventUIOnHoverExit': 'hoverExit', None: 'click'}.get(event, event)
        steps = reader.steps()
        if steps:
            # A second list started the same way (a ring button's own unlock check beside its showing) is kept
            # under a numbered key: what the preview plays is the first of each.
            n, k = 2, key
            while k in out:
                k = '%s#%d' % (key, n)
                n += 1
            out[k] = steps
        if key == 'click':
            i = raw.find(b'Upcoming-Level')
            if i >= 0:
                out['_raw'] = raw
    return out


def upcoming_level(raw):
    """The number a ring button's click sets `Upcoming-Level` to: the decimal right after that name."""
    reader = Reader(raw, {})
    order = reader.order
    for i, rid in enumerate(order):
        cls, start, end = reader.reg[rid]
        if cls == 'SetNumberGlobalName' and b'Upcoming-Level' in raw[start:end]:
            for later in order[i + 1:]:
                if reader.reg[later][0] == 'GetDecimalDecimal':
                    return reader.value(later)
    fail('a ring button whose click sets no Upcoming-Level')


# The keywords the map's material is drawn with, and the one variant of AllIn1SpriteShader they select. The editor
# draws the parts with a port of that variant's fragment program (Rendering/WorldMapMaterial.cs); a material switched to
# other effects would need another port, so it stops the run.
MAP_KEYWORDS = ['ALPHAOUTLINE_ON', 'DOODLE_ON', 'GRADIENT2COL_ON', 'GRADIENT_ON', 'GREYSCALEOUTLINE_ON', 'OUTBASE_ON',
                'OUTDIST_ON']


def sprite_mesh(sprite):
    mesh = MeshHandler(sprite.m_RD, sprite.object_reader.version)
    mesh.process()
    ppu = sprite.m_PixelsToUnits
    w, h = sprite.m_Rect.width, sprite.m_Rect.height
    px, py = sprite.m_Pivot.x * w, sprite.m_Pivot.y * h
    points = [[round(x * ppu + px, 3), round(y * ppu + py, 3)] for x, y, _z in mesh.m_Vertices]
    triangles = [[a, b, c] for sub in mesh.get_triangles() for a, b, c in sub]
    if not triangles:
        fail('%s has no mesh' % sprite.m_Name)
    return {'points': points, 'triangles': triangles}


def map_material(material, out_dir):
    """The values the map's shader variant reads, and its outline's noise texture written beside the parts."""
    keywords = sorted(getattr(material, 'm_ValidKeywords', None) or material.m_ShaderKeywords.split())
    if keywords != MAP_KEYWORDS:
        fail('the map material now uses %s' % keywords)
    props = material.m_SavedProperties
    floats = dict(props.m_Floats)
    colors = {k: [round(c.r, 5), round(c.g, 5), round(c.b, 5), round(c.a, 5)] for k, c in props.m_Colors}
    textures = dict(props.m_TexEnvs)
    noise = textures['_OutlineDistortTex']
    noise_tex = noise.m_Texture.read()
    noise_tex.image.save(os.path.join(out_dir, 'outline-distort.png'))
    f = lambda k: round(floats[k], 5)
    return {
        'shader': material.m_Shader.read().m_ParsedForm.m_Name, 'keywords': keywords,
        'color': colors['_Color'], 'alpha': f('_Alpha'),
        'gradient': {'blend': f('_GradBlend'), 'boostY': f('_GradBoostY'),
                     'top': colors['_GradTopLeftCol'], 'bottom': colors['_GradBotLeftCol']},
        'outline': {'color': colors['_OutlineColor'], 'alpha': f('_OutlineAlpha'), 'glow': f('_OutlineGlow'),
                    'width': f('_OutlineWidth'),
                    'distort': {'texture': 'outline-distort.png', 'amount': f('_OutlineDistortAmount'),
                                'speed': [f('_OutlineDistortTexXSpeed'), f('_OutlineDistortTexYSpeed')],
                                'scale': [round(noise.m_Scale.x, 5), round(noise.m_Scale.y, 5)],
                                'offset': [round(noise.m_Offset.x, 5), round(noise.m_Offset.y, 5)],
                                'filter': ['point', 'bilinear', 'trilinear'][noise_tex.m_TextureSettings.m_FilterMode],
                                'wrap': ['repeat', 'clamp', 'mirror', 'mirrorOnce'][noise_tex.m_TextureSettings.m_WrapU]}},
        'alphaOutline': {'color': colors['_AlphaOutlineColor'], 'glow': f('_AlphaOutlineGlow'),
                         'power': f('_AlphaOutlinePower'), 'minAlpha': f('_AlphaOutlineMinAlpha'),
                         'blend': f('_AlphaOutlineBlend')},
        'handDrawn': {'amount': f('_HandDrawnAmount'), 'speed': f('_HandDrawnSpeed')},
        'randomSeed': f('_RandomSeed'),
    }


def main():
    if len(sys.argv) != 4:
        fail(__doc__)
    game, catalog_path, out_dir = sys.argv[1:]
    data = os.path.join(game, 'Starmaker Story_Data')
    env = UnityPy.load(os.path.join(data, 'level1'))

    names, gos = {}, {}
    for obj in env.objects:
        if obj.type.name == 'GameObject':
            g = obj.read()
            names[obj.path_id] = g.m_Name
            gos.setdefault(g.m_Name, []).append(g)
        elif obj.type.name in ('RectTransform', 'Transform'):
            pass
    for obj in env.objects:
        if obj.type.name in ('RectTransform', 'Transform'):
            names[obj.path_id] = names.get(obj.read().m_GameObject.path_id, '')

    def one(name):
        found = gos.get(name, [])
        if len(found) != 1:
            fail('%d objects named %s' % (len(found), name))
        return found[0]

    with open(catalog_path, encoding='utf-8') as f:
        levels = [lv['goName'] for lv in json.load(f)['levels']]
    by_number = {}
    for name in levels:
        m = re.match(r'(\d+)_', name)
        if m:
            by_number.setdefault(int(m.group(1)), []).append(name)

    os.makedirs(out_dir, exist_ok=True)

    # The picture.
    big = one('Map_Big')
    t = transform_of(big)
    picture = {'position': [round(t.m_LocalPosition.x, 5), round(t.m_LocalPosition.y, 5)],
               'scale': [round(t.m_LocalScale.x, 5), round(t.m_LocalScale.y, 5)], 'parts': []}
    materials = set()
    for part in children(big):
        pt = transform_of(part)
        renderer = next((o.read() for o in comps(part) if o.type.name == 'SpriteRenderer'), None)
        if renderer is None:
            fail('%s draws nothing' % part.m_Name)
        sprite = renderer.m_Sprite.read()
        file = re.sub(r'[^A-Za-z0-9]+', '_', part.m_Name).strip('_') + '.png'
        sprite.image.save(os.path.join(out_dir, file))
        rect = sprite.m_Rect
        texture = sprite.m_RD.texture.read()
        material = renderer.m_Materials[0].read() if renderer.m_Materials else None
        if material is None or material.m_Name != 'MapMaterial':
            fail('%s is not drawn with the map material' % part.m_Name)
        materials.add(renderer.m_Materials[0].path_id)
        picture['parts'].append({
            'name': part.m_Name, 'file': file, 'sprite': sprite.m_Name,
            'pixelsPerUnit': round(sprite.m_PixelsToUnits, 5),
            'pivot': [round(sprite.m_Pivot.x, 5), round(sprite.m_Pivot.y, 5)],
            'position': [round(pt.m_LocalPosition.x, 5), round(pt.m_LocalPosition.y, 5)],
            'scale': [round(pt.m_LocalScale.x, 5), round(pt.m_LocalScale.y, 5)],
            'size': [int(rect.width), int(rect.height)],
            'sortingOrder': renderer.m_SortingOrder,
            'color': [round(v, 5) for v in (renderer.m_Color.r, renderer.m_Color.g, renderer.m_Color.b, renderer.m_Color.a)],
            'filter': ['point', 'bilinear', 'trilinear'][texture.m_TextureSettings.m_FilterMode],
            # The sprite's mesh: a tight one hugs the art, and nothing - the outline included - is drawn outside it.
            # Points in the sprite's pixels, from its bottom-left corner (texture space).
            'mesh': sprite_mesh(sprite),
        })
    if len(materials) != 1:
        fail('the parts are drawn with %d materials' % len(materials))
    picture['material'] = map_material(material, out_dir)

    # What the map does, and where its ring buttons go.
    scripts, rings = {}, {}
    for district in children(one('District_Buttons')):
        lists = lists_of(district, names)
        lists.pop('_raw', None)
        scripts['District_Buttons/' + district.m_Name] = lists
    for ring in children(one('Radial_Buttons')):
        lists = lists_of(ring, names)
        lists.pop('_raw', None)
        scripts['Radial_Buttons/' + ring.m_Name] = lists
        rings[ring.m_Name] = {}
        for button in children(ring):
            blists = lists_of(button, names)
            raw = blists.pop('_raw', None)
            if button.m_Name == 'Return':
                scripts['Radial_Buttons/' + ring.m_Name + '/Return'] = blists
                continue
            if raw is None:
                fail('%s/%s does not travel' % (ring.m_Name, button.m_Name))
            number = upcoming_level(raw)
            matches = by_number.get(int(number), [])
            if number != int(number) or len(matches) != 1:
                fail('%s/%s travels to level %s, which is %d levels' % (ring.m_Name, button.m_Name, number, len(matches)))
            rings[ring.m_Name][button.m_Name] = matches[0]

    out = {'source': 'CoreGameScene (level1), World_Map/Canvas/Core', 'picture': picture,
           'scripts': scripts, 'rings': rings}
    with open(os.path.join(out_dir, 'map.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump(out, f, indent=1, sort_keys=False)
        f.write('\n')
    print('map-from-game: %d parts, %d scripts, %d ring buttons' %
          (len(picture['parts']), len(scripts), sum(len(r) for r in rings.values())))


if __name__ == '__main__':
    main()
