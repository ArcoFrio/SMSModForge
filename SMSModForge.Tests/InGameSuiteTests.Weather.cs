using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using SMSModForge.Rendering;
using SMSModForge.Rendering.Gpu;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The weathers' colour, held to the game (the ambience plan's step 2, 2026-11-30): what the game's post-processing
/// runs with while each weather's Volume is on, and the picture it makes.
/// </summary>
public sealed partial class InGameSuiteTests
{
    /// <summary>The game's weathers: the form and kind, the core the game switches on for it, the colour Volume under
    /// that core, and the particle systems beside it (switched off for the captures: they are the only thing drawn
    /// into the flares' left-out layers' picture, and they move).</summary>
    public static readonly (string Form, string Kind, string Core, string Volume, string[] Particles)[] Weathers =
    {
        ("Outside", "Rain", "Weather_System_Outside/Prefab_Rainy_Day/Rain_Core", "rainy_day_vol", new[] { "CFXR4 Rain Falling (Intense)" }),
        ("Outside", "Snow", "Weather_System_Outside/Prefab_Snowy_Day/Snow_Core", "Snowy_day_vol", new[] { "CFXR4 Snow Falling", "CFXR4 Wind Trails(Clone)" }),
        ("Inside", "Rain", "Weather_System_Inside/Prefab_Rainy_Day/Rain_Core", "Rain_Vol_Interior", new[] { "CFXR4 Rain Falling", "Particle System" }),
        ("Inside", "Snow", "Weather_System_Inside/Prefab_Snowy_Day/Snow_Core", "Rain_Vol_Interior", new[] { "CFXR4 Snow Falling", "CFXR4 Wind Trails(Clone)" }),
    };

    /// <summary>The shipped weathers' settings (<see cref="GamePost.Settings.ForWeather"/>'s files), in the repository.</summary>
    private static string WeatherFile(string form, string kind)
        => Path.Combine(GameRun.RepoRoot(), "SMSModForge", "Resources", "VanillaAmbience", "grading-" + form + kind + ".json");

    /// <summary>A material-dump: its keywords and each Float, Int and Vector by name (the first of a name), as
    /// backdrop-from-game.py reads it.</summary>
    private static (List<string> Keywords, Dictionary<string, float[]> Values) MaterialDump(string path)
    {
        var keywords = new List<string>();
        var values = new Dictionary<string, float[]>();
        foreach (var line in File.ReadAllLines(path))
        {
            if (line.StartsWith("material ", StringComparison.Ordinal) && line.Contains(" keywords: ") && keywords.Count == 0)
                keywords.AddRange(line.Substring(line.IndexOf(" keywords: ", StringComparison.Ordinal) + 11).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var m = Regex.Match(line, @"^\s+(Float|Vector|Int) (\w+) = (.*)$");
            if (m.Success && !values.ContainsKey(m.Groups[2].Value))
                values[m.Groups[2].Value] = m.Groups[3].Value.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        }
        return (keywords, values);
    }

    /// <summary>What rt-save and texture-save write (<see cref="Floats"/>) as a target: RGBA floats, rows from the bottom.</summary>
    private static GamePost.Target FloatTarget(string path)
    {
        var (w, h, px) = Floats(path);
        var t = new GamePost.Target(w, h);
        Buffer.BlockCopy(px, 0, t.Px, 0, px.Length * 4);
        return t;
    }

    /// <summary>
    /// Each weather's colour Volume, as the place preview's weather plays it, is what the game runs: in the PC's room,
    /// each weather's core switched on through the bridge (its particles off), the game's post-processing read -
    /// every active Volume and its overrides, URP's grading table, Beautify's and UberPost's values, Beautify's own LUT
    /// as the card reads it - and its picture: the camera's frame with the post-processing off, and the screen with
    /// it on, at the same frozen moment. Written to the looks folder (weather-*); Tools/Game/backdrop-from-game.py
    /// --weather makes VanillaAmbience/grading-&lt;Form&gt;&lt;Kind&gt;.json and its LUT picture from it, and this holds
    /// the shipped files to the game: each the game's values and keywords, its LUT to the byte, URP's table the
    /// level's own; and the game's frame through the preview's post-processing with the shipped settings (on the
    /// processor over the whole screen, on the card over the bust preview's frame) is the game's screen.
    /// Controls: with no weather on, the capture is today's backdrop's (Resources/Backdrops/MyRoom) and only
    /// Core_Volume is active; a weather's frame through the clear settings is not its screen.
    /// </summary>
    [Fact]
    public void S35_Each_weathers_colour_Volume_is_the_shipped_one()
    {
        if (Off) return;
        var game = _s.InGame();
        game.Ask("wait 8", 20);
        const string Buttons = "5_Levels/5_MyRoom/PlayerRoom_ButtonCanvas";
        var folders = new Dictionary<string, string>();
        // What the post-processing runs with now, and its picture: into a look's folder named for it.
        void Capture(string name, string? lutTexture)
        {
            game.Ask("wait 0.5", 10);
            game.Ask("volume-settings", 20);
            File.Copy(Path.Combine(game.BridgeFolder, "volumes.txt"), Path.Combine(game.BridgeFolder, "w-volumes.txt"), true);
            game.Ask("rt-save _InternalGradingLut w-post-lut.bin", 20);
            game.Ask("material-dump Hidden/Kronnect/Beautify", 20);
            File.Copy(Path.Combine(game.BridgeFolder, "material-dump.txt"), Path.Combine(game.BridgeFolder, "w-post-beautify.txt"), true);
            game.Ask("material-dump Hidden/Universal Render Pipeline/UberPost", 20);
            File.Copy(Path.Combine(game.BridgeFolder, "material-dump.txt"), Path.Combine(game.BridgeFolder, "w-post-uberpost.txt"), true);
            string? lutSaid = lutTexture != null ? game.Ask("texture-save " + lutTexture + " w-beautify-lut.bin", 20) : null;
            game.Ask("freeze on");
            game.Ask("postfx off");
            game.Ask("wait 0.3", 10);
            game.Ask("rt-save _CameraTarget w-frame.bin", 20);
            game.Ask("postfx on");
            game.Ask("wait 0.3", 10);
            string folder = LookFolder(game.Ask("screen-look weather-" + name, 15));
            game.Ask("freeze off");
            foreach (var (from, to) in new[] { ("w-volumes.txt", "volumes.txt"), ("w-post-lut.bin", "post-lut.bin"), ("w-post-beautify.txt", "post-beautify.txt"),
                                               ("w-post-uberpost.txt", "post-uberpost.txt"), ("w-frame.bin", "frame.bin") })
                File.Copy(Path.Combine(game.BridgeFolder, from), Path.Combine(folder, to), true);
            if (lutSaid != null)
            {
                // The texture as the card reads it, and how it is sampled (its format, filter, wrap, mipmaps).
                File.Copy(Path.Combine(game.BridgeFolder, "w-beautify-lut.bin"), Path.Combine(folder, "beautify-lut.bin"), true);
                File.WriteAllText(Path.Combine(folder, "beautify-lut.txt"), lutSaid);
            }
            folders[name] = folder;
        }
        // The LUT a weather's Volume names (its Beautify's lutTexture).
        string? LutOf(string volumesTxt, string volume)
        {
            var effect = File.ReadAllLines(volumesTxt).SkipWhile(l => !(l.StartsWith("volume ", StringComparison.Ordinal) && l.Contains("/" + volume + " ")))
                             .Skip(1).FirstOrDefault(l => l.StartsWith("  effect Beautify", StringComparison.Ordinal));
            var m = effect == null ? null : Regex.Match(effect, @"lutTexture=([^;]+)");
            return m is { Success: true } ? m.Groups[1].Value.Trim() : null;
        }
        try
        {
            game.Ask("set-active 9_MainCanvas false");
            game.Ask("set-active " + Buttons + " false");
            Capture("clear", null);
            foreach (var (form, kind, core, volume, particles) in Weathers)
            {
                foreach (var p in particles) game.Ask("set-active " + core + "/" + p + " false");
                game.Ask("set-active " + core + " true");
                try
                {
                    // Which LUT its Volume names, then everything with it read too.
                    game.Ask("wait 0.5", 10);
                    game.Ask("volume-settings", 20);
                    Capture(form + kind, LutOf(Path.Combine(game.BridgeFolder, "volumes.txt"), volume));
                }
                finally
                {
                    game.Ask("set-active " + core + " false");
                    foreach (var p in particles) game.Ask("set-active " + core + "/" + p + " true");
                }
            }
            Capture("clear-after", null);
        }
        finally
        {
            game.Ask("freeze off");
            game.Ask("postfx on");
            game.Ask("set-active " + Buttons + " true");
            game.Ask("set-active 9_MainCanvas true");
        }
        foreach (var (name, folder) in folders) _out.WriteLine($"{name}: {folder}");

        var failures = new List<string>();
        string shippedRoom = Path.Combine(GameRun.RepoRoot(), "SMSModForge", "Resources", "Backdrops", "MyRoom");
        var room = PreviewBackdrop.Load(shippedRoom);
        var roomPost = JObject.Parse(File.ReadAllText(Path.Combine(shippedRoom, "post.json")));
        var clear = MaterialDump(Path.Combine(folders["clear"], "post-beautify.txt"));
        var clearUber = MaterialDump(Path.Combine(folders["clear"], "post-uberpost.txt"));
        var clearTable = FloatTarget(Path.Combine(folders["clear"], "post-lut.bin"));
        string[] Volumes(string name) => File.ReadAllLines(Path.Combine(folders[name], "volumes.txt")).Where(l => l.StartsWith("volume ", StringComparison.Ordinal)).ToArray();
        bool SameValues(Dictionary<string, float[]> a, Dictionary<string, float[]> b, out string differs)
        {
            var keys = a.Keys.Union(b.Keys).Where(k => !(a.TryGetValue(k, out var x) && b.TryGetValue(k, out var y) && x.SequenceEqual(y))).ToList();
            differs = string.Join(", ", keys);
            return keys.Count == 0;
        }
        Dictionary<string, float[]> ValuesOf(JToken? values)
            => ((JObject?)values ?? new JObject()).Properties().ToDictionary(p => p.Name, p => p.Value.ToObject<float[]>()!);

        // The controls: no weather on - only the game's own Volume, and the post-processing today's backdrop's.
        foreach (var name in new[] { "clear", "clear-after" })
        {
            var vols = Volumes(name);
            _out.WriteLine($"{name}: {string.Join(" | ", vols)}");
            if (vols.Length != 1 || !vols[0].StartsWith("volume Core_Volume ", StringComparison.Ordinal))
                failures.Add($"{name}: the active Volumes are {string.Join(" | ", vols)}, not Core_Volume alone");
            var b = MaterialDump(Path.Combine(folders[name], "post-beautify.txt"));
            var u = MaterialDump(Path.Combine(folders[name], "post-uberpost.txt"));
            if (!SameValues(b.Values, ValuesOf(roomPost["beautify"]!["values"]), out var bd) || !b.Keywords.SequenceEqual(roomPost["beautify"]!["keywords"]!.Values<string>()))
                failures.Add($"{name}: Beautify's values are not the shipped backdrop's ({bd})");
            if (!SameValues(u.Values, ValuesOf(roomPost["uberpost"]!["values"]), out var ud))
                failures.Add($"{name}: UberPost's values are not the shipped backdrop's ({ud})");
            var table = FloatTarget(Path.Combine(folders[name], "post-lut.bin"));
            int off = Enumerable.Range(0, table.Px.Length).Count(i => i % 4 != 3 && Math.Abs(table.Px[i] - room.GradingTable[i]) > 0.5f / 255f);
            if (off > 0) failures.Add($"{name}: URP's grading table is not the shipped backdrop's at {off} values");
        }

        // Each weather: its Volume on, URP left as it is, Beautify's values and LUT the shipped file's.
        foreach (var (form, kind, _, volume, _) in Weathers)
        {
            string name = form + kind;
            var vols = Volumes(name);
            _out.WriteLine($"{name}: {string.Join(" | ", vols)}");
            if (!vols.Any(l => l.Contains("/" + volume + " ") && l.Contains("global=True")))
                failures.Add($"{name}: its Volume {volume} is not active and global ({string.Join(" | ", vols)})");
            var b = MaterialDump(Path.Combine(folders[name], "post-beautify.txt"));
            var u = MaterialDump(Path.Combine(folders[name], "post-uberpost.txt"));
            var table = FloatTarget(Path.Combine(folders[name], "post-lut.bin"));
            bool urpSame = SameValues(u.Values, clearUber.Values, out var urpDiffers) && table.Px.SequenceEqual(clearTable.Px);
            bool changed = !SameValues(b.Values, clear.Values, out var changes) || !b.Keywords.SequenceEqual(clear.Keywords);
            _out.WriteLine($"{name}: Beautify changes {changes}; keywords {string.Join(" ", b.Keywords.Except(clear.Keywords))}; URP's grading {(urpSame ? "as it is" : "CHANGED " + urpDiffers)}");
            if (!urpSame) failures.Add($"{name}: the Volume changes URP's grading ({urpDiffers}) - the preview keeps the level's table");
            string file = WeatherFile(form, kind);
            if (!changed)
            {
                if (File.Exists(file)) failures.Add($"{name}: the game's Volume changes nothing, but {file} is shipped");
                continue;
            }
            if (!File.Exists(file)) { failures.Add($"{name}: no {file} - run Tools/Game/backdrop-from-game.py --weather on the looks folder"); continue; }
            var shipped = JObject.Parse(File.ReadAllText(file));
            if (!SameValues(b.Values, ValuesOf(shipped["beautify"]!["values"]), out var sd) || !b.Keywords.SequenceEqual(shipped["beautify"]!["keywords"]!.Values<string>()))
                failures.Add($"{name}: the shipped Beautify values are not the game's ({sd})");
            var settings = GamePost.Settings.FromWeatherFile(file);
            if (settings.UnreadKeywords.Count > 0) failures.Add($"{name}: keywords no program here is for: {string.Join(" ", settings.UnreadKeywords)}");
            string lutPath = Path.Combine(folders[name], "beautify-lut.bin");
            if (settings.Lut == null || !File.Exists(lutPath)) failures.Add($"{name}: Beautify's LUT is {(settings.Lut == null ? "not shipped" : "not captured")}");
            else
            {
                var lut = FloatTarget(lutPath);
                int off = Enumerable.Range(0, lut.Px.Length).Count(i => i % 4 != 3 && Math.Abs(lut.Px[i] - settings.Lut[i]) > 1e-6f);
                if (lut.W != settings.LutW || lut.H != settings.LutH || off > 0) failures.Add($"{name}: the shipped LUT is not the game's ({lut.W}x{lut.H}, {off} values off)");
            }
        }

        // The pictures: the game's frame through the preview's post-processing, against the game's screen.
        // On the processor, the whole screen; on the card, the bust preview's frame of it (GpuPost.Present).
        using var cardPost = GpuPost.TryCreate() ?? throw new InvalidOperationException("no graphics card device");
        var scene = new BackdropScene(room);
        const int N = BackdropRender.FrameSize;
        (double Within1, double Within3, double CardWithin3) Against(string name, GamePost.Settings s)
        {
            var frame = FloatTarget(Path.Combine(folders[name], "frame.bin"));
            var look = LookOf(folders[name]);
            var bloom = GamePost.BloomAndFlaresFast(frame, s, true, new GamePost.Work());
            int n = 0, w1 = 0, w3 = 0;
            for (int y = 0; y < frame.H; y++)
                for (int x = 0; x < frame.W; x++)
                {
                    var (r, g, bl) = GamePost.ComposeAt(frame, bloom, s, x, y, room.GradingTable);
                    var at = look.At(x, y);
                    int d = Math.Max(Math.Abs(BackdropRender.ToSrgbByte(bl) - at.b), Math.Max(Math.Abs(BackdropRender.ToSrgbByte(g) - at.g), Math.Abs(BackdropRender.ToSrgbByte(r) - at.r)));
                    n++;
                    if (d <= 1) w1++;
                    if (d <= 3) w3++;
                }
            var onCard = new byte[N * N * 4];
            cardPost.Present(frame, scene, new BackdropRender.PostParts(true, true, true, ReferenceEquals(s, room.Post) ? null : s), onCard);
            int cn = 0, c3 = 0;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int sx = scene.Left + x, sy = scene.FrameBottom + (N - 1 - y);
                    if (sx < 0 || sx >= look.W || sy < 0 || sy >= look.H) continue;
                    var at = look.At(sx, sy);
                    int o = (y * N + x) * 4;
                    int d = Math.Max(Math.Abs(onCard[o] - at.b), Math.Max(Math.Abs(onCard[o + 1] - at.g), Math.Abs(onCard[o + 2] - at.r)));
                    cn++;
                    if (d <= 3) c3++;
                }
            return ((double)w1 / n, (double)w3 / n, (double)c3 / cn);
        }
        var clearLook = Against("clear", room.Post);
        _out.WriteLine($"clear through the backdrop's settings: within one level {clearLook.Within1:P2}, three {clearLook.Within3:P2}; on the card within three {clearLook.CardWithin3:P2}");
        if (clearLook.Within3 < 0.99 || clearLook.CardWithin3 < 0.99) failures.Add($"clear: the backdrop's own post-processing is not the game's screen ({clearLook.Within3:P2}, card {clearLook.CardWithin3:P2}) - the method sees nothing");
        foreach (var (form, kind, _, _, _) in Weathers)
        {
            string name = form + kind;
            if (!File.Exists(WeatherFile(form, kind))) continue;
            var s = GamePost.Settings.FromWeatherFile(WeatherFile(form, kind));
            var withWeather = Against(name, s);
            var withClear = Against(name, room.Post);
            _out.WriteLine($"{name} through its shipped settings: within one level {withWeather.Within1:P2}, three {withWeather.Within3:P2}; on the card within three {withWeather.CardWithin3:P2}"
                           + $" - through the clear settings (the control): within three {withClear.Within3:P2}, card {withClear.CardWithin3:P2}");
            if (withWeather.Within3 < 0.99) failures.Add($"{name}: the preview's post-processing with the shipped settings is more than three levels from the game's screen at {1 - withWeather.Within3:P2} of it");
            if (withWeather.CardWithin3 < 0.99) failures.Add($"{name}: on the card, more than three levels from the game's screen at {1 - withWeather.CardWithin3:P2} of the frame");
            if (withClear.Within3 > 0.5) failures.Add($"{name}: through the clear settings the screen is still within three levels at {withClear.Within3:P2} - the weather changes too little to tell");
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
