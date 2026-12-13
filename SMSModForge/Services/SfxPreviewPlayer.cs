using System;
using System.IO;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace SMSModForge.Services;

/// <summary>
/// Plays a single SFX clip for the editor's preview button. The pack's SFX are
/// OGG Vorbis, which WPF's <see cref="System.Windows.Media.MediaPlayer"/> can't
/// decode, so this uses NAudio.Vorbis to decode and WaveOut to play — through a
/// <see cref="VolumeSampleProvider"/> so the preview honours the SFX's authored
/// default volume. WAV / MP3 also work (via <see cref="AudioFileReader"/>).
/// <para/>
/// One clip at a time: starting a new preview stops the previous one. Editor-only;
/// the runtime plugin still plays SFX through Unity's audio.
/// </summary>
public sealed class SfxPreviewPlayer : IDisposable
{
    private IWavePlayer? _output;
    private WaveStream? _reader;

    /// <summary>Play <paramref name="absolutePath"/> at <paramref name="volume"/>
    /// (0..1). No-op when the file is missing or can't be decoded.</summary>
    public void Play(string absolutePath, float volume)
    {
        Stop();
        if (string.IsNullOrEmpty(absolutePath) || !File.Exists(absolutePath)) return;
        LastPlayedFile = absolutePath;
        LastVolume = volume;
        try
        {
            _reader = OpenReader(absolutePath);
            Length = _reader.TotalTime;
            // Nothing out loud under the test harness, as for a sound in memory.
            if (TestMode.Active)
            {
                _reader.Dispose();
                _reader = null;
                Playing(true);
                return;
            }
            // Not stopped at 1: a sound may be louder than full scale, as it
            // may in the game (see Model.GameLoudness).
            var sample = new VolumeSampleProvider(_reader.ToSampleProvider())
            {
                Volume = Math.Max(0f, volume),
            };
            _output = Output();
            _output.Init(sample);
            _output.Play();
            Playing(true);
        }
        catch
        {
            Stop();   // decode / output failure — leave nothing dangling
        }
    }

    /// <summary>Whether something is playing: asked to play and not stopped or played to its end since. Under the
    /// tests, where nothing is heard, until it is stopped.</summary>
    public bool IsPlaying { get; private set; }

    /// <summary>How long what is playing lasts, when it is known.</summary>
    public TimeSpan? Length { get; private set; }

    /// <summary>Something started, or stopped - stopped, or played to its end (the Music tab's small player at the
    /// window's top, Arco's visual round 2).</summary>
    public event EventHandler? PlayingChanged;

    private void Playing(bool on)
    {
        if (IsPlaying == on) return;
        IsPlaying = on;
        PlayingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A new output that says when it has played to the end. Its end is told on the thread that made it;
    /// one left behind by a newer sound says nothing.</summary>
    private WaveOutEvent Output()
    {
        var output = new WaveOutEvent();
        output.PlaybackStopped += (sender, _) => { if (ReferenceEquals(sender, _output)) Stop(); };
        return output;
    }

    /// <summary>
    /// Play a sound already in memory - an edited one, made by
    /// <see cref="Audio.SfxRenderer"/> - from <paramref name="fromSeconds"/>
    /// on. The SFX tab's editor plays from where its cursor is, and draws a
    /// line where the playing has got to (<see cref="Position"/>).
    /// </summary>
    /// <param name="loop">Frames of <paramref name="sound"/> that loop once reached, with no gap - a music
    /// track's intro and the part after it (2026-12-08) - or null to play once.</param>
    public void Play(Audio.AudioData sound, float volume, double fromSeconds = 0, (long Start, long End)? loop = null)
    {
        Stop();
        if (sound == null || sound.Frames == 0) return;
        LastPlayed = (sound, fromSeconds);
        LastLoop = loop;
        LastVolume = volume;
        // Under the test harness nothing is played out loud on the machine of
        // whoever runs the suite; what would have been is kept for the tests.
        Length = sound.SampleRate > 0 ? TimeSpan.FromSeconds(sound.Frames / (double)sound.SampleRate) : null;
        if (TestMode.Active) { Playing(true); return; }
        try
        {
            _output = Output();
            _output.Init(Provider(sound, volume, fromSeconds, out _memory, loop));
            _output.Play();
            Playing(true);
        }
        catch
        {
            Stop();
        }
    }

    private MemorySound? _memory;

    /// <summary>The gain the last sound was asked to play at.</summary>
    public float? LastVolume { get; private set; }

    /// <summary>The last file asked to play as it is.</summary>
    public string? LastPlayedFile { get; private set; }

    /// <summary>The last sound in memory asked to play, and from where.</summary>
    public (Audio.AudioData Sound, double From)? LastPlayed { get; private set; }

    /// <summary>The frames it was asked to loop, or null when it was to play once.</summary>
    public (long Start, long End)? LastLoop { get; private set; }

    /// <summary>How far into the sound in memory the playing has got, in
    /// seconds from its start; null when it is not playing one.</summary>
    public double? Position
        => _memory != null && _output?.PlaybackState == PlaybackState.Playing
            ? Heard(_memory, _output as IWavePosition) : null;

    /// <summary>
    /// How far the speakers have got, which is not how far the output has read.
    /// <para/>
    /// The output reads ahead a buffer at a time - about a sixth of a second -
    /// so a line drawn where the reading had got to jumped forward in steps,
    /// and a sound shorter than one buffer was read whole at once: its line was
    /// at the end before anything had been heard, and gone again before the
    /// sound ended (the author, 2026-10-21: "for very short audios I am not
    /// able to determine when the audio actually ends"). The device says what
    /// it has played; that, from where the playing began, is the place. Never
    /// past what has been read, in case a device counts ahead of itself.
    /// </summary>
    internal static double Heard(MemorySound memory, IWavePosition? device)
    {
        var format = device?.OutputWaveFormat;
        if (device == null || format == null || format.AverageBytesPerSecond <= 0) return memory.Seconds;
        double played = device.GetPosition() / (double)format.AverageBytesPerSecond;
        return memory.Place(Math.Min(memory.StartSeconds + played, memory.Seconds));
    }

    /// <summary>What the output is given to play: the sound in memory, from
    /// <paramref name="fromSeconds"/>, at <paramref name="volume"/>, looping
    /// <paramref name="loop"/>'s frames when given. Apart from
    /// <see cref="Play(Audio.AudioData, float, double, ValueTuple{long, long}?)"/> so a test can read it
    /// the way the output does, with no sound card involved.</summary>
    internal static ISampleProvider Provider(Audio.AudioData sound, float volume, double fromSeconds,
                                             out MemorySound memory, (long Start, long End)? loop = null)
    {
        memory = new MemorySound(sound, sound.FrameAt(fromSeconds), loop);
        return new VolumeSampleProvider(memory) { Volume = Math.Max(0f, volume) };
    }

    /// <summary>A sound in memory as NAudio reads it.</summary>
    internal sealed class MemorySound : ISampleProvider
    {
        private readonly float[] _samples;
        private readonly int _channels;
        private readonly int _rate;
        private readonly int _startFrame;
        private readonly long _loopStart, _loopEnd;   // in frames; _loopEnd 0: plays once
        private long _at;      // the next sample read, in the whole sound
        private long _read;    // samples read since the start, counting every time round

        public MemorySound(Audio.AudioData sound, int fromFrame, (long Start, long End)? loop = null)
        {
            _samples = sound.Interleaved(0);
            _channels = sound.ChannelCount;
            _rate = sound.SampleRate;
            _startFrame = fromFrame;
            _at = (long)fromFrame * _channels;
            if (loop is { } l && l.End > l.Start && l.Start >= 0)
            {
                _loopEnd = Math.Min(l.End, sound.Frames);
                _loopStart = Math.Min(l.Start, _loopEnd - 1);
            }
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sound.SampleRate, sound.ChannelCount);
        }

        public WaveFormat WaveFormat { get; }

        /// <summary>Whether part of it loops.</summary>
        public bool Loops => _loopEnd > 0;

        /// <summary>How far the reading has got, from the sound's start, counting every time round the loop:
        /// a buffer ahead of what is heard (see <see cref="Heard"/>).</summary>
        public double Seconds => (_startFrame + _read / (double)_channels) / _rate;

        /// <summary>Where the playing began, from the sound's start.</summary>
        public double StartSeconds => _startFrame / (double)_rate;

        /// <summary>
        /// Where in the sound a moment of the playing is: <paramref name="seconds"/> counted on from where it
        /// began as if nothing looped (as <see cref="Seconds"/> counts), brought back round the loop. Begun
        /// past the loop's end, the reading went to the loop's start at once.
        /// </summary>
        public double Place(double seconds)
        {
            if (!Loops) return seconds;
            double from = _loopStart / (double)_rate, to = _loopEnd / (double)_rate;
            double wrapAt = Math.Max(to, StartSeconds);
            return seconds < wrapAt ? seconds : from + (seconds - wrapAt) % (to - from);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int written = 0;
            while (written < count)
            {
                long limit = Loops ? _loopEnd * _channels : _samples.Length;
                if (_at >= limit)
                {
                    if (!Loops) break;
                    _at = _loopStart * _channels;
                }
                int n = (int)Math.Min(count - written, limit - _at);
                // One at a time, never Array.Copy: the buffer NAudio hands over on
                // its way to the sound card is a byte array wearing a float array's
                // type (its WaveBuffer), which Array.Copy sees through and refuses -
                // and the first read failing stopped every play before a sound.
                for (int i = 0; i < n; i++) buffer[offset + written + i] = _samples[_at + i];
                _at += n;
                written += n;
            }
            _read += written;
            return written;
        }
    }

    private static WaveStream OpenReader(string path)
        => Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase)
            ? new VorbisWaveReader(path)
            : new AudioFileReader(path);   // wav / mp3 / aiff / …

    public void Stop()
    {
        // Forgotten first, so its own end, told after, is one left behind.
        var output = _output;
        _output = null;
        try { output?.Stop(); } catch { /* device already gone */ }
        output?.Dispose();
        _reader?.Dispose();
        _reader = null;
        _memory = null;
        Length = null;
        Playing(false);
    }

    public void Dispose() => Stop();
}
