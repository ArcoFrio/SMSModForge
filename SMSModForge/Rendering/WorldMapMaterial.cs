using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SMSModForge.Rendering;

/// <summary>
/// One picture of the World Map drawn as the game's material draws it: a port of the fragment program of the
/// AllIn1SpriteShader variant every part of the map shares (<c>MapMaterial</c>, 1.8E; the keywords
/// <c>WorldMapData.Material</c> lists), read from the game's compiled program, instruction for instruction:
/// <list type="number">
/// <item>The art, sampled where the hand-drawn wobble moves it: a step of <c>_HandDrawnSpeed</c> a second, a sine
/// of the texel's place (<c>DOODLE_ON</c>).</item>
/// <item>A two-colour gradient up the picture, <c>min((v / st.y) ^ boostY, 1)</c>, blended over the art by
/// <c>_GradBlend</c> (0.96 on the map: the map is its gradient, with a trace of its art). A district clicked has its
/// part's blend taken to 0 - see <see cref="WorldMapData"/>.</item>
/// <item>An outline round the art: four samples at <c>texel x _OutlineWidth x 200</c> off each side, that offset
/// moved by a scrolling noise (<c>OUTDIST_ON</c>), drawn where the texel is see-through and any of them is not.</item>
/// <item>The alpha outline: a see-through texel's colour pulled toward <c>_AlphaOutlineColor x glow</c> by
/// <c>(1 - a)^power</c>. On the map's solid art it does nothing at rest; while <c>FadeInAlpha</c> takes the
/// material's <c>_Alpha</c> from 0 to 1 the whole picture is see-through, and it glows pale as it comes in.</item>
/// </list>
/// Worked out per texel of the picture (the parts are sampled point by point, so a texel is the program's own
/// unit), in linear light as the game draws it, and handed to WPF premultiplied in sRGB. Nothing outside the
/// sprite's mesh is drawn, the outline included: a tight mesh is what keeps the outline from boxing each part.
/// <para>Two stages, so an animation pays only for what it changes: <see cref="Shade"/> (the art, gradient and
/// outline; again on each step of the wobble and when the blend moves) and <see cref="Finish"/> (the fade and the
/// alpha outline; again on each frame of a fade).</para>
/// </summary>
public sealed class WorldMapMaterial
{
    /// <summary>The material's values as the program reads them: colours in linear light (a material's colours are
    /// converted from sRGB when the game runs in linear colour space).</summary>
    public sealed class Values
    {
        public readonly float[] Color, GradTop, GradBottom, OutlineRgb, AlphaOutlineRgb;
        public readonly float GradBoostY, OutlineAlpha, OutlineWidth, DistortAmount, DistortSpeedX, DistortSpeedY;
        public readonly float AlphaOutlinePower, AlphaOutlineMinAlpha, AlphaOutlineBlend;
        public readonly float HandDrawnAmount, HandDrawnSpeed, RandomSeed, RestingBlend, RestingAlpha;
        public readonly Noise Distort;

        public Values(WorldMapData.Material m)
        {
            Color = Linear(m.Color);
            GradTop = Linear(m.GradientTop);
            GradBottom = Linear(m.GradientBottom);
            var outline = Linear(m.OutlineColor);
            OutlineRgb = new[] { outline[0] * m.OutlineGlow, outline[1] * m.OutlineGlow, outline[2] * m.OutlineGlow };
            var ao = Linear(m.AlphaOutlineColor);
            AlphaOutlineRgb = new[] { ao[0] * m.AlphaOutlineGlow, ao[1] * m.AlphaOutlineGlow, ao[2] * m.AlphaOutlineGlow };
            GradBoostY = m.GradientBoostY;
            OutlineAlpha = m.OutlineAlpha;
            OutlineWidth = m.OutlineWidth;
            DistortAmount = m.DistortAmount;
            DistortSpeedX = m.DistortSpeedX;
            DistortSpeedY = m.DistortSpeedY;
            AlphaOutlinePower = Math.Max(m.AlphaOutlinePower, 0.0001f);
            AlphaOutlineMinAlpha = m.AlphaOutlineMinAlpha;
            AlphaOutlineBlend = m.AlphaOutlineBlend;
            HandDrawnAmount = m.HandDrawnAmount;
            HandDrawnSpeed = m.HandDrawnSpeed;
            RandomSeed = m.RandomSeed;
            RestingBlend = m.GradientBlend;
            RestingAlpha = m.Alpha;
            Distort = Noise.Load(m.DistortTexture, m.DistortScaleX, m.DistortScaleY, m.DistortOffsetX, m.DistortOffsetY);
        }

        private static float[] Linear(float[] c)
            => new[] { ToLinear(c[0]), ToLinear(c[1]), ToLinear(c[2]), c.Length > 3 ? c[3] : 1f };
    }

    /// <summary>The outline's noise: its red channel in linear light (the texture is sRGB), sampled bilinearly and
    /// repeating, as its import settings say.</summary>
    public sealed class Noise
    {
        private readonly float[] _r;
        private readonly int _w, _h;
        private readonly float _sx, _sy, _ox, _oy;

        private Noise(float[] r, int w, int h, float sx, float sy, float ox, float oy)
        { _r = r; _w = w; _h = h; _sx = sx; _sy = sy; _ox = ox; _oy = oy; }

        internal static Noise Load(string path, float sx, float sy, float ox, float oy)
        {
            var (px, w, h) = ReadPicture(path);
            var r = new float[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    r[(h - 1 - y) * w + x] = ToLinearByte[px[(y * w + x) * 4 + 2]];
            return new Noise(r, w, h, sx, sy, ox, oy);
        }

        /// <summary>The noise at a picture's uv moved by the scroll (the program's second texture coordinate is the
        /// uv through the noise's own scale and offset).</summary>
        public float At(float u, float v, float scrollU, float scrollV)
        {
            float x = (u * _sx + _ox + scrollU) * _w - 0.5f, y = (v * _sy + _oy + scrollV) * _h - 0.5f;
            int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
            float fx = x - x0, fy = y - y0;
            int xa = Wrap(x0, _w), xb = Wrap(x0 + 1, _w), ya = Wrap(y0, _h), yb = Wrap(y0 + 1, _h);
            float top = _r[ya * _w + xa] + (_r[ya * _w + xb] - _r[ya * _w + xa]) * fx;
            float bottom = _r[yb * _w + xa] + (_r[yb * _w + xb] - _r[yb * _w + xa]) * fx;
            return top + (bottom - top) * fy;
        }

        private static int Wrap(int i, int n) { i %= n; return i < 0 ? i + n : i; }
    }

    private readonly Values _v;
    private readonly int _w, _h;
    /// <summary>The program's texel size: the texture's in the game, which a pack's picture drawn here at a smaller
    /// size keeps, so its outline is as wide as the game draws it.</summary>
    private readonly float _texelU, _texelV;
    private readonly float[] _tex;      // RGBA, linear, row 0 at the bottom (uv's v = 0)
    private readonly bool[] _inside;    // the texel's centre is inside the sprite's mesh
    private readonly float[] _shaded;   // what Shade left: RGBA per texel
    private readonly float[] _vertex;   // the renderer's colour, linear

    /// <summary>The picture's size in texels, and its pixels as WPF draws them (premultiplied BGRA, top row first)
    /// after the last <see cref="Finish"/>.</summary>
    public int Width => _w;
    public int Height => _h;
    public byte[] Pixels { get; }

    private WorldMapMaterial(Values v, float[] tex, int w, int h, float texelU, float texelV, bool[] inside, float[] vertex)
    {
        _v = v; _tex = tex; _w = w; _h = h; _texelU = texelU; _texelV = texelV; _inside = inside; _vertex = vertex;
        _shaded = new float[w * h * 4];
        Pixels = new byte[w * h * 4];
    }

    /// <summary>A part of the game's map.</summary>
    public static WorldMapMaterial ForPart(Values v, WorldMapData.Part part)
    {
        var (px, w, h) = ReadPicture(part.Path);
        var inside = new bool[w * h];
        foreach (var t in part.Triangles)
            Fill(inside, w, h, part.MeshPoints[t[0]], part.MeshPoints[t[1]], part.MeshPoints[t[2]]);
        var color = new[] { ToLinear(part.Color[0]), ToLinear(part.Color[1]), ToLinear(part.Color[2]), part.Color[3] };
        return new WorldMapMaterial(v, Texels(px, w, h), w, h, 1f / w, 1f / h, inside, color);
    }

    /// <summary>A pack's picture in the map's place, or in one part's: a whole rectangle (a sprite made in the game
    /// with <c>FullRect</c>), drawn at no more than <paramref name="maxTexels"/> texels, tinted by the renderer's
    /// colour it takes over (<paramref name="color"/>, straight sRGB; none = white).</summary>
    public static WorldMapMaterial? ForPicture(Values v, string path, int maxTexels, float[]? color = null)
    {
        if (!File.Exists(path)) return null;
        var (px, w, h) = ReadPicture(path);
        if (w < 1 || h < 1) return null;
        int gw = w, gh = h;
        if ((long)w * h > maxTexels)
        {
            double s = Math.Sqrt(maxTexels / (double)((long)w * h));
            int nw = Math.Max(1, (int)(w * s)), nh = Math.Max(1, (int)(h * s));
            px = Shrink(px, w, h, nw, nh);
            w = nw; h = nh;
        }
        var inside = new bool[w * h];
        Array.Fill(inside, true);
        var tint = color is { Length: >= 4 } c ? new[] { ToLinear(c[0]), ToLinear(c[1]), ToLinear(c[2]), c[3] } : new[] { 1f, 1f, 1f, 1f };
        return new WorldMapMaterial(v, Texels(px, w, h), w, h, 1f / gw, 1f / gh, inside, tint);
    }

    /// <summary>The step of the hand-drawn wobble at <paramref name="seconds"/>: the picture changes only when it
    /// does.</summary>
    public static int WobbleStep(Values v, double seconds)
        => (int)Math.Floor(((float)(seconds / 20.0) + v.RandomSeed) * 20f * v.HandDrawnSpeed);

    /// <summary>The art, gradient and outline at <paramref name="seconds"/> (the game's <c>_Time.y</c>) with the
    /// part's <c>_GradBlend</c>.</summary>
    public void Shade(double seconds, float blend)
    {
        var v = _v;
        float time = (float)(seconds / 20.0) + v.RandomSeed;      // _Time.x + _RandomSeed
        float scrollU = SignedFraction(time * v.DistortSpeedX), scrollV = SignedFraction(time * v.DistortSpeedY);
        float step = MathF.Floor(time * 20f * v.HandDrawnSpeed);
        float wobble = v.HandDrawnAmount * 0.0005f;
        float outU = _texelU * v.OutlineWidth * 200f, outV = _texelV * v.OutlineWidth * 200f;
        float[] top = v.GradTop, bottom = v.GradBottom, outline = v.OutlineRgb, vc = _vertex;
        float outlineR = outline[0] * vc[3], outlineG = outline[1] * vc[3], outlineB = outline[2] * vc[3];

        Parallel.For(0, _h, y =>
        {
            float vv = (y + 0.5f) / _h;
            float g = MathF.Min(MathF.Pow(vv, v.GradBoostY), 1f);   // _MainTex_ST.y is 1 on every part
            float gr = bottom[0] + (top[0] - bottom[0]) * g, gg = bottom[1] + (top[1] - bottom[1]) * g;
            float gb = bottom[2] + (top[2] - bottom[2]) * g, ga = bottom[3] + (top[3] - bottom[3]) * g;
            float dv = vv + wobble * MathF.Cos((vv * v.HandDrawnAmount + step) * 4f);
            for (int x = 0; x < _w; x++)
            {
                int i = y * _w + x, o = i * 4;
                if (!_inside[i]) { _shaded[o] = _shaded[o + 1] = _shaded[o + 2] = _shaded[o + 3] = 0; continue; }
                float u = (x + 0.5f) / _w;

                float distort = (v.Distort.At(u, vv, scrollU, scrollV) - 0.5f) * 0.2f * v.DistortAmount;
                float ou = outU + distort, ov = outV + distort;

                float du = u + wobble * MathF.Sin((u * v.HandDrawnAmount + step) * 4f);
                int s = At(du, dv) * 4;
                float a = _tex[s + 3];

                float around = Alpha(u + ou, vv) + Alpha(u, vv + ov) + Alpha(u - ou, vv) + Alpha(u, vv - ov);
                float mask = MathF.Min(around, 1f) >= 0.05f ? 1f : 0f;
                float outA = (1f - a) * v.OutlineAlpha * mask;

                float cr = _tex[s] * vc[0], cg = _tex[s + 1] * vc[1], cb = _tex[s + 2] * vc[2], ca = a * vc[3];
                float mr = cr + blend * (gr - cr), mg = cg + blend * (gg - cg);
                float mb = cb + blend * (gb - cb), ma = ca + blend * (ga - ca);
                float pr = ca * mr, pg = ca * mg, pb = ca * mb, pa = ca * ma;
                _shaded[o] = pr + outA * (outlineR - pr);
                _shaded[o + 1] = pg + outA * (outlineG - pg);
                _shaded[o + 2] = pb + outA * (outlineB - pb);
                _shaded[o + 3] = pa + outA * (outA - pa);
            }
        });
    }

    /// <summary>The fade (<c>_Alpha</c>) and the alpha outline over what <see cref="Shade"/> left, into
    /// <see cref="Pixels"/> - as the game's look shows it when <paramref name="colour"/> is given.</summary>
    public void Finish(float alpha, GameColourTable? colour = null)
    {
        var v = _v;
        float[] glow = v.AlphaOutlineRgb, color = v.Color;
        Parallel.For(0, _h, y =>
        {
            int row = (_h - 1 - y) * _w;
            for (int x = 0; x < _w; x++)
            {
                int i = y * _w + x, o = i * 4, p = (row + x) * 4;
                float a1 = _shaded[o + 3] * alpha;
                float pull = a1 >= v.AlphaOutlineMinAlpha ? MathF.Pow(MathF.Max(1f - a1, 0f), v.AlphaOutlinePower) : 0f;
                pull *= v.AlphaOutlineBlend;
                float outA = (pull > 1f ? 1f : a1) * color[3];
                if (outA <= 0f) { Pixels[p] = Pixels[p + 1] = Pixels[p + 2] = Pixels[p + 3] = 0; continue; }
                float r = (_shaded[o] + pull * (glow[0] - _shaded[o])) * color[0];
                float g = (_shaded[o + 1] + pull * (glow[1] - _shaded[o + 1])) * color[1];
                float b = (_shaded[o + 2] + pull * (glow[2] - _shaded[o + 2])) * color[2];
                float a = MathF.Min(outA, 1f);
                if (colour != null)
                {
                    byte sb = (byte)(ToSrgb(b) + 0.5f), sg = (byte)(ToSrgb(g) + 0.5f), sr = (byte)(ToSrgb(r) + 0.5f);
                    colour.Grade(ref sb, ref sg, ref sr);
                    Pixels[p] = (byte)(sb * a + 0.5f);
                    Pixels[p + 1] = (byte)(sg * a + 0.5f);
                    Pixels[p + 2] = (byte)(sr * a + 0.5f);
                }
                else
                {
                    Pixels[p] = (byte)(ToSrgb(b) * a + 0.5f);
                    Pixels[p + 1] = (byte)(ToSrgb(g) * a + 0.5f);
                    Pixels[p + 2] = (byte)(ToSrgb(r) * a + 0.5f);
                }
                Pixels[p + 3] = (byte)(a * 255f + 0.5f);
            }
        });
    }

    /// <summary>The texel a point sample at (u, v) reads: clamped to the edge, as the parts' import says.</summary>
    private int At(float u, float v)
    {
        int x = (int)MathF.Floor(u * _w), y = (int)MathF.Floor(v * _h);
        x = x < 0 ? 0 : x >= _w ? _w - 1 : x;
        y = y < 0 ? 0 : y >= _h ? _h - 1 : y;
        return y * _w + x;
    }

    private float Alpha(float u, float v) => _tex[At(u, v) * 4 + 3];

    /// <summary>HLSL's <c>frac</c> of a value kept to its sign, as the program does it: <c>sign(x) * frac(|x|)</c>.</summary>
    private static float SignedFraction(float x)
    {
        float s = x >= -x ? 1f : -1f;
        float m = x * s;
        return s * (m - MathF.Floor(m));
    }

    // ── Pictures and colour ─────────────────────────────────────────────────────────────────────────────────────

    private static (byte[] px, int w, int h) ReadPicture(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        int w = converted.PixelWidth, h = converted.PixelHeight;
        var px = new byte[w * h * 4];
        converted.CopyPixels(px, w * 4, 0);
        return (px, w, h);
    }

    /// <summary>Straight BGRA, top row first, to linear RGBA with the bottom row first (uv's v = 0).</summary>
    private static float[] Texels(byte[] px, int w, int h)
    {
        var t = new float[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int s = (y * w + x) * 4, o = ((h - 1 - y) * w + x) * 4;
                t[o] = ToLinearByte[px[s + 2]];
                t[o + 1] = ToLinearByte[px[s + 1]];
                t[o + 2] = ToLinearByte[px[s]];
                t[o + 3] = px[s + 3] / 255f;
            }
        return t;
    }

    /// <summary>A picture made smaller by taking the nearest texel, as a point-sampled texture is read.</summary>
    private static byte[] Shrink(byte[] px, int w, int h, int nw, int nh)
    {
        var o = new byte[nw * nh * 4];
        for (int y = 0; y < nh; y++)
        {
            int sy = Math.Min(h - 1, (int)((y + 0.5) * h / nh));
            for (int x = 0; x < nw; x++)
            {
                int sx = Math.Min(w - 1, (int)((x + 0.5) * w / nw));
                Buffer.BlockCopy(px, (sy * w + sx) * 4, o, (y * nw + x) * 4, 4);
            }
        }
        return o;
    }

    /// <summary>The texels whose centres a triangle of the mesh covers (points in texels from the bottom left).</summary>
    private static void Fill(bool[] inside, int w, int h, float[] a, float[] b, float[] c)
    {
        int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a[0], MathF.Min(b[0], c[0])))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a[0], MathF.Max(b[0], c[0]))));
        int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a[1], MathF.Min(b[1], c[1])))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a[1], MathF.Max(b[1], c[1]))));
        float area = Edge(a, b, c[0], c[1]);
        if (MathF.Abs(area) < 1e-6f) return;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float e0 = Edge(b, c, px, py) / area, e1 = Edge(c, a, px, py) / area, e2 = Edge(a, b, px, py) / area;
                if (e0 >= -1e-5f && e1 >= -1e-5f && e2 >= -1e-5f) inside[y * w + x] = true;
            }
    }

    private static float Edge(float[] p, float[] q, float x, float y) => (q[0] - p[0]) * (y - p[1]) - (q[1] - p[1]) * (x - p[0]);

    private static readonly float[] ToLinearByte = BuildToLinear();

    private static float[] BuildToLinear()
    {
        var t = new float[256];
        for (int i = 0; i < 256; i++) t[i] = ToLinear(i / 255f);
        return t;
    }

    private static float ToLinear(float c) => (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));

    private const int SrgbSteps = 4096;
    private static readonly float[] SrgbTable = BuildSrgb();

    private static float[] BuildSrgb()
    {
        var t = new float[SrgbSteps + 1];
        for (int i = 0; i <= SrgbSteps; i++)
        {
            double c = i / (double)SrgbSteps;
            t[i] = (float)((c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055) * 255.0);
        }
        return t;
    }

    /// <summary>A linear value as sRGB, 0 to 255 (clamped: the game's screen holds no more than white).</summary>
    private static float ToSrgb(float linear)
        => linear <= 0f ? 0f : linear >= 1f ? 255f : SrgbTable[(int)(linear * SrgbSteps + 0.5f)];
}
