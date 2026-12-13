using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.Shared;
using SMSModForge.View;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The box beside a Camera controls or an Animate action (2.0.0): that it does what the fields say, and that all of it
/// can be seen. How it is drawn on the row, in every look, is in <see cref="PickerPicturesTests"/>.
/// </summary>
public sealed class MoveShowTests
{
    private static MoveShow Of(string type, string move, params string[] pairs)
    {
        var a = new NodeActionDef { Type = type };
        a.Params[type == CameraMoves.ActionType ? CameraMoves.MoveParam : ObjectMoves.MoveParam] = move;
        for (int i = 0; i < pairs.Length; i += 2) a.Params[pairs[i]] = pairs[i + 1];
        return new MoveShow(a);
    }

    private static MoveShow Camera(string move, params string[] pairs) => Of(CameraMoves.ActionType, move, pairs);
    private static MoveShow Thing(string move, params string[] pairs) => Of(ObjectMoves.ActionType, move, pairs);

    /// <summary>One moment of it: the box's corners on the small screen, and what else tells.</summary>
    private sealed record Moment(Point[] Corners, double Shown, double Coloured, double Bars)
    {
        public Point Middle => new(Corners.Average(c => c.X), Corners.Average(c => c.Y));
        public double High => (Corners[0] - Corners[2]).Length;
    }

    private static Moment Now(MoveShow show)
    {
        var m = show.OfBox;
        m.Append(show.Picture);
        var b = MoveShow.Box;
        return new(new[] { b.TopLeft, b.TopRight, b.BottomLeft, b.BottomRight }.Select(m.Transform).ToArray(), show.Shown, show.Coloured.Much, show.Bars);
    }

    private static List<Moment> Over(MoveShow show, double seconds)
    {
        var all = new List<Moment> { Now(show) };
        for (int i = 0; i < seconds * 60; i++) { show.Advance(1 / 60.0); all.Add(Now(show)); }
        return all;
    }

    /// <summary>How far apart two moments are, in the small screen's pixels; all of the box gone, or coloured, is twenty.</summary>
    private static double Apart(Moment a, Moment b)
        => Math.Max(a.Corners.Zip(b.Corners, (p, q) => (p - q).Length).Max(), Math.Max(20 * Math.Max(Math.Abs(a.Shown - b.Shown), Math.Abs(a.Coloured - b.Coloured)), Math.Abs(a.Bars - b.Bars)));

    public static IEnumerable<object[]> Every()
        => from camera in new[] { true, false }
           from move in camera ? CameraMoves.Moves : ObjectMoves.Moves
           from once in new[] { "true", "false" }
           select new object[] { camera, move, once };

    [Theory]
    [MemberData(nameof(Every))]
    public void Each_movement_is_one_that_can_be_seen_and_is_played_over_and_over(bool camera, string move, string once)
    {
        // A place with nothing filled in is the place it has: told its size.
        var show = camera ? Camera(move, "once", once) : Thing(move, "once", once, "scale", "1.3");
        double most = Reach(Over(show, 8));
        Assert.True(most > 4.5, $"It goes {most:0.0} pixels.");
        // Over and over: much later it still does.
        Over(show, 30);
        double later = Reach(Over(show, 8));
        Assert.True(later > 4.5, $"Later it goes {later:0.0} pixels.");
    }

    /// <summary>How far it goes from one end to the other, whichever moment it is caught at.</summary>
    private static double Reach(List<Moment> all)
    {
        var end = all.OrderByDescending(m => Apart(m, all[0])).First();
        return all.Max(m => Apart(m, end));
    }

    [Fact]
    public void With_nothing_to_do_it_stands_still()
    {
        // The control: the same measure, over fields that bring the box nowhere.
        foreach (var show in new[]
                 {
                     Thing(ObjectMoves.Move, "relative", "true", "x", "0", "y", "0"), Thing(ObjectMoves.Grow, "percent", "100"), Thing(ObjectMoves.Tremble, "strength", "0"), Thing(ObjectMoves.Place),
                     Camera(CameraMoves.Zoom, "percent", "100"), Camera(CameraMoves.Shake, "strength", "0"), Thing("no such thing"), Camera("no such thing"),
                 })
        {
            var all = Over(show, 8);
            Assert.True(all.Max(m => Apart(m, all[0])) < 0.01);
        }
    }

    private static double Farthest(MoveShow show, double seconds = 4)
    {
        var all = Over(show, seconds);
        return all.Max(m => Apart(m, all[0]));
    }

    [Fact]
    public void The_fields_tell()
    {
        // Stronger is farther.
        Assert.True(Farthest(Thing(ObjectMoves.Hop, "strength", "200")) > 1.8 * Farthest(Thing(ObjectMoves.Hop)));
        Assert.True(Farthest(Camera(CameraMoves.Shake, "strength", "200")) > 1.5 * Farthest(Camera(CameraMoves.Shake)));

        // Each direction is its own.
        Vector Goes(MoveShow show)
        {
            var all = Over(show, 1.2);
            return all.OrderByDescending(m => Apart(m, all[0])).First().Middle - all[0].Middle;
        }
        Assert.True(Goes(Thing(ObjectMoves.Jolt, "direction", "left")).X < -3);
        Assert.True(Goes(Thing(ObjectMoves.Jolt, "direction", "right")).X > 3);
        Assert.True(Goes(Thing(ObjectMoves.Jolt, "direction", "up")).Y < -3);
        Assert.True(Goes(Thing(ObjectMoves.Jolt, "direction", "down")).Y > 3);
        Assert.True(Goes(Thing(ObjectMoves.Lean, "degrees", "10")).X > 1);
        Assert.True(Goes(Thing(ObjectMoves.Lean, "degrees", "-10")).X < -1);

        // Out of sight on the side it was told, and in from it.
        Rect Around(Moment m) => new(new Point(m.Corners.Min(c => c.X), m.Corners.Min(c => c.Y)), new Point(m.Corners.Max(c => c.X), m.Corners.Max(c => c.Y)));
        Assert.Contains(Over(Thing(ObjectMoves.Leave, "direction", "left"), 2), m => Around(m).Right < 0);
        Assert.Contains(Over(Thing(ObjectMoves.Leave, "direction", "right"), 2), m => Around(m).Left > MoveShow.Wide);
        Assert.Contains(Over(Thing(ObjectMoves.Leave, "direction", "up"), 2), m => Around(m).Bottom < 0);
        Assert.Contains(Over(Thing(ObjectMoves.Leave, "direction", "down"), 2), m => Around(m).Top > MoveShow.High);
        var coming = Over(Thing(ObjectMoves.Enter, "direction", "right"), 0.6);
        Assert.True(Around(coming[0]).Left > MoveShow.Wide);
        Assert.Equal(MoveShow.Box.Left, Around(coming[^1]).Left, 1);

        // A size is the size said; a place, so many of the screen's units across.
        Assert.Equal(1.5 * MoveShow.Box.Height, Over(Thing(ObjectMoves.Grow, "percent", "150"), 1.4)[^1].High, 1);
        Assert.Equal(2 * MoveShow.Box.Height, Over(Camera(CameraMoves.Zoom, "percent", "200"), 1.4)[^1].High, 1);
        var moved = Over(Thing(ObjectMoves.Move, "relative", "true", "x", "3", "y", "1"), 1.2);
        Assert.Equal(3 * MoveShow.High / 10.8, moved[^1].Middle.X - moved[0].Middle.X, 1);
        Assert.Equal(-1 * MoveShow.High / 10.8, moved[^1].Middle.Y - moved[0].Middle.Y, 1);
        Assert.Equal(0.25, Over(Thing(ObjectMoves.Fade, "to", "0.25"), 1.2)[^1].Shown, 2);
        Assert.Equal(0.2 * MoveShow.High, Over(Camera(CameraMoves.Bars, "bars", "20"), 1.2)[^1].Bars, 1);
    }

    [Fact]
    public void Kept_it_stays_where_it_went_and_played_once_it_comes_back()
    {
        // 0.4 of standing, 0.5 there, 1 of staying, 0.5 back, and 0.8 until the next. Kept: 1.6 there, then again.
        var once = Over(Thing(ObjectMoves.Grow), 2.6);
        var kept = Over(Thing(ObjectMoves.Grow, "once", "false"), 2.6);
        double At(List<Moment> all, double seconds) => all[(int)(seconds * 60)].High / MoveShow.Box.Height;
        Assert.Equal(1.2, At(once, 1.5), 2);
        Assert.Equal(1, At(once, 2.5), 2);
        Assert.Equal(1.2, At(kept, 1.5), 2);
        Assert.Equal(1.2, At(kept, 2.4), 2);
        // Never sliding back, which it does not do in the game: all at once, to be shown again.
        var steps = kept.Zip(kept.Skip(1), (a, b) => b.High - a.High).ToList();
        Assert.DoesNotContain(steps, s => s < -0.01 && s > -7);

        // Clearing: going, then as it was; and with nothing put back, stopped where it is.
        var cleared = Over(Thing(ObjectMoves.Clear, "clear", "grow", "seconds", "0.5"), 2.3);
        Assert.Equal(1.2, At(cleared, 1.5), 2);
        Assert.Equal(1, At(cleared, 2.2), 2);
        var stopped = Over(Thing(ObjectMoves.Clear, "clear", "grow", "back", "false"), 2.3);
        Assert.Equal(1.2, At(stopped, 2.2), 2);
    }

    [Fact]
    public void Validate_says_once_for_each_camera_movement_that_is_kept_and_that_nothing_ends()
    {
        static NodeActionDef Act(params string[] pairs)
        {
            var a = new NodeActionDef { Type = NodeActionTypes.CameraControls };
            for (int i = 0; i < pairs.Length; i += 2) a.Params[pairs[i]] = pairs[i + 1];
            return a;
        }
        static string[] Said(params NodeActionDef[] actions)
        {
            var pack = PackRepository.CreateEmpty("kept.pack");
            pack.ActionSets.Add(new ActionSetDef { Key = "all", Actions = actions.ToList() });
            pack.IntegrationRules.Add(new UpdateRuleDef { Key = "r", Actions = { new NodeActionDef { Type = NodeActionTypes.RunActionSet, Params = { [ActionSets.SetParam] = "all" } } } });
            return Validation.PackValidator.Validate(pack, System.IO.Path.GetTempPath()).Where(i => i.Code == "action.cameraKept").Select(i => i.Message).ToArray();
        }
        var shake = Act("move", "shake", "once", "false");
        var head = Act("move", "shake head", "once", "false");
        Assert.Contains("Shake", Assert.Single(Said(shake, Act("move", "shake", "once", "false", "strength", "50"))));
        Assert.Equal(2, Said(shake, head).Length);
        Assert.DoesNotContain(Said(shake, head), m => m.Contains("choice."));

        // The controls: played once, cleared by name, cleared with the rest, or brought back to how it was.
        Assert.Empty(Said(Act("move", "shake")));
        Assert.Empty(Said(shake, Act("move", "clear", "clear", "shake")));
        Assert.Empty(Said(shake, head, Act("move", "clear")));
        Assert.Single(Said(shake, head, Act("move", "clear", "clear", "shake")));
        var zoom = Act("move", "zoom", "percent", "150", "once", "false");
        Assert.Single(Said(zoom));
        Assert.Empty(Said(zoom, Act("move", "zoom", "percent", "100", "once", "false")));
    }

    [Fact]
    public void A_variable_or_half_a_number_in_a_field_shows_what_the_field_starts_with()
    {
        Assert.Equal(Farthest(Thing(ObjectMoves.Grow)), Farthest(Thing(ObjectMoves.Grow, "percent", "$size")), 3);
        Assert.Equal(Farthest(Camera(CameraMoves.Zoom)), Farthest(Camera(CameraMoves.Zoom, "percent", "-")), 3);
        Assert.False(MoveShow.Shows(NodeActionTypes.Wait));
        Assert.True(MoveShow.Shows(NodeActionTypes.Animate) && MoveShow.Shows(NodeActionTypes.CameraControls));
    }
}
