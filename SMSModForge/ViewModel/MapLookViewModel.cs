using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Rendering;

namespace SMSModForge.ViewModel;

/// <summary>
/// The Map tab's "The map" page (2.0.0, M5): the World Map's picture, its fade and its rings of buttons, over the
/// pack's <see cref="MapLookDef"/>. A value at the game's is not written, so the page left as it opened changes
/// nothing in the pack.
/// </summary>
public sealed class MapLookViewModel : ObservableObject
{
    public MapLookDef Model { get; }

    public MapLookViewModel(MapLookDef model)
    {
        Model = model;
        Parts = WorldMapDistrictParts.All.Select(e => new MapPartPictureViewModel(this, e)).ToList();
    }

    /// <summary>The map's parts, a district's each but for any with none: a picture of the pack's in place of each
    /// (Arco's visual round 2, MA3).</summary>
    public IReadOnlyList<MapPartPictureViewModel> Parts { get; }

    /// <summary>How many parts have a picture of the pack's, for the fold's heading.</summary>
    public int PartPicturesSet => Parts.Count(p => p.Picture.Length > 0);

    /// <summary>"(2 set)" beside the fold's heading, nothing when none is.</summary>
    public string PartPicturesText => PartPicturesSet > 0 ? Loc.F("mapButtons.look.parts.set", "n", PartPicturesSet) : "";

    /// <summary>A part's picture changed: the heading's count, and the preview (which listens to this page).</summary>
    internal void PartChanged()
    {
        OnPropertyChanged(nameof(PartPicturesSet));
        OnPropertyChanged(nameof(PartPicturesText));
    }

    /// <summary>The pack's picture in place of the game's map; "" = the game's.</summary>
    public string Picture
    {
        get => Model.Picture ?? "";
        set
        {
            string? v = string.IsNullOrWhiteSpace(value) ? null : value;
            if (Model.Picture == v) return;
            Model.Picture = v;
            OnPropertyChanged();
        }
    }

    /// <summary>Seconds the map's picture fades in over, 0 to 5 by tenths; the game's is 1.</summary>
    public double FadeSeconds
    {
        get => Model.FadeSeconds ?? MapLookDef.GameFadeSeconds;
        set
        {
            double s = Math.Round(Math.Clamp(value, 0, 5), 1);
            if (Math.Abs(s - FadeSeconds) < 1e-9) return;
            Model.FadeSeconds = Math.Abs(s - MapLookDef.GameFadeSeconds) < 1e-9 ? null : (float)s;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FadeText));
        }
    }

    public string FadeText => FadeSeconds <= 0
        ? Loc.T("music.fade.atOnce")
        : Loc.F("sfxEdit.seconds", "n", FadeSeconds.ToString("0.0", CultureInfo.CurrentCulture));

    /// <summary>The radius of every district's ring of buttons, 40 to 300; the game's is 100.</summary>
    public double RingRadius
    {
        get => Model.RingRadius ?? MapLookDef.GameRingRadius;
        set
        {
            double r = Math.Round(Math.Clamp(value, 40, 300));
            if (Math.Abs(r - RingRadius) < 1e-9) return;
            Model.RingRadius = Math.Abs(r - MapLookDef.GameRingRadius) < 1e-9 ? null : (float)r;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RingRadiusText));
        }
    }

    public string RingRadiusText => RingRadius.ToString("0", CultureInfo.CurrentCulture);

    /// <summary>The rings laid out as ovals half as tall as they are wide; off is the game's.</summary>
    public bool RingFlat
    {
        get => Model.RingFlat ?? false;
        set
        {
            bool? v = value ? true : null;
            if (Model.RingFlat == v) return;
            Model.RingFlat = v;
            OnPropertyChanged();
        }
    }
}

/// <summary>One part of the map's picture on the Map tab's "The map" card: the district it shows, and the pack's
/// picture in its place (empty = the game's).</summary>
public sealed class MapPartPictureViewModel : ObservableObject
{
    private readonly MapLookViewModel _look;

    public MapPartPictureViewModel(MapLookViewModel look, WorldMapDistrictParts.Entry part)
    {
        _look = look;
        Part = part;
    }

    public WorldMapDistrictParts.Entry Part { get; }

    /// <summary>The district's words on the map, or what the part is when no district's button stands on it.</summary>
    public string Name => Part.Words is { Length: > 0 } words ? words : Loc.F("mapButtons.look.part.none", "part", Part.Part);

    /// <summary>The game's art's size, the size to paint a picture for it at.</summary>
    public string SizeText => Loc.F("mapButtons.look.part.size", "w", Part.Width.ToString(CultureInfo.CurrentCulture),
                                    "h", Part.Height.ToString(CultureInfo.CurrentCulture));

    public string Picture
    {
        get => _look.Model.PartPictures.TryGetValue(Part.Part, out var p) ? p : "";
        set
        {
            string v = value?.Trim() ?? "";
            if (Picture == v) return;
            if (v.Length == 0) _look.Model.PartPictures.Remove(Part.Part);
            else _look.Model.PartPictures[Part.Part] = v;
            OnPropertyChanged();
            _look.PartChanged();
        }
    }
}
