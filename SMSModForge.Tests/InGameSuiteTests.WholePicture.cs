using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// Pictures moved by a mask are drawn whole in the game (after 1.10.1, the author: "if there's too much movement on the
/// shader, some times the image gets clipped out. This is an issue that we've had for a long time, and I wanted
/// ModForge to fix this for the whole game"; and "It's cut off because the shader made it go up past an internal
/// threshold, and when she moves down again we can see the correct corner").
/// </summary>
public sealed partial class InGameSuiteTests
{
    /// <summary>
    /// The mask place's whole-picture object (InGameSuitePacks.Looks.MaskWhole): a magenta square in the middle of a
    /// clear picture, Unity's own mesh round it (a place's object is made with the outline), its jiggle carrying every
    /// pixel the same way off where it stands - a sixth of the picture across - always. In the game, the interface and
    /// the busts off: the square is drawn whole where the jiggle carries it, as many magenta pixels as a quarter of the
    /// picture. The control: with the plugin's whole-picture meshes off (the bridge's <c>whole-mesh off</c>), the
    /// outline cuts off what the jiggle carries past it - well under that. And outside drawing the sprite keeps its
    /// own mesh (a 2D shadow is made from it): more than the four points of the whole picture, before and after.
    /// </summary>
    [Fact]
    public void S40_A_picture_the_jiggle_carries_past_its_outline_is_drawn_whole()
    {
        if (Off) return;
        var game = _s.InGame();
        string token = "pack:" + InGameSuitePacks.Looks.Id + "." + InGameSuitePacks.Looks.MaskPlaceKey;
        var hidden = new List<string> { "9_MainCanvas" };
        string where, said, whole, cut, before, after, onAgain;
        try
        {
            Travel(game, token, "_" + InGameSuitePacks.Looks.MaskPlaceObject);
            string levelPath = "5_Levels/" + game.Ask("level").Split(' ').Last().Trim();
            string canvases = game.Ask("find-all *Canvas*");
            hidden.AddRange(canvases.Substring(canvases.IndexOf(':') + 1).Split(" | ", StringSplitOptions.RemoveEmptyEntries)
                                     .Select(p => p.Trim()).Where(p => p.Contains(levelPath + "/")));
            hidden.AddRange(OnBusts(game));
            foreach (var off in hidden) game.Ask("set-active " + off + " false");
            game.Ask("wait 1", 10);
            string path = levelPath + "/" + InGameSuitePacks.Looks.MaskWhole;
            before = game.Ask("whole-mesh on " + path);
            said = game.Ask("material " + path);
            where = said;
            whole = LookFolder(game.Ask("screen-look whole-on", 15));
            game.Ask("whole-mesh off");
            game.Ask("wait 0.3", 10);
            cut = LookFolder(game.Ask("screen-look whole-off", 15));
            after = game.Ask("whole-mesh " + path);
        }
        finally
        {
            onAgain = game.Ask("whole-mesh on");
            foreach (var on in hidden) game.Ask("set-active " + on + " true");
            Travel(game, "vanilla:5_MyRoom", "5_MyRoom");
        }
        _out.WriteLine("   " + where);
        _out.WriteLine("   with the meshes whole: " + before);
        _out.WriteLine("   without: " + after);
        Assert.Contains("Jiggle", Regex.Match(said, @"shader=(.*?)(?= mask=)").Groups[1].Value);

        // Outside drawing, the sprite's own mesh: Unity's outline of the square, not the whole picture.
        static int Points(string s) => int.Parse(Regex.Match(s, @"points=(\d+)").Groups[1].Value);
        static int Whole(string s) => int.Parse(Regex.Match(s, @"whole=(\d+)").Groups[1].Value);
        Assert.True(Points(before) > 4, "the object's sprite is the whole picture outside drawing: " + before);
        Assert.Equal(Points(before), Points(after));
        Assert.True(Whole(before) > 0, "no picture was drawn whole in the frame before: " + before);
        Assert.Equal(0, Whole(after));
        Assert.StartsWith("on whole=", onAgain);

        // The magenta drawn over the object's picture, against the square's own size there.
        var m = Regex.Match(where, @"screen (-?\d+),(-?\d+) to (-?\d+),(-?\d+)");
        int x0 = int.Parse(m.Groups[1].Value), y0 = int.Parse(m.Groups[2].Value);
        int x1 = int.Parse(m.Groups[3].Value), y1 = int.Parse(m.Groups[4].Value);
        double square = (x1 - x0) * (double)(y1 - y0) / 4;
        int Magenta(string folder)
        {
            var (w, h, px) = Png(Path.Combine(folder, "screen.png"));
            int n = 0;
            for (int y = Math.Max(0, y0); y < Math.Min(h, y1); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(w, x1); x++)
                {
                    int i = (y * w + x) * 4;
                    // The square itself (253/54/252 as the room lights it), not the glow round it: the game's
                    // bloom tints the dark beside it purple, and counting that made a whole square a third larger.
                    if (px[i + 2] > 200 && px[i] > 200) n++;
                }
            return n;
        }
        int drawn = Magenta(whole), clipped = Magenta(cut);
        _out.WriteLine($"the picture on screen {x0},{y0} to {x1},{y1}; its square {square:0} pixels; magenta drawn whole {drawn} ({drawn / square:P1}), cut {clipped} ({clipped / square:P1})");
        Assert.InRange(drawn / square, 0.9, 1.1);
        Assert.True(clipped / square < 0.85, $"control: without whole meshes the square is not cut ({clipped / square:P1}) - the check cannot tell");
    }

    /// <summary>
    /// The mask place's past-the-edge object (InGameSuitePacks.Looks.MaskPastEdge): a magenta square four texels short
    /// of its picture's right edge, the same jiggle carrying it a sixth of the picture to the right - past the edge.
    /// In the game, the interface and the busts off: the square is drawn whole, out past its picture, by the strip
    /// beside that edge (PastTheEdge), in the square's own colour - as many pixels of it as the whole square. The
    /// control: with the strips off (the bridge's <c>past-edge off</c>), the picture's edge cuts it - well under that.
    /// </summary>
    [Fact]
    public void S41_A_picture_the_jiggle_carries_past_its_own_edge_is_drawn_there()
    {
        if (Off) return;
        var game = _s.InGame();
        string token = "pack:" + InGameSuitePacks.Looks.Id + "." + InGameSuitePacks.Looks.MaskPlaceKey;
        var hidden = new List<string> { "9_MainCanvas" };
        string where, said, shown, cut, on, off, onAgain;
        try
        {
            Travel(game, token, "_" + InGameSuitePacks.Looks.MaskPlaceObject);
            string levelPath = "5_Levels/" + game.Ask("level").Split(' ').Last().Trim();
            string canvases = game.Ask("find-all *Canvas*");
            hidden.AddRange(canvases.Substring(canvases.IndexOf(':') + 1).Split(" | ", StringSplitOptions.RemoveEmptyEntries)
                                     .Select(p => p.Trim()).Where(p => p.Contains(levelPath + "/")));
            hidden.AddRange(OnBusts(game));
            foreach (var hide in hidden) game.Ask("set-active " + hide + " false");
            game.Ask("past-edge on");
            game.Ask("wait 1", 10);
            string path = levelPath + "/" + InGameSuitePacks.Looks.MaskPastEdge;
            said = game.Ask("material " + path);
            where = said;
            on = game.Ask("past-edge");
            shown = LookFolder(game.Ask("screen-look edge-on", 15));
            game.Ask("past-edge off");
            game.Ask("wait 0.3", 10);
            off = game.Ask("past-edge");
            cut = LookFolder(game.Ask("screen-look edge-off", 15));
        }
        finally
        {
            onAgain = game.Ask("past-edge on");
            foreach (var show in hidden) game.Ask("set-active " + show + " true");
            Travel(game, "vanilla:5_MyRoom", "5_MyRoom");
        }
        _out.WriteLine("   " + where);
        _out.WriteLine("   with the strips: " + on + "; without: " + off);
        Assert.Contains("Jiggle", Regex.Match(said, @"shader=(.*?)(?= mask=)").Groups[1].Value);
        static int Strips(string s) => int.Parse(Regex.Match(s, @"strips=(\d+)").Groups[1].Value);
        Assert.True(Strips(on) > 0, "no strip was drawn past a picture's edge: " + on);
        Assert.Equal(0, Strips(off));
        Assert.StartsWith("on ", onAgain);

        // The square's own magenta over the picture and as far again to its right, against the square's size there.
        var m = Regex.Match(where, @"screen (-?\d+),(-?\d+) to (-?\d+),(-?\d+)");
        int x0 = int.Parse(m.Groups[1].Value), y0 = int.Parse(m.Groups[2].Value);
        int x1 = int.Parse(m.Groups[3].Value), y1 = int.Parse(m.Groups[4].Value);
        int size = InGameSuitePacks.Looks.WholeSize;
        double square = (x1 - x0) * (double)(size - InGameSuitePacks.Looks.EdgeGap - InGameSuitePacks.Looks.EdgeSquareLeft) / size
                        * (y1 - y0) / 2;
        // Left of the square's own half of the picture, and past the picture's left edge, nothing of it: a picture that
        // repeats brought back there what the jiggle carried past the right edge (a place's objects did, until S41).
        int Magenta(string folder, out int pastEdge, out int wrapped)
        {
            var (w, h, px) = Png(Path.Combine(folder, "screen.png"));
            int n = 0;
            pastEdge = 0;
            wrapped = 0;
            int half = x0 + (x1 - x0) / 2;
            for (int y = Math.Max(0, y0); y < Math.Min(h, y1); y++)
                for (int x = Math.Max(0, x0 - (x1 - x0)); x < Math.Min(w, x1 + (x1 - x0)); x++)
                {
                    int i = (y * w + x) * 4;
                    if (!(px[i + 2] > 200 && px[i] > 200)) continue;
                    if (x < half) { wrapped++; continue; }
                    n++;
                    if (x >= x1) pastEdge++;
                }
            return n;
        }
        int drawn = Magenta(shown, out int outside, out int wrappedOn), clipped = Magenta(cut, out int outsideCut, out int wrappedOff);
        _out.WriteLine($"the picture on screen {x0},{y0} to {x1},{y1}; its square {square:0} pixels; drawn with the strips {drawn} ({drawn / square:P1}, {outside} past the edge, {wrappedOn} on the far side), without {clipped} ({clipped / square:P1}, {outsideCut} past it, {wrappedOff} on the far side)");
        Assert.Equal(0, wrappedOn);
        Assert.Equal(0, wrappedOff);
        Assert.InRange(drawn / square, 0.9, 1.1);
        Assert.True(outside > 0.1 * square, "nothing of the square was drawn past its picture's edge");
        Assert.Equal(0, outsideCut);
        Assert.True(clipped / square < 0.85, $"control: without the strips the square is not cut ({clipped / square:P1}) - the check cannot tell");
    }

    /// <summary>
    /// The game's own bust (Anna_YellowSexy) gets the strips too, and they only carry her on: in the room, the game's
    /// clock stopped, a frame with the strips and one without. Strips are drawn for her (her picture is read from the
    /// graphics card, a frame or two after she is first drawn); inside her picture the two frames are the same pixel
    /// for pixel (a strip never draws over the picture); outside it they differ only where the jiggle carried her out
    /// - not by a band along an edge, which is what a strip past art the edge cuts (her torso at the bottom) would
    /// draw: the edge's own pixels over again, all the way out. That the strips do draw what the jiggle carries out is
    /// S41's; this holds them to harming nothing on a picture of the game's own.
    /// </summary>
    [Fact]
    public void S42_The_games_own_bust_is_carried_on_past_its_edges_and_nothing_else()
    {
        if (Off) return;
        var game = _s.InGame();
        const string root = "2_Bust_Manager/Anna_YellowSexy";
        string where, on, off, withStrips, without;
        game.Ask("set-active " + root + " true");
        try
        {
            game.Ask("past-edge on");
            game.Ask("wait 1", 10);
            game.Ask("freeze on");
            game.Ask("wait 0.3", 10);
            where = game.Ask("material " + root + "/MBase1");
            on = game.Ask("past-edge");
            withStrips = LookFolder(game.Ask("screen-look anna-strips", 15));
            game.Ask("past-edge off");
            game.Ask("wait 0.3", 10);
            off = game.Ask("past-edge");
            without = LookFolder(game.Ask("screen-look anna-plain", 15));
        }
        finally
        {
            game.Ask("past-edge on");
            game.Ask("freeze off");
            game.Ask("set-active " + root + " false");
        }
        _out.WriteLine("   " + where);
        _out.WriteLine("   with the strips: " + on + "; without: " + off);
        static int Strips(string s) => int.Parse(Regex.Match(s, @"strips=(\d+)").Groups[1].Value);
        Assert.True(Strips(on) > 0, "no strip was drawn for the game's bust: " + on);
        Assert.Equal(0, Strips(off));

        var m = Regex.Match(where, @"screen (-?\d+),(-?\d+) to (-?\d+),(-?\d+)");
        int x0 = int.Parse(m.Groups[1].Value), y0 = int.Parse(m.Groups[2].Value);
        int x1 = int.Parse(m.Groups[3].Value), y1 = int.Parse(m.Groups[4].Value);
        var (w, h, a) = Png(Path.Combine(withStrips, "screen.png"));
        var (_, _, b) = Png(Path.Combine(without, "screen.png"));
        int inside = 0, insideChanged = 0, outsideChanged = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                bool changed = Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 40;
                // A pixel's worth in from the picture's edge each way: its bounds on screen are rounded.
                bool within = x >= x0 + 1 && x < x1 - 1 && y >= y0 + 1 && y < y1 - 1;
                bool near = x >= x0 - 1 && x < x1 + 1 && y >= y0 - 1 && y < y1 + 1;
                if (within) { inside++; if (changed) insideChanged++; }
                else if (!near && changed) outsideChanged++;
            }
        double area = (x1 - x0) * (double)(y1 - y0);
        _out.WriteLine($"her picture on screen {x0},{y0} to {x1},{y1}: inside, {insideChanged} of {inside} pixels differ; outside, {outsideChanged} ({outsideChanged / area:P2} of her picture's size)");
        Assert.True(inside > 1000, "her picture is not on the screen: " + where);
        Assert.Equal(0, insideChanged);
        Assert.True(outsideChanged < 0.02 * area, $"outside her picture the strips changed {outsideChanged} pixels - a band along an edge, not what the jiggle carried out");
    }
}
