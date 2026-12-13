using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// A pack place's ambience in its preview, held to the game (the ambience plan's step 1, after 1.10.1; the author:
/// "on the secret beach seeing the seagulls and hearing the effects"): the game's seagulls a place keeps and the ones an
/// object plays as its effect, and the beach loop. What the game draws is read from its renderer itself
/// (<c>particles-record</c>: every frame, each bird's quad as BakeMesh makes it - where, how big, which way its picture
/// points, which of its two pictures) and from its screen; what the preview draws is read from its own drawing (the
/// matrices it drew each bird with, its picture). The game's birds are its own random ones, so the two are held to each
/// other by their statistics - half a minute of the game's, a minute of the preview's - never bird by bird.
/// </summary>
public sealed partial class InGameSuiteTests
{
    private static string AmbienceToken(string key) => "pack:" + InGameSuitePacks.Ambience.Id + "." + key;

    /// <summary>One bird as drawn: where (world units from the middle of the screen, Y up), its quad's width and height,
    /// which way its picture's top points (degrees anticlockwise from +x), whether the picture is mirrored, its sheet
    /// cell, its alpha (0..1); its id where the game gives one (its seed), else -1.</summary>
    private sealed record Bird(long Id, double X, double Y, double W, double H, double Up, bool Mirrored, int Frame, double A);

    /// <summary>The birds of one system at one moment (seconds of the game's time, or the preview's clock).</summary>
    private sealed record Moment(double T, List<Bird> Birds);

    /// <summary>One system of a recording: its path, where it is from the middle of the screen, how it scales.</summary>
    private sealed record RecordedSystem(int Index, string Path, bool Active, double X, double Y, double ScaleX, double LossyX,
                                         string Space, string Scaling, string Layer, List<Moment> Moments);

    /// <summary>A <c>particles-record</c> file read back: the camera, the screen, each system's moments.</summary>
    private sealed record Recording(double CamX, double CamY, double Ortho, int ScreenW, int ScreenH, List<RecordedSystem> Systems)
    {
        public RecordedSystem Of(string pathEnd) => Systems.Single(s => s.Path.EndsWith(pathEnd, StringComparison.Ordinal));
    }

    private static double[] Nums(string s) => s.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    /// <summary>The bridge's particles-record file, read: each particle's drawn quad as a <see cref="Bird"/> (the picture's
    /// cell from the quad's uv: the sheet counts its cells from the top left).</summary>
    private static Recording ReadRecording(string file, int tilesX, int tilesY)
    {
        double camX = 0, camY = 0, ortho = 5.4;
        int sw = 0, sh = 0;
        var systems = new List<RecordedSystem>();
        double t = 0;
        int current = -1;
        foreach (var line in File.ReadLines(file))
        {
            if (line.StartsWith("camera ", StringComparison.Ordinal))
            {
                var c = Nums(line.Split(' ')[1]);
                camX = c[0]; camY = c[1];
                ortho = double.Parse(Regex.Match(line, @" ortho (\S+)").Groups[1].Value, CultureInfo.InvariantCulture);
                var screen = Regex.Match(line, @" screen (\d+)x(\d+)");
                sw = int.Parse(screen.Groups[1].Value, CultureInfo.InvariantCulture);
                sh = int.Parse(screen.Groups[2].Value, CultureInfo.InvariantCulture);
            }
            else if (line.StartsWith("== ", StringComparison.Ordinal))
            {
                var m = Regex.Match(line, @"^== (\d+) (.*?) active=(\w+) at (\S+) rot (\S+) scale (\S+) lossy (\S+) space=(\w+) scaling=(\w+).*?(?: layer=(\S+))?");
                var at = Nums(m.Groups[4].Value);
                systems.Add(new RecordedSystem(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value, m.Groups[3].Value == "True",
                                               at[0] - camX, at[1] - camY, Nums(m.Groups[6].Value)[0], Nums(m.Groups[7].Value)[0],
                                               m.Groups[8].Value, m.Groups[9].Value, Regex.Match(line, @" layer=(\S+)").Groups[1].Value, new List<Moment>()));
            }
            else if (line.StartsWith("f ", StringComparison.Ordinal))
                t = double.Parse(Regex.Match(line, @" t (\S+)").Groups[1].Value, CultureInfo.InvariantCulture);
            else if (line.StartsWith("s ", StringComparison.Ordinal))
            {
                current = int.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture);
                if (systems[current].Moments.Count == 0 || systems[current].Moments[^1].T != t)
                    systems[current].Moments.Add(new Moment(t, new List<Bird>()));
            }
            else if (line.StartsWith("p ", StringComparison.Ordinal) && current >= 0)
            {
                var f = Regex.Matches(line, @"(\w+)=(\S+)").ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);
                if (!f.TryGetValue("q", out var q)) continue;
                var parts = q.Split(';');
                var mid = Nums(parts[0]); var right = Nums(parts[1]); var up = Nums(parts[2]); var uv = Nums(parts[3]);
                int alpha = int.Parse(parts[4], CultureInfo.InvariantCulture);
                int col = Math.Clamp((int)Math.Round(uv[0] * tilesX), 0, tilesX - 1);
                int row = Math.Clamp((int)Math.Round((1 - uv[3]) * tilesY), 0, tilesY - 1);
                systems[current].Moments[^1].Birds.Add(new Bird(
                    long.Parse(f["seed"], CultureInfo.InvariantCulture), mid[0] - camX, mid[1] - camY,
                    Math.Sqrt(right[0] * right[0] + right[1] * right[1]), Math.Sqrt(up[0] * up[0] + up[1] * up[1]),
                    Math.Atan2(up[1], up[0]) * 180 / Math.PI, right[0] * up[1] - right[1] * up[0] < 0, row * tilesX + col, alpha / 255.0));
            }
        }
        return new Recording(camX, camY, ortho, sw, sh, systems);
    }

    /// <summary>The preview's birds of a layer as it last drew them: each drawn matrix taken back to the game's world (the
    /// preview's canvas is the game's 1920x1080 screen, 100 pixels a unit, its middle the camera's).</summary>
    private static List<Bird> PreviewBirds(PlacePreview.GameParticleLayer layer, bool byKey = false)
    {
        var birds = new List<Bird>();
        foreach (var q in layer.DrawnQuads)
        {
            var m = q.M;
            var c = m.Transform(new Point(0.5, 0.5));
            var r = m.Transform(new Point(1, 0.5)) - m.Transform(new Point(0, 0.5));
            var u = m.Transform(new Point(0.5, 0)) - m.Transform(new Point(0.5, 1));
            double rx = r.X / 100, ry = -r.Y / 100, ux = u.X / 100, uy = -u.Y / 100;
            // By its birth when asked (the weather: a drop moves further in a step than the nearest-of-the-step match allows).
            birds.Add(new Bird(byKey && q.Key >= 0 ? q.Key : -1, (c.X - 960) / 100, (540 - c.Y) / 100, Math.Sqrt(rx * rx + ry * ry), Math.Sqrt(ux * ux + uy * uy),
                               Math.Atan2(uy, ux) * 180 / Math.PI, rx * uy - ry * ux < 0, q.Frame, q.A));
        }
        return birds;
    }

    /// <summary>One bird followed from moment to moment: the game's by its seed, the preview's by the nearest of the moment
    /// before (within 0.15 units: a bird moves under a fiftieth of that in a step).</summary>
    private sealed record Track(List<(double T, Bird B)> Samples);

    private static List<Track> Tracks(List<Moment> moments)
    {
        var tracks = new List<Track>();
        var byId = new Dictionary<long, Track>();
        var last = new List<(Bird B, Track Tr)>();
        foreach (var m in moments)
        {
            var now = new List<(Bird B, Track Tr)>();
            var taken = new HashSet<int>();
            foreach (var b in m.Birds)
            {
                Track? tr = null;
                if (b.Id >= 0) byId.TryGetValue(b.Id, out tr);
                else
                {
                    double best = 0.15; int found = -1;
                    for (int k = 0; k < last.Count; k++)
                    {
                        if (taken.Contains(k)) continue;
                        double d = Math.Sqrt(Math.Pow(last[k].B.X - b.X, 2) + Math.Pow(last[k].B.Y - b.Y, 2));
                        if (d < best) { best = d; found = k; }
                    }
                    if (found >= 0) { taken.Add(found); tr = last[found].Tr; }
                }
                if (tr == null)
                {
                    tr = new Track(new List<(double, Bird)>());
                    tracks.Add(tr);
                    if (b.Id >= 0) byId[b.Id] = tr;
                }
                tr.Samples.Add((m.T, b));
                now.Add((b, tr));
            }
            last = now;
        }
        return tracks;
    }

    /// <summary>
    /// A flock's statistics, from its birds followed over its moments: how many are out (mean), how big (mean quad width and
    /// height - a turned card is narrower - and its full size, the 95th percentile of its larger side), how fast (mean velocity
    /// from moment to moment), the band it flies in (10th and 90th percentile of height, and across: the 5th and 95th of a few dozen random birds were two birds each, and far more by chance than the bootstrap over birds says), how often its picture
    /// changes (the wing flaps a second), the facing (every picture's top: circular mean and spread), how many are drawn
    /// mirrored, and which way a bird leans for the way it goes (the share whose picture's top leans against its own
    /// sideways-times-up speed off the flock's: the game's card leans by -dx dy, a flat one turned to the way it goes by dx).
    /// </summary>
    private sealed record FlockStats(double Count, double W, double H, double Full, double Vx, double Vy, double YLow, double YHigh,
                                     double XLow, double XHigh, double Flaps, double FacingMean, double FacingSpread, double Mirrored,
                                     double Lean, int Birds)
    {
        public override string ToString() => FormattableString.Invariant(
            $"{Count:0.00} out of {Birds} birds, {W:0.000} x {H:0.000} (full {Full:0.000}), v ({Vx:0.000}, {Vy:0.000}), y {YLow:0.00}..{YHigh:0.00}, x {XLow:0.00}..{XHigh:0.00}, flaps {Flaps:0.00}/s, facing {FacingMean:0} +- {FacingSpread:0}, mirrored {Mirrored:P0}, leaning against dx*dy {Lean:P0}");

        public static readonly string[] Names = { "how many out", "width", "height", "full size", "speed across", "speed up", "the band's bottom",
                                                  "the band's top", "the left end", "the right end", "wing flaps", "facing", "facing's spread",
                                                  "mirrored", "lean" };

        public double[] Values => new[] { Count, W, H, Full, Vx, Vy, YLow, YHigh, XLow, XHigh, Flaps, FacingMean, FacingSpread, Mirrored, Lean };
    }

    private static double Percentile(List<double> v, double p)
    {
        if (v.Count == 0) return double.NaN;
        var s = v.OrderBy(x => x).ToList();
        double at = p * (s.Count - 1);
        int lo = (int)Math.Floor(at), hi = Math.Min(s.Count - 1, lo + 1);
        return s[lo] + (s[hi] - s[lo]) * (at - lo);
    }

    /// <summary>Circular mean (degrees) and mean resultant length of angles in degrees.</summary>
    private static (double Mean, double R) Circular(IEnumerable<double> degrees)
    {
        double sx = 0, sy = 0; int n = 0;
        foreach (var d in degrees) { sx += Math.Cos(d * Math.PI / 180); sy += Math.Sin(d * Math.PI / 180); n++; }
        if (n == 0) return (double.NaN, 0);
        return (Math.Atan2(sy, sx) * 180 / Math.PI, Math.Sqrt(sx * sx + sy * sy) / n);
    }

    private static double AngleApart(double a, double b)
    {
        double d = (a - b) % 360;
        if (d > 180) d -= 360;
        if (d < -180) d += 360;
        return Math.Abs(d);
    }

    private static FlockStats Stats(IReadOnlyList<Track> tracks, int moments)
    {
        var ys = new List<double>(); var xs = new List<double>(); var full = new List<double>(); var facing = new List<double>();
        double w = 0, h = 0; int n = 0, mirrored = 0;
        double vx = 0, vy = 0; int pairs = 0, flips = 0; double followed = 0;
        foreach (var tr in tracks)
            for (int i = 0; i < tr.Samples.Count; i++)
            {
                var b = tr.Samples[i].B;
                ys.Add(b.Y); xs.Add(b.X); w += b.W; h += b.H; n++;
                full.Add(Math.Max(b.W, b.H));
                facing.Add(b.Up);
                if (b.Mirrored) mirrored++;
                if (i == 0) continue;
                var (t0, a) = tr.Samples[i - 1];
                double dt = tr.Samples[i].T - t0;
                if (dt <= 0) continue;
                vx += (b.X - a.X) / dt; vy += (b.Y - a.Y) / dt; pairs++;
                if (b.Frame != a.Frame) flips++;
                followed += dt;
            }
        double mvx = pairs == 0 ? 0 : vx / pairs, mvy = pairs == 0 ? 0 : vy / pairs;
        int lean = 0, leaned = 0;
        foreach (var tr in tracks)
        {
            var s = tr.Samples;
            if (s.Count < 2 || s[^1].T - s[0].T < 0.5) continue;
            double dt = s[^1].T - s[0].T;
            double rx = (s[^1].B.X - s[0].B.X) / dt - mvx, ry = (s[^1].B.Y - s[0].B.Y) / dt - mvy;
            if (Math.Abs(rx) < 0.08 || Math.Abs(ry) < 0.08) continue;
            double tilt = s.Average(x => Math.Cos(x.B.Up * Math.PI / 180));
            leaned++;
            if (Math.Sign(tilt) == -Math.Sign(rx * ry)) lean++;
        }
        var f = Circular(facing);
        return new FlockStats(moments == 0 ? 0 : (double)n / moments, n == 0 ? 0 : w / n, n == 0 ? 0 : h / n, Percentile(full, 0.95),
                              mvx, mvy, Percentile(ys, 0.1), Percentile(ys, 0.9), Percentile(xs, 0.1), Percentile(xs, 0.9),
                              followed > 0 ? flips / followed : 0, f.Mean,
                              f.R > 0 ? Math.Sqrt(-2 * Math.Log(Math.Max(1e-9, f.R))) * 180 / Math.PI : double.NaN,
                              n == 0 ? 0 : (double)mirrored / n, leaned == 0 ? double.NaN : (double)lean / leaned, tracks.Count);
    }

    /// <summary>A flock's statistics and how far each could be from its own by chance: the spread of each over 200 flocks of the
    /// same number of its birds drawn again from them (a bootstrap over birds - the game's are a few dozen random ones).</summary>
    private static (FlockStats Stats, double[] Chance) StatsAndChance(List<Moment> moments)
    {
        var tracks = Tracks(moments);
        var stats = Stats(tracks, moments.Count);
        var rng = new Random(1);
        var draws = new List<double[]>();
        for (int k = 0; k < 200; k++)
        {
            var again = new List<Track>(tracks.Count);
            for (int i = 0; i < tracks.Count; i++) again.Add(tracks[rng.Next(tracks.Count)]);
            draws.Add(Stats(again, moments.Count).Values);
        }
        var chance = new double[stats.Values.Length];
        for (int j = 0; j < chance.Length; j++)
        {
            var v = draws.Select(d => d[j]).Where(x => !double.IsNaN(x)).ToList();
            if (v.Count < 2) { chance[j] = double.NaN; continue; }
            if (j == 11)
            {
                // The facing is an angle: its spread about its own mean.
                var c = Circular(v);
                chance[j] = Math.Sqrt(v.Average(x => Math.Pow(AngleApart(x, c.Mean), 2)));
                continue;
            }
            double mean = v.Average();
            chance[j] = Math.Sqrt(v.Average(x => (x - mean) * (x - mean)));
        }
        // Speed and the bands: also over time (the flock's birds share the noise they fly through), the wider of the two.
        var block = BlockChance(tracks);
        for (int j = 4; j <= 9; j++)
            if (!double.IsNaN(block[j - 4])) chance[j] = double.IsNaN(chance[j]) ? block[j - 4] : Math.Max(chance[j], block[j - 4]);
        return (stats, chance);
    }

    /// <summary>
    /// A bootstrap over time for the mean velocity (x, y) and the bands (y low, y high, x low, x high): the moments cut into
    /// blocks of five seconds, each block's velocities (a bird from one moment to the next, the later in the block) and places
    /// kept apart, 200 runs of as many blocks drawn again. The spread of each.
    /// </summary>
    private static double[] BlockChance(IReadOnlyList<Track> tracks)
    {
        const double Seconds = 5;
        double t0 = tracks.SelectMany(t => t.Samples).Select(s => s.T).DefaultIfEmpty(0).Min();
        var vx = new Dictionary<int, List<double>>(); var vy = new Dictionary<int, List<double>>();
        var ys = new Dictionary<int, List<double>>(); var xs = new Dictionary<int, List<double>>();
        List<double> In(Dictionary<int, List<double>> d, int k) => d.TryGetValue(k, out var l) ? l : d[k] = new List<double>();
        foreach (var tr in tracks)
            for (int i = 0; i < tr.Samples.Count; i++)
            {
                var (t, b) = tr.Samples[i];
                int k = (int)Math.Floor((t - t0) / Seconds);
                In(ys, k).Add(b.Y); In(xs, k).Add(b.X);
                if (i == 0) continue;
                var (ta, a) = tr.Samples[i - 1];
                if (t - ta <= 0) continue;
                In(vx, k).Add((b.X - a.X) / (t - ta)); In(vy, k).Add((b.Y - a.Y) / (t - ta));
            }
        var blocks = ys.Keys.OrderBy(k => k).ToList();
        var result = Enumerable.Repeat(double.NaN, 6).ToArray();
        if (blocks.Count < 3) return result;
        var rng = new Random(2);
        var draws = new List<double[]>();
        for (int r = 0; r < 200; r++)
        {
            var pick = Enumerable.Range(0, blocks.Count).Select(_ => blocks[rng.Next(blocks.Count)]).ToList();
            var pvx = pick.SelectMany(k => In(vx, k)).ToList(); var pvy = pick.SelectMany(k => In(vy, k)).ToList();
            var py = pick.SelectMany(k => In(ys, k)).ToList(); var px = pick.SelectMany(k => In(xs, k)).ToList();
            if (pvx.Count == 0 || py.Count == 0) continue;
            draws.Add(new[] { pvx.Average(), pvy.Average(), Percentile(py, 0.1), Percentile(py, 0.9), Percentile(px, 0.1), Percentile(px, 0.9) });
        }
        for (int j = 0; j < 6 && draws.Count > 1; j++)
        {
            double mean = draws.Average(d => d[j]);
            result[j] = Math.Sqrt(draws.Average(d => (d[j] - mean) * (d[j] - mean)));
        }
        return result;
    }

    /// <summary>The ambience pack's place as the Places tab previews it (the editing view, not as the game shows it: the
    /// seagulls are a way of looking at the place), at the game's 1920x1080 screen.</summary>
    private static (PlacePreview Preview, PlaceViewModel Vm) AmbiencePreview(string packFolder, string key)
    {
        var pack = PackRepository.Load(packFolder);
        var vm = new PlaceViewModel(pack.Places.Single(p => p.Key == key));
        var preview = new PlacePreview
        {
            PackRoot = packFolder, BaseSprite = vm.BaseSprite, SecondarySprite = vm.SecondarySprite,
            LevelArtOrder = vm.BaseSortingOrder, LevelArtSecondaryOrder = vm.SecondarySortingOrder,
            GameObjects = vm.GameObjects, NpcCatalog = pack.Npcs.Select(n => new NpcViewModel(n)).ToList(),
            Shaders = false, ParallaxPreview = false, AsTheGameShows = false, AmbientEffects = true,
            DimInactive = false, DimUnderInactiveParent = false,
            Width = 1920, Height = 1080, DataContext = vm,
        };
        preview.Measure(new Size(1920, 1080));
        preview.Arrange(new Rect(0, 0, 1920, 1080));
        preview.UpdateLayout();
        WindowHarness.Pump();
        preview.UpdateLayout();
        return (preview, vm);
    }

    /// <summary>Where the suite saved the ambience pack (the folder it exported from).</summary>
    private string AmbiencePack => Path.Combine(Path.GetDirectoryName(_s.Report)!, "packs", InGameSuitePacks.Ambience.Id);

    /// <summary>The layers of the preview by the object (or "" for the place's own seagulls).</summary>
    private static Dictionary<string, PlacePreview.GameParticleLayer> AmbienceLayers(PlacePreview preview, PlaceViewModel vm)
    {
        var layers = new Dictionary<string, PlacePreview.GameParticleLayer>();
        if (preview.AmbientLayers.Count > 0) layers[""] = preview.AmbientLayers.Single();
        foreach (var node in vm.GameObjects)
            if (preview.EffectLayerOf(node) is { } l) layers[node.Name] = l;
        return layers;
    }

    /// <summary>How long the game's flocks are recorded, and the preview's drawn: long enough for a few dozen of the game's
    /// random birds a flock (ten seconds held only sixteen, and their band was mostly chance).</summary>
    private const double GameSeconds = 30, PreviewSeconds = 60;

    /// <summary>The preview's birds a sixtieth apart (from 3 s: the prewarmed sky), drawn by its own drawing each time - and
    /// where each layer drew its system's origin.</summary>
    private static Dictionary<string, (List<Moment> Moments, double OriginX, double OriginY)> PreviewFlocks(PlacePreview preview, PlaceViewModel vm, double seconds = PreviewSeconds)
    {
        double t = PlacePreview.AmbientTestTime;
        preview.AmbientClockForTests = () => t;
        var layers = AmbienceLayers(preview, vm);
        var flocks = layers.ToDictionary(kv => kv.Key, _ => new List<Moment>());
        int steps = (int)Math.Round(seconds * 60);
        for (int k = 0; k <= steps; k++)
        {
            // Half a sixtieth in: the moment drawn is the step's own (the preview draws whole sixtieths).
            t = (PlacePreview.AmbientTestTime * 60 + k + 0.5) / 60;
            foreach (var l in layers.Values) l.InvalidateVisual();
            preview.UpdateLayout();
            foreach (var (name, l) in layers)
                flocks[name].Add(new Moment(Math.Floor(t * 60) / 60, PreviewBirds(l)));
        }
        return flocks.ToDictionary(kv => kv.Key, kv =>
        {
            var o = layers[kv.Key].DrawnOrigin;
            return (kv.Value, (o.X - 960) / 100, (540 - o.Y) / 100);
        });
    }

    private static Recording? _ambienceRecording;

    /// <summary>The ambience place in the game, its four flocks recorded as drawn (kept for the checks after the first that asks).</summary>
    private Recording RecordAmbience(GameRun game, out string level)
    {
        Travel(game, AmbienceToken(InGameSuitePacks.Ambience.BeachKey), "_" + InGameSuitePacks.Ambience.BeachObject);
        level = "5_Levels/" + game.Ask("level").Split(' ').Last().Trim();
        if (_ambienceRecording != null) return _ambienceRecording;
        game.Ask("wait 1", 10);
        string said = game.Ask(FormattableString.Invariant($"particles-record {GameSeconds} {level}"), 240);
        string keep = Path.Combine(Path.GetDirectoryName(_s.Report)!, "ambience");
        Directory.CreateDirectory(keep);
        string file = Path.Combine(keep, "record.txt");
        File.Copy(Regex.Match(said, @"[A-Za-z]:\\.*$").Value.Trim(), file, true);
        _out.WriteLine("recorded: " + said + " - kept in " + file);
        var seagulls = GameParticleSystem.Vanilla("seagulls");
        return _ambienceRecording = ReadRecording(file, seagulls.TilesX, seagulls.TilesY);
    }

    private static string Ambient => "/Particle System (2)";

    private static string EffectOf(string obj) => "/" + obj + "/Effect " + InGameSuitePacks.Ambience.Id + "." + obj;

    /// <summary>
    /// The game's flock and the preview's held to each other, said in full either way: each statistic within its floor
    /// (<see cref="AmbienceTolerance"/>) or within four times what chance alone gives them apart, whichever is wider. Four, not
    /// three: a run holds sixty statistics, and at three one run in six failed by chance alone.
    /// <list type="bullet">
    /// <item>How many are out is held to its floor alone: the game's counts are all but fixed (7.47 to 7.52, and 10.00, 15.0x
    /// over every run), and a bootstrap over birds, drawing tracks of every length again, widened it to no purpose.</item>
    /// <item>Speed and the bands are COARSE checks. Chance for them is the wider of the bootstrap over birds and one over time
    /// (blocks of five seconds drawn again: the game's noise is one field the flock flies through, so its birds are not
    /// independent). Their real tolerance is wide - the game's own flock's speed across ran from -0.87 to -1.17 between runs,
    /// so about +-0.3 units a second - and they alone would not catch the preview drawing the flock at 0.79 of its size: the
    /// negative control (<see cref="FlockControls"/>) shows the other statistics do.</item>
    /// </list>
    /// Returns what was out of tolerance.
    /// </summary>
    private List<string> CompareFlock(string what, List<Moment> gameMoments, List<Moment> previewMoments, bool say = true, ISet<int>? skip = null,
                                      bool countByChance = false)
    {
        var failures = new List<string>();
        var (game, gc) = StatsAndChance(gameMoments);
        var (preview, pc) = StatsAndChance(previewMoments);
        if (say) _out.WriteLine($"{what}:\n   game    {game}\n   preview {preview}");
        var g = game.Values; var p = preview.Values;
        double band = game.YHigh - game.YLow, across = game.XHigh - game.XLow;
        for (int j = 0; j < g.Length; j++)
        {
            string name = FlockStats.Names[j];
            // How many are out by its floor alone (S28: the game's counts all but fixed), unless asked: a flock of few particles
            // the game sends out at random (the winds' bursts) has a count chance moves - twenty in eight seconds, about 22%.
            double chance = j == 0 && !countByChance ? 0 : AmbienceTolerance.Chances * Math.Sqrt(Sq(gc[j]) + Sq(pc[j]));
            double floor = j switch
            {
                // Up and down: about none for the seagulls (an absolute floor), the very motion for what falls (the rain's -22): its share then.
                5 => Math.Max(AmbienceTolerance.SpeedUp, AmbienceTolerance.Means * Math.Abs(g[j])),
                6 or 7 => AmbienceTolerance.Band * band,
                8 or 9 => AmbienceTolerance.Band * across,
                11 => AmbienceTolerance.FacingDegrees,
                13 or 14 => AmbienceTolerance.Shares,
                _ => AmbienceTolerance.Means * Math.Abs(g[j]),
            };
            double within = Math.Max(floor, double.IsNaN(chance) ? 0 : chance);
            double apart = j == 11 ? AngleApart(g[j], p[j]) : Math.Abs(g[j] - p[j]);
            bool coarse = j >= 4 && j <= 9;
            if (skip != null && skip.Contains(j))
            {
                if (say) _out.WriteLine(FormattableString.Invariant($"      {name,-18} game {g[j],9:0.###}  preview {p[j],9:0.###}  (not compared for this system)"));
                continue;
            }
            if (say) _out.WriteLine(FormattableString.Invariant($"      {name,-18} game {g[j],9:0.###}  preview {p[j],9:0.###}  apart {apart,7:0.###}  allowed {within:0.###} (floor {floor:0.###}, chance {chance:0.###}){(coarse ? " coarse" : "")}"));
            if (!(apart <= within)) failures.Add(FormattableString.Invariant($"{what}: {name} the game {g[j]:0.###}, the preview {p[j]:0.###} (apart {apart:0.###}, allowed {within:0.###})"));
        }
        return failures;
    }

    private void SameFlock(string what, List<Moment> gameMoments, List<Moment> previewMoments, List<string> failures)
        => failures.AddRange(CompareFlock(what, gameMoments, previewMoments));

    /// <summary>
    /// The negative controls of the flock comparison, on the data already in hand: the preview's own birds as the two models this
    /// task found wrong, each of which MUST fail the comparison with the game - the flock at 0.79 of its size and speed (the level
    /// root's scale on a Local system, about the system's origin), and flat squares never mirrored (the in-plane model before
    /// the 3D card). Says which statistics caught each.
    /// </summary>
    private void FlockControls(string what, List<Moment> gameMoments, List<Moment> previewMoments, double originX, double originY)
    {
        var small = previewMoments.Select(m => new Moment(m.T, m.Birds.Select(b => b with
        {
            X = originX + 0.79 * (b.X - originX), Y = originY + 0.79 * (b.Y - originY), W = b.W * 0.79, H = b.H * 0.79,
        }).ToList())).ToList();
        var flat = previewMoments.Select(m => new Moment(m.T, m.Birds.Select(b => b with
        {
            W = Math.Max(b.W, b.H), H = Math.Max(b.W, b.H), Mirrored = false,
        }).ToList())).ToList();
        foreach (var (name, moments) in new[] { ("the flock at 0.79 of its size", small), ("flat squares, never mirrored", flat) })
        {
            var caught = CompareFlock($"control, {what} as {name}", gameMoments, moments, say: false);
            _out.WriteLine($"control, {what} as {name}: caught by {caught.Count}" + (caught.Count > 0 ? ": " + string.Join(" | ", caught) : ""));
            Assert.True(caught.Count > 0, $"control: the preview's {what} drawn as {name} passes for the game's - the comparison cannot tell");
        }
    }

    private static double Sq(double v) => double.IsNaN(v) ? 0 : v * v;

    /// <summary>The floors of the tolerances, set by the first run (2026-11-29) and ledgered in the ambience plan's Task 6
    /// report: means within 15%, the up-and-down speed (about none) within 0.15 units a second, the band's ends within 15% of
    /// its height or width, the facing within 20 degrees, a share (mirrored, leaning) within 0.15. Each widens to four times
    /// what chance gives two flocks of these birds apart.</summary>
    private static class AmbienceTolerance
    {
        /// <summary>How many of chance's spreads two flocks may be apart (see SameFlock).</summary>
        public const double Chances = 4;
        public const double Means = 0.15, SpeedUp = 0.15, Band = 0.15, FacingDegrees = 20, Shares = 0.15;
    }

    /// <summary>
    /// S28: the place's own seagulls (Keep seagulls) as the game draws them over half a minute - how many, how big (the card
    /// as drawn: narrower as it turns, and its full size), how fast, the band they fly in, how often they flap, which way
    /// their pictures face and how spread, how many mirrored, which way they lean for the way they go - against the
    /// preview's over a minute of its own, each within its tolerance. Control: the place without the tick has the system
    /// switched off in the game, and no layer in the preview.
    /// </summary>
    [Fact]
    public void S28_A_places_seagulls_fly_in_the_preview_as_in_the_game()
    {
        if (Off) return;
        var game = _s.InGame();
        var rec = RecordAmbience(game, out string level);
        foreach (var s in rec.Systems)
            _out.WriteLine($"game system {s.Index} {s.Path}: active {s.Active}, at ({s.X:0.###}, {s.Y:0.###}), scale {s.ScaleX:0.####} lossy {s.LossyX:0.####}, {s.Space}/{s.Scaling}, layer {s.Layer}, {s.Moments.Count} moments");
        _out.WriteLine($"camera ({rec.CamX:0.###}, {rec.CamY:0.###}) ortho {rec.Ortho}, screen {rec.ScreenW}x{rec.ScreenH}");
        var ambient = rec.Of(Ambient);
        Assert.True(ambient.Active, "the place keeping its seagulls has them switched off in the game");
        Assert.True(ambient.Moments.Count >= GameSeconds * 10, $"only {ambient.Moments.Count} moments recorded in {GameSeconds} seconds");

        // The control in the game: the place without the tick.
        Travel(game, AmbienceToken(InGameSuitePacks.Ambience.BareKey), "_" + InGameSuitePacks.Ambience.BareObject);
        string bareLevel = "5_Levels/" + game.Ask("level").Split(' ').Last().Trim();
        string bare = game.Ask("particles-record 0 " + bareLevel + Ambient, 30);
        var bareRec = ReadRecording(Regex.Match(bare, @"[A-Za-z]:\\.*$").Value.Trim(), 1, 2);
        Assert.False(bareRec.Systems.Single().Active, "control: the place without Keep seagulls has the game's seagulls switched on");
        Assert.True(bareRec.Systems.Single().Moments.All(m => m.Birds.Count == 0), "control: the place without Keep seagulls has birds out");

        Dictionary<string, (List<Moment> Moments, double OriginX, double OriginY)> preview = new();
        int bareLayers = -1;
        string packFolder = AmbiencePack;
        WindowHarness.Run(_ =>
        {
            var (p, vm) = AmbiencePreview(packFolder, InGameSuitePacks.Ambience.BeachKey);
            preview = PreviewFlocks(p, vm);
            var (pb, _) = AmbiencePreview(packFolder, InGameSuitePacks.Ambience.BareKey);
            bareLayers = pb.AmbientLayers.Count;
        });
        Assert.Equal(0, bareLayers);
        Assert.True(preview.ContainsKey(""), "the preview has no layer for the place's seagulls");

        var failures = new List<string>();
        var (pm, pox, poy) = preview[""];
        _out.WriteLine($"the system's origin: the game ({ambient.X:0.###}, {ambient.Y:0.###}), the preview ({pox:0.###}, {poy:0.###})");
        if (Math.Abs(pox - ambient.X) > 0.05 || Math.Abs(poy - ambient.Y) > 0.05)
            failures.Add($"the system's origin: the game ({ambient.X:0.###}, {ambient.Y:0.###}), the preview ({pox:0.###}, {poy:0.###})");
        SameFlock("the place's seagulls", ambient.Moments, pm, failures);
        // Controls: the comparison must tell the preview's birds from the two wrong models this task found.
        FlockControls("seagulls", ambient.Moments, pm, pox, poy);
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// S29: the beach loop a place keeps (Keep beach audio) is the game's: its AudioSource in the game - the clip, its
    /// volume, the mixer group, how 2D it is, how far the listener is - is what the editor plays from (VanillaAmbience/
    /// sounds.json, as AmbientSound reads it), and the gain the editor gives its player from the editor's numbers is the
    /// gain from the game's. Playing there, looping. No sound is turned on: the game is muted, and loudness is not
    /// measured (that would need the author's leave). Control: the place without the tick has its AudioSource off.
    /// </summary>
    [Fact]
    public void S29_A_places_beach_sound_is_the_games()
    {
        if (Off) return;
        var game = _s.InGame();
        Travel(game, AmbienceToken(InGameSuitePacks.Ambience.BeachKey), "_" + InGameSuitePacks.Ambience.BeachObject);
        string level = "5_Levels/" + game.Ask("level").Split(' ').Last().Trim();
        game.Ask("wait 0.5", 10);
        JObject Audio(string id, string path) => JObject.Parse(File.ReadAllText(Regex.Match(game.Ask("audio-json " + id + " " + path), @"[A-Za-z]:\\.*$").Value.Trim()));
        var beach = Audio("ambbeach", level + "/Audio Source");
        _out.WriteLine("the game: " + beach.ToString(Newtonsoft.Json.Formatting.None));
        var sounds = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "VanillaAmbience", "sounds.json")));
        var ours = (JObject)sounds["beach"]!;
        _out.WriteLine("the editor's: " + ours.ToString(Newtonsoft.Json.Formatting.None));
        var editor = AmbientSound.Vanilla("beach");
        Assert.NotNull(editor);

        Assert.True((bool)beach["active"]! && (bool)beach["isPlaying"]! && (bool)beach["loop"]!, "the place keeping its beach audio is not playing it, looping");
        Assert.Equal((string)ours["clip"]!, (string)beach["clip"]!);
        Assert.Equal((double)ours["length"]!, (double)beach["length"]!, 2);
        Assert.Equal((string)ours["group"]!, (string)beach["group"]!);
        Assert.Equal(editor!.Group, (string)beach["group"]!);
        Assert.Equal(editor.Volume, (float)beach["volume"]!, 4);
        Assert.Equal(editor.SpatialBlend, (float)beach["spatialBlend"]!, 4);
        Assert.Equal(editor.MinDistance, (float)beach["minDistance"]!, 3);
        Assert.Equal((string)ours["rolloff"]!, (string)beach["rolloff"]!);
        Assert.InRange((float)beach["listenerDistance"]!, editor.ListenerDistance - 0.5f, editor.ListenerDistance + 0.5f);
        // What the editor gives its player, from the game's own numbers and from its own: the same gain.
        var fromGame = new AmbientSound("beach", editor.File, (double)beach["length"]!, (float)beach["volume"]!, (string)beach["group"]!,
                                        (float)beach["spatialBlend"]!, (float)beach["minDistance"]!, (float)beach["listenerDistance"]!);
        _out.WriteLine($"gain: from the game's numbers {GameLoudness.Ambience(fromGame):0.#####}, from the editor's {GameLoudness.Ambience(editor):0.#####}");
        Assert.Equal(GameLoudness.Ambience(fromGame), GameLoudness.Ambience(editor), 4);
        Assert.True(File.Exists(editor.ClipPath), "the editor has no beach clip beside it: " + editor.ClipPath);

        // Control: the place without Keep beach audio has its AudioSource switched off.
        Travel(game, AmbienceToken(InGameSuitePacks.Ambience.BareKey), "_" + InGameSuitePacks.Ambience.BareObject);
        string bareLevel = "5_Levels/" + game.Ask("level").Split(' ').Last().Trim();
        var bare = Audio("ambbare", bareLevel + "/Audio Source");
        _out.WriteLine("control, the bare place: " + bare.ToString(Newtonsoft.Json.Formatting.None));
        Assert.False((bool)bare["active"]!, "control: the place without Keep beach audio has its beach AudioSource on");
        Assert.False((bool)bare["isPlaying"]!, "control: the place without Keep beach audio plays the beach");
    }

    /// <summary>
    /// S30: the game's seagulls as an object's effect with its settings changed are drawn as the game draws them: twice
    /// as many and half as big again (AmbGulls), at Scale 2 (AmbBigGulls), and on an object twice the size (AmbHeld) -
    /// S28's statistics for each, the game's against the preview's. With what the plugin gave the game's copy: its rate
    /// at Amount 2 read from the copy itself (<c>particles-json</c>), against the game's own system's (the control) and
    /// against what the editor makes of it (EffectSettingsOnSystem). And the sizes against what the author asked: Scale 2
    /// draws the birds twice as big as Scale 1, an object twice the size draws them as big as the game's own.
    /// </summary>
    [Fact]
    public void S30_A_seagull_effect_with_its_settings_changed_matches()
    {
        if (Off) return;
        var game = _s.InGame();
        var rec = RecordAmbience(game, out string level);

        // What the plugin made of Amount 2 on the copy, and the game's own system beside it.
        JObject Json(string id, string path) => JObject.Parse(File.ReadAllText(Regex.Match(game.Ask("particles-json " + id + " " + path), @"[A-Za-z]:\\.*$").Value.Trim()));
        var copy = Json("ambgulls", level + EffectOf(InGameSuitePacks.Ambience.Gulls));
        var own = Json("ambown", level + Ambient);
        string Rate(JObject j) => ((JObject)j["emission"]!["rateOverTime"]!).ToString(Newtonsoft.Json.Formatting.None);
        _out.WriteLine("the game's own rate: " + Rate(own));
        _out.WriteLine("the copy's at Amount 2: " + Rate(copy) + ", max particles " + copy["main"]!["maxParticles"]
                       + ", start size " + copy["main"]!["startSize"]!["constant"] + ", scale " + copy["transform"]!["localScale"]);
        var seagulls = GameParticleSystem.Vanilla("seagulls");
        var editorGulls = EffectSettingsOnSystem.Apply(seagulls, new EffectDef { Key = "", DisplayName = "", Template = SMSModForge.Shared.Effects.VanillaPrefix + "seagulls",
                                                                                   Amount = InGameSuitePacks.Ambience.GullsAmount, Size = InGameSuitePacks.Ambience.GullsSize });
        var editorRate = (JObject)editorGulls.Description["emission"]!["rateOverTime"]!;
        _out.WriteLine("the editor's at Amount 2: " + editorRate.ToString(Newtonsoft.Json.Formatting.None));
        var failures = new List<string>();
        var gameRate = (JObject)copy["emission"]!["rateOverTime"]!;
        var ownRate = (JObject)own["emission"]!["rateOverTime"]!;
        // Control: the copy's rate is not the game's own (Amount took).
        Assert.False((double)gameRate["constantMin"]! == (double)ownRate["constantMin"]! && (double)gameRate["constantMax"]! == (double)ownRate["constantMax"]!,
                     "control: the copy at Amount 2 has the game's own rate - Amount did nothing to it");
        foreach (var field in new[] { "mode", "constantMin", "constantMax" })
            if ((string?)gameRate[field] != (string?)editorRate[field] && !(double.TryParse((string?)gameRate[field], NumberStyles.Float, CultureInfo.InvariantCulture, out var gv)
                                                                          && Math.Abs(gv - (double)editorRate[field]!) < 1e-4))
                failures.Add($"the rate at Amount 2: the game's {field} {gameRate[field]}, the editor's {editorRate[field]}");

        Dictionary<string, (List<Moment> Moments, double OriginX, double OriginY)> preview = new();
        string packFolder = AmbiencePack;
        WindowHarness.Run(_ =>
        {
            var (p, vm) = AmbiencePreview(packFolder, InGameSuitePacks.Ambience.BeachKey);
            preview = PreviewFlocks(p, vm);
        });
        var gameOwn = Stats(Tracks(rec.Of(Ambient).Moments), rec.Of(Ambient).Moments.Count);
        foreach (var obj in new[] { InGameSuitePacks.Ambience.Gulls, InGameSuitePacks.Ambience.BigGulls, InGameSuitePacks.Ambience.Held })
        {
            var sys = rec.Of(EffectOf(obj));
            _out.WriteLine($"game system {sys.Path}: active {sys.Active}, at ({sys.X:0.###}, {sys.Y:0.###}), scale {sys.ScaleX:0.####} lossy {sys.LossyX:0.####}, {sys.Space}/{sys.Scaling}, layer {sys.Layer}");
            Assert.True(preview.ContainsKey(obj), $"the preview has no layer for {obj}'s effect");
            var g = Stats(Tracks(sys.Moments), sys.Moments.Count);
            var (pm, pox, poy) = preview[obj];
            _out.WriteLine($"{obj}'s origin: the game ({sys.X:0.###}, {sys.Y:0.###}), the preview ({pox:0.###}, {poy:0.###}); its full size against the game's own seagulls': {g.Full / gameOwn.Full:0.###}");
            SameFlock(obj, sys.Moments, pm, failures);
            if (Math.Abs(pox - sys.X) > 0.05 || Math.Abs(poy - sys.Y) > 0.05)
                failures.Add($"{obj}'s origin: the game ({sys.X:0.###}, {sys.Y:0.###}), the preview ({pox:0.###}, {poy:0.###})");
            // What the author asked for, in the game: Scale 2 twice the game's size, half as big again for Size 1.5, and an object's own
            // size no matter (within a tenth: the full size is the 95th percentile of a few dozen random cards).
            double asked = obj == InGameSuitePacks.Ambience.BigGulls ? InGameSuitePacks.Ambience.BigScale
                         : obj == InGameSuitePacks.Ambience.Gulls ? InGameSuitePacks.Ambience.GullsSize : 1;
            if (Math.Abs(g.Full / gameOwn.Full - asked) > 0.1 * asked)
                failures.Add($"{obj}: the game draws its birds {g.Full / gameOwn.Full:0.###} times as big as the game's own seagulls, the author asked for {asked}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// S32: an effect's Amount is "times as many", in the game (the controller's ruling on Task 6: S30 measured Amount 2 on
    /// the seagulls giving a third more and Amount 0 leaving a bird - the plugin multiplied a rate random between two
    /// constants through Unity's multiplier, which is its upper constant alone). The game's own seagulls are Amount 1:
    /// AmbGulls (Amount 2) has twice as many out, within a tenth (the counts are all but fixed in the game: no bootstrap widening),
    /// and AmbNoGulls (Amount 0) none ever. The copies' rates read back from the game (both constants doubled;
    /// both nought), and the preview's counts the same. Control: Amount 1 has birds. And, for the report, every one of
    /// the game's FX templates whose rate is random between two constants (what this fix changes).
    /// </summary>
    [Fact]
    public void S32_An_effects_Amount_is_times_as_many_in_the_game()
    {
        if (Off) return;
        var game = _s.InGame();
        var rec = RecordAmbience(game, out string level);
        JObject Rate(string id, string path)
            => (JObject)JObject.Parse(File.ReadAllText(Regex.Match(game.Ask("particles-json " + id + " " + path), @"[A-Za-z]:\\.*$").Value.Trim()))["emission"]!["rateOverTime"]!;
        var ownRate = Rate("amtown", level + Ambient);
        var twoRate = Rate("amttwo", level + EffectOf(InGameSuitePacks.Ambience.Gulls));
        var noneRate = Rate("amtnone", level + EffectOf(InGameSuitePacks.Ambience.NoGulls));
        string R(JObject r) => $"{r["mode"]} {r["constantMin"]}..{r["constantMax"]}";
        _out.WriteLine($"rates in the game: Amount 1 (the game's own) {R(ownRate)}, Amount 2 {R(twoRate)}, Amount 0 {R(noneRate)}");

        // The game's FX templates whose rate is random between two constants: what "times as many" changes.
        foreach (var t in SMSModForge.Shared.Effects.Catalog.Where(t => t.IsVanilla && t.Kind == SMSModForge.Shared.Effects.Kind.Particles))
        {
            try
            {
                string file = Regex.Match(game.Ask("particles " + t.GamePath), @"[A-Za-z]:\\.*$").Value.Trim();
                string? system = null;
                var modes = new List<string>();
                foreach (var line in File.ReadLines(file))
                {
                    if (line.StartsWith("== ", StringComparison.Ordinal)) system = line.Substring(3);
                    var m = Regex.Match(line, @"^  emission (on|off) rate=(\S+)");
                    if (m.Success) modes.Add($"{system?.Split('/').Last()}: {(m.Groups[2].Value.Contains("..") ? "two constants " : m.Groups[2].Value.StartsWith("curve") ? "a curve " : "constant ")}{m.Groups[2].Value}{(m.Groups[1].Value == "off" ? " (emission off)" : "")}");
                }
                if (modes.Any(x => x.Contains("two constants") || x.Contains("a curve")))
                    _out.WriteLine($"template {t.Id}: " + string.Join("; ", modes));
            }
            catch (BridgeError e) { _out.WriteLine($"template {t.Id}: {e.Message}"); }
        }

        Dictionary<string, (List<Moment> Moments, double OriginX, double OriginY)> preview = new();
        string packFolder = AmbiencePack;
        WindowHarness.Run(_ =>
        {
            var (p, vm) = AmbiencePreview(packFolder, InGameSuitePacks.Ambience.BeachKey);
            preview = PreviewFlocks(p, vm);
        });

        var failures = new List<string>();
        void Twice(string where, List<Moment> one, List<Moment> two)
        {
            var os = Stats(Tracks(one), one.Count);
            var ts = Stats(Tracks(two), two.Count);
            double ratio = ts.Count / os.Count;
            // How far the ratio may be from 2: a tenth of it. Not widened by the bootstrap over birds, whose spread of a count
            // (tracks of every length drawn again) is far wider than the game's counts are: 7.47 to 7.52 and 10.00 in every run.
            double within = 0.2;
            _out.WriteLine(FormattableString.Invariant($"{where}: Amount 1 {os.Count:0.00} out, Amount 2 {ts.Count:0.00} - {ratio:0.000} times as many (allowed 2 +- {within:0.000})"));
            Assert.True(os.Count > 3, $"control: {where}, Amount 1 has hardly any birds out ({os.Count:0.00})");
            if (Math.Abs(ratio - 2) > within) failures.Add(FormattableString.Invariant($"{where}: Amount 2 draws {ratio:0.000} times as many birds as Amount 1, not twice (allowed {within:0.000})"));
        }
        Twice("the game", rec.Of(Ambient).Moments, rec.Of(EffectOf(InGameSuitePacks.Ambience.Gulls)).Moments);
        Twice("the preview", preview[""].Moments, preview[InGameSuitePacks.Ambience.Gulls].Moments);
        int gameNone = rec.Of(EffectOf(InGameSuitePacks.Ambience.NoGulls)).Moments.Max(m => m.Birds.Count);
        int previewNone = preview.TryGetValue(InGameSuitePacks.Ambience.NoGulls, out var pn) ? pn.Moments.Max(m => m.Birds.Count) : 0;
        _out.WriteLine($"Amount 0: the most out at once in the game {gameNone}, in the preview {previewNone}");
        if (gameNone != 0) failures.Add($"Amount 0: the game has up to {gameNone} birds out");
        if (previewNone != 0) failures.Add($"Amount 0: the preview has up to {previewNone} birds out");
        // The copies' rates as the plugin left them: both constants times the Amount.
        if ((double)twoRate["constantMin"]! != 2 * (double)ownRate["constantMin"]! || (double)twoRate["constantMax"]! != 2 * (double)ownRate["constantMax"]!)
            failures.Add($"the rate at Amount 2 is {R(twoRate)}, the game's own {R(ownRate)}: not both constants doubled");
        if ((double)noneRate["constantMin"]! != 0 || (double)noneRate["constantMax"]! != 0)
            failures.Add($"the rate at Amount 0 is {R(noneRate)}, not nought");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// S33: an effect's Size, Lifetime and Speed are "times as big, as long, as fast", in the game, for every particle (the
    /// controller's ruling after S32: the plugin put them through Unity's multipliers, which of a curve random between two
    /// constants is the upper one alone - Size 2 on 0.5..1.5 gave 0.5..3). Some of the game's effects as an object's in the
    /// bare place, each twice: as it is (One), and at Size 2, Lifetime 2 and Speed 2 (Two). Each system's particles recorded:
    /// the mean start lifetime of its particles, their mean size, and the mean speed of the young ones (a tenth of their
    /// life or less, before gravity has much say) - the Two copy's against the One's, 2.0x within a tenth or four of the ratio's standard errors, for each curve
    /// that is random between two constants (the ruling's case; read from the copy itself). The One copy is the control:
    /// settings at 1. And, for the report, every one of the game's particle templates with such a start size, lifetime or
    /// speed, or such a velocity over its lifetime.
    /// </summary>
    [Fact]
    public void S33_An_effects_Size_Lifetime_and_Speed_are_times_as_much_in_the_game()
    {
        if (Off) return;
        var game = _s.InGame();
        Travel(game, AmbienceToken(InGameSuitePacks.Ambience.BareKey), "_" + InGameSuitePacks.Ambience.BareObject);
        string level = "5_Levels/" + game.Ask("level").Split(' ').Last().Trim();
        string File1(string said) => Regex.Match(said, @"[A-Za-z]:\\.*$").Value.Trim();
        // The system on the copy itself is named for its object (One.. / Two..): one name for both.
        static string Own(string name) => name.StartsWith("Effect " + InGameSuitePacks.Ambience.Id + ".", StringComparison.Ordinal) ? "(the copy itself)" : name;
        // Each system's curves (the `particles` dump's main line: "a..b" is two constants) by the system's own name.
        var gravities = new Dictionary<string, string>();
        Dictionary<string, (string Life, string Speed, string Size, string Vel)> Curves(string path)
        {
            gravities.Clear();
            var found = new Dictionary<string, (string, string, string, string)>();
            string? name = null;
            foreach (var line in File.ReadLines(File1(game.Ask("particles " + path))))
            {
                if (line.StartsWith("== ", StringComparison.Ordinal)) name = Own(line.Substring(3).Replace(" (off)", "").Split('/').Last());
                var m = Regex.Match(line, @"^  main .* lifetime=(\S+) speed=(\S+) size=(\S+)");
                if (m.Success && name != null) found[name] = (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, "");
                var gm = Regex.Match(line, @"^  main .* gravity=(\S+)");
                if (gm.Success && name != null) gravities[name] = gm.Groups[1].Value;
                var v = Regex.Match(line, @"^  velocity x=(\S+) y=(\S+)");
                if (v.Success && name != null && found.TryGetValue(name, out var c)) found[name] = (c.Item1, c.Item2, c.Item3, v.Groups[1].Value + "," + v.Groups[2].Value);
            }
            return found;
        }
        // Survey: the game's particle templates with a start size, lifetime or speed, or a velocity, random between two constants.
        foreach (var t in SMSModForge.Shared.Effects.Catalog.Where(t => t.IsVanilla && t.Kind == SMSModForge.Shared.Effects.Kind.Particles))
        {
            try
            {
                var two = Curves(t.GamePath).Where(kv => (kv.Value.Life + kv.Value.Speed + kv.Value.Size + kv.Value.Vel).Contains(".."))
                                            .Select(kv => $"{kv.Key}: lifetime {kv.Value.Life}, speed {kv.Value.Speed}, size {kv.Value.Size}{(kv.Value.Vel.Length > 0 ? ", velocity " + kv.Value.Vel : "")}").ToList();
                if (two.Count > 0) _out.WriteLine($"survey {t.Id}: " + string.Join("; ", two));
                var pairs = gravities.Where(kv => kv.Value.Contains("..")).Select(kv => $"{kv.Key}: gravity {kv.Value}").ToList();
                if (pairs.Count > 0) _out.WriteLine($"survey gravity {t.Id}: " + string.Join("; ", pairs));
            }
            catch (BridgeError e) { _out.WriteLine($"survey {t.Id}: {e.Message}"); }
        }

        // Each system's particles over a few seconds: (seed, age, life, size, speed).
        Dictionary<string, List<(string Seed, double Age, double Life, double Size, double Speed)>> Particles(string path)
        {
            var by = new Dictionary<string, List<(string, double, double, double, double)>>();
            var names = new Dictionary<int, string>();
            int current = -1;
            foreach (var line in File.ReadLines(File1(game.Ask("particles-record 6 " + path, 120))))
            {
                if (line.StartsWith("== ", StringComparison.Ordinal))
                {
                    var m = Regex.Match(line, @"^== (\d+) (.*?) active=");
                    names[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = Own(m.Groups[2].Value.Split('/').Last());
                }
                else if (line.StartsWith("s ", StringComparison.Ordinal)) current = int.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture);
                else if (line.StartsWith("p ", StringComparison.Ordinal))
                {
                    var f = Regex.Matches(line, @"(\w+)=(\S+)").ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);
                    var vel = Nums(f["vel"]);
                    string n = names[current];
                    if (!by.TryGetValue(n, out var list)) by[n] = list = new();
                    list.Add((f["seed"], double.Parse(f["age"], CultureInfo.InvariantCulture), double.Parse(f["life"], CultureInfo.InvariantCulture),
                              Nums(f["size"])[0], Math.Sqrt(vel.Sum(c => c * c))));
                }
            }
            return by;
        }
        // The means: each particle's start lifetime and its youngest speed once (by seed), the size over every sample.
        static (double Life, double Size, double Speed, int Particles, int Young, double LifeErr, double SizeErr, double SpeedErr) Means(List<(string Seed, double Age, double Life, double Size, double Speed)> l)
        {
            var bySeed = l.GroupBy(p => p.Seed).ToList();
            var young = bySeed.Select(g => g.OrderBy(p => p.Age).First()).Where(p => p.Age <= 0.1 * p.Life).ToList();
            var lives = bySeed.Select(g => g.First().Life).ToList();
            var sizes = bySeed.Select(g => g.Average(p => p.Size)).ToList();
            var speeds = young.Select(p => p.Speed).ToList();
            // A mean's own standard error over its mean (its relative chance spread): each particle once.
            static double Err(List<double> v)
            {
                if (v.Count < 2) return double.NaN;
                double m = v.Average();
                return m == 0 ? double.NaN : Math.Sqrt(v.Average(x => (x - m) * (x - m)) / v.Count) / Math.Abs(m);
            }
            return (lives.Average(), sizes.Average(), speeds.Count == 0 ? double.NaN : speeds.Average(), bySeed.Count, young.Count,
                    Err(lives), Err(sizes), Err(speeds));
        }

        var failures = new List<string>();
        int sizes = 0, lives = 0, speeds = 0;
        foreach (var t in InGameSuitePacks.Ambience.DoubledTemplates)
        {
            string onePath = level + "/One" + t, twoPath = level + "/Two" + t;
            var curves = Curves(onePath);
            var twoCurves = Curves(twoPath);
            var one = Particles(onePath);
            var two = Particles(twoPath);
            foreach (var (name, c) in curves)
            {
                if (!one.TryGetValue(name, out var o) || !two.TryGetValue(name, out var w) || o.Count == 0 || w.Count == 0)
                {
                    _out.WriteLine($"{t} / {name}: no particles out in one of the two ({c.Life} {c.Speed} {c.Size})");
                    continue;
                }
                var a = Means(o); var b = Means(w);
                var tc = twoCurves.TryGetValue(name, out var x2) ? x2 : default;
                _out.WriteLine(FormattableString.Invariant(
                    $"{t} / {name}: lifetime {c.Life} -> {tc.Life}, {b.Life / a.Life:0.000}x; size {c.Size} -> {tc.Size}, {b.Size / a.Size:0.000}x; speed {c.Speed} -> {tc.Speed}, {b.Speed / a.Speed:0.000}x (particles {a.Particles}/{b.Particles}, young {a.Young}/{b.Young})"));
                // 2.0 within a tenth of it, or four times the ratio's own chance spread (the two means' standard errors together:
                // a few dozen particles whose values are random between two constants), whichever is wider.
                void Hold(string what, string curve, double ratio, int n, double errA, double errB, ref int count)
                {
                    if (!curve.Contains("..") || n < 15 || double.IsNaN(ratio)) return;
                    count++;
                    double within = Math.Max(0.2, 4 * ratio * Math.Sqrt(Sq(errA) + Sq(errB)));
                    _out.WriteLine(FormattableString.Invariant($"   held: {what} {ratio:0.000}x, allowed 2 +- {within:0.000}"));
                    if (Math.Abs(ratio - 2) > within) failures.Add(FormattableString.Invariant($"{t} / {name}: {what} 2 gives {ratio:0.000} times the {what.ToLowerInvariant()} ({curve} became {(what == "Size" ? tc.Size : what == "Lifetime" ? tc.Life : tc.Speed)}), not twice (allowed {within:0.000})"));
                }
                Hold("Lifetime", c.Life, b.Life / a.Life, Math.Min(a.Particles, b.Particles), a.LifeErr, b.LifeErr, ref lives);
                Hold("Size", c.Size, b.Size / a.Size, Math.Min(a.Particles, b.Particles), a.SizeErr, b.SizeErr, ref sizes);
                Hold("Speed", c.Speed, b.Speed / a.Speed, Math.Min(a.Young, b.Young), a.SpeedErr, b.SpeedErr, ref speeds);
            }
        }
        _out.WriteLine($"held: {sizes} sizes, {lives} lifetimes, {speeds} speeds random between two constants");

        // Gravity sets the modifier of every particle: the rain's drops (0.2..2) at Gravity 0.7 are 0.7..0.7, read back from the
        // copy. Control: the rain as it is keeps 0.2..2.
        JObject Gravity(string obj) => (JObject)JObject.Parse(File.ReadAllText(File1(game.Ask(
            $"particles-json {obj.ToLowerInvariant()} {level}/{obj}/Effect {InGameSuitePacks.Ambience.Id}.{obj}/Particle System"))))["main"]!["gravityModifier"]!;
        var gSet = Gravity(InGameSuitePacks.Ambience.RainGravity);
        var gPlain = Gravity(InGameSuitePacks.Ambience.RainPlain);
        string G(JObject g) => $"{g["mode"]} {g["constantMin"]}..{g["constantMax"]}";
        _out.WriteLine($"the rain's drops' gravity: as it is {G(gPlain)}, at Gravity {InGameSuitePacks.Ambience.RainGravityValue} {G(gSet)}");
        Assert.True((string?)gPlain["mode"] == "TwoConstants" && Math.Abs((double)gPlain["constantMin"]! - 0.2) < 1e-4 && Math.Abs((double)gPlain["constantMax"]! - 2) < 1e-4,
                    "control: the rain as it is does not have its drops' gravity between 0.2 and 2: " + G(gPlain));
        foreach (var end in new[] { "constantMin", "constantMax" })
            if (Math.Abs((double)gSet[end]! - InGameSuitePacks.Ambience.RainGravityValue) > 1e-4)
                failures.Add($"Gravity {InGameSuitePacks.Ambience.RainGravityValue} leaves the rain's drops' gravity at {G(gSet)}: its {end} is not the setting");
        Assert.True(sizes > 0 && lives + speeds > 0, $"no effect here had a size ({sizes}) and a lifetime or speed ({lives}, {speeds}) random between two constants: nothing of the ruling was held");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// S34: the game's seagulls played on the screen (an effect played by a rule or a line, not on an object: the plugin's own
    /// Play, through the bridge's fx-play) are the game's own size, and Scale 2 twice it - the full size of the quads drawn (the
    /// 95th percentile of their larger side) against the place's own seagulls' (S28's recording). The copy on the screen
    /// hangs under a root of scale 1 (SMSModForge Effects), and a Local system ignores every parent's scale: its own is all.
    /// </summary>
    [Fact]
    public void S34_A_seagulls_effect_played_on_the_screen_is_the_games_size()
    {
        if (Off) return;
        var game = _s.InGame();
        var rec = RecordAmbience(game, out _);
        var seagulls = GameParticleSystem.Vanilla("seagulls");
        double own = Stats(Tracks(rec.Of(Ambient).Moments), rec.Of(Ambient).Moments.Count).Full;
        var full = new Dictionary<int, double>();
        try
        {
            foreach (int scale in new[] { 1, 2 })
            {
                var def = new JObject
                {
                    [SMSModForge.Shared.Effects.KeyField] = "screengulls" + scale,
                    [SMSModForge.Shared.Effects.TemplateField] = SMSModForge.Shared.Effects.VanillaPrefix + "seagulls",
                };
                if (scale != 1) def[SMSModForge.Shared.Effects.ScaleField] = scale;
                game.Ask("fx-play " + def.ToString(Newtonsoft.Json.Formatting.None));
            }
            game.Ask("wait 1", 10);
            foreach (int scale in new[] { 1, 2 })
            {
                string said = game.Ask("particles-record 3 SMSModForge Effects/Effect bridge.screengulls" + scale, 60);
                var r = ReadRecording(Regex.Match(said, @"[A-Za-z]:\\.*$").Value.Trim(), seagulls.TilesX, seagulls.TilesY);
                var sys = r.Systems.Single();
                full[scale] = Stats(Tracks(sys.Moments), sys.Moments.Count).Full;
                _out.WriteLine($"on the screen at Scale {scale}: {sys.Path}, scale {sys.ScaleX:0.####} lossy {sys.LossyX:0.####}, {sys.Scaling}; full size {full[scale]:0.####}, {full[scale] / own:0.###} times the place's own ({own:0.####})");
            }
        }
        finally { game.Ask("fx-clear"); }
        var failures = new List<string>();
        foreach (var (scale, size) in full)
            if (Math.Abs(size / own - scale) > 0.05 * scale)
                failures.Add($"the seagulls played on the screen at Scale {scale} are {size / own:0.###} times the game's own size, not {scale}");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>A bird read off a picture: the darkest of the pixels round its middle, the median of a ring round it (the
    /// place behind it), and whether that ring is the place's grey or the red picture at the birds' own order.</summary>
    private sealed record OnPicture(Bird Bird, int Dark, int Behind, string Over, int DarkGrey);

    /// <summary>
    /// The birds of a picture (BGRA, rows from the top, <paramref name="w"/> x <paramref name="h"/>, the screen's middle the
    /// camera's, <paramref name="ppu"/> pixels a unit) read where the birds are: each one's darkest pixel within half its
    /// smaller side of its middle, the ring at one to one and a half of its larger side - only birds with nothing else
    /// near, wholly on the picture, on the plateau of their alpha (0.6 or more, the game's is 0.643). The channel read is
    /// green over the grey, red over the red picture (what a darkening shows on either).
    /// </summary>
    private static List<OnPicture> ReadBirds(byte[] px, int w, int h, double ppu, List<Bird> birds)
    {
        var found = new List<OnPicture>();
        for (int i = 0; i < birds.Count; i++)
        {
            var b = birds[i];
            if (b.A < 0.6) continue;
            double big = Math.Max(b.W, b.H) * ppu, small = Math.Min(b.W, b.H) * ppu;
            // A card turned nearly edge-on is a sliver with no middle to read.
            if (small < 6) continue;
            double cx = w / 2.0 + b.X * ppu, cy = h / 2.0 - b.Y * ppu;
            if (cx - 1.6 * big < 0 || cy - 1.6 * big < 0 || cx + 1.6 * big >= w || cy + 1.6 * big >= h) continue;
            bool alone = true;
            for (int j = 0; j < birds.Count && alone; j++)
            {
                if (j == i) continue;
                var o = birds[j];
                double d = Math.Sqrt(Math.Pow((o.X - b.X) * ppu, 2) + Math.Pow((o.Y - b.Y) * ppu, 2));
                if (d < 1.6 * big + Math.Max(o.W, o.H) * ppu) alone = false;
            }
            if (!alone) continue;
            var ring = new List<(int R, int G, int B)>();
            int darkG = 255, darkR = 255;
            for (int y = (int)(cy - 1.6 * big); y <= (int)(cy + 1.6 * big); y++)
                for (int x = (int)(cx - 1.6 * big); x <= (int)(cx + 1.6 * big); x++)
                {
                    double d = Math.Sqrt((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy));
                    int k = (y * w + x) * 4;
                    if (d <= small / 2) { darkG = Math.Min(darkG, px[k + 1]); darkR = Math.Min(darkR, px[k + 2]); }
                    else if (d >= big && d <= 1.5 * big) ring.Add((px[k + 2], px[k + 1], px[k]));
                }
            if (ring.Count == 0) continue;
            int grey = ring.Count(c => Math.Abs(c.R - c.G) < 12 && Math.Abs(c.G - c.B) < 12);
            int red = ring.Count(c => c.R > c.G + 60);
            string over = grey >= ring.Count * 0.95 ? "grey" : red >= ring.Count * 0.95 ? "red" : "mixed";
            if (over == "mixed") continue;
            var channel = ring.Select(c => over == "grey" ? c.G : c.R).OrderBy(v => v).ToList();
            found.Add(new OnPicture(b, over == "grey" ? darkG : darkR, channel[channel.Count / 2], over, darkG));
        }
        return found;
    }

    /// <summary>sRGB to linear light.</summary>
    private static double Lin(double byteValue)
    {
        double c = byteValue / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    /// <summary>
    /// S31: how dark a bird is and what it is in front of, as the game draws it. The birds multiply what is behind them;
    /// the game blends in linear light (a bird at its alpha of 0.643 over a grey of 150 leaves about 93 there, where
    /// blending the screen's bytes would leave 54). In the game, the interface off and the post-processing off, time held
    /// still, its screen and the birds' quads at the same moment (several moments): each lone bird on the plateau of its
    /// alpha read off the screen - its darkest pixel against the grey round it. The preview's look on the card (the
    /// place lit as the look lights it, no post) at the game's 960x540, its birds read the same way, must leave the same
    /// darkest pixel within the tolerance the first run set; the processor's way is reported beside it. Control: the
    /// darkening the screen's bytes would give is outside it.
    /// <para/>
    /// And a bird over the red picture at the birds' own sorting order (0): darkening it (in front) or not (behind), in
    /// the game and in the preview - the place's own seagulls and an object's effect each on their own, as each renderer
    /// breaks the tie its own way (measured: the place's own behind, an effect's in front).
    /// </summary>
    [Fact]
    public void S31_The_seagulls_darken_and_sort_as_the_games()
    {
        if (Off) return;
        var game = _s.InGame();
        Travel(game, AmbienceToken(InGameSuitePacks.Ambience.BeachKey), "_" + InGameSuitePacks.Ambience.BeachObject);
        string level = "5_Levels/" + game.Ask("level").Split(' ').Last().Trim();
        var seagulls = GameParticleSystem.Vanilla("seagulls");
        string keep = Path.Combine(Path.GetDirectoryName(_s.Report)!, "ambience");
        Directory.CreateDirectory(keep);
        var hidden = new List<string> { "9_MainCanvas" };
        var gameBirds = new List<OnPicture>();
        int mipmaps = -1;
        string filter = "?";
        var gameRed = new List<(OnPicture Bird, string Kind)>();
        try
        {
            string canvases = game.Ask("find-all *Canvas*");
            hidden.AddRange(canvases.Substring(canvases.IndexOf(':') + 1).Split(" | ", StringSplitOptions.RemoveEmptyEntries)
                                     .Select(p => p.Trim()).Where(p => p.Contains(level + "/")));
            hidden.AddRange(OnBusts(game));
            foreach (var hide in hidden) game.Ask("set-active " + hide + " false");
            game.Ask("postfx off");
            // How the game reads the birds' picture when drawn small, and where the red picture is on the screen.
            var json = JObject.Parse(File.ReadAllText(Regex.Match(game.Ask("particles-json ambdark " + level + Ambient), @"[A-Za-z]:\\.*$").Value.Trim()));
            var material = (JObject)json["renderer"]!["material"]!;
            mipmaps = (int?)material["textureMipmaps"] ?? -1;
            filter = (string?)material["textureFilter"] ?? "?";
            _out.WriteLine($"the birds' picture in the game: {material["texture"]} {material["textureSize"]?.ToString(Newtonsoft.Json.Formatting.None)}, "
                           + $"{mipmaps} copies (1: none smaller), filter {material["textureFilter"]}, aniso {material["textureAniso"]}, bias {material["textureMipBias"]}");
            try { _out.WriteLine("the red picture: " + game.Ask("material " + level + "/" + InGameSuitePacks.Ambience.Tied)); }
            catch (BridgeError e) { _out.WriteLine("the red picture: " + e.Message); }
            for (int shot = 0; shot < 8 && (gameBirds.Count(b => b.Over == "grey") < 8 || gameRed.Count(x => x.Kind == OwnKind) < 3); shot++)
            {
                game.Ask("wait 1.7", 10);
                game.Ask("freeze on");
                game.Ask("wait 0.2", 10);
                string look = LookFolder(game.Ask("screen-look ambience-" + shot, 15));
                string said = game.Ask("particles-record 0 " + level, 30);
                game.Ask("freeze off");
                File.Copy(Path.Combine(look, "screen.png"), Path.Combine(keep, $"game-{shot}.png"), true);
                File.Copy(Regex.Match(said, @"[A-Za-z]:\\.*$").Value.Trim(), Path.Combine(keep, $"game-{shot}.txt"), true);
                var rec = ReadRecording(Path.Combine(keep, $"game-{shot}.txt"), seagulls.TilesX, seagulls.TilesY);
                var (w, h, px) = Png(Path.Combine(keep, $"game-{shot}.png"));
                var birds = rec.Systems.SelectMany(s => s.Moments.SelectMany(m => m.Birds)).ToList();
                var read = ReadBirds(px, w, h, h / (2 * rec.Ortho), birds);
                _out.WriteLine($"game shot {shot}: {w}x{h}, {birds.Count} birds, {read.Count} read: "
                               + string.Join(" ", read.Select(r => $"{r.Over}:{r.Dark}/{r.Behind}")));
                // Whose each bird over the red is: the systems are each a renderer of their own, and a tie is each one's.
                foreach (var r in read.Where(r => r.Over == "red"))
                {
                    string path = rec.Systems.First(s => s.Moments.Any(m => m.Birds.Contains(r.Bird))).Path;
                    _out.WriteLine($"   over the red, {r.Dark}/{r.Behind}: {path}");
                    gameRed.Add((r, path.EndsWith(Ambient, StringComparison.Ordinal) ? OwnKind : EffectKind));
                }
                gameBirds.AddRange(read);
            }
        }
        finally
        {
            game.Ask("freeze off");
            game.Ask("postfx on");
            foreach (var hide in hidden) game.Ask("set-active " + hide + " true");
        }

        string packFolder = AmbiencePack;
        var cardBirds = new List<OnPicture>();
        var wpfBirds = new List<OnPicture>();
        var redWhose = new List<string>();
        var cardRed = new List<(OnPicture Bird, string Kind)>();
        string? cardFailure = null;
        Assert.NotNull(PreviewBackdropManager.All.First(d => !d.IsNone).SceneWaited());
        WindowHarness.Run(_ =>
        {
            var (p, vm) = AmbiencePreview(packFolder, InGameSuitePacks.Ambience.BeachKey);
            var layers = AmbienceLayers(p, vm);
            double t = 0;
            p.AmbientClockForTests = () => t;
            for (int k = 0; k < 24 && (cardBirds.Count(b => b.Over == "grey") < 8 || cardRed.Count(x => x.Kind == OwnKind) < 3); k++)
            {
                t = PlacePreview.AmbientTestTime + k * 0.75 + 0.5 / 60;
                foreach (var l in layers.Values) l.InvalidateVisual();
                p.UpdateLayout();
                var whose = layers.SelectMany(kv => PreviewBirds(kv.Value).Select(b => (b, kv.Key))).ToList();
                var birds = whose.Select(x => x.b).ToList();
                var card = p.RenderStillOnCard(look: false, lights: true, width: 960, height: 540);
                if (card == null) { cardFailure = p.CardFailure; break; }
                var wpf = p.RenderStill(look: false, lights: true, width: 960, height: 540);
                var readCard = ReadBirds(card, 960, 540, 50, birds);
                if (readCard.Count > 0)
                {
                    SaveBgra(card, 960, 540, Path.Combine(keep, $"preview-card-{k}.png"));
                    if (wpf != null) SaveBgra(wpf, 960, 540, Path.Combine(keep, $"preview-wpf-{k}.png"));
                }
                cardBirds.AddRange(readCard);
                foreach (var r in readCard.Where(r => r.Over == "red"))
                {
                    string key = whose.First(x => x.b == r.Bird).Key;
                    redWhose.Add($"{r.Dark}/{r.Behind}: {(key.Length > 0 ? key + "'s effect" : "the place's own")}");
                    cardRed.Add((r, key.Length > 0 ? EffectKind : OwnKind));
                }
                if (wpf != null) wpfBirds.AddRange(ReadBirds(wpf, 960, 540, 50, birds));
            }
        });
        Assert.True(cardFailure == null, "the card drew nothing: " + cardFailure);
        foreach (var r in redWhose) _out.WriteLine("   the preview, over the red, " + r);
        string Of(IEnumerable<OnPicture> l) => string.Join(" ", l.Select(r => $"{r.Dark}/{r.Behind}"));
        var gGrey = gameBirds.Where(b => b.Over == "grey").ToList();
        var cGrey = cardBirds.Where(b => b.Over == "grey").ToList();
        var wGrey = wpfBirds.Where(b => b.Over == "grey").ToList();
        _out.WriteLine($"over the grey, darkest / behind: the game {Of(gGrey)}\n   the card {Of(cGrey)}\n   the processor {Of(wGrey)}");
        Assert.True(gGrey.Count >= 3, $"only {gGrey.Count} lone birds on their alpha's plateau over the grey in the game's shots");
        Assert.True(cGrey.Count >= 3, $"only {cGrey.Count} lone birds on their alpha's plateau over the grey in the preview");
        static double Median(IEnumerable<double> v) { var s = v.OrderBy(x => x).ToList(); return s.Count == 0 ? double.NaN : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2; }
        double gDark = Median(gGrey.Select(b => (double)b.Dark)), gSky = Median(gGrey.Select(b => (double)b.Behind));
        double cDark = Median(cGrey.Select(b => (double)b.Dark)), cSky = Median(cGrey.Select(b => (double)b.Behind));
        double wDark = Median(wGrey.Select(b => (double)b.Dark)), wSky = Median(wGrey.Select(b => (double)b.Behind));
        double gRatio = Lin(gDark) / Lin(gSky), cRatio = Lin(cDark) / Lin(cSky);
        // What blending the screen's bytes would leave over the game's grey with the game's birds' own darkening: the same share
        // of the bytes as the game leaves of the light (sky x (1 - a) against srgb(lin(sky) x (1 - a))).
        double bytes = gSky * gRatio;
        _out.WriteLine(FormattableString.Invariant(
            $"darkest pixel over the grey (medians): the game {gDark:0} over {gSky:0} (linear {gRatio:0.000}), the card {cDark:0} over {cSky:0} (linear {cRatio:0.000}), the processor {wDark:0} over {wSky:0}; blending the screen's bytes would leave {bytes:0}"));
        // Control: the measurement tells the two blends apart.
        Assert.True(Math.Abs(bytes - gDark) > 2 * AmbienceDarkTolerance, $"control: blending the screen's bytes would leave {bytes:0}, the game's darkest is {gDark:0} - too near to tell");
        var failures = new List<string>();
        // The card reads the birds' picture itself, never a smaller copy (PlaceSampling.Full), because the game keeps none.
        if (filter != "Point") failures.Add($"the game reads the birds' picture {filter}, not Point: the card's reading of it (PlaceSampling.Full: the nearest texel) is not the game's any more");
        if (mipmaps != 1) failures.Add($"the game's birds' picture has {mipmaps} copies, not just itself: the card's reading of it (PlaceSampling.Full) is not the game's any more");
        if (Math.Abs(cSky - gSky) > 4) failures.Add($"the grey behind the birds: the game's {gSky:0}, the card's {cSky:0}");
        if (Math.Abs(cDark - gDark) > AmbienceDarkTolerance)
            failures.Add($"a bird's darkest pixel over the grey: the game's {gDark:0}, the card's {cDark:0} (allowed {AmbienceDarkTolerance})");

        // The equal sorting order: a bird over the red picture at the birds' own order - each kind of renderer on its own (the
        // place's own system, made with the level; an object's effect, made with its object), as each breaks the tie its own way.
        bool? Front(IEnumerable<OnPicture> l) => !l.Any() ? null : Median(l.Select(b => (double)b.Dark / b.Behind)) < 0.85;
        foreach (var kind in new[] { OwnKind, EffectKind })
        {
            var g = gameRed.Where(x => x.Kind == kind).Select(x => x.Bird).ToList();
            var c = cardRed.Where(x => x.Kind == kind).Select(x => x.Bird).ToList();
            _out.WriteLine($"over the red picture at order 0, {kind}, darkest / behind: the game {Of(g)} (in front: {Front(g)}), the card {Of(c)} (in front: {Front(c)})");
            if (Front(g) is { } gf && Front(c) is { } cf && gf != cf)
                failures.Add($"at the same sorting order the game draws {kind} {(gf ? "in front of" : "behind")} the picture, the preview {(cf ? "in front of" : "behind")} it");
        }
        // The place's own must have been seen over it in both, or nothing was compared.
        if (!gameRed.Any(x => x.Kind == OwnKind) || !cardRed.Any(x => x.Kind == OwnKind))
            failures.Add("no bird of the place's own seagulls was read over the red picture in the game or the preview: the sorting was not compared");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private const string OwnKind = "the place's own seagulls", EffectKind = "an object's effect's";

    /// <summary>How far the preview's darkest bird pixel may be from the game's (levels of 255): set by the first run.</summary>
    private const int AmbienceDarkTolerance = 6;

    private static void SaveBgra(byte[] bgra, int w, int h, string path)
    {
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
