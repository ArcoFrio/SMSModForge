using System.Collections.Generic;
using System.IO;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Shared;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The Variable action's multiply, random number, keep within and add text, and the Variable condition's between and
/// one of (2.0.0): the sums the game runs (<see cref="VarChange"/> is compiled into both), what the rows write, and what
/// Validate says. Each with its control.
/// </summary>
public sealed class VariableChangeTests
{
    [Theory]
    [InlineData(VarChange.Multiply, 10, "0.5", "", 5.0)]
    [InlineData(VarChange.Multiply, 10, "-2", "", -20.0)]
    [InlineData(VarChange.Limit, 10, "0", "5", 5.0)]
    [InlineData(VarChange.Limit, -3, "0", "5", 0.0)]
    [InlineData(VarChange.Limit, 3, "0", "5", 3.0)]
    [InlineData(VarChange.Limit, 10, "5", "0", 5.0)]      // written the wrong way round
    [InlineData(VarChange.Limit, 10, "", "5", 5.0)]       // no lowest
    [InlineData(VarChange.Limit, -99, "", "5", -99.0)]
    [InlineData(VarChange.Limit, -99, "0", "", 0.0)]      // no highest
    public void A_number_changes_as_the_operation_says(string how, double was, string value, string to, double now)
        => Assert.Equal(now, VarChange.Number(how, was, value, to, 0.5));

    [Theory]
    [InlineData(VarChange.Multiply, "", "")]
    [InlineData(VarChange.Multiply, "2,5", "")]           // a comma is no decimal point in a pack
    [InlineData(VarChange.Limit, "", "")]
    [InlineData(VarChange.RandomNumber, "1", "")]
    [InlineData("no such change", "1", "2")]
    public void A_change_with_nothing_to_work_with_is_none(string how, string value, string to)
        => Assert.Null(VarChange.Number(how, 10, value, to, 0.5));

    [Fact]
    public void A_die_shows_every_whole_number_and_nothing_else()
    {
        var seen = Enumerable.Range(0, 601).Select(i => VarChange.Number(VarChange.RandomNumber, 0, "1", "6", i / 600.0)!.Value).ToList();
        Assert.Equal(new double[] { 1, 2, 3, 4, 5, 6 }, seen.Distinct().OrderBy(n => n));
        // Each as often as the others: the last one is not only the very top of the roll.
        Assert.InRange(seen.Count(n => n == 6), 95, 105);
        // With a decimal at either end it is any number between.
        Assert.Equal(1.25, VarChange.Number(VarChange.RandomNumber, 0, "0.5", "2", 0.5));
    }

    [Theory]
    [InlineData("Monday", "Monday, Friday", true)]
    [InlineData("Friday", "Monday, Friday", true)]
    [InlineData("Tuesday", "Monday, Friday", false)]
    [InlineData("Mon", "Monday, Friday", false)]
    [InlineData("a b", "a b,c", true)]
    [InlineData("b", "[\"a\",\"b\"]", true)]              // a whole List variable
    [InlineData("c", "[\"a\",\"b\"]", false)]
    [InlineData("", "", false)]
    public void One_of_takes_any_of_the_values(string actual, string values, bool met)
        => Assert.Equal(met, VarChange.IsOneOf(actual, values));

    [Fact]
    public void One_of_goes_by_what_the_variable_holds()
    {
        Assert.True(VarChange.IsOneOf(2, "1, 2.0, 3"));
        Assert.False(VarChange.IsOneOf("2", "1, 2.0, 3"));  // the control: a text is compared as text
        Assert.True(VarChange.IsOneOf(2, "[1,2]"));
    }

    [Theory]
    [InlineData(5, "1", "5", true)]
    [InlineData(1, "1", "5", true)]
    [InlineData(5.1, "1", "5", false)]
    [InlineData(3, "5", "1", true)]
    [InlineData(99, "1", "", true)]
    [InlineData(0, "1", "", false)]
    [InlineData(0, "", "", false)]
    public void Between_has_both_ends_in_it(double actual, string from, string to, bool met)
        => Assert.Equal(met, VarChange.IsBetween(actual, from, to));

    // ── The rows ─────────────────────────────────────────────────────────

    [Fact]
    public void Each_operation_writes_its_own_settings_and_puts_the_others_aside()
    {
        var def = new NodeActionDef { Type = NodeActionTypes.SetVariable };
        var row = new NodeActionViewModel(def) { VarName = "coins", VarValue = "7" };

        row.VarOperation = NodeActionViewModel.OpLimit;
        Assert.Equal(NodeActionTypes.ChangeVariable, def.Type);
        Assert.Equal(VarChange.Limit, def.Params[VarChange.OperationParam]);
        Assert.True(row.IsVariableFamily);
        Assert.True(row.VarTakesRange);
        row.VarValue = "0";
        row.VarValueTo = "100";

        row.VarOperation = NodeActionViewModel.OpMultiply;
        Assert.False(row.VarTakesRange);
        Assert.False(def.Params.ContainsKey(VarChange.ToParam));
        row.VarValueTo = "5";                                   // a hidden box writes nothing
        Assert.False(def.Params.ContainsKey(VarChange.ToParam));

        row.VarOperation = "Set";
        Assert.Equal(NodeActionTypes.SetVariable, def.Type);
        Assert.False(def.Params.ContainsKey(VarChange.OperationParam));

        row.VarOperation = NodeActionViewModel.OpLimit;         // back, with what it had
        Assert.Equal("100", row.VarValueTo);
        Assert.Equal("coins", row.VarName);

        foreach (var op in NodeActionViewModel.VariableOperations)
        {
            row.VarOperation = op;
            Assert.Equal(op, row.VarOperation);
            Assert.Empty(ParamsRead.LeftOverOnAction(def.Type, def.Params));
        }
    }

    [Fact]
    public void Between_takes_two_values_and_the_other_comparisons_one()
    {
        var def = new NodeConditionDef { Type = NodeConditionTypes.VariableCompare };
        var row = new NodeConditionViewModel(def) { VarName = "coins", VarValue = "1" };
        Assert.False(row.IsBetween);
        row.VarComparison = VarChange.Between;
        Assert.True(row.IsBetween);
        row.VarValueTo = "5";
        Assert.Equal("5", def.Params["valueTo"]);
        row.VarComparison = VarChange.OneOf;
        Assert.False(def.Params.ContainsKey("valueTo"));
        row.VarComparison = VarChange.Between;
        Assert.Equal("5", row.VarValueTo);
        Assert.Equal("1", row.VarValue);
        Assert.NotEqual(new NodeConditionViewModel(new NodeConditionDef { Type = NodeConditionTypes.VariableCompare }).ValueHint, row.ValueHint);
    }

    [Fact]
    public void A_one_of_row_takes_typed_values_for_a_yes_no_variable_too()
    {
        var was = NodeConditionViewModel.VariableKindLookup;
        try
        {
            NodeConditionViewModel.VariableKindLookup = (_, _) => VariableKind.YesNo;
            var row = new NodeConditionViewModel(new NodeConditionDef { Type = NodeConditionTypes.VariableCompare }) { VarName = "met" };
            Assert.True(row.VarValueIsBool);                    // the control: equals has the two buttons
            row.VarComparison = VarChange.OneOf;
            Assert.False(row.VarValueIsBool);
            Assert.True(row.VarValueIsText);
        }
        finally { NodeConditionViewModel.VariableKindLookup = was; }
    }

    /// <summary>A rename reaches both ends of a range, a $name in a Delta, and a $name a game variable is set from -
    /// and leaves one of the game's variables of the same name alone.</summary>
    [Fact]
    public void A_rename_follows_every_value_that_names_the_variable()
    {
        var pack = PackRepository.CreateEmpty("change.pack");
        var rule = new UpdateRuleDef { Key = "r" };
        var limit = Change("coins", VarChange.Limit, "$low", "$coins");
        var delta = new NodeActionDef { Type = NodeActionTypes.IncrementVariable, Params = { ["name"] = "x", ["delta"] = "$coins" } };
        var game = new NodeActionDef { Type = NodeActionTypes.SetVariable, Params = { ["name"] = "coins", ["source"] = "vanilla", ["value"] = "$coins" } };
        var fromGame = new NodeActionDef { Type = NodeActionTypes.SetVariable, Params = { ["name"] = "coins", ["value"] = "$coins", ["valueSource"] = "vanilla" } };
        rule.Actions.AddRange(new[] { limit, delta, game, fromGame });
        rule.Conditions.Add(Ask(VarChange.Between, "1", "$coins"));
        pack.IntegrationRules.Add(rule);

        Assert.Equal(7, Services.VariableRenamer.RenameReferences(pack, "coins", "money"));
        Assert.Equal(("money", "$low", "$money"), (limit.Params["name"], limit.Params["value"], limit.Params["valueTo"]));
        Assert.Equal("$money", delta.Params["delta"]);
        Assert.Equal(("coins", "$money"), (game.Params["name"], game.Params["value"]));
        Assert.Equal(("money", "$coins"), (fromGame.Params["name"], fromGame.Params["value"]));
        Assert.Equal("$money", rule.Conditions[0].Params["valueTo"]);
    }

    // ── Validate ─────────────────────────────────────────────────────────

    private static List<string> Codes(NodeConditionDef? condition = null, NodeActionDef? action = null)
    {
        var pack = PackRepository.CreateEmpty("change.pack");
        pack.Variables.Add(new PackVariableDef { Name = "coins", Type = PackVariableType.Int, DefaultValue = "0" });
        pack.Variables.Add(new PackVariableDef { Name = "words", Type = PackVariableType.String, DefaultValue = "" });
        var rule = new UpdateRuleDef { Key = "r" };
        rule.Conditions.Add(condition ?? new NodeConditionDef { Type = NodeConditionTypes.AlwaysTrue });
        rule.Actions.Add(action ?? Change("coins", VarChange.Multiply, "2"));
        pack.IntegrationRules.Add(rule);
        return PackValidator.Validate(pack, Path.GetTempPath())
            .Where(i => i.Where.StartsWith("integrationRules[r]")).Select(i => i.Code).ToList();
    }

    private static NodeActionDef Change(string name, string how, string value, string? to = null)
    {
        var a = new NodeActionDef { Type = NodeActionTypes.ChangeVariable };
        a.Params["name"] = name;
        a.Params[VarChange.OperationParam] = how;
        a.Params[VarChange.ValueParam] = value;
        if (to != null) a.Params[VarChange.ToParam] = to;
        return a;
    }

    private static NodeConditionDef Ask(string how, string value, string? to = null)
    {
        var c = new NodeConditionDef { Type = NodeConditionTypes.VariableCompare };
        c.Params["name"] = "coins";
        c.Params["comparison"] = how;
        c.Params["value"] = value;
        if (to != null) c.Params["valueTo"] = to;
        return c;
    }

    [Fact]
    public void Validate_names_a_change_the_game_would_not_make()
    {
        Assert.Empty(Codes());                                                                        // the controls
        Assert.Empty(Codes(action: Change("coins", VarChange.Limit, "", "100")));
        Assert.Empty(Codes(action: Change("coins", VarChange.RandomNumber, "1", "$coins")));
        Assert.Empty(Codes(action: Change("words", VarChange.AddText, " and more")));

        Assert.Contains("action.changeValueMissing", Codes(action: Change("coins", VarChange.RandomNumber, "1", "")));
        Assert.Contains("action.changeNotNumber", Codes(action: Change("coins", VarChange.Multiply, "twice")));
        Assert.Contains("action.unknownOperation", Codes(action: Change("coins", "halve", "2")));
        Assert.Contains("action.undeclaredVariable", Codes(action: Change("coinz", VarChange.Multiply, "2")));
        Assert.Contains("action.changeNeedsNumber", Codes(action: Change("words", VarChange.Multiply, "2")));
        Assert.Contains("action.changeNeedsText", Codes(action: Change("coins", VarChange.AddText, "x")));
    }

    [Fact]
    public void Validate_knows_the_two_new_comparisons()
    {
        Assert.Empty(Codes(Ask(VarChange.Between, "1", "5")));
        Assert.Empty(Codes(Ask(VarChange.Between, "", "5")));
        Assert.Empty(Codes(Ask(VarChange.OneOf, "1, 2")));
        Assert.Contains("condition.paramValueMissing", Codes(Ask(VarChange.Between, "", "")));
        Assert.Contains("condition.paramValueMissing", Codes(Ask(VarChange.OneOf, "")));
        Assert.Contains("condition.betweenNotNumber", Codes(Ask(VarChange.Between, "1", "lots")));
        Assert.Contains("condition.undeclaredVariable", Codes(Ask(VarChange.Between, "1", "$coinz")));
        Assert.Contains("condition.unknownComparison", Codes(Ask("roughly", "1")));
    }
}
