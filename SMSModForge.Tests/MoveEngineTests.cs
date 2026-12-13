using System;
using System.Collections.Generic;
using System.Linq;
using SMSModForge.Shared;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The sums behind the Camera controls and Animate actions (2.0.0): what is read from their fields, what each movement does over
/// time, and when it is over. That it is drawn so is checked in the game (Q9, Q10).
/// </summary>
public sealed class MoveEngineTests
{
    private static MoveFields Fields(List<string> bad, params (string Key, string Value)[] fields)
        => new(key => fields.LastOrDefault(f => f.Key == key).Value ?? "", bad);

    private static MoveOrder Camera(params (string Key, string Value)[] fields) => CameraMoves.Read(Fields(new List<string>(), fields), out _);

    private static MoveOrder Object(params (string Key, string Value)[] fields) => ObjectMoves.Read(Fields(new List<string>(), fields));

    private static MoveState Going(MoveKinds kinds, params MoveOrder[] orders)
    {
        var state = new MoveState(kinds);
        foreach (var order in orders) state.Start(order);
        return state;
    }

    public static IEnumerable<object[]> EveryMovement()
        => CameraMoves.Moves.Where(m => m != CameraMoves.Clear).Select(m => new object[] { "camera", m })
           .Concat(ObjectMoves.Moves.Where(m => m != ObjectMoves.Clear && m != ObjectMoves.Enter && !ObjectMoves.OnTheObject.Contains(m)).Select(m => new object[] { "object", m }));

    [Theory]
    [MemberData(nameof(EveryMovement))]
    public void Played_once_it_goes_somewhere_and_comes_back_by_itself_and_kept_it_goes_on_until_it_is_cleared(string whose, string move)
    {
        bool camera = whose == "camera";
        var kinds = camera ? CameraMoves.Kinds : ObjectMoves.Kinds;
        MoveOrder Order(string once)
        {
            // Leaving is told how far it is to the screen's edge where the object is; the rest start with their own values.
            var order = camera ? Camera((CameraMoves.MoveParam, move), ("once", once)) : Object((ObjectMoves.MoveParam, move), ("once", once));
            if (move == ObjectMoves.Leave) order.To.X = -3;
            return order;
        }

        var kept = Going(kinds, Order("false"));
        Assert.Contains(Steps(kept, 3), p => !p.IsNone);
        for (int i = 0; i < 60; i++) kept.Advance(10);
        Assert.False(kept.IsNone);
        kept.Clear(null, 0.5);
        kept.Advance(0.25);
        Assert.False(kept.IsNone);
        kept.Advance(0.3);
        Assert.True(kept.IsNone);
        Assert.True(kept.Pose().IsNone);

        if (!camera && ObjectMoves.NotOnce.Contains(move)) return;
        var once = Going(kinds, Order("true"));
        Assert.True(Order("").Once);   // what it does when nothing is said
        var places = Steps(once, 12);
        Assert.Contains(places, p => !p.IsNone);
        Assert.True(once.IsNone, "It never ended.");
        Assert.True(places[^1].IsNone);
        // It ends where it was, with no jump: the last steps are small ones. A bad light is all jumps.
        if (move == ObjectMoves.Flicker) return;
        double largest = places.Max(Size);
        Assert.True(Size(places.Last(p => !p.IsNone)) < largest * 0.35 + 1e-6, $"It jumps back from {Size(places.Last(p => !p.IsNone))} of {largest}.");
    }

    /// <summary>Where it is, sixty times a second.</summary>
    private static List<MovePose> Steps(MoveState state, double seconds)
    {
        var places = new List<MovePose>();
        for (int i = 0; i < seconds * 60; i++)
        {
            state.Advance(1 / 60.0);
            places.Add(state.Pose());
        }
        return places;
    }

    /// <summary>How far from how it was, a whole turn being none of it.</summary>
    private static double Size(MovePose p)
    {
        static double Short(double v, double whole) => Math.Min(Math.Abs(v) % whole, whole - Math.Abs(v) % whole) / whole;
        return Math.Abs(p.X) + Math.Abs(p.Y) + Math.Abs(p.Zoom) + Math.Abs(p.Wide) + Math.Abs(p.High) + Short(p.Angle, 360) + Short(p.FlipX, 2) + Short(p.FlipY, 2)
               + Math.Abs(p.Bars) + Math.Abs(p.Hidden) + Math.Abs(p.LessRed) + Math.Abs(p.LessGreen) + Math.Abs(p.LessBlue);
    }

    [Fact]
    public void One_is_cleared_without_the_others_and_one_played_once_leaves_the_one_that_is_kept()
    {
        var state = Going(ObjectMoves.Kinds, Object(("animation", "tremble"), ("once", "false")), Object(("animation", "lean"), ("degrees", "20"), ("seconds", "0"), ("once", "false")));
        Steps(state, 1);
        state.Clear("tremble", 0);
        Assert.Equal(new[] { "lean kept" }, state.Going);
        Assert.Equal(20, state.Pose().Angle, 6);
        // The same again, once: there, and back to where the kept one has it.
        state.Start(Object(("animation", "lean"), ("degrees", "-40"), ("seconds", "0.1"), ("stays", "0.2")));
        state.Advance(0.2);
        Assert.Equal(-40, state.Pose().Angle, 6);
        state.Advance(0.3);
        Assert.Equal(20, state.Pose().Angle, 6);
        Assert.Equal(new[] { "lean kept" }, state.Going);
        // The same again, kept: from where it is, not from nothing.
        state.Start(Object(("animation", "lean"), ("degrees", "40"), ("seconds", "1"), ("once", "false")));
        state.Advance(0);
        Assert.Equal(20, state.Pose().Angle, 6);
        state.Advance(0.5);
        Assert.Equal(30, state.Pose().Angle, 6);
        // Something that is not going is cleared without a word.
        state.Clear("wobble", 0);
        Assert.Equal(new[] { "lean kept" }, state.Going);
    }

    [Fact]
    public void A_turn_is_as_long_as_it_says_goes_on_from_where_it_is_and_can_be_stopped_there()
    {
        var state = Going(ObjectMoves.Kinds, Object(("animation", "turn"), ("round", "4"), ("once", "false")));
        state.Advance(1);
        Assert.Equal(90, state.Pose().Angle, 6);
        // Faster, and the other way, from where it is.
        state.Start(Object(("animation", "turn"), ("round", "2"), ("way", "counterclockwise"), ("once", "false")));
        state.Advance(0.25);
        Assert.Equal(45, state.Pose().Angle, 6);
        state.Stop("turn");
        state.Advance(5);
        Assert.Equal(45, state.Pose().Angle, 6);
        Assert.Equal(new[] { "turn stopped" }, state.Going);
        // Back by the short way round: from 350 it is 10 to go, not 350.
        var nearly = Going(ObjectMoves.Kinds, Object(("animation", "turn"), ("round", "1"), ("once", "false")));
        nearly.Advance(350 / 360.0);
        nearly.Clear(null, 1);
        Assert.InRange(nearly.Pose().Angle, -10.01, 0);

        // Three times round, once: 3 turns in 3 times its seconds.
        var three = Going(ObjectMoves.Kinds, Object(("animation", "turn"), ("round", "1"), ("times", "3")));
        three.Advance(1.5);
        Assert.Equal(540, three.Pose().Angle, 4);
        Assert.Single(three.Going);
        three.Advance(1.51);
        Assert.Empty(three.Going);
    }

    [Fact]
    public void Numbers_that_are_none_are_said_and_the_ones_it_starts_with_used()
    {
        var bad = new List<string>();
        var order = ObjectMoves.Read(Fields(bad, ("animation", "lean"), ("degrees", "a lot"), ("seconds", ""), ("stays", "2,5"), ("strength", "loud")));
        Assert.Equal(new[] { "degrees", "stays" }, bad.OrderBy(b => b));   // an empty one is not said; nor one it has no use for
        Assert.Equal((10.0, 0.5, 1.0), (order.To.Angle, order.Seconds, order.Stays));
        bad.Clear();
        ObjectMoves.Read(Fields(bad, ("animation", "lean"), ("degrees", "-12.5"), ("seconds", "0")));
        Assert.Empty(bad);

        // Kept: how long and how often mean nothing.
        Assert.Equal(1, Object(("animation", "hop"), ("times", "5"), ("once", "false")).Times);
        Assert.Equal(5, Object(("animation", "hop"), ("times", "5")).Times);
        // Coming and going are not played once, whatever the field is left at.
        Assert.False(Object(("animation", "leave"), ("once", "true")).Once);
        // A stretch, a size, a colour.
        var stretched = Object(("animation", "stretch"), ("wide", "50"), ("high", "200")).To;
        Assert.Equal((0.5, 2.0), (Math.Round(Math.Exp(stretched.Wide), 6), Math.Round(Math.Exp(stretched.High), 6)));
        var red = Object(("animation", "tint"), ("color", "#f00")).To;
        Assert.Equal((0.0, 1.0, 1.0), (red.LessRed, red.LessGreen, red.LessBlue));
        Assert.Equal(red.LessGreen, Object(("animation", "tint"), ("color", "#FF0000")).To.LessGreen);
        Assert.False(ObjectMoves.Colour("reddish", out _, out _, out _));
        // Clearing a camera's movements: all of them, or one.
        CameraMoves.Read(Fields(bad, ("move", "clear")), out string all);
        CameraMoves.Read(Fields(bad, ("move", "clear"), ("clear", "zoom")), out string one);
        Assert.Equal((null, "zoom"), (all, one));
    }

    [Fact]
    public void The_point_an_animation_goes_around_is_the_one_said_where_it_can_be_said()
    {
        Assert.Equal("bottom", ObjectMoves.AroundOf("lean", "what suits it"));
        Assert.Equal("middle", ObjectMoves.AroundOf("turn", ""));
        Assert.Equal("top", ObjectMoves.AroundOf("swing", "what suits it"));
        Assert.Equal("own centre", ObjectMoves.AroundOf("turn", "own centre"));
        Assert.Equal("middle", ObjectMoves.AroundOf("heartbeat", "top"));   // not one that can be told
    }

    /// <summary>The picture's own corners, where the screen's are.</summary>
    private static double FarthestShown(CameraPicture picture)
    {
        double farthest = 0;
        foreach (double x in new[] { -1.0, 1 })
            foreach (double y in new[] { -1.0, 1 })
            {
                picture.Back(x, y, out double fromX, out double fromY);
                farthest = Math.Max(farthest, Math.Max(Math.Abs(fromX), Math.Abs(fromY)));
            }
        return farthest;
    }

    [Theory]
    [InlineData("shake")]
    [InlineData("sway")]
    [InlineData("dizzy")]
    [InlineData("tilt")]
    [InlineData("slide")]
    [InlineData("jolt")]
    public void Nothing_past_the_pictures_edges_shows_unless_it_is_allowed_to(string move)
    {
        foreach (string hide in new[] { "true", "false" })
        {
            var state = Going(CameraMoves.Kinds, Camera(("move", move), ("once", "false"), ("hideEdges", hide), ("strength", "200")));
            double farthest = 0;
            for (int i = 0; i < 400; i++)
            {
                state.Advance(1 / 60.0);
                farthest = Math.Max(farthest, FarthestShown(CameraMoves.Picture(state, 16 / 9.0)));
            }
            // The control: shown, it does go past them.
            if (hide == "true") Assert.True(farthest <= 1.0005, $"{move}: {farthest}");
            else Assert.True(farthest > 1.004, $"{move}: {farthest}");
        }
    }

    [Fact]
    public void A_zoom_brings_its_spot_to_the_middle_and_out_shows_more_than_the_picture()
    {
        var state = Going(CameraMoves.Kinds, Camera(("move", "zoom"), ("percent", "200"), ("spotX", "70"), ("spotY", "40"), ("seconds", "0"), ("once", "false")));
        state.Advance(0);
        CameraMoves.Picture(state, 16 / 9.0).Back(0, 0, out double x, out double y);
        Assert.Equal(0.4, x, 4);
        Assert.Equal(-0.2, y, 4);
        var corner = Going(CameraMoves.Kinds, Camera(("move", "zoom"), ("percent", "200"), ("spotX", "100"), ("spotY", "100"), ("seconds", "0"), ("once", "false")));
        corner.Advance(0);
        Assert.True(FarthestShown(CameraMoves.Picture(corner, 16 / 9.0)) <= 1.0005, "A spot in the corner shows past the edges.");
        var outside = Going(CameraMoves.Kinds, Camera(("move", "zoom"), ("percent", "50"), ("seconds", "0"), ("once", "false")));
        outside.Advance(0);
        Assert.Equal(2, FarthestShown(CameraMoves.Picture(outside, 16 / 9.0)), 3);
    }
}
