using System;
using System.Collections.Generic;
using System.Globalization;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The Camera controls action (2.0.0, Arco's R5): what it can do to the whole picture, what each of those is given, and
    /// the sums behind them. The game's own screens, drawn over the picture, are not part of it.
    /// <para/>
    /// Each kind runs on its own and they add up: a shake while zoomed in. Played once, a kind ends by itself with the
    /// picture as it was; kept, it goes on - or stays, for the ones that bring the picture somewhere - until it is cleared
    /// (<see cref="MoveState"/>).
    /// </summary>
    public static class CameraMoves
    {
        public const string ActionType = "CameraControls";

        public const string MoveParam = "move";
        public const string OnceParam = "once";
        public const string StrengthParam = "strength";
        public const string SpeedParam = "speed";
        public const string LastsParam = "lasts";
        public const string TimesParam = "times";
        public const string SecondsParam = "seconds";
        public const string RoundParam = "round";
        public const string StaysParam = "stays";
        public const string PercentParam = "percent";
        public const string SpotXParam = "spotX";
        public const string SpotYParam = "spotY";
        public const string DegreesParam = "degrees";
        public const string XParam = "x";
        public const string YParam = "y";
        public const string DirectionParam = "direction";
        public const string WayParam = "way";
        public const string FlipParam = "flip";
        public const string BarsParam = "bars";
        public const string EdgesParam = "hideEdges";
        public const string ClearParam = "clear";

        // Going on for as long as they last.
        public const string Shake = "shake", Sway = "sway", Float = "float", Breathe = "breathe", Dizzy = "dizzy";
        // One movement, as many times as asked.
        public const string Jolt = "jolt", Heartbeat = "heartbeat", Nod = "nod", ShakeHead = "shake head", Bounce = "bounce", Turn = "turn";
        // Bringing the picture somewhere.
        public const string Zoom = "zoom", Slide = "slide", Tilt = "tilt", Flip = "flip", Bars = "bars";
        public const string Clear = "clear";

        public static readonly string[] Lasting = { Shake, Sway, Float, Breathe, Dizzy };
        public static readonly string[] Counted = { Jolt, Heartbeat, Nod, ShakeHead, Bounce, Turn };
        public static readonly string[] Held = { Zoom, Slide, Tilt, Flip, Bars };
        /// <summary>The ones that can bring what is past the picture's edges onto the screen without being asked to.</summary>
        public static readonly string[] HasEdges = { Shake, Sway, Float, Dizzy, Jolt, Nod, ShakeHead, Bounce, Turn, Slide, Tilt };

        /// <summary>As the list offers them.</summary>
        public static readonly string[] Moves =
        {
            Shake, Jolt, Zoom, Slide, Tilt, Turn, Flip, Sway, Float, Breathe, Dizzy, Heartbeat, Bounce, Nod, ShakeHead, Bars, Clear,
        };

        public const string Up = "up", Down = "down", Left = "left", Right = "right";
        public static readonly string[] Directions = { Down, Up, Left, Right };

        public const string Clockwise = "clockwise", Counterclockwise = "counterclockwise";
        public static readonly string[] Ways = { Clockwise, Counterclockwise };

        public const string LeftRight = "left to right", UpsideDown = "upside down";
        public static readonly string[] Flips = { LeftRight, UpsideDown };

        public const string Everything = "everything";

        /// <summary>What can be cleared: all of it, or one kind.</summary>
        public static readonly string[] Clearable = MakeClearable();

        private static string[] MakeClearable()
        {
            var all = new List<string> { Everything };
            foreach (string move in Moves) if (move != Clear) all.Add(move);
            return all.ToArray();
        }

        public const string StrengthDefault = "100", SpeedDefault = "100", TimesDefault = "1", SecondsDefault = "0.5", RoundDefault = "1",
                            StaysDefault = "1", PercentDefault = "150", SpotDefault = "50", DegreesDefault = "10", XDefault = "10", YDefault = "0",
                            BarsDefault = "12";

        /// <summary>As far as a zoom goes, in and out.</summary>
        public const double LeastZoom = 0.1, MostZoom = 20;

        public static bool Is(string[] kinds, string move) => Array.IndexOf(kinds, move) >= 0;

        /// <summary>How long one of <see cref="Lasting"/> goes on for when it is not said: long enough to be seen for what it is.</summary>
        public static double OwnLength(string move) => move == Shake ? 0.6 : 4;

        /// <summary>The action's fields as an order; with <see cref="Clear"/>, what is cleared is <paramref name="clears"/>,
        /// null for everything, over the order's seconds. Only what the movement has is read: a field left from another choice
        /// means nothing here.</summary>
        public static MoveOrder Read(MoveFields f, out string clears)
        {
            string move = f.Text(MoveParam, Shake);
            clears = f.Text(ClearParam, Everything);
            if (clears == Everything) clears = null;
            var order = new MoveOrder
            {
                Move = move, Once = f.On(OnceParam, true), HideEdges = f.On(EdgesParam, true) && Is(HasEdges, move),
                Direction = f.Text(DirectionParam, Down), Against = f.Text(WayParam, Clockwise) == Counterclockwise,
            };
            if (Is(Lasting, move) || Is(Counted, move) && move != Turn)
            {
                order.Strength = f.Number(StrengthParam, StrengthDefault, 0, 10000) / 100;
                order.Speed = f.Number(SpeedParam, SpeedDefault, 1, 10000) / 100;
            }
            if (Is(Lasting, move) && order.Once) order.Lasts = f.Number(LastsParam, OwnLength(move).ToString(CultureInfo.InvariantCulture), 0, 86400);
            if (Is(Counted, move) && order.Once) order.Times = (int)Math.Round(f.Number(TimesParam, TimesDefault, 1, 1000));
            if (move == Turn) order.Seconds = f.Number(RoundParam, RoundDefault, 0.05, 86400);
            if (move == Clear || Is(Held, move)) order.Seconds = f.Number(SecondsParam, SecondsDefault, 0, 86400);
            if (Is(Held, move) && order.Once) order.Stays = f.Number(StaysParam, StaysDefault, 0, 86400);
            switch (move)
            {
                case Zoom:
                    order.To.Zoom = Math.Log(f.Number(PercentParam, PercentDefault, LeastZoom * 100, MostZoom * 100) / 100);
                    order.To.SpotX = f.Number(SpotXParam, SpotDefault, 0, 100) / 50 - 1;
                    order.To.SpotY = f.Number(SpotYParam, SpotDefault, 0, 100) / 50 - 1;
                    break;
                case Slide:
                    order.To.X = f.Number(XParam, XDefault) / 100;
                    order.To.Y = f.Number(YParam, YDefault) / 100;
                    break;
                case Tilt: order.To.Angle = f.Number(DegreesParam, DegreesDefault); break;
                case Flip:
                    if (f.Text(FlipParam, LeftRight) == UpsideDown) order.To.FlipY = 1; else order.To.FlipX = 1;
                    break;
                case Bars: order.To.Bars = f.Number(BarsParam, BarsDefault, 0, 50) / 100; break;
            }
            return order;
        }

        public static readonly MoveKinds Kinds = new CameraKinds();

        private sealed class CameraKinds : MoveKinds
        {
            public override MoveWay WayOf(string move)
                => move == Turn ? MoveWay.Turning : Is(Lasting, move) ? MoveWay.Lasting : Is(Counted, move) ? MoveWay.Counted : MoveWay.Held;

            public override double Length(string move)
            {
                switch (move)
                {
                    case Jolt: return 0.6;
                    case Heartbeat: return 1.0;
                    case Nod: return 0.9;
                    case ShakeHead: return 1.1;
                    case Bounce: return 0.9;
                    default: return 1.0;
                }
            }

            public override double Every(string move) => move == Jolt ? 1.4 : move == Bounce ? 1.2 : Length(move);

            // A shake is there at once and dies away over its whole second half; a slow one comes and goes gently.
            public override double Rise(string move) => move == Shake ? 0.08 : 0.5;

            public override double Fall(string move, double lasts) => move == Shake ? lasts / 2 : base.Fall(move, lasts);

            public override MovePose At(MoveOrder order, double t, double s)
            {
                string move = order.Move, direction = order.Direction;
                switch (move)
                {
                    case Shake:
                        return new MovePose
                        {
                            X = s * 0.010 * (0.62 * Wave(t, 11.3, 0.1) + 0.38 * Wave(t, 17.9, 0.6)),
                            Y = s * 0.016 * (0.62 * Wave(t, 13.1, 0.35) + 0.38 * Wave(t, 19.7, 0.8)),
                            Angle = s * 0.45 * (0.6 * Wave(t, 9.7, 0.5) + 0.4 * Wave(t, 15.1, 0.2)),
                        };
                    case Sway: return new MovePose { X = s * 0.012 * Wave(t, 0.25, 0.06), Angle = s * 1.6 * Wave(t, 0.25) };
                    case Float: return new MovePose { Y = s * 0.020 * Wave(t, 0.2), Angle = s * 0.5 * Wave(t, 1 / 7.0) };
                    case Breathe: return new MovePose { Zoom = s * 0.030 * Swell(t, 0.25) };
                    case Dizzy:
                        return new MovePose
                        {
                            X = s * 0.020 * Wave(t, 1 / 4.1), Y = s * 0.022 * Wave(t, 1 / 3.1, 0.15), Angle = s * 3.2 * Wave(t, 1 / 5.3), Zoom = s * 0.06 * Swell(t, 1 / 3.7),
                        };
                }

                double u = t / Length(move);   // 0 to 1 over the one movement
                if (u <= 0 || u >= 1) return default(MovePose);
                switch (move)
                {
                    case Jolt:
                        double kick = s * 0.05 * Math.Exp(-5 * u) * Math.Sin(4 * Math.PI * u) * (1 - u * u) * 1.9;
                        return new MovePose
                        {
                            X = direction == Left ? -kick : direction == Right ? kick : 0,
                            Y = direction == Up ? kick : direction == Left || direction == Right ? 0 : -kick,
                        };
                    case Heartbeat: return new MovePose { Zoom = s * (0.055 * Bump(u, 0.12, 0.12) + 0.035 * Bump(u, 0.38, 0.13)) };
                    // The player's head goes down, so what they see goes up first.
                    case Nod: return new MovePose { Y = s * 0.05 * Math.Sin(2 * Math.PI * u) * (1 - 0.55 * u) };
                    case ShakeHead: return new MovePose { X = s * 0.040 * Math.Sin(4 * Math.PI * u) * Math.Sin(Math.PI * u) };
                    case Bounce: return new MovePose { Y = -s * 0.05 * Math.Abs(Math.Sin(3 * Math.PI * u)) * Math.Pow(1 - u, 1.4) };
                }
                return default(MovePose);
            }

            public override MovePose Reach(MoveOrder order, double s)
            {
                switch (order.Move)
                {
                    case Shake: return new MovePose { X = s * 0.010, Y = s * 0.016, Angle = s * 0.45 };
                    case Sway: return new MovePose { X = s * 0.012, Angle = s * 1.6 };
                    case Float: return new MovePose { Y = s * 0.020, Angle = s * 0.5 };
                    case Dizzy: return new MovePose { X = s * 0.020, Y = s * 0.022, Angle = s * 3.2 };
                    case Jolt: return order.Direction == Left || order.Direction == Right ? new MovePose { X = s * 0.055 } : new MovePose { Y = s * 0.055 };
                    case Nod: return new MovePose { Y = s * 0.05 };
                    case ShakeHead: return new MovePose { X = s * 0.040 };
                    case Bounce: return new MovePose { Y = s * 0.05 };
                    default: return default(MovePose);
                }
            }
        }

        /// <summary>The picture the camera's movements make: where a point of it goes on a screen
        /// <paramref name="aspect"/> times as wide as high.</summary>
        public static CameraPicture Picture(MoveState state, double aspect)
        {
            var pose = state.Pose(out var wide);
            double zoom = Math.Max(LeastZoom, Math.Min(MostZoom, Math.Exp(pose.Zoom)));
            // Zoomed out, what is past the edges is meant to be seen.
            if (zoom > 0.999 && (wide.X > 0 || wide.Y > 0 || wide.Angle > 0)) zoom = Covering(zoom, pose, wide, aspect);
            return CameraPicture.Of(pose, zoom, aspect);
        }

        /// <summary>The least zoom from <paramref name="zoom"/> up at which nothing past the picture's edges shows, with the
        /// picture as far out as <paramref name="wide"/> in any direction.</summary>
        private static double Covering(double zoom, MovePose pose, MovePose wide, double aspect)
        {
            if (Covers(zoom, pose, wide, aspect)) return zoom;
            double least = zoom, most = zoom * 2;
            while (!Covers(most, pose, wide, aspect) && most < MostZoom) most *= 2;
            for (int i = 0; i < 24; i++)
            {
                double half = (least + most) / 2;
                if (Covers(half, pose, wide, aspect)) most = half; else least = half;
            }
            return most;
        }

        private static bool Covers(double zoom, MovePose pose, MovePose wide, double aspect)
        {
            for (int corner = 0; corner < 4; corner++)
                for (int way = 0; way < 8; way++)
                {
                    var at = new MovePose
                    {
                        X = (way & 1) == 0 ? wide.X : -wide.X, Y = (way & 2) == 0 ? wide.Y : -wide.Y, Angle = (way & 4) == 0 ? wide.Angle : -wide.Angle,
                        SpotX = pose.SpotX, SpotY = pose.SpotY,
                    };
                    CameraPicture.Of(at, zoom, aspect).Back((corner & 1) == 0 ? 1 : -1, (corner & 2) == 0 ? 1 : -1, out double x, out double y);
                    if (Math.Abs(x) > 1 + 1e-6 || Math.Abs(y) > 1 + 1e-6) return false;
                }
            return true;
        }
    }

    /// <summary>Where a point of the picture goes on the screen, both from -1 to 1 across it and up it:
    /// <c>x' = XX x + XY y + X0</c>, <c>y' = YX x + YY y + Y0</c>; and the black bars over it.</summary>
    public struct CameraPicture
    {
        public double XX, XY, X0, YX, YY, Y0, Bars;

        internal static CameraPicture Of(MovePose pose, double zoom, double aspect)
        {
            // The spot a zoom is on comes to the middle as far as the picture reaches: its edge never leaves the screen's.
            double room = Math.Max(0, 1 - 1 / zoom);
            double spotX = Math.Max(-room, Math.Min(room, pose.SpotX)), spotY = Math.Max(-room, Math.Min(room, pose.SpotY));
            double a = pose.Angle * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
            double across = zoom * Math.Cos(Math.PI * pose.FlipX), up = zoom * Math.Cos(Math.PI * pose.FlipY);
            var p = new CameraPicture
            {
                // Clockwise, on a screen wider than high: turned in heights, then measured across again.
                XX = cos * across, XY = sin * up / aspect,
                YX = -sin * aspect * across, YY = cos * up,
                Bars = Math.Max(0, Math.Min(0.5, pose.Bars)),
            };
            p.X0 = 2 * pose.X - p.XX * spotX - p.XY * spotY;
            p.Y0 = 2 * pose.Y - p.YX * spotX - p.YY * spotY;
            return p;
        }

        /// <summary>Which point of the picture is at a place on the screen.</summary>
        public void Back(double x, double y, out double ofX, out double ofY)
        {
            double det = XX * YY - XY * YX;
            if (Math.Abs(det) < 1e-12) { ofX = ofY = 0; return; }
            x -= X0;
            y -= Y0;
            ofX = (YY * x - XY * y) / det;
            ofY = (XX * y - YX * x) / det;
        }

        public void Forth(double x, double y, out double toX, out double toY)
        {
            toX = XX * x + XY * y + X0;
            toY = YX * x + YY * y + Y0;
        }
    }
}
