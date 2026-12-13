using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.Rendering;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>What a wallpaper does while it is up (2.0.0, WA1), in the game, held to the editor's own drawing of it.</summary>
public sealed partial class InGameSuiteTests
{
    private const string PcDesktop = "9_MainCanvas/Desktop", WallpaperChoice = "9_MainCanvas/Wallpaperselection";

    /// <summary>Puts a wallpaper up as a player does, from the game's own list. "0" is the game's first.</summary>
    private static void PutUp(GameRun game, string which)
    {
        string button = which.Length == 1 ? which : $"pack:{InGameSuitePacks.Story.Id}.{which}";
        game.Ask($"set-active {WallpaperChoice} true");
        game.Ask("wait 0.3", 10);
        game.Ask($"press {WallpaperChoice}/UI_Core/List/WallpaperButton ({button})");
        game.Ask($"set-active {WallpaperChoice} false");
    }

    private static double Light(byte stored) { double c = stored / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }

    /// <summary>A painted picture as the editor reads one: premultiplied BGRA, rows from the top.</summary>
    private static WallpaperScene.Sheet SheetOf(Func<double, double, Color> paint, double move, int w = 960, int h = 540)
    {
        var px = new byte[w * h * 4];
        for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i += 4)
            {
                var c = paint((x + 0.5) / w, (y + 0.5) / h);
                px[i] = (byte)(c.B * c.A / 255); px[i + 1] = (byte)(c.G * c.A / 255); px[i + 2] = (byte)(c.R * c.A / 255); px[i + 3] = c.A;
            }
        var sheet = new WallpaperScene.Sheet { Move = move };
        sheet.Show(px, w, h, 1920);
        return sheet;
    }

    private static UiSprite SpriteOf(Func<double, double, Color> paint, int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i += 4)
            {
                var c = paint((x + 0.5) / w, (y + 0.5) / h);
                px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = c.A;
            }
        return new UiSprite(px, w, h);
    }

    /// <summary>
    /// E6: the picture where the mouse has it, the layer over it, the desktop's colours and an icon's picture, as the editor draws
    /// them; another picture at night; its lines; its sound and its track; and all of it the game's again with another put up.
    /// Controls: the same comparison with the mouse elsewhere, and with the look left out.
    /// </summary>
    [Fact]
    public void E6_A_wallpaper_moves_with_the_mouse_and_dresses_the_desktop_as_the_editor_draws_it()
    {
        if (Off) return;
        var game = _s.InGame();
        const string id = InGameSuitePacks.Story.Id;
        string folder = Path.Combine(Path.GetDirectoryName(_s.Report)!, "preview-vs-game");
        Directory.CreateDirectory(folder);
        string[] dressed = { "Internetbar/Image", "Buttons/Logout/Image", "Buttons/Logout/Text (TMP)", "Buttons/Star/Image", "Image" };
        string Dress() => string.Join("\n", dressed.Select(d => d + ": " + game.Ask($"{(d.EndsWith("(TMP)", StringComparison.Ordinal) ? "text-info" : "image-info")} {PcDesktop}/{d}")));

        game.Ask("resolution 1920 1080");
        game.Ask($"pset {id} wallNight false");
        PutUp(game, "0");
        game.Ask($"set-active {PcDesktop} true");
        try
        {
            game.Ask($"set-active {PcDesktop}/Desktop_SpamAds false");
            game.Ask("wait 1", 10);
            string games = Dress(), musicBefore = game.Ask("music Mafia");
            Assert.Contains("playing False", musicBefore);

            game.Ask("wallpaper mouse 0.9 0.2");
            game.Ask("scene-show");     // what was heard until now
            PutUp(game, "busy");
            game.Ask("wait 1", 10);
            string heard = game.Ask("scene-show");
            _out.WriteLine(heard);
            string state = game.Ask("wallpaper");
            _out.WriteLine(state);
            Assert.Contains("up=1 ", state);
            Assert.Contains("file=Wallpapers/busy.png drawn=True size=960x540", state);
            Assert.NotEqual(games, Dress());
            Assert.Contains("playing True", game.Ask("music Mafia"));

            // The lines off, as they move by themselves: they are held on their own below.
            game.Ask($"set-active {PcDesktop}/Image false");
            game.Ask("wait 0.5", 10);
            var bare = ReadPicture(TakeShot(game, "busy"), out int gw, out int gh);
            game.Ask($"set-active {PcDesktop}/Image true");
            game.Ask("wait 0.5", 10);
            var lined = ReadPicture(TakeShot(game, "busylines"), out _, out _);

            var look = InGameSuitePacks.BusyLook(Path.Combine(folder, "look"));
            var pictures = new Dictionary<string, UiSprite> { ["Star"] = SpriteOf((x, y) => Math.Abs(x * 4 - Math.Round(x * 4)) < 0.03 ? Colors.White : Color.FromRgb(0x90, 0x20, 0x60), 64, 64) };
            byte[] Preview(double mouseX, double mouseY, GameDesktop.Look? with, bool night = false)
            {
                var over = new WallpaperScene.Sheet();
                over.Show(GameDesktop.Render(null, DesktopParts.Icons | DesktopParts.Bar, 1, out int w, out int h, null, with)!, w, h, w);
                Assert.Equal((gw, gh), (w, h));
                var px = new byte[w * h * 4];
                WallpaperScene.Draw(new[] { SheetOf(night ? InGameSuitePacks.BusyNight : InGameSuitePacks.BusyPicture, 120), SheetOf(InGameSuitePacks.BusyLayer, -60) }, over, mouseX, mouseY, 0, px, w, h);
                return px;
            }
            var mine = Preview(0.9, 0.2, new GameDesktop.Look(look, pictures));
            WritePicture(bare, gw, gh, Path.Combine(folder, "busy-game.png"));
            WritePicture(mine, gw, gh, Path.Combine(folder, "busy-preview.png"));
            WritePicture(Difference(bare, mine), gw, gh, Path.Combine(folder, "busy-difference.png"));
            var elsewhere = Preview(0.1, 0.8, new GameDesktop.Look(look, pictures));
            var plain = Preview(0.9, 0.2, null);
            foreach (var (name, box, without) in new[]
                     {
                         ("bar", new UiRect(0, 0, gw, 46), plain), ("icons on the left", new UiRect(50, 60, 250, 440), plain),
                         ("icons on the right", new UiRect(1760, 60, 150, 320), plain), ("wallpaper", new UiRect(320, 60, 1400, 1000), elsewhere),
                     })
            {
                double same = MeanDifference(bare, mine, gw, box), control = MeanDifference(bare, without, gw, box);
                _out.WriteLine($"{name}: {same:0.00} from the game; without, {control:0.00}");
                Assert.True(same < PictureTolerance + 1, $"The {name} is not as the game draws it: {same:0.0}, pictures in {folder}");
                Assert.True(control > 2 * same, $"Control: the {name} without its part came out as near the game ({control:0.0}).");
            }

            // The lines: twice the game's, in their colour. How much of it each row has, in light: from the blue, which the colour
            // is full of, and from the red, which it has little of (lines of another colour agree on one of the two at most).
            foreach (var (channel, full) in new[] { (0, Light(0xFF)), (2, Light(0x40)) })
            {
                var shares = new List<double>();
                for (int y = 520; y < 700; y++)
                {
                    double sum = 0; int n = 0;
                    for (int x = 1000; x < 1700; x++)
                    {
                        int i = (y * gw + x) * 4 + channel;
                        double from = Light(bare[i]), to = Light(lined[i]);
                        if (Math.Abs(full - from) < 0.2) continue;
                        sum += (to - from) / (full - from); n++;
                    }
                    if (n > 200) shares.Add(sum / n);
                }
                _out.WriteLine($"lines, channel {channel}: at most {shares.Max():0.000} of their colour, at least {shares.Min():0.000}");
                Assert.InRange(shares.Max(), 2 * GameDesktop.LineAlpha - 0.025, 2 * GameDesktop.LineAlpha + 0.025);
                Assert.InRange(shares.Min(), -0.01, 0.03);
            }

            // Night.
            game.Ask($"pset {id} wallNight true");
            game.Ask("wait 1", 10);
            Assert.Contains("file=Wallpapers/busynight.png drawn=True", game.Ask("wallpaper"));
            game.Ask($"set-active {PcDesktop}/Image false");
            game.Ask("wait 0.3", 10);
            var nightGame = ReadPicture(TakeShot(game, "busynight"), out _, out _);
            game.Ask($"set-active {PcDesktop}/Image true");
            var middle = new UiRect(320, 60, 1400, 1000);
            double night = MeanDifference(nightGame, Preview(0.9, 0.2, new GameDesktop.Look(look, pictures), night: true), gw, middle), day = MeanDifference(nightGame, mine, gw, middle);
            _out.WriteLine($"night: {night:0.00}; the day's, {day:0.00}");
            Assert.True(night < PictureTolerance && day > 3 * night);

            // Another put up: the game's, to the last colour, and the room's music in place of the wallpaper's.
            PutUp(game, "0");
            game.Ask("wait 0.5", 10);
            Assert.Equal(games, Dress());
            Assert.Contains("up=0", game.Ask("wallpaper"));
            Assert.Contains("playing False", game.Ask("music Mafia"));
            Assert.Contains("faucet", heard, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("faucet", game.Ask("scene-show"), StringComparison.OrdinalIgnoreCase);   // control: the game's own has no sound of the pack's
        }
        finally
        {
            game.Ask("wallpaper mouse off");
            game.Ask($"pset {id} wallNight false");
            PutUp(game, "0");
            game.Ask($"set-active {PcDesktop}/Image true");
            game.Ask($"set-active {PcDesktop} false");
            game.Ask("resolution 960 540");
        }
    }

    /// <summary>E8: what its mask covers jiggles, as the editor draws it at the same moment, and the rest stands still. Control:
    /// the same picture drawn without its jiggle.</summary>
    [Fact]
    public void E8_A_wallpaper_jiggles_where_its_mask_says()
    {
        if (Off) return;
        var game = _s.InGame();
        string folder = Path.Combine(Path.GetDirectoryName(_s.Report)!, "preview-vs-game");
        Directory.CreateDirectory(folder);
        game.Ask("resolution 1920 1080");
        game.Ask($"set-active {PcDesktop} true");
        try
        {
            game.Ask($"set-active {PcDesktop}/Desktop_SpamAds false");
            game.Ask($"set-active {PcDesktop}/Image false");
            PutUp(game, "jiggly");
            game.Ask("wait 1", 10);
            game.Ask("freeze on");
            string state = game.Ask("wallpaper");
            _out.WriteLine(state);
            double time = double.Parse(Regex.Match(state, @"time=([\d.]+)").Groups[1].Value, CultureInfo.InvariantCulture);
            var drawn = ReadPicture(TakeShot(game, "jiggly"), out int w, out int h);

            byte[] Preview(bool jiggles)
            {
                var sheet = SheetOf(InGameSuitePacks.BusyPicture, 0);
                if (jiggles)
                {
                    var mask = new byte[256 * 256 * 4];
                    for (int y = 0, i = 0; y < 256; y++)
                        for (int x = 0; x < 256; x++, i += 4)
                        {
                            var c = InGameSuitePacks.JigglyMask((x + 0.5) / 256, (y + 0.5) / 256);
                            mask[i] = c.B; mask[i + 1] = c.G; mask[i + 2] = c.R; mask[i + 3] = c.A;
                        }
                    (sheet.Mask, sheet.MaskW, sheet.MaskH, sheet.Jiggle) = (mask, 256, 256, InGameSuitePacks.JigglyParams);
                }
                var px = new byte[w * h * 4];
                WallpaperScene.Draw(new[] { sheet }, null, 0.5, 0.5, time, px, w, h);
                return px;
            }
            var mine = Preview(true);
            var still = Preview(false);
            WritePicture(drawn, w, h, Path.Combine(folder, "jiggly-game.png"));
            WritePicture(mine, w, h, Path.Combine(folder, "jiggly-preview.png"));
            WritePicture(Difference(drawn, mine), w, h, Path.Combine(folder, "jiggly-difference.png"));
            var covered = new UiRect(330, 100, 580, 900);
            var rest = new UiRect(1000, 100, 720, 900);
            double same = MeanDifference(drawn, mine, w, covered), control = MeanDifference(drawn, still, w, covered), beside = MeanDifference(drawn, still, w, rest);
            _out.WriteLine($"jiggling: {same:0.00} from the game, without it {control:0.00}; beside the mask {beside:0.00}");
            Assert.True(same < PictureTolerance, $"It does not jiggle as the editor draws it: {same:0.0}, pictures in {folder}");
            Assert.True(control > 3 * same, $"Control: standing still came out as near the game ({control:0.0}).");
            Assert.True(beside < 2, $"What the mask leaves alone has moved ({beside:0.0}).");
        }
        finally
        {
            game.Ask("freeze off");
            PutUp(game, "0");
            game.Ask($"set-active {PcDesktop}/Image true");
            game.Ask($"set-active {PcDesktop} false");
            game.Ask("resolution 960 540");
        }
    }

    /// <summary>E7: a GIF and a video go from picture to picture, and stand for themselves in the list. Control: a still one does not
    /// change.</summary>
    [Fact]
    public void E7_A_wallpaper_of_moving_pictures_moves()
    {
        if (Off) return;
        var game = _s.InGame();
        game.Ask($"set-active {PcDesktop} true");
        try
        {
            game.Ask($"set-active {PcDesktop}/Desktop_SpamAds false");   // the game puts them anywhere, the middle too
            string[] Seen(string which)
            {
                PutUp(game, which);
                game.Ask("wait 0.6", 10);
                var seen = new HashSet<string>();
                for (int i = 0; i < 16; i++)
                {
                    var px = ReadPicture(TakeShot(game, "moving"), out int w, out int h);
                    int at = (h / 2 * w + w / 2) * 4;
                    int blue = px[at], red = px[at + 2];
                    seen.Add(red > blue + 80 ? "red" : blue > red + 80 ? "blue" : $"neither (#{red:X2}{px[at + 1]:X2}{blue:X2})");
                }
                _out.WriteLine(which + ": " + string.Join(", ", seen) + " | " + game.Ask("wallpaper"));
                return seen.OrderBy(s => s).ToArray();
            }
            Assert.Equal(new[] { "blue", "red" }, Seen("moving"));
            Assert.Equal(new[] { "blue", "red" }, Seen("film"));
            Assert.Single(Seen("sunset"));
            Assert.Equal("#DD2222FF", Field(Find(game, $"{WallpaperChoice}/UI_Core/List/WallpaperButton (pack:{InGameSuitePacks.Story.Id}.moving)"), "texel"));
            // The video's, taken as the list showed it: its first, as near as a video keeps a colour.
            game.Ask($"set-active {WallpaperChoice} true");
            string film = "-";
            for (int i = 0; i < 20 && film.Length < 7; i++)
            {
                game.Ask("wait 0.3", 10);
                film = Field(Find(game, $"{WallpaperChoice}/UI_Core/List/WallpaperButton (pack:{InGameSuitePacks.Story.Id}.film)"), "texel");
            }
            game.Ask($"set-active {WallpaperChoice} false");
            Assert.True(film.Length >= 7, "The video's button has no picture, with the list open for six seconds.");
            _out.WriteLine("the video's button: " + film);
            Assert.InRange(Convert.ToInt32(film.Substring(1, 2), 16), 0xC8, 0xF0);
            Assert.InRange(Convert.ToInt32(film.Substring(5, 2), 16), 0x10, 0x38);
        }
        finally
        {
            PutUp(game, "0");
            game.Ask($"set-active {PcDesktop} false");
        }
    }
}
