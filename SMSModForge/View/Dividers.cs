using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SMSModForge.View;

/// <summary>
/// Where a person leaves a tab's dividers, kept for each pack (2.0.0, Arco's visual round: "Every divider a person
/// drags, kept per pack ... going for a percent approach might be the answer here"). Set <see cref="KeyProperty"/>
/// on a <see cref="Grid"/> that holds <see cref="GridSplitter"/>s: when one of them is let go, the share each of the
/// grid's sized columns (or rows) has of the room they share is written down for the open pack, and put back as
/// star sizes - shares, never pixels - whenever that pack is open again, so the arrangement holds at any window
/// size. A pack never arranged shows the window's own sizes.
/// <para/>
/// Before 2.0.0 three of these were remembered for every pack alike (the Characters and NPCs previews' share, the
/// Dialogues tab's two columns), each by code of its own.
/// </summary>
public static class Dividers
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(Dividers), new PropertyMetadata(null, OnKey));

    public static string? GetKey(DependencyObject o) => (string?)o.GetValue(KeyProperty);
    public static void SetKey(DependencyObject o, string? value) => o.SetValue(KeyProperty, value);

    /// <summary>The pack whose arrangement is shown: its folder, or <see cref="NewPack"/> before it has one.</summary>
    public static string Pack { get; private set; } = NewPack;

    /// <summary>The arrangement of a pack that was never saved: one for all of them, carried to the folder it is
    /// first saved in.</summary>
    public const string NewPack = "(new)";

    private static readonly List<WeakReference<Grid>> Live = new();
    private static readonly ConditionalWeakTable<DefinitionBase, Box> Defaults = new();
    private sealed class Box { public GridLength Size; }

    private static void OnKey(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Grid grid || e.OldValue != null) return;
        grid.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, args) =>
        {
            if (args.OriginalSource is GridSplitter s && ReferenceEquals(s.Parent, grid)) Remember(grid, Columns(s));
        }));
        grid.Loaded += (_, _) => Show(grid);
        lock (Live) Live.Add(new WeakReference<Grid>(grid));
    }

    /// <summary>The window's pack changed: every keyed grid shows that pack's arrangement, or its own sizes.
    /// <paramref name="samePack"/> is a pack saved somewhere new (Save As, or a new pack's first save): what it
    /// was arranged as goes with it.</summary>
    public static void ShowPack(string? root, bool samePack)
    {
        string next = KeyOf(root);
        if (next == Pack) return;
        if (samePack) CarryOver(Pack, next);
        Pack = next;
        foreach (var grid in LiveGrids()) Show(grid);
    }

    /// <summary>Writes down the shares of one axis of <paramref name="grid"/>, as it is drawn now, for the open
    /// pack: what letting go of a divider does.</summary>
    public static void Remember(Grid grid, bool columns)
    {
        string? key = GetKey(grid);
        if (string.IsNullOrEmpty(key)) return;
        var defs = Sized(grid, columns);
        if (defs.Count < 2) return;
        // As drawn after the drag's last step: its sizes are set, and drawn only at the next layout - read before
        // that, the shares were the ones before the drag.
        grid.UpdateLayout();
        double[] sizes = defs.Select(d => d is ColumnDefinition c ? c.ActualWidth : ((RowDefinition)d).ActualHeight).ToArray();
        double total = sizes.Sum();
        if (!(total > 0)) return;
        Services.EditorPrefs.SetDividers(Pack, key + (columns ? ".columns" : ".rows"),
            string.Join(",", sizes.Select(s => (s / total).ToString("0.####", CultureInfo.InvariantCulture))));
        foreach (var other in LiveGrids())
            if (!ReferenceEquals(other, grid) && GetKey(other) == key) Show(other);
    }

    /// <summary>The shares written down for <paramref name="grid"/>'s axis in the open pack, or null.</summary>
    public static double[]? Shares(Grid grid, bool columns)
    {
        string? key = GetKey(grid);
        if (string.IsNullOrEmpty(key)) return null;
        string? saved = Services.EditorPrefs.GetDividers(Pack, key + (columns ? ".columns" : ".rows"));
        if (string.IsNullOrWhiteSpace(saved)) return null;
        var parts = saved.Split(',');
        var shares = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out shares[i])
                || double.IsNaN(shares[i]) || shares[i] <= 0) return null;
        return shares;
    }

    private static void Show(Grid grid)
    {
        foreach (bool columns in new[] { true, false })
        {
            var defs = Sized(grid, columns);
            if (defs.Count < 2) continue;
            foreach (var d in defs)
                if (!Defaults.TryGetValue(d, out _)) Defaults.Add(d, new Box { Size = SizeOf(d) });
            var shares = Shares(grid, columns);
            // A grid that has gained or lost a column since: its own sizes rather than shares that fit another.
            if (shares == null || shares.Length != defs.Count)
            {
                foreach (var d in defs) SetSize(d, Defaults.TryGetValue(d, out var box) ? box.Size : SizeOf(d));
                continue;
            }
            for (int i = 0; i < defs.Count; i++) SetSize(defs[i], new GridLength(shares[i] * 100, GridUnitType.Star));
        }
    }

    /// <summary>The columns (or rows) a divider of the grid moves: the two beside each divider, and every star
    /// one, which share the room with them; never one a divider stands in.</summary>
    private static List<DefinitionBase> Sized(Grid grid, bool columns)
    {
        IList<DefinitionBase> all = columns ? grid.ColumnDefinitions.Cast<DefinitionBase>().ToList()
                                            : grid.RowDefinitions.Cast<DefinitionBase>().ToList();
        var splitters = grid.Children.OfType<GridSplitter>().Where(s => Columns(s) == columns).ToList();
        if (splitters.Count == 0 || all.Count < 3) return new List<DefinitionBase>();
        var own = new HashSet<int>(splitters.Select(s => columns ? Grid.GetColumn(s) : Grid.GetRow(s)));
        var beside = new HashSet<int>();
        foreach (var s in splitters)
        {
            int at = columns ? Grid.GetColumn(s) : Grid.GetRow(s);
            var (before, after) = Moves(s, columns);
            beside.Add(at + before);
            beside.Add(at + after);
        }
        var sized = new List<DefinitionBase>();
        for (int i = 0; i < all.Count; i++)
        {
            if (own.Contains(i)) continue;
            var size = Defaults.TryGetValue(all[i], out var box) ? box.Size : SizeOf(all[i]);
            if (beside.Contains(i) || size.IsStar) sized.Add(all[i]);
        }
        return sized;
    }

    /// <summary>Which definitions a divider moves, as WPF decides it (ResizeBehavior; BasedOnAlignment by its
    /// alignment along the axis): offsets from its own.</summary>
    private static (int before, int after) Moves(GridSplitter s, bool columns)
    {
        var behavior = s.ResizeBehavior;
        if (behavior == GridResizeBehavior.BasedOnAlignment)
        {
            bool start = columns ? s.HorizontalAlignment == HorizontalAlignment.Left : s.VerticalAlignment == VerticalAlignment.Top;
            bool end = columns ? s.HorizontalAlignment == HorizontalAlignment.Right : s.VerticalAlignment == VerticalAlignment.Bottom;
            behavior = start ? GridResizeBehavior.PreviousAndCurrent
                     : end ? GridResizeBehavior.CurrentAndNext
                     : GridResizeBehavior.PreviousAndNext;
        }
        return behavior switch
        {
            GridResizeBehavior.PreviousAndCurrent => (-1, 0),
            GridResizeBehavior.CurrentAndNext => (0, 1),
            _ => (-1, 1),
        };
    }

    /// <summary>Whether a divider moves columns: as WPF reads ResizeDirection Auto, but from the size it was
    /// given before it is laid out (a page built ahead has no size yet).</summary>
    private static bool Columns(GridSplitter s)
    {
        if (s.ResizeDirection != GridResizeDirection.Auto) return s.ResizeDirection == GridResizeDirection.Columns;
        if (s.HorizontalAlignment != HorizontalAlignment.Stretch) return true;
        if (s.VerticalAlignment != VerticalAlignment.Stretch) return false;
        if (!double.IsNaN(s.Width) && double.IsNaN(s.Height)) return true;
        if (!double.IsNaN(s.Height) && double.IsNaN(s.Width)) return false;
        return s.ActualWidth <= s.ActualHeight;
    }

    private static GridLength SizeOf(DefinitionBase d) => d is ColumnDefinition c ? c.Width : ((RowDefinition)d).Height;

    private static void SetSize(DefinitionBase d, GridLength size)
    {
        if (d is ColumnDefinition c) { if (c.Width != size) c.Width = size; }
        else if (d is RowDefinition r && r.Height != size) r.Height = size;
    }

    private static IEnumerable<Grid> LiveGrids()
    {
        lock (Live)
        {
            Live.RemoveAll(w => !w.TryGetTarget(out _));
            return Live.Select(w => w.TryGetTarget(out var g) ? g : null).OfType<Grid>().ToList();
        }
    }

    private static void CarryOver(string from, string to)
    {
        foreach (var (key, value) in Services.EditorPrefs.AllDividers(from))
            if (Services.EditorPrefs.GetDividers(to, key) == null) Services.EditorPrefs.SetDividers(to, key, value);
    }

    private static string KeyOf(string? root)
    {
        if (string.IsNullOrWhiteSpace(root)) return NewPack;
        try { root = Path.GetFullPath(root); } catch (Exception) { /* as given */ }
        return root.TrimEnd('\\', '/').ToLowerInvariant();
    }
}
