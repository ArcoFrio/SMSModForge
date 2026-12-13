using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SMSModForge.Rendering;
using SMSModForge.Rendering.Gpu;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The weathers' post-processing settings as shipped (2026-11-30, VanillaAmbience/grading-&lt;Form&gt;&lt;Kind&gt;.json,
/// held to the game by InGameSuiteTests.S35): each of the game's four weathers has its own, read whole - every
/// keyword its material has is one a program here is for, its Beautify LUT the size its texel size says - and nothing
/// else has any. Controls: a form or kind the game has no weather for gives none; a keyword no program is for is
/// named, not passed over.
/// </summary>
public sealed class GamePostWeatherTests
{
    private readonly ITestOutputHelper _out;
    public GamePostWeatherTests(ITestOutputHelper o) => _out = o;

    [Theory]
    [InlineData("Outside", "Rain")]
    [InlineData("Outside", "Snow")]
    [InlineData("Inside", "Rain")]
    [InlineData("Inside", "Snow")]
    public void EachWeatherHasItsOwnSettingsReadWhole(string form, string kind)
    {
        var s = GamePost.Settings.ForWeather(form, kind);
        Assert.True(s != null, $"no settings for {form} {kind}");
        var json = JObject.Parse(File.ReadAllText(Path.Combine(GamePost.Settings.WeatherFolder, "grading-" + form + kind + ".json")));
        var keywords = json["beautify"]!["keywords"]!.Values<string>().ToList();
        float[] Value(string name) => json["beautify"]!["values"]![name]!.ToObject<float[]>()!;
        _out.WriteLine($"{form} {kind}: {s!.Compose}, conservative bloom {s.BloomConservative}, flares leave out a layer {s.FlaresLeaveOutLayer}, "
                       + $"LUT {s.LutW}x{s.LutH} at {s.FXColor.w}; keywords {string.Join(" ", keywords)}");
        Assert.Empty(s.UnreadKeywords);
        // What the file says, read: the programs its keywords pick, and its values.
        Assert.Equal(keywords.Contains("BEAUTIFY_COLOR_TWEAKS"), s.ColorTweaks);
        Assert.Equal(keywords.Contains("BEAUTIFY_BLOOM_PROP_THRESHOLDING"), s.BloomConservative);
        Assert.Equal(keywords.Contains("BEAUTIFY_ANAMORPHIC_FLARES_USE_LAYER"), s.FlaresLeaveOutLayer);
        Assert.Equal(keywords.Contains("BEAUTIFY_LUT"), s.UsesLut);
        Assert.Equal(s.UsesLut, s.Lut != null);
        Assert.Equal(Value("_FXColor"), new[] { s.FXColor.x, s.FXColor.y, s.FXColor.z, s.FXColor.w });
        Assert.Equal(Value("_ColorTemp"), new[] { s.ColorTemp.x, s.ColorTemp.y, s.ColorTemp.z, s.ColorTemp.w });
        Assert.Equal(Value("_Bloom")[0], s.BloomIntensity);
        Assert.Equal(Value("_AFData")[0], s.FlaresIntensity);
        Assert.Equal((Value("_LUTTex_TexelSize")[2], Value("_LUTTex_TexelSize")[3]), ((float)s.LutW, (float)s.LutH));
        Assert.Same(s, GamePost.Settings.ForWeather(form, kind));
    }

    [Theory]
    [InlineData("Driving", "Rain")]     // the game's third weather system: not a place's
    [InlineData("Outside", "Fog")]
    [InlineData("outside", "rain")]
    [InlineData("None", "Rain")]
    public void NothingElseHasAWeather(string form, string kind)
        => Assert.Null(GamePost.Settings.ForWeather(form, kind));

    /// <summary>The weathers are filed by form and kind, not the two run together: "OutsideR" and "ain" is none, and
    /// Outside and Rain is still the rain, whichever is asked first.</summary>
    [Fact]
    public void AFormAndKindRunTogetherAreNotAnother()
    {
        Assert.Null(GamePost.Settings.ForWeather("OutsideR", "ain"));
        Assert.NotNull(GamePost.Settings.ForWeather("Outside", "Rain"));
        Assert.Null(GamePost.Settings.ForWeather("OutsideR", "ain"));
    }

    // ── No weather value reaches a part of the look whose box is off ─────
    //
    // The look hands the renderers the weather's whole settings whenever its bloom or its colour is drawn, and each box
    // gates its own part (BackdropRender.PostParts.Weather). Held here on the renderers themselves, both ways: the
    // look under a weather with some boxes off is exactly the look under settings that are the clear ones but for the
    // weather's values of the parts drawn - and the clear look is not.

    private static string Folder(string name) => Path.Combine(TranslationCoverageTests.EditorDir, "Resources", name);

    /// <summary>A copy of the clear settings of its own (the backdrop's, as the look runs them).</summary>
    private static GamePost.Settings Clear() => GamePost.Settings.From(JObject.Parse(File.ReadAllText(Path.Combine(Folder("Backdrops"), "MyRoom", "post.json"))));

    /// <summary>A copy of a weather's settings of its own.</summary>
    private static GamePost.Settings Weather(string form, string kind)
        => GamePost.Settings.FromWeatherFile(Path.Combine(GamePost.Settings.WeatherFolder, "grading-" + form + kind + ".json"));

    /// <summary>The bloom passes' values of <paramref name="from"/> into <paramref name="into"/>.</summary>
    private static void BloomOf(GamePost.Settings into, GamePost.Settings from)
    {
        into.BloomIntensity = from.BloomIntensity; into.BloomThreshold = from.BloomThreshold; into.BloomTint = from.BloomTint;
        into.BloomConservative = from.BloomConservative;
    }

    /// <summary>A screen of colours and light, with spots past white's threshold (the bloom and the flares work on
    /// those), as the look's capture holds it (premultiplied BGRA, rows from the top, opaque).</summary>
    private static byte[] Screen(int w, int h)
    {
        var px = new byte[w * h * 4];
        var rng = new Random(11);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                px[i] = (byte)(40 + 150 * x / w); px[i + 1] = (byte)(30 + 160 * y / h); px[i + 2] = (byte)(200 - 150 * x / w); px[i + 3] = 255;
            }
        for (int k = 0; k < 30; k++)
        {
            int cx = rng.Next(w), cy = rng.Next(h), r = rng.Next(3, 25);
            byte b = (byte)rng.Next(200, 256), g = (byte)rng.Next(200, 256), red = (byte)rng.Next(200, 256);
            for (int y = Math.Max(0, cy - r); y < Math.Min(h, cy + r); y++)
                for (int x = Math.Max(0, cx - r); x < Math.Min(w, cx + r); x++)
                {
                    int i = (y * w + x) * 4;
                    px[i] = b; px[i + 1] = g; px[i + 2] = red;
                }
        }
        return px;
    }

    [Theory]
    [InlineData("Outside", "Rain")]
    [InlineData("Outside", "Snow")]
    [InlineData("Inside", "Rain")]
    [InlineData("Inside", "Snow")]
    public void NoWeatherValueReachesAPartWhoseBoxIsOff(string form, string kind)
    {
        using var card = GpuPost.TryCreate();
        Assert.True(card != null, "no graphics card device: " + GpuDevice.SharedFailure);
        var scene = new BackdropScene(PreviewBackdrop.Load(Path.Combine(Folder("Backdrops"), "MyRoom")));
        const int sw = 960, sh = 540, vw = 480, vh = 270;
        var screen = Screen(sw, sh);
        var view = Screen(vw, vh);
        float ax = 1f / vw, bx = 0f, ay = -1f / vh, by = 1f;
        var weather = Weather(form, kind);
        var clear = Clear();
        // The bloom and flares passes' other values are the same in every weather: only these four (and the flares'
        // intensity) are the weather's to carry.
        Assert.Equal((clear.BloomMaxBrightness, clear.BloomSpread, clear.FlaresThreshold, clear.FlaresTint, clear.FlaresSpread),
                     (weather.BloomMaxBrightness, weather.BloomSpread, weather.FlaresThreshold, weather.FlaresTint, weather.FlaresSpread));

        // What the look draws with these parts and settings, on the processor and on the card.
        (byte[] Cpu, byte[] Card) Draw(bool bloom, bool flares, bool colour, GamePost.Settings s)
        {
            var parts = new BackdropRender.PostParts(bloom, flares, colour, s);
            var cpu = new byte[vw * vh * 4];
            GamePost.LookOverView(bloom ? screen : null, new GamePost.Target(sw, sh), view, vw, vh, ax, bx, ay, by, s, scene.Backdrop.GradingTable,
                                  scene.Decode, parts, new GamePost.Work(), cpu);
            var gpu = new byte[vw * vh * 4];
            card!.LookOverView(bloom ? screen : null, sw, sh, view, vw, vh, ax, bx, ay, by, scene, parts, gpu);
            return (cpu, gpu);
        }
        static int Differ(byte[] a, byte[] b) => Enumerable.Range(0, a.Length).Count(i => a[i] != b[i]);

        // Bloom alone: the weather's look is the clear settings with the weather's bloom.
        var bloomOnly = Clear();
        BloomOf(bloomOnly, weather);
        // Bloom and flares: and the weather's flares (their intensity, Beautify's share of the bloom's).
        var bloomFlares = Clear();
        BloomOf(bloomFlares, weather);
        bloomFlares.FlaresIntensity = weather.FlaresIntensity;
        // Colour alone: the weather's own settings with the clear bloom and flares.
        var colourOnly = Weather(form, kind);
        BloomOf(colourOnly, Clear());
        colourOnly.FlaresIntensity = Clear().FlaresIntensity;
        foreach (var (name, bloom, flares, colour, expected) in new[]
                 {
                     ("bloom alone", true, false, false, bloomOnly),
                     ("bloom and flares", true, true, false, bloomFlares),
                     ("colour alone", false, false, true, colourOnly),
                 })
        {
            var underWeather = Draw(bloom, flares, colour, weather);
            var asRuled = Draw(bloom, flares, colour, expected);
            var underClear = Draw(bloom, flares, colour, Clear());
            int cpuLeak = Differ(underWeather.Cpu, asRuled.Cpu), cardLeak = Differ(underWeather.Card, asRuled.Card);
            int cpuSeen = Differ(underWeather.Cpu, underClear.Cpu), cardSeen = Differ(underWeather.Card, underClear.Card);
            _out.WriteLine($"{form} {kind}, {name}: against its parts' values alone {cpuLeak} bytes differ on the processor, {cardLeak} on the card; "
                           + $"against clear {cpuSeen} and {cardSeen}");
            Assert.True(cpuLeak == 0, $"{form} {kind}, {name}: on the processor a weather value reaches a part whose box is off ({cpuLeak} bytes differ)");
            Assert.True(cardLeak == 0, $"{form} {kind}, {name}: on the card a weather value reaches a part whose box is off ({cardLeak} bytes differ)");
            // The control: the weather's own parts do show - the look is not the clear one.
            Assert.True(cpuSeen > underWeather.Cpu.Length / 100, $"{form} {kind}, {name}: on the processor the weather changes the look at only {cpuSeen} bytes");
            Assert.True(cardSeen > underWeather.Card.Length / 100, $"{form} {kind}, {name}: on the card the weather changes the look at only {cardSeen} bytes");
        }
    }

    [Fact]
    public void EveryShippedPostIsReadWhole()
    {
        string editor = TranslationCoverageTests.EditorDir;
        var files = Directory.GetFiles(Path.Combine(editor, "Resources", "Backdrops"), "post.json", SearchOption.AllDirectories)
                             .Concat(Directory.GetFiles(Path.Combine(editor, "Resources", "VanillaAmbience"), "grading-*.json")).ToList();
        Assert.Equal(9, files.Count);   // five backdrops, four weathers
        foreach (var f in files)
        {
            var s = GamePost.Settings.From(JObject.Parse(File.ReadAllText(f)));
            Assert.True(s.UnreadKeywords.Count == 0, $"{f}: keywords no program here is for: {string.Join(" ", s.UnreadKeywords)}");
        }
        // The control: a keyword no program is for is named.
        var made = JObject.Parse(File.ReadAllText(files[0]));
        ((JArray)made["beautify"]!["keywords"]!).Add("BEAUTIFY_SHARPEN");
        Assert.Equal(new[] { "BEAUTIFY_SHARPEN" }, GamePost.Settings.From(made).UnreadKeywords);
    }
}
