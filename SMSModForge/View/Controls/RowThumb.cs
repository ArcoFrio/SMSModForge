using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SMSModForge.View.Controls;

/// <summary>
/// The little square picture at the head of a record's strip in a list (2.0.0, the sketch Arco picked): the top of
/// the record's art filling the square, a bust's face and shoulders. A record with no art of the pack's own (one of
/// the game's characters, say) shows the first letter of its name, muted on a plain tint - never in the accent, which is
/// the marker's - and never a message:
/// the square is too small to say anything in.
/// <para/>
/// Decoded small, away from the window, and remembered (<see cref="Thumbnails"/>), as <see cref="ArtThumb"/> is.
/// </summary>
public sealed class RowThumb : Border
{
    public static readonly DependencyProperty PackRootProperty =
        DependencyProperty.Register(nameof(PackRoot), typeof(string), typeof(RowThumb),
            new PropertyMetadata(null, OnInputChanged));

    public string? PackRoot
    {
        get => (string?)GetValue(PackRootProperty);
        set => SetValue(PackRootProperty, value);
    }

    public static readonly DependencyProperty SpriteProperty =
        DependencyProperty.Register(nameof(Sprite), typeof(string), typeof(RowThumb),
            new PropertyMetadata(null, OnInputChanged));

    public string? Sprite
    {
        get => (string?)GetValue(SpriteProperty);
        set => SetValue(SpriteProperty, value);
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(RowThumb),
            new PropertyMetadata(null, OnTitleChanged));

    /// <summary>The record's name, whose first letter stands in when it has no picture.</summary>
    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Pixels the picture is decoded to on its longer side: a bust is tall, and the square is filled by
    /// its width, so this is several times the square.</summary>
    private const int Side = 192;

    private readonly TextBlock _letter = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = FontWeights.SemiBold,
        FontSize = 11,
    };

    private int _asked;

    public RowThumb()
    {
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        Child = _letter;
        SetResourceReference(WidthProperty, "Theme.RowThumb");
        SetResourceReference(HeightProperty, "Theme.RowThumb");
        SetResourceReference(BackgroundProperty, "Theme.Hover");
        _letter.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        Margin = new Thickness(0, 0, 8, 0);
        VerticalAlignment = VerticalAlignment.Center;
        Refresh();
    }

    private static void OnInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((RowThumb)d).Refresh();

    private static void OnTitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var thumb = (RowThumb)d;
        string title = (e.NewValue as string ?? "").Trim();
        thumb._letter.Text = title.Length > 0 ? char.ToUpperInvariant(title[0]).ToString() : "";
    }

    private void Refresh()
    {
        int asked = ++_asked;
        string sprite = Sprite ?? "";
        string? path = string.IsNullOrWhiteSpace(sprite) ? null
                     : Shared.PackPaths.IsFullPath(sprite) ? sprite
                     : string.IsNullOrEmpty(PackRoot) ? null
                     : Path.Combine(PackRoot, sprite.Replace('/', Path.DirectorySeparatorChar));
        if (path == null || !File.Exists(path)) { Show(null); return; }
        if (Thumbnails.TryCached(path, Side, out var hit)) { Show(hit); return; }

        Show(null);
        Task.Run(() => Thumbnails.Load(path, Side)).ContinueWith(t =>
            Dispatcher.InvokeAsync(() =>
            {
                if (asked == _asked) Show(t.Result);
            }), TaskScheduler.Default);
    }

    private void Show(ImageSource? picture)
    {
        if (picture == null)
        {
            SetResourceReference(BackgroundProperty, "Theme.Hover");
            _letter.Visibility = Visibility.Visible;
            return;
        }
        var brush = new ImageBrush(picture) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        Background = brush;
        _letter.Visibility = Visibility.Collapsed;
    }
}
