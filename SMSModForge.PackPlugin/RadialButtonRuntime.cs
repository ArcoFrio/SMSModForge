using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Builds and drives pack-defined buttons on the World Map's radial
    /// district menus (e.g. the host mod's "a place button" added to
    /// the Foundry district).
    /// <para/>
    /// Each manifest entry under <c>mapButtons</c> describes:
    /// <list type="bullet">
    ///   <item><c>target</c> — same token format as navigator buttons
    ///         (<c>vanilla:&lt;name&gt;</c>, <c>pack:&lt;packId&gt;.&lt;key&gt;</c>,
    ///         or <c>self:&lt;key&gt;</c>).</item>
    ///   <item><c>district</c> — name of a radial-buttons child under
    ///         <c>World_Map/Canvas/Core/Radial_Buttons</c>
    ///         (e.g. <c>"Foundry"</c>, <c>"Seaside"</c>).</item>
    ///   <item><c>label</c> — display text.</item>
    ///   <item><c>music</c> (optional) — name of a child under
    ///         <c>12_AudioPlayer</c> to swap to on click.</item>
    ///   <item><c>conditions</c> (optional) — visibility gating, same
    ///         shape + semantics as navigator-button conditions
    ///         (<see cref="ButtonConditionSet"/>). Re-evaluated every
    ///         frame in <see cref="Tick"/>; without conditions the
    ///         button is always present in its district menu.</item>
    /// </list>
    /// <para/>
    /// Implementation mirrors the host mod's
    /// <c>CreateHarborHouseEntranceRadialButton</c>: clone the
    /// <c>Seaside/Beach</c> button as a template, strip its
    /// <c>ButtonInstructions</c>, set up a Unity <c>Button</c> with a
    /// ColorTint transition, and route clicks through the same
    /// <c>Upcoming-Level</c> / <c>Start-Transfer</c> / <c>TransferScene</c>
    /// flow the navigator buttons use.
    /// </summary>
    public static class RadialButtonRuntime
    {
        private sealed class Binding
        {
            public GameObject Button;
            public int TargetSiblingIndex;
            public GameObject TargetRoomTalk;
            public string Music;
            public ButtonConditionSet Conditions;  // null = always visible

            // Live-label support — same mechanism as NavigatorRuntime:
            // labels carrying [PV:name] tokens re-resolve every Tick so a
            // variable write (Integration rule, dialogue action) renames
            // the button in place. The a place's "For Sale" ->
            // "Home" swap is authored this way.
            public string PackId;
            public string RawLabel;
            public TextMeshProUGUI LabelTMP;

            /// <summary>Its place in its ring, or null for after the game's (2.0.0).</summary>
            public int? Place;
            /// <summary>The pack's picture on it, put on once it has its ring's look (2.0.0).</summary>
            public string Picture;
            public PackManifest Pack;
        }

        private static readonly List<Binding> _bindings = new List<Binding>();

        public static void Reset() => _bindings.Clear();

        /// <summary>
        /// Per-frame visibility gating; called from <see cref="Plugin.Update"/>.
        /// Only touches buttons that actually carry conditions — buttons
        /// without them keep whatever visibility their district menu gives
        /// them (the vanilla World Map shows/hides districts itself).
        /// </summary>
        public static void Tick()
        {
            for (int i = 0; i < _bindings.Count; i++)
            {
                var b = _bindings[i];
                if (b.Button == null) continue;
                if (b.Conditions != null)
                {
                    bool pass = b.Conditions.Pass();
                    if (b.Button.activeSelf != pass)
                        b.Button.SetActive(pass);
                }

                // Live [PV:] label refresh. Unconditional on visibility —
                // radials live under the (often inactive) World_Map, so
                // gating on activeSelf would leave the label stale at the
                // moment the map opens. A string compare per binding per
                // frame is negligible (packs ship a handful of radials).
                if (b.LabelTMP != null)
                {
                    string resolved = TextPlaceholders.ResolveAll(
                        b.RawLabel, Plugin.TryGetPackVars(b.PackId));
                    if (b.LabelTMP.text != resolved) b.LabelTMP.text = resolved;
                }
            }
        }

        public static void WireAll(PackManifest pack, ManualLogSource logger)
        {
            var mapButtons = pack.Root["mapButtons"] as JArray;
            if (mapButtons == null || mapButtons.Count == 0) return;

            var worldMap = FindInActive("World_Map");
            if (worldMap == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] World_Map not found — skipping radial buttons for pack " + pack.PackId);
                return;
            }
            var radialRoot = worldMap.transform.Find("Canvas")?.Find("Core")?.Find("Radial_Buttons");
            if (radialRoot == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Radial_Buttons container not found — skipping radial buttons for pack " + pack.PackId);
                return;
            }
            var seasideBeach = radialRoot.Find("Seaside")?.Find("Beach")?.gameObject;
            if (seasideBeach == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Seaside/Beach radial button (template) not found — skipping radial buttons for pack " + pack.PackId);
                return;
            }

            var level5 = GameObject.Find("5_Levels")?.transform;
            if (level5 == null) return;

            int built = 0;
            foreach (var b in mapButtons)
            {
                var btn = b as JObject;
                if (btn == null) continue;

                string district = (string)btn["district"];
                string target = (string)btn["target"];
                if (string.IsNullOrEmpty(district) || string.IsNullOrEmpty(target))
                {
                    logger.LogWarning("[SMSModForge.PackPlugin] mapButtons entry in " + pack.PackId + " missing district/target — skipping");
                    continue;
                }

                var districtT = radialRoot.Find(district);
                if (districtT == null)
                {
                    logger.LogWarning("[SMSModForge.PackPlugin] District '" + district + "' not found on World Map (pack " + pack.PackId + ")");
                    continue;
                }

                var targetEntry = PlaceRegistry.Resolve(target, pack.PackId, level5);
                if (targetEntry == null)
                {
                    logger.LogWarning("[SMSModForge.PackPlugin] Radial button target '" + target + "' could not be resolved (pack " + pack.PackId + ")");
                    continue;
                }

                string label = (string)btn["label"];
                var go = CreateRadialButton(seasideBeach, districtT, label, target);
                var binding = new Binding
                {
                    Button = go,
                    TargetSiblingIndex = targetEntry.AbsoluteSiblingIndex,
                    TargetRoomTalk = targetEntry.RoomTalk,
                    Music = (string)btn["music"],
                    Conditions = ButtonConditionSet.Parse(btn["conditions"] as JArray, pack.PackId),
                    PackId = pack.PackId,
                    Place = btn["place"] != null ? (int?)btn["place"] : null,
                    Picture = (string)btn["picture"],
                    Pack = pack,
                };
                if (TextPlaceholders.HasAnyToken(label))
                {
                    binding.RawLabel = label;
                    binding.LabelTMP = go.transform.Find("Text (TMP)")?.GetComponent<TextMeshProUGUI>();
                }
                _bindings.Add(binding);

                // Conditioned buttons start hidden — Tick() reveals them
                // the moment their conditions pass, so there's no first-
                // frame flash of a locked destination.
                if (binding.Conditions != null)
                    go.SetActive(false);

                // Wire the click. Captures binding by reference.
                var unityButton = go.GetComponent<Button>();
                if (unityButton != null)
                    unityButton.onClick.AddListener(() => OnRadialClick(binding, worldMap));

                built++;
            }

            if (built > 0)
                logger.LogInfo("[SMSModForge.PackPlugin] Pack '" + pack.PackId + "' built " + built + " radial map button(s).");
        }

        // ----- Build ----------------------------------------------------

        /// <summary>
        /// Clones the Seaside/Beach radial button into the target district,
        /// strips its GC2 <c>ButtonInstructions</c>, and configures a Unity
        /// <c>Button</c> with the same ColorTint feedback the host mod uses.
        /// </summary>
        private static GameObject CreateRadialButton(GameObject seasideBeach, Transform districtParent, string label, string targetToken)
        {
            GameObject btn = Object.Instantiate(seasideBeach, districtParent);
            // Name the button after the bare place key (drop the
            // self:/pack:<id>./vanilla: prefix) so external integrations
            // that look radial buttons up by name — the host mod's
            // ScheduleVisualizer maps "Foundry/HarborHouseEntrance" for
            // its character-icon overlays — resolve the pack-built button
            // transparently.
            btn.name = BareKeyFromToken(targetToken);

            // Set label.
            var textTMP = btn.transform.Find("Text (TMP)");
            if (textTMP != null)
            {
                var tmp = textTMP.GetComponent<TextMeshProUGUI>();
                if (tmp != null) tmp.text = string.IsNullOrEmpty(label) ? targetToken : label;
            }

            // Strip the vanilla click handler that would navigate to Beach.
            foreach (var c in btn.GetComponents<Component>())
            {
                if (c == null) continue;
                if (c.GetType().Name == "ButtonInstructions")
                {
                    Object.DestroyImmediate(c);
                    break;
                }
            }

            // Set up Unity Button + ColorTint feedback, mirroring the vanilla
            // radial buttons exactly (verified against a ButtonInstructions
            // dump of Seaside/Beach): the tint target is the child LABEL, not
            // the circle image — hovering turns the TEXT pink while the
            // button image stays white. Targeting the image (the old code)
            // made the whole circle grey out on hover instead.
            var button = btn.GetComponent<Button>();
            if (button == null) button = btn.AddComponent<Button>();
            var labelGraphic = textTMP != null ? textTMP.GetComponent<TextMeshProUGUI>() as Graphic : null;
            button.targetGraphic = labelGraphic != null ? labelGraphic : btn.GetComponent<Image>();
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 0.278f, 0.501f, 1f);   // vanilla pink
            colors.pressedColor = new Color(0.784f, 0.784f, 0.784f, 1f);
            colors.selectedColor = new Color(0.961f, 0.961f, 0.961f, 1f);
            colors.disabledColor = new Color(0.784f, 0.784f, 0.784f, 0.502f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.1f;
            button.colors = colors;
            button.transition = Selectable.Transition.ColorTint;
            button.onClick.RemoveAllListeners();

            return btn;
        }

        /// <summary>Strip the target-token prefix down to the bare place /
        /// level key: <c>self:X</c> → <c>X</c>, <c>pack:Id.X</c> → <c>X</c>,
        /// <c>vanilla:X</c> → <c>X</c>, anything else unchanged.</summary>
        private static string BareKeyFromToken(string token)
        {
            if (string.IsNullOrEmpty(token)) return token;
            if (token.StartsWith("self:")) return token.Substring("self:".Length);
            if (token.StartsWith("vanilla:")) return token.Substring("vanilla:".Length);
            if (token.StartsWith("pack:"))
            {
                int dot = token.IndexOf('.');
                if (dot >= 0 && dot < token.Length - 1) return token.Substring(dot + 1);
            }
            return token;
        }

        // ----- Click handler -------------------------------------------

        /// <summary>
        /// Fires the same navigation flow the navigator buttons use,
        /// plus pings the world map's <c>Click_Effect</c> child (the
        /// vanilla visual feedback for radial-button clicks).
        /// </summary>
        private static void OnRadialClick(Binding b, GameObject worldMap)
            => Travel(worldMap, b.TargetSiblingIndex, b.TargetRoomTalk, b.Music);

        /// <summary>A map button's journey to a level (its place under <c>5_Levels</c>), the pack's own or one of the
        /// game's a pack leads elsewhere (<see cref="GameMapRuntime"/>).</summary>
        internal static void Travel(GameObject worldMap, int level, GameObject roomTalk, string music)
        {
            // Visual feedback — the swooshy click effect on the world map.
            if (worldMap != null)
            {
                var clickEffect = worldMap.transform.Find("Click_Effect");
                if (clickEffect != null) clickEffect.gameObject.SetActive(true);
            }

            if (GameVariableBridge.GetBool("Lock-Game")) return;
            GameVariableBridge.SetDouble("Upcoming-Level", level);
            GameVariableBridge.SetBool("Start-Transfer", true);

            if (!string.IsNullOrEmpty(music)) MusicSwitch.To(music);

            // Fire vanilla TransferScene trigger.
            var transferScene = GameObject.Find("10_Gameplay")?.transform.Find("TransferScene")?.gameObject;
            if (transferScene != null)
            {
                foreach (var c in transferScene.GetComponents<Component>())
                {
                    if (c == null) continue;
                    if (c.GetType().Name != "Trigger") continue;
                    var execute = c.GetType().GetMethod("Execute", System.Type.EmptyTypes);
                    execute?.Invoke(c, null);
                    break;
                }
            }

            // Schedule destination roomtalk after the transition fade.
            if (roomTalk != null)
                NavigatorRuntime.SchedulePendingRoomTalk(roomTalk, 1.0f, level);
        }

        /// <summary>The pack's buttons given places in their rings, for <see cref="GameMapRuntime"/> to put there with
        /// the game's.</summary>
        internal static void PlacesInRings(Dictionary<Transform, int?> places)
        {
            foreach (var b in _bindings)
                if (b.Button != null && b.Place != null) places[b.Button.transform] = b.Place;
        }

        /// <summary>The pack's buttons with pictures of their own, over the look of their rings.</summary>
        internal static void PutPicturesOn(ManualLogSource logger)
        {
            foreach (var b in _bindings)
                if (b.Button != null && !string.IsNullOrEmpty(b.Picture)) GameMapRuntime.SetPicture(b.Button.transform, b.Pack, b.Picture, logger);
        }

        /// <summary>
        /// Each pack's ring button in the look of a game's button of its own ring (2.0.0). A pack's button is a copy
        /// of Seaside's Beach made as the packs load, before a pack's changes to the map's screen (the UI tab) are
        /// put on the game's buttons, so a restyled ring kept the old look on the pack's buttons. Every one of the
        /// game's ring buttons shares one picture and colour (CoreGameScene, 1.8E: 37 buttons), so a button of the
        /// ring - not its Return, which a restyle may draw as a way back - is what a pack's should look like.
        /// </summary>
        public static void FollowRingLook()
        {
            var made = new HashSet<GameObject>();
            foreach (var b in _bindings) if (b.Button != null) made.Add(b.Button);
            foreach (var btn in made)
            {
                var ring = btn.transform.parent;
                if (ring == null) continue;
                Transform model = null, back = null;
                for (int i = 0; i < ring.childCount; i++)
                {
                    var c = ring.GetChild(i);
                    if (made.Contains(c.gameObject) || c.GetComponent<Image>() == null) continue;
                    if (c.name == "Return") { if (back == null) back = c; }
                    else if (model == null) model = c;
                }
                if (model == null) model = back;
                if (model != null) CopyLook(model, btn.transform);
            }
        }

        /// <summary>What a ring button looks like, from one onto another: its picture, size, shadow, outline and
        /// the look of its words - never the words.</summary>
        private static void CopyLook(Transform from, Transform to)
        {
            var fi = from.GetComponent<Image>();
            var ti = to.GetComponent<Image>();
            if (fi != null && ti != null)
            {
                ti.sprite = fi.sprite;
                ti.color = fi.color;
                ti.type = fi.type;
                ti.preserveAspect = fi.preserveAspect;
                ti.material = fi.material;
            }
            var fr = from as RectTransform;
            var tr = to as RectTransform;
            if (fr != null && tr != null) tr.sizeDelta = fr.sizeDelta;
            to.localScale = from.localScale;
            foreach (var fs in from.GetComponents<Shadow>())
                foreach (var ts in to.GetComponents<Shadow>())
                    if (ts.GetType() == fs.GetType())
                    {
                        ts.effectColor = fs.effectColor;
                        ts.effectDistance = fs.effectDistance;
                        ts.enabled = fs.enabled;
                    }
            var ft = from.Find("Text (TMP)");
            var tt = to.Find("Text (TMP)");
            var fl = ft != null ? ft.GetComponent<TextMeshProUGUI>() : null;
            var tl = tt != null ? tt.GetComponent<TextMeshProUGUI>() : null;
            if (fl != null && tl != null)
            {
                tl.font = fl.font;
                tl.fontSharedMaterial = fl.fontSharedMaterial;
                tl.fontSize = fl.fontSize;
                tl.fontStyle = fl.fontStyle;
                tl.enableAutoSizing = fl.enableAutoSizing;
                tl.color = fl.color;
            }
        }

        // ----- Helpers --------------------------------------------------

        /// <summary>
        /// Finds a root GameObject by name, including inactive ones. The
        /// World Map is often hierarchy-inactive on start.
        /// </summary>
        internal static GameObject FindInActive(string name)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t == null) continue;
                if (t.hideFlags != HideFlags.None) continue;
                if (t.parent != null) continue; // only roots
                if (t.name == name) return t.gameObject;
            }
            // Fallback: walk every transform.
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t != null && t.name == name && t.hideFlags == HideFlags.None && t.gameObject.scene.IsValid())
                    return t.gameObject;
            }
            return null;
        }
    }
}
