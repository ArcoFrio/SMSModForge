using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using Newtonsoft.Json;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.Shared;
using SMSModForge.Validation;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>What a wallpaper does while it is up (2.0.0, WA1.2-7), in the pack and in what is drawn of it: the parts with
/// no window. The card is <see cref="WallpaperCardTests"/>; the game, E6 to E8 of the in-game suite.</summary>
public sealed class WallpaperOptionsTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smsmodforge-wallopt-" + Guid.NewGuid().ToString("N"));
    public WallpaperOptionsTests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_dir); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static string Text(WallpaperDef w) => JsonConvert.SerializeObject(w);

    private static WallpaperDef Busy() => new()
    {
        Key = "busy", DisplayName = "Busy", SpritePath = "Wallpapers/a.png", VideoVolume = 0.5, Move = 40, JiggleMask = "Wallpapers/m.png", Jiggle = new JiggleParams { Strength = -0.02f },
        Pictures = { new WallpaperPictureDef { SpritePath = "Wallpapers/night.png", Conditions = { InGameSuitePacks.Is("night", "true") } } },
        Layers = { new WallpaperLayerDef { SpritePath = "Wallpapers/front.gif", Move = -20, JiggleMask = "Wallpapers/m2.png" } },
        Desktop = new DesktopLookDef { Icons = "#112233", LineStrength = 0, Pictures = { new DesktopIconDef { Icon = "Star", SpritePath = "Wallpapers/star.png" } } },
        Sound = "ding", Music = "song",
    };

    [Fact]
    public void APlainOneIsWrittenAsBefore_AndWhatOneDoesComesBack()
    {
        string plain = Text(new WallpaperDef { Key = "a", DisplayName = "A", SpritePath = "a.png" });
        Assert.Equal("{\"key\":\"a\",\"displayName\":\"A\",\"spritePath\":\"a.png\"}", plain);

        string busy = Text(Busy());
        foreach (string field in new[] { "videoVolume", "pictures", "move", "jiggleMask", "jiggle", "layers", "desktop", "sound", "music", "lineStrength" }) Assert.Contains($"\"{field}\":", busy);
        Assert.Equal(busy, Text(JsonConvert.DeserializeObject<WallpaperDef>(busy)!));
    }

    [Fact]
    public void EveryFileItNamesIsKnown()
    {
        Assert.Equal(new[] { "spritePath", "jiggleMask", "pictures[0].spritePath", "layers[0].spritePath", "layers[0].jiggleMask", "desktop.pictures[Star].spritePath" },
                     Busy().Files().Select(f => f.Where));
        Assert.Equal(new[] { "spritePath" }, new WallpaperDef().Files().Select(f => f.Where));
    }

    [Fact]
    public void SavingWritesThePicturesOfEveryGif()
    {
        InGameSuitePacks.Gif(_dir, "Wallpapers/own.gif", 32, 18, Colors.Red, Colors.Blue);
        InGameSuitePacks.Gif(_dir, "Wallpapers/night.gif", 32, 18, Colors.Red, Colors.Blue, Colors.Green);
        InGameSuitePacks.Gif(_dir, "Wallpapers/layer.gif", 32, 18, Colors.Red, Colors.Blue);
        InGameSuitePacks.Gif(_dir, "Wallpapers/unused.gif", 32, 18, Colors.Red, Colors.Blue);
        var pack = new ModPack { PackId = "wall.gifs" };
        pack.Wallpapers.Add(new WallpaperDef
        {
            Key = "a", SpritePath = "Wallpapers/own.gif", Pictures = { new WallpaperPictureDef { SpritePath = "Wallpapers/night.gif" } }, Layers = { new WallpaperLayerDef { SpritePath = "Wallpapers/layer.gif" } },
        });
        PackRepository.Save(pack, _dir);
        int Frames(string gif) => GifFrames.Read(Path.Combine(_dir, MediaKinds.FramesFolderFor("Wallpapers/" + gif)))?.Delays.Count ?? 0;
        Assert.Equal((2, 3, 2), (Frames("own.gif"), Frames("night.gif"), Frames("layer.gif")));
        Assert.Equal(0, Frames("unused.gif"));   // control
    }

    private static List<string> Codes(ModPack pack, string root = "") => PackValidator.Validate(pack, root).Where(i => i.Where.StartsWith("wallpapers[", StringComparison.Ordinal)).Select(i => i.Code).ToList();

    [Fact]
    public void ThePacksChecksSayWhatAPlayerWouldNotGet()
    {
        ModPack With(Action<WallpaperDef> change)
        {
            var pack = new ModPack { PackId = "wall.checks" };
            pack.Variables.Add(new PackVariableDef { Name = "night", Type = PackVariableType.Bool, DefaultValue = "true" });   // true, or the condition can never come
            pack.Sfx.Add(new SfxDef { Key = "ding", AudioPath = "ding.wav" });
            pack.Sfx.Add(new SfxDef { Key = "changed", Changes = "kiss1" });
            pack.Music.Add(new MusicDef { Key = "song", AudioPath = "song.mp3" });
            var w = new WallpaperDef { Key = "a", DisplayName = "A", SpritePath = "Wallpapers/a.png", Sound = "ding", Music = "song" };
            w.Pictures.Add(new WallpaperPictureDef { SpritePath = "Wallpapers/n.png", Conditions = { InGameSuitePacks.Is("night", "true") } });
            change(w);
            pack.Wallpapers.Add(w);
            return pack;
        }
        Assert.Empty(Codes(With(_ => { })));   // control
        Assert.Equal(new[] { "wallpaper.pictureAlways" }, Codes(With(w => w.Pictures[0].Conditions.Clear())));
        Assert.Equal(new[] { "wallpaper.unknownTrack" }, Codes(With(w => w.Music = "gone")));
        Assert.Empty(Codes(With(w => w.Music = VanillaMusic.All[0])));
        if (VanillaUiLibrary.IsAvailable)
        {
            Assert.Equal(new[] { "wallpaper.unknownSound" }, Codes(With(w => w.Sound = "gone")));
            Assert.Equal(new[] { "wallpaper.unknownSound" }, Codes(With(w => w.Sound = "changed")));   // what changes one of the game's plays by no name
            Assert.Empty(Codes(With(w => w.Sound = VanillaUiLibrary.SoundNames.First())));
        }
        Assert.NotEmpty(Codes(With(w => w.Pictures[0].Conditions[0].Params["name"] = "gone")));

        // Files that are not there, each said of where it is named.
        InGameSuitePacks.Png(_dir, "Wallpapers/a.png", 8, 8, Colors.Red);
        InGameSuitePacks.Png(_dir, "Wallpapers/n.png", 8, 8, Colors.Red);
        Assert.Empty(Codes(With(_ => { }), _dir));
        var missing = PackValidator.Validate(With(w =>
        {
            w.JiggleMask = "Wallpapers/gone.png";
            w.Layers.Add(new WallpaperLayerDef { SpritePath = "Wallpapers/gone.png" });
            w.Layers.Add(new WallpaperLayerDef());
            w.Desktop = new DesktopLookDef { Pictures = { new DesktopIconDef { Icon = "Star", SpritePath = "Wallpapers/gone.png" } } };
        }), _dir).Where(i => i.Where.StartsWith("wallpapers[", StringComparison.Ordinal)).Select(i => i.Where + " " + i.Code).ToList();
        Assert.Equal(new[] { "wallpapers[a].jiggleMask art.fileNotFound", "wallpapers[a].layers[0].spritePath art.fileNotFound", "wallpapers[a].layers[1].spritePath art.emptyPath",
                             "wallpapers[a].desktop.pictures[Star].spritePath art.fileNotFound" }, missing);
    }

    [Fact]
    public void AGifThatFillsTheGraphicsCardIsSaid()
    {
        void Frames(string gif, int count, int w, int h)
        {
            File.WriteAllBytes(Path.Combine(_dir, gif), new byte[] { 1 });
            string folder = Path.Combine(_dir, MediaKinds.FramesFolderFor(gif));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, MediaKinds.FramesManifest), JsonConvert.SerializeObject(new GifFrames.Decoded { Width = w, Height = h, Delays = Enumerable.Repeat(0.05, count).ToList() }));
        }
        Frames("long.gif", 60, 1920, 1080);
        Frames("short.gif", 60, 640, 360);
        ModPack With(string gif) { var pack = new ModPack { PackId = "wall.heavy" }; pack.Wallpapers.Add(new WallpaperDef { Key = "a", SpritePath = gif }); return pack; }
        Assert.Equal(new[] { "wallpaper.heavyGif" }, Codes(With("long.gif"), _dir));
        Assert.Empty(Codes(With("short.gif"), _dir));   // control
        Assert.Contains("474 MB", PackValidator.Validate(With("long.gif"), _dir).Single(i => i.Code == "wallpaper.heavyGif").Message);
    }

    [Fact]
    public void ARenameReachesItsSoundItsTrackAndItsConditions()
    {
        var pack = new ModPack { PackId = "wall.rename" };
        pack.Wallpapers.Add(Busy());
        pack.Wallpapers.Add(new WallpaperDef { Key = "other", Sound = "dong", Music = "other song" });
        Assert.Equal(1, ReferenceRenamer.Rename(pack, RefKind.Sfx, "ding", "bell"));
        Assert.Equal(1, ReferenceRenamer.Rename(pack, RefKind.Music, "song", "tune"));
        VariableRenamer.RenameReferences(pack, "night", "dark");
        var w = pack.Wallpapers[0];
        Assert.Equal(("bell", "tune", "dark"), (w.Sound, w.Music, w.Pictures[0].Conditions[0].Params["name"]));
        Assert.Equal(("dong", "other song"), (pack.Wallpapers[1].Sound, pack.Wallpapers[1].Music));   // control
        Assert.Equal(MusicUses.Kind.Wallpaper, Assert.Single(MusicUses.Of(pack, "tune")).Kind);
        Assert.Empty(MusicUses.Of(pack, "song"));
    }

    // ── What is drawn ───────────────────────────────────────────────────

    [Fact]
    public void ItsEdgesStayOutOfSightHoweverFarItGoes()
    {
        foreach (float move in new[] { 100f, -100f, WallpaperMotion.Most, 5000f })
            foreach (var (x, y) in new[] { (0f, 0f), (1f, 0f), (0f, 1f), (1f, 1f), (0.5f, 0.5f), (-3f, 9f) })
            {
                WallpaperMotion.Offset(move, x, y, out float right, out float up);
                float half = WallpaperMotion.Scale(move) / 2;
                Assert.True(half * WallpaperMotion.ScreenWidth - Math.Abs(right) >= WallpaperMotion.ScreenWidth / 2 - 0.01);
                Assert.True(half * WallpaperMotion.ScreenHeight - Math.Abs(up) >= WallpaperMotion.ScreenHeight / 2 - 0.01);
            }
        // The other way from the mouse, half as far up; below 0, with it; none, where it is.
        WallpaperMotion.Offset(100, 1, 1, out float r, out float u);
        Assert.Equal((-100f, -50f), (r, u));
        WallpaperMotion.Offset(-100, 1, 1, out r, out u);
        Assert.Equal((100f, 50f), (r, u));
        WallpaperMotion.Offset(0, 1, 1, out r, out u);
        Assert.Equal((0f, 0f, 1f), (r, u, WallpaperMotion.Scale(0)));
    }

    private const int W = 480, H = 270;

    private static WallpaperScene.Sheet SheetOf(Func<double, double, Color> paint, double move = 0)
    {
        var px = new byte[W * H * 4];
        for (int y = 0, i = 0; y < H; y++)
            for (int x = 0; x < W; x++, i += 4)
            {
                var c = paint((x + 0.5) / W, (y + 0.5) / H);
                px[i] = (byte)(c.B * c.A / 255); px[i + 1] = (byte)(c.G * c.A / 255); px[i + 2] = (byte)(c.R * c.A / 255); px[i + 3] = c.A;
            }
        var sheet = new WallpaperScene.Sheet { Move = move };
        sheet.Show(px, W, H, W);
        return sheet;
    }

    private static byte[] Draw(double mouseX, double mouseY, double time, params WallpaperScene.Sheet[] sheets)
    {
        var px = new byte[W * H * 4];
        WallpaperScene.Draw(sheets, null, mouseX, mouseY, time, px, W, H);
        return px;
    }

    private static Color At(byte[] px, double x, double y) { int i = ((int)(y * H) * W + (int)(x * W)) * 4; return Color.FromRgb(px[i + 2], px[i + 1], px[i]); }

    [Fact]
    public void EachPictureIsWhereTheMouseHasIt_AndALayerIsMixedInLight()
    {
        // A quarter each of the picture: red, green, blue, white from the left; at rest, as it is.
        Color Quarters(double x, double y) => x < 0.25 ? Colors.Red : x < 0.5 ? Colors.Lime : x < 0.75 ? Colors.Blue : Colors.White;
        var still = Draw(1, 1, 0, SheetOf(Quarters));
        Assert.Equal(new[] { Colors.Red, Colors.Lime, Colors.Blue, Colors.White }, new[] { 0.1, 0.3, 0.6, 0.9 }.Select(x => At(still, x, 0.5)));

        // 320 of 1920 is a sixth of the screen: with the mouse on the right the picture goes left. Its middle, between green and
        // blue, stands at a third of the screen, at the left edge it is still the picture.
        var moved = Draw(1, 0.5, 0, SheetOf(Quarters, 320));
        Assert.Equal((Colors.Lime, Colors.Blue), (At(moved, 1 / 3.0 - 0.02, 0.5), At(moved, 1 / 3.0 + 0.02, 0.5)));
        Assert.NotEqual(Colors.Black, At(moved, 0.999, 0.5));
        var other = Draw(0, 0.5, 0, SheetOf(Quarters, 320));
        Assert.Equal((Colors.Lime, Colors.Blue), (At(other, 2 / 3.0 - 0.02, 0.5), At(other, 2 / 3.0 + 0.02, 0.5)));

        // Half of white over black is 188 of 255, not 128.
        var mixed = Draw(0.5, 0.5, 0, SheetOf((_, _) => Colors.Black), SheetOf((x, _) => x < 0.5 ? Color.FromArgb(128, 255, 255, 255) : Color.FromArgb(0, 0, 0, 0)));
        Assert.InRange(At(mixed, 0.25, 0.5).R, 186, 190);
        Assert.Equal(Colors.Black, At(mixed, 0.75, 0.5));
    }

    [Fact]
    public void OnlyWhatItsMaskCoversJiggles()
    {
        WallpaperScene.Sheet Jiggling(bool masked)
        {
            var sheet = SheetOf(InGameSuitePacks.BusyPicture);
            if (!masked) return sheet;
            var mask = new byte[64 * 64 * 4];
            for (int i = 0; i < mask.Length; i += 4)
                if (i / 4 % 64 < 32) mask[i] = mask[i + 1] = mask[i + 2] = mask[i + 3] = 255;
            (sheet.Mask, sheet.MaskW, sheet.MaskH, sheet.Jiggle) = (mask, 64, 64, InGameSuitePacks.JigglyParams);
            return sheet;
        }
        double Differ(byte[] a, byte[] b, double from, double to)
        {
            double sum = 0; int n = 0;
            for (int y = 0; y < H; y++)
                for (int x = (int)(from * W); x < (int)(to * W); x++) { int i = (y * W + x) * 4; sum += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 2] - b[i + 2]); n++; }
            return sum / n;
        }
        byte[] now = Draw(0.5, 0.5, 1.3, Jiggling(true)), later = Draw(0.5, 0.5, 1.6, Jiggling(true)), still = Draw(0.5, 0.5, 1.3, Jiggling(false));
        Assert.True(Differ(now, still, 0, 0.45) > 2);
        Assert.True(Differ(now, later, 0, 0.45) > 2);
        Assert.Equal(0, Differ(now, still, 0.55, 1));
        Assert.Equal(0, Differ(Draw(0.5, 0.5, 1.6, Jiggling(false)), still, 0, 1));   // control
    }

    [Fact]
    public void TheDesktopIsDrawnAsTheWallpaperHasIt()
    {
        if (!VanillaUiLibrary.IsAvailable) return;
        static UiSprite Plain(Color c) => new(Enumerable.Range(0, 64 * 64).SelectMany(_ => new[] { c.B, c.G, c.R, (byte)255 }).ToArray(), 64, 64);
        byte[] Desk(GameDesktop.Look? look) => GameDesktop.Render(Plain(Colors.Black), DesktopParts.Icons | DesktopParts.Bar, 1, out _, out _, null, look)!;
        Color Pixel(byte[] px, int x, int y) { int i = (y * 1920 + x) * 4; return Color.FromRgb(px[i + 2], px[i + 1], px[i]); }
        long Sum(byte[] px, int channel, int x0, int y0, int x1, int y1) { long s = 0; for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) s += px[(y * 1920 + x) * 4 + channel]; return s; }

        var none = new Dictionary<string, UiSprite>();
        var games = Desk(null);
        Assert.Equal(games, Desk(new GameDesktop.Look(new DesktopLookDef(), none)));   // control: a look that says nothing
        Assert.Equal(Color.FromRgb(0x30, 0x40, 0x60), Pixel(Desk(new GameDesktop.Look(new DesktopLookDef { Bar = "#304060" }, none)), 1500, 5));
        // No blue left in the icons and their words, and their red as it was.
        var yellow = Desk(new GameDesktop.Look(new DesktopLookDef { Icons = "#FFFF00", Words = "#FFFF00" }, none));
        Assert.True(Sum(games, 0, 50, 60, 300, 500) > 100_000);
        Assert.Equal(0, Sum(yellow, 0, 50, 60, 300, 500));
        Assert.Equal(Sum(games, 2, 50, 60, 300, 500), Sum(yellow, 2, 50, 60, 300, 500));
        // An icon of the pack's, where the game has that one and nowhere else.
        var star = Desk(new GameDesktop.Look(new DesktopLookDef { Pictures = { new DesktopIconDef { Icon = "Star", SpritePath = "x" } } }, new Dictionary<string, UiSprite> { ["Star"] = Plain(Colors.Lime) }));
        var changed = Enumerable.Range(0, 1920 * 1080).Where(i => star[i * 4 + 1] != games[i * 4 + 1] || star[i * 4] != games[i * 4]).ToList();
        _out.WriteLine($"{changed.Count} pixels, {changed.Min(i => i % 1920)}-{changed.Max(i => i % 1920)} across, {changed.Min(i => i / 1920)}-{changed.Max(i => i / 1920)} down");
        Assert.InRange(changed.Count, 2000, 12000);
        Assert.True(changed.Max(i => i % 1920) - changed.Min(i => i % 1920) < 120);
        // The icons' colour is for the game's own: the pack's picture keeps its green, and its neighbours lose their blue.
        var both = Desk(new GameDesktop.Look(new DesktopLookDef { Icons = "#FF0000", Pictures = { new DesktopIconDef { Icon = "Star", SpritePath = "x" } } }, new Dictionary<string, UiSprite> { ["Star"] = Plain(Colors.Lime) }));
        int middle = (int)changed.Average(i => i % 1920), down = (int)changed.Average(i => i / 1920);
        Assert.Equal(Pixel(star, middle, down), Pixel(both, middle, down));
        Assert.Equal(Colors.Lime, Pixel(both, middle, down));
        Assert.NotEqual(Sum(star, 1, 50, 60, 300, down - 60), Sum(both, 1, 50, 60, 300, down - 60));   // control
    }
}
