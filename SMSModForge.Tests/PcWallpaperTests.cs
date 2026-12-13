using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Shared;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// Select PC wallpaper and "PC wallpaper is" (2.0.0), and "Another pack is installed": what the editor offers and stores,
/// what Validate says, what a save keeps. What they do is checked in the game (Q7, Q8).
/// </summary>
[Collection("ActivePack")]
public sealed class PcWallpaperTests
{
    private static ModPack Pack(params WallpaperDef[] walls)
    {
        var pack = PackRepository.CreateEmpty("wall.pack");
        pack.PackId = "wall.pack";
        pack.Wallpapers.AddRange(walls);
        return pack;
    }

    private static readonly WallpaperDef Beach = new() { Key = "beach", DisplayName = "The beach" };
    private static readonly WallpaperDef Changed = new() { Key = "third", DisplayName = "A changed one", Changes = "Wallpaper (3)" };

    [Fact]
    public void The_list_has_the_packs_by_name_and_then_the_games_and_a_box_stores_the_key()
    {
        var pack = Pack(Changed, Beach, new WallpaperDef { Key = "alley", DisplayName = "" });
        var all = WallpaperNames.All(pack).ToList();
        Assert.Equal(new[] { "alley", "beach", "Wallpaper (0)" }, all.Take(3).Select(w => w.Key));
        Assert.Equal(new[] { "alley", "The beach" }, all.Take(2).Select(w => w.Name));
        Assert.Equal(2 + GameWallpapers.All.Count, all.Count);
        Assert.DoesNotContain(all, w => w.Key == "third");   // it is the game's "Wallpaper (3)" that is selected

        var was = PackRepository.ActivePack;
        try
        {
            PackRepository.ActivePack = pack;
            Assert.Equal("The beach", WallpaperNames.Shown("beach"));
            Assert.Equal(GameWallpapers.All[8].Name, WallpaperNames.Shown("Wallpaper (8)"));
            Assert.Equal("gone", WallpaperNames.Shown("gone"));
            Assert.Equal("beach", WallpaperNames.KeyFor("the BEACH", ""));
            Assert.Equal("Wallpaper (8)", WallpaperNames.KeyFor(GameWallpapers.All[8].Name, "beach"));
            Assert.Equal("beach", WallpaperNames.KeyFor("The beach", "beach"));
            Assert.Equal("$which", WallpaperNames.KeyFor("$which", "beach"));
        }
        finally { PackRepository.ActivePack = was; }
    }

    [Fact]
    public void Renaming_a_wallpaper_takes_its_rows_along_and_lists_them()
    {
        var pack = Pack(Beach);
        var rule = new UpdateRuleDef { Key = "r" };
        rule.Actions.Add(InGameSuitePacks.Act(NodeActionTypes.SelectPcWallpaper, ("select", "wallpaper"), ("wallpaper", "beach")));
        rule.Actions.Add(InGameSuitePacks.Act(NodeActionTypes.SelectPcWallpaper, ("select", "wallpaper"), ("wallpaper", "Wallpaper (2)")));
        rule.Conditions.Add(new NodeConditionDef { Type = NodeConditionTypes.PcWallpaperIs, Params = { ["wallpaper"] = "beach" } });
        pack.IntegrationRules.Add(rule);
        Assert.NotEmpty(ReferenceRenamer.UsesOf(pack, RefKind.Wallpaper, "beach"));
        Assert.Equal(2, ReferenceRenamer.Rename(pack, RefKind.Wallpaper, "beach", "shore"));
        Assert.Equal(new[] { "shore", "Wallpaper (2)", "shore" }, rule.Actions.Select(a => a.Params["wallpaper"]).Append(rule.Conditions[0].Params["wallpaper"]));
    }

    private static string[] Codes(string type, bool condition, params (string Key, string Value)[] p)
    {
        var pack = Pack(Beach);
        var rule = new UpdateRuleDef { Key = "r" };
        if (condition)
        {
            var c = new NodeConditionDef { Type = type };
            foreach (var (k, v) in p) c.Params[k] = v;
            rule.Conditions.Add(c);
        }
        else rule.Actions.Add(InGameSuitePacks.Act(type, p));
        pack.IntegrationRules.Add(rule);
        return PackValidator.Validate(pack, Path.GetTempPath()).Where(i => i.Where.Contains(type)).Select(i => i.Code).ToArray();
    }

    [Theory]
    [InlineData(NodeActionTypes.SelectPcWallpaper, false, "action")]
    [InlineData(NodeConditionTypes.PcWallpaperIs, true, "condition")]
    public void Validate_knows_the_packs_wallpapers_and_the_games(string type, bool condition, string kind)
    {
        Assert.Empty(Codes(type, condition, ("select", "wallpaper"), ("wallpaper", "beach")));
        Assert.Empty(Codes(type, condition, ("wallpaper", "Wallpaper (13)")));
        Assert.Empty(Codes(type, condition, ("select", "players")));
        Assert.Empty(Codes(type, condition, ("wallpaper", "$which")));
        Assert.Equal(new[] { kind + ".unknownWallpaper" }, Codes(type, condition, ("wallpaper", "Wallpaper (14)")));
        Assert.Equal(new[] { kind + ".unknownWallpaper" }, Codes(type, condition, ("wallpaper", "The beach")));
        Assert.Equal(new[] { kind + ".noWallpaper" }, Codes(type, condition, ("select", "wallpaper")));
    }

    [Fact]
    public void Validate_says_what_is_wrong_in_any_game_of_another_packs_condition()
    {
        string[] Of(string pack, string version) => Codes(NodeConditionTypes.PackInstalled, true, ("pack", pack), ("minVersion", version));
        Assert.Empty(Of("someone.elses", ""));
        Assert.Empty(Of("someone.elses", "1.2.0"));
        Assert.Equal(new[] { "condition.noPack" }, Of(" ", ""));
        Assert.Equal(new[] { "condition.packIsThis" }, Of("Wall.Pack", ""));
        Assert.Equal(new[] { "condition.packVersion" }, Of("someone.elses", "1.2"));
    }

    [Fact]
    public void A_pack_counts_at_the_version_asked_for_or_newer()
    {
        Assert.True(InstalledPack.Holds(true, "1.2.0", ""));
        Assert.True(InstalledPack.Holds(true, "", null));
        Assert.True(InstalledPack.Holds(true, "1.2.0", "1.2.0"));
        Assert.True(InstalledPack.Holds(true, "1.10.0", "1.9.9"));
        Assert.False(InstalledPack.Holds(true, "1.2.0", "1.2.1"));
        Assert.False(InstalledPack.Holds(false, "1.2.0", ""));
        Assert.False(InstalledPack.Holds(true, "", "1.0.0"));
    }

    [Fact]
    public void A_save_keeps_the_players_own_beside_the_one_a_pack_selected()
    {
        var kept = SaveRecord.Parse(new SaveRecord { Wallpaper = "pack:a.b", WallpaperNumber = 15, PlayersWallpaper = "Wallpaper (4)", PlayersWallpaperUnder = 15 }.ToJson());
        Assert.Equal(("pack:a.b", 15, "Wallpaper (4)", 15), (kept.Wallpaper, kept.WallpaperNumber, kept.PlayersWallpaper, kept.PlayersWallpaperUnder));
        Assert.DoesNotContain(SaveRecord.PlayersWallpaperField, new SaveRecord().ToJson());
        Assert.Equal(8, ChosenWallpaper.GamesOwnPlace("Wallpaper (8)"));
        Assert.All(new[] { "Wallpaper (x)", "Wallpaper ()", "pack:a.b", "", null }, n => Assert.Equal(-1, ChosenWallpaper.GamesOwnPlace(n!)));
    }

    [Fact]
    public void Musics_shares_take_more_than_a_hundred_and_a_variable_where_a_chance_does_not()
    {
        var music = new NodeActionViewModel(new NodeActionDef { Type = NodeActionTypes.Music, Params = { ["do"] = MusicDo.Loudness } }, null);
        var loudness = music.ParamRows.First(r => r.Key == MusicDo.LoudnessParam);
        foreach (string said in new[] { "250", "$loud" }) { loudness.Value = said; Assert.Equal(said, loudness.Value); }
        var chance = new NodeConditionViewModel(new NodeConditionDef { Type = NodeConditionTypes.DailyChance }, null).ParamRows.First(r => r.Key == "chance");
        chance.Value = "40";
        chance.Value = "250";
        Assert.Equal("40", chance.Value);
    }
}
