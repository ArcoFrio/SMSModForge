using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Shared;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The pack's sets of actions (2.0.0): saved, checked, renamed with what runs them, found by every walk over a pack's
/// actions, and their black screens' words translated. How they run is checked in the game (Q1).
/// </summary>
public sealed class ActionSetTests
{
    private static ActionSetDef Set(string key, params NodeActionDef[] actions)
    {
        var set = new ActionSetDef { Key = key, DisplayName = key };
        set.Actions.AddRange(actions);
        return set;
    }

    private static ModPack Pack()
    {
        var pack = PackRepository.CreateEmpty("sets.pack");
        pack.Variables.Add(new PackVariableDef { Name = "coins", Type = PackVariableType.Int, DefaultValue = "0" });
        pack.ActionSets.Add(Set("pay", InGameSuitePacks.Add("coins")));
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Actions = { InGameSuitePacks.RunSet("pay") } });
        return pack;
    }

    private static string[] Codes(ModPack pack) => PackValidator.Validate(pack, Path.GetTempPath())
        .Where(i => i.Code.StartsWith("actionSet.") || i.Code.EndsWith("ctionSet")).Select(i => i.Code).OrderBy(c => c).ToArray();

    [Fact]
    public void A_pack_without_one_is_saved_as_before_and_one_comes_back_as_it_was()
    {
        string dir = Directory.CreateTempSubdirectory("sets").FullName;
        try
        {
            PackRepository.Save(PackRepository.CreateEmpty("none"), dir);
            Assert.DoesNotContain("actionSet", File.ReadAllText(Path.Combine(dir, "modpack.json")));
            PackRepository.Save(Pack(), dir);
            var back = PackRepository.Load(dir)!;
            Assert.Equal("pay", back.ActionSets.Single().Key);
            Assert.Equal("coins", back.ActionSets.Single().Actions.Single().Params["name"]);
            // What the plugin reads of it.
            var read = ActionSets.Read(JObject.Parse(File.ReadAllText(Path.Combine(dir, "modpack.json"))));
            Assert.Equal("IncrementVariable", (string?)read["pay"].Single()["type"]);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Validate_says_what_is_wrong_with_one()
    {
        Assert.Empty(Codes(Pack()));   // the control

        var pack = Pack();
        pack.IntegrationRules[0].Actions[0].Params[ActionSets.SetParam] = "pays";
        Assert.Equal(new[] { "action.unknownActionSet", "actionSet.neverRun" }, Codes(pack));

        pack = Pack();
        pack.IntegrationRules[0].Actions[0].Params[ActionSets.SetParam] = "";
        Assert.Equal(new[] { "action.noActionSet", "actionSet.neverRun" }, Codes(pack));

        // Back to itself through another set, and inside a dice roll.
        pack = Pack();
        var dice = new NodeActionDef { Type = NodeActionTypes.DiceRoll };
        dice.Branches.Add(new DiceBranchDef { Chance = 50, Action = InGameSuitePacks.RunSet("pay") });
        dice.Branches.Add(new DiceBranchDef { Chance = 50, Action = InGameSuitePacks.Add("coins") });
        pack.ActionSets.Add(Set("other", dice));
        pack.ActionSets[0].Actions.Add(InGameSuitePacks.RunSet("other"));
        Assert.Equal(new[] { "actionSet.runsItself", "actionSet.runsItself" }, Codes(pack));
        // Without the way back neither does.
        dice.Branches[0].Action = InGameSuitePacks.Add("coins");
        Assert.Empty(Codes(pack));

        pack = Pack();
        pack.ActionSets[0].Actions.Clear();
        pack.ActionSets.Add(Set("pay", InGameSuitePacks.Add("coins")));
        Assert.Equal(new[] { "actionSet.duplicateKey", "actionSet.empty" }, Codes(pack));
    }

    [Fact]
    public void Its_own_actions_are_checked_and_counted_like_any_others()
    {
        var pack = Pack();
        pack.ActionSets[0].Actions[0].Params["name"] = "coinz";
        Assert.Contains(PackValidator.Validate(pack, Path.GetTempPath()),
            i => i.Code == "action.undeclaredVariable" && i.Where.StartsWith("actionSets[pay].actions[0]"));
        Assert.Equal(1, VariableRenamer.RenameReferences(pack, "coinz", "coins"));
        Assert.Equal("coins", pack.ActionSets[0].Actions[0].Params["name"]);
        Assert.Contains(PackWalk.ActionsAt(pack), h => h.At.Path == "actionSets[pay]");
    }

    [Fact]
    public void Renaming_one_takes_what_runs_it_along()
    {
        var pack = Pack();
        pack.ActionSets.Add(Set("pays", InGameSuitePacks.RunSet("pays")));
        Assert.Equal(1, ReferenceRenamer.Rename(pack, RefKind.ActionSet, "pay", "pay2"));
        Assert.Equal("pay2", pack.IntegrationRules[0].Actions[0].Params[ActionSets.SetParam]);
        Assert.Equal("pays", pack.ActionSets[1].Actions[0].Params[ActionSets.SetParam]);   // another's name that starts the same
    }

    [Fact]
    public void A_black_screens_words_in_one_are_translated()
    {
        var pack = Pack();
        pack.ActionSets[0].Actions.Add(InGameSuitePacks.Act(NodeActionTypes.Transitions, (Transitions.StyleParam, Transitions.TextScreen), (Transitions.TextParam, "Later that day")));
        string dir = Directory.CreateTempSubdirectory("sets").FullName;
        try
        {
            PackRepository.Save(pack, dir);
            var sites = PackTexts.Of(JObject.Parse(File.ReadAllText(Path.Combine(dir, "modpack.json"))));
            var site = Assert.Single(sites, s => (string?)s.Holder[s.Field] == "Later that day");
            Assert.Equal("actionSet.pay.transition", site.Key.Substring(0, "actionSet.pay.transition".Length));
        }
        finally { Directory.Delete(dir, true); }
    }
}
