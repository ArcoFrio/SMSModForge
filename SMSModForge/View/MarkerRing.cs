using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SMSModForge.Services;

namespace SMSModForge.View;

/// <summary>
/// The marker (2.0.0, the light table): what is selected is outlined in the theme's accent, the line tracing its own
/// edge - a row's strip, a tab, a choice - round its corners as they are rounded (Classic) or square (EX, where it
/// glows). A selection in a list that has the keyboard is outlined firmly; one whose list has not, thinly and dimmer.
/// It was a loose loop drawn round the selection by hand for a day (the sketch Arco picked), then an oval; Arco did
/// not like it ("can we make it an outline of the current selection instead of a loose circle?", 2026-12-09).
/// <para/>
/// When a person selects something the outline draws itself round it, about a fifth of a second; a row selected by
/// the editor (a list scrolled, a page built) is simply outlined. Still with <see cref="Motion.Enabled"/> off.
/// <para/>
/// Drawn in <see cref="OnRender"/> from points worked out once per size: nothing laid out, one line per selected row,
/// nothing at all on the rest. Place it over exactly what it outlines: the line is drawn just inside its bounds.
/// </summary>
public sealed class MarkerRing : FrameworkElement
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool), typeof(MarkerRing),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((MarkerRing)d).OnIsOn((bool)e.NewValue)));

    /// <summary>Whether it is circled at all.</summary>
    public bool IsOn { get => (bool)GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(MarkerRing), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Firm while what it is in has the keyboard; thin and dimmer after.</summary>
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(MarkerRing), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The marker (Theme.Marker).</summary>
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public static readonly DependencyProperty CutProperty = DependencyProperty.Register(
        nameof(Cut), typeof(double), typeof(MarkerRing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Corners cut this deep, for a selection whose corners are cut; 0 for one whose are not.</summary>
    public double Cut { get => (double)GetValue(CutProperty); set => SetValue(CutProperty, value); }

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(MarkerRing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>How round the selection's corners are (Theme.RingRadius: the theme's small corner in Classic, 0 in
    /// EX), so the outline follows them.</summary>
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(MarkerRing), new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The firm ring's line. The dim one (a selection in a list that does not have the keyboard) is drawn at
    /// six tenths of it, and never under one pixel.</summary>
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    public static readonly DependencyProperty DrawnProperty = DependencyProperty.Register(
        nameof(Drawn), typeof(double), typeof(MarkerRing), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>How much of the loop is drawn, 0-1: 1 at rest, moving only as the ring draws itself in.</summary>
    public double Drawn { get => (double)GetValue(DrawnProperty); set => SetValue(DrawnProperty, value); }

    public MarkerRing()
    {
        IsHitTestVisible = false;
        Focusable = false;
        SnapsToDevicePixels = false;
    }

    private void OnIsOn(bool on)
    {
        if (!on || !Motion.Enabled || !IsLoaded)
        {
            BeginAnimation(DrawnProperty, null);
            return;
        }
        if (!Motions.Acted(this))
        {
            BeginAnimation(DrawnProperty, null);
            // A tab chooses itself as the keyboard comes to it, a moment before it holds it: one act of the person's,
            // the arrow key that moved along the tabs, so the ring draws in once the keyboard has arrived. Chosen by
            // the editor (an undo marking a row), nothing takes the keyboard and the ring is simply there.
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (IsOn && IsLoaded && Motions.Acted(this)) DrawIn();
            }));
            return;
        }
        DrawIn();
    }

    private void DrawIn()
    {
        var ms = TimeSpan.FromMilliseconds(180 * Motions.SlowForTests);
        BeginAnimation(DrawnProperty, new DoubleAnimation(0, 1, new Duration(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop,
        });
    }

    // ── The outline ─────────────────────────────────────────────────────
    private Size _madeFor;
    private double _madeCut = -1, _madeRadius = -1, _madeThickness = -1;
    private Point[] _points = Array.Empty<Point>();
    private double[] _along = Array.Empty<double>();

    protected override void OnRender(DrawingContext dc)
    {
        if (!IsOn || Stroke == null || ActualWidth < 4 || ActualHeight < 4) return;
        double thick = IsActive ? Thickness : Math.Max(1, Thickness * 0.6);
        var size = new Size(ActualWidth, ActualHeight);
        if (size != _madeFor || Cut != _madeCut || Radius != _madeRadius || thick != _madeThickness)
        {
            _points = Outline(size, thick, Radius, Cut);
            _along = Lengths(_points);
            _madeFor = size; _madeCut = Cut; _madeRadius = Radius; _madeThickness = thick;
        }

        double drawn = Math.Clamp(Drawn, 0, 1);
        if (drawn <= 0 || _points.Length < 2) return;
        var pen = new Pen(Stroke, thick) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, LineJoin = PenLineJoin.Miter };
        pen.Freeze();
        if (!IsActive) dc.PushOpacity(0.6);
        dc.DrawGeometry(null, pen, Partial(_points, _along, drawn, closed: drawn >= 1));
        if (!IsActive) dc.Pop();
    }

    /// <summary>Points on a quarter of a corner's round: enough that a 3 px corner reads round.</summary>
    private const int CornerSteps = 6;

    /// <summary>
    /// The selection's edge, just inside its bounds (the line's centre half its width in), clockwise from the top
    /// left corner's end: its corners rounded by <paramref name="radius"/> less that half width, or cut
    /// <paramref name="cut"/> deep, or square. Closed: the last point is the first.
    /// </summary>
    internal static Point[] Outline(Size size, double thick, double radius, double cut)
    {
        double inset = thick / 2;
        double x0 = inset, y0 = inset, x1 = size.Width - inset, y1 = size.Height - inset;
        double room = Math.Max(0, Math.Min(x1 - x0, y1 - y0) / 2);
        var pts = new List<Point>();
        if (cut > 0)
        {
            double c = Math.Min(Math.Max(0, cut - inset), room);
            pts.AddRange(new[]
            {
                new Point(x0 + c, y0), new Point(x1 - c, y0), new Point(x1, y0 + c), new Point(x1, y1 - c),
                new Point(x1 - c, y1), new Point(x0 + c, y1), new Point(x0, y1 - c), new Point(x0, y0 + c),
            });
        }
        else
        {
            double r = Math.Min(Math.Max(0, radius - inset), room);
            // Each corner's centre, and the angle its quarter starts at (clockwise from the top left's end).
            var corners = new (double Cx, double Cy, double From)[]
            {
                (x1 - r, y0 + r, -Math.PI / 2), (x1 - r, y1 - r, 0), (x0 + r, y1 - r, Math.PI / 2), (x0 + r, y0 + r, Math.PI),
            };
            pts.Add(new Point(x0 + r, y0));
            foreach (var (cx, cy, from) in corners)
            {
                if (r <= 0) { pts.Add(new Point(cx, cy)); continue; }
                for (int k = 0; k <= CornerSteps; k++)
                {
                    double a = from + Math.PI / 2 * k / CornerSteps;
                    pts.Add(new Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
                }
            }
        }
        pts.Add(pts[0]);
        return pts.ToArray();
    }

    private static double[] Lengths(Point[] pts)
    {
        var along = new double[pts.Length];
        for (int i = 1; i < pts.Length; i++) along[i] = along[i - 1] + (pts[i] - pts[i - 1]).Length;
        return along;
    }

    /// <summary>The first <paramref name="fraction"/> of the outline's length; the whole of it closed, so its last
    /// corner is joined as the others are.</summary>
    private static StreamGeometry Partial(Point[] pts, double[] along, double fraction, bool closed)
    {
        double end = along[^1] * fraction;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(pts[0], false, closed);
            int last = closed ? pts.Length - 1 : pts.Length;
            for (int i = 1; i < last; i++)
            {
                if (closed || along[i] <= end) { ctx.LineTo(pts[i], true, true); continue; }
                double seg = along[i] - along[i - 1];
                double t = seg <= 0 ? 0 : (end - along[i - 1]) / seg;
                ctx.LineTo(pts[i - 1] + (pts[i] - pts[i - 1]) * t, true, true);
                break;
            }
        }
        g.Freeze();
        return g;
    }
}
