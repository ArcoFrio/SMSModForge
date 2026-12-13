using System;
using System.Collections.Generic;
using System.Linq;

namespace SMSModForge.Model;

/// <summary>
/// The people the game puts in its rooms (2.0.0, Arco's visual round 2: "also change everything about the vanilla game"),
/// read from the level catalog: what is drawn with the game's NPC material (<see cref="VanillaLevelCatalog.IsNpc"/>), less
/// what only looks like one - the shadows under some, and a second, faint copy hung under a person as its reflection.
/// </summary>
public static class GamePeople
{
    /// <param name="Level">The level it stands in, by the game's name for it.</param>
    /// <param name="Path">Where it stands below that level.</param>
    /// <param name="Node">What the game has there.</param>
    /// <param name="Groups">How many groups of people its room picks one from as the player arrives; 0 when it is in none.</param>
    /// <param name="On">It is there without anything in the game switching it on.</param>
    public sealed record Person(string Level, string Path, VanillaLevelCatalog.Node Node, int Groups, bool On)
    {
        /// <summary>What a record that changes it is known by.</summary>
        public string Id => Level + "/" + Path;

        public string Name => Node.Name;

        /// <summary>What it stands under, below the level; "" right under it.</summary>
        public string Under => Path.Length > Name.Length ? Path[..^(Name.Length + 1)] : "";

        /// <summary>The game's picture of it, as the editor ships it; "" when it ships none.</summary>
        public string Art => VanillaLevelCatalog.FindNodeArt(VanillaLevelCatalog.FindLevel(Level), Node);
    }

    private static IReadOnlyList<Person>? _all;

    /// <summary>Every one, by room in the game's order.</summary>
    public static IReadOnlyList<Person> All => _all ??= Read();

    private static Person[] Read()
    {
        var found = new List<Person>();
        foreach (var level in VanillaLevelCatalog.All)
            if (level.Hierarchy != null) Walk(level, level.Hierarchy, "", 0, true, found);
        return found.ToArray();
    }

    private static void Walk(VanillaLevelCatalog.Level level, VanillaLevelCatalog.Node under, string prefix, int groups, bool on, List<Person> into)
    {
        int here = under.Children.Count(IsGroup);
        foreach (var node in under.Children)
        {
            string path = prefix + node.Name;
            // One of several groups, all of them off: the game switches one on, whichever comes up.
            bool picked = here > 1 && IsGroup(node);
            int among = picked ? here : groups;
            bool there = on && (node.ActiveSelf || picked);
            if (VanillaLevelCatalog.IsNpc(node) && !IsShadow(node) && !IsCopyOf(node, under)) into.Add(new Person(level.GoName, path, node, among, there));
            Walk(level, node, path + "/", among, there, into);
        }
    }

    private static bool IsGroup(VanillaLevelCatalog.Node node) => !node.ActiveSelf && node.Name.StartsWith("Group_", StringComparison.Ordinal);
    private static bool IsShadow(VanillaLevelCatalog.Node node) => node.SpriteRenderer!.Sprite == "Shadow";
    private static bool IsCopyOf(VanillaLevelCatalog.Node node, VanillaLevelCatalog.Node person)
        => VanillaLevelCatalog.IsNpc(person) && person.SpriteRenderer!.Sprite == node.SpriteRenderer!.Sprite;
}
