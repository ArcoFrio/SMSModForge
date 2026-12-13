using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Shared;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>The people the game puts in its rooms (2.0.0, Arco's visual round 2, R4): which they are, where a picture of the
/// pack's stands in place of one's own, and that what the pack gives one is saved, read back and taken off again.</summary>
public sealed class GamePeopleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-people-" + Guid.NewGuid().ToString("N"));
    public GamePeopleTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static GamePeople.Person One(string id) => GamePeople.All.Single(p => p.Id == id);
    private static VanillaLevelCatalog.RendererInfo Drawn(GamePeople.Person p) => p.Node.SpriteRenderer!;

    [Fact]
    public void TheyAreThePeople_AndNotTheirShadowsOrReflections()
    {
        var all = GamePeople.All;
        Assert.Equal(152, all.Count);
        Assert.Equal(20, all.Select(p => p.Level).Distinct().Count());
        Assert.Equal(24, all.Count(p => p.Level == "25_Mall"));
        Assert.Equal(all.Count, all.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(all, p => Assert.True(p.Art.Length > 0 && File.Exists(p.Art), p.Id + " has no picture"));
        // What is drawn the same way and is nobody: there to be left out.
        Assert.DoesNotContain(all, p => Drawn(p).Sprite == "Shadow");
        Assert.DoesNotContain(all, p => p.Id == "54_Convention/Convention_NPC_1/Convention_NPC_1 (1)");
        Assert.True(VanillaLevelCatalog.IsNpc(VanillaLevelCatalog.FindNode(VanillaLevelCatalog.FindLevel("54_Convention"), "Convention_NPC_1/Convention_NPC_1 (1)")));
        Assert.Contains(all, p => p.Id == "54_Convention/Convention_NPC_1");
    }

    [Fact]
    public void WhenEachIsThereIsSaid()
    {
        Assert.Equal((3, true), (One("25_Mall/NPCs/Group_1/NPC (2)").Groups, One("25_Mall/NPCs/Group_1/NPC (2)").On));
        Assert.Equal((0, true), (One("33_Club/NPC (1)").Groups, One("33_Club/NPC (1)").On));
        Assert.Equal((0, false), (One("55_Stage/AnnaOnStage_Sprite/AnnaOnStage_0 (2)").Groups, One("55_Stage/AnnaOnStage_Sprite/AnnaOnStage_0 (2)").On));
        var list = new GamePersonList(Array.Empty<VanillaPlaceExtensionViewModel>, _ => { }, () => { });
        list.Refresh();
        Assert.All(list.Rows, r => Assert.DoesNotContain("npcs.game.", r.When + r.NameAndPlace));
        Assert.Equal(3, list.Rows.Select(r => r.When).Where(w => !w.Contains("groups")).Append("a group's").Distinct().Count());
    }

    /// <summary>Where one pixel of a picture is drawn, from the object's own place: x and y in world units.</summary>
    private static (double X, double Y) At(PictureFit fit, int w, int h, double px, double pyFromBottom)
        => ((px - fit.PivotX * w) / fit.Ppu, (pyFromBottom - fit.PivotY * h) / fit.Ppu);

    [Fact]
    public void APictureOfTheGamesOwnSizeIsDrawnWhereTheGamesIs()
    {
        foreach (var p in GamePeople.All)
        {
            var r = Drawn(p);
            var fit = r.Fit(r.PixelSize![0], r.PixelSize[1]);
            Assert.Equal(r.PixelsPerUnit, fit.Ppu, 2);
            Assert.InRange(Math.Abs(r.PivotX - fit.PivotX) + Math.Abs(r.PivotY - fit.PivotY), 0, 0.001);
        }
    }

    /// <summary>On a person's reflection the same pixels of the picture stand on the same parts of it: the corners of what the
    /// game draws of the person come out at the corners of what it draws in the reflection (as tall; as wide for its height
    /// as the person is). Six of the Mall's reflections show an older picture than the person, with no file round it.</summary>
    [Fact]
    public void TheReflectionShowsThePictureWhereThePersonDoes()
    {
        static void Holds(VanillaLevelCatalog.RendererInfo person, VanillaLevelCatalog.RendererInfo shown, int w, int h)
        {
            var on = person.Fit(w, h);
            var fit = PictureFit.Reflected(person.Cut, shown.Cut, w, h);
            // Feet and head, across the middle, found on the person first.
            double px = (on.PivotX * w) + person.Cut.Middle * on.Ppu, feet = on.PivotY * h + person.Cut.Bottom * on.Ppu, head = feet + person.Cut.Height * on.Ppu;
            var (x0, y0) = At(fit, w, h, px, feet);
            var (_, y1) = At(fit, w, h, px, head);
            Assert.Equal(shown.Cut.Middle, x0, 3);
            Assert.Equal(shown.Cut.Bottom, y0, 3);
            Assert.Equal(shown.Cut.Bottom + shown.Cut.Height, y1, 3);
        }
        var rework = Drawn(One("25_Mall/NPCs/Group_1/NPC (2)"));
        Assert.NotNull(rework.File);
        var old = VanillaLevelCatalog.FindNode(VanillaLevelCatalog.FindLevel("25_Mall"), "NPCs/Group_1/NPC (18)")!.SpriteRenderer!;
        Assert.True(old.IsReflection && old.File == null && old.Sprite != rework.Sprite);
        foreach (var (w, h) in new[] { (512, 512), (1024, 1024), (173, 480), (300, 200), (90, 900) })
        {
            Holds(rework, old, w, h);
            Holds(old, rework, w, h);
            Holds(rework, rework, w, h);
            // One that shows the person's own picture: as on the person.
            var (same, its) = (PictureFit.Reflected(rework.Cut, rework.Cut, w, h), rework.Fit(w, h));
            Assert.Equal(0, Math.Abs(same.Ppu - its.Ppu) + Math.Abs(same.PivotX - its.PivotX) + Math.Abs(same.PivotY - its.PivotY), 3);
        }
        // Control: fitted to the reflection's own picture, as it was, the person in it comes out half its size.
        var wrong = old.Fit(512, 512);
        Assert.True(old.Cut.Height - rework.PixelSize![1] / wrong.Ppu > old.Cut.Height * 0.04, "the old way would have done");
        Assert.True(Math.Abs(At(wrong, 512, 512, 306 + 173 / 2.0, 0).X - old.Cut.Middle) > 0.5);
    }

    [Fact]
    public void APictureTheShapeOfTheGamesFileIsLaidOverIt()
    {
        var cut = GamePeople.All.Where(p => Drawn(p).File != null).ToList();
        Assert.InRange(cut.Count, 90, 120);
        foreach (var p in cut)
        {
            var r = Drawn(p);
            int[] file = r.File!;
            foreach (int times in new[] { 1, 2 })
            {
                int w = file[0] * times, h = file[1] * times;
                var fit = r.Fit(w, h);
                // The corner of what the game draws, in the file and in the new picture: the same spot.
                var was = At(new PictureFit { Ppu = r.PixelsPerUnit, PivotX = r.PivotX, PivotY = r.PivotY }, r.PixelSize![0], r.PixelSize[1], 0, 0);
                var now = At(fit, w, h, file[2] * times, file[3] * times);
                Assert.InRange(Math.Abs(was.X - now.X) + Math.Abs(was.Y - now.Y), 0, 0.005);
            }
        }
    }

    [Theory]
    [InlineData(300, 900)]
    [InlineData(777, 500)]
    public void AnyOtherIsAsTallAsTheGames_WithItsFeetAndItsMiddleWhereItsAre(int w, int h)
    {
        int off = 0;
        foreach (var p in GamePeople.All)
        {
            var r = Drawn(p);
            int gw = r.PixelSize![0], gh = r.PixelSize[1];
            var fit = r.Fit(w, h);
            var games = new PictureFit { Ppu = r.PixelsPerUnit, PivotX = r.PivotX, PivotY = r.PivotY };
            var (feet, top) = (At(fit, w, h, w / 2.0, 0), At(fit, w, h, w / 2.0, h));
            var (gFeet, gTop) = (At(games, gw, gh, gw / 2.0, 0), At(games, gw, gh, gw / 2.0, gh));
            Assert.InRange(Math.Abs(feet.X - gFeet.X) + Math.Abs(feet.Y - gFeet.Y) + Math.Abs(top.Y - gTop.Y), 0, 0.005);
            // Control: at its middle and its own 100 pixels a unit, as a sprite is made with nothing said, it stands elsewhere.
            var plain = At(new PictureFit { Ppu = 100, PivotX = 0.5f, PivotY = 0.5f }, w, h, w / 2.0, 0);
            if (Math.Abs(plain.X - gFeet.X) + Math.Abs(plain.Y - gFeet.Y) > 0.1) off++;
        }
        Assert.True(off > 100, $"only {off} would stand elsewhere: the check proves little");
    }

    private static GameObjectViewModel There(VanillaPlaceExtensionViewModel room, string path)
    {
        var at = GamePersonList.Find(room.GameObjects, path);
        Assert.NotNull(at);
        return at!;
    }

    [Fact]
    public void WhatThePackGivesOneIsSaved_ReadBack_AndTakenOffAgain()
    {
        var pack = PackRepository.CreateEmpty("people.pack");
        pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef { Source = "vanilla:25_Mall" });
        var room = new VanillaPlaceExtensionViewModel(pack.VanillaExtensions[0]);
        var person = There(room, "NPCs/Group_1/NPC (2)");
        Assert.True(person.IsGamePicture && person.IsGameNpc);
        Assert.False(person.HasVanillaChange);
        _ = (person.BlinkSprite, person.BlinkMinWait, person.MaskKind);   // looked at
        Assert.Null(person.Model.Blink);
        Assert.False(person.HasVanillaChange);

        person.Sprite = "People/new.png";
        Assert.True(person.HasVanillaChange);
        person.BlinkSprite = "People/new-blink.png";
        person.BlinkHold = 0.3f;
        person.MaskKind = GameObjectDef.MaskJiggle;
        person.Mask = "People/new-mask.png";
        person.Model.Jiggle!.Strength = 0.123f;

        PackRepository.Save(pack, _dir);
        var written = JObject.Parse(File.ReadAllText(Path.Combine(_dir, "modpack.json")));
        var objects = written["vanillaExtensions"]!.SelectTokens("$..name").Select(n => (JObject)n.Parent!.Parent!).ToList();
        var one = Assert.Single(objects, o => (string?)o["sprite"] == "People/new.png");
        Assert.Equal("People/new-blink.png", (string?)one["blink"]?["sprite"]);
        Assert.Equal("jiggle", (string?)one["maskKind"]);
        Assert.Equal("People/new-mask.png", (string?)one["mask"]);
        Assert.Equal(0.123f, (float)one["jiggle"]!["strength"]!, 4);
        // Control: nobody else of the Mall is written, nor what this one was left with.
        Assert.Equal(new[] { "NPCs", "Group_1", "NPC (2)" }, objects.Select(o => (string?)o["name"]).OrderBy(n => n!.Length == 4 ? 0 : n == "Group_1" ? 1 : 2));
        Assert.Null(one["sortingOrder"]);

        var again = PackRepository.Load(_dir);
        var back = There(new VanillaPlaceExtensionViewModel(again.VanillaExtensions[0]), "NPCs/Group_1/NPC (2)");
        Assert.Equal(("People/new.png", "People/new-blink.png", 0.3f, "jiggle", "People/new-mask.png", 0.123f),
                     (back.Sprite, back.BlinkSprite, back.BlinkHold, back.MaskKind, back.Mask, back.Model.Jiggle!.Strength));
        Assert.True(back.HasVanillaChange);

        VanillaDelta.ResetToBaseline(back.Model);
        back.RefreshFromModel();
        Assert.Equal(("", "", "none", ""), (back.Sprite, back.BlinkSprite, back.MaskKind, back.Mask ?? ""));
        Assert.False(back.HasVanillaChange);
        PackRepository.Save(again, _dir);
        Assert.DoesNotContain("People/new", File.ReadAllText(Path.Combine(_dir, "modpack.json")));
    }

    [Fact]
    public void ThePacksChecksSayWhatIsMissing_OfTheGamesPeopleAndOfThePacksObjects()
    {
        File.WriteAllBytes(Path.Combine(_dir, "here.png"), new byte[] { 1 });
        static GameObjectDef Nest(GameObjectDef o) => new() { Name = "NPCs", Bind = true, Children = { new GameObjectDef { Name = "Group_1", Bind = true, Children = { o } } } };
        List<string> Said(GameObjectDef o)
        {
            var pack = new ModPack { PackId = "people.pack" };
            pack.VanillaExtensions.Add(new VanillaPlaceExtensionDef { Source = "vanilla:25_Mall", GameObjects = { Nest(o) } });
            return Validation.PackValidator.Validate(pack, _dir).Where(i => i.Where.Contains("NPCs.Group_1.X")).Select(i => i.Where.Split(".X.")[^1]).ToList();
        }
        Assert.Empty(Said(new GameObjectDef { Name = "X", Bind = true, Sprite = "here.png", Mask = "here.png", MaskKind = "jiggle", Blink = new NpcBlinkDef { Sprite = "here.png" } }));
        Assert.Equal(new[] { "sprite", "mask", "blink.sprite" },
                     Said(new GameObjectDef { Name = "X", Bind = true, Sprite = "a.png", Mask = "b.png", MaskKind = "jiggle", Blink = new NpcBlinkDef { Sprite = "c.png" } }));
        Assert.Equal(new[] { "blink" }, Said(new GameObjectDef { Name = "X", Bind = true, Blink = new NpcBlinkDef { Sprite = "here.png", MinWait = 4, MaxWait = 2 } }));
        Assert.Equal(new[] { "sprite" }, Said(new GameObjectDef { Name = "X", Sprite = "a.png" }));      // one the pack makes
        Assert.Empty(Said(new GameObjectDef { Name = "X" }));                                              // a container draws nothing
    }

    [Fact]
    public void TheListSaysWhoIsChanged_AndOfWhat()
    {
        var rooms = new List<VanillaPlaceExtensionViewModel>();
        GamePersonRow? opened = null;
        var list = new GamePersonList(() => rooms, r => opened = r, () => { });
        list.Refresh();
        Assert.Equal(152, list.Rows.Count);
        Assert.DoesNotContain(list.Rows, r => r.IsChanged);

        var mall = new VanillaPlaceExtensionViewModel(new VanillaPlaceExtensionDef { Source = "vanilla:25_Mall" });
        rooms.Add(mall);
        There(mall, "NPCs/Group_1/NPC (2)").Sprite = "a.png";
        There(mall, "NPCs/Group_1/NPC (2)").BlinkSprite = "b.png";
        There(mall, "NPCs/Group_2/NPC (3)").X += 1f;
        list.Refresh();
        GamePersonRow Row(string id) => list.Rows.Single(r => r.Id == id);
        Assert.Equal(2, list.Rows.Count(r => r.IsChanged));
        Assert.Equal("changed: picture, blink", Row("25_Mall/NPCs/Group_1/NPC (2)").ChangedBy);
        Assert.Equal("changed", Row("25_Mall/NPCs/Group_2/NPC (3)").ChangedBy);
        Assert.Equal("", Row("25_Mall/NPCs/Group_1/NPC (9)").ChangedBy);

        // A click on one shows its card, changed or not; only the button leads on.
        foreach (string id in new[] { "25_Mall/NPCs/Group_1/NPC (2)", "33_Club/NPC (1)" })
        {
            opened = null;
            list.Selected = Row(id);
            Assert.True(list.ShowsCard);
            Assert.Null(opened);
            list.ChangeCommand.Execute(null);
            Assert.Same(Row(id), opened);
            list.Refresh();
            Assert.True(list.ShowsCard);
        }
        list.OnlyChanged = true;
        Assert.Equal(2, list.View!.Cast<object>().Count());
    }
}
