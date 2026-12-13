using System;
using System.Collections.Concurrent;

namespace SMSModForge.Rendering;

/// <summary>
/// The form WPF draws the card's linear-light particle blends in (Task 9b; PlacePreview.Ambience draws by it). A class of its own
/// with no WPF object in it: worked out on any thread (PlacePreview's own statics hold brushes, which belong to the thread that
/// first makes them - a test on another thread reading them there made every window after it fail).
/// <para/>
/// WPF blends the screen's bytes, one premultiplied picture over what is there - d (1 - Beta) + the colour, for d what is there:
/// a straight line in d. The card blends in linear light, as the game's URP does - what is there read to linear, the particle's
/// light added, written back: a curve in d (the sRGB curve's). No line follows that curve closer than <see cref="OverBound"/> and
/// <see cref="AddedBound"/>; this one is exact where nothing is behind (black: the inside weather shows only through a place's
/// windows, over nothing).
/// <para/>
/// The game draws its particles with no antialiasing at all: each pixel whole or not at all. The card and WPF both smooth a
/// particle's edges, each its own way (<see cref="CoverSlack"/>) - so a particle thinner than a pixel is drawn by neither as the
/// game draws it.
/// </summary>
internal static class WpfParticleForm
{
    /// <summary>
    /// How far the form itself is from the card's blend, in levels of the screen's bytes, for the same alpha, over any backdrop:
    /// over it (Alpha, Premultiplied) 20, added (Additive) 24 (the most over every backdrop byte and every alpha, for any colour:
    /// 19.7 and 23.5). Exact over black and, added, over white; furthest over the middle greys, for the faintest particles. What
    /// WPF draws is further by what it does to the alpha and the bytes: <see cref="WholeOverBound"/>.
    /// </summary>
    internal const double OverBound = 20, AddedBound = 24;

    /// <summary>The step of the colour's alpha WPF's pictures of a particle are made at (PlacePreview.LightCell, GlowCell): its
    /// 256ths, at most half a step from the colour's own.</summary>
    internal const double AlphaStep = 1.0 / 256;

    /// <summary>
    /// How far the alpha WPF reads from a smaller copy of a picture can be from the card's, in the picture's alpha: three bytes.
    /// Each makes its copies by halving the one before (the card by its own GenerateMips, WPF by <see cref="HalfCopy"/>), each
    /// halving rounding its own way; measured over every copy of the rain's picture and of a picture of noise (PlaceWeatherTests.
    /// TheCardsCopiesOfAPictureAreWpfsWithinResampling: 1 to 3 bytes, the most at the rain's 2- and 1-texel copies). The full-size
    /// copy is the picture itself both ways: none there.
    /// </summary>
    internal const double Resampling = 3.0 / 255;

    /// <summary>
    /// How far apart the two lay a pixel's cover where a particle's edge or a particle thinner than a pixel crosses it: 17 32nds,
    /// measured (PlaceWeatherTests.WpfAndTheCardLayAPixelsCoverWithinTheSlack: 0.53 at most, for a quad a twentieth of a pixel
    /// wide; 0.13 to 0.17 for one a pixel wide or more). The card works its cover out from the quad's sides, a ramp a pixel wide
    /// across each - a quad thinner than a pixel lays half of each pixel along it on however thin it is; WPF from the part of the
    /// pixel's square it covers. The game's own particles have no antialiasing at all - a pixel is drawn whole or not at all, by
    /// whether its middle is inside the quad - so where a particle is thinner than a pixel (the rain's streaks inside, a
    /// twentieth of a pixel to three wide at the game's screen) neither way draws it as the game does; Task 11 judges which is
    /// nearer to look at. Neither is changed for it here.
    /// </summary>
    internal const double CoverSlack = 17.0 / 32;

    /// <summary>
    /// How far WPF's drawing of a particle is from the card's at a pixel the particle covers whole, over any backdrop, in levels of
    /// the screen's bytes: over 32, added 32 - the form's own distance (<see cref="OverBound"/>), with the alpha half a step
    /// (<see cref="AlphaStep"/>) and <see cref="Resampling"/> off either way, the form's two numbers and both results rounded to
    /// bytes, and a level for the card's 11-11-10 target (worked out in GameParticlesTests.TheDrawingsBoundsAreWorkedOut). The
    /// steep sRGB curve near black makes the alpha's small differences count most there: reading the full-size copy, where there
    /// is no resampling (or a glow, drawn from the same numbers both ways), the same works out at over 22, added 26 - but that is
    /// not held: the real drawing zoomed in, reading the full-size copy, measured 23 (the inside rain, PlaceWeatherTests'
    /// TheProcessorDrawsTheWeatherAsTheCardDoes at 8x), so the full-size copy is held only at this bound, 32, as every copy is.
    /// What WPF reads between the texels of the held pictures - the rain's at every copy, at the colours its systems draw it in,
    /// and the snow's glow - stays within it (GameParticlesTests.WhatWpfReadsBetweenTexelsIsWithinTheWholeBound: at most 22 at
    /// every copy, 25 for the glow); a picture with harder edges than the rain's, magnified, reads further between them (the
    /// rain's own at a whole alpha, which no system draws it at: 28 at its full-size copy).
    /// <para/>
    /// The trails (Task 9c) are held at it too, at every pixel a trail covers whole - its middle a quarter of a pixel or more from
    /// every edge of its ribbon's triangles, no other trail there: their pictures read between texels, the drops' dissolve worked
    /// into each texel, stay within it (GameParticlesTests.ATrailsPictureIsWithinTheWholeBoundBetweenTexels: at most 23 for the
    /// wind, 9 for the drops), and both ways draw a trail's pixel whole or not at all by its middle, as the game does (no edge
    /// softened). The pixels nearer an edge are where the two ways' rules for an edge through a pixel's middle may part - WPF's
    /// aliased fill leaves a pixel here and there on its triangles' shared edges - and are counted, not held
    /// (PlaceWeatherTests.TheProcessorDrawsTheTrailsAsTheCardDoes: 3 such pixels past the bound of the wind's 63,000).
    /// </summary>
    internal const double WholeOverBound = 32, WholeAddedBound = 32;

    /// <summary>
    /// How far WPF's drawing can be from the card's at any pixel a particle touches, its edges and particles thinner than a pixel
    /// included, in levels of the screen's bytes: 194. WPF lays the part of a pixel a particle covers on in the screen's bytes,
    /// c x the form's colour, and the card in linear light, srgb(c x light): the sRGB curve is steep near black, so a pixel covered
    /// a quarter by the brightest light is 73 levels fainter in WPF over nothing - and the two lay the cover up to
    /// <see cref="CoverSlack"/> apart, with all of <see cref="WholeOverBound"/>'s on top (worked out in
    /// GameParticlesTests.TheDrawingsBoundsAreWorkedOut, over every cover). No form of the blend changes it: WPF lays the cover on
    /// after it, on what it is given. Past most of the light a particle gives, it holds the drawing grossly only: no rain gives
    /// light past it, so it holds none of the rain's pixels at all, and the snow's only as its whole bound does
    /// (PlaceWeatherTests.AnyClassHeld, AnyClassCatches).
    /// </summary>
    internal const double CoverBound = 194;

    /// <summary>
    /// The closest form WPF can draw of the card's linear-light blend of a particle of alpha <paramref name="a"/> that gives the
    /// light <paramref name="lightR"/>.. (its picture's colour times its own, in linear light): over it (Alpha, Premultiplied), the
    /// card's srgb(lin(d) (1 - a) + light a); added (Additive), srgb(lin(d) + light a). Its colour (premultiplied, 0..1) is the
    /// card's over black, srgb(light a), exactly - nothing behind - and its Beta, how much of what is there it takes, the one that
    /// keeps it nearest the card's over every other d: for Additive the colour's own (Beta = colour: it never takes anything away,
    /// and white stays white, as added light leaves it), for Alpha the Beta whose furthest from the card's over all d is least
    /// (<see cref="OverBeta"/>, worked out for the colour's luma), never below the colour (WPF's colours are at most white).
    /// </summary>
    internal static (double Beta, double R, double G, double B) Form(ParticleBlend blend, double a, double lightR, double lightG, double lightB)
    {
        a = Math.Clamp(a, 0, 1);
        double r = Srgb(lightR * a), g = Srgb(lightG * a), b = Srgb(lightB * a);
        double most = Math.Max(r, Math.Max(g, b));
        if (blend == ParticleBlend.Additive) return (most, r, g, b);
        double luma = 0.2126 * lightR + 0.7152 * lightG + 0.0722 * lightB;
        return (Math.Min(1, Math.Max(most, OverBeta(a, luma))), r, g, b);
    }

    /// <summary>
    /// How many times finer than the copy it is made from WPF's picture of a particle is, each way (<see cref="LightTexels"/>): 1,
    /// one texel to one of the copy's. WPF reads the form's numbers between the texels of the picture it is given; the card reads
    /// the alpha between them and blends after. Measured over the held pictures' copies
    /// (GameParticlesTests.WhatWpfReadsBetweenTexelsIsWithinTheWholeBound), that is within the whole bounds at every copy as it is
    /// (22 levels at most). Finer was further, not nearer (at the rain's second copy 35 levels twice as fine, 29 four times): a
    /// finer picture's outermost texels lie past the middles of the copy's own, where the card's read stays flat at the copy's
    /// side and WPF still reads between them - with the rain's picture a few texels high, its steep top and bottom rows are there.
    /// </summary>
    internal const int Supersample = 1;

    /// <summary>
    /// A copy of a picture half the size each way (never under a texel), premultiplied BGRA: each texel the mean of the two by
    /// two it covers, rounded to a byte - as the card makes its copies (GpuPlaceScene.Keep's GenerateMips, rounding its own way:
    /// within <see cref="Resampling"/>) and the game's are made (a box filter, Unity's default).
    /// </summary>
    internal static (byte[] Px, int W, int H) HalfCopy(byte[] src, int sw, int sh)
    {
        int w = Math.Max(1, sw / 2), h = Math.Max(1, sh / 2);
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Min(sw - 1, 2 * x), x1 = Math.Min(sw - 1, 2 * x + 1), y0 = Math.Min(sh - 1, 2 * y), y1 = Math.Min(sh - 1, 2 * y + 1);
                for (int c = 0; c < 4; c++)
                {
                    int sum = src[(y0 * sw + x0) * 4 + c] + src[(y0 * sw + x1) * 4 + c] + src[(y1 * sw + x0) * 4 + c] + src[(y1 * sw + x1) * 4 + c];
                    px[(y * w + x) * 4 + c] = (byte)((sum + 2) / 4);
                }
            }
        return (px, w, h);
    }

    /// <summary>
    /// WPF's picture of a particle from a copy of its picture (<paramref name="copy"/>, <paramref name="w"/> x <paramref name="h"/>,
    /// premultiplied BGRA) at <paramref name="alpha"/> times the copy's own: <paramref name="supersample"/> times finer each way, each
    /// texel the form (<see cref="Form"/>) for the copy read between its four nearest texels at that texel's middle, as the card
    /// reads it, its own colour times the particle's light (<paramref name="lightR"/>..) in linear light - premultiplied BGRA, as WPF
    /// draws it over what is there. WPF reads it between texels in turn; finer, what it reads between them is nearer the form of what
    /// the card reads there (the card reads the alpha between texels and blends after; WPF reads the form's numbers between them).
    /// </summary>
    /// <param name="dissolve">A trail's dissolve (the inside drops', Task 9c): the alpha at each texel's middle its alpha there,
    /// the texel's u across the picture and the game's v up it (<see cref="GameParticleSystem.TrailDissolve.Alpha"/>) - the card
    /// works it out at each pixel.</param>
    internal static byte[] LightTexels(byte[] copy, int w, int h, ParticleBlend blend, double alpha, double lightR, double lightG, double lightB, int supersample,
                                       GameParticleSystem.TrailDissolve? dissolve = null)
    {
        int s = Math.Max(1, supersample), fw = w * s, fh = h * s;
        var px = new byte[fw * fh * 4];
        Span<double> texel = stackalloc double[4];
        for (int fy = 0; fy < fh; fy++)
            for (int fx = 0; fx < fw; fx++)
            {
                // The copy between its four nearest texels, at this texel's middle (held at the copy's sides, as the card's sampler is).
                double cx = (fx + 0.5) / s - 0.5, cy = (fy + 0.5) / s - 0.5;
                int x0 = (int)Math.Floor(cx), y0 = (int)Math.Floor(cy);
                double ax = cx - x0, ay = cy - y0;
                int xa = Math.Clamp(x0, 0, w - 1), xb = Math.Clamp(x0 + 1, 0, w - 1), ya = Math.Clamp(y0, 0, h - 1), yb = Math.Clamp(y0 + 1, 0, h - 1);
                for (int c = 0; c < 4; c++)
                {
                    double top = copy[(ya * w + xa) * 4 + c] * (1 - ax) + copy[(ya * w + xb) * 4 + c] * ax;
                    double bottom = copy[(yb * w + xa) * 4 + c] * (1 - ax) + copy[(yb * w + xb) * 4 + c] * ax;
                    texel[c] = top * (1 - ay) + bottom * ay;
                }
                double pa = texel[3];
                if (pa <= 0) continue;
                // Its own colour, straight, in linear light.
                double tb = Linear(Math.Min(1, texel[0] / pa)), tg = Linear(Math.Min(1, texel[1] / pa)), tr = Linear(Math.Min(1, texel[2] / pa));
                double at = pa / 255.0 * alpha;
                if (dissolve != null) at = dissolve.Alpha((fx + 0.5) / fw, 1 - (fy + 0.5) / fh, at);
                var (beta, r, g, b) = Form(blend, at, tr * lightR, tg * lightG, tb * lightB);
                int i = (fy * fw + fx) * 4;
                px[i] = ToByte(b); px[i + 1] = ToByte(g); px[i + 2] = ToByte(r); px[i + 3] = ToByte(beta);
            }
        return px;
    }

    /// <summary>
    /// WPF's picture of a procedural glow (the snow's, <see cref="GameParticleSystem.GlowSettings"/>), <paramref name="n"/> texels
    /// across, at a colour of alpha <paramref name="alpha"/> giving the light <paramref name="lightR"/>.. (times the glow's HDR
    /// multiplier): each texel the glow's alpha at its middle (the colour's alpha within it, as the program has it) in the form -
    /// premultiplied BGRA.
    /// </summary>
    internal static byte[] GlowTexels(GameParticleSystem.GlowSettings glow, ParticleBlend blend, double alpha, double lightR, double lightG, double lightB, int n)
    {
        var px = new byte[n * n * 4];
        double scale = glow.ColourScale;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double at = glow.Alpha((x + 0.5) / n * 2 - 1, (y + 0.5) / n * 2 - 1, alpha);
                var (beta, r, g, b) = Form(blend, at, lightR * scale, lightG * scale, lightB * scale);
                int i = (y * n + x) * 4;
                px[i] = ToByte(b); px[i + 1] = ToByte(g); px[i + 2] = ToByte(r); px[i + 3] = ToByte(beta);
            }
        return px;
    }

    private static byte ToByte(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);

    /// <summary>The sRGB curve, from linear light to the screen's bytes (0..1), held to 0..1.</summary>
    internal static double Srgb(double l)
    {
        l = Math.Clamp(l, 0, 1);
        return l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;
    }

    /// <summary>The sRGB curve, from the screen's bytes (0..1) to linear light.</summary>
    internal static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    /// <summary>Each byte of the screen's in linear light.</summary>
    internal static readonly double[] LinearBytes = MakeLinearBytes();

    private static double[] MakeLinearBytes()
    {
        var t = new double[256];
        for (int i = 0; i < 256; i++) t[i] = Linear(i / 255.0);
        return t;
    }

    // The over form's Beta, by the light in 256ths and the alpha in 1024ths: worked out the first time each is drawn.
    private static readonly ConcurrentDictionary<int, double[]> OverBetas = new();

    /// <summary>
    /// The Beta of the over form for alpha <paramref name="a"/> and light <paramref name="light"/> (one channel's): with its
    /// colour srgb(light a) - the card's over black - the one whose furthest from the card's srgb(lin(d) (1 - a) + light a),
    /// over every byte d of what is there, is least. That furthest is convex in Beta (the most of straight lines' distances),
    /// so a search by thirds finds it.
    /// </summary>
    private static double OverBeta(double a, double light)
    {
        int ka = (int)Math.Round(Math.Clamp(a, 0, 1) * 1024), kl = (int)Math.Round(Math.Clamp(light, 0, 1) * 256);
        var table = OverBetas.GetOrAdd(kl, _ =>
        {
            var t = new double[1025];
            Array.Fill(t, double.NaN);
            return t;
        });
        double known = table[ka];
        if (!double.IsNaN(known)) return known;
        double alpha = ka / 1024.0, l = kl / 256.0;
        double colour = Srgb(l * alpha);
        Span<double> rest = stackalloc double[256];
        for (int d = 0; d < 256; d++) rest[d] = Srgb(LinearBytes[d] * (1 - alpha) + l * alpha) - colour;
        // The slope 1 - Beta, between 0 (Beta 1) and 1 - colour (Beta the colour).
        double lo = 0, hi = Math.Max(0, 1 - colour);
        static double Furthest(double slope, Span<double> r)
        {
            double most = 0;
            for (int d = 0; d < 256; d++) most = Math.Max(most, Math.Abs(r[d] - d / 255.0 * slope));
            return most;
        }
        for (int i = 0; i < 60; i++)
        {
            double m1 = lo + (hi - lo) / 3, m2 = hi - (hi - lo) / 3;
            if (Furthest(m1, rest) <= Furthest(m2, rest)) hi = m2; else lo = m1;
        }
        return table[ka] = 1 - (lo + hi) / 2;
    }
}
