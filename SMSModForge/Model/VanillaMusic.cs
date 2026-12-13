using System.Collections.Generic;
using System.Linq;

namespace SMSModForge.Model;

/// <summary>
/// The game's own music objects: every direct child of <c>12_AudioPlayer</c>.
/// <para/>
/// A button's Music field and the <c>SwitchMusic</c> action both resolve a name
/// against that object's children, so the game's tracks and a pack's own sit in
/// one namespace and either can be named. Without this list an author had to
/// know the spelling of a vanilla track to use one, which meant reading a
/// hierarchy dump.
/// <para/>
/// Read out of <c>InitialHierarchy_CoreGameScene_1.8C.txt</c>. That is a dump of
/// 1.8C and the editor targets 1.8E, so a track added since will be missing:
/// the fields stay editable for exactly that reason, and nothing validates
/// against this list. It is an offer, not a rule.
/// <para/>
/// DIRECT children only. <c>Transform.Find</c> takes a path, so the two nested
/// sources — <c>CityNoises/Bakery</c> and <c>Mall/Mall (1)</c> — are reachable
/// by typing that path, but they are not tracks anybody switches to and are
/// left out of the list.
/// </summary>
public static class VanillaMusic
{
    /// <summary>The game's ordinary music, and what a button leaving a themed
    /// area wants to switch back to. It is the only one of these objects the
    /// dump shows as active when the scene loads — the other thirty-seven all
    /// start off — which is what makes it the resting state rather than one
    /// theme among many.</summary>
    public const string Default = "Music";

    /// <summary>In hierarchy order, the order the dump lists them, with
    /// <see cref="Default"/> first.</summary>
    public static readonly IReadOnlyList<string> All = new[]
    {
        "Music",
        "ChurchMusic",
        "GabrielMusic",
        "SamanthaLofi",
        "evelynlabmusic",
        "LibraryLofi",
        "CityNoises",
        "Shower",
        "ShowerQuiet",
        "Driving",
        "DrivingQuiet",
        "Mall",
        "ClubMusic",
        "RoyalMusic",
        "Suburban",
        "Beach",
        "GymMusic",
        "Romantic",
        "scary",
        "Hiking",
        "fantasy",
        "Scifi",
        "forestchinese",
        "CelesteAudio",
        "JapanLofi",
        "TropicalLofi",
        "WinterLofi",
        "News",
        "Badlands",
        "Mafia",
        "KenMusic",
        "HalloweenMusic",
        "DemonicMusic",
        "SadDemonMusic",
        "CountrySideMusic",
        "HarborMusic",
        "CyberMusic",
        "CasinoMusic",
    };

    private static readonly HashSet<string> Lookup =
        new(All, System.StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a name belongs to the game rather than to a pack.
    /// <para/>
    /// Case-insensitive: the game's own names are not consistently cased
    /// (evelynlabmusic, scary, fantasy), so a name retyped with the wrong case
    /// should still be filed under the game's heading rather than look like
    /// something the author wrote. Whether the game would then FIND it is a
    /// different question, and not one this list answers.</summary>
    public static bool Contains(string? name) =>
        !string.IsNullOrEmpty(name) && Lookup.Contains(name!);

    /// <summary>
    /// The recording each track plays, as the game's files name it (2026-12-08): what tells an author that
    /// "Beach", "Suburban", "RoyalMusic" and "KenMusic" are one tune, and that "CityNoises", "Shower",
    /// "Driving" and "Mall" are sounds of a place rather than music. Read from 1.8E's CoreGameScene (each
    /// track's AudioSource clip); the four "Quiet" and copy tracks play the same file at another volume.
    /// </summary>
    // English on purpose: the game's own file names.
    private static readonly Dictionary<string, string> Recordings = new(System.StringComparer.Ordinal)
    {
        ["Music"] = "NS-Funky 2",
        ["ChurchMusic"] = "ChurchLofi",
        ["GabrielMusic"] = "GabrielLofi",
        ["SamanthaLofi"] = "SamanthaLofi",
        ["evelynlabmusic"] = "Evelynlabmusic",
        ["LibraryLofi"] = "LibraryLofi",
        ["CityNoises"] = "City Ambience",
        ["Shower"] = "shower",
        ["ShowerQuiet"] = "shower",
        ["Driving"] = "01827 motorway driving",
        ["DrivingQuiet"] = "01827 motorway driving",
        ["Mall"] = "Mall_Ambience_Traveling_through_Mall_ODY-1219-045",
        ["ClubMusic"] = "EDM Cyberpunk (99 BPM) (02-50 SEC) MP3",
        ["RoyalMusic"] = "Rich and Luxury",
        ["Suburban"] = "Rich and Luxury",
        ["Beach"] = "Rich and Luxury",
        ["GymMusic"] = "In Chill Hop",
        ["Romantic"] = "lofi_romantic",
        ["scary"] = "Horror Background Ambience (No Voc)",
        ["Hiking"] = "MorningMountainHike_109_Loop_JHungerX",
        ["fantasy"] = "fantasyloop",
        ["Scifi"] = "Cinematic Retro Sci-Fi Background",
        ["forestchinese"] = "Fantasy Mystery Forest",
        ["CelesteAudio"] = "Core of Universe",
        ["JapanLofi"] = "Japan Lofi Full Version",
        ["TropicalLofi"] = "JL179_01 - Blue",
        ["WinterLofi"] = "Cozy Winter Lofi Hip Hop",
        ["News"] = "Its News",
        ["Badlands"] = "BadlandsMusic",
        ["Mafia"] = "Mafia Comedy - Loop",
        ["KenMusic"] = "Rich and Luxury",
        ["HalloweenMusic"] = "Lofi Halloween Treats Loop 1",
        ["DemonicMusic"] = "Demon Spawn Loop",
        ["SadDemonMusic"] = "LeSadMusic",
        ["CountrySideMusic"] = "Italy Travel Lo-Fi - Loop",
        ["HarborMusic"] = "Industrial Lofi",
        ["CyberMusic"] = "Cyber Sleeper Loop",
        ["CasinoMusic"] = "Slick Moves Loop",
    };

    /// <summary>The recording a game track's scene gives it, or null for a name that is not one of the game's. For
    /// <see cref="Default"/> that is only one of the songs it picks from: see <see cref="SongsOf"/>.</summary>
    public static string? RecordingOf(string? track)
        => track != null && Recordings.TryGetValue(track, out var r) ? r : null;

    /// <summary>
    /// The songs <see cref="Default"/> picks from each time it comes on (measured in 1.8E, 2026-12-08): a Game Creator
    /// trigger on it sets <c>Core[Random-music]</c> to a random number, and its conditions set the clip for 1 to 5
    /// and leave the scene's own (the first here) for anything else.
    /// </summary>
    // English on purpose: the game's own file names.
    private static readonly string[] DefaultSongs =
        { "NS-Funky 2", "Cafe Lounge - Loop", "In Chill Hop", "lo fi", "Lounge Music", "Relaxing Barber Shop - Loop" };

    /// <summary>Every song a game track can play: one for most, <see cref="DefaultSongs"/> for the game's own Music,
    /// none for a name that is not one of the game's.</summary>
    public static IReadOnlyList<string> SongsOf(string? track)
        => string.Equals(track, Default, System.StringComparison.Ordinal) ? DefaultSongs
         : RecordingOf(track) is { } r ? new[] { r } : System.Array.Empty<string>();

    /// <summary>
    /// The volume each track's AudioSource plays at, in 1.8E's CoreGameScene (read 2026-12-08, with the recordings
    /// above): what the Music tab plays a game track at, through <see cref="GameLoudness.Music"/> as a pack's track.
    /// </summary>
    private static readonly Dictionary<string, float> Volumes = new(System.StringComparer.Ordinal)
    {
        ["Music"] = 0.4f, ["ChurchMusic"] = 0.4f, ["GabrielMusic"] = 0.4f, ["SamanthaLofi"] = 0.4f,
        ["evelynlabmusic"] = 0.4f, ["LibraryLofi"] = 0.4f, ["CityNoises"] = 0.5f, ["Shower"] = 0.5f,
        ["ShowerQuiet"] = 0.25f, ["Driving"] = 0.75f, ["DrivingQuiet"] = 0.4f, ["Mall"] = 0.5f,
        ["ClubMusic"] = 0.5f, ["RoyalMusic"] = 0.5f, ["Suburban"] = 0.5f, ["Beach"] = 0.5f,
        ["GymMusic"] = 0.5f, ["Romantic"] = 0.5f, ["scary"] = 0.6f, ["Hiking"] = 0.6f,
        ["fantasy"] = 0.25f, ["Scifi"] = 0.45f, ["forestchinese"] = 0.25f, ["CelesteAudio"] = 0.25f,
        ["JapanLofi"] = 0.25f, ["TropicalLofi"] = 0.25f, ["WinterLofi"] = 0.25f, ["News"] = 0.25f,
        ["Badlands"] = 0.4f, ["Mafia"] = 0.4f, ["KenMusic"] = 0.4f, ["HalloweenMusic"] = 0.4f,
        ["DemonicMusic"] = 0.4f, ["SadDemonMusic"] = 0.25f, ["CountrySideMusic"] = 0.5f, ["HarborMusic"] = 0.3f,
        ["CyberMusic"] = 0.3f, ["CasinoMusic"] = 0.4f,
    };

    /// <summary>The volume a game track's AudioSource plays at, or null for a name that is not one of the game's.</summary>
    public static float? VolumeOf(string? track)
        => track != null && Volumes.TryGetValue(track, out var v) ? v : null;

    private static IReadOnlyList<string>? _allSongs;

    /// <summary>Every recording the game's tracks play, each once, in the tracks' order.</summary>
    public static IReadOnlyList<string> AllSongs
        => _allSongs ??= All.SelectMany(SongsOf).Distinct(System.StringComparer.Ordinal).ToList();

    /// <summary>
    /// Where the editor keeps its copies of the game's recordings: smaller ones, to listen to in the Music tab
    /// (2026-12-08; the author: "the compressed previews would be best"). Made from the game's own files by
    /// GameMusicPreviewTests' maker; beside the editor as <c>VanillaMusic/&lt;recording&gt;.ogg</c>.
    /// </summary>
    public static string PreviewFolder => System.IO.Path.Combine(System.AppContext.BaseDirectory, "VanillaMusic");

    /// <summary>The file a recording's copy is kept in, there or not.</summary>
    public static string PreviewFileOf(string song) => System.IO.Path.Combine(PreviewFolder, song + ".ogg");

    /// <summary>A recording's copy to listen to, or null when the editor has none.</summary>
    public static string? PreviewOf(string? song)
        => !string.IsNullOrEmpty(song) && System.IO.File.Exists(PreviewFileOf(song!)) ? PreviewFileOf(song!) : null;

    /// <summary>What a game track plays, as a short line: its song, or for one that picks at random, how many it
    /// picks from (the songs are in <see cref="SongsOf"/>). Null for a name that is not one of the game's.</summary>
    public static string? SongLine(string? track)
    {
        var songs = SongsOf(track);
        return songs.Count switch
        {
            0 => null,
            1 => songs[0],
            _ => SMSModForge.Localization.Loc.F("music.game.random", "count", songs.Count),
        };
    }
}
