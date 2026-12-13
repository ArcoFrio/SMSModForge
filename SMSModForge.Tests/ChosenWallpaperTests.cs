using System.Collections.Generic;
using System.Linq;
using SMSModForge.Shared;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The PC's wallpaper a player chose stays theirs whatever wallpaper mods come and go (2.0.0). The game keeps only the
/// wallpaper's place in the list, and mods' wallpapers come after its own in the order the mods load. The author
/// (2026-12-11): "keep in mind ... the possibility of multiple wallpaper mods. It should still keep the one selected
/// when installing a new mod to an ongoing save."
/// </summary>
public class ChosenWallpaperTests
{
    private const int Own = 14;

    /// <summary>The desktop with the game's own wallpapers and these packs', in load order.</summary>
    private static List<string> Desktop(params string[] mods) =>
        Enumerable.Range(0, Own).Select(ChosenWallpaper.GamesOwnName).Concat(mods).ToList();

    /// <summary>A save made now: the record as it is written and read back.</summary>
    private static SaveRecord SaveWith(int number, List<string> desktop) =>
        SaveRecord.Parse(new SaveRecord
        {
            Wallpaper = ChosenWallpaper.NameToKeep(number, desktop), WallpaperNumber = number,
        }.ToJson())!;

    private static ChosenWallpaper.Outcome Load(SaveRecord save, int number, List<string> desktop) =>
        ChosenWallpaper.Find(number, save.Wallpaper, save.WallpaperNumber, desktop, null);

    [Fact]
    public void ANewWallpaperModInAnOngoingSaveLeavesTheChosenOneUp()
    {
        var before = Desktop("pack:B.beach", "pack:B.night", "pack:C.city");
        var after = Desktop("pack:A.one", "pack:A.two", "pack:B.beach", "pack:B.night", "pack:C.city");
        foreach (string chosen in new[] { "pack:B.beach", "pack:B.night", "pack:C.city" })
        {
            int number = before.IndexOf(chosen);
            // Control: the game's number alone gives another mod's wallpaper.
            Assert.NotEqual(chosen, after[number]);

            var found = Load(SaveWith(number, before), number, after);
            Assert.Equal(chosen, after[found.Number]);
            Assert.Null(found.Waiting);
        }
    }

    [Fact]
    public void OneTakenAwayOrPutInAnotherOrderLeavesItUpToo()
    {
        var before = Desktop("pack:A.one", "pack:B.beach", "OtherModsPicture", "pack:C.city");
        var save = SaveWith(before.IndexOf("pack:C.city"), before);
        foreach (var after in new[] { Desktop("pack:C.city"), Desktop("pack:C.city", "pack:B.beach", "pack:A.one") })
            Assert.Equal("pack:C.city", after[Load(save, save.WallpaperNumber, after).Number]);

        // Another kind of mod's wallpaper is kept the same way.
        var others = SaveWith(before.IndexOf("OtherModsPicture"), before);
        var without = Desktop("pack:B.beach", "OtherModsPicture");
        Assert.Equal("OtherModsPicture", without[Load(others, others.WallpaperNumber, without).Number]);
    }

    [Fact]
    public void TheGamesOwnAreKeptByTheirPlaceAlone()
    {
        var before = Desktop("pack:B.beach");
        for (int i = 0; i < Own; i++)
        {
            var save = SaveWith(i, before);
            Assert.Equal("", save.Wallpaper);
            Assert.Equal(i, Load(save, i, Desktop("pack:A.one", "pack:B.beach")).Number);
        }
        // Nothing of it is written for them, and control: a mod's is.
        Assert.DoesNotContain(SaveRecord.WallpaperField, new SaveRecord { Wallpaper = "", WallpaperNumber = 3 }.ToJson());
        Assert.Contains(SaveRecord.WallpaperField, SaveWith(Own, before).ToJson());
    }

    [Fact]
    public void WithItsModGoneTheGamesFirstStandsInAndItComesBackWithTheMod()
    {
        var before = Desktop("pack:A.one", "pack:B.beach");
        var save = SaveWith(Own + 1, before);

        // Not another mod's wallpaper, and not an empty desktop.
        foreach (var without in new[] { Desktop("pack:A.one"), Desktop("pack:A.one", "pack:C.city"), Desktop() })
        {
            var found = Load(save, Own + 1, without);
            Assert.Equal(0, found.Number);
            Assert.Equal("pack:B.beach", found.Waiting);
        }

        // The evening is saved with the stand-in's number and the name it waits for; the mod is put back.
        var evening = SaveRecord.Parse(new SaveRecord { Wallpaper = "pack:B.beach", WallpaperNumber = 0 }.ToJson())!;
        var back = Desktop("pack:C.city", "pack:A.one", "pack:B.beach");
        Assert.Equal("pack:B.beach", back[Load(evening, 0, back).Number]);
    }

    [Fact]
    public void ASaveMadeSinceWithoutModForgeGoesByItsNumber()
    {
        var before = Desktop("pack:B.beach");
        var save = SaveWith(Own, before);
        // The player took the mods out, picked the game's fourth and saved: the record is the old one's.
        Assert.Equal(3, Load(save, 3, Desktop("pack:B.beach")).Number);
    }

    // ── Saves from before 2.0.0, which name no wallpaper ─────────────────

    private static KeyValuePair<string, IList<string>> Pack(string id, params string[] wallpapers) =>
        new(id, wallpapers.Select(w => "pack:" + id + "." + w).ToList());

    private static ChosenWallpaper.Outcome LoadOld(int number, KeyValuePair<string, IList<string>>[] now, string[] then, params string[] others)
    {
        var desktop = Desktop(now.SelectMany(p => p.Value).Concat(others).ToArray());
        return ChosenWallpaper.Find(number, "", -1, desktop, ChosenWallpaper.ModsThen(now, then, desktop));
    }

    [Fact]
    public void AnOlderSaveIsReadByThePacksItHad()
    {
        var a = Pack("A", "one", "two");
        var b = Pack("B", "beach", "night");
        var c = Pack("C", "city");

        // Made with B and C: 14 and 15 were B's, 16 C's. A is new, and loads first.
        var now = new[] { a, b, c };
        Assert.Equal(Own + 2, LoadOld(Own, now, new[] { "B", "C" }).Number);
        Assert.Equal(Own + 4, LoadOld(Own + 2, now, new[] { "c", "b" }).Number);

        // Control: the same packs, nothing moves.
        Assert.Equal(Own + 1, LoadOld(Own + 1, now, new[] { "A", "B", "C" }).Number);
        // One of the game's own is never moved.
        Assert.Equal(5, LoadOld(5, now, new[] { "B", "C" }).Number);
    }

    [Fact]
    public void AnOlderSaveThatCannotBeReadSoIsLeftAsTheGameHasIt()
    {
        var a = Pack("A", "one");
        var b = Pack("B", "beach");

        // A pack it had is not here: how many wallpapers came before is not known.
        Assert.Equal(Own, LoadOld(Own, new[] { a, b }, new[] { "B", "Gone" }).Number);
        // Another kind of mod has wallpapers there too: they may have come first.
        Assert.Equal(Own, LoadOld(Own, new[] { a, b }, new[] { "B" }, "OtherModsPicture").Number);
        // Nothing at its number: the game's first rather than an empty desktop.
        Assert.Equal(0, LoadOld(Own + 5, new[] { a, b }, new[] { "A", "B" }).Number);
        Assert.Null(LoadOld(Own + 5, new[] { a, b }, new[] { "A", "B" }).Waiting);
    }
}
