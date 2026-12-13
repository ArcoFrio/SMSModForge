using System;
using System.Collections.Generic;
using System.Globalization;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The Animate action (2.0.0, Arco's R5): what it can do to a character or an object, what each of those is given, and the
    /// sums behind them. It took in Fade sprite, Move, Spin and Transform GameObject.
    /// <para/>
    /// Most are laid over the object while it is drawn, so whatever else moves it - the mouse's drift, its own animation -
    /// carries on underneath. Moving, placing and fading set the object itself, as they always did.
    /// </summary>
    public static class ObjectMoves
    {
        public const string ActionType = "Animate";

        /// <summary>The target's category for a character, in whatever outfit they are on the screen.</summary>
        public const string CharacterKind = "Character";

        public const string MoveParam = "animation";
        public const string OnceParam = "once";
        public const string StrengthParam = "strength";
        public const string SpeedParam = "speed";
        public const string LastsParam = "lasts";
        public const string TimesParam = "times";
        public const string SecondsParam = "seconds";
        public const string RoundParam = "round";
        public const string StaysParam = "stays";
        public const string WayParam = "way";
        public const string DirectionParam = "direction";
        public const string FlipParam = "flip";
        public const string DegreesParam = "degrees";
        public const string PercentParam = "percent";
        public const string WideParam = "wide";
        public const string HighParam = "high";
        public const string ColorParam = "color";
        public const string AroundParam = "around";
        public const string ChildrenParam = "children";
        public const string XParam = "x";
        public const string YParam = "y";
        public const string RelativeParam = "relative";
        public const string PlaceXParam = "placeX";
        public const string PlaceYParam = "placeY";
        public const string ScaleParam = "scale";
        public const string ToParam = "to";
        public const string ClearParam = "clear";
        public const string BackParam = "back";

        // Going on for as long as they last.
        public const string Tremble = "tremble", Sway = "sway", Swing = "swing", Float = "float", Breathe = "breathe", Pulse = "pulse", Wobble = "wobble",
                            Circle = "circle", Flicker = "flicker";
        // One movement, as many times as asked.
        public const string Hop = "hop", Bounce = "bounce", Jolt = "jolt", Nod = "nod", ShakeHead = "shake head", Heartbeat = "heartbeat", Squash = "squash", Flash = "flash";
        // Round and round.
        public const string Turn = "turn", Twirl = "twirl";
        // Bringing it somewhere.
        public const string Lean = "lean", Grow = "grow", Stretch = "stretch", Flip = "flip", Tint = "tint", Leave = "leave", Enter = "enter";
        // Setting the object itself.
        public const string Move = "move", Place = "place", Fade = "fade";
        public const string Clear = "clear";

        public static readonly string[] Lasting = { Tremble, Sway, Swing, Float, Breathe, Pulse, Wobble, Circle, Flicker };
        public static readonly string[] Counted = { Hop, Bounce, Jolt, Nod, ShakeHead, Heartbeat, Squash, Flash };
        public static readonly string[] Turning = { Turn, Twirl };
        public static readonly string[] Held = { Lean, Grow, Stretch, Flip, Tint, Leave, Enter };
        public static readonly string[] OnTheObject = { Move, Place, Fade };

        /// <summary>As the list offers them.</summary>
        public static readonly string[] Moves =
        {
            Move, Enter, Leave, Place, Fade, Tremble, Hop, Bounce, Jolt, Nod, ShakeHead, Lean, Sway, Swing, Turn, Twirl, Flip, Float, Circle,
            Breathe, Pulse, Heartbeat, Wobble, Squash, Grow, Stretch, Flash, Flicker, Tint, Clear,
        };

        /// <summary>The ones that have nothing to be played once: going out of sight and coming in.</summary>
        public static readonly string[] NotOnce = { Enter, Leave, Clear };

        /// <summary>The ones that turn, lean or change size around a point of the object.</summary>
        public static readonly string[] HasAround = { Lean, Sway, Swing, Turn, Grow, Stretch, Pulse, Breathe, Wobble, Squash };

        /// <summary>The ones about its colours or how much of it shows.</summary>
        public static readonly string[] HasChildren = { Fade, Flicker, Flash, Tint };

        public const string Up = CameraMoves.Up, Down = CameraMoves.Down, Left = CameraMoves.Left, Right = CameraMoves.Right;
        public static readonly string[] Directions = { Left, Right, Up, Down };
        public static readonly string[] Ways = CameraMoves.Ways;
        public static readonly string[] Flips = CameraMoves.Flips;

        public const string Suits = "what suits it", Middle = "middle", Bottom = "bottom", Top = "top", Own = "own centre";
        public static readonly string[] Arounds = { Suits, Middle, Bottom, Top, Own };

        public const string Everything = CameraMoves.Everything;

        /// <summary>What can be cleared: all of it, or one animation. Coming in ends by itself, where leaving began.</summary>
        public static readonly string[] Clearable = MakeClearable();

        private static string[] MakeClearable()
        {
            var all = new List<string> { Everything };
            foreach (string move in Moves) if (move != Clear && move != Enter) all.Add(move);
            return all.ToArray();
        }

        public const string SecondsDefault = "0.5", TimesDefault = "1", StaysDefault = "1", RoundDefault = "1", DegreesDefault = "10", PercentDefault = "120",
                            WideDefault = "100", HighDefault = "120", ToDefault = "0", ColorDefault = "#FF4040";

        public static bool Is(string[] kinds, string move) => Array.IndexOf(kinds, move) >= 0;

        public static double OwnLength(string move) => move == Tremble ? 0.6 : move == Flicker || move == Wobble ? 1 : move == Pulse || move == Swing ? 2 : 4;

        /// <summary>Which point of it an animation goes around: the one said, for those that can be told, or what suits it.</summary>
        public static string AroundOf(string move, string said)
        {
            if (said != Suits && Is(HasAround, move) && Is(Arounds, said)) return said;
            switch (move)
            {
                case Swing: return Top;
                case Turn: case Twirl: case Flip: case Grow: case Pulse: case Heartbeat: return Middle;
                default: return Bottom;
            }
        }

        /// <summary>The action's fields as an order, for the ones laid over the object. What the others take - a place, a fade -
        /// is read where they are done.</summary>
        public static MoveOrder Read(MoveFields f)
        {
            string move = f.Text(MoveParam, Tremble);
            var order = new MoveOrder
            {
                Move = move, Once = !Is(NotOnce, move) && f.On(OnceParam, true), HideEdges = false,
                Direction = f.Text(DirectionParam, Left), Against = f.Text(WayParam, CameraMoves.Clockwise) == CameraMoves.Counterclockwise,
            };
            if (Is(Lasting, move) || Is(Counted, move))
            {
                order.Strength = f.Number(StrengthParam, CameraMoves.StrengthDefault, 0, 10000) / 100;
                order.Speed = f.Number(SpeedParam, CameraMoves.SpeedDefault, 1, 10000) / 100;
            }
            if (Is(Lasting, move) && order.Once) order.Lasts = f.Number(LastsParam, OwnLength(move).ToString(CultureInfo.InvariantCulture), 0, 86400);
            if ((Is(Counted, move) || Is(Turning, move)) && order.Once) order.Times = (int)Math.Round(f.Number(TimesParam, TimesDefault, 1, 1000));
            if (Is(Turning, move)) order.Seconds = f.Number(RoundParam, RoundDefault, 0.01, 86400);
            if (Is(Held, move) || Is(OnTheObject, move) || move == Clear) order.Seconds = f.Number(SecondsParam, SecondsDefault, 0, 86400);
            if ((Is(Held, move) || Is(OnTheObject, move)) && order.Once) order.Stays = f.Number(StaysParam, StaysDefault, 0, 86400);
            switch (move)
            {
                case Lean: order.To.Angle = f.Number(DegreesParam, DegreesDefault); break;
                case Grow: order.To.Zoom = Math.Log(f.Number(PercentParam, PercentDefault, 1, 10000) / 100); break;
                case Stretch:
                    order.To.Wide = Math.Log(f.Number(WideParam, WideDefault, 1, 10000) / 100);
                    order.To.High = Math.Log(f.Number(HighParam, HighDefault, 1, 10000) / 100);
                    break;
                case Flip:
                    if (f.Text(FlipParam, CameraMoves.LeftRight) == CameraMoves.UpsideDown) order.To.FlipY = 1; else order.To.FlipX = 1;
                    break;
                case Tint:
                case Flash:
                    if (!Colour(f.Text(ColorParam, ColorDefault), out double r, out double g, out double b)) Colour(ColorDefault, out r, out g, out b);
                    order.To.LessRed = 1 - r;
                    order.To.LessGreen = 1 - g;
                    order.To.LessBlue = 1 - b;
                    break;
            }
            return order;
        }

        /// <summary>#RGB or #RRGGBB (an opacity after it is not used), each 0 to 1.</summary>
        public static bool Colour(string text, out double red, out double green, out double blue)
        {
            red = green = blue = 1;
            string hex = (text ?? "").Trim().TrimStart('#');
            if (hex.Length == 3 || hex.Length == 4) hex = "" + hex[0] + hex[0] + hex[1] + hex[1] + hex[2] + hex[2];
            if (hex.Length != 6 && hex.Length != 8) return false;
            if (!int.TryParse(hex.Substring(0, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int all)) return false;
            red = (all >> 16 & 255) / 255.0;
            green = (all >> 8 & 255) / 255.0;
            blue = (all & 255) / 255.0;
            return true;
        }

        public static readonly MoveKinds Kinds = new ObjectKinds();

        /// <summary>X and Y are in the object's own measure: its height, between <see cref="LeastMeasure"/> and the screen's, so
        /// that a small thing's movement is still seen and a large one's stays on it.</summary>
        private sealed class ObjectKinds : MoveKinds
        {
            public override MoveWay WayOf(string move)
                => Is(Turning, move) ? MoveWay.Turning : Is(Lasting, move) ? MoveWay.Lasting : Is(Counted, move) ? MoveWay.Counted : MoveWay.Held;

            public override double Length(string move)
            {
                switch (move)
                {
                    case Hop: return 0.45;
                    case Bounce: return 1.0;
                    case Jolt: return 0.6;
                    case Nod: return 0.8;
                    case ShakeHead: return 0.9;
                    case Squash: return 0.7;
                    case Flash: return 0.4;
                    default: return 1.0;
                }
            }

            public override double Every(string move) => move == Hop ? 0.8 : move == Jolt || move == Squash ? 1.4 : move == Bounce ? 1.3 : move == Flash ? 0.8 : Length(move);

            public override double Rise(string move) => move == Tremble ? 0.06 : move == Flicker ? 0.02 : 0.5;

            public override double Fall(string move, double lasts) => move == Tremble ? lasts / 2 : move == Flicker ? 0.05 : base.Fall(move, lasts);

            public override MovePose Turned(string move, double turns) => move == Twirl ? new MovePose { FlipX = 2 * turns } : base.Turned(move, turns);

            public override MovePose At(MoveOrder order, double t, double s)
            {
                string move = order.Move;
                switch (move)
                {
                    case Tremble:
                        return new MovePose
                        {
                            X = s * 0.011 * (0.65 * Wave(t, 12.7, 0.1) + 0.35 * Wave(t, 19.1, 0.6)), Y = s * 0.006 * (0.65 * Wave(t, 14.9, 0.35) + 0.35 * Wave(t, 21.3, 0.8)),
                            Angle = s * 0.5 * Wave(t, 11.1, 0.5),
                        };
                    case Sway: return new MovePose { Angle = s * 2.5 * Wave(t, 0.25) };
                    case Swing: return new MovePose { Angle = s * 10 * Wave(t, 0.5) };
                    case Float: return new MovePose { Y = s * 0.03 * Wave(t, 0.25) };
                    case Breathe: return new MovePose { High = s * 0.02 * Swell(t, 0.25), Wide = -s * 0.006 * Swell(t, 0.25) };
                    case Pulse: return new MovePose { Zoom = s * 0.07 * Swell(t, 1) };
                    case Wobble: return new MovePose { Wide = s * 0.06 * Wave(t, 1.8), High = -s * 0.06 * Wave(t, 1.8) };
                    case Circle: return new MovePose { X = s * 0.05 * Wave(t, 0.4), Y = s * 0.05 * Wave(t, 0.4, 0.25) };
                    // Going dark in bursts, as a bad bulb does: two beats that are seldom together.
                    case Flicker: return new MovePose { Hidden = Math.Min(1, s * 0.75 * (Wave(t, 5.3) * Wave(t, 8.9, 0.2) > 0.12 ? 1 : 0)) };
                }

                double u = t / Length(move);   // 0 to 1 over the one movement
                if (u <= 0 || u >= 1) return default(MovePose);
                switch (move)
                {
                    case Hop: return new MovePose { Y = s * 0.07 * 4 * u * (1 - u) };
                    case Bounce:
                        // Three hops, each a good deal lower, with a little give as it lands.
                        double from = u < 0.5 ? 0 : u < 0.8 ? 0.5 : 0.8, wide = u < 0.5 ? 0.5 : u < 0.8 ? 0.3 : 0.2, high = u < 0.5 ? 1 : u < 0.8 ? 0.36 : 0.12, v = (u - from) / wide;
                        double give = 0.05 * (Bump(u, 0.5, 0.07) + 0.5 * Bump(u, 0.8, 0.06));
                        return new MovePose { Y = s * 0.12 * high * 4 * v * (1 - v), High = -s * give, Wide = s * give * 0.6 };
                    case Jolt:
                        double kick = s * 0.06 * Math.Exp(-4.5 * u) * Math.Sin(3 * Math.PI * u) * 1.7;
                        return new MovePose
                        {
                            X = order.Direction == Left ? -kick : order.Direction == Right ? kick : 0, Y = order.Direction == Up ? kick : order.Direction == Down ? -kick : 0,
                        };
                    // Down twice, the second time less, with the body giving a little.
                    case Nod:
                        double down = Bump(u, 0.25, 0.25) + 0.55 * Bump(u, 0.72, 0.25);
                        return new MovePose { Y = -s * 0.012 * down, High = -s * 0.008 * down };
                    case ShakeHead: return new MovePose { X = s * 0.016 * Math.Sin(6 * Math.PI * u) * Math.Sin(Math.PI * u), Angle = s * 0.7 * Math.Sin(6 * Math.PI * u) * Math.Sin(Math.PI * u) };
                    case Heartbeat: return new MovePose { Zoom = s * (0.08 * Bump(u, 0.12, 0.12) + 0.05 * Bump(u, 0.38, 0.13)) };
                    case Squash:
                        // Pressed flat, then up past its height and to rest.
                        double flat = Bump(u, 0.18, 0.18) - 0.4 * Bump(u, 0.5, 0.18) + 0.12 * Bump(u, 0.78, 0.14);
                        return new MovePose { High = -s * 0.28 * flat, Wide = s * 0.16 * flat };
                    case Flash:
                        double lit = u < 0.15 ? 1 : 1 - (u - 0.15) / 0.85;
                        return new MovePose { LessRed = order.To.LessRed * lit * s, LessGreen = order.To.LessGreen * lit * s, LessBlue = order.To.LessBlue * lit * s };
                }
                return default(MovePose);
            }
        }

        /// <summary>The least height a movement is measured by: two of the 10.8 units the screen is high.</summary>
        public const double LeastMeasure = 2, ScreenHeight = 10.8;
    }
}
