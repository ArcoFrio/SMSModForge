using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Localization;
using SMSModForge.Model;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;
using FX = SMSModForge.Shared.Effects;

namespace SMSModForge.Tests;

/// <summary>
/// The game's own effects on the FX tab (2.0.0, Arco's visual round 2: "Is the tab also capable of editing vanilla effects?
/// If not, please make it so"): what the list holds, and what the pack's checks say of the effects it makes.
/// </summary>
public sealed class GameEffectListTests
{
    /// <summary>A template whose object the game has not got plays nothing in a player's game: "Drip" named an object of our own
    /// in-game test pack from 1.10.0 until 2.0.0, and worked only in the test copy.</summary>
    [Fact]
    public void EveryTemplateOfTheGamesIsSomethingTheGameHas()
    {
        var all = VanillaEffects.All.Select(e => e.Path).ToList();
        Assert.True(all.Count > 300, all.Count + " effects");
        // A template's object holds systems of the game's: it is one of the list's, or holds some of them (the weather's roots).
        bool Has(string path) => all.Any(p => p == path || p.StartsWith(path + "/", StringComparison.Ordinal) || path.StartsWith(p + "/", StringComparison.Ordinal));
        var missing = FX.Catalog.Where(t => t.IsVanilla && t.Kind == FX.Kind.Particles && !Has(t.GamePath)).Select(t => t.Id).ToList();
        Assert.Empty(missing);
        Assert.False(Has("2_Bust_Manager/SuiteBeaDay/MBase1/Wet"), "what Drip named until 2.0.0");
    }

    private static GameEffectList List(List<EffectViewModel> effects, Action<EffectViewModel>? goTo = null, Action<GameEffectRow>? change = null, Action? showing = null)
        => new(() => effects, goTo ?? (_ => { }), change ?? (_ => { }), showing ?? (() => { }));

    [Fact]
    public void EveryOneHasItsWordsAndItsPlace()
    {
        var list = List(new());
        list.Refresh();
        // Every one of the data's, and the changeable ones that are no particles: the two flashes and the two kinds of points.
        Assert.Equal(VanillaEffects.All.Count + 4, list.Rows.Count);
        Assert.Equal(list.Rows.Count, list.Rows.Select(r => r.TemplateId).Distinct().Count());
        Assert.Equal(list.Rows.Count, list.Rows.Select(r => r.NameAndPlace).Distinct().Count());
        foreach (var r in list.Rows)
        {
            Assert.DoesNotContain("fx.", r.NameAndPlace);   // a key with no text shows as itself
            Assert.DoesNotContain("_", r.Where);            // an object's name where a place's should be
            Assert.True(FX.Find(r.TemplateId)!.CanChangeGames, r.TemplateId);
            Assert.Equal(r.Path, FX.Find(r.TemplateId)!.GamePath);
        }
        Assert.Contains(list.Rows, r => r.Where == "Beach" && r.Name == Loc.T("fx.template.seagulls"));
        Assert.Contains(list.Rows, r => r.Where == "Park (spring)");
        // controls: what a missing text and a place the game has not got look like, so the checks above can fail
        Assert.Contains("fx.", Loc.T("fx.game.word.none"));
        Assert.Contains("_", GameEffectList.PlaceOf("5_Levels/999_Not_There/x").Where);
    }

    [Fact]
    public void ItSaysWhatThePackChanges_AndNarrows()
    {
        var gulls = new EffectViewModel(new EffectDef { Key = "gulls", DisplayName = "Pink gulls", Template = FX.VanillaPrefix + "seagulls", ChangesGame = true });
        var copy = new EffectViewModel(new EffectDef { Key = "fire", DisplayName = "My fire", Template = FX.VanillaPrefix + "campfire" });
        var effects = new List<EffectViewModel> { gulls, copy };
        var list = List(effects);
        list.Refresh();
        var row = Assert.Single(list.Rows, r => r.IsChanged);   // control: the copy of the campfire changes nothing
        Assert.Equal(FX.VanillaPrefix + "seagulls", row.TemplateId);
        Assert.Contains("Pink gulls", row.ChangedBy);

        int Showing() => list.View!.Cast<object>().Count();
        Assert.Equal(list.Rows.Count, Showing());
        list.OnlyChanged = true;
        Assert.Equal(1, Showing());
        effects.Remove(gulls);
        list.Refresh();
        Assert.Equal(0, Showing());
        Assert.True(list.None);
        list.OnlyChanged = false;
        list.FilterText = "beach fog";   // both words, in any order, in its name or its place
        Assert.All(list.View!.Cast<GameEffectRow>(), r => Assert.Contains("beach", (r.NameAndPlace + r.Path).ToLowerInvariant()));
        Assert.True(Showing() < 20);
        list.FilterText = "nothing is called this";
        Assert.True(list.None);
        list.ClearFilterCommand.Execute(null);
        Assert.Equal(list.Rows.Count, Showing());
        Assert.False(list.None);
    }

    [Fact]
    public void AClickGoesToTheChange_OrShowsTheCard()
    {
        var gulls = new EffectViewModel(new EffectDef { Key = "gulls", Template = FX.VanillaPrefix + "seagulls", ChangesGame = true });
        EffectViewModel? went = null;
        GameEffectRow? asked = null;
        int let = 0;
        var list = List(new() { gulls }, x => went = x, r => asked = r, () => let++);
        list.Refresh();

        list.Selected = list.Rows.Single(r => r.IsChanged);
        Assert.Same(gulls, went);
        Assert.False(list.ShowsCard);
        Assert.Equal(0, let);

        went = null;
        var fog = list.Rows.First(r => r.Where == "Club");
        list.Selected = fog;
        Assert.True(list.ShowsCard);
        Assert.Null(went);
        Assert.Equal(1, let);
        Assert.Equal(fog.TemplateId, list.Shown!.Template);
        Assert.True(list.Shown.ChangesGame);
        list.ChangeCommand.Execute(null);
        Assert.Same(fog, asked);

        // A record of the pack's picked elsewhere: the card goes, and the row is the one it changes, if any.
        list.Follow(gulls);
        Assert.False(list.ShowsCard);
        Assert.Same(gulls, list.Selected!.Change);
        list.Follow(new EffectViewModel(new EffectDef { Key = "other" }));
        Assert.Null(list.Selected);
    }

    private static List<string> Codes(params EffectDef[] effects)
    {
        var pack = new ModPack { PackId = "fx.pack" };
        pack.Effects.AddRange(effects);
        var line = new DialogueNodeDef { Id = 1, Text = "Hi." };
        line.ActionsOnStart.Add(new NodeActionDef { Type = NodeActionTypes.PlayEffect, Params = new() { [FX.EffectParam] = effects[0].Key } });
        var chat = new DialogueDef { Key = "Chat" };
        chat.Nodes.Add(line);
        chat.RootNodeIds.Add(1);
        pack.Dialogues.Add(chat);
        return PackValidator.Validate(pack, "").Where(i => i.Code.Contains("ffect")).Select(i => i.Code).ToList();
    }

    [Fact]
    public void ThePacksChecksKnowThem()
    {
        string fog = VanillaEffects.All.First(e => e.TemplateId.StartsWith(FX.GamePrefix, StringComparison.Ordinal)).TemplateId;
        EffectDef Change(string key, string template) => new() { Key = key, Template = template, ChangesGame = true };

        Assert.Equal(new[] { "action.effectIsGames" }, Codes(Change("a", fog)));             // an action cannot play the game's
        Assert.Contains("effect.noGameEffect", Codes(Change("a", FX.GamePrefix + "5_Levels/None/Fog")));
        Assert.Contains("effect.changedTwice", Codes(Change("a", fog), Change("b", fog)));
        // controls: two different ones, and one of the pack's own the action plays, are nothing to say
        Assert.DoesNotContain("effect.changedTwice", Codes(Change("a", fog), Change("b", FX.VanillaPrefix + "seagulls")));
        Assert.Empty(Codes(new EffectDef { Key = "a", Template = FX.VanillaPrefix + "campfire" }));
    }
}
