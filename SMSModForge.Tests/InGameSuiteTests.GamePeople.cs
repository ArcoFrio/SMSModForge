using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SMSModForge.Model;
using Xunit;
using Looks = SMSModForge.Tests.InGameSuitePacks.Looks;

namespace SMSModForge.Tests;

/// <summary>The game's own people in its rooms, changed by a pack (2.0.0, Arco's visual round 2, R4).</summary>
public sealed partial class InGameSuiteTests
{
    /// <summary>
    /// The Mall, one of its groups put on and the others off, the interface and the busts off, the clock stopped: three
    /// frames with the changed people as the game has them, as the pack made them, and not drawn. What differs from the
    /// last is where each really is. A picture drawn over the game's file covers what the game's covered; its reflection,
    /// which shows an older picture with no file round it, has it as tall and in the same place; one of another shape is
    /// as tall as the person, on its feet; the game's own picture moved by a mask moves where the mask is white and stays
    /// where the game's was where it is black; a blink closes its eyes and opens them, and touches nothing round them.
    /// Controls: the person left alone, the one whose picture is missing (told in the log), and the game's own look.
    /// </summary>
    [Fact]
    public void S43_The_games_people_show_the_packs_pictures_masks_and_blinks_where_the_games_stood()
    {
        if (Off) return;
        var game = _s.InGame();
        string level = "5_Levels/" + Looks.PeopleLevel, group = level + "/" + Looks.PeopleGroup;
        var hidden = new List<string> { "9_MainCanvas" };
        var rects = new Dictionary<(string Who, string As), (int X0, int Y0, int X1, int Y1)>();
        var material = new Dictionary<(string Who, string As), string>();
        var frames = new Dictionary<string, (int W, int H, byte[] Bgra)>();
        string told;
        string[] all = { Looks.Dressed, Looks.DressedReflection, Looks.Wide, Looks.WideReflection, Looks.Moved, Looks.Blinks, Looks.Missing, Looks.LeftAlone };
        try
        {
            Travel(game, "vanilla:" + Looks.PeopleLevel, Looks.PeopleLevel);
            hidden.AddRange(OnBusts(game));
            string canvases = game.Ask("find-all *Canvas*");
            hidden.AddRange(canvases.Substring(canvases.IndexOf(':') + 1).Split(" | ", StringSplitOptions.RemoveEmptyEntries)
                                     .Select(p => p.Trim()).Where(p => p.Contains(level + "/")));
            foreach (var off in hidden) game.Ask("set-active " + off + " false");
            foreach (var g in new[] { "Group_1", "Group_3" }) game.Ask($"set-active {level}/NPCs/{g} false");
            game.Ask($"set-active {group} true");
            game.Ask("parallax rest");
            game.Ask("wait 1", 10);
            told = game.Ask("games-pictures " + level);

            // Its eyes open, then shut: the clock stopped as soon as the blink says so.
            foreach (var (eyes, solid) in new[] { ("open", "0"), ("shut", "1") })
            {
                game.AskUntil("games-pictures " + group + "/" + Looks.Blinks, s => s.Contains("blink=" + solid), 8);
                game.Ask("freeze on");
                Shot("pack-" + eyes);
                if (eyes == "open") game.Ask("freeze off");
            }
            foreach (var look in new[] { "pack", "game", "none" })
            {
                game.Ask("games-pictures-show " + look + " " + level);
                if (look != "none")
                    foreach (var who in all)
                    {
                        string said = material[(who, look)] = game.Ask("material " + group + "/" + who);
                        var m = Regex.Match(said, @"screen (-?\d+),(-?\d+) to (-?\d+),(-?\d+)");
                        rects[(who, look)] = (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value));
                    }
                Shot(look);
            }
            game.Ask("games-pictures-show pack " + level);
            Shot("later-a");
            game.Ask("freeze off");
            game.Ask("wait 0.4", 10);
            game.Ask("freeze on");
            Shot("later-b");
        }
        finally
        {
            game.Ask("freeze off");
            try { game.Ask("games-pictures-show pack " + level); } catch (BridgeError) { }
            foreach (var on in hidden) game.Ask("set-active " + on + " true");
            Travel(game, "vanilla:5_MyRoom", "5_MyRoom");
        }
        foreach (var line in told.Split(" | ")) _out.WriteLine("   " + line);
        foreach (var kv in material) _out.WriteLine($"   {kv.Key.Who} as {kv.Key.As}: {kv.Value}");

        void Shot(string name) => frames[name] = Png(Path.Combine(LookFolder(game.Ask("screen-look people-" + name, 15)), "screen.png"));

        // Who was given what, and who was not.
        string Told(string who) => told.Split(" | ").FirstOrDefault(l => l.Contains(Looks.PeopleGroup + "/" + who + " games=")) ?? "";
        Assert.Contains("games=no", Told(Looks.Dressed));
        Assert.Contains("given=True", Told(Looks.Dressed));
        Assert.Contains("games=no", Told(Looks.DressedReflection));
        Assert.Contains("given=False", Told(Looks.DressedReflection));
        Assert.Contains("games=no", Told(Looks.WideReflection));
        Assert.Contains("games=yes", Told(Looks.Blinks));
        Assert.Contains("games=yes", Told(Looks.Missing));
        Assert.Equal("", Told(Looks.LeftAlone));
        Assert.DoesNotContain("Group_1", told);
        Assert.Contains("'" + Looks.MissingPicture + "' is not in the pack", GameLog());

        // The materials: the characters' jiggle with the pack's mask for the one given one; nobody else's touched.
        Assert.Contains("Jiggle", Regex.Match(material[(Looks.Moved, "pack")], "shader=(.*?) mask=").Groups[1].Value);
        Assert.DoesNotContain("Jiggle", material[(Looks.Moved, "game")]);
        foreach (var who in all.Where(w => w != Looks.Moved))
            Assert.Equal(Regex.Match(material[(who, "game")], "shader=(.*?) mask=").Value, Regex.Match(material[(who, "pack")], "shader=(.*?) mask=").Value);

        var (w, h, none) = frames["none"];
        bool Differs(string a, int x, int y, byte[]? from = null, int by = 24)
        {
            var (p, q, i) = (frames[a].Bgra, from ?? none, (y * w + x) * 4);
            return Math.Abs(p[i] - q[i]) + Math.Abs(p[i + 1] - q[i + 1]) + Math.Abs(p[i + 2] - q[i + 2]) > by;
        }
        (int X0, int Y0, int X1, int Y1) OnScreen(string who, string a, int more = 0)
        {
            var r = rects[(who, a)];
            return (Math.Max(0, r.X0 - more), Math.Max(0, r.Y0 - more), Math.Min(w, r.X1 + more), Math.Min(h, r.Y1 + more));
        }
        static IEnumerable<(int X, int Y)> In((int X0, int Y0, int X1, int Y1) r)
        {
            for (int y = r.Y0; y < r.Y1; y++) for (int x = r.X0; x < r.X1; x++) yield return (x, y);
        }
        // Of what can be seen of the game's picture, how much the pack's covers. Not the other way about: dark clothes
        // on a dark sofa cannot be told from it, and a flat bright picture over them can.
        double Covers(string who, Func<int, bool>? columns = null, int aside = 0)
        {
            int games = 0, both = 0;
            foreach (var (x, y) in In(OnScreen(who, "game")))
            {
                if (columns != null && !columns(x) || !Differs("game", x, y)) continue;
                games++;
                if (x - aside >= 0 && Differs("pack", x - aside, y)) both++;
            }
            Assert.True(games > 500, $"{who}: {games} pixels of the game's picture can be seen");
            return (double)both / games;
        }
        (int X0, int Y0, int X1, int Y1) Box(string who, string a, int below)
        {
            var at = In(OnScreen(who, "game", 30)).Where(p => p.Y > below && Differs(a, p.X, p.Y)).ToList();
            Assert.True(at.Count > 1000, $"{who} as {a}: {at.Count} pixels of it are on the screen");
            // Past the odd pixel: the 1st and 99th hundredth.
            var xs = at.Select(p => p.X).OrderBy(v => v).ToArray();
            var ys = at.Select(p => p.Y).OrderBy(v => v).ToArray();
            return (xs[xs.Length / 100], ys[ys.Length / 100], xs[^(xs.Length / 100 + 1)], ys[^(ys.Length / 100 + 1)]);
        }
        double Magenta(string who, string a)
        {
            var b = frames[a].Bgra;
            var at = In(OnScreen(who, "game")).Where(p => Differs("pack", p.X, p.Y)).ToList();
            return at.Average(p => { int i = (p.Y * w + p.X) * 4; return (b[i] + b[i + 2]) / 2.0 - b[i + 1] - ((none[i] + none[i + 2]) / 2.0 - none[i + 1]); });
        }

        // Over the game's file: where the game's was, in its own colour.
        double over = Covers(Looks.Dressed), aside = Covers(Looks.Dressed, aside: 8);
        _out.WriteLine($"{Looks.Dressed}: {over:P1} of the game's is covered, {aside:P1} 8 pixels aside; magenta {Magenta(Looks.Dressed, "pack"):0} against {Magenta(Looks.Dressed, "game"):0}");
        Assert.True(over > 0.95, $"the picture over the game's file covers {over:P1} of where the game's stood");
        Assert.True(aside < 0.88, "control: it would cover it as well 8 pixels aside");
        Assert.Equal(rects[(Looks.Dressed, "game")], rects[(Looks.Dressed, "pack")]);
        Assert.True(Magenta(Looks.Dressed, "pack") > 60 && Magenta(Looks.Dressed, "game") < 30);
        // ...and in its reflection, as tall and in the same place (what of it is below the person's own feet).
        int feet = rects[(Looks.Dressed, "game")].Y1 + 2;
        var (was, now) = (Box(Looks.DressedReflection, "game", feet), Box(Looks.DressedReflection, "pack", feet));
        int tall = rects[(Looks.DressedReflection, "game")].Y1 - rects[(Looks.DressedReflection, "game")].Y0;
        _out.WriteLine($"{Looks.DressedReflection}: the game's {was}, the pack's {now}, {tall} tall; magenta {Magenta(Looks.DressedReflection, "pack"):0.0} against {Magenta(Looks.DressedReflection, "game"):0.0}");
        Assert.InRange(Math.Abs((was.X0 + was.X1) - (now.X0 + now.X1)) / 2.0, 0, tall * 0.06);
        Assert.InRange(Math.Abs(was.Y0 - now.Y0), 0, tall * 0.06);
        Assert.InRange(Math.Abs(was.Y1 - now.Y1), 0, tall * 0.06);
        Assert.True(Magenta(Looks.DressedReflection, "pack") > Magenta(Looks.DressedReflection, "game") + 10, "its reflection does not show the picture");

        // Another shape: as tall as the person, on its feet, about its middle.
        foreach (var who in new[] { Looks.Wide, Looks.WideReflection })
        {
            var (g, p) = (rects[(who, "game")], rects[(who, "pack")]);
            Assert.InRange(Math.Abs(g.Y0 - p.Y0) + Math.Abs(g.Y1 - p.Y1), 0, 3);
            Assert.InRange(Math.Abs((g.X0 + g.X1) - (p.X0 + p.X1)) / 2.0, 0, 2);
            Assert.Equal((double)Looks.WideW / Looks.WideH, (double)(p.X1 - p.X0) / (p.Y1 - p.Y0), 1);
            Assert.True(p.X1 - p.X0 > (g.X1 - g.X0) * 1.5, "control: the game's is as wide");
        }

        // The game's own picture with a mask: still where the mask is black - where the game has it - moving where it is white.
        // What the game draws is a part of a wide file; what moves is a copy of that part, where it lies in the file.
        var whole = rects[(Looks.Moved, "game")];
        var moved = rects[(Looks.Moved, "pack")];
        var cut = GamePeople.All.Single(p => p.Id == Looks.PeopleLevel + "/" + Looks.PeopleGroup + "/" + Looks.Moved).Node.SpriteRenderer!.Cut;
        Assert.True(cut.FileW > cut.W * 2, "control: its file is no wider than it");
        double scale = (whole.X1 - whole.X0) / (double)cut.FileW;
        Assert.InRange(moved.X0, whole.X0 + cut.X * scale - 1.5, whole.X0 + cut.X * scale + 1.5);
        Assert.InRange(moved.X1, whole.X0 + (cut.X + cut.W) * scale - 1.5, whole.X0 + (cut.X + cut.W) * scale + 1.5);
        Assert.InRange(moved.Y1, whole.Y1 - cut.Y * scale - 1.5, whole.Y1 - cut.Y * scale + 1.5);
        Assert.InRange(moved.Y0, whole.Y1 - (cut.Y + cut.H) * scale - 1.5, whole.Y1 - (cut.Y + cut.H) * scale + 1.5);
        int middle = (moved.X0 + moved.X1) / 2, edge = (moved.X1 - moved.X0) / 20;
        double still = Covers(Looks.Moved, x => x > middle + edge && x < moved.X1);
        double Changed(Func<int, bool> columns)
        {
            var at = In(OnScreen(Looks.Moved, "pack")).Where(p => columns(p.X) && Differs("later-a", p.X, p.Y)).ToList();
            return at.Count(p => Differs("later-b", p.X, p.Y, frames["later-a"].Bgra)) / (double)Math.Max(1, at.Count);
        }
        double moves = Changed(x => x < middle - edge), holds = Changed(x => x > middle + edge);
        _out.WriteLine($"{Looks.Moved}: its still half {still:P1} where the game has it; changed in 0.4 s: {moves:P1} of the white half, {holds:P1} of the black");
        Assert.True(still > 0.95, $"the still half covers {still:P1} of where the game's stood");
        Assert.True(moves > 0.05, "it does not move where its mask is white");
        Assert.True(holds < 0.02, "control: it moves where its mask is black");

        // The blink: its band, and nothing round it.
        var face = rects[(Looks.Blinks, "game")];
        double Share(double at, int from, int to) => from + at * (to - from);
        var band = (X0: (int)Share(Looks.LidLeft, face.X0, face.X1), Y0: (int)Share(Looks.LidTop, face.Y0, face.Y1),
                    X1: (int)Share(Looks.LidRight, face.X0, face.X1), Y1: (int)Share(Looks.LidBottom, face.Y0, face.Y1));
        double Green(string a) { var b = frames[a].Bgra; return In(band).Average(p => { int i = (p.Y * w + p.X) * 4; return b[i + 1] - (b[i] + b[i + 2]) / 2.0; }); }
        // Counted where a patch turned green, as a lid does (the pack's lids are pure green), not a lone pixel and not any
        // change: the clock runs between the two frames, and what moves on its own moves round the lids - the mall's
        // floating specks (2.0.0's first runs: 67 single pixels) and the NPC's own jiggle (the full run of 2026-12-12:
        // 118 pixels of her hair and arm changed, the band itself exactly where it belongs). A lid drawn out of its place
        // turns a patch green and is still counted: measured on that run's frames, one 30 pixels aside made 220.
        bool Blinked(int x, int y)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return false;
            int i = (y * w + x) * 4;
            byte[] shut = frames["pack-shut"].Bgra, open = frames["pack-open"].Bgra;
            return shut[i + 1] - (shut[i] + shut[i + 2]) / 2.0 - (open[i + 1] - (open[i] + open[i + 2]) / 2.0) > 40;
        }
        int round = In((band.X0 - 25, band.Y0 - 25, band.X1 + 25, band.Y1 + 25))
            .Where(p => p.X < band.X0 - 4 || p.X > band.X1 + 4 || p.Y < band.Y0 - 4 || p.Y > band.Y1 + 4)
            .Count(p => Blinked(p.X, p.Y)
                        && (Blinked(p.X - 1, p.Y) ? 1 : 0) + (Blinked(p.X + 1, p.Y) ? 1 : 0) + (Blinked(p.X, p.Y - 1) ? 1 : 0) + (Blinked(p.X, p.Y + 1) ? 1 : 0) >= 2);
        _out.WriteLine($"{Looks.Blinks}: green {Green("pack-open"):0} open, {Green("pack-shut"):0} shut, {Green("game"):0} the game's; {round} pixels changed round the lids");
        Assert.True(Green("pack-shut") > Green("pack-open") + 60, "the eyes do not shut");
        Assert.InRange(Math.Abs(Green("pack-open") - Green("game")), 0, 3);
        Assert.InRange(round, 0, 40);
    }

    private static string GameLog()
    {
        using var f = new FileStream(Path.Combine(GameRun.TestCopy!, "BepInEx", "LogOutput.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(f);
        return r.ReadToEnd();
    }
}
