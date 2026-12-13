using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Services;

namespace SMSModForge.Validation;

/// <summary>
/// Checks that need to know every value a pack's variable can hold
/// (<see cref="VariableValues"/>), found testing a pack in the game
/// (2026-11-01). Both catch a value renamed in one place and not the other,
/// which the game takes without a word and shows as something simply missing.
/// The Play dialogue check sits with them: a name nothing answers to, missing
/// in the same silent way.
/// </summary>
internal static class VariableChecks
{
    public static void Check(ModPack pack, List<ValidationIssue> issues)
    {
        // One walk of the pack's actions and one of its conditions, shared by
        // the checks below: each walked the whole pack by reflection, four
        // walks where two do (1.9.0). The pack does not change while it is
        // checked, so each check meets the same ones in the same order.
        var actions = PackWalk.ActionsAt(pack).ToList();
        var conditions = PackWalk.ConditionsAt(pack).ToList();
        var values = VariableValues.Of(pack, actions.Select(h => h.Action));
        Comparisons(pack, values, issues, conditions);
        OutfitBindings(pack, values, issues);
        PlayDialogues(pack, issues, actions);
        Days(pack, issues, conditions);
        Travels(pack, issues, actions);
        Changes(pack, issues, actions);
        Numbers(issues, actions);
    }

    /// <summary>The actions whose every number is looked at: the ones that came with 2.0.0, so a pack from before opens as it
    /// did.</summary>
    private static readonly HashSet<string> NumbersChecked = new(StringComparer.Ordinal) { NodeActionTypes.Music, NodeActionTypes.CameraControls, NodeActionTypes.Animate };

    /// <summary>Numbers kept as text, so that empty can mean "leave it".</summary>
    private static readonly HashSet<string> NumbersAsText = new(StringComparer.Ordinal)
        { Shared.MusicDo.FadeParam, Shared.ObjectMoves.PlaceXParam, Shared.ObjectMoves.PlaceYParam, Shared.ObjectMoves.ScaleParam };

    /// <summary>A number that is none, in a field the choice made uses: the game goes by the field's own default, which is not
    /// what was meant.</summary>
    private static void Numbers(List<ValidationIssue> issues, List<(NodeActionDef Action, PackWalk.Spot At)> actions)
    {
        foreach (var (a, at) in actions)
        {
            if (a.Params == null || !NumbersChecked.Contains(a.Type)) continue;
            var schemas = ActionSchemas.For(a.Type).ToList();
            foreach (var s in schemas)
            {
                bool number = s.Type is ParamType.Float or ParamType.Int or ParamType.Percent or ParamType.Share || NumbersAsText.Contains(s.Key);
                if (!number || !Used(s) || !a.Params.TryGetValue(s.Key, out var value) || NotANumber(value) == null) continue;
                issues.Add(new(Severity.Warning, at.Path, Loc.F("validation.action.notANumber", "field", s.Label, "value", value), "action.notANumber"));
            }

            bool Used(ParamSchema s)
            {
                return s.IsShown(key => Get(a.Params, key, schemas.FirstOrDefault(g => g.Key == key)?.DefaultValue ?? ""),
                                 key => schemas.FirstOrDefault(g => g.Key == key) is not { } gate || Used(gate));
            }
        }
    }

    /// <summary>A sum on a variable that holds no number, or text added to one that holds no text (2.0.0): the game
    /// leaves the variable alone, and says so only in its log.</summary>
    private static void Changes(ModPack pack, List<ValidationIssue> issues,
                                List<(NodeActionDef Action, PackWalk.Spot At)> actions)
    {
        var kinds = new Dictionary<string, PackVariableType>(StringComparer.Ordinal);
        foreach (var v in pack.Variables)
            if (!string.IsNullOrEmpty(v.Name)) kinds.TryAdd(v.Name, v.Type);
        foreach (var (a, at) in actions)
        {
            if (a.Params == null || (a.Type != NodeActionTypes.IncrementVariable && a.Type != NodeActionTypes.ChangeVariable)) continue;
            if (a.Type == NodeActionTypes.ChangeVariable) ChangeSettings(a, at.Path, issues);
            if (IsGameVariable(a.Params, "source") || !kinds.TryGetValue(Get(a.Params, "name", ""), out var kind)) continue;
            bool text = a.Type == NodeActionTypes.ChangeVariable
                        && Get(a.Params, Shared.VarChange.OperationParam, "") == Shared.VarChange.AddText;
            bool number = kind is PackVariableType.Int or PackVariableType.Float;
            if (text ? kind == PackVariableType.String : number) continue;
            issues.Add(new(Severity.Warning, at.Path,
                Loc.F(text ? "validation.action.changeNeedsText" : "validation.action.changeNeedsNumber", "name", a.Params["name"]),
                text ? "action.changeNeedsText" : "action.changeNeedsNumber"));
        }
    }

    /// <summary>A value that is neither empty, a number, nor one only the game can work out; else null.</summary>
    internal static string? NotANumber(string? value)
        => string.IsNullOrWhiteSpace(value) || VariableValues.IsBuilt(value) || Shared.VarChange.Read(value, out _) ? null : value;

    /// <summary>The Variable action's multiply, random number, keep within and add text (2.0.0): a change that has
    /// nothing to change by, or not a number, does nothing in the game.</summary>
    private static void ChangeSettings(NodeActionDef a, string at, List<ValidationIssue> issues)
    {
        string how = a.Params.TryGetValue(Shared.VarChange.OperationParam, out var o) ? o : "";
        a.Params.TryGetValue(Shared.VarChange.ValueParam, out var value);
        a.Params.TryGetValue(Shared.VarChange.ToParam, out var to);
        if (System.Array.IndexOf(Shared.VarChange.Operations, how) < 0)
        {
            issues.Add(new(Severity.Error, at,
                Loc.F("validation.action.unknownOperation", "operation", how, "options", string.Join(", ", Shared.VarChange.Operations)),
                "action.unknownOperation"));
            return;
        }
        bool range = Shared.VarChange.TakesRange(how);
        bool none = string.IsNullOrEmpty(value) && (!range || string.IsNullOrEmpty(to));
        bool half = how == Shared.VarChange.RandomNumber && (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(to));
        if (none || half)
            issues.Add(new(Severity.Warning, at, Loc.T("validation.action.changeValueMissing"), "action.changeValueMissing"));
        else if (how != Shared.VarChange.AddText && (NotANumber(value) ?? (range ? NotANumber(to) : null)) is { } odd)
            issues.Add(new(Severity.Warning, at, Loc.F("validation.action.changeNotNumber", "value", odd), "action.changeNotNumber"));
    }

    /// <summary>A Travel action naming no place: it goes nowhere, and the game
    /// says so only in its log. A place it names that does not exist is
    /// Validate's level check's, as for every level setting.</summary>
    private static void Travels(ModPack pack, List<ValidationIssue> issues,
                                List<(NodeActionDef Action, PackWalk.Spot At)> actions)
    {
        foreach (var (a, at) in actions)
            if (a.Type == NodeActionTypes.Travel && Get(a.Params ?? new(), "target", "").Trim().Length == 0)
                issues.Add(new(Severity.Warning, at.Path, Loc.T("validation.action.travel.none"), "action.travelNone"));
    }

    /// <summary>
    /// The Day condition and "A conversation was played" (2.0.0): one that asks about nothing - no day ticked, no
    /// conversation, a number that is none - is never met, and looks like a day that never comes.
    /// </summary>
    private static void Days(ModPack pack, List<ValidationIssue> issues, List<(NodeConditionDef Condition, PackWalk.Spot At)> conditions)
    {
        var dialogues = new HashSet<string>(pack.Dialogues.Where(d => !d.IsVanillaBased).Select(d => d.Key), StringComparer.OrdinalIgnoreCase);
        var variables = new HashSet<string>(pack.Variables.Select(v => v.Name ?? ""), StringComparer.Ordinal);
        foreach (var (c, at) in conditions)
        {
            bool played = c.Type == NodeConditionTypes.ConversationPlayed;
            if (c.Params == null || (!played && c.Type != NodeConditionTypes.Day)) continue;
            string look = played ? "" : Get(c.Params, Shared.GameDay.LookParam, Shared.GameDay.Weekday);
            void Say(string text, string code) => issues.Add(new(Severity.Warning, at.Path, text, code));
            void Number(string key, string otherwise)
            {
                string value = Get(c.Params, key, otherwise);
                if (NotANumber(value) != null) Say(Loc.F("validation.condition.dayNotNumber", "value", value), "condition.dayNotNumber");
            }

            if (played || look == Shared.GameDay.SinceConversation)
            {
                string name = NamedConversation(c.Params, dialogues, out bool unknown);
                if (name.Length == 0) Say(Loc.T("validation.condition.noConversation"), "condition.noConversation");
                else if (unknown) Say(Loc.F("validation.condition.unknownConversation", "name", name), "condition.unknownConversation");
                if (!played || Get(c.Params, Shared.DayLog.PlayedParam, Shared.DayLog.Ever) == Shared.DayLog.Times) Number(Shared.GameDay.CountParam, "1");
                continue;
            }
            switch (look)
            {
                case Shared.GameDay.Weekday when Shared.GameDay.Ticked(Get(c.Params, Shared.GameDay.DaysParam, "")).Count == 0:
                    Say(Loc.T("validation.condition.noDayTicked"), "condition.noDayTicked");
                    break;
                case Shared.GameDay.Season when Shared.GameDay.Ticked(Get(c.Params, Shared.GameDay.SeasonsParam, "")).Count == 0:
                    Say(Loc.T("validation.condition.noSeasonTicked"), "condition.noSeasonTicked");
                    break;
                case Shared.GameDay.SeasonDay:
                    Number(Shared.GameDay.FromParam, "1");
                    Number(Shared.GameDay.ToParam, "");
                    break;
                case Shared.GameDay.SinceVariable:
                    string variable = Get(c.Params, Shared.GameDay.NameParam, "").Trim();
                    if (variable.Length == 0) Say(Loc.T("validation.param.nameMissing"), "condition.paramNameMissing");
                    else if (!VariableValues.IsBuilt(variable) && !variables.Contains(variable))
                        Say(Loc.F("validation.condition.undeclaredVariable", "name", variable), "condition.undeclaredVariable");
                    Number(Shared.GameDay.CountParam, "1");
                    break;
                case Shared.GameDay.SinceStart:
                    Number(Shared.GameDay.CountParam, "1");
                    break;
                case Shared.GameDay.Every:
                    Number(Shared.GameDay.EveryParam, "2");
                    Number(Shared.GameDay.StartParam, "1");
                    break;
            }
        }
    }

    private static HashSet<string>? _gameConversations;

    /// <summary>The conversation named by <c>source</c> and its field, as Play dialogue names one, and whether nothing
    /// answers to it.</summary>
    private static string NamedConversation(Dictionary<string, string> p, HashSet<string> dialogues, out bool unknown)
    {
        bool game = IsGameVariable(p, Shared.DayLog.SourceParam);
        string name = Get(p, game ? Shared.DayLog.ConversationParam : Shared.DayLog.DialogueParam, "").Trim();
        unknown = false;
        if (name.Length == 0 || VariableValues.IsBuilt(name)) return name;
        if (game) _gameConversations ??= new HashSet<string>(VanillaDialogueCatalog.All.Select(e => e.Id), StringComparer.OrdinalIgnoreCase);
        unknown = !(game ? _gameConversations! : dialogues).Contains(name);
        return name;
    }

    /// <summary>
    /// A Play dialogue action naming nothing, or something that is none of the
    /// pack's dialogues or the game's conversations: nothing plays, and the
    /// game says so only in its log. A name built from a variable is read in
    /// the game, so it is left alone.
    /// </summary>
    private static void PlayDialogues(ModPack pack, List<ValidationIssue> issues,
                                      List<(NodeActionDef Action, PackWalk.Spot At)> actions)
    {
        var dialogues = new HashSet<string>(pack.Dialogues.Where(d => !d.IsVanillaBased).Select(d => d.Key),
                                            StringComparer.OrdinalIgnoreCase);
        HashSet<string>? conversations = null;
        foreach (var (a, at) in actions)
        {
            if (a.Type != NodeActionTypes.PlayDialogue || a.Params == null) continue;
            bool game = string.Equals(Get(a.Params, "source", "pack"), "vanilla", StringComparison.OrdinalIgnoreCase);
            string name = Get(a.Params, game ? "conversation" : "dialogue", "").Trim();
            if (VariableValues.IsBuilt(name)) continue;
            if (name.Length == 0)
            {
                issues.Add(new(Severity.Warning, at.Path, Loc.T("validation.action.playDialogue.none"), "action.playDialogueNone"));
                continue;
            }
            if (game)
            {
                conversations ??= new HashSet<string>(VanillaDialogueCatalog.All.Select(e => e.Id), StringComparer.OrdinalIgnoreCase);
                if (!conversations.Contains(name))
                    issues.Add(new(Severity.Warning, at.Path, Loc.F("validation.action.playDialogue.unknownConversation", "name", name),
                                   "action.playDialogueUnknownConversation"));
            }
            else if (!dialogues.Contains(name))
                issues.Add(new(Severity.Warning, at.Path, Loc.F("validation.action.playDialogue.unknownDialogue", "name", name),
                               "action.playDialogueUnknownDialogue"));
        }
    }

    /// <summary>
    /// A comparison with a value the pack never gives the variable: it can be
    /// true only if another mod sets it. In the pack where this was found a
    /// character's placements compared her outfit variable to <c>Default</c>
    /// and <c>Swim</c> while every action set it to <c>AnisBase</c>,
    /// <c>AnisSwim</c>... - the moment one ran, she was drawn in no room.
    /// </summary>
    private static void Comparisons(ModPack pack, VariableValues values, List<ValidationIssue> issues,
                                    List<(NodeConditionDef Condition, PackWalk.Spot At)> conditions)
    {
        var said = new HashSet<(string, string, string)>();
        foreach (var (c, at) in conditions)
        {
            var p = c.Params;
            if (p == null || IsGameVariable(p, "source") || IsGameVariable(p, "valueSource")) continue;
            bool list = c.Type == NodeConditionTypes.ListContains;
            bool equals = c.Type == NodeConditionTypes.VariableEquals
                          || (c.Type == NodeConditionTypes.VariableCompare && Get(p, "comparison", "equals") == "equals");
            if (!list && !equals) continue;

            string name = Get(p, list ? "list" : "name", "");
            string value = Get(p, "value", "");
            if (!values.Declared(name) || VariableValues.IsBuilt(name) || VariableValues.IsBuilt(value)) continue;
            value = VariableValues.Literal(value);
            if (values.CanBe(name, value) || !said.Add((at.Path, name, value))) continue;

            var can = values.ValuesOf(name);
            string message = list
                ? can.Count == 0
                    ? Loc.F("validation.list.neverFilled", "name", name, "value", value)
                    : Loc.F("validation.list.neverHolds", "name", name, "value", value, "values", Quoted(can))
                : Loc.F("validation.variable.neverSetTo", "name", name, "value", value, "values", Quoted(can));
            issues.Add(new(Severity.Warning, at.Path, message, list ? "list.neverHolds" : "variable.neverSetTo"));
        }
    }

    /// <summary>
    /// A line whose outfit follows a variable (<c>$Name</c>) that can hold a
    /// value naming none of the speaker's outfits: on that line the bust does
    /// not appear while it does. Empty is fine - the speaker keeps what she
    /// wears. In the pack where this was found the variable's default was
    /// <c>Default</c> against outfits <c>AnisBase</c>, <c>AnisSwim</c>: no bust
    /// on any of those lines until something set the variable.
    /// </summary>
    /// <para/>
    /// Once per dialogue and variable, at its first such line: one variable
    /// wrong is one fix, and that pack's 183 lines each saying so buried it.
    private static void OutfitBindings(ModPack pack, VariableValues values, List<ValidationIssue> issues)
    {
        foreach (var d in pack.Dialogues)
        {
            var said = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in d.Nodes)
            {
                string outfit = (n.Outfit ?? "").Trim();
                if (!outfit.StartsWith("$", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(n.Actor)) continue;
                string name = outfit.Substring(1);
                string key = name + "\n" + n.Actor.Trim();
                if (!values.Declared(name) || values.IsOpen(name) || said.Contains(key)) continue;
                var wears = OutfitsOf(pack, n.Actor);
                if (wears.Count == 0) continue;
                var not = values.ValuesOf(name).Where(v => v.Trim().Length > 0 && !wears.Contains(v.Trim())).ToList();
                if (not.Count == 0) continue;
                said.Add(key);
                issues.Add(new(Severity.Warning, $"dialogues[{d.Key}].nodes[id={n.Id}].outfit",
                    Loc.F("validation.node.outfitVariableNotOutfit", "variable", name, "values", Quoted(not),
                          "actor", NameOf(pack, n.Actor)),
                    "node.outfitVariableNotOutfit"));
            }
        }
    }

    /// <summary>The bust names a speaker can wear, as the plugin finds them:
    /// the pack's character of that key, else the game's.</summary>
    private static HashSet<string> OutfitsOf(ModPack pack, string actor)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var own = pack.Characters.FirstOrDefault(c => string.Equals(c.Key, actor, StringComparison.OrdinalIgnoreCase));
        if (own != null)
        {
            if (!string.IsNullOrWhiteSpace(own.DefaultOutfit)) names.Add(own.DefaultOutfit.Trim());
            foreach (var o in own.Outfits)
            {
                string bust = string.IsNullOrWhiteSpace(o.GameObjectName) ? o.Key : o.GameObjectName;
                if (!string.IsNullOrWhiteSpace(bust)) names.Add(bust.Trim());
            }
            return names;
        }
        foreach (var bust in Shared.VanillaCastData.Busts)
            if (string.Equals(Shared.VanillaCastData.KeyFor(Shared.VanillaCastData.SpokenName(bust.Character)), actor.Trim(),
                              StringComparison.OrdinalIgnoreCase))
                names.Add(bust.GoName);
        return names;
    }

    private static string NameOf(ModPack pack, string actor)
    {
        var own = pack.Characters.FirstOrDefault(c => string.Equals(c.Key, actor, StringComparison.OrdinalIgnoreCase));
        return own != null && !string.IsNullOrWhiteSpace(own.DisplayName) ? own.DisplayName : actor;
    }

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(v => "'" + v + "'"));

    private static bool IsGameVariable(Dictionary<string, string> p, string key)
        => p.TryGetValue(key, out var v) && string.Equals(v, "vanilla", StringComparison.OrdinalIgnoreCase);

    private static string Get(Dictionary<string, string> p, string key, string fallback)
        => p.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v) ? v : fallback;
}
