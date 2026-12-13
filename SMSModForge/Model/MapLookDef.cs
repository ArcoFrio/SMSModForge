using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// How the World Map looks, where a pack changes it (2.0.0, Arco's visual round, M5: "Customize every major aspect of
/// the map, including the animation and the buttons' look, as a retexture mod would want").
/// <para/>
/// What the game's map is (CoreGameScene, 1.8E): <c>World_Map/Canvas/Core/Map_Big</c> is its picture, twelve
/// SpriteRenderer parts that each fade in from nothing over one second when the map opens (<c>FadeInAlpha</c>, which
/// keeps its length in a field of its own and nothing saved); <c>Radial_Buttons</c> holds a ring of buttons a
/// district, laid round a circle of radius 100 by <c>ArrangeInCircle</c> (every district's, none flattened).
/// <para/>
/// The buttons' own look - their pictures, tints, words, outlines - is the UI tab's: it extends the map's canvas
/// (<c>World_Map/Canvas/Core</c>) as it extends any of the game's screens. What is here is what that cannot reach.
/// Every value left empty keeps the game's, so a pack that sets none of them changes nothing; with two packs
/// setting the same value, the last one loaded wins.
/// </summary>
public sealed class MapLookDef
{
    /// <summary>The game's map picture fades in over this long, in seconds.</summary>
    public const float GameFadeSeconds = 1f;

    /// <summary>The radius of every district's ring of buttons in the game.</summary>
    public const float GameRingRadius = 100f;

    /// <summary>
    /// A picture of the pack's in place of the game's map: the twelve parts are hidden and this is stretched over
    /// the space they covered together, and fades in as they did. Pack-relative; empty = the game's.
    /// </summary>
    [JsonProperty("picture", Order = 1, NullValueHandling = NullValueHandling.Ignore)]
    public string? Picture { get; set; }

    /// <summary>How long the map's picture takes to fade in when the map opens, in seconds; 0 shows it at once.
    /// Null = the game's (<see cref="GameFadeSeconds"/>).</summary>
    [JsonProperty("fadeSeconds", Order = 2, NullValueHandling = NullValueHandling.Ignore)]
    public float? FadeSeconds { get; set; }

    /// <summary>The radius every district's ring of buttons is laid round, in the canvas's units. Null = the
    /// game's (<see cref="GameRingRadius"/>).</summary>
    [JsonProperty("ringRadius", Order = 3, NullValueHandling = NullValueHandling.Ignore)]
    public float? RingRadius { get; set; }

    /// <summary>Lay the rings out as ovals half as tall as they are wide (the game's own option, which none of its
    /// rings uses). Null = the game's (round).</summary>
    [JsonProperty("ringFlat", Order = 4, NullValueHandling = NullValueHandling.Ignore)]
    public bool? RingFlat { get; set; }

    /// <summary>
    /// A picture of the pack's in place of one part of the game's map - a district's - by the part's name under
    /// <c>Map_Big</c> (Arco's visual round 2, MA3: "either change the entire texture, or just the individual district
    /// ones as well"). Stretched over the space the part covers, drawn and faded as it is; over the pack's whole
    /// picture when there is one too. Pack-relative; a part not named keeps the game's.
    /// </summary>
    [JsonProperty("partPictures", Order = 5)]
    public Dictionary<string, string> PartPictures { get; set; } = new();
    public bool ShouldSerializePartPictures() => PartPictures.Values.Any(v => !string.IsNullOrWhiteSpace(v));

    /// <summary>Whether it changes anything: an empty look is not written into the pack.</summary>
    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Picture) && FadeSeconds == null && RingRadius == null && RingFlat == null
                           && !ShouldSerializePartPictures();
}
