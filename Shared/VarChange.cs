using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SMSModForge.Shared
{
    /// <summary>
    /// The changes the Variable action makes besides Set and Increment, and the two questions the Variable condition
    /// asks besides the five comparisons (2.0.0): what each of them is called in a pack, and the sums. Compiled into
    /// the editor and the plugin from one file, so a test of the sums is a test of what the game does.
    /// </summary>
    public static class VarChange
    {
        /// <summary>The action's type. Which change it makes is <see cref="OperationParam"/>.</summary>
        public const string ActionType = "ChangeVariable";

        public const string OperationParam = "operation";

        /// <summary>The number to multiply by; the lowest of a range; the text to add.</summary>
        public const string ValueParam = "value";

        /// <summary>The highest of a range.</summary>
        public const string ToParam = "valueTo";

        public const string Multiply = "multiply";
        public const string RandomNumber = "randomNumber";
        public const string Limit = "limit";
        public const string AddText = "addText";

        public static readonly string[] Operations = { Multiply, RandomNumber, Limit, AddText };

        /// <summary>Whether a change has a lowest and a highest rather than one value.</summary>
        public static bool TakesRange(string operation)
        {
            return operation == RandomNumber || operation == Limit;
        }

        /// <summary>Variable condition: from one value to another, both of them included.</summary>
        public const string Between = "between";

        /// <summary>Variable condition: any of several values.</summary>
        public const string OneOf = "one of";

        /// <summary>
        /// The number a variable holds after a change, or null when the change cannot be made: what was typed is no
        /// number. A range's end left empty is no limit on that side; a random number needs both.
        /// </summary>
        /// <param name="roll">0 to 1: where in the range a random number lands.</param>
        public static double? Number(string operation, double current, string value, string valueTo, double roll)
        {
            double a, b;
            bool hasA = Read(value, out a), hasB = Read(valueTo, out b);
            switch (operation)
            {
                case Multiply:
                    return hasA ? current * a : (double?)null;
                case Limit:
                    if (!hasA && !hasB) return null;
                    if (hasA && hasB && a > b) { double t = a; a = b; b = t; }
                    if (hasA && current < a) return a;
                    if (hasB && current > b) return b;
                    return current;
                case RandomNumber:
                    if (!hasA || !hasB) return null;
                    if (a > b) { double t = a; a = b; b = t; }
                    roll = Math.Max(0, Math.Min(1, roll));
                    // Whole numbers when both ends are: a die from 1 to 6 never shows 3.7.
                    if (a == Math.Floor(a) && b == Math.Floor(b)) return Math.Min(b, a + Math.Floor(roll * (b - a + 1)));
                    return a + roll * (b - a);
                default:
                    return null;
            }
        }

        /// <summary>As a whole-number variable keeps it: rounded to the nearest, a half away from zero.</summary>
        public static double Whole(double value)
        {
            return Math.Round(value, MidpointRounding.AwayFromZero);
        }

        /// <summary>A number, written as packs write them.</summary>
        public static bool Read(string text, out double number)
        {
            return double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        /// <summary>
        /// The values of a "one of": written with commas between them, or a whole List variable (what <c>$Name</c> of
        /// one is replaced with). The spaces round a value are not part of it.
        /// </summary>
        public static List<string> Items(string text)
        {
            var items = new List<string>();
            string all = (text ?? "").Trim();
            if (all.Length == 0) return items;
            if (all[0] == '[')
            {
                try
                {
                    foreach (var item in JArray.Parse(all)) items.Add(VarCompare.Text(((item as JValue) ?? new JValue(item.ToString())).Value));
                    return items;
                }
                catch (JsonException) { items.Clear(); }   // a value that only looks like a list
            }
            foreach (var part in all.Split(','))
                if (part.Trim().Length > 0) items.Add(part.Trim());
            return items;
        }

        /// <summary>Whether a value straight out of a variable (<see cref="VarCompare"/>) is one of those written.</summary>
        public static bool IsOneOf(object actual, string values)
        {
            foreach (var item in Items(values))
                if (VarCompare.Matches(actual, item)) return true;
            return false;
        }

        /// <summary>Whether a number lies from one value to another, both included, whichever way round they were
        /// written. An end left empty is no limit on that side; both empty is no question, and not met.</summary>
        public static bool IsBetween(double actual, string from, string to)
        {
            double a, b;
            bool hasA = Read(from, out a), hasB = Read(to, out b);
            if (!hasA && !hasB) return false;
            if (hasA && hasB && a > b) { double t = a; a = b; b = t; }
            return (!hasA || actual >= a) && (!hasB || actual <= b);
        }
    }
}
