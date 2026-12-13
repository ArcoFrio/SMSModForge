using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.Services.Translation;
using SMSModForge.Shared;
using SMSModForge.Validation;
using SMSModForge.ViewModel;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The game's own World Map buttons a pack changes (2.0.0, Arco's visual round 2, R4): the record, the list of the
/// game's, and everything that has to know of the record - renames, uses, translations, the checks. The tab is in
/// <see cref="GameMapTabTests"/>, the game itself in the in-game suite (B10).
/// </summary>
public sealed class GameMapButtonsTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-gamemap-" + Guid.NewGuid().ToString("N"));

    public GameMapButtonsTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private const string Seaside = GameMapButtonDef.Districts + "Seaside", Beach = GameMapButtonDef.Rings + "Seaside/Beach";

    [Fact]
    public void TheListHasEveryDistrictAndPlaceOfTheGames_AndWhereEachLeads()
    {
        var all = GameMapButtons.All;
        foreach (var e in all) _out.WriteLine($"{e.Source,-48} {e.Words,-24} {e.Level,-28} at {e.X},{e.Y} place {e.Place}/{e.InRing}{(e.Locked ? " locked" : "")}");
        Assert.Equal(12, all.Count(e => e.IsDistrict));
        Assert.Equal(26, all.Count(e => !e.IsDistrict));
        Assert.Equal(all.Count, all.Select(e => e.Source).Distinct().Count());
        // Each leads to a level the game has; the ring's Return, which leads nowhere, is not one of them.
        Assert.All(all.Where(e => !e.IsDistrict), e => Assert.True(VanillaPlaces.FindByGoName(e.Level ?? "") != null, e.Source + " leads to no known level"));
        Assert.DoesNotContain(all, e => e.Name == "Return");
        // The places follow their district.
        int at = all.ToList().FindIndex(e => e.Source == Seaside);
        Assert.Equal(Beach, all[at + 1].Source);
        Assert.Equal("14_Beach", all[at + 1].Level);
        // Every lock named is a button there is (a name that matches nothing would leave its tick off the card).
        Assert.Equal(13, all.Count(e => e.Locked));
        Assert.False(GameMapButtons.Find(Beach)!.Locked);
        // One the game has switched off for good is said to be, and no other.
        Assert.Equal("District_Buttons/Canyon", Assert.Single(all.Where(e => e.NeverShown)).Source);
        Assert.All(all, e => Assert.DoesNotContain('\n', e.Words));
        Assert.Null(GameMapButtons.Find(GameMapButtonDef.Rings + "Seaside/Nowhere"));
    }

    [Fact]
    public void ARecordComesBackAsItWasSaved_AndAnEmptyOneSavesOnlyWhatItNames()
    {
        var pack = PackRepository.CreateEmpty("gamemap.pack");
        // Control: a pack that changes none says nothing of them, so packs of before are saved as they were.
        Assert.Null(JObject.Parse(PackRepository.SerializeAsSaved(pack))["gameMapButtons"]);

        pack.GameMapButtons.Add(new GameMapButtonDef { Source = Seaside });
        pack.GameMapButtons.Add(new GameMapButtonDef
        {
            Source = Beach, Label = "Old Pier", Target = "self:pier", Music = "Calm", Picture = "Map/pier.png", Place = 2, Hidden = true, IgnoreLock = true,
            Conditions = { new NodeConditionDef { Type = NodeConditionTypes.QuestState } },
        });
        PackRepository.Save(pack, _dir);

        var saved = (JArray)JObject.Parse(File.ReadAllText(Path.Combine(_dir, PackRepository.ManifestFileName)))["gameMapButtons"]!;
        Assert.Equal(new[] { "source" }, ((JObject)saved[0]).Properties().Select(p => p.Name));
        var back = PackRepository.Load(_dir).GameMapButtons;
        Assert.Equal(2, back.Count);
        Assert.True(JToken.DeepEquals(JToken.FromObject(pack.GameMapButtons), JToken.FromObject(back)), "a field was lost between saving and loading");
    }

    [Fact]
    public void ARingsOrder_GivesThePlacesAsked_AndLeavesTheRestAsTheyWere()
    {
        string Order(params (string Name, int? Place)[] buttons)
            => string.Join(" ", RingOrder.Of(buttons, b => b.Place).Select(b => b.Name));

        Assert.Equal("a b c d", Order(("a", null), ("b", null), ("c", null), ("d", null)));   // control: nothing asked, nothing moved
        Assert.Equal("c a b d", Order(("a", null), ("b", null), ("c", 1), ("d", null)));
        Assert.Equal("b c a d", Order(("a", 3), ("b", null), ("c", null), ("d", null)));
        Assert.Equal("b c d a", Order(("a", 9), ("b", null), ("c", null), ("d", null)));       // past the end: the end
        Assert.Equal("b d a c", Order(("a", null), ("b", 1), ("c", null), ("d", 1)));          // two wanting one: beside each other
        Assert.Equal("d c b a", Order(("a", 4), ("b", 3), ("c", 2), ("d", 1)));
    }

    /// <summary>A pack whose Beach button leads to a place of its own, with a track of its own, gated on a variable.</summary>
    private static ModPack Woven()
    {
        var pack = PackRepository.CreateEmpty("gamemap.pack");
        pack.Places.Add(new PlaceDef { Key = "pier", DisplayName = "Pier" });
        pack.Music.Add(new MusicDef { Key = "Calm" });
        pack.GameMapButtons.Add(new GameMapButtonDef { Source = Beach, Label = "Old Pier", Target = "self:pier", Music = "Calm" });
        pack.GameMapButtons.Add(new GameMapButtonDef { Source = GameMapButtonDef.Rings + "Seaside/Sofia", Target = "vanilla:14_Beach" });
        return pack;
    }

    [Fact]
    public void RenamingWhatAButtonNamesFollowsIt_AndIsListedAmongItsUses()
    {
        var pack = Woven();
        Assert.Equal(new[] { $"gameMapButtons[{Beach}]" }, ReferenceRenamer.UsesOf(pack, RefKind.Place, "pier").Select(u => u.Path));
        Assert.Equal(1, ReferenceRenamer.Rename(pack, RefKind.Place, "pier", "jetty"));
        Assert.Equal("self:jetty", pack.GameMapButtons[0].Target);
        Assert.Equal("vanilla:14_Beach", pack.GameMapButtons[1].Target);   // control: the game's level is not the pack's place

        Assert.Contains($"gameMapButtons[{Beach}]", ReferenceRenamer.UsesOf(pack, RefKind.Music, "Calm").Select(u => u.Path));
        ReferenceRenamer.Rename(pack, RefKind.Music, "Calm", "Waves");
        Assert.Equal("Waves", pack.GameMapButtons[0].Music);
    }

    [Fact]
    public void TheNewNameIsATextOfThePacks_AndItsTranslationIsPutOn()
    {
        var pack = Woven();
        var saved = JObject.Parse(PackRepository.SerializeAsSaved(pack));
        var mine = PackTexts.Of(saved).Where(t => t.Text == "Old Pier").ToList();
        Assert.Single(mine);
        _out.WriteLine("key: " + mine[0].Key);
        Assert.Equal("gameMapButton.Radial_Buttons_Seaside_Beach.label", mine[0].Key);   // named by the button, not by its number: reordering the list keeps it

        var slots = LanguageSession.Slots(pack, out int unmatched);
        Assert.Equal(0, unmatched);
        Assert.Contains(slots, s => s.Key == mine[0].Key && ReferenceEquals(s.Holder, pack.GameMapButtons[0]));
        // Control: the one with no new name has no text to translate (an empty one, to be typed in a translation, is listed apart).
        Assert.Single(PackTexts.Of(saved).Where(t => t.Key.StartsWith("gameMapButton.", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheChecksNameWhatIsWrongWithAChange_AndNothingElse()
    {
        List<ValidationIssue> Issues(ModPack p) => PackValidator.Validate(p, _dir)
            .Where(i => i.Where.StartsWith("gameMapButtons", StringComparison.Ordinal)).ToList();

        var pack = Woven();
        Assert.Empty(Issues(pack));   // control: a good one says nothing

        pack.GameMapButtons.Add(new GameMapButtonDef { Source = GameMapButtonDef.Rings + "Seaside/Nowhere" });
        pack.GameMapButtons.Add(new GameMapButtonDef { Source = Beach });
        pack.GameMapButtons[0].Target = "self:gone";
        pack.GameMapButtons[0].Picture = "Map/missing.png";
        var found = Issues(pack);
        foreach (var i in found) _out.WriteLine($"{i.Where}: {i.Message}");
        Assert.Equal(4, found.Count);
        Assert.Contains(found, i => i.Where == $"gameMapButtons[{Beach}].target");
        Assert.Contains(found, i => i.Where == $"gameMapButtons[{Beach}].picture");
        Assert.Contains(found, i => i.Message.Contains("Nowhere", StringComparison.Ordinal));
        Assert.Contains(found, i => i.Where == $"gameMapButtons[{Beach}]");
        Assert.All(found, i => Assert.DoesNotContain("validation.", i.Message));   // a text, not its key
    }

    [Fact]
    public void ACardsFields_WriteNothingWhileTheySayTheGamesOwn()
    {
        var def = new GameMapButtonDef { Source = Beach };
        var vm = new GameMapButtonViewModel(def, _ => { });
        var game = GameMapButtons.Find(Beach)!;
        Assert.Equal(game.Place, (int)vm.Place);
        vm.Place = vm.Place == 1 ? 2 : 1;
        Assert.NotNull(def.Place);   // control: another place is written
        vm.Place = vm.GamePlace;
        Assert.Null(def.Place);

        var districtDef = new GameMapButtonDef { Source = Seaside };
        var district = new GameMapButtonViewModel(districtDef, _ => { });
        Assert.Equal(GameMapButtons.Find(Seaside)!.X, (float)district.X);
        district.X += 40;
        Assert.Equal(Math.Round(district.GameX + 40, 1), Math.Round(districtDef.X!.Value, 1));
        Assert.Null(districtDef.Y);
        district.X = district.GameX;
        Assert.Null(districtDef.X);
    }
}
