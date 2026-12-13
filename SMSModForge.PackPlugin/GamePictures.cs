using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// What one of the game's drawn objects had before a pack gave it another picture (2.0.0): a second pack's picture is
    /// fitted to the game's, not to the first pack's, and its reflections are known by the game's pictures.
    /// </summary>
    internal sealed class GamePictureWas : MonoBehaviour
    {
        public Sprite Sprite;

        /// <summary>Given a picture itself: a reflection with one of its own keeps it, whoever it reflects.</summary>
        public bool Given;

#if DEBUG
        /// <summary>The game's material, for the in-game suite to show the object as the game has it.</summary>
        public Material Material;
#endif
    }

    /// <summary>
    /// A picture, a mask and a blink given to one of the game's own objects - its people in its rooms, first of all
    /// (2.0.0, Arco's visual round 2: "also change everything about the vanilla game"). They are the same fields an object
    /// of the pack's has, on one that is bound; until now a bound object's were neither written nor read.
    /// <list type="bullet">
    ///   <item>The picture stands where the game's stood (<see cref="PictureFit"/>), in the game's own material and tint,
    ///   and the person's reflections show it too.</item>
    ///   <item>The mask replaces the game's material (an outline, at most) with the level's or the characters' moving
    ///   one. The game's own picture is copied out of its file first: the mask was painted over that part of it alone, and
    ///   the moving picture must not be cut by the game's close outline (<see cref="FittedSprite.MovingMesh"/>).</item>
    ///   <item>The blink is laid over it as an NPC's is.</item>
    /// </list>
    /// </summary>
    internal static class GamePictures
    {
        private const string BlinkName = "Blink";

        public static void Apply(GameObject go, JObject ov, PackManifest pack, NpcFactory.Context npcCtx, ManualLogSource logger, string where)
        {
            string picture = (string)ov["sprite"], mask = (string)ov["mask"], kind = (string)ov["maskKind"];
            var blink = ov["blink"] as JObject;
            string eyes = (string)blink?["sprite"];
            if (string.IsNullOrEmpty(picture) && string.IsNullOrEmpty(mask) && string.IsNullOrEmpty(eyes)) return;

            var sr = go.GetComponent<SpriteRenderer>();
            if (sr == null || sr.sprite == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] " + where + " has a picture, a mask or a blink in the pack, but is not a picture in the game.");
                return;
            }
            var games = Games(sr);

            if (Has(pack, picture, where, logger))
            {
                var art = Picture(pack, picture);
                foreach (var reflection in Reflections(sr))
                {
                    var itsOwn = Games(reflection);
                    if (!reflection.GetComponent<GamePictureWas>().Given)
                        reflection.sprite = Laid(art, PictureFit.Reflected(Cut(games), Cut(itsOwn), art.width, art.height));
                }
                sr.sprite = Laid(art, PictureFit.Of(Cut(games), art.width, art.height));
                sr.GetComponent<GamePictureWas>().Given = true;
            }

            if (string.IsNullOrEmpty(kind)) kind = "level";
            if ((kind == "level" || kind == "jiggle") && Has(pack, mask, where, logger))
            {
                if (ReferenceEquals(sr.sprite, games)) sr.sprite = OwnCopy(games) ?? games;
                if (PlaceFactory.MoveByMask(sr, kind, mask, ov["jiggle"] as JObject, pack, npcCtx)) KeepTint(sr);
            }

            if (Has(pack, eyes, where, logger)) Blink(sr, games, Picture(pack, eyes), blink);
        }

        private static bool Has(PackManifest pack, string rel, string where, ManualLogSource logger)
        {
            if (string.IsNullOrEmpty(rel)) return false;
            if (pack.Has(rel)) return true;
            logger.LogWarning("[SMSModForge.PackPlugin] " + where + ": '" + rel + "' is not in the pack - left as the game has it.");
            return false;
        }

        /// <summary>The game's own picture of a renderer, whatever a pack has put there since.</summary>
        private static Sprite Games(SpriteRenderer sr)
        {
            var was = sr.GetComponent<GamePictureWas>();
            if (was == null)
            {
                was = sr.gameObject.AddComponent<GamePictureWas>();
                was.Sprite = sr.sprite;
#if DEBUG
                was.Material = sr.sharedMaterial;
#endif
            }
            return was.Sprite;
        }

        private static Texture2D Picture(PackManifest pack, string rel)
            => LoadedArt.Texture(pack, rel, "games-picture", () =>
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                byte[] bytes = pack.ReadBytes(rel);
                if (bytes != null) tex.LoadImage(bytes);
                tex.filterMode = FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Clamp;   // a moving picture must not come back in at the opposite edge
                return tex;
            });

        /// <summary>Where a picture lies in the file the game cut it from.</summary>
        private static PictureCut Cut(Sprite s)
        {
            var rect = s.rect;
            // In an atlas the rect is the picture's before it was packed.
            var file = s.packed ? rect.size : new Vector2(s.texture.width, s.texture.height);
            var drawn = s.packed ? new Rect(s.textureRectOffset, s.textureRect.size) : s.textureRect;
            var pivot = s.packed ? s.pivot : rect.position + s.pivot;
            return new PictureCut { FileW = file.x, FileH = file.y, X = drawn.x, Y = drawn.y, W = drawn.width, H = drawn.height,
                                    PivotX = pivot.x, PivotY = pivot.y, Ppu = s.pixelsPerUnit };
        }

        private static Sprite Laid(Texture2D art, PictureFit fit)
            => Sprite.Create(art, new Rect(0f, 0f, art.width, art.height), new Vector2(fit.PivotX, fit.PivotY), fit.Ppu, 0, FittedSprite.MovingMesh(art));

        /// <summary>The part of its file the game draws, as a picture of its own: whole pixels, where the game's are.</summary>
        private static Sprite OwnCopy(Sprite games)
        {
            if (games == null || games.texture == null) return null;
            var from = games.textureRect;
            int x = Mathf.FloorToInt(from.x + 0.01f), y = Mathf.FloorToInt(from.y + 0.01f);
            int w = Mathf.Min(games.texture.width, Mathf.CeilToInt(from.xMax - 0.01f)) - x;
            int h = Mathf.Min(games.texture.height, Mathf.CeilToInt(from.yMax - 0.01f)) - y;
            if (w <= 0 || h <= 0) return null;
            // The game's pictures cannot be read: drawn onto a surface that can, with their own pixels.
            var filter = games.texture.filterMode;
            var whole = RenderTexture.GetTemporary(games.texture.width, games.texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            Texture2D own;
            try
            {
                Graphics.Blit(games.texture, whole);
                RenderTexture.active = whole;
                own = new Texture2D(w, h, TextureFormat.RGBA32, false);
                own.ReadPixels(new Rect(x, y, w, h), 0, 0);
                own.Apply();
            }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(whole);
            }
            own.filterMode = filter;
            own.wrapMode = TextureWrapMode.Clamp;
            var inFile = games.packed ? games.pivot - games.textureRectOffset : games.rect.position + games.pivot - new Vector2(x, y);
            return Sprite.Create(own, new Rect(0f, 0f, w, h), new Vector2(inFile.x / w, inFile.y / h), games.pixelsPerUnit, 0, SpriteMeshType.FullRect);
        }

        /// <summary>
        /// The reflections of one of the game's people: what hangs under it upside down, and the ones beside it in the
        /// game's reflection material that show the same picture. The Mall has both, and where the game was given new
        /// people since, both still show the old one - so a person's are known by the picture under them too.
        /// </summary>
        private static List<SpriteRenderer> Reflections(SpriteRenderer person)
        {
            var found = new List<SpriteRenderer>();
            var pictures = new HashSet<string>(StringComparer.Ordinal) { Games(person).name };
            foreach (var under in Mirrored(person.transform))
            {
                found.Add(under);
                pictures.Add(Games(under).name);
            }
            var parent = person.transform.parent;
            if (parent == null) return found;
            foreach (Transform beside in parent)
            {
                var sr = beside.GetComponent<SpriteRenderer>();
                if (sr == null || sr == person || sr.sprite == null || sr.sharedMaterial == null) continue;
                if (sr.sharedMaterial.name.IndexOf("Reflection", StringComparison.OrdinalIgnoreCase) < 0 || !pictures.Contains(Games(sr).name)) continue;
                found.Add(sr);
                found.AddRange(Mirrored(beside));
            }
            return found;
        }

        private static IEnumerable<SpriteRenderer> Mirrored(Transform of)
        {
            foreach (Transform child in of)
            {
                var sr = child.localScale.y < 0f ? child.GetComponent<SpriteRenderer>() : null;
                if (sr != null && sr.sprite != null) yield return sr;
            }
        }

        /// <summary>The game tints its people to their room, and the moving materials read that from the material.</summary>
        private static void KeepTint(SpriteRenderer sr)
        {
            var m = sr.sharedMaterial;
            if (m == null || !m.HasProperty("_RendererColor")) return;
            m.SetColor("_RendererColor", sr.color);
            if (sr.GetComponent<RendererColorSync>() == null) sr.gameObject.AddComponent<RendererColorSync>();
        }

        private static void Blink(SpriteRenderer sr, Sprite games, Texture2D eyes, JObject def)
        {
            // Another pack's: the last one loaded has it.
            foreach (Transform child in sr.transform)
                if (child.name == BlinkName && child.GetComponent<BlinkingSprite>() != null) { UnityEngine.Object.DestroyImmediate(child.gameObject); break; }

            var go = new GameObject(BlinkName);
            go.transform.SetParent(sr.transform, false);
            go.layer = sr.gameObject.layer;
            var lid = go.AddComponent<SpriteRenderer>();
            lid.sprite = Laid(eyes, PictureFit.Of(Cut(games), eyes.width, eyes.height));
            lid.color = sr.color;
            lid.flipX = sr.flipX;
            lid.flipY = sr.flipY;
            lid.sortingLayerID = sr.sortingLayerID;
            lid.sortingOrder = sr.sortingOrder + 1;
            if (sr.sharedMaterial != null)
            {
                // Its own, as an NPC's (NpcFactory.BuildBlink): the blink's alpha must not reach the person. Without the
                // outline the game draws round some: eyelids alone would get one.
                var m = new Material(sr.sharedMaterial);
                m.DisableKeyword("OUTBASE_ON");
                lid.sharedMaterial = m;
                KeepTint(lid);
            }
            lid.gameObject.AddComponent<BlinkingSprite>().ConfigureBlink((float?)def["minWait"] ?? 2f, (float?)def["maxWait"] ?? 5f, (float?)def["hold"] ?? 0.2f, 0f, sr.color.a);
        }
    }
}
