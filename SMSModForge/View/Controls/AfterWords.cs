using System;
using System.Windows;
using System.Windows.Controls;

namespace SMSModForge.View.Controls;

/// <summary>
/// A row's words, and its <see cref="RowTools"/> just after them (2.0.0, Arco's visual round: hover buttons that
/// "avoid covering the records' pictures" - a place's at the row's right end, a dialogue's busts there, a character's
/// at its left). The first child is the words, given the whole row as before; the second is drawn over the row where
/// the words end, and pushed back from the row's end only when the words reach it. It takes no room of its own, so a
/// row is the same size whether the mouse is on it or not.
/// </summary>
public sealed class AfterWords : Panel
{
    /// <summary>The gap between the words and the buttons.</summary>
    public const double Gap = 6;

    protected override Size MeasureOverride(Size available)
    {
        var words = new Size();
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(i == 0 ? available : new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (i == 0) words = child.DesiredSize;
        }
        return words;
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (InternalChildren.Count == 0) return final;
        var words = InternalChildren[0];
        words.Arrange(new Rect(final));
        for (int i = 1; i < InternalChildren.Count; i++)
        {
            var tools = InternalChildren[i];
            var size = tools.DesiredSize;
            double x = Math.Max(0, Math.Min(words.DesiredSize.Width + Gap, final.Width - size.Width));
            tools.Arrange(new Rect(x, (final.Height - size.Height) / 2, size.Width, size.Height));
        }
        return final;
    }
}
