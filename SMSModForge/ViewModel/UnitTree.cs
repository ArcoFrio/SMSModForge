using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Localization;

namespace SMSModForge.ViewModel;

/// <summary>
/// The folder tree of every list in the editor that has folders - places, NPCs, dialogues, scenes, music, sounds,
/// wallpapers, FX, quests, variables, rules. One implementation: the window wires ONE set of selection / drag-drop /
/// multi-select handlers for every tree, and the per-tab differences (key, display text, what selecting a leaf means)
/// are delegates on <see cref="UnitTreeController"/>. The Dialogues, Variables and Rules lists had copies of their own
/// until 2.0.0, and behaved differently for it (Arco's visual round: "One shared folder control for every tab that has
/// folders, so none behaves differently"): a renamed variable left its folder, two of them kept no selection.
/// </summary>
public abstract class UnitTreeItem : ObservableObject, IFilterableTreeNode
{
    /// <summary>Text the sidebar search matches — folder name / leaf label.</summary>
    public abstract string FilterKey { get; }
    public abstract System.Collections.Generic.IEnumerable<IFilterableTreeNode> FilterChildren { get; }

    /// <summary>The record the list's filters look at: a leaf's; none for a folder.</summary>
    public virtual object? FilterRecord => null;

    private bool _isExpanded = true;
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded == value) return; _isExpanded = value; OnPropertyChanged(); }
    }

    private bool _isSelected;
    /// <summary>
    /// The TreeView's own single selection, as a property the view model can
    /// SET as well as read.
    /// <para/>
    /// Without this, selection only ever travelled one way - the control told
    /// the view model, and nothing could tell the control. That is what made a
    /// sidebar with two lists possible to get stuck in: picking a row in the
    /// other list cleared this tree's selection in the view model but left the
    /// row highlighted here, so clicking it again was not a CHANGE and raised
    /// no event. With one item in each list there was then no way back.
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected == value) return; _isSelected = value; OnPropertyChanged(); }
    }

    private bool _isMultiSelected;
    /// <summary>Ctrl/Shift multi-selection for group folder moves. The TreeView's own selection stays single and keeps
    /// driving the detail pane; Ctrl/Shift only mark extra rows, and dropping any marked row moves the whole group.</summary>
    public bool IsMultiSelected
    {
        get => _isMultiSelected;
        set { if (_isMultiSelected == value) return; _isMultiSelected = value; OnPropertyChanged(); }
    }

    private bool _isFilteredIn = true;
    /// <summary>Whether the sidebar's search box currently shows this row. The
    /// shared tree-item style binds Visibility to it, so filtering is a
    /// property flip rather than a rebuild — the tree structure, selection and
    /// drag-drop state all survive typing in the box.</summary>
    public bool IsFilteredIn
    {
        get => _isFilteredIn;
        set { if (_isFilteredIn == value) return; _isFilteredIn = value; OnPropertyChanged(); }
    }

    private bool _expandedBeforeFilter = true;
    /// <summary>Remembers the manual expand/collapse state while a filter is
    /// forcing folders open, so clearing the box restores what you had.</summary>
    public void StashExpansion() => _expandedBeforeFilter = IsExpanded;
    public void RestoreExpansion() => IsExpanded = _expandedBeforeFilter;

    /// <summary>The tree this row is in: what its own buttons and its menu act on.</summary>
    public UnitTreeController? Owner { get; internal set; }

    // ── A folder's colour, on the rows under it (2.0.0) ───────────────────

    private string? _tintColor, _branchColor;
    private int _tintDepth, _branchDepth;

    /// <summary>The colour of the folder this row is, or is in nearest that has one ("#RRGGBB"); null for none. The
    /// view draws it fainter the further down it is (<see cref="TintDepth"/>): Arco, "getting more and more subdued
    /// based on hierarchy level".</summary>
    public string? TintColor { get => _tintColor; private set { if (_tintColor == value) return; _tintColor = value; OnPropertyChanged(); } }

    /// <summary>How far below that folder: 0 for its own row, 1 for a row in it, and so on.</summary>
    public int TintDepth { get => _tintDepth; private set { if (_tintDepth == value) return; _tintDepth = value; OnPropertyChanged(); } }

    /// <summary>The colour of the line this row hangs from - its folder's - and how far below the coloured folder
    /// that line is; null at the top of the list, or under no colour.</summary>
    public string? BranchColor { get => _branchColor; private set { if (_branchColor == value) return; _branchColor = value; OnPropertyChanged(); } }

    public int BranchDepth { get => _branchDepth; private set { if (_branchDepth == value) return; _branchDepth = value; OnPropertyChanged(); } }

    internal void Tint(string? color, int depth, string? branch, int branchDepth)
    {
        TintColor = color;
        TintDepth = color == null ? 0 : depth;
        BranchColor = branch;
        BranchDepth = branch == null ? 0 : branchDepth;
    }
}

/// <summary>A folder holding nested folders and unit leaves.</summary>
public sealed class UnitFolderNode : UnitTreeItem, IRenamableFolder
{
    private string _name;
    public UnitFolderNode(string name)
    {
        _name = name ?? "";
        Children.CollectionChanged += (_, __) => OnPropertyChanged(nameof(Label));
    }

    public string Name
    {
        get => _name;
        set { _name = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(Label)); }
    }

    private bool _isRenaming;

    /// <summary>Whether its name is being typed over, in place in the tree.</summary>
    public bool IsRenaming
    {
        get => _isRenaming;
        set { if (_isRenaming == value) return; _isRenaming = value; OnPropertyChanged(); }
    }

    public ObservableCollection<UnitTreeItem> Children { get; } = new();

    private string? _color;

    /// <summary>Its own colour, "#RRGGBB", or null (2.0.0). Saved with the pack's folders.</summary>
    public string? Color
    {
        get => _color;
        set
        {
            value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (_color == value) return;
            _color = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasColor));
        }
    }

    public bool HasColor => _color != null;

    /// <summary>Folder name with its direct-child count, e.g. "Rooms (4)".</summary>
    public string Label => $"{_name} ({Children.Count})";

    public override string FilterKey => _name;
    public override System.Collections.Generic.IEnumerable<IFilterableTreeNode> FilterChildren => Children;
}

/// <summary>A unit leaf wrapping the tab's item view model. Display text is
/// resolved through the owning controller's delegate and tracks the item's
/// own property changes (renames update the tree label live).</summary>
public sealed class UnitLeafNode : UnitTreeItem
{
    private readonly Func<object, string> _displayOf;
    private readonly Func<object, string>? _keyOf;
    private string? _key;

    /// <param name="keyChanged">Told when the record's key is no longer the
    /// one it had: folders remember records by key, so the tree has to write
    /// them again (see <see cref="UnitTreeController.SyncToModel"/>).</param>
    public UnitLeafNode(object item, Func<object, string> displayOf,
                        Func<object, string>? keyOf = null, Action? keyChanged = null)
    {
        Item = item;
        _displayOf = displayOf;
        _keyOf = keyOf;
        _key = keyOf?.Invoke(item);
        if (item is INotifyPropertyChanged inpc)
            inpc.PropertyChanged += (_, __) =>
            {
                OnPropertyChanged(nameof(DisplayText));
                if (_keyOf == null || keyChanged == null) return;
                string now = _keyOf(Item);
                if (now == _key) return;
                _key = now;
                keyChanged();
            };
    }

    public object Item { get; }
    public string DisplayText => _displayOf(Item);
    public override object? FilterRecord => Item;

    public override string FilterKey => DisplayText;
    public override System.Collections.Generic.IEnumerable<IFilterableTreeNode> FilterChildren
        => System.Linq.Enumerable.Empty<IFilterableTreeNode>();
}

/// <summary>
/// The behavior of one tab's folder tree: build from the pack's folder defs
/// + flat item list, keep the tree authoritative while the editor is open,
/// write membership back (by unit key) on sync, and provide the placement /
/// move / removal operations every tree shares. The window's shared
/// handlers only ever talk to this type.
/// <para/>
/// Where a new one goes (2.0.0, Arco's visual round: "a new folder/record is created inside a random folder, and the
/// list does not move to show it - I just get lost finding them"): the bar's Add and its new folder at the top of the
/// list, whatever is picked; a folder's own "+" (<see cref="AddInto"/>, <see cref="AddFolderInto"/>) inside that
/// folder; a duplicate beside its original (<see cref="Beside"/>). Each is then picked and shown: the folders it is in
/// opened, the search let go of if it hides it, and the list scrolled to it (<see cref="ShowRequested"/>).
/// </summary>
public sealed class UnitTreeController : ObservableObject
{
    private readonly Func<System.Collections.IList> _folderDefs;   // live accessor — Pack swaps on load
    private readonly Func<IFolderDef> _newDef;
    private readonly Func<object, string> _keyOf;
    private readonly Func<object, string> _displayOf;
    private readonly Action<object> _onLeafSelected;
    private readonly Action _checkpoint;

    private UnitTreeController(Func<System.Collections.IList> folderDefs, Func<IFolderDef> newDef,
                               Func<object, string> keyOf,
                               Func<object, string> displayOf,
                               Action<object> onLeafSelected,
                               Action checkpoint)
    {
        _folderDefs = folderDefs;
        _newDef = newDef;
        _keyOf = keyOf;
        _displayOf = displayOf;
        _onLeafSelected = onLeafSelected;
        _checkpoint = checkpoint;
        Filter = new TreeFilterViewModel(() => Tree);
    }

    /// <summary>
    /// A tree over one of the pack's folder lists. The lists keep their folders in four shapes on disk
    /// (<see cref="IFolderDef"/>), all read and written here the same way.
    /// </summary>
    public static UnitTreeController Of<TDef>(Func<List<TDef>> folderDefs,
                                              Func<object, string> keyOf,
                                              Func<object, string> displayOf,
                                              Action<object> onLeafSelected,
                                              Action checkpoint)
        where TDef : IFolderDef, new()
        => new(() => folderDefs(), () => new TDef(), keyOf, displayOf, onLeafSelected, checkpoint);

    public ObservableCollection<UnitTreeItem> Tree { get; } = new();

    /// <summary>Backs this tab's sidebar search box.</summary>
    public TreeFilterViewModel Filter { get; }

    private UnitTreeItem? _selected;
    /// <summary>The tree's selected node. Selecting a leaf forwards to the
    /// tab's Selected&lt;Item&gt; property so the detail pane follows.</summary>
    public UnitTreeItem? Selected
    {
        get => _selected;
        set
        {
            // The highlight follows, in both directions. Setting this from the
            // view model - to let go when another list takes over - has to
            // clear the row in the control too, or the next click on that row
            // is not a change and nothing happens.
            if (_selected != null && !ReferenceEquals(_selected, value))
                _selected.IsSelected = false;

            // The control answering Follow's highlight: the record is picked already, and picking it again
            // would read its whole page again.
            bool echo = value != null && ReferenceEquals(value, _selected) && ReferenceEquals(value, _followed);
            _followed = null;
            _selected = value;
            if (value != null) value.IsSelected = true;

            OnPropertyChanged();
            if (!echo && value is UnitLeafNode leaf) _onLeafSelected(leaf.Item);
        }
    }

    private UnitTreeItem? _followed;

    /// <summary>
    /// Light the row of <paramref name="item"/>, picked somewhere else - a tutorial, an undo, a link - opening
    /// the folders it is in, without picking it again. The page showed one record and the list lit another, or
    /// none: a tutorial's "her outfit is chosen" with no row chosen (found by the review of every tutorial step,
    /// 1.10.0). Nothing when it is lit already or is not in this tree.
    /// </summary>
    public void Follow(object? item)
    {
        if (item == null) return;
        if (_selected is UnitLeafNode now && ReferenceEquals(now.Item, item)) return;
        if (FindLeaf(item) is not { } leaf) return;
        if (_selected != null) _selected.IsSelected = false;
        TreePlace.OpenTo<UnitTreeItem>(Tree, leaf, Inside, folder => folder.IsExpanded = true);
        _selected = leaf;
        _followed = leaf;
        leaf.IsSelected = true;
        OnPropertyChanged(nameof(Selected));
    }

    /// <summary>
    /// Let go of the selection without touching the detail pane.
    /// <para/>
    /// Used when a sibling list in the same sidebar takes over: the tree stops
    /// showing a selected row, and whatever the other list picked is what the
    /// pane follows. Deliberately not <c>Selected = null</c>, which would be
    /// the same thing plus a needless notification for a leaf nobody chose.
    /// </summary>
    public void Deselect()
    {
        if (_selected == null) return;
        _selected.IsSelected = false;
        _selected = null;
        OnPropertyChanged(nameof(Selected));
    }

    // ── Build / persist ───────────────────────────────────────────────────

    /// <summary>Rebuild from the pack's folder defs over the current flat
    /// item list. Items not claimed by any folder land at the root.</summary>
    public void Build(System.Collections.IEnumerable items)
    {
        // What is picked, by where it is: every node is about to be another (see TreePlace).
        var picked = _selected;
        var pickedFolder = picked is UnitFolderNode ? TreePlace.FoldersTo<UnitTreeItem>(Tree, picked, Inside, FolderName) : null;
        string? pickedKey = picked is UnitLeafNode pickedLeaf ? _keyOf(pickedLeaf.Item) : null;

        Tree.Clear();
        var byKey = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in items)
        {
            var k = _keyOf(it);
            if (!string.IsNullOrEmpty(k) && !byKey.ContainsKey(k)) byKey[k] = it;
        }
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (IFolderDef f in _folderDefs())
            Tree.Add(BuildFolder(f, byKey, placed));
        foreach (var it in items)
        {
            var k = _keyOf(it);
            if (string.IsNullOrEmpty(k) || !placed.Contains(k))
                Tree.Add(Leaf(it));
        }
        Sort();
        // A rebuild replaces every node, so a live search box has to be
        // re-applied or the new nodes all show regardless of the filter.
        Filter.Reapply();

        if (picked != null)
        {
            UnitTreeItem? again = pickedFolder != null ? TreePlace.FolderAt<UnitTreeItem>(Tree, pickedFolder, Inside, FolderName)
                : !string.IsNullOrEmpty(pickedKey) ? TreePlace.First<UnitTreeItem>(Tree, Inside, n => n is UnitLeafNode l && string.Equals(_keyOf(l.Item), pickedKey, StringComparison.OrdinalIgnoreCase))
                : null;
            // The highlight only: what the tab shows is the tab's to pick.
            _selected = again;
            if (again != null) again.IsSelected = true;
            OnPropertyChanged(nameof(Selected));
        }
    }

    private static IEnumerable<UnitTreeItem>? Inside(UnitTreeItem node) => (node as UnitFolderNode)?.Children;
    private static string? FolderName(UnitTreeItem node) => (node as UnitFolderNode)?.Name;

    private UnitFolderNode BuildFolder(IFolderDef def, Dictionary<string, object> byKey, HashSet<string> placed)
    {
        var node = Folder(def.Name);
        node.Color = def.Color;
        foreach (IFolderDef sub in def.SubFolders)
            node.Children.Add(BuildFolder(sub, byKey, placed));
        foreach (var key in def.Keys)
            if (byKey.TryGetValue(key, out var it) && placed.Add(key))
                node.Children.Add(Leaf(it));
        return node;
    }

    private UnitFolderNode Folder(string name) => new(name) { Owner = this };

    /// <summary>
    /// A leaf for a record, which writes the folders again whenever the
    /// record's key changes.
    /// <para/>
    /// Folders hold their records by key, and a record the author has just
    /// added takes its key from the display name as it is typed. Nothing wrote
    /// the folder after that, so it went on holding the key the record was
    /// born with - and the next time the tree was built from the pack (an
    /// undo, a redo) the record was in no folder and dropped to the top level
    /// (the author, 2026-10-21: a Scene made in a new folder left it).
    /// A leaf left behind by a rebuild may still be listening; writing the
    /// folders from the tree as it is now is right whoever asks.
    /// </summary>
    private UnitLeafNode Leaf(object item) => new(item, _displayOf, _keyOf, SyncToModel) { Owner = this };

    /// <summary>Write the tree's folder structure back into the pack's
    /// folder-def list (membership by unit key; root leaves stay implicit).</summary>
    public void SyncToModel()
    {
        var defs = _folderDefs();
        defs.Clear();
        foreach (var item in Tree)
            if (item is UnitFolderNode fn)
                defs.Add(FolderToDef(fn));
    }

    private IFolderDef FolderToDef(UnitFolderNode fn)
    {
        var def = _newDef();
        def.Name = fn.Name;
        def.Color = fn.Color;
        foreach (var c in fn.Children)
        {
            if (c is UnitFolderNode sub) def.SubFolders.Add(FolderToDef(sub));
            else if (c is UnitLeafNode leaf) def.Keys.Add(_keyOf(leaf.Item));
        }
        return def;
    }

    // ── Shared operations ─────────────────────────────────────────────────

    public void Sort()
    {
        SortLevel(Tree);
        Retint();
    }

    private void SortLevel(ObservableCollection<UnitTreeItem> level)
    {
        var sorted = level
            .OrderBy(i => i is UnitFolderNode ? 0 : 1)   // folders first
            .ThenBy(i => i is UnitFolderNode f ? f.Name : ((UnitLeafNode)i).DisplayText,
                    StringComparer.OrdinalIgnoreCase)
            .ToList();
        // Only when the order is not already this one: clearing a level takes its rows out of the control, and the
        // one picked with them.
        if (sorted.SequenceEqual(level))
        {
            foreach (var i in sorted)
                if (i is UnitFolderNode fn) SortLevel(fn.Children);
            return;
        }
        level.Clear();
        foreach (var i in sorted) level.Add(i);
        foreach (var i in sorted)
            if (i is UnitFolderNode fn) SortLevel(fn.Children);
    }

    /// <summary>Every row's colour from the folders it is in (2.0.0): a coloured folder's own row its colour, the rows in it
    /// the same a level fainter, and so down; a coloured folder inside another starts its own.</summary>
    private void Retint()
    {
        void Walk(IEnumerable<UnitTreeItem> level, string? color, int depth)
        {
            foreach (var item in level)
            {
                if (item is UnitFolderNode { Color: { } own } folder)
                {
                    folder.Tint(own, 0, color, depth - 1);
                    Walk(folder.Children, own, 1);
                }
                else
                {
                    item.Tint(color, depth, color, depth - 1);
                    if (item is UnitFolderNode plain) Walk(plain.Children, color, depth + 1);
                }
            }
        }
        Walk(Tree, null, 0);
    }

    /// <summary>A folder's colour, or none (null): its row and the rows under it, and the pack's folders written.</summary>
    public void SetColor(UnitFolderNode folder, string? color)
    {
        _checkpoint();
        folder.Color = color;
        Retint();
        SyncToModel();
    }

    /// <summary>What a new folder is called - in the pack's own language,
    /// which the editor's owner sets (<see cref="MainViewModel.NewName"/>).</summary>
    public Func<string> NewFolderName { get; set; } = () => Loc.T("common.newFolder");

    /// <summary>The bar's new folder: at the top of the list, whatever is picked.</summary>
    public void AddFolder() => MakeFolder(Tree);

    /// <summary>A folder's own new folder: inside it.</summary>
    public void AddFolderInto(UnitFolderNode parent) => MakeFolder(parent.Children);

    private void MakeFolder(ObservableCollection<UnitTreeItem> into)
    {
        _checkpoint();
        var folder = Folder(NewFolderName());
        into.Add(folder);
        Sort();
        SyncToModel();
        Selected = folder;
        Show(folder);
    }

    private UnitFolderNode? _into;
    private UnitLeafNode? _beside;

    /// <summary>A folder's own "+": the record <paramref name="add"/> makes goes into <paramref name="folder"/>.</summary>
    public void AddInto(UnitFolderNode folder, Action add)
    {
        _into = folder;
        try { add(); }
        finally { _into = null; }
    }

    /// <summary>While the result is held, a record made goes beside <paramref name="original"/>, in its folder: a
    /// duplicate's place.</summary>
    public IDisposable Beside(object? original)
    {
        _beside = original == null ? null : FindLeaf(original);
        return new Undo(() => _beside = null);
    }

    private sealed class Undo : IDisposable
    {
        private Action? _then;
        public Undo(Action then) => _then = then;
        public void Dispose() { _then?.Invoke(); _then = null; }
    }

    /// <summary>Where a new / duplicated / pasted unit lands: a folder's own "+"'s folder; beside the original of a
    /// duplicate; else the top of the list. Never the picked row's folder: that put it wherever the author had last
    /// clicked, out of sight.</summary>
    private ObservableCollection<UnitTreeItem> DropTarget()
    {
        if (_into != null && (Tree.Contains(_into) || ParentChildren(_into) != null)) return _into.Children;
        if (_beside != null && ParentChildren(_beside) is { } with) return with;
        return Tree;
    }

    /// <summary>Insert a just-added unit where it goes, pick it and show it.
    /// NOT a Build() — the new unit isn't in the folder defs yet, so a
    /// rebuild would always bounce it to the root.</summary>
    public void PlaceNew(object itemVm)
    {
        var leaf = Leaf(itemVm);
        DropTarget().Add(leaf);
        Sort();
        SyncToModel();
        Selected = leaf;
        Show(leaf);
        Made?.Invoke(itemVm);
    }

    /// <summary>A record was just made and picked (see <see cref="MainViewModel.RecordMade"/>).</summary>
    public Action<object>? Made { get; set; }

    /// <summary>Asked of the view: bring this row into sight (its folders are open by then).</summary>
    public event Action<UnitTreeItem>? ShowRequested;

    /// <summary>A row put where the author sees it: the folders it is in opened, the search let go of when it hides
    /// the row, and the view asked to scroll to it.</summary>
    public void Show(UnitTreeItem node)
    {
        // The search first: letting go of it puts back the folds it had opened, which could close this row's. Its
        // words and the filters' choices both go when they hide the new row.
        if (Filter.HasFilter)
        {
            Filter.Reapply();
            if (!node.IsFilteredIn) Filter.Clear();
        }
        TreePlace.OpenTo<UnitTreeItem>(Tree, node, Inside, folder => folder.IsExpanded = true);
        ShowRequested?.Invoke(node);
    }

    public UnitLeafNode? FindLeaf(object itemVm) => FindLeafIn(Tree, itemVm);

    private static UnitLeafNode? FindLeafIn(ObservableCollection<UnitTreeItem> coll, object itemVm)
    {
        foreach (var c in coll)
        {
            if (c is UnitLeafNode l && ReferenceEquals(l.Item, itemVm)) return l;
            if (c is UnitFolderNode fn) { var found = FindLeafIn(fn.Children, itemVm); if (found != null) return found; }
        }
        return null;
    }

    /// <summary>Drop the leaf for a removed unit (the unit itself is removed
    /// by the tab's own command). No-op when it isn't in the tree.</summary>
    public void RemoveLeafFor(object itemVm)
    {
        var leaf = FindLeaf(itemVm);
        if (leaf == null) return;
        ParentChildren(leaf)?.Remove(leaf);
        SyncToModel();
        if (ReferenceEquals(Selected, leaf)) Selected = null;
    }

    /// <summary>When a FOLDER is selected: delete it and lift its children
    /// into its place (never deletes the units inside). Returns true when
    /// that's what happened — callers skip their unit-removal path then.</summary>
    public bool RemoveSelectedFolderLiftChildren()
    {
        if (Selected is not UnitFolderNode folder) return false;
        _checkpoint();
        var parent = ParentChildren(folder) ?? Tree;
        int idx = parent.IndexOf(folder);
        parent.Remove(folder);
        foreach (var c in folder.Children.ToList()) parent.Insert(idx++, c);
        Sort();
        SyncToModel();
        Selected = null;
        return true;
    }

    public ObservableCollection<UnitTreeItem>? ParentChildren(UnitTreeItem item)
        => Tree.Contains(item) ? Tree : ParentIn(Tree, item);

    private static ObservableCollection<UnitTreeItem>? ParentIn(
        ObservableCollection<UnitTreeItem> coll, UnitTreeItem item)
    {
        foreach (var c in coll)
            if (c is UnitFolderNode fn)
            {
                if (fn.Children.Contains(item)) return fn.Children;
                var found = ParentIn(fn.Children, item);
                if (found != null) return found;
            }
        return null;
    }

    private static bool IsDescendant(UnitFolderNode folder, UnitTreeItem? maybe)
    {
        if (maybe == null) return false;
        foreach (var c in folder.Children)
        {
            if (c == maybe) return true;
            if (c is UnitFolderNode sub && IsDescendant(sub, maybe)) return true;
        }
        return false;
    }

    /// <summary>Move a dragged item onto a drop target (into a folder, beside
    /// a leaf, or to root when the target is null). A folder can't drop into
    /// itself or a descendant.</summary>
    public void Move(UnitTreeItem dragged, UnitTreeItem? target)
    {
        if (dragged == null || dragged == target) return;

        ObservableCollection<UnitTreeItem> dest;
        UnitFolderNode? destFolder = null;
        if (target is UnitFolderNode f) { dest = f.Children; destFolder = f; }
        else if (target is UnitLeafNode leaf) dest = ParentChildren(leaf) ?? Tree;
        else dest = Tree;

        if (dragged is UnitFolderNode df &&
            (df == destFolder || IsDescendant(df, destFolder) || IsDescendant(df, target)))
            return;

        var from = ParentChildren(dragged);
        if (from == null || from == dest) return;

        _checkpoint();
        from.Remove(dragged);
        dest.Add(dragged);
        if (destFolder != null) destFolder.IsExpanded = true;
        Sort();
        SyncToModel();
    }

    // ── Multi-selection support (shared window handlers) ──────────────────

    public IEnumerable<UnitTreeItem> FlattenAll() => FlattenAllIn(Tree);

    private static IEnumerable<UnitTreeItem> FlattenAllIn(ObservableCollection<UnitTreeItem> coll)
    {
        foreach (var c in coll)
        {
            yield return c;
            if (c is UnitFolderNode fn)
                foreach (var x in FlattenAllIn(fn.Children)) yield return x;
        }
    }

    public IEnumerable<UnitTreeItem> FlattenVisible() => FlattenVisibleIn(Tree);

    private static IEnumerable<UnitTreeItem> FlattenVisibleIn(ObservableCollection<UnitTreeItem> coll)
    {
        foreach (var c in coll)
        {
            yield return c;
            if (c is UnitFolderNode fn && fn.IsExpanded)
                foreach (var x in FlattenVisibleIn(fn.Children)) yield return x;
        }
    }

    public void ClearMultiSelection()
    {
        foreach (var i in FlattenAll()) i.IsMultiSelected = false;
    }

    /// <summary>Group-move every multi-selected item, skipping items already
    /// carried by a multi-selected ancestor folder; dissolves the group.</summary>
    public void MoveMultiSelected(UnitTreeItem? target)
    {
        var group = FlattenAll().Where(i => i.IsMultiSelected).ToList();
        var folders = group.OfType<UnitFolderNode>().ToList();
        foreach (var item in group)
        {
            if (folders.Any(f => f != item && IsDescendant(f, item))) continue;
            Move(item, target);
        }
        ClearMultiSelection();
    }
}
