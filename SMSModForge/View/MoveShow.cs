using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using SMSModForge.Model;
using SMSModForge.Shared;

namespace SMSModForge.View;

/// <summary>
/// What a Camera controls or an Animate action does, played over and over on a small screen with a plain box on it
/// (2.0.0, Arco: "a very small preview of what it does on the right ... just a box doing the movement described").
/// The movement is the game's own (<see cref="MoveState"/>), read from the same fields. Two things are not: one too
/// small to be seen at this size is made larger (its strength still tells), and a place in the level is only roughly
/// there, for the object's own is not known here.
/// </summary>
internal sealed class MoveShow
{
    /// <summary>The small screen, and the box as it stands on it.</summary>
    internal const double Wide = 160, High = 90;
    internal static readonly Rect Box = new(67, 33, 26, 40);

    private const double Before = 0.4, After = 0.8, Seen = 1.6;
    private const double Unit = High / ObjectMoves.ScreenHeight;

    public static bool Shows(string type) => type is CameraMoves.ActionType or ObjectMoves.ActionType;

    public bool IsCamera { get; }

    private readonly MoveKinds _kinds;
    private readonly List<MoveOrder> _orders = new();
    private readonly bool _clears, _back = true;
    private readonly string? _cleared;
    private readonly double _clearOver;
    private readonly string _around;
    private readonly MovePose _colour;
    private readonly Vector _from;

    private MoveState _state;
    private double _t, _restFrom;
    private bool _started, _cleared_;

    public MoveShow(NodeActionDef action)
    {
        IsCamera = action.Type == CameraMoves.ActionType;
        _kinds = IsCamera ? CameraMoves.Kinds : ObjectMoves.Kinds;
        var fields = new MoveFields(key => action.Params.TryGetValue(key, out var v) ? v : "", null!);
        string move;
        if (IsCamera)
        {
            var order = CameraMoves.Read(fields, out var clears);
            move = order.Move;
            if (move == CameraMoves.Clear) { _clears = true; _cleared = clears; _clearOver = order.Seconds; }
            else if (Array.IndexOf(CameraMoves.Moves, move) >= 0) _orders.Add(order);
        }
        else
        {
            var order = ObjectMoves.Read(fields);
            move = order.Move;
            if (move == ObjectMoves.Clear)
            {
                _clears = true;
                _cleared = fields.Text(ObjectMoves.ClearParam, ObjectMoves.Everything);
                if (_cleared == ObjectMoves.Everything) _cleared = null;
                _clearOver = order.Seconds;
                _back = fields.On(ObjectMoves.BackParam, true);
            }
            else if (Array.IndexOf(ObjectMoves.Moves, move) >= 0) _orders.Add(OnTheScreen(order, fields, ref _from));
        }
        // Clearing is of something: what it clears is going first, with its own starting values.
        if (_clears)
            foreach (string one in _cleared != null ? new[] { _cleared } : IsCamera ? new[] { CameraMoves.Zoom, CameraMoves.Shake } : new[] { ObjectMoves.Lean, ObjectMoves.Tremble })
            {
                _orders.Add(Sample(one));
                move = one;
            }
        _around = IsCamera ? "" : ObjectMoves.AroundOf(move, _clears ? ObjectMoves.Suits : fields.Text(ObjectMoves.AroundParam, ObjectMoves.Suits));
        foreach (var order in _orders)
        {
            order.Strength *= Larger(order);
            if (order.Move is ObjectMoves.Tint or ObjectMoves.Flash) _colour = order.To;
        }
        _state = new MoveState(_kinds);
        Begin();
    }

    /// <summary>One that is kept, as the action makes it with nothing filled in.</summary>
    private MoveOrder Sample(string move)
    {
        var fields = new Dictionary<string, string> { [IsCamera ? CameraMoves.MoveParam : ObjectMoves.MoveParam] = move, [ObjectMoves.OnceParam] = "false", [ObjectMoves.SecondsParam] = "0.3" };
        switch (move)
        {
            case ObjectMoves.Move: fields[ObjectMoves.XParam] = "4"; fields[ObjectMoves.RelativeParam] = "true"; break;
            case ObjectMoves.Place: fields[ObjectMoves.ScaleParam] = "1.4"; break;
            case ObjectMoves.Fade: fields[ObjectMoves.ToParam] = "0.25"; break;
        }
        var read = new MoveFields(key => fields.TryGetValue(key, out var v) ? v : "", null!);
        var nowhere = new Vector();
        return IsCamera ? CameraMoves.Read(read, out _) : OnTheScreen(ObjectMoves.Read(read), read, ref nowhere);
    }

    /// <summary>The movements told by where the object is, for a box in the middle of a small screen.</summary>
    private static MoveOrder OnTheScreen(MoveOrder order, MoveFields f, ref Vector from)
    {
        var middle = new Point(Box.X + Box.Width / 2, Box.Y + Box.Height / 2);
        switch (order.Move)
        {
            case ObjectMoves.Enter:
            case ObjectMoves.Leave:
                const double spare = 4;
                var off = order.Direction switch
                {
                    ObjectMoves.Right => new MovePose { X = (Wide + spare - Box.Left) / Box.Height },
                    ObjectMoves.Up => new MovePose { Y = (Box.Bottom + spare) / Box.Height },
                    ObjectMoves.Down => new MovePose { Y = -(High + spare - Box.Top) / Box.Height },
                    _ => new MovePose { X = -(Box.Right + spare) / Box.Height },
                };
                if (order.Move == ObjectMoves.Leave) { order.To = off; break; }
                order.Move = ObjectMoves.Leave;   // as the game has it: leaving the other way round
                order.From = off;
                break;
            case ObjectMoves.Move:
                To(order, f.Number(ObjectMoves.XParam, "0"), f.Number(ObjectMoves.YParam, "0"), f.On(ObjectMoves.RelativeParam, false), ref from);
                break;
            case ObjectMoves.Place:
                string x = f.Text(ObjectMoves.PlaceXParam, ""), y = f.Text(ObjectMoves.PlaceYParam, "");
                if (x.Length > 0 || y.Length > 0)
                    To(order, x.Length > 0 ? f.Number(ObjectMoves.PlaceXParam, "0") : 0, y.Length > 0 ? f.Number(ObjectMoves.PlaceYParam, "0") : 0, false, ref from);
                if (f.Text(ObjectMoves.ScaleParam, "").Length > 0) order.To.Zoom = Math.Log(f.Number(ObjectMoves.ScaleParam, "1", 0.05, 20));
                break;
            case ObjectMoves.Fade:
                double to = f.Number(ObjectMoves.ToParam, ObjectMoves.ToDefault, 0, 1);
                order.To.Hidden = 1 - to;
                // To be seen whole again it has to be gone first.
                if (to > 0.99) { order.From = new MovePose { Hidden = 1 }; order.Once = false; }
                break;
        }
        return order;

        void To(MoveOrder it, double atX, double atY, bool further, ref Vector start)
        {
            double right = atX * Unit, up = atY * Unit;
            if (!further)
            {
                right -= middle.X - Wide / 2;
                up += middle.Y - High / 2;
                // Near where the box stands: it comes from the side, or nothing would be seen.
                if (Math.Abs(right) + Math.Abs(up) < 2 * Unit) start = new Vector(-5 * Unit, 0);
            }
            it.To.X = (right - start.X) / Box.Height;
            it.To.Y = (up + start.Y) / Box.Height;
        }
    }

    // ── How much larger ─────────────────────────────────────────────────────────────────────────────────────────

    private const double Least = 6, MostLarger = 10;

    private static readonly Dictionary<(bool, string, string, string), double> LargerBy = new();

    /// <summary>So that at its own strength a corner of the box goes a good six of the small screen's pixels, measured
    /// on the box. One that is about its colours has no corner to go anywhere.</summary>
    private double Larger(MoveOrder order)
    {
        var way = _kinds.WayOf(order.Move);
        if (way is MoveWay.Held or MoveWay.Turning) return 1;
        var which = (IsCamera, order.Move, order.Direction, _around);
        if (LargerBy.TryGetValue(which, out double by)) return by;
        double most = 0, length = way == MoveWay.Lasting ? 8 : _kinds.Length(order.Move);
        for (double t = 0; t < length; t += 1 / 60.0)
        {
            var pose = _kinds.At(new MoveOrder { Move = order.Move, Direction = order.Direction }, t, 1);
            var m = IsCamera ? OnTheScreen(CameraPicture.Of(pose, Math.Exp(pose.Zoom), Wide / High)) : Put(pose);
            foreach (var corner in new[] { Box.TopLeft, Box.TopRight, Box.BottomLeft, Box.BottomRight }) most = Math.Max(most, (m.Transform(corner) - corner).Length);
        }
        return LargerBy[which] = most < 1e-6 ? 1 : Math.Clamp(Least / most, 1, MostLarger);
    }

    // ── Over time ───────────────────────────────────────────────────────────────────────────────────────────────

    private void Begin()
    {
        _state = new MoveState(_kinds);
        _t = 0;
        _restFrom = -1;
        _started = _cleared_ = false;
        // What comes in from somewhere is there from the first moment.
        if (_clears || _orders.Exists(o => o.From.HasValue)) Start();
    }

    private void Start()
    {
        _started = true;
        _t = 0;
        foreach (var o in _orders)
            _state.Start(new MoveOrder
            {
                Move = o.Move, Once = o.Once, Strength = o.Strength, Speed = o.Speed, Lasts = o.Lasts, Seconds = o.Seconds, Stays = o.Stays, Times = o.Times,
                Direction = o.Direction, Against = o.Against, HideEdges = o.HideEdges, To = o.To, From = o.From,
            });
        _state.Advance(0);
    }

    public void Advance(double seconds)
    {
        if (_orders.Count == 0) return;
        _t += seconds;
        if (!_started)
        {
            if (_t < Before) return;
            seconds = _t - Before;
            Start();
            _t = seconds;
        }
        _state.Advance(seconds);
        if (_clears && !_cleared_ && _t >= Seen)
        {
            _cleared_ = true;
            if (_back) _state.Clear(_cleared, _clearOver); else { _state.Stop(_cleared); _restFrom = _t; }
        }
        if (_restFrom < 0 && Over()) _restFrom = _t;
        if (_restFrom >= 0 && _t - _restFrom >= (_state.IsNone ? After : Seen)) Begin();
    }

    /// <summary>Whether there is nothing more to see of it: it is over, or it is where it stays. What goes on does.</summary>
    private bool Over()
    {
        if (_state.IsNone) return true;
        if (_clears) return false;
        var o = _orders[0];
        return !o.Once && _kinds.WayOf(o.Move) == MoveWay.Held && _t >= o.Seconds;
    }

    // ── What is drawn ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Where the box is put, on the small screen; the camera's, which moves the picture the box is in, is
    /// <see cref="Picture"/>.</summary>
    public Matrix OfBox
    {
        get
        {
            if (IsCamera) return Matrix.Identity;
            var m = Put(_state.Pose());
            m.Translate(_from.X, _from.Y);
            return m;
        }
    }

    /// <summary>The box as a pose has it: sized and turned around its point, then moved, as the game puts an object.</summary>
    private Matrix Put(MovePose pose)
    {
        var m = Matrix.Identity;
        double x = Box.X + Box.Width / 2, y = _around == ObjectMoves.Bottom ? Box.Bottom : _around == ObjectMoves.Top ? Box.Top : Box.Y + Box.Height / 2;
        m.Translate(-x, -y);
        m.Scale(Math.Exp(pose.Zoom + pose.Wide) * Math.Cos(Math.PI * pose.FlipX), Math.Exp(pose.Zoom + pose.High) * Math.Cos(Math.PI * pose.FlipY));
        m.Rotate(pose.Angle);
        m.Translate(x + pose.X * Box.Height, y - pose.Y * Box.Height);
        return m;
    }

    /// <summary>Where the camera brings the picture, on the small screen.</summary>
    public Matrix Picture => IsCamera ? OnTheScreen(CameraMoves.Picture(_state, Wide / High)) : Matrix.Identity;

    private static Matrix OnTheScreen(CameraPicture p)
    {
        var m = new Matrix(2 / Wide, 0, 0, -2 / High, -1, 1);
        m.Append(new Matrix(p.XX, p.YX, p.XY, p.YY, p.X0, p.Y0));
        m.Append(new Matrix(Wide / 2, 0, 0, -High / 2, Wide / 2, High / 2));
        return m;
    }

    /// <summary>The height of each of the camera's black bars.</summary>
    public double Bars => IsCamera ? CameraMoves.Picture(_state, Wide / High).Bars * High : 0;

    /// <summary>How much of the box is to be seen.</summary>
    public double Shown => 1 - Math.Clamp(_state.Pose().Hidden, 0, 1);

    /// <summary>The colour put on the box, and how much of it there is of it now.</summary>
    public (Color Colour, double Much) Coloured
    {
        get
        {
            double whole = _colour.LessRed + _colour.LessGreen + _colour.LessBlue;
            if (whole < 1e-6) return (Colors.White, 0);
            var now = _state.Pose();
            static byte Byte(double less) => (byte)Math.Round(255 * (1 - Math.Clamp(less, 0, 1)));
            return (Color.FromRgb(Byte(_colour.LessRed), Byte(_colour.LessGreen), Byte(_colour.LessBlue)), Math.Clamp((now.LessRed + now.LessGreen + now.LessBlue) / whole, 0, 1));
        }
    }

    /// <summary>Where the box stood before it was sent anywhere.</summary>
    public Vector From => _from;
}
