using GameCreator.Runtime.Dialogue;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// The day being played, and what each pack's save remembers of the days before it: the conversations that have been
    /// played (the pack's and the game's own) and the variables that were changed (2.0.0).
    /// </summary>
    internal static class GameCalendar
    {
        private static int _readAt = -1;
        private static GameDay.Today _today;

        /// <summary>Read once a frame: conditions ask for it every frame, and there may be many.</summary>
        public static GameDay.Today Today
        {
            get
            {
                if (_readAt == Time.frameCount) return _today;
                _readAt = Time.frameCount;
                _today = new GameDay.Today
                {
                    Passed = (int)GameVariableBridge.GetNumber("DaysPassed"),
                    Day = (int)GameVariableBridge.GetNumber("Day"),
                    OnTrip = string.Equals(GameVariableBridge.Get("Dayname") as string, GameDay.Weekend, System.StringComparison.OrdinalIgnoreCase),
                    Season = (int)GameVariableBridge.GetNumber("year-season"),
                    SeasonDay = (int)GameVariableBridge.GetNumber("year-day"),
                };
                return _today;
            }
        }

        // ── Conditions ──────────────────────────────────────────────────

        /// <summary>The Day condition.</summary>
        public static bool DayHolds(JObject p, PackVariableStore vars)
        {
            var now = Today;
            switch ((string)p[GameDay.LookParam] ?? GameDay.Weekday)
            {
                case GameDay.Season: return GameDay.IsSeason((string)p[GameDay.SeasonsParam], now);
                case GameDay.SeasonDay:
                    return GameDay.IsSeasonDay(Number(p[GameDay.FromParam], "1", vars), Number(p[GameDay.ToParam], "", vars), now);
                case GameDay.Special: return GameDay.IsSpecial((string)p[GameDay.SpecialParam], now);
                case GameDay.Every:
                    return GameDay.IsOneOfEvery(Number(p[GameDay.EveryParam], "2", vars), Number(p[GameDay.StartParam], "1", vars), now);
                case GameDay.SinceStart: return GameDay.IsDaysSince(0, Amount(p), Count(p, vars), now);
                case GameDay.SinceConversation:
                    return vars != null && GameDay.IsDaysSince(vars.ConversationsPlayed.LastDay(Conversation(p, vars)), Amount(p), Count(p, vars), now);
                case GameDay.SinceVariable:
                    return vars != null && GameDay.IsDaysSince(vars.VariablesChanged.LastDay(Resolved(p[GameDay.NameParam], vars)), Amount(p), Count(p, vars), now);
                default: return GameDay.IsWeekday((string)p[GameDay.DaysParam], now);
            }
        }

        /// <summary>The "A conversation was played" condition.</summary>
        public static bool WasPlayed(JObject p, PackVariableStore vars)
        {
            if (vars == null) return false;
            string which = Conversation(p, vars);
            return which.Length > 0 && vars.ConversationsPlayed.Played(which, (string)p[DayLog.PlayedParam] ?? DayLog.Ever, Amount(p), Count(p, vars), Today.Passed);
        }

        private static string Amount(JObject p) => (string)p[GameDay.AmountParam] ?? GameDay.AtLeast;
        private static string Count(JObject p, PackVariableStore vars) => Number(p[GameDay.CountParam], "1", vars);

        /// <summary>What a conversation is written under: the pack's by its key, the game's by where it stands.</summary>
        private static string Conversation(JObject p, PackVariableStore vars)
            => (string)p[DayLog.SourceParam] == "vanilla" ? GameName(Resolved(p[DayLog.ConversationParam], vars)) : OwnName(Resolved(p[DayLog.DialogueParam], vars));

        private static string Number(JToken value, string otherwise, PackVariableStore vars)
        {
            string text = Resolved(value, vars);
            return text.Length > 0 ? text : otherwise;
        }

        /// <summary>The value, or what the pack variable it names ("$days") holds.</summary>
        private static string Resolved(JToken value, PackVariableStore vars)
        {
            string text = ((string)value ?? "").Trim();
            return text.Length > 1 && text[0] == '$' && vars != null ? (vars.GetString(text.Substring(1)) ?? "").Trim() : text;
        }

        // ── The conversations that end ──────────────────────────────────

        private static string OwnName(string key) => string.IsNullOrEmpty(key) ? "" : "pack:" + key;

        private static string GameName(string path)
        {
            string prefix = VanillaDialogueKeys.SourcePrefix;
            if (path.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)) path = path.Substring(prefix.Length);
            return path.ToLowerInvariant();
        }

        /// <summary>One of the pack's own has ended, however it did.</summary>
        public static void Ended(PackContext ctx, string key) => ctx?.Vars?.ConversationsPlayed.Note(OwnName(key), Today.Passed);

        private static Dialogue _on;
        private static string _onName;

        /// <summary>
        /// Once a frame, before any pack's conditions are asked: the game's conversation that was on and no longer is has
        /// been played, for every pack. The game keeps no record of its own (Game Creator's visits are not saved), and
        /// whatever started it - a room's talk, an event, a pack - it is Game Creator's current one while it is on.
        /// </summary>
        public static void Follow()
        {
            var now = Dialogue.Current;
            if (ReferenceEquals(now, _on)) return;
            if (_onName != null)
                foreach (var ctx in Plugin.LoadedContexts) ctx.Vars?.ConversationsPlayed.Note(_onName, Today.Passed);
            _on = now;
            _onName = now != null && !DialogueDispatcher.IsAPacks(now) ? GameName(PathOf(now.transform)) : null;
        }

        /// <summary>The game's scene is made again: whatever was on is gone with it, not played to its end.</summary>
        public static void Forget() { _on = Dialogue.Current; _onName = null; _readAt = -1; }

        private static string PathOf(Transform t)
        {
            string path = t.name;
            for (var up = t.parent; up != null; up = up.parent) path = up.name + "/" + path;
            return path;
        }
    }
}
