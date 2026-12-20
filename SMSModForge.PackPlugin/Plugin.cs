using BepInEx;
using GameCreator.Runtime.Dialogue;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// Entry point. The plugin gates all real work on the <c>CoreGameScene</c>
    /// being loaded and the bust prototype (<c>Anna_YellowSexy</c> under
    /// <c>2_Bust_Manager</c>) being present. It does not depend on
    /// <c>the host mod</c>: every vanilla GameObject it needs is found
    /// directly through <see cref="GameObject.Find"/> or transform traversal.
    /// <para/>
    /// Authored content (<c>modpack.json</c> per folder) lives under
    /// <c>BepInEx/plugins/SMSModForge/ModPacks/&lt;packId&gt;/</c>. Each pack
    /// can carry busts (<c>characters</c>), custom levels (<c>places</c>),
    /// vanilla-level navigator extensions, dialogues, actors and variables —
    /// matching the schema written by the SMSModForge WPF editor.
    /// </summary>
    [BepInPlugin(pluginGuid, pluginName, pluginVersion)]
    // Loaded after XUnity.AutoTranslator when it is installed, so its settings
    // are there to be read before ModForge chooses its language (XUnityLink).
    [BepInDependency(SMSModForge.Shared.XUnityLanguage.PluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string pluginGuid = "treboy.starmakerstory.smsmodforge.packplugin";
        public const string pluginName = "SMSModForge Pack Plugin";
        // Matches the editor, and now literally: one constant compiled into
        // both. A pack records the ModForge that wrote it and this runtime
        // judges whether it can honour that, so two copies of the number would
        // make every one of those judgements wrong at once.
        public const string pluginVersion = SMSModForge.Shared.ForgeVersion.Current;

#if DEBUG
        /// <summary>
        /// Compiled in only by a Debug build, so its presence in a DLL is proof
        /// that DLL is one.
        /// <para/>
        /// A string rather than a flag because the check that matters runs
        /// against a packaged file rather than against loaded code: see
        /// <c>ReleaseReadinessTests</c>, which reads the bytes.
        /// </summary>
        public const string DebugBuildMarker = "SMSMODFORGE_PLUGIN_DEBUG_BUILD";
#endif

        public static bool loaded;
        public static Scene currentScene;
        public static Plugin Instance { get; private set; }

        /// <summary>
        /// One dispatcher per pack, kept around so per-frame ticks can run
        /// independently. Cleaned up on every scene transition.
        /// </summary>
        private static readonly List<DialogueDispatcher> _dispatchers = new List<DialogueDispatcher>();

        /// <summary>A pack's dialogue dispatcher, or null for a pack with no
        /// dialogues - what the PlayDialogue action asks to play through.</summary>
        internal static DialogueDispatcher DispatcherOf(string packId)
        {
            foreach (var d in _dispatchers)
                if (string.Equals(d.PackId, packId, System.StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

#if DEBUG
        /// <summary>The packs' dialogue dispatchers, for the test bridge.</summary>
        internal static IReadOnlyList<DialogueDispatcher> Dispatchers => _dispatchers;
#endif

#if DEBUG
        /// <summary>Latched true if the legacy Input manager throws (Input System-only builds).</summary>
        private static bool _conditionDebugKeyBroken;
#endif
        private static readonly List<PackContext> _contexts = new List<PackContext>();

        /// <summary>Loaded pack contexts, for the saves that follow the game's
        /// (<see cref="GameSaves"/>) to write each pack's store.</summary>
        internal static IReadOnlyList<PackContext> LoadedContexts => _contexts;

        /// <summary>
        /// Resolve a loaded pack's variable store by packId, or null when
        /// the pack isn't loaded (or contexts haven't been built yet —
        /// they land in Pass 3, after navigator wiring). Used by
        /// <see cref="NavigatorRuntime"/>'s per-frame condition checks.
        /// </summary>
        internal static PackVariableStore TryGetPackVars(string packId)
        {
            for (int i = 0; i < _contexts.Count; i++)
                if (_contexts[i].PackId == packId) return _contexts[i].Vars;
            return null;
        }

        /// <summary>A pack's characters, for what a <c>{name:key}</c> in its
        /// text names, or null for a pack not loaded.</summary>
        internal static ActorRegistry TryGetPackActors(string packId)
        {
            for (int i = 0; i < _contexts.Count; i++)
                if (_contexts[i].PackId == packId) return _contexts[i].Actors;
            return null;
        }

        /// <summary>
        /// Cached DialogueSkin from a vanilla dialogue, reused across all
        /// pack-built dialogues. We harvest it once per CoreGameScene
        /// because shipping a DialogueSkin asset would require an asset
        /// bundle, which the pack format intentionally doesn't ship.
        /// </summary>
        private static DialogueSkin _sharedSkin;

        /// <summary>
        /// Sleep turnover gate, mirroring the host mod's SaveManager. The
        /// vanilla game saves at the END of the post-sleep sequence, not when
        /// the <c>Day</c> number ticks over (that happens earlier, before the
        /// after-sleep events and the save). The post-sleep
        /// <c>AfterSleepEvents</c> canvas runs first, then the <c>Saved</c>
        /// notice flashes as the slot is written. We latch once
        /// <see cref="_afterSleepEvents"/> goes active, then turn the packs' day
        /// the moment <see cref="_savedUI"/> appears — requiring the latch first
        /// is what tells the morning's save from one made from the menu (which
        /// shows the notice with no after-sleep sequence). The save itself is
        /// followed by <see cref="GameSaves"/>.
        /// <para/>
        /// The morning's save gets the packs two frames after the turn, because
        /// the host mod's own after-sleep turnover (list rebuilds, counters, …)
        /// writes pack variables — through <c>ModForgeBridge</c> into this very
        /// store — during the sequence, as do the OnDayChange rules armed at
        /// turnover. Two FRAMES later rather than when the Saved UI goes away:
        /// that UI stands for about two seconds, all of it time the player
        /// could quit with those last values unwritten, and it may be dismissed
        /// by a parent going inactive, in which case a falling-edge test never
        /// fires at all.
        /// <para/>
        /// Both objects are resolved lazily, cached per CoreGameScene, and read
        /// through <c>activeInHierarchy</c> — whether a panel is on screen is a
        /// question about its whole ancestor chain, not its own flag.
        /// </summary>
        private static GameObject _afterSleepEvents;
        private static GameObject _savedUI;
        private static bool _afterSleepProc;

        /// <summary>
        /// <c>DaysPassed</c> as of the last turnover, so one runs per in-game
        /// day rather than once per detected edge.
        /// <para/>
        /// A plain "already done" flag was cleared on the Saved UI going
        /// inactive, which is not something that can be relied on: the game is
        /// free to hide that UI by switching off a PARENT, leaving the object
        /// itself active, and then the flag never cleared and every later sleep
        /// in the session silently did nothing — no refresh, no commit, no
        /// OnDayChange rules. Keyed on the day, the gate cannot wedge: a new day
        /// is always allowed exactly one turnover however the UI behaved.
        /// </summary>
        private static int _turnoverDaysPassed = -1;

        /// <summary>
        /// Frame on which the morning's save gets the packs, or <c>-1</c> when
        /// none is pending. See <see cref="SecondCommitFrames"/>.
        /// </summary>
        private static int _pendingCommitFrame = -1;

        /// <summary>
        /// Frames to wait after the turnover before writing the morning's save.
        /// <para/>
        /// Counted in FRAMES rather than seconds because the thing being waited
        /// for is other components' <c>Update</c> running, which is a frame
        /// event; a wall-clock delay only approximates it, and approximates it
        /// worst on a slow machine, where it matters most.
        /// <para/>
        /// Two is enough, and it is enough for a checkable reason. Everything
        /// that writes into this store after our turnover does so within one
        /// frame of it:
        /// <list type="bullet">
        ///   <item>The host mod's whole after-sleep turnover is synchronous, in
        ///   the same frame the Saved UI appears: it writes
        ///   <c>GiftShop_BuildCounter</c>, <c>HarborHome_Slept</c> and
        ///   <c>HarborHome_SleepCD</c> straight through ModForgeBridge, with no
        ///   coroutine or Invoke anywhere in the block. It needs a frame at all
        ///   only because the order of two MonoBehaviours' Update within one
        ///   frame is not defined, so its writes may land after ours.</item>
        ///   <item>Our own OnDayChange rules are armed at the turnover and fire
        ///   from the next Tick, one frame later.</item>
        /// </list>
        /// Nothing on the host side defers a pack write past that frame. Its
        /// schedule simulation — which once did, and was the reason this wait
        /// was ever measured in seconds — is pack-owned now; the plugin's
        /// <c>Schedule</c> is a load-order latch that writes nothing.
        /// <para/>
        /// Anything that writes later than this is not sleep turnover; it is
        /// ordinary play, which the game's next save keeps, as it keeps the
        /// game's own.
        /// </summary>
        private const int SecondCommitFrames = 2;

        /// <summary>
        /// The weekday (<c>Core[Day]</c>) as read at this sleep's turnover.
        /// <c>-1</c> when no turnover is in flight.
        /// </summary>
        private static int _sleepDay = -1;

        /// <summary>One-shot latch for <see cref="TickDailyCatchUp"/>, so the
        /// load-time reconciliation runs once per CoreGameScene.</summary>
        private static bool _dailyCatchUpDone;

        /// <summary>
        /// This scene is a new game: no save was loaded into it, and none will
        /// bind (the game keeps no loaded slot until a save is loaded; its new
        /// game's first save is made on the title scene). Its first day is
        /// caught up like a loaded save's - before 2.0.0 it never was, and every
        /// pack's rules and quests waited until the player first slept
        /// (measured 2026-12-10: "game is on day 1 but the pack last refreshed
        /// for day 0 - holding integration rules").
        /// </summary>
        private static bool _newGameSession;

        /// <summary>
        /// True once the vanilla calendar has stopped moving this scene — see
        /// <see cref="VanillaDaySettled"/>.
        /// </summary>
        private static bool _vanillaVarsReady;

        // Settle tracking for VanillaDaySettled.
        private static int _settleHash;
        private static int _settleCount = -1;
        private static int _settleFrames;

        /// <summary>
        /// Frames the vanilla calendar must hold still before we believe it.
        /// Half a second at 60fps — long enough to cover the gap between the
        /// save slot binding and the game restoring its globals, short enough
        /// that nothing waiting on it is perceptibly late.
        /// </summary>
        private const int DaySettleFrames = 30;

        /// <summary>Packs whose rules are currently held waiting for a daily
        /// refresh. Membership, not a timestamp: the hold ends on an event, not
        /// after a duration — so this exists only to keep the enter/leave notices
        /// to one line each instead of one per frame.</summary>
        private static readonly HashSet<string> _refreshHeld = new HashSet<string>();

        /// <summary>
        /// True while the vanilla calendar has moved to a day this pack has not
        /// yet refreshed for — the rules must not tick until it has.
        /// <para/>
        /// The day flips the moment the player picks Sleep, but the new day does
        /// not BEGIN there: the profit summary, the morning-action choice and the
        /// morning action itself (a dialogue, a minigame — unbounded) all run
        /// first, and gameplay only unlocks when the Saved UI appears. That is
        /// where the refresh belongs, and where <see cref="TickSleepAutosave"/>
        /// does it.
        /// <para/>
        /// Which leaves the gap. Rules would otherwise tick right through it,
        /// seeing the NEW day's date alongside YESTERDAY's Daily variables. An
        /// OnRisingEdge rule that fires on that half-updated world spends its
        /// edge on it, and the refresh then wipes what it wrote — and because
        /// <c>TickOne</c> only re-fires when the SELECTED BRANCH CHANGES, the
        /// same branch winning again afterwards is not a change, so the rule
        /// stays silent for the rest of the day. That is how a schedule could
        /// report "DailyChance … PASS" and still leave the character where she
        /// was. Reloading fixed it only because a fresh registry has no
        /// last-selected branch to match against.
        /// <para/>
        /// So the rules wait. Nothing they do is wanted during the morning
        /// sequence anyway — placing a character for a day that has not started
        /// is the very thing that went wrong.
        /// <para/>
        /// Deliberately NOT time-limited. An earlier version gave up after a
        /// grace period and resumed the rules without the refresh, which is
        /// precisely the corruption above; and no duration can work, because the
        /// window is as long as the player's morning takes. The hold is released
        /// by an event — the turnover, or the load-time catch-up — and the only
        /// escape is structural: if the turnover's gate objects do not exist in
        /// this build we could never be released, so we do not hold on them.
        /// </summary>
        private bool DailyRefreshPending(PackContext c, int daysPassed, int weekday)
        {
            // A weekday <= 0 means the calendar isn't readable — that is
            // VanillaDaySettled's problem, not this one, and holding on it would
            // freeze the pack for a reason this gate can't fix. (The day count
            // can't say so: 0 is a new game's first day.)
            if (c?.Vars == null || weekday <= 0 || c.Vars.RefreshedFor(daysPassed, weekday))
            {
                if (c != null && _refreshHeld.Remove(c.PackId))
                    Logger.LogInfo("[SMSModForge.PackPlugin] " + c.PackId +
                                   ": daily refresh done for day " + daysPassed + " of the game — integration rules resumed.");
                return false;
            }

            // Can't watch for a turnover we can't find — refresh here instead of
            // waiting forever. Not a timeout: this is decided by whether the
            // objects exist, so it either never applies or applies immediately.
            //
            // Gated on the catch-up having run, because those objects are also
            // unresolved for the first frames of a scene, and a load owing a
            // refresh must get it from TickDailyCatchUp — which alone waits for
            // the save slot to bind, and so refreshes the right pack's store.
            // Without this the fallback would win that race and refresh against
            // whatever was loaded before the slot was known.
            if (!SleepTurnoverDetectable && _dailyCatchUpDone)
            {
                EnsureDayRefreshed(c, daysPassed, weekday, "no sleep turnover to wait for");
                return false;
            }

            if (_refreshHeld.Add(c.PackId))
                Logger.LogInfo("[SMSModForge.PackPlugin] " + c.PackId + ": game is on day " + daysPassed +
                               " of the game but the pack last refreshed for " + LastRefreshText(c) +
                               " — holding integration rules until the sleep turnover refreshes them.");
            return true;
        }

        /// <summary>The day a pack's refresh last ran for, for the log: a save
        /// from before 2.0.0 has only its weekday.</summary>
        private static string LastRefreshText(PackContext c) =>
            c.Vars.LastRefreshDaysPassed > Shared.DayRefreshKey.Never
                ? "day " + c.Vars.LastRefreshDaysPassed + " of the game"
                : c.Vars.LastRefreshWeekday > 0 ? "weekday " + c.Vars.LastRefreshWeekday + " (a save from before 2.0.0)" : "no day yet";

        /// <summary>Whether <see cref="TickSleepAutosave"/> has resolved the two
        /// objects its turnover is keyed on. False means no turnover will ever be
        /// observed, so nothing may block on one.</summary>
        private bool SleepTurnoverDetectable => _afterSleepEvents != null && _savedUI != null;

        /// <summary>
        /// Run the day-change refresh for <paramref name="day"/> unless it has
        /// already run for that day; returns whether it did anything.
        /// <para/>
        /// Idempotence is the point. Three paths want the day refreshed — the
        /// sleep turnover (the normal one), the load-time catch-up, and the
        /// unwatchable-turnover fallback — and whichever arrives first is the one
        /// that counts. A second refresh for the same day is not harmless: it
        /// resets every Daily variable again, discarding both what the schedules
        /// placed and anything written since.
        /// <para/>
        /// <see cref="PackVariableStore.LastRefreshDaysPassed"/> is what makes that
        /// work, and it is persisted, so the guarantee survives a quit: reloading
        /// a save whose refresh already ran does not run it again, while one that
        /// never got its refresh committed still catches up. See
        /// <see cref="TickDailyCatchUp"/>.
        /// <para/>
        /// Keyed on the game's count of days, not the weekday (2.0.0,
        /// <see cref="Shared.DayRefreshKey"/>): the weekday comes round every
        /// five days, and a pack whose day had not turned for a while took the
        /// same weekday a week on for a day already turned.
        /// </summary>
        private bool EnsureDayRefreshed(PackContext c, int daysPassed, int weekday, string reason)
        {
            if (c?.Vars == null || weekday <= 0 || c.Vars.RefreshedFor(daysPassed, weekday)) return false;

            Logger.LogInfo("[SMSModForge.PackPlugin] " + c.PackId + ": daily refresh for day " + daysPassed +
                           " of the game, weekday " + weekday + " (last was " + LastRefreshText(c) + ", via " + reason + ").");
            c.Vars.RefreshOnDayChange(daysPassed, weekday);      // Daily / DailyRandom refresh policies
            // Let OnDayChange integration rules know an event happened. On the
            // turnover path this runs earlier in the same frame than the rules
            // loop, so they fire while the Saved UI is still up — a schedule has
            // repopulated before the player can reach the world map.
            c.UpdateRules?.ArmOneShots(UpdateRulesRegistry.TriggerMode.OnDayChange);
            // Report the new day's DailyChance outcomes. Nothing is rolled here:
            // the values are derived, so this just prints what every DailyChance
            // condition will evaluate to today.
            LogDailyChances(c);
            return true;
        }

        /// <summary>
        /// Whether the vanilla globals can be trusted yet.
        /// <para/>
        /// A pack's own store loads from ModForge's file, which is ready before
        /// the game has restored its GC2 globals. In that window they read their
        /// UNINITIALISED values, and — this is the trap — those look perfectly
        /// plausible: a real load was observed reporting <c>Day = 1</c> (Monday)
        /// and <c>DaysPassed = 0</c> when the save was actually Thursday, day
        /// 193. Anything that samples once and commits gets it wrong:
        /// <list type="bullet">
        ///   <item><see cref="TickDailyCatchUp"/> concluded the day had changed
        ///   and ran a daily refresh, wiping a whole day's schedule state.</item>
        ///   <item>Integration rules fired their edges against Monday. A rule
        ///   guarded by a NEGATED day test ("not Thursday") passes happily on
        ///   Monday, and an OnRisingEdge action that lands has spent its edge —
        ///   nothing takes it back when the real day shows up.</item>
        /// </list>
        /// So the test can't be "is this value plausible" — 1 and 0 both are —
        /// it has to be "has the state stopped changing". And it watches EVERY
        /// global, not the two the calendar happens to live in: the restore
        /// writes them as a batch, so any variable still moving means the batch
        /// is still landing, and a pack condition may read any of them. Watching
        /// only the day would also miss the case where the day's saved value
        /// equals its uninitialised one.
        /// <para/>
        /// Latched once settled, so legitimate later changes (the player sleeps,
        /// a dialogue writes a global) don't re-gate anything — and the
        /// whole-set walk stops after the handful of frames it takes. That latch
        /// is also why <see cref="EnsureDayRefreshed"/> can trust a mid-session
        /// day flip immediately: the batch-restore hazard is a load-time one,
        /// and sleeping writes the calendar deliberately, one value at a time.
        /// </summary>
        private bool VanillaDaySettled()
        {
            if (_vanillaVarsReady) return true;

            GameVariableBridge.StateFingerprint(out int hash, out int count);
            // Nothing readable yet is not "settled at zero" — it's not ready.
            if (count == 0) { _settleFrames = 0; _settleCount = -1; return false; }

            if (hash != _settleHash || count != _settleCount)
            {
                _settleHash = hash;
                _settleCount = count;
                _settleFrames = 0;
                return false;
            }
            if (++_settleFrames < DaySettleFrames) return false;

            _vanillaVarsReady = true;
            Logger.LogInfo("[SMSModForge.PackPlugin] Vanilla globals settled (" + count +
                           " variables, day-of-week " + (int)GameVariableBridge.GetNumber("Day") +
                           ", days passed " + (int)GameVariableBridge.GetNumber("DaysPassed") +
                           ") — running catch-up and integration rules now.");
            return true;
        }

        /// <summary>
        /// Frames between a loaded save settling and the quest repair looking at
        /// it. The settle gate watches the game's variables; the journal is read
        /// in the same load, and a second's grace costs nothing against a check
        /// that only ever runs once.
        /// </summary>
        private const int RepairWaitFrames = 60;
        private static int _repairWait = RepairWaitFrames;

        /// <summary>
        /// The NanoSave slot the pack stores are bound to, or <c>-1</c> before
        /// binding. Set ONCE per CoreGameScene the first frame the slot reads
        /// valid (see <see cref="TickSaveSlot"/>); reset to <c>-1</c> in
        /// <see cref="OnSceneLoaded"/>. We do not rebind on later mid-scene
        /// changes — mirroring the host mod, which reads the slot once on load.
        /// </summary>
        private static int _lastSeenSlot = -1;

        /// <summary>Whether this session plays a loaded save, rather than a game just begun.</summary>
        internal static bool SaveBound { get { return _lastSeenSlot > 0; } }

        /// <summary>
        /// Active-state snapshot for every level token any pack's
        /// <c>LevelRandom</c> variable depends on. Built lazily on the
        /// first post-load Tick from each pack's
        /// <see cref="PackVariableStore.EnumerateLevelScopes"/>. The
        /// transition detector lives in
        /// <see cref="TickLevelRefresh"/> and only fires the per-pack
        /// re-roll on an inactive→active edge.
        /// <para/>
        /// One watch entry exists per (packId, token) pair rather than
        /// per token — <c>place:&lt;key&gt;</c> tokens resolve through
        /// <see cref="PlaceRegistry"/> with the declaring pack's id, so
        /// two packs that happen to share a place key wouldn't address
        /// the same level GameObject.
        /// </summary>
        private sealed class LevelScopeWatch
        {
            public PackContext OwnerPack;
            public string Token;
            public GameObject Target;  // resolved once; null if the token never resolves
            public bool WasActive;     // last-frame active state, used for edge detection
        }
        private static readonly List<LevelScopeWatch> _levelWatches = new List<LevelScopeWatch>();
        private static bool _levelWatchesBuilt;

        // ── Cross-plugin pack-variable API ────────────────────────────
        //
        // Other BepInEx plugins (gift UI bridge, schedule bridge,
        // anything that needs to read or react to pack state) talk to
        // ModForge through these methods. The shape mirrors
        // the host mod's SaveManager + Proxy Variables but reads
        // straight from the in-memory PackVariableStore — no
        // GlobalNameVariables asset, no asset bundle dependency.
        //
        // Read methods return the supplied default when the variable
        // doesn't exist or its declared type doesn't parse. Write
        // methods return true when the variable existed and was
        // written, false otherwise (so a caller can detect typos).
        // Subscribers to OnPackVariableChanged see ALL changes for
        // every loaded pack and filter by packId / name themselves.

        /// <summary>
        /// Raised every time a pack variable's stored value actually
        /// changes. Signature: <c>(packId, name, oldValue, newValue)</c>.
        /// Subscribers can query the new value via the typed Get*
        /// methods — by the time the event fires, the value is
        /// already committed.
        /// </summary>
        public static event System.Action<string, string, string, string> OnPackVariableChanged;

        /// <summary>Returns the pack ids currently loaded.</summary>
        public IEnumerable<string> GetLoadedPackIds()
        {
            for (int i = 0; i < _contexts.Count; i++) yield return _contexts[i].PackId;
        }

        /// <summary>True when the named pack is currently loaded.</summary>
        public bool HasPack(string packId)
            => FindContext(packId) != null;

        /// <summary>
        /// The NanoSave slot the named pack's store is currently bound to, or
        /// <c>-1</c> when the pack is unloaded or hasn't bound a slot yet.
        /// Callers (e.g. the host mod's one-time legacy import) wait on this so
        /// they only write after the slot's file has been loaded — a write
        /// before binding would be wiped by the bind's reset-then-load.
        /// </summary>
        public int GetPackActiveSlot(string packId)
        {
            var ctx = FindContext(packId);
            return ctx?.Vars != null ? ctx.Vars.ActiveSlot : -1;
        }

        /// <summary>
        /// Force an immediate write of the named pack's current in-memory state
        /// to its bound slot file. Used by the host mod's one-time legacy import
        /// so migrated values are persisted at once rather than waiting for the
        /// game's next save (otherwise a load-then-quit would lose them, with
        /// the legacy file already renamed). Returns true when a write happened.
        /// </summary>
        public bool FlushPackToDisk(string packId)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null || ctx.Vars.ActiveSlot < 1) return false;
            ctx.Vars.SaveToDisk();
            return true;
        }

        /// <summary>True when the named variable is declared in the named pack.</summary>
        public bool HasPackVariable(string packId, string name)
        {
            var ctx = FindContext(packId);
            return ctx?.Vars != null && ctx.Vars.Exists(name);
        }

        /// <summary>
        /// Enumerate every declared variable name in the named pack.
        /// Useful for diagnostic UIs and the gift-UI bridge that needs
        /// to know which variables exist before subscribing.
        /// </summary>
        public IEnumerable<string> EnumeratePackVariables(string packId)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null) yield break;
            foreach (var n in ctx.Vars.EnumerateNames()) yield return n;
        }

        public string GetPackVariableString(string packId, string name, string defaultValue = "")
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null || !ctx.Vars.Exists(name)) return defaultValue;
            return ctx.Vars.GetString(name);
        }

        public bool GetPackVariableBool(string packId, string name, bool defaultValue = false)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null || !ctx.Vars.Exists(name)) return defaultValue;
            return ctx.Vars.GetBool(name);
        }

        public int GetPackVariableInt(string packId, string name, int defaultValue = 0)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null || !ctx.Vars.Exists(name)) return defaultValue;
            return ctx.Vars.GetInt(name);
        }

        public float GetPackVariableFloat(string packId, string name, float defaultValue = 0f)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null || !ctx.Vars.Exists(name)) return defaultValue;
            return ctx.Vars.GetFloat(name);
        }

        public IReadOnlyList<string> GetPackVariableList(string packId, string name)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null || !ctx.Vars.Exists(name))
                return System.Array.Empty<string>();
            return ctx.Vars.GetList(name);
        }

        /// <summary>
        /// Write a string value through the pack store. Returns true
        /// if the pack was found (the variable doesn't need to be
        /// pre-declared — undeclared writes still land in the
        /// in-memory dict, just without clamping or persistence).
        /// </summary>
        public bool SetPackVariable(string packId, string name, string value)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null) return false;
            ctx.Vars.Set(name, value);
            return true;
        }

        public bool SetPackVariableBool(string packId, string name, bool value)
            => SetPackVariable(packId, name, value ? "true" : "false");

        public bool SetPackVariableInt(string packId, string name, int value)
            => SetPackVariable(packId, name, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        public bool SetPackVariableFloat(string packId, string name, float value)
            => SetPackVariable(packId, name, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>
        /// Append a value to a List-typed variable. Convenience
        /// wrapper around <see cref="PackVariableStore.ListAdd"/> so
        /// external plugins don't have to know the JSON-array storage
        /// format.
        /// </summary>
        public bool AddToPackList(string packId, string name, string value)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null) return false;
            ctx.Vars.ListAdd(name, value);
            return true;
        }

        public bool RemoveFromPackList(string packId, string name, string value)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null) return false;
            ctx.Vars.ListRemove(name, value);
            return true;
        }

        public bool ClearPackList(string packId, string name)
        {
            var ctx = FindContext(packId);
            if (ctx?.Vars == null) return false;
            ctx.Vars.ListClear(name);
            return true;
        }

        /// <summary>The version of a pack that runs, empty when it says none, or null when no such pack runs. However its
        /// id's letters are written: the save's checks and the Mods folder take them so too.</summary>
        internal static string VersionOf(string packId)
        {
            for (int i = 0; i < _contexts.Count; i++)
                if (string.Equals(_contexts[i].PackId, packId, System.StringComparison.OrdinalIgnoreCase))
                    return (string)_contexts[i].Pack?.Root?["version"] ?? "";
            return null;
        }

        /// <summary>The loaded context for a pack id, or null. Internal because
        /// the condition evaluator resolves Scene-category targets against the
        /// authoring pack's own registry — two packs may both define a "kiss01".</summary>
        internal static PackContext FindContext(string packId)
        {
            if (string.IsNullOrEmpty(packId)) return null;
            for (int i = 0; i < _contexts.Count; i++)
                if (string.Equals(_contexts[i].PackId, packId, System.StringComparison.Ordinal))
                    return _contexts[i];
            return null;
        }

        // ── End cross-plugin API ──────────────────────────────────────

        /// <summary>Root for all SMSModForge plugin data, next to the DLL.</summary>
        public static string DataRoot
        {
            get
            {
                string exePath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                return Path.Combine(exePath, "SMSModForge");
            }
        }

        /// <summary>
        /// The old home for packs: <c>ModPacks</c> beside the plugin DLL.
        /// <para/>
        /// Still read, and always will be - people have packs installed here
        /// and an update that stopped seeing them would look like the packs
        /// had broken. It is simply no longer the one anybody is told about.
        /// </summary>
        public static string PacksRoot => Path.Combine(DataRoot, "ModPacks");

        /// <summary>
        /// Where packs live now: a <c>Mods</c> folder in the game's own folder,
        /// beside the executable.
        /// <para/>
        /// The old location was four levels down inside BepInEx and invented by
        /// us, which is a lot to ask of somebody who just wants to install a
        /// mod - and getting it wrong produces a game that starts perfectly and
        /// simply does not have the pack in it, which is the hardest kind of
        /// failure to diagnose. One folder at the top means an install is a
        /// drag and a drop.
        /// </summary>
        public static string ModsRoot
            => Path.Combine(Paths.GameRootPath, SMSModForge.Shared.ModsFolder.Name);

        /// <summary>
        /// Every pack file on disk, in the order a duplicate is resolved:
        /// <see cref="ModsRoot"/> first, then <see cref="PacksRoot"/>.
        /// <para/>
        /// Both are read so that nobody's existing install breaks, and the new
        /// one wins so that moving a pack there takes effect even if the old
        /// copy was left behind.
        /// </summary>
        internal static List<string> PackFiles()
        {
            var found = new List<string>();
            foreach (string root in new[] { ModsRoot, PacksRoot })
            {
                try
                {
                    if (!Directory.Exists(root)) continue;
                    found.AddRange(Directory.GetFiles(root, "*" + PackArchive.FileExtension));
                }
                catch (System.Exception ex)
                {
                    Log?.LogWarning("[SMSModForge.PackPlugin] Could not read " + root + ": " + ex.Message);
                }
            }
            return found;
        }

        /// <summary>Both roots, for a message that has to name where it looked.</summary>
        internal static string WhereWeLooked => ModsRoot + " or " + PacksRoot;

        /// <summary>
        /// The packs' old folder (<see cref="PacksRoot"/>) emptied into <see cref="ModsRoot"/> and removed, at the
        /// game's start before anything else (after 1.10.1; see <see cref="SMSModForge.Shared.OldPacksFolder"/>):
        /// an empty one just goes; a pack in both folders keeps the copy written last. What cannot be moved stays,
        /// is still read from there, and is tried again at the next start.
        /// </summary>
        private void EmptyOldPacksFolder()
        {
            try
            {
                var outcome = SMSModForge.Shared.OldPacksFolder.Empty(PacksRoot, ModsRoot, PackIdIn);
                if (!outcome.WasThere) return;
                const string tag = "[SMSModForge.PackPlugin] ";
                foreach (string name in outcome.Moved)
                    Logger.LogInfo(tag + "Moved '" + name + "' from the old packs folder into " + ModsRoot + ".");
                foreach (string name in outcome.ReplacedInMods)
                    Logger.LogInfo(tag + "'" + name + "' in " + ModsRoot + " was an older copy of a pack in the old packs folder: replaced by it.");
                foreach (string name in outcome.OlderLeftBehind)
                    Logger.LogInfo(tag + "'" + name + "' in the old packs folder was an older copy of one in " + ModsRoot + ": deleted.");
                foreach (string failed in outcome.Failed)
                    Logger.LogWarning(tag + "Could not empty the old packs folder: " + failed + " (tried again at the next start).");
                if (outcome.Removed)
                    Logger.LogInfo(tag + "Removed the old packs folder " + PacksRoot + ": packs go in " + ModsRoot + ".");
            }
            catch (System.Exception ex)
            {
                Logger.LogWarning("[SMSModForge.PackPlugin] Could not empty the old packs folder " + PacksRoot + ": " + ex.Message);
            }
        }

        /// <summary>The pack id inside a pack file (its <c>modpack.json</c>'s <c>packId</c>), or null.</summary>
        private static string PackIdIn(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read))
                foreach (var entry in zip.Entries)
                {
                    if (!string.Equals(entry.FullName.Replace('\\', '/').TrimStart('/'), PackArchive.ManifestEntryName,
                                       System.StringComparison.OrdinalIgnoreCase))
                        continue;
                    using (var reader = new StreamReader(entry.Open(), System.Text.Encoding.UTF8))
                        return (string)Newtonsoft.Json.Linq.JObject.Parse(reader.ReadToEnd())["packId"];
                }
            return null;
        }

        /// <summary>
        /// Base directory pack saves write into. We park them next to the
        /// vanilla save files — <c>%appdata%/../LocalLow/Arvus Games/Starmaker
        /// Story/Saves</c> — inside each <c>NANOSAVE_xxxx</c> folder so the
        /// game's slot lifecycle (create / overwrite / delete) covers our
        /// state too. The PackVariableStore appends
        /// <c>NANOSAVE_{slot:D4}/SMSModForge_&lt;packId&gt;.json</c> per
        /// slot.
        /// <para/>
        /// Mirrors the path computation in
        /// <c>the host mod's save-path helper</c>: same root,
        /// same per-slot folder, different filename.
        /// </summary>
        /// <remarks>Read from Unity rather than spelled out: it is the folder the
        /// game itself saves into, which follows the game's company and product
        /// names - the same path for the game as shipped, and the test copy's
        /// own for the copy ModForge's in-game checks run in, renamed so that
        /// none of its saves land among the author's (1.8.0).</remarks>
        public static string SavesRoot => Path.Combine(Application.persistentDataPath, "Saves");

        private void Awake()
        {
            Instance = this;
            // Before anything else (the author, after 1.10.1): the packs' old folder emptied into Mods and taken away.
            EmptyOldPacksFolder();
            // Before the first setting is bound, which writes the file: there
            // already, ModForge has run in this game before (the main-menu
            // notice tells such a player what is new).
            bool ranBefore = File.Exists(Config.ConfigFilePath);
            // Before anything is read or drawn: the language decides the words
            // on the main menu and the words of every pack - and it may follow
            // XUnity.AutoTranslator's, so that is looked for first.
            XUnityLink.Detect(Logger);
            PluginLanguage.Configure(Config, Logger);
            PackSwitchSetting.Configure(Config);
            PackOrderSetting.Configure(Config);
            MainMenuNotice.Configure(Config, ranBefore, Logger);
            // And the letters of that language, which the game's fonts lack.
            PluginFonts.AddFallbacks(PluginLanguage.Code, Logger);
            // Where it is chosen on the main menu.
            LanguageMenu.Log = Logger;
            LanguageMenu.CoverageOf = CoverageIn;
            LanguageMenu.Changed = RedrawMenuBanner;
            SceneManager.sceneLoaded += OnSceneLoaded;
            // Node conditions are answered by us rather than by GC2's cloned
            // condition runners — patched once here, before any dialogue exists.
            var harmony = new HarmonyLib.Harmony("smsmodforge.packplugin");
            PackNodeConditions.Install(harmony, Logger);
            // And the game's own quest steps a pack holds back until its
            // conditions pass.
            QuestPlaceRules.Install(harmony, Logger);
            // A pack's line types for as long as it takes to show.
            TypewriterTiming.Install(harmony, Logger);
            // Pictures moved by a mask drawn whole, not cut at Unity's outline of them - the game's as well as a pack's.
            WholePictureMeshes.Install(Logger);
#if DEBUG
            // Only when a test started the game (-mfBridge); see DebugBridge.
            DebugBridge.InstallIfAsked(gameObject);
            // A shipped build must never say this. It is the marker a release
            // check greps for, and the line somebody reads in a player's log
            // when a diagnostic build has escaped.
            Logger.LogWarning("[SMSModForge.PackPlugin] " + DebugBuildMarker
                              + " — F6/F8/F10/F11/F12 are live.");
#endif
            Logger.LogInfo("[SMSModForge.PackPlugin] Awake — waiting for CoreGameScene");
        }

        /// <summary>Plugin log, exposed so sibling components
        /// (<see cref="GameSaves"/>) can route through the same source.</summary>
        internal static BepInEx.Logging.ManualLogSource Log => Instance != null ? Instance.Logger : null;

        /// <summary>
        /// Write down every script on every object that is switched on right
        /// now, and where it lives.
        /// <para/>
        /// This is the only way to read what a Game Creator Trigger actually
        /// does: its instructions live in a [SerializeReference] list, which a
        /// ripped project does not carry, but the shipped build deserialises in
        /// full - so the running game holds what the files do not. Open the
        /// screen in question, press the key, and its instructions are in the
        /// file with their durations and easings.
        /// </summary>
#if DEBUG
        /// <summary>
        /// Write down every dialogue the game has loaded, whole.
        /// <para/>
        /// What a dialogue actually says lives in a node graph Unity does not
        /// serialise field by field, so it cannot be read from a ripped project
        /// at all - only from here.
        /// </summary>
        private void DumpDialogues()
        {
            try
            {
                string file = ScriptDump.WriteOnly<GameCreator.Runtime.Dialogue.Dialogue>(
                    Logger, "dialogues");
                Logger.LogInfo("[SMSModForge.PackPlugin] F10: dialogues written to " + file);

                // And what starts them, in the same press.
                //
                // A dialogue holds only what it says. Whether it plays at all
                // is decided somewhere else - a Trigger on the object the
                // player clicks, carrying the conditions - and that is as much
                // a part of the conversation as its lines. Two files from one
                // key so they always come from the same session, which is what
                // lets the second be matched to the first by path.
                string starts = ScriptDump.WriteReferencing<GameCreator.Runtime.Dialogue.Dialogue>(
                    Logger, "dialogue-starts");
                Logger.LogInfo("[SMSModForge.PackPlugin] F10: what starts them written to " + starts);

                // And what sits with them.
                //
                // The first pass found nothing at all, which says no script in
                // this game holds a reference to a dialogue - so whatever
                // starts one does it by being switched on beside it rather
                // than by naming it. That is only visible from where it sits.
                string around = ScriptDump.WriteAround<GameCreator.Runtime.Dialogue.Dialogue>(
                    Logger, "dialogue-around");
                Logger.LogInfo("[SMSModForge.PackPlugin] F10: what sits with them written to " + around);

                // And who speaks them.
                //
                // A node names its actor and then picks an expression on it BY
                // NUMBER - "Anna, expression 4". The actors are assets rather
                // than anything in the scene, so no pass over the scene can
                // reach them, and without them that 4 is a fact with no meaning
                // attached.
                string actors = ScriptDump.WriteAssets<GameCreator.Runtime.Dialogue.Actor>(
                    Logger, "dialogue-actors");
                Logger.LogInfo("[SMSModForge.PackPlugin] F10: the actors written to " + actors);
            }
            catch (System.Exception ex)
            {
                Logger.LogError("[SMSModForge.PackPlugin] F10 dialogue dump failed: " + ex);
            }
        }

        private void DumpScriptsOnScreen()
        {
            try
            {
                var roots = new System.Collections.Generic.List<GameObject>();
                var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                foreach (var root in scene.GetRootGameObjects())
                    if (root != null && root.activeInHierarchy) roots.Add(root);

                string file = ScriptDump.Write(roots, Logger);
                Logger.LogInfo("[SMSModForge.PackPlugin] F11: scripts on screen written to " + file);
            }
            catch (System.Exception ex)
            {
                Logger.LogError("[SMSModForge.PackPlugin] F11 script dump failed: " + ex);
            }
        }
#endif

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            currentScene = scene;
            loaded = false;
            if (scene.name == "GameStart") MainMenuNotice.MenuArrived();
            _afterSleepEvents = null;
            _savedUI = null;
            _afterSleepProc = false;
            _turnoverDaysPassed = -1;
            _pendingCommitFrame = -1;
            _sleepDay = -1;
            _dailyCatchUpDone = false;
            _vanillaVarsReady = false;
            _settleHash = 0;
            _settleCount = -1;
            _settleFrames = 0;
            _refreshHeld.Clear();
            ConditionEvaluator.ResetRollLog();
            _newGameSession = false;
            // A morning cannot go on across a scene.
            GameSaves.SceneLoaded();
            // Reset slot tracking so the next CoreGameScene fresh-loads
            // the active slot's file (the player might have switched
            // saves via the main menu).
            _lastSeenSlot = -1;
            VanillaSaveSlot.Reset();
            // What the loaded save carried belongs to the save being left.
            SaveCarry.Reset();
            WallpaperMemory.Reset();
            // The packs' lines are read again with the packs.
            TypewriterTiming.Reset();
            // And their sounds, so the louder copies made of them go too.
            GameAudio.Forget();
            GameSoundChanges.Reset();
            XUnityLink.ForgetTexts();
            // Holds a material from the scene being torn down.
            NpcFactory.Reset();
            PlaceRegistry.Reset();
            WeatherRuntime.Reset();
            // The journal it cached belongs to the scene going away.
            QuestRuntime.Reset();
            // The game's quests are assets and outlive the scene: whatever the
            // packs changed on them goes back before the packs installed now
            // put theirs on again - so a pack removed between two loads leaves
            // nothing of itself behind.
            VanillaQuestEdits.RestoreAll(Logger);
            // The same for the game's scripts, when the scene kept them, and the
            // quest steps held back belong to the scene going away.
            GameGateRuntime.RestoreAll(Logger);
            QuestPlaceRules.Reset();
            SaveLoadWarning.Reset();
            _repairWait = RepairWaitFrames;
            NavigatorRuntime.Reset();
            RadialButtonRuntime.Reset();
            GameMapRuntime.Reset();
            NavigatorGridSetup.Reset();
            foreach (var d in _dispatchers) d.Cleanup();
            foreach (var c in _contexts)
            {
                c.ActorFactory?.Reset();
                c.Scenes?.Reset();
                c.Wallpapers?.Reset();
                c.Sfx?.Reset();
                WallpaperListFit.Reset();
                c.UpdateRules?.Reset();
                c.DailyChances?.Reset();
                TimerRuntime.ResetPack(c.PackId);
            }
            _dispatchers.Clear();
            _contexts.Clear();
            // Both of these reach objects the game owns rather than anything
            // built here - the speech skin's colour list, and the cast's own
            // Actor assets - so both put back what they found.
            SpeechColorApplier.Forget();
            // The gallery rows went with the scene, and the sprites belong to
            // packs that are being unloaded.
            StarmakerGallery.Forget();
            VanillaSceneExtensions.Forget();
            SubtaskCounters.Forget();
            VanillaVoiceOverrides.Restore();
            // The same Actors' names, and the table of new names with them.
            NewNames.Restore();
            // ...and the game's quests' texts, which outlive the scene. After the
            // quests' own restore above, which may have put one of these back.
            GameNameMentions.Restore();
            // The key watch list was built out of the conditions those packs
            // ran; nothing should still be polled for a pack that is gone.
            InputRuntime.Reset();
            // ...and nothing waiting to run in it, or still on screen over it.
            ActionSequence.Clear();
            TransitionRuntime.Reset();
            CameraControls.Reset();
            ObjectAnimations.Reset();
            GameCalendar.Forget();
            MusicNow.Forget();
            _dialogueHosts.Clear();
            _sharedSkin = null;
            _levelWatches.Clear();
            _levelWatchesBuilt = false;
            _menuBannerAdded = false;
            _menuRoot = null;
            _menuFont = null;
            LanguageMenu.Reset();
        }

        /// <summary>
        /// Generic query: is any dialogue (pack or vanilla) currently playing —
        /// including a pack dialogue still inside its fade-in window? Host mods
        /// call this (through their own bridge) to gate their per-frame logic
        /// while a ModForge dialogue runs. ModForge never reaches back into the
        /// host, so the dependency only ever points host → ModForge.
        /// </summary>
        public bool IsAnyDialoguePlaying() => DialogueDispatcher.IsAnyDialoguePlayingGlobal();

        /// <summary>
        /// Inject diagnostic banners onto the main-menu UI, mirroring
        /// the host mod's <c>Core.CreateModHeader</c> but emitting one
        /// line per detected pack so authors can see at a glance
        /// which packs are present and whether each one's manifest
        /// parses. Layout:
        /// <list type="bullet">
        ///   <item>Row 0: "SMSModForge v&lt;version&gt;" (white).</item>
        ///   <item>Row 1+: "• &lt;packId&gt;" per pack — white for
        ///   parses-ok, red for parse error, amber if the row is the
        ///   "no packs detected" placeholder when the folder is
        ///   empty.</item>
        /// </list>
        /// Each row clones the menu TMP prototype so styling carries
        /// across; rows are spaced by a constant Y stride. No-ops
        /// cleanly when the prototype isn't found yet — the menu
        /// hasn't finished loading, so the next Update will retry.
        /// </summary>
        private void TryInjectMenuBanner()
        {
            var prototype = GameObject.Find("Part_One")?.transform
                .Find("Canvas_MM")?.Find("MainMenu")?.Find("Text (TMP)")?.gameObject;
            if (prototype == null) return;
            var menuRoot = prototype.transform.parent;
            _menuRoot = menuRoot;
            _menuFont = prototype.GetComponent<TMPro.TMP_Text>()?.font;

            try
            {
                var packs = DiscoverPacks(withChanges: true);
                // In load order, which the player arranges by dragging - see
                // PackOrder. A file that could not be read has no id to place
                // it by, and nothing of it loads: those go last, alphabetically.
                {
                    var byId = new Dictionary<string, DiscoveredPack>(System.StringComparer.OrdinalIgnoreCase);
                    var unread = new List<DiscoveredPack>();
                    foreach (var p in packs)
                    {
                        if (p.IsValid && !byId.ContainsKey(p.PackId)) byId[p.PackId] = p;
                        else unread.Add(p);
                    }
                    unread.Sort((a, b) => string.Compare(a.DisplayLabel, b.DisplayLabel,
                                                         System.StringComparison.OrdinalIgnoreCase));
                    packs = new List<DiscoveredPack>();
                    foreach (string id in PackOrderSetting.Arrange(byId.Keys)) packs.Add(byId[id]);
                    packs.AddRange(unread);
                }

                // Packs switched on that change the same thing of the game's -
                // from the manifests just read, so it costs a walk over the few
                // parts of each that touch the game, not another read.
                var loading = new List<KeyValuePair<string, List<SMSModForge.Shared.PackConflicts.Change>>>();
                foreach (var p in packs)
                    if (p.IsValid && PackSwitchSetting.IsOn(p.PackId))
                        loading.Add(new KeyValuePair<string, List<SMSModForge.Shared.PackConflicts.Change>>(
                            p.PackId, p.Changes ?? new List<SMSModForge.Shared.PackConflicts.Change>()));
                var clashes = SMSModForge.Shared.PackConflicts.Find(loading);
                if (clashes.Count > 0) LogClashes(clashes);

                // Every language a pack can be played in, for the language menu
                // - of the packs switched on, the only ones that will be played.
                var packLanguages = new List<string>();
                foreach (var p in packs)
                {
                    if (!p.IsValid || !PackSwitchSetting.IsOn(p.PackId)) continue;
                    packLanguages.Add(p.Language ?? SMSModForge.Shared.PackTexts.DefaultLanguage);
                    if (p.Translations != null) packLanguages.AddRange(p.Translations);
                }
                LanguageMenu.PackLanguages = packLanguages;

                // Every line the banner will hold, worked out BEFORE anything
                // is placed: the backdrop has to be sized for the whole thing,
                // and a pack can take more than one line now that its problems
                // are listed under it rather than trailing off the side.
                var lines = new List<MenuLine>();
                int switchedOff = 0;

                // The vanilla menu text ends in the game build ("Build 1.8E").
                // Read here, before the packs, because ModForge itself is
                // judged by it too: a ModForge made for another build of the
                // game says so on its own row, in red, whatever the packs say.
                string vanillaVersion = GetVanillaGameVersion(prototype);
                GameBuild = vanillaVersion;
                bool forgeForOtherGame = SMSModForge.Shared.ForgeVersion.MadeForOtherGame(vanillaVersion);
                if (forgeForOtherGame)
                    Logger.LogWarning("[SMSModForge.PackPlugin] This ModForge (" + SMSModForge.Shared.ForgeVersion.Current
                                      + ") is made for the game's " + SMSModForge.Shared.ForgeVersion.GameBuild
                                      + ", and the game says it is " + vanillaVersion
                                      + ". Update ModForge from its Discord before trusting any pack.");

                if (packs.Count == 0)
                {
                    lines.Add(new MenuLine("  " + SMSModForge.Shared.GameTexts.T("game.menu.noPacks"), MenuWarningColour));
                }
                else
                {
                    // Each pack carries the gameVersion the editor stamped at
                    // save time, compared with the build read above.
                    foreach (var p in packs)
                    {
                        // Switched off on this menu: its name, greyed, and
                        // nothing about it - whatever is wrong with a pack
                        // that is not loaded does not touch the game.
                        if (p.IsValid && !PackSwitchSetting.IsOn(p.PackId))
                        {
                            switchedOff++;
                            AddPackLines(lines, SMSModForge.Shared.PackStatus.Wrap(
                                             SMSModForge.Shared.PackStatus.Bullet + p.MenuLabel, MenuLineWidth,
                                             SMSModForge.Shared.PackStatus.Indent),
                                         MenuSwitchedOffColour, p.PackId, false, PackIconSlot.SpriteOf(p.Icon, Logger));
                            continue;
                        }

                        // What is wrong with this pack, and how loudly to say
                        // it, decided by PackStatus - which the editor's test
                        // project compiles, so the rule is checked rather than
                        // merely compiled. All this does is paint it.
                        var status = SMSModForge.Shared.PackStatus.Of(
                            new SMSModForge.Shared.PackStatus.Facts
                            {
                                Readable = p.IsValid,
                                GameVersion = p.GameVersion,
                                RunningGameVersion = vanillaVersion,
                                ForgeVersion = p.ForgeVersion,
                                Folder = p.Folder,
                                ShadowedIn = p.ShadowedIn,
                                Language = PluginLanguage.Code,
                                Translations = p.Translations
                                               ?? new System.Collections.Generic.List<string>(),
                                OwnLanguage = p.Language,
                                ClashesWith = SMSModForge.Shared.PackConflicts.With(clashes, p.PackId),
                            });

                        Color colour =
                            status.Level == SMSModForge.Shared.PackStatus.Level.Error ? Color.red
                          : status.Level == SMSModForge.Shared.PackStatus.Level.Warning ? MenuWarningColour
                          : Color.white;

                        // A pack that could not be read has no box: there is
                        // nothing of it to load either way.
                        // The pack's name in white whatever its line says
                        // about it: the colour is for what is wrong, so the
                        // name still reads as a name.
                        var packRows = SMSModForge.Shared.PackStatus.Rows(p.MenuLabel, status, MenuLineWidth);
                        if (colour != Color.white && packRows.Count > 0) packRows[0] = NameInWhite(packRows[0], p.MenuLabel);
                        AddPackLines(lines, packRows, colour, p.IsValid ? p.PackId : null, true,
                                     p.IsValid ? PackIconSlot.SpriteOf(p.Icon, Logger) : null);

                        // The rows are short because they sit on a menu; the
                        // log is where somebody is told what to DO about each.
                        LogWhatIsWrong(p, vanillaVersion);
                    }
                }

                // How to arrange them, once there is something to arrange: one
                // line, inside the panel (the author, 1.8.0 - it used to run to
                // two, off the panel's edge).
                int arrangeable = 0;
                foreach (var p in packs) if (p.IsValid) arrangeable++;
                int hintAt = -1;
                if (arrangeable >= 2)
                {
                    hintAt = lines.Count;
                    lines.Add(new MenuLine(SMSModForge.Shared.PackStatus.Indent + SMSModForge.Shared.GameTexts.T("game.menu.orderHint"),
                                           MenuHintColour));
                }

                // Backdrop first (earlier sibling = drawn behind the text rows):
                // a semi-transparent black panel spanning the header + all rows.
                var panel = InjectMenuBackdrop(prototype, menuRoot, lines.Count);
                var drawn = new List<TMPro.TMP_Text>();

                int row = 0;
                var heading = InjectMenuRow(prototype, menuRoot, row++, MenuHeader(forgeForOtherGame),
                                            forgeForOtherGame ? Color.red : Color.white, MenuHeaderFontSize);
                if (heading != null && heading.GetComponent<TMPro.TMP_Text>() is TMPro.TMP_Text headingText) drawn.Add(headingText);

                PackListDrag drag = null;
                drag = new PackListDrag(menuRoot, MenuRowStride,
                                        (id, gap) => MovePack(drag.Shown(), id, gap), Logger);
                _menuDrag = drag;
                TMPro.TMP_Text hintText = null;
                for (int i = 0; i < lines.Count; i++)
                {
                    var line = lines[i];
                    var made = InjectMenuRow(prototype, menuRoot, row++,
                                             line.Switch == null ? line.Text : PackSwitchBox.MakeRoom(line.Text),
                                             line.Colour, MenuPackFontSize);
                    if (made != null && made.GetComponent<TMPro.TMP_Text>() is TMPro.TMP_Text madeText)
                    {
                        drawn.Add(madeText);
                        if (i == hintAt) hintText = madeText;
                    }
                    // Every line of a pack carries it, so it can be picked up by
                    // its name or by a warning under it. Before the box, which
                    // has to stay on top to take its own clicks.
                    if (line.Pack != null) drag.Add(line.Pack, made);
                    if (line.Icon != null) PackIconSlot.Add(made, line.Icon);
                    if (line.Switch == null) continue;
                    string id = line.Switch;
                    PackSwitchBox.Add(made, line.On, on => SwitchPack(id, on), Logger);
                }
                FitMenuPanel(panel, drawn, hintText, prototype, menuRoot);

                Logger.LogInfo("[SMSModForge.PackPlugin] Menu banner: " + row +
                               " row(s) injected (" + packs.Count + " pack(s)"
                               + (switchedOff > 0 ? ", " + switchedOff + " switched off" : "") + ").");
            }
            catch (System.Exception ex)
            {
                Logger.LogWarning("[SMSModForge.PackPlugin] Menu banner inject failed: " + ex.Message);
            }
            _menuBannerAdded = true;
#if DEBUG
            LayoutDump.Menu(Logger);
#endif
        }

        /// <summary>
        /// Spell out, in the log, whatever the menu row could only hint at.
        /// <para/>
        /// A menu row has to stay short enough to read at a glance, which is
        /// not enough room to say what to do about anything. Somebody who wants
        /// to fix the problem goes to the log, so the log is where the fix is.
        /// </summary>
        private void LogWhatIsWrong(DiscoveredPack p, string vanillaVersion)
        {
            if (!p.IsValid)
            {
                Logger.LogError("[SMSModForge.PackPlugin] '" + p.DirName +
                                "' could not be read as a pack. It may be an incomplete " +
                                "download, or a file that is not a pack at all.");
                return;
            }

            if (!string.IsNullOrEmpty(p.GameVersion) && !string.IsNullOrEmpty(vanillaVersion) &&
                !string.Equals(p.GameVersion, vanillaVersion, System.StringComparison.OrdinalIgnoreCase))
                Logger.LogWarning("[SMSModForge.PackPlugin] Pack '" + p.DisplayLabel +
                                  "' was authored for game version " + p.GameVersion +
                                  " but this game is " + vanillaVersion + ".");

            switch (p.Forge)
            {
                case SMSModForge.Shared.ForgeVersion.Standing.PackIsNewer:
                    Logger.LogError("[SMSModForge.PackPlugin] Pack '" + p.DisplayLabel +
                                    "' was made with ModForge " + p.ForgeVersion +
                                    " and this runtime is " + SMSModForge.Shared.ForgeVersion.Current +
                                    ". It is being loaded anyway, but anything it uses that " +
                                    "arrived after " + SMSModForge.Shared.ForgeVersion.Current +
                                    " will be missing. Update the ModForge runtime.");
                    break;

                case SMSModForge.Shared.ForgeVersion.Standing.PackIsOlder:
                    Logger.LogWarning("[SMSModForge.PackPlugin] Pack '" + p.DisplayLabel +
                                      "' was made with ModForge " + p.ForgeVersion +
                                      " and this runtime is " + SMSModForge.Shared.ForgeVersion.Current +
                                      ". It should load normally; open and save it in ModForge " +
                                      "to bring it up to date.");
                    break;

                case SMSModForge.Shared.ForgeVersion.Standing.Unknown:
                    Logger.LogWarning("[SMSModForge.PackPlugin] Pack '" + p.DisplayLabel +
                                      "' does not record which ModForge built it, so nothing " +
                                      "here can tell whether it matches this runtime (" +
                                      SMSModForge.Shared.ForgeVersion.Current + "). It predates " +
                                      "the stamp; open and save it in ModForge to add one.");
                    break;
            }

            if (p.IsDuplicated)
                Logger.LogWarning("[SMSModForge.PackPlugin] Pack '" + p.DisplayLabel +
                                  "' is installed in both " + p.Folder + " and " + p.ShadowedIn +
                                  ". The " + p.Folder + " copy is the one being loaded; delete " +
                                  "the other to be sure which one you are editing.");
        }

        /// <summary>
        /// Amber, for a row that works but is not what somebody expects. The
        /// same colour the "no packs detected" row uses, because it is the same
        /// message: nothing is broken, but look here.
        /// </summary>
        private static readonly Color MenuWarningColour = new Color(1f, 0.75f, 0.2f, 1f);

        /// <summary>The heading font.</summary>
        private const float MenuHeaderFontSize = 40f;

        /// <summary>
        /// The heading: the word, then the runtime doing the judging.
        /// <para/>
        /// Every verdict on the rows below is relative to that number - a pack
        /// marked as needing a newer ModForge means nothing without it - but it
        /// is reference material rather than a title, so it is set smaller and
        /// greyer than the word it follows, and stood off from it. Rich text does both in one row;
        /// two objects would have to be measured against each other to sit side
        /// by side.
        /// </summary>
        private static string MenuHeader(bool forgeForOtherGame)
        {
            // Plain spaces rather than a <space> tag, and at full size because
            // they sit outside the <size> below: they cost nothing if the text
            // engine ever disagrees with us about rich text, where an
            // unsupported tag would be shown to the player as itself.
            if (forgeForOtherGame)
                return SMSModForge.Shared.GameTexts.T("game.menu.heading") + "    <size=50%>ModForge "
                     + SMSModForge.Shared.ForgeVersion.Current + " - "
                     + SMSModForge.Shared.GameTexts.F("game.menu.forgeOtherGame", "version", SMSModForge.Shared.ForgeVersion.GameBuild)
                     + "</size>";
            return SMSModForge.Shared.GameTexts.T("game.menu.heading") + "    <size=50%><color=#C8C8C8>ModForge "
                 + SMSModForge.Shared.ForgeVersion.Current
                 + "</color></size>";
        }

        /// <summary>
        /// The longest a banner row is allowed to get before it is broken.
        /// <para/>
        /// Not a measurement of the panel, which rows are allowed to overrun:
        /// this is a backstop against a row wide enough to leave the screen. At
        /// <see cref="MenuPackFontSize"/> a character averages around half its
        /// size in width, so eighty of them is roughly eight hundred units -
        /// well past the panel, comfortably inside a menu.
        /// </summary>
        private const int MenuLineWidth = 80;

        /// <summary>
        /// One pack's row.
        /// <para/>
        /// Smaller than the heading, and smaller than it used to be: a row can
        /// now carry several tags after the pack's name - a game-version
        /// mismatch, a ModForge one, a duplicate install - and the whole line
        /// has to stay on screen beside a menu that was not designed with it in
        /// mind.
        /// </summary>
        private const float MenuPackFontSize = 20f;

        /// <summary>
        /// Vertical stride between stacked banner rows, in anchored-position
        /// units (the units the menu text prototype uses).
        /// <para/>
        /// Derived from the font rather than set by hand, because it cannot go
        /// below the height of a line without the rows landing on each other -
        /// and a number typed in here would not follow the font if it changed
        /// again.
        /// <para/>
        /// 1.1 measured rather than assumed: this face draws a good deal
        /// shorter than its nominal size, so the 1.3 this started at left an
        /// obvious gap between rows. The remaining margin is thin, so anything
        /// below about 1.05 should be checked on screen before it is kept.
        /// </summary>
        private const float MenuRowStride = MenuPackFontSize * 1.1f;

        /// <summary>Extra vertical room the larger "Mods" header row takes
        /// before the first pack row.</summary>
        private const float MenuHeaderStride = 44f;

        /// <summary>
        /// Base offset of the header row from the prototype text — anchored on
        /// the spot the original host-mod header used
        /// (<c>original.anchoredPosition − (−100, 35)</c> = +100 x, −35 y),
        /// nudged slightly down-right to taste. Rows AND backdrop both key off
        /// this, so adjusting it moves the whole banner as one unit.
        /// </summary>
        private static readonly Vector2 MenuBaseOffset = new Vector2(150, -64);

        /// <summary>
        /// Clone the prototype menu text into a single labelled row at the
        /// given vertical index (row 0 = the header, using the wider
        /// header stride). Pure helper for <see cref="TryInjectMenuBanner"/>.
        /// </summary>
        private GameObject InjectMenuRow(GameObject prototype, Transform menuRoot,
                                         int rowIndex, string text, Color colour, float size)
        {
            var banner = UnityEngine.Object.Instantiate(prototype, menuRoot);
            banner.name = "SMSModForgeBanner_" + rowIndex;

            var tmp = FindTmpText(banner);
            if (tmp != null)
            {
                // Explicit rather than assumed: the header sets its own size
                // and colour inline, and a component with rich text switched
                // off would show the markup to the player.
                tmp.GetType().GetProperty("richText")?.SetValue(tmp, true);

                // And nothing folds a row to fit the panel behind it. A row is
                // allowed to run past the backdrop's edge - the panel is there
                // to make text readable over menu art, not to be a box the text
                // lives inside. What breaks a line is PackStatus, which counts
                // the lines it makes so the row below can be placed clear of
                // them.
                StopWrapping(tmp);

                tmp.GetType().GetProperty("text")?.SetValue(tmp, text);
                tmp.GetType().GetProperty("color")?.SetValue(tmp, colour);
                tmp.GetType().GetProperty("fontSize")?.SetValue(tmp, size);
                tmp.GetType().GetProperty("fontSizeMin")?.SetValue(tmp, 18f);
                tmp.GetType().GetProperty("fontSizeMax")?.SetValue(tmp, 84f);
            }

            var protoRect = prototype.GetComponent<RectTransform>();
            var newRect = banner.GetComponent<RectTransform>();
            if (protoRect != null && newRect != null)
            {
                float y = rowIndex == 0 ? 0f : -(MenuHeaderStride + (rowIndex - 1) * MenuRowStride);
                newRect.anchoredPosition = protoRect.anchoredPosition + MenuBaseOffset + new Vector2(0, y);
                newRect.sizeDelta = new Vector2(420, rowIndex == 0 ? 50 : 36);
            }
            return banner;
        }

        /// <summary>One line of the pack list, and the pack whose box it
        /// carries - on a pack's first line only.</summary>
        private struct MenuLine
        {
            public readonly string Text;
            public readonly Color Colour;

            /// <summary>The pack switched by the box on this line, or null for a
            /// line with no box.</summary>
            public readonly string Switch;
            public readonly bool On;

            /// <summary>The pack this line is about, on each of its lines - what
            /// is carried when one of them is dragged; null for any other.</summary>
            public readonly string Pack;

            /// <summary>The pack's icon, on its first line when it has one (2.1.0).</summary>
            public readonly Sprite Icon;

            public MenuLine(string text, Color colour, string packSwitch = null, bool on = true, string pack = null, Sprite icon = null)
            {
                Text = text;
                Colour = colour;
                Switch = packSwitch;
                On = on;
                Pack = pack;
                Icon = icon;
            }
        }

        /// <summary>A pack's lines, its box on the first of them.</summary>
        private static void AddPackLines(List<MenuLine> lines, List<string> rows, Color colour, string packId, bool on, Sprite icon)
        {
            // Every pack's rows keep the icon's room, so every name starts at the same place (2.1.0).
            for (int i = 0; i < rows.Count; i++)
                lines.Add(new MenuLine(SMSModForge.Shared.PackIcon.WithSlot(rows[i]), colour, i == 0 ? packId : null, on, packId,
                                       i == 0 ? icon : null));
        }

        /// <summary>A pack was dropped somewhere else in the list.</summary>
        private void MovePack(IList<string> shown, string packId, int gap)
        {
            SaveLoadWarning.Click();
            PackOrderSetting.Move(shown, packId, gap, Logger);
            RedrawMenuBanner();
        }

        /// <summary>The main menu's pack list as it is shown, while it is.</summary>
        private PackListDrag _menuDrag;

        /// <summary>A drop of a pack at a gap in the main menu's list, as the
        /// test bridge makes one: what the drag does when it lets go. False
        /// when the list is not on screen.</summary>
        internal bool DropPack(string packId, int gap)
        {
            if (_menuDrag == null || !_menuDrag.Shown().Contains(packId)) return false;
            MovePack(_menuDrag.Shown(), packId, gap);
            return true;
        }

        /// <summary>
        /// Packs switched on that change the same thing of the game's, in the
        /// log, field by field: the menu has room for whose, the log for what
        /// and which one shows.
        /// </summary>
        private void LogClashes(List<SMSModForge.Shared.PackConflicts.Clash> clashes)
        {
            // Pair by pair, a few of what they share: two packs that each
            // rework a level can clash on dozens of objects, and a log that
            // listed every one would bury everything else in it.
            const int shown = 6;
            var pairs = new Dictionary<string, List<SMSModForge.Shared.PackConflicts.Clash>>();
            var order = new List<string>();
            foreach (var c in clashes)
            {
                string pair = c.Earlier + "|" + c.Later;
                List<SMSModForge.Shared.PackConflicts.Clash> list;
                if (!pairs.TryGetValue(pair, out list)) { pairs[pair] = list = new List<SMSModForge.Shared.PackConflicts.Clash>(); order.Add(pair); }
                list.Add(c);
            }
            foreach (string pair in order)
            {
                var list = pairs[pair];
                var what = new List<string>();
                for (int i = 0; i < list.Count && i < shown; i++)
                {
                    var ch = list[i].LaterChange.Field == SMSModForge.Shared.PackConflicts.Whole
                          || list[i].EarlierChange.Field == SMSModForge.Shared.PackConflicts.Whole
                        ? list[i].LaterChange.Thing
                        : list[i].LaterChange.Thing + " (" + list[i].LaterChange.Field + ")";
                    what.Add(ch);
                }
                Logger.LogWarning("[SMSModForge.PackPlugin] '" + list[0].Earlier + "' and '" + list[0].Later
                                  + "' both change " + list.Count + " thing(s) of the game's: "
                                  + string.Join("; ", what.ToArray())
                                  + (list.Count > shown ? "; and " + (list.Count - shown) + " more" : "")
                                  + ". '" + list[0].Later + "' is lower in the pack list, so its changes are the ones "
                                  + "that show; drag a pack on the main menu to change that.");
            }
        }

        /// <summary>A pack switched off on the menu: there, but out of play.</summary>
        private static readonly Color MenuSwitchedOffColour = new Color(0.55f, 0.55f, 0.55f, 1f);

        /// <summary>The hint under the list: quieter than a pack, lighter than
        /// a pack switched off, so it is not read as one.</summary>
        private static readonly Color MenuHintColour = new Color(0.7f, 0.7f, 0.7f, 1f);

        /// <summary>
        /// The box beside a pack was clicked. Nothing is loaded or unloaded
        /// here - packs are read when a game starts or loads - so the setting
        /// is all that changes, and the menu redraws to show it: the row, and
        /// the languages offered, which are those of the packs switched on.
        /// </summary>
        private void SwitchPack(string packId, bool on)
        {
            SaveLoadWarning.Click();
            PackSwitchSetting.Set(packId, on, Logger);
            RedrawMenuBanner();
            LanguageMenu.PacksChanged();
        }

        /// <summary>
        /// Turn a text component's own word wrapping off.
        /// <para/>
        /// Two spellings, because the property was renamed between text-engine
        /// versions and this plugin reaches it by reflection - it deliberately
        /// carries no compile-time reference to the text assembly, which moves
        /// between Unity versions. Neither name existing would leave wrapping
        /// on, which is a smaller failure than not building at all, so both are
        /// attempted and neither is required.
        /// <para/>
        /// The overflow mode goes with it. Switching wrapping off on a
        /// component that truncates would clip the row at its box rather than
        /// let it run past, which is the opposite of what is wanted here.
        /// </summary>
        private static void StopWrapping(Component tmp)
        {
            if (tmp == null) return;

            try
            {
                var type = tmp.GetType();

                // Overflow first, and it matters: with wrapping off, a
                // component set to truncate would CLIP the row at the edge of
                // its box instead of letting it run past. The row is meant to
                // overrun. "Overflow" is the zero member of the mode enum,
                // built from the property's own type so this needs no
                // compile-time reference to it.
                var overflow = type.GetProperty("overflowMode");
                if (overflow != null && overflow.CanWrite && overflow.PropertyType.IsEnum)
                    overflow.SetValue(tmp, System.Enum.ToObject(overflow.PropertyType, 0));

                var older = type.GetProperty("enableWordWrapping");
                if (older != null && older.CanWrite)
                {
                    older.SetValue(tmp, false);
                    return;
                }

                // The newer spelling of the same setting, renamed between text
                // engine versions. Same trick: its "no wrapping" member is zero.
                var newer = type.GetProperty("textWrappingMode");
                if (newer != null && newer.CanWrite && newer.PropertyType.IsEnum)
                    newer.SetValue(tmp, System.Enum.ToObject(newer.PropertyType, 0));
            }
            catch (System.Exception ex)
            {
                Log?.LogWarning("[SMSModForge.PackPlugin] Could not switch off text "
                                + "wrapping on a banner row: " + ex.Message);
            }
        }

        /// <summary>Room between the panel's edges and what is in it.</summary>
        private const float MenuPanelPadLeft = 40f, MenuPanelPadRight = 24f;

        /// <summary>The narrowest the panel gets, so a list of one short pack
        /// still reads as a panel and not a label.</summary>
        private const float MenuPanelMinWidth = 520f;

        /// <summary>The "?" on the heading, and the room it takes.</summary>
        private const float MenuAboutSize = 30f, MenuAboutGap = 18f;

        /// <summary>ModForge's emblem before the heading, and the room it
        /// takes; the grip at the end of a pack's line, and its room.</summary>
        private const float MenuEmblemSize = 40f, MenuEmblemRoom = 52f, MenuGripRoom = 36f;

        /// <summary>
        /// Semi-transparent black panel behind the banner rows so the text
        /// reads over any menu art. Added BEFORE the rows (UI siblings draw
        /// in order, later on top). Copies the prototype's anchors/pivot so
        /// the same anchored-position arithmetic the rows use lines up. Sized
        /// for its widest line once the rows exist (<see cref="FitMenuPanel"/>).
        /// </summary>
        private RectTransform InjectMenuBackdrop(GameObject prototype, Transform menuRoot, int packRows)
        {
            var protoRect = prototype.GetComponent<RectTransform>();
            if (protoRect == null) return null;

            var panelGo = new GameObject("SMSModForgeBanner_Backdrop", typeof(RectTransform));
            var rect = panelGo.GetComponent<RectTransform>();
            rect.SetParent(menuRoot, false);
            rect.anchorMin = protoRect.anchorMin;
            rect.anchorMax = protoRect.anchorMax;
            rect.pivot = protoRect.pivot;

            // Panel spans from just above the header to just below the last
            // row. Row centres: header at 0, pack row i at
            // -(MenuHeaderStride + i*MenuRowStride) - all relative to the base.
            float top = 40f;                                                   // above header centre
            float bottom = -(MenuHeaderStride + (packRows - 1) * MenuRowStride) - 26f; // below last row centre
            float height = top - bottom;
            float centreY = (top + bottom) / 2f;

            rect.anchoredPosition = protoRect.anchoredPosition + MenuBaseOffset + new Vector2(0, centreY);
            rect.sizeDelta = new Vector2(MenuPanelMinWidth, height);

            // The game's own navy panel, lit along the top in ModForge's amber
            // (ForgeLook) - 0.9: the game blends in linear light, where less
            // barely dims the art behind (measured, 1.8.0). Never takes a
            // click from the menu.
            ForgeLook.Surface(rect, 0.9f, corners: 2.6f);
            return rect;
        }

        /// <summary>
        /// The panel made as wide as its widest line - the heading with its
        /// "?", a pack with its tags, the hint - so every line is inside it (the
        /// author, 1.8.0: the hint ran off its edge onto the menu's art). Up to
        /// a cap: past it a line runs on rather than the panel covering half
        /// the menu for one line. A thin line under the heading, and the "?"
        /// that shows ModForge's notice again, at the heading's right.
        /// </summary>
        private void FitMenuPanel(RectTransform panel, List<TMPro.TMP_Text> rows, TMPro.TMP_Text hint, GameObject prototype,
                                  Transform menuRoot)
        {
            var protoRect = prototype.GetComponent<RectTransform>();
            if (panel == null || protoRect == null || rows.Count == 0) return;

            // Every row is the same width and starts at the same x: its text
            // starts at the row's left edge.
            var first = rows[0].rectTransform;
            float textLeft = first.anchoredPosition.x - first.sizeDelta.x * first.pivot.x;
            float widest = 0f;
            for (int i = 0; i < rows.Count; i++)
            {
                float width = rows[i].GetPreferredValues(rows[i].text).x;
                if (i == 0) width += MenuEmblemRoom + MenuAboutGap + 2f * MenuAboutSize + MenuButtonGap;   // the emblem, folder and "?"
                else if (rows[i].transform.Find("PackDrag") != null) width += MenuGripRoom;   // a pack's grip
                widest = Mathf.Max(widest, width);
            }
            float left = textLeft - MenuPanelPadLeft;
            float panelWidth = Mathf.Clamp(MenuPanelPadLeft + widest + MenuPanelPadRight, MenuPanelMinWidth, 1000f);
            panel.sizeDelta = new Vector2(panelWidth, panel.sizeDelta.y);
            panel.anchoredPosition = new Vector2(left + panelWidth * panel.pivot.x, panel.anchoredPosition.y);

            float headerY = first.anchoredPosition.y;
            float right = left + panelWidth;

            // ModForge's emblem before the heading, which moves over for it.
            first.anchoredPosition += new Vector2(MenuEmblemRoom, 0f);
            var emblem = new GameObject("SMSModForgeBanner_Emblem", typeof(RectTransform));
            var emblemRect = (RectTransform)emblem.transform;
            emblemRect.SetParent(menuRoot, false);
            emblemRect.anchorMin = protoRect.anchorMin;
            emblemRect.anchorMax = protoRect.anchorMax;
            emblemRect.pivot = new Vector2(0.5f, 0.5f);
            emblemRect.sizeDelta = new Vector2(MenuEmblemSize, MenuEmblemSize);
            emblemRect.anchoredPosition = new Vector2(textLeft + MenuEmblemSize / 2f, headerY - 2f);
            ForgeEmblem.Draw(emblemRect);

            // Each pack's line: lit under the pointer across the panel's width
            // - which is what can be picked up - and, on its first line, a grip
            // at the right saying it can be dragged.
            foreach (var row in rows)
            {
                var strip = row.transform.Find("PackDrag") as RectTransform;
                if (strip == null) continue;
                float rowCentre = row.rectTransform.anchoredPosition.x;
                strip.sizeDelta = new Vector2(panelWidth - 20f, MenuRowStride);
                strip.anchoredPosition = new Vector2(left + panelWidth / 2f - rowCentre, 0f);
                MenuRowLook.Hover(strip);
                if (row.transform.Find("PackSwitch") != null)
                    MenuRowLook.Grip(row.rectTransform, new Vector2(right - MenuPanelPadRight - 8f - rowCentre, 0f));
            }

            // Under the heading: what the list is set apart from what it lists.
            MenuRule(menuRoot, protoRect, panel, left, panelWidth, headerY - MenuHeaderStride / 2f - 4f);

            // And the hint, set apart from the list by a line of its own (the
            // author, 1.8.0): moved down to make room, the panel grown with it.
            if (hint != null)
            {
                const float gap = 12f;
                int at = rows.IndexOf(hint);
                float aboveY = at > 0 ? rows[at - 1].rectTransform.anchoredPosition.y : headerY;
                hint.rectTransform.anchoredPosition -= new Vector2(0f, gap);
                panel.sizeDelta += new Vector2(0f, gap);
                panel.anchoredPosition -= new Vector2(0f, gap / 2f);
                MenuRule(menuRoot, protoRect, panel, left, panelWidth, (aboveY + hint.rectTransform.anchoredPosition.y) / 2f);
            }

            float aboutX = right - MenuPanelPadRight - MenuAboutSize / 2f;
            MenuAboutButton.Add(menuRoot, protoRect, new Vector2(aboutX, headerY), MenuAboutSize,
                                _menuFont, () => MainMenuNotice.ShowAgain(_menuFont));
            MenuAboutButton.Add(menuRoot, protoRect, new Vector2(aboutX - MenuAboutSize - MenuButtonGap, headerY), MenuAboutSize,
                                _menuFont, OpenModsFolder, MenuAboutButton.Folder(), "SMSModForgeBanner_Folder");
        }

        /// <summary>Between the heading's round buttons.</summary>
        private const float MenuButtonGap = 10f;

        /// <summary>A thin line across the panel at <paramref name="y"/>, the
        /// game's divider (its Game Saves heading has one).</summary>
        private static void MenuRule(Transform menuRoot, RectTransform like, RectTransform panel, float left, float panelWidth, float y)
        {
            var rule = new GameObject("SMSModForgeBanner_Rule", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var ruleRect = (RectTransform)rule.transform;
            ruleRect.SetParent(menuRoot, false);
            ruleRect.SetSiblingIndex(panel.GetSiblingIndex() + 1);
            ruleRect.anchorMin = like.anchorMin;
            ruleRect.anchorMax = like.anchorMax;
            ruleRect.pivot = new Vector2(0f, 0.5f);
            ruleRect.sizeDelta = new Vector2(panelWidth - MenuPanelPadLeft / 2f - MenuPanelPadRight / 2f, 2f);
            ruleRect.anchoredPosition = new Vector2(left + MenuPanelPadLeft / 2f, y);
            var ruleImage = rule.GetComponent<UnityEngine.UI.Image>();
            ruleImage.color = new Color(1f, 1f, 1f, 0.16f);
            ruleImage.raycastTarget = false;
        }

        /// <summary>A pack's first line with its name in white: the line's own
        /// colour is left for what is said about the pack.</summary>
        private static string NameInWhite(string line, string name)
        {
            int at = string.IsNullOrEmpty(name) ? -1 : line.IndexOf(name, System.StringComparison.Ordinal);
            if (at < 0) return line;
            return line.Substring(0, at) + "<color=#FFFFFF>" + name + "</color>" + line.Substring(at + name.Length);
        }

        /// <summary>
        /// The folder packs go in, opened in the system's file browser (the
        /// author, 1.8.0: the heading's folder button). Made first when it is
        /// not there yet, which is what a player opening it to put a pack in
        /// wants anyway.
        /// </summary>
        private void OpenModsFolder()
        {
            string folder = ModsRoot;
            try
            {
                Directory.CreateDirectory(folder);
                if (Application.platform == RuntimePlatform.WindowsPlayer)
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\"");
                else
                    Application.OpenURL("file://" + folder.Replace('\\', '/'));
                Logger.LogInfo("[SMSModForge.PackPlugin] Opened " + folder + ".");
            }
            catch (System.Exception ex)
            {
                Logger.LogWarning("[SMSModForge.PackPlugin] Could not open " + folder + ": " + ex.Message);
            }
        }

        /// <summary>
        /// The running game's build version, parsed from the vanilla main-menu
        /// text the banner clones — its last space-separated token ("Build
        /// 1.8E" → "1.8E"). The same parse older mod headers used for their
        /// red incompatibility tint. Empty string when
        /// the text can't be read (no marking happens then).
        /// </summary>
        private string GetVanillaGameVersion(GameObject prototype)
        {
            try
            {
                var tmp = FindTmpText(prototype);
                string text = tmp != null ? tmp.GetType().GetProperty("text")?.GetValue(tmp) as string : null;
                if (string.IsNullOrEmpty(text)) return "";
                int lastSpace = text.LastIndexOf(' ');
                return (lastSpace >= 0 ? text.Substring(lastSpace + 1) : text).Trim();
            }
            catch { return ""; }
        }

        /// <summary>One pack's discovered identity for the menu banner.</summary>
        private struct DiscoveredPack
        {
            /// <summary>The pack's file.</summary>
            public string Path;
            public string DirName;
            public string PackId;
            public bool IsValid;       // manifest parses + has packId
            public string GameVersion; // manifest's gameVersion stamp ("" on pre-stamp packs)

            /// <summary>Which folder this copy was loaded from - "Mods" or the
            /// older "ModPacks".</summary>
            public string Folder;

            /// <summary>Where another copy of the same pack sits, ignored, or
            /// empty when there is only one. See PackInstallScan.</summary>
            public string ShadowedIn;

            /// <summary>Whether a second copy of this pack is installed.</summary>
            public bool IsDuplicated { get { return !string.IsNullOrEmpty(ShadowedIn); } }

            /// <summary>The ModForge that wrote the pack ("" before ModForge
            /// recorded it).</summary>
            public string ForgeVersion;

            /// <summary>Where that puts it against this runtime.</summary>
            public SMSModForge.Shared.ForgeVersion.Standing Forge
            {
                get { return SMSModForge.Shared.ForgeVersion.Judge(ForgeVersion); }
            }

            /// <summary>The pack's OWN version, as its author numbered it.
            /// Empty on a pack written before versioning existed.</summary>
            public string Version;

            /// <summary>The languages this pack carries a translation for, read
            /// off the archive rather than off the manifest - the files are
            /// what the runtime actually lays over the pack, so the files are
            /// what the menu should be reporting.</summary>
            public System.Collections.Generic.List<string> Translations;

            /// <summary>The language the pack's own words are in; null reads as
            /// English, which is what a pack that does not say is written in.</summary>
            public string Language;

            /// <summary>What it changes of the game's own things, when asked
            /// for (<see cref="SMSModForge.Shared.PackConflicts"/>).</summary>
            public System.Collections.Generic.List<SMSModForge.Shared.PackConflicts.Change> Changes;

            /// <summary>The pack's icon as its file holds it (<see cref="SMSModForge.Shared.PackIcon.File"/>),
            /// or null when it has none (2.1.0).</summary>
            public byte[] Icon;

            public string DisplayLabel => string.IsNullOrEmpty(PackId) ? DirName : PackId;

            /// <summary>
            /// What the menu shows: the pack's name, and its version beside it.
            /// <para/>
            /// This is the whole point of numbering a pack - a player looking at
            /// the menu can tell whether the copy they have is the one that was
            /// announced. A pack with no version simply shows its name, rather
            /// than a "v" with nothing after it.
            /// </summary>
            public string MenuLabel => string.IsNullOrEmpty(Version)
                ? DisplayLabel : DisplayLabel + "  v" + Version;
        }

        /// <summary>
        /// Read every pack file in both pack folders and work out which of them
        /// actually load.
        /// <para/>
        /// Archives that fail to open, or that carry no <c>packId</c>, are still
        /// reported (as invalid) so somebody can see the file is there and
        /// unrecognised rather than wondering where it went.
        /// <para/>
        /// Duplicates are reported rather than dropped. The same pack in both
        /// folders is the normal shape of a half-finished move, and an author
        /// who edited the copy that lost would otherwise spend an evening
        /// wondering why their changes do nothing.
        /// </summary>
        private static System.Collections.Generic.List<DiscoveredPack> DiscoverPacks(bool withChanges = false)
        {
            var result = new System.Collections.Generic.List<DiscoveredPack>();
            try
            {
                // Pass one: read what each file says about itself. We peek the
                // packId out of the archive manifest via PackArchive.TryOpen.
                var read = new Dictionary<string, DiscoveredPack>();
                var candidates = new List<SMSModForge.Shared.PackInstallScan.Candidate>();

                foreach (var smspack in PackFiles())
                {
                    var entry = new DiscoveredPack
                    {
                        Path = smspack,
                        DirName = System.IO.Path.GetFileNameWithoutExtension(smspack),
                        Folder = SMSModForge.Shared.PackInstallScan.FolderName(smspack),
                    };

                    var archive = PackArchive.TryOpen(smspack, null);
                    if (archive != null)
                    {
                        try
                        {
                            // Parsed already while it was opened (1.9.0); read
                            // again only if somebody took that.
                            var json = archive.TakeManifest();
                            if (json == null)
                            {
                                string text = archive.ReadText(PackArchive.ManifestEntryName);
                                if (text != null) json = Newtonsoft.Json.Linq.JObject.Parse(text);
                            }
                            if (json != null)
                            {
                                entry.PackId = (string)json["packId"] ?? entry.DirName;
                                entry.GameVersion = (string)json["gameVersion"] ?? "";
                                entry.Version = (string)json["version"] ?? "";
                                entry.ForgeVersion = (string)json["forgeVersion"] ?? "";
                                entry.Language = SMSModForge.Shared.PackTexts.LanguageOf(json);
                                entry.IsValid = !string.IsNullOrEmpty(entry.PackId);
                                // What it changes of the game's, for the pack
                                // list's clash warning: read off the manifest
                                // already parsed, only when the list asks.
                                if (withChanges) entry.Changes = SMSModForge.Shared.PackConflicts.Of(json);
                                // Its icon, read only when the manifest says it has one.
                                if (json[SMSModForge.Shared.PackIcon.Field] != null)
                                    entry.Icon = archive.ReadBytes(SMSModForge.Shared.PackIcon.File);
                            }

                            // Read whether or not the manifest made sense: a
                            // pack whose JSON is broken still has whatever
                            // translation files it shipped with.
                            entry.Translations = TranslationsIn(archive);
                        }
                        catch
                        {
                            // Bad JSON inside the archive - IsValid stays false.
                        }
                        finally
                        {
                            archive.Dispose();
                        }
                    }

                    read[smspack] = entry;
                    candidates.Add(new SMSModForge.Shared.PackInstallScan.Candidate(
                        smspack, entry.IsValid ? entry.PackId : ""));
                }

                // Pass two: the same rule the loader uses, so the menu cannot
                // say one thing while the game does another.
                foreach (var live in SMSModForge.Shared.PackInstallScan.Resolve(candidates))
                {
                    var entry = read[live.Path];
                    if (live.IsDuplicated)
                        entry.ShadowedIn = SMSModForge.Shared.PackInstallScan.FolderName(
                            live.Shadowed[0]);
                    result.Add(entry);
                }
            }
            catch { /* I/O errors: just return what we have */ }
            return result;
        }

        /// <summary>
        /// The language codes a pack archive carries a translation file for.
        /// <para/>
        /// Read from the entry table rather than from the manifest, because the
        /// files are what the runtime lays over the pack when somebody plays
        /// it. A manifest that claimed a language whose file was never exported
        /// would put the menu and the game at odds, which is the one thing the
        /// menu exists not to do.
        /// </summary>
        private static System.Collections.Generic.List<string> TranslationsIn(PackArchive archive)
        {
            var codes = new System.Collections.Generic.List<string>();
            if (archive == null) return codes;

            string folder = SMSModForge.Shared.PackTexts.Folder + "/";
            foreach (string path in archive.Paths)
            {
                if (path == null) continue;
                // Zip entries are written with forward slashes, but a pack
                // built by something that used the platform's separator would
                // carry the other one, and a folder check that missed it would
                // report the pack as having no translations at all.
                string normalised = path.Replace('\\', '/');
                if (!normalised.StartsWith(folder, System.StringComparison.OrdinalIgnoreCase)) continue;
                if (!normalised.EndsWith(SMSModForge.Shared.PackTexts.Extension,
                                         System.StringComparison.OrdinalIgnoreCase)) continue;

                string code = System.IO.Path.GetFileNameWithoutExtension(normalised);
                if (!string.IsNullOrEmpty(code) && !codes.Contains(code)) codes.Add(code);
            }
            return codes;
        }

        /// <summary>
        /// Walk the cloned banner's components for one named
        /// "TextMeshProUGUI" — the type the vanilla menu prototype
        /// uses. Component-name lookup keeps the plugin off a
        /// compile-time TextMeshPro reference (the assembly may live
        /// in a different DLL across Unity versions).
        /// </summary>
        private static Component FindTmpText(GameObject go)
        {
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null) continue;
                string n = c.GetType().Name;
                if (n == "TextMeshProUGUI" || n == "TextMeshPro" || n == "TMP_Text")
                    return c;
            }
            return null;
        }

        /// <summary>
        /// Was the GameStart-scene main-menu banner injected already
        /// for this scene visit? Reset by <see cref="OnSceneLoaded"/>
        /// so leaving and re-entering the menu re-adds it (Unity
        /// destroys our cloned text along with the menu canvas).
        /// </summary>
        private static bool _menuBannerAdded;

        /// <summary>The game's build, as its main menu says it ("1.8E"), for the
        /// record in each save; empty until the menu has been read.</summary>
        internal static string GameBuild = "";

        /// <summary>The ids of the packs installed, whether switched on or not.</summary>
        internal static HashSet<string> InstalledPackIds()
        {
            var ids = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var p in DiscoverPacks())
                if (p.IsValid && !string.IsNullOrEmpty(p.PackId)) ids.Add(p.PackId);
            return ids;
        }

        /// <summary>Where the banner went, and the font it is in: the language
        /// menu is built beside it, in the same font.</summary>
        private static Transform _menuRoot;
        private static TMPro.TMP_FontAsset _menuFont;

        /// <summary>
        /// Take the banner down and put it up again - after a language is
        /// chosen on the menu, so the pack list and its tags are in it.
        /// </summary>
        private void RedrawMenuBanner()
        {
            if (_menuRoot == null) return;
            for (int i = _menuRoot.childCount - 1; i >= 0; i--)
            {
                var child = _menuRoot.GetChild(i);
                if (child.name.StartsWith("SMSModForgeBanner_", System.StringComparison.Ordinal))
                    UnityEngine.Object.Destroy(child.gameObject);
            }
            _menuBannerAdded = false;
            TryInjectMenuBanner();
        }

        /// <summary>How much of each installed pack a player reads in
        /// <paramref name="code"/> - for the warning after choosing it.</summary>
        private static List<SMSModForge.Shared.LanguageChoice.Coverage> CoverageIn(string code)
        {
            var result = new List<SMSModForge.Shared.LanguageChoice.Coverage>();
            foreach (var p in DiscoverPacks())
            {
                if (!p.IsValid || string.IsNullOrEmpty(p.Path)) continue;
                // Switched off, it is not played in any language.
                if (!PackSwitchSetting.IsOn(p.PackId)) continue;
                var archive = PackArchive.TryOpen(p.Path, null);
                if (archive == null) continue;
                try
                {
                    string text = archive.ReadText(PackArchive.ManifestEntryName);
                    if (text == null) continue;
                    var manifest = Newtonsoft.Json.Linq.JObject.Parse(text);
                    var files = new Dictionary<string, System.Func<SMSModForge.Shared.TextFile>>(
                        System.StringComparer.OrdinalIgnoreCase);
                    foreach (var file in SMSModForge.Shared.PackTexts.Files(archive.Paths))
                    {
                        string path = file.Value;
                        files[file.Key] = () =>
                        {
                            string words = archive.ReadText(path);
                            return words == null ? null : SMSModForge.Shared.TextFile.Parse(words);
                        };
                    }
                    result.Add(SMSModForge.Shared.LanguageChoice.Of(p.DisplayLabel, manifest, code, files));
                }
                catch (System.Exception ex)
                {
                    Log?.LogWarning("[SMSModForge.PackPlugin] Language menu: " + p.DisplayLabel
                                    + " could not be counted: " + ex.Message);
                }
                finally
                {
                    archive.Dispose();
                }
            }
            result.Sort((a, b) => string.Compare(a.Pack, b.Pack, System.StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>Per-frame systems that have failed, each reported once.</summary>
        private readonly HashSet<string> _failedSystems = new HashSet<string>();

        /// <summary>
        /// A per-frame system threw: said once, and the rest of the frame goes
        /// on. The system is tried again next frame - a failure that was one
        /// frame's bad luck recovers by itself.
        /// </summary>
        private void FailedThisFrame(string system, System.Exception ex)
        {
            if (_failedSystems.Add(system))
                Logger.LogError("[SMSModForge.PackPlugin] " + system + " failed; it is skipped for this frame "
                                + "and everything after it still runs. Reported once. " + ex);
        }

        private void Update()
        {
            // Once XUnity.AutoTranslator has started, if it is there.
            XUnityLink.Hook();
            // The game's saves and loads, followed in every scene: a new game's
            // first save is made on the title scene.
            try { GameSaves.Tick(); } catch (System.Exception ex) { FailedThisFrame("Following the game's saves", ex); }
            // The GameStart scene init: poll for the main-menu text
            // prototype to appear, then drop our pack-status banner
            // next to it. Pure diagnostics — same shape as the host mod's
            // CreateModHeader, no per-frame work after the inject.
            if (currentScene.name == "GameStart")
            {
                if (!_menuBannerAdded) TryInjectMenuBanner();
                else
                {
                    LanguageMenu.Update(_menuRoot, _menuFont);
                    try { MainMenuNotice.Tick(_menuFont); } catch (System.Exception ex) { FailedThisFrame("Main-menu notice", ex); }
                }
#if DEBUG
                LayoutDump.WatchMenu(Logger);
#endif
                return;
            }
            if (currentScene.name != "CoreGameScene") return;
            if (loaded)
            {
                // Input first, before anything that can read a condition.
                // Edges are true for one sampled frame, so every consumer in
                // this frame has to be looking at the same sample — and rules
                // deliberately skip frames further down, which is exactly why
                // this cannot be left to Input.GetKeyDown at the point of use.
                // Each system in its own guard, below, down to the dialogues: one
                // throwing used to end the whole frame, every frame - and a
                // wallpaper button, which starts hidden and is only ever shown
                // from further down, then never appeared (a player's report,
                // 2026-09-27, where no other cause was found). Logged once per
                // system, so a failure every frame does not flood the log.
                try { InputRuntime.Sample(); } catch (System.Exception ex) { FailedThisFrame("Input", ex); }
                // Slot-switch detection first — every variable Tick below
                // reads pack state, so we want the file backing it to
                // match the currently-active NanoSave slot.
                try { TickSaveSlot(); } catch (System.Exception ex) { FailedThisFrame("Save slot check", ex); }
                // The game's conversations as they end, before any condition below asks whether one was played.
                try { GameCalendar.Follow(); } catch (System.Exception ex) { FailedThisFrame("The conversations played", ex); }
                // Which track plays, whoever switched to it, before any action below asks for the one before it.
                try { MusicNow.Follow(); } catch (System.Exception ex) { FailedThisFrame("The track playing", ex); }
                // The rest of any action list that was waiting - a Wait, or a
                // transition until the screen is covered (ActionSequence).
                try { ActionSequence.Tick(); } catch (System.Exception ex) { FailedThisFrame("Waiting actions", ex); }
                try { TickDailyCatchUp(); } catch (System.Exception ex) { FailedThisFrame("Daily catch-up", ex); }
                try { TickSleepAutosave(); } catch (System.Exception ex) { FailedThisFrame("Sleep autosave", ex); }
                try { TickLevelRefresh(); } catch (System.Exception ex) { FailedThisFrame("Level refresh", ex); }
                try { NavigatorRuntime.Tick(); } catch (System.Exception ex) { FailedThisFrame("Navigator buttons", ex); }
                try { RadialButtonRuntime.Tick(); } catch (System.Exception ex) { FailedThisFrame("Radial buttons", ex); }
                try { GameMapRuntime.Tick(); } catch (System.Exception ex) { FailedThisFrame("The game's map buttons", ex); }
                // Activate vanilla weather particles on active pack levels that
                // declared a weatherType (Inside/Outside) — the pack-place
                // equivalent of the per-level loop vanilla levels get natively.
                try { WeatherRuntime.Tick(); } catch (System.Exception ex) { FailedThisFrame("Weather", ex); }
                // Fire per-place onEnter/onExit action groups on level
                // activation edges — BEFORE the dialogue dispatchers tick, so
                // variables a hook sets are visible to dialogue conditions on
                // the same frame the level activates.
                for (int i = 0; i < _contexts.Count; i++)
                {
                    try { LevelHooksRuntime.Tick(_contexts[i]); }
                    catch (System.Exception ex) { FailedThisFrame("Level hooks of " + _contexts[i].PackId, ex); }
                }
                // Per-frame wallpaper unlock-condition re-evaluation —
                // each pack's selector buttons appear the moment their
                // unlock condition flips true.
                for (int i = 0; i < _contexts.Count; i++)
                {
                    try { _contexts[i].Wallpapers?.Tick(Logger); }
                    catch (System.Exception ex) { FailedThisFrame("Wallpapers of " + _contexts[i].PackId, ex); }
                }
                // The packs' effects: played and stopped by their conditions, and gone when done.
                for (int i = 0; i < _contexts.Count; i++)
                {
                    try { EffectRuntime.Tick(_contexts[i]); }
                    catch (System.Exception ex) { FailedThisFrame("Effects of " + _contexts[i].PackId, ex); }
                }
                // ...and every mod's wallpaper buttons kept on the screen, however
                // many there are.
                try { WallpaperListFit.Tick(Logger); } catch (System.Exception ex) { FailedThisFrame("Wallpaper list", ex); }
                // The wallpaper the loaded save was made with, wherever its mod puts it now. Once the game has given
                // the save's variables back: before that its number is not the save's.
                if (SaveBound && _vanillaVarsReady)
                {
                    try { WallpaperMemory.Tick(_contexts, Logger); }
                    catch (System.Exception ex) { FailedThisFrame("The chosen wallpaper", ex); }
                }
                // Speaker-name colours, for whatever conversation is on screen
                // rather than only the pack's own. Costs a reference compare
                // per frame until a speech UI this has not painted turns up.
                try { SpeechColorApplier.Tick(_contexts, Logger); } catch (System.Exception ex) { FailedThisFrame("Speaker colours", ex); }
                // ...and the typing voice, for anyone whose Actor asset was not
                // loaded yet when the pack was. Free once they have all been
                // found, which is the ordinary case.
                try { VanillaVoiceOverrides.Tick(Logger); } catch (System.Exception ex) { FailedThisFrame("Typing voices", ex); }
                try { NewNames.Tick(Logger); } catch (System.Exception ex) { FailedThisFrame("New names", ex); }
#if DEBUG
                // Measure the dialogue box once, the first time one is up.
                var speechForLayout = GameCreator.Runtime.Dialogue.UnityUI.SpeechUI.Current;
                if (speechForLayout != null) LayoutDump.Speech(speechForLayout, Logger);
#endif
                // ...and the journal's subtask counters, for the same reason:
                // its row templates load with the journal, which is after the
                // pack that needs them.
                try { SubtaskCounters.Tick(Logger); } catch (System.Exception ex) { FailedThisFrame("Journal counters", ex); }
                // ...and the Starmaker gallery's pack rows, which cannot be
                // built until the Starmaker screen has loaded.
                try { StarmakerGallery.Tick(Logger); } catch (System.Exception ex) { FailedThisFrame("Starmaker gallery", ex); }
                try { VanillaSceneExtensions.Tick(Logger); } catch (System.Exception ex) { FailedThisFrame("Game scenes' gallery pictures", ex); }
                for (int i = 0; i < _dispatchers.Count; i++)
                {
                    try { _dispatchers[i].Tick(); }
                    catch (System.Exception ex) { FailedThisFrame("Dialogues", ex); }
                }
                // Cross-pack fire: each dispatcher only nominates its best
                // candidate; the actual start happens here after comparing
                // Priority across every loaded pack. Without this, an
                // earlier-loaded pack's priority-0 dialogue would always beat a
                // later pack's priority-100 one.
                //
                // Ties go to the pack first in the ALPHABET - which is what load
                // order gave them before players could arrange the list (1.7.0).
                // The list is about whose changes to the game show; moving a
                // pack in it must not change which conversation plays.
                {
                    DialogueDispatcher fireFrom = null;
                    DialogueBuilder.BuiltDialogue fireWhat = null;
                    for (int i = 0; i < _dispatchers.Count; i++)
                    {
                        var c = _dispatchers[i].PeekEligible();
                        if (c == null) continue;
                        if (fireWhat == null || c.Priority > fireWhat.Priority
                            || (c.Priority == fireWhat.Priority
                                && SMSModForge.Shared.PackOrder.DialogueTie(_dispatchers[i].PackId, fireFrom.PackId) < 0))
                        {
                            fireWhat = c;
                            fireFrom = _dispatchers[i];
                        }
                    }
                    if (fireFrom != null) fireFrom.FireEligible(fireWhat);
                }
                // After dialogues, run integration rules — any
                // variable a dialogue node just mutated is visible to
                // the rule's conditions on the same frame.
                //
                // …but not before the vanilla save has been applied. See
                // VanillaDaySettled: until the globals stop moving, every
                // vanilla condition answers from uninitialised values that look
                // real. Rules are edge-triggered and their actions stick, so a
                // rule that fires in that window is wrong for the rest of the
                // day with nothing to correct it. Holding them for the few
                // frames it takes costs nothing — every trigger mode either
                // re-tests next frame or is a one-shot that is armed, not
                // consumed, while we wait.
                //
                // Deliberately NOT applied to the condition-gated GameObjects
                // below: those recompute from scratch every frame, so they
                // self-correct the moment the data is good.
                if (VanillaDaySettled())
                {
                    // The warning about this save goes up over the settled game,
                    // and rules and quests wait for the player's answer: going on
                    // is what makes the packs' changes this save's.
                    SaveLoadWarning.ShowIfPending(Logger);
                    bool answered = !SaveLoadWarning.IsWaiting;

                    // A loaded save whose quests lost tasks is put back on its
                    // feet once, a little after the save has settled.
                    if (answered && _lastSeenSlot > 0 && _repairWait > 0 && --_repairWait == 0)
                    {
                        try { VanillaQuestEdits.RepairOnce(Logger); }
                        catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Quest repair failed: " + ex); }

                        // And the pack's own quests that have tasks this save
                        // had not seen when it finished them.
                        try { QuestGrowthRuntime.Apply(_contexts, Logger); }
                        catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Checking finished quests for new tasks failed: " + ex); }
                    }

                    int daysPassed = ConditionEvaluator.CurrentRollDay();
                    int weekday = (int)GameVariableBridge.GetNumber("Day");
                    for (int i = 0; i < _contexts.Count && answered; i++)
                    {
                        // …and not while the calendar has moved ahead of the
                        // pack's own daily refresh. The day flips when the player
                        // picks Sleep; the refresh lands at the turnover, on the
                        // far side of the morning sequence. Ticking in between
                        // means firing edges against yesterday's variables and
                        // having them wiped. See DailyRefreshPending.
                        if (DailyRefreshPending(_contexts[i], daysPassed, weekday)) continue;
                        _contexts[i].UpdateRules?.Tick(_contexts[i], Logger);
                        // Quests after rules, so a variable a rule just set is
                        // seen by a quest's conditions on the same frame. Held by
                        // the same gates: completing a task is permanent, and a
                        // condition passing on unsettled values would be too.
                        _contexts[i].Quests?.Tick(_contexts[i], Logger);
                        // And the game's own start and reset places this pack
                        // has taken over.
                        QuestPlaceRules.Tick(_contexts[i], Logger);
                    }
                }

                // Then the condition-gated GameObjects, so an object whose
                // gate reads a variable a rule just wrote settles on the same
                // frame rather than a frame late.
                for (int i = 0; i < _contexts.Count; i++)
                    _contexts[i].Gates?.Tick(_contexts[i], Logger);

#if DEBUG
                // F12 → dump condition state for every dialogue flagged
                // "Set for condition debugging" in the editor. Legacy Input
                // (available in this game); if a future build disables the
                // legacy manager, fail once and stop probing.
                //
                // Debug builds only, and that is the whole point: these are
                // diagnostics for whoever is developing the plugin, not
                // features. Shipped, they are three function keys a player can
                // press by accident that write megabytes of scene dump into
                // their game folder. They were shipped, up to and including
                // 1.2.0.
                if (!_conditionDebugKeyBroken)
                {
                    try
                    {
                        if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F12))
                            for (int i = 0; i < _dispatchers.Count; i++)
                                _dispatchers[i].DumpConditionDebug();

                        // What the scripts on screen are actually holding. The
                        // key rather than a path in a config file because the
                        // point is to catch a screen while it is up: the answer
                        // wanted is usually inside whatever is open right now,
                        // and its path is the thing not known yet.
                        if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F11))
                            DumpScriptsOnScreen();

                        // Just the dialogues, active or not: the whole scene at
                        // the depth a dialogue graph needs is mostly noise.
                        if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F10))
                            DumpDialogues();

                        // The quest journal, shape and scripts. Its own key
                        // because it is off at load and never on screen, so
                        // neither F11 nor F10 can reach it - and because what
                        // a Quests tab has to generate is exactly what this
                        // subtree turns out to be.
                        //
                        // F8 and not F9: a debug build of the diagnostics
                        // plugin binds F9 to its bust scan, and one keypress
                        // running two unrelated scans is how a dump gets read
                        // as the wrong one's output. F10-F12 collide with
                        // that plugin and with RuntimeUnityEditor too; F8
                        // collides with nothing installed.
                        if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F8))
                            QuestJournalDump.Write(Logger);

                        // The Starmaker photo system: the photos manager and
                        // the gallery, shape and scripts. Its own key for the
                        // same reason as F8 - both subtrees are switched off
                        // at load, so neither F11 nor F10 can reach them, and
                        // what a photo tick box would have to switch is
                        // exactly what this turns out to be.
                        //
                        // F6 and not F7: UnityExplorer opens on F7, and two
                        // things on one key is how a dump gets read as the
                        // wrong one's output - or, worse, goes unnoticed
                        // because a window opened over it.
                        if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F6))
                            PhotoSystemDump.Write(Logger);
                    }
                    catch (System.Exception)
                    {
                        _conditionDebugKeyBroken = true;
                        Logger.LogWarning("[SMSModForge.PackPlugin] Legacy Input unavailable — F12 condition debugging disabled.");
                    }
                }
#endif
                return;
            }

            var bustManager = GameObject.Find("2_Bust_Manager")?.transform;
            var baseBust = bustManager?.Find("Anna_YellowSexy")?.gameObject;
            if (bustManager == null || baseBust == null) return;

            try { LoadAllPacks(bustManager, baseBust); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] LoadAllPacks failed: " + ex); }
            finally
            {
                loaded = true;
                Logger.LogInfo("----- SMSMODFORGE PACK PLUGIN LOADED -----");
            }

            // No save loaded into this scene: a new game. A load sets the game's
            // loaded slot before it brings this scene up, so it is known here.
            if (VanillaSaveSlot.Current < 1)
            {
                try { StartNewGame(); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Starting the packs' new game failed: " + ex); }
            }
        }

        /// <summary>
        /// The packs start a new game: each mints its daily-roll seed, the first
        /// day is caught up like a loaded save's (<see cref="TickDailyCatchUp"/>),
        /// and the game's first save - made on the title scene before any pack
        /// ran - gets the packs' starting state (<see cref="GameSaves.NewGameStarted"/>).
        /// </summary>
        private void StartNewGame()
        {
            _newGameSession = true;
            foreach (var c in _contexts)
                c.Vars?.BeginNewGame();
            GameSaves.NewGameStarted();
            Logger.LogInfo("[SMSModForge.PackPlugin] No save was loaded: the packs start a new game.");
        }

        /// <summary>
        /// Sprite-focus enforcement lives in LateUpdate on purpose: the
        /// vanilla <c>SpriteManager</c> on <c>2_Bust_Manager</c> re-assigns
        /// its registered busts' sorting orders from its own <c>Update</c>
        /// (<c>UpdateSortingOrders</c> / <c>ApplySortingOrder</c>), stomping
        /// the focus bump. Re-applying after every Update — but before
        /// rendering — means the focused orders are what actually draw.
        /// </summary>
        private void LateUpdate()
        {
            if (!loaded || currentScene.name != "CoreGameScene") return;
            for (int i = 0; i < _contexts.Count; i++)
                _contexts[i].Actors?.EnforceSpriteFocus();
            // After everything the frame's rules and lines have asked of it.
            try { CameraControls.Tick(); } catch (System.Exception ex) { FailedThisFrame("Camera controls", ex); }
        }

        /// <summary>
        /// Turn the packs' day when the player sleeps, at the moment the game's
        /// new day begins: the morning's save.
        /// <para/>
        /// The trigger is deliberately NOT the in-game <c>Day</c> number
        /// changing: that ticks over earlier in the sleep sequence, well before
        /// the morning's choice and its event, and refreshing there let rules
        /// act on a day that had not begun. Instead we keep the host mod's
        /// SaveManager gate - latch when the post-sleep <c>AfterSleepEvents</c>
        /// canvas activates, then turn the day the instant the <c>Saved</c>
        /// notice appears. Requiring the latch first means a save from the menu
        /// mid-day (which shows the notice too) turns nothing.
        /// <para/>
        /// At the turn, for every pack we (1) apply Daily / DailyRandom refresh
        /// policies and (2) arm OnDayChange integration rules (they fire on a
        /// following Tick). The game's save itself is followed by
        /// <see cref="GameSaves"/>, which writes the packs into a save made this
        /// morning once their day has turned and its rules have run (2.0.0:
        /// before, this was where the packs were written, always to slots 1 and
        /// 2, from a wrong reading of the game).
        /// </summary>
        private void TickSleepAutosave()
        {
            // Resolve + cache the two gate objects. Both normally sit inactive,
            // so we reach them through an active parent + Transform.Find
            // (GameObject.Find skips inactive objects). Paths match
            // the host mod's Core: 9_MainCanvas/AfterSleepEvents and
            // 6_Effects/Effect_Canvas/Game_Saved/Saved.
            if (_afterSleepEvents == null)
            {
                var mainCanvas = GameObject.Find("9_MainCanvas");
                _afterSleepEvents = mainCanvas != null
                    ? mainCanvas.transform.Find("AfterSleepEvents")?.gameObject : null;
            }
            if (_savedUI == null)
            {
                var effects = GameObject.Find("6_Effects");
                _savedUI = effects != null
                    ? effects.transform.Find("Effect_Canvas/Game_Saved/Saved")?.gameObject : null;
            }
            if (_afterSleepEvents == null || _savedUI == null) return;

            // Stage 1 — the after-sleep sequence has begun; latch it so the
            // upcoming Saved-UI flash is attributed to a sleep, not a manual save.
            //
            // activeInHierarchy, not activeSelf: "is this on screen" is a
            // question about the whole ancestor chain, and the game may show or
            // hide either of these by switching a PARENT. Reading the object's
            // own flag then reports a panel as visible while it is not, and
            // misses the moment it goes away.
            if (_afterSleepEvents.activeInHierarchy && !_afterSleepProc)
            {
                _afterSleepProc = true;
                // The game's morning save comes in this sequence, before the
                // packs' day turns: it is written again once it has.
                GameSaves.MorningBegan();
            }

            bool savedActive = _savedUI.activeInHierarchy;

            // Stage 2 — GAMEPLAY turnover, the moment the Saved UI appears.
            //
            // This is the host mod's gate: SaveManager latches on
            // afterSleepEvents and runs its turnover when the Saved UI appears,
            // not when it goes away. Doing our day-change work at the END of
            // the flash instead left several seconds in which the player has
            // control while every Daily variable still holds yesterday's value
            // — long enough to walk into a room, or open the map, and act on
            // state that is about to change underneath them.
            //
            // Nothing the host writes here is a Daily variable, so running the
            // refresh alongside its turnover cannot clobber it.
            int daysPassed = ConditionEvaluator.CurrentRollDay();
            if (savedActive && _afterSleepProc && daysPassed != _turnoverDaysPassed)
            {
                _turnoverDaysPassed = daysPassed;

                // Read the day HERE, where the host mod reads it, and carry the
                // answer to the follow-up commit. Deciding "is it Monday" at
                // that later commit instead gated the weekly backup on a
                // reading taken seconds after the daily one it is supposed to
                // accompany — the two could disagree, and slot 2 would be
                // skipped on a day slot 1 was written.
                _sleepDay = (int)GameVariableBridge.GetNumber("Day");
                foreach (var c in _contexts)
                {
                    // THE day boundary, as far as a pack is concerned: gameplay
                    // unlocks here, so this is where the new day's Daily values
                    // have to be in place. It is also what releases the rules —
                    // DailyRefreshPending has been holding them since the calendar
                    // moved, and stamping the day lets them tick later in this
                    // same frame, against a world that is now wholly today's.
                    EnsureDayRefreshed(c, daysPassed, _sleepDay, "sleep turnover");
                }

                // The morning's save goes in once the day has settled (stage 4).
                _pendingCommitFrame = Time.frameCount + SecondCommitFrames;
            }

            // Stage 4 — a moment later, the packs' new day goes into the save
            // the game made this morning. It waits for what lands DURING the
            // sequence — the host mod's own turnover writes pack variables
            // through ModForgeBridge into this store, and the OnDayChange rules
            // armed above repopulate schedules a tick later.
            //
            // Two frames later, not when the Saved UI goes away. That UI stands
            // for around two seconds, all of which the player could spend
            // quitting with these values unwritten, and it may be dismissed by
            // a parent going inactive — in which case the old falling-edge test
            // never fired and this pass simply never ran. Two frames covers
            // every writer there actually is; see SecondCommitFrames. (Until
            // 2.0.0 the packs were written here AND at the turn; once is enough
            // two frames apart, and each write of a dozen packs costs the disk
            // a few hundred milliseconds.)
            if (_pendingCommitFrame < 0 || Time.frameCount < _pendingCommitFrame) return;
            _pendingCommitFrame = -1;
            _afterSleepProc = false;

            CommitSleepSave();
            _sleepDay = -1;
        }

        /// <summary>
        /// The packs' day has turned and its rules have run: every slot the
        /// game saved this morning gets the packs as they are now
        /// (<see cref="GameSaves.MorningLanded"/>). Before 2.0.0 this wrote
        /// slot 1, and slot 2 on a Monday, whatever the game had saved.
        /// </summary>
        private void CommitSleepSave()
        {
            Logger.LogInfo("[SMSModForge.PackPlugin] Player slept (now day " + (_sleepDay >= 0 ? _sleepDay : (int)GameVariableBridge.GetNumber("Day"))
                           + ") — the packs' new day goes into the save the game made this morning.");
            GameSaves.MorningLanded("the packs' new day");
        }

        /// <summary>
        /// Print every DailyChance gate's outcome for the current in-game
        /// day, mirroring the DailyRandom re-roll lines the variable store
        /// logs. Uses the same <see cref="ConditionEvaluator.StableRoll"/> the
        /// conditions call, so what's printed is exactly what they'll compare
        /// against all day.
        /// </summary>
        private void LogDailyChances(PackContext c)
        {
            if (c?.DailyChances == null || c.DailyChances.All.Count == 0) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            int rollDay = ConditionEvaluator.CurrentRollDay();
            foreach (var e in c.DailyChances.All)
            {
                float roll = ConditionEvaluator.StableRoll(c.PackId, e.Id, rollDay, c.Vars?.RollSeed ?? 0) * 100f;
                ConditionEvaluator.MarkRollLogged(c.PackId, e.Id, rollDay);
                Logger.LogInfo("[SMSModForge.PackPlugin] " + c.PackId + ": DailyChance " + e.Label +
                               " (" + e.Percent.ToString("0.##", inv) + "%) — rolled " +
                               roll.ToString("0.#", inv) + "% → " + (roll < e.Percent ? "PASS" : "fail") +
                               " for day " + rollDay + ".");
            }
        }

        /// <summary>
        /// Bind the pack stores to the active NanoSave slot ONCE per
        /// CoreGameScene — the first frame the slot reads valid — mirroring
        /// the host mod's SaveManager, which reads <c>SlotLoaded</c> a single
        /// time in its load coroutine and never rebinds afterwards.
        /// <see cref="PackVariableStore.SetActiveSlot"/> resets each store to
        /// declared defaults then overlays the slot's persisted file.
        /// <para/>
        /// Binding only READS: the stores are written when the game saves
        /// (<see cref="GameSaves"/>), never on a slot change. Loading a
        /// different save reloads the scene, which resets the latch in
        /// <see cref="OnSceneLoaded"/> and rebinds here. A new game never binds:
        /// the game reports no loaded slot until a save is loaded
        /// (<see cref="StartNewGame"/>).
        /// </summary>
        /// <summary>Reserved key for the player. Fixed so a dialogue in any
        /// pack addressing "you" reaches the same speaker; see
        /// CharacterDef.PlayerKey on the editor side.</summary>
        private const string PlayerCharacterKey = "player";

        private void TickSaveSlot()
        {
            if (_lastSeenSlot > 0) return;       // already bound this scene
            int slot = VanillaSaveSlot.Current;
            if (slot <= 0) return;               // slot not ready yet — wait

            foreach (var c in _contexts)
            {
                if (c.Vars == null) continue;
                try { c.Vars.SetActiveSlot(slot); }
                catch (System.Exception ex)
                {
                    Logger.LogError("[SMSModForge.PackPlugin] SetActiveSlot(" + slot +
                                    ") failed for pack " + c.PackId + ": " + ex.Message);
                }
            }

            _lastSeenSlot = slot;
            Logger.LogInfo("[SMSModForge.PackPlugin] Bound pack saves to slot " + slot +
                           " (NANOSAVE_" + slot.ToString("D4") + ").");

            // What the save holds for packs not running now, kept for every
            // save made from it.
            try
            {
                var running = new List<string>();
                foreach (var c in _contexts)
                    if (c?.Vars != null) running.Add(c.PackId);
                SaveCarry.Capture(SavesRoot, slot, running, Logger);
            }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Reading the save's other packs failed: " + ex); }

            // A save was loaded: is there anything the player should hear
            // before playing it with these packs?
            try { SaveLoadWarning.Check(slot, _contexts, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Save check failed: " + ex); }
        }

        /// <summary>
        /// Close the gap when a save was loaded whose Daily variables never got
        /// their refresh committed.
        /// <para/>
        /// The refresh runs on sleeping and reaches disk on the commit that
        /// follows. If that commit never landed — a crash, or quitting while
        /// the save flash was up — the file still holds the previous day's
        /// values, and nothing else would ever reset them: loading restores the
        /// file verbatim, and the next refresh is a whole sleep away. So each
        /// store records the day its refresh last ran for, and a mismatch
        /// against the day actually being played is closed here, once, on the
        /// first frame the day reads valid after binding.
        /// <para/>
        /// A new game (<see cref="_newGameSession"/>) is caught up the same way
        /// on its first day (day 0 of the game): its packs have no day
        /// recorded (<see cref="Shared.DayRefreshKey.Never"/>), every value is
        /// at its default already, and the day's rules are armed.
        /// </summary>
        private void TickDailyCatchUp()
        {
            if (_dailyCatchUpDone || (_lastSeenSlot <= 0 && !_newGameSession)) return;

            // The slot binds BEFORE the game restores its globals, so the
            // calendar has to be allowed to settle first — a "day > 0" test
            // isn't enough, because the uninitialised day reads 1. Committing
            // early ran a refresh for the wrong day and wiped a day's worth of
            // schedule state. See VanillaDaySettled.
            if (!VanillaDaySettled()) return;

            int weekday = (int)GameVariableBridge.GetNumber("Day");
            if (weekday <= 0) return;          // calendar not readable yet — try again next frame
            int daysPassed = ConditionEvaluator.CurrentRollDay();
            _dailyCatchUpDone = true;

            foreach (var c in _contexts)
            {
                // Report the day's gates whether or not the refresh was owed.
                // A refresh prints them itself, so this covers the other case:
                // a session that starts mid-day never passes through a turnover,
                // and the outcomes hold for the rest of the day.
                if (!EnsureDayRefreshed(c, daysPassed, weekday, _newGameSession ? "new game" : "loaded save"))
                    LogDailyChances(c);
            }
        }

        /// <summary>
        /// Per-frame poll for every level token any pack's
        /// <c>LevelRandom</c> variable depends on. On an inactive→active
        /// edge the owning pack's <see cref="PackVariableStore.RefreshOnLevelEnter"/>
        /// is fired, re-rolling every variable scoped to that token. This is
        /// the generalised port of the host mod's <c>Places.Update</c> rolls
        /// (<c>MyDailyRandom</c> — both keyed
        /// on the <em>level</em> GameObject's <c>activeSelf</c>, not the
        /// roomtalk): the rolled number sticks for the visit, the next
        /// entry rolls fresh.
        /// </summary>
        private void TickLevelRefresh()
        {
            if (!_levelWatchesBuilt) BuildLevelWatches();
            if (_levelWatches.Count == 0) return;

            for (int i = 0; i < _levelWatches.Count; i++)
            {
                var w = _levelWatches[i];
                if (w.Target == null) continue;          // unresolved token — skipped quietly
                bool nowActive = w.Target.activeInHierarchy;
                if (nowActive && !w.WasActive)
                {
                    // inactive → active edge: re-roll only the owning pack's
                    // matching variables. Per-pack scoping avoids stomping
                    // a sibling pack that re-uses the same place key.
                    w.OwnerPack.Vars?.RefreshOnLevelEnter(w.Token);
                }
                w.WasActive = nowActive;
            }
        }

        /// <summary>
        /// One-time scan after dialogue runtime build: collect each pack's
        /// level-scope tokens and resolve each to its level GameObject
        /// (under <c>5_Levels</c>). Resolution mirrors the
        /// <c>LevelActive</c> condition: <c>place:&lt;key&gt;</c> goes
        /// through <see cref="PlaceRegistry"/> with the declaring pack's
        /// id, <c>vanilla:&lt;goName&gt;</c> resolves to a direct child
        /// of <c>5_Levels</c>, and bare tokens are accepted for legacy /
        /// hand-edited manifests. Initial <c>WasActive</c> is seeded from
        /// the current state so a scope already active at load time
        /// doesn't trigger a spurious re-roll (Declare already rolled).
        /// </summary>
        private void BuildLevelWatches()
        {
            _levelWatches.Clear();
            var level5 = GameObject.Find("5_Levels")?.transform;
            foreach (var c in _contexts)
            {
                if (c.Vars == null) continue;
                foreach (var token in c.Vars.EnumerateLevelScopes())
                {
                    var go = ResolveLevelTarget(token, c.PackId, level5);
                    _levelWatches.Add(new LevelScopeWatch
                    {
                        OwnerPack = c,
                        Token = token,
                        Target = go,
                        WasActive = go != null && go.activeInHierarchy,
                    });
                    if (go == null)
                        Logger.LogWarning("[SMSModForge.PackPlugin] LevelRandom variable in '" +
                                          c.PackId + "' refers to unresolved level scope '" +
                                          token + "' — re-rolls disabled.");
                }
            }
            _levelWatchesBuilt = true;
        }

        /// <summary>
        /// Translate a level token (<c>vanilla:&lt;goName&gt;</c> /
        /// <c>place:&lt;key&gt;</c> / bare name) into the actual level
        /// GameObject under <c>5_Levels</c>. Same shape as the
        /// <c>LevelActive</c> condition evaluator so authoring the same
        /// token in both places resolves to the same level.
        /// <para/>
        /// Exposed <c>internal</c> so the <c>TransitionLevels</c> action
        /// in <see cref="ActionRuntime"/> can resolve its source and
        /// destination tokens through the same path.
        /// </summary>
        internal static GameObject ResolveLevelTarget(string token, string thisPackId, Transform level5)
        {
            if (string.IsNullOrEmpty(token) || level5 == null) return null;
            int colon = token.IndexOf(':');
            if (colon > 0 && colon < token.Length - 1)
                return ResolvePlace(token, thisPackId, level5)?.Level;
            // Bare GO name under 5_Levels (back-compat).
            var t = level5.Find(token);
            return t != null ? t.gameObject : null;
        }

        /// <summary>The place a level token names - its level, where it sits
        /// under <c>5_Levels</c>, its arrival conversation - for what needs more
        /// than the level: a journey. The tokens <see cref="ResolveLevelTarget"/>
        /// takes, a bare level name included.</summary>
        internal static PlaceRegistry.Entry ResolvePlace(string token, string thisPackId, Transform level5)
        {
            if (string.IsNullOrEmpty(token) || level5 == null) return null;
            int colon = token.IndexOf(':');
            if (colon <= 0 || colon == token.Length - 1)
                return PlaceRegistry.Resolve("vanilla:" + token, thisPackId, level5);
            string resolve = token.StartsWith("place:")
                ? "self:" + token.Substring("place:".Length)
                : token;
            var entry = PlaceRegistry.Resolve(resolve, thisPackId, level5);
            return entry?.Level != null ? entry : null;
        }

        private void LoadAllPacks(Transform bustManager, GameObject baseBust)
        {
            // Each picture decoded once for the whole load (1.9.0) - see LoadedArt.
            LoadedArt.Begin();
            try { LoadAllPacksSharingArt(bustManager, baseBust); }
            finally { LoadedArt.End(); }
        }

        private void LoadAllPacksSharingArt(Transform bustManager, GameObject baseBust)
        {
            var files = PackFiles();
            if (files.Count == 0)
            {
                Logger.LogInfo("[SMSModForge.PackPlugin] No *" + PackArchive.FileExtension
                               + " files in " + WhereWeLooked + " — nothing to load.");
                return;
            }

            _sharedSkin = HarvestVanillaDialogueSkin();

            // One pack per id, decided by the same rule the menu banner shows -
            // see PackInstallScan. The two disagreeing would be worse than
            // either being wrong on its own, because the menu would be telling
            // somebody which copy is live while the game loaded the other.
            var read = new Dictionary<string, PackManifest>();
            var candidates = new List<SMSModForge.Shared.PackInstallScan.Candidate>();

            foreach (var smspack in files)
            {
                var manifest = PackManifest.TryLoad(smspack, Logger);
                if (manifest == null) continue;

                read[smspack] = manifest;
                candidates.Add(new SMSModForge.Shared.PackInstallScan.Candidate(
                    smspack, manifest.PackId));
            }

            var manifests = new List<PackManifest>();
            foreach (var live in SMSModForge.Shared.PackInstallScan.Resolve(candidates))
            {
                // Unticked on the main menu. Its data in the save is carried
                // along untouched (see SaveCarry), so switching it back on picks
                // up where it left off.
                if (!PackSwitchSetting.IsOn(live.PackId))
                {
                    Logger.LogInfo("[SMSModForge.PackPlugin] '" + live.PackId
                                   + "' is switched off on the main menu - not loaded.");
                    // Its file let go of, so it can be replaced or removed
                    // while the game runs.
                    try { read[live.Path].Archive?.Dispose(); }
                    catch (System.Exception) { }
                    continue;
                }

                manifests.Add(read[live.Path]);

                // Named rather than silently dropped: a pack that does not load
                // is the worst thing this can do to somebody, and a pack that
                // loads from a file they are not editing is a close second.
                foreach (var ignored in live.Shadowed)
                    Logger.LogWarning("[SMSModForge.PackPlugin] '" + live.PackId
                                      + "' is installed twice. Using " + live.Path
                                      + " and ignoring " + ignored + ".");
            }

            if (manifests.Count == 0)
            {
                Logger.LogInfo("[SMSModForge.PackPlugin] Nothing in " + WhereWeLooked
                               + " could be loaded as a pack.");
                return;
            }

            // In the order the player put them in on the main menu - lower in
            // the list loads later, so its changes to the game's own things are
            // the ones that show (PackOrder). Alphabetical until anybody
            // arranges it, as packs have always loaded.
            {
                var byId = new Dictionary<string, PackManifest>(System.StringComparer.OrdinalIgnoreCase);
                foreach (var m in manifests)
                    if (!string.IsNullOrEmpty(m.PackId) && !byId.ContainsKey(m.PackId)) byId[m.PackId] = m;
                var ordered = new List<PackManifest>();
                foreach (string id in PackOrderSetting.Arrange(byId.Keys)) ordered.Add(byId[id]);
                // Anything the order has no id for still loads, after the rest,
                // as it would have before there was an order.
                foreach (var m in manifests) if (!ordered.Contains(m)) ordered.Add(m);
                manifests = ordered;
                Logger.LogInfo("[SMSModForge.PackPlugin] Load order: "
                               + string.Join(", ", manifests.ConvertAll(m => m.PackId).ToArray()) + ".");
            }

            // Pass 0 — quests. Every pack's at once: the registry replaces the
            // pack quests in the game's catalogue as a set, so registering them
            // one pack at a time would leave only the last pack's.
            //
            // First, because nothing else here needs them and everything that
            // asks about one - a dialogue's start conditions, a rule - should
            // find it on its first frame. The save has already been read by
            // now, which is fine for what a pack quest can hold - see "When to
            // register" on QuestRegistry.
            var questSpecs = new List<QuestSpec>();
            foreach (var m in manifests)
            {
                try { questSpecs.AddRange(QuestRuntime.ReadSpecs(m, Logger)); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Quests could not be read from " + m.PackId + ": " + ex); }
            }
            if (questSpecs.Count > 0)
            {
                try { QuestRegistry.Register(questSpecs, Logger); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Quest registration failed: " + ex); }
            }

            // ...and the tasks packs add to the game's own quests. After the
            // pack quests, so an id check sees everything already in play.
            try { VanillaQuestEdits.Apply(manifests, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Adding tasks to the game's quests failed: " + ex); }

            // ...and the conditions packs take out of the game's own scripts,
            // all packs together, so two packs changing one list agree.
            try { GameGateRuntime.Apply(manifests, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Taking conditions out of the game's scripts failed: " + ex); }

            // Pass 1 — busts.
            foreach (var m in manifests)
            {
                try { BustFactory.BuildAll(m, bustManager, baseBust, Logger); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Busts failed in " + m.PackId + ": " + ex); }

                // ...and the textures this pack replaces on the game's own
                // busts, which are already standing in the scene rather than
                // built here. Same pass so a pack's whole effect on the cast
                // lands before the SpriteManager below is refreshed.
                try { VanillaBustOverrides.ApplyAll(m, bustManager, Logger); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Texture overrides failed in " + m.PackId + ": " + ex); }

                // ...and the voice, for the same reason and on the same terms.
                // A pack's typewriter used to reach only the Actor we mint for
                // its own lines, so a character an author re-voiced sounded
                // re-voiced in the pack's conversations and exactly as before
                // in every scene the game plays itself.
                try { VanillaVoiceOverrides.ApplyAll(m, Logger); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Voice overrides failed in " + m.PackId + ": " + ex); }

                // ...and the new names, every pack's before any line is built: a
                // pack's lines spoken by the game's character take the name too.
                try { NewNames.Collect(m, Logger); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] New names failed in " + m.PackId + ": " + ex); }
            }

            // The game's own Actors, once every pack has said what it calls them.
            try { NewNames.ApplyToGame(Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Renaming the game's characters failed: " + ex); }

            // Refresh the SpriteManager once after all busts are built.
            var spriteManager = bustManager.GetComponent("SpriteManager");
            if (spriteManager != null)
            {
                var refresh = spriteManager.GetType().GetMethod("RefreshCache");
                refresh?.Invoke(spriteManager, null);
            }

            // Pass 2a — places. Builds each place's whole GameObject tree,
            // including the level NPCs nested in it (their jiggle material is
            // cloned from the same base bust used above, so no shader ships in
            // the pack).
            foreach (var m in manifests)
            {
                try { PlaceFactory.BuildAll(m, baseBust, Logger); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Places failed in " + m.PackId + ": " + ex); }
            }

            // Pass 2b — navigator buttons.
            foreach (var m in manifests)
            {
                try { NavigatorRuntime.WireAll(m, Logger); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Navigator wiring failed in " + m.PackId + ": " + ex); }
            }

            // Pass 2c — World Map radial buttons (e.g. the host mod-style
            // a place button in the Foundry district). Runs after
            // navigator wiring because both resolve targets through the
            // same PlaceRegistry.
            foreach (var m in manifests)
            {
                try { RadialButtonRuntime.WireAll(m, Logger); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Radial button wiring failed in " + m.PackId + ": " + ex); }
            }

            // Pass 2c' - the World Map's own look: its picture, its fade, its rings (2.0.0). After the radial
            // buttons, so a pack's own buttons are in their rings when the rings are laid out again.
            try { MapLookRuntime.ApplyAll(manifests, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Map look failed: " + ex); }

            // Pass 2d — extended navigator bar grid. Deferred via coroutine
            // (waits 2 frames) so it detects an existing custom grid from
            // the host mod and skips if one is present.
            NavigatorGridSetup.EnsureGrid(this);

            // Pass 3 — variables, actors, dialogues. Each pack gets its
            // own PackContext + dispatcher; downstream actions reference
            // it directly so cross-pack state never leaks.
            foreach (var m in manifests)
            {
                try { BuildDialogueRuntimeFor(m); }
                catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Dialogue runtime failed in " + m.PackId + ": " + ex); }
            }

            // The packs' own map buttons in the look of their rings, now that the packs' changes to the map's
            // screen (the UI tab) are in: they were copied from Seaside's Beach before them (2.0.0).
            try { RadialButtonRuntime.FollowRingLook(); RadialButtonRuntime.PutPicturesOn(Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Map buttons following their rings failed: " + ex); }

            // The packs' changes to the game's own map buttons (2.0.0): after the pack's own have the rings' look, and
            // after the UI tab's changes, so what the Map tab says of a button is what it is.
            try { GameMapRuntime.ApplyAll(manifests, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] The game's map buttons failed: " + ex); }

            try { GameSoundChanges.ApplyAll(manifests, this, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] The game's sounds failed: " + ex); }

            try { GameMusicChanges.ApplyAll(manifests, this, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] The game's tracks failed: " + ex); }

            // The new names in the game's own words, once every pack has made its
            // changes to the game's conversations and quests: a line a pack rewrote
            // or translated is the pack's, and keeps what the pack wrote.
            try { GameNameMentions.Apply(Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] New names in the game's words failed: " + ex); }
        }

        private void RegisterQuestSteps(PackManifest m, PackContext ctx)
        {
            try { QuestPlaceRules.Register(m, ctx, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] The quest steps " + m.PackId + " holds back could not be found: " + ex); }
        }

        private void BuildDialogueRuntimeFor(PackManifest m)
        {
            var ctx = new PackContext
            {
                PackId = m.PackId,
                Pack = m,
                Log = Logger,
                Plugin = this,
                Vars = new PackVariableStore(m.PackId, SavesRoot, Logger),
                Actors = new ActorRegistry(Logger),
                ActorFactory = new RuntimeActorFactory(Logger, m.PackId),
                Scenes = new SceneRegistry(),
                Wallpapers = new WallpaperRegistry(),
                Sfx = new SfxRegistry(),
                UpdateRules = new UpdateRulesRegistry(),
                DailyChances = new DailyChanceRegistry(),
                // Populated during the place build, which ran before this.
                Gates = GameObjectGateRegistry.ForPack(m.PackId),
            };
            // Index DailyChance conditions wherever they appear in the
            // manifest so the day-change hook can report the day's rolls.
            // Report-only: the conditions themselves derive their result and
            // don't consult this.
            try { ctx.DailyChances.CollectFrom(m.Root); }
            catch (System.Exception ex) { Logger.LogWarning("[SMSModForge.PackPlugin] DailyChance scan failed in " + m.PackId + ": " + ex.Message); }

            // Forward this pack's variable-change notifications into
            // the cross-plugin event. Subscribers see (packId, name,
            // oldValue, newValue) and can filter by pack / name.
            string forwardPackId = m.PackId;
            ctx.Vars.ValueChanged += (name, oldVal, newVal) =>
            {
                try { OnPackVariableChanged?.Invoke(forwardPackId, name, oldVal, newVal); }
                catch (System.Exception ex)
                {
                    Logger.LogWarning("[SMSModForge.PackPlugin] OnPackVariableChanged " +
                                      "subscriber threw: " + ex.Message);
                }
            };

            // Build scenes before dialogues so ActivateScene actions resolve.
            // SceneFactory tolerates the absence of a "scenes" key.
            try { SceneFactory.BuildAll(m, ctx.Scenes, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Scene build failed in " + m.PackId + ": " + ex); }

            // And its changes to the game's own scenes (1.9.0), dressed where
            // they stand and registered under their keys beside the pack's own.
            try { VanillaSceneExtensions.ApplyAll(m, ctx, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Game scene changes failed in " + m.PackId + ": " + ex); }

            // The ones marked as Starmaker photos also want a row in the
            // gallery. Taken from the built scene rather than from the archive,
            // so the sprite is the one on screen and is read once.
            try
            {
                foreach (var scene in ctx.Scenes.All)
                {
                    if (scene == null || !scene.StarmakerPhoto || scene.SceneGo == null) continue;
                    var art = scene.SceneGo.transform.Find("Core/Art");
                    var sr = art == null ? null : art.GetComponent<SpriteRenderer>();
                    if (sr == null || sr.sprite == null)
                    {
                        Logger.LogWarning("[SMSModForge.PackPlugin] Starmaker gallery: '" + scene.Key
                                          + "' in " + m.PackId + " has no art to show in the gallery.");
                        continue;
                    }
                    StarmakerGallery.Include(ctx, scene.Key, sr.sprite);
                }
            }
            catch (System.Exception ex)
            {
                Logger.LogWarning("[SMSModForge.PackPlugin] Starmaker gallery: " + m.PackId
                                  + "'s photos could not be collected: " + ex.Message);
            }

            // Build wallpapers — selector buttons start hidden and the
            // per-frame Tick reveals each one once its unlock condition
            // passes. Done before dialogues so an ActivateScene authored
            // alongside a wallpaper isn't accidentally ordering-sensitive.
            try { WallpaperFactory.BuildAll(m, ctx, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Wallpaper build failed in " + m.PackId + ": " + ex); }

            // Build music tracks. Audio loading is async on a
            // coroutine — the GO exists immediately so SwitchMusic
            // can find it; the clip lands a frame or two later. The
            // plugin instance hosts the coroutines so they survive
            // even if individual dispatchers get rebuilt.
            try { MusicFactory.BuildAll(m, this, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Music build failed in " + m.PackId + ": " + ex); }

            // Build SFX. Same async-load pattern as music, but the
            // clips live in a registry instead of per-clip GOs —
            // PlayOneShot through a single shared AudioSource handles
            // overlap natively, no need for one GO per sound.
            // Whether its lines say how their sounds play, or keep the old
            // timing an older pack was made with (1.8.0, SfxRegistry).
            ctx.Sfx.LinesSayHowSoundsPlay = SfxRegistry.SaysHowSoundsPlay(m.Root);
            try { SfxFactory.BuildAll(m, ctx.Sfx, this, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] SFX build failed in " + m.PackId + ": " + ex); }

            // Build the pack's UI, after everything else it might refer to and
            // before integration rules, which can switch a screen on. Patching
            // a vanilla screen needs that screen to exist, and it does: this
            // runs against the loaded scene rather than against a prefab.
            try { UiFactory.BuildAll(m, ctx, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] UI build failed in " + m.PackId + ": " + ex); }

            // The pack's effects (the FX tab, 1.10.0): registered, and the game's own changed where a pack says.
            try { EffectRuntime.BuildAll(ctx, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Effects build failed in " + m.PackId + ": " + ex); }

            // Build integration rules (Integration tab in the editor).
            // Done after everything else so a rule that references a
            // pack variable / scene / actor finds the entity already
            // registered when its conditions first evaluate.
            try { UpdateRulesFactory.BuildAll(m, ctx.UpdateRules, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Integration rules build failed in " + m.PackId + ": " + ex); }
            // ...and the screens that open by their own conditions, which are
            // rules the author did not have to write.
            try { UpdateRulesFactory.BuildUiOpeners(m, ctx.UpdateRules, Logger); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Screen open conditions failed in " + m.PackId + ": " + ex); }
            // Arm OnSceneLoad rules so they fire on the first eligible tick.
            ctx.UpdateRules.ArmOneShots(UpdateRulesRegistry.TriggerMode.OnSceneLoad);

            // Declare variables and load any persisted slice from disk.
            var variables = m.Root["variables"] as Newtonsoft.Json.Linq.JArray;
            if (variables != null)
            {
                foreach (var v in variables)
                {
                    var vo = (Newtonsoft.Json.Linq.JObject)v;
                    string name = (string)vo["name"];
                    if (string.IsNullOrEmpty(name)) continue;
                    string typeStr = (string)vo["type"] ?? "Bool";
                    PackVariableStore.PackVariableType type;
                    switch (typeStr)
                    {
                        case "Int":    type = PackVariableStore.PackVariableType.Int;    break;
                        case "Float":  type = PackVariableStore.PackVariableType.Float;  break;
                        case "String": type = PackVariableStore.PackVariableType.String; break;
                        case "List":   type = PackVariableStore.PackVariableType.List;   break;
                        default:       type = PackVariableStore.PackVariableType.Bool;   break;
                    }
                    // Refresh policy: new `refreshMode` enum (Daily / DailyRandom /
                    // RoomTalkRandom) supersedes the legacy bool `refreshDaily`.
                    // Honour the legacy field when the new one is absent so older
                    // packs keep working without a manifest migration.
                    string modeStr = (string)vo["refreshMode"];
                    PackVariableStore.RefreshMode mode;
                    if (string.IsNullOrEmpty(modeStr))
                        mode = ((bool?)vo["refreshDaily"] ?? false)
                               ? PackVariableStore.RefreshMode.Daily
                               : PackVariableStore.RefreshMode.Never;
                    else if (!System.Enum.TryParse<PackVariableStore.RefreshMode>(modeStr, true, out mode))
                        mode = PackVariableStore.RefreshMode.Never;

                    ctx.Vars.Declare(name, type, (string)vo["defaultValue"] ?? "", (bool?)vo["persisted"] ?? true,
                                     mode, (string)vo["refreshScope"],
                                     (string)vo["minValue"], (string)vo["maxValue"]);
                }
                // Declarations only — disk IO is deferred until a save slot
                // gets picked, which happens later in the load flow. See
                // RebindActiveSlot in the per-frame loop. Until then we run
                // with every var sitting on its declared default.
            }
            ctx.Vars.ResetNonPersistedToDefaults();

            // What the pack changes of the game's own content. Every session
            // starts as if the save had been played with all of it - which is
            // true of a new game, the only kind that never binds a save slot.
            // Loading a save rebinds the store, and the save's own file says
            // what it has been played with.
            ctx.GameChanges = SMSModForge.Shared.SaveLoadChecks.Of(m.Root);
            ctx.ChangeWords = SMSModForge.Shared.SaveLoadChecks.WordsOf(m.Root);
            ctx.ChangedQuests = SMSModForge.Shared.SaveLoadChecks.QuestsChanged(m.Root);
            ctx.Vars.AcknowledgeGameChanges(ctx.GameChanges);

            // Declare actors. The bust-side state lives on ctx.Actors; the
            // speech-bubble name colour goes to ctx.ActorFactory so the
            // dispatcher's per-line colour-applier can find it by display
            // name. Colour parsing is best-effort — bad hex strings just
            // skip registration (the colorizer's default colour stands in).
            // Speakers live in "characters" once a pack has been merged, and in
            // "actors" before that. Both are read, so a pack saved by either
            // editor version loads: a merged pack has an empty actors array, an
            // older one has characters carrying no key.
            var speakers = new Newtonsoft.Json.Linq.JArray();
            if (m.Root["characters"] is Newtonsoft.Json.Linq.JArray chars)
                foreach (var c in chars)
                    if (!string.IsNullOrEmpty((string)((Newtonsoft.Json.Linq.JObject)c)["key"]))
                        speakers.Add(c);
            if (m.Root["actors"] is Newtonsoft.Json.Linq.JArray legacy)
                foreach (var a in legacy) speakers.Add(a);


            var actors = speakers;
            if (actors != null)
            {
                foreach (var a in actors)
                {
                    var ao = (Newtonsoft.Json.Linq.JObject)a;
                    ctx.Actors.Declare(ao);

                    // Under the name drawn: a new name for one of the game's
                    // characters, from whichever pack gave it (NewNames).
                    string displayName = NewNames.NameOf(NewNames.CastKeyOf(ao))
                                         ?? (string)ao["displayName"] ?? (string)ao["key"];
                    string hex = (string)ao["nameColor"];
                    // Never the player's: "You" is the game's grey in every
                    // pack, and a colour here would repaint it everywhere.
                    if (!string.IsNullOrEmpty(displayName)
                        && SMSModForge.Shared.PlayerLabel.MayRecolour((string)ao["key"], displayName)
                        && TryParseHexColor(hex, out var col))
                        ctx.ActorFactory?.RegisterColor(displayName, col);

                    // Per-actor typewriter voice (frequency + pitch range). The
                    // whole "typewriter" object is optional — when absent the
                    // factory falls back to a neutral audible default.
                    string actorKey = (string)ao["key"];
                    if (!string.IsNullOrEmpty(actorKey) && ao["typewriter"] is Newtonsoft.Json.Linq.JObject tw)
                    {
                        // Per-field fallbacks match the no-object ones, so a
                        // typewriter that omits a key lands where a character
                        // with no typewriter at all lands — and both land where
                        // the editor says they will.
                        bool enabled = tw["enabled"] == null || (bool)tw["enabled"];
                        int freq = tw["frequency"] != null ? (int)tw["frequency"] : RuntimeActorFactory.DefaultFrequency;
                        float pmin = tw["pitchMin"] != null ? (float)tw["pitchMin"] : RuntimeActorFactory.DefaultPitchMin;
                        float pmax = tw["pitchMax"] != null ? (float)tw["pitchMax"] : RuntimeActorFactory.DefaultPitchMax;
                        ctx.ActorFactory?.RegisterTypewriter(actorKey, enabled, freq, pmin, pmax);
                    }
                }
            }

            // The player is addressable from every pack and owned by none, so it
            // is registered here rather than being something each manifest has
            // to remember. Declared LAST on purpose: a manifest carrying its own
            // player entry — hand-edited, or written before the key was reserved
            // — must not be able to give the shared character a different name.
            // Its typing voice still registers from the loop above, by key.
            //
            // Its NAME follows the pack, not the editor: the language the pack
            // is being played in, which is the player's only where the pack
            // has a translation into it. Labelling the player "Você" over
            // English lines reads as the editor having half-translated
            // somebody else's work.
            string playerEnglish = SMSModForge.Shared.GameTexts.English.Get("game.player");
            string playerShown = PluginLanguage.WordIn(m.PlayedIn, "game.player");

            ctx.Actors.Declare(new Newtonsoft.Json.Linq.JObject
            {
                ["key"] = PlayerCharacterKey,
                ["displayName"] = playerShown,
                ["bustSource"] = "None",
            });

            // A translated name loses its colour, because the colorizer matches
            // on the name AS DRAWN: the game's pair still says "You" while the
            // label now says "Você", so nothing matches and the name comes out
            // plain. It reads as the character being set up wrong rather than
            // as anything to do with language.
            if (!string.Equals(playerShown, playerEnglish, System.StringComparison.Ordinal))
            {
                try { SpeechColorApplier.CarryColour(playerEnglish, playerShown, Logger); }
                catch (System.Exception ex)
                {
                    Logger.LogWarning("[SMSModForge.PackPlugin] Speech colours: '" + playerShown
                                      + "' could not be given the player's colour: " + ex.Message);
                }
            }

            // The pack's quests that move on their own. Read after the variables
            // are declared, since their conditions read them.
            try { ctx.Quests = QuestTicker.Build(m); }
            catch (System.Exception ex) { Logger.LogError("[SMSModForge.PackPlugin] Quest conditions could not be read in " + m.PackId + ": " + ex); }

            // The journal builds a subtask's counter and then never switches it
            // on. Put right only for somebody who has a pack that needs it -
            // the prefab is shared, so this reaches the game's own quests for
            // the rest of the session too.
            try { SubtaskCounters.WantedFor(m, Logger); }
            catch (System.Exception ex)
            {
                Logger.LogWarning("[SMSModForge.PackPlugin] Subtask counters: " + m.PackId
                                  + " could not be read for counting subtasks: " + ex.Message);
            }

            // Registered whether or not the pack has any dialogues. The per-frame
            // loop drives rules, level hooks, gated objects, wallpapers and quests
            // through this list, and a pack with none of its own conversations -
            // rules and quests only - used to be left out of it entirely, so none
            // of those ever ran for it.
            _contexts.Add(ctx);

            // What each of the pack's quests holds now, for a new game's first
            // save. A save being loaded is bound later, and brings its own.
            if (ctx.Vars != null && ctx.Vars.ActiveSlot < 1)
            {
                try { QuestGrowthRuntime.Remember(new[] { ctx }); }
                catch (System.Exception ex)
                {
                    Logger.LogWarning("[SMSModForge.PackPlugin] Quests: " + ctx.PackId
                                      + " could not record its quests' tasks: " + ex.Message);
                }
            }

            // Build dialogues.
            var dialogues = m.Root["dialogues"] as Newtonsoft.Json.Linq.JArray;
            if (dialogues == null || dialogues.Count == 0)
            {
                RegisterQuestSteps(m, ctx);
                return;
            }

            // Extensions first, and not through the builder at all: a vanilla
            // dialogue already exists in the scene, so it is edited in place
            // rather than rebuilt. Building one would leave the game playing
            // its own copy while the pack's sat beside it doing nothing.
            VanillaDialogueInjector.ApplyAll(dialogues, ctx);

            // The game's own lines in those conversations, in the pack's
            // translation of them, whenever it has them - see GameLineNotice.
            try { GameLineTranslations.Apply(ctx, Logger); }
            catch (System.Exception ex)
            {
                Logger.LogWarning("[SMSModForge.PackPlugin] Game lines: " + ctx.PackId
                                  + " could not show its translation of the game's lines: " + ex.Message);
            }

            // The game's quest steps this pack holds back - found after its
            // changes to the conversations, so a step is looked for in the
            // lines as they now are.
            RegisterQuestSteps(m, ctx);

            var dispatcher = new DialogueDispatcher(ctx);
            var host = EnsureDialogueHost(ctx.PackId);
            int built = 0;
            foreach (var d in dialogues)
            {
                var dj = (Newtonsoft.Json.Linq.JObject)d;
                if (!string.IsNullOrEmpty((string)dj[SMSModForge.Shared.VanillaDialogueKeys.Source]))
                    continue;              // already applied, in place

                var b = DialogueBuilder.Build(dj, ctx, host, _sharedSkin);
                if (b == null) continue;

                // A roomtalk is now needed for ONE thing: "Prioritize this
                // dialogue over vanilla", which disables that room's own
                // Trigger while our conditions hold. A dialogue that doesn't
                // ask for it never touches a roomtalk at all, and an
                // unresolvable one is no longer fatal — it just means there is
                // no vanilla dialogue in that room to take priority over.
                // Not where the level is negated ("anywhere but this level"):
                // the room would be suppressed everywhere else and still be so
                // on arriving there, its Trigger off as the room comes up.
                if (((bool?)dj["disableVanillaTrigger"] ?? false) && LevelNegated(dj))
                    Logger.LogWarning("[SMSModForge.PackPlugin] Dialogue " + ctx.PackId + "." + (string)dj["key"] +
                                      " asks to take priority over vanilla, but its level is negated - nothing to suppress.");
                else if ((bool?)dj["disableVanillaTrigger"] ?? false)
                {
                    b.VanillaRoomTalk = ResolveRoomTalk((string)dj["roomTalk"]);
                    if (b.VanillaRoomTalk == null)
                        Logger.LogWarning("[SMSModForge.PackPlugin] Dialogue " + ctx.PackId + "." +
                                          (string)dj["key"] + " asks to take priority over vanilla, but roomtalk '" +
                                          (string)dj["roomTalk"] + "' could not be resolved — nothing to suppress.");
                }
                dispatcher.Add(b);
                built++;
            }

            _dispatchers.Add(dispatcher);
            if (built > 0)
                Logger.LogInfo("[SMSModForge.PackPlugin] Pack '" + ctx.PackId + "' built " + built + " dialogue(s).");
        }

        /// <summary>
        /// Parse a <c>#RRGGBB</c> or <c>#RRGGBBAA</c> hex string into a
        /// Unity <see cref="Color"/>. Returns false (and outputs white)
        /// when the input is empty or malformed — callers treat that as
        /// "skip registration, use the default colour".
        /// </summary>
        internal static bool TryParseHexColor(string hex, out Color c)
        {
            c = Color.white;
            if (string.IsNullOrEmpty(hex)) return false;
            string s = hex.TrimStart('#');
            if (s.Length == 6) s += "FF";
            if (s.Length != 8) return false;
            try
            {
                byte r = System.Convert.ToByte(s.Substring(0, 2), 16);
                byte g = System.Convert.ToByte(s.Substring(2, 2), 16);
                byte b = System.Convert.ToByte(s.Substring(4, 2), 16);
                byte a = System.Convert.ToByte(s.Substring(6, 2), 16);
                c = new Color(r / 255f, g / 255f, b / 255f, a / 255f);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Per-pack container that hosts every dialogue GameObject the pack
        /// builds. A scene ROOT with nothing on it but a Transform, left active
        /// for the whole scene.
        /// <para/>
        /// Dialogues used to be parented to the vanilla roomtalk they were
        /// authored against, which meant playing one had to switch that roomtalk
        /// on — and the roomtalk's Trigger is EventOnEnable, so that ran the
        /// entire vanilla room sequence and its dialogue landed on top of ours.
        /// The game solves the same problem the same way: its always-live
        /// dialogues (Villa_Sharedtalks) sit under a root object called
        /// Always_Active with no Trigger and no Conditions. Note it is a root
        /// and NOT a child of 8_Room_Talk — that carries a DisableChildren
        /// component, which is presumably why.
        /// </summary>
        private readonly Dictionary<string, Transform> _dialogueHosts =
            new Dictionary<string, Transform>();

        private Transform EnsureDialogueHost(string packId)
        {
            if (_dialogueHosts.TryGetValue(packId, out var existing) && existing != null)
                return existing;
            var go = new GameObject("SMSModForge_" + packId + "_Dialogues");
            _dialogueHosts[packId] = go.transform;
            return go.transform;
        }

        /// <summary>Whether a dialogue's level start condition is negated: it
        /// plays anywhere but that level.</summary>
        private static bool LevelNegated(Newtonsoft.Json.Linq.JObject dj)
        {
            if (!(dj["startConditions"] is Newtonsoft.Json.Linq.JArray conditions)) return false;
            foreach (var c in conditions)
                if ((string)c["type"] == "LevelActive") return (bool?)c["negate"] ?? false;
            return false;
        }

        /// <summary>
        /// Resolves a <c>vanilla:&lt;name&gt;</c> or <c>place:&lt;key&gt;</c>
        /// roomtalk token into the actual transform under <c>8_Room_Talk</c>.
        /// Used only to find a vanilla Trigger to suppress — dialogues are no
        /// longer hosted on roomtalks.
        /// </summary>
        private Transform ResolveRoomTalk(string token)
        {
            if (string.IsNullOrEmpty(token)) return null;
            var roomTalk = GameObject.Find("8_Room_Talk")?.transform;
            if (roomTalk == null) return null;

            int colon = token.IndexOf(':');
            if (colon <= 0 || colon == token.Length - 1) return null;
            string scheme = token.Substring(0, colon);
            string rest = token.Substring(colon + 1);

            if (scheme == "vanilla")
            {
                var found = roomTalk.Find(rest);
                if (found != null) return found;
                // A handful of vanilla levels (Hospital / Hotel / Trail)
                // have no roomtalk node in the base game — the host mod
                // creates one on the fly via Places.CreateNewRoomTalk.
                // Mirror that so a dialogue can still be hosted there.
                return CreateRoomTalkNode(roomTalk, rest);
            }
            if (scheme == "place")
            {
                // Pack places are added by PlaceFactory under their internalName.
                // The place key may differ from the internalName, so first try
                // the key (which is what the editor writes), then look up by
                // internalName via the place registry.
                var direct = roomTalk.Find(rest);
                if (direct != null) return direct;

                // Fallback: scan all roomtalk children for one whose name matches
                // any registered place's internalName for the given pack key.
                // Since we don't store internalName in the registry, the most
                // common case (place key == internalName) is the direct lookup
                // above. Pack authors who diverge can author the dialogue's
                // roomTalk as `place:<internalName>` instead.
                return null;
            }
            return null;
        }

        /// <summary>
        /// Create a fresh roomtalk node under <c>8_Room_Talk</c> for a
        /// vanilla level that ships without one. Clones an existing
        /// roomtalk as a template, renames it, strips the inherited
        /// dialogue children and the <c>Conditions</c> component so it starts
        /// empty — a port of the host mod's <c>Places.CreateNewRoomTalk</c>,
        /// which kept child 0: a copy of the beach's first talk that nothing
        /// could start (as <c>PlaceFactory.CloneRoomTalk</c> did until 1.8.1).
        /// </summary>
        private Transform CreateRoomTalkNode(Transform roomTalkRoot, string name)
        {
            var template = roomTalkRoot.Find("Beach");
            if (template == null && roomTalkRoot.childCount > 0)
                template = roomTalkRoot.GetChild(0);
            if (template == null)
            {
                Logger.LogError("[SMSModForge.PackPlugin] CreateRoomTalkNode: no template " +
                                "roomtalk under 8_Room_Talk for '" + name + "'");
                return null;
            }

            var clone = UnityEngine.Object.Instantiate(template.gameObject, roomTalkRoot);
            clone.name = name;
            for (int i = clone.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(clone.transform.GetChild(i).gameObject);

            // Drop the cloned Conditions component (looked up by type name
            // to avoid a hard reference to GC2 VisualScripting).
            foreach (var c in clone.GetComponents<Component>())
            {
                if (c != null && c.GetType().Name == "Conditions")
                {
                    UnityEngine.Object.Destroy(c);
                    break;
                }
            }
            Logger.LogInfo("[SMSModForge.PackPlugin] Created roomtalk node '" + name + "'");
            return clone.transform;
        }

        /// <summary>
        /// Find any existing vanilla <see cref="Dialogue"/> in
        /// <c>8_Room_Talk</c> and lift its <see cref="DialogueSkin"/>.
        /// Pack dialogues need a non-null skin or <see cref="Dialogue.Play"/>
        /// bails. The first one found is fine because every vanilla dialogue
        /// uses the same shared skin.
        /// </summary>
        private DialogueSkin HarvestVanillaDialogueSkin()
        {
            var roomTalk = GameObject.Find("8_Room_Talk")?.transform;
            if (roomTalk == null) return null;
            foreach (var dlg in roomTalk.GetComponentsInChildren<Dialogue>(true))
            {
                var skin = dlg.Story?.Content?.DialogueSkin;
                if (skin != null) { Logger.LogInfo("[SMSModForge.PackPlugin] Harvested DialogueSkin from " + dlg.name); return skin; }
            }
            Logger.LogWarning("[SMSModForge.PackPlugin] Could not find a vanilla DialogueSkin — pack dialogues will fail to play");
            return null;
        }
    }
}
