using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// One condition gating something (a dialogue's start, a node's eligibility,
/// a choice's visibility). Same Type/Params discriminator-on-string pattern
/// as <see cref="NodeActionDef"/> for the same reasons — pack authors can
/// extend the condition vocabulary without inventing per-type wire shapes,
/// and the plugin's runtime evaluator dispatches via a single switch.
/// </summary>
public sealed class NodeConditionDef
{
    [JsonProperty("type", Order = 1)]
    public string Type { get; set; } = "";

    [JsonProperty("params", Order = 2)]
    public Dictionary<string, string> Params { get; set; } = new();

    /// <summary>
    /// When true, the condition's result is inverted before being combined
    /// with the surrounding list. Lets a single typed condition serve both
    /// directions ("is set" / "is not set"). Maps roughly to GC2's
    /// <c>Condition.m_Sign</c>.
    /// </summary>
    [JsonProperty("negate", Order = 3, DefaultValueHandling = DefaultValueHandling.IgnoreAndPopulate)]
    public bool Negate { get; set; } = false;

    /// <summary>
    /// Child conditions, present only when <see cref="Type"/> is a group
    /// (<see cref="NodeConditionTypes.GroupAll"/> / <see cref="NodeConditionTypes.GroupAny"/>).
    /// A group evaluates its children with AND (<c>All</c>) or OR (<c>Any</c>);
    /// combined with <see cref="Negate"/> this gives full parenthesised
    /// boolean logic. Null/absent for leaf conditions, which use
    /// <see cref="Params"/> instead.
    /// </summary>
    [JsonProperty("conditions", Order = 4)]
    public List<NodeConditionDef>? Conditions { get; set; }

    /// <summary>Leaf conditions serialize <c>params</c>; groups omit it (and vice-versa).</summary>
    public bool ShouldSerializeParams() => Params != null && Params.Count > 0;
    public bool ShouldSerializeConditions() => Conditions != null && Conditions.Count > 0;
}

/// <summary>
/// Stable identifiers for condition types. Each is documented with the
/// <see cref="NodeConditionDef.Params"/> keys it expects.
/// <para/>
/// Two keys are common to every variable comparison rather than belonging to
/// one type. <c>source</c> = <c>"vanilla"</c> reads the NAME from the game's own
/// global variables instead of the pack's; <c>valueSource</c> = <c>"vanilla"</c>
/// does the same for any <c>${name}</c> written in the VALUE, which the runtime
/// resolves before comparing. Absent, both mean the pack's own store.
/// <para/>
/// The value one is what makes "is this variable equal to that one" expressible
/// across stores — the game's own conditions do it
/// (<c>Mainstory[MLove] &gt; Mainstory[MCorruption]</c>), and a comparison that
/// could only ever hold a literal had no way to say it.
/// </summary>
public static class NodeConditionTypes
{
    /// <summary>Pack variable equals a value. Params: <c>name</c>, <c>value</c>.</summary>
    public const string VariableEquals = "VariableEquals";

    /// <summary>Numeric pack variable is greater than a threshold. Params: <c>name</c>, <c>value</c>.</summary>
    public const string VariableGreaterThan = "VariableGreaterThan";

    /// <summary>Numeric pack variable is less than a threshold. Params: <c>name</c>, <c>value</c>.</summary>
    public const string VariableLessThan = "VariableLessThan";

    /// <summary>
    /// Numeric pack variable is &gt;= a threshold. Params: <c>name</c>,
    /// <c>value</c>. Useful for the inclusive end of a <c>refreshMode</c>
    /// random gate (e.g. a <c>value &lt;= 30</c> check
    /// becomes a <see cref="VariableLessOrEqual"/> at 30).
    /// </summary>
    public const string VariableGreaterOrEqual = "VariableGreaterOrEqual";

    /// <summary>Numeric pack variable is &lt;= a threshold. Params: <c>name</c>, <c>value</c>.</summary>
    public const string VariableLessOrEqual = "VariableLessOrEqual";

    /// <summary>Pack variable has been set at all (any value). Params: <c>name</c>.</summary>
    public const string VariableExists = "VariableExists";

    /// <summary>
    /// One variable check, with the comparison as a field.
    /// <para/>
    /// Replaces ten types that differed only by operator - five for a pack's
    /// variables and five more for the game's, which differed only by which
    /// store they read. The editor already showed them as ONE row with Source
    /// and Comparison pickers, so the split lived nowhere but the model, and it
    /// meant a new operator was a new type, a new schema entry, a new runtime
    /// case and a new line in every list that names them.
    /// <para/>
    /// Params: <c>source</c> (pack | vanilla), <c>name</c>,
    /// <c>comparison</c> (equals | greater than | greater or equal | less than
    /// | less or equal), <c>value</c>.
    /// </summary>
    public const string VariableCompare = "VariableCompare";

    /// <summary>GC2 GlobalNameVariable equals a value. Params: <c>name</c>, <c>value</c>. Reads through GlobalNameVariablesManager.</summary>
    public const string GameVariableEquals = "GameVariableEquals";

    /// <summary>
    /// GC2 numeric global is &gt;= a threshold. Params:
    /// <c>name</c>, <c>value</c> (invariant-culture number).
    /// Covers the host mod-side <c>newtrait-Athletic &gt;= 5</c>
    /// pattern used by the a level-gated random dialogue.
    /// </summary>
    public const string GameVariableNumberGreaterOrEqual = "GameVariableNumberGreaterOrEqual";

    /// <summary>GC2 numeric global is &lt;= a threshold. Params: <c>name</c>, <c>value</c>.</summary>
    public const string GameVariableNumberLessOrEqual = "GameVariableNumberLessOrEqual";

    /// <summary>GC2 numeric global is strictly &gt; a threshold. Params: <c>name</c>, <c>value</c>.</summary>
    public const string GameVariableNumberGreaterThan = "GameVariableNumberGreaterThan";

    /// <summary>GC2 numeric global is strictly &lt; a threshold. Params: <c>name</c>, <c>value</c>.</summary>
    public const string GameVariableNumberLessThan = "GameVariableNumberLessThan";

    /// <summary>A level is currently active in the scene. Params: <c>level</c> (the <c>5_Levels</c> child name).</summary>
    public const string LevelActive = "LevelActive";

    /// <summary>A GameObject at a scene path is active. Params: <c>path</c>.</summary>
    public const string GameObjectActive = "GameObjectActive";

    /// <summary>
    /// Probability gate re-rolled on EVERY evaluation. Params: <c>chance</c> (0..1).
    /// <para/>
    /// <b>Deprecated — kept only so packs authored before
    /// <see cref="DailyChance"/> still load.</b> It is excluded from
    /// <see cref="All"/> (the Type combo) because almost every context that
    /// hosts a condition is polled per-frame (integration rules, dialogue
    /// start conditions, button visibility), where a per-evaluation coin
    /// flip re-rolls ~60×/second and the authored probability becomes
    /// meaningless. Use <see cref="DailyChance"/> for a per-day gate, or a
    /// <c>LevelRandom</c> pack variable + a numeric comparison for a
    /// per-visit gate.
    /// </summary>
    public const string Random = "Random";

    /// <summary>
    /// Probability gate rolled ONCE PER IN-GAME DAY. Param: <c>chance</c>
    /// (a whole percentage, 0..100).
    /// <para/>
    /// Every occurrence is an independent gate — nothing is named or shared
    /// (that's what a variable is for). The result is derived
    /// deterministically from the pack id, the condition's position in the
    /// manifest, and the in-game day counter, so it holds steady no matter
    /// how many times it's evaluated, survives scene reloads and save/reload
    /// within the same day (no save-scumming), and changes at each day
    /// roll-over. The runtime stamps the position-derived id on at load and
    /// logs each gate's outcome — labelled by its owning dialogue / rule —
    /// at the day change.
    /// </summary>
    public const string DailyChance = "DailyChance";

    /// <summary>
    /// A variable's string value begins with a prefix. Params: <c>name</c>,
    /// <c>value</c> (the prefix), optional <c>source</c> (<c>pack</c> default /
    /// <c>vanilla</c>) and <c>ignoreCase</c>.
    /// <para/>
    /// The comparison the Variable family can't express. Compound identifiers
    /// are everywhere — a <c>&lt;Room&gt;&lt;Slot&gt;</c> location means "which
    /// room is she in" is a prefix test. Writing that as a stack of negated
    /// equals works until the moment a new value is added, then silently stops
    /// being correct.
    /// </summary>
    public const string VariableStartsWith = "VariableStartsWith";

    /// <summary>
    /// A List-typed pack variable contains a value. Params: <c>list</c>
    /// (variable name), <c>value</c> (exact, case-sensitive match against an
    /// entry). Combine with Negate for "doesn't contain" — the natural way to
    /// express a no-share / not-yet-used constraint against an occupancy list.
    /// <para/>
    /// Pack-only: GC2's global variables have no list type, so there's no
    /// <c>source</c> toggle here.
    /// </summary>
    public const string ListContains = "ListContains";

    /// <summary>
    /// Compares the number of entries in a List-typed pack variable against a
    /// number. Params: <c>list</c>, <c>comparison</c> (<c>equals</c> /
    /// <c>greater than</c> / <c>greater or equal</c> / <c>less than</c> /
    /// <c>less or equal</c>), <c>value</c>.
    /// <para/>
    /// One type with a comparison dropdown rather than five sibling types, to
    /// keep the Type combo short. <c>equals 0</c> is the "is empty" check, and
    /// negating it gives "has anything in it".
    /// </summary>
    public const string ListCount = "ListCount";

    /// <summary>
    /// Real-time interval gate for integration rules. Params:
    /// <c>seconds</c> (fixed wait), <c>randomize</c> (bool), and
    /// <c>minSeconds</c>/<c>maxSeconds</c> (used instead of <c>seconds</c>
    /// when <c>randomize</c> is on — a fresh interval is rolled each time).
    /// <para/>
    /// Reads as a cooldown: it passes once the interval has elapsed since
    /// the rule <em>last fired</em>, and the runtime restarts it (re-rolling
    /// a randomized interval) only when the rule's actions actually run. So
    /// the gate stays "hot" while the rule's other conditions are still
    /// false, then fires the moment they pass — which is what a roaming /
    /// wandering schedule needs (wait out the interval, but don't move a
    /// character while the player is looking at the room).
    /// <para/>
    /// Starts elapsed, so a rule fires once on load and every interval
    /// after. Timing is real seconds (<c>Time.time</c>), not in-game days,
    /// and the state is in-memory: it resets on scene reload rather than
    /// persisting, so a reload re-randomizes rather than resuming.
    /// <para/>
    /// Offered only in <see cref="ConditionContext.Rule"/> — the other
    /// condition hosts have no "fired" event to restart the interval on.
    /// </summary>
    public const string Timer = "Timer";

    /// <summary>
    /// A keyboard key or mouse button. Params: <c>key</c> (a Unity
    /// <c>KeyCode</c> name — see <see cref="InputKeys"/>) and <c>phase</c>
    /// (<see cref="InputPhases"/>).
    /// <para/>
    /// Two of the four phases are edges, true for one moment rather than for
    /// as long as something holds. That makes them useful where a condition is
    /// re-checked continuously — integration rules, button visibility, dialogue
    /// start conditions — and close to useless on a dialogue NODE's own
    /// conditions, which GC2 checks once when it reaches the node: the odds of
    /// the key going down in that exact moment are not odds a pack should be
    /// built on. Down and Up are states and work anywhere.
    /// </summary>
    public const string InputKey = "InputKey";

    /// <summary>
    /// A quest, or one of its tasks, is in a given state. Params: <c>source</c>
    /// (<c>vanilla</c> for the game's), <c>quest</c>, <c>task</c> (empty means
    /// the quest itself), <c>state</c> (one of
    /// <see cref="Shared.QuestVocabulary.States"/>). Read from the game's own
    /// journal, so it agrees with the quest screen by construction.
    /// </summary>
    public const string QuestState = Shared.QuestVocabulary.StateCondition;

    /// <summary>
    /// A task's counter against a number. Params: <c>source</c>, <c>quest</c>,
    /// <c>task</c>, <c>comparison</c> (the variable comparisons' words),
    /// <c>value</c> (a number, or <c>$variable</c>).
    /// </summary>
    public const string QuestCounter = Shared.QuestVocabulary.CounterCondition;

    /// <summary>Always-true condition (useful for testing).</summary>
    public const string AlwaysTrue = "AlwaysTrue";

    /// <summary>
    /// Current weather check. Params: <c>state</c> — <c>Raining</c>,
    /// <c>Snowing</c>, or <c>BadWeather</c> (either). Reads the vanilla
    /// <c>rainy-day</c> / <c>snowy-day</c> game variables; combine with
    /// <c>negate</c> for "clear weather".
    /// </summary>
    public const string Weather = "Weather";

    /// <summary>
    /// Something about the day being played (2.0.0): the day of the week, the season, a special day, how many days
    /// since something. Params: <c>look</c>, one of <see cref="Shared.GameDay.Looks"/>, and what that one asks for.
    /// </summary>
    public const string Day = Shared.GameDay.Condition;

    /// <summary>
    /// Whether a conversation was played in this save (2.0.0). Params: <c>source</c>, <c>dialogue</c> or
    /// <c>conversation</c> as Play dialogue names them, <c>played</c> (<see cref="Shared.DayLog.PlayedChoices"/>), and for
    /// a number of times <c>amount</c> and <c>count</c>. It has been played once it has ended.
    /// </summary>
    public const string ConversationPlayed = Shared.DayLog.PlayedCondition;

    /// <summary>Which wallpaper the PC has selected (2.0.0). Params as the Select PC wallpaper action's.</summary>
    public const string PcWallpaperIs = Shared.PcWallpaper.Condition;

    /// <summary>Whether another pack is in the player's game and switched on (2.0.0). Params: <c>pack</c>, its id, and
    /// <c>minVersion</c>, the oldest that will do, or none.</summary>
    public const string PackInstalled = Shared.InstalledPack.Condition;

    /// <summary>
    /// Group: all child conditions must pass (AND). Carries a nested
    /// <see cref="NodeConditionDef.Conditions"/> list instead of params.
    /// Not a leaf type — created via the editor's "Add AND group" button,
    /// so it is deliberately excluded from <see cref="All"/> (the Type combo).
    /// </summary>
    public const string GroupAll = "All";

    /// <summary>Group: any child condition passing is enough (OR). See <see cref="GroupAll"/>.</summary>
    public const string GroupAny = "Any";

    /// <summary>True for the two group discriminators.</summary>
    public static bool IsGroup(string type) => type == GroupAll || type == GroupAny;

    /// <summary>Types offered in the editor's Type combo. Deliberately
    /// excludes group discriminators (added via the "Add group" buttons) and
    /// deprecated types like <see cref="Random"/> — see
    /// <see cref="AllRecognized"/> for what the validator accepts.</summary>
    public static readonly string[] All =
    {
        // One entry for what used to be ten. VariableExists stays beside it:
        // "is this set at all" is a different question from "what is it", and
        // it takes no value to compare against.
        VariableCompare, VariableExists,
        LevelActive, GameObjectActive, Day, ConversationPlayed, DailyChance, AlwaysTrue, Weather,
        PcWallpaperIs, PackInstalled,
        VariableStartsWith, ListContains, ListCount, InputKey,
        QuestState, QuestCounter,
    };

    /// <summary>
    /// Types offered where the condition is evaluated exactly ONCE per
    /// occurrence rather than polled every frame — dialogue <em>node</em>
    /// conditions (GC2 runs them when it reaches the node) and level
    /// enter/exit hooks (evaluated on the activation edge). A single roll
    /// is well-defined there, so <see cref="Random"/> is offered too.
    /// </summary>
    public static readonly string[] AllOneShot =
        All.Concat(new[] { Random }).ToArray();

    /// <summary>
    /// Types offered on integration rules. Adds <see cref="Timer"/>, which
    /// needs a "the rule fired" event to restart its interval — something
    /// only a rule has (dialogue start conditions and button visibility are
    /// polled predicates with no fire edge).
    /// </summary>
    public static readonly string[] AllRule =
        All.Concat(new[] { Timer }).ToArray();

    /// <summary>Every type the runtime still understands. The validator
    /// checks against this so a pack using <see cref="Random"/> in a polled
    /// context gets a migration warning rather than a hard "unknown type"
    /// error.</summary>
    public static readonly string[] AllRecognized =
        AllOneShot.Concat(new[] { Timer }).ToArray();
}

/// <summary>
/// How often the host of a condition list evaluates it. Drives which types
/// the editor offers: a per-evaluation coin flip (<see cref="NodeConditionTypes.Random"/>)
/// is only meaningful in <see cref="OneShot"/> contexts.
/// </summary>
public enum ConditionContext
{
    /// <summary>Re-evaluated every frame: dialogue start conditions,
    /// integration rules, navigator / radial button visibility. The
    /// restrictive default — a context that forgets to declare itself gets
    /// the safe list.</summary>
    Polled,

    /// <summary>Evaluated once per occurrence: dialogue node conditions
    /// (GC2 checks them when the node is reached) and level enter/exit
    /// hooks (checked on the activation edge).</summary>
    OneShot,

    /// <summary>
    /// Integration rules. Polled like <see cref="Polled"/>, but a rule also
    /// has a discrete "fired" moment, which is what lets
    /// <see cref="NodeConditionTypes.Timer"/> restart its interval.
    /// </summary>
    Rule,
}
