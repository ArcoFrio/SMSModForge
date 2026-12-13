using System.Linq;
using SMSModForge.Model;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// A row of a place's hierarchy moved under another (after 1.10.1, the author: "can we support clicking and dragging
/// in the hierarchy to change the hierarchy level of a GO?"): the same object, its name and everything under it, with
/// nothing renamed and nothing in the recycle bin - where copy, paste and delete made a "_copy" and binned the
/// original. Refused where the game or the place cannot have it: the game's own objects stay where the game has them,
/// characters stand only in the NPCs part, nothing goes inside itself, and two of one name side by side would leave a
/// path that names either (DESIGN-HIERARCHY-DRAG.md).
/// </summary>
public sealed class PlaceObjectMoveTests
{
    private sealed class Fixture
    {
        public readonly PlaceViewModel Place;
        public GameObjectViewModel Group => Top("Group");
        public GameObjectViewModel Kid => Group.Children.Single(c => c.Name == "Kid");
        public GameObjectViewModel Anis => Place.NpcsNode.Children.Single(c => c.Name == "Anis");
        public GameObjectViewModel Other => Place.NpcsNode.Children.Single(c => c.Name == "Other");
        public NpcPlacementViewModel Guard => Anis.Npcs.Single(n => n.Model.Name == "Guard");
        public NpcPlacementViewModel Guard2 => Anis.Npcs.Single(n => n.Model.Name == "Guard2");
        public PlaceObjects Objects => Place.Objects;

        public Fixture()
        {
            var def = new PlaceDef { Key = "p", InternalName = "P", DisplayName = "P" };
            def.GameObjects.Add(new GameObjectDef { Name = "Group", Children = { new GameObjectDef { Name = "Kid" } } });
            def.GameObjects.Add(new GameObjectDef { Name = "Lamp", Bind = true, Baseline = new VanillaLevelCatalog.Node { Name = "Lamp", ActiveSelf = true } });
            def.GameObjects.Add(new GameObjectDef { Name = "ByName", Bind = true });
            def.GameObjects.Add(new GameObjectDef { Name = "Beside", CopyOf = "5_Levels/5_MyRoom/Thing", CopyBeside = true });
            def.GameObjects.Add(new GameObjectDef { Name = "A" });
            def.GameObjects.Add(new GameObjectDef { Name = "B" });
            def.GameObjects.Add(new GameObjectDef { Name = "C" });
            var npcs = new GameObjectDef { Name = "NPCs", Role = GameObjectDef.RoleNpcRoot };
            npcs.Children.Add(new GameObjectDef
            {
                Name = "Anis",
                Npcs = { new NpcPlacementDef { Npc = "anis", Name = "Guard" }, new NpcPlacementDef { Npc = "anis", Name = "Guard2" } },
            });
            npcs.Children.Add(new GameObjectDef { Name = "Other" });
            def.GameObjects.Add(npcs);
            Place = new PlaceViewModel(def);
        }

        public GameObjectViewModel Top(string name) => Place.GameObjects.Single(g => g.Name == name);
    }

    [Fact]
    public void TheSameObjectMovesUnderItsNewParent()
    {
        var f = new Fixture();
        var kid = f.Kid.Model;
        var made = f.Objects.Move(f.Kid, f.Anis, int.MaxValue);

        var row = Assert.IsType<GameObjectViewModel>(made);
        Assert.Same(kid, row.Model);
        Assert.Equal("Kid", row.Name);
        Assert.Contains(row, f.Anis.Children);
        Assert.Contains(kid, f.Anis.Model.Children);
        Assert.Empty(f.Group.Children);
        Assert.Empty(f.Group.Model.Children);
        Assert.Empty(f.Objects.Bin);
        Assert.Empty(f.Place.Model.RecycleBin);
        // Under the NPCs object now: it can hold characters, as its new place says.
        Assert.True(row.CanHostNpcs);
        Assert.Same(f.Objects, row.Tree);

        // Control: what pasting a copy there does instead - a "_copy" beside the original.
        f.Objects.Copy(row);
        var pasted = Assert.IsType<GameObjectViewModel>(f.Objects.Paste(f.Anis));
        Assert.Equal("Kid_copy", pasted.Name);
        Assert.NotSame(kid, pasted.Model);
    }

    [Fact]
    public void TheGameOwnObjectsStayPut()
    {
        var f = new Fixture();
        Assert.Equal(MoveRefusal.GameOwned, f.Objects.CanMove(f.Top("Lamp"), f.Group));
        Assert.Equal(MoveRefusal.Bound, f.Objects.CanMove(f.Top("ByName"), f.Group));
        Assert.Equal(MoveRefusal.CopyBeside, f.Objects.CanMove(f.Top("Beside"), f.Group));
        Assert.Equal(MoveRefusal.NpcRoot, f.Objects.CanMove(f.Place.NpcsNode, f.Group));
        Assert.Null(f.Objects.Move(f.Top("Lamp"), f.Group, 0));
        Assert.Contains(f.Top("Lamp"), f.Place.GameObjects);
        Assert.DoesNotContain(f.Group.Children, c => c.Name == "Lamp");

        // Control: one of the pack's own goes where Lamp could not.
        Assert.Equal(MoveRefusal.None, f.Objects.CanMove(f.Top("A"), f.Group));
    }

    [Fact]
    public void NotIntoItself()
    {
        var f = new Fixture();
        Assert.Equal(MoveRefusal.IntoItself, f.Objects.CanMove(f.Group, f.Kid));
        Assert.Equal(MoveRefusal.IntoItself, f.Objects.CanMove(f.Group, f.Group));
        Assert.Null(f.Objects.Move(f.Group, f.Kid, 0));
        Assert.Single(f.Group.Children);
        // Control: the child can go out from under it.
        Assert.Equal(MoveRefusal.None, f.Objects.CanMove(f.Kid, null));
    }

    [Fact]
    public void CharactersOnlyInNpcs()
    {
        var f = new Fixture();
        Assert.Equal(MoveRefusal.CharactersOnlyInNpcs, f.Objects.CanMove(f.Guard, f.Group));
        Assert.Equal(MoveRefusal.CharactersOnlyInNpcs, f.Objects.CanMove(f.Guard, null));
        // Anis carries Guard: it cannot leave the NPCs part either.
        Assert.Equal(MoveRefusal.CharactersOnlyInNpcs, f.Objects.CanMove(f.Anis, null));
        Assert.Equal(MoveRefusal.CharactersOnlyInNpcs, f.Objects.CanMove(f.Anis, f.Group));
        Assert.Null(f.Objects.Move(f.Guard, f.Group, 0));
        Assert.Equal(2, f.Anis.Npcs.Count);

        // Control: onto another object in the NPCs part it moves, the same character.
        var guard = f.Guard.Model;
        var made = Assert.IsType<NpcPlacementViewModel>(f.Objects.Move(f.Guard, f.Other, 0));
        Assert.Same(guard, made.Model);
        Assert.Contains(made, f.Other.Npcs);
        Assert.Single(f.Anis.Npcs);
        Assert.Empty(f.Objects.Bin);
        // And Anis, inside the NPCs part, still moves within it.
        Assert.Equal(MoveRefusal.None, f.Objects.CanMove(f.Anis, f.Other));
    }

    [Fact]
    public void NotOnACharacter()
    {
        var f = new Fixture();
        Assert.Equal(MoveRefusal.NotOnCharacter, f.Objects.CanMove(f.Guard, f.Guard2));
        // Control: an object can ride on a character.
        Assert.Equal(MoveRefusal.None, f.Objects.CanMove(f.Kid, f.Guard2));
        var made = Assert.IsType<GameObjectViewModel>(f.Objects.Move(f.Kid, f.Guard2, 0));
        Assert.Contains(made, f.Guard2.Children);
    }

    [Fact]
    public void ANameOnlyCaseApartIsTaken()
    {
        // A game's level seeds the game's objects into the pack's by name, case apart (VanillaLevelSeeder): an own
        // "kid" beside a "Kid" could be taken for it. Paste keeps such names apart too.
        var f = new Fixture();
        f.Place.GameObjects.First(g => g.Name == "A").Name = "kid";
        Assert.Equal(MoveRefusal.NameTaken, f.Objects.CanMove(f.Top("kid"), f.Group));
        // Control: a name of its own goes.
        Assert.Equal(MoveRefusal.None, f.Objects.CanMove(f.Top("B"), f.Group));
    }

    [Fact]
    public void NameTaken()
    {
        var f = new Fixture();
        f.Anis.AdoptAt(new GameObjectDef { Name = "Kid" }, 0);
        Assert.Equal(MoveRefusal.NameTaken, f.Objects.CanMove(f.Kid, f.Anis));
        // A character's name counts beside an object's: both are what a path names under Anis.
        f.Other.AdoptAt(new GameObjectDef { Name = "Guard" }, 0);
        Assert.Equal(MoveRefusal.NameTaken, f.Objects.CanMove(f.Guard, f.Other));
        Assert.Null(f.Objects.Move(f.Kid, f.Anis, 0));
        Assert.Single(f.Group.Children);
        // Control: among its own siblings it is no clash with itself.
        Assert.Equal(MoveRefusal.None, f.Objects.CanMove(f.Kid, f.Group));
        Assert.Equal(MoveRefusal.None, f.Objects.CanMove(f.Guard, f.Anis));
    }

    [Fact]
    public void GapCountsTheListBeforeTheMove()
    {
        var f = new Fixture();
        string Order() => string.Join(",", f.Place.GameObjects.Select(g => g.Name).Where(n => n is "A" or "B" or "C"));
        int at(string name) => f.Place.GameObjects.IndexOf(f.Top(name));

        // A dropped in the gap after B (before C): B, A, C.
        f.Objects.Move(f.Top("A"), null, at("C"));
        Assert.Equal("B,A,C", Order());
        Assert.Equal(f.Place.GameObjects.Select(g => g.Model), f.Place.Model.GameObjects);
        // C dropped in the gap before B: C, B, A.
        f.Objects.Move(f.Top("C"), null, at("B"));
        Assert.Equal("C,B,A", Order());
        // Past the end: last of the place's own, before the NPCs object that stays last.
        f.Objects.Move(f.Top("C"), null, int.MaxValue);
        Assert.True(f.Place.GameObjects[^1].IsNpcRoot);
        Assert.Equal("C", f.Place.GameObjects[^2].Name);
        Assert.Equal(f.Place.GameObjects.Select(g => g.Model), f.Place.Model.GameObjects);

        // Characters count among the characters: Guard2 before Guard.
        f.Objects.Move(f.Guard2, f.Anis, 0);
        Assert.Equal(new[] { "Guard2", "Guard" }, f.Anis.Npcs.Select(n => n.Model.Name));
        Assert.Equal(new[] { "Guard2", "Guard" }, f.Anis.Model.Npcs.Select(n => n.Name));
    }
}
