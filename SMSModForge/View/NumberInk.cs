using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace SMSModForge.View;

/// <summary>
/// A line whose figures are printed as the film's edge is (2.0.0, the sketch Arco picked): "Character · 3 outfits ·
/// 14 expressions" with the 3 and the 14 in the edge print's ink and type. Set <c>view:NumberInk.Text</c> on a
/// TextBlock in place of its Text; the words keep the block's own colour, in whatever order a language puts them.
/// </summary>
public static class NumberInk
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached("Text", typeof(string), typeof(NumberInk),
            new PropertyMetadata(null, OnTextChanged));

    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);

    private static readonly Regex Figures = new(@"\d+(?:[.,]\d+)*", RegexOptions.Compiled);

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block) return;
        block.Inlines.Clear();
        string text = e.NewValue as string ?? "";
        int at = 0;
        foreach (Match m in Figures.Matches(text))
        {
            if (m.Index > at) block.Inlines.Add(new Run(text.Substring(at, m.Index - at)));
            var figure = new Run(m.Value);
            figure.SetResourceReference(TextElement.ForegroundProperty, "Theme.EdgePrint");
            figure.SetResourceReference(TextElement.FontFamilyProperty, "Theme.EdgeFont");
            block.Inlines.Add(figure);
            at = m.Index + m.Length;
        }
        if (at < text.Length) block.Inlines.Add(new Run(text.Substring(at)));
    }
}
