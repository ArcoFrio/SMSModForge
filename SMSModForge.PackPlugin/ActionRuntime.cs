using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Executes pack-authored node actions. Called by the dispatcher's
    /// <c>EventStartNext</c> / <c>EventFinishNext</c> handlers with the
    /// current dialogue's id-to-action-list maps. Stateless on its own —
    /// every state mutation goes through the variable store, the actor
    /// registry, or direct scene calls.
    /// <para/>
    /// <see cref="ExecuteList"/> returns true if any persisted variable was
    /// touched, so the dispatcher knows to flush the store to disk.
    /// </summary>
    public static class ActionRuntime
    {
        /// <summary>
        /// Run every action in <paramref name="actions"/> in declaration
        /// order. Returns true if the variable store needs to be flushed.
        /// </summary>
        public static bool ExecuteList(JArray actions, PackContext ctx) => ExecuteFrom(actions, 0, ctx);

        /// <summary>
        /// Run <paramref name="actions"/> from <paramref name="from"/> on, until
        /// one holds the list - a Wait, or a transition until the screen is
        /// covered - when the rest is handed to <see cref="ActionSequence"/> to
        /// run when the time comes (1.7.0).
        /// <para/>
        /// An action that runs a set (2.0.0) puts the set's list in this one's place, with this one's rest kept in
        /// <paramref name="after"/>: what follows it runs when the set is through, waits in the set included.
        /// </summary>
        internal static bool ExecuteFrom(JArray actions, int from, PackContext ctx, ActionSequence.Rest after = null)
        {
            bool dirty = false;
            while (actions != null)
            {
                string set;
                if (Run(actions, from, ctx, after, ref dirty, out int next, out set)) return dirty;
                if (set != null)
                {
                    after = new ActionSequence.Rest { Actions = actions, From = next, Set = set, Next = after };
                    ctx.ActionSets.TryGetValue(set, out actions);
                    from = 0;
                    continue;
                }
                if (after == null) break;
                actions = after.Actions;
                from = after.From;
                after = after.Next;
            }
            return dirty;
        }

        /// <summary>One list, until it ends, something in it holds it (true: the rest is waiting), or it runs a set.</summary>
        private static bool Run(JArray actions, int from, PackContext ctx, ActionSequence.Rest after, ref bool dirty,
                                out int next, out string set)
        {
            set = null;
            next = actions.Count;
            for (int i = from; i < actions.Count; i++)
            {
                var a = actions[i] as JObject;
                if (a == null) continue;
                _hold = 0f;
                _set = null;
                try { if (ExecuteOne(a, ctx)) dirty = true; }
                catch (System.Exception ex)
                {
                    ctx.Log?.LogError("[SMSModForge.PackPlugin] Action " +
                        (string)a["type"] + " threw: " + ex.Message);
                }
                if (_set != null)
                {
                    string called = _set;
                    _set = null;
                    if (!ctx.ActionSets.ContainsKey(called))
                        ctx.Log?.LogWarning("[SMSModForge.PackPlugin] There is no set of actions '" + called + "'.");
                    else if (ActionSequence.Rest.Runs(after, called))
                        ctx.Log?.LogWarning("[SMSModForge.PackPlugin] The set of actions '" + called + "' runs itself - skipped.");
                    else
                    {
                        set = called;
                        next = i + 1;
                        return false;
                    }
                }
                if (_hold > 0f && (i + 1 < actions.Count || after != null))
                {
                    float wait = _hold;
                    _hold = 0f;
                    ActionSequence.Resume(actions, i + 1, ctx, wait, after);
                    return true;
                }
            }
            return false;
        }

        /// <summary>Set by an action that holds the rest of its list, for that
        /// many seconds. Read by <see cref="ExecuteFrom"/> after each action -
        /// and left set by the last one of a list, so a Wait at the end of a
        /// dice branch holds the list the dice roll is in.</summary>
        private static float _hold;

        /// <summary>The set the action just run asks for (2.0.0), read the same way: so a dice branch can run one too.</summary>
        private static string _set;

        private static bool ExecuteOne(JObject a, PackContext ctx)
        {
            string type = (string)a["type"];
            // "Only if" (2.0.0): asked as the action's turn comes, so what the actions above it just did counts.
            if (a["onlyIf"] is JArray onlyIf && onlyIf.Count > 0
                && !ConditionEvaluator.All(onlyIf, ctx.Vars, ctx.Log, ctx.PackId)) return false;
            var p = a["params"] as JObject ?? new JObject();

            switch (type)
            {
                case "SetVariable":
                    {
                        string name = (string)p["name"];
                        // $varName copies another variable's current value.
                        string value = DerefParam(p, "value", ctx);
                        // Vanilla writes go to the GC2 GlobalNameVariable store and
                        // don't touch the pack store, so they never need a flush.
                        if (IsVanilla(p)) { SetGameVar(name, value); return false; }
                        return ctx.Vars.Set(name, value);
                    }

                case "IncrementVariable":
                    {
                        string name = (string)p["name"];
                        // Through the deref, so a delta can be another
                        // variable's value. Read raw it parsed as zero, which
                        // is an increment that quietly does nothing.
                        float.TryParse(DerefParam(p, "delta", ctx), NumberStyles.Float,
                                       CultureInfo.InvariantCulture, out var delta);
                        if (IsVanilla(p))
                        {
                            GameVariableBridge.SetDouble(name, GameVariableBridge.GetNumber(name) + delta);
                            return false;
                        }
                        return ctx.Vars.Increment(name, delta);
                    }

                case SMSModForge.Shared.ActionSets.ActionType:
                    _set = ((string)p[SMSModForge.Shared.ActionSets.SetParam] ?? "").Trim();
                    if (_set.Length == 0) _set = null;
                    return false;

                case SMSModForge.Shared.VarChange.ActionType:
                    {
                        // Multiply, a random number, keep within limits, add to a text (2.0.0).
                        string name = (string)p["name"];
                        string how = (string)p[SMSModForge.Shared.VarChange.OperationParam] ?? "";
                        string value = DerefParam(p, SMSModForge.Shared.VarChange.ValueParam, ctx);
                        string valueTo = DerefParam(p, SMSModForge.Shared.VarChange.ToParam, ctx);
                        if (string.IsNullOrEmpty(name)) return false;
                        if (!IsVanilla(p)) return ctx.Vars.Change(name, how, value, valueTo);

                        if (how == SMSModForge.Shared.VarChange.AddText)
                        {
                            GameVariableBridge.Set(name, SMSModForge.Shared.VarCompare.Text(GameVariableBridge.Get(name)) + value);
                            return false;
                        }
                        double? to = SMSModForge.Shared.VarChange.Number(how, GameVariableBridge.GetNumber(name), value, valueTo,
                                                                         UnityEngine.Random.value);
                        if (to == null)
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] Variable change '" + how + "' on the game's '" + name +
                                                "': '" + value + "' to '" + valueTo + "' is no number.");
                        else GameVariableBridge.SetDouble(name, to.Value);
                        return false;
                    }

                case "CharacterFocus":
                case "SetSpriteFocus":   // its name until 1.7.0, in packs not saved since
                    {
                        // Raise/lower the whole cast's busts over the CG layer —
                        // the ModForge replacement for the vanilla SpriteFocus
                        // signal marker. Focuses every actor in the dialogue (no
                        // per-actor target); the dispatcher resets it on end.
                        bool.TryParse((string)p["focused"] ?? "true", out var focused);
                        ctx.Actors.SetSpriteFocusAll(focused);
                        return false;
                    }

                case "LeaveBust":
                    {
                        if (ctx.Actors.GetCurrentBustGo((string)p["actor"] ?? "") == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] LeaveBust: no current bust for actor '" +
                                                (string)p["actor"] + "'");
                            return false;
                        }
                        LeaveBustOf((string)p["actor"] ?? "", ctx);
                        return false;
                    }

                case "SetGameObjectActive":
                    {
                        // Unified Set-Active. 'kind' routes the target: Scene goes
                        // through the pack's scene registry (and plays its sound on
                        // activate); every other kind (Bust / Level Overlay / Direct
                        // Path) resolves a GameObject by name/path and toggles it.
                        // 'target' is canonical; 'path'/'scene' are read as legacy
                        // fallbacks so pre-unify packs keep working.
                        string kind = (string)p["kind"] ?? "";
                        // target / overlayLevel accept a $varName, so a rule can act on
                        // whichever GameObject a variable currently names — e.g. hiding
                        // "the one that was showing" without listing every candidate.
                        string target = Deref((string)p["target"] ?? (string)p["path"] ?? (string)p["scene"] ?? "", ctx);
                        // Three states, not two. "toggle" flips whatever the object is
                        // currently doing, which is the one thing a fixed true/false
                        // cannot express - a light switch rather than a light setting.
                        // Anything else parses as before, so packs written against the
                        // bool are untouched.
                        string activeParam = (string)p["active"] ?? "true";
                        bool toggle = string.Equals(activeParam, "toggle",
                                                    System.StringComparison.OrdinalIgnoreCase);
                        bool.TryParse(activeParam, out var active);

                        // A variable that hasn't been set yet resolves to empty; that
                        // means "nothing to act on", not a missing object.
                        if (string.IsNullOrEmpty(target)) return false;

                        if (kind == "Scene")
                        {
                            ToggleScene(target, active, ctx, toggle);
                        }
                        else
                        {
                            // One dispatch for every kind, shared with the
                            // Fade/Move/Spin family - see ResolveByKind. This used
                            // to be a second copy that knew Places, overlays and
                            // nothing else, so the UI category the editor offers
                            // here fell through to a plain name lookup and went
                            // looking for a GameObject called "giftshop" when the
                            // screen it wanted is "Pack_giftshop". A kind wired
                            // into one of two resolvers is a kind that works in
                            // half the actions that offer it.
                            GameObject go = ResolveByKind(p, ctx);
                            if (go == null)
                                ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetGameObjectActive: "
                                    + DescribeMissing(kind, target, p) + " not found");
                            // activeSelf, not activeInHierarchy: the question is what
                            // THIS object is set to, not whether a parent happens to be
                            // switched off around it. Flipping on activeInHierarchy would
                            // read an object inside a hidden room as "off" and turn it on
                            // to no effect, then off again next time.
                            if (go != null)
                            {
                                bool wanted = toggle ? !go.activeSelf : active;

                                // Going away, with something to say about it:
                                // hand the switching-off over so the animation
                                // has an object to run on. It cannot be done
                                // from OnDisable - a deactivated object stops
                                // its coroutines - so whoever asks has to wait.
                                var leaving = !wanted && go.activeSelf
                                            ? go.GetComponent<UiCloseAnimation>() : null;

                                if (leaving != null && leaving.DoesAnything) leaving.Close();
                                else go.SetActive(wanted);
                            }
                        }
                        return false;
                    }

                case "SetSprite":
                    {
                        // Same kind-dispatched targeting as SetGameObjectActive,
                        // so a sprite swap addresses a bust / level GameObject /
                        // scene / raw path exactly the way an activation does.
                        var go = (string)p["kind"] == "Scene"
                            ? ResolveSceneGo(DerefParam(p, "target", ctx), ctx)
                            : ResolveByKind(p, ctx);
                        if (go == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetSprite: target '" +
                                                DerefParam(p, "target", ctx) + "' not found.");
                            return false;
                        }

                        // A scene draws its picture on Core/Art. The scene's own
                        // renderer is something else (the game's FotoColBox, in
                        // every one of its 1,335 scenes), and until 1.9.0 a swap
                        // aimed at a scene changed that one: the picture never
                        // changed (measured in the game, in-game check D6).
                        bool isScene = (string)p["kind"] == "Scene";
                        Transform sceneArt = isScene ? go.transform.Find("Core/Art") : null;
                        var sr = sceneArt != null ? sceneArt.GetComponent<SpriteRenderer>() : go.GetComponent<SpriteRenderer>();
                        // A bust draws its body on its sprite root (MBase1,
                        // D1Base on some rigs), not on the bust object the
                        // Bust category names, which has no renderer at all -
                        // so aimed at a bust, this changed nothing (1.6.3).
                        if (sr == null && (string)p["kind"] == "Bust")
                        {
                            var body = ActorRegistry.FindMBase(go);
                            if (body != null) sr = body.GetComponent<SpriteRenderer>();
                        }
                        if (sr == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetSprite: '" + go.name +
                                                "' has no SpriteRenderer — nothing to change.");
                            return false;
                        }

                        string spriteRel = DerefParam(p, "sprite", ctx);

                        // An animation, if the file the author named is one.
                        //
                        // Scenes only, for now, and refused out loud elsewhere.
                        // A bust or a level layer is drawn on a rig this knows
                        // nothing about - jiggle materials, masks, expression
                        // overlays - and quietly animating one would break it
                        // in ways an author could not diagnose. Saying so is
                        // the difference between "not yet" and "broken".
                        if (!string.IsNullOrEmpty(spriteRel)
                            && SMSModForge.Shared.MediaKinds.IsAnimated(spriteRel))
                        {
                            if ((string)p["kind"] != "Scene")
                            {
                                ctx.Log?.LogWarning(
                                    "[SMSModForge.PackPlugin] SetSprite: '" + spriteRel
                                    + "' is animated, and animation is only supported for the "
                                    + "Scene category - this action targets '"
                                    + ((string)p["kind"] ?? "?")
                                    + "'. Nothing was changed.");
                                return false;
                            }

                            // At the size every scene's picture is (the art's own
                            // scale back to 1, as a pack's change to the scene does).
                            if (sceneArt != null) sceneArt.localScale = Vector3.one;
                            if (Animate(go, sr, spriteRel, p, ctx)) return false;

                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetSprite: '" + spriteRel
                                                + "' could not be played - the sprite was left "
                                                + "as it was.");
                            return false;
                        }

                        if (!string.IsNullOrEmpty(spriteRel))
                        {
                            var tex = LoadPackTexture(ctx, spriteRel, linear: false);
                            if (tex == null)
                                ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetSprite: '" +
                                                    spriteRel + "' is not in the pack archive.");
                            else
                            {
                                // Inherit the geometry of the sprite being replaced.
                                // A Sprite's world size is pixels / pixelsPerUnit, and
                                // different kinds of art are authored at different
                                // scales — level art at 70.32, busts and scenes at
                                // 100. Letting Sprite.Create fall back to its own
                                // default of 100 rendered swapped level art at 70%
                                // size, with the camera's clear colour showing around
                                // the edges.
                                //
                                // Reading it off the renderer rather than hardcoding a
                                // number keeps this action generic: whatever the target
                                // was drawn at, the replacement matches, including for
                                // vanilla sprites this pack never created.
                                var old = sr.sprite;
                                if (isScene && sceneArt != null)
                                {
                                    // A scene's picture is fitted the way a scene is
                                    // built (FittedSprite.CreateScene: 256 px at 100
                                    // ppu, whatever its size), its art at scale 1; and
                                    // an animation playing on it stops, or it would
                                    // draw its next frame over the still.
                                    StopAnimations(go);
                                    sceneArt.localScale = Vector3.one;
                                    sr.sprite = FittedSprite.CreateScene(tex);
                                }
                                else
                                {
                                    float ppu = old != null ? old.pixelsPerUnit : 100f;
                                    // Sprite.pivot is in pixels; Sprite.Create wants it
                                    // normalised to the rect.
                                    Vector2 pivot = old != null && old.rect.width > 0f && old.rect.height > 0f
                                        ? new Vector2(old.pivot.x / old.rect.width, old.pivot.y / old.rect.height)
                                        : new Vector2(0.5f, 0.5f);
                                    sr.sprite = Sprite.Create(
                                        tex, new Rect(0, 0, tex.width, tex.height), pivot, ppu);
                                }

                                // An NPC's floor reflection is a copy of its
                                // pose, hung one pose-height below it; left
                                // alone it would go on mirroring the old pose,
                                // at the old pose's height (1.6.3). A pack NPC's
                                // is the child called Reflection; the game's own
                                // NPCs name theirs anything ("Square (1)"), and
                                // are told by the reflection material instead.
                                if ((string)p["kind"] == "NPCs")
                                {
                                    float was = old != null ? old.bounds.size.y : 0f;
                                    for (int i = 0; i < go.transform.childCount; i++)
                                    {
                                        var mirror = go.transform.GetChild(i);
                                        var mirrorSr = mirror.GetComponent<SpriteRenderer>();
                                        if (mirrorSr == null) continue;
                                        var mat = mirrorSr.sharedMaterial;
                                        bool isMirror = mirror.name == "Reflection"
                                            || (mat != null && mat.name.IndexOf("Reflection", System.StringComparison.OrdinalIgnoreCase) >= 0);
                                        if (!isMirror) continue;
                                        mirrorSr.sprite = sr.sprite;
                                        var at = mirror.localPosition;
                                        mirror.localPosition = new Vector3(at.x, at.y + was - sr.sprite.bounds.size.y, at.z);
                                    }
                                }
                            }
                        }

                        // Optional mask. Generic on purpose: any material with a
                        // _MaskTex takes one, which is every jiggle-shaded bust
                        // and level sprite. Anything else says so rather than
                        // failing quietly — the author asked for a mask and did
                        // not get one.
                        string maskRel = DerefParam(p, "mask", ctx);
                        if (!string.IsNullOrEmpty(maskRel))
                        {
                            var mat = sr.sharedMaterial;
                            if (mat == null)
                                ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetSprite: '" + go.name +
                                                    "' has no material, so its mask cannot be set.");
                            else if (!mat.HasProperty("_MaskTex"))
                                ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetSprite: the material on '" +
                                                    go.name + "' (" + (mat.shader != null ? mat.shader.name : "no shader") +
                                                    ") has no _MaskTex, so its mask cannot be set.");
                            else
                            {
                                // Mask loaded LINEAR: its channels are displacement
                                // amounts the shader multiplies, not a colour. As
                                // sRGB a painted 0.5 samples as about 0.22 and the
                                // effect comes out nothing like the mask drawn.
                                var maskTex = LoadPackTexture(ctx, maskRel, linear: true);
                                if (maskTex == null)
                                    ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetSprite: mask '" +
                                                        maskRel + "' is not in the pack archive.");
                                else
                                {
                                    // Clone before writing: materials are shared
                                    // between every renderer using them, so
                                    // setting the mask in place would repaint
                                    // every other bust wearing the same one.
                                    var clone = new Material(mat);
                                    clone.SetTexture("_MaskTex", maskTex);
                                    sr.sharedMaterial = clone;
                                }
                            }
                        }
                        return false;
                    }

                case "EmitSignal":
                    {
                        // One action for both: a delay of zero is "now", which
                        // is what the separate immediate action was. Packs
                        // written before the merge carry no seconds at all and
                        // land here reading 0, so they behave exactly as they
                        // did.
                        string sig = (string)p["signal"];
                        float.TryParse((string)p["seconds"] ?? "0", NumberStyles.Float,
                                       CultureInfo.InvariantCulture, out var wait);

                        if (string.IsNullOrEmpty(sig)) return false;
                        if (wait > 0f && ctx.Plugin != null)
                            ctx.Plugin.StartCoroutine(EmitSignalAfter(wait, sig, ctx));
                        else
                            EmitGc2Signal(sig, ctx);
                        return false;
                    }

                // Hand the faded gameplay UI to whatever this node just opened,
                // so the dialogue's own ending doesn't fade it back in over the
                // top. See DialogueDispatcher.ReleaseUiOwnership.
                case "LeaveUiFaded":
                    DialogueDispatcher.ReleaseUiOwnership();
                    return false;

                // EmitSignalDelayed folded into EmitSignal above. Still read,
                // because a pack written before the merge names it and must
                // keep working whether or not its author has re-saved.
                case "EmitSignalDelayed":
                    goto case "EmitSignal";

                case "TransitionLevels":
                    {
                        // Cross-fade primitive — the host mod's EmitSignalGameObjectDelayed.
                        // Resolves both level tokens through the same path
                        // LevelActive uses, then drives the staged
                        // enable/wait/disable/wait/emit sequence on a
                        // fire-and-forget coroutine so the dialogue keeps
                        // running while the transition unfolds.
                        string fromToken = (string)p["fromLevel"] ?? "";
                        string toToken = (string)p["toLevel"] ?? "";
                        string sig = (string)p["signal"] ?? "";
                        float.TryParse((string)p["seconds"] ?? "3", NumberStyles.Float,
                                        CultureInfo.InvariantCulture, out var seconds);

                        var level5 = GameObject.Find("5_Levels")?.transform;
                        var fromGo = Plugin.ResolveLevelTarget(fromToken, ctx.PackId, level5);
                        var toGo = Plugin.ResolveLevelTarget(toToken, ctx.PackId, level5);
                        if (fromGo == null && toGo == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] TransitionLevels: " +
                                "neither fromLevel '" + fromToken + "' nor toLevel '" +
                                toToken + "' resolved — skipping.");
                            return false;
                        }
                        if (ctx.Plugin != null)
                            ctx.Plugin.StartCoroutine(TransitionLevelsCoroutine(
                                seconds, fromGo, toGo, sig, ctx));
                        return false;
                    }

                case "FadeSprite":
                    {
                        float.TryParse((string)p["to"] ?? "0", NumberStyles.Float,
                                        CultureInfo.InvariantCulture, out var to);
                        float.TryParse((string)p["seconds"] ?? "1", NumberStyles.Float,
                                        CultureInfo.InvariantCulture, out var seconds);
                        // Category-aware resolve (Direct Path / Level Overlay / Places / Bust),
                        // finding inactive objects. Falls back to legacy 'path'.
                        var go = ResolveByKind(p, ctx);
                        var sr = go != null ? go.GetComponent<SpriteRenderer>() : null;
                        if (sr == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] FadeSprite: target has no " +
                                "SpriteRenderer (or wasn't found).");
                            return false;
                        }
                        if (ctx.Plugin != null)
                            ctx.Plugin.StartCoroutine(FadeSpriteCoroutine(sr, to, seconds));
                        return false;
                    }

                case "SetComponentProperty":
                    {
                        var go = ResolveByKind(p, ctx);
                        if (go == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetComponentProperty: target '" +
                                (string)p["target"] + "' not found.");
                            return false;
                        }
                        string comp = ((string)p["component"] ?? "CanvasGroup").Trim();
                        string prop = ((string)p["property"] ?? "").Trim();
                        string raw = (string)p["value"] ?? "";
                        float.TryParse((string)p["seconds"] ?? "0", NumberStyles.Float,
                                        CultureInfo.InvariantCulture, out var propSecs);

                        // One case per supported component. Deliberately not
                        // reflection over an arbitrary type name: a typo would
                        // then fail somewhere inside the engine instead of here,
                        // and the editor could not offer a property list.
                        switch (comp)
                        {
                            case "CanvasGroup":
                                {
                                    // Added when absent. A fresh CanvasGroup is
                                    // inert (alpha 1, interactable, blocking), so
                                    // adding one changes nothing until the write
                                    // below — and without it the action would only
                                    // work on panels the game happened to author
                                    // one on.
                                    var cg = go.GetComponent<CanvasGroup>() ?? go.AddComponent<CanvasGroup>();
                                    switch (prop)
                                    {
                                        case "alpha":
                                            if (!float.TryParse(raw, NumberStyles.Float,
                                                                CultureInfo.InvariantCulture, out var alpha))
                                            {
                                                ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetComponentProperty: " +
                                                    "CanvasGroup.alpha needs a number, got '" + raw + "'.");
                                                return false;
                                            }
                                            if (propSecs > 0f && ctx.Plugin != null)
                                                ctx.Plugin.StartCoroutine(FadeCanvasGroupCoroutine(cg, alpha, propSecs));
                                            else
                                                cg.alpha = Mathf.Clamp01(alpha);
                                            return false;

                                        case "interactable":
                                        case "blocksRaycasts":
                                            if (!bool.TryParse(raw, out var flag))
                                            {
                                                ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetComponentProperty: " +
                                                    "CanvasGroup." + prop + " needs 'true' or 'false', got '" + raw + "'.");
                                                return false;
                                            }
                                            if (prop == "interactable") cg.interactable = flag;
                                            else cg.blocksRaycasts = flag;
                                            return false;

                                        default:
                                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetComponentProperty: " +
                                                "CanvasGroup has no supported property '" + prop +
                                                "' (alpha / interactable / blocksRaycasts).");
                                            return false;
                                    }
                                }

                            default:
                                ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetComponentProperty: " +
                                    "unsupported component '" + comp + "' (supported: CanvasGroup).");
                                return false;
                        }
                    }

                case "MoveGameObject":
                    {
                        // (target resolved via ResolveByKind below)
                        // Eased move that HOLDS the target (a level pan
                        // slides the level), or — when 'home' is set — eases back
                        // to where the object started and releases. See PackMover.
                        var go = ResolveByKind(p, ctx);
                        if (go == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] MoveGameObject: target '" +
                                (string)p["target"] + "' not found.");
                            return false;
                        }
                        float.TryParse((string)p["seconds"] ?? "1", NumberStyles.Float, CultureInfo.InvariantCulture, out var mSecs);
                        bool.TryParse((string)p["home"] ?? "false", out var home);

                        var mover = go.GetComponent<PackMover>() ?? go.AddComponent<PackMover>();
                        if (home)
                        {
                            // Return to the position captured before the first move.
                            mover.MoveHome(mSecs);
                            return false;
                        }

                        float.TryParse((string)p["x"] ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out var mx);
                        float.TryParse((string)p["y"] ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out var my);
                        bool.TryParse((string)p["relative"] ?? "false", out var relative);

                        // World position — matches the host mod's pan and stays
                        // meaningful despite the level parent's small scale.
                        Vector3 cur = go.transform.position;
                        Vector3 dest = relative
                            ? new Vector3(cur.x + mx, cur.y + my, cur.z)
                            : new Vector3(mx, my, cur.z);
                        mover.MoveTo(dest, mSecs);
                        return false;
                    }

                case "TransformGameObject":
                    {
                        // Local position and scale, eased or at once, and left
                        // there: how the game frames a picture (zoom onto part
                        // of a slide, then back). Empty leaves that one alone.
                        var go = ResolveByKind(p, ctx);
                        if (go == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] TransformGameObject: target '" +
                                (string)p["target"] + "' not found.");
                            return false;
                        }
                        var t = go.transform;
                        float? tx = OptionalFloat(p, "x"), ty = OptionalFloat(p, "y"), ts = OptionalFloat(p, "scale");
                        float.TryParse((string)p["seconds"] ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out var tSecs);
                        Vector3 toPosition = new Vector3(tx ?? t.localPosition.x, ty ?? t.localPosition.y, t.localPosition.z);
                        Vector3 toScale = ts.HasValue ? new Vector3(ts.Value, ts.Value, t.localScale.z) : t.localScale;
                        // A MoveGameObject holding it would pull it straight back.
                        if (tx.HasValue || ty.HasValue) go.GetComponent<PackMover>()?.Release();
                        int run = ++_transformRuns;
                        _transformRun[t] = run;
                        if (tSecs <= 0f || ctx.Plugin == null)
                        {
                            t.localPosition = toPosition;
                            t.localScale = toScale;
                        }
                        else ctx.Plugin.StartCoroutine(TransformCoroutine(t, toPosition, toScale, tSecs, run));
                        return false;
                    }

                case "PlayDialogue":
                    {
                        // Asked for now, played once nothing is on screen and the
                        // game is not busy: on a line, after its dialogue ends.
                        bool game = string.Equals((string)p["source"], "vanilla", System.StringComparison.OrdinalIgnoreCase);
                        string which = Deref((string)p[game ? "conversation" : "dialogue"] ?? "", ctx).Trim();
                        if (which.Length == 0)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] PlayDialogue: no " + (game ? "conversation" : "dialogue") + " named.");
                            return false;
                        }
                        var dispatcher = Plugin.DispatcherOf(ctx.PackId);
                        if (dispatcher == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] PlayDialogue: pack " + ctx.PackId + " has no dialogues to play from.");
                            return false;
                        }
                        dispatcher.RequestPlay(game, which, Deref((string)p["afterName"] ?? "", ctx).Trim(),
                                               Deref((string)p["afterValue"] ?? "", ctx));
                        return false;
                    }

                case "Travel":
                    {
                        // The journey the place's navigator button makes, once
                        // the game is free to make it: on a line, after its
                        // dialogue (NavigatorRuntime.RequestTravel).
                        string token = Deref((string)p["target"] ?? "", ctx).Trim();
                        var place = Plugin.ResolvePlace(token, ctx.PackId, GameObject.Find("5_Levels")?.transform);
                        if (place == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] Travel: no place '" + token + "'.");
                            return false;
                        }
                        NavigatorRuntime.RequestTravel(place, Deref((string)p["music"] ?? "", ctx).Trim(), ctx.Log);
                        return false;
                    }

                case "SpinGameObject":
                    {
                        // Start/stop a constant Z-spin via a PackSpin component.
                        var go = ResolveByKind(p, ctx);
                        if (go == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SpinGameObject: target '" +
                                (string)p["target"] + "' not found.");
                            return false;
                        }
                        float.TryParse((string)p["speed"] ?? "1", NumberStyles.Float, CultureInfo.InvariantCulture, out var speed);
                        bool.TryParse((string)p["enable"] ?? "true", out var enable);

                        var spin = go.GetComponent<PackSpin>();
                        if (spin == null) spin = go.AddComponent<PackSpin>();
                        spin.DegreesPerSecond = speed;
                        spin.enabled = enable;
                        return false;
                    }

                case "PlaySFX":
                    {
                        // Look up the entry, pick a random clip from
                        // its loaded variants, then schedule a
                        // PlayOneShot (immediately if delay is 0,
                        // otherwise on a fire-and-forget coroutine so
                        // the dialogue doesn't block).
                        string clipName = (string)p["clip"];
                        if (string.IsNullOrEmpty(clipName)) return false;
                        float? volume = null;
                        if (p["volume"] != null)
                        {
                            float v;
                            if (float.TryParse((string)p["volume"], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) volume = v;
                            else volume = 0f;   // as before: a volume that does not read is silence
                        }
                        float delay = 0f;
                        if (p["delay"] != null)
                            float.TryParse((string)p["delay"], NumberStyles.Float,
                                            CultureInfo.InvariantCulture, out delay);
                        PlaySound(clipName, volume, delay, ctx, "PlaySFX");
                        return false;
                    }

                case SMSModForge.Shared.MusicDo.ActionType:
                    MusicSwitch.Do(p, ctx);
                    return false;

                case SMSModForge.Shared.ObjectMoves.ActionType:
                    {
                        var go = ResolveByKind(p, ctx);
                        if (go == null)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] Animate: target '" + (string)p["target"] + "' not found.");
                            return false;
                        }
                        ObjectAnimations.AnimateObject(p, go, ctx);
                        return false;
                    }

                case SMSModForge.Shared.CameraMoves.ActionType:
                    CameraControls.MoveCamera(p, ctx);
                    return false;

                case SMSModForge.Shared.PcWallpaper.ActionType:
                    WallpaperMemory.SelectFor(p, ctx);
                    return false;

                case "SwitchMusic":   // until 2.0.0, in packs not saved since
                    {
                        MusicSwitch.To((string)p["music"]);
                        return false;
                    }

                case "ActivateScene":
                    {
                        // Legacy alias — pre-unify packs (and the original extracted
                        // dialogues) emit this activate-only action. Newer packs use
                        // SetGameObjectActive { kind: Scene }. Both land in ToggleScene.
                        string sceneKey = (string)p["scene"] ?? (string)p["target"] ?? "";
                        ToggleScene(sceneKey, true, ctx);
                        return false;
                    }

                case "DeactivateAllScenes":
                    {
                        if (ctx.Scenes == null) return false;
                        foreach (var entry in ctx.Scenes.All)
                            if (entry.SceneGo != null) entry.SceneGo.SetActive(false);
                        // ...and the game's own scenes this pack showed (1.9.0):
                        // "every scene this pack showed" is what the editor says.
                        foreach (var game in ctx.Scenes.GameScenesShown)
                            game.SetActive(false);
                        return false;
                    }

                case "Wait":
                    {
                        // The actions after it wait - which, until 1.7.0, they
                        // did not: this started a coroutine that waited and
                        // then did nothing, and everything after it ran at once.
                        // 0.5 when unset, what the editor shows an untouched
                        // Wait as.
                        float.TryParse((string)p["seconds"] ?? "0.5", NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds);
                        _hold = Mathf.Max(0f, seconds);
                        return false;
                    }

                case SMSModForge.Shared.Effects.PlayAction:
                    {
                        // An effect of the pack's: where it says, or where this row says.
                        float? fx = null, fy = null;
                        float v;
                        if (p[SMSModForge.Shared.Effects.XField] != null && float.TryParse((string)p[SMSModForge.Shared.Effects.XField], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) fx = v;
                        if (p[SMSModForge.Shared.Effects.YField] != null && float.TryParse((string)p[SMSModForge.Shared.Effects.YField], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) fy = v;
                        EffectRuntime.Play(ctx, (string)p[SMSModForge.Shared.Effects.EffectParam], fx, fy);
                        return false;
                    }
                case SMSModForge.Shared.Effects.StopAction:
                    EffectRuntime.Stop(ctx, (string)p[SMSModForge.Shared.Effects.EffectParam]);
                    return false;

                case SMSModForge.Shared.Transitions.ActionType:
                    {
                        // In, on screen, out - one row for what used to be two
                        // signals timed by hand. The actions after it wait until
                        // the screen is covered, so whatever they change is not
                        // seen changing.
                        string style = (string)p[SMSModForge.Shared.Transitions.StyleParam] ?? SMSModForge.Shared.Transitions.FadeToBlack;
                        float seconds = SMSModForge.Shared.Transitions.DefaultSeconds;
                        if (p[SMSModForge.Shared.Transitions.SecondsParam] != null)
                            float.TryParse((string)p[SMSModForge.Shared.Transitions.SecondsParam], NumberStyles.Float,
                                           CultureInfo.InvariantCulture, out seconds);
                        string text = (string)p[SMSModForge.Shared.Transitions.TextParam];
                        _hold = TransitionRuntime.Play(style, seconds, text, ctx);
                        return false;
                    }

                case "PickRandomFromList":
                    {
                        // Generalised port of a host random-target picker.
                        // `source` accepts three shapes:
                        //   1. literal CSV  -- "A,B,C"
                        //   2. $varName referencing a String var with CSV
                        //   3. $varName referencing a List var (JSON array)
                        // The third form is preferred for any list maintained
                        // by AddToList / RemoveFromList — no parser dance.
                        // Target: standalone action uses 'target'; the Variable
                        // action's "Random from list" operation uses 'name'.
                        string target = (string)p["target"] ?? (string)p["name"] ?? "";
                        if (string.IsNullOrEmpty(target)) return false;

                        // 'fromList' (Variable operation) names a List variable
                        // directly — no '$' prefix. The standalone 'source' param
                        // accepts a literal CSV, '$varName', or a bare list name.
                        // Left as authored: ReadListParam below resolves it,
                        // and doing it here as well would resolve a name twice.
                        string fromList = (string)p["fromList"] ?? "";
                        string source = !string.IsNullOrEmpty(fromList) ? fromList : ((string)p["source"] ?? "");
                        var items = ReadListParam(source, ctx, treatBareAsVarName: !string.IsNullOrEmpty(fromList));
                        // 'excluding' subtracts a second list before picking —
                        // the set-difference-then-pick that "claim a free slot
                        // nobody else is standing on" needs. Same three shapes
                        // as 'source'. Comparison is exact + ordinal, matching
                        // ListContains.
                        int beforeExcluded = items.Count;
                        string excluding = (string)p["excluding"] ?? "";
                        if (!string.IsNullOrEmpty(excluding))
                        {
                            foreach (var taken in ReadListParam(excluding, ctx))
                                items.RemoveAll(i => string.Equals(i, taken, System.StringComparison.Ordinal));
                        }

                        if (items.Count == 0)
                        {
                            // 'fallback' is what to write when nothing survives —
                            // an overflow slot with unlimited capacity, say.
                            // Absent, the old behaviour (clear the target) stands.
                            string fallback = DerefParam(p, "fallback", ctx);
                            ctx.Log?.LogInfo("[SMSModForge.PackPlugin] Random-from-list: source '" + source +
                                             "' had " + beforeExcluded + " item(s), none left after excluding '" +
                                             excluding + "' — " + target + " = '" + fallback + "'");
                            ctx.Vars?.Set(target, fallback);
                            return false;
                        }
                        string picked = items[UnityEngine.Random.Range(0, items.Count)];
                        ctx.Log?.LogInfo("[SMSModForge.PackPlugin] Random-from-list: " + target + " = '" +
                                         picked + "' (picked from " + items.Count + " of " + beforeExcluded + ": " +
                                         string.Join(", ", items.ToArray()) + ")");
                        ctx.Vars?.Set(target, picked);
                        return false;
                    }

                case "AddToList":
                    {
                        string listName = Deref((string)p["list"] ?? "", ctx);
                        string value = DerefParam(p, "value", ctx);
                        bool unique = bool.TryParse((string)p["unique"], out var u) && u;
                        if (unique)
                        {
                            var cur = ctx.Vars?.GetList(listName);
                            if (cur != null && cur.Contains(value)) return false; // already present
                        }
                        ctx.Vars?.ListAdd(listName, value);
                        return false;
                    }

                case "RemoveFromList":
                    {
                        string listName = Deref((string)p["list"] ?? "", ctx);
                        string value = DerefParam(p, "value", ctx);
                        ctx.Vars?.ListRemove(listName, value);
                        return false;
                    }

                case "ClearList":
                    {
                        string listName = Deref((string)p["list"] ?? "", ctx);
                        ctx.Vars?.ListClear(listName);
                        return false;
                    }

                case "DiceRoll":
                    {
                        // Weighted one-of-N: roll once, execute EXACTLY ONE
                        // branch. The editor enforces chances summing to 100;
                        // the runtime rolls against the actual total anyway so
                        // a hand-edited pack still picks proportionally.
                        var branches = a["branches"] as JArray;
                        if (branches == null || branches.Count == 0)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] DiceRoll has no branches — skipped.");
                            return false;
                        }
                        int total = 0;
                        foreach (var b in branches) total += (int?)((JObject)b)["chance"] ?? 0;
                        if (total <= 0)
                        {
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] DiceRoll chances sum to 0 — skipped.");
                            return false;
                        }
                        if (total != 100)
                            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] DiceRoll chances sum to " +
                                                total + "% (expected 100) — rolling proportionally.");

                        int roll = UnityEngine.Random.Range(1, total + 1); // 1..total inclusive
                        int cumulative = 0;
                        for (int i = 0; i < branches.Count; i++)
                        {
                            var branch = (JObject)branches[i];
                            cumulative += (int?)branch["chance"] ?? 0;
                            if (roll > cumulative) continue;

                            var chosen = branch["action"] as JObject;
                            ctx.Log?.LogInfo("[SMSModForge.PackPlugin] DiceRoll: rolled " + roll + "/" + total +
                                             " → branch " + (i + 1) + " of " + branches.Count +
                                             " (" + ((int?)branch["chance"] ?? 0) + "%): " +
                                             (chosen != null ? (string)chosen["type"] : "<no action>"));
                            if (chosen == null) return false;
                            // Recurse through the normal dispatcher so every
                            // action type (nested dice rolls included) works.
                            return ExecuteOne(chosen, ctx);
                        }
                        return false; // unreachable when chances are sane
                    }

                case SMSModForge.Shared.QuestVocabulary.ActionType:
                    {
                        // Journal state, which the game saves with the player's
                        // own save - nothing in the pack store changes, so there
                        // is nothing to flush. The value goes through the deref so
                        // a counter can be set from a variable, like every other
                        // number an action takes.
                        QuestRuntime.Run(p, DerefParam(p, SMSModForge.Shared.QuestVocabulary.ValueParam, ctx), ctx);
                        return false;
                    }

                case "SetWeather":
                    {
                        string weather = (string)p["weather"] ?? "Clear";
                        WeatherRuntime.Apply(weather);
                        ctx.Log?.LogInfo("[SMSModForge.PackPlugin] SetWeather: " + weather +
                                         " (rainy-day=" + WeatherRuntime.IsRaining +
                                         ", snowy-day=" + WeatherRuntime.IsSnowing + ")");
                        return false;
                    }

                case "CountList":
                    {
                        // The Variable action's "List count" operation: write the
                        // number of entries in a List variable into the target.
                        string listName = Deref((string)p["fromList"] ?? (string)p["list"] ?? "", ctx);
                        string target = (string)p["name"] ?? (string)p["target"] ?? "";
                        if (string.IsNullOrEmpty(listName) || string.IsNullOrEmpty(target) || ctx.Vars == null)
                            return false;
                        int count = ctx.Vars.GetList(listName).Count;
                        ctx.Log?.LogInfo("[SMSModForge.PackPlugin] List-count: " + target + " = " +
                                         count + " (entries in '" + listName + "')");
                        return ctx.Vars.Set(target, count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }

                default:
                    ctx.Log?.LogWarning("[SMSModForge.PackPlugin] Unknown action type '" + type + "'");
                    return false;
            }
        }

        /// <summary>
        /// Public entry for code-driven signal emission (the dialogue
        /// dispatcher's automatic <c>FadeUI</c> on start/end uses this).
        /// Same reflection path the <c>EmitSignal</c> action takes.
        /// </summary>
        public static void EmitSignal(string signalName, PackContext ctx)
            => EmitGc2Signal(signalName, ctx);

        /// <summary>
        /// Fire-and-forget delayed signal emit. Driven by the
        /// <see cref="NodeActionTypes.EmitSignalDelayed"/> action — the
        /// action itself returns immediately, this coroutine waits the
        /// requested seconds and then routes through the same
        /// <see cref="EmitGc2Signal"/> path as a regular EmitSignal.
        /// </summary>
        private static IEnumerator EmitSignalAfter(float seconds, string signalName, PackContext ctx)
        {
            if (seconds > 0f) yield return new WaitForSeconds(seconds);
            EmitGc2Signal(signalName, ctx);
        }

        /// <summary>
        /// A sound by name, as Play SFX plays it: one of the pack's own (a random one of its clips, at its volume),
        /// else one of the game's, so a pack can use a sound the player already has rather than shipping a copy -
        /// at <paramref name="volume"/> when given, after <paramref name="delay"/> seconds. Also what a scene's
        /// sound plays (SceneShowing). False when it is neither.
        /// </summary>
        internal static bool PlaySound(string clipName, float? volume, float delay, PackContext ctx, string who)
        {
            if (string.IsNullOrEmpty(clipName)) return false;
            var entry = ctx.Sfx?.Get(clipName);
            if (entry == null)
            {
                var vanillaClip = UiAssets.Sound(clipName);
                if (vanillaClip != null)
                {
                    TryPlayOneShot(vanillaClip, volume ?? 1f, ctx);
                    return true;
                }
                ctx.Log?.LogWarning("[SMSModForge.PackPlugin] " + who + ": " +
                    "clip '" + clipName + "' is neither one of pack '" + ctx.PackId +
                    "'s own sounds nor one of the game's.");
                return false;
            }
            var clip = ctx.Sfx.PickRandomClip(entry);
            float v = volume ?? entry.DefaultVolume;
            if (delay > 0f && ctx.Plugin != null)
                ctx.Plugin.StartCoroutine(PlayOneShotAfter(delay, clip, v, ctx));
            else
                TryPlayOneShot(clip, v, ctx);
            return true;
        }

        /// <summary>
        /// Play a one-shot SFX clip through the game's managed UI audio
        /// channel (see <see cref="GameAudio"/>). Tolerant of an unloaded
        /// clip (the async loader hasn't finished) — silently no-ops in that
        /// case rather than throwing, so a node firing during the load window
        /// doesn't crash the dialogue.
        /// </summary>
        private static void TryPlayOneShot(AudioClip clip, float volume, PackContext ctx)
        {
            if (clip == null) return;
            GameAudio.PlayUi(clip, volume);
        }

        /// <summary>
        /// Fire-and-forget delayed SFX play. Used by
        /// <see cref="NodeActionTypes.PlaySFX"/> when the action's
        /// <c>delay</c> param is non-zero — the action returns
        /// immediately so the dialogue keeps flowing, the clip
        /// triggers after the wait.
        /// </summary>
        private static IEnumerator PlayOneShotAfter(float seconds, AudioClip clip,
                                                     float volume, PackContext ctx)
        {
            if (seconds > 0f) yield return new WaitForSeconds(seconds);
            TryPlayOneShot(clip, volume, ctx);
        }

        /// <summary>
        /// Mirrors the host mod's <c>EmitSignalGameObjectDelayedCoroutine</c>:
        /// enables GC2 trigger components on the source level, waits
        /// 2/3 of the delay, swaps the from/to levels, waits the
        /// remaining third, then emits the signal. Tolerates either
        /// from or to being null so partial transitions still work
        /// (e.g. only fading out the current level when there's no
        /// destination to bring in).
        /// </summary>
        private static IEnumerator TransitionLevelsCoroutine(float seconds,
            GameObject fromGo, GameObject toGo, string signalName, PackContext ctx)
        {
            // Step 1: re-enable the source's Trigger + Conditions in case
            // a previous transition disabled them. Components are looked
            // up by type name so we don't hard-link to GC2's
            // VisualScripting assembly.
            SetBehaviourEnabledByName(fromGo, "Trigger", true);
            SetBehaviourEnabledByName(fromGo, "Conditions", true);

            // Step 2: wait the bulk of the duration.
            float twoThirds = Mathf.Max(0f, seconds) * 2f / 3f;
            if (twoThirds > 0f) yield return new WaitForSeconds(twoThirds);

            // Step 3: take the source down.
            if (fromGo != null) fromGo.SetActive(false);

            // Step 4: silence the destination's triggers so its
            // OnEnable doesn't fire a spurious vanilla-dialogue start
            // (matches what the host mod's coroutine does to suppress
            // the new level's roomtalk trigger during the swap).
            SetBehaviourEnabledByName(toGo, "Trigger", false);
            SetBehaviourEnabledByName(toGo, "Conditions", false);

            // Step 5: bring the destination up.
            if (toGo != null) toGo.SetActive(true);

            // Step 6: the remaining third — typically the fade-out → emit
            // window where the player is looking at a black screen.
            float remaining = Mathf.Max(0f, seconds) - twoThirds;
            if (remaining > 0f) yield return new WaitForSeconds(remaining);

            // Step 7: fire the signal that drives the fade-back-in.
            if (!string.IsNullOrEmpty(signalName)) EmitGc2Signal(signalName, ctx);
        }

        /// <summary>
        /// Set <c>Behaviour.enabled</c> on every component of a given
        /// type-name on <paramref name="go"/>. Looked up by type name
        /// so we don't have to hard-link the GC2 VisualScripting
        /// assembly the <c>Trigger</c> / <c>Conditions</c> types live
        /// in.
        /// </summary>
        private static void SetBehaviourEnabledByName(GameObject go, string typeName, bool enabled)
        {
            if (go == null) return;
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null) continue;
                if (c.GetType().Name != typeName) continue;
                if (c is Behaviour b) b.enabled = enabled;
            }
        }

        /// <summary>A variable action whose 'source' param targets the vanilla GC2
        /// GlobalNameVariable store rather than the per-pack store.</summary>
        private static bool IsVanilla(JObject p)
            => string.Equals((string)p["source"], "vanilla", System.StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Resolves a <c>$varName</c> reference in a *value* param to that
        /// variable's current value; anything else is returned verbatim.
        /// <para/>
        /// The <c>$</c> convention already existed on
        /// <c>PickRandomFromList.source</c>; this generalises it to the value
        /// params of the list and variable actions, which is what lets a rule
        /// say "take the slot this character is standing on out of the occupied
        /// list" (<c>RemoveFromList value=$Location_Anis</c>) instead of only
        /// ever handling literals.
        /// <para/>
        /// Escape a literal dollar sign by doubling it (<c>$$</c>), so authored
        /// text that genuinely starts with '$' is still expressible. An unknown
        /// variable resolves to empty, matching how the stores read undeclared
        /// names elsewhere.
        /// </summary>
        internal static string Deref(string raw, PackContext ctx)
        {
            // Anywhere in the string, not only at the front: a name is often
            // BUILT from a variable - "Gifting_Gifted_$Gifting_Target" - and
            // read at the moment it is used, so it follows the variable rather
            // than being fixed when the pack loaded.
            return SMSModForge.Shared.VarText.Resolve(
                raw, name => ctx?.Vars == null ? "" : ctx.Vars.GetString(name));
        }

        /// <summary>
        /// Reads a param and dereferences a <c>$varName</c> in it, against
        /// whichever store the action's <c>valueSource</c> names.
        /// <para/>
        /// The mirror of the condition side, and of this action's own
        /// <c>source</c>: that says where the value is WRITTEN, this says where
        /// a value READ into it comes from. Without it "set this variable to
        /// whatever that one holds" only worked when the other one was the
        /// pack's own, so the game's own steps - "Set Core[Cash] =
        /// Core[Cash] - Core_2[frankmoneyrequest]" - had no equivalent.
        /// </summary>
        private static string DerefParam(JObject p, string key, PackContext ctx)
        {
            string raw = (string)p[key] ?? "";
            if (!string.Equals((string)p["valueSource"], "vanilla",
                               System.StringComparison.OrdinalIgnoreCase))
                return Deref(raw, ctx);

            return SMSModForge.Shared.VarText.Resolve(
                raw, name => SMSModForge.Shared.VarCompare.Text(GameVariableBridge.Get(name)));
        }

        /// <summary>
        /// Reads a list-shaped param into its items. Accepts the three shapes
        /// <c>PickRandomFromList.source</c> has always taken, so <c>excluding</c>
        /// behaves identically:
        /// <list type="number">
        ///   <item>a literal CSV — <c>"A,B,C"</c></item>
        ///   <item><c>$varName</c> — a List variable (JSON array), or a String
        ///   variable holding CSV as a fallback</item>
        ///   <item>a bare variable name, when <paramref name="treatBareAsVarName"/>
        ///   is set (the Variable action's <c>fromList</c> operation)</item>
        /// </list>
        /// Returns an empty list rather than null for anything unresolvable.
        /// </summary>
        /// <summary>Names inside a string, resolved against the pack's
        /// variables. The same routine everything else uses - see VarText.</summary>
        private static string Text(string raw, PackContext ctx)
            => string.IsNullOrEmpty(raw) || raw.IndexOf('$') < 0
                ? raw   // what Resolve returns at once, without the lookup it would not call
                : SMSModForge.Shared.VarText.Resolve(
                    raw, name => ctx?.Vars == null ? "" : ctx.Vars.GetString(name));

        internal static System.Collections.Generic.List<string> ReadListParam(
            string spec, PackContext ctx, bool treatBareAsVarName = false)
        {
            var items = new System.Collections.Generic.List<string>();
            if (string.IsNullOrEmpty(spec)) return items;

            // A leading '$' means "the rest is a list's NAME" and that name
            // can itself be built from variables, so it is resolved as text
            // before being used to look anything up. A literal CSV gets the
            // same treatment, so "A,B,$Chosen" works as it reads.
            string varRef = spec.StartsWith("$") ? Text(spec.Substring(1), ctx)
                          : treatBareAsVarName ? Text(spec, ctx) : null;
            if (varRef == null) spec = Text(spec, ctx);

            if (varRef != null && ctx?.Vars != null)
            {
                // Prefer the List variable's JSON array; fall back to a CSV
                // string variable of the same name.
                var listItems = ctx.Vars.GetList(varRef);
                if (listItems.Count > 0) { items.AddRange(listItems); return items; }

                spec = ctx.Vars.GetString(varRef) ?? "";
                // An EMPTY List variable stores the literal "[]", and CSV-splitting
                // that yields one bogus item spelled "[]" — which then gets picked
                // and written to the target. Recognise a JSON array as an empty
                // list instead. This matters much more now that 'excluding' can
                // legitimately empty a source, and the 'fallback' path depends on
                // actually reaching zero items.
                string trimmed = spec.Trim();
                if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[trimmed.Length - 1] == ']')
                    return items;
            }
            else if (varRef != null)
            {
                return items;   // '$ref' with no store to resolve against
            }

            foreach (var part in spec.Split(','))
            {
                var trimmed = part.Trim();
                if (!string.IsNullOrEmpty(trimmed)) items.Add(trimmed);
            }
            return items;
        }

        /// <summary>
        /// Write a vanilla GC2 global by name, inferring the stored type from the
        /// authored string: <c>true</c>/<c>false</c> → bool, a parseable number →
        /// double, anything else → string. Mirrors how the editor's value box is
        /// interpreted for pack variables.
        /// </summary>
        private static void SetGameVar(string name, string value)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (bool.TryParse(value, out var b)) GameVariableBridge.SetBool(name, b);
            else if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                GameVariableBridge.SetDouble(name, d);
            else GameVariableBridge.Set(name, value);
        }

        /// <summary>
        /// Tween a <see cref="SpriteRenderer"/>'s alpha to a target
        /// over a duration. Generic alpha-tween primitive ported
        /// from a host fade helper. Safe across the
        /// sprite being destroyed mid-tween — bails out cleanly if
        /// the renderer goes null.
        /// </summary>
        /// <summary>Tween a CanvasGroup's alpha, mirroring
        /// <see cref="FadeSpriteCoroutine"/>. Only the alpha moves — the input
        /// flags were applied by the caller before this started.</summary>
        private static IEnumerator FadeCanvasGroupCoroutine(CanvasGroup cg, float to, float seconds)
        {
            if (cg == null) yield break;
            float startAlpha = cg.alpha;
            float target = Mathf.Clamp01(to);
            float t = 0f;
            float dur = Mathf.Max(0.0001f, seconds);
            while (t < dur)
            {
                if (cg == null) yield break;
                t += Time.deltaTime;
                cg.alpha = Mathf.Lerp(startAlpha, target, Mathf.Clamp01(t / dur));
                yield return null;
            }
            if (cg != null) cg.alpha = target;
        }

        private static IEnumerator FadeSpriteCoroutine(SpriteRenderer sr, float to, float seconds)
        {
            if (sr == null) yield break;
            float startAlpha = sr.color.a;
            float t = 0f;
            float dur = Mathf.Max(0.0001f, seconds);
            while (t < dur)
            {
                if (sr == null) yield break;
                t += Time.deltaTime;
                float alpha = Mathf.Lerp(startAlpha, to, Mathf.Clamp01(t / dur));
                var c = sr.color; c.a = alpha; sr.color = c;
                yield return null;
            }
            if (sr != null)
            {
                var c = sr.color; c.a = to; sr.color = c;
            }
        }

        /// <summary>
        /// An actor's bust leaves the stage: the bust's own fade-out, by
        /// activating its base child's Leave branch (a FadeInSprite + Trigger
        /// that stage the exit and switch the bust off at the end). The base
        /// child is MBase1 on most busts but e.g. D1Base on others, so it is
        /// found the way sprite-focus finds it (FindMBase: MBase1, else first
        /// child). A bust with no Leave branch (a pack-built one) is switched
        /// off at once. False when the actor has no bust up.
        /// </summary>
        internal static bool LeaveBustOf(string actor, PackContext ctx)
        {
            var bust = ctx.Actors?.GetCurrentBustGo(actor ?? "");
            if (bust == null || !bust.activeInHierarchy) return false;
            var mbase = ActorRegistry.FindMBase(bust);
            var leave = mbase != null ? mbase.Find("Leave") : null;
            if (leave != null)
                leave.gameObject.SetActive(true);
            else
                bust.SetActive(false);
            return true;
        }

        /// <summary>Which <c>TransformGameObject</c> owns each object now: a
        /// later one takes it over rather than fighting the first.</summary>
        private static readonly Dictionary<Transform, int> _transformRun = new Dictionary<Transform, int>();
        private static int _transformRuns;

        /// <summary>Eases local position and scale from where they are to
        /// <paramref name="position"/> / <paramref name="scale"/> - in and out, as
        /// MoveGameObject does - and leaves them there.</summary>
        private static IEnumerator TransformCoroutine(Transform t, Vector3 position, Vector3 scale, float seconds, int run)
        {
            if (t == null) yield break;
            Vector3 fromPosition = t.localPosition, fromScale = t.localScale;
            float elapsed = 0f;
            float dur = Mathf.Max(0.0001f, seconds);
            while (elapsed < dur)
            {
                if (t == null || !_transformRun.TryGetValue(t, out var owner) || owner != run) yield break;
                elapsed += Time.deltaTime;
                float k = Mathf.Clamp01(elapsed / dur);
                float e = k * k * (3f - 2f * k);
                t.localPosition = Vector3.Lerp(fromPosition, position, e);
                t.localScale = Vector3.Lerp(fromScale, scale, e);
                yield return null;
            }
            if (t == null || !_transformRun.TryGetValue(t, out var last) || last != run) yield break;
            t.localPosition = position;
            t.localScale = scale;
            _transformRun.Remove(t);
        }

        /// <summary>A number param, or null when it is empty or not a number:
        /// "leave this one as it is".</summary>
        private static float? OptionalFloat(JObject p, string key)
        {
            string raw = ((string)p[key] ?? "").Trim();
            return raw.Length > 0 && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                ? v : (float?)null;
        }

        /// <summary>
        /// Resolve a Move/Spin target string: a level token
        /// (<c>self:</c> / <c>place:</c> / <c>vanilla:</c>) goes through the same
        /// resolver TransitionLevels uses; anything else is treated as a plain
        /// GameObject / overlay name (active or inactive).
        /// </summary>
        private static GameObject ResolveActionTarget(string s, PackContext ctx)
        {
            if (string.IsNullOrEmpty(s)) return null;
            if (s.Contains(":"))
            {
                var level5 = GameObject.Find("5_Levels")?.transform;
                var lvl = Plugin.ResolveLevelTarget(s, ctx.PackId, level5);
                if (lvl != null) return lvl;
            }
            return TransformExtensions.ResolveGameObject(s);
        }

        /// <summary>
        /// Resolve a GameObject-targeting action's target by its <c>kind</c>
        /// category (Direct Path / Level Overlay / Places / Bust). Shared by
        /// FadeSprite / MoveGameObject / SpinGameObject. Reads the canonical
        /// <c>target</c> param (falling back to legacy <c>path</c>); a
        /// <c>Level Overlay</c> with an <c>overlayLevel</c> resolves strictly
        /// inside that level (including inactive children). The default —
        /// Direct Path, or no <c>kind</c> at all — routes through
        /// <see cref="ResolveActionTarget"/>, so actions authored before
        /// categories (a bare level token or GO name) keep resolving.
        /// </summary>
        /// <summary>True for the level-scoped target categories: GameObjects,
        /// and NPCs (1.6.3), whose placed NPCs are GameObjects of the level too
        /// and are found the same way. Accepts GameObjects' two older names,
        /// "Level Overlay" and "Extra GameObjects", so a pack exported before
        /// either rename still resolves inside its level.</summary>
        internal static bool IsOverlayKind(string kind)
            => kind == "GameObjects" || kind == "Level Overlay" || kind == "Extra GameObjects"
               || kind == "NPCs";

        /// <summary>A pack scene's GameObject, by scene key.</summary>
        private static GameObject ResolveSceneGo(string sceneKey, PackContext ctx)
        {
            if (ctx.Scenes != null && ctx.Scenes.TryGet(sceneKey, out var entry)) return entry.SceneGo;
            return GameScene(sceneKey);
        }

        /// <summary>
        /// One of the game's own scenes named by a Scene-category target (1.9.0):
        /// by where it sits, <c>4_CG_Manager-Sexy/Samanthabeach</c>, the way the
        /// editor lists them. Null for anything else - a pack's key is looked up
        /// in its registry first, and a key never has the game's root in it.
        /// </summary>
        internal static GameObject GameScene(string target)
        {
            if (string.IsNullOrEmpty(target)
                || !target.StartsWith(GameSceneRootPrefix, System.StringComparison.Ordinal)
                || target.IndexOf('/') < 0) return null;
            return VanillaSceneExtensions.Find(target);
        }

        /// <summary>What every one of the game's scene roots is called before its group.</summary>
        internal const string GameSceneRootPrefix = "4_CG_Manager-";

        /// <summary>
        /// Load a PNG out of the pack archive at its own dimensions. Null when
        /// the path is not in the archive, so callers can say which one missed
        /// rather than silently drawing nothing.
        /// </summary>
        private static Texture2D LoadPackTexture(PackContext ctx, string rel, bool linear)
        {
            if (ctx.Pack == null || string.IsNullOrEmpty(rel) || !ctx.Pack.Has(rel)) return null;
            byte[] bytes = ctx.Pack.ReadBytes(rel);
            if (bytes == null) return null;
            // Size is a placeholder — LoadImage resizes to the PNG's own.
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear);
            if (!tex.LoadImage(bytes)) return null;
            tex.filterMode = FilterMode.Point;
            return tex;
        }

        /// <summary>
        /// Swap a scene's art for an animation, mid-dialogue.
        /// <para/>
        /// The same two routes the scene factory uses, for the same reasons —
        /// decoded frames for a GIF, the engine's player for a video — and the
        /// same fitting, so a swapped-in animation is the size the scene it
        /// replaced was.
        /// <para/>
        /// Any existing animation on the object is torn off first. Without
        /// that, swapping twice leaves two players driving one renderer and
        /// the picture flickers between them.
        /// </summary>
        private static bool Animate(GameObject go, SpriteRenderer sr, string rel,
                                    JObject p, PackContext ctx)
        {
            StopAnimations(go);

            bool loop = p["loop"] == null || (bool)p["loop"];
            int kind = SMSModForge.Shared.MediaKinds.KindOf(rel);

            if (kind == SMSModForge.Shared.MediaKinds.Gif)
            {
                double[] delays;
                var frames = AnimatedSprite.LoadFrames(
                    ctx.Pack, rel, out delays, tex => FittedSprite.CreateScene(tex));
                if (frames == null || frames.Length == 0)
                {
                    ctx.Log?.LogWarning("[SMSModForge.PackPlugin] SetSprite: '" + rel
                                        + "' has no decoded frames beside it ("
                                        + SMSModForge.Shared.MediaKinds.FramesFolderFor(rel)
                                        + "). Re-save the pack in ModForge to write them.");
                    return false;
                }

                sr.sprite = frames[0];
                go.AddComponent<AnimatedSprite>().Play(sr, frames, delays, loop);
                return true;
            }

            if (kind == SMSModForge.Shared.MediaKinds.Video)
            {
                string onDisk = ctx.Pack == null ? null : ctx.Pack.ExtractToTemp(rel);
                if (string.IsNullOrEmpty(onDisk)) return false;

                float volume = p["volume"] == null ? 1f : (float)p["volume"];
                return AnimatedSprite.PlayVideo(
                    go, sr, onDisk, loop, volume,
                    (int)FittedSprite.ScenePixels, (int)FittedSprite.ScenePixels,
                    ctx.Log) != null;
            }

            return false;
        }

        /// <summary>Tear off every animation playing on <paramref name="go"/> - a
        /// GIF's frames, a video and its player - so what is put there next is
        /// what shows.</summary>
        private static void StopAnimations(GameObject go)
        {
            foreach (var running in go.GetComponents<AnimatedSprite>())
                UnityEngine.Object.Destroy(running);

            // The driver first: it owns the player and tears it down cleanly,
            // and destroying the player out from under it would leave a
            // component copying from a texture that no longer exists.
            foreach (var running in go.GetComponents<VideoSprite>())
                UnityEngine.Object.Destroy(running);
            foreach (var running in go.GetComponents<UnityEngine.Video.VideoPlayer>())
            {
                running.Stop();
                UnityEngine.Object.Destroy(running);
            }
        }

        private static GameObject ResolveByKind(JObject p, PackContext ctx)
        {
            // Same $varName support as the Set-Active path above.
            string target = Deref((string)p["target"] ?? (string)p["path"] ?? "", ctx);
            if (string.IsNullOrEmpty(target)) return null;

            string kind = (string)p["kind"] ?? "";
            if (IsOverlayKind(kind))
            {
                string overlayLevel = Deref((string)p["overlayLevel"] ?? "", ctx);
                if (!string.IsNullOrEmpty(overlayLevel))
                {
                    var level5 = GameObject.Find("5_Levels")?.transform;
                    var levelGo = Plugin.ResolveLevelTarget(overlayLevel, ctx.PackId, level5);
                    if (levelGo != null)
                        return TransformExtensions.FindDescendantIncludingInactive(levelGo.transform, target);
                }
                return TransformExtensions.ResolveGameObject(target);
            }
            switch (kind)
            {
                case "Places":
                {
                    var level5 = GameObject.Find("5_Levels")?.transform;
                    var levelGo = Plugin.ResolveLevelTarget(target, ctx.PackId, level5)
                                  ?? TransformExtensions.ResolveGameObject(target);
                    if (levelGo == null) return null;
                    // A level is drawn in two layers: Base on the level's own
                    // GameObject, Secondary on a child behind it. 'layer' picks
                    // which; absent means Base, so every manifest written before
                    // this stays on the layer it had.
                    string layer = Deref((string)p["layer"] ?? "", ctx);
                    return string.Equals(layer, "Secondary", System.StringComparison.OrdinalIgnoreCase)
                        ? ResolveSecondaryLayer(levelGo, ctx)
                        : levelGo;
                }
                case "Bust":
                {
                    var bustManager = GameObject.Find("2_Bust_Manager")?.transform;
                    return bustManager?.FindChildIgnoreCase(target)?.gameObject
                           ?? TransformExtensions.ResolveGameObject(target);
                }
                case "UI":
                    return ResolveUiTarget(target);
                case "Scene":
                    return ResolveSceneGo(target, ctx);
                case SMSModForge.Shared.ObjectMoves.CharacterKind:
                    // Whichever outfit the character is on the screen in.
                    return ctx.Actors?.GetCurrentBustGo(target);
                default:
                    return ResolveActionTarget(target, ctx);
            }
        }

        /// <summary>
        /// A screen the pack built, by the id the pack gave it - not by object
        /// name, since the built object is called <c>Pack_&lt;id&gt;</c> and an
        /// author should not have to know that.
        /// <para/>
        /// A slash addresses one object inside a screen
        /// (<c>settings/Panel/Close</c>), so a button on one screen can switch a
        /// single object of another.
        /// </summary>
        private static GameObject ResolveUiTarget(string target)
        {
            if (string.IsNullOrEmpty(target)) return null;

            var ui = UiRegistry.Find(target);
            if (ui != null) return ui;

            int slash = target.IndexOf('/');
            if (slash > 0)
            {
                var owner = UiRegistry.Find(target.Substring(0, slash));
                if (owner != null)
                    return TransformExtensions.FindDescendantIncludingInactive(
                        owner.transform, target.Substring(slash + 1));
            }
            return null;
        }

        /// <summary>
        /// What to call the thing that was not found, so the log says which kind
        /// of lookup missed. "'giftshop' not found" sends an author hunting for a
        /// GameObject; "no screen with id 'giftshop'" says where to look.
        /// </summary>
        private static string DescribeMissing(string kind, string target, JObject p)
        {
            if (string.Equals(kind, "UI", System.StringComparison.OrdinalIgnoreCase))
                return "no screen with id '" + target + "'";

            if (string.Equals(kind, "Places", System.StringComparison.OrdinalIgnoreCase))
                return "level '" + target + "'";

            if (IsOverlayKind(kind))
            {
                string level = (string)p["overlayLevel"];
                if (!string.IsNullOrEmpty(level))
                    return (kind == "NPCs" ? "NPC '" : "overlay '") + target + "' under level '" + level + "'";
            }

            return "'" + target + "'";
        }

        /// <summary>
        /// The level's second sprite layer — child index 1, which is where the
        /// level prototype puts it and the same slot <c>PlaceFactory</c> writes
        /// when it dresses a pack place (it renames that child
        /// <c>&lt;Key&gt;_Secondary</c> purely so it can also be addressed by
        /// name). Falls back to the level itself, with a warning, when the level
        /// has no such child — better to repaint the base layer than to do
        /// nothing silently.
        /// </summary>
        private static GameObject ResolveSecondaryLayer(GameObject levelGo, PackContext ctx)
        {
            var t = levelGo.transform;
            if (t.childCount > 1)
            {
                var second = t.GetChild(1);
                if (second.GetComponent<SpriteRenderer>() != null) return second.gameObject;
            }
            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] Level '" + levelGo.name +
                                "' has no second sprite layer — using its base layer instead.");
            return levelGo;
        }

        /// <summary>
        /// Emit a GC2 signal by name via reflection. Avoids a compile-time
        /// reference to <c>GameCreator.Runtime.Signals</c> et al — the
        /// plugin already pulls in GC2 Dialogue but the signal API is in
        /// a separate namespace and the call is rare.
        /// </summary>
        /// <summary>
        /// Activate or deactivate a pack scene by key, looked up in the per-pack
        /// scene registry. Activation also emits the scene's authored activation
        /// signal (its sound override) atomically; deactivation is silent.
        /// Shared by the unified <c>SetGameObjectActive { kind: Scene }</c> action
        /// and the legacy <c>ActivateScene</c> alias.
        /// </summary>
        /// <summary>
        /// Switch a scene on or off, or <paramref name="flip"/> it to the
        /// opposite of whatever it is now.
        /// <para/>
        /// The activation sound follows the state the scene ENDS in, so a flip
        /// that turns it on plays it and a flip that turns it off does not — the
        /// same rule the fixed states already followed.
        /// </summary>
        private static void ToggleScene(string sceneKey, bool active, PackContext ctx,
                                        bool flip = false)
        {
            if (ctx.Scenes != null && ctx.Scenes.TryGet(sceneKey, out var entry))
            {
                if (flip)
                    active = entry.SceneGo != null && !entry.SceneGo.activeSelf;
                if (entry.SceneGo != null) entry.SceneGo.SetActive(active);
                // Only emit the activation sound when turning the scene ON.
                if (active && !string.IsNullOrEmpty(entry.ActivationSignal))
                    EmitGc2Signal(entry.ActivationSignal, ctx);
                else if (active && entry.Show != null)
                    SceneShowing.Play(entry.Show, ctx, "Scene '" + sceneKey + "'");

                // ...and the same rule for a scene the pack marks as a photo:
                // showing it is taking it, hiding it is not un-taking it.
                if (active && entry.StarmakerPhoto)
                    StarmakerPhotos.Taken(sceneKey, ctx, ctx.Log);
                return;
            }

            // One of the game's own scenes, by where it sits (1.9.0). Switched on
            // or off and nothing else: its own trigger, which runs as it comes on,
            // plays its sound and - for one of the game's photos - takes the
            // photo, exactly as when the game shows it. Changes a pack made to it
            // are on the object already.
            var game = GameScene(sceneKey);
            if (game != null)
            {
                if (flip) active = !game.activeSelf;
                game.SetActive(active);
                if (active) ctx.Scenes?.ShowedGameScene(game);
                return;
            }
            ctx.Log?.LogWarning("[SMSModForge.PackPlugin] Scene '" + sceneKey +
                                "' not found in pack " + ctx.PackId + " or among the game's scenes");
        }

        private static void EmitGc2Signal(string signalName, PackContext ctx)
        {
            if (string.IsNullOrEmpty(signalName)) return;
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                var signalsType = asm.GetType("GameCreator.Runtime.Common.Signals");
                if (signalsType == null) continue;
                var argsType = asm.GetType("GameCreator.Runtime.Common.SignalArgs");
                if (argsType == null) continue;

                // SignalArgs has multiple ctors; we use the (PropertyName, GameObject) one.
                var pnType = typeof(UnityEngine.PropertyName);
                var argsCtor = argsType.GetConstructor(new[] { pnType, typeof(GameObject) });
                if (argsCtor == null) continue;
                var emit = signalsType.GetMethod("Emit", new[] { argsType });
                if (emit == null) continue;
                try
                {
                    var propertyName = new UnityEngine.PropertyName(signalName);
                    var args = argsCtor.Invoke(new object[] { propertyName, null });
                    emit.Invoke(null, new object[] { args });
                }
                catch (System.Exception ex)
                {
                    ctx.Log?.LogWarning("[SMSModForge.PackPlugin] EmitSignal '" + signalName + "' failed: " + ex.Message);
                }
                return;
            }
        }
    }

    /// <summary>
    /// Bundle of per-pack runtime state shared between conditions,
    /// actions, the dialogue builder, and the dispatcher. Created once
    /// per pack at load time and reused for the lifetime of the
    /// CoreGameScene.
    /// </summary>
    public sealed class PackContext
    {
        public string PackId;
        /// <summary>The pack archive, so actions can read authored art at
        /// runtime (SetSprite). Assigned when the runtime is built.</summary>
        public PackManifest Pack;
        public PackVariableStore Vars;
        public ActorRegistry Actors;
        public RuntimeActorFactory ActorFactory;
        public SceneRegistry Scenes;
        public WallpaperRegistry Wallpapers;
        public SfxRegistry Sfx;
        public UpdateRulesRegistry UpdateRules;
        /// <summary>The pack's effects (the FX tab, 1.10.0).</summary>
        internal EffectsRegistry Effects;

        /// <summary>The pack's sets of actions, by key (2.0.0).</summary>
        internal Dictionary<string, JArray> ActionSets
            => _actionSets ?? (_actionSets = SMSModForge.Shared.ActionSets.Read(Pack == null ? null : Pack.Root));
        private Dictionary<string, JArray> _actionSets;

        /// <summary>GameObjects whose active state is driven by authored
        /// <c>activeConditions</c>. Populated by <see cref="PlaceFactory"/>.</summary>
        public GameObjectGateRegistry Gates;
        /// <summary>Index of the pack's DailyChance conditions — report-only,
        /// so the day-change hook can log the day's outcomes.</summary>
        public DailyChanceRegistry DailyChances;
        /// <summary>This pack's quests that start, complete and act on their
        /// own conditions. Built with the rest of the runtime.</summary>
        internal QuestTicker Quests;

        /// <summary>The kinds of the game's own content this pack changes in
        /// ways that can break a save already under way (SaveLoadChecks).</summary>
        internal List<string> GameChanges = new List<string>();

        /// <summary>What those kinds come to for this pack, where its manifest
        /// says something more exact (SaveLoadChecks.WordsOf).</summary>
        internal Dictionary<string, List<string>> ChangeWords = new Dictionary<string, List<string>>();

        /// <summary>The game's quests this pack adds tasks to or takes tasks
        /// out of, with the keys of the tasks it adds
        /// (SaveLoadChecks.QuestsWithChangedTasks).</summary>
        internal List<KeyValuePair<string, List<string>>> ChangedQuests = new List<KeyValuePair<string, List<string>>>();
        public ManualLogSource Log;
        public MonoBehaviour Plugin;

    }
}
