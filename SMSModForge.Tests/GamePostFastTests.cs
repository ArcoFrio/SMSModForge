using System;
using System.IO;
using System.Linq;
using SMSModForge.Rendering;
using Xunit;
using Xunit.Abstractions;

namespace SMSModForge.Tests;

/// <summary>
/// The fast bloom and flares (GamePostFast, 1.9.1) are the transpiled passes'
/// to the bit: the same frame through both, every value of the result equal.
/// The frames: the shipped room as the camera's target holds it, and a
/// synthetic one with hot spots up to four times white (the flares work on
/// those), and each again with a buffer set kept from a frame of another
/// size (what a preview's <see cref="GamePost.Work"/> carries over).
/// </summary>
public sealed class GamePostFastTests
{
    private readonly ITestOutputHelper _out;
    public GamePostFastTests(ITestOutputHelper o) => _out = o;

    private static GamePost.Target Room()
    {
        var backdrop = PreviewBackdrop.Load(Path.Combine(TranslationCoverageTests.EditorDir, "Resources", "Backdrops", "MyRoom"));
        return BackdropRender.Scene(new BackdropScene(backdrop));
    }

    private static GamePost.Target HotSpots()
    {
        var t = new GamePost.Target(960, 540);
        var rng = new Random(7);
        for (int i = 0; i < t.Px.Length; i += 4) { t.Px[i] = (float)rng.NextDouble() * 0.5f; t.Px[i + 1] = (float)rng.NextDouble() * 0.4f; t.Px[i + 2] = (float)rng.NextDouble() * 0.3f; t.Px[i + 3] = 1f; }
        for (int k = 0; k < 40; k++)
        {
            int cx = rng.Next(960), cy = rng.Next(540), r = rng.Next(2, 30);
            for (int y = Math.Max(0, cy - r); y < Math.Min(540, cy + r); y++)
                for (int x = Math.Max(0, cx - r); x < Math.Min(960, cx + r); x++)
                {
                    int o = (y * 960 + x) * 4;
                    t.Px[o] = 4f * (float)rng.NextDouble(); t.Px[o + 1] = 3f * (float)rng.NextDouble(); t.Px[o + 2] = 2f;
                }
        }
        return t;
    }

    [Theory]
    [InlineData("room", true)]
    [InlineData("room", false)]
    [InlineData("hot", true)]
    [InlineData("hot", false)]
    public void TheFastPassesAreTheTranspiledOnesToTheBit(string frameName, bool flares)
    {
        var frame = frameName == "room" ? Room() : HotSpots();
        var s = new GamePost.Settings();
        var reference = GamePost.BloomAndFlares(frame, s, flares);
        var work = new GamePost.Work();
        // A frame of another size first: the kept buffers must be remade, not misused.
        GamePost.BloomAndFlaresFast(new GamePost.Target(640, 360), s, flares, work);
        var fast = GamePost.BloomAndFlaresFast(frame, s, flares, work);
        var again = GamePost.BloomAndFlaresFast(frame, s, flares, work);
        Assert.Equal(reference.W, fast.W);
        Assert.Equal(reference.H, fast.H);
        int differ = 0;
        for (int i = 0; i < reference.Px.Length; i++) if (BitConverter.SingleToInt32Bits(reference.Px[i]) != BitConverter.SingleToInt32Bits(fast.Px[i])) differ++;
        int differAgain = Enumerable.Range(0, reference.Px.Length).Count(i => reference.Px[i] != again.Px[i]);
        double lit = reference.Px.Where((v, i) => i % 4 < 3 && v > 0f).Count() / (reference.Px.Length * 0.75);
        _out.WriteLine($"{frameName}, flares {flares}: {reference.W}x{reference.H}, {lit:P1} of values lit, {differ} values differ (again: {differAgain})");
        Assert.True(lit > 0.01, "the bloom is all but black - the check would pass for nothing");
        Assert.Equal(0, differ);
        Assert.Equal(0, differAgain);
    }

    /// <summary>The passes store through a half float by the bits (HalfRound) - the
    /// library's own conversion, every float from 2^-30 to past the halves' top,
    /// both signs, every 7th bit pattern (ties to even among them), equal.</summary>
    [Fact]
    public void HalfRoundIsTheLibrarysConversion()
    {
        int differ = 0, checkedCount = 0;
        for (uint bits = 0x30800000u; bits < 0x48000000u; bits += 7)
            foreach (uint sign in new[] { 0u, 0x80000000u })
            {
                float x = BitConverter.UInt32BitsToSingle(bits | sign);
                checkedCount++;
                if (BitConverter.SingleToUInt32Bits(GamePost.HalfRound(x)) != BitConverter.SingleToUInt32Bits((float)(Half)x)) differ++;
            }
        foreach (float x in new[] { 0f, -0f, 1f, 65504f, 65519.99f, 65520f, 6.1035156e-05f, 6.1035152e-05f })
        {
            checkedCount++;
            if (BitConverter.SingleToUInt32Bits(GamePost.HalfRound(x)) != BitConverter.SingleToUInt32Bits((float)(Half)x)) differ++;
        }
        _out.WriteLine($"{checkedCount} floats, {differ} rounded otherwise");
        Assert.Equal(0, differ);
    }

    /// <summary>
    /// Under the outside weathers' Volumes (2026-11-30) the bloom's threshold is Beautify's "conservative" one
    /// (BEAUTIFY_BLOOM_PROP_THRESHOLDING, p3_ps_20568): the fast pass written out from it is the transpiled program
    /// to the bit, with the shipped weathers' settings. Control: the same settings with the hard threshold make
    /// another bloom - the comparison sees which threshold ran.
    /// </summary>
    [Theory]
    [InlineData("room", "Outside", "Rain")]
    [InlineData("hot", "Outside", "Rain")]
    [InlineData("hot", "Outside", "Snow")]
    public void TheFastConservativeBloomIsTheTranspiledOneToTheBit(string frameName, string form, string kind)
    {
        var frame = frameName == "room" ? Room() : HotSpots();
        var s = GamePost.Settings.ForWeather(form, kind);
        Assert.True(s != null, $"no shipped settings for {form} {kind}");
        Assert.True(s!.BloomConservative, $"{form} {kind}'s Volume does not make the bloom's threshold conservative");
        var reference = GamePost.BloomAndFlares(frame, s, true);
        var fast = GamePost.BloomAndFlaresFast(frame, s, true, new GamePost.Work());
        int differ = Enumerable.Range(0, reference.Px.Length).Count(i => BitConverter.SingleToInt32Bits(reference.Px[i]) != BitConverter.SingleToInt32Bits(fast.Px[i]));
        double lit = reference.Px.Where((v, i) => i % 4 < 3 && v > 0f).Count() / (reference.Px.Length * 0.75);
        // A copy of its own (the shipped one is shared): the hard threshold.
        var hardSettings = GamePost.Settings.FromWeatherFile(Path.Combine(GamePost.Settings.WeatherFolder, "grading-" + form + kind + ".json"));
        hardSettings.BloomConservative = false;
        var hard = GamePost.BloomAndFlaresFast(frame, hardSettings, true, new GamePost.Work());
        int apart = Enumerable.Range(0, reference.Px.Length).Count(i => reference.Px[i] != hard.Px[i]);
        _out.WriteLine($"{frameName}, {form} {kind}: {lit:P1} of values lit, {differ} values differ; the hard threshold's bloom differs at {apart}");
        Assert.True(lit > 0.01, "the bloom is all but black - the check would pass for nothing");
        Assert.True(apart > reference.Px.Length / 100, $"the hard threshold's bloom is the conservative one's but at {apart} values - the comparison cannot tell them apart");
        Assert.Equal(0, differ);
    }

    /// <summary>A picture of the flares' layer (what Beautify draws of the Default and UI layers: the game's particles): over
    /// black, the frame's size, rows from the bottom - discs of 0.01 to 0.4 over some of the hot spots' places, and a few of
    /// 0.009, which leave nothing out (the program's edge is 0.01).</summary>
    internal static GamePost.Target FlaresLayer(int seed = 11)
    {
        var t = new GamePost.Target(960, 540);
        var rng = new Random(seed);
        for (int k = 0; k < 60; k++)
        {
            int cx = rng.Next(960), cy = rng.Next(540), r = rng.Next(2, 24);
            float v = k % 6 == 0 ? 0.009f : 0.01f + 0.39f * (float)rng.NextDouble();
            for (int y = Math.Max(0, cy - r); y < Math.Min(540, cy + r); y++)
                for (int x = Math.Max(0, cx - r); x < Math.Min(960, cx + r); x++)
                {
                    int o = (y * 960 + x) * 4;
                    t.Px[o + (k % 3)] = v; t.Px[o + 3] = 1f;
                }
        }
        return t;
    }

    /// <summary>
    /// Under a weather's Volume the flares leave out what is drawn on Beautify's layer (BEAUTIFY_ANAMORPHIC_FLARES_USE_LAYER,
    /// p17_ps_20638, Task 9c): the fast pass written out from it is the transpiled program to the bit, with a layer of discs.
    /// Controls: the layer changes the flares (the fast pass without it differs); a layer under the program's edge everywhere
    /// is the program without it times 1, to the bit (with nothing of the weather drawn the flares are the clear ones).
    /// </summary>
    [Theory]
    [InlineData("room", "Outside", "Snow")]
    [InlineData("hot", "Outside", "Rain")]
    [InlineData("hot", "Inside", "Rain")]
    public void TheFastFlaresLeaveTheLayerOutAsTheTranspiledProgram(string frameName, string form, string kind)
    {
        var frame = frameName == "room" ? Room() : HotSpots();
        var s = GamePost.Settings.ForWeather(form, kind);
        Assert.True(s != null && s.FlaresLeaveOutLayer, $"{form} {kind}'s Volume does not leave the flares' layer out");
        var layer = FlaresLayer();
        var reference = GamePost.BloomAndFlares(frame, s!, true, layer);
        var fast = GamePost.BloomAndFlaresFast(frame, s!, true, new GamePost.Work(), layer);
        int differ = Enumerable.Range(0, reference.Px.Length).Count(i => BitConverter.SingleToInt32Bits(reference.Px[i]) != BitConverter.SingleToInt32Bits(fast.Px[i]));
        var without = GamePost.BloomAndFlaresFast(frame, s!, true, new GamePost.Work());
        int changed = Enumerable.Range(0, reference.Px.Length).Count(i => reference.Px[i] != without.Px[i]);
        var faint = new GamePost.Target(960, 540);
        for (int i = 0; i < faint.Px.Length; i += 4) { faint.Px[i] = 0.009f; faint.Px[i + 1] = 0.0099f; faint.Px[i + 2] = 0.005f; faint.Px[i + 3] = 1f; }
        var underEdge = GamePost.BloomAndFlaresFast(frame, s!, true, new GamePost.Work(), faint);
        int faintApart = Enumerable.Range(0, reference.Px.Length).Count(i => BitConverter.SingleToInt32Bits(underEdge.Px[i]) != BitConverter.SingleToInt32Bits(without.Px[i]));
        _out.WriteLine($"{frameName}, {form} {kind}: {differ} values differ from the transpiled program; the layer changes {changed} of {reference.Px.Length}; a layer under the edge: {faintApart} differ from none");
        Assert.True(changed > reference.Px.Length / 200, $"control: the layer changes only {changed} values - the comparison cannot see it");
        Assert.Equal(0, faintApart);
        Assert.Equal(0, differ);
    }

    /// <summary>The control: the comparison sees a difference when there is one -
    /// the flares change the bloom of the hot frame.</summary>
    [Fact]
    public void TheComparisonSeesTheFlares()
    {
        var frame = HotSpots();
        var s = new GamePost.Settings();
        var withFlares = GamePost.BloomAndFlaresFast(frame, s, true, new GamePost.Work());
        var without = GamePost.BloomAndFlaresFast(frame, s, false, new GamePost.Work());
        int differ = Enumerable.Range(0, withFlares.Px.Length).Count(i => withFlares.Px[i] != without.Px[i]);
        Assert.True(differ > withFlares.Px.Length / 100, $"only {differ} values differ with the flares on");
    }
}
