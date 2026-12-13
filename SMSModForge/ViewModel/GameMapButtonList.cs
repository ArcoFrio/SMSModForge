using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;

namespace SMSModForge.ViewModel;

/// <summary>One of the game's map buttons in the Map tab's list: what it is, and the pack's changes to it.</summary>
public sealed class GameMapRow : ObservableObject
{
    internal GameMapRow(GameMapButtons.Entry game, Action<GameMapRow> change)
    {
        Game = game;
        ChangeCommand = new RelayCommand(() => change(this), () => !IsChanged);
    }

    public GameMapButtons.Entry Game { get; }

    /// <summary>Makes the pack's record that changes it.</summary>
    public RelayCommand ChangeCommand { get; }

    public bool IsDistrict => Game.IsDistrict;

    /// <summary>The words on it in the game.</summary>
    public string Name => Game.Words;

    /// <summary>Where it leads, beside its name, unless that says the same; for one the game never shows, that.</summary>
    public string Leads
    {
        get
        {
            if (Game.NeverShown) return Loc.T("mapButtons.game.neverShown");
            string to = Game.Level is { } level ? VanillaPlaces.FindByGoName(level)?.DisplayName ?? level : "";
            return string.Equals(to, Name, StringComparison.OrdinalIgnoreCase) ? "" : to;
        }
    }

    /// <summary>The pack's changes to it, or null.</summary>
    public GameMapButtonViewModel? Change { get; private set; }
    public bool IsChanged => Change != null;

    private bool _isPicked;

    /// <summary>The one picked, here or on the map: its row or card is marked.</summary>
    public bool IsPicked
    {
        get => _isPicked;
        internal set { if (_isPicked != value) { _isPicked = value; OnPropertyChanged(); } }
    }

    internal void SetChange(GameMapButtonViewModel? change)
    {
        if (ReferenceEquals(Change, change)) return;
        Change = change;
        OnPropertyChanged(nameof(Change));
        OnPropertyChanged(nameof(IsChanged));
    }

    protected override bool TouchesPack(string? name) => false;
    public override string ToString() => Name;
}

/// <summary>
/// The game's own map buttons on the Map tab (2.0.0, Arco's visual round 2, R4: "change the game's districts, place
/// buttons and where they lead ... have it right on the tab"), under the pack's: each district and the places in its
/// ring. One the pack changes is a card where its row was; any other has a button that makes it one.
/// </summary>
public sealed class GameMapButtonList : ObservableObject
{
    private readonly Func<IEnumerable<GameMapButtonViewModel>> _changes;
    private readonly Action<GameMapRow> _change;
    private readonly Action<GameMapRow?> _picked;

    public GameMapButtonList(Func<IEnumerable<GameMapButtonViewModel>> changes, Action<GameMapRow> change, Action<GameMapRow?> picked)
    {
        _changes = changes; _change = change; _picked = picked;
    }

    /// <summary>Empty until the tab is first opened (<see cref="Refresh"/>).</summary>
    public IReadOnlyList<GameMapRow> Rows { get; private set; } = Array.Empty<GameMapRow>();

    /// <summary>Those shown: every one, or only the pack's changes.</summary>
    public IReadOnlyList<GameMapRow> Shown { get; private set; } = Array.Empty<GameMapRow>();

    public int Changed => Rows.Count(r => r.IsChanged);
    public string ChangedText => Changed > 0 ? Loc.F("mapButtons.game.changedCount", "n", Changed) : "";

    private bool _onlyChanged;
    public bool OnlyChanged
    {
        get => _onlyChanged;
        set { if (_onlyChanged != value) { _onlyChanged = value; OnPropertyChanged(); Filter(); } }
    }

    /// <summary>Read again what the pack changes.</summary>
    public void Refresh()
    {
        var changes = new Dictionary<string, GameMapButtonViewModel>(StringComparer.Ordinal);
        foreach (var c in _changes()) changes.TryAdd(c.Model.Source, c);
        // One that changes a button this game does not have is listed too, at the end: a person can see it and remove it.
        var unknown = changes.Keys.Where(s => GameMapButtons.Find(s) == null).OrderBy(s => s, StringComparer.Ordinal).ToList();
        if (Rows.Count == 0 || !unknown.SequenceEqual(Rows.Skip(GameMapButtons.All.Count).Select(r => r.Game.Source)))
        {
            var known = Rows.Count > 0 ? Rows.Take(GameMapButtons.All.Count) : GameMapButtons.All.Select(g => new GameMapRow(g, _change));
            Rows = known.Concat(unknown.Select(s => new GameMapRow(
                new GameMapButtons.Entry(s, s.StartsWith(GameMapButtonDef.Districts, StringComparison.Ordinal), s, s, null, s, null, 0, 0, 0, 0), _change))).ToArray();
            OnPropertyChanged(nameof(Rows));
        }
        foreach (var row in Rows)
        {
            changes.TryGetValue(row.Game.Source, out var change);
            row.SetChange(change);
        }
        Filter();
        OnPropertyChanged(nameof(Changed));
        OnPropertyChanged(nameof(ChangedText));
    }

    private void Filter()
    {
        var shown = OnlyChanged ? Rows.Where(r => r.IsChanged).ToArray() : Rows;
        if (shown.SequenceEqual(Shown)) return;
        Shown = shown;
        OnPropertyChanged(nameof(Shown));
    }

    public GameMapRow? RowOf(string? source) => Rows.FirstOrDefault(r => string.Equals(r.Game.Source, source, StringComparison.Ordinal));

    private GameMapRow? _selected;

    /// <summary>The button picked, in the list or on the map.</summary>
    public GameMapRow? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            if (_selected != null) _selected.IsPicked = false;
            _selected = value;
            if (value != null) value.IsPicked = true;
            // One picked on the map while only the changed are listed is listed too, or the pick shows nowhere.
            if (value is { IsChanged: false } && OnlyChanged) OnlyChanged = false;
            OnPropertyChanged();
            _picked(value);
        }
    }

    protected override bool TouchesPack(string? name) => false;
}
