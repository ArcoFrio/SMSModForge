using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SMSModForge.Localization;
using SMSModForge.View;

namespace SMSModForge.View.Controls;

/// <summary>
/// A record's own Rename, Duplicate and Delete, on its row while the mouse is over it (2.0.0, Arco's visual round:
/// "Tabs with buttons above the left-hand list (add/duplicate/remove...) get buttons on the records themselves, shown
/// only on hover"). They are the list's bar's own buttons (<see cref="NavigatorBar"/>), pressed for this row: the row
/// is chosen, then the bar's button is pressed, so each does exactly what the bar's does - its question before a
/// delete, its undo step - and only those the bar has are here. The row templates of both looks hold one, just after
/// the row's words (<see cref="AfterWords"/>), clear of the pictures at a row's ends; a list with no bar has none.
/// <para/>
/// A folder's row has no Duplicate, and three of its own before its Rename (2.0.0, one folder system for every list):
/// a new record in it (the bar's Add, put in this folder), a new folder in it, and its colour (its right-click menu).
/// The bar's own Add and New folder put theirs at the top of the list, whatever is picked: a folder's own buttons are
/// how one goes in a folder (Arco: new ones went "inside a random folder").
/// <para/>
/// A record things go inside of has a + for that - an outfit in a character, a line under a line, a subtask, an object
/// in an object (<see cref="NavigatorBar.RowAdd"/>).
/// </summary>
public sealed class RowTools : StackPanel
{
    /// <summary>The bar over a list, set on the list by the bar (<see cref="NavigatorBar.List"/>).</summary>
    public static readonly DependencyProperty BarProperty = DependencyProperty.RegisterAttached(
        "Bar", typeof(NavigatorBar), typeof(RowTools), new PropertyMetadata(null));

    public static NavigatorBar? GetBar(DependencyObject d) => (NavigatorBar?)d.GetValue(BarProperty);
    public static void SetBar(DependencyObject d, NavigatorBar? value) => d.SetValue(BarProperty, value);

    /// <summary>
    /// A list's play button for its records, first on each record's row (Arco's visual round 2, the Music and SFX
    /// tabs: "Play buttons on the records, for previewing quickly"): the command, run for the row's record without
    /// choosing it - the record's own Play, so it plays as that plays (as loud as the game, a sound's variants in turn).
    /// Set on the list.
    /// </summary>
    public static readonly DependencyProperty PlayProperty = DependencyProperty.RegisterAttached(
        "Play", typeof(System.Windows.Input.ICommand), typeof(RowTools), new PropertyMetadata(null));

    public static System.Windows.Input.ICommand? GetPlay(DependencyObject d) => (System.Windows.Input.ICommand?)d.GetValue(PlayProperty);
    public static void SetPlay(DependencyObject d, System.Windows.Input.ICommand? value) => d.SetValue(PlayProperty, value);

    private static readonly (string role, string glyph)[] Roles =
    {
        ("addHere", "\uE710"),
        ("folderHere", "\uE8F4"),
        ("colour", "\uE790"),
        ("addInside", "\uE710"),
        ("rename", "\uE8AC"),
        ("duplicate", "\uE8C8"),
        ("delete", "\uE711"),
    };

    /// <summary>The bar's button a row's button stands for: its own for most; a folder's three of their own act
    /// through the bar's Add and New folder, and the colour is there while those are.</summary>
    private static string BarRoleOf(string role) => role switch
    {
        "addHere" => "add",
        "folderHere" or "colour" => "folder",
        _ => role,
    };

    private static Button? Theirs(NavigatorBar bar, string role)
        => role == "addInside" ? bar.RowAdd?.Button : bar.Role(BarRoleOf(role));

    private static bool FolderOnly(string role) => role is "addHere" or "folderHere" or "colour";

    /// <summary>The words over a folder's own button: the bar has no button of the same kind to borrow them from.</summary>
    private static string TipKey(string role) => "rowTools." + role + ".tip";

    /// <summary>Every text the row tools look up by name, for the check that each English text is used.</summary>
    public static IEnumerable<string> ComposedTextKeys() => Roles.Select(r => r.role).Where(FolderOnly).Append("play").Append("delete").Select(TipKey);

    /// <summary>A button's side: within the compact rows of EX (18).</summary>
    public const double Size = 18;

    public RowTools()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        // Built when first shown: the bar is in place by then, and a list's thousand rows build nothing until hovered.
        IsVisibleChanged += (_, _) => { if (IsVisible && Children.Count == 0) Build(); };
    }

    /// <summary>The bar this row's list has, or null.</summary>
    internal NavigatorBar? Bar => List is { } list ? GetBar(list) : null;

    /// <summary>The row's own list (a tree's rows hold rows of their own: past them, to the tree).</summary>
    private ItemsControl? List
    {
        get
        {
            DependencyObject? at = TemplatedParent;
            while (at != null && (at is not ItemsControl || at is TreeViewItem))
                at = VisualTreeHelper.GetParent(at);
            return at as ItemsControl;
        }
    }

    internal void Build()
    {
        Children.Clear();
        var node = (TemplatedParent as FrameworkElement)?.DataContext;
        // A record's play button, where its list has one: the record's own Play, for this row's record.
        if (List is { } list && GetPlay(list) is { } play && node is ViewModel.UnitLeafNode && TemplatedParent is FrameworkElement row)
        {
            var button = new Button
            {
                Tag = "row:play",
                Width = Size, Height = Size, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0),
                Focusable = false, Command = play,
                Content = new TextBlock { Text = "\uE768", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10 },
            };
            button.SetBinding(Button.CommandParameterProperty, new System.Windows.Data.Binding("DataContext.Item") { Source = row });
            LocText.Bind(button, ToolTipProperty, TipKey("play"));
            Children.Add(button);
        }
        var bar = Bar;
        if (bar == null) return;
        bool folder = node is ViewModel.IRenamableFolder;
        // A folder's own buttons only in a list whose folders are the shared tree's (every list's, 2.0.0).
        bool ownFolder = node is ViewModel.UnitFolderNode { Owner: not null };
        foreach (var (role, glyph) in Roles)
        {
            if (Theirs(bar, role) is not { } theirs || (folder && role == "duplicate") || (FolderOnly(role) && !ownFolder)) continue;
            if (role == "addInside" && (folder || (bar.RowAdd?.For is { } kind && !kind.IsInstanceOfType(node)))) continue;
            var button = new Button
            {
                Tag = "row:" + role,
                Width = Size, Height = Size, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0),
                Focusable = false,
            };
            // Delete is the red X every list's remove is (App.xaml's DeleteButton); the others their glyph.
            if (role == "delete") button.SetResourceReference(StyleProperty, "DeleteButton");
            else button.Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11 };
            if (FolderOnly(role)) LocText.Bind(button, ToolTipProperty, TipKey(role));
            // Where Del is not quite the bar's Delete (a character's row or an outfit's: what the row is goes), Del's.
            else if (role == "delete" && bar.DeleteKeyCommand != null) LocText.Bind(button, ToolTipProperty, TipKey("delete"));
            else
            {
                // The bar's tip, and the key that does the same (Arco's visual round 2). What adds inside the row says
                // what it adds first, "+ Outfit": a + alone does not.
                button.SetBinding(ToolTipProperty, NavigatorBar.Tip(theirs, NavigatorBar.KeyTextOf(role), words: role == "addInside"));
            }
            // There while the bar has the command: a list whose bar has no rename shows none here. The bar's button
            // itself is not shown where the rows carry it.
            button.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Button.Command))
            { Source = theirs, Converter = NavigatorBar.HasValue.Instance });
            button.Click += (_, e) => { e.Handled = true; Press(role); };
            Children.Add(button);
        }
    }

    /// <summary>The row chosen, then the bar's button pressed: what clicking one of these does. A folder's own: a new
    /// record or folder in it, or its colour menu.</summary>
    internal void Press(string role)
    {
        if (Bar is not { } bar || Theirs(bar, role) is not { } theirs) return;
        if (FolderOnly(role))
        {
            if ((TemplatedParent as FrameworkElement)?.DataContext is not ViewModel.UnitFolderNode { Owner: { } tree } folder) return;
            switch (role)
            {
                case "addHere":
                    // The bar's Add, as its click runs it, its new one put in this folder.
                    if (theirs.Command is { } add && add.CanExecute(theirs.CommandParameter))
                        tree.AddInto(folder, () => add.Execute(theirs.CommandParameter));
                    break;
                case "folderHere":
                    tree.AddFolderInto(folder);
                    break;
                case "colour":
                    // Its right-click menu, which has the colours, opened under this button.
                    if (MenuOf(TemplatedParent as DependencyObject) is { } menu)
                    {
                        menu.PlacementTarget = Children.OfType<Button>().FirstOrDefault(b => (string?)b.Tag == "row:colour") ?? (UIElement)this;
                        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                        menu.IsOpen = true;
                    }
                    break;
            }
            return;
        }
        switch (TemplatedParent)
        {
            case TreeViewItem item: item.IsSelected = true; break;
            case ListBoxItem item:
                if (ItemsControl.ItemsControlFromItemContainer(item) is ListBox list && list.SelectionMode != SelectionMode.Single)
                    list.SelectedItems.Clear();
                item.IsSelected = true;
                break;
        }
        // Its command, as its click runs it, for the row now chosen - for a delete, what Del does where that is not
        // quite the bar's Delete, handed the row: a character's row takes the character, an outfit's the outfit.
        bool own = role == "delete" && Bar?.DeleteKeyCommand != null;
        var run = own ? Bar!.DeleteKeyCommand : theirs.Command;
        object? parameter = own ? (TemplatedParent as FrameworkElement)?.DataContext : theirs.CommandParameter;
        if (run is not { } command || !command.CanExecute(parameter)) return;
        command.Execute(parameter);
        // What went inside it is seen to: a row closed over a new outfit looked as if nothing had happened.
        if (role == "addInside" && TemplatedParent is TreeViewItem opened) opened.IsExpanded = true;
    }

    /// <summary>The right-click menu of a row's own words (its header's), not of the rows under it.</summary>
    private static ContextMenu? MenuOf(DependencyObject? row)
    {
        if (row is not TreeViewItem item || item.Template?.FindName("PART_Header", item) is not DependencyObject header) return null;
        var stack = new System.Collections.Generic.Stack<DependencyObject>();
        stack.Push(header);
        while (stack.Count > 0)
        {
            var at = stack.Pop();
            if (at is FrameworkElement { ContextMenu: { } menu }) return menu;
            for (int i = VisualTreeHelper.GetChildrenCount(at) - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(at, i));
        }
        return null;
    }
}
