using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Shared;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>Tests that read names out of the one pack that is open: nothing that opens another may run beside them.</summary>
[CollectionDefinition("ActivePack", DisableParallelization = true)]
public sealed class ActivePackCollection { }

/// <summary>
/// The sentence over an action's or a condition's row (2.0.0): what it says for each kind, with the pack's own names
/// in it, and that it is said again when the row changes.
/// </summary>
[Collection("ActivePack")]
public sealed class RowSentencesTests : IDisposable
{
    private readonly ModPack? _before = PackRepository.ActivePack;

    public RowSentencesTests()
    {
        var dana = new CharacterDef { Key = "dana", DisplayName = "Dana Vale" };
        dana.Outfits.Add(new OutfitDef { Key = "day", GameObjectName = "DanaDay" });
        dana.Outfits.Add(new OutfitDef { Key = "night", GameObjectName = "DanaNight" });
        var pack = new ModPack();
        pack.Characters.Add(dana);
        pack.Places.Add(new PlaceDef { Key = "lighthouse", DisplayName = "The Lighthouse" });
        pack.Scenes.Add(new SceneDef { Key = "scene1", DisplayName = "The first night" });
        pack.Music.Add(new MusicDef { Key = "theme", DisplayName = "Dana's theme" });
        pack.Dialogues.Add(new DialogueDef { Key = "dinner", DisplayName = "Dinner" });
        PackRepository.ActivePack = pack;
    }

    public void Dispose() => PackRepository.ActivePack = _before;

    private static Dictionary<string, string> Params(string[] pairs)
        => Enumerable.Range(0, pairs.Length / 2).ToDictionary(i => pairs[2 * i], i => pairs[2 * i + 1]);

    private static NodeActionDef Action(string type, params string[] pairs) => new() { Type = type, Params = Params(pairs) };
    private static NodeConditionDef Condition(string type, params string[] pairs) => new() { Type = type, Params = Params(pairs) };

    private static string Say(NodeActionDef a) => RowSentences.Heading(a).Replace(RowSentences.Open, '[').Replace(RowSentences.Close, ']');
    private static string Say(NodeConditionDef c) => RowSentences.Heading(c).Replace(RowSentences.Open, '[').Replace(RowSentences.Close, ']');

    [Theory]
    [InlineData("Set [coins] to [5]", NodeActionTypes.SetVariable, "name", "coins", "value", "5")]
    [InlineData("Set [coins] to […]", NodeActionTypes.SetVariable, "name", "coins")]
    [InlineData("Add [1] to [coins]", NodeActionTypes.IncrementVariable, "name", "coins")]
    [InlineData("Take [3] from [coins]", NodeActionTypes.IncrementVariable, "name", "coins", "delta", "-3")]
    [InlineData("Set [coins] to a random number from [1] to [6]", NodeActionTypes.ChangeVariable, "name", "coins", "operation", "randomNumber", "value", "1", "valueTo", "6")]
    [InlineData("Show [The first night]", NodeActionTypes.SetGameObjectActive, "kind", "Scene", "target", "scene1", "active", "true")]
    [InlineData("Hide [Dana Vale (night)]", NodeActionTypes.SetGameObjectActive, "kind", "Bust", "target", "DanaNight", "active", "false")]
    [InlineData("Switch off [Lamp in The Lighthouse]", NodeActionTypes.SetGameObjectActive, "kind", "GameObjects", "target", "Desk/Lamp", "overlayLevel", "place:lighthouse", "active", "false")]
    [InlineData("Toggle [Button]", NodeActionTypes.SetGameObjectActive, "kind", "Direct Path", "target", "9_MainCanvas/TalkButton/Button", "active", "toggle")]
    [InlineData("Travel to [The Lighthouse], with the music [Dana's theme]", NodeActionTypes.Travel, "target", "place:lighthouse", "music", "theme")]
    [InlineData("Animate [Dana Vale]: [Hop]", NodeActionTypes.Animate, "kind", "Character", "target", "dana", "animation", "hop")]
    [InlineData("Animate [Dana Vale]: [Lean], [30°], until it is cleared", NodeActionTypes.Animate, "kind", "Character", "target", "dana", "animation", "lean", "degrees", "30", "once", "false")]
    [InlineData("End [Hop] on [Dana Vale]", NodeActionTypes.Animate, "kind", "Character", "target", "dana", "animation", "clear", "clear", "hop")]
    [InlineData("Camera: [Zoom], [150%], until it is cleared", NodeActionTypes.CameraControls, "move", "zoom", "percent", "150", "once", "false")]
    [InlineData("End every movement of the camera", NodeActionTypes.CameraControls, "move", "clear")]
    [InlineData("Switch the music to [Dana's theme]", NodeActionTypes.Music, "do", "switch", "music", "theme")]
    [InlineData("Set the music's loudness to [40%], over [2] s", NodeActionTypes.Music, "do", "loudness", "loudness", "40", "seconds", "2")]
    [InlineData("Play the conversation [Dinner]", NodeActionTypes.PlayDialogue, "dialogue", "dinner")]
    [InlineData("Send the signal [Knock], after [3] s", NodeActionTypes.EmitSignal, "signal", "Knock", "seconds", "3")]
    [InlineData("Put a random value of [guests] in [guest], except [$busy]", NodeActionTypes.PickRandomFromList, "fromList", "guests", "name", "guest", "excluding", "$busy")]
    public void An_action_says_what_it_does(string said, string type, params string[] pairs) => Assert.Equal(said, Say(Action(type, pairs)));

    [Theory]
    [InlineData("[coins] is at least [10]", NodeConditionTypes.VariableCompare, "name", "coins", "comparison", "greater or equal", "value", "10")]
    [InlineData("[coins] is between [1] and [6]", NodeConditionTypes.VariableCompare, "name", "coins", "comparison", "between", "value", "1", "valueTo", "6")]
    [InlineData("The player is in [The Lighthouse]", NodeConditionTypes.LevelActive, "level", "place:lighthouse")]
    [InlineData("Today is [Monday or Friday]", NodeConditionTypes.Day, "look", "weekday", "days", "Monday,Friday")]
    [InlineData("Today is [Autumn]", NodeConditionTypes.Day, "look", "season", "seasons", "Autumn")]
    [InlineData("[Dinner] was played today", NodeConditionTypes.ConversationPlayed, "dialogue", "dinner", "played", "today")]
    [InlineData("Times [Dinner] was played: at least [3]", NodeConditionTypes.ConversationPlayed, "dialogue", "dinner", "played", "times", "amount", "atLeast", "count", "3")]
    [InlineData("The pack [com.other] is installed, version [1.2] or later", NodeConditionTypes.PackInstalled, "pack", "com.other", "minVersion", "1.2")]
    [InlineData("A chance of [50%], rolled once a day", NodeConditionTypes.DailyChance)]
    [InlineData("A chance of [25%], rolled every time", NodeConditionTypes.Random, "chance", "0.25")]
    public void A_condition_says_what_it_asks(string said, string type, params string[] pairs) => Assert.Equal(said, Say(Condition(type, pairs)));

    [Fact]
    public void Conditions_together_are_said_together_and_never_two_ways()
    {
        NodeConditionDef coins = Condition(NodeConditionTypes.VariableCompare, "name", "coins", "value", "5"),
                         there = Condition(NodeConditionTypes.LevelActive, "level", "place:lighthouse");
        there.Negate = true;
        var group = new NodeConditionDef { Type = NodeConditionTypes.GroupAll, Conditions = new() { coins, there } };
        Assert.Equal("[coins] is [5] and not: the player is in [The Lighthouse]", Say(group));
        group.Type = NodeConditionTypes.GroupAny;
        Assert.Equal("[coins] is [5] or not: the player is in [The Lighthouse]", Say(group));
        group.Negate = true;
        Assert.Equal("None of these: [coins] is [5], not: the player is in [The Lighthouse]", Say(group));
        group.Type = NodeConditionTypes.GroupAll;
        Assert.StartsWith("Not all of these: ", Say(group));
        // A group in a group would be read two ways: it is counted.
        var outer = new NodeConditionDef { Type = NodeConditionTypes.GroupAny, Conditions = new() { group, coins } };
        Assert.Equal("Any of [2] conditions holds", Say(outer));

        var act = Action(NodeActionTypes.Wait, "seconds", "2");
        act.OnlyIf.Add(there);
        Assert.Equal("Wait [2] s, only if not: the player is in [The Lighthouse]", Say(act));
    }

    /// <summary>Every kind the lists offer has a sentence, in words: none says the type's own name, as one this editor
    /// does not know does, and none leaves a place for a value unfilled.</summary>
    [Fact]
    public void Every_kind_offered_has_a_sentence_of_its_own()
    {
        var wrong = new List<string>();
        foreach (string type in NodeActionTypes.All)
        {
            string said = Say(Action(type));
            if (said.Contains(type, StringComparison.Ordinal) && said.Split(' ')[0] == type && type.Any(char.IsLower) && type.Skip(1).Any(char.IsUpper) || said.Contains('{')) wrong.Add(type + ": " + said);
        }
        foreach (string type in NodeConditionTypes.AllOneShot)
        {
            string said = Say(Condition(type));
            if (said.StartsWith(type, StringComparison.Ordinal) && type.Skip(1).Any(char.IsUpper) || said.Contains('{')) wrong.Add(type + ": " + said);
        }
        Assert.Empty(wrong);
        Assert.StartsWith("NotAKind", Say(Action("NotAKind")));   // what the loop looks for, where it is
    }

    [Fact]
    public void A_row_says_its_sentence_again_when_what_is_in_it_changes()
    {
        var action = Action(NodeActionTypes.Wait, "seconds", "2");
        action.OnlyIf.Add(new NodeConditionDef { Type = NodeConditionTypes.GroupAll, Conditions = new() { Condition(NodeConditionTypes.VariableCompare, "name", "coins", "value", "5") } });
        var row = new NodeActionViewModel(action);
        var heard = new List<string?>();
        row.PropertyChanged += (_, e) => heard.Add(e.PropertyName);

        var group = row.OnlyIf!.Items[0];
        group.Children[0].SetParam("value", "7");
        Assert.Contains(nameof(IFoldingRow.Sentence), heard);
        Assert.Equal("Wait 2 s, only if coins is 7", row.Display);

        heard.Clear();
        group.AddLeafCommand.Execute(null);
        Assert.Contains(nameof(IFoldingRow.Sentence), heard);
        heard.Clear();
        group.Children[1].RemoveCommand.Execute(null);
        Assert.Contains(nameof(IFoldingRow.Sentence), heard);

        // Folding is the editor's own: it is nothing to say again, and nothing an undo would look for.
        heard.Clear();
        group.IsOpen = false;
        Assert.DoesNotContain(nameof(IFoldingRow.Sentence), heard);
        Assert.True(group.IsOnlyShown(nameof(IFoldingRow.IsOpen)));
        Assert.False(group.IsOnlyShown("Type"));
    }
}
