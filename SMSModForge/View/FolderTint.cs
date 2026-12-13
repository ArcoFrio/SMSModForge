using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SMSModForge.Services;
using SMSModForge.ViewModel;

namespace SMSModForge.View;

/// <summary>
/// A folder's colour on the rows of a list (2.0.0, Arco's visual round): "the folder row takes the colour, and the
/// hierarchy lines and the records under it a more subdued version, getting more and more subdued based on hierarchy
/// level".
/// <para/>
/// Set <c>FolderTint.Of</c> on a list's row to its node (<see cref="UnitTreeItem"/>); the row's template reads
/// <see cref="RowProperty"/> behind its words, and EX's lines read <see cref="GuideProperty"/> (the line a folder's
/// rows hang from) and <see cref="BranchProperty"/> (this row's branch off its folder's line). The tree works out
/// which colour each row is under and how far down (<see cref="UnitTreeController"/>); this only draws it, each level
/// down half as strong as the one above.
/// </summary>
public static class FolderTint
{
    /// <summary>How strongly a folder's own row is coloured.</summary>
    internal const double RowAlpha = 0.30;
    /// <summary>How strongly the line its rows hang from is.</summary>
    internal const double LineAlpha = 0.9;
    /// <summary>Each level down keeps this much of the one above's colour.</summary>
    internal const double RowFade = 0.5, LineFade = 0.6;

    public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached(
        "Of", typeof(object), typeof(FolderTint), new PropertyMetadata(null, OnOfChanged));
    public static object? GetOf(DependencyObject d) => d.GetValue(OfProperty);
    public static void SetOf(DependencyObject d, object? value) => d.SetValue(OfProperty, value);

    public static readonly DependencyProperty RowProperty = DependencyProperty.RegisterAttached(
        "Row", typeof(Brush), typeof(FolderTint), new PropertyMetadata(null));
    public static Brush? GetRow(DependencyObject d) => (Brush?)d.GetValue(RowProperty);
    public static void SetRow(DependencyObject d, Brush? value) => d.SetValue(RowProperty, value);

    public static readonly DependencyProperty GuideProperty = DependencyProperty.RegisterAttached(
        "Guide", typeof(Brush), typeof(FolderTint), new PropertyMetadata(null));
    public static Brush? GetGuide(DependencyObject d) => (Brush?)d.GetValue(GuideProperty);
    public static void SetGuide(DependencyObject d, Brush? value) => d.SetValue(GuideProperty, value);

    public static readonly DependencyProperty BranchProperty = DependencyProperty.RegisterAttached(
        "Branch", typeof(Brush), typeof(FolderTint), new PropertyMetadata(null));
    public static Brush? GetBranch(DependencyObject d) => (Brush?)d.GetValue(BranchProperty);
    public static void SetBranch(DependencyObject d, Brush? value) => d.SetValue(BranchProperty, value);

    /// <summary>Whether the line a folder's rows hang from is coloured: EX's template draws it at full strength then,
    /// the brush carrying its own fading, in place of its accent at half.</summary>
    public static readonly DependencyProperty HasGuideProperty = DependencyProperty.RegisterAttached(
        "HasGuide", typeof(bool), typeof(FolderTint), new PropertyMetadata(false));
    public static bool GetHasGuide(DependencyObject d) => (bool)d.GetValue(HasGuideProperty);

    public static readonly DependencyProperty HasBranchProperty = DependencyProperty.RegisterAttached(
        "HasBranch", typeof(bool), typeof(FolderTint), new PropertyMetadata(false));
    public static bool GetHasBranch(DependencyObject d) => (bool)d.GetValue(HasBranchProperty);

    /// <summary>The row's listener: kept by the row, and held only weakly by its node, so a row the list let go of
    /// is not kept alive by a node still in the tree.</summary>
    private static readonly DependencyProperty ListenerProperty = DependencyProperty.RegisterAttached(
        "Listener", typeof(Listener), typeof(FolderTint), new PropertyMetadata(null));

    private static void OnOfChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d.GetValue(ListenerProperty) is Listener old)
        {
            if (old.Node != null) PropertyChangedEventManager.RemoveHandler(old.Node, old.OnChanged, "");
            d.ClearValue(ListenerProperty);
        }
        var node = e.NewValue as UnitTreeItem;
        if (node != null)
        {
            var listener = new Listener(d, node);
            d.SetValue(ListenerProperty, listener);
            PropertyChangedEventManager.AddHandler(node, listener.OnChanged, "");
        }
        Draw(d, node);
    }

    private sealed class Listener
    {
        private readonly DependencyObject _row;
        public UnitTreeItem? Node { get; }
        public Listener(DependencyObject row, UnitTreeItem node) { _row = row; Node = node; }

        public void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(UnitTreeItem.TintColor):
                case nameof(UnitTreeItem.TintDepth):
                case nameof(UnitTreeItem.BranchColor):
                case nameof(UnitTreeItem.BranchDepth):
                case "":
                case null:
                    Draw(_row, Node);
                    break;
            }
        }
    }

    private static void Draw(DependencyObject row, UnitTreeItem? node)
    {
        var tint = node?.TintColor;
        var branch = node?.BranchColor;
        int depth = node?.TintDepth ?? 0, branchDepth = node?.BranchDepth ?? 0;

        Set(row, RowProperty, Brush(tint, RowAlpha * Math.Pow(RowFade, depth)));
        // A folder's rows hang from a line in the colour they are under, as strong as their own branches.
        Set(row, GuideProperty, Brush(tint, LineAlpha * Math.Pow(LineFade, depth)));
        Set(row, BranchProperty, Brush(branch, LineAlpha * Math.Pow(LineFade, Math.Max(0, branchDepth))));
        row.SetValue(HasGuideProperty, tint != null);
        row.SetValue(HasBranchProperty, branch != null);
    }

    private static void Set(DependencyObject row, DependencyProperty p, Brush? brush)
    {
        if (brush == null) row.ClearValue(p);
        else row.SetValue(p, brush);
    }

    /// <summary>The colour at <paramref name="alpha"/> of its own (a colour with an alpha of its own keeps that share
    /// of it); null for none or a colour that does not read.</summary>
    internal static Brush? Brush(string? hex, double alpha)
    {
        if (string.IsNullOrWhiteSpace(hex) || !ColorMath.TryParse(hex, out byte r, out byte g, out byte b, out byte a)) return null;
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(a * Math.Clamp(alpha, 0, 1)), r, g, b));
        brush.Freeze();
        return brush;
    }
}
