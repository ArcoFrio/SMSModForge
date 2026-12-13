using System;

namespace SMSModForge.Shared
{
    /// <summary>
    /// How a wallpaper and its layers go with the mouse (2.0.0), for the preview and the game alike: as the game's rooms
    /// do (its ParallaxMouseEffect), the other way from the mouse and half as far up and down.
    /// </summary>
    public static class WallpaperMotion
    {
        public const float ScreenWidth = 1920f, ScreenHeight = 1080f;

        /// <summary>The furthest one goes: a sixth of the screen. Further, and it would be drawn a third larger than it is.</summary>
        public const float Most = 320f;

        // How a wallpaper jiggles when nobody has said: a character's way (JiggleDefaults), less of it. Both count in
        // parts of the picture, and a wallpaper's is the whole screen.
        public const float JiggleStrength = -0.01f;
        public const float NoiseStrength = 0.02f;

        public static float Clamped(float move)
        {
            return float.IsNaN(move) ? 0f : Math.Max(-Most, Math.Min(Most, move));
        }

        /// <summary>How much larger it is drawn, so that its edges stay out of sight however far it goes.</summary>
        public static float Scale(float move)
        {
            return 1f + 2f * Math.Abs(Clamped(move)) / ScreenWidth;
        }

        /// <summary>Where it stands with the mouse at (<paramref name="x"/>, <paramref name="y"/>) of the screen, 0 to 1 from
        /// the bottom left: how far right and up of its place, in pixels of the game's 1920. Past the window, as at its edge.</summary>
        public static void Offset(float move, float x, float y, out float right, out float up)
        {
            float m = Clamped(move);
            right = -m * 2f * (Math.Max(0f, Math.Min(1f, x)) - 0.5f);
            up = -m * (Math.Max(0f, Math.Min(1f, y)) - 0.5f);
        }
    }
}
