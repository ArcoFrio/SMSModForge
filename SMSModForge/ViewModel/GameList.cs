using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using SMSModForge.Localization;

namespace SMSModForge.ViewModel;

/// <summary>One of the game's own things in a tab's list: what it is, where it is, and the pack's record that changes it.</summary>
public abstract class GameRow : ObservableObject
{
    protected GameRow(string id, string path, string name, string where) { Id = id; Path = path; Name = name; Where = where; }

    /// <summary>What a record that changes it names.</summary>
    public string Id { get; }

    /// <summary>Where the game keeps it, from the scene's root.</summary>
    public string Path { get; }

    public string Name { get; }

    /// <summary>The list's heading over it; empty in a list with no headings.</summary>
    public string Where { get; }

    /// <summary>"Fog - Beach".</summary>
    public string NameAndPlace => Where.Length == 0 ? Name : Loc.F("fx.game.nameAndPlace", "name", Name, "where", Where);

    /// <summary>The pack's record that changes it, or null.</summary>
    public ObservableObject? ChangeRecord { get; private set; }
    public bool IsChanged => ChangeRecord != null;

    /// <summary>What else there is to say of it beside its name ("opens with the story"), or nothing.</summary>
    public virtual string Note => "";

    /// <summary>It can be heard from its row: <see cref="GameList{TRow,TRecord}.PlayCommand"/>.</summary>
    public virtual bool CanPlay => false;

    /// <summary>"changed by Night fog", or nothing.</summary>
    public string ChangedBy { get; private set; } = "";

    internal void SetChange(ObservableObject? change, string said)
    {
        ChangeRecord = change;
        ChangedBy = said;
        OnPropertyChanged(nameof(ChangeRecord));
        OnPropertyChanged(nameof(IsChanged));
        OnPropertyChanged(nameof(ChangedBy));
        ChangeSet();
    }

    /// <summary>What else of the row goes by the record that changes it.</summary>
    protected virtual void ChangeSet() { }

    protected override bool TouchesPack(string? name) => false;
    public override string ToString() => NameAndPlace;
}

/// <summary>
/// The game's own things on a tab, under the pack's (2.0.0, Arco's visual round 2: "not only be able to create new things,
/// but also change everything about the vanilla game", on the tab that makes such things): the game's effects, wallpapers,
/// sounds and tracks. A change to one is a record of the pack's like any other, in the pack's own list. So one the pack
/// changes goes to the record that changes it; any other shows its card beside the list, with the button that makes that
/// record.
/// </summary>
public abstract class GameList<TRow, TRecord> : ObservableObject where TRow : GameRow where TRecord : ObservableObject
{
    private readonly Func<IEnumerable<TRecord>> _records;
    private readonly Action<TRecord> _goTo;
    private readonly Action _showing;

    /// <param name="records">The pack's records of this kind.</param>
    /// <param name="goTo">Picks one of them.</param>
    /// <param name="change">Makes the pack's record that changes a row's.</param>
    /// <param name="showing">A row's card is about to take the pane: the pack's list lets go.</param>
    protected GameList(Func<IEnumerable<TRecord>> records, Action<TRecord> goTo, Action<TRow> change, Action showing)
    {
        _records = records; _goTo = goTo; _showing = showing;
        ClearFilterCommand = new RelayCommand(() => FilterText = "");
        ClearAllCommand = ClearFilterCommand;   // words are all there is to clear: these lists have no filters beside the box
        ChangeCommand = new RelayCommand(() => { if (_selected is { } row && (AlwaysCard || !row.IsChanged)) change(row); });
    }

    public RelayCommand ClearFilterCommand { get; }
    public RelayCommand ClearAllCommand { get; }

    /// <summary>The card's button: a record of the pack's that changes the one shown.</summary>
    public RelayCommand ChangeCommand { get; }

    /// <summary>What the play button on a row does, for a list of things to hear.</summary>
    public virtual System.Windows.Input.ICommand? PlayCommand => null;

    // ── What each tab's list says of its own ───────────────────────────────────────────────────

    /// <summary>Every one of the game's, in order. Asked again when the editor's language changes.</summary>
    protected abstract IEnumerable<TRow> MakeRows();

    /// <summary>The <see cref="GameRow.Id"/> a record of the pack's changes, or null for one that changes nothing.</summary>
    protected abstract string? IdChangedBy(TRecord record);

    /// <summary>A record's name, as the pack's list shows it.</summary>
    protected abstract string NameOf(TRecord record);

    /// <summary>What a row says of the record that changes it: "changed by Night fog".</summary>
    protected virtual string ChangedBy(TRecord record) => Loc.F("fx.game.changedBy", "name", NameOf(record));

    /// <summary>The text key of the list's heading ({count}, {changed}).</summary>
    protected abstract string HeadingKey { get; }

    /// <summary>One the pack changes shows its card like any other: the record that changes it is on another tab, and a click
    /// in a list leads to none.</summary>
    protected virtual bool AlwaysCard => false;

    /// <summary>The picked one's card is up, or gone (null).</summary>
    protected virtual void CardIs(TRow? row) { }

    /// <summary>What else about the card changed with it.</summary>
    protected virtual void CardChanged()
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(ShowsCard));
    }

    // ── The rows ───────────────────────────────────────────────────────────────────────────────

    private string? _madeIn;

    /// <summary>Empty until the tab is first opened (<see cref="Refresh"/>).</summary>
    public IReadOnlyList<TRow> Rows { get; private set; } = Array.Empty<TRow>();

    public ICollectionView? View { get; private set; }

    public string Heading => Loc.F(HeadingKey, "count", Rows.Count, "changed", Rows.Count(r => r.IsChanged));

    /// <summary>Read again what the pack changes.</summary>
    public void Refresh()
    {
        // Their words are the editor's: another language makes them again.
        if (Rows.Count == 0 || _madeIn != Loc.T(HeadingKey))
        {
            _madeIn = Loc.T(HeadingKey);
            Rows = MakeRows().ToArray();
            var view = new ListCollectionView((System.Collections.IList)Rows) { Filter = o => Shows((TRow)o) };
            if (Rows.Any(r => r.Where.Length > 0)) view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(GameRow.Where)));
            View = view;
            OnPropertyChanged(nameof(Rows));
            OnPropertyChanged(nameof(View));
        }
        var changes = new Dictionary<string, TRecord>(StringComparer.Ordinal);
        foreach (var r in _records())
            if (IdChangedBy(r) is { } id) changes.TryAdd(id, r);
        bool moved = false;
        foreach (var row in Rows)
        {
            changes.TryGetValue(row.Id, out var change);
            moved |= row.IsChanged != (change != null);
            // A renamed one too: its name is in the row's words.
            if (change != null || row.IsChanged) row.SetChange(change, change == null ? "" : ChangedBy(change));
        }
        if (moved && OnlyChanged) View?.Refresh();
        if (_selected != null && !Rows.Contains(_selected)) Selected = null;
        else if (AlwaysCard) { }
        // The one whose card is up is changed now (the card's button, a redo): its record takes the pane. The one whose record
        // was up is the game's own again (removed, undone): the list lets go, so a click on it brings its card.
        else if (_selected?.ChangeRecord is TRecord made && ShowsCard) { Card(false); CardChanged(); _goTo(made); }
        else if (_selected is { IsChanged: false } && !ShowsCard) Selected = null;
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(None));
    }

    // ── Narrowing it: the names the sidebar's search box binds (SidebarSearchTemplate) ─────────

    private string _filterText = "";

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (!SetField(ref _filterText, value ?? "")) return;
            OnPropertyChanged(nameof(HasText));
            OnPropertyChanged(nameof(HasFilter));
            View?.Refresh();
            OnPropertyChanged(nameof(None));
        }
    }

    public bool HasText => _filterText.Length > 0;
    public bool HasFilter => HasText;
    public bool HasFacets => false;
    public bool AnyChosen => false;
    public bool ShowsChosen => false;
    public IReadOnlyList<object> Chosen => Array.Empty<object>();
    public IReadOnlyList<object> Facets => Array.Empty<object>();
    public bool IsOpen { get => false; set { } }

    private bool _onlyChanged;

    /// <summary>Only the ones the pack changes.</summary>
    public bool OnlyChanged
    {
        get => _onlyChanged;
        set { if (SetField(ref _onlyChanged, value)) { View?.Refresh(); OnPropertyChanged(nameof(None)); } }
    }

    /// <summary>What is asked for leaves nothing in the list.</summary>
    public bool None => View is { IsEmpty: true };

    /// <summary>Whether a word typed in the box is one of a row's.</summary>
    protected virtual bool HasWord(TRow row, string word)
        => row.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || row.Where.Contains(word, StringComparison.CurrentCultureIgnoreCase)
           || row.Path.Contains(word, StringComparison.OrdinalIgnoreCase) || row.Note.Contains(word, StringComparison.CurrentCultureIgnoreCase) || row.ChangedBy.Contains(word, StringComparison.CurrentCultureIgnoreCase);

    private bool Shows(TRow row)
        => (!_onlyChanged || row.IsChanged) && _filterText.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => HasWord(row, word));

    // ── The one picked ─────────────────────────────────────────────────────────────────────────

    private TRow? _selected;

    public TRow? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            _selected = value;
            Card(value != null && (AlwaysCard || !value.IsChanged));
            if (ShowsCard) _showing();   // after the card is there: the pack's list letting go reads this list again
            CardChanged();
            if (!AlwaysCard && value?.ChangeRecord is TRecord change) _goTo(change);
        }
    }

    /// <summary>The pane beside the list is the picked one's card, not a record of the pack's.</summary>
    public bool ShowsCard { get; private set; }

    private void Card(bool up)
    {
        ShowsCard = up;
        CardIs(up ? _selected : null);
    }

    /// <summary>A record of the pack's was picked: the list picks the one it changes, or lets go.</summary>
    internal void Follow(TRecord? picked)
    {
        if (picked == null) return;
        // By what it changes, not by the rows' records: one just made is picked before the rows have been read again.
        string? id = IdChangedBy(picked);
        var row = id == null ? null : Rows.FirstOrDefault(r => r.Id == id);
        if (ReferenceEquals(row, _selected) && !ShowsCard) return;
        _selected = row;
        Card(false);
        CardChanged();
    }

    /// <summary>Looking through the list edits nothing.</summary>
    protected override bool TouchesPack(string? name) => false;
}
