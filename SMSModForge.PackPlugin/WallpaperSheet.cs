using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// One picture of a wallpaper that moves (2.0.0), over the whole screen: the wallpaper's own, or a layer over it. A still,
    /// a GIF or a video; where the mouse has it (<see cref="WallpaperMotion"/>, as the editor's preview draws it); and
    /// jiggled where its mask says.
    /// </summary>
    internal sealed class WallpaperSheet : MonoBehaviour
    {
        public RawImage Graphic { get; private set; }

#if DEBUG
        /// <summary>Where the mouse is taken to be, 0 to 1 across and up, for a check that has to know (DebugBridge).</summary>
        internal static Vector2? MouseHeld;
#endif

        /// <summary>A video's own sound, 0 to 1.</summary>
        public float Volume;

        /// <summary>The file shown now; empty for the game's own picture.</summary>
        public string Now { get; private set; } = "";

        /// <summary>Whether a picture is drawn yet: a video takes a moment to open.</summary>
        public bool Drawn => Graphic != null && Graphic.enabled && Graphic.texture != null;

        private PackManifest _pack;
        private RectTransform _rect;
        private float _move;
        private Film _film;
        private Texture _games;
        private readonly Dictionary<string, Film> _films = new Dictionary<string, Film>(StringComparer.OrdinalIgnoreCase);
        private Material _jiggle;
        private RenderTexture _jiggled;

        public static WallpaperSheet Make(Transform under, string name, JObject w, PackManifest pack, PackContext ctx)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer)) { layer = under.gameObject.layer };
            var sheet = go.AddComponent<WallpaperSheet>();
            sheet._rect = (RectTransform)go.transform;
            sheet._rect.SetParent(under, false);
            sheet._rect.anchorMin = Vector2.zero;
            sheet._rect.anchorMax = Vector2.one;
            sheet._rect.offsetMin = sheet._rect.offsetMax = Vector2.zero;
            sheet._pack = pack;
            sheet.Graphic = go.AddComponent<RawImage>();
            sheet.Graphic.raycastTarget = false;
            sheet.Graphic.enabled = false;
            sheet._move = w["move"] != null ? WallpaperMotion.Clamped((float)w["move"]) : 0f;
            string mask = (string)w["jiggleMask"];
            if (!string.IsNullOrEmpty(mask))
            {
                if (pack.Has(mask)) sheet._jiggle = UiJiggle.Make(pack, mask, w["jiggle"] as JObject);
                else ctx?.Log?.LogWarning("[SMSModForge.PackPlugin] Wallpaper: its jiggle mask '" + mask + "' is not in pack '" + pack.PackId + "'.");
            }
            return sheet;
        }

        /// <summary>Shows a picture of the pack's, or <paramref name="games"/> with none. What was shown stays until the new
        /// one has something to show.</summary>
        public void Show(string rel, Texture games)
        {
            _games = games;
            bool own = !string.IsNullOrEmpty(rel) && _pack.Has(rel);
            Film next = null;
            if (own && !_films.TryGetValue(rel, out next)) _films[rel] = next = Film.Open(this, _pack, rel);
            if (next == _film && Now == (own ? rel : "")) return;
            _film?.Rest();
            _film = next;
            Now = own ? rel : "";
            if (isActiveAndEnabled) _film?.Run();
            Draw();
        }

        private void OnEnable()
        {
            _film?.Run();
            Draw();
        }

        private void OnDisable() { _film?.Rest(); }

        private void OnDestroy()
        {
            foreach (var film in _films.Values) film.Close();
            if (_jiggled != null) { _jiggled.Release(); Destroy(_jiggled); }
            if (_jiggle != null) Destroy(_jiggle);
        }

        private void Update() { Draw(); }

        private void Draw()
        {
            if (Graphic == null) return;
            var picture = _film != null ? _film.Picture() : _games;
            if (picture != null)
            {
                if (_jiggle != null) picture = UiJiggle.Draw(picture, _jiggle, ref _jiggled);
                if (Graphic.texture != picture) Graphic.texture = picture;
                if (!Graphic.enabled) Graphic.enabled = true;
            }
            if (_move == 0f) return;
            var mouse = new Vector2(Input.mousePosition.x / Mathf.Max(1, Screen.width), Input.mousePosition.y / Mathf.Max(1, Screen.height));
#if DEBUG
            if (MouseHeld != null) mouse = MouseHeld.Value;
#endif
            WallpaperMotion.Offset(_move, mouse.x, mouse.y, out float right, out float up);
            // Counted in the game's 1920 across, whatever the screen's own units are.
            float unit = _rect.rect.width / WallpaperMotion.ScreenWidth, scale = WallpaperMotion.Scale(_move);
            _rect.localScale = new Vector3(scale, scale, 1f);
            _rect.anchoredPosition = new Vector2(right, up) * unit;
        }

        /// <summary>A picture's file, opened: its one texture, its frames, or the player of its video.</summary>
        private abstract class Film
        {
            public abstract Texture Picture();
            public virtual void Run() { }
            public virtual void Rest() { }
            public virtual void Close() { }

            public static Film Open(WallpaperSheet on, PackManifest pack, string rel)
            {
                int kind = MediaKinds.KindOf(rel);
                if (kind == MediaKinds.Video) return new Video(on, pack, rel);
                if (kind == MediaKinds.Gif) return new Frames(on, pack, rel);
                return new Still(Read(pack.ReadBytes(rel)));
            }

            protected static Texture2D Read(byte[] bytes)
            {
                if (bytes == null) return null;
                var tex = new Texture2D(2, 2) { wrapMode = TextureWrapMode.Clamp };
                if (ImageConversion.LoadImage(tex, bytes, true)) return tex;
                Destroy(tex);
                return null;
            }
        }

        private sealed class Still : Film
        {
            private readonly Texture2D _picture;
            public Still(Texture2D picture) { _picture = picture; }
            public override Texture Picture() { return _picture; }
            public override void Close() { if (_picture != null) Destroy(_picture); }
        }

        /// <summary>
        /// A GIF, from the frames the editor wrote beside it. One frame is read each time the screen is drawn, from the first:
        /// a whole one at once, of pictures the size of the screen, would stop the game for seconds as the PC opens. It
        /// begins to move when all of them are there.
        /// </summary>
        private sealed class Frames : Film
        {
            private readonly WallpaperSheet _on;
            private readonly PackManifest _pack;
            private readonly string _folder;
            private readonly List<Texture2D> _frames = new List<Texture2D>();
            private readonly double[] _delays;
            private AnimationClock _clock;
            private Coroutine _reading;
            private float _since;

            public Frames(WallpaperSheet on, PackManifest pack, string rel)
            {
                _on = on;
                _pack = pack;
                _folder = MediaKinds.FramesFolderFor(rel);
                _delays = AnimatedSprite.ReadDelays(pack.ReadBytes(_folder + "/" + MediaKinds.FramesManifest)) ?? new double[0];
                if (_delays.Length == 0)
                    Plugin.Log?.LogWarning("[SMSModForge.PackPlugin] Wallpaper: the frames of '" + rel + "' are not in pack '" + pack.PackId + "'. Save the pack in ModForge again to write them.");
                else Next();
            }

            private bool Next()
            {
                var frame = Read(_pack.ReadBytes(_folder + "/" + MediaKinds.FrameName(_frames.Count)));
                if (frame == null) return false;
                _frames.Add(frame);
                return _frames.Count < _delays.Length;
            }

            public override void Run()
            {
                _since = Time.unscaledTime;
                if (_clock == null && _reading == null && _frames.Count > 0) _reading = _on.StartCoroutine(ReadOn());
            }

            public override void Rest()
            {
                if (_reading != null) _on.StopCoroutine(_reading);
                _reading = null;
            }

            private IEnumerator ReadOn()
            {
                while (_frames.Count < _delays.Length && Next()) yield return null;
                _clock = new AnimationClock(_delays.Take(_frames.Count).ToArray(), 0.1);
                _since = Time.unscaledTime;
                _reading = null;
            }

            public override Texture Picture()
            {
                if (_frames.Count == 0) return null;
                if (_clock == null) return _frames[0];
                return _frames[Mathf.Clamp(_clock.FrameAt(Time.unscaledTime - _since, true), 0, _frames.Count - 1)];
            }

            public override void Close() { foreach (var f in _frames) Destroy(f); _frames.Clear(); }
        }

        /// <summary>A video, drawn straight from its player: nothing is copied.</summary>
        private sealed class Video : Film
        {
            private readonly VideoPlayer _player;
            private readonly AudioSource _speaker;
            private bool _shown;

            public Video(WallpaperSheet on, PackManifest pack, string rel)
            {
                string file = pack.ExtractToTemp(rel);
                _player = on.gameObject.AddComponent<VideoPlayer>();
                _player.playOnAwake = false;
                _player.source = VideoSource.Url;
                _player.url = file;
                _player.isLooping = true;
                _player.waitForFirstFrame = true;
                _player.renderMode = VideoRenderMode.APIOnly;
                _player.audioOutputMode = VideoAudioOutputMode.None;
                _player.errorReceived += (p, message) => Plugin.Log?.LogWarning("[SMSModForge.PackPlugin] Wallpaper: video '" + rel + "': " + message);
                if (on.Volume <= 0f) return;
                _speaker = on.gameObject.AddComponent<AudioSource>();
                _speaker.playOnAwake = false;
                _speaker.volume = on.Volume;
                // One with no sound of its own takes none, which is no reason to lose its picture.
                try
                {
                    _player.audioOutputMode = VideoAudioOutputMode.AudioSource;
                    _player.SetTargetAudioSource(0, _speaker);
                }
                catch (Exception) { _player.audioOutputMode = VideoAudioOutputMode.None; }
            }

            public override void Run() { _player.Play(); }
            public override void Rest() { _player.Pause(); }

            public override Texture Picture()
            {
                if (!_shown) _shown = _player.texture != null && _player.frame >= 0;
                return _shown ? _player.texture : null;
            }

            public override void Close()
            {
                if (_player != null) { _player.Stop(); Destroy(_player); }
                if (_speaker != null) Destroy(_speaker);
            }
        }
    }

    /// <summary>
    /// The characters' jiggle on a picture of the interface (2.0.0). Their program is lit by the room and the interface is
    /// drawn over it, so the picture is put through the program's own unlit pass into a texture first, and that is drawn.
    /// Tried in the game: where the mask is empty the picture comes out as it went in, to the last bit.
    /// </summary>
    internal static class UiJiggle
    {
        public static Material Make(PackManifest pack, string mask, JObject jiggle)
        {
            var proto = PlaceFactory.JigglePassMaterial();
            if (proto == null) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            if (!ImageConversion.LoadImage(tex, pack.ReadBytes(mask), true)) { UnityEngine.Object.Destroy(tex); return null; }
            var mat = new Material(proto) { name = "ModForge Wallpaper Jiggle" };
            mat.SetTexture("_MaskTex", tex);
            BustFactory.ApplyJiggle(mat, jiggle ?? new JObject());
            mat.SetFloat("_JiggleStrength", (float?)jiggle?["strength"] ?? WallpaperMotion.JiggleStrength);
            mat.SetFloat("_NoiseStrength", (float?)jiggle?["noiseStrength"] ?? WallpaperMotion.NoiseStrength);
            mat.SetFloat("_PixelSnap", 0f);
            return mat;
        }

        public static Texture Draw(Texture picture, Material jiggle, ref RenderTexture into)
        {
            if (into == null || into.width != picture.width || into.height != picture.height)
            {
                if (into != null) { into.Release(); UnityEngine.Object.Destroy(into); }
                into = new RenderTexture(picture.width, picture.height, 0, RenderTextureFormat.ARGB32) { name = "ModForge Wallpaper Jiggle", wrapMode = TextureWrapMode.Clamp };
            }
            Graphics.Blit(picture, into, jiggle, Mathf.Max(0, jiggle.FindPass("UniversalForward")));
            return into;
        }
    }

    /// <summary>
    /// The picture a video has on its button in the list of wallpapers: its first, taken when the list first shows it. Nothing
    /// of a video nobody sees is opened.
    /// </summary>
    internal sealed class VideoStill : MonoBehaviour
    {
        private const int Width = 480, Height = 270;   // twice the button

        private Image _image;
        private PackManifest _pack;
        private string _rel;
        private Color _colour;
        private VideoPlayer _player;

        public static void Put(Image image, PackManifest pack, string rel)
        {
            if (image == null) return;
            var still = image.gameObject.AddComponent<VideoStill>();
            still._image = image;
            still._pack = pack;
            still._rel = rel;
            // With no picture yet an Image is a white box: dark until the video's is there.
            still._colour = image.color;
            if (image.sprite == null) image.color = new Color(0.08f, 0.08f, 0.08f, 1f);
            if (still.isActiveAndEnabled) still.OnEnable();
        }

        private void OnEnable()
        {
            if (_rel == null || _player != null) { if (_player != null) _player.Play(); return; }
            _player = gameObject.AddComponent<VideoPlayer>();
            _player.playOnAwake = false;
            _player.source = VideoSource.Url;
            _player.url = _pack.ExtractToTemp(_rel);
            _player.renderMode = VideoRenderMode.APIOnly;
            _player.audioOutputMode = VideoAudioOutputMode.None;
            _player.Play();
        }

        private void Update()
        {
            if (_player == null || _player.texture == null || _player.frame < 0) return;
            var small = RenderTexture.GetTemporary(Width, Height, 0, RenderTextureFormat.ARGB32);
            var was = RenderTexture.active;
            Graphics.Blit(_player.texture, small);
            RenderTexture.active = small;
            var still = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            still.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            still.Apply(false, true);
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(small);
            _image.sprite = Sprite.Create(still, new Rect(0, 0, Width, Height), new Vector2(0.5f, 0.5f));
            _image.color = _colour;
            _player.Stop();
            Destroy(_player);
            Destroy(this);
        }
    }
}
