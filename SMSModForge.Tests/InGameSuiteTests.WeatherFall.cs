using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using Newtonsoft.Json.Linq;
using SMSModForge.Model;
using SMSModForge.Rendering;
using SMSModForge.View.Controls;
using SMSModForge.ViewModel;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// Step 2 of the place preview's ambience (after 1.10.1): the weather the preview's button plays, held to the game's. Each
/// weather's particles as the game draws them (S36), its sound's AudioSource (S37), and the runtime leaving no weather on a
/// place set to none after a rainy one (S38). The weather's colour is S35's.
/// </summary>
public sealed partial class InGameSuiteTests
{
    /// <summary>Each weather the button plays: its form, kind, the core the game (and the plugin) switches on, how long the game
    /// is recorded, and how long it runs before (a drop lives a second, a flake up to five).</summary>
    private static readonly (string Form, string Kind, string Core, double Seconds, double Warm)[] WeatherCores =
    {
        ("Outside", "Rain", "Weather_System_Outside/Prefab_Rainy_Day/Rain_Core", 4, 3),
        ("Outside", "Snow", "Weather_System_Outside/Prefab_Snowy_Day/Snow_Core", 8, 7),
        ("Inside", "Rain", "Weather_System_Inside/Prefab_Rainy_Day/Rain_Core", 4, 3),
        ("Inside", "Snow", "Weather_System_Inside/Prefab_Snowy_Day/Snow_Core", 8, 7),
    };

    /// <summary>What a drawn weather system is not held to: wing flaps and the lean (a bird's; none for a drop or a flake).</summary>
    private static readonly HashSet<int> DrawnWeatherSkip = new() { 10, 14 };

    /// <summary>What a stretched one (the rain) is not held to besides: the facing and its spread. A streak's facing is its width
    /// edge, under a pixel wide (0.003-0.007 units), whose lean out of the screen the game shows and the preview does not model
    /// (Task 7: invisible) - the game's spread 12 degrees, the preview's 3. Its length (along its fall) and width are held.</summary>
    private static readonly HashSet<int> StretchedWeatherSkip = new() { 10, 11, 12, 14 };

    /// <summary>
    /// How much faster each recorded system's particles aged than the recording's clock, over its own simulation speed: the
    /// recorder writes every particle every frame, and under the rain's thousand (frames of 22-25 ms) the game's particles
    /// advanced 9-12% more than the frame's clock said (the snow's, at 17 ms, 1%). The game's moments are put on the particles'
    /// own clock with it, so their speeds are a second of their simulation's, as the preview's are.
    /// </summary>
    private static Dictionary<string, double> AgeClock(string file)
    {
        var sims = new Dictionary<string, (string Path, double Sim)>();
        var rates = new Dictionary<string, List<double>>();
        var prev = new Dictionary<string, (double T, double Age)>();
        double t = 0;
        string cur = "";
        foreach (var line in File.ReadLines(file))
        {
            if (line.StartsWith("== ", StringComparison.Ordinal))
            {
                var m = Regex.Match(line, @"^== (\d+) (.*?) active=.*? simSpeed=(\S+)");
                if (m.Success) sims[m.Groups[1].Value] = (m.Groups[2].Value, double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
            }
            else if (line.StartsWith("f ", StringComparison.Ordinal))
                t = double.Parse(Regex.Match(line, @" t (\S+)").Groups[1].Value, CultureInfo.InvariantCulture);
            else if (line.StartsWith("s ", StringComparison.Ordinal)) cur = line.Split(' ')[1];
            else if (line.StartsWith("p ", StringComparison.Ordinal))
            {
                var seed = Regex.Match(line, @" seed=(\S+)").Groups[1].Value;
                double age = double.Parse(Regex.Match(line, @" age=(\S+)").Groups[1].Value, CultureInfo.InvariantCulture);
                string key = cur + ":" + seed;
                if (prev.TryGetValue(key, out var was) && t > was.T && age > was.Age)
                {
                    if (!rates.TryGetValue(cur, out var list)) rates[cur] = list = new List<double>();
                    list.Add((age - was.Age) / (t - was.T));
                }
                prev[key] = (t, age);
            }
        }
        return sims.ToDictionary(kv => kv.Value.Path, kv => rates.TryGetValue(kv.Key, out var r) && r.Count > 0 && kv.Value.Sim > 0 ? r.Average() / kv.Value.Sim : 1.0);
    }

    /// <summary>What a system drawn only through its trails (the winds, the inside drops) is not held to besides: the facing, its
    /// spread and how many are mirrored - its particles' own quads are never drawn; their trails are (Task 9c's checks).</summary>
    private static readonly HashSet<int> TrailOnlySkip = new() { 10, 11, 12, 13, 14 };

    /// <summary>
    /// The preview's weather as it draws it, a sixtieth apart from 3 s, each system's particles followed by their birth: a drawn
    /// system's by its drawn quads; one drawn only through its trails by the player's particles where its quads would be (the
    /// pivot's offset in) - what its trails are made from. With where each layer stands (the weather's place from the camera).
    /// </summary>
    private static Dictionary<string, (List<Moment> Moments, double OriginX, double OriginY)> PreviewWeatherFlocks(PlacePreview preview, double seconds)
    {
        double t = PlacePreview.AmbientTestTime;
        preview.AmbientClockForTests = () => t;
        var layers = preview.WeatherLayers.ToDictionary(l => l.System.Id);
        var flocks = layers.ToDictionary(kv => kv.Key, _ => new List<Moment>());
        var into = new List<GameParticle>();
        int steps = (int)Math.Round(seconds * 60);
        for (int k = 0; k <= steps; k++)
        {
            t = (PlacePreview.AmbientTestTime * 60 + k + 0.5) / 60;
            foreach (var l in layers.Values) l.InvalidateVisual();
            preview.UpdateLayout();
            double at = Math.Floor(t * 60) / 60;
            foreach (var (id, l) in layers)
            {
                if (l.System.DrawsParticles) { flocks[id].Add(new Moment(at, PreviewBirds(l, byKey: true))); continue; }
                GameParticles.At(l.System, at, l.Seed, into);
                double ppu = preview.ParticlePpu(l.System);
                var a = l.Anchor!.Value;
                var birds = new List<Bird>();
                foreach (var p in into)
                {
                    // Alive, seen or not (the inside drops are see-through, drawn only through their trails); not one out only for its trail.
                    if (p.Gone) continue;
                    double cx = a.X + ppu * (p.X + p.OffsetX), cy = a.Y - ppu * (p.Y + p.OffsetY);
                    birds.Add(new Bird(p.Key, (cx - 960) / 100, (540 - cy) / 100, p.Width * ppu / 100, p.Height * ppu / 100, 90, false, 0, p.A));
                }
                flocks[id].Add(new Moment(at, birds));
            }
        }
        return flocks.ToDictionary(kv => kv.Key, kv =>
        {
            var o = layers[kv.Key].Anchor!.Value;
            return (kv.Value, (o.X - 960) / 100, (540 - o.Y) / 100);
        });
    }

    /// <summary>
    /// S36: each weather the preview's button plays falls as the game's does - for each of the four (rain and snow, Outside and
    /// Inside), every system of the core the game switches on, recorded as the game draws it, against the preview's with that
    /// weather: where its system stands from the camera, how many are out, how big (a streak's length and width, a flake's
    /// size), how fast, the band they fall in, and (for those drawn) which way their pictures face. S28's statistics and
    /// tolerances; a system drawn only through its trails (the winds, the inside drops) by its particles, what its trails are
    /// made from. Controls: the core switched off in the game has nothing out; for each system, the preview's own flock at 0.79
    /// of its size about its place MUST fail the same comparison.
    /// </summary>
    [Fact]
    public void S36_Each_weather_falls_in_the_preview_as_in_the_game()
    {
        if (Off) return;
        var game = _s.InGame();
        Travel(game, AmbienceToken(InGameSuitePacks.Ambience.DryKey), "_" + InGameSuitePacks.Ambience.DryObject);
        game.Ask("set rainy-day false");
        game.Ask("set snowy-day false");
        string keep = Path.Combine(Path.GetDirectoryName(_s.Report)!, "ambience");
        Directory.CreateDirectory(keep);
        var recorded = new Dictionary<(string, string), Recording>();
        var clocks = new Dictionary<(string, string), Dictionary<string, double>>();
        foreach (var w in WeatherCores)
        {
            // Control: the core off has nothing out.
            string off = game.Ask("particles-record 0 " + w.Core, 30);
            var offRec = ReadRecording(Regex.Match(off, @"[A-Za-z]:\\.*$").Value.Trim(), 1, 1);
            Assert.True(offRec.Systems.All(s => !s.Active), $"control: {w.Form} {w.Kind}'s core is on with no weather");
            game.Ask("set-active " + w.Core + " true");
            try
            {
                game.Ask(FormattableString.Invariant($"wait {w.Warm}"), 60);
                string said = game.Ask(FormattableString.Invariant($"particles-record {w.Seconds} {w.Core}"), 600);
                string file = Path.Combine(keep, "weather-" + w.Form + w.Kind + ".txt");
                File.Copy(Regex.Match(said, @"[A-Za-z]:\\.*$").Value.Trim(), file, true);
                recorded[(w.Form, w.Kind)] = ReadRecording(file, 1, 1);
                clocks[(w.Form, w.Kind)] = AgeClock(file);
                _out.WriteLine($"{w.Form} {w.Kind}: recorded {said}; the particles' clock against the recording's: "
                               + string.Join(", ", clocks[(w.Form, w.Kind)].Select(kv => kv.Key.Split('/').Last() + " " + kv.Value.ToString("0.000", CultureInfo.InvariantCulture))));
            }
            finally { game.Ask("set-active " + w.Core + " false"); }
        }

        var preview = new Dictionary<(string, string), Dictionary<string, (List<Moment> Moments, double OriginX, double OriginY)>>();
        string packFolder = AmbiencePack;
        WindowHarness.Run(_ =>
        {
            foreach (var w in WeatherCores)
            {
                var (p, _) = AmbiencePreview(packFolder, w.Form == "Outside" ? InGameSuitePacks.Ambience.OutsideKey : InGameSuitePacks.Ambience.InsideKey);
                p.Weather = w.Kind == "Rain" ? PreviewWeather.Rain : PreviewWeather.Snow;
                p.UpdateLayout();
                WindowHarness.Pump();
                p.UpdateLayout();
                preview[(w.Form, w.Kind)] = PreviewWeatherFlocks(p, w.Seconds);
            }
        });

        var failures = new List<string>();
        foreach (var w in WeatherCores)
        {
            var rec = recorded[(w.Form, w.Kind)];
            var flocks = preview[(w.Form, w.Kind)];
            Assert.True(flocks.Count > 0, $"the preview plays no system for {w.Form} {w.Kind}");
            foreach (var (id, (pm, ox, oy)) in flocks)
            {
                var sys = GameParticleSystem.Vanilla(id);
                var g = rec.Systems.FirstOrDefault(s => s.Path == sys.ScenePath || s.Path.EndsWith("/" + sys.ScenePath, StringComparison.Ordinal));
                Assert.True(g != null, $"{w.Form} {w.Kind}: the game recorded no {sys.ScenePath} (it recorded {string.Join(", ", rec.Systems.Select(s => s.Path))})");
                Assert.True(g!.Active, $"{w.Form} {w.Kind}: {id} is off in the game with its core on");
                string what = $"{w.Form} {w.Kind}: {id}";
                _out.WriteLine($"{what}: the system's place from the camera: the game ({g.X:0.###}, {g.Y:0.###}), the preview ({ox:0.###}, {oy:0.###})");
                if (Math.Abs(ox - g.X) > 0.05 || Math.Abs(oy - g.Y) > 0.05)
                    failures.Add($"{what}: the system's place, the game ({g.X:0.###}, {g.Y:0.###}), the preview ({ox:0.###}, {oy:0.###})");
                var skip = !sys.DrawsParticles ? TrailOnlySkip : sys.RenderStretch ? StretchedWeatherSkip : DrawnWeatherSkip;
                // The game's on its particles' own clock, and only its living particles (one out only for its trail is a quad of
                // no size that stays put: half the wind's).
                double clock = clocks[(w.Form, w.Kind)].TryGetValue(g.Path, out var c) ? c : 1.0;
                var gm = g.Moments.Select(m => new Moment(m.T * clock, m.Birds.Where(b => b.W > 1e-9 || b.H > 1e-9).ToList())).ToList();
                // A small sample (under a hundred of the game's particles followed): its count by chance too.
                bool few = gm.SelectMany(m => m.Birds).Select(b => b.Id).Distinct().Count() < 100;
                failures.AddRange(CompareFlock(what, gm, pm, skip: skip, countByChance: few));
                // Control: the preview's own at 0.79 of its size about its place must not pass for the game's.
                var small = pm.Select(m => new Moment(m.T, m.Birds.Select(b => b with
                {
                    X = ox + 0.79 * (b.X - ox), Y = oy + 0.79 * (b.Y - oy), W = b.W * 0.79, H = b.H * 0.79,
                }).ToList())).ToList();
                var caught = CompareFlock("control, " + what + " at 0.79", gm, small, say: false, skip: skip, countByChance: few);
                _out.WriteLine($"control, {what} at 0.79 of its size: caught by {caught.Count}" + (caught.Count > 0 ? ": " + string.Join(" | ", caught) : ""));
                Assert.True(caught.Count > 0, $"control: {what} drawn at 0.79 of its size passes for the game's - the comparison cannot tell");
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// S37: each weather's sound is the game's: the AudioSource under each core - its clip, length, volume, mixer group, how 2D
    /// it is, its falloff, how far the listener is - is what the editor plays from (VanillaAmbience/sounds.json, as
    /// AmbientSound reads it), and the gain the editor gives it from its own numbers is the gain from the game's. No sound is
    /// turned on (the game is muted). Control: with its core off, the source is not playing.
    /// </summary>
    [Fact]
    public void S37_Each_weathers_sound_is_the_games()
    {
        if (Off) return;
        var game = _s.InGame();
        Travel(game, AmbienceToken(InGameSuitePacks.Ambience.DryKey), "_" + InGameSuitePacks.Ambience.DryObject);
        JObject Audio(string id, string path) => JObject.Parse(File.ReadAllText(Regex.Match(game.Ask("audio-json " + id + " " + path), @"[A-Za-z]:\\.*$").Value.Trim()));
        var sounds = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "VanillaAmbience", "sounds.json")));
        foreach (var w in WeatherCores)
        {
            string id = w.Kind.ToLowerInvariant() + w.Form;
            var editor = AmbientSound.Vanilla(id);
            Assert.True(editor != null, "the editor has no sound " + id);
            var ours = (JObject)sounds[id]!;
            var offSource = Audio(id + "off", w.Core + "/Audio Source");
            Assert.False((bool)offSource["isPlaying"]!, $"control: {id}'s source plays with its core off");
            game.Ask("set-active " + w.Core + " true");
            JObject on;
            try
            {
                game.Ask("wait 0.5", 10);
                on = Audio(id, w.Core + "/Audio Source");
            }
            finally { game.Ask("set-active " + w.Core + " false"); }
            _out.WriteLine($"{id}: the game {on.ToString(Newtonsoft.Json.Formatting.None)}");
            Assert.True((bool)on["active"]! && (bool)on["isPlaying"]! && (bool)on["loop"]!, $"{id} is not playing, looping, with its core on");
            Assert.Equal((string)ours["clip"]!, (string)on["clip"]!);
            Assert.Equal((double)ours["length"]!, (double)on["length"]!, 2);
            Assert.Equal(editor!.Group, (string)on["group"]!);
            Assert.Equal(editor.Volume, (float)on["volume"]!, 4);
            Assert.Equal(editor.SpatialBlend, (float)on["spatialBlend"]!, 4);
            Assert.Equal(editor.MinDistance, (float)on["minDistance"]!, 3);
            Assert.Equal((string)ours["rolloff"]!, (string)on["rolloff"]!);
            Assert.InRange((float)on["listenerDistance"]!, editor.ListenerDistance - 0.5f, editor.ListenerDistance + 0.5f);
            var fromGame = new AmbientSound(id, editor.File, (double)on["length"]!, (float)on["volume"]!, (string)on["group"]!,
                                            (float)on["spatialBlend"]!, (float)on["minDistance"]!, (float)on["listenerDistance"]!);
            Assert.Equal(GameLoudness.Ambience(fromGame), GameLoudness.Ambience(editor), 4);
            Assert.True(File.Exists(editor.ClipPath), "the editor has no clip beside it: " + editor.ClipPath);
        }
    }

    /// <summary>
    /// S38: a place set to no weather has none after a rainy one. With the game's rain on (rainy-day), a pack place set to
    /// Outside has the outside rain switched on by the plugin (the control: the plugin turns it on); then, travelling to a
    /// place set to none, no weather core is on there. The plugin's WeatherRuntime only ever switched cores on, leaving the
    /// game to switch them off.
    /// </summary>
    [Fact]
    public void S38_A_place_set_to_no_weather_has_none_after_a_rainy_one()
    {
        if (Off) return;
        var game = _s.InGame();
        bool On(string core)
        {
            string said = game.Ask("particles-record 0 " + core, 30);
            return ReadRecording(Regex.Match(said, @"[A-Za-z]:\\.*$").Value.Trim(), 1, 1).Systems.Any(s => s.Active);
        }
        string outsideRain = WeatherCores.First(w => w.Form == "Outside" && w.Kind == "Rain").Core;
        string insideRain = WeatherCores.First(w => w.Form == "Inside" && w.Kind == "Rain").Core;
        game.Ask("set rainy-day true");
        try
        {
            Travel(game, AmbienceToken(InGameSuitePacks.Ambience.OutsideKey), "_" + InGameSuitePacks.Ambience.OutsideObject);
            game.Ask("wait 1", 10);
            bool onOutside = On(outsideRain);
            _out.WriteLine($"rain in the place set to Outside: outside rain {(onOutside ? "on" : "off")}");
            Assert.True(onOutside, "control: the plugin did not switch the outside rain on in a place set to Outside while it rains");

            Travel(game, AmbienceToken(InGameSuitePacks.Ambience.DryKey), "_" + InGameSuitePacks.Ambience.DryObject);
            game.Ask("wait 1", 10);
            bool stillOutside = On(outsideRain), stillInside = On(insideRain);
            _out.WriteLine($"then the place set to none: outside rain {(stillOutside ? "on" : "off")}, inside rain {(stillInside ? "on" : "off")}");
            Assert.False(stillOutside, "the outside rain carried into the place set to no weather");
            Assert.False(stillInside, "the inside rain is on in the place set to no weather");
        }
        finally
        {
            game.Ask("set rainy-day false");
            foreach (var w in WeatherCores) game.Ask("set-active " + w.Core + " false");
        }
    }
}
