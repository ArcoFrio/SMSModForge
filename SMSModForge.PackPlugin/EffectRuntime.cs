using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// A pack's effects (the FX tab, 1.10.0; Shared.Effects says what each template is).
    /// <para/>
    /// An effect is made when it plays and gone when it is done: one of the game's copied out of where the game keeps
    /// it (scripts and all taken off, so a copy cannot run the game's logic), or one ModForge builds - particles, the
    /// social points' motion, a flash, words that float up. "Change the game's" edits the game's own in place, once,
    /// when the pack loads.
    /// <para/>
    /// When: an action plays or stops it; or every frame its conditions are read - played each time they become
    /// true, or kept playing while they are; or each time something under an object turns on (each new Starmaker
    /// photo, though the photo before it was on until then).
    /// </summary>
    internal sealed class EffectsRegistry
    {
        internal sealed class Entry
        {
            public string Key;
            public JObject Def;
            public FX.Template Template;
            public string PlayWhen = FX.OnAction;
            public JArray Conditions;
            public string UnderPath;
            /// <summary>The word it shares with the effects it plays together with (Effects.TogetherField); null alone.</summary>
            public string Together;
            /// <summary>When and where its group last played (<see cref="EffectRuntime.PlayGroup"/>).</summary>
            public int PlayedFrame = -1;
            public float? PlayedX, PlayedY;
            public bool WasTrue;
            public bool Primed;
            public GameObject UnderRoot;
            public readonly HashSet<int> OnBefore = new HashSet<int>();
            public readonly List<Playing> Live = new List<Playing>();
        }

        internal readonly Dictionary<string, Entry> ByKey = new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>Templates played as they are, with nothing of the pack's set on them (a scene's effect,
        /// 2026-12-08), by template id: kept so what they made is swept when done.</summary>
        internal readonly Dictionary<string, Entry> Templates = new Dictionary<string, Entry>(StringComparer.Ordinal);
    }

    /// <summary>One effect on screen: what it is made of and when it ends.</summary>
    internal sealed class Playing
    {
        public GameObject Root;
        public float StopAt = float.PositiveInfinity;
        public bool Stopping;
        /// <summary>Particles: done when nothing is left alive. Others end themselves.</summary>
        public ParticleSystem[] Systems;
        public float MadeAt;
        /// <summary>The effect that was played: this one, or the one it plays together with.</summary>
        public EffectsRegistry.Entry PlayedBy;
    }

    internal static class EffectRuntime
    {
        private const string Tag = "[SMSModForge.PackPlugin] ";

        // ── Building the pack's effects ────────────────────────────────────────────────────────────

        public static void BuildAll(PackContext ctx, ManualLogSource log)
        {
            ctx.Effects = new EffectsRegistry();
            var list = ctx.Pack?.Root[FX.ListKey] as JArray;
            if (list == null || list.Count == 0) return;
            int made = 0;
            foreach (var item in list)
            {
                var def = item as JObject;
                if (def == null) continue;
                string key = (string)def[FX.KeyField];
                if (string.IsNullOrEmpty(key)) continue;
                var template = FX.Find((string)def[FX.TemplateField]);
                if (template == null)
                {
                    log?.LogWarning(Tag + "Effect '" + key + "' of " + ctx.PackId + ": no template '" + (string)def[FX.TemplateField] + "'.");
                    continue;
                }
                var entry = new EffectsRegistry.Entry
                {
                    Key = key,
                    Def = def,
                    Template = template,
                    PlayWhen = (string)def[FX.PlayWhenField] ?? FX.OnAction,
                    Conditions = def[FX.ConditionsField] as JArray ?? new JArray(),
                    UnderPath = (string)def[FX.UnderField],
                    Together = (string)def[FX.TogetherField],
                };
                if (string.IsNullOrEmpty(entry.Together) || IsChangeOfGames(entry)) entry.Together = null;
                ctx.Effects.ByKey[key] = entry;
                made++;

                if (template.CanChangeGames && ((bool?)def[FX.ChangesGameField] ?? false))
                {
                    try { ChangeGames(entry, ctx, log); }
                    catch (Exception ex) { log?.LogWarning(Tag + "Effect '" + key + "' could not change the game's: " + ex.Message); }
                }
            }
            log?.LogInfo(Tag + ctx.PackId + ": " + made + " effect(s).");
        }

        // ── Playing and stopping ───────────────────────────────────────────────────────────────────

        /// <summary>Play the pack's effect <paramref name="key"/>; at (<paramref name="x"/>, <paramref name="y"/>)
        /// of the screen when given, else where the effect says.</summary>
        public static bool Play(PackContext ctx, string key, float? x = null, float? y = null)
        {
            var entry = Find(ctx, key);
            if (entry == null) return false;
            if (IsChangeOfGames(entry))
            {
                ctx.Log?.LogInfo(Tag + "Effect '" + key + "' changes the game's own: the game plays it.");
                return false;
            }
            return entry.Together == null ? PlayOne(entry, entry, ctx, x, y) : PlayGroup(entry, ctx, x, y);
        }

        private static bool PlayOne(EffectsRegistry.Entry entry, EffectsRegistry.Entry playedBy, PackContext ctx, float? x, float? y)
        {
            Playing p = null;
            try { p = Make(entry, ctx, x, y); }
            catch (Exception ex) { ctx.Log?.LogWarning(Tag + "Effect '" + entry.Key + "' could not play: " + ex); }
            if (p == null) return false;
            p.PlayedBy = playedBy;
            entry.Live.Add(p);
            return true;
        }

        // ── Effects that play together (2.0.0) ─────────────────────────────────────────────────────

        /// <summary>The effects that play together with <paramref name="entry"/>, itself among them.</summary>
        private static IEnumerable<EffectsRegistry.Entry> GroupOf(EffectsRegistry.Entry entry, PackContext ctx)
            => entry.Together == null ? new[] { entry }
             : ctx.Effects.ByKey.Values.Where(e => e.Together == entry.Together);

        /// <summary>
        /// Play <paramref name="entry"/> and the effects it plays together with. Given a place by an action, the others are moved as
        /// far as it is, so they stay as they were set beside each other. What names several of them at once - two rules that come
        /// true together, two actions of one list - plays them once: a frame plays a group once at one place.
        /// </summary>
        private static bool PlayGroup(EffectsRegistry.Entry entry, PackContext ctx, float? x, float? y)
        {
            if (entry.PlayedFrame == Time.frameCount && entry.PlayedX == x && entry.PlayedY == y) return true;
            float? dx = null, dy = null;
            if (x.HasValue || y.HasValue)
            {
                var own = OwnPlace(entry);
                if (x.HasValue) dx = x.Value - own.x;
                if (y.HasValue) dy = y.Value - own.y;
            }
            bool played = false;
            foreach (var e in GroupOf(entry, ctx).ToList())
            {
                e.PlayedFrame = Time.frameCount;
                e.PlayedX = x;
                e.PlayedY = y;
                // One that keeps going is there already when its fellow plays again (a burst over a fog): no second fog on the first.
                if (e != entry && e.Template.Loops && !x.HasValue && !y.HasValue && e.Live.Any(p => !p.Stopping && p.PlayedBy == entry)) continue;
                float? ex = x, ey = y;
                if (e != entry && (dx.HasValue || dy.HasValue))
                {
                    var own = OwnPlace(e);
                    ex = dx.HasValue ? own.x + dx.Value : (float?)null;
                    ey = dy.HasValue ? own.y + dy.Value : (float?)null;
                }
                played |= PlayOne(e, entry, ctx, ex, ey);
            }
            return played;
        }

        /// <summary>Where an effect plays when nothing says where, as fractions of the screen from the bottom left.</summary>
        private static Vector2 OwnPlace(EffectsRegistry.Entry e)
        {
            Vector2 home;
            switch (e.Template.Kind)
            {
                case FX.Kind.Points: home = new Vector2(FX.PointsStartX, FX.PointsStartY); break;
                case FX.Kind.Popup: home = new Vector2(PopupX, PopupY); break;
                case FX.Kind.Flash: home = new Vector2(0.5f, 0.5f); break;
                default:
                    if (e.Template.IsVanilla)
                    {
                        var source = TransformExtensions.ResolveGameObject(e.Template.GamePath);
                        var cam = Camera.main;
                        home = source != null && cam != null ? (Vector2)cam.WorldToViewportPoint(source.transform.position) : new Vector2(0.5f, 0.5f);
                    }
                    else home = ForgeShapes.Home(e.Template.Name);
                    break;
            }
            return new Vector2(F(e.Def, FX.XField, home.x), F(e.Def, FX.YField, home.y));
        }

        /// <summary>
        /// Play a template as it is, with nothing set on it (a scene's effect: the game's pink flash, its heart
        /// shower...). One of the pack's effects by key plays as <see cref="Play"/> plays it.
        /// </summary>
        public static bool PlayTemplateOrKey(PackContext ctx, string idOrKey)
        {
            if (string.IsNullOrEmpty(idOrKey) || ctx == null) return false;
            var template = FX.Find(idOrKey);
            if (template == null) return Play(ctx, idOrKey);
            if (ctx.Effects == null) ctx.Effects = new EffectsRegistry();
            EffectsRegistry.Entry entry;
            if (!ctx.Effects.Templates.TryGetValue(template.Id, out entry))
            {
                entry = new EffectsRegistry.Entry
                {
                    Key = template.Name,
                    Def = new JObject { [FX.TemplateField] = template.Id },
                    Template = template,
                    Conditions = new JArray(),
                };
                ctx.Effects.Templates[template.Id] = entry;
            }
            Playing p = null;
            try { p = Make(entry, ctx, null, null); }
            catch (Exception ex) { ctx.Log?.LogWarning(Tag + "Effect '" + template.Id + "' could not play: " + ex); }
            if (p == null) return false;
            entry.Live.Add(p);
            return true;
        }

        /// <summary>Stop it: particles stop coming and those out finish; the rest end now.</summary>
        public static void Stop(PackContext ctx, string key)
        {
            var entry = Find(ctx, key);
            if (entry == null) return;
            foreach (var e in GroupOf(entry, ctx))
                foreach (var p in e.Live) StopOne(p);
        }

        private static void StopOne(Playing p)
        {
            if (p.Stopping) return;
            p.Stopping = true;
            if (p.Systems != null && p.Root != null)
            {
                foreach (var ps in p.Systems)
                    if (ps != null) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
            else if (p.Root != null) UnityEngine.Object.Destroy(p.Root);
        }

        private static EffectsRegistry.Entry Find(PackContext ctx, string key)
        {
            if (ctx?.Effects == null || string.IsNullOrEmpty(key)) return null;
            EffectsRegistry.Entry entry;
            if (ctx.Effects.ByKey.TryGetValue(key, out entry)) return entry;
            ctx.Log?.LogWarning(Tag + "No effect '" + key + "' in " + ctx.PackId + ".");
            return null;
        }

        private static bool IsChangeOfGames(EffectsRegistry.Entry e)
            => e.Template.CanChangeGames && ((bool?)e.Def[FX.ChangesGameField] ?? false);

        // ── Every frame ────────────────────────────────────────────────────────────────────────────

        public static void Tick(PackContext ctx)
        {
            if (ctx?.Effects == null) return;
            foreach (var played in ctx.Effects.Templates.Values) Sweep(played);
            if (ctx.Effects.ByKey.Count == 0) return;
            foreach (var entry in ctx.Effects.ByKey.Values)
            {
                Sweep(entry);
                if (IsChangeOfGames(entry)) continue;
                switch (entry.PlayWhen)
                {
                    case FX.WhenTrue:
                    case FX.WhileTrue:
                    {
                        bool now = AllPass(entry.Conditions, ctx);
                        if (entry.PlayWhen == FX.WhenTrue)
                        {
                            if (now && !entry.WasTrue) Play(ctx, entry.Key);
                        }
                        else
                        {
                            bool playing = entry.Live.Any(p => !p.Stopping);
                            if (now && !playing) Play(ctx, entry.Key);
                            else if (!now && entry.Together == null && playing) foreach (var p in entry.Live) StopOne(p);
                            // One of several that play together stops what it started, theirs too, and leaves what another started.
                            else if (!now && entry.Together != null)
                                foreach (var e in GroupOf(entry, ctx))
                                    foreach (var p in e.Live) if (p.PlayedBy == entry) StopOne(p);
                        }
                        entry.WasTrue = now;
                        break;
                    }
                    case FX.WhenUnderTurnsOn:
                        TickUnder(entry, ctx);
                        break;
                }
            }
        }

        private static bool AllPass(JArray conditions, PackContext ctx)
        {
            foreach (var c in conditions)
                if (c is JObject co && !ConditionEvaluator.Evaluate(co, ctx.Vars, ctx.Log, ctx.PackId)) return false;
            return true;
        }

        /// <summary>Something under the object turned on since the last frame: played, once per thing that
        /// did. The first look only learns what is on already.</summary>
        private static void TickUnder(EffectsRegistry.Entry entry, PackContext ctx)
        {
            if (string.IsNullOrEmpty(entry.UnderPath)) return;
            if (entry.UnderRoot == null)
            {
                entry.UnderRoot = TransformExtensions.ResolveGameObject(entry.UnderPath);
                if (entry.UnderRoot == null) return;
            }
            var root = entry.UnderRoot.transform;
            bool fired = false;
            var now = new HashSet<int>();
            for (int i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i).gameObject;
                if (!child.activeInHierarchy) continue;
                int id = child.GetInstanceID();
                now.Add(id);
                if (entry.Primed && !entry.OnBefore.Contains(id)) fired = true;
            }
            entry.OnBefore.Clear();
            entry.OnBefore.UnionWith(now);
            entry.Primed = true;
            if (fired && AllPass(entry.Conditions, ctx)) Play(ctx, entry.Key);
        }

        /// <summary>Effects that are done, gone: particles with nothing left alive, timed ones past their time.</summary>
        private static void Sweep(EffectsRegistry.Entry entry)
        {
            for (int i = entry.Live.Count - 1; i >= 0; i--)
            {
                var p = entry.Live[i];
                if (p.Root == null) { entry.Live.RemoveAt(i); continue; }
                if (!p.Stopping && Time.time >= p.StopAt) StopOne(p);
                if (p.Systems != null && (p.Stopping || !entry.Template.Loops))
                {
                    bool alive = false;
                    foreach (var ps in p.Systems)
                        if (ps != null && ps.IsAlive(false)) { alive = true; break; }
                    // A copy plays a frame before IsAlive can say anything.
                    if (!alive && Time.time - p.MadeAt > 0.25f)
                    {
                        UnityEngine.Object.Destroy(p.Root);
                        entry.Live.RemoveAt(i);
                    }
                }
            }
        }

        // ── Making one ─────────────────────────────────────────────────────────────────────────────

        private static Transform _root;

        /// <summary>Where every effect on screen lives: one object at the scene's root.</summary>
        private static Transform Root
        {
            get
            {
                if (_root == null) _root = new GameObject("SMSModForge Effects").transform;
                return _root;
            }
        }

        private static Playing Make(EffectsRegistry.Entry e, PackContext ctx, float? x, float? y)
        {
            Playing p;
            switch (e.Template.Kind)
            {
                case FX.Kind.Points: p = MakePoints(e, ctx, x, y); break;
                case FX.Kind.Flash: p = MakeFlash(e); break;
                case FX.Kind.Popup: p = MakePopup(e, ctx, x, y); break;
                default: p = e.Template.IsVanilla ? CopyGames(e, ctx, x, y) : BuildParticles(e, ctx, x, y); break;
            }
            if (p == null) return null;
            p.MadeAt = Time.time;
            float seconds = F(e.Def, FX.SecondsField, 0f);
            if (seconds > 0f && e.Template.Kind == FX.Kind.Particles) p.StopAt = Time.time + seconds;
            return p;
        }

        // ── An object's effect, in a place (1.10.0) ────────────────────────────────────────────────

        /// <summary>
        /// The effect an object of a place carries (its <c>effect</c>), made under the object: at the object, shown
        /// while it is - with its place, and by its own conditions - and played again each time it turns on.
        /// Particles start as the object does; the screen's effects (points, a flash, words) play each time it turns
        /// on.
        /// </summary>
        public static void Attach(GameObject go, JObject def, PackManifest pack, ManualLogSource log, string where)
        {
            if (go == null || def == null) return;
            var template = FX.Find((string)def[FX.TemplateField]);
            if (template == null)
            {
                log?.LogWarning(Tag + where + ": no effect template '" + (string)def[FX.TemplateField] + "'.");
                return;
            }
            var ctx = new PackContext { PackId = pack?.PackId, Pack = pack, Log = log, Effects = new EffectsRegistry() };
            var entry = new EffectsRegistry.Entry { Key = go.name, Def = def, Template = template };
            if (template.Kind != FX.Kind.Particles)
            {
                var player = go.AddComponent<EffectOnEnable>();
                player.Play = () => Make(entry, ctx, null, null);
                return;
            }
            // Particles, made switched off under the object, then left to start with it (play on awake).
            Playing p = template.IsVanilla ? CopyGames(entry, ctx, null, null, under: go.transform) : BuildParticles(entry, ctx, null, null, under: go.transform);
            if (p?.Systems == null) return;
            foreach (var ps in p.Systems)
            {
                var main = ps.main;
                main.playOnAwake = true;
                // One that runs its course plays again each time the object turns on; one that loops, loops.
                if (!template.Loops) main.loop = false;
            }
        }

        // ── Particles: one of the game's ───────────────────────────────────────────────────────────

        private static Playing CopyGames(EffectsRegistry.Entry e, PackContext ctx, float? x, float? y, Transform under = null)
        {
            var source = TransformExtensions.ResolveGameObject(e.Template.GamePath);
            if (source == null)
            {
                ctx.Log?.LogWarning(Tag + "Effect '" + e.Key + "': the game has no '" + e.Template.GamePath + "' (a game update?).");
                return null;
            }
            // Copied under a parent that is off, so nothing on the copy wakes before its scripts are taken off: a
            // copied Trigger would run the game's logic (RipPayout's sets the game's variables), a copied Volume
            // tints the whole screen.
            var hold = new GameObject("SMSModForge effect being made");
            hold.SetActive(false);
            var copy = UnityEngine.Object.Instantiate(source, hold.transform, false);
            copy.name = "Effect " + ctx.PackId + "." + e.Key;
            foreach (var b in copy.GetComponentsInChildren<MonoBehaviour>(true))
                if (b != null) UnityEngine.Object.DestroyImmediate(b);

            float scale = F(e.Def, FX.ScaleField, 1f);
            var systems = copy.GetComponentsInChildren<ParticleSystem>(true);
            // A system on the copy itself that scales by its own scale alone (Local: the seagulls) ignores every parent's: the
            // copy's own scale is all of its size, so Scale goes there and only there - never on its start size as well, which
            // drew the seagulls four times as big at Scale 2 (measured in the game, S30, after 1.10.1).
            var own = copy.GetComponent<ParticleSystem>();
            var ownScaleOnly = own != null && own.main.scalingMode == ParticleSystemScalingMode.Local ? own : null;
            if (under != null)
            {
                // An object's effect: at the object, as big as the game has it, starting with the object.
                copy.transform.SetParent(under, false);
                UnityEngine.Object.Destroy(hold);
                copy.transform.localPosition = Offset(e.Def);
                copy.transform.rotation = source.transform.rotation;
                if (ownScaleOnly != null)
                {
                    // Its own scale as the game's, times Scale - not divided by the object's, which it ignores: an object
                    // twice the size drew its seagulls half as big (S30).
                    copy.transform.localScale = source.transform.localScale * scale;
                }
                else
                {
                    var parent = under.lossyScale;
                    var want = source.transform.lossyScale * scale;
                    copy.transform.localScale = new Vector3(Div(want.x, parent.x), Div(want.y, parent.y), Div(want.z, parent.z));
                }
                foreach (var ps in systems) ps.gameObject.SetActive(true);
                Adjust(e, ctx, systems, scale, forge: false, scaledByItsOwn: ownScaleOnly);
                copy.SetActive(true);
                return new Playing { Root = copy, Systems = systems };
            }

            copy.transform.SetParent(Root, false);
            UnityEngine.Object.Destroy(hold);
            copy.transform.rotation = source.transform.rotation;
            // On the screen too, as big as the game has it: a Local system's own scale is all its size (the source's lossy scale
            // drew the seagulls at 0.79 of the game's: S34, after 1.10.1); any other's is its lossy scale under the root.
            copy.transform.localScale = (ownScaleOnly != null ? source.transform.localScale : source.transform.lossyScale) * scale;
            copy.transform.position = Where(e, x, y, source.transform.position);
            copy.SetActive(true);

            Adjust(e, ctx, systems, scale, forge: false, scaledByItsOwn: ownScaleOnly);
            foreach (var ps in systems)
            {
                ps.gameObject.SetActive(true);
                ps.Clear(false);
                ps.Play(false);
            }
            return new Playing { Root = copy, Systems = systems };
        }

        /// <summary>The game's own effect changed where it is, for as long as the pack runs: its picture, colour,
        /// how many, size, speed, how long each lasts. The social points: their picture, how many each photo
        /// gets, how far they spread, how long they float and fly.</summary>
        private static void ChangeGames(EffectsRegistry.Entry e, PackContext ctx, ManualLogSource log)
        {
            var target = TransformExtensions.ResolveGameObject(e.Template.GamePath);
            if (target == null)
            {
                log?.LogWarning(Tag + "Effect '" + e.Key + "': the game has no '" + e.Template.GamePath + "' to change.");
                return;
            }
            if (e.Template.Kind == FX.Kind.Points)
            {
                GamePoints.Change(target, e.Def, ctx, log);
                return;
            }
            if (e.Template.Kind == FX.Kind.Flash)
            {
                // The flash is this picture faded in and out by its canvas group (the game's scenes and a pack's alike): its colour
                // is all there is to it, the alpha how strong at its height.
                var image = target.GetComponent<Image>();
                var colour = Colour((string)e.Def[FX.ColorField]);
                if (image != null && colour.HasValue) image.color = colour.Value;
                log?.LogInfo(Tag + "Effect '" + e.Key + "' changed the game's " + e.Template.GamePath + ".");
                return;
            }
            var systems = target.GetComponentsInChildren<ParticleSystem>(true);
            float scale = F(e.Def, FX.ScaleField, 1f);
            // Scale sizes the object itself, as it does a copy's (2.0.0): only its systems' start sizes took it before, so on the
            // effects that go by their object's size - most of them - it did nothing where the effect is the game's.
            var own = target.GetComponent<ParticleSystem>();
            var ownScaleOnly = own != null && own.main.scalingMode == ParticleSystemScalingMode.Local ? own : null;
            if (!Mathf.Approximately(scale, 1f)) target.transform.localScale *= scale;
            Adjust(e, ctx, systems, scale, forge: false, keepLayers: true, scaledByItsOwn: ownScaleOnly);
            log?.LogInfo(Tag + "Effect '" + e.Key + "' changed the game's " + e.Template.GamePath + ".");
        }

        // ── Particles: ModForge's own ──────────────────────────────────────────────────────────────

        private static float Div(float a, float b) => Mathf.Abs(b) < 1e-5f ? a : a / b;

        private static Playing BuildParticles(EffectsRegistry.Entry e, PackContext ctx, float? x, float? y, Transform under = null)
        {
            var go = new GameObject("Effect " + ctx.PackId + "." + e.Key);
            go.SetActive(false);
            go.transform.SetParent(under ?? Root, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var r = go.GetComponent<ParticleSystemRenderer>();
            ForgeShapes.Shape(e.Template.Name, ps, r);
            float scale = F(e.Def, FX.ScaleField, 1f);
            var systems = new[] { ps };
            if (under != null)
            {
                // An object's effect: at the object, at the game's scale whatever the object's, starting with it.
                var parent = under.lossyScale;
                go.transform.localPosition = Offset(e.Def);
                go.transform.localScale = new Vector3(Div(scale, parent.x), Div(scale, parent.y), Div(scale, parent.z));
                Adjust(e, ctx, systems, scale, forge: true);
                go.SetActive(true);
                return new Playing { Root = go, Systems = systems };
            }
            go.transform.localScale = Vector3.one * scale;
            var home = ForgeShapes.Home(e.Template.Name);
            go.transform.position = Where(e, x, y, ViewportToWorld(home.x, home.y));
            Adjust(e, ctx, systems, scale, forge: true);
            go.SetActive(true);
            ps.Play(false);
            return new Playing { Root = go, Systems = systems };
        }

        // ── What an author changes on particles ────────────────────────────────────────────────────

        /// <param name="scaledByItsOwn">A system whose own transform already carries <paramref name="scale"/> and which scales by it
        /// (Local, on the copy itself): it takes no scale on its start size as well.</param>
        private static void Adjust(EffectsRegistry.Entry e, PackContext ctx, ParticleSystem[] systems, float scale, bool forge,
                                   bool keepLayers = false, ParticleSystem scaledByItsOwn = null)
        {
            var def = e.Def;
            float amount = F(def, FX.AmountField, 1f), size = F(def, FX.SizeField, 1f), speed = F(def, FX.SpeedField, 1f),
                  lifetime = F(def, FX.LifetimeField, 1f);
            float? gravity = def[FX.GravityField] != null ? F(def, FX.GravityField, 0f) : (float?)null;
            float areaW = F(def, FX.AreaWidthField, 1f), areaH = F(def, FX.AreaHeightField, 1f);
            Color? tint = Colour((string)def[FX.ColorField]);
            Texture texture = Picture(def, ctx);
            bool glow = (bool?)def[FX.GlowField] ?? false;

            string layer = (string)def[FX.LayerField] ?? e.Template.DefaultLayer;
            int lowest = int.MaxValue;
            foreach (var ps in systems)
            {
                var r0 = ps.GetComponent<ParticleSystemRenderer>();
                if (r0 != null) lowest = Math.Min(lowest, r0.sortingOrder);
            }
            if (lowest == int.MaxValue) lowest = 0;

            foreach (var ps in systems)
            {
                var main = ps.main;
                if (!Mathf.Approximately(amount, 1f))
                {
                    var em = ps.emission;
                    // Times as many, whatever the rate's form: both constants of a rate random between two, a curve's
                    // multiplier, a constant. Not through rateOverTimeMultiplier, which of two constants is the upper one
                    // alone: Amount 2 on the seagulls (2..1 a second) made a third more and Amount 0 left a bird (S30-S32,
                    // after 1.10.1).
                    em.rateOverTime = Times(em.rateOverTime, amount);
                    em.rateOverDistance = Times(em.rateOverDistance, amount);
                    for (int i = 0; i < em.burstCount; i++)
                    {
                        var b = em.GetBurst(i);
                        b.count = Times(b.count, amount);
                        em.SetBurst(i, b);
                    }
                    main.maxParticles = Mathf.Max(1, Mathf.CeilToInt(main.maxParticles * amount));
                }
                // Size, Speed and Lifetime: times as big, as fast, as long, for every particle - whatever the curve's form (Scaled).
                // Not through Unity's *Multiplier, which of a curve random between two constants is the upper one alone: Size 2 on
                // the fight cloud's 2..3 made 2..6, Lifetime 2 on the sparks' 2..1.5 made 2..3 (S33, after 1.10.1).
                if (!Mathf.Approximately(size, 1f)) ScaleStartSize(ref main, size);
                // Systems that ignore the scale of what they are under take it here - not one whose own scale has it already.
                if (!forge && !Mathf.Approximately(scale, 1f) && main.scalingMode != ParticleSystemScalingMode.Hierarchy && ps != scaledByItsOwn)
                    ScaleStartSize(ref main, scale);
                // Where they start: the emitter's shape stretched across the screen's width and height (Area), the particles as they were.
                if (!Mathf.Approximately(areaW, 1f) || !Mathf.Approximately(areaH, 1f)) StretchArea(ps, areaW, areaH);
                if (!Mathf.Approximately(speed, 1f))
                {
                    main.startSpeed = Scaled(main.startSpeed, speed);
                    var vel = ps.velocityOverLifetime;
                    if (vel.enabled) { vel.x = Scaled(vel.x, speed); vel.y = Scaled(vel.y, speed); vel.z = Scaled(vel.z, speed); }
                }
                if (!Mathf.Approximately(lifetime, 1f)) main.startLifetime = Scaled(main.startLifetime, lifetime);
                // Gravity sets the modifier of every particle: not gravityModifierMultiplier, which of a modifier random between
                // two constants is the upper one alone (the rain's drops, 0.2..2, at Gravity 0.7 were 0.2..0.7: S33, after 1.10.1).
                if (gravity.HasValue) main.gravityModifier = SetTo(main.gravityModifier, gravity.Value);
                if (tint.HasValue) main.startColor = Tinted(main.startColor, tint.Value);

                var r = ps.GetComponent<ParticleSystemRenderer>();
                if (r == null) continue;
                if (!keepLayers)
                {
                    r.sortingLayerName = layer == FX.Behind ? FX.BehindSortingLayer : FX.FrontSortingLayer;
                    r.sortingOrder = FX.SortingOrder + (r.sortingOrder - lowest);
                }
                // ModForge's own draw with one of the game's particle materials and the template's picture unless
                // the author gave one; the game's keep theirs unless the author gave one.
                var picture = texture ?? (forge ? GameTexture(e.Template.Texture) : null);
                if (picture != null || forge)
                {
                    // One of the game's pictures draws with a material of the game's that already draws it: the
                    // Cartoon FX pictures keep their shape in one channel, which a plain particle shader shows as
                    // squares (seen in the test copy). An author's own picture draws with the game's plain one.
                    var material = forge
                        ? (texture == null || IsGames(texture) ? ForgeShapes.MaterialFor(picture, glow) : ForgeShapes.Material(glow))
                        : r.sharedMaterial;
                    if (material != null)
                    {
                        material = new Material(material);
                        if (picture != null)
                        {
                            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", picture);
                            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", picture);
                            // A picture of the author's own is one picture, not the game's sheet of them.
                            var sheet = ps.textureSheetAnimation;
                            if (sheet.enabled && !forge) sheet.enabled = false;
                        }
                        r.sharedMaterial = material;
                    }
                }
            }
        }

        /// <summary>
        /// Where a system's particles start, times <paramref name="areaW"/> across the screen and <paramref name="areaH"/> up it
        /// (an effect's Area, after 1.10.1): of its shape's own axes, the one that lies most along the screen's width once turned - by
        /// the system's rotation in the world, then the shape's own, as Unity turns the shape - and the one most along its height,
        /// each stretched on the shape's scale. The game's rain is a rectangle laid flat (90 degrees about x): its height goes into
        /// the screen, and only its width is the screen's. The particles keep their size: only the shape is scaled.
        /// </summary>
        private static void StretchArea(ParticleSystem ps, float areaW, float areaH)
        {
            var shape = ps.shape;
            if (!shape.enabled) return;
            var turn = ps.transform.rotation * Quaternion.Euler(shape.rotation);
            var axes = new[] { Vector3.right, Vector3.up, Vector3.forward };
            var alongX = new double[3];
            var alongY = new double[3];
            for (int i = 0; i < 3; i++)
            {
                var a = turn * axes[i];
                alongX[i] = a.x;
                alongY[i] = a.y;
            }
            FX.AreaAxes(alongX, alongY, out int wide, out int tall);
            var sc = shape.scale;
            sc[wide] *= areaW;
            sc[tall] *= areaH;
            shape.scale = sc;
        }

        /// <summary>A curve times <paramref name="by"/>, every value of it: a constant, both constants of a pair, a curve's
        /// multiplier (which scales the whole curve). As Times, but never held at 0 - a speed or a velocity can be below it.</summary>
        private static ParticleSystem.MinMaxCurve Scaled(ParticleSystem.MinMaxCurve c, float by)
        {
            switch (c.mode)
            {
                case ParticleSystemCurveMode.Constant: c.constant *= by; break;
                case ParticleSystemCurveMode.TwoConstants: c.constantMin *= by; c.constantMax *= by; break;
                default: c.curveMultiplier *= by; break;
            }
            return c;
        }

        /// <summary>A curve set to <paramref name="value"/> for every particle: a constant, both constants of a pair, a curve's
        /// multiplier (its shape kept, scaled to the value - as gravityModifierMultiplier did for one).</summary>
        private static ParticleSystem.MinMaxCurve SetTo(ParticleSystem.MinMaxCurve c, float value)
        {
            switch (c.mode)
            {
                case ParticleSystemCurveMode.Constant: c.constant = value; break;
                case ParticleSystemCurveMode.TwoConstants: c.constantMin = value; c.constantMax = value; break;
                default: c.curveMultiplier = value; break;
            }
            return c;
        }

        /// <summary>The start size times <paramref name="by"/>: each axis's when it is given per axis (startSizeMultiplier is X's
        /// alone then).</summary>
        private static void ScaleStartSize(ref ParticleSystem.MainModule main, float by)
        {
            if (main.startSize3D)
            {
                main.startSizeX = Scaled(main.startSizeX, by);
                main.startSizeY = Scaled(main.startSizeY, by);
                main.startSizeZ = Scaled(main.startSizeZ, by);
            }
            else main.startSize = Scaled(main.startSize, by);
        }

        private static ParticleSystem.MinMaxCurve Times(ParticleSystem.MinMaxCurve c, float by)
        {
            switch (c.mode)
            {
                case ParticleSystemCurveMode.Constant: c.constant = Mathf.Max(0, c.constant * by); break;
                case ParticleSystemCurveMode.TwoConstants: c.constantMin *= by; c.constantMax *= by; break;
                default: c.curveMultiplier *= by; break;
            }
            return c;
        }

        private static ParticleSystem.MinMaxGradient Tinted(ParticleSystem.MinMaxGradient g, Color tint)
        {
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Color: return new ParticleSystem.MinMaxGradient(g.color * tint);
                case ParticleSystemGradientMode.TwoColors: return new ParticleSystem.MinMaxGradient(g.colorMin * tint, g.colorMax * tint);
                default: return new ParticleSystem.MinMaxGradient(tint);
            }
        }

        // ── The social points' motion ─────────────────────────────────────────────────────────────

        private static Playing MakePoints(EffectsRegistry.Entry e, PackContext ctx, float? x, float? y)
        {
            var def = e.Def;
            var canvas = ScreenCanvas("Effect " + ctx.PackId + "." + e.Key);
            var burst = canvas.gameObject.AddComponent<PointsBurst>();
            Sprite sprite = null;
            var texture = Picture(def, ctx);
            Vector2 size = new Vector2(48, 48);
            Color iconColour = Color.white;
            if (texture is Texture2D t2) sprite = Sprite.Create(t2, new Rect(0, 0, t2.width, t2.height), new Vector2(0.5f, 0.5f));
            if (e.Template.IsVanilla)
            {
                var icon = GamePoints.Icon(e.Template.GamePath);
                if (icon != null)
                {
                    if (sprite == null) { sprite = icon.sprite; iconColour = icon.color; }
                    size = icon.rectTransform.sizeDelta;
                }
            }
            if (sprite == null)
            {
                // ModForge's own points draw the game's pink heart unless the author gave a picture.
                var heart = GamePoints.Icon(GameTemplatePath(FX.SubscriberPoints));
                if (heart != null) { sprite = heart.sprite; size = heart.rectTransform.sizeDelta; iconColour = heart.color; }
            }
            float scale = F(def, FX.ScaleField, 1f);
            burst.Sprite = sprite;
            burst.Size = size * scale;
            // The icon's own colour (the game's hearts are pink, its followers light blue), times the author's.
            burst.Tint = iconColour * (Colour((string)def[FX.ColorField]) ?? Color.white);
            burst.From = new Vector2(x ?? F(def, FX.XField, FX.PointsStartX), y ?? F(def, FX.YField, FX.PointsStartY));
            burst.To = new Vector2(F(def, FX.EndXField, FX.PointsEndX), F(def, FX.EndYField, FX.PointsEndY));
            burst.Spread = F(def, FX.SpreadField, FX.DefaultPointsSpread);
            burst.FloatSeconds = F(def, FX.FloatSecondsField, FX.DefaultFloatSeconds);
            burst.TravelSeconds = F(def, FX.TravelSecondsField, FX.DefaultTravelSeconds);
            burst.Count = Mathf.Max(1, Mathf.RoundToInt(F(def, FX.AmountField, FX.DefaultPointsCount)));
            burst.Go();
            return new Playing { Root = canvas.gameObject };
        }

        private static string GameTemplatePath(string id)
        {
            var t = FX.Find(id);
            return t != null ? t.GamePath : null;
        }

        // ── A flash ────────────────────────────────────────────────────────────────────────────────

        private static Playing MakeFlash(EffectsRegistry.Entry e)
        {
            if (FX.GameFlashes.Is(e.Template.Id)) return MakeGameFlash(e);
            var canvas = ScreenCanvas("Effect flash " + e.Key);
            var flash = canvas.gameObject.AddComponent<ScreenFlash>();
            flash.Colour = Colour((string)e.Def[FX.ColorField]) ?? Color.white;
            flash.Seconds = Mathf.Max(0.05f, F(e.Def, FX.SecondsField, FX.DefaultFlashSeconds));
            flash.Go();
            return new Playing { Root = canvas.gameObject };
        }

        /// <summary>
        /// The game's pink or camera flash, on the game's own piece of its effects canvas (under the dialogue box, as
        /// the game draws it). A scene without the piece gets the same flash on a canvas of ours.
        /// </summary>
        internal static Playing MakeGameFlash(EffectsRegistry.Entry e) => GameFlash(e.Template.Id, "Effect flash " + e.Key);

        /// <summary>The game's flash by its template id, for anything that wants one (a scene showing, an effect).</summary>
        internal static Playing GameFlash(string templateId, string name)
        {
            var piece = TransformExtensions.ResolveGameObject(FX.GameFlashes.PathOf(templateId));
            var group = piece != null ? piece.GetComponent<CanvasGroup>() : null;
            GameObject root;
            if (group != null)
            {
                root = new GameObject(name);
                root.transform.SetParent(Root, false);
            }
            else root = ScreenCanvas(name).gameObject;
            var flash = root.AddComponent<GameScreenFlash>();
            flash.Group = group;
            var c = FX.GameFlashes.ColourOf(templateId);
            flash.Colour = new Color(c[0], c[1], c[2], 1f);
            flash.Peak = FX.GameFlashes.PeakOf(templateId);
            flash.Go();
            return new Playing { Root = root };
        }

        // ── Words that float up ────────────────────────────────────────────────────────────────────

        private const float PopupX = 0.5f, PopupY = 0.55f;

        private static Playing MakePopup(EffectsRegistry.Entry e, PackContext ctx, float? x, float? y)
        {
            var canvas = ScreenCanvas("Effect popup " + e.Key);
            var popup = canvas.gameObject.AddComponent<FloatingWords>();
            string text = (string)e.Def[FX.TextField] ?? "";
            if (ctx.Vars != null) text = TextPlaceholders.ResolveAll(text, ctx.Vars);
            text = TextPlaceholders.ResolveNames(text, ctx.PackId);
            popup.Text = text;
            popup.Colour = Colour((string)e.Def[FX.ColorField]) ?? Color.white;
            popup.Size = 54f * F(e.Def, FX.SizeField, 1f);
            popup.At = new Vector2(x ?? F(e.Def, FX.XField, PopupX), y ?? F(e.Def, FX.YField, PopupY));
            popup.Seconds = Mathf.Max(0.2f, F(e.Def, FX.SecondsField, FX.DefaultPopupSeconds));
            popup.Font = GameFont();
            popup.Go();
            return new Playing { Root = canvas.gameObject };
        }

        // ── Shared pieces ──────────────────────────────────────────────────────────────────────────

        /// <summary>A canvas over the world and the game's own screen effects, under a conversation's box.</summary>
        private static Canvas ScreenCanvas(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = FX.ScreenCanvasOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;
            return canvas;
        }

        /// <summary>Where on the screen (fractions, from the bottom left) in the world, on the plane the game's
        /// art is on.</summary>
        internal static Vector3 ViewportToWorld(float x, float y)
        {
            var cam = Camera.main;
            if (cam == null) return new Vector3((x - 0.5f) * FX.CameraHalfHeight * 2f * 16f / 9f, (y - 0.5f) * FX.CameraHalfHeight * 2f, 0f);
            var w = cam.ViewportToWorldPoint(new Vector3(x, y, -cam.transform.position.z));
            return new Vector3(w.x, w.y, 0f);
        }

        private static Vector3 Where(EffectsRegistry.Entry e, float? x, float? y, Vector3 otherwise)
        {
            float? ex = x ?? (e.Def[FX.XField] != null ? F(e.Def, FX.XField, 0.5f) : (float?)null);
            float? ey = y ?? (e.Def[FX.YField] != null ? F(e.Def, FX.YField, 0.5f) : (float?)null);
            if (!ex.HasValue && !ey.HasValue) return otherwise;
            var at = ViewportToWorld(ex ?? 0.5f, ey ?? 0.5f);
            return new Vector3(ex.HasValue ? at.x : otherwise.x, ey.HasValue ? at.y : otherwise.y, otherwise.z);
        }

        /// <summary>The picture an author chose: one of the pack's, or one of the game's by name.</summary>
        private static Texture Picture(JObject def, PackContext ctx)
        {
            string rel = (string)def[FX.TextureField];
            if (!string.IsNullOrEmpty(rel) && ctx.Pack != null && ctx.Pack.Has(rel))
                return LoadedArt.Texture(ctx.Pack, rel, "effect", () => Decode(ctx.Pack, rel));
            string game = (string)def[FX.GameTextureField];
            return string.IsNullOrEmpty(game) ? null : GameTexture(game);
        }

        private static Texture2D Decode(PackManifest pack, string rel)
        {
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, true);
            byte[] bytes = pack.ReadBytes(rel);
            if (bytes != null) tex.LoadImage(bytes);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            return tex;
        }

        private static Dictionary<string, Texture> _gameTextures;

        internal static Texture GameTexture(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_gameTextures == null || _gameTextures.Values.Any(t => t == null))
            {
                _gameTextures = new Dictionary<string, Texture>(StringComparer.Ordinal);
                foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>())
                    if (t != null && !_gameTextures.ContainsKey(t.name)) _gameTextures[t.name] = t;
            }
            Texture found;
            return _gameTextures.TryGetValue(name, out found) ? found : null;
        }

        /// <summary>One of the game's pictures, not one a pack brought.</summary>
        private static bool IsGames(Texture t) => t != null && GameTexture(t.name) == t;

        private static TMP_FontAsset _font;

        /// <summary>The game's own pop-up words' font (Game_Saved's "Game Saved").</summary>
        internal static TMP_FontAsset GameFont()
        {
            if (_font != null) return _font;
            var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            _font = fonts.FirstOrDefault(f => f != null && f.name == "Curse Casual SDF Outline")
                    ?? fonts.FirstOrDefault(f => f != null && f.name.StartsWith("Curse Casual", StringComparison.Ordinal))
                    ?? TMP_Settings.defaultFontAsset;
            return _font;
        }

        /// <summary>An object's effect: where under the object it plays, in the object's own units (its box moved in
        /// the place preview, after 1.10.0); at the object when not given.</summary>
        private static Vector3 Offset(JObject def)
            => new Vector3(F(def, FX.LocalXField, 0f), F(def, FX.LocalYField, 0f), 0f);

        internal static float F(JObject def, string field, float otherwise)
        {
            var v = def[field];
            if (v == null || v.Type == JTokenType.Null) return otherwise;
            if (v.Type == JTokenType.Float || v.Type == JTokenType.Integer) return (float)v;
            float f;
            return float.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : otherwise;
        }

        internal static Color? Colour(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return null;
            Color c;
            return BustFactory.TryParseHexColor(hex, out c) ? c : (Color?)null;
        }
    }
}
