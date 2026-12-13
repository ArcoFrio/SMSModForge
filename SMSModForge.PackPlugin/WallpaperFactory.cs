using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.IO;
using SMSModForge.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Builds pack-authored desktop wallpapers for the in-game PC.
    /// Mirrors the host mod's <c>Wallpaper.CreateWallpaper</c>: clone the
    /// vanilla base wallpaper (under <c>Desktop/Wallpaper/Wallpaper (0)</c>)
    /// and its selector button (under
    /// <c>Wallpaperselection/UI_Core/List/WallpaperButton (0)</c>), swap
    /// both sprites to the pack-supplied PNG, and gate the button's
    /// visibility on the authored unlock condition (typically an
    /// <c>Event_Seen*</c> flag).
    /// <para/>
    /// Each built button registers a per-frame visibility check via
    /// <see cref="WallpaperRegistry"/>, which the plugin's Update loop
    /// re-evaluates so the button appears the moment the unlock
    /// condition flips true.
    /// </summary>
    public static class WallpaperFactory
    {
        /// <summary>
        /// Build every wallpaper declared on <paramref name="pack"/> into
        /// its context's registry. Missing files / unresolved frame
        /// references are logged as warnings — the wallpaper is skipped,
        /// the rest of the pack still loads.
        /// </summary>
        public static void BuildAll(PackManifest pack, PackContext ctx, ManualLogSource logger)
        {
            var wallpapers = pack.Root["wallpapers"] as JArray;
            if (wallpapers == null || wallpapers.Count == 0) return;

            var mainCanvas = GameObject.Find("9_MainCanvas")?.transform;
            // FindPathIncludingInactive walks each segment as a direct
            // child lookup with includeInactive semantics — both the
            // wallpaper carousel and the selector panel are typically
            // inactive at scene load, so the chained Transform.Find
            // form depends on whether the intermediate parents happen
            // to be active. Using the explicit walker is robust either
            // way.
            var baseWallpaper = mainCanvas
                ?.FindPathIncludingInactive("Desktop/Wallpaper/Wallpaper (0)")?.gameObject;
            var baseButton = mainCanvas
                ?.FindPathIncludingInactive("Wallpaperselection/UI_Core/List/WallpaperButton (0)")?.gameObject;
            if (baseWallpaper == null || baseButton == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Wallpapers: vanilla " +
                    "base wallpaper or selector button missing — skipping wallpaper " +
                    "build for pack " + pack.PackId);
                return;
            }

            // The vanilla "UI_Select" click sound is on Core.otherBundle in
            // the host mod; we don't have a handle to that bundle, but the
            // base button already has an AudioSource we can clone — its
            // clip survives the Instantiate.
            int built = 0;
            foreach (var w in wallpapers)
            {
                try
                {
                    string changes = (string)((JObject)w)["changes"];
                    if (!string.IsNullOrEmpty(changes)
                            ? ChangeOne((JObject)w, changes, pack, ctx, baseWallpaper.transform.parent, baseButton.transform.parent, logger)
                            : BuildOne((JObject)w, pack, ctx,
                                 baseWallpaper, baseButton, logger))
                        built++;
                }
                catch (System.Exception ex)
                {
                    logger.LogError("[SMSModForge.PackPlugin] Wallpaper build failed for " +
                        (string)((JObject)w)["key"] + " in " + pack.PackId + ": " + ex.Message);
                }
            }
            if (built > 0)
                logger.LogInfo("[SMSModForge.PackPlugin] Pack '" + pack.PackId +
                               "' built " + built + " wallpaper(s).");
        }

        /// <summary>
        /// One of the game's own wallpapers as the pack changes it (2.0.0): its picture, on the desktop and on its button,
        /// and when it is offered. Its object keeps its name and its place, which is the number the game saves.
        /// <para/>
        /// The game's list switches every button on as it opens, and a locked one's own trigger switches it off again at
        /// once. So a change only ever switches a button off (<see cref="WallpaperRegistry.Tick"/>): switched on from here,
        /// a locked one would go on and off every frame. Lifting the lock is switching that trigger off.
        /// </summary>
        private static bool ChangeOne(JObject w, string changes, PackManifest pack, PackContext ctx,
            Transform wallpapers, Transform buttons, ManualLogSource logger)
        {
            string key = (string)w["key"] ?? "";
            var display = wallpapers.Find(changes);
            var button = changes.StartsWith("Wallpaper (", System.StringComparison.Ordinal)
                ? buttons.Find("WallpaperButton (" + changes.Substring("Wallpaper (".Length)) : null;
            if (display == null || button == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Wallpaper '" + key + "' in " + pack.PackId + " changes the game's '" + changes
                                  + "', which the game has not got - skipping.");
                return false;
            }

            string rel = (string)w["spritePath"];
            var small = button.GetComponent<Image>();
            if (!string.IsNullOrEmpty(rel) && MediaKinds.KindOf(rel) == MediaKinds.Video && pack.Has(rel)) VideoStill.Put(small, pack, rel);
            else if (!string.IsNullOrEmpty(rel))
            {
                var sprite = pack.Has(rel) ? LoadSpriteFromPack(pack, rel) : null;
                if (sprite == null)
                    logger.LogWarning("[SMSModForge.PackPlugin] Wallpaper '" + key + "' in " + pack.PackId + ": its image '" + rel
                                      + "' could not be read from the pack - the game's is kept.");
                else
                {
                    var shown = display.GetComponent<Image>();
                    if (shown != null) shown.sprite = sprite;
                    if (small != null) small.sprite = sprite;
                }
            }

            if (w["ignoreLock"] != null && (bool)w["ignoreLock"])
                foreach (var c in button.GetComponents<MonoBehaviour>())
                    if (c != null && c.GetType().Name == "Trigger") c.enabled = false;
            WallpaperShow.Put(display.gameObject, w, pack, ctx);
            Sounds(button.GetComponent<Button>(), w, ctx);

            ctx.Wallpapers.Register(new WallpaperRegistry.Entry
            {
                Key = key,
                PackId = pack.PackId,
                Button = button.gameObject,
                Display = display.gameObject,
                UnlockConditions = w["unlockConditions"] as JArray,
                Vars = ctx.Vars,
                ChangesGame = true,
                Hidden = w["hidden"] != null && (bool)w["hidden"],
            });
            return true;
        }

        /// <summary>The sound a wallpaper is picked with, on its button: the game's own buttons are of the interface's kind too.</summary>
        private static void Sounds(Button button, JObject w, PackContext ctx)
        {
            string sound = (string)w["sound"];
            if (button == null || string.IsNullOrEmpty(sound)) return;
            button.onClick.AddListener(() => ActionRuntime.PlaySound(sound, null, 0f, ctx, "Wallpaper '" + (string)w["key"] + "'"));
        }

        private static bool BuildOne(JObject w, PackManifest pack, PackContext ctx,
            GameObject baseWallpaper, GameObject baseButton,
            ManualLogSource logger)
        {
            string key = (string)w["key"];
            if (string.IsNullOrEmpty(key))
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Wallpaper in " + pack.PackId +
                                  " has no key — skipping.");
                return false;
            }

            // Sprite path is archive-relative - packs must ship every wallpaper
            // image they declare. A full path on the author's machine is found
            // by its ending (PackArchive.Resolve), and the External path is
            // tried the same way when the sprite path finds nothing: authors
            // filled in either, and both were skipped outright, so the
            // wallpaper's button never appeared (author's report, 2026-09-27).
            string rel = (string)w["spritePath"];
            if (string.IsNullOrEmpty(rel) || !pack.Has(rel))
            {
                string external = (string)w["externalSpritePath"];
                if (!string.IsNullOrEmpty(external) && pack.Has(external)) rel = external;
            }
            if (string.IsNullOrEmpty(rel) || !pack.Has(rel))
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Wallpaper '" + key + "' in " +
                                  pack.PackId + ": its image '" + rel + "' is not in the pack, so the "
                                  + "wallpaper and its button are skipped. The image has to be inside the "
                                  + "pack's folder when it is exported.");
                return false;
            }

            bool video = MediaKinds.KindOf(rel) == MediaKinds.Video;
            var sprite = video ? null : LoadSpriteFromPack(pack, rel);
            if (sprite == null && !video)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Wallpaper '" + key + "' in " +
                                  pack.PackId + " sprite load failed — skipping.");
                return false;
            }

            // Clone the wallpaper display GO and apply the sprite.
            var wallpaperGo = Object.Instantiate(baseWallpaper, baseWallpaper.transform.parent);
            wallpaperGo.name = "pack:" + pack.PackId + "." + key;
            int wallpaperIndex = wallpaperGo.transform.GetSiblingIndex();
            var img = wallpaperGo.GetComponent<Image>();
            // The game's first, which it is made from, may be one a pack has changed: what that one does is not this one's.
            foreach (var others in wallpaperGo.GetComponents<WallpaperShow>()) Object.DestroyImmediate(others);
            for (int i = wallpaperGo.transform.childCount - 1; i >= 0; i--)
                if (wallpaperGo.transform.GetChild(i).name.StartsWith("ModForge ", System.StringComparison.Ordinal)) Object.DestroyImmediate(wallpaperGo.transform.GetChild(i).gameObject);
            if (img != null)
            {
                img.enabled = true;
                img.sprite = sprite;
                if (video) img.color = Color.black;   // until its first picture is there
            }
            wallpaperGo.SetActive(false);
            WallpaperShow.Put(wallpaperGo, w, pack, ctx);

            // Clone the selector button and apply the same sprite.
            var buttonGo = Object.Instantiate(baseButton, baseButton.transform.parent);
            buttonGo.name = "WallpaperButton (pack:" + pack.PackId + "." + key + ")";
            var btnImg = buttonGo.GetComponent<Image>();
            if (btnImg != null) btnImg.sprite = sprite;
            if (video) VideoStill.Put(btnImg, pack, rel);

            // Strip the vanilla ButtonInstructions (it carries an undesired
            // GC2 binding); replace with a plain UnityUI.Button so the
            // click handler is straightforward.
            foreach (var bi in buttonGo.GetComponents<Component>())
            {
                if (bi != null && bi.GetType().Name == "ButtonInstructions")
                    Object.DestroyImmediate(bi);
            }
            var button = buttonGo.GetComponent<Button>();
            if (button == null) button = buttonGo.AddComponent<Button>();

            // Mirror the host mod's button styling: transparent normal,
            // white highlight, grey pressed.
            if (buttonGo.transform.childCount > 0)
            {
                var childImg = buttonGo.transform.GetChild(0).GetComponent<Image>();
                if (childImg != null)
                {
                    button.targetGraphic = childImg;
                    var colors = button.colors;
                    colors.normalColor = new Color(1, 1, 1, 0);
                    colors.highlightedColor = Color.white;
                    colors.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1);
                    colors.selectedColor = Color.white;
                    button.colors = colors;
                    button.transition = Selectable.Transition.ColorTint;
                }
            }

            // Click → set the GC2 Wallpaper variable (vanilla index-based
            // switch) and activate just this wallpaper child.
            int capturedIdx = wallpaperIndex;
            Transform wallpaperParent = wallpaperGo.transform.parent;
            button.onClick.AddListener(() =>
            {
                // Vanilla wallpaper switching reads a GC2 numeric var
                // named "Wallpaper" — same hook the host mod uses.
                GameVariableBridge.SetDouble("Wallpaper", (double)capturedIdx);
                for (int i = 0; i < wallpaperParent.childCount; i++)
                    wallpaperParent.GetChild(i).gameObject.SetActive(i == capturedIdx);

                var audio = buttonGo.GetComponent<AudioSource>();
                if (audio != null && audio.clip != null)
                    audio.PlayOneShot(audio.clip, 0.5f);
            });
            Sounds(button, w, ctx);
            buttonGo.SetActive(false);

            // Register so the per-frame visibility check can flip it on
            // when its unlock conditions are satisfied. New packs author the
            // "unlockConditions" array; the legacy single "unlockCondition"
            // object is wrapped into a one-element array so old exports keep
            // gating identically.
            var unlocks = w["unlockConditions"] as JArray;
            if (unlocks == null && w["unlockCondition"] is JObject legacy)
                unlocks = new JArray(legacy);
            ctx.Wallpapers.Register(new WallpaperRegistry.Entry
            {
                Key = key,
                PackId = pack.PackId,
                Button = buttonGo,
                Display = wallpaperGo,
                UnlockConditions = unlocks,
                Vars = ctx.Vars,
            });
            return true;
        }

        /// <summary>
        /// Load a PNG out of the pack archive into a 1920×1080 sprite —
        /// vanilla wallpaper dimensions.
        /// </summary>
        internal static Sprite LoadSpriteFromPack(PackManifest pack, string rel)
        {
            try
            {
                // A GIF's first picture, of those the editor wrote beside it.
                if (MediaKinds.KindOf(rel) == MediaKinds.Gif) rel = MediaKinds.FramesFolderFor(rel) + "/" + MediaKinds.FrameName(0);
                var bytes = pack.ReadBytes(rel);
                if (bytes == null) return null;
                var tex = new Texture2D(1920, 1080);
                tex.wrapMode = TextureWrapMode.Clamp;   // an edge never takes in the opposite one
                ImageConversion.LoadImage(tex, bytes);
                return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height),
                                     new Vector2(0.5f, 0.5f));
            }
            catch
            {
                return null;
            }
        }
    }
}
