using System;

namespace SMSModForge.Shared
{
    /// <summary>
    /// How a pack's music track plays in the game (2026-12-08), as the editor sets it and the plugin plays it.
    /// <list type="bullet">
    ///   <item><c>replaces</c>: one of the game's tracks (a child of <c>12_AudioPlayer</c>, "Beach") that plays
    ///   this track's sound instead, wherever the game switches to it.</item>
    ///   <item><c>loopFrom</c> / <c>loopTo</c>: the part that loops, in seconds on the editor's strip - the track
    ///   as cut, at its own speed. What comes before <c>loopFrom</c> plays once, as an intro. Either may be left
    ///   out: from the start, to the end.</item>
    ///   <item><c>fadeIn</c>: seconds this track takes to come up when it starts. <c>fadeOut</c>: seconds the
    ///   music playing before takes to go down when a line, a rule or a place switches to this track.</item>
    ///   <item><c>changes</c> (2.0.0): one of the game's tracks this entry changes where it is. It is no track of the
    ///   pack's then: its <c>volume</c> is times the game's own (1 as the game has it), its <c>speed</c> times as
    ///   fast, and its loop and fades are the game's track's.</item>
    /// </list>
    /// A track with none of these plays as it always did.
    /// </summary>
    public static class MusicPlay
    {
        public const string ReplacesField = "replaces", LoopFromField = "loopFrom", LoopToField = "loopTo",
                            FadeInField = "fadeIn", FadeOutField = "fadeOut",
                            ChangesField = "changes", SpeedField = "speed";

        /// <summary>How slow and how fast a game's track can be made: higher as it is faster, as a tape is.</summary>
        public const double MinSpeed = 0.5, MaxSpeed = 2;

        public static double TrackSpeed(double speed) => Math.Min(MaxSpeed, Math.Max(MinSpeed, speed));

        /// <summary>The shortest part that can loop: shorter is a buzz, not music.</summary>
        public const double MinLoop = 0.05;

        /// <summary>The longest fade either way.</summary>
        public const double MaxFade = 10;

        /// <summary>
        /// Seconds into the file the game plays, for a time on the editor's strip. The strip is the track as cut;
        /// the file is made from it at the edit's speed (twice as fast: half as long), as the editor's renderer
        /// makes it.
        /// </summary>
        public static double FileSeconds(double stripSeconds, double speed)
            => stripSeconds / Math.Min(4, Math.Max(0.25, speed <= 0 ? 1 : speed));

        /// <summary>
        /// The part that loops, in frames of the file the game plays (<paramref name="frames"/> long, at
        /// <paramref name="rate"/> a second): false when the track loops whole - nothing set, or a part too short
        /// or outside the file to be one.
        /// </summary>
        public static bool LoopFrames(double? from, double? to, double speed, int rate, long frames,
                                      out long start, out long end)
        {
            start = 0;
            end = frames;
            if (from == null && to == null || rate <= 0 || frames <= 0) return false;
            double length = frames / (double)rate;
            double a = from == null ? 0 : FileSeconds(from.Value, speed);
            double b = to == null ? length : Math.Min(length, FileSeconds(to.Value, speed));
            a = Math.Max(0, a);
            if (b - a < MinLoop) return false;
            start = (long)Math.Round(a * rate);
            end = Math.Min(frames, (long)Math.Round(b * rate));
            return start > 0 || end < frames;
        }

        /// <summary>A fade's level <paramref name="seconds"/> into it, 0 to 1: eased at both ends, so neither
        /// the start nor the end of the fade is heard as a step.</summary>
        public static float FadeAt(double seconds, double length)
        {
            if (length <= 0) return 1f;
            double t = Math.Min(1, Math.Max(0, seconds / length));
            return (float)(t * t * (3 - 2 * t));
        }

        /// <summary>A fade's length as stored: 0 to <see cref="MaxFade"/>, tenths of a second.</summary>
        public static double FadeSeconds(double seconds)
            => Math.Round(Math.Min(MaxFade, Math.Max(0, seconds)), 1);
    }
}
