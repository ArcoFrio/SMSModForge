namespace SMSModForge.Shared
{
    /// <summary>
    /// Which of the game's days a pack's daily refresh last ran for, and whether the day being played has had it
    /// (2.0.0). The refresh resets the pack's Daily values and runs its day-change rules once a day, and has to run
    /// exactly once: twice wipes what the day's rules put back, never leaves yesterday's values standing.
    /// <para/>
    /// Kept as the game's own count of days, <c>Core[DaysPassed]</c>, saved with the game: it is 0 on a new game's
    /// first day and only ever goes up, by one each night (by up to three more when the bedroom's Skip to Friday is
    /// taken, always followed by a night) - measured in game 1.8E, SAVE_SYSTEM.md. Until 2.0.0 it was the weekday,
    /// <c>Core[Day]</c> (1-5), which comes round every five days: a pack whose day had not turned for a while read
    /// the same weekday a week on as "already turned", and kept yesterday's values all through that day.
    /// <para/>
    /// The weekday is still written beside it, for a save taken back to an older ModForge, and is how a save from
    /// before 2.0.0 is read until its day next turns.
    /// </summary>
    public static class DayRefreshKey
    {
        /// <summary>The game's day count the refresh last ran for.</summary>
        public const string DaysPassedName = "__lastRefreshDaysPassed";

        /// <summary>The weekday it last ran for (1-5), the only record until 2.0.0; 0 when never.</summary>
        public const string WeekdayName = "__lastRefreshDay";

        /// <summary>No day count recorded: a new pack, a new game, or a save from before 2.0.0.</summary>
        public const int Never = -1;

        /// <summary>
        /// Whether the day being played (<paramref name="daysPassed"/>, on <paramref name="weekday"/>) has had its
        /// refresh, given what the pack recorded. Any other day count than today's owes it, earlier or later.
        /// </summary>
        public static bool RefreshedFor(int storedDaysPassed, int storedWeekday, int daysPassed, int weekday)
        {
            if (storedDaysPassed > Never) return storedDaysPassed == daysPassed;
            return storedWeekday > 0 && storedWeekday == weekday;
        }
    }
}
