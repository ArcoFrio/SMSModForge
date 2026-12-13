using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// The game's recordings (2.0.0): every one it can play, what plays it, and the editor's copy to hear. The list is
/// <c>VanillaSounds/sounds.json</c>, made from the game's data by <c>Tools/Sounds/build_sound_list.py</c>; the copies are
/// made from the game's own files by SceneSoundPreviewTests' maker, as the music's are (<see cref="VanillaMusic"/>), and sit
/// beside it as <c>&lt;name&gt;.ogg</c>. A recording one of the game's tracks plays has its copy with the music's. One
/// longer than <see cref="SampleOver"/> has its first <see cref="SampleSeconds"/> only.
/// </summary>
public static class VanillaSounds
{
    public const double SampleOver = 30, SampleSeconds = 20;

    /// <param name="Name">Its name in the game, spaces at its end and all: "JL179_01 - Blue " has one.</param>
    /// <param name="Group">What it is for: <see cref="Groups"/>.</param>
    /// <param name="Uses">How many of the game's objects play it.</param>
    /// <param name="By">The first of them, by the first two names of where each is, with how many are under it.</param>
    public sealed record Recording(string Name, string Group, double Seconds, int Uses, IReadOnlyList<(string Path, int Count)> By)
    {
        /// <summary>What a pack changes it by, and its copy's file is named: the name without the space.</summary>
        public string Id => Name.Trim();
    }

    /// <summary>The groups, in the order the SFX tab lists them.</summary>
    // English on purpose: the data's own words.
    public static readonly IReadOnlyList<string> Groups = new[] { "buttons", "typing", "rewards", "story", "places", "minigames", "radio", "music" };

    private static readonly Lazy<IReadOnlyList<Recording>> Read = new(() =>
    {
        string file = Path.Combine(PreviewFolder, "sounds.json");
        if (!File.Exists(file)) return Array.Empty<Recording>();
        var rows = JsonConvert.DeserializeObject<List<Row>>(File.ReadAllText(file))!;
        return rows.Select(r => new Recording(r.Name, r.Group, r.Seconds, r.Uses, r.By.Select(b => ((string)b[0], Convert.ToInt32(b[1]))).ToList()))
                   .OrderBy(r => Groups.ToList().IndexOf(r.Group)).ToList();
    });

    private sealed class Row
    {
        public string Name = "", Group = "";
        public double Seconds = 0;
        public int Uses = 0;
        public List<object[]> By = new();
    }

    /// <summary>Every recording the game can play, by group.</summary>
    public static IReadOnlyList<Recording> Recordings => Read.Value;

    private static readonly Lazy<Dictionary<string, Recording>> ById = new(() => Recordings.ToDictionary(r => r.Id, StringComparer.Ordinal));

    public static Recording? Find(string? name) => name != null && ById.Value.TryGetValue(name.Trim(), out var r) ? r : null;

    /// <summary>The recordings with a copy of their own here: those no track of the game's plays.</summary>
    public static IReadOnlyList<string> All => _all ??= Recordings.Select(r => r.Id).Where(n => !VanillaMusic.AllSongs.Contains(n)).ToList();
    private static IReadOnlyList<string>? _all;

    /// <summary>Its copy is only its beginning.</summary>
    public static bool IsSample(Recording r) => r.Seconds > SampleOver && !VanillaMusic.AllSongs.Contains(r.Id);

    public static string PreviewFolder => Path.Combine(AppContext.BaseDirectory, "VanillaSounds");

    /// <summary>The file a sound's copy is kept in, there or not.</summary>
    public static string PreviewFileOf(string name) => Path.Combine(PreviewFolder, name.Trim() + ".ogg");

    /// <summary>A sound's copy to listen to, or null when the editor has none.</summary>
    public static string? PreviewOf(string? name)
        => string.IsNullOrWhiteSpace(name) ? null : File.Exists(PreviewFileOf(name!)) ? PreviewFileOf(name!) : VanillaMusic.PreviewOf(name!.Trim());
}
