using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace SMSModForge.ViewModel;

/// <summary>
/// What a sidebar search box needs from a tree row. The editor grew several
/// parallel tree hierarchies (unit folders, dialogues, variables, integration
/// rules, characters/outfits) that share a shape but not a base class; this is
/// the small surface the filter needs, so one implementation serves them all.
/// </summary>
public interface IFilterableTreeNode
{
    /// <summary>False hides the row — the shared tree-item style binds
    /// Visibility to this.</summary>
    bool IsFilteredIn { get; set; }

    bool IsExpanded { get; set; }

    /// <summary>Text the search matches against (folder name / item label).</summary>
    string FilterKey { get; }

    /// <summary>Child rows; empty for a leaf.</summary>
    IEnumerable<IFilterableTreeNode> FilterChildren { get; }

    /// <summary>The record this row is, which the list's filters (<see cref="FilterFacet"/>) look at; null for a
    /// folder, and for a row that is part of the record above it (an outfit under its character).</summary>
    object? FilterRecord => null;

    /// <summary>Remember / restore the manual expand state, so filtering can
    /// force folders open and clearing the box puts them back.</summary>
    void StashExpansion();
    void RestoreExpansion();
}

/// <summary>
/// Backs one sidebar search box. Holds the text and re-applies it over a live
/// tree, flipping row visibility rather than rebuilding — so selection,
/// expansion and drag-drop state all survive typing.
/// <para/>
/// A folder stays visible when its own name matches OR any descendant matches,
/// which keeps hits in context; a folder that matches by name shows its whole
/// contents.
/// <para/>
/// And the list's filters beside the box (2.0.0, <see cref="FilterFacet"/>): a record shows only when it has one of
/// the values chosen in each filter something is chosen in, as well as matching the words; a folder shows while
/// something in it does.
/// </summary>
public sealed class TreeFilterViewModel : ObservableObject
{
    private readonly Func<IEnumerable<IFilterableTreeNode>> _roots;

    public TreeFilterViewModel(Func<IEnumerable<IFilterableTreeNode>> roots)
    {
        _roots = roots;
        ClearFilterCommand = new RelayCommand(() => FilterText = "");
        ClearAllCommand = new RelayCommand(Clear);
        Facets.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasFacets));
    }

    private string _filterText = "";
    public string FilterText
    {
        get => _filterText;
        set
        {
            value ??= "";
            if (_filterText == value) return;
            bool wasFiltering = HasFilter;
            _filterText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasText));
            OnPropertyChanged(nameof(HasFilter));
            Apply(wasFiltering);
        }
    }

    /// <summary>Words typed in the box.</summary>
    public bool HasText => _filterText.Length > 0;

    /// <summary>Anything narrowing the list: words, or a filter's choice.</summary>
    public bool HasFilter => HasText || AnyChosen;

    public RelayCommand ClearFilterCommand { get; }

    /// <summary>The words and every filter's choices taken away.</summary>
    public RelayCommand ClearAllCommand { get; }

    // ── The filters beside the box ───────────────────────────────────────

    /// <summary>The list's filters, in the order they are shown.</summary>
    public ObservableCollection<FilterFacet> Facets { get; } = new();

    public bool HasFacets => Facets.Count > 0;

    /// <summary>The choices made, each shown under the box with its own ✕.</summary>
    public ObservableCollection<FilterOption> Chosen { get; } = new();

    public bool AnyChosen => Chosen.Count > 0;

    /// <summary>A filter for the list, shown under its button beside the box.</summary>
    public void AddFacet(FilterFacet facet)
    {
        facet.Changed += () =>
        {
            bool was = HasFilter;   // before the choice: Chosen is not in step yet
            SyncChosen();
            Apply(was);
        };
        Facets.Add(facet);
    }

    private bool _isOpen;

    /// <summary>The filters' panel is open under the box (its button beside the box). Opening it works the choices
    /// out again from the records in the list now.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value) return;
            if (value) RefreshFacets();
            _isOpen = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowsChosen));
        }
    }

    /// <summary>The choices made are shown under the box, each with its ✕: while the panel, which shows them
    /// itself, is shut.</summary>
    public bool ShowsChosen => AnyChosen && !_isOpen;

    /// <summary>The filters' choices worked out again from the records in the list now.</summary>
    public void RefreshFacets()
    {
        var records = Records().ToList();
        foreach (var f in Facets) f.Refresh(records);
    }

    /// <summary>Everything taken away: the words and the choices; every row shows again.</summary>
    public void Clear()
    {
        bool was = HasFilter;
        _filterText = "";
        foreach (var f in Facets) f.ClearQuietly();
        SyncChosen();
        OnPropertyChanged(nameof(FilterText));
        OnPropertyChanged(nameof(HasText));
        OnPropertyChanged(nameof(HasFilter));
        Apply(was);
    }

    private void SyncChosen()
    {
        var now = Facets.SelectMany(f => f.Options).Where(o => o.IsOn).ToList();
        if (!now.SequenceEqual(Chosen))
        {
            Chosen.Clear();
            foreach (var o in now) Chosen.Add(o);
        }
        OnPropertyChanged(nameof(AnyChosen));
        OnPropertyChanged(nameof(ShowsChosen));
        OnPropertyChanged(nameof(HasFilter));
    }

    private IEnumerable<object> Records()
    {
        var stack = new Stack<IFilterableTreeNode>((_roots()?.ToList() ?? new List<IFilterableTreeNode>()).AsEnumerable().Reverse());
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (n.FilterRecord is { } record) yield return record;
            foreach (var c in n.FilterChildren.Reverse()) stack.Push(c);
        }
    }

    private bool PassesFacets(object record)
    {
        foreach (var f in Facets)
            if (!f.Passes(record)) return false;
        return true;
    }

    /// <summary>Re-run the current filter — call after the tree is rebuilt, or
    /// the fresh nodes would all show regardless of the box.</summary>
    public void Reapply()
    {
        if (HasFilter) Apply(wasFiltering: true);
    }

    private void Apply(bool wasFiltering)
    {
        var roots = _roots()?.ToList() ?? new List<IFilterableTreeNode>();
        if (!HasFilter)
        {
            foreach (var r in roots) Clear(r);
            return;
        }
        if (!wasFiltering)
            foreach (var r in roots) Stash(r);
        foreach (var r in roots) Match(r, named: false, vouched: false);
    }

    private static void Stash(IFilterableTreeNode n)
    {
        n.StashExpansion();
        foreach (var c in n.FilterChildren) Stash(c);
    }

    private static void Clear(IFilterableTreeNode n)
    {
        n.IsFilteredIn = true;
        n.RestoreExpansion();
        foreach (var c in n.FilterChildren) Clear(c);
    }

    private bool Hits(IFilterableTreeNode n) => (n.FilterKey ?? "").IndexOf(_filterText, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>
    /// Depth-first visibility pass; returns whether the subtree holds a match, which is what keeps a hit's ancestors
    /// on screen.
    /// </summary>
    /// <param name="named">A folder above it matches the words by name: everything inside it matches them.</param>
    /// <param name="vouched">A record above it passes the filters (an outfit under its character): it is part of
    /// that record. A row no record vouches for shows under a filter's choice only through what is in it.</param>
    private bool Match(IFilterableTreeNode n, bool named, bool vouched)
    {
        if (n.FilterRecord is { } record)
        {
            if (!PassesFacets(record)) { Hide(n); return false; }
            vouched = true;
        }
        bool selfHit = HasText && Hits(n);
        bool words = named || !HasText || selfHit;
        bool facets = vouched || !AnyChosen;

        var children = n.FilterChildren.ToList();
        if (children.Count == 0)
        {
            n.IsFilteredIn = words && facets;
            return n.IsFilteredIn;
        }

        bool childHit = false;
        foreach (var c in children)
            childHit |= Match(c, named || selfHit, vouched);
        n.IsFilteredIn = childHit || (selfHit && facets) || (vouched && words);
        if (n.IsFilteredIn) n.IsExpanded = true;
        return n.IsFilteredIn;
    }

    private static void Hide(IFilterableTreeNode n)
    {
        n.IsFilteredIn = false;
        foreach (var c in n.FilterChildren) Hide(c);
    }
}
