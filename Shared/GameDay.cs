using System;
using System.Collections.Generic;
using System.Globalization;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The Day condition (2.0.0): what a day of the game is asked about, and whether it holds.
    /// <para/>
    /// The game's calendar: a week is Monday to Friday (<c>Core[Day]</c> 1-5), and a weekend is only there on a trip
    /// (<c>Core[Dayname]</c> says "Weekend" while away; <c>Day</c> stays on 5). A year is four seasons of 20 days
    /// (<c>Core_2[year-season]</c> 1-4, <c>Core_2[year-day]</c> 1-20). <c>Core[DaysPassed]</c> counts every night slept,
    /// 0 on the first day.
    /// </summary>
    public static class GameDay
    {
        public const string Condition = "Day";

        public const string LookParam = "look";
        /// <summary>The choices of <see cref="LookParam"/>.</summary>
        public const string Weekday = "weekday", Season = "season", SeasonDay = "seasonDay", Special = "special",
                            SinceStart = "sinceStart", SinceConversation = "sinceConversation", SinceVariable = "sinceVariable", Every = "every";
        public static readonly string[] Looks = { Weekday, Season, SeasonDay, Special, SinceStart, SinceConversation, SinceVariable, Every };

        public const string DaysParam = "days", SeasonsParam = "seasons", FromParam = "from", ToParam = "to", SpecialParam = "special",
                            AmountParam = "amount", CountParam = "count", NameParam = "variable", EveryParam = "every", StartParam = "start";

        public const string Weekend = "Weekend";
        /// <summary>What <see cref="DaysParam"/> ticks, in the game's order: the numbers of <c>Core[Day]</c>, then the trip's.</summary>
        public static readonly string[] Weekdays = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", Weekend };
        /// <summary>What <see cref="SeasonsParam"/> ticks, in the game's order (<c>year-season</c> 1-4).</summary>
        public static readonly string[] Seasons = { "Spring", "Summer", "Autumn", "Winter" };
        public const int SeasonLength = 20;

        public const string AnySpecial = "any";
        /// <summary>The game's special days, where its Holidays list has them (1.8E): season 1-4, day of it.</summary>
        public static readonly KeyValuePair<string, int[]>[] SpecialDays =
        {
            On("valentines", 1, 5), On("easter", 1, 11), On("josefsBirthday", 1, 14), On("anniversary", 2, 3), On("adriansBirthday", 2, 5),
            On("playersBirthday", 2, 11), On("annasBirthday", 3, 6), On("halloween", 3, 17), On("christmas", 4, 13), On("newYearsEve", 4, 20),
        };
        private static KeyValuePair<string, int[]> On(string name, int season, int day) => new KeyValuePair<string, int[]>(name, new[] { season, day });

        /// <summary>The choices of <see cref="AmountParam"/>.</summary>
        public const string AtLeast = "atLeast", Exactly = "exactly", AtMost = "atMost";
        public static readonly string[] Amounts = { AtLeast, Exactly, AtMost };

        /// <summary>The day being played.</summary>
        public struct Today
        {
            /// <summary><c>Core[DaysPassed]</c>: 0 on the first day.</summary>
            public int Passed;
            /// <summary><c>Core[Day]</c>, 1-5.</summary>
            public int Day;
            /// <summary>Away on a trip: the game calls the day "Weekend".</summary>
            public bool OnTrip;
            /// <summary>1-4, and the day of it, 1-20.</summary>
            public int Season, SeasonDay;

            /// <summary>The day's name among <see cref="Weekdays"/>, or empty.</summary>
            public string Name => OnTrip ? Weekend : Day >= 1 && Day <= 5 ? Weekdays[Day - 1] : "";
        }

        /// <summary>The names ticked: "Monday, Friday" is two, empty is none.</summary>
        public static List<string> Ticked(string list)
        {
            var found = new List<string>();
            foreach (string part in (list ?? "").Split(','))
            {
                string name = part.Trim();
                if (name.Length > 0 && !found.Contains(name)) found.Add(name);
            }
            return found;
        }

        public static bool IsWeekday(string ticked, Today now) => Has(ticked, now.Name);

        public static bool IsSeason(string ticked, Today now)
            => now.Season >= 1 && now.Season <= Seasons.Length && Has(ticked, Seasons[now.Season - 1]);

        private static bool Has(string ticked, string name)
        {
            if (name.Length == 0) return false;
            foreach (string one in Ticked(ticked)) if (string.Equals(one, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>From one day of the season to another, both counted, whichever is written first. One alone is that day.</summary>
        public static bool IsSeasonDay(string from, string to, Today now)
        {
            bool hasFrom = Whole(from, out int a), hasTo = Whole(to, out int b);
            if (!hasFrom && !hasTo) return false;
            if (!hasFrom) a = b;
            if (!hasTo) b = a;
            return now.SeasonDay >= Math.Min(a, b) && now.SeasonDay <= Math.Max(a, b);
        }

        public static bool IsSpecial(string which, Today now)
        {
            bool any = string.IsNullOrEmpty(which) || string.Equals(which, AnySpecial, StringComparison.OrdinalIgnoreCase);
            foreach (var day in SpecialDays)
                if ((any || string.Equals(day.Key, which, StringComparison.OrdinalIgnoreCase)) && day.Value[0] == now.Season && day.Value[1] == now.SeasonDay)
                    return true;
            return false;
        }

        /// <summary>
        /// Every <paramref name="every"/> days from the game's day <paramref name="start"/>, itself included. The first
        /// day of the game is day 1. Never before the start, and never for "every 0 days".
        /// </summary>
        public static bool IsOneOfEvery(string every, string start, Today now)
        {
            if (!Whole(every, out int step) || step < 1) return false;
            if (!Whole(start, out int from)) from = 1;
            int today = now.Passed + 1;
            return today >= from && (today - from) % step == 0;
        }

        /// <summary>How many days ago, against the number asked for. Something that never happened was no number of days ago.</summary>
        public static bool IsDaysSince(int? lastDay, string amount, string count, Today now)
            => lastDay.HasValue && Counts(now.Passed - lastDay.Value, amount, count);

        /// <summary>A count against the number asked for; a number that cannot be read is never met.</summary>
        public static bool Counts(int have, string amount, string count)
        {
            if (!Whole(count, out int wanted)) return false;
            switch (amount)
            {
                case Exactly: return have == wanted;
                case AtMost: return have <= wanted;
                default: return have >= wanted;
            }
        }

        private static bool Whole(string text, out int number)
        {
            number = 0;
            if (!double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return false;
            if (double.IsNaN(d) || d > int.MaxValue || d < int.MinValue) return false;
            number = (int)Math.Round(d);
            return true;
        }
    }
}
