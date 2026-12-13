using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using SMSModForge.Rendering;
using SMSModForge.Rendering.Gpu;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The weather's trails drawn as the game draws them (Task 9c: the wind's sweeps and the inside rain's drops, their meshes and the
/// drops' program measured in the game), both ways, and the flares stepping around the weather's particles as the game's do.
/// Every check measures the drawn picture, with a control that comes out the other way.
/// </summary>
public sealed partial class PlaceWeatherTests
{
    private const int CanvasW = 1920, CanvasH = 1080;

    /// <summary>The ribbons a layer gives the card now (its vertices, PlaceFrame.RibbonStride floats each: canvas x, y, u, the
    /// picture's y, colour, alpha).</summary>
    private static List<float[]> RibbonsOf(PlacePreview.GameParticleLayer layer)
    {
        var f = new PlaceFrame();
        layer.Describe(f);
        var list = new List<float[]>();
        for (int i = 0; i < f.Count; i++)
        {
            ref readonly var item = ref f.Items[i];
            if (item.Kind != PlaceItemKind.Ribbon) continue;
            var v = new float[item.RibbonCount * PlaceFrame.RibbonStride];
            Array.Copy(f.Ribbons, item.RibbonStart * PlaceFrame.RibbonStride, v, 0, v.Length);
            list.Add(v);
        }
        return list;
    }

    /// <summary>Where ribbons lie on the canvas's pixels (a pixel's middle inside one of a ribbon's triangles, as the card and the
    /// game rasterize - neither softens a trail's edge): how many ribbons cover each, its u along the ribbon it is in worked out from
    /// the ribbon's own shape (the length from its head, whatever u its vertices carry), whether its middle is a quarter of a pixel
    /// or more from every edge of the ribbon's triangles - its sides, its ends and where its triangles meet - and only one ribbon
    /// covers it (whole), and whether it is within a pixel of one.</summary>
    private sealed class RibbonCover
    {
        public readonly int[] Count = new int[CanvasW * CanvasH];
        public readonly float[] U = new float[CanvasW * CanvasH];
        public readonly float[] Margin = Enumerable.Repeat(float.MaxValue, CanvasW * CanvasH).ToArray();
        public readonly bool[] Near = new bool[CanvasW * CanvasH];
        public readonly int[] Ribbon = new int[CanvasW * CanvasH];
        public bool Whole(int i) => Count[i] == 1 && Margin[i] >= 0.25f;
    }

    private static RibbonCover Cover(IEnumerable<float[]> ribbons)
    {
        var c = new RibbonCover();
        const int S = PlaceFrame.RibbonStride;
        int index = 0;
        foreach (var v in ribbons)
        {
            index++;
            int pairs = v.Length / S / 2;
            if (pairs < 2) continue;
            Point P(int k) => new(v[k * S], v[k * S + 1]);
            // u from the head by the length along the middle.
            var along = new double[pairs];
            for (int i = 1; i < pairs; i++)
            {
                var a = P(2 * i - 2) + (P(2 * i - 1) - P(2 * i - 2)) / 2;
                var b = P(2 * i) + (P(2 * i + 1) - P(2 * i)) / 2;
                along[i] = along[i - 1] + (b - a).Length;
            }
            double total = Math.Max(1e-9, along[^1]);
            var seen = new HashSet<int>();
            for (int i = 0; i + 1 < pairs; i++)
            {
                double u0 = along[i] / total, u1 = along[i + 1] / total;
                Point a0 = P(2 * i), b0 = P(2 * i + 1), a1 = P(2 * i + 2), b1 = P(2 * i + 3);
                // The two triangles of the segment and every edge of each: the ribbon's sides and ends, and the edges its triangles
                // share (where two triangles meet, each way's rule for the pixels whose middles lie on the edge is its own).
                var sides1 = new List<(Point, Point)> { (a0, a1), (a0, b0), (b0, a1) };
                var sides2 = new List<(Point, Point)> { (b0, b1), (a1, b1), (b0, a1) };
                Fill(c, seen, a0, b0, a1, u0, u0, u1, sides1);
                Fill(c, seen, b0, a1, b1, u0, u1, u1, sides2);
            }
            foreach (int i in seen) { c.Count[i]++; c.Ribbon[i] = index; }
        }
        // Within a pixel of a ribbon.
        for (int y = 0; y < CanvasH; y++)
            for (int x = 0; x < CanvasW; x++)
            {
                if (c.Count[y * CanvasW + x] == 0) continue;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx >= 0 && yy >= 0 && xx < CanvasW && yy < CanvasH) c.Near[yy * CanvasW + xx] = true;
                    }
            }
        return c;
    }

    private static void Fill(RibbonCover c, HashSet<int> seen, Point p0, Point p1, Point p2, double u0, double u1, double u2, List<(Point A, Point B)> sides)
    {
        double area = (p1.X - p0.X) * (p2.Y - p0.Y) - (p2.X - p0.X) * (p1.Y - p0.Y);
        if (Math.Abs(area) < 1e-9) return;
        int x0 = Math.Max(0, (int)Math.Floor(Math.Min(p0.X, Math.Min(p1.X, p2.X)))), x1 = Math.Min(CanvasW - 1, (int)Math.Ceiling(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
        int y0 = Math.Max(0, (int)Math.Floor(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y)))), y1 = Math.Min(CanvasH - 1, (int)Math.Ceiling(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                double px = x + 0.5, py = y + 0.5;
                double w0 = ((p1.X - px) * (p2.Y - py) - (p2.X - px) * (p1.Y - py)) / area;
                double w1 = ((p2.X - px) * (p0.Y - py) - (p0.X - px) * (p2.Y - py)) / area;
                double w2 = 1 - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                int i = y * CanvasW + x;
                seen.Add(i);
                c.U[i] = (float)(w0 * u0 + w1 * u1 + w2 * u2);
                foreach (var (a, b) in sides)
                {
                    var e = b - a;
                    double len = e.Length;
                    if (len < 1e-9) continue;
                    double d = Math.Abs(e.X * (py - a.Y) - e.Y * (px - a.X)) / len;
                    if (d < c.Margin[i]) c.Margin[i] = (float)d;
                }
            }
    }

    /// <summary>The scene with only <paramref name="keep"/> of the weather's layers shown, drawn by <paramref name="draw"/>.</summary>
    private static byte[] Only(PlacePreview p, PlacePreview.GameParticleLayer keep, Func<PlacePreview, byte[]> draw)
    {
        var hidden = p.WeatherLayers.Where(l => l != keep && l.Visibility == Visibility.Visible).ToList();
        foreach (var l in hidden) l.Visibility = Visibility.Collapsed;
        try
        {
            WindowHarness.Pump();
            return draw(p);
        }
        finally
        {
            foreach (var l in hidden) l.Visibility = Visibility.Visible;
            WindowHarness.Pump();
        }
    }

    /// <summary>A moment from 3 s on at which <paramref name="ok"/> holds of the layer's ribbons (drawn at that moment).</summary>
    private static double MomentWith(PlacePreview p, PlacePreview.GameParticleLayer layer, Func<List<float[]>, bool> ok, string what)
    {
        for (double t = 3; t <= 15; t += 0.25)
        {
            At(p, t);
            if (ok(RibbonsOf(layer))) return t;
        }
        throw new Xunit.Sdk.XunitException("in twelve seconds " + what);
    }

    private static bool OnScreen(float[] v, double left = 0, double right = CanvasW)
    {
        for (int k = 0; k < v.Length; k += PlaceFrame.RibbonStride)
            if (v[k] >= left && v[k] < right && v[k + 1] >= 0 && v[k + 1] < CanvasH) return true;
        return false;
    }

    /// <summary>
    /// The wind draws its trails (Task 9c; its own squares draw nothing: TheWindDrawsNoSquares): at a moment with a sweep on the
    /// screen, the pixels its layer changes - on the card and in WPF, against the scene without it - are its ribbons' (99% or more
    /// of them within a pixel of where its ribbons lie), and there are hundreds. Control: its trails off, the wind changes nothing at
    /// all (its particles draw nothing of themselves).
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheWindDrawsItsTrails(string look) => InRoom(look, r =>
    {
        var p = r.Preview;
        r.PressTo(PreviewWeather.Snow);
        var wind = p.WeatherLayers.Single(l => l.System.Id == "windOutside");
        double at = MomentWith(p, wind, rb => rb.Any(v => OnScreen(v)), "the wind had no sweep on the screen");
        var cover = Cover(RibbonsOf(wind));
        // The look stays described (the card draws the scene from its list): the trails are ribbons in it.
        var described = p.DescribeNowForTests(forCard: true);
        Assert.True(described != null, "with the wind's trails the scene can no longer be described");
        int ribbons = Enumerable.Range(0, described!.Count).Count(i => described.Items[i].Kind == PlaceItemKind.Ribbon);
        Assert.True(ribbons > 0, "the described scene has none of the wind's ribbons");
        foreach (var (way, draw) in new (string, Func<PlacePreview, byte[]>)[] { ("card", q => Card(q)), ("WPF", q => Wpf(q)) })
        {
            var with = draw(p);
            var without = Without(p, wind, draw);
            int changed = 0, inside = 0;
            for (int i = 0; i < CanvasW * CanvasH; i++)
            {
                int o = i * 4;
                if (Math.Abs(with[o] - without[o]) <= 2 && Math.Abs(with[o + 1] - without[o + 1]) <= 2 && Math.Abs(with[o + 2] - without[o + 2]) <= 2) continue;
                changed++;
                if (cover.Near[i]) inside++;
            }
            _out.WriteLine($"{look}, {way}: at {at:F2} s the wind's {wind.TrailCount} trails changed {changed} pixels, {inside} of them within a pixel of its ribbons");
            Assert.True(changed > 300, $"{way}: the wind changed only {changed} pixels");
            Assert.True(inside >= changed * 0.99, $"{way}: {changed - inside} of the {changed} pixels the wind changed are not its ribbons'");
        }
        // Control: its trails off.
        PlacePreview.DrawTrails = false;
        try
        {
            At(p, at);
            int card = DifferingBytes(Card(p), Without(p, wind, q => Card(q)));
            int wpf = DifferingBytes(Wpf(p), Without(p, wind, q => Wpf(q)));
            _out.WriteLine($"{look}: control, its trails off: {card} bytes of the card's picture and {wpf} of WPF's differ without it");
            Assert.Equal(0, card);
            Assert.Equal(0, wpf);
        }
        finally { PlacePreview.DrawTrails = true; At(p, at); }
    });

    /// <summary>
    /// A trail lies along where its particle was (Task 9c, the game's mesh: its head at the particle, its points where the particle
    /// was): in the card's picture, where each live sweep of the wind's particle was from 0.05 to 0.6 s before (found by its birth,
    /// the trail's tail) the wind has brightened the scene - and where it will be as long after, not. Control: the trail laid ahead
    /// of its particle (mirrored through its head) fails the check.
    /// </summary>
    [Fact]
    public void ATrailLiesAlongWhereItsParticleWas() => InRoom("Light", r =>
    {
        var p = r.Preview;
        r.PressTo(PreviewWeather.Snow);
        var wind = p.WeatherLayers.Single(l => l.System.Id == "windOutside");
        var s = wind.System;
        var now = new List<GameParticle>();
        bool Long(GameParticle q) => q.A > 0 && q.Trail is { Count: > 4 } && (q.Trail[0] - q.Trail[^1]).Length > 6;
        double at = MomentWith(p, wind, _ =>
        {
            GameParticles.At(s, p.AmbientStep, wind.Seed, now);
            var origin = wind.DrawnOrigin;
            double ppu = p.ParticlePpu(s);
            bool OnScreenAt(Point q)
            {
                double x = origin.X + ppu * q.X, y = origin.Y - ppu * q.Y;
                return x > 200 && x < CanvasW - 200 && y > 100 && y < CanvasH - 100;
            }
            // Its head near the screen's middle across: where it was and where it will be, half a second either way (10 units, a
            // thousand pixels), on the screen too.
            return now.Any(q => Long(q) && OnScreenAt(q.Trail![0]) && Math.Abs(origin.X + ppu * q.Trail![0].X - CanvasW / 2.0) < 200);
        }, "no wind sweep had come out far over the screen");
        (double Past, double Ahead, int Points) Measure()
        {
            At(p, at);
            var with = Card(p);
            var without = Without(p, wind, q => Card(q));
            int brightened = 0;
            for (int k = 1; k < with.Length; k += 4) if (with[k] - without[k] > 2) brightened++;
            bool Bright(Point c)
            {
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = (int)Math.Floor(c.X) + dx, y = (int)Math.Floor(c.Y) + dy;
                        if (x < 0 || y < 0 || x >= CanvasW || y >= CanvasH) continue;
                        int o = (y * CanvasW + x) * 4 + 1;
                        if (with[o] - without[o] > 2) return true;
                    }
                return false;
            }
            var origin = wind.DrawnOrigin;
            double ppu = p.ParticlePpu(s);
            Point Canvas(GameParticle q) => new(origin.X + ppu * q.X, origin.Y - ppu * q.Y);
            GameParticles.At(s, p.AmbientStep, wind.Seed, now);
            var sweeps = now.Where(Long).Select(q => q.Trail![^1]).ToList();
            int past = 0, pastOn = 0, ahead = 0, aheadOn = 0;
            var then = new List<GameParticle>();
            foreach (var birth in sweeps)
                foreach (double d in Enumerable.Range(2, 23).Select(k => k * 0.025))
                    foreach (int sign in new[] { -1, 1 })
                    {
                        GameParticles.At(s, p.AmbientStep + sign * d, wind.Seed, then);
                        var same = then.FirstOrDefault(q => q.A > 0 && q.Trail is { Count: > 0 } && (q.Trail[^1] - birth).Length < 1e-6);
                        if (same.Trail == null) continue;
                        var c = Canvas(same);
                        if (c.X < 2 || c.Y < 2 || c.X > CanvasW - 2 || c.Y > CanvasH - 2) continue;
                        if (sign < 0) { past++; if (Bright(c)) pastOn++; }
                        else { ahead++; if (Bright(c)) aheadOn++; }
                    }
            _out.WriteLine($"  {brightened} pixels the wind brightens; {past} places where they were, {pastOn} brightened; {ahead} where they will be, {aheadOn} brightened");
            return (past > 0 ? (double)pastOn / past : 0, ahead > 0 ? (double)aheadOn / ahead : 0, Math.Min(past, ahead));
        }
        var game = Measure();
        _out.WriteLine($"at {at:F2} s: where the sweeps' particles were, {game.Past:P0} of {game.Points} places brightened; where they will be, {game.Ahead:P0}");
        Assert.True(game.Points >= 6, $"only {game.Points} places (where they were, or will be) on the screen to look at");
        Assert.True(game.Past >= 0.9, $"only {game.Past:P0} of where the particles were is on their trails");
        Assert.True(game.Ahead <= 0.2, $"{game.Ahead:P0} of where the particles will be is drawn already");
        PlacePreview.TrailsAheadForTests = true;
        try
        {
            var ahead = Measure();
            _out.WriteLine($"control, the trails laid ahead: where the particles were {ahead.Past:P0} brightened, where they will be {ahead.Ahead:P0}");
            Assert.True(ahead.Past < 0.5, $"control: the trails laid ahead of their particles still cover {ahead.Past:P0} of where they were - the check sees nothing");
        }
        finally { PlacePreview.TrailsAheadForTests = false; At(p, at); }
    });

    /// <summary>What the drops' trails darken (the card against the scene without them): its pixels counted by their u along their
    /// own ribbon from its head (the ribbon's shape, not the u it carries), the darkened among the pixels one ribbon covers whole.</summary>
    private (int Darkened, int Brightened, int NearHead, int InBand, double Deepest, double Deep, int Whole) DropsDrawn(PlacePreview p, PlacePreview.GameParticleLayer drops)
    {
        var with = Card(p);
        var without = Without(p, drops, q => Card(q));
        var cover = Cover(RibbonsOf(drops));
        int darkened = 0, brightened = 0, nearHead = 0, inBand = 0, whole = 0;
        var ratios = new List<double>();
        for (int i = 0; i < CanvasW * CanvasH; i++)
        {
            int o = i * 4;
            int dg = with[o + 1] - without[o + 1];
            if (with[o] - without[o] > 1 || dg > 1 || with[o + 2] - without[o + 2] > 1) brightened++;
            if (dg < -1)
            {
                darkened++;
                if (cover.Count[i] == 1 && cover.U[i] < 0.44) nearHead++;
                if (cover.Count[i] == 1 && cover.U[i] >= 0.5 && cover.U[i] <= 0.9) inBand++;
            }
            if (cover.Whole(i) && without[o + 1] > 140)
            {
                whole++;
                ratios.Add(Lin(with[o + 1]) / Lin(without[o + 1]));
            }
        }
        ratios.Sort();
        double deepest = ratios.Count > 0 ? ratios[0] : 1, deep = ratios.Count > 20 ? ratios[ratios.Count / 20] : 1;
        return (darkened, brightened, nearHead, inBand, deepest, deep, whole);
    }

    /// <summary>
    /// A trail's picture runs along it as the game's does (Task 9c: u 0 at the head, the particle, 1 at the tail - the error of u
    /// against the length along it 3e-6 on every wind sweep): the inside drops' trails, against grey through Glass's window, darken
    /// nothing nearer their head than u 0.44 (the game: none nearer than 0.45, its dissolve's band starting at 1/2.1) and darken
    /// their band from 0.5 to 0.9. Control: the picture run from the tail (u 1 at the head) darkens the head's part.
    /// </summary>
    [Fact]
    public void ATrailsPictureRunsAsTheGamesDoes() => InRoom("Light", r =>
    {
        var p = r.Preview;
        r.Show("glass");
        r.PressTo(PreviewWeather.Rain);
        var drops = p.WeatherLayers.Single(l => l.System.Id == "rainInsideDrops");
        At(p, 3);
        var game = DropsDrawn(p, drops);
        _out.WriteLine($"the drops' trails: {game.Darkened} pixels darkened, {game.NearHead} of them nearer their head than u 0.44, {game.InBand} in u 0.5 to 0.9");
        Assert.True(game.InBand > 100, $"the drops darken only {game.InBand} pixels of their band");
        Assert.Equal(0, game.NearHead);
        PlacePreview.TrailsUFromTailForTests = true;
        try
        {
            At(p, 3);
            var flipped = DropsDrawn(p, drops);
            _out.WriteLine($"control, u run from the tail: {flipped.NearHead} darkened nearer the head than u 0.44");
            Assert.True(flipped.NearHead > 50, $"control: the picture run from the tail darkens only {flipped.NearHead} pixels at the head - the check sees nothing");
        }
        finally { PlacePreview.TrailsUFromTailForTests = false; At(p, 3); }
    });

    /// <summary>
    /// The inside drops' trails are the game's colour (Task 9c, measured in the game's own frame: they only darken - 0 of 28,556
    /// pixels brighter - by at most their vertex colour's alpha, 19/255, and only in their dissolve's band, none nearer their head
    /// than u 0.45): against grey through Glass's window, on the card, no pixel brighter; where one trail covers a pixel whole,
    /// it is darkened (in linear light) to no less than 1 - 19/255 of it (a level's slack), and the twentieth deepest is a
    /// darkening as the game's (its median 0.967); nothing darkened nearer the head than u 0.44. Controls: without the program's
    /// lighting (its HDR multiplier of 6 alone) they brighten; without the dissolve they darken their heads.
    /// </summary>
    [Fact]
    public void TheDropsTrailIsTheGamesColour() => InRoom("Light", r =>
    {
        var p = r.Preview;
        r.Show("glass");
        r.PressTo(PreviewWeather.Rain);
        var drops = p.WeatherLayers.Single(l => l.System.Id == "rainInsideDrops");
        At(p, 3);
        var game = DropsDrawn(p, drops);
        double floor = 1 - 19 / 255.0 - 1.5 / 255;
        _out.WriteLine($"the drops: {game.Darkened} darkened, {game.Brightened} brightened; where one covers a pixel whole ({game.Whole}), the deepest {game.Deepest:F4} (floor {floor:F4}), the twentieth deepest {game.Deep:F4}; {game.NearHead} darkened nearer the head than u 0.44");
        Assert.True(game.Darkened > 300, $"the drops darken only {game.Darkened} pixels");
        Assert.Equal(0, game.Brightened);
        Assert.True(game.Deepest >= floor, $"a drop's trail darkens a pixel to {game.Deepest:F4}, past its alpha of 19/255");
        Assert.True(game.Deep <= 0.98, $"the drops' deepest twentieth darkens to {game.Deep:F4} only");
        Assert.Equal(0, game.NearHead);
        PlacePreview.TrailLightingOffForTests = true;
        try
        {
            At(p, 3);
            var lit = DropsDrawn(p, drops);
            _out.WriteLine($"control, without the lighting: {lit.Brightened} brightened");
            Assert.True(lit.Brightened > 100, $"control: without its lighting the drops brighten only {lit.Brightened} pixels - the check sees nothing");
        }
        finally { PlacePreview.TrailLightingOffForTests = false; }
        PlacePreview.TrailDissolveOffForTests = true;
        try
        {
            At(p, 3);
            var whole = DropsDrawn(p, drops);
            _out.WriteLine($"control, without the dissolve: {whole.NearHead} darkened nearer the head than u 0.44");
            Assert.True(whole.NearHead > 50, $"control: without the dissolve the drops darken only {whole.NearHead} pixels at their heads - the check sees nothing");
        }
        finally { PlacePreview.TrailDissolveOffForTests = false; At(p, 3); }
    });

    /// <summary>
    /// WPF draws the trails as the card does (Task 9c; the processor's look takes WPF's drawing), within the whole bound
    /// (WpfParticleForm.WholeOverBound, 32 levels: the form's own distance with its alpha's steps and the copies' resampling - and,
    /// for the trails' pictures with the drops' dissolve worked into their texels, GameParticlesTests.ATrailsPictureIsWithinTheWhole-
    /// BoundBetweenTexels: at most 23) at every pixel a trail covers whole - its middle a quarter of a pixel or more inside one ribbon,
    /// no other there: both ways draw a trail's pixel whole or not at all by its middle, as the game does, so the pixels nearer its
    /// edges are where the two ways' rules for an edge through a pixel's middle may part, and are counted, not held. The wind over
    /// Night's dark half, the drops against Glass's grey; the trail's layer alone shown. Control on the same measure: WPF's own over
    /// (its colour's bytes at its alpha) is past the bound on the wind.
    /// </summary>
    [Theory, MemberData(nameof(Looks))]
    public void TheProcessorDrawsTheTrailsAsTheCardDoes(string look) => InRoom(look, r =>
    {
        var p = r.Preview;
        (int Worst, int Whole, int EdgesApart) Hold(PlacePreview.GameParticleLayer layer)
        {
            var card = Only(p, layer, q => Card(q));
            var wpf = Only(p, layer, q => Wpf(q));
            var cover = Cover(RibbonsOf(layer));
            int worst = 0, whole = 0, edges = 0;
            for (int i = 0; i < CanvasW * CanvasH; i++)
            {
                if (!cover.Near[i]) continue;
                int o = i * 4, d = 0;
                for (int c = 0; c < 3; c++) d = Math.Max(d, Math.Abs(card[o + c] - wpf[o + c]));
                if (cover.Whole(i)) { whole++; worst = Math.Max(worst, d); }
                else if (d > WpfParticleForm.WholeOverBound) edges++;
            }
            return (worst, whole, edges);
        }
        r.Show("night");
        r.PressTo(PreviewWeather.Snow);
        var wind = p.WeatherLayers.Single(l => l.System.Id == "windOutside");
        MomentWith(p, wind, rb => rb.Any(v => OnScreen(v, 0, 900)), "the wind had no sweep over Night's dark half");
        var w = Hold(wind);
        _out.WriteLine($"{look}, the wind over Night: {w.Whole} pixels covered whole, at most {w.Worst} levels apart (bound {WpfParticleForm.WholeOverBound}); {w.EdgesApart} nearer its edges past it");
        PlacePreview.PlainWpfBlendForTests = true;
        int control;
        try { control = Hold(wind).Worst; }
        finally { PlacePreview.PlainWpfBlendForTests = false; WindowHarness.Pump(); }
        _out.WriteLine($"{look}, control: WPF's own over on the wind, at most {control} levels apart where covered whole");
        r.PressTo(PreviewWeather.Clear);
        r.Show("glass");
        r.PressTo(PreviewWeather.Rain);
        var drops = p.WeatherLayers.Single(l => l.System.Id == "rainInsideDrops");
        At(p, 3);
        var d = Hold(drops);
        _out.WriteLine($"{look}, the drops through Glass: {d.Whole} pixels covered whole, at most {d.Worst} levels apart; {d.EdgesApart} nearer its edges past the bound");
        Assert.True(w.Whole > 500 && d.Whole > 100, $"too few pixels covered whole to hold ({w.Whole} wind, {d.Whole} drops)");
        Assert.True(control > WpfParticleForm.WholeOverBound, $"control: WPF's own over is within the bound too ({control} levels) - the measure sees nothing");
        Assert.True(w.Worst <= WpfParticleForm.WholeOverBound, $"the wind: WPF is {w.Worst} levels from the card where its trail covers a pixel whole");
        Assert.True(d.Worst <= WpfParticleForm.WholeOverBound, $"the drops: WPF is {d.Worst} levels from the card where a trail covers a pixel whole");
    });

    /// <summary>
    /// The flares step around the weather as the game's do (Task 8's finding, Task 9c: under every weather's Volume the flares'
    /// threshold is p17_ps_20638, which leaves out every pixel Beautify's picture of the Default and UI layers - the game's
    /// particles alone, over black - has 0.01 or more): over Dusk's dark, under the snow, the light streaks the look's flares add
    /// (the look with the flares against without them, Bloom on, Colour off) come to nearly nothing, on the card and on the
    /// processor - the only bright pixels are the weather's own. Control: the same scene with the flares' layer left in (the
    /// clear Volume's program) streaks from its flakes; and with the weather off, nothing is bright to streak.
    /// </summary>
    [Fact]
    public void TheFlaresStepAroundTheWeather() => InRoom("Light", r =>
    {
        var p = r.Preview;
        r.Show("dusk");
        r.PressTo(PreviewWeather.Snow);
        var weather = GamePost.Settings.ForWeather("Outside", "Snow")!;
        At(p, 3);
        var withFlares = new BackdropRender.PostParts(true, true, false, weather);
        var noFlares = new BackdropRender.PostParts(true, false, false, weather);
        long Streaks(Func<BackdropRender.PostParts, byte[]?> draw)
        {
            var f = draw(withFlares) ?? throw new Xunit.Sdk.XunitException("nothing drawn");
            var b = draw(noFlares)!;
            long sum = 0;
            for (int i = 1; i < f.Length; i += 4) sum += Math.Max(0, f[i] - b[i]);
            return sum;
        }
        foreach (var (way, draw) in new (string, Func<BackdropRender.PostParts, byte[]?>)[]
                 {
                     ("card", parts => p.RenderStillOnCard(look: true, lights: false, parts: parts)),
                     ("processor", parts => p.RenderStill(look: true, lights: false, parts: parts)),
                 })
        {
            long game = Streaks(draw);
            GpuPlaceScene.FlaresLayerOffForTests = true;
            long left;
            try { left = Streaks(draw); }
            finally { GpuPlaceScene.FlaresLayerOffForTests = false; }
            _out.WriteLine($"{way}: the flares' streaks under the snow {game} (green levels summed); with the flares' layer left in, {left}");
            Assert.True(left > 20000, $"control, {way}: with the layer left in the flakes streak only {left} - the check sees nothing");
            Assert.True(game <= left / 20, $"{way}: the flares streak {game} under the snow, {(double)game / left:P1} of their streaks with the layer left in");
        }
        r.PressTo(PreviewWeather.Clear);
        At(p, 3);
        long clear = Streaks(parts => p.RenderStillOnCard(look: true, lights: false, parts: parts));
        _out.WriteLine($"control, no weather: the flares streak {clear}");
    });
}
