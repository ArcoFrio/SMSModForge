using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using SMSModForge.Localization;

namespace SMSModForge.View.Controls;

/// <summary>
/// The head of a list - every tab's, and the lists inside them: its name, a + and a new-folder button beside it, and
/// its search box. One control, so none of them behaves differently unless it has something only that tab needs (the
/// author, 2026-10-21).
/// <para/>
/// There is no bar of buttons (2.0.0, Arco's visual round 2: "get rid of the separate buttons and instead try to make
/// this as integrated with the record lists as possible, making sure none of the removed buttons' functionalities are
/// completely lost"). Each of them is where it acts:
/// <list type="bullet">
///   <item>Add and its variants (<see cref="AfterAddProperty"/>): in words at the list's end, the line after its last
///   row (<see cref="NavigatorFoot"/>), and on the + here - a menu of them where there is more than one.</item>
///   <item>One that adds INSIDE a row - an outfit, a line's child, a subtask (<see cref="RowAddProperty"/>): on that
///   row, its + (<see cref="RowTools"/>), and in the menu here.</item>
///   <item>Rename, Duplicate and Delete: on the rows.</item>
///   <item>Up and down (<see cref="MoveProperty"/>): the rows are dragged, or Alt with the arrows.</item>
///   <item>Every key: bound here on <see cref="List"/>, from the same commands, and listed in the search box's tip -
///   the + line's, where a list has no search.</item>
/// </list>
/// The keys answer only while the list has the keyboard, so Del cannot remove a record while the author is typing in
/// its panel.
/// <para/>
/// The buttons themselves are still made, unseen (<see cref="Role"/>): the rows' and the list end's act through them,
/// so each does exactly the one thing, with one tip.
/// </summary>
public sealed class NavigatorBar : StackPanel
{
    private static DependencyProperty Register(string name, Type type, PropertyChangedCallback? changed = null)
        => DependencyProperty.Register(name, type, typeof(NavigatorBar), new PropertyMetadata(null, changed));

    public static readonly DependencyProperty AddTextProperty = Register(nameof(AddText), typeof(object));
    public static readonly DependencyProperty AddCommandProperty = Register(nameof(AddCommand), typeof(ICommand));
    public static readonly DependencyProperty AddTipProperty = Register(nameof(AddTip), typeof(object));
    public static readonly DependencyProperty AddAnchorProperty = Register(nameof(AddAnchor), typeof(string));
    public static readonly DependencyProperty AddOnRowsProperty =
        DependencyProperty.Register(nameof(AddOnRows), typeof(bool), typeof(NavigatorBar), new PropertyMetadata(false));
    public static readonly DependencyProperty RowAddAnchorProperty = Register(nameof(RowAddAnchor), typeof(string));
    public static readonly DependencyProperty FolderTextProperty = Register(nameof(FolderText), typeof(object));
    public static readonly DependencyProperty FolderCommandProperty = Register(nameof(FolderCommand), typeof(ICommand));
    public static readonly DependencyProperty FolderParameterProperty = Register(nameof(FolderParameter), typeof(object));
    public static readonly DependencyProperty FolderTipProperty = Register(nameof(FolderTip), typeof(object));
    public static readonly DependencyProperty RenameCommandProperty = Register(nameof(RenameCommand), typeof(ICommand));
    public static readonly DependencyProperty DuplicateCommandProperty = Register(nameof(DuplicateCommand), typeof(ICommand));
    public static readonly DependencyProperty DuplicateTipProperty = Register(nameof(DuplicateTip), typeof(object));
    public static readonly DependencyProperty KeysActiveProperty =
        DependencyProperty.Register(nameof(KeysActive), typeof(bool?), typeof(NavigatorBar),
                                    new PropertyMetadata(null, (d, _) => ((NavigatorBar)d).Foot?.Paint()));
    public static readonly DependencyProperty DeleteTextProperty = Register(nameof(DeleteText), typeof(object));
    public static readonly DependencyProperty DeleteCommandProperty = Register(nameof(DeleteCommand), typeof(ICommand));
    public static readonly DependencyProperty DeleteTipProperty = Register(nameof(DeleteTip), typeof(object));
    public static readonly DependencyProperty DeleteKeyCommandProperty = Register(nameof(DeleteKeyCommand), typeof(ICommand));
    public static readonly DependencyProperty CopyCommandProperty = Register(nameof(CopyCommand), typeof(ICommand));
    public static readonly DependencyProperty PasteCommandProperty = Register(nameof(PasteCommand), typeof(ICommand));
    public static readonly DependencyProperty HeadingProperty = Register(nameof(Heading), typeof(UIElement));
    public static readonly DependencyProperty FilterProperty = Register(nameof(Filter), typeof(object));
    public static readonly DependencyProperty ListProperty =
        Register(nameof(List), typeof(UIElement), (d, e) => ((NavigatorBar)d).BindKeys(e.NewValue as UIElement));

    public object? AddText { get => GetValue(AddTextProperty); set => SetValue(AddTextProperty, value); }
    public ICommand? AddCommand { get => (ICommand?)GetValue(AddCommandProperty); set => SetValue(AddCommandProperty, value); }
    public object? AddTip { get => GetValue(AddTipProperty); set => SetValue(AddTipProperty, value); }
    /// <summary>The tutorial's name for Add, on the list's last line.</summary>
    public string? AddAnchor { get => (string?)GetValue(AddAnchorProperty); set => SetValue(AddAnchorProperty, value); }
    /// <summary>Whether Add itself adds inside the row picked (a UI's objects), so each row has its +.</summary>
    public bool AddOnRows { get => (bool)GetValue(AddOnRowsProperty); set => SetValue(AddOnRowsProperty, value); }
    /// <summary>The tutorial's name for what adds inside a row, on the + beside the list's name: its menu has it, and a
    /// row's own is there only while the mouse is on the row.</summary>
    public string? RowAddAnchor { get => (string?)GetValue(RowAddAnchorProperty); set => SetValue(RowAddAnchorProperty, value); }
    public object? FolderText { get => GetValue(FolderTextProperty); set => SetValue(FolderTextProperty, value); }
    public ICommand? FolderCommand { get => (ICommand?)GetValue(FolderCommandProperty); set => SetValue(FolderCommandProperty, value); }
    public object? FolderParameter { get => GetValue(FolderParameterProperty); set => SetValue(FolderParameterProperty, value); }
    public object? FolderTip { get => GetValue(FolderTipProperty); set => SetValue(FolderTipProperty, value); }
    public ICommand? RenameCommand { get => (ICommand?)GetValue(RenameCommandProperty); set => SetValue(RenameCommandProperty, value); }
    public ICommand? DuplicateCommand { get => (ICommand?)GetValue(DuplicateCommandProperty); set => SetValue(DuplicateCommandProperty, value); }
    /// <summary>What Duplicate does, where it is not a record beside the
    /// selected one - a node with everything under it.</summary>
    public object? DuplicateTip { get => GetValue(DuplicateTipProperty); set => SetValue(DuplicateTipProperty, value); }
    /// <summary>
    /// Whether the window's keys go to this head's list, where a tab has two lists a key could mean - a dialogue or
    /// one of its nodes. They go to the one clicked last, and that list's + line is drawn in the heading colour, so
    /// which one it is can be seen rather than guessed. Null with no such twin.
    /// </summary>
    public bool? KeysActive { get => (bool?)GetValue(KeysActiveProperty); set => SetValue(KeysActiveProperty, value); }
    public object? DeleteText { get => GetValue(DeleteTextProperty); set => SetValue(DeleteTextProperty, value); }
    public ICommand? DeleteCommand { get => (ICommand?)GetValue(DeleteCommandProperty); set => SetValue(DeleteCommandProperty, value); }
    public object? DeleteTip { get => GetValue(DeleteTipProperty); set => SetValue(DeleteTipProperty, value); }
    /// <summary>What Del and a row's red X do, given the row, when that is
    /// not quite the Delete button: on the Characters tab a character's row
    /// removes the character and an outfit's row the outfit.</summary>
    public ICommand? DeleteKeyCommand { get => (ICommand?)GetValue(DeleteKeyCommandProperty); set => SetValue(DeleteKeyCommandProperty, value); }
    public ICommand? CopyCommand { get => (ICommand?)GetValue(CopyCommandProperty); set => SetValue(CopyCommandProperty, value); }
    public ICommand? PasteCommand { get => (ICommand?)GetValue(PasteCommandProperty); set => SetValue(PasteCommandProperty, value); }
    /// <summary>The list's name (a Theme.ListTitle, and whatever sits beside it). A list without one - a conversation's
    /// lines, a quest's tasks, under a heading of their panel's - has no + up here, only its last line's.</summary>
    public UIElement? Heading { get => (UIElement?)GetValue(HeadingProperty); set => SetValue(HeadingProperty, value); }
    /// <summary>The list's filter: with one, the search box is here under its name.</summary>
    public object? Filter { get => GetValue(FilterProperty); set => SetValue(FilterProperty, value); }
    /// <summary>The list this is the head of: its keys are bound on it, and its last line made.</summary>
    public UIElement? List { get => (UIElement?)GetValue(ListProperty); set => SetValue(ListProperty, value); }

    /// <summary>A button of the list's own that adds something - "+ Voice", "+ Vanilla", a menu of shapes - so it is
    /// with Add.</summary>
    public static readonly DependencyProperty AfterAddProperty =
        DependencyProperty.RegisterAttached("AfterAdd", typeof(bool), typeof(NavigatorBar), new PropertyMetadata(false));
    public static void SetAfterAdd(DependencyObject o, bool value) => o.SetValue(AfterAddProperty, value);
    public static bool GetAfterAdd(DependencyObject o) => (bool)o.GetValue(AfterAddProperty);

    /// <summary>One of those that adds INSIDE the row picked - an outfit on a character, a line under a line: on the
    /// rows, as their +, rather than in words at the list's end. Its rows are those of <see cref="RowAddForProperty"/>, or all of them.</summary>
    public static readonly DependencyProperty RowAddProperty =
        DependencyProperty.RegisterAttached("RowAdd", typeof(bool), typeof(NavigatorBar), new PropertyMetadata(false));
    public static void SetRowAdd(DependencyObject o, bool value) => o.SetValue(RowAddProperty, value);
    public static bool GetRowAdd(DependencyObject o) => (bool)o.GetValue(RowAddProperty);

    /// <summary>The kind of record whose rows have it (a character's, not an outfit's).</summary>
    public static readonly DependencyProperty RowAddForProperty =
        DependencyProperty.RegisterAttached("RowAddFor", typeof(Type), typeof(NavigatorBar), new PropertyMetadata(null));
    public static void SetRowAddFor(DependencyObject o, Type? value) => o.SetValue(RowAddForProperty, value);
    public static Type? GetRowAddFor(DependencyObject o) => (Type?)o.GetValue(RowAddForProperty);

    /// <summary>A button of the list's own that moves the row picked: "Up" or "Down", done with Alt and that arrow,
    /// or by dragging the row.</summary>
    public static readonly DependencyProperty MoveProperty =
        DependencyProperty.RegisterAttached("Move", typeof(string), typeof(NavigatorBar), new PropertyMetadata(null));
    public static void SetMove(DependencyObject o, string? value) => o.SetValue(MoveProperty, value);
    public static string? GetMove(DependencyObject o) => (string?)o.GetValue(MoveProperty);

    /// <summary>The buttons as commands, text and tip: what the rows, the list's last line and the + act through. Never
    /// drawn, but in the tree, so what they bind to reaches them.</summary>
    private readonly StackPanel _unseen = new() { Visibility = Visibility.Collapsed };
    private readonly List<FrameworkElement> _variants = new();
    private readonly List<Button> _moves = new();
    private bool _built, _movesBound;

    /// <summary>Every button the list has, in order, none of them drawn here. For tests.</summary>
    internal IEnumerable<Button> Buttons => _unseen.Children.OfType<Button>();

    /// <summary>The standard buttons by role: "add", "folder", "rename", "duplicate", "delete". What shows them is the
    /// rows, the + beside the name and the list's last line.</summary>
    internal Button? Role(string role) => Buttons.FirstOrDefault(b => (string?)b.Tag == "nav:" + role);

    /// <summary>The + beside the list's name - a button, or the menu of what it adds - and the new folder's.</summary>
    internal FrameworkElement? PlusShown { get; private set; }
    internal Button? FolderShown { get; private set; }

    /// <summary>The list's last line.</summary>
    internal NavigatorFoot? Foot { get; private set; }

    /// <summary>What adds inside a row, for its +: one of the list's own, or Add itself. With the rows it is for.</summary>
    internal (Button Button, Type? For)? RowAdd
    {
        get
        {
            if (_variants.OfType<Button>().FirstOrDefault(GetRowAdd) is { } own) return (own, GetRowAddFor(own));
            return AddOnRows && Role("add") is { } add ? (add, null) : null;
        }
    }

    /// <summary>Add's variants, in order: buttons, and menus of things to add.</summary>
    internal IReadOnlyList<FrameworkElement> Variants => _variants;

    /// <summary>Whether the search box is here, under the name.</summary>
    internal bool HasSearch => Filter != null || BindingOperations.GetBindingBase(this, FilterProperty) != null;

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        var own = Children.OfType<FrameworkElement>().ToList();
        Children.Clear();

        Children.Add(_unseen);
        _unseen.Children.Add(Standard("add", AddTextProperty, AddCommandProperty, AddTipProperty));
        _unseen.Children.Add(Standard("folder", FolderTextProperty, FolderCommandProperty, FolderTipProperty, parameter: FolderParameterProperty));
        _unseen.Children.Add(Standard("rename", null, RenameCommandProperty, null, text: "navigator.rename", tip: "navigator.rename.tip"));
        var duplicate = Standard("duplicate", null, DuplicateCommandProperty, null, text: "navigator.duplicate", tip: "navigator.duplicate.tip");
        if (DuplicateTip != null || BindingOperations.GetBindingBase(this, DuplicateTipProperty) != null)
            duplicate.SetBinding(ToolTipProperty, new Binding(nameof(DuplicateTip)) { Source = this });
        _unseen.Children.Add(duplicate);
        _unseen.Children.Add(Standard("delete", DeleteTextProperty, DeleteCommandProperty, DeleteTipProperty));
        foreach (var o in own)
        {
            _unseen.Children.Add(o);
            if (GetAfterAdd(o)) _variants.Add(o);
            else if (o is Button b && GetMove(b) != null) _moves.Add(b);
        }

        if (Heading is { } heading) Children.Add(Strip(heading));
        if (HasSearch) Children.Add(Search());
        _built = true;
        BindMoves();
        MakeFoot();
    }

    /// <summary>The list's name, with the + and the new folder at its right.</summary>
    private DockPanel Strip(UIElement heading)
    {
        var strip = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 4, 0) };
        DockPanel.SetDock(buttons, Dock.Right);

        PlusShown = Plus();
        PlusShown.SetBinding(VisibilityProperty, new Binding(nameof(AddCommand)) { Source = this, Converter = HasValue.Instance });
        PlusShown.SetBinding(TutorialAnchor.IdProperty, new Binding(nameof(RowAddAnchor)) { Source = this });
        buttons.Children.Add(PlusShown);

        FolderShown = Icon("\uE8F4", "strip:folder");
        FolderShown.SetBinding(Button.CommandProperty, new Binding(nameof(FolderCommand)) { Source = this });
        FolderShown.SetBinding(Button.CommandParameterProperty, new Binding(nameof(FolderParameter)) { Source = this });
        FolderShown.SetBinding(ToolTipProperty, Tip(Role("folder")!, null));
        FolderShown.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(FolderText)) { Source = this });
        FolderShown.SetBinding(VisibilityProperty, new Binding(nameof(FolderCommand)) { Source = this, Converter = HasValue.Instance });
        buttons.Children.Add(FolderShown);

        strip.Children.Add(buttons);
        strip.Children.Add(heading);
        return strip;
    }

    private static Button Icon(string glyph, string tag)
    {
        var button = new Button { Tag = tag, Content = Glyph(glyph) };
        button.SetResourceReference(StyleProperty, "Theme.ListHeadIcon");
        return button;
    }

    /// <summary>In its button's or menu's own colour: one made here takes the window's text colour otherwise, the
    /// template's rule for the words being out of its reach.</summary>
    private static TextBlock Glyph(string glyph)
    {
        var text = new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground))
        { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) });
        return text;
    }

    /// <summary>The +: Add itself, or a small menu where the list has more than one thing to add.</summary>
    private FrameworkElement Plus()
    {
        var add = Role("add")!;
        if (_variants.Count == 0)
        {
            var button = Icon("\uE710", "strip:add");
            button.SetBinding(Button.CommandProperty, new Binding(nameof(AddCommand)) { Source = this });
            button.SetBinding(ToolTipProperty, Tip(add, "navigator.addKeys"));
            button.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(AddText)) { Source = this });
            return button;
        }
        // A menu whose one entry is the +: what it opens stays in the window's tree, where the choices' own bindings
        // look for the window, which a button's pop-up menu would not.
        var menu = new Menu { Background = Brushes.Transparent, Tag = "strip:add", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        var plus = new MenuItem { Header = Glyph("\uE710") };
        plus.SetResourceReference(Control.TemplateProperty, "Theme.ListHeadMenuTemplate");
        plus.SetResourceReference(Control.ForegroundProperty, "Theme.TextMuted");
        LocText.Bind(plus, ToolTipProperty, "navigator.plus.tip");
        LocText.Bind(plus, AutomationProperties.NameProperty, "navigator.plus.tip");
        plus.Items.Add(Entry(add));
        foreach (var variant in _variants)
        {
            if (variant is Button b) plus.Items.Add(Entry(b));
            else if (variant is Menu own)
                foreach (var item in own.Items.OfType<MenuItem>().ToList()) { own.Items.Remove(item); plus.Items.Add(item); }
        }
        menu.Items.Add(plus);
        return menu;
    }

    /// <summary>A button as a line of a menu.</summary>
    private static MenuItem Entry(Button button)
    {
        var item = new MenuItem();
        item.SetBinding(HeaderedItemsControl.HeaderProperty, new Binding(nameof(Button.Content)) { Source = button });
        item.SetBinding(MenuItem.CommandProperty, new Binding(nameof(Button.Command)) { Source = button });
        item.SetBinding(MenuItem.CommandParameterProperty, new Binding(nameof(Button.CommandParameter)) { Source = button });
        item.SetBinding(ToolTipProperty, new Binding(nameof(ToolTip)) { Source = button });
        item.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = button });
        return item;
    }

    /// <summary>A button's words, its key and its tip, for one drawn as an icon alone; the tip and key for one whose
    /// words are on it.</summary>
    internal static MultiBinding Tip(Button button, string? keysText, bool words = true)
    {
        var tip = new MultiBinding { Converter = WordsKeyTip.Instance };
        tip.Bindings.Add(words ? new Binding(nameof(Button.Content)) { Source = button } : new Binding { Source = "" });
        tip.Bindings.Add(new Binding(nameof(ToolTip)) { Source = button });
        if (keysText != null) tip.Bindings.Add(LocText.Of(keysText));
        return tip;
    }

    /// <summary>"+ Place (Ins)" over its tip, with whichever of the three there are.</summary>
    private sealed class WordsKeyTip : IMultiValueConverter
    {
        public static readonly WordsKeyTip Instance = new();

        public object? Convert(object?[] values, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        {
            string name = values[0] as string ?? "", tip = values[1] as string ?? "";
            string key = values.Length > 2 ? values[2] as string ?? "" : "";
            string first = name.Length > 0 ? name : tip;
            if (key.Length > 0) first = first.Length > 0 ? Loc.F("rowTools.withKey", "tip", first, "keys", key) : key;
            string all = name.Length > 0 && tip.Length > 0 ? first + Environment.NewLine + tip : first;
            return all.Length == 0 ? null : all;
        }

        public object?[] ConvertBack(object? value, Type[] targetTypes, object? parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>The search box, its tip ending with the keys the list answers.</summary>
    private ContentControl Search()
    {
        var search = new ContentControl { Focusable = false };
        search.SetBinding(DataContextProperty, new Binding(nameof(Filter)) { Source = this });
        search.SetResourceReference(Control.TemplateProperty, "SidebarSearchTemplate");
        search.Loaded += (_, _) =>
        {
            if (search.Template?.FindName("SearchBox", search) is not TextBox box || box.Tag is NavigatorBar) return;
            box.Tag = this;
            box.ToolTipOpening += (_, _) => box.ToolTip = SearchTip();
        };
        return search;
    }

    /// <summary>What the search box's tip says.</summary>
    internal string SearchTip()
        => Loc.T("sidebarSearch.filterListMatchesFolder.tip") + Environment.NewLine + Environment.NewLine + KeysText();

    /// <summary>A standard button.</summary>
    private Button Standard(string role, DependencyProperty? textProp, DependencyProperty commandProp,
                            DependencyProperty? tipProp, string? text = null, string? tip = null, DependencyProperty? parameter = null)
    {
        var button = new Button { Tag = "nav:" + role };
        if (textProp != null) button.SetBinding(ContentControl.ContentProperty, new Binding(textProp.Name) { Source = this });
        if (text != null) LocText.Bind(button, ContentControl.ContentProperty, text);
        if (tipProp != null) button.SetBinding(ToolTipProperty, new Binding(tipProp.Name) { Source = this });
        if (tip != null) LocText.Bind(button, ToolTipProperty, tip);
        button.SetBinding(Button.CommandProperty, new Binding(commandProp.Name) { Source = this });
        if (parameter != null) button.SetBinding(Button.CommandParameterProperty, new Binding(parameter.Name) { Source = this });
        return button;
    }

    /// <summary>The text of the key that does what a row's button does; null where there is none.</summary>
    internal static string? KeyTextOf(string role) => role switch
    {
        "addInside" => "navigator.addInsideKeys",
        "rename" => "navigator.renameKeys",
        "duplicate" => "menu.duplicateItem.keys",
        "delete" => "menu.deleteItem.keys",
        _ => null,
    };

    /// <summary>The keys the list answers while it has the keyboard, and only those.</summary>
    internal string KeysText()
    {
        var lines = new List<string> { Loc.T("navigator.keys") };
        if (AddCommand != null) lines.Add(Loc.F("navigator.moreKeys.add", "keys", Loc.T("navigator.addKeys")));
        if (RowAdd != null) lines.Add(Loc.F("navigator.moreKeys.addInside", "keys", Loc.T("navigator.addInsideKeys")));
        if (RenameCommand != null) lines.Add(Loc.T("navigator.moreKeys.rename"));
        if (DuplicateCommand != null) lines.Add(Loc.F("navigator.moreKeys.duplicate", "keys", Loc.T("menu.duplicateItem.keys")));
        if (DeleteCommand != null || DeleteKeyCommand != null) lines.Add(Loc.F("navigator.moreKeys.delete", "keys", Loc.T("menu.deleteItem.keys")));
        if (CopyCommand != null && PasteCommand != null) lines.Add(Loc.T("navigator.moreKeys.copyPaste"));
        if (_moves.Count > 0) lines.Add(Loc.F("navigator.moreKeys.move", "up", Loc.T("navigator.moveUpKeys"), "down", Loc.T("navigator.moveDownKeys")));
        if (RenameCommand != null) lines.Add(Loc.T("navigator.moreKeys.f12"));
        lines.Add(Loc.T("navigator.moreKeys.undo"));
        return string.Join(Environment.NewLine, lines);
    }

    private void BindKeys(UIElement? list)
    {
        if (list == null) return;
        // The records' own buttons find this from their list (RowTools, 2.0.0).
        RowTools.SetBar(list, this);
        void On(Key key, ModifierKeys mods, Func<ICommand?> command, Func<object?>? parameter = null)
            => list.InputBindings.Add(new KeyBinding(new Deferred(command, parameter), key, mods));

        On(Key.Insert, ModifierKeys.None, () => AddCommand);
        On(Key.Insert, ModifierKeys.Shift, () => RowAdd?.Button.Command);
        On(Key.F2, ModifierKeys.None, () => RenameCommand);
        On(Key.F12, ModifierKeys.None, () => RenameCommand);
        On(Key.D, ModifierKeys.Control, () => DuplicateCommand);
        // A Del of its own is handed the row picked, as a row's red X hands it its row.
        On(Key.Delete, ModifierKeys.None, () => DeleteKeyCommand ?? DeleteCommand,
           () => DeleteKeyCommand == null ? null : list switch
           {
               TreeView tree => tree.SelectedItem,
               System.Windows.Controls.Primitives.Selector selector => selector.SelectedItem,
               _ => null,
           });
        On(Key.C, ModifierKeys.Control, () => CopyCommand);
        On(Key.V, ModifierKeys.Control, () => PasteCommand);
        BindMoves();
        MakeFoot();
    }

    /// <summary>Alt with the up and down arrows, on a list whose rows are in an order of the author's.</summary>
    private void BindMoves()
    {
        if (!_built || _movesBound || List is not { } list || _moves.Count == 0) return;
        _movesBound = true;
        foreach (var move in _moves)
            list.InputBindings.Add(new KeyBinding(new Deferred(() => move.Command), GetMove(move) == "Up" ? Key.Up : Key.Down, ModifierKeys.Alt));
    }

    /// <summary>The list's last line, in the panel the list is in.</summary>
    private void MakeFoot()
    {
        if (!_built || Foot != null || List is not FrameworkElement { Parent: ListWithFoot host }) return;
        Foot = host.MakeFoot(this);
    }

    /// <summary>
    /// A key's command, read when the key is pressed: the commands here are
    /// bound, and the binding may not have arrived when the list does. Plain
    /// <see cref="ICommand"/> on purpose - the command it hands on to raises
    /// the undo checkpoint itself, and doing it twice made the first Ctrl+Z
    /// appear to do nothing (see the window's shortcuts).
    /// </summary>
    private sealed class Deferred : ICommand
    {
        private readonly Func<ICommand?> _command;
        private readonly Func<object?>? _parameter;
        public Deferred(Func<ICommand?> command, Func<object?>? parameter = null) { _command = command; _parameter = parameter; }
        public bool CanExecute(object? parameter) => _command()?.CanExecute(_parameter?.Invoke() ?? parameter) == true;
        public void Execute(object? parameter) => _command()?.Execute(_parameter?.Invoke() ?? parameter);
        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }
    }

    internal sealed class HasValue : IValueConverter
    {
        public static readonly HasValue Instance = new();
        public object Convert(object? value, Type t, object? p, System.Globalization.CultureInfo c)
            => value == null ? Visibility.Collapsed : Visibility.Visible;
        public object ConvertBack(object? value, Type t, object? p, System.Globalization.CultureInfo c)
            => throw new NotSupportedException();
    }
}
