using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using SMSModForge.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Keeps the PC's wallpaper the player chose, whatever wallpaper mods come and go (2.0.0). The rule, and why the
    /// game's own number is not enough, is <see cref="ChosenWallpaper"/>; this reads the desktop and the number, and
    /// puts the number right once after a save is loaded.
    /// <para/>
    /// Only the number is changed. The game shows the wallpaper itself: every time the desktop opens it switches all
    /// of them off and the one at the number on (its own trigger, read 2026-12-11), and it does the same when the
    /// number changes while the desktop is open.
    /// <para/>
    /// It is also what a pack's Select PC wallpaper action goes through (<see cref="SelectFor"/>): the player's own choice is kept
    /// beside the one the pack selected, in the save too, until the player chooses another or a pack goes back to it.
    /// </summary>
    internal static class WallpaperMemory
    {
        private const string Tag = "[SMSModForge.PackPlugin] Wallpaper: ";

        /// <summary>The game's variable: the chosen wallpaper's place.</summary>
        private const string Variable = "Wallpaper";

        private const float LookEvery = 1f;

        /// <summary>Whether a save was loaded into this scene and its wallpaper has been looked up.</summary>
        private static bool _restored;

        /// <summary>The wallpaper the save was made with, while its mod is not here; else empty.</summary>
        private static string _waiting = "";

        /// <summary>The number shown for it.</summary>
        private static int _standIn;

        /// <summary>The player's own choice while a pack has another selected in its place; else empty.</summary>
        private static string _own = "";

        /// <summary>The number the pack selected.</summary>
        private static int _over = -1;

        private static float _nextLook;
        private static readonly List<Button> _heard = new List<Button>();

        /// <summary>A new scene.</summary>
        public static void Reset()
        {
            _restored = false;
            _waiting = "";
            _standIn = 0;
            _own = "";
            _over = -1;
            _nextLook = 0f;
            foreach (var button in _heard)
                if (button != null) button.onClick.RemoveListener(PlayerChose);
            _heard.Clear();
        }

        /// <summary>Every frame once a loaded save's variables are the game's again.</summary>
        public static void Tick(IReadOnlyList<PackContext> contexts, ManualLogSource log)
        {
            if (!_restored)
            {
                _restored = true;
                Restore(contexts, log);
                return;
            }
            // Another than the pack selected: the player's choice now.
            if (_own.Length > 0 && Number() != _over) PlayerChose();
            if (_waiting.Length == 0 || Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + LookEvery;

            // The player has chosen another meanwhile: that is the one kept from now on.
            if (Number() != _standIn) { PlayerChose(); return; }
            // Another mod's wallpapers can come a while after ours.
            int now = Desktop().IndexOf(_waiting);
            if (now < 0) return;
            log?.LogInfo(Tag + "'" + _waiting + "', which this save was made with, is here now: shown again.");
            _waiting = "";
            GameVariableBridge.SetDouble(Variable, now);
        }

        private static void Restore(IReadOnlyList<PackContext> contexts, ManualLogSource log)
        {
            var desktop = Desktop();
            if (desktop.Count == 0) return;
            int number = Number();
            var saved = SaveCarry.Loaded;
            string name = saved == null ? "" : saved.Wallpaper;
            var found = ChosenWallpaper.Find(number, name, saved == null ? -1 : saved.WallpaperNumber, desktop,
                                             string.IsNullOrEmpty(name) ? ChosenWallpaper.ModsThen(PacksNow(contexts), PacksThen(), desktop) : null);
            if (found.Number != number)
            {
                GameVariableBridge.SetDouble(Variable, found.Number);
                log?.LogInfo(Tag + (string.IsNullOrEmpty(name) ? "the save's number " + number : "'" + name + "'") + " is now number "
                             + found.Number + (found.Number < desktop.Count ? " ('" + desktop[found.Number] + "')" : "") + ": " + found.Why + ".");
            }
            if (saved != null && !string.IsNullOrEmpty(saved.PlayersWallpaper) && saved.PlayersWallpaperUnder == number)
            {
                _own = saved.PlayersWallpaper;
                _over = found.Number;
                Hear();
                if (!string.IsNullOrEmpty(found.Waiting))
                {
                    // Its pack is gone, and with it whatever would go back one day.
                    log?.LogInfo(Tag + "'" + found.Waiting + "', which a pack had selected, is not here.");
                    BackToThePlayers(log);
                }
                return;
            }
            if (!string.IsNullOrEmpty(found.Waiting)) WaitFor(found.Waiting, found.Number);
        }

        /// <summary>A wallpaper the player chose is not here: <paramref name="number"/> is shown until it is.</summary>
        private static void WaitFor(string name, int number)
        {
            _waiting = name;
            _standIn = number;
            _nextLook = Time.unscaledTime + LookEvery;
            Hear();
        }

        /// <summary>Choosing the very wallpaper that is shown already changes no number, so the press itself is heard.</summary>
        private static void Hear()
        {
            if (_heard.Count > 0) return;
            var list = MainCanvas()?.FindPathIncludingInactive("Wallpaperselection/UI_Core/List");
            if (list == null) return;
            foreach (var button in list.GetComponentsInChildren<Button>(true))
            {
                button.onClick.AddListener(PlayerChose);
                _heard.Add(button);
            }
        }

        /// <summary>
        /// The Select PC wallpaper action: the pack's wallpaper, one of the game's, or the player's own choice again. It is
        /// only selected, as the player selects one: the PC shows it when it is opened, and nothing new is offered.
        /// </summary>
        public static void SelectFor(JObject p, PackContext ctx)
        {
            var log = ctx.Log;
            if (!_restored)
            {
                // Before the loaded save's own was looked up: that one is the player's, and has to be known first.
                _restored = true;
                Restore(Plugin.LoadedContexts, log);
            }
            if ((string)p[PcWallpaper.SelectParam] == PcWallpaper.Players) { BackToThePlayers(log); return; }

            string name = ActionRuntime.Deref((string)p[PcWallpaper.WallpaperParam] ?? "", ctx).Trim();
            var desktop = Desktop();
            int number = PlaceOf(name, ctx);
            if (number < 0 || number >= desktop.Count)
            {
                log?.LogWarning(Tag + ctx.PackId + " selects '" + name + "', which is none of its wallpapers and none of the game's: left as it is.");
                return;
            }
            int now = Number();
            if (_own.Length == 0 || now != _over)
                _own = _waiting.Length > 0 && now == _standIn ? _waiting
                     : now >= 0 && now < desktop.Count ? desktop[now] : ChosenWallpaper.GamesOwnName(0);
            _waiting = "";
            _over = number;
            GameVariableBridge.SetDouble(Variable, number);
            Hear();
        }

        private static void BackToThePlayers(ManualLogSource log)
        {
            if (_own.Length == 0) return;
            string own = _own;
            _own = "";
            _over = -1;
            int number = Desktop().IndexOf(own);
            if (number < 0)
            {
                log?.LogInfo(Tag + "the player's own, '" + own + "', is not here: the game's first is shown until it is.");
                number = 0;
                WaitFor(own, number);
            }
            GameVariableBridge.SetDouble(Variable, number);
        }

        /// <summary>The "PC wallpaper is" condition.</summary>
        public static bool Is(string select, string name, PackContext ctx)
        {
            if (select == PcWallpaper.Players) return _own.Length == 0 || Number() != _over;
            int place = PlaceOf((name ?? "").Trim(), ctx);
            return place >= 0 && Number() == place;
        }

        /// <summary>Where a wallpaper is on the desktop by the name a pack's row has for it: one of the pack's by its key -
        /// one that changes the game's is the game's - or one of the game's own.</summary>
        private static int PlaceOf(string name, PackContext ctx)
        {
            if (name.Length == 0) return -1;
            if (ctx?.Wallpapers != null)
                foreach (var entry in ctx.Wallpapers.All)
                    if (entry.Key == name && entry.Display != null) return entry.Display.transform.GetSiblingIndex();
            return ChosenWallpaper.GamesOwnPlace(name);
        }

        /// <summary>The player picked a wallpaper, while the save's own was missing or a pack's was selected: theirs is
        /// kept now.</summary>
        private static void PlayerChose()
        {
            _own = "";
            _over = -1;
            if (_waiting.Length == 0) return;
            Plugin.Log?.LogInfo(Tag + "another was chosen; '" + _waiting + "' is no longer waited for.");
            _waiting = "";
        }

        /// <summary>Puts the wallpaper into a save's record, beside the number the game has just saved.</summary>
        public static void Keep(SaveRecord record, bool loadedSave)
        {
            if (loadedSave && !_restored)
            {
                // Saved in the moments before the loaded save's wallpaper was looked up: as that save had it.
                var loaded = SaveCarry.Loaded;
                if (loaded == null) return;
                record.Wallpaper = loaded.Wallpaper;
                record.WallpaperNumber = loaded.WallpaperNumber;
                record.PlayersWallpaper = loaded.PlayersWallpaper;
                record.PlayersWallpaperUnder = loaded.PlayersWallpaperUnder;
                return;
            }
            int number = Number();
            if (_own.Length > 0 && number == _over)
            {
                record.PlayersWallpaper = _own;
                record.PlayersWallpaperUnder = number;
            }
            string name = _waiting.Length > 0 && number == _standIn ? _waiting : ChosenWallpaper.NameToKeep(number, Desktop());
            if (string.IsNullOrEmpty(name)) return;
            record.Wallpaper = name;
            record.WallpaperNumber = number;
        }

        private static int Number()
        {
            return (int)GameVariableBridge.GetNumber(Variable);
        }

        /// <summary>The main canvas, off or on: going to bed, where the game's night save is made, and the save menu
        /// switch it off first (found by W7), and looked for among the active objects only it was not there to name
        /// the wallpaper from.</summary>
        private static Transform MainCanvas()
        {
            return TransformExtensions.ResolveGameObject("9_MainCanvas/Desktop")?.transform.parent;
        }

        /// <summary>The desktop's wallpapers by name, in order: the game's, then every mod's.</summary>
        private static List<string> Desktop()
        {
            var names = new List<string>();
            var parent = MainCanvas()?.FindPathIncludingInactive("Desktop/Wallpaper");
            if (parent == null) return names;
            for (int i = 0; i < parent.childCount; i++) names.Add(parent.GetChild(i).name);
            return names;
        }

        private static List<KeyValuePair<string, IList<string>>> PacksNow(IReadOnlyList<PackContext> contexts)
        {
            return contexts.Where(c => c?.Wallpapers != null)
                           .Select(c => new KeyValuePair<string, IList<string>>(
                               c.PackId, c.Wallpapers.All.Where(e => e.Display != null && !e.ChangesGame).Select(e => e.Display.name).ToList()))
                           .ToList();
        }

        /// <summary>The packs that ran when the loaded save was made: its record's, or before records (1.6.0) every
        /// pack it has data for.</summary>
        private static List<string> PacksThen()
        {
            var saved = SaveCarry.Loaded;
            if (saved != null && saved.Packs.Count > 0)
                return saved.Packs.Where(p => p.State == SaveRecord.Running).Select(p => p.Id).ToList();
            return SaveCarry.LoadedFiles.Select(SaveLoadChecks.PackIdOfSaveFile).Where(id => id != null).Distinct().ToList();
        }
    }
}
