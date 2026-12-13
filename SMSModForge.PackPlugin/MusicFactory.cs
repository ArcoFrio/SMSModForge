using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Builds pack-authored music tracks under <c>12_AudioPlayer</c>.
    /// Mirrors a host music-player pattern: clone
    /// the vanilla <c>Beach</c> child, rename it to the pack's key, and
    /// load an <see cref="AudioClip"/> from disk into its
    /// <see cref="AudioSource"/>. The track stays inactive until a
    /// <c>SwitchMusic</c> dialogue action turns it on — the existing
    /// action does <c>audioPlayer.Find(name)</c>, which finds pack
    /// tracks the same way it finds vanilla / the host mod tracks.
    /// <para/>
    /// Audio loading is async: <see cref="UnityWebRequestMultimedia"/>
    /// returns the clip on a coroutine. The clip is assigned to the
    /// source when the request completes; if the player triggers a
    /// <c>SwitchMusic</c> before the load finishes (unlikely at normal
    /// play tempo), the track plays silent until the assignment lands
    /// and then becomes audible — no crash, no spurious GameObject.
    /// </summary>
    public static class MusicFactory
    {
        public static void BuildAll(PackManifest pack, MonoBehaviour pluginHost,
                                    ManualLogSource logger)
        {
            var tracks = pack.Root["music"] as JArray;
            if (tracks == null || tracks.Count == 0) return;

            var audioPlayer = GameObject.Find("12_AudioPlayer")?.transform;
            var template = audioPlayer?.Find("Beach")?.gameObject;
            if (audioPlayer == null || template == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Music: " +
                    "12_AudioPlayer/Beach template missing — skipping music build for pack " +
                    pack.PackId);
                return;
            }

            int built = 0;
            foreach (var t in tracks)
            {
                try
                {
                    if (BuildOne((JObject)t, pack, pluginHost, audioPlayer, template, logger))
                        built++;
                }
                catch (System.Exception ex)
                {
                    logger.LogError("[SMSModForge.PackPlugin] Music build failed for " +
                        (string)((JObject)t)["key"] + " in " + pack.PackId + ": " + ex.Message);
                }
            }
            if (built > 0)
                logger.LogInfo("[SMSModForge.PackPlugin] Pack '" + pack.PackId +
                               "' queued " + built + " music track(s) for load.");
        }

        private static bool BuildOne(JObject t, PackManifest pack, MonoBehaviour pluginHost,
            Transform audioPlayer, GameObject template, ManualLogSource logger)
        {
            // One that changes the game's is no track of its own (GameMusicChanges).
            if (!string.IsNullOrEmpty((string)t[MusicPlay.ChangesField])) return false;
            string key = (string)t["key"];
            if (string.IsNullOrEmpty(key))
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Music in " + pack.PackId +
                                  " has no key — skipping.");
                return false;
            }

            string audioRel = (string)t["audioPath"];
            if (string.IsNullOrEmpty(audioRel) || !pack.Has(audioRel))
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Music '" + key + "' in " +
                                  pack.PackId + " missing audioPath '" + audioRel + "' in archive — skipping.");
                return false;
            }

            // UnityWebRequestMultimedia.GetAudioClip needs a file URI; the
            // archive helper extracts the entry to a deterministic temp
            // path on first use and caches the result for reuse, so a
            // pack that lists the same clip twice doesn't pay the IO cost
            // twice.
            string path = pack.ExtractToTemp(audioRel);
            if (string.IsNullOrEmpty(path))
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Music '" + key + "' in " +
                                  pack.PackId + " — failed to extract '" + audioRel + "' to temp.");
                return false;
            }

            // Refuse a name collision with an already-present GO under
            // 12_AudioPlayer — the SwitchMusic action would become
            // ambiguous and we'd risk stomping a vanilla / the host mod
            // track.
            if (audioPlayer.Find(key) != null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Music '" + key + "' in " +
                                  pack.PackId + " collides with an existing audio child — skipping.");
                return false;
            }

            // Clone the template; rename to the pack's key so
            // SwitchMusic can find it by name.
            var go = Object.Instantiate(template, audioPlayer);
            go.name = key;
            // A pack may have put its own sound on the template (Beach replaced): what it added is not
            // this track's.
            foreach (var added in go.GetComponents<MusicFade>()) Object.DestroyImmediate(added);
            foreach (var added in go.GetComponents<SoundGain>()) Object.DestroyImmediate(added);
            foreach (var added in go.GetComponents<MusicHold>()) Object.DestroyImmediate(added);

            var source = go.GetComponent<AudioSource>();
            if (source == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Music '" + key + "' in " +
                                  pack.PackId + " — cloned template has no AudioSource.");
            }
            else
            {
                // The clone inherits the template's clip, and if the template
                // was active it has already begun playing it. Silence it before
                // anything is audible; the pack's own clip lands on the
                // coroutine below.
                source.Stop();
                source.clip = null;

                // Apply overrides BEFORE the clip lands — Unity is fine
                // with loop / volume changes on a clipless source.
                if (t["loop"] != null) source.loop = (bool)t["loop"];
                if (t["volume"] != null)
                {
                    // Up to five times the game's own level for a track
                    // (1.7.0): past what an AudioSource goes to, the rest is
                    // done on the samples as they play.
                    float volume = Mathf.Max(0f, (float)t["volume"]);
                    source.volume = Mathf.Min(1f, volume);
                    if (volume > 1f) go.AddComponent<SoundGain>().Gain = volume;
                }

                // playOnAwake stays ON, matching every other track under
                // 12_AudioPlayer. A track there sounds BECAUSE it is enabled:
                // SwitchMusic only deactivates the siblings and activates the
                // one it wants, and never calls Play(). Turning playOnAwake off
                // therefore made pack music silent by every route — switched to
                // by a dialogue action, or enabled by hand.
                source.playOnAwake = true;
            }

            // Fades (2026-12-08): up each time it comes on; the music before it down, when the pack
            // switches to it (MusicSwitch).
            var how = How.Of(t);
            if (source != null && (how.FadeIn > 0f || how.FadeOut > 0f))
            {
                var fade = go.AddComponent<MusicFade>();
                fade.FadeIn = how.FadeIn;
                fade.FadeOut = how.FadeOut;
                fade.SetBase(source.volume);
            }

            go.SetActive(false);

            // One of the game's tracks that plays this one's sound instead, once it has loaded.
            GameObject replaced = null;
            if (!string.IsNullOrEmpty(how.Replaces))
            {
                var found = audioPlayer.Find(how.Replaces);
                if (found == null || found.gameObject == go)
                    logger.LogWarning("[SMSModForge.PackPlugin] Music '" + key + "' in " + pack.PackId +
                                      " plays in place of '" + how.Replaces + "', which the game does not have.");
                else replaced = found.gameObject;
            }

            pluginHost.StartCoroutine(LoadAudioCoroutine(path, source, key, pack.PackId, how, replaced, logger));
            return true;
        }

        /// <summary>How a track plays (2026-12-08), read from its entry: <see cref="MusicPlay"/>.</summary>
        private sealed class How
        {
            public string Replaces;
            public double? LoopFrom, LoopTo;
            public double Speed = 1;
            public float FadeIn, FadeOut;

            public static How Of(JObject t)
            {
                var how = new How
                {
                    Replaces = (string)t[MusicPlay.ReplacesField],
                    LoopFrom = (double?)t[MusicPlay.LoopFromField],
                    LoopTo = (double?)t[MusicPlay.LoopToField],
                    FadeIn = (float)MusicPlay.FadeSeconds((double?)t[MusicPlay.FadeInField] ?? 0),
                    FadeOut = (float)MusicPlay.FadeSeconds((double?)t[MusicPlay.FadeOutField] ?? 0),
                };
                // The file the game plays is made at the edit's speed; the loop's times are on the strip.
                var speed = (double?)(t["edit"] as JObject)?["speed"];
                if (speed != null) how.Speed = speed.Value;
                return how;
            }
        }

        /// <summary>
        /// Stream the audio file into an <see cref="AudioClip"/> and
        /// assign it to <paramref name="source"/>. Format is inferred
        /// from the file extension — OGG is the default since that's
        /// what the host mod's bundled tracks are.
        /// </summary>
        private static IEnumerator LoadAudioCoroutine(string path, AudioSource source,
            string key, string packId, How how, GameObject replaced, ManualLogSource logger)
        {
            AudioType type = AudioType.OGGVORBIS;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".wav") type = AudioType.WAV;
            else if (ext == ".mp3") type = AudioType.MPEG;

            // file:// URI form keeps UnityWebRequest happy on Windows
            // paths; the underlying loader does the right thing on
            // every Unity-supported platform.
            string uri = new System.Uri(path).AbsoluteUri;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(uri, type))
            {
                yield return req.SendWebRequest();
                // Starmaker Story 1.8E ships Unity 2020+ where the
                // Result enum is the canonical success check; the
                // legacy isNetworkError / isHttpError properties are
                // deprecated and produce build warnings.
                if (req.result != UnityWebRequest.Result.Success)
                {
                    logger.LogError("[SMSModForge.PackPlugin] Music load failed for '" + key +
                                    "' in " + packId + ": " + req.error);
                    yield break;
                }
                var clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null)
                {
                    logger.LogWarning("[SMSModForge.PackPlugin] Music load returned null clip for '" +
                                      key + "' in " + packId + ".");
                    yield break;
                }
                clip.name = key;
                if (source == null) yield break;

                // An intro, then a part that loops (2026-12-08): a clip of its own for each source that
                // plays it, over the recording's samples.
                float[] samples = null;
                long start = 0, end = 0;
                bool part = source.loop && MusicPlay.LoopFrames(how.LoopFrom, how.LoopTo, how.Speed,
                                                                clip.frequency, clip.samples, out start, out end);
                if (part)
                {
                    samples = GameAudio.Samples(clip);
                    if (samples == null)
                    {
                        part = false;
                        logger.LogWarning("[SMSModForge.PackPlugin] Music '" + key + "' in " + packId +
                                          ": its samples could not be read, so it loops whole.");
                    }
                }
                System.Func<AudioClip> clipFor = () => part
                    ? MusicLoop.Make(samples, key, clip.channels, clip.frequency, start, end)
                    : clip;

                Give(source, clipFor());
                if (replaced != null) Replace(replaced, source, clipFor(), key, packId, logger);
                // The loops read the samples copied out of it: the loaded clip would only be a second copy of
                // minutes of music.
                if (part) Object.Destroy(clip);
                logger.LogInfo("[SMSModForge.PackPlugin] Music '" + key + "' loaded for pack " + packId +
                               (part ? " (loops " + start + " to " + end + " of " + clip.samples + " frames)" : "") + ".");
            }
        }

        /// <summary>
        /// Put a loaded clip on a track's source.
        /// <para/>
        /// If the track was switched to while the clip was still loading, playOnAwake has already come and gone
        /// against an empty source. Assigning a clip does NOT start playback, so without the Play the track stays
        /// silent for as long as it remains enabled — the load simply never becomes audible.
        /// </summary>
        private static void Give(AudioSource source, AudioClip clip)
        {
            source.clip = clip;
            if (source.isActiveAndEnabled && !source.isPlaying) source.Play();
        }

        /// <summary>
        /// One of the game's tracks plays the pack track's sound instead (2026-12-08): its clip, volume, loop,
        /// gain and fades become the pack track's, so wherever the game switches to it - its own places, its own
        /// scenes - the pack's music is what is heard, the way the pack set it. The game's track is made again
        /// with the scene, so nothing needs putting back.
        /// </summary>
        private static void Replace(GameObject track, AudioSource from, AudioClip clip, string key, string packId,
                                    ManualLogSource logger)
        {
            var to = track.GetComponent<AudioSource>();
            if (to == null)
            {
                logger.LogWarning("[SMSModForge.PackPlugin] Music '" + key + "' in " + packId + " cannot play in place of '" +
                                  track.name + "': it has no sound source.");
                return;
            }
            bool playing = to.isActiveAndEnabled && to.isPlaying;
            to.Stop();
            to.loop = from.loop;
            to.volume = from.volume;
            to.pitch = from.pitch;   // another pack may have changed the game's speed

            var gain = from.GetComponent<SoundGain>();
            var toGain = track.GetComponent<SoundGain>();
            if (gain != null)
            {
                if (toGain == null) toGain = track.AddComponent<SoundGain>();
                toGain.Gain = gain.Gain;
            }
            else if (toGain != null) toGain.Gain = 1f;

            var fade = from.GetComponent<MusicFade>();
            var toFade = track.GetComponent<MusicFade>();
            if (fade != null || toFade != null)
            {
                if (toFade == null) toFade = track.AddComponent<MusicFade>();
                toFade.FadeIn = fade != null ? fade.FadeIn : 0f;
                toFade.FadeOut = fade != null ? fade.FadeOut : 0f;
                toFade.SetBase(from.volume);
            }

            to.clip = clip;
            // The game's own Music sets a song of its own each time it comes on: the pack's is put back.
            var hold = track.GetComponent<MusicHold>();
            if (hold == null) hold = track.AddComponent<MusicHold>();
            hold.Clip = clip;
            if (playing) to.Play();
            logger.LogInfo("[SMSModForge.PackPlugin] Music '" + key + "' in " + packId + " plays in place of '" + track.name + "'.");
        }
    }
}
