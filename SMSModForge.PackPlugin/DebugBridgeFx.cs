using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// The bridge's commands for the game's effects (1.10.0's FX research: which of the game's effects can be a
    /// template, what each one looks like, and what an author would set on it).
    /// <list type="bullet">
    /// <item><c>fx-survey</c>: every particle system in the scene, on or off, one line each - where, the texture
    /// it draws, its shader, whether it loops - to a file beside the results.</item>
    /// <item><c>particles &lt;path&gt;</c>: every setting of every particle system on the object and under it, to
    /// a file - what an author would change on one made from it.</item>
    /// <item><c>fx-show &lt;path&gt;</c>: a copy of the object played in the middle of the screen, wherever the
    /// original sits (most are under levels nobody is in) - to see it; <c>fx-clear</c> takes the copies away.</item>
    /// <item><c>png-save &lt;texture&gt; &lt;file&gt;</c>: a loaded texture as a picture, to look at.</item>
    /// </list>
    /// Debug builds only, like the rest of the bridge; nothing here changes the game's own objects.
    /// </summary>
    internal sealed partial class DebugBridge
    {
        private readonly List<GameObject> _fxShown = new List<GameObject>();
        private PackContext _fxContext;

        private bool RunFx(string verb, string a, string rest)
        {
            string all = (a + " " + rest).Trim();
            switch (verb)
            {
                case "fx-survey":
                {
                    var lines = new List<string>();
                    foreach (var ps in Resources.FindObjectsOfTypeAll<ParticleSystem>())
                    {
                        if (ps == null || !ps.gameObject.scene.IsValid()) continue;
                        var r = ps.GetComponent<ParticleSystemRenderer>();
                        var main = ps.main;
                        lines.Add(FullPath(ps.transform) + "\t" + (ps.gameObject.activeInHierarchy ? "on" : "off")
                                  + "\tloop=" + main.loop + "\tmax=" + main.maxParticles
                                  + "\tlayer=" + (r != null ? r.sortingLayerName + "/" + r.sortingOrder : "-")
                                  + "\t" + MaterialSummary(r != null ? r.sharedMaterial : null));
                    }
                    lines.Sort(StringComparer.Ordinal);
                    string file = Path.Combine(_dir, "fx-survey.txt");
                    File.WriteAllLines(file, lines.ToArray());
                    Say("ok fx-survey " + lines.Count + " particle systems, " + file);
                    return true;
                }
                case "particles":
                {
                    var target = FindPath(all);
                    if (target == null) { Say("error particles: no " + all); return true; }
                    var w = new StringBuilder();
                    foreach (var ps in target.GetComponentsInChildren<ParticleSystem>(true))
                        Describe(w, ps);
                    string label = new string(target.name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
                    string file = Path.Combine(_dir, "particles-" + label + ".txt");
                    File.WriteAllText(file, w.ToString());
                    Say("ok particles " + file);
                    return true;
                }
                case "particles-json":
                {
                    // particles-json <id> <path>: the particle system ON the object, every module with its full curves
                    // and gradients, as particles-json-<id>.json - the structured form of `particles`, for
                    // Tools/Ambience/ambience-from-game.py (the editor's place preview plays what it says).
                    if (a.Length == 0 || rest.Trim().Length == 0) { Say("error particles-json: particles-json <id> <path>"); return true; }
                    var target = FindPath(rest.Trim());
                    var ps = target != null ? target.GetComponent<ParticleSystem>() : null;
                    if (ps == null) { Say("error particles-json: no particle system at " + rest.Trim()); return true; }
                    string file = Path.Combine(_dir, "particles-json-" + a + ".json");
                    File.WriteAllText(file, ParticlesJson(ps).ToString(Newtonsoft.Json.Formatting.Indented));
                    Say("ok particles-json " + a + " " + file);
                    return true;
                }
                case "particles-json-all":
                {
                    // particles-json-all: every particle system of the scene as particles-json has it, one to a line, in
                    // one file - the FX tab's list of the game's own effects (Arco's visual round 2, VF2), made of it by
                    // Tools/Fx/game-effects-from-game.py.
                    string file = Path.Combine(_dir, "particles-json-all.jsonl");
                    int count = 0, failed = 0;
                    using (var w = new StreamWriter(file, false, new UTF8Encoding(false)))
                        foreach (var ps in Resources.FindObjectsOfTypeAll<ParticleSystem>())
                        {
                            if (ps == null) continue;
                            try
                            {
                                var o = ParticlesJson(ps);
                                // Not in the scene: one of the game's prefabs, made by its scripts when it plays.
                                o["inScene"] = ps.gameObject.scene.IsValid();
                                o["sibling"] = ps.transform.GetSiblingIndex();
                                w.Write(o.ToString(Newtonsoft.Json.Formatting.None) + "\n");
                                count++;
                            }
                            catch (Exception ex) { failed++; Say("note particles-json-all: " + FullPath(ps.transform) + ": " + ex.Message); }
                        }
                    Say("ok particles-json-all " + count + " systems, " + failed + " failed, " + file);
                    return true;
                }
                case "audio-json":
                {
                    // audio-json <id> <path>: the AudioSource ON the object - its clip, loudness, mixer group, how it
                    // is heard at a distance - and how far the scene's listener is from it now, as audio-json-<id>.json.
                    if (a.Length == 0 || rest.Trim().Length == 0) { Say("error audio-json: audio-json <id> <path>"); return true; }
                    var target = FindPath(rest.Trim());
                    var src = target != null ? target.GetComponent<AudioSource>() : null;
                    if (src == null) { Say("error audio-json: no audio source at " + rest.Trim()); return true; }
                    var listener = Resources.FindObjectsOfTypeAll<AudioListener>().FirstOrDefault(l => l != null && l.gameObject.scene.IsValid() && l.enabled && l.gameObject.activeInHierarchy);
                    var o = new Newtonsoft.Json.Linq.JObject();
                    o["path"] = FullPath(src.transform);
                    o["active"] = src.gameObject.activeInHierarchy;
                    o["enabled"] = src.enabled;
                    o["playOnAwake"] = src.playOnAwake;
                    o["isPlaying"] = src.isPlaying;
                    o["clip"] = src.clip != null ? src.clip.name : null;
                    o["length"] = src.clip != null ? (float?)src.clip.length : null;
                    o["frequency"] = src.clip != null ? (int?)src.clip.frequency : null;
                    o["channels"] = src.clip != null ? (int?)src.clip.channels : null;
                    o["volume"] = src.volume;
                    o["pitch"] = src.pitch;
                    o["loop"] = src.loop;
                    o["group"] = src.outputAudioMixerGroup != null ? src.outputAudioMixerGroup.name : null;
                    o["mixer"] = src.outputAudioMixerGroup != null && src.outputAudioMixerGroup.audioMixer != null ? src.outputAudioMixerGroup.audioMixer.name : null;
                    o["spatialBlend"] = src.spatialBlend;
                    o["rolloff"] = src.rolloffMode.ToString();
                    o["minDistance"] = src.minDistance;
                    o["maxDistance"] = src.maxDistance;
                    o["dopplerLevel"] = src.dopplerLevel;
                    o["spread"] = src.spread;
                    o["priority"] = src.priority;
                    o["mute"] = src.mute;
                    o["bypassEffects"] = src.bypassEffects;
                    o["world"] = Jv(src.transform.position);
                    o["listener"] = listener != null ? FullPath(listener.transform) : null;
                    o["listenerWorld"] = listener != null ? Jv(listener.transform.position) : null;
                    o["listenerDistance"] = listener != null ? (float?)Vector3.Distance(listener.transform.position, src.transform.position) : null;
                    var camNow = Camera.main;
                    o["fromCamera"] = camNow != null ? Jv(src.transform.position - camNow.transform.position) : null;
                    string file = Path.Combine(_dir, "audio-json-" + a + ".json");
                    File.WriteAllText(file, o.ToString(Newtonsoft.Json.Formatting.Indented));
                    Say("ok audio-json " + a + " " + file);
                    return true;
                }
                case "fx-show":
                case "fx-show-centre":
                {
                    var source = FindPath(all);
                    if (source == null) { Say("error fx-show: no " + all); return true; }
                    var cam = Camera.main;
                    if (cam == null) { Say("error fx-show: no camera"); return true; }
                    // At the root, at the scale it has where it is - and where it is (every level shares one place,
                    // so an effect of another level's is where it would be there: rain above the top, falling in),
                    // or, fx-show-centre, in the middle of the view.
                    var copy = UnityEngine.Object.Instantiate(source);
                    copy.name = "SMSModForge fx-show " + source.name;
                    copy.transform.SetParent(null, false);
                    copy.transform.localScale = source.transform.lossyScale;
                    copy.transform.rotation = source.transform.rotation;
                    var at = verb == "fx-show" ? source.transform.position : cam.transform.position;
                    copy.transform.position = new Vector3(at.x, at.y, source.transform.position.z);
                    copy.SetActive(true);
                    foreach (var ps in copy.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        ps.gameObject.SetActive(true);
                        ps.Clear(false);
                        ps.Play(false);
                    }
                    _fxShown.Add(copy);
                    Say("ok fx-show " + FullPath(source.transform) + " at " + N(at.x, "0.##") + "," + N(at.y, "0.##")
                        + " scale " + N(source.transform.lossyScale.x, "0.###"));
                    return true;
                }
                case "fx-state":
                {
                    // fx-state: each copy fx-show made - still there, on, and each of its systems playing, how many
                    // particles, where, drawn on which layer, and the scripts it carries.
                    var parts = new List<string>();
                    foreach (var go in _fxShown)
                    {
                        if (go == null) { parts.Add("(destroyed)"); continue; }
                        var scripts = go.GetComponentsInChildren<MonoBehaviour>(true).Where(b => b != null)
                                        .Select(b => b.GetType().Name).Distinct().ToArray();
                        parts.Add(go.name + " active=" + go.activeInHierarchy + " at " + V3(go.transform.position)
                                  + " scripts=[" + string.Join(",", scripts) + "]");
                        foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
                        {
                            var r = ps.GetComponent<ParticleSystemRenderer>();
                            parts.Add("  " + ps.name + " on=" + ps.gameObject.activeInHierarchy + " playing=" + ps.isPlaying
                                      + " n=" + ps.particleCount + " time=" + N(ps.time, "0.##")
                                      + (r != null ? " visible=" + r.isVisible + " layer=" + r.sortingLayerName + "/" + r.sortingOrder
                                                      + " bounds=" + V3(r.bounds.center) + "~" + V3(r.bounds.size) : ""));
                        }
                    }
                    Say("ok fx-state " + (parts.Count == 0 ? "(nothing shown)" : string.Join(" | ", parts.ToArray())));
                    return true;
                }
                case "fx-sort":
                {
                    // fx-sort <layer> <order>: every copy fx-show made drawn on this sorting layer, at this order -
                    // in front of the room, or behind its characters.
                    int order;
                    if (!int.TryParse(rest.Trim(), out order)) { Say("error fx-sort: fx-sort <layer> <order>"); return true; }
                    int n = 0;
                    foreach (var go in _fxShown)
                        if (go != null)
                            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { r.sortingLayerName = a; r.sortingOrder = order; n++; }
                    Say("ok fx-sort " + n + " renderers on " + a + "/" + order);
                    return true;
                }
                case "fx-alive":
                {
                    // fx-alive <path>: how many particles are out under the object, on or off.
                    var target = FindPath(all);
                    if (target == null) { Say("error fx-alive: no " + all); return true; }
                    int n = target.GetComponentsInChildren<ParticleSystem>(true).Sum(ps => ps.particleCount);
                    Say("ok fx-alive " + n);
                    return true;
                }
                case "fx-layers":
                {
                    // fx-layers: the sorting layers, back to front - where an effect can be drawn - and what is
                    // drawn on each now (renderers switched on: how many, the orders they use), and every canvas
                    // switched on: how it is drawn, on which layer, at which order.
                    var parts = new List<string> { string.Join(", ", SortingLayer.layers.Select(l => l.name + "(" + l.value + ")").ToArray()) };
                    foreach (var g in Resources.FindObjectsOfTypeAll<Renderer>()
                                 .Where(r => r != null && r.gameObject.scene.IsValid() && r.enabled && r.gameObject.activeInHierarchy && !(r is ParticleSystemRenderer))
                                 .GroupBy(r => r.sortingLayerName))
                    {
                        var orders = g.Select(r => r.sortingOrder).ToList();
                        var sample = g.OrderByDescending(r => r.sortingOrder).Take(3).Select(r => FullPath(r.transform) + "@" + r.sortingOrder);
                        parts.Add("layer " + g.Key + ": " + orders.Count + " renderers, orders " + orders.Min() + ".." + orders.Max()
                                  + " top: " + string.Join("; ", sample.ToArray()));
                    }
                    foreach (var c in Resources.FindObjectsOfTypeAll<Canvas>()
                                 .Where(c => c != null && c.gameObject.scene.IsValid() && c.isRootCanvas && c.gameObject.activeInHierarchy))
                        parts.Add("canvas " + FullPath(c.transform) + " " + c.renderMode + " layer=" + c.sortingLayerName + "/" + c.sortingOrder
                                  + " plane=" + N(c.planeDistance, "0.##") + " camera=" + (c.worldCamera != null ? c.worldCamera.name : "-"));
                    var cam = Camera.main;
                    if (cam != null)
                        parts.Add("camera " + cam.name + " ortho=" + cam.orthographic + " size=" + N(cam.orthographicSize, "0.###")
                                  + " at " + V3(cam.transform.position) + " near=" + N(cam.nearClipPlane, "0.##") + " far=" + N(cam.farClipPlane, "0.##"));
                    Say("ok fx-layers " + string.Join(" | ", parts.ToArray()));
                    return true;
                }
                case "fx-play":
                {
                    // fx-play <effect as the manifest writes it, JSON>: played through the pack runtime itself, as if
                    // a pack named "bridge" had it - the FX tab's templates tried without making a pack.
                    Newtonsoft.Json.Linq.JObject def;
                    try { def = Newtonsoft.Json.Linq.JObject.Parse(all); }
                    catch (Exception ex) { Say("error fx-play: " + ex.Message); return true; }
                    if (_fxContext == null)
                        _fxContext = new PackContext { PackId = "bridge", Log = Plugin.Log, Effects = new EffectsRegistry() };
                    string key = (string)def[SMSModForge.Shared.Effects.KeyField] ?? "test";
                    def[SMSModForge.Shared.Effects.KeyField] = key;
                    var template = SMSModForge.Shared.Effects.Find((string)def[SMSModForge.Shared.Effects.TemplateField]);
                    if (template == null) { Say("error fx-play: no template " + (string)def[SMSModForge.Shared.Effects.TemplateField]); return true; }
                    _fxContext.Effects.ByKey[key] = new EffectsRegistry.Entry { Key = key, Def = def, Template = template };
                    bool played = EffectRuntime.Play(_fxContext, key);
                    Say((played ? "ok" : "error") + " fx-play " + key + " " + template.Id);
                    return true;
                }
                case "fx-tick":
                {
                    // fx-tick: the bridge's effects swept (what the plugin's Tick does for a pack's).
                    if (_fxContext != null) EffectRuntime.Tick(_fxContext);
                    int live = _fxContext == null ? 0 : _fxContext.Effects.ByKey.Values.Sum(en => en.Live.Count);
                    Say("ok fx-tick live=" + live);
                    return true;
                }
                case "fx-clear":
                {
                    int n = 0;
                    foreach (var go in _fxShown)
                        if (go != null) { UnityEngine.Object.Destroy(go); n++; }
                    _fxShown.Clear();
                    // ...and what fx-play played, still going or not.
                    if (_fxContext != null)
                        foreach (var en in _fxContext.Effects.ByKey.Values)
                        {
                            foreach (var p in en.Live)
                                if (p.Root != null) { UnityEngine.Object.Destroy(p.Root); n++; }
                            en.Live.Clear();
                        }
                    Say("ok fx-clear " + n);
                    return true;
                }
                case "particles-live":
                {
                    // particles-live <path>: every live particle under the object - how old, where (as the system
                    // keeps it, and in the world with the system's own scale only or with its parents' too), how
                    // big, what colour - to a file. What the editor's wet drops are held to (2026-11-27).
                    var target = FindPath(all);
                    if (target == null) { Say("error particles-live: no " + all); return true; }
                    var cam = Camera.main;
                    var w = new StringBuilder();
                    if (cam != null)
                        w.AppendLine("camera " + V3p(cam.transform.position) + " ortho " + N(cam.orthographicSize, "0.#####")
                                     + " pixels " + cam.pixelWidth + "x" + cam.pixelHeight + " screen " + Screen.width + "x" + Screen.height);
                    w.AppendLine("gravity " + V3p(Gravity()));
                    int total = 0;
                    foreach (var ps in target.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        var main = ps.main;
                        var buf = new ParticleSystem.Particle[Math.Max(1, main.maxParticles)];
                        int n = ps.GetParticles(buf);
                        total += n;
                        var tr = ps.transform;
                        bool world = main.simulationSpace == ParticleSystemSimulationSpace.World;
                        w.AppendLine("== " + FullPath(tr) + " n=" + n + " playing=" + ps.isPlaying + " paused=" + ps.isPaused
                                     + " time=" + N(ps.time, "0.####") + " at " + V3p(tr.position) + " rot " + V3p(tr.eulerAngles)
                                     + " scale " + V3p(tr.localScale) + " lossy " + V3p(tr.lossyScale)
                                     + " space=" + main.simulationSpace + " scaling=" + main.scalingMode
                                     + " shape " + V3p(ps.shape.scale));
                        for (int i = 0; i < n; i++)
                        {
                            var p = buf[i];
                            Vector3 own = world ? p.position : tr.position + tr.rotation * Vector3.Scale(tr.localScale, p.position);
                            Vector3 hier = world ? p.position : tr.TransformPoint(p.position);
                            w.AppendLine("p age=" + N(p.startLifetime - p.remainingLifetime, "0.#####") + " life=" + N(p.startLifetime, "0.###")
                                         + " pos=" + V3p(p.position) + " worldOwn=" + V3p(own) + " worldHier=" + V3p(hier)
                                         + " size=" + V3p(p.GetCurrentSize3D(ps)) + " start=" + V3p(p.startSize3D)
                                         + " colour=" + Rgba(p.GetCurrentColor(ps)) + " vel=" + V3p(p.velocity)
                                         + " rot=" + N(p.rotation, "0.##") + " seed=" + p.randomSeed);
                        }
                    }
                    string label = new string(target.name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
                    string file = Path.Combine(_dir, "particles-live-" + label + ".txt");
                    File.WriteAllText(file, w.ToString());
                    Say("ok particles-live " + total + " " + file);
                    return true;
                }
                case "particles-record":
                {
                    // particles-record <seconds> <path>: every frame for that long (the game's time; 0 for one frame),
                    // every live particle under the object as the game keeps it AND as its renderer draws it - the quad
                    // ParticleSystemRenderer.BakeMesh makes of it in the world: its middle, its picture's right and up
                    // edges, the part of the picture it shows, its alpha. What the editor's seagulls are held to
                    // (Task 6 of the ambience plan, S28-S31): their size, place, motion, facing and wing flaps as drawn.
                    float seconds;
                    if (!float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) || seconds < 0 || rest.Trim().Length == 0)
                    { Say("error particles-record: particles-record <seconds> <path>"); return true; }
                    var target = FindPath(rest.Trim());
                    if (target == null) { Say("error particles-record: no " + rest.Trim()); return true; }
                    _waitingFor = "frame";
                    _waitDeadline = Time.unscaledTime + seconds * 4f + 30f;
                    StartCoroutine(RecordParticles(target, seconds));
                    return true;
                }
                case "particles-pivot":
                {
                    // particles-pivot <x> <y> <z> <path>: every particle renderer under the object given that pivot, saying
                    // what each had - to tell the pivot's part in where a quad is drawn from the rest (Task 7 of the ambience
                    // plan: the rain's stretched quads and the snow's, read with particles-record at the game's pivot and at 0).
                    var words = rest.Split(new[] { ' ' }, 3);
                    float px, py, pz;
                    if (words.Length < 3 || !float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out px)
                        || !float.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out py)
                        || !float.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out pz))
                    { Say("error particles-pivot: particles-pivot <x> <y> <z> <path>"); return true; }
                    var target = FindPath(words[2].Trim());
                    if (target == null) { Say("error particles-pivot: no " + words[2].Trim()); return true; }
                    var said = new List<string>();
                    foreach (var r in target.GetComponentsInChildren<ParticleSystemRenderer>(true))
                    {
                        said.Add(FullPath(r.transform) + " was " + V3p(r.pivot));
                        r.pivot = new Vector3(px, py, pz);
                    }
                    Say("ok particles-pivot " + said.Count + ": " + string.Join(" | ", said.ToArray()));
                    return true;
                }
                case "particles-trails":
                {
                    // particles-trails <seconds> <path>: every frame for that long (0 for one frame), every system under the
                    // object that has trails - its live particles as particles-record writes them, and the trail meshes its
                    // renderer draws (ParticleSystemRenderer.BakeTrailsMesh, in the world): every vertex - where, its uv
                    // channels 0-2 as four numbers each, its colour, its normal - and every triangle. Which way the picture
                    // runs along a trail, where its v lies, how wide it is along it, how many vertices and whether they stay
                    // where they were laid (Task 9c of the ambience plan: the wind's and the inside rain's drops' trails).
                    float seconds;
                    if (!float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) || seconds < 0 || rest.Trim().Length == 0)
                    { Say("error particles-trails: particles-trails <seconds> <path>"); return true; }
                    var target = FindPath(rest.Trim());
                    if (target == null) { Say("error particles-trails: no " + rest.Trim()); return true; }
                    _waitingFor = "frame";
                    _waitDeadline = Time.unscaledTime + seconds * 4f + 30f;
                    StartCoroutine(RecordTrails(target, seconds));
                    return true;
                }
                case "fx-renderers":
                {
                    // fx-renderers on|off: every renderer of every copy fx-show made drawn or not - the scene with and
                    // without it at the same moment (freeze on first), to measure what it draws.
                    int n = 0;
                    foreach (var go in _fxShown)
                        if (go != null)
                            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { r.enabled = a == "on"; n++; }
                    Say("ok fx-renderers " + a + " " + n);
                    return true;
                }
                case "particles-pause":
                case "particles-play":
                {
                    // Every system under the object held where it is (to photograph its particles and read them at
                    // the same moment), or let go again.
                    var target = FindPath(all);
                    if (target == null) { Say("error " + verb + ": no " + all); return true; }
                    int n = 0;
                    foreach (var ps in target.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        if (verb == "particles-pause") ps.Pause(false); else ps.Play(false);
                        n++;
                    }
                    Say("ok " + verb + " " + n);
                    return true;
                }
                case "material":
                {
                    // material <path>: the object's sprite renderer's material - its name, shader, the mask it reads
                    // (_MaskTex) - and where it is drawn on the screen (pixels, rows from the top): how an object's
                    // mask is set up in the game (after 1.10.0, objects' masks).
                    var target = FindPath(all);
                    var sr = target != null ? target.GetComponent<SpriteRenderer>() : null;
                    if (sr == null) { Say("error material: no sprite renderer at " + all); return true; }
                    var m = sr.sharedMaterial;
                    string mask = m == null || !m.HasProperty("_MaskTex") ? "(no _MaskTex)"
                                : m.GetTexture("_MaskTex") is Texture t && t != null ? t.name + " " + t.width + "x" + t.height : "(none bound)";
                    var cam = Camera.main;
                    string rect = "";
                    if (cam != null)
                    {
                        var b = sr.bounds;
                        var lo = cam.WorldToViewportPoint(b.min);
                        var hi = cam.WorldToViewportPoint(b.max);
                        rect = " screen " + N(lo.x * Screen.width, "0") + "," + N((1 - hi.y) * Screen.height, "0") + " to "
                               + N(hi.x * Screen.width, "0") + "," + N((1 - lo.y) * Screen.height, "0");
                    }
                    Say("ok material " + FullPath(target.transform) + ": " + (m != null ? m.name : "(none)") + " shader="
                        + (m != null && m.shader != null ? m.shader.name : "?") + " mask=" + mask + rect);
                    return true;
                }
                case "games-pictures":
                {
                    // games-pictures <path>: the game's own objects at and under it that a pack has given a picture, a
                    // mask or a blink (GamePictures) or that reflect one - what each shows, what the game had there,
                    // and how solid its blink is now.
                    var under = FindPath(all);
                    if (under == null) { Say("error games-pictures: nothing at " + all); return true; }
                    Say("ok games-pictures: " + string.Join(" | ", under.GetComponentsInChildren<GamePictureWas>(true).Select(w =>
                    {
                        var sr = w.GetComponent<SpriteRenderer>();
                        var lid = w.GetComponentInChildren<BlinkingSprite>(true);
                        return FullPath(w.transform) + " games=" + (ReferenceEquals(sr.sprite, w.Sprite) ? "yes" : "no") + " was='" + w.Sprite.name + "' given=" + w.Given
                               + " ppu=" + N(sr.sprite.pixelsPerUnit, "0.##") + " tint=" + Hex(sr.color)
                               + " blink=" + (lid == null ? "none" : N(lid.GetComponent<SpriteRenderer>().color.a, "0.##"));
                    }).ToArray()));
                    return true;
                }
                case "games-pictures-show":
                {
                    // games-pictures-show game|pack|none <path>: those objects as the game has them, as the pack made
                    // them, or not drawn - three frames that say where each picture really is.
                    var under = FindPath(rest.Trim());
                    if (under == null || a != "game" && a != "pack" && a != "none") { Say("error games-pictures-show: " + all); return true; }
                    int shown = 0;
                    foreach (var w in under.GetComponentsInChildren<GamePictureWas>(true))
                    {
                        var sr = w.GetComponent<SpriteRenderer>();
                        KeyValuePair<Sprite, Material> packs;
                        if (!_packsPictures.TryGetValue(w, out packs)) _packsPictures[w] = packs = new KeyValuePair<Sprite, Material>(sr.sprite, sr.sharedMaterial);
                        sr.enabled = a != "none";
                        sr.sprite = a == "game" ? w.Sprite : packs.Key;
                        sr.sharedMaterial = a == "game" ? w.Material : packs.Value;
                        var lid = w.GetComponentInChildren<BlinkingSprite>(true);
                        if (lid != null) lid.GetComponent<SpriteRenderer>().enabled = a == "pack";
                        shown++;
                    }
                    Say("ok games-pictures-show " + a + " " + shown);
                    return true;
                }
                case "legacy-text":
                {
                    // legacy-text <path>: every old-style UI Text under the object (the HUD's money and day are Game
                    // Creator's TextPropertyString, one of them) - its words and how they are set: font, size, style,
                    // alignment, best fit, line spacing, colour, rectangle, whether shown.
                    var target = FindPath(all);
                    if (target == null) { Say("error legacy-text: no " + all); return true; }
                    var found = new List<string>();
                    foreach (var t in target.GetComponentsInChildren<UnityEngine.UI.Text>(true))
                    {
                        var rt = t.rectTransform;
                        found.Add(FullPath(t.transform) + " [" + t.GetType().Name + (t.gameObject.activeInHierarchy ? "" : ", off") + "] '"
                                  + t.text.Replace("\n", "\\n") + "' font=" + (t.font != null ? t.font.name : "(none)") + " size=" + t.fontSize
                                  + " style=" + t.fontStyle + " align=" + t.alignment + " bestFit=" + t.resizeTextForBestFit
                                  + (t.resizeTextForBestFit ? "(" + t.resizeTextMinSize + ".." + t.resizeTextMaxSize + ")" : "")
                                  + " line=" + N(t.lineSpacing, "0.##") + " colour=" + Rgba(t.color) + " rect " + N(rt.rect.width, "0.##") + "x"
                                  + N(rt.rect.height, "0.##") + " anchored " + N(rt.anchoredPosition.x, "0.##") + "," + N(rt.anchoredPosition.y, "0.##")
                                  + " scale " + N(rt.localScale.x, "0.##") + " richText=" + t.supportRichText);
                    }
                    Say("ok legacy-text " + found.Count + ": " + string.Join(" | ", found.ToArray()));
                    return true;
                }
                case "stat":
                {
                    // stat <attribute> [value]: one of the player's Game Creator Stats attributes (11_PlayerData's
                    // Traits), read - or set, then read back. The navigator's pink bar is PhotoXPCurrent.
                    var player = FindPath("11_PlayerData");
                    var traits = player == null ? null
                        : player.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "Traits");
                    if (traits == null) { Say("error stat: no Traits on 11_PlayerData"); return true; }
                    var attributes = traits.GetType().GetProperty("RuntimeAttributes")?.GetValue(traits, null);
                    var get = attributes?.GetType().GetMethod("Get", new[] { typeof(string) });
                    // By its id, or by its asset's name (what AttributeUI shows: PhotoXPCurrent), whose id is asked.
                    string id = a;
                    var asset = Resources.FindObjectsOfTypeAll<ScriptableObject>()
                        .FirstOrDefault(o => o != null && o.name == a && o.GetType().Name == "Attribute");
                    var idValue = asset?.GetType().GetProperty("ID")?.GetValue(asset, null);
                    if (idValue != null)
                        id = (idValue.GetType().GetProperty("String")?.GetValue(idValue, null) as string) ?? idValue.ToString();
                    object data;
                    try { data = get?.Invoke(attributes, new object[] { id }); }
                    catch (Exception e) { Say("error stat: " + (e.InnerException ?? e).Message + " (id '" + id + "')"); return true; }
                    if (data == null) { Say("error stat: no attribute " + a); return true; }
                    if (rest.Trim().Length > 0)
                    {
                        var value = data.GetType().GetProperty("Value");
                        if (value == null || !value.CanWrite) { Say("error stat: " + a + " has no Value to set"); return true; }
                        value.SetValue(data, Convert.ChangeType(rest.Trim(), value.PropertyType, CultureInfo.InvariantCulture), null);
                    }
                    var shown = data.GetType().GetProperties()
                        .Where(p => p.GetIndexParameters().Length == 0 && (p.PropertyType.IsPrimitive || p.PropertyType == typeof(string)))
                        .Select(p => { object v; try { v = p.GetValue(data, null); } catch (Exception) { v = "?"; } return p.Name + "=" + Show(v); });
                    Say("ok stat " + a + ": " + string.Join("; ", shown.ToArray()));
                    return true;
                }
                case "png-save":
                {
                    // png-save <texture name, spaces and all> <file>
                    int last = all.LastIndexOf(' ');
                    string wanted = last > 0 ? all.Substring(0, last) : all;
                    var tex = Resources.FindObjectsOfTypeAll<Texture>().FirstOrDefault(x => x != null && x.name == wanted);
                    if (tex == null) { Say("error png-save: no texture " + wanted); return true; }
                    var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(tex, rt);
                    var before = RenderTexture.active;
                    RenderTexture.active = rt;
                    var read = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
                    read.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                    read.Apply();
                    RenderTexture.active = before;
                    RenderTexture.ReleaseTemporary(rt);
                    byte[] png = read.EncodeToPNG();
                    UnityEngine.Object.Destroy(read);
                    string file = Path.Combine(_dir, "shots", all.Substring(last + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllBytes(file, png);
                    Say("ok png-save " + tex.name + " " + tex.width + "x" + tex.height + " " + tex.graphicsFormat + " " + file);
                    return true;
                }
                case "fx-icon":
                {
                    // fx-icon <attractor path> <file>: the game's points icon (the attractor's particle prefab's
                    // picture), its sprite cut out of its texture, as a picture - and its colour and size.
                    int cut = all.LastIndexOf(' ');
                    var target = cut > 0 ? FindPath(all.Substring(0, cut)) : null;
                    var attractor = target != null ? target.GetComponent<ExplosiveUIParticleAttractor>() : null;
                    var image = attractor != null && attractor.particlePrefab != null ? attractor.particlePrefab.GetComponentInChildren<UnityEngine.UI.Image>(true) : null;
                    if (image == null || image.sprite == null) { Say("error fx-icon: no icon at " + all); return true; }
                    var sprite = image.sprite;
                    var tex = sprite.texture;
                    var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(tex, rt);
                    var before = RenderTexture.active;
                    RenderTexture.active = rt;
                    var r = sprite.textureRect;
                    var read = new Texture2D((int)r.width, (int)r.height, TextureFormat.RGBA32, false);
                    read.ReadPixels(new Rect(r.x, r.y, r.width, r.height), 0, 0);
                    read.Apply();
                    RenderTexture.active = before;
                    RenderTexture.ReleaseTemporary(rt);
                    string file = Path.Combine(_dir, "shots", all.Substring(cut + 1));
                    File.WriteAllBytes(file, read.EncodeToPNG());
                    UnityEngine.Object.Destroy(read);
                    Say("ok fx-icon " + sprite.name + " of " + tex.name + " " + r.width + "x" + r.height + " colour " + Rgba(image.color)
                        + " size " + V3(image.rectTransform.sizeDelta) + " scale " + V3(attractor.particlePrefab.localScale) + " " + file);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// particles-record's frames, to particles-record-&lt;object&gt;.txt: a header line a system (where, its scales, how
        /// it simulates and scales), then for every frame <c>f &lt;frame&gt; t &lt;game time&gt;</c>, a line a system and one a
        /// particle: its seed, age and life, position as kept, velocities, size, rotation, colour, and <c>q=</c> the quad drawn
        /// (world units: middle; the picture's +u edge; its +v edge, the picture's up; u0,v0,u1,v1; the quad's alpha).
        /// The quads come from the renderer in the particles' own order (sort mode None); a frame whose quads do not
        /// number four a particle says so instead (<c>quads=</c>).
        /// </summary>
        private System.Collections.IEnumerator RecordParticles(GameObject target, float seconds)
        {
            var w = new StringBuilder();
            var cam = Camera.main;
            if (cam != null)
                w.AppendLine("camera " + V3p(cam.transform.position) + " ortho " + N(cam.orthographicSize, "0.#####")
                             + " pixels " + cam.pixelWidth + "x" + cam.pixelHeight + " screen " + Screen.width + "x" + Screen.height);
            var systems = target.GetComponentsInChildren<ParticleSystem>(true);
            for (int s = 0; s < systems.Length; s++)
            {
                var ps = systems[s];
                var tr = ps.transform;
                var main = ps.main;
                var r = ps.GetComponent<ParticleSystemRenderer>();
                w.AppendLine("== " + s + " " + FullPath(tr) + " active=" + ps.gameObject.activeInHierarchy + " at " + V3p(tr.position)
                             + " rot " + V3p(tr.eulerAngles) + " scale " + V3p(tr.localScale) + " lossy " + V3p(tr.lossyScale)
                             + " space=" + main.simulationSpace + " scaling=" + main.scalingMode + " simSpeed=" + N(main.simulationSpeed, "0.###")
                             + (r != null ? " layer=" + r.sortingLayerName + "/" + r.sortingOrder + " mode=" + r.renderMode + " sort=" + r.sortMode : ""));
            }
            var mesh = new Mesh();
            float start = Time.time, startReal = Time.unscaledTime, last = float.NegativeInfinity;
            int frames = 0;
            while (true)
            {
                // Sixty a second of the game's time at most: as fine as a wing's flap needs, and a file of a few megabytes.
                if (Time.time - last < 1f / 60f - 0.0005f && seconds > 0f)
                {
                    if (Time.time - start >= seconds || Time.unscaledTime - startReal > seconds * 4f + 20f) break;
                    yield return null;
                    continue;
                }
                last = Time.time;
                w.AppendLine("f " + Time.frameCount + " t " + N(Time.time, "0.#####") + " u " + N(Time.unscaledTime, "0.#####"));
                for (int s = 0; s < systems.Length; s++)
                {
                    var ps = systems[s];
                    if (ps == null) { w.AppendLine("s " + s + " gone"); continue; }
                    var buf = new ParticleSystem.Particle[Math.Max(1, ps.main.maxParticles)];
                    int n = ps.GetParticles(buf);
                    var r = ps.GetComponent<ParticleSystemRenderer>();
                    Vector3[] verts = null;
                    Vector2[] uvs = null;
                    Color32[] cols = null;
                    if (r != null && r.enabled && cam != null && n > 0 && ps.gameObject.activeInHierarchy)
                    {
                        r.BakeMesh(mesh, cam, ParticleSystemBakeMeshOptions.BakeRotationAndScale | ParticleSystemBakeMeshOptions.BakePosition);
                        verts = mesh.vertices;
                        uvs = mesh.uv;
                        cols = mesh.colors32;
                    }
                    int quads = verts != null ? verts.Length / 4 : 0;
                    bool paired = verts != null && uvs != null && verts.Length == n * 4 && uvs.Length == verts.Length;
                    w.AppendLine("s " + s + " n=" + n + " quads=" + quads + (paired ? "" : " (not paired)"));
                    for (int i = 0; i < n; i++)
                    {
                        var p = buf[i];
                        w.Append("p seed=" + p.randomSeed + " age=" + N(p.startLifetime - p.remainingLifetime, "0.#####") + " life=" + N(p.startLifetime, "0.###")
                                 + " pos=" + V3p(p.position) + " vel=" + V3p(p.velocity) + " anim=" + V3p(p.animatedVelocity)
                                 + " size=" + V3p(p.GetCurrentSize3D(ps)) + " rot=" + N(p.rotation, "0.###") + " colour=" + Rgba(p.GetCurrentColor(ps)));
                        if (paired) w.Append(" q=" + Quad(verts, uvs, cols, i * 4));
                        w.AppendLine();
                    }
                }
                frames++;
                if (Time.time - start >= seconds || (seconds == 0f) || Time.unscaledTime - startReal > seconds * 4f + 20f) break;
                yield return null;
            }
            UnityEngine.Object.Destroy(mesh);
            string label = new string(target.name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
            string file = Path.Combine(_dir, "particles-record-" + label + ".txt");
            File.WriteAllText(file, w.ToString());
            _waitingFor = null;
            Say("ok particles-record " + frames + " frames " + file);
        }

        /// <summary>
        /// particles-trails' frames, to particles-trails-&lt;object&gt;.txt: a header a system (as particles-record's, with its
        /// renderer's vertex streams for the particles and for the trails, and its trail material: shader, keywords, each
        /// texture with its scale and offset), the shader globals a trail's lighting may read (_Time, _LightColor0,
        /// _WorldSpaceLightPos0); then for every frame <c>f</c>, a line a system, one a particle (seed, age, life, position,
        /// velocity, size, colour) and its trails' mesh: <c>m verts= tris=</c>, then <c>v</c> lines (position; uv0; uv1; uv2;
        /// colour; normal) and <c>t</c> lines (triangles, three indices each, many to a line).
        /// </summary>
        private System.Collections.IEnumerator RecordTrails(GameObject target, float seconds)
        {
            var w = new StringBuilder();
            var cam = Camera.main;
            if (cam != null)
                w.AppendLine("camera " + V3p(cam.transform.position) + " ortho " + N(cam.orthographicSize, "0.#####")
                             + " pixels " + cam.pixelWidth + "x" + cam.pixelHeight + " screen " + Screen.width + "x" + Screen.height);
            foreach (var g in new[] { "_Time", "_LightColor0", "_WorldSpaceLightPos0", "_MainLightColor", "_MainLightPosition" })
                w.AppendLine("global " + g + " " + V4(Shader.GetGlobalVector(g)));
            var systems = target.GetComponentsInChildren<ParticleSystem>(true).Where(ps => ps.trails.enabled).ToArray();
            var streams = new List<ParticleSystemVertexStream>();
            for (int s = 0; s < systems.Length; s++)
            {
                var ps = systems[s];
                var tr = ps.transform;
                var main = ps.main;
                var r = ps.GetComponent<ParticleSystemRenderer>();
                var t = ps.trails;
                w.AppendLine("== " + s + " " + FullPath(tr) + " active=" + ps.gameObject.activeInHierarchy + " at " + V3p(tr.position)
                             + " rot " + V3p(tr.eulerAngles) + " scale " + V3p(tr.localScale) + " lossy " + V3p(tr.lossyScale)
                             + " space=" + main.simulationSpace + " scaling=" + main.scalingMode + " simSpeed=" + N(main.simulationSpeed, "0.###")
                             + " trails mode=" + t.mode + " textureMode=" + t.textureMode + " minVertex=" + N(t.minVertexDistance, "0.####")
                             + " worldSpace=" + t.worldSpace + " dieWith=" + t.dieWithParticles + " sizeAffectsWidth=" + t.sizeAffectsWidth
                             + " generateLighting=" + t.generateLightingData + " shadowBias=" + N(t.shadowBias, "0.###"));
                if (r == null) continue;
                streams.Clear();
                r.GetActiveVertexStreams(streams);
                w.AppendLine("streams " + string.Join(",", streams.Select(x => x.ToString()).ToArray()));
                streams.Clear();
                r.GetActiveTrailVertexStreams(streams);
                w.AppendLine("trail-streams " + string.Join(",", streams.Select(x => x.ToString()).ToArray()));
                var m = r.trailMaterial;
                if (m != null)
                {
                    w.AppendLine("trail-material " + m.name + " shader=" + (m.shader != null ? m.shader.name : "?")
                                 + " keywords=" + string.Join(",", m.shaderKeywords));
                    foreach (var prop in m.GetTexturePropertyNames())
                    {
                        Texture tex;
                        try { tex = m.GetTexture(prop); } catch (Exception) { continue; }
                        w.AppendLine("trail-texture " + prop + " " + (tex != null ? tex.name + " " + tex.width + "x" + tex.height + " " + tex.filterMode + " " + tex.wrapMode : "(none)")
                                     + " scale " + N(m.GetTextureScale(prop).x, "0.#####") + "," + N(m.GetTextureScale(prop).y, "0.#####")
                                     + " offset " + N(m.GetTextureOffset(prop).x, "0.#####") + "," + N(m.GetTextureOffset(prop).y, "0.#####"));
                    }
                }
            }
            var mesh = new Mesh();
            var uv0 = new List<Vector4>();
            var uv1 = new List<Vector4>();
            var uv2 = new List<Vector4>();
            float start = Time.time, startReal = Time.unscaledTime, last = float.NegativeInfinity;
            int frames = 0;
            while (true)
            {
                if (Time.time - last < 1f / 60f - 0.0005f && seconds > 0f)
                {
                    if (Time.time - start >= seconds || Time.unscaledTime - startReal > seconds * 4f + 20f) break;
                    yield return null;
                    continue;
                }
                last = Time.time;
                w.AppendLine("f " + Time.frameCount + " t " + N(Time.time, "0.#####") + " u " + N(Time.unscaledTime, "0.#####")
                             + " shaderTime " + V4(Shader.GetGlobalVector("_Time")));
                for (int s = 0; s < systems.Length; s++)
                {
                    var ps = systems[s];
                    if (ps == null) { w.AppendLine("s " + s + " gone"); continue; }
                    var buf = new ParticleSystem.Particle[Math.Max(1, ps.main.maxParticles)];
                    int n = ps.GetParticles(buf);
                    w.AppendLine("s " + s + " n=" + n);
                    for (int i = 0; i < n; i++)
                    {
                        var p = buf[i];
                        w.AppendLine("p seed=" + p.randomSeed + " age=" + N(p.startLifetime - p.remainingLifetime, "0.#####") + " life=" + N(p.startLifetime, "0.###")
                                     + " pos=" + V3p(p.position) + " vel=" + V3p(p.velocity) + " size=" + V3p(p.GetCurrentSize3D(ps))
                                     + " colour=" + Rgba(p.GetCurrentColor(ps)));
                    }
                    var r = ps.GetComponent<ParticleSystemRenderer>();
                    if (r == null || !r.enabled || cam == null || !ps.gameObject.activeInHierarchy) { w.AppendLine("m none"); continue; }
                    mesh.Clear();
                    r.BakeTrailsMesh(mesh, cam, ParticleSystemBakeMeshOptions.BakeRotationAndScale | ParticleSystemBakeMeshOptions.BakePosition);
                    var verts = mesh.vertices;
                    var cols = mesh.colors32;
                    var normals = mesh.normals;
                    mesh.GetUVs(0, uv0); mesh.GetUVs(1, uv1); mesh.GetUVs(2, uv2);
                    var tris = mesh.triangles;
                    w.AppendLine("m verts=" + verts.Length + " tris=" + tris.Length / 3 + " uv0=" + uv0.Count + " uv1=" + uv1.Count + " uv2=" + uv2.Count
                                 + " colours=" + cols.Length + " normals=" + normals.Length);
                    for (int i = 0; i < verts.Length; i++)
                        w.AppendLine("v " + V3p(verts[i]) + ";" + (i < uv0.Count ? V4(uv0[i]) : "-") + ";" + (i < uv1.Count ? V4(uv1[i]) : "-") + ";"
                                     + (i < uv2.Count ? V4(uv2[i]) : "-") + ";" + (i < cols.Length ? cols[i].r + "," + cols[i].g + "," + cols[i].b + "," + cols[i].a : "-") + ";"
                                     + (i < normals.Length ? V3p(normals[i]) : "-"));
                    for (int i = 0; i < tris.Length; i += 48)
                    {
                        var line = new StringBuilder("t");
                        for (int k = i; k < Math.Min(tris.Length, i + 48); k++) line.Append(' ').Append(tris[k]);
                        w.AppendLine(line.ToString());
                    }
                }
                frames++;
                if (Time.time - start >= seconds || seconds == 0f || Time.unscaledTime - startReal > seconds * 4f + 20f) break;
                yield return null;
            }
            UnityEngine.Object.Destroy(mesh);
            string label = new string(target.name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
            string file = Path.Combine(_dir, "particles-trails-" + label + ".txt");
            File.WriteAllText(file, w.ToString());
            _waitingFor = null;
            Say("ok particles-trails " + frames + " frames, " + systems.Length + " systems with trails " + file);
        }

        private static string V4(Vector4 v) => N(v.x, "0.######") + "," + N(v.y, "0.######") + "," + N(v.z, "0.######") + "," + N(v.w, "0.######");

        /// <summary>One drawn quad (four vertices from <paramref name="at"/>): its middle, the picture's +u and +v edges as
        /// drawn (from the corner at the smallest u and v to the corners at the largest), the uv rectangle, its alpha.</summary>
        private static string Quad(Vector3[] v, Vector2[] uv, Color32[] col, int at)
        {
            float u0 = float.MaxValue, v0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue;
            var mid = Vector3.zero;
            for (int k = 0; k < 4; k++)
            {
                u0 = Mathf.Min(u0, uv[at + k].x); u1 = Mathf.Max(u1, uv[at + k].x);
                v0 = Mathf.Min(v0, uv[at + k].y); v1 = Mathf.Max(v1, uv[at + k].y);
                mid += v[at + k] / 4f;
            }
            int Corner(float cu, float cv)
            {
                int best = at; float d = float.MaxValue;
                for (int k = 0; k < 4; k++)
                {
                    float e = Mathf.Abs(uv[at + k].x - cu) + Mathf.Abs(uv[at + k].y - cv);
                    if (e < d) { d = e; best = at + k; }
                }
                return best;
            }
            var p00 = v[Corner(u0, v0)];
            var right = v[Corner(u1, v0)] - p00;
            var up = v[Corner(u0, v1)] - p00;
            int alpha = col != null && col.Length > at ? col[at].a : -1;
            return N(mid.x, "0.#####") + "," + N(mid.y, "0.#####") + ";" + N(right.x, "0.#####") + "," + N(right.y, "0.#####") + ";"
                   + N(up.x, "0.#####") + "," + N(up.y, "0.#####") + ";" + N(u0, "0.####") + "," + N(v0, "0.####") + "," + N(u1, "0.####") + ","
                   + N(v1, "0.####") + ";" + alpha;
        }

        private static string MaterialSummary(Material m)
        {
            if (m == null) return "material=(none)";
            var s = new StringBuilder("material=" + m.name + " shader=" + (m.shader != null ? m.shader.name : "?"));
            foreach (var prop in m.GetTexturePropertyNames())
            {
                Texture t;
                try { t = m.GetTexture(prop); } catch (Exception) { continue; }
                if (t != null) s.Append(" " + prop + "=" + t.name + "(" + t.width + "x" + t.height + ")");
            }
            foreach (var prop in new[] { "_Color", "_BaseColor", "_TintColor" })
                if (m.HasProperty(prop)) s.Append(" " + prop + "=" + Rgba(m.GetColor(prop)));
            return s.ToString();
        }

        /// <summary>The 3D physics' gravity, which particles fall by (their gravity modifier times it) - read through
        /// reflection, the physics module not being one the plugin is built against.</summary>
        private static Vector3 Gravity()
        {
            var physics = Type.GetType("UnityEngine.Physics, UnityEngine.PhysicsModule");
            var g = physics?.GetProperty("gravity", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
            return g != null ? (Vector3)g.GetValue(null, null) : new Vector3(float.NaN, float.NaN, float.NaN);
        }

        private static string V3p(Vector3 v) => N(v.x, "0.#####") + "," + N(v.y, "0.#####") + "," + N(v.z, "0.#####");

        /// <summary>How a material blends and what it switches on: what decides how a particle is laid over what is
        /// behind it.</summary>
        private static string MaterialDetail(Material m)
        {
            if (m == null) return "";
            var s = new StringBuilder(" queue=" + m.renderQueue + " keywords=[" + string.Join(",", m.shaderKeywords) + "]");
            foreach (var prop in new[] { "_Mode", "_Surface", "_Blend", "_BlendOp", "_SrcBlend", "_DstBlend", "_ZWrite", "_Cull",
                                         "_ColorMode", "_SoftParticlesEnabled", "_CameraFadingEnabled", "_DistortionEnabled",
                                         "_FlipbookMode", "_LightingEnabled", "_EmissionEnabled", "_Cutoff" })
                if (m.HasProperty(prop)) s.Append(" " + prop + "=" + N(m.GetFloat(prop), "0.###"));
            if (m.shader != null) s.Append(" passes=" + m.passCount + " tag=" + m.GetTag("RenderType", false, "-"));
            return s.ToString();
        }

        private static void Describe(StringBuilder w, ParticleSystem ps)
        {
            var main = ps.main;
            w.AppendLine("== " + FullPath(ps.transform) + (ps.gameObject.activeInHierarchy ? "" : " (off)"));
            if (main.startSize3D)
                w.AppendLine("  size3D x=" + Curve(main.startSizeX) + " y=" + Curve(main.startSizeY) + " z=" + Curve(main.startSizeZ)
                             + " gravity " + V3p(Gravity()) + " seed=" + (ps.useAutoRandomSeed ? "auto" : ps.randomSeed.ToString()));
            else
                w.AppendLine("  gravity " + V3p(Gravity()) + " seed=" + (ps.useAutoRandomSeed ? "auto" : ps.randomSeed.ToString()));
            w.AppendLine("  transform local " + V3(ps.transform.localPosition) + " scale " + V3(ps.transform.localScale)
                         + " lossy " + V3(ps.transform.lossyScale) + " rot " + V3(ps.transform.localEulerAngles));
            w.AppendLine("  main duration=" + N(main.duration, "0.###") + " loop=" + main.loop + " prewarm=" + main.prewarm
                         + " delay=" + Curve(main.startDelay) + " lifetime=" + Curve(main.startLifetime)
                         + " speed=" + Curve(main.startSpeed) + " size=" + Curve(main.startSize)
                         + (main.startSize3D ? " size3D" : "") + " rotation=" + Curve(main.startRotation)
                         + " colour=" + Gradient(main.startColor) + " gravity=" + Curve(main.gravityModifier)
                         + " space=" + main.simulationSpace + " simSpeed=" + N(main.simulationSpeed, "0.###")
                         + " scaling=" + main.scalingMode + " playOnAwake=" + main.playOnAwake
                         + " max=" + main.maxParticles + " stop=" + main.stopAction);
            var em = ps.emission;
            var bursts = new List<string>();
            for (int i = 0; i < em.burstCount; i++)
            {
                var b = em.GetBurst(i);
                bursts.Add("t" + N(b.time, "0.###") + " n" + Curve(b.count) + " x" + b.cycleCount + " every" + N(b.repeatInterval, "0.###")
                           + " p" + N(b.probability, "0.##"));
            }
            w.AppendLine("  emission " + On(em.enabled) + " rate=" + Curve(em.rateOverTime) + " perDistance=" + Curve(em.rateOverDistance)
                         + " bursts=[" + string.Join("; ", bursts.ToArray()) + "]");
            var sh = ps.shape;
            w.AppendLine("  shape " + On(sh.enabled) + " " + sh.shapeType + " radius=" + N(sh.radius, "0.###")
                         + " thickness=" + N(sh.radiusThickness, "0.###") + " angle=" + N(sh.angle, "0.#") + " arc=" + N(sh.arc, "0.#")
                         + " pos=" + V3(sh.position) + " rot=" + V3(sh.rotation) + " scale=" + V3(sh.scale)
                         + (sh.texture != null ? " texture=" + sh.texture.name : "") + (sh.sprite != null ? " sprite=" + sh.sprite.name : ""));
            var vel = ps.velocityOverLifetime;
            if (vel.enabled)
                w.AppendLine("  velocity x=" + Curve(vel.x) + " y=" + Curve(vel.y) + " z=" + Curve(vel.z) + " space=" + vel.space
                             + " orbital=" + Curve(vel.orbitalZ) + " radial=" + Curve(vel.radial) + " speedMul=" + Curve(vel.speedModifier));
            var lim = ps.limitVelocityOverLifetime;
            if (lim.enabled) w.AppendLine("  limitVelocity limit=" + Curve(lim.limit) + " dampen=" + N(lim.dampen, "0.###") + " drag=" + Curve(lim.drag));
            var force = ps.forceOverLifetime;
            if (force.enabled) w.AppendLine("  force x=" + Curve(force.x) + " y=" + Curve(force.y) + " space=" + force.space);
            var col = ps.colorOverLifetime;
            if (col.enabled) w.AppendLine("  colourOverLife " + Gradient(col.color));
            var size = ps.sizeOverLifetime;
            if (size.enabled) w.AppendLine("  sizeOverLife " + Curve(size.size) + (size.separateAxes ? " (axes)" : ""));
            var rot = ps.rotationOverLifetime;
            if (rot.enabled) w.AppendLine("  rotationOverLife z=" + Curve(rot.z));
            var noise = ps.noise;
            if (noise.enabled) w.AppendLine("  noise strength=" + Curve(noise.strengthX) + " frequency=" + N(noise.frequency, "0.###")
                                            + " scroll=" + Curve(noise.scrollSpeed) + " octaves=" + noise.octaveCount);
            var sheet = ps.textureSheetAnimation;
            if (sheet.enabled)
            {
                var sprites = new List<string>();
                if (sheet.mode == ParticleSystemAnimationMode.Sprites)
                    for (int i = 0; i < sheet.spriteCount; i++) { var sp = sheet.GetSprite(i); sprites.Add(sp != null ? sp.name : "-"); }
                w.AppendLine("  sheet " + sheet.mode + " tiles=" + sheet.numTilesX + "x" + sheet.numTilesY + " " + sheet.animation
                             + " frame=" + Curve(sheet.frameOverTime) + " start=" + Curve(sheet.startFrame) + " cycles=" + sheet.cycleCount
                             + (sprites.Count > 0 ? " sprites=[" + string.Join(",", sprites.ToArray()) + "]" : ""));
            }
            if (ps.trails.enabled) w.AppendLine("  trails ratio=" + N(ps.trails.ratio, "0.##") + " lifetime=" + Curve(ps.trails.lifetime));
            if (ps.subEmitters.enabled) w.AppendLine("  subEmitters " + ps.subEmitters.subEmittersCount);
            if (ps.collision.enabled) w.AppendLine("  collision " + ps.collision.type);
            if (ps.lights.enabled) w.AppendLine("  lights");
            if (ps.externalForces.enabled) w.AppendLine("  externalForces");
            var r = ps.GetComponent<ParticleSystemRenderer>();
            if (r != null)
                w.AppendLine("  renderer " + On(r.enabled) + " " + r.renderMode + " align=" + r.alignment + " sort=" + r.sortMode
                             + " layer=" + r.sortingLayerName + "/" + r.sortingOrder + " minSize=" + N(r.minParticleSize, "0.###")
                             + " maxSize=" + N(r.maxParticleSize, "0.###") + " pivot=" + V3p(r.pivot) + " flip=" + V3p(r.flip)
                             + " " + MaterialSummary(r.sharedMaterial) + MaterialDetail(r.sharedMaterial)
                             + (ps.trails.enabled && r.trailMaterial != null ? " trail " + MaterialSummary(r.trailMaterial) : ""));
        }

        // ── particles-json: the same readings as Describe, whole and structured ──────────────────────────────────

        private static Newtonsoft.Json.Linq.JArray Jv(Vector3 v) => new Newtonsoft.Json.Linq.JArray(v.x, v.y, v.z);

        private static Newtonsoft.Json.Linq.JArray Jc(Color c) => new Newtonsoft.Json.Linq.JArray(c.r, c.g, c.b, c.a);

        private static Newtonsoft.Json.Linq.JArray Jkeys(AnimationCurve curve)
        {
            var a = new Newtonsoft.Json.Linq.JArray();
            if (curve != null)
                foreach (var k in curve.keys)
                    a.Add(new Newtonsoft.Json.Linq.JArray(k.time, k.value, k.inTangent, k.outTangent));
            return a;
        }

        /// <summary>A curve as the editor reads it: <c>{mode, constant, constantMin, constantMax, multiplier, keys,
        /// keysMin}</c> - for two curves, keys is the upper one and keysMin the lower.</summary>
        private static Newtonsoft.Json.Linq.JObject Jcurve(ParticleSystem.MinMaxCurve c)
        {
            var o = new Newtonsoft.Json.Linq.JObject();
            o["mode"] = c.mode.ToString();
            o["constant"] = c.constant;
            o["constantMin"] = c.constantMin;
            o["constantMax"] = c.constantMax;
            o["multiplier"] = c.curveMultiplier;
            bool two = c.mode == ParticleSystemCurveMode.TwoCurves;
            o["keys"] = c.mode == ParticleSystemCurveMode.Curve ? Jkeys(c.curve) : two ? Jkeys(c.curveMax) : new Newtonsoft.Json.Linq.JArray();
            o["keysMin"] = two ? Jkeys(c.curveMin) : new Newtonsoft.Json.Linq.JArray();
            return o;
        }

        private static Newtonsoft.Json.Linq.JObject Jgradient(UnityEngine.Gradient g)
        {
            var o = new Newtonsoft.Json.Linq.JObject();
            var colour = new Newtonsoft.Json.Linq.JArray();
            var alpha = new Newtonsoft.Json.Linq.JArray();
            if (g != null)
            {
                o["blend"] = g.mode.ToString();
                foreach (var k in g.colorKeys) colour.Add(new Newtonsoft.Json.Linq.JArray(k.time, k.color.r, k.color.g, k.color.b));
                foreach (var k in g.alphaKeys) alpha.Add(new Newtonsoft.Json.Linq.JArray(k.time, k.alpha));
            }
            o["color"] = colour;
            o["alpha"] = alpha;
            return o;
        }

        /// <summary>A gradient as the editor reads it: <c>{mode, colorMin, colorMax, keys:{color, alpha}, keysMin}</c>;
        /// for a plain colour <c>colorMax</c> is it, and for two gradients keys is the upper and keysMin the lower.</summary>
        private static Newtonsoft.Json.Linq.JObject Jgrad(ParticleSystem.MinMaxGradient g)
        {
            var o = new Newtonsoft.Json.Linq.JObject();
            o["mode"] = g.mode.ToString();
            // Only the colours the mode reads (the others hold whatever memory had).
            if (g.mode == ParticleSystemGradientMode.Color)
            {
                o["colorMin"] = Jc(g.color);
                o["colorMax"] = Jc(g.color);
            }
            else if (g.mode == ParticleSystemGradientMode.TwoColors)
            {
                o["colorMin"] = Jc(g.colorMin);
                o["colorMax"] = Jc(g.colorMax);
            }
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Gradient:
                case ParticleSystemGradientMode.RandomColor:
                    o["keys"] = Jgradient(g.gradient);
                    break;
                case ParticleSystemGradientMode.TwoGradients:
                    o["keys"] = Jgradient(g.gradientMax);
                    o["keysMin"] = Jgradient(g.gradientMin);
                    break;
            }
            return o;
        }

        /// <summary>How the material blends, from the blend factors it is set to (what a material draws with) or, when
        /// it has none, from its shader's name.</summary>
        private static string BlendOf(Material m)
        {
            if (m == null) return "alpha";
            if (m.HasProperty("_SrcBlend") && m.HasProperty("_DstBlend"))
            {
                int src = (int)m.GetFloat("_SrcBlend"), dst = (int)m.GetFloat("_DstBlend");
                // UnityEngine.Rendering.BlendMode: Zero 0, One 1, DstColor 2, SrcColor 3, SrcAlpha 5, OneMinusSrcAlpha 10.
                if (dst == 1) return "additive";
                if (src == 1 && dst == 10) return "premultiplied";
                if ((src == 2 && dst == 0) || (src == 0 && dst == 3)) return "multiply";
                if (src == 5 && dst == 10) return "alpha";
            }
            string shader = m.shader != null ? m.shader.name : "";
            if (shader.IndexOf("Additive", StringComparison.OrdinalIgnoreCase) >= 0) return "additive";
            if (shader.IndexOf("Multiply", StringComparison.OrdinalIgnoreCase) >= 0) return "multiply";
            if (shader.IndexOf("Premultiplied", StringComparison.OrdinalIgnoreCase) >= 0) return "premultiplied";
            return "alpha";
        }

        private static Newtonsoft.Json.Linq.JObject Jmaterial(Material m)
        {
            if (m == null) return null;
            var o = new Newtonsoft.Json.Linq.JObject();
            o["name"] = m.name;
            o["shader"] = m.shader != null ? m.shader.name : null;
            var main = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : m.mainTexture;
            o["texture"] = main != null ? main.name : null;
            o["textureSize"] = main != null ? new Newtonsoft.Json.Linq.JArray(main.width, main.height) : null;
            // How the picture is read when drawn small: its smaller copies (1 = none), filter, anisotropy, bias (S31).
            o["textureMipmaps"] = main is Texture2D t2 ? (int?)t2.mipmapCount : null;
            o["textureFilter"] = main != null ? main.filterMode.ToString() : null;
            o["textureAniso"] = main != null ? (int?)main.anisoLevel : null;
            o["textureMipBias"] = main != null ? (float?)main.mipMapBias : null;
            var textures = new Newtonsoft.Json.Linq.JObject();
            foreach (var prop in m.GetTexturePropertyNames())
            {
                Texture t;
                try { t = m.GetTexture(prop); } catch (Exception) { continue; }
                if (t != null) textures[prop] = t.name;
            }
            o["textures"] = textures;
            foreach (var prop in new[] { "_Color", "_BaseColor", "_TintColor" })
                if (m.HasProperty(prop)) { o["color"] = Jc(m.GetColor(prop)); o["colorProperty"] = prop; break; }
            o["blend"] = BlendOf(m);
            if (m.HasProperty("_SrcBlend")) o["srcBlend"] = m.GetFloat("_SrcBlend");
            if (m.HasProperty("_DstBlend")) o["dstBlend"] = m.GetFloat("_DstBlend");
            o["queue"] = m.renderQueue;
            o["keywords"] = new Newtonsoft.Json.Linq.JArray(m.shaderKeywords);
            var floats = new Newtonsoft.Json.Linq.JObject();
            foreach (var prop in new[] { "_Mode", "_Surface", "_Blend", "_BlendOp", "_ZWrite", "_Cull", "_ColorMode", "_SoftParticlesEnabled",
                                         "_CameraFadingEnabled", "_DistortionEnabled", "_FlipbookMode", "_LightingEnabled", "_EmissionEnabled",
                                         "_Cutoff", "_InvFade" })
                if (m.HasProperty(prop)) floats[prop] = m.GetFloat(prop);
            o["floats"] = floats;
            o["tiling"] = m.HasProperty("_MainTex") ? new Newtonsoft.Json.Linq.JArray(m.GetTextureScale("_MainTex").x, m.GetTextureScale("_MainTex").y) : null;
            o["offset"] = m.HasProperty("_MainTex") ? new Newtonsoft.Json.Linq.JArray(m.GetTextureOffset("_MainTex").x, m.GetTextureOffset("_MainTex").y) : null;
            // Every property the material's shader declares, by the shader's own list, as the material holds it now: what its
            // program reads (the procedural glow's Circle Min/Max and Max Value, the ubershader's HDR multiplier and dissolve).
            // The material's saved properties also keep values of properties its shader no longer has; these are only the live ones.
            var props = new Newtonsoft.Json.Linq.JObject();
            var shader = m.shader;
            if (shader != null)
                for (int i = 0; i < shader.GetPropertyCount(); i++)
                {
                    string name = shader.GetPropertyName(i);
                    switch (shader.GetPropertyType(i))
                    {
                        case UnityEngine.Rendering.ShaderPropertyType.Float:
                        case UnityEngine.Rendering.ShaderPropertyType.Range:
                            props[name] = m.GetFloat(name); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Int:
                            props[name] = m.GetInteger(name); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Color:
                            props[name] = Jc(m.GetColor(name)); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Vector:
                            var v = m.GetVector(name);
                            props[name] = new Newtonsoft.Json.Linq.JArray(v.x, v.y, v.z, v.w); break;
                    }
                }
            o["properties"] = props;
            // Each of its pictures as the game reads it: size, filter, smaller copies (1 = none), wrap.
            var info = new Newtonsoft.Json.Linq.JObject();
            foreach (var prop in m.GetTexturePropertyNames())
            {
                Texture t;
                try { t = m.GetTexture(prop); } catch (Exception) { continue; }
                if (t == null) continue;
                info[prop] = new Newtonsoft.Json.Linq.JObject
                {
                    ["name"] = t.name, ["size"] = new Newtonsoft.Json.Linq.JArray(t.width, t.height), ["filter"] = t.filterMode.ToString(),
                    ["mipmaps"] = t is Texture2D tt ? (int?)tt.mipmapCount : null, ["wrap"] = t.wrapMode.ToString(),
                };
            }
            o["textureInfo"] = info;
            return o;
        }

        private static Newtonsoft.Json.Linq.JObject ParticlesJson(ParticleSystem ps)
        {
            var root = new Newtonsoft.Json.Linq.JObject();
            var tr = ps.transform;
            root["path"] = FullPath(tr);
            root["active"] = ps.gameObject.activeInHierarchy;
            root["gravity"] = Jv(Gravity());
            root["seed"] = ps.useAutoRandomSeed ? null : (uint?)ps.randomSeed;

            var transform = new Newtonsoft.Json.Linq.JObject();
            transform["local"] = Jv(tr.localPosition);
            transform["localScale"] = Jv(tr.localScale);
            transform["localRot"] = Jv(tr.localEulerAngles);
            transform["lossy"] = Jv(tr.lossyScale);
            transform["rot"] = Jv(tr.eulerAngles);
            transform["world"] = Jv(tr.position);
            // Under its level root (5_Levels/<level>): where the system sits in the level it belongs to.
            Transform level = null;
            for (var p = tr.parent; p != null; p = p.parent)
                if (p.parent != null && p.parent.name == "5_Levels") { level = p; break; }
            if (level != null)
            {
                var lo = new Newtonsoft.Json.Linq.JObject();
                lo["level"] = level.name;
                lo["position"] = Jv(level.InverseTransformPoint(tr.position));
                lo["rotation"] = Jv((Quaternion.Inverse(level.rotation) * tr.rotation).eulerAngles);
                var ls = level.lossyScale; var ts = tr.lossyScale;
                lo["scale"] = Jv(new Vector3(ts.x / ls.x, ts.y / ls.y, ts.z / ls.z));
                transform["levelLocal"] = lo;
            }
            root["transform"] = transform;

            var main = ps.main;
            var m = new Newtonsoft.Json.Linq.JObject();
            m["duration"] = main.duration;
            m["loop"] = main.loop;
            m["prewarm"] = main.prewarm;
            m["startDelay"] = Jcurve(main.startDelay);
            m["startLifetime"] = Jcurve(main.startLifetime);
            m["startSpeed"] = Jcurve(main.startSpeed);
            m["startSize"] = Jcurve(main.startSize);
            m["startSize3D"] = main.startSize3D;
            if (main.startSize3D)
            {
                m["startSizeX"] = Jcurve(main.startSizeX);
                m["startSizeY"] = Jcurve(main.startSizeY);
                m["startSizeZ"] = Jcurve(main.startSizeZ);
            }
            m["startRotation3D"] = main.startRotation3D;
            m["startRotation"] = Jcurve(main.startRotation);
            if (main.startRotation3D)
            {
                m["startRotationX"] = Jcurve(main.startRotationX);
                m["startRotationY"] = Jcurve(main.startRotationY);
                m["startRotationZ"] = Jcurve(main.startRotationZ);
            }
            m["flipRotation"] = main.flipRotation;
            m["startColor"] = Jgrad(main.startColor);
            m["gravityModifier"] = Jcurve(main.gravityModifier);
            m["simulationSpace"] = main.simulationSpace.ToString();
            m["simulationSpeed"] = main.simulationSpeed;
            m["useUnscaledTime"] = main.useUnscaledTime;
            m["scalingMode"] = main.scalingMode.ToString();
            m["playOnAwake"] = main.playOnAwake;
            m["emitterVelocityMode"] = main.emitterVelocityMode.ToString();
            m["maxParticles"] = main.maxParticles;
            m["stopAction"] = main.stopAction.ToString();
            root["main"] = m;

            var em = ps.emission;
            var e = new Newtonsoft.Json.Linq.JObject();
            e["enabled"] = em.enabled;
            e["rateOverTime"] = Jcurve(em.rateOverTime);
            e["rateOverDistance"] = Jcurve(em.rateOverDistance);
            var bursts = new Newtonsoft.Json.Linq.JArray();
            for (int i = 0; i < em.burstCount; i++)
            {
                var b = em.GetBurst(i);
                var jb = new Newtonsoft.Json.Linq.JObject();
                jb["time"] = b.time;
                jb["count"] = Jcurve(b.count);
                jb["cycleCount"] = b.cycleCount;
                jb["repeatInterval"] = b.repeatInterval;
                jb["probability"] = b.probability;
                bursts.Add(jb);
            }
            e["bursts"] = bursts;
            root["emission"] = e;

            var sh = ps.shape;
            var s = new Newtonsoft.Json.Linq.JObject();
            s["enabled"] = sh.enabled;
            s["shapeType"] = sh.shapeType.ToString();
            s["radius"] = sh.radius;
            s["radiusThickness"] = sh.radiusThickness;
            s["radiusMode"] = sh.radiusMode.ToString();
            s["radiusSpread"] = sh.radiusSpread;
            s["angle"] = sh.angle;
            s["arc"] = sh.arc;
            s["arcMode"] = sh.arcMode.ToString();
            s["arcSpread"] = sh.arcSpread;
            s["length"] = sh.length;
            s["boxThickness"] = Jv(sh.boxThickness);
            s["position"] = Jv(sh.position);
            s["rotation"] = Jv(sh.rotation);
            s["scale"] = Jv(sh.scale);
            s["alignToDirection"] = sh.alignToDirection;
            s["randomDirectionAmount"] = sh.randomDirectionAmount;
            s["sphericalDirectionAmount"] = sh.sphericalDirectionAmount;
            s["randomPositionAmount"] = sh.randomPositionAmount;
            s["texture"] = sh.texture != null ? sh.texture.name : null;
            s["sprite"] = sh.sprite != null ? sh.sprite.name : null;
            root["shape"] = s;

            var mod = new Newtonsoft.Json.Linq.JObject();
            var vel = ps.velocityOverLifetime;
            mod["velocityOverLifetime"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = vel.enabled, ["x"] = Jcurve(vel.x), ["y"] = Jcurve(vel.y), ["z"] = Jcurve(vel.z),
                ["space"] = vel.space.ToString(), ["orbitalX"] = Jcurve(vel.orbitalX), ["orbitalY"] = Jcurve(vel.orbitalY),
                ["orbitalZ"] = Jcurve(vel.orbitalZ), ["radial"] = Jcurve(vel.radial), ["speedModifier"] = Jcurve(vel.speedModifier),
            };
            var lim = ps.limitVelocityOverLifetime;
            mod["limitVelocityOverLifetime"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = lim.enabled, ["limit"] = Jcurve(lim.limit), ["limitX"] = Jcurve(lim.limitX), ["limitY"] = Jcurve(lim.limitY),
                ["limitZ"] = Jcurve(lim.limitZ), ["separateAxes"] = lim.separateAxes, ["space"] = lim.space.ToString(),
                ["dampen"] = lim.dampen, ["drag"] = Jcurve(lim.drag), ["multiplyDragByParticleSize"] = lim.multiplyDragByParticleSize,
                ["multiplyDragByParticleVelocity"] = lim.multiplyDragByParticleVelocity,
            };
            var force = ps.forceOverLifetime;
            mod["forceOverLifetime"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = force.enabled, ["x"] = Jcurve(force.x), ["y"] = Jcurve(force.y), ["z"] = Jcurve(force.z),
                ["space"] = force.space.ToString(), ["randomized"] = force.randomized,
            };
            var col = ps.colorOverLifetime;
            mod["colorOverLifetime"] = new Newtonsoft.Json.Linq.JObject { ["enabled"] = col.enabled, ["color"] = Jgrad(col.color) };
            var size = ps.sizeOverLifetime;
            mod["sizeOverLifetime"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = size.enabled, ["size"] = Jcurve(size.size), ["separateAxes"] = size.separateAxes,
                ["x"] = Jcurve(size.x), ["y"] = Jcurve(size.y), ["z"] = Jcurve(size.z),
            };
            var rot = ps.rotationOverLifetime;
            mod["rotationOverLifetime"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = rot.enabled, ["z"] = Jcurve(rot.z), ["separateAxes"] = rot.separateAxes,
                ["x"] = Jcurve(rot.x), ["y"] = Jcurve(rot.y),
            };
            var noise = ps.noise;
            mod["noise"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = noise.enabled, ["separateAxes"] = noise.separateAxes, ["strength"] = Jcurve(noise.strength),
                ["strengthX"] = Jcurve(noise.strengthX), ["strengthY"] = Jcurve(noise.strengthY), ["strengthZ"] = Jcurve(noise.strengthZ),
                ["frequency"] = noise.frequency, ["damping"] = noise.damping, ["octaveCount"] = noise.octaveCount,
                ["octaveMultiplier"] = noise.octaveMultiplier, ["octaveScale"] = noise.octaveScale, ["quality"] = noise.quality.ToString(),
                ["scrollSpeed"] = Jcurve(noise.scrollSpeed), ["remapEnabled"] = noise.remapEnabled, ["remap"] = Jcurve(noise.remap),
                ["positionAmount"] = Jcurve(noise.positionAmount), ["rotationAmount"] = Jcurve(noise.rotationAmount),
                ["sizeAmount"] = Jcurve(noise.sizeAmount),
            };
            var sheet = ps.textureSheetAnimation;
            var sprites = new Newtonsoft.Json.Linq.JArray();
            if (sheet.mode == ParticleSystemAnimationMode.Sprites)
                for (int i = 0; i < sheet.spriteCount; i++) { var sp = sheet.GetSprite(i); sprites.Add(sp != null ? sp.name : null); }
            mod["textureSheetAnimation"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = sheet.enabled, ["mode"] = sheet.mode.ToString(), ["numTilesX"] = sheet.numTilesX, ["numTilesY"] = sheet.numTilesY,
                ["animation"] = sheet.animation.ToString(), ["rowMode"] = sheet.rowMode.ToString(), ["rowIndex"] = sheet.rowIndex,
                ["frameOverTime"] = Jcurve(sheet.frameOverTime), ["startFrame"] = Jcurve(sheet.startFrame), ["cycleCount"] = sheet.cycleCount,
                ["flipU"] = sheet.flipU, ["flipV"] = sheet.flipV, ["sprites"] = sprites,
            };
            var tr2 = ps.trails;
            mod["trails"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = tr2.enabled, ["ratio"] = tr2.ratio, ["lifetime"] = Jcurve(tr2.lifetime),
                ["minVertexDistance"] = tr2.minVertexDistance, ["worldSpace"] = tr2.worldSpace, ["dieWithParticles"] = tr2.dieWithParticles,
                ["sizeAffectsWidth"] = tr2.sizeAffectsWidth, ["sizeAffectsLifetime"] = tr2.sizeAffectsLifetime,
                ["inheritParticleColor"] = tr2.inheritParticleColor, ["colorOverLifetime"] = Jgrad(tr2.colorOverLifetime),
                ["widthOverTrail"] = Jcurve(tr2.widthOverTrail), ["colorOverTrail"] = Jgrad(tr2.colorOverTrail),
                // One trail a particle or ribbons through them; how the picture lies along it.
                ["mode"] = tr2.mode.ToString(), ["textureMode"] = tr2.textureMode.ToString(), ["textureScale"] = new Newtonsoft.Json.Linq.JArray(tr2.textureScale.x, tr2.textureScale.y),
                ["ribbonCount"] = tr2.ribbonCount, ["splitSubEmitterRibbons"] = tr2.splitSubEmitterRibbons,
                ["attachRibbonsToTransform"] = tr2.attachRibbonsToTransform,
            };
            var subs = ps.subEmitters;
            var subList = new Newtonsoft.Json.Linq.JArray();
            for (int i = 0; i < subs.subEmittersCount; i++)
                subList.Add(new Newtonsoft.Json.Linq.JObject
                {
                    ["type"] = subs.GetSubEmitterType(i).ToString(),
                    ["system"] = subs.GetSubEmitterSystem(i) != null ? FullPath(subs.GetSubEmitterSystem(i).transform) : null,
                });
            mod["subEmitters"] = new Newtonsoft.Json.Linq.JObject { ["enabled"] = subs.enabled, ["emitters"] = subList };
            var coll = ps.collision;
            mod["collision"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = coll.enabled, ["type"] = coll.type.ToString(), ["mode"] = coll.mode.ToString(),
                ["dampen"] = Jcurve(coll.dampen), ["bounce"] = Jcurve(coll.bounce), ["lifetimeLoss"] = Jcurve(coll.lifetimeLoss),
            };
            mod["lights"] = new Newtonsoft.Json.Linq.JObject { ["enabled"] = ps.lights.enabled };
            mod["externalForces"] = new Newtonsoft.Json.Linq.JObject
            {
                ["enabled"] = ps.externalForces.enabled, ["multiplier"] = ps.externalForces.multiplier,
            };
            root["modules"] = mod;

            var r = ps.GetComponent<ParticleSystemRenderer>();
            if (r != null)
            {
                var rj = new Newtonsoft.Json.Linq.JObject();
                rj["enabled"] = r.enabled;
                rj["renderMode"] = r.renderMode.ToString();
                rj["alignment"] = r.alignment.ToString();
                rj["sortMode"] = r.sortMode.ToString();
                rj["sortingLayer"] = r.sortingLayerName;
                rj["sortingOrder"] = r.sortingOrder;
                rj["sortingFudge"] = r.sortingFudge;
                rj["minParticleSize"] = r.minParticleSize;
                rj["maxParticleSize"] = r.maxParticleSize;
                rj["pivot"] = Jv(r.pivot);
                rj["flip"] = Jv(r.flip);
                rj["lengthScale"] = r.lengthScale;
                rj["velocityScale"] = r.velocityScale;
                // How a stretched billboard stretches: along its motion as the camera sees it (off, the legacy way) or freely in 3D.
                rj["freeformStretching"] = r.freeformStretching;
                rj["rotateWithStretchDirection"] = r.rotateWithStretchDirection;
                rj["cameraVelocityScale"] = r.cameraVelocityScale;
                rj["normalDirection"] = r.normalDirection;
                rj["allowRoll"] = r.allowRoll;
                rj["maskInteraction"] = r.maskInteraction.ToString();
                rj["material"] = Jmaterial(r.sharedMaterial);
                rj["trailMaterial"] = Jmaterial(r.trailMaterial);
                root["renderer"] = rj;
            }

            // Weather: Weather_System_<Outside|Inside>/Prefab_<Rainy|Snowy>_Day/... - which, and where it is
            // relative to the camera (what the editor lays it out by).
            string path = FullPath(tr);
            var parts = path.Split('/');
            if (parts.Length > 1 && parts[0].StartsWith("Weather_System_", StringComparison.Ordinal))
            {
                var w = new Newtonsoft.Json.Linq.JObject();
                w["form"] = parts[0].Substring("Weather_System_".Length);
                w["kind"] = parts.Length > 1 && parts[1].IndexOf("Rain", StringComparison.OrdinalIgnoreCase) >= 0 ? "Rain" : "Snow";
                var cam = Camera.main;
                if (cam != null)
                {
                    w["position"] = Jv(tr.position - cam.transform.position);
                    w["camera"] = Jv(cam.transform.position);
                    w["cameraOrthographicSize"] = cam.orthographicSize;
                }
                root["weather"] = w;
            }
            return root;
        }

        private static string On(bool on) => on ? "on" : "off";

        private static string V3(Vector3 v) => N(v.x, "0.###") + "," + N(v.y, "0.###") + "," + N(v.z, "0.###");

        private static string Rgba(Color c)
            => "#" + ((Color32)c).r.ToString("X2") + ((Color32)c).g.ToString("X2") + ((Color32)c).b.ToString("X2") + ((Color32)c).a.ToString("X2");

        private static string Curve(ParticleSystem.MinMaxCurve c)
        {
            switch (c.mode)
            {
                case ParticleSystemCurveMode.Constant: return N(c.constant, "0.###");
                case ParticleSystemCurveMode.TwoConstants: return N(c.constantMin, "0.###") + ".." + N(c.constantMax, "0.###");
                case ParticleSystemCurveMode.Curve: return "curve*" + N(c.curveMultiplier, "0.###") + Keys(c.curve);
                default: return "curves*" + N(c.curveMultiplier, "0.###") + Keys(c.curveMin) + Keys(c.curveMax);
            }
        }

        private static string Keys(AnimationCurve curve)
        {
            if (curve == null) return "()";
            return "(" + string.Join(" ", curve.keys.Select(k => N(k.time, "0.##") + ":" + N(k.value, "0.##")).ToArray()) + ")";
        }

        private static string Gradient(ParticleSystem.MinMaxGradient g)
        {
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Color: return Rgba(g.color);
                case ParticleSystemGradientMode.TwoColors: return Rgba(g.colorMin) + ".." + Rgba(g.colorMax);
                case ParticleSystemGradientMode.Gradient: return "gradient" + Stops(g.gradient);
                case ParticleSystemGradientMode.TwoGradients: return "gradients" + Stops(g.gradientMin) + Stops(g.gradientMax);
                default: return "random" + Stops(g.gradient);
            }
        }

        private static string Stops(UnityEngine.Gradient g)
        {
            if (g == null) return "()";
            return "(" + string.Join(" ", g.colorKeys.Select(k => N(k.time, "0.##") + ":" + Rgba(k.color).Substring(0, 7)).ToArray())
                   + " | " + string.Join(" ", g.alphaKeys.Select(k => N(k.time, "0.##") + ":" + N(k.alpha, "0.##")).ToArray()) + ")";
        }
    }
}
