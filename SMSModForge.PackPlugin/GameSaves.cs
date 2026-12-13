using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameCreator.Runtime.Common;
using SMSModForge.Shared;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// The packs' data in a save follows the game's own saves (2.0.0). Measured on game 1.8E (SAVE_SYSTEM.md):
    /// every save the game makes - the morning autosave, the Monday one, a new save or an overwrite from the save
    /// menu, from any place, and a new game's first save - is Game Creator's <c>SaveLoadManager.Save(slot)</c>,
    /// which writes the game's LIVE state and then raises <c>EventAfterSave(slot)</c> in the same frame. So on that
    /// event every running pack's kept variables go into that slot as they are at that moment, with the save's
    /// record (<see cref="SaveCarry"/>); nothing else writes a slot. Quitting to the menu and the endings save
    /// nothing, in the game or here.
    /// <para/>
    /// Until 2.0.0 ModForge followed a wrong reading of the game - "only the sleep autosave keeps the day; a save
    /// from the menu copies the last autosave's file" - so a save from the menu lost every pack change since the
    /// morning while the game kept its own, an overwrite away from the bedroom kept a stale file, a new save's slot
    /// was found by folder time, and a new game's slot 1 kept the last playthrough's pack data.
    /// <para/>
    /// Two moments where a pack's data is written after the game's save, each completing that save:
    /// <list type="bullet">
    ///   <item>The morning. The game saves after the morning choice, and a pack's day turns when the "Saved" notice
    ///   shows (<c>Plugin.TickSleepAutosave</c>): its Daily values reset, its day-change rules run a frame later.
    ///   Measured 2026-12-10: the game's save comes first, the turn the next frame. So a slot saved during the
    ///   morning is written once the pack's day has turned and its rules have run, and holds the new day as the
    ///   game's does - or, should the turn not come, a few seconds later, or before a load or a quit.</item>
    ///   <item>A new game. Its first save (the intro's START) is made on the title scene, before any pack runs: the
    ///   slot's pack files then are an earlier playthrough's and are taken out, and each pack writes its starting
    ///   state there as soon as it is up (<see cref="NewGameStarted"/>).</item>
    /// </list>
    /// </summary>
    internal static class GameSaves
    {
        private const string Tag = "[SMSModForge.PackPlugin] Save: ";

        private static SaveLoadManager _manager;
        private static float _lookAt;

        /// <summary>The slot a new game's first save went to, before any pack ran; -1 otherwise.</summary>
        private static int _newGameSlot = -1;

        /// <summary>Whether the game's morning is under way: the day has turned for the game, not yet for the packs.</summary>
        private static bool _morning;

        /// <summary>The slots the game saved during the morning, written once the packs' day has turned.</summary>
        private static readonly SortedSet<int> _morningSlots = new SortedSet<int>();

        /// <summary>When the game made the morning's save.</summary>
        private static float _morningSavedAt;

        /// <summary>
        /// How long a morning's save waits for the packs' day to turn before it is written anyway. The turn comes
        /// the frame after the save (measured); this is for a game whose notice ModForge no longer finds.
        /// </summary>
        private const float MorningWait = 5f;

        private sealed class Retry
        {
            public string Text;
            public string What;
            public float At;
            public int Tries;
        }

        /// <summary>Writes that failed, by path, tried again shortly with the text they had at the save: an antivirus,
        /// a backup tool or a cloud folder can hold a file for a while.</summary>
        private static readonly Dictionary<string, Retry> _retries = new Dictionary<string, Retry>(StringComparer.OrdinalIgnoreCase);

        private const float RetryEvery = 3f;
        private const int RetryTries = 20;

        /// <summary>Every frame, in every scene.</summary>
        public static void Tick()
        {
            Follow();
            if (_morningSlots.Count > 0 && Time.unscaledTime - _morningSavedAt > MorningWait)
                WriteMorning("the packs' day had not turned " + MorningWait + " s after the game's morning save");
            RetryFailed(false);
        }

        /// <summary>Hooks onto the game's save manager once it is there (it lives for the whole run).</summary>
        private static void Follow()
        {
            if (_manager != null) return;
            if (Time.unscaledTime < _lookAt) return;
            _lookAt = Time.unscaledTime + 0.5f;
#pragma warning disable 0618 // FindFirstObjectByType is not in the game's Unity (2020.3)
            var manager = UnityEngine.Object.FindObjectOfType<SaveLoadManager>();
#pragma warning restore 0618
            if (manager == null) return;
            _manager = manager;
            manager.EventAfterSave += OnGameSaved;
            manager.EventBeforeLoad += OnGameLoading;
            Application.quitting += OnQuitting;
            Log("following the game's saves (slot loaded now: " + manager.SlotLoaded + ").");
        }

        private static void OnGameSaved(int slot)
        {
            try { Saved(slot); }
            catch (Exception e) { Plugin.Log?.LogError(Tag + "slot " + slot + ": the packs' data could not be written: " + e); }
        }

        private static void OnGameLoading(int slot)
        {
            try
            {
                // A morning's save still waiting for the packs' day goes in as the packs are now: the load (or the
                // reset to the title, -1) ends this session.
                WriteMorning("before the game loads");
                _newGameSlot = -1;
                _morning = false;
                _morningSlots.Clear();
                // A write still waiting goes in now, before the load reads that slot.
                RetryFailed(true);
            }
            catch (Exception e) { Plugin.Log?.LogError(Tag + "getting ready for the load of slot " + slot + " failed: " + e); }
        }

        private static void OnQuitting()
        {
            try
            {
                WriteMorning("before the game closes");
                RetryFailed(true);
            }
            catch (Exception e) { Plugin.Log?.LogError(Tag + "finishing the packs' saves as the game closed failed: " + e); }
        }

        private static void Saved(int slot)
        {
            if (slot < 1) return;
            string folder = SaveCarry.SlotFolder(Plugin.SavesRoot, slot);
            if (!Directory.Exists(folder))
            {
                Plugin.Log?.LogWarning(Tag + "the game saved slot " + slot + ", but its folder is not there; the packs' data was not written.");
                return;
            }
            string scene = Plugin.currentScene.name;
            if (scene == "CoreGameScene" && Plugin.loaded)
            {
                if (_morning)
                {
                    // Written once the packs' day has turned (MorningLanded), the next frames.
                    _morningSlots.Add(slot);
                    _morningSavedAt = Time.unscaledTime;
                    Log("slot " + slot + " is the game's morning save: the packs go in once their day has turned.");
                    return;
                }
                WritePacks(slot, "the game saved");
                return;
            }
            if (scene == "GameStart")
            {
                // A new game's first save, made on the title scene before any pack runs (measured 2026-12-10: the
                // intro's START saves slot 1, then loads the game scene). What the slot holds of packs is another
                // playthrough's: out it goes, and the packs put their starting state here once they are up.
                _newGameSlot = slot;
                SaveCarry.Complete(Plugin.SavesRoot, slot, new List<PackContext>(), Plugin.Log, new List<string>());
                Log("slot " + slot + " is a new game's first save: an earlier game's pack data there was taken out; "
                    + "the packs write their starting state when the game begins.");
                return;
            }
            Plugin.Log?.LogWarning(Tag + "the game saved slot " + slot + " in the scene " + scene
                                   + (scene == "CoreGameScene" ? " before the packs were up" : ", where no pack runs")
                                   + "; the packs' data there was left as it was.");
        }

        /// <summary>Every running pack's kept variables into the slot as they are now, and the save's record.</summary>
        internal static void WritePacks(int slot, string why)
        {
            var contexts = Plugin.LoadedContexts;
            int written = 0, packs = 0;
            foreach (var c in contexts)
            {
                if (c?.Vars == null) continue;
                packs++;
                if (Write(c.Vars.SlotFilePath(slot), c.Vars.PersistedJson(), c.PackId)) written++;
            }
            SaveCarry.Complete(Plugin.SavesRoot, slot, contexts, Plugin.Log, SaveCarry.LiveTold);
            Log("slot " + slot + " (" + why + "): " + written + " of " + packs + " pack(s) written.");
        }

        /// <summary>
        /// One file into a slot, whole or not at all (<see cref="SaveSlotFile"/>); when it cannot be written now, it
        /// is tried again every few seconds with what it held at the save, and the game's next save writes it anyway.
        /// </summary>
        internal static bool Write(string path, string text, string what)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (SaveSlotFile.WriteAtomic(path, text, out string error))
            {
                _retries.Remove(path);
                return true;
            }
            if (!Directory.Exists(Path.GetDirectoryName(path)))
            {
                Plugin.Log?.LogWarning(Tag + what + ": " + path + " was not written (" + error + ").");
                return false;
            }
            _retries[path] = new Retry { Text = text, What = what, At = Time.unscaledTime + RetryEvery, Tries = 1 };
            Plugin.Log?.LogError(Tag + what + " could not be written to " + path + " (" + error + "); trying again shortly.");
            return false;
        }

        private static void RetryFailed(bool now)
        {
            if (_retries.Count == 0) return;
            foreach (string path in _retries.Keys.ToList())
            {
                var retry = _retries[path];
                if (!now && Time.unscaledTime < retry.At) continue;
                if (!Directory.Exists(Path.GetDirectoryName(path)))
                {
                    // The save was deleted meanwhile (NanoSave takes its whole folder): nothing left to finish.
                    _retries.Remove(path);
                    Log(retry.What + ": its save was deleted before it could be written; nothing to finish.");
                    continue;
                }
                if (SaveSlotFile.WriteAtomic(path, retry.Text, out string error))
                {
                    _retries.Remove(path);
                    Log(retry.What + " written to " + path + " on try " + (retry.Tries + 1) + ".");
                    continue;
                }
                if (++retry.Tries >= RetryTries)
                {
                    _retries.Remove(path);
                    Plugin.Log?.LogError(Tag + retry.What + " could not be written to " + path + " after " + retry.Tries
                                         + " tries (" + error + "); the game's next save writes it again.");
                    continue;
                }
                retry.At = Time.unscaledTime + RetryEvery;
            }
        }

        // ── The morning ──────────────────────────────────────────────────

        /// <summary>The game's morning has begun (its after-sleep screen is up): its save comes before the packs' day turns.</summary>
        internal static void MorningBegan()
        {
            _morning = true;
            _morningSlots.Clear();
        }

        /// <summary>
        /// The packs' day has turned and its day-change rules have run: the slots the game saved this morning get
        /// the packs as they are now. A save the game makes after this (Monday's, two seconds on) is written as it
        /// comes.
        /// </summary>
        internal static void MorningLanded(string why)
        {
            _morning = false;
            if (_morningSlots.Count == 0)
            {
                Log("the packs' day turned (" + why + ") with no morning save made yet; that save writes them as they are.");
                return;
            }
            WriteMorning(why);
        }

        private static void WriteMorning(string why)
        {
            if (_morningSlots.Count == 0) return;
            var slots = _morningSlots.ToList();
            _morningSlots.Clear();
            if (Plugin.LoadedContexts.Count == 0)
            {
                Plugin.Log?.LogWarning(Tag + "the morning's save (slot " + string.Join(", ", slots.Select(n => n.ToString()).ToArray())
                                       + ") could not be written: no pack is running (" + why + ").");
                return;
            }
            foreach (int slot in slots)
            {
                if (Directory.Exists(SaveCarry.SlotFolder(Plugin.SavesRoot, slot))) WritePacks(slot, why);
            }
        }

        /// <summary>A scene was loaded: a morning cannot go on across it. A morning's save still waiting is
        /// written first, from the packs of the scene left behind (a load writes it before this).</summary>
        internal static void SceneLoaded()
        {
            WriteMorning("as the scene changed");
            _morning = false;
        }

        // ── A new game ───────────────────────────────────────────────────

        /// <summary>
        /// The packs are up in a game no save was loaded into - a new game: its first save, made before them, gets
        /// their starting state, which is what loading it would have given the packs at that moment.
        /// </summary>
        internal static void NewGameStarted()
        {
            if (_newGameSlot < 1) return;
            int slot = _newGameSlot;
            _newGameSlot = -1;
            WritePacks(slot, "a new game's first save, as the packs start");
        }

        private static void Log(string message)
        {
            Plugin.Log?.LogInfo(Tag + message);
        }
    }
}
