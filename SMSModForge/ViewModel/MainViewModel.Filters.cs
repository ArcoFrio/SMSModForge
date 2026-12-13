using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.ViewModel;

/// <summary>
/// Every list's filters beside its search (2.0.0, Arco's visual round, G10): what each kind of record is told apart
/// by. The words a value is shown in are the ones the record's own page shows it in - a variable's type as its Type
/// box, an effect's template as the FX picker names it - so a filter reads like the field it filters by.
/// </summary>
public sealed partial class MainViewModel
{
    private void AddListFilters()
    {
        string Yes(bool on, string key) => key + (on ? ".yes" : ".no");

        // Characters: how each is spoken of - the game's characters and the player as the game speaks of them
        // (their own field is never set: "Not chosen yet" counted all 119 of them).
        CharacterTreeFilter.AddFacet(new FilterFacet("listFilter.pronouns",
            FilterFacet.One(r => ((CharacterViewModel)r).Model.EffectivePronouns.ToString()),
            v => Enum.TryParse<Pronouns>(v, out var p) && p != Pronouns.Unset
                ? Loc.T("characters.pronouns." + p.ToString().ToLowerInvariant())
                : Loc.T("characters.pronouns.missing"),
            order: Enum.GetNames<Pronouns>().Skip(1).Append(nameof(Pronouns.Unset)).ToList()));

        // NPCs: what each has besides its picture.
        NpcTree.Filter.AddFacet(new FilterFacet("listFilter.npcHas", r =>
        {
            var n = ((NpcViewModel)r).Model;
            var has = new List<string>();
            if (!string.IsNullOrWhiteSpace(n.Blink.Sprite)) has.Add("blink");
            if (n.Shadow.Enabled) has.Add("shadow");
            if (n.Reflection.Enabled) has.Add("reflection");
            if (n.Wet.Enabled) has.Add("wet");
            return has;
        }, v => Loc.T("listFilter.npcHas." + v), order: new[] { "blink", "shadow", "reflection", "wet" }));

        // Places: their weather.
        PlaceTree.Filter.AddFacet(new FilterFacet("listFilter.weather",
            FilterFacet.One(r => ((PlaceViewModel)r).Model.WeatherType.ToString()),
            EnumWords<WeatherType>, order: Enum.GetNames<WeatherType>()));

        // Dialogues: who speaks in them, with their faces.
        DialogueTree.Filter.AddFacet(new FilterFacet("listFilter.speakers",
            r => View.DialogueBusts.Speakers(((DialogueViewModel)r).Model).Select(s => s.Actor),
            View.Converters.CapitalizedConverter.Of, faces: true));

        // Scenes: what plays as they appear.
        SceneTree.Filter.AddFacet(new FilterFacet("listFilter.sceneSound",
            FilterFacet.One(r => ((SceneViewModel)r).Model.SoundClip is { Length: > 0 } clip ? clip : "mode:" + ((SceneViewModel)r).Model.Sound),
            v => v.StartsWith("mode:", StringComparison.Ordinal)
                ? Loc.T("scenes.sound.note." + (v == "mode:" + nameof(SceneSoundMode.None) ? "own" : v.Substring(5).ToLowerInvariant()))
                : v));

        // Music: the game's track each plays in place of.
        MusicTree.Filter.AddFacet(new FilterFacet("listFilter.musicReplaces",
            r => new[] { ((MusicViewModel)r).Model.Replaces ?? "" },
            v => ReplaceOptions.FirstOrDefault(o => string.Equals(o.Name, v, StringComparison.OrdinalIgnoreCase))?.Label ?? v,
            order: new[] { "" }));
        MusicTree.Filter.AddFacet(new FilterFacet("listFilter.wallpaperIs",
            FilterFacet.One(r => ((MusicViewModel)r).ChangesGame ? "games" : "own"),
            v => Loc.T("listFilter.wallpaperIs." + v), order: new[] { "own", "games" }));

        // SFX: on words in a line, or only when an action plays it.
        SfxTree.Filter.AddFacet(new FilterFacet("listFilter.sfxPlays",
            FilterFacet.One(r => ((SfxViewModel)r).ChangesGame ? null : ((SfxViewModel)r).Model.TextPatterns is { Count: > 0 } ? "words" : "action"),
            v => Loc.T("listFilter.sfxPlays." + v), order: new[] { "words", "action" }));

        // Wallpapers: always there, or once their conditions pass.
        WallpaperTree.Filter.AddFacet(new FilterFacet("listFilter.wallpaperShows",
            FilterFacet.One(r => ((WallpaperViewModel)r).Model is { } w && (w.UnlockConditions.Count > 0 || w.UnlockCondition != null) ? "conditions" : "always"),
            v => Loc.T("listFilter.wallpaperShows." + v), order: new[] { "always", "conditions" }));
        WallpaperTree.Filter.AddFacet(new FilterFacet("listFilter.wallpaperIs",
            FilterFacet.One(r => ((WallpaperViewModel)r).ChangesGame ? "games" : "own"),
            v => Loc.T("listFilter.wallpaperIs." + v), order: new[] { "own", "games" }));

        SfxTree.Filter.AddFacet(new FilterFacet("listFilter.wallpaperIs",
            FilterFacet.One(r => ((SfxViewModel)r).ChangesGame ? "games" : "own"),
            v => Loc.T("listFilter.wallpaperIs." + v), order: new[] { "own", "games" }));

        // FX: what each starts as, and when it plays.
        EffectTree.Filter.AddFacet(new FilterFacet("fx.template",
            FilterFacet.One(r => ((EffectViewModel)r).Model.Template),
            v => FX.Find(v) is { } t ? Loc.T("fx.template." + t.Name) : v,
            order: FX.Catalog.Select(t => t.Id).ToList()));
        EffectTree.Filter.AddFacet(new FilterFacet("fx.playWhen",
            FilterFacet.One(r => ((EffectViewModel)r).Model.PlayWhen),
            v => Loc.T("fx.playWhen." + v), order: FX.PlayWhens.ToList()));

        // Quests: whether their conditions start them.
        QuestTree.Filter.AddFacet(new FilterFacet("listFilter.questStarts",
            FilterFacet.One(r => ((QuestViewModel)r).Model.StartConditions.Count > 0 ? "conditions" : "action"),
            v => Loc.T("listFilter.questStarts." + v), order: new[] { "conditions", "action" }));

        // Variables: their type, and whether the save keeps them.
        VariableTree.Filter.AddFacet(new FilterFacet("listFilter.variableType",
            FilterFacet.One(r => ((PackVariableViewModel)r).Model.Type.ToString()),
            v => v, order: Enum.GetNames<PackVariableType>()));
        VariableTree.Filter.AddFacet(new FilterFacet("listFilter.variableKept",
            FilterFacet.One(r => Yes(((PackVariableViewModel)r).Model.Persisted, "kept")),
            v => Loc.T("listFilter.variableKept." + v), order: new[] { "kept.yes", "kept.no" }));

        // Integration: when each rule runs, and how it is written.
        IntegrationTree.Filter.AddFacet(new FilterFacet("listFilter.ruleTrigger",
            FilterFacet.One(r => ((UpdateRuleViewModel)r).Model.TriggerMode.ToString()),
            v => Loc.T("enum." + nameof(UpdateRuleTriggerMode) + "." + v), order: Enum.GetNames<UpdateRuleTriggerMode>()));
        IntegrationTree.Filter.AddFacet(new FilterFacet("listFilter.ruleWritten",
            FilterFacet.One(r => ((UpdateRuleViewModel)r).Model.CodeMode ? "code" : "blocks"),
            v => Loc.T("listFilter.ruleWritten." + v), order: new[] { "blocks", "code" }));
    }

    /// <summary>A choice's words as its dropdown shows them (<see cref="EnumTextConverter"/>): for the enums that have
    /// words of their own; a variable's type and a rule's trigger mode are shown by their names.</summary>
    private static string EnumWords<T>(string value) where T : struct, Enum
        => Enum.TryParse<T>(value, out var e) ? Loc.T(EnumTextConverter.KeyOf(e)) : value;

    /// <summary>Every language key the filters show, for the language checks.</summary>
    internal static IEnumerable<string> ListFilterKeys()
    {
        yield return "listFilter.pronouns";
        yield return "listFilter.npcHas";
        foreach (var v in new[] { "blink", "shadow", "reflection", "wet" }) yield return "listFilter.npcHas." + v;
        yield return "listFilter.weather";
        yield return "listFilter.speakers";
        yield return "listFilter.sceneSound";
        yield return "listFilter.musicReplaces";
        yield return "listFilter.sfxPlays";
        foreach (var v in new[] { "words", "action" }) yield return "listFilter.sfxPlays." + v;
        yield return "listFilter.wallpaperShows";
        foreach (var v in new[] { "always", "conditions" }) yield return "listFilter.wallpaperShows." + v;
        yield return "listFilter.wallpaperIs";
        foreach (var v in new[] { "own", "games" }) yield return "listFilter.wallpaperIs." + v;
        yield return "listFilter.questStarts";
        foreach (var v in new[] { "conditions", "action" }) yield return "listFilter.questStarts." + v;
        yield return "listFilter.variableType";
        yield return "listFilter.variableKept";
        foreach (var v in new[] { "kept.yes", "kept.no" }) yield return "listFilter.variableKept." + v;
        yield return "listFilter.ruleTrigger";
        yield return "listFilter.ruleWritten";
        foreach (var v in new[] { "blocks", "code" }) yield return "listFilter.ruleWritten." + v;
    }
}
