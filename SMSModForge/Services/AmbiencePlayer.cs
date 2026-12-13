using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace SMSModForge.Services;

/// <summary>
/// The sound of a place's ambience in the editor's preview (the beach's loop, the weather's): looping clips,
/// each faded in and out over a quarter of a second so nothing clicks, mixed through one output device. The editor owns
/// ONE of these (MainViewModel), so a place at full screen is one sound, never two.
/// <para/>
/// It is handed the loops that should play now (<see cref="Set"/>): the ones not playing start, the ones no longer
/// asked for fade out, the same ones go on - setting the same list again does nothing. <see cref="Playing"/> is
/// what was asked for, kept whatever the device does: a machine with no sound device (or one that refuses) leaves the
/// editor quiet - no exception, no window - and the record still says what should be heard.
/// <para/>
/// Under <see cref="TestMode"/> nothing is played: the record is all there is (as <see cref="SfxPreviewPlayer"/>
/// does), unless a test hands in an output of its own, which stands for the device and is a fake.
/// </summary>
public sealed class AmbiencePlayer : IDisposable
{
    /// <summary>A quarter of a second in and out.</summary>
    public const double FadeSeconds = 0.25;

    private const int Rate = 44100;

    private readonly Func<IWavePlayer>? _makeOutput;
    private readonly object _gate = new();
    private readonly List<(string Id, float Gain)> _playing = new();
    private readonly Dictionary<string, Loop> _live = new();
    private readonly Dictionary<string, string> _paths = new();   // id -> clip, for the ones wanted (to start again)
    private readonly List<Loop> _fading = new();                  // let go of, still in the mixer until their fade ends
    private IWavePlayer? _output;
    private MixingSampleProvider? _mixer;
    private Timer? _closer;
    private Timer? _retry;
    private bool _disposed;

    /// <param name="output">The device, made when a sound first plays: a seam for a failing one (tests). Null is the
    /// machine's default output.</param>
    public AmbiencePlayer(Func<IWavePlayer>? output = null) => _makeOutput = output;

    /// <summary>How long after a device is lost the player tries it once more, in milliseconds (the editor's 1 s; a
    /// test's much less).</summary>
    internal int RetryDelayMs { get; set; } = 1000;

    /// <summary>The loops that should be heard now - what was last asked for, under tests and on a machine with no
    /// device too.</summary>
    public IReadOnlyList<(string Id, float Gain)> Playing
    {
        get { lock (_gate) return _playing.ToArray(); }
    }

    /// <summary>How many loops have been started, over the player's life.</summary>
    public int Starts { get; private set; }

    /// <summary>
    /// The loops that should play now: missing ones start (fading in), the others stop (fading out), the same ones go
    /// on - at the gain they have been given now.
    /// </summary>
    public void Set(IReadOnlyList<(string Id, string Path, float Gain)> loops)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var wanted = loops.GroupBy(l => l.Id).Select(g => g.First()).ToList();

            // Out: the ones no longer asked for.
            foreach (var gone in _playing.Where(p => wanted.All(w => w.Id != p.Id)).ToList())
            {
                _playing.Remove(gone);
                _paths.Remove(gone.Id);
                if (_live.Remove(gone.Id, out var loop)) { loop.FadeOut(); _fading.Add(loop); }
            }
            _fading.RemoveAll(l => l.Done);

            // In: the missing ones; the same ones go on (at the gain now given).
            foreach (var (id, path, gain) in wanted)
            {
                int at = _playing.FindIndex(p => p.Id == id);
                if (at >= 0)
                {
                    _playing[at] = (id, gain);
                    _paths[id] = path;
                    if (_live.TryGetValue(id, out var same)) same.Gain = gain;
                    else Start(id, path, gain);   // a device that was lost, or never there: tried again
                    continue;
                }
                _playing.Add((id, gain));
                _paths[id] = path;
                Starts++;
                Start(id, path, gain);
            }

            if (_live.Count == 0) CloseSoon();
            else _closer?.Dispose();
            if (_live.Count > 0) _closer = null;
        }
    }

    private bool Silent => TestMode.Active && _makeOutput == null;

    private void Start(string id, string path, float gain)
    {
        if (Silent) return;
        try
        {
            if (!File.Exists(path)) return;
            if (_output == null)
            {
                var output = _makeOutput != null ? _makeOutput() : new WaveOutEvent();
                _mixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2)) { ReadFully = true };
                try
                {
                    output.Init(_mixer);
                    output.Play();
                }
                catch
                {
                    try { output.Dispose(); } catch { /* a device that fails is left alone */ }
                    _mixer = null;
                    return;
                }
                output.PlaybackStopped += OnPlaybackStopped;
                _output = output;
            }
            var loop = new Loop(path, gain);
            _live[id] = loop;
            _mixer!.AddMixerInput(loop);
        }
        catch
        {
            // No device, or a clip that cannot be read: the editor stays quiet.
            _live.Remove(id);
        }
    }

    /// <summary>When nothing is left to play (after the fade out), the device is let go, so nothing holds it open.</summary>
    private void CloseSoon()
    {
        if (_output == null) return;
        _closer?.Dispose();
        _closer = new Timer(_ =>
        {
            lock (_gate)
            {
                if (_live.Count > 0) return;
                CloseOutput();
            }
        }, null, (int)(FadeSeconds * 1000) + 200, Timeout.Infinite);
    }

    private void CloseOutput()
    {
        var output = _output;
        _output = null;
        _mixer = null;
        // Whatever is left in the mixer is let go of, its clip closed with it.
        foreach (var l in _fading) l.Kill();
        _fading.Clear();
        if (output == null) return;
        output.PlaybackStopped -= OnPlaybackStopped;
        try { output.Stop(); } catch { /* already gone */ }
        try { output.Dispose(); } catch { /* already gone */ }
    }

    /// <summary>The device stopped under the sound (unplugged, taken by another program: any cause): its loops are let
    /// go of and the device closed, but what should play is kept, and once more after a moment the device is opened
    /// again; if that fails too the next <see cref="Set"/> tries. Handed to the pool: this can be raised on the very
    /// thread that closing the device waits for.</summary>
    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
        => ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (_gate)
            {
                if (_disposed || !ReferenceEquals(sender, _output)) return;
                CloseOutput();
                foreach (var l in _live.Values) l.Kill();
                _live.Clear();
                if (_playing.Count == 0) return;
                _retry?.Dispose();
                _retry = new Timer(_ => TryAgain(), null, RetryDelayMs, Timeout.Infinite);
            }
        });

    private void TryAgain()
    {
        lock (_gate)
        {
            if (_disposed || _output != null) return;
            foreach (var (id, gain) in _playing.ToList())
                if (!_live.ContainsKey(id) && _paths.TryGetValue(id, out var path)) Start(id, path, gain);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _closer?.Dispose();
            _closer = null;
            _retry?.Dispose();
            _retry = null;
            CloseOutput();
            foreach (var l in _live.Values) l.Kill();
            _live.Clear();
            _playing.Clear();
            _paths.Clear();
        }
    }

    /// <summary>One clip: read from its start again when it ends, 44.1 kHz stereo, faded in at the start and out on
    /// <see cref="FadeOut"/> (then it reads no more, and the mixer lets it go).</summary>
    private sealed class Loop : ISampleProvider, IDisposable
    {
        private readonly VorbisWaveReader _reader;
        private readonly ISampleProvider _source;
        private float _level;           // 0..1, the fade
        private volatile bool _out;
        private volatile bool _killed;
        private volatile float _gain;
        private readonly float _step;   // the fade's change per frame
        private readonly object _lock = new();   // the audio thread reads while the editor lets go
        private bool _closed;

        public Loop(string path, float gain)
        {
            _reader = new VorbisWaveReader(path);
            ISampleProvider s = new Looping(_reader);
            if (s.WaveFormat.SampleRate != Rate) s = new WdlResamplingSampleProvider(s, Rate);
            if (s.WaveFormat.Channels == 1) s = new MonoToStereoSampleProvider(s);
            _source = s;
            _gain = gain;
            _step = (float)(1.0 / (FadeSeconds * Rate));
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);
        }

        public WaveFormat WaveFormat { get; }

        public float Gain { set => _gain = value; }

        public void FadeOut() => _out = true;

        /// <summary>Let go of at once: it reads no more and its clip is closed.</summary>
        public void Kill() { _killed = true; Dispose(); }

        /// <summary>Its clip is closed: it is out of the mixer or about to be.</summary>
        public bool Done => _closed;

        public int Read(float[] buffer, int offset, int count)
        {
            lock (_lock) return ReadLocked(buffer, offset, count);
        }

        private int ReadLocked(float[] buffer, int offset, int count)
        {
            if (_killed || _closed) { Dispose(); return 0; }
            int read = _source.Read(buffer, offset, count);
            float g = _gain;
            int frames = read / 2;
            for (int f = 0; f < frames; f++)
            {
                _level = _out ? Math.Max(0f, _level - _step) : Math.Min(1f, _level + _step);
                float k = g * _level;
                buffer[offset + 2 * f] *= k;
                buffer[offset + 2 * f + 1] *= k;
                if (_out && _level <= 0f)
                {
                    // Faded out: what is left of this read is silence, and the next read ends the input.
                    for (int i = 2 * (f + 1); i < read; i++) buffer[offset + i] = 0f;
                    _killed = true;
                    Dispose();
                    return 2 * (f + 1);
                }
            }
            return read;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_closed) return;
                _closed = true;
                try { _reader.Dispose(); } catch { /* closed */ }
            }
        }
    }

    /// <summary>A clip read again from its start when it ends.</summary>
    private sealed class Looping : ISampleProvider
    {
        private readonly VorbisWaveReader _reader;
        private readonly ISampleProvider _inner;

        public Looping(VorbisWaveReader reader) { _reader = reader; _inner = reader; }

        public WaveFormat WaveFormat => _inner.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = _inner.Read(buffer, offset + total, count - total);
                if (n == 0)
                {
                    if (_reader.Length == 0) break;
                    _reader.Position = 0;
                    n = _inner.Read(buffer, offset + total, count - total);
                    if (n == 0) break;
                }
                total += n;
            }
            return total;
        }
    }
}
