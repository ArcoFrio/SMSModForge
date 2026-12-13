using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Newtonsoft.Json.Linq;

namespace SMSModForge.Rendering;

/// <summary>How a particle's material blends with what is behind it.</summary>
internal enum ParticleBlend { Alpha, Additive, Multiply, Premultiplied }

/// <summary>
/// One particle out at a moment. <see cref="X"/> and <see cref="Y"/> are about the system's origin, +Y up as in Unity, in the
/// axes of what the system is under (the system's own turn applied - the wind's is 91 degrees about the vertical - and then the
/// depth dropped, as the game's camera looks straight along it). The system's own scale is already applied the way its
/// <c>scalingMode</c> says: Hierarchy and Local scale positions, motion and sizes by the system's own scale; Shape scales only
/// where particles start, by the whole hierarchy's scale, and its particles are in the world's units
/// (<see cref="GameParticleSystem.InWorldUnits"/>). The parent's frame is NOT applied: the one who draws applies it, with
/// <see cref="GameParticleSystem.LevelLocal"/> (a Local or Shape system's in the world's units, a Hierarchy one's in its
/// parent's). <see cref="Width"/> and <see cref="Height"/> are the quad's size in those units before <see cref="StretchX"/> and
/// <see cref="StretchY"/> (1 and 1 for a plain billboard; for a stretched billboard StretchX is its length over its size - the
/// picture's u, its width, is the streak's length, run back along the motion - and StretchY 1). <see cref="Rotation"/> is the
/// turn of the picture's right edge (its u), radians, counter-clockwise, in the Y-up space of X and Y. The colour is the
/// game's own numbers (start colour times colour over life). <see cref="Frame"/> counts the sheet's cells left to right, top to
/// bottom.
/// <para/>
/// What a drawer draws is the quad <see cref="RightX"/>, <see cref="RightY"/> (the picture's right edge, from its left
/// side to its right: its u) by <see cref="UpX"/>, <see cref="UpY"/> (its up edge, from the bottom to the top: its v), in the
/// same units and space as X and Y, its middle at (X + <see cref="OffsetX"/>, Y + <see cref="OffsetY"/>). For most particles the
/// Width x Height square turned by Rotation, on the particle; for one aligned to its direction (shape.alignToDirection), the card
/// Unity turns in 3D to face back along the way it set out, as the camera sees it - narrower or mirrored as it turns (measured
/// on every bird the game drew, S28, after 1.10.1). For a stretched billboard (the rain), as the game draws it (every drop of
/// both rains measured, Task 7 fix round 1): the picture's u runs back along the motion from the particle, which is the
/// streak's head - the left edge (u = 0) on it, the middle half a length behind - and its v is the streak's width to the
/// motion's right. The renderer's pivot moves the quad from there: a stretched one forward along its motion by twice the
/// pivot's y times its size, a billboard along its own edges by the pivot times its size (the snow's 2.5 sizes up).
/// <para/>
/// A system with trails (<see cref="GameParticleSystem.Trails"/>) gives each particle that has one its <see cref="Trail"/>:
/// where it was, newest first - its head where the particle is, its tail where it was the trail's time ago - in the same
/// units and space as X and Y, with <see cref="TrailWidth"/> (the particle's size when the trail's width follows it) and the
/// trail's colour (<see cref="TrailR"/>..<see cref="TrailA"/>: the trail's colour over the particle's life, times the
/// particle's colour when it inherits it); the trail's own curves along its length are the system's
/// (<see cref="GameParticleSystem.TrailSettings.WidthAt"/>, <see cref="GameParticleSystem.TrailSettings.ColourAt"/>). A
/// particle that has died but whose trail stays a while (trails that do not die with their particle) comes with
/// <see cref="A"/> 0 - nothing of itself to draw - and the trail it left. The trail's points are valid until the next
/// <see cref="GameParticles.At"/> into the same list.
/// <para/>
/// <see cref="Key"/> is the particle's birth (the key its draws are made from): the same particle has the same key at every
/// moment it is out, so it can be followed from one moment to the next, as the game's own are by their seeds.
/// <see cref="Gone"/> marks one that has died and is out only for its trail.
/// </summary>
internal readonly record struct GameParticle(double X, double Y, double Width, double Height, double Rotation,
    float R, float G, float B, float A, int Frame, double StretchX, double StretchY,
    double RightX = 0, double RightY = 0, double UpX = 0, double UpY = 0,
    IReadOnlyList<Point>? Trail = null, double TrailWidth = 0, float TrailR = 0, float TrailG = 0, float TrailB = 0, float TrailA = 0,
    double OffsetX = 0, double OffsetY = 0, int Key = -1, bool Gone = false);

/// <summary>
/// One of the game's particle systems, read from its description (one value of VanillaAmbience/systems.json, written
/// from the running game by the Debug bridge's <c>particles-json</c>). Nothing here moves: <see cref="GameParticles"/>
/// works the particles out from a time.
/// </summary>
internal sealed class GameParticleSystem
{
    // The modules this player reads. Any other that a system enables is named in UnreadModules, so a system it cannot
    // draw faithfully says so instead of looking right by luck.
    private static readonly string[] ReadModules =
    {
        "velocityOverLifetime", "colorOverLifetime", "noise", "textureSheetAnimation", "sizeOverLifetime", "trails",
        "rotationOverLifetime", "forceOverLifetime", "limitVelocityOverLifetime",
    };

    // The shapes and render modes this player draws; any other a system uses is named in UnreadModules too
    // ("shape:Donut", "renderMode:Mesh"), so it cannot look right by luck; so are trails as ribbons through the particles.
    private static readonly string[] HandledShapes = { "Sphere", "Hemisphere", "Cone", "Circle", "Edge", "Rectangle", "Box" };
    private static readonly string[] HandledRenderModes = { "Billboard", "Stretch" };

    internal sealed class Curve
    {
        private string _mode = "Constant";
        private int _kind;   // the mode as a number (read for every particle many times a frame): Constant, TwoConstants, Curve, TwoCurves, other

        public string Mode
        {
            get => _mode;
            set
            {
                _mode = value;
                _kind = value switch { "Constant" => 0, "TwoConstants" => 1, "Curve" => 2, "TwoCurves" => 3, _ => 4 };
            }
        }

        public double Constant, Min, Max, Multiplier = 1;
        public double[][] Keys = Array.Empty<double[]>(), KeysMin = Array.Empty<double[]>();

        public static Curve Read(JToken? t, double fallback = 0)
        {
            var c = new Curve { Constant = fallback, Min = fallback, Max = fallback };
            if (t is not JObject o) return c;
            c.Mode = (string?)o["mode"] ?? "Constant";
            c.Constant = (double?)o["constant"] ?? fallback;
            c.Min = (double?)o["constantMin"] ?? c.Constant;
            c.Max = (double?)o["constantMax"] ?? c.Constant;
            c.Multiplier = (double?)o["multiplier"] ?? 1;
            c.Keys = ReadKeys(o["keys"]);
            c.KeysMin = ReadKeys(o["keysMin"]);
            return c;
        }

        private static double[][] ReadKeys(JToken? t)
            => t is JArray a ? a.OfType<JArray>().Select(k => k.Select(v => (double)v).ToArray()).Where(k => k.Length >= 2).ToArray()
                             : Array.Empty<double[]>();

        public bool IsRandom => _kind == 1 || _kind == 3;

        public bool IsFlat => _kind <= 1;

        /// <summary>A single curve, the same for every particle.</summary>
        public bool IsOneCurve => _kind == 2;

        /// <summary>The curve at <paramref name="x"/> (the normalised age or time), for a particle whose draw is <paramref name="r"/>.</summary>
        public double Eval(double x, double r)
        {
            switch (_kind)
            {
                case 0: return Constant;
                case 1: return Min + (Max - Min) * r;
                case 2: return Hermite(Keys, x) * Multiplier;
                case 3:
                    double lo = Hermite(KeysMin, x), hi = Hermite(Keys, x);
                    return (lo + (hi - lo) * r) * Multiplier;
                default: return Constant;
            }
        }

        private double[]? _integral;
        private const int IntegralSteps = 256;

        /// <summary>The curve's integral from 0 to <paramref name="x"/> (0..1) for a single curve: worked out once, Simpson's rule on
        /// each of its 256 pieces (exact on a cubic key's piece), straight between them.</summary>
        public double IntegralTo(double x)
        {
            var t = _integral ??= BuildIntegral();
            double pos = Math.Clamp(x, 0, 1) * IntegralSteps;
            int i = Math.Min(IntegralSteps - 1, (int)pos);
            double past = 0;
            if (x > 1) past = (x - 1) * Eval(1, 0.5);   // beyond its end it stays at its last value
            return t[i] + (t[i + 1] - t[i]) * (pos - i) + past;
        }

        private double[] BuildIntegral()
        {
            var t = new double[IntegralSteps + 1];
            double h = 1.0 / IntegralSteps;
            for (int i = 1; i <= IntegralSteps; i++)
            {
                double a = (i - 1) * h, b = i * h;
                t[i] = t[i - 1] + (Eval(a, 0.5) + 4 * Eval((a + b) * 0.5, 0.5) + Eval(b, 0.5)) * h / 6;
            }
            return t;
        }

        /// <summary>A value that does not vary by particle or age: the middle of the two forms (a rate that is "between two").</summary>
        public double Mean(double x)
        {
            switch (Mode)
            {
                case "TwoConstants": return (Min + Max) * 0.5;
                case "TwoCurves": return (Hermite(KeysMin, x) + Hermite(Keys, x)) * 0.5 * Multiplier;
                default: return Eval(x, 0.5);
            }
        }

        /// <summary>The largest value it reaches over its whole range (a lifetime's upper bound).</summary>
        public double MaxValue()
        {
            switch (Mode)
            {
                case "TwoConstants": return Math.Max(Min, Max);
                case "Curve": return Keys.Length == 0 ? 0 : Keys.Max(k => k[1]) * Multiplier;
                case "TwoCurves": return Math.Max(Keys.Length == 0 ? 0 : Keys.Max(k => k[1]), KeysMin.Length == 0 ? 0 : KeysMin.Max(k => k[1])) * Multiplier;
                default: return Constant;
            }
        }

        private static double Hermite(double[][] keys, double x)
        {
            if (keys.Length == 0) return 0;
            if (x <= keys[0][0]) return keys[0][1];
            var last = keys[^1];
            if (x >= last[0]) return last[1];
            for (int i = 0; i + 1 < keys.Length; i++)
            {
                double[] a = keys[i], b = keys[i + 1];
                if (x > b[0]) continue;
                double dt = b[0] - a[0];
                if (dt <= 0) return b[1];
                double outT = a.Length > 3 ? a[3] : 0, inT = b.Length > 2 ? b[2] : 0;
                if (double.IsInfinity(outT) || double.IsInfinity(inT) || double.IsNaN(outT) || double.IsNaN(inT)) return a[1];   // a stepped key
                double s = (x - a[0]) / dt, s2 = s * s, s3 = s2 * s;
                return (2 * s3 - 3 * s2 + 1) * a[1] + (s3 - 2 * s2 + s) * outT * dt + (-2 * s3 + 3 * s2) * b[1] + (s3 - s2) * inT * dt;
            }
            return last[1];
        }
    }

    internal sealed class Gradient
    {
        public bool Fixed;
        public double[][] Colour = Array.Empty<double[]>();   // time, r, g, b
        public double[][] Alpha = Array.Empty<double[]>();    // time, a

        public static Gradient? Read(JToken? t)
        {
            if (t is not JObject o) return null;
            var g = new Gradient { Fixed = string.Equals((string?)o["blend"], "Fixed", StringComparison.OrdinalIgnoreCase) };
            g.Colour = Keys(o["color"], 4);
            g.Alpha = Keys(o["alpha"], 2);
            return g;
        }

        private static double[][] Keys(JToken? t, int n)
            => t is JArray a ? a.OfType<JArray>().Select(k => k.Select(v => (double)v).ToArray()).Where(k => k.Length >= n).OrderBy(k => k[0]).ToArray()
                             : Array.Empty<double[]>();

        /// <summary>The colour at <paramref name="x"/>: each channel between the keys either side (no arrays made: it is read for
        /// every particle every frame).</summary>
        public (double R, double G, double B, double A) At(double x)
            => (Channel(Colour, x, 1), Channel(Colour, x, 2), Channel(Colour, x, 3), Channel(Alpha, x, 1));

        private double Channel(double[][] keys, double x, int column)
        {
            if (keys.Length == 0) return 1;
            if (x <= keys[0][0]) return keys[0][column];
            if (x >= keys[^1][0]) return keys[^1][column];
            for (int j = 0; j + 1 < keys.Length; j++)
            {
                double[] a = keys[j], b = keys[j + 1];
                if (x > b[0]) continue;
                double s = b[0] > a[0] ? (x - a[0]) / (b[0] - a[0]) : 1;
                return Fixed ? b[column] : a[column] + (b[column] - a[column]) * s;
            }
            return 0;
        }

        /// <summary>The most alpha it has anywhere.</summary>
        public double MaxAlpha() => Alpha.Length == 0 ? 1 : Alpha.Max(k => k[1]);
    }

    /// <summary>A start colour: a colour, two, a gradient, two or any colour of one.</summary>
    internal sealed class ColourSource
    {
        public string Mode = "Color";
        public double[] Min = { 1, 1, 1, 1 }, Max = { 1, 1, 1, 1 };
        public Gradient? Keys, KeysMin;

        public static ColourSource Read(JToken? t)
        {
            var c = new ColourSource();
            if (t is not JObject o) return c;
            c.Mode = (string?)o["mode"] ?? "Color";
            c.Min = Rgba(o["colorMin"], c.Min);
            c.Max = Rgba(o["colorMax"], c.Max);
            c.Keys = Gradient.Read(o["keys"]);
            c.KeysMin = Gradient.Read(o["keysMin"]);
            return c;
        }

        private static double[] Rgba(JToken? t, double[] d)
            => t is JArray a && a.Count >= 3 ? new[] { (double)a[0], (double)a[1], (double)a[2], a.Count > 3 ? (double)a[3] : 1 } : d;

        /// <summary><paramref name="r"/> is the particle's draw; <paramref name="x"/> is where the system is in its cycle.</summary>
        public (double R, double G, double B, double A) At(double x, double r)
        {
            switch (Mode)
            {
                case "TwoColors":
                    return (Min[0] + (Max[0] - Min[0]) * r, Min[1] + (Max[1] - Min[1]) * r, Min[2] + (Max[2] - Min[2]) * r, Min[3] + (Max[3] - Min[3]) * r);
                case "Gradient":
                    return Keys?.At(x) ?? (Max[0], Max[1], Max[2], Max[3]);
                case "RandomColor":
                    return Keys?.At(r) ?? (Max[0], Max[1], Max[2], Max[3]);
                case "TwoGradients":
                    if (Keys == null || KeysMin == null) return (Max[0], Max[1], Max[2], Max[3]);
                    var u = Keys.At(x); var l = KeysMin.At(x);
                    return (l.R + (u.R - l.R) * r, l.G + (u.G - l.G) * r, l.B + (u.B - l.B) * r, l.A + (u.A - l.A) * r);
                default: return (Max[0], Max[1], Max[2], Max[3]);
            }
        }

        /// <summary>The most alpha it can give any particle.</summary>
        public double MaxAlpha() => Mode switch
        {
            "TwoColors" => Math.Max(Min[3], Max[3]),
            "Gradient" or "RandomColor" => Keys?.MaxAlpha() ?? Max[3],
            "TwoGradients" => Math.Max(Keys?.MaxAlpha() ?? Max[3], KeysMin?.MaxAlpha() ?? Max[3]),
            _ => Max[3],
        };
    }

    internal sealed class Burst
    {
        public double Time, Probability = 1, Interval = 0.01;
        public int Cycles = 1;   // 0 repeats for ever (Unity)
        public Curve Count = new();
    }

    /// <summary>
    /// The trails module (Unity's Trails, PerParticle): each particle (a <see cref="Ratio"/> of them) draws a ribbon through
    /// where it was, each point living <see cref="Lifetime"/> times the particle's lifetime. The weather's wind and the inside
    /// rain's drops draw through theirs alone. With its material: what the drawer needs to draw it as the game does.
    /// </summary>
    internal sealed class TrailSettings
    {
        public double Ratio = 1, MinVertexDistance = 0.2;
        public Curve Lifetime = Curve.Read(null, 1), WidthOverTrail = Curve.Read(null, 1);
        public bool DieWithParticles = true, SizeAffectsWidth = true, InheritParticleColor;
        public ColourSource ColourOverLifetime = new(), ColourOverTrail = new();
        /// <summary>How the picture lies along the trail ("Stretch": once over its whole length; Unity's other modes tile it).</summary>
        public string TextureMode = "Stretch";
        public (double X, double Y) TextureScale = (1, 1);
        public ParticleBlend Blend;
        /// <summary>Whether the room's 2D lights touch it (its shader is one of URP's 2D lit ones).</summary>
        public bool Lit;
        public BitmapSource? Texture;
        /// <summary>How the game reads its picture: "Point", "Bilinear" or "Trilinear" (null with no picture), and how many
        /// copies it has (1: none smaller; 0 with no picture).</summary>
        public string? TextureFilter;
        public int TextureMips;
        public string? Shader;

        /// <summary>Its width along it, <paramref name="t"/> 0 at the head (the particle) and 1 at the tail, times
        /// <see cref="GameParticle.TrailWidth"/>.</summary>
        public double WidthAt(double t) => WidthOverTrail.Eval(t, 0.5);

        /// <summary>Its colour along it, <paramref name="t"/> 0 at the head and 1 at the tail, times the particle's trail colour.</summary>
        public (double R, double G, double B, double A) ColourAt(double t) => ColourOverTrail.At(t, 0.5);

        /// <summary>
        /// What the trail material's program multiplies the colour by, in linear light (the Cartoon FX Ubershader's Universal2D
        /// pass, the one the 2D renderer runs - the game's own compiled program read with Tools/Shaders/extract.py, Task 9c:
        /// p1_ps_72 for the wind, p1_ps_71 for the inside drops): its HDR multiplier when that is above 0; and with its direct
        /// lighting on (_CFXR_LIGHTING_DIRECT), lerp(_ShadowColor, _LightColor0, a ramp of N.L) plus four vertex lights. The 2D
        /// renderer sets none of those lights (read live: 0), so the ramp sits at its middle and the colour is times half the
        /// shadow colour - the drops' black: in the game they only darken what is behind them (0 of 28,556 pixels brighter,
        /// Task 9c's capture). 1 for a material without either.
        /// </summary>
        public (double R, double G, double B) ColourScale = (1, 1, 1);

        /// <summary>The HDR multiplier's part of <see cref="ColourScale"/> alone (the colour scale as it would be with the
        /// lighting left out - the control of the test that holds the drops to the game's colour).</summary>
        public double HdrScale = 1;

        /// <summary>Its program's dissolve (_CFXR_DISSOLVE: the inside drops'), or null for none.</summary>
        public TrailDissolve? Dissolve;
    }

    /// <summary>
    /// The trail material's dissolve (the Cartoon FX Ubershader's _CFXR_DISSOLVE, its Universal2D program p1_ps_71 read from the
    /// game): the alpha cut away along the trail by a "dissolve amount" the program reads from TEXCOORD1. The trail's mesh has no
    /// such stream (its renderer's trail streams are Position, Normal, Color, UV - read live, particles-trails) and the game's
    /// card reads the trail's own uv there, (u, v, 0, 0): measured, Task 9c - against the drops' darkening in the game's own
    /// frame, every other reading of it fits far worse (correlation 0.92 against 0.26 with none, 0.45 with z = 0.5). So the
    /// dissolve's noise picture (TEXCOORD1.z times it) plays no part: what is left of the trail is the band from u 0.476 to
    /// (1 + v) / 2.1, as the game draws it (none of its pixels nearer the head than u 0.45 darkened).
    /// </summary>
    internal sealed class TrailDissolve
    {
        /// <summary>_DissolveSmooth: half the width of the smoothstep at the dissolve's edge.</summary>
        public double Smooth = 0.1;
        /// <summary>_DoubleDissolve: a second edge, TEXCOORD1.y behind the first, takes away what is past it.</summary>
        public bool Double;
        /// <summary>_InvertDissolveTex.</summary>
        public bool Invert;

        /// <summary>The alpha at the trail's (<paramref name="u"/>, <paramref name="v"/>) - u 0 at the head, 1 at the tail; v 0 on
        /// the motion's left side, 1 on its right - for a pixel whose picture's alpha times the colour's is <paramref name="a"/>:
        /// the program's arithmetic, operation for operation.</summary>
        public double Alpha(double u, double v, double a)
        {
            // TEXCOORD1 = (u, v, 0, 0). The dissolve offset along uv x (_UseDissolveOffsetUV): (noise x 2 - 1) x TEXCOORD1.z + u.
            double x = u;
            if (!Invert) x = 1 - x;
            double lo = x - Smooth, k = 1 / ((x + Smooth) - lo);
            double amount = u * (Smooth * 2 + 1) - Smooth;
            double alpha = Step01((amount - lo) * k) * a;
            if (Double && v > 0) alpha = Math.Clamp(alpha - Step01((amount - v - lo) * k), 0, 1);
            return Math.Min(alpha, 1);
        }

        /// <summary>The program's smoothstep: t clamped to 0..1, then t^2 (3 - 2t).</summary>
        private static double Step01(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return t * t * (t * -2 + 3);
        }
    }

    /// <summary>
    /// The Cartoon FX Remaster "Particle Procedural Glow" the snow draws with - no picture: a disc worked out across the quad.
    /// Its Universal2D program, as the game ships it (the one the 2D renderer runs; the game's own compiled shader read with
    /// Tools/Shaders/extract.py, 2026-11-30): with g = max(0, 1 - r^2)^Power (r the distance from the quad's middle in
    /// half-widths, Power 0, 2, 4 or 8 by its "Apply Power of" keyword), the alpha is
    /// min(1, min(30 g, 1) x clamp(lerp(Circle Min, Circle Max, g), 0, Max Value) x the colour's alpha), and the colour is the
    /// particle's times the HDR Multiplier when that is above 0. Blended as its material says (the snow: additive). The
    /// material's own numbers; the shader's defaults for any it lacks.
    /// </summary>
    internal sealed class GlowSettings
    {
        public int Power;
        public double CircleMin, CircleMax = 1, MaxValue = 10, HdrMultiply = 2;

        /// <summary>The alpha at (<paramref name="x"/>, <paramref name="y"/>) from the quad's middle, in half-widths (1 is the
        /// quad's edge), for a particle whose colour's alpha is <paramref name="alpha"/>.</summary>
        public double Alpha(double x, double y, double alpha)
        {
            double g = Math.Max(0, 1 - (x * x + y * y));
            switch (Power)
            {
                case 2: g *= g; break;
                case 4: g *= g; g *= g; break;
                case 8: g *= g; g *= g; g *= g; break;
            }
            double body = Math.Min(Math.Max(CircleMin + (CircleMax - CircleMin) * g, 0), MaxValue);
            return Math.Min(Math.Min(30 * g, 1) * body * alpha, 1);
        }

        /// <summary>What the particle's colour is multiplied by.</summary>
        public double ColourScale => HdrMultiply > 0 ? HdrMultiply : 1;
    }

    // ── What a description says ─────────────────────────────────────────

    public string Id { get; }
    public string SortingLayer { get; }
    public int SortingOrder { get; }
    public ParticleBlend Blend { get; }
    public BitmapSource? Texture { get; private set; }
    /// <summary>How the game reads <see cref="Texture"/>: "Point", "Bilinear" or "Trilinear" (null when the system draws no picture).
    /// The seagulls' is Point; the weather's are Bilinear. An author's own picture is read as the plugin loads it: Bilinear.</summary>
    public string? TextureFilter { get; private set; }
    /// <summary>How many copies of <see cref="Texture"/> the game has, itself included (1: none smaller; 0 with no picture).</summary>
    public int TextureMips { get; private set; }
    /// <summary>Whether the room's 2D lights touch the particles: their material's shader is one of URP's 2D lit ones
    /// (Sprite-Lit-Default). The game's particle shaders (Cartoon FX, Mobile/Particles) are unlit.</summary>
    public bool Lit { get; }
    /// <summary>Whether the particles themselves draw anything: not when no particle ever has any alpha (the inside rain's drops,
    /// started at alpha 0) or when their material clips every pixel they have (the wind's "cfxr hidden": alpha clipped below 1,
    /// the wind's own 0.2). Such a system draws through its trails alone.</summary>
    public bool DrawsParticles { get; }
    /// <summary>The trails module and its material when it is on (null otherwise).</summary>
    public TrailSettings? Trails { get; }
    /// <summary>
    /// How many steps a trail's path is worked out in (its points are where the particle was at those, thinned to the trails' least
    /// vertex distance): the system's share of a frame's budget of about 8000 path points, for as many particles with trails as
    /// it can have out - the wind's few get the most (64: a 40-unit sweep in pieces under a unit long), the inside rain's 600 drops
    /// 13 each (their faint streaks, about six points apiece). Fixed for the system, so the same moment is the same picture.
    /// </summary>
    internal int TrailSteps { get; } = MostTrailSteps;
    internal const int MostTrailSteps = 64, LeastTrailSteps = 8;
    private const double TrailPointsAFrame = 8192;
    /// <summary>
    /// The ages, in seconds of a particle's life, its trail's points can be laid at: every <see cref="TrailStep"/> from its birth
    /// (its longest life over <see cref="TrailSteps"/>). The same for every particle and every frame, so a point once laid stays
    /// where it is, as the game's do: the game lays a vertex at the particle each frame it has moved the least vertex distance
    /// from the last, and leaves it there (measured on the wind's sweeps and the inside drops, Task 9c: a laid vertex moved
    /// 0 from one frame to the next, at the median and the 90th percentile).
    /// </summary>
    internal double TrailStep { get; } = 1.0 / MostTrailSteps;
    /// <summary>The procedural glow its material draws instead of a picture (the snow), null for any other.</summary>
    public GlowSettings? Glow { get; }
    /// <summary>The renderer's pivot, in multiples of the particle's size (Unity's ParticleSystemRenderer.pivot), applied as the game
    /// draws it in <see cref="GameParticle.OffsetX"/>/<see cref="GameParticle.OffsetY"/>: measured on the weather's (0, 2.5) against 0
    /// with the bridge's particles-pivot (Task 7 fix round 1) - a billboard's quad moved by it times its size along its own edges
    /// (the snow: 2.500 sizes up), a stretched one's forward along its motion by twice its y times the size (the rain: 5.00).</summary>
    internal (double X, double Y) Pivot { get; }
    /// <summary>Whether its particles are in the world's units, every parent's scale ignored: a Local system (its own scale alone,
    /// already in them) and a Shape one (the whole hierarchy's scale on where they start alone, already applied). A Hierarchy
    /// system's are in its parent's units; the drawer adds its parent's scale.</summary>
    public bool InWorldUnits { get; }
    /// <summary>How much bigger the emitter's shape is in the particles' units than as the description gives it: the system's own
    /// scale (Local, Hierarchy), or the whole hierarchy's (Shape) - where particles start, for a box drawn round them.</summary>
    internal double StartScaleX { get; }
    internal double StartScaleY { get; }
    /// <summary>The description this system was made from (never changed: <see cref="EffectSettingsOnSystem"/> works on a copy).</summary>
    internal JObject Description { get; }
    /// <summary>How much bigger the system is in the scene than under its level root: the root's own scale (its lossy scale over
    /// its local one; 1 when the description has none). A system drawn in the level's own units ignores it; one drawn on the
    /// screen (the FX tab) takes it, as the game's copy has the source's lossy scale.</summary>
    internal double RootScale { get; }
    /// <summary>Where the system is in the game's world (its position there), or null when the description has none.</summary>
    internal (double X, double Y)? WorldPosition { get; }
    /// <summary>Where the system is under its parent (its local position, in the parent's units; 0,0 when the description has
    /// none): for one of several systems an effect copies together (<see cref="Shared.Effects.FX.GameSystemsOf"/>), where it
    /// stands in the copy.</summary>
    internal (double X, double Y) LocalPosition { get; }
    /// <summary>The system's path in the game's scene, as the bridge read it ("" when the description has none).</summary>
    internal string ScenePath { get; }
    public int TilesX { get; }
    public int TilesY { get; }
    public IReadOnlyList<string> UnreadModules { get; }
    /// <summary>Where the system sits under the level's root (position) and its own local scale. The scale is ALREADY applied
    /// in <see cref="GameParticles.At"/>'s output (X, Y, Width, Height): whoever draws places the particles by X and Y here
    /// under the level root's frame only, and never multiplies by this scale again. Zeros with scale 1 when the system has none.</summary>
    public (double X, double Y, double ScaleX, double ScaleY) LevelLocal { get; }

    /// <summary>
    /// For one of the game's weather systems (at the scene's root, Weather_System_Outside / _Inside, switched on with its
    /// weather): which weather it plays - its form, "Outside" or "Inside", and its kind, "Rain" or "Snow" - and where it stands
    /// from the game's camera, in the world's units, x right and y up (the description's weather block: its world position less
    /// the camera's, read with the camera where a place's camera is). Null for any other system.
    /// </summary>
    public (string Form, string Kind, double X, double Y)? Weather { get; }

    internal double GravityY { get; }
    internal double Duration { get; }
    internal bool Loop { get; }
    internal bool Prewarm { get; }
    internal double Delay { get; }
    internal double SimSpeed { get; }
    internal int MaxParticles { get; }
    internal string ScalingMode { get; }
    internal double ScaleX { get; }
    internal double ScaleY { get; }
    internal Curve Lifetime { get; }
    internal Curve Speed { get; }
    internal Curve Size { get; }
    internal Curve? SizeX { get; }
    internal Curve? SizeY { get; }
    internal Curve Rotation { get; }
    internal ColourSource StartColour { get; }
    internal Curve GravityModifier { get; }
    internal Curve Rate { get; }
    internal List<Burst> Bursts { get; } = new();
    internal string ShapeType { get; }
    internal bool ShapeOn { get; }
    internal double ShapeRadius, ShapeThickness, ShapeAngle, ShapeArc, ShapeLength;
    internal double[] ShapePos = new double[3], ShapeRot = new double[3], ShapeScale = { 1, 1, 1 }, BoxThickness = new double[3];
    internal bool AlignToDirection { get; }
    internal double RandomDirection { get; }
    internal double SphericalDirection { get; }
    internal bool RenderStretch { get; }
    internal double LengthScale { get; }
    internal double VelocityScale { get; }

    // How the player applies the transform (worked out once, not per particle).
    /// <summary>Shape scaling: the transform's scale is on the emitter's shape alone.</summary>
    internal bool ScalesShapeOnly { get; }
    /// <summary>The scale on the shape's points in Shape mode (the whole hierarchy's: the lossy scale; the system's own when the
    /// description has none).</summary>
    internal double ShapeKx { get; }
    internal double ShapeKy { get; }
    internal double ShapeKz { get; }
    /// <summary>The scale on everything a particle is (position, motion, size): the system's own in Local and Hierarchy, 1 in Shape.</summary>
    internal double OutKx { get; }
    internal double OutKy { get; }
    /// <summary>The system's own turn in the world (Unity's Euler degrees: z, then x, then y), and whether there is one.</summary>
    internal double[] Turn { get; } = new double[3];
    internal bool Turned { get; }
    /// <summary><see cref="Turn"/> and the shape's own turn, as the cosines and sines the player turns by.</summary>
    internal Turns SystemTurn { get; private set; }
    internal Turns ShapeTurn { get; private set; }

    /// <summary>A turn in Unity's order (about z, then x, then y): each angle's cosine and sine, and which angles there are.</summary>
    internal readonly struct Turns
    {
        public readonly bool X, Y, Z;
        public readonly double Cx, Sx, Cy, Sy, Cz, Sz;

        public Turns(double[] degrees)
        {
            double rx = degrees[0] * Math.PI / 180, ry = degrees[1] * Math.PI / 180, rz = degrees[2] * Math.PI / 180;
            X = rx != 0; Y = ry != 0; Z = rz != 0;
            Cx = Math.Cos(rx); Sx = Math.Sin(rx); Cy = Math.Cos(ry); Sy = Math.Sin(ry); Cz = Math.Cos(rz); Sz = Math.Sin(rz);
        }
    }
    /// <summary>Velocity over lifetime given in the system's own axes (turned with it) rather than the world's.</summary>
    internal bool VelocityTurns { get; }
    /// <summary>Every part of the velocity is the same at every age (constants, or random between two): its integral needs one read.</summary>
    internal bool VelocityIsFlat { get; }
    /// <summary>Of the velocity only the speed modifier changes with age, and it is one curve for all (the rain's): its integral is
    /// read from the curve's own table.</summary>
    internal bool OnlySpeedVaries { get; }
    /// <summary>It orbits about its origin (velocity over lifetime's orbital z is not nothing).</summary>
    internal bool Orbiting { get; }
    /// <summary>Its gravity modifier is not nothing: the noise is read along the path gravity bends.</summary>
    internal bool Falls { get; }

    // Modules
    internal Curve? VelX, VelY, VelZ, VelSpeed, VelRadial, VelOrbitalZ;
    internal ColourSource? OverLife;
    internal Curve? SizeOver, SizeOverX, SizeOverY;
    internal bool SizeOverSeparate;
    internal Curve? RotOver;

    /// <summary>Force over Lifetime: what pushes it, along the world's axes or (<see cref="ForceTurns"/>) its own.</summary>
    internal Curve? ForceX, ForceY, ForceZ;
    internal bool ForceTurns;

    /// <summary>Limit Velocity over Lifetime: the speed above which it slows, and by how much of what is over, thirty times a
    /// second.</summary>
    internal Curve? Limit;
    internal double LimitDampen;

    /// <summary>Whether the speed it set out with changes as it goes (a force, a limit): its path is then added up step by step
    /// rather than worked out from its start.</summary>
    internal bool Driven { get; }
    internal NoiseSettings? Noise;
    internal SheetSettings? Sheet;

    internal sealed class NoiseSettings
    {
        public Curve StrengthX = new(), StrengthY = new(), Scroll = new(), Remap = new(), PositionAmount = new(), RotationAmount = new(), SizeAmount = new();
        public bool RemapOn, Damping;
        public double Frequency = 1, OctaveMultiplier = 0.5, OctaveScale = 2;
        public int Octaves = 1;
    }

    internal sealed class SheetSettings
    {
        public Curve Frame = new(), StartFrame = new();
        public int TilesX = 1, TilesY = 1, Cycles = 1;
        public bool SingleRow, RowRandom = true;
        public int RowIndex;
    }

    private GameParticleSystem(JObject d)
    {
        Id = (string?)d["id"] ?? "";
        Description = d;
        var gv = d["gravity"] as JArray;
        GravityY = gv != null && gv.Count > 1 ? (double)gv[1] : -9.81;

        var m = d["main"] as JObject ?? new JObject();
        Duration = Math.Max(0.0001, (double?)m["duration"] ?? 5);
        Loop = (bool?)m["loop"] ?? true;
        Prewarm = (bool?)m["prewarm"] ?? false;
        Delay = Curve.Read(m["startDelay"]).Mean(0);
        SimSpeed = (double?)m["simulationSpeed"] ?? 1;
        MaxParticles = (int?)m["maxParticles"] ?? 1000;
        ScalingMode = (string?)m["scalingMode"] ?? "Local";
        Lifetime = Curve.Read(m["startLifetime"], 5);
        Speed = Curve.Read(m["startSpeed"], 5);
        Size = Curve.Read(m["startSize"], 1);
        if ((bool?)m["startSize3D"] == true) { SizeX = Curve.Read(m["startSizeX"], 1); SizeY = Curve.Read(m["startSizeY"], 1); }
        Rotation = Curve.Read(m["startRotation"]);
        StartColour = ColourSource.Read(m["startColor"]);
        GravityModifier = Curve.Read(m["gravityModifier"]);
        Falls = !(GravityModifier.IsFlat && GravityModifier.Constant == 0 && GravityModifier.Min == 0 && GravityModifier.Max == 0);

        var tr = d["transform"] as JObject;
        var ls = tr?["localScale"] as JArray;
        double sx = ls != null && ls.Count > 0 ? (double)ls[0] : 1, sy = ls != null && ls.Count > 1 ? (double)ls[1] : 1;
        double sz = ls != null && ls.Count > 2 ? (double)ls[2] : 1;
        ScaleX = sx; ScaleY = sy;
        var lossy = tr?["lossy"] as JArray;
        RootScale = lossy != null && lossy.Count > 0 && Math.Abs(sx) > 1e-9 ? Math.Abs((double)lossy[0] / sx) : 1;
        if (tr?["world"] is JArray wp && wp.Count > 1) WorldPosition = ((double)wp[0], (double)wp[1]);
        if (tr?["local"] is JArray lp && lp.Count > 1) LocalPosition = ((double)lp[0], (double)lp[1]);
        ScenePath = (string?)d["path"] ?? "";
        if (tr?["levelLocal"] is JObject ll)
        {
            var p = ll["position"] as JArray; var sc = ll["scale"] as JArray;
            LevelLocal = (p != null && p.Count > 1 ? (double)p[0] : 0, p != null && p.Count > 1 ? (double)p[1] : 0,
                          sc != null && sc.Count > 1 ? (double)sc[0] : 1, sc != null && sc.Count > 1 ? (double)sc[1] : 1);
        }
        else LevelLocal = (0, 0, 1, 1);
        if (d["weather"] is JObject wb && wb["position"] is JArray wpos && wpos.Count > 1)
            Weather = ((string?)wb["form"] ?? "", (string?)wb["kind"] ?? "", (double)wpos[0], (double)wpos[1]);

        // Unity's scaling modes (MainModule.scalingMode): Hierarchy scales the system by the whole hierarchy, Local by its own
        // scale alone, Shape puts the transform's scale on the emitter's shape only - "does not affect their size or movement".
        ScalesShapeOnly = string.Equals(ScalingMode, "Shape", StringComparison.OrdinalIgnoreCase);
        bool local = string.Equals(ScalingMode, "Local", StringComparison.OrdinalIgnoreCase);
        InWorldUnits = local || ScalesShapeOnly;
        ShapeKx = lossy != null && lossy.Count > 2 ? (double)lossy[0] : sx;
        ShapeKy = lossy != null && lossy.Count > 2 ? (double)lossy[1] : sy;
        ShapeKz = lossy != null && lossy.Count > 2 ? (double)lossy[2] : sz;
        OutKx = ScalesShapeOnly ? 1 : sx;
        OutKy = ScalesShapeOnly ? 1 : sy;
        StartScaleX = ScalesShapeOnly ? ShapeKx : sx;
        StartScaleY = ScalesShapeOnly ? ShapeKy : sy;
        // The system's own turn in the world (the wind's 91 degrees about the vertical): the shape and its directions turn with it.
        if ((tr?["rot"] ?? tr?["localRot"]) is JArray rot && rot.Count >= 3)
            for (int i = 0; i < 3; i++) Turn[i] = Wrap((double)rot[i]);
        Turned = Turn[0] != 0 || Turn[1] != 0 || Turn[2] != 0;
        SystemTurn = new Turns(Turn);

        var em = d["emission"] as JObject;
        Rate = em != null && (bool?)em["enabled"] != false ? Curve.Read(em["rateOverTime"]) : new Curve();
        if (em?["bursts"] is JArray bs && (bool?)em["enabled"] != false)
            foreach (var b in bs.OfType<JObject>())
                Bursts.Add(new Burst
                {
                    Time = (double?)b["time"] ?? 0,
                    Count = Curve.Read(b["count"]),
                    Cycles = Math.Max(0, (int?)b["cycleCount"] ?? 1),
                    Interval = Math.Max(0.0001, (double?)b["repeatInterval"] ?? 0.01),
                    Probability = (double?)b["probability"] ?? 1,
                });

        var sh = d["shape"] as JObject;
        ShapeOn = sh != null && (bool?)sh["enabled"] != false;
        if (sh != null)
        {
            ShapeType = (string?)sh["shapeType"] ?? "Sphere";
            ShapeRadius = (double?)sh["radius"] ?? 1;
            ShapeThickness = (double?)sh["radiusThickness"] ?? 1;
            ShapeAngle = (double?)sh["angle"] ?? 25;
            ShapeArc = (double?)sh["arc"] ?? 360;
            ShapeLength = (double?)sh["length"] ?? 5;
            ShapePos = V3(sh["position"], 0); ShapeRot = V3(sh["rotation"], 0); ShapeScale = V3(sh["scale"], 1); BoxThickness = V3(sh["boxThickness"], 0);
            AlignToDirection = (bool?)sh["alignToDirection"] ?? false;
            RandomDirection = (double?)sh["randomDirectionAmount"] ?? 0;
            SphericalDirection = (double?)sh["sphericalDirectionAmount"] ?? 0;
        }
        else ShapeType = "Sphere";
        ShapeTurn = new Turns(ShapeRot);

        var rd = d["renderer"] as JObject;
        SortingLayer = (string?)rd?["sortingLayer"] ?? "Default";
        SortingOrder = (int?)rd?["sortingOrder"] ?? 0;
        RenderStretch = string.Equals((string?)rd?["renderMode"], "Stretch", StringComparison.OrdinalIgnoreCase);
        LengthScale = (double?)rd?["lengthScale"] ?? 2;
        VelocityScale = (double?)rd?["velocityScale"] ?? 0;
        Pivot = rd?["pivot"] is JArray pv && pv.Count > 1 ? ((double)pv[0], (double)pv[1]) : (0, 0);
        var mat = rd?["material"] as JObject;
        Blend = BlendOf(mat);
        Lit = TakesTheLights((string?)mat?["shader"]);
        bool drawsNoPicture = (bool?)mat?["procedural"] == true || (bool?)mat?["flat"] == true;
        Texture = drawsNoPicture ? null : LoadTexture((string?)mat?["texture"]);
        if (Texture != null) { TextureFilter = (string?)mat?["textureFilter"]; TextureMips = (int?)mat?["textureMipmaps"] ?? 0; }
        if ((bool?)mat?["procedural"] == true) Glow = GlowOf(mat!);

        var mods = d["modules"] as JObject ?? new JObject();
        var unread = new List<string>();
        foreach (var kv in mods)
            if (kv.Value is JObject mo && (bool?)mo["enabled"] == true && !ReadModules.Contains(kv.Key)) unread.Add(kv.Key);
        if (ShapeOn && !HandledShapes.Contains(ShapeType)) unread.Add("shape:" + ShapeType);
        string? renderMode = (string?)rd?["renderMode"];
        if (rd != null && (bool?)rd["enabled"] != false && renderMode != null && !HandledRenderModes.Contains(renderMode)) unread.Add("renderMode:" + renderMode);

        if (On(mods, "velocityOverLifetime") is { } v)
        {
            VelX = Curve.Read(v["x"]); VelY = Curve.Read(v["y"]); VelZ = Curve.Read(v["z"]); VelSpeed = Curve.Read(v["speedModifier"], 1);
            VelRadial = Curve.Read(v["radial"]); VelOrbitalZ = Curve.Read(v["orbitalZ"]);
            VelocityTurns = Turned && string.Equals((string?)v["space"], "Local", StringComparison.OrdinalIgnoreCase);
        }
        VelocityIsFlat = (VelX?.IsFlat ?? true) && (VelY?.IsFlat ?? true) && (VelZ?.IsFlat ?? true) && (VelSpeed?.IsFlat ?? true) && (VelRadial?.IsFlat ?? true);
        OnlySpeedVaries = !VelocityIsFlat && !VelocityTurns && (VelX?.IsFlat ?? true) && (VelY?.IsFlat ?? true) && (VelRadial?.IsFlat ?? true)
                          && VelSpeed?.IsOneCurve == true;
        Orbiting = VelOrbitalZ != null && !(VelOrbitalZ.IsFlat && VelOrbitalZ.Constant == 0 && VelOrbitalZ.Max == 0);
        if (On(mods, "colorOverLifetime") is { } c) OverLife = ColourSource.Read(c["color"]);
        if (On(mods, "sizeOverLifetime") is { } so)
        {
            // Unity's Size over Lifetime: the start size times the curve at the particle's age (each axis's own when separate).
            SizeOverSeparate = (bool?)so["separateAxes"] ?? false;
            SizeOver = Curve.Read(so["size"], 1);
            SizeOverX = Curve.Read(so["x"], 1);
            SizeOverY = Curve.Read(so["y"], 1);
        }
        // Turning, pushing and slowing down over life (2.0.0, for the FX tab's list of the game's effects: none of the place
        // preview's own systems has them on).
        if (On(mods, "rotationOverLifetime") is { } ro) RotOver = Curve.Read(ro["z"]);
        if (On(mods, "forceOverLifetime") is { } fo)
        {
            ForceX = Curve.Read(fo["x"]); ForceY = Curve.Read(fo["y"]); ForceZ = Curve.Read(fo["z"]);
            ForceTurns = Turned && string.Equals((string?)fo["space"], "Local", StringComparison.OrdinalIgnoreCase);
        }
        if (On(mods, "limitVelocityOverLifetime") is { } li)
        {
            Limit = Curve.Read((bool?)li["separateAxes"] == true ? li["limitX"] : li["limit"], 1);
            LimitDampen = Math.Clamp((double?)li["dampen"] ?? 0, 0, 1);
        }
        Driven = ForceX != null || (Limit != null && LimitDampen > 0);
        if (Driven) VelocityIsFlat = OnlySpeedVaries = false;
        if (On(mods, "noise") is { } n)
        {
            bool sep = (bool?)n["separateAxes"] ?? false;
            var strength = Curve.Read(n["strength"], 1);
            Noise = new NoiseSettings
            {
                StrengthX = sep ? Curve.Read(n["strengthX"], 1) : strength,
                StrengthY = sep ? Curve.Read(n["strengthY"], 1) : strength,
                Scroll = Curve.Read(n["scrollSpeed"]),
                Remap = Curve.Read(n["remap"]),
                RemapOn = (bool?)n["remapEnabled"] ?? false,
                PositionAmount = Curve.Read(n["positionAmount"], 1),
                RotationAmount = Curve.Read(n["rotationAmount"]),
                SizeAmount = Curve.Read(n["sizeAmount"]),
                Damping = (bool?)n["damping"] ?? true,
                Frequency = (double?)n["frequency"] ?? 0.5,
                Octaves = Math.Clamp((int?)n["octaveCount"] ?? 1, 1, 4),
                OctaveMultiplier = (double?)n["octaveMultiplier"] ?? 0.5,
                OctaveScale = (double?)n["octaveScale"] ?? 2,
            };
        }
        TilesX = 1; TilesY = 1;
        if (On(mods, "textureSheetAnimation") is { } ts)
        {
            Sheet = new SheetSettings
            {
                TilesX = Math.Max(1, (int?)ts["numTilesX"] ?? 1),
                TilesY = Math.Max(1, (int?)ts["numTilesY"] ?? 1),
                Frame = Curve.Read(ts["frameOverTime"]),
                StartFrame = Curve.Read(ts["startFrame"]),
                Cycles = Math.Max(1, (int?)ts["cycleCount"] ?? 1),
                SingleRow = string.Equals((string?)ts["animation"], "SingleRow", StringComparison.OrdinalIgnoreCase),
                RowRandom = !string.Equals((string?)ts["rowMode"], "Custom", StringComparison.OrdinalIgnoreCase),
                RowIndex = (int?)ts["rowIndex"] ?? 0,
            };
            TilesX = Sheet.TilesX; TilesY = Sheet.TilesY;
        }
        if (On(mods, "trails") is { } tm)
        {
            var tmat = rd?["trailMaterial"] as JObject;
            var trails = new TrailSettings
            {
                Ratio = (double?)tm["ratio"] ?? 1,
                Lifetime = Curve.Read(tm["lifetime"], 1),
                MinVertexDistance = Math.Max(0, (double?)tm["minVertexDistance"] ?? 0.2),
                DieWithParticles = (bool?)tm["dieWithParticles"] ?? true,
                SizeAffectsWidth = (bool?)tm["sizeAffectsWidth"] ?? true,
                InheritParticleColor = (bool?)tm["inheritParticleColor"] ?? false,
                ColourOverLifetime = ColourSource.Read(tm["colorOverLifetime"]),
                WidthOverTrail = Curve.Read(tm["widthOverTrail"], 1),
                ColourOverTrail = ColourSource.Read(tm["colorOverTrail"]),
                TextureMode = (string?)tm["textureMode"] ?? "Stretch",
                TextureScale = tm["textureScale"] is JArray tsc && tsc.Count > 1 ? ((double)tsc[0], (double)tsc[1]) : (1, 1),
                Blend = BlendOf(tmat),
                Lit = TakesTheLights((string?)tmat?["shader"]),
                Shader = (string?)tmat?["shader"],
            };
            if (!((bool?)tmat?["procedural"] == true || (bool?)tmat?["flat"] == true)) trails.Texture = LoadTexture((string?)tmat?["texture"]);
            if (trails.Texture != null) { trails.TextureFilter = (string?)tmat?["textureFilter"]; trails.TextureMips = (int?)tmat?["textureMipmaps"] ?? 0; }
            if (tmat != null && string.Equals(trails.Shader, UbershaderName, StringComparison.Ordinal)) ReadUbershader(tmat, trails, unread);
            if (!string.Equals(trails.TextureMode, "Stretch", StringComparison.OrdinalIgnoreCase)) unread.Add("trails:textureMode:" + trails.TextureMode);
            Trails = trails;
            // As many with trails as it can have out: its rate over its longest life and its bursts', at most its cap, times the share
            // that get a trail.
            double longest = Math.Max(0.0001, Lifetime.MaxValue());
            double mostRate = 0;
            if (Rate.IsFlat) mostRate = Math.Max(0, Rate.Mean(0));
            else for (int i = 0; i <= 64; i++) mostRate = Math.Max(mostRate, Rate.Mean(i / 64.0));
            double burstOut = Bursts.Sum(b => Math.Max(0, b.Count.MaxValue()) * Math.Clamp(b.Probability, 0, 1)) * Math.Ceiling(longest / Duration);
            double withTrails = Math.Min(MaxParticles, mostRate * longest + burstOut) * Math.Clamp(trails.Ratio, 0, 1);
            TrailSteps = Math.Clamp((int)(TrailPointsAFrame / Math.Max(1, withTrails)), LeastTrailSteps, MostTrailSteps);
            TrailStep = longest / TrailSteps;
            if (string.Equals((string?)tm["mode"], "Ribbon", StringComparison.OrdinalIgnoreCase)) unread.Add("trails:Ribbon");
            if ((bool?)tm["sizeAffectsLifetime"] == true) unread.Add("trails:sizeAffectsLifetime");
        }
        UnreadModules = unread;

        // Whether the particles draw anything of themselves: some alpha somewhere, and not all of it clipped by the material.
        double mostAlpha = StartColour.MaxAlpha() * (OverLife?.MaxAlpha() ?? 1);
        double clip = AlphaClipOf(mat);
        DrawsParticles = (rd == null || (bool?)rd["enabled"] != false) && mostAlpha > 0 && !(clip > 0 && mostAlpha < clip);
    }

    private static double Wrap(double degrees)
    {
        double w = degrees % 360;
        if (w > 180) w -= 360; else if (w <= -180) w += 360;
        return Math.Abs(w) < 1e-9 ? 0 : w;
    }

    private static ParticleBlend BlendOf(JObject? mat) => ((string?)mat?["blend"] ?? "alpha").ToLowerInvariant() switch
    {
        "additive" => ParticleBlend.Additive,
        "multiply" => ParticleBlend.Multiply,
        "premultiplied" => ParticleBlend.Premultiplied,
        _ => ParticleBlend.Alpha,
    };

    /// <summary>Whether a shader takes the room's 2D lights: one of URP's 2D lit ones ("Universal Render Pipeline/2D/Sprite-Lit-Default").
    /// Every other the game's particles use is unlit for them (Mobile/Particles, Cartoon FX Remaster).</summary>
    internal static bool TakesTheLights(string? shader)
        => shader != null && shader.Contains("/2D/", StringComparison.Ordinal) && shader.Contains("Lit", StringComparison.Ordinal)
           && !shader.Contains("Unlit", StringComparison.OrdinalIgnoreCase);

    /// <summary>The alpha below which the material throws a pixel away (its alpha test, _ALPHATEST_ON at _Cutoff), 0 for none.</summary>
    private static double AlphaClipOf(JObject? mat)
    {
        if (mat == null) return 0;
        bool on = mat["keywords"] is JArray kw ? kw.Any(k => (string?)k == "_ALPHATEST_ON") : (double?)mat["properties"]?["_UseAlphaClip"] == 1;
        if (!on) return 0;
        return (double?)mat["properties"]?["_Cutoff"] ?? (double?)mat["floats"]?["_Cutoff"] ?? 0.5;
    }

    /// <summary>The procedural glow's numbers from its material (the shader's own defaults for any it lacks: Circle Min 0, Circle
    /// Max 1, Max Value 10, HDR Multiplier 2, power P0).</summary>
    private static GlowSettings GlowOf(JObject mat)
    {
        var props = mat["properties"] as JObject;
        double P(string name, double fallback) => (double?)props?[name] ?? (double?)mat["floats"]?[name] ?? fallback;
        int power;
        if (props?["_CFXR_GLOW_POW"] != null || mat["floats"]?["_CFXR_GLOW_POW"] != null)
            power = new[] { 0, 2, 4, 8 }[Math.Clamp((int)Math.Round(P("_CFXR_GLOW_POW", 0)), 0, 3)];   // KeywordEnum(P0, P2, P4, P8)
        else
        {
            var kw = (mat["keywords"] as JArray)?.Select(k => (string?)k).ToArray() ?? Array.Empty<string?>();
            power = kw.Contains("_CFXR_GLOW_POW_P8") ? 8 : kw.Contains("_CFXR_GLOW_POW_P4") ? 4 : kw.Contains("_CFXR_GLOW_POW_P2") ? 2 : 0;
        }
        return new GlowSettings
        {
            Power = power,
            CircleMin = P("_GlowMin", 0),
            CircleMax = P("_GlowMax", 1),
            MaxValue = P("_MaxValue", 10),
            HdrMultiply = P("_HdrMultiply", 2),
        };
    }

    /// <summary>The Cartoon FX Remaster shader the weather's trails are drawn with.</summary>
    internal const string UbershaderName = "Cartoon FX/Remaster/Particle Ubershader";   // English on purpose: the game's shader's name, never shown

    /// <summary>The Ubershader's variant keywords (its compiled programs' keyword space, read from the game's file) that pick what
    /// its Universal2D program does. Those read here change nothing in that pass or are read: alpha blending, the dissolve, the
    /// direct lighting, the soft particles' fade (_FADING_ON: the 2D pass has no depth to fade by), the dithered shadows (its
    /// shadow pass alone). Any other a trail material switches on is named in UnreadModules ("trailMaterial:_CFXR_EDGE_FADING").</summary>
    private static readonly string[] UbershaderVariantKeywords =
    {
        "_CFXR_DISSOLVE", "_CFXR_SECONDCOLOR_LERP", "_CFXR_FONT_COLORS", "_CFXR_EDGE_FADING", "_CFXR_LIGHTING_DIRECT", "_CFXR_LIGHTING_INDIRECT",
        "_CFXR_LIGHTING_ALL", "_CFXR_LIGHTING_WPOS_OFFSET", "_CFXR_LIGHTING_BACK", "_NORMALMAP", "_EMISSION", "_FADING_ON", "_CFXR_UV_DISTORTION",
        "_CFXR_OVERLAYTEX_1X", "_CFXR_OVERLAYTEX_2X", "_FLIPBOOK_BLENDING", "_ALPHATEST_ON", "_ALPHABLEND_ON", "_ALPHAPREMULTIPLY_ON",
        "_ALPHAMODULATE_ON", "_CFXR_ADDITIVE", "_CFXR_DITHERED_SHADOWS_ON", "_CFXR_DITHERED_SHADOWS_CUSTOMTEXTURE",
    };

    private static readonly string[] UbershaderReadKeywords = { "_CFXR_DISSOLVE", "_CFXR_LIGHTING_DIRECT", "_ALPHABLEND_ON", "_FADING_ON", "_CFXR_DITHERED_SHADOWS_ON" };

    /// <summary>
    /// What a trail drawn with the Cartoon FX Ubershader looks like beyond its picture and colour, from its material's keywords
    /// and live properties (<see cref="TrailSettings.ColourScale"/>, <see cref="TrailSettings.Dissolve"/>): its HDR multiplier,
    /// its direct lighting under the 2D renderer (half its shadow colour), its dissolve. A dissolve that reads its noise (no
    /// _UseDissolveOffsetUV: the noise picture is then the dissolve) is named unread - no trail of the game's has one.
    /// </summary>
    private static void ReadUbershader(JObject mat, TrailSettings trails, List<string> unread)
    {
        var kw = (mat["keywords"] as JArray)?.Select(k => (string?)k ?? "").ToArray() ?? Array.Empty<string>();
        foreach (var k in kw)
            if (UbershaderVariantKeywords.Contains(k) && !UbershaderReadKeywords.Contains(k)) unread.Add("trailMaterial:" + k);
        var props = mat["properties"] as JObject;
        double P(string name, double fallback) => (double?)props?[name] ?? (double?)mat["floats"]?[name] ?? fallback;
        double hdr = P("_HdrMultiply", 0);
        double scale = hdr > 0 ? hdr : 1;
        var colour = (scale, scale, scale);
        if (kw.Contains("_CFXR_LIGHTING_DIRECT"))
        {
            // lerp(_ShadowColor, _LightColor0, smoothstep(0.5 - ramp / 2, 0.5 + ramp / 2, N.L / 2 + 0.5)): with no light in the
            // 2D renderer, N.L is 0 - the middle of the ramp, a half - and _LightColor0 is 0; its four vertex lights are 0 too.
            double ramp = P("_DirectLightingRamp", 1);
            double lo = 0.5 - ramp * 0.5, hi = ramp * 0.5 + 0.5;
            double t = Math.Clamp((0.5 - lo) / (hi - lo), 0, 1);
            double share = t * t * (t * -2 + 3);
            var shadow = props?["_ShadowColor"] is JArray sc && sc.Count >= 3 ? ((double)sc[0], (double)sc[1], (double)sc[2]) : (0.0, 0.0, 0.0);
            // lerp(shadow, light, share) with light 0: shadow x (1 - share). The shadow colour is a material colour: linear in a
            // linear project once the editor reads it as the game's numbers (sRGB to linear).
            colour = (scale * Linearise(shadow.Item1) * (1 - share), scale * Linearise(shadow.Item2) * (1 - share), scale * Linearise(shadow.Item3) * (1 - share));
        }
        trails.ColourScale = colour;
        trails.HdrScale = scale;
        if (kw.Contains("_CFXR_DISSOLVE"))
        {
            if (P("_UseDissolveOffsetUV", 0) <= 0) unread.Add("trailMaterial:dissolve by its noise picture");   // English on purpose: a test's finding, never shown
            trails.Dissolve = new TrailDissolve
            {
                Smooth = P("_DissolveSmooth", 0.1),
                Double = P("_DoubleDissolve", 0) > 0,
                Invert = P("_InvertDissolveTex", 0) > 0,
            };
        }
    }

    /// <summary>The sRGB curve, from a colour's 0..1 to linear light.</summary>
    private static double Linearise(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    private static JObject? On(JObject mods, string key) => mods[key] is JObject o && (bool?)o["enabled"] == true ? o : null;

    private static double[] V3(JToken? t, double d)
        => t is JArray a && a.Count >= 3 ? new[] { (double)a[0], (double)a[1], (double)a[2] } : new[] { d, d, d };

    // The pictures, each read once: a system made again from a changed description (EffectSettingsOnSystem) draws the very
    // picture the game's one does, and the cells made from it are shared (PlacePreview.CellsOf).
    private static readonly ConcurrentDictionary<string, BitmapSource?> Textures = new();

    private static BitmapSource? LoadTexture(string? file)
    {
        if (string.IsNullOrEmpty(file)) return null;
        return Textures.GetOrAdd(file, ReadTexture);
    }

    private static BitmapSource? ReadTexture(string file)
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "VanillaAmbience", file);
            // The FX tab's list of the game's effects keeps its own pictures (Model.VanillaEffects).
            if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "VanillaEffects", file);
            if (!File.Exists(path)) return null;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.UriSource = new Uri(path);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    public static GameParticleSystem From(JObject description) => new(description);

    /// <summary>A system from a description, drawing <paramref name="picture"/> instead of the one the description names
    /// (an author's own picture on the system's material).</summary>
    internal static GameParticleSystem From(JObject description, BitmapSource? picture)
    {
        var s = new GameParticleSystem(description);
        if (picture != null)
        {
            s.Texture = picture;
            s.OwnPicture = false;
            // As the plugin loads an author's picture (EffectRuntime.Decode): Bilinear, with every smaller copy.
            s.TextureFilter = "Bilinear";
            s.TextureMips = 1 + (int)Math.Floor(Math.Log2(Math.Max(1, Math.Max(picture.PixelWidth, picture.PixelHeight))));
        }
        return s;
    }

    /// <summary>Whether it draws the game's own picture (the description's), not one an effect put on it. The game reads its
    /// own as <see cref="TextureFilter"/> says (the seagulls' BirdFlapAnim Point with no smaller copies, read from the game:
    /// S31, after 1.10.1); an author's picture the plugin loads with smaller copies, read between texels (EffectRuntime.Decode).</summary>
    internal bool OwnPicture { get; private set; } = true;

    private static readonly ConcurrentDictionary<string, GameParticleSystem> Cache = new();

    private static JObject? _all;

    private static JObject All() => _all ??= JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "VanillaAmbience", "systems.json")));

    public static GameParticleSystem Vanilla(string id) => Cache.GetOrAdd(id, key =>
    {
        var d = All()[key] as JObject ?? throw new KeyNotFoundException("No particle system '" + key + "' in VanillaAmbience/systems.json");
        var copy = (JObject)d.DeepClone();
        copy["id"] = key;
        return new GameParticleSystem(copy);
    });

    private static readonly ConcurrentDictionary<(string Form, string Kind), IReadOnlyList<GameParticleSystem>> WeatherCache = new();

    /// <summary>The game's systems of one weather in one form ("Outside" or "Inside", "Rain" or "Snow"): every system the game's
    /// data has whose weather block names both (<see cref="Weather"/>), in the order the data lists them. None for any other
    /// form or kind. The outside rain is one system; the inside rain its streaks and its drops; either snow its flakes and its
    /// wind's sweeps.</summary>
    public static IReadOnlyList<GameParticleSystem> VanillaWeather(string form, string kind) => WeatherCache.GetOrAdd((form, kind), key =>
        All().Properties()
            .Where(p => p.Value is JObject s && s["weather"] is JObject w
                        && string.Equals((string?)w["form"], key.Form, StringComparison.Ordinal)
                        && string.Equals((string?)w["kind"], key.Kind, StringComparison.Ordinal))
            .Select(p => Vanilla(p.Name))
            .ToArray());

    // ── Births ──────────────────────────────────────────────────────────

    private double[]? _cum;   // the rate's running total over one cycle, in steps of Duration / CumSteps
    private const int CumSteps = 512;

    /// <summary>What a system remembers of its replay (see GameParticles.At): the particles it has let in that are still alive,
    /// and those that have died whose trails are still out.</summary>
    internal sealed class Cursor
    {
        public double Tau = double.NegativeInfinity;
        public PriorityQueue<(GameParticles.Birth B, double Life), double> Live = new();
        public PriorityQueue<(GameParticles.Birth B, double Life), double> Gone = new();
        public void Reset() { Tau = double.NegativeInfinity; Live.Clear(); Gone.Clear(); }
    }

    private readonly Dictionary<uint, Cursor> _cursors = new();

    internal Cursor CursorFor(uint seed)
    {
        lock (_cursors)
        {
            if (!_cursors.TryGetValue(seed, out var c)) _cursors[seed] = c = new Cursor();
            return c;
        }
    }

    private bool? _capCanBind;

    /// <summary>Whether the cap can ever refuse a particle: the most the rate and the bursts can have alive at once, against maxParticles.
    /// A system that cannot reach it (the seagulls) needs no replay.</summary>
    internal bool CapCanBind => _capCanBind ??= ComputeCapCanBind();

    private bool ComputeCapCanBind()
    {
        double life = Math.Max(0.0001, Lifetime.MaxValue());
        double maxRate = 0;
        if (Rate.IsFlat) maxRate = Math.Max(0, Rate.Mean(0));
        else for (int i = 0; i <= 64; i++) maxRate = Math.Max(maxRate, Rate.Mean(i / 64.0));
        double rateOut = maxRate > 0 ? maxRate * life + 2 : 0;
        double burstOut = 0;
        foreach (var b in Bursts)
        {
            double events = b.Cycles <= 0 ? Math.Max(1, Math.Floor((Duration - b.Time) / b.Interval) + 1) : Math.Min(b.Cycles, Math.Max(1, Math.Floor((Duration - b.Time) / b.Interval) + 1));
            burstOut += Math.Max(0, b.Count.MaxValue()) * events * (Math.Ceiling(life / Duration) + 1);
        }
        return rateOut + burstOut > MaxParticles;
    }

    /// <summary>Whether a particle's trail outlives it (trails that do not die with their particle).</summary>
    internal bool TrailsLinger => Trails != null && !Trails.DieWithParticles;

    /// <summary>The longest a trail's point lives, for particles of at most <paramref name="maxLife"/> (its lifetime is a multiple of
    /// the particle's).</summary>
    internal double LongestTrail(double maxLife) => Trails == null ? 0 : Math.Max(0, Trails.Lifetime.MaxValue()) * maxLife;

    internal bool RateIsFlat => Rate.IsFlat;

    /// <summary>The flat rate (per second), when it does not change over a cycle.</summary>
    internal double FlatRate => Rate.Mean(0);

    private double[] Cum()
    {
        if (_cum != null) return _cum;
        var c = new double[CumSteps + 1];
        double h = Duration / CumSteps;
        for (int i = 1; i <= CumSteps; i++)
        {
            double a = Math.Max(0, Rate.Mean((i - 1) * h / Duration)), b = Math.Max(0, Rate.Mean(i * h / Duration));
            c[i] = c[i - 1] + (a + b) * 0.5 * h;
        }
        return _cum = c;
    }

    /// <summary>Particles born over one whole cycle.</summary>
    internal double PerCycle => RateIsFlat ? Math.Max(0, FlatRate) * Duration : Cum()[CumSteps];

    /// <summary>The running total of births by <paramref name="local"/> seconds into a cycle.</summary>
    internal double CumulativeIn(double local)
    {
        if (RateIsFlat) return Math.Max(0, FlatRate) * local;
        var c = Cum();
        double pos = Math.Clamp(local / Duration, 0, 1) * CumSteps;
        int i = Math.Min(CumSteps - 1, (int)pos);
        return c[i] + (c[i + 1] - c[i]) * (pos - i);
    }

    /// <summary>The seconds into a cycle at which the running total reaches <paramref name="target"/>.</summary>
    internal double TimeOfCumulative(double target)
    {
        if (RateIsFlat) return FlatRate > 0 ? target / FlatRate : 0;
        var c = Cum();
        int lo = 0, hi = CumSteps;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (c[mid] <= target) lo = mid; else hi = mid; }
        double span = c[hi] - c[lo];
        double f = span > 0 ? (target - c[lo]) / span : 0;
        return (lo + f) * Duration / CumSteps;
    }
}

/// <summary>
/// Where a list's particles keep their trails' points: one buffer per list given to <see cref="GameParticles.At"/>, reused each
/// call (so a frame of trails makes nothing new once warm). A trail is a view of part of it (<see cref="TrailPoints"/>), valid
/// until the next call into the same list - as the list's own contents are.
/// </summary>
internal sealed class TrailStore
{
    private static readonly ConditionalWeakTable<List<GameParticle>, TrailStore> Stores = new();

    internal static TrailStore For(List<GameParticle> list) => Stores.GetValue(list, static _ => new TrailStore());

    internal Point[] Points = new Point[256];
    private int _used;
    private readonly List<TrailPoints> _views = new();
    private int _viewsUsed;

    internal void Reset() { _used = 0; _viewsUsed = 0; }

    internal int Mark => _used;

    internal void Add(double x, double y)
    {
        if (_used == Points.Length) Array.Resize(ref Points, Points.Length * 2);
        Points[_used++] = new Point(x, y);
    }

    /// <summary>The points added since <paramref name="start"/>, as a trail.</summary>
    internal TrailPoints Take(int start)
    {
        if (_viewsUsed == _views.Count) _views.Add(new TrailPoints(this));
        var v = _views[_viewsUsed++];
        v.Set(start, _used - start);
        return v;
    }
}

/// <summary>One particle's trail: a run of its list's <see cref="TrailStore"/>. Equal to another trail with the same points.</summary>
internal sealed class TrailPoints : IReadOnlyList<Point>
{
    private readonly TrailStore _store;
    private int _start, _count;

    internal TrailPoints(TrailStore store) => _store = store;

    internal void Set(int start, int count) { _start = start; _count = count; }

    public Point this[int index] => (uint)index < (uint)_count ? _store.Points[_start + index] : throw new ArgumentOutOfRangeException(nameof(index));

    public int Count => _count;

    public IEnumerator<Point> GetEnumerator()
    {
        for (int i = 0; i < _count; i++) yield return _store.Points[_start + i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override bool Equals(object? obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj is not IReadOnlyList<Point> other || other.Count != _count) return false;
        for (int i = 0; i < _count; i++) if (!_store.Points[_start + i].Equals(other[i])) return false;
        return true;
    }

    public override int GetHashCode()
    {
        var h = new HashCode();
        for (int i = 0; i < _count; i++) h.Add(_store.Points[_start + i]);
        return h.ToHashCode();
    }
}

/// <summary>
/// Plays a <see cref="GameParticleSystem"/>: the particles out at a moment, worked out from the time alone (nothing is
/// kept between calls, as WetDrops does). Particle k of the rate is born when the running total of the rate reaches k
/// (k / rate for a flat rate), bursts add particles at their times, and the start delay, prewarm, simulation speed and
/// the cap on live particles are applied in birth order. Each particle's randoms are <c>Unit(seed, k, channel)</c>,
/// drawn once for it; its state is a closed form of its age.
/// <para/>
/// A frame makes almost nothing new once warm (the births, the sort and each particle's numbers are worked out in buffers
/// kept per thread, with no closures and no delegates; a system's trails in a buffer kept with the list): the outside rain's
/// thousand drops a frame are measured at under a kilobyte (GameParticlesTests.AFrameOfRainAllocatesLittle).
/// </summary>
internal static class GameParticles
{
    // Draw channels: one per thing a particle draws once at birth.
    private const int ChLife = 1, ChSpeed = 2, ChSize = 3, ChRot = 4, ChColour = 5, ChPlace = 6, ChPlace2 = 7, ChGrav = 8, ChDir = 9,
        ChFrame = 10, ChVelX = 11, ChVelY = 12, ChVelSpeed = 13, ChRow = 14, ChSizeX = 15, ChSizeY = 16, ChOver = 17, ChRotOver = 18,
        ChNoise = 19, ChSizeOver = 20, ChSizeOverY = 21, ChProb = 22, ChRotNoise = 23, ChTrail = 24, ChTrailLife = 25, ChTrailColour = 26,
        ChVelZ = 27, ChForce = 28, ChForceY = 29;

    /// <summary>The most steps a trail's path has (GameParticleSystem.TrailSteps).</summary>
    private const int MostTrailSteps = GameParticleSystem.MostTrailSteps;

    /// <summary>A draw 0..1 of its own for <paramref name="seed"/>, <paramref name="k"/> and <paramref name="channel"/> (the same mix as
    /// PlacePreview.Float's Unit, with the channel folded in).</summary>
    internal static double Unit(uint seed, int k, int channel)
    {
        ulong z = ((ulong)seed << 32) ^ (uint)k ^ 0x9E3779B97F4A7C15UL;
        z ^= (ulong)(uint)channel * 0xD6E8FEB86659FD93UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 11) * (1.0 / (1UL << 53));
    }

    internal readonly record struct Birth(double Time, int Key, double CycleX);

    /// <summary>What one call works in, kept per thread: nothing of it is a particle's state between calls.</summary>
    private sealed class Scratch
    {
        public readonly List<Birth> Births = new(1024);
        public readonly List<(Birth B, double Life, bool Alive)> Out = new(256);
        public readonly double[] PathX = new double[MostTrailSteps + 2], PathY = new double[MostTrailSteps + 2];
        public readonly int[] Laid = new int[MostTrailSteps + 2];
    }

    [ThreadStatic] private static Scratch? _scratch;

    private static readonly Comparison<Birth> BirthOrder = ByBirth;
    private static readonly Comparison<(Birth B, double Life, bool Alive)> OutOrder = (a, b) => ByBirth(a.B, b.B);

    /// <summary>Particles out at <paramref name="t"/> seconds, about the system's origin (see <see cref="GameParticle"/> for the units:
    /// the world's for a Local or Shape system, its parent's for a Hierarchy one), into <paramref name="into"/> (cleared first; a
    /// trail's points live with the list until the next call into it). The same t and seed always give the same particles.
    /// Returns how many.
    /// <para/>The system's own scale (<see cref="GameParticleSystem.LevelLocal"/>'s ScaleX and ScaleY) is already in X, Y,
    /// Width and Height; the one who draws applies the level root's frame and LevelLocal's X and Y, never its scale again.</summary>
    public static int At(GameParticleSystem s, double t, uint seed, List<GameParticle> into)
    {
        into.Clear();
        TrailStore? trails = null;
        if (s.Trails != null) { trails = TrailStore.For(into); trails.Reset(); }
        double now = t * s.SimSpeed;
        if (s.Prewarm && s.Loop)
        {
            // As though it had completed a full cycle (Unity): exactly one duration. Unity greys out Start Delay
            // under Prewarm, so the delay is ignored then.
            now += s.Duration;
        }
        double tau = now - (s.Prewarm && s.Loop ? 0 : s.Delay);
        if (tau < 0) return 0;
        double maxLife = Math.Max(0.0001, s.Lifetime.MaxValue());
        // A particle that has died is still out while its trail is (trails that do not die with it).
        double linger = s.TrailsLinger ? s.LongestTrail(maxLife) : 0;

        var scratch = _scratch ??= new Scratch();
        var births = scratch.Births;
        births.Clear();
        if (!s.CapCanBind)
        {
            // Nothing is ever refused: the particles out are the births of the last lifetime (and of the trails' time before it).
            double from = linger > 0 ? tau - maxLife - linger : tau - maxLife;
            CollectRate(s, from, tau, births);
            CollectBursts(s, from, tau, seed, births);
            births.Sort(BirthOrder);
            foreach (var b in births)
            {
                double life = Math.Max(0.0001, s.Lifetime.Eval(b.CycleX, Unit(seed, b.Key, ChLife)));
                double age = tau - b.Time;
                if (age >= 0 && age < life) into.Add(Particle(s, seed, b, age, life, tau, trails));
                else if (linger > 0 && age >= life && age < life + TrailLife(s, seed, b, life)) into.Add(Gone(s, seed, b, age, life, tau, trails));
            }
            return into.Count;
        }

        // The cap is decided at birth, as Unity does: a system that is full refuses the particle for good, so a
        // refused one never appears mid-life. Whether a birth is refused depends on everything out before it, back to
        // the system's own start, so the births are replayed from there - once: the cursor of (system, seed) keeps the
        // live particles and moves forward as t does, and starts again from the start when asked for an earlier moment.
        // It is a cache of a deterministic function of (description, seed, t): the same t gives the same particles.
        var cursor = s.CursorFor(seed);
        lock (cursor)
        {
            if (tau < cursor.Tau) cursor.Reset();
            CollectRate(s, cursor.Tau, tau, births);
            CollectBursts(s, cursor.Tau, tau, seed, births);
            births.Sort(BirthOrder);
            foreach (var b in births)
            {
                double life = Math.Max(0.0001, s.Lifetime.Eval(b.CycleX, Unit(seed, b.Key, ChLife)));
                while (cursor.Live.TryPeek(out var dead, out double dt) && dt <= b.Time + 1e-9)
                {
                    cursor.Live.Dequeue();
                    // Its trail stays a while after it: kept apart (it no longer counts against the cap).
                    if (linger > 0) cursor.Gone.Enqueue(dead, dead.B.Time + dead.Life + TrailLife(s, seed, dead.B, dead.Life));
                }
                if (cursor.Live.Count >= s.MaxParticles) continue;
                cursor.Live.Enqueue((b, life), b.Time + life);
            }
            cursor.Tau = tau;
            var outs = scratch.Out;
            outs.Clear();
            foreach (var (item, _) in cursor.Live.UnorderedItems)
            {
                if (tau - item.B.Time < item.Life) outs.Add((item.B, item.Life, true));
                else if (linger > 0 && tau - item.B.Time < item.Life + TrailLife(s, seed, item.B, item.Life)) outs.Add((item.B, item.Life, false));
            }
            if (linger > 0)
            {
                while (cursor.Gone.TryPeek(out _, out double end) && end <= tau) cursor.Gone.Dequeue();
                foreach (var (item, _) in cursor.Gone.UnorderedItems) outs.Add((item.B, item.Life, false));
            }
            outs.Sort(OutOrder);
            foreach (var (b, life, alive) in outs)
                into.Add(alive ? Particle(s, seed, b, tau - b.Time, life, tau, trails) : Gone(s, seed, b, tau - b.Time, life, tau, trails));
        }
        return into.Count;
    }

    private static int ByBirth(Birth a, Birth b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : a.Key.CompareTo(b.Key);

    /// <summary>How long a particle's trail points live: the trails' lifetime times its own (Unity's Trails, "a multiplier of the
    /// particle lifetime"), drawn once for it.</summary>
    private static double TrailLife(GameParticleSystem s, uint seed, Birth b, double life)
        => Math.Max(0, s.Trails!.Lifetime.Eval(b.CycleX, Unit(seed, b.Key, ChTrailLife))) * life;

    /// <summary>The rate's births with <paramref name="from"/> &lt; time &lt;= <paramref name="tau"/> (from may be -infinity).</summary>
    private static void CollectRate(GameParticleSystem s, double from, double tau, List<Birth> into)
    {
        double per = s.PerCycle;
        if (per <= 0) return;
        double total = Cumulative(s, tau, per);
        double before = from > 0 ? Cumulative(s, from, per) : 0;
        int hi = (int)Math.Floor(total + 1e-9), lo = Math.Max(0, (int)Math.Floor(before) - 1);
        for (int k = lo; k <= hi; k++)
        {
            if (!s.Loop && k > per + 1e-9) break;
            double bt = BirthOf(s, k, per);
            if (bt > tau || bt <= from) continue;
            into.Add(new Birth(bt, k, Math.Clamp((bt % s.Duration) / s.Duration, 0, 1)));
        }
    }

    private static double Cumulative(GameParticleSystem s, double tau, double per)
    {
        if (!s.Loop) return s.CumulativeIn(Math.Min(tau, s.Duration));
        if (s.RateIsFlat) return s.CumulativeIn(tau);
        double c = Math.Floor(tau / s.Duration);
        return c * per + s.CumulativeIn(tau - c * s.Duration);
    }

    private static double BirthOf(GameParticleSystem s, int k, double per)
    {
        if (s.RateIsFlat) return s.TimeOfCumulative(k);
        double c = s.Loop ? Math.Floor(k / per) : 0;
        return c * s.Duration + s.TimeOfCumulative(k - c * per);
    }

    private static void CollectBursts(GameParticleSystem s, double from, double tau, uint seed, List<Birth> into)
    {
        if (s.Bursts.Count == 0) return;
        long firstCycle = s.Loop && from > 0 ? (long)Math.Max(0, Math.Floor(from / s.Duration) - 1) : 0;
        long lastCycle = s.Loop ? (long)Math.Floor(tau / s.Duration) : 0;
        for (long c = firstCycle; c <= lastCycle; c++)
            for (int bi = 0; bi < s.Bursts.Count; bi++)
            {
                var b = s.Bursts[bi];
                // A burst repeats every Interval inside its cycle: Cycles times, or for ever when Cycles is 0.
                long jLast = b.Cycles <= 0 ? long.MaxValue : b.Cycles - 1;
                jLast = Math.Min(jLast, (long)Math.Floor((s.Duration - b.Time) / b.Interval - 1e-9));
                long jFirst = from > 0 ? Math.Max(0, (long)Math.Ceiling((from - c * s.Duration - b.Time) / b.Interval)) : 0;
                for (long j = jFirst; j <= jLast; j++)
                {
                    double bt = c * s.Duration + b.Time + j * b.Interval;
                    if (bt > tau) break;
                    if (bt <= from) continue;
                    int eventKey = EventKey(c, bi, j);
                    if (Unit(seed, eventKey, ChProb) >= b.Probability) continue;
                    int n = (int)Math.Round(b.Count.Eval(Math.Clamp(b.Time / s.Duration, 0, 1), Unit(seed, eventKey, ChProb + 100)));
                    for (int i = 0; i < n; i++)
                        into.Add(new Birth(bt, unchecked(eventKey + i), Math.Clamp(b.Time / s.Duration, 0, 1)));
                }
            }
    }

    /// <summary>A key for one burst event: every field in its own bits, mixed, and kept negative so it can never be a rate
    /// particle's index. A burst's particles take this key plus their number (below 4096, so it never wraps into the rate's range).</summary>
    private static int EventKey(long cycle, int burst, long repeat)
    {
        ulong z = ((ulong)cycle << 40) ^ ((ulong)(uint)burst << 32) ^ (ulong)repeat ^ 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return unchecked((int)(((uint)z | 0x80000000u) & 0xFFFFF000u));
    }

    // ── One particle ────────────────────────────────────────────────────

    /// <summary>What a particle drew at its birth, and where it set out from: everything its motion is a closed form of.</summary>
    private struct Start
    {
        public uint Seed;
        public int K;
        public double Life, CycleX, Tau, BirthTime;
        public double Px, Py, Pz, Dx, Dy, Dz, DirLen, Speed0;
        public double Rvx, Rvy, Rvz, Rsm, Rad;
        public double Rg;
    }

    private static Start Begin(GameParticleSystem s, uint seed, Birth b, double life, double tau)
    {
        int k = b.Key;
        var st = new Start { Seed = seed, K = k, Life = life, CycleX = b.CycleX, Tau = tau, BirthTime = b.Time };
        // Where it starts and which way it points, from the shape.
        var (px, py, pz, dx, dy, dz) = Shape(s, seed, k);
        double speed0 = s.Speed.Eval(b.CycleX, Unit(seed, k, ChSpeed));
        double dirLen = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (dirLen > 1e-12) { dx /= dirLen; dy /= dirLen; dz /= dirLen; }
        // The system's own turn in the world: where it starts and the way it goes turn with it (the wind's 91 degrees send its
        // box's depth across the screen).
        if (s.Turned)
        {
            (px, py, pz) = TurnBy(s.SystemTurn, px, py, pz);
            (dx, dy, dz) = TurnBy(s.SystemTurn, dx, dy, dz);
        }
        st.Px = px; st.Py = py; st.Pz = pz; st.Dx = dx; st.Dy = dy; st.Dz = dz; st.DirLen = dirLen; st.Speed0 = speed0;
        st.Rvx = s.VelX?.IsRandom == true ? Unit(seed, k, ChVelX) : 0.5;
        st.Rvy = s.VelY?.IsRandom == true ? Unit(seed, k, ChVelY) : 0.5;
        st.Rvz = s.VelZ?.IsRandom == true ? Unit(seed, k, ChVelZ) : 0.5;
        st.Rsm = Unit(seed, k, ChVelSpeed);
        double len = px * px + py * py;
        st.Rad = len > 1e-12 ? 1 / Math.Sqrt(len) : 0;
        st.Rg = Unit(seed, k, ChGrav);
        return st;
    }

    /// <summary>Its velocity at age <paramref name="a"/> from its start and the velocity over lifetime (the speed modifier on
    /// both) - not gravity, not noise.</summary>
    private static void Velocity(GameParticleSystem s, in Start st, double a, out double vx, out double vy)
    {
        double x = a / st.Life;
        Unmodified(s, st, x, out double v, out double w);
        double sm = s.VelSpeed?.Eval(x, st.Rsm) ?? 1;
        vx = v * sm;
        vy = w * sm;
    }

    /// <summary>Its velocity at normalised age <paramref name="x"/> before the speed modifier.</summary>
    private static void Unmodified(GameParticleSystem s, in Start st, double x, out double v, out double w)
    {
        OverLife(s, st, x, out v, out w);
        if (s.Driven)
        {
            Drive(s, st, x * st.Life, false, out double dx, out double dy, out _, out _);
            v += dx; w += dy;
            return;
        }
        v += st.Dx * st.Speed0;
        w += st.Dy * st.Speed0;
    }

    /// <summary>The speed it set out with, as what pushes it and what slows it leave it at <paramref name="age"/>; and, when asked,
    /// how far that and its velocity over lifetime have taken it: sixty steps a second, at most 240.</summary>
    private static void Drive(GameParticleSystem s, in Start st, double age, bool travel, out double vx, out double vy, out double ix, out double iy)
    {
        vx = st.Dx * st.Speed0; vy = st.Dy * st.Speed0;
        double vz = st.Dz * st.Speed0;
        ix = iy = 0;
        if (age <= 0) return;
        int n = Math.Clamp((int)Math.Ceiling(age * 60), 1, 240);
        double h = age / n, keep = s.Limit != null ? Math.Pow(1 - s.LimitDampen, h * 30) : 1;
        double rx = s.ForceX != null ? Unit(st.Seed, st.K, ChForce) : 0, ry = s.ForceX != null ? Unit(st.Seed, st.K, ChForceY) : 0;
        for (int i = 0; i < n; i++)
        {
            double u = (i + 0.5) * h / st.Life;
            if (s.ForceX != null)
            {
                double fx = s.ForceX.Eval(u, rx), fy = s.ForceY!.Eval(u, ry), fz = s.ForceZ!.Eval(u, 0.5);
                if (s.ForceTurns) (fx, fy, fz) = TurnBy(s.SystemTurn, fx, fy, fz);
                vx += fx * h; vy += fy * h; vz += fz * h;
            }
            if (s.Limit != null)
            {
                double speed = Math.Sqrt(vx * vx + vy * vy + vz * vz), limit = Math.Max(0, s.Limit.Eval(u, 0.5));
                if (speed > limit && speed > 1e-12)
                {
                    double k = (limit + (speed - limit) * keep) / speed;
                    vx *= k; vy *= k; vz *= k;
                }
            }
            if (!travel) continue;
            OverLife(s, st, u, out double ox, out double oy);
            double sm = s.VelSpeed?.Eval(u, st.Rsm) ?? 1;
            ix += (vx + ox) * sm * h; iy += (vy + oy) * sm * h;
        }
    }

    /// <summary>The velocity over lifetime alone, at normalised age <paramref name="x"/>.</summary>
    private static void OverLife(GameParticleSystem s, in Start st, double x, out double v, out double w)
    {
        double radial = s.VelRadial?.Eval(x, 0.5) ?? 0;
        double ox = s.VelX?.Eval(x, st.Rvx) ?? 0, oy = s.VelY?.Eval(x, st.Rvy) ?? 0;
        if (s.VelocityTurns)
        {
            // Given in the system's own axes: turned with it.
            double oz = s.VelZ?.Eval(x, st.Rvz) ?? 0;
            (ox, oy, _) = TurnBy(s.SystemTurn, ox, oy, oz);
        }
        v = ox + radial * st.Px * st.Rad;
        w = oy + radial * st.Py * st.Rad;
    }

    /// <summary>How far its velocity (<see cref="Velocity"/>) has taken it by <paramref name="age"/>: composite Simpson's rule in 24
    /// steps (exact for what is constant or a cubic piece, close for a curve's turns), both axes in one pass.</summary>
    private static void Travelled(GameParticleSystem s, in Start st, double age, out double ix, out double iy)
    {
        const int steps = 24;
        ix = iy = 0;
        if (age <= 0) return;
        if (s.Driven) { Drive(s, st, age, true, out _, out _, out ix, out iy); return; }
        double h = (age - 0) / steps;
        if (s.VelocityIsFlat)
        {
            // The same at every age: one read, the very sum Simpson's rule makes of it.
            Velocity(s, st, 0, out double cx, out double cy);
            double fx = cx + cx, fy = cy + cy;
            for (int i = 1; i < steps; i++) { fx += cx * (i % 2 == 1 ? 4 : 2); fy += cy * (i % 2 == 1 ? 4 : 2); }
            ix = fx * h / 3; iy = fy * h / 3;
            return;
        }
        if (s.OnlySpeedVaries)
        {
            // Only the speed modifier changes with age: the rest of the velocity times its integral, from the curve's table.
            Unmodified(s, st, 0, out double v, out double w);
            double modified = st.Life * s.VelSpeed!.IntegralTo(age / st.Life);
            ix = v * modified; iy = w * modified;
            return;
        }
        Velocity(s, st, 0, out double ax, out double ay);
        Velocity(s, st, age, out double bx, out double by);
        double sx = ax + bx, sy = ay + by;
        for (int i = 1; i < steps; i++)
        {
            Velocity(s, st, 0 + i * h, out double vx, out double vy);
            sx += vx * (i % 2 == 1 ? 4 : 2);
            sy += vy * (i % 2 == 1 ? 4 : 2);
        }
        ix = sx * h / 3; iy = sy * h / 3;
    }

    /// <summary>How far gravity has pulled it by <paramref name="age"/> (world acceleration times the modifier, which may follow a
    /// curve of its life).</summary>
    private static double Fallen(GameParticleSystem s, in Start st, double age, double gm)
    {
        if (s.GravityModifier.IsFlat) return 0.5 * s.GravityY * gm * age * age;
        const int steps = 24;
        if (age <= 0) return 0;
        double h = (age - 0) / steps;
        double sum = Pull(s, st.Life, st.Rg, age, 0) + Pull(s, st.Life, st.Rg, age, age);
        for (int i = 1; i < steps; i++) sum += Pull(s, st.Life, st.Rg, age, 0 + i * h) * (i % 2 == 1 ? 4 : 2);
        return sum * h / 3;
    }

    /// <summary>What gravity at age <paramref name="a"/> adds to where it is at <paramref name="age"/>.</summary>
    private static double Pull(GameParticleSystem s, double life, double rg, double age, double a)
        => (age - a) * s.GravityY * s.GravityModifier.Eval(a / life, rg);

    /// <summary>Its speed downwards from gravity at <paramref name="age"/>.</summary>
    private static double FallSpeed(GameParticleSystem s, in Start st, double age, double gm)
    {
        if (s.GravityModifier.IsFlat) return s.GravityY * gm * age;
        const int steps = 24;
        if (age <= 0) return 0;
        double h = age / steps;
        double sum = s.GravityY * (s.GravityModifier.Eval(0, st.Rg) + s.GravityModifier.Eval(age / st.Life, st.Rg));
        for (int i = 1; i < steps; i++) sum += s.GravityY * s.GravityModifier.Eval(i * h / st.Life, st.Rg) * (i % 2 == 1 ? 4 : 2);
        return sum * h / 3;
    }

    /// <summary>Where the noise is read at age <paramref name="a"/>: along its path from where it set out at its start speed, bent by
    /// gravity when it falls (a falling drop goes through the field; the velocity over lifetime is not followed).</summary>
    private static (double X, double Y) NoisePath(GameParticleSystem s, in Start st, double a, double gm)
    {
        double x = st.Px + st.Dx * st.Speed0 * a, y = st.Py + st.Dy * st.Speed0 * a;
        if (s.Falls) y += 0.5 * s.GravityY * gm * a * a;
        return (x, y);
    }

    /// <summary>The noise's push on one axis at age <paramref name="a"/>, before its strength.</summary>
    private static double NoiseFlow(GameParticleSystem s, in Start st, double a, int axis, double scroll, double gm)
    {
        var (x, y) = NoisePath(s, st, a, gm);
        return NoiseAt(s.Noise!, x, y, scroll * (st.BirthTime + a), axis, st.Seed, st.K);
    }

    /// <summary>How far the noise has pushed it on one axis by <paramref name="age"/> (Simpson's rule in 12 steps), before its strength.</summary>
    private static double Pushed(GameParticleSystem s, in Start st, double age, int axis, double scroll, double gm)
    {
        const int steps = 12;
        if (age <= 0) return 0;
        double h = (age - 0) / steps, sum = NoiseFlow(s, st, 0, axis, scroll, gm) + NoiseFlow(s, st, age, axis, scroll, gm);
        for (int i = 1; i < steps; i++) sum += NoiseFlow(s, st, 0 + i * h, axis, scroll, gm) * (i % 2 == 1 ? 4 : 2);
        return sum * h / 3;
    }

    /// <summary>The noise's strength on each axis now (its damping, its position amount and the particle's draw in).</summary>
    private static (double X, double Y, double Scroll) NoiseStrength(GameParticleSystem s, in Start st, double u)
    {
        var nz = s.Noise!;
        double freq = Math.Max(1e-4, nz.Frequency);
        double damp = nz.Damping ? 1 / freq : 1;
        double amount = nz.PositionAmount.Eval(u, 0.5);
        double scroll = nz.Scroll.Eval(u, 0.5);
        double r = Unit(st.Seed, st.K, ChNoise);
        return (nz.StrengthX.Eval(u, r) * damp * amount, nz.StrengthY.Eval(u, r) * damp * amount, scroll);
    }

    private static double Orbit(GameParticleSystem s, in Start st, double age)
    {
        const int steps = 24;
        if (age <= 0) return 0;
        double h = (age - 0) / steps;
        double sum = s.VelOrbitalZ!.Eval(0 / st.Life, 0.5) + s.VelOrbitalZ.Eval(age / st.Life, 0.5);
        for (int i = 1; i < steps; i++) sum += s.VelOrbitalZ.Eval((0 + i * h) / st.Life, 0.5) * (i % 2 == 1 ? 4 : 2);
        return sum * h / 3;
    }

    private static GameParticle Particle(GameParticleSystem s, uint seed, Birth b, double age, double life, double tau, TrailStore? trails)
    {
        var st = Begin(s, seed, b, life, tau);
        return Make(s, ref st, age, life, alive: true, trails);
    }

    /// <summary>A particle that has died, out only for its trail: as it was when it died, with nothing of itself to draw.</summary>
    private static GameParticle Gone(GameParticleSystem s, uint seed, Birth b, double age, double life, double tau, TrailStore? trails)
    {
        var st = Begin(s, seed, b, life, tau);
        return Make(s, ref st, age, life, alive: false, trails);
    }

    private static GameParticle Make(GameParticleSystem s, ref Start st, double age, double life, bool alive, TrailStore? trails)
    {
        int k = st.K;
        uint seed = st.Seed;
        double tau = st.Tau;
        // Its birth as the noise's scroll reads it: now less its age (not always the very double of the birth's time).
        st.BirthTime = tau - age;
        // The moment it is drawn at: now, or - for one out only for its trail - when it died.
        double at = alive ? age : life;
        double u = Math.Clamp(at / life, 0, 1);
        double px = st.Px, py = st.Py, dx = st.Dx, dy = st.Dy, dz = st.Dz, dirLen = st.DirLen;

        // Gravity: world acceleration x the modifier; the modifier may follow a curve of the particle's life.
        double gm = s.GravityModifier.Eval(u, st.Rg);

        // Where it is: its start, its velocity's travel, gravity, the noise's push (a system with trails: along the trail's own
        // path, worked out once for both); orbiting about the origin.
        double mx, my;
        int trailStart = -1;
        bool hasTrail = s.Trails != null && Unit(seed, k, ChTrail) < s.Trails.Ratio;
        double sxs = 0, sys = 0, scroll = 0;
        if (s.Noise != null) (sxs, sys, scroll) = NoiseStrength(s, st, u);
        if (s.Trails != null)
        {
            // Its tail: where it was the trail's time ago (its birth, for one younger than that).
            double tail = 0;
            if (hasTrail && trails != null) tail = Math.Clamp(age - TrailLife(s, seed, new Birth(st.BirthTime, k, st.CycleX), life), 0, at);
            int points = Path(s, st, at, tail, gm, sxs, sys, scroll, out double tailX, out double tailY, out int grid);
            var scratch = _scratch!;
            mx = scratch.PathX[points - 1]; my = scratch.PathY[points - 1];
            if (hasTrail && trails != null) trailStart = Trail(s, trails, points, grid, tail, tailX, tailY, scratch);
        }
        else
        {
            Travelled(s, st, at, out double ix, out double iy);
            mx = px + ix; my = py + iy;
            my += Fallen(s, st, at, gm);
            if (s.Orbiting)
            {
                double th = Orbit(s, st, at);
                double cs = Math.Cos(th), sn = Math.Sin(th);
                (mx, my) = (mx * cs - my * sn, mx * sn + my * cs);
            }
            if (s.Noise != null)
            {
                // Noise: a flow that pushes it as it goes (nothing at birth).
                mx += Pushed(s, st, at, 0, scroll, gm) * sxs;
                my += Pushed(s, st, at, 1, scroll, gm) * sys;
            }
        }

        // Unity measures a billboard's rotation (start rotation and rotation over lifetime) clockwise as the camera sees it;
        // GameParticle.Rotation is counter-clockwise in the Y-up space of X/Y, so it is the negative. (Unity's own sense is
        // from its shader and is checked against the game by the task that draws; the alignment below is already ours.)
        double rot = -s.Rotation.Eval(st.CycleX, Unit(seed, k, ChRot));
        double sizeNoise = 1;
        // Its turn in its own plane, before any alignment (an aligned card is rolled by it within the card's plane).
        double roll = rot;
        if (s.AlignToDirection && (dx != 0 || dy != 0)) rot += Math.Atan2(-dx, dy);
        if (s.RotOver != null)
        {
            double over = RotationOverLife(s, st, at, Unit(seed, k, ChRotOver));
            rot -= over;
            roll -= over;
        }

        // Noise also wobbles it.
        if (s.Noise != null)
        {
            var nz = s.Noise;
            double rotAmt = nz.RotationAmount.Eval(u, 0.5), sizeAmt = nz.SizeAmount.Eval(u, 0.5);
            if (rotAmt != 0 || sizeAmt != 0)
            {
                double w = NoiseAt(nz, px, py, scroll * tau, 2, seed, k);
                rot += rotAmt * w * Math.PI / 180;
                roll += rotAmt * w * Math.PI / 180;
                sizeNoise = Math.Max(0, 1 + sizeAmt * w);
            }
        }

        // Size
        double size = s.Size.Eval(st.CycleX, Unit(seed, k, ChSize));
        double sw = size, sh = size;
        if (s.SizeX != null && s.SizeY != null) { sw = s.SizeX.Eval(st.CycleX, Unit(seed, k, ChSizeX)); sh = s.SizeY.Eval(st.CycleX, Unit(seed, k, ChSizeY)); }
        if (s.SizeOver != null)
        {
            if (s.SizeOverSeparate) { sw *= s.SizeOverX!.Eval(u, Unit(seed, k, ChSizeOver)); sh *= s.SizeOverY!.Eval(u, Unit(seed, k, ChSizeOverY)); }
            else { double f = s.SizeOver.Eval(u, Unit(seed, k, ChSizeOver)); sw *= f; sh *= f; }
        }
        sw *= sizeNoise; sh *= sizeNoise;

        // Colour: the start colour times the colour over life
        var sc = s.StartColour.At(st.CycleX, Unit(seed, k, ChColour));
        double cr = sc.R, cg = sc.G, cb = sc.B, ca = sc.A;
        if (s.OverLife != null)
        {
            var ol = s.OverLife.At(u, Unit(seed, k, ChOver));
            cr *= ol.R; cg *= ol.G; cb *= ol.B; ca *= ol.A;
        }

        // Sheet frame
        int frame = 0;
        if (s.Sheet != null)
        {
            var sh2 = s.Sheet;
            double f = sh2.Frame.Eval(u, Unit(seed, k, ChFrame)) * sh2.Cycles + sh2.StartFrame.Eval(0, Unit(seed, k, ChFrame + 100));
            f -= Math.Floor(f);
            if (sh2.SingleRow)
            {
                int row = sh2.RowRandom ? Math.Min(sh2.TilesY - 1, (int)(Unit(seed, k, ChRow) * sh2.TilesY)) : Math.Clamp(sh2.RowIndex, 0, sh2.TilesY - 1);
                frame = row * sh2.TilesX + Math.Min(sh2.TilesX - 1, (int)(f * sh2.TilesX));
            }
            else frame = Math.Min(sh2.TilesX * sh2.TilesY - 1, (int)(f * sh2.TilesX * sh2.TilesY));
        }

        // The system's own scale: Local and Hierarchy scale all of it; Shape only the emitter's shape (done in Shape()).
        double kx = s.OutKx, ky = s.OutKy;
        double stretchX = 1, stretchY = 1;
        double length = 0;
        if (s.RenderStretch)
        {
            // Unity's Stretched Billboard (legacy: freeformStretching off, as the game's), measured in the game on every drop of
            // both rains (particles-record, Task 7 fix round 1): the picture's u runs BACK along the motion on the screen from the
            // particle, its head (+u at 180.000 degrees to the motion), as long as its width times the length scale plus its speed
            // on the screen times the speed scale (the ratio uncorrelated with the depth's share of the speed: r -0.03, against
            // -0.48 for the speed in 3D); its v is its width, to the motion's right. Its motion is all of it - its velocity,
            // gravity's pull and the noise's push now.
            Velocity(s, st, at, out double vx, out double vy);
            vy += FallSpeed(s, st, at, gm);
            if (s.Noise != null)
            {
                vx += NoiseFlow(s, st, at, 0, scroll, gm) * sxs;
                vy += NoiseFlow(s, st, at, 1, scroll, gm) * sys;
            }
            double sp = Math.Sqrt(vx * vx + vy * vy);
            length = sw * s.LengthScale + s.VelocityScale * sp;
            stretchX = sw > 1e-12 ? length / sw : 0;
            if (sp > 1e-9) rot = Math.Atan2(-vy, -vx);   // the picture's u: the way back
        }

        // The quad as it is drawn (see GameParticle). Flat: the square turned by rot. Aligned to its direction (not a stretched
        // one, which follows its motion): the card turned in 3D by Quaternion.LookRotation(-direction, up) - its right edge
        // up x f, its up edge f x right, f = -direction - and seen along the camera's axis, so only their x and y are drawn
        // (an edge-on bird is a sliver, one seen from behind is mirrored). The game's every bird drawn so, to 2e-5 of a unit
        // (S28, 19 387 quads, after 1.10.1).
        double rx, ry, ux, uy;
        if (s.AlignToDirection && !s.RenderStretch && dirLen > 1e-12)
        {
            double fx = -dx, fy = -dy, fz = -dz;
            double n = Math.Sqrt(fx * fx + fz * fz);
            double ax = n > 1e-9 ? fz / n : 1, az = n > 1e-9 ? -fx / n : 0;   // right = normalize(up x f), ay = 0
            double bx = fy * az, by = fz * ax - fx * az;                        // up = f x right (its z is not drawn)
            if (roll != 0)
            {
                double c = Math.Cos(roll), sn = Math.Sin(roll);
                (ax, bx) = (ax * c + bx * sn, -ax * sn + bx * c);
                double ay2 = by * sn;
                by *= c;
                rx = ax * sw * kx; ry = ay2 * sw * ky;
            }
            else { rx = ax * sw * kx; ry = 0; }
            ux = bx * sh * kx; uy = by * sh * ky;
        }
        else
        {
            // A stretched one: its u (the right edge) the streak's length back along the motion, its v (the up edge, the right
            // edge turned anticlockwise: the motion's right) its width.
            double qw = s.RenderStretch ? length * kx : sw * kx * stretchX, qh = sh * ky * stretchY, c = Math.Cos(rot), sn = Math.Sin(rot);
            rx = c * qw; ry = sn * qw; ux = -sn * qh; uy = c * qh;
        }

        // Where the quad's middle is from the particle (GameParticle.OffsetX/Y), measured in the game (particles-record, Task 7 fix
        // round 1): a stretched one's particle is its head, the middle half a length behind (-0.50000 lengths at pivot 0); the
        // renderer's pivot then moves a stretched quad forward along its motion by twice its y times the size (5.00 sizes for the
        // rain's 2.5) and a billboard along its own edges by itself times its size (the snow's 2.50 sizes up). A stretched quad's
        // pivot x is not measured (0 in every system the editor plays) and not applied.
        double offX = 0, offY = 0;
        if (s.RenderStretch)
        {
            offX = 0.5 * rx; offY = 0.5 * ry;
            double ql = Math.Sqrt(rx * rx + ry * ry);
            if (s.Pivot.Y != 0 && ql > 1e-12)
            {
                double forward = 2 * s.Pivot.Y * sw;
                offX -= rx / ql * forward * kx;
                offY -= ry / ql * forward * ky;
            }
        }
        else if (s.Pivot.X != 0 || s.Pivot.Y != 0)
        {
            offX = s.Pivot.X * rx + s.Pivot.Y * ux;
            offY = s.Pivot.X * ry + s.Pivot.Y * uy;
        }

        // Its trail: what the drawer needs beside the points - its width (the particle's size when it follows it) and colour.
        IReadOnlyList<Point>? trail = null;
        double trailWidth = 0;
        float tr = 0, tg = 0, tb = 0, ta = 0;
        if (trailStart >= 0 && trails != null)
        {
            var t = s.Trails!;
            trail = trails.Take(trailStart);
            trailWidth = t.SizeAffectsWidth ? sw * kx : 1;
            var tc = t.ColourOverLifetime.At(u, Unit(seed, k, ChTrailColour));
            double r0 = tc.R, g0 = tc.G, b0 = tc.B, a0 = tc.A;
            if (t.InheritParticleColor) { r0 *= cr; g0 *= cg; b0 *= cb; a0 *= ca; }
            tr = (float)r0; tg = (float)g0; tb = (float)b0; ta = (float)a0;
        }
        if (!alive) ca = 0;

        return new GameParticle(mx * kx, my * ky, sw * kx, sh * ky, rot,
            (float)cr, (float)cg, (float)cb, (float)ca, frame, stretchX, stretchY, rx, ry, ux, uy,
            trail, trailWidth, tr, tg, tb, ta, offX, offY, k, !alive);
    }

    private static double RotationOverLife(GameParticleSystem s, in Start st, double age, double r)
    {
        const int steps = 24;
        if (age <= 0) return 0;
        double h = (age - 0) / steps;
        double sum = s.RotOver!.Eval(0 / st.Life, r) + s.RotOver.Eval(age / st.Life, r);
        for (int i = 1; i < steps; i++) sum += s.RotOver.Eval((0 + i * h) / st.Life, r) * (i % 2 == 1 ? 4 : 2);
        return sum * h / 3;
    }

    // ── A trail's path ──────────────────────────────────────────────────

    /// <summary>
    /// The particle's path from its birth to <paramref name="head"/> seconds of age, into the thread's PathX/PathY (its own units,
    /// before its scale): its points at every <see cref="GameParticleSystem.TrailStep"/> of its life (0..n, the same ages for every
    /// particle and every frame, so a point once there stays where it is), then the head where it falls between two (n + 1);
    /// its velocity, gravity's pull and the noise's push added up as it goes (the trapezoid rule; gravity of a flat modifier
    /// exactly), so every point of its trail is where it was. Its head is also where the particle is drawn - one path for both.
    /// Where it was at <paramref name="tail"/> seconds (0..head), the trail's tail, comes out apart, by the same steps as the
    /// particle's own position at that age (<paramref name="tailX"/>, <paramref name="tailY"/>). Returns how many points it wrote,
    /// and in <paramref name="grid"/> the last of the grid's (n).
    /// </summary>
    private static int Path(GameParticleSystem s, in Start st, double head, double tail, double gm, double sxs, double sys, double scroll,
                            out double tailX, out double tailY, out int grid)
    {
        var sc = _scratch!;
        double[] xs = sc.PathX, ys = sc.PathY;
        head = Math.Max(0, head);
        double h = s.TrailStep;
        int n = Math.Min(s.TrailSteps, (int)Math.Floor(head / h + 1e-9));
        int tailAt = Math.Clamp((int)Math.Floor(tail / h + 1e-9), 0, n);
        bool flatVelocity = s.VelocityIsFlat, flatGravity = s.GravityModifier.IsFlat, orbit = s.Orbiting;
        var nz = s.Noise;
        double px = st.Px, py = st.Py, born = st.BirthTime, startX = st.Dx * st.Speed0, startY = st.Dy * st.Speed0;
        double halfPull = 0.5 * s.GravityY * gm, readFall = s.Falls ? halfPull : 0;
        uint seed = st.Seed;
        int k = st.K;
        var start = st;
        // The noise's push at age a, read along the path its start speed and gravity give (NoisePath).
        double Flow(double a, int axis)
            => NoiseAt(nz!, px + startX * a, py + startY * a + readFall * a * a, scroll * (born + a), axis, seed, k);
        double cvx, cvy;
        Velocity(s, st, 0, out cvx, out cvy);   // the velocity itself, when it is the same at every age
        // What moves it at age a: its velocity with the noise's push, gravity's speed (a modifier that follows a curve), the orbit.
        void Rates(double a, out double vx, out double vy, out double g, out double o)
        {
            if (flatVelocity) { vx = cvx; vy = cvy; }
            else Velocity(s, start, a, out vx, out vy);
            if (nz != null) { vx += Flow(a, 0) * sxs; vy += Flow(a, 1) * sys; }
            g = flatGravity ? 0 : FallSpeed(s, start, a, gm);
            o = orbit ? s.VelOrbitalZ!.Eval(a / start.Life, 0.5) : 0;
        }
        // Where it is at age a, from how far it has gone.
        void Place(double cx, double cy, double fall, double th, double a, out double x, out double y)
        {
            x = px + cx; y = py + cy + (flatGravity ? halfPull * a * a : fall);
            if (th != 0)
            {
                double cs = Math.Cos(th), sn = Math.Sin(th);
                (x, y) = (x * cs - y * sn, x * sn + y * cs);
            }
        }
        Rates(0, out double pvx, out double pvy, out double pg, out double pOrbit);
        double cx = 0, cy = 0, fall = 0, th = 0;
        // The state at the grid's point the tail is at or after: its partial step starts there.
        double tcx = 0, tcy = 0, tfall = 0, tth = 0, tvx = pvx, tvy = pvy, tg = pg, to = pOrbit;
        xs[0] = px; ys[0] = py;
        for (int j = 1; j <= n; j++)
        {
            double a = j * h;
            Rates(a, out double vx, out double vy, out double g, out double o);
            cx += (pvx + vx) * 0.5 * h; cy += (pvy + vy) * 0.5 * h;
            if (!flatGravity) fall += (pg + g) * 0.5 * h;
            if (orbit) th += (pOrbit + o) * 0.5 * h;
            pvx = vx; pvy = vy; pg = g; pOrbit = o;
            Place(cx, cy, fall, th, a, out xs[j], out ys[j]);
            if (j == tailAt) { tcx = cx; tcy = cy; tfall = fall; tth = th; tvx = vx; tvy = vy; tg = g; to = o; }
        }
        int count = n + 1;
        // The head between two of the grid's points: one step of its own from the last.
        double rest = head - n * h;
        if (rest > 1e-12)
        {
            Rates(head, out double vx, out double vy, out double g, out double o);
            double hx = cx + (pvx + vx) * 0.5 * rest, hy = cy + (pvy + vy) * 0.5 * rest;
            double hf = flatGravity ? 0 : fall + (pg + g) * 0.5 * rest, ht = orbit ? th + (pOrbit + o) * 0.5 * rest : 0;
            Place(hx, hy, hf, ht, head, out xs[count], out ys[count]);
            count++;
        }
        // The tail likewise, from the grid's point at or before it.
        double past = tail - tailAt * h;
        if (past > 1e-12)
        {
            Rates(tail, out double vx, out double vy, out double g, out double o);
            double ax = tcx + (tvx + vx) * 0.5 * past, ay = tcy + (tvy + vy) * 0.5 * past;
            double af = flatGravity ? 0 : tfall + (tg + g) * 0.5 * past, at = orbit ? tth + (to + o) * 0.5 * past : 0;
            Place(ax, ay, af, at, tail, out tailX, out tailY);
        }
        else { tailX = xs[tailAt]; tailY = ys[tailAt]; }
        grid = n;
        return count;
    }

    /// <summary>
    /// The trail's points into <paramref name="store"/>, head first, in the particle's scaled units: the head (the path's last of
    /// <paramref name="points"/>), the points laid since the tail's age <paramref name="tail"/> (newest first), the tail
    /// (<paramref name="tailX"/>, <paramref name="tailY"/>: where the particle was at that age). The points laid are the path's
    /// grid points walked forward from the birth, each laid once it is the trails' least vertex distance from the one laid before -
    /// as the game lays its vertices (forward, and they stay: Task 9c's capture); the walk always starts at the birth, so the same
    /// points are laid every frame. Returns where its points start.
    /// </summary>
    private static int Trail(GameParticleSystem s, TrailStore store, int points, int grid, double tail, double tailX, double tailY, Scratch sc)
    {
        double[] xs = sc.PathX, ys = sc.PathY;
        int[] laid = sc.Laid;
        double kx = s.OutKx, ky = s.OutKy, min = s.Trails!.MinVertexDistance, h = s.TrailStep;
        int start = store.Mark;
        int headAt = points - 1;
        double lastX = xs[headAt], lastY = ys[headAt];
        store.Add(lastX * kx, lastY * ky);
        // Laid, from the birth on.
        int count = 0;
        laid[count++] = 0;
        double lx = xs[0], ly = ys[0];
        for (int j = 1; j <= grid; j++)
        {
            double dx = xs[j] - lx, dy = ys[j] - ly;
            if (dx * dx + dy * dy < min * min) continue;
            laid[count++] = j;
            lx = xs[j]; ly = ys[j];
        }
        // Those younger than the tail, newest first - the head itself left out where it is one of them.
        for (int i = count - 1; i >= 0; i--)
        {
            int j = laid[i];
            if (j * h <= tail + 1e-12) break;
            if (j == headAt) continue;
            store.Add(xs[j] * kx, ys[j] * ky);
            lastX = xs[j]; lastY = ys[j];
        }
        double tdx = tailX - lastX, tdy = tailY - lastY;
        if (tdx * tdx + tdy * tdy > 1e-24) store.Add(tailX * kx, tailY * ky);
        return start;
    }

    // ── The shape ───────────────────────────────────────────────────────

    /// <summary>A point of the shape and its outward direction, in the system's own space (the shape's own placement,
    /// turn and scale applied; the whole hierarchy's scale too when the system scales only its shape).</summary>
    private static (double X, double Y, double Z, double Dx, double Dy, double Dz) Shape(GameParticleSystem s, uint seed, int k)
    {
        double u1 = Unit(seed, k, ChPlace), u2 = Unit(seed, k, ChPlace2), u3 = Unit(seed, k, ChPlace + 200);
        double x = 0, y = 0, z = 0, dx = 0, dy = 0, dz = 1;
        if (s.ShapeOn)
        {
            double rad = s.ShapeRadius, thick = Math.Clamp(s.ShapeThickness, 0, 1);
            double arc = Math.PI / 180 * Math.Clamp(s.ShapeArc, 0, 360);
            switch (s.ShapeType)
            {
                case "Sphere":
                case "Hemisphere":
                {
                    double inner = rad * (1 - thick);
                    double r = Math.Cbrt(inner * inner * inner + u1 * (rad * rad * rad - inner * inner * inner));
                    double cz = 2 * u2 - 1, az = 2 * Math.PI * u3, sxy = Math.Sqrt(Math.Max(0, 1 - cz * cz));
                    if (s.ShapeType == "Hemisphere") cz = Math.Abs(cz);
                    dx = sxy * Math.Cos(az); dy = sxy * Math.Sin(az); dz = cz;
                    x = r * dx; y = r * dy; z = r * dz;
                    break;
                }
                case "Cone":
                {
                    double inner = rad * (1 - thick);
                    double r = Math.Sqrt(inner * inner + u1 * (rad * rad - inner * inner));
                    double a = arc * u2;
                    x = r * Math.Cos(a); y = r * Math.Sin(a);
                    double ang = s.ShapeAngle * Math.PI / 180, rr = rad > 1e-9 ? r / rad : 0;
                    double sa = Math.Sin(ang) * rr;
                    dx = Math.Cos(a) * sa; dy = Math.Sin(a) * sa; dz = Math.Cos(ang);
                    break;
                }
                case "Circle":
                {
                    double inner = rad * (1 - thick);
                    double r = Math.Sqrt(inner * inner + u1 * (rad * rad - inner * inner));
                    double a = arc * u2;
                    dx = Math.Cos(a); dy = Math.Sin(a); dz = 0;
                    x = r * dx; y = r * dy;
                    break;
                }
                case "Edge":
                    x = (2 * u1 - 1) * rad; dx = 0; dy = 1; dz = 0;
                    break;
                case "Rectangle":
                    x = u1 - 0.5; y = u2 - 0.5;
                    break;
                case "Box":
                    x = u1 - 0.5; y = u2 - 0.5; z = u3 - 0.5;
                    break;
                default:
                    break;
            }
            // Random directions, as the shape asks
            if (s.RandomDirection > 0 || s.SphericalDirection > 0)
            {
                double cz = 2 * Unit(seed, k, ChDir) - 1, az = 2 * Math.PI * Unit(seed, k, ChDir + 100), sxy = Math.Sqrt(Math.Max(0, 1 - cz * cz));
                double rx = sxy * Math.Cos(az), ry = sxy * Math.Sin(az), rz = cz;
                double w = Math.Clamp(s.RandomDirection, 0, 1);
                dx += (rx - dx) * w; dy += (ry - dy) * w; dz += (rz - dz) * w;
                double sw = Math.Clamp(s.SphericalDirection, 0, 1);
                double pl = Math.Sqrt(x * x + y * y + z * z);
                if (pl > 1e-9) { dx += (x / pl - dx) * sw; dy += (y / pl - dy) * sw; dz += (z / pl - dz) * sw; }
            }
        }
        // The shape's own scale, turn and place
        x *= s.ShapeScale[0]; y *= s.ShapeScale[1]; z *= s.ShapeScale[2];
        (x, y, z) = TurnBy(s.ShapeTurn, x, y, z);
        (dx, dy, dz) = TurnBy(s.ShapeTurn, dx, dy, dz);
        x += s.ShapePos[0]; y += s.ShapePos[1]; z += s.ShapePos[2];
        if (s.ScalesShapeOnly) { x *= s.ShapeKx; y *= s.ShapeKy; z *= s.ShapeKz; }
        return (x, y, z, dx, dy, dz);
    }

    /// <summary>How far each of the shape's own axes (its scale's x, y, z) points along the screen's x and y once turned: by the
    /// shape's own rotation, then the system's - the way a particle's start goes (<see cref="Shape"/>, then Begin). What an effect's
    /// Area stretches is chosen from these (<see cref="Shared.Effects.AreaAxes"/>), as the plugin chooses from Unity's.</summary>
    internal static (double[] AlongX, double[] AlongY) ShapeAxesOnScreen(GameParticleSystem s)
    {
        var ax = new double[3];
        var ay = new double[3];
        for (int i = 0; i < 3; i++)
        {
            double x = i == 0 ? 1 : 0, y = i == 1 ? 1 : 0, z = i == 2 ? 1 : 0;
            (x, y, z) = TurnBy(s.ShapeTurn, x, y, z);
            if (s.Turned) (x, y, _) = TurnBy(s.SystemTurn, x, y, z);
            ax[i] = x;
            ay[i] = y;
        }
        return (ax, ay);
    }

    /// <summary>
    /// Where a system's particles start, on the screen, in the units they are drawn in (the system's space with its scale): the half
    /// width and half height of the box round its shape once turned, and the box's middle. A sphere or hemisphere reaches its radius
    /// every way, a circle and a cone's base theirs across their face, an edge its radius along itself, a rectangle and a box half
    /// their size - each times the shape's own scale. Turned, an axis counts where it points: the game's rain is a rectangle laid
    /// flat, as wide as its scale's x and no height at all on the screen. No shape: a point.
    /// </summary>
    internal static (double HalfW, double HalfH, double Cx, double Cy) SpawnExtent(GameParticleSystem s)
    {
        if (!s.ShapeOn) return (0, 0, 0, 0);
        double r = s.ShapeRadius;
        double[] e = s.ShapeType switch
        {
            "Sphere" or "Hemisphere" => new[] { r, r, r },
            "Circle" or "Cone" => new[] { r, r, 0.0 },
            "Edge" => new[] { r, 0.0, 0.0 },
            "Rectangle" => new[] { 0.5, 0.5, 0.0 },
            "Box" => new[] { 0.5, 0.5, 0.5 },
            _ => new[] { 0.0, 0.0, 0.0 },
        };
        var (ax, ay) = ShapeAxesOnScreen(s);
        double hw = 0, hh = 0;
        for (int i = 0; i < 3; i++)
        {
            double reach = e[i] * Math.Abs(s.ShapeScale[i]);
            hw += Math.Abs(ax[i]) * reach;
            hh += Math.Abs(ay[i]) * reach;
        }
        // Its middle: the shape's own position, turned with the system.
        double px = s.ShapePos[0], py = s.ShapePos[1], pz = s.ShapePos[2];
        if (s.Turned) (px, py, _) = TurnBy(s.SystemTurn, px, py, pz);
        return (hw * Math.Abs(s.StartScaleX), hh * Math.Abs(s.StartScaleY), px * s.StartScaleX, py * s.StartScaleY);
    }

    /// <summary>Unity's turn: about z, then x, then y - its cosines and sines worked out once (GameParticleSystem.Turns).</summary>
    private static (double, double, double) TurnBy(in GameParticleSystem.Turns r, double x, double y, double z)
    {
        if (r.Z) (x, y) = (x * r.Cz - y * r.Sz, x * r.Sz + y * r.Cz);
        if (r.X) (y, z) = (y * r.Cx - z * r.Sx, y * r.Sx + z * r.Cx);
        if (r.Y) (x, z) = (x * r.Cy + z * r.Sy, -x * r.Sy + z * r.Cy);
        return (x, y, z);
    }

    // ── Noise ───────────────────────────────────────────────────────────

    /// <summary>The flow's value, -1..1, at a point and moment on one axis (octaves added, the remap curve applied).</summary>
    private static double NoiseAt(GameParticleSystem.NoiseSettings n, double x, double y, double scroll, int axis, uint seed, int k)
    {
        double sum = 0, amp = 1, norm = 0, f = n.Frequency;
        for (int o = 0; o < n.Octaves; o++)
        {
            sum += amp * Perlin(x * f + scroll + axis * 31.7, y * f + axis * 17.3 + o * 7.1, seed);
            norm += amp;
            amp *= n.OctaveMultiplier; f *= n.OctaveScale;
        }
        double v = norm > 0 ? sum / norm : 0;
        if (n.RemapOn) v = n.Remap.Eval(Math.Clamp((v + 1) * 0.5, 0, 1), 0.5);
        return v;
    }

    private static double Perlin(double x, double y, uint seed)
    {
        int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
        double xf = x - xi, yf = y - yi;
        static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);
        double u = Fade(xf), v = Fade(yf);
        double a0 = Grad(seed, xi, yi, xf, yf), b0 = Grad(seed, xi + 1, yi, xf - 1, yf);
        double a1 = Grad(seed, xi, yi + 1, xf, yf - 1), b1 = Grad(seed, xi + 1, yi + 1, xf - 1, yf - 1);
        double top = a0 + (b0 - a0) * u, bot = a1 + (b1 - a1) * u;
        return Math.Clamp((top + (bot - top) * v) * 1.4142, -1, 1);
    }

    /// <summary>A lattice point's gradient: its angle's cosine and sine, worked out once per point and kept per thread (a particle's
    /// path reads the same few points again and again; the values are the very ones worked out each time before).</summary>
    private struct Gradient2 { public int X, Y; public uint Seed; public bool Set; public double Cos, Sin; }

    [ThreadStatic] private static Gradient2[]? _gradients;
    private const int GradientCacheMask = 16383;   // 16K points, 512 KB a thread: the inside rain's drops cross about 24 000 a frame

    private static double Grad(uint seed, int ix, int iy, double fx, double fy)
    {
        var cache = _gradients ??= new Gradient2[GradientCacheMask + 1];
        int slot = (int)((uint)(ix * 73856093 ^ iy * 19349663 ^ (int)seed * 83492791) & GradientCacheMask);
        ref var g = ref cache[slot];
        if (!g.Set || g.X != ix || g.Y != iy || g.Seed != seed)
        {
            double a = Unit(seed, ix * 73856093 ^ iy * 19349663, 900) * 2 * Math.PI;
            g.X = ix; g.Y = iy; g.Seed = seed; g.Set = true;
            g.Cos = Math.Cos(a); g.Sin = Math.Sin(a);   // not Math.SinCos: its bits differ (the seagulls' fingerprint caught it)
        }
        return g.Cos * fx + g.Sin * fy;
    }
}
