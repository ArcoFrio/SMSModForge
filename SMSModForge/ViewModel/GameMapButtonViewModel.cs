using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;

namespace SMSModForge.ViewModel;

/// <summary>
/// The pack's changes to one of the game's own map buttons, on the Map tab (2.0.0, R4), over a
/// <see cref="GameMapButtonDef"/>. A number shows the game's while the pack has none of its own, and one put back at
/// the game's is not written.
/// </summary>
public sealed class GameMapButtonViewModel : ObservableObject
{
    private readonly Action<GameMapButtonViewModel>? _remove;

    public GameMapButtonDef Model { get; }

    /// <summary>The button it changes, or null when the game has none of that name.</summary>
    public GameMapButtons.Entry? Game { get; }

    /// <summary>When it shows, as every condition list of the pack's.</summary>
    public ObservableCollection<NodeConditionViewModel> Conditions { get; }
    public ConditionClip ConditionsClip { get; }

    public RelayCommand RemoveCommand { get; }
    public RelayCommand AddConditionCommand { get; }
    public RelayCommand AddConditionGroupCommand { get; }

    public GameMapButtonViewModel(GameMapButtonDef model, Action<GameMapButtonViewModel>? remove = null)
    {
        Model = model;
        Game = GameMapButtons.Find(model.Source);
        _remove = remove;
        RemoveCommand = new RelayCommand(() => _remove?.Invoke(this), () => _remove != null);
        AddConditionCommand = new RelayCommand(() => Add(new NodeConditionDef { Type = NodeConditionTypes.VariableEquals }));
        AddConditionGroupCommand = new RelayCommand(() => Add(new NodeConditionDef { Type = NodeConditionTypes.GroupAll, Conditions = new() }));
        Conditions = new ObservableCollection<NodeConditionViewModel>(model.Conditions.Select(c => new NodeConditionViewModel(c, RemoveCondition)));
        ConditionsClip = new ConditionClip(() => Model.Conditions, Conditions, c => new NodeConditionViewModel(c, RemoveCondition));
    }

    private void Add(NodeConditionDef def)
    {
        Model.Conditions.Add(def);
        Conditions.Add(new NodeConditionViewModel(def, RemoveCondition));
    }

    private void RemoveCondition(NodeConditionViewModel row)
    {
        Model.Conditions.Remove(row.Model);
        Conditions.Remove(row);
    }

    public bool IsDistrict => Model.IsDistrict;
    public bool IsPlace => !Model.IsDistrict;

    /// <summary>The words on it now: the pack's, or the game's.</summary>
    public string Title => Label.Length > 0 ? Label : GameWords;

    /// <summary>The game's words on it, shown in its empty name box.</summary>
    public string GameWords => Game?.Words ?? Model.Source;

    /// <summary>What it is in the game, under its name.</summary>
    public string Where => Game == null ? Loc.F("mapButtons.game.unknown", "source", Model.Source)
        : IsDistrict ? Loc.T("mapButtons.game.isDistrict")
        : Loc.F("mapButtons.game.isPlace", "name", GameWords, "district", Game.Heading);

    public string Label
    {
        get => Model.Label;
        set
        {
            string v = value ?? "";
            if (Model.Label == v) return;
            Model.Label = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Title));
        }
    }

    public string Target
    {
        get => Model.Target;
        set
        {
            // Nothing from the box is its dropdown losing what it shows, never a person's (MapButtonViewModel.Target).
            if (value is null || Model.Target == value) return;
            Model.Target = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Where the game's button leads, said in the empty box.</summary>
    public string GameTarget => Game?.Level is { } level
        ? Loc.F("mapButtons.game.leadsTo", "name", VanillaPlaces.FindByGoName(level)?.DisplayName ?? level)
        : Loc.T("mapButtons.game.asGame");

    public string Music
    {
        get => Model.Music;
        set
        {
            if (value is null || Model.Music == value) return;
            Model.Music = value;
            OnPropertyChanged();
        }
    }

    public string Picture
    {
        get => Model.Picture;
        set
        {
            string v = value?.Trim() ?? "";
            if (Model.Picture == v) return;
            Model.Picture = v;
            OnPropertyChanged();
        }
    }

    /// <summary>Its place in its ring, from the game's; 1 is the first.</summary>
    public double Place
    {
        get => Model.Place ?? GamePlace;
        set
        {
            int v = (int)Math.Round(Math.Clamp(value, 1, MostPlaces));
            if (v == (Model.Place ?? GamePlace)) return;
            Model.Place = v == GamePlace ? null : v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlaceText));
        }
    }

    public double GamePlace => Game?.Place ?? 1;
    public double MostPlaces => Math.Max(Game?.InRing ?? 1, Model.Place ?? 1);
    public string PlaceText => Loc.F("mapButtons.game.placeOf", "n", Place.ToString("0", CultureInfo.CurrentCulture),
                                     "of", MostPlaces.ToString("0", CultureInfo.CurrentCulture));

    public double X
    {
        get => Model.X ?? GameX;
        set => SetAt(value, GameX, Model.X, v => Model.X = v, nameof(X));
    }

    public double Y
    {
        get => Model.Y ?? GameY;
        set => SetAt(value, GameY, Model.Y, v => Model.Y = v, nameof(Y));
    }

    public double GameX => Game?.X ?? 0;
    public double GameY => Game?.Y ?? 0;

    private void SetAt(double value, double game, float? now, Action<float?> set, string name)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return;
        float v = (float)Math.Round(Math.Clamp(value, -2000, 2000), 1);
        float? wanted = Math.Abs(v - Math.Round(game, 1)) < 0.05 ? null : v;
        if (now == wanted) return;
        set(wanted);
        OnPropertyChanged(name);
    }

    public bool Hidden
    {
        get => Model.Hidden;
        set
        {
            if (Model.Hidden == value) return;
            Model.Hidden = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Shows));
        }
    }

    /// <summary>It is shown at all: what decides when is of use.</summary>
    public bool Shows => !Hidden;

    /// <summary>The game hides it: until its story opens the place, or for good (<see cref="GameMapButtons.Entry.NeverShown"/>).</summary>
    public bool HasLock => Game == null || Game.Locked || Game.NeverShown;

    public bool IgnoreLock
    {
        get => Model.IgnoreLock;
        set
        {
            if (Model.IgnoreLock == value) return;
            Model.IgnoreLock = value;
            OnPropertyChanged();
        }
    }

    public override string ToString() => Title;
}
