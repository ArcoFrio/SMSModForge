using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Tracks each pack-defined actor's current bust + active expression.
    /// Driven by <c>Dialogue.EventStartNext</c>: when a node fires, the
    /// registry looks up the node's <c>actor</c> + <c>expression</c>,
    /// finds the bust GameObject under <c>2_Bust_Manager</c> by name, and
    /// imperatively activates / deactivates the right SpriteRenderers.
    /// <para/>
    /// The pattern matches what the host mod's <c>MainStory</c> does to
    /// drive busts visually, but without depending on it — every operation
    /// uses scene-level <see cref="GameObject.Find"/> + transform walks.
    /// </summary>
    public sealed class ActorRegistry
    {
        public sealed class ActorEntry
        {
            public string Key = "";
            public string DisplayName = "";

            /// <summary>Which of the game's characters this is, by the editor's
            /// key, or "" for a character of the pack's own. What a new name a
            /// pack gives the game's character is looked up by (<see cref="NewNames"/>).</summary>
            public string CastKey = "";

            /// <summary>The name over this speaker's lines: a pack's new name for
            /// one of the game's characters, the display name otherwise.</summary>
            public string ShownName
            {
                get { return NewNames.NameOf(CastKey) ?? DisplayName; }
            }

            public string DefaultBustKey = "";
            public string CurrentBustKey = "";

            /// <summary>Every bust GO name this actor can wear (declared outfits +
            /// default). Used by the sprite-focus pass to recognise the actor's
            /// on-screen bust regardless of which path activated it — the
            /// generic equivalent of the host mod's <c>GetBustForActor</c>
            /// prefix scan.</summary>
            public readonly HashSet<string> OutfitNames =
                new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

            /// <summary>Pack-local expression key → expression GO child name override.</summary>
            public readonly Dictionary<string, string> ExpressionMap = new Dictionary<string, string>();
        }

        private readonly Dictionary<string, ActorEntry> _byKey = new Dictionary<string, ActorEntry>();
        private readonly ManualLogSource _log;

        /// <summary>
        /// Dialogue-wide sprite-focus state. Set by <see cref="SetSpriteFocusAll"/>;
        /// while true, a bust that appears mid-dialogue is focused on arrival.
        /// The dispatcher resets it to false when the dialogue ends.
        /// </summary>
        private bool _spriteFocus;

        /// <summary>
        /// Exact bookkeeping of every bust GameObject we pushed onto the focus
        /// layer. Unfocus restores THIS set (not just name-matched busts), so a
        /// bust that left the stage — or whose actor switched to a non-outfit
        /// bust mid-focus — can never be stranded on the Photos layer.
        /// </summary>
        private readonly HashSet<GameObject> _focusedBusts = new HashSet<GameObject>();

        public ActorRegistry(ManualLogSource log) { _log = log; }

        /// <summary>
        /// Register a speaker from either shape of manifest.
        /// <para/>
        /// A merged pack declares its speakers inside <c>characters</c>, with a
        /// <c>bustSource</c> saying where the art comes from; an older pack has
        /// a separate <c>actors</c> array. Both land here, because the only
        /// things that differ are where the wearable bust names come from and
        /// what the default is called.
        /// </summary>
        public void Declare(JObject actor)
        {
            string key = (string)actor["key"];
            if (string.IsNullOrEmpty(key)) return;

            // Merged: "defaultOutfit" for a pack bust, "vanillaBust" for a
            // borrowed one. Legacy: "defaultBustKey" covered both.
            string source = (string)actor["bustSource"];
            string defaultBust = (string)actor["defaultBustKey"] ?? (string)actor["defaultOutfit"];

            var entry = new ActorEntry
            {
                Key = key,
                DisplayName = (string)actor["displayName"] ?? key,
                CastKey = NewNames.CastKeyOf(actor),
                DefaultBustKey = defaultBust ?? "",
            };
            if (!string.IsNullOrEmpty(entry.DefaultBustKey)) entry.OutfitNames.Add(entry.DefaultBustKey);

            // Legacy actors listed every wearable bust by name; a merged
            // character's outfits ARE that list. Both land in the same array,
            // as bare strings on the old shape and objects on the new one —
            // including a vanilla character's, whose outfits are bust names
            // carrying no art.
            if (actor["outfits"] is JArray outfits)
                foreach (var o in outfits)
                {
                    string name = o.Type == JTokenType.String
                        ? (string)o
                        : (string)((JObject)o)["gameObjectName"] ?? (string)((JObject)o)["key"];
                    if (!string.IsNullOrEmpty(name)) entry.OutfitNames.Add(name);
                }
            // Blank default means the first outfit, which is what the editor
            // shows and so what an author will expect.
            if (string.IsNullOrEmpty(entry.DefaultBustKey))
                foreach (var n in entry.OutfitNames) { entry.DefaultBustKey = n; break; }
            entry.CurrentBustKey = entry.DefaultBustKey;

            // A character with no bust at all is still a speaker — it just
            // never activates anything. Nothing below needs a special case.
            if (entry.OutfitNames.Count == 0 && source == "None")
                _log?.LogInfo("[SMSModForge.PackPlugin] Character '" + key + "' speaks with no bust.");
            var exprs = actor["expressions"] as JArray;
            if (exprs != null)
            {
                foreach (var e in exprs)
                {
                    var eo = (JObject)e;
                    string eKey = (string)eo["key"];
                    if (string.IsNullOrEmpty(eKey)) continue;
                    entry.ExpressionMap[eKey] = (string)eo["expressionGoName"] ?? eKey;
                }
            }
            _byKey[key] = entry;
        }

        /// <summary>Reset every actor's current bust to its declared default, and clear sprite focus.</summary>
        public void ResetToDefaults()
        {
            foreach (var a in _byKey.Values) a.CurrentBustKey = a.DefaultBustKey;
            _spriteFocus = false;
            _focusedBusts.Clear();
        }

        /// <summary>
        /// A speaker the pack declared, or one of the game's own characters
        /// under the same key, or null.
        /// <para/>
        /// The fallback is what lets a manifest leave the game's cast out. A
        /// pack that adds one line spoken by Anna used to have to carry Anna -
        /// her name and all sixty-four of her outfits - purely so this lookup
        /// would find something, and every pack that touched a vanilla
        /// conversation shipped a copy of people it had not changed. The list
        /// is compiled in now (see <c>VanillaCastData</c>), so a pack writes a
        /// vanilla character down only when it has changed one.
        /// <para/>
        /// The pack is asked FIRST and always wins: an author who edited Anna
        /// gets their Anna, and this only answers for the ones they left alone.
        /// </summary>
        /// <summary>
        /// Who a <c>{name:key}</c> in this pack names (1.9.0): the pack's own
        /// character under that key in any capitals - as the editor reads the
        /// token and Validate checks it, so a token the editor shows as Bella's
        /// is Bella's in the game too - else <see cref="GetOrNull"/>. The exact
        /// key first.
        /// </summary>
        public ActorEntry ForNameToken(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            ActorEntry exact;
            if (_byKey.TryGetValue(key, out exact)) return exact;
            foreach (var pair in _byKey)
                if (string.Equals(pair.Key, key, System.StringComparison.OrdinalIgnoreCase)) return pair.Value;
            return GetOrNull(key);
        }

        public ActorEntry GetOrNull(string key)
        {
            ActorEntry declared;
            if (_byKey.TryGetValue(key, out declared)) return declared;
            if (string.IsNullOrEmpty(key)) return null;

            ActorEntry cast = VanillaSpeaker(key);
            if (cast != null) _byKey[key] = cast;      // built once, then declared
            return cast;
        }

        /// <summary>
        /// One of the game's own characters as a speaker, or null for a key
        /// that is nobody.
        /// <para/>
        /// Assembled from the shared cast rather than from the manifest: the
        /// key an author picked in the editor is derived from the character's
        /// name, so the same derivation finds them again here.
        /// </summary>
        private ActorEntry VanillaSpeaker(string key)
        {
            string wanted = key.Trim();
            string name = null;

            var outfits = new List<string>();
            foreach (var bust in SMSModForge.Shared.VanillaCastData.Busts)
            {
                string said = SMSModForge.Shared.VanillaCastData.SpokenName(bust.Character);
                if (!string.Equals(SMSModForge.Shared.VanillaCastData.KeyFor(said), wanted,
                                   System.StringComparison.OrdinalIgnoreCase))
                    continue;

                name = said;
                outfits.Add(bust.GoName);
            }
            if (name == null) return null;

            var entry = new ActorEntry
            {
                Key = key,
                DisplayName = name,
                CastKey = SMSModForge.Shared.VanillaCastData.KeyFor(name),
                // The plain one, which is the first for every character that
                // has several - the same default the editor shows.
                DefaultBustKey = outfits.Count > 0 ? outfits[0] : "",
            };
            foreach (string o in outfits) entry.OutfitNames.Add(o);
            entry.CurrentBustKey = entry.DefaultBustKey;

            _log?.LogInfo("[SMSModForge.PackPlugin] Speaker '" + key + "' is the game's "
                          + name + " (" + outfits.Count + " outfits), taken from the "
                          + "built-in cast rather than the manifest.");
            return entry;
        }


        /// <summary>
        /// Apply visual state for one node: optionally switch the speaker's
        /// outfit, activate their bust, and route their expression.
        /// <para/>
        /// When <paramref name="outfitKey"/> is a non-empty bust GO name
        /// that differs from the actor's current bust, this is treated as
        /// an outfit change: the actor's previously-shown bust is
        /// deactivated and <see cref="ActorEntry.CurrentBustKey"/> moves to
        /// the new one. Only the speaking actor's own old bust is touched —
        /// <em>other</em> actors' busts stay on screen until the author
        /// explicitly removes them with a
        /// <c>LeaveBust</c> node action, matching the host mod pattern
        /// where multiple busts can share the stage.
        /// </summary>
        public void ApplyNodeVisuals(string actorKey, string expressionKey, string outfitKey = "")
        {
            if (string.IsNullOrEmpty(actorKey)) return;
            if (!_byKey.TryGetValue(actorKey, out var entry)) return;

            var bustManager = GameObject.Find("2_Bust_Manager")?.transform;
            if (bustManager == null) return;

            // Outfit switch — move the actor onto a different bust. The
            // bust they were wearing is deactivated first so the old
            // outfit doesn't linger next to the new one. Outfit names are
            // compared case-insensitively (capitalisation isn't significant).
            if (!string.IsNullOrEmpty(outfitKey) &&
                !string.Equals(outfitKey, entry.CurrentBustKey, System.StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(entry.CurrentBustKey))
                {
                    var oldBust = bustManager.FindChildIgnoreCase(entry.CurrentBustKey)?.gameObject;
                    if (oldBust != null && oldBust.activeSelf) oldBust.SetActive(false);
                }
                entry.CurrentBustKey = outfitKey;
            }

            if (string.IsNullOrEmpty(entry.CurrentBustKey)) return;

            var bust = bustManager.FindChildIgnoreCase(entry.CurrentBustKey)?.gameObject;
            if (bust == null) return;
            if (!bust.activeSelf) bust.SetActive(true);
            ObjectAnimations.NowIn(actorKey, bust);
            // Activate the speaker's Mouth — the vanilla mouth animation only
            // runs while this GO is active, and busts can ship with it off.
            // Mirrors the host mod's OnDialogueLineStart, which did
            // MBase.Find("Mouth").SetActive(true) on every spoken line.
            var mbaseForMouth = FindMBase(bust);
            var mouth = mbaseForMouth != null ? mbaseForMouth.Find("Mouth") : null;
            if (mouth != null && !mouth.gameObject.activeSelf) mouth.gameObject.SetActive(true);
            // Keep a bust that appears while a dialogue-wide focus is active
            // focused on arrival, so late entrants match the rest of the cast.
            if (_spriteFocus) { ApplyFocus(bust, true); _focusedBusts.Add(bust); }
            RouteExpression(bust, entry, expressionKey);
        }

        /// <summary>
        /// Find the bust GameObject currently representing the actor (under
        /// <c>2_Bust_Manager</c>). Used by the
        /// <c>LeaveBust</c> action handlers. Null when the actor key isn't
        /// declared or the bust GO can't be located.
        /// </summary>
        public GameObject GetCurrentBustGo(string actorKey)
        {
            if (string.IsNullOrEmpty(actorKey)) return null;
            if (!_byKey.TryGetValue(actorKey, out var entry)) return null;
            if (string.IsNullOrEmpty(entry.CurrentBustKey)) return null;
            var bustManager = GameObject.Find("2_Bust_Manager")?.transform;
            return bustManager?.FindChildIgnoreCase(entry.CurrentBustKey)?.gameObject;
        }

        /// <summary>
        /// Raise or lower the <em>whole cast</em>'s busts relative to the CG /
        /// scene layer — every declared actor at once, not a single one.
        /// Mirrors the host mod's <c>SpriteFocusChange</c> +
        /// <c>ChangeBustSortingOrder</c>: when focused, each bust's
        /// <c>MBase1</c> sprite and its Blink / Expressions / Mouth children
        /// get their sorting orders bumped so they render over a full-screen
        /// CG; releasing focus restores the resting orders. Driven by the
        /// <c>SetSpriteFocus</c> node action (the ModForge replacement for the
        /// vanilla <c>SpriteFocus</c> marker).
        /// <para/>
        /// The state is remembered (<see cref="_spriteFocus"/>) so a bust that
        /// appears later in the dialogue is focused too, and the dispatcher
        /// calls this with <c>false</c> when the dialogue ends so the cast
        /// returns to resting orders.
        /// </summary>
        public void SetSpriteFocusAll(bool focused)
        {
            _spriteFocus = focused;
            var bustManager = GameObject.Find("2_Bust_Manager")?.transform;
            if (bustManager == null)
            {
                _log?.LogWarning("[SMSModForge.PackPlugin] SetSpriteFocus(" + focused + "): 2_Bust_Manager not found.");
                return;
            }

            // Resolve the cast's busts the way the host mod's GetBustForActor
            // did — by scanning what's actually under the bust manager and
            // matching against each actor's known outfit names — rather than
            // trusting the tracked CurrentBustKey (a bust activated by another
            // path, e.g. a SetGameObjectActive Bust action or vanilla code,
            // must be focused too). When focusing, only on-screen (activeSelf)
            // busts are touched (late entrants get focused on arrival via
            // ApplyNodeVisuals); unfocusing touches every match so nothing is
            // left with a bumped order.
            // Unfocusing first restores the exact set of busts we focused —
            // regardless of name matching or active state — so nothing can be
            // stranded on the focus layer by a mid-focus outfit switch or exit.
            if (!focused)
            {
                foreach (var go in _focusedBusts)
                    if (go != null) ApplyFocus(go, false);
                _focusedBusts.Clear();
            }

            int applied = 0;
            var appliedNames = new List<string>();
            foreach (Transform child in bustManager)
            {
                if (!IsKnownBustName(child.name)) continue;
                if (focused && !child.gameObject.activeSelf) continue;
                ApplyFocus(child.gameObject, focused);
                applied++;
                if (focused && child.gameObject.activeSelf)
                {
                    appliedNames.Add(child.name);
                    _focusedBusts.Add(child.gameObject);
                }
            }

            if (focused && applied == 0)
                _log?.LogWarning("[SMSModForge.PackPlugin] SetSpriteFocus(true): no active bust matched " +
                                 "any declared actor's outfits — nothing to focus.");
            else
                _log?.LogInfo("[SMSModForge.PackPlugin] SetSpriteFocus(" + focused + "): applied to " +
                              applied + " bust(s)" + (appliedNames.Count > 0 ? " [" + string.Join(", ", appliedNames.ToArray()) + "]" : "") + ".");

            if (focused) DumpFocusDiagnostics(bustManager);
        }

        /// <summary>
        /// One-shot render-state dump when focus engages, to diagnose layering:
        /// logs sorting layer + order + Unity layer for every focused bust's
        /// MBase1 and for every active renderer under the CG managers. If a
        /// focused bust still draws behind a CG, the culprit (different sorting
        /// layer, camera-culling layer, or an unnoticed high-order renderer)
        /// shows up right here in LogOutput.log.
        /// </summary>
        private void DumpFocusDiagnostics(Transform bustManager)
        {
            try
            {
                foreach (Transform child in bustManager)
                {
                    if (!child.gameObject.activeSelf || !IsKnownBustName(child.name)) continue;
                    var mbase = FindMBase(child.gameObject);
                    var sr = mbase != null ? mbase.GetComponent<SpriteRenderer>() : null;
                    if (sr != null)
                        _log?.LogInfo("[FocusDiag] BUST " + child.name + "/" + mbase.name +
                                      " sortLayer=" + sr.sortingLayerName + "(" + sr.sortingLayerID + ")" +
                                      " order=" + sr.sortingOrder +
                                      " unityLayer=" + mbase.gameObject.layer +
                                      " z=" + mbase.position.z.ToString("F2"));
                }

                foreach (var mgrName in new[] { "4_CG_Manager-Sexy", "4_CG_Manager" })
                {
                    var mgr = GameObject.Find(mgrName);
                    if (mgr == null) continue;
                    foreach (var sr in mgr.GetComponentsInChildren<SpriteRenderer>(false))
                    {
                        if (!sr.gameObject.activeInHierarchy || sr.sprite == null) continue;
                        _log?.LogInfo("[FocusDiag] CG " + GetPath(sr.transform, mgr.transform) +
                                      " sortLayer=" + sr.sortingLayerName + "(" + sr.sortingLayerID + ")" +
                                      " order=" + sr.sortingOrder +
                                      " unityLayer=" + sr.gameObject.layer +
                                      " z=" + sr.transform.position.z.ToString("F2"));
                    }
                }
            }
            catch (System.Exception ex)
            {
                _log?.LogWarning("[FocusDiag] dump failed: " + ex.Message);
            }
        }

        private static string GetPath(Transform t, Transform root)
        {
            string path = t.name;
            for (var p = t.parent; p != null && p != root; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        /// <summary>True when a bust GO name belongs to any declared actor
        /// (their outfit list, default, or currently-tracked bust).</summary>
        private bool IsKnownBustName(string goName)
        {
            if (string.IsNullOrEmpty(goName)) return false;
            foreach (var entry in _byKey.Values)
            {
                if (entry.OutfitNames.Contains(goName)) return true;
                if (!string.IsNullOrEmpty(entry.CurrentBustKey) &&
                    string.Equals(entry.CurrentBustKey, goName, System.StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Per-frame focus watchdog, called from the dispatcher's Tick. The
        /// vanilla per-line machinery resets a bust's sorting order as the
        /// dialogue advances, so a one-shot bump doesn't survive — the host
        /// mod's <c>MainStory.Update</c> continuously re-applied focus while
        /// its SpriteFocus marker was active (<c>sortingOrder != 17 →
        /// SpriteFocusChange(true)</c>), and this is that watchdog. No-op
        /// unless a dialogue-wide focus is currently active; the cheap
        /// order==17 check keeps the per-frame cost near zero once applied.
        /// </summary>
        public void EnforceSpriteFocus()
        {
            if (!_spriteFocus) return;
            var bustManager = GameObject.Find("2_Bust_Manager")?.transform;
            if (bustManager == null) return;
            foreach (Transform child in bustManager)
            {
                if (!child.gameObject.activeSelf) continue;
                if (!IsKnownBustName(child.name)) continue;
                var mbase = FindMBase(child.gameObject);
                var sr = mbase != null ? mbase.GetComponent<SpriteRenderer>() : null;
                if (sr != null && (sr.sortingOrder != 17 || sr.sortingLayerName != FocusSortingLayer))
                {
                    ApplyFocus(child.gameObject, true);
                    _focusedBusts.Add(child.gameObject);
                }
            }
        }

        /// <summary>
        /// The bust's main sprite root — the parent of the Blink / Expressions /
        /// Mouth / Leave branches. Named <c>MBase1</c> on most busts, but other
        /// rigs use a different base child name (e.g. <c>D1Base</c>), so we fall
        /// back to the first child when the <c>MBase1</c> lookup misses — the
        /// same convention the host mod's per-line code used
        /// (<c>GetChild(0)</c> in <c>OnDialogueLineStart</c>). Shared by every
        /// bust-child lookup (focus, expressions, leave) so they all handle
        /// non-<c>MBase1</c> busts identically. Internal so the action runtime
        /// can reuse it. Null only for a childless / null bust.
        /// </summary>
        internal static Transform FindMBase(GameObject bust)
        {
            if (bust == null) return null;
            var t = bust.transform.Find("MBase1");
            if (t == null && bust.transform.childCount > 0) t = bust.transform.GetChild(0);
            return t;
        }

        // Sorting layers involved in focus. Busts rest on the "Bust" layer;
        // the CG scenes render on "Photos", which sits ABOVE "Bust" in the
        // project's layer stack — so no order value alone can lift a bust
        // over a CG. Focus therefore hops the bust's sprites onto the CG's
        // own layer (where the 17-vs-16 order contest actually decides), and
        // unfocus returns them to the bust layer.
        private const string FocusSortingLayer   = "Photos";
        private const string RestingSortingLayer = "Bust";

        /// <summary>
        /// Apply focused / resting sorting layer + orders to one bust's
        /// <c>MBase1</c> sprite and its Blink / Expressions / Mouth children.
        /// </summary>
        private static void ApplyFocus(GameObject bust, bool focused)
        {
            var mbase = FindMBase(bust);
            if (mbase == null) return;

            int baseOrder  = focused ? 17 : 0;
            int blinkOrder = focused ? 23 : 6;
            int exprOrder  = focused ? 22 : 5;
            int mouthOrder = focused ? 23 : 6;

            SetSorting(mbase.gameObject, baseOrder, focused);
            var blink = mbase.Find("Blink");
            if (blink != null) SetSorting(blink.gameObject, blinkOrder, focused);

            var expressions = mbase.Find("Expressions");
            if (expressions != null)
                foreach (var e in StandardExpressions)
                {
                    var t = expressions.Find(e);
                    if (t != null) SetSorting(t.gameObject, exprOrder, focused);
                }

            var mouth = mbase.Find("Mouth");
            if (mouth != null)
                for (int i = 1; i <= 4; i++)
                {
                    var m = mouth.Find(i.ToString());
                    if (m != null) SetSorting(m.gameObject, mouthOrder, focused);
                }
        }

        /// <summary>
        /// Set a GameObject's <see cref="SpriteRenderer"/> sorting layer +
        /// order; a <c>Wet</c> overlay child (if present and active) tracks
        /// one order above, matching the host mod's <c>ChangeBustSortingOrder</c>.
        /// </summary>
        private static void SetSorting(GameObject go, int order, bool focused)
        {
            string layer = focused ? FocusSortingLayer : RestingSortingLayer;
            var sr = go.GetComponent<SpriteRenderer>();
            if (sr != null) { sr.sortingLayerName = layer; sr.sortingOrder = order; }

            var wet = go.transform.Find("Wet");
            if (wet != null && wet.gameObject.activeSelf)
            {
                var wsr = wet.GetComponent<SpriteRenderer>();
                if (wsr != null) { wsr.sortingLayerName = layer; wsr.sortingOrder = order + 1; }
            }
        }

        private static readonly string[] StandardExpressions = { "Happy", "Angry", "Sad", "Flirty" };

        private void RouteExpression(GameObject bust, ActorEntry entry, string expressionKey)
        {
            // Resolve the base child (MBase1, else first child) so expression
            // switching works on non-MBase busts too — see FindMBase.
            var mbase = FindMBase(bust);
            var expressions = mbase != null ? mbase.Find("Expressions") : null;
            if (expressions == null) return;

            string goName = expressionKey ?? "";
            string mapped;
            if (!string.IsNullOrEmpty(goName) && entry.ExpressionMap.TryGetValue(goName, out mapped))
                goName = mapped;

            SetVanillaExpressionNumber(entry, goName);

            // Every child, not the four the game has. A pack can add a face to
            // one of the game's busts (see VanillaBustOverrides), and that one
            // is appended after the four — where the game's own trigger, which
            // switches children 0 to 3 off, will never find it. Clearing the
            // four by name would leave an added face showing under whatever
            // came next.
            for (int i = 0; i < expressions.childCount; i++)
            {
                var child = expressions.GetChild(i);
                if (child.gameObject.activeSelf) child.gameObject.SetActive(false);
            }

            if (goName.Length == 0) return;

            var picked = expressions.Find(goName);
            if (picked != null) picked.gameObject.SetActive(true);
        }

        /// <summary>
        /// Tell the game which face one of ITS OWN busts is wearing, its way.
        /// <para/>
        /// The game's busts do not switch faces by name. Each character owns a
        /// number under the <c>Expressions</c> global-name variable asset —
        /// Adrian's is <c>B-Expression</c>, Alice's is <c>goth-expression</c>
        /// — and nearly every bust with faces carries a trigger that copies a
        /// character's number (usually its own; see below) into
        /// <c>Currently-Chosen</c>, switches all four expression children off
        /// and the matching one back on.
        /// <para/>
        /// That trigger fires on ANY global-name variable change, by anything,
        /// anywhere. So a face switched on by hand lasts exactly until the next
        /// global variable is written — which a pack does constantly — and
        /// then silently reverts to whatever number the character was last left
        /// on. Writing the number is what makes a face stay.
        /// <para/>
        /// The activation in the caller is still done, and is not redundant:
        /// GC2 raises no change event when a variable is set to the value it
        /// already holds, so the trigger does not always run. Between them the
        /// face is both immediate and durable.
        /// <para/>
        /// Only for the game's own art. A pack's bust has that trigger
        /// destroyed when it is built (see <c>BustFactory</c>) and has no
        /// number of its own, so there the caller's activation is the whole
        /// mechanism — including on a bust a pack added to one of the game's
        /// characters, which is a pack bust in every way that matters here.
        /// </summary>
        private void SetVanillaExpressionNumber(ActorEntry entry, string goName)
        {
            if (!SMSModForge.Shared.VanillaBustExpressions.Has(entry.CurrentBustKey)) return;

            // The variable THIS bust follows, which is not always the speaker's
            // (1.9.0): Chloe's busts copy Charlotte's number, Cerise's Anna's,
            // Nadia's Emma's, and writing the speaker's - or, for Nadia, who has
            // none, nothing - left the old face to come back at the next variable
            // write. It moves that other character's face too, as the game's own
            // lines do. Empty: a bust whose face follows no variable (Robert's,
            // Clay's), where the caller's activation is all there is.
            string watched = SMSModForge.Shared.VanillaBustWatches.VariableOf(entry.CurrentBustKey);
            if (watched != null && watched.Length == 0) return;

            var speaker = SMSModForge.Shared.VanillaSpeech.For(entry.Key);
            string variable = watched ?? speaker?.ExpressionVariable;
            if (string.IsNullOrEmpty(variable)) return;

            // No expression asked for is the character's ordinary face, which
            // is what zero means — and so is a face the game does not have.
            //
            // That second case is the one worth spelling out: when a pack adds
            // a face to one of the game's busts, the number has to say NONE OF
            // MINE. Zero matches no branch of the game's Conditions, so it
            // switches every face the game knows about off and leaves the
            // added one, which this method's caller has just switched on, as
            // the only thing showing. Leaving the number alone instead would
            // have the game paint its own face over the pack's on the next
            // global variable write.
            //
            // The numbers are the bust's: its Conditions show child 0 for 1, child
            // 1 for 2 and so on, which every speaker's own numbers follow (Happy 1,
            // Angry 2, Sad 3, Flirty 4). A speaker with none of its own (Nadia)
            // takes those.
            int value = goName.Length == 0 ? 0
                      : speaker != null && speaker.ValueOf(goName) >= 0 ? speaker.ValueOf(goName)
                      : StandardFaceNumber(goName);
            GameVariableBridge.SetDouble(variable, value < 0 ? 0 : value);
        }

        /// <summary>The number a game bust shows each standard face by, when the
        /// speaker table has none for the character.</summary>
        private static int StandardFaceNumber(string face)
        {
            switch (face)
            {
                case "Happy": return 1;
                case "Angry": return 2;
                case "Sad": return 3;
                case "Flirty": return 4;
                default: return 0;
            }
        }
    }
}
