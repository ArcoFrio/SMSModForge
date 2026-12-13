using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// The Animate action (2.0.0): what it has going on each object, and drawing them there. Which animations there are and
    /// where each brings an object is <see cref="ObjectMoves"/>.
    /// <para/>
    /// Most of them are laid over the object: once every script of the frame is done, it is put where they have it, drawn, and
    /// put back first thing in the next frame. So the mouse's drift, the game's own animations and the packs' other actions
    /// never see it, and none of them undoes another. Whatever one of those scripts changes while it is away from its place
    /// stays changed.
    /// <para/>
    /// Moving, placing and fading set the object itself, as Move GameObject, Transform GameObject and Fade sprite did before
    /// they became this action: a fade to 1 has to bring in a picture that starts at 0.
    /// <para/>
    /// Objects are followed from here rather than by a script on each, so an animation also runs out on one that is switched
    /// off meanwhile, and a fade or a place set while it is off is there when it is switched on.
    /// </summary>
    internal static class ObjectAnimations
    {
        private const string Tag = "[SMSModForge.PackPlugin] Animate: ";
        private const string OwnColours = "own colours", AllColours = "all colours";

        private sealed class Animated
        {
            public GameObject Go;
            public Transform T;
            /// <summary>What is laid over it, by the point each goes around, and its colours'.</summary>
            public readonly Dictionary<string, MoveState> Over = new Dictionary<string, MoveState>();
            /// <summary>Asked for by character: who. What is laid over them goes with them into another outfit.</summary>
            public string Character;
            /// <summary>The size its movements are measured by, and its points, in its own space.</summary>
            public float Measure;
            public Vector3 Bottom, Middle, Top;
            public Placing Place;
            public Fading Fade;

            // Where its scripts have it, and where it was put over that.
            public bool Put;
            public Vector3 WasAt, PutAt, WasScaled, PutScaled;
            public Quaternion WasTurned, PutTurned;

            public bool IsNone => Over.Count == 0 && Place == null && Fade == null;
        }

        /// <summary>Values on their way somewhere, one way after another.</summary>
        private sealed class Values
        {
            public float[] Now, From;
            public readonly List<KeyValuePair<float[], float>> Ways = new List<KeyValuePair<float[], float>>();
            public float T;

            public void Go(params KeyValuePair<float[], float>[] ways)
            {
                From = (float[])Now.Clone();
                T = 0f;
                Ways.Clear();
                Ways.AddRange(ways);
                Advance(0f, true);
            }

            public void Advance(float seconds, bool eased)
            {
                T += seconds;
                while (Ways.Count > 0)
                {
                    var way = Ways[0];
                    if (T < way.Value)
                    {
                        float u = T / way.Value;
                        if (eased) u = u * u * (3f - 2f * u);
                        for (int i = 0; i < Now.Length; i++) Now[i] = Mathf.Lerp(From[i], way.Key[i], u);
                        return;
                    }
                    T -= way.Value;
                    Now = (float[])way.Key.Clone();
                    From = (float[])way.Key.Clone();
                    Ways.RemoveAt(0);
                }
            }
        }

        private static KeyValuePair<float[], float> Way(float[] to, double over) => new KeyValuePair<float[], float>(to, (float)over);

        /// <summary>Its own place and size: x, y, and the two sides of its scale.</summary>
        private sealed class Placing
        {
            public float[] Own;
            public Values At;
            public bool Back;
        }

        /// <summary>One thing that fades: a picture, or a panel of a screen.</summary>
        private sealed class Faded
        {
            public SpriteRenderer Picture;
            public CanvasGroup Panel;
            public float Own;
            public Values At;

            public bool Here => Picture != null || Panel != null;

            public float Alpha
            {
                get => Picture != null ? Picture.color.a : Panel != null ? Panel.alpha : 0f;
                set
                {
                    if (Picture != null) { var c = Picture.color; c.a = value; Picture.color = c; }
                    else if (Panel != null) Panel.alpha = Mathf.Clamp01(value);
                }
            }
        }

        private sealed class Fading
        {
            public readonly List<Faded> Things = new List<Faded>();
            public bool Back;
        }

        /// <summary>A colour put over a picture's own until the next frame.</summary>
        private sealed class Coloured
        {
            public SpriteRenderer Picture;
            public Graphic Ui;
            public Color Was, Put;
        }

        private static readonly Dictionary<Transform, Animated> _all = new Dictionary<Transform, Animated>();
        private static readonly List<Coloured> _coloured = new List<Coloured>();
        private static GameObject _host;

        /// <summary>A new scene: nothing plays in it.</summary>
        public static void Reset()
        {
            PutBack();
            _all.Clear();
        }

        // ── What the action asks for ─────────────────────────────────────

        public static void AnimateObject(JObject p, GameObject go, PackContext ctx)
        {
            var bad = new List<string>();
            string Field(string key) => ActionRuntime.Deref((string)p[key] ?? "", ctx);
            var f = new MoveFields(Field, bad);
            var order = ObjectMoves.Read(f);
            string move = order.Move;
            if (Array.IndexOf(ObjectMoves.Moves, move) < 0)
            {
                ctx.Log?.LogWarning(Tag + "there is no '" + move + "'.");
                return;
            }
            string who = (string)p["kind"] == ObjectMoves.CharacterKind ? Field("target") : null;
            if (who != null) NowIn(who, go);
            if (!_all.TryGetValue(go.transform, out var a)) _all[go.transform] = a = new Animated { Go = go, T = go.transform };
            if (who != null) a.Character = who;
            switch (move)
            {
                case ObjectMoves.Clear:
                {
                    string which = f.Text(ObjectMoves.ClearParam, ObjectMoves.Everything);
                    Clear(a, which == ObjectMoves.Everything ? null : which, f.On(ObjectMoves.BackParam, true), (float)order.Seconds);
                    break;
                }
                case ObjectMoves.Move: Move(a, order, f); break;
                case ObjectMoves.Place: Place(a, order, f, Field); break;
                case ObjectMoves.Fade:
                    Fade(a, order, Mathf.Max(0f, (float)f.Number(ObjectMoves.ToParam, ObjectMoves.ToDefault)), f.On(ObjectMoves.ChildrenParam, true), ctx);
                    break;
                default: LayOver(a, order, f); break;
            }
            foreach (string key in bad)
                ctx.Log?.LogWarning(Tag + "'" + key + "' is '" + Field(key) + "', which is no number: the one it starts with is used.");
            if (a.IsNone && !a.Put) _all.Remove(a.T);
            else if (_host == null)
            {
                _host = new GameObject("SMSModForge Animations", typeof(PutBackFirst), typeof(PutThereLast));
                UnityEngine.Object.DontDestroyOnLoad(_host);
            }
        }

        /// <summary>A character is on the screen in this outfit, which is an object of its own: what they had going in another
        /// goes with them, unless it was asked for that outfit by name.</summary>
        public static void NowIn(string character, GameObject outfit)
        {
            if (_all.Count == 0 || outfit == null) return;
            Animated was = null;
            foreach (var a in _all.Values)
                if (a.Character == character && a.Over.Count > 0 && a.T != null && a.T != outfit.transform) was = a;
            if (was == null) return;
            if (was.Put) PutBack(was);
            if (!_all.TryGetValue(outfit.transform, out var now)) _all[outfit.transform] = now = new Animated { Go = outfit, T = outfit.transform };
            now.Character = character;
            now.Over.Clear();
            foreach (var over in was.Over) now.Over[over.Key] = over.Value;
            was.Over.Clear();
            Measure(now);
        }

        private static void LayOver(Animated a, MoveOrder order, MoveFields f)
        {
            string move = order.Move;
            string over = ObjectMoves.Is(ObjectMoves.HasChildren, move) ? (f.On(ObjectMoves.ChildrenParam, true) ? AllColours : OwnColours)
                        : ObjectMoves.AroundOf(move, f.Text(ObjectMoves.AroundParam, ObjectMoves.Suits));
            Measure(a);
            if (move == ObjectMoves.Leave) order.To = OffTheScreen(a, order.Direction);
            if (move == ObjectMoves.Enter)
            {
                // Coming in is leaving the other way round: from out of sight to where it is, and over.
                order.Move = ObjectMoves.Leave;
                order.From = OffTheScreen(a, order.Direction);
                order.To = default(MovePose);
            }
            // One of a kind that is kept, whatever point the one before went around.
            foreach (string other in a.Over.Keys.ToList())
                if (other != over && !order.Once)
                {
                    a.Over[other].Clear(order.Move, 0);
                    if (a.Over[other].IsNone) a.Over.Remove(other);
                }
            if (!a.Over.TryGetValue(over, out var state)) a.Over[over] = state = new MoveState(ObjectMoves.Kinds);
            state.Start(order);
        }

        private static void Move(Animated a, MoveOrder order, MoveFields f)
        {
            Vector3 now = a.T.position;
            var to = new Vector3((float)f.Number(ObjectMoves.XParam, "0"), (float)f.Number(ObjectMoves.YParam, "0"), now.z);
            if (f.On(ObjectMoves.RelativeParam, false)) { to.x += now.x; to.y += now.y; }
            var mover = a.Go.GetComponent<PackMover>() ?? a.Go.AddComponent<PackMover>();
            if (order.Once) mover.MoveThereAndBack(to, (float)order.Seconds, (float)order.Stays);
            else mover.MoveTo(to, (float)order.Seconds);
        }

        private static void Place(Animated a, MoveOrder order, MoveFields f, Func<string, string> field)
        {
            // Empty leaves that one as it is.
            float? Maybe(string key) => field(key).Trim().Length == 0 ? (float?)null : (float)f.Number(key, "0");
            float? x = Maybe(ObjectMoves.PlaceXParam), y = Maybe(ObjectMoves.PlaceYParam), scale = Maybe(ObjectMoves.ScaleParam);
            // A move holding it would pull it straight back.
            if (x.HasValue || y.HasValue) a.Go.GetComponent<PackMover>()?.Release();
            var now = new[] { a.T.localPosition.x, a.T.localPosition.y, a.T.localScale.x, a.T.localScale.y };
            if (a.Place == null) a.Place = new Placing { Own = now };
            a.Place.Back = false;
            a.Place.At = new Values { Now = (float[])now.Clone() };
            var to = new[] { x ?? now[0], y ?? now[1], scale ?? now[2], scale ?? now[3] };
            if (order.Once) a.Place.At.Go(Way(to, order.Seconds), Way(to, order.Stays), Way(now, order.Seconds));
            else a.Place.At.Go(Way(to, order.Seconds));
            Set(a.T, a.Place.At.Now);
        }

        private static void Fade(Animated a, MoveOrder order, float to, bool children, PackContext ctx)
        {
            if (a.Fade == null) a.Fade = new Fading();
            a.Fade.Back = false;

            // The object's own picture goes to the opacity asked for; what is in it to that much of its own, so that
            // something in it that is seen through, or not seen at all, stays so.
            void Take(SpriteRenderer picture, CanvasGroup panel, bool itself)
            {
                var thing = a.Fade.Things.FirstOrDefault(t => picture != null ? t.Picture == picture : t.Panel == panel);
                if (thing == null)
                {
                    a.Fade.Things.Add(thing = new Faded { Picture = picture, Panel = panel });
                    thing.Own = thing.Alpha;
                }
                float goal = itself ? to : thing.Own * to, now = thing.Alpha;
                thing.At = new Values { Now = new[] { now } };
                if (order.Once) thing.At.Go(Way(new[] { goal }, order.Seconds), Way(new[] { goal }, order.Stays), Way(new[] { now }, order.Seconds));
                else thing.At.Go(Way(new[] { goal }, order.Seconds));
                thing.Alpha = thing.At.Now[0];
            }

            var own = a.Go.GetComponent<SpriteRenderer>();
            if (own != null) Take(own, null, true);
            if (a.T is RectTransform && (children || own == null) && a.Go.GetComponentInParent<Canvas>(true) != null)
                Take(null, a.Go.GetComponent<CanvasGroup>() ?? a.Go.AddComponent<CanvasGroup>(), true);
            else if (children)
                foreach (var picture in a.Go.GetComponentsInChildren<SpriteRenderer>(true))
                    if (picture != own) Take(picture, null, false);
            if (a.Fade.Things.Count > 0) return;
            ctx.Log?.LogWarning(Tag + "'" + a.Go.name + "' has no picture to fade.");
            a.Fade = null;
        }

        /// <param name="move">One animation, or null for all of them.</param>
        /// <param name="back">Back to how it was; or else it stays as it is at this moment.</param>
        private static void Clear(Animated a, string move, bool back, float over)
        {
            foreach (string key in a.Over.Keys.ToList())
            {
                if (back) a.Over[key].Clear(move, over); else a.Over[key].Stop(move);
                if (a.Over[key].IsNone) a.Over.Remove(key);
            }
            if (move == null || move == ObjectMoves.Move)
            {
                var mover = a.Go.GetComponent<PackMover>();
                if (mover != null && back) mover.MoveHome(over);
                else if (mover != null) mover.Stay();
            }
            if (a.Place != null && (move == null || move == ObjectMoves.Place))
            {
                a.Place.Back = back;
                if (back) a.Place.At.Go(Way(a.Place.Own, over)); else a.Place.At.Ways.Clear();
                Set(a.T, a.Place.At.Now);
            }
            if (a.Fade != null && (move == null || move == ObjectMoves.Fade))
            {
                a.Fade.Back = back;
                foreach (var thing in a.Fade.Things)
                {
                    if (!thing.Here) continue;
                    if (back) thing.At.Go(Way(new[] { thing.Own }, over)); else thing.At.Ways.Clear();
                    thing.Alpha = thing.At.Now[0];
                }
            }
        }

        private static void Set(Transform t, float[] at)
        {
            t.localPosition = new Vector3(at[0], at[1], t.localPosition.z);
            t.localScale = new Vector3(at[2], at[3], t.localScale.z);
        }

        // ── Its size, its points and the screen's edge ───────────────────

        private static void Measure(Animated a)
        {
            if (a.Put) PutBack(a);
            Vector3 least, most;
            float unit = 1f;
            if (a.T is RectTransform rect)
            {
                least = rect.rect.min;
                most = rect.rect.max;
                if (OnTheScreen(a)) unit = Screen.height / (float)ObjectMoves.ScreenHeight;
            }
            else if (!PicturesOf(a, out least, out most))
            {
                // Nothing to see: its own point, and a size in the middle.
                a.Bottom = a.Middle = a.Top = Vector3.zero;
                a.Measure = 4f;
                return;
            }
            float x = (least.x + most.x) / 2f;
            a.Bottom = new Vector3(x, least.y, 0f);
            a.Middle = new Vector3(x, (least.y + most.y) / 2f, 0f);
            a.Top = new Vector3(x, most.y, 0f);
            a.Measure = Mathf.Clamp(a.T.TransformVector(new Vector3(0f, most.y - least.y, 0f)).magnitude,
                                    (float)ObjectMoves.LeastMeasure * unit, (float)ObjectMoves.ScreenHeight * unit);
        }

        /// <summary>Whether it is part of a screen laid over the picture, measured in the screen's own pixels.</summary>
        private static bool OnTheScreen(Animated a)
        {
            var canvas = a.T is RectTransform ? a.Go.GetComponentInParent<Canvas>(true) : null;
            return canvas != null && canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay;
        }

        /// <summary>The corners of its picture, or of those in it, in its own space; of what is off only when all of it is.</summary>
        private static bool PicturesOf(Animated a, out Vector3 least, out Vector3 most)
        {
            least = new Vector3(float.MaxValue, float.MaxValue, 0f);
            most = new Vector3(float.MinValue, float.MinValue, 0f);
            bool any = false;
            var own = a.Go.GetComponent<SpriteRenderer>();
            var pictures = own != null && own.sprite != null ? new[] { own } : a.Go.GetComponentsInChildren<SpriteRenderer>(!a.Go.activeInHierarchy);
            foreach (var picture in pictures)
            {
                if (picture.sprite == null || !picture.enabled) continue;
                var b = picture.sprite.bounds;
                for (int corner = 0; corner < 4; corner++)
                {
                    var c = new Vector3((corner & 1) == 0 ? b.min.x : b.max.x, (corner & 2) == 0 ? b.min.y : b.max.y, 0f);
                    if (picture.flipX) c.x = -c.x;
                    if (picture.flipY) c.y = -c.y;
                    c = a.T.InverseTransformPoint(picture.transform.TransformPoint(c));
                    least = Vector3.Min(least, c);
                    most = Vector3.Max(most, c);
                    any = true;
                }
            }
            return any;
        }

        /// <summary>How far it has to go to be off the screen on one side, in its own measure.</summary>
        private static MovePose OffTheScreen(Animated a, string direction)
        {
            Vector3 least, most;
            float left, right, bottom, top, spare;
            if (a.T is RectTransform rect)
            {
                var corners = new Vector3[4];
                rect.GetWorldCorners(corners);
                least = Vector3.Min(Vector3.Min(corners[0], corners[1]), Vector3.Min(corners[2], corners[3]));
                most = Vector3.Max(Vector3.Max(corners[0], corners[1]), Vector3.Max(corners[2], corners[3]));
            }
            else
            {
                if (!PicturesOf(a, out var from, out var to)) from = to = Vector3.zero;
                Vector3 p = a.T.TransformPoint(from), q = a.T.TransformPoint(to);
                least = Vector3.Min(p, q);
                most = Vector3.Max(p, q);
            }
            if (OnTheScreen(a))
            {
                left = bottom = 0f;
                right = Screen.width;
                top = Screen.height;
                spare = 10f;
            }
            else
            {
                var cam = Camera.main;
                float high = cam != null ? cam.orthographicSize : (float)ObjectMoves.ScreenHeight / 2f, wide = high * (cam != null ? cam.aspect : 16f / 9f);
                Vector3 middle = cam != null ? cam.transform.position : Vector3.zero;
                left = middle.x - wide;
                right = middle.x + wide;
                bottom = middle.y - high;
                top = middle.y + high;
                spare = 0.5f;   // the mouse's drift, and the jiggle
            }
            switch (direction)
            {
                case ObjectMoves.Right: return new MovePose { X = Mathf.Max(0f, right + spare - least.x) / a.Measure };
                case ObjectMoves.Up: return new MovePose { Y = Mathf.Max(0f, top + spare - least.y) / a.Measure };
                case ObjectMoves.Down: return new MovePose { Y = Mathf.Min(0f, bottom - spare - most.y) / a.Measure };
                default: return new MovePose { X = Mathf.Min(0f, left - spare - most.x) / a.Measure };
            }
        }

        // ── Each frame ───────────────────────────────────────────────────

        /// <summary>Before any script of the frame: every object where those have it.</summary>
        [DefaultExecutionOrder(-32000)]
        private sealed class PutBackFirst : MonoBehaviour
        {
            private void Update() => PutBack();
        }

        /// <summary>After all of them: what is laid over each.</summary>
        [DefaultExecutionOrder(32000)]
        private sealed class PutThereLast : MonoBehaviour
        {
            private void LateUpdate() => PutThere(Time.deltaTime);
        }

        private static void PutBack()
        {
            foreach (var a in _all.Values) if (a.Put) PutBack(a);
            // Only what nothing has changed since: a script that set it meant it.
            for (int i = _coloured.Count - 1; i >= 0; i--)
            {
                var c = _coloured[i];
                if (c.Picture != null && Same(c.Picture.color, c.Put)) c.Picture.color = c.Was;
                if (c.Ui != null && Same(c.Ui.color, c.Put)) c.Ui.color = c.Was;
            }
            _coloured.Clear();
        }

        private static bool Same(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) + Mathf.Abs(a.a - b.a) < 0.002f;

        private static void PutBack(Animated a)
        {
            a.Put = false;
            if (a.T == null) return;
            if ((a.T.localPosition - a.PutAt).sqrMagnitude < 1e-8f) a.T.localPosition = a.WasAt;
            if (Quaternion.Angle(a.T.localRotation, a.PutTurned) < 0.05f) a.T.localRotation = a.WasTurned;
            if ((a.T.localScale - a.PutScaled).sqrMagnitude < 1e-8f) a.T.localScale = a.WasScaled;
        }

        private static void PutThere(float seconds)
        {
            if (_all.Count == 0) return;
            List<Transform> done = null;
            foreach (var pair in _all)
            {
                var a = pair.Value;
                if (a.T != null)
                    try { Put(a, seconds); }
                    catch (Exception ex)
                    {
                        Plugin.Log?.LogWarning(Tag + "'" + a.Go.name + "' could not be animated, and is left as it is: " + ex.Message);
                        a.Over.Clear();
                        a.Place = null;
                        a.Fade = null;
                    }
                if (a.T == null || a.IsNone && !a.Put) (done = done ?? new List<Transform>()).Add(pair.Key);
            }
            if (done != null) foreach (var t in done) _all.Remove(t);
        }

        private static void Put(Animated a, float seconds)
        {
            if (a.Place != null)
            {
                if (a.Place.At.Ways.Count > 0)
                {
                    a.Place.At.Advance(seconds, true);
                    Set(a.T, a.Place.At.Now);
                }
                else if (a.Place.Back) a.Place = null;
            }
            if (a.Fade != null)
            {
                bool going = false;
                foreach (var thing in a.Fade.Things)
                {
                    if (!thing.Here || thing.At.Ways.Count == 0) continue;
                    thing.At.Advance(seconds, false);
                    thing.Alpha = thing.At.Now[0];
                    going |= thing.At.Ways.Count > 0;
                }
                if (a.Fade.Back && !going) a.Fade = null;
            }
            if (a.Over.Count == 0) return;

            Vector3 at = a.T.localPosition, scaled = a.T.localScale;
            Quaternion turned = a.T.localRotation;
            a.WasAt = at;
            a.WasScaled = scaled;
            a.WasTurned = turned;
            foreach (string around in a.Over.Keys.ToList())
            {
                var state = a.Over[around];
                state.Advance(seconds);
                if (state.IsNone) { a.Over.Remove(around); continue; }
                var pose = state.Pose();
                if (around == OwnColours || around == AllColours) { Colour(a, pose, around == AllColours); continue; }

                Vector3 point = around == ObjectMoves.Bottom ? a.Bottom : around == ObjectMoves.Middle ? a.Middle : around == ObjectMoves.Top ? a.Top : Vector3.zero;
                Vector3 pinned = at + turned * Vector3.Scale(scaled, point);
                scaled.x *= Not0((float)(Math.Exp(pose.Zoom + pose.Wide) * Math.Cos(Math.PI * pose.FlipX)));
                scaled.y *= Not0((float)(Math.Exp(pose.Zoom + pose.High) * Math.Cos(Math.PI * pose.FlipY)));
                turned = Quaternion.Euler(0f, 0f, -(float)pose.Angle) * turned;
                var gone = new Vector3((float)pose.X * a.Measure, (float)pose.Y * a.Measure, 0f);
                if (a.T.parent != null) gone = a.T.parent.InverseTransformVector(gone);
                at = pinned - turned * Vector3.Scale(scaled, point) + gone;
            }
            a.T.localPosition = at;
            a.T.localRotation = turned;
            a.T.localScale = scaled;
            // As Unity keeps them, to know them again.
            a.PutAt = a.T.localPosition;
            a.PutTurned = a.T.localRotation;
            a.PutScaled = a.T.localScale;
            a.Put = true;
        }

        private static float Not0(float v) => Mathf.Abs(v) < 0.0001f ? 0.0001f : v;

        private static void Colour(Animated a, MovePose pose, bool children)
        {
            float red = 1f - Mathf.Clamp01((float)pose.LessRed), green = 1f - Mathf.Clamp01((float)pose.LessGreen),
                  blue = 1f - Mathf.Clamp01((float)pose.LessBlue), shown = 1f - Mathf.Clamp01((float)pose.Hidden);
            Color On(Color c) => new Color(c.r * red, c.g * green, c.b * blue, c.a * shown);
            foreach (var picture in children ? a.Go.GetComponentsInChildren<SpriteRenderer>() : a.Go.GetComponents<SpriteRenderer>())
            {
                var c = new Coloured { Picture = picture, Was = picture.color };
                picture.color = On(c.Was);
                c.Put = picture.color;
                _coloured.Add(c);
            }
            foreach (var ui in children ? a.Go.GetComponentsInChildren<Graphic>() : a.Go.GetComponents<Graphic>())
            {
                var c = new Coloured { Ui = ui, Was = ui.color };
                ui.color = On(c.Was);
                c.Put = ui.color;
                _coloured.Add(c);
            }
        }

        // ── For the bridge ───────────────────────────────────────────────

        /// <summary>What an object has going, where its scripts have it, and where it was last drawn.</summary>
        internal static string Describe(GameObject go)
        {
            if (!_all.TryGetValue(go.transform, out var a))
                return "nothing; at " + V(go.transform.localPosition) + " turned " + N(go.transform.localEulerAngles.z) + " scaled " + V(go.transform.localScale);
            var going = a.Over.SelectMany(o => o.Value.Going.Select(g => g + " around " + o.Key)).ToList();
            if (a.Place != null) going.Add("place" + (a.Place.Back ? " leaving" : ""));
            if (a.Fade != null) going.Add("fade" + (a.Fade.Back ? " leaving" : ""));
            return "[" + string.Join(", ", going) + "]; measure " + N(a.Measure) + "; bottom " + V(a.Bottom) + "; top " + V(a.Top)
                   + "; at " + V(a.WasAt) + " turned " + N(a.WasTurned.eulerAngles.z) + " scaled " + V(a.WasScaled)
                   + "; drawn at " + V(a.PutAt) + " turned " + N(a.PutTurned.eulerAngles.z) + " scaled " + V(a.PutScaled);
        }

        private static string N(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        private static string V(Vector3 v) => N(v.x) + "," + N(v.y);
    }
}
