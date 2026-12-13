namespace SMSModForge.Shared
{
    /// <summary>
    /// What the Select PC wallpaper action and the "PC wallpaper is" condition say (2.0.0): which of the PC's wallpapers is
    /// the one selected for when the player opens it - one of the pack's, one of the game's, or the player's own choice.
    /// Selecting one offers nothing new in the player's list, and the player can always select another after.
    /// </summary>
    public static class PcWallpaper
    {
        public const string ActionType = "SelectPcWallpaper";
        public const string Condition = "PcWallpaperIs";

        public const string SelectParam = "select";
        /// <summary>A pack wallpaper's key, or the name the game gives one of its own ("Wallpaper (8)").</summary>
        public const string WallpaperParam = "wallpaper";

        public const string Named = "wallpaper";
        public const string Players = "players";

        public static readonly string[] Choices = { Named, Players };
    }
}
