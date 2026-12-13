using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using BepInEx.Logging;
using GameCreator.Runtime.Common.Audio;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using UnityEngine;
using UnityEngine.Audio;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// The game's own recordings as the packs change them (2.0.0): a sound of a pack's that names one
    /// (<see cref="SoundChange.ChangesField"/>) is heard wherever the game plays that one - louder or softer, at another
    /// pitch, or a recording of the pack's in its place.
    /// <para/>
    /// The game has no one place that plays a sound: Game Creator's audio channels, hundreds of scene AudioSources, the
    /// card tables' and the radio's own scripts. What they share is Unity: every one of them either gives an AudioSource a
    /// clip or plays one over it, and both are one method each. So the changed recording is made once, and those two
    /// methods are given it in place of the game's; the sources that came with the scene, which no call gives a clip, get
    /// theirs when it is made. Nothing is hooked in a game whose packs change no sound.
    /// </summary>
    internal static class GameSoundChanges
    {
        private sealed class Change
        {
            public string Name, File, PackId;
            public float Volume = 1f, Pitch = 1f;
            public bool Started, Done;
        }

        /// <summary>By the recording's name.</summary>
        private static readonly Dictionary<string, Change> _wanted = new Dictionary<string, Change>();

        /// <summary>The game's recording, and what plays in its place.</summary>
        private static readonly Dictionary<AudioClip, AudioClip> _plays = new Dictionary<AudioClip, AudioClip>();

        /// <summary>The sources given a changed clip that will be here after this scene: prefabs are assets, and would go
        /// on with a clip that is no longer there.</summary>
        private static readonly List<KeyValuePair<AudioSource, AudioClip>> _given = new List<KeyValuePair<AudioSource, AudioClip>>();

        private static MonoBehaviour _host;
        private static ManualLogSource _log;
        private static bool _hooked;
        private static int _scene;

        /// <summary>The scene is going: the game's recordings are its own again.</summary>
        public static void Reset()
        {
            _scene++;
            var made = new List<AudioClip>(_plays.Values);
            _plays.Clear();
            _wanted.Clear();
            foreach (var g in _given)
                if (g.Key != null) g.Key.clip = g.Value;
            _given.Clear();
            foreach (var clip in made)
                if (clip != null) Object.Destroy(clip);
        }

        /// <summary>Every pack's changes, in the order the packs load.</summary>
        public static void ApplyAll(IEnumerable<PackManifest> packs, MonoBehaviour host, ManualLogSource log)
        {
            _host = host;
            _log = log;
            foreach (var pack in packs)
                foreach (var s in pack.Root["sfx"] as JArray ?? new JArray())
                {
                    string name = ((string)s[SoundChange.ChangesField] ?? "").Trim();
                    if (name.Length == 0) continue;
                    // Two packs changing one: what each sets of it is heard, and what both set is the later one's.
                    Change change;
                    if (!_wanted.TryGetValue(name, out change)) change = new Change { Name = name };
                    change.PackId = pack.PackId;
                    if (s["defaultVolume"] != null) change.Volume = (float)s["defaultVolume"];
                    if (s[SoundChange.PitchField] != null) change.Pitch = (float)s[SoundChange.PitchField];
                    string file = (string)s["audioPath"];
                    if (!string.IsNullOrEmpty(file))
                    {
                        if (pack.Has(file)) change.File = pack.ExtractToTemp(file);
                        else log.LogWarning("[SMSModForge.PackPlugin] The recording " + pack.PackId + " puts in place of the game's '" + name +
                                            "' is not in the pack: " + file + ". The game's is heard.");
                    }
                    if (change.File == null && change.Volume == 1f && change.Pitch == 1f) continue;
                    _wanted[name] = change;
                }
            if (_wanted.Count == 0) return;
            Hook();
            foreach (var clip in Resources.FindObjectsOfTypeAll<AudioClip>()) Begin(clip);
            foreach (var c in _wanted.Values)
                if (!c.Started)
                    log.LogInfo("[SMSModForge.PackPlugin] The game's sound '" + c.Name + "' that " + c.PackId + " changes is not loaded yet: it is changed when it first plays.");
        }

        /// <summary>One of the game's recordings, if a pack changes it. A pack's own file can have the same name, so only
        /// what came with the game counts: Unity numbers what it loads from the game's files above zero, and what is made
        /// while it runs below.</summary>
        private static void Begin(AudioClip clip)
        {
            Change change;
            if (clip == null || clip.GetInstanceID() <= 0 || !_wanted.TryGetValue(clip.name.Trim(), out change) || change.Started) return;
            change.Started = true;
            _host.StartCoroutine(MakeIt(clip, change, _scene));
        }

        /// <summary>Whether what plays in place of one of the game's is still being made: who reads its samples waits.</summary>
        internal static bool Making(AudioClip clip)
        {
            Change change;
            return clip != null && clip.GetInstanceID() > 0 && _wanted.TryGetValue(clip.name.Trim(), out change) && change.Started && !change.Done;
        }

        private static IEnumerator MakeIt(AudioClip game, Change change, int scene)
        {
            yield return Make(game, change, scene);
            change.Done = true;
        }

        private static IEnumerator Make(AudioClip game, Change change, int scene)
        {
            AudioClip from = game;
            if (change.File != null)
            {
                from = null;
                yield return SfxFactory.Load(change.File, change.Name, change.PackId, _log, c => from = c);
                if (from == null || scene != _scene) yield break;
            }
            else
            {
                if (game.loadState != AudioDataLoadState.Loaded) game.LoadAudioData();
                while (game != null && game.loadState == AudioDataLoadState.Loading) yield return null;
            }
            AudioClip plays = from;
            // Its level is in the samples, so it holds wherever the game plays it, at whatever volume.
            float pitch = change.File == null ? change.Pitch : 1f;
            if (change.Volume != 1f || pitch != 1f)
            {
                var samples = GameAudio.Samples(from);
                if (samples == null)
                {
                    _log.LogWarning("[SMSModForge.PackPlugin] The samples of '" + change.Name + "' could not be read, so " + change.PackId + "'s volume and pitch for it are left out.");
                    if (change.File == null) yield break;
                }
                else
                {
                    int channels = from.channels, rate = from.frequency;
                    var work = Task.Run(() => SoundChange.Make(samples, channels, change.Volume, pitch));
                    while (!work.IsCompleted) yield return null;
                    if (scene != _scene || work.IsFaulted) yield break;
                    plays = GameAudio.Clip(change.Name, work.Result, channels, rate);
                    if (change.File != null) Object.Destroy(from);
                }
            }
            if (scene != _scene || game == null || plays == null) yield break;
            plays.name = change.Name + " (pack:" + change.PackId + ")";
            _plays[game] = plays;
            Give(game, plays);
        }

        /// <summary>The sources that have the game's recording already: they came with it, and no call gives it to them.</summary>
        private static void Give(AudioClip game, AudioClip plays)
        {
            foreach (var source in Resources.FindObjectsOfTypeAll<AudioSource>())
            {
                if (source.clip != game) continue;
                bool playing = source.isPlaying;
                float at = source.time;
                if (!source.gameObject.scene.IsValid()) _given.Add(new KeyValuePair<AudioSource, AudioClip>(source, game));
                source.clip = plays;
                if (!playing) continue;
                if (at < plays.length) source.time = at;
                source.Play();
            }
        }

#if DEBUG
        /// <summary>What was last played over a source: nothing in Unity tells it afterwards (DebugBridge's "recording").</summary>
        internal static AudioClip LastOneShot;
#endif

        // ── Where a clip is given to Unity ────────────────────────────────

        private static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            var harmony = new Harmony("smsmodforge.packplugin.sounds");
            // AudioSource.clip is this one by another name, and small enough to be compiled into its callers.
            Patch(harmony, AccessTools.PropertySetter(typeof(AudioSource), "resource"), nameof(BeforeResource));
            Patch(harmony, AccessTools.Method(typeof(AudioSource), "PlayOneShotHelper"), nameof(BeforeClip));
            // Game Creator stops a sound by its clip, and looks for the one its source has.
            Patch(harmony, AccessTools.Method(typeof(TAudioChannel), "Stop", new[] { typeof(AudioClip), typeof(float) }), nameof(BeforeAudioClip));
            Patch(harmony, AccessTools.Method(typeof(TAudioChannel), "IsPlaying", new[] { typeof(AudioClip) }), nameof(BeforeAudioClip));
        }

        private static void Patch(Harmony harmony, System.Reflection.MethodInfo method, string with)
        {
            if (method == null) _log.LogWarning("[SMSModForge.PackPlugin] A way the game plays sounds is not there any more (" + with + "): a pack's changes to the game's sounds miss it.");
            else harmony.Patch(method, prefix: new HarmonyMethod(typeof(GameSoundChanges), with));
        }

        private static void BeforeResource(ref AudioResource value) { if (value is AudioClip clip) value = InPlaceOf(clip); }
        private static void BeforeClip(ref AudioClip clip)
        {
            clip = InPlaceOf(clip);
#if DEBUG
            LastOneShot = clip;
#endif
        }
        private static void BeforeAudioClip(ref AudioClip audioClip) => audioClip = InPlaceOf(audioClip);

        /// <summary>What plays where the game plays <paramref name="clip"/>: the changed one, or itself.</summary>
        internal static AudioClip InPlaceOf(AudioClip clip)
        {
            if (clip == null || _wanted.Count == 0) return clip;
            AudioClip plays;
            if (_plays.TryGetValue(clip, out plays)) return plays != null ? plays : clip;
            Begin(clip);
            return clip;
        }
    }
}
