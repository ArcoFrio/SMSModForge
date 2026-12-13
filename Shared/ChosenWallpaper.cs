using System;
using System.Collections.Generic;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The PC's wallpaper a save was made with, found again by name (2.0.0).
    /// <para/>
    /// The game keeps the player's choice as a number, the wallpaper's place in the desktop's list
    /// (<c>Core[Wallpaper]</c>), and shows whichever wallpaper is at that place. Its own fourteen never move, but the
    /// ones mods add come after them in the order the mods load: one more wallpaper mod, one taken away, or the packs
    /// put in another order on the main menu, and the same number was another mod's picture - or no picture at all.
    /// So a save's record keeps the chosen wallpaper's name beside the number (<see cref="SaveRecord.Wallpaper"/>),
    /// and on loading the number becomes the place that wallpaper has now.
    /// <para/>
    /// Any mod's wallpaper is kept this way, not only a pack's: the name is the one its object has on the desktop.
    /// </summary>
    public static class ChosenWallpaper
    {
        /// <summary>What to show once a save is loaded.</summary>
        public struct Outcome
        {
            /// <summary>The place to show.</summary>
            public int Number;

            /// <summary>The wallpaper the save was made with when it is not there now: the game's first is shown for
            /// it, and the name is kept in every save until it is back or the player picks another.</summary>
            public string Waiting;

            /// <summary>Why, for the log.</summary>
            public string Why;
        }

        /// <summary>The name of the game's own wallpaper at a place.</summary>
        public static string GamesOwnName(int place)
        {
            return "Wallpaper (" + place + ")";
        }

        /// <summary>The place of one of the game's own by its name, or -1 for any other name.</summary>
        public static int GamesOwnPlace(string name)
        {
            if (name == null || !name.StartsWith("Wallpaper (", StringComparison.Ordinal) || !name.EndsWith(")", StringComparison.Ordinal)) return -1;
            int place;
            return int.TryParse(name.Substring(11, name.Length - 12), System.Globalization.NumberStyles.None,
                                System.Globalization.CultureInfo.InvariantCulture, out place) ? place : -1;
        }

        /// <summary>How many of the desktop's wallpapers are the game's own: the first ones, named by their place.</summary>
        public static int GamesOwn(IList<string> desktop)
        {
            int n = 0;
            while (desktop != null && n < desktop.Count && desktop[n] == GamesOwnName(n)) n++;
            return n;
        }

        /// <summary>
        /// The name a save keeps for the wallpaper at a place: a mod's. Empty for the game's own, whose place says it
        /// all, and for a place with nothing in it.
        /// </summary>
        public static string NameToKeep(int number, IList<string> desktop)
        {
            if (desktop == null || number < GamesOwn(desktop) || number >= desktop.Count) return "";
            return desktop[number] ?? "";
        }

        /// <summary>
        /// The place to show for a loaded save.
        /// </summary>
        /// <param name="number">The game's number, as the save gave it.</param>
        /// <param name="savedName">The name in the save's record, or empty.</param>
        /// <param name="savedNumber">The number that name was kept with. Another number now means the game was saved
        /// since without ModForge, and the number is the newer of the two.</param>
        /// <param name="desktop">The names of the desktop's wallpapers now, in order.</param>
        /// <param name="modsThen">For a save with no name (made before 2.0.0): the mods' wallpapers it had, in the
        /// order they were in, as far as that can be told; null when it cannot (<see cref="ModsThen"/>).</param>
        public static Outcome Find(int number, string savedName, int savedNumber, IList<string> desktop, IList<string> modsThen)
        {
            desktop = desktop ?? new List<string>();
            int own = GamesOwn(desktop);

            if (!string.IsNullOrEmpty(savedName) && savedNumber == number)
            {
                if (number >= 0 && number < desktop.Count && desktop[number] == savedName)
                    return new Outcome { Number = number, Why = "it is where it was" };
                int now = desktop.IndexOf(savedName);
                if (now >= 0) return new Outcome { Number = now, Why = "it was at " + number + " when the save was made" };
                return new Outcome { Number = 0, Waiting = savedName, Why = "its mod is not here: the game's first is shown until it is" };
            }

            if (number < own) return new Outcome { Number = number, Why = "one of the game's own" };

            int then = number - own;
            if (modsThen != null && then < modsThen.Count)
            {
                int now = desktop.IndexOf(modsThen[then]);
                if (now >= 0)
                    return new Outcome
                    {
                        Number = now,
                        Why = now == number ? "it is where it was"
                                            : "the save was made without the mods that now come before it, and had it at " + number,
                    };
            }
            if (number < desktop.Count) return new Outcome { Number = number, Why = "the save names none; the one at its number" };
            return new Outcome { Number = 0, Why = "the save names none and there is nothing at " + number + ": the game's first is shown" };
        }

        /// <summary>
        /// The packs' wallpapers a save from before 2.0.0 had, in order: those of the packs here now, without the
        /// packs the save did not have. Null when that cannot be told: a pack the save was played with is not here
        /// (how many wallpapers it had is not known), or another kind of mod has wallpapers on the desktop too.
        /// </summary>
        /// <param name="packsNow">Each running pack in load order, with the names of its wallpapers.</param>
        /// <param name="packsThen">The ids of the packs that ran when the save was made.</param>
        /// <param name="desktop">The names of the desktop's wallpapers now, in order.</param>
        public static List<string> ModsThen(IEnumerable<KeyValuePair<string, IList<string>>> packsNow,
                                            ICollection<string> packsThen, IList<string> desktop)
        {
            if (packsNow == null || packsThen == null || desktop == null) return null;
            var then = new List<string>();
            var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int packs = 0;
            var hadIds = new HashSet<string>(packsThen, StringComparer.OrdinalIgnoreCase);
            foreach (var pack in packsNow)
            {
                here.Add(pack.Key);
                packs += pack.Value.Count;
                if (hadIds.Contains(pack.Key)) then.AddRange(pack.Value);
            }
            if (!hadIds.IsSubsetOf(here)) return null;
            if (GamesOwn(desktop) + packs != desktop.Count) return null;
            return then;
        }
    }
}
