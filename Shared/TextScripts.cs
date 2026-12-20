using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace SMSModForge.Shared
{
    /// <summary>
    /// Which writing systems a piece of text is written in.
    /// <para/>
    /// The game's fonts draw Latin, Cyrillic and Greek — the last two through
    /// Windows' own Segoe UI, put behind them by the plugin. What they cannot
    /// draw at all is Chinese, Japanese, Korean and Thai (and most of
    /// Vietnamese's stacked marks), and those need a
    /// Windows font of their own loaded before a line using them is shown.
    /// <para/>
    /// Asked of the TEXT rather than of the player's language setting, because
    /// the two have nothing to do with each other: a Portuguese player can
    /// install a pack written in Chinese, or an English pack with one Japanese
    /// name in it, and the setting says Portuguese in both cases. Guessing from
    /// the setting is exactly the bug this replaced — Cyrillic and Greek drew
    /// fine while every CJK line showed as boxes, because no CJK font had been
    /// asked for.
    /// <para/>
    /// Every script found is asked for, never the most likely one. A manifest
    /// is a whole pack at once and can be written in more than one; picking a
    /// single answer for all of it is the second bug this carries a test for.
    /// <para/>
    /// Here rather than in the plugin so it can be checked: the plugin loads
    /// into a game this repository cannot start, and a script test that never
    /// runs is a guess. Both bugs above were found in a running game, by
    /// reading which fonts the plugin said it had loaded - and both were
    /// invisible in a test until the rule was written down here.
    /// </summary>
    public static class TextScripts
    {
        /// <summary>A writing system the game's own fonts cannot draw.</summary>
        public enum Script
        {
            /// <summary>Hiragana or katakana. Listed before Chinese so a
            /// Japanese font is searched first and Japanese text is shaped the
            /// way a Japanese reader expects.</summary>
            Japanese,
            /// <summary>Han characters, of which the simplified Chinese forms
            /// are the ones a Japanese font does not have.</summary>
            Chinese,
            Korean,
            Thai,
            /// <summary>Latin with Vietnamese's stacked marks (ạ, ở, ữ: U+1EA0 to
            /// U+1EF9), which the game's fonts mostly lack (2.1.0).</summary>
            Vietnamese,
        }

        /// <summary>
        /// The scripts in <paramref name="text"/> that need a font of their own.
        /// Empty for anything the game can already draw, which is every pack
        /// written in a European language.
        /// </summary>
        public static IList<Script> Of(string text)
        {
            var found = new List<Script>();
            if (string.IsNullOrEmpty(text)) return found;

            bool han = false, kana = false, hangul = false, thai = false, vietnamese = false;

            foreach (char c in text)
            {
                // Everything below this is Latin, Cyrillic or Greek, which the
                // game draws already. Worth a fast path: this runs over a whole
                // manifest, which is megabytes on a large pack.
                if (c < 0x0E00) continue;

                if (c >= 0x3040 && c <= 0x30FF) kana = true;            // hiragana, katakana
                else if (c >= 0xAC00 && c <= 0xD7A3) hangul = true;     // hangul syllables
                else if (c >= 0x1100 && c <= 0x11FF) hangul = true;     // hangul jamo
                else if (c >= 0x4E00 && c <= 0x9FFF) han = true;        // CJK unified
                else if (c >= 0x3400 && c <= 0x4DBF) han = true;        // CJK extension A
                else if (c >= 0xF900 && c <= 0xFAFF) han = true;        // compatibility ideographs
                else if (c >= 0x0E00 && c <= 0x0E7F) thai = true;
                else if (c >= 0x1EA0 && c <= 0x1EF9) vietnamese = true;

                if (kana && hangul && han && thai && vietnamese) break;
            }

            // Both, when both are there, and that is not belt and braces: it
            // is the bug this replaced.
            //
            // Kana used to settle it - kana meant Japanese, Han on its own
            // meant Chinese - which is right for ONE LINE and wrong for a
            // manifest. A manifest is the whole pack at once, so a pack with a
            // Japanese line anywhere in it read as Japanese entirely, and no
            // Chinese font was ever asked for. What made that hard to see is
            // that it half worked: a Japanese font has Han in it, so most of
            // the Chinese drew, and only the simplified-only forms - 这, 测,
            // 试, 组, 应, 该, 显, 标 - came out as empty boxes, scattered
            // through lines that were otherwise fine.
            //
            // So: any Han at all asks for a Chinese font. Kana asks for a
            // Japanese one as well, and Japanese is first in the enum, so a
            // Japanese font is searched first and shapes the kanji its way
            // while the Chinese font behind it catches what it lacks. A
            // Japanese pack loading a Chinese font it barely touches costs one
            // font asset whose letters are only made when something asks.
            if (kana) found.Add(Script.Japanese);
            if (han) found.Add(Script.Chinese);
            if (hangul) found.Add(Script.Korean);
            if (thai) found.Add(Script.Thai);
            if (vietnamese) found.Add(Script.Vietnamese);
            return found;
        }

        /// <summary>
        /// Windows' fonts for a script, best first. The first one installed is
        /// the one used; a machine with none of them shows boxes, and says so.
        /// </summary>
        public static string[] Fonts(Script script)
        {
            switch (script)
            {
                case Script.Chinese: return new[] { "Microsoft YaHei", "SimHei", "SimSun" };
                case Script.Japanese: return new[] { "Yu Gothic", "Meiryo", "MS Gothic" };
                case Script.Korean: return new[] { "Malgun Gothic", "Gulim" };
                case Script.Thai: return new[] { "Leelawadee UI", "Tahoma" };
                case Script.Vietnamese: return new[] { "Segoe UI", "Arial" };
                default: return new string[0];
            }
        }

        /// <summary>
        /// Every letter from U+0E00 up in the manifest's names and texts, in the
        /// order its written-out text has them: all the font scan reads of it
        /// (TextScripts.Of and PluginFonts.Prepare skip everything below), got
        /// without writing megabytes of JSON out to read them (1.9.0). The JSON
        /// writer leaves such letters as they are - it escapes only control
        /// characters, quotes, backslashes and U+0085/U+2028/U+2029, which are
        /// spaces to the scan and skipped by it.
        /// </summary>
        public static string WideLettersOf(JToken root)
        {
            var letters = new System.Text.StringBuilder();
            void Add(string s)
            {
                if (s == null) return;
                foreach (char c in s) if (c >= 0x0E00) letters.Append(c);
            }
            void Walk(JToken token)
            {
                switch (token)
                {
                    case JObject o:
                        foreach (var p in o.Properties()) { Add(p.Name); Walk(p.Value); }
                        break;
                    case JArray a:
                        foreach (var item in a) Walk(item);
                        break;
                    case JValue v:
                        if (v.Type == JTokenType.String) Add((string)v.Value);
                        else if (v.Type != JTokenType.Integer && v.Type != JTokenType.Float
                                 && v.Type != JTokenType.Boolean && v.Type != JTokenType.Null)
                            Add(v.ToString(Newtonsoft.Json.Formatting.None));
                        break;
                    case JProperty p:
                        Add(p.Name); Walk(p.Value);
                        break;
                    case JConstructor c:
                        Add(c.Name);
                        foreach (var item in c.Children()) Walk(item);
                        break;
                }
            }
            Walk(root);
            return letters.ToString();
        }
    }
}
