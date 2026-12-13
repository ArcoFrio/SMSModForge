using System.Collections.Generic;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// A set of actions with a name (2.0.0): made once on the Integration tab and run from any action list with
/// <see cref="NodeActionTypes.RunActionSet"/>, so the same five actions on ten lines are kept in one place.
/// </summary>
public sealed class ActionSetDef
{
    [JsonProperty("key", Order = 1)]
    public string Key { get; set; } = "set1";

    [JsonProperty("displayName", Order = 2)]
    public string DisplayName { get; set; } = "";

    /// <summary>What it is for, in the author's words. The game never shows it.</summary>
    [JsonProperty("description", Order = 3, NullValueHandling = NullValueHandling.Ignore)]
    public string? Description { get; set; }

    [JsonProperty("actions", Order = 4)]
    public List<NodeActionDef> Actions { get; set; } = new();
}
