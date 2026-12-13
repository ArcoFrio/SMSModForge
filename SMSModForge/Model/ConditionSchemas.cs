using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Shared;

namespace SMSModForge.Model;

/// <summary>
/// Per-condition-type parameter schemas. Mirrors <see cref="ActionSchemas"/> —
/// see that class for the design rationale (editor-side metadata only, runtime
/// reads params by string key regardless).
/// </summary>
public static class ConditionSchemas
{
    /// <summary>Sentinel for unknown / parameter-less condition types.</summary>
    public static readonly ParamSchema[] Empty = Array.Empty<ParamSchema>();

    /// <summary>Lookup from <see cref="NodeConditionDef.Type"/> to its schema.</summary>
    public static readonly Dictionary<string, ParamSchema[]> ByType = new()
    {
        // ── Pack-variable comparisons ─────────────────────────────────
        [NodeConditionTypes.VariableCompare] = new[]
        {
            new ParamSchema("source", "param.label.source", ParamType.Choice, "pack",
                "condition.variableCompare.source.tip"),
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "",
                "condition.variableCompare.name.tip"),
            new ParamSchema("comparison", "param.label.comparison", ParamType.Choice, "equals",
                "condition.variableCompare.comparison.tip"),
            new ParamSchema("value", "param.label.value", ParamType.String, "",
                "condition.variableCompare.value.tip"),
            new ParamSchema("valueTo", "param.label.value", ParamType.String, "",
                "condition.variableCompare.value.tip"),
        },
        [NodeConditionTypes.VariableEquals] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "",
                "condition.variableEquals.name.tip"),
            new ParamSchema("value", "param.label.value", ParamType.String, "",
                "condition.variableEquals.value.tip"),
        },
        [NodeConditionTypes.VariableGreaterThan] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "", ""),
            new ParamSchema("value", "param.label.threshold", ParamType.Float, "0",
                "condition.variableGreaterThan.value.tip"),
        },
        [NodeConditionTypes.VariableGreaterOrEqual] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "", ""),
            new ParamSchema("value", "param.label.threshold", ParamType.Float, "0",
                "condition.variableGreaterOrEqual.value.tip"),
        },
        [NodeConditionTypes.VariableLessThan] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "", ""),
            new ParamSchema("value", "param.label.threshold", ParamType.Float, "0",
                "condition.variableLessThan.value.tip"),
        },
        [NodeConditionTypes.VariableLessOrEqual] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "", ""),
            new ParamSchema("value", "param.label.threshold", ParamType.Float, "0",
                "condition.variableLessOrEqual.value.tip"),
        },
        [NodeConditionTypes.VariableExists] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "",
                "condition.variableExists.name.tip"),
        },

        // ── GC2 global comparisons ────────────────────────────────────
        [NodeConditionTypes.GameVariableEquals] = new[]
        {
            new ParamSchema("name", "param.label.gc2Global", ParamType.GameVarRef, "",
                "condition.gameVariableEquals.name.tip"),
            new ParamSchema("value", "param.label.value", ParamType.String, "",
                "condition.gameVariableEquals.value.tip"),
        },
        [NodeConditionTypes.GameVariableNumberGreaterThan] = new[]
        {
            new ParamSchema("name", "param.label.gc2Global", ParamType.GameVarRef, "", ""),
            new ParamSchema("value", "param.label.threshold", ParamType.Float, "0",
                "condition.gameVariableNumberGreaterThan.value.tip"),
        },
        [NodeConditionTypes.GameVariableNumberGreaterOrEqual] = new[]
        {
            new ParamSchema("name", "param.label.gc2Global", ParamType.GameVarRef, "", ""),
            new ParamSchema("value", "param.label.threshold", ParamType.Float, "0",
                "condition.gameVariableNumberGreaterOrEqual.value.tip"),
        },
        [NodeConditionTypes.GameVariableNumberLessThan] = new[]
        {
            new ParamSchema("name", "param.label.gc2Global", ParamType.GameVarRef, "", ""),
            new ParamSchema("value", "param.label.threshold", ParamType.Float, "0",
                "condition.gameVariableNumberLessThan.value.tip"),
        },
        [NodeConditionTypes.GameVariableNumberLessOrEqual] = new[]
        {
            new ParamSchema("name", "param.label.gc2Global", ParamType.GameVarRef, "", ""),
            new ParamSchema("value", "param.label.threshold", ParamType.Float, "0",
                "condition.gameVariableNumberLessOrEqual.value.tip"),
        },

        // ── Scene-graph state ─────────────────────────────────────────
        [NodeConditionTypes.LevelActive] = new[]
        {
            new ParamSchema("level", "param.label.level", ParamType.LevelRef, "",
                "condition.levelActive.level.tip"),
        },
        // Targeting (kind / target / overlayLevel) comes from the shared
        // category row — the same one SetGameObjectActive uses, since the
        // condition asks about exactly what that action sets. Only the key
        // the row does not draw itself is declared here; the legacy 'path'
        // spelling is migrated to 'target' by NodeConditionViewModel and
        // still read by the runtime.
        [NodeConditionTypes.GameObjectActive] = new[]
        {
            new ParamSchema("target", "param.label.target", ParamType.GameObjectPath, "",
                "condition.gameObjectActive.target.tip"),
            // 1.10.0, the author: "whenever a child of GONAME is activated" - true while anything under the
            // object is on (one of the game's photos under the always-on photos' manager).
            new ParamSchema(Shared.Effects.UnderParam, "param.label.anythingUnderIt", ParamType.Bool, "false",
                "condition.gameObjectActive.under.tip"),
        },

        // Device / key / phase are drawn by the shared input row instead, the
        // way the Set-Active family draws its own targeting: the key list has
        // to follow the device picker, which a flat schema row cannot do.
        // Declared here anyway so the validator and the docs see them.
        [NodeConditionTypes.InputKey] = new[]
        {
            new ParamSchema("key", "param.label.key", ParamType.String, "",
                "condition.inputKey.key.tip"),
            new ParamSchema("phase", "param.label.when", ParamType.Choice, "Pressed",
                "condition.inputKey.phase.tip",
                fixedOptions: new[] { "Pressed", "Down", "Released", "Up" }),
        },

        // ── Misc ──────────────────────────────────────────────────────
        // Deprecated — no longer offered in the Type combo, but the schema
        // stays so packs authored before DailyChance still render/edit.
        [NodeConditionTypes.Random] = new[]
        {
            new ParamSchema("chance", "param.label.chance", ParamType.Float, "0.5",
                "condition.random.chance.tip"),
        },
        [NodeConditionTypes.DailyChance] = new[]
        {
            new ParamSchema("chance", "param.label.chance", ParamType.Percent, "50",
                "condition.dailyChance.chance.tip"),
        },
        [NodeConditionTypes.VariableStartsWith] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "",
                "condition.variableStartsWith.name.tip"),
            new ParamSchema("source", "param.label.source", ParamType.Choice, "pack",
                "condition.variableStartsWith.source.tip",
                new[] { "pack", "vanilla" }),
            new ParamSchema("value", "param.label.startsWith", ParamType.String, "",
                "condition.variableStartsWith.value.tip"),
            new ParamSchema("ignoreCase", "param.label.ignoreCase", ParamType.Bool, "false",
                "condition.variableStartsWith.ignoreCase.tip"),
        
        },

        // ── Lists ─────────────────────────────────────────────────────
        [NodeConditionTypes.ListContains] = new[]
        {
            new ParamSchema("list", "param.label.list", ParamType.ListVarRef, "",
                "condition.listContains.list.tip"),
            new ParamSchema("value", "param.label.contains", ParamType.String, "",
                "condition.listContains.value.tip"),
        },
        [NodeConditionTypes.ListCount] = new[]
        {
            new ParamSchema("list", "param.label.list", ParamType.ListVarRef, "",
                "condition.listCount.list.tip"),
            new ParamSchema("comparison", "param.label.countIs", ParamType.Choice, "equals",
                "condition.listCount.comparison.tip",
                // English on purpose: values packs store; the list shows them through choice.comparison.
                new[] { "equals", "greater than", "greater or equal", "less than", "less or equal" }),
            new ParamSchema("value", "param.label.value", ParamType.Int, "0",
                "condition.listCount.value.tip"),
        },

        [NodeConditionTypes.Timer] = new[]
        {
            new ParamSchema("randomize", "param.label.randomize", ParamType.Bool, "false",
                "condition.timer.randomize.tip"),
            new ParamSchema("seconds", "param.label.waitS", ParamType.Float, "30",
                "condition.timer.seconds.tip",
                enabledWhen: "randomize", enabledWhenValue: "false"),
            new ParamSchema("minSeconds", "param.label.minS", ParamType.Float, "15",
                "condition.timer.minSeconds.tip",
                enabledWhen: "randomize"),
            new ParamSchema("maxSeconds", "param.label.maxS", ParamType.Float, "45",
                "condition.timer.maxSeconds.tip",
                enabledWhen: "randomize"),
            new ParamSchema("stagger", "param.label.staggerStart", ParamType.Bool, "false",
                "condition.timer.stagger.tip"),
        
        },
        [NodeConditionTypes.AlwaysTrue] = Empty,
        [NodeConditionTypes.Weather] = new[]
        {
            new ParamSchema("state", "param.label.weatherIs", ParamType.Choice, "BadWeather",
                "condition.weather.state.tip",
                new[] { "Raining", "Snowing", "BadWeather" }),
        },

        // ── The calendar, and what a save remembers of it (2.0.0) ─────
        [NodeConditionTypes.Day] = new[]
        {
            new ParamSchema(GameDay.LookParam, "param.label.lookAt", ParamType.Choice, GameDay.Weekday,
                "condition.day.look.tip", GameDay.Looks),
            new ParamSchema(GameDay.DaysParam, "param.label.onDays", ParamType.Ticks, "", "condition.day.days.tip",
                GameDay.Weekdays, shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.Weekday }),
            new ParamSchema(GameDay.SeasonsParam, "param.label.inSeasons", ParamType.Ticks, "", "condition.day.seasons.tip",
                GameDay.Seasons, shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.Season }),
            new ParamSchema(GameDay.FromParam, "param.label.fromDay", ParamType.Int, "1", "condition.day.from.tip",
                shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.SeasonDay }),
            new ParamSchema(GameDay.ToParam, "param.label.toDay", ParamType.Int, "", "condition.day.to.tip",
                shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.SeasonDay }),
            new ParamSchema(GameDay.SpecialParam, "param.label.specialDay", ParamType.Choice, GameDay.AnySpecial, "condition.day.special.tip",
                new[] { GameDay.AnySpecial }.Concat(GameDay.SpecialDays.Select(d => d.Key)).ToArray(),
                shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.Special }),
            new ParamSchema(DayLog.SourceParam, "param.label.source", ParamType.Choice, "pack",
                "action.playDialogue.source.tip", new[] { "pack", "vanilla" },
                shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.SinceConversation }),
            new ParamSchema(DayLog.DialogueParam, "param.label.dialogue", ParamType.DialogueRef, "",
                "condition.conversationPlayed.dialogue.tip", shownWhen: DayLog.SourceParam, shownWhenValues: new[] { "pack" }),
            new ParamSchema(DayLog.ConversationParam, "param.label.conversation", ParamType.GameConversationRef, "",
                "condition.conversationPlayed.conversation.tip", shownWhen: DayLog.SourceParam, shownWhenValues: new[] { "vanilla" }),
            new ParamSchema(GameDay.NameParam, "param.label.variable", ParamType.PackVarRef, "", "condition.day.variable.tip",
                shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.SinceVariable }),
            new ParamSchema(GameDay.AmountParam, "param.label.howMany", ParamType.Choice, GameDay.AtLeast, "condition.day.amount.tip", GameDay.Amounts,
                shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.SinceStart, GameDay.SinceConversation, GameDay.SinceVariable }),
            new ParamSchema(GameDay.CountParam, "param.label.daysCount", ParamType.Int, "1", "condition.day.count.tip",
                shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.SinceStart, GameDay.SinceConversation, GameDay.SinceVariable }),
            new ParamSchema(GameDay.EveryParam, "param.label.everyDays", ParamType.Int, "2", "condition.day.every.tip",
                shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.Every }),
            new ParamSchema(GameDay.StartParam, "param.label.startingDay", ParamType.Int, "1", "condition.day.start.tip",
                shownWhen: GameDay.LookParam, shownWhenValues: new[] { GameDay.Every }),
        },
        [NodeConditionTypes.ConversationPlayed] = new[]
        {
            new ParamSchema(DayLog.SourceParam, "param.label.source", ParamType.Choice, "pack",
                "action.playDialogue.source.tip", new[] { "pack", "vanilla" }),
            new ParamSchema(DayLog.DialogueParam, "param.label.dialogue", ParamType.DialogueRef, "",
                "condition.conversationPlayed.dialogue.tip", shownWhen: DayLog.SourceParam, shownWhenValues: new[] { "pack" }),
            new ParamSchema(DayLog.ConversationParam, "param.label.conversation", ParamType.GameConversationRef, "",
                "condition.conversationPlayed.conversation.tip", shownWhen: DayLog.SourceParam, shownWhenValues: new[] { "vanilla" }),
            new ParamSchema(DayLog.PlayedParam, "param.label.when", ParamType.Choice, DayLog.Ever,
                "condition.conversationPlayed.played.tip", DayLog.PlayedChoices),
            new ParamSchema(GameDay.AmountParam, "param.label.howMany", ParamType.Choice, GameDay.AtLeast, "", GameDay.Amounts,
                shownWhen: DayLog.PlayedParam, shownWhenValues: new[] { DayLog.Times }),
            new ParamSchema(GameDay.CountParam, "param.label.times", ParamType.Int, "1", "condition.conversationPlayed.count.tip",
                shownWhen: DayLog.PlayedParam, shownWhenValues: new[] { DayLog.Times }),
        },

        // ── The PC, and what else is installed (2.0.0) ────────────────
        [NodeConditionTypes.PcWallpaperIs] = new[]
        {
            new ParamSchema(PcWallpaper.SelectParam, "param.label.isSelected", ParamType.Choice, PcWallpaper.Named,
                "condition.pcWallpaperIs.select.tip", PcWallpaper.Choices),
            new ParamSchema(PcWallpaper.WallpaperParam, "param.label.wallpaper", ParamType.WallpaperRef, "",
                "condition.pcWallpaperIs.wallpaper.tip", shownWhen: PcWallpaper.SelectParam, shownWhenValues: new[] { PcWallpaper.Named }),
        },
        [NodeConditionTypes.PackInstalled] = new[]
        {
            new ParamSchema(InstalledPack.PackParam, "param.label.packId", ParamType.PackRef, "", "condition.packInstalled.pack.tip"),
            new ParamSchema(InstalledPack.VersionParam, "param.label.minVersion", ParamType.String, "", "condition.packInstalled.minVersion.tip"),
        },
    };

    /// <summary>Returns the schema for <paramref name="conditionType"/>, or
    /// <see cref="Empty"/> when unknown.</summary>
    public static ParamSchema[] For(string conditionType)
        => conditionType != null && ByType.TryGetValue(conditionType, out var schema)
            ? schema
            : Empty;
}
