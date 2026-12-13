using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Shared;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The Animate action (2.0.0), which took in Fade sprite, Move, Spin and Transform GameObject: packs that have those, the fields
/// each animation shows, what Validate says, and a character's rename. What it does to an object is seen in the game (N1, N2
/// and Q10), where the old four and what they become are held to the same checks; its sums are in MoveEngineTests.
/// </summary>
public sealed class AnimateActionTests
{
    private static NodeActionDef On(string type, params (string Key, string? Value)[] p)
    {
        var a = new NodeActionDef { Type = type, Params = { ["kind"] = "GameObjects", ["overlayLevel"] = "place:home", ["target"] = "Lamp" } };
        foreach (var (k, v) in p) a.Params[k] = v!;
        return a;
    }

    /// <summary>What one becomes, in the order of the alphabet, without what it is aimed at.</summary>
    private static string Becomes(string type, params (string Key, string? Value)[] p)
    {
        var pack = PackRepository.CreateEmpty("animate.pack");
        var action = On(type, p);
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Actions = { action } });
        var report = PackMigration.Apply(pack);
        Assert.Equal(1, Assert.Single(report.Changes, c => c.What == Loc.T("migration.animate")).Count);
        Assert.Equal(NodeActionTypes.Animate, action.Type);
        Assert.Equal(("GameObjects", "place:home", "Lamp"), (action.Params["kind"], action.Params["overlayLevel"], action.Params["target"]));
        Assert.DoesNotContain(PackMigration.Apply(pack).Changes, c => c.What == Loc.T("migration.animate"));
        return string.Join(" ", action.Params.Where(x => x.Key is not ("kind" or "overlayLevel" or "target")).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
    }

    /// <summary>As the game played each one: with nothing said, with a value emptied, with one that is no number.</summary>
    [Fact]
    public void Each_of_the_four_old_actions_becomes_the_animation_that_does_what_it_did()
    {
        Assert.Equal("animation=fade children=false once=false seconds=2 to=0.25", Becomes(NodeActionTypes.FadeSprite, ("to", "0.25"), ("seconds", "2")));
        Assert.Equal("animation=fade children=false once=false seconds=1 to=0", Becomes(NodeActionTypes.FadeSprite));
        Assert.Equal("animation=fade children=false once=false seconds=0 to=0", Becomes(NodeActionTypes.FadeSprite, ("to", ""), ("seconds", "")));

        Assert.Equal("animation=move once=false relative=true seconds=0.3 x=3 y=-1", Becomes(NodeActionTypes.MoveGameObject, ("x", "3"), ("y", "-1"), ("seconds", "0.3"), ("relative", "true")));
        Assert.Equal("animation=move once=false seconds=1 y=$high", Becomes(NodeActionTypes.MoveGameObject, ("y", "$high")));
        Assert.Equal("animation=clear clear=move seconds=0.2", Becomes(NodeActionTypes.MoveGameObject, ("home", "true"), ("x", "3"), ("relative", "true"), ("seconds", "0.2")));
        Assert.Equal("animation=move once=false seconds=1 x=2", Becomes(NodeActionTypes.MoveGameObject, ("home", "false"), ("x", "2")));

        Assert.Equal("animation=place once=false placeX=0.5 placeY= scale=2 seconds=1.5", Becomes(NodeActionTypes.TransformGameObject, ("x", "0.5"), ("y", ""), ("scale", "2"), ("seconds", "1.5")));
        Assert.Equal("animation=place once=false scale=1.2 seconds=0", Becomes(NodeActionTypes.TransformGameObject, ("scale", "1.2")));

        // So many degrees a second, positive being against the clock: so many seconds a turn.
        Assert.Equal("animation=turn around=own centre once=false round=4 way=counterclockwise", Becomes(NodeActionTypes.SpinGameObject, ("speed", "90"), ("enable", "true")));
        Assert.Equal("animation=turn around=own centre once=false round=8 way=clockwise", Becomes(NodeActionTypes.SpinGameObject, ("speed", "-45")));
        Assert.Equal("animation=turn around=own centre once=false round=360 way=counterclockwise", Becomes(NodeActionTypes.SpinGameObject));
        foreach (var still in new[] { ("enable", "false"), ("speed", "0"), ("speed", ""), ("speed", "fast") })
            Assert.Equal("animation=clear back=false clear=turn seconds=0", Becomes(NodeActionTypes.SpinGameObject, still));
    }

    [Fact]
    public void They_are_found_wherever_actions_are_and_the_file_is_kept_until_it_is_saved()
    {
        var pack = PackRepository.CreateEmpty("animate.pack");
        var node = new DialogueNodeDef { Id = 1, Text = "hi" };
        node.ActionsOnFinish.Add(new NodeActionDef { Type = NodeActionTypes.DiceRoll, Branches = new List<DiceBranchDef> { new() { Chance = 100, Action = On(NodeActionTypes.FadeSprite, ("to", "1")) } } });
        pack.Dialogues.Add(new DialogueDef { Key = "d", Nodes = { node }, RootNodeIds = { 1 } });
        pack.ActionSets.Add(new ActionSetDef { Key = "s", Actions = { On(NodeActionTypes.SpinGameObject) } });
        // One that says nothing and one of another kind stay as they are: the control.
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Actions = { On(NodeActionTypes.SetGameObjectActive), On(NodeActionTypes.TransformGameObject, ("scale", "1")) } });

        string dir = Path.Combine(Path.GetTempPath(), "smsmodforge-animate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            PackRepository.Save(pack, dir);
            string manifest = Path.Combine(dir, "modpack.json"), original = File.ReadAllText(manifest);
            Assert.Contains("SpinGameObject", original);
            var opened = PackRepository.Load(dir);
            Assert.Equal(original, File.ReadAllText(manifest));
            Assert.Equal(NodeActionTypes.Animate, opened.ActionSets[0].Actions[0].Type);
            Assert.Equal(NodeActionTypes.Animate, opened.Dialogues[0].Nodes[0].ActionsOnFinish[0].Branches[0].Action.Type);
            Assert.Equal(new[] { NodeActionTypes.SetGameObjectActive, NodeActionTypes.Animate }, opened.IntegrationRules[0].Actions.Select(a => a.Type));
            PackRepository.Save(opened, dir);
            string saved = File.ReadAllText(manifest);
            foreach (string old in new[] { "SpinGameObject", "FadeSprite", "MoveGameObject", "TransformGameObject" })
            {
                Assert.DoesNotContain(old, saved);
                Assert.DoesNotContain(old, NodeActionTypes.All);
            }
            Assert.Contains(Directory.GetFiles(dir), f => PackMigration.IsBackup(Path.GetFileName(f)) && File.ReadAllText(f) == original);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void Each_animation_shows_its_own_fields_and_those_of_playing_once_only_when_it_does()
    {
        var row = new NodeActionViewModel(new NodeActionDef { Type = NodeActionTypes.Animate }, null);
        string Shown(string animation, string once)
        {
            row.ParamRows.First(r => r.Key == ObjectMoves.MoveParam).Value = animation;
            row.ParamRows.First(r => r.Key == ObjectMoves.OnceParam).Value = once;
            return string.Join(" ", row.ParamRows.Where(r => r.IsShown && r.Key != ObjectMoves.MoveParam).Select(r => r.Key));
        }
        Assert.Equal("around strength speed once lasts", Shown("sway", "true"));
        Assert.Equal("around strength speed once", Shown("sway", "false"));
        Assert.Equal("strength speed once times", Shown("hop", "true"));
        Assert.Equal("way around round once times", Shown("turn", "true"));
        Assert.Equal("degrees around seconds once stays", Shown("lean", "true"));
        Assert.Equal("degrees around seconds once", Shown("lean", "false"));
        Assert.Equal("wide high around seconds once", Shown("stretch", "false"));
        Assert.Equal("color children seconds once", Shown("tint", "false"));
        Assert.Equal("x y relative seconds once stays", Shown("move", "true"));
        Assert.Equal("placeX placeY scale seconds once", Shown("place", "false"));
        Assert.Equal("to children seconds once", Shown("fade", "false"));
        Assert.Equal("direction seconds", Shown("leave", "true"));
        Assert.Equal("clear back seconds", Shown("clear", "true"));
        // Every animation shows something, and what it shows has a default the game reads the same way.
        foreach (string animation in ObjectMoves.Moves) Assert.NotEqual("", Shown(animation, "true"));
    }

    [Fact]
    public void A_new_one_is_aimed_at_a_character_and_says_so_in_its_list()
    {
        var row = new NodeActionViewModel(new NodeActionDef(), null) { DisplayType = NodeActionTypes.Animate };
        Assert.Equal(ObjectMoves.CharacterKind, row.GoCategory);
        Assert.False(row.IsGoLevelScoped);
        row.GoTarget = "anna";
        Assert.Equal(("Character", "anna"), (row.Model.Params["kind"], row.Model.Params["target"]));
        // One that was aimed before it was an Animate stays aimed there.
        var was = new NodeActionViewModel(On(NodeActionTypes.Animate), null);
        Assert.Equal((NodeActionViewModel.CatOverlay, "Lamp"), (was.GoCategory, was.GoTarget));
    }

    private static string[] Codes(params (string Key, string Value)[] p)
    {
        var pack = PackRepository.CreateEmpty("animate.pack");
        pack.Characters.Add(new CharacterDef { Key = "anna", Name = "Anna" });
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Actions = { InGameSuitePacks.Act(NodeActionTypes.Animate, p) } });
        return PackValidator.Validate(pack, Path.GetTempPath()).Where(i => i.Code.StartsWith("action.", StringComparison.Ordinal)).Select(i => i.Code).ToArray();
    }

    [Fact]
    public void Validate_says_what_would_do_nothing_in_the_game()
    {
        (string, string) who = ("kind", "Character"), anna = ("target", "anna");
        Assert.Empty(Codes(who, anna, ("animation", "lean"), ("degrees", "-12.5")));
        Assert.Empty(Codes(who, anna, ("animation", "lean"), ("degrees", "$much")));
        Assert.Equal(new[] { "action.notANumber" }, Codes(who, anna, ("animation", "lean"), ("degrees", "a lot")));
        Assert.Empty(Codes(who, anna, ("animation", "hop"), ("degrees", "a lot")));   // not a field of a hop
        Assert.Equal(new[] { "action.unknownActor" }, Codes(who, ("target", "nobody"), ("animation", "hop")));
        Assert.Single(Codes(who, ("animation", "hop")));   // aimed at nobody
        Assert.Equal(new[] { "action.notAColour" }, Codes(who, anna, ("animation", "tint"), ("color", "reddish")));
        Assert.Empty(Codes(who, anna, ("animation", "tint"), ("color", "#F40")));
        Assert.Empty(Codes(who, anna, ("animation", "tint"), ("color", "$mood")));
        // Empty is "leave it as it is" for a place, and only there.
        Assert.Empty(Codes(who, anna, ("animation", "place"), ("placeX", ""), ("scale", "2")));
        Assert.Equal(new[] { "action.notANumber" }, Codes(who, anna, ("animation", "place"), ("placeX", "left")));
    }

    [Fact]
    public void A_character_renamed_is_still_the_one_animated()
    {
        var pack = PackRepository.CreateEmpty("animate.pack");
        pack.Characters.Add(new CharacterDef { Key = "anna", Name = "Anna" });
        var theirs = InGameSuitePacks.Act(NodeActionTypes.Animate, ("kind", "Character"), ("target", "anna"));
        var path = InGameSuitePacks.Act(NodeActionTypes.Animate, ("kind", "Direct Path"), ("target", "anna"));
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Actions = { theirs, path } });
        ReferenceRenamer.Rename(pack, RefKind.Character, "anna", "annie");
        Assert.Equal(("annie", "anna"), (theirs.Params["target"], path.Params["target"]));
    }
}
