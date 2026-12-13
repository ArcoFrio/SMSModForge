"""Makes the editor's list of the game's recordings (SMSModForge/Resources/VanillaSounds/sounds.json, 2.0.0).

    python -P Tools/Sounds/build_sound_list.py

Reads the test copy of the game (StarmakerModForgeTest in %USERPROFILE%\\.sms\\game.props; needs UnityPy) and writes, for
every recording the game can play: its name as Unity has it, its length, the group the SFX tab shows it under, and the
objects that play it. What plays one is found by searching every component's raw bytes for a pointer to it: the game's
scripts keep their data in a form the usual readers skip, so "is it used" has no other honest answer.

Left out: recordings only held by the menu kit's demo pages ("Light - ...", "Dark - ...") and by a film filter, which the
game never shows, and the main menu's own music, which plays where no pack is loaded.

After it: the copies to hear, made by SceneSoundPreviewTests.Make_the_copies_from_the_games_files.
"""
import collections, json, os, re, struct, sys
import UnityPy

sys.stdout.reconfigure(encoding='utf-8')
HERE = os.path.dirname(os.path.abspath(__file__))
TARGET = os.path.join(HERE, '..', '..', 'SMSModForge', 'Resources', 'VanillaSounds', 'sounds.json')

BUTTONS = {'Button-1', 'Button-3', 'Button-5', 'UI_Select', 'UI_Submit', 'UI_Error', 'Confirm Button 1', 'Confirm Button 2', 'Social Profile Open',
           'Sound - Close', 'Mountain Audio - Bubble Button 1', 'Page Turning', 'holy church'}
REWARDS = {'Cash Register', 'CashRegister 6028_28_9', 'Coin', 'Collect Item A', 'Money Reward 1', 'Mountain Audio - Buy Item 1',
           'Positive Game Hit 1', 'Positive Game Hit 2', 'Positive Game Hit 3', 'Negative Game Hit 02', 'Vibrant_Game_Level_Up',
           'Video Game Success', '32310 New romantic intro stinger 2-full', 'Card Play Bonus', 'Error Frantic',
           'UI_SCI_FI_Construction_Construction_Start_01'}
MUSIC = {'Dark Realm Quest Loop', 'InTheLofiComp', 'This Sci-Fi', 'NikiN - Latte Art Cafe', 'Top Race Full', 'lo fi', 'Lounge Music',
         'Cafe Lounge - Loop', 'Relaxing Barber Shop - Loop', 'In Chill Hop', 'NS-Funky 2'}
PLACES = {'01827 motorway driving', 'City Ambience', 'shower', 'Loop', 'Mall_Ambience_Traveling_through_Mall_ODY-1219-045'}
STORY = {'kiss1', 'kiss2', 'Magical Poof', 'Gong Hit', 'Communications_Cameras_Camera_Flash_Pop_Sizzle_Short_SDCLBRY_20439',
         'Mystery Notification', 'Pistol Gun Shot', 'Slaps In The Face 5'}
TYPING = {'Pixel Jump 03'}
MENU_ONLY = {'StarmakerMainmenuTheme'}
KIT = re.compile(r'^(Light|Dark) - ')


def group_of(name, owners):
    roots = [o.split('/')[0] for o in owners if o]
    if name in TYPING: return 'typing'
    if name in BUTTONS: return 'buttons'
    if name in REWARDS: return 'rewards'
    if name in STORY: return 'story'
    if name in MUSIC: return 'music'
    if name in PLACES: return 'places'
    if any('22_InsideCar' in o for o in owners): return 'radio'
    if any(r == '12_AudioPlayer' for r in roots): return 'music'
    if any('inigame' in r or 'Projectile' in r or 'projectile' in r or r in ('16_Minigames', 'PeakCity2069_Machine', 'LotteryScratch_Card', 'Barista_Game',
           'Angeleffect', 'Bombeffect', 'Cerise', 'GrandmaParticle', 'TrafficConeParticlePrefab', 'Warriortower_Effect') for r in roots): return 'minigames'
    if any(r.startswith('Weather_System') or r == '5_Levels' for r in roots): return 'places'
    return 'story'   # conversations, scenes, the effects and characters they show


def main():
    props = open(os.path.expandvars(r'%USERPROFILE%\.sms\game.props'), encoding='utf-8').read()
    root = re.search(r'<StarmakerModForgeTest>(.*?)</', props).group(1)
    data = [os.path.join(root, d) for d in os.listdir(root) if d.endswith('_Data')][0]
    env = UnityPy.load(data)
    files = {os.path.basename(n).lower(): f for n, f in env.files.items() if hasattr(f, 'objects')}
    clips, seconds = {}, {}
    for n, f in files.items():
        for pid, o in f.objects.items():
            if o.type.name == 'AudioClip':
                c = o.read()
                clips[(n, pid)] = c.m_Name
                seconds[c.m_Name] = round(c.m_Length, 2)
                assert c.m_LoadType == 0, c.m_Name + ' is not unpacked as it loads: the plugin cannot read it (GameSoundChanges)'
    where = collections.defaultdict(collections.Counter)
    for n, f in files.items():
        ext = [n] + [os.path.basename(e.path).lower() for e in f.externals]
        want = {struct.pack('<iq', ext.index(cf), pid): name for (cf, pid), name in clips.items() if cf in ext}
        if not want: continue
        rx = re.compile(b'|'.join(re.escape(k) for k in want))
        paths = {}

        def path_of(go):
            if go in paths: return paths[go]
            tr, parts = None, []
            for c in f.objects[go].read().m_Component:
                p = c.component if hasattr(c, 'component') else c[1]
                if p.path_id in f.objects and f.objects[p.path_id].type.name in ('Transform', 'RectTransform'):
                    tr = f.objects[p.path_id].read()
                    break
            while tr is not None:
                parts.append(f.objects[tr.m_GameObject.path_id].read().m_Name)
                tr = f.objects[tr.m_Father.path_id].read() if tr.m_Father.path_id else None
            paths[go] = '/'.join(reversed(parts))
            return paths[go]

        for pid, o in f.objects.items():
            if o.type.name not in ('MonoBehaviour', 'AudioSource', 'AnimationClip'): continue
            raw = o.get_raw_data()
            hit = {want[m] for m in rx.findall(raw)}
            if not hit: continue
            file_id, go = struct.unpack_from('<iq', raw, 0)
            path = path_of(go) if o.type.name != 'AnimationClip' and file_id == 0 and go in f.objects else ''
            for h in hit: where[h][(n, path)] += 1

    out, left_out = [], []
    natural = lambda n: [int(p) if p.isdigit() else p for p in re.split(r'(\d+)', n.lower())]   # RadioGap2 before RadioGap10
    for name in sorted(seconds, key=lambda n: [(0, p, '') if isinstance(p, int) else (1, 0, p) for p in natural(n)]):
        owners = collections.Counter()
        for (file, path), count in where[name].items():
            if KIT.match(path) or file.startswith('globalgamemanagers'): continue
            owners['/'.join(path.split('/')[:2])] += count
        if not owners or name in MENU_ONLY:
            left_out.append(name)
            continue
        entry = {'name': name, 'group': group_of(name.strip(), [p for (_, p) in where[name]]), 'seconds': seconds[name], 'uses': sum(owners.values())}
        by = [[p, c] for p, c in owners.most_common() if p][:8]
        if by: entry['by'] = by
        out.append(entry)
    with open(TARGET, 'w', encoding='utf-8', newline='\n') as t:
        t.write('[\n' + ',\n'.join(json.dumps(e, ensure_ascii=False) for e in out) + '\n]\n')
    print(len(out), 'recordings;', dict(collections.Counter(e['group'] for e in out)))
    for g in dict.fromkeys(e['group'] for e in out): print(g + ':', ', '.join(e['name'] for e in out if e['group'] == g))
    print('left out:', left_out)


if __name__ == '__main__': main()
