using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Localization;

namespace SMSModForge.ViewModel;

/// <summary>INPC wrapper for a <see cref="NodeConditionDef"/>. Mirrors
/// <see cref="NodeActionViewModel"/> — see that class for the rationale
/// behind <see cref="ParamRows"/> and the legacy named accessors.</summary>
public sealed class NodeConditionViewModel : ObservableObject, IFoldingRow, View.Controls.ITargetRow
{
    private readonly Action<NodeConditionViewModel>? _removeCallback;

    /// <summary>
    /// Optional flag set by parent collections to mark this row as locked
    /// (the editor uses this for the auto-injected LevelActive start
    /// condition on every dialogue). When true, <see cref="RemoveCommand"/>
    /// reports <c>CanExecute = false</c> and the XAML disables the minus button.
    /// </summary>
    public bool IsLocked { get; }

    /// <summary>What a dialogue's pinned level row says above itself.</summary>
    public static string PinnedLevelHeader => Loc.T("condition.pinnedLevel");

    /// <summary>
    /// The line shown above a locked row, which also gives it its framed look;
    /// empty for none.
    /// <para/>
    /// A dialogue's pinned level row says it is required. A locked row is not
    /// always that: the game's own conditions are shown locked on the Quests
    /// and Dialogues tabs, and every one of them said "this dialogue only
    /// starts in this level" - including the ones that are not about a level,
    /// and the one about a place, which is not the dialogue's to change.
    /// </summary>
    public string LockedHeader { get; }

    public bool HasLockedHeader => LockedHeader.Length > 0;

    /// <summary>A dialogue's pinned level row: locked in place and in its
    /// type, but its own to change - the level, and whether it is negated.</summary>
    public bool IsPinnedLevel { get; }

    /// <summary>
    /// The Negate box is offered: on every row the author owns, the pinned
    /// level row included - "anywhere but this level" is a real gate, packs
    /// use it, and the plugin has always read it (the author, 2026-11-01; it
    /// was hidden there on the reasoning that a negated level leaves the
    /// dialogue with no level, which is the point). Not on the game's own rows
    /// shown locked, which are not the author's to change.
    /// </summary>
    public bool ShowsNegate => !IsLocked || IsPinnedLevel;

    public NodeConditionDef Model { get; }

    /// <summary>
    /// Construct a condition VM.
    /// </summary>
    /// <param name="model">The underlying authored condition.</param>
    /// <param name="removeCallback">
    /// Parent collection's "remove this row" callback. The row's
    /// <see cref="RemoveCommand"/> invokes it with <c>this</c>. Null = the
    /// row can't be removed from the UI (rare; mainly defensive).
    /// </param>
    /// <param name="isLocked">
    /// When true, removal is explicitly disabled even if a callback was
    /// supplied (used to pin the LevelActive condition at index 0).
    /// </param>
    /// <param name="lockedHeader">
    /// What a locked row says above itself. Null for the pinned level row's
    /// <see cref="PinnedLevelHeader"/>; empty for nothing.
    /// </param>
    public NodeConditionViewModel(NodeConditionDef model,
                                   Action<NodeConditionViewModel>? removeCallback = null,
                                   bool isLocked = false,
                                   ConditionContext context = ConditionContext.Polled,
                                   string? lockedHeader = null)
    {
        Model = model;
        _removeCallback = removeCallback;
        IsLocked = isLocked;
        IsPinnedLevel = isLocked && lockedHeader == null;
        LockedHeader = isLocked ? lockedHeader ?? PinnedLevelHeader : "";
        Context = context;
        RemoveCommand = new RelayCommand(
            () => _removeCallback?.Invoke(this),
            () => !IsLocked && _removeCallback != null);
        CopyCommand = new RelayCommand(() => Services.EditorClipboard.SetConditions(new[] { Model }));
        NormalizeVariable();   // fold legacy GameVariable* into Variable* + source=vanilla
        NormalizeGoActive();   // fold legacy GameObjectActive 'path' into kind + target
        RebuildParamRows();

        // Group recursion: a group (All/Any) owns a child list instead of
        // params. Wrap each child in its own VM, routing removal back here.
        Children = new ObservableCollection<NodeConditionViewModel>();
        if (NodeConditionTypes.IsGroup(Model.Type))
        {
            Model.Conditions ??= new List<NodeConditionDef>();
            foreach (var child in Model.Conditions)
                Children.Add(new NodeConditionViewModel(child, removeCallback: RemoveChild, context: Context));
        }
        Listen(Children, () => OnPropertyChanged(nameof(Sentence)));
        AddLeafCommand  = new RelayCommand(() => AddLeaf());
        AddGroupCommand = new RelayCommand(AddGroup);
        GroupClip = new ConditionClip(() => Model.Conditions ??= new List<NodeConditionDef>(), Children,
            c => new NodeConditionViewModel(c, removeCallback: RemoveChild, context: Context), () => OnPropertyChanged(nameof(Display)));
    }

    /// <summary>A group's copy, paste and overwrite of its own conditions (2.0.0): a condition copied anywhere can be
    /// pasted into a group as into a list.</summary>
    public ConditionClip GroupClip { get; }

    // ── Group support ──────────────────────────────────────────────────

    /// <summary>True when this is an <c>All</c>/<c>Any</c> group rather than a
    /// leaf condition. Drives <c>ConditionTemplateSelector</c>.</summary>
    public bool IsGroup => NodeConditionTypes.IsGroup(Model.Type);

    /// <summary>Child conditions of a group (empty for leaves).</summary>
    public ObservableCollection<NodeConditionViewModel> Children { get; }

    /// <summary>Display strings for the group AND/OR combo (index 0 = AND/All, 1 = OR/Any).</summary>
    public static IReadOnlyList<string> GroupModeOptions { get; } =
        new[] { Loc.T("condition.group.all"), Loc.T("condition.group.any") };

    /// <summary>0 = <c>All</c> (AND), 1 = <c>Any</c> (OR). Bound to the group header combo.</summary>
    public int GroupModeIndex
    {
        get => Model.Type == NodeConditionTypes.GroupAny ? 1 : 0;
        set
        {
            var newType = value == 1 ? NodeConditionTypes.GroupAny : NodeConditionTypes.GroupAll;
            if (Model.Type == newType) return;
            Model.Type = newType;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
        }
    }

    /// <summary>Appends a leaf condition (default VariableEquals) to this group.</summary>
    public RelayCommand AddLeafCommand { get; }
    /// <summary>Appends a nested group (default AND) to this group.</summary>
    public RelayCommand AddGroupCommand { get; }

    private NodeConditionViewModel AddLeaf()
    {
        Model.Conditions ??= new List<NodeConditionDef>();
        var def = new NodeConditionDef { Type = NodeConditionTypes.VariableEquals };
        Model.Conditions.Add(def);
        var vm = new NodeConditionViewModel(def, removeCallback: RemoveChild, context: Context);
        Children.Add(vm);
        OnPropertyChanged(nameof(Display));
        return vm;
    }

    private void AddGroup()
    {
        Model.Conditions ??= new List<NodeConditionDef>();
        var def = new NodeConditionDef
        {
            Type = NodeConditionTypes.GroupAll,
            Conditions = new List<NodeConditionDef>(),
        };
        Model.Conditions.Add(def);
        Children.Add(new NodeConditionViewModel(def, removeCallback: RemoveChild, context: Context));
        OnPropertyChanged(nameof(Display));
    }

    private void RemoveChild(NodeConditionViewModel c)
    {
        Model.Conditions?.Remove(c.Model);
        Children.Remove(c);
        OnPropertyChanged(nameof(Display));
    }

    /// <summary>Removes this row from its parent collection. No-op when <see cref="IsLocked"/>.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Copies just this condition (with any nested group) to the clipboard.</summary>
    public RelayCommand CopyCommand { get; }

    /// <summary>Editor uses this to disable the Type combo on locked rows.</summary>
    public bool IsTypeEditable => !IsLocked;

    /// <summary>
    /// Per-Type schema rows. Rebuilt on every Type change; cleared when
    /// the type has no params (e.g. <c>AlwaysTrue</c>).
    /// </summary>
    public ObservableCollection<ParamRowViewModel> ParamRows { get; } = new();

    private void RebuildParamRows()
    {
        ParamRows.Clear();
        var schemas = ConditionSchemas.For(Model.Type);
        foreach (var schema in schemas)
        {
            if (IsGoActiveFamily && GoCategoryRowKeys.Contains(schema.Key)) continue;
            if (IsInputFamily) continue;   // device / key / phase are their own row
            var paramType = schema.Type;
            ParamRowViewModel? capturedRow = null;
            var row = new ParamRowViewModel(
                Model.Params, schema,
                onValueChanged: () =>
                {
                    OnPropertyChanged(nameof(Display));
                    OnPropertyChanged(nameof(ParamsAsText));
                    OnPropertyChanged(nameof(Level));
                    // A row that gates siblings (Timer's 'randomize') has just
                    // changed; re-evaluate every row's enabled state.
                    foreach (var r in ParamRows) r.RefreshEnabled();
                    // Re-check boolean variable detection for PackVarRef/BoolVarRef rows.
                    if (paramType == ParamType.PackVarRef || paramType == ParamType.BoolVarRef)
                        capturedRow?.RefreshBooleanDetection();
                });
            capturedRow = row;
            row.DefaultOf = k =>
            {
                foreach (var s in schemas) if (s.Key == k) return s.DefaultValue;
                return "";
            };
            row.GateIsShown = k => ParamRows.FirstOrDefault(r => r.Key == k)?.IsShown ?? true;
            row.IsBooleanVarChecker = MainViewModel.IsVariableBoolean;
            row.VariableKindChecker = VariableKindLookup;
            ParamRows.Add(row);
        }
    }

    public string Type
    {
        get => Model.Type;
        set
        {
            if (Model.Type == value) return;
            Model.Type = value;
            SetAsideLeftOver();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(DisplayType));
            OnPropertyChanged(nameof(IsVariableFamily));
            OnPropertyChanged(nameof(Family));
            OnPropertyChanged(nameof(IsInFamily));
            OnPropertyChanged(nameof(FamilyLabel));
            OnPropertyChanged(nameof(FamilyMembers));
            OnPropertyChanged(nameof(FamilyMember));
            OnPropertyChanged(nameof(IsStartsWith));
            // What the row shows of a variable, read again whichever way the type went (1.10.0). Left as it
            // was, a row that had compared a yes/no variable went on hiding Negate as whatever it became,
            // until its list was built again - found by the walk over every control, where the box was there
            // after an undo and not before it.
            OnPropertyChanged(nameof(ShowVariableValue));
            OnPropertyChanged(nameof(VarValueIsBool));
            OnPropertyChanged(nameof(VarValueIsText));
            OnPropertyChanged(nameof(VarValueBool));
            OnPropertyChanged(nameof(VarKind));
            OnPropertyChanged(nameof(VarKindNote));
            // Seed 'kind' the moment the type becomes GameObjectActive, so the
            // category row opens on a real choice rather than reading a missing
            // param as Direct Path without ever having said so.
            NormalizeGoActive();
            OnPropertyChanged(nameof(IsGoActiveFamily));
            OnPropertyChanged(nameof(GoCategory));
            OnPropertyChanged(nameof(GoTarget));
            OnPropertyChanged(nameof(GoOverlayLevel));
            OnPropertyChanged(nameof(IsGoOverlayCategory));
            OnPropertyChanged(nameof(IsGoLevelScoped));
            OnPropertyChanged(nameof(IsGoTargetEnabled));
            OnPropertyChanged(nameof(GoOverlayOptions)); OnPropertyChanged(nameof(GoOverlayOptionsGrouped));
            OnPropertyChanged(nameof(GoNpcOptions)); OnPropertyChanged(nameof(GoNpcOptionsGrouped));
            OnPropertyChanged(nameof(GoOverlayLevelOptions)); OnPropertyChanged(nameof(GoOverlayLevelOptionsGrouped));
            NotifyPreview();
            OnPropertyChanged(nameof(IsInputFamily));
            OnPropertyChanged(nameof(InputDevice));
            OnPropertyChanged(nameof(InputKeyOptions));
            OnPropertyChanged(nameof(InputKeyToken));
            OnPropertyChanged(nameof(InputPhase));
            OnPropertyChanged(nameof(InputPhaseHelp));
            NotifyQuestFamily();
            RebuildParamRows();
        }
    }

    // ── Quests ───────────────────────────────────────────────────────────
    //
    // Two conditions, one row: both name a quest and a task through the same
    // picker the Quest action uses. State asks where the quest or task is;
    // Counter compares a task's count against a number.

    public bool IsQuestStateFamily => Model.Type == NodeConditionTypes.QuestState;
    public bool IsQuestCounterFamily => Model.Type == NodeConditionTypes.QuestCounter;
    public bool IsQuestFamily => IsQuestStateFamily || IsQuestCounterFamily;

    private QuestPickerViewModel? _questPicker;
    private bool _questPickerWholeQuest;

    /// <summary>
    /// Source, quest and task. Rebuilt when the type flips between the two,
    /// because only the state condition can ask about the quest as a whole.
    /// </summary>
    public QuestPickerViewModel QuestPicker
    {
        get
        {
            if (_questPicker == null || _questPickerWholeQuest != IsQuestStateFamily)
            {
                _questPickerWholeQuest = IsQuestStateFamily;
                _questPicker = new QuestPickerViewModel(Model.Params,
                    () => OnPropertyChanged(nameof(Display)), offersWholeQuest: _questPickerWholeQuest);
            }
            return _questPicker;
        }
    }

    public static IReadOnlyList<string> QuestStates => Shared.QuestVocabulary.States;
    public static IReadOnlyList<string> QuestComparisons => Shared.QuestVocabulary.Comparisons;

    public string QuestState
    {
        get
        {
            string state = GetParam(Shared.QuestVocabulary.StateParam);
            return string.IsNullOrEmpty(state) ? Shared.QuestVocabulary.InProgress : state;
        }
        set
        {
            SetParam(Shared.QuestVocabulary.StateParam, value ?? Shared.QuestVocabulary.InProgress);
            OnPropertyChanged();
        }
    }

    public string QuestComparison
    {
        get
        {
            string how = GetParam(Shared.QuestVocabulary.ComparisonParam);
            return string.IsNullOrEmpty(how) ? Shared.QuestVocabulary.GreaterOrEqual : how;
        }
        set
        {
            SetParam(Shared.QuestVocabulary.ComparisonParam, value ?? Shared.QuestVocabulary.GreaterOrEqual);
            OnPropertyChanged();
        }
    }

    public string QuestValue
    {
        get => GetParam(Shared.QuestVocabulary.ValueParam);
        set { SetParam(Shared.QuestVocabulary.ValueParam, value); OnPropertyChanged(); }
    }

    private void NotifyQuestFamily()
    {
        // Seed the defaults the row shows, so what is on screen is what is
        // saved: an absent state reads as "in progress" here and at runtime,
        // but a manifest that says so is one a person can read.
        if (IsQuestStateFamily && !Model.Params.ContainsKey(Shared.QuestVocabulary.StateParam))
            Model.Params[Shared.QuestVocabulary.StateParam] = Shared.QuestVocabulary.InProgress;
        if (IsQuestCounterFamily && !Model.Params.ContainsKey(Shared.QuestVocabulary.ComparisonParam))
            Model.Params[Shared.QuestVocabulary.ComparisonParam] = Shared.QuestVocabulary.GreaterOrEqual;

        OnPropertyChanged(nameof(IsQuestStateFamily));
        OnPropertyChanged(nameof(IsQuestCounterFamily));
        OnPropertyChanged(nameof(IsQuestFamily));
        OnPropertyChanged(nameof(QuestPicker));
        OnPropertyChanged(nameof(QuestState));
        OnPropertyChanged(nameof(QuestComparison));
        OnPropertyChanged(nameof(QuestValue));
        if (IsQuestFamily) QuestPicker.RaiseAll();
    }

    // ── Unified "Variable" presentation ─────────────────────────────────
    //
    // The six Variable* comparison types (and the legacy GameVariable* ones,
    // migrated up front by NormalizeVariable) collapse into ONE "Variable"
    // entry in the type picker. The row then shows a Source (Pack/Vanilla) +
    // Comparison + Name + Value editor. Source is the canonical 'source' param
    // ("vanilla", or absent for the pack default); the comparison stays encoded
    // in Model.Type so the runtime + validator are unchanged.

    /// <summary>Pseudo type-id shown in the picker for the whole Variable family.</summary>
    public const string VariableFamilyType = "Variable";

    /// <summary>How often this row's host evaluates it. Set at construction
    /// and inherited by nested group children; decides whether the
    /// per-evaluation <c>Random</c> gate is offered.</summary>
    public ConditionContext Context { get; }

    /// <summary>
    /// The types this row's combo offers. Polled hosts (dialogue start
    /// conditions, integration rules, button visibility) get the safe list;
    /// one-shot hosts (dialogue node conditions, level hooks) additionally
    /// get <c>Random</c>, which is only meaningful when evaluated once.
    /// The Variable* family is folded into a single "Variable" entry (the
    /// row exposes Source + Comparison separately).
    /// </summary>
    /// <summary><see cref="AvailableTypes"/> under what each is for. A view
    /// of its own per row, so the rows never share a current item.</summary>
    public System.ComponentModel.ICollectionView AvailableTypesGrouped => OptionGroups.ConditionTypes(AvailableTypes);

    public IReadOnlyList<string> AvailableTypes => Context switch
    {
        ConditionContext.OneShot => _oneShotTypes ??= BuildPicker(NodeConditionTypes.AllOneShot),
        ConditionContext.Rule    => _ruleTypes    ??= BuildPicker(NodeConditionTypes.AllRule),
        _                        => _polledTypes  ??= BuildPicker(NodeConditionTypes.All),
    };

    /// <summary>Everything a condition Type list can hold, whichever host it is in.</summary>
    public static IEnumerable<string> EveryEntry
        => new[] { NodeConditionTypes.All, NodeConditionTypes.AllOneShot, NodeConditionTypes.AllRule }.SelectMany(BuildPicker).Distinct();

    /// <summary>The stored types this row's host offers, before families make some of them one entry.</summary>
    private string[] Offered => Context switch
    {
        ConditionContext.OneShot => NodeConditionTypes.AllOneShot,
        ConditionContext.Rule    => NodeConditionTypes.AllRule,
        _                        => NodeConditionTypes.All,
    };

    /// <summary>The family this row's type is one of (List Conditions, Quest Conditions, RNG Roll; 2.0.0), or none.</summary>
    public TypeFamilies.Family? Family => TypeFamilies.Of(TypeFamilies.Conditions, Model.Type);
    public bool IsInFamily => Family != null;
    public string FamilyLabel => Family is { } f ? Loc.T(f.Label) : "";

    /// <summary>What the row's second list offers: the family's types this host offers, and the row's own whatever it is
    /// (a roll every time stays itself where only once a day is offered).</summary>
    public IReadOnlyList<string> FamilyMembers
        => Family?.Members.Where(m => m == Model.Type || Offered.Contains(m)).ToArray() ?? Array.Empty<string>();

    /// <summary>Which of its family the row is: the stored type itself.</summary>
    public string FamilyMember
    {
        get => Family != null ? Model.Type : "";
        set
        {
            if (Family is not { } f || value == Model.Type || !f.Members.Contains(value)) return;
            // A chance is a share of 100 once a day and of 1 every time: the same odds either way.
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (Model.Params.TryGetValue("chance", out var c) && double.TryParse(c, System.Globalization.NumberStyles.Float, inv, out var odds))
            {
                if (Model.Type == NodeConditionTypes.DailyChance && value == NodeConditionTypes.Random)
                    Model.Params["chance"] = Math.Round(odds / 100, 4).ToString(inv);
                else if (Model.Type == NodeConditionTypes.Random && value == NodeConditionTypes.DailyChance)
                    Model.Params["chance"] = Math.Round(odds * 100, 2).ToString(inv);
            }
            Type = value;
            // A word kept where the new one counts (a list's value become its count) is put aside, and back if the row
            // goes back.
            foreach (var schema in ConditionSchemas.For(value))
                if (schema.Type is ParamType.Int or ParamType.Float or ParamType.Percent
                    && Model.Params.TryGetValue(schema.Key, out var kept)
                    && !double.TryParse(kept, System.Globalization.NumberStyles.Float, inv, out _))
                {
                    _setAside[schema.Key] = kept;
                    Model.Params.Remove(schema.Key);
                }
            RebuildParamRows();
            OnPropertyChanged(nameof(Display));
        }
    }

    // Built on first use, NOT in a static field initializer: those run in
    // declaration order, and BuildPicker reads the _variableTypes /
    // _legacyVariableTypes sets declared further down — which would still be
    // null, throwing a TypeInitializationException the first time any
    // condition row was constructed.
    private static string[]? _polledTypes;
    private static string[]? _oneShotTypes;
    private static string[]? _ruleTypes;

    private static string[] BuildPicker(string[] source) => source
        .Where(t => !_variableTypes.Contains(t) && !_legacyVariableTypes.Contains(t))
        .Concat(new[] { VariableFamilyType })
        .Fold(TypeFamilies.Conditions)
        .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static readonly HashSet<string> _legacyVariableTypes = new()
    {
        NodeConditionTypes.GameVariableEquals, NodeConditionTypes.GameVariableNumberGreaterThan,
        NodeConditionTypes.GameVariableNumberGreaterOrEqual, NodeConditionTypes.GameVariableNumberLessThan,
        NodeConditionTypes.GameVariableNumberLessOrEqual,
    };

    // English on purpose: values the code compares; the list shows them through choice.variableSource.
    public static IReadOnlyList<string> VariableSources { get; } = new[] { "Pack", "Vanilla" };
    // English on purpose: values packs store; the list shows them through choice.comparison.
    public static IReadOnlyList<string> VariableComparisons { get; } =
        new[] { "equals", "greater than", "greater or equal", "less than", "less or equal",
                Shared.VarChange.Between, Shared.VarChange.OneOf, "exists", StartsWith };

    /// <summary>"Starts with" is its own type, as "exists" is: Variable Conditions offers it among the comparisons (2.0.0).</summary>
    public const string StartsWith = "starts with";   // English on purpose: as above.

    /// <summary>A variable's text begins a certain way: the comparison <see cref="StartsWith"/>.</summary>
    public bool IsStartsWith => Model.Type == NodeConditionTypes.VariableStartsWith;

    /// <summary>Starts with: whether capitals count.</summary>
    public bool IgnoreCase
    {
        get => string.Equals(GetParam("ignoreCase"), "true", StringComparison.OrdinalIgnoreCase);
        set
        {
            if (!IsStartsWith) return;   // a hidden box writes nothing
            if (value) Model.Params["ignoreCase"] = "true"; else Model.Params.Remove("ignoreCase");
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
        }
    }

    private static readonly HashSet<string> _variableTypes = new()
    {
        NodeConditionTypes.VariableCompare, NodeConditionTypes.VariableExists, NodeConditionTypes.VariableStartsWith,

        // The ten this replaced. Still recognised, because a row is built from
        // whatever the pack says before the migration has had a chance to
        // rewrite it - and a condition that fell out of the family here would
        // lose its Source and Comparison pickers.
        NodeConditionTypes.VariableEquals, NodeConditionTypes.VariableGreaterThan,
        NodeConditionTypes.VariableGreaterOrEqual, NodeConditionTypes.VariableLessThan,
        NodeConditionTypes.VariableLessOrEqual,
        NodeConditionTypes.GameVariableEquals,
        NodeConditionTypes.GameVariableNumberGreaterThan,
        NodeConditionTypes.GameVariableNumberGreaterOrEqual,
        NodeConditionTypes.GameVariableNumberLessThan,
        NodeConditionTypes.GameVariableNumberLessOrEqual,
    };

    /// <summary>True for any of the six Variable* comparison types.</summary>
    public bool IsVariableFamily => _variableTypes.Contains(Model.Type);

    /// <summary>Whether a stored type is one of Variable Conditions'.</summary>
    public static bool IsVariableType(string type) => _variableTypes.Contains(type) || _legacyVariableTypes.Contains(type);

    /// <summary>
    /// Rewrite any of the ten superseded variable types to VariableCompare.
    /// Idempotent.
    /// <para/>
    /// The same rewrite <see cref="Model.PackMigration"/> does on load - here as
    /// well because a row can be built from a condition the migration has not
    /// seen: one pasted from another pack, or one a translator produced.
    /// </summary>
    private void NormalizeVariable()
    {
        if (!VariableMerge.Rewrite(Model)) return;

        OnPropertyChanged(nameof(VarSource));
        OnPropertyChanged(nameof(VarComparison));
        OnPropertyChanged(nameof(IsVanillaSource));
        RefreshVariableKind();
    }

    /// <summary>Type shown in the row's combo: one "Variable" entry for the family, else the real type.</summary>
    public string DisplayType
    {
        get => IsVariableFamily ? VariableFamilyType : Family?.Id ?? Model.Type;
        set
        {
            if (value == DisplayType) return;
            Type = value == VariableFamilyType ? NodeConditionTypes.VariableEquals
                 : TypeFamilies.Named(TypeFamilies.Conditions, value) is { } family ? family.Members.First(m => Offered.Contains(m))
                 : value;
            // In the form a row read from the pack has, at once (1.10.0): "Variable" picked wrote the type's
            // old name, which the next building of the row rewrote - so the pack changed by itself the next
            // time its list was built again (an undo of anything in the rule, for one).
            if (value == VariableFamilyType)
            {
                NormalizeVariable();
                OnPropertyChanged(nameof(Type));
            }
        }
    }

    /// <summary>Pack (default) vs Vanilla GC2 global, stored in the 'source' param.</summary>
    public string VarSource
    {
        get => string.Equals(GetParam("source"), "vanilla", StringComparison.OrdinalIgnoreCase) ? "Vanilla" : "Pack";
        set
        {
            if (string.Equals(value, "Vanilla", StringComparison.OrdinalIgnoreCase)) Model.Params["source"] = "vanilla";
            else Model.Params.Remove("source");
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsVanillaSource));
            OnPropertyChanged(nameof(Display));
            // The side decides which catalogue answers, so the note and
            // the value editor follow it: the same word can be a flag in
            // the pack and a number in the game.
            RefreshVariableKind();
        }
    }

    /// <summary>True when the Vanilla source is selected (drives the name picker's list).</summary>
    public bool IsVanillaSource => string.Equals(GetParam("source"), "vanilla", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Which store a <c>$name</c> in the VALUE reads from, stored in the
    /// 'valueSource' param — the mirror of <see cref="VarSource"/>.
    /// <para/>
    /// A value is usually a literal, and then this changes nothing. It matters
    /// when the value names another variable: "is this equal to that one" can
    /// only be asked if the two can come from different stores, which is what
    /// the game's own conditions do — <c>Mainstory[MLove] &gt; Mainstory[MCorruption]</c>
    /// compares two vanilla globals, and before this there was no way to write
    /// that here at all.
    /// </summary>
    public string VarValueSource
    {
        get => string.Equals(GetParam("valueSource"), "vanilla", StringComparison.OrdinalIgnoreCase)
            ? "Vanilla" : "Pack";
        set
        {
            if (string.Equals(value, "Vanilla", StringComparison.OrdinalIgnoreCase))
                Model.Params["valueSource"] = "vanilla";
            else Model.Params.Remove("valueSource");
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsVanillaValueSource));
            OnPropertyChanged(nameof(Display));
        }
    }

    /// <summary>True when the value reads a vanilla global (drives its picker).</summary>
    public bool IsVanillaValueSource
        => string.Equals(GetParam("valueSource"), "vanilla", StringComparison.OrdinalIgnoreCase);

    /// <summary>Comparison label, mapped to/from the underlying Variable* type.</summary>
    public string VarComparison
    {
        get => Model.Type == NodeConditionTypes.VariableExists ? "exists"
             : Model.Type == NodeConditionTypes.VariableStartsWith ? StartsWith
             : VariableMerge.ComparisonOf(Model);
        set
        {
            if (value == VarComparison) return;

            // "exists" is still its own type: it asks whether the variable is
            // set at all, takes no value, and reads from a different place.
            if (value == "exists")
            {
                Type = NodeConditionTypes.VariableExists;
            }
            else if (value == StartsWith)
            {
                Type = NodeConditionTypes.VariableStartsWith;
            }
            else
            {
                if (Model.Type != NodeConditionTypes.VariableCompare)
                    Type = NodeConditionTypes.VariableCompare;
                Model.Params["comparison"] = value;
                // The far end belongs to "between" alone; another comparison puts it aside, as another type would.
                SetAsideLeftOver();
                if (value != Shared.VarChange.Between && Model.Params.Remove("valueTo", out var end)) _setAside["valueTo"] = end;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ShowVariableValue));
            OnPropertyChanged(nameof(IsBetween));
            OnPropertyChanged(nameof(VarValueTo));
            OnPropertyChanged(nameof(ValueHint));
            OnPropertyChanged(nameof(IsStartsWith));
            OnPropertyChanged(nameof(IgnoreCase));
            RefreshVariableKind();
        }
    }

    /// <summary>The "exists" comparison takes no value — hide the value box for it.</summary>
    public bool ShowVariableValue => Model.Type != NodeConditionTypes.VariableExists;

    public string VarName
    {
        get => GetParam("name");
        set
        {
            SetParam("name", value);
            RefreshVariableKind();
            OnPropertyChanged();
            OnPropertyChanged(nameof(VarValueIsBool));
            OnPropertyChanged(nameof(VarValueIsText));
            OnPropertyChanged(nameof(VarValueBool));
        }
    }

    // ── Bool variables compare with a tick box, not typed text ──────────
    //
    // A condition matches by comparing strings, so "True" fails against a
    // variable holding "true" and nothing says why. The same reasoning as the
    // action side, and the same hook — see NodeActionViewModel.

    /// <summary>
    /// What kind the named variable is, on the side this row is reading from.
    /// Set by MainViewModel; null before a pack is loaded, in which case
    /// nothing is claimed and the text box stays the fallback.
    /// <para/>
    /// A hook rather than a reference to the pack, because a row is built from
    /// its own definition alone and has no route to the variable catalogue.
    /// The VANILLA side does not need the pack at all, but it goes through the
    /// same hook so a row never has to know which of the two it is asking.
    /// </summary>
    internal static Func<string, bool, SMSModForge.Model.VariableKind>? VariableKindLookup;

    /// <summary>Everything that follows from which variable this row names.
    /// Called when the name changes AND when the side it reads from does: the
    /// same word can be a flag in the pack and a number in the game.</summary>
    private void RefreshVariableKind()
    {
        OnPropertyChanged(nameof(VarKind));
        OnPropertyChanged(nameof(VarKindNote));
        OnPropertyChanged(nameof(VarValueIsBool));
        OnPropertyChanged(nameof(VarValueIsText));
        OnPropertyChanged(nameof(VarValueBool));
    }

    /// <summary>What this row's variable holds, or Unknown.</summary>
    public SMSModForge.Model.VariableKind VarKind =>
        VariableKindLookup?.Invoke(VarName ?? "", IsVanillaSource) ?? SMSModForge.Model.VariableKind.Unknown;

    /// <summary>
    /// The small note beside the name saying what kind it is, or empty.
    /// <para/>
    /// Empty for a name nothing recognises, which is the case worth being
    /// quiet about: a note reading "unknown" makes the editor look broken
    /// rather than uninformed, and an author who has just mistyped a name gets
    /// more from the note disappearing than from it saying so.
    /// </summary>
    public string VarKindNote => SMSModForge.Model.VariableTypes.Label(VarKind);

    /// <summary>True when this condition compares a yes/no variable's value.</summary>
    public bool VarValueIsBool => ShowVariableValue && VarKind == SMSModForge.Model.VariableKind.YesNo
                                  && !IsBetween && VarComparison != Shared.VarChange.OneOf && !IsStartsWith;

    /// <summary>"Between" takes two values: the lowest and the highest, both included (2.0.0).</summary>
    public bool IsBetween => IsVariableFamily && VarComparison == Shared.VarChange.Between;

    /// <summary>The far end of a "between".</summary>
    public string VarValueTo
    {
        get => GetParam("valueTo");
        set
        {
            if (!IsBetween) return;   // a hidden box writes nothing
            SetParam("valueTo", value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ValueNamesAVariable));
        }
    }

    /// <summary>What the value box takes, for the comparison picked.</summary>
    public string ValueHint => VarComparison switch
    {
        Shared.VarChange.Between => Loc.T("condition.between.hint"),
        Shared.VarChange.OneOf => Loc.T("condition.oneOf.hint"),
        StartsWith => Loc.T("condition.variableStartsWith.value.tip"),
        _ => Loc.T("condition.plainValueOthervariableCompare"),
    };

    /// <summary>The complement, for the text box beside it.</summary>
    public bool VarValueIsText => ShowVariableValue && !VarValueIsBool;

    /// <summary>The compared value as a tick box. Anything but "true" reads as
    /// false, matching the runtime, and writing uses the spelling it expects.</summary>
    public bool VarValueBool
    {
        get => string.Equals(VarValue?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        set
        {
            VarValue = value ? "true" : "false";
            OnPropertyChanged();
        }
    }

    public string VarValue
    {
        get => GetParam("value");
        set
        {
            SetParam("value", value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ValueNamesAVariable));

            // The True/False pair reads this same value through VarValueBool.
            // Two radios in one group, one of them inverted, only stay honest
            // while every write says so: without this they go on showing what
            // the value WAS, and then clicking the one that looks unchecked
            // writes the value already stored — a click that does nothing.
            OnPropertyChanged(nameof(VarValueBool));
        }
    }

    /// <summary>
    /// Whether the value names another variable rather than being one.
    /// <para/>
    /// The store picker beside it only means anything then — both its own
    /// tooltip and the runtime say a plain value ignores it — so that is the
    /// only time it is on screen. Left showing, a second Pack/Vanilla row
    /// sitting under Value reads as a second operand, and the whole editor
    /// starts to look like it insists on comparing one variable to another.
    /// <para/>
    /// A <c>$</c> anywhere, not only at the start: <c>${name}</c> is the other
    /// spelling, and a value can carry one mid-text.
    /// </summary>
    public bool ValueNamesAVariable => (VarValue ?? "").Contains('$') || (IsBetween && VarValueTo.Contains('$'));

    public bool Negate
    {
        get => Model.Negate;
        set { Model.Negate = value; OnPropertyChanged(); OnPropertyChanged(nameof(Display)); }
    }

    public Dictionary<string, string> Params => Model.Params;

    public string GetParam(string key) => Model.Params.TryGetValue(key, out var v) ? v : "";
    public void SetParam(string key, string value)
    {
        if (string.IsNullOrEmpty(value)) Model.Params.Remove(key);
        else Model.Params[key] = value;
        OnPropertyChanged(nameof(Display));
    }

    /// <summary>What the condition asks, in a sentence (<see cref="RowSentences"/>).</summary>
    public string Display => RowSentences.Plain(Sentence);

    /// <inheritdoc/>
    public string Sentence => RowSentences.Heading(Model);

    private bool _isOpen = true;
    /// <inheritdoc/>
    public bool IsOpen { get => _isOpen; set => SetField(ref _isOpen, value); }

    protected override bool TouchesPack(string? name) => name is not (nameof(IsOpen) or nameof(Sentence));

    public override string ToString() => Display;

    /// <summary>Calls <paramref name="said"/> whenever what one of <paramref name="rows"/> says may have changed, or
    /// which of them there are: the sentence of what they are in says it too.</summary>
    internal static void Listen(ObservableCollection<NodeConditionViewModel> rows, Action said)
    {
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName != nameof(IsOpen)) said(); }
        foreach (var row in rows) row.PropertyChanged += Changed;
        rows.CollectionChanged += (_, e) =>
        {
            if (e.OldItems != null) foreach (NodeConditionViewModel row in e.OldItems) row.PropertyChanged -= Changed;
            if (e.NewItems != null) foreach (NodeConditionViewModel row in e.NewItems) row.PropertyChanged += Changed;
            said();
        };
    }

    // ── InputKey: device, key, and what about it ───────────────────
    //
    // Three pickers rather than a typed key name. A key nobody can spell
    // wrong is the whole point: KeyCode names are not what is printed on the
    // caps (Alpha1, Return, Mouse0), so a text box here would be a field an
    // author guesses at and only finds out about in game.
    //
    // Device is an editor-side filter and is NOT stored. A mouse button is a
    // KeyCode like any other, so the manifest needs one key param either way,
    // and inferring the device back from the token means one less thing that
    // can disagree with itself.

    public bool IsInputFamily => Model.Type == NodeConditionTypes.InputKey;

    public static IReadOnlyList<string> InputDevices => InputKeys.Devices;
    public static IReadOnlyList<string> InputPhaseOptions => InputPhases.All;

    /// <summary>
    /// The device the author has picked, when they have picked one. Editor-only
    /// state, deliberately not a param: a mouse button is a KeyCode like any
    /// other, so the manifest has nothing to say about devices.
    /// <para/>
    /// It cannot be inferred from the key alone, which is what the first version
    /// tried. Switching to Mouse clears the key (a keyboard key is not in the
    /// mouse list), and an empty key infers back to Keyboard - so the picker
    /// snapped straight back and the list never changed.
    /// </summary>
    private string _inputDevice;

    /// <summary>Which picker to show. Falls back to reading the stored key, so a
    /// condition loaded from disk lands on the right one with nothing stored.</summary>
    public string InputDevice
    {
        get => _inputDevice ?? InputKeys.DeviceOf(GetParam("key"));
        set
        {
            if (value == InputDevice) return;
            _inputDevice = value;
            // The old key belongs to the other device's list; keeping it would
            // leave a name the new list cannot offer sitting in the box.
            SetParam("key", "");
            OnPropertyChanged();
            OnPropertyChanged(nameof(InputKeyOptions));
            OnPropertyChanged(nameof(InputKeyToken));
        }
    }

    /// <summary>
    /// The keys for the chosen device, as a GROUPED view so the dropdown can
    /// show headings.
    /// <para/>
    /// Built fresh on every read rather than cached: the list depends on the
    /// device picker, and a view held from the first read would keep showing the
    /// other device's keys. It is ninety-odd items off a static list, so the
    /// rebuild costs nothing worth caching around.
    /// </summary>
    public System.ComponentModel.ICollectionView InputKeyOptions
    {
        get
        {
            var src = new System.Windows.Data.CollectionViewSource
            {
                Source = InputKeys.For(InputDevice).ToList(),
            };
            src.GroupDescriptions.Add(
                new System.Windows.Data.PropertyGroupDescription(nameof(InputKeyOption.Group)));
            return src.View;
        }
    }

    /// <summary>The stored KeyCode name. Bound by SelectedValue, so the token is
    /// what lands in the param while the author only ever sees the label.</summary>
    public string InputKeyToken
    {
        get => GetParam("key");
        set
        {
            SetParam("key", value ?? "");
            // Keep the filter honest if a key arrives from anywhere but the
            // picker - a paste, or an undo restoring the other device's key.
            if (!string.IsNullOrEmpty(value)) _inputDevice = InputKeys.DeviceOf(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(InputDevice));
        }
    }

    public string InputPhase
    {
        get
        {
            var p = GetParam("phase");
            return string.IsNullOrEmpty(p) ? InputPhases.Pressed : p;
        }
        set
        {
            SetParam("phase", value ?? InputPhases.Pressed);
            OnPropertyChanged();
            OnPropertyChanged(nameof(InputPhaseHelp));
        }
    }

    /// <summary>One line under the phase picker saying what the chosen phase
    /// does. The four are easy to mix up and the difference between a moment
    /// and a state is the thing that decides whether the condition works.</summary>
    public string InputPhaseHelp => InputPhases.Describe(InputPhase);


    // ── GameObjectActive: the Set-Active category row, on a condition ───
    //
    // The condition asks about exactly what SetGameObjectActive sets, so it
    // addresses its object the same way: a Category drives the canonical
    // 'kind' param (Bust / GameObjects / Scene / Direct Path), 'target' is
    // what to look up, and 'overlayLevel' scopes a GameObjects target to one
    // level so a same-named overlay in the level being left cannot answer for
    // the one being entered.
    //
    // The option providers below are NodeActionViewModel's own statics rather
    // than copies of them. A target list that differed between the action that
    // switches something on and the condition that reads it back would be a
    // bug in whichever of the two was written second.

    /// <summary>Param keys the shared category row renders, so the
    /// schema-driven rows skip them and nothing is drawn twice.</summary>
    private static readonly HashSet<string> GoCategoryRowKeys = new()
    {
        "kind", "target", "overlayLevel",
        "path",   // legacy, migrated by NormalizeGoActive
    };

    /// <summary>True for the one condition that resolves a GameObject the way
    /// the Set-Active action does. Drives which controls the row shows.</summary>
    public bool IsGoActiveFamily => Model.Type == NodeConditionTypes.GameObjectActive;

    /// <summary>Categories offered here — the same ones the Set-Active action
    /// offers. No Places: asking whether a whole level is on screen is what
    /// LevelActive already does, and it resolves place tokens through the
    /// registry rather than by name.</summary>
    public static IReadOnlyList<string> GoCategories => NodeActionViewModel.SetActiveCategories;

    /// <summary>Migrate a pre-category condition (<c>path</c> alone) to the
    /// canonical <c>kind</c> + <c>target</c> shape. Idempotent — safe to run on
    /// every bind and on every type change.</summary>
    private void NormalizeGoActive()
    {
        if (!IsGoActiveFamily) return;
        if (!Model.Params.ContainsKey("target") &&
            Model.Params.TryGetValue("path", out var legacy) &&
            !string.IsNullOrEmpty(legacy))
            Model.Params["target"] = legacy;
        Model.Params.Remove("path");
        // A path written before categories existed was resolved by name, which
        // is what Direct Path means.
        if (!Model.Params.ContainsKey("kind"))
            Model.Params["kind"] = NodeActionViewModel.CatPath;
    }

    /// <summary>How the target resolves, stored in the canonical <c>kind</c> param.</summary>
    public string GoCategory
    {
        get => Model.Params.TryGetValue("kind", out var k) && !string.IsNullOrEmpty(k)
            ? NodeActionViewModel.NormalizeCategory(k)
            : NodeActionViewModel.CatPath;
        set
        {
            if (!IsGoActiveFamily) return;   // hidden rows write nothing: see NodeActionViewModel.Category
            if (value == GoCategory) return;
            Model.Params["kind"] = value;
            // The old target belongs to the old category's list; keeping it would
            // leave a name the new list cannot offer sitting in the box, looking
            // chosen.
            Model.Params.Remove("target");
            if (!NodeActionViewModel.IsLevelScoped(value)) Model.Params.Remove("overlayLevel");
            OnPropertyChanged();
            OnPropertyChanged(nameof(GoTarget));
            OnPropertyChanged(nameof(GoOverlayLevel));
            OnPropertyChanged(nameof(IsGoOverlayCategory));
            OnPropertyChanged(nameof(IsGoLevelScoped));
            OnPropertyChanged(nameof(IsGoTargetEnabled));
            OnPropertyChanged(nameof(GoOverlayOptions)); OnPropertyChanged(nameof(GoOverlayOptionsGrouped));
            OnPropertyChanged(nameof(GoNpcOptions)); OnPropertyChanged(nameof(GoNpcOptionsGrouped));
            OnPropertyChanged(nameof(GoOverlayLevelOptions)); OnPropertyChanged(nameof(GoOverlayLevelOptionsGrouped));
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ParamsAsText));
            NotifyPreview();
        }
    }

    /// <summary>What to look up: a scene key under the Scene category, a
    /// GameObject name or hierarchy path under any other.</summary>
    public string GoTarget
    {
        get => Model.Params.TryGetValue("target", out var t) ? t : "";
        set
        {
            if (!IsGoActiveFamily) return;   // hidden rows write nothing: see NodeActionViewModel.Category
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("target");
            else Model.Params["target"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ParamsAsText));
            NotifyPreview();
        }
    }

    /// <summary>GameObjects and NPCs only: which level the object lives in, as a
    /// level token. Empty resolves globally, which is the pre-category
    /// behaviour and can answer with a same-named object in another level.</summary>
    public string GoOverlayLevel
    {
        get => Model.Params.TryGetValue("overlayLevel", out var l) ? l : "";
        set
        {
            if (!IsGoActiveFamily) return;   // hidden rows write nothing: see NodeActionViewModel.Category
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("overlayLevel");
            else Model.Params["overlayLevel"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GoOverlayOptions)); OnPropertyChanged(nameof(GoOverlayOptionsGrouped));
            OnPropertyChanged(nameof(GoNpcOptions)); OnPropertyChanged(nameof(GoNpcOptionsGrouped));
            OnPropertyChanged(nameof(IsGoTargetEnabled));
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ParamsAsText));
            NotifyPreview();
        }
    }

    public bool IsGoOverlayCategory => GoCategory == NodeActionViewModel.CatOverlay;

    /// <summary>Whether the Level field shows: GameObjects and NPCs are both
    /// looked up inside one level.</summary>
    public bool IsGoLevelScoped => NodeActionViewModel.IsLevelScoped(GoCategory);

    /// <summary>The GameObjects and NPCs target lists are level-scoped, so their
    /// combo stays disabled until a level is chosen. Every other category is
    /// always on.</summary>
    public bool IsGoTargetEnabled =>
        !IsGoLevelScoped || !string.IsNullOrEmpty(GoOverlayLevel);

    /// <summary>Strictly the chosen level's GameObjects — no whole-pack fallback,
    /// since the combo is disabled until a level is picked and a name from some
    /// other level could never resolve inside this one.</summary>
    public IEnumerable<string> GoOverlayOptions =>
        string.IsNullOrEmpty(GoOverlayLevel)
            ? Array.Empty<string>()
            : NodeActionViewModel.StrictOverlayProvider?.Invoke(GoOverlayLevel)
              ?? Array.Empty<string>();

    /// <summary><see cref="GoOverlayOptions"/> under whose each object is.</summary>
    public System.ComponentModel.ICollectionView GoOverlayOptionsGrouped
        => NodeActionViewModel.ByOrigin(GoOverlayOptions, GoOverlayLevel, NodeActionViewModel.GamesOverlayProvider);

    /// <summary>The NPCs placed in the chosen level - the same list the
    /// action's NPCs category offers.</summary>
    public IEnumerable<string> GoNpcOptions =>
        string.IsNullOrEmpty(GoOverlayLevel)
            ? Array.Empty<string>()
            : NodeActionViewModel.NpcProvider?.Invoke(GoOverlayLevel)
              ?? Array.Empty<string>();

    public System.ComponentModel.ICollectionView GoNpcOptionsGrouped
        => NodeActionViewModel.ByOrigin(GoNpcOptions, GoOverlayLevel, NodeActionViewModel.GamesNpcProvider);

    /// <summary>Levels that actually carry GameObjects — pack places and vanilla
    /// extensions alike - or, for the NPCs category, levels with NPCs placed.</summary>
    public IEnumerable<NavigatorTargetOption> GoOverlayLevelOptions =>
        (GoCategory == NodeActionViewModel.CatNpcs
            ? NodeActionViewModel.NpcLevelProvider
            : NodeActionViewModel.OverlayLevelProvider)?.Invoke()
        ?? Array.Empty<NavigatorTargetOption>();

    public System.ComponentModel.ICollectionView GoOverlayLevelOptionsGrouped
        => OptionGroups.Levels(GoOverlayLevelOptions.ToList());

    // ── What the target looks like (the author, 1.6.3) ────────────────────
    //
    // The same small picture the Set-Active action shows under its target,
    // found the same way (NodeActionViewModel.ArtOf / SceneOf), and bound by
    // the same template - so these carry the names that template reads. A
    // condition changes nothing, so it never has an "after".

    (string Category, string Level) View.Controls.ITargetRow.PicksAmong => (GoCategory, GoOverlayLevel);

    public SceneViewModel? PreviewScene
        => IsGoActiveFamily ? NodeActionViewModel.SceneOf(GoCategory, GoTarget) : null;

    public string PreviewArt
        => IsGoActiveFamily
            ? NodeActionViewModel.ArtOf(GoCategory, GoTarget, GoOverlayLevel, "", placesToo: false)
            : "";

    public bool ShowsScenePreview => PreviewScene != null;
    public bool ShowsArtPreview => PreviewArt.Length > 0;
    public bool ShowsAnyPreview => ShowsScenePreview || ShowsArtPreview;
    public bool ShowsSwap => false;
    public string SceneAfterSprite => "";
    public string ArtAfterSprite => "";
    public bool ShowsSceneAfter => false;
    public bool ShowsArtAfter => false;
    public double PreviewBoxSize => 160;

    private void NotifyPreview()
    {
        OnPropertyChanged(nameof(PreviewScene));
        OnPropertyChanged(nameof(PreviewArt));
        OnPropertyChanged(nameof(ShowsScenePreview));
        OnPropertyChanged(nameof(ShowsArtPreview));
        OnPropertyChanged(nameof(ShowsAnyPreview));
    }

    /// <summary>What the condition's earlier types had that its type now does
    /// not read, while the editor is open.</summary>
    private readonly Dictionary<string, string> _setAside = new(StringComparer.Ordinal);

    /// <summary>After a change of type: settings only the earlier type read are
    /// put aside rather than saved, and ones the new type reads come back - as
    /// for an action (<see cref="NodeActionViewModel"/>; 2026-11-01: a
    /// DailyChance kept a variable check's name and value).</summary>
    private void SetAsideLeftOver()
    {
        var reads = ParamsRead.ConditionKeys(Model.Type);
        if (reads != null)
            foreach (var key in _setAside.Keys.ToList())
                if (reads.Contains(key) && !Model.Params.ContainsKey(key))
                {
                    Model.Params[key] = _setAside[key];
                    _setAside.Remove(key);
                }
        foreach (var key in ParamsRead.LeftOverOnCondition(Model.Type, Model.Params))
        {
            _setAside[key] = Model.Params[key];
            Model.Params.Remove(key);
        }
    }

    /// <summary>
    /// Shortcut for the <c>level</c> param used by
    /// <see cref="NodeConditionTypes.LevelActive"/>. Predates ParamRows
    /// but kept around because the pinned LevelActive condition still
    /// binds through it for clarity.
    /// </summary>
    public string Level
    {
        get => Model.Params.TryGetValue("level", out var v) ? v : "";
        set
        {
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("level");
            else Model.Params["level"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ParamsAsText));
        }
    }

    /// <summary>Same shape as <see cref="NodeActionViewModel.ParamsAsText"/>.</summary>
    public string ParamsAsText
    {
        get
        {
            if (Model.Params.Count == 0) return "";
            var lines = new List<string>(Model.Params.Count);
            foreach (var kv in Model.Params) lines.Add(kv.Key + "=" + kv.Value);
            return string.Join("\n", lines);
        }
        set
        {
            Model.Params.Clear();
            if (string.IsNullOrWhiteSpace(value)) { OnPropertyChanged(); OnPropertyChanged(nameof(Display)); RebuildParamRows(); return; }
            foreach (var raw in value.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                Model.Params[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            RebuildParamRows();
        }
    }
}
