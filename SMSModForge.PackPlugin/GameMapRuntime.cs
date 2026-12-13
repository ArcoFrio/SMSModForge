using System.Collections.Generic;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// The game's own World Map buttons where a pack changes them (2.0.0, the editor's Map tab, "The game's map"):
    /// <c>gameMapButtons</c>, each naming a district (<c>District_Buttons/Seaside</c>) or a place's button in a ring
    /// (<c>Radial_Buttons/Seaside/Beach</c>) by where the game keeps it under <c>World_Map/Canvas/Core</c>, and what is
    /// changed on it: its words, picture, where it leads, the track it starts, its place, when it shows.
    /// <para/>
    /// How the game's own work (CoreGameScene, 1.8E): a ring switched on switches every button in it on
    /// (<c>EnableChildren</c>) and lays them round itself in their order (<c>ArrangeInCircle</c>, the first at the
    /// right, the ones switched off keeping their room); a locked one then switches itself off, by one or more
    /// <c>Trigger</c>s of its own that run as it is switched on and do nothing else. A press runs the button's
    /// <c>ButtonInstructions</c>, a Unity <c>Button</c>.
    /// <para/>
    /// Applied once as the packs load, after the UI tab's changes, onto a scene made anew on every load: nothing to
    /// put back. With two packs changing the same thing the last one loaded wins; both packs' conditions must pass.
    /// </summary>
    public static class GameMapRuntime
    {
        private sealed class Change
        {
            public GameObject Button;
            /// <summary>All must pass for it to show; none = the game decides alone.</summary>
            public readonly List<ButtonConditionSet> Conditions = new List<ButtonConditionSet>();
            /// <summary>Switched off here, not by the game: switched on again when the conditions pass.</summary>
            public bool HeldOff;
            // Words with [PV:name] or {name} in them are read again every frame (RadialButtonRuntime.Tick).
            public string PackId;
            public string RawLabel;
            public TextMeshProUGUI Label;
            public bool Hidden;
        }

        private static readonly Dictionary<GameObject, Change> _changes = new Dictionary<GameObject, Change>();

        /// <summary>Where a ring's button goes that is never shown: out of the ring, so the ring closes up.</summary>
        private static Transform _hidden;

        public static void Reset()
        {
            _changes.Clear();
            _hidden = null;
        }

        public static void ApplyAll(IList<PackManifest> manifests, ManualLogSource logger)
        {
            var places = new Dictionary<Transform, int?>();
            RadialButtonRuntime.PlacesInRings(places);
            GameObject worldMap = null;
            Transform core = null;
            foreach (var m in manifests)
            {
                var entries = m.Root["gameMapButtons"] as JArray;
                if (entries == null || entries.Count == 0) continue;
                if (core == null)
                {
                    worldMap = RadialButtonRuntime.FindInActive("World_Map");
                    core = worldMap != null ? worldMap.transform.Find("Canvas/Core") : null;
                    if (core == null)
                    {
                        logger.LogWarning("[SMSModForge.PackPlugin] World_Map/Canvas/Core not found - the game's map buttons are left as they are");
                        break;
                    }
                }
                int changed = 0;
                foreach (var e in entries)
                {
                    var entry = e as JObject;
                    string source = entry != null ? (string)entry["source"] : null;
                    if (string.IsNullOrEmpty(source)) continue;
                    var t = core.Find(source);
                    if (t == null)
                    {
                        logger.LogWarning("[SMSModForge.PackPlugin] The game has no map button '" + source + "' (pack " + m.PackId + ")");
                        continue;
                    }
                    try { Apply(m, entry, t, worldMap, places, logger); changed++; }
                    catch (System.Exception ex) { logger.LogError("[SMSModForge.PackPlugin] Map button '" + source + "' failed in " + m.PackId + ": " + ex); }
                }
                if (changed > 0) logger.LogInfo("[SMSModForge.PackPlugin] Pack '" + m.PackId + "' changed " + changed + " of the game's map buttons.");
            }

            foreach (var c in _changes.Values)
                if (c.Hidden && c.Button != null) Hide(c.Button.transform, core);
            PutInPlace(places);
        }

        private static void Apply(PackManifest pack, JObject entry, Transform t, GameObject worldMap, Dictionary<Transform, int?> places, ManualLogSource logger)
        {
            Change change;
            if (!_changes.TryGetValue(t.gameObject, out change)) _changes[t.gameObject] = change = new Change { Button = t.gameObject };
            bool ring = t.parent != null && t.parent.parent != null && t.parent.parent.name == "Radial_Buttons";

            string label = (string)entry["label"];
            if (!string.IsNullOrEmpty(label))
            {
                var words = t.Find("Text (TMP)");
                var tmp = words != null ? words.GetComponent<TextMeshProUGUI>() : t.GetComponentInChildren<TextMeshProUGUI>(true);
                if (tmp != null)
                {
                    change.PackId = pack.PackId;
                    bool live = TextPlaceholders.HasAnyToken(label);
                    change.RawLabel = live ? label : null;
                    change.Label = live ? tmp : null;
                    tmp.text = label;
                }
            }

            string picture = (string)entry["picture"];
            if (!string.IsNullOrEmpty(picture)) SetPicture(t, pack, picture, logger);

            if (ring)
            {
                string target = (string)entry["target"], music = (string)entry["music"];
                if (!string.IsNullOrEmpty(target))
                {
                    var levels = GameObject.Find("5_Levels");
                    var to = levels != null ? PlaceRegistry.Resolve(target, pack.PackId, levels.transform) : null;
                    if (to == null) logger.LogWarning("[SMSModForge.PackPlugin] Map button '" + (string)entry["source"] + "' leads to '" + target + "', which could not be found (pack " + pack.PackId + ") - it leads where the game's does");
                    else
                    {
                        int level = to.AbsoluteSiblingIndex;
                        var talk = to.RoomTalk;
                        string track = music;   // its own: the press reads it long after `music` is let go of below
                        OwnPress(t.gameObject).onClick.AddListener(() => RadialButtonRuntime.Travel(worldMap, level, talk, track));
                        music = null;   // it starts with the journey
                    }
                }
                if (!string.IsNullOrEmpty(music))
                {
                    var button = t.GetComponent<Button>();
                    if (button != null) button.onClick.AddListener(() => { if (!GameVariableBridge.GetBool("Lock-Game")) MusicSwitch.To(music); });
                }
                if (entry["place"] != null) places[t] = (int)entry["place"];
                if (entry["ignoreLock"] != null && (bool)entry["ignoreLock"]) TakeLocksOff(t);
            }
            else
            {
                var rt = t as RectTransform;
                if (rt != null && (entry["x"] != null || entry["y"] != null))
                {
                    var at = rt.anchoredPosition;
                    if (entry["x"] != null) at.x = (float)entry["x"];
                    if (entry["y"] != null) at.y = (float)entry["y"];
                    rt.anchoredPosition = at;
                }
                // One the game has switched off for good (Canyon): nothing of the game's ever touches it.
                if (entry["ignoreLock"] != null && (bool)entry["ignoreLock"]) t.gameObject.SetActive(true);
            }

            if (entry["hidden"] != null && (bool)entry["hidden"]) change.Hidden = true;
            var conditions = ButtonConditionSet.Parse(entry["conditions"] as JArray, pack.PackId);
            if (conditions != null) change.Conditions.Add(conditions);
        }

        /// <summary>A button's picture, over the space the button's own takes and untinted: the game draws every ring
        /// button from one picture in one colour, which is not the pack's picture's.</summary>
        internal static void SetPicture(Transform t, PackManifest pack, string rel, ManualLogSource logger)
        {
            var image = t.GetComponent<Image>();
            if (image == null) return;
            var tex = pack.Has(rel) ? BustFactory.LoadTextureFrom(pack, rel, false) : null;
            if (tex == null || tex.width < 1 || tex.height < 1)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Map button picture '" + rel + "' of pack " + pack.PackId + " could not be read - the game's is kept");
                return;
            }
            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = rel;
            image.sprite = sprite;
            image.type = Image.Type.Simple;
            image.color = new Color(1, 1, 1, image.color.a);
        }

        /// <summary>The button with a press of its own in place of the game's, its colours and what they tint kept.</summary>
        private static Button OwnPress(GameObject go)
        {
            var old = go.GetComponent<Button>();
            if (old == null) return go.AddComponent<Button>();
            if (old.GetType() == typeof(Button))   // already replaced, by another pack: the last one's journey
            {
                old.onClick.RemoveAllListeners();
                return old;
            }
            var colors = old.colors;
            var transition = old.transition;
            var graphic = old.targetGraphic;
            var navigation = old.navigation;
            Object.DestroyImmediate(old);
            var mine = go.AddComponent<Button>();
            mine.colors = colors;
            mine.transition = transition;
            mine.targetGraphic = graphic;
            mine.navigation = navigation;
            return mine;
        }

        /// <summary>The scripts that switch a locked button off again as its ring switches it on. Switched off, they are
        /// not told: a button's triggers do nothing but this.</summary>
        private static void TakeLocksOff(Transform t)
        {
            foreach (var c in t.GetComponents<MonoBehaviour>())
                if (c != null && c.GetType().Name == "Trigger") c.enabled = false;
        }

        private static void Hide(Transform t, Transform core)
        {
            t.gameObject.SetActive(false);
            if (t.parent == null || t.parent.parent == null || t.parent.parent.name != "Radial_Buttons") return;
            if (_hidden == null)
            {
                var go = new GameObject("SMSModForge_HiddenMapButtons");
                go.SetActive(false);
                go.transform.SetParent(core, false);
                _hidden = go.transform;
            }
            t.SetParent(_hidden, false);
        }

        /// <summary>Each ring with a button given a place in the order that gives it.</summary>
        private static void PutInPlace(Dictionary<Transform, int?> places)
        {
            var rings = new HashSet<Transform>();
            foreach (var p in places)
                if (p.Key != null && p.Value != null && p.Key.parent != null && p.Key.parent != _hidden) rings.Add(p.Key.parent);
            foreach (var ring in rings)
            {
                var now = new List<Transform>();
                for (int i = 0; i < ring.childCount; i++) now.Add(ring.GetChild(i));
                var order = RingOrder.Of(now, b => { int? place; return places.TryGetValue(b, out place) ? place : null; });
                for (int i = 0; i < order.Count; i++) order[i].SetSiblingIndex(i);
            }
        }

        /// <summary>Every frame, from <see cref="Plugin.Update"/>: the buttons whose conditions do not pass held off,
        /// and words with a variable in them read again.</summary>
        public static void Tick()
        {
            foreach (var c in _changes.Values)
            {
                if (c.Button == null || c.Hidden) continue;
                if (c.Conditions.Count > 0)
                {
                    bool pass = true;
                    foreach (var set in c.Conditions) if (!set.Pass()) { pass = false; break; }
                    if (!pass)
                    {
                        if (c.Button.activeSelf) c.Button.SetActive(false);
                        c.HeldOff = true;
                    }
                    else if (c.HeldOff)
                    {
                        // Switched on as its ring would: one the game keeps locked switches itself off again.
                        c.HeldOff = false;
                        if (!c.Button.activeSelf) c.Button.SetActive(true);
                    }
                }
                if (c.Label != null)
                {
                    string words = TextPlaceholders.ResolveAll(c.RawLabel, Plugin.TryGetPackVars(c.PackId));
                    if (c.Label.text != words) c.Label.text = words;
                }
            }
        }
    }
}
