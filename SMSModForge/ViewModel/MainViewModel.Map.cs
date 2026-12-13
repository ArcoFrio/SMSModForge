using System;
using System.Collections.ObjectModel;
using System.Linq;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>The Map tab's other half (2.0.0, R4): the pack's changes to the game's own map buttons.</summary>
public sealed partial class MainViewModel
{
    /// <summary>The game's map buttons the pack changes.</summary>
    public ObservableCollection<GameMapButtonViewModel> GameMapChanges { get; } = new();

    private GameMapButtonList? _gameMap;

    /// <summary>Every one of the game's map buttons, under the pack's own on the Map tab.</summary>
    public GameMapButtonList GameMap => _gameMap ??= new GameMapButtonList(() => GameMapChanges, row => ChangeGameMapButton(row.Game.Source), GameMapRowPicked);

    private GameMapButtonViewModel? _selectedGameMapButton;

    /// <summary>The changed one picked; picking it lets go of a button of the pack's.</summary>
    public GameMapButtonViewModel? SelectedGameMapButton
    {
        get => _selectedGameMapButton;
        set
        {
            if (ReferenceEquals(_selectedGameMapButton, value)) return;
            _selectedGameMapButton = value;
            if (value != null)
            {
                if (SelectedMapButton != null) SelectedMapButton = null;
                GameMap.Refresh();
                GameMap.Selected = GameMap.RowOf(value.Model.Source);
            }
            OnPropertyChanged();
        }
    }

    private void GameMapRowPicked(GameMapRow? row)
    {
        if (row != null && SelectedMapButton != null) SelectedMapButton = null;
        SelectedGameMapButton = row?.Change;
    }

    /// <summary>The pack's record that changes one of the game's map buttons: made when there is none, and picked.</summary>
    internal GameMapButtonViewModel ChangeGameMapButton(string source)
    {
        var change = GameMapChanges.FirstOrDefault(c => string.Equals(c.Model.Source, source, StringComparison.Ordinal));
        if (change == null)
        {
            var def = new GameMapButtonDef { Source = source };
            Pack.GameMapButtons.Add(def);
            change = new GameMapButtonViewModel(def, RemoveGameMapButton);
            GameMapChanges.Add(change);
            GameMap.Refresh();
        }
        SelectedGameMapButton = change;
        return change;
    }

    /// <summary>The button is the game's again.</summary>
    internal void RemoveGameMapButton(GameMapButtonViewModel change)
    {
        Pack.GameMapButtons.Remove(change.Model);
        GameMapChanges.Remove(change);
        GameMap.Refresh();
        if (ReferenceEquals(SelectedGameMapButton, change)) SelectedGameMapButton = null;
    }

    private void RebindGameMapButtons()
    {
        Reshow(GameMapChanges, Pack.GameMapButtons, b => b.Model, b => new GameMapButtonViewModel(b, RemoveGameMapButton));
        ShowGameMapButtons();
        if (_selectedGameMapButton != null && !GameMapChanges.Contains(_selectedGameMapButton))
            SelectedGameMapButton = GameMap.Selected?.Change;
    }

    /// <summary>The game's buttons read again, once the tab has been opened: the first look reads the game's screen.</summary>
    private void ShowGameMapButtons()
    {
        if (SelectedTabIndex == MainTab.MapButtons || GameMap.Rows.Count > 0) GameMap.Refresh();
    }
}
