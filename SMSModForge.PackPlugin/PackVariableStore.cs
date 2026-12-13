using BepInEx.Logging;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SMSModForge.Shared;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Per-pack variable store, used by dialogue actions and conditions.
    /// Each variable carries a declared type (Bool / Int / Float / String),
    /// a default value, and a "persisted" flag. Persisted variables survive
    /// between sessions via a JSON file under
    /// <c>BepInEx/plugins/SMSModForge/Saves/&lt;packId&gt;.json</c>;
    /// non-persisted variables reset to their defaults on every scene-load.
    /// <para/>
    /// The store is intentionally separate from GC2's
    /// <c>GlobalNameVariables</c> — packs author their own state without
    /// needing to ship a GNV asset, and runs without the host mod.
    /// </summary>
    public sealed class PackVariableStore
    {
        public sealed class Declaration
        {
            public string Name = "";
            public PackVariableType Type;
            public string DefaultValue = "";
            public bool Persisted;

            /// <summary>
            /// Auto-refresh policy. Mirrors the editor-side
            /// <c>PackVariableRefreshMode</c>; encoded as the integer
            /// underlying value so the dispatcher can switch on it
            /// without a hard reference to the editor assembly.
            /// </summary>
            public RefreshMode Refresh;

            /// <summary>
            /// Level token (<c>vanilla:&lt;goName&gt;</c> /
            /// <c>place:&lt;key&gt;</c>) the runtime watches for the
            /// <see cref="RefreshMode.LevelRandom"/> trigger — the same
            /// format the <c>LevelActive</c> condition reads. Empty for
            /// every other mode.
            /// </summary>
            public string Scope = "";

            /// <summary>Optional numeric clamp bounds (null = unbounded). Only used for Int/Float.</summary>
            public double? Min;
            public double? Max;
        }

        public enum PackVariableType { Bool, Int, Float, String, List }

        /// <summary>
        /// Per-variable auto-refresh policy. Mirrors the editor-side
        /// <c>PackVariableRefreshMode</c> enum exactly so manifest values
        /// round-trip through the wire format as their string name.
        /// </summary>
        public enum RefreshMode
        {
            Never,
            Daily,
            DailyRandom,
            LevelRandom,
        }

        public string PackId { get; }

        /// <summary>
        /// Active NanoSave slot the store is currently bound to, or
        /// <c>-1</c> when no slot is loaded (main menu / pre-slot-pick).
        /// Changed exclusively through <see cref="SetActiveSlot"/>.
        /// </summary>
        public int ActiveSlot { get; private set; } = -1;

        /// <summary>
        /// Absolute path to the per-slot save file, or null while
        /// <see cref="ActiveSlot"/> is unset. The file lives next to
        /// the host mod's own save inside the matching
        /// <c>NANOSAVE_xxxx</c> folder so the game's slot lifecycle
        /// (create / overwrite / delete) covers our state too.
        /// Computed by <see cref="SetActiveSlot"/>; null otherwise.
        /// </summary>
        public string SaveFilePath { get; private set; }

        private readonly Dictionary<string, Declaration> _decls = new Dictionary<string, Declaration>();
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();
        private readonly ManualLogSource _log;

        /// <summary>
        /// Base directory under which per-slot folders live — typically
        /// <c>%appdata%/../LocalLow/Arvus Games/Starmaker Story/Saves</c>.
        /// Slot N's pack file resolves to
        /// <c>&lt;_savesRoot&gt;/NANOSAVE_{N:D4}/SMSModForge_&lt;packId&gt;.json</c>.
        /// </summary>
        private readonly string _savesRoot;

        public PackVariableStore(string packId, string savesRoot, ManualLogSource log)
        {
            PackId = packId;
            _log = log;
            _savesRoot = savesRoot;
            // We intentionally don't create _savesRoot here — the vanilla
            // save manager owns it. We only create the per-slot folder on
            // first write in case the player hasn't actually saved there
            // yet (matching the host mod's SaveManager.EnsureSaveDirectoryExists
            // semantics).

            // Intrinsic, not manifest-authored: every store has the roll seed
            // so DailyChance works regardless of what the pack declares.
            Declare(RollSeedName, PackVariableType.Int, "0", persisted: true);
            // Which of the game's days the Daily refresh last ran for. Persisted
            // so it travels with the save — see RefreshedFor.
            Declare(DayRefreshKey.DaysPassedName, PackVariableType.Int,
                    DayRefreshKey.Never.ToString(CultureInfo.InvariantCulture), persisted: true);
            Declare(DayRefreshKey.WeekdayName, PackVariableType.Int, "0", persisted: true);
            // Which of the pack's changes to the game's own content this save
            // has been played with. Persisted so the warning about them is
            // shown once per save, not once per load.
            Declare(GameChangesSeenName, PackVariableType.String, "", persisted: true);
            // The pack's tasks that are hidden until conditions pass and have
            // been shown for good in this save.
            Declare(RevealedTasksName, PackVariableType.List, "[]", persisted: true);
            // The pack's scenes that have been shown as a Starmaker photo, and
            // so belong in the gallery. Declared here rather than by the author:
            // ticking the box is the whole of what they do.
            Declare(TakenPhotosName, PackVariableType.List, "[]", persisted: true);
            // The tasks each of the pack's quests had the last time this save
            // was played, so a later version's new ones can be told apart.
            Declare(QuestStepsName, PackVariableType.String, "{}", persisted: true);
            // The conversations played and the variables changed in this save, with their days (2.0.0).
            Declare(PlayedName, PackVariableType.String, "{}", persisted: true);
            Declare(ChangedName, PackVariableType.String, "{}", persisted: true);
        }

        // ── What this save remembers of its days ─────────────────────────

        private const string PlayedName = "__conversationsPlayed", ChangedName = "__variablesChanged";
        private DayLog _played, _changed;

        /// <summary>The conversations played in this save, the pack's own and the game's: how many times, and the day each
        /// last ended (<see cref="GameCalendar"/>).</summary>
        public DayLog ConversationsPlayed => _played = _played ?? DayLog.Parse(_values[PlayedName]);

        /// <summary>The pack's variables and the day each last got another value: by an action, or another mod. The
        /// daily refresh putting one back to its default is not one - "3 days since the gift" would be the next
        /// morning's.</summary>
        public DayLog VariablesChanged => _changed = _changed ?? DayLog.Parse(_values[ChangedName]);

        /// <summary>The two above as text, which is what a save keeps: written only when one is made, as a variable may
        /// change every frame.</summary>
        private void WriteDays()
        {
            if (_played != null) _values[PlayedName] = _played.Text();
            if (_changed != null) _values[ChangedName] = _changed.Text();
        }

        /// <summary>Their text was replaced - a reset, a save loaded: read again when next asked for.</summary>
        private void ForgetDays() { _played = null; _changed = null; }

        private const string QuestStepsName = "__questSteps";

        /// <summary>
        /// The keys of the tasks <paramref name="questKey"/> had the last time
        /// this save was played with the pack, or null when the save has no
        /// record of it - a save from before the record was kept, or one that
        /// has never had the quest. See <c>QuestGrowth</c>.
        /// </summary>
        public HashSet<string> QuestStepsSeen(string questKey)
        {
            string raw = _values.TryGetValue(QuestStepsName, out var s) ? s ?? "" : "";
            try
            {
                if (raw.Length == 0 || !(JObject.Parse(raw)[questKey ?? ""] is JArray keys)) return null;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var k in keys)
                {
                    string key = (string)k;
                    if (!string.IsNullOrEmpty(key)) seen.Add(key);
                }
                return seen;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Record the tasks <paramref name="questKey"/> has now, for
        /// this save. Written with the next save, like everything else.</summary>
        public void RememberQuestSteps(string questKey, IEnumerable<string> keys)
        {
            if (string.IsNullOrEmpty(questKey)) return;
            string raw = _values.TryGetValue(QuestStepsName, out var s) ? s ?? "" : "";
            JObject all;
            try { all = raw.Length > 0 ? JObject.Parse(raw) : new JObject(); }
            catch (Exception) { all = new JObject(); }
            var arr = new JArray();
            foreach (var k in keys ?? Enumerable.Empty<string>()) arr.Add(k);
            all[questKey] = arr;
            _values[QuestStepsName] = all.ToString(Newtonsoft.Json.Formatting.None);
        }

        private const string GameChangesSeenName = "__gameChangesSeen";

        /// <summary>
        /// The kinds of change to the game's own content (see
        /// <c>SaveLoadChecks</c>) the save this store is bound to has already
        /// been played with.
        /// <para/>
        /// A save that has never had the pack reads empty, and so does one
        /// written by a version of the pack that changed none of them: the
        /// warning is about the changes, not about the pack. A new game reads
        /// all of them (see <see cref="AcknowledgeGameChanges"/>): it starts
        /// with the changes in place, so there is no progress for them to break.
        /// </summary>
        public string GameChangesSeen =>
            _values.TryGetValue(GameChangesSeenName, out var s) ? s ?? "" : "";

        /// <summary>
        /// Whether this save's file for the pack was last written by a plugin
        /// from before saves were marked with the changes they had been played
        /// with (1.5.0): the file is there, so the save WAS played with the
        /// pack, but nothing says with which of its changes. Every file written
        /// since holds the mark, empty or not - every persisted value is
        /// written - so this cannot be mistaken for a save that simply has none.
        /// </summary>
        public bool WrittenBeforeChangeMarks { get; private set; }

        /// <summary>Record that this save goes on with these changes as well.
        /// Kept in memory like any other value, and written with the next save.</summary>
        public void AcknowledgeGameChanges(IEnumerable<string> kinds)
            => _values[GameChangesSeenName] = SMSModForge.Shared.SaveLoadChecks.Merge(GameChangesSeen, kinds);

        private const string RevealedTasksName = "__revealedTasks";
        private HashSet<string> _revealed;
        private string _revealedFrom;

        /// <summary>
        /// Whether a task that is hidden until its conditions pass has been
        /// shown for good in this save. Read from the stored list, which a
        /// slot change or a reset replaces - so the parsed set is rebuilt
        /// whenever the text behind it is not the text it was built from.
        /// </summary>
        public bool IsTaskRevealed(string key)
        {
            SyncRevealed();
            return _revealed.Contains(key ?? "");
        }

        /// <summary>Remember that a task has been shown, for this save. Written
        /// with the next save, like everything else.</summary>
        public void RevealTask(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            SyncRevealed();
            if (!_revealed.Add(key)) return;
            var arr = new JArray();
            foreach (var k in _revealed.OrderBy(k => k, StringComparer.Ordinal)) arr.Add(k);
            _revealedFrom = arr.ToString(Newtonsoft.Json.Formatting.None);
            _values[RevealedTasksName] = _revealedFrom;
        }

        // ── Photos the pack's own scenes have been shown as ─────────────

        private HashSet<string> _photos;
        private string _photosFrom;

        /// <summary>Internal marker, underscored like the rest so it stays out
        /// of the pack's public variable surface. An author ticks "Treat as a
        /// Starmaker photo" and nothing else: which photos have been taken is
        /// the runtime's business, not a variable to declare and keep in
        /// step.</summary>
        private const string TakenPhotosName = "__takenPhotos";

        /// <summary>Whether this scene has been shown as a photo in this save,
        /// which is what puts it in the gallery.</summary>
        public bool IsPhotoTaken(string sceneKey)
        {
            SyncPhotos();
            return _photos.Contains(sceneKey ?? "");
        }

        /// <summary>Remember that it has. Written with the next save, like
        /// everything else here.</summary>
        public void TakePhoto(string sceneKey)
        {
            if (string.IsNullOrEmpty(sceneKey)) return;
            SyncPhotos();
            if (!_photos.Add(sceneKey)) return;
            var arr = new JArray();
            foreach (var k in _photos.OrderBy(k => k, StringComparer.Ordinal)) arr.Add(k);
            _photosFrom = arr.ToString(Newtonsoft.Json.Formatting.None);
            _values[TakenPhotosName] = _photosFrom;
        }

        private void SyncPhotos()
        {
            string raw = _values.TryGetValue(TakenPhotosName, out var s) ? s ?? "" : "";
            if (_photos != null && string.Equals(raw, _photosFrom, StringComparison.Ordinal)) return;
            _photos = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                if (raw.Length > 0)
                    foreach (var item in JArray.Parse(raw))
                    {
                        var k = (string)item;
                        if (!string.IsNullOrEmpty(k)) _photos.Add(k);
                    }
            }
            catch (Exception) { }
            _photosFrom = raw;
        }

        private void SyncRevealed()
        {
            string raw = _values.TryGetValue(RevealedTasksName, out var s) ? s ?? "" : "";
            if (_revealed != null && string.Equals(raw, _revealedFrom, StringComparison.Ordinal)) return;
            _revealed = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                if (raw.Length > 0)
                    foreach (var item in JArray.Parse(raw))
                    {
                        var k = (string)item;
                        if (!string.IsNullOrEmpty(k)) _revealed.Add(k);
                    }
            }
            catch (Exception) { }
            _revealedFrom = raw;
        }

        /// <summary>
        /// The game's day count (<c>Core[DaysPassed]</c>) the Daily /
        /// DailyRandom refresh last ran for, or <see cref="DayRefreshKey.Never"/>
        /// on a save that has no record of it: a new pack, a new game, or a save
        /// from before 2.0.0 (which kept only the weekday, <see cref="LastRefreshWeekday"/>).
        /// <para/>
        /// The refresh is edge-triggered off sleeping, and the pack's day
        /// reaches the save the game makes that morning. If it does not - a
        /// crash, a quit during the save flash, or a save the game made before
        /// the pack's day had turned - the file keeps YESTERDAY's values while
        /// the game has moved on a day, and nothing would ever reset them:
        /// loading restores the file verbatim and the next refresh only comes
        /// at the next sleep. Recording the day alongside the values lets a
        /// load notice the gap and close it.
        /// </summary>
        public int LastRefreshDaysPassed => IntOf(DayRefreshKey.DaysPassedName, DayRefreshKey.Never);

        /// <summary>The weekday (1-5) the refresh last ran for, 0 when never: the
        /// only record until 2.0.0, still written for a save taken back to an
        /// older ModForge.</summary>
        public int LastRefreshWeekday => IntOf(DayRefreshKey.WeekdayName, 0);

        /// <summary>Whether the day being played has had its refresh
        /// (<see cref="DayRefreshKey.RefreshedFor"/>).</summary>
        public bool RefreshedFor(int daysPassed, int weekday) =>
            DayRefreshKey.RefreshedFor(LastRefreshDaysPassed, LastRefreshWeekday, daysPassed, weekday);

        private int IntOf(string name, int otherwise) =>
            _values.TryGetValue(name, out var s) &&
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : otherwise;

        /// <summary>Internal seed variable. Underscored so
        /// <see cref="EnumerateNames"/> keeps it out of the public surface —
        /// it's plumbing, not pack state an author or host mod should see.</summary>
        private const string RollSeedName = "__rollSeed";

        /// <summary>
        /// Per-SAVE random seed mixed into every <c>DailyChance</c> roll.
        /// <para/>
        /// Without it the rolls would be a pure function of (pack, condition,
        /// day) — identical for every player and every new game, i.e. a fixed
        /// calendar rather than a random gate. The seed is generated ONCE, the
        /// first time a save has no value for it, and then persists with that
        /// save: so a given playthrough keeps a stable calendar (reloading
        /// can't re-roll it), while a different save — anyone's, in any slot —
        /// gets a completely independent one. It is NOT derived from the slot
        /// number; slot 1 of two different playthroughs seeds differently.
        /// </summary>
        public int RollSeed =>
            _values.TryGetValue(RollSeedName, out var s) &&
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

        /// <summary>Mint a seed when the freshly-bound save doesn't carry one.
        /// Called after the disk load so an existing save's seed always wins.</summary>
        private void EnsureRollSeed(string why = "this save")
        {
            if (RollSeed != 0) return;
            int seed = UnityEngine.Random.Range(int.MinValue, int.MaxValue);
            if (seed == 0) seed = 1;   // 0 is the "unset" sentinel
            _values[RollSeedName] = seed.ToString(CultureInfo.InvariantCulture);
            _log?.LogInfo("[SMSModForge.PackPlugin] " + PackId +
                          ": minted a new DailyChance seed for " + why + " (" + seed +
                          ") — its daily rolls are unique to this playthrough.");
        }

        /// <summary>
        /// The pack starts a new game: no save is loaded, and none ever binds
        /// this session (the game keeps no loaded slot until a save is loaded).
        /// Its seed is minted now - before 2.0.0 a new game played its whole
        /// first session on seed 0, the same daily rolls for every new game,
        /// which changed the first time the save was loaded.
        /// </summary>
        public void BeginNewGame()
        {
            EnsureRollSeed("a new game");
        }

        /// <summary>
        /// Bind the store to a NanoSave slot. Pass <c>-1</c> to detach
        /// (returns the store to its "no slot active" state — used when
        /// the game returns to the main menu).
        /// <para/>
        /// Behaviour on a real slot:
        /// <list type="number">
        ///   <item>Reset every in-memory value to its declared default —
        ///   so values left over from the previous slot don't bleed in.</item>
        ///   <item>Recompute <see cref="SaveFilePath"/> from
        ///   <paramref name="slot"/> using the canonical
        ///   <c>NANOSAVE_xxxx/SMSModForge_&lt;packId&gt;.json</c> layout.</item>
        ///   <item>Load whatever's on disk for the new slot via
        ///   <see cref="LoadFromDisk"/> — missing file = stay at
        ///   defaults, fresh save.</item>
        /// </list>
        /// The caller is responsible for flushing the outgoing slot's
        /// in-memory state via <see cref="SaveToDisk"/> first if any
        /// dirty values should persist across the switch.
        /// </summary>
        public void SetActiveSlot(int slot)
        {
            ActiveSlot = slot;
            if (slot < 1)
            {
                SaveFilePath = null;
                ResetAllToDefaults();
                return;
            }
            SaveFilePath = Path.Combine(_savesRoot,
                                        "NANOSAVE_" + slot.ToString("D4"),
                                        "SMSModForge_" + PackId + ".json");

            // Binding only happens when a save is LOADED - a new game never
            // reports a slot - so whatever the session said about the pack's
            // changes does not apply here: the save's own file decides, and a
            // save without one has never seen them. Tasks revealed in the
            // session go the same way.
            _values[GameChangesSeenName] = "";
            _values[RevealedTasksName] = "[]";
            // What the session recorded of the quests is the new game's; the
            // loaded save's file says what IT saw.
            _values[QuestStepsName] = "{}";
            WrittenBeforeChangeMarks = false;

            // Reset ONLY when there is a file to load.
            //
            // Binding happens the first frame the game reports a valid slot, and
            // on a NEW game that is not frame one — the runtime has been ticking
            // since the scene loaded, so dialogues, rules and level hooks may
            // already have written variables. Resetting here would throw all of
            // that away, and LoadFromDisk can't give it back: with no file it
            // returns immediately, leaving the session at bare defaults.
            //
            // The pre-ModForge SaveManager got this right by construction — its
            // currentSlotCache.Clear() lived inside LoadSaveFile(), so it only
            // ever ran when a slot was actually being loaded, and a fresh slot
            // kept whatever the session had accumulated until the first write.
            //
            // Loading an existing save still scrubs first, which is what makes a
            // slot switch clean: the outgoing slot's values must not survive
            // into the incoming one.
            if (File.Exists(SaveFilePath))
            {
                ResetAllToDefaults();
                LoadFromDisk();
            }
            // After the load, so a save that already has a seed keeps it and
            // only a genuinely fresh save mints one.
            EnsureRollSeed();
        }

        /// <summary>
        /// Reset every variable (persisted and non-persisted alike) to its
        /// declared default. Used during slot switches to scrub the outgoing
        /// slot's state before the new slot's file overlays on top.
        /// Random-mode numeric variables reset to a fresh roll instead of the
        /// bare default (same as the Declare-time seed) — for persisted ones a
        /// following <see cref="LoadFromDisk"/> overlays the saved roll, so a
        /// loaded save keeps its committed value; only a fresh save (no file)
        /// keeps the new roll.
        /// </summary>
        public void ResetAllToDefaults()
        {
            foreach (var d in _decls.Values)
                _values[d.Name] = ResetValueFor(d);
            ForgetDays();
        }

        /// <summary>The value a reset should give a declaration: a fresh roll
        /// for numeric random-refresh variables, the declared default otherwise.</summary>
        private static string ResetValueFor(Declaration d)
        {
            if ((d.Refresh == RefreshMode.DailyRandom || d.Refresh == RefreshMode.LevelRandom) &&
                (d.Type == PackVariableType.Int || d.Type == PackVariableType.Float))
                return RollRandom(d);
            return d.DefaultValue ?? "";
        }

        /// <summary>
        /// Register a variable declaration parsed from the pack manifest.
        /// Resets the value to default unless a persisted value is later
        /// loaded via <see cref="LoadFromDisk"/>. <paramref name="minValue"/>
        /// / <paramref name="maxValue"/> are raw manifest strings — parsed
        /// to numeric bounds here, ignored when blank or unparseable.
        /// <para/>
        /// Variables flagged <see cref="RefreshMode.DailyRandom"/> /
        /// <see cref="RefreshMode.RoomTalkRandom"/> roll their initial
        /// value here too so a brand-new save isn't forced through a
        /// roomtalk-enter cycle to get a sensible value (e.g. roomtalk
        /// gating reads correctly the first time the player visits even
        /// if the level was already active when the dialogue runtime
        /// finished building).
        /// </summary>
        public void Declare(string name, PackVariableType type, string defaultValue, bool persisted,
                            RefreshMode refreshMode = RefreshMode.Never, string scope = null,
                            string minValue = null, string maxValue = null)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var decl = new Declaration
            {
                Name = name,
                Type = type,
                DefaultValue = defaultValue ?? "",
                Persisted = persisted,
                Refresh = refreshMode,
                Scope = scope ?? "",
                Min = ParseBound(minValue),
                Max = ParseBound(maxValue),
            };
            _decls[name] = decl;
            // List variables need a JSON-array literal as their stored
            // form. If the manifest carries a non-array default (or an
            // empty string), substitute the canonical "[]" so GetList /
            // ListAdd / etc. find a parseable seed.
            if (type == PackVariableType.List &&
                (string.IsNullOrEmpty(decl.DefaultValue) || !decl.DefaultValue.TrimStart().StartsWith("[")))
            {
                decl.DefaultValue = "[]";
            }
            _values[name] = decl.DefaultValue;

            // Seed an initial random roll for random modes so the first
            // read returns a sensible number rather than the default.
            if (refreshMode == RefreshMode.DailyRandom ||
                refreshMode == RefreshMode.LevelRandom)
            {
                if (type == PackVariableType.Int || type == PackVariableType.Float)
                {
                    _values[name] = RollRandom(decl);
                    UnityEngine.Debug.Log("[SMSModForge] " + PackId + ": " + refreshMode +
                                          " initial roll — " + name + " = " + _values[name]);
                }
            }
        }

        private static double? ParseBound(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? d : (double?)null;
        }

        /// <summary>
        /// Load the persisted slice of values from disk. Variables that are
        /// not <see cref="Declaration.Persisted"/> are ignored even if
        /// present in the file — they always start at default. No-op when
        /// <see cref="SaveFilePath"/> is null (no active slot) or the
        /// file doesn't exist (fresh save on this slot).
        /// </summary>
        public void LoadFromDisk()
        {
            if (string.IsNullOrEmpty(SaveFilePath)) return;
            if (!File.Exists(SaveFilePath)) return;
            try
            {
                // Whole or from the copy kept beside it: a file a crash left
                // broken is read from its backup (SaveSlotFile).
                string text = SMSModForge.Shared.SaveSlotFile.Read(SaveFilePath, out bool fromBackup, out string problem);
                if (problem != null)
                    _log?.LogWarning("[SMSModForge.PackPlugin] " + PackId + "'s save file: " + problem + ".");
                if (text == null) return;
                var obj = JObject.Parse(text);
                WrittenBeforeChangeMarks = obj[GameChangesSeenName] == null;
                foreach (var prop in obj.Properties())
                {
                    if (!_decls.TryGetValue(prop.Name, out var decl) || !decl.Persisted) continue;
                    _values[prop.Name] = prop.Value?.ToString() ?? "";
                }
                ForgetDays();
            }
            catch (System.Exception ex)
            {
                _log?.LogWarning("[SMSModForge.PackPlugin] Variable save read failed for " + PackId + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Write the persisted slice to the bound slot's file now - only for
        /// another mod that has just changed this pack's values on loading a
        /// save and must not lose them before the next save
        /// (<c>Plugin.FlushPackToDisk</c>). Every save the game makes writes
        /// the packs itself (<c>GameSaves</c>). No-op when no slot is bound.
        /// </summary>
        public void SaveToDisk()
        {
            if (string.IsNullOrEmpty(SaveFilePath)) return;
            GameSaves.Write(SaveFilePath, PersistedJson(), PackId);
        }

        /// <summary>
        /// Resolve the on-disk pack file for an explicit NanoSave slot,
        /// independent of the currently bound <see cref="ActiveSlot"/>. Same
        /// canonical layout <see cref="SetActiveSlot"/> uses.
        /// </summary>
        public string SlotFilePath(int slot)
            => slot < 1 ? null
               : Path.Combine(_savesRoot, "NANOSAVE_" + slot.ToString("D4"), "SMSModForge_" + PackId + ".json");

        /// <summary>The persisted variables as they are now, as a save keeps them.</summary>
        public string PersistedJson()
        {
            WriteDays();
            var obj = new JObject();
            foreach (var kv in _values)
            {
                if (_decls.TryGetValue(kv.Key, out var decl) && decl.Persisted)
                    obj[kv.Key] = kv.Value;
            }
            return obj.ToString(Newtonsoft.Json.Formatting.Indented);
        }

        /// <summary>
        /// Reset every <em>non-persisted</em> variable back to its
        /// declared default. Called on every <c>CoreGameScene</c> entry so
        /// per-session flags start fresh. Non-persisted random-mode numeric
        /// variables re-roll instead (a bare default would leave them
        /// meaningless until the first sleep's refresh).
        /// </summary>
        public void ResetNonPersistedToDefaults()
        {
            foreach (var d in _decls.Values)
                if (!d.Persisted) _values[d.Name] = ResetValueFor(d);
        }

        /// <summary>
        /// Apply the day-change refresh: every <see cref="RefreshMode.Daily"/>
        /// variable resets to its default, and every
        /// <see cref="RefreshMode.DailyRandom"/> variable rolls a fresh
        /// random number within its declared bounds. Called when the pack's
        /// day turns (the morning's "Saved" notice, a load that owes it one,
        /// or a new game's first day) - the generalised form of the host mod's
        /// <c>RefreshDailyVariables</c>. The bool return (true when a refreshed
        /// variable was persisted) is informational only.
        /// </summary>
        /// <param name="daysPassed">The game's day count being refreshed INTO
        /// (<c>Core[DaysPassed]</c>, 0 on a new game's first day), recorded so a
        /// later load can tell whether this ever reached disk.</param>
        /// <param name="weekday">Its weekday (1-5), recorded beside it.</param>
        public bool RefreshOnDayChange(int daysPassed, int weekday)
        {
            bool anyPersisted = false;
            int dailyReset = 0;
            System.Text.StringBuilder changed = null;

            foreach (var d in _decls.Values)
            {
                if (d.Refresh == RefreshMode.Daily)
                {
                    // Report only the ones that actually MOVED. A Daily variable
                    // still holding yesterday's value the morning after is the
                    // signature of this pass not running at all, and telling
                    // "reset it" apart from "it was already default" is the
                    // difference between blaming the refresh and blaming the
                    // rules that repopulate it.
                    _values.TryGetValue(d.Name, out var before);
                    string after = d.DefaultValue ?? "";
                    _values[d.Name] = after;
                    dailyReset++;
                    if (before != after)
                    {
                        changed = changed ?? new System.Text.StringBuilder();
                        if (changed.Length > 0) changed.Append(", ");
                        changed.Append(d.Name).Append(": ").Append(before).Append(" -> ").Append(after);
                    }
                }
                else if (d.Refresh == RefreshMode.DailyRandom)
                {
                    _values[d.Name] = RollRandom(d);
                    _log?.LogInfo("[SMSModForge.PackPlugin] " + PackId + ": DailyRandom re-roll — " +
                                  d.Name + " = " + _values[d.Name]);
                }
                else
                    continue;
                if (d.Persisted) anyPersisted = true;
            }

            // Stamped last, so it is only ever recorded alongside a refresh that
            // actually ran. It rides the same persisted slice as the values it
            // vouches for, so the two can't disagree on disk.
            if (daysPassed > DayRefreshKey.Never)
                _values[DayRefreshKey.DaysPassedName] = daysPassed.ToString(CultureInfo.InvariantCulture);
            if (weekday > 0) _values[DayRefreshKey.WeekdayName] = weekday.ToString(CultureInfo.InvariantCulture);

            _log?.LogInfo("[SMSModForge.PackPlugin] " + PackId + ": daily refresh reset " +
                          dailyReset + " variable(s) for day " + daysPassed + " of the game (weekday " + weekday + ")" +
                          (changed != null ? " — " + changed : " — none had drifted from default"));
            return anyPersisted;
        }

        /// <summary>
        /// Re-roll every <see cref="RefreshMode.LevelRandom"/> variable
        /// whose <see cref="Declaration.Scope"/> matches the given level
        /// token. Called by the plugin's per-frame Tick when the matching
        /// level's GameObject under <c>5_Levels</c> flips from inactive to
        /// active — a generalised "roll a fresh number on entry" pattern.
        /// Watching the level (and not the roomtalk) means every place can use
        /// it; many vanilla levels ship without a roomtalk node.
        /// </summary>
        public void RefreshOnLevelEnter(string scopeToken)
        {
            if (string.IsNullOrEmpty(scopeToken)) return;
            foreach (var d in _decls.Values)
            {
                if (d.Refresh != RefreshMode.LevelRandom) continue;
                if (!string.Equals(d.Scope, scopeToken, StringComparison.Ordinal)) continue;
                _values[d.Name] = RollRandom(d);
                _log?.LogInfo("[SMSModForge.PackPlugin] " + PackId + ": LevelRandom re-roll on " +
                              scopeToken + " — " + d.Name + " = " + _values[d.Name]);
            }
        }

        /// <summary>
        /// Enumerate the distinct level-scope tokens that any
        /// <see cref="RefreshMode.LevelRandom"/> variable in this pack
        /// depends on. The plugin uses this list to know which levels
        /// to poll for inactive→active transitions, so unused scopes never
        /// cost a per-frame check.
        /// </summary>
        public IEnumerable<string> EnumerateLevelScopes()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in _decls.Values)
            {
                if (d.Refresh != RefreshMode.LevelRandom) continue;
                if (string.IsNullOrEmpty(d.Scope)) continue;
                if (seen.Add(d.Scope)) yield return d.Scope;
            }
        }

        /// <summary>
        /// Roll a fresh random value for a numeric variable within its
        /// declared <see cref="Declaration.Min"/>/<see cref="Declaration.Max"/>
        /// bounds, defaulting to 0..100 when unset (the same range the host mod
        /// uses for <c>MyDailyRandom</c>). Int
        /// vars roll inclusive-max via <c>Random.Range(min, max + 1)</c> so
        /// a 0..100 declaration can actually produce 100. Float vars roll
        /// <c>Random.Range(min, max)</c> (max-exclusive, the Unity default).
        /// Non-numeric types fall back to the declared default — random
        /// rolls on bool / string don't make sense, and silently emitting
        /// "0" / "1" would mask an author's mistake.
        /// </summary>
        private static string RollRandom(Declaration d)
        {
            double lo = d.Min ?? 0.0;
            double hi = d.Max ?? 100.0;
            if (hi < lo) hi = lo;

            if (d.Type == PackVariableType.Int)
            {
                int rolled = UnityEngine.Random.Range((int)System.Math.Ceiling(lo),
                                                       (int)System.Math.Floor(hi) + 1);
                return rolled.ToString(CultureInfo.InvariantCulture);
            }
            if (d.Type == PackVariableType.Float)
            {
                float rolled = UnityEngine.Random.Range((float)lo, (float)hi);
                return rolled.ToString(CultureInfo.InvariantCulture);
            }
            return d.DefaultValue ?? "";
        }

        /// <summary>
        /// Clamp a numeric variable's string value to the declared
        /// <see cref="Declaration.Min"/> / <see cref="Declaration.Max"/>
        /// bounds. No-op for non-numeric types, unbounded declarations, or
        /// values that don't parse — the raw string is returned unchanged.
        /// </summary>
        private static string ClampValue(Declaration d, string value)
        {
            if (d.Min == null && d.Max == null) return value;

            if (d.Type == PackVariableType.Int)
            {
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
                    return value;
                if (d.Min.HasValue) i = Math.Max(i, (int)Math.Ceiling(d.Min.Value));
                if (d.Max.HasValue) i = Math.Min(i, (int)Math.Floor(d.Max.Value));
                return i.ToString(CultureInfo.InvariantCulture);
            }
            if (d.Type == PackVariableType.Float)
            {
                if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
                    return value;
                if (d.Min.HasValue) f = Math.Max(f, (float)d.Min.Value);
                if (d.Max.HasValue) f = Math.Min(f, (float)d.Max.Value);
                return f.ToString(CultureInfo.InvariantCulture);
            }
            return value;
        }

        /// <summary>
        /// Read a list-typed variable as a parsed <see cref="List{T}"/>.
        /// Tolerates an empty / malformed backing string by returning
        /// an empty list — list-type variables default to "[]" so the
        /// normal case always parses cleanly.
        /// </summary>
        public List<string> GetList(string name)
        {
            var raw = GetString(name);
            if (string.IsNullOrEmpty(raw)) return new List<string>();

            // The last reading of each list, kept with the text it was read from:
            // conditions read lists every frame, and parsing the same JSON each
            // time was garbage for nothing (1.9.0). The same text reads the same,
            // so it is used only while the text is exactly that; the caller gets
            // a copy of its own, as it always had a new list.
            if (name != null && _listsRead.TryGetValue(name, out var known) && string.Equals(known.Key, raw, StringComparison.Ordinal))
                return new List<string>(known.Value);

            List<string> result;
            try
            {
                var arr = Newtonsoft.Json.Linq.JArray.Parse(raw);
                result = new List<string>(arr.Count);
                foreach (var item in arr)
                {
                    var s = (string)item;
                    if (!string.IsNullOrEmpty(s)) result.Add(s);
                }
            }
            catch
            {
                result = new List<string>();
            }
            if (name != null) _listsRead[name] = new KeyValuePair<string, List<string>>(raw, new List<string>(result));
            return result;
        }

        private readonly Dictionary<string, KeyValuePair<string, List<string>>> _listsRead =
            new Dictionary<string, KeyValuePair<string, List<string>>>(StringComparer.Ordinal);

        /// <summary>
        /// Write a list back as a JSON array literal. Persisted under
        /// the same _values dict the other types use.
        /// </summary>
        public bool SetList(string name, IList<string> items)
        {
            var arr = new Newtonsoft.Json.Linq.JArray();
            if (items != null)
                foreach (var s in items)
                    if (!string.IsNullOrEmpty(s)) arr.Add(s);
            return Set(name, arr.ToString(Newtonsoft.Json.Formatting.None));
        }

        /// <summary>Append a value to a list-typed variable; returns true if persisted.</summary>
        public bool ListAdd(string name, string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            var list = GetList(name);
            list.Add(value);
            return SetList(name, list);
        }

        /// <summary>Remove the first matching value from a list-typed variable.</summary>
        public bool ListRemove(string name, string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            var list = GetList(name);
            int idx = list.IndexOf(value);
            if (idx < 0) return false;
            list.RemoveAt(idx);
            return SetList(name, list);
        }

        /// <summary>Reset a list to empty.</summary>
        public bool ListClear(string name) => SetList(name, new List<string>());

        public bool Exists(string name) => _values.ContainsKey(name);

        /// <summary>
        /// Snapshot of every declared variable name in this store —
        /// the cross-plugin API surfaces this so external code can
        /// browse without holding an internal reference. Returns the
        /// declared names; undeclared keys that landed via untyped
        /// <see cref="Set"/> writes are not enumerated (they're an
        /// authoring escape hatch, not part of the public schema).
        /// </summary>
        /// <summary>Every pack-authored variable name. Runtime-internal
        /// declarations (underscored, e.g. the DailyChance seed) are hidden —
        /// host mods and the debug dumps should only see authored state.</summary>
        public IEnumerable<string> EnumerateNames()
        {
            foreach (var k in _decls.Keys)
                if (!k.StartsWith("__", StringComparison.Ordinal)) yield return k;
        }

        public string GetString(string name)
            => _values.TryGetValue(name, out var v) ? v : (_decls.TryGetValue(name, out var d) ? d.DefaultValue : "");

        public bool GetBool(string name)
        {
            var s = GetString(name);
            return bool.TryParse(s, out var b) && b;
        }

        public int GetInt(string name)
        {
            var s = GetString(name);
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;
        }

        public float GetFloat(string name)
        {
            var s = GetString(name);
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f;
        }

        /// <summary>
        /// Fires whenever any variable's stored value actually changes.
        /// Signature is <c>(name, oldValue, newValue)</c>. Subscribers
        /// see the new value already committed to the store, so a
        /// handler that re-queries the variable through
        /// <see cref="GetString"/> / <see cref="GetBool"/> / etc.
        /// gets the post-change state.
        /// <para/>
        /// Used by <c>Plugin</c> to forward variable changes into a
        /// process-wide event other BepInEx plugins can subscribe to
        /// — the canonical handshake mechanism that replaces the
        /// the host mod "Proxy Variables" GNV mirroring layer.
        /// </summary>
        public event Action<string, string, string> ValueChanged;

        /// <summary>
        /// Centralised value-write path. Stores the new value (after
        /// clamping for numeric types), fires <see cref="ValueChanged"/>
        /// when the stored value differs from what was there before,
        /// and returns whether the variable was persisted (so callers
        /// know if a disk flush is wanted).
        /// </summary>
        private bool ApplyWrite(string name, Declaration d, string newValue)
        {
            string clamped = d != null ? ClampValue(d, newValue ?? "") : (newValue ?? "");
            _values.TryGetValue(name, out var oldValue);
            _values[name] = clamped;
            // Only raise on an actual change — otherwise refresh-daily
            // resets and idempotent SetVariable actions would spam
            // subscribers with no-op notifications.
            if (!string.Equals(oldValue, clamped, StringComparison.Ordinal))
            {
                if (d != null) VariablesChanged.Note(name, GameCalendar.Today.Passed);
                ValueChanged?.Invoke(name, oldValue ?? "", clamped);
            }
            return d != null && d.Persisted;
        }

        /// <summary>
        /// Set a variable's value. Numeric variables with declared bounds
        /// are clamped first. Returns true if the variable was persisted
        /// (so the dispatcher can flush to disk). Returns false for
        /// undeclared or non-persisted names.
        /// </summary>
        public bool Set(string name, string value)
        {
            _decls.TryGetValue(name, out var d);
            return ApplyWrite(name, d, value);
        }

        /// <summary>
        /// Add <paramref name="delta"/> to a numeric variable. No-op for
        /// non-numeric types (logs a warning).
        /// </summary>
        public bool Increment(string name, float delta)
        {
            if (!_decls.TryGetValue(name, out var d))
            {
                _log?.LogWarning("[SMSModForge.PackPlugin] Increment on undeclared variable '" + name + "'");
                return false;
            }
            if (d.Type == PackVariableType.Int)
            {
                int cur = GetInt(name);
                return ApplyWrite(name, d, (cur + (int)delta).ToString(CultureInfo.InvariantCulture));
            }
            if (d.Type == PackVariableType.Float)
            {
                float cur = GetFloat(name);
                return ApplyWrite(name, d, (cur + delta).ToString(CultureInfo.InvariantCulture));
            }
            _log?.LogWarning("[SMSModForge.PackPlugin] Increment on non-numeric variable '" + name + "' type=" + d.Type);
            return false;
        }

        /// <summary>
        /// Change a variable in one of the ways <see cref="Shared.VarChange"/> names: multiply it, give it a random
        /// number, keep it within limits, add to a text (2.0.0). A change its kind cannot take - a sum on a text, or
        /// a number that was not written as one - leaves it alone and says so.
        /// </summary>
        public bool Change(string name, string operation, string value, string valueTo)
        {
            if (!_decls.TryGetValue(name, out var d))
            {
                _log?.LogWarning("[SMSModForge.PackPlugin] Variable change '" + operation + "' on undeclared variable '" + name + "'");
                return false;
            }
            if (operation == Shared.VarChange.AddText)
            {
                if (d.Type == PackVariableType.String) return ApplyWrite(name, d, GetString(name) + value);
                _log?.LogWarning("[SMSModForge.PackPlugin] Adding text to '" + name + "', which holds no text: type=" + d.Type);
                return false;
            }
            if (d.Type != PackVariableType.Int && d.Type != PackVariableType.Float)
            {
                _log?.LogWarning("[SMSModForge.PackPlugin] Variable change '" + operation + "' on non-numeric variable '" + name + "' type=" + d.Type);
                return false;
            }
            bool whole = d.Type == PackVariableType.Int;
            double? to = Shared.VarChange.Number(operation, whole ? GetInt(name) : GetFloat(name), value, valueTo,
                                                 UnityEngine.Random.value);
            if (to == null)
            {
                _log?.LogWarning("[SMSModForge.PackPlugin] Variable change '" + operation + "' on '" + name + "': '" + value
                                 + "'" + (Shared.VarChange.TakesRange(operation) ? " to '" + valueTo + "'" : "") + " is no number.");
                return false;
            }
            return ApplyWrite(name, d, whole
                ? ((long)Shared.VarChange.Whole(to.Value)).ToString(CultureInfo.InvariantCulture)
                : ((float)to.Value).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>A variable's value as its own kind - true or false, a number, or text - for a comparison that
        /// goes by what it holds (<see cref="Shared.VarCompare"/>).</summary>
        public object Value(string name)
        {
            if (!_decls.TryGetValue(name, out var d)) return GetString(name);
            switch (d.Type)
            {
                case PackVariableType.Bool: return GetBool(name);
                case PackVariableType.Int: return GetInt(name);
                case PackVariableType.Float: return GetFloat(name);
                default: return GetString(name);
            }
        }

        /// <summary>A variable's number: its own, or the one written in a text. False when there is none.</summary>
        public bool TryNumber(string name, out double number)
        {
            if (_decls.TryGetValue(name, out var d))
            {
                if (d.Type == PackVariableType.Int) { number = GetInt(name); return true; }
                if (d.Type == PackVariableType.Float) { number = GetFloat(name); return true; }
            }
            return Shared.VarChange.Read(GetString(name), out number);
        }

        /// <summary>
        /// Best-effort string-to-comparable coercion, used by the condition
        /// evaluator for equality and ordering checks. Numeric types are
        /// compared as floats; bools as booleans; strings as ordinal.
        /// </summary>
        public int Compare(string name, string against)
        {
            if (!_decls.TryGetValue(name, out var d)) return string.CompareOrdinal(GetString(name), against);
            switch (d.Type)
            {
                case PackVariableType.Bool:
                    bool.TryParse(against, out var bAgainst);
                    return GetBool(name).CompareTo(bAgainst);
                case PackVariableType.Int:
                    // Read as any number: "more than 2.5" on a whole-number variable read as "more than 0" until 2.0.0.
                    double.TryParse(against, NumberStyles.Float, CultureInfo.InvariantCulture, out var iAgainst);
                    return ((double)GetInt(name)).CompareTo(iAgainst);
                case PackVariableType.Float:
                    float.TryParse(against, NumberStyles.Float, CultureInfo.InvariantCulture, out var fAgainst);
                    return GetFloat(name).CompareTo(fAgainst);
                default:
                    return string.CompareOrdinal(GetString(name), against);
            }
        }
    }
}
