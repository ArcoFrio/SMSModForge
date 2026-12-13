using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using SMSModForge.Rendering;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>The weather's trails as the game draws them (Task 9c): where their points are laid, their program's dissolve and
/// colour, WPF's pictures of them against the card's.</summary>
public sealed partial class GameParticlesTests
{
    /// <summary>
    /// A trail's points are laid forward from the particle's birth and stay where they were laid, as the game's do (Task 9c:
    /// a wind sweep's and a drop's vertices moved 0 from one frame to the next, at the median and the 90th percentile): every
    /// point of a trail but its head and tail is where the particle was at a fixed age of its life (a multiple of the system's
    /// TrailStep), and is there again, to the bit, a sixtieth of a second later - for a made-up system and for the game's wind.
    /// Controls: the particle's places between those ages are none of the trail's points (a trail resampled at other ages would
    /// fail the check), and the head and the tail move.
    /// </summary>
    [Fact]
    public void ATrailsPointsStayWhereTheyWereLaid()
    {
        var d = Describe(speed: 1, gravityMod: 1, modules: Trails(0.5));   // born at 8 (one every 4 s, 4 s each); its trail 2 s
        var s = GameParticleSystem.From(d);
        double step = s.TrailStep, t0 = 10.2, t1 = 10.2 + 1 / 60.0;
        var now = At(d, t0)[0];
        var trail = now.Trail!.ToList();
        var later = At(d, t1)[0].Trail!.ToList();
        Assert.True(trail.Count > 20, $"a trail of {trail.Count} points");
        double tailAge = t1 - 8 - 2;
        int kept = 0, laidAt = 0;
        for (int i = 1; i < trail.Count - 1; i++)
        {
            // Where it was at each grid age: the point is one of them.
            int j = (int)Math.Round((trail[i].X - At(d, 8)[0].X) / step);   // it goes right at 1 a second: x tells its age
            var then = At(d, 8 + j * step)[0];
            if (then.X == trail[i].X && then.Y == trail[i].Y) laidAt++;
            if (j * step > tailAge && later.Contains(trail[i])) kept++;
        }
        int inner = trail.Count - 2, stillIn = Enumerable.Range(1, trail.Count - 2).Count(i => (trail[i].X - At(d, 8)[0].X) > tailAge + 1e-9);
        _out.WriteLine($"made up: {inner} points inside the trail, {laidAt} where the particle was at a grid age; {kept} of the {stillIn} still within it there again 1/60 s later");
        Assert.Equal(inner, laidAt);
        Assert.Equal(stillIn, kept);
        // Controls: half a step off the grid, none of its places is a point of the trail; the ends move.
        int between = 0;
        for (int j = 0; j < 30; j++)
        {
            var p = At(d, 8 + 0.3 + (j + 0.5) * step)[0];
            if (trail.Contains(new Point(p.X, p.Y))) between++;
        }
        Assert.Equal(0, between);
        Assert.NotEqual(trail[0], later[0]);
        Assert.NotEqual(trail[^1], later[^1]);

        // The game's wind: each sweep's points but its ends are there again a sixtieth of a second later (those still within it).
        var wind = GameParticleSystem.Vanilla("windOutside");
        var a = new List<GameParticle>();
        var b = new List<GameParticle>();
        int sweeps = 0, points = 0, again = 0;
        for (double t = 3; t < 13; t += 0.5)
        {
            GameParticles.At(wind, t, 7, a);
            var first = a.Where(p => p.Trail != null && p.Trail.Count > 6).Select(p => p.Trail!.ToList()).ToList();
            GameParticles.At(wind, t + 1 / 60.0, 7, b);
            var second = b.Where(p => p.Trail != null).Select(p => new HashSet<Point>(p.Trail!)).ToList();
            foreach (var tr in first)
            {
                // The sweep it is a sixtieth later: the one that has most of its points (its tail may have passed some).
                var match = second.OrderByDescending(h => tr.Count(h.Contains)).FirstOrDefault();
                if (match == null) continue;
                sweeps++;
                // Its points but the head and the last two (the tail, and the point the tail may pass in a sixtieth).
                for (int i = 1; i < tr.Count - 2; i++) { points++; if (match.Contains(tr[i])) again++; }
            }
        }
        _out.WriteLine($"the wind: {sweeps} sweeps, {again} of {points} of their points there again 1/60 s later");
        Assert.True(sweeps >= 5 && points > 200, $"the wind had only {sweeps} sweeps ({points} points) to look at");
        Assert.Equal(points, again);
    }

    /// <summary>
    /// A frame of trails allocates almost nothing once warm, as the rain's does (Task 7's bound, 1 KB for the whole frame): the
    /// inside drops' 600 trails and the wind's sweeps, their points laid in the kept buffers - and their ribbons laid out for the
    /// drawers (TrailRibbon.Build into a kept list). Control: the frame is all trails (the drops have points to lay), so a buffer
    /// made per trail would show.
    /// </summary>
    [Fact]
    public void AFrameOfTrailsAllocatesLittle()
    {
        foreach (var id in new[] { "rainInsideDrops", "windOutside" })
        {
            var s = GameParticleSystem.Vanilla(id);
            var into = new List<GameParticle>(4096);
            var ribbon = new List<TrailRibbon.Vertex>(4096);
            int Ribbons()
            {
                int n = 0;
                foreach (var p in into)
                    if (p.Trail != null && TrailRibbon.Build(s.Trails!, p.Trail, 960, 540, 100, System.Windows.Media.Matrix.Identity, p.TrailWidth, p.TrailR, p.TrailG, p.TrailB, p.TrailA, ribbon) > 0) n++;
                return n;
            }
            GameParticles.At(s, 4.0, 3, into); Ribbons();        // warm: JIT, the system's tables, the buffers
            GameParticles.At(s, 4.0167, 3, into); Ribbons();
            long before = GC.GetAllocatedBytesForCurrentThread();
            int count = GameParticles.At(s, 4.0333, 3, into);
            long player = GC.GetAllocatedBytesForCurrentThread() - before;
            int trails = into.Count(p => p.Trail != null && p.Trail.Count > 1);
            before = GC.GetAllocatedBytesForCurrentThread();
            int laidOut = Ribbons();
            long drawing = GC.GetAllocatedBytesForCurrentThread() - before;
            _out.WriteLine($"{id}: a warm frame of {count} particles, {trails} with trails ({into.Sum(p => p.Trail?.Count ?? 0)} points): the player {player} bytes; {laidOut} ribbons laid out, {drawing} bytes");
            Assert.True(trails > (id == "windOutside" ? 1 : 300), $"{id}: only {trails} trails to measure");
            Assert.True(player < 1024, $"{id}: a frame of {trails} trails allocated {player} bytes");
            Assert.True(drawing < 1024, $"{id}: laying out {laidOut} ribbons allocated {drawing} bytes");
        }
    }

    /// <summary>The u along the inside drops' trail from which the game draws it: the dissolve's edge, where its amount (TEXCOORD1.x, the
    /// trail's own u) times 1 + 2 x 0.05, less 0.05, passes 1 - u - 0.05 - at u = 1 / 2.1. Measured in the game's frame (Task 9c):
    /// not one of the drops' trail pixels nearer the head than u 0.45 darkened (0 of 16,000 in the capture's u 0 to 0.4), the first
    /// at 0.48 to 0.50 on every trail.</summary>
    internal const double DropsBandStart = 1 / 2.1;

    /// <summary>
    /// The inside drops' trail program (the Ubershader's Universal2D pass, p1_ps_71 read from the game) as the game draws it: its
    /// dissolve leaves the band from u 1/2.1 to (1 + v) / 2.1 of each trail (TEXCOORD1 read as the trail's own uv: measured,
    /// correlation 0.92 against the game's frame), nothing nearer its head (as the game draws none: <see cref="DropsBandStart"/>),
    /// nothing past the band's far edge; and its colour is black (its lighting all zeros under the 2D renderer: the game's drops
    /// only darken, 0 of 28,556 pixels brighter), though its HDR multiplier is 6. The wind's trail has neither. Controls: the
    /// dissolve inverted draws the head half; without its second edge it draws the trail's tail; read without its lighting the
    /// drops would be bright (6 x their 0.137).
    /// </summary>
    [Fact]
    public void TheDropsTrailDissolvesInTheBandTheGameDraws()
    {
        var drops = GameParticleSystem.Vanilla("rainInsideDrops").Trails!;
        var dissolve = drops.Dissolve;
        Assert.NotNull(dissolve);
        Assert.Equal((0.0, 0.0, 0.0), drops.ColourScale);
        double hdr = (double?)GameParticleSystem.Vanilla("rainInsideDrops").Description["renderer"]!["trailMaterial"]!["properties"]!["_HdrMultiply"] ?? 0;
        Assert.Equal(6.0, hdr);
        var wind = GameParticleSystem.Vanilla("windOutside").Trails!;
        Assert.Null(wind.Dissolve);
        Assert.Equal((1.0, 1.0, 1.0), wind.ColourScale);
        Assert.Empty(GameParticleSystem.Vanilla("rainInsideDrops").UnreadModules);
        Assert.Empty(GameParticleSystem.Vanilla("windOutside").UnreadModules);
        Assert.Empty(GameParticleSystem.Vanilla("windInside").UnreadModules);

        (int Head, int Band, int Past) Count(GameParticleSystem.TrailDissolve dis)
        {
            int head = 0, band = 0, past = 0;
            // v above 0: the program takes its second edge only where TEXCOORD1.y (v) is above 0 - on the ribbon's very side,
            // where v is 0 exactly and which no pixel's middle is on, it has none.
            for (int ui = 0; ui <= 200; ui++)
                for (int vi = 1; vi <= 20; vi++)
                {
                    double u = ui / 200.0, v = vi / 20.0, a = dis.Alpha(u, v, 1);
                    double far = (1 + v) / 2.1;
                    if (u <= 0.45 && a > 0) head++;
                    if (u >= DropsBandStart + 0.05 && u <= far - 0.05 && a < 0.999) band++;
                    if (u >= far + 0.05 && a > 0) past++;
                }
            return (head, band, past);
        }
        var (h, bnd, p) = Count(dissolve!);
        _out.WriteLine($"the drops' dissolve: {h} points drawn nearer the head than u 0.45, {bnd} not whole in its band, {p} drawn past its far edge");
        Assert.Equal((0, 0, 0), (h, bnd, p));
        // Controls.
        var inverted = new GameParticleSystem.TrailDissolve { Smooth = dissolve!.Smooth, Double = dissolve.Double, Invert = true };
        var single = new GameParticleSystem.TrailDissolve { Smooth = dissolve.Smooth, Double = false, Invert = dissolve.Invert };
        var ci = Count(inverted);
        var cs = Count(single);
        _out.WriteLine($"controls: inverted {ci}; without its second edge {cs}");
        Assert.True(ci.Head > 0, "control: the dissolve inverted draws nothing at the trail's head - the check sees nothing");
        Assert.True(cs.Past > 0, "control: without its second edge nothing is drawn past the band - the check sees nothing");
    }

    /// <summary>
    /// What WPF reads between the texels of a trail's picture (WpfParticleForm.LightTexels: its form of the card's blend, the drops'
    /// dissolve worked out at each texel's middle) is within the whole bound of the card's - the card reading the copy's alpha
    /// between texels, its dissolve worked out at the point itself, blended over every fourth backdrop byte - for the game's two
    /// trails at every copy of their pictures, the copies Resampling apart as Task 9b measured: the inside drops' (black, their
    /// vertex alpha 19/255 and fainter) and the wind's (white at 0.2). Control on the same measure: the drops read without their
    /// lighting's zero (white) and WPF's picture without the dissolve - past the bound.
    /// </summary>
    [Fact]
    public void ATrailsPictureIsWithinTheWholeBoundBetweenTexels()
    {
        static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        static double Srgb(double l) { l = Math.Clamp(l, 0, 1); return l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055; }
        var backs = Enumerable.Range(0, 64).Select(i => i * 4).Append(255).ToArray();
        var failures = new List<string>();
        double Worst(GameParticleSystem.TrailSettings t, int level, double colourAlpha, double light, bool wpfDissolves)
        {
            var picture = new System.Windows.Media.Imaging.FormatConvertedBitmap(t.Texture!, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
            int pw = picture.PixelWidth, ph = picture.PixelHeight;
            var px0 = new byte[pw * ph * 4];
            picture.CopyPixels(px0, pw * 4, 0);
            (byte[] Px, int W, int H) copy = (px0, pw, ph);
            for (int l = 0; l < level; l++) copy = WpfParticleForm.HalfCopy(copy.Px, copy.W, copy.H);
            var (cp, w, h) = copy;
            double drawn = Math.Round(colourAlpha * 256) / 256;
            var px = WpfParticleForm.LightTexels(cp, w, h, t.Blend, drawn, light, light, light, 1, wpfDissolves ? t.Dissolve : null);
            double[] offs = level == 0 ? new[] { 0.0 } : new[] { -WpfParticleForm.Resampling, 0, WpfParticleForm.Resampling };
            double worst = 0;
            for (int y = 0; y < Math.Max(1, h - 1); y++)
                for (int x = 0; x < Math.Max(1, w - 1); x++)
                {
                    int x1 = Math.Min(x + 1, w - 1), y1 = Math.Min(y + 1, h - 1);
                    int i00 = (y * w + x) * 4, i10 = (y * w + x1) * 4, i01 = (y1 * w + x) * 4, i11 = (y1 * w + x1) * 4;
                    if (cp[i00 + 3] == 0 && cp[i10 + 3] == 0 && cp[i01 + 3] == 0 && cp[i11 + 3] == 0) continue;
                    for (int ky = 0; ky < 8; ky++)
                        for (int kx = 0; kx < 8; kx++)
                        {
                            double tx = kx / 8.0, ty = ky / 8.0;
                            double Between(byte[] q, int c) => ((q[i00 + c] * (1 - tx) + q[i10 + c] * tx) * (1 - ty) + (q[i01 + c] * (1 - tx) + q[i11 + c] * tx) * ty) / 255;
                            double beta = Between(px, 3), gamma = Between(px, 1), pa = Between(cp, 3);
                            double u = (x + tx + 0.5) / w, v = 1 - (y + ty + 0.5) / h;
                            foreach (double off in offs)
                            {
                                double a = Math.Clamp(pa + off, 0, 1) * colourAlpha;
                                if (t.Dissolve != null) a = t.Dissolve.Alpha(u, v, a);
                                foreach (int d in backs)
                                {
                                    double back = d / 255.0;
                                    double card = Srgb(Lin(back) * (1 - a) + light * a);
                                    double apart = Math.Abs(Math.Round(255 * (back * (1 - beta) + gamma)) - Math.Round(255 * card)) + 1;
                                    if (apart > worst) worst = apart;
                                }
                            }
                        }
                }
            return worst;
        }
        var dropsTrail = GameParticleSystem.Vanilla("rainInsideDrops").Trails!;
        var windTrail = GameParticleSystem.Vanilla("windOutside").Trails!;
        double dropsAlpha = 19 / 255.0, dropsLight = 0;      // the mesh's vertex colour: 35, 35, 35, 19 - times the lighting's 0
        foreach (var (name, t, alpha, light) in new[] { ("rainInsideDrops", dropsTrail, dropsAlpha, dropsLight), ("windOutside", windTrail, 0.2, 1.0) })
            foreach (double f in new[] { 1, 0.5 })
                for (int level = 0; level < t.TextureMips; level++)
                {
                    double worst = Worst(t, level, alpha * f, light, wpfDissolves: true);
                    _out.WriteLine($"{name} at alpha {alpha * f:F3}, copy {level}: at most {worst} levels from the card (whole bound {WpfParticleForm.WholeOverBound})");
                    if (worst > WpfParticleForm.WholeOverBound) failures.Add($"{name} at alpha {alpha * f:F3}, copy {level}: {worst} levels");
                }
        double control = Enumerable.Range(0, 3).Max(level => Worst(dropsTrail, level, dropsAlpha, 1.0, wpfDissolves: false));
        _out.WriteLine($"control, the drops white and WPF's picture without the dissolve: {control} levels (bound {WpfParticleForm.WholeOverBound})");
        Assert.True(control > WpfParticleForm.WholeOverBound, $"control: the drops' picture without its dissolve is within the bound too ({control} levels) - the measure sees nothing");
        Assert.True(failures.Count == 0, "what WPF reads between a trail's texels is past the whole bound: " + string.Join("; ", failures));
    }
}
