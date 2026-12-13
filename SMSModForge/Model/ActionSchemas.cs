using System;
using System.Collections.Generic;
using System.Linq;

namespace SMSModForge.Model;

/// <summary>
/// Per-action-type parameter schemas consumed by the editor's row renderer.
/// Each key in <see cref="ByType"/> is a value from <see cref="NodeActionTypes"/>;
/// the corresponding <see cref="ParamSchema"/> array enumerates the params the
/// editor should expose (in display order).
/// <para/>
/// The runtime plugin reads params by string key from <see cref="NodeActionDef.Params"/>
/// — the schemas here only affect how the editor renders the row, never the on-disk
/// JSON. An action type with no schema (or no params) renders a bare type combo and
/// nothing else. An unknown action type falls back to <see cref="Empty"/>.
/// </summary>
public static class ActionSchemas
{
    /// <summary>Sentinel returned by <see cref="For"/> when an action type has no
    /// schema entry — keeps callers from having to null-check.</summary>
    public static readonly ParamSchema[] Empty = Array.Empty<ParamSchema>();

    /// <summary>Lookup from <see cref="NodeActionDef.Type"/> to its schema.</summary>
    public static readonly Dictionary<string, ParamSchema[]> ByType = new()
    {
        // ── Variable manipulation ──────────────────────────────────────
        [NodeActionTypes.SetVariable] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "",
                "action.setVariable.name.tip"),
            new ParamSchema("value", "param.label.value", ParamType.String, "",
                "action.setVariable.value.tip",
                emptyIsAValue: true),
        },
        [NodeActionTypes.IncrementVariable] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "",
                "action.incrementVariable.name.tip"),
            new ParamSchema("delta", "param.label.delta", ParamType.Float, "1",
                "action.incrementVariable.delta.tip"),
        },
        // Drawn by the Variable row, like the two above; listed so a rename and "where it's used" follow them.
        [NodeActionTypes.ChangeVariable] = new[]
        {
            new ParamSchema("name", "param.label.variable", ParamType.PackVarRef, "",
                "action.setVariable.name.tip"),
            new ParamSchema(Shared.VarChange.ValueParam, "param.label.value", ParamType.String, "",
                "action.setVariable.value.tip"),
            new ParamSchema(Shared.VarChange.ToParam, "param.label.value", ParamType.String, "",
                "action.setVariable.value.tip"),
        },

        // ── Actor / bust visuals ───────────────────────────────────────
        [NodeActionTypes.CharacterFocus] = new[]
        {
            new ParamSchema("focused", "param.label.focused", ParamType.Bool, "true",
                "action.setSpriteFocus.focused.tip"),
        },
        [NodeActionTypes.LeaveBust] = new[]
        {
            new ParamSchema("actor", "param.label.actor", ParamType.ActorRef, "",
                "action.leaveBust.actor.tip"),
        },

        // ── Scene-graph + signal primitives ────────────────────────────
        [NodeActionTypes.SetGameObjectActive] = new[]
        {
            new ParamSchema("path", "param.label.goPath", ParamType.GameObjectPath, "",
                "action.setGameObjectActive.path.tip"),
            new ParamSchema("active", "param.label.active", ParamType.String, "true",
                "action.setGameObjectActive.active.tip"),
        },
        // Targeting params (kind/target/overlayLevel) are supplied by the
        // shared category row, same as SetGameObjectActive — only what is
        // unique to this action is declared here.
        [NodeActionTypes.SetSprite] = new[]
        {
            new ParamSchema("sprite", "param.label.sprite", ParamType.SpriteRef, "",
                "action.setSprite.sprite.tip"),
            new ParamSchema("mask", "param.label.maskOptional", ParamType.SpriteRef, "",
                "action.setSprite.mask.tip"),
        },
        [NodeActionTypes.EmitSignal] = new[]
        {
            new ParamSchema("signal", "param.label.signal", ParamType.SignalRef, "",
                "action.emitSignal.signal.tip"),
            new ParamSchema("seconds", "param.label.delayS", ParamType.Float, "0",
                "action.emitSignal.seconds.tip"),
        },
        [NodeActionTypes.Travel] = new[]
        {
            new ParamSchema("target", "param.label.toLevel", ParamType.LevelRef, "",
                "action.travel.target.tip"),
            new ParamSchema("music", "param.label.musicKey", ParamType.MusicRef, "",
                "action.travel.music.tip"),
        },
        [NodeActionTypes.TransitionLevels] = new[]
        {
            new ParamSchema("fromLevel", "param.label.fromLevel", ParamType.LevelRef, "",
                "action.transitionLevels.fromLevel.tip"),
            new ParamSchema("toLevel", "param.label.toLevel", ParamType.LevelRef, "",
                "action.transitionLevels.toLevel.tip"),
            new ParamSchema("signal", "param.label.doneSignal", ParamType.SignalRef, "",
                "action.transitionLevels.signal.tip"),
            new ParamSchema("seconds", "param.label.totalTimeS", ParamType.Float, "1.5",
                "action.transitionLevels.seconds.tip"),
        },
        // Its target is edited in the Category + Target row (NodeActionViewModel.IsGoCategoryFamily).
        [NodeActionTypes.Animate] = Animate(),
        [NodeActionTypes.SetComponentProperty] = new[]
        {
            new ParamSchema("component", "param.label.component", ParamType.Choice, "CanvasGroup",
                "action.setComponentProperty.component.tip",
                fixedOptions: new[] { "CanvasGroup" }),
            new ParamSchema("property", "param.label.property", ParamType.Choice, "alpha",
                "action.setComponentProperty.property.tip",
                fixedOptions: new[] { "alpha", "interactable", "blocksRaycasts" }),
            new ParamSchema("value", "param.label.value", ParamType.String, "1",
                "action.setComponentProperty.value.tip",
                emptyIsAValue: true),
            new ParamSchema("seconds", "param.label.durationS", ParamType.Float, "0",
                "action.setComponentProperty.seconds.tip"),
        },

        [NodeActionTypes.PlayDialogue] = new[]
        {
            new ParamSchema("source", "param.label.source", ParamType.Choice, "pack",
                "action.playDialogue.source.tip", fixedOptions: new[] { "pack", "vanilla" }),
            new ParamSchema("dialogue", "param.label.dialogue", ParamType.DialogueRef, "",
                "action.playDialogue.dialogue.tip", shownWhen: "source", shownWhenValues: new[] { "pack" }),
            new ParamSchema("conversation", "param.label.conversation", ParamType.GameConversationRef, "",
                "action.playDialogue.conversation.tip", shownWhen: "source", shownWhenValues: new[] { "vanilla" }),
            new ParamSchema("afterName", "param.label.whenItEndsSet", ParamType.PackVarRef, "",
                "action.playDialogue.afterName.tip"),
            new ParamSchema("afterValue", "param.label.value", ParamType.String, "",
                "action.playDialogue.afterValue.tip", emptyIsAValue: true),
        },
        // ── Audio ──────────────────────────────────────────────────────
        [NodeActionTypes.Music] = new[]
        {
            new ParamSchema(Shared.MusicDo.DoParam, "param.label.do", ParamType.Choice, Shared.MusicDo.Switch,
                "action.music.do.tip", fixedOptions: Shared.MusicDo.Choices),
            new ParamSchema(Shared.MusicDo.TrackParam, "param.label.musicKey", ParamType.MusicRef, "",
                "action.music.music.tip", shownWhen: Shared.MusicDo.DoParam, shownWhenValues: new[] { Shared.MusicDo.Switch }),
            new ParamSchema(Shared.MusicDo.LoudnessParam, "param.label.loudness", ParamType.Share, Shared.MusicDo.LoudnessDefault,
                "action.music.loudness.tip", shownWhen: Shared.MusicDo.DoParam, shownWhenValues: new[] { Shared.MusicDo.Loudness }),
            new ParamSchema(Shared.MusicDo.SpeedParam, "param.label.speed", ParamType.Share, Shared.MusicDo.SpeedDefault,
                "action.music.speed.tip", shownWhen: Shared.MusicDo.DoParam, shownWhenValues: new[] { Shared.MusicDo.Speed }),
            new ParamSchema(Shared.MusicDo.MuffleParam, "param.label.muffle", ParamType.Share, Shared.MusicDo.MuffleDefault,
                "action.music.muffle.tip", shownWhen: Shared.MusicDo.DoParam, shownWhenValues: new[] { Shared.MusicDo.Muffle }),
            new ParamSchema(Shared.MusicDo.ResumeParam, "param.label.fromWhereItWas", ParamType.Bool, "true",
                "action.music.resume.tip", shownWhen: Shared.MusicDo.DoParam, shownWhenValues: new[] { Shared.MusicDo.Back }),
            new ParamSchema(Shared.MusicDo.FadeParam, "param.label.fadeOver", ParamType.String, "",
                "action.music.fade.tip", emptyIsAValue: true,
                shownWhen: Shared.MusicDo.DoParam, shownWhenValues: new[] { Shared.MusicDo.Switch, Shared.MusicDo.Back }),
            new ParamSchema(Shared.MusicDo.SecondsParam, "param.label.overSeconds", ParamType.Float, "0",
                "action.music.seconds.tip", shownWhen: Shared.MusicDo.DoParam,
                shownWhenValues: new[] { Shared.MusicDo.Loudness, Shared.MusicDo.Speed, Shared.MusicDo.Muffle, Shared.MusicDo.Pause,
                                         Shared.MusicDo.Continue, Shared.MusicDo.Stop }),
        },
        [NodeActionTypes.PlaySFX] = new[]
        {
            new ParamSchema("clip", "param.label.clip", ParamType.SfxRef, "",
                "action.playSFX.clip.tip"),
            new ParamSchema("volume", "param.label.volume", ParamType.Float, "1",
                "action.playSFX.volume.tip"),
            new ParamSchema("delay", "param.label.delayS", ParamType.Float, "0",
                "action.playSFX.delay.tip"),
        },

        // ── Flow control ───────────────────────────────────────────────
        // DeactivateAllScenes / ClearList (last has a single
        // list param). DeactivateAllScenes intentionally renders
        // no params.
        [NodeActionTypes.Wait] = new[]
        {
            new ParamSchema("seconds", "param.label.seconds", ParamType.Float, "0.5",
                "action.wait.seconds.tip"),
        },
        [NodeActionTypes.RunActionSet] = new[]
        {
            new ParamSchema(Shared.ActionSets.SetParam, "param.label.actionSet", ParamType.ActionSetRef, "",
                "action.runActionSet.set.tip"),
        },
        [NodeActionTypes.SelectPcWallpaper] = new[]
        {
            new ParamSchema(Shared.PcWallpaper.SelectParam, "param.label.select", ParamType.Choice, Shared.PcWallpaper.Named,
                "action.selectPcWallpaper.select.tip", fixedOptions: Shared.PcWallpaper.Choices),
            new ParamSchema(Shared.PcWallpaper.WallpaperParam, "param.label.wallpaper", ParamType.WallpaperRef, "",
                "action.selectPcWallpaper.wallpaper.tip", shownWhen: Shared.PcWallpaper.SelectParam,
                shownWhenValues: new[] { Shared.PcWallpaper.Named }),
        },
        [NodeActionTypes.CameraControls] = CameraControls(),
        [NodeActionTypes.PlayEffect] = new[]
        {
            new ParamSchema(Shared.Effects.EffectParam, "param.label.effect", ParamType.EffectRef, "",
                "action.playEffect.effect.tip"),
            new ParamSchema(Shared.Effects.XField, "param.label.atX", ParamType.String, "",
                "action.playEffect.x.tip"),
            new ParamSchema(Shared.Effects.YField, "param.label.atY", ParamType.String, "",
                "action.playEffect.y.tip"),
        },
        [NodeActionTypes.StopEffect] = new[]
        {
            new ParamSchema(Shared.Effects.EffectParam, "param.label.effect", ParamType.EffectRef, "",
                "action.stopEffect.effect.tip"),
        },
        [NodeActionTypes.Transitions] = new[]
        {
            new ParamSchema(Shared.Transitions.StyleParam, "param.label.transition", ParamType.Choice,
                Shared.Transitions.FadeToBlack, "action.transitions.style.tip",
                fixedOptions: Shared.Transitions.Styles),
            new ParamSchema(Shared.Transitions.SecondsParam, "param.label.onScreenS", ParamType.Float,
                "2", "action.transitions.seconds.tip",
                shownWhen: Shared.Transitions.StyleParam, shownWhenValues: Shared.Transitions.Timed),
            new ParamSchema(Shared.Transitions.TextParam, "param.label.screenText", ParamType.String,
                Shared.Transitions.DefaultText, "action.transitions.text.tip",
                shownWhen: Shared.Transitions.StyleParam, shownWhenValues: new[] { Shared.Transitions.TextScreen }),
        },

        // ── List + variable helpers ────────────────────────────────────
        [NodeActionTypes.PickRandomFromList] = new[]
        {
            new ParamSchema("source", "param.label.source", ParamType.String, "",
                "action.pickRandomFromList.source.tip"),
            new ParamSchema("excluding", "param.label.excluding", ParamType.String, "",
                "action.pickRandomFromList.excluding.tip"),
            new ParamSchema("target", "param.label.target", ParamType.PackVarRef, "",
                "action.pickRandomFromList.target.tip"),
            new ParamSchema("fallback", "param.label.ifNoneLeft", ParamType.String, "",
                "action.pickRandomFromList.fallback.tip"),
        },
        [NodeActionTypes.AddToList] = new[]
        {
            new ParamSchema("list", "param.label.list", ParamType.ListVarRef, "",
                "action.addToList.list.tip"),
            new ParamSchema("value", "param.label.value", ParamType.String, "",
                "action.addToList.value.tip"),
            new ParamSchema("unique", "param.label.onlyIfAbsent", ParamType.Bool, "false",
                "action.addToList.unique.tip"),
        },
        [NodeActionTypes.RemoveFromList] = new[]
        {
            new ParamSchema("list", "param.label.list", ParamType.ListVarRef, "", ""),
            new ParamSchema("value", "param.label.value", ParamType.String, "",
                "action.removeFromList.value.tip"),
        },
        [NodeActionTypes.ClearList] = new[]
        {
            new ParamSchema("list", "param.label.list", ParamType.ListVarRef, "",
                "action.clearList.list.tip"),
        },
        // DiceRoll renders its own branch editor (chance + nested action per
        // branch) instead of schema-driven param rows.
        [NodeActionTypes.DiceRoll] = Empty,

        [NodeActionTypes.CountList] = new[]
        {
            new ParamSchema("fromList", "param.label.fromList", ParamType.ListVarRef, "",
                "action.countList.fromList.tip"),
            new ParamSchema("name", "param.label.target", ParamType.PackVarRef, "",
                "action.countList.name.tip"),
        },

        // ── Weather ────────────────────────────────────────────────────
        [NodeActionTypes.SetWeather] = new[]
        {
            new ParamSchema("weather", "param.label.weather", ParamType.Choice, "Rain",
                "action.setWeather.weather.tip",
                new[] { "Rain", "Snow", "Clear" }),
        },

        // ── Scenes ─────────────────────────────────────────────────────
        [NodeActionTypes.ActivateScene] = new[]
        {
            new ParamSchema("scene", "param.label.scene", ParamType.SceneRef, "",
                "action.activateScene.scene.tip"),
        },
        [NodeActionTypes.DeactivateAllScenes] = Empty,
        // No params: it's a hand-off, not a setting. See NodeActionTypes.LeaveUiFaded.
        [NodeActionTypes.LeaveUiFaded] = Empty,
    };

    /// <summary>Returns the schema for <paramref name="actionType"/>, or
    /// <see cref="Empty"/> when the type is unknown or has no params.</summary>
    public static ParamSchema[] For(string actionType)
        => actionType != null && ByType.TryGetValue(actionType, out var schema)
            ? schema
            : Empty;

    /// <summary>The Camera controls action: each movement's own fields, then how long, then what is past the edges.</summary>
    private static ParamSchema[] Animate()
    {
        const string move = Shared.ObjectMoves.MoveParam, once = Shared.ObjectMoves.OnceParam;
        string[] all(params string[][] kinds) => kinds.SelectMany(k => k).ToArray();
        string[] lasting = Shared.ObjectMoves.Lasting, counted = Shared.ObjectMoves.Counted, turning = Shared.ObjectMoves.Turning;
        string[] there = all(Shared.ObjectMoves.Held, Shared.ObjectMoves.OnTheObject);
        ParamSchema Of(string key, string label, ParamType type, string starts, string tip, string[] shown, string[]? options = null, bool empty = false)
            => new(key, label, type, starts, tip, fixedOptions: options, emptyIsAValue: empty, shownWhen: move, shownWhenValues: shown);
        string[] only(params string[] moves) => moves;
        return new[]
        {
            new ParamSchema(move, "param.label.animation", ParamType.Choice, Shared.ObjectMoves.Tremble, "action.animate.animation.tip", fixedOptions: Shared.ObjectMoves.Moves),
            Of(Shared.ObjectMoves.ClearParam, "param.label.clear", ParamType.Choice, Shared.ObjectMoves.Everything, "action.animate.clear.tip", only(Shared.ObjectMoves.Clear), Shared.ObjectMoves.Clearable),
            Of(Shared.ObjectMoves.XParam, "param.label.x", ParamType.Float, "0", "action.animate.x.tip", only(Shared.ObjectMoves.Move)),
            Of(Shared.ObjectMoves.YParam, "param.label.y", ParamType.Float, "0", "action.animate.y.tip", only(Shared.ObjectMoves.Move)),
            Of(Shared.ObjectMoves.RelativeParam, "param.label.relative", ParamType.Bool, "false", "action.animate.relative.tip", only(Shared.ObjectMoves.Move)),
            // Text, not Float: empty is "leave this one as it is", which a number field would turn into 0.
            Of(Shared.ObjectMoves.PlaceXParam, "param.label.x", ParamType.String, "", "action.animate.placeX.tip", only(Shared.ObjectMoves.Place), empty: true),
            Of(Shared.ObjectMoves.PlaceYParam, "param.label.y", ParamType.String, "", "action.animate.placeY.tip", only(Shared.ObjectMoves.Place), empty: true),
            Of(Shared.ObjectMoves.ScaleParam, "param.label.scale", ParamType.String, "", "action.animate.scale.tip", only(Shared.ObjectMoves.Place), empty: true),
            Of(Shared.ObjectMoves.ToParam, "param.label.toOpacity", ParamType.Float, Shared.ObjectMoves.ToDefault, "action.animate.to.tip", only(Shared.ObjectMoves.Fade)),
            Of(Shared.ObjectMoves.DegreesParam, "param.label.degrees", ParamType.Float, Shared.ObjectMoves.DegreesDefault, "action.animate.degrees.tip", only(Shared.ObjectMoves.Lean)),
            Of(Shared.ObjectMoves.PercentParam, "param.label.sizePercent", ParamType.Share, Shared.ObjectMoves.PercentDefault, "action.animate.percent.tip", only(Shared.ObjectMoves.Grow)),
            Of(Shared.ObjectMoves.WideParam, "param.label.widePercent", ParamType.Share, Shared.ObjectMoves.WideDefault, "action.animate.wide.tip", only(Shared.ObjectMoves.Stretch)),
            Of(Shared.ObjectMoves.HighParam, "param.label.highPercent", ParamType.Share, Shared.ObjectMoves.HighDefault, "action.animate.high.tip", only(Shared.ObjectMoves.Stretch)),
            Of(Shared.ObjectMoves.ColorParam, "param.label.color", ParamType.Color, Shared.ObjectMoves.ColorDefault, "action.animate.color.tip", only(Shared.ObjectMoves.Tint, Shared.ObjectMoves.Flash)),
            Of(Shared.ObjectMoves.WayParam, "param.label.way", ParamType.Choice, Shared.CameraMoves.Clockwise, "", turning, Shared.ObjectMoves.Ways),
            Of(Shared.ObjectMoves.DirectionParam, "param.label.direction", ParamType.Choice, Shared.ObjectMoves.Left, "action.animate.direction.tip",
                only(Shared.ObjectMoves.Jolt, Shared.ObjectMoves.Leave, Shared.ObjectMoves.Enter), Shared.ObjectMoves.Directions),
            Of(Shared.ObjectMoves.FlipParam, "param.label.flip", ParamType.Choice, Shared.CameraMoves.LeftRight, "", only(Shared.ObjectMoves.Flip), Shared.ObjectMoves.Flips),
            Of(Shared.ObjectMoves.AroundParam, "param.label.around", ParamType.Choice, Shared.ObjectMoves.Suits, "action.animate.around.tip", Shared.ObjectMoves.HasAround, Shared.ObjectMoves.Arounds),
            Of(Shared.ObjectMoves.StrengthParam, "param.label.strength", ParamType.Share, Shared.CameraMoves.StrengthDefault, "action.camera.strength.tip", all(lasting, counted)),
            Of(Shared.ObjectMoves.SpeedParam, "param.label.speed", ParamType.Share, Shared.CameraMoves.SpeedDefault, "action.camera.speed.tip", all(lasting, counted)),
            Of(Shared.ObjectMoves.RoundParam, "param.label.round", ParamType.Float, Shared.ObjectMoves.RoundDefault, "action.camera.round.tip", turning),
            Of(Shared.ObjectMoves.ChildrenParam, "param.label.allInIt", ParamType.Bool, "true", "action.animate.children.tip", Shared.ObjectMoves.HasChildren),
            Of(Shared.ObjectMoves.BackParam, "param.label.putBack", ParamType.Bool, "true", "action.animate.back.tip", only(Shared.ObjectMoves.Clear)),
            Of(Shared.ObjectMoves.SecondsParam, "param.label.overSeconds", ParamType.Float, Shared.ObjectMoves.SecondsDefault, "action.camera.seconds.tip", all(there, only(Shared.ObjectMoves.Clear))),
            Of(once, "param.label.once", ParamType.Bool, "true", "action.animate.once.tip", Shared.ObjectMoves.Moves.Except(Shared.ObjectMoves.NotOnce).ToArray()),
            Of(Shared.ObjectMoves.LastsParam, "param.label.lasts", ParamType.Float, "", "action.camera.lasts.tip", lasting).And(once, "true"),
            Of(Shared.ObjectMoves.TimesParam, "param.label.times", ParamType.Int, Shared.ObjectMoves.TimesDefault, "action.camera.times.tip", all(counted, turning)).And(once, "true"),
            Of(Shared.ObjectMoves.StaysParam, "param.label.stays", ParamType.Float, Shared.ObjectMoves.StaysDefault, "action.camera.stays.tip", there.Except(Shared.ObjectMoves.NotOnce).ToArray()).And(once, "true"),
        };
    }

    private static ParamSchema[] CameraControls()
    {
        const string move = Shared.CameraMoves.MoveParam, once = Shared.CameraMoves.OnceParam;
        string[] shown(params string[][] kinds) => kinds.SelectMany(k => k).ToArray();
        string[] lasting = Shared.CameraMoves.Lasting, held = Shared.CameraMoves.Held;
        string[] counted = Shared.CameraMoves.Counted.Where(m => m != Shared.CameraMoves.Turn).ToArray();
        return new[]
        {
            new ParamSchema(move, "param.label.movement", ParamType.Choice, Shared.CameraMoves.Shake, "action.camera.move.tip", fixedOptions: Shared.CameraMoves.Moves),
            new ParamSchema(Shared.CameraMoves.ClearParam, "param.label.clear", ParamType.Choice, Shared.CameraMoves.Everything, "action.camera.clear.tip",
                fixedOptions: Shared.CameraMoves.Clearable, shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Clear }),
            new ParamSchema(Shared.CameraMoves.PercentParam, "param.label.sizePercent", ParamType.Share, Shared.CameraMoves.PercentDefault, "action.camera.percent.tip",
                shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Zoom }),
            new ParamSchema(Shared.CameraMoves.SpotXParam, "param.label.spotX", ParamType.Share, Shared.CameraMoves.SpotDefault, "action.camera.spotX.tip",
                shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Zoom }),
            new ParamSchema(Shared.CameraMoves.SpotYParam, "param.label.spotY", ParamType.Share, Shared.CameraMoves.SpotDefault, "action.camera.spotY.tip",
                shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Zoom }),
            new ParamSchema(Shared.CameraMoves.XParam, "param.label.rightPercent", ParamType.Float, Shared.CameraMoves.XDefault, "action.camera.x.tip",
                shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Slide }),
            new ParamSchema(Shared.CameraMoves.YParam, "param.label.upPercent", ParamType.Float, Shared.CameraMoves.YDefault, "action.camera.y.tip",
                shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Slide }),
            new ParamSchema(Shared.CameraMoves.DegreesParam, "param.label.degrees", ParamType.Float, Shared.CameraMoves.DegreesDefault, "action.camera.degrees.tip",
                shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Tilt }),
            new ParamSchema(Shared.CameraMoves.WayParam, "param.label.way", ParamType.Choice, Shared.CameraMoves.Clockwise, "",
                fixedOptions: Shared.CameraMoves.Ways, shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Turn }),
            new ParamSchema(Shared.CameraMoves.DirectionParam, "param.label.direction", ParamType.Choice, Shared.CameraMoves.Down, "action.camera.direction.tip",
                fixedOptions: Shared.CameraMoves.Directions, shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Jolt }),
            new ParamSchema(Shared.CameraMoves.FlipParam, "param.label.flip", ParamType.Choice, Shared.CameraMoves.LeftRight, "",
                fixedOptions: Shared.CameraMoves.Flips, shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Flip }),
            new ParamSchema(Shared.CameraMoves.BarsParam, "param.label.barHeight", ParamType.Share, Shared.CameraMoves.BarsDefault, "action.camera.bars.tip",
                shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Bars }),
            new ParamSchema(Shared.CameraMoves.StrengthParam, "param.label.strength", ParamType.Share, Shared.CameraMoves.StrengthDefault, "action.camera.strength.tip",
                shownWhen: move, shownWhenValues: shown(lasting, counted)),
            new ParamSchema(Shared.CameraMoves.SpeedParam, "param.label.speed", ParamType.Share, Shared.CameraMoves.SpeedDefault, "action.camera.speed.tip",
                shownWhen: move, shownWhenValues: shown(lasting, counted)),
            new ParamSchema(Shared.CameraMoves.RoundParam, "param.label.round", ParamType.Float, Shared.CameraMoves.RoundDefault, "action.camera.round.tip",
                shownWhen: move, shownWhenValues: new[] { Shared.CameraMoves.Turn }),
            new ParamSchema(Shared.CameraMoves.SecondsParam, "param.label.overSeconds", ParamType.Float, Shared.CameraMoves.SecondsDefault, "action.camera.seconds.tip",
                shownWhen: move, shownWhenValues: shown(held, new[] { Shared.CameraMoves.Clear })),
            new ParamSchema(once, "param.label.once", ParamType.Bool, "true", "action.camera.once.tip",
                shownWhen: move, shownWhenValues: Shared.CameraMoves.Moves.Where(m => m != Shared.CameraMoves.Clear).ToArray()),
            new ParamSchema(Shared.CameraMoves.LastsParam, "param.label.lasts", ParamType.Float, "", "action.camera.lasts.tip",
                shownWhen: move, shownWhenValues: lasting).And(once, "true"),
            new ParamSchema(Shared.CameraMoves.TimesParam, "param.label.times", ParamType.Int, Shared.CameraMoves.TimesDefault, "action.camera.times.tip",
                shownWhen: move, shownWhenValues: Shared.CameraMoves.Counted).And(once, "true"),
            new ParamSchema(Shared.CameraMoves.StaysParam, "param.label.stays", ParamType.Float, Shared.CameraMoves.StaysDefault, "action.camera.stays.tip",
                shownWhen: move, shownWhenValues: held).And(once, "true"),
            new ParamSchema(Shared.CameraMoves.EdgesParam, "param.label.hideEdges", ParamType.Bool, "true", "action.camera.hideEdges.tip",
                shownWhen: move, shownWhenValues: Shared.CameraMoves.HasEdges),
        };
    }
}
