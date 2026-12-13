using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Rendering;

namespace SMSModForge.ViewModel;

/// <summary>
/// INPC wrapper around a <see cref="WallpaperDef"/> for the
/// Wallpapers tab. Unlock conditions use the standard condition rows
/// (same editor as dialogues / rules / hooks).
/// </summary>
public sealed class WallpaperViewModel : ObservableObject, IDerivesKey
{
    public WallpaperDef Model { get; }

    public ObservableCollection<NodeConditionViewModel> UnlockConditions { get; }

    public WallpaperViewModel(WallpaperDef model)
    {
        Model = model;
        // Polled context: the runtime re-evaluates unlock conditions every
        // frame, so the per-evaluation Random gate is not offered here.
        UnlockConditions = new ObservableCollection<NodeConditionViewModel>(
            model.UnlockConditions.Select(c => new NodeConditionViewModel(c, RemoveUnlockCondition)));

        Own = new WallpaperSheetViewModel(this, model, () => SpritePath.Length > 0 ? SpritePath : GameWallpapers.PictureFile(Model.Changes) ?? "");
        Layers = new ObservableCollection<WallpaperSheetViewModel>(model.Layers.Select(l => new WallpaperSheetViewModel(this, l)));
        Pictures = new ObservableCollection<WallpaperPictureViewModel>(model.Pictures.Select(p => new WallpaperPictureViewModel(this, p)));
        Icons = GameDesktop.Icons.Select(i => new DesktopIconViewModel(this, i)).ToList();
        AddLayerCommand = new RelayCommand(() => AddLayer());
        AddPictureCommand = new RelayCommand(() => AddPicture());
        ResetDesktopCommand = new RelayCommand(_ => ResetDesktop(), _ => Model.Desktop != null);

        AddUnlockConditionCommand = new RelayCommand(() =>
        {
            var def = new NodeConditionDef { Type = NodeConditionTypes.VariableEquals };
            Model.UnlockConditions.Add(def);
            UnlockConditions.Add(new NodeConditionViewModel(def, RemoveUnlockCondition));
        });
        AddUnlockConditionGroupCommand = new RelayCommand(() =>
        {
            var def = new NodeConditionDef { Type = NodeConditionTypes.GroupAll, Conditions = new() };
            Model.UnlockConditions.Add(def);
            UnlockConditions.Add(new NodeConditionViewModel(def, RemoveUnlockCondition));
        });
        CopyUnlockConditionsCommand = new RelayCommand(
            () => Services.EditorClipboard.SetConditions(Model.UnlockConditions),
            () => Model.UnlockConditions.Count > 0);
        PasteUnlockConditionsCommand = new RelayCommand(
            () => PasteUnlockConditions(overwrite: false),
            () => Services.EditorClipboard.HasConditions);
        OverwriteUnlockConditionsCommand = new RelayCommand(
            () => PasteUnlockConditions(overwrite: true),
            () => Services.EditorClipboard.HasConditions);
    }

    public RelayCommand AddUnlockConditionCommand { get; }
    public RelayCommand AddUnlockConditionGroupCommand { get; }
    public RelayCommand CopyUnlockConditionsCommand { get; }
    public RelayCommand PasteUnlockConditionsCommand { get; }
    public RelayCommand OverwriteUnlockConditionsCommand { get; }

    public void RemoveUnlockCondition(NodeConditionViewModel c)
    {
        Model.UnlockConditions.Remove(c.Model);
        UnlockConditions.Remove(c);
    }

    private void PasteUnlockConditions(bool overwrite)
    {
        var src = Services.EditorClipboard.Conditions;
        if (src == null || src.Count == 0) return;
        if (overwrite) { Model.UnlockConditions.Clear(); UnlockConditions.Clear(); }
        foreach (var def in Services.EditorClipboard.Clone(src))
        {
            Model.UnlockConditions.Add(def);
            UnlockConditions.Add(new NodeConditionViewModel(def, RemoveUnlockCondition));
        }
    }

    // ── Runtime name, derived ──────────────────────────────────────
    //
    // See DerivedKey for the rule. In short: a NEW wallpaper takes its key from
    // whatever is typed as the display name, editing the key stops that for
    // good, and one loaded from disk follows only while its key is still
    // its display name made into a name (or a duplicate's "_copy").

    private readonly DerivedKey _derivedKey = new();

    /// <summary>Whether the runtime name still follows the display name.</summary>
    public bool KeyIsDerived => _derivedKey.IsDerived;

    /// <summary>Start deriving the key. Called for one the author has just
    /// added, duplicated or pasted.</summary>
    public void DeriveKeyFromDisplayName(System.Func<System.Collections.Generic.IEnumerable<string>> siblingKeys)
        => _derivedKey.Follow(siblingKeys);


    public void WatchDisplayName(System.Func<System.Collections.Generic.IEnumerable<string>> siblingKeys)
        => _derivedKey.Watch(siblingKeys, Model.DisplayName);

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

    /// <summary>Pack-relative path to the wallpaper PNG.</summary>
    public string SpritePath
    {
        get => Model.SpritePath ?? "";
        set
        {
            string? normalised = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (Model.SpritePath == normalised) return;
            Model.SpritePath = normalised;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsVideo));
            SceneChanged();
        }
    }

    // ── What it does while it is up (2.0.0) ────────────────────────

    /// <summary>Counts what the preview draws changing: the picture, a layer, the desktop's look.</summary>
    public int Scene { get; private set; }

    internal void SceneChanged()
    {
        Scene++;
        OnPropertyChanged(nameof(Scene));
    }

    protected override bool TouchesPack(string? name) => name is not (nameof(Scene) or nameof(ShownPicture));

    /// <summary>Its picture is a video, whose sound can be heard.</summary>
    public bool IsVideo => Shared.MediaKinds.KindOf(SpritePath) == Shared.MediaKinds.Video;

    public double VideoVolume
    {
        get => Model.VideoVolume;
        set { if (Model.VideoVolume != value) { Model.VideoVolume = value; OnPropertyChanged(); } }
    }

    /// <summary>Its own picture: how it goes with the mouse and what of it jiggles.</summary>
    public WallpaperSheetViewModel Own { get; }

    /// <summary>The pictures over it, from the back.</summary>
    public ObservableCollection<WallpaperSheetViewModel> Layers { get; }
    public RelayCommand AddLayerCommand { get; }

    public WallpaperSheetViewModel AddLayer()
    {
        // In front of another, one goes further with the mouse: what is near moves more.
        var def = new WallpaperLayerDef { Move = (Model.Layers.Count > 0 ? Model.Layers[^1].Move : Model.Move) + 20 };
        Model.Layers.Add(def);
        var row = new WallpaperSheetViewModel(this, def);
        Layers.Add(row);
        SceneChanged();
        return row;
    }

    internal void RemoveLayer(WallpaperSheetViewModel row)
    {
        Model.Layers.Remove((WallpaperLayerDef)row.Model);
        Layers.Remove(row);
        Renumber();
    }

    internal void MoveLayer(WallpaperSheetViewModel row, int by)
    {
        int at = Layers.IndexOf(row), to = at + by;
        if (at < 0 || to < 0 || to >= Layers.Count) return;
        (Model.Layers[at], Model.Layers[to]) = (Model.Layers[to], Model.Layers[at]);
        Layers.Move(at, to);
        Renumber();
    }

    private void Renumber()
    {
        foreach (var l in Layers) l.Renumbered();
        SceneChanged();
    }

    /// <summary>Other pictures, each while its conditions hold; the first that does.</summary>
    public ObservableCollection<WallpaperPictureViewModel> Pictures { get; }
    public RelayCommand AddPictureCommand { get; }

    public WallpaperPictureViewModel AddPicture()
    {
        var def = new WallpaperPictureDef();
        Model.Pictures.Add(def);
        var row = new WallpaperPictureViewModel(this, def);
        Pictures.Add(row);
        return row;
    }

    internal void RemovePicture(WallpaperPictureViewModel row)
    {
        if (ReferenceEquals(ShownPicture, row)) ShownPicture = null;
        Model.Pictures.Remove(row.Model);
        Pictures.Remove(row);
    }

    internal void MovePicture(WallpaperPictureViewModel row, int by)
    {
        int at = Pictures.IndexOf(row), to = at + by;
        if (at < 0 || to < 0 || to >= Pictures.Count) return;
        (Model.Pictures[at], Model.Pictures[to]) = (Model.Pictures[to], Model.Pictures[at]);
        Pictures.Move(at, to);
    }

    private WallpaperPictureViewModel? _shownPicture;

    /// <summary>The other picture the preview shows, or null for the wallpaper's own.</summary>
    public WallpaperPictureViewModel? ShownPicture
    {
        get => _shownPicture;
        set
        {
            if (ReferenceEquals(_shownPicture, value)) return;
            var was = _shownPicture;
            _shownPicture = value;
            OnPropertyChanged();
            was?.ShownChanged();
            value?.ShownChanged();
            SceneChanged();
        }
    }

    // The PC's desktop. A record with nothing in it is no record: the file says only what is changed.

    internal void ChangeDesktop(Action<DesktopLookDef> change, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        var desktop = Model.Desktop ?? new DesktopLookDef();
        change(desktop);
        Model.Desktop = desktop.IsEmpty ? null : desktop;
        OnPropertyChanged(name);
        SceneChanged();
    }

    private static string? Colour(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public string IconColor { get => Model.Desktop?.Icons ?? ""; set { if (IconColor != (value ?? "")) ChangeDesktop(d => d.Icons = Colour(value)); } }
    public string WordColor { get => Model.Desktop?.Words ?? ""; set { if (WordColor != (value ?? "")) ChangeDesktop(d => d.Words = Colour(value)); } }
    public string BarColor { get => Model.Desktop?.Bar ?? ""; set { if (BarColor != (value ?? "")) ChangeDesktop(d => d.Bar = Colour(value)); } }
    public string SignColor { get => Model.Desktop?.Signs ?? ""; set { if (SignColor != (value ?? "")) ChangeDesktop(d => d.Signs = Colour(value)); } }
    public string LineColor { get => Model.Desktop?.Lines ?? ""; set { if (LineColor != (value ?? "")) ChangeDesktop(d => d.Lines = Colour(value)); } }

    /// <summary>How strong the screen's lines are, times the game's.</summary>
    public double LineStrength
    {
        get => Model.Desktop?.LineStrength ?? 1;
        set { if (LineStrength != value) ChangeDesktop(d => d.LineStrength = value == 1 ? null : value); }
    }

    public IReadOnlyList<DesktopIconViewModel> Icons { get; }

    public RelayCommand ResetDesktopCommand { get; }

    private void ResetDesktop()
    {
        Model.Desktop = null;
        OnPropertyChanged("");
        foreach (var icon in Icons) icon.Reread();
        SceneChanged();
    }

    public string Sound
    {
        get => Model.Sound ?? "";
        set { if (Sound != (value ?? "")) { Model.Sound = Colour(value); OnPropertyChanged(); } }
    }

    public string Music
    {
        get => Model.Music ?? "";
        set { if (Music != (value ?? "")) { Model.Music = Colour(value); OnPropertyChanged(); } }
    }

    // ── One that changes the game's (2.0.0) ────────────────────────

    /// <summary>The game's wallpaper it changes, or null for one of the pack's own.</summary>
    public GameWallpapers.Entry? Game => GameWallpapers.Find(Model.Changes);

    /// <summary>The same by its object's name, also of one the game has not got.</summary>
    public string? Changes => Model.Changes;

    public bool ChangesGame => Model.Changes != null;

    /// <summary>"Wallpaper 8 (Katarina)".</summary>
    public string ChangedName => Game?.Name ?? Model.Changes ?? "";

    /// <summary>What the player has to have done in the game for it to be offered.</summary>
    public string ChangedOpens => GameWallpaperRow.OpensOf(Game);

    /// <summary>The game keeps it locked: there is a lock to lift.</summary>
    public bool HasLock => ChangesGame && Game is not { Locked: false };

    public bool Hidden
    {
        get => Model.Hidden;
        set { if (Model.Hidden != value) { Model.Hidden = value; OnPropertyChanged(); OnPropertyChanged(nameof(Offered)); } }
    }

    /// <summary>Whether it is offered at all: what decides when is asked only then.</summary>
    public bool Offered => !Hidden;

    public bool IgnoreLock
    {
        get => Model.IgnoreLock;
        set { if (Model.IgnoreLock != value) { Model.IgnoreLock = value; OnPropertyChanged(); } }
    }

    /// <summary>It is a wallpaper of the pack's own from now on: another already changes that one.</summary>
    internal void LetGoOfTheGames()
    {
        Model.Changes = null;
        Model.Hidden = Model.IgnoreLock = false;
        OnPropertyChanged("");
    }

    public string Display => ListNames.Of(DisplayName, Key);
}
