using System;
using System.Collections.ObjectModel;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Localization;

namespace SMSModForge.ViewModel;

/// <summary>
/// Wraps a <see cref="MapButtonDef"/> with INPC. Two-way bound by the
/// Map Buttons tab UI. <see cref="TargetDisplay"/> and
/// <see cref="DistrictDisplay"/> derive friendly renderings of the raw
/// tokens so the row label reads naturally in lists.
/// </summary>
public sealed class MapButtonViewModel : ObservableObject
{
    private readonly Action<MapButtonViewModel>? _removeCallback;

    public MapButtonDef Model { get; }

    /// <summary>Visibility-condition rows. Uses the shared, groupable
    /// <see cref="NodeConditionViewModel"/> so the recursive AND/OR condition
    /// template is the same as dialogues and rules.</summary>
    public ObservableCollection<NodeConditionViewModel> Conditions { get; }

    public MapButtonViewModel(MapButtonDef model,
                              Action<MapButtonViewModel>? removeCallback = null)
    {
        Model = model;
        _removeCallback = removeCallback;
        RemoveCommand = new RelayCommand(
            () => _removeCallback?.Invoke(this),
            () => _removeCallback != null);
        AddConditionCommand = new RelayCommand(AddCondition);
        AddConditionGroupCommand = new RelayCommand(AddConditionGroup);

        Conditions = new ObservableCollection<NodeConditionViewModel>(
            model.Conditions.Select(c => new NodeConditionViewModel(c, RemoveCondition)));
        ConditionsClip = new ConditionClip(() => Model.Conditions, Conditions, c => new NodeConditionViewModel(c, RemoveCondition));
    }

    /// <summary>Copy, paste and overwrite for the conditions, as every condition list has them (2.0.0).</summary>
    public ConditionClip ConditionsClip { get; }

    /// <summary>Removes this row from the parent map-buttons list.</summary>
    public RelayCommand RemoveCommand { get; }

    public RelayCommand AddConditionCommand { get; }
    public RelayCommand AddConditionGroupCommand { get; }

    private void AddCondition()
    {
        var def = new NodeConditionDef { Type = NodeConditionTypes.VariableEquals };
        Model.Conditions.Add(def);
        Conditions.Add(new NodeConditionViewModel(def, RemoveCondition));
    }

    private void AddConditionGroup()
    {
        var def = new NodeConditionDef { Type = NodeConditionTypes.GroupAll, Conditions = new() };
        Model.Conditions.Add(def);
        Conditions.Add(new NodeConditionViewModel(def, RemoveCondition));
    }

    private void RemoveCondition(NodeConditionViewModel vm)
    {
        Model.Conditions.Remove(vm.Model);
        Conditions.Remove(vm);
    }

    public string Target
    {
        get => Model.Target;
        set
        {
            // Nothing from the box is its dropdown losing the place it shows - the place removed or renamed while
            // the page was built - never a person's: clearing the words reaches here as "" through the box's Text.
            // Taken as a choice, it blanked the button's target behind the author's back (1.10.0, found by the walk
            // over every control with the pages built ahead of time).
            if (value is null) return;
            if (Model.Target == value) return;
            Model.Target = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TargetDisplay));
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(Where));
        }
    }

    public string District
    {
        get => Model.District;
        set
        {
            if (Model.District == value) return;
            Model.District = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DistrictDisplay));
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(Where));
        }
    }

    public string Label
    {
        get => Model.Label;
        set
        {
            if (Model.Label == value) return;
            Model.Label = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(Title));
        }
    }

    public string Music
    {
        get => Model.Music;
        set { Model.Music = value; OnPropertyChanged(); }
    }

    /// <summary>A picture of the pack's on the button; "" = its ring's (2.0.0).</summary>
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

    /// <summary>Its place in its ring, as written; "" = after the game's, where a pack's buttons go (2.0.0).</summary>
    public string Place
    {
        get => Model.Place?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        set
        {
            int? v = int.TryParse(value?.Trim(), out int n) && n > 0 ? Math.Min(n, 99) : null;
            if (Model.Place == v) return;
            Model.Place = v;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Friendly rendering of the target ref (same pattern as
    /// <see cref="NavigatorButtonViewModel.TargetDisplay"/>).
    /// </summary>
    public string TargetDisplay
    {
        get
        {
            // Not chosen only when nothing is written: a target in another form is shown as it is, as its box shows it.
            if (string.IsNullOrWhiteSpace(Target)) return Loc.T("mapButtons.notChosen");
            if (!PlaceTargetRef.TryParse(Target, out var r)) return Target;
            return r.Kind switch
            {
                PlaceTargetKind.Vanilla => Loc.F("target.arrow.vanilla", "name", VanillaPlaces.FindByGoName(r.Key)?.DisplayName ?? r.Key, "id", r.Key),
                PlaceTargetKind.Self    => Loc.F("target.arrow.inPack", "pack", OptionGroups.PackName, "id", r.Key),
                PlaceTargetKind.Pack    => Loc.F("target.arrow.otherPack", "pack", r.PackId, "id", r.Key),
                _                       => Target,
            };
        }
    }

    /// <summary>Friendly rendering of the district token.</summary>
    public string DistrictDisplay
    {
        get
        {
            if (string.IsNullOrEmpty(District)) return Loc.T("mapButtons.notChosen");
            var d = WorldMapDistricts.FindByGoName(District);
            return d.HasValue ? d.Value.DisplayName : District;
        }
    }

    /// <summary>The button's words, as the list and its page's heading show them (2.0.0).</summary>
    public string Title => string.IsNullOrWhiteSpace(Label) ? Loc.T("mapButtons.noLabel") : Label;

    /// <summary>Under a row's words: the district it shows in and where it leads (2.0.0).</summary>
    public string Where => DistrictDisplay + " → " + TargetDisplay;

    /// <summary>
    /// One-line summary used in the master list. Format:
    /// <c>[District] Label → Target</c>.
    /// </summary>
    public string Display
    {
        get
        {
            var label = string.IsNullOrWhiteSpace(Label) ? Loc.T("mapButtons.noLabel") : Label;
            return $"[{DistrictDisplay}] {label} → {TargetDisplay}";
        }
    }
}
