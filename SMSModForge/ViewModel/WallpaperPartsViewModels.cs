using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;

namespace SMSModForge.ViewModel;

/// <summary>
/// One picture of a wallpaper that moves (2.0.0): its own, or a layer over it. How far it goes with the mouse, and what
/// of it jiggles. The wallpaper's own has no file here - that is the record's first box.
/// </summary>
public sealed class WallpaperSheetViewModel : ObservableObject, IMaskEditorHost
{
    private readonly WallpaperViewModel _wallpaper;

    /// <summary>The picture the mask is painted over.</summary>
    private readonly Func<string> _picture;

    public IWallpaperPicture Model { get; }

    internal WallpaperSheetViewModel(WallpaperViewModel wallpaper, IWallpaperPicture model, Func<string>? picture = null)
    {
        _wallpaper = wallpaper;
        Model = model;
        _picture = picture ?? (() => SpritePath);
        ResetJiggleCommand = new RelayCommand(_ => { Model.Jiggle = null; Said(""); }, _ => Model.Jiggle != null);
        RemoveCommand = new RelayCommand(() => wallpaper.RemoveLayer(this));
        MoveUpCommand = new RelayCommand(() => wallpaper.MoveLayer(this, -1), () => wallpaper.Layers.IndexOf(this) > 0);
        MoveDownCommand = new RelayCommand(() => wallpaper.MoveLayer(this, 1), () => wallpaper.Layers.IndexOf(this) is var i && i >= 0 && i < wallpaper.Layers.Count - 1);
    }

    public RelayCommand ResetJiggleCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }

    private void Said([CallerMemberName] string? name = null)
    {
        OnPropertyChanged(name);
        _wallpaper.SceneChanged();
    }

    /// <summary>"Layer 1", from the back.</summary>
    public string Heading => Loc.F("wallpapers.layer", "number", _wallpaper.Layers.IndexOf(this) + 1);
    internal void Renumbered() => OnPropertyChanged(nameof(Heading));

    public string SpritePath
    {
        get => Model.SpritePath ?? "";
        set
        {
            string? to = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (Model.SpritePath == to) return;
            Model.SpritePath = to;
            Said();
        }
    }

    public double Move
    {
        get => Model.Move;
        set { if (Model.Move != value) { Model.Move = value; Said(); } }
    }

    public string MaskPath
    {
        get => Model.JiggleMask ?? "";
        set
        {
            string? to = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (Model.JiggleMask == to) return;
            Model.JiggleMask = to;
            Said();
            OnPropertyChanged(nameof(Jiggles));
        }
    }

    /// <summary>It has a mask, so how it jiggles is worth asking.</summary>
    public bool Jiggles => Model.JiggleMask != null;

    /// <summary>How a wallpaper jiggles until it is said: a character's way, less of it.</summary>
    internal static JiggleParams JiggleAtFirst => new() { Strength = Shared.WallpaperMotion.JiggleStrength, NoiseStrength = Shared.WallpaperMotion.NoiseStrength };

    internal JiggleParams Now => Model.Jiggle ?? JiggleAtFirst;

    private void Set(Action<JiggleParams> change, [CallerMemberName] string? name = null)
    {
        change(Model.Jiggle ??= JiggleAtFirst);
        Said(name);
    }

    public float JiggleSpeed { get => Now.Speed; set { if (JiggleSpeed != value) Set(j => j.Speed = value); } }
    public float JiggleStrength { get => Now.Strength; set { if (JiggleStrength != value) Set(j => j.Strength = value); } }
    public float JiggleFrequency { get => Now.Frequency; set { if (JiggleFrequency != value) Set(j => j.Frequency = value); } }
    public float NoiseScale { get => Now.NoiseScale; set { if (NoiseScale != value) Set(j => j.NoiseScale = value); } }
    public float NoiseSpeed { get => Now.NoiseSpeed; set { if (NoiseSpeed != value) Set(j => j.NoiseSpeed = value); } }
    public float NoiseStrength { get => Now.NoiseStrength; set { if (NoiseStrength != value) Set(j => j.NoiseStrength = value); } }

    // ── The mask's painter ──

    string IMaskEditorHost.Key => _wallpaper.Key + (Model is WallpaperLayerDef ? "_layer" + (_wallpaper.Layers.IndexOf(this) + 1) : "");
    string IMaskEditorHost.PoseSpritePath => _picture();

    private byte[]? _liveMask;
    private int _liveRevision;

    public byte[]? LiveMaskBgra { get => _liveMask; set { _liveMask = value; OnPropertyChanged(); } }
    public int LiveMaskRevision { get => _liveRevision; set { _liveRevision = value; OnPropertyChanged(); _wallpaper.SceneChanged(); } }

    protected override bool TouchesPack(string? name) => name is not (nameof(LiveMaskBgra) or nameof(LiveMaskRevision) or nameof(Heading));
}

/// <summary>Another picture for a wallpaper while its conditions hold (2.0.0).</summary>
public sealed class WallpaperPictureViewModel : ObservableObject
{
    private readonly WallpaperViewModel _wallpaper;
    public WallpaperPictureDef Model { get; }

    internal WallpaperPictureViewModel(WallpaperViewModel wallpaper, WallpaperPictureDef model)
    {
        _wallpaper = wallpaper;
        Model = model;
        Conditions = new ConditionListViewModel(model.Conditions, ConditionContext.Polled);
        RemoveCommand = new RelayCommand(() => wallpaper.RemovePicture(this));
        MoveUpCommand = new RelayCommand(() => wallpaper.MovePicture(this, -1), () => wallpaper.Pictures.IndexOf(this) > 0);
        MoveDownCommand = new RelayCommand(() => wallpaper.MovePicture(this, 1), () => wallpaper.Pictures.IndexOf(this) is var i && i >= 0 && i < wallpaper.Pictures.Count - 1);
    }

    public ConditionListViewModel Conditions { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand MoveUpCommand { get; }
    public RelayCommand MoveDownCommand { get; }

    public string SpritePath
    {
        get => Model.SpritePath ?? "";
        set
        {
            string? to = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (Model.SpritePath == to) return;
            Model.SpritePath = to;
            OnPropertyChanged();
            _wallpaper.SceneChanged();
        }
    }

    /// <summary>The preview shows this one: the editor's own, of nothing in the pack.</summary>
    public bool Shown
    {
        get => ReferenceEquals(_wallpaper.ShownPicture, this);
        set => _wallpaper.ShownPicture = value ? this : Shown ? null : _wallpaper.ShownPicture;
    }
    internal void ShownChanged() => OnPropertyChanged(nameof(Shown));

    protected override bool TouchesPack(string? name) => name != nameof(Shown);
}

/// <summary>One of the desktop's icons, and the pack's picture for it while the wallpaper is up.</summary>
public sealed class DesktopIconViewModel : ObservableObject
{
    private readonly WallpaperViewModel _wallpaper;
    private readonly GameDesktop.Icon _icon;

    internal DesktopIconViewModel(WallpaperViewModel wallpaper, GameDesktop.Icon icon) { _wallpaper = wallpaper; _icon = icon; }

    /// <summary>The word under it in the game.</summary>
    public string Name => _icon.Words;

    /// <summary>Where it is in the game, and when the player has it.</summary>
    public string Tip => Loc.F(_icon.FromTheStart ? "wallpapers.icon.tip" : "wallpapers.icon.later.tip", "name", _icon.Name);

    internal void Reread() => OnPropertyChanged(nameof(SpritePath));

    public string SpritePath
    {
        get => _wallpaper.Model.Desktop?.PictureOf(_icon.Name) ?? "";
        set
        {
            string to = (value ?? "").Trim();
            if (SpritePath == to) return;
            _wallpaper.ChangeDesktop(d =>
            {
                d.Pictures.RemoveAll(p => p.Icon == _icon.Name);
                if (to.Length == 0) return;
                d.Pictures.Add(new DesktopIconDef { Icon = _icon.Name, SpritePath = to });
                // In the game's order, whichever was given first: the file is the same for the same desktop.
                var order = GameDesktop.Icons.Select(i => i.Name).ToList();
                d.Pictures.Sort((a, b) => order.IndexOf(a.Icon).CompareTo(order.IndexOf(b.Icon)));
            }, nameof(WallpaperViewModel.Icons));
            OnPropertyChanged();
        }
    }
}
