using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using FX = SMSModForge.Shared.Effects;
using Show = SMSModForge.Shared.SceneShow;

namespace SMSModForge.ViewModel;

/// <summary>One choice in a scene's Sound or Effect box: what is stored, its name, a note beside it, its heading.</summary>
public sealed record SceneShowOption(string Value, string Label, string Note, string Group) : ISearchText
{
    public override string ToString() => Label;
    public string SearchText => Label + "\n" + Note;
}

/// <summary>
/// What a scene's Sound and Effect boxes offer (2026-12-08, the author: "grouped with comments"): first what the
/// game's scenes do as they appear, then more of the game's, then the pack's own. See
/// <see cref="Shared.SceneShow"/> for what each does in the game.
/// </summary>
public static class SceneShowOptions
{
    public const string ModeToken = "mode:", ClipToken = "clip:";

    /// <summary>
    /// The game's sounds worth offering, each with what it is: those its scenes, photos and conversations play
    /// (counted in the game's dialogues and its 6_Effects triggers). Any other of the game's sounds can still be
    /// played by a Play SFX action by its name.
    /// </summary>
    // English on purpose: the game's own clip names, which a pack stores and the game finds them by.
    public static readonly (string Name, string NoteKey)[] GameSounds =
    {
        ("kiss1", "scenes.sound.note.kiss1"),
        ("kiss2", "scenes.sound.note.kiss2"),
        (Show.CameraClip, "scenes.sound.note.camera"),
        ("door-knock", "scenes.sound.note.knock"),
        ("Door Open", "scenes.sound.note.doorOpen"),
        ("Door Close", "scenes.sound.note.doorClose"),
        ("Slaps In The Face 5", "scenes.sound.note.slap"),
        ("Gong Hit", "scenes.sound.note.gong"),
        ("Magical Poof", "scenes.sound.note.poof"),
        ("Bright Magic Ring", "scenes.sound.note.magicRing"),
        ("Video Game Success", "scenes.sound.note.success"),
        ("Phone Ringtone 5 1", "scenes.sound.note.ringtone"),
        ("Mobile Phone Incoming Call Vibration", "scenes.sound.note.vibration"),
        ("SplashWater SS016901", "scenes.sound.note.splash"),
        ("Pistol Gun Shot", "scenes.sound.note.gunshot"),
        ("CarCrash HI010201", "scenes.sound.note.carCrash"),
    };

    /// <summary>The game's effects worth offering on a scene, after the scenes' own flashes: those that read as a
    /// moment rather than as weather.</summary>
    public static readonly string[] GameEffects =
    {
        FX.VanillaPrefix + "heartShower", FX.VanillaPrefix + "loveHeart", FX.VanillaPrefix + "sparkleRing",
        FX.VanillaPrefix + "giftHearts", FX.VanillaPrefix + "magicPoof", FX.VanillaPrefix + "paperBurst",
        FX.VanillaPrefix + "fireworks",
    };

    /// <summary>The signal a scene raises by itself: the prototype's "kiss" for one of the pack's own, the game's
    /// scene's own (null when it raises none).</summary>
    public static string? OwnSignal(SceneViewModel scene)
    {
        if (!scene.IsGameScene) return Show.Kiss;
        string? s = scene.Game?.Signal;
        return s == Show.Kiss || s == Show.Flash ? s : null;
    }

    public static IList<SceneShowOption> Sounds(SceneViewModel? scene, IEnumerable<string> packSounds)
    {
        var list = new List<SceneShowOption>();
        string scenes = Loc.T("scenes.sound.group.scenes"), game = Loc.T("scenes.sound.group.game"), pack = OptionGroups.ThisPack;
        if (scene?.IsGameScene == true)
            list.Add(new SceneShowOption(ModeToken + SceneSoundMode.None, scene.GameSoundLabel, Loc.T("scenes.sound.note.own"), scenes));
        list.Add(new SceneShowOption(ModeToken + SceneSoundMode.Kiss, Loc.T("scenes.game.sound.kiss"), Loc.T("scenes.sound.note.kiss"), scenes));
        list.Add(new SceneShowOption(ModeToken + SceneSoundMode.Flash, Loc.T("scenes.game.sound.flash"), Loc.T("scenes.sound.note.flash"), scenes));
        list.Add(new SceneShowOption(ModeToken + SceneSoundMode.Silent, Loc.T("scenes.game.sound.silent"), Loc.T("scenes.sound.note.silent"), scenes));
        var own = packSounds.ToList();
        foreach (var (name, note) in GameSounds)
            if (!own.Contains(name, StringComparer.OrdinalIgnoreCase))
                list.Add(new SceneShowOption(ClipToken + name, name, Loc.T(note), game));
        foreach (var key in own)
            list.Add(new SceneShowOption(ClipToken + key, key, "", pack));
        // A sound picked before that is in none of the lists (typed into the pack by hand, or one of the pack's
        // since renamed) still shows as what it is.
        string? clip = scene?.Model.SoundClip;
        if (!string.IsNullOrEmpty(clip) && !list.Any(o => o.Value == ClipToken + clip))
            list.Add(new SceneShowOption(ClipToken + clip, clip, Loc.T("scenes.sound.note.unknown"), game));
        return list;
    }

    public static IList<SceneShowOption> Effects(SceneViewModel? scene, IEnumerable<EffectDef> packEffects)
    {
        var list = new List<SceneShowOption>();
        string scenes = Loc.T("scenes.effect.group.scenes"), game = Loc.T("scenes.effect.group.game"), pack = OptionGroups.ThisPack;
        list.Add(new SceneShowOption(FX.PinkFlash, Loc.T("fx.template.pinkFlash"), Loc.T("scenes.effect.note.pink"), scenes));
        list.Add(new SceneShowOption(FX.CameraFlash, Loc.T("fx.template.cameraFlash"), Loc.T("scenes.effect.note.camera"), scenes));
        list.Add(new SceneShowOption("", Loc.T("scenes.effect.none"), Loc.T("scenes.effect.note.none"), scenes));
        foreach (var id in GameEffects)
        {
            var t = FX.Find(id);
            if (t == null) continue;
            list.Add(new SceneShowOption(id, Loc.T("fx.template." + t.Name), Loc.T("fx.template." + t.Name + ".tip"), game));
        }
        foreach (var e in packEffects.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(e.Key)) continue;
            var t = FX.Find(e.Template);
            if (e.ChangesGame && t is { CanChangeGames: true }) continue;   // the game plays it
            string label = ListNames.Of(e.DisplayName, e.Key);
            list.Add(new SceneShowOption(e.Key, label, t != null ? Loc.T("fx.template." + t.Name) : "", pack));
        }
        string? chosen = scene?.Model.Effect;
        if (!string.IsNullOrEmpty(chosen) && !list.Any(o => o.Value == chosen))
        {
            var t = FX.Find(chosen);
            list.Add(t != null
                ? new SceneShowOption(chosen, Loc.T("fx.template." + t.Name), Loc.T("fx.template." + t.Name + ".tip"), game)
                : new SceneShowOption(chosen, chosen, Loc.T("scenes.effect.note.unknown"), pack));
        }
        return list;
    }
}
