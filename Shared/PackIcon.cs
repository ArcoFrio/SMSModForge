namespace SMSModForge.Shared
{
    /// <summary>
    /// The picture a pack shows before its name (2.1.0, asked by the author):
    /// in the game's main-menu pack list and on the editor's ModForge tab.
    /// <para/>
    /// The manifest's <see cref="Field"/> keeps the picture the author chose and
    /// how it is framed, so it can be framed again without losing anything; the
    /// editor makes the square icon from them, <see cref="File"/>, when the pack
    /// is saved, and that is all the game reads. The pictures chosen stay in
    /// <see cref="SourceFolder"/>, which is left out of what is exported.
    /// </summary>
    public static class PackIcon
    {
        /// <summary>The manifest's field: the picture and its framing.</summary>
        public const string Field = "icon";

        /// <summary>The square icon the game shows, beside the manifest.</summary>
        public const string File = "packicon.png";

        /// <summary>Where the pictures an author chose are kept in the pack's folder.</summary>
        public const string SourceFolder = "packicon";

        /// <summary>The icon's side, in pixels: several times what the menu
        /// shows, so it stays sharp on a large screen.</summary>
        public const int Pixels = 128;

        /// <summary>How round its corners are, as a share of its side.</summary>
        public const double CornerRadius = 0.18;

        /// <summary>Its side in the main menu's list, in the menu's units: a little more than the tick box's.</summary>
        public const float MenuSize = 20f;

        /// <summary>Between it and the pack's name.</summary>
        public const float MenuGap = 6f;

        /// <summary>
        /// The room every pack's name is moved along by, with an icon or without
        /// (the author: "Having or not having an icon should not change the
        /// starting position of the modpack's name ... Modpacks without one
        /// should just have an empty space for an icon instead").
        /// </summary>
        public const float MenuSlot = MenuSize + MenuGap;

        /// <summary>TextMeshPro's own room, as wide as <see cref="MenuSlot"/>.</summary>
        public const string SlotTag = "<space=26>";

        /// <summary>
        /// A row of a pack in the menu's list with the icon's room in it: after
        /// the bullet on its first row, after the indent on the rows under it,
        /// so what is said under a pack still starts under its name. Anything
        /// else is left as it is.
        /// </summary>
        public static string WithSlot(string row)
        {
            if (row == null) return null;
            if (row.StartsWith(PackStatus.Bullet, System.StringComparison.Ordinal))
                return PackStatus.Bullet + SlotTag + row.Substring(PackStatus.Bullet.Length);
            if (row.StartsWith(PackStatus.Indent, System.StringComparison.Ordinal))
                return PackStatus.Indent + SlotTag + row.Substring(PackStatus.Indent.Length);
            return row;
        }
    }
}
