using System.Collections;
using System.Collections.Generic;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// The game's own tracks as the packs change them (2.0.0): a track of a pack's that names one
    /// (<see cref="MusicPlay.ChangesField"/>) sets how loud that one is, how fast, whether and where it loops, and its
    /// fades, wherever the game plays it. The recording stays the game's; a pack's own in its place is
    /// <see cref="MusicPlay.ReplacesField"/>, and where a track has both, what plays in its place is heard as its own
    /// pack set it (<see cref="MusicFactory"/>).
    /// <para/>
    /// What is set is the track's own AudioSource under <c>12_AudioPlayer</c>, so two tracks of one recording (the shower
    /// and its quiet one) are told apart. The sources are made again with the scene: nothing needs putting back.
    /// </summary>
    internal static class GameMusicChanges
    {
        private sealed class Change
        {
            public string Track, PackId;
            public float Volume = 1f, Speed = 1f, FadeIn, FadeOut;
            public bool Loop = true;
            public double? LoopFrom, LoopTo;
        }

        /// <summary>Every pack's changes, in the order the packs load. After the packs' own tracks are made, which are copies
        /// of the game's Beach, and after the changes to the game's recordings have begun (<see cref="GameSoundChanges"/>).</summary>
        public static void ApplyAll(IEnumerable<PackManifest> packs, MonoBehaviour host, ManualLogSource log)
        {
            var wanted = new Dictionary<string, Change>();
            foreach (var pack in packs)
                foreach (var t in pack.Root["music"] as JArray ?? new JArray())
                {
                    string track = ((string)t[MusicPlay.ChangesField] ?? "").Trim();
                    if (track.Length == 0) continue;
                    // Two packs changing one: what each sets of it is heard, and what both set is the later one's.
                    Change change;
                    if (!wanted.TryGetValue(track, out change)) wanted[track] = change = new Change { Track = track };
                    change.PackId = pack.PackId;
                    if (t["volume"] != null) change.Volume = Mathf.Max(0f, (float)t["volume"]);
                    if (t[MusicPlay.SpeedField] != null) change.Speed = (float)MusicPlay.TrackSpeed((double)t[MusicPlay.SpeedField]);
                    if (t["loop"] != null) change.Loop = (bool)t["loop"];
                    if (t[MusicPlay.FadeInField] != null) change.FadeIn = (float)MusicPlay.FadeSeconds((double)t[MusicPlay.FadeInField]);
                    if (t[MusicPlay.FadeOutField] != null) change.FadeOut = (float)MusicPlay.FadeSeconds((double)t[MusicPlay.FadeOutField]);
                    // The two marks are one part: one pack's start is not another's end.
                    if (t[MusicPlay.LoopFromField] == null && t[MusicPlay.LoopToField] == null) continue;
                    change.LoopFrom = (double?)t[MusicPlay.LoopFromField];
                    change.LoopTo = (double?)t[MusicPlay.LoopToField];
                }
            if (wanted.Count == 0) return;

            var player = GameObject.Find(MusicSwitch.PlayerPath);
            if (player == null) { log.LogWarning("[SMSModForge.PackPlugin] The game's tracks are not changed: " + MusicSwitch.PlayerPath + " is missing."); return; }
            foreach (var change in wanted.Values)
            {
                var track = player.transform.Find(change.Track);
                var source = track != null ? track.GetComponent<AudioSource>() : null;
                if (source == null) log.LogWarning("[SMSModForge.PackPlugin] " + change.PackId + " changes the track '" + change.Track + "', which the game does not have.");
                // A pack's own track already plays in its place: that one's settings are heard (MusicFactory.Replace).
                else if (source.GetComponent<MusicHold>() == null) Apply(source, change, host, log);
            }
        }

        private static void Apply(AudioSource source, Change change, MonoBehaviour host, ManualLogSource log)
        {
            // Past what a source goes to, the rest is done on the samples as they play, as a pack's own track (MusicFactory).
            float volume = source.volume * change.Volume;
            source.volume = Mathf.Min(1f, volume);
            if (volume > 1f) source.gameObject.AddComponent<SoundGain>().Gain = volume;
            source.pitch *= change.Speed;
            if (!change.Loop) source.loop = false;
            if (change.FadeIn > 0f || change.FadeOut > 0f)
            {
                var fade = source.gameObject.AddComponent<MusicFade>();
                fade.FadeIn = change.FadeIn;
                fade.FadeOut = change.FadeOut;
                fade.SetBase(source.volume);
            }
            if (source.loop && (change.LoopFrom != null || change.LoopTo != null)) host.StartCoroutine(LoopPart(source, change, log));
            log.LogInfo("[SMSModForge.PackPlugin] The game's track '" + change.Track + "' is changed by " + change.PackId + ".");
        }

        /// <summary>An intro that plays once, then the part between the marks: a clip over the recording's own samples. The
        /// marks are on the recording, and the source's speed is not in its samples, so they are what they say.</summary>
        private static IEnumerator LoopPart(AudioSource source, Change change, ManualLogSource log)
        {
            // Whichever recording it has once the packs' changes to the recordings are in.
            while (source != null && GameSoundChanges.Making(source.clip)) yield return null;
            var clip = source != null ? source.clip : null;
            if (clip == null) yield break;
            if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
            while (clip != null && clip.loadState == AudioDataLoadState.Loading) yield return null;
            // Gone with its scene, or a pack's own plays in its place by now.
            if (source == null || clip == null || source.clip != clip || source.GetComponent<MusicHold>() != null) yield break;

            long start, end;
            if (!MusicPlay.LoopFrames(change.LoopFrom, change.LoopTo, 1, clip.frequency, clip.samples, out start, out end)) yield break;
            var samples = GameAudio.Samples(clip);
            if (samples == null)
            {
                log.LogWarning("[SMSModForge.PackPlugin] The samples of '" + change.Track + "' could not be read, so it loops whole.");
                yield break;
            }
            bool playing = source.isActiveAndEnabled && source.isPlaying;
            source.clip = MusicLoop.Make(samples, clip.name + " (pack:" + change.PackId + ")", clip.channels, clip.frequency, start, end);
            if (playing) source.Play();
        }
    }
}
