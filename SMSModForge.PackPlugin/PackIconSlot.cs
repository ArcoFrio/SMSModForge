using System;
using System.Collections.Generic;
using SMSModForge.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// A pack's icon in the main menu's list (2.1.0, asked by the author): in
    /// the room every pack's first row keeps before its name
    /// (<see cref="PackIcon.WithSlot"/>), between the tick box and the name. A
    /// pack without one leaves the room empty, so every name starts at the same
    /// place.
    /// <para/>
    /// The picture is the editor's <see cref="PackIcon.File"/>, already square
    /// with its corners rounded; made smaller here with mipmaps, so a 128-pixel
    /// picture shown at 20 is smooth rather than grainy.
    /// </summary>
    internal static class PackIconSlot
    {
        private const string Tag = "[SMSModForge.PackPlugin] Pack icons: ";

        /// <summary>Kept across the menu being drawn again, by what is in the picture.</summary>
        private static readonly Dictionary<string, Sprite> Made = new Dictionary<string, Sprite>();

        /// <summary>The icon of a pack from its file's bytes, or null when they are no picture.</summary>
        public static Sprite SpriteOf(byte[] png, BepInEx.Logging.ManualLogSource log)
        {
            if (png == null || png.Length == 0) return null;
            string key = png.Length + ":" + Hash(png);
            Sprite sprite;
            if (Made.TryGetValue(key, out sprite) && sprite != null) return sprite;
            try
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!ImageConversion.LoadImage(texture, png, false))
                {
                    UnityEngine.Object.Destroy(texture);
                    return null;
                }
                texture.filterMode = FilterMode.Trilinear;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.anisoLevel = 1;
                texture.Apply(true, true);
                sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
                sprite.name = "SMSModForge pack icon";
                Made[key] = sprite;
                return sprite;
            }
            catch (Exception e)
            {
                log?.LogWarning(Tag + "an icon could not be read, so its pack shows none: " + e.Message);
                return null;
            }
        }

        private static string Hash(byte[] bytes)
        {
            unchecked
            {
                uint h = 2166136261;
                for (int i = 0; i < bytes.Length; i++) h = (h ^ bytes[i]) * 16777619;
                return h.ToString("x8");
            }
        }

        /// <summary>Put <paramref name="icon"/> on <paramref name="row"/>, a copy of the menu's text, before the pack's name.</summary>
        public static void Add(GameObject row, Sprite icon)
        {
            if (row == null || icon == null) return;
            var text = row.GetComponent<TMP_Text>();
            var host = new GameObject("PackIcon", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)host.transform;
            rect.SetParent(row.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(PackIcon.MenuSize, PackIcon.MenuSize);
            var image = host.GetComponent<Image>();
            image.sprite = icon;
            image.preserveAspect = true;
            image.raycastTarget = false;
            var follow = host.AddComponent<PackIconFollow>();
            follow.Text = text;
            if (text != null)
            {
                try { text.ForceMeshUpdate(true); } catch { }
                Vector3 at;
                if (Measure(text, out at)) rect.localPosition = at;
            }
        }

        /// <summary>Where the icon goes: its right edge <see cref="PackIcon.MenuGap"/> short of the pack's name, level with the bullet.</summary>
        internal static bool Measure(TMP_Text text, out Vector3 at)
        {
            at = Vector3.zero;
            float nameX, middle;
            if (!PackSwitchBox.NameStart(text, out nameX, out middle)) return false;
            at = new Vector3(nameX - PackIcon.MenuGap - PackIcon.MenuSize / 2f, middle, 0f);
            return true;
        }
    }

    /// <summary>Keeps a pack's icon before its name when the row is laid out again (as <see cref="PackSwitchFollow"/> does the box).</summary>
    internal sealed class PackIconFollow : MonoBehaviour
    {
        public TMP_Text Text;

        private void LateUpdate()
        {
            Vector3 at;
            if (!PackIconSlot.Measure(Text, out at)) return;
            if ((transform.localPosition - at).sqrMagnitude > 0.01f) transform.localPosition = at;
        }
    }
}
