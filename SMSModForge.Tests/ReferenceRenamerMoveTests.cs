using System.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Shared;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// An object moved in a level's hierarchy (after 1.10.1) keeps every row that found it: a Set Active, a Fade, a
/// condition aimed at it - or at something under it - by a path through where it was would find nothing after the
/// move, the way the game looks a path up, and say nothing about it. Each row that would now find another object, or
/// none, is pointed at the new path of the one it found before; a bare name the game still finds is left as written.
/// </summary>
public sealed class ReferenceRenamerMoveTests
{
    /// <summary>A cave: Group with Kid at the top; NPCs with Anis, who has the character Guard.</summary>
    private static (ModPack Pack, GameObjectDef Group, GameObjectDef Kid, GameObjectDef Anis, UpdateRuleDef Rule) Cave()
    {
        var pack = PackRepository.CreateEmpty("move.pack");
        var place = new PlaceDef { Key = "cave" };
        var kid = new GameObjectDef { Name = "Kid" };
        var group = new GameObjectDef { Name = "Group", Children = { kid } };
        var anis = new GameObjectDef { Name = "Anis", Npcs = { new NpcPlacementDef { Npc = "anis", Name = "Guard" } } };
        var npcs = new GameObjectDef { Name = "NPCs", Role = GameObjectDef.RoleNpcRoot, Children = { anis } };
        place.GameObjects.Add(group);
        place.GameObjects.Add(npcs);
        pack.Places.Add(place);
        var rule = new UpdateRuleDef { Key = "rule" };
        pack.IntegrationRules.Add(rule);
        return (pack, group, kid, anis, rule);
    }

    private static NodeActionDef Aimed(UpdateRuleDef rule, string target, string level = "place:cave", string kind = "GameObjects")
    {
        var a = new NodeActionDef { Type = NodeActionTypes.SetGameObjectActive };
        a.Params["kind"] = kind;
        a.Params["target"] = target;
        if (level.Length > 0) a.Params["overlayLevel"] = level;
        rule.Actions.Add(a);
        return a;
    }

    private static void MoveUnder(GameObjectDef what, GameObjectDef from, GameObjectDef to)
    {
        from.Children.Remove(what);
        to.Children.Add(what);
    }

    [Fact]
    public void APathThroughTheMovedObjectFollowsIt()
    {
        var (pack, group, kid, anis, rule) = Cave();
        var row = Aimed(rule, "Group > Kid");
        int n = ReferenceRenamer.KeepLevelTargets(pack, kid, () => MoveUnder(kid, group, anis));
        Assert.Equal(1, n);
        Assert.Equal("NPCs > Anis > Kid", row.Params["target"]);
    }

    [Fact]
    public void WithoutItThePathFindsNothing()
    {
        // Control: the move alone leaves the row aimed where nothing is - what the call is there to prevent.
        var (pack, group, kid, anis, rule) = Cave();
        var row = Aimed(rule, "Group > Kid");
        MoveUnder(kid, group, anis);
        Assert.Equal("Group > Kid", row.Params["target"]);
        var level = pack.Places.Single().GameObjects;
        Assert.Empty(level.Single(g => g.Name == "Group").Children);
    }

    [Fact]
    public void APathThatStillFindsItIsLeftAlone()
    {
        // The game anchors a path's first name anywhere in the level: "Group > Kid" still finds Kid with Group
        // moved under Anis, and "NPCs > Anis > Guard" with nothing on its way moved. Neither is rewritten.
        var (pack, group, _, anis, rule) = Cave();
        var place = pack.Places.Single();
        var row = Aimed(rule, "Group > Kid");
        var whole = Aimed(rule, "Group");
        var guard = Aimed(rule, "NPCs > Anis > Guard", kind: "NPCs");
        int n = ReferenceRenamer.KeepLevelTargets(pack, group, () => { place.GameObjects.Remove(group); anis.Children.Add(group); });
        Assert.Equal(0, n);
        Assert.Equal("Group > Kid", row.Params["target"]);
        Assert.Equal("Group", whole.Params["target"]);
        Assert.Equal("NPCs > Anis > Guard", guard.Params["target"]);
    }

    [Fact]
    public void APathFromAboveItFollowsIt()
    {
        // A path that names where it hung, from above it, finds nothing once it hangs elsewhere: rewritten.
        var (pack, group, kid, anis, rule) = Cave();
        var place = pack.Places.Single();
        var npcs = place.GameObjects.Single(g => g.IsNpcRoot);
        var outer = new GameObjectDef { Name = "Outer" };
        place.GameObjects.Remove(group);
        outer.Children.Add(group);
        place.GameObjects.Insert(0, outer);
        var row = Aimed(rule, "Outer > Group > Kid");
        int n = ReferenceRenamer.KeepLevelTargets(pack, group, () => { outer.Children.Remove(group); anis.Children.Add(group); });
        Assert.Equal(1, n);
        Assert.Equal("NPCs > Anis > Group > Kid", row.Params["target"]);
        Assert.Same(npcs, place.GameObjects.Single(g => g.IsNpcRoot));
    }

    [Fact]
    public void ABareNameIsLeftAlone()
    {
        var (pack, group, kid, anis, rule) = Cave();
        var row = Aimed(rule, "Kid");
        Assert.Equal(0, ReferenceRenamer.KeepLevelTargets(pack, kid, () => MoveUnder(kid, group, anis)));
        Assert.Equal("Kid", row.Params["target"]);
    }

    [Fact]
    public void SlashesStaySlashes()
    {
        var (pack, group, kid, anis, rule) = Cave();
        var row = Aimed(rule, "Group/Kid");
        ReferenceRenamer.KeepLevelTargets(pack, kid, () => MoveUnder(kid, group, anis));
        Assert.Equal("NPCs/Anis/Kid", row.Params["target"]);
    }

    [Fact]
    public void AnotherLevelIsLeftAlone()
    {
        var (pack, group, kid, anis, rule) = Cave();
        var elsewhere = Aimed(rule, "Group > Kid", level: "vanilla:Beach");
        var here = Aimed(rule, "Group > Kid");
        Assert.Equal(1, ReferenceRenamer.KeepLevelTargets(pack, kid, () => MoveUnder(kid, group, anis)));
        Assert.Equal("Group > Kid", elsewhere.Params["target"]);
        Assert.Equal("NPCs > Anis > Kid", here.Params["target"]);
    }

    [Fact]
    public void ACharacterMovedTakesTheRowsAimedAtIt()
    {
        var (pack, _, _, anis, rule) = Cave();
        var row = Aimed(rule, "NPCs > Anis > Guard", kind: "NPCs");
        var guard = anis.Npcs.Single();
        var npcs = pack.Places.Single().GameObjects.Single(g => g.IsNpcRoot);
        var other = new GameObjectDef { Name = "Other" };
        npcs.Children.Add(other);
        Assert.Equal(1, ReferenceRenamer.KeepLevelTargets(pack, guard, () => { anis.Npcs.Remove(guard); other.Npcs.Add(guard); }));
        Assert.Equal("NPCs > Other > Guard", row.Params["target"]);
        Assert.Empty(anis.Npcs);
    }

    [Fact]
    public void ARowNamingNoLevelIsLeftAlone()
    {
        // A row with no Level is looked up across the whole game by the game, which reads no " > " path there: made a
        // path, it would find nothing. It is left as written. Control: the same row naming the level is followed.
        var (pack, group, kid, anis, rule) = Cave();
        var noLevel = Aimed(rule, "Group > Kid", level: "");
        var here = Aimed(rule, "Group > Kid");
        Assert.Equal(1, ReferenceRenamer.KeepLevelTargets(pack, kid, () => MoveUnder(kid, group, anis)));
        Assert.Equal("Group > Kid", noLevel.Params["target"]);
        Assert.Equal("NPCs > Anis > Kid", here.Params["target"]);
    }

    [Fact]
    public void ShadowingIsCaught()
    {
        // Two objects called Lamp; a row names the SECOND by its bare name. The first moved after it in the tree
        // would be the one the game finds first: the row is given the second's path, so it keeps finding it.
        var pack = PackRepository.CreateEmpty("shadow.pack");
        var place = new PlaceDef { Key = "cave" };
        var first = new GameObjectDef { Name = "Lamp" };
        var second = new GameObjectDef { Name = "Lamp" };
        var a = new GameObjectDef { Name = "A", Children = { first } };
        var b = new GameObjectDef { Name = "B", Children = { second } };
        var c = new GameObjectDef { Name = "C" };
        place.GameObjects.AddRange(new[] { a, b, c });
        pack.Places.Add(place);
        var rule = new UpdateRuleDef { Key = "rule" };
        pack.IntegrationRules.Add(rule);
        var row = Aimed(rule, "B > Lamp");
        var bare = Aimed(rule, "Lamp");
        // Before: "Lamp" finds the first (under A). Moving the first under C puts it after B's: "Lamp" now finds
        // the second, so the bare row, which found the first, is pointed at the first's new path.
        int n = ReferenceRenamer.KeepLevelTargets(pack, first, () => { a.Children.Remove(first); c.Children.Add(first); });
        Assert.Equal(1, n);
        Assert.Equal("C > Lamp", bare.Params["target"]);
        Assert.Equal("B > Lamp", row.Params["target"]);
    }
}
