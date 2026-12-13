using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// Where a record is used, for the list at the foot of each tab's record (Arco's visual round 2: "add more hotlinks
/// everywhere"): every condition and action that names it, and every field that names it outright, each at the
/// record it is in, by the path the editor goes there by. The same matching a rename makes, so the list and a rename
/// never disagree.
/// </summary>
public sealed class RecordUsesTests
{
    private static NodeActionDef Action(string type, string key, string value)
        => new() { Type = type, Params = new Dictionary<string, string> { [key] = value } };

    private static ModPack Pack()
    {
        var pack = PackRepository.CreateEmpty("uses.pack");
        var chat = new DialogueDef { Key = "Chat" };
        var line = new DialogueNodeDef { Id = 1, Text = "Hi.", Actor = "Ann" };
        line.ActionsOnStart.Add(Action(NodeActionTypes.ActivateScene, "scene", "Kiss"));
        line.ActionsOnStart.Add(Action(NodeActionTypes.PlaySFX, "clip", "Boom"));
        chat.Nodes.Add(line);
        pack.Dialogues.Add(chat);
        pack.Dialogues.Add(new DialogueDef { Key = "Other" });

        var rule = new UpdateRuleDef { Key = "Rule" };
        rule.Actions.Add(Action(NodeActionTypes.Quest, Shared.QuestVocabulary.QuestParam, "Errand"));
        rule.Actions.Add(Action(NodeActionTypes.PlayDialogue, "dialogue", "Other"));
        pack.IntegrationRules.Add(rule);

        var dock = new PlaceDef { Key = "Dock", InternalName = "Dock", DisplayName = "Dock" };
        var stand = new GameObjectDef { Name = "Stand" };
        stand.Npcs.Add(new NpcPlacementDef { Npc = "Guard" });
        dock.GameObjects.Add(stand);
        pack.Places.Add(dock);
        pack.MapButtons.Add(new MapButtonDef { Label = "To the dock", Target = "Dock", District = "Seaside" });
        pack.Uis.Add(new UiDef { Id = "Hud", ButtonSound = "Boom" });
        return pack;
    }

    private static List<string> PathsOf(ModPack pack, RefKind kind, string key)
        => ReferenceRenamer.UsesOf(pack, kind, key).Select(s => s.Path).ToList();

    [Fact]
    public void EachKindOfRecord_IsFoundWhereItIsNamed_AtTheRecordThatNamesIt()
    {
        var pack = Pack();
        // An action's param, by its schema.
        Assert.Equal(new[] { "dialogues[Chat].nodes[id=1]" }, PathsOf(pack, RefKind.Scene, "Kiss"));
        Assert.Equal(new[] { "integrationRules[Rule]" }, PathsOf(pack, RefKind.Dialogue, "Other"));
        // A quest named by its action, not a schema type.
        Assert.Equal(new[] { "integrationRules[Rule]" }, PathsOf(pack, RefKind.Quest, "Errand"));
        // Fields that name a record outright: who speaks a line, where an NPC stands, where a button goes.
        Assert.Equal(new[] { "dialogues[Chat].nodes[id=1]" }, PathsOf(pack, RefKind.Character, "Ann"));
        Assert.Equal(new[] { "places[Dock]" }, PathsOf(pack, RefKind.Npc, "Guard"));
        Assert.Equal(new[] { "mapButtons[0]" }, PathsOf(pack, RefKind.Place, "Dock"));
        // Both: a line plays the sound, and a screen's buttons sound like it.
        Assert.Equal(new[] { "dialogues[Chat].nodes[id=1]", "uis[Hud]" }, PathsOf(pack, RefKind.Sfx, "Boom"));
    }

    [Fact]
    public void ANameNothingUses_IsFoundNowhere_AndTheSameMatchingRenames()
    {
        var pack = Pack();
        // The control: a record nobody names.
        Assert.Empty(ReferenceRenamer.UsesOf(pack, RefKind.Scene, "Nobody"));
        Assert.Empty(ReferenceRenamer.UsesOf(pack, RefKind.Npc, "Nobody"));
        // What the list finds is what a rename changes: as many places as references rewritten, here one each.
        foreach (var (kind, key) in new[] { (RefKind.Character, "Ann"), (RefKind.Npc, "Guard"), (RefKind.Place, "Dock") })
        {
            int found = ReferenceRenamer.UsesOf(pack, kind, key).Count;
            Assert.Equal(found, ReferenceRenamer.Rename(pack, kind, key, key + "2"));
            Assert.Empty(ReferenceRenamer.UsesOf(pack, kind, key));
        }
    }
}
