using System;
using System.Collections.Generic;
using System.Globalization;

namespace SMSModForge.Shared
{
    /// <summary>
    /// Where something is, against how the game has it: what the Camera controls and Animate actions (2.0.0) make, several of
    /// them added up. All of it is nothing at zero, so that movements add and fade out by a plain sum.
    /// </summary>
    public struct MovePose
    {
        /// <summary>To the right and up: for the camera in widths and heights of the screen, for an object in its own measure.</summary>
        public double X, Y;
        /// <summary>The natural logarithm of how large it is, and of how wide and how high on top of that.</summary>
        public double Zoom, Wide, High;
        /// <summary>Degrees clockwise.</summary>
        public double Angle;
        /// <summary>How far round it is turned over, 1 being its other side: left to right, and top to bottom.</summary>
        public double FlipX, FlipY;
        /// <summary>What the camera's zoom brings to the middle, -1 to 1 from the middle to the edge of the screen.</summary>
        public double SpotX, SpotY;
        /// <summary>The camera's black bars above and below, each in heights of the screen.</summary>
        public double Bars;
        /// <summary>How much of an object is gone, 1 being all of it.</summary>
        public double Hidden;
        /// <summary>How much of its red, green and blue is taken away.</summary>
        public double LessRed, LessGreen, LessBlue;

        public static MovePose operator +(MovePose a, MovePose b) => new MovePose
        {
            X = a.X + b.X, Y = a.Y + b.Y, Zoom = a.Zoom + b.Zoom, Wide = a.Wide + b.Wide, High = a.High + b.High, Angle = a.Angle + b.Angle,
            FlipX = a.FlipX + b.FlipX, FlipY = a.FlipY + b.FlipY, SpotX = a.SpotX + b.SpotX, SpotY = a.SpotY + b.SpotY, Bars = a.Bars + b.Bars,
            Hidden = a.Hidden + b.Hidden, LessRed = a.LessRed + b.LessRed, LessGreen = a.LessGreen + b.LessGreen, LessBlue = a.LessBlue + b.LessBlue,
        };

        public static MovePose operator *(MovePose a, double by) => new MovePose
        {
            X = a.X * by, Y = a.Y * by, Zoom = a.Zoom * by, Wide = a.Wide * by, High = a.High * by, Angle = a.Angle * by,
            FlipX = a.FlipX * by, FlipY = a.FlipY * by, SpotX = a.SpotX * by, SpotY = a.SpotY * by, Bars = a.Bars * by,
            Hidden = a.Hidden * by, LessRed = a.LessRed * by, LessGreen = a.LessGreen * by, LessBlue = a.LessBlue * by,
        };

        /// <summary>Whether it is where the game has it. A spot alone is no zoom.</summary>
        public bool IsNone => Math.Abs(X) + Math.Abs(Y) + Math.Abs(Zoom) + Math.Abs(Wide) + Math.Abs(High) + Math.Abs(Angle) + Math.Abs(FlipX) + Math.Abs(FlipY)
                              + Math.Abs(Bars) + Math.Abs(Hidden) + Math.Abs(LessRed) + Math.Abs(LessGreen) + Math.Abs(LessBlue) < 1e-9;
    }

    /// <summary>How a movement goes.</summary>
    public enum MoveWay
    {
        /// <summary>On and on, for as long as it lasts: a shake.</summary>
        Lasting,
        /// <summary>One movement, as many times as asked: a jolt.</summary>
        Counted,
        /// <summary>Round and round, so many turns.</summary>
        Turning,
        /// <summary>It brings the thing somewhere: a zoom.</summary>
        Held,
    }

    /// <summary>One movement as an action asks for it, its numbers read.</summary>
    public sealed class MoveOrder
    {
        public string Move = "";
        public bool Once = true;
        /// <summary>1 is the movement's own.</summary>
        public double Strength = 1, Speed = 1;
        /// <summary>For a <see cref="MoveWay.Lasting"/> one played once: the seconds it goes on.</summary>
        public double Lasts = 1;
        /// <summary>For a <see cref="MoveWay.Held"/> one the seconds it takes there, for a <see cref="MoveWay.Turning"/> one those of a turn.</summary>
        public double Seconds = 0.5;
        /// <summary>For a held one played once: the seconds it stays there.</summary>
        public double Stays = 1;
        public int Times = 1;
        public string Direction = "";
        /// <summary>For a turning one: against the clock.</summary>
        public bool Against;
        /// <summary>For the camera's: the picture comes as far in as it has to for nothing past its edges to show.</summary>
        public bool HideEdges = true;
        /// <summary>For a held one: where it is brought. For another: what it needs of one, such as a flash's colour.</summary>
        public MovePose To;
        /// <summary>For a held one that comes from somewhere: where it is at its start.</summary>
        public MovePose? From;
    }

    /// <summary>The movements one action has: the camera's, or an object's.</summary>
    public abstract class MoveKinds
    {
        public abstract MoveWay WayOf(string move);

        /// <summary>How long one of a counted movement takes at its own speed, and how long until the next when it is kept: a
        /// heart beats on, a jolt comes after a rest.</summary>
        public abstract double Length(string move);

        public virtual double Every(string move) => Length(move);

        /// <summary>How quickly a lasting one comes up, and how much of its time it takes to die away when played once.</summary>
        public virtual double Rise(string move) => 0.5;

        public virtual double Fall(string move, double lasts) => Math.Min(0.6, lasts / 3);

        /// <summary>The place it has at one moment, <paramref name="t"/> seconds in at its own speed, nothing for a counted
        /// one past its length.</summary>
        public abstract MovePose At(MoveOrder order, double t, double strength);

        /// <summary>What a turning one turns.</summary>
        public virtual MovePose Turned(string move, double turns) => new MovePose { Angle = 360 * turns };

        /// <summary>The farthest it goes, for as much as the picture has to come in (the camera's).</summary>
        public virtual MovePose Reach(MoveOrder order, double strength) => default(MovePose);

        protected static double Wave(double t, double perSecond, double from = 0) => Math.Sin(2 * Math.PI * (t * perSecond + from));

        /// <summary>From 0 up to 1 and down again, smoothly, <paramref name="perSecond"/> times a second.</summary>
        protected static double Swell(double t, double perSecond) => (1 - Math.Cos(2 * Math.PI * t * perSecond)) / 2;

        /// <summary>One push: up and down again around <paramref name="at"/>, as wide as <paramref name="wide"/> each way.</summary>
        protected static double Bump(double u, double at, double wide)
        {
            double d = Math.Abs(u - at) / wide;
            return d >= 1 ? 0 : (1 + Math.Cos(Math.PI * d)) / 2;
        }
    }

    /// <summary>
    /// The movements one thing has going, and where they bring it (2.0.0).
    /// <para/>
    /// One played once ends by itself, with the thing as it was. One that is kept goes on, or stays where it went, until it is
    /// cleared: no conversation's end ends it (Arco). Of the same movement, one played once and one that is kept can run
    /// together; the same again takes the place of the one before, from where that one is.
    /// </summary>
    public sealed class MoveState
    {
        /// <summary>A movement that goes on, or so many times.</summary>
        private sealed class Wave
        {
            public MoveOrder Order;
            public double T;
            /// <summary>For a turning one: how far round it was when it started.</summary>
            public double TurnsBefore;
            /// <summary>Stopped where it is.</summary>
            public bool Frozen;
            /// <summary>Leaving: seconds since, and over how many. Not leaving: -1.</summary>
            public double Left = -1, LeaveOver;
            public MovePose LeftFrom;
        }

        /// <summary>A movement that brings the thing somewhere: where it is, where it rests, the ways still to go.</summary>
        private sealed class Place
        {
            public MovePose Now, Rest, From;
            public bool HideEdges;
            public readonly List<KeyValuePair<MovePose, double>> Ways = new List<KeyValuePair<MovePose, double>>();
            public double T;

            public void Go(MovePose to, double over) => Ways.Add(new KeyValuePair<MovePose, double>(to, over));

            public void Anew()
            {
                From = Now;
                T = 0;
                Ways.Clear();
            }
        }

        private readonly MoveKinds _kinds;
        private readonly List<Wave> _waves = new List<Wave>();
        private readonly Dictionary<string, Place> _places = new Dictionary<string, Place>();

        public MoveState(MoveKinds kinds) { _kinds = kinds; }

        public bool IsNone => _waves.Count == 0 && _places.Count == 0;

        /// <summary>The movements that have something going, for the log and the checks.</summary>
        public IEnumerable<string> Going
        {
            get
            {
                foreach (var w in _waves) yield return w.Order.Move + (w.Left >= 0 ? " leaving" : w.Frozen ? " stopped" : w.Order.Once ? " once" : " kept");
                foreach (var p in _places) yield return p.Key + (p.Value.Rest.IsNone ? " once" : " kept");
            }
        }

        public void Start(MoveOrder order)
        {
            var way = _kinds.WayOf(order.Move);
            if (way == MoveWay.Held)
            {
                if (!_places.TryGetValue(order.Move, out var place)) _places[order.Move] = place = new Place();
                if (order.From.HasValue) place.Now = order.From.Value;
                // A zoom's first spot is the one it starts from too: it goes straight in on it.
                else if (place.Now.IsNone) { place.Now.SpotX = order.To.SpotX; place.Now.SpotY = order.To.SpotY; }
                place.HideEdges = order.HideEdges;
                place.Anew();
                place.Go(order.To, order.Seconds);
                if (!order.Once) place.Rest = order.To;
                else
                {
                    // There, a while, and back to where it rests: where one that is kept has it, or nowhere.
                    var rest = place.Rest;
                    if (rest.IsNone) { rest.SpotX = order.To.SpotX; rest.SpotY = order.To.SpotY; }
                    place.Go(order.To, order.Stays);
                    place.Go(rest, order.Seconds);
                }
                return;
            }
            double turns = 0;
            foreach (var w in _waves)
                if (way == MoveWay.Turning && !order.Once && !w.Order.Once && w.Order.Move == order.Move && w.Left < 0) turns = Turns(w);
            _waves.RemoveAll(w => w.Order.Move == order.Move && w.Order.Once == order.Once);
            _waves.Add(new Wave { Order = order, TurnsBefore = turns - Math.Floor(turns) });
        }

        /// <summary>Back to how the game has it, over so many seconds: one movement, or with null all of them.</summary>
        public void Clear(string move, double over)
        {
            foreach (var w in _waves)
            {
                if (move != null && w.Order.Move != move || w.Left >= 0) continue;
                var at = Of(w, out _);
                // A turn goes back the short way round.
                at.Angle = Short(at.Angle);
                at.FlipX = Short(at.FlipX * 180) / 180;
                at.FlipY = Short(at.FlipY * 180) / 180;
                w.LeftFrom = at;
                w.Left = 0;
                w.LeaveOver = over;
            }
            if (over <= 0) _waves.RemoveAll(w => w.Left >= 0);
            foreach (string kind in new List<string>(_places.Keys))
            {
                if (move != null && kind != move) continue;
                if (over <= 0) { _places.Remove(kind); continue; }
                var place = _places[kind];
                place.Rest = default(MovePose);
                place.Anew();
                place.Go(new MovePose { SpotX = place.Now.SpotX, SpotY = place.Now.SpotY }, over);
            }
        }

        /// <summary>Stays where it is at this moment: one movement, or with null all of them.</summary>
        public void Stop(string move)
        {
            foreach (var w in _waves)
                if ((move == null || w.Order.Move == move) && w.Left < 0) { w.Frozen = true; w.Order.Once = false; }
            foreach (var place in _places)
                if (move == null || place.Key == move) { place.Value.Ways.Clear(); place.Value.Rest = place.Value.Now; }
        }

        public void Advance(double seconds)
        {
            foreach (var w in _waves)
            {
                if (w.Left >= 0) w.Left += seconds;
                else if (!w.Frozen) w.T += seconds;
            }
            _waves.RemoveAll(w => w.Left >= 0 ? w.Left >= w.LeaveOver : !w.Frozen && w.Order.Once && w.T >= Whole(w.Order));
            foreach (string kind in new List<string>(_places.Keys))
            {
                var place = _places[kind];
                place.T += seconds;
                while (place.Ways.Count > 0)
                {
                    var way = place.Ways[0];
                    if (place.T < way.Value)
                    {
                        double u = Ease(place.T / way.Value);
                        place.Now = place.From * (1 - u) + way.Key * u;
                        break;
                    }
                    place.T -= way.Value;
                    place.Now = place.From = way.Key;
                    place.Ways.RemoveAt(0);
                }
                if (place.Ways.Count == 0 && place.Now.IsNone) _places.Remove(kind);
            }
        }

        /// <summary>How long one played once takes altogether.</summary>
        private double Whole(MoveOrder o)
        {
            switch (_kinds.WayOf(o.Move))
            {
                case MoveWay.Lasting: return o.Lasts;
                case MoveWay.Turning: return Math.Max(1, o.Times) * o.Seconds;
                default: return Math.Max(1, o.Times) * _kinds.Length(o.Move) / o.Speed;
            }
        }

        private static double Turns(Wave w)
        {
            double turns = w.Order.Seconds <= 0 ? 0 : w.T / w.Order.Seconds;
            // Once: it sets off and arrives gently. Kept: it goes round evenly.
            if (w.Order.Once) turns = Ease(turns / Math.Max(1, w.Order.Times)) * Math.Max(1, w.Order.Times);
            return w.TurnsBefore + (w.Order.Against ? -turns : turns);
        }

        private MovePose Of(Wave w, out MovePose reach)
        {
            var o = w.Order;
            if (w.Left >= 0)
            {
                // It dies away where it is, still moving unless it was stopped: a shake gets smaller, it does not slide home.
                double left = 1 - Ease(w.Left / Math.Max(1e-6, w.LeaveOver));
                reach = _kinds.Reach(o, o.Strength * left);
                if (w.Frozen || _kinds.WayOf(o.Move) != MoveWay.Lasting) return w.LeftFrom * left;
                return _kinds.At(o, (w.T + w.Left) * o.Speed, o.Strength * left);
            }
            double strength = o.Strength, t = w.T * o.Speed;
            switch (_kinds.WayOf(o.Move))
            {
                case MoveWay.Turning:
                    return reach = _kinds.Turned(o.Move, Turns(w));
                case MoveWay.Lasting:
                    double rise = _kinds.Rise(o.Move);
                    strength *= Ease(w.T / (o.Once ? Math.Max(1e-6, Math.Min(rise, o.Lasts / 4)) : rise));
                    if (o.Once) strength *= Ease((o.Lasts - w.T) / Math.Max(1e-6, _kinds.Fall(o.Move, o.Lasts)));
                    break;
                default:
                    t %= o.Once ? _kinds.Length(o.Move) : _kinds.Every(o.Move);
                    break;
            }
            reach = _kinds.Reach(o, strength);
            return _kinds.At(o, t, strength);
        }

        /// <summary>Where all of it brings the thing now.</summary>
        public MovePose Pose() => Pose(out _);

        /// <param name="wide">How far out the ones that hide the edges go at most, each way.</param>
        public MovePose Pose(out MovePose wide)
        {
            MovePose pose = default(MovePose);
            wide = default(MovePose);
            foreach (var w in _waves)
            {
                pose += Of(w, out var reach);
                if (w.Order.HideEdges) Widen(ref wide, reach);
            }
            foreach (var place in _places.Values)
            {
                pose += place.Now;
                if (place.HideEdges) Widen(ref wide, place.Now);
            }
            return pose;
        }

        private static void Widen(ref MovePose wide, MovePose by)
        {
            wide.X += Math.Abs(by.X);
            wide.Y += Math.Abs(by.Y);
            wide.Angle += Math.Abs(Short(by.Angle));
        }

        private static double Short(double degrees)
        {
            double a = degrees % 360;
            return a > 180 ? a - 360 : a < -180 ? a + 360 : a;
        }

        public static double Ease(double u) => u <= 0 ? 0 : u >= 1 ? 1 : u * u * (3 - 2 * u);
    }

    /// <summary>An action's fields as they are written, read with their starting values.</summary>
    public sealed class MoveFields
    {
        private readonly Func<string, string> _get;
        private readonly ICollection<string> _notNumbers;

        /// <param name="get">A field's text with its variable read, empty when it has none.</param>
        /// <param name="notNumbers">Gets the fields that should be a number and are none.</param>
        public MoveFields(Func<string, string> get, ICollection<string> notNumbers) { _get = get; _notNumbers = notNumbers; }

        public double Number(string key, string otherwise)
        {
            string said = (_get(key) ?? "").Trim();
            if (said.Length == 0) said = otherwise;
            if (double.TryParse(said, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && !double.IsNaN(n) && !double.IsInfinity(n)) return n;
            _notNumbers?.Add(key);
            return double.Parse(otherwise, CultureInfo.InvariantCulture);
        }

        public double Number(string key, string otherwise, double least, double most) => Math.Max(least, Math.Min(most, Number(key, otherwise)));

        public string Text(string key, string otherwise)
        {
            string said = (_get(key) ?? "").Trim();
            return said.Length == 0 ? otherwise : said;
        }

        public bool On(string key, bool otherwise) => string.Equals(Text(key, otherwise ? "true" : "false"), "true", StringComparison.OrdinalIgnoreCase);
    }
}
