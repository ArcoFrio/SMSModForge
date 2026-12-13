using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace SMSModForge.Services;

/// <summary>
/// Small persisted editor preferences that don't warrant a service each —
/// stored next to the other local settings (recent files, theme, preview
/// quality) in <c>%LocalAppData%\SMSModForge\prefs.json</c>.
/// <para/>
/// These are the AUTHOR's settings, not the pack's: nothing here ever reaches
/// a distributed <c>modpack.json</c>. Reads and writes are best-effort — a
/// missing or corrupt file falls back to defaults rather than blocking the
/// editor, same as <see cref="RecentFilesService"/>.
/// </summary>
public static class EditorPrefs
{
    private static string FilePath => AppDataFolder.PathOf("prefs.json");

    private static Dictionary<string, object>? _cache;

    private const string KeyConfirmOnSave = "confirmOnSave";
    private const string KeyAutoVersion = "autoVersion";
    private const string KeyWarnLowerVersion = "warnLowerVersion";
    private const string KeyQuietExportSize = "quietExportSizeFor";
    private const string KeyQuietExportTranslation = "quietExportTranslationFor";
    private const string KeySpellCheckNodeText = "spellCheckNodeText";
    private const string KeySmartSuggestions = "smartSuggestions";

    private const string KeyLoadPackOnStart = "loadPackOnStart";
    private const string KeyLastPack = "lastPack";
    private const string KeyStartLoadPending = "startLoadPending";

    /// <summary>
    /// Whether the editor opens the pack it last loaded as it starts (the
    /// author, 1.9.0: "Load this pack on start"). On until somebody unticks
    /// it, and then off for every pack until it is ticked again: one setting,
    /// not one per pack.
    /// </summary>
    public static bool LoadPackOnStart
    {
        get => GetBool(KeyLoadPackOnStart, defaultValue: true);
        set => SetBool(KeyLoadPackOnStart, value);
    }

    /// <summary>The folder of the pack last opened or saved somewhere new; ""
    /// before any.</summary>
    public static string LastPack
    {
        get => GetString(KeyLastPack, "");
        set => SetString(KeyLastPack, value ?? "");
    }

    /// <summary>The pack being opened at start, set just before and cleared
    /// just after: still set at the next start means the editor did not
    /// survive opening it, and it is not tried again.</summary>
    public static string StartLoadPending
    {
        get => GetString(KeyStartLoadPending, "");
        set => SetString(KeyStartLoadPending, value ?? "");
    }

    private const string KeyMaskStudioSplit = "maskStudioSplit";

    /// <summary>The share of the mask studio's width the canvas takes, beside the
    /// preview (1.9.0): as the divider was last left, half by default.</summary>
    public static double MaskStudioSplit
    {
        get
        {
            double v = GetDouble(KeyMaskStudioSplit, 0.5);
            return double.IsNaN(v) || v < 0.2 || v > 0.8 ? 0.5 : v;
        }
        set => SetDouble(KeyMaskStudioSplit, Math.Clamp(value, 0.2, 0.8));
    }

    private const string KeyVariableNotes = "variableNotes";

    /// <summary>
    /// Whether the lists of variables draw what each one is for under its name
    /// - the game's hints, the pack's descriptions - and let typing search
    /// those words too (the author, 1.9.0: one toggle for both, on the list
    /// itself). On by default: the notes are the reason the lists were made.
    /// </summary>
    public static bool ShowVariableNotes
    {
        get => GetBool(KeyVariableNotes, defaultValue: true);
        set => SetBool(KeyVariableNotes, value);
    }

    private const string KeyShowPreviewFps = "showPreviewFps";
    private const string KeyPlacePreviewParallax = "placePreviewParallax", KeyPlacePreviewShaders = "placePreviewShaders";

    /// <summary>
    /// The place previews' Preview parallax and Apply shaders (after 1.10.0, the author: "They should start as
    /// inactive, but if an user checks them it should stay active across all places and modpacks, and vice versa"):
    /// one each for every place and game's level, in every pack, kept between sessions. Off until ticked.
    /// </summary>
    public static bool PlacePreviewParallax
    {
        get => GetBool(KeyPlacePreviewParallax, defaultValue: false);
        set => SetBool(KeyPlacePreviewParallax, value);
    }

    /// <summary>See <see cref="PlacePreviewParallax"/>.</summary>
    public static bool PlacePreviewShaders
    {
        get => GetBool(KeyPlacePreviewShaders, defaultValue: false);
        set => SetBool(KeyPlacePreviewShaders, value);
    }

    private const string KeyPlaceAmbientEffects = "placeAmbientEffects", KeyPlaceAmbientSound = "placeAmbientSound";

    /// <summary>
    /// The place preview's Ambient effects: a pack place's own ambience shown in its preview - the beach's seagulls it
    /// keeps (2026-11-29, the author: "Should also be togglable, as both are a bit intrusive, but default to on"). One
    /// for every place in every pack, kept between sessions like <see cref="PlacePreviewParallax"/>; on until unticked.
    /// Never an effect the author put on an object, which always shows.
    /// </summary>
    public static bool PlaceAmbientEffects
    {
        get => GetBool(KeyPlaceAmbientEffects, defaultValue: true);
        set => SetBool(KeyPlaceAmbientEffects, value);
    }

    /// <summary>The place preview's Ambient sound: every sound a place's ambience plays while its preview is on screen
    /// (the beach's, the weather's). As <see cref="PlaceAmbientEffects"/>: remembered, on until unticked.</summary>
    public static bool PlaceAmbientSound
    {
        get => GetBool(KeyPlaceAmbientSound, defaultValue: true);
        set => SetBool(KeyPlaceAmbientSound, value);
    }

    /// <summary>Whether the live previews show the frame rate they draw at
    /// (1.9.1, Options; off by default).</summary>
    public static bool ShowPreviewFps
    {
        get => GetBool(KeyShowPreviewFps, defaultValue: false);
        set => SetBool(KeyShowPreviewFps, value);
    }

    /// <summary>
    /// Whether Save shows the change list for confirmation first. On by
    /// default: the whole point is that an author who doesn't know the feature
    /// exists still sees what a save is about to write.
    /// </summary>
    public static bool ConfirmOnSave
    {
        get => GetBool(KeyConfirmOnSave, defaultValue: true);
        set => SetBool(KeyConfirmOnSave, value);
    }

    /// <summary>
    /// Whether a save moves the pack's version on its own.
    /// <para/>
    /// On by default. A version nobody remembers to bump is worse than no
    /// version at all: it tells a player their copy is current when it is not.
    /// Off is a real preference for an author who numbers releases by hand.
    /// </summary>
    public static bool AutoVersion
    {
        get => GetBool(KeyAutoVersion, defaultValue: true);
        set => SetBool(KeyAutoVersion, value);
    }

    /// <summary>
    /// Whether saving a version lower than the pack already had asks first.
    /// <para/>
    /// On by default, because going backwards is nearly always a typo — and
    /// the one time it is not, a prompt costs a click.
    /// </summary>
    public static bool WarnOnLowerVersion
    {
        get => GetBool(KeyWarnLowerVersion, defaultValue: true);
        set => SetBool(KeyWarnLowerVersion, value);
    }

    /// <summary>
    /// Packs whose author has said they do not want the export size warning.
    /// <para/>
    /// Per pack rather than global: a big pack is big every time, and the
    /// warning is worth keeping for the OTHER packs an author opens. Stored as
    /// a list of pack ids.
    /// </summary>
    public static IReadOnlyCollection<string> PacksQuietOnExportSize
        => GetString(KeyQuietExportSize, "").Split(',',
               StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool IsQuietOnExportSize(string? packId)
    {
        if (string.IsNullOrEmpty(packId)) return false;
        foreach (string had in PacksQuietOnExportSize)
            if (string.Equals(had, packId, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static void SetQuietOnExportSize(string? packId, bool quiet)
    {
        if (string.IsNullOrEmpty(packId)) return;

        var have = new List<string>();
        foreach (string had in PacksQuietOnExportSize)
            if (!string.Equals(had, packId, StringComparison.OrdinalIgnoreCase)) have.Add(had);
        if (quiet) have.Add(packId!);

        // Commas separate them, so a pack id containing one would split into
        // two. Ids are file-system names, which cannot, but strip it anyway
        // rather than trust that.
        SetString(KeyQuietExportSize,
                  string.Join(",", have.Select(h => h.Replace(",", ""))));
    }

    /// <summary>
    /// Packs whose author does not want to be offered a translation before an
    /// export. Per pack, like the size warning: a pack kept in one language on
    /// purpose is kept that way every time, and the offer is still worth making
    /// for the others.
    /// </summary>
    public static bool IsQuietOnExportTranslation(string? packId)
        => InList(KeyQuietExportTranslation, packId);

    public static void SetQuietOnExportTranslation(string? packId, bool quiet)
        => SetInList(KeyQuietExportTranslation, packId, quiet);

    private const string KeyTranslateNames = "translateNamesFor";
    private const string KeyNameSpellings = "nameSpellings";
    private const string KeyNameSuggestions = "nameSuggestions";

    /// <summary>
    /// Packs whose author wants character names machine-translated like any
    /// other text. Off unless asked for: a translator reads a name as the word
    /// it looks like. Per pack, and remembered, so the translation offered
    /// before an export does what the Translate window was last told.
    /// </summary>
    public static bool IsTranslatingNames(string? packId) => InList(KeyTranslateNames, packId);

    public static void SetTranslatingNames(string? packId, bool on) => SetInList(KeyTranslateNames, packId, on);

    /// <summary>
    /// How the author spelled a name in a language written in another
    /// alphabet, once checked. Kept for the editor rather than for one pack:
    /// the game's own characters are the same in every pack.
    /// </summary>
    public static string? NameSpelling(string code, string name) => SpellingIn(KeyNameSpellings, code, name);

    public static void SetNameSpelling(string code, string name, string spelling)
        => SetSpellingIn(KeyNameSpellings, code, name, string.IsNullOrWhiteSpace(spelling) ? null : spelling.Trim());

    /// <summary>
    /// What Google suggested for a name, not yet checked: kept until it is, so
    /// closing the Translate window does not throw it away - and Google is not
    /// asked again for what it already answered, which is only more traffic
    /// towards a block. Empty when Google was asked and suggested nothing;
    /// null when it was never asked.
    /// </summary>
    public static string? NameSuggestion(string code, string name) => SpellingIn(KeyNameSuggestions, code, name);

    /// <summary>Null forgets it: checked, or to be asked again.</summary>
    public static void SetNameSuggestion(string code, string name, string? suggestion)
        => SetSpellingIn(KeyNameSuggestions, code, name, suggestion?.Trim());

    private static string? SpellingIn(string key, string code, string name)
    {
        var all = Spellings(key);
        return all.TryGetValue(code ?? "", out var inLanguage) && inLanguage.TryGetValue(name ?? "", out var spelled)
            ? spelled : null;
    }

    private static void SetSpellingIn(string key, string code, string name, string? spelling)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name)) return;
        var all = Spellings(key);
        if (!all.TryGetValue(code, out var inLanguage)) all[code] = inLanguage = new Dictionary<string, string>(StringComparer.Ordinal);
        if (spelling == null) inLanguage.Remove(name);
        else inLanguage[name] = spelling;
        if (inLanguage.Count == 0) all.Remove(code);
        SetString(key, JsonConvert.SerializeObject(all));
    }

    private static Dictionary<string, Dictionary<string, string>> Spellings(string key)
    {
        try
        {
            return JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(GetString(key, "{}"))
                   ?? new Dictionary<string, Dictionary<string, string>>();
        }
        catch (JsonException) { return new Dictionary<string, Dictionary<string, string>>(); }
    }

    private static bool InList(string key, string? packId)
    {
        if (string.IsNullOrEmpty(packId)) return false;
        foreach (string had in GetString(key, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (string.Equals(had, packId, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static void SetInList(string key, string? packId, bool on)
    {
        if (string.IsNullOrEmpty(packId)) return;
        var have = new List<string>();
        foreach (string had in GetString(key, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (!string.Equals(had, packId, StringComparison.OrdinalIgnoreCase)) have.Add(had);
        if (on) have.Add(packId!);
        // Commas separate them; ids cannot hold one, but strip it rather than trust that.
        SetString(key, string.Join(",", have.Select(h => h.Replace(",", ""))));
    }

    /// <summary>
    /// Whether the dialogue node's Text box runs Windows' spell checker. On by
    /// default — node text is the one field in the editor a player actually
    /// reads. Off is a real preference, not just an escape hatch: a pack
    /// written in a language other than the checked one is all squiggle.
    /// </summary>
    public static bool SpellCheckNodeText
    {
        get => GetBool(KeySpellCheckNodeText, defaultValue: true);
        set => SetBool(KeySpellCheckNodeText, value);
    }

    /// <summary>
    /// Whether a dropdown opened empty puts the options the record being
    /// edited makes likely on top (1.8.0). On by default - it only moves
    /// options, never hides or picks one - and off for an author who wants
    /// every list in its own order.
    /// </summary>
    public static bool SmartSuggestions
    {
        get => GetBool(KeySmartSuggestions, defaultValue: true);
        set => SetBool(KeySmartSuggestions, value);
    }

    private const string KeyLanguage = "language";

    /// <summary>
    /// The language the editor shows, as a translation file's code - "es",
    /// "pt-BR". Empty means the author never picked one, and the editor
    /// follows Windows' own language when it has a translation for it.
    /// <para/>
    /// Read once, at start: the windows read their texts as they are built,
    /// so a change applies the next time the editor starts.
    /// </summary>
    public static string Language
    {
        get => GetString(KeyLanguage, "");
        set => SetString(KeyLanguage, value ?? "");
    }

    private const string KeyGameLookNodeRows = "gameLookNodeRows";

    /// <summary>
    /// Whether the dialogue node list draws each line the way the game draws
    /// it — the game's own font, its outline and shadow, the speaker's name in
    /// their colour, on a dark panel.
    /// <para/>
    /// OFF by default, and that is not timidity: it is a different-looking list
    /// from the one somebody has been using, it costs the spell-check squiggles
    /// on those rows, and a list that redecorated itself after an update is a
    /// change nobody asked for. Worth finding on purpose.
    /// </summary>
    public static bool GameLookNodeRows
    {
        get => GetBool(KeyGameLookNodeRows, defaultValue: false);
        set => SetBool(KeyGameLookNodeRows, value);
    }

    private const string KeyAnimations = "animations";

    /// <summary>Whether pages come in with a short movement (Services.Motion, 1.10.0). On by default; off here,
    /// or off in Windows' own Animation effects, and there are none.</summary>
    public static bool Animations
    {
        get => GetBool(KeyAnimations, defaultValue: true);
        set => SetBool(KeyAnimations, value);
    }

    private const string KeyTextTokenTips = "showTextTokenTips";

    /// <summary>
    /// Whether the token cheatsheet under the dialogue list is unfolded. On by
    /// default, because it exists to be seen by somebody who does not yet know
    /// those tokens exist — and folds away for anybody who does, since it shares
    /// a column with the dialogue tree and the tree is where the work happens.
    /// </summary>
    public static bool ShowTextTokenTips
    {
        get => GetBool(KeyTextTokenTips, defaultValue: true);
        set => SetBool(KeyTextTokenTips, value);
    }

    private const string KeyCheckUpdates = "checkForUpdatesOnStart";
    private const string KeyAutoInstall = "installUpdatesWithoutAsking";
    private const string KeyGameFolder = "gameFolder";

    /// <summary>
    /// Whether the editor looks for a newer version when it starts. On by
    /// default: an author who never hears about a release goes on writing packs
    /// against an editor that has since been fixed, and the only channel before
    /// this was somebody happening to read a Discord post.
    /// <para/>
    /// Off means no request is made at all, not a request whose answer is
    /// ignored - this is read before the check, so turning it off is a real
    /// opt-out of the network for people who want one.
    /// </summary>
    public static bool CheckForUpdatesOnStart
    {
        get => GetBool(KeyCheckUpdates, defaultValue: true);
        set => SetBool(KeyCheckUpdates, value);
    }

    /// <summary>
    /// Whether a found update installs itself instead of asking. Off by
    /// default: replacing the files somebody is working in, and restarting the
    /// editor to do it, is not something to decide on their behalf until they
    /// have said so once.
    /// <para/>
    /// On, the editor says what it is doing in a toast rather than a window,
    /// because a dialog that appears and acts without being asked is the thing
    /// this setting exists to avoid.
    /// </summary>
    public static bool InstallUpdatesWithoutAsking
    {
        get => GetBool(KeyAutoInstall, defaultValue: false);
        set => SetBool(KeyAutoInstall, value);
    }

    /// <summary>
    /// Where Starmaker Story is installed - the folder holding the game exe,
    /// with BepInEx beside it.
    /// <para/>
    /// The editor does not otherwise need to know: it writes packs wherever it
    /// is told to export them. It is here for the update, which has to put the
    /// new plugin next to the game or leave the pair mismatched - the plugin and
    /// the editor are versioned together, and a pack written against one and run
    /// against the other can fail without saying so.
    /// <para/>
    /// Empty until somebody sets it, and an update simply skips the plugin then,
    /// saying so rather than guessing at a path.
    /// </summary>
    public static string GameFolder
    {
        get => GetString(KeyGameFolder, "");
        set => SetString(KeyGameFolder, value ?? "");
    }
    private const string KeyTutorialsDone = "tutorialsCompleted";

    /// <summary>
    /// Ids of the tutorials this author has finished, so the list can show
    /// which are behind them. An author's progress, not the pack's — someone
    /// opening a shared pack should not inherit whose tutorials were done.
    /// <para/>
    /// Exiting early deliberately does not count. Half a tutorial teaches half
    /// a thing, and a tick against it would only mislead the person deciding
    /// what to do next.
    /// </summary>
    public static IReadOnlyCollection<string> CompletedTutorials
        => GetString(KeyTutorialsDone, "").Split(',',
               StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Which revision of a tutorial this author finished, or 0 for one they
    /// have never finished.
    /// <para/>
    /// Entries are stored as <c>id@revision</c>. An entry with no revision is
    /// from before this was recorded and counts as revision 1, so upgrading
    /// does not un-tick everything somebody has already done.
    /// </summary>
    public static int CompletedRevision(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return 0;
        foreach (var entry in CompletedTutorials)
        {
            int at = entry.LastIndexOf('@');
            string entryId = at > 0 ? entry.Substring(0, at) : entry;
            if (!string.Equals(entryId, id, StringComparison.Ordinal)) continue;
            if (at <= 0) return 1;
            return int.TryParse(entry.Substring(at + 1), out int rev) && rev > 0 ? rev : 1;
        }
        return 0;
    }

    /// <summary>Whether this author has finished the tutorial at all, whichever
    /// version of it they saw.</summary>
    public static bool IsTutorialComplete(string id) => CompletedRevision(id) > 0;

    /// <summary>
    /// Whether they finished it, but an older version of it — the case worth
    /// telling them about, since what they learned may no longer be what the
    /// tutorial says.
    /// </summary>
    public static bool IsTutorialOutdated(string id, int currentRevision)
    {
        int done = CompletedRevision(id);
        return done > 0 && done < currentRevision;
    }

    public static void MarkTutorialComplete(string id, int revision = 1)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        if (CompletedRevision(id) >= revision) return;

        // One entry per tutorial: finishing a newer revision replaces the
        // record of the older one rather than sitting beside it.
        var all = new List<string>();
        foreach (var entry in CompletedTutorials)
        {
            int at = entry.LastIndexOf('@');
            string entryId = at > 0 ? entry.Substring(0, at) : entry;
            if (!string.Equals(entryId, id, StringComparison.Ordinal)) all.Add(entry);
        }
        all.Add(id + "@" + (revision > 0 ? revision : 1));
        SetString(KeyTutorialsDone, string.Join(",", all));
    }

    /// <summary>Forget that a tutorial was finished, any version of it (tests put the record back with it).</summary>
    internal static void ForgetTutorial(string id)
    {
        var kept = new List<string>();
        foreach (var entry in CompletedTutorials)
        {
            int at = entry.LastIndexOf('@');
            string entryId = at > 0 ? entry.Substring(0, at) : entry;
            if (!string.Equals(entryId, id, StringComparison.Ordinal)) kept.Add(entry);
        }
        SetString(KeyTutorialsDone, string.Join(",", kept));
    }

    /// <summary>The Characters tab's bust preview was sized from a picker
    /// until 1.9.1 (a multiple of its own size, in the steps below); its frame
    /// starts from what was picked there (<see cref="GetPreviewScale"/>).</summary>
    private const string KeyBustPreviewZoom = "bustPreviewZoom";

    private const string KeyListPictureScale = "listPictureScale";

    /// <summary>How big the pictures at the head of the Characters list's rows are, and so its rows: times the
    /// look's own row (2.0.0, Arco: "We can go with default of 2x for both, but now I feel like we could have a
    /// slider up top to change that as well"). One for both looks and every pack; 1 to 3, twice by default.</summary>
    public static double ListPictureScale
    {
        get
        {
            double v = GetDouble(KeyListPictureScale, 2.0);
            return double.IsNaN(v) || v < 1 || v > 3 ? 2.0 : v;
        }
        set => SetDouble(KeyListPictureScale, Math.Clamp(value, 1, 3));
    }

    /// <summary>The sizes the preview is offered at. Whole steps are exact;
    /// the halves resample, which the control says by dropping nearest
    /// neighbour.</summary>
    public static readonly double[] ZoomSteps = { 0.5, 1, 1.5, 2 };

    /// <summary>Whether a panel's help is unfolded (1.8.0), by the panel's
    /// name; folded until somebody opens it.</summary>
    public static bool GetHelpOpen(string panel) => panel.Length > 0 && GetBool("helpOpen." + panel, defaultValue: false);

    public static void SetHelpOpen(string panel, bool open)
    {
        if (panel.Length > 0) SetBool("helpOpen." + panel, open);
    }

    /// <summary>How large a tab's preview was dragged to (1.8.0), by the
    /// preview's name; 1 for its own size.</summary>
    public static double GetPreviewScale(string preview, double unset = 1)
    {
        // The Characters tab's bust, never dragged yet: from its old Preview size.
        if (preview == "characters.bust") unset = GetDouble(KeyBustPreviewZoom, unset);
        double scale = GetDouble("previewScale." + preview, unset);
        return double.IsNaN(scale) || scale <= 0 ? unset : scale;
    }

    /// <summary>NaN forgets it: the preview is back to its own size.</summary>
    public static void SetPreviewScale(string preview, double scale)
    {
        if (double.IsNaN(scale)) { Load().Remove("previewScale." + preview); Save(); }
        else SetDouble("previewScale." + preview, scale);
    }

    private const string DividersPrefix = "dividers|";

    /// <summary>Where a pack's dividers were left (2.0.0, <see cref="View.Dividers"/>): the shares of one grid's
    /// columns or rows, "0.2,0.8", by the pack's folder and the grid's key; null if never dragged.</summary>
    public static string? GetDividers(string pack, string key)
    {
        var d = Load();
        return d.TryGetValue(DividersPrefix + pack + "|" + key, out var v) && v != null ? v.ToString() : null;
    }

    public static void SetDividers(string pack, string key, string shares) => SetString(DividersPrefix + pack + "|" + key, shares);

    /// <summary>Every grid's shares written down for one pack, by the grid's key.</summary>
    public static IReadOnlyList<(string key, string shares)> AllDividers(string pack)
    {
        string head = DividersPrefix + pack + "|";
        return Load().Where(kv => kv.Key.StartsWith(head, StringComparison.Ordinal) && kv.Value != null)
                     .Select(kv => (kv.Key.Substring(head.Length), kv.Value.ToString() ?? ""))
                     .ToList();
    }

    private static double GetDouble(string key, double defaultValue)
    {
        var prefs = Load();
        if (!prefs.TryGetValue(key, out var raw) || raw == null) return defaultValue;
        try { return Convert.ToDouble(raw, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return defaultValue; }
    }

    private static void SetDouble(string key, double value)
    {
        Load()[key] = value;
        Save();
    }

    private static string GetString(string key, string fallback)
    {
        var d = Load();
        return d.TryGetValue(key, out var v) && v != null ? v.ToString() ?? fallback : fallback;
    }

    private static void SetString(string key, string value)
    {
        Load()[key] = value;
        Save();
    }

    private static Dictionary<string, object> Load()
    {
        if (_cache != null) return _cache;
        // Under the test suite, the defaults, kept in memory: the suite
        // neither reads the author's preferences - a test then passes or
        // fails by what they last picked, such as the bust preview's size -
        // nor writes over them.
        if (TestMode.Active) return _cache = new Dictionary<string, object>();
        try
        {
            _cache = File.Exists(FilePath)
                ? JsonConvert.DeserializeObject<Dictionary<string, object>>(File.ReadAllText(FilePath))
                  ?? new Dictionary<string, object>()
                : new Dictionary<string, object>();
        }
        catch { _cache = new Dictionary<string, object>(); }
        return _cache;
    }

    private static bool GetBool(string key, bool defaultValue)
    {
        var prefs = Load();
        if (!prefs.TryGetValue(key, out var raw) || raw == null) return defaultValue;
        try { return Convert.ToBoolean(raw); }
        catch { return defaultValue; }
    }

    private static void SetBool(string key, bool value)
    {
        Load()[key] = value;
        Save();
    }

    /// <summary>Writes the whole file. Best-effort by design: a preference that
    /// cannot be saved is not worth interrupting an author over.</summary>
    private static void Save()
    {
        if (TestMode.Active) return;
        try
        {
            var dir = Path.GetDirectoryName(FilePath)!;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonConvert.SerializeObject(Load(), Formatting.Indented));
        }
        catch { /* best-effort */ }
    }
}
