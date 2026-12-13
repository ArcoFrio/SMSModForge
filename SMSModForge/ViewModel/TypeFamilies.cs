using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Model;

namespace SMSModForge.ViewModel;

/// <summary>
/// Types that are one entry in a Type list, with a second list in the row for which of them it is (2.0.0, Arco): "Lists"
/// for adding to, taking out of and emptying a list, and among the conditions "List Conditions", "Quest Conditions" and
/// "RNG Roll". A pack keeps the types it always stored: a family is only how the editor offers them, so nothing converts.
/// The Variable action and condition were the first of these and keep rows of their own.
/// </summary>
public static class TypeFamilies
{
    public sealed class Family
    {
        public Family(string id, string label, params string[] members) { Id = id; Label = label; Members = members; }

        /// <summary>The entry the Type list holds for all of them, shown through <c>choice.actionType</c> or <c>choice.conditionType</c>.</summary>
        public string Id { get; }
        /// <summary>The key of the words beside the row's second list.</summary>
        public string Label { get; }
        public IReadOnlyList<string> Members { get; }
    }

    // English on purpose: entries the Type lists hold, never stored; the lists show them through choice.actionType / conditionType.
    public const string Lists = "Lists";
    public const string ListConditions = "ListConditions";
    public const string QuestConditions = "QuestConditions";
    public const string Chance = "Chance";

    /// <summary>What the row's second list calls each member: <c>choice.typeMember.…</c>.</summary>
    public const string MemberField = "typeMember";

    public static readonly IReadOnlyList<Family> Actions = new[]
    {
        new Family(Lists, "action.operation", NodeActionTypes.AddToList, NodeActionTypes.RemoveFromList, NodeActionTypes.ClearList),
    };

    public static readonly IReadOnlyList<Family> Conditions = new[]
    {
        new Family(ListConditions, "condition.family.check", NodeConditionTypes.ListContains, NodeConditionTypes.ListCount),
        new Family(QuestConditions, "condition.family.check", NodeConditionTypes.QuestState, NodeConditionTypes.QuestCounter),
        new Family(Chance, "condition.family.rolled", NodeConditionTypes.DailyChance, NodeConditionTypes.Random),
    };

    /// <summary>The family a stored type belongs to, if any.</summary>
    public static Family? Of(IReadOnlyList<Family> families, string? type)
        => families.FirstOrDefault(f => f.Members.Contains(type ?? "", StringComparer.Ordinal));

    /// <summary>The family a Type list entry stands for, if it is one.</summary>
    public static Family? Named(IReadOnlyList<Family> families, string? id)
        => families.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal));

    /// <summary>What an action of this stored type is called where a person reads it: its Type list entry's name, and
    /// which of the family it is (the problems list's "on start: Lists (Add a value)").</summary>
    public static string ActionName(string? stored)
    {
        string type = stored ?? "";
        string entry = type == NodeActionTypes.ActivateScene ? NodeActionTypes.SetGameObjectActive
                     : type is NodeActionTypes.SetVariable or NodeActionTypes.IncrementVariable or NodeActionTypes.ChangeVariable
                         or NodeActionTypes.PickRandomFromList or NodeActionTypes.CountList ? NodeActionViewModel.VariableFamilyType
                     : Of(Actions, type)?.Id ?? type;
        return Named(OptionGroups.ActionTypeField, entry, Of(Actions, type) != null ? type : null);
    }

    /// <summary>What a condition of this stored type is called where a person reads it.</summary>
    public static string ConditionName(string? stored)
    {
        string type = stored ?? "";
        string entry = NodeConditionViewModel.IsVariableType(type) ? NodeConditionViewModel.VariableFamilyType
                     : Of(Conditions, type)?.Id ?? type;
        return Named(OptionGroups.ConditionTypeField, entry, Of(Conditions, type) != null ? type : null);
    }

    private static string Named(string field, string entry, string? member)
    {
        string name = ParamSchema.ChoiceText(field, entry);
        return member == null ? name : name + " (" + ParamSchema.ChoiceText(MemberField, member) + ")";
    }

    /// <summary>A Type list with each family's members made its one entry, where the first of them was.</summary>
    public static IEnumerable<string> Fold(this IEnumerable<string> types, IReadOnlyList<Family> families)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            string entry = Of(families, type)?.Id ?? type;
            if (seen.Add(entry)) yield return entry;
        }
    }
}
