using System;
using System.Collections.Generic;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>One of the pack's sets of actions, on the Integration tab (2.0.0).</summary>
public sealed class ActionSetViewModel : ObservableObject, IDerivesKey
{
    public ActionSetDef Model { get; }

    public ActionListViewModel Actions { get; }

    public ActionSetViewModel(ActionSetDef model)
    {
        Model = model;
        Actions = new ActionListViewModel(model.Actions);
    }

    private readonly DerivedKey _derivedKey = new();

    public bool KeyIsDerived => _derivedKey.IsDerived;
    public void DeriveKeyFromDisplayName(Func<IEnumerable<string>> siblingKeys) => _derivedKey.Follow(siblingKeys);
    public void WatchDisplayName(Func<IEnumerable<string>> siblingKeys) => _derivedKey.Watch(siblingKeys, Model.DisplayName);

    public string Key
    {
        get => Model.Key;
        set
        {
            if (Model.Key == value) return;
            Model.Key = value;
            // Typing a key is a decision, and it sticks.
            _derivedKey.Stop();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
        }
    }

    public string DisplayName
    {
        get => Model.DisplayName;
        set
        {
            if (Model.DisplayName == value) return;
            Model.DisplayName = value;
            if (_derivedKey.Next(value, Model.Key) is { } derived && derived != Model.Key)
            {
                Model.Key = derived;
                OnPropertyChanged(nameof(Key));
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
        }
    }

    public string Description
    {
        get => Model.Description ?? "";
        set { Model.Description = string.IsNullOrWhiteSpace(value) ? null : value; OnPropertyChanged(); }
    }

    public string Display => ListNames.Of(DisplayName, Key);
}
