using System.Collections.Generic;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// One action authored against a dialogue node. Actions run at <em>node</em>
/// granularity (on-start / on-finish) rather than as GC2 Instructions; the
/// plugin subscribes to <c>Dialogue.EventStartNext</c>/<c>EventFinishNext</c>
/// and executes the pack's authored actions there. This sidesteps GC2's
/// polymorphic-list serialisation, which requires reflection on private
/// fields for every concrete <c>Instruction</c> subclass.
/// <para/>
/// The wire format keeps a simple <see cref="Type"/> discriminator + a
/// free-form <see cref="Params"/> dictionary so we can grow the action
/// vocabulary without versioning each entry. Unknown action types are
/// logged and skipped at load time.
/// </summary>
public sealed class NodeActionDef
{
    [JsonProperty("type", Order = 1)]
    public string Type { get; set; } = "";

    [JsonProperty("params", Order = 2)]
    public Dictionary<string, string> Params { get; set; } = new();

    /// <summary>
    /// Weighted branches for the <see cref="NodeActionTypes.DiceRoll"/>
    /// action: one roll picks exactly ONE branch (chances must sum to 100).
    /// Empty/omitted for every other action type.
    /// </summary>
    [JsonProperty("branches", Order = 3)]
    public List<DiceBranchDef> Branches { get; set; } = new();

    public bool ShouldSerializeBranches() => Branches != null && Branches.Count > 0;

    /// <summary>
    /// "Only if" (2.0.0): the action is left out when any of these is not met, asked as its turn in the list comes -
    /// after a Wait above it, that is after the wait. Empty is always, which is what every older pack's actions are.
    /// </summary>
    [JsonProperty("onlyIf", Order = 4)]
    public List<NodeConditionDef> OnlyIf { get; set; } = new();

    public bool ShouldSerializeOnlyIf() => OnlyIf != null && OnlyIf.Count > 0;
}

/// <summary>
/// One weighted branch of a <see cref="NodeActionTypes.DiceRoll"/> action:
/// a percentage chance plus the single action that runs when the roll lands
/// in this branch. Branch actions are full <see cref="NodeActionDef"/>s, so
/// anything authorable as a node action (including a nested dice roll) works.
/// </summary>
public sealed class DiceBranchDef
{
    [JsonProperty("chance", Order = 1)]
    public int Chance { get; set; } = 50;

    [JsonProperty("action", Order = 2)]
    public NodeActionDef Action { get; set; } = new() { Type = NodeActionTypes.SetVariable };
}

/// <summary>
/// Stable identifiers for the action types the editor and plugin both
/// understand. Stored as <see cref="NodeActionDef.Type"/>; matched on the
/// runtime side by a switch on this exact string.
/// </summary>
public static class NodeActionTypes
{
    /// <summary>Set a pack variable. Params: <c>name</c>, <c>value</c>.</summary>
    public const string SetVariable = "SetVariable";

    /// <summary>Add/subtract from a numeric pack variable. Params: <c>name</c>, <c>delta</c>.</summary>
    public const string IncrementVariable = "IncrementVariable";

    /// <summary>
    /// Raise or lower the cast's busts relative to the CG / scene layer —
    /// the generalised replacement for a host sprite-focus marker. When
    /// <c>focused</c> is true the busts' sprite sorting orders are bumped so
    /// they draw over a full-screen scene; false restores the resting orders.
    /// Params: <c>focused</c>.
    /// </summary>
    public const string CharacterFocus = "CharacterFocus";

    /// <summary>
    /// What <see cref="CharacterFocus"/> was called until 1.7.0 (the author
    /// renamed it). Not offered; packs naming it are given the new name on load
    /// (<see cref="PackMigration"/>), and the runtime still answers to it.
    /// </summary>
    public const string SetSpriteFocus = "SetSpriteFocus";   // English on purpose: a value older packs stored.

    /// <summary>
    /// Trigger the vanilla "leave" fade-out on the actor's current bust by
    /// activating the <c>MBase1/Leave</c> child if it exists. Mirrors the
    /// the host mod pattern of staged exits — vanilla components on
    /// <c>Leave</c> drive the fade and the eventual SetActive(false) on
    /// the parent. Falls back to an immediate deactivate when no
    /// <c>Leave</c> child is present (e.g. on a pack-defined bust that
    /// didn't replicate that child). Params: <c>actor</c>.
    /// </summary>
    public const string LeaveBust = "LeaveBust";

    /// <summary>Unified "Set Active" action. Params: <c>kind</c> (Bust / Level
    /// Overlay / Scene / Direct Path), <c>target</c> (GameObject name/path, or a
    /// scene key when kind=Scene), <c>active</c>. Scene routes through the pack's
    /// scene registry and plays its activation sound when turned on. Legacy
    /// <c>path</c> (GO) is still read as a fallback for pre-unify packs.</summary>
    public const string SetGameObjectActive = "SetGameObjectActive";

    /// <summary>
    /// Swap the sprite (and optionally the mask) on whatever the category
    /// addresses. Params: <c>kind</c>, <c>target</c>, <c>overlayLevel</c> —
    /// identical targeting to <see cref="SetGameObjectActive"/> — plus
    /// <c>sprite</c> and an optional <c>mask</c>, both pack-relative PNGs.
    /// <para/>
    /// The mask is offered for every category rather than just busts: it is set
    /// through the material's <c>_MaskTex</c>, which any shader may declare. A
    /// target with no renderer, no material, or a material without that property
    /// logs which of the three it was instead of failing quietly.
    /// </summary>
    public const string SetSprite = "SetSprite";

    /// <summary>Emit a GC2 signal by name. Params: <c>signal</c>.</summary>
    public const string EmitSignal = "EmitSignal";

    /// <summary>
    /// Leave the gameplay UI faded out when this dialogue ends, because
    /// something this node opened is now responsible for bringing it back.
    /// No params.
    /// <para/>
    /// A dialogue normally fades the UI out when it starts and back in when it
    /// finishes. A node that opens a panel of its own and then exits doesn't
    /// want the second half: the UI would fade back in underneath the panel,
    /// and the panel's own closing fade would then toggle it away again,
    /// leaving it inverted. This hands the fade over instead.
    /// <para/>
    /// Only use it for a panel that is NOT parented under <c>9_MainCanvas</c> —
    /// hiding the UI deactivates that canvas, so anything beneath it would be
    /// hidden along with the UI it is meant to sit over.
    /// </summary>
    public const string LeaveUiFaded = "LeaveUiFaded";

    /// <summary>
    /// Emit a GC2 signal after a delay, fire-and-forget. The action
    /// returns immediately so the dialogue keeps flowing; the signal
    /// fires later from a coroutine. Mirrors the host mod's
    /// <c>Core.EmitSignalDelayed</c> — used by dialogues where a
    /// fade-in needs to happen now and the matching fade-out a beat
    /// later (e.g. a multi-step scene chains <c>fadeInSignal</c>
    /// with <c>FadeOut2025</c> at +1.5s). Params: <c>signal</c>, <c>seconds</c>.
    /// </summary>
    public const string EmitSignalDelayed = "EmitSignalDelayed";

    /// <summary>
    /// Full cross-fade between two levels with a delayed signal at
    /// the end. Equivalent to the host mod's
    /// <c>Core.EmitSignalGameObjectDelayed</c>: enables the source
    /// level's GC2 trigger components, waits 2/3 of the delay,
    /// deactivates the source, disables the destination's trigger
    /// components, activates the destination, waits the remaining
    /// third, then emits the signal. Used by dialogues that move
    /// the player between two pre-existing levels mid-conversation
    /// (e.g. swapping between two levels mid-dialogue). Params:
    /// <c>fromLevel</c>, <c>toLevel</c> (both <c>vanilla:&lt;goName&gt;</c>
    /// or <c>place:&lt;key&gt;</c>), <c>signal</c> (optional),
    /// <c>seconds</c> (total delay).
    /// </summary>
    public const string TransitionLevels = "TransitionLevels";

    /// <summary>
    /// Tween a <see cref="UnityEngine.SpriteRenderer"/>'s alpha to a
    /// target over a duration. Generic alpha-tween primitive ported
    /// from a host fade helper; used for bespoke
    /// pack-authored fades that don't fit the screen-wide GC2 fade
    /// signals. Params: <c>path</c> (scene-graph path to the GO),
    /// <c>to</c> (target alpha 0..1), <c>seconds</c>.
    /// </summary>
    public const string FadeSprite = "FadeSprite";

    /// <summary>
    /// Tween a GameObject's position to a target over a duration — the
    /// generic transform-move primitive (e.g. the a level camera "pan"
    /// that actually slides the whole level). <c>target</c> resolves a level
    /// token (<c>self:&lt;key&gt;</c> / <c>place:&lt;key&gt;</c> /
    /// <c>vanilla:&lt;go&gt;</c>) or a plain GameObject / overlay name.
    /// Params: <c>target</c>, <c>x</c>, <c>y</c>, <c>seconds</c>,
    /// <c>relative</c> (offset from current vs absolute local position).
    /// </summary>
    public const string MoveGameObject = "MoveGameObject";

    /// <summary>
    /// Set one property on one Unity component attached to a target
    /// GameObject — the generic "reach a component the action vocabulary
    /// doesn't otherwise cover" primitive.
    /// <para/>
    /// Deliberately narrow: <c>component</c> picks from a closed, supported
    /// list rather than resolving arbitrary types by name, and <c>property</c>
    /// from that component's supported fields. Reflection over any component
    /// would let a pack poke at engine internals with no way for the editor to
    /// offer sensible values or for the runtime to fail legibly, so each
    /// component is added on purpose with its own parsing.
    /// <para/>
    /// Supported today:
    /// <list type="bullet">
    ///   <item><b>CanvasGroup</b> — <c>alpha</c> (0..1, tweenable via
    ///   <c>seconds</c>), <c>interactable</c>, <c>blocksRaycasts</c>. The
    ///   handle for a whole UI panel: fading the group leaves every child's own
    ///   colour alone, and clearing the input flags stops an invisible panel
    ///   swallowing clicks meant for what is behind it. Unlike
    ///   <see cref="SetGameObjectActive"/>, a group at alpha 0 keeps ticking,
    ///   so animations and coroutines underneath survive. The component is
    ///   added when absent — a fresh CanvasGroup is inert, so that changes
    ///   nothing until a value is written.</item>
    /// </list>
    /// Params: <c>component</c>, <c>property</c>, <c>value</c> (parsed to suit
    /// the property), <c>seconds</c> (0 = snap; only meaningful for numeric
    /// properties), plus the shared <c>kind</c> / <c>target</c> /
    /// <c>overlayLevel</c> targeting row.
    /// <para/>
    /// Adding a component means a case in the runtime, an entry in this doc,
    /// and its fields in the schema's property list — and, once there is more
    /// than one, making that list depend on the selected component instead of
    /// being flat.
    /// </summary>
    public const string SetComponentProperty = "SetComponentProperty";

    /// <summary>
    /// Start or stop a GameObject spinning around Z at a constant rate — the
    /// generic continuous-rotation primitive (the a prop's spin). Adds a
    /// lightweight spin component the first time. Params: <c>target</c>,
    /// <c>speed</c> (degrees/second), <c>enable</c> (true to spin, false to
    /// stop). Matches a constant Z-rotation at speed 1.
    /// </summary>
    public const string SpinGameObject = "SpinGameObject";

    /// <summary>
    /// Set a GameObject's local position and/or its scale, eased over seconds
    /// or at once, and leave it there - nothing holds it afterwards. The game's
    /// own content frames its pictures this way (Game Creator's Change Position
    /// and Change Scale on a slide: 2x onto part of the picture, then back to 1x
    /// at the origin for the next). Unlike <see cref="MoveGameObject"/> it is
    /// the LOCAL position, under the object's parent, which is what a picture's
    /// framing is written in; and an object a MoveGameObject is holding is let
    /// go when this moves it, or the hold would pull it straight back.
    /// Params: <c>x</c>, <c>y</c> (empty leaves that one as it is), <c>scale</c>
    /// (one number for both directions; empty leaves it), <c>seconds</c>
    /// (0 = at once), plus the shared <c>kind</c> / <c>target</c> /
    /// <c>overlayLevel</c> row. (Found missing testing a pack, 2026-11-01.)
    /// </summary>
    public const string TransformGameObject = "TransformGameObject";

    /// <summary>
    /// Play a dialogue: one of the pack's, or one of the game's own
    /// conversations (asked for testing a pack, 2026-11-01: a port needed "watch
    /// a movie" - the game's TV conversation, then the pack's own scene - and
    /// the author wanted the pack's own dialogues too). It plays as soon as
    /// nothing is on screen and the game is not busy - on a line, after the
    /// dialogue that line is in ends; its own start conditions are not asked.
    /// The game's conversation plays without the room script that normally
    /// surrounds it (no fade of its own, no bust switched on), but its own
    /// lines' instructions run, the game's story steps included. Params:
    /// <c>source</c> (<c>pack</c> / <c>vanilla</c>), <c>dialogue</c> (a pack
    /// dialogue's key), <c>conversation</c> (a game conversation's path,
    /// <c>8_Room_Talk/Kitchen/...</c>), and <c>afterName</c> / <c>afterValue</c>
    /// - a pack variable set to that value once it has ended, which is what a
    /// start condition or a rule can follow it by.
    /// </summary>
    public const string PlayDialogue = "PlayDialogue";

    /// <summary>
    /// Take the player to a place as its map or navigator button does: the
    /// game's own journey (<c>Upcoming-Level</c>, <c>Start-Transfer</c>, its
    /// TransferScene script and the fade in it), the place's arrival
    /// conversation, and music if one is named. Where the button refuses while
    /// the game is locked, this waits until it lets go - on a line, the
    /// journey starts once the dialogue has ended. Params: <c>target</c> (a
    /// level token, as LevelActive takes), <c>music</c> (a track under
    /// <c>12_AudioPlayer</c>).
    /// </summary>
    public const string Travel = "Travel";

    /// <summary>Switch active music under <c>12_AudioPlayer</c>. Params: <c>music</c>. The Music action's since 2.0.0, with
    /// <c>do</c> = switch: kept for packs not saved since (<see cref="PackMigration"/>), and not offered.</summary>
    public const string SwitchMusic = "SwitchMusic";

    /// <summary>What the music does (2.0.0): another track, the one before, louder, slower, muffled, paused, stopped. Params:
    /// <c>do</c> and what that choice takes (<see cref="Shared.MusicDo"/>).</summary>
    public const string Music = Shared.MusicDo.ActionType;

    /// <summary>
    /// Play a one-shot sound effect through the pack's shared
    /// SfxPlayer AudioSource. Stack multiple calls on the same node
    /// for layered or sequenced audio — each has its own optional
    /// delay so the dialogue itself never blocks. Params:
    /// <c>clip</c> (pack SFX key), <c>volume</c> (0..1, defaults to
    /// the SFX def's <c>defaultVolume</c> or 1), <c>delay</c>
    /// (seconds before play, defaults to 0).
    /// </summary>
    public const string PlaySFX = "PlaySFX";

    /// <summary>Wait the specified number of seconds before continuing - the
    /// actions after it run that much later (they did not, before 1.7.0).
    /// Params: <c>seconds</c>.</summary>
    public const string Wait = "Wait";

    /// <summary>
    /// A transition: the game's fade to black, blink, white flash or travel
    /// fade, or a black screen with the author's words, on screen for as long
    /// as asked and then gone (1.7.0). The actions after it run once the screen
    /// is covered. Params: <c>style</c>, <c>seconds</c>, <c>text</c>. See
    /// <see cref="Shared.Transitions"/>.
    /// </summary>
    public const string Transitions = Shared.Transitions.ActionType;

    /// <summary>Play one of the pack's effects (the FX tab, 1.10.0): where the effect says, or at <c>x</c>,
    /// <c>y</c> (fractions of the screen) when this row gives them. Params: <c>effect</c>, <c>x</c>, <c>y</c>.</summary>
    public const string PlayEffect = Shared.Effects.PlayAction;

    /// <summary>Stop one of the pack's effects: its particles stop coming and those out finish. Params:
    /// <c>effect</c>.</summary>
    public const string StopEffect = Shared.Effects.StopAction;

    /// <summary>
    /// Pick a random element from a list and write it into a target
    /// variable. The <c>source</c> param can be:
    /// <list type="bullet">
    ///   <item>a literal comma-separated string (<c>"A,B,C"</c>)</item>
    ///   <item><c>$varName</c> referencing a String pack variable
    ///   whose value is comma-separated</item>
    ///   <item><c>$varName</c> referencing a List pack variable —
    ///   the runtime reads its JSON-array form directly</item>
    /// </list>
    /// An empty / missing source clears the target. Generalises
    /// a host random-target picker. Params: <c>source</c>,
    /// <c>target</c>.
    /// </summary>
    public const string PickRandomFromList = "PickRandomFromList";

    /// <summary>
    /// Append a string value to a List-typed pack variable. No-op if
    /// the named variable doesn't exist, isn't a List, or
    /// <c>value</c> is empty. Params: <c>list</c> (variable name),
    /// <c>value</c>.
    /// </summary>
    public const string AddToList = "AddToList";

    /// <summary>
    /// Remove the first matching value from a List-typed pack
    /// variable. No-op if the value isn't present. Params:
    /// <c>list</c>, <c>value</c>.
    /// </summary>
    public const string RemoveFromList = "RemoveFromList";

    /// <summary>
    /// Reset a List-typed pack variable to empty. Params: <c>list</c>.
    /// </summary>
    public const string ClearList = "ClearList";

    /// <summary>
    /// Write the number of entries in a List-typed pack variable into
    /// another pack variable (Int). Surfaced as the Variable action's
    /// "List count" operation. Params: <c>fromList</c> (list variable
    /// name), <c>name</c> (target variable).
    /// </summary>
    public const string CountList = "CountList";

    /// <summary>
    /// Change today's weather. Params: <c>weather</c> — <c>Rain</c>,
    /// <c>Snow</c>, or <c>Clear</c>. Writes the vanilla <c>rainy-day</c> /
    /// <c>snowy-day</c> game variables and immediately refreshes the
    /// weather particle systems for whatever level is active.
    /// </summary>
    public const string SetWeather = "SetWeather";

    /// <summary>
    /// Weighted one-of-N picker ("dice roll"): rolls once and executes exactly
    /// one of its <see cref="NodeActionDef.Branches"/>, chosen by percentage
    /// chance. The editor enforces the chances summing to exactly 100. No
    /// <c>params</c> — everything lives in the branches list.
    /// </summary>
    public const string DiceRoll = "DiceRoll";

    /// <summary>
    /// Legacy activate-only scene action (Params: <c>scene</c>). Superseded by
    /// <see cref="SetGameObjectActive"/> with <c>kind=Scene</c>, which adds
    /// deactivation; the editor migrates these on load and no longer offers the
    /// type directly. The plugin still executes it as an alias so pre-unify packs
    /// keep working: it resolves the scene through the registry, activates the GO
    /// and emits the scene's authored sound signal.
    /// </summary>
    public const string ActivateScene = "ActivateScene";

    /// <summary>
    /// Deactivate every scene GO this pack created. Convenient for a
    /// dialogue's finisher node so authors don't have to list every
    /// individual scene's <c>SetActive(false)</c>. Takes no params.
    /// </summary>
    public const string DeactivateAllScenes = "DeactivateAllScenes";

    /// <summary>
    /// Drive one of the pack's quests, or one of the game's. Params:
    /// <c>source</c> (<c>vanilla</c> for the game's), <c>quest</c> (a pack
    /// quest's key or a game quest's asset name), <c>operation</c> (one of
    /// <see cref="Shared.QuestVocabulary.Operations"/>), <c>task</c> for the
    /// operations that act on one, and <c>value</c> for the counter ones.
    /// <para/>
    /// One action with an operation rather than eight: every one of them names a
    /// quest the same way, and a picker of eight quest entries is a question
    /// asked before the author knows there is a choice. See
    /// <see cref="Shared.QuestVocabulary"/> for why the game may refuse one.
    /// </summary>
    public const string Quest = Shared.QuestVocabulary.ActionType;

    /// <summary>All action types recognised by the editor's picker.</summary>
    /// <summary>
    /// A Game Creator step this editor has no equivalent for, kept so it can be
    /// SEEN rather than silently dropped. Params: <c>vanilla</c> (the Game
    /// Creator type), <c>title</c> (the game's own one-line description),
    /// <c>details</c> (its parameters, as JSON, for display).
    /// <para/>
    /// It exists because a vanilla dialogue does things this editor cannot
    /// express — quests, transforms, particle systems, Game Creator's own
    /// Actions assets. Leaving those out of the list would make an extension
    /// look like it had removed them, and an author who deleted the step
    /// afterwards would have deleted something they were never shown.
    /// <para/>
    /// The pack runtime does nothing with it: the real step is the game's own,
    /// and it keeps running as the game runs it. What the editor offers is the
    /// ability to see it, order around it, and delete it — deleting it here is
    /// what removes it from the dialogue when the extension is applied.
    /// <para/>
    /// Deliberately absent from <see cref="All"/>: it is not something to
    /// author, only something to find already there.
    /// </summary>
    public const string VanillaStep = "VanillaStep";

    /// <summary>The Variable action's other changes (2.0.0): multiply, a random number, keep within limits, add to a
    /// text. Params: <c>name</c>, <c>source</c>, <c>operation</c> (<see cref="Shared.VarChange.Operations"/>),
    /// <c>value</c>, and <c>valueTo</c> for the two that take a range.</summary>
    public const string ChangeVariable = Shared.VarChange.ActionType;

    /// <summary>Run one of the pack's sets of actions (2.0.0), and go on when it is through. Params: <c>set</c>.</summary>
    public const string RunActionSet = Shared.ActionSets.ActionType;

    /// <summary>Select the wallpaper the PC has when the player opens it (2.0.0): the pack's, the game's, or the player's
    /// own choice again. Params: <c>select</c> (<see cref="Shared.PcWallpaper.Choices"/>), <c>wallpaper</c>.</summary>
    public const string SelectPcWallpaper = Shared.PcWallpaper.ActionType;

    /// <summary>Shake, zoom, slide, tilt, turn... the whole picture (2.0.0), once or until it is cleared. Params: <c>move</c>
    /// and what that one takes (<see cref="Shared.CameraMoves"/>).</summary>
    public const string CameraControls = Shared.CameraMoves.ActionType;

    /// <summary>Move, turn, hop, sway, tint, fade... a character or an object (2.0.0), once or until it is cleared. Took in
    /// <see cref="FadeSprite"/>, <see cref="MoveGameObject"/>, <see cref="SpinGameObject"/> and
    /// <see cref="TransformGameObject"/>, which packs had until then. Params: <c>animation</c> and what that one takes
    /// (<see cref="Shared.ObjectMoves"/>), plus the shared <c>kind</c> / <c>target</c> / <c>overlayLevel</c> row.</summary>
    public const string Animate = Shared.ObjectMoves.ActionType;

    public static readonly string[] All =
    {
        SetVariable, IncrementVariable, ChangeVariable,
        CharacterFocus, LeaveBust,
        // EmitSignalDelayed is not offered: EmitSignal carries a delay now, and
        // two entries for one thing made an author choose before knowing there
        // was a choice. Packs naming it still load and still run - see
        // PackMigration.MergeSupersededActions.
        SetGameObjectActive, SetSprite, EmitSignal, LeaveUiFaded,
        // Animate stands for FadeSprite, MoveGameObject, SpinGameObject and TransformGameObject (PackMigration).
        Travel, TransitionLevels, Animate, SetComponentProperty,
        Music, PlaySFX,
        Wait, Transitions, CameraControls, PlayDialogue,
        PlayEffect, StopEffect, SelectPcWallpaper,
        PickRandomFromList, AddToList, RemoveFromList, ClearList, CountList,
        DiceRoll, RunActionSet, SetWeather,
        Quest,
        // ActivateScene likewise: it is SetGameObjectActive aimed at a scene,
        // which the runtime has treated it as for some time. DeactivateAll is a
        // different verb - no target at all - and stays.
        DeactivateAllScenes,
    };
}
