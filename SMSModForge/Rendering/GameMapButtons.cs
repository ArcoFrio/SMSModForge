using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;

namespace SMSModForge.Rendering;

/// <summary>
/// The game's own World Map buttons (2.0.0, R4): its districts, each followed by the places in the ring it opens, as
/// the game's screen has them - the words on each, where a place's button leads, where a district sits and where in its
/// ring a place is. What a pack's <see cref="GameMapButtonDef"/> can change.
/// </summary>
public static class GameMapButtons
{
    /// <param name="Source">What a change names it by (<see cref="GameMapButtonDef.Source"/>).</param>
    /// <param name="IsDistrict">A district, or a place's button in a ring.</param>
    /// <param name="Name">The game's own name for it, where it has no words.</param>
    /// <param name="Words">The words on it.</param>
    /// <param name="Ring">The ring a district opens, or the one a place's button is in.</param>
    /// <param name="Heading">The words of the district it is listed under.</param>
    /// <param name="Level">The level a place's button travels to.</param>
    /// <param name="X">A district's place on the map, across.</param>
    /// <param name="Y">A district's place on the map, up.</param>
    /// <param name="Place">A place's button's place in its ring, 1 the first.</param>
    /// <param name="InRing">How many buttons its ring has, its Return among them.</param>
    public sealed record Entry(string Source, bool IsDistrict, string Name, string Words, string? Ring, string Heading,
                               string? Level, float X, float Y, int Place, int InRing)
    {
        /// <summary>The game has it there and switched off, and nothing of its own switches it on: never seen (Canyon).</summary>
        public bool NeverShown { get; init; }

        /// <summary>The game keeps it locked until its story opens it.</summary>
        public bool Locked => !IsDistrict && Source.StartsWith(GameMapButtonDef.Rings, StringComparison.Ordinal)
                              && LockedOnes.Contains(Source[GameMapButtonDef.Rings.Length..]);
    }

    /// <summary>The places' buttons that switch themselves off as their ring opens, until the game's story unlocks
    /// them (their own triggers in CoreGameScene, 1.8E; GAME_UPDATE_CHECKS.md). Not Foundry/Harbor: its trigger reads a
    /// variable the game no longer has, and lets it show (measured, B10).</summary>
    private static readonly HashSet<string> LockedOnes = new(StringComparer.Ordinal)
    {
        "Badlands/Parkinglotbutton", "Badlands/amusementparkworldmap", "Badlands/tonihomeworldmap", "Downtown/Hospital",
        "Foundry/hauhou", "Plainview/Farm", "Seaside/Sofia", "Suburbs/Ken", "TheHills/Chole",
        "TheHills/Gabriel", "TheHills/Mario", "TheLine/Flowerstoreworldmap", "TheLine/Kate",
    };

    private static IReadOnlyList<Entry>? _all;
    private static readonly object Gate = new();

    /// <summary>Every one, a district and then its places; empty when the game's map was not shipped.</summary>
    public static IReadOnlyList<Entry> All
    {
        get { lock (Gate) return _all ??= Read(); }
    }

    public static Entry? Find(string? source)
        => source is { Length: > 0 } ? All.FirstOrDefault(e => string.Equals(e.Source, source, StringComparison.Ordinal)) : null;

    private static IReadOnlyList<Entry> Read()
    {
        var data = WorldMapData.Game;
        var vanilla = VanillaUiLibrary.Node(VanillaUiCatalog.Find(MapButtonDef.WorldMapScreen));
        if (data == null || vanilla == null) return Array.Empty<Entry>();
        var core = VanillaUiSeed.FromBase(vanilla, VanillaUiLibrary.Assets.NameForKey);
        var districts = core.Children.FirstOrDefault(c => c.Name == "District_Buttons")?.Children ?? new List<UiNodeDef>();
        var rings = core.Children.FirstOrDefault(c => c.Name == "Radial_Buttons")?.Children ?? new List<UiNodeDef>();

        var shown = districts.Select(d => (Node: d, Words: WordsOf(d) ?? d.Name, Ring: data.RingOpenedBy(d.Name)))
                             .OrderBy(d => d.Words, StringComparer.CurrentCultureIgnoreCase).ToList();
        // A ring two districts open (Seaside's, which Canyon opens too) is listed under the one named as it is.
        var ownerOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in shown)
            if (d.Ring != null && (!ownerOf.ContainsKey(d.Ring) || string.Equals(d.Node.Name, d.Ring, StringComparison.Ordinal)))
                ownerOf[d.Ring] = d.Node.Name;

        var all = new List<Entry>();
        foreach (var (node, words, ring) in shown)
        {
            all.Add(new Entry(GameMapButtonDef.Districts + node.Name, true, node.Name, words, ring, words, null,
                              At(node, 0), At(node, 1), 0, 0) { NeverShown = !node.StartActive });
            if (ring == null || ownerOf[ring] != node.Name) continue;
            AddRing(ring, words);
        }
        // A ring no district opens, should a game's version have one: its buttons are still there to change.
        foreach (var r in rings.Where(r => !ownerOf.ContainsKey(r.Name))) AddRing(r.Name, r.Name);
        return all;

        void AddRing(string ring, string heading)
        {
            var buttons = rings.FirstOrDefault(r => r.Name == ring)?.Children ?? new List<UiNodeDef>();
            for (int i = 0; i < buttons.Count; i++)
                if (buttons[i].Name != "Return")
                    all.Add(new Entry(GameMapButtonDef.Rings + ring + "/" + buttons[i].Name, false, buttons[i].Name,
                                      WordsOf(buttons[i]) ?? buttons[i].Name, ring, heading,
                                      data.LevelOf(ring, buttons[i].Name), 0, 0, i + 1, buttons.Count));
        }
    }

    private static float At(UiNodeDef node, int axis) => node.Rect.Position.Length > axis ? node.Rect.Position[axis] : 0;

    private static string? WordsOf(UiNodeDef node)
        => node.Text is { } t && !string.IsNullOrWhiteSpace(t.Value)
            ? string.Join(" ", t.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))   // some are on two lines ("Parking / Lot")
            : node.Children.Select(WordsOf).FirstOrDefault(t => t != null);
}
