using System.Collections.Generic;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// What a pack changes on one of the game's own World Map buttons (2.0.0, Arco's visual round 2, R4: "change
/// everything about the vanilla game ... have it right on the tab"): a district, or a place's button in a district's
/// ring. Whatever is left empty stays the game's, so a record with nothing set changes nothing.
/// <para/>
/// The game's map (CoreGameScene, 1.8E), under <c>World_Map/Canvas/Core</c>: <c>District_Buttons</c> holds the twelve
/// districts, <c>Radial_Buttons</c> a ring of places' buttons a district. A locked place's button switches itself off
/// as its ring opens, until its own unlock in the game's story; <see cref="IgnoreLock"/> takes that out.
/// <para/>
/// The pack's own buttons are <see cref="MapButtonDef"/>s. An older plugin does not know this list and leaves the
/// game's buttons as they are.
/// </summary>
public sealed class GameMapButtonDef
{
    /// <summary>The container of the districts, under the map's <c>Core</c>.</summary>
    public const string Districts = "District_Buttons/";

    /// <summary>The container of the rings of places' buttons, under the map's <c>Core</c>.</summary>
    public const string Rings = "Radial_Buttons/";

    /// <summary>The button, by where the game keeps it under the map's <c>Core</c>: <c>District_Buttons/Seaside</c>,
    /// <c>Radial_Buttons/Seaside/Beach</c>.</summary>
    [JsonProperty("source", Order = 1)]
    public string Source { get; set; } = "";

    /// <summary>The words on it; empty = the game's.</summary>
    [JsonProperty("label", Order = 2)]
    public string Label { get; set; } = "";
    public bool ShouldSerializeLabel() => !string.IsNullOrEmpty(Label);

    /// <summary>A place's button: where it leads instead, as <see cref="MapButtonDef.Target"/>; empty = the game's.</summary>
    [JsonProperty("target", Order = 3)]
    public string Target { get; set; } = "";
    public bool ShouldSerializeTarget() => !string.IsNullOrEmpty(Target);

    /// <summary>A place's button: the track that starts when it is pressed, as <see cref="MapButtonDef.Music"/>;
    /// empty = what is playing goes on, as in the game.</summary>
    [JsonProperty("music", Order = 4)]
    public string Music { get; set; } = "";
    public bool ShouldSerializeMusic() => !string.IsNullOrEmpty(Music);

    /// <summary>A picture of the pack's on it, over the space the game's takes; pack-relative, empty = the game's.</summary>
    [JsonProperty("picture", Order = 5)]
    public string Picture { get; set; } = "";
    public bool ShouldSerializePicture() => !string.IsNullOrEmpty(Picture);

    /// <summary>A place's button: which place it takes in its ring, 1 the first (at the right, the rest going round
    /// against the clock); null = the game's.</summary>
    [JsonProperty("place", Order = 6, NullValueHandling = NullValueHandling.Ignore)]
    public int? Place { get; set; }

    /// <summary>A district: where it sits, across from the map's middle, in the map's units; null = the game's.</summary>
    [JsonProperty("x", Order = 7, NullValueHandling = NullValueHandling.Ignore)]
    public float? X { get; set; }

    /// <summary>A district: where it sits, up from the map's middle; null = the game's.</summary>
    [JsonProperty("y", Order = 8, NullValueHandling = NullValueHandling.Ignore)]
    public float? Y { get; set; }

    /// <summary>Never shown; a ring closes up where it was.</summary>
    [JsonProperty("hidden", Order = 9, DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Hidden { get; set; }

    /// <summary>Shown also while the game hides it: a place its story has not opened yet, or a district it has switched
    /// off for good (Canyon).</summary>
    [JsonProperty("ignoreLock", Order = 10, DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool IgnoreLock { get; set; }

    /// <summary>Shown only while these pass, as well as the game's own lock; empty = whenever the game shows it.</summary>
    [JsonProperty("conditions", Order = 11)]
    public List<NodeConditionDef> Conditions { get; set; } = new();
    public bool ShouldSerializeConditions() => Conditions.Count > 0;

    /// <summary>Whether this is a district, not a place's button.</summary>
    [JsonIgnore]
    public bool IsDistrict => Source.StartsWith(Districts, System.StringComparison.Ordinal);
}
