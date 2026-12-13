using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.Vorbis;
using NAudio.Wave;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Services.Audio;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The editor's ambience player (the beach loop of a place's preview): it is handed the loops that should play now
/// and starts the missing ones, stops the others and leaves the same ones alone; and a machine with no sound device
/// leaves the editor quiet, with no exception. What it was given is measured through <c>Playing</c> and <c>Starts</c>;
/// a fake output stands for the device.
/// </summary>
public sealed class AmbiencePlayerTests
{
    private sealed class FakeOutput : IWavePlayer
    {
        public int Inits, Plays, Stops, Disposed;
        public bool ThrowOnInit, ThrowOnPlay;
        public WaveFormat OutputWaveFormat => WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;
        public float Volume { get; set; } = 1f;
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        /// <summary>What the player gave the device to read: the real mixer, read here without a sound.</summary>
        public IWaveProvider? Source;
        /// <summary>The device going away under the sound (unplugged, taken by another program).</summary>
        public void Lose(Exception? why = null) => PlaybackStopped?.Invoke(this, new StoppedEventArgs(why));
        public void Init(IWaveProvider waveProvider) { Source = waveProvider; Inits++; if (ThrowOnInit) throw new InvalidOperationException("no device"); }
        public void Play() { Plays++; if (ThrowOnPlay) throw new InvalidOperationException("no device"); PlaybackState = PlaybackState.Playing; }
        public void Pause() { }
        public void Stop() { Stops++; PlaybackState = PlaybackState.Stopped; }
        public void Dispose() { Disposed++; }
    }

    private static string Beach => AmbientSound.Vanilla("beach")!.ClipPath;

    private static IReadOnlyList<(string Id, string Path, float Gain)> Loops(float gain = 0.12f)
        => new[] { ("beach", Beach, gain) };

    [Fact]
    public void SettingTheSameLoopsAgainDoesNotRestartThem()
    {
        var output = new FakeOutput();
        using var player = new AmbiencePlayer(() => output);
        player.Set(Loops());
        player.Set(Loops());
        player.Set(Loops());
        Assert.Equal(1, player.Starts);
        Assert.Equal(1, output.Inits);
        Assert.Equal(("beach", 0.12f), Assert.Single(player.Playing));

        // Control: the loop dropped and set again is a new start.
        player.Set(Array.Empty<(string, string, float)>());
        player.Set(Loops());
        Assert.Equal(2, player.Starts);
    }

    [Fact]
    public void AnEmptyListStopsEverything()
    {
        using var player = new AmbiencePlayer(() => new FakeOutput());
        player.Set(Loops());
        Assert.Single(player.Playing);
        player.Set(Array.Empty<(string, string, float)>());
        Assert.Empty(player.Playing);
        // Control: a list with the loop in it plays it.
        player.Set(Loops());
        Assert.Single(player.Playing);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void NoSoundDeviceIsQuiet(bool failsOnInit, bool failsOnPlay)
    {
        var output = new FakeOutput { ThrowOnInit = failsOnInit, ThrowOnPlay = failsOnPlay };
        using var player = new AmbiencePlayer(() => output);
        var thrown = Record.Exception(() => player.Set(Loops()));
        Assert.Null(thrown);
        Assert.Equal(("beach", 0.12f), Assert.Single(player.Playing));
        Assert.Equal(1, output.Inits);   // it did try: the failure was met and swallowed

        // And a factory that itself throws.
        using var none = new AmbiencePlayer(() => throw new InvalidOperationException("no device"));
        Assert.Null(Record.Exception(() => none.Set(Loops())));
        Assert.Single(none.Playing);

        // Control: a working device is Init'd and played.
        var good = new FakeOutput();
        using var fine = new AmbiencePlayer(() => good);
        fine.Set(Loops());
        Assert.Equal(1, good.Inits);
        Assert.Equal(1, good.Plays);
    }

    [Fact]
    public void DisposingStopsTheDeviceAndNothingPlaysAfter()
    {
        var output = new FakeOutput();
        var player = new AmbiencePlayer(() => output);
        player.Set(Loops());
        player.Dispose();
        Assert.True(output.Disposed > 0);
        Assert.Empty(player.Playing);
        Assert.Null(Record.Exception(() => player.Set(Loops())));
        Assert.Empty(player.Playing);
    }

    [Fact]
    public void UnderTestsWithNoDeviceGivenNothingIsPlayedAndItIsRecorded()
    {
        Assert.True(TestMode.Active);
        using var player = new AmbiencePlayer();
        player.Set(Loops(0.3f));
        Assert.Equal(("beach", 0.3f), Assert.Single(player.Playing));
        Assert.Equal(1, player.Starts);
    }

    // ── What the player gives the device: the real mixer, read offline ───

    private const int Rate = 44100;

    private string _scratch = "";

    /// <summary>A one second stereo clip of a 440 Hz tone at half scale, written as the editor writes an OGG.</summary>
    private string ToneClip()
    {
        _scratch = Path.Combine(Path.GetTempPath(), "smsmodforge-ambience-player-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_scratch);
        var tone = new float[Rate];
        for (int i = 0; i < tone.Length; i++) tone[i] = 0.5f * (float)Math.Sin(2 * Math.PI * 440 * i / Rate);
        string path = Path.Combine(_scratch, "tone.ogg");
        new AudioData(new[] { tone, (float[])tone.Clone() }, Rate).WriteOgg(path, 0.9f);
        return path;
    }

    private void Clean() { try { if (_scratch != "") Directory.Delete(_scratch, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    /// <summary>What the clip decodes to (left channel), as the player's own reader decodes it.</summary>
    private static float[] Decoded(string path)
    {
        using var r = new VorbisWaveReader(path);
        var all = new List<float>();
        var buf = new float[4096];
        var sp = r.ToSampleProvider();
        int n;
        while ((n = sp.Read(buf, 0, buf.Length)) > 0)
            for (int i = 0; i < n; i += 2) all.Add(buf[i]);
        return all.ToArray();
    }

    /// <summary>The next frames of what the device would play, left channel.</summary>
    private static float[] Read(FakeOutput output, int frames)
    {
        var bytes = new byte[frames * 8];
        int got = 0;
        while (got < bytes.Length)
        {
            int n = output.Source!.Read(bytes, got, bytes.Length - got);
            if (n == 0) break;
            got += n;
        }
        var left = new float[got / 8];
        for (int i = 0; i < left.Length; i++) left[i] = BitConverter.ToSingle(bytes, i * 8);
        return left;
    }

    private static IReadOnlyList<(string Id, string Path, float Gain)> ToneLoops(string path, float gain)
        => new[] { ("beach", path, gain) };

    private static readonly IReadOnlyList<(string Id, string Path, float Gain)> Nothing = Array.Empty<(string, string, float)>();

    private static bool CanBeWrittenTo(string path)
    {
        try { using var f = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None); return true; }
        catch (IOException) { return false; }
    }

    [Fact]
    public void ItFadesInOverAQuarterSecondThenPlaysTheClipAtItsGain()
    {
        string path = ToneClip();
        try
        {
            var src = Decoded(path);
            var output = new FakeOutput();
            using var player = new AmbiencePlayer(() => output);
            player.Set(ToneLoops(path, 0.5f));
            var heard = Read(output, 20000);

            // From silence, not a click.
            Assert.True(Math.Abs(heard[0]) < 0.001f, "the first sample is not silent: " + heard[0]);
            // Half way up the ramp it is about half the level (over the stretch where the tone is loud enough to tell).
            double sum = 0; int count = 0;
            for (int i = 5000; i < 6100; i++)
                if (Math.Abs(src[i]) > 0.2f) { sum += heard[i] / (0.5f * src[i]); count++; }
            Assert.True(count > 50);
            Assert.InRange(sum / count, 0.4, 0.6);
            // And once up it is the gain times the source, sample for sample.
            for (int i = 11025 + 100; i < 20000; i++)
                Assert.True(Math.Abs(heard[i] - 0.5f * src[i]) < 1e-4f, "frame " + i + ": " + heard[i] + " vs " + 0.5f * src[i]);

            // Control: another gain gives another level.
            var other = new FakeOutput();
            using var quieter = new AmbiencePlayer(() => other);
            quieter.Set(ToneLoops(path, 0.25f));
            var quiet = Read(other, 20000);
            for (int i = 11025 + 100; i < 20000; i++)
                Assert.True(Math.Abs(quiet[i] - 0.25f * src[i]) < 1e-4f);
            Assert.Contains(Enumerable.Range(11200, 8000), i => Math.Abs(quiet[i] - heard[i]) > 0.05f);
        }
        finally { Clean(); }
    }

    [Fact]
    public void PastTheClipsEndItWrapsWithoutAGap()
    {
        string path = ToneClip();
        try
        {
            var src = Decoded(path);
            var output = new FakeOutput();
            using var player = new AmbiencePlayer(() => output);
            player.Set(ToneLoops(path, 0.5f));
            var heard = Read(output, src.Length + 30000);
            Assert.Equal(src.Length + 30000, heard.Length);
            // Around the end and past it: the clip's start again, sample for sample, no silence between.
            for (int i = src.Length - 200; i < src.Length + 20000; i++)
            {
                float want = 0.5f * src[i % src.Length];
                Assert.True(Math.Abs(heard[i] - want) < 1e-4f, "frame " + i + ": " + heard[i] + " vs " + want);
            }
            // Control: the tone sounds there (so the equality above says something).
            Assert.Contains(heard.Skip(src.Length).Take(2000), v => Math.Abs(v) > 0.05f);
        }
        finally { Clean(); }
    }

    [Fact]
    public void LettingGoFadesOutToSilenceAndClosesTheClip()
    {
        string path = ToneClip();
        try
        {
            var output = new FakeOutput();
            using var player = new AmbiencePlayer(() => output);
            player.Set(ToneLoops(path, 0.5f));
            Read(output, 15000);
            Assert.False(CanBeWrittenTo(path), "control: the clip should be open while it plays");

            player.Set(Nothing);
            var heard = Read(output, 14000);
            // Down to nothing within about a quarter of a second, and nothing after.
            for (int i = 11100; i < heard.Length; i++) Assert.True(heard[i] == 0f, "frame " + i + " still sounds: " + heard[i]);
            // Control: it did not cut at once - the first stretch still sounds.
            Assert.Contains(heard.Take(2000), v => Math.Abs(v) > 0.01f);
            Assert.True(CanBeWrittenTo(path), "the clip is still held open after the fade out");
        }
        finally { Clean(); }
    }

    [Fact]
    public void DisposingClosesTheClipAndNothingMoreIsRead()
    {
        string path = ToneClip();
        try
        {
            var output = new FakeOutput();
            var player = new AmbiencePlayer(() => output);
            player.Set(ToneLoops(path, 0.5f));
            Assert.Contains(Read(output, 15000), v => Math.Abs(v) > 0.05f);   // control: it sounds first
            Assert.False(CanBeWrittenTo(path));
            player.Dispose();
            Assert.True(CanBeWrittenTo(path), "the clip is still open after Dispose");
            Assert.All(Read(output, 5000), v => Assert.Equal(0f, v));
        }
        finally { Clean(); }
    }

    [Fact]
    public void ALoopLeftFadingWhenDisposedClosesItsClipToo()
    {
        string path = ToneClip();
        try
        {
            var output = new FakeOutput();
            var player = new AmbiencePlayer(() => output);
            player.Set(ToneLoops(path, 0.5f));
            Read(output, 15000);
            player.Set(Nothing);     // fading, not yet read to its end
            Assert.False(CanBeWrittenTo(path), "control: still open while it fades");
            player.Dispose();
            Assert.True(CanBeWrittenTo(path), "a loop left in the mixer kept its clip open");
        }
        finally { Clean(); }
    }

    // ── The device lost under a playing sound ────────────────────────────

    private static bool Soon(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++) Thread.Sleep(30);
        return done();
    }

    [Fact]
    public void ALostDeviceIsOpenedAgainAndTheSoundGoesOn()
    {
        string path = ToneClip();
        try
        {
            var made = new List<FakeOutput>();
            using var player = new AmbiencePlayer(() => { var o = new FakeOutput(); made.Add(o); return o; }) { RetryDelayMs = 50 };
            player.Set(ToneLoops(path, 0.5f));
            Assert.Single(made);
            made[0].Lose(new InvalidOperationException("the device was unplugged"));

            Assert.True(Soon(() => made.Count == 2 && made[1].Plays == 1), "the device was not opened again");
            Assert.True(made[0].Disposed > 0);
            Assert.Contains(Read(made[1], 15000), v => Math.Abs(v) > 0.05f);
            Assert.Equal(("beach", 0.5f), Assert.Single(player.Playing));
            Assert.Equal(1, player.Starts);   // the same loop, carried on
        }
        finally { Clean(); }
    }

    [Fact]
    public void ADeviceThatIsNotLostIsNotOpenedAgain()
    {
        string path = ToneClip();
        try
        {
            var made = new List<FakeOutput>();
            using var player = new AmbiencePlayer(() => { var o = new FakeOutput(); made.Add(o); return o; }) { RetryDelayMs = 50 };
            player.Set(ToneLoops(path, 0.5f));
            Thread.Sleep(400);
            Assert.Single(made);   // control for the test above
            Assert.Equal(0, made[0].Disposed);
        }
        finally { Clean(); }
    }

    [Fact]
    public void WhenTheSecondTryFailsTheNextSetTriesAgain()
    {
        string path = ToneClip();
        try
        {
            var made = new List<FakeOutput>();
            using var player = new AmbiencePlayer(() =>
            {
                var o = new FakeOutput { ThrowOnInit = made.Count == 1 };   // the retry fails
                made.Add(o);
                return o;
            }) { RetryDelayMs = 50 };
            player.Set(ToneLoops(path, 0.5f));
            made[0].Lose();
            Assert.True(Soon(() => made.Count == 2), "no second try");
            Thread.Sleep(300);
            Assert.Equal(2, made.Count);          // once only: not a loop of tries
            player.Set(ToneLoops(path, 0.5f));    // the next sync
            Assert.Equal(3, made.Count);
            Assert.Equal(1, made[2].Plays);
            Assert.Contains(Read(made[2], 15000), v => Math.Abs(v) > 0.05f);
        }
        finally { Clean(); }
    }
}
