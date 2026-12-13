using System;

namespace SMSModForge.Shared
{
    /// <summary>
    /// How a pack changes one of the game's recordings (2.0.0): another level, another pitch. The editor plays what this
    /// makes, and the plugin puts what this makes where the game's was, so both are the same sound.
    /// </summary>
    public static class SoundChange
    {
        /// <summary>The pack's fields: which recording, and its pitch. Its level is a sound's own <c>defaultVolume</c>.</summary>
        public const string ChangesField = "changes", PitchField = "pitch";

        public const float MinPitch = 0.5f, MaxPitch = 2f;

        /// <summary>The level as a gain on the samples: by the square, the curve the game's own volumes have (its sound
        /// channels square what they are given), so 2 is to 1 what 1 is to 0.5.</summary>
        public static float Gain(float volume)
        {
            float v = Math.Max(0f, volume);
            return v * v;
        }

        public static float Pitch(float pitch) => Math.Min(MaxPitch, Math.Max(MinPitch, pitch));

        /// <summary>
        /// A recording's samples (interleaved) at another level and pitch. A higher pitch is also shorter, as a tape played
        /// faster: what Unity's own pitch does. The game's rate stays, the samples between two are the line between them.
        /// </summary>
        public static float[] Make(float[] samples, int channels, float volume, float pitch)
        {
            float gain = Gain(volume), step = Pitch(pitch);
            int frames = channels < 1 ? 0 : samples.Length / channels;
            int made = frames == 0 ? 0 : Math.Max(1, (int)(frames / (double)step));
            var result = new float[made * Math.Max(1, channels)];
            for (int f = 0; f < made; f++)
            {
                double at = f * (double)step;
                int a = Math.Min(frames - 1, (int)at), b = Math.Min(frames - 1, a + 1);
                float part = (float)(at - a);
                for (int c = 0; c < channels; c++)
                {
                    float s = samples[a * channels + c];
                    result[f * channels + c] = gain * (part == 0f ? s : s + (samples[b * channels + c] - s) * part);
                }
            }
            return result;
        }
    }
}
