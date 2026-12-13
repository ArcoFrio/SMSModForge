using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Shared;

namespace SMSModForge.ViewModel;

/// <summary>
/// What an action or a condition does, said as a sentence with its values in it (2.0.0, Arco's R5): "Show Lamp in Kitchen",
/// "coins is at least 10". Names are the ones the pack's records have, not what the pack stores, and a field nothing is
/// written in yet is an ellipsis.
/// <para/>
/// A condition's is written as the end of a sentence ("only if coins is at least 10"), and its first letter made large
/// where it stands alone.
/// <para/>
/// Each kind of row has its own sentences in the language files (<c>say.…</c>), so that another language can put the values
/// where it wants them. The values come out between <see cref="Open"/> and <see cref="Close"/>, for the row to make them
/// stand out; <see cref="Plain"/> takes the marks away.
/// </summary>
internal static class RowSentences
{
    public const char Open = '\u0001', Close = '\u0002';

    /// <summary>The sentence over an action's row.</summary>
    public static string Heading(NodeActionDef action) => Large(Of(action));
    /// <summary>The sentence over a condition's row.</summary>
    public static string Heading(NodeConditionDef condition) => Large(Of(condition));

    /// <summary>The first letter made large, unless it is a name's: those are as the pack writes them.</summary>
    private static string Large(string sentence)
        => sentence.Length == 0 || sentence[0] == Open ? sentence : char.ToUpper(sentence[0], CultureInfo.CurrentCulture) + sentence.Substring(1);

    public static string Plain(string sentence) => sentence.Replace(Open.ToString(), "").Replace(Close.ToString(), "");

    private static ModPack? Pack => PackRepository.ActivePack;

    private static string V(string? value) => Open + (string.IsNullOrWhiteSpace(value) ? "…" : value.Trim()) + Close;

    /// <summary>A row's fields as it shows them: what is stored, or what the field starts with.</summary>
    private sealed class Fields
    {
        private readonly IReadOnlyDictionary<string, string> _stored;
        private readonly ParamSchema[] _schemas;

        public Fields(IReadOnlyDictionary<string, string> stored, ParamSchema[] schemas) { _stored = stored; _schemas = schemas; }

        public string this[string key]
            => _stored.TryGetValue(key, out var v) && v != null ? v
             : _schemas.FirstOrDefault(s => s.Key == key)?.DefaultValue ?? "";

        public bool Has(string key) => !string.IsNullOrWhiteSpace(this[key]);
        public bool On(string key) => string.Equals(this[key], "true", StringComparison.OrdinalIgnoreCase);

        /// <summary>The option of a list, in the words the list has for it.</summary>
        public string Choice(string key, string? of = null) => Has(key) ? ParamSchema.ChoiceText(of ?? key, this[key]) : "";
    }

    // ── Actions ──────────────────────────────────────────────────────────

    public static string Of(NodeActionDef a)
    {
        if (string.IsNullOrEmpty(a.Type)) return Loc.T("action.empty");
        var f = new Fields(a.Params, ActionSchemas.For(a.Type).ToArray());
        string sentence = Does(a, f);
        var only = a.OnlyIf;
        if (only == null || only.Count == 0) return sentence;
        return Loc.F("say.onlyIf", "sentence", sentence, "condition", Together(only, any: false));
    }

    private static string Does(NodeActionDef a, Fields f)
    {
        switch (a.Type)
        {
            case NodeActionTypes.VanillaStep: return f.Has("title") ? f["title"] : f["vanilla"];

            case NodeActionTypes.SetVariable: return Loc.F("say.setVariable", "name", V(f["name"]), "value", V(f["value"]));
            case NodeActionTypes.IncrementVariable:
            {
                string by = f["delta"].Trim();
                return by.StartsWith('-') && by.Length > 1 ? Loc.F("say.takeFromVariable", "value", V(by.Substring(1)), "name", V(f["name"]))
                                                           : Loc.F("say.addToVariable", "value", V(by), "name", V(f["name"]));
            }
            case NodeActionTypes.ChangeVariable:
            {
                string key = f[VarChange.OperationParam] switch
                {
                    VarChange.RandomNumber => "say.randomVariable", VarChange.Limit => "say.limitVariable", VarChange.AddText => "say.addTextToVariable", _ => "say.multiplyVariable",
                };
                return Loc.F(key, "name", V(f["name"]), "value", V(f[VarChange.ValueParam]), "to", V(f[VarChange.ToParam]));
            }

            case NodeActionTypes.CharacterFocus:
            case NodeActionTypes.SetSpriteFocus: return Loc.T(f.On("focused") ? "say.focus" : "say.unfocus");
            case NodeActionTypes.LeaveBust: return Loc.F("say.leaveBust", "who", V(Character(f["actor"])));
            case NodeActionTypes.ActivateScene: return Loc.F("say.show", "what", V(Scene(f.Has("target") ? f["target"] : f["scene"])));
            case NodeActionTypes.SetGameObjectActive:
            {
                // Something a person sees is shown; a plain object is switched on.
                bool seen = f["kind"] is NodeActionViewModel.CatScene or NodeActionViewModel.CatBust or NodeActionViewModel.CatNpcs or NodeActionViewModel.CatUi;
                string on = f["active"].Trim();
                string key = on.ToLowerInvariant() switch
                {
                    "true" or "" => seen ? "say.show" : "say.switchOn", "false" => seen ? "say.hide" : "say.switchOff", "toggle" => "say.toggle", _ => "say.switchBy",
                };
                return Loc.F(key, "what", V(Target(f)), "value", V(on));
            }
            case NodeActionTypes.SetSprite: return Loc.F("say.setSprite", "what", V(Target(f)), "picture", V(FileName(f["sprite"])));
            case NodeActionTypes.DeactivateAllScenes: return Loc.T("say.hideScenes");

            case NodeActionTypes.Animate: return Animate(f);
            case NodeActionTypes.CameraControls: return Camera(f);
            case NodeActionTypes.SetComponentProperty:
                return Loc.F("say.setProperty", "property", V(f["property"]), "what", V(Target(f)), "value", V(f["value"]));

            case NodeActionTypes.EmitSignal:
            case NodeActionTypes.EmitSignalDelayed: return After(Loc.F("say.signal", "signal", V(f["signal"])), f["seconds"]);
            case NodeActionTypes.LeaveUiFaded: return Loc.T("say.leaveUiFaded");
            case NodeActionTypes.Travel:
                return f.Has("music") ? Loc.F("say.travelWithMusic", "place", V(Place(f["target"])), "track", V(Track(f["music"])))
                                      : Loc.F("say.travel", "place", V(Place(f["target"])));
            case NodeActionTypes.TransitionLevels:
                return Loc.F("say.transitionLevels", "from", V(Place(f["fromLevel"])), "to", V(Place(f["toLevel"])), "seconds", V(f["seconds"]));
            case NodeActionTypes.Transitions:
                return f[Transitions.StyleParam] == Transitions.TextScreen ? Loc.F("say.textScreen", "text", V(Short(f[Transitions.TextParam])))
                     : Loc.F("say.transition", "style", V(f.Choice(Transitions.StyleParam)));
            case NodeActionTypes.Wait: return Loc.F("say.wait", "seconds", V(f["seconds"]));

            case NodeActionTypes.SwitchMusic:
                return f.Has("music") ? Loc.F("say.music.switch", "track", V(Track(f["music"]))) : Loc.T("say.music.stop");
            case NodeActionTypes.Music: return MusicIs(f);
            case NodeActionTypes.PlaySFX: return After(Loc.F("say.playSfx", "sound", V(Sound(f["clip"]))), f["delay"]);

            case NodeActionTypes.PlayDialogue: return Loc.F("say.playDialogue", "name", V(Conversation(f)));
            case NodeActionTypes.PlayEffect: return Loc.F("say.playEffect", "effect", V(Effect(f["effect"])));
            case NodeActionTypes.StopEffect: return Loc.F("say.stopEffect", "effect", V(Effect(f["effect"])));
            case NodeActionTypes.SelectPcWallpaper:
                return f[PcWallpaper.SelectParam] == PcWallpaper.Players ? Loc.T("say.wallpaper.players")
                                                                         : Loc.F("say.wallpaper.select", "wallpaper", V(WallpaperNames.Shown(f[PcWallpaper.WallpaperParam])));
            case NodeActionTypes.RunActionSet:
                // With how many actions it holds, the row being drawn as a stack of them (2.0.0).
                return Pack?.ActionSets.FirstOrDefault(s => IsKey(s.Key, f[ActionSets.SetParam])) is { } set
                    ? Loc.P("say.runSetCounted", set.Actions.Count, "set", V(SetOf(f[ActionSets.SetParam])), "count", set.Actions.Count)
                    : Loc.F("say.runSet", "set", V(SetOf(f[ActionSets.SetParam])));
            case NodeActionTypes.DiceRoll: return Loc.F("say.diceRoll", "count", V((a.Branches?.Count ?? 0).ToString(CultureInfo.InvariantCulture)));
            case NodeActionTypes.SetWeather: return Loc.F("say.setWeather", "weather", V(f.Choice("weather")));

            case NodeActionTypes.PickRandomFromList:
            {
                // Two names each, both of which the game reads.
                string list = V(Short(f.Has("source") ? f["source"] : f["fromList"])), into = V(f.Has("target") ? f["target"] : f["name"]);
                return f.Has("excluding") ? Loc.F("say.pickRandomExcept", "list", list, "name", into, "except", V(Short(f["excluding"])))
                                          : Loc.F("say.pickRandom", "list", list, "name", into);
            }
            case NodeActionTypes.AddToList: return Loc.F("say.addToList", "value", V(f["value"]), "list", V(f["list"]));
            case NodeActionTypes.RemoveFromList: return Loc.F("say.removeFromList", "value", V(f["value"]), "list", V(f["list"]));
            case NodeActionTypes.ClearList: return Loc.F("say.clearList", "list", V(f["list"]));
            case NodeActionTypes.CountList: return Loc.F("say.countList", "list", V(f["fromList"]), "name", V(f["name"]));

            case NodeActionTypes.Quest: return QuestDoes(f);
            default: return Said(a.Type, f, ActionSchemas.For(a.Type));
        }
    }

    /// <summary>A type with no sentence of its own - one this editor does not know, or a step of the game's: its name and
    /// what is in it.</summary>
    private static string Said(string type, Fields f, IEnumerable<ParamSchema> schemas)
    {
        var values = schemas.Where(s => f.Has(s.Key)).Select(s => V(f[s.Key])).ToList();
        return values.Count == 0 ? type : type + ": " + string.Join(", ", values);
    }

    private static string After(string sentence, string seconds)
        => seconds.Trim() is "" or "0" ? sentence : Loc.F("say.after", "sentence", sentence, "seconds", V(seconds));

    private static string Animate(Fields f)
    {
        string move = f[ObjectMoves.MoveParam], what = V(Target(f));
        if (move == ObjectMoves.Clear)
        {
            string cleared = f[ObjectMoves.ClearParam];
            return cleared is "" or ObjectMoves.Everything ? Loc.F("say.animate.clearAll", "what", what)
                                                           : Loc.F("say.animate.clear", "what", what, "animation", V(ParamSchema.ChoiceText(ObjectMoves.MoveParam, cleared)));
        }
        string sentence = Loc.F("say.animate", "what", what, "animation", V(f.Choice(ObjectMoves.MoveParam)));
        string? how = move switch
        {
            ObjectMoves.Grow => With(f[ObjectMoves.PercentParam], "%"),
            ObjectMoves.Lean => With(f[ObjectMoves.DegreesParam], "°"),
            ObjectMoves.Tint or ObjectMoves.Flash => f[ObjectMoves.ColorParam],
            ObjectMoves.Fade => f[ObjectMoves.ToParam],
            ObjectMoves.Enter or ObjectMoves.Leave or ObjectMoves.Jolt => f.Choice(ObjectMoves.DirectionParam),
            _ => null,
        };
        if (!string.IsNullOrWhiteSpace(how)) sentence = Loc.F("say.with", "sentence", sentence, "value", V(how));
        return Kept(sentence, !ObjectMoves.NotOnce.Contains(move), f);
    }

    private static string Camera(Fields f)
    {
        string move = f[CameraMoves.MoveParam];
        if (move == CameraMoves.Clear)
        {
            string cleared = f[CameraMoves.ClearParam];
            return cleared is "" or CameraMoves.Everything ? Loc.T("say.camera.clearAll")
                                                           : Loc.F("say.camera.clear", "movement", V(ParamSchema.ChoiceText(CameraMoves.MoveParam, cleared)));
        }
        string sentence = Loc.F("say.camera", "movement", V(f.Choice(CameraMoves.MoveParam)));
        string? how = move switch
        {
            CameraMoves.Zoom => With(f[CameraMoves.PercentParam], "%"),
            CameraMoves.Tilt => With(f[CameraMoves.DegreesParam], "°"),
            CameraMoves.Jolt => f.Choice(CameraMoves.DirectionParam),
            _ => null,
        };
        if (!string.IsNullOrWhiteSpace(how)) sentence = Loc.F("say.with", "sentence", sentence, "value", V(how));
        return Kept(sentence, true, f);
    }

    private static string With(string number, string unit) => string.IsNullOrWhiteSpace(number) ? "" : number.Trim() + unit;

    private static string Kept(string sentence, bool canBeOnce, Fields f)
        => canBeOnce && !f.On(ObjectMoves.OnceParam) ? Loc.F("say.untilCleared", "sentence", sentence) : sentence;

    private static string MusicIs(Fields f)
    {
        string does = f[MusicDo.DoParam];
        string sentence = does switch
        {
            MusicDo.Switch => Loc.F("say.music.switch", "track", V(Track(f[MusicDo.TrackParam]))),
            MusicDo.Back => Loc.T("say.music.back"),
            MusicDo.Loudness => Loc.F("say.music.loudness", "percent", V(With(f[MusicDo.LoudnessParam], "%"))),
            MusicDo.Speed => Loc.F("say.music.speed", "percent", V(With(f[MusicDo.SpeedParam], "%"))),
            MusicDo.Muffle => Loc.F("say.music.muffle", "percent", V(With(f[MusicDo.MuffleParam], "%"))),
            MusicDo.Pause => Loc.T("say.music.pause"),
            MusicDo.Continue => Loc.T("say.music.continue"),
            MusicDo.Restart => Loc.T("say.music.restart"),
            _ => Loc.T("say.music.stop"),
        };
        bool timed = does is MusicDo.Loudness or MusicDo.Speed or MusicDo.Muffle or MusicDo.Pause or MusicDo.Continue or MusicDo.Stop;
        string over = timed ? f[MusicDo.SecondsParam] : "";
        return over.Trim() is "" or "0" ? sentence : Loc.F("say.over", "sentence", sentence, "seconds", V(over));
    }

    private static string QuestDoes(Fields f)
    {
        string key = f[QuestVocabulary.OperationParam] switch
        {
            QuestVocabulary.Reset => "say.quest.reset", QuestVocabulary.CompleteTask => "say.quest.completeTask", QuestVocabulary.FailTask => "say.quest.failTask",
            QuestVocabulary.SetCounter => "say.quest.setCounter", QuestVocabulary.AddToCounter => "say.quest.addToCounter",
            QuestVocabulary.Track => "say.quest.track", QuestVocabulary.Untrack => "say.quest.untrack", _ => "say.quest.start",
        };
        return Loc.F(key, "quest", V(QuestOf(f)), "task", V(TaskOf(f)), "value", V(f[QuestVocabulary.ValueParam]));
    }

    // ── Conditions ───────────────────────────────────────────────────────

    public static string Of(NodeConditionDef c)
    {
        if (string.IsNullOrEmpty(c.Type)) return Loc.T("condition.display.empty");
        string sentence;
        if (NodeConditionTypes.IsGroup(c.Type))
        {
            var inside = c.Conditions ?? new List<NodeConditionDef>();
            bool any = c.Type == NodeConditionTypes.GroupAny;
            // "Not: A and B" would be read as "not A, and B".
            if (c.Negate && inside.Count > 1)
                return Loc.F(any ? "say.noneOf" : "say.notAllOf", "conditions", SaidEach(inside) ? Loc.JoinList(inside.Select(Of)) : V(inside.Count.ToString(CultureInfo.InvariantCulture)));
            sentence = Together(inside, any);
        }
        else sentence = Asks(c, new Fields(c.Params, ConditionSchemas.For(c.Type).ToArray()));
        return c.Negate ? Loc.F("say.not", "sentence", sentence) : sentence;
    }

    /// <summary>A few conditions as one: each of them said while there are few, and how many there are otherwise - as
    /// where one of them is a few itself, which would be read two ways.</summary>
    private static string Together(IReadOnlyList<NodeConditionDef> conditions, bool any)
    {
        if (conditions.Count == 1) return Of(conditions[0]);
        if (SaidEach(conditions))
            return any ? Loc.JoinOr(conditions.Select(Of)) : Loc.JoinAnd(conditions.Select(Of));
        return Loc.F(any ? "say.anyOf" : "say.allOf", "count", V(conditions.Count.ToString(CultureInfo.InvariantCulture)));
    }

    private static bool SaidEach(IReadOnlyList<NodeConditionDef> conditions)
        => conditions.Count is 2 or 3 && !conditions.Any(c => NodeConditionTypes.IsGroup(c.Type));

    private static string Asks(NodeConditionDef c, Fields f)
    {
        switch (c.Type)
        {
            case NodeConditionTypes.VariableCompare: return Compared(f["name"], f["comparison"], f["value"], f["valueTo"]);
            case NodeConditionTypes.VariableEquals:
            case NodeConditionTypes.GameVariableEquals: return Compared(f["name"], "equals", f["value"]);
            case NodeConditionTypes.VariableGreaterThan:
            case NodeConditionTypes.GameVariableNumberGreaterThan: return Compared(f["name"], QuestVocabulary.GreaterThan, f["value"]);
            case NodeConditionTypes.VariableGreaterOrEqual:
            case NodeConditionTypes.GameVariableNumberGreaterOrEqual: return Compared(f["name"], QuestVocabulary.GreaterOrEqual, f["value"]);
            case NodeConditionTypes.VariableLessThan:
            case NodeConditionTypes.GameVariableNumberLessThan: return Compared(f["name"], QuestVocabulary.LessThan, f["value"]);
            case NodeConditionTypes.VariableLessOrEqual:
            case NodeConditionTypes.GameVariableNumberLessOrEqual: return Compared(f["name"], QuestVocabulary.LessOrEqual, f["value"]);
            case NodeConditionTypes.VariableExists: return Loc.F("say.variableExists", "name", V(f["name"]));
            case NodeConditionTypes.VariableStartsWith: return Loc.F("say.startsWith", "name", V(f["name"]), "value", V(f["value"]));

            case NodeConditionTypes.LevelActive: return Loc.F("say.levelActive", "place", V(Place(f["level"])));
            case NodeConditionTypes.GameObjectActive:
            {
                bool seen = f["kind"] is NodeActionViewModel.CatScene or NodeActionViewModel.CatBust or NodeActionViewModel.CatNpcs or NodeActionViewModel.CatUi;
                return Loc.F(f.On(Effects.UnderParam) ? "say.anythingUnderIsOn" : seen ? "say.isShown" : "say.isOn", "what", V(Target(f)));
            }
            case NodeConditionTypes.Day: return DayIs(f);
            case NodeConditionTypes.ConversationPlayed:
                return f[DayLog.PlayedParam] switch
                {
                    DayLog.TodayOnly => Loc.F("say.playedToday", "name", V(Conversation(f))),
                    DayLog.Times => Loc.F("say.playedTimes", "name", V(Conversation(f)), "count", Amount(f)),
                    _ => Loc.F("say.played", "name", V(Conversation(f))),
                };
            case NodeConditionTypes.DailyChance: return Loc.F("say.dailyChance", "chance", V(With(f["chance"], "%")));
            case NodeConditionTypes.Random:
                return Loc.F("say.chance", "chance", V(double.TryParse(f["chance"], NumberStyles.Float, CultureInfo.InvariantCulture, out double part)
                                                       ? (part * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%" : f["chance"]));
            case NodeConditionTypes.AlwaysTrue: return Loc.T("say.always");
            case NodeConditionTypes.Weather: return Loc.F("say.weatherIs", "weather", V(f.Choice("state")));
            case NodeConditionTypes.PcWallpaperIs:
                return f[PcWallpaper.SelectParam] == PcWallpaper.Players ? Loc.T("say.wallpaper.isPlayers")
                                                                         : Loc.F("say.wallpaper.is", "wallpaper", V(WallpaperNames.Shown(f[PcWallpaper.WallpaperParam])));
            case NodeConditionTypes.PackInstalled:
                return f.Has(InstalledPack.VersionParam) ? Loc.F("say.packInstalledFrom", "pack", V(f[InstalledPack.PackParam]), "version", V(f[InstalledPack.VersionParam]))
                                                         : Loc.F("say.packInstalled", "pack", V(f[InstalledPack.PackParam]));
            case NodeConditionTypes.ListContains: return Loc.F("say.listContains", "list", V(f["list"]), "value", V(f["value"]));
            case NodeConditionTypes.ListCount: return Loc.F("say.listCount", "list", V(f["list"]), "count", Amount(f["comparison"], f["value"]));
            case NodeConditionTypes.InputKey:
            {
                string key = f["phase"] switch { "Down" => "say.key.held", "Released" => "say.key.released", "Up" => "say.key.up", _ => "say.key.pressed" };
                return Loc.F(key, "key", V(InputKeys.LabelOf(f["key"])));
            }
            case NodeConditionTypes.Timer:
                return f.On("randomize") ? Loc.F("say.timerBetween", "from", V(f["minSeconds"]), "to", V(f["maxSeconds"])) : Loc.F("say.timer", "seconds", V(f["seconds"]));
            case QuestVocabulary.StateCondition:
                return Loc.F("say.questState", "quest", V(f.Has(QuestVocabulary.TaskParam) ? TaskOf(f) : QuestOf(f)), "state", V(f.Choice(QuestVocabulary.StateParam, "questState")));
            case QuestVocabulary.CounterCondition:
                return Compared(TaskOf(f), f[QuestVocabulary.ComparisonParam], f[QuestVocabulary.ValueParam]);
            default: return Said(c.Type, f, ConditionSchemas.For(c.Type));
        }
    }

    private static string Compared(string name, string comparison, string value, string to = "")
    {
        string key = comparison switch
        {
            QuestVocabulary.GreaterThan => "say.isMore", QuestVocabulary.GreaterOrEqual => "say.isAtLeast", QuestVocabulary.LessThan => "say.isLess",
            QuestVocabulary.LessOrEqual => "say.isAtMost", VarChange.Between => "say.isBetween", VarChange.OneOf => "say.isOneOf", "exists" => "say.variableExists", _ => "say.is",
        };
        return Loc.F(key, "name", V(name), "value", V(value), "to", V(to));
    }

    /// <summary>"at least 3", as part of a sentence.</summary>
    private static string Amount(string comparison, string value)
    {
        string key = comparison switch
        {
            QuestVocabulary.GreaterThan => "say.count.more", QuestVocabulary.GreaterOrEqual or GameDay.AtLeast => "say.count.atLeast", QuestVocabulary.LessThan => "say.count.less",
            QuestVocabulary.LessOrEqual or GameDay.AtMost => "say.count.atMost", _ => "say.count.exactly",
        };
        return Loc.F(key, "count", V(value));
    }

    private static string Amount(Fields f) => Amount(f[GameDay.AmountParam], f[GameDay.CountParam]);

    private static string DayIs(Fields f)
    {
        string Ticked(string key) => Loc.JoinOr(GameDay.Ticked(f[key]).Select(o => ParamSchema.ChoiceText(key, o)));
        return f[GameDay.LookParam] switch
        {
            GameDay.Season => Loc.F("say.day.is", "day", V(Ticked(GameDay.SeasonsParam))),
            GameDay.SeasonDay => Loc.F("say.day.ofSeason", "from", V(f[GameDay.FromParam]), "to", V(f[GameDay.ToParam])),
            GameDay.Special => f[GameDay.SpecialParam] is "" or GameDay.AnySpecial ? Loc.T("say.day.special") : Loc.F("say.day.is", "day", V(f.Choice(GameDay.SpecialParam))),
            GameDay.SinceStart => Loc.F("say.day.sinceStart", "count", Amount(f)),
            GameDay.SinceConversation => Loc.F("say.day.sinceConversation", "count", Amount(f), "name", V(Conversation(f))),
            GameDay.SinceVariable => Loc.F("say.day.sinceVariable", "count", Amount(f), "name", V(f[GameDay.NameParam])),
            GameDay.Every => Loc.F("say.day.every", "count", V(f[GameDay.EveryParam]), "start", V(f[GameDay.StartParam])),
            _ => Loc.F("say.day.is", "day", V(Ticked(GameDay.DaysParam))),
        };
    }

    // ── What things are called ───────────────────────────────────────────

    private static bool IsKey(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Named(string? display, string key) => string.IsNullOrWhiteSpace(display) ? key : display!;

    private static string Character(string key)
        => Pack?.Characters.FirstOrDefault(c => IsKey(c.Key, key)) is { } c ? Named(c.ShownName, key) : key;

    /// <summary>A bust by its character and outfit: the object's name says neither in words.</summary>
    private static string Bust(string go)
    {
        foreach (var c in Pack?.Characters ?? new List<CharacterDef>())
            if (c.Outfits.FirstOrDefault(o => IsKey(o.GameObjectName, go)) is { } outfit)
                return c.Outfits.Count == 1 || IsKey(outfit.Key, c.Key) || IsKey(outfit.Key, c.ShownName) ? Named(c.ShownName, go) : Named(c.ShownName, go) + " (" + Named(outfit.Key, go) + ")";
        return go;
    }

    private static string Scene(string key) => Pack?.Scenes.FirstOrDefault(s => IsKey(s.Key, key)) is { } s ? Named(s.DisplayName, key) : key;

    private static string Place(string token) => LevelNames.Shown(token.StartsWith("self:", StringComparison.Ordinal) ? "place:" + token.Substring(5) : token);

    private static string Track(string key)
        => Pack?.Music.FirstOrDefault(m => m.Key == key) is { } m ? Named(m.DisplayName, key) : ListNames.Spaced(key);

    private static string Sound(string key) => Pack?.Sfx.FirstOrDefault(s => IsKey(s.Key, key)) is { } s ? Named(s.DisplayName, key) : key;

    private static string Effect(string key) => Pack?.Effects.FirstOrDefault(e => IsKey(e.Key, key)) is { } e ? Named(e.DisplayName, key) : LastOf(key);

    private static string SetOf(string key) => Pack?.ActionSets.FirstOrDefault(s => IsKey(s.Key, key)) is { } s ? Named(s.DisplayName, key) : key;

    private static string Conversation(Fields f)
    {
        if (string.Equals(f[DayLog.SourceParam], "vanilla", StringComparison.OrdinalIgnoreCase)) return ListNames.Spaced(LastOf(f[DayLog.ConversationParam]));
        string key = f[DayLog.DialogueParam];
        return Pack?.Dialogues.FirstOrDefault(d => IsKey(d.Key, key)) is { } d ? Named(d.DisplayName, key) : key;
    }

    private static bool IsGames(Fields f) => QuestVocabulary.Is(f[QuestVocabulary.SourceParam], QuestVocabulary.Vanilla);

    private static string QuestOf(Fields f)
    {
        string quest = f[QuestVocabulary.QuestParam];
        return IsGames(f) ? VanillaQuests.Find(quest)?.PlainTitle ?? quest : QuestReferences.QuestLabel(Pack?.Quests, false, quest);
    }

    private static string TaskOf(Fields f)
    {
        string quest = f[QuestVocabulary.QuestParam], task = f[QuestVocabulary.TaskParam];
        return task.Length == 0 ? "" : Named(QuestReferences.Task(Pack?.Quests, IsGames(f), quest, task)?.Name, task);
    }

    /// <summary>What a row with the Category boxes is aimed at.</summary>
    private static string Target(Fields f)
    {
        string target = f.Has("target") ? f["target"] : f["path"], level = f["overlayLevel"];
        switch (f["kind"])
        {
            case NodeActionViewModel.CatCharacter: return Character(target);
            case NodeActionViewModel.CatBust: return Bust(target);
            case NodeActionViewModel.CatScene: return Scene(target);
            case NodeActionViewModel.CatPlaces: return Place(target.Length > 0 ? target : level);
            case NodeActionViewModel.CatOverlay:
            case NodeActionViewModel.CatNpcs:
                return string.IsNullOrWhiteSpace(target) ? "" : level.Length == 0 ? LastOf(target) : Loc.F("say.thingInPlace", "thing", LastOf(target), "place", Place(level));
            default: return LastOf(target);
        }
    }

    /// <summary>The last step of a path, however its steps are parted.</summary>
    private static string LastOf(string path)
    {
        string p = (path ?? "").Trim().TrimEnd('/');
        int cut = Math.Max(p.LastIndexOf('/'), p.LastIndexOf('>'));
        return cut < 0 ? p : p.Substring(cut + 1).Trim();
    }

    private static string FileName(string path) => LastOf((path ?? "").Replace('\\', '/'));

    private static string Short(string text)
    {
        string line = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return line.Length <= 60 ? line : line.Substring(0, 57).TrimEnd() + "…";
    }
}
