using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// One pack-authored music track for the in-game audio player. The
/// runtime clones the vanilla <c>12_AudioPlayer/Beach</c> template
/// GameObject, swaps its <see cref="UnityEngine.AudioSource.clip"/>
/// for an <see cref="AudioPath"/> loaded from disk, and leaves the
/// new track inactive.
/// <para/>
/// Pack tracks become siblings of the vanilla / the host mod music GOs
/// under <c>12_AudioPlayer</c>, so the existing <c>SwitchMusic</c>
/// node action picks them up automatically — its name lookup hits
/// pack tracks the same way it hits vanilla ones.
/// <para/>
/// Mirrors a host music-player pattern pattern.
/// the host mod loads its <c>MyTrack</c> from the
/// <c>otherbundle</c> asset bundle; packs load from on-disk audio
/// files because shipping an asset bundle defeats the point of pack
/// authoring.
/// </summary>
public sealed class MusicDef
{
    /// <summary>
    /// The music GameObject's runtime name. Also what
    /// <c>SwitchMusic</c> actions name in their <c>music</c> param.
    /// Pick something distinct from vanilla music GO names
    /// (<c>MyTrack</c>, etc.) to avoid colliding with them.
    /// </summary>
    [JsonProperty("key", Order = 1)]
    public string Key { get; set; } = "music1";

    /// <summary>Human-facing label shown in the editor's music list.</summary>
    [JsonProperty("displayName", Order = 2)]
    public string DisplayName { get; set; } = "New Music";   // English on purpose: the value a pack file without one loads with, which must be the same in every language.

    /// <summary>
    /// Relative path (from pack root) to the audio file. OGG, WAV
    /// and MP3 are recognised — the runtime picks the
    /// <see cref="UnityEngine.AudioType"/> from the file extension.
    /// Loaded asynchronously at pack build time via
    /// <c>UnityWebRequestMultimedia</c>; the
    /// <see cref="UnityEngine.AudioSource.clip"/> is assigned when
    /// the request completes.
    /// </summary>
    [JsonProperty("audioPath", Order = 3)]
    public string AudioPath { get; set; } = "";

    /// <summary>
    /// Optional loop override. When unset, the cloned template's
    /// loop flag carries through (vanilla Beach music loops).
    /// </summary>
    [JsonProperty("loop", Order = 4, NullValueHandling = NullValueHandling.Ignore)]
    public bool? Loop { get; set; }

    /// <summary>
    /// Optional volume override (0..1). When unset, the cloned
    /// template's volume carries through.
    /// </summary>
    [JsonProperty("volume", Order = 5, NullValueHandling = NullValueHandling.Ignore)]
    public float? Volume { get; set; }

    /// <summary>
    /// How the track was edited in the Music tab (1.7.0), or null when it plays
    /// as recorded - the same edit an SFX can have (<see cref="SfxEditDef"/>).
    /// The game plays <see cref="AudioPath"/>, which an edited track points at
    /// the file the editor made from the recording when the pack was saved.
    /// </summary>
    [JsonProperty("edit", Order = 6, NullValueHandling = NullValueHandling.Ignore)]
    public SfxEditDef? Edit { get; set; }

    /// <summary>
    /// One of the game's tracks (a child of <c>12_AudioPlayer</c>, "Beach") that plays this track's sound
    /// instead, wherever the game switches to it (2026-12-08); null for none. See <c>Shared/MusicPlay</c>.
    /// </summary>
    [JsonProperty("replaces", Order = 7, NullValueHandling = NullValueHandling.Ignore)]
    public string? Replaces { get; set; }

    /// <summary>Where the part that loops starts, in seconds on the strip (the track as cut, at its own
    /// speed): what comes before plays once, as an intro. Null: from the start.</summary>
    [JsonProperty("loopFrom", Order = 8, NullValueHandling = NullValueHandling.Ignore)]
    public double? LoopFrom { get; set; }

    /// <summary>Where the part that loops ends, in seconds on the strip. Null: at the end.</summary>
    [JsonProperty("loopTo", Order = 9, NullValueHandling = NullValueHandling.Ignore)]
    public double? LoopTo { get; set; }

    /// <summary>Seconds this track takes to come up when it starts; null or 0 for at once.</summary>
    [JsonProperty("fadeIn", Order = 10, NullValueHandling = NullValueHandling.Ignore)]
    public double? FadeIn { get; set; }

    /// <summary>Seconds the music playing before takes to go down when a line, a rule or a place switches to
    /// this track; null or 0 for at once.</summary>
    [JsonProperty("fadeOut", Order = 11, NullValueHandling = NullValueHandling.Ignore)]
    public double? FadeOut { get; set; }

    /// <summary>
    /// The game's track it changes where the game has it (2.0.0; <see cref="VanillaMusic"/>), or null for a track of the
    /// pack's own. One that does is nothing to switch to: its <see cref="Volume"/> is times the game's, its loop, marks and
    /// fades are the game's track's, and the recording stays the game's (another in its place is <see cref="Replaces"/>).
    /// </summary>
    [JsonProperty(SMSModForge.Shared.MusicPlay.ChangesField, Order = 12, NullValueHandling = NullValueHandling.Ignore)]
    public string? Changes { get; set; }

    /// <summary>How many times as fast the game's track plays, 0.5 to 2; null as the game has it. One of the pack's own
    /// has its speed in <see cref="Edit"/>.</summary>
    [JsonProperty(SMSModForge.Shared.MusicPlay.SpeedField, Order = 13, NullValueHandling = NullValueHandling.Ignore)]
    public double? Speed { get; set; }
}
