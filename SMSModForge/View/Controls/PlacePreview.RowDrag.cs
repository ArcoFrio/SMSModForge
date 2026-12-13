using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SMSModForge.Localization;
using SMSModForge.ViewModel;

namespace SMSModForge.View.Controls;

/// <summary>
/// The hierarchy's drag (after 1.10.1; DESIGN-HIERARCHY-DRAG.md): a row pressed and moved past the system's drag
/// distance is taken, the list holding the mouse - not the row, which is made again on every change - and where it
/// would land is shown: a line at the indent it would have, or a box round the row it would go inside. The top
/// quarter of a row means before it, the bottom quarter after it, the middle inside it, last; an unfolded row's bottom
/// edge means first inside it, as in Unity; below the last row, the top. The marker is always where it really lands
/// - an object let go among characters goes after them, where it is drawn. Where it cannot go: no marker, the
/// no-entry cursor, and why, by the pointer. Let go: <see cref="MoveRow"/>. Esc, or the mouse taken away, puts
/// nothing anywhere. Near the list's top or bottom edge it scrolls.
/// <para/>
/// The mouse's handlers call <see cref="BeginRowDrag"/>, <see cref="DragRowTo"/> and <see cref="EndRowDrag"/>, which
/// the tests call too: the desktop they run on has no mouse.
/// </summary>
public sealed partial class PlacePreview
{
    /// <summary>What the fold arrow and the eye are tagged with: a press on them starts no drag.</summary>
    private static readonly object NoDragTag = new();

    /// <summary>Over the rows, where a row dragged would land, and why not.</summary>
    private readonly Canvas _dropLayer = new() { IsHitTestVisible = false };

    private static readonly SolidColorBrush DropInk = Frozen(Color.FromRgb(0x6E, 0xC6, 0xFF));
    private static readonly SolidColorBrush ReasonBack = Frozen(Color.FromArgb(0xF0, 0x14, 0x16, 0x1A));

    /// <summary>The row pressed, by what it shows (its model), and where in the list - until the mouse moves far
    /// enough to drag it or lets go.</summary>
    private object? _armedModel;
    private Point _armedAt;

    /// <summary>The row being dragged, by its model (its row is made again when the list is), and where the pointer
    /// is in the list.</summary>
    private object? _dragModel;
    private Point _dragAt;

    /// <summary>Where it would land now: inside what, at which place of its list; null where it cannot go.</summary>
    private (object? To, int Gap)? _dropAt;

    private bool _dragEnding;
    private DispatcherTimer? _dragScroll;
    private double _indentPerLevel;

    /// <summary>Whether a row is pressed and would be dragged if the mouse moved - for tests.</summary>
    internal bool RowDragArmed => _armedModel != null;

    /// <summary>The line or box shown where the row dragged would land; null when none is.</summary>
    internal FrameworkElement? DropMarker { get; private set; }

    /// <summary>Why the row dragged cannot go where the pointer is; null when it can.</summary>
    internal string? DropReason { get; private set; }

    // ── The mouse ───────────────────────────────────────────────────────

    private void OnRowPress(object sender, MouseButtonEventArgs e)
    {
        _armedModel = null;
        if (sender is not Button { Tag: SceneEntry entry } row || OnNoDrag(e.OriginalSource as DependencyObject, row)) return;
        _armedModel = ModelOf(entry);
        _armedAt = e.GetPosition(_objectMenuList);
    }

    /// <summary>Whether the press was on the row's fold arrow or eye.</summary>
    private static bool OnNoDrag(DependencyObject? from, Button row)
    {
        for (var at = from; at != null && !ReferenceEquals(at, row);
             at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is FrameworkElement { Tag: var tag } && ReferenceEquals(tag, NoDragTag)) return true;
        return false;
    }

    private void HookRowDrag(ScrollViewer scroll)
    {
        scroll.PreviewMouseMove += (_, e) => ArmedMovedTo(e.GetPosition(_objectMenuList), e.LeftButton == MouseButtonState.Pressed);
        scroll.PreviewMouseLeftButtonUp += (_, e) =>
        {
            _armedModel = null;
            if (_dragModel == null) return;
            e.Handled = true;
            EndRowDrag();
        };
        // Only the list's own losing of the mouse lets go of the drag: a row's button losing it - to the list, as the
        // drag begins - bubbles up through the list too, and every drag let go of itself as it began (the reviewer).
        scroll.LostMouseCapture += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, scroll) && _dragModel != null && !_dragEnding) CancelRowDrag();
        };
    }

    /// <summary>The pointer moved to <paramref name="at"/> in the list, the left button <paramref name="pressed"/> or
    /// not: what the list's mouse-move does (the tests call it as it does).</summary>
    internal void ArmedMovedTo(Point at, bool pressed)
    {
        if (_dragModel != null)
        {
            // The button let go where the list never heard it: the drag goes rather than hang on to drop at a click.
            if (!pressed) { CancelRowDrag(); return; }
            DragRowTo(at);
            return;
        }
        if (_armedModel == null) return;
        if (!pressed) { _armedModel = null; return; }
        if (Math.Abs(at.X - _armedAt.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(at.Y - _armedAt.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var row = RowOf(_armedModel);
        if (row == null || _objectMenuScroll is not { } scroll) { _armedModel = null; return; }
        // The list takes the mouse from the row's button - which so never clicks - BEFORE the drag begins: the button
        // losing it is told up through the list (see HookRowDrag).
        scroll.CaptureMouse();
        BeginRowDrag(row, _armedAt);
        DragRowTo(at);
    }

    // ── The drag ────────────────────────────────────────────────────────

    /// <summary>The row <paramref name="row"/> taken, the pointer at <paramref name="inList"/> in the list.</summary>
    internal void BeginRowDrag(object row, Point inList)
    {
        _armedModel = null;
        _dragModel = row switch
        {
            GameObjectViewModel g => g.Model,
            NpcPlacementViewModel p => p.Model,
            _ => null,
        };
        if (_dragModel == null) return;
        _dragScroll ??= new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Input, (_, _) => ScrollWhileDragging(), Dispatcher);
        _dragScroll.Start();
        DragRowTo(inList);
    }

    /// <summary>The pointer at <paramref name="inList"/>: where the row would land shown, or why it cannot.</summary>
    internal void DragRowTo(Point inList)
    {
        _dragAt = inList;
        if (_dragModel == null) return;
        _dropLayer.Children.Clear();
        DropMarker = null;
        DropReason = null;
        _dropAt = null;
        if (Objects is not { } objects || RowOf(_dragModel) is not { } dragged || WhereAt(dragged, inList) is not { } drop) return;
        if (_objectMenuScroll != null) _objectMenuScroll.Cursor = Cursors.Arrow;

        // Over the middle of the row taken, where every drag starts: nothing shown, nothing said.
        if (drop.Box != null && ReferenceEquals(drop.To, dragged)) return;

        var why = objects.CanMove(dragged, drop.To);
        if (why != MoveRefusal.None)
        {
            DropReason = Reason(why, dragged);
            // By the pointer, wrapped to the list's width and kept inside it: the list cuts off what reaches past its
            // sides, and a reason put right of the pointer ran off its right edge.
            double room = Math.Max(60, _objectMenuList.ActualWidth - 8);
            var label = new TextBlock
            {
                Text = DropReason, FontSize = 11, Foreground = Brushes.White, Background = ReasonBack,
                Padding = new Thickness(5, 2, 5, 2), TextWrapping = TextWrapping.Wrap, MaxWidth = Math.Min(240, room),
            };
            label.Measure(new Size(label.MaxWidth, double.PositiveInfinity));
            Canvas.SetLeft(label, Math.Clamp(inList.X + 14, 4, Math.Max(4, _objectMenuList.ActualWidth - label.DesiredSize.Width - 4)));
            Canvas.SetTop(label, inList.Y + 12);
            _dropLayer.Children.Add(label);
            if (_objectMenuScroll != null) _objectMenuScroll.Cursor = Cursors.No;
            return;
        }

        _dropAt = (drop.To, drop.Gap);
        FrameworkElement marker;
        if (drop.Box is { } box)
        {
            marker = new Border
            {
                Width = box.Width, Height = box.Height, BorderBrush = DropInk, BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x30, 0x6E, 0xC6, 0xFF)),
            };
            Canvas.SetLeft(marker, box.X);
            Canvas.SetTop(marker, box.Y);
        }
        else
        {
            double x = drop.LineLeft;
            marker = new Rectangle { Width = Math.Max(12, drop.LineRight - x), Height = 2, Fill = DropInk };
            Canvas.SetLeft(marker, x);
            Canvas.SetTop(marker, drop.LineY - 1);
        }
        _dropLayer.Children.Add(marker);
        DropMarker = marker;
        if (_objectMenuScroll != null) _objectMenuScroll.Cursor = Cursors.Arrow;
    }

    /// <summary>The row let go where the pointer is: moved there (<see cref="MoveRow"/>), and the row made for it;
    /// null when nothing moved.</summary>
    internal object? EndRowDrag()
    {
        if (_dragModel == null) return null;
        // Read again from the rows as they are now: the list may have been made again since the last move.
        DragRowTo(_dragAt);
        var model = _dragModel;
        var at = _dropAt;
        StopRowDrag();
        if (at is not { } drop || RowOf(model) is not { } row) return null;
        return MoveRow(row, drop.To, drop.Gap);
    }

    /// <summary>The drag let go of with nothing moved: Esc, or the mouse taken away.</summary>
    internal void CancelRowDrag() => StopRowDrag();

    private void StopRowDrag()
    {
        _dragModel = null;
        _armedModel = null;
        _dropAt = null;
        _dragScroll?.Stop();
        _dropLayer.Children.Clear();
        DropMarker = null;
        DropReason = null;
        if (_objectMenuScroll != null)
        {
            _objectMenuScroll.Cursor = null;
            _dragEnding = true;
            try { if (_objectMenuScroll.IsMouseCaptured) _objectMenuScroll.ReleaseMouseCapture(); }
            finally { _dragEnding = false; }
        }
    }

    /// <summary>The list made again mid-drag: where the row would land shown again, once its new rows are laid out.</summary>
    private void RowsMadeAgain()
    {
        if (_dragModel == null) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (_dragModel != null) DragRowTo(_dragAt); }));
    }

    /// <summary>Near the list's top or bottom edge, while dragging: it scrolls a row's height, and the drop is read
    /// again under the pointer, which is now over another part of the list.</summary>
    private void ScrollWhileDragging()
    {
        if (_dragModel == null || _objectMenuScroll is not { ScrollableHeight: > 0 } scroll) return;
        var p = _objectMenuList.TranslatePoint(_dragAt, scroll);
        double by = p.Y < 16 ? -18 : p.Y > scroll.ViewportHeight - 16 ? 18 : 0;
        if (by == 0) return;
        double was = scroll.VerticalOffset;
        scroll.ScrollToVerticalOffset(Math.Clamp(was + by, 0, scroll.ScrollableHeight));
        scroll.UpdateLayout();
        if (scroll.VerticalOffset != was) DragRowTo(scroll.TranslatePoint(p, _objectMenuList));
    }

    // ── Where it would land ─────────────────────────────────────────────

    /// <summary>Where the row would land: inside what (null: the top) at which place of its list, and how that is
    /// shown - a box round a row, or a line.</summary>
    private sealed record DropSpot(object? To, int Gap, Rect? Box, double LineY, double LineLeft, double LineRight);

    /// <summary>A row of the list as laid out: what it shows and where.</summary>
    private readonly record struct ShownRow(SceneEntry Entry, Rect Bounds);

    private List<ShownRow> ShownRows()
    {
        var rows = new List<ShownRow>();
        foreach (var child in _objectMenuList.Children)
        {
            if (child is not Button { Tag: SceneEntry { } e } b || (e.Node == null && e.Npc == null) || !b.IsVisible) continue;
            rows.Add(new ShownRow(e, b.TransformToAncestor(_objectMenuList).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight))));
        }
        return rows;
    }

    private DropSpot? WhereAt(object dragged, Point inList)
    {
        if (Objects is not { } objects) return null;
        var rows = ShownRows();
        if (rows.Count == 0) return null;
        bool character = dragged is NpcPlacementViewModel;

        int i = rows.FindIndex(r => inList.Y < r.Bounds.Bottom);
        if (i < 0) return Line(rows, null, int.MaxValue, character);   // below the last row: the top, last
        var row = rows[i];
        object hovered = (object?)row.Entry.Node ?? row.Entry.Npc!;
        double f = Math.Clamp((inList.Y - row.Bounds.Top) / Math.Max(1, row.Bounds.Height), 0, 1);
        bool unfoldedWithChildren = i + 1 < rows.Count && rows[i + 1].Entry.Depth > row.Entry.Depth;

        // A character over a character: before or after it, by halves - it can hold none.
        if (character && hovered is NpcPlacementViewModel)
            return Beside(rows, hovered, after: f >= 0.5, character, objects);
        if (f < 0.25) return Beside(rows, hovered, after: false, character, objects);
        if (f > 0.75)
        {
            if (unfoldedWithChildren) return Line(rows, hovered, 0, character);
            return Beside(rows, hovered, after: true, character, objects);
        }
        return new DropSpot(hovered, int.MaxValue, row.Bounds, 0, 0, 0);
    }

    /// <summary>Beside <paramref name="hovered"/>, before or after it, among what it hangs from - snapped to where the
    /// row dragged really goes there: an object beside a character goes after the characters; a character beside an
    /// object goes after its parent's characters (none can stand under a character or at the top, which CanMove says).</summary>
    private DropSpot? Beside(List<ShownRow> rows, object hovered, bool after, bool character, PlaceObjects objects)
    {
        if (objects.Find(hovered) is not { } spot) return null;
        object? parent = (object?)spot.Node ?? spot.Npc;
        if (hovered is NpcPlacementViewModel)
            return character ? Line(rows, parent, spot.Index + (after ? 1 : 0), true) : Line(rows, parent, 0, false);
        if (character) return parent is GameObjectViewModel host ? Line(rows, host, host.Npcs.Count, true) : new DropSpot(parent, 0, null, 0, 0, 0);
        return Line(rows, parent, spot.Index + (after ? 1 : 0), false);
    }

    /// <summary>A line where the row dragged would land in <paramref name="parent"/>'s list (null: the top) at
    /// <paramref name="gap"/>: its characters' for a character, else its objects'.</summary>
    private DropSpot Line(List<ShownRow> rows, object? parent, int gap, bool character)
    {
        int Of(object? model) => model == null ? -1 : rows.FindIndex(r => ReferenceEquals(ModelOf(r.Entry), model));
        int parentAt = parent switch
        {
            GameObjectViewModel g => Of(g.Model),
            NpcPlacementViewModel n => Of(n.Model),
            _ => -1,
        };
        int depth = parentAt >= 0 ? rows[parentAt].Entry.Depth + 1 : 0;

        // The row it would land before, if any is shown: the first of the list from the gap on.
        IList<GameObjectViewModel>? objects = parent switch
        {
            GameObjectViewModel g => g.Children,
            NpcPlacementViewModel n => n.Children,
            _ => GameObjects as IList<GameObjectViewModel>,
        };
        object? next = null;
        if (character && parent is GameObjectViewModel host)
            next = gap < host.Npcs.Count ? host.Npcs[Math.Max(0, gap)].Model
                 : host.Children.Count > 0 ? host.Children[0].Model : null;
        else if (objects != null)
        {
            // At the top of a pack place the NPCs object stays last: past it is before it.
            int end = parent == null ? TopEnd(objects) : objects.Count;
            int at = Math.Clamp(gap, 0, end);
            next = at < objects.Count ? objects[at].Model : null;
        }

        double y;
        int nextAt = Of(next);
        if (nextAt >= 0) y = rows[nextAt].Bounds.Top;
        else
        {
            // After the parent's last row shown (the whole list's, for the top).
            int last = parentAt >= 0 ? parentAt : -1;
            for (int k = Math.Max(0, parentAt + 1); k < rows.Count && (parentAt < 0 || rows[k].Entry.Depth > rows[parentAt].Entry.Depth); k++) last = k;
            y = last >= 0 ? rows[last].Bounds.Bottom : rows[0].Bounds.Top;
        }
        double left = rows[0].Bounds.Left + 6 + depth * IndentPerLevel();
        return new DropSpot(parent, gap, null, y, left, rows[0].Bounds.Right);
    }

    private static int TopEnd(IList<GameObjectViewModel> top)
    {
        for (int i = 0; i < top.Count; i++) if (top[i].IsNpcRoot) return i;
        return top.Count;
    }

    /// <summary>How far a row's guides move it in per level: two characters of the rows' fixed-width font.</summary>
    private double IndentPerLevel()
    {
        if (_indentPerLevel > 0) return _indentPerLevel;
        var text = new FormattedText("│ ", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                     new Typeface(RowMono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                                     11, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        return _indentPerLevel = text.WidthIncludingTrailingWhitespace;
    }

    /// <summary>The row of the scene showing <paramref name="model"/> now.</summary>
    private object? RowOf(object? model)
    {
        if (model == null) return null;
        FlushRebuild();
        foreach (var e in _scene)
            if (ReferenceEquals(ModelOf(e), model)) return (object?)e.Node ?? e.Npc;
        return null;
    }

    private static string Reason(MoveRefusal why, object dragged) => why switch
    {
        MoveRefusal.GameOwned => Loc.T("preview.place.drag.gameOwned"),
        MoveRefusal.Bound => Loc.T("preview.place.drag.bound"),
        MoveRefusal.CopyBeside => Loc.T("preview.place.drag.copyBeside"),
        MoveRefusal.NpcRoot => Loc.T("preview.place.drag.npcRoot"),
        MoveRefusal.IntoItself => Loc.T("preview.place.drag.intoItself"),
        MoveRefusal.CharactersOnlyInNpcs => Loc.T("preview.place.drag.charactersInNpcs"),
        MoveRefusal.NotOnCharacter => Loc.T("preview.place.drag.notOnCharacter"),
        MoveRefusal.NameTaken => Loc.F("preview.place.drag.nameTaken", "name", dragged switch
        {
            GameObjectViewModel g => g.Model.Name ?? "",
            NpcPlacementViewModel p when !string.IsNullOrWhiteSpace(p.Model.Name) => p.Model.Name,
            NpcPlacementViewModel p => p.Model.Npc ?? "",
            _ => "",
        }),
        _ => "",
    };
}
