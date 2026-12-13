using System;
using System.Collections.Generic;

namespace SMSModForge.Shared
{
    /// <summary>
    /// Where a picture the jiggle moves is drawn past its own edges (after 1.10.1, the author: "What I wanted was for
    /// the movement to flow as normal, even past the borders set before"): one rule, the game plugin's
    /// (PastTheEdge) and the editor's previews'.
    /// <para/>
    /// The jiggle reads the picture at a pixel's own place plus an offset, so past the picture's edge it reads the
    /// edge's own pixels (clamped) - nothing, where the picture is empty there. Drawn past an empty stretch of an edge,
    /// the shader therefore shows exactly what the jiggle carries out over it, and nothing at rest; drawn past art the
    /// edge cuts (a bust's torso at the bottom), it would show that edge's row of pixels over again, all the way out.
    /// So past each edge the picture is drawn only beside its empty stretches, each kept short of art on the edge by
    /// as far as the jiggle can carry anything along it, out as far as the jiggle can carry anything across it; and
    /// past a corner where both edges are empty for that far along them.
    /// </summary>
    public sealed class EdgeStrips
    {
        /// <summary>The picture's size, and how far past it the strips reach across and up, in its pixels.</summary>
        public readonly int Width, Height, ReachX, ReachY;
        /// <summary>The strips, four numbers each: from x, from y, to x, to y, in the picture's pixels (y up from
        /// its bottom row), the picture itself from 0,0 to Width,Height.</summary>
        public readonly int[] Rects;

        public EdgeStrips(int width, int height, int reachX, int reachY, int[] rects)
        {
            Width = width; Height = height; ReachX = reachX; ReachY = reachY; Rects = rects;
        }

        public int Count => Rects.Length / 4;

        /// <summary>Whether a point past the picture (in its pixels, y up) is in one of the strips.</summary>
        public bool Covers(float x, float y)
        {
            for (int i = 0; i + 3 < Rects.Length; i += 4)
                if (x >= Rects[i] && x < Rects[i + 2] && y >= Rects[i + 1] && y < Rects[i + 3]) return true;
            return false;
        }

        /// <summary>Whether a point (in the picture's pixels, y up) is drawn: on the picture, or in a strip.</summary>
        public bool Draws(float x, float y)
            => x >= 0f && x < Width && y >= 0f && y < Height || Covers(x, y);

        /// <summary>How far past the picture the strips reach, in its own fractions of it (u across, v up).</summary>
        public float ReachU => Width > 0 ? (float)ReachX / Width : 0f;
        public float ReachV => Height > 0 ? (float)ReachY / Height : 0f;

        private float[] _uv;

        /// <summary>The strips in the picture's own fractions (u0, v0, u1, v1 each): what the editor's previews test a
        /// point's uv against, on the processor and the graphics card alike.</summary>
        public float[] UvRects
        {
            get
            {
                if (_uv != null) return _uv;
                var uv = new float[Rects.Length];
                for (int i = 0; i + 3 < Rects.Length; i += 4)
                {
                    uv[i] = (float)Rects[i] / Width;
                    uv[i + 1] = (float)Rects[i + 1] / Height;
                    uv[i + 2] = (float)Rects[i + 2] / Width;
                    uv[i + 3] = (float)Rects[i + 3] / Height;
                }
                return _uv = uv;
            }
        }

        /// <summary>Whether a point at (u, v), v up, is drawn: on the picture, or in a strip - in fractions of the
        /// picture, as the previews' graphics card tests it.</summary>
        public bool DrawsUv(float u, float v)
        {
            if (u >= 0f && u < 1f && v >= 0f && v < 1f) return true;
            var r = UvRects;
            for (int i = 0; i + 3 < r.Length; i += 4)
                if (u >= r[i] && u < r[i + 2] && v >= r[i + 1] && v < r[i + 3]) return true;
            return false;
        }

        /// <summary>No strips: the picture alone, as before.</summary>
        public static readonly EdgeStrips None = new EdgeStrips(0, 0, 0, 0, new int[0]);
    }

    public static class PastTheEdgeRule
    {
        /// <summary>An edge pixel at or under this alpha counts as nothing.</summary>
        public const byte Clear = 3;

        /// <summary>How far the jiggle can carry anything across the picture, in its pixels: the wave by its strength,
        /// the noise by its strength (its sum, with its sway, under 0.65 of it), and one more.</summary>
        public static int ReachAcross(float strength, float noiseStrength, int width)
            => (int)Math.Ceiling((Math.Abs(strength) + Math.Abs(noiseStrength) * 0.65f) * width) + 1;

        /// <summary>How far up or down: the bounce by its strength, the noise by its (its sum under 0.5 of it).</summary>
        public static int ReachUp(float strength, float noiseStrength, int height)
            => (int)Math.Ceiling((Math.Abs(strength) + Math.Abs(noiseStrength) * 0.5f) * height) + 1;

        /// <summary>The strips past a picture whose alpha at (x, y) - y up from its bottom row - is
        /// <paramref name="alpha"/>, reaching <paramref name="reachX"/> across and <paramref name="reachY"/> up.</summary>
        public static EdgeStrips Strips(Func<int, int, byte> alpha, int width, int height, int reachX, int reachY)
        {
            var bottom = new bool[width];
            var top = new bool[width];
            var left = new bool[height];
            var right = new bool[height];
            for (int x = 0; x < width; x++)
            {
                bottom[x] = alpha(x, 0) <= Clear;
                top[x] = alpha(x, height - 1) <= Clear;
            }
            for (int y = 0; y < height; y++)
            {
                left[y] = alpha(0, y) <= Clear;
                right[y] = alpha(width - 1, y) <= Clear;
            }
            return Strips(bottom, top, left, right, width, height, reachX, reachY);
        }

        /// <summary>The strips past edges whose emptiness is given: bottom and top rows left to right, left and right
        /// columns bottom to top.</summary>
        public static EdgeStrips Strips(bool[] bottom, bool[] top, bool[] left, bool[] right, int width, int height, int reachX, int reachY)
        {
            int mx = reachX, my = reachY, w = width, h = height;
            var rects = new List<int>();
            void Add(int x0, int y0, int x1, int y1) { rects.Add(x0); rects.Add(y0); rects.Add(x1); rects.Add(y1); }
            foreach (var s in Stretches(bottom, mx)) Add(s.Item1, -my, s.Item2, 0);
            foreach (var s in Stretches(top, mx)) Add(s.Item1, h, s.Item2, h + my);
            foreach (var s in Stretches(left, my)) Add(-mx, s.Item1, 0, s.Item2);
            foreach (var s in Stretches(right, my)) Add(w, s.Item1, w + mx, s.Item2);
            if (Empty(bottom, 0, mx) && Empty(left, 0, my)) Add(-mx, -my, 0, 0);
            if (Empty(bottom, w - mx, mx) && Empty(right, 0, my)) Add(w, -my, w + mx, 0);
            if (Empty(top, 0, mx) && Empty(left, h - my, my)) Add(-mx, h, 0, h + my);
            if (Empty(top, w - mx, mx) && Empty(right, h - my, my)) Add(w, h, w + mx, h + my);
            return new EdgeStrips(width, height, reachX, reachY, rects.ToArray());
        }

        /// <summary>Whether <paramref name="count"/> pixels of an edge from <paramref name="from"/> are all empty.</summary>
        private static bool Empty(bool[] line, int from, int count)
        {
            for (int i = 0; i < count; i++)
            {
                int k = from + i;
                if (k < 0 || k >= line.Length || !line[k]) return false;
            }
            return true;
        }

        /// <summary>The empty stretches of an edge, each kept short of art on the edge by <paramref name="keep"/>
        /// (the jiggle's reach along it), as [from, to) in the picture's pixels.</summary>
        private static IEnumerable<Tuple<int, int>> Stretches(bool[] line, int keep)
        {
            int n = line.Length, i = 0;
            while (i < n)
            {
                if (!line[i]) { i++; continue; }
                int a = i;
                while (i < n && line[i]) i++;
                int b = i;
                int from = a > 0 ? a + keep : a, to = b < n ? b - keep : b;
                if (to > from) yield return Tuple.Create(from, to);
            }
        }
    }
}
