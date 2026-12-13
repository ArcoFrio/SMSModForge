using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SMSModForge.Localization;
using SMSModForge.Rendering;
using Path = System.IO.Path;

namespace SMSModForge.View.Controls;

/// <summary>
/// Preview for the Wallpapers tab: the game's PC desktop with the wallpaper on
/// it (2.0.0, Arco's visual round 2: "exactly how the desktop will look after
/// applying the wallpaper, so with the icons and whole overlay there (also
/// animated ...). Should also have toggle options") - its icons, its browser
/// bar, its spam ads and the screen's moving lines, each shown or not. The
/// picture fills the screen whatever its shape, stretched as the game does it
/// (<see cref="GameDesktop"/>). Sized 16:9 and large, since judging a wallpaper
/// is the whole point of looking at it.
/// <para/>
/// Follows the same code-only control pattern as <see cref="ScenePreview"/>.
/// </summary>
public sealed partial class WallpaperPreview : Grid
{
    // ── Dependency properties ──────────────────────────────────────────

    public static readonly DependencyProperty PackRootProperty =
        DependencyProperty.Register(nameof(PackRoot), typeof(string), typeof(WallpaperPreview),
            new PropertyMetadata(null, OnInputChanged));

    /// <summary>Absolute path to the pack folder on disk, or null if unsaved.</summary>
    public string? PackRoot
    {
        get => (string?)GetValue(PackRootProperty);
        set => SetValue(PackRootProperty, value);
    }

    public static readonly DependencyProperty SpritePathProperty =
        DependencyProperty.Register(nameof(SpritePath), typeof(string), typeof(WallpaperPreview),
            new PropertyMetadata("", OnInputChanged));

    /// <summary>Pack-relative path to the wallpaper PNG.</summary>
    public string SpritePath
    {
        get => (string)GetValue(SpritePathProperty);
        set => SetValue(SpritePathProperty, value);
    }

    public static readonly DependencyProperty GamePictureProperty =
        DependencyProperty.Register(nameof(GamePicture), typeof(string), typeof(WallpaperPreview),
            new PropertyMetadata(null, OnInputChanged));

    /// <summary>One of the game's wallpapers (<see cref="Model.GameWallpapers"/>, by its object's name), shown while there is
    /// no <see cref="SpritePath"/>: a change to it keeps its picture until it is given another.</summary>
    public string? GamePicture
    {
        get => (string?)GetValue(GamePictureProperty);
        set => SetValue(GamePictureProperty, value);
    }

    // What of the desktop is shown: the author's look at it, nothing of the pack's.

    private static DependencyProperty Part(string name, bool shown, PropertyChangedCallback changed)
        => DependencyProperty.Register(name, typeof(bool), typeof(WallpaperPreview),
            new FrameworkPropertyMetadata(shown, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, changed));

    public static readonly DependencyProperty IconsProperty = Part(nameof(Icons), true, OnInputChanged);
    public static readonly DependencyProperty BarProperty = Part(nameof(Bar), true, OnInputChanged);
    public static readonly DependencyProperty AdsProperty = Part(nameof(Ads), false, OnAdsChanged);
    public static readonly DependencyProperty LinesProperty = Part(nameof(Lines), true, (d, _) => ((WallpaperPreview)d).MoveLines());

    /// <summary>The desktop's icons.</summary>
    public bool Icons { get => (bool)GetValue(IconsProperty); set => SetValue(IconsProperty, value); }
    /// <summary>The browser bar along the top.</summary>
    public bool Bar { get => (bool)GetValue(BarProperty); set => SetValue(BarProperty, value); }
    /// <summary>Three of the game's spam ads, another three each time they are shown.</summary>
    public bool Ads { get => (bool)GetValue(AdsProperty); set => SetValue(AdsProperty, value); }
    /// <summary>The lines that run down the game's screen.</summary>
    public bool Lines { get => (bool)GetValue(LinesProperty); set => SetValue(LinesProperty, value); }

    private static readonly DependencyPropertyKey SizeNoteKey = DependencyProperty.RegisterReadOnly(
        nameof(SizeNote), typeof(string), typeof(WallpaperPreview), new PropertyMetadata(""));
    public static readonly DependencyProperty SizeNoteProperty = SizeNoteKey.DependencyProperty;

    /// <summary>The picture's size, and what the game does with it when that is not its own.</summary>
    public string SizeNote => (string)GetValue(SizeNoteProperty);

    private int _ads;

    private static void OnAdsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var preview = (WallpaperPreview)d;
        if ((bool)e.NewValue) preview._ads++;
        preview.Refresh();
    }

    // ── Visual children ────────────────────────────────────────────────

    private readonly Image _image = new()
    {
        // Over the whole screen, whatever its shape: the game stretches it.
        Stretch = Stretch.Fill,
    };

    /// <summary>The lines over the desktop: a tile of one, black at its top and nothing at its foot, moved down and
    /// repeated. Mixed by WPF in gamma, where the game mixes in linear light: the same darkening takes less black.</summary>
    private readonly Rectangle _lines = new() { IsHitTestVisible = false };
    private readonly TranslateTransform _fall = new();
    internal const double Tile = GameDesktop.LineHeight * FixedHeight / 1080;
    private readonly TextBlock _placeholder = new()
    {
        Foreground = PreviewMessage.Ink,
        Background = PreviewMessage.Chip,
        Padding = new Thickness(6, 3, 6, 4),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = 11,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(4),
    };
    /// <summary>Fixed display size — 16:9, matching the 1920×1080 source.
    /// Pinned like <see cref="ScenePreview.FixedSize"/>.</summary>
    public const double FixedWidth = 640;
    public const double FixedHeight = 360;

    public WallpaperPreview()
    {
        // A tooltip that outlived its owner sits over the one thing an
        // author is trying to look at. See ToolTipDismisser.
        View.ToolTipDismisser.KeepClearOf(this);
        // Its words are worked out as it draws: drawn again when the language
        // changes, so none is left in the old one.
        LocText.Follow(this, Refresh);

        Width = MinWidth = MaxWidth = FixedWidth;
        Height = MinHeight = MaxHeight = FixedHeight;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22));
        // Smoothed, not NearestNeighbor as the pixel-art scene frames use: this
        // is a downscale of a large photo-like image, where point sampling
        // would just alias. Said here rather than left to the default, since
        // the frame around it asks for nearest neighbour once it is enlarged.
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        PaintLines(Colors.Black, 1);
        IsVisibleChanged += (_, _) => { MoveLines(); RunOrRest(); };

        Children.Add(_image);
        Children.Add(_lines);
        Children.Add(_placeholder);
        Refresh();
    }

    /// <summary>The lines shown, and moving while the preview is on screen (still in a test).</summary>
    private void MoveLines()
    {
        _lines.Visibility = Lines && _image.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        if (_lines.Visibility != Visibility.Visible || !IsVisible || Services.TestMode.Active)
        {
            _fall.BeginAnimation(TranslateTransform.YProperty, null);
            return;
        }
        var fall = new DoubleAnimation(0, Tile, TimeSpan.FromSeconds(GameDesktop.LineHeight / GameDesktop.LineSpeed)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(fall, 30);
        _fall.BeginAnimation(TranslateTransform.YProperty, fall);
    }

    private static void OnInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((WallpaperPreview)d).Refresh();

    private void Refresh()
    {
        _drawn = (Wallpaper, Wallpaper?.Scene ?? 0);
        string picture = ShownPath;
        string? path = FileOf(PackRoot, picture);
        TakeTheLook();

        if (string.IsNullOrWhiteSpace(picture) && Model.GameWallpapers.Picture(ShownGamePicture) is { } games)
        {
            _read = default;   // the pack's picture that was here is not what is drawn now
            _picture = null;
            _sprite = games;
            if (!Moves(null)) _image.Source = Desktop();
            _image.Visibility = Visibility.Visible;
            _placeholder.Visibility = Visibility.Collapsed;
            SetValue(SizeNoteKey, "");
            MoveLines();
            return;
        }
        if (path == null)
        {
            ShowPlaceholder(string.IsNullOrEmpty(PackRoot)
                ? Loc.T("preview.wallpaper.saveAndSet")
                : Loc.T("preview.wallpaper.noImage"));
            return;
        }
        if (!File.Exists(path))
        {
            ShowPlaceholder(Loc.F("preview.wallpaper.missing", "path", path));
            return;
        }

        bool moving = Shared.MediaKinds.IsAnimated(picture);
        var img = Picture(path);
        if (img == null)
        {
            ShowPlaceholder(Shared.MediaKinds.KindOf(path) == Shared.MediaKinds.Video
                ? Loc.F("preview.scene.noDecoder", "file", Path.GetFileName(path))
                : Loc.F("preview.wallpaper.unreadable", "path", path));
            return;
        }

        _sprite ??= SpriteOf(img);
        if (!Moves(moving ? path : null)) _image.Source = Desktop() ?? img;
        _image.Visibility = Visibility.Visible;
        _placeholder.Visibility = Visibility.Collapsed;
        string size = $"{img.PixelWidth} × {img.PixelHeight}";
        bool own = img.PixelWidth == 1920 && img.PixelHeight == 1080, sameShape = Math.Abs(img.PixelWidth * 9.0 / (img.PixelHeight * 16.0) - 1) < 0.005;
        SetValue(SizeNoteKey, own ? size : Loc.F(sameShape ? "preview.wallpaper.otherSize" : "preview.wallpaper.otherShape", "size", size));
        MoveLines();
    }

    private static UiSprite SpriteOf(BitmapSource picture)
    {
        var straight = new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        straight.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        return new UiSprite(pixels, picture.PixelWidth, picture.PixelHeight);
    }

    private DesktopParts Parts => (Icons ? DesktopParts.Icons : 0) | (Bar ? DesktopParts.Bar : 0) | (Ads ? DesktopParts.Ads : 0);

    /// <summary>The picture on the game's desktop; null without the game's extracted interface.</summary>
    private BitmapSource? Desktop()
    {
        var drawn = GameDesktop.Render(_sprite!, Parts, _ads, out int w, out int h, look: _look);
        if (drawn == null || drawn.Length == 0) return null;
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, drawn, w * 4);
        bitmap.Freeze();
        return bitmap;
    }

    // The picture read, kept while it is the same file as it was: a part shown or hidden does not read it again.
    private (string Path, DateTime Written) _read;
    private BitmapSource? _picture;
    private UiSprite? _sprite;

    private BitmapSource? Picture(string path)
    {
        var file = (path, File.GetLastWriteTimeUtc(path));
        if (_picture != null && _read == file) return _picture;
        _read = file;
        _sprite = null;
        return _picture = Shared.MediaKinds.IsAnimated(path) ? FirstOf(path) : TryLoad(path);
    }

    /// <summary>The wallpaper's file, or null with no picture set or the pack not saved yet.</summary>
    internal static string? FileOf(string? root, string? spritePath)
        => string.IsNullOrWhiteSpace(spritePath) || string.IsNullOrEmpty(root) ? null : Path.Combine(root, spritePath);

    private void ShowPlaceholder(string message)
    {
        LetGoOfTheFilms();
        _image.Source = null;
        _image.Visibility = Visibility.Collapsed;
        _placeholder.Text = message;
        _placeholder.Visibility = Visibility.Visible;
        SetValue(SizeNoteKey, "");
        MoveLines();
    }

    /// <summary>
    /// Load a PNG into a frozen <see cref="BitmapImage"/> without holding the
    /// file open. Returns null on any I/O failure.
    /// </summary>
    private static BitmapImage? TryLoad(string path)
    {
        try
        {
            var img = new BitmapImage();
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = fs;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
