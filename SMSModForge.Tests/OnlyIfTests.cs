using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// "Only if" on any action (2.0.0): what it saves, its tick, and every walk over a pack's conditions reaching it. The
/// game's side is checked in the game.
/// </summary>
public sealed class OnlyIfTests
{
    private static NodeActionDef Add(string name, string onlyIfName)
    {
        var a = new NodeActionDef { Type = NodeActionTypes.IncrementVariable };
        a.Params["name"] = name;
        a.Params["delta"] = "1";
        var c = new NodeConditionDef { Type = NodeConditionTypes.VariableCompare };
        c.Params["name"] = onlyIfName;
        c.Params["comparison"] = "equals";
        c.Params["value"] = "true";
        a.OnlyIf.Add(c);
        return a;
    }

    /// <summary>One "Only if" in a rule, inside a dice roll's branch, in a place's hook and on a screen's click.</summary>
    private static ModPack Pack(string asked)
    {
        var pack = PackRepository.CreateEmpty("only.if");
        pack.Variables.Add(new PackVariableDef { Name = "coins", Type = PackVariableType.Int, DefaultValue = "0" });
        pack.Variables.Add(new PackVariableDef { Name = "met", Type = PackVariableType.Bool, DefaultValue = "false" });
        var dice = new NodeActionDef { Type = NodeActionTypes.DiceRoll };
        dice.Branches.Add(new DiceBranchDef { Chance = 50, Action = Add("coins", asked) });
        dice.Branches.Add(new DiceBranchDef { Chance = 50, Action = new NodeActionDef { Type = NodeActionTypes.DeactivateAllScenes } });
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Actions = { Add("coins", asked), dice } });
        pack.Places.Add(new PlaceDef { Key = "p", OnEnter = { new LevelHookDef { Actions = { Add("coins", asked) } } } });
        pack.Uis.Add(new UiDef { Id = "u", Name = "U", Nodes = { new UiNodeDef { Name = "b", OnClick = { Add("coins", asked) } } } });
        return pack;
    }

    [Fact]
    public void An_action_without_one_is_saved_as_before()
    {
        var plain = new NodeActionDef { Type = NodeActionTypes.SetVariable };
        Assert.DoesNotContain("onlyIf", JsonConvert.SerializeObject(plain));
        string with = JsonConvert.SerializeObject(Add("coins", "met"));
        Assert.Contains("onlyIf", with);
        Assert.Equal("met", JsonConvert.DeserializeObject<NodeActionDef>(with)!.OnlyIf.Single().Params["name"]);
    }

    [Fact]
    public void The_tick_starts_one_condition_and_keeps_what_it_takes_off()
    {
        var def = new NodeActionDef { Type = NodeActionTypes.SetVariable };
        var row = new NodeActionViewModel(def);
        Assert.False(row.HasOnlyIf);
        Assert.Null(row.OnlyIf);

        row.HasOnlyIf = true;
        Assert.Single(def.OnlyIf);
        row.OnlyIf!.Items.Single().VarName = "met";
        row.OnlyIf.AddCommand.Execute(null);
        Assert.Equal(2, def.OnlyIf.Count);

        row.HasOnlyIf = false;
        Assert.Empty(def.OnlyIf);
        row.HasOnlyIf = true;
        Assert.Equal(2, def.OnlyIf.Count);
        Assert.Equal("met", row.OnlyIf!.Items[0].VarName);

        // The last one removed takes the tick off.
        row.OnlyIf.Items[0].RemoveCommand.Execute(null);
        Assert.True(row.HasOnlyIf);
        row.OnlyIf.Items[0].RemoveCommand.Execute(null);
        Assert.False(row.HasOnlyIf);
        Assert.Null(row.OnlyIf);

        Assert.False(new NodeActionViewModel(new NodeActionDef { Type = NodeActionTypes.VanillaStep }).TakesOnlyIf);
    }

    [Fact]
    public void Every_walk_over_the_packs_conditions_reaches_it()
    {
        var pack = Pack("met");
        var hits = PackWalk.ConditionsAt(pack).Where(h => h.Condition.Params.GetValueOrDefault("name") == "met").ToList();
        Assert.Equal(4, hits.Count);
        Assert.All(hits, h => Assert.NotEqual("", h.At.Path));     // found where they are, not "somewhere in the pack"

        Assert.True(VariableRenamer.RenameReferences(pack, "met", "knows") >= 4);
        Assert.DoesNotContain(PackWalk.Conditions(pack), h => h.Condition.Params.GetValueOrDefault("name") == "met");
    }

    [Fact]
    public void Validate_reads_it_everywhere_an_action_is()
    {
        static string[] Where(ModPack pack) => PackValidator.Validate(pack, Path.GetTempPath())
            .Where(i => i.Code == "condition.undeclaredVariable").Select(i => i.Where).ToArray();
        Assert.Empty(Where(Pack("met")));                           // the control
        var found = Where(Pack("mett"));
        foreach (var w in found) Assert.Contains(".onlyIf[0].", w);
        Assert.Contains(found, w => w.StartsWith("integrationRules[r].actions[0]."));
        Assert.Contains(found, w => w.StartsWith("integrationRules[r].actions[1].") && w.Contains("branch[0]"));
        Assert.Contains(found, w => w.StartsWith("places[p].onEnter[0]."));
        Assert.Contains(found, w => w.StartsWith("uis[u].nodes[b].onClick[0]."));
    }

    /// <summary>Until 2.0.0 only a conversation's actions and a quest's were checked one by one.</summary>
    [Fact]
    public void Validate_checks_a_rules_a_places_and_a_screens_actions_too()
    {
        var pack = Pack("met");
        pack.IntegrationRules[0].Actions[0].Params["name"] = "coinz";
        pack.Places[0].OnEnter[0].Actions[0].Params["name"] = "coinz";
        pack.Uis[0].Nodes[0].OnClick[0].Params["name"] = "coinz";
        var found = PackValidator.Validate(pack, Path.GetTempPath()).Where(i => i.Code == "action.undeclaredVariable").ToList();
        Assert.Equal(3, found.Count);
        Assert.DoesNotContain(PackValidator.Validate(Pack("met"), Path.GetTempPath()), i => i.Code == "action.undeclaredVariable");
    }
}
