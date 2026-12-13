using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace SMSModForge.Shared
{
    /// <summary>
    /// How many times each of some named things has happened in a save, and the day each last did: the conversations that
    /// were played, the variables that were changed (2.0.0). Kept in the pack's part of the save as one text,
    /// <c>{"name":[times,day]}</c>; a text that cannot be read is an empty log, never a save that fails to load.
    /// </summary>
    public sealed class DayLog
    {
        /// <summary>"A conversation was played": the condition and what it asks.</summary>
        public const string PlayedCondition = "ConversationPlayed";
        public const string SourceParam = "source", DialogueParam = "dialogue", ConversationParam = "conversation", PlayedParam = "played";
        public const string Ever = "ever", TodayOnly = "today", Times = "times";
        public static readonly string[] PlayedChoices = { Ever, TodayOnly, Times };

        private readonly Dictionary<string, int[]> _all = new Dictionary<string, int[]>(StringComparer.Ordinal);

        public static DayLog Parse(string text)
        {
            var log = new DayLog();
            if (string.IsNullOrEmpty(text)) return log;
            try
            {
                foreach (var entry in JObject.Parse(text).Properties())
                    if (entry.Value is JArray pair && pair.Count == 2) log._all[entry.Name] = new[] { (int)pair[0], (int)pair[1] };
            }
            catch (Exception) { }
            return log;
        }

        public string Text()
        {
            var all = new JObject();
            foreach (var one in _all) all[one.Key] = new JArray(one.Value[0], one.Value[1]);
            return all.ToString(Newtonsoft.Json.Formatting.None);
        }

        public void Note(string name, int day)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (_all.TryGetValue(name, out var had)) { had[0]++; had[1] = day; }
            else _all[name] = new[] { 1, day };
        }

        public int TimesOf(string name) => name != null && _all.TryGetValue(name, out var one) ? one[0] : 0;

        /// <summary>The day it last happened, null when it never did.</summary>
        public int? LastDay(string name) => name != null && _all.TryGetValue(name, out var one) ? one[1] : (int?)null;

        /// <summary>Whether a conversation was played as the condition asks: ever, on this day, or this many times.</summary>
        public bool Played(string name, string how, string amount, string count, int today)
        {
            switch (how)
            {
                case TodayOnly: return LastDay(name) == today;
                case Times: return GameDay.Counts(TimesOf(name), amount, count);
                default: return TimesOf(name) > 0;
            }
        }
    }
}
