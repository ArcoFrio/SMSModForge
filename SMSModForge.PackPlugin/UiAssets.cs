using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Finding the sprites and fonts a pack's UI asks for, in the running game.
    /// <para/>
    /// The editor works from an extraction — a folder of PNGs keyed by texture
    /// and crop. The game has no such folder; it has the real assets, already
    /// loaded, referenced by whatever happens to be using them. So a name is the
    /// only thing that can travel between the two, and finding what a name means
    /// here is a scan.
    /// <para/>
    /// Scanned once and cached, because the scan is expensive and the answer does
    /// not change: <c>Resources.FindObjectsOfTypeAll</c> walks everything loaded,
    /// which is thousands of objects, and a pack's UI may ask for the same
    /// "Semi Rounded" fifty times.
    /// </summary>
    internal static class UiAssets
    {
        private static Dictionary<string, Sprite> _sprites;
        private static Dictionary<string, TMP_FontAsset> _fonts;

        /// <summary>
        /// A sprite by the name the editor showed. Pack files win over the
        /// game's own, so a pack can ship art of its own and still reach for
        /// vanilla when it wants to look native.
        /// <para/>
        /// A name ending in <c>#n</c> is one of the nine the game reuses across
        /// more than one crop. The suffix is the editor's, assigned by sorting
        /// the sharers on texture and crop; nothing here can reproduce that
        /// ordering from a live scene, so the suffix is dropped and the first
        /// match taken. Wrong only for those nine, and wrong in the direction of
        /// drawing something rather than nothing.
        /// </summary>
        public static Sprite Sprite(string name, PackManifest pack)
        {
            if (string.IsNullOrEmpty(name)) return null;

            var own = FromPack(name, pack);
            if (own != null) return own;

            EnsureSprites();
            if (_sprites.TryGetValue(name, out var found)) return found;

            int hash = name.LastIndexOf('#');
            if (hash > 0 && _sprites.TryGetValue(name.Substring(0, hash), out found))
                return found;

            return null;
        }

        public static TMP_FontAsset Font(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            EnsureFonts();
            return _fonts.TryGetValue(name, out var found) ? found : null;
        }

        /// <summary>Forget the scan. For a pack being reloaded without
        /// restarting, when a scene change may have brought new assets in.</summary>
        public static void Reset()
        {
            _sprites = null;
            _fonts = null;
            _sounds = null;
        }

        // ── The scans ────────────────────────────────────────────────

        private static void EnsureSprites()
        {
            if (_sprites != null) return;
            var found = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
            foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
            {
                if (sprite == null || string.IsNullOrEmpty(sprite.name)) continue;
                // First wins. Later duplicates are the same art under the same
                // name, and picking between them is not something a name can do.
                if (!found.ContainsKey(sprite.name)) found[sprite.name] = sprite;
            }
            _sprites = found;
        }

        /// <summary>
        /// One of the game's own sounds, by name - the same first-wins scan the
        /// sprites and fonts use. A pack reaches these when it wants a button to
        /// sound like the game's buttons instead of shipping a copy of a sound
        /// the player already has.
        /// </summary>
        public static AudioClip Sound(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            EnsureSounds();
            AudioClip found;
            if (_sounds.TryGetValue(name, out found) && found != null) return found;
            // Scanned in another scene (the menu, before the game's own were loaded): once more in this one.
            int scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (scene != _soundsScene)
            {
                _sounds = null;
                EnsureSounds();
                if (_sounds.TryGetValue(name, out found) && found != null) return found;
            }
            return null;
        }

        private static int _soundsScene;

        /// <summary>Every sound the game has loaded, by name. For saying what
        /// IS there when a pack asks for something that is not.</summary>
        public static IEnumerable<string> SoundNames
        {
            get
            {
                EnsureSounds();
                return _sounds.Keys;
            }
        }

        private static Dictionary<string, AudioClip> _sounds;

        private static void EnsureSounds()
        {
            if (_sounds != null) return;
            var found = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
            foreach (var clip in Resources.FindObjectsOfTypeAll<AudioClip>())
            {
                if (clip == null || string.IsNullOrEmpty(clip.name)) continue;
                if (!found.ContainsKey(clip.name)) found[clip.name] = clip;
            }
            _sounds = found;
            _soundsScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            return;
        }

        private static void EnsureFonts()
        {
            if (_fonts != null) return;
            var found = new Dictionary<string, TMP_FontAsset>(StringComparer.OrdinalIgnoreCase);
            foreach (var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (font == null || string.IsNullOrEmpty(font.name)) continue;
                if (!found.ContainsKey(font.name)) found[font.name] = font;
            }
            _fonts = found;
        }

        // ── The pack's own art ───────────────────────────────────────

        private static readonly Dictionary<string, Sprite> PackSprites =
            new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A sprite the pack ships, named by its path inside the
        /// archive. Cached per name, including the misses, so a typo does not
        /// cost an archive read for every object that repeats it.</summary>
        private static Sprite FromPack(string name, PackManifest pack)
        {
            if (pack == null || name.IndexOf('.') < 0) return null;   // not a file name

            string key = pack.PackId + "|" + name;
            if (PackSprites.TryGetValue(key, out var cached)) return cached;

            Sprite made = null;
            try
            {
                var bytes = pack.Archive?.ReadBytes(name);
                if (bytes != null && bytes.Length > 0)
                {
                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
                    // Clamped: Unity's default Repeat lets filtering at an edge
                    // take in the opposite edge whenever the picture does not
                    // land on whole pixels (always, on the zoomed world map) -
                    // a line along a picture's top showed along its bottom too,
                    // until 1.8.3. A Tiled image sets it back (UiFactory).
                    texture.wrapMode = TextureWrapMode.Clamp;
                    if (texture.LoadImage(bytes))
                        made = UnityEngine.Sprite.Create(
                            texture,
                            new Rect(0, 0, texture.width, texture.height),
                            new Vector2(0.5f, 0.5f), 100f);
                }
            }
            catch { /* a broken file draws nothing, which is visible; a throw is not */ }

            PackSprites[key] = made;
            return made;
        }

        public static void ClearPackSprites() => PackSprites.Clear();

        /// <summary>Whether a sprite is one of a pack's own - whose texture is
        /// the pack's to set, where the game's are not.</summary>
        internal static bool IsPackSprite(Sprite sprite)
            => sprite != null && PackSprites.ContainsValue(sprite);
    }
}
