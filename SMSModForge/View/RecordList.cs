using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SMSModForge.View;

/// <summary>
/// A tab's own list of records, drawn as the light table lays them out (2.0.0, the sketch Arco picked): each record a
/// lit strip of its own on the table - numbered in edge print, a gap between it and the next - and the chosen one
/// circled in the marker's oval, which runs out past the strip's ends. Set on the list
/// (<c>view:RecordList.Is="True"</c>); the row templates of both looks read it from their list. Lists inside a record,
/// and the game's own long lists, keep their compact rows.
/// </summary>
public static class RecordList
{
    public static readonly DependencyProperty IsProperty = DependencyProperty.RegisterAttached(
        "Is", typeof(bool), typeof(RecordList), new FrameworkPropertyMetadata(false, (d, e) => d.SetValue(InTreeProperty, e.NewValue)));

    static RecordList()
    {
        foreach (var row in new[] { typeof(TreeViewItem), typeof(ListBoxItem), typeof(GroupItem) })
            EventManager.RegisterClassHandler(row, FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(BringUpright));
    }

    private static bool _bringing;

    /// <summary>
    /// A row brought into view - picked, or gone to by an undo - scrolls its list up or down and never sideways: a name
    /// longer than the list is wide slid the whole list to it, and the start of every row was cut off. What is asked for
    /// is the same row's height, in the part of its width already showing.
    /// </summary>
    private static void BringUpright(object sender, RequestBringIntoViewEventArgs e)
    {
        if (_bringing || sender is not DependencyObject row || !GetInTree(row) || e.TargetObject is not FrameworkElement target) return;
        DependencyObject? up = row;
        while (up != null && up is not ScrollContentPresenter) up = VisualTreeHelper.GetParent(up);
        // Asked of the viewer: in a list that scrolls by its rows the presenter knows neither it nor how wide they are.
        if (up is not ScrollContentPresenter { TemplatedParent: ScrollViewer viewer } page || viewer.ExtentWidth <= viewer.ViewportWidth || !page.IsAncestorOf(target)) return;
        e.Handled = true;
        var asked = e.TargetRect.IsEmpty ? new Rect(target.RenderSize) : e.TargetRect;
        _bringing = true;
        try { target.BringIntoView(new Rect(page.TranslatePoint(new Point(1, 0), target).X, asked.Y, 1, asked.Height)); }
        finally { _bringing = false; }
    }

    public static bool GetIs(DependencyObject d) => (bool)d.GetValue(IsProperty);
    public static void SetIs(DependencyObject d, bool value) => d.SetValue(IsProperty, value);

    /// <summary>
    /// <see cref="IsProperty"/> handed down a record list to its rows, which read it from themselves. A tree's rows
    /// looked their tree up instead, and every row a folder tree threw away as it was rebuilt said in the binding trace
    /// that it had no tree any more (QuestTabTests' watch) - a row on its own has nothing to look for.
    /// </summary>
    public static readonly DependencyProperty InTreeProperty = DependencyProperty.RegisterAttached(
        "InTree", typeof(bool), typeof(RecordList), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetInTree(DependencyObject d) => (bool)d.GetValue(InTreeProperty);
    public static void SetInTree(DependencyObject d, bool value) => d.SetValue(InTreeProperty, value);

    /// <summary>
    /// A row of a plain tree that runs to the list's end, as a record list's does, instead of ending with its words: one
    /// whose own buttons come after them (Controls/RowTools), which had nowhere to go but over the name. EX's rows all do.
    /// </summary>
    public static readonly DependencyProperty WholeRowProperty = DependencyProperty.RegisterAttached(
        "WholeRow", typeof(bool), typeof(RecordList), new FrameworkPropertyMetadata(false));

    public static bool GetWholeRow(DependencyObject d) => (bool)d.GetValue(WholeRowProperty);
    public static void SetWholeRow(DependencyObject d, bool value) => d.SetValue(WholeRowProperty, value);

    /// <summary>
    /// A row outlined as chosen along with the one the list has selected: a character and the outfit they enter in
    /// are "virtually the same thing" (Arco, 2.0.0), so choosing one outlines both, and choosing another of their
    /// outfits outlines the character too. Set on a row (its list's ItemContainerStyle binds it); the row templates
    /// of both looks draw the outline for it as for a selected row, dimmer while the other has the keyboard.
    /// </summary>
    public static readonly DependencyProperty AlsoPickedProperty = DependencyProperty.RegisterAttached(
        "AlsoPicked", typeof(bool), typeof(RecordList), new FrameworkPropertyMetadata(false));

    public static bool GetAlsoPicked(DependencyObject d) => (bool)d.GetValue(AlsoPickedProperty);
    public static void SetAlsoPicked(DependencyObject d, bool value) => d.SetValue(AlsoPickedProperty, value);
}
