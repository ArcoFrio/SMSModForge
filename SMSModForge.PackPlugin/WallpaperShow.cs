using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// What a wallpaper does while it is up (2.0.0): moving pictures, layers that go with the mouse, what jiggles, another
    /// picture while its conditions hold, the PC's own colours, and a track. On the wallpaper's object: the game switches
    /// every wallpaper off and the chosen one on each time the PC opens, and all of them with the desktop as it closes, so
    /// this starts and stops with it.
    /// <para/>
    /// One that is a still picture alone has none: its picture is on the game's own Image, as before 2.0.0.
    /// </summary>
    internal sealed class WallpaperShow : MonoBehaviour
    {
        private JObject _w;
        private PackManifest _pack;
        private PackContext _ctx;
        private Image _own;
        private bool _built;
        private WallpaperSheet _picture;
        private readonly List<WallpaperSheet> _sheets = new List<WallpaperSheet>();
        private readonly List<KeyValuePair<JArray, string>> _others = new List<KeyValuePair<JArray, string>>();
        private float _nextLook;

        /// <summary>The record asks for more than a still picture on the game's own Image.</summary>
        public static bool Asked(JObject w)
        {
            return MediaKinds.IsAnimated((string)w["spritePath"] ?? "") || Moves(w) || Has(w, "pictures") || Has(w, "layers")
                   || w["desktop"] is JObject || !string.IsNullOrEmpty((string)w["music"]);
        }

        private static bool Moves(JObject picture)
        {
            return (picture["move"] != null && (float)picture["move"] != 0f) || !string.IsNullOrEmpty((string)picture["jiggleMask"]);
        }

        private static bool Has(JObject w, string list) { return w[list] is JArray a && a.Count > 0; }

        public static void Put(GameObject wallpaper, JObject w, PackManifest pack, PackContext ctx)
        {
            if (!Asked(w)) return;
            var show = wallpaper.AddComponent<WallpaperShow>();
            show._w = w;
            show._pack = pack;
            show._ctx = ctx;
            if (show.isActiveAndEnabled) show.OnEnable();   // on screen already: it ran before it knew what it is
        }

        private void OnEnable()
        {
            if (_w == null) return;
            if (!_built) Build();
            if (_w["desktop"] is JObject desktop) DesktopLook.Put(this, transform, desktop, _pack);
            string music = (string)_w["music"];
            if (!string.IsNullOrEmpty(music)) PcMusic.Play(this, music);
            _nextLook = 0f;
            Choose();
        }

        private void OnDisable()
        {
            DesktopLook.TakeOff(this);
            PcMusic.Stop(this);
        }

        private void OnDestroy()
        {
            DesktopLook.TakeOff(this);
            PcMusic.Stop(this);
            if (_made != null) { _made.Release(); Destroy(_made); }
        }

        /// <summary>Made as it is first put up: a pack's videos and GIFs are not read for a wallpaper nobody picked.</summary>
        private void Build()
        {
            _built = true;
            _own = GetComponent<Image>();
            foreach (var other in (_w["pictures"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string rel = (string)other["spritePath"];
                if (!string.IsNullOrEmpty(rel) && _pack.Has(rel)) _others.Add(new KeyValuePair<JArray, string>(other["conditions"] as JArray, rel));
            }
            var layers = (_w["layers"] as JArray ?? new JArray()).OfType<JObject>().Where(l => _pack.Has((string)l["spritePath"] ?? "")).ToList();
            bool moving = MediaKinds.IsAnimated((string)_w["spritePath"] ?? "") || Moves(_w) || _others.Count > 0 || layers.Count > 0;
            if (!moving) return;

            // The picture on an object of its own, over the game's Image, which goes once there is something over it: a video
            // takes a moment to open.
            _picture = WallpaperSheet.Make(transform, "ModForge Picture", _w, _pack, _ctx);
            _picture.Graphic.raycastTarget = _own != null && _own.raycastTarget;
            if (_w["videoVolume"] != null) _picture.Volume = Mathf.Clamp01((float)_w["videoVolume"]);
            _sheets.Add(_picture);
            int n = 0;
            foreach (var layer in layers)
            {
                var sheet = WallpaperSheet.Make(transform, "ModForge Layer " + ++n, layer, _pack, _ctx);
                sheet.Show((string)layer["spritePath"], null);
                _sheets.Add(sheet);
            }
        }

        /// <summary>The picture whose conditions hold, or its own.</summary>
        private void Choose()
        {
            if (_picture == null) return;
            string rel = (string)_w["spritePath"];
            foreach (var other in _others)
                if (ConditionEvaluator.All(other.Key, _ctx.Vars, null, _ctx.PackId)) { rel = other.Value; break; }
            _picture.Show(rel, GamesPicture());
        }

        private Texture _games;
        private bool _gamesRead;

        /// <summary>The game's own picture, for a wallpaper of its that keeps it: its sprite's part of its texture, which the
        /// game's build may have put beside others.</summary>
        private Texture GamesPicture()
        {
            if (_gamesRead) return _games;
            _gamesRead = true;
            var sprite = _own != null ? _own.sprite : null;
            if (sprite == null || sprite.texture == null) return null;
            var all = sprite.texture;
            var part = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
            if (part.x < 0.001f && part.y < 0.001f && part.z > 0.999f && part.w > 0.999f) return _games = all;
            var alone = new RenderTexture(Mathf.Max(1, (int)sprite.rect.width), Mathf.Max(1, (int)sprite.rect.height), 0, RenderTextureFormat.ARGB32) { name = "ModForge Game Wallpaper", wrapMode = TextureWrapMode.Clamp };
            Graphics.Blit(all, alone, new Vector2(part.z - part.x, part.w - part.y), new Vector2(part.x, part.y));
            return _games = _made = alone;
        }

        private RenderTexture _made;

        private void Update()
        {
            if (_picture == null) return;
            if (_own != null && _own.enabled && _picture.Drawn) _own.enabled = false;
            if (_others.Count == 0 || Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 0.25f;
            Choose();
        }

        /// <summary>The name of what is drawn now, for the checks in the game.</summary>
        public string Now => _picture == null ? "" : _picture.Now;
        public IReadOnlyList<WallpaperSheet> Sheets => _sheets;
    }

    /// <summary>
    /// The PC's desktop as the wallpaper that is up has it: its colours, its icons' pictures, its lines. One at a time, and
    /// what the game has is kept from before the first: a wallpaper can be switched on before the other is off (its button
    /// goes through them in order), and what it finds then is the other's.
    /// </summary>
    internal static class DesktopLook
    {
        private static MonoBehaviour _by;
        private static readonly List<Action> _back = new List<Action>();

        public static void Put(MonoBehaviour by, Transform wallpaper, JObject look, PackManifest pack)
        {
            TakeOff(_by);
            _by = by;
            var desktop = wallpaper.parent != null ? wallpaper.parent.parent : null;
            if (desktop == null) return;

            var bar = desktop.Find("Internetbar");
            if (bar != null)
                for (int i = 0; i < bar.childCount; i++)
                {
                    // Its first is the bar, its second the address box; after them, the signs.
                    var image = bar.GetChild(i).GetComponent<Image>();
                    if (image == null || i == 1) continue;
                    Tint(image, (string)look[i == 0 ? "bar" : "signs"]);
                }

            var pictures = (look["pictures"] as JArray ?? new JArray()).OfType<JObject>()
                .Where(p => !string.IsNullOrEmpty((string)p["icon"])).GroupBy(p => (string)p["icon"]).ToDictionary(g => g.Key, g => (string)g.First()["spritePath"]);
            foreach (string column in new[] { "Buttons", "Buttons (1)" })
            {
                var icons = desktop.Find(column);
                if (icons == null) continue;
                foreach (Transform icon in icons)
                {
                    foreach (Transform part in icon)
                    {
                        var words = part.GetComponent<TMP_Text>();
                        if (words != null) Tint(words, (string)look["words"]);
                        var image = part.GetComponent<Image>();
                        if (image == null) continue;
                        // The colour is for the game's icons: a picture of the pack's keeps its own.
                        bool own = pictures.TryGetValue(icon.name, out string rel) && pack.Has(rel ?? "");
                        Tint(image, own ? "#FFFFFF" : (string)look["icons"]);
                        if (own) Picture(image, WallpaperFactory.LoadSpriteFromPack(pack, rel));
                    }
                }
            }

            Lines(desktop, look);
        }

        /// <summary>The wallpaper that had it is no longer up: the game's again.</summary>
        public static void TakeOff(MonoBehaviour by)
        {
            if (_by == null || by != _by) { if (_by == null) Undo(); return; }
            Undo();
            _by = null;
        }

        private static void Undo()
        {
            for (int i = _back.Count - 1; i >= 0; i--)
                try { _back[i](); } catch (MissingReferenceException) { /* the scene is gone, and with it what was changed */ }
            _back.Clear();
        }

        private static void Tint(Graphic graphic, string hex)
        {
            if (!BustFactory.TryParseHexColor(hex, out var colour)) return;
            var was = graphic.color;
            _back.Add(() => { if (graphic != null) graphic.color = was; });
            graphic.color = colour;
        }

        private static void Picture(Image image, Sprite sprite)
        {
            if (sprite == null) return;
            var was = image.sprite;
            bool shape = image.preserveAspect;
            var type = image.type;
            _back.Add(() => { if (image != null) { image.sprite = was; image.preserveAspect = shape; image.type = type; } });
            image.type = Image.Type.Simple;
            image.preserveAspect = true;
            image.sprite = sprite;
        }

        /// <summary>The lines are one picture over the whole screen, whose material draws them: a copy of it is changed, as
        /// the game uses the same one on other screens.</summary>
        private static void Lines(Transform desktop, JObject look)
        {
            string colour = (string)look["lines"];
            float strength = look["lineStrength"] != null ? Mathf.Max(0f, (float)look["lineStrength"]) : 1f;
            if (string.IsNullOrEmpty(colour) && strength == 1f) return;
            Image lines = null;
            foreach (Transform child in desktop)
            {
                var image = child.GetComponent<Image>();
                if (image != null && child.name == "Image" && image.material != null && image.material.HasProperty("_HologramStripeColor")) lines = image;
            }
            if (lines == null) return;
            var was = lines.material;
            bool shown = lines.enabled;
            var mine = new Material(was) { name = "ModForge Lines" };
            if (BustFactory.TryParseHexColor(colour, out var c))
            {
                // The program adds the stripes' colour to the white picture and multiplies by the material's: the game's is
                // black, which leaves nothing of either. With nothing added, what is left is the colour.
                mine.SetColor("_HologramStripeColor", Color.black);
                mine.SetColor("_Color", c);
            }
            mine.SetFloat("_Alpha", Mathf.Clamp01(was.GetFloat("_Alpha") * strength));
            lines.material = mine;
            lines.enabled = shown && strength > 0f;
            _back.Add(() =>
            {
                if (lines != null) { lines.material = was; lines.enabled = shown; }
                UnityEngine.Object.Destroy(mine);
            });
        }
    }

    /// <summary>
    /// The track a wallpaper has while the PC is open: the room's music waits, paused where it is, and goes on when the PC is
    /// closed. The waiting ones stay switched on, so whatever the game or a pack switches to meanwhile is what plays after.
    /// </summary>
    internal static class PcMusic
    {
        private static MonoBehaviour _by;
        private static GameObject _track;
        private static bool _switchedOn;
        private static readonly List<AudioSource> _waiting = new List<AudioSource>();

        /// <summary>Whether this is the PC's track, which comes and goes over the room's music and is none of it.</summary>
        public static bool IsIts(GameObject track) => _by != null && track == _track;

        public static void Play(MonoBehaviour by, string name)
        {
            Stop(_by);
            var player = GameObject.Find(MusicSwitch.PlayerPath);
            var track = player != null ? player.transform.Find(name) : null;
            if (track == null)
            {
                Plugin.Log?.LogWarning("[SMSModForge.PackPlugin] Wallpaper: its track '" + name + "' is neither the pack's nor the game's.");
                return;
            }
            _by = by;
            _track = track.gameObject;
            foreach (Transform other in player.transform)
            {
                if (other == track || !other.gameObject.activeInHierarchy) continue;
                foreach (var source in other.GetComponents<AudioSource>())
                    if (source.isPlaying) { source.Pause(); _waiting.Add(source); }
            }
            _switchedOn = !_track.activeSelf;
            if (_switchedOn) _track.SetActive(true);
        }

        public static void Stop(MonoBehaviour by)
        {
            if (_by == null || by != _by) return;
            _by = null;
            if (_switchedOn && _track != null) _track.SetActive(false);
            foreach (var source in _waiting) if (source != null && source.isActiveAndEnabled) source.UnPause();
            _waiting.Clear();
            _track = null;
        }
    }
}
