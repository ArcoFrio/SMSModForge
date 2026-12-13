using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// The World Map's look where a pack changes it (2.0.0, the editor's Map tab, "The map"): its picture, how long
    /// the picture fades in over, and the radius and shape of the districts' rings of buttons. The buttons' own look
    /// is the UI runtime's, which extends the map's canvas as it does any of the game's screens.
    /// <para/>
    /// The game's map (CoreGameScene, 1.8E): <c>World_Map/Canvas/Core/Map_Big</c> holds the picture as twelve
    /// SpriteRenderer parts, each with <c>FadeInAlpha</c> (a one-second fade from nothing when shown, its length in a
    /// private field); <c>Radial_Buttons/&lt;district&gt;</c> each carry <c>ArrangeInCircle</c> (public radius,
    /// 100 on every district, and flattenVertically). Both are read and set by name, so nothing here is compiled
    /// against the game's own types.
    /// <para/>
    /// Applied once as the packs load, onto a scene that is made anew on every load: nothing to put back. With two
    /// packs setting the same value, the last one loaded wins.
    /// </summary>
    public static class MapLookRuntime
    {
        /// <summary>The name the pack's picture is given under Map_Big, for the in-game checks to find.</summary>
        public const string PictureName = "SMSModForge_MapPicture";

        public static void ApplyAll(IList<PackManifest> manifests, ManualLogSource logger)
        {
            PackManifest picturePack = null;
            string picture = null;
            float? fade = null, radius = null;
            bool? flat = null;
            // A part of the map (by its name under Map_Big) -> the pack and its picture for it; the last pack wins.
            var partPictures = new Dictionary<string, KeyValuePair<PackManifest, string>>();
            foreach (var m in manifests)
            {
                var look = m.Root["mapLook"] as JObject;
                if (look == null) continue;
                string pic = (string)look["picture"];
                if (!string.IsNullOrEmpty(pic))
                {
                    if (m.Has(pic)) { picture = pic; picturePack = m; }
                    else logger.LogWarning("[SMSModForge.PackPlugin] Map picture '" + pic + "' not found in pack " + m.PackId + " - the game's map is kept");
                }
                var parts = look["partPictures"] as JObject;
                if (parts != null)
                    foreach (var part in parts.Properties())
                    {
                        string rel = (string)part.Value;
                        if (string.IsNullOrEmpty(rel)) continue;
                        if (m.Has(rel)) partPictures[part.Name] = new KeyValuePair<PackManifest, string>(m, rel);
                        else logger.LogWarning("[SMSModForge.PackPlugin] Map picture '" + rel + "' for " + part.Name + " not found in pack " + m.PackId + " - the game's part is kept");
                    }
                if (look["fadeSeconds"] != null) fade = (float)look["fadeSeconds"];
                if (look["ringRadius"] != null) radius = (float)look["ringRadius"];
                if (look["ringFlat"] != null) flat = (bool)look["ringFlat"];
            }
            if (picture == null && fade == null && radius == null && flat == null && partPictures.Count == 0) return;

            var worldMap = FindRoot("World_Map");
            var core = worldMap != null ? worldMap.transform.Find("Canvas/Core") : null;
            if (core == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] World_Map/Canvas/Core not found - the map's look is left as the game's");
                return;
            }

            var mapBig = core.Find("Map_Big");
            if (mapBig == null)
                logger.LogWarning("[SMSModForge.PackPlugin] World_Map's Map_Big not found - its picture and fade are left as the game's");
            else
            {
                if (picture != null) ReplacePicture(mapBig, picturePack, picture, logger);
                // After the whole picture, which measured the game's parts as they were: the parts given pictures of
                // their own are drawn again, over it.
                if (partPictures.Count > 0) ReplaceParts(mapBig, partPictures, picture != null, logger);
                if (fade != null) SetFade(mapBig, fade.Value);
            }

            if (radius != null || flat != null)
            {
                var rings = core.Find("Radial_Buttons");
                if (rings == null) logger.LogWarning("[SMSModForge.PackPlugin] World_Map's Radial_Buttons not found - the rings are left as the game's");
                else SetRings(rings, radius, flat);
            }
            logger.LogInfo("[SMSModForge.PackPlugin] Map look:" + (picture != null ? " picture " + picture : "")
                           + (partPictures.Count > 0 ? " " + partPictures.Count + " district picture(s)" : "")
                           + (fade != null ? " fade " + fade.Value + " s" : "")
                           + (radius != null ? " ring radius " + radius.Value : "")
                           + (flat != null ? " oval rings " + flat.Value : ""));
        }

        /// <summary>The game's twelve parts hidden, and the pack's picture stretched over the space they covered
        /// together, drawn and faded as they are.</summary>
        private static void ReplacePicture(Transform mapBig, PackManifest pack, string rel, ManualLogSource logger)
        {
            var parts = new List<SpriteRenderer>();
            for (int i = 0; i < mapBig.childCount; i++)
            {
                var sr = mapBig.GetChild(i).GetComponent<SpriteRenderer>();
                if (sr != null && sr.sprite != null && mapBig.GetChild(i).name != PictureName) parts.Add(sr);
            }
            if (parts.Count == 0)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Map_Big has no picture parts - the map picture is not placed");
                return;
            }

            // Where the parts are, in Map_Big's own space - reached from the parts up to Map_Big, never through the
            // world: the map's Canvas has scale 0 while the map is closed (measured, 1.8E), which is when the packs
            // load, so a matrix through the world put every corner on one point and the picture was never placed.
            bool any = false;
            Vector2 min = Vector2.zero, max = Vector2.zero;
            float z = 0;
            foreach (var sr in parts)
            {
                var b = sr.sprite.bounds;
                var toMap = ToAncestor(sr.transform, mapBig);
                for (int c = 0; c < 4; c++)
                {
                    var corner = new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, 0);
                    Vector3 p = toMap.MultiplyPoint3x4(corner);
                    if (!any) { min = max = p; any = true; }
                    else { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
                }
                z += sr.transform.localPosition.z;
            }
            z /= parts.Count;
            var size = max - min;
            if (!(size.x > 0) || !(size.y > 0))
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Map_Big's picture parts cover no space (" + size + ") - the map picture is not placed");
                return;
            }

            var tex = BustFactory.LoadTextureFrom(pack, rel, false);
            if (tex == null || tex.width < 1 || tex.height < 1)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Map picture '" + rel + "' of pack " + pack.PackId + " could not be read - the game's map is kept");
                return;
            }
            float ppu = tex.width / size.x;
            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);
            sprite.name = rel;

            var first = parts[0];
            var go = new GameObject(PictureName);
            go.layer = first.gameObject.layer;
            go.transform.SetParent(mapBig, false);
            var centre = (min + max) / 2;
            go.transform.localPosition = new Vector3(centre.x, centre.y, z);
            go.transform.localRotation = Quaternion.identity;
            // Its height stretched to the parts' together: the width is the pixels-per-unit's.
            go.transform.localScale = new Vector3(1, size.y / (tex.height / ppu), 1);
            var mine = go.AddComponent<SpriteRenderer>();
            mine.sprite = sprite;
            mine.sharedMaterial = first.sharedMaterial;
            mine.sortingLayerID = first.sortingLayerID;
            mine.sortingOrder = first.sortingOrder;
            mine.color = first.color;

            // The same fade the parts have, by its own script, so the picture opens as the game's does.
            var fade = first.GetComponent("FadeInAlpha");
            if (fade != null) go.AddComponent(fade.GetType());

            foreach (var sr in parts) sr.enabled = false;
        }

        /// <summary>
        /// Each named part of the map in the pack's picture for it (the editor's Map tab, "Each district's picture"):
        /// a whole rectangle stretched over the space the game's art covered - drawn sliced with no border, which a
        /// sprite renderer stretches to the size it is given - with the part's own pivot, material, colour and fade,
        /// so it is shaded, hovered and opened as the district always was. Over the pack's whole picture when there
        /// is one (<paramref name="overPicture"/>): drawn again, one order above it.
        /// </summary>
        private static void ReplaceParts(Transform mapBig, Dictionary<string, KeyValuePair<PackManifest, string>> pictures, bool overPicture, ManualLogSource logger)
        {
            foreach (var entry in pictures)
            {
                var part = mapBig.Find(entry.Key);
                var sr = part != null ? part.GetComponent<SpriteRenderer>() : null;
                if (sr == null || sr.sprite == null)
                {
                    logger.LogWarning("[SMSModForge.PackPlugin] Map_Big has no picture part '" + entry.Key + "' - its picture is not placed");
                    continue;
                }
                var pack = entry.Value.Key;
                string rel = entry.Value.Value;
                var tex = BustFactory.LoadTextureFrom(pack, rel, false);
                if (tex == null || tex.width < 1 || tex.height < 1)
                {
                    logger.LogWarning("[SMSModForge.PackPlugin] Map picture '" + rel + "' of pack " + pack.PackId + " could not be read - the game's " + entry.Key + " is kept");
                    continue;
                }
                // The game's art's whole rectangle, as the editor's preview stretches it: its mesh is cut tight round
                // what it draws, so its bounds can be smaller.
                var old = sr.sprite;
                Vector2 size = new Vector2(old.rect.width, old.rect.height) / old.pixelsPerUnit;
                if (!(size.x > 0) || !(size.y > 0)) continue;
                var pivot = new Vector2(old.pivot.x / old.rect.width, old.pivot.y / old.rect.height);
                var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), pivot, tex.width / size.x, 0, SpriteMeshType.FullRect);
                sprite.name = rel;
                sr.sprite = sprite;
                sr.drawMode = SpriteDrawMode.Sliced;
                sr.size = size;
                if (overPicture)
                {
                    sr.enabled = true;
                    sr.sortingOrder += 1;
                }
            }
        }

        /// <summary>From <paramref name="t"/>'s own space to <paramref name="ancestor"/>'s, by the local positions,
        /// turns and scales in between only.</summary>
        private static Matrix4x4 ToAncestor(Transform t, Transform ancestor)
        {
            var m = Matrix4x4.identity;
            for (var at = t; at != null && at != ancestor; at = at.parent)
                m = Matrix4x4.TRS(at.localPosition, at.localRotation, at.localScale) * m;
            return m;
        }

        /// <summary>Every fade under Map_Big set to this many seconds; 0 shows the picture at once.</summary>
        private static void SetFade(Transform mapBig, float seconds)
        {
            float length = Mathf.Max(0.0001f, seconds);
            foreach (var c in mapBig.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (c == null || c.GetType().Name != "FadeInAlpha") continue;
                var field = c.GetType().GetField("fadeDuration", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (field != null) field.SetValue(c, length);
            }
        }

        /// <summary>Every district's ring laid out again round the new circle.</summary>
        private static void SetRings(Transform rings, float? radius, bool? flat)
        {
            for (int i = 0; i < rings.childCount; i++)
            {
                foreach (var c in rings.GetChild(i).GetComponents<MonoBehaviour>())
                {
                    if (c == null || c.GetType().Name != "ArrangeInCircle") continue;
                    var t = c.GetType();
                    if (radius != null) { var f = t.GetField("radius"); if (f != null) f.SetValue(c, radius.Value); }
                    if (flat != null) { var f = t.GetField("flattenVertically"); if (f != null) f.SetValue(c, flat.Value); }
                    var arrange = t.GetMethod("ArrangeChildrenInCircle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (arrange != null) arrange.Invoke(c, null);
                }
            }
        }

        private static GameObject FindRoot(string name)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t == null || t.hideFlags != HideFlags.None || t.parent != null) continue;
                if (t.name == name && t.gameObject.scene.IsValid()) return t.gameObject;
            }
            return null;
        }
    }
}
