using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SMSModForge.Rendering;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>How much of a bust a <see cref="BustThumb"/> shows.</summary>
public enum BustFraming
{
    /// <summary>Head and shoulders, four wide to three high.</summary>
    HeadAndShoulders,

    /// <summary>From over the head to about the waist, three wide to four high: a character's row.</summary>
    Figure,

    /// <summary>From over the head to just under the hips, three wide to four high: an outfit's row.</summary>
    ToTheHips,
}

/// <summary>
/// The picture at the head of a character's or an outfit's row in the Characters list (2.0.0, Arco: the previews
/// "look way too small. Can we have them be only bust up"; outfits "should show a lot more than just the bust up
/// shots"; then "the outfit preview to show just slightly below hip level, and the person preview to be what the
/// outfit preview currently is"). The rows' height is the look's <c>Theme.PictureRowBase</c> times
/// <c>Theme.PictureScale</c>, the slider over the list (<see cref="ListPictures"/>); the picture fills it, as wide as
/// its framing makes it, its sides fading out where a wide bust (Bigfoot's) is cut.
/// <para/>
/// Cut from the bust the character or outfit wears - the pack's own art or the game's, which the editor carries
/// (<see cref="VanillaArtResolver"/>): the game's characters' rows were a letter on a tint until 2.0.0, the strip
/// reading only files in the pack's folder (Arco: "Is there a specific reason for the vanilla character previews to
/// not show?"). Cut away from the window and remembered (<see cref="CharacterFace"/>); a row is only cut when it is
/// drawn, so a closed group or a character whose outfits are folded costs nothing.
/// </summary>
public sealed class BustThumb : Border
{
    public static readonly DependencyProperty CharacterProperty =
        DependencyProperty.Register(nameof(Character), typeof(CharacterViewModel), typeof(BustThumb),
            new PropertyMetadata(null, OnInputChanged));

    public CharacterViewModel? Character
    {
        get => (CharacterViewModel?)GetValue(CharacterProperty);
        set => SetValue(CharacterProperty, value);
    }

    /// <summary>The outfit to show; none for the one the character enters in.</summary>
    public static readonly DependencyProperty OutfitProperty =
        DependencyProperty.Register(nameof(Outfit), typeof(OutfitViewModel), typeof(BustThumb),
            new PropertyMetadata(null, OnInputChanged));

    public OutfitViewModel? Outfit
    {
        get => (OutfitViewModel?)GetValue(OutfitProperty);
        set => SetValue(OutfitProperty, value);
    }

    /// <summary>The window's model, which knows the pack and where it is.</summary>
    public static readonly DependencyProperty MainProperty =
        DependencyProperty.Register(nameof(Main), typeof(MainViewModel), typeof(BustThumb),
            new PropertyMetadata(null, OnInputChanged));

    public MainViewModel? Main
    {
        get => (MainViewModel?)GetValue(MainProperty);
        set => SetValue(MainProperty, value);
    }

    /// <summary>Anything that changes which picture this is (the outfit worn, its art's path): bound to the row's
    /// <c>RowBustKey</c>, so the picture is cut again when it changes.</summary>
    public static readonly DependencyProperty VersionProperty =
        DependencyProperty.Register(nameof(Version), typeof(string), typeof(BustThumb),
            new PropertyMetadata(null, OnInputChanged));

    public string? Version
    {
        get => (string?)GetValue(VersionProperty);
        set => SetValue(VersionProperty, value);
    }

    public static readonly DependencyProperty FramingProperty =
        DependencyProperty.Register(nameof(Framing), typeof(BustFraming), typeof(BustThumb),
            new PropertyMetadata(BustFraming.HeadAndShoulders, OnFramingChanged));

    public BustFraming Framing
    {
        get => (BustFraming)GetValue(FramingProperty);
        set => SetValue(FramingProperty, value);
    }

    /// <summary>The row's name, whose first letter stands in when there is no bust to show (a voice).</summary>
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(BustThumb),
            new PropertyMetadata(null, OnTitleChanged));

    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    private readonly TextBlock _letter = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = FontWeights.SemiBold,
    };

    private int _asked;

    /// <summary>Pictures shown so far, for the tests: one more each time a cut lands on a row.</summary>
    internal static int ShownCount;

    /// <summary>Cuts asked for and not yet back, for the tests' wait for idle.</summary>
    internal static int Pending;

    public BustThumb()
    {
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        Child = _letter;
        SetResourceReference(RowBaseProperty, "Theme.PictureRowBase");
        SetResourceReference(RowScaleProperty, ListPictures.ScaleKey);
        SetResourceReference(BackgroundProperty, "Theme.Hover");
        _letter.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        VerticalAlignment = VerticalAlignment.Stretch;
        SizeChanged += (_, _) => FitWidth();
        Refresh();
    }

    private static void OnInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((BustThumb)d).Refresh();

    // The look's row at 1x and the slider's scale, read from the resources: the height is the one times the other.
    private static readonly DependencyProperty RowBaseProperty = DependencyProperty.Register(
        "RowBase", typeof(object), typeof(BustThumb), new PropertyMetadata(null, OnRowSizeChanged));
    private static readonly DependencyProperty RowScaleProperty = DependencyProperty.Register(
        "RowScale", typeof(object), typeof(BustThumb), new PropertyMetadata(null, OnRowSizeChanged));

    private static void OnRowSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var thumb = (BustThumb)d;
        double row = thumb.GetValue(RowBaseProperty) is double b ? b : 32;
        double scale = thumb.GetValue(RowScaleProperty) is double k ? k : 2;
        thumb.Height = System.Math.Round(row * scale);
    }

    /// <summary>The sides of a picture, faded out: a bust wider than its box (Bigfoot's) is cut there, and a hard
    /// edge read as a frame (2.0.0, Arco: "we can add some horizontal fade, for characters like bigfoot that have a
    /// wider frame"). Busts narrower than the box are drawn clear of it and lose nothing.</summary>
    private static readonly Brush SideFade = MakeSideFade();

    private static Brush MakeSideFade()
    {
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        fade.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        fade.GradientStops.Add(new GradientStop(Colors.Black, 0.16));
        fade.GradientStops.Add(new GradientStop(Colors.Black, 0.84));
        fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        fade.Freeze();
        return fade;
    }

    private static void OnFramingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var thumb = (BustThumb)d;
        thumb.FitWidth();
        thumb.Refresh();
    }

    private static void OnTitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var thumb = (BustThumb)d;
        string title = (e.NewValue as string ?? "").Trim();
        thumb._letter.Text = title.Length > 0 ? char.ToUpperInvariant(title[0]).ToString() : "";
    }

    /// <summary>As wide as the framing makes a picture as high as the row.</summary>
    private void FitWidth()
    {
        double high = double.IsNaN(Height) ? ActualHeight : Height;
        if (high <= 0) return;
        Width = Framing switch
        {
            BustFraming.Figure => high * CharacterFace.FigureWidth / CharacterFace.FigureHeight,
            BustFraming.ToTheHips => high * CharacterFace.HipsWidth / CharacterFace.HipsHeight,
            _ => high * CharacterFace.BustWidth / CharacterFace.BustHeight,
        };
        _letter.FontSize = System.Math.Max(10, high * 0.4);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == HeightProperty) FitWidth();
    }

    private void Refresh()
    {
        int asked = ++_asked;
        var files = Character != null && Main != null ? Main.BustFilesFor(Character, Outfit) : null;
        if (files is not { } f) { Show(null); return; }

        var framing = Framing;
        Show(null);
        System.Threading.Interlocked.Increment(ref Pending);
        Task.Run(() => framing switch
            {
                BustFraming.Figure => CharacterFace.Figure(f.Base, f.Blink),
                BustFraming.ToTheHips => CharacterFace.ToTheHips(f.Base, f.Blink),
                _ => CharacterFace.HeadAndShoulders(f.Base, f.Blink),
            })
            .ContinueWith(t => Dispatcher.InvokeAsync(() =>
            {
                System.Threading.Interlocked.Decrement(ref Pending);
                if (asked == _asked) Show(t.Result);
            }), TaskScheduler.Default);
    }

    private void Show(ImageSource? picture)
    {
        if (picture == null)
        {
            SetResourceReference(BackgroundProperty, "Theme.Hover");
            OpacityMask = null;
            _letter.Visibility = Visibility.Visible;
            return;
        }
        var brush = new ImageBrush(picture) { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        Background = brush;
        OpacityMask = SideFade;
        _letter.Visibility = Visibility.Collapsed;
        ShownCount++;
    }
}
