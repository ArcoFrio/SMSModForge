using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Shared;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>
/// What a wallpaper does while it is up (2.0.0): a GIF or a video playing, layers that go with the mouse, what jiggles,
/// and its colours on the game's desktop. One that stands still is drawn by <see cref="GameDesktop"/> alone; any other is
/// put together again for each picture by <see cref="WallpaperScene"/>, while it is on screen.
/// </summary>
public sealed partial class WallpaperPreview
{
    public static readonly DependencyProperty WallpaperProperty =
        DependencyProperty.Register(nameof(Wallpaper), typeof(WallpaperViewModel), typeof(WallpaperPreview),
            new PropertyMetadata(null, OnInputChanged));

    /// <summary>The pack's wallpaper shown, with all it does. In its place, <see cref="SpritePath"/> or
    /// <see cref="GamePicture"/> is a picture alone.</summary>
    public WallpaperViewModel? Wallpaper
    {
        get => (WallpaperViewModel?)GetValue(WallpaperProperty);
        set => SetValue(WallpaperProperty, value);
    }

    public static readonly DependencyProperty SceneProperty =
        DependencyProperty.Register(nameof(Scene), typeof(int), typeof(WallpaperPreview), new PropertyMetadata(0, OnSceneChanged));

    /// <summary><see cref="WallpaperViewModel.Scene"/>: another number, and what is drawn has changed.</summary>
    public int Scene { get => (int)GetValue(SceneProperty); set => SetValue(SceneProperty, value); }

    private (WallpaperViewModel? Of, int Scene) _drawn;

    private static void OnSceneChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var preview = (WallpaperPreview)d;
        // Another wallpaper brings another number with it: it is drawn already.
        if (preview.Wallpaper is { } w && preview._drawn == (w, w.Scene)) return;
        preview.Refresh();
    }

    /// <summary>The picture on the desktop: the other one the author asked to see, or the wallpaper's own.</summary>
    private string ShownPath => Wallpaper is not { } w ? SpritePath : w.ShownPicture is { SpritePath.Length: > 0 } other ? other.SpritePath : w.SpritePath;
    private string? ShownGamePicture => Wallpaper is { } w ? w.Model.Changes : GamePicture;

    // ── The desktop's look ──

    private GameDesktop.Look? _look;
    private readonly Dictionary<string, (DateTime Written, UiSprite? Sprite)> _iconPictures = new(StringComparer.OrdinalIgnoreCase);

    private void TakeTheLook()
    {
        var desktop = Wallpaper?.Model.Desktop;
        PaintLines(EffectPreview.ParseColour(desktop?.Lines) ?? Colors.Black, desktop?.LineStrength ?? 1);
        if (desktop == null) { _look = null; return; }
        var pictures = new Dictionary<string, UiSprite>();
        foreach (var p in desktop.Pictures)
        {
            string? path = FileOf(PackRoot, p.SpritePath);
            if (path == null || !File.Exists(path)) continue;
            var written = File.GetLastWriteTimeUtc(path);
            if (!_iconPictures.TryGetValue(path, out var read) || read.Written != written)
                _iconPictures[path] = read = (written, TryLoad(path) is { } img ? SpriteOf(img) : null);
            if (read.Sprite != null) pictures[p.Icon] = read.Sprite;
        }
        _look = new GameDesktop.Look(desktop, pictures);
    }

    /// <summary>
    /// The lines' tile. WPF mixes in gamma where the game mixes in linear light, so the same darkening - or lightening -
    /// takes another share of the colour: the one that comes out right over a middle grey.
    /// </summary>
    private void PaintLines(Color color, double strength)
    {
        double share = Math.Clamp(GameDesktop.LineAlpha * strength, 0, 1);
        static double Light(double c) => Math.Pow(c, 2.2);
        double channel = new[] { color.R, color.G, color.B }.Select(c => c / 255.0).OrderByDescending(c => Math.Abs(c - 0.5)).First();
        double mixed = Math.Pow(Light(0.5) + (Light(channel) - Light(0.5)) * share, 1 / 2.2);
        double alpha = Math.Abs(channel - 0.5) < 0.01 ? share : Math.Clamp((mixed - 0.5) / (channel - 0.5), 0, 1);
        var line = new LinearGradientBrush(Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        _lines.Fill = new DrawingBrush(new GeometryDrawing(line, null, new RectangleGeometry(new Rect(0, 0, 1, Tile))))
        {
            TileMode = TileMode.Tile, Stretch = Stretch.Fill, Viewport = new Rect(0, 0, FixedWidth, Tile),
            ViewportUnits = BrushMappingMode.Absolute, Transform = _fall,
        };
    }

    // ── The moving one ──

    /// <summary>What a moving one is drawn at: twice the preview's size, two thirds of the game's.</summary>
    internal const int SceneWidth = (int)FixedWidth * 2, SceneHeight = (int)FixedHeight * 2;

    /// <summary>One picture of it: the file it was read from, and what plays it.</summary>
    private sealed class Film
    {
        public readonly WallpaperScene.Sheet Sheet = new();
        public object Of = "";             // what it was read from: a file and its time, or a picture of the game's
        public GifFrames.Reader? Gif;
        public int Frame;
        public double NextAt;
        public MediaPlayer? Player;
        public bool Plays => Gif is { Count: > 1 } || Player != null;
    }

    private readonly List<Film> _films = new();
    private WallpaperScene.Sheet? _over;
    private string _overKey = "";
    private byte[]? _buffer;
    private WriteableBitmap? _canvas;
    private DispatcherTimer? _timer;
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private double _mouseX = 0.5, _mouseY = 0.5;
    private bool _drawAsked;

    /// <summary>Whether the preview puts its picture together anew as it goes (for tests as well).</summary>
    internal bool IsMoving => _films.Count > 0;

    /// <summary>The first picture of a GIF or a video; null when neither the editor nor Windows can read it.</summary>
    private static BitmapSource? FirstOf(string path)
        => MediaKinds.KindOf(path) == MediaKinds.Gif ? GifFrames.Reader.Open(path)?.Compose(0) ?? TryLoad(path) : VideoStill.FirstFrame(path);

    /// <summary>
    /// Sets up the moving one, when it is one: <paramref name="film"/> is the GIF or the video that is its picture, null for
    /// a still (<see cref="_sprite"/>). False when nothing of it moves: that one is drawn whole, at the game's size.
    /// </summary>
    private bool Moves(string? film)
    {
        var w = Wallpaper;
        var sheets = w == null ? new List<WallpaperSheetViewModel>() : w.Layers.Where(l => FileOf(PackRoot, l.SpritePath) is { } f && File.Exists(f)).ToList();
        if (film == null && sheets.Count == 0 && (w == null || (w.Own.Move == 0 && MaskOf(w.Own) == null))) { LetGoOfTheFilms(); return false; }

        var were = _films.ToList();
        _films.Clear();
        _films.Add(Dressed(Take(were, film, _sprite), w?.Own));
        foreach (var layer in sheets) _films.Add(Dressed(Take(were, FileOf(PackRoot, layer.SpritePath), null), layer));
        foreach (var gone in were) gone.Player?.Close();

        string over = $"{Parts} {_ads} {(_look == null ? "" : JsonConvert.SerializeObject(_look.Def) + string.Join(",", _look.Pictures.Select(p => p.Key + p.Value.GetHashCode())))}";
        if (_over == null || _overKey != over)
        {
            _overKey = over;
            _over = null;
            if (GameDesktop.Render(null, Parts, _ads, out int ow, out int oh, look: _look) is { Length: > 0 } drawn)
            {
                _over = new WallpaperScene.Sheet();
                _over.Show(drawn, ow, oh, SceneWidth);
            }
        }
        if (!_clock.IsRunning) _clock.Restart();
        DrawScene();
        RunOrRest();
        return true;
    }

    /// <summary>The picture read before, when it is the same one, or read now.</summary>
    private Film Take(List<Film> were, string? path, UiSprite? still)
    {
        object of = path != null ? (path, File.GetLastWriteTimeUtc(path)) : still!;
        if (were.FirstOrDefault(f => f.Of.Equals(of)) is { } same) { were.Remove(same); return same; }
        var film = new Film { Of = of };
        if (path == null) { film.Sheet.Show(still!.Pixels, still.Width, still.Height, SceneWidth); return film; }

        if (MediaKinds.KindOf(path) == MediaKinds.Gif) film.Gif = GifFrames.Reader.Open(path);
        if ((film.Gif?.Compose(0) ?? (MediaKinds.IsAnimated(path) ? FirstOf(path) : TryLoad(path))) is { } first) Show(film, first);
        if (film.Gif is { } gif) film.NextAt = _clock.Elapsed.TotalSeconds + gif.Delays[0];
        if (MediaKinds.KindOf(path) == MediaKinds.Video && !Services.TestMode.Active) Play(film, path);
        return film;
    }

    private static void Show(Film film, BitmapSource picture)
    {
        var sprite = SpriteOf(picture);
        film.Sheet.Show(sprite.Pixels, sprite.Width, sprite.Height, SceneWidth);
    }

    /// <summary>A video, played without its sound. Windows may not know its kind (the game brings its own decoder): its
    /// first picture stays then, where the editor can find it itself.</summary>
    private static void Play(Film film, string path)
    {
        var player = new MediaPlayer { IsMuted = true, ScrubbingEnabled = true };
        player.MediaEnded += (_, _) => { player.Position = TimeSpan.Zero; player.Play(); };
        player.MediaFailed += (_, _) => film.Player = null;
        film.Player = player;
        player.Open(new Uri(path));
        player.Play();
    }

    private Film Dressed(Film film, WallpaperSheetViewModel? how)
    {
        film.Sheet.Move = how?.Move ?? 0;
        film.Sheet.Mask = null;
        if (how == null || MaskOf(how) is not { } mask) return film;
        (film.Sheet.Mask, film.Sheet.MaskW, film.Sheet.MaskH) = mask;
        film.Sheet.Jiggle = how.Now;
        return film;
    }

    /// <summary>What is being painted, or the file; null for none.</summary>
    private (byte[] Bgra, int W, int H)? MaskOf(WallpaperSheetViewModel of)
    {
        if (of.LiveMaskBgra is { } live) return (live, JiggleShader.Size, JiggleShader.Size);
        if (FileOf(PackRoot, of.MaskPath) is not { } path || !File.Exists(path) || TryLoad(path) is not { } picture) return null;
        var plain = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        plain.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return (pixels, picture.PixelWidth, picture.PixelHeight);
    }

    private void LetGoOfTheFilms()
    {
        _timer?.Stop();
        foreach (var f in _films) f.Player?.Close();
        _films.Clear();
        _over = null;
        _canvas = null;
        _buffer = null;
    }

    /// <summary>It runs while it is seen and something of it plays or jiggles. What only goes with the mouse is drawn when
    /// that moves.</summary>
    private void RunOrRest()
    {
        bool runs = IsVisible && !Services.TestMode.Active && _films.Any(f => f.Plays || f.Sheet.Mask != null);
        if (!runs) { _timer?.Stop(); return; }
        if (_timer == null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
            _timer.Tick += (_, _) => Step(_clock.Elapsed.TotalSeconds);
        }
        _timer.Start();
    }

    /// <summary>The picture at <paramref name="time"/> seconds: each GIF at its frame, each video where it is.</summary>
    internal void Step(double time)
    {
        foreach (var f in _films)
        {
            if (f.Gif is { Count: > 1 } gif && time >= f.NextAt)
            {
                f.Frame = (f.Frame + 1) % gif.Count;
                Show(f, gif.Compose(f.Frame));
                double held = gif.Delays[f.Frame] < 0.02 ? GifFrames.DefaultDelaySeconds : gif.Delays[f.Frame];
                f.NextAt = Math.Max(f.NextAt + held, time);
            }
            if (f.Player is { NaturalVideoWidth: > 0 } player)
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) dc.DrawVideo(player, new Rect(0, 0, SceneWidth, SceneHeight));
                var now = new RenderTargetBitmap(SceneWidth, SceneHeight, 96, 96, PixelFormats.Pbgra32);
                now.Render(visual);
                Show(f, now);
            }
        }
        _time = time;
        DrawScene();
    }

    private double _time;

    private void DrawScene()
    {
        _drawAsked = false;
        if (_films.Count == 0) return;
        _buffer ??= new byte[SceneWidth * SceneHeight * 4];
        WallpaperScene.Draw(_films.Select(f => f.Sheet).ToList(), _over, _mouseX, _mouseY, _time, _buffer, SceneWidth, SceneHeight);
        _canvas ??= new WriteableBitmap(SceneWidth, SceneHeight, 96, 96, PixelFormats.Bgra32, null);
        _canvas.WritePixels(new Int32Rect(0, 0, SceneWidth, SceneHeight), _buffer, SceneWidth * 4, 0);
        if (!ReferenceEquals(_image.Source, _canvas)) _image.Source = _canvas;
    }

    /// <summary>The mouse at a place of the screen, 0 to 1 across and up: what goes with it is drawn there.</summary>
    internal void MouseAt(double x, double y)
    {
        (_mouseX, _mouseY) = (x, y);
        if (_films.All(f => f.Sheet.Move == 0) || _timer is { IsEnabled: true } || _drawAsked) return;
        _drawAsked = true;
        // Once for however many moves came meanwhile.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(DrawScene));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_films.Count == 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        var at = e.GetPosition(this);
        MouseAt(at.X / ActualWidth, 1 - at.Y / ActualHeight);
    }

    /// <summary>The mouse away from it: the desktop as it is with the mouse in the middle.</summary>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        MouseAt(0.5, 0.5);
    }
}
