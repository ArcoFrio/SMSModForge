using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// The picture a pack shows before its name, and how it is framed (2.1.0): what
/// the icon editor sets and the save turns into the square icon the game shows
/// (<see cref="Shared.PackIcon"/>). The picture itself is never changed, so it
/// can be framed again later without losing anything.
/// <para/>
/// The frame is a square one unit wide, its centre at 0,0, with y going down.
/// </summary>
public sealed class PackIconDef
{
    /// <summary>The picture, as a path in the pack's folder (in <see cref="Shared.PackIcon.SourceFolder"/>).</summary>
    [JsonProperty("picture")]
    public string Picture { get; set; } = "";

    /// <summary>Where the picture's centre sits from the frame's centre, across, in frame widths.</summary>
    [JsonProperty("x")]
    public double X { get; set; }

    /// <summary>The same, down.</summary>
    [JsonProperty("y")]
    public double Y { get; set; }

    /// <summary>How big the picture is: at 1 its shorter side spans the frame, so
    /// it just fills it; below 1 the frame shows all of it with room around.</summary>
    [JsonProperty("zoom")]
    public double Zoom { get; set; } = 1;

    /// <summary>How far it is turned, in degrees, clockwise: quarter turns plus up to 45 either way.</summary>
    [JsonProperty("rotation")]
    public double Rotation { get; set; }

    public PackIconDef Copy() => (PackIconDef)MemberwiseClone();
}
