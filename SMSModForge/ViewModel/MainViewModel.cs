using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Validation;
using SMSModForge.Localization;

namespace SMSModForge.ViewModel;

/// <summary>
/// Top-level VM bound by <c>MainWindow</c>. Owns the loaded pack, the selected
/// outfit (which drives the preview + editor panel), and the file-system root
/// for the pack (so file pickers can resolve relative paths).
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IGameConditionEditor, ISuggestionSource, ILevelObjectMoves
{
    private ModPack _pack = PackRepository.CreateEmpty("Untitled");
    public ModPack Pack
    {
        get => _pack;
        private set { _pack = value; OnPropertyChanged(); OnPropertyChanged(nameof(PackName)); RaisePackIcon(); }
    }

    /// <summary>JSON snapshot of the pack as of the last load/save. Compared
    /// against the live serialization to detect unsaved edits — see
    /// <see cref="HasUnsavedChanges"/>.</summary>
    private string _savedSnapshot = "";

    /// <summary>Records the current pack state as "saved". Called after New,
    /// Open, and a successful Save.</summary>
    /// <summary>
    /// The EX header's unsaved dot (1.8.0). Read again, once things are quiet,
    /// after every step the undo history takes and every save or load - not on
    /// every keystroke, since knowing means writing the whole pack out - and
    /// only while an EX theme is on, the only look that shows it.
    /// </summary>
    public bool ShowsUnsaved { get; private set; }

    private bool _unsavedQueued;

    private void QueueUnsavedCheck()
    {
        var app = System.Windows.Application.Current;
        // Only from the window's own thread. A view model built anywhere else -
        // a test working without a window - has no dot to show, and a check
        // queued onto the window's thread would write its pack out (swapping
        // in the saved form of a game conversation's lines as it goes) while
        // the other thread is still changing it: in EX's test pass that
        // crashed a tester and showed another test lines that were not there.
        if (_unsavedQueued || app == null || !app.Dispatcher.CheckAccess()) return;
        _unsavedQueued = true;
        app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _unsavedQueued = false;
            bool now = ThemeManager.Current.IsEx && HasUnsavedChanges;
            if (now == ShowsUnsaved) return;
            ShowsUnsaved = now;
            OnPropertyChanged(nameof(ShowsUnsaved));
        }));
    }

    /// <summary>The pack as it is now is what is on disk.</summary>
    private void MarkSaved() => MarkSavedAs(null);

    /// <summary>The same, with <paramref name="written"/> the text just written for the pack, when the caller has it -
    /// the same string a fresh writing-out gives, nothing having changed the pack since, so it is not made again (a
    /// tenth of a second or more for a large pack, 2.0.0). A name of its own: tests find MarkSaved by name.</summary>
    private void MarkSavedAs(string? written)
    {
        QueueUnsavedCheck();
        if (written != null) _savedSnapshot = written;
        else using (OwnWords()) _savedSnapshot = PackRepository.SerializeAsSaved(Pack);
        _language?.MarkSaved();
        _versionOnDisk = Pack.PackVersion;
        // The string just made is the whole pack: suggestions read it in the
        // background rather than serializing it again.
        if (SmartSuggestionsOn) Suggestions.Rebuild(_savedSnapshot);
        SuggestionsTouched();
    }

    /// <summary>
    /// True when the in-memory pack differs from the last saved snapshot.
    /// Computed by re-serializing the model (the VMs write through to it), so
    /// it catches edits regardless of which field changed. The window's close
    /// handler reads this to prompt before discarding work.
    /// </summary>
    public bool HasUnsavedChanges
    {
        get
        {
            using (OwnWords())
                if (PackRepository.SerializeAsSaved(Pack) != _savedSnapshot) return true;

            // A translation edited and not yet written - the one up now, or
            // one switched away from. The pack in its own words has not
            // changed, so the comparison above cannot see either.
            return _language?.Unsaved == true || _heldTranslations.Count > 0;
        }
    }

    // ── Editing the pack in one of its translations ─────────────────────

    /// <summary>
    /// The language the pack is being edited in, or null for its own words.
    /// <para/>
    /// While one is up, every text a player reads shows that language, and
    /// editing one edits the translation. Nothing the game finds things by
    /// changes - see <see cref="Services.Translation.LanguageSession"/>, and
    /// the tests that compare a whole manifest before and after.
    /// </summary>
    private Services.Translation.LanguageSession? _language;

    /// <summary>
    /// One entry in the language list. Its label changes in place when the
    /// editor's own language does - "Default (English)" becomes "Standard
    /// (Englisch)" - rather than the entry being swapped for a new one: a box
    /// whose chosen entry is swapped out shows nothing at all, which read as
    /// the pack no longer being edited in any language (2026-09-27).
    /// </summary>
    public sealed class EditingLanguageOption : ObservableObject
    {
        public EditingLanguageOption(string code, string label)
        {
            Code = code;
            _label = label;
        }

        public string Code { get; }

        private string _label;
        public string Label
        {
            get => _label;
            set { if (_label == value) return; _label = value; OnPropertyChanged(); }
        }

        public override string ToString() => Label;
    }

    /// <summary>The pack's own words, then every language it could be edited
    /// in: those it already has, and those ModForge itself can be read in, so
    /// a new language is started by switching to it.</summary>
    public ObservableCollection<EditingLanguageOption> EditingLanguageOptions { get; } = new();

    /// <summary>The code of the language being edited; "" for the pack's own
    /// words. Setting it switches.</summary>
    public string EditingLanguage
    {
        get => _language?.Code ?? "";
        set
        {
            // A list being refilled empties the box for a moment, and an empty
            // box writes "" back here - which would leave the translation being
            // edited without anybody asking to.
            if (_refillingLanguageOptions) return;
            // Nothing chosen is not a choice. A box that lost its entry says
            // null; only an entry picked from the list switches, and the pack's
            // own words are an entry of their own (""). Anything else is said
            // back, so the box shows what is really being edited.
            if (value == null || !EditingLanguageOptions.Any(o => string.Equals(o.Code, value, StringComparison.OrdinalIgnoreCase)))
            {
                OnPropertyChanged(nameof(EditingLanguage));
                return;
            }
            SwitchEditingLanguage(value);
        }
    }

    private bool _refillingLanguageOptions;

    /// <summary>
    /// Translations edited and switched away from, not yet saved: each
    /// language's file as it will be written, by code.
    /// <para/>
    /// Held rather than written on the spot, so a translation is saved like
    /// everything else - listed with the pack's own changes before the save,
    /// written by it, and asked about when the pack is closed without one.
    /// Written when switching away, it was already on disk by the time of the
    /// save, and the list of changes had nothing to say about it.
    /// </summary>
    private readonly Dictionary<string, string> _heldTranslations = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The translation keys renames have moved since the pack was
    /// opened. See <see cref="Services.Translation.TextKeyMoves"/>.</summary>
    private readonly Services.Translation.TextKeyMoves _textKeyMoves = new();

    /// <summary>Whether the pack has any translation for a rename to keep in
    /// step: one up, one held, or one in its folder.</summary>
    private bool HasTranslations()
    {
        if (_language != null || _heldTranslations.Count > 0) return true;
        if (PackRoot == null) return false;
        string folder = PackTranslations.FolderOf(PackRoot);
        return Directory.Exists(folder) && PackTranslations.Files(PackRoot).Any();
    }

    /// <summary>
    /// Bring every translation of the pack in line with the renames made since
    /// it was opened (<see cref="_textKeyMoves"/>): each file whose lines move
    /// is held, to be written with the next save and listed before it like any
    /// other change to a translation. The language being edited is left to its
    /// session, which reads its file through the same moves.
    /// </summary>
    private void FileTranslationsWhereTheirTextsAre()
    {
        if (_textKeyMoves.IsEmpty || PackRoot == null) return;

        var codes = PackTranslations.Files(PackRoot)
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Concat(_heldTranslations.Keys)
            .Where(c => !string.Equals(c, _language?.Code, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        // The keys the pack's texts are under, and the texts to translate, are the pack's and the same for every
        // language: worked out once, not once per language (2.0.0). Each wrote the whole pack out and read it back,
        // twice per language - nine seconds of a save after one edit in a large pack with a few translations. The
        // loop only keeps text beside the pack; the pack does not change in it.
        // Both read one writing-out of the pack, read and never changed.
        Newtonsoft.Json.Linq.JObject? saved = null;
        Newtonsoft.Json.Linq.JObject Saved()
        {
            if (saved == null) using (OwnWords()) saved = Newtonsoft.Json.Linq.JObject.Parse(PackRepository.SerializeAsSaved(Pack));
            return saved;
        }
        HashSet<string>? made = null;
        PackTranslations.SourceSnapshot? snapshot = null;
        foreach (string code in codes)
        {
            var file = TranslationFileOf(code, out bool moved, () => made ??= MadeKeys(Saved()));
            if (!moved || file == null) continue;
            if (snapshot == null) using (OwnWords()) snapshot = PackTranslations.Snapshot(Pack, Saved());
            _heldTranslations[code] = PackTranslations.Text(Pack, code, snapshot.For(file), file);
        }
    }

    /// <summary>Every key the pack's texts are filed under now, in its own words - from
    /// <paramref name="saved"/>, the pack written out as it is now, when the caller has it.</summary>
    private HashSet<string> MadeKeys(Newtonsoft.Json.Linq.JObject? saved = null)
    {
        using (OwnWords()) return Services.Translation.TextKeyMoves.Made(Pack, saved);
    }

    public bool IsEditingTranslation => _language != null;

    /// <summary>The pack in its own words for as long as the scope is open.
    /// Wraps every read that must see the pack as it is rather than as it is
    /// being shown: saving, comparing, taking an undo step.</summary>
    private IDisposable OwnWords() => _language?.OwnWords(Pack) ?? NoScope.Instance;

    private sealed class NoScope : IDisposable
    {
        public static readonly NoScope Instance = new();
        public void Dispose() { }
    }

    private string OwnWordsSaved()
    {
        using (OwnWords()) return PackRepository.SerializeAsSaved(Pack);
    }

    /// <summary>
    /// What an undo step remembers. An ordinary one is the pack; one taken
    /// while a language is up is the pack in its own words AND what the
    /// language showed, because either alone restores the wrong thing.
    /// </summary>
    private PackPieces UndoStep(PackPieces? like)
    {
        if (_language == null) return PackPieces.Take(Pack, like);

        string shown = Services.Translation.LanguageSession.Header(_language.Code, _language.Shown(Pack));
        using (OwnWords()) return PackPieces.Take(Pack, like, shown);
    }

    /// <summary>
    /// One entry of the pack as it is now, held against the step's: for a restore that touched that entry and
    /// nothing else to know it put it back whole - without writing the rest of the pack out to find it the same.
    /// </summary>
    private bool IsAtEntry(PackPieces step, string section, int index)
    {
        long said = Services.UndoService.Said;
        int s = Array.IndexOf(step.Names, section);
        if (s < 0 || index < 0 || index >= step.Entries[s].Length) return false;
        object? entry = section switch
        {
            "places" => index < Pack.Places.Count ? Pack.Places[index] : null,
            "vanillaExtensions" => index < Pack.VanillaExtensions.Count ? Pack.VanillaExtensions[index] : null,
            "dialogues" => index < Pack.Dialogues.Count ? Pack.Dialogues[index] : null,
            _ => null,
        };
        if (entry == null || !string.Equals(ModelAssign.Written(entry), step.Entries[s][index].Text, StringComparison.Ordinal)) return false;
        Undo.Absorb(step, said);
        return true;
    }

    /// <summary>The pack as it is now, held against a step: for a restore to know it put back all of it.</summary>
    private bool IsAt(PackPieces step)
    {
        long said = Services.UndoService.Said;
        var now = UndoStep(step);
        if (!now.SameAs(step)) return false;
        Undo.Absorb(now, said);
        return true;
    }

    /// <summary>
    /// Switch the language the pack is edited in.
    /// <para/>
    /// Leaving a language keeps what it says, to be written with the next save
    /// (<see cref="_heldTranslations"/>), so switching away never loses a word
    /// and never writes one either. The switch is an undo step of its own, so
    /// it can be undone like any other edit - which also means an undo can
    /// never land somewhere with the wrong language's words in it.
    /// </summary>
    public void SwitchEditingLanguage(string code)
    {
        code ??= "";
        if (string.Equals(code, _language?.Code ?? "", StringComparison.OrdinalIgnoreCase)) return;

        // A translation lives beside the pack, so there has to be somewhere to
        // put it. A pack that has never been saved has nowhere yet.
        if (code.Length > 0 && PackRoot == null)
        {
            Tell(Loc.T("editingLanguage.saveFirst"), Loc.T("editingLanguage.title"), MessageBoxImage.Information);
            RaiseEditingLanguage();
            return;
        }

        CommitPendingRenames();
        Undo.Checkpoint();

        RebindKeepingSelection(() =>
        {
            if (_language != null)
            {
                HoldEditingLanguage();
                _language.Restore();
                _language = null;
            }
            if (code.Length > 0)
                _language = Services.Translation.LanguageSession.Enter(Pack, code, TranslationFileOf(code));
        }, asUndoStep: true);

        RaiseEditingLanguage();
        RefreshEditingLanguageOptions();
    }

    /// <summary>
    /// A language's translation as it stands in the editor: held since it was
    /// switched away from, or else as its file on disk says. Read fresh each
    /// time, so nothing that works on it can change what is held.
    /// </summary>
    private Shared.TextFile? TranslationFileOf(string code) => TranslationFileOf(code, out _);

    /// <summary>The same, saying whether a rename moved any of its lines on
    /// the way - every read goes through the moves, so whatever works on a
    /// translation finds its words under the keys the pack has now.</summary>
    private Shared.TextFile? TranslationFileOf(string code, out bool moved) => TranslationFileOf(code, out moved, () => MadeKeys());

    /// <param name="made">Gives the keys the pack's texts are under now (<see cref="MadeKeys"/>), for a caller going
    /// through several languages to work them out once.</param>
    private Shared.TextFile? TranslationFileOf(string code, out bool moved, Func<HashSet<string>> made)
    {
        moved = false;
        Shared.TextFile? file = _heldTranslations.TryGetValue(code, out var held)
            ? Shared.TextFile.Parse(held)
            : PackRoot == null ? null : Loc.Read(PackTranslations.PathOf(PackRoot, code));
        if (file == null || _textKeyMoves.IsEmpty) return file;

        moved = _textKeyMoves.Apply(file, made());
        return file;
    }

    /// <summary>What the language being edited would write to its file now.</summary>
    private string? EditingLanguageText()
    {
        if (_language == null || PackRoot == null) return null;

        string code = _language.Code;
        var file = _language.Translation(Pack, TranslationFileOf(code));

        // With the lines typed only in this language, which have no words of
        // the pack's own and would otherwise be set aside as unused.
        Shared.TextFile source;
        using (OwnWords()) source = PackTranslations.Source(Pack, file);
        return PackTranslations.Text(Pack, code, source, file);
    }

    /// <summary>Keep what the language being edited says, to be written with
    /// the next save - when anything in it has changed.</summary>
    private void HoldEditingLanguage()
    {
        if (_language == null || !_language.Unsaved) return;
        string? text = EditingLanguageText();
        if (text != null) _heldTranslations[_language.Code] = text;
    }

    /// <summary>Write what the language being edited says now to its file,
    /// staying in it, and every translation held since it was switched away
    /// from. Called on save, and before anything that works on the files
    /// themselves.</summary>
    private void WriteEditingLanguage()
    {
        if (PackRoot == null) return;
        if (_language != null)
        {
            string? text = EditingLanguageText();
            if (text != null)
            {
                Directory.CreateDirectory(PackTranslations.FolderOf(PackRoot));
                Loc.Write(PackTranslations.PathOf(PackRoot, _language.Code), text);
            }
            _heldTranslations.Remove(_language.Code);
        }
        foreach (var held in _heldTranslations)
        {
            Directory.CreateDirectory(PackTranslations.FolderOf(PackRoot));
            Loc.Write(PackTranslations.PathOf(PackRoot, held.Key), held.Value);
        }
        _heldTranslations.Clear();
    }

    /// <summary>
    /// What a save would change in the translations: each one held since it
    /// was switched away from, and the one being edited, against its file on
    /// disk - for the list shown before the save.
    /// </summary>
    /// <summary>What a save would write, against the pack as last saved: the
    /// manifest's changes, then the translations'. What the save prompt
    /// lists.</summary>
    internal List<PackChange> ChangesToSave()
    {
        string now;
        using (OwnWords()) now = PackRepository.SerializeAsSaved(Pack);
        var changes = PackDiff.Compute(_savedSnapshot, now);
        // And what the save writes into the translations, which the pack
        // itself does not show.
        changes.AddRange(TranslationChangesToSave());
        return changes;
    }

    internal List<PackChange> TranslationChangesToSave()
    {
        var changes = new List<PackChange>();
        if (PackRoot == null) return changes;

        var after = new Dictionary<string, string>(_heldTranslations, StringComparer.OrdinalIgnoreCase);
        if (_language != null && _language.Unsaved)
        {
            string? text = EditingLanguageText();
            if (text != null) after[_language.Code] = text;
        }
        if (after.Count == 0) return changes;
        Func<string, string?> placeOf;
        using (OwnWords()) placeOf = Validation.TranslationValidation.PlacesOfTexts(Pack);
        foreach (var language in after.OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase))
            changes.AddRange(TranslationDiff.Compute(language.Key,
                                                     Loc.Read(PackTranslations.PathOf(PackRoot, language.Key)),
                                                     Shared.TextFile.Parse(language.Value), placeOf));
        return changes;
    }

    /// <summary>
    /// Forget the language without writing it: the pack it belongs to is being
    /// replaced, and has already been saved or deliberately discarded by the
    /// time this runs.
    /// </summary>
    private void DropEditingLanguage()
    {
        _heldTranslations.Clear();
        _textKeyMoves.Clear();
        Renames.Clear();
        if (_language == null) return;
        _language.Restore();
        _language = null;
        RaiseEditingLanguage();
    }

    /// <summary>
    /// Run <paramref name="use"/> on the pack in its own words, with the
    /// translation files on disk current - for whatever reads or writes those
    /// files directly: bringing one up to date, checking them, translating by
    /// machine.
    /// <para/>
    /// Not merely inside <see cref="OwnWords"/>. While a language is up, the
    /// session holds what that language shows, and writes it over the file on
    /// the next save - so a machine translation written into the file behind
    /// its back would be thrown away. The language is written and left first,
    /// and entered again afterwards from the file as <paramref name="use"/>
    /// left it.
    /// </summary>
    public T WithTranslationFilesCurrent<T>(Func<ModPack, T> use)
    {
        // Translations held since they were switched away from go into their
        // files first: what works on the files must see them - filed where
        // their texts are now, after any rename.
        FileTranslationsWhereTheirTextsAre();
        if (_language == null && _heldTranslations.Count > 0) WriteEditingLanguage();
        if (_language == null || PackRoot == null) return use(Pack);

        string code = _language.Code;
        RebindKeepingSelection(() =>
        {
            WriteEditingLanguage();
            _language.Restore();
            _language = null;
        }, asUndoStep: false);
        try
        {
            return use(Pack);
        }
        finally
        {
            RebindKeepingSelection(() =>
            {
                var file = Loc.Read(PackTranslations.PathOf(PackRoot!, code));
                _language = Services.Translation.LanguageSession.Enter(Pack, code, file);
            }, asUndoStep: false);
            RaiseEditingLanguage();
        }
    }

    /// <summary>
    /// The translation files were changed by hand - one copied over another,
    /// one deleted: the list of languages to edit in is read again, and a
    /// language that was deleted while it was being edited is left for the
    /// default text, since there is nothing of it left to show.
    /// </summary>
    public void AfterTranslationFilesEdited(IReadOnlyCollection<string> deleted)
    {
        if (_language != null && deleted.Any(d => string.Equals(d, _language.Code, StringComparison.OrdinalIgnoreCase)))
            SwitchEditingLanguage("");
        RefreshEditingLanguageOptions();
    }

    private void RaiseEditingLanguage()
    {
        OnPropertyChanged(nameof(EditingLanguage));
        OnPropertyChanged(nameof(IsEditingTranslation));
        foreach (var c in Characters) c.RaiseTranslating();
        OnPropertyChanged(nameof(HasUnsavedChanges));
        RaiseTextLanguage();
    }

    /// <summary>
    /// The language the pack's words on screen are in: the one being edited,
    /// or the pack's own. What the node Text box and the rows are spell-checked
    /// in - they were always checked as US English, so a pack written in
    /// Portuguese, or a line being edited in Russian, was underlined from end
    /// to end (2026-09-27). As a culture Windows' speller knows by name:
    /// "pt" is asked for as pt-BR, "zh-Hans" as zh-CN.
    /// </summary>
    public System.Windows.Markup.XmlLanguage TextLanguage
        => System.Windows.Markup.XmlLanguage.GetLanguage(TextLanguageTag);

    /// <summary><see cref="TextLanguage"/> as its tag.</summary>
    public string TextLanguageTag
    {
        get
        {
            string code = _language?.Code ?? Pack?.OwnLanguage ?? "";
            if (string.IsNullOrWhiteSpace(code)) code = "en";
            try { return System.Globalization.CultureInfo.CreateSpecificCulture(code).Name is { Length: > 0 } specific ? specific : code; }
            catch (System.Globalization.CultureNotFoundException) { return code; }
        }
    }

    /// <summary>
    /// What a record the author has just added is called, in the language
    /// its name is written in - never the one the editor is shown in. It was
    /// the editor's, so a pack written in English got "Novo SFX" from an
    /// author reading the editor in Portuguese (2026-09-27).
    /// <para/>
    /// A name the pack translates - a character's, a quest's title - is in the
    /// language being edited, since that is the only language it is typed
    /// into. One it does not translate - an SFX's, a dialogue's, a folder's -
    /// is the same name in every language, so it is in the pack's own words
    /// whichever language is being edited. English when the editor has no
    /// translation into that language.
    /// </summary>
    public string NewName(string key, bool translated = false)
        => NewNames.In(translated && _language != null ? _language.Code : Pack.OwnLanguage, key);

    private void RaiseTextLanguage()
    {
        OnPropertyChanged(nameof(TextLanguage));
        OnPropertyChanged(nameof(TextLanguageTag));
        Services.Speller.UseLanguage(TextLanguageTag);
    }

    /// <summary>
    /// Fill the language list: the pack's own words, then every language the
    /// pack has a file for and every one ModForge can be read in, once each.
    /// </summary>
    public void RefreshEditingLanguageOptions()
    {
        var codes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in Loc.AvailableCodes()) codes.Add(code);
        if (PackRoot != null)
            foreach (var code in Services.Translation.PackTranslationJob.Languages(PackRoot))
                codes.Add(code);
        // And one held for the next save that has no file yet: texts moved into
        // a new translation (2.1.0) are looked at there before they are saved.
        foreach (var code in _heldTranslations.Keys) codes.Add(code);
        // The pack's own words are the first entry, not a translation of them.
        string own = Pack.OwnLanguage;
        codes.Remove(own);

        var wanted = new List<EditingLanguageOption>
        {
            new("", Loc.F("editingLanguage.own", "language", TranslationFiles.NativeName(own) ?? own)),
        };
        foreach (var code in codes)
            wanted.Add(new(code, (TranslationFiles.NativeName(code) ?? code) + "  (" + code + ")"));

        _refillingLanguageOptions = true;
        try
        {
            if (wanted.Select(o => o.Code).SequenceEqual(EditingLanguageOptions.Select(o => o.Code)))
            {
                // The same languages, perhaps named in another language now:
                // renamed where they are, so the one selected stays selected.
                for (int i = 0; i < wanted.Count; i++)
                    EditingLanguageOptions[i].Label = wanted[i].Label;
            }
            else
            {
                EditingLanguageOptions.Clear();
                foreach (var o in wanted) EditingLanguageOptions.Add(o);
            }
        }
        finally { _refillingLanguageOptions = false; }
        OnPropertyChanged(nameof(EditingLanguage));
        RaiseTextLanguage();
    }

    /// <summary>
    /// Say everything again, in the language the editor has just switched to.
    /// <para/>
    /// The window's own texts follow by themselves (see
    /// <see cref="Localization.LocSource"/>). What is left is what the code
    /// worked out and kept: every row, list and summary the views are built
    /// from, which the rebuild undo already uses makes again, landing on the
    /// same things; the language list's first entry; and the pack's issues,
    /// which are sentences.
    /// </summary>
    public void RefreshLanguage()
    {
        CommitPendingRenames();
        // Every row made anew: a row keeps words it worked out as it was made, in the language it was made in.
        // The rows an undo keeps (Reshow) are the very thing to drop here.
        _remakeRows = true;
        try { RebindKeepingSelection(() => { }, asUndoStep: false); }
        finally { _remakeRows = false; }
        RefreshEditingLanguageOptions();
        // Made once and kept: its "(none of the game's)" stayed in the language it was made in.
        _replaceOptions = null;
        if (PackRoot != null && Issues.Count > 0) Validate();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Whole-editor undo/redo. Snapshots the pack at commit boundaries
    /// (driven by the window's focus + Ctrl+Z/Y handlers) and restores by
    /// reloading + rebinding. See <see cref="Services.UndoService"/>.</summary>
    public Services.UndoService Undo { get; }

    /// <summary>Restores an undo/redo snapshot: reload the pack, rebind every
    /// view-model, then re-select the dialogue + node that were selected before,
    /// so the editor lands back where the user was.</summary>
    private void OnUndoRestore(Services.UndoService.Restore restore)
    {
        var step = restore.To;
        string? code = null;
        Shared.TextFile? shown = null;
        if (step.Language != null)
        {
            Services.Translation.LanguageSession.ReadHeader(step.Language, out var c, out var texts);
            code = c;
            shown = texts;
        }

        // Only what the step changed is put back, and only what shows it is
        // built again (1.10.0): until then every step but a place's read the
        // whole pack and rebuilt every tab - 1.1 to 1.4 s on a large pack. One
        // place, or one extension of a level, is all most steps on the Places
        // tab change: that entry alone - and when all it changed is where
        // things sit, written back through the views already on screen, the
        // way the gizmo wrote them. Any other step: the entries that differ
        // read into the pack, and the tabs they are on built again. Each way
        // is held to the step: the pack afterwards must be the step, piece for
        // piece, or the next way is tried - the last being the whole pack
        // read, as before. Not while a language is up: its session remembers
        // the pack's objects, and every one of them would have to be the same.
        // And where the editor was: what was picked when the edit being taken back was made (or, forward
        // again, once it had been) is picked again - an undo lands on the record it changed, wherever the
        // author has been since.
        var picks = restore.View as Picks;
        var phases = System.Diagnostics.Stopwatch.StartNew();
        // The tab the change was made on, and the record it was made to, on screen before the change is
        // put back - so the window can tell what the step changes on the page, and say so.
        if (picks != null)
        {
            Undo.Suspended = true;
            try
            {
                if (picks.Tab >= 0 && SelectedTabIndex != picks.Tab) SelectedTabIndex = picks.Tab;
                PickAgain(picks);
            }
            finally { Undo.Suspended = false; }
        }
        double onScreen = phases.Elapsed.TotalMilliseconds;
        HistoryPageShown?.Invoke();
        double noted = phases.Elapsed.TotalMilliseconds;
        LastRestore = "whole";   // English on purpose: for tests, never shown
        LastRestorePhases = "";
        // One of the ways that put a step back where it is shown: tried, and when it did the job, what the
        // step had picked is picked again.
        bool Fast(string way, Func<bool> put)
        {
            double from = phases.Elapsed.TotalMilliseconds;
            if (!put()) return false;
            double done = phases.Elapsed.TotalMilliseconds;
            LastRestore = way;
            PickedAgain(picks);
            LastRestorePhases = FormattableString.Invariant($"tab and record shown {onScreen:0.0} ms, page noted {noted - onScreen:0.0}, tried before {from - noted:0.0}, put back {done - from:0.0}, picked again {phases.Elapsed.TotalMilliseconds - done:0.0}");   // English on purpose: for tests, never shown
            return true;
        }
        if (code == null && _language == null && restore.From.Language == null)
        {
            var changes = restore.Changes;
            if (changes.Count == 0) { LastRestore = "nothing"; PickedAgain(picks); return; }   // English on purpose: for tests, never shown
            if (changes.Count == 1 && changes[0].Changed is { Count: 1 } one && changes[0].Name is "places" or "vanillaExtensions")
            {
                var entry = new Model.SnapshotDiff.Entry { Section = changes[0].Name, Index = one[0], ToPiece = changes[0].To[one[0]] };
                // Where things stand and what a light is like, written back through the rows on screen: what
                // the preview's own handles change, and what it is holding while they do.
                if (Fast("values", () => TryRestoreTransforms(entry, step))) return;   // English on purpose: for tests, never shown
                // Anything else of the objects - one renamed, added, taken out, given another picture: the
                // objects that differ, where they are.
                if (Fast("values", () => TryRestoreObjectRows(changes[0], step))) return;   // English on purpose: for tests, never shown
                if (Fast("entry", () => TryRestoreOneEntry(entry, step))) return;      // English on purpose: for tests, never shown
            }
            // A dialogue whose lines changed and nothing else of it: the lines given the step's values where they
            // are, their rows and the editor reading them again.
            if (changes.Count == 1 && Fast("values", () => TryRestoreDialogueLines(changes[0], step))) return;   // English on purpose: for tests, never shown
            // A screen whose objects changed and nothing else of it: those objects, where they are.
            if (changes.Count == 1 && Fast("values", () => TryRestoreUiNodes(changes[0], step))) return;         // English on purpose: for tests, never shown
            if (TryRestoreSections(restore, picks)) { LastRestore = "sections"; return; }           // English on purpose: for tests, never shown
        }

        var pack = PackRepository.Deserialize(restore.ToJson());
        if (pack == null) return;

        RebindKeepingSelection(() =>
        {
            Pack = pack;
            PackRepository.ActivePack = pack;
            // A step taken in a language comes back in that language: the pack
            // in its own words, with what the language showed laid over it.
            _language = code == null ? null : Services.Translation.LanguageSession.Enter(pack, code, shown);

            // It knows what the language said at that step, not what the file
            // on disk says - so it cannot claim nothing is unsaved.
            _language?.MarkUnsaved();
        }, asUndoStep: false, picks: picks);
        RaiseEditingLanguage();
    }

    /// <summary>Raised as an undo or redo has brought up the tab and the record its step was made on, and
    /// is about to put the step back: for the window to note what the page shows, to mark what changes.</summary>
    public event Action? HistoryPageShown;

    /// <summary>After a step was put back where it is shown: what the step had picked, picked again - which
    /// says things and edits nothing, so nothing is left for the next look.</summary>
    private void PickedAgain(Picks? picks)
    {
        if (picks == null) return;
        Undo.Suspended = true;
        try { PickAgain(picks); }
        finally { Undo.Suspended = false; }
        Undo.SeenAll();
    }

    /// <summary>
    /// Put back an undo step that changed one place, or one extension of a
    /// level, and nothing else: that entry is swapped for the one in the
    /// snapshot and only its own view is built again. The whole editor used to
    /// be - every tab, every place - so undoing an object nudged in the
    /// preview took a second or more on a large pack (2026-09-27).
    /// <para/>
    /// Held to the same result as a full restore: the pack afterwards must
    /// serialize to exactly the snapshot being restored, or the full restore
    /// runs after all. False whenever it did not do the whole job itself.
    /// </summary>
    private bool TryRestoreOneEntry(Model.SnapshotDiff.Entry entry, PackPieces step)
    {
        bool done;
        Undo.Suspended = true;
        try
        {
            done = entry.Section switch
            {
                "places" => SwapPlace(entry),
                "vanillaExtensions" => SwapVanillaExtension(entry),
                _ => false,
            };
            if (done)
            {
                // Names an entry gives other lists - a level, an object - in
                // case the step renamed one. Each is a moment's work.
                RebuildPlaceNameOptions();
                RebuildGameObjectNameOptions();
                RebuildSelectedNodeOverlayOptions();
            }
        }
        catch (Newtonsoft.Json.JsonException) { done = false; }
        finally { Undo.Suspended = false; }

        // Nothing less than the full restore would have produced will do: the entry must be the step's. (The
        // rest of the pack was not touched.)
        return done && IsAtEntry(step, entry.Section, entry.Index);
    }

    /// <summary>
    /// Put back a step that only moved, turned or resized objects on a place -
    /// a drag of the gizmo, undone - by writing the numbers back through the
    /// views already on screen. Swapping the place's view for a new one made
    /// the Places tab build its panels again, a third of a second on a large
    /// pack, for objects that had only moved (2026-09-27).
    /// <para/>
    /// The trees have to be the same shape, and the result is held to the
    /// snapshot like every other way of restoring: anything the numbers do not
    /// cover leaves the pack different from it, and the next way is tried.
    /// </summary>
    private bool TryRestoreTransforms(Model.SnapshotDiff.Entry entry, PackPieces step)
    {
        IList<GameObjectViewModel>? views = null;
        List<GameObjectDef>? defs = null;
        try
        {
            switch (entry.Section)
            {
                case "places":
                {
                    if (entry.Index < 0 || entry.Index >= Pack.Places.Count) return false;
                    int at = IndexOfModel(Places, Pack.Places[entry.Index], p => p.Model);
                    var def = EntryOf<PlaceDef>(entry);
                    if (at < 0 || def == null || def.Key != Pack.Places[entry.Index].Key) return false;
                    views = Places[at].GameObjects;
                    defs = def.GameObjects;
                    break;
                }
                case "vanillaExtensions":
                {
                    if (entry.Index < 0 || entry.Index >= Pack.VanillaExtensions.Count) return false;
                    int at = IndexOfModel(VanillaExtensions, Pack.VanillaExtensions[entry.Index], v => v.Model);
                    var def = EntryOf<VanillaPlaceExtensionDef>(entry);
                    if (at < 0 || def == null || def.Source != Pack.VanillaExtensions[entry.Index].Source) return false;
                    views = VanillaExtensions[at].GameObjects;
                    defs = def.GameObjects;
                    break;
                }
                default: return false;
            }
        }
        catch (Newtonsoft.Json.JsonException) { return false; }

        if (!SameShape(views, defs)) return false;
        Undo.Suspended = true;
        try { MoveBack(views, defs); }
        finally { Undo.Suspended = false; }
        return IsAtEntry(step, entry.Section, entry.Index);
    }

    /// <summary>
    /// A dialogue put back line by line (1.10.0): when a step changed the lines of one dialogue - what they say
    /// or do, which there are, where each hangs - and nothing of the dialogue's own, each line that differs is
    /// given the step's values where it is (Model.ModelAssign) and its row told to read itself again, a line
    /// the step has and the dialogue has not gets a row, and one it has not loses its row
    /// (DialogueViewModel.ReadLinesAgain). The dialogue's view, the rows of every other line and the editor
    /// stay the ones on screen; putting the dialogue's view back whole built every line's row again and picked
    /// the line again - a quarter of a second and more on a large pack for one word taken back, and over a
    /// second, the page drawn again, for a line added. Anything else a step did to a dialogue goes the longer
    /// way.
    /// </summary>
    private bool TryRestoreDialogueLines(PackPieces.SectionChange change, PackPieces step)
    {
        if (change.Name != "dialogues" || change.Changed is not { Count: 1 } one) return false;
        int index = one[0];
        if (index < 0 || index >= Pack.Dialogues.Count) return false;
        var live = Pack.Dialogues[index];
        int at = IndexOfModel(Dialogues, live, d => d.Model);
        if (at < 0) return false;
        var view = Dialogues[at];
        DialogueDef? def;
        try { def = EntryOf<DialogueDef>(new Model.SnapshotDiff.Entry { To = change.To[index].Text }); }
        catch (Newtonsoft.Json.JsonException) { return false; }
        if (def == null || def.Key != live.Key) return false;

        // Nothing of the dialogue itself may differ - its lines and which of them it starts from aside: the
        // rest is shown by its own view, which this leaves alone.
        var liveNodes = live.Nodes;
        var defNodes = def.Nodes;
        var liveRoots = live.RootNodeIds;
        var defRoots = def.RootNodeIds;
        string own, stepsOwn;
        live.Nodes = new List<DialogueNodeDef>();
        def.Nodes = new List<DialogueNodeDef>();
        live.RootNodeIds = new List<int>();
        def.RootNodeIds = new List<int>();
        try { own = ModelAssign.Written(live); stepsOwn = ModelAssign.Written(def); }
        finally { live.Nodes = liveNodes; def.Nodes = defNodes; live.RootNodeIds = liveRoots; def.RootNodeIds = defRoots; }
        if (!string.Equals(own, stepsOwn, StringComparison.Ordinal)) return false;

        Undo.Suspended = true;
        try
        {
            if (!view.ReadLinesAgain(def, out var changed)) return false;
            foreach (var row in changed) row.RefreshAll();
            // A line that is no longer there is no longer the one in the editor.
            if (SelectedNode != null && ReferenceEquals(SelectedDialogue, view) && !view.Nodes.Contains(SelectedNode)) SelectedNode = null;
            // The line in the editor, read again the way picking it reads it - and its sounds' rows made
            // again: each holds the line's own entry for its sound, which is another now (they showed the
            // values the undo had taken back, and went on changing an entry no longer the line's).
            if (SelectedNode is { } picked && changed.Contains(picked))
            {
                SelectedNode = picked;
                _cueRowsFor = null;
                RebuildCueRows();
            }
        }
        finally { Undo.Suspended = false; }
        return IsAtEntry(step, "dialogues", index);
    }

    /// <summary>
    /// A place, or a game's level, put back object by object (1.10.0): when a step changed its objects - what
    /// one says, which there are, where each is among its siblings - and nothing of the place's own, the
    /// objects that differ are put back where they are (GameObjectRows): every other row, the tree and the
    /// preview's own picture of the place stay. Before, only a move was put back this way; an object added,
    /// taken out, renamed or given another picture made the place's whole view again - close to a second on a
    /// game's level. Anything else a step did to a place goes the longer way.
    /// </summary>
    private bool TryRestoreObjectRows(PackPieces.SectionChange change, PackPieces step)
    {
        if (change.Changed is not { Count: 1 } one) return false;
        int index = one[0];
        if (change.From[index] is not SplitPiece from || change.To[index] is not SplitPiece to) return false;
        // The place's own values the same - but for its recycle bin, which a deletion and its undo change with the
        // objects (after 1.10.0): read from the step's own values and its rows made again, below.
        List<BinnedObjectDef>? bin = null;
        if (!from.Parts[0].SameTextAs(to.Parts[0]) && !SameButTheBin(from.Parts[0].Text, to.Parts[0].Text, out bin)) return false;
        long said = Services.UndoService.Said;
        Undo.Suspended = true;
        try
        {
            switch (change.Name)
            {
                case "places":
                {
                    if (index < 0 || index >= Pack.Places.Count) return false;
                    int at = IndexOfModel(Places, Pack.Places[index], p => p.Model);
                    if (at < 0 || !Places[at].ReadObjectsAgain(from, to)) return false;
                    if (bin != null)
                    {
                        Places[at].Model.RecycleBin = bin;
                        Places[at].Objects.ReadBinAgain();
                    }
                    break;
                }
                case "vanillaExtensions":
                {
                    if (index < 0 || index >= Pack.VanillaExtensions.Count) return false;
                    int at = IndexOfModel(VanillaExtensions, Pack.VanillaExtensions[index], v => v.Model);
                    if (at < 0 || !VanillaExtensions[at].ReadObjectsAgain(from, to)) return false;
                    if (bin != null)
                    {
                        VanillaExtensions[at].Model.RecycleBin = bin;
                        VanillaExtensions[at].Objects.ReadBinAgain();
                    }
                    break;
                }
                default: return false;
            }
            // Names an object gives other lists, in case the step renamed one.
            RebuildGameObjectNameOptions();
            RebuildSelectedNodeOverlayOptions();
        }
        finally { Undo.Suspended = false; }
        using (OwnWords())
            if (!step.Holds(Pack, change.Name, one)) return false;
        Undo.Absorb(step, said);
        return true;
    }

    /// <summary>
    /// Whether a place's own values (written without its objects) differ only in its recycle bin, and if so the
    /// bin <paramref name="to"/> has, read as a step is read. False when anything else differs, or either cannot
    /// be read.
    /// </summary>
    private static bool SameButTheBin(string from, string to, out List<BinnedObjectDef>? bin)
    {
        bin = null;
        try
        {
            var a = Newtonsoft.Json.Linq.JObject.Parse(from);
            var b = Newtonsoft.Json.Linq.JObject.Parse(to);
            var kept = b["recycleBin"];
            a.Remove("recycleBin");
            b.Remove("recycleBin");
            if (!Newtonsoft.Json.Linq.JToken.DeepEquals(a, b)) return false;
            bin = kept?.ToObject<List<BinnedObjectDef>>(Newtonsoft.Json.JsonSerializer.Create(PackRepository.ManifestSettings))
                  ?? new List<BinnedObjectDef>();
            return true;
        }
        catch (Newtonsoft.Json.JsonException) { return false; }
    }

    /// <summary>
    /// A screen put back object by object (1.10.0): when a step changed the objects of one screen - what one
    /// says, which there are, where each hangs - and nothing of the screen's own, the objects that differ are
    /// given the step's values where they are, one the step has and the screen has not gets a row, one it has
    /// not loses its row (UiViewModel.ReadNodesAgain; the step keeps a screen object by object -
    /// Model.SplitPiece - so which differ is known without reading anything). The screen's view, the tree and
    /// the rows of every other object stay the ones on screen. Before, the whole screen was read and every
    /// row built again: a third of a second on a pack that changes one of the game's larger screens, for one
    /// object nudged in the preview. Anything else a step did to a screen goes the longer way.
    /// </summary>
    private bool TryRestoreUiNodes(PackPieces.SectionChange change, PackPieces step)
    {
        if (change.Name != "uis" || change.Changed is not { Count: 1 } one) return false;
        int index = one[0];
        if (index < 0 || index >= Pack.Uis.Count) return false;
        if (change.From[index] is not SplitPiece from || change.To[index] is not SplitPiece to) return false;
        int at = IndexOfModel(Uis, Pack.Uis[index], u => u.Model);
        if (at < 0) return false;
        long said = Services.UndoService.Said;
        Undo.Suspended = true;
        try
        {
            if (!Uis[at].ReadNodesAgain(from, to)) return false;
        }
        finally { Undo.Suspended = false; }
        // Held to the step: the screen, written out object by object, is what the step has.
        using (OwnWords())
            if (!step.Holds(Pack, "uis", one)) return false;
        Undo.Absorb(step, said);
        return true;
    }

    /// <summary>How the last undo or redo was put back: "values" (written back through the views on screen),
    /// "entry" (one place's view made again), "sections" (the entries that differ read, their tabs built again),
    /// "whole" (the whole pack read, every tab built again) or "nothing" - for tests.</summary>
    internal string LastRestore { get; private set; } = "";

    /// <summary>
    /// The tabs' lists by the sections of the pack they show: what is built again when a step changes one. A
    /// section not named here (the pack's own name and version, the game's conditions) is put back by reading
    /// the whole pack.
    /// </summary>
    private Action? RebindOf(string section) => section switch
    {
        "characters" or "actors" or "actorFolders" => RebindPeople,
        "places" or "placeFolders" => RebindPlaces,
        "vanillaExtensions" => RebindVanillaExtensions,
        "mapButtons" => RebindMapButtons,
        "gameMapButtons" => RebindGameMapButtons,
        "dialogues" or "dialogueFolders" => RebindDialogues,
        "variables" or "variableFolders" => RebindVariables,
        "scenes" or "sceneFolders" => RebindScenes,
        "npcs" or "npcFolders" => RebindNpcs,
        "wallpapers" or "wallpaperFolders" => RebindWallpapers,
        "effects" or "effectFolders" => RebindEffects,
        "music" or "musicFolders" => RebindMusic,
        "sfx" or "sfxFolders" => RebindSfx,
        "integrationRules" or "integrationFolders" => RebindIntegrationRules,
        Shared.ActionSets.ListKey or Shared.ActionSets.FoldersKey => RebindActionSets,
        "quests" or "questFolders" => RebindQuests,
        "uis" or "uiFolders" => RebindUis,
        _ => null,
    };

    private void RebindPeople()
    {
        RebindCharacters();
        RebindActors();
    }

    /// <summary>
    /// Put back a step by its sections (1.10.0): the entries that differ are read into the pack where the old
    /// ones were (Model.PackPieces.Apply - every other entry stays the object it was), and the tabs those
    /// sections are on are built again, with the lists of names the others read from them. Selection kept as a
    /// whole restore keeps it. False when it did not do the whole job: the whole restore that follows puts
    /// right whatever this left.
    /// </summary>
    private bool TryRestoreSections(Services.UndoService.Restore restore, Picks? picks = null)
    {
        var changes = restore.Changes;
        var rebinds = new List<Action>();
        foreach (var change in changes)
        {
            var rebind = RebindOf(change.Name);
            if (rebind == null) return false;
            if (!rebinds.Contains(rebind)) rebinds.Add(rebind);
        }
        bool applied = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double read = 0, rebound = 0, options = 0;
        try
        {
            RebindKeepingSelection(() => { applied = PackPieces.Apply(Pack, changes, out _); read = clock.Elapsed.TotalMilliseconds; }, asUndoStep: false, rebind: () =>
            {
                if (!applied) return;
                // People are merged as the whole pack is when read (PackRepository.Deserialize).
                if (rebinds.Contains(RebindPeople)) CharacterMerge.Apply(Pack);
                foreach (var rebind in rebinds) rebind();
                rebound = clock.Elapsed.TotalMilliseconds;
                RebuildOptionsAfterRebind();
                options = clock.Elapsed.TotalMilliseconds;
            }, absorb: false, picks: picks);
        }
        catch (Newtonsoft.Json.JsonException) { return false; }
        double selected = clock.Elapsed.TotalMilliseconds;
        bool exact = applied && HoldsWhatWasPutBack(restore, rebinds);
        LastRestoreTimes = FormattableString.Invariant($"read {read:0.0} ms, tabs rebuilt {rebound - read:0.0}, names {options - rebound:0.0}, selection {selected - options:0.0}, held to the step {clock.Elapsed.TotalMilliseconds - selected:0.0}");   // English on purpose: for tests, never shown
        return exact;
    }

    /// <summary>The sections a tab's lists are built from: what building them again could have touched.</summary>
    private string[] SectionsOf(Action rebind)
    {
        if (rebind == RebindPeople) return new[] { "characters", "actors", "actorFolders" };
        if (rebind == RebindPlaces) return new[] { "placeFolders" };
        if (rebind == RebindDialogues) return new[] { "dialogueFolders" };
        if (rebind == RebindVariables) return new[] { "variableFolders" };
        if (rebind == RebindScenes) return new[] { "sceneFolders" };
        if (rebind == RebindNpcs) return new[] { "npcFolders" };
        if (rebind == RebindWallpapers) return new[] { "wallpaperFolders" };
        if (rebind == RebindEffects) return new[] { "effectFolders" };
        if (rebind == RebindMusic) return new[] { "musicFolders" };
        if (rebind == RebindSfx) return new[] { "sfxFolders" };
        if (rebind == RebindIntegrationRules) return new[] { "integrationFolders" };
        if (rebind == RebindActionSets) return new[] { Shared.ActionSets.FoldersKey };
        if (rebind == RebindQuests) return new[] { "questFolders" };
        if (rebind == RebindUis) return new[] { "uiFolders" };
        return Array.Empty<string>();
    }

    /// <summary>
    /// A restore by sections held to its step (1.10.0): what it put back - the entries it read, the sections
    /// it made again - and the lists the tabs it built again keep, written out and held against the step's.
    /// Everything else is the objects it was, which nothing here touched; writing all of it out to find it
    /// the same took as long as the restore.
    /// </summary>
    private bool HoldsWhatWasPutBack(Services.UndoService.Restore restore, List<Action> rebinds)
    {
        long said = Services.UndoService.Said;
        var step = restore.To;
        // All of a section a tab's building could have touched; of any other, the entries that were read.
        var whole = new HashSet<string>(rebinds.SelectMany(SectionsOf), StringComparer.Ordinal);
        using (OwnWords())
        {
            foreach (var change in restore.Changes)
                if (!whole.Contains(change.Name) && !step.Holds(Pack, change.Name, change.Changed)) return false;
            foreach (string section in whole)
                if (!step.Holds(Pack, section)) return false;
        }
        Undo.Absorb(step, said);
        return true;
    }

    /// <summary>Where the last restore by sections spent its time - for tests.</summary>
    internal string LastRestoreTimes { get; private set; } = "";

    /// <summary>Where the last restore put back where it is shown spent its time - for tests.</summary>
    internal string LastRestorePhases { get; private set; } = "";


    private static bool SameShape(IList<GameObjectViewModel> views, List<GameObjectDef> defs)
    {
        if (views.Count != defs.Count) return false;
        for (int i = 0; i < views.Count; i++)
        {
            var v = views[i];
            var d = defs[i];
            if (!SameShape(v.Children, d.Children) || v.Npcs.Count != d.Npcs.Count) return false;
            for (int n = 0; n < v.Npcs.Count; n++)
                if (!SameShape(v.Npcs[n].Children, d.Npcs[n].Children)) return false;
        }
        return true;
    }

    /// <summary>Each object and NPC part to where the snapshot has it, through
    /// its view, so the preview, the boxes and the gizmo follow as they do a drag.</summary>
    private static void MoveBack(IList<GameObjectViewModel> views, List<GameObjectDef> defs)
    {
        for (int i = 0; i < views.Count; i++)
        {
            var v = views[i];
            var d = defs[i];
            if (v.X != d.X) v.X = d.X;
            if (v.Y != d.Y) v.Y = d.Y;
            if (v.RotationZ != d.RotationZ) v.RotationZ = d.RotationZ;
            if (v.ScaleX != d.ScaleX) v.ScaleX = d.ScaleX;
            if (v.ScaleY != d.ScaleY) v.ScaleY = d.ScaleY;
            LightBack(v, d);
            MoveBack(v.Children, d.Children);
            for (int n = 0; n < v.Npcs.Count; n++)
            {
                var pv = v.Npcs[n];
                var pd = d.Npcs[n];
                MoveBack(pv.Body, pd.Body);
                MoveBack(pv.Shadow, pd.Shadow);
                MoveBack(pv.Blink, pd.Blink);
                MoveBack(pv.Wet, pd.Wet);
                MoveBack(pv.Children, pd.Children);
            }
        }
    }

    /// <summary>
    /// An object's light to what the step has (1.10.0): given the step's values where it is, so the light the
    /// panel beside the picture is showing is still the object's - or, a light added or taken away, the step's
    /// own put in its place. What it knows of the game's (the layers a lamp of the game's lights) stays with it.
    /// </summary>
    private static void LightBack(GameObjectViewModel v, GameObjectDef d)
    {
        var mine = v.Model.Light;
        bool sameLight = mine == null ? d.Light == null
                       : d.Light != null && string.Equals(ModelAssign.Written(mine), ModelAssign.Written(d.Light), StringComparison.Ordinal);
        if (sameLight && v.Model.RemoveLight == d.RemoveLight) return;
        if (mine != null && d.Light != null)
        {
            if (ModelAssign.Into(mine, d.Light)) v.Light?.RefreshAll();
        }
        else
        {
            if (d.Light != null && mine == null) d.Light.GameLayers = v.Model.BaselineLight?.GameLayers;
            v.Model.Light = d.Light;
        }
        v.Model.RemoveLight = d.RemoveLight;
        v.RefreshLight();
    }

    private static void MoveBack(NpcTransformViewModel v, NpcTransform? d)
    {
        if (d == null) return;
        if (v.X != d.X) v.X = d.X;
        if (v.Y != d.Y) v.Y = d.Y;
        if (v.Z != d.Z) v.Z = d.Z;
        if (v.RotX != d.RotX) v.RotX = d.RotX;
        if (v.RotY != d.RotY) v.RotY = d.RotY;
        if (v.RotZ != d.RotZ) v.RotZ = d.RotZ;
        if (v.ScaleX != d.ScaleX) v.ScaleX = d.ScaleX;
        if (v.ScaleY != d.ScaleY) v.ScaleY = d.ScaleY;
        if (v.ScaleZ != d.ScaleZ) v.ScaleZ = d.ScaleZ;
    }

    private T? EntryOf<T>(Model.SnapshotDiff.Entry entry) where T : class
        => entry.ToPiece is SplitPiece parts ? parts.Build() as T
           : Newtonsoft.Json.JsonConvert.DeserializeObject<T>(entry.ToPiece?.Text ?? entry.To, PackRepository.ManifestSettings);

    private bool SwapPlace(Model.SnapshotDiff.Entry entry)
    {
        if (entry.Index < 0 || entry.Index >= Pack.Places.Count) return false;
        var was = Pack.Places[entry.Index];
        var def = EntryOf<PlaceDef>(entry);
        if (def == null || def.Key != was.Key) return false;
        int at = IndexOfModel(Places, was, p => p.Model);
        if (at < 0) return false;

        bool selected = ReferenceEquals(SelectedPlace, Places[at]);
        Pack.Places[entry.Index] = def;
        var vm = new PlaceViewModel(def);
        Places[at] = vm;
        PlaceTree.Build(Places);
        if (selected) SelectedPlace = vm;
        return true;
    }

    private bool SwapVanillaExtension(Model.SnapshotDiff.Entry entry)
    {
        if (entry.Index < 0 || entry.Index >= Pack.VanillaExtensions.Count) return false;
        var was = Pack.VanillaExtensions[entry.Index];
        var def = EntryOf<VanillaPlaceExtensionDef>(entry);
        if (def == null || def.Source != was.Source) return false;
        int at = IndexOfModel(VanillaExtensions, was, v => v.Model);
        if (at < 0) return false;

        bool selected = ReferenceEquals(SelectedVanillaExtension, VanillaExtensions[at]);
        Pack.VanillaExtensions[entry.Index] = def;
        var vm = new VanillaPlaceExtensionViewModel(def);
        VanillaExtensions[at] = vm;
        if (selected) SelectedVanillaExtension = vm;
        return true;
    }

    private static int IndexOfModel<TVm, TModel>(IList<TVm> views, TModel model, Func<TVm, TModel> modelOf)
        where TModel : class
    {
        for (int i = 0; i < views.Count; i++)
            if (ReferenceEquals(modelOf(views[i]), model)) return i;
        return -1;
    }

    /// <summary>
    /// Rebuild every view over the pack, landing back on whatever was being
    /// edited.
    /// <para/>
    /// Shared by undo and by switching the language a pack is edited in: both
    /// change what the model holds underneath the views, and both would
    /// otherwise drop the author onto the first item of every list - which,
    /// after switching to Spanish to check one line, reads as the editor
    /// having thrown them somewhere else.
    /// </summary>
    private void RebindKeepingSelection(Action swap, bool asUndoStep, Action? rebind = null, bool absorb = true, Picks? picks = null)
    {

        var was = picks ?? PicksNow();

        Undo.Suspended = true;
        try
        {
            swap();
            if (rebind != null) rebind(); else RebindAll();
            // ...and nothing else. Putting a change back does not re-check the
            // pack, because no other edit does either: the issue list is built
            // when a pack is opened, saved or published, and typing a line or
            // deleting a character never touches it. Undo used to be the one
            // edit in the editor that refreshed it, which was not a rule so
            // much as an accident of where the call had been put - and it cost
            // about 640ms on a large pack, against 43ms to read the snapshot
            // that actually does the work.
        }
        finally { Undo.Suspended = false; }

        PickAgain(was);

        // An undo is already a step; a switch of language is one of its own,
        // so the language can be switched back by undoing it. After what was
        // picked is picked again (1.10.0): picking says things and edits
        // nothing, and said after the pack was taken in it had the next box
        // left look at the whole pack for nothing.
        if (asUndoStep) Undo.Checkpoint();
        else if (absorb) Undo.AbsorbCurrentAsBaseline();
    }

    private int _commandDepth;
    private bool _movedInHistory;

    private void CommandBeginning()
    {
        // A command run by a command is part of it: one step for the lot.
        if (_commandDepth++ > 0) return;
        Undo.CheckpointIfTouched();
        Undo.NoteViewBeforeCommand();
    }

    private void CommandDone()
    {
        if (_commandDepth > 0) _commandDepth--;
        if (_commandDepth > 0) return;
        // An undo or a redo: the pack is the step it put back, held to it already.
        if (_movedInHistory) { _movedInHistory = false; Undo.CheckpointIfTouched(); }
        else Undo.Checkpoint();
        Undo.CommandEnded();
    }

    /// <summary>
    /// The window is closed: this editor no longer answers to commands. (They are heard through events of
    /// RelayCommand's own, which outlive the window - every editor a test run had opened was still looking at
    /// its pack at every command of the one on screen.)
    /// </summary>
    public void DetachFromCommands()
    {
        RelayCommand.Executing -= CommandBeginning;
        RelayCommand.Executed -= CommandDone;
    }

    /// <summary>What is picked on every tab: remembered with each undo step (Services.UndoService.CaptureView)
    /// and across the tabs' lists being built again.</summary>
    private sealed class Picks
    {
        public Pick Dialogue = null!, Line = null!, Character = null!, Outfit = null!, Place = null!, Extension = null!, MapButton = null!, GameMapButton = null!,
                    Npc = null!, Scene = null!, Wallpaper = null!, Effect = null!, Music = null!, Sfx = null!, Variable = null!, Rule = null!, ActionSet = null!, Quest = null!,
                    QuestTask = null!, Ui = null!;
        public string? QuestTaskKey, UiNodeName;
        public Model.UiNodeDef? UiNode;
        /// <summary>The tab that was open: where the edit was made, which an undo of it goes back to (the
        /// author, 1.10.0: "Undoing/redoing should show the user what's actually being undone/redone").</summary>
        public int Tab = -1;
        /// <summary>Where the object picked on a screen is in its tree: which child of which child. Names
        /// repeat across a screen, and by name alone an undo landed on the first object so named.</summary>
        public int[]? UiNodePath;
        /// <summary>Everything else that is picked from a list, found by looking (<see cref="OtherPicksOf"/>).</summary>
        public List<OtherPick> Others = new();
    }

    // ── What is picked, found by looking ────────────────────────────────
    //
    // The picks above are named one by one, and a list added to the editor later would not be among them: an
    // undo of something done on it would be right in the pack and leave the author looking at another record.
    // So what is picked is also found the way the page's own lists find it (1.10.0): any "Selected..." of the
    // editor - or of a record that is itself picked - that can be set and holds one of the records of a list
    // beside it is remembered with that list, and picked again from it. Nothing is said anywhere about which
    // lists there are; a new one is followed because it is there. (HistoryFollowsEveryListTests holds every
    // such "Selected..." to having a list to be found in.)

    /// <summary>One thing picked from a list, and what is picked inside it.</summary>
    private sealed class OtherPick
    {
        public System.Reflection.PropertyInfo Selected = null!, List = null!;
        public Pick Pick = null!;
        public List<OtherPick> Inner = new();
    }

    /// <summary>A kind's "Selected..." properties that hold a record's view, each with the lists of the same
    /// kind beside it.</summary>
    internal static (System.Reflection.PropertyInfo Selected, System.Reflection.PropertyInfo[] Lists)[] SelectablesOf(Type kind)
        => Selectables.GetOrAdd(kind, static k =>
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
            var all = k.GetProperties(flags).Where(p => p.GetIndexParameters().Length == 0).ToArray();
            var found = new List<(System.Reflection.PropertyInfo, System.Reflection.PropertyInfo[])>();
            foreach (var p in all)
            {
                if (!p.Name.StartsWith("Selected", StringComparison.Ordinal) || p.GetMethod == null || p.SetMethod is not { IsPublic: true }) continue;
                var of = p.PropertyType;
                if (of.IsValueType || of == typeof(string) || of.GetProperty("Model", flags) == null) continue;
                var lists = all.Where(q => q.GetMethod != null && typeof(System.Collections.IList).IsAssignableFrom(q.PropertyType)
                                           && q.PropertyType.IsGenericType && q.PropertyType.GetGenericArguments() is { Length: 1 } args
                                           && (of.IsAssignableFrom(args[0]) || args[0].IsAssignableFrom(of))).ToArray();
                found.Add((p, lists));
            }
            // Two that hold the same kind of view are one pick and a way to it: the game's conversations are a
            // list of their own, and picking from it picks the dialogue. Setting the way to it again would pick
            // over what the pick itself was just put back to - so only the pick is followed: the plainer name.
            return found.GroupBy(f => f.Item1.PropertyType)
                        .Select(same => same.OrderBy(f => f.Item1.Name.Length).ThenBy(f => f.Item1.Name, StringComparer.Ordinal).First())
                        .ToArray();
        });

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (System.Reflection.PropertyInfo, System.Reflection.PropertyInfo[])[]> Selectables = new();

    /// <summary>What is picked from the lists of <paramref name="owner"/>, and inside each of those.</summary>
    private static List<OtherPick> OtherPicksOf(object owner, int deeper)
    {
        var found = new List<OtherPick>();
        foreach (var (selected, lists) in SelectablesOf(owner.GetType()))
        {
            object? picked;
            try { picked = selected.GetValue(owner); }
            catch (System.Reflection.TargetInvocationException) { continue; }
            if (picked == null) continue;
            foreach (var list in lists)
            {
                if (list.GetValue(owner) is not System.Collections.IList all || !all.Contains(picked)) continue;
                var other = new OtherPick { Selected = selected, List = list, Pick = Pick.OfAny(picked, all) };
                if (deeper > 0) other.Inner = OtherPicksOf(picked, deeper - 1);
                found.Add(other);
                break;
            }
        }
        return found;
    }

    /// <summary>Pick again what <see cref="OtherPicksOf"/> found, wherever something else is picked now. What
    /// the named picks have already put right is found right, and left.</summary>
    private void PickOthersAgain(object owner, List<OtherPick> others)
    {
        foreach (var other in others)
        {
            if (other.List.GetValue(owner) is not System.Collections.IList all) continue;
            object? now = other.Pick.InAny(all);
            if (now == null) continue;
            if (!ReferenceEquals(other.Selected.GetValue(owner), now))
            {
                // A list shown as a tree with folders picks through its tree, which opens the folder.
                if (ReferenceEquals(owner, this))
                    foreach (var tree in Trees.Value)
                        if ((tree.GetValue(this) as UnitTreeController)?.FindLeaf(now) is { } leaf)
                        {
                            ((UnitTreeController)tree.GetValue(this)!).Selected = leaf;
                            break;
                        }
                if (!ReferenceEquals(other.Selected.GetValue(owner), now)) other.Selected.SetValue(owner, now);
            }
            if (other.Inner.Count > 0) PickOthersAgain(now, other.Inner);
        }
    }

    private static readonly Lazy<System.Reflection.PropertyInfo[]> Trees = new(() =>
        typeof(MainViewModel).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                             .Where(p => p.PropertyType == typeof(UnitTreeController) && p.GetMethod != null).ToArray());

    private static int[]? PathOf(IList<UiNodeViewModel> rows, UiNodeViewModel row)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (ReferenceEquals(rows[i], row)) return new[] { i };
            if (PathOf(rows[i].Children, row) is { } deeper) return deeper.Prepend(i).ToArray();
        }
        return null;
    }

    private static UiNodeViewModel? AtPath(IList<UiNodeViewModel> rows, int[] path)
    {
        UiNodeViewModel? row = null;
        foreach (int i in path)
        {
            if (i < 0 || i >= rows.Count) return null;
            row = rows[i];
            rows = row.Children;
        }
        return row;
    }

    private Picks PicksNow()
    {
        return new Picks
        {
            // What is picked on every tab, to be picked again once the lists are built (1.10.0): the very record
            // where the step left it in place, else the one of its name, else the one where it was. By name alone,
            // a rename taken back lost its record - the name is the thing the undo changed - and half the tabs were
            // not remembered at all: an undo on Characters landed on the first character, one on Variables on the
            // first variable. (Found by the walk over every control, UndoEveryControlTests.)
            Dialogue = Pick.Of(SelectedDialogue, Dialogues, x => x.Model),
            Line = Pick.Of(SelectedNode, SelectedDialogue?.Nodes, x => x.Model),
            Character = Pick.Of(SelectedCharacter, Characters, x => x.Model),
            Outfit = Pick.Of(SelectedOutfit, SelectedCharacter?.Outfits, x => x.Model),
            // The Places tab shows either a pack place or a vanilla extension, never
            // both - setting one selection clears the other.
            Place = Pick.Of(SelectedPlace, Places, x => x.Model),
            Extension = Pick.Of(SelectedVanillaExtension, VanillaExtensions, x => x.Model),
            MapButton = Pick.Of(SelectedMapButton, MapButtons, x => x.Model),
            GameMapButton = Pick.Of(SelectedGameMapButton, GameMapChanges, x => x.Model),
            Npc = Pick.Of(SelectedNpc, Npcs, x => x.Model),
            Scene = Pick.Of(SelectedScene, Scenes, x => x.Model),
            Wallpaper = Pick.Of(SelectedWallpaper, Wallpapers, x => x.Model),
            Effect = Pick.Of(SelectedEffect, Effects, x => x.Model),
            Music = Pick.Of(SelectedMusic, Music, x => x.Model),
            Sfx = Pick.Of(SelectedSfx, Sfx, x => x.Model),
            Variable = Pick.Of(SelectedVariable, Variables, x => x.Model),
            Rule = Pick.Of(SelectedIntegrationRule, IntegrationRules, x => x.Model),
            ActionSet = Pick.Of(SelectedActionSet, ActionSets, x => x.Model),
            Quest = Pick.Of(SelectedQuest, Quests, x => x.Model),
            QuestTask = Pick.Of(SelectedQuest?.SelectedTask, SelectedQuest?.TaskRows, x => x.Model),
            QuestTaskKey = SelectedQuest?.SelectedTask?.Key,
            // The UI tab: RebindUis clears the selection outright, so an undo emptied
            // the list, the tree and the preview at once and left nothing on screen
            // to say whether the change had been undone or the editor had simply
            // broken.
            Ui = Pick.Of(SelectedUi, Uis, x => x.Model),
            UiNode = SelectedUi?.SelectedNode?.Model,
            UiNodeName = SelectedUi?.SelectedNode?.Model.Name,
            UiNodePath = SelectedUi?.SelectedNode is { } pickedRow ? PathOf(SelectedUi.Nodes, pickedRow) : null,
            Tab = SelectedTabIndex,
            Others = OtherPicksOf(this, deeper: 2),
        };
    }

    /// <summary>Pick again what <paramref name="was"/> picked, wherever something else is picked now.</summary>
    private void PickAgain(Picks was)
    {
        // Only what is not picked already (1.10.0): a list that was not built again still has the record picked
        // that it had, and picking it over again read the whole editor for it again - a dialogue and its line a
        // fifth of a second on a large pack, on every undo of anything.
        if (was.Dialogue.In(Dialogues, x => x.Model) is { } d)
        {
            if (!ReferenceEquals(SelectedDialogue, d)) SelectedDialogue = d;
            if (was.Line.Was)
            {
                var l = was.Line.In(d.Nodes, x => x.Model);
                if (!ReferenceEquals(SelectedNode, l)) SelectedNode = l;
            }
        }

        if (was.Character.In(Characters, x => x.Model) is { } c)
        {
            if (!ReferenceEquals(SelectedCharacter, c)) SelectedCharacter = c;
            if (was.Outfit.In(c.Outfits, x => x.Model) is { } o && !ReferenceEquals(SelectedOutfit, o)) SelectedOutfit = o;
        }

        void Again<TVm>(Pick slot, IList<TVm> all, Func<TVm, object> model, Func<TVm?> picked, Action<TVm> pick, UnitTreeController? tree = null)
            where TVm : class
        {
            if (slot.In(all, model) is not { } now || ReferenceEquals(picked(), now)) return;
            if (tree?.FindLeaf(now) is { } leaf) tree.Selected = leaf;
            if (!ReferenceEquals(picked(), now)) pick(now);
        }

        Again(was.Place, Places, x => x.Model, () => SelectedPlace, x => SelectedPlace = x, PlaceTree);
        Again(was.MapButton, MapButtons, x => x.Model, () => SelectedMapButton, x => SelectedMapButton = x);
        Again(was.GameMapButton, GameMapChanges, x => x.Model, () => SelectedGameMapButton, x => SelectedGameMapButton = x);
        Again(was.Npc, Npcs, x => x.Model, () => SelectedNpc, x => SelectedNpc = x, NpcTree);
        Again(was.Scene, Scenes, x => x.Model, () => SelectedScene, x => SelectedScene = x, SceneTree);
        Again(was.Wallpaper, Wallpapers, x => x.Model, () => SelectedWallpaper, x => SelectedWallpaper = x, WallpaperTree);
        Again(was.Effect, Effects, x => x.Model, () => SelectedEffect, x => SelectedEffect = x, EffectTree);
        Again(was.Music, Music, x => x.Model, () => SelectedMusic, x => SelectedMusic = x, MusicTree);
        Again(was.Sfx, Sfx, x => x.Model, () => SelectedSfx, x => SelectedSfx = x, SfxTree);
        Again(was.Variable, Variables, x => x.Model, () => SelectedVariable, x => SelectedVariable = x);
        if (was.Rule.In(IntegrationRules, x => x.Model) is { } r && !ReferenceEquals(SelectedIntegrationRule, r))
            SelectedIntegrationRule = r;
        Again(was.ActionSet, ActionSets, x => x.Model, () => SelectedActionSet, x => SelectedActionSet = x, ActionSetTree);

        if (was.Quest.In(Quests, x => x.Model) is { } q)
        {
            if (q.ShowsVanillaPanel)
            {
                if (!ReferenceEquals(SelectedVanillaQuest, q)) SelectedVanillaQuest = q;
                var row = q.ExtensionRows.OfType<QuestTaskViewModel>().FirstOrDefault(t => t.Key == was.QuestTaskKey);
                if (row != null && !ReferenceEquals(q.SelectedExtensionRow, row)) q.SelectedExtensionRow = row;
            }
            else
            {
                if (!ReferenceEquals(SelectedQuest, q))
                {
                    var leaf = QuestTree.FindLeaf(q);
                    if (leaf != null) QuestTree.Selected = leaf;
                    else SelectedQuest = q;
                }
                if (was.QuestTask.Was && was.QuestTask.In(q.TaskRows, x => x.Model) is { } task && !ReferenceEquals(q.SelectedTask, task))
                    q.SelectedTask = task;
            }
        }

        // Last, so it wins: the two are mutually exclusive and at most one of
        // them was set when the snapshot was taken.
        if (was.Extension.In(VanillaExtensions, x => x.Model) is { } e && !ReferenceEquals(SelectedVanillaExtension, e))
            SelectedVanillaExtension = e;

        if (was.Ui.In(Uis, x => x.Model) is { } u)
        {
            if (!ReferenceEquals(SelectedUi, u)) SelectedUi = u;

            // And the object inside it, so an undo of a nudge leaves the
            // handles on the thing that was nudged.
            if (was.UiNodeName != null)
            {
                var row = (was.UiNode != null ? FindNode(u.Nodes, was.UiNode) : null)
                          ?? (was.UiNodePath != null ? AtPath(u.Nodes, was.UiNodePath) : null)
                          ?? FindNode(u.Nodes, was.UiNodeName);
                // An object that is not there (yet: a redo is about to add it) leaves what is picked alone.
                // Picking nothing took the object's whole panel down, to be built again a moment later when the
                // object was there - most of a second on a large screen, for one press.
                if (row != null && !ReferenceEquals(u.SelectedNode, row)) u.SelectedNode = row;

                // The tree keeps its own highlight, and setting the view
                // model's selection does not move it. Without this the
                // property panel comes back filled in while the tree shows
                // nothing selected - which reads as the undo having lost
                // the object.
                if (row != null)
                {
                    for (var up = row.Parent; up != null; up = up.Parent) up.IsExpanded = true;
                    row.IsSelected = true;
                }
            }
        }

        // And everything picked from a list that is not named above.
        PickOthersAgain(this, was.Others);
    }

    /// <summary>
    /// What was picked in one of the tabs' lists, to be found again once the list has been built again: the
    /// record itself (an undo leaves what it did not change in place), else the record of its name, else the
    /// one where it was in the list.
    /// </summary>
    private sealed class Pick
    {
        private object? _model;
        private string? _name;
        private int _index = -1;

        public bool Was => _model != null;

        public static Pick Of<TVm>(TVm? picked, IEnumerable<TVm>? all, Func<TVm, object> model) where TVm : class
        {
            var pick = new Pick();
            if (picked == null) return pick;
            pick._model = model(picked);
            pick._name = NameOf(pick._model);
            if (all != null)
            {
                int i = 0;
                foreach (var v in all)
                {
                    if (ReferenceEquals(v, picked)) { pick._index = i; break; }
                    i++;
                }
            }
            return pick;
        }

        private static string? NameOf(object model)
        {
            foreach (string property in new[] { "Key", "Name", "Source", "Id" })
                if (model.GetType().GetProperty(property)?.GetValue(model) is { } value) return property + "=" + value;
            return null;
        }

        private static object ModelOf(object view) => view.GetType().GetProperty("Model")?.GetValue(view) ?? view;

        /// <summary>The same for a view of any kind, its record found by looking (see OtherPicksOf).</summary>
        public static Pick OfAny(object picked, System.Collections.IList all)
        {
            var pick = new Pick { _model = ModelOf(picked) };
            pick._name = NameOf(pick._model);
            pick._index = all.IndexOf(picked);
            return pick;
        }

        public object? InAny(System.Collections.IList all)
        {
            if (_model == null) return null;
            foreach (object? v in all)
                if (v != null && ReferenceEquals(ModelOf(v), _model)) return v;
            if (_name != null)
                foreach (object? v in all)
                    if (v != null && NameOf(ModelOf(v)) == _name) return v;
            return all.Count == 0 || _index < 0 ? null : all[Math.Min(_index, all.Count - 1)];
        }

        public TVm? In<TVm>(IList<TVm> all, Func<TVm, object> model) where TVm : class
        {
            if (_model == null) return null;
            foreach (var v in all)
                if (ReferenceEquals(model(v), _model)) return v;
            if (_name != null)
                foreach (var v in all)
                    if (NameOf(model(v)) == _name) return v;
            return all.Count == 0 || _index < 0 ? null : all[Math.Min(_index, all.Count - 1)];
        }
    }

    /// <summary>The row showing this very object, anywhere in a UI's tree.</summary>
    private static UiNodeViewModel? FindNode(
        System.Collections.Generic.IEnumerable<UiNodeViewModel> rows, Model.UiNodeDef node)
    {
        foreach (var row in rows)
        {
            if (ReferenceEquals(row.Model, node)) return row;
            var deeper = FindNode(row.Children, node);
            if (deeper != null) return deeper;
        }
        return null;
    }

    /// <summary>The first row with this name, anywhere in a UI's tree. Names
    /// repeat across branches, so this can land on a sibling of the one that
    /// was selected - which is still the right neighbourhood, and far better
    /// than nothing selected at all.</summary>
    private static UiNodeViewModel? FindNode(
        System.Collections.Generic.IEnumerable<UiNodeViewModel> rows, string name)
    {
        foreach (var row in rows)
        {
            if (row.Model.Name == name) return row;
            var deeper = FindNode(row.Children, name);
            if (deeper != null) return deeper;
        }
        return null;
    }

    public ObservableCollection<CharacterViewModel> Characters { get; } = new();
    public ObservableCollection<PlaceViewModel> Places { get; } = new();
    public ObservableCollection<VanillaPlaceExtensionViewModel> VanillaExtensions { get; } = new();

    /// <summary>The pack's UI — screens of its own and changes to the game's,
    /// in ONE list, because they are the same thing to author and most real ones
    /// are a bit of both. One built on a vanilla screen holds the whole screen
    /// so it can be edited and stores only the difference; one of the pack's own
    /// stores all of itself.</summary>
    public ObservableCollection<UiViewModel> Uis { get; } = new();
    public ObservableCollection<MapButtonViewModel> MapButtons { get; } = new();
    public ObservableCollection<DialogueViewModel> Dialogues { get; } = new();
    public ObservableCollection<ActorViewModel> Actors { get; } = new();
    public ObservableCollection<PackVariableViewModel> Variables { get; } = new();
    public ObservableCollection<SceneViewModel> Scenes { get; } = new();
    public ObservableCollection<NpcViewModel> Npcs { get; } = new();
    public ObservableCollection<WallpaperViewModel> Wallpapers { get; } = new();
    /// <summary>The pack's effects, for the FX tab (1.10.0).</summary>
    public ObservableCollection<EffectViewModel> Effects { get; } = new();
    public ObservableCollection<MusicViewModel> Music { get; } = new();
    public ObservableCollection<SfxViewModel> Sfx { get; } = new();

    /// <summary>The pack's own quests, for the Quests tab.</summary>
    public ObservableCollection<QuestViewModel> Quests { get; } = new();
    public ObservableCollection<UpdateRuleViewModel> IntegrationRules { get; } = new();

    /// <summary>The pack's sets of actions, under the rules on the Integration tab (2.0.0).</summary>
    public ObservableCollection<ActionSetViewModel> ActionSets { get; } = new();

    /// <summary>
    /// The trigger-mode options shown in the Integration tab's per-rule combo box.
    /// Order is the order the user sees in the dropdown.
    /// </summary>
    public IReadOnlyList<UpdateRuleTriggerMode> UpdateRuleTriggerModes { get; } = new[]
    {
        UpdateRuleTriggerMode.OnRisingEdge,
        UpdateRuleTriggerMode.OnFallingEdge,
        UpdateRuleTriggerMode.WhilePassing,
        UpdateRuleTriggerMode.OnSceneLoad,
        UpdateRuleTriggerMode.OnDayChange,
    };

    /// <summary>
    /// World Map district picker options for the Map Buttons tab.
    /// Static (the district list never changes during a session).
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> WorldMapDistrictOptions { get; } = new();

    // ── Option lists for combo-box pickers ───────────────────────────

    /// <summary>
    /// All roomtalks (vanilla + pack-place-derived) available as dialogue
    /// parents. Tokens are <c>vanilla:&lt;name&gt;</c> or <c>place:&lt;key&gt;</c>.
    /// Rebuilt by <see cref="RebuildDialogueRoomTalkOptions"/>.
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> RoomTalkOptions { get; } = new();

    /// <summary>All actor keys for node-actor pickers.</summary>
    public ObservableCollection<string> ActorOptions { get; } = new();

    /// <summary>
    /// <see cref="ActorOptions"/> under "This pack" and "The game's own", the
    /// headings the music pickers use.
    /// <para/>
    /// The pack's heading holds the characters this pack made, whatever bust
    /// they draw from. The game's holds its own cast, the player - who belongs
    /// to the game in every pack - and the speakers of whichever of the game's
    /// conversations is open, which are not characters of the pack at all.
    /// </summary>
    public System.ComponentModel.ICollectionView ActorOptionsGrouped
        => _actorOptionsGrouped ??= GroupUnder(
            ActorOptions,
            o => Characters.FirstOrDefault(c => string.Equals(c.Key, o as string, System.StringComparison.OrdinalIgnoreCase))
                     is { } c && IsPackSpeaker(c)
                 ? View.Converters.MusicOriginConverter.PackHeading
                 : View.Converters.MusicOriginConverter.GameHeading);
    private System.ComponentModel.ICollectionView? _actorOptionsGrouped;

    private static bool IsPackSpeaker(CharacterViewModel c) => !c.Model.IsVanillaCharacter && !c.IsPlayer;

    /// <summary>
    /// Available busts for actor → bust pickers. Combines every vanilla bust
    /// under <c>2_Bust_Manager</c> (from <see cref="VanillaBusts"/>) with every
    /// pack-authored outfit's <see cref="OutfitDef.GameObjectName"/>. Tokens
    /// are bare GO names — the runtime does a single
    /// <see cref="UnityEngine.GameObject.Find"/> regardless of origin. Display
    /// labels carry an "(Vanilla — &lt;Character&gt;)" / "(Pack)" prefix so
    /// the dropdown stays scannable across 300+ entries.
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> BustNameOptions { get; } = new();

    /// <summary>Variable names for action/condition pickers (pack source).</summary>
    public ObservableCollection<string> VariableNameOptions { get; } = new();

    /// <summary>Vanilla GC2 Global-Name variables (the 1.8E catalog) — the
    /// 'Vanilla' source on a Variable condition/action. Static, never changes
    /// for a session, so a plain list is fine for the picker's ItemsSource.</summary>
    public System.Collections.Generic.IReadOnlyList<string> VanillaGameVariableOptions
        => Model.VanillaGameVariables.AllNames;

    /// <summary>
    /// The same names under the list each belongs to.
    /// <para/>
    /// 1,926 of them flat is a scroll bar with no landmarks; under their 64
    /// owning lists - Gallery, Events, Inventory, Cooldown - it is somewhere to
    /// look. A name that appears in more than one list is filed under the first,
    /// which is the same rule the catalog itself documents.
    /// </summary>
    public System.ComponentModel.ICollectionView VanillaGameVariableOptionsGrouped
        => _vanillaVariablesGrouped ??= GroupUnder(
            Model.VanillaGameVariables.AllNames,
            v => Model.VanillaGameVariables.ListOf(v as string) is { Length: > 0 } list
                 ? list : Loc.T("common.group.misc"),
            sortHeadings: false);   // the catalog's own order
    private System.ComponentModel.ICollectionView? _vanillaVariablesGrouped;

    /// <summary>
    /// The pack's own variables, under the folders their author filed them in.
    /// <para/>
    /// Mirrors the Variables tab: somebody who put their flags in folders has
    /// already said how they think about them, and a picker that ignores that
    /// makes them think about it twice. Anything not in a folder sits under a
    /// heading of its own rather than vanishing.
    /// </summary>
    public System.ComponentModel.ICollectionView VariableNameOptionsGrouped
        => _variableNamesGrouped ??= GroupUnder(
            VariableNameOptions, v => FolderOf(v as string));
    private System.ComponentModel.ICollectionView? _variableNamesGrouped;

    /// <summary>Which of the author's folders holds a variable, or the
    /// heading for those in none.</summary>
    private string FolderOf(string? name)
    {
        if (string.IsNullOrEmpty(name)) return OptionGroups.NotInFolder;

        string? Search(System.Collections.Generic.IEnumerable<Model.VariableFolderDef> folders,
                       string trail)
        {
            foreach (var folder in folders)
            {
                string here = string.IsNullOrEmpty(trail) ? folder.Name : trail + " / " + folder.Name;
                if (folder.Variables.Contains(name!, System.StringComparer.OrdinalIgnoreCase))
                    return here;

                string? deeper = Search(folder.Folders, here);
                if (deeper != null) return deeper;
            }
            return null;
        }

        return Search(Pack.VariableFolders ?? new System.Collections.Generic.List<Model.VariableFolderDef>(), "")
               ?? OptionGroups.NotInFolder;
    }

    /// <summary>
    /// Levels, split into the pack's own and the game's.
    /// <para/>
    /// The labels already begin with the pack's name / "Vanilla — ", so the heading
    /// is saying out loud what every row was repeating.
    /// </summary>
    public System.ComponentModel.ICollectionView LevelOptionsGrouped
        => _levelOptionsGrouped ??= GroupUnder(
            LevelOptions,
            o => o is NavigatorTargetOption nav
                 && nav.Token.StartsWith("place:", System.StringComparison.Ordinal)
                 ? Loc.T("common.group.thisPack") : Loc.T("common.group.gamesOwn"));
    private System.ComponentModel.ICollectionView? _levelOptionsGrouped;

    /// <summary>
    /// Levels available to a <see cref="NodeConditionTypes.LevelActive"/>
    /// condition. Every vanilla place (<c>vanilla:&lt;goName&gt;</c>) plus
    /// every pack place (<c>place:&lt;key&gt;</c>). Rebuilt whenever the
    /// pack's place list changes, same as <see cref="RoomTalkOptions"/>.
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> LevelOptions { get; } = new();

    /// <summary>
    /// Bust GO names referenced by the pack's declared actors —
    /// specifically each actor's <see cref="ActorViewModel.DefaultBustKey"/>.
    /// Backs every <c>BustRef</c> param, so a bust picker shows the ones
    /// most likely to be relevant (the ones this pack's characters actually
    /// use). The underlying combo stays <c>IsEditable</c> so authors can still
    /// type any bust GO name that isn't in the catalog.
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> ActorBustOptions { get; } = new();

    /// <summary>
    /// Expression keys offered wherever one is picked — the node's own
    /// Expression field, and any <c>ExpressionRef</c> param. Combines the four
    /// vanilla expressions
    /// (<c>Happy/Angry/Sad/Flirty</c>) with any custom expression
    /// keys declared on this pack's actors. Editable — authors can
    /// type an expression name that maps to a custom bust child.
    /// </summary>
    public ObservableCollection<string> ExpressionKeyOptions { get; } = new();

    /// <summary>
    /// Scene keys available to the <c>ActivateScene</c> action's
    /// dropdown — one entry per <see cref="SceneViewModel"/> on this
    /// pack. The combo stays <c>IsEditable</c> so an author can still
    /// reference a scene that hasn't been added to the list yet (for
    /// example while reorganising the Scenes tab).
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> SceneOptions { get; } = new();

    /// <summary>
    /// Music names available to <see cref="NodeActionTypes.Music"/>'s
    /// <c>music</c> param: the pack's own tracks from the Music tab, then the
    /// game's from <see cref="VanillaMusic"/>. <c>IsEditable</c> stays on — the
    /// catalogue is a snapshot of one build and a newer track has to remain
    /// reachable by typing it.
    /// </summary>
    public ObservableCollection<string> MusicKeyOptions { get; } = new();

    /// <summary>
    /// Pack SFX keys for <see cref="NodeActionTypes.PlaySFX"/>'s <c>clip</c>
    /// param. Rebuilt from the SFX tab; editable, same rationale as
    /// <see cref="MusicKeyOptions"/>.
    /// </summary>
    public ObservableCollection<string> SfxKeyOptions { get; } = new();

    /// <summary>
    /// The Direct Path category's list, and the raw "GO path" field's: paths
    /// into the game's own scene worth knowing, grouped, each with a short note
    /// beside it (the author, 1.6.3; see <see cref="GamePathExamples"/>).
    /// <para/>
    /// It used to list the pack's own GameObject and bust NAMES - things a
    /// Direct Path is the wrong way to reach, since GameObjects, NPCs and Bust
    /// find them properly, and bare names rather than the slash paths a Direct
    /// Path is written as. The box stays editable, so any path can be typed.
    /// </summary>
    public System.ComponentModel.ICollectionView DirectPathExamples
        => _directPathExamples ??= GroupUnder(
            GamePathExamples.All.Select(e => new GamePathOption(e)).ToList(),
            o => o is GamePathOption g ? g.Group : "",
            sortHeadings: false);   // grouped in the order they were written in
    private System.ComponentModel.ICollectionView? _directPathExamples;

    /// <summary>
    /// Bust GameObject names — the "Bust" category of the unified Set-Active
    /// action, and of the condition that reads it back.
    /// </summary>
    public ObservableCollection<string> BustNameOnlyOptions { get; } = new();

    // ── The same lists under headings (1.7.0) ────────────────────────────
    //
    // Every list below that mixes the pack's own with the game's says which is
    // which, and every list that is all the pack's is under the author's
    // folders. Held, so the views stay live over their lists; the folder ones
    // are regrouped in RegroupOptions when something moves folder.

    /// <summary><see cref="BustNameOnlyOptions"/> under whose bust each is.</summary>
    public System.ComponentModel.ICollectionView BustNameOnlyOptionsGrouped
        => _bustNamesGrouped ??= OptionGroups.Under(BustNameOnlyOptions, OptionGroups.OfBust);
    private System.ComponentModel.ICollectionView? _bustNamesGrouped;

    /// <summary>The busts a BustRef field offers, under whose each is.</summary>
    public System.ComponentModel.ICollectionView ActorBustOptionsGrouped
        => _actorBustsGrouped ??= OptionGroups.Under(ActorBustOptions, OptionGroups.OfBust);
    private System.ComponentModel.ICollectionView? _actorBustsGrouped;

    /// <summary>The faces every bust has, and the ones the pack adds.</summary>
    public System.ComponentModel.ICollectionView ExpressionKeyOptionsGrouped
        => _expressionsGrouped ??= OptionGroups.Under(ExpressionKeyOptions, OptionGroups.OfExpression);
    private System.ComponentModel.ICollectionView? _expressionsGrouped;

    /// <summary>The selected line's faces, the same way.</summary>
    public System.ComponentModel.ICollectionView SelectedNodeExpressionOptionsGrouped
        => _nodeExpressionsGrouped ??= OptionGroups.Under(SelectedNodeExpressionOptions, OptionGroups.OfExpression);
    private System.ComponentModel.ICollectionView? _nodeExpressionsGrouped;

    /// <summary>The selected line's outfits: the game's own of one of its
    /// characters, and those the pack added.</summary>
    public System.ComponentModel.ICollectionView SelectedNodeOutfitOptionsGrouped
        => _nodeOutfitsGrouped ??= OptionGroups.Under(SelectedNodeOutfitOptions, OptionGroups.OfBust);
    private System.ComponentModel.ICollectionView? _nodeOutfitsGrouped;

    /// <summary>Where a navigator or map button goes: the pack's places and
    /// the game's.</summary>
    public System.ComponentModel.ICollectionView AllTargetOptionsGrouped
        => _targetsGrouped ??= OptionGroups.Under(AllTargetOptions, OptionGroups.OfLevel);
    private System.ComponentModel.ICollectionView? _targetsGrouped;

    /// <summary>A screen's objects, under the screen they are in.</summary>
    public System.ComponentModel.ICollectionView UiIdOptionsGrouped
        => _uiIdsGrouped ??= OptionGroups.Under(UiIdOptions,
            o => o is NavigatorTargetOption n ? ScreenOf(n.Token) : "");
    private System.ComponentModel.ICollectionView? _uiIdsGrouped;

    /// <summary>The screen a UI target's token addresses, by its name.</summary>
    private string ScreenOf(string token)
    {
        int slash = token.IndexOf('/');
        string id = slash < 0 ? token : token.Substring(0, slash);
        var ui = Uis.FirstOrDefault(u => string.Equals(u.Model.Id, id, System.StringComparison.Ordinal));
        return ui == null || string.IsNullOrWhiteSpace(ui.Name) ? id : ui.Name;
    }

    /// <summary>The pack's scenes under the Scenes tab's folders.</summary>
    public System.ComponentModel.ICollectionView SceneKeyOptionsGrouped => SceneKeysLive.View;
    private OptionGroups.Live SceneKeysLive
        => _sceneKeysLive ??= new OptionGroups.Live(SceneKeyOptions, o => OptionGroups.FolderOf(Pack.SceneFolders, o as string));
    private OptionGroups.Live? _sceneKeysLive;

    /// <summary>
    /// What the Scene category of an action or a condition offers (1.9.0): the
    /// pack's scenes under its folders, then every one of the game's own under
    /// "The game's own: Sexy", "...: Photos" - the root each sits under - by
    /// where it sits (<c>4_CG_Manager-Sexy/Samanthabeach</c>), which is what the
    /// runtime finds it by. A game scene this pack changes is offered once, by
    /// the pack's name for it: that entry shows the change.
    /// </summary>
    public ObservableCollection<string> SceneTargetOptions { get; } = new();

    public System.ComponentModel.ICollectionView SceneTargetOptionsGrouped => SceneTargetsLive.View;
    private OptionGroups.Live SceneTargetsLive
        => _sceneTargetsLive ??= new OptionGroups.Live(SceneTargetOptions, o => SceneTargetHeading(o as string), gamesLast: true);
    private OptionGroups.Live? _sceneTargetsLive;

    private string SceneTargetHeading(string? token)
        => VanillaScenes.Find(token) is { } game
            // Made from "The game's own" itself, so its headings sort after the
            // pack's in every language (OptionGroups' gamesLast).
            ? OptionGroups.GamesOwn + ": " + game.Group
            : OptionGroups.FolderOf(Pack.SceneFolders, token);

    /// <summary>
    /// What a Scene target that names one of the game's own scenes previews:
    /// this pack's change to it when it has one (so the preview shows the
    /// change), else the game's scene as it is. Null for a name that is
    /// neither one of the pack's scenes nor one of the game's - no preview,
    /// which is also the sign that the name is off. One made per scene, kept.
    /// </summary>
    private SceneViewModel? GameSceneTarget(string? path)
    {
        if (VanillaScenes.Find(path) is not { } game) return null;
        var changed = Scenes.FirstOrDefault(s => s.IsGameScene && string.Equals(s.Model.Source, game.Path, StringComparison.Ordinal));
        if (changed != null) return changed;
        if (!_gameSceneTargets.TryGetValue(game.Path, out var shown))
            _gameSceneTargets[game.Path] = shown = new SceneViewModel(new SceneDef { Key = game.Name, DisplayName = game.Name, Source = game.Path });
        return shown;
    }

    private readonly System.Collections.Generic.Dictionary<string, SceneViewModel> _gameSceneTargets = new(StringComparer.Ordinal);

    /// <summary>The same, for a SceneRef field, whose items are labelled.</summary>
    public System.ComponentModel.ICollectionView SceneOptionsGrouped => ScenesLive.View;
    private OptionGroups.Live ScenesLive
        => _scenesLive ??= new OptionGroups.Live(SceneOptions,
            o => OptionGroups.FolderOf(Pack.SceneFolders, (o as NavigatorTargetOption)?.Token));
    private OptionGroups.Live? _scenesLive;

    /// <summary>The pack's sounds under the SFX tab's folders.</summary>
    public System.ComponentModel.ICollectionView SfxKeyOptionsGrouped => SfxKeysLive.View;
    private OptionGroups.Live SfxKeysLive
        => _sfxKeysLive ??= new OptionGroups.Live(SfxKeyOptions, o => OptionGroups.FolderOf(Pack.SfxFolders, o as string));
    private OptionGroups.Live? _sfxKeysLive;

    /// <summary>The list variables under the Variables tab's folders, as the
    /// other variable pickers are.</summary>
    public System.ComponentModel.ICollectionView ListVariableNameOptionsGrouped => ListVariablesLive.View;
    private OptionGroups.Live ListVariablesLive
        => _listVariablesLive ??= new OptionGroups.Live(ListVariableNameOptions, o => FolderOf(o as string));
    private OptionGroups.Live? _listVariablesLive;

    /// <summary>A button's sound: the pack's own, or the game's. A name in
    /// both is the pack's, which is the one a button plays.</summary>
    public System.ComponentModel.ICollectionView ButtonSoundOptionsGrouped => ButtonSoundsLive.View;
    private OptionGroups.Live ButtonSoundsLive
        => _buttonSoundsLive ??= new OptionGroups.Live(ButtonSoundOptions,
            o => SfxKeyOptions.Contains(o as string ?? "", System.StringComparer.OrdinalIgnoreCase)
                 ? OptionGroups.ThisPack : OptionGroups.GamesOwn);
    private OptionGroups.Live? _buttonSoundsLive;

    /// <summary>The NPCs a placement can be, under the NPCs tab's folders.</summary>
    public System.ComponentModel.ICollectionView NpcKeyOptionsGrouped => NpcKeysLive.View;
    private OptionGroups.Live NpcKeysLive
        => _npcKeysLive ??= new OptionGroups.Live(NpcKeyOptions,
            o => OptionGroups.FolderOf(Pack.NpcFolders, (o as NavigatorTargetOption)?.Token));
    private OptionGroups.Live? _npcKeysLive;

    /// <summary>The game's conversations still free to extend, under the
    /// folder each sits in - a room, an event, an ending - in the game's
    /// own order.</summary>
    public System.ComponentModel.ICollectionView AvailableVanillaDialoguesGrouped
        => OptionGroups.Under(AvailableVanillaDialogues.ToList(),
            o => (o as VanillaDialogueCatalog.Entry)?.Folder ?? "", sortHeadings: false);

    /// <summary>The game's screens still free to change, under the object of
    /// the game's each sits in.</summary>
    public System.ComponentModel.ICollectionView AvailableUiScreensGrouped
        => OptionGroups.Under(AvailableUiScreens.ToList(), o =>
           {
               string id = (o as VanillaUiCatalog.Base)?.Id ?? "";
               int cut = id.IndexOf('/');
               return cut < 0 ? id : id.Substring(0, cut);
           });

    /// <summary>The action types under what they do.</summary>
    public System.ComponentModel.ICollectionView ActionTypesGrouped
        => _actionTypesGrouped ??= OptionGroups.ActionTypes(ActionTypes);
    private System.ComponentModel.ICollectionView? _actionTypesGrouped;

    /// <summary>File again whatever has moved folder since its list was last
    /// grouped. Only the views already made: one nobody has opened is filed
    /// fresh when it is.</summary>
    private void RegroupOptions()
    {
        _sceneKeysLive?.Regroup();
        _scenesLive?.Regroup();
        _sfxKeysLive?.Regroup();
        _listVariablesLive?.Regroup();
        _buttonSoundsLive?.Regroup();
        _npcKeysLive?.Regroup();
    }

    /// <summary>
    /// Pack scene keys as plain strings — the "Scene" category of the unified
    /// Set-Active action (the string-typed sibling of <see cref="SceneOptions"/>,
    /// which is used by the older typed SceneRef editor).
    /// </summary>
    public ObservableCollection<string> SceneKeyOptions { get; } = new();

    /// <summary>
    /// The pack's own screens AND everything inside them, for the "UI" category
    /// of the unified Set-Active action.
    /// <para/>
    /// A screen's token is its id, which is what the runtime looks up - the
    /// built object is called "Pack_&lt;id&gt;" and an author should not have to
    /// know that. An object inside one is "id/path/to/it", so a button can
    /// switch a single panel of a screen rather than the whole screen: showing
    /// one tab and hiding another is the same action twice, not a special kind
    /// of its own.
    /// <para/>
    /// Screens the game already has are left out: they exist whether a pack
    /// says so or not, and switching one off from an action is not something
    /// this category can do.
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> UiIdOptions { get; } = new();

    /// <summary>
    /// Overlay GameObject names for the "Level Overlay" category of the unified
    /// Set-Active action, filtered to the <em>currently selected node's inferred
    /// level</em> (see <see cref="DialogueViewModel.InferLevelTokenForNode"/>).
    /// Falls back to every overlay in the pack when the level can't be inferred
    /// or has no overlays, so the author is never left with an empty list.
    /// Rebuilt whenever the selected node changes.
    /// </summary>
    public ObservableCollection<string> SelectedNodeOverlayOptions { get; } = new();

    /// <summary>
    /// Autocomplete suggestions for the "Signal" box on the signal-emitting
    /// actions (<c>EmitSignal</c> / <c>EmitSignalDelayed</c> and the optional
    /// "done" signal on <c>TransitionLevels</c>). Backed by the static
    /// <see cref="Model.VanillaSignals"/> catalogue (vanilla game signals only —
    /// mod-listened signals aren't baked in); the box stays editable so authors
    /// can type any custom or mod-specific signal.
    /// </summary>
    public IReadOnlyList<string> SignalOptions { get; } = Model.VanillaSignals.All;

    /// <summary>
    /// Subset of <see cref="VariableNameOptions"/> filtered to
    /// <see cref="PackVariableType.List"/> entries. Drives the dropdowns
    /// on the list-only actions (<c>AddToList</c> / <c>RemoveFromList</c>
    /// / <c>ClearList</c>) so authors aren't offered scalar variable names
    /// where a List is required.
    /// </summary>
    public ObservableCollection<string> ListVariableNameOptions { get; } = new();

    /// <summary>
    /// Vanilla-frame picker entries. Tokens are the bare filenames
    /// (e.g. <c>PhotoFrame.png</c>) — they round-trip into
    /// <see cref="SceneDef.VanillaFrame"/> as authored. The runtime
    /// resolves them against the plugin's bundled
    /// <c>VanillaFrames\</c> folder by the same filename.
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> VanillaFrameOptions { get; } = new();

    /// <summary>The Scenes tab's Sound box, for the scene shown (SceneShowOptions): the scenes' own sounds, more
    /// of the game's, the pack's, under those headings in that order.</summary>
    public ObservableCollection<SceneShowOption> SceneSoundOptions { get; } = new();

    /// <summary>The Scenes tab's Effect box, for the scene shown: the scenes' own flashes, more of the game's
    /// effects, the pack's.</summary>
    public ObservableCollection<SceneShowOption> SceneEffectOptions { get; } = new();

    public System.ComponentModel.ICollectionView SceneSoundOptionsGrouped
        => _sceneSoundsView ??= OptionGroups.Under(SceneSoundOptions, o => (o as SceneShowOption)?.Group ?? "", sortHeadings: false);
    private System.ComponentModel.ICollectionView? _sceneSoundsView;

    public System.ComponentModel.ICollectionView SceneEffectOptionsGrouped
        => _sceneEffectsView ??= OptionGroups.Under(SceneEffectOptions, o => (o as SceneShowOption)?.Group ?? "", sortHeadings: false);
    private System.ComponentModel.ICollectionView? _sceneEffectsView;

    /// <summary>Both boxes' lists made again for the scene shown, in place, and the scene's choices asked again
    /// (a choice whose row was made again had let go).</summary>
    public void RebuildSceneShowOptions()
    {
        var scene = _selectedScene;
        SyncOptions(SceneSoundOptions, SceneShowOptions.Sounds(scene, Sfx.Where(s => !s.ChangesGame).Select(s => s.Key).Where(k => !string.IsNullOrEmpty(k))
                                                                        .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)));
        SyncOptions(SceneEffectOptions, SceneShowOptions.Effects(scene, Pack.Effects));
        scene?.RaiseShow();
    }

    private SceneViewModel? _sceneShowWatched;

    /// <summary>The game's own sound named in the first choice follows the game scene picked.</summary>
    private void WatchSceneShow(SceneViewModel? scene)
    {
        if (_sceneShowWatched != null) _sceneShowWatched.PropertyChanged -= SceneShowChanged;
        _sceneShowWatched = scene;
        if (scene != null) scene.PropertyChanged += SceneShowChanged;
    }

    private void SceneShowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SceneViewModel.GameSoundLabel)) RebuildSceneShowOptions();
    }

    private RelayCommand? _playSceneSound;
    private int _kissTurn;

    /// <summary>
    /// The play button beside the Scenes tab's Sound box (Arco's visual round 2: "Could we add a preview button right
    /// next to the Sound field just so we can hear it?"): what the scene shown plays as it appears, as loud as the
    /// game plays it. One of the pack's sounds as its own Play plays it; one of the game's from the editor's copy
    /// (<see cref="VanillaSounds"/>); a kiss, kiss1 and kiss2 in turn, where the game picks one. Nothing for Silent.
    /// </summary>
    public RelayCommand PlaySceneSoundCommand => _playSceneSound ??= new RelayCommand(
        _ => PlaySceneSound(), _ => SceneSoundOf(SelectedScene) != null);

    /// <summary>What <paramref name="scene"/> plays as it appears: one of the pack's sounds, or one of the game's by
    /// name at the volume the game gives it, and whether it is a kiss the game picks at random; null for none, or for
    /// one there is nothing to play from.</summary>
    internal (SfxViewModel? Pack, string? Game, float Volume, bool Kiss)? SceneSoundOf(SceneViewModel? scene)
    {
        if (scene == null) return null;
        string token = scene.SoundToken;
        string? game;
        float volume = 1f;
        bool kiss = false;
        if (token.StartsWith(SceneShowOptions.ClipToken, StringComparison.Ordinal))
        {
            game = token.Substring(SceneShowOptions.ClipToken.Length);
            // The pack's own first, as the game finds a sound by name.
            var own = Sfx.FirstOrDefault(s => string.Equals(s.Key, game, StringComparison.OrdinalIgnoreCase));
            if (own != null) return CanPlaySfx(own) ? (own, null, 0f, false) : null;
        }
        else
        {
            string mode = token.StartsWith(SceneShowOptions.ModeToken, StringComparison.Ordinal)
                ? token.Substring(SceneShowOptions.ModeToken.Length) : token;
            string? signal = Shared.SceneShow.SignalOf(mode, SceneShowOptions.OwnSignal(scene) ?? "");
            if (signal == Shared.SceneShow.Kiss)
            {
                var clips = Shared.SceneShow.KissClips;
                (game, volume, kiss) = (clips[_kissTurn % clips.Length], Shared.SceneShow.KissVolume, true);
            }
            else if (signal == Shared.SceneShow.Flash) (game, volume) = (Shared.SceneShow.CameraClip, Shared.SceneShow.CameraVolume);
            else return null;
        }
        return VanillaSounds.PreviewOf(game) != null ? (null, game, volume, kiss) : null;
    }

    private void PlaySceneSound()
    {
        if (SceneSoundOf(SelectedScene) is not { } sound) return;
        if (sound.Pack != null) { PlaySfx(sound.Pack); return; }
        if (sound.Kiss) _kissTurn++;
        _startingTrack = null;
        _sfxPreview.Play(VanillaSounds.PreviewOf(sound.Game)!, GameLoudness.Sfx(sound.Volume));
    }

    /// <summary>The recognised action-type identifiers, sorted alphabetically
    /// for the picker (the underlying <see cref="NodeActionTypes.All"/> keeps
    /// its category grouping for the runtime).
    /// <para/>
    /// <c>ActivateScene</c> is intentionally omitted: it's folded into
    /// <c>SetGameObjectActive</c>'s "Scene" category in the row editor, so the
    /// picker shows a single unified Set-Active action. Loaded ActivateScene
    /// actions still display (via <c>NodeActionViewModel.DisplayType</c>).</summary>
    public IReadOnlyList<string> ActionTypes => ActionTypeEntries;

    /// <summary>What the action Type list holds: <see cref="ActionTypes"/>, for anything that reads it without a window.</summary>
    public static IReadOnlyList<string> ActionTypeEntries { get; } =
        NodeActionTypes.All
            .Where(t => t != NodeActionTypes.ActivateScene
                     && t != NodeActionTypes.SetVariable
                     && t != NodeActionTypes.IncrementVariable
                     && t != NodeActionTypes.ChangeVariable        // folded into the Variable operation
                     && t != NodeActionTypes.PickRandomFromList    // folded into the Variable operation
                     && t != NodeActionTypes.CountList)            // folded into the Variable operation
            .Concat(new[] { NodeActionViewModel.VariableFamilyType })   // Set / Increment / Random-from-list / List-count folded into one
            .Fold(TypeFamilies.Actions)                                  // Add to / Remove from / Clear a list: Lists (2.0.0)
            .OrderBy(t => t, System.StringComparer.OrdinalIgnoreCase).ToArray();

    // The condition-type picker list now lives on the row VM
    // (NodeConditionViewModel.AvailableTypes) because it varies by context:
    // a one-shot host (dialogue node conditions, level hooks) offers the
    // single-roll Random gate, a polled one doesn't.

    /// <summary>The kind options shown in the per-node Kind combo box.</summary>
    public IReadOnlyList<DialogueNodeKind> NodeKinds { get; } = new[]
    {
        DialogueNodeKind.Text, DialogueNodeKind.Choice, DialogueNodeKind.Random,
    };

    /// <summary>The jump-mode options shown in the per-node Jump combo.</summary>
    public IReadOnlyList<JumpMode> JumpModes { get; } = new[]
    {
        JumpMode.Continue, JumpMode.Exit, JumpMode.Jump,
    };

    /// <summary>The duration options shown in the per-node Duration combo.</summary>
    public IReadOnlyList<NodeDurationMode> NodeDurations { get; } = new[]
    {
        NodeDurationMode.UntilInteraction, NodeDurationMode.Timeout,
    };

    /// <summary>The variable-type options.</summary>
    public IReadOnlyList<PackVariableType> VariableTypes { get; } = new[]
    {
        PackVariableType.Bool, PackVariableType.Int, PackVariableType.Float, PackVariableType.String,
        PackVariableType.List,
    };

    /// <summary>
    /// The auto-refresh modes a variable can declare. Drives the Variables
    /// tab combo box; the order here is the order the user sees.
    /// </summary>
    public IReadOnlyList<PackVariableRefreshMode> VariableRefreshModes { get; } = new[]
    {
        PackVariableRefreshMode.Never,
        PackVariableRefreshMode.Daily,
        PackVariableRefreshMode.DailyRandom,
        PackVariableRefreshMode.LevelRandom,
    };

    /// <summary>
    /// Vanilla GO-name options for the source-picker on a vanilla extension.
    /// Same source data as <see cref="VanillaPlaces"/>, exposed as
    /// <see cref="NavigatorTargetOption"/> so the existing combo-box item
    /// template can be reused.
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> VanillaSourceOptions { get; } = new();

    /// <summary>
    /// Flat list of every valid navigator-target token in the current state:
    /// every vanilla place plus every place authored in this pack (as
    /// <c>self:&lt;key&gt;</c>). Bound by the Places editor's target combo box.
    /// Rebuilt whenever the pack changes or a place is added/removed/renamed.
    /// </summary>
    public ObservableCollection<NavigatorTargetOption> AllTargetOptions { get; } = new();

    private string? _packRoot;
    /// <summary>Absolute path to the pack folder on disk, or null if unsaved.</summary>
    public string? PackRoot
    {
        get => _packRoot;
        set
        {
            _packRoot = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsPackOpen));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(PackName));
            RaisePackIcon();
            OnPropertyChanged(nameof(CanChooseLoadPackOnStart));
            // The export commands' CanExecute is gated on PackRoot — kick
            // a requery so the menu items flip between disabled (in-
            // memory only) and enabled (saved to disk).
            ExportPackCommand?.Raise();
            OpenPackFolderCommand?.Raise();
            // The recordings are read from the pack's folder.
            if (SelectedSfx != null) RebuildSfxEditor();
            if (SelectedMusic != null) RebuildMusicEditor();
            ExportPackAsCommand?.Raise();
            PublishPackCommand?.Raise();
            // The languages a pack can be edited in include the ones it already
            // has a file for, and those live in its folder.
            RefreshEditingLanguageOptions();
        }
    }

    /// <summary>
    /// The editor's own version, read back off the built assembly rather than
    /// written out a second time here — a number kept in two places is a number
    /// that eventually disagrees with itself.
    /// <para/>
    /// InformationalVersion carries a "+commit" suffix on some build
    /// configurations, which is noise in a title bar, so it is trimmed.
    /// </summary>
    public static string AppVersion
    {
        get
        {
            var asm = System.Reflection.Assembly.GetExecutingAssembly();
            var info = System.Reflection.CustomAttributeExtensions
                .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(asm)?
                .InformationalVersion;
            if (!string.IsNullOrEmpty(info))
            {
                int plus = info.IndexOf('+');
                return plus > 0 ? info.Substring(0, plus) : info;
            }
            return asm.GetName().Version?.ToString(3) ?? "";
        }
    }

    public string Title
    {
        get
        {
            string title = Loc.F("window.title", "version", AppVersion, "game", ModPack.CurrentGameVersion, "pack", Pack.PackId);
            return PackRoot is null
                ? Loc.F("window.titleUnsaved", "title", title)
                : Loc.F("window.titleSaved", "title", title, "folder", PackRoot);
        }
    }

    /// <summary>The pack's name, over the pages in an EX theme's header.</summary>
    public string PackName => Pack.PackId;

    private string _packIconKey = "";
    private System.Windows.Media.Imaging.BitmapSource? _packIconImage;

    /// <summary>
    /// The pack's icon as the game will show it (2.1.0), or null when it has none
    /// or the pack has no folder yet: drawn by the same code the save writes the
    /// game's picture with, again only when the framing changes.
    /// </summary>
    public System.Windows.Media.Imaging.BitmapSource? PackIconImage
    {
        get
        {
            var icon = Pack.Icon;
            string key = icon == null || string.IsNullOrWhiteSpace(icon.Picture) || string.IsNullOrEmpty(PackRoot)
                ? ""
                : string.Join("|", PackRoot, icon.Picture,
                              icon.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                              icon.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                              icon.Zoom.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                              icon.Rotation.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            if (key != _packIconKey)
            {
                _packIconKey = key;
                var pixels = key.Length == 0 ? null : Services.PackIconRender.Make(Pack, PackRoot!);
                _packIconImage = pixels == null ? null : Services.PackIconRender.ToBitmap(pixels);
            }
            return _packIconImage;
        }
    }

    /// <summary>Whether the pack has an icon to show.</summary>
    public bool HasPackIcon => PackIconImage != null;

    /// <summary>Give the pack this icon, or take its icon away (null) - one step of Undo.</summary>
    public void SetPackIcon(PackIconDef? icon)
    {
        EditWithUndo(() => Pack.Icon = icon?.Copy());
        RaisePackIcon();
    }

    private void RaisePackIcon()
    {
        OnPropertyChanged(nameof(PackIconImage));
        OnPropertyChanged(nameof(HasPackIcon));
    }

    /// <summary>Menu-bar corner label: the game build this editor targets.</summary>
    public string GameVersionHeader => Loc.F("window.forGame", "version", ModPack.CurrentGameVersion);

    private OutfitViewModel? _selectedOutfit;
    public OutfitViewModel? SelectedOutfit
    {
        get => _selectedOutfit;
        set
        {
            // ...and the same for an outfit's GameObject name, which is
            // what a dialogue node switches into.
            if (!ReferenceEquals(_selectedOutfit, value)) CommitPendingRenames();
            TrackOutfit(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(VanillaPreviewBustKey));
            // Picking an outfit implies its owner. The reverse is not true, so
            // the character is stored rather than derived — see below.
            if (value != null)
            {
                var owner = Characters.FirstOrDefault(c => c.Outfits.Contains(value));
                if (owner != null) SelectedCharacter = owner;
            }
        }
    }

    /// <summary>
    /// The vanilla bust the preview should render, or null to preview the
    /// pack's own sprites.
    /// <para/>
    /// Resolved here rather than in the view because it depends on two things
    /// at once — the character's source and the selected outfit — and a XAML
    /// multi-binding for that reads far worse than the sentence it replaces.
    /// </summary>
    public string? VanillaPreviewBustKey
        => SelectedOutfit?.IsVanillaBust == true ? SelectedOutfit?.GameObjectName : null;

    private CharacterViewModel? _selectedCharacter;

    /// <summary>
    /// The character being edited.
    /// <para/>
    /// Stored, not derived from the selected outfit. It used to be derived, on
    /// the reasoning that an outfit belongs to exactly one character — true, but
    /// it made a character with NO outfits unselectable, so clicking a
    /// voice-only one did nothing at all and its editor never appeared. A
    /// character is a thing in its own right; the outfit merely implies it.
    /// </summary>
    public CharacterViewModel? SelectedCharacter
    {
        get => _selectedCharacter;
        set
        {
            if (ReferenceEquals(_selectedCharacter, value)) return;
            // Leaving a character commits whatever was typed into its key box.
            CommitPendingRenames();
            // ...and an emptied name box goes back to the game's name.
            _selectedCharacter?.ForgetTyping();
            _selectedCharacter = value;
            WatchRename(value);
            MarkPicked();
            OnPropertyChanged();
            OnPropertyChanged(nameof(VanillaPreviewBustKey));
            // A stale outfit from the previously selected character would leave
            // the sprite editor showing art that belongs to someone else - and
            // NO outfit leaves the panels below blank, which reads as a
            // character with nothing in them. Either way, picking a character
            // lands on the bust they enter in.
            if (value != null && (_selectedOutfit == null || !value.Outfits.Contains(_selectedOutfit)))
            {
                TrackOutfit(TheBustTheyEnterIn(value));
                OnPropertyChanged(nameof(SelectedOutfit));
                OnPropertyChanged(nameof(VanillaPreviewBustKey));
            }
        }
    }

    /// <summary>
    /// The bust a character appears in unless something switches them, which is
    /// where picking the character lands.
    /// <para/>
    /// It used to land on whichever bust was first in the list. That is the
    /// same one only while nobody has chosen otherwise, and it left an author
    /// who clicked one of the game's characters looking at a bust they had
    /// never edited and concluding their edits had been lost.
    /// </summary>
    private static OutfitViewModel? TheBustTheyEnterIn(CharacterViewModel them)
        // One rule for which outfit is the default, shared with the "= default"
        // buttons: two copies of it are how those buttons came to match the key
        // while this matched the GameObject name. A name that is no outfit's
        // still lands somewhere rather than on nothing.
        => them.FindDefaultOutfit() ?? them.Outfits.FirstOrDefault();

    private PlaceViewModel? _selectedPlace;
    public PlaceViewModel? SelectedPlace
    {
        get => _selectedPlace;
        set
        {
            if (!ReferenceEquals(_selectedPlace, value)) CommitPendingRenames();
            _selectedPlace = value;
            WatchRename(value);
            // Mutually exclusive with vanilla-extension selection — picking
            // a place hides the extension editor. The list clears itself
            // through its own two-way binding, which is why only the tree
            // needs telling in the other direction.
            if (value != null && _selectedVanillaExtension != null)
            {
                _selectedVanillaExtension = null;
                OnPropertyChanged(nameof(SelectedVanillaExtension));
            }
            OnPropertyChanged();
            // Refresh global NPC options in case we're looking at an NPC placement.
            RebuildNpcOptions();
        }
    }

    private MapButtonViewModel? _selectedMapButton;
    public MapButtonViewModel? SelectedMapButton
    {
        get => _selectedMapButton;
        set
        {
            _selectedMapButton = value;
            // One pick between the pack's buttons and the game's (MainViewModel.Map).
            if (value != null) GameMap.Selected = null;
            OnPropertyChanged();
        }
    }

    /// <summary>The World Map's own look, on the Map tab's "The map" page (2.0.0, M5).</summary>
    public MapLookViewModel MapLook { get; private set; } = new(new MapLookDef());

    private UiViewModel? _selectedUi;

    /// <summary>The row being left, for the moment of a switch - see
    /// <see cref="SelectedUi"/>.</summary>
    private UiViewModel? _uiLeaving;

    /// <summary>Which UI screen is open in the UI tab.</summary>
    public UiViewModel? SelectedUi
    {
        get => _selectedUi;
        set
        {
            if (ReferenceEquals(_selectedUi, value)) return;

            // Follow the chosen screen, not just the choice of extension.
            // Without this the preview only updated when the selection moved
            // between rows, so picking a screen on a freshly added row left the
            // pane blank - the token never changed as far as the binding could
            // tell.
            if (_selectedUi != null)
                _selectedUi.PropertyChanged -= UiExtensionChanged;
            _uiLeaving = _selectedUi;
            _selectedUi = value;
            if (_selectedUi != null)
                _selectedUi.PropertyChanged += UiExtensionChanged;

            // The offered list depends on which row is asking - its own choice has
            // to stay in its own dropdown - and the dropdown needs its list before
            // its row. Given the row first, it looks for a screen the old list did
            // not have, finds nothing and never looks again, so it read as blank
            // for any screen another row had been keeping out of the list. Rebuilt
            // first with only the new row's, it would lose the old row's choice
            // while still bound to it, and write that back. So for the moment of
            // the switch the list holds both.
            OnPropertyChanged(nameof(AvailableUiScreens)); OnPropertyChanged(nameof(AvailableUiScreensGrouped));
            OnPropertyChanged();
            _uiLeaving = null;
            OnPropertyChanged(nameof(AvailableUiScreens)); OnPropertyChanged(nameof(AvailableUiScreensGrouped));
            OnPropertyChanged(nameof(ShowsUiStart));
            OnPropertyChanged(nameof(SelectedUiPreviewToken));
            RemoveUiCommand?.Raise();
        }
    }

    /// <summary>Whether the UI tab shows its start page rather than a UI. Asked
    /// of nothing selected, not of an empty list: a pack with UIs opens here too,
    /// and the list beside it is one more way to begin.</summary>
    public bool ShowsUiStart => SelectedUi == null;

    /// <summary>Whether the start page should mention the list.</summary>
    public bool HasUis => Uis.Count > 0;

    /// <summary>Where the pack's own objects will be on a game's screen once it
    /// is running, so something hung on one is not reported as missing.</summary>
    private ISet<string>? PackMadeOn(string source)
        => string.Equals(source, MapButtonDef.WorldMapScreen, StringComparison.OrdinalIgnoreCase)
            ? Pack.MapButtons.Select(b => b.ScreenPath).ToHashSet(StringComparer.Ordinal)
            : null;

    /// <summary>A screen's name is half of what its entry in the action
    /// dropdown reads as, so the list follows it.</summary>
    private void UiRenamed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UiViewModel.Name)) RebuildUiOptions();
    }

    private void UiExtensionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UiViewModel.Source))
        {
            OnPropertyChanged(nameof(SelectedUiPreviewToken));
            OnPropertyChanged(nameof(AvailableUiScreens)); OnPropertyChanged(nameof(AvailableUiScreensGrouped));
        }
    }

    /// <summary>What the UI tab's preview should draw. Empty when nothing is
    /// selected, which the control turns into a message rather than a blank.</summary>
    public string SelectedUiPreviewToken => SelectedUi?.Source ?? "";

    public RelayCommand AddVanillaUiCommand { get; private set; } = null!;
    public RelayCommand AddOwnUiCommand { get; private set; } = null!;
    public RelayCommand RemoveUiCommand { get; private set; } = null!;

    /// <summary>The start page's "something that stays on screen".</summary>
    public RelayCommand StartStayingUiCommand { get; private set; } = null!;

    /// <summary>The start page's "a window that opens".</summary>
    public RelayCommand StartWindowUiCommand { get; private set; } = null!;

    /// <summary>The start page's way into the tutorial for this tab.</summary>
    public RelayCommand StartUiTutorialCommand { get; private set; } = null!;

    /// <summary>
    /// The vanilla UI screens still on offer: everything this pack does not
    /// already have a row for, plus whichever the current row is using so its
    /// own choice does not disappear from its own dropdown.
    /// <para/>
    /// Two rows on one screen would be two sets of instructions for it, applied
    /// in an order an author cannot see or control.
    /// </summary>
    public IEnumerable<VanillaUiCatalog.Base> AvailableUiScreens
    {
        get
        {
            var taken = Uis.Where(u => u != SelectedUi && u != _uiLeaving && u.IsVanillaBased)
                           .Select(u => u.Source)
                           .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var offered = VanillaUiCatalog.UsableBases.Where(b => !taken.Contains(b.Token));

            // Its own choice stays in its own dropdown even when the catalog
            // would not offer it as a new one, or the box reads as blank and
            // looks as though no screen was chosen: the world map's did.
            return SelectedUi?.Catalog is { } own && !offered.Any(b => b.Token == own.Token)
                ? offered.Append(own)
                : offered;
        }
    }

    /// <summary>A change to a screen the game already has. Starts with none
    /// chosen: guessing would seed thousands of objects for a decision the
    /// author has not made, and every vanilla screen is as plausible a starting
    /// point as any other.</summary>
    private void AddVanillaUi()
    {
        var vm = AddUi(new UiDef());
        vm.WantsVanilla = true;
        OnPropertyChanged(nameof(AvailableUiScreens)); OnPropertyChanged(nameof(AvailableUiScreensGrouped));
    }

    /// <summary>
    /// A screen of the pack's own, started from a template.
    /// <para/>
    /// Never empty: an empty tree gives an author nothing to click and nothing
    /// to see, and the first thing anyone needs is a shape on the screen they
    /// can push about. Without a template named, the plainest one.
    /// </summary>
    private void AddOwnUi(object? arg)
    {
        var template = arg as UiTemplate ?? UiTemplate.Find("panel");

        var def = new UiDef
        {
            Name = UniqueUiName(NewName(template?.NameKey ?? "ui.newName")),
            Id = Guid.NewGuid().ToString("N")[..8],
            Template = template?.Key ?? "",
        };

        // Its texts are words a player reads, so they are in the language
        // being edited, like anything else typed there.
        if (template != null)
        {
            var root = template.Build(key => NewName(key, translated: true));
            CloseButtonsClose(root, def.Id);
            def.Nodes.Add(root);
        }

        // Animated on arrival unless the author says otherwise. Set when the
        // screen is MADE rather than defaulted in the format: an absent "open"
        // still means no animation, so opening a pack written before this
        // cannot start animating screens underneath its author.
        def.Open = UiOpenDef.LikeTheGame();

        AddUi(def);
    }

    /// <summary>A template's close button closes its window. It is drawn as one,
    /// and one that did nothing was the first thing anyone found testing it.</summary>
    private static void CloseButtonsClose(UiNodeDef root, string uiId)
    {
        var close = root.Children.FirstOrDefault(c => c.Name == UiTemplate.CloseButtonName);
        if (close == null || close.OnClick.Count > 0) return;

        var action = new NodeActionDef { Type = NodeActionTypes.SetGameObjectActive };
        action.Params["kind"] = "UI";
        action.Params["target"] = uiId;
        action.Params["active"] = "false";
        close.OnClick.Add(action);
    }

    /// <summary>A UI that is simply there, from the first frame: a badge, a bar
    /// in the corner. Starts open and arrives without a flourish, because
    /// nothing "arrives" that was there all along.</summary>
    private void StartStayingUi()
    {
        AddOwnUi(UiTemplate.Find("panel"));
        if (SelectedUi is { } ui)
        {
            ui.StartsOpen = true;
            ui.Open.Animates = false;
        }
    }

    /// <summary>Every screen that can be copied. Unfiltered, unlike the
    /// extension picker: copying one does not use it up, because a copy does
    /// not touch it.</summary>
    public IEnumerable<VanillaUiCatalog.Base> CopyableUiScreens => VanillaUiCatalog.UsableBases;

    /// <summary>The shapes offered when starting a UI. A property rather than
    /// the static list directly, so the menu binds to the window's own
    /// DataContext like everything else on the tab.</summary>
    public IEnumerable<UiTemplate> UiTemplates => UiTemplate.Screens;

    /// <summary>The shapes offered when adding an object inside one.</summary>
    public IEnumerable<UiTemplate> UiPieces => UiTemplate.Pieces;

    private UiViewModel AddUi(UiDef def)
    {
        Pack.Uis.Add(def);
        var vm = new UiViewModel(def, PackMadeOn) { NewName = NewName };
        vm.PropertyChanged += UiRenamed;
        Uis.Add(vm);
        OnPropertyChanged(nameof(HasUis));
        SelectedUi = vm;
        RebuildUiOptions();
        OnPropertyChanged(nameof(AvailableUiScreens)); OnPropertyChanged(nameof(AvailableUiScreensGrouped));
        return vm;
    }

    private string UniqueUiName(string wanted)
    {
        var taken = Uis.Select(u => u.Model.Name)
                       .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(wanted)) return wanted;
        for (int n = 2; ; n++)
            if (!taken.Contains($"{wanted} {n}")) return $"{wanted} {n}";
    }

    /// <summary>
    /// Make a change the way a command would, for the edits that are not
    /// commands - the ones a dialog makes when it closes.
    /// <para/>
    /// Both edges, for the same reason RelayCommand uses both: the first marks
    /// off anything half-typed that has not been committed, and the second is
    /// what actually turns this change into a step. With only the first, a
    /// colour picked before anything else had been touched left the undo stack
    /// empty and could not be undone at all.
    /// </summary>
    public void EditWithUndo(Action change)
    {
        if (change == null) return;
        Undo.Checkpoint();
        change();
        Undo.Checkpoint();
    }

    private void RemoveUi()
    {
        var chosen = SelectedUi;
        if (chosen == null) return;
        chosen.PropertyChanged -= UiRenamed;
        chosen.ForgetHidden();
        Pack.Uis.Remove(chosen.Model);
        Uis.Remove(chosen);
        OnPropertyChanged(nameof(HasUis));
        SelectedUi = Uis.FirstOrDefault();
        RebuildUiOptions();
        OnPropertyChanged(nameof(AvailableUiScreens)); OnPropertyChanged(nameof(AvailableUiScreensGrouped));
    }

    /// <summary>
    /// Teach the preview what a [PV:name] label should draw as: the variable's
    /// declared default, which is what it holds the first time a player sees
    /// the screen.
    /// <para/>
    /// Re-pointed at the current pack rather than captured once, so opening a
    /// different pack does not leave labels showing the last one's values.
    /// </summary>
    private void BindPreviewVariables()
    {
        // Where the pack's own art lives, so the preview can draw it. Without
        // this a pack-shipped picture is absent from the preview while being
        // perfectly correct in the game.
        if (Rendering.VanillaUiLibrary.IsAvailable)
            Rendering.VanillaUiLibrary.Assets.PackRoot = PackRoot;

        Rendering.UiTextTokens.Lookup = name =>
        {
            foreach (var v in Pack.Variables)
                if (string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
                    return v.DefaultValue ?? "";

            // Not declared: leave the token visible. A label reading
            // "[PV:Coims]" is a typo an author can see, and one reading "" is
            // a typo they cannot.
            return null;
        };
    }

    private void RebindUis()
    {
        BindPreviewVariables();

        // Packs written while UI extensions were a list of their own fold in
        // here, before anything reads Pack.Uis.
        Pack.MigrateUi();

        // What is hidden in the preview is remembered per pack folder, and each
        // row reads it as it is made.
        Services.UiPreviewHiding.Open(PackRoot);
        // Each seeds itself from the shipped vanilla UI on construction, so an
        // extension that holds three nodes on disk opens as the whole screen.
        // The delta pass prunes it back on save, so this cannot grow a manifest.
        Reshow(Uis, Pack.Uis, u => u.Model, u => new UiViewModel(u, PackMadeOn) { NewName = NewName },
               made: u => u.PropertyChanged += UiRenamed, dropped: u => u.PropertyChanged -= UiRenamed);
        if (SelectedUi != null && !Uis.Contains(SelectedUi)) SelectedUi = null;
        RebuildUiOptions();
        OnPropertyChanged(nameof(AvailableUiScreens)); OnPropertyChanged(nameof(AvailableUiScreensGrouped));
    }

    private VanillaPlaceExtensionViewModel? _selectedVanillaExtension;
    public VanillaPlaceExtensionViewModel? SelectedVanillaExtension
    {
        get => _selectedVanillaExtension;
        set
        {
            _selectedVanillaExtension = value;
            if (value != null && _selectedPlace != null)
            {
                _selectedPlace = null;
                OnPropertyChanged(nameof(SelectedPlace));

                // And the tree lets go of its highlighted row. Clearing only
                // the view model left the row selected in the control, so
                // clicking it again raised nothing and - with one item in each
                // list - there was no way back to it.
                PlaceTree.Deselect();
            }
            // Its own level is in the list before the page shows it (1.10.0). The list leaves out the levels
            // other extensions have taken, this one's among them until now - and a list told to show an entry
            // it does not have shows nothing, and goes on showing nothing when the entry arrives: the Source
            // box was empty on the extension just picked whenever the page was already up.
            if (value != null && !string.IsNullOrEmpty(value.Source)
                && !VanillaSourceOptions.Any(o => string.Equals(o.Token, value.Source, StringComparison.OrdinalIgnoreCase))
                && PlaceTargetRef.TryParse(value.Source, out var own) && VanillaPlaces.FindByGoName(own.Key) is { } level)
                VanillaSourceOptions.Add(new NavigatorTargetOption(Token: value.Source, DisplayLabel: $"{level.DisplayName} ({level.GoName})"));
            OnPropertyChanged();
            // Moving off an extension is the natural moment to re-evaluate
            // whether it still changes anything, so the sidebar markers track
            // edits without every node in every tree notifying the list.
            foreach (var ext in VanillaExtensions) ext.RefreshChangeIndicator();
            // The offered list depends on which row is asking.
            RebuildVanillaSourceOptions();
        }
    }

    private DialogueViewModel? _selectedDialogue;
    public DialogueViewModel? SelectedDialogue
    {
        get => _selectedDialogue;
        set
        {
            if (!ReferenceEquals(_selectedDialogue, value)) CommitPendingRenames();
            bool another = !ReferenceEquals(_selectedDialogue, value);
            bool gamesBefore = _selectedDialogue is { } before && (before.IsVanillaBased || before.WantsVanilla);
            _selectedDialogue = value;
            WatchRename(value);
            // Its own conversation is in the list before the page shows it (1.10.0). The list leaves out the
            // conversations other changes have taken - this one's among them while another dialogue is picked -
            // and a list told to show an entry it does not have shows nothing, and goes on showing nothing when
            // the entry arrives: the Conversation box was empty on a change picked while the page was already
            // up, and after a redo that made its view again (found by the walk over every control).
            if (another && (gamesBefore || value is { } now && (now.IsVanillaBased || now.WantsVanilla)))
            {
                OnPropertyChanged(nameof(AvailableVanillaDialogues));
                OnPropertyChanged(nameof(AvailableVanillaDialoguesGrouped));
            }
            OnPropertyChanged();
            SelectedNode = null;
            if (another) FollowInDialogueLists(value);
        }
    }

    /// <summary>
    /// Light <paramref name="d"/>'s row - in the Dialogues tree, or in the game conversations' list - when it was
    /// picked somewhere else: a tutorial, an undo, a link. The page showed Her secret while the list lit "Test:
    /// her lines", or nothing (found by the review of every tutorial step, 1.10.0). The row is lit, not picked:
    /// the conversation is picked already.
    /// </summary>
    private void FollowInDialogueLists(DialogueViewModel? d)
    {
        if (d == null) return;
        if (ReferenceEquals(_selectedVanillaDialogue, d)) return;
        if (DialogueTree.FindLeaf(d) != null)
        {
            DialogueTree.Follow(d);
            if (_selectedVanillaDialogue != null)
            {
                _selectedVanillaDialogue = null;
                OnPropertyChanged(nameof(SelectedVanillaDialogue));
            }
        }
        else if (VanillaDialogues.Contains(d))
        {
            _selectedVanillaDialogue = d;
            OnPropertyChanged(nameof(SelectedVanillaDialogue));
            DeselectDialogueTree();
        }
    }

    private DialogueNodeViewModel? _selectedNode;
    public DialogueNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            // Capture the incoming node's pristine values BEFORE any WPF
            // binding notification fires. Once OnPropertyChanged() runs,
            // the ComboBoxes rebind to the new node — if the old ItemsSource
            // doesn't contain the new value, the two-way SelectedItem
            // binding writes null back and wipes the authored data.
            // Likewise, the rebuild's .Clear() triggers the same cascade.
            // Saving here (from `value`, before `_selectedNode` is set)
            // guarantees we hold the original values.
            var prevActor       = _selectedNode?.Actor;
            var savedExpression = value?.Expression;
            var savedOutfit     = value?.Outfit;

            // Nothing that happens while SWITCHING nodes counts as the author
            // changing a speaker, so the outfit-follows-actor rule is off for
            // the duration. Rebinding the editor pane is exactly the moment a
            // combo can push a value back into the model, and that must never
            // be allowed to rewrite the incoming node's authored outfit.
            _suppressOutfitFollow = true;
            try
            {
                // Detach from the previous node's Actor-change notification so the
                // bust-preview key tracks the *current* node's actor.
                if (_selectedNode != null) _selectedNode.PropertyChanged -= OnSelectedNodeActorMaybeChanged;
                _selectedNode = value;
                if (_selectedNode != null) _selectedNode.PropertyChanged += OnSelectedNodeActorMaybeChanged;
                OnPropertyChanged();
                RebuildCueRows();
                OnPropertyChanged(nameof(SelectedNodeActorBustKey));
                OnPropertyChanged(nameof(SelectedNodeFace));
                RaiseSelectedNodeFit();
                // Refresh the GO-path autocomplete from the current model so newly
                // added / renamed overlays show up when editing this node's actions.
                RebuildGameObjectNameOptions();
                // Same for the variable / list-variable pickers — a variable whose
                // type was just changed to List must appear in AddToList etc.
                RebuildVariableNameOptions();
                // Overlay list is filtered to this node's inferred level, so it must
                // rebuild on every node change (not just actor changes).
                RebuildSelectedNodeOverlayOptions();

                // Only rebuild the option lists when the actor actually changed.
                // Same actor → same outfit / expression options → no need to
                // disrupt the ComboBox (which avoids the clear-cascade entirely).
                if (_selectedNode?.Actor != prevActor)
                {
                    RebuildSelectedNodeExpressionOptions();
                    RebuildSelectedNodeOutfitOptions();
                }
                OnPropertyChanged(nameof(SelectedNodeActorIsPlayer));
                OnPropertyChanged(nameof(SelectedNodeActorIsEmpty));
                OnPropertyChanged(nameof(SelectedNodeShowsExpressionAndOutfit));
                // The buttons for this line's outfit and face: the same speaker
                // can still hold a value of its own (shown, marked wrong).
                RebuildOutfitChoices();
                RebuildExpressionChoices();
                // Tag list is per-dialogue but excludes the selected node, so it
                // rebuilds on every node change rather than only on actor changes.
                RebuildSelectedNodeJumpTagOptions();

                // Restore — WPF binding or the rebuild may have cleared these.
                if (_selectedNode != null)
                {
                    _selectedNode.Expression = savedExpression ?? "";
                    _selectedNode.Outfit     = savedOutfit ?? "";
                }
            }
            finally
            {
                // Baseline for the outfit-follows-actor rule. Set LAST, once the
                // restores above have finished firing their notifications, so
                // the next real speaker edit is measured against what the node
                // actually ended up holding.
                _outfitFollowActor = _selectedNode?.Actor ?? "";
                _suppressOutfitFollow = false;
            }
        }
    }

    /// <summary>True while a node selection is being swapped in — see the
    /// SelectedNode setter.</summary>
    private bool _suppressOutfitFollow;

    /// <summary>
    /// The actor key the node editor last reconciled the Outfit field against.
    /// Compared in <see cref="OnSelectedNodeActorMaybeChanged"/> so the outfit
    /// only follows a REAL speaker change, not a re-notification of the same
    /// value (the Actor setter fires unconditionally, and the selection setter
    /// pushes values back into the node on every node change).
    /// </summary>
    private string _outfitFollowActor = "";

    private void OnSelectedNodeActorMaybeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DialogueNodeViewModel.Text)) RebuildCueRows();
        if (e.PropertyName == nameof(DialogueNodeViewModel.Actor))
        {
            OnPropertyChanged(nameof(SelectedNodeActorBustKey));
            OnPropertyChanged(nameof(SelectedNodeFace));
            OnPropertyChanged(nameof(SelectedNodeActorIsPlayer));
            OnPropertyChanged(nameof(SelectedNodeActorIsEmpty));
            OnPropertyChanged(nameof(SelectedNodeShowsExpressionAndOutfit));
            RebuildSelectedNodeExpressionOptions();
            RebuildSelectedNodeOutfitOptions();
            ApplyDefaultOutfitForActorChange();
        }
        else if (e.PropertyName == nameof(DialogueNodeViewModel.Expression))
        {
            OnPropertyChanged(nameof(SelectedNodeFace));
            // On a line nobody speaks, an expression is what keeps the field
            // in sight to be cleared.
            OnPropertyChanged(nameof(SelectedNodeShowsExpressionAndOutfit));
            RebuildExpressionChoices();
        }
        else if (e.PropertyName is nameof(DialogueNodeViewModel.Text) or nameof(DialogueNodeViewModel.Kind))
        {
            RaiseSelectedNodeFit();
        }
        else if (e.PropertyName == nameof(DialogueNodeViewModel.Tag))
        {
            // Retagging the selected node changes what every OTHER node could
            // jump to; this list excludes the selected node, so what it needs to
            // catch is the tag arriving before the author moves on and selects
            // the node that will aim at it.
            RebuildSelectedNodeJumpTagOptions();
        }
        else if (e.PropertyName == nameof(DialogueNodeViewModel.Outfit))
        {
            OnPropertyChanged(nameof(SelectedNodeShowsExpressionAndOutfit));
            RebuildOutfitChoices();
            // A node outfit override changes which bust the preview shows.
            OnPropertyChanged(nameof(SelectedNodeActorBustKey));
        }
    }

    /// <summary>
    /// Point a node's Outfit at the new speaker's default whenever the node's
    /// actor changes — including the first time an actor is picked on a node
    /// that had none. An outfit authored for the PREVIOUS speaker is a bust GO
    /// that belongs to a different character, so leaving it in place is never
    /// right; the author would have to notice and clear it by hand.
    /// <para/>
    /// Only fires for an actor key that resolves to a character. The actor combo
    /// is editable and writes through on every keystroke, so a half-typed key
    /// must leave the outfit alone (and leave the baseline untouched, so the
    /// rule still fires once the full key lands).
    /// </summary>
    private void ApplyDefaultOutfitForActorChange()
    {
        if (_suppressOutfitFollow) return;
        var node = _selectedNode;
        if (node == null) return;

        string actor = node.Actor ?? "";
        if (string.Equals(actor, _outfitFollowActor, StringComparison.Ordinal)) return;
        if (string.IsNullOrWhiteSpace(actor)) return;

        var speaker = SpeakerFor(actor);
        if (speaker == null) return;   // not a known character (yet) — don't touch anything

        _outfitFollowActor = actor;
        node.Outfit = speaker.DefaultOutfit ?? "";
    }

    /// <summary>
    /// The bust GO name to preview for the currently-selected node. A
    /// node <see cref="DialogueNodeViewModel.Outfit"/> override wins; with
    /// none set, the node's authored <c>Actor</c> key is looked up in the
    /// pack's <c>Actors</c> table and that actor's
    /// <see cref="ActorViewModel.DefaultBustKey"/> is used. Empty when no
    /// node is selected, the node has no actor, or no matching actor exists.
    /// </summary>
    public string SelectedNodeActorBustKey
    {
        get
        {
            // An explicit per-node outfit switch is what the player sees.
            var outfit = SelectedNode?.Outfit;
            if (!string.IsNullOrEmpty(outfit)) return outfit;

            var actorKey = SelectedNode?.Actor;
            if (string.IsNullOrEmpty(actorKey)) return "";
            // Characters, not Actors — CharacterMerge empties the actor list
            // once it has folded them in, so this always returned "".
            var speaker = SpeakerFor(actorKey);
            if (!string.IsNullOrEmpty(speaker?.DefaultOutfit)) return speaker!.DefaultOutfit;
            // No default outfit named: the game shows the first one (OutfitConveniencesTests), and so does this - it
            // said "No bust to show" over a line whose speaker has a bust.
            return speaker?.FindDefaultOutfit()?.Model.GameObjectName ?? "";
        }
    }

    /// <summary>
    /// Expression keys available for the currently selected dialogue node,
    /// filtered to the node's actor. Always includes the four vanilla
    /// expressions; custom expressions from the matching actor are appended.
    /// Rebuilt when the selected node or its actor changes.
    /// </summary>
    public ObservableCollection<string> SelectedNodeExpressionOptions { get; } = new();

    /// <summary>
    /// The face the selected line shows, for the preview beside it: its
    /// Expression turned into a face through the speaker's expression list,
    /// the way the game does it (<see cref="Rendering.ExpressionFaces"/>).
    /// </summary>
    public string SelectedNodeFace
        => Rendering.ExpressionFaces.FaceFor(SpeakerFor(SelectedNode?.Actor ?? "")?.Model.Expressions,
                                             SelectedNode?.Expression);

    /// <summary>
    /// How the selected line will sit in the game's dialogue box, in a few
    /// words under the Text box: shrunk to a smaller size, or running out of
    /// the box altogether. Empty when it fits at the full size, and when it
    /// cannot be measured - letters the game's font lacks, or no extracted
    /// font beside the editor - because a guess there would look like a fact.
    /// <para/>
    /// Of whatever the box shows, so while a translation is up it is that
    /// language's line being measured: a Spanish line runs longer than the
    /// English it came from.
    /// </summary>
    public string SelectedNodeFitNote
    {
        get
        {
            var fit = SelectedNodeFit();
            return fit?.Verdict switch
            {
                Rendering.DialogueFit.Verdict.Shrinks => Loc.F("dialogues.fit.shrinks", "size",
                    fit.Value.PointSize.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture)),
                Rendering.DialogueFit.Verdict.Spills => Loc.T("dialogues.fit.spills"),
                _ => "",
            };
        }
    }

    /// <summary>Whether the note above is the serious one: the line runs out
    /// of the box, rather than merely being made smaller.</summary>
    public bool SelectedNodeFitSpills => SelectedNodeFit()?.Verdict == Rendering.DialogueFit.Verdict.Spills;

    private Rendering.DialogueFit.Result? SelectedNodeFit()
    {
        var node = SelectedNode;
        if (node == null || node.Model.Kind != DialogueNodeKind.Text || string.IsNullOrWhiteSpace(node.Text)) return null;
        var font = Rendering.VanillaUiLibrary.IsAvailable ? Rendering.VanillaUiLibrary.Assets.Font(Rendering.DialogueLook.FontName)?.Font : null;
        if (font == null) return null;
        // The note and its colour both ask, and each asking laid the line out
        // three times over in a search for its size - per keystroke (1.9.0).
        // The same words in the same font fit the same way.
        string text = node.Text;
        if (_lastFit is { } last && ReferenceEquals(last.Font, font) && string.Equals(last.Text, text, StringComparison.Ordinal))
            return last.Fit;
        var fit = Rendering.DialogueFit.Of(font, text);
        _lastFit = (font, text, fit);
        return fit;
    }

    private (object Font, string Text, Rendering.DialogueFit.Result Fit)? _lastFit;

    private void RaiseSelectedNodeFit()
    {
        OnPropertyChanged(nameof(SelectedNodeFitNote));
        OnPropertyChanged(nameof(SelectedNodeFitSpills));
    }

    private void RebuildSelectedNodeExpressionOptions()
    {
        // The four vanilla expression children are always available; fold in
        // the actor's custom keys, then surface the whole list alphabetically.
        var exprs = new System.Collections.Generic.List<string> { "Happy", "Angry", "Sad", "Flirty" };
        var actorKey = SelectedNode?.Actor;
        if (!string.IsNullOrEmpty(actorKey))
        {
            var seen = new HashSet<string>(StringComparer.Ordinal)
                { "Happy", "Angry", "Sad", "Flirty" };
            var speaker = SpeakerFor(actorKey);
            if (speaker != null)
                foreach (var e in speaker.Expressions)
                    if (!string.IsNullOrEmpty(e.Key) && seen.Add(e.Key))
                        exprs.Add(e.Key);
        }
        // In-place sync, never Clear — see SyncOptions. Rebuilds on every node
        // selection, so a Clear could empty the bound Expression combo.
        SyncOptions(SelectedNodeExpressionOptions,
            exprs.OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList());
        RebuildExpressionChoices();
    }

    /// <summary>
    /// Whether the selected node is spoken by the player.
    /// <para/>
    /// The player's bust is the game's, not the pack's: there are no authored
    /// expressions or outfits to choose from, so the two pickers are hidden
    /// rather than left offering nothing. Anything already stored in those
    /// fields is left alone — hiding a field is not a reason to edit a pack.
    /// </summary>
    public bool SelectedNodeActorIsPlayer =>
        SpeakerFor(SelectedNode?.Actor ?? "")?.IsPlayer == true;

    /// <summary>
    /// Whether the selected node has a bust worth asking about: its
    /// expression and outfit.
    /// <para/>
    /// Two nodes do not. The PLAYER's bust belongs to the game, so a pack has
    /// no expressions or outfits to offer for it. And an option on a Choice is
    /// a button rather than a line: whatever expression or outfit it carries
    /// changes nothing, because the option is drawn as text in a menu and the
    /// scene behind it is still showing whoever spoke the prompt.
    /// <para/>
    /// Offering the fields anyway invites an author to set them and wonder why
    /// nothing happens, which is worse than not offering them.
    /// <para/>
    /// The actor is another matter. An option on a Choice hides it too, but the
    /// player's line must keep it: this was once the actor's rule as well, and
    /// a line given to the player had no field left to give it to anybody else
    /// (the author, 1.6.2).
    /// </summary>
    public bool SelectedNodeShowsExpressionAndOutfit
        => !SelectedNodeActorIsPlayer && SelectedNode?.IsChoiceChild != true
           // Nobody speaking has no bust either - unless the line still holds a
           // face or an outfit, which stays in sight to be cleared (the issues
           // list asks whether a speaker was forgotten). Neutral is no face.
           && (!SelectedNodeActorIsEmpty
               || !VanillaFaces.IsNoFace(SelectedNode?.Expression) || !string.IsNullOrWhiteSpace(SelectedNode?.Outfit));

    /// <summary>
    /// The selected line has nobody speaking it (the author, 1.8.0: handled
    /// like the player's lines). That is a line of its own kind - shown with
    /// no name, like a narrator's - not a mistake, so it is said rather than
    /// flagged.
    /// </summary>
    public bool SelectedNodeActorIsEmpty
        => SelectedNode is { IsChoiceChild: false } n && string.IsNullOrWhiteSpace(n.Actor);

    /// <summary>The bust files a speaker's face is cut from, for the Actor
    /// picker's faces; null for one with no bust.</summary>
    internal (string Base, string? Blink)? FaceFilesOf(string actorKey)
        => SpeakerFor(actorKey) is { } speaker ? Rendering.CharacterFace.FilesOf(speaker.Model, Pack, PackRoot) : null;

    /// <summary>The bust files of a line's speaker in the outfit the line names
    /// (their default when it names none they have), for the busts behind a
    /// Dialogues row; null for the player, a voice with no bust or nobody.</summary>
    internal (string Base, string? Blink)? BustFilesOf(string actorKey, string? outfitKey)
        => SpeakerFor(actorKey) is { IsPlayer: false } speaker
            ? Rendering.CharacterFace.FilesOf(speaker.Model, Pack, PackRoot, outfitKey) : null;

    /// <summary>The bust files of a character's row in the Characters list (2.0.0), in <paramref name="outfit"/> or
    /// the one they enter in; null for the player and a voice with no bust.</summary>
    internal (string Base, string? Blink)? BustFilesFor(CharacterViewModel character, OutfitViewModel? outfit)
        => character.Model.IsPlayer || character.Model.BustSource == SMSModForge.Model.BustSource.None ? null
           : Rendering.CharacterFace.FilesOf(character.Model, Pack, PackRoot, outfit?.Key);

    /// <summary>
    /// Every tag in the selected node's dialogue — the destinations a Jump can
    /// actually land on. A jump has to match a tag exactly, and a tag that does
    /// not exist fails silently at runtime, so the list is the difference
    /// between choosing a destination and remembering one.
    /// <para/>
    /// The combo stays editable: a tag can legitimately be typed before the node
    /// carrying it has been written.
    /// </summary>
    public ObservableCollection<string> SelectedNodeJumpTagOptions { get; } = new();

    private void RebuildSelectedNodeJumpTagOptions()
    {
        var tags = new System.Collections.Generic.List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (SelectedDialogue != null)
            foreach (var n in SelectedDialogue.Nodes)
            {
                // A node's own tag is not a destination for itself: jumping to it
                // is a one-node loop with nothing in between.
                if (ReferenceEquals(n, SelectedNode)) continue;
                var t = n.Tag?.Trim() ?? "";
                if (t.Length > 0 && seen.Add(t)) tags.Add(t);
            }
        tags.Sort(StringComparer.OrdinalIgnoreCase);
        SyncOptions(SelectedNodeJumpTagOptions, tags);
    }

    /// <summary>
    /// Bust GO names the currently-selected dialogue node can switch its
    /// actor to — the speaking actor's <see cref="ActorViewModel.Outfits"/>
    /// (with its <see cref="ActorViewModel.DefaultBustKey"/> folded in so
    /// the default is always offered). Drives the node's Outfit dropdown;
    /// rebuilt when the selected node or its actor changes.
    /// </summary>
    public ObservableCollection<string> SelectedNodeOutfitOptions { get; } = new();

    private void RebuildSelectedNodeOutfitOptions()
    {
        // Build the desired list first, then sync in place — never Clear (see
        // SyncOptions): this rebuilds on every node selection, and a Clear
        // could empty the bound Outfit combo.
        var desired = new System.Collections.Generic.List<string>();
        var actorKey = SelectedNode?.Actor;
        if (!string.IsNullOrEmpty(actorKey))
        {
            var speaker = SpeakerFor(actorKey);
            if (speaker != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                if (!string.IsNullOrEmpty(speaker.DefaultOutfit) && seen.Add(speaker.DefaultOutfit))
                    desired.Add(speaker.DefaultOutfit);
                foreach (var o in speaker.Outfits)
                    if (!string.IsNullOrEmpty(o.GameObjectName) && seen.Add(o.GameObjectName))
                        desired.Add(o.GameObjectName);
            }
        }
        SyncOptions(SelectedNodeOutfitOptions, desired);
        RebuildOutfitChoices();
    }

    // ── The line's outfit and face, as pictures (1.8.0) ───────────────────

    /// <summary>The buttons the line's outfit is picked with: keep the bust
    /// showing, then each of the speaker's, each with its picture.</summary>
    public ObservableCollection<PictureChoice> SelectedNodeOutfitChoices { get; } = new();

    /// <summary>The buttons the line's face is picked with: the speaker's
    /// faces, neutral first, each with its icon.</summary>
    public ObservableCollection<PictureChoice> SelectedNodeExpressionChoices { get; } = new();

    public RelayCommand PickOutfitCommand { get; private set; } = null!;
    public RelayCommand PickExpressionCommand { get; private set; } = null!;

    /// <summary>A pack variable an outfit can be taken from: "$name". A line can
    /// still pick its outfit from one - the only thing the old box allowed
    /// typing that a button cannot stand for.</summary>
    public ObservableCollection<string> OutfitVariableOptions { get; } = new();

    /// <summary>The variable the line's outfit comes from, if it does. Set
    /// from the list; a list emptying itself is not an answer.</summary>
    public string? SelectedNodeOutfitVariable
    {
        get => SelectedNode?.Outfit is { } o && o.StartsWith('$') ? o : null;
        set { if (!string.IsNullOrEmpty(value) && SelectedNode != null) SelectedNode.Outfit = value; }
    }

    /// <summary>Pixels a side of a bust's picture on its button; drawn at half.</summary>
    private const int OutfitPictureSide = 128;

    private static bool SameChoice(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void RebuildOutfitChoices(bool force = false)
    {
        var choices = new System.Collections.Generic.List<PictureChoice> { new("", Loc.T("dialogues.outfitKeep"), tip: Loc.T("dialogues.outfitKeep.tip")) };
        foreach (var bust in SelectedNodeOutfitOptions) choices.Add(new PictureChoice(bust, bust));
        string current = SelectedNode?.Outfit ?? "";
        if (current.Length > 0 && !current.StartsWith('$') && !choices.Any(c => SameChoice(c.Value, current)))
            choices.Add(new PictureChoice(current, current, isUnknown: true));

        if (force || !choices.Select(c => c.Value).SequenceEqual(SelectedNodeOutfitChoices.Select(c => c.Value)))
        {
            SelectedNodeOutfitChoices.Clear();
            foreach (var c in choices) SelectedNodeOutfitChoices.Add(c);
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            foreach (var c in choices.Where(c => c.Value.Length > 0 && !c.IsUnknown))
            {
                string? path = Rendering.VanillaArtResolver.FindBaseSpritePath(c.Value, Pack, PackRoot);
                if (path == null) continue;
                var choice = c;
                System.Threading.Tasks.Task.Run(() => View.Controls.Thumbnails.Load(path, OutfitPictureSide))
                    .ContinueWith(t =>
                    {
                        if (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result != null)
                            dispatcher.BeginInvoke(() => choice.Picture = t.Result);
                    }, System.Threading.Tasks.TaskScheduler.Default);
            }
        }
        SyncOptions(OutfitVariableOptions, Variables.Select(v => "$" + v.Name).ToList());
        MarkChoices();
    }

    private void RebuildExpressionChoices(bool force = false)
    {
        var speaker = SpeakerFor(SelectedNode?.Actor ?? "");
        var keys = new System.Collections.Generic.List<string> { VanillaFaces.Neutral };
        foreach (var key in SelectedNodeExpressionOptions)
            if (!keys.Any(k => SameChoice(k, key))) keys.Add(key);

        var choices = keys.Select(k => new PictureChoice(k, k,
            speaker?.Expressions.FirstOrDefault(e => SameChoice(e.Key, k))?.Icon ?? ExpressionIcons.Guess(k))).ToList();
        string current = SelectedNode?.Expression ?? "";
        if (current.Length > 0 && !choices.Any(c => SameChoice(c.Value, current)))
            choices.Add(new PictureChoice(current, current, ExpressionIcons.Guess(current), isUnknown: true));

        if (force || !choices.Select(c => (c.Value, c.Icon)).SequenceEqual(SelectedNodeExpressionChoices.Select(c => (c.Value, c.Icon))))
        {
            SelectedNodeExpressionChoices.Clear();
            foreach (var c in choices) SelectedNodeExpressionChoices.Add(c);
        }
        MarkChoices();
    }

    /// <summary>Which buttons are the line's. No face and neutral are one
    /// button: in game they are the same.</summary>
    private void MarkChoices()
    {
        string outfit = SelectedNode?.Outfit ?? "";
        foreach (var c in SelectedNodeOutfitChoices) c.IsSelected = SameChoice(c.Value, outfit);
        string face = SelectedNode?.Expression ?? "";
        if (face.Length == 0) face = VanillaFaces.Neutral;
        foreach (var c in SelectedNodeExpressionChoices) c.IsSelected = SameChoice(c.Value, face);
        OnPropertyChanged(nameof(SelectedNodeOutfitVariable));
    }

    /// <summary>
    /// Rebuilds <see cref="SelectedNodeOverlayOptions"/> for the current node:
    /// the overlays of the node's inferred level, or — when that can't be
    /// resolved or is empty — every overlay in the pack. Called on each
    /// selected-node change.
    /// </summary>
    private void RebuildSelectedNodeOverlayOptions()
    {
        System.Collections.Generic.List<string> names;
        if (SelectedDialogue != null && SelectedNode != null)
        {
            var level = SelectedDialogue.InferLevelTokenForNode(SelectedNode.Id);
            // Fallback level for Level Overlay rows whose own level isn't set.
            NodeActionViewModel.InferredOverlayLevel = level;
            names = OverlayNamesForLevel(level);
            if (names.Count == 0) names = AllOverlayNames();   // never strand the author
        }
        else
        {
            NodeActionViewModel.InferredOverlayLevel = "";
            names = AllOverlayNames();
        }

        // In-place sync, never Clear — see SyncOptions.
        SyncOptions(SelectedNodeOverlayOptions, names);
    }

    /// <summary>Overlay names for a level token, falling back to every overlay in
    /// the pack when the token is empty or carries none. Backs
    /// <see cref="NodeActionViewModel.OverlayOptions"/>.</summary>
    private System.Collections.Generic.IEnumerable<string> OverlayNamesForLevelOrAll(string levelToken)
    {
        if (string.IsNullOrEmpty(levelToken)) return AllOverlayNames();
        var named = OverlayNamesForLevel(levelToken);
        return named.Count > 0 ? named : AllOverlayNames();
    }

    /// <summary>Flatten a GameObject tree (each node + all nested children).</summary>
    private static System.Collections.Generic.IEnumerable<GameObjectViewModel> FlattenOverlays(
        System.Collections.Generic.IEnumerable<GameObjectViewModel> overlays)
    {
        foreach (var o in overlays)
        {
            yield return o;
            foreach (var c in FlattenOverlays(o.Children)) yield return c;
        }
    }

    /// <summary>Every GameObject name declared across the pack — pack places
    /// AND vanilla extensions (nested included).</summary>
    private System.Collections.Generic.List<string> AllOverlayNames()
        => FlattenOverlays(Places.SelectMany(p => p.GameObjects)
                 .Concat(VanillaExtensions.SelectMany(v => v.GameObjects)))
                 .Select(o => o.Name)
                 .Where(n => !string.IsNullOrWhiteSpace(n))
                 .Distinct(StringComparer.OrdinalIgnoreCase)
                 .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                 .ToList();

    /// <summary>GameObject names belonging to a level token: <c>place:&lt;key&gt;</c>
    /// resolves a pack place's GameObjects, <c>vanilla:&lt;goName&gt;</c>
    /// a vanilla extension's. Anything else returns empty.</summary>
    private System.Collections.Generic.List<string> OverlayNamesForLevel(string levelToken)
    {
        System.Collections.Generic.IEnumerable<GameObjectViewModel>? source = null;
        const string placePrefix = "place:";
        if (!string.IsNullOrEmpty(levelToken) &&
            levelToken.StartsWith(placePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var key = levelToken.Substring(placePrefix.Length);
            source = Places
                .Where(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                .SelectMany(p => p.GameObjects);
        }
        else if (!string.IsNullOrEmpty(levelToken) &&
                 levelToken.StartsWith("vanilla:", StringComparison.OrdinalIgnoreCase))
        {
            // Extension Source is stored in the same token form, so match whole.
            source = VanillaExtensions
                .Where(v => string.Equals(v.Source, levelToken, StringComparison.OrdinalIgnoreCase))
                .SelectMany(v => v.GameObjects);
        }
        if (source == null) return new();
        return FlattenOverlays(source)
            .Select(o => o.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The same level's GameObjects, but as HIERARCHY PATHS —
    /// <c>NPCs &gt; Shower &gt; Anis &gt; Naked</c> — one entry per node, in tree
    /// order. Backs the Set-Active / Fade / Move / Spin target dropdowns. The
    /// NPCs placed there are not in it, nor the game's own NPCs of a level the
    /// pack extends: they have a category of their own (1.6.3, see
    /// <see cref="NpcNamesForLevel"/>), and this lists what is around them -
    /// the groups they stand in and the level's props.
    /// <para/>
    /// Paths rather than bare names because names repeat across the tree (every
    /// slot has a <c>Default</c> / <c>Swim</c> child), and a bare name resolves
    /// to whichever the runtime finds first. The <c>&gt;</c> spelling is what the
    /// runtime's path lookup accepts alongside slashes, so the string the author
    /// picks is stored and resolved verbatim.
    /// </summary>
    private System.Collections.Generic.List<string> OverlayPathsForLevel(string levelToken)
    {
        var source = LevelRoots(levelToken);
        if (source == null) return new();

        var paths = new System.Collections.Generic.List<string>();
        foreach (var root in source) CollectPaths(root, "", paths);
        return paths;
    }

    /// <summary>The top of a level's GameObject tree, by level token
    /// (<c>place:&lt;key&gt;</c> or <c>vanilla:&lt;goName&gt;</c>); null for
    /// any other token.</summary>
    private System.Collections.Generic.IEnumerable<GameObjectViewModel>? LevelRoots(string levelToken)
    {
        const string placePrefix = "place:";
        if (!string.IsNullOrEmpty(levelToken) &&
            levelToken.StartsWith(placePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var key = levelToken.Substring(placePrefix.Length);
            return Places
                .Where(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
                .SelectMany(p => p.GameObjects);
        }
        if (!string.IsNullOrEmpty(levelToken) &&
            levelToken.StartsWith("vanilla:", StringComparison.OrdinalIgnoreCase))
        {
            return VanillaExtensions
                .Where(v => string.Equals(v.Source, levelToken, StringComparison.OrdinalIgnoreCase))
                .SelectMany(v => v.GameObjects);
        }
        return null;
    }

    /// <summary>
    /// The GameObject a target names inside a level, found the way the runtime
    /// finds it (the author, 1.6.3, for an action row's preview): a bare name
    /// is the first of that name anywhere in the level; a path
    /// (<c>NPCs &gt; Shower</c>, or with slashes) starts at a node of its
    /// first name and walks down. Null when nothing matches - or when the row
    /// names no level, since the runtime then looks through the whole scene
    /// and could find something else.
    /// </summary>
    private GameObjectViewModel? LevelObjectAt(string levelToken, string target)
    {
        var roots = LevelRoots(levelToken);
        if (roots == null) return null;
        var parts = target.Split(new[] { '>', '/' }, StringSplitOptions.RemoveEmptyEntries)
                          .Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
        if (parts.Length == 0) return null;

        // Case for case, as the game compares object names.
        foreach (var start in FlattenOverlays(roots)
                     .Where(o => string.Equals(o.Name, parts[0], StringComparison.Ordinal)))
        {
            GameObjectViewModel? at = start;
            for (int i = 1; i < parts.Length && at != null; i++)
                at = at.Children.FirstOrDefault(c => string.Equals(c.Name, parts[i], StringComparison.Ordinal));
            if (at != null) return at;
        }
        return null;
    }

    /// <summary>One NPC in a level: where it stands in the tree, the name its
    /// GameObject has, and either the pack's placement of it or, for one of the
    /// game's own, its node.</summary>
    private readonly record struct PlacedNpc(string Path, string Name,
                                             NpcPlacementViewModel? Placement, GameObjectViewModel? GameNpc);

    /// <summary>The name the game gives a placed NPC's GameObject: the
    /// placement's own, or the NPC's key when it has none.</summary>
    private static string NpcObjectName(NpcPlacementViewModel placement)
        => string.IsNullOrWhiteSpace(placement.Name) ? placement.Npc : placement.Name;

    /// <summary>Every NPC in a level, in tree order - the pack's placements and
    /// the game's own; null for a token that names no level of the pack's.</summary>
    private System.Collections.Generic.List<PlacedNpc>? NpcsPlacedIn(string levelToken)
    {
        var roots = LevelRoots(levelToken);
        if (roots == null) return null;
        var found = new System.Collections.Generic.List<PlacedNpc>();
        foreach (var root in roots) CollectNpcs(root, "", found);
        return found;
    }

    private static void CollectNpcs(GameObjectViewModel node, string prefix,
                                    System.Collections.Generic.List<PlacedNpc> into)
    {
        string name = node.Name;
        if (string.IsNullOrWhiteSpace(name)) return;   // unnamed nodes aren't addressable
        string path = string.IsNullOrEmpty(prefix) ? name : prefix + PathSeparator + name;
        if (node.IsGameNpc) into.Add(new PlacedNpc(path, name, null, node));
        foreach (var npc in node.Npcs)
        {
            string npcName = NpcObjectName(npc);
            if (string.IsNullOrWhiteSpace(npcName)) continue;
            string npcPath = path + PathSeparator + npcName;
            into.Add(new PlacedNpc(npcPath, npcName, npc, null));
            // A prop riding on an NPC can hold NPCs of its own.
            foreach (var child in npc.Children) CollectNpcs(child, npcPath, into);
        }
        foreach (var child in node.Children) CollectNpcs(child, path, into);
    }

    /// <summary>
    /// The NPCs placed in a level, for the NPCs category (the author, 1.6.3):
    /// each by the name the game gives its GameObject, which is what the NPC
    /// tab's placements are known by - unless that name is used by anything
    /// else in the level, when it is listed by its path, since the game finds
    /// the first object of a name and it might not be this one.
    /// </summary>
    private System.Collections.Generic.List<string> NpcNamesForLevel(string levelToken)
        => NpcLabelsForLevel(levelToken).Select(n => n.Label).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The entries of <see cref="NpcNamesForLevel"/> that are the
    /// game's own NPCs rather than ones the pack placed.</summary>
    private System.Collections.Generic.HashSet<string> GamesNpcNamesForLevel(string levelToken)
        => new(NpcLabelsForLevel(levelToken).Where(n => n.Games).Select(n => n.Label), StringComparer.Ordinal);

    private System.Collections.Generic.List<(string Label, bool Games)> NpcLabelsForLevel(string levelToken)
    {
        var placed = NpcsPlacedIn(levelToken);
        if (placed == null) return new();
        // Every object of the level by name, once: its GameObjects (the game's
        // NPCs among them) and the pack's placed NPCs.
        var names = FlattenOverlays(LevelRoots(levelToken)!)
            .Select(o => o.Name)
            .Concat(placed.Where(p => p.Placement != null).Select(p => p.Name))
            .GroupBy(n => n, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return placed.Select(p => (names[p.Name] > 1 ? p.Path : p.Name, p.GameNpc != null)).ToList();
    }

    /// <summary>The paths of <see cref="OverlayPathsForLevel"/> that are the
    /// game's own objects - the ones a vanilla extension binds to rather than
    /// creates.</summary>
    private System.Collections.Generic.HashSet<string> GamesOverlayPathsForLevel(string levelToken)
    {
        var games = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        var source = LevelRoots(levelToken);
        if (source == null) return games;
        void Walk(GameObjectViewModel node, string prefix)
        {
            // The same rules as CollectPaths, so the two agree on every path.
            if (string.IsNullOrWhiteSpace(node.Name) || node.IsGameNpc) return;
            string path = string.IsNullOrEmpty(prefix) ? node.Name : prefix + PathSeparator + node.Name;
            if (!node.IsCreated) games.Add(path);
            foreach (var child in node.Children) Walk(child, path);
        }
        foreach (var root in source) Walk(root, "");
        return games;
    }

    /// <summary>The NPC a target names in a level - by name, or by the end of
    /// its path - found case for case as the game finds it.</summary>
    private PlacedNpc? NpcAt(string levelToken, string target)
    {
        var placed = NpcsPlacedIn(levelToken);
        if (placed == null) return null;
        var parts = target.Split(new[] { '>', '/' }, StringSplitOptions.RemoveEmptyEntries)
                          .Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
        if (parts.Length == 0) return null;
        foreach (var p in placed)
        {
            var path = p.Path.Split(new[] { '>' }, StringSplitOptions.RemoveEmptyEntries)
                             .Select(s => s.Trim()).ToArray();
            if (path.Length >= parts.Length &&
                path.Skip(path.Length - parts.Length).SequenceEqual(parts, StringComparer.Ordinal))
                return p;
        }
        return null;
    }

    /// <summary>
    /// One of a level's two pictures, by place token and layer - the pack's own
    /// for a pack place, the game's that comes with ModForge for one of the
    /// game's levels. Null when there is none.
    /// </summary>
    private string? PlaceLayerArt(string token, string layer)
    {
        bool back = string.Equals(layer, NodeActionViewModel.LayerSecondary, StringComparison.OrdinalIgnoreCase);
        const string placePrefix = "place:";
        if (token.StartsWith(placePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var key = token.Substring(placePrefix.Length);
            var place = Places.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
            var sprite = place == null ? "" : back ? place.SecondarySprite : place.BaseSprite;
            return string.IsNullOrWhiteSpace(sprite) ? null : sprite;
        }
        const string vanillaPrefix = "vanilla:";
        string go = token.StartsWith(vanillaPrefix, StringComparison.OrdinalIgnoreCase)
            ? token.Substring(vanillaPrefix.Length) : token;
        var art = VanillaLevelCatalog.FindArt(go, back ? "Secondary.PNG" : "Base.PNG");
        return string.IsNullOrEmpty(art) ? null : art;
    }

    private const string PathSeparator = " > ";

    /// <summary>Depth-first walk emitting one path per GameObject node, parents
    /// before children so the list reads as the tree. NPCs are left to the NPCs
    /// category: the ones placed at a node, and a node that is one of the
    /// game's own, with the parts it is made of (its floor reflection).</summary>
    private static void CollectPaths(GameObjectViewModel node, string prefix,
                                     System.Collections.Generic.List<string> into)
    {
        string name = node.Name;
        if (string.IsNullOrWhiteSpace(name)) return;   // unnamed nodes aren't addressable
        if (node.IsGameNpc) return;
        string path = string.IsNullOrEmpty(prefix) ? name : prefix + PathSeparator + name;
        into.Add(path);
        foreach (var child in node.Children) CollectPaths(child, path, into);
    }

    /// <summary>
    /// Level tokens that actually carry GameObjects — pack places with a
    /// non-empty Overlays tree plus vanilla-extension sources with one. Backs
    /// the Set-Active row's level dropdown so it only offers levels where
    /// picking a target can succeed. Computed fresh per call: the row VMs read
    /// it through a provider whenever their dropdown re-binds, so it can't go
    /// stale between overlay edits the way a cached list would.
    /// </summary>
    private System.Collections.Generic.IEnumerable<NavigatorTargetOption> OverlayLevelOptionTokens()
    {
        var tokens = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var p in Places)
            if (FlattenOverlays(p.GameObjects).Any(o => !string.IsNullOrWhiteSpace(o.Name)))
                tokens.Add(new NavigatorTargetOption("place:" + p.Key, p.Display));
        foreach (var v in VanillaExtensions)
            if (!string.IsNullOrEmpty(v.Source) &&
                FlattenOverlays(v.GameObjects).Any(o => !string.IsNullOrWhiteSpace(o.Name)))
                tokens.Add(new NavigatorTargetOption(v.Source, v.Display));
        return tokens
            .GroupBy(t => t.Token, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(t => t.DisplayLabel, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Level tokens with NPCs placed in them - the NPCs category's
    /// Level list. Fresh per call, like <see cref="OverlayLevelOptionTokens"/>.</summary>
    private System.Collections.Generic.IEnumerable<NavigatorTargetOption> NpcLevelOptionTokens()
    {
        var tokens = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var p in Places)
            if (NpcsPlacedIn("place:" + p.Key) is { Count: > 0 })
                tokens.Add(new NavigatorTargetOption("place:" + p.Key, p.Display));
        foreach (var v in VanillaExtensions)
            if (!string.IsNullOrEmpty(v.Source) && NpcsPlacedIn(v.Source) is { Count: > 0 })
                tokens.Add(new NavigatorTargetOption(v.Source, v.Display));
        return tokens
            .GroupBy(t => t.Token, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(t => t.DisplayLabel, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private ActorViewModel? _selectedActor;
    public ActorViewModel? SelectedActor
    {
        get => _selectedActor;
        set { _selectedActor = value; OnPropertyChanged(); }
    }

    private PackVariableViewModel? _selectedVariable;
    public PackVariableViewModel? SelectedVariable
    {
        get => _selectedVariable;
        set
        {
            if (ReferenceEquals(_selectedVariable, value)) return;
            // Leaving a variable commits whatever was typed into its Name box.
            CommitPendingRenames();
            _selectedVariable = value;
            WatchRename(value);
            OnPropertyChanged();
            RefreshVariableUses();
        }
    }

    /// <summary>
    /// Where the selected variable is used - what sets it, what reads it,
    /// what shows it in its words - each a place the editor can go to (the
    /// author, 1.8.0: "the question every rename and delete raises"). Read
    /// again when a variable is picked, when the tab is opened and after a
    /// rename, so it is never more than one tab change behind the pack.
    /// </summary>
    public IReadOnlyList<VariableUseRow> SelectedVariableUses { get; private set; } = Array.Empty<VariableUseRow>();

    /// <summary>For the EX rail (1.8.0): the characters this pack makes - the
    /// game's own are listed on the tab too, but are not the pack's.</summary>
    public int OwnCharacterCount => Characters.Count(c => !c.Model.IsVanillaCharacter && !c.IsPlayer);

    /// <summary>For the EX rail: the pack's places and the game's it extends.</summary>
    public int PlaceCount => Places.Count + VanillaExtensions.Count;

    public void RefreshVariableUses()
    {
        SelectedVariableUses = _selectedVariable == null
            ? Array.Empty<VariableUseRow>()
            : Services.VariableRenamer.Uses(Pack, _selectedVariable.Name)
                      .Select(u => new VariableUseRow(u)).ToList();
        OnPropertyChanged(nameof(SelectedVariableUses));
        OnPropertyChanged(nameof(SelectedVariableUsesHeading));
    }

    /// <summary>The panel's heading, with how many places.</summary>
    public string SelectedVariableUsesHeading
        => Loc.P("variables.uses.heading", SelectedVariableUses.Count);

    /// <summary>
    /// Move the outfit selection, watching the outfit's name as it goes.
    /// <para/>
    /// Both, always, in one place. Selecting a CHARACTER moves the outfit
    /// selection too (a stale outfit would leave the sprite editor showing
    /// somebody else's art), and it did that by assigning the field directly;
    /// the rename snapshot of the time went on naming the previous character's
    /// outfit and the next commit repointed every node that switched into
    /// <c>Adrian_bust</c> at <c>Anna_Bust</c>. Names are remembered per outfit
    /// now, which cannot mix two up - but the outfit still has to be watched.
    /// </summary>
    private void TrackOutfit(OutfitViewModel? value)
    {
        _selectedOutfit = value;
        WatchRename(value);
        MarkPicked();
    }

    private CharacterViewModel? _pickedCharacter;
    private OutfitViewModel? _pickedOutfit;

    /// <summary>The character and outfit chosen are outlined together in the list (2.0.0, Arco: "selecting the main
    /// character record also shows the default outfit as selected ... Selecting another outfit inside the character
    /// should also show the main character record as selected").</summary>
    private void MarkPicked()
    {
        var outfit = _selectedOutfit != null && _selectedCharacter?.Outfits.Contains(_selectedOutfit) == true ? _selectedOutfit : null;
        if (!ReferenceEquals(_pickedCharacter, _selectedCharacter) && _pickedCharacter != null) _pickedCharacter.IsPicked = false;
        if (!ReferenceEquals(_pickedOutfit, outfit) && _pickedOutfit != null) _pickedOutfit.IsPicked = false;
        _pickedCharacter = _selectedCharacter;
        _pickedOutfit = outfit;
        if (_pickedCharacter != null) _pickedCharacter.IsPicked = true;
        if (_pickedOutfit != null) _pickedOutfit.IsPicked = true;
    }

    /// <summary>A character's own row picked in the list: it stands for the bust they enter in (2.0.0, Arco: "They're
    /// virtually the same thing"), so that is the outfit shown - also when another of theirs was showing.</summary>
    public void PickCharacterRow(CharacterViewModel character)
    {
        SelectedCharacter = character;
        var enters = TheBustTheyEnterIn(character);
        if (enters != null && !ReferenceEquals(_selectedOutfit, enters)) SelectedOutfit = enters;
    }

    // ── Renames that follow ───────────────────────────────────────────────
    //
    // Every record the pack refers to by name - a character, an outfit, a
    // face, a variable, a place, a dialogue, a scene, an NPC, a music track, a
    // sound, a quest and its tasks, an object in a level - is renamed in its
    // own box, and the rest of the pack follows when the author is done with
    // it. See RenameTracker for why "done" and not "on every keystroke".

    private RenameTracker? _renames;
    private RenameTracker Renames => _renames ??= new RenameTracker(RenameRuleFor);

    /// <summary>
    /// Remember a record's name, so that renaming it is followed. Called when
    /// a record is selected, and by the window when one of a record's boxes
    /// takes the keyboard - which covers the records nothing selects, like a
    /// face in a character's list or an object in a place's tree.
    /// </summary>
    public void WatchRename(object? record) => Renames.Watch(record);

    /// <summary>
    /// Commit every rename somebody has typed but not yet left.
    /// <para/>
    /// The commit points: leaving the box or pressing Enter in it (the window
    /// calls this), selecting something else, switching tabs or languages,
    /// saving. Typing stays free-form and references never reach disk
    /// dangling.
    /// </summary>
    public void CommitPendingRenames()
    {
        Renames.Commit(FollowRename);
        Renames.Prune(SelectedRecords());
    }

    /// <summary>What is selected on every tab: still watched after a commit,
    /// since a button can rename it without anybody typing.</summary>
    private IEnumerable<object?> SelectedRecords() => new object?[]
    {
        _selectedCharacter, _selectedOutfit, _selectedVariable, _selectedPlace, _selectedDialogue,
        _selectedScene, _selectedNpc, _selectedMusic, _selectedSfx, _selectedQuest,
    };

    /// <summary>
    /// How a kind of record is renamed: the name the pack knows it by, whether
    /// it still exists, whose name it would clash with, and what follows it.
    /// Null for anything nothing refers to by name.
    /// </summary>
    private RenameTracker.Rule? RenameRuleFor(object record)
    {
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        int Refs(Services.RefKind kind, string from, string to) => Services.ReferenceRenamer.Rename(Pack, kind, from, to);

        switch (record)
        {
            case CharacterViewModel c:
                return new RenameTracker.Rule
                {
                    // The key - what a dialogue node names its speaker by.
                    Read = () => c.Key,
                    Alive = () => Characters.Contains(c),
                    Collides = to => Characters.Any(o => o != c && Same(o.Key, to)),
                    Follow = (from, to) => Refs(Services.RefKind.Character, from, to),
                    Restate = k => c.Model.Key = k,
                };

            case OutfitViewModel o:
                return new RenameTracker.Rule
                {
                    // The GameObject name - what a node switches a character
                    // into, and what an action aims at a bust by.
                    Read = () => o.GameObjectName,
                    Alive = () => Characters.Any(c => c.Outfits.Contains(o)),
                    Collides = to => Characters.SelectMany(c => c.Outfits).Any(x => x != o && Same(x.GameObjectName, to)),
                    Follow = (from, to) =>
                    {
                        int n = Refs(Services.RefKind.Outfit, from, to);
                        // The cascade rewrites a character's defaultOutfit in
                        // the model, behind the view model, so the "= default"
                        // buttons have to be told the renamed outfit is still
                        // the one they copy from.
                        foreach (var c in Characters) c.RefreshOutfitDefaults();
                        return n;
                    },
                };

            case ActorExpressionViewModel e:
            {
                // A face's key, which a line asks for by - only the lines of
                // the character it belongs to.
                CharacterViewModel? Owner() => Characters.FirstOrDefault(c => c.Expressions.Contains(e));
                return new RenameTracker.Rule
                {
                    Read = () => e.Key,
                    Alive = () => Owner() != null,
                    Collides = to => Owner()?.Expressions.Any(x => x != e && Same(x.Key, to)) == true,
                    Follow = (from, to) => Owner() is { } owner
                        ? Services.ReferenceRenamer.RenameExpression(Pack, owner.Key, from, to)
                        : 0,
                };
            }

            case PackVariableViewModel v:
                return new RenameTracker.Rule
                {
                    Read = () => v.Name,
                    Alive = () => Variables.Contains(v),
                    Collides = to => Variables.Any(x => x != v && x.Name == to),
                    Follow = (from, to) =>
                    {
                        int moved = Services.VariableRenamer.RenameReferences(Pack, from, to);
                        RefreshVariableUses();
                        return moved;
                    },
                };

            case PlaceViewModel p:
                return new RenameTracker.Rule
                {
                    Read = () => p.Key,
                    Alive = () => Places.Contains(p),
                    Collides = to => Places.Any(x => x != p && Same(x.Key, to)),
                    Follow = (from, to) => Refs(Services.RefKind.Place, from, to),
                    // Buttons that travel to a place are filed under it. Its
                    // GameObject's name goes back with it while the two are one.
                    Restate = p.RestateKey,
                };

            case DialogueViewModel d when !d.IsVanillaBased:
                return new RenameTracker.Rule
                {
                    Read = () => d.Key,
                    Alive = () => Dialogues.Contains(d),
                    Collides = to => Dialogues.Any(x => x != d && Same(x.Key, to)),
                    Follow = (from, to) => Refs(Services.RefKind.Dialogue, from, to),
                    // Its lines are filed under it.
                    Restate = k => d.Model.Key = k,
                };

            case SceneViewModel sc:
                return new RenameTracker.Rule
                {
                    Read = () => sc.Key,
                    Alive = () => Scenes.Contains(sc),
                    Collides = to => Scenes.Any(x => x != sc && Same(x.Key, to)),
                    Follow = (from, to) => Refs(Services.RefKind.Scene, from, to),
                };

            case NpcViewModel npc:
                return new RenameTracker.Rule
                {
                    Read = () => npc.Key,
                    Alive = () => Npcs.Contains(npc),
                    Collides = to => Npcs.Any(x => x != npc && Same(x.Key, to)),
                    Follow = (from, to) => Refs(Services.RefKind.Npc, from, to),
                };

            case MusicViewModel m:
                return new RenameTracker.Rule
                {
                    Read = () => m.Key,
                    Alive = () => Music.Contains(m),
                    Collides = to => Music.Any(x => x != m && Same(x.Key, to)),
                    // One that changes the game's is switched to by no name: a row that names the same is the game's track.
                    Follow = (from, to) => m.ChangesGame ? 0 : Refs(Services.RefKind.Music, from, to),
                };

            case EffectViewModel fx:
                return new RenameTracker.Rule
                {
                    Read = () => fx.Key,
                    Alive = () => Effects.Contains(fx),
                    Collides = to => Effects.Any(x => x != fx && Same(x.Key, to)),
                    Follow = (from, to) => Refs(Services.RefKind.Effect, from, to),
                };

            case WallpaperViewModel wall:
                return new RenameTracker.Rule
                {
                    Read = () => wall.Key,
                    Alive = () => Wallpapers.Contains(wall),
                    Collides = to => Wallpapers.Any(x => x != wall && Same(x.Key, to)),
                    Follow = (from, to) => Refs(Services.RefKind.Wallpaper, from, to),
                };

            case ActionSetViewModel set:
                return new RenameTracker.Rule
                {
                    Read = () => set.Key,
                    Alive = () => ActionSets.Contains(set),
                    Collides = to => ActionSets.Any(x => x != set && Same(x.Key, to)),
                    Follow = (from, to) =>
                    {
                        int moved = Refs(Services.RefKind.ActionSet, from, to);
                        OnPropertyChanged(nameof(ActionSetKeyOptions));
                        return moved;
                    },
                    // The words on its black screens are filed under it.
                    Restate = k => set.Model.Key = k,
                };

            case SfxViewModel sfx:
                return new RenameTracker.Rule
                {
                    Read = () => sfx.Key,
                    Alive = () => Sfx.Contains(sfx),
                    Collides = to => Sfx.Any(x => x != sfx && Same(x.Key, to)),
                    // One that changes the game's is played by no name: a row that names the same is the game's sound.
                    Follow = (from, to) => sfx.ChangesGame ? 0 : Refs(Services.RefKind.Sfx, from, to),
                };

            case QuestViewModel q when !q.IsVanillaExtension:
                return new RenameTracker.Rule
                {
                    // Rows naming a quest already follow its key as it moves
                    // (MakeQuestVm); what is left for here is its translations.
                    Read = () => q.Key,
                    Alive = () => Quests.Contains(q),
                    Collides = to => Quests.Any(x => x != q && Same(x.Key, to)),
                    Follow = (from, to) => Refs(Services.RefKind.Quest, from, to),
                    Restate = k => q.Model.Key = k,
                };

            case QuestTaskViewModel t:
                return new RenameTracker.Rule
                {
                    // The same: rows follow a task's key as it moves.
                    Read = () => t.Key,
                    Alive = () => Quests.Contains(t.Quest) && t.Quest.TaskRows.Contains(t),
                    Collides = to => t.Quest.AllTaskKeys.Count(k => k == to) > 1,
                    Follow = (from, to) => t.Quest.IsVanillaExtension
                        ? Services.ReferenceRenamer.RenameQuestTask(Pack, t.Quest.Source, from, to, vanilla: true)
                        : Services.ReferenceRenamer.RenameQuestTask(Pack, t.Quest.Key, from, to),
                    Restate = k => t.Model.Key = k,
                };

            case GameObjectViewModel g:
                return new RenameTracker.Rule
                {
                    // An object in a level, which rows aim at by its name or a
                    // path through it. Names may repeat, so nothing clashes.
                    Read = () => g.Name,
                    Alive = () => InALevel(g.Model),
                    Follow = (from, to) => Services.ReferenceRenamer.RenameLevelObject(Pack, g.Model, from, to),
                };

            case NpcPlacementViewModel placed:
                return new RenameTracker.Rule
                {
                    // An NPC placed in a level, named by the placement - or
                    // after the NPC, when it has no name of its own.
                    Read = () => string.IsNullOrWhiteSpace(placed.Name) ? placed.Npc : placed.Name,
                    Alive = () => InALevel(placed.Model),
                    Follow = (from, to) => Services.ReferenceRenamer.RenameLevelObject(Pack, placed.Model, from, to),
                };
        }
        return null;
    }

    /// <summary>Whether an object or a placement is still in one of the
    /// pack's levels.</summary>
    private bool InALevel(object model)
    {
        bool In(IEnumerable<GameObjectDef>? nodes)
        {
            if (nodes == null) return false;
            foreach (var node in nodes)
            {
                if (ReferenceEquals(node, model)) return true;
                foreach (var placement in node.Npcs)
                    if (ReferenceEquals(placement, model) || In(placement.Children)) return true;
                if (In(node.Children)) return true;
            }
            return false;
        }
        return Pack.Places.Any(p => In(p.GameObjects)) || Pack.VanillaExtensions.Any(v => In(v.GameObjects));
    }

    /// <summary>
    /// Follow one rename: the references, the pack's translations, and a word
    /// to the author - rewriting parts of the pack somebody is not looking at
    /// should never be silent.
    /// </summary>
    private void FollowRename(object record, RenameTracker.Rule rule, string from, string to)
    {
        // What the translations file under, as the pack was and as it is.
        var before = TextKeysAt(rule, from, to);

        int refs = rule.Follow(from, to);

        if (before != null)
        {
            Dictionary<(object, string), string> after;
            using (OwnWords()) after = Services.Translation.TextKeyMoves.KeysOf(Pack);
            _textKeyMoves.Record(before, after);
        }

        if (refs == 0) return;
        RefreshConditionAndActionRows();
        LastRenameSummary = Loc.P("rename.fromTo", refs, "from", from, "to", to);
        Notify(LastRenameSummary);
    }

    /// <summary>
    /// The keys the pack's texts are filed under with the record still called
    /// <paramref name="from"/> - or null when there is nothing to keep in step:
    /// the record files nothing, or the pack has no translations.
    /// </summary>
    private Dictionary<(object, string), string>? TextKeysAt(RenameTracker.Rule rule, string from, string to)
    {
        if (rule.Restate == null || !HasTranslations()) return null;
        rule.Restate(from);
        try
        {
            using (OwnWords()) return Services.Translation.TextKeyMoves.KeysOf(Pack);
        }
        finally { rule.Restate(to); }
    }

    private SceneViewModel? _selectedScene;
    public SceneViewModel? SelectedScene
    {
        get => _selectedScene;
        set
        {
            if (!ReferenceEquals(_selectedScene, value)) CommitPendingRenames();
            _selectedScene = value;
            WatchRename(value);
            // The Sound and Effect boxes' lists made for this one BEFORE the panel shows it (as GameSceneChoices).
            WatchSceneShow(value);
            RebuildSceneShowOptions();
            OnPropertyChanged();
        }
    }

    private NpcViewModel? _selectedNpc;
    public NpcViewModel? SelectedNpc
    {
        get => _selectedNpc;
        set
        {
            if (!ReferenceEquals(_selectedNpc, value)) CommitPendingRenames();
            _selectedNpc = value;
            WatchRename(value);
            if (value != null) GamePeople.Selected = null;
            OnPropertyChanged();
        }
    }

    /// <summary>The people the game puts in its rooms, under the pack's NPCs on the NPCs tab (2.0.0).</summary>
    public GamePersonList GamePeople { get; }

    /// <summary>One of the game's people in its room, on the Places tab: the room is one of the pack's vanilla places from then
    /// on, and the person is picked in it.</summary>
    internal void OpenGamePerson(GamePersonRow row)
    {
        string source = "vanilla:" + row.Game.Level;
        var room = VanillaExtensions.FirstOrDefault(v => string.Equals(v.Source, source, StringComparison.OrdinalIgnoreCase));
        SelectedTabIndex = MainTab.Places;
        if (room == null) AddVanillaExtension(source);
        else SelectedVanillaExtension = room;
        if (SelectedVanillaExtension is { } open && GamePersonList.Find(open.GameObjects, row.Game.Path) is { } person) PickInPreview(person);
    }

    /// <summary>NPC entries for the Places placement picker (editable combo). Includes token and display label
    /// so when an NPC's DisplayName changes, the dropdown immediately reflects it.</summary>
    public ObservableCollection<NavigatorTargetOption> NpcKeyOptions { get; } = new();

    private EffectViewModel? _selectedEffect;
    public EffectViewModel? SelectedEffect
    {
        get => _selectedEffect;
        set
        {
            if (_selectedEffect != null) _selectedEffect.PropertyChanged -= SelectedEffectChanged;
            _selectedEffect = value;
            if (value != null) value.PropertyChanged += SelectedEffectChanged;
            GameEffects.Follow(value);
            EffectPartners.Refresh(value);
            OnPropertyChanged();
        }
    }

    /// <summary>The effects the picked one plays together with (2.0.0).</summary>
    public EffectPartners EffectPartners { get; }

    /// <summary>The game's own effects, under the pack's on the FX tab (2.0.0).</summary>
    public GameEffectList GameEffects { get; }

    /// <summary>The effect picked turned into one that changes the game's, or back, or was renamed: the lists that say so.</summary>
    private void SelectedEffectChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName)) EffectListChanged();
        else if (e.PropertyName == nameof(EffectViewModel.Display)) ShowGameEffects();
    }

    /// <summary>The game's effects read again, once the tab has been opened: the first look reads their descriptions.</summary>
    private void ShowGameEffects()
    {
        if (SelectedTabIndex == MainTab.Fx || GameEffects.Rows.Count > 0) GameEffects.Refresh();
    }

    /// <summary>An effect of the pack's that changes one of the game's, as the card's button makes it.</summary>
    internal void ChangeGameEffect(GameEffectRow row)
    {
        AddEffectOf(new EffectDef { Key = $"effect{Pack.Effects.Count + 1}", Template = row.TemplateId, ChangesGame = true }, row.NameAndPlace);
    }

    /// <summary>The pack's effects by key, for the Play effect and Stop effect actions. Not those that change the game's: the
    /// game plays them.</summary>
    public IReadOnlyList<string> EffectKeyOptions => Effects.Where(e => !e.ChangesGame).Select(e => e.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The pack's effects came or went or were renamed: the lists that offer them follow.</summary>
    private void EffectListChanged()
    {
        EffectPartners.Refresh(SelectedEffect);
        OnPropertyChanged(nameof(EffectKeyOptions));
        RebuildSceneShowOptions();
        ShowGameEffects();
    }

    private WallpaperViewModel? _selectedWallpaper;
    public WallpaperViewModel? SelectedWallpaper
    {
        get => _selectedWallpaper;
        set
        {
            if (_selectedWallpaper != null) _selectedWallpaper.PropertyChanged -= SelectedWallpaperChanged;
            _selectedWallpaper = value;
            if (value != null) value.PropertyChanged += SelectedWallpaperChanged;
            GameWallpapers.Follow(value);
            OnPropertyChanged();
        }
    }

    /// <summary>The game's own wallpapers, under the pack's on the Wallpapers tab (2.0.0).</summary>
    public GameWallpaperList GameWallpapers { get; }

    /// <summary>The picked one was renamed, or no longer changes the game's: the game's list says so.</summary>
    private void SelectedWallpaperChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(WallpaperViewModel.Display)) ShowGameWallpapers();
    }

    /// <summary>The PC's wallpapers for the Select PC wallpaper action and its condition (2.0.0): the pack's own by key,
    /// then the game's by the name their objects have. One of the pack's that changes the game's is the game's.</summary>
    public ObservableCollection<NavigatorTargetOption> WallpaperOptions { get; } = new();

    public System.ComponentModel.ICollectionView WallpaperOptionsGrouped
        => _wallpaperOptionsGrouped ??= GroupUnder(WallpaperOptions,
            o => o is NavigatorTargetOption w && Shared.ChosenWallpaper.GamesOwnPlace(w.Token) >= 0
                 ? Loc.T("common.group.gamesOwn") : Loc.T("common.group.thisPack"), sortHeadings: false);
    private System.ComponentModel.ICollectionView? _wallpaperOptionsGrouped;

    /// <summary>In place, never cleared: see <see cref="SyncOptions"/>.</summary>
    private void RebuildWallpaperOptions()
        => SyncOptions(WallpaperOptions, WallpaperNames.All(Pack).Select(w => new NavigatorTargetOption(w.Key, w.Name, w.Name)).ToList());

    private void WatchWallpapers(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        foreach (WallpaperViewModel gone in e.OldItems ?? Array.Empty<WallpaperViewModel>()) gone.PropertyChanged -= WallpaperNamed;
        foreach (WallpaperViewModel made in e.NewItems ?? Array.Empty<WallpaperViewModel>()) made.PropertyChanged += WallpaperNamed;
        RebuildWallpaperOptions();
    }

    private void WallpaperNamed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(WallpaperViewModel.Display)) RebuildWallpaperOptions();
    }

    /// <summary>The packs this editor has opened, by id, for a condition that names another pack (2.0.0). Read once: each
    /// is a file to open, on a drive that may be slow to answer.</summary>
    public IReadOnlyList<string> KnownPackIds
        => _knownPackIds ??= RecentPacks.Where(p => p.Exists).Select(p => p.Name).Where(n => n != Pack.PackId)
                                        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    private IReadOnlyList<string>? _knownPackIds;

    private void ShowGameWallpapers()
    {
        if (SelectedTabIndex == MainTab.Wallpapers || GameWallpapers.Rows.Count > 0) GameWallpapers.Refresh();
    }

    /// <summary>A wallpaper of the pack's that changes one of the game's, as the card's button makes it.</summary>
    internal void ChangeGameWallpaper(GameWallpaperRow row)
        => AddWallpaperOf(new WallpaperDef { Key = $"wallpaper{Pack.Wallpapers.Count + 1}", Changes = row.Id }, row.Name);

    /// <summary>A copy of one that changes the game's, in a pack that changes that one already: a wallpaper of its own.</summary>
    private void PlaceNewWallpaper(WallpaperViewModel vm)
    {
        if (vm.Changes is { } changes && Pack.Wallpapers.Any(w => w != vm.Model && w.Changes == changes)) vm.LetGoOfTheGames();
        WallpaperTree.PlaceNew(vm);
        ShowGameWallpapers();
    }

    private MusicViewModel? _selectedMusic;
    public MusicViewModel? SelectedMusic
    {
        get => _selectedMusic;
        set
        {
            if (!ReferenceEquals(_selectedMusic, value)) CommitPendingRenames();
            bool changed = !ReferenceEquals(_selectedMusic, value);
            _selectedMusic = value;
            WatchRename(value);
            GameTracks.Follow(value);
            OnPropertyChanged();
            if (changed) RebuildMusicEditor();
            if (changed) RefreshMusicUses();
        }
    }

    private SfxViewModel? _selectedSfx;
    public SfxViewModel? SelectedSfx
    {
        get => _selectedSfx;
        set
        {
            if (!ReferenceEquals(_selectedSfx, value)) CommitPendingRenames();
            bool changed = !ReferenceEquals(_selectedSfx, value);
            _selectedSfx = value;
            WatchRename(value);
            GameSounds.Follow(value);
            OnPropertyChanged();
            if (changed)
            {
                RebuildSfxEditor();
                LastSfxVariant = "";
            }
        }
    }

    /// <summary>The game's own recordings, under the pack's on the SFX tab (2.0.0).</summary>
    public GameSoundList GameSounds { get; }

    private void ShowGameSounds()
    {
        if (SelectedTabIndex == MainTab.Sfx || GameSounds.Rows.Count > 0) GameSounds.Refresh();
    }

    /// <summary>A sound of the pack's that changes one of the game's, as the card's button makes it.</summary>
    internal void ChangeGameSound(GameSoundRow row)
        => AddSfxOf(new SfxDef { Key = $"sfx{Pack.Sfx.Count + 1}", Changes = row.Id }, row.Name);

    /// <summary>A copy of one that changes the game's, in a pack that changes that one already: a sound of its own.</summary>
    private void PlaceNewSfx(SfxViewModel vm)
    {
        if (vm.Model.Changes is { } changes && Pack.Sfx.Any(s => s != vm.Model && s.Changes == changes)) vm.LetGoOfTheGames();
        SfxTree.PlaceNew(vm);
        RebuildSfxKeyOptions();
        ShowGameSounds();
    }

    private RelayCommand? _playGameSound;

    /// <summary>The record's button beside its own Play: what the game has, to hear the change against.</summary>
    public RelayCommand PlayGameSoundCommand => _playGameSound ??= new RelayCommand(
        _ => PlayGameSound(SelectedSfx?.Model.Changes, null, null), _ => VanillaSounds.PreviewOf(SelectedSfx?.Model.Changes) != null);

    /// <summary>One of the game's recordings from the editor's copy, as loud as the game plays one, or changed as a pack
    /// changes it.</summary>
    private void PlayGameSound(string? name, float? volume, float? pitch)
    {
        if (VanillaSounds.PreviewOf(name) is not { } copy) return;
        _startingTrack = null;
        float gain = GameLoudness.Sfx(volume);
        if (pitch is not { } p) { _sfxPreview.Play(copy, gain); return; }
        var sound = Services.Audio.AudioData.Load(copy);
        _sfxPreview.Play(new Services.Audio.AudioData(sound.Channels.Select(c => Shared.SoundChange.Make(c, 1, 1f, p)).ToArray(), sound.SampleRate), gain);
    }

    private QuestViewModel? _selectedQuest;
    public QuestViewModel? SelectedQuest
    {
        get => _selectedQuest;
        set
        {
            if (!ReferenceEquals(_selectedQuest, value)) CommitPendingRenames();
            _selectedQuest = value;
            WatchRename(value);
            OnPropertyChanged();
            RemoveQuestCommand?.Raise();
        }
    }

    /// <summary>
    /// The pack's entries about the game's own quests, listed apart from the
    /// pack's quests - the way the Places and Dialogues tabs list what they
    /// change of the game's.
    /// <para/>
    /// Kept separate because they are a different kind of thing: a quest of the
    /// pack's is one it wrote and can name, group and rename, while these are
    /// the game's, named by the game. Folders mean nothing to them. Still in
    /// <see cref="Quests"/> as well, which stays the whole list - key checks,
    /// validation and saving all want every entry.
    /// </summary>
    public ObservableCollection<QuestViewModel> VanillaQuestEntries { get; } = new();

    /// <summary>Rebuild the vanilla list from the whole one.</summary>
    public void RefreshVanillaQuests()
    {
        var wanted = Quests.Where(q => q.ShowsVanillaPanel).ToList();
        VanillaQuestEntries.Clear();
        foreach (var q in wanted) VanillaQuestEntries.Add(q);
    }

    private QuestViewModel? _selectedVanillaQuest;

    /// <summary>The entry picked in the vanilla list. Shares the detail pane
    /// with the tree, which lets go of its row so coming back to a quest of the
    /// pack's is a real change rather than a click on a row the control still
    /// thinks is selected.</summary>
    public QuestViewModel? SelectedVanillaQuest
    {
        get => _selectedVanillaQuest;
        set
        {
            _selectedVanillaQuest = value;
            OnPropertyChanged();
            if (value != null)
            {
                SelectedQuest = value;
                QuestTree.Deselect();
            }
            RemoveVanillaQuestCommand?.Raise();
        }
    }

    /// <summary>A quest of the pack's picked in the tree: the pane follows, and
    /// the vanilla list lets go.</summary>
    private void QuestPickedInTree(QuestViewModel quest)
    {
        SelectedQuest = quest;
        if (_selectedVanillaQuest != null)
        {
            _selectedVanillaQuest = null;
            OnPropertyChanged(nameof(SelectedVanillaQuest));
        }
    }

    /// <summary>Where a new, duplicated or pasted entry goes: an entry about
    /// one of the game's quests to the vanilla list, a quest of the pack's to
    /// the tree.</summary>
    private void ShowNewQuest(QuestViewModel vm)
    {
        if (vm.ShowsVanillaPanel)
        {
            RefreshVanillaQuests();
            SelectedVanillaQuest = vm;
        }
        else QuestTree.PlaceNew(vm);
    }

    private UpdateRuleViewModel? _selectedIntegrationRule;
    public UpdateRuleViewModel? SelectedIntegrationRule
    {
        get => _selectedIntegrationRule;
        set
        {
            _selectedIntegrationRule = value;
            // One record is open on the tab, a rule or a set of actions: picking either lets go of the other.
            if (value != null && _selectedActionSet != null)
            {
                _selectedActionSet = null;
                OnPropertyChanged(nameof(SelectedActionSet));
                ActionSetTree?.Deselect();
            }
            OnPropertyChanged();
            // Same GO-path + variable/list autocomplete refresh as for dialogue nodes.
            RebuildGameObjectNameOptions();
            RebuildVariableNameOptions();
        }
    }

    private ActionSetViewModel? _selectedActionSet;
    public ActionSetViewModel? SelectedActionSet
    {
        get => _selectedActionSet;
        set
        {
            if (!ReferenceEquals(_selectedActionSet, value)) CommitPendingRenames();
            _selectedActionSet = value;
            WatchRename(value);
            if (value != null && _selectedIntegrationRule != null)
            {
                _selectedIntegrationRule = null;
                OnPropertyChanged(nameof(SelectedIntegrationRule));
                IntegrationTree?.Deselect();
            }
            OnPropertyChanged();
            // The rows' lists, as for a rule's.
            RebuildGameObjectNameOptions();
            RebuildVariableNameOptions();
        }
    }

    /// <summary>The pack's sets of actions by key, for the action that runs one.</summary>
    public IReadOnlyList<string> ActionSetKeyOptions => ActionSets.Select(s => s.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// The tutorial list, grouped by the part of the editor each one teaches.
    /// <para/>
    /// A view rather than a second collection: it groups the same items the
    /// list already holds, so refreshing completion does not have to rebuild
    /// anything. The catalog keeps groups contiguous and in ladder order, and
    /// the view preserves that order rather than sorting, so the sequence an
    /// author sees is the one the catalog states.
    /// </summary>
    public System.ComponentModel.ICollectionView TutorialsView
    {
        get
        {
            // Built fresh every time, because Tutorials is itself rebuilt every
            // time: it joins the catalog against saved progress, so the list
            // that carries the ticks is a new list after each finish. A cached
            // view would be a view over the snapshot taken when the tab first
            // opened, and no tutorial would ever appear to complete.
            var view = new System.Windows.Data.CollectionViewSource { Source = Tutorials }.View;
            view.GroupDescriptions.Add(
                new System.Windows.Data.PropertyGroupDescription(nameof(TutorialListItem.Group)));
            // The ModForge tab's one search (1.10.0) narrows the tutorials as it does the guide.
            if (IsDocSearchActive)
                view.Filter = o => o is TutorialListItem item && TutorialMatches(item.Def, _docQuery.Trim());
            return view;
        }
    }

    /// <summary>A tutorial the search finds: by its title, its summary or any of its steps.</summary>
    private static bool TutorialMatches(SMSModForge.Tutorials.TutorialDef t, string query)
        => Documentation.DocSearch.Matches(t.Title, query) || Documentation.DocSearch.Matches(t.Summary, query) ||
           t.Steps.Any(s => StepMatches(s, query));

    private static bool StepMatches(SMSModForge.Tutorials.TutorialStep s, string query)
        => Documentation.DocSearch.Matches(s.Title, query) || Documentation.DocSearch.Matches(s.Body, query) ||
           Documentation.DocSearch.Matches(s.More, query);

    /// <summary>One step a search found, to start its tutorial right there.</summary>
    public sealed record TutorialStepHit(SMSModForge.Tutorials.TutorialDef Def, int Index)
    {
        public string Tutorial => Def.Title;
        public string Step => Loc.F("tutorials.search.step", "number", Index + 1, "title", Def.Steps[Index].Title);
    }

    /// <summary>The steps the search found, in the ladder's order: three of a tutorial at most, so one that
    /// is all about the word does not hide the others, and a dozen in all (more is a word too common to help).</summary>
    public IReadOnlyList<TutorialStepHit> TutorialStepHits
    {
        get
        {
            if (!IsDocSearchActive) return Array.Empty<TutorialStepHit>();
            string q = _docQuery.Trim();
            return SMSModForge.Tutorials.TutorialCatalog.All
                .Where(t => t.IsOnLadder)
                .SelectMany(t => t.Steps.Select((s, i) => (t, s, i)).Where(x => StepMatches(x.s, q)).Take(3))
                .Take(12)
                .Select(x => new TutorialStepHit(x.t, x.i))
                .ToList();
        }
    }

    /// <summary>The search found steps: they are listed above the tutorials.</summary>
    public bool HasTutorialStepHits => TutorialStepHits.Count > 0;

    /// <summary>The search found no tutorial at all.</summary>
    public bool HasNoTutorialResults => IsDocSearchActive && !SMSModForge.Tutorials.TutorialCatalog.All.Any(t => t.IsOnLadder && TutorialMatches(t, _docQuery.Trim()));

    /// <summary>Starts a tutorial at a step the search found (parameter: the hit).</summary>
    public RelayCommand StartTutorialAtCommand => _startTutorialAt ??= new RelayCommand(p =>
    {
        if (p is TutorialStepHit hit) TutorialRunner.Start(hit.Def, hit.Index);
    });
    private RelayCommand? _startTutorialAt;

    public ObservableCollection<ValidationIssue> Issues { get; } = new();

    // ── Commands

    public RelayCommand NewPackCommand { get; }
    public RelayCommand OpenPackCommand { get; }
    public RelayCommand SavePackCommand { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand RedoCommand { get; }
    public RelayCommand SavePackAsCommand { get; }

    /// <summary>
    /// File > Export pack… — zips the loose pack folder into a single
    /// <c>.smspack</c> file the runtime plugin reads. Requires the pack
    /// to be saved to disk first (the exporter walks the on-disk folder).
    /// </summary>
    public RelayCommand ExportPackCommand { get; }
    public RelayCommand ExportPackAsCommand { get; }

    /// <summary>Package the pack for players. See <see cref="PublishPack"/>.</summary>
    public RelayCommand PublishPackCommand { get; }

    /// <summary>
    /// The pack's folder, in File Explorer (the author, 1.7.0) - where its art,
    /// sounds and translations are, and where a file has to be to ship. Only
    /// once the pack has a folder: a new one gets it when it is saved.
    /// </summary>
    public RelayCommand OpenPackFolderCommand { get; }

    /// <summary>
    /// What opens a folder for the author: File Explorer. A test puts its own
    /// here to see which folder was asked for; under TestMode the default does
    /// nothing, since a window opening on the desktop of whoever runs the
    /// suite is the failure CLAUDE.md describes.
    /// </summary>
    internal static Action<string> FolderOpener = folder =>
    {
        if (Services.TestMode.Active) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + folder + "\"",
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
            // Not being shown the folder is a smaller problem than a dialog
            // about not being shown the folder.
        }
    };

    private void OpenPackFolder()
    {
        string? root = PackRoot;
        if (root != null && Directory.Exists(root)) FolderOpener(root);
    }
    public RelayCommand AddCharacterCommand { get; }
    public RelayCommand AddVoiceCharacterCommand { get; }
    public RelayCommand AddVanillaOutfitCommand { get; }
    public RelayCommand AddCharacterExpressionCommand { get; }

    /// <summary>Put one of the game's characters back the way the game has
    /// them, whole.</summary>
    public RelayCommand ResetCharacterCommand { get; }

    /// <summary>Put a borrowed character's dialogue key back to the one the
    /// editor derives, carrying every line that names them along with it.</summary>
    public RelayCommand ResetCharacterKeyCommand { get; }

    /// <summary>
    /// The one difference on a borrowed character that could not be migrated:
    /// every dialogue node in the pack names the character by this key, so
    /// changing it in place would have silenced all of them.
    /// <para/>
    /// A rename rather than an assignment, so the lines come too. Nothing is
    /// asked first because nothing is lost — unlike the whole-character reset,
    /// this moves work rather than throwing it away.
    /// </summary>
    private void ResetCharacterKey()
    {
        var character = SelectedCharacter;
        if (character?.CanResetKey != true) return;

        string from = character.Key;
        string to = character.TheirOwnKey;
        if (Characters.Any(c => c != character && string.Equals(c.Key, to, StringComparison.OrdinalIgnoreCase)))
        {
            Announce(Loc.T("characters.resetKey.title"),
                Loc.F("characters.resetKey.taken", "key", to));
            return;
        }

        Undo.Checkpoint();
        character.Key = to;
        if (RenameRuleFor(character) is { } rule) FollowRename(character, rule, from, to);
        Renames.Rebase(character);
    }

    /// <summary>
    /// Ask first, and say what is about to go.
    /// <para/>
    /// The only reset that destroys work rather than putting a number back: a
    /// character can be carrying busts the author drew and textures they
    /// painted, and all of it goes. Refused when nobody is there to answer, so
    /// the harness cannot quietly wipe a character it opened.
    /// </summary>
    private void ResetCharacterToTheGames()
    {
        var character = SelectedCharacter;
        if (character?.CanResetEverything != true) return;

        string going = character.ResetEverythingSummary;
        var answer = Ask(
            Loc.F("characters.reset.ask", "name", character.DisplayName) + "\n\n"
            + (going.Length > 0 ? Loc.F("characters.reset.loses", "what", going) : "")
            + "\n\n" + Loc.T("characters.reset.nothingWritten"),
            Loc.T("characters.reset.title"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning,
            whenNobodyIsThere: MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes) return;

        character.ResetEverything();
        SelectedOutfit = character.Outfits.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedCharacter));
    }
    public RelayCommand AddOutfitCommand { get; }
    public RelayCommand RemoveCharacterCommand { get; }
    public RelayCommand RemoveOutfitCommand { get; }
    /// <summary>A row's red X on the Characters list, and Del there: given the row, what it is goes.</summary>
    public RelayCommand RemoveCharacterRowCommand { get; }
    public RelayCommand UntrackDebugDialogueCommand { get; }
    public RelayCommand ClearDebugDialoguesCommand { get; }
    public RelayCommand UntrackDebugRuleCommand { get; }
    public RelayCommand ClearDebugRulesCommand { get; }

    /// <summary>
    /// Every dialogue currently flagged for the F12 condition dump. Surfaced as
    /// a list because the flag is a per-dialogue checkbox buried in each one's
    /// editor — easy to leave on by accident, and then the in-game log is noise.
    /// </summary>
    public ObservableCollection<DialogueViewModel> DebuggedDialogues { get; } = new();

    public void RefreshDebuggedDialogues()
    {
        var want = Dialogues.Where(d => d.DebugConditions)
                            .OrderBy(d => d.Display, StringComparer.OrdinalIgnoreCase).ToList();
        DebuggedDialogues.Clear();
        foreach (var d in want) DebuggedDialogues.Add(d);
        OnPropertyChanged(nameof(HasDebuggedDialogues));
    }

    public bool HasDebuggedDialogues => DebuggedDialogues.Count > 0;

    /// <summary>Keep the tracking list in step with a dialogue's own checkbox,
    /// so ticking it in the Dialogues tab shows up on the ModForge tab and
    /// untracking from either place agrees.</summary>
    private DialogueViewModel HookDebugTracking(DialogueViewModel d)
    {
        d.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DialogueViewModel.DebugConditions) ||
                string.IsNullOrEmpty(e.PropertyName))
                RefreshDebuggedDialogues();
            if (e.PropertyName == nameof(DialogueViewModel.Key) || string.IsNullOrEmpty(e.PropertyName))
                RebuildDialogueKeyOptions();
        };
        return d;
    }

    /// <summary>The pack's own dialogues' keys - what a Play dialogue action
    /// offers. Kept in step with the Dialogues list and every key's changes.</summary>
    public ObservableCollection<string> DialogueKeyOptions { get; } = new();

    private void RebuildDialogueKeyOptions()
        => SyncOptions(DialogueKeyOptions, Dialogues
            .Where(d => !d.IsVanillaBased && !string.IsNullOrEmpty(d.Key))
            .Select(d => d.Key)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList());

    /// <summary>The game's own conversations, by their path in the scene - what
    /// a Play dialogue action offers for one of the game's. The catalog does
    /// not change while the editor runs, so it is read once.</summary>
    public IReadOnlyList<string> GameConversationOptions
        => _gameConversationOptions ??= VanillaDialogueCatalog.All.Select(e => e.Id)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
    private IReadOnlyList<string>? _gameConversationOptions;

    /// <summary>Clear the debug flag on one dialogue, from the tracking list.</summary>
    public void UntrackDebugDialogue(DialogueViewModel? d)
    {
        if (d == null) return;
        d.DebugConditions = false;
        RefreshDebuggedDialogues();
    }

    /// <summary>
    /// Integration rules flagged for decision logging. Same reasoning as
    /// <see cref="DebuggedDialogues"/> — the flag is a checkbox inside one
    /// rule's editor, and a rule left logging is noise in every later session.
    /// Kept as its own list because rules log continuously (no F12), so leaving
    /// one on costs more than a dialogue does.
    /// </summary>
    public ObservableCollection<UpdateRuleViewModel> DebuggedRules { get; } = new();

    public void RefreshDebuggedRules()
    {
        var want = IntegrationRules.Where(r => r.DebugConditions)
                                   .OrderBy(r => r.Display, StringComparer.OrdinalIgnoreCase).ToList();
        DebuggedRules.Clear();
        foreach (var r in want) DebuggedRules.Add(r);
        OnPropertyChanged(nameof(HasDebuggedRules));
    }

    public bool HasDebuggedRules => DebuggedRules.Count > 0;

    /// <summary>Mirror of <see cref="HookDebugTracking"/> for rules.</summary>
    private UpdateRuleViewModel HookRuleDebugTracking(UpdateRuleViewModel r)
    {
        r.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UpdateRuleViewModel.DebugConditions) ||
                string.IsNullOrEmpty(e.PropertyName))
                RefreshDebuggedRules();
        };
        return r;
    }

    /// <summary>Clear the debug flag on one rule, from the tracking list.</summary>
    public void UntrackDebugRule(UpdateRuleViewModel? r)
    {
        if (r == null) return;
        r.DebugConditions = false;
        RefreshDebuggedRules();
    }
    public RelayCommand AddPlaceCommand { get; }
    public RelayCommand RemovePlaceCommand { get; }
    public RelayCommand AddNavigatorButtonCommand { get; }
    public RelayCommand AddGameObjectCommand { get; }
    public RelayCommand AddVanillaExtensionCommand { get; }
    public RelayCommand RemoveVanillaExtensionCommand { get; }
    public RelayCommand AddVanillaExtensionButtonCommand { get; }
    public RelayCommand AddVanillaExtensionGameObjectCommand { get; }
    public RelayCommand AddMapButtonCommand { get; }
    public RelayCommand RemoveMapButtonCommand { get; }

    /// <summary>The map's buttons restyled where the game's screens are: the UI tab, on the pack's change to the
    /// map's canvas, made if the pack has none (2.0.0, M5).</summary>
    public RelayCommand RestyleMapButtonsCommand { get; private set; } = null!;
    public RelayCommand AddDialogueCommand { get; }
    public RelayCommand AddVanillaDialogueCommand { get; }
    public RelayCommand RemoveVanillaDialogueCommand { get; }
    public RelayCommand AddDialogueFolderCommand { get; }
    public RelayCommand RemoveDialogueCommand { get; }
    public RelayCommand AddDialogueRootNodeCommand { get; }
    public RelayCommand AddDialogueChildNodeCommand { get; }
    public RelayCommand AddDialogueSiblingNodeCommand { get; }
    public RelayCommand RemoveDialogueNodeCommand { get; }
    public RelayCommand CopyNodeCommand { get; }

    /// <summary>The selected node and everything under it, copied directly
    /// below it - content and all.</summary>
    public RelayCommand DuplicateNodeCommand { get; private set; } = null!;

    /// <summary>The pencil beside a face's bust child: set a child name of the
    /// author's own, which stops it following the face's name.</summary>
    public RelayCommand EditExpressionChildCommand { get; private set; } = null!;
    public RelayCommand PasteNodeSiblingCommand { get; }
    public RelayCommand PasteNodeChildCommand { get; }
    public RelayCommand PasteNodeRootCommand { get; }
    public RelayCommand AddDialogueStartConditionCommand { get; }
    public RelayCommand AddDialogueStartConditionGroupCommand { get; }
    public RelayCommand AddNodeActionOnStartCommand { get; }
    public RelayCommand AddNodeActionOnFinishCommand { get; }
    public RelayCommand AddNodeConditionCommand { get; }
    public RelayCommand AddNodeConditionGroupCommand { get; }
    public RelayCommand AddActorCommand { get; }
    public RelayCommand RemoveActorCommand { get; }
    public RelayCommand AddActorExpressionCommand { get; }
    public RelayCommand AddActorOutfitCommand { get; }
    public RelayCommand AddVariableCommand { get; }
    public RelayCommand RemoveVariableCommand { get; }
    public RelayCommand AddVariableFolderCommand { get; }
    public RelayCommand AddInitialValueCommand { get; }
    public RelayCommand AddSceneCommand { get; }
    public RelayCommand RemoveSceneCommand { get; }
    public RelayCommand AddGameSceneCommand { get; }
    public RelayCommand RemoveGameSceneCommand { get; }
    public RelayCommand AddNpcCommand { get; }
    public RelayCommand RemoveNpcCommand { get; }
    public RelayCommand AddWallpaperCommand { get; }
    public RelayCommand AddEffectCommand { get; }
    public RelayCommand RemoveEffectCommand { get; }
    public RelayCommand RemoveWallpaperCommand { get; }
    public RelayCommand AddMusicCommand { get; }
    public RelayCommand RemoveMusicCommand { get; }
    public RelayCommand AddSfxCommand { get; }
    public RelayCommand RemoveSfxCommand { get; }
    public RelayCommand AddQuestCommand { get; }
    public RelayCommand AddVanillaQuestCommand { get; }
    public RelayCommand RemoveQuestCommand { get; }

    /// <summary>Rename the selected task's runtime name, following every row
    /// that names it.</summary>
    public RelayCommand RenameQuestTaskCommand { get; }

    /// <summary>Rename the selected quest's runtime name - the F2 rename, from
    /// a button beside the name.</summary>
    public RelayCommand RenameQuestCommand { get; }
    public RelayCommand RemoveVanillaQuestCommand { get; }

    /// <summary>Preview-plays an SFX clip (the row's <see cref="SfxViewModel"/>,
    /// or the selected one) at its authored default volume. Needs the pack
    /// saved to disk so the audio file can be read.</summary>
    public RelayCommand PlaySfxCommand { get; }

    /// <summary>Stops any in-progress SFX preview.</summary>
    public RelayCommand StopSfxCommand { get; }

    /// <summary>Preview-plays a music track at its authored volume (blank =
    /// full). Same player as the SFX preview — one clip at a time, so
    /// starting a track stops whatever was playing.</summary>
    public RelayCommand PlayMusicCommand { get; }

    /// <summary>Stops any in-progress music preview.</summary>
    public RelayCommand StopMusicCommand { get; }
    public RelayCommand AddIntegrationRuleCommand { get; }
    public RelayCommand AddIntegrationFolderCommand { get; }
    public RelayCommand AddActionSetCommand { get; }
    public RelayCommand RemoveActionSetCommand { get; }
    public RelayCommand RemoveIntegrationRuleCommand { get; }
    public RelayCommand AddIntegrationConditionCommand { get; }
    public RelayCommand AddIntegrationConditionGroupCommand { get; }
    public RelayCommand AddIntegrationActionCommand { get; }
    public RelayCommand ValidateCommand { get; }
    public RelayCommand OpenRecentCommand { get; }

    /// <summary>The ✕ beside a pack in File ▸ Recent files: takes it off the
    /// list, and only the list.</summary>
    public RelayCommand RemoveRecentCommand { get; }

    /// <summary>Bound by Options ▸ Check for updates on start. Two-way, and
    /// written straight through to the stored preference — there is no in-memory
    /// copy to fall out of step with it.</summary>

    /// <summary>Whether node rows are drawn the way the game draws a line. See
    /// EditorPrefs for why this starts off.</summary>
    /// <summary>Options ▸ Animations (Services.Motion).</summary>
    public bool Animations
    {
        get => Services.EditorPrefs.Animations;
        set { Services.EditorPrefs.Animations = value; OnPropertyChanged(); }
    }

    public bool GameLookNodeRows
    {
        get => Services.EditorPrefs.GameLookNodeRows;
        set
        {
            Services.EditorPrefs.GameLookNodeRows = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlainNodeRows));
        }
    }

    /// <summary>The other half of the same switch, for the row that hides when
    /// the game look is on. XAML has no "not" for a binding.</summary>
    public bool PlainNodeRows => !GameLookNodeRows;

    /// <summary>Whether the dialogue tab's token cheatsheet is unfolded. Kept in
    /// prefs so folding it sticks; see EditorPrefs for why it starts open.</summary>
    public bool ShowTextTokenTips
    {
        get => Services.EditorPrefs.ShowTextTokenTips;
        set { Services.EditorPrefs.ShowTextTokenTips = value; OnPropertyChanged(); }
    }

    public bool CheckForUpdatesOnStart
    {
        get => Services.EditorPrefs.CheckForUpdatesOnStart;
        set { Services.EditorPrefs.CheckForUpdatesOnStart = value; OnPropertyChanged(); }
    }

    /// <summary>Bound by Options ▸ Install updates without asking.</summary>
    public bool InstallUpdatesWithoutAsking
    {
        get => Services.EditorPrefs.InstallUpdatesWithoutAsking;
        set { Services.EditorPrefs.InstallUpdatesWithoutAsking = value; OnPropertyChanged(); }
    }
    /// <summary>Bound by the Themes menu. Switching applies + persists the
    /// chosen colour palette (see <see cref="Services.ThemeManager"/>).</summary>
    public IReadOnlyList<Services.ThemeDef> Themes => Services.ThemeManager.All;
    public RelayCommand ApplyThemeCommand { get; }

    /// <summary>Bound by Options ▸ Preview quality. Switching changes how often
    /// the live bust preview runs its CPU shader (and whether it supersamples),
    /// trading smoothness for CPU. See <see cref="Services.PreviewQualityManager"/>.</summary>
    public IReadOnlyList<Services.PreviewQualityDef> PreviewQualities => Services.PreviewQualityManager.All;

    /// <summary>Bound by Options ▸ Preview backdrop: what the bust preview draws a
    /// bust over (<see cref="Services.PreviewBackdropManager"/>).</summary>
    public IReadOnlyList<Services.PreviewBackdropDef> PreviewBackdrops => Services.PreviewBackdropManager.All;
    public RelayCommand ApplyPreviewBackdropCommand { get; }

    /// <summary>Bound by Options ▸ Draw previews on: the graphics card or the
    /// processor (<see cref="Services.PreviewRendererManager"/>).</summary>
    public IReadOnlyList<Services.PreviewRendererDef> PreviewRenderers => Services.PreviewRendererManager.All;
    public RelayCommand ApplyPreviewRendererCommand { get; }

    /// <summary>Bound by Options ▸ Show preview frame rate (1.9.1).</summary>
    public bool ShowPreviewFps
    {
        get => View.Controls.FpsBadge.Shown;
        set { View.Controls.FpsBadge.Shown = value; OnPropertyChanged(); }
    }

    /// <summary>Preview parallax, the same for every place's preview and every game level's, kept between sessions
    /// (<see cref="EditorPrefs.PlacePreviewParallax"/>). A way of looking, never in the pack.</summary>
    public bool PlacePreviewParallax
    {
        get => EditorPrefs.PlacePreviewParallax;
        set { if (value == EditorPrefs.PlacePreviewParallax) return; EditorPrefs.PlacePreviewParallax = value; OnPropertyChanged(); }
    }

    /// <summary>Apply shaders, the same way (<see cref="EditorPrefs.PlacePreviewShaders"/>).</summary>
    public bool PlacePreviewShaders
    {
        get => EditorPrefs.PlacePreviewShaders;
        set { if (value == EditorPrefs.PlacePreviewShaders) return; EditorPrefs.PlacePreviewShaders = value; OnPropertyChanged(); }
    }

    /// <summary>Ambient effects, the same way (<see cref="EditorPrefs.PlaceAmbientEffects"/>): a pack place's own ambience
    /// in its preview. A way of looking, never in the pack.</summary>
    public bool PlaceAmbientEffects
    {
        get => EditorPrefs.PlaceAmbientEffects;
        set { if (value == EditorPrefs.PlaceAmbientEffects) return; EditorPrefs.PlaceAmbientEffects = value; OnPropertyChanged(); }
    }

    /// <summary>Ambient sound, the same way (<see cref="EditorPrefs.PlaceAmbientSound"/>): what a place's ambience plays
    /// while its preview is on screen. A way of listening, never in the pack.</summary>
    public bool PlaceAmbientSound
    {
        get => EditorPrefs.PlaceAmbientSound;
        set { if (value == EditorPrefs.PlaceAmbientSound) return; EditorPrefs.PlaceAmbientSound = value; OnPropertyChanged(); }
    }

    private PreviewWeather _placeWeather;

    /// <summary>The weather the place preview shows (its button over the picture's top right): Clear each time ModForge
    /// opens, kept while moving between places, for this session only - not in the editor's settings, never in the pack.
    /// A place whose Weather is None shows none, whatever this is.</summary>
    public PreviewWeather PlaceWeather
    {
        get => _placeWeather;
        set { if (value == _placeWeather) return; _placeWeather = value; OnPropertyChanged(); }
    }

    // ── The beach heard in the place preview ─────────────────────────────

    /// <summary>The editor's one ambience player: a place at full screen is the same player, so one sound.</summary>
    internal AmbiencePlayer AmbiencePlayer { get; } = new();

    /// <summary>Whether the window is minimized (set by the window): ambience stops then, and not when it is only behind others.</summary>
    internal bool WindowMinimized { get; set; }

    private PlaceViewModel? _ambienceWatched;

    /// <summary>
    /// What the place preview should be heard playing, worked out afresh and given to the player: the Places tab is open,
    /// the window is not minimized, the Ambient sound tick is on, and the place shown is a pack place (not a game level it
    /// extends) that keeps the beach's audio - or has a Weather the preview's weather button plays (<see cref="PlaceWeather"/>).
    /// Called wherever one of those can change: the tab, the place, its settings (also after an undo or redo, which can make
    /// its view model again), the tick, the weather button, the window's state.
    /// </summary>
    internal void SyncAmbience()
    {
        // The setting is followed on the place shown now (an undo may have put another view model there).
        if (!ReferenceEquals(_ambienceWatched, SelectedPlace))
        {
            if (_ambienceWatched != null) _ambienceWatched.PropertyChanged -= OnWatchedPlaceChanged;
            _ambienceWatched = SelectedPlace;
            if (_ambienceWatched != null) _ambienceWatched.PropertyChanged += OnWatchedPlaceChanged;
        }
        var loops = new List<(string Id, string Path, float Gain)>();
        bool heard = SelectedTabIndex == MainTab.Places && !WindowMinimized && PlaceAmbientSound;
        if (heard && SelectedPlace is { KeepAudio: true } && AmbientSound.Vanilla("beach") is { } beach)
            loops.Add(("beach", beach.ClipPath, GameLoudness.Ambience(beach)));
        // The weather the preview shows (its button), in the place's form: the game's loop for it (sounds.json's rainOutside,
        // snowInside...), beside the beach's - a place keeps both in the game. None for a place whose Weather is None.
        if (heard && PlaceWeather != PreviewWeather.Clear && SelectedPlace is { WeatherType: WeatherType.Inside or WeatherType.Outside } place)
        {
            string form = place.WeatherType.ToString(), kind = PlaceWeather.ToString();
            if (AmbientSound.Vanilla(kind.ToLowerInvariant() + form) is { } weather)
                loops.Add((form + kind, weather.ClipPath, GameLoudness.Ambience(weather)));
        }
        AmbiencePlayer.Set(loops);
    }

    private void OnWatchedPlaceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(PlaceViewModel.KeepAudio) or nameof(PlaceViewModel.WeatherType)) SyncAmbience();
    }

    /// <summary>The window is closing for good: nothing plays after it.</summary>
    internal void StopAmbience() => AmbiencePlayer.Dispose();

    /// <summary>The guided tutorials offered on the ModForge tab, each paired
    /// with whether this author has finished it.</summary>
    /// In the order the list shows them: each tutorial of the first run, with the ones going deeper into it right
    /// under it (1.10.0). Continue learning goes by <see cref="SMSModForge.Tutorials.TutorialDef.Level"/> instead,
    /// the story's order.
    public IReadOnlyList<TutorialListItem> Tutorials
    {
        get
        {
            var all = SMSModForge.Tutorials.TutorialCatalog.All;
            var ordered = new List<SMSModForge.Tutorials.TutorialDef>();
            foreach (var t in all.Where(t => !t.IsDeeper))
            {
                ordered.Add(t);
                ordered.AddRange(all.Where(d => d.ParentId == t.Id).OrderBy(d => d.Level));
            }
            // One whose parent is not in the catalog is still listed, last.
            ordered.AddRange(all.Where(t => !ordered.Contains(t)));
            return ordered.Select(t => new TutorialListItem(t, Services.EditorPrefs.IsTutorialComplete(t.Id))).ToList();
        }
    }

    /// <summary>Drives whichever tutorial is running. Always present; idle
    /// until started, so the overlay has something to bind to from the start.</summary>
    public TutorialRunner TutorialRunner { get; }

    /// <summary>Starts the tutorial passed as the command parameter.</summary>
    public RelayCommand StartTutorialCommand { get; }

    /// <summary>Asks the place preview showing to pick an object or a character standing in the place, as a click on
    /// it does (a tutorial step's light, 1.10.0; an object's or a character's settings, now beside the picture only).
    /// MainWindow passes it on to the preview on screen.</summary>
    public event Action<object>? PreviewPickRequested;

    public void PickInPreview(object row) => PreviewPickRequested?.Invoke(row);

    /// <summary>The start page's "Learn ModForge": the first tutorial (1.10.0).</summary>
    public RelayCommand StartFirstTutorialCommand { get; }



    /// <summary>The end-user reference rendered in the ModForge tab's
    /// Documentation section, filtered by <see cref="DocQuery"/>. Content
    /// itself is static — see Documentation.DocTopics.</summary>
    public IReadOnlyList<Documentation.DocPart> DocParts =>
        Documentation.DocSearch.Filter(Documentation.DocTopics.Parts, _docQuery);

    private string _docQuery = "";

    /// <summary>What the reader typed into the documentation search box.
    /// Empty shows the whole reference.</summary>
    public string DocQuery
    {
        get => _docQuery;
        set
        {
            if (!SetField(ref _docQuery, value ?? "")) return;
            OnPropertyChanged(nameof(DocParts));
            OnPropertyChanged(nameof(DocSearchSummary));
            OnPropertyChanged(nameof(IsDocSearchActive));
            OnPropertyChanged(nameof(HasNoDocResults));
            // One search for the tutorials and the guide (1.10.0): both narrow, and both open to show what it found.
            OnPropertyChanged(nameof(TutorialsView));
            OnPropertyChanged(nameof(TutorialStepHits));
            OnPropertyChanged(nameof(HasTutorialStepHits));
            OnPropertyChanged(nameof(HasNoTutorialResults));
            RaiseHomePages();
        }
    }

    /// <summary>True while a search is narrowing the reference.</summary>
    public bool IsDocSearchActive => _docQuery.Trim().Length > 0;

    /// <summary>True when a search matched nothing, so the view can say so
    /// rather than showing an unexplained blank.</summary>
    public bool HasNoDocResults => IsDocSearchActive && DocParts.Count == 0;

    /// <summary>Result line under the search box. Empty while not searching.</summary>
    public string DocSearchSummary
    {
        get
        {
            if (!IsDocSearchActive) return "";
            var parts = DocParts;                       // runs the filter
            int topics = parts.Sum(p => p.Topics.Count);
            int hits = Documentation.DocSearch.LastMatchCount;
            if (topics == 0) return Loc.T("docs.search.none");
            return Loc.F("docs.search.found",
                         "results", Loc.P("docs.search.results", hits),
                         "topics", Loc.P("docs.search.topics", topics));
        }
    }

    /// <summary>Empties the search box and restores the full reference.</summary>
    public RelayCommand ClearDocSearchCommand { get; }
    public RelayCommand ApplyPreviewQualityCommand { get; }

    public ObservableCollection<string> RecentFiles { get; } = new();

    public MainViewModel()
    {
        // The rows that change the game's own conditions ask the editor that
        // owns the pack. One window, one editor; a test that makes another
        // takes over, which is the one it is driving.
        GameConditionEditing.Editor = this;
        // The pack every lookup by name reads (a place's name in a level box, the pack's name over its own in a
        // list, whether a variable is a yes/no): this editor's, from its first one. Only a pack opened from disk
        // set it, so a new one, or the one an undo puts back, left the pack before it in its place (2.0.0).
        PackRepository.ActivePack = _pack;
        PackRepository.ActivePackRoot = null;
        // A placed character's wet effect shows its kind by its NPC's where it sets none (after 1.10.0): the same
        // one window's pack.
        NpcPlacementViewModel.NpcWetOf = key => Npcs.FirstOrDefault(n => n.Key == key)?.Model.Wet;

        // One folder tree for every list that has folders (2.0.0: Dialogues, Variables and Rules had copies of their
        // own until then). One controller per tab; the window wires one set of handlers for all.
        // Folder-def accessors are lambdas because Pack swaps on load.
        ActorTree = UnitTreeController.Of(() => Pack.ActorFolders,
            o => ((ActorViewModel)o).Key, o => ((ActorViewModel)o).Display,
            o => SelectedActor = (ActorViewModel)o, () => Undo.Checkpoint());
        PlaceTree = UnitTreeController.Of(() => Pack.PlaceFolders,
            o => ((PlaceViewModel)o).Key, o => ((PlaceViewModel)o).Display,
            o => SelectedPlace = (PlaceViewModel)o, () => Undo.Checkpoint());
        SceneTree = UnitTreeController.Of(() => Pack.SceneFolders,
            o => ((SceneViewModel)o).Key, o => ((SceneViewModel)o).Display,
            o => { SelectedScene = (SceneViewModel)o; LetGoOfGameScene(); }, () => Undo.Checkpoint());
        NpcTree = UnitTreeController.Of(() => Pack.NpcFolders,
            o => ((NpcViewModel)o).Key, o => ((NpcViewModel)o).Display,
            o => SelectedNpc = (NpcViewModel)o, () => Undo.Checkpoint());
        GamePeople = new GamePersonList(() => VanillaExtensions, OpenGamePerson, () => { SelectedNpc = null; NpcTree?.Deselect(); });
        WallpaperTree = UnitTreeController.Of(() => Pack.WallpaperFolders,
            o => ((WallpaperViewModel)o).Key, o => ((WallpaperViewModel)o).Display,
            o => SelectedWallpaper = (WallpaperViewModel)o, () => Undo.Checkpoint());
        GameWallpapers = new GameWallpaperList(() => Wallpapers, x => SelectedWallpaper = x, ChangeGameWallpaper,
                                               () => { SelectedWallpaper = null; WallpaperTree?.Deselect(); });
        EffectPartners = new EffectPartners(() => Effects);
        GameEffects = new GameEffectList(() => Effects, x => SelectedEffect = x, ChangeGameEffect,
                                         () => { SelectedEffect = null; EffectTree?.Deselect(); });
        EffectTree = UnitTreeController.Of(() => Pack.EffectFolders,
            o => ((EffectViewModel)o).Key, o => ((EffectViewModel)o).Display,
            o => SelectedEffect = (EffectViewModel)o, () => Undo.Checkpoint());
        MusicTree = UnitTreeController.Of(() => Pack.MusicFolders,
            o => ((MusicViewModel)o).Key, o => ((MusicViewModel)o).Display,
            o => SelectedMusic = (MusicViewModel)o, () => Undo.Checkpoint());
        GameTracks = new GameTrackList(() => Music, x => SelectedMusic = x, ChangeGameTrack,
                                       () => { SelectedMusic = null; MusicTree?.Deselect(); }, row => PlayGameTrack(row.Id), ReplaceGameTrack);
        GameSounds = new GameSoundList(() => Sfx, x => SelectedSfx = x, ChangeGameSound,
                                       () => { SelectedSfx = null; SfxTree?.Deselect(); }, row => PlayGameSound(row.Id, null, null));
        SfxTree = UnitTreeController.Of(() => Pack.SfxFolders,
            o => ((SfxViewModel)o).Key, o => ((SfxViewModel)o).Display,
            o => SelectedSfx = (SfxViewModel)o, () => Undo.Checkpoint());
        QuestTree = UnitTreeController.Of(() => Pack.QuestFolders,
            o => ((QuestViewModel)o).Key, o => ((QuestViewModel)o).Display,
            o => QuestPickedInTree((QuestViewModel)o), () => Undo.Checkpoint());
        DialogueTree = UnitTreeController.Of(() => Pack.DialogueFolders,
            o => ((DialogueViewModel)o).Key, o => ((DialogueViewModel)o).Display,
            o => DialoguePickedInTree((DialogueViewModel)o), () => Undo.Checkpoint());
        VariableTree = UnitTreeController.Of(() => Pack.VariableFolders,
            o => ((PackVariableViewModel)o).Name, o => ((PackVariableViewModel)o).Name,
            o => SelectedVariable = (PackVariableViewModel)o, () => Undo.Checkpoint());
        IntegrationTree = UnitTreeController.Of(() => Pack.IntegrationFolders,
            o => ((UpdateRuleViewModel)o).Key, o => ((UpdateRuleViewModel)o).Display,
            o => SelectedIntegrationRule = (UpdateRuleViewModel)o, () => Undo.Checkpoint());
        ActionSetTree = UnitTreeController.Of(() => Pack.ActionSetFolders,
            o => ((ActionSetViewModel)o).Key, o => ((ActionSetViewModel)o).Display,
            o => SelectedActionSet = (ActionSetViewModel)o, () => Undo.Checkpoint());
        // Which of the tab's two lists a key (Del, F2, Ctrl+D) is for: the one last picked in, folders included.
        IntegrationTree.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(UnitTreeController.Selected) && IntegrationTree.Selected != null) _setsInFront = false; };
        ActionSetTree.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(UnitTreeController.Selected) && ActionSetTree.Selected != null) _setsInFront = true; };
        foreach (var tree in AllTrees)
        {
            tree.NewFolderName = () => NewName("common.newFolder");
            tree.Made = made => RecordMade?.Invoke(made);
        }
        // A record picked by anything but its row - a tutorial, an undo, a link - lights its row (1.10.0).
        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(SelectedActor): ActorTree.Follow(SelectedActor); break;
                case nameof(SelectedPlace): PlaceTree.Follow(SelectedPlace); break;
                case nameof(SelectedScene): SceneTree.Follow(SelectedScene); break;
                case nameof(SelectedNpc): NpcTree.Follow(SelectedNpc); break;
                case nameof(SelectedWallpaper): WallpaperTree.Follow(SelectedWallpaper); break;
                case nameof(SelectedEffect): EffectTree.Follow(SelectedEffect); break;
                case nameof(SelectedMusic): MusicTree.Follow(SelectedMusic); break;
                case nameof(SelectedSfx): SfxTree.Follow(SelectedSfx); break;
                case nameof(SelectedQuest): QuestTree.Follow(SelectedQuest); break;
                case nameof(SelectedVariable): VariableTree.Follow(SelectedVariable); break;
                case nameof(SelectedIntegrationRule): IntegrationTree.Follow(SelectedIntegrationRule); break;
                case nameof(SelectedActionSet): ActionSetTree.Follow(SelectedActionSet); break;
            }
            // Where the record picked is used, at the foot of its tab (Arco's visual round 2).
            if (e.PropertyName is nameof(SelectedCharacter) or nameof(SelectedNpc) or nameof(SelectedPlace)
                or nameof(SelectedDialogue) or nameof(SelectedScene) or nameof(SelectedSfx) or nameof(SelectedEffect)
                or nameof(SelectedQuest) or nameof(SelectedActionSet))
                RefreshRecordUses();
        };

        // Quest action and condition rows list the pack's quests and their
        // tasks. A row is built from its own definition and cannot reach the
        // pack, so the list comes from here - read live, since Pack swaps on load.
        // All of them. An entry extending one of the game's quests is not a
        // quest a row can pick on the Pack side - a row names that quest on the
        // Vanilla side, by the game's name for it - but the tasks it adds are
        // tasks of that quest, and a row has to be able to name them.
        QuestPickerViewModel.PackQuests = () => Pack.Quests;

        // Let Level Overlay action rows list the overlays of whichever level the
        // author picks (see NodeActionViewModel.OverlayOptions).
        NodeActionViewModel.OverlayProvider = OverlayNamesForLevelOrAll;
        // Strict variant for the Set-Active GameObjects target: exactly
        // the chosen level's overlays, no everything-fallback (the row's
        // target combo is disabled until a level is picked).
        // Target dropdowns list hierarchy paths, so repeated child names
        // (every slot has a Default / Swim) stay distinguishable.
        NodeActionViewModel.StrictOverlayProvider = OverlayPathsForLevel;

        // Node rows tint themselves with their speaker's authored colour; they
        // hold only the actor key, so resolution comes from here.
        DialogueNodeViewModel.ActorColorProvider = ActorColorFor;
        // A name token is drawn in the colour of whoever it stands in for.
        Rendering.DialogueMarkup.TokenColor = TokenColorFor;
        // ...and a {name:key} as their name, from this pack's characters.
        Rendering.DialogueMarkup.NameOf = NameTokenName;
        // And a sound's auto-trigger pattern is marked wherever a line shows.
        // A Play dialogue action offers the pack's dialogues as they are now.
        Dialogues.CollectionChanged += (_, __) => RebuildDialogueKeyOptions();
        Wallpapers.CollectionChanged += WatchWallpapers;
        Rendering.DialogueMarkup.CuePatterns = () => _cuePatterns ??= Pack.Sfx
            .SelectMany(s => s.TextPatterns ?? new System.Collections.Generic.List<string>())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // And the notes beside the dropdowns' items that only the pack can give.
        View.OptionNotes.FromPack = NoteFromPack;
        // Node rows label their speaker by name, not by the key they store.
        DialogueNodeViewModel.ActorDisplayNameProvider = ActorDisplayNameFor;
        // And the Game look leaves out a sound's words a line hides.
        DialogueNodeViewModel.SoundPatterns = () => Services.Audio.LineSounds.Patterns(Pack);
        // Levels offered in that row's level dropdown: only ones that actually
        // carry GameObjects (pack places + vanilla extensions).
        NodeActionViewModel.OverlayLevelProvider = OverlayLevelOptionTokens;
        // A Set-Active row aimed at a scene previews it, found as the game
        // finds it: by key, case for case - or one of the game's own scenes, by
        // where it sits (1.9.0).
        NodeActionViewModel.SceneLookup = key => Scenes.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.Ordinal))
                                                 ?? GameSceneTarget(key);
        // ...and one aimed at a bust, a level's GameObject or a whole place
        // shows that, found the way the runtime finds it.
        NodeActionViewModel.BustArtLookup = name => Rendering.VanillaArtResolver.FindBaseSpritePath(name, Pack, PackRoot);
        NodeActionViewModel.CharacterBustLookup = key => Characters.FirstOrDefault(c => string.Equals(c.Model.Key, key, StringComparison.OrdinalIgnoreCase))
                                                             ?.Outfits.FirstOrDefault()?.Model.GameObjectName;
        NodeActionViewModel.ObjectArtLookup = (level, target) => LevelObjectAt(level, target)?.PreviewSprite;
        // The NPCs category: levels with NPCs placed, the NPCs in one, and the
        // pose of the one a target names.
        NodeActionViewModel.NpcLevelProvider = NpcLevelOptionTokens;
        NodeActionViewModel.NpcProvider = NpcNamesForLevel;
        // Which of those, and of a level's GameObjects, are the game's own -
        // the headings their lists go under.
        NodeActionViewModel.GamesOverlayProvider = GamesOverlayPathsForLevel;
        NodeActionViewModel.GamesNpcProvider = GamesNpcNamesForLevel;
        NodeActionViewModel.NpcArtLookup = (level, target) => NpcAt(level, target) is { } placed
            ? placed.Placement != null
                ? Npcs.FirstOrDefault(n => string.Equals(n.Key, placed.Placement.Npc, StringComparison.Ordinal))?.Sprite
                : placed.GameNpc?.PreviewSprite
            : null;
        NodeActionViewModel.PlaceArtLookup = PlaceLayerArt;

        // Keep the left-bar lists alphabetical in the UI (their default views),
        // independent of the pack's on-disk order. New/duplicated items sort in
        // automatically. The Dialogues folder tree is sorted in BuildDialogueTree.
        SortView(Characters, nameof(CharacterViewModel.Name));
        SortView(Places, nameof(PlaceViewModel.Display));
        SortView(VanillaExtensions, nameof(VanillaPlaceExtensionViewModel.Display));
        SortView(Actors, nameof(ActorViewModel.Display));
        SortView(Scenes, nameof(SceneViewModel.Display));
        SortView(Variables, nameof(PackVariableViewModel.Name));
        SortView(Wallpapers, nameof(WallpaperViewModel.Display));
        SortView(Effects, nameof(EffectViewModel.Display));
        SortView(Music, nameof(MusicViewModel.Display));
        SortView(Sfx, nameof(SfxViewModel.Display));
        SortView(Quests, nameof(QuestViewModel.Display));
        SortView(IntegrationRules, nameof(UpdateRuleViewModel.Display));
        SortView(ActionSets, nameof(ActionSetViewModel.Display));

        // The EX rail's counts (1.8.0): read again as their lists change.
        Characters.CollectionChanged += (_, _) => OnPropertyChanged(nameof(OwnCharacterCount));
        Places.CollectionChanged += (_, _) => OnPropertyChanged(nameof(PlaceCount));
        VanillaExtensions.CollectionChanged += (_, _) => OnPropertyChanged(nameof(PlaceCount));

        Undo = new Services.UndoService(UndoStep);
        Undo.RestoreRequested += OnUndoRestore;
        Undo.StateChanged += () => UndoCommand?.Raise();  // global requery refreshes both
        // A step the undo history took is a commit; so is another record or
        // tab coming up. Either way the record being edited is read again for
        // suggestions, once things are quiet.
        Undo.StateChanged += SuggestionsTouched;
        Undo.StateChanged += QueueUnsavedCheck;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SelectedTabIndex) or nameof(SelectedOutfit) or nameof(SelectedCharacter)
                or nameof(SelectedNpc) or nameof(SelectedPlace) or nameof(SelectedMapButton) or nameof(SelectedGameMapButton) or nameof(SelectedDialogue)
                or nameof(SelectedScene) or nameof(SelectedMusic) or nameof(SelectedSfx) or nameof(SelectedWallpaper) or nameof(SelectedEffect)
                or nameof(SelectedVariable) or nameof(SelectedIntegrationRule) or nameof(SelectedActionSet) or nameof(SelectedQuest))
                SuggestionsTouched();
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SelectedTabIndex) or nameof(SelectedPlace) or nameof(SelectedVanillaExtension) or nameof(PlaceAmbientSound)
                or nameof(PlaceWeather))
                SyncAmbience();
        };
        // An undo or redo has put the pack back (and may have made its places again): read afresh.
        Undo.Moved += SyncAmbience;
        // So the language list has its entries before any pack is opened.
        RefreshEditingLanguageOptions();
        // Snapshot the pre-command state before every command-driven mutation,
        // so each add/remove/toggle is its own undo step (text-field edits are
        // checkpointed separately on focus-loss by the window).
        // Only when something has been said to edit the pack since the last
        // step (1.10.0): most commands - a selection, a window opened - change
        // nothing, and looking at the whole pack before and after each one was
        // a tenth of a second and more of every click on a large pack.
        Undo.CaptureView = PicksNow;
        Undo.Moved += () => { if (_commandDepth > 0) _movedInHistory = true; };
        RelayCommand.Executing += CommandBeginning;
        // And after, so a command's own change becomes a step even when it is
        // the first change since the pack was opened - see RelayCommand.Executed.
        // Looked at whatever has been said (1.10.0): a command that adds a row
        // to a list, takes one out or moves one says nothing - no view model's
        // value changed - and its step was not taken until something else was
        // edited: Ctrl+Z straight after "+ Add action" did nothing, or took
        // the action back together with the next edit (found by the walk over
        // every control, UndoEveryControlTests).
        RelayCommand.Executed += CommandDone;

        // Keep the variable pickers live as variables are edited. Adding a
        // variable already rebuilt them, but editing an existing one's Name or
        // Type did not — so a variable created (as Bool, the default) and then
        // switched to List never reached AddToList / RemoveFromList / ClearList
        // or the List conditions, whose dropdowns filter on Type. It only
        // appeared after a reload. Subscribing through the collection covers
        // every construction path (add, paste, duplicate, rebind) at one site.
        Variables.CollectionChanged += OnVariablesChanged;

        // Renames have to reach the lists that NAME a record, not just the
        // tab it lives on. Watching the collections rather than each creation
        // site is what makes that reliable: a record can arrive by Add, by
        // paste, by duplicate or by loading a pack, and a subscription hung on
        // one of those paths is a rename that silently does not propagate.
        WatchIdentities(Places, RebuildPlaceNameOptions);
        WatchIdentities(Scenes, RebuildSceneOptions);
        WatchIdentities(Npcs, RebuildNpcOptions);
        // RelayCommand.Executing checkpoints just before these run, so the most
        // recent change is captured before we step back/forward.
        // Also while an edit is not a step yet: Undo looks first, and takes that edit back.
        UndoCommand = new RelayCommand(() => Undo.Undo(), () => Undo.CanUndo || Undo.Pending);
        RedoCommand = new RelayCommand(() => Undo.Redo(), () => Undo.CanRedo);

        NewPackCommand     = new RelayCommand(NewPack);
        OpenPackCommand    = new RelayCommand(OpenPack);
        SavePackCommand    = new RelayCommand(() => SavePack(), () => IsPackOpen);
        SavePackAsCommand  = new RelayCommand(SavePackAs, () => IsPackOpen);
        // Export is only available once the pack has been saved at least
        // once — the exporter zips the on-disk folder, so an in-memory-
        // only pack has nothing to bundle.
        ExportPackCommand   = new RelayCommand(ExportPack, () => PackRoot != null);
        OpenPackFolderCommand = new RelayCommand(OpenPackFolder, () => PackRoot != null && Directory.Exists(PackRoot));
        ExportPackAsCommand = new RelayCommand(ExportPackAs, () => PackRoot != null);
        PublishPackCommand  = new RelayCommand(PublishPack, () => PackRoot != null);
        AddCharacterCommand = new RelayCommand(AddCharacter);
        AddVoiceCharacterCommand   = new RelayCommand(() => AddCharacter(BustSource.None));
        // A vanilla character adds outfits the same way a pack one does; the
        // editor just offers a bust picker instead of sprite fields.
        AddVanillaOutfitCommand    = new RelayCommand(
            () => { var o = SelectedCharacter?.AddOutfit(); if (o != null) SelectedOutfit = o; },
            () => SelectedCharacter != null);
        AddCharacterExpressionCommand = new RelayCommand(
            () => SelectedCharacter?.AddExpression(),
            () => SelectedCharacter != null);

        ResetCharacterCommand = new RelayCommand(
            ResetCharacterToTheGames,
            () => SelectedCharacter?.CanResetEverything == true);

        ResetCharacterKeyCommand = new RelayCommand(
            ResetCharacterKey,
            () => SelectedCharacter?.CanResetKey == true);

        // An outfit belongs to one character, so there has to BE one selected,
        // and it has to be a character an outfit means something for — a
        // voice-only speaker (the player included) shows no bust at all.
        AddOutfitCommand   = new RelayCommand(AddOutfit, CanAddOutfit);

        // Four fields an outfit almost always shares with the one it was made
        // from. Whether there IS a default to copy from is the outfit's own
        // question - see OutfitViewModel.CanCopyFromDefaultOutfit - and the
        // buttons are hidden rather than greyed when there is not.
        UseDefaultMaskCommand = new RelayCommand(UseDefaultMask, CanUseDefaultParts);
        // For an outfit added to one of the game's characters, whose default is
        // the game's own bust, the three borrow that bust's art instead - see
        // OutfitViewModel.CanBorrowFromGameDefault.
        UseDefaultBlinkCommand = new RelayCommand(
            () => UseDefaultPart(d => d.BlinkSprite, (o, v) => o.BlinkSprite = v),
            CanUseDefaultParts);
        UseDefaultMouthPrefixCommand = new RelayCommand(
            () => UseDefaultPart(d => d.MouthPrefix, (o, v) => o.MouthPrefix = v),
            CanUseDefaultParts);
        UseDefaultExpressionPrefixCommand = new RelayCommand(
            () => UseDefaultPart(d => d.ExpressionPrefix, (o, v) => o.ExpressionPrefix = v),
            CanUseDefaultParts);
        // Greyed for what the game owns: its own characters and the player, and
        // its own busts - never for an outfit the pack added to one of them.
        RemoveCharacterCommand = new RelayCommand(RemoveCharacter, () => SelectedCharacter?.CanRemove == true);
        RemoveOutfitCommand    = new RelayCommand(RemoveOutfit,
            () => SelectedOutfit?.CanRemove == true && SelectedCharacter != null);
        // What the row is goes (Arco's visual round 2): a character's own row, the character; an outfit's, the outfit.
        // Del went by the outfit showing, which a character's row shows too - their entry bust - so Del on a
        // character's row took that bust; and the row's X, the bar's - Character, took a whole character from an
        // outfit's row. Each is the row picked, so the picks are what the two removes act on.
        RemoveCharacterRowCommand = new RelayCommand(
            row => { if (row is OutfitViewModel) RemoveOutfit(); else if (row is CharacterViewModel) RemoveCharacter(); },
            row => row switch
            {
                OutfitViewModel o => ReferenceEquals(o, SelectedOutfit) && RemoveOutfitCommand.CanExecute(null),
                CharacterViewModel c => ReferenceEquals(c, SelectedCharacter) && c.CanRemove,
                _ => false,
            });
        UntrackDebugDialogueCommand = new RelayCommand(p => UntrackDebugDialogue(p as DialogueViewModel));
        ClearDebugDialoguesCommand  = new RelayCommand(
            () => { foreach (var d in DebuggedDialogues.ToList()) d.DebugConditions = false;
                    RefreshDebuggedDialogues(); },
            () => DebuggedDialogues.Count > 0);
        UntrackDebugRuleCommand = new RelayCommand(p => UntrackDebugRule(p as UpdateRuleViewModel));
        ClearDebugRulesCommand  = new RelayCommand(
            () => { foreach (var r in DebuggedRules.ToList()) r.DebugConditions = false;
                    RefreshDebuggedRules(); },
            () => DebuggedRules.Count > 0);
        AddPlaceCommand    = new RelayCommand(AddPlace);
        RemovePlaceCommand = new RelayCommand(RemovePlace, () => SelectedPlace != null || PlaceTree.Selected is UnitFolderNode);
        AddNavigatorButtonCommand = new RelayCommand(AddNavigatorButton,
            () => SelectedPlace?.CanAddNavigatorButton == true);
        // Sidebar search boxes for the hand-rolled trees (the shared
        // UnitTreeController-based tabs carry their own Filter).
        CharacterTreeFilter   = new TreeFilterViewModel(() => CharacterFilterRoots);
        AddListFilters();

        AddGameObjectCommand = new RelayCommand(() => SelectedPlace?.AddGameObject(),
            () => SelectedPlace != null);
        AddVanillaExtensionCommand    = new RelayCommand(AddVanillaExtension);
        RemoveVanillaExtensionCommand = new RelayCommand(RemoveVanillaExtension, () => SelectedVanillaExtension != null);
        AddVanillaUiCommand = new RelayCommand(AddVanillaUi);
        // Parameterised: the menu passes the template the author picked, and
        // going through the command rather than a click handler is what puts
        // the new UI on the undo stack.
        AddOwnUiCommand = new RelayCommand(AddOwnUi);
        StartStayingUiCommand = new RelayCommand(StartStayingUi);
        StartWindowUiCommand = new RelayCommand(() => AddOwnUi(UiTemplate.Find("window")));
        StartUiTutorialCommand = new RelayCommand(() =>
        {
            var tutorial = SMSModForge.Tutorials.TutorialCatalog.All.FirstOrDefault(t => t.Id == "a-screen-of-your-own");
            if (tutorial != null) TutorialRunner.Start(tutorial);
        });
        RemoveUiCommand = new RelayCommand(RemoveUi, () => SelectedUi != null);
        AddVanillaExtensionButtonCommand = new RelayCommand(AddVanillaExtensionButton, () => SelectedVanillaExtension != null);
        AddVanillaExtensionGameObjectCommand = new RelayCommand(
            () => SelectedVanillaExtension?.AddGameObject(), () => SelectedVanillaExtension != null);
        AddMapButtonCommand           = new RelayCommand(AddMapButton);
        RemoveMapButtonCommand        = new RelayCommand(RemoveMapButton, () => SelectedMapButton != null);
        RestyleMapButtonsCommand      = new RelayCommand(RestyleMapButtons);

        AddDialogueCommand            = new RelayCommand(AddDialogue);
        AddVanillaDialogueCommand     = new RelayCommand(AddVanillaDialogue,
                                                         () => VanillaDialogueCatalog.IsAvailable);
        RemoveVanillaDialogueCommand  = new RelayCommand(RemoveVanillaDialogue,
                                                         () => SelectedVanillaDialogue != null);
        AddDialogueFolderCommand      = new RelayCommand(AddDialogueFolder);
        DuplicateItemCommand          = new RelayCommand(DuplicateActiveItem,
                                            () => SelectedTabIndex == TabBusts ? SelectedOutfit != null : SelectedRecordOfActiveTab() != null);
        AddUnitFolderCommand          = new RelayCommand(p => (p as UnitTreeController)?.AddFolder());
        CopyItemCommand               = new RelayCommand(CopyActiveItem);
        PasteItemCommand              = new RelayCommand(PasteActiveItem);
        RenameItemCommand             = new RelayCommand(RenameActiveItem,
                                            () => SelectedFolderOfActiveTab() != null || SelectedRecordOfActiveTab() != null);
        DeleteItemCommand             = new RelayCommand(DeleteActiveItem);
        RemoveDialogueCommand         = new RelayCommand(RemoveDialogue, () => SelectedDialogue != null);
        AddDialogueRootNodeCommand    = new RelayCommand(AddDialogueRootNode, () => CanEditDialogue);
        AddDialogueChildNodeCommand   = new RelayCommand(AddDialogueChildNode, () => CanEditDialogue && SelectedNode != null);
        AddDialogueSiblingNodeCommand = new RelayCommand(AddDialogueSiblingNode, () => CanEditDialogue && SelectedNode != null);
        RemoveDialogueNodeCommand     = new RelayCommand(RemoveDialogueNode, () => CanEditDialogue && SelectedNode != null);
        // Paste selects what it pasted. Without this the subtree lands somewhere
        // in the list with the ORIGINAL still selected, which reads as "nothing
        // happened" on a long dialogue where the new rows are off-screen.
        void PasteNodesAt(DialogueNodeViewModel? target, NodePastePosition position)
            => Made(SelectedDialogue?.PasteNodes(target, position));
        CopyNodeCommand               = new RelayCommand(() => SelectedDialogue?.CopyNode(SelectedNode), () => SelectedNode != null);
        PasteNodeSiblingCommand       = new RelayCommand(() => PasteNodesAt(SelectedNode, NodePastePosition.Sibling),
                                                         () => CanEditDialogue && SelectedNode != null && Services.EditorClipboard.HasNodes);
        PasteNodeChildCommand         = new RelayCommand(() => PasteNodesAt(SelectedNode, NodePastePosition.Child),
                                                         () => CanEditDialogue && SelectedNode != null && Services.EditorClipboard.HasNodes);
        PasteNodeRootCommand          = new RelayCommand(() => PasteNodesAt(null, NodePastePosition.Root),
                                                         () => CanEditDialogue && Services.EditorClipboard.HasNodes);
        PickOutfitCommand             = new RelayCommand(p => { if (SelectedNode != null && p is string v) SelectedNode.Outfit = v; },
                                                         _ => CanEditDialogue && SelectedNode != null);
        PickExpressionCommand         = new RelayCommand(p => { if (SelectedNode != null && p is string v) SelectedNode.Expression = v; },
                                                         _ => CanEditDialogue && SelectedNode != null);
        EditExpressionChildCommand    = new RelayCommand(p =>
        {
            if (p is not ActorExpressionViewModel row || !row.CanEdit) return;
            var entered = PromptForText?.Invoke(Loc.T("characters.expressionChild.edit"), Loc.T("rename.newName"), row.ExpressionGoName);
            if (!string.IsNullOrWhiteSpace(entered)) row.ExpressionGoName = entered.Trim();
        });
        DuplicateNodeCommand          = new RelayCommand(() => Made(SelectedDialogue?.DuplicateNode(SelectedNode)),
                                                         () => CanEditDialogue && SelectedNode != null);
        DuplicateHereCommand          = new RelayCommand(
            () => { if (SelectedTabIndex == TabDialogues && NodeKeysActive) DuplicateNodeCommand.Execute(null); else DuplicateActiveItem(); },
            () => SelectedTabIndex == TabDialogues && NodeKeysActive ? DuplicateNodeCommand.CanExecute(null) : DuplicateItemCommand.CanExecute(null));
        AddDialogueStartConditionCommand = new RelayCommand(AddDialogueStartCondition, () => CanEditDialogue);
        AddDialogueStartConditionGroupCommand = new RelayCommand(() => SelectedDialogue?.AddStartConditionGroup(), () => CanEditDialogue);
        AddNodeActionOnStartCommand   = new RelayCommand(AddNodeActionOnStart, () => SelectedNode != null);
        AddNodeActionOnFinishCommand  = new RelayCommand(AddNodeActionOnFinish, () => SelectedNode != null);
        AddNodeConditionCommand       = new RelayCommand(AddNodeCondition, () => SelectedNode != null);
        AddNodeConditionGroupCommand  = new RelayCommand(() => SelectedNode?.AddConditionGroup(), () => SelectedNode != null);

        AddActorCommand               = new RelayCommand(AddActor);
        RemoveActorCommand            = new RelayCommand(RemoveActor, () => SelectedActor != null || ActorTree.Selected is UnitFolderNode);
        AddActorExpressionCommand     = new RelayCommand(AddActorExpression, () => SelectedActor != null);
        AddActorOutfitCommand         = new RelayCommand(AddActorOutfit, () => SelectedActor != null);

        AddVariableCommand            = new RelayCommand(AddVariable);
        RemoveVariableCommand         = new RelayCommand(RemoveVariable, () => VariableTree.Selected != null || SelectedVariable != null);
        AddVariableFolderCommand      = new RelayCommand(AddVariableFolder);
        AddInitialValueCommand        = new RelayCommand(() => SelectedVariable?.AddInitialValue());
        AddSceneCommand               = new RelayCommand(AddScene);
        RemoveSceneCommand            = new RelayCommand(RemoveScene, () => SelectedScene != null || SceneTree.Selected is UnitFolderNode);
        AddGameSceneCommand           = new RelayCommand(AddGameScene);
        RemoveGameSceneCommand        = new RelayCommand(RemoveGameScene, () => SelectedGameScene != null);
        AddNpcCommand                 = new RelayCommand(AddNpc);
        RemoveNpcCommand              = new RelayCommand(RemoveNpc);
        AddWallpaperCommand           = new RelayCommand(AddWallpaper);
        AddEffectCommand              = new RelayCommand(AddEffect);
        RemoveEffectCommand           = new RelayCommand(RemoveEffect, () => SelectedEffect != null || EffectTree.Selected is UnitFolderNode);
        RemoveWallpaperCommand        = new RelayCommand(RemoveWallpaper, () => SelectedWallpaper != null || WallpaperTree.Selected is UnitFolderNode);
        AddMusicCommand               = new RelayCommand(AddMusic);
        RemoveMusicCommand            = new RelayCommand(RemoveMusic, () => SelectedMusic != null || MusicTree.Selected is UnitFolderNode);
        AddSfxCommand                 = new RelayCommand(AddSfx);
        AddQuestCommand               = new RelayCommand(AddQuest);
        AddVanillaQuestCommand        = new RelayCommand(AddVanillaQuest);
        RenameQuestTaskCommand        = new RelayCommand(RenameQuestTask, () => SelectedQuest?.SelectedTask != null);
        RenameQuestCommand            = new RelayCommand(() => { if (SelectedTabIndex == TabQuests) RenameRuntimeName(); }, () => SelectedQuest != null);
        EditRuntimeNameCommand        = new RelayCommand(RenameRuntimeName);
        RemoveQuestCommand            = new RelayCommand(RemoveQuest,
                                            () => (SelectedQuest != null && !SelectedQuest.ShowsVanillaPanel)
                                                  || QuestTree.Selected is UnitFolderNode);
        RemoveVanillaQuestCommand     = new RelayCommand(RemoveVanillaQuest, () => SelectedVanillaQuest != null);        RemoveSfxCommand              = new RelayCommand(RemoveSfx, () => SelectedSfx != null || SfxTree.Selected is UnitFolderNode);
        PlaySfxCommand                = new RelayCommand(
            p => PlaySfx(p as SfxViewModel ?? SelectedSfx),
            p => CanPlaySfx(p as SfxViewModel ?? SelectedSfx));
        StopSfxCommand                = new RelayCommand(_ => _sfxPreview.Stop());
        PlayMusicCommand              = new RelayCommand(
            p => PlayMusic(p as MusicViewModel ?? SelectedMusic),
            p => CanPlayMusic(p as MusicViewModel ?? SelectedMusic));
        StopMusicCommand              = new RelayCommand(_ => _sfxPreview.Stop());
        var previewThread = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _sfxPreview.PlayingChanged += (_, _) =>
        {
            if (previewThread.CheckAccess()) PreviewPlayingChanged();
            else previewThread.BeginInvoke(new Action(PreviewPlayingChanged));
        };

        AddIntegrationRuleCommand      = new RelayCommand(AddIntegrationRule);
        AddIntegrationFolderCommand    = new RelayCommand(AddIntegrationFolder);
        // Enabled for a selected folder too (deleting one lifts its contents),
        // mirroring RemoveVariableCommand.
        RemoveIntegrationRuleCommand   = new RelayCommand(RemoveIntegrationRule,
            () => IntegrationTree.Selected != null || SelectedIntegrationRule != null);
        AddActionSetCommand    = new RelayCommand(AddActionSet);
        RemoveActionSetCommand = new RelayCommand(RemoveActionSet, () => ActionSetTree.Selected != null || SelectedActionSet != null);
        AddIntegrationConditionCommand = new RelayCommand(() => SelectedIntegrationRule?.AddCondition(),
                                                          () => SelectedIntegrationRule != null);
        AddIntegrationConditionGroupCommand = new RelayCommand(() => SelectedIntegrationRule?.AddConditionGroup(),
                                                          () => SelectedIntegrationRule != null);
        AddIntegrationActionCommand    = new RelayCommand(() => SelectedIntegrationRule?.AddAction(),
                                                          () => SelectedIntegrationRule != null);

        ValidateCommand               = new RelayCommand(() => Validate(), () => IsPackOpen);
        OpenRecentCommand             = new RelayCommand(p => OpenRecentPack((string)p!));
        RemoveRecentCommand           = new RelayCommand(p => RemoveRecentPack((string)p!));
        ApplyThemeCommand             = new RelayCommand(p =>
        {
            if (p is Services.ThemeDef theme) Services.ThemeManager.Apply(theme);
        });
        // Lets an action or condition row ask what type a variable is. The
        // rows are built from their own defs and have no path to the catalog,
        // and this is the one place that owns both.
        NodeActionViewModel.VariableKindLookup = KindOfVariable;
        NodeConditionViewModel.VariableKindLookup = KindOfVariable;

        TutorialRunner                = new TutorialRunner(this);
        // Tutorials is a snapshot joined against saved progress, so it has to be
        // re-read when a run ends — otherwise a finished tutorial keeps saying
        // Start until the editor is restarted.
        TutorialRunner.Ended         += () =>
        {
            OnPropertyChanged(nameof(Tutorials));
            // The list is bound through the grouped view, so that is the
            // one the window is actually watching.
            OnPropertyChanged(nameof(TutorialsView));
            RaiseHomeLearning();
        };
        // A step on the ModForge tab is about its Home page (the pack's language, Validate): shown, not the
        // page or the search the author left it on.
        TutorialRunner.StepChanged   += s =>
        {
            if (s.Tab != MainTab.ModForge) return;
            if (IsDocSearchActive) DocQuery = "";
            HomePage = HomePage.Home;
        };
        StartTutorialCommand          = new RelayCommand(p =>
        {
            var def = p as SMSModForge.Tutorials.TutorialDef
                   ?? (p as TutorialListItem)?.Def;
            if (def != null) TutorialRunner.Start(def);
        });
        // The start page's "Learn ModForge" (1.10.0): the first tutorial on the ladder, which makes its pack.
        StartFirstTutorialCommand     = new RelayCommand(() =>
        {
            var first = SMSModForge.Tutorials.TutorialCatalog.All.Where(t => t.IsOnLadder).OrderBy(t => t.Level).FirstOrDefault();
            if (first != null) TutorialRunner.Start(first);
        });
        // What follows a tutorial: the next on the ladder (1.10.0, "Next: ..." on its last step).
        TutorialRunner.FollowingTutorial = done => done.IsOnLadder
            ? SMSModForge.Tutorials.TutorialCatalog.All.Where(t => t.IsOnLadder && t.Level > done.Level).OrderBy(t => t.Level).FirstOrDefault()
            : null;
        ClearDocSearchCommand         = new RelayCommand(() => DocQuery = "");
        ApplyPreviewQualityCommand    = new RelayCommand(p =>
        {
            if (p is Services.PreviewQualityDef q) Services.PreviewQualityManager.Apply(q);
        });
        ApplyPreviewBackdropCommand   = new RelayCommand(p =>
        {
            if (p is Services.PreviewBackdropDef d) Services.PreviewBackdropManager.Apply(d);
        });
        ApplyPreviewRendererCommand   = new RelayCommand(p =>
        {
            if (p is Services.PreviewRendererDef d) Services.PreviewRendererManager.Apply(d);
        });

        // Alphabetical display order for every tab's left-hand record list.
        // View-layer only — the model collections (and the saved JSON order)
        // keep creation order; live sorting re-slots records as they're
        // renamed. Sort by the SAME property each list displays
        // (DisplayMemberPath) so the visible order is actually alphabetical:
        // most lists show "Display" (e.g. "Bedroom (MyRoom)"),
        // not the raw key. MapButtons is intentionally absent — it's an
        // inline editor list, not a selectable left-hand record list, and
        // live-sorting it would reorder rows mid-edit.
        ViewSort.Alphabetical(Characters, nameof(CharacterViewModel.Name));
        ViewSort.Alphabetical(Places, nameof(PlaceViewModel.Display));
        ViewSort.Alphabetical(VanillaExtensions, nameof(VanillaPlaceExtensionViewModel.Display));
        ViewSort.Alphabetical(Dialogues, nameof(DialogueViewModel.Display));
        ViewSort.Alphabetical(Actors, nameof(ActorViewModel.Display));
        ViewSort.Alphabetical(Variables, nameof(PackVariableViewModel.Name));
        ViewSort.Alphabetical(Scenes, nameof(SceneViewModel.Display));
        ViewSort.Alphabetical(Wallpapers, nameof(WallpaperViewModel.Display));
        ViewSort.Alphabetical(Effects, nameof(EffectViewModel.Display));
        ViewSort.Alphabetical(Music, nameof(MusicViewModel.Display));
        ViewSort.Alphabetical(Sfx, nameof(SfxViewModel.Display));
        ViewSort.Alphabetical(Quests, nameof(QuestViewModel.Display));
        ViewSort.Alphabetical(IntegrationRules, nameof(UpdateRuleViewModel.Display));
        ViewSort.Alphabetical(ActionSets, nameof(ActionSetViewModel.Display));

        LoadRecentFiles();
        RecentFiles.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(RecentPacks));
            _knownPackIds = null;
            OnPropertyChanged(nameof(KnownPackIds));
        };
        // A person starts on the start page, no pack open; the harness on an untitled pack ready to edit, as every
        // test written before the start page expects - unless a test of the start page asks for the real start.
        _untitledOpen = Services.TestMode.Active && !Services.TestMode.StartsWithNoPack;
        RebindCharacters();
        RebindPlaces();
        RebindVanillaExtensions();
        RebindMapButtons();
        RebindDialogues();
        RebindActors();
        RebindVariables();
        RebindScenes();
        RebindNpcs();
        RebindWallpapers();
        RebindEffects();
        RebindMusic();
        RebindSfx();
        RebindIntegrationRules();
        RebindActionSets();
        RebindQuests();
        RebuildTargetOptions();
        RebuildVanillaSourceOptions();
        RebuildWorldMapDistrictOptions();
        RebuildVanillaFrameOptions();
        RebuildDialogueRoomTalkOptions();
        RebuildLevelOptions();
        RebuildActorAndBustOptions();
        RebuildVariableNameOptions();
        RebuildSceneOptions();
        RebuildNpcOptions();

        // Baseline snapshot: a freshly-opened editor (empty starter pack) is
        // "clean", so closing without edits won't prompt.
        MarkSaved();
        Undo.Reset();
    }

    private void RebindCharacters()
    {
        Reshow(Characters, Pack.Characters, c => c.Model, c => HookSpeaker(new CharacterViewModel(c, () => Characters)));
        // Whoever is picked stays picked while they are still there.
        if (SelectedCharacter == null || !Characters.Contains(SelectedCharacter))
            SelectedOutfit = Characters.FirstOrDefault()?.Outfits.FirstOrDefault();
    }

    private void RebindPlaces()
    {
        Reshow(Places, Pack.Places, p => p.Model, p => new PlaceViewModel(p), made: p => p.WatchDisplayName(() => Places.Select(x => x.Key)));
        PlaceTree.Build(Places);
        // The place picked stays picked while it is still there - and none is picked over an extension that is.
        bool extensionPicked = SelectedVanillaExtension != null && VanillaExtensions.Contains(SelectedVanillaExtension);
        if (SelectedPlace == null ? !extensionPicked : !Places.Contains(SelectedPlace)) SelectedPlace = Places.FirstOrDefault();
    }

    private void RebindVanillaExtensions()
    {
        // The VM seeds itself from the vanilla catalog on construction, so the
        // GameObjects list and preview show the level as it really is. Untouched
        // bound nodes are pruned again on save, so this can't grow the manifest.
        Reshow(VanillaExtensions, Pack.VanillaExtensions, v => v.Model, v => new VanillaPlaceExtensionViewModel(v));
        if (SelectedVanillaExtension != null && !VanillaExtensions.Contains(SelectedVanillaExtension))
        {
            SelectedVanillaExtension = null;
            if (SelectedPlace == null) SelectedPlace = Places.FirstOrDefault();
        }
        // The levels still free follow the extensions there are now, also while the one picked stays picked: an
        // extension taken back left its level off the list until another was picked.
        RebuildVanillaSourceOptions();
        RebindUis();
    }

    private void RebindMapButtons()
    {
        Reshow(MapButtons, Pack.MapButtons, b => b.Model, b => new MapButtonViewModel(b, RemoveMapButtonVm));
        if (SelectedMapButton != null && !MapButtons.Contains(SelectedMapButton)) SelectedMapButton = null;
        // The map's look beside them (2.0.0): a pack read back from a step or a file holds a new one.
        Pack.MapLook ??= new MapLookDef();
        if (!ReferenceEquals(MapLook.Model, Pack.MapLook))
        {
            MapLook = new MapLookViewModel(Pack.MapLook);
            OnPropertyChanged(nameof(MapLook));
        }
        RebindGameMapButtons();
    }

    /// <summary>
    /// Builds the World Map district picker once at construction time.
    /// Districts are baked into the base game; the list never changes.
    /// </summary>
    private void RebuildWorldMapDistrictOptions()
    {
        WorldMapDistrictOptions.Clear();
        foreach (var d in WorldMapDistricts.All.OrderBy(d => d.DisplayName, System.StringComparer.OrdinalIgnoreCase))
            WorldMapDistrictOptions.Add(new NavigatorTargetOption(
                Token: d.GoName,
                DisplayLabel: d.DisplayName));
    }

    /// <summary>
    /// The vanilla places this pack may still extend: everything it does not
    /// already have an extension for, plus whichever the selected one is using
    /// so its own choice does not disappear from its own dropdown.
    /// <para/>
    /// Two extensions of one place are two sets of instructions for one level,
    /// applied in an order an author can neither see nor control. Taking the
    /// used ones off the list is cheaper than explaining that afterwards.
    /// <para/>
    /// In-place sync, never Clear — see <see cref="SyncOptions"/>. This used to
    /// run once at construction, where a Clear was harmless; now that it reruns
    /// whenever a source changes, a Clear empties the bound combo, which hands
    /// null back through the two-way binding and wipes the very Source that was
    /// just set.
    /// </summary>
    private void RebuildVanillaSourceOptions()
    {
        var taken = VanillaExtensions
            .Where(v => v != SelectedVanillaExtension)
            .Select(v => v.Source)
            .ToHashSet(System.StringComparer.OrdinalIgnoreCase);

        var desired = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var v in VanillaPlaces.All.OrderBy(v => v.DisplayName, System.StringComparer.OrdinalIgnoreCase))
        {
            string token = $"vanilla:{v.GoName}";
            if (taken.Contains(token)) continue;
            desired.Add(new NavigatorTargetOption(
                Token: token,
                DisplayLabel: $"{v.DisplayName} ({v.GoName})"));
        }
        SyncOptions(VanillaSourceOptions, desired);
    }

    /// <summary>
    /// Rebuilds <see cref="AllTargetOptions"/> from the vanilla catalog plus
    /// the current pack's authored places. The Places editor's target combo
    /// is bound to this list. Re-run after every place add/remove/rename
    /// (Place keys feed into the <c>self:&lt;key&gt;</c> options).
    /// </summary>
    public void RebuildTargetOptions()
    {
        var targetOpts = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var v in VanillaPlaces.All)
            targetOpts.Add(new NavigatorTargetOption(
                Token: $"vanilla:{v.GoName}",
                DisplayLabel: Loc.F("target.vanilla", "name", v.DisplayName, "id", v.GoName)));
        foreach (var p in Places)
            targetOpts.Add(new NavigatorTargetOption(
                Token: $"self:{p.Key}",
                DisplayLabel: Loc.F("target.inPack", "pack", OptionGroups.PackName, "name", p.DisplayName, "id", p.Key)));
        // In-place sync, never Clear — see SyncOptions. This reruns on every
        // place add/remove/rename while navigator-button target combos are
        // bound to it, so a Clear would blank their authored targets.
        SyncOptions(AllTargetOptions,
            targetOpts.OrderBy(t => t.DisplayLabel, System.StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>
    /// Offer to save before something replaces the current pack. Returns false
    /// when the caller should abandon what it was about to do.
    /// <para/>
    /// Closing the window has always asked this; New and Open never did, so
    /// either one silently discarded an afternoon's work. The tutorial even
    /// promised otherwise — "anything unsaved will be offered back to you
    /// first" — which was true of nothing.
    /// <para/>
    /// Save is routed through the normal command, so a never-saved pack still
    /// gets its Save-As dialog. If that is cancelled the changes are still
    /// pending, and the answer is no: the same reasoning the close guard uses.
    /// </summary>
    /// <summary>
    /// Commits whatever is being typed into a box that writes only when it is
    /// left - wired by the window. A menu item does not take the keyboard from
    /// the box it is clicked over, so without this an edit still in one was
    /// not yet in the pack: opening a recent pack saw nothing unsaved, asked
    /// nothing, and the edit was gone.
    /// </summary>
    public Action? CommitEditsInProgress { get; set; }

    /// <summary>
    /// Asks the mask studio, when one is open, to close before anything replaces
    /// the pack under it (1.9.0): its strokes are saved, thrown away or kept -
    /// false when the author chose to stay. Set by the window.
    /// </summary>
    public Func<bool>? LeaveMaskStudio { get; set; }

    private bool ConfirmDiscardChanges(string question)
    {
        if (LeaveMaskStudio != null && !LeaveMaskStudio()) return false;
        // What is being typed counts as unsaved, as soon as it is typed.
        CommitEditsInProgress?.Invoke();
        CommitPendingRenames();
        if (!HasUnsavedChanges) return true;

        // Cancel under the harness: a test that has edited a pack must not be
        // able to lose it to a prompt nobody answered.
        var choice = Ask(
            Loc.T(question),
            Loc.T("unsaved.title"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        switch (choice)
        {
            case MessageBoxResult.Yes:
                SavePackCommand.Execute(null);
                return !HasUnsavedChanges;   // save cancelled / failed
            case MessageBoxResult.No:
                return true;                 // discard deliberately
            default:
                return false;                // Cancel, and anything else
        }
    }

    /// <summary>Whether a pack variable of this name is declared as a Bool.
    /// Read by the action / condition rows to decide between a tick box and a
    /// text field for its value.</summary>
    private bool IsBoolVariable(string name)
        => KindOfVariable(name, vanilla: false) == Model.VariableKind.YesNo;

    /// <summary>
    /// What kind a variable is, on whichever side a row is reading from.
    /// <para/>
    /// The pack's own are declared, so their type is whatever the author said.
    /// The game's are read out of the shipped catalogue, which is where this
    /// gained its second half: a vanilla Boolean used to get a text box and no
    /// note, because nothing asked the catalogue.
    /// </summary>
    private Model.VariableKind KindOfVariable(string name, bool vanilla)
        => Model.VariableTypes.Of(name, vanilla, PackVariableTypeOf);

    /// <summary>The declared type of one of the pack's own, or null for a name
    /// this pack does not have.</summary>
    private Model.PackVariableType? PackVariableTypeOf(string name)
    {
        foreach (var v in Variables)
            if (string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
                return v.Type;
        return null;
    }

    /// <summary>How far along each of the pack's translations is, worked out
    /// when the pack opens rather than when the translations window does
    /// (1.6.3). See <see cref="Services.Translation.TranslationSummaryCache"/>.</summary>
    public Services.Translation.TranslationSummaryCache TranslationSummaries { get; } = new();

    /// <summary>
    /// Whether a pack is open (1.10.0): until one is, the editor shows only its menus and the start page - New,
    /// Open and the packs opened lately (the author: "Locking the UI until there's a modpack open"). A pack opened
    /// from a folder, or made by New (which makes its folder at once); under the harness also the untitled pack
    /// every test starts on.
    /// </summary>
    public bool IsPackOpen => PackRoot != null || _untitledOpen;

    private bool _untitledOpen;

    /// <summary>The packs opened lately, for the start page: newest first, each with its name and whether it is
    /// still there.</summary>
    public IReadOnlyList<RecentPackRow> RecentPacks => RecentFiles.Select(p => new RecentPackRow(p)).ToList();

    /// <summary>
    /// Asks where a new pack goes and what it is called (the window's: a small window with both), or null when
    /// the author changed their mind. Unset under the harness unless a test sets it.
    /// </summary>
    public Func<(string Folder, string Name)?>? ChooseNewPack { get; set; }

    /// <summary>
    /// A new pack: its name and folder asked for first, the folder made and the pack saved in it at once, and that
    /// pack opened - an empty one with somewhere to save from the start (1.10.0). A folder that already holds
    /// anything gets a folder of the pack's name inside it (Model.NewPackPlace). Under the harness with nobody to
    /// ask, the untitled pack every test before the start page starts on.
    /// </summary>
    private void NewPack()
    {
        if (!ConfirmDiscardChanges("unsaved.beforeNewPack")) return;
        if (ChooseNewPack == null && Services.TestMode.Active)
        {
            NewUntitled();
            return;
        }
        if (ChooseNewPack?.Invoke() is not { } chosen || string.IsNullOrWhiteSpace(chosen.Name)) return;
        MakePack(chosen.Folder, chosen.Name);
    }

    /// <summary>
    /// A new pack called <paramref name="name"/>, saved at once in <paramref name="folder"/> (or a folder of its
    /// own inside it, when that one already holds other things - NewPackPlace), and opened. What New does once its
    /// window is answered, and what a tutorial's "Do it for me" does (1.10.0). Unsaved work is asked about first.
    /// False when nothing was made.
    /// </summary>
    internal bool MakePack(string folder, string name, bool askFirst = false)
    {
        if (askFirst && !ConfirmDiscardChanges("unsaved.beforeNewPack")) return false;
        name = name.Trim();
        string dir = Model.NewPackPlace.Where(folder, name);
        try
        {
            Directory.CreateDirectory(dir);
            PackRepository.Save(PackRepository.CreateEmpty(name), dir);
        }
        catch (Exception ex)
        {
            Tell(ex.Message, Loc.T("newPack.failed.title"), MessageBoxImage.Error);
            return false;
        }
        // Asked already: a second "discard your changes?" for the same New would be one too many.
        OpenPackFromPath(dir, askedAlready: true);
        return PackRoot != null;
    }

    private void NewUntitled()
    {
        DropEditingLanguage();
        TranslationSummaries.Forget();
        Pack = PackRepository.CreateEmpty("Untitled");
        PackRoot = null;
        PackRepository.ActivePack = Pack;
        PackRepository.ActivePackRoot = null;
        _untitledOpen = true;
        OnPropertyChanged(nameof(IsPackOpen));
        NewerForgeVersion = null;
        RebindAll();
        MarkSaved();
        Undo.Reset();
    }

    /// <summary>Re-fans out the entire Pack into ViewModels + option lists. Called after New / Open.</summary>
    private void RebindAll()
    {
        RebindCharacters();
        RebindPlaces();
        RebindVanillaExtensions();
        RebindMapButtons();
        RebindDialogues();
        RebindActors();
        RebindVariables();
        RebindScenes();
        RebindNpcs();
        RebindWallpapers();
        RebindEffects();
        RebindMusic();
        RebindSfx();
        RebindIntegrationRules();
        RebindActionSets();
        RebindQuests();
        RebuildOptionsAfterRebind();
    }

    /// <summary>The lists of names the tabs read from one another, and what is read straight off the pack: made
    /// again after the tabs' own lists are (all of them, or those an undo put back).</summary>
    private void RebuildOptionsAfterRebind()
    {
        RebuildTargetOptions();
        RebuildDialogueRoomTalkOptions();
        RebuildLevelOptions();
        RebuildActorAndBustOptions();
        RebuildVariableNameOptions();
        RebuildSceneOptions();
        RebuildNpcOptions();
        RebuildGameObjectNameOptions();
        // Seed the overlay list (no node selected yet → all-overlays fallback) so
        // the Set-Active row's Overlay category isn't empty before a node is picked.
        RebuildSelectedNodeOverlayOptions();

        // Anything read straight off the pack rather than through a child view
        // model. The version is the one that showed: a pack given 0.1.0 by the
        // migration still displayed whatever the box had, so the field and the
        // file disagreed the moment a pack was opened.
        RefreshPackVersionDisplay();
        RaisePackIcon();
    }

    /// <summary>
    /// Re-read the pack's version into the field.
    /// <para/>
    /// Called wherever the version can move without the author typing it -
    /// loading a pack the migration numbered, and a save that bumped it. The
    /// field is the source of truth an author reads, so it has to follow the
    /// pack rather than the other way round.
    /// </summary>
    private void RefreshPackVersionDisplay()
    {
        OnPropertyChanged(nameof(PackVersionText));
        OnPropertyChanged(nameof(PackVersionIsValid));
        OnPropertyChanged(nameof(HasPack));
        OnPropertyChanged(nameof(AutoVersionNote));
        OnPropertyChanged(nameof(PackLanguage));
        // The first entry names the pack's own language.
        RefreshEditingLanguageOptions();
    }

    private void OpenPack()
    {
        // No file picker under the test harness: answered as a cancel (CLAUDE.md).
        if (Services.TestMode.Active) return;
        var dialog = new OpenFileDialog
        {
            Filter = Loc.T("open.filter") + "|modpack.json;bustpack.json|" + Loc.T("common.allFiles") + "|*.*",
            Title = Loc.T("open.title"),
        };
        // Reopen where the last pack was opened from (independent of the Export
        // cache); first run leaves it at the OS default.
        var lastOpen = Services.DialogFoldersService.Get(Services.DialogFoldersService.Key.Open);
        if (lastOpen != null) dialog.InitialDirectory = lastOpen;

        if (Services.TestMode.Active) return;   // no picker, and nobody to use it
        if (dialog.ShowDialog() != true) return;
        var dir = Path.GetDirectoryName(dialog.FileName)!;
        Services.DialogFoldersService.Set(Services.DialogFoldersService.Key.Open, dir);
        OpenPackFromPath(dir);
    }

    /// <summary>
    /// Open the pack in <paramref name="dir"/>.
    /// <para/>
    /// Internal rather than private so the harness can open a real pack from a
    /// real folder - which is the only way to test what an author sees when a
    /// migration changes something on the way in.
    /// </summary>
    /// <summary>
    /// The ModForge that last saved the open pack, when it is newer than this
    /// one; null otherwise. Saving such a pack here would lose what the newer
    /// one added, so the author is told on opening and asked before a save.
    /// Cleared by a save (the pack is then this version's) and by a new pack.
    /// </summary>
    public string? NewerForgeVersion
    {
        get => _newerForgeVersion;
        private set { _newerForgeVersion = value; OnPropertyChanged(); }
    }
    private string? _newerForgeVersion;

    internal void OpenPackFromPath(string dir) => OpenPackFromPath(dir, askedAlready: false);

    private void OpenPackFromPath(string dir, bool askedAlready)
    {
        // Guarded HERE rather than in each caller: the Open dialog and the
        // recent list both land here, and so will anything added later.
        if (!askedAlready && !ConfirmDiscardChanges("unsaved.beforeOpening")) return;

        try
        {
            DropEditingLanguage();
            Pack = PackRepository.Load(dir);
            var migration = PackRepository.LastMigration;

            // PackRoot first: the active root is read by anything that has to
            // look at a FILE the pack names, and setting it before PackRoot
            // moved published the folder we were leaving.
            PackRoot = dir;
            PackRepository.ActivePack = Pack;
            PackRepository.ActivePackRoot = PackRoot;

            RecordRecentFile(dir);
            RebindAll();
            Validate();
            MarkSaved();
            Undo.Reset();

            // Every translation's standing, worked out now and in the
            // background, so the translations window opens without the wait.
            TranslationSummaries.Forget();
            try { TranslationSummaries.Warm(Pack, PackRoot); }
            catch (Exception) { /* worked out when the window asks instead */ }

            // Said after the pack is on screen, so the author reads it with
            // the thing it describes in front of them. Nothing has been
            // written at this point - the file is still exactly as they left
            // it until they choose to save.
            // Not under the harness: this is a modal, and a modal raised by a
            // test stops the whole suite dead on somebody's screen waiting for
            // a click nobody is there to give. See Services.TestMode.
            if (migration != null && migration.Migrated && !Services.TestMode.Active)
                Tell(migration.Describe(), Loc.T("open.migrated.title"), MessageBoxImage.Information);

            // A pack last saved by a newer ModForge (1.9.0): this one cannot show
            // what that one added, and saving here drops it - an older editor
            // reads past every field it does not know and writes the pack again
            // without them. Said once now, and asked again before a save.
            NewerForgeVersion = Shared.ForgeVersion.Compare(Pack.ForgeVersion ?? "", Shared.ForgeVersion.Current) > 0
                ? Pack.ForgeVersion : null;
            if (NewerForgeVersion != null)
                Tell(Loc.F("open.newerPack", "pack", NewerForgeVersion, "editor", Shared.ForgeVersion.Current),
                     Loc.T("open.newerPack.title"), MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            Tell(ex.Message, Loc.T("open.failed.title"), MessageBoxImage.Error);
        }
    }

    private void OpenRecentPack(string path)
    {
        if (!Directory.Exists(path))
        {
            Tell(Loc.F("open.folderGone", "folder", path), Loc.T("open.failed.title"), MessageBoxImage.Warning);
            return;
        }
        OpenPackFromPath(path);
    }

    /// <summary>
    /// Take one pack off File ▸ Recent files (the author, after 1.8.0: "a
    /// small x to recent opened packs so we can remove them from the list").
    /// The row goes at once and the menu stays open, so several can go in a
    /// row; the pack's folder is left exactly as it was.
    /// </summary>
    private void RemoveRecentPack(string path)
    {
        RecentFilesService.Remove(path);
        var shown = RecentFiles.FirstOrDefault(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        if (shown != null) RecentFiles.Remove(shown);
    }

    private void LoadRecentFiles()
    {
        RecentFiles.Clear();
        foreach (var p in RecentFilesService.Load()) RecentFiles.Add(p);
    }

    private void RecordRecentFile(string path)
    {
        RecentFilesService.Add(path);
        LoadRecentFiles();
        Services.EditorPrefs.LastPack = path;
        OnPropertyChanged(nameof(LoadPackOnStart));
        OnPropertyChanged(nameof(CanChooseLoadPackOnStart));
    }

    /// <summary>
    /// "Load this pack on start" (the author, 1.9.0), on File and on the
    /// ModForge tab: whether the editor opens the pack it last loaded as it
    /// starts. Ticked once any pack has been loaded, until it is unticked -
    /// which then holds for other packs too, until it is ticked again. Shown
    /// unticked while no pack was ever loaded, there being none to open.
    /// </summary>
    public bool LoadPackOnStart
    {
        get => Services.EditorPrefs.LoadPackOnStart && Services.EditorPrefs.LastPack.Length > 0;
        set
        {
            if (value == LoadPackOnStart) return;
            Services.EditorPrefs.LoadPackOnStart = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Only with a pack that is in a folder: "this pack" is the one
    /// the editor would open, and an unsaved one has nowhere to open from.</summary>
    public bool CanChooseLoadPackOnStart => !string.IsNullOrEmpty(PackRoot);

    /// <summary>
    /// Open the pack loaded last, as the editor starts, when "Load this pack on
    /// start" is on. Never in a test run (the tests' editor must not open
    /// anybody's pack), never over a pack already open, and not a pack the
    /// editor did not survive opening at the last start - that one is said and
    /// left. A pack that is no longer where it was is said in passing.
    /// </summary>
    public void OpenPackOnStart()
    {
        if (Services.TestMode.Active) return;
        var (open, say, warn) = PackToOpenOnStart();
        if (warn.Length > 0) Tell(warn, Loc.T("start.packNotReopened.title"), MessageBoxImage.Warning);
        if (say.Length > 0) Notify(say);
        if (open == null) return;
        Services.EditorPrefs.StartLoadPending = open;
        try { OpenPackFromPath(open); }
        finally { Services.EditorPrefs.StartLoadPending = ""; }
    }

    /// <summary>
    /// What <see cref="OpenPackOnStart"/> does, decided: the folder to open
    /// (null for none), a passing notice, a warning. Clears a pending start
    /// left by a start that did not survive, as it reads it.
    /// </summary>
    internal (string? Open, string Say, string Warn) PackToOpenOnStart()
    {
        if (PackRoot != null) return (null, "", "");
        string last = Services.EditorPrefs.LastPack;
        if (!Services.EditorPrefs.LoadPackOnStart || last.Length == 0) return (null, "", "");

        string pending = Services.EditorPrefs.StartLoadPending;
        if (pending.Length > 0)
        {
            Services.EditorPrefs.StartLoadPending = "";
            if (string.Equals(pending, last, StringComparison.OrdinalIgnoreCase))
                return (null, "", Loc.F("start.packNotReopened", "path", last));
        }
        if (!File.Exists(Path.Combine(last, PackRepository.ManifestFileName))
            && !File.Exists(Path.Combine(last, PackRepository.LegacyManifestFileName)))
            return (null, Loc.F("start.packGone", "path", last), "");
        return (last, "", "");
    }

    /// <summary>
    /// Raised after a successful <see cref="SavePack"/> (manifest written to
    /// disk). The view subscribes to flash a brief "Saved" indicator; nothing in
    /// the VM depends on it, so it's safe for there to be no subscribers.
    /// </summary>
    public event EventHandler? Saved;

    /// <summary>Save to <see cref="PackRoot"/>. Returns false when the save
    /// didn't happen (failed, or the user cancelled the Save-as it fell back
    /// to) so callers that chain off a save — Export — can bail.</summary>
    /// <summary>
    /// Decide what version this save carries, and stop if the author is going
    /// backwards without meaning to.
    /// <para/>
    /// The bump is worked out from the manifest about to be written against the
    /// one written last time, so it describes what actually lands on disk
    /// rather than what the editor happens to be holding. Nothing is written
    /// here; returning false leaves the pack exactly as it was.
    /// </summary>
    private bool SettleVersionBeforeWriting()
    {
        var current = Pack.PackVersion;

        // Going backwards is nearly always a typo, and it is the one version
        // mistake a player will actually notice - their copy claims to be
        // newer than the one being shipped.
        if (Services.EditorPrefs.WarnOnLowerVersion && !Services.TestMode.Active
            && _versionOnDisk != null && current < _versionOnDisk.Value)
        {
            var answer = Ask(
                Loc.F("save.versionBackwards", "saved", _versionOnDisk, "new", current),
                Loc.T("save.versionBackwards.title"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.Yes);
            if (answer != MessageBoxResult.Yes) return false;
        }

        // A save does not move the version, and no arrangement of saves does.
        // A version identifies a RELEASE - what players got - and saving is
        // something an author does forty times an afternoon while nothing has
        // been released at all. Publishing is the event that moves it; see
        // PublishPack and PublishRecord.
        return true;
    }

    /// <summary>What the manifest on disk says, so a hand-typed change can be
    /// told from the version this session started with.</summary>
    private Model.PackVersion? _versionOnDisk;

    /// <summary>
    /// The pack's version, as the author types it.
    /// <para/>
    /// Kept as text rather than as three boxes: a version is one thing an
    /// author thinks of as "1.2.0", and typing it is faster than three
    /// spinners. Anything that is not three numbers is simply not stored,
    /// so a half-typed "1." on the way to "1.3.0" does not blank the field.
    /// </summary>
    public string PackVersionText
    {
        get => Pack.Version;
        set
        {
            if (Pack.Version == value) return;
            Pack.Version = value ?? "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(PackVersionIsValid));
            OnPropertyChanged(nameof(HasUnsavedChanges));
        }
    }

    /// <summary>
    /// The language the pack's own words are written in. What its
    /// translations are made from, what a player without a translation into
    /// their language reads, and what the machine translator is told.
    /// <para/>
    /// Not while a translation is being edited: the pack's own words are
    /// packed away then, and deciding what language they are in while looking
    /// at another one invites choosing the one on screen.
    /// </summary>
    public string PackLanguage
    {
        get => Pack.OwnLanguage;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || IsEditingTranslation
                || string.Equals(value, Pack.OwnLanguage, StringComparison.OrdinalIgnoreCase)) return;
            Pack.Language = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasUnsavedChanges));
            RefreshEditingLanguageOptions();
        }
    }

    /// <summary>Every language a pack can be written in, as its speakers name
    /// it. Built once: the list is the same for every pack.</summary>
    public IReadOnlyList<EditingLanguageOption> PackLanguageOptions => AllPackLanguages();
    // Made once, on whichever thread asks first - App starts it on a worker, as Windows' list of every language
    // takes most of half a second (UiDelayTests' profile).
    private static readonly Lazy<IReadOnlyList<EditingLanguageOption>> _packLanguageOptions =
        new(BuildPackLanguageOptions, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Every language a pack can be written in, each named as its
    /// own speakers write it - which is never translated, so a reader can find
    /// their language in the list whatever language the editor is in.</summary>
    internal static IReadOnlyList<EditingLanguageOption> AllPackLanguages()
        => _packLanguageOptions.Value;

    private static IReadOnlyList<EditingLanguageOption> BuildPackLanguageOptions()
    {
        // Every language Windows knows by itself, with Chinese split by script
        // - a reader of one cannot read the other, so "Chinese" alone would
        // leave the game guessing - and Brazilian Portuguese named as such,
        // being the code ModForge's own translation uses.
        var codes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in System.Globalization.CultureInfo.GetCultures(System.Globalization.CultureTypes.NeutralCultures))
        {
            string code = culture.Name;
            if (code.Length == 0 || code.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) continue;
            if (Shared.TextFile.IsKey(code) && TranslationFiles.NativeName(code) != null) codes.Add(code);
        }
        foreach (string code in new[] { "zh-Hans", "zh-Hant", "pt-BR" })
            if (TranslationFiles.NativeName(code) != null) codes.Add(code);

        return codes.Select(c => new EditingLanguageOption(c, TranslationFiles.NativeName(c) + "  (" + c + ")"))
                    .OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
    }

    /// <summary>Whether what is typed is a version at all — drives the field's
    /// warning, rather than refusing the keystroke.</summary>
    public bool PackVersionIsValid => Model.PackVersion.Parse(Pack.Version) != null;

    /// <summary>Whether there is a pack to have a version. The field is hidden
    /// otherwise: an empty editor has nothing to number.</summary>
    /// <summary>Whether saves move the version on their own — shown beside the
    /// field so the author knows why the number changed.</summary>
    public bool AutoVersionOn => Services.EditorPrefs.AutoVersion;

    /// <summary>
    /// The line under the version field explaining what saving will do to it.
    /// <para/>
    /// It changes once the allowance is used up, because "moved for you on
    /// save" stops being true at that point, and an author watching a number
    /// not move would reasonably conclude the feature was broken rather than
    /// finished for the day.
    /// </summary>
    public string AutoVersionNote =>
        Loc.T("home.autoVersionNote");

    public bool HasPack => PackRoot != null || Pack.Characters.Count > 0
                           || Pack.Dialogues.Count > 0 || Pack.Places.Count > 0;

    /// <summary>
    /// Say something to the author — and say nothing at all when there is no
    /// author, only the test harness.
    /// <para/>
    /// A modal raised from a test does not fail the run, it STOPS it: the box
    /// sits on the screen of whoever is running the suite, waiting for a click,
    /// and the whole thing looks like a hang. Every notice in this view model
    /// goes through here so that cannot happen again. See Services.TestMode,
    /// and the rule in CLAUDE.md.
    /// </summary>
    private static void Tell(string message, string title, MessageBoxImage icon)
    {
        if (Services.TestMode.Active) return;
        MessageBox.Show(message, title, MessageBoxButton.OK, icon);
    }

    /// <summary>
    /// Ask the author something, answering <paramref name="whenNobodyIsThere"/>
    /// under the harness.
    /// <para/>
    /// The default is chosen per question rather than globally: some of these
    /// should carry on unattended (a save proceeds) and some should not (an
    /// unsaved-changes discard is refused, so a test cannot lose a pack it was
    /// told to keep).
    /// </summary>
    private static MessageBoxResult Ask(string message, string title,
                                        MessageBoxButton buttons, MessageBoxImage icon,
                                        MessageBoxResult whenNobodyIsThere)
    {
        if (Services.TestMode.Active) return whenNobodyIsThere;
        return MessageBox.Show(message, title, buttons, icon);
    }

    // ── Same as the default outfit ───────────────────────────────────
    //
    // Most outfits of a character are the same bust in different clothes: the
    // mask, the blink frame and the mouth and expression prefixes are usually
    // the default outfit's, and typing them again by hand is where the typos
    // come from.

    public RelayCommand UseDefaultMaskCommand { get; }
    public RelayCommand UseDefaultBlinkCommand { get; }
    public RelayCommand UseDefaultMouthPrefixCommand { get; }
    public RelayCommand UseDefaultExpressionPrefixCommand { get; }

    private bool CanCopyFromDefault() => SelectedOutfit?.CanCopyFromDefaultOutfit == true;

    private bool CanUseDefaultParts() => SelectedOutfit?.CanUseDefaultParts == true;

    /// <summary>
    /// One of the three parts from the default outfit: its path, when the pack
    /// draws the default too; the game's own art for it, when the default is
    /// the bust the game gave one of its characters.
    /// </summary>
    private void UseDefaultPart(System.Func<OutfitViewModel, string> read, System.Action<OutfitViewModel, string> write)
    {
        var outfit = SelectedOutfit;
        var from = outfit?.DefaultOutfit;
        if (outfit == null || from == null || ReferenceEquals(from, outfit)) return;
        if (outfit.CanBorrowFromGameDefault) write(outfit, Shared.GameArt.From(from.GameObjectName));
        else if (outfit.CanCopyFromDefaultOutfit) write(outfit, read(from));
    }

    private void CopyFromDefault(System.Action<OutfitViewModel> copy)
    {
        var outfit = SelectedOutfit;
        var from = outfit?.DefaultOutfit;
        if (outfit == null || from == null || ReferenceEquals(from, outfit)) return;
        copy(from);
    }

    /// <summary>
    /// Point this outfit's mask at the default outfit's.
    /// <para/>
    /// Worth a warning where the other three are not, because a path is not a
    /// copy: both outfits then name the SAME file, and the mask painter writes
    /// to the file. Editing this outfit's mask afterwards edits the default
    /// outfit's too, and there is nothing on the row afterwards that says so.
    /// </summary>
    private void UseDefaultMask()
    {
        var outfit = SelectedOutfit;
        var from = outfit?.DefaultOutfit;
        if (outfit == null || from == null || ReferenceEquals(from, outfit)) return;

        // The game's own mask, for an outfit added to one of its characters
        // (1.6.3). Nothing to warn about: no file is shared - painting over it
        // makes one of the pack's own.
        if (outfit.CanBorrowFromGameDefault)
        {
            outfit.MaskSprite = Shared.GameArt.From(from.GameObjectName);
            return;
        }
        if (!outfit.CanCopyFromDefaultOutfit) return;

        var answer = Ask(
            Loc.F("outfits.sameMask.ask", "outfit", outfit.Key, "from", from.Key,
                  "mask", string.IsNullOrWhiteSpace(from.MaskSprite) ? Loc.T("outfits.sameMask.none") : from.MaskSprite),
            Loc.T("outfits.sameMask.title"),
            MessageBoxButton.OKCancel, MessageBoxImage.Warning,
            whenNobodyIsThere: MessageBoxResult.OK);
        if (answer != MessageBoxResult.OK) return;

        outfit.MaskSprite = from.MaskSprite;
    }

    internal bool SavePack()
    {
        // Any in-progress variable rename becomes real here: saving is a
        // commit point, so references get rewritten before the manifest is
        // written rather than being left dangling on disk.
        CommitPendingRenames();
        // Fold the current tree back into the model (catches a dialogue key
        // rename that happened without a tree mutation, so folder membership
        // — keyed by dialogue key — stays correct across a reload).
        SyncUnitFoldersToModel();
        // No root yet → Save-as. It sets PackRoot then re-enters this method,
        // so a non-null root afterwards means the save went through; a
        // cancelled dialog leaves it null.
        if (PackRoot is null) { SavePackAs(); return PackRoot != null; }
        // The translations follow any rename before the list of changes is
        // put together, so the list shows the lines that move.
        FileTranslationsWhereTheirTextsAre();
        // A pack a newer ModForge saved loses what that one added when this one
        // writes it: asked first. Unattended (the harness), the save goes ahead.
        if (NewerForgeVersion != null &&
            Ask(Loc.F("save.newerPack.ask", "pack", NewerForgeVersion, "editor", Shared.ForgeVersion.Current),
                Loc.T("save.newerPack.title"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                whenNobodyIsThere: MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return false;
        if (!ConfirmChangesBeforeWriting()) return false;
        if (!SettleVersionBeforeWriting()) return false;
        try
        {
            // The sounds edited in the SFX tab are made into the files the
            // game plays, and pointed at them, before the manifest that names
            // them is written.
            string savedBefore = _savedSnapshot;
            MakeEditedSounds();

            // In its own words, whatever is on screen. Saving while the Spanish
            // is up must not put the Spanish into the pack.
            string written;
            using (OwnWords()) written = PackRepository.Save(Pack, PackRoot);
            NewerForgeVersion = null;   // the pack is this version's now
            ClearSoundsNoLongerMade(savedBefore);
            WriteEditingLanguage();
            // The text just written is the pack as the checks read it and as "unsaved" compares against: nothing
            // above changes the pack, so it is not written out again for each (2.0.0).
            Validate(written);
            MarkSavedAs(written);
            foreach (var ext in VanillaExtensions) ext.RefreshChangeIndicator();
            Saved?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (Exception ex)
        {
            Tell(ex.Message, Loc.T("save.failed.title"), MessageBoxImage.Error);
            return false;
        }
    }

    /// <summary>
    /// Make every sound edited in the SFX and Music tabs into the files the
    /// game plays, over the recordings they were made from, and put back the
    /// recordings no edit uses any more (<see cref="Services.Audio.SfxEdits"/>).
    /// One that cannot be made - its recording unreadable - is said, and the
    /// save goes on: the rest of the pack is no less worth keeping.
    /// </summary>
    private void MakeEditedSounds()
    {
        if (PackRoot == null || !Services.Audio.SfxEdits.HasWork(Pack, PackRoot)) return;
        try
        {
            Services.Audio.SfxEdits.RenderAll(Pack, PackRoot);
        }
        catch (Exception ex)
        {
            Tell(Loc.F("sfxEdit.renderFailed", "error", ex.Message), Loc.T("save.failed.title"), MessageBoxImage.Warning);
        }
    }

    /// <summary>Delete the files made for edited sounds that no sound plays any
    /// more - only ever files the editor made, in an <c>edited</c> folder.</summary>
    private void ClearSoundsNoLongerMade(string savedBefore)
    {
        if (PackRoot == null) return;
        foreach (string rel in Services.Audio.SfxEdits.Stale(savedBefore, Pack, PackRoot))
        {
            try { File.Delete(Services.Audio.SfxEdits.Abs(PackRoot, rel)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Shows the change list and returns whether the write should go ahead.
    /// <para/>
    /// Deliberately the LAST thing before the write, after the folder syncs and
    /// the pending variable rename have been folded into the model — those are
    /// part of what a save commits, so a list assembled before them would omit
    /// real changes. The diff is between the last saved snapshot and exactly
    /// what <see cref="PackRepository.Save"/> is about to serialize, so it can't
    /// drift from the file.
    /// <para/>
    /// Returns true unchanged when the prompt is switched off, when no UI is
    /// attached, or when nothing differs — re-saving an unmodified pack is a
    /// no-op that shouldn't put a dialog in the way.
    /// </summary>
    private bool ConfirmChangesBeforeWriting()
    {
        // A window, not a message box - but it blocks a test run just the same,
        // and it was still doing so after the MessageBox sweep. Under the
        // harness a save simply goes ahead: the test asked for one.
        if (Services.TestMode.Active) return true;
        if (!ConfirmOnSave || ConfirmSave == null) return true;

        var changes = ChangesToSave();
        if (changes.Count == 0) return true;

        var (proceed, suppress) = ConfirmSave(changes, PackRoot);
        if (proceed && suppress) ConfirmOnSave = false;
        return proceed;
    }

    /// <summary>
    /// Whether Save lists its changes for confirmation first. Persisted per
    /// author in the local editor prefs (never in the pack); toggled from the
    /// Options menu or by the dialog's own "Don't ask again".
    /// </summary>
    /// <summary>Whether saves move the version on their own. See
    /// <see cref="Services.EditorPrefs.AutoVersion"/>.</summary>
    public bool AutoVersion
    {
        get => Services.EditorPrefs.AutoVersion;
        set
        {
            if (Services.EditorPrefs.AutoVersion == value) return;
            Services.EditorPrefs.AutoVersion = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AutoVersionOn));
        }
    }

    /// <summary>Whether saving a lower version asks first.</summary>
    public bool WarnOnLowerVersion
    {
        get => Services.EditorPrefs.WarnOnLowerVersion;
        set
        {
            if (Services.EditorPrefs.WarnOnLowerVersion == value) return;
            Services.EditorPrefs.WarnOnLowerVersion = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Whether a large export asks first.
    /// <para/>
    /// Turning it back ON also clears this pack's "don't warn again", because
    /// otherwise an author who set that from the prompt would tick the option
    /// here and see nothing change - the per-pack answer would still be
    /// suppressing it, invisibly.
    /// </summary>
    public bool WarnOnLargeExport
    {
        get => !Services.EditorPrefs.IsQuietOnExportSize(Pack.PackId);
        set
        {
            Services.EditorPrefs.SetQuietOnExportSize(Pack.PackId, !value);
            OnPropertyChanged();
        }
    }

    /// <summary>Whether an export or a publish offers to translate what is
    /// still untranslated first. Per pack; see <see cref="OfferTranslationBeforeExport"/>.</summary>
    public bool OfferTranslationOnExport
    {
        get => !Services.EditorPrefs.IsQuietOnExportTranslation(Pack.PackId);
        set
        {
            Services.EditorPrefs.SetQuietOnExportTranslation(Pack.PackId, !value);
            OnPropertyChanged();
        }
    }

    public bool ConfirmOnSave
    {
        get => Services.EditorPrefs.ConfirmOnSave;
        set
        {
            if (Services.EditorPrefs.ConfirmOnSave == value) return;
            Services.EditorPrefs.ConfirmOnSave = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Whether the node Text box runs Windows' spell checker. Persisted per
    /// author in the local editor prefs, same as <see cref="ConfirmOnSave"/>.
    /// </summary>
    public bool SpellCheckNodeText
    {
        get => Services.EditorPrefs.SpellCheckNodeText;
        set
        {
            if (Services.EditorPrefs.SpellCheckNodeText == value) return;
            Services.EditorPrefs.SpellCheckNodeText = value;
            OnPropertyChanged();
        }
    }


    // ── Smart suggestions ────────────────────────────────────────────────

    /// <summary>What a dropdown opened empty puts on top - see
    /// <see cref="Services.SmartSuggestions"/>.</summary>
    internal Services.SmartSuggestions Suggestions { get; } = new();

    /// <summary>
    /// Whether dropdowns opened empty put the likely picks on top. On by
    /// default; off stops the reading behind it as well, not only the
    /// reordering. Per author, in the editor prefs.
    /// </summary>
    public bool SmartSuggestionsOn
    {
        get => Services.EditorPrefs.SmartSuggestions;
        set
        {
            if (Services.EditorPrefs.SmartSuggestions == value) return;
            Services.EditorPrefs.SmartSuggestions = value;
            OnPropertyChanged();
            if (value)
            {
                using (OwnWords()) Suggestions.Rebuild(PackRepository.SerializeAsSaved(Pack));
                SuggestionsTouched();
            }
        }
    }

    IReadOnlyDictionary<object, double>? ISuggestionSource.RankOptions(IReadOnlyList<SuggestionOption> options)
    {
        if (!SmartSuggestionsOn) return null;
        // The game's own scenes are not suggested: they have headings of their
        // own under the pack's, and ranked beside the pack's their 1,255 names
        // would change how rare every word looks, so the pack's scenes would be
        // starred differently than before the game's were in the list (1.9.0).
        // The pack's are ranked among the pack's alone, as they always were.
        if (options.Any(o => IsGameScenePath(o.Item)))
            options = options.Where(o => !IsGameScenePath(o.Item)).ToList();
        return Suggestions.Rank(options);
    }

    /// <summary>One of the game's scenes by where it sits - asked of the
    /// catalogue only for what looks like one, so no other list loads it.</summary>
    private static bool IsGameScenePath(object item)
        => item is string s && s.StartsWith("4_CG_Manager-", StringComparison.Ordinal) && s.IndexOf('/') > 0
           && Model.VanillaScenes.Find(s) != null;

    private bool _suggestionsFollowQueued;

    /// <summary>
    /// Something was committed, or another record came up: the record being
    /// edited is read again - once, after the input and layout waiting now,
    /// however many commits asked.
    /// </summary>
    private void SuggestionsTouched()
    {
        if (_suggestionsFollowQueued || !SmartSuggestionsOn) return;
        _suggestionsFollowQueued = true;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                _suggestionsFollowQueued = false;
                var record = SelectedRecordOfActiveTab();
                Suggestions.Follow(record?.GetType().GetProperty("Model")?.GetValue(record));
            }));
    }

    private void SavePackAs()
    {
        SyncUnitFoldersToModel();   // keep folder membership current (see SavePack)
        // No file picker under the test harness: answered as a cancel (CLAUDE.md).
        if (Services.TestMode.Active) return;
        var dialog = new SaveFileDialog
        {
            FileName = PackRepository.ManifestFileName,
            Filter = Loc.T("save.filter") + "|modpack.json",
            Title = Loc.T("save.dialogTitle"),
        };
        if (Services.TestMode.Active) return;   // no picker, and nobody to use it
        if (dialog.ShowDialog() != true) return;
        var dir = Path.GetDirectoryName(dialog.FileName)!;

        // The chosen folder BECOMES the pack, and export bundles a pack root
        // whole. Saving onto a Desktop therefore makes every document on it
        // part of the pack — invisibly, until an archive has been written and
        // shared. Offer a subfolder before that can happen.
        if (Services.PackFolderSafety.RiskOf(dir) is string risk)
        {
            string suggested = Services.PackFolderSafety.SuggestSubfolder(dir, Pack.PackId);
            var answer = Ask(
                Loc.F("save.folderRisk", "risk", risk, "folder", suggested),
                Loc.T("save.folderRisk.title"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning,
                // Yes under the harness: make the subfolder rather than
                // saving into whatever folder a test happened to point at.
                MessageBoxResult.Yes);

            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.Yes)
            {
                try { Directory.CreateDirectory(suggested); dir = suggested; }
                catch (Exception ex)
                {
                    Tell(ex.Message, Loc.T("save.folderFailed.title"), MessageBoxImage.Error);
                    return;
                }
            }
        }

        PackRoot = dir;
        Pack.PackId = Path.GetFileName(dir);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(PackName));
        // Only remember the folder if something was actually written there —
        // the save can still be declined at the change-confirmation step, and a
        // recent-files entry pointing at a folder with no manifest just fails to
        // open next time.
        if (SavePack()) RecordRecentFile(dir);
    }

    /// <summary>
    /// Save the current edits and then bundle the on-disk pack folder
    /// into a <c>.smspack</c> archive picked by the user. The default
    /// filename is <c>&lt;PackId&gt;.smspack</c> and the dialog opens in
    /// the same folder as <see cref="PackRoot"/> so a "Save → Export" loop
    /// drops the archive next to the loose files.
    /// </summary>
    /// <summary>
    /// One-click re-export: saves, then exports straight to wherever this
    /// pack was last exported. Falls back to the choose-a-file flow the
    /// first time (or when the remembered folder is gone). The remembered
    /// path lives in the editor's LOCAL settings, never in the manifest —
    /// an export path carries the author's filesystem layout (usernames,
    /// drives) and must not ship inside a distributed pack.
    /// </summary>
    private void ExportPack()
    {
        var remembered = Services.ExportPathService.Get(PackRoot);
        if (remembered == null) { ExportPackAs(); return; }

        if (!EnsureSavedForExport()) return;
        if (!OfferTranslationBeforeExport()) return;
        RunExport(remembered);
    }

    /// <summary>Choose-a-file export. Always shows the dialog; the picked
    /// path becomes this pack's one-click "Export pack" target.</summary>
    private void ExportPackAs()
    {
        if (!EnsureSavedForExport()) return;
        if (!OfferTranslationBeforeExport()) return;

        var remembered = Services.ExportPathService.Get(PackRoot);
        // No file picker under the test harness: answered as a cancel (CLAUDE.md).
        if (Services.TestMode.Active) return;
        var dialog = new SaveFileDialog
        {
            FileName = remembered != null
                ? Path.GetFileName(remembered)
                : Pack.PackId + PackExporter.FileExtension,
            Filter = Loc.F("export.filter", "extension", PackExporter.FileExtension) + "|*" + PackExporter.FileExtension,
            Title = Loc.T("export.dialogTitle"),
            // Reopen at this pack's last export, else where any pack was last
            // exported (e.g. the game's ModPacks folder), else the pack folder.
            InitialDirectory = (remembered != null ? Path.GetDirectoryName(remembered) : null)
                ?? Services.DialogFoldersService.Get(Services.DialogFoldersService.Key.Export)
                ?? PackRoot,
        };
        if (Services.TestMode.Active) return;   // no picker, and nobody to use it
        if (dialog.ShowDialog() != true) return;
        Services.DialogFoldersService.Set(
            Services.DialogFoldersService.Key.Export, Path.GetDirectoryName(dialog.FileName));
        Services.ExportPathService.Set(PackRoot, dialog.FileName);

        RunExport(dialog.FileName);
    }

    /// <summary>Shared export preamble: needs an on-disk pack, and a real
    /// save first — the .smspack is built from the on-disk folder, so
    /// exporting without one would silently ship the previous snapshot.
    /// Routed through SavePack so the export also commits a pending variable
    /// rename, re-validates, marks the pack clean and flashes the Saved
    /// toast: after an export, "saved" and "exported" always agree.</summary>
    /// <summary>
    /// Counts what an export would sweep up and asks first when that looks
    /// like more than a pack. Everything under the pack root goes into the
    /// archive, so this is the only warning an author gets before a folder
    /// they did not mean to share becomes a file they hand out.
    /// </summary>
    private bool ConfirmExportScale()
    {
        if (PackRoot is null) return false;
        int files = 0;
        long bytes = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(PackRoot, "*", SearchOption.AllDirectories))
            {
                files++;
                try { bytes += new FileInfo(f).Length; } catch { /* skip unreadable */ }
                if (files > SuspiciousExportFileCount || bytes > SuspiciousExportBytes) break;
            }
        }
        catch { return true; }   // cannot count it — do not block the author

        if (files <= SuspiciousExportFileCount && bytes <= SuspiciousExportBytes) return true;

        // A pack that is legitimately big is big every time, so an author who
        // has looked once can say so - for THIS pack, leaving the warning in
        // place for the others they open.
        if (Services.EditorPrefs.IsQuietOnExportSize(Pack.PackId)) return true;
        if (Services.TestMode.Active) return true;

        double mb = bytes / 1024.0 / 1024.0;
        var answer = View.ExportSizeWindow.Ask(
            System.Windows.Application.Current?.MainWindow, files, mb, PackRoot!);

        if (answer.Quiet) Services.EditorPrefs.SetQuietOnExportSize(Pack.PackId, true);
        return answer.Export;
    }

    /// <summary>
    /// Before an export or a publish: when some of what players read is not in
    /// every language ModForge has, offer to translate it by machine first.
    /// <para/>
    /// Only what is still untranslated, by the rule the Translate window and
    /// the run itself use (<see cref="Services.Translation.PackTranslationJob.Missing"/>):
    /// a line anybody wrote in a translation is translated and stays exactly as
    /// it is, one emptied again is waiting, and one marked as reading the same
    /// in that language is done. So the offer comes back only when there is
    /// real work - a new line, a changed one - and not after every run.
    /// <para/>
    /// Yes opens the Translate window with every language that needs it
    /// ticked, waiting for Translate to be pressed: the languages can be
    /// changed and the names looked at first, and the window is where the run
    /// shows its progress, can be stopped, and says what happened. The export goes ahead when it is closed,
    /// with whatever was translated; a run cut short keeps its work either way.
    /// No exports as it is; Cancel exports nothing. Nobody at the keyboard (the
    /// test harness) is No: a test must never send anybody's text anywhere.
    /// </summary>
    /// <returns>False when the author cancelled the export.</returns>
    internal bool OfferTranslationBeforeExport()
    {
        if (PackRoot == null || !OfferTranslationOnExport) return true;
        string root = PackRoot;

        return WithTranslationFilesCurrent(pack =>
        {
            var waiting = Services.Translation.PackTranslationJob.StillToTranslate(pack, root)
                                                                 .Where(w => w.Missing > 0).ToList();
            if (waiting.Count == 0) return true;

            string languages = string.Join("\n", waiting.Select(w => Loc.F("exportTranslate.language",
                "language", w.Name, "missing", w.Missing.ToString(), "total", w.Total.ToString())));
            var answer = Ask(Loc.F("exportTranslate.ask", "pack", pack.PackId, "languages", languages),
                             Loc.T("exportTranslate.title"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
                             MessageBoxResult.No);
            if (answer == MessageBoxResult.Cancel) return false;
            if (answer != MessageBoxResult.Yes || Services.TestMode.Active) return true;

            var window = new View.TranslatePackWindow(pack, root)
            {
                Owner = System.Windows.Application.Current?.MainWindow,
            };
            window.ShowDialog();
            return true;
        });
    }

    private bool EnsureSavedForExport()
    {
        // Belt and braces: the commands' CanExecute already requires
        // PackRoot, but the user might dock-disable the menu state cache.
        if (PackRoot is null)
        {
            Tell(
                Loc.T("export.saveFirst"),
                Loc.T("export.title"), MessageBoxImage.Information);
            return false;
        }
        return SavePack();   // SavePack already reported any failure
    }

    /// <summary>Beyond this many files, an export is sweeping up something
    /// that is not the pack — most packs are tens of files, not thousands.</summary>
    private const int SuspiciousExportFileCount = 800;

    /// <summary>Likewise for size.</summary>
    private const long SuspiciousExportBytes = 512L * 1024 * 1024;

    /// <summary>
    /// The version publishing would give the pack, and whether it is moving.
    /// <para/>
    /// A version the author typed is left exactly as typed: it outranks
    /// anything worked out from a diff, because declaring a release is a
    /// judgement about the work and no amount of counting records can make it.
    /// "Typed" means different from what the last publish wrote, which is the
    /// only definition that survives the editor closing and reopening.
    /// </summary>
    internal (Model.PackVersion Version, Model.VersionBump.Change Change) VersionForPublish()
    {
        var current = Pack.PackVersion;

        var published = Model.PublishRecord.PublishedVersion(PackRoot);
        if (published != null && current != published.Value)
            return (current, Model.VersionBump.Change.None);

        // Options > Version the pack automatically, off (1.10.0): the version is what was typed. The option was
        // read by nothing since the version moved from saving to publishing, so unticking it changed nothing.
        if (!Services.EditorPrefs.AutoVersion)
            return (current, Model.VersionBump.Change.None);

        var change = Model.VersionBump.Classify(
            Model.PublishRecord.Read(PackRoot), OwnWordsSaved());

        return (Model.VersionBump.Next(current, change), change);
    }

    /// <summary>
    /// Package the pack the way a player should receive it, and put the version
    /// on it.
    /// <para/>
    /// This is the release, and it is the only thing that moves the version.
    /// Everything else about it follows from that:
    /// <list type="bullet">
    ///   <item>It validates first, and an error stops it unless the author
    ///   overrules. Broken references are ordinary while you work, and are the
    ///   one thing that should not leave the building.</item>
    ///   <item>It shows the number before writing it, because a version is a
    ///   claim about the work and the author is the one making it.</item>
    ///   <item>It opens the folder afterwards. An archive an author cannot find
    ///   is an archive they build again.</item>
    /// </list>
    /// </summary>
    private void PublishPack()
    {
        if (PackRoot == null) return;
        if (!EnsureSavedForExport()) return;

        // 1. Nothing broken ships without the author being told. The save just
        // above checked the pack (SavePack validates whenever it writes), and
        // nothing has changed it since: checking again here took a large pack's
        // check a second time (2.0.0).
        int errors = Issues.Count(i => i.Severity == Validation.Severity.Error);
        if (errors > 0)
        {
            var carryOn = Ask(
                Loc.P("publish.errors", errors, "pack", Pack.PackId),
                Loc.T("publish.errors.title"), MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (carryOn != MessageBoxResult.Yes) return;
        }

        // 2. What players read, in every language ModForge has - if the author wants it.
        if (!OfferTranslationBeforeExport()) return;

        // 3. The version this release carries.
        var (version, change) = VersionForPublish();
        string moving = change == Model.VersionBump.Change.None
            ? Loc.F("publish.dialogTitle", "pack", Pack.PackId, "version", version)
            : Loc.F("publish.dialogTitleMoving", "pack", Pack.PackId, "from", Pack.Version, "to", version);

        var remembered = Services.PublishPathService.Get(PackRoot);
        // No file picker under the test harness: answered as a cancel (CLAUDE.md).
        if (Services.TestMode.Active) return;
        var dialog = new SaveFileDialog
        {
            FileName = Model.PackPublisher.ArchiveNameFor(Pack.PackId, version),
            Filter = Loc.T("publish.filter") + "|*.zip",
            Title = moving,
            InitialDirectory = (remembered != null ? Path.GetDirectoryName(remembered) : null)
                ?? Services.DialogFoldersService.Get(Services.DialogFoldersService.Key.Export)
                ?? PackRoot,
        };
        if (Services.TestMode.Active) return;   // no picker, and nobody to use it
        if (dialog.ShowDialog() != true) return;

        Services.PublishPathService.Set(PackRoot, dialog.FileName);
        RunPublish(dialog.FileName, version);
    }

    /// <summary>
    /// Write the archive, record what was published, and show the author where
    /// it went.
    /// <para/>
    /// Split from the asking so a test can publish without a file dialog.
    /// </summary>
    internal Model.PackPublisher.Result? RunPublish(string outputZip, Model.PackVersion version)
    {
        if (PackRoot == null) return null;
        if (!ConfirmExportScale()) return null;

        // The number goes into the manifest BEFORE the pack is packaged, or the
        // archive is named for a version the pack inside it does not claim.
        var was = Pack.PackVersion;
        Pack.PackVersion = version;

        try
        {
            // In its own words, as every save is: without this, publishing with a translation up wrote that
            // language into modpack.json and into the archive players download (found 2026-12-09).
            string saved;
            using (OwnWords()) saved = PackRepository.Save(Pack, PackRoot);
            MarkSavedAs(saved);
            RefreshPackVersionDisplay();

            var made = Model.PackPublisher.Publish(PackRoot, outputZip, Pack.PackId);

            // Only now, and only on success. A failed publish that moved the
            // record would make the NEXT release under-report what changed,
            // by comparing against a release nobody ever got. The pack as it was
            // just written: nothing has changed it since.
            Model.PublishRecord.Write(PackRoot, saved);

            Tell(Loc.F("publish.done", "pack", Pack.PackId, "version", version, "path", made.OutputPath,
                       "size", (made.Bytes / 1024.0 / 1024.0).ToString("N1"), "entry", made.EntryPath),
                 Loc.T("publish.done.title"), MessageBoxImage.Information);

            ShowInFolder(made.OutputPath);
            return made;
        }
        catch (Exception ex)
        {
            // Put the version back. Nothing shipped, so nothing claims it.
            Pack.PackVersion = was;
            RefreshPackVersionDisplay();
            Tell(ex.Message, Loc.T("publish.failed.title"), MessageBoxImage.Error);
            return null;
        }
    }

    /// <summary>
    /// Open the folder holding a file, with the file selected.
    /// <para/>
    /// Guarded like everything else the editor does for a person rather than
    /// for the pack: a window opening on somebody desktop during a test run is
    /// the same failure as a modal, minus the hang.
    /// </summary>
    private static void ShowInFolder(string path)
    {
        if (Services.TestMode.Active) return;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "/select,\"" + path + "\"",
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
            // Not being shown the folder is a smaller problem than a dialog
            // about not being shown the folder.
        }
    }

    private void RunExport(string outputFile)
    {
        // Last line of defence. The folder check at save time catches the
        // obvious cases, but a pack root can become crowded afterwards — an
        // author who unzips something into it, or points a pack at a folder
        // that later grows. Better to ask than to write a private archive.
        if (!ConfirmExportScale()) return;

        try
        {
            var result = PackExporter.Export(PackRoot!, outputFile);
            double srcMb = result.SourceBytes / 1024.0 / 1024.0;
            double outMb = result.CompressedBytes / 1024.0 / 1024.0;
            string said = Loc.P("export.done", result.FileCount, "pack", Pack.PackId, "version", Pack.Version,
                                "source", srcMb.ToString("N1"), "packed", outMb.ToString("N1"), "path", result.OutputPath);
            // The author's own backups were left out: say which, so a file they
            // meant to ship is not missing without a word.
            if (result.BackupsLeftOut.Count > 0)
                said += "\n\n" + Loc.P("export.backupsLeftOut", result.BackupsLeftOut.Count,
                                       "size", (result.BackupBytes / 1024.0 / 1024.0).ToString("N1"),
                                       "names", BackupNames(result.BackupsLeftOut));
            // The tutorials' practice art, unchanged: the plugin has its own copy (1.10.0).
            if (result.TutorialArtLeftOut.Count > 0)
                said += "\n\n" + Loc.P("export.tutorialArtLeftOut", result.TutorialArtLeftOut.Count,
                                       "size", (result.TutorialArtBytes / 1024.0 / 1024.0).ToString("N1"));
            Tell(said, Loc.T("export.done.title"), MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Tell(ex.Message, Loc.T("export.failed.title"), MessageBoxImage.Error);
        }
    }

    /// <summary>The first few backups' paths, for the export message; a long
    /// list ends in an ellipsis.</summary>
    internal static string BackupNames(IReadOnlyList<string> paths)
    {
        const int shown = 5;
        string names = string.Join(", ", paths.Take(shown));
        return paths.Count > shown ? names + ", …" : names;
    }

    private void AddCharacter() => AddCharacter(BustSource.Pack);

    /// <summary>
    /// Create a character of a given kind. Only a pack-drawn one starts with
    /// an outfit — a vanilla-backed character borrows its bust and a voice-only
    /// one has none, so giving either an empty outfit would just be a stub to
    /// delete.
    /// </summary>
    private void AddCharacter(BustSource source)
    {
        // Names are left blank and derived: a new character's key and
        // GameObject follow whatever display name gets typed, until the author
        // overrides one. Existing characters never re-derive.
        var def = new CharacterDef { DisplayName = NewName("characters.newName", translated: true), BustSource = source };
        // Every character starts able to be asked for no face at all.
        def.Expressions.Add(CharacterDef.NewNeutral());
        var vm = new CharacterViewModel(def, () => Characters, isNew: true);
        vm.DisplayName = def.DisplayName;   // triggers the first derivation
        if (source == BustSource.Pack)
            def.Outfits.Add(new OutfitDef { Key = def.Name, GameObjectName = def.Name });
        Pack.Characters.Add(def);
        Characters.Add(HookSpeaker(vm));
        foreach (var o in def.Outfits) vm.Outfits.Add(new OutfitViewModel(o, vm));
        // The new character, selected - through the character rather than an
        // outfit, since a voice-only one has none and selecting "no outfit"
        // left whoever was selected before (author, 2026-09-27).
        SelectedCharacter = vm;
        SelectedOutfit = vm.Outfits.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedCharacter));
        // Offered as a speaker straight away. The list was only rebuilt when the
        // whole pack was loaded into the editor again - opening it, or an undo -
        // so a character just added could not be picked in a node's Actor box.
        RebuildActorAndBustOptions();
    }

    /// <summary>
    /// Delete the selected character and everything it owns. Its outfits go with
    /// it — they are its art, not shared — but dialogue nodes that name it as a
    /// speaker are left alone: rewriting them silently would be worse than a
    /// dangling reference the validator can point at.
    /// </summary>
    private void RemoveCharacter()
    {
        var ch = SelectedCharacter;
        if (ch == null || !ch.CanRemove) return;
        // OK under the harness: a test that asked for a delete meant it.
        if (Ask(Loc.P("characters.delete.ask", ch.Outfits.Count, "name", ch.Display) +
                System.Environment.NewLine + System.Environment.NewLine +
                Loc.T("characters.delete.linesStay"),
                Loc.T("characters.delete.title"), MessageBoxButton.OKCancel,
                MessageBoxImage.Warning, MessageBoxResult.OK) != MessageBoxResult.OK)
            return;
        Undo.Checkpoint();
        Pack.Characters.Remove(ch.Model);
        Characters.Remove(ch);
        SelectedOutfit = Characters.FirstOrDefault()?.Outfits.FirstOrDefault();
        RebuildActorAndBustOptions();
        RefreshNodeActorTints();
    }

    private void RemoveOutfit()
    {
        var ch = SelectedCharacter;
        var o = SelectedOutfit;
        if (ch == null || o == null || !o.CanRemove) return;
        if (Ask(Loc.F("outfits.delete.ask", "name", o.Display), Loc.T("outfits.delete.title"),
                MessageBoxButton.OKCancel, MessageBoxImage.Warning,
                MessageBoxResult.OK) != MessageBoxResult.OK)
            return;
        Undo.Checkpoint();
        ch.RemoveOutfit(o);
        SelectedOutfit = ch.Outfits.FirstOrDefault() ?? Characters.FirstOrDefault()?.Outfits.FirstOrDefault();
        RebuildActorAndBustOptions();
    }

    /// <summary>
    /// Whether + Outfit should be available: a character is selected, and it is
    /// one that can wear an outfit at all.
    /// <para/>
    /// Selecting an outfit sets its owner too, so the character alone is enough
    /// to ask.
    /// </summary>
    private bool CanAddOutfit()
        => SelectedCharacter is { } ch && ch.BustSource != BustSource.None;

    private void AddOutfit()
    {
        // No FirstOrDefault fallback. It used to add the outfit to whichever
        // character sorted first when nothing was selected, which looks like a
        // no-op until you find the outfit on a stranger.
        var ch = SelectedCharacter;
        if (ch == null || ch.BustSource == BustSource.None) return;
        ch.AddOutfit();
        SelectedOutfit = ch.Outfits.Last();
    }

    private void AddPlace()
    {
        var def = new PlaceDef
        {
            Key = $"place{Pack.Places.Count + 1}",
            // Its GameObject is named by its runtime name, and follows it
            // (PlaceViewModel.SetKey).
            InternalName = $"place{Pack.Places.Count + 1}",
            DisplayName = NewName("places.newName"),
            BaseSprite = "",
            SecondarySprite = "",
            MaskSprite = "",
        };
        Pack.Places.Add(def);
        var vm = new PlaceViewModel(def);
        Places.Add(vm);
        // A unit the author just added follows its display name until they
        // type a key of their own — see DerivedKey.
        vm.DeriveKeyFromDisplayName(() => Places.Select(x => x.Key));
        PlaceTree.PlaceNew(vm);
        RebuildTargetOptions();
        RebuildDialogueRoomTalkOptions();
        RebuildLevelOptions();
    }

    private void RemovePlace()
    {
        // A selected FOLDER deletes the folder and lifts its contents.
        if (PlaceTree.RemoveSelectedFolderLiftChildren()) return;
        if (SelectedPlace is null) return;
        var vm = SelectedPlace;
        Pack.Places.Remove(vm.Model);
        Places.Remove(vm);
        PlaceTree.RemoveLeafFor(vm);
        SelectedPlace = Places.FirstOrDefault();
        RebuildTargetOptions();
        RebuildDialogueRoomTalkOptions();
        RebuildLevelOptions();
    }

    private void AddNavigatorButton()
    {
        SelectedPlace?.AddNavigatorButton();
    }

    // Beach is the sensible common case, but only while it is still free.
    // Two extensions of the same place are two sets of instructions for one
    // level, and which of them wins is not something an author can see or
    // control - so the default steps along to the next unused place rather
    // than handing out a conflict on the second click.
    private void AddVanillaExtension() => AddVanillaExtension($"vanilla:{FirstFreeVanillaPlace().GoName}");

    private void AddVanillaExtension(string source)
    {
        var def = new VanillaPlaceExtensionDef { Source = source };
        Pack.VanillaExtensions.Add(def);
        var vm = new VanillaPlaceExtensionViewModel(def);
        VanillaExtensions.Add(vm);
        SelectedVanillaExtension = vm;
        RebuildVanillaSourceOptions();
    }

    /// <summary>The first vanilla place this pack does not already extend,
    /// starting from Beach. Falls back to Beach when every one is taken, which
    /// needs 100-odd extensions and is not worth a different answer.</summary>
    private VanillaPlaces.VanillaPlace FirstFreeVanillaPlace()
    {
        var taken = VanillaExtensions
            .Select(v => v.Source)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        int count = VanillaPlaces.All.Count;
        for (int i = 0; i < count; i++)
        {
            var entry = VanillaPlaces.All[(14 + i) % count];
            if (!taken.Contains($"vanilla:{entry.GoName}")) return entry;
        }
        return VanillaPlaces.All[14];
    }

    private void RemoveVanillaExtension()
    {
        if (SelectedVanillaExtension is null) return;
        Pack.VanillaExtensions.Remove(SelectedVanillaExtension.Model);
        VanillaExtensions.Remove(SelectedVanillaExtension);
        SelectedVanillaExtension = VanillaExtensions.FirstOrDefault();
    }

    private void AddVanillaExtensionButton()
    {
        SelectedVanillaExtension?.AddNavigatorButton();
    }

    // ── Map buttons (World Map radial entries) ────────────────────────

    private void AddMapButton()
    {
        // Default to Foundry (the host mod reference case, since the
        // canonical example is the a place button there). The author
        // can change it in the editor.
        var def = new MapButtonDef
        {
            District = WorldMapDistricts.All[4].GoName, // Foundry
            // A map button crosses the world map into somewhere new, so it
            // almost always wants to say what plays there - and the everyday
            // track is the right guess more often than silence about it.
            // Clearing the box is how an author says "leave it alone".
            //
            // Navigator buttons default the other way, to empty: those are
            // doors WITHIN an area, and the area’s music should carry across
            // them. See PlaceViewModel.AddNavigatorButton.
            Music = VanillaMusic.Default,
        };
        Pack.MapButtons.Add(def);
        var vm = new MapButtonViewModel(def, RemoveMapButtonVm);
        MapButtons.Add(vm);
        SelectedMapButton = vm;
    }

    /// <summary>The game's screen that holds the map's districts and rings of buttons.</summary>
    internal const string MapButtonsScreen = VanillaUiCatalog.TokenPrefix + "World_Map/Canvas/Core";

    private void RestyleMapButtons()
    {
        var ui = Uis.FirstOrDefault(u => string.Equals(u.Source, MapButtonsScreen, StringComparison.OrdinalIgnoreCase));
        if (ui == null)
        {
            ui = AddUi(new UiDef());
            ui.WantsVanilla = true;
            ui.Source = MapButtonsScreen;
            OnPropertyChanged(nameof(AvailableUiScreens)); OnPropertyChanged(nameof(AvailableUiScreensGrouped));
        }
        SelectedUi = ui;
        SelectedTabIndex = MainTab.Ui;
    }

    private void RemoveMapButton()
    {
        if (SelectedMapButton is null) return;
        RemoveMapButtonVm(SelectedMapButton);
    }

    /// <summary>
    /// Invoked from the per-row Remove button on a <see cref="MapButtonViewModel"/>,
    /// keeping <see cref="Pack.MapButtons"/> and the observable collection
    /// in sync.
    /// </summary>
    private void RemoveMapButtonVm(MapButtonViewModel vm)
    {
        Pack.MapButtons.Remove(vm.Model);
        MapButtons.Remove(vm);
        if (SelectedMapButton == vm)
            SelectedMapButton = MapButtons.FirstOrDefault();
    }

    // ── Dialogue rebind / options / commands ──────────────────────────

    private void RebindDialogues()
    {
        // The dialogues' folds are remembered per pack folder.
        Services.DialogueFolds.Open(PackRoot);
        Reshow(Dialogues, Pack.Dialogues, d => d.Model, d => HookDebugTracking(new DialogueViewModel(d)), made: d => d.WatchDisplayName(() => Dialogues));
        BuildDialogueTree();
        RefreshVanillaDialogues();
        if (SelectedDialogue == null || !Dialogues.Contains(SelectedDialogue))
            SelectedDialogue = Dialogues.FirstOrDefault(d => !d.IsVanillaBased) ?? Dialogues.FirstOrDefault();
        RefreshDebuggedDialogues();
    }

    // ── Dialogue folder tree (cosmetic grouping) ─────────────────────────
    //
    // A parallel view over the flat Dialogues list: folders (nestable) hold
    // dialogue leaves; ungrouped dialogues sit at the root. Persisted into the
    // editor-only Pack.DialogueFolders key. The tree drives SelectedDialogue
    // when a leaf is picked; it is every list's folder tree (UnitTreeController).

    public UnitTreeController DialogueTree { get; }

    /// <summary>
    /// Changes to the game's own conversations, listed apart from the pack's.
    /// <para/>
    /// Kept separate because they are a different kind of thing: a pack's
    /// dialogue is one it wrote and can name, group and rename, while these are
    /// the game's, identified by where they sit in the scene. Folders and
    /// renaming mean nothing to them, and mixed into one tree the two read as
    /// the same.
    /// <para/>
    /// Still in <see cref="Dialogues"/> as well, which stays the whole list -
    /// key checks, validation and saving all want every conversation.
    /// </summary>
    public ObservableCollection<DialogueViewModel> VanillaDialogues { get; } = new();

    /// <summary>Rebuild the vanilla list from the whole one.</summary>
    public void RefreshVanillaDialogues()
    {
        var wanted = Dialogues.Where(d => d.IsVanillaBased || d.WantsVanilla).ToList();
        VanillaDialogues.Clear();
        foreach (var d in wanted) VanillaDialogues.Add(d);
        OnPropertyChanged(nameof(AvailableVanillaDialogues)); OnPropertyChanged(nameof(AvailableVanillaDialoguesGrouped));
    }

    /// <summary>The conversation picked in the vanilla list. Shares the detail
    /// pane with the tree, since both edit the same kind of thing.</summary>
    public DialogueViewModel? SelectedVanillaDialogue
    {
        get => _selectedVanillaDialogue;
        set
        {
            _selectedVanillaDialogue = value;
            OnPropertyChanged();
            if (value != null)
            {
                SelectedDialogue = value;

                // The tree lets go, so coming back to a pack dialogue is a
                // real change rather than a click on a row the control still
                // thinks is selected.
                DeselectDialogueTree();
            }
        }
    }

    /// <summary>Release the Dialogues tree's highlighted row, leaving the
    /// detail pane on whatever the vanilla list picked.</summary>
    private void DeselectDialogueTree() => DialogueTree.Deselect();

    /// <summary>
    /// Whether there is a dialogue that can actually hold what a control would
    /// add. See <see cref="DialogueViewModel.IsEditable"/>: a "+ Vanilla" row
    /// with no conversation chosen yet is not one.
    /// </summary>
    private bool CanEditDialogue => SelectedDialogue?.IsEditable == true;

    private DialogueViewModel? _selectedVanillaDialogue;


    /// <summary>Backs the Busts sidebar search box. That tree binds straight to
    /// the character VMs rather than tree-node wrappers, so the roots are the
    /// characters themselves.</summary>
    public TreeFilterViewModel CharacterTreeFilter { get; }
    private System.Collections.Generic.IEnumerable<IFilterableTreeNode> CharacterFilterRoots => Characters;

    /// <summary>
    /// A record was just made - + Dialogue, + Rule, + Place, a paste - and is the one picked. Its page opens at
    /// its top, where its name is: the page kept the last record's scroll, and a tutorial's "name it" asked for a
    /// box above the view (found by the review of every tutorial step, 1.10.0). Picking a record that was there
    /// already keeps the page where it was, as before.
    /// </summary>
    public event Action<object>? RecordMade;

    /// <summary>A dialogue picked by its row: the page follows it, and the game conversations' list lets go.</summary>
    private void DialoguePickedInTree(DialogueViewModel d)
    {
        // Not again when it is the one picked: the control answering FollowInDialogueLists's highlight
        // would let go of the line picked in it.
        if (!ReferenceEquals(SelectedDialogue, d)) SelectedDialogue = d;

        // And the vanilla list lets go. It clears its own highlight
        // through the two-way binding; this is what stops the pane
        // from following a row nobody is pointing at any more.
        if (_selectedVanillaDialogue != null)
        {
            _selectedVanillaDialogue = null;
            OnPropertyChanged(nameof(SelectedVanillaDialogue));
        }
    }

    /// <summary>The pack's own dialogues, in their folders: the game's conversations are listed apart.</summary>
    public void BuildDialogueTree() => DialogueTree.Build(Dialogues.Where(d => !d.IsVanillaBased && !d.WantsVanilla).ToList());

    /// <summary>Keep a list's UI (its default view) alphabetical by <paramref name="property"/>.</summary>
    private static void SortView(System.Collections.IEnumerable collection, string property)
    {
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(collection);
        if (view == null) return;
        view.SortDescriptions.Clear();
        view.SortDescriptions.Add(new System.ComponentModel.SortDescription(
            property, System.ComponentModel.ListSortDirection.Ascending));
    }

    private void AddDialogueFolder() => DialogueTree.AddFolder();

    // ── Variables folder tree (cosmetic) ─────────────────────────────────
    // Persisted under the editor-only Pack.VariableFolders key. The tree
    // drives SelectedVariable; it is every list's folder tree (UnitTreeController).

    public UnitTreeController VariableTree { get; }

    public void BuildVariableTree() => VariableTree.Build(Variables.ToList());

    private void AddVariableFolder() => VariableTree.AddFolder();

    // ── Copy / Paste / Duplicate for left-bar list items ─────────────────
    //
    // One set of commands that act on whichever tab's list is showing (bound
    // via SelectedTabIndex). Copy stores a deep clone in the static
    // EditorClipboard (survives pack switches — cross-pack within a session);
    // Paste is type-checked, so pasting only works into a matching list. Both
    // paste + duplicate de-collide the key/name so nothing clobbers an existing
    // item. Multi-list tabs act on their primary list (Busts→outfit, Places→place).

    // Tab order follows the authoring workflow: who (Characters, NPCs) → where
    // (Places, Map Buttons) → what they say (Dialogues) → media (Scenes,
    // Music, SFX, Wallpapers) → screens and quests (UI, Quests) → what
    // affects all of it (Variables, Integration). Index 0 is the ModForge
    // landing tab (issues + docs) — it hosts no unit list, so the per-tab
    // dispatches all no-op there. The places themselves are MainTab's.
    private const int TabBusts = MainTab.Characters, TabNpcs = MainTab.Npcs, TabPlaces = MainTab.Places,
                      TabMapButtons = MainTab.MapButtons, TabDialogues = MainTab.Dialogues, TabScenes = MainTab.Scenes, TabMusic = MainTab.Music,
                      TabSfx = MainTab.Sfx, TabWallpapers = MainTab.Wallpapers, TabFx = MainTab.Fx, TabVariables = MainTab.Variables, TabIntegration = MainTab.Integration;
    // The UI tab has no constant here: none of the per-tab commands act on it.
    private const int TabQuests = MainTab.Quests;

    private int _selectedTabIndex;
    /// <summary>Active tab (bound to the TabControl) — drives which list Copy/Paste/Duplicate hit.</summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        // Leaving the Variables tab is a commit point for a half-typed rename.
        set { if (_selectedTabIndex != value) CommitPendingRenames();
              _selectedTabIndex = value; OnPropertyChanged();
              // A face's picture changed on the Characters tab shows on the
              // line's buttons when its author comes back to it - and so do the
              // speaker's outfits: one added or renamed there was missing from the
              // line's Outfit buttons until another line was chosen (found by the
              // review of every tutorial step, 1.10.0: Characters, in depth).
              if (value == TabDialogues)
              {
                  RebuildSelectedNodeExpressionOptions();
                  RebuildSelectedNodeOutfitOptions();
                  RebuildOutfitChoices(force: true);
                  RebuildExpressionChoices(force: true);
              }
              // What uses the variable may have changed on another tab.
              if (value == MainTab.Variables) RefreshVariableUses();
              // And what switches to the track.
              if (value == MainTab.Music) { RefreshMusicUses(); GameTracks.Refresh(); }
              // And what uses the record picked, on the tabs that list it.
              RefreshRecordUses();
              OnPropertyChanged(nameof(ShowsMiniPlayer)); }
    }

    // ── Where it's used, at the foot of a tab's record (Arco's visual round 2) ──

    public RecordUsesBox CharacterUses { get; } = new(RefKind.Character);
    public RecordUsesBox NpcUses { get; } = new(RefKind.Npc);
    public RecordUsesBox PlaceUses { get; } = new(RefKind.Place);
    public RecordUsesBox DialogueUses { get; } = new(RefKind.Dialogue);
    public RecordUsesBox SceneUses { get; } = new(RefKind.Scene);
    public RecordUsesBox SfxUses { get; } = new(RefKind.Sfx);
    public RecordUsesBox EffectUses { get; } = new(RefKind.Effect);
    public RecordUsesBox QuestUses { get; } = new(RefKind.Quest);
    public RecordUsesBox ActionSetUses { get; } = new(RefKind.ActionSet);
    public RecordUsesBox WallpaperUses { get; } = new(RefKind.Wallpaper);

    /// <summary>The open tab's list of where its record is used, read again: only the open tab's, so a pick made
    /// elsewhere (a link, an undo) costs no walk of the pack until its tab is opened.</summary>
    public void RefreshRecordUses()
    {
        switch (SelectedTabIndex)
        {
            case MainTab.Characters: CharacterUses.Refresh(Pack, SelectedCharacter?.Key); break;
            case MainTab.Npcs: NpcUses.Refresh(Pack, SelectedNpc?.Key); GamePeople.Refresh(); break;
            case MainTab.Places: PlaceUses.Refresh(Pack, SelectedPlace?.Key); break;
            case MainTab.Dialogues: DialogueUses.Refresh(Pack, SelectedDialogue?.Key); break;
            case MainTab.Scenes: SceneUses.Refresh(Pack, SelectedScene?.Key); break;
            case MainTab.Sfx: SfxUses.Refresh(Pack, SelectedSfx?.Key); GameSounds.Refresh(); break;
            case MainTab.MapButtons: GameMap.Refresh(); break;
            case MainTab.Wallpapers: GameWallpapers.Refresh(); WallpaperUses.Refresh(Pack, SelectedWallpaper?.Key); break;
            case MainTab.Fx: GameEffects.Refresh(); EffectUses.Refresh(Pack, SelectedEffect?.Key); break;
            case MainTab.Quests: QuestUses.Refresh(Pack, SelectedQuest?.Key); break;
            case MainTab.Integration: ActionSetUses.Refresh(Pack, SelectedActionSet?.Key); break;
        }
    }

    // ── Shared unit folder trees (one per remaining tab) ─────────────────
    public UnitTreeController ActorTree { get; }
    public UnitTreeController PlaceTree { get; }
    public UnitTreeController SceneTree { get; }
    public UnitTreeController NpcTree { get; }
    public UnitTreeController WallpaperTree { get; }
    public UnitTreeController EffectTree { get; }
    public UnitTreeController MusicTree { get; }
    public UnitTreeController SfxTree { get; }
    public UnitTreeController QuestTree { get; }

    /// <summary>Every list's folder tree.</summary>
    internal UnitTreeController[] AllTrees => new[]
    {
        ActorTree, PlaceTree, SceneTree, NpcTree, WallpaperTree, EffectTree, MusicTree, SfxTree, QuestTree,
        DialogueTree, VariableTree, IntegrationTree, ActionSetTree,
    };

    /// <summary>Write every tree's folder structure to the pack model: at a save, and after a folder's rename.</summary>
    public void SyncUnitFoldersToModel()
    {
        DialogueTree.SyncToModel();
        VariableTree.SyncToModel();
        IntegrationTree.SyncToModel();
        ActionSetTree.SyncToModel();
        ActorTree.SyncToModel();
        PlaceTree.SyncToModel();
        SceneTree.SyncToModel();
        NpcTree.SyncToModel();
        WallpaperTree.SyncToModel();
        EffectTree.SyncToModel();
        MusicTree.SyncToModel();
        SfxTree.SyncToModel();
        QuestTree.SyncToModel();
    }

    public RelayCommand DuplicateItemCommand { get; private set; } = null!;
    public RelayCommand CopyItemCommand { get; private set; } = null!;
    public RelayCommand PasteItemCommand { get; private set; } = null!;
    public RelayCommand RenameItemCommand { get; private set; } = null!;

    /// <summary>"+ Folder" over a tab's list, the list's tree as parameter.</summary>
    public RelayCommand AddUnitFolderCommand { get; private set; } = null!;

    /// <summary>The pencil beside a record's read-only runtime name: set one of
    /// the author's own, which stops it following the display name.</summary>
    public RelayCommand EditRuntimeNameCommand { get; private set; } = null!;
    public RelayCommand DeleteItemCommand { get; private set; } = null!;

    /// <summary>Text-prompt hook wired by the window (VM stays UI-free):
    /// (title, label, initial) → entered text, or null on cancel.</summary>
    public Func<string, string, string, string?>? PromptForText { get; set; }

    /// <summary>Info-message hook wired by the window (title, message).</summary>
    public Action<string, string>? ShowInfo { get; set; }

    /// <summary>
    /// Says something in passing, without stopping anybody: wired by the window
    /// to a notice that fades by itself. For what the author should know but
    /// need not answer - a rename that reached beyond the record being edited.
    /// A dialog there would come up in the middle of a click, since a rename
    /// is followed the moment its box is left.
    /// </summary>
    public Action<string>? ShowNotice { get; set; }

    private void Notify(string message)
    {
        if (Services.TestMode.Active) return;
        ShowNotice?.Invoke(message);
    }

    /// <summary>
    /// Say something to the author, and say nothing when there is no author.
    /// <para/>
    /// <see cref="ShowInfo"/> is wired straight to a real MessageBox by the
    /// window, so invoking it under the harness does not fail a run — it STOPS
    /// one, waiting for a click nobody is there to give, on a dialog sitting
    /// over the work of whoever started the tests. It went unnoticed for as
    /// long as it did because only a variable rename reached it, and the suite
    /// rarely renamed one. Following references on every kind of rename reached
    /// it constantly.
    /// <para/>
    /// Every notice goes through here rather than through the hook directly,
    /// which is the same single switch Tell and Ask sit behind.
    /// </summary>
    private void Announce(string title, string message)
    {
        if (Services.TestMode.Active) return;
        ShowInfo?.Invoke(title, message);
    }

    /// <summary>
    /// Save-confirmation hook wired by the window (change list, pack root) →
    /// (go ahead?, don't-ask-again ticked?). Null means no UI is attached, in
    /// which case <see cref="SavePack"/> just writes — the VM never blocks on a
    /// prompt it has no way to show.
    /// </summary>
    public Func<IReadOnlyList<Model.PackChange>, string?, (bool Proceed, bool Suppress)>? ConfirmSave { get; set; }

    /// <summary>Unique key: appends _copy / _copy2… (stripping any existing _copyN first).</summary>
    private static string UniqueKey(string baseKey, IEnumerable<string> existing)
    {
        var set = new HashSet<string>(existing, System.StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(baseKey) || !set.Contains(baseKey)) return baseKey;
        var root = System.Text.RegularExpressions.Regex.Replace(baseKey, @"_copy\d*$", "");
        for (int i = 1; ; i++)
        {
            var cand = i == 1 ? root + "_copy" : root + "_copy" + i;
            if (!set.Contains(cand)) return cand;
        }
    }

    private void DuplicateFlat<TDef, TVm>(TDef? sel, List<TDef> model, ObservableCollection<TVm> vms,
        Func<TDef, string> keyGet, Action<TDef, string> keySet, Func<TDef, TVm> makeVm, Action<TVm> onAdded)
        where TDef : class
        => AddClone(sel == null ? null : EditorClipboard.CloneOne(sel), model, vms, keyGet, keySet, makeVm, onAdded);

    private void PasteFlat<TDef, TVm>(List<TDef> model, ObservableCollection<TVm> vms,
        Func<TDef, string> keyGet, Action<TDef, string> keySet, Func<TDef, TVm> makeVm, Action<TVm> onAdded)
        where TDef : class
        => AddClone(EditorClipboard.GetItem<TDef>(), model, vms, keyGet, keySet, makeVm, onAdded);

    private void AddClone<TDef, TVm>(TDef? clone, List<TDef> model, ObservableCollection<TVm> vms,
        Func<TDef, string> keyGet, Action<TDef, string> keySet, Func<TDef, TVm> makeVm, Action<TVm> onAdded)
        where TDef : class
    {
        if (clone == null) return;
        keySet(clone, UniqueKey(keyGet(clone), model.Select(keyGet)));
        model.Add(clone);
        var vm = makeVm(clone);
        // A copy is a new record: renaming it renames its runtime name too,
        // rather than leaving "..._copy" behind (the author, 2026-10-21).
        if (vm is IDerivesKey derives) derives.DeriveKeyFromDisplayName(() => model.Select(keyGet));
        vms.Add(vm);
        onAdded(vm);
    }

    /// <summary>Loaded records: each follows its display name from its next
    /// rename if its runtime name is still that name made into a name.</summary>
    private static void WatchKeys<TVm>(IEnumerable<TVm> vms, Func<IEnumerable<string>> keys) where TVm : IDerivesKey
    {
        foreach (var vm in vms) vm.WatchDisplayName(keys);
    }

    private ActorViewModel MakeActorVm(ActorDef d)
    { var vm = new ActorViewModel(d); vm.DefaultBustKeyChanged += OnActorDefaultBustKeyChanged;
      vm.PropertyChanged += OnActorPropertyChanged; return vm; }

    /// <summary>
    /// Actor edits that other views mirror. A colour or key change repaints the
    /// dialogue node rows, which wash themselves in their speaker's colour.
    /// </summary>
    private void OnActorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActorViewModel.NameColor) ||
            e.PropertyName == nameof(ActorViewModel.Key) ||
            string.IsNullOrEmpty(e.PropertyName))
            RefreshNodeActorTints();
    }

    /// <summary>
    /// Watch a character for the two things dialogue node rows render from it —
    /// its colour and its name — and redraw them when either changes. Characters
    /// are the speakers now, so this is what the old actor subscription did.
    /// </summary>
    private CharacterViewModel HookSpeaker(CharacterViewModel vm)
    {
        vm.Translating = () => IsEditingTranslation;
        // A face added, renamed or removed on the Busts tab is one a line can
        // ask for now: the lists that offer faces, and the face the line's
        // preview shows, follow at once rather than when the line's speaker
        // next changes.
        vm.ExpressionsChanged += (_, _) =>
        {
            RebuildSelectedNodeExpressionOptions();
            RebuildExpressionKeyOptions();
            OnPropertyChanged(nameof(SelectedNodeFace));
        };
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CharacterViewModel.NameColor) ||
                e.PropertyName == nameof(CharacterViewModel.DisplayName) ||
                e.PropertyName == nameof(CharacterViewModel.Key) ||
                string.IsNullOrEmpty(e.PropertyName))
                RefreshNodeActorTints();

            // The Actor pickers list speakers by key, so a new key is a new
            // entry - under the same heading, since whose a character is never
            // changes with its name.
            if (e.PropertyName == nameof(CharacterViewModel.Key))
                RebuildActorAndBustOptions();
        };
        return vm;
    }

    /// <summary>Push a tint + label re-read to every loaded dialogue node. Cheap
    /// (a property-changed per row) and only on a speaker colour / name edit.</summary>
    private void RefreshNodeActorTints()
    {
        foreach (var d in Dialogues)
            foreach (var n in d.Nodes)
                n.RefreshActorTint();
        // The tokens on the lines take the same colours.
        Rendering.DialogueMarkup.RaiseTokenColorsChanged();
    }

    /// <summary>
    /// The notes beside a Set-Active target (1.7.0): whose bust a bust is -
    /// a character and their outfit, or one of the game's cast - and what a
    /// scene is called, where its key does not say. Nothing for the rest.
    /// And under one of the pack's variables, its description (1.9.0).
    /// </summary>
    private string? NoteFromPack(string kind, string value)
    {
        if (kind == View.OptionNotes.PackVariable) return PackVariableNote(value);
        if (kind != View.OptionNotes.Target || string.IsNullOrEmpty(value)) return null;

        foreach (var c in Characters)
            foreach (var o in c.Outfits)
                if (string.Equals(o.GameObjectName, value, StringComparison.Ordinal))
                {
                    string who = c.Display;
                    // One of the game's own outfits is known by its bust, which
                    // is what the row already says; one a pack made, by the
                    // name it was given.
                    return o.IsVanillaBust || string.IsNullOrWhiteSpace(o.Key) ? who : who + " - " + o.Key;
                }
        var game = VanillaBusts.FindByGoName(value);
        if (game != null) return game.Character;

        var scene = Scenes.FirstOrDefault(s => string.Equals(s.Key, value, StringComparison.Ordinal));
        if (scene != null && !string.IsNullOrWhiteSpace(scene.DisplayName)
            && !string.Equals(scene.DisplayName, value, StringComparison.OrdinalIgnoreCase))
            return scene.DisplayName;

        // One of the game's own scenes (1.9.0): the conversations that show it,
        // by their folder and name - the way to tell 1,255 scenes apart, and to
        // find one by the talk it belongs to.
        if (VanillaScenes.Find(value) is { } gameScene && gameScene.ShownBy.Count > 0)
            return string.Join(", ", gameScene.ShownBy.Select(by =>
            {
                string[] parts = by.Split('/');
                return parts.Length >= 2 ? parts[^2] + "/" + parts[^1] : by;
            }));
        return null;
    }

    /// <summary>The longest description drawn under a variable's name; a longer
    /// one is cut at a word with an ellipsis, so one essay cannot make a
    /// dropdown a page per item. A search matches the same text that is drawn.</summary>
    internal const int PackVariableNoteLength = 300;

    /// <summary>
    /// What the Variables tab says one of the pack's variables is for, as the
    /// note under its name in every list of the pack's variables (the author,
    /// 1.9.0: "the Pack variables show hints as well, with the contents of their
    /// description"). The outfit picker lists them as <c>$name</c>. Blank lines
    /// are closed up; empty for a variable with no description, or a name the
    /// pack does not have.
    /// </summary>
    internal string PackVariableNote(string? value)
    {
        string name = (value ?? "").Trim().TrimStart('$');
        if (name.Length == 0) return "";
        var v = Variables.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal))
                ?? Variables.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        string text = v?.Description.Trim() ?? "";
        if (text.Length == 0) return "";
        text = System.Text.RegularExpressions.Regex.Replace(text.Replace("\r\n", "\n").Replace('\r', '\n'), @"\n\s*\n+", "\n");
        if (text.Length <= PackVariableNoteLength) return text;
        int cut = text.LastIndexOfAny(new[] { ' ', '\n', '\t' }, PackVariableNoteLength - 1);
        if (cut < PackVariableNoteLength / 2) cut = PackVariableNoteLength - 1;
        return text.Substring(0, cut).TrimEnd() + "…";
    }

    /// <summary>
    /// Goes up by one whenever a pack variable's description changes, so the
    /// notes an open list has already drawn are drawn again: the dropdowns'
    /// items are names, which did not change, so nothing else would tell them.
    /// The item style binds to it (HintedItem).
    /// </summary>
    public int PackNotesVersion
    {
        get => _packNotesVersion;
        private set { _packNotesVersion = value; OnPropertyChanged(); }
    }
    private int _packNotesVersion;

    /// <summary>
    /// The colour a name token is drawn in: the player's name colour for
    /// <c>{PC}</c>, and for the family words the colour of whom each is said of
    /// (<see cref="Rendering.DialogueMarkup.TokenCharacters"/>) - this pack's
    /// colour for them, should it have changed one. A character with no colour
    /// of their own is drawn as their name is, in the ordinary one - the player,
    /// in every pack that has not given them one. Null when the pack has nobody
    /// to take a colour from, and the token keeps its ordinary mark.
    /// </summary>
    private Rendering.UiColor? TokenColorFor(string token)
    {
        CharacterViewModel? who = token == Rendering.DialogueMarkup.PlayerToken
            ? Characters.FirstOrDefault(c => c.IsPlayer)
            : SMSModForge.Shared.NameTokens.TryParse(token, out string key) ? NameTokenTarget(key)
            : Rendering.DialogueMarkup.TokenCharacters.TryGetValue(token, out var name) ? SpeakerFor(name) : null;
        if (who == null) return null;
        if (string.IsNullOrWhiteSpace(who.NameColor)) return Rendering.DialogueLook.NameFallbackColor;
        var c = who.NameColorValue;
        return new Rendering.UiColor(c.B, c.G, c.R, 255);
    }

    /// <summary>
    /// Whom a <c>{name:key}</c> in this pack's text names: the pack's character
    /// under that key - which, for one of the game's, is the entry the cast is
    /// seeded with. The runtime asks in the same order (the pack's key first),
    /// so a pack's own Sakura keyed "sakura" is the one its token means. Never
    /// the player, whose name is <c>{PC}</c>.
    /// </summary>
    internal CharacterViewModel? NameTokenTarget(string key)
        => string.IsNullOrWhiteSpace(key) ? null
         : Characters.FirstOrDefault(c => !c.IsPlayer && string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))
           // One of the game's, kept under an older key of the pack's (Master Zhen
           // as "master"): the runtime finds them by the game's key all the same.
           ?? Characters.FirstOrDefault(c => c.Model.IsVanillaCharacter
                  && string.Equals(VanillaCharacters.KeyFor(c.Model.VanillaCharacter), key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The name a <c>{name:key}</c> shows, or null for a key that is
    /// nobody's.</summary>
    private string? NameTokenName(string key)
        => NameTokenTarget(key)?.Display ?? SMSModForge.Shared.VanillaCastData.NameOfKey(key);

    /// <summary>
    /// The character a node's speaker key refers to, or null.
    /// <para/>
    /// Speakers are CHARACTERS. The separate actor list was folded into them by
    /// <see cref="Model.CharacterMerge"/>, which clears <c>pack.Actors</c> once
    /// it has — so <see cref="Actors"/> is empty on every load and looking a
    /// speaker up there always missed. The runtime keys speakers by character
    /// key too (see the plugin's ActorRegistry.Declare), so this is the same
    /// identity the pack ships.
    /// </summary>
    private CharacterViewModel? SpeakerFor(string actorKey)
    {
        if (string.IsNullOrWhiteSpace(actorKey)) return null;

        var own = Characters.FirstOrDefault(
            c => string.Equals(c.Key, actorKey, StringComparison.OrdinalIgnoreCase));
        if (own != null) return own;

        // A vanilla line names the actor ASSET, which for 69 of the game's
        // actors is not what the game calls them: the one filed as "DrFrost"
        // speaks as Doctor Frost, and the cast is keyed by the second. Without
        // this the speaker simply is not found, and a vanilla line shows a file
        // name over an empty outfit picker.
        //
        // The pack's own key is tried first and wins, so nothing here can take
        // a name an author has already claimed. And the game's actor is the
        // game's character only: a pack's own Sakura keyed "sakura" is not the
        // game's V_Sakura, whose lines took her colour, outfits and name - and
        // offered her token in the name button's "speaking here" (1.9.0 review).
        var cast = VanillaCharacters.Find(VanillaDialogueCatalog.SpokenActorName(actorKey));
        return cast == null ? null : Characters.FirstOrDefault(
            c => c.Model.IsVanillaCharacter && string.Equals(c.Model.VanillaCharacter, cast.Name, StringComparison.Ordinal))
            ?? Characters.FirstOrDefault(
            c => c.Model.IsVanillaCharacter && string.Equals(c.Key, cast.Key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The colour authored for a speaker key, or null when the speaker
    /// isn't found or left its colour blank. Backs the node-row speaker tint.</summary>
    private System.Windows.Media.Color? ActorColorFor(string actorKey)
    {
        var c = SpeakerFor(actorKey);
        if (c == null || string.IsNullOrWhiteSpace(c.NameColor)) return null;
        return c.NameColorValue;
    }

    /// <summary>The name to show for a speaker key on a node row. Falls back to
    /// the key itself, which is what an unresolved speaker should read as.</summary>
    private string ActorDisplayNameFor(string actorKey)
    {
        var c = SpeakerFor(actorKey);
        if (!string.IsNullOrWhiteSpace(c?.Display)) return c!.Display;
        // One of the game's, not in the pack's list - a character of the pack's
        // own took their key - reads as the game calls them, not by its file name.
        return VanillaCharacters.Find(VanillaDialogueCatalog.SpokenActorName(actorKey))?.Name ?? actorKey;
    }
    private SfxViewModel MakeSfxVm(SfxDef d)
    { var vm = new SfxViewModel(d); vm.PropertyChanged += OnSfxChanged; return vm; }

    private void DuplicateActiveItem()
    {
        // Beside the original, in its folder (2.0.0): what the author is copying is where they are working.
        var tree = TreeOfTab(SelectedTabIndex);
        using var beside = tree?.Beside((tree.Selected as UnitLeafNode)?.Item);
        switch (SelectedTabIndex)
        {
            case TabBusts: DuplicateOutfit(EditorClipboard.CloneOne(SelectedOutfit?.Model)); break;
            case TabPlaces: DuplicateFlat(SelectedPlace?.Model, Pack.Places, Places, p => p.Key, (p, k) => p.Key = k, d => new PlaceViewModel(d), vm => { PlaceTree.PlaceNew(vm); RebuildDialogueRoomTalkOptions(); }); break;
            case TabMapButtons: DuplicateFlat(SelectedMapButton?.Model, Pack.MapButtons, MapButtons, _ => "", (_, __) => { }, d => new MapButtonViewModel(d, RemoveMapButtonVm), vm => SelectedMapButton = vm); break;
            case TabDialogues: DuplicateDialogue(SelectedDialogue == null ? null : EditorClipboard.CloneOne(SelectedDialogue.Model)); break;
            case TabScenes: DuplicateFlat(SelectedScene?.Model, Pack.Scenes, Scenes, s => s.Key, (s, k) => s.Key = k, d => new SceneViewModel(d), PlaceNewScene); break;
            case TabNpcs: DuplicateFlat(SelectedNpc?.Model, Pack.Npcs, Npcs, n => n.Key, (n, k) => n.Key = k, d => new NpcViewModel(d), vm => { NpcTree.PlaceNew(vm); RebuildNpcOptions(); }); break;
            case TabVariables: DuplicateFlat(SelectedVariable?.Model, Pack.Variables, Variables, v => v.Name, (v, k) => v.Name = k, d => new PackVariableViewModel(d), vm => PlaceNewVariableInTree(vm)); break;
            case TabWallpapers: DuplicateFlat(SelectedWallpaper?.Model, Pack.Wallpapers, Wallpapers, w => w.Key, (w, k) => w.Key = k, d => new WallpaperViewModel(d), PlaceNewWallpaper); break;
            case TabFx: DuplicateFlat(SelectedEffect?.Model, Pack.Effects, Effects, x => x.Key, (x, k) => x.Key = k, d => new EffectViewModel(d), vm => { vm.Together = null; EffectTree.PlaceNew(vm); EffectListChanged(); }); break;
            case TabMusic: DuplicateFlat(SelectedMusic?.Model, Pack.Music, Music, m => m.Key, (m, k) => m.Key = k, d => new MusicViewModel(d), PlaceNewMusic); break;
            case TabSfx: DuplicateFlat(SelectedSfx?.Model, Pack.Sfx, Sfx, s => s.Key, (s, k) => s.Key = k, MakeSfxVm, PlaceNewSfx); break;
            case TabQuests: DuplicateFlat(SelectedQuest?.Model, Pack.Quests, Quests, q => q.Key, (q, k) => q.Key = k, MakeQuestVm, ShowNewQuest); break;
            case TabIntegration when _setsInFront: DuplicateFlat(SelectedActionSet?.Model, Pack.ActionSets, ActionSets, s => s.Key, (s, k) => s.Key = k, d => new ActionSetViewModel(d), PlaceNewActionSet); break;
            case TabIntegration: DuplicateFlat(SelectedIntegrationRule?.Model, Pack.IntegrationRules, IntegrationRules, r => r.Key, (r, k) => r.Key = k, d => new UpdateRuleViewModel(d), vm => PlaceNewIntegrationRuleInTree(vm)); break;
        }
    }

    private void CopyActiveItem()
    {
        switch (SelectedTabIndex)
        {
            case TabBusts: if (SelectedOutfit != null) EditorClipboard.SetItem(SelectedOutfit.Model); break;
            case TabPlaces: if (SelectedPlace != null) EditorClipboard.SetItem(SelectedPlace.Model); break;
            case TabMapButtons: if (SelectedMapButton != null) EditorClipboard.SetItem(SelectedMapButton.Model); break;
            case TabDialogues: if (SelectedDialogue != null) EditorClipboard.SetItem(SelectedDialogue.Model); break;
            case TabScenes: if (SelectedScene != null) EditorClipboard.SetItem(SelectedScene.Model); break;
            case TabNpcs: if (SelectedNpc != null) EditorClipboard.SetItem(SelectedNpc.Model); break;
            case TabVariables: if (SelectedVariable != null) EditorClipboard.SetItem(SelectedVariable.Model); break;
            case TabWallpapers: if (SelectedWallpaper != null) EditorClipboard.SetItem(SelectedWallpaper.Model); break;
            case TabFx: if (SelectedEffect != null) EditorClipboard.SetItem(SelectedEffect.Model); break;
            case TabMusic: if (SelectedMusic != null) EditorClipboard.SetItem(SelectedMusic.Model); break;
            case TabSfx: if (SelectedSfx != null) EditorClipboard.SetItem(SelectedSfx.Model); break;
            case TabQuests: if (SelectedQuest != null) EditorClipboard.SetItem(SelectedQuest.Model); break;
            case TabIntegration when _setsInFront: if (SelectedActionSet != null) EditorClipboard.SetItem(SelectedActionSet.Model); break;
            case TabIntegration: if (SelectedIntegrationRule != null) EditorClipboard.SetItem(SelectedIntegrationRule.Model); break;
        }
    }

    private void PasteActiveItem()
    {
        switch (SelectedTabIndex)
        {
            case TabBusts: DuplicateOutfit(EditorClipboard.GetItem<OutfitDef>()); break;
            case TabPlaces: PasteFlat(Pack.Places, Places, p => p.Key, (p, k) => p.Key = k, d => new PlaceViewModel(d), vm => { PlaceTree.PlaceNew(vm); RebuildDialogueRoomTalkOptions(); }); break;
            case TabMapButtons: PasteFlat(Pack.MapButtons, MapButtons, _ => "", (_, __) => { }, d => new MapButtonViewModel(d, RemoveMapButtonVm), vm => SelectedMapButton = vm); break;
            case TabDialogues: DuplicateDialogue(EditorClipboard.GetItem<DialogueDef>()); break;
            case TabScenes: PasteFlat(Pack.Scenes, Scenes, s => s.Key, (s, k) => s.Key = k, d => new SceneViewModel(d), PlaceNewScene); break;
            case TabNpcs: PasteFlat(Pack.Npcs, Npcs, n => n.Key, (n, k) => n.Key = k, d => new NpcViewModel(d), vm => { NpcTree.PlaceNew(vm); RebuildNpcOptions(); }); break;
            case TabVariables: PasteFlat(Pack.Variables, Variables, v => v.Name, (v, k) => v.Name = k, d => new PackVariableViewModel(d), vm => PlaceNewVariableInTree(vm)); break;
            case TabWallpapers: PasteFlat(Pack.Wallpapers, Wallpapers, w => w.Key, (w, k) => w.Key = k, d => new WallpaperViewModel(d), PlaceNewWallpaper); break;
            case TabFx: PasteFlat(Pack.Effects, Effects, x => x.Key, (x, k) => x.Key = k, d => new EffectViewModel(d), vm => { vm.Together = null; EffectTree.PlaceNew(vm); EffectListChanged(); }); break;
            case TabMusic: PasteFlat(Pack.Music, Music, m => m.Key, (m, k) => m.Key = k, d => new MusicViewModel(d), PlaceNewMusic); break;
            case TabSfx: PasteFlat(Pack.Sfx, Sfx, s => s.Key, (s, k) => s.Key = k, MakeSfxVm, PlaceNewSfx); break;
            case TabQuests: PasteFlat(Pack.Quests, Quests, q => q.Key, (q, k) => q.Key = k, MakeQuestVm, ShowNewQuest); break;
            // What was copied says which list it goes to.
            case TabIntegration when EditorClipboard.Has<ActionSetDef>(): PasteFlat(Pack.ActionSets, ActionSets, s => s.Key, (s, k) => s.Key = k, d => new ActionSetViewModel(d), PlaceNewActionSet); break;
            case TabIntegration: PasteFlat(Pack.IntegrationRules, IntegrationRules, r => r.Key, (r, k) => r.Key = k, d => new UpdateRuleViewModel(d), vm => PlaceNewIntegrationRuleInTree(vm)); break;
        }
    }

    /// <summary>Del hotkey: delete the selected item of the active tab's list.
    /// Routed through the per-tab Remove commands so CanExecute gating and any
    /// tab-specific cleanup stay in one place. Busts intentionally has no
    /// Del handling — outfit/character removal is a destructive tree edit
    /// with its own UI.</summary>
    private void DeleteActiveItem()
    {
        void Run(RelayCommand c) { if (c.CanExecute(null)) c.Execute(null); }
        switch (SelectedTabIndex)
        {
            // Whichever is selected: an outfit, else its character. An outfit
            // that cannot go (the game's own bust) does not take its character
            // with it instead.
            case TabBusts:
                if (SelectedOutfit != null) Run(RemoveOutfitCommand);
                else Run(RemoveCharacterCommand);
                break;
            case TabPlaces: Run(RemovePlaceCommand); break;
            case TabMapButtons:
                if (SelectedGameMapButton != null) Run(SelectedGameMapButton.RemoveCommand);
                else Run(RemoveMapButtonCommand);
                break;
            case TabDialogues: Run(RemoveDialogueCommand); break;
            case TabScenes: Run(RemoveSceneCommand); break;
            case TabNpcs: Run(RemoveNpcCommand); break;
            case TabVariables: Run(RemoveVariableCommand); break;
            case TabWallpapers: Run(RemoveWallpaperCommand); break;
            case TabFx: Run(RemoveEffectCommand); break;
            case TabMusic: Run(RemoveMusicCommand); break;
            case TabSfx: Run(RemoveSfxCommand); break;
            case TabQuests: Run(RemoveQuestCommand); break;
            case TabIntegration: Run(_setsInFront ? RemoveActionSetCommand : RemoveIntegrationRuleCommand); break;
        }
    }

    /// <summary>
    /// F2/F12 and the Rename button: rename what is selected in the active tab
    /// the way its Display name box does - the runtime name follows where it
    /// follows (<see cref="DerivedKey"/>), and so does everything using it
    /// (the author, 2026-10-21: the button and the box must behave the same).
    /// What has no display name - an outfit, a variable - is renamed by its
    /// only name.
    /// </summary>
    private void RenameActiveItem()
    {
        // A folder picked in the tab's sidebar is renamed where it stands.
        if (SelectedFolderOfActiveTab() is { } folder)
        {
            folder.IsRenaming = true;
            return;
        }

        switch (SelectedTabIndex)
        {
            case TabBusts when SelectedOutfit == null && SelectedCharacter is { } character:
                RenameDisplayName("rename.character", character, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { });
                break;
            case TabPlaces when SelectedPlace != null:
                RenameDisplayName("rename.place", SelectedPlace, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { RebuildDialogueRoomTalkOptions(); PlaceTree.Sort(); PlaceTree.SyncToModel(); });
                break;
            case TabDialogues when SelectedDialogue is { NameIsEditable: true }:
                RenameDisplayName("rename.dialogue", SelectedDialogue, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { });
                break;
            case TabScenes when SelectedScene != null:
                RenameDisplayName("rename.scene", SelectedScene, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { RebuildSceneOptions(); SceneTree.Sort(); SceneTree.SyncToModel(); });
                break;
            case TabNpcs when SelectedNpc != null:
                RenameDisplayName("rename.npc", SelectedNpc, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { RebuildNpcOptions(); NpcTree.Sort(); NpcTree.SyncToModel(); });
                break;
            case TabWallpapers when SelectedWallpaper != null:
                RenameDisplayName("rename.wallpaper", SelectedWallpaper, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { WallpaperTree.Sort(); WallpaperTree.SyncToModel(); });
                break;
            case TabFx when SelectedEffect != null:
                RenameDisplayName("rename.effect", SelectedEffect, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { EffectTree.Sort(); EffectTree.SyncToModel(); EffectListChanged(); });
                break;
            case TabMusic when SelectedMusic != null:
                RenameDisplayName("rename.music", SelectedMusic, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { RebuildMusicKeyOptions(); MusicTree.Sort(); MusicTree.SyncToModel(); });
                break;
            case TabSfx when SelectedSfx != null:
                RenameDisplayName("rename.sfx", SelectedSfx, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { RebuildSfxKeyOptions(); SfxTree.Sort(); SfxTree.SyncToModel(); });
                break;
            case TabQuests when SelectedQuest is { ShowsOwnPanel: true }:
                RenameDisplayName("rename.quest", SelectedQuest, v => v.Title, (v, n) => v.Title = n, v => v.Key,
                                  () => { QuestTree.Sort(); QuestTree.SyncToModel(); });
                break;
            case TabIntegration when _setsInFront && SelectedActionSet != null:
                RenameDisplayName("rename.actionSet", SelectedActionSet, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { ActionSetTree.Sort(); ActionSetTree.SyncToModel(); OnPropertyChanged(nameof(ActionSetKeyOptions)); });
                break;
            case TabIntegration when SelectedIntegrationRule != null:
                RenameDisplayName("rename.rule", SelectedIntegrationRule, v => v.DisplayName, (v, n) => v.DisplayName = n, v => v.Key,
                                  () => { IntegrationTree.Sort(); IntegrationTree.SyncToModel(); });
                break;
            default:
                RenameRuntimeName();
                break;
        }
    }

    /// <summary>
    /// Rename by prompt through the display name. Exactly what typing in the
    /// Display name box and leaving it does: the runtime name follows if it
    /// follows, and the references follow it (<see cref="FollowRename"/>).
    /// Entering the same name again still lets a "_copy" left by duplicating
    /// catch up with it.
    /// </summary>
    private void RenameDisplayName<TVm>(string what, TVm vm, Func<TVm, string> getDisplay, Action<TVm, string> setDisplay,
                                        Func<TVm, string> getKey, Action after)
        where TVm : class
    {
        var entered = PromptForText?.Invoke(Loc.T(what), Loc.T("rename.displayName"), getDisplay(vm));
        if (string.IsNullOrWhiteSpace(entered)) return;
        LastRenameSummary = "";
        Undo.Checkpoint();
        CommitPendingRenames();

        string keyBefore = getKey(vm);
        setDisplay(vm, entered.Trim());
        string keyAfter = getKey(vm);
        if (keyAfter != keyBefore)
        {
            if (RenameRuleFor(vm) is { } rule) FollowRename(vm, rule, keyBefore, keyAfter);
            Renames.Rebase(vm);
        }
        after();
    }

    /// <summary>
    /// Give the selected record a runtime name of the author's own: the pencil
    /// beside it, and F2 where there is no display name. Collisions are
    /// de-dup'd with the same _copyN scheme as paste; per-tab option rebuilds
    /// keep dropdowns referencing the key in sync. A typed key stops following
    /// the display name (the Key setters see to that).
    /// </summary>
    private void RenameRuntimeName()
    {
        switch (SelectedTabIndex)
        {
            case TabBusts:
                var ch = SelectedOutfit != null ? Characters.FirstOrDefault(c => c.Outfits.Contains(SelectedOutfit)) : null;
                if (ch != null)
                    // The GameObject name, not the key: that is what a dialogue
                    // node switches into and what an action targets a bust by.
                    // The key follows it, as it does when typed.
                    RenameKey("rename.outfit", SelectedOutfit!, v => v.GameObjectName,
                              (v, k) => v.GameObjectName = k,
                              Characters.SelectMany(c => c.Outfits)
                                        .Where(x => x != SelectedOutfit).Select(x => x.GameObjectName));
                break;
            case TabPlaces:
                if (SelectedPlace != null)
                    RenameKey("rename.place", SelectedPlace, v => v.Key, (v, k) => { v.Key = k; RebuildDialogueRoomTalkOptions(); PlaceTree.Sort(); PlaceTree.SyncToModel(); },
                              Places.Where(x => x != SelectedPlace).Select(x => x.Key));
                break;
            case TabDialogues:
                if (SelectedDialogue != null)
                    RenameKey("rename.dialogue", SelectedDialogue, v => v.Key, (v, k) => v.Key = k,
                              Dialogues.Where(x => x != SelectedDialogue).Select(x => x.Key));
                break;
            case TabScenes:
                if (SelectedScene != null)
                    RenameKey("rename.scene", SelectedScene, v => v.Key, (v, k) => { v.Key = k; RebuildSceneOptions(); SceneTree.Sort(); SceneTree.SyncToModel(); },
                              Scenes.Where(x => x != SelectedScene).Select(x => x.Key));
                break;
            case TabNpcs:
                if (SelectedNpc != null)
                    RenameKey("rename.npc", SelectedNpc, v => v.Key, (v, k) => { v.Key = k; RebuildNpcOptions(); NpcTree.Sort(); NpcTree.SyncToModel(); },
                              Npcs.Where(x => x != SelectedNpc).Select(x => x.Key));
                break;
            case TabVariables:
                if (SelectedVariable != null)
                    RenameKey("rename.variable", SelectedVariable, v => v.Name,
                              (v, k) => { v.Name = k; RebuildVariableNameOptions(); VariableTree.Sort(); VariableTree.SyncToModel(); },
                              Variables.Where(x => x != SelectedVariable).Select(x => x.Name));
                break;
            case TabWallpapers:
                if (SelectedWallpaper != null)
                    RenameKey("rename.wallpaper", SelectedWallpaper, v => v.Key, (v, k) => { v.Key = k; WallpaperTree.Sort(); WallpaperTree.SyncToModel(); },
                              Wallpapers.Where(x => x != SelectedWallpaper).Select(x => x.Key));
                break;
            case TabFx:
                if (SelectedEffect != null)
                    RenameKey("rename.effect", SelectedEffect, v => v.Key, (v, k) => { v.Key = k; EffectTree.Sort(); EffectTree.SyncToModel(); EffectListChanged(); },
                              Effects.Where(x => x != SelectedEffect).Select(x => x.Key));
                break;
            case TabMusic:
                if (SelectedMusic != null)
                    RenameKey("rename.music", SelectedMusic, v => v.Key, (v, k) => { v.Key = k; RebuildMusicKeyOptions(); MusicTree.Sort(); MusicTree.SyncToModel(); },
                              Music.Where(x => x != SelectedMusic).Select(x => x.Key));
                break;
            case TabSfx:
                if (SelectedSfx != null)
                    RenameKey("rename.sfx", SelectedSfx, v => v.Key, (v, k) => { v.Key = k; RebuildSfxKeyOptions(); SfxTree.Sort(); SfxTree.SyncToModel(); },
                              Sfx.Where(x => x != SelectedSfx).Select(x => x.Key));
                break;
            case TabQuests:
                if (SelectedQuest != null)
                    // Actions and conditions naming the quest follow it. Its
                    // players' saved progress cannot: that is filed under an id
                    // made from the key, which is why the tab says so beside it.
                    RenameKey("rename.quest", SelectedQuest, v => v.Key,
                              (v, k) => { v.Key = k; QuestTree.Sort(); QuestTree.SyncToModel(); },
                              Quests.Where(x => x != SelectedQuest).Select(x => x.Key));
                break;
            case TabIntegration when _setsInFront:
                if (SelectedActionSet != null)
                    RenameKey("rename.actionSet", SelectedActionSet, v => v.Key,
                              (v, k) => { v.Key = k; ActionSetTree.Sort(); ActionSetTree.SyncToModel(); OnPropertyChanged(nameof(ActionSetKeyOptions)); },
                              ActionSets.Where(x => x != SelectedActionSet).Select(x => x.Key));
                break;
            case TabIntegration:
                if (SelectedIntegrationRule != null)
                    // Folder membership is stored BY KEY, so a rename has to be
                    // written back or the rule would fall out of its folder on
                    // the next load.
                    RenameKey("rename.rule", SelectedIntegrationRule, v => v.Key,
                              (v, k) => { v.Key = k; IntegrationTree.Sort(); IntegrationTree.SyncToModel(); },
                              IntegrationRules.Where(x => x != SelectedIntegrationRule).Select(x => x.Key));
                break;
        }
    }

    /// <summary>The record selected in the active tab's list, or null.</summary>
    private object? SelectedRecordOfActiveTab() => SelectedTabIndex switch
    {
        TabBusts => (object?)SelectedOutfit ?? SelectedCharacter,
        TabNpcs => SelectedNpc,
        TabPlaces => SelectedPlace,
        TabMapButtons => (object?)SelectedGameMapButton ?? SelectedMapButton,
        TabDialogues => SelectedDialogue,
        TabScenes => SelectedScene,
        TabMusic => SelectedMusic,
        TabSfx => SelectedSfx,
        TabWallpapers => SelectedWallpaper,
        TabFx => SelectedEffect,
        TabVariables => SelectedVariable,
        TabIntegration => (object?)SelectedActionSet ?? SelectedIntegrationRule,
        TabQuests => SelectedQuest,
        _ => null,
    };

    /// <summary>The folder selected in the active tab's sidebar, or null when
    /// what is selected there is a record (or nothing).</summary>
    private IRenamableFolder? SelectedFolderOfActiveTab() => TreeOfTab(SelectedTabIndex)?.Selected as IRenamableFolder;

    /// <summary>The folder tree of a tab's list, or null for a tab whose list has no folders.</summary>
    internal UnitTreeController? TreeOfTab(int tab) => tab switch
    {
        TabBusts => ActorTree,
        TabPlaces => PlaceTree,
        TabNpcs => NpcTree,
        TabDialogues => DialogueTree,
        TabScenes => SceneTree,
        TabMusic => MusicTree,
        TabSfx => SfxTree,
        TabWallpapers => WallpaperTree,
        TabFx => EffectTree,
        TabVariables => VariableTree,
        TabIntegration => _setsInFront ? ActionSetTree : IntegrationTree,
        TabQuests => QuestTree,
        _ => null,
    };

    /// <summary>
    /// Give a folder the name typed over it in the sidebar. Folders are only
    /// the author's way of keeping a tab tidy - nothing in the pack refers to
    /// one - so there is nothing to follow, only the folder lists to write
    /// back.
    /// </summary>
    public void RenameFolder(IRenamableFolder folder, string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0 || name == folder.Name) return;
        Undo.Checkpoint();
        folder.Name = name;
        SyncUnitFoldersToModel();
    }

    /// <summary>Result of the last rename, surfaced to the user (e.g. "…and
    /// updated 7 references"). A rename that silently rewrites parts of the
    /// pack the user isn't looking at should say so.</summary>
    private string _lastRenameSummary = "";
    public string LastRenameSummary
    {
        get => _lastRenameSummary;
        private set { _lastRenameSummary = value; OnPropertyChanged(); }
    }

    /// <summary>What the last move in a place's hierarchy updated (e.g. "Moved 'Kid' and updated 2 rows..."), told
    /// to the author as a rename's is: null until a move rewrote a row.</summary>
    public string? LastMoveSummary { get; private set; }

    /// <summary>A move in a place's hierarchy (the drag, after 1.10.1): the rows aimed at the object keep finding it,
    /// and the author is told how many were updated, as after a rename.</summary>
    public int Moved(object holder, string name, Action move)
    {
        int refs = Services.ReferenceRenamer.KeepLevelTargets(Pack, holder, move);
        if (refs == 0) return 0;
        RefreshConditionAndActionRows();
        LastMoveSummary = Loc.P("preview.place.move.followed", refs, "name", name);
        Notify(LastMoveSummary);
        return refs;
    }

    /// <summary>
    /// Re-read every condition/action param row from its model dict. Rows read
    /// the dict live, so a bulk rewrite (variable rename) needs a nudge for
    /// already-realized bindings to catch up.
    /// </summary>
    private void RefreshConditionAndActionRows()
    {
        foreach (var d in Dialogues)
        {
            foreach (var c in d.StartConditions) RefreshCondition(c);
            foreach (var n in d.Nodes)
            {
                foreach (var c in n.Conditions) RefreshCondition(c);
                foreach (var a in n.ActionsOnStart) RefreshAction(a);
                foreach (var a in n.ActionsOnFinish) RefreshAction(a);
            }
        }
        foreach (var r in IntegrationRules)
        {
            foreach (var c in r.Conditions) RefreshCondition(c);
            foreach (var a in r.Actions) RefreshAction(a);
            foreach (var b in r.Branches)
            {
                foreach (var c in b.Conditions) RefreshCondition(c);
                foreach (var a in b.Actions) RefreshAction(a);
            }
        }
        foreach (var set in ActionSets)
            foreach (var a in set.Actions.Items) RefreshAction(a);
        foreach (var p in Places)
        {
            foreach (var h in p.OnEnterHooks.Concat(p.OnExitHooks))
            {
                foreach (var c in h.Conditions) RefreshCondition(c);
                foreach (var a in h.Actions) RefreshAction(a);
            }
            foreach (var b in p.NavigatorButtons)
                foreach (var c in b.Conditions) RefreshCondition(c);
        }
        foreach (var b in MapButtons)
            foreach (var c in b.Conditions) RefreshCondition(c);
        foreach (var b in GameMapChanges)
            foreach (var c in b.Conditions) RefreshCondition(c);
        foreach (var q in Quests)
        {
            foreach (var c in q.StartConditions.Items) RefreshCondition(c);
            foreach (var c in q.ResetConditions.Items) RefreshCondition(c);
            foreach (var list in q.OpenSiteConditions)
                foreach (var c in list.Items) RefreshCondition(c);
            foreach (var t in q.TaskRows)
            {
                foreach (var c in t.CompletionConditions.Items) RefreshCondition(c);
                foreach (var a in t.CompletionActions.Items) RefreshAction(a);
            }
        }
    }

    private static void RefreshCondition(NodeConditionViewModel c)
    {
        foreach (var row in c.ParamRows) row.Refresh();
        // Quest rows draw from their own picker rather than from param rows.
        if (c.IsQuestFamily) c.QuestPicker.RaiseAll();
        foreach (var child in c.Children) RefreshCondition(child);   // groups recurse
    }

    private static void RefreshAction(NodeActionViewModel a)
    {
        foreach (var row in a.ParamRows) row.Refresh();
        if (a.IsQuestFamily) a.QuestPicker.RaiseAll();
        if (a.OnlyIf is { } onlyIf) foreach (var c in onlyIf.Items) RefreshCondition(c);
        foreach (var b in a.DiceBranches) RefreshAction(b.Action);
    }

    /// <summary>
    /// Rename a runtime name by prompt: the pencils beside them, and F2 on what
    /// has no display name. Following the references goes the way a typed
    /// rename does (<see cref="FollowRename"/>), so the two can never disagree
    /// about what a rename reaches.
    /// </summary>
    private void RenameKey<TVm>(string what, TVm vm, Func<TVm, string> get, Action<TVm, string> set,
                                IEnumerable<string> otherKeys)
        where TVm : class
    {
        var current = get(vm);
        var entered = PromptForText?.Invoke(Loc.T(what), Loc.T("rename.newName"), current);
        if (string.IsNullOrWhiteSpace(entered) || entered.Trim() == current) return;
        LastRenameSummary = "";
        Undo.Checkpoint();

        // Anything typed and not yet followed goes first, so this rename starts
        // from the name the rest of the pack really uses.
        CommitPendingRenames();
        current = get(vm);

        string wanted = UniqueKey(entered.Trim(), otherKeys);
        set(vm, wanted);
        if (RenameRuleFor(vm) is { } rule) FollowRename(vm, rule, current, wanted);
        Renames.Rebase(vm);
    }

    /// <summary>Duplicate/paste an outfit into the selected outfit's character (else the first character).</summary>
    private void DuplicateOutfit(OutfitDef? clone)
    {
        if (clone == null) return;
        var ch = (SelectedOutfit != null ? Characters.FirstOrDefault(c => c.Outfits.Contains(SelectedOutfit)) : null)
                 ?? Characters.FirstOrDefault();
        if (ch == null) return;
        clone.Key = UniqueKey(clone.Key, ch.Model.Outfits.Select(o => o.Key));
        ch.Model.Outfits.Add(clone);
        var vm = new OutfitViewModel(clone, ch);
        ch.Outfits.Add(vm);
        SelectedOutfit = vm;
    }

    /// <summary>Duplicate/paste a dialogue: clone, de-collide key, add next to the original in the tree.</summary>
    private void DuplicateDialogue(DialogueDef? clone)
    {
        if (clone == null) return;
        clone.Key = UniqueKey(clone.Key, Pack.Dialogues.Select(d => d.Key));
        Pack.Dialogues.Add(clone);
        var vm = HookDebugTracking(new DialogueViewModel(clone));
        vm.DeriveKeyFromDisplayName(() => Dialogues);
        Dialogues.Add(vm);
        DialogueTree.PlaceNew(vm);
    }

    private void PlaceNewVariableInTree(PackVariableViewModel vm)
    {
        VariableTree.PlaceNew(vm);
        RebuildVariableNameOptions();
    }


    /// <summary>
    /// Rebuild the roomtalk picker the dialogue editor uses. Includes every
    /// vanilla roomtalk plus one entry per pack place (each pack place
    /// constructs a same-named roomtalk under <c>8_Room_Talk</c> at runtime).
    /// </summary>
    /// <summary>
    /// Replace an options collection's contents IN PLACE, without ever calling
    /// Clear(). This is load-bearing, not a micro-optimisation.
    /// <para/>
    /// These collections feed editable ComboBoxes whose <c>Text</c> (and
    /// sometimes <c>SelectedValue</c>) is TwoWay-bound straight to the model.
    /// Clearing an ItemsSource makes WPF reset the box's selection to null,
    /// which the TwoWay binding then writes BACK as an empty value — silently
    /// destroying the authored value. Because these lists rebuild on ordinary
    /// interactions (selecting a dialogue node rebuilds the variable options;
    /// loading a pack rebuilds the roomtalk options), the effect looked random:
    /// a field would empty itself on click or reload. Keeping surviving items
    /// in the collection means the ComboBox keeps its selection and never
    /// write-backs.
    /// <para/>
    /// Items are matched by value equality (records / strings), so re-created
    /// but equal entries count as surviving.
    /// <para/>
    /// Repeats in <paramref name="desired"/> are handled rather than assumed
    /// away. The first version searched from the start of the collection every
    /// time, so a value wanted twice kept finding the copy already placed:
    /// nothing was ever inserted for the second one, the collection stayed
    /// shorter than the list being applied, and the walk eventually ran off the
    /// end - "Index must be within the bounds of the List", thrown while opening
    /// a pack. Counting what is wanted and searching only from the position
    /// being filled keeps every copy.
    /// </summary>
    private static void SyncOptions<T>(ObservableCollection<T> target, System.Collections.Generic.IList<T> desired)
    {
        // How many of each value the new list wants, so a collection holding
        // two of something the list wants twice keeps both.
        var wanted = new System.Collections.Generic.Dictionary<T, int>();
        foreach (var item in desired)
        {
            if (item == null) continue;
            int held;
            wanted.TryGetValue(item, out held);
            wanted[item] = held + 1;
        }

        for (int i = target.Count - 1; i >= 0; i--)
        {
            var item = target[i];
            int spare;
            if (item != null && wanted.TryGetValue(item, out spare) && spare > 0) wanted[item] = spare - 1;
            else target.RemoveAt(i);
        }

        for (int i = 0; i < desired.Count; i++)
        {
            // From i, not from 0: everything before it is already in its final
            // place, and searching over it would keep matching an earlier copy
            // of a repeated value instead of placing this one.
            int cur = IndexOfFrom(target, desired[i], i);
            if (cur < 0) target.Insert(i, desired[i]);
            else if (cur != i) target.Move(cur, i);
        }
    }

    /// <summary>First index at or after <paramref name="from"/> holding
    /// <paramref name="value"/>, or -1.</summary>
    private static int IndexOfFrom<T>(ObservableCollection<T> list, T value, int from)
    {
        var same = System.Collections.Generic.EqualityComparer<T>.Default;
        for (int i = from; i < list.Count; i++)
            if (same.Equals(list[i], value)) return i;
        return -1;
    }

    public void RebuildDialogueRoomTalkOptions()
    {
        var roomTalkOpts = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var r in VanillaRoomTalks.All)
            roomTalkOpts.Add(new NavigatorTargetOption(
                Token: $"vanilla:{r.Name}",
                DisplayLabel: Loc.F("target.vanilla", "name", r.DisplayName, "id", r.Name)));
        foreach (var p in Places)
            roomTalkOpts.Add(new NavigatorTargetOption(
                Token: $"place:{p.Key}",
                DisplayLabel: Loc.F("target.inPack", "pack", OptionGroups.PackName, "name", p.DisplayName, "id", "place:" + p.Key)));
        foreach (var name in Pack.CustomRoomTalks)
            roomTalkOpts.Add(new NavigatorTargetOption(
                Token: $"vanilla:{name}",
                DisplayLabel: Loc.F("target.customRoomTalk.inPack", "pack", OptionGroups.PackName, "name", name)));
        // In-place sync, never Clear — see SyncOptions. A Clear here nulled the
        // Roomtalk combo's selection and wrote the empty value back, which is
        // why a dialogue's roomtalk kept vanishing on reload.
        SyncOptions(RoomTalkOptions,
            roomTalkOpts.OrderBy(r => r.DisplayLabel, System.StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>
    /// Register a new custom roomtalk and point the selected dialogue at it
    /// (token <c>vanilla:&lt;name&gt;</c>). The runtime creates the node on the
    /// fly by cloning an existing roomtalk — same as the host's CreateNewRoomTalk.
    /// </summary>
    public void AddCustomRoomTalk(string name)
    {
        name = (name ?? "").Trim();
        if (string.IsNullOrEmpty(name)) return;
        Undo.Checkpoint();
        if (!Pack.CustomRoomTalks.Contains(name) && VanillaRoomTalks.FindByName(name) == null)
            Pack.CustomRoomTalks.Add(name);
        RebuildDialogueRoomTalkOptions();
        if (SelectedDialogue != null) SelectedDialogue.RoomTalk = $"vanilla:{name}";
    }

    /// <summary>
    /// Rebuild <see cref="LevelOptions"/> — every vanilla level GO plus
    /// every pack place. Tokens match what the plugin's
    /// <c>LevelActive</c> condition resolves: <c>vanilla:&lt;goName&gt;</c>
    /// against <c>5_Levels.Find</c>, <c>place:&lt;key&gt;</c> against the
    /// pack's own place registry.
    /// </summary>
    public void RebuildLevelOptions()
    {
        var levelOpts = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var v in VanillaPlaces.All)
            levelOpts.Add(new NavigatorTargetOption(
                Token: $"vanilla:{v.GoName}",
                DisplayLabel: Loc.F("target.vanilla", "name", v.DisplayName, "id", v.GoName),
                Name: v.DisplayName));
        foreach (var p in Places)
            levelOpts.Add(new NavigatorTargetOption(
                Token: $"place:{p.Key}",
                DisplayLabel: Loc.F("target.inPack", "pack", OptionGroups.PackName, "name", p.DisplayName, "id", "place:" + p.Key),
                Name: string.IsNullOrWhiteSpace(p.DisplayName) ? p.Key : p.DisplayName));
        // In-place sync, never Clear — see SyncOptions.
        SyncOptions(LevelOptions,
            levelOpts.OrderBy(l => l.DisplayLabel, System.StringComparer.OrdinalIgnoreCase).ToList());
    }

    private void AddDialogue()
    {
        var def = new DialogueDef
        {
            Key = $"dialogue{Pack.Dialogues.Count + 1}",
            DisplayName = NewName("dialogues.newName"),
            RoomTalk = "vanilla:Beach",
            // On for a new one: the busts it brings out go when it ends.
            LeaveBustsAtEnd = true,
        };
        Pack.Dialogues.Add(def);
        var vm = HookDebugTracking(new DialogueViewModel(def));
        // A new dialogue's runtime name follows whatever display name gets
        // typed, the way a new character's does — and stops following the
        // moment the author edits the key themselves.
        vm.DeriveKeyFromDisplayName(() => Dialogues);
        Dialogues.Add(vm);
        DialogueTree.PlaceNew(vm);
    }

    /// <summary>
    /// A change to a conversation the game already has.
    /// <para/>
    /// Starts with none chosen, the same as a vanilla screen: guessing would
    /// seed a hundred lines for a decision the author has not made, and every
    /// one of the game's 722 conversations is as plausible a starting point as
    /// any other.
    /// </summary>
    private void AddVanillaDialogue()
    {
        var def = new DialogueDef { Key = $"dialogue{Pack.Dialogues.Count + 1}" };
        Pack.Dialogues.Add(def);

        var vm = HookDebugTracking(new DialogueViewModel(def)) as DialogueViewModel;
        if (vm == null) return;
        vm.WantsVanilla = true;
        Dialogues.Add(vm);

        RefreshVanillaDialogues();
        SelectedVanillaDialogue = vm;
    }

    /// <summary>
    /// The conversations still available to extend.
    /// <para/>
    /// Filtered like the UI extension picker: two extensions of one
    /// conversation would both write into the same lines, and the second to
    /// load would win silently.
    /// </summary>
    public IEnumerable<VanillaDialogueCatalog.Entry> AvailableVanillaDialogues
    {
        get
        {
            var taken = VanillaDialogues
                .Where(d => d != SelectedDialogue)
                .Select(d => d.Model.Source)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return VanillaDialogueCatalog.All.Where(e => !taken.Contains(e.Token));
        }
    }

    /// <summary>Drop a change to one of the game's own conversations. The
    /// conversation itself is untouched — it was never the pack's.</summary>
    private void RemoveVanillaDialogue()
    {
        var doomed = SelectedVanillaDialogue;
        if (doomed == null) return;

        Pack.Dialogues.Remove(doomed.Model);
        Dialogues.Remove(doomed);
        RefreshVanillaDialogues();
        SelectedVanillaDialogue = VanillaDialogues.FirstOrDefault();
        if (SelectedVanillaDialogue == null)
            SelectedDialogue = Dialogues.FirstOrDefault();
    }

    private void RemoveDialogue()
    {
        // A folder goes and its contents move up to where it was; never the dialogues in it.
        if (DialogueTree.RemoveSelectedFolderLiftChildren()) return;
        var d = (DialogueTree.Selected as UnitLeafNode)?.Item as DialogueViewModel ?? SelectedDialogue;
        if (d == null || DialogueTree.FindLeaf(d) == null) return;
        DialogueTree.RemoveLeafFor(d);
        Pack.Dialogues.Remove(d.Model);
        Dialogues.Remove(d);
        SelectedDialogue = Dialogues.FirstOrDefault();
    }

    /// <summary>
    /// A node a button or key just made: selected, and the window moves the
    /// keyboard to it (the author, 1.8.0: "make it so the + buttons switch
    /// focus to the new node instead of staying in the highlighted"), so the
    /// next Del or Ctrl+C is about the new line, not the one it came from.
    /// </summary>
    public event Action<DialogueNodeViewModel>? NodeMade;

    private void Made(DialogueNodeViewModel? node)
    {
        if (node == null) return;
        SelectedNode = node;
        NodeMade?.Invoke(node);
    }

    // Every + takes the speaker from the line it is added from - actor,
    // expression and outfit - and nothing else; see
    // DialogueViewModel.CarrySpeaker. The next line of a scene almost always
    // keeps all three, and re-picking them per line was the bulk of the
    // clicking in a long dialogue. Duplicate and copy and paste carry the rest.

    /// <summary>"+ New Node": a conversation's first line - and a new root
    /// wherever it is still called for (the tutorial, a test).</summary>
    private void AddDialogueRootNode()
    {
        if (SelectedDialogue is null) return;
        var from = (SelectedNode ?? SelectedDialogue.Nodes.LastOrDefault())?.Model;
        Made(SelectedDialogue.AddNode(parentId: null, speakerFrom: from));
    }

    private void AddDialogueChildNode()
    {
        if (SelectedDialogue is null || SelectedNode is null) return;
        Made(SelectedDialogue.AddNode(parentId: SelectedNode.Id, speakerFrom: SelectedNode.Model));
    }

    private void AddDialogueSiblingNode()
    {
        if (SelectedDialogue is null || SelectedNode is null) return;
        Made(SelectedDialogue.AddSibling(SelectedNode, speakerFrom: SelectedNode.Model));
    }

    /// <summary>
    /// Whether the window's keys are about the selected dialogue's NODES rather
    /// than the dialogue: whichever of the two was clicked last (the author,
    /// 1.8.0). Clicking a node, its row or its editor, makes it the node;
    /// clicking the dialogue list or the dialogue's own fields, the dialogue.
    /// Only Ctrl+D reaches past a list - the others answer only in the list
    /// that has the keyboard - so this is what decides what Ctrl+D copies
    /// while typing in a node's Text.
    /// </summary>
    public bool NodeKeysActive
    {
        get => _nodeKeysActive;
        set { if (_nodeKeysActive == value) return; _nodeKeysActive = value; OnPropertyChanged(); }
    }
    private bool _nodeKeysActive;

    /// <summary>Ctrl+D, window-wide: the node in the Dialogues tab when its
    /// nodes were clicked last, otherwise the active tab's record.</summary>
    public RelayCommand DuplicateHereCommand { get; private set; } = null!;

    private void RemoveDialogueNode()
    {
        if (SelectedDialogue is null || SelectedNode is null) return;
        SelectedDialogue.RemoveNode(SelectedNode);
        SelectedNode = SelectedDialogue.Nodes.FirstOrDefault();
    }

    private void AddDialogueStartCondition() => SelectedDialogue?.AddStartCondition();
    private void AddNodeActionOnStart()       => SelectedNode?.AddActionOnStart();
    private void AddNodeActionOnFinish()      => SelectedNode?.AddActionOnFinish();
    private void AddNodeCondition()           => SelectedNode?.AddCondition();

    // ── Actor rebind / options / commands ─────────────────────────────

    private void RebindActors()
    {
        // Unhook old subscriptions before clearing — otherwise the now-detached
        // ActorViewModels would keep this MainViewModel alive via the
        // DefaultBustKeyChanged delegate.
        Reshow(Actors, Pack.Actors, a => a.Model, MakeActorVm,
               dropped: a => { a.DefaultBustKeyChanged -= OnActorDefaultBustKeyChanged; a.PropertyChanged -= OnActorPropertyChanged; });
        ActorTree.Build(Actors);
        if (SelectedActor == null || !Actors.Contains(SelectedActor)) SelectedActor = Actors.FirstOrDefault();
    }

    private void OnActorDefaultBustKeyChanged(object? sender, System.EventArgs e)
        => OnPropertyChanged(nameof(SelectedNodeActorBustKey));

    /// <summary>
    /// Rebuild the actor + bust pickers. Actor keys feed the per-node
    /// actor combo. The bust list pulls from <see cref="VanillaBusts"/>
    /// plus every pack-authored outfit's GameObjectName — both forms
    /// resolve to the same <see cref="UnityEngine.GameObject.Find"/> at
    /// runtime so the picker doesn't need to differentiate beyond labels.
    /// </summary>
    public void RebuildActorAndBustOptions()
    {
        // In-place sync, never Clear — see SyncOptions.
        // Speakers come from Characters — the actor list is emptied by
        // CharacterMerge once it has folded them in, so sourcing this from
        // Actors left the node speaker dropdown permanently blank.
        // The pack's own cast, plus the game's for whichever of the game's
        // conversations is open.
        //
        // A change to one of those speaks with the game's actors - Anna and
        // Adrian are never going to be characters of this pack - so offering
        // only the pack's left the speaker of every seeded line looking like a
        // mistake, and gave an author no way to hand a new line to somebody
        // already in the scene.
        // The pack's own first, then the game's: the grouped picker files them
        // under "This pack" and "The game's own", and a heading goes where its
        // first entry is.
        var speakers = Characters
            .OrderBy(c => IsPackSpeaker(c) ? 0 : 1)
            .ThenBy(c => c.Key, System.StringComparer.OrdinalIgnoreCase)
            .Select(c => c.Key)
            .ToList();

        var conversation = SelectedDialogue;
        if (conversation != null && conversation.IsVanillaBased)
        {
            var vanilla = VanillaDialogueCatalog.Open(conversation.Model.Source);
            if (vanilla != null)
            {
                var theirs = new SortedSet<string>(System.StringComparer.OrdinalIgnoreCase);
                foreach (string role in vanilla.Roles)
                    if (!string.IsNullOrEmpty(role)) theirs.Add(role);
                foreach (var node in vanilla.Nodes.Values)
                    if (!string.IsNullOrEmpty(node.Actor)) theirs.Add(node.Actor!);

                foreach (string one in theirs)
                    if (!speakers.Contains(one, System.StringComparer.OrdinalIgnoreCase))
                        speakers.Add(one);
            }
        }

        SyncOptions(ActorOptions, speakers);
        View.Controls.ActorFaces.Use(FaceFilesOf);

        var bustOpts = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var v in VanillaBusts.All)
            bustOpts.Add(new NavigatorTargetOption(
                Token: v.GoName,
                DisplayLabel: $"Vanilla — {v.Character} ({v.GoName})"));
        foreach (var ch in Characters)
            foreach (var o in ch.Outfits)
                bustOpts.Add(new NavigatorTargetOption(
                    Token: o.GameObjectName,
                    DisplayLabel: $"Pack ({ch.Name}) — {o.GameObjectName}"));
        // In-place sync, never Clear — see SyncOptions.
        SyncOptions(BustNameOptions,
            bustOpts.OrderBy(b => b.DisplayLabel, System.StringComparer.OrdinalIgnoreCase).ToList());

        // ActorBustOptions: distinct default-bust GO names from the
        // pack's actors. Falls back to BustNameOptions when no actors
        // are declared yet so the dropdown isn't empty when the user
        // first opens it. De-duped by Token.
        var seenBust = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        var actorBustOpts = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var a in Actors)
        {
            if (string.IsNullOrEmpty(a.DefaultBustKey)) continue;
            if (!seenBust.Add(a.DefaultBustKey)) continue;
            var vb = VanillaBusts.FindByGoName(a.DefaultBustKey);
            string label = vb != null
                ? $"{a.DisplayName} → Vanilla {vb.Character} ({a.DefaultBustKey})"
                : $"{a.DisplayName} → {a.DefaultBustKey}";
            actorBustOpts.Add(new NavigatorTargetOption(
                Token: a.DefaultBustKey, DisplayLabel: label));
        }
        // In-place sync, never Clear — see SyncOptions.
        SyncOptions(ActorBustOptions,
            actorBustOpts.OrderBy(o => o.DisplayLabel, System.StringComparer.OrdinalIgnoreCase).ToList());

        RebuildExpressionKeyOptions();
    }

    /// <summary>
    /// Every expression key a line or an action can ask for: the game's four,
    /// which every bust is built with, and every key a character of the pack
    /// declares.
    /// <para/>
    /// From the characters. It was built from the old actor list, which is
    /// emptied once its actors are folded into characters - so an action that
    /// sets an expression was only ever offered the four, never a face a
    /// character of the pack was given.
    /// </summary>
    private void RebuildExpressionKeyOptions()
    {
        var exprOpts = new System.Collections.Generic.List<string> { "Happy", "Angry", "Sad", "Flirty" };
        var seenExpr = new HashSet<string>(System.StringComparer.Ordinal)
            { "Happy", "Angry", "Sad", "Flirty" };
        foreach (var c in Characters)
            foreach (var e in c.Expressions)
                if (!string.IsNullOrEmpty(e.Key) && seenExpr.Add(e.Key))
                    exprOpts.Add(e.Key);
        foreach (var a in Actors)
            foreach (var e in a.Expressions)
                if (!string.IsNullOrEmpty(e.Key) && seenExpr.Add(e.Key))
                    exprOpts.Add(e.Key);
        // In-place sync, never Clear — see SyncOptions.
        SyncOptions(ExpressionKeyOptions,
            exprOpts.OrderBy(e => e, System.StringComparer.OrdinalIgnoreCase).ToList());
    }

    private void AddActor()
    {
        var def = new ActorDef
        {
            Key = $"actor{Pack.Actors.Count + 1}",
            DisplayName = NewName("actors.newName"),
        };
        Pack.Actors.Add(def);
        var vm = new ActorViewModel(def);
        vm.DefaultBustKeyChanged += OnActorDefaultBustKeyChanged;
        vm.PropertyChanged += OnActorPropertyChanged;
        Actors.Add(vm);
        ActorTree.PlaceNew(vm);
        RebuildActorAndBustOptions();
    }

    private void RemoveActor()
    {
        if (ActorTree.RemoveSelectedFolderLiftChildren()) return;
        if (SelectedActor is null) return;
        var vm = SelectedActor;
        vm.DefaultBustKeyChanged -= OnActorDefaultBustKeyChanged;
        Pack.Actors.Remove(vm.Model);
        Actors.Remove(vm);
        ActorTree.RemoveLeafFor(vm);
        SelectedActor = Actors.FirstOrDefault();
        RebuildActorAndBustOptions();
    }

    private void AddActorExpression() => SelectedActor?.AddExpression();

    private void AddActorOutfit() => SelectedActor?.AddOutfit("");

    // ── Variable rebind / options / commands ──────────────────────────

    private void RebindVariables()
    {
        Reshow(Variables, Pack.Variables, v => v.Model, v => new PackVariableViewModel(v));
        BuildVariableTree();
        if (SelectedVariable == null || !Variables.Contains(SelectedVariable)) SelectedVariable = Variables.FirstOrDefault();
    }

    /// <summary>
    /// Keep the option lists in step with a collection's records, however they
    /// arrive and whatever is renamed.
    /// <para/>
    /// Two halves, and both are needed: the collection changing (a record added
    /// or dropped) and a record's own identity changing (renamed). The second
    /// was missing everywhere, which is why renaming a Place left "place1" in a
    /// dialogue's start conditions until something unrelated refreshed it.
    /// <para/>
    /// "Identity" means whatever a list shows: a key, a name, a display name.
    /// Matched by name rather than by type so one helper serves every kind.
    /// </summary>
    private void WatchIdentities<T>(ObservableCollection<T> collection, System.Action rebuild)
        where T : ObservableObject
    {
        void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is "Key" or "Name" or "DisplayName" or "Display") rebuild();
        }

        foreach (var item in collection) item.PropertyChanged += OnItemChanged;

        collection.CollectionChanged += (_, e) =>
        {
            if (e.OldItems != null)
                foreach (T item in e.OldItems) item.PropertyChanged -= OnItemChanged;
            if (e.NewItems != null)
                foreach (T item in e.NewItems) item.PropertyChanged += OnItemChanged;

            // A Reset reports no OldItems, so dropped view models keep their
            // handler. Harmless: the publisher is the dead one and the
            // subscriber is this long-lived view model, so nothing is held.
            RebuildOrHold(rebuild);
        };
    }

    /// <summary>
    /// Empty <paramref name="collection"/> and fill it with
    /// <paramref name="items"/>, with the option lists its changes rebuild
    /// rebuilt once, after the last item, rather than once per item (1.9.0):
    /// opening a pack, every undo and every change of language rebuilt each
    /// list as many times as the pack has records - the scene targets'
    /// fourteen hundred entries two hundred times. A rebuild makes the lists
    /// from the records as they are then, so the last one is all that shows;
    /// it runs before anything is selected, as the per-item ones did.
    /// </summary>
    /// <summary>
    /// A tab's list made to show the pack's records again, keeping every row whose record is the very one it
    /// showed (1.10.0). An undo puts back the records that differ and leaves the others the objects they were
    /// (Model.PackPieces.Apply): their rows - and whatever on screen shows them - stay as they are, where
    /// building the whole list again was most of what an undo cost (a tenth to half a second on a large
    /// pack, and the page drawn again after it). A row is made for each record that has none, rows of
    /// records no longer there are dropped, and the order is the pack's. With no row to keep - another pack -
    /// the list is simply filled.
    /// </summary>
    /// <summary>Set while the editor's language changes: <see cref="Reshow"/> keeps no row.</summary>
    private bool _remakeRows;

    private void Reshow<TDef, TVm>(ObservableCollection<TVm> rows, IList<TDef> records, Func<TVm, TDef> recordOf, Func<TDef, TVm> make,
                                   Action<TVm>? made = null, Action<TVm>? dropped = null)
        where TDef : class where TVm : class
    {
        var have = new Dictionary<TDef, TVm>(ReferenceEqualityComparer.Instance);
        if (!_remakeRows)
            foreach (var row in rows) have[recordOf(row)] = row;
        var wanted = new List<TVm>(records.Count);
        var kept = new HashSet<TVm>(ReferenceEqualityComparer.Instance);
        var fresh = new List<TVm>();
        foreach (var record in records)
        {
            if (have.TryGetValue(record, out var row) && kept.Add(row)) { wanted.Add(row); continue; }
            var one = make(record);
            wanted.Add(one);
            fresh.Add(one);
        }
        if (dropped != null)
            foreach (var row in rows)
                if (!kept.Contains(row)) dropped(row);

        _holdRebuilds++;
        try
        {
            if (kept.Count == 0)
            {
                rows.Clear();
                foreach (var row in wanted) rows.Add(row);
            }
            else
            {
                for (int i = 0; i < wanted.Count; i++)
                {
                    if (i < rows.Count && ReferenceEquals(rows[i], wanted[i])) continue;
                    int at = -1;
                    for (int k = i + 1; k < rows.Count; k++)
                        if (ReferenceEquals(rows[k], wanted[i])) { at = k; break; }
                    if (at >= 0) rows.Move(at, i);
                    else rows.Insert(i, wanted[i]);
                }
                while (rows.Count > wanted.Count) rows.RemoveAt(rows.Count - 1);
            }
        }
        finally
        {
            _holdRebuilds--;
            if (_holdRebuilds == 0)
            {
                var held = _heldRebuilds.ToList();
                _heldRebuilds.Clear();
                foreach (var rebuild in held) rebuild();
            }
        }
        if (made != null)
            foreach (var row in fresh) made(row);
    }

    private void Refill<T>(ObservableCollection<T> collection, IEnumerable<T> items)
    {
        _holdRebuilds++;
        try
        {
            collection.Clear();
            foreach (var item in items) collection.Add(item);
        }
        finally
        {
            _holdRebuilds--;
            if (_holdRebuilds == 0)
            {
                var held = _heldRebuilds.ToList();
                _heldRebuilds.Clear();
                foreach (var rebuild in held) rebuild();
            }
        }
    }

    /// <summary>Rebuild now, or once after the refill under way.</summary>
    private void RebuildOrHold(System.Action rebuild)
    {
        if (_holdRebuilds == 0) { rebuild(); return; }
        if (!_heldRebuilds.Contains(rebuild)) _heldRebuilds.Add(rebuild);
    }

    private int _holdRebuilds;
    private readonly List<System.Action> _heldRebuilds = new();

    /// <summary>Every list that shows a place's name.</summary>
    private void RebuildPlaceNameOptions()
    {
        RebuildLevelOptions();
        RebuildTargetOptions();
        RebuildDialogueRoomTalkOptions();
    }

    private void OnVariablesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
            foreach (PackVariableViewModel v in e.OldItems) v.PropertyChanged -= OnVariableIdentityChanged;
        if (e.NewItems != null)
            foreach (PackVariableViewModel v in e.NewItems) v.PropertyChanged += OnVariableIdentityChanged;
        // A Reset (Clear) reports no OldItems, so the dropped VMs keep their
        // handler. That's harmless: the publisher is the dead VM and the
        // subscriber is this long-lived view-model, so nothing is kept alive.
        _variablesRebuild ??= () => { RebuildVariableNameOptions(); PackNotesVersion++; };
        RebuildOrHold(_variablesRebuild);
    }

    private System.Action? _variablesRebuild;

    private void OnVariableIdentityChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PackVariableViewModel.Name) ||
            e.PropertyName == nameof(PackVariableViewModel.Type))
            RebuildVariableNameOptions();
        if (e.PropertyName == nameof(PackVariableViewModel.Name) ||
            e.PropertyName == nameof(PackVariableViewModel.Description))
            PackNotesVersion++;
    }

    public void RebuildVariableNameOptions()
    {
        // In-place sync, never Clear — see SyncOptions. This runs on every
        // dialogue-node selection, and a Clear here nulled the bound Name
        // combo of every open condition/action row, writing the empty value
        // back: the "variable name vanishes when I click a node" bug.
        var all = new System.Collections.Generic.List<string>();
        var lists = new System.Collections.Generic.List<string>();
        foreach (var v in Variables.OrderBy(v => v.Name, System.StringComparer.OrdinalIgnoreCase))
        {
            all.Add(v.Name);
            // List-typed variables also surface in the
            // List-only dropdown used by AddToList /
            // RemoveFromList / ClearList action params.
            if (v.Model.Type == PackVariableType.List) lists.Add(v.Name);
        }
        SyncOptions(VariableNameOptions, all);
        SyncOptions(ListVariableNameOptions, lists);

        // The grouped view files each name under its folder when the name
        // arrives, and never looks again - so filing an existing variable into
        // a folder left it under its old heading for as long as the view lived.
        // Regroup when the filing changed, and only then: this runs on every
        // node selection, and a view reset for nothing is churn under every
        // open picker.
        string filing = string.Join("\n", all.Select(n => n + "\t" + FolderOf(n)));
        if (_variableNamesGrouped != null && filing != _variableFiling)
            _variableNamesGrouped.Refresh();
        _variableFiling = filing;
    }

    private string _variableFiling = "";

    /// <summary>
    /// Rebuilds <see cref="MusicKeyOptions"/>. Called after rebind, add and
    /// remove operations so the music dropdowns stay current.
    /// </summary>
    public void RebuildMusicKeyOptions()
    {
        // In-place sync, never Clear — see SyncOptions.
        var keys = Music.Where(m => !m.ChangesGame).OrderBy(m => m.Key, System.StringComparer.OrdinalIgnoreCase)
                        .Select(m => m.Key).ToList();

        // The pack's own tracks, then the game's. Every one of these fields
        // resolves a name against the children of 12_AudioPlayer, and the
        // game's tracks live there beside the pack's, so naming one is
        // ordinary authoring — it is how a button or a scene puts the normal
        // music back. Listing them spares the author having to know the
        // spelling of something they never wrote. See VanillaMusic for where
        // the names come from and what they do not cover.
        var all = new System.Collections.Generic.List<string>(keys);
        foreach (var track in VanillaMusic.All)
            if (!keys.Contains(track, System.StringComparer.OrdinalIgnoreCase))
                all.Add(track);
        SyncOptions(MusicKeyOptions, all);
    }

    /// <summary>
    /// <see cref="MusicKeyOptions"/> under "This pack" / "The game's own"
    /// headings, for the Music action's picker.
    /// </summary>
    /// <remarks>
    /// Built once and held. The view sits on top of the live collection, so the
    /// in-place edits SyncOptions makes reach it and an item that changes side
    /// lands under the other heading on its own — nothing here needs a Refresh,
    /// which matters because a Reset would take the editable box's text down
    /// with it.
    /// <para/>
    /// Every picker binds this one view, so they would otherwise share its
    /// current item: the bindings set IsSynchronizedWithCurrentItem to False,
    /// which is only the default while ItemsSource is a plain list.
    /// </remarks>
    public System.ComponentModel.ICollectionView MusicKeyOptionsGrouped =>
        _musicKeyOptionsGrouped ??= GroupByOrigin(MusicKeyOptions);
    private System.ComponentModel.ICollectionView? _musicKeyOptionsGrouped;


    /// <summary>A grouped view over a music name list. The group description
    /// takes a null property name, which hands the converter the string itself
    /// rather than a property of it.</summary>
    /// <summary>
    /// A dropdown's items under headings, from whatever question suits that
    /// list.
    /// <para/>
    /// Grouping is not a nicety on the longest of these: the game's variables
    /// are 1,926 names in one flat list, which is a scroll bar with no
    /// landmarks. Under their 64 owning lists it is a place to look rather than
    /// a place to hunt.
    /// <para/>
    /// The view stays live over the source collection, so a heading appears the
    /// moment the first thing that belongs under it does.
    /// </summary>
    private static System.ComponentModel.ICollectionView GroupUnder<T>(
        System.Collections.Generic.IEnumerable<T> source,
        System.Func<object?, string> heading, bool sortHeadings = true)
        => OptionGroups.Under(source, heading, sortHeadings);

    private static System.ComponentModel.ICollectionView GroupByOrigin(
        ObservableCollection<string> source)
    {
        var src = new System.Windows.Data.CollectionViewSource { Source = source };
        src.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(
            null, View.Converters.MusicOriginConverter.Instance));
        return src.View;
    }

    /// <summary>
    /// Every sound a button could make: the pack's own first, then the game's.
    /// <para/>
    /// One list rather than two pickers, because from where an author stands
    /// there is one question - what does this sound like - and the answer comes
    /// from whichever place happens to have it. The pack's own lead because
    /// they are the ones being authored, and because a name in both places
    /// resolves to the pack's.
    /// </summary>
    public ObservableCollection<string> ButtonSoundOptions { get; } = new();

    /// <summary>Rebuilds <see cref="SfxKeyOptions"/> from the SFX tab.</summary>
    public void RebuildSfxKeyOptions()
    {
        CuesChanged();
        // In-place sync, never Clear — see SyncOptions.
        var keys = Sfx.Where(s => !s.ChangesGame).OrderBy(s => s.Key, System.StringComparer.OrdinalIgnoreCase)
                      .Select(s => s.Key).ToList();
        SyncOptions(SfxKeyOptions, keys);

        var both = new System.Collections.Generic.List<string>(keys);
        foreach (var name in Rendering.VanillaUiLibrary.SoundNames)
            if (!both.Contains(name, System.StringComparer.OrdinalIgnoreCase)) both.Add(name);
        SyncOptions(ButtonSoundOptions, both);
        RegroupOptions();
        RebuildSceneShowOptions();
    }

    /// <summary>
    /// Rebuilds <see cref="BustNameOnlyOptions"/> from every outfit's bust
    /// GameObject. Read straight from the models so a just-renamed entry is
    /// picked up. Called whenever a dialogue node / integration rule is selected
    /// (when the target editors appear) and on pack load.
    /// </summary>
    public void RebuildGameObjectNameOptions()
    {
        var busts = new System.Collections.Generic.SortedSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var ch in Characters)
            foreach (var o in ch.Outfits)
                if (!string.IsNullOrWhiteSpace(o.GameObjectName)) busts.Add(o.GameObjectName);

        // In-place sync, never Clear — see SyncOptions. This one rebuilds on
        // every node selection, so a Clear here emptied bound Target combos.
        SyncOptions(BustNameOnlyOptions, busts.ToList());

        // A scene or a sound moved folder since the pickers last looked.
        RegroupOptions();
    }

    private void AddVariable()
    {
        var def = new PackVariableDef
        {
            Name = $"var{Pack.Variables.Count + 1}",
            Type = PackVariableType.Bool,
            DefaultValue = "false",
            Persisted = true,
        };
        Pack.Variables.Add(def);
        var vm = new PackVariableViewModel(def);
        Variables.Add(vm);
        PlaceNewVariableInTree(vm);
    }

    private void RemoveVariable()
    {
        // A folder goes and its contents move up to where it was; never the variables in it.
        if (VariableTree.RemoveSelectedFolderLiftChildren()) return;
        var v = (VariableTree.Selected as UnitLeafNode)?.Item as PackVariableViewModel ?? SelectedVariable;
        if (v != null && VariableTree.FindLeaf(v) != null)
        {
            VariableTree.RemoveLeafFor(v);
            Pack.Variables.Remove(v.Model);
            Variables.Remove(v);
            SelectedVariable = Variables.FirstOrDefault();
        }
        RebuildVariableNameOptions();
    }

    // ── Scene rebind / options / commands ─────────────────────────────

    private void RebindScenes()
    {
        Reshow(Scenes, Pack.Scenes, s => s.Model, s => new SceneViewModel(s), made: s => s.WatchDisplayName(() => Scenes.Select(x => x.Key)));
        // A change to one of the game's scenes with none picked yet, still called
        // what it was added as (an undo, a reopened pack): the first pick names it.
        string placeholder = NewName("scenes.game.newName");
        foreach (var s in Scenes)
            if (s.IsGameScene && string.IsNullOrEmpty(s.Model.Source) && s.DisplayName == placeholder)
                s.StartsAs(placeholder);
        // Build the folder tree the left-hand list binds to. Missing this call
        // (unlike every other tab) left the Scenes list blank on load even
        // though the collection was populated — the detail pane still opened
        // the first scene, which is how the empty list gave itself away.
        // The pack's own only: changes to the game's scenes have a list of
        // their own under it.
        SceneTree.Build(Scenes.Where(s => !s.IsGameScene).ToList());
        RefreshGameScenes();
        // The scene picked stays picked while it is still there.
        if (SelectedScene != null && Scenes.Contains(SelectedScene)) return;
        _selectedGameScene = null;
        OnPropertyChanged(nameof(SelectedGameScene));
        SelectFirstScene();
    }

    /// <summary>
    /// After the list is made again or a scene removed: the pack's first scene,
    /// else the first change to the game's - picked through the list it is in,
    /// so the panel never shows one of the game's scenes that their list does
    /// not have selected (which left the game's list's Remove off, and the
    /// tab's Remove taking the scene out of everything but that list).
    /// </summary>
    private void SelectFirstScene()
    {
        var own = Scenes.FirstOrDefault(s => !s.IsGameScene);
        if (own != null || GameScenes.Count == 0)
        {
            LetGoOfGameScene();
            SelectedScene = own;
            return;
        }
        SelectedGameScene = GameScenes[0];
    }

    // ── The game's scenes (1.9.0) ────────────────────────────────────
    //
    // Changes to scenes the game already has, listed apart from the pack's
    // own as the Dialogues tab lists changes to the game's conversations: the
    // pack's are ones it made and can file in folders, these are the game's,
    // found by where they sit. Still in Scenes as well, which stays the whole
    // list - keys, the scene options of actions, and saving want every one.

    /// <summary>The pack's changes to the game's scenes.</summary>
    public ObservableCollection<SceneViewModel> GameScenes { get; } = new();

    /// <summary>Rebuild the list from the whole one.</summary>
    public void RefreshGameScenes()
    {
        foreach (var s in GameScenes) s.PropertyChanged -= GameSceneRenamed;
        var wanted = Scenes.Where(s => s.IsGameScene).OrderBy(s => s.Display, StringComparer.OrdinalIgnoreCase).ToList();
        GameScenes.Clear();
        foreach (var s in wanted) { GameScenes.Add(s); s.PropertyChanged += GameSceneRenamed; }
        GameSceneChoices.Refresh();
    }

    /// <summary>
    /// A change renamed - picking a scene names it after the scene - moves to
    /// where its new name sorts, as it would stand when the pack is opened
    /// again. Moved rather than the list made again, so it stays selected.
    /// </summary>
    private void GameSceneRenamed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SceneViewModel.Display) || sender is not SceneViewModel moved) return;
        int at = GameScenes.IndexOf(moved);
        if (at < 0) return;
        int to = 0;
        foreach (var other in GameScenes)
            if (!ReferenceEquals(other, moved) && StringComparer.OrdinalIgnoreCase.Compare(other.Display, moved.Display) <= 0) to++;
        if (to != at) GameScenes.Move(at, to);
    }

    private SceneViewModel? _selectedGameScene;

    /// <summary>The change picked in the game's list. Shares the detail pane
    /// with the tree, since both edit a scene.</summary>
    public SceneViewModel? SelectedGameScene
    {
        get => _selectedGameScene;
        set
        {
            _selectedGameScene = value;
            OnPropertyChanged();
            if (value != null)
            {
                // The picker's list made for this one BEFORE the panel shows it:
                // made after, the list still held what the previous one may pick
                // and not this one's own, while the panel already wrote into
                // this one - its own pick shown as none, or another's written in.
                GameSceneChoices.Refresh();
                SelectedScene = value;
                // The tree lets go, so coming back to one of the pack's scenes
                // is a real change rather than a click on a row the control
                // still thinks is selected.
                SceneTree.Deselect();
            }
        }
    }

    /// <summary>The game's list lets go when the tree picks one of the pack's.</summary>
    private void LetGoOfGameScene()
    {
        if (_selectedGameScene == null) return;
        _selectedGameScene = null;
        OnPropertyChanged(nameof(SelectedGameScene));
    }

    private string _gameSceneSearch = "";

    /// <summary>What the game's scene picker is narrowed to: words in the
    /// scene's name, its group, or what shows it.</summary>
    public string GameSceneSearch
    {
        get => _gameSceneSearch;
        set
        {
            if (_gameSceneSearch == (value ?? "")) return;
            _gameSceneSearch = value ?? "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasGameSceneSearch));
            GameSceneChoices.Refresh();
        }
    }

    /// <summary>Whether the picker's search box has anything in it (its hint
    /// shows while it has not).</summary>
    public bool HasGameSceneSearch => _gameSceneSearch.Length > 0;

    private System.ComponentModel.ICollectionView? _gameSceneChoices;

    /// <summary>
    /// The game's scenes the picker offers: every one the editor knows, less
    /// those another change in this pack already takes - two changes to one
    /// scene would both dress the same object, and the later would win
    /// silently - narrowed by <see cref="GameSceneSearch"/>, grouped by where
    /// they sit.
    /// </summary>
    public System.ComponentModel.ICollectionView GameSceneChoices
    {
        get
        {
            if (_gameSceneChoices != null) return _gameSceneChoices;
            var view = new System.Windows.Data.ListCollectionView(VanillaScenes.All.ToList());
            view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(VanillaScenes.Scene.Group)));
            view.Filter = o => o is VanillaScenes.Scene s && OffersGameScene(s);
            return _gameSceneChoices = view;
        }
    }

    private bool OffersGameScene(VanillaScenes.Scene s)
    {
        // The one picked in the game's list - set before the panel follows it.
        var current = _selectedGameScene ?? SelectedScene;
        if (current?.Model.Source == s.Path) return true;
        if (Scenes.Any(x => x != current && x.IsGameScene && x.Model.Source == s.Path)) return false;
        string q = _gameSceneSearch.Trim();
        if (q.Length == 0) return true;
        foreach (var word in q.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (s.Path.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0
                && !s.ShownBy.Any(b => b.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0))
                return false;
        return true;
    }

    /// <summary>Whether the editor has its catalogue of the game's scenes; the
    /// tab says so when it does not.</summary>
    public bool HasGameSceneCatalog => VanillaScenes.All.Count > 0;

    /// <summary>
    /// A change to one of the game's scenes, with none chosen yet: the picker
    /// in the panel is where it is chosen. Everything starts as the game's -
    /// no picture, no frame, its own sound.
    /// </summary>
    private void AddGameScene()
    {
        string name = NewName("scenes.game.newName");
        var def = new SceneDef
        {
            Source = "",
            Key = $"scene{Pack.Scenes.Count + 1}",
            DisplayName = name,
            Sound = SceneSoundMode.None,
        };
        Pack.Scenes.Add(def);
        var vm = new SceneViewModel(def);
        vm.StartsAs(name);
        Scenes.Add(vm);
        vm.DeriveKeyFromDisplayName(() => Scenes.Select(x => x.Key));
        GameSceneSearch = "";
        RefreshGameScenes();
        RebuildSceneOptions();
        SelectedGameScene = vm;
    }

    /// <summary>Drop a change to one of the game's scenes. The scene itself is
    /// untouched - it was never the pack's.</summary>
    private void RemoveGameScene()
    {
        var doomed = SelectedGameScene;
        if (doomed == null) return;
        Pack.Scenes.Remove(doomed.Model);
        Scenes.Remove(doomed);
        _selectedGameScene = null;
        RefreshGameScenes();
        RebuildSceneOptions();
        // The next of the game's, so a row of changes can be cleared one after
        // another; with none left, the pack's own.
        if (GameScenes.Count > 0) SelectedGameScene = GameScenes[0];
        else SelectFirstScene();
    }

    /// <summary>
    /// A scene just duplicated or pasted, put where it belongs. A change to one
    /// of the game's scenes goes in their list - with none chosen when this
    /// pack already changes that scene, so it is a copy of the changes to put
    /// on another rather than a second change to the same one.
    /// </summary>
    private void PlaceNewScene(SceneViewModel vm)
    {
        if (vm.IsGameScene)
        {
            if (Scenes.Any(x => x != vm && x.IsGameScene && x.Model.Source == vm.Model.Source && !string.IsNullOrEmpty(x.Model.Source)))
            {
                vm.Model.Source = "";
                vm.StartsAs(vm.DisplayName);
            }
            RefreshGameScenes();
            RebuildSceneOptions();
            SelectedGameScene = vm;
            return;
        }
        SceneTree.PlaceNew(vm);
        RebuildSceneOptions();
    }

    /// <summary>
    /// Rebuilds the <see cref="VanillaFrameOptions"/> list once. The catalog
    /// is static across the editor's lifetime so there's no input event
    /// that needs to re-run this; it's separated out only because
    /// construction-time and after-Open both need it.
    /// </summary>
    public void RebuildVanillaFrameOptions()
    {
        VanillaFrameOptions.Clear();
        foreach (var f in VanillaFrames.All.OrderBy(f => f.DisplayName, System.StringComparer.OrdinalIgnoreCase))
            VanillaFrameOptions.Add(new NavigatorTargetOption(
                Token: f.FileName,
                DisplayLabel: $"{f.DisplayName} ({f.FileName})"));
    }

    /// <summary>
    /// Rebuilds <see cref="SceneOptions"/> from the pack's scene list. The
    /// <c>ActivateScene</c> action's combo binds to this. Tokens are bare
    /// scene keys — the runtime looks them up in its per-pack scene
    /// registry.
    /// </summary>
    /// <summary>
    /// Rebuilds <see cref="UiIdOptions"/> from the pack's own screens. Called
    /// whenever the list of screens changes, and when one is renamed - the id
    /// is what an action stores, so a rename that did not reach here would
    /// leave actions pointing at a screen that no longer answers to that name.
    /// </summary>
    public void RebuildUiOptions()
    {
        var options = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var u in Uis.Where(u => !u.IsVanillaBased)
                             .OrderBy(u => string.IsNullOrWhiteSpace(u.Name) ? u.Model.Id : u.Name,
                                      System.StringComparer.OrdinalIgnoreCase))
        {
            string id = u.Model.Id;
            if (string.IsNullOrWhiteSpace(id)) continue;

            string screen = string.IsNullOrWhiteSpace(u.Name) ? id : u.Name;
            options.Add(new NavigatorTargetOption(id, $"{screen} ({id})"));

            // In tree order under their screen, not alphabetically: the list is
            // read as a hierarchy, and a child three lines under its parent is
            // how an author finds it.
            foreach (var node in u.Model.Nodes) AddUiTargets(options, id, screen, node, "");
        }
        SyncOptions(UiIdOptions, options);
    }

    /// <summary>
    /// One entry per object inside a screen, addressed the way the runtime
    /// reads it: the screen's id, a slash, then the path down from the screen's
    /// root. The whole path rather than the object's bare name, because names
    /// repeat - a screen copied from the game's own has several objects called
    /// "Image" - and a bare name would resolve to whichever the walk met first.
    /// </summary>
    private static void AddUiTargets(System.Collections.Generic.List<NavigatorTargetOption> into,
                                     string id, string screen, UiNodeDef node, string prefix)
    {
        if (node == null || string.IsNullOrWhiteSpace(node.Name)) return;

        string path = string.IsNullOrEmpty(prefix) ? node.Name : prefix + "/" + node.Name;
        string token = $"{id}/{path}";

        // Two children of one object can share a name - a card copied from the
        // game's own screen carries two called "Image" - and then both have the
        // same address. Offered once, because that is how many of them the
        // address can actually reach: the runtime walks direct children by name
        // and stops at the first. Listing it twice would promise something the
        // second one cannot do.
        if (!into.Any(o => string.Equals(o.Token, token, StringComparison.Ordinal)))
            into.Add(new NavigatorTargetOption(token, $"{screen} \u2014 {path}"));

        foreach (var child in node.Children) AddUiTargets(into, id, screen, child, path);
    }

    public void RebuildSceneOptions()
    {
        // In-place sync, never Clear — see SyncOptions.
        var sceneOpts = new System.Collections.Generic.List<NavigatorTargetOption>();
        var sceneKeys = new System.Collections.Generic.List<string>();
        foreach (var s in Scenes.OrderBy(
                     s => string.IsNullOrWhiteSpace(s.DisplayName) ? s.Key : s.DisplayName,
                     System.StringComparer.OrdinalIgnoreCase))
        {
            sceneOpts.Add(new NavigatorTargetOption(
                Token: s.Key,
                DisplayLabel: string.IsNullOrWhiteSpace(s.DisplayName) ? s.Key : $"{s.DisplayName} ({s.Key})"));
            if (!string.IsNullOrWhiteSpace(s.Key)) sceneKeys.Add(s.Key);
        }
        SyncOptions(SceneOptions, sceneOpts);
        SyncOptions(SceneKeyOptions, sceneKeys);

        // The Scene category's list: the same keys, then the game's scenes this
        // pack does not change (one it changes is there by its key).
        var changed = new System.Collections.Generic.HashSet<string>(
            Scenes.Where(s => s.IsGameScene && !string.IsNullOrEmpty(s.Model.Source)).Select(s => s.Model.Source!),
            StringComparer.Ordinal);
        var targets = new System.Collections.Generic.List<string>(sceneKeys);
        foreach (var game in VanillaScenes.All)
            if (!changed.Contains(game.Path)) targets.Add(game.Path);
        SyncOptions(SceneTargetOptions, targets);
        _sceneTargetsLive?.Regroup();
    }

    private const string SexyFrame = "SexyFrame.png";

    private void AddScene()
    {
        var def = new SceneDef
        {
            Key = $"scene{Pack.Scenes.Count + 1}",
            DisplayName = NewName("scenes.newName"),
            // As the game's own scenes beside it are made (the author,
            // 2026-10-21): the "sexy" frame, and the kiss sound as one shows.
            // Only for a scene added now - one loaded without either keeps
            // SceneDef's defaults, or every older pack would change.
            VanillaFrame = SexyFrame,
            Sound = SceneSoundMode.Kiss,
        };
        Pack.Scenes.Add(def);
        var vm = new SceneViewModel(def);
        Scenes.Add(vm);
        // A unit the author just added follows its display name until they
        // type a key of their own — see DerivedKey.
        vm.DeriveKeyFromDisplayName(() => Scenes.Select(x => x.Key));
        SceneTree.PlaceNew(vm);
        RebuildSceneOptions();
        // Select what was just created, the way adding a variable or a dialogue
        // node does. Without it the detail pane keeps showing the previous
        // selection — or nothing at all on a fresh pack — and the new scene
        // reads as "the button did nothing".
        SelectedScene = vm;
    }

    private void RemoveScene()
    {
        if (SelectedGameScene != null && ReferenceEquals(SelectedGameScene, SelectedScene)) { RemoveGameScene(); return; }
        if (SceneTree.RemoveSelectedFolderLiftChildren()) return;
        if (SelectedScene is null) return;
        var vm = SelectedScene;
        if (vm.IsGameScene)
        {
            // One of the game's, however it came to be showing: out of their list
            // too, not left there as a row of nothing.
            _selectedGameScene = vm;
            RemoveGameScene();
            return;
        }
        Pack.Scenes.Remove(vm.Model);
        Scenes.Remove(vm);
        SceneTree.RemoveLeafFor(vm);
        SelectFirstScene();
        RebuildSceneOptions();
    }

    public void RebuildNpcOptions()
    {
        // In-place sync, never Clear — see SyncOptions.
        var opts = new System.Collections.Generic.List<NavigatorTargetOption>();
        foreach (var n in Npcs.OrderBy(n => n.Key, System.StringComparer.OrdinalIgnoreCase))
            if (!string.IsNullOrWhiteSpace(n.Key))
                opts.Add(new NavigatorTargetOption(
                    Token: n.Key,
                    DisplayLabel: string.IsNullOrWhiteSpace(n.DisplayName) ? n.DisplayName : $"{n.DisplayName} ({n.Key})"));
        SyncOptions(NpcKeyOptions, opts);
    }

    private void AddNpc()
    {
        var def = new NpcDef
        {
            Key = $"npc{Pack.Npcs.Count + 1}",
            DisplayName = NewName("npcs.newName"),
        };
        Pack.Npcs.Add(def);
        var vm = new NpcViewModel(def);
        Npcs.Add(vm);
        // A unit the author just added follows its display name until they
        // type a key of their own — see DerivedKey.
        vm.DeriveKeyFromDisplayName(() => Npcs.Select(x => x.Key));
        NpcTree.PlaceNew(vm);
        RebuildNpcOptions();
    }

    private void RemoveNpc()
    {
        if (NpcTree.RemoveSelectedFolderLiftChildren()) return;
        if (SelectedNpc is null) return;
        var vm = SelectedNpc;
        Pack.Npcs.Remove(vm.Model);
        Npcs.Remove(vm);
        NpcTree.RemoveLeafFor(vm);
        SelectedNpc = Npcs.FirstOrDefault();
        RebuildNpcOptions();
    }

    // ── Wallpaper / Music / SFX rebind + commands ─────────────────────
    //
    // These three lists round-trip through the pack manifest as
    // plain JSON arrays; the tabs are bare collection editors (no
    // option dropdowns to rebuild). Add / Remove mirrors the Scenes
    // pattern. Selecting a freshly added entry steers the editor
    // straight at it so the user can start filling in fields without
    // a second click.

    private void RebindWallpapers()
    {
        Reshow(Wallpapers, Pack.Wallpapers, w => w.Model, w => new WallpaperViewModel(w), made: w => w.WatchDisplayName(() => Wallpapers.Select(x => x.Key)));
        WallpaperTree.Build(Wallpapers);
        if (SelectedWallpaper == null ? !GameWallpapers.ShowsCard : !Wallpapers.Contains(SelectedWallpaper)) SelectedWallpaper = Wallpapers.FirstOrDefault();
        RebuildWallpaperOptions();   // a pack with none has the game's
        ShowGameWallpapers();
    }

    private void RebindNpcs()
    {
        Reshow(Npcs, Pack.Npcs, n => n.Model, n => new NpcViewModel(n), made: n => n.WatchDisplayName(() => Npcs.Select(x => x.Key)));
        NpcTree.Build(Npcs);
        if (SelectedNpc == null ? !GamePeople.ShowsCard : !Npcs.Contains(SelectedNpc)) SelectedNpc = Npcs.FirstOrDefault();
        if (SelectedTabIndex == MainTab.Npcs || GamePeople.Rows.Count > 0) GamePeople.Refresh();
    }

    // ── Effects (the FX tab, 1.10.0) ──────────────────────────────────

    private void RebindEffects()
    {
        Reshow(Effects, Pack.Effects, x => x.Model, x => new EffectViewModel(x), made: x => x.WatchDisplayName(() => Effects.Select(e => e.Key)));
        EffectTree.Build(Effects);
        if (SelectedEffect == null ? !GameEffects.ShowsCard : !Effects.Contains(SelectedEffect)) SelectedEffect = Effects.FirstOrDefault();
        EffectListChanged();
    }

    private void AddEffect()
    {
        var def = new EffectDef
        {
            Key = $"effect{Pack.Effects.Count + 1}",
            DisplayName = Loc.T("fx.newEffect"),
        };
        AddEffectOf(def);
    }

    private void AddEffectOf(EffectDef def, string? named = null)
    {
        Pack.Effects.Add(def);
        var vm = new EffectViewModel(def);
        Effects.Add(vm);
        vm.DeriveKeyFromDisplayName(() => Effects.Select(x => x.Key));
        if (named != null) vm.DisplayName = named;   // its runtime name follows
        EffectTree.PlaceNew(vm);
        EffectListChanged();
    }

    private void RemoveEffect()
    {
        if (EffectTree.RemoveSelectedFolderLiftChildren()) return;
        if (SelectedEffect is null) return;
        var vm = SelectedEffect;
        EffectPartners.Part(Effects, vm);
        Pack.Effects.Remove(vm.Model);
        Effects.Remove(vm);
        EffectTree.RemoveLeafFor(vm);
        SelectedEffect = Effects.FirstOrDefault();
        EffectListChanged();
    }

    private void AddWallpaper()
    {
        var def = new WallpaperDef
        {
            Key = $"wallpaper{Pack.Wallpapers.Count + 1}",
            DisplayName = NewName("wallpapers.newName"),
        };
        AddWallpaperOf(def);
    }

    private void AddWallpaperOf(WallpaperDef def, string? named = null)
    {
        Pack.Wallpapers.Add(def);
        var vm = new WallpaperViewModel(def);
        Wallpapers.Add(vm);
        // A unit the author just added follows its display name until they
        // type a key of their own — see DerivedKey.
        vm.DeriveKeyFromDisplayName(() => Wallpapers.Select(x => x.Key));
        if (named != null) vm.DisplayName = named;   // its runtime name follows
        PlaceNewWallpaper(vm);
    }

    private void RemoveWallpaper()
    {
        if (WallpaperTree.RemoveSelectedFolderLiftChildren()) return;
        if (SelectedWallpaper is null) return;
        var vm = SelectedWallpaper;
        Pack.Wallpapers.Remove(vm.Model);
        Wallpapers.Remove(vm);
        WallpaperTree.RemoveLeafFor(vm);
        SelectedWallpaper = Wallpapers.FirstOrDefault();
        ShowGameWallpapers();
    }

    private void RebindMusic()
    {
        Reshow(Music, Pack.Music, m => m.Model, m => new MusicViewModel(m),
               made: m => { m.PropertyChanged += OnMusicChanged; m.WatchDisplayName(() => Music.Select(x => x.Key)); },
               dropped: m => m.PropertyChanged -= OnMusicChanged);
        MusicTree.Build(Music);
        if (SelectedMusic == null ? !GameTracks.ShowsCard : !Music.Contains(SelectedMusic)) SelectedMusic = Music.FirstOrDefault();
        RebuildMusicKeyOptions();
        ShowGameTracks();
    }

    /// <summary>
    /// Keep the music dropdowns current when a track's key changes.
    /// <para/>
    /// SFX has had this; music did not, so a renamed track went on being
    /// offered under its old key until the app restarted - and picking that
    /// stale key wrote a reference to a track that no longer exists. It matters
    /// more now that a key follows the display name, because renaming is how a
    /// key changes at all.
    /// </summary>
    private void OnMusicChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MusicViewModel.Key))
        {
            RebuildMusicKeyOptions();
            if (ReferenceEquals(sender, SelectedMusic)) RefreshMusicUses();
        }
        // A different recording picked: the strip reads it.
        if (e.PropertyName == nameof(MusicViewModel.AudioPath) && ReferenceEquals(sender, SelectedMusic))
            MusicEditor?.Reload();
        // Looping or not: the strip's loop marks show or go.
        if (e.PropertyName is nameof(MusicViewModel.Loops) or nameof(MusicViewModel.LoopText)
            && ReferenceEquals(sender, SelectedMusic))
            MusicEditor?.LoopChanged();
        if (e.PropertyName == nameof(MusicViewModel.Speed) && ReferenceEquals(sender, SelectedMusic)) MusicEditor?.SpeedChanged();
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(MusicViewModel.Replaces) or nameof(MusicViewModel.Display))
            ShowGameTracks();
    }

    // ── The Music tab's game tracks and uses (2026-12-08) ─────────────

    /// <summary>The game's own tracks, under the pack's (2.0.0): what each plays, and which the pack changes or replaces.</summary>
    public GameTrackList GameTracks { get; }

    private void ShowGameTracks()
    {
        if (SelectedTabIndex == MainTab.Music || GameTracks.Rows.Count > 0) GameTracks.Refresh();
    }

    /// <summary>A record of the pack's that changes one of the game's tracks, as the card's button makes it.</summary>
    internal void ChangeGameTrack(GameTrackRow row)
        => AddMusicOf(new MusicDef { Key = $"music{Pack.Music.Count + 1}", Changes = row.Id }, row.Name);

    /// <summary>A track of the pack's that plays in one's place, its recording still to be picked.</summary>
    internal void ReplaceGameTrack(GameTrackRow row)
        => AddMusicOf(new MusicDef { Key = $"music{Pack.Music.Count + 1}", DisplayName = NewName("music.newName"), Replaces = row.Id });

    /// <summary>A copy of one that changes the game's, in a pack that changes that one already: a track of its own.</summary>
    private void PlaceNewMusic(MusicViewModel vm)
    {
        if (vm.Model.Changes is { } changes && Pack.Music.Any(m => m != vm.Model && m.Changes == changes)) vm.LetGoOfTheGames();
        MusicTree.PlaceNew(vm);
        RebuildMusicKeyOptions();
        ShowGameTracks();
    }

    private RelayCommand? _hearGameTrack, _stopGameTrack;

    /// <summary>
    /// The track playing from the Music tab - a pack's, from its row, its record or its editor, or one of the game's -
    /// and what it is: its name, and its recording with how long it lasts. Null while nothing is, or while what plays
    /// is a sound. Shown at the window's top once the Music tab is left with it still playing, with a Stop (Arco's
    /// visual round 2: "If we move out of the Music tab while a song is still being previewed, I wanted it to keep
    /// playing but also make a small player with info on the music and a stop button to appear on the top").
    /// </summary>
    public (string Name, string Detail)? NowPlaying
    {
        get => _nowPlaying;
        private set
        {
            if (_nowPlaying == value) return;
            _nowPlaying = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NowPlayingName));
            OnPropertyChanged(nameof(NowPlayingDetail));
            OnPropertyChanged(nameof(ShowsMiniPlayer));
        }
    }
    private (string Name, string Detail)? _nowPlaying;

    public string NowPlayingName => _nowPlaying?.Name ?? "";
    public string NowPlayingDetail => _nowPlaying?.Detail ?? "";

    /// <summary>The small player is up: a track plays and the Music tab, which has its own Stop, is not the one open.</summary>
    public bool ShowsMiniPlayer => _nowPlaying != null && SelectedTabIndex != MainTab.Music;

    /// <summary>What the next thing to start playing is, said by what asks for it; taken when it starts.</summary>
    private (string Name, string File)? _startingTrack;

    private void PreviewPlayingChanged()
    {
        if (!_sfxPreview.IsPlaying)
        {
            NowPlaying = null;
            GameTrackPlaying = null;
            return;
        }
        // Said by what played it, or the track open on the Music tab when its editor plays it.
        var track = _startingTrack;
        _startingTrack = null;
        if (track == null && SelectedTabIndex == MainTab.Music && SelectedMusic is { } open)
            track = (TrackName(open), FileOf(open));
        if (track is not { } t) { NowPlaying = null; return; }
        string file = Path.GetFileName(t.File ?? "");
        string detail = _sfxPreview.Length is { } length
            ? Loc.F("miniPlayer.detail", "file", file, "length", length.ToString(length.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss"))
            : file;
        NowPlaying = (t.Name, detail);
    }

    private static string TrackName(MusicViewModel music)
        => string.IsNullOrWhiteSpace(music.DisplayName) ? music.Key : music.DisplayName;

    /// <summary>What a track plays, for the small player: the game's recording where the pack changes a track of the game's.</summary>
    private static string FileOf(MusicViewModel music)
        => music.ChangesGame ? VanillaMusic.RecordingOf(music.Model.Changes) ?? "" : music.AudioPath;

    /// <summary>The record's button beside its own Play (2.0.0): the track as the game has it, to hear the change against.</summary>
    public RelayCommand HearGameTrackCommand => _hearGameTrack ??= new RelayCommand(
        _ => PlayGameTrack(SelectedMusic?.Model.Changes), _ => GameTrackRow.HasCopy(SelectedMusic?.Model.Changes));

    /// <summary>Stops it.</summary>
    public RelayCommand StopGameTrackCommand => _stopGameTrack ??= new RelayCommand(_ =>
    {
        _sfxPreview.Stop();
        GameTrackPlaying = null;
    });

    /// <summary>Which of the game's songs was played last, and for which track; null when none is.</summary>
    public string? GameTrackPlaying
    {
        get => _gameTrackPlaying;
        private set { if (_gameTrackPlaying == value) return; _gameTrackPlaying = value; OnPropertyChanged(); }
    }
    private string? _gameTrackPlaying;

    /// <summary>How many times each track with songs to pick from was played: the next press plays the next song.</summary>
    private readonly Dictionary<string, int> _gameSongTurns = new(StringComparer.Ordinal);

    /// <summary>
    /// One of the game's tracks, from the editor's copy of what it plays (<see cref="VanillaMusic.PreviewOf"/>), as
    /// loud as the game plays it: its AudioSource's volume through the game's mixer, as a pack's track is played.
    /// The game's own Music picks one of six songs each time it starts: here each press plays the next, so all six
    /// can be heard, and the line under the list says which. Once, as a pack's track is played.
    /// </summary>
    /// <param name="times">How many times as loud, and <paramref name="speed"/> as fast, where a pack changes it.</param>
    internal void PlayGameTrack(string? track, float? times = null, double speed = 1)
    {
        var songs = VanillaMusic.SongsOf(track).Where(s => VanillaMusic.PreviewOf(s) != null).ToList();
        if (track == null || songs.Count == 0) return;
        _gameSongTurns.TryGetValue(track, out int turn);
        int at = turn % songs.Count;
        _gameSongTurns[track] = turn + 1;
        _startingTrack = (track, songs[at]);
        string copy = VanillaMusic.PreviewOf(songs[at])!;
        float gain = GameLoudness.GameTrack(track, times);
        if (speed == 1) _sfxPreview.Play(copy, gain);
        else
        {
            var sound = Services.Audio.AudioData.Load(copy);
            _sfxPreview.Play(new Services.Audio.AudioData(sound.Channels.Select(c => Shared.SoundChange.Make(c, 1, 1f, (float)speed)).ToArray(), sound.SampleRate), gain);
        }
        _startingTrack = null;
        GameTrackPlaying = songs.Count > 1
            ? Loc.F("music.game.playingOf", "track", track, "song", songs[at], "at", at + 1, "count", songs.Count)
            : Loc.F("music.game.playing", "track", track, "song", songs[at]);
    }

    /// <summary>What the Music tab's preview was last asked to play, for tests.</summary>
    internal Services.SfxPreviewPlayer MusicPreviewPlayer => _sfxPreview;

    private IReadOnlyList<GameTrackOption>? _replaceOptions;

    /// <summary>None, then the game's tracks with what each plays.</summary>
    public IReadOnlyList<GameTrackOption> ReplaceOptions => _replaceOptions ??=
        new[] { new GameTrackOption("", Loc.T("music.replaces.none")) }
            .Concat(VanillaMusic.All.Select(n => new GameTrackOption(n,
                VanillaMusic.SongLine(n) is { } song ? Loc.F("music.replaces.option", "track", n, "song", song) : n)))
            .ToList();

    /// <summary>Where the selected track plays: each line, rule, place and button that switches to it, a click
    /// away (2026-12-08). Read again when a track is picked, when the tab is opened and when its name changes,
    /// so it is never more than one tab change behind the pack.</summary>
    public IReadOnlyList<MusicUseRow> SelectedMusicUses { get; private set; } = Array.Empty<MusicUseRow>();

    public string SelectedMusicUsesHeading => Loc.P("music.uses.heading", SelectedMusicUses.Count);

    public void RefreshMusicUses()
    {
        SelectedMusicUses = SelectedMusic == null
            ? Array.Empty<MusicUseRow>()
            : Services.MusicUses.Of(Pack, SelectedMusic.Model.Changes ?? SelectedMusic.Key).Select(u => new MusicUseRow(u)).ToList();
        OnPropertyChanged(nameof(SelectedMusicUses));
        OnPropertyChanged(nameof(SelectedMusicUsesHeading));
    }

    private void AddMusic()
        => AddMusicOf(new MusicDef { Key = $"music{Pack.Music.Count + 1}", DisplayName = NewName("music.newName") });

    private void AddMusicOf(MusicDef def, string? named = null)
    {
        Pack.Music.Add(def);
        var vm = new MusicViewModel(def);
        vm.PropertyChanged += OnMusicChanged;
        Music.Add(vm);
        // A unit the author just added follows its display name until they
        // type a key of their own — see DerivedKey.
        vm.DeriveKeyFromDisplayName(() => Music.Select(x => x.Key));
        if (named != null) vm.DisplayName = named;   // its runtime name follows
        PlaceNewMusic(vm);
    }

    private void RemoveMusic()
    {
        if (MusicTree.RemoveSelectedFolderLiftChildren()) return;
        if (SelectedMusic is null) return;
        var vm = SelectedMusic;
        Pack.Music.Remove(vm.Model);
        Music.Remove(vm);
        MusicTree.RemoveLeafFor(vm);
        SelectedMusic = Music.FirstOrDefault();
        RebuildMusicKeyOptions();
        ShowGameTracks();
    }

    /// <summary>
    /// A quest's view model, wired so rows naming it follow its key.
    /// <para/>
    /// Handles the keys that move on their own - a new quest's key following its
    /// title, a task's following its name - and task renames. Renaming a quest
    /// goes through RenameKey, which follows references itself.
    /// </summary>
    private QuestViewModel MakeQuestVm(QuestDef def)
    {
        var vm = new QuestViewModel(def);
        vm.KeyDerived += (oldKey, newKey) =>
        {
            if (Services.ReferenceRenamer.Rename(Pack, Services.RefKind.Quest, oldKey, newKey) > 0)
                RefreshConditionAndActionRows();
        };
        vm.TaskKeyChanged += (oldKey, newKey) =>
        {
            int renamed = vm.IsVanillaExtension
                ? Services.ReferenceRenamer.RenameQuestTask(Pack, vm.Source, oldKey, newKey, vanilla: true)
                : Services.ReferenceRenamer.RenameQuestTask(Pack, vm.Key, oldKey, newKey);
            if (renamed > 0) RefreshConditionAndActionRows();
        };
        return vm;
    }

    private void RebindQuests()
    {
        Reshow(Quests, Pack.Quests, q => q.Model, MakeQuestVm);
        QuestTree.Build(Quests.Where(q => !q.ShowsVanillaPanel).ToList());
        RefreshVanillaQuests();
        // The quest picked stays picked while it is still there.
        if (SelectedQuest != null && Quests.Contains(SelectedQuest)) return;
        _selectedVanillaQuest = null;
        OnPropertyChanged(nameof(SelectedVanillaQuest));
        var first = Quests.FirstOrDefault(q => !q.ShowsVanillaPanel);
        if (first != null) SelectedQuest = first;
        else if (VanillaQuestEntries.Count > 0) SelectedVanillaQuest = VanillaQuestEntries[0];
        else SelectedQuest = null;
    }

    private void AddQuest()
    {
        var def = new QuestDef
        {
            Key = CharacterDef.UniqueIdentifier("Quest" + (Pack.Quests.Count + 1), Pack.Quests.Select(q => q.Key)),
            Title = "",
        };
        Pack.Quests.Add(def);
        var vm = MakeQuestVm(def);
        Quests.Add(vm);
        // The key follows the title from here until somebody renames it - so a
        // quest is never saved under "Quest3" because its title came second.
        vm.DeriveKeyFromTitle(() => Quests.Select(x => x.Key));
        vm.Title = NewName("quests.newName", translated: true);
        QuestTree.PlaceNew(vm);
        SelectedQuest = vm;
    }

    /// <summary>
    /// An entry about one of the game's own quests.
    /// <para/>
    /// It arrives naming none: the quest is chosen from the picker at the top
    /// of the panel, and until one is chosen the entry does nothing and is
    /// saved as nothing.
    /// </summary>
    private void AddVanillaQuest()
    {
        var def = new QuestDef
        {
            Key = CharacterDef.UniqueIdentifier("Extension" + (Pack.Quests.Count + 1), Pack.Quests.Select(q => q.Key)),
            Title = "",
        };
        Pack.Quests.Add(def);
        var vm = MakeQuestVm(def);
        Quests.Add(vm);
        // The key follows the quest that gets picked, the way a pack quest's
        // follows its title.
        vm.DeriveKeyFromTitle(() => Quests.Select(x => x.Key));
        vm.WantsVanilla = true;
        ShowNewQuest(vm);
    }

    /// <summary>Drop an entry about one of the game's quests. The game's quest
    /// itself is untouched - it was never the pack's.</summary>
    private void RemoveVanillaQuest()
    {
        var doomed = SelectedVanillaQuest;
        if (doomed == null) return;

        Pack.Quests.Remove(doomed.Model);
        Quests.Remove(doomed);
        RefreshVanillaQuests();
        SelectedVanillaQuest = VanillaQuestEntries.FirstOrDefault();
        if (SelectedVanillaQuest == null)
            SelectedQuest = Quests.FirstOrDefault(q => !q.ShowsVanillaPanel);
    }

    /// <summary>
    /// Go from a place the game changes a quest to the conversation it is in,
    /// with the line selected. A conversation the pack does not change yet is
    /// added to its vanilla conversations first, which changes nothing until a
    /// line is edited - and the author is asked, since it is a new entry.
    /// <para/>
    /// The window calls this rather than a command, and announces the tab
    /// switch in <paramref name="beforeSwitch"/>: a switch nobody announced is
    /// logged as a stray one, and an announcement made before the question
    /// would have lapsed while the question was open. Returns whether it
    /// switched, so the window can scroll to the line.
    /// </summary>
    internal bool OpenVanillaConversation(GameQuestSiteViewModel site, Action? beforeSwitch = null)
    {
        var entry = VanillaDialogueCatalog.Find(site.Conversation);
        if (entry == null) return false;

        var dialogue = Dialogues.FirstOrDefault(
            d => string.Equals(d.Model.Source, entry.Token, StringComparison.OrdinalIgnoreCase));
        if (dialogue == null)
        {
            var answer = Ask(Loc.F("dialogues.openGames.ask", "conversation", entry.Id),
                             Loc.T("dialogues.openGames.title"), MessageBoxButton.YesNo, MessageBoxImage.Question,
                             whenNobodyIsThere: MessageBoxResult.Yes);
            if (answer != MessageBoxResult.Yes) return false;

            Undo.Checkpoint();
            AddVanillaDialogue();
            dialogue = SelectedVanillaDialogue;
            if (dialogue == null) return false;
            dialogue.VanillaSource = entry;
            RefreshVanillaDialogues();
            Undo.Checkpoint();
        }

        beforeSwitch?.Invoke();
        SelectedTabIndex = TabDialogues;
        SelectedVanillaDialogue = dialogue;
        if (site.Site.IsDialogue && site.Site.Node is long node)
            SelectedNode = dialogue.Nodes.FirstOrDefault(n => n.Id == unchecked((int)node));
        return true;
    }

    // -- The game's own conditions ----------------------------------
    //
    // Taken out of a script's list (IGameConditionEditor.SetRemoved), or out
    // of a conversation's line (SetLineConditions). Both show on the Quests
    // tab and the Dialogues tab, so both tell every open quest and
    // conversation once they change.

    public bool IsRemoved(string by, string script, Newtonsoft.Json.Linq.JArray at, int index)
    {
        string key = Shared.GameConditionEdits.GateKey(by, script, Shared.GameConditionEdits.PathText(at));
        return Pack.VanillaGates.Any(g => g.Key == key && g.Removed.Any(r => r.Index == index));
    }

    public void SetRemoved(string by, string script, Newtonsoft.Json.Linq.JArray at, int index,
                           string type, string title, bool removed)
    {
        string key = Shared.GameConditionEdits.GateKey(by, script, Shared.GameConditionEdits.PathText(at));
        var gate = Pack.VanillaGates.FirstOrDefault(g => g.Key == key);
        if (removed)
        {
            if (gate == null)
            {
                gate = new GameGateEditDef
                {
                    By = by ?? "", Script = script ?? "",
                    At = (Newtonsoft.Json.Linq.JArray)(at ?? new Newtonsoft.Json.Linq.JArray()).DeepClone(),
                };
                Pack.VanillaGates.Add(gate);
            }
            if (!gate.Removed.Any(r => r.Index == index))
            {
                gate.Removed.Add(new RemovedConditionDef { Index = index, Type = type ?? "", Title = title ?? "" });
                gate.Removed.Sort((a, b) => a.Index.CompareTo(b.Index));
            }
        }
        else if (gate != null)
        {
            gate.Removed.RemoveAll(r => r.Index == index);
            // Kept only while it takes something out.
            if (gate.Removed.Count == 0) Pack.VanillaGates.Remove(gate);
        }
        GameConditionsChanged();
    }

    public IReadOnlyList<NodeConditionDef> LineConditions(string dialogue, long node)
    {
        var entry = VanillaDialogueCatalog.Find(dialogue);
        if (entry == null) return Array.Empty<NodeConditionDef>();
        var line = ExtensionOf(entry)?.Model.Nodes.FirstOrDefault(n => n.Id == unchecked((int)node));
        if (line != null) return line.Conditions;

        var game = VanillaDialogueCatalog.Open(dialogue)?.Node(node);
        return game == null
            ? Array.Empty<NodeConditionDef>()
            : VanillaDialogueConditions.TranslateAll(game.Conditions, out _);
    }

    public void SetLineConditions(string dialogue, long node, List<NodeConditionDef> conditions)
    {
        var entry = VanillaDialogueCatalog.Find(dialogue);
        if (entry == null) return;

        // A change to a line is a change to the conversation, so the pack's
        // version of it is made if it has none - without moving the
        // Dialogues tab to it.
        var extension = ExtensionOf(entry) ?? NewVanillaDialogue(entry);
        var line = extension?.Model.Nodes.FirstOrDefault(n => n.Id == unchecked((int)node));
        if (extension == null || line == null) return;

        line.Conditions = conditions;
        extension.LineChanged(line);
        GameConditionsChanged();
    }

    private DialogueViewModel? ExtensionOf(VanillaDialogueCatalog.Entry entry)
        => Dialogues.FirstOrDefault(d => string.Equals(d.Model.Source, entry.Token, StringComparison.OrdinalIgnoreCase));

    /// <summary>The pack's version of one of the game's conversations, made
    /// the way + Vanilla makes one, but left unselected.</summary>
    private DialogueViewModel? NewVanillaDialogue(VanillaDialogueCatalog.Entry entry)
    {
        var def = new DialogueDef { Key = $"dialogue{Pack.Dialogues.Count + 1}" };
        Pack.Dialogues.Add(def);
        if (HookDebugTracking(new DialogueViewModel(def)) is not DialogueViewModel vm) return null;
        vm.WantsVanilla = true;
        Dialogues.Add(vm);
        vm.VanillaSource = entry;
        RefreshVanillaDialogues();
        return vm;
    }

    private void GameConditionsChanged()
    {
        foreach (var quest in Quests) quest.RefreshGameConditions();
        foreach (var dialogue in Dialogues) dialogue.RefreshGameConditions();
    }

    private void RenameQuestTask()
    {
        var quest = SelectedQuest;
        var task = quest?.SelectedTask;
        if (quest == null || task == null) return;

        // The key setter tells the quest, and the handler in MakeQuestVm
        // rewrites the rows - so this only has to pick a name free in the quest.
        RenameKey("rename.task", task, t => t.Key, (t, k) => t.Key = k,
                  quest.AllTaskKeys.Where(k => k != task.Key));
    }

    private void RemoveQuest()
    {
        if (QuestTree.RemoveSelectedFolderLiftChildren()) return;
        if (SelectedQuest is null || SelectedQuest.ShowsVanillaPanel) return;
        var vm = SelectedQuest;
        Pack.Quests.Remove(vm.Model);
        Quests.Remove(vm);
        QuestTree.RemoveLeafFor(vm);
        SelectedQuest = Quests.FirstOrDefault(q => !q.ShowsVanillaPanel);
    }

    private void RebindSfx()
    {
        Reshow(Sfx, Pack.Sfx, s => s.Model, s => new SfxViewModel(s),
               made: s => { s.PropertyChanged += OnSfxChanged; s.WatchDisplayName(() => Sfx.Select(x => x.Key)); },
               dropped: s => s.PropertyChanged -= OnSfxChanged);
        SfxTree.Build(Sfx);
        if (SelectedSfx == null ? !GameSounds.ShowsCard : !Sfx.Contains(SelectedSfx)) SelectedSfx = Sfx.FirstOrDefault();
        RebuildSfxKeyOptions();
        ShowGameSounds();
    }

    /// <summary>Keep the PlaySFX <c>clip</c> dropdown current when an SFX's key
    /// is renamed (otherwise it showed the stale key until an app restart).</summary>
    /// <summary>The pack's sound cues as last read; null when they have to
    /// be read again.</summary>
    private System.Collections.Generic.IReadOnlyList<string>? _cuePatterns;

    /// <summary>The sounds or their patterns changed: every line marking them
    /// is drawn again.</summary>
    private void CuesChanged()
    {
        _cuePatterns = null;
        Rendering.DialogueMarkup.RaiseTokenColorsChanged();
        RebuildCueRows();
    }

    // ── The selected line's sounds (1.8.0) ───────────────────────────────

    /// <summary>One row per sound whose pattern is in the selected line, in
    /// reading order: the node editor's "Sounds in this line".</summary>
    public System.Collections.ObjectModel.ObservableCollection<CueRowViewModel> SelectedNodeCueRows { get; } = new();

    /// <summary>The box shows only while the line has a sound in it.</summary>
    public bool SelectedNodeHasCues => SelectedNodeCueRows.Count > 0;

    /// <summary>
    /// The rows again, from the line's text in the pack's own words - the
    /// words its sounds listen for, whatever language is being edited - and
    /// the pack's patterns as they are now. Kept as they are while the line
    /// still has the same sounds in the same order, so a slider being dragged
    /// is not swapped from under the mouse by the text being typed.
    /// </summary>
    private void RebuildCueRows()
    {
        var node = SelectedNode;
        var matches = new System.Collections.Generic.List<Shared.SoundCues.Match>();
        if (node != null)
        {
            string text;
            using (OwnWords()) text = node.Model.Text ?? "";
            matches = Shared.SoundCues.Find(text, Services.Audio.LineSounds.Patterns(Pack));
        }
        bool same = SelectedNodeCueRows.Count == matches.Count
                    && SelectedNodeCueRows.Select(r => (r.Match.Order, r.Match.Pattern.ToLowerInvariant()))
                                          .SequenceEqual(matches.Select(m => (m.Order, m.Pattern.ToLowerInvariant())))
                    && (SelectedNodeCueRows.Count == 0 || _cueRowsFor == node);
        if (same) return;
        SelectedNodeCueRows.Clear();
        _cueRowsFor = node;
        for (int i = 0; i < matches.Count; i++)
            SelectedNodeCueRows.Add(new CueRowViewModel(node!.Model, matches[i], i == 0 ? null : matches[i - 1],
                                                        () => { node.CuesChanged(); OnPropertyChanged(nameof(HasUnsavedChanges)); }));
        OnPropertyChanged(nameof(SelectedNodeHasCues));
        PlayLineSoundsCommand.Raise();
    }

    private DialogueNodeViewModel? _cueRowsFor;

    private readonly Services.SfxPreviewPlayer _linePlayer = new();

    private RelayCommand? _playLineSounds;
    /// <summary>The selected line's sounds, as the game will play them.</summary>
    public RelayCommand PlayLineSoundsCommand => _playLineSounds ??= new RelayCommand(
        () => PlayLineSounds(), () => SelectedNodeCueRows.Count > 0 && PackRoot != null);

    private RelayCommand? _stopLineSounds;
    public RelayCommand StopLineSoundsCommand => _stopLineSounds ??= new RelayCommand(() => _linePlayer.Stop());

    /// <summary>What "Play the line" played, for the tests that measure it.</summary>
    internal Services.SfxPreviewPlayer LinePlayer => _linePlayer;

    /// <summary>
    /// Plan the selected line's sounds the way the game will (see
    /// <see cref="Services.Audio.LineSounds"/>), mix them, play the mix. The
    /// typewriter is timed by the speaker's typing speed; one the pack does
    /// not give a speed types at the plugin's default.
    /// </summary>
    internal Services.Audio.AudioData? PlayLineSounds()
    {
        var node = SelectedNode;
        if (node == null || PackRoot == null) return null;
        string text;
        using (OwnWords()) text = node.Model.Text ?? "";
        var speaker = Pack.Characters.FirstOrDefault(c => string.Equals(c.Key, node.Actor, StringComparison.OrdinalIgnoreCase));
        double speed = speaker?.Typewriter?.Frequency ?? DefaultTypingSpeed;
        var read = new System.Collections.Generic.Dictionary<string, Services.Audio.AudioData?>(StringComparer.OrdinalIgnoreCase);
        Services.Audio.AudioData? Load(string file)
        {
            if (read.TryGetValue(file, out var known)) return known;
            try { return read[file] = Services.Audio.AudioData.Load(file); }
            catch (Exception) { return read[file] = null; }
        }
        var pieces = Services.Audio.LineSounds.Plan(Pack, PackRoot, text, node.Model.Cues, speed, Load);
        var mix = Services.Audio.LineSounds.Mix(pieces.Select(p => (read[p.File]!, p.Start, p.Gain)));
        _linePlayer.Play(mix, 1f);
        return mix;
    }

    /// <summary>How fast a speaker the pack gives no speed types: the
    /// plugin's own default (RuntimeActorFactory.DefaultFrequency).</summary>
    internal const int DefaultTypingSpeed = 45;

    private void OnSfxChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SfxViewModel.Key)) RebuildSfxKeyOptions();
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SfxViewModel.Display)) ShowGameSounds();
        if (e.PropertyName == nameof(SfxViewModel.TextPatternsCsv)) CuesChanged();
        // A different recording picked: the strip reads it.
        if (e.PropertyName == nameof(SfxViewModel.AudioPath) && ReferenceEquals(sender, SelectedSfx))
            SfxEditor?.Reload();
    }

    private SfxEditorViewModel? _sfxEditor;

    /// <summary>The sound editor for the selected sound (1.7.0): its strip,
    /// cuts and effects. Rebuilt with the selection, and with the pack's
    /// folder, which is where the recordings are read from.</summary>
    public SfxEditorViewModel? SfxEditor
    {
        get => _sfxEditor;
        private set { _sfxEditor = value; OnPropertyChanged(); }
    }

    private void RebuildSfxEditor()
    {
        _sfxPreview.Stop();
        SfxEditor = SelectedSfx == null ? null
            : new SfxEditorViewModel(EditableSound.Of(SelectedSfx.Model), () => PackRoot, () => Undo.Checkpoint(), _sfxPreview);
    }

    private SfxEditorViewModel? _musicEditor;

    /// <summary>The same editor for the selected music track (1.7.0): one
    /// recording, no variants, the same cuts and effects.</summary>
    public SfxEditorViewModel? MusicEditor
    {
        get => _musicEditor;
        private set { _musicEditor = value; OnPropertyChanged(); }
    }

    private void RebuildMusicEditor()
    {
        _sfxPreview.Stop();
        MusicEditor = SelectedMusic == null || SelectedMusic.SaysNoLoopPart ? null
            : new SfxEditorViewModel(EditableSound.Of(SelectedMusic.Model), () => PackRoot, () => Undo.Checkpoint(), _sfxPreview);
    }

    private void AddSfx()
        => AddSfxOf(new SfxDef { Key = $"sfx{Pack.Sfx.Count + 1}", DisplayName = NewName("sfx.newName") });

    private void AddSfxOf(SfxDef def, string? named = null)
    {
        Pack.Sfx.Add(def);
        var vm = new SfxViewModel(def);
        vm.PropertyChanged += OnSfxChanged;
        Sfx.Add(vm);
        // A unit the author just added follows its display name until they
        // type a key of their own — see DerivedKey.
        vm.DeriveKeyFromDisplayName(() => Sfx.Select(x => x.Key));
        if (named != null) vm.DisplayName = named;   // its runtime name follows
        PlaceNewSfx(vm);
    }

    private void RemoveSfx()
    {
        if (SfxTree.RemoveSelectedFolderLiftChildren()) return;
        if (SelectedSfx is null) return;
        var vm = SelectedSfx;
        vm.PropertyChanged -= OnSfxChanged;
        Pack.Sfx.Remove(vm.Model);
        Sfx.Remove(vm);
        SfxTree.RemoveLeafFor(vm);
        SelectedSfx = Sfx.FirstOrDefault();
        RebuildSfxKeyOptions();
        ShowGameSounds();
    }

    private readonly Services.SfxPreviewPlayer _sfxPreview = new();

    /// <summary>One of the pack's auto-trigger patterns, for the button over a
    /// dialogue line that writes one in (the author, 1.7.0).</summary>
    public sealed record SfxPatternOption(string Pattern, string SfxName, SfxViewModel Sfx) : IUnchanging;

    /// <summary>
    /// Every auto-trigger pattern in the pack, by sound and then in the order
    /// the sound lists them: what a line can say to make a sound play by
    /// itself.
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<SfxPatternOption> SfxPatternOptions()
        => Sfx.OrderBy(s => s.DisplayName, System.StringComparer.OrdinalIgnoreCase)
              .SelectMany(s => (s.Model.TextPatterns ?? new System.Collections.Generic.List<string>())
                  .Where(p => !string.IsNullOrWhiteSpace(p))
                  .Select(p => new SfxPatternOption(p, s.DisplayName, s)))
              .ToList();

    /// <summary>One character a line can name with a <c>{name:key}</c> (1.9.0).</summary>
    public sealed record NameTokenOption(string Token, string Shown, bool IsGames);

    /// <summary>
    /// The names in a line of the line being edited that become their characters' tokens as they are typed
    /// (1.10.0; Validation.NameMentions.Detectable): the pack's characters' names, its own and the game's,
    /// less those kept as plain words in that line. Each with the token it becomes.
    /// </summary>
    public IReadOnlyList<(int Start, int Length, string Token)> NamesToMakeTokens(string text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<(int, int, string)>();
        var names = Validation.NameMentions.Detectable(Pack);
        return Validation.NameMentions.Find(text, names, SelectedNode?.Model.PlainNames)
            .Select(h => (h.Start, h.Length, SMSModForge.Shared.NameTokens.Make(h.Key)))
            .ToList();
    }

    /// <summary>
    /// Whom the line editor's name button offers, in three groups: who speaks in
    /// the conversation open now, then the pack's own characters, then the game's
    /// (the long list, last). Each once, never the player - their name is
    /// <c>{PC}</c>.
    /// </summary>
    public (IReadOnlyList<NameTokenOption> Speaking, IReadOnlyList<NameTokenOption> Own,
            IReadOnlyList<NameTokenOption> Games) NameTokenOptions()
    {
        static NameTokenOption Of(CharacterViewModel c)
            => new(SMSModForge.Shared.NameTokens.Make(c.Key), c.Display, c.Model.IsVanillaCharacter);
        static IReadOnlyList<NameTokenOption> Sorted(IEnumerable<CharacterViewModel> those)
            => those.OrderBy(c => c.Display, StringComparer.CurrentCultureIgnoreCase).Select(Of).ToList();

        var speaking = (SelectedDialogue?.Nodes ?? Enumerable.Empty<DialogueNodeViewModel>())
            .Select(n => SpeakerFor(n.Actor))
            .Where(c => c != null && !c.IsPlayer)
            .Select(c => c!)
            .Distinct()
            .ToList();
        var taken = new HashSet<CharacterViewModel>(speaking);
        return (Sorted(speaking),
                Sorted(Characters.Where(c => !c.IsPlayer && !c.Model.IsVanillaCharacter && !taken.Contains(c))),
                Sorted(Characters.Where(c => c.Model.IsVanillaCharacter && !taken.Contains(c))));
    }

    /// <summary>The editor made to play an edited sound that is not the one
    /// open in the SFX tab, kept so a second click while it is still reading
    /// plays once.</summary>
    private SfxEditorViewModel? _elsewhereEditor;

    private bool CanPlaySfx(SfxViewModel? sfx)
        => sfx is { KeepsGames: true } ? VanillaSounds.PreviewOf(sfx.Model.Changes) != null
         : sfx != null && !string.IsNullOrWhiteSpace(sfx.AudioPath) && !string.IsNullOrEmpty(PackRoot);

    /// <summary>Which of a sound's files its Play button plays next, kept for
    /// as long as the sound is.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SfxDef, System.Runtime.CompilerServices.StrongBox<int>> _nextVariant = new();

    /// <summary>The position to play now, out of <paramref name="count"/>
    /// files, moving the sound on to the next.</summary>
    private int NextVariantOf(SfxDef sound, int count)
    {
        var next = _nextVariant.GetOrCreateValue(sound);
        int at = count <= 1 ? 0 : next.Value % count;
        next.Value = at + 1;
        return at;
    }

    private string _lastSfxVariant = "";

    /// <summary>Which file Play just played, for a sound that has more than
    /// one - "Plap_1.ogg (2 of 3)". Empty otherwise.</summary>
    public string LastSfxVariant
    {
        get => _lastSfxVariant;
        private set { if (_lastSfxVariant == value) return; _lastSfxVariant = value; OnPropertyChanged(); }
    }

    private void SayVariant(string file, int at, int count)
        => LastSfxVariant = count > 1 ? Loc.F("sfx.playedVariant", "file", file, "n", at + 1, "count", count) : "";

    /// <summary>
    /// Preview the SFX through the editor's own audio output at its authored
    /// default volume (blank volume = full). Resolves the pack-relative
    /// <see cref="SfxViewModel.AudioPath"/> against <see cref="PackRoot"/>, so
    /// the pack must be saved to disk.
    /// <para/>
    /// A sound with variants plays them in turn, one per press - Plap.ogg,
    /// Plap_1.ogg, Plap_2.ogg, round again (the author, 2026-10-21). The game
    /// picks one at random each time; in turn is how to hear every one of
    /// them without pressing until chance has played them all.
    /// </summary>
    private void PlaySfx(SfxViewModel? sfx)
    {
        if (!CanPlaySfx(sfx)) return;
        if (sfx!.KeepsGames) { PlayGameSound(sfx.Model.Changes, sfx.Model.DefaultVolume, sfx.Model.Pitch); return; }
        _startingTrack = null;
        // As loud as the game plays it, mixer and all - see GameLoudness.
        float volume = GameLoudness.Sfx(sfx.Model.DefaultVolume);
        // An edited sound is heard as edited, from its start: what the game
        // will play once the pack is saved. The strip shows the variant
        // being played, so the line moving along it is the one heard.
        if (sfx.Model.Edit != null && ReferenceEquals(sfx, SelectedSfx) && SfxEditor != null)
        {
            PlayNextRecording(SfxEditor, sfx.Model);
            return;
        }
        // One that is not open in the tab - played from the list over a
        // dialogue line - is heard as edited too, not as the recording: its
        // own editor reads it and plays it once it has.
        if (sfx.Model.Edit != null)
        {
            var editor = new SfxEditorViewModel(EditableSound.Of(sfx.Model), () => PackRoot, () => { }, _sfxPreview);
            _elsewhereEditor = editor;
            var scheduler = System.Threading.SynchronizationContext.Current != null
                ? System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext()
                : System.Threading.Tasks.TaskScheduler.Default;
            editor.Loading.ContinueWith(_ =>
            {
                if (ReferenceEquals(_elsewhereEditor, editor)) PlayNextRecording(editor, sfx.Model);
            }, scheduler);
            return;
        }
        // The recording wherever it is: kept aside while an edit that has
        // since been reset still stands in its place, until the next save.
        // One in place of the game's is one recording: no variants are picked among for it.
        var files = sfx.ChangesGame ? new List<string>() : Services.Audio.SfxEdits.Files(PackRoot!, sfx.AudioPath);
        int at = NextVariantOf(sfx.Model, files.Count);
        string rel = files.Count > 0 ? files[at] : sfx.AudioPath;
        SayVariant(Path.GetFileName(rel), at, files.Count);
        _sfxPreview.Play(Services.Audio.SfxEdits.RecordingAbs(PackRoot!, rel), volume);
    }

    private void PlayNextRecording(SfxEditorViewModel editor, SfxDef sound)
    {
        var recordings = editor.Recordings;
        if (recordings.Count > 1)
        {
            int at = NextVariantOf(sound, recordings.Count);
            editor.Current = recordings[at];
            SayVariant(recordings[at].Name, at, recordings.Count);
        }
        else LastSfxVariant = "";
        editor.PlayFromStart();
    }

    private bool CanPlayMusic(MusicViewModel? music)
        => music is { ChangesGame: true } ? GameTrackRow.HasCopy(music.Model.Changes)
         : music != null && !string.IsNullOrWhiteSpace(music.AudioPath) && !string.IsNullOrEmpty(PackRoot);

    /// <summary>
    /// Preview a music track through the editor's audio output. Same
    /// resolution rules as <see cref="PlaySfx"/> (pack-relative path, pack
    /// must be saved), as loud as the game plays it: a track with no volume
    /// of its own at the volume of the game's track it is copied from, and
    /// through the game's mixer - see <see cref="GameLoudness"/>.
    /// The preview does NOT loop a track that loops whole — hearing the track
    /// once is what the button is for. A track with an intro and a part that
    /// loops (2026-12-08) does loop that part: the join is what there is to hear.
    /// </summary>
    private void PlayMusic(MusicViewModel? music)
    {
        if (!CanPlayMusic(music)) return;
        _startingTrack = (TrackName(music!), FileOf(music!));
        try
        {
            // An edited track is heard as edited, from its start; one with a part that loops, looping it.
            if ((music!.Model.Edit != null || music.Model.LoopFrom != null || music.Model.LoopTo != null || music.Model.Speed != null)
                && ReferenceEquals(music, SelectedMusic) && MusicEditor != null)
            {
                MusicEditor.PlayFromStart();
                return;
            }
            if (music.ChangesGame) { PlayGameTrack(music.Model.Changes, music.Model.Volume, music.Speed); return; }
            string abs = Services.Audio.SfxEdits.RecordingAbs(PackRoot!, music.AudioPath);
            float volume = GameLoudness.Music(music.Model.Volume);
            _sfxPreview.Play(abs, volume);
        }
        finally { _startingTrack = null; }
    }

    // ── Integration rules ─────────────────────────────────────────────
    //
    // Pack-side "if condition then actions" rules evaluated each
    // frame by the plugin's update loop. The editor's Integration
    // tab binds to IntegrationRules + SelectedIntegrationRule;
    // per-rule conditions / actions surface as ObservableCollections
    // on the UpdateRuleViewModel so the picker UI reuses the same
    // row rendering pattern as the dialogue node editor.

    private void RebindIntegrationRules()
    {
        Reshow(IntegrationRules, Pack.IntegrationRules, r => r.Model, r => HookRuleDebugTracking(new UpdateRuleViewModel(r)),
               made: r => r.WatchDisplayName(() => IntegrationRules.Select(x => x.Key)));
        RefreshDebuggedRules();
        BuildIntegrationTree();
        if (SelectedIntegrationRule == null ? SelectedActionSet == null : !IntegrationRules.Contains(SelectedIntegrationRule))
            SelectedIntegrationRule = IntegrationRules.FirstOrDefault();
    }

    private void AddIntegrationRule()
    {
        var def = new UpdateRuleDef
        {
            Key = $"rule{Pack.IntegrationRules.Count + 1}",
            DisplayName = NewName("integration.newName"),
        };
        Pack.IntegrationRules.Add(def);
        var vm = new UpdateRuleViewModel(def);
        IntegrationRules.Add(vm);
        // A unit the author just added follows its display name until they
        // type a key of their own — see DerivedKey.
        vm.DeriveKeyFromDisplayName(() => IntegrationRules.Select(x => x.Key));
        PlaceNewIntegrationRuleInTree(vm);
    }

    private void RemoveIntegrationRule()
    {
        // A folder goes and its contents move up to where it was: deleting a folder must never delete the rules inside it.
        if (IntegrationTree.RemoveSelectedFolderLiftChildren()) return;
        var r = (IntegrationTree.Selected as UnitLeafNode)?.Item as UpdateRuleViewModel ?? SelectedIntegrationRule;
        if (r == null) return;
        IntegrationTree.RemoveLeafFor(r);
        Pack.IntegrationRules.Remove(r.Model);
        IntegrationRules.Remove(r);
        SelectedIntegrationRule = IntegrationRules.FirstOrDefault();
    }

    // ── Sets of actions (2.0.0) ───────────────────────────────────────────

    private bool _setsInFront;

    public UnitTreeController ActionSetTree { get; }

    private void RebindActionSets()
    {
        Reshow(ActionSets, Pack.ActionSets, s => s.Model, s => new ActionSetViewModel(s),
               made: s => s.WatchDisplayName(() => ActionSets.Select(x => x.Key)));
        ActionSetTree.Build(ActionSets.ToList());
        if (SelectedActionSet != null && !ActionSets.Contains(SelectedActionSet))
        {
            SelectedActionSet = null;
            SelectedIntegrationRule ??= IntegrationRules.FirstOrDefault();
        }
        OnPropertyChanged(nameof(ActionSetKeyOptions));
    }

    private void AddActionSet()
    {
        var def = new ActionSetDef
        {
            Key = UniqueKey("set1", Pack.ActionSets.Select(s => s.Key)),
            DisplayName = NewName("actionSets.newName"),
        };
        Pack.ActionSets.Add(def);
        var vm = new ActionSetViewModel(def);
        ActionSets.Add(vm);
        vm.DeriveKeyFromDisplayName(() => ActionSets.Select(x => x.Key));
        PlaceNewActionSet(vm);
    }

    private void PlaceNewActionSet(ActionSetViewModel vm)
    {
        ActionSetTree.PlaceNew(vm);
        OnPropertyChanged(nameof(ActionSetKeyOptions));
    }

    private void RemoveActionSet()
    {
        if (ActionSetTree.RemoveSelectedFolderLiftChildren()) return;
        var set = (ActionSetTree.Selected as UnitLeafNode)?.Item as ActionSetViewModel ?? SelectedActionSet;
        if (set == null) return;
        ActionSetTree.RemoveLeafFor(set);
        Pack.ActionSets.Remove(set.Model);
        ActionSets.Remove(set);
        SelectedActionSet = ActionSets.FirstOrDefault();
        if (SelectedActionSet == null) SelectedIntegrationRule = IntegrationRules.FirstOrDefault();
        OnPropertyChanged(nameof(ActionSetKeyOptions));
    }

    // ── Integration folder tree ───────────────────────────────────────────

    public UnitTreeController IntegrationTree { get; }

    public void BuildIntegrationTree() => IntegrationTree.Build(IntegrationRules.ToList());

    private void AddIntegrationFolder() => IntegrationTree.AddFolder();

    private void PlaceNewIntegrationRuleInTree(UpdateRuleViewModel vm) => IntegrationTree.PlaceNew(vm);

    /// <param name="saved">The pack as just written, when the caller has it (a save), so the checks that read the
    /// pack as saved do not write it out again.</param>
    private void Validate(string? saved = null)
    {
        Issues.Clear();
        if (PackRoot is null) return;
        // The pack as it is saved, not as a language being edited shows it:
        // the issues are the pack's, and a line typed only in a translation is
        // one of them precisely because the pack's own words for it are empty.
        List<ValidationIssue> found;
        using (OwnWords()) found = PackValidator.Validate(Pack, PackRoot, ShowIgnoredIssues, saved);
        foreach (var issue in found)
            Issues.Add(issue with { Place = IssuePlace.Describe(issue.Where, Pack) });
        OnPropertyChanged(nameof(IssuesSummary));
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(IssueLevel));
        OnPropertyChanged(nameof(IgnoredIssueCount));
        OnPropertyChanged(nameof(HasIgnoredIssues));
    }



    private bool _showIgnoredIssues;

    /// <summary>
    /// Show silenced issues in the list as well, so one can be un-silenced.
    /// Not persisted: it is a way to go and look at something, not a setting.
    /// </summary>
    public bool ShowIgnoredIssues
    {
        get => _showIgnoredIssues;
        set { if (_showIgnoredIssues == value) return; _showIgnoredIssues = value;
              OnPropertyChanged(); Validate(); }
    }

    public int IgnoredIssueCount => Pack.IgnoredIssues.Count;
    public bool HasIgnoredIssues => Pack.IgnoredIssues.Count > 0;

    /// <summary>Whether an issue currently in the list is one of the silenced
    /// ones — only possible while <see cref="ShowIgnoredIssues"/> is on.</summary>
    public bool IsIssueIgnored(ValidationIssue issue)
        => issue != null && PackValidator.IsIgnored(Pack, issue);

    /// <summary>Silence this one occurrence, or every issue sharing its code.</summary>
    public void IgnoreIssue(ValidationIssue issue, bool wholeCode)
    {
        if (issue == null) return;
        string entry = wholeCode ? issue.Code : issue.Key;
        if (string.IsNullOrEmpty(entry) || Pack.IgnoredIssues.Contains(entry)) return;
        Undo.Checkpoint();
        Pack.IgnoredIssues.Add(entry);
        Validate();
    }

    /// <summary>Undo either kind of silencing for this issue.</summary>
    public void UnignoreIssue(ValidationIssue issue)
    {
        if (issue == null) return;
        int removed = Pack.IgnoredIssues.RemoveAll(
            e => e == issue.Key || (issue.Code.Length > 0 && e == issue.Code));
        if (removed == 0) return;
        Undo.Checkpoint();
        Validate();
    }

    /// <summary>
    /// Make the change an issue offers (1.9.0): one of the game's characters named
    /// in a line written as their name token instead. Only in the pack's own words,
    /// and only when the line still says what Validate read in it - anything else
    /// is a line edited since, which is the author's and is left alone. One Undo
    /// step. Validate runs again either way, so the list says what is true now.
    /// </summary>
    public bool FixIssue(ValidationIssue issue)
    {
        var fix = issue?.Fix;
        if (fix == null || IsEditingTranslation) return false;

        var node = Dialogues.FirstOrDefault(d => string.Equals(d.Model.Key, fix.Dialogue, StringComparison.Ordinal))?
                            .Nodes.FirstOrDefault(n => n.Id == fix.Node);
        string text = node?.Text ?? "";
        bool same = node != null && fix.Start >= 0 && fix.Start + fix.Was.Length <= text.Length
                    && string.CompareOrdinal(text, fix.Start, fix.Was, 0, fix.Was.Length) == 0;
        if (same)
        {
            Undo.Checkpoint();
            node!.Text = text[..fix.Start] + fix.Becomes + text[(fix.Start + fix.Was.Length)..];
        }
        Validate();
        return same;
    }

    /// <summary>
    /// What the move to a translation sends its texts to (2.1.0): Google, unless
    /// a test hands in its own. Null for Google.
    /// </summary>
    internal Services.Translation.TranslationRun.Send? MoveTranslator { get; set; }

    /// <summary>How the move waits between batches, so tests do not spend real seconds.</summary>
    internal Services.Translation.TranslationRun.Wait MoveWait { get; set; }
        = (howLong, cancel) => System.Threading.Tasks.Task.Delay(howLong, cancel);

    /// <summary>
    /// Move every text the check found typed in another language into that
    /// language's translation (2.1.0). Each becomes the translation's words, as a
    /// translation of the pack's own words - which Google writes, from it, so
    /// nothing is left empty; each so written is listed as a warning until the
    /// author has read it. A text Google could not do keeps no default words, as
    /// a line typed only in a translation does.
    /// <para/>
    /// Only texts that still say what the check read: one edited since is the
    /// author's and stays. Only from the pack's own words, and only in a pack
    /// that has a folder to keep the translation in. One Undo step; the
    /// translation is held, and written with the next save like any other.
    /// </summary>
    /// <returns>How many texts moved.</returns>
    public async System.Threading.Tasks.Task<int> MoveToTranslation(ValidationIssue issue)
    {
        var move = issue?.Move;
        if (move == null || IsEditingTranslation || PackRoot == null) return 0;
        string from = move.Language, own = Pack.OwnLanguage;
        if (string.Equals(from, own, StringComparison.OrdinalIgnoreCase)) return 0;

        // What Google makes of each, keyed by text. Unreachable is not an error:
        // those texts keep no default words, and the pack's check says so.
        var machine = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = move.Texts.Select(t => new Services.Translation.TranslationRun.Line(t.Key, t.Words)).ToList();
        Services.Translation.GoogleTranslator? google = null;
        try
        {
            var send = MoveTranslator;
            if (send == null) { google = new Services.Translation.GoogleTranslator(); send = google.Send; }
            var run = new Services.Translation.TranslationRun(send, MoveWait);
            foreach (var one in await run.Go(lines, from, own))
                if (one.Usable && !Shared.PackTexts.IsEmpty(one.Text)) machine[one.Key] = one.Text;
        }
        catch (Exception) { /* nothing translated: every text keeps no default words */ }
        finally { google?.Dispose(); }

        // Gone to Pack translations, or into another language, while Google was asked.
        if (IsEditingTranslation || PackRoot == null) return 0;

        int moved = 0;
        CommitPendingRenames();
        Undo.Checkpoint();
        RebindKeepingSelection(() =>
        {
            var slots = Services.Translation.LanguageSession.Slots(Pack, out _)
                .GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var file = TranslationFileOf(from) ?? new Shared.TextFile();
            foreach (var text in move.Texts)
            {
                if (!slots.TryGetValue(text.Key, out var slot)) continue;
                if (Shared.PackTexts.Normal(slot.Get()) != Shared.PackTexts.Normal(text.Words)) continue;
                machine.TryGetValue(text.Key, out var words);
                words ??= "";
                slot.Set(words);
                Services.Translation.LanguageSession.Put(file, text.Key, text.Words, words);
                if (words.Length > 0) Pack.MachineWords[text.Key] = new MachineWords { From = from, Text = words };
                else Pack.MachineWords.Remove(text.Key);
                moved++;
            }
            if (moved == 0) return;
            // With the texts that now have no default words, which would
            // otherwise be set aside as unused.
            var source = PackTranslations.Source(Pack, file);
            _heldTranslations[from] = PackTranslations.Text(Pack, from, source, file);
        }, asUndoStep: true);

        RefreshEditingLanguageOptions();
        OnPropertyChanged(nameof(HasUnsavedChanges));
        Validate();
        return moved;
    }

    /// <summary>
    /// Say the pack is written in the language the check found most of it in
    /// (2.1.0): what a pack typed in Vietnamese and left saying English needs.
    /// Nothing in it changes but that. One Undo step.
    /// </summary>
    public bool UseWrittenIn(ValidationIssue issue)
    {
        string? code = issue?.WrittenIn;
        if (string.IsNullOrWhiteSpace(code) || IsEditingTranslation
            || string.Equals(code, Pack.OwnLanguage, StringComparison.OrdinalIgnoreCase)) return false;
        Undo.Checkpoint();
        PackLanguage = code;
        Validate();
        return true;
    }

    /// <summary>Hear about everything again.</summary>
    public void ClearIgnoredIssues()
    {
        if (Pack.IgnoredIssues.Count == 0) return;
        Undo.Checkpoint();
        Pack.IgnoredIssues.Clear();
        Validate();
    }

    // ── Static helper for param-row boolean detection ───────────────────

    /// <summary>Check whether a variable name (from the current pack) is boolean.
    /// Used by ParamRowViewModel to decide whether to show True/False radios.
    /// Returns false if no pack is loaded or the variable isn't found.</summary>
    public static bool IsVariableBoolean(string varName)
    {
        if (string.IsNullOrWhiteSpace(varName)) return false;
        return PackRepository.IsVariableBoolean(varName);
    }

    /// <summary>Sets the active pack for cross-VM lookups (boolean variable detection, etc.).</summary>
    internal void SetActivePack(ModPack pack)
    {
        PackRepository.ActivePack = pack;
        PackRepository.ActivePackRoot = PackRoot;
    }
}
