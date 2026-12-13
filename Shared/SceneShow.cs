using System;

namespace SMSModForge.Shared
{
    /// <summary>
    /// What a scene does as it appears (2026-12-08): its sound and its effect, chosen apart.
    /// <para/>
    /// The game's scenes raise one of two signals as they appear, and each signal's trigger (in <c>6_Effects</c>,
    /// measured in the game) does three things at once: <c>kiss</c> plays kiss1 or kiss2 at half volume and turns the
    /// screen faintly pink; <c>flash</c> plays the camera's pop and turns it white; both switch
    /// <c>10_Gameplay/SkipUntilPhotoCheck</c> on, which is how skipping stops at a scene. Until now a scene's Sound
    /// picked a signal, so its sound and its flash came together.
    /// <para/>
    /// Now a scene keeps its <c>sound</c> (None, Kiss, Flash, Silent) and may add a <c>soundClip</c> (any of the
    /// pack's sounds or the game's, by name, as Play SFX takes it) and an <c>effect</c> (an FX template id, or one of
    /// the pack's effects by key; empty for none). A scene with neither does exactly what it did before. Where the
    /// sound and the effect are what one of the game's signals does, the signal is raised, as the game raises it;
    /// otherwise each part is played on its own, and SkipUntilPhotoCheck is switched on as the signals do.
    /// </summary>
    public static class SceneShow
    {
        public const string Kiss = "kiss", Flash = "flash";
        public const string SoundField = "sound", ClipField = "soundClip", EffectField = "effect";

        /// <summary>What <c>kiss</c> plays: one of these at random, at <see cref="KissVolume"/>.</summary>
        public static readonly string[] KissClips = { "kiss1", "kiss2" };
        public const float KissVolume = 0.5f;

        /// <summary>What <c>flash</c> plays, at full volume.</summary>
        public const string CameraClip = "Communications_Cameras_Camera_Flash_Pop_Sizzle_Short_SDCLBRY_20439";
        public const float CameraVolume = 1f;

        /// <summary>What both signals switch on, so that skipping stops at the scene.</summary>
        public const string SkipCheckPath = "10_Gameplay/SkipUntilPhotoCheck";

        /// <summary>The effect a signal shows: the pink flash for <c>kiss</c>, the camera flash for <c>flash</c>.</summary>
        public static string EffectOf(string signal)
        {
            if (signal == Kiss) return Effects.PinkFlash;
            if (signal == Flash) return Effects.CameraFlash;
            return "";
        }

        /// <summary>The signal a sound mode raises (Kiss, Flash), the scene's own for None, or null (Silent).</summary>
        public static string SignalOf(string mode, string own)
        {
            if (mode == "Kiss") return Kiss;
            if (mode == "Flash") return Flash;
            if (mode == "Silent") return null;
            return string.IsNullOrEmpty(own) ? null : own;
        }

        /// <summary>What to do as a scene appears.</summary>
        public sealed class Plan
        {
            /// <summary>Leave the scene's own trigger as it is (the old None): nothing else is done.</summary>
            public bool Keep;
            /// <summary>The game's signal to raise, which plays its own sound and effect; or null.</summary>
            public string Signal;
            /// <summary>Played apart: a signal's sound (kiss, flash) or null.</summary>
            public string SoundOf;
            /// <summary>Played apart: a sound by name (the pack's, else the game's) or null.</summary>
            public string Clip;
            /// <summary>Played apart: an FX template id or a pack effect key, or null.</summary>
            public string Effect;
            /// <summary>Switch <see cref="SkipCheckPath"/> on, as the game's signals do.</summary>
            public bool SkipCheck;

            /// <summary>Nothing happens as the scene appears (Silent, no clip, no effect).</summary>
            public bool Nothing => !Keep && Signal == null && SoundOf == null && Clip == null && Effect == null;
        }

        /// <summary>
        /// The plan for a scene. <paramref name="mode"/> is its <c>sound</c> (null reads as <paramref name="missing"/>:
        /// Silent for a pack's own scene, None for one of the game's); <paramref name="clip"/> and
        /// <paramref name="effect"/> its <c>soundClip</c> and <c>effect</c> (null: not set); <paramref name="own"/> the
        /// signal the scene raises by itself - "kiss" for the prototype a pack's scene is made from, the game scene's
        /// own signal, or null.
        /// </summary>
        public static Plan For(string mode, string clip, string effect, string own, string missing = "Silent")
        {
            if (string.IsNullOrEmpty(mode)) mode = missing;
            if (string.IsNullOrEmpty(clip)) clip = null;
            string signal = SignalOf(mode, own);
            // The sound's own effect, when the scene names none.
            string shown = effect ?? EffectOf(signal);

            // A scene that changes nothing: what it always did.
            if (clip == null && effect == null)
            {
                if (mode == "None") return new Plan { Keep = true };
                return new Plan { Signal = signal };
            }
            // None with an effect that is the scene's own anyway: still nothing to change.
            if (mode == "None" && clip == null && shown == EffectOf(signal)) return new Plan { Keep = true };

            // The sound and the effect one of the game's signals does: that signal, as the game raises it.
            if (clip == null && signal != null && shown == EffectOf(signal)) return new Plan { Signal = signal };

            var plan = new Plan
            {
                SoundOf = clip == null ? signal : null,
                Clip = clip,
                Effect = string.IsNullOrEmpty(shown) ? null : shown,
            };
            plan.SkipCheck = !plan.Nothing;
            return plan;
        }
    }
}
