using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SMSModForge.Model;
using SMSModForge.Shared;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>What actions and conditions can do since 2.0.0, in the game (<see cref="InGameSuitePacks.Steps"/>).</summary>
public sealed partial class InGameSuiteTests
{
    private const string StepsId = InGameSuitePacks.Steps.Id;

    [Fact]
    public void Q1_A_set_of_actions_runs_where_it_is_called_and_what_follows_waits_for_it()
    {
        if (Off) return;
        var game = _s.InGame();
        game.Ask($"pset {StepsId} setGo true");
        Assert.Equal("a1", VarSoon(game, StepsId, "setRan", "a1"));
        // The set waits half a second, the set it runs another half at its end; then the first goes on, then the rule.
        Assert.Equal("a123z", VarSoon(game, StepsId, "setRan", "a123z"));

        // One that runs itself runs once, and what follows it still runs.
        game.Ask($"pset {StepsId} loopGo true");
        Assert.Equal("xe", VarSoon(game, StepsId, "loopRan", "xe"));
        game.Ask("wait 1", 10);
        Assert.Equal("xe", game.PackVar(StepsId, "loopRan"));
        Assert.Equal("a123z", game.PackVar(StepsId, "setRan"));   // and nothing of the first ran again
    }

    [Fact]
    public void Q2_An_action_with_Only_if_runs_when_its_conditions_hold_as_its_turn_comes()
    {
        if (Off) return;
        var game = _s.InGame();
        Assert.Equal("", game.PackVar(StepsId, "ifRan"));
        game.Ask($"pset {StepsId} ifGo true");
        Assert.Equal("y", VarSoon(game, StepsId, "ifRan", "y"));   // "y" asks for what the action before it did; "n", its opposite, is left out
        game.Ask("wait 1", 10);
        Assert.Equal("y", game.PackVar(StepsId, "ifRan"));
    }

    [Fact]
    public void Q3_A_variable_is_multiplied_kept_within_limits_given_a_random_number_and_held_to_a_range_and_a_list()
    {
        if (Off) return;
        var game = _s.InGame();
        game.Ask($"pset {StepsId} sumGo true");
        Assert.Equal("bo", VarSoon(game, StepsId, "asked", "bo"));   // the two that do not hold would have written a dash
        Assert.Equal(7.5, double.Parse(game.PackVar(StepsId, "product"), CultureInfo.InvariantCulture), 3);
        Assert.Equal("20", game.PackVar(StepsId, "kept"));
        Assert.InRange(Num(game, StepsId, "rolled"), 4, 6);
        Assert.Equal("10", game.PackVar(StepsId, "ten"));   // asking changes nothing
    }

    /// <summary>Turns one of the pack's rules on, which writes what it finds in <paramref name="into"/>, and reads it.</summary>
    private static string Asked(GameRun game, string rule, string into, string expected)
    {
        game.Ask($"pset {StepsId} {into}");
        game.Ask($"pset {StepsId} {rule} false");
        game.Ask("wait 0.5", 10);
        game.Ask($"pset {StepsId} {rule} true");
        VarSoon(game, StepsId, into, expected);
        game.Ask("wait 0.5", 10);
        return game.PackVar(StepsId, into);
    }

    /// <summary>The wallpapers on when the PC is opened, as the game's own desktop script shows them.</summary>
    private string OnThePc(GameRun game)
    {
        SeeConversationsThrough(game);
        game.Ask($"set-active {PcDesktop} true");
        try
        {
            game.Ask("wait 1", 10);
            string on = game.Ask($"children {PcDesktop}/Wallpaper");
            _out.WriteLine(on);
            return string.Join(" + ", on.Substring(on.IndexOf(": ", StringComparison.Ordinal) + 2).Split(" | ").Select(p => p.Substring(p.LastIndexOf('/') + 1)));
        }
        finally { game.Ask($"set-active {PcDesktop} false"); }
    }

    private static void Go(GameRun game, string rule)
    {
        game.Ask($"pset {StepsId} {rule} false");
        game.Ask("wait 0.3", 10);
        game.Ask($"pset {StepsId} {rule} true");
        game.Ask("wait 0.3", 10);
    }

    [Fact]
    public void Q7_The_PCs_wallpaper_is_selected_and_the_players_own_comes_back_through_a_save()
    {
        if (Off) return;
        var game = _s.InGame();
        string mine = $"pack:{StepsId}.{InGameSuitePacks.Steps.PcOne}", games = InGameSuitePacks.Steps.PcGames;
        string was = game.Ask("gget Core[Wallpaper]").Split(" = ")[1];
        SeeConversationsThrough(game);
        try
        {
            PutUp(game, "1");
            Assert.Equal("Wallpaper (1)", OnThePc(game));
            Assert.Equal("p", Asked(game, "pcAsk", "pcRan", "p"));

            Go(game, "pcMine");
            Assert.Equal(mine, OnThePc(game));
            Assert.Equal("m", Asked(game, "pcAsk", "pcRan", "m"));
            // It is selected, and that is all: the player's list does not offer it.
            game.Ask($"set-active {WallpaperChoice} true");
            game.Ask("wait 0.5", 10);
            string offered = Find(game, $"{WallpaperChoice}/UI_Core/List/WallpaperButton ({mine})");
            game.Ask($"set-active {WallpaperChoice} false");
            Assert.StartsWith("False", Field(offered, "active"));
            Go(game, "pcGame");
            Assert.Equal(games, OnThePc(game));
            Assert.Equal("g", Asked(game, "pcAsk", "pcRan", "g"));
            Go(game, "pcWrong");
            Assert.Equal(games, OnThePc(game));
            // Back over both: to the player's, not to the pack's first.
            Go(game, "pcBack");
            Assert.Equal("Wallpaper (1)", OnThePc(game));
            Assert.Equal("p", Asked(game, "pcAsk", "pcRan", "p"));

            // The player chooses another after the pack did: theirs, with nothing to go back to. The same when what they
            // choose is the very one the pack had selected.
            Go(game, "pcMine");
            PutUp(game, "0");
            Go(game, "pcBack");
            Assert.Equal("Wallpaper (0)", OnThePc(game));
            Go(game, "pcGame");
            PutUp(game, "4");
            Assert.Equal("gp", Asked(game, "pcAsk", "pcRan", "gp"));
            Go(game, "pcBack");
            Assert.Equal(games, OnThePc(game));

            // Through a save: the pack's is still selected, and the player's own is still known.
            Go(game, "pcMine");
            var before = DateTime.Now;
            OpenSaveMenu(game);
            game.Ask("save-row 1 Button (1)");
            UntilSaved(game, 1, before);
            game.Ask("wait 1", 10);
            LoadTheTestSave(game);
            Assert.Equal(mine, OnThePc(game));
            Assert.Equal("m", Asked(game, "pcAsk", "pcRan", "m"));
            Go(game, "pcBack");
            Assert.Equal(games, OnThePc(game));
        }
        finally
        {
            Go(game, "pcBack");
            game.Ask($"gset Core[Wallpaper] {was}");
        }
    }

    [Fact]
    public void Q8_Another_pack_is_installed_by_its_id_and_at_least_a_version()
    {
        if (Off) return;
        Assert.Equal("abcd", Asked(_s.InGame(), "packsGo", "packsRan", "abcd"));
    }

    /// <summary>Where the picture is, by the plugin: what is going, and the place it is drawn at.</summary>
    private (string Going, string Screen, CameraPicture Picture, bool Changed) CameraNow(GameRun game)
    {
        string said = game.Ask("camera");
        _out.WriteLine(said);
        var m = Regex.Match(said, @"going \[(.*?)\]; screen (.*?); picture (\S+) (\S+); bars (\S+);.*projection (changed|the game's);");
        Assert.True(m.Success, said);
        double[] N(int group) => m.Groups[group].Value.TrimEnd(';').Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        double[] a = N(3), b = N(4);
        return (m.Groups[1].Value, m.Groups[2].Value, new CameraPicture { XX = a[0], XY = a[1], X0 = a[2], YX = b[0], YY = b[1], Y0 = b[2], Bars = N(5)[0] }, m.Groups[6].Value == "changed");
    }

    /// <summary>How alike the screen is to what was there before, drawn at a place: 1 is the same picture. Only where what
    /// was on the screen before ends up; each point is the middle of a few pixels, as a zoom draws finer ones.</summary>
    private static double Alike(byte[] before, byte[] after, int w, int h, CameraPicture at)
    {
        double Light(byte[] px, double x, double y)
        {
            double sum = 0;
            int cx = (int)(x * w), cy = (int)(y * h);
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    int i = (Math.Clamp(cy + dy, 0, h - 1) * w + Math.Clamp(cx + dx, 0, w - 1)) * 4;
                    sum += px[i] + px[i + 1] + px[i + 2];
                }
            return sum;
        }
        var a = new List<double>();
        var b = new List<double>();
        for (double y = 0.02; y < 0.98; y += 0.01)
            for (double x = 0.02; x < 0.98; x += 0.01)
            {
                at.Back(2 * x - 1, 1 - 2 * y, out double ox, out double oy);
                if (Math.Abs(ox) > 0.97 || Math.Abs(oy) > 0.97) continue;
                a.Add(Light(before, (ox + 1) / 2, (1 - oy) / 2));
                b.Add(Light(after, x, y));
            }
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Count; i++) { ab += (a[i] - ma) * (b[i] - mb); aa += (a[i] - ma) * (a[i] - ma); bb += (b[i] - mb) * (b[i] - mb); }
        return ab / Math.Sqrt(aa * bb);
    }

    private static double[] RowLight(byte[] px, int w, int h, params double[] at)
        => at.Select(y => Enumerable.Range(0, w).Average(x => (px[((int)(y * h) * w + x) * 4] + px[((int)(y * h) * w + x) * 4 + 1] + px[((int)(y * h) * w + x) * 4 + 2]) / 3.0)).ToArray();

    [Fact]
    public void Q9_The_whole_picture_is_zoomed_slid_tilted_mirrored_and_shaken_until_it_is_cleared()
    {
        if (Off) return;
        var game = _s.InGame();
        SeeConversationsThrough(game);
        Do("clear");
        var nothing = new CameraPicture { XX = 1, YY = 1 };
        // The game's own screens are drawn over the picture, and would stay where they are.
        game.Ask("set-active 9_MainCanvas false");
        game.Ask("parallax rest");
        game.Ask("freeze on");
        try
        {
            game.Ask("wait 0.5", 10);
            var before = Shot("camera-before", out int w, out int h);
            Assert.False(CameraNow(game).Changed);
            foreach (var (step, expected) in new[]
                     {
                         ("zoom", (Math.Log(2), -0.4, 0.4, 0.0, 0.0, 0.0, false)), ("out", (Math.Log(0.8), 0, 0, 0, 0, 0, false)),
                         ("slide", (0, 0, 0, 0.1, -0.05, 0, false)), ("tilt", (0, 0, 0, 0, 0, 12, false)), ("over", (0.0, 0.0, 0.0, 0.0, 0.0, 0.0, true)),
                     })
            {
                Do(step);
                var now = CameraNow(game);
                Assert.True(now.Changed, step);
                var asked = new MoveOrder { Move = step is "out" ? "zoom" : step is "over" ? "flip" : step, Once = false, Seconds = 0, HideEdges = step == "tilt",
                                              To = new MovePose { Zoom = expected.Item1, SpotX = expected.Item2, SpotY = expected.Item3, X = expected.Item4, Y = expected.Item5, Angle = expected.Item6, FlipX = expected.Item7 ? 1 : 0 } };
                var sums = new MoveState(CameraMoves.Kinds);
                sums.Start(asked);
                sums.Advance(0);
                var where = CameraMoves.Picture(sums, (double)w / h);
                Assert.Equal(where.XX, now.Picture.XX, 3);
                Assert.Equal(where.X0, now.Picture.X0, 3);
                var after = Shot("camera-" + step, out _, out _);
                double drawn = Alike(before, after, w, h, where), still = Alike(before, after, w, h, nothing);
                _out.WriteLine($"{step}: {drawn:0.000} where it should be, {still:0.000} where it was");
                Assert.True(drawn > 0.97, step);
                Assert.True(still < 0.9, step);
                Do("clear");
                Assert.False(CameraNow(game).Changed);
                Assert.True(Alike(before, Shot("camera-cleared", out _, out _), w, h, nothing) > 0.995, step);
            }

            // The film's bars, over the picture; the picture between them is where it was. Against the picture just
            // before them: the first check after the game starts saw the room still brightening (2.0.0, 100 to 109).
            double[] rows = { 0.06, 0.5, 0.94 };
            var unbarred = RowLight(Shot("camera-unbarred", out _, out _), w, h, rows);
            Do("bars");
            var barred = RowLight(Shot("camera-bars", out _, out _), w, h, rows);
            Assert.Equal(0, barred[0], 1);
            Assert.Equal(0, barred[2], 1);
            Assert.Equal(unbarred[1], barred[1], 0);
            Assert.True(unbarred[0] > 3 && unbarred[2] > 3);
            Do("clear");

            // The map is drawn by the same camera, and is shown as it is: its buttons would leave the screen.
            Do("zoom");
            Assert.True(CameraNow(game).Changed);
            game.Ask("set-active World_Map true");
            game.Ask("wait 0.2", 10);
            Assert.False(CameraNow(game).Changed);
            game.Ask("set-active World_Map false");
            game.Ask("wait 0.2", 10);
            Assert.True(CameraNow(game).Changed);
            Do("clear");
        }
        finally
        {
            game.Ask("freeze off");
            game.Ask("set-active World_Map false");
            // Back to rest, as the suite holds it from the start: "parallax run" here let every level follow the
            // mouse for the rest of the run, and the place checks after it (S11, S13, S14) saw their lamps drift.
            game.Ask("parallax rest");
            game.Ask("set-active 9_MainCanvas true");
        }

        // Played once, it is over by itself. Kept, it goes on until it is cleared, over a zoom too.
        Do("shake", 0.3);
        Assert.Equal("shake once", CameraNow(game).Going);
        game.Ask("wait 1.2", 10);
        var over = CameraNow(game);
        Assert.Equal("", over.Going);
        Assert.False(over.Changed);
        Do("shaking", 2.5);
        Do("zoom");
        var places = Enumerable.Range(0, 6).Select(_ => CameraNow(game)).ToList();
        Assert.All(places, p => Assert.Contains("shake kept", p.Going));
        Assert.True(places.Select(p => p.Picture.Y0).Distinct().Count() >= 4, "It stands still.");
        Do("calm", 0.5);
        Assert.Equal("zoom kept", CameraNow(game).Going);
        Do("clear");
        Assert.False(CameraNow(game).Changed);

        void Do(string step, double wait = 0.2)
        {
            game.Ask($"pset {StepsId} camera_{step} false");
            game.Ask("wait 0.2", 10);
            game.Ask($"pset {StepsId} camera_{step} true");
            game.Ask("wait " + wait.ToString(CultureInfo.InvariantCulture), 10);
        }
        byte[] Shot(string name, out int wide, out int high) => ReadPicture(TakeShot(game, name), out wide, out high);
    }

    private sealed record TrackState(bool On, string Clip, double Volume, double Gain, double Speed, bool Playing, double At, double Muffled);

    /// <summary>One of the player's tracks as it is now.</summary>
    private TrackState TrackNow(GameRun game, string name)
    {
        string said = game.Ask("music " + name);
        _out.WriteLine(said);
        double N(string what, double otherwise)
        {
            var m = Regex.Match(said, " " + what + @" ([\d.]+)");
            return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : otherwise;
        }
        return new TrackState(said.Contains("=on ", StringComparison.Ordinal), Regex.Match(said, " clip (.+?) volume ").Groups[1].Value, N("volume", -1), N("gain", 1), N("speed", 1),
                         said.Contains(" playing True", StringComparison.Ordinal), N("at", -1), N("muffled to", 0));
    }

    /// <summary>Has the pack do one of <see cref="InGameSuitePacks.Steps.MusicSteps"/>.</summary>
    private static void Music(GameRun game, string step, double wait = 0.3)
    {
        game.Ask($"pset {StepsId} music_{step} false");
        game.Ask("wait 0.3", 10);
        game.Ask($"pset {StepsId} music_{step} true");
        game.Ask("wait " + wait.ToString(CultureInfo.InvariantCulture), 10);
    }

    [Fact]
    public void Q6_The_music_is_switched_gone_back_to_turned_down_slowed_muffled_paused_and_stopped()
    {
        if (Off) return;
        var game = _s.InGame();
        const string a = InGameSuitePacks.Steps.TrackA, b = InGameSuitePacks.Steps.TrackB;
        SeeConversationsThrough(game);
        try
        {
            Music(game, "room");
            Music(game, "toA", 2);
            var set = TrackNow(game, a);
            Assert.True(set.On && set.Playing && set.At > 1);
            Assert.Equal(0, set.Muffled);
            Assert.False(TrackNow(game, VanillaMusic.Default).On);

            // What is done to it...
            Music(game, "half");
            Assert.Equal(set.Volume / 2, TrackNow(game, a).Volume, 2);
            Music(game, "loud");
            var loud = TrackNow(game, a);
            Assert.Equal(set.Volume * 3, loud.Volume * loud.Gain, 2);
            Music(game, "slow");
            Music(game, "wall");
            var changed = TrackNow(game, a);
            Assert.Equal(0.5, changed.Speed / set.Speed, 2);
            Assert.Equal(MusicDo.Closed, changed.Muffled, 0);
            Music(game, "down", 1);
            double going = TrackNow(game, a).Volume * TrackNow(game, a).Gain;
            Assert.InRange(going, set.Volume * 0.1, set.Volume * 2.8);
            game.Ask("wait 1.5", 10);
            Assert.Equal(0, TrackNow(game, a).Volume, 2);

            // ...lasts until the track changes: the next plays as it is set, and so does this one when it is back, from
            // where it was.
            double left = TrackNow(game, a).At;
            Music(game, "toB", 0.4);
            Assert.True(TrackNow(game, a).On, "The old track went before its fade was over.");
            Assert.True(TrackNow(game, b).On);
            game.Ask("wait 2", 10);
            Assert.False(TrackNow(game, a).On);
            var next = TrackNow(game, b);
            Assert.Equal((1.0, 0.0, 1.0), (next.Speed, next.Muffled, next.Gain));
            Assert.True(next.Volume > 0.05);
            Music(game, "back", 0.5);
            var back = TrackNow(game, a);
            Assert.True(back.On && back.Playing && !TrackNow(game, b).On);
            Assert.Equal((set.Volume, set.Speed, 0.0, 1.0), (back.Volume, back.Speed, back.Muffled, back.Gain));
            Assert.InRange(back.At, left, left + 4);

            // Paused, it stays where it is and goes on from there.
            Music(game, "pause");
            var paused = TrackNow(game, a);
            game.Ask("wait 1", 10);
            Assert.True(paused.On && !paused.Playing);
            Assert.Equal(paused.At, TrackNow(game, a).At, 2);
            Music(game, "goOn", 1);
            var on = TrackNow(game, a);
            Assert.True(on.Playing && on.At > paused.At + 0.5);
            Assert.Equal(set.Volume, on.Volume, 2);
            Music(game, "again", 0.2);
            Assert.InRange(TrackNow(game, a).At, 0, 1.5);

            // Stopped, nothing plays, and the one before is the one that stopped; before that, the room's.
            game.Ask("wait 2", 10);
            Music(game, "stop");
            Assert.False(TrackNow(game, a).On);
            Assert.False(TrackNow(game, VanillaMusic.Default).On);
            Music(game, "backAgain", 0.2);
            var fresh = TrackNow(game, a);
            Assert.True(fresh.On && fresh.Playing);
            Assert.InRange(fresh.At, 0, 1.5);   // told not to go on from where it was
            Music(game, "back");
            Assert.True(TrackNow(game, VanillaMusic.Default).On);
            Assert.False(TrackNow(game, a).On);
        }
        finally { Music(game, "room"); }
    }

    /// <summary>Where the Post's magenta is in a picture of the game, in shares of it from the top left; nothing of it: zeros.</summary>
    private static (double Left, double Top, double Right, double Bottom, int Count) MagentaIn(byte[] px, int w, int h)
    {
        int left = w, top = h, right = -1, bottom = -1, count = 0;
        for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i += 4)
            {
                int b = px[i], g = px[i + 1], r = px[i + 2];
                if (Math.Min(r, b) < 80 || Math.Min(r, b) < 2 * g) continue;
                count++;
                left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
        return count == 0 ? default : ((double)left / w, (double)top / h, (right + 1.0) / w, (bottom + 1.0) / h, count);
    }

    /// <summary>What the Animate action has going on an object, where its own scripts have it and where it was drawn.</summary>
    private (string Going, float X, float Y, float Turned, float DrawnX, float DrawnY, float DrawnTurned) AnimatedNow(GameRun game, string path)
    {
        string said = game.Ask("animated " + path);
        _out.WriteLine(said);
        if (said.StartsWith("nothing; at ", StringComparison.Ordinal)) return default;
        var m = Regex.Match(said, @"\[(.*?)\].*; at (\S+),(\S+) turned (\S+) scaled \S+; drawn at (\S+),(\S+) turned (\S+) ");
        Assert.True(m.Success, said);
        float N(int group) => float.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);
        return (m.Groups[1].Value, N(2), N(3), N(4), N(5), N(6), N(7));
    }

    [Fact]
    public void Q10_Things_and_characters_are_animated_over_where_they_are_until_it_is_cleared()
    {
        if (Off) return;
        var game = _s.InGame();
        TravelToStage(game);
        SeeConversationsThrough(game);
        const string post = StageLevel + "/Post", inner = StageLevel + "/Holder/Inner";
        Do("clear");

        // ── Drawn where it should be, and as it was once cleared ──
        game.Ask("set-active 9_MainCanvas false");
        game.Ask("parallax rest");
        game.Ask("freeze on");
        try
        {
            game.Ask("wait 0.5", 10);
            string built = Find(game, post);
            var (x0, y0) = XY(Field(built, "local"));
            var before = Shot("animate-before");
            Assert.True(before.Count > 500, "The Post is not in the picture.");
            double wide = before.Right - before.Left, high = before.Bottom - before.Top, middle = (before.Left + before.Right) / 2;
            // A picture of 100 x 200, twice as high as wide, at the size the game draws the room's things.
            Near((float)(wide * 19.2 * 2), (float)(high * 10.8), "how high the Post is drawn", 0.06f);

            // Leaning: its foot stays, its head goes to the right, and it turned for nobody but the picture.
            Do("lean");
            var lean = Shot("animate-lean");
            var now = AnimatedNow(game, post);
            Assert.Equal("lean kept around bottom", now.Going);
            Near(x0, now.X, "where its scripts have it");
            Near(0, now.Turned, "how its scripts have it turned");
            Near(330, now.DrawnTurned, "leaning 30 degrees", 0.1f);
            Near(330, float.Parse(Field(Find(game, post), "rotz"), CultureInfo.InvariantCulture), "read as it is drawn", 0.1f);
            double radians = Math.PI / 6, side = wide * 19.2;   // how wide it is in the game's units; it is twice that high
            Near((float)(before.Bottom + Math.Sin(radians) * 0.5 * side / 10.8), (float)lean.Bottom, "its lower corner", 0.006f);
            Near((float)(middle + (Math.Cos(radians) * 0.5 + Math.Sin(radians) * 2) * side / 19.2), (float)lean.Right, "its head", 0.006f);
            Do("clear");
            Same(before, Shot("animate-cleared"));
            Assert.Equal(Field(built, "local"), Field(Find(game, post), "local"));

            // Twice as large, around its middle: that is what suits growing.
            Do("grow");
            var large = Shot("animate-grow");
            Near((float)(2 * wide), (float)(large.Right - large.Left), "twice as wide", 0.006f);
            Near((float)(2 * high), (float)(large.Bottom - large.Top), "twice as high", 0.006f);
            Near((float)((before.Top + before.Bottom) / 2), (float)((large.Top + large.Bottom) / 2), "its middle", 0.006f);
            // Two at once, and one of them ended by its own sort being cleared would leave the other: both are there.
            Do("lean");
            Assert.Contains("grow kept", AnimatedNow(game, post).Going);
            Assert.Contains("lean kept", AnimatedNow(game, post).Going);
            Do("clear");
            Same(before, Shot("animate-cleared"));

            // Coloured: magenta under red light is red, and its own colour is untouched by it afterwards.
            Do("tint");
            Assert.Equal(0, Shot("animate-tint").Count);
            Do("clear");
            Same(before, Shot("animate-cleared"));
            Assert.Contains("colour #FFFFFF alpha 1 ", Field(Find(game, post), "sprite"));

            // Turned over, a plain picture is where it was, and the other way round.
            Do("over");
            var over = Shot("animate-over");
            Near((float)before.Left, (float)over.Left, "turned over on the spot", 0.004f);
            Assert.StartsWith("-1,1", Field(Find(game, post), "scale"));
            Do("clear");

            // Gone off the left of the screen, where it stays.
            Do("leave");
            Assert.Equal(0, Shot("animate-left").Count);
            Assert.StartsWith("True/", Field(Find(game, post), "active"));
            Near(x0, AnimatedNow(game, post).X, "where its scripts have it, gone");
            Do("clear");
            Same(before, Shot("animate-cleared"));

            // What has no picture of its own: what is in it, each to that much of its own.
            string alpha = Field(Find(game, inner), "sprite");
            float own = Alpha(alpha);
            Do("dim");
            Near(own / 2, Alpha(Field(Find(game, inner), "sprite")), "half of its own opacity", 0.011f);
            Do("bright");
            Near(own, Alpha(Field(Find(game, inner), "sprite")), "its own opacity again", 0.011f);

            void Same((double Left, double Top, double Right, double Bottom, int Count) a, (double Left, double Top, double Right, double Bottom, int Count) b)
            {
                Near((float)a.Left, (float)b.Left, "left of it", 0.002f);
                Near((float)a.Top, (float)b.Top, "top of it", 0.002f);
                Near((float)a.Right, (float)b.Right, "right of it", 0.002f);
                Near((float)a.Bottom, (float)b.Bottom, "bottom of it", 0.002f);
            }
        }
        finally
        {
            game.Ask("freeze off");
            game.Ask("parallax rest");   // as the suite holds it: see Q9
            game.Ask("set-active 9_MainCanvas true");
        }

        // ── Played once, it ends by itself; kept, it goes on until it is cleared ──
        Assert.Equal(default, AnimatedNow(game, post));
        Do("hop", 0.2);
        var hop = AnimatedNow(game, post);
        Assert.Equal("hop once around bottom", hop.Going);
        Assert.True(hop.DrawnY > hop.Y + 0.05f, "It does not leave the ground.");
        game.Ask("wait 1", 10);
        Assert.Equal(default, AnimatedNow(game, post));

        Do("tremble", 1);
        var shaken = Enumerable.Range(0, 6).Select(_ => AnimatedNow(game, post)).ToList();
        Assert.All(shaken, s => Assert.Contains("tremble kept", s.Going));
        Assert.True(shaken.Select(s => s.DrawnX - s.X).Distinct().Count() >= 4, "It stands still.");
        Do("lean");
        Do("calm", 0.6);
        Assert.Equal("lean kept around bottom", AnimatedNow(game, post).Going);
        Do("clear");

        // Round and round; stopped where it is; then back.
        Do("turn", 0.3);
        float one = AnimatedNow(game, post).DrawnTurned;
        game.Ask("wait 0.4", 10);
        float two = AnimatedNow(game, post).DrawnTurned;
        float turned = ((one - two) % 360f + 360f) % 360f;   // the clock's way is down
        Assert.True(turned > 40f && turned < 200f, $"At a turn in 2 seconds, it turned {turned} degrees in 0.4 and a command.");
        Do("stop", 0.4);
        float three = AnimatedNow(game, post).DrawnTurned;
        game.Ask("wait 0.5", 10);
        var stopped = AnimatedNow(game, post);
        Near(three, stopped.DrawnTurned, "stopped where it was", 0.1f);
        Assert.Equal("turn stopped around middle", stopped.Going);
        Do("clear");
        Assert.Equal(default, AnimatedNow(game, post));

        // Moved two to the right, there a while, and home again. Coming in from the right, it ends where it is.
        var home = XY(Field(Find(game, post), "home"));
        Do("away", 0.5);
        Near(home.X + 2, XY(Field(Find(game, post), "home")).X, "moved to the right", 0.1f);
        game.Ask("wait 1.2", 10);
        Near(home.X, XY(Field(Find(game, post), "home")).X, "home again", 0.05f);
        Do("enter", 0.1);
        var coming = AnimatedNow(game, post);
        Assert.True(coming.DrawnX > coming.X + 2, "It does not come from the right.");
        game.Ask("wait 0.8", 10);
        Assert.Equal(default, AnimatedNow(game, post));

        // ── Part of a screen ──
        const string hud = InGameSuitePacks.Steps.OfTheHud;
        Do("hud");
        var onHud = AnimatedNow(game, hud);
        Assert.Equal("lean kept around middle", onHud.Going);
        Near(340, onHud.DrawnTurned, "a button leaning 20 degrees", 0.1f);
        Near(onHud.X, onHud.DrawnX, "around its middle, it stays", 1f);
        Do("hudBack");
        Near(0, float.Parse(Field(Find(game, hud), "rotz"), CultureInfo.InvariantCulture), "the button upright again", 0.01f);

        // ── A character, in whichever outfit they are ──
        string day = "2_Bust_Manager/" + InGameSuitePacks.Steps.DanaDay, night = "2_Bust_Manager/" + InGameSuitePacks.Steps.DanaNight;
        Begin(game, StepsId, "wear");
        Assert.True(ActiveSoon(game, day, true), "Dana is not out.");
        Do("dana");
        Assert.Equal("lean kept around bottom", AnimatedNow(game, day).Going);
        Assert.Equal(default, AnimatedNow(game, night));
        game.Ask("next");
        game.AskUntil("line", l => l.Contains("By night."), 6);
        Assert.True(ActiveSoon(game, night, true), "Dana did not change.");
        game.Ask("wait 0.3", 10);
        var changed = AnimatedNow(game, night);
        Assert.Equal("lean kept around bottom", changed.Going);
        Near(340, changed.DrawnTurned, "leaning in the other outfit", 0.1f);
        Assert.Equal(default, AnimatedNow(game, day));
        Near(0, float.Parse(Field(Find(game, day), "rotz"), CultureInfo.InvariantCulture), "the outfit left upright", 0.01f);
        Do("danaBack");
        Assert.Equal(default, AnimatedNow(game, night));
        SeeConversationsThrough(game);

        void Do(string step, double wait = 0.2)
        {
            game.Ask($"pset {StepsId} animate_{step} false");
            game.Ask("wait 0.2", 10);
            game.Ask($"pset {StepsId} animate_{step} true");
            game.Ask("wait " + wait.ToString(CultureInfo.InvariantCulture), 10);
        }
        (double Left, double Top, double Right, double Bottom, int Count) Shot(string name)
        {
            var px = ReadPicture(TakeShot(game, name), out int w, out int h);
            var found = MagentaIn(px, w, h);
            _out.WriteLine($"{name}: {found}");
            return found;
        }
        static float Alpha(string sprite) => float.Parse(Regex.Match(sprite, @"alpha (\S+)").Groups[1].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>The game's calendar moved, and put back whatever comes of it.</summary>
    private void WithCalendar(GameRun game, Action<int> then)
    {
        string[] names = { "Core[Day]", "Core[Dayname]", "Core[DaysPassed]", "Core_2[year-season]", "Core_2[year-day]" };
        var was = names.Select(n => { string said = game.Ask("gget " + n); return said.Substring(said.IndexOf(" = ", StringComparison.Ordinal) + 3).Trim(); }).ToArray();
        _out.WriteLine(string.Join(", ", names.Zip(was, (n, v) => n + " = " + v)));
        try { then(int.Parse(was[2], CultureInfo.InvariantCulture)); }
        finally
        {
            for (int i = 0; i < names.Length; i++) game.Ask($"gset {names[i]} {was[i]}");
            game.Ask($"pset {StepsId} __lastRefreshDaysPassed {was[2]}");
        }
    }

    /// <summary>The game's count of days moved to <paramref name="day"/>, and the pack's day turned with it. With no night
    /// slept, the rules of every pack wait for one: that is what holds them between the calendar and the morning.</summary>
    private static void OnDay(GameRun game, int day)
    {
        game.Ask($"gset Core[DaysPassed] {day}");
        game.Ask($"pset {StepsId} __lastRefreshDaysPassed {day}");
    }

    [Fact]
    public void Q4_The_day_is_the_games_own_and_days_are_counted_since_a_variable_changed()
    {
        if (Off) return;
        var game = _s.InGame();
        WithCalendar(game, passed =>
        {
            game.Ask("gset Core[Day] 3");
            game.Ask("gset Core[Dayname] Wednesday");
            game.Ask("gset Core_2[year-season] 3");
            game.Ask("gset Core_2[year-day] 17");
            Assert.Equal("wsdhgv", Asked(game, "dayGo", "dayRan", "wsdhgv"));
            // Away, the game calls it the weekend and leaves the day's number where it was.
            game.Ask("gset Core[Dayname] Weekend");
            Assert.Equal("t", Asked(game, "tripGo", "dayRan", "t"));

            // Nothing has changed "gift" yet; then today, a day on, two days on. "never" holds at no time.
            Assert.Equal("", Asked(game, "sinceGo", "sinceRan", "0"));
            game.Ask($"pset {StepsId} gift true");
            Assert.Equal("0", Asked(game, "sinceGo", "sinceRan", "0"));
            OnDay(game, passed + 1);
            Assert.Equal("1", Asked(game, "sinceGo", "sinceRan", "1"));
            OnDay(game, passed + 2);
            game.Ask($"pset {StepsId} gift true");   // the value it has: no change
            Assert.Equal("2", Asked(game, "sinceGo", "sinceRan", "2"));
        });
    }

    [Fact]
    public void Q5_A_conversation_is_played_once_it_has_ended_the_packs_and_the_games()
    {
        if (Off) return;
        var game = _s.InGame();
        SeeConversationsThrough(game);
        Assert.Equal("", Asked(game, "playedGo", "playedRan", "e"));

        Begin(game, StepsId, "chat");
        game.Ask("wait-dialogue-end 20", 30);
        Assert.Equal("et", Asked(game, "playedGo", "playedRan", "et"));
        Begin(game, StepsId, "chat");
        game.Ask("wait-dialogue-end 20", 30);
        Assert.Equal("et2", Asked(game, "playedGo", "playedRan", "et2"));

        // One of the game's, started by nothing of the pack's: not while it is on, and then so.
        game.Ask("vanilla-dialogue " + InGameSuitePacks.Steps.GameConversation);
        string line = game.AskUntil("line", l => l.StartsWith(InGameSuitePacks.Steps.GameConversation + " ", StringComparison.Ordinal), 12);
        Assert.StartsWith(InGameSuitePacks.Steps.GameConversation + " ", line);
        Assert.Equal("et2", Asked(game, "playedGo", "playedRan", "et2"));
        SeeConversationsThrough(game);
        Assert.Equal("et2GT", Asked(game, "playedGo", "playedRan", "et2GT"));

        // Three days on: played, and not today.
        WithCalendar(game, passed =>
        {
            OnDay(game, passed + 3);
            Assert.Equal("e2dG", Asked(game, "playedGo", "playedRan", "e2dG"));
        });
    }
}
