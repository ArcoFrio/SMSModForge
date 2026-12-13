using System.IO;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Shared;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The Day condition and "A conversation was played" (2.0.0): what holds on which day, what a save remembers, what
/// Validate says, and the fields the editor draws for them. The game's own calendar is asked in the in-game suite (Q4, Q5).
/// </summary>
public sealed class GameDayTests
{
    private static GameDay.Today On(int passed, int day, int season = 1, int seasonDay = 1, bool trip = false)
        => new() { Passed = passed, Day = day, Season = season, SeasonDay = seasonDay, OnTrip = trip };

    [Fact]
    public void A_day_of_the_week_is_the_games_number_and_a_trip_is_the_weekend_whatever_its_number()
    {
        Assert.True(GameDay.IsWeekday("Monday,Friday", On(0, 1)));
        Assert.True(GameDay.IsWeekday("Monday, friday", On(4, 5)));
        Assert.False(GameDay.IsWeekday("Monday,Friday", On(1, 2)));
        Assert.False(GameDay.IsWeekday("", On(0, 1)));
        // Away, the number stays on 5: it is the weekend, and no longer Friday.
        Assert.True(GameDay.IsWeekday("Weekend", On(5, 5, trip: true)));
        Assert.False(GameDay.IsWeekday("Friday", On(5, 5, trip: true)));
        Assert.False(GameDay.IsWeekday("Weekend", On(4, 5)));
    }

    [Fact]
    public void The_season_its_days_and_the_special_ones()
    {
        Assert.True(GameDay.IsSeason("Spring,Winter", On(0, 1, season: 4)));
        Assert.False(GameDay.IsSeason("Spring,Winter", On(0, 1, season: 2)));
        Assert.False(GameDay.IsSeason("Spring", On(0, 1, season: 0)));   // the game not read yet

        Assert.True(GameDay.IsSeasonDay("5", "8", On(0, 1, seasonDay: 5)));
        Assert.True(GameDay.IsSeasonDay("8", "5", On(0, 1, seasonDay: 8)));   // written the other way round
        Assert.False(GameDay.IsSeasonDay("5", "8", On(0, 1, seasonDay: 9)));
        Assert.True(GameDay.IsSeasonDay("5", "", On(0, 1, seasonDay: 5)));
        Assert.False(GameDay.IsSeasonDay("5", "", On(0, 1, seasonDay: 6)));
        Assert.False(GameDay.IsSeasonDay("x", "", On(0, 1, seasonDay: 1)));

        Assert.True(GameDay.IsSpecial("halloween", On(0, 1, season: 3, seasonDay: 17)));
        Assert.False(GameDay.IsSpecial("halloween", On(0, 1, season: 2, seasonDay: 17)));
        Assert.True(GameDay.IsSpecial("any", On(0, 1, season: 3, seasonDay: 17)));
        Assert.False(GameDay.IsSpecial("any", On(0, 1, season: 3, seasonDay: 18)));
        Assert.Equal(10, Enumerable.Range(0, 80).Count(i => GameDay.IsSpecial("", On(i, 1, season: 1 + i / 20, seasonDay: 1 + i % 20))));
    }

    [Fact]
    public void Days_are_counted_by_the_nights_slept()
    {
        Assert.True(GameDay.IsDaysSince(4, GameDay.AtLeast, "3", On(7, 1)));
        Assert.True(GameDay.IsDaysSince(4, GameDay.Exactly, "3", On(7, 1)));
        Assert.False(GameDay.IsDaysSince(4, GameDay.Exactly, "3", On(8, 1)));
        Assert.True(GameDay.IsDaysSince(4, GameDay.AtMost, "0", On(4, 1)));
        // What never happened was no number of days ago, "at most" included.
        Assert.False(GameDay.IsDaysSince(null, GameDay.AtMost, "99", On(4, 1)));
        Assert.False(GameDay.IsDaysSince(4, GameDay.AtLeast, "soon", On(7, 1)));

        // Every 3 days from day 2, the game's first being day 1: 2, 5, 8...
        var held = Enumerable.Range(0, 9).Where(passed => GameDay.IsOneOfEvery("3", "2", On(passed, 1))).Select(passed => passed + 1);
        Assert.Equal(new[] { 2, 5, 8 }, held);
        Assert.False(GameDay.IsOneOfEvery("0", "1", On(0, 1)));
    }

    [Fact]
    public void A_save_remembers_how_often_and_the_last_day()
    {
        var log = new DayLog();
        log.Note("pack:hello", 2);
        log.Note("pack:hello", 5);
        log = DayLog.Parse(log.Text());
        Assert.Equal((2, 5), (log.TimesOf("pack:hello"), log.LastDay("pack:hello")));
        Assert.True(log.Played("pack:hello", DayLog.Ever, "", "", 9));
        Assert.True(log.Played("pack:hello", DayLog.TodayOnly, "", "", 5));
        Assert.False(log.Played("pack:hello", DayLog.TodayOnly, "", "", 6));
        Assert.True(log.Played("pack:hello", DayLog.Times, GameDay.Exactly, "2", 9));
        Assert.False(log.Played("pack:hello", DayLog.Times, GameDay.AtLeast, "3", 9));
        // Never played: not ever, and "at most 0 times" is so.
        Assert.False(log.Played("pack:bye", DayLog.Ever, "", "", 9));
        Assert.True(log.Played("pack:bye", DayLog.Times, GameDay.AtMost, "0", 9));
        // A file that a crash cut, or a save from before it was kept.
        Assert.Equal(0, DayLog.Parse("{\"pack:hello\":[2,").TimesOf("pack:hello"));
        Assert.Equal(0, DayLog.Parse("").TimesOf("pack:hello"));
    }

    // ── The editor ───────────────────────────────────────────────────────

    private static NodeConditionDef Asks(string type, params (string Key, string Value)[] p)
    {
        var c = new NodeConditionDef { Type = type };
        foreach (var (k, v) in p) c.Params[k] = v;
        return c;
    }

    private static string[] Codes(params NodeConditionDef[] conditions)
    {
        var pack = PackRepository.CreateEmpty("days.pack");
        pack.Variables.Add(new PackVariableDef { Name = "gift", Type = PackVariableType.Bool, DefaultValue = "false" });
        var d = new DialogueDef { Key = "hello", DisplayName = "hello" };
        d.Nodes.Add(new DialogueNodeDef { Id = 1, Text = "Hi." });
        d.RootNodeIds.Add(1);
        pack.Dialogues.Add(d);
        var rule = new UpdateRuleDef { Key = "r", Actions = { InGameSuitePacks.Act(NodeActionTypes.SetVariable, ("name", "gift"), ("value", "true")) } };
        rule.Conditions.AddRange(conditions);
        pack.IntegrationRules.Add(rule);
        var said = new[] { "condition.noDayTicked", "condition.noSeasonTicked", "condition.noConversation", "condition.unknownConversation",
                           "condition.dayNotNumber", "condition.undeclaredVariable", "condition.paramNameMissing", "condition.unknownType" };
        return PackValidator.Validate(pack, Path.GetTempPath()).Where(i => said.Contains(i.Code)).Select(i => i.Code).OrderBy(c => c).ToArray();
    }

    [Fact]
    public void Validate_says_when_one_is_never_met()
    {
        string game = VanillaDialogueCatalog.All.First().Id;
        // The control: one of each way of looking, complete.
        Assert.Empty(Codes(
            Asks(NodeConditionTypes.Day, ("days", "Monday")), Asks(NodeConditionTypes.Day, ("look", "season"), ("seasons", "Spring")),
            Asks(NodeConditionTypes.Day, ("look", "seasonDay"), ("from", "3"), ("to", "$gift")), Asks(NodeConditionTypes.Day, ("look", "special")),
            Asks(NodeConditionTypes.Day, ("look", "sinceStart"), ("count", "4")), Asks(NodeConditionTypes.Day, ("look", "every")),
            Asks(NodeConditionTypes.Day, ("look", "sinceConversation"), ("dialogue", "hello")), Asks(NodeConditionTypes.Day, ("look", "sinceVariable"), ("variable", "gift")),
            Asks(NodeConditionTypes.ConversationPlayed, ("dialogue", "hello")), Asks(NodeConditionTypes.ConversationPlayed, ("source", "vanilla"), ("conversation", game))));

        Assert.Equal(new[] { "condition.noDayTicked" }, Codes(Asks(NodeConditionTypes.Day)));
        Assert.Equal(new[] { "condition.noSeasonTicked" }, Codes(Asks(NodeConditionTypes.Day, ("look", "season"))));
        Assert.Equal(new[] { "condition.dayNotNumber" }, Codes(Asks(NodeConditionTypes.Day, ("look", "every"), ("every", "two"))));
        Assert.Equal(new[] { "condition.undeclaredVariable" }, Codes(Asks(NodeConditionTypes.Day, ("look", "sinceVariable"), ("variable", "gifts"))));
        Assert.Equal(new[] { "condition.noConversation" }, Codes(Asks(NodeConditionTypes.ConversationPlayed)));
        Assert.Equal(new[] { "condition.unknownConversation" }, Codes(Asks(NodeConditionTypes.ConversationPlayed, ("dialogue", "hallo"))));
        // The pack's own name is not one of the game's.
        Assert.Equal(new[] { "condition.unknownConversation" }, Codes(Asks(NodeConditionTypes.ConversationPlayed, ("source", "vanilla"), ("conversation", "hello"))));
    }

    private static string[] Drawn(NodeConditionViewModel row) => row.ParamRows.Where(r => r.IsShown).Select(r => r.Key).ToArray();

    [Fact]
    public void Only_the_fields_of_what_it_looks_at_are_drawn()
    {
        var def = Asks(NodeConditionTypes.Day);
        var row = new NodeConditionViewModel(def, null);
        Assert.Equal(new[] { "look", "days" }, Drawn(row));
        row.ParamRows.First(r => r.Key == "look").Value = GameDay.SinceConversation;
        Assert.Equal(new[] { "look", "source", "dialogue", "amount", "count" }, Drawn(row));
        row.ParamRows.First(r => r.Key == "source").Value = "vanilla";
        Assert.Equal(new[] { "look", "source", "conversation", "amount", "count" }, Drawn(row));
        // Neither conversation field is left standing once its choice is not there.
        row.ParamRows.First(r => r.Key == "look").Value = GameDay.SinceVariable;
        Assert.Equal(new[] { "look", "variable", "amount", "count" }, Drawn(row));
    }

    [Fact]
    public void Ticks_are_written_in_the_weeks_order_whichever_was_ticked_first()
    {
        var def = Asks(NodeConditionTypes.Day);
        var days = new NodeConditionViewModel(def, null).ParamRows.First(r => r.Key == "days");
        Assert.Equal(new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Weekend" }, days.Ticks.Select(t => t.Text));
        days.Ticks[4].IsOn = true;
        days.Ticks[0].IsOn = true;
        Assert.Equal("Monday,Friday", def.Params["days"]);
        Assert.Equal(new[] { true, false, false, false, true, false }, days.Ticks.Select(t => t.IsOn));
        days.Ticks[4].IsOn = false;
        Assert.Equal("Monday", def.Params["days"]);
        days.Ticks[0].IsOn = false;
        Assert.False(def.Params.ContainsKey("days"));
    }

    [Fact]
    public void A_rename_follows_the_variable_and_the_conversation_in_one()
    {
        var pack = PackRepository.CreateEmpty("days.pack");
        // "source" here is whose conversation it is, and says nothing about the variable beside it.
        var since = Asks(NodeConditionTypes.Day, ("look", "sinceVariable"), ("variable", "gift"), ("source", "vanilla"));
        var played = Asks(NodeConditionTypes.ConversationPlayed, ("dialogue", "hello"));
        var play = InGameSuitePacks.Act(NodeActionTypes.PlayDialogue, ("source", "vanilla"), ("conversation", "x"), ("afterName", "gift"), ("afterValue", "true"));
        // The control: a comparison with the game's variable of that name is another variable.
        var games = Asks(NodeConditionTypes.VariableCompare, ("source", "vanilla"), ("name", "gift"));
        pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Conditions = { since, played, games }, Actions = { play } });
        Assert.Equal(2, VariableRenamer.RenameReferences(pack, "gift", "present"));
        Assert.Equal(("present", "present", "gift"), (since.Params["variable"], play.Params["afterName"], games.Params["name"]));
        Assert.Equal(1, ReferenceRenamer.Rename(pack, RefKind.Dialogue, "hello", "greeting"));
        Assert.Equal("greeting", played.Params["dialogue"]);
    }
}
