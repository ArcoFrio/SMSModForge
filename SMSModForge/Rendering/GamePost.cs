using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace SMSModForge.Rendering;

/// <summary>
/// The game's post-processing, as it runs over a frame (1.9.1, the author:
/// "Ultra should be the 1:1 comparison to what we see in the game"): Beautify
/// (Kronnect), the room's only volume (Core_Volume), with the effects the game
/// has on - bloom, vertical anamorphic flares, ACES fitted tonemapping at 1.3,
/// vignetting - then URP's own pass, which clamps. Its passes are the game's
/// compiled programs turned into C# (GamePostProgram.g.cs, Tools/Shaders/
/// dxbc_to_cs.py); the order, the targets' sizes and what each pass reads are
/// Beautify's own (BeautifyRendererFeature.DoBloomAndFlares, decompiled from
/// the game's URP runtime): bloom from a thresholded copy down five halvings,
/// each blurred, and back up; the flares likewise, blurred up and down only;
/// both into the final pass with the frame. Every target keeps what the game's
/// does: the frame in the camera's 11-11-10-bit floats, bloom and flares in
/// half floats.
/// <para/>
/// Images are linear RGBA floats, rows from the BOTTOM (v up).
/// </summary>
internal static partial class GamePost
{
    /// <summary>A render target: RGBA floats, rows from the bottom.</summary>
    internal sealed class Target
    {
        public readonly int W, H;
        public readonly float[] Px;
        public Target(int w, int h) { W = w; H = h; Px = new float[w * h * 4]; }
    }

    /// <summary>The settings the game's Beautify material runs with (material-dump
    /// of Hidden/Kronnect/Beautify in the player's room, 2026-11-16) - what
    /// BeautifyRendererFeature puts in its uniforms from Core_Volume.</summary>
    internal sealed class Settings
    {
        public float BloomIntensity = 0.3001f, BloomThreshold = 0.640000045f, BloomMaxBrightness = 1000f;
        public (float r, float g, float b, float a) BloomTint = (0.5f, 0.5f, 1f, 0f);
        public float BloomSpread = 0.5f;
        public float FlaresIntensity = 0.6664445f, FlaresThreshold = 0.809999943f, FlaresMaxBrightness = 1000f;
        public (float r, float g, float b, float a) FlaresTint = (0.5f, 0.5f, 1f, 0f);
        public float FlaresSpread = 0.423f;
        public bool FlaresVertical = true;
        public (float x, float y, float z, float w) FXColor = (1f, 1.3f, 1000f, 0f);
        public (float x, float y, float z, float w) ColorBoost = (1f, 1f, 0f, 0f);
        public (float x, float y, float z, float w) TintColor = (1f, 1f, 1f, 0f);
        public (float x, float y, float z, float w) Purkinje = (1f, 0.15f, 0f, 0.257000029f);
        public (float x, float y, float z, float w) Vignetting = (0f, 0f, 0f, 1f);
        public (float x, float y, float z, float w) VignettingData = (0.5f, 0.5f, 1f, 0.86f);
        public float VignettingData2 = 1f;
        /// <summary>bloomResolution and anamorphicFlaresResolution (1 of 10).</summary>
        public int BloomResolution = 1, FlaresResolution = 1;
        /// <summary>Five halvings (no turbo mode).</summary>
        public int Iterations = 5;
        /// <summary>URP's grading: the table's parameters (1/width, 1/height,
        /// height - 1) and the exposure after it.</summary>
        public (float x, float y, float z, float w) LutParams = (1f / 1024f, 1f / 32f, 31f, 1f);

        /// <summary>Beautify's _Params: its colour tweaks read x (a sepia matrix's share) and y - both 0 under every
        /// weather of 1.8E.</summary>
        public (float x, float y, float z, float w) Params = (0f, 0f, 0.4995f, 1000.49951f);
        /// <summary>Beautify's _ColorTemp: the colour temperature (kelvin) and how far it is blended in - read by
        /// its colour tweaks.</summary>
        public (float x, float y, float z, float w) ColorTemp = (6550f, 0f, 0f, 0f);

        /// <summary>
        /// Beautify's own LUT (BEAUTIFY_LUT, on only while a weather's Volume is - <see cref="ForWeather"/>): the
        /// texture as the game's card reads it (RGBA floats, rows from the bottom; 8-bit, not sRGB, bilinear,
        /// clamped, no mipmaps - measured), its size, and _LUTTex_TexelSize. Its share is
        /// <see cref="FXColor"/>.w (lutIntensity). Null: no LUT.
        /// </summary>
        public float[]? Lut;
        public int LutW, LutH;
        public (float x, float y, float z, float w) LutTexelSize = (1f / 1024f, 1f / 32f, 1024f, 32f);

        /// <summary>BEAUTIFY_LUT: the final pass reads Beautify's own LUT (<see cref="Lut"/>) - every weather's
        /// Volume switches it on.</summary>
        public bool UsesLut;
        /// <summary>BEAUTIFY_COLOR_TWEAKS: the final pass's colour tweaks (sepia, saturation, tint, contrast,
        /// brightness, the colour temperature) - the outside weathers' Volumes switch them on.</summary>
        public bool ColorTweaks;
        /// <summary>BEAUTIFY_BLOOM_PROP_THRESHOLDING: the bloom's "conservative" threshold (a soft knee, the
        /// flares' kind) - the outside weathers'.</summary>
        public bool BloomConservative;
        /// <summary>BEAUTIFY_ANAMORPHIC_FLARES_USE_LAYER: the flares leave out what is drawn on the Default and UI
        /// layers into Beautify's own picture of them (_AFSourceDepth) - every weather's (the Volumes let Beautify
        /// have the depth texture). Measured in the game: only the game's particles and trails are in that picture (the
        /// 2D renderer's sprites are not; the weather's wherever the scene hides them: Task 9c), so with none drawn it
        /// changes nothing: the flares' program is then exactly the one without it (p17_ps_20638 multiplies by 1 where the
        /// picture is empty). The preview draws that picture from its own game particles (GpuPlaceScene.FlaresLayer,
        /// PlacePreview.FlaresLayerNow) and its flares' threshold leaves it out (<see cref="BloomAndFlares"/>).</summary>
        public bool FlaresLeaveOutLayer;

        /// <summary>Which of the final pass's compiled programs these settings run (its keywords): without
        /// Beautify's LUT (the game's every frame), with it (the inside weathers), with it and the colour tweaks
        /// (the outside ones).</summary>
        internal ComposeProgram Compose => UsesLut ? (ColorTweaks ? ComposeProgram.LutTweaks : ComposeProgram.Lut) : ComposeProgram.Plain;

        /// <summary>The material's keywords that no program here is for (a game update that turns another of
        /// Beautify's effects on): the shipped settings' list must be empty (GamePostWeatherTests).</summary>
        public System.Collections.Generic.List<string> UnreadKeywords { get; } = new();

        /// <summary>The final pass's uniforms, made once.</summary>
        internal float[]? ComposeCb;

        /// <summary>The keywords the passes here have programs for: the game's every frame (Core_Volume), and
        /// what its weathers' Volumes add.</summary>
        private static readonly string[] ReadKeywords =
        {
            "BEAUTIFY_ACES_FITTED_TONEMAP", "BEAUTIFY_ANAMORPHIC_PROP_THRESHOLDING", "BEAUTIFY_BLOOM", "BEAUTIFY_VIGNETTING",
            "BEAUTIFY_LUT", "BEAUTIFY_COLOR_TWEAKS", "BEAUTIFY_BLOOM_PROP_THRESHOLDING", "BEAUTIFY_ANAMORPHIC_FLARES_USE_LAYER",
        };

        /// <summary>From post.json (backdrop-from-game.py: the game's materials'
        /// values); anything missing keeps the value above. Beautify's LUT is a
        /// picture beside the file (<see cref="ForWeather"/> loads it).</summary>
        public static Settings From(Newtonsoft.Json.Linq.JObject json)
        {
            var s = new Settings();
            var b = json["beautify"]?["values"];
            if (json["beautify"]?["keywords"] is Newtonsoft.Json.Linq.JArray keywords)
                foreach (var k in keywords.Select(k => (string?)k ?? ""))
                {
                    if (k == "BEAUTIFY_LUT") s.UsesLut = true;
                    else if (k == "BEAUTIFY_COLOR_TWEAKS") s.ColorTweaks = true;
                    else if (k == "BEAUTIFY_BLOOM_PROP_THRESHOLDING") s.BloomConservative = true;
                    else if (k == "BEAUTIFY_ANAMORPHIC_FLARES_USE_LAYER") s.FlaresLeaveOutLayer = true;
                    if (!ReadKeywords.Contains(k)) s.UnreadKeywords.Add(k);
                }
            // The colour tweaks alone: a program no weather of the game's runs, so none is here.
            if (s.ColorTweaks && !s.UsesLut) s.UnreadKeywords.Add("BEAUTIFY_COLOR_TWEAKS without BEAUTIFY_LUT");   // English on purpose: a test's finding, never shown
            float[]? V(Newtonsoft.Json.Linq.JToken? t, string name) => t?[name]?.ToObject<float[]>();
            (float, float, float, float) V4(float[]? a, (float, float, float, float) d) => a is { Length: 4 } ? (a[0], a[1], a[2], a[3]) : d;
            if (V(b, "_Bloom") is { Length: 4 } bloom) { s.BloomIntensity = bloom[0]; s.BloomThreshold = bloom[3]; }
            if (V(b, "_BloomWeights2") is { Length: 4 } bw2) s.BloomMaxBrightness = bw2[2];
            s.BloomTint = V4(V(b, "_BloomTint"), s.BloomTint);
            if (V(b, "_BloomSpread") is { Length: >= 1 } spread) s.BloomSpread = spread[0];
            if (V(b, "_AFData") is { Length: 4 } af) { s.FlaresIntensity = af[0]; s.FlaresThreshold = af[1]; s.FlaresMaxBrightness = af[3]; }
            s.FlaresTint = V4(V(b, "_AFTint"), s.FlaresTint);
            s.FXColor = V4(V(b, "_FXColor"), s.FXColor);
            s.ColorBoost = V4(V(b, "_ColorBoost"), s.ColorBoost);
            s.TintColor = V4(V(b, "_TintColor"), s.TintColor);
            s.Purkinje = V4(V(b, "_Purkinje"), s.Purkinje);
            s.Vignetting = V4(V(b, "_Vignetting"), s.Vignetting);
            s.VignettingData = V4(V(b, "_VignettingData"), s.VignettingData);
            if (V(b, "_VignettingData2") is { Length: >= 1 } vd2) s.VignettingData2 = vd2[0];
            s.Params = V4(V(b, "_Params"), s.Params);
            s.ColorTemp = V4(V(b, "_ColorTemp") is { Length: 3 } t3 ? new[] { t3[0], t3[1], t3[2], 0f } : V(b, "_ColorTemp"), s.ColorTemp);
            s.LutTexelSize = V4(V(b, "_LUTTex_TexelSize"), s.LutTexelSize);
            s.LutParams = V4(V(json["uberpost"]?["values"], "_Lut_Params"), s.LutParams);
            return s;
        }

        /// <summary>The weathers' settings made so far, by form and kind (a pair, not the two run together: "OutsideR"
        /// and "ain" is no weather, and must not be filed where Outside and Rain is).</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Form, string Kind), Settings?> _weathers = new();

        /// <summary>The weathers' settings' folder: VanillaAmbience beside the editor.</summary>
        internal static string WeatherFolder => System.IO.Path.Combine(AppContext.BaseDirectory, "VanillaAmbience");

        /// <summary>
        /// What the game's post-processing runs with while one of its weathers is on (2026-11-30, the place
        /// preview's weather): <paramref name="form"/> "Outside" or "Inside", <paramref name="kind"/> "Rain" or
        /// "Snow" - the Volume that form switches on (rainy_day_vol, Snowy_day_vol, Rain_Vol_Interior) over the
        /// game's own Core_Volume, captured in the game (InGameSuiteTests.S35, Tools/Game/backdrop-from-game.py:
        /// VanillaAmbience/grading-&lt;Form&gt;&lt;Kind&gt;.json and its LUT picture). Every Volume is Beautify's
        /// alone: URP's grading (its table, UberPost) stays as it is - so the backdrop's table goes with these.
        /// Null for any other form or kind, or a weather the game's Volume changes nothing for. Made once.
        /// </summary>
        public static Settings? ForWeather(string form, string kind)
            => _weathers.GetOrAdd((form, kind), key =>
            {
                if (key.Form is not ("Outside" or "Inside") || key.Kind is not ("Rain" or "Snow")) return null;
                string path = System.IO.Path.Combine(WeatherFolder, "grading-" + key.Form + key.Kind + ".json");
                if (!System.IO.File.Exists(path)) return null;
                return FromWeatherFile(path);
            });

        /// <summary>A grading-&lt;Form&gt;&lt;Kind&gt;.json and the LUT picture it names (8-bit RGB, rows from the
        /// top, as backdrop-from-game.py writes it).</summary>
        internal static Settings FromWeatherFile(string path)
        {
            var json = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(path));
            var s = From(json);
            if (json["lut"] is Newtonsoft.Json.Linq.JObject lut && (string?)lut["file"] is { Length: > 0 } file)
            {
                string picture = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, file);
                using var stream = System.IO.File.OpenRead(picture);
                var frame = System.Windows.Media.Imaging.BitmapFrame.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                                                                            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var bgra = new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight;
                var px = new byte[w * h * 4];
                bgra.CopyPixels(px, w * 4, 0);
                var table = new float[w * h * 4];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = ((h - 1 - y) * w + x) * 4, o = (y * w + x) * 4;
                        table[o] = px[i + 2] / 255f; table[o + 1] = px[i + 1] / 255f; table[o + 2] = px[i] / 255f; table[o + 3] = 1f;
                    }
                s.Lut = table; s.LutW = w; s.LutH = h;
                if (s.LutTexelSize.z != w || s.LutTexelSize.w != h)
                    throw new System.IO.InvalidDataException($"{picture} is {w}x{h}, its _LUTTex_TexelSize says {s.LutTexelSize.z}x{s.LutTexelSize.w}");
            }
            // Its program reads the LUT: without its picture it would draw the colour wrong, not leave it out.
            if (s.UsesLut && s.Lut == null) throw new System.IO.InvalidDataException(path + " runs Beautify's LUT but names no picture of it");
            return s;
        }
    }

    /// <summary>The final pass's compiled programs (<see cref="Settings.Compose"/>).</summary>
    internal enum ComposeProgram { Plain, Lut, LutTweaks }

    /// <summary>Beautify's final pass at one pixel, in the program its settings run (the game's every frame, or a
    /// weather's: GamePostWeatherProgram.g.cs) - the textures' third (S2) is its LUT.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void RunCompose<T>(Settings s, ref GameRegisters reg, float[] cb, ref T tex, in GameInputs v) where T : struct, IGameTextures
    {
        switch (s.Compose)
        {
            case ComposeProgram.Lut: GamePostProgram.ComposeLut(ref reg, cb, NoCb1, ref tex, in v); break;
            case ComposeProgram.LutTweaks: GamePostProgram.ComposeLutTweaks(ref reg, cb, NoCb1, ref tex, in v); break;
            default: GamePostProgram.Compose(ref reg, cb, NoCb1, ref tex, in v); break;
        }
    }

    /// <summary>Beautify's LUT read as the game's card reads it (bilinear, clamped), or nothing without one.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static (float, float, float, float) LutAt(Settings s, float u, float v)
        => s.Lut != null ? GameSampling.Bilinear(s.Lut, s.LutW, s.LutH, u, v) : (0f, 0f, 0f, 0f);

    // ── Storage, as the game's targets keep numbers ──────────────────────

    /// <summary>R16G16B16A16_SFloat: half floats, rounded to nearest.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float Half(float x) => (float)(System.Half)x;

    /// <summary>B10G11R11_UFloatPack32: no sign, 5-bit exponent, 6 bits of
    /// mantissa for red and green, 5 for blue; rounded toward zero (measured
    /// against Beautify's output in the game: toward zero gives 86.8% of pixels
    /// the very levels, to nearest 33.6%).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float Small(float x, int mantissa)
    {
        if (!(x > 0f)) return 0f;
        int bits = BitConverter.SingleToInt32Bits(x);
        int exp = ((bits >> 23) & 0xFF) - 127;
        if (exp > 15) return 65024f;                         // the largest such float
        if (exp < -14)
        {
            // Denormal in the small format: a step of 2^-14 / 2^m.
            float step = MathF.Pow(2f, -14 - mantissa);
            return MathF.Floor(x / step) * step;
        }
        int drop = 23 - mantissa;
        return BitConverter.Int32BitsToSingle(bits & ~((1 << drop) - 1));
    }

    /// <summary>The step between <see cref="Small"/>'s values at <paramref name="x"/>.</summary>
    internal static float Step(float x, int mantissa)
    {
        if (!(x > 0f)) return MathF.Pow(2f, -14 - mantissa);
        int exp = Math.Max(((BitConverter.SingleToInt32Bits(x) >> 23) & 0xFF) - 127, -14);
        return MathF.Pow(2f, exp - mantissa);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ToFrameFormat(float[] px, int i)
    {
        px[i] = Small(px[i], 6); px[i + 1] = Small(px[i + 1], 6); px[i + 2] = Small(px[i + 2], 5); px[i + 3] = 1f;
    }

    // ── Textures for the passes ──────────────────────────────────────────

    private struct Pair : IGameTextures
    {
        public Target A, B;
        public (float, float, float, float) S0(float u, float v) => GameSampling.Bilinear(A.Px, A.W, A.H, u, v);
        public (float, float, float, float) S1(float u, float v) => GameSampling.Bilinear(B.Px, B.W, B.H, u, v);
        public (float, float, float, float) S2(float u, float v) => (0f, 0f, 0f, 0f);
        public (float, float, float, float) S3(float u, float v) => (0f, 0f, 0f, 0f);
    }

    /// <summary>The compose pass reads the frame at its own pixels (sampler s1,
    /// point), bloom between them (s0, bilinear) and, under a weather's Volume,
    /// Beautify's LUT (s0).</summary>
    private struct ComposeTextures : IGameTextures
    {
        public Target Frame, Bloom;
        public Settings Settings;
        public (float, float, float, float) S0(float u, float v) => GameSampling.Point(Frame.Px, Frame.W, Frame.H, u, v);
        public (float, float, float, float) S1(float u, float v) => GameSampling.Bilinear(Bloom.Px, Bloom.W, Bloom.H, u, v);
        public (float, float, float, float) S2(float u, float v) => LutAt(Settings, u, v);
        public (float, float, float, float) S3(float u, float v) => (0f, 0f, 0f, 0f);
    }

    private delegate void Pass(ref GameRegisters r, float[] cb0, ref Pair tex, in GameInputs v);

    /// <summary>The vertex stages' outputs at a pixel of the target (uv at its
    /// centre) for a source of texel size (tx, ty): what each pass reads where.</summary>
    private enum Reads { Centre, BlurAcross, BlurUpDown, Cross }

    private static readonly float[] NoCb1 = new float[GameBustProgram.Cb1Size];

    private static void Blit(Target dest, Target src, Target? second, Reads reads, float[] cb0, Pass pass, bool half)
    {
        float tx = 1f / src.W, ty = 1f / src.H;
        const float blurScale = 1f;
        var tex = new Pair { A = src, B = second ?? src };
        Parallel.For(0, dest.H, y =>
        {
            float v = (y + 0.5f) / dest.H;
            for (int x = 0; x < dest.W; x++)
            {
                float u = (x + 0.5f) / dest.W;
                var inputs = new GameInputs { v1x = u, v1y = v, v1z = u, v1w = v };
                switch (reads)
                {
                    case Reads.BlurAcross:
                    {
                        // mul r0.x, texel.x, blurScale; mad o1.z, -r0.x, 1.3846, u;
                        // mul r0.xz, r0.x, (1.3846, 3.2308); o2.zw = (r0.x + u, 0 + v);
                        // o2.xy = (-r0.z + u, -0 + v); o3.xy = (r0.z + u, 0 + v)
                        float t = tx * blurScale;
                        inputs.v1z = -t * 1.3846154f + u;
                        float a = t * 1.3846154f, c = t * 3.2307692f;
                        inputs.v2z = a + u; inputs.v2w = 0f + v;
                        inputs.v2x = -c + u; inputs.v2y = -0f + v;
                        inputs.v3x = c + u; inputs.v3y = 0f + v;
                        break;
                    }
                    case Reads.BlurUpDown:
                    {
                        float t = ty * blurScale;
                        inputs.v1w = -t * 1.3846154f + v;
                        float a = t * 1.3846154f, c = t * 3.2307692f;
                        inputs.v2z = 0f + u; inputs.v2w = a + v;
                        inputs.v2x = -0f + u; inputs.v2y = -c + v;
                        inputs.v3x = 0f + u; inputs.v3y = c + v;
                        break;
                    }
                    case Reads.Cross:
                    {
                        // o1.w = texel.y + v; o2.zw = (texel.x + u, 0 + v);
                        // o2.xy = (-texel.x + u, -0 + v); o3.xy = (-0 + u, -texel.y + v)
                        inputs.v1w = ty + v;
                        inputs.v2z = tx + u; inputs.v2w = 0f + v;
                        inputs.v2x = -tx + u; inputs.v2y = -0f + v;
                        inputs.v3x = -0f + u; inputs.v3y = -ty + v;
                        break;
                    }
                }
                var reg = new GameRegisters();
                var t2 = tex;
                pass(ref reg, cb0, ref t2, in inputs);
                int o = (y * dest.W + x) * 4;
                var d = dest.Px;
                if (half) { d[o] = Half(reg.o0x); d[o + 1] = Half(reg.o0y); d[o + 2] = Half(reg.o0z); d[o + 3] = Half(reg.o0w); }
                else { d[o] = reg.o0x; d[o + 1] = reg.o0y; d[o + 2] = reg.o0z; d[o + 3] = reg.o0w; }
            }
        });
    }

    private static float[] Cb(params (int reg, float x, float y, float z, float w)[] values)
    {
        var cb = new float[GameBustProgram.Cb0Size + 40 * 4];
        foreach (var (reg, x, y, z, w) in values) { cb[reg * 4] = x; cb[reg * 4 + 1] = y; cb[reg * 4 + 2] = z; cb[reg * 4 + 3] = w; }
        return cb;
    }

    /// <summary>The bloom and flares Beautify hands its final pass, from the
    /// frame (BeautifyRendererFeature.DoBloomAndFlares). Under settings that leave the flares' layer out
    /// (<see cref="Settings.FlaresLeaveOutLayer"/>: a weather's), the flares' threshold is the game's program for it
    /// (p17_ps_20638) over <paramref name="flaresLayer"/>: Beautify's picture of the Default and UI layers - the game's
    /// particles and trails alone, over black, linear RGB bytes, the frame's size, rows from the bottom - which leaves out
    /// every pixel where it is 0.01 or more. None given: nothing is drawn there, and the program is the one without it.</summary>
    internal static Target BloomAndFlares(Target frame, Settings s, bool flares = true, Target? flaresLayer = null)
    {
        int levels = s.Iterations;
        float aspect = (float)frame.H / frame.W;
        // Bloom: from the thresholded frame down, each level blurred, then up.
        int w0 = (int)(Lerp(512f, frame.W, s.BloomResolution / 10f) / 4f) * 4;
        var down = new Target[levels + 1]; var up = new Target[levels + 1];
        int bw = w0;
        for (int i = 0; i <= levels; i++)
        {
            int h = Math.Max(1, (int)(bw * aspect));
            down[i] = new Target(bw, h); up[i] = new Target(bw, h);
            bw /= 2;
        }
        var lumCb = Cb((140, s.BloomIntensity, 0f, 0f, s.BloomThreshold), (142, 0f, 0f, s.BloomMaxBrightness, 0f),
                       (143, s.BloomTint.r, s.BloomTint.g, s.BloomTint.b, s.BloomTint.a));
        // The bloom's threshold: hard, or under the outside weathers' Volumes "conservative" (a soft knee).
        if (s.BloomConservative)
            Blit(down[0], frame, null, Reads.Centre, lumCb, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.BloomLuminanceConservative(ref r, c, NoCb1, ref t, in v), half: true);
        else
            Blit(down[0], frame, null, Reads.Centre, lumCb, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.BloomLuminance(ref r, c, NoCb1, ref t, in v), half: true);
        var none = Cb();
        for (int k = 0; k < levels; k++)
        {
            Blit(down[k + 1], down[k], null, Reads.Cross, none, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.Resample(ref r, c, NoCb1, ref t, in v), half: true);
            BlurBoth(down[k + 1]);
        }
        var spreadCb = Cb((149, 0f, 0f, 0f, s.BloomSpread));
        Target dest = down[levels];
        for (int i = levels; i > 0; i--)
        {
            Blit(up[i - 1], dest, down[i - 1], Reads.Cross, spreadCb, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.ResampleAndCombine(ref r, c, NoCb1, ref t, in v), half: true);
            dest = up[i - 1];
        }

        if (!flares) return dest;

        // The flares: vertical, the same width at every level, each blurred up and down.
        int f0 = (int)(Lerp(512f, frame.W, s.FlaresResolution / 10f) / 4f) * 4;
        float shrink = 1.7777778f * s.FlaresSpread * f0 / 512f;
        var fdown = new Target[levels + 1]; var fup = new Target[levels + 1];
        int fw = f0;
        for (int l = 0; l <= levels; l++)
        {
            int across = Math.Max(1, (int)(fw / shrink));
            int w = s.FlaresVertical ? f0 : across, h = s.FlaresVertical ? across : f0;
            fdown[l] = new Target(w, h); fup[l] = new Target(w, h);
            fw /= 2;
        }
        var flCb = Cb((152, s.FlaresIntensity, s.FlaresThreshold, 0f, s.FlaresMaxBrightness));
        if (flaresLayer != null && s.FlaresLeaveOutLayer)
            Blit(fdown[0], frame, flaresLayer, Reads.Centre, flCb, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.FlaresLuminanceLayer(ref r, c, NoCb1, ref t, in v), half: true);
        else
            Blit(fdown[0], frame, null, Reads.Centre, flCb, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.FlaresLuminance(ref r, c, NoCb1, ref t, in v), half: true);
        fdown[0] = BlurOne(fdown[0], s.FlaresVertical);
        for (int n = 0; n < levels; n++)
        {
            Blit(fdown[n + 1], fdown[n], null, Reads.Cross, none, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.Resample(ref r, c, NoCb1, ref t, in v), half: true);
            fdown[n + 1] = BlurOne(fdown[n + 1], s.FlaresVertical);
        }
        var frCb = Cb((150, s.FlaresTint.r, s.FlaresTint.g, s.FlaresTint.b, s.FlaresTint.a), (152, s.FlaresIntensity, s.FlaresThreshold, 0f, s.FlaresMaxBrightness),
                      (149, 0f, 0f, 0f, s.BloomSpread));
        Target fdest = fdown[levels];
        for (int i = levels; i > 0; i--)
        {
            // _BloomTex is this level's down target; the last step tints and scales.
            if (i == 1)
                Blit(fup[i - 1], fdest, fdown[i], Reads.Cross, frCb, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.FlaresResample(ref r, c, NoCb1, ref t, in v), half: true);
            else
                Blit(fup[i - 1], fdest, fdown[i], Reads.Cross, spreadCb, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.ResampleAndCombine(ref r, c, NoCb1, ref t, in v), half: true);
            fdest = fup[i - 1];
        }
        // BlendOneOne: the flares onto the bloom, into the bloom's top down target.
        Blit(down[0], fdest, dest, Reads.Centre, none, (ref GameRegisters r, float[] c, ref Pair t, in GameInputs v) => GamePostProgram.Combine(ref r, c, NoCb1, ref t, in v), half: true);
        return down[0];
    }

    private static void BlurBoth(Target t)
    {
        var temp = new Target(t.W, t.H);
        var none = Cb();
        Blit(temp, t, null, Reads.BlurAcross, none, (ref GameRegisters r, float[] c, ref Pair x, in GameInputs v) => GamePostProgram.Blur(ref r, c, NoCb1, ref x, in v), half: true);
        Blit(t, temp, null, Reads.BlurUpDown, none, (ref GameRegisters r, float[] c, ref Pair x, in GameInputs v) => GamePostProgram.Blur(ref r, c, NoCb1, ref x, in v), half: true);
    }

    /// <summary>BlurThisOneDirection: into a new target, which takes the old one's place.</summary>
    private static Target BlurOne(Target t, bool vertical)
    {
        var temp = new Target(t.W, t.H);
        Blit(temp, t, null, vertical ? Reads.BlurUpDown : Reads.BlurAcross, Cb(), (ref GameRegisters r, float[] c, ref Pair x, in GameInputs v) => GamePostProgram.Blur(ref r, c, NoCb1, ref x, in v), half: true);
        return temp;
    }

    private static readonly Target NoBloom = new(1, 1);

    /// <summary>One screen pixel through the rest of the game's post-processing:
    /// Beautify's final pass (with <paramref name="bloom"/>, or none), the
    /// camera's target, then URP's pass - clamped, through its grading table,
    /// the camera's target again. Linear light, for the screen's sRGB.</summary>
    internal static (float r, float g, float b) ComposeAt(Target frame, Target? bloom, Settings s, int sx, int sy, float[] table)
    {
        var cb = s.ComposeCb ??= ComposeCb(s);
        var tex = new ComposeTextures { Frame = frame, Bloom = bloom ?? NoBloom, Settings = s };
        var inputs = new GameInputs { v1x = (sx + 0.5f) / frame.W, v1y = (sy + 0.5f) / frame.H };
        var reg = new GameRegisters();
        RunCompose(s, ref reg, cb, ref tex, in inputs);
        float r = Small(reg.o0x, 6), g = Small(reg.o0y, 6), b = Small(reg.o0z, 5);
        return Grade(r, g, b, s, table);
    }

    /// <summary>URP's pass after Beautify, as the game's runs it (low dynamic
    /// range grading, its internal table): clamped to 0..1, looked up between
    /// the table's two nearest slices (ApplyLut2D), times the exposure, into
    /// the camera's 11-11-10-bit target.</summary>
    internal static (float r, float g, float b) Grade(float r, float g, float b, Settings s, float[] table)
    {
        r = Math.Clamp(r, 0f, 1f); g = Math.Clamp(g, 0f, 1f); b = Math.Clamp(b, 0f, 1f);
        var (px, py, pz, _) = s.LutParams;
        float z = b * pz, shift = MathF.Floor(z);
        float ux = r * pz * px + px * 0.5f, uy = g * pz * py + py * 0.5f;
        ux += shift * py;
        int tw = (int)MathF.Round(1f / px), th = (int)MathF.Round(1f / py);
        var lo = GameSampling.Bilinear(table, tw, th, ux, uy);
        var hi = GameSampling.Bilinear(table, tw, th, ux + py, uy);
        float t = z - shift;
        float rr = lo.Item1 + (hi.Item1 - lo.Item1) * t, gg = lo.Item2 + (hi.Item2 - lo.Item2) * t, bb = lo.Item3 + (hi.Item3 - lo.Item3) * t;
        return (Small(rr, 6), Small(gg, 6), Small(bb, 5));
    }

    /// <summary>The final pass's constants, made once (for the graphics card's copy of it too).</summary>
    internal static float[] ComposeConstants(Settings s) => s.ComposeCb ??= ComposeCb(s);

    /// <summary>The constants of the bloom and flares passes (GpuPost runs them on the card).</summary>
    internal static float[] PassConstants(params (int reg, float x, float y, float z, float w)[] values) => Cb(values);

    /// <summary>The final pass's constants: where the game's compiled programs read each of Beautify's values
    /// (their parameter blobs: _Params 144, _Bloom 146, _FXColor 148, _ColorBoost 149, _TintColor 150, _Purkinje 151,
    /// _ColorTemp 158, _LUTTex_TexelSize 161, _Vignetting 163, _VignettingData 164, _VignettingData2 165). The
    /// program without the weathers' keywords reads none of 144, 158 or 161.</summary>
    private static float[] ComposeCb(Settings s) => Cb((144, s.Params.x, s.Params.y, s.Params.z, s.Params.w),
        (146, s.BloomIntensity, 0f, 0f, s.BloomThreshold), (148, s.FXColor.x, s.FXColor.y, s.FXColor.z, s.FXColor.w),
        (149, s.ColorBoost.x, s.ColorBoost.y, s.ColorBoost.z, s.ColorBoost.w), (150, s.TintColor.x, s.TintColor.y, s.TintColor.z, s.TintColor.w),
        (151, s.Purkinje.x, s.Purkinje.y, s.Purkinje.z, s.Purkinje.w), (158, s.ColorTemp.x, s.ColorTemp.y, s.ColorTemp.z, s.ColorTemp.w),
        (161, s.LutTexelSize.x, s.LutTexelSize.y, s.LutTexelSize.z, s.LutTexelSize.w), (163, s.Vignetting.x, s.Vignetting.y, s.Vignetting.z, s.Vignetting.w),
        (164, s.VignettingData.x, s.VignettingData.y, s.VignettingData.z, s.VignettingData.w), (165, s.VignettingData2, 0f, 0f, 0f));

    /// <summary>The final pass over the frame, with the bloom: Beautify's output,
    /// in the camera's 11-11-10-bit floats.</summary>
    internal static Target Compose(Target frame, Target bloom, Settings s)
    {
        var cb = ComposeCb(s);
        var dest = new Target(frame.W, frame.H);
        var tex = new ComposeTextures { Frame = frame, Bloom = bloom, Settings = s };
        Parallel.For(0, frame.H, y =>
        {
            float v = (y + 0.5f) / frame.H;
            for (int x = 0; x < frame.W; x++)
            {
                float u = (x + 0.5f) / frame.W;
                var inputs = new GameInputs { v1x = u, v1y = v };
                var reg = new GameRegisters();
                var t = tex;
                RunCompose(s, ref reg, cb, ref t, in inputs);
                int o = (y * frame.W + x) * 4;
                dest.Px[o] = reg.o0x; dest.Px[o + 1] = reg.o0y; dest.Px[o + 2] = reg.o0z;
                ToFrameFormat(dest.Px, o);
            }
        });
        return dest;
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);
}
