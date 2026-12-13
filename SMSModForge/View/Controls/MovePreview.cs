using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SMSModForge.Services;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>
/// Beside a Camera controls or an Animate action's fields: a box on a small screen doing what they say
/// (<see cref="MoveShow"/>). Every line that tells something is in the look's own text colour on its own surface, the
/// one pair every look and every custom one keeps readable; its accent only fills the box.
/// <para/>
/// It plays while it can be seen. With the editor's animations off, or Windows' own, only while the pointer is on it.
/// </summary>
public sealed class MovePreview : FrameworkElement
{
    private static DependencyProperty Colour(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(MovePreview),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty InkProperty = Colour("Ink"), FillProperty = Colour("Fill"), PaperProperty = Colour("Paper"),
                                               PastProperty = Colour("Past"), FaintProperty = Colour("Faint");

    private MoveShow? _show;
    private string _of = "";
    private bool _waiting, _playing, _inSight;
    private int _frames;
    private TimeSpan _last;

    /// <summary>What it plays now: for tests.</summary>
    internal MoveShow? Show => _show;

    public MovePreview()
    {
        Width = MoveShow.Wide;
        Height = MoveShow.High;
        Margin = new Thickness(12, 5, 4, 4);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Visibility = Visibility.Collapsed;
        ToolTipDismisser.KeepClearOf(this);
        SetResourceReference(InkProperty, "Theme.Text");
        SetResourceReference(FillProperty, "Theme.Accent");
        SetResourceReference(PaperProperty, "Theme.Surface");
        SetResourceReference(PastProperty, "Theme.SurfaceAlt");
        SetResourceReference(FaintProperty, "Theme.TextMuted");
        DataContextChanged += (_, e) =>
        {
            // Weakly: a row's template is made again far more often than the row is.
            if (e.OldValue is INotifyPropertyChanged was) PropertyChangedEventManager.RemoveHandler(was, OnRowChanged, "");
            if (e.NewValue is INotifyPropertyChanged now) PropertyChangedEventManager.AddHandler(now, OnRowChanged, "");
            Read();
        };
        Loaded += (_, _) => Play();
        Unloaded += (_, _) => Play();
        IsVisibleChanged += (_, _) => Play();
        MouseEnter += (_, _) => Play();
        MouseLeave += (_, _) => Play();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_waiting) return;
        _waiting = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { _waiting = false; Read(); }));
    }

    /// <summary>From the start again when what it does has changed, and only then.</summary>
    private void Read()
    {
        var action = (DataContext as NodeActionViewModel)?.Model;
        string of = action == null || !MoveShow.Shows(action.Type) ? ""
                  : action.Type + "\n" + string.Join("\n", action.Params.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));
        if (of == _of) return;
        _of = of;
        _show = of.Length == 0 ? null : new MoveShow(action!);
        Visibility = _show == null ? Visibility.Collapsed : Visibility.Visible;
        if (TestMode.Active) _show?.Advance(0.8);   // a still of it, for a picture
        InvalidateVisual();
        Play();
    }

    private void Play()
    {
        bool on = _show != null && IsLoaded && IsVisible && (Motion.Enabled || IsMouseOver && !TestMode.Active);
        if (on == _playing) return;
        _playing = on;
        _last = TimeSpan.Zero;
        _frames = 0;
        if (on) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        double seconds = _last == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.1, (now - _last).TotalSeconds);
        _last = now;
        // Scrolled out of sight it waits: a long list of them costs nothing. Where it is is looked up now and then.
        if (_frames++ % 15 == 0) _inSight = InSight();
        if (!_inSight) return;
        _show?.Advance(seconds);
        InvalidateVisual();
    }

    private bool InSight()
    {
        for (DependencyObject? at = VisualTreeHelper.GetParent(this); at != null; at = VisualTreeHelper.GetParent(at))
            if (at is ScrollContentPresenter page)
            {
                var here = TransformToAncestor(page).TransformBounds(new Rect(RenderSize));
                if (!here.IntersectsWith(new Rect(page.RenderSize))) return false;
            }
        return true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_show is not { } show) return;
        Brush ink = (Brush)GetValue(InkProperty), fill = (Brush)GetValue(FillProperty), paper = (Brush)GetValue(PaperProperty),
              past = (Brush)GetValue(PastProperty), faint = (Brush)GetValue(FaintProperty);
        var screen = new Rect(0, 0, MoveShow.Wide, MoveShow.High);
        var edge = new RectangleGeometry(screen, 4, 4);
        dc.PushClip(edge);
        dc.DrawRectangle(show.IsCamera ? past : paper, null, screen);
        if (show.IsCamera)
        {
            // A small picture that cannot be mistaken for its other side: ground, the box, something up on the left.
            dc.PushTransform(new MatrixTransform(show.Picture));
            dc.DrawRectangle(paper, new Pen(ink, 1.5), screen);
            double ground = MoveShow.Box.Bottom;
            dc.DrawLine(new Pen(faint, 1.5), new Point(0, ground), new Point(MoveShow.Wide, ground));
            dc.DrawEllipse(null, new Pen(ink, 1.5), new Point(30, 24), 8, 8);
            DrawBox(dc, ink, fill, paper);
            dc.Pop();
            double bars = show.Bars;
            if (bars > 0)
            {
                // Black in every look, with a line where it ends: black is all there is to see of it in a dark one.
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, MoveShow.Wide, bars));
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, MoveShow.High - bars, MoveShow.Wide, bars));
                dc.DrawLine(new Pen(ink, 1.5), new Point(0, bars), new Point(MoveShow.Wide, bars));
                dc.DrawLine(new Pen(ink, 1.5), new Point(0, MoveShow.High - bars), new Point(MoveShow.Wide, MoveShow.High - bars));
            }
        }
        else
        {
            // Where it was, so that a small movement is seen against it.
            var was = Rect.Offset(MoveShow.Box, show.From);
            dc.DrawRoundedRectangle(null, new Pen(faint, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }, was, 3, 3);
            dc.PushOpacity(show.Shown);
            dc.PushTransform(new MatrixTransform(show.OfBox));
            var (colour, much) = show.Coloured;
            if (much > 0 && fill is SolidColorBrush own) fill = new SolidColorBrush(ThemeManager.Blend(own.Color, colour, much));
            DrawBox(dc, ink, fill, paper);
            dc.Pop();
            dc.Pop();
        }
        dc.Pop();
        dc.DrawGeometry(null, new Pen(faint, 1), edge);
    }

    /// <summary>The box, with a mark in one corner: which way up it is, and which way round.</summary>
    private static void DrawBox(DrawingContext dc, Brush ink, Brush fill, Brush paper)
    {
        dc.DrawRoundedRectangle(fill, new Pen(ink, 2), MoveShow.Box, 3, 3);
        dc.DrawEllipse(paper, new Pen(ink, 1.5), new Point(MoveShow.Box.Left + 8, MoveShow.Box.Top + 9), 3.5, 3.5);
    }
}

/// <summary>An action's fields with their small preview to the right of them, or under them where there is no room.</summary>
public sealed class FieldsWithPreview : Panel
{
    private const double LeastFields = 340, MostFields = 580;

    private static bool Beside(double room, UIElement preview) => preview.Visibility != Visibility.Collapsed && room >= LeastFields + preview.DesiredSize.Width;

    private static double FieldsWide(double room, UIElement preview) => Math.Min(MostFields, room - preview.DesiredSize.Width);

    protected override Size MeasureOverride(Size room)
    {
        UIElement fields = InternalChildren[0], preview = InternalChildren[1];
        preview.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (!double.IsInfinity(room.Width) && Beside(room.Width, preview))
        {
            double wide = FieldsWide(room.Width, preview);
            fields.Measure(new Size(wide, double.PositiveInfinity));
            return new Size(wide + preview.DesiredSize.Width, Math.Max(fields.DesiredSize.Height, preview.DesiredSize.Height));
        }
        fields.Measure(new Size(room.Width, double.PositiveInfinity));
        return new Size(Math.Max(fields.DesiredSize.Width, preview.DesiredSize.Width), fields.DesiredSize.Height + preview.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        UIElement fields = InternalChildren[0], preview = InternalChildren[1];
        if (Beside(size.Width, preview))
        {
            double wide = FieldsWide(size.Width, preview);
            fields.Arrange(new Rect(0, 0, wide, size.Height));
            preview.Arrange(new Rect(wide, 0, preview.DesiredSize.Width, preview.DesiredSize.Height));
        }
        else
        {
            fields.Arrange(new Rect(0, 0, size.Width, fields.DesiredSize.Height));
            preview.Arrange(new Rect(0, fields.DesiredSize.Height, preview.DesiredSize.Width, preview.DesiredSize.Height));
        }
        return size;
    }
}
