using System;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The Music action (2.0.0), which took Switch music's place: what it can do to the music that is playing, as the editor
    /// writes it and the plugin does it. <c>do</c> says which:
    /// <list type="bullet">
    ///   <item><c>switch</c>: to the track in <c>music</c>. <c>fade</c>: the old one down and the new one up over this many
    ///   seconds; left out, each track's own fades (<see cref="MusicPlay"/>), as Switch music always did.</item>
    ///   <item><c>back</c>: to the track that played before this one, whoever switched; <c>resume</c> (on unless it says
    ///   false) from where it was left. The same <c>fade</c>.</item>
    ///   <item><c>loudness</c>, <c>speed</c>, <c>muffle</c>: a percentage in the field of that name, reached over
    ///   <c>seconds</c>. They last until the track changes: the next one, and this one when it comes back, play as they are
    ///   set (the author, 2026-12-11).</item>
    ///   <item><c>pause</c>, <c>continue</c>, <c>restart</c>, <c>stop</c>; all but <c>restart</c> over <c>seconds</c>.</item>
    /// </list>
    /// </summary>
    public static class MusicDo
    {
        public const string ActionType = "Music";

        public const string DoParam = "do", TrackParam = "music", FadeParam = "fade", SecondsParam = "seconds",
                            ResumeParam = "resume", LoudnessParam = "loudness", SpeedParam = "speed", MuffleParam = "muffle";

        public const string Switch = "switch", Back = "back", Loudness = "loudness", Speed = "speed", Muffle = "muffle",
                            Pause = "pause", Continue = "continue", Restart = "restart", Stop = "stop";

        public static readonly string[] Choices = { Switch, Back, Loudness, Speed, Muffle, Pause, Continue, Restart, Stop };

        /// <summary>What each percentage is before an author writes one: half as loud, as fast as it is, fully muffled.</summary>
        public const string LoudnessDefault = "50", SpeedDefault = "100", MuffleDefault = "100";

        /// <summary>The loudest a track can be made, in percent of how its tab sets it.</summary>
        public const double MaxLoudness = 300;

        /// <summary>What the track's volume is multiplied by.</summary>
        public static float LoudnessAt(double percent) => (float)(Math.Min(MaxLoudness, Math.Max(0, percent)) / 100);

        /// <summary>What the track's speed is multiplied by: half to twice, as the Music tab's.</summary>
        public static float SpeedAt(double percent) => (float)MusicPlay.TrackSpeed(percent / 100);

        /// <summary>How muffled, 0 to 1.</summary>
        public static float MuffleAt(double percent) => (float)(Math.Min(100, Math.Max(0, percent)) / 100);

        /// <summary>The highest note let through when nothing is muffled, and when it all is: the far side of a wall.</summary>
        public const float Open = 22000f, Closed = 350f;

        /// <summary>The highest note let through, muffled this much. Even steps are heard as even ones because it goes down
        /// by octaves, not by hertz.</summary>
        public static float CutoffAt(float muffle) => (float)(Open * Math.Pow(Closed / Open, Math.Min(1f, Math.Max(0f, muffle))));
    }
}
