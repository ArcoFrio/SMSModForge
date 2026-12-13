namespace SMSModForge.Shared
{
    /// <summary>
    /// The "Another pack is installed" condition (2.0.0): whether a pack is in the player's game and switched on, at a
    /// version at least as new as the one asked for.
    /// </summary>
    public static class InstalledPack
    {
        public const string Condition = "PackInstalled";

        public const string PackParam = "pack";
        public const string VersionParam = "minVersion";

        /// <param name="runs">Whether the pack runs.</param>
        /// <param name="version">Its version.</param>
        /// <param name="atLeast">The oldest that will do, or nothing for any.</param>
        public static bool Holds(bool runs, string version, string atLeast)
        {
            if (!runs) return false;
            if (string.IsNullOrEmpty(atLeast) || atLeast.Trim().Length == 0) return true;
            // A version that is none is not known to be new enough. Validate says so of the one asked for.
            return ForgeVersion.Parse(version) != null && ForgeVersion.Parse(atLeast) != null && ForgeVersion.Compare(version, atLeast) >= 0;
        }
    }
}
