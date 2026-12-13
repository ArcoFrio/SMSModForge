using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Switching the music, as the Music action, a place's navigator button and a world-map button do it:
    /// every other child of <c>12_AudioPlayer</c> off, the one named on - the game's own way (its
    /// <c>DisableChildren</c>, then the one it wants). Until 2026-12-08 each of the three did this itself.
    /// <para/>
    /// A track that says how the music before it fades out (a pack track's <c>fadeOut</c>) lets the tracks
    /// playing go down over that time before they go off, while it comes up over its own <c>fadeIn</c>
    /// (<see cref="MusicFade"/>). A track with no fades switches exactly as before.
    /// <para/>
    /// The Music action's other choices (2.0.0, <see cref="MusicDo"/>) act on whatever is playing, the game's or a pack's.
    /// </summary>
    internal static class MusicSwitch
    {
        public const string PlayerPath = "12_AudioPlayer";

        /// <summary>One of the player's tracks, not the player a pack's sounds come out of, which sits beside them.</summary>
        public static bool IsTrack(Transform child)
            => !child.name.StartsWith("SfxPlayer (pack:", System.StringComparison.Ordinal) && child.GetComponent<AudioSource>() != null;

        /// <summary>The Music action.</summary>
        public static void Do(JObject p, PackContext ctx)
        {
            string what = (string)p[MusicDo.DoParam] ?? MusicDo.Switch;
            float seconds = Number(p, MusicDo.SecondsParam, "0", ctx) ?? 0f;
            switch (what)
            {
                case MusicDo.Switch:
                    To(ActionRuntime.Deref((string)p[MusicDo.TrackParam] ?? "", ctx).Trim(), Number(p, MusicDo.FadeParam, "", ctx));
                    return;
                case MusicDo.Back:
                    bool.TryParse((string)p[MusicDo.ResumeParam] ?? "true", out var resume);
                    string before = MusicNow.TakeBefore(out var spot);
                    if (before == null) ctx.Log?.LogInfo("[SMSModForge.PackPlugin] Music: no track played before this one.");
                    else To(before, Number(p, MusicDo.FadeParam, "", ctx), resume ? spot : null, back: true);
                    return;
            }

            foreach (var track in Playing())
                switch (what)
                {
                    case MusicDo.Loudness:
                        track.Loudness(MusicDo.LoudnessAt(Number(p, MusicDo.LoudnessParam, MusicDo.LoudnessDefault, ctx) ?? 100f), seconds);
                        break;
                    case MusicDo.Speed:
                        track.Speed(MusicDo.SpeedAt(Number(p, MusicDo.SpeedParam, MusicDo.SpeedDefault, ctx) ?? 100f), seconds);
                        break;
                    case MusicDo.Muffle:
                        track.Muffle(MusicDo.MuffleAt(Number(p, MusicDo.MuffleParam, MusicDo.MuffleDefault, ctx) ?? 0f), seconds);
                        break;
                    case MusicDo.Pause: track.Pause(seconds); break;
                    case MusicDo.Continue: track.Continue(seconds); break;
                    case MusicDo.Restart: track.Restart(); break;
                    case MusicDo.Stop: track.Leave(seconds); break;
                    default:
                        ctx.Log?.LogWarning("[SMSModForge.PackPlugin] Music: '" + what + "' is nothing it does.");
                        return;
                }
        }

        /// <summary>A field's number, or null when it is empty or none.</summary>
        private static float? Number(JObject p, string key, string otherwise, PackContext ctx)
        {
            string text = ActionRuntime.Deref((string)p[key] ?? otherwise, ctx);
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : (float?)null;
        }

        /// <summary>The tracks that are on and not on their way out, each with what looks after it. Not the PC's: it plays
        /// over the room's, and the room's is the music.</summary>
        private static List<MusicFade> Playing()
        {
            var tracks = new List<MusicFade>();
            var player = GameObject.Find(PlayerPath);
            if (player == null) return tracks;
            foreach (Transform child in player.transform)
            {
                if (!child.gameObject.activeInHierarchy || !IsTrack(child) || PcMusic.IsIts(child.gameObject)) continue;
                var fade = MusicFade.On(child.gameObject);
                if (!fade.IsLeaving) tracks.Add(fade);
            }
            return tracks;
        }

        /// <summary>Switch to <paramref name="name"/>; a name that is empty or no track's leaves the music off,
        /// as a line's Switch music always did. <paramref name="over"/>: seconds for both, in place of the tracks' own
        /// fades. <paramref name="from"/>: where it goes on from, instead of its start. <paramref name="back"/>: it is the
        /// track before, just taken (<see cref="MusicNow.TakeBefore"/>).</summary>
        public static void To(string name, float? over = null, MusicNow.Spot from = null, bool back = false)
        {
            var player = GameObject.Find(PlayerPath);
            if (player == null) return;
            // Where the one playing is, before it goes. Not going back: it has been noted, and seen again here it would be
            // the one before the track gone back to, and the next time back would only return to it.
            if (!back) MusicNow.Follow();
            var target = string.IsNullOrEmpty(name) ? null : player.transform.Find(name);
            var fade = target != null ? target.GetComponent<MusicFade>() : null;
            if (fade == null && target != null && (over > 0f || from != null)) fade = MusicFade.On(target.gameObject);
            float leave = over ?? (fade != null ? fade.FadeOut : 0f);

            foreach (Transform child in player.transform)
            {
                if (child == target) continue;
                var go = child.gameObject;
                var source = go.GetComponent<AudioSource>();
                if (leave > 0f && go.activeSelf && source != null && source.isPlaying) MusicFade.On(go).Leave(leave);
                else go.SetActive(false);
            }
            if (target == null) return;

            // Coming back to a track still going down: it comes up again from where it is.
            if (fade != null && fade.IsLeaving) fade.Return(over);
            else
            {
                if (fade != null) fade.ComesOver(over);
                // Off and on, as before: a track switched to while it plays starts again.
                target.gameObject.SetActive(false);
                target.gameObject.SetActive(true);
                if (from != null) fade.GoOnFrom(from);
            }
            MusicNow.Follow();   // two switches in one frame are two
        }
    }

    /// <summary>
    /// Which track plays, and which played before it (2.0.0), whoever switched - the game does it itself as the player goes
    /// from room to room. A track a pack's action replaced is gone by the time an action asks for it back, so it is watched:
    /// its name, and where in which song it was.
    /// </summary>
    internal static class MusicNow
    {
        /// <summary>Where a track was left: the song, and how far into it.</summary>
        public sealed class Spot
        {
            public AudioClip Clip;
            public int Sample;
        }

        /// <summary>More than anyone steps back through; the room before the last twenty is no "before".</summary>
        private const int Kept = 20;

        private static Transform _player, _track;
        private static AudioSource _source;
        private static string _now;
        private static bool _silent;
        private static float _lookAgain;
        private static readonly List<string> _before = new List<string>();
        private static readonly Dictionary<string, Spot> _left = new Dictionary<string, Spot>();

        public static void Forget()
        {
            _player = _track = null;
            _source = null;
            _now = null;
            _silent = false;
            _lookAgain = 0f;
            _before.Clear();
            _left.Clear();
        }

        /// <summary>Each frame: the track playing is still the one that was, or another is.</summary>
        public static void Follow()
        {
            if (_player == null)
            {
                if (Time.unscaledTime < _lookAgain) return;
                _lookAgain = Time.unscaledTime + 1f;
                _player = GameObject.Find(MusicSwitch.PlayerPath)?.transform;
                if (_player == null) return;
            }
            if (IsOn(_track)) { Note(); return; }
            foreach (Transform child in _player)
            {
                if (!IsOn(child) || !MusicSwitch.IsTrack(child) || PcMusic.IsIts(child.gameObject)) continue;
                if (_now != null && child.name != _now)
                {
                    _before.Add(_now);
                    if (_before.Count > Kept) _before.RemoveAt(0);
                }
                _track = child;
                _source = child.GetComponent<AudioSource>();
                _now = child.name;
                _silent = false;
                return;   // where it is is noted from the next frame: the game may not have picked its song yet
            }
            _track = null;
            _silent = _now != null;
        }

        private static bool IsOn(Transform track)
        {
            if (track == null || !track.gameObject.activeInHierarchy) return false;
            var fade = track.GetComponent<MusicFade>();
            return fade == null || !fade.IsLeaving;
        }

        private static void Note()
        {
            if (_source == null || _source.clip == null) return;
            if (!_left.TryGetValue(_now, out var spot)) _left[_now] = spot = new Spot();
            spot.Clip = _source.clip;
            spot.Sample = _source.timeSamples;
        }

        /// <summary>The track before the one playing - or the one that was stopped, when none plays - and where it was left.
        /// It is taken: asked again, the one before that.</summary>
        public static string TakeBefore(out Spot spot)
        {
            Follow();
            string name = null;
            if (_silent) name = _now;
            else if (_before.Count > 0)
            {
                name = _before[_before.Count - 1];
                _before.RemoveAt(_before.Count - 1);
            }
            spot = null;
            if (name == null) return null;
            if (_left.TryGetValue(name, out var left)) spot = new Spot { Clip = left.Clip, Sample = left.Sample };
            // The one left now is not "before" the one gone back to.
            _now = name;
            _track = null;
            return name;
        }
    }

    /// <summary>
    /// What looks after one track while it is on: its fades (2026-12-08) - up over <see cref="FadeIn"/> each time it comes on,
    /// and, asked by <see cref="MusicSwitch"/>, down before it goes off - and what the Music action does to it (2.0.0): its
    /// loudness, its speed, how muffled it is, paused. All of it is one thing's because they share the source's volume. Its
    /// source is as its pack or the game set it again whenever it goes off, so nothing outlasts the track.
    /// </summary>
    public sealed class MusicFade : MonoBehaviour
    {
        /// <summary>Seconds it comes up over each time it comes on.</summary>
        public float FadeIn;
        /// <summary>Seconds the music before it goes down over, when switched to by the pack.</summary>
        public float FadeOut;

        /// <summary>A value on its way from one to another, eased at both ends.</summary>
        private struct Ramp
        {
            public float Now;
            private float _from, _to, _t, _length;
            public bool Moving;

            public void Set(float to) { Now = to; Moving = false; }

            public void Go(float to, float seconds)
            {
                if (seconds <= 0f) { Set(to); return; }
                _from = Now;
                _to = to;
                _t = 0f;
                _length = seconds;
                Moving = true;
            }

            public void Step(float by)
            {
                if (!Moving) return;
                _t += by;
                Now = Mathf.Lerp(_from, _to, MusicPlay.FadeAt(_t, _length));
                if (_t >= _length) Set(_to);
            }
        }

        private enum Then { Nothing, Off, Pause }

        private AudioSource _source;
        private AudioLowPassFilter _low;
        private SoundGain _over;
        private float _base = -1f, _pitch = 1f, _overBase = 1f;
        private bool _baseSet, _sped, _paused;
        private Ramp _gain = new Ramp { Now = 1f }, _loud = new Ramp { Now = 1f }, _speed = new Ramp { Now = 1f }, _muffle = new Ramp();
        private Then _then;
        private float? _comesOver;
        private MusicNow.Spot _goesOn;
        private float _goesOnUntil;

        /// <summary>The one on a track, put there if it has none.</summary>
        public static MusicFade On(GameObject track)
        {
            var fade = track.GetComponent<MusicFade>();
            return fade != null ? fade : track.AddComponent<MusicFade>();   // one of the game's: no fades of its own
        }

        /// <summary>The volume it comes up to and is put back to: the pack's, set when it is made.</summary>
        public void SetBase(float volume)
        {
            _base = volume;
            _baseSet = true;
        }

        public bool IsLeaving => _then == Then.Off && isActiveAndEnabled;

        private AudioSource Source => _source != null ? _source : (_source = GetComponent<AudioSource>());

        private void OnEnable()
        {
            var s = Source;
            if (s == null) return;
            if (!_baseSet) _base = s.volume;
            float over = _comesOver ?? FadeIn;
            _comesOver = null;
            if (over <= 0f) return;
            _gain.Set(0f);
            _gain.Go(1f, over);
            Volume(s);
        }

        /// <summary>The next time it comes on, over this many seconds in place of its own.</summary>
        internal void ComesOver(float? seconds) => _comesOver = seconds;

        /// <summary>Go down over <paramref name="seconds"/>, then off.</summary>
        public void Leave(float seconds)
        {
            if (Source == null || seconds <= 0f || !isActiveAndEnabled || _paused) { gameObject.SetActive(false); return; }
            _gain.Go(0f, seconds);
            _then = Then.Off;
        }

        /// <summary>Switched to again while going down: up again from where it is.</summary>
        internal void Return(float? over)
        {
            _then = Then.Nothing;
            float seconds = over ?? FadeIn;
            _gain.Go(1f, seconds > 0f ? seconds : 0.01f);
        }

        internal void Loudness(float times, float seconds) { _loud.Go(times, seconds); Apply(); }

        internal void Speed(float times, float seconds)
        {
            if (!_sped && Source != null) { _pitch = Source.pitch; _sped = true; }
            _speed.Go(times, seconds);
            Apply();
        }

        internal void Muffle(float much, float seconds) { _muffle.Go(much, seconds); Apply(); }

        internal void Pause(float seconds)
        {
            if (Source == null || _paused) return;
            _then = Then.Pause;
            _gain.Go(0f, seconds);
            if (!_gain.Moving) Arrived();
        }

        internal void Continue(float seconds)
        {
            if (Source == null || (!_paused && _then != Then.Pause)) return;
            _then = Then.Nothing;
            if (_paused) Source.UnPause();
            _paused = false;
            _gain.Go(1f, seconds);
            Apply();
        }

        internal void Restart()
        {
            var s = Source;
            if (s == null) return;
            _paused = false;
            _then = Then.Nothing;
            _gain.Set(1f);
            Apply();
            s.Stop();
            s.Play();
        }

        /// <summary>From where it was left. The game's own Music picks a song as it comes on, a moment later than this, so
        /// the song is held to for as long as that takes.</summary>
        internal void GoOnFrom(MusicNow.Spot spot)
        {
            if (spot?.Clip == null || Source == null) return;
            _goesOn = spot;
            _goesOnUntil = Time.unscaledTime + 1f;
            PutBack();
        }

        private void PutBack()
        {
            var s = Source;
            if (s.clip != _goesOn.Clip) { s.clip = _goesOn.Clip; s.Play(); }
            else if (!s.isPlaying && !_paused) s.Play();
            s.timeSamples = Mathf.Clamp(_goesOn.Sample, 0, Mathf.Max(0, _goesOn.Clip.samples - 1));
        }

        private void LateUpdate()
        {
            if (_goesOn == null) return;
            // Another song, or the same from its start again.
            if (_goesOn.Clip == null || Source == null) { _goesOn = null; return; }
            if (Source.clip != _goesOn.Clip || Source.timeSamples < _goesOn.Sample && Source.timeSamples < Source.clip.frequency) PutBack();
            if (Time.unscaledTime > _goesOnUntil) _goesOn = null;
        }

        private void Update()
        {
            if (!_gain.Moving && !_loud.Moving && !_speed.Moving && !_muffle.Moving) return;
            if (Source == null) return;
            float by = Time.unscaledDeltaTime;
            bool arriving = _gain.Moving;
            _gain.Step(by);
            _loud.Step(by);
            _speed.Step(by);
            _muffle.Step(by);
            Apply();
            if (arriving && !_gain.Moving) Arrived();
        }

        /// <summary>The fade is over: what it was for.</summary>
        private void Arrived()
        {
            var then = _then;
            _then = Then.Nothing;
            if (then == Then.Off) gameObject.SetActive(false);
            else if (then == Then.Pause) { Source.Pause(); _paused = true; _gain.Set(0f); }
        }

        private void Apply()
        {
            var s = Source;
            if (s == null) return;
            Volume(s);
            if (_sped) s.pitch = _pitch * _speed.Now;
            if (_low == null && _muffle.Now <= 0f) return;
            if (_low == null) _low = gameObject.AddComponent<AudioLowPassFilter>();
            _low.cutoffFrequency = MusicDo.CutoffAt(_muffle.Now);
            _low.enabled = _muffle.Now > 0f;
        }

        /// <summary>Past what a source goes to, the rest is done on the samples as they play, as a pack's loud track
        /// (<see cref="SoundGain"/>).</summary>
        private void Volume(AudioSource s)
        {
            float wanted = _base * _loud.Now;
            s.volume = Mathf.Min(1f, wanted) * _gain.Now;
            if (_over == null && wanted <= 1f) return;
            if (_over == null)
            {
                _over = GetComponent<SoundGain>();
                if (_over == null) _over = gameObject.AddComponent<SoundGain>();
                _overBase = _over.Gain;
            }
            _over.Gain = _overBase * Mathf.Max(1f, wanted);
        }

        private void OnDisable()
        {
            _gain.Set(1f);
            _loud.Set(1f);
            _speed.Set(1f);
            _muffle.Set(0f);
            _then = Then.Nothing;
            _paused = false;
            _goesOn = null;
            if (Source != null && _base >= 0f) Apply();
            _sped = false;
        }
    }

    /// <summary>
    /// One of the game's tracks a pack plays in place of keeps the pack's sound (2026-12-08). The game's own
    /// <c>Music</c> picks one of six songs each time it comes on - a Game Creator trigger on it sets its clip and
    /// plays it - which put the game's song back over the pack's (measured in game). Each frame, after the game's
    /// scripts have run and before the sound is mixed, the pack's clip is put back and played from its start, so the
    /// game's song is never heard.
    /// </summary>
    public sealed class MusicHold : MonoBehaviour
    {
        /// <summary>The clip the track plays: the pack track's.</summary>
        public AudioClip Clip;

        private AudioSource _source;

        private void LateUpdate()
        {
            if (Clip == null) return;
            if (_source == null) _source = GetComponent<AudioSource>();
            if (_source == null || _source.clip == Clip) return;
            bool playing = _source.isPlaying;
            _source.clip = Clip;
            if (playing) _source.Play();
        }
    }

    /// <summary>
    /// A track that plays an intro once and then loops a part of itself without a gap (2026-12-08): a clip
    /// that streams the recording's samples, going back to the loop's start at its end, to the sample.
    /// </summary>
    internal static class MusicLoop
    {
        /// <summary>The made clip's length in frames: over three hours at 48 kHz, so Unity does not reach its
        /// end and go back to the intro while anyone is listening (and kept well inside what its sizes hold).</summary>
        private const int Frames = int.MaxValue / 4;

        /// <summary>
        /// A clip that plays <paramref name="data"/> (a recording's samples, interleaved) from its start and then
        /// loops frames <paramref name="start"/> to <paramref name="end"/>. Each source gets a clip of its own:
        /// a streamed clip keeps where it is, so two sources on one would each skip the other's samples. The
        /// samples themselves are shared.
        /// </summary>
        public static AudioClip Make(float[] data, string name, int channels, int frequency, long start, long end)
        {
            var reader = new Reader(data, channels, start, end);
            return AudioClip.Create(name, Frames, channels, frequency, true, reader.Read, reader.SetPosition);
        }

        private sealed class Reader
        {
            private readonly float[] _data;
            private readonly int _channels;
            private readonly long _start, _end;
            private long _at;

            public Reader(float[] data, int channels, long start, long end)
            {
                _data = data;
                _channels = channels;
                long frames = data.Length / channels;
                _end = System.Math.Min(end, frames);
                _start = System.Math.Max(0, System.Math.Min(start, _end - 1));
            }

            public void Read(float[] buffer)
            {
                int i = 0;
                while (i < buffer.Length)
                {
                    if (_at >= _end) _at = _start;
                    long from = _at * _channels;
                    for (int c = 0; c < _channels && i < buffer.Length; c++) buffer[i++] = _data[from + c];
                    _at++;
                }
            }

            /// <summary>Unity's position, in frames: 0 when the track starts again, which plays the intro.</summary>
            public void SetPosition(int frame)
            {
                if (frame < _end) _at = frame;
                else _at = _start + (frame - _start) % (_end - _start);
            }
        }
    }
}
