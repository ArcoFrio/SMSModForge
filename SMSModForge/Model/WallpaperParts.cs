using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// What the wallpaper's own picture and each layer over it have alike (2.0.0): a picture, how far it goes with the
/// mouse, and a jiggle where its mask is painted.
/// </summary>
public interface IWallpaperPicture
{
    string? SpritePath { get; set; }
    double Move { get; set; }
    string? JiggleMask { get; set; }
    JiggleParams? Jiggle { get; set; }
}

/// <summary>
/// A picture over the wallpaper, under the PC's icons (2.0.0), over the whole screen as the wallpaper is. The first in
/// the list is the furthest back.
/// </summary>
public sealed class WallpaperLayerDef : IWallpaperPicture
{
    /// <summary>Relative path (from pack root): a still, a GIF or a video, as the wallpaper's own.</summary>
    [JsonProperty("spritePath", Order = 1, NullValueHandling = NullValueHandling.Ignore)]
    public string? SpritePath { get; set; }

    /// <inheritdoc cref="WallpaperDef.Move"/>
    [JsonProperty("move", Order = 2, DefaultValueHandling = DefaultValueHandling.Ignore)]
    public double Move { get; set; }

    /// <inheritdoc cref="WallpaperDef.JiggleMask"/>
    [JsonProperty("jiggleMask", Order = 3, NullValueHandling = NullValueHandling.Ignore)]
    public string? JiggleMask { get; set; }

    /// <inheritdoc cref="WallpaperDef.Jiggle"/>
    [JsonProperty("jiggle", Order = 4, NullValueHandling = NullValueHandling.Ignore)]
    public JiggleParams? Jiggle { get; set; }
}

/// <summary>Another picture for the wallpaper while its conditions hold (2.0.0). The first in the list that holds is shown;
/// when none does, the wallpaper's own.</summary>
public sealed class WallpaperPictureDef
{
    [JsonProperty("spritePath", Order = 1, NullValueHandling = NullValueHandling.Ignore)]
    public string? SpritePath { get; set; }

    [JsonProperty("conditions", Order = 2)]
    public List<NodeConditionDef> Conditions { get; set; } = new();
    public bool ShouldSerializeConditions() => Conditions.Count > 0;
}

/// <summary>
/// What a wallpaper does to the PC's desktop while it is up (2.0.0): put on with it, put back as the game has it when
/// another is chosen. What is not said stays the game's.
/// </summary>
public sealed class DesktopLookDef
{
    /// <summary>Colour over the icons' pictures, "#RRGGBB".</summary>
    [JsonProperty("icons", Order = 1, NullValueHandling = NullValueHandling.Ignore)]
    public string? Icons { get; set; }

    /// <summary>Colour of the icons' names.</summary>
    [JsonProperty("words", Order = 2, NullValueHandling = NullValueHandling.Ignore)]
    public string? Words { get; set; }

    /// <summary>Colour of the browser bar along the top.</summary>
    [JsonProperty("bar", Order = 3, NullValueHandling = NullValueHandling.Ignore)]
    public string? Bar { get; set; }

    /// <summary>Colour over the signs on that bar.</summary>
    [JsonProperty("signs", Order = 4, NullValueHandling = NullValueHandling.Ignore)]
    public string? Signs { get; set; }

    /// <summary>Colour of the lines running down the screen; the game's are black.</summary>
    [JsonProperty("lines", Order = 5, NullValueHandling = NullValueHandling.Ignore)]
    public string? Lines { get; set; }

    /// <summary>How strong those lines are, times the game's: 0 is none.</summary>
    [JsonProperty("lineStrength", Order = 6, NullValueHandling = NullValueHandling.Ignore)]
    public double? LineStrength { get; set; }

    /// <summary>The icons with a picture of the pack's.</summary>
    [JsonProperty("pictures", Order = 7)]
    public List<DesktopIconDef> Pictures { get; set; } = new();
    public bool ShouldSerializePictures() => Pictures.Count > 0;

    /// <summary>It says nothing: the desktop is the game's.</summary>
    [JsonIgnore]
    public bool IsEmpty => Icons == null && Words == null && Bar == null && Signs == null && Lines == null && LineStrength == null && Pictures.Count == 0;

    public string? PictureOf(string icon) => Pictures.FirstOrDefault(p => p.Icon == icon)?.SpritePath;
}

/// <summary>One of the desktop's icons with a picture of the pack's.</summary>
public sealed class DesktopIconDef
{
    /// <summary>The icon's object in the game: "Logout", "Star", "Button (1)" (<see cref="Rendering.GameDesktop.Icons"/>).</summary>
    [JsonProperty("icon", Order = 1)]
    public string Icon { get; set; } = "";

    [JsonProperty("spritePath", Order = 2)]
    public string SpritePath { get; set; } = "";
}
