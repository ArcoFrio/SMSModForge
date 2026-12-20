using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using SMSModForge.Model;
using SMSModForge.Localization;

namespace SMSModForge.ViewModel;

/// <summary>
/// INPC wrapper for a single <see cref="DialogueNodeDef"/>. The dialogue
/// node-list view binds to a flat collection of these and uses
/// <see cref="Display"/> for the line shown per row; the node editor in
/// the right pane binds to the selected one and exposes every authored
/// field.
/// <para/>
/// <see cref="Depth"/> + <see cref="IndentMargin"/> let the WPF node-list
/// render the flat collection as an indented tree without us having to
/// switch to a TreeView (which is awkward to drive with the existing
/// add-root / add-child / remove toolbar). The parent dialogue VM
/// recomputes both values whenever the tree structure changes via
/// <see cref="DialogueViewModel.RecomputeDepths"/>.
/// </summary>
public sealed class DialogueNodeViewModel : ObservableObject
{
    public DialogueNodeDef Model { get; }
    public ObservableCollection<NodeActionViewModel> ActionsOnStart { get; }
    public ObservableCollection<NodeActionViewModel> ActionsOnFinish { get; }
    public ObservableCollection<NodeConditionViewModel> Conditions { get; }

    /// <summary>
    /// Names raised only right after the field they are drawn from, in that
    /// field's own setter, with the model already changed: the field's own
    /// notification has asked every question there is to ask again, so these
    /// ask none (1.9.0: one keystroke in a line was re-asking whether the
    /// conversation changed a dozen times). A name that is ever raised on its
    /// own - Display, the speaker's, ShownPreview (a sound changed) - is not one.
    /// </summary>
    internal static bool AlwaysFollowsItsField(string? name) => name switch
    {
        nameof(TextPreview) or nameof(TextIsThePacks)          // Text
            or nameof(IndentMargin)                           // Depth
            or nameof(KindGlyph)                              // Kind, IsChoiceChild
            or nameof(HasTag) or nameof(ShowsTag)             // Tag
            or nameof(IsTimeout)                              // Duration
            or nameof(IsJump)                                 // JumpMode
            or nameof(OutfitFromVariable) or nameof(UsesOutfitVariable) => true,   // Outfit
        _ => false,
    };

    public DialogueNodeViewModel(DialogueNodeDef model)
    {
        Model = model;

        // Whether this line differs from the game's is a question about every
        // other property, so it is re-asked whenever any of them changes.
        // Otherwise the marker would be right only until the author typed, and
        // a stale "unchanged" on a line they just edited is worse than none.
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsChangedFromVanilla)
                || e.PropertyName == nameof(ChangedFieldsText)
                || e.PropertyName == nameof(ResettableFields)
                || e.PropertyName == nameof(IsAddedLine)
                || e.PropertyName == nameof(ResetTooltip)
                || AlwaysFollowsItsField(e.PropertyName)) return;
            OnPropertyChanged(nameof(IsChangedFromVanilla));
            OnPropertyChanged(nameof(ChangedFieldsText));
            OnPropertyChanged(nameof(ResettableFields));
            OnPropertyChanged(nameof(IsAddedLine));
            OnPropertyChanged(nameof(ResetTooltip));
            _resetToVanilla?.Raise();
        };
        // Hydrate the per-row VMs with callbacks pointing back at this VM's
        // collection-mutating methods — that's what lets the minus button in
        // each row remove itself without going through the parent dialogue
        // or the MainViewModel.
        ActionsOnStart  = new ObservableCollection<NodeActionViewModel>(
            model.ActionsOnStart .Select(a => new NodeActionViewModel(a,    removeCallback: RemoveActionOnStart)));
        ActionsOnFinish = new ObservableCollection<NodeActionViewModel>(
            model.ActionsOnFinish.Select(a => new NodeActionViewModel(a,    removeCallback: RemoveActionOnFinish)));
        // OneShot: GC2 evaluates a node's conditions when it reaches the node
        // (via PackCondition), not every frame — so a single Random roll is
        // well-defined here and the picker offers it.
        Conditions      = new ObservableCollection<NodeConditionViewModel>(
            model.Conditions    .Select(c => new NodeConditionViewModel(c, removeCallback: RemoveCondition,
                                                                        context: ConditionContext.OneShot)));

        // Per-list copy/paste/overwrite (cross-dialogue, type-safe via the
        // clipboard's separate action/condition slots).
        CopyActionsOnStartCommand      = new RelayCommand(() => Services.EditorClipboard.SetActions(Model.ActionsOnStart),
                                                          () => Model.ActionsOnStart.Count > 0);
        PasteActionsOnStartCommand     = new RelayCommand(() => PasteActions(ActionsOnStart, Model.ActionsOnStart, RemoveActionOnStart, overwrite: false),
                                                          () => Services.EditorClipboard.HasActions);
        OverwriteActionsOnStartCommand = new RelayCommand(() => PasteActions(ActionsOnStart, Model.ActionsOnStart, RemoveActionOnStart, overwrite: true),
                                                          () => Services.EditorClipboard.HasActions);
        CopyActionsOnFinishCommand      = new RelayCommand(() => Services.EditorClipboard.SetActions(Model.ActionsOnFinish),
                                                           () => Model.ActionsOnFinish.Count > 0);
        PasteActionsOnFinishCommand     = new RelayCommand(() => PasteActions(ActionsOnFinish, Model.ActionsOnFinish, RemoveActionOnFinish, overwrite: false),
                                                           () => Services.EditorClipboard.HasActions);
        OverwriteActionsOnFinishCommand = new RelayCommand(() => PasteActions(ActionsOnFinish, Model.ActionsOnFinish, RemoveActionOnFinish, overwrite: true),
                                                           () => Services.EditorClipboard.HasActions);
        CopyConditionsCommand      = new RelayCommand(() => Services.EditorClipboard.SetConditions(Model.Conditions),
                                                      () => Model.Conditions.Count > 0);
        PasteConditionsCommand     = new RelayCommand(() => PasteConditions(overwrite: false),
                                                      () => Services.EditorClipboard.HasConditions);
        OverwriteConditionsCommand = new RelayCommand(() => PasteConditions(overwrite: true),
                                                      () => Services.EditorClipboard.HasConditions);
    }

    // ── Per-list copy/paste commands ─────────────────────────────────────
    public RelayCommand CopyActionsOnStartCommand { get; }
    public RelayCommand PasteActionsOnStartCommand { get; }
    public RelayCommand OverwriteActionsOnStartCommand { get; }
    public RelayCommand CopyActionsOnFinishCommand { get; }
    public RelayCommand PasteActionsOnFinishCommand { get; }
    public RelayCommand OverwriteActionsOnFinishCommand { get; }
    public RelayCommand CopyConditionsCommand { get; }
    public RelayCommand PasteConditionsCommand { get; }
    public RelayCommand OverwriteConditionsCommand { get; }

    private void PasteActions(ObservableCollection<NodeActionViewModel> vmList, System.Collections.Generic.List<NodeActionDef> modelList,
                              System.Action<NodeActionViewModel> removeCb, bool overwrite)
    {
        var src = Services.EditorClipboard.Actions;
        if (src == null || src.Count == 0) return;
        if (overwrite) { modelList.Clear(); vmList.Clear(); }
        foreach (var def in Services.EditorClipboard.Clone(src))
        {
            modelList.Add(def);
            vmList.Add(new NodeActionViewModel(def, removeCb));
        }
    }

    private void PasteConditions(bool overwrite)
    {
        var src = Services.EditorClipboard.Conditions;
        if (src == null || src.Count == 0) return;
        if (overwrite) { Model.Conditions.Clear(); Conditions.Clear(); }
        foreach (var def in Services.EditorClipboard.Clone(src))
        {
            Model.Conditions.Add(def);
            Conditions.Add(new NodeConditionViewModel(def, removeCallback: RemoveCondition,
                                                      context: ConditionContext.OneShot));
        }
    }

    public int Id => Model.Id;

    public DialogueNodeKind Kind
    {
        get => Model.Kind;
        set { Model.Kind = value; OnPropertyChanged(); OnPropertyChanged(nameof(Display)); OnPropertyChanged(nameof(KindGlyph)); }
    }

    public string Actor
    {
        get => Model.Actor;
        set
        {
            Model.Actor = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SpeakerPrefix));
            OnPropertyChanged(nameof(SpeakerName));
            OnPropertyChanged(nameof(SpeakerColorHex));
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ActorTintBrush));
        }
    }

    // ── Speaker tint ──────────────────────────────────────────────────────

    /// <summary>
    /// Resolves an actor key to the colour authored on the Actors tab, or null
    /// when the actor has none / isn't found. Set once by the MainViewModel —
    /// the node VM has only the actor KEY, and reaching the actor list from
    /// here would couple every node to the whole pack.
    /// <para/>
    /// One per thread (1.9.1): set by the view model and read by the rows and
    /// controls on its thread. A view model made on another thread - a test's,
    /// beside a window drawing on the harness's - took over the window's, which
    /// then walked that model's characters while it was filling them and
    /// stopped the test process.
    /// </summary>
    [System.ThreadStatic] public static System.Func<string, System.Windows.Media.Color?>? ActorColorProvider;

    /// <summary>
    /// Resolves a speaker key to the character's display name. Same reasoning as
    /// <see cref="ActorColorProvider"/>: the node holds only the key, and the
    /// key is what the pack ships, but it is not what an author wants to read
    /// down a list of lines. One per thread, as <see cref="ActorColorProvider"/>.
    /// </summary>
    [System.ThreadStatic] public static System.Func<string, string>? ActorDisplayNameProvider;

    /// <summary>Re-read the tint. Called by the MainViewModel when an actor's
    /// colour changes — pushed rather than a static event the nodes subscribe
    /// to, because node VMs churn and would leak into it.</summary>
    // ── Against the game's own line ──────────────────────────────────

    /// <summary>
    /// The conversation this line belongs to, when it belongs to one.
    /// <para/>
    /// Set by the owner rather than looked up: a row cannot know where the
    /// list lives, and the questions below are all "how does this differ from
    /// the game's version", which only the conversation can answer.
    /// </summary>
    public DialogueViewModel? Owner { get; internal set; }

    /// <summary>Whether this line belongs to a change to one of the game's own
    /// conversations.</summary>
    public bool IsVanillaLine => Owner?.IsVanillaBased ?? false;

    /// <summary>Whether this line says anything the game does not — what a tree
    /// of 118 lines marks so the three that were touched can be found.</summary>
    public bool IsChangedFromVanilla => Owner?.HasChanges(Model) ?? false;

    /// <summary>Which fields differ, for the row's tooltip.</summary>
    public string ChangedFieldsText
    {
        get
        {
            var fields = Owner?.ChangedFields(Model);
            return fields == null || fields.Count == 0
                ? ""
                : Loc.F("quests.changedFromGame", "parts", Loc.JoinList(fields));
        }
    }

    /// <summary>
    /// Put this line back the way the game has it — or, for a line the pack
    /// added, take it out, since the game has no version of it to go back to.
    /// </summary>
    public RelayCommand ResetToVanillaCommand => _resetToVanilla ??= new RelayCommand(
        () => Owner?.ResetNode(Model),
        () => IsChangedFromVanilla);

    private RelayCommand? _resetToVanilla;

    /// <summary>Whether this line is one the pack added rather than one of the
    /// game's — which is what makes its reset a deletion.</summary>
    public bool IsAddedLine
        => IsVanillaLine && (Owner?.ChangedFields(Model).Contains(Loc.T("dialogues.newLine")) ?? false);

    /// <summary>What the whole-line reset does, said plainly on the button.</summary>
    public string ResetTooltip => IsAddedLine
        ? Loc.T("dialogues.resetLine.added.tip")
        : Loc.T("dialogues.resetLine.tip");

    /// <summary>
    /// One changed field, and a way to put just that one back.
    /// <para/>
    /// Only the fields that actually differ: thirteen buttons, twelve of them
    /// greyed, is a worse answer to "what did I change here" than a short list
    /// of what did.
    /// </summary>
    public sealed record ChangedField(string Field, string Label, RelayCommand Reset) : IUnchanging;

    /// <summary>The fields of this line the pack changes, each with its own way
    /// back. Empty for an unchanged line and for a line the pack added.</summary>
    public System.Collections.Generic.IReadOnlyList<ChangedField> ResettableFields
    {
        get
        {
            var owner = Owner;
            if (owner == null || IsAddedLine) return System.Array.Empty<ChangedField>();

            var made = new System.Collections.Generic.List<ChangedField>();
            foreach (string changed in owner.ChangedFields(Model))
            {
                string one = changed;
                made.Add(new ChangedField(
                    one,
                    DialogueViewModel.FieldLabel(one),
                    new RelayCommand(() => owner.ResetField(Model, one))));
            }
            return made;
        }
    }

    /// <summary>
    /// Tell the row everything about it may have changed.
    /// <para/>
    /// Used after a reset, which replaces several of the model's fields at once
    /// from outside the row. Raising a null property name is WPF's own way of
    /// saying "all of them", and is cheaper to get right than a list that would
    /// go stale the next time a field is added.
    /// </summary>
    public void RefreshAll()
    {
        ReloadLists();
        OnPropertyChanged(string.Empty);
        RefreshActorTint();
    }

    /// <summary>
    /// Rebuild the condition and action rows from the model's lists.
    /// <para/>
    /// A reset REPLACES those lists on the model rather than editing them, and
    /// so does a change made from the Quests tab. The rows kept pointing at the
    /// old lists: the panel showed conditions the line no longer had, and
    /// editing one changed nothing that was saved.
    /// </summary>
    internal void ReloadLists()
    {
        Reload(Conditions, Model.Conditions.Select(c => new NodeConditionViewModel(
            c, removeCallback: RemoveCondition, context: ConditionContext.OneShot)));
        Reload(ActionsOnStart, Model.ActionsOnStart.Select(a => new NodeActionViewModel(a, removeCallback: RemoveActionOnStart)));
        Reload(ActionsOnFinish, Model.ActionsOnFinish.Select(a => new NodeActionViewModel(a, removeCallback: RemoveActionOnFinish)));
    }

    private static void Reload<T>(ObservableCollection<T> rows, IEnumerable<T> fresh)
    {
        rows.Clear();
        foreach (var row in fresh) rows.Add(row);
    }

    public void RefreshActorTint()
    {
        OnPropertyChanged(nameof(ActorTintBrush));
        // The row label carries the speaker's NAME, so renaming a character has
        // to redraw it as well as the tint.
        OnPropertyChanged(nameof(SpeakerPrefix));
            OnPropertyChanged(nameof(SpeakerName));
            OnPropertyChanged(nameof(SpeakerColorHex));
        OnPropertyChanged(nameof(Display));
    }

    /// <summary>
    /// Faint wash of the speaking actor's colour, so a change of speaker reads
    /// at a glance down the node list. Transparent when the node has no actor
    /// or the actor has no colour, which leaves the row's normal background.
    /// <para/>
    /// The alpha is deliberately low: these sit behind selection highlighting
    /// and the tag chip, and a saturated fill would fight both.
    /// </summary>
    public System.Windows.Media.Brush ActorTintBrush
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Actor) || ActorColorProvider == null)
                return System.Windows.Media.Brushes.Transparent;
            var c = ActorColorProvider(Actor);
            if (c == null) return System.Windows.Media.Brushes.Transparent;
            var tint = System.Windows.Media.Color.FromArgb(
                ActorTintAlpha, c.Value.R, c.Value.G, c.Value.B);
            var brush = new System.Windows.Media.SolidColorBrush(tint);
            brush.Freeze();   // shared per row, never mutated
            return brush;
        }
    }

    /// <summary>Alpha applied to an actor's colour for the node-row wash.</summary>
    private const byte ActorTintAlpha = 56;

    public string Expression
    {
        get => Model.Expression;
        set { Model.Expression = value; OnPropertyChanged(); }
    }

    /// <summary>
    /// Optional outfit switch — a bust GO name from the speaking actor's
    /// <see cref="ActorViewModel.Outfits"/>. Empty = keep the actor's
    /// current bust.
    /// </summary>
    public string Outfit
    {
        get => Model.Outfit;
        set
        {
            Model.Outfit = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OutfitFromVariable));
            OnPropertyChanged(nameof(UsesOutfitVariable));
        }
    }

    /// <summary>The outfit is a pack variable's value ("$name"), not a bust.</summary>
    public bool OutfitFromVariable => Model.Outfit is { } o && o.StartsWith('$');

    private bool _outfitVariableAsked;
    private string? _outfitBeforeVariable;

    /// <summary>
    /// The box ticked beside "From a variable" (the author, 1.8.0: like Tag,
    /// the list appears once it is ticked, and the outfit buttons stand aside
    /// while it is). Ticking it changes nothing in the line until a variable
    /// is picked; unticking puts back the button the line had before, or Keep.
    /// </summary>
    public bool UsesOutfitVariable
    {
        get => _outfitVariableAsked || OutfitFromVariable;
        set
        {
            if (value == UsesOutfitVariable) return;
            _outfitVariableAsked = value;
            if (value) _outfitBeforeVariable = Model.Outfit;
            else
            {
                if (OutfitFromVariable) Outfit = _outfitBeforeVariable is { } before && !before.StartsWith('$') ? before : "";
                _outfitBeforeVariable = null;
            }
            OnPropertyChanged();
        }
    }

    /// <summary>Names kept as plain words in this line (<see cref="DialogueNodeDef.PlainNames"/>).</summary>
    public IReadOnlyList<string> PlainNames => Model.PlainNames;

    /// <summary>The author clicked the x on a name in this line: it stays plain words here (1.10.0).</summary>
    public void KeepNamePlain(string name)
    {
        if (string.IsNullOrEmpty(name) || Model.PlainNames.Contains(name)) return;
        Model.PlainNames.Add(name);
        OnPropertyChanged(nameof(PlainNames));
    }

    public string Text
    {
        get => Model.Text;
        set
        {
            Model.Text = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TextPreview));
            OnPropertyChanged(nameof(ShownPreview));
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(TextIsThePacks));
        }
    }

    // ── How the line is translated (1.6.3) ───────────────────────────────
    //
    // Two ticks under the text, and one at a time: they ask for different
    // things wherever the alphabet is not the same, so ticking one lets go of
    // the other.

    /// <summary>Whether the translating ticks are offered: only for words that
    /// are the pack's (see <see cref="DialogueViewModel.TextIsThePacks"/>).</summary>
    public bool TextIsThePacks => Owner?.TextIsThePacks(Model) ?? true;

    /// <summary>The line reads exactly as written in every language.</summary>
    public bool TextSameEverywhere
    {
        get => Model.TextSameEverywhere;
        set
        {
            if (value == Model.TextSameEverywhere) return;
            Model.TextSameEverywhere = value;
            if (value) Model.TextLettersOnly = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TextLettersOnly));
        }
    }

    /// <summary>The line's words are kept, and only its letters change.</summary>
    public bool TextLettersOnly
    {
        get => Model.TextLettersOnly;
        set
        {
            if (value == Model.TextLettersOnly) return;
            Model.TextLettersOnly = value;
            if (value) Model.TextSameEverywhere = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TextSameEverywhere));
        }
    }

    public string Tag
    {
        get => Model.Tag ?? "";
        set
        {
            Model.Tag = string.IsNullOrEmpty(value) ? null : value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasTag));
            OnPropertyChanged(nameof(ShowsTag));
        }
    }

    private bool _tagAsked;

    /// <summary>
    /// The box ticked beside Tag (the author, 1.8.0: "Hide it behind a
    /// checkbox, that when checked makes the field appear right beside it").
    /// Ticked whenever the line has a tag. Unticking takes the tag away -
    /// a hidden tag would still be what a jump lands on, with nothing on
    /// screen to say so.
    /// </summary>
    public bool ShowsTag
    {
        get => _tagAsked || HasTag;
        set
        {
            _tagAsked = value;
            if (!value && HasTag) Tag = "";
            OnPropertyChanged();
        }
    }

    /// <summary>How this line advances (Until Interaction / Timeout).</summary>
    public NodeDurationMode Duration
    {
        get => Model.Duration;
        set { Model.Duration = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsTimeout)); }
    }

    /// <summary>Drives the timeout-seconds box's enabled state.</summary>
    public bool IsTimeout => Model.Duration == NodeDurationMode.Timeout;

    /// <summary>Seconds the line lingers after typing, in Timeout mode.</summary>
    public float Timeout
    {
        get => Model.Timeout;
        set { Model.Timeout = value; OnPropertyChanged(); }
    }

    public JumpMode JumpMode
    {
        get => Model.Jump?.Mode ?? JumpMode.Continue;
        set
        {
            if (value == JumpMode.Continue)
            {
                Model.Jump = null;
            }
            else
            {
                Model.Jump ??= new JumpDef();
                Model.Jump.Mode = value;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsJump));
            OnPropertyChanged(nameof(JumpTargetTag));
        }
    }

    /// <summary>Whether the destination field applies. Continue and Exit have
    /// nowhere to go, so a tag typed against either is stored and then ignored
    /// — which reads as a jump that does not work.</summary>
    public bool IsJump => JumpMode == JumpMode.Jump;

    public string JumpTargetTag
    {
        get => Model.Jump?.TargetTag ?? "";
        set
        {
            Model.Jump ??= new JumpDef { Mode = JumpMode.Jump };
            Model.Jump.TargetTag = string.IsNullOrEmpty(value) ? null : value;
            OnPropertyChanged();
        }
    }

    /// <summary>Comma-separated child ids, suitable for showing in the list.</summary>
    public string ChildrenSummary => Model.Children.Count == 0 ? Loc.T("common.none") : string.Join(", ", Model.Children);

    /// <summary>The tree moved: what this node's row says about its children
    /// (on its tooltip, since 1.8.0) is redrawn.</summary>
    internal void TreeChanged() => OnPropertyChanged(nameof(ChildrenSummary));

    // ── Tree depth (set by the parent DialogueViewModel) ─────────────

    private int _depth;
    /// <summary>
    /// Distance from the nearest root in the dialogue tree, 0 for roots.
    /// Driven by <see cref="DialogueViewModel.RecomputeDepths"/>; never
    /// set directly from the UI.
    /// </summary>
    public int Depth
    {
        get => _depth;
        internal set
        {
            if (_depth == value) return;
            _depth = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IndentMargin));
            OnPropertyChanged(nameof(Display));
        }
    }

    /// <summary>
    /// Left-margin thickness derived from <see cref="Depth"/>. Bound to
    /// the node list's row-template margin so the flat ListBox renders
    /// as an indented tree.
    /// </summary>
    public Thickness IndentMargin => new Thickness(Depth * 16, 0, 0, 0);

    /// <summary>
    /// The line itself, collapsed to one row's worth. Split out from
    /// <see cref="Display"/> so the node list can put it in its own element and
    /// run the spell checker over it — the speaker prefix must stay out of that,
    /// or every character name in the pack sits under a red squiggle.
    /// <para/>
    /// Deliberately NOT length-clamped: the row trims at the actual column width
    /// and the full text is on the row's ToolTip. A fixed character cut would put
    /// the cut far short of the real edge no matter how wide the pane.
    /// </summary>
    public string TextPreview
    {
        get
        {
            string raw = string.IsNullOrEmpty(Text) ? "" : Text;
            string preview = System.Text.RegularExpressions.Regex.Replace(raw, @"\s+", " ").Trim();
            return preview.Length == 0 ? Loc.T("quests.noText") : preview;
        }
    }

    /// <summary>The pack's sound patterns, with the sound each plays - for
    /// <see cref="ShownPreview"/>. Set by the window's view model.</summary>
    public static System.Func<System.Collections.Generic.IList<System.Collections.Generic.KeyValuePair<string, string>>>? SoundPatterns;

    /// <summary>
    /// <see cref="TextPreview"/> as the player reads it: without the sound
    /// patterns the line hides (1.8.0). What the Game look draws.
    /// </summary>
    public string ShownPreview
    {
        get
        {
            string preview = TextPreview;
            if (Model.Cues == null || Model.Cues.Count == 0 || SoundPatterns == null || string.IsNullOrEmpty(Text)) return preview;
            var settings = Model.Cues.Select(c => c.ToSetting()).ToList();
            var patterns = SoundPatterns();
            return Shared.SoundCues.Hide(preview, Shared.SoundCues.Find(Text, patterns), settings, patterns);
        }
    }

    /// <summary>A sound's setting in the line changed.</summary>
    public void CuesChanged() => OnPropertyChanged(nameof(ShownPreview));

    /// <summary>
    /// <c>"[Name]"</c> for the speaking character, or empty. Shows the
    /// character's NAME, not the key the node stores: keys are stable
    /// identifiers ("solidsnake", "mobster"), the name is what the author
    /// recognises scanning a list of lines.
    /// <para/>
    /// No trailing space, deliberately. The row renders this next to a TextBox,
    /// and a TextBox insets its text a couple of pixels from its own left edge —
    /// a trailing space on top of that inset reads as a double gap.
    /// </summary>
    public string SpeakerPrefix
    {
        get
        {
            string speakerName = string.IsNullOrEmpty(Actor)
                ? ""
                : (ActorDisplayNameProvider?.Invoke(Actor) ?? Actor);
            // Capitalised, as every name in the node editor is (the author,
            // 1.8.0). The Game look's SpeakerName is left as the game shows it.
            return string.IsNullOrEmpty(speakerName) ? "" : "[" + View.Converters.CapitalizedConverter.Of(speakerName) + "]";
        }
    }

    /// <summary>
    /// The speaker's name with no brackets, for the row that draws the line the
    /// way the game does.
    /// <para/>
    /// The game shows the name itself, larger than the line and in the
    /// character's own colour — the brackets are this editor's way of telling a
    /// name apart from the words when both are the same size and colour, and
    /// there they would be two characters the player never sees.
    /// </summary>
    public string SpeakerName
        => string.IsNullOrEmpty(Actor)
            ? ""
            : (ActorDisplayNameProvider?.Invoke(Actor) ?? Actor);

    /// <summary>
    /// The speaker's colour as <c>#RRGGBB</c>, or empty when they have none.
    /// <para/>
    /// The same colour <see cref="ActorTintBrush"/> washes the row with, at full
    /// strength: the wash is a hint behind everything else, and this is the
    /// name itself, which the game paints in exactly this colour.
    /// </summary>
    public string SpeakerColorHex
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Actor) || ActorColorProvider == null) return "";
            var c = ActorColorProvider(Actor);
            return c == null ? "" : $"#{c.Value.R:X2}{c.Value.G:X2}{c.Value.B:X2}";
        }
    }

    /// <summary>Whole row as one string. The node list renders
    /// <see cref="SpeakerPrefix"/> and <see cref="TextPreview"/> separately now,
    /// so this is what the row's ToolTip shows — and the node id stays out of it,
    /// since jumps target a Tag and the author never types an id.</summary>
    public string Display =>
        SpeakerPrefix.Length == 0 ? TextPreview : SpeakerPrefix + " " + TextPreview;

    /// <summary>Whether this node carries a jump Tag, i.e. something else can
    /// jump to it. Drives the tag chip on the node row.</summary>
    public bool HasTag => !string.IsNullOrWhiteSpace(Tag);

    private bool _isChoiceChild;
    /// <summary>True for a direct child of a Choice node — i.e. an answer button
    /// rather than a normal line. Set by <see cref="DialogueViewModel.RecomputeDepths"/>.</summary>
    public bool IsChoiceChild
    {
        get => _isChoiceChild;
        set { if (_isChoiceChild == value) return; _isChoiceChild = value; OnPropertyChanged(); OnPropertyChanged(nameof(KindGlyph)); }
    }

    /// <summary>Leading symbol shown per node row: a choice answer takes
    /// precedence with the <c>◆</c> badge (it reads like a button), otherwise
    /// it's by <see cref="Kind"/> — Text <c>▸</c>, Choice <c>⇄</c>, Random <c>?</c>.</summary>
    public string KindGlyph => IsChoiceChild ? "◆" : Kind switch
    {
        DialogueNodeKind.Choice => "⇄",
        DialogueNodeKind.Random => "?",
        _ => "▸",
    };

    // ── Action collection ops ─────────────────────────────────────────

    public NodeActionViewModel AddActionOnStart()
    {
        var def = new NodeActionDef { Type = NodeActionTypes.SetVariable };
        Model.ActionsOnStart.Add(def);
        var vm = new NodeActionViewModel(def, removeCallback: RemoveActionOnStart);
        ActionsOnStart.Add(vm);
        return vm;
    }

    public NodeActionViewModel AddActionOnFinish()
    {
        var def = new NodeActionDef { Type = NodeActionTypes.SetVariable };
        Model.ActionsOnFinish.Add(def);
        var vm = new NodeActionViewModel(def, removeCallback: RemoveActionOnFinish);
        ActionsOnFinish.Add(vm);
        return vm;
    }

    public void RemoveActionOnStart(NodeActionViewModel a)
    {
        Model.ActionsOnStart.Remove(a.Model);
        ActionsOnStart.Remove(a);
    }

    public void RemoveActionOnFinish(NodeActionViewModel a)
    {
        Model.ActionsOnFinish.Remove(a.Model);
        ActionsOnFinish.Remove(a);
    }

    // ── Condition collection ops ──────────────────────────────────────

    public NodeConditionViewModel AddCondition()
    {
        var def = new NodeConditionDef { Type = NodeConditionTypes.VariableEquals };
        Model.Conditions.Add(def);
        var vm = new NodeConditionViewModel(def, removeCallback: RemoveCondition,
                                            context: ConditionContext.OneShot);
        Conditions.Add(vm);
        return vm;
    }

    /// <summary>Add an empty AND group (switchable to OR) to this node's conditions.</summary>
    public NodeConditionViewModel AddConditionGroup()
    {
        var def = new NodeConditionDef { Type = NodeConditionTypes.GroupAll, Conditions = new() };
        Model.Conditions.Add(def);
        var vm = new NodeConditionViewModel(def, removeCallback: RemoveCondition,
                                            context: ConditionContext.OneShot);
        Conditions.Add(vm);
        return vm;
    }

    public void RemoveCondition(NodeConditionViewModel c)
    {
        Model.Conditions.Remove(c.Model);
        Conditions.Remove(c);
    }
}
