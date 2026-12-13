using System;
using System.Windows;

namespace SMSModForge.View.Controls;

/// <summary>
/// Holds a row open to the height of the Characters list's picture rows (2.0.0, Arco's visual round: Places' rows
/// "larger like the others", and NPCs' "may grow like Characters'"): the look's <c>Theme.PictureRowBase</c> times the
/// slider's <c>Theme.PictureScale</c> (<see cref="ListPictures"/>). Nothing drawn; no width.
/// </summary>
public sealed class PictureRow : FrameworkElement
{
    private static readonly DependencyProperty RowBaseProperty = DependencyProperty.Register(
        "RowBase", typeof(object), typeof(PictureRow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure));
    private static readonly DependencyProperty RowScaleProperty = DependencyProperty.Register(
        "RowScale", typeof(object), typeof(PictureRow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public PictureRow()
    {
        IsHitTestVisible = false;
        SetResourceReference(RowBaseProperty, "Theme.PictureRowBase");
        SetResourceReference(RowScaleProperty, ListPictures.ScaleKey);
    }

    /// <summary>The height a picture row is in this look at the slider's scale now.</summary>
    public double RowHeight
        => (GetValue(RowBaseProperty) is double b ? b : 32) * (GetValue(RowScaleProperty) is double s ? s : 2);

    protected override Size MeasureOverride(Size availableSize) => new(0, RowHeight);
}
