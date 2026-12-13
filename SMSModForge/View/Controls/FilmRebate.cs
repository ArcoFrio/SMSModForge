using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SMSModForge.Services;

namespace SMSModForge.View.Controls;

/// <summary>
/// A preview in black film rebate, edge print above and below it (2.0.0, the light table; the finish review: the
/// rebate was four pixels round the picture and said nothing). Above, what the picture is: the place it is drawn in,
/// what is drawn, and the face. Below, how: its size, the zoom it is shown at, the quality. Printed as a film's edge
/// is, in the theme's edge print on its rebate with the rebate's grain - the one place grain shows (Arco,
/// 2026-12-09).
/// <para/>
/// The frame rate stays where Options ▸ Show preview frame rate puts it, on the picture: off unless asked for (the
/// author, 1.9.1), so not printed here.
/// <para/>
/// Its child is the preview (a <see cref="PreviewFrame"/>, which it reads the size and zoom from); the strips take
/// their height out of what it is given, so a preview fitted to its room still fits with them.
/// </summary>
public sealed class FilmRebate : Decorator
{
    /// <summary>Each strip's height.</summary>
    public const double Strip = 17;

    private const double EdgeSize = 10;

    public FilmRebate()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        SetResourceReference(FillProperty, ThemeManager.KeyRebateFill);
        SetResourceReference(InkProperty, ThemeManager.KeyRebateText);
        SetResourceReference(EdgeFontProperty, ThemeManager.KeyEdgeFont);
        // The quality and the backdrop are one setting each for every preview, marked on their presets: printed
        // again when either moves. Weakly, so a window closed is not held by the presets.
        foreach (var preset in PreviewQualityManager.All)
            PropertyChangedEventManager.AddHandler(preset, OnPreset, nameof(PreviewQualityDef.IsCurrent));
        foreach (var backdrop in PreviewBackdropManager.All)
            PropertyChangedEventManager.AddHandler(backdrop, OnPreset, nameof(PreviewBackdropDef.IsCurrent));
    }

    /// <summary>Printed again on its own thread: the presets are everyone's, and a preset moved from another thread
    /// (a test's, while a window of an earlier test still stood) threw from here.</summary>
    private void OnPreset(object? sender, PropertyChangedEventArgs e)
    {
        if (CheckAccess()) InvalidateVisual();
        else Dispatcher.BeginInvoke(new Action(InvalidateVisual));
    }

    // ── What it prints ──────────────────────────────────────────────────

    public static readonly DependencyProperty SubjectProperty = DependencyProperty.Register(
        nameof(Subject), typeof(string), typeof(FilmRebate), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>What is drawn: the outfit, the NPC.</summary>
    public string? Subject { get => (string?)GetValue(SubjectProperty); set => SetValue(SubjectProperty, value); }

    public static readonly DependencyProperty DetailProperty = DependencyProperty.Register(
        nameof(Detail), typeof(string), typeof(FilmRebate), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>After it: the face shown.</summary>
    public string? Detail { get => (string?)GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    // ── How it prints (the theme's) ─────────────────────────────────────

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(FilmRebate), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        nameof(Ink), typeof(Brush), typeof(FilmRebate), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Ink { get => (Brush?)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    public static readonly DependencyProperty EdgeFontProperty = DependencyProperty.Register(
        nameof(EdgeFont), typeof(FontFamily), typeof(FilmRebate), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public FontFamily? EdgeFont { get => (FontFamily?)GetValue(EdgeFontProperty); set => SetValue(EdgeFontProperty, value); }

    // ── The two lines ───────────────────────────────────────────────────

    private const string Apart = "  ·  ";

    /// <summary>The line above: the backdrop, what is drawn, the face.</summary>
    internal string TopLine
        => string.Join(Apart, new[] { PreviewBackdropManager.Current.DisplayName, Subject, Detail }.Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>The line below: the picture's size, the zoom it is shown at, the quality.</summary>
    internal string BottomLine
    {
        get
        {
            var parts = new System.Collections.Generic.List<string>(3);
            if (Child is PreviewFrame frame && frame.Preview is FrameworkElement shown)
            {
                // The picture itself, inside the rebate's own few pixels round it.
                var picture = shown is Border { Child: FrameworkElement inner } ? inner : shown;
                if (picture.ActualWidth > 0 && picture.ActualHeight > 0)
                    parts.Add(Math.Round(picture.ActualWidth).ToString(CultureInfo.CurrentCulture) + "×"
                              + Math.Round(picture.ActualHeight).ToString(CultureInfo.CurrentCulture));
                parts.Add("×" + frame.ShownScale.ToString("0.##", CultureInfo.CurrentCulture));
            }
            parts.Add(PreviewQualityManager.Current.DisplayName);
            return string.Join(Apart, parts);
        }
    }

    // ── Layout ──────────────────────────────────────────────────────────

    protected override Size MeasureOverride(Size available)
    {
        var child = Child;
        if (child == null) return new Size(0, Strip * 2);
        child.Measure(new Size(available.Width, Math.Max(0, available.Height - Strip * 2)));
        return new Size(child.DesiredSize.Width, child.DesiredSize.Height + Strip * 2);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Child?.Arrange(new Rect(0, Strip, final.Width, Math.Max(0, final.Height - Strip * 2)));
        // The size and zoom printed under it are worked out as it is laid out.
        InvalidateVisual();
        return final;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        if (Fill != null) dc.DrawRectangle(Fill, null, new Rect(0, 0, w, h));
        if (Ink == null) return;
        var typeface = new Typeface(EdgeFont ?? new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Print(dc, TopLine, 0, w, typeface, dpi);
        Print(dc, BottomLine, h - Strip, w, typeface, dpi);
    }

    private void Print(DrawingContext dc, string line, double top, double width, Typeface typeface, double dpi)
    {
        if (line.Length == 0 || width < 24) return;
        var text = new FormattedText(line, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, EdgeSize, Ink, dpi)
        {
            MaxTextWidth = width - 12,
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        dc.DrawText(text, new Point(6, top + Math.Round((Strip - text.Height) / 2)));
    }
}
