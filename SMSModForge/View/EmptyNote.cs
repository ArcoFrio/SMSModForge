using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace SMSModForge.View;

/// <summary>
/// What an empty text box means, written faintly where its words would be (2.0.0, Arco's visual round: "Wet
/// particles' Tint has no default - confusing"). Gone as soon as the box has a word or the keyboard. Nothing is
/// written into the box: a blank stays a blank. The text box's counterpart of <see cref="TokenNote.WhenEmptyProperty"/>.
/// Set on a dropdown that can be typed in, its template hands it to the box inside (PART_EditableTextBox, both looks).
/// </summary>
public static class EmptyNote
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(EmptyNote), new PropertyMetadata(null, OnText));

    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);

    private static readonly DependencyProperty AdornerProperty = DependencyProperty.RegisterAttached(
        "Adorner", typeof(NoteAdorner), typeof(EmptyNote), new PropertyMetadata(null));

    /// <summary>Where the note was last drawn, in the box's coordinates; empty when it was not (for tests).</summary>
    internal static Rect DrawnOn(TextBox box) => box.GetValue(AdornerProperty) is NoteAdorner a ? a.Drawn : Rect.Empty;

    private static void OnText(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        if (e.OldValue == null)
        {
            box.Loaded += Attach;
            box.Unloaded += Detach;
            if (box.IsLoaded) Attach(box, null!);
        }
        ((Adorner?)box.GetValue(AdornerProperty))?.InvalidateVisual();
    }

    private static void Attach(object sender, RoutedEventArgs e)
    {
        var box = (TextBox)sender;
        if (box.GetValue(AdornerProperty) != null) return;
        var layer = AdornerLayer.GetAdornerLayer(box);
        if (layer == null) return;
        var adorner = new NoteAdorner(box);
        layer.Add(adorner);
        box.SetValue(AdornerProperty, adorner);
        box.TextChanged += Redraw;
        box.IsKeyboardFocusWithinChanged += Redraw;
        box.SizeChanged += Redraw;
        box.IsVisibleChanged += Redraw;
    }

    private static void Detach(object sender, RoutedEventArgs e)
    {
        var box = (TextBox)sender;
        if (box.GetValue(AdornerProperty) is not NoteAdorner adorner) return;
        AdornerLayer.GetAdornerLayer(box)?.Remove(adorner);
        box.ClearValue(AdornerProperty);
        box.TextChanged -= Redraw;
        box.IsKeyboardFocusWithinChanged -= Redraw;
        box.SizeChanged -= Redraw;
        box.IsVisibleChanged -= Redraw;
    }

    private static void Redraw(object sender, EventArgs e)
        => ((Adorner?)((TextBox)sender).GetValue(AdornerProperty))?.InvalidateVisual();

    private static void Redraw(object sender, DependencyPropertyChangedEventArgs e) => Redraw(sender, EventArgs.Empty);

    private sealed class NoteAdorner : Adorner
    {
        public NoteAdorner(TextBox box) : base(box) { IsHitTestVisible = false; }

        public Rect Drawn { get; private set; } = Rect.Empty;

        protected override void OnRender(DrawingContext dc)
        {
            Drawn = Rect.Empty;
            var box = (TextBox)AdornedElement;
            string note = GetText(box) ?? "";
            if (note.Length == 0 || box.Text.Length > 0 || box.IsKeyboardFocusWithin || !box.IsVisible || box.ActualWidth <= 0) return;
            // Where the box would start its words, as it lays them out.
            Rect caret = box.GetRectFromCharacterIndex(0);
            double left = caret.IsEmpty ? box.Padding.Left + box.BorderThickness.Left + 2 : caret.Left;
            double room = box.ActualWidth - left - box.Padding.Right - box.BorderThickness.Right - 2;
            if (room < 12) return;
            var face = new Typeface(box.FontFamily, FontStyles.Italic, FontWeights.Normal, box.FontStretch);
            var ink = box.TryFindResource("Theme.TextMuted") as Brush ?? Brushes.Gray;
            var text = new FormattedText(note, CultureInfo.CurrentUICulture, box.FlowDirection, face, box.FontSize * 0.92,
                                         ink, VisualTreeHelper.GetDpi(box).PixelsPerDip)
            {
                MaxTextWidth = room, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
            };
            var at = new Point(left, (box.ActualHeight - text.Height) / 2);
            dc.DrawText(text, at);
            Drawn = new Rect(at, new Size(Math.Min(text.WidthIncludingTrailingWhitespace, room), text.Height));
        }
    }
}
