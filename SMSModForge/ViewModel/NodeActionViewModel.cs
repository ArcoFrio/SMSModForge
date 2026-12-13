using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Localization;

namespace SMSModForge.ViewModel;

/// <summary>
/// INPC wrapper for a <see cref="NodeActionDef"/>. The editor binds the
/// type-discriminator dropdown and the params dictionary directly; the
/// <see cref="Display"/> property gives the list view a one-line preview.
/// <para/>
/// The action's per-Type parameter shape surfaces through
/// <see cref="ParamRows"/> — an observable collection of
/// <see cref="ParamRowViewModel"/> instances built from
/// <see cref="ActionSchemas.For"/> whenever <see cref="Type"/> changes.
/// The XAML row template iterates ParamRows and lets a
/// <c>ParamTypeTemplateSelector</c> pick the right editor per
/// <see cref="ParamSchema.Type"/>. The legacy named accessors
/// (<see cref="Actor"/>, <see cref="BustKey"/>, <see cref="Expression"/>,
/// <see cref="Scene"/>) stay on the VM so external code that previously
/// read them keeps working, but the editor itself no longer relies on them.
/// </summary>
public sealed class NodeActionViewModel : ObservableObject, IFoldingRow, View.Controls.ITargetRow
{
    private readonly Action<NodeActionViewModel>? _removeCallback;

    public NodeActionDef Model { get; }

    public NodeActionViewModel(NodeActionDef model,
                                Action<NodeActionViewModel>? removeCallback = null)
    {
        Model = model;
        NormalizeSetActive();   // migrate legacy ActivateScene / path / targetKind → unified
        _removeCallback = removeCallback;
        RemoveCommand = new RelayCommand(
            () => _removeCallback?.Invoke(this),
            () => _removeCallback != null);
        CopyCommand = new RelayCommand(() => Services.EditorClipboard.SetActions(new[] { Model }));
        DiceBranches = new ObservableCollection<DiceBranchViewModel>();
        foreach (var b in Model.Branches)
            DiceBranches.Add(new DiceBranchViewModel(b, this));
        AddDiceBranchCommand = new RelayCommand(AddDiceBranch);
        RebuildParamRows();
    }

    // ── Only if ───────────────────────────────────────────────────────

    /// <summary>Whether the action has an "Only if" at all: not one of the game's own steps, which the pack does not
    /// run.</summary>
    public bool TakesOnlyIf => Model.Type != NodeActionTypes.VanillaStep;

    private ConditionListViewModel? _onlyIf;
    private List<NodeConditionDef>? _onlyIfAside;

    /// <summary>The action's conditions, made when there are any: most actions have none.</summary>
    public ConditionListViewModel? OnlyIf
    {
        get
        {
            if (Model.OnlyIf.Count == 0) return null;
            if (_onlyIf == null)
            {
                _onlyIf = new ConditionListViewModel(Model.OnlyIf, ConditionContext.OneShot);
                // The last one removed takes the tick off.
                _onlyIf.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(ConditionListViewModel.Count)) return;
                    if (Model.OnlyIf.Count == 0) OnOnlyIfChanged();
                };
                _onlyIf.Said += () => OnPropertyChanged(nameof(Sentence));
            }
            return _onlyIf;
        }
    }

    /// <summary>The tick. Ticking it starts with one condition to fill in, or with the ones it had when it was last
    /// taken off; taking it off leaves the action with none.</summary>
    public bool HasOnlyIf
    {
        get => Model.OnlyIf.Count > 0;
        set
        {
            if (value == HasOnlyIf) return;
            if (value)
            {
                if (_onlyIfAside is { Count: > 0 }) Model.OnlyIf.AddRange(_onlyIfAside);
                else Model.OnlyIf.Add(new NodeConditionDef { Type = NodeConditionTypes.VariableCompare });
                _onlyIfAside = null;
            }
            else
            {
                _onlyIfAside = new List<NodeConditionDef>(Model.OnlyIf);
                Model.OnlyIf.Clear();
            }
            OnOnlyIfChanged();
        }
    }

    private void OnOnlyIfChanged()
    {
        _onlyIf = null;
        OnPropertyChanged(nameof(OnlyIf));
        OnPropertyChanged(nameof(HasOnlyIf));
        OnPropertyChanged(nameof(Display));
    }

    // ── Dice-roll branches ────────────────────────────────────────────
    // The DiceRoll action holds weighted branches (chance % + one nested
    // action each). One roll executes exactly one branch; the editor
    // enforces the chances summing to 100 via DiceChanceTotal/IsDiceTotalValid.

    public bool IsDiceFamily => Model.Type == NodeActionTypes.DiceRoll;

    public ObservableCollection<DiceBranchViewModel> DiceBranches { get; }
    public RelayCommand AddDiceBranchCommand { get; }

    private void AddDiceBranch()
    {
        // Seed the new branch with whatever chance is still unclaimed, so
        // building up to exactly 100 is the path of least resistance.
        int remainder = 100 - DiceChanceTotal;
        var def = new DiceBranchDef { Chance = remainder > 0 ? remainder : 0 };
        Model.Branches.Add(def);
        DiceBranches.Add(new DiceBranchViewModel(def, this));
        NotifyDiceTotals();
    }

    public void RemoveDiceBranch(DiceBranchViewModel vm)
    {
        Model.Branches.Remove(vm.Model);
        DiceBranches.Remove(vm);
        NotifyDiceTotals();
    }

    /// <summary>Sum of every branch's chance — the UI paints it red until it's exactly 100.</summary>
    public int DiceChanceTotal
    {
        get
        {
            int total = 0;
            foreach (var b in DiceBranches) total += b.Model.Chance;
            return total;
        }
    }

    public bool IsDiceTotalValid => DiceChanceTotal == 100;

    public string DiceTotalLabel => Loc.F("action.dice.total", "total", DiceChanceTotal);

    internal void NotifyDiceTotals()
    {
        OnPropertyChanged(nameof(DiceChanceTotal));
        OnPropertyChanged(nameof(IsDiceTotalValid));
        OnPropertyChanged(nameof(DiceTotalLabel));
    }

    /// <summary>Removes this row from its parent action list.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Copies just this action to the editor clipboard.</summary>
    public RelayCommand CopyCommand { get; }

    /// <summary>
    /// One row per declared param for the current <see cref="Type"/>.
    /// Repopulated by <see cref="RebuildParamRows"/> whenever Type
    /// changes; an empty schema (e.g. <c>DeactivateAllScenes</c>) just leaves
    /// the collection empty.
    /// </summary>
    public ObservableCollection<ParamRowViewModel> ParamRows { get; } = new();

    /// <summary>
    /// Param keys the shared Set-Active category row already renders (Category /
    /// Level / Target / Active, plus the legacy spellings they migrated from).
    /// Schema rows for these are skipped so the family's targeting isn't drawn
    /// twice — but anything else a Set-Active-family action declares still gets a
    /// field, which is how SetSprite's Sprite and Mask reach the UI.
    /// </summary>
    private static readonly HashSet<string> CategoryRowKeys = new()
    {
        "kind", "target", "overlayLevel", "active",
        "path", "scene", "targetKind",   // legacy, migrated by NormalizeSetActive
    };

    /// <summary>
    /// Read the row's values again after they were written into its definition from code (a tutorial's "Do it for
    /// me", 1.10.0): its fields and the line's summary show them. A value set through the rows needs nothing.
    /// </summary>
    internal void Reread()
    {
        RebuildParamRows();
        if (IsQuestFamily)
        {
            QuestPicker.ShowsTask = QuestTakesTask;
            QuestPicker.RaiseAll();
        }
        _onlyIf = null;
        OnPropertyChanged(string.Empty);
    }

    private void RebuildParamRows()
    {
        ParamRows.Clear();
        var schemas = ActionSchemas.For(Model.Type);
        foreach (var schema in schemas)
        {
            if (IsSetActiveFamily && CategoryRowKeys.Contains(schema.Key)) continue;
            var paramType = schema.Type;
            ParamRowViewModel? capturedRow = null;
            var row = new ParamRowViewModel(
                Model.Params, schema,
                onValueChanged: () =>
                {
                    // Keep the legacy named-accessor INPC + the
                    // Display + ParamsAsText preview in sync so
                    // downstream bindings update with every keystroke.
                    OnPropertyChanged(nameof(Display));
                    OnPropertyChanged(nameof(ParamsAsText));
                    OnPropertyChanged(nameof(Actor));
                    OnPropertyChanged(nameof(BustKey));
                    OnPropertyChanged(nameof(Expression));
                    OnPropertyChanged(nameof(Scene));
                    // The Sprite field is what a swap's "after" shows.
                    NotifyPreview();
                    // Mirror the condition rows: a write may flip a sibling's
                    // EnabledWhen gate. No action schema declares one today,
                    // but wiring it here means adding one just works.
                    foreach (var r in ParamRows) r.RefreshEnabled();
                    // A screen with words starts with the game's own words,
                    // written down: words the pack only shows as a default
                    // are not in it, and could not be translated.
                    if (Model.Type == NodeActionTypes.Transitions
                        && Model.Params.TryGetValue(Shared.Transitions.StyleParam, out var style)
                        && style == Shared.Transitions.TextScreen
                        && !Model.Params.ContainsKey(Shared.Transitions.TextParam))
                    {
                        Model.Params[Shared.Transitions.TextParam] = Shared.Transitions.DefaultText;
                        foreach (var r in ParamRows) r.Refresh();
                    }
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

    // ── Typed shortcuts for well-known param keys ────────────────────
    //
    // These predate the ParamRows-based renderer; they're kept around
    // because some templates still bind them directly (and because they
    // expose a focused INPC for each well-known key). Writes go through
    // the same Model.Params dict the ParamRows do, so the two views
    // can't drift.

    /// <summary>Pack-local actor key (the <c>actor</c> param).</summary>
    public string Actor
    {
        get => Model.Params.TryGetValue("actor", out var v) ? v : "";
        set
        {
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("actor");
            else Model.Params["actor"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ParamsAsText));
        }
    }

    /// <summary>Bust GameObject name — any <c>BustRef</c> param.</summary>
    public string BustKey
    {
        get => Model.Params.TryGetValue("bustKey", out var v) ? v : "";
        set
        {
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("bustKey");
            else Model.Params["bustKey"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ParamsAsText));
        }
    }

    /// <summary>Actor expression key — any <c>ExpressionRef</c> param.</summary>
    public string Expression
    {
        get => Model.Params.TryGetValue("expression", out var v) ? v : "";
        set
        {
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("expression");
            else Model.Params["expression"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ParamsAsText));
        }
    }

    /// <summary>Pack-local scene key (the <c>scene</c> param on ActivateScene).</summary>
    public string Scene
    {
        get => Model.Params.TryGetValue("scene", out var v) ? v : "";
        set
        {
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("scene");
            else Model.Params["scene"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(ParamsAsText));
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
            // Entering the dice family with no branches yet: seed a 50/50
            // pair so the row is immediately usable (and already sums to 100).
            // A new Animate starts on the characters, who it is mostly for.
            if (value == NodeActionTypes.Animate && !Model.Params.ContainsKey("kind") && GoTarget.Length == 0)
                Model.Params["kind"] = CatCharacter;
            if (value == NodeActionTypes.DiceRoll && DiceBranches.Count == 0)
            {
                AddDiceBranch();
                AddDiceBranch();
                foreach (var b in DiceBranches) b.Chance = 50;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            NotifySetActiveFamily();
            // Rebuild typed-param rows for the new schema.
            RebuildParamRows();
        }
    }

    /// <summary>What the action's earlier types had that its type now does
    /// not read, while the editor is open.</summary>
    private readonly Dictionary<string, string> _setAside = new(StringComparer.Ordinal);

    /// <summary>
    /// After a change of type: the settings only the earlier type read are put
    /// aside, so they are not saved with an action that does not read them
    /// (2026-11-01: a CharacterFocus kept a Set-active's kind and target, an
    /// IncrementVariable a SetVariable's value - packs carried them for good),
    /// and ones the new type reads come back - so slipping on the type box and
    /// back loses nothing, as keeping everything used to promise.
    /// </summary>
    private void SetAsideLeftOver()
    {
        var reads = ParamsRead.ActionKeys(Model.Type);
        if (reads != null)
            foreach (var key in _setAside.Keys.ToList())
                if (reads.Contains(key) && !Model.Params.ContainsKey(key))
                {
                    Model.Params[key] = _setAside[key];
                    _setAside.Remove(key);
                }
        foreach (var key in ParamsRead.LeftOverOnAction(Model.Type, Model.Params))
        {
            _setAside[key] = Model.Params[key];
            Model.Params.Remove(key);
        }
    }

    // ── Unified "Set Active" presentation ────────────────────────────────
    //
    // SetGameObjectActive is the single Set-Active action. A Category drives the
    // canonical 'kind' param (Bust / Level Overlay / Scene / Direct Path); the
    // target is the canonical 'target' param and 'active' the toggle. The runtime
    // dispatches on 'kind' — Scene through the scene registry (+ its sound on
    // activate), the rest by resolving a GameObject. Legacy actions (ActivateScene,
    // or SetGameObjectActive with 'path'/'targetKind') are migrated up-front by
    // NormalizeSetActive so the rest of this class only deals with the canonical form.

    /// <summary>A character, in whichever outfit they are on the screen (Animate, 2.0.0).</summary>
    public const string CatCharacter = Shared.ObjectMoves.CharacterKind;
    public const string CatBust    = "Bust";
    public const string CatOverlay = "GameObjects";
    public const string CatScene   = "Scene";
    public const string CatPath    = "Direct Path";   // English on purpose: a value packs store; the list shows it through choice.kind.

    /// <summary>Legacy token for <see cref="CatOverlay"/> before the rename.
    /// Migrated to <see cref="CatOverlay"/> on load; the runtime still accepts it.</summary>
    private const string CatOverlayLegacy = "Level Overlay";   // English on purpose: a value older packs stored.

    /// <summary>Map a stored category token to its canonical value (migrating the
    /// pre-rename "Level Overlay" token). Internal because the GameObjectActive
    /// condition shares this row, and a category token that meant one thing to the
    /// action that sets an object and another to the condition that reads it back
    /// would be a bug in whichever of the two was second.</summary>
    internal static string NormalizeCategory(string kind)
        => kind == CatOverlayLegacy ? CatOverlay : kind;

    /// <summary>A whole level, addressed by its place token
    /// (<c>place:Key</c> / <c>vanilla:GoName</c>). The level's own GameObject
    /// carries the base backdrop's SpriteRenderer, so this is what a sprite swap
    /// targets to repaint a place; its second layer is the sibling named
    /// <c>&lt;Key&gt;_Secondary</c>, reachable through GameObjects.</summary>
    public const string CatPlaces = "Places";

    /// <summary>
    /// One of the pack's NPCs, placed in a level (the author, 1.6.3): picked by
    /// level and then by NPC, the way the NPC tab's placements are laid out.
    /// Resolved inside that level exactly like <see cref="CatOverlay"/> - an NPC
    /// is a GameObject there - but listed apart from the level's other objects,
    /// which are its props and the groups NPCs stand in.
    /// </summary>
    public const string CatNpcs = "NPCs";

    /// <summary>Whether a category's target is looked up inside one level,
    /// chosen in the Level field above it.</summary>
    internal static bool IsLevelScoped(string category)
        => category == CatOverlay || category == CatNpcs;

    /// <summary>A UI the pack built, by its id. This is what makes one screen
    /// open another: showing and hiding whole UIs IS the navigation, the same
    /// way it is in the game, where 34 of 49 canvases sit switched off waiting
    /// for their moment.</summary>
    public const string CatUi = "UI";

    /// <summary>Categories offered when toggling something active. No Places:
    /// activating or deactivating a whole level is the transition system's job,
    /// not something an author should reach for from an action row.</summary>
    public static readonly IReadOnlyList<string> SetActiveCategories =
        new[] { CatBust, CatOverlay, CatNpcs, CatScene, CatUi, CatPath };

    /// <summary>Categories offered when swapping a sprite. Places is the point of
    /// the difference: a level's own GameObject carries the base backdrop's
    /// SpriteRenderer, so repainting a place means targeting the level itself.</summary>
    public static readonly IReadOnlyList<string> SetSpriteCategories =
        new[] { CatBust, CatOverlay, CatNpcs, CatPlaces, CatScene, CatPath };

    /// <summary>
    /// The category list for THIS row. The two actions share one row but not one
    /// set of choices — see the two lists above. Instance-bound rather than
    /// static so the dropdown re-reads when the Type combo changes.
    /// </summary>
    public IReadOnlyList<string> Categories =>
        Model.Type == NodeActionTypes.SetSprite ||
        Model.Type == NodeActionTypes.SetComponentProperty ? SetSpriteCategories : SetActiveCategories;

    // ── Which of a level's two sprite layers to act on ───────────────────
    //
    // A level draws in two layers: the base backdrop lives on the level's own
    // GameObject, the second sprite on a child. Picking a place alone is
    // therefore ambiguous, so the Places category adds this.

    // Stored words — the game's own, and what goes in the manifest.
    public const string LayerBase = "Base";           // draws IN FRONT, order -10
    public const string LayerSecondary = "Secondary"; // draws BEHIND,   order -12

    // Shown words. The editor names both layers by where they draw, because
    // "base" for the front layer reads backwards to everyone who meets it. The
    // translation lives here and nowhere else.
    public const string LayerFrontShown = "Front";
    public const string LayerBackShown = "Back";

    /// <summary>Dropdown contents, back to front — the order the Places tab
    /// lists the two sprites in.</summary>
    public static IReadOnlyList<string> PlaceLayerDisplays { get; } =
        new[] { LayerBackShown, LayerFrontShown };

    /// <summary>
    /// What the Layer picker binds to. Translates both ways, so the manifest
    /// keeps the words it always had: an action stored as
    /// <c>layer=Secondary</c> shows as Back and saves as Secondary again.
    /// </summary>
    public string PlaceLayerShown
    {
        get => PlaceLayer == LayerSecondary ? LayerBackShown : LayerFrontShown;
        set => PlaceLayer = value == LayerBackShown ? LayerSecondary : LayerBase;
    }

    /// <summary>Which sprite layer of the chosen place to act on. Stored as the
    /// <c>layer</c> param; absent means <see cref="LayerBase"/>, so manifests
    /// written before the layer existed keep the layer they had.</summary>
    public string PlaceLayer
    {
        get => Model.Params.TryGetValue("layer", out var l) && !string.IsNullOrEmpty(l) ? l : LayerBase;
        set
        {
            if (value == PlaceLayer) return;
            // Base is the default — don't write it out.
            if (string.IsNullOrEmpty(value) || value == LayerBase) Model.Params.Remove("layer");
            else Model.Params["layer"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PlaceLayerShown));
            OnPropertyChanged(nameof(Display));
            NotifyPreview();
        }
    }

    /// <summary>Whether the Layer picker applies — only a whole level has two
    /// layers to choose between.</summary>
    public bool ShowsPlaceLayer => Category == CatPlaces;

    /// <summary>Migrate any legacy Set-Active encoding to the canonical
    /// SetGameObjectActive { kind, target, active } shape. Idempotent — safe to
    /// run on every (re)bind. Runs in the constructor so the property accessors
    /// below only ever see canonical params.</summary>
    private void NormalizeSetActive()
    {
        if (Model.Type == NodeActionTypes.ActivateScene)
        {
            var key = Model.Params.TryGetValue("scene", out var s) ? s
                    : Model.Params.TryGetValue("target", out var t) ? t : "";
            Model.Type = NodeActionTypes.SetGameObjectActive;
            Model.Params.Remove("scene");
            Model.Params["kind"] = CatScene;
            if (!string.IsNullOrEmpty(key)) Model.Params["target"] = key;
            Model.Params["active"] = "true";   // legacy ActivateScene was activate-only
        }
        else if (Model.Type == NodeActionTypes.SetGameObjectActive)
        {
            if (!Model.Params.ContainsKey("target") && Model.Params.TryGetValue("path", out var pth))
                Model.Params["target"] = pth;
            Model.Params.Remove("path");
            if (!Model.Params.ContainsKey("kind"))
                Model.Params["kind"] = Model.Params.TryGetValue("targetKind", out var tk) && !string.IsNullOrEmpty(tk)
                    ? tk : CatPath;
            Model.Params.Remove("targetKind");
            // Migrate the pre-rename overlay token so the UI + re-save use the new one.
            if (Model.Params.TryGetValue("kind", out var kv) && kv == CatOverlayLegacy)
                Model.Params["kind"] = CatOverlay;
            if (!Model.Params.ContainsKey("active")) Model.Params["active"] = "true";
        }
    }

    /// <summary>True for the unified Set-Active action (SetGameObjectActive — and,
    /// defensively, a not-yet-migrated ActivateScene). Drives which controls the
    /// action row shows.</summary>
    public bool IsSetActiveFamily =>
        Model.Type == NodeActionTypes.SetGameObjectActive ||
        Model.Type == NodeActionTypes.ActivateScene ||
        Model.Type == NodeActionTypes.SetSprite ||
        Model.Type == NodeActionTypes.SetComponentProperty;

    /// <summary>True only for the action that actually toggles something, so the
    /// Active checkbox stays off the sprite-swap row — it shares the category
    /// targeting but has nothing to activate.</summary>
    public bool ShowsActiveToggle =>
        Model.Type != NodeActionTypes.SetSprite &&
        Model.Type != NodeActionTypes.SetComponentProperty;

    /// <summary>True when the Scene category is selected. (Scene supports both
    /// activate and deactivate, so this no longer hides the Active checkbox.)</summary>
    public bool IsSceneCategory => Category == CatScene;

    /// <summary>
    /// The pack's scene for a key, exactly as the game finds it - keys are
    /// matched case for case, the way the runtime's scene registry does.
    /// Set once by the MainViewModel.
    /// </summary>
    public static Func<string, SceneViewModel?>? SceneLookup;

    // ── What the target looks like (the author, 1.6.3) ────────────────────
    //
    // A Set-Active row shows what it switches, small, under its target; a
    // sprite swap shows it before and after, with an arrow between. Only for
    // what the editor can draw - a bust, a level's GameObject, a whole place,
    // a scene. A UI or a direct path names something only the running game
    // has. Nothing is shown for a name the game would not find either, so a
    // missing preview is also a sign the name is off.
    //
    // Everything here is "" or null unless its preview is showing: a hidden
    // preview bound to a real path would still load it.

    /// <summary>Whether this row previews its target at all: the two actions
    /// that asked for it, not the component setter sharing the row.</summary>
    private bool Previews =>
        Model.Type == NodeActionTypes.SetGameObjectActive ||
        Model.Type == NodeActionTypes.ActivateScene ||
        Model.Type == NodeActionTypes.SetSprite;

    /// <summary>A name the row can look up now: not blank, and not a
    /// <c>$variable</c>, whose value only exists while the game runs.</summary>
    internal static bool Fixed(string value)
        => !string.IsNullOrWhiteSpace(value) && !value.TrimStart().StartsWith("$", StringComparison.Ordinal);

    /// <summary>
    /// The scene this row targets, for the preview under its target: a row in
    /// the Scene category whose target names one of the pack's scenes. Null
    /// otherwise - another category, or a key that names no scene - and no
    /// scene preview is shown.
    /// </summary>
    public SceneViewModel? PreviewScene
        => Previews ? SceneOf(Category, Target) : IsGoCategoryFamily ? SceneOf(GoCategory, GoTarget) : null;

    (string Category, string Level) View.Controls.ITargetRow.PicksAmong
        => IsGoCategoryFamily ? (GoCategory, GoOverlayLevel) : (Category, OverlayLevel);

    /// <summary>The pack's scene a Scene-category target names, or null.
    /// Shared with the GameObjectActive condition, which asks about the same
    /// things the Set-Active action switches.</summary>
    internal static SceneViewModel? SceneOf(string category, string target)
        => category == CatScene && Fixed(target) ? SceneLookup?.Invoke(target) : null;

    /// <summary>
    /// The picture of what a target names, in any category that has one: a
    /// bust, a GameObject or NPC of a level, or one layer of a whole place
    /// (when <paramref name="placesToo"/>). Pack-relative, or a full path to
    /// art that comes with ModForge; "" for none. Shared with the condition.
    /// </summary>
    internal static string ArtOf(string category, string target, string level, string layer, bool placesToo)
    {
        if (!Fixed(target)) return "";
        string? art = category switch
        {
            CatBust => BustArtLookup?.Invoke(target),
            // Whatever they wear when it runs: their first outfit stands for them.
            CatCharacter => CharacterBustLookup?.Invoke(target) is { } bust ? BustArtLookup?.Invoke(bust) : null,
            CatOverlay => ObjectArtLookup?.Invoke(level, target),
            CatNpcs => NpcArtLookup?.Invoke(level, target),
            CatPlaces when placesToo => PlaceArtLookup?.Invoke(target, layer),
            _ => null,
        };
        return string.IsNullOrWhiteSpace(art) ? "" : art!;
    }

    /// <summary>A bust's picture by its GameObject name: the pack's, or the
    /// game's that comes with ModForge. Null for no bust by that name. Set once
    /// by the MainViewModel.</summary>
    public static Func<string, string?>? BustArtLookup;

    /// <summary>The bust a character enters in, by the character's key. Set once by the MainViewModel.</summary>
    public static Func<string, string?>? CharacterBustLookup;

    /// <summary>The picture of a GameObject of a level, by level token and
    /// target path. Null for none, or one without art. Set once by the
    /// MainViewModel.</summary>
    public static Func<string, string, string?>? ObjectArtLookup;

    /// <summary>The pose of an NPC placed in a level, by level token and the
    /// NPC's name there (or its path). Set once by the MainViewModel.</summary>
    public static Func<string, string, string?>? NpcArtLookup;

    /// <summary>One layer of a whole level, by place token and layer
    /// (<see cref="LayerBase"/> / <see cref="LayerSecondary"/>). Set once by
    /// the MainViewModel.</summary>
    public static Func<string, string, string?>? PlaceArtLookup;

    /// <summary>
    /// The picture of a bust, GameObject, NPC or place this row targets, as it
    /// looks before the row runs: pack-relative, or a full path to art that
    /// comes with ModForge. "" when there is none to show.
    /// <para/>
    /// "Before" is as the pack sets it up. Something that ran earlier may have
    /// changed it since, which only the running game knows.
    /// </summary>
    public string PreviewArt
        => Previews
            // A whole level is only offered to the sprite swap.
            ? ArtOf(Category, Target, OverlayLevel, PlaceLayer, Model.Type == NodeActionTypes.SetSprite)
            // Animate (2.0.0), which has a Target row of its own.
            : IsGoCategoryFamily ? ArtOf(GoCategory, GoTarget, GoOverlayLevel, LayerBase, placesToo: true)
            : "";

    public bool ShowsArtPreview => PreviewArt.Length > 0;

    public bool ShowsScenePreview => PreviewScene != null;

    /// <summary>Whether the row shows a preview at all. Until it does, the
    /// preview's controls are not even built: every action row has the slot,
    /// and most never show anything.</summary>
    public bool ShowsAnyPreview => ShowsScenePreview || ShowsArtPreview;

    /// <summary>The picture a sprite swap puts in, "" when this row is not one
    /// or has none yet (or names a <c>$variable</c>).</summary>
    private string SwapSprite
        => Model.Type == NodeActionTypes.SetSprite
           && Model.Params.TryGetValue("sprite", out var s) && Fixed(s ?? "") ? s!.Trim() : "";

    /// <summary>Whether the "after" half shows: a sprite swap, with a sprite
    /// chosen, aimed at something previewed.</summary>
    public bool ShowsSwap => SwapSprite.Length > 0 && (ShowsScenePreview || ShowsArtPreview);

    /// <summary>The scene's art after the swap, "" unless that is shown.</summary>
    public string SceneAfterSprite => ShowsSwap && ShowsScenePreview ? SwapSprite : "";

    /// <summary>The picture after the swap for a bust, GameObject or place,
    /// "" unless that is shown.</summary>
    public string ArtAfterSprite => ShowsSwap && ShowsArtPreview ? SwapSprite : "";

    public bool ShowsSceneAfter => SceneAfterSprite.Length > 0;
    public bool ShowsArtAfter => ArtAfterSprite.Length > 0;

    /// <summary>How big each preview is: a pair side by side shares the width
    /// one alone has.</summary>
    public double PreviewBoxSize => ShowsSwap ? 128 : 160;

    /// <summary>Tell the previews their inputs moved.</summary>
    private void NotifyPreview()
    {
        OnPropertyChanged(nameof(PreviewScene));
        OnPropertyChanged(nameof(ShowsScenePreview));
        OnPropertyChanged(nameof(PreviewArt));
        OnPropertyChanged(nameof(ShowsArtPreview));
        OnPropertyChanged(nameof(ShowsAnyPreview));
        OnPropertyChanged(nameof(ShowsSwap));
        OnPropertyChanged(nameof(SceneAfterSprite));
        OnPropertyChanged(nameof(ArtAfterSprite));
        OnPropertyChanged(nameof(ShowsSceneAfter));
        OnPropertyChanged(nameof(ShowsArtAfter));
        OnPropertyChanged(nameof(PreviewBoxSize));
    }

    /// <summary>The action type shown in the row's Type combo. Maps any stray
    /// ActivateScene onto the unified SetGameObjectActive entry.</summary>
    public string DisplayType
    {
        get => Model.Type == NodeActionTypes.ActivateScene ? NodeActionTypes.SetGameObjectActive
             : IsVariableFamily ? VariableFamilyType
             : Family?.Id ?? Model.Type;
        set
        {
            if (value == DisplayType) return;
            if (value == NodeActionTypes.SetGameObjectActive ||
                value == NodeActionTypes.SetSprite) EnterCategoryFamily(value);
            else if (value == VariableFamilyType) SetVarOperation("Set");            // enter Variable family
            else if (TypeFamilies.Named(TypeFamilies.Actions, value) is { } family)
                Type = family.Members[0];                                            // a family (Lists): its first
            else Type = value;                                                       // leaving to a schema-driven type
        }
    }

    /// <summary>The family this row's type is one of (Lists, 2.0.0), or none: see <see cref="TypeFamilies"/>.</summary>
    public TypeFamilies.Family? Family => TypeFamilies.Of(TypeFamilies.Actions, Model.Type);
    public bool IsInFamily => Family != null;
    /// <summary>What the row's second list offers: the family's types.</summary>
    public IReadOnlyList<string> FamilyMembers => Family?.Members ?? Array.Empty<string>();
    public string FamilyLabel => Family is { } f ? Loc.T(f.Label) : "";

    /// <summary>Which of its family the row is: the stored type itself.</summary>
    public string FamilyMember
    {
        get => Family != null ? Model.Type : "";
        set { if (Family is { } f && value != Model.Type && f.Members.Contains(value)) Type = value; }
    }

    /// <summary>
    /// Switch to one of the two actions that use the shared category row, keeping
    /// the category already chosen (Direct Path for a row arriving from outside
    /// the family). Sets the type FIRST so <see cref="SetCategory"/> preserves it,
    /// then rebuilds the schema rows — swapping between these two changes which
    /// extra fields the row needs (SetSprite adds Sprite + Mask), and
    /// <see cref="SetCategory"/> writes <c>Model.Type</c> directly, bypassing the
    /// Type setter that would otherwise do it.
    /// </summary>
    private void EnterCategoryFamily(string actionType)
    {
        Model.Type = actionType;
        // Category reads the 'kind' param and falls back to Direct Path, so this
        // keeps an existing choice and defaults a row arriving from outside the
        // family. Coerced when the new action doesn't offer it — switching a
        // Places sprite-swap to Set-Active would otherwise leave the dropdown
        // blank on a value that isn't in its list.
        var category = Category;
        if (!System.Linq.Enumerable.Contains(Categories, category)) category = CatPath;
        SetCategory(category);
        RebuildParamRows();
        OnPropertyChanged(nameof(Categories));
    }

    // ── Unified "Variable" presentation ─────────────────────────────────
    //
    // SetVariable + IncrementVariable collapse into ONE "Variable" entry in the
    // picker. The row shows Source (Pack/Vanilla) + Operation (Set/Increment) +
    // Name + Value/Delta. Source is the canonical 'source' param ("vanilla", or
    // absent for the pack default); the operation stays encoded in Model.Type.

    /// <summary>Pseudo type-id shown in the picker for the Variable family.</summary>
    public const string VariableFamilyType = "Variable";

    public static IReadOnlyList<string> VariableSources { get; } = new[] { "Pack", "Vanilla" };
    // English on purpose: values the code compares; the list shows them through choice.variableOperation.
    public const string OpRandomFromList = "Random from list";
    public const string OpCountList = "List count";   // English on purpose: as above.
    public const string OpMultiply = "Multiply";
    public const string OpRandomNumber = "Random number";   // English on purpose: as above.
    public const string OpLimit = "Keep within";   // English on purpose: as above.
    public const string OpAddText = "Add text";   // English on purpose: as above.
    public static IReadOnlyList<string> VariableOperations { get; } = new[]
    {
        "Set", "Increment", OpMultiply, OpRandomNumber, OpLimit, OpAddText, OpRandomFromList, OpCountList,
    };

    /// <summary>The four changes of <see cref="Shared.VarChange"/> by what the picker calls them.</summary>
    private static readonly Dictionary<string, string> _changes = new(StringComparer.OrdinalIgnoreCase)
    {
        [OpMultiply] = Shared.VarChange.Multiply,
        [OpRandomNumber] = Shared.VarChange.RandomNumber,
        [OpLimit] = Shared.VarChange.Limit,
        [OpAddText] = Shared.VarChange.AddText,
    };

    /// <summary>True for SetVariable / IncrementVariable / PickRandomFromList / CountList.</summary>
    public bool IsVariableFamily =>
        Model.Type == NodeActionTypes.SetVariable ||
        Model.Type == NodeActionTypes.IncrementVariable ||
        Model.Type == NodeActionTypes.ChangeVariable ||
        Model.Type == NodeActionTypes.PickRandomFromList ||
        Model.Type == NodeActionTypes.CountList;

    /// <summary>Switch the action into the Variable family for the given operation, keeping name.</summary>
    private static string ChangeName(string change)
        => _changes.FirstOrDefault(c => c.Value == change).Key ?? OpMultiply;

    private void SetVarOperation(string operation)
    {
        if (string.Equals(operation, "Increment", StringComparison.OrdinalIgnoreCase))
            Model.Type = NodeActionTypes.IncrementVariable;
        else if (_changes.TryGetValue(operation ?? "", out var change))
        {
            Model.Type = NodeActionTypes.ChangeVariable;
            Model.Params[Shared.VarChange.OperationParam] = change;
        }
        else if (string.Equals(operation, OpRandomFromList, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(operation, OpCountList, StringComparison.OrdinalIgnoreCase))
        {
            Model.Type = string.Equals(operation, OpCountList, StringComparison.OrdinalIgnoreCase)
                ? NodeActionTypes.CountList : NodeActionTypes.PickRandomFromList;
            // List-source operations have no Pack/Vanilla source, scalar value or delta.
            Model.Params.Remove("source");
            Model.Params.Remove("value");
            Model.Params.Remove("delta");
        }
        else
            Model.Type = NodeActionTypes.SetVariable;

        // Leaving the list-source operations drops their source-list param.
        if (Model.Type != NodeActionTypes.PickRandomFromList &&
            Model.Type != NodeActionTypes.CountList)
            Model.Params.Remove("fromList");
        // What the new operation does not read is put aside, and back when it is picked again.
        SetAsideLeftOver();
        if (!VarTakesRange && Model.Params.Remove(Shared.VarChange.ToParam, out var end)) _setAside[Shared.VarChange.ToParam] = end;

        OnPropertyChanged(nameof(Type));
        OnPropertyChanged(nameof(DisplayType));
        OnPropertyChanged(nameof(IsVariableFamily));
        OnPropertyChanged(nameof(VarOperation));
        OnPropertyChanged(nameof(IsIncrement));
        OnPropertyChanged(nameof(IsRandomFromList));
        OnPropertyChanged(nameof(VarFromList));
        OnPropertyChanged(nameof(VarSource));
        OnPropertyChanged(nameof(IsVanillaSource));
        OnPropertyChanged(nameof(Display));
        NotifyVariableChange();
        RefreshVariableKind();
        RebuildParamRows();
    }

    /// <summary>What the value row shows for the operation picked (2.0.0).</summary>
    private void NotifyVariableChange()
    {
        OnPropertyChanged(nameof(VarTakesRange));
        OnPropertyChanged(nameof(VarValue));
        OnPropertyChanged(nameof(VarValueTo));
        OnPropertyChanged(nameof(VarValueLabel));
        OnPropertyChanged(nameof(ValueNamesAVariable));
    }

    /// <summary>A random number and keeping within limits take a lowest and a highest.</summary>
    public bool VarTakesRange => Model.Type == NodeActionTypes.ChangeVariable
                                 && Shared.VarChange.TakesRange(GetParam(Shared.VarChange.OperationParam));

    /// <summary>The highest of a range.</summary>
    public string VarValueTo
    {
        get => GetParam(Shared.VarChange.ToParam);
        set
        {
            if (!VarTakesRange) return;   // a hidden box writes nothing
            SetParam(Shared.VarChange.ToParam, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ValueNamesAVariable));
        }
    }

    /// <summary>What the value is called under each operation: a sentence with the operation above it.</summary>
    public string VarValueLabel => VarOperation switch
    {
        "Increment" => Loc.T("action.delta"),
        OpMultiply => Loc.T("action.variable.factor"),
        OpRandomNumber or OpLimit => Loc.T("action.variable.between"),
        OpAddText => Loc.T("action.variable.textToAdd"),
        _ => Loc.T("action.value"),
    };

    /// <summary>Set / Increment / Random-from-list / List-count, mapped to/from the underlying type.</summary>
    public string VarOperation
    {
        get => Model.Type == NodeActionTypes.IncrementVariable ? "Increment"
             : Model.Type == NodeActionTypes.PickRandomFromList ? OpRandomFromList
             : Model.Type == NodeActionTypes.CountList ? OpCountList
             : Model.Type == NodeActionTypes.ChangeVariable ? ChangeName(GetParam(Shared.VarChange.OperationParam))
             : "Set";
        set { if (value != VarOperation) SetVarOperation(value); }
    }

    /// <summary>True for IncrementVariable — shows the Delta box instead of Value.</summary>
    public bool IsIncrement => Model.Type == NodeActionTypes.IncrementVariable;

    /// <summary>True for the Random-from-list / List-count operations — they show a
    /// "From list" picker instead of Value/Delta/Source, and their result (a picked
    /// element / the entry count) lands in the <see cref="VarName"/> target.</summary>
    public bool IsRandomFromList =>
        Model.Type == NodeActionTypes.PickRandomFromList ||
        Model.Type == NodeActionTypes.CountList;

    /// <summary>Source the Random-from-list operation draws from: a List variable
    /// name or a comma-separated literal. Stored in the <c>fromList</c> param so it
    /// never collides with the Pack/Vanilla <c>source</c> toggle.</summary>
    public string VarFromList { get => GetParam("fromList"); set { SetParam("fromList", value); OnPropertyChanged(); } }

    /// <summary>True only for the random PICK — <see cref="IsRandomFromList"/> also
    /// covers List count, which has no candidate set to filter and nothing to fall
    /// back to. Gates the Excluding / If-none-left rows.</summary>
    public bool IsPickRandomOnly => Model.Type == NodeActionTypes.PickRandomFromList;

    /// <summary>Entries removed from <see cref="VarFromList"/> before the pick —
    /// usually <c>$SomeOccupiedList</c>. Empty means no filtering.</summary>
    public string VarExcluding { get => GetParam("excluding"); set { SetParam("excluding", value); OnPropertyChanged(); } }

    /// <summary>Written to the target when nothing survives the exclusion. Empty
    /// clears the target, which is the original behaviour.</summary>
    public string VarFallback
    {
        get => GetParam("fallback");
        set
        {
            SetParam("fallback", value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ValueNamesAVariable));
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
            // The side decides which catalogue answers, so the note and the
            // value editor follow it: the same word can be a flag in the pack
            // and a number in the game.
            RefreshVariableKind();
        }
    }

    public bool IsVanillaSource => string.Equals(GetParam("source"), "vanilla", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Which store a <c>$name</c> in the VALUE reads from, stored in the
    /// 'valueSource' param.
    /// <para/>
    /// <see cref="VarSource"/> says where the value is WRITTEN; this says where
    /// a value read INTO it comes from. They are independent, and the game's own
    /// steps use both at once — "Set Core[Cash] = Core[Cash] − Core_2[frankmoneyrequest]"
    /// reads two vanilla globals and writes a third.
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
        }
    }

    /// <summary>True when the value reads a vanilla global.</summary>
    public bool IsVanillaValueSource
        => string.Equals(GetParam("valueSource"), "vanilla", StringComparison.OrdinalIgnoreCase);

    // ── A step the game does and this editor does not ────────────────

    /// <summary>
    /// True for a Game Creator step kept as-is because nothing here expresses
    /// it. The row shows what it is and what it does, read-only, and can be
    /// deleted like any other.
    /// </summary>
    public bool IsVanillaStep => Model.Type == NodeActionTypes.VanillaStep;

    /// <summary>The game's own one-line description of the step.</summary>
    public string VanillaTitle
    {
        get
        {
            string title = GetParam("title");
            return string.IsNullOrEmpty(title) ? VanillaTypeName : title;
        }
    }

    /// <summary>Game Creator's type name, with its prefix dropped —
    /// "Quests Activate" rather than "InstructionQuestsActivate".</summary>
    public string VanillaTypeName
    {
        get
        {
            string raw = GetParam("vanilla");
            if (string.IsNullOrEmpty(raw)) return Loc.T("action.unknownStep");
            if (raw.StartsWith("Instruction", StringComparison.Ordinal))
                raw = raw.Substring("Instruction".Length);
            return Spaced(raw);
        }
    }

    /// <summary>
    /// The step's parameters, flattened to name/value lines for display.
    /// <para/>
    /// Flattened rather than shown as JSON because the shapes are Game
    /// Creator's, not ours, and nesting them in the row would bury the one
    /// thing an author is looking for — which object, which quest, which value.
    /// </summary>
    public IReadOnlyList<VanillaDetail> VanillaDetails
    {
        get
        {
            var rows = new List<VanillaDetail>();
            string raw = GetParam("details");
            if (string.IsNullOrEmpty(raw)) return rows;

            try
            {
                Flatten(Newtonsoft.Json.Linq.JToken.Parse(raw), "", rows);
            }
            catch (Newtonsoft.Json.JsonException)
            {
                rows.Add(new VanillaDetail("details", raw));
            }
            return rows;
        }
    }

    /// <summary>One line of a vanilla step's parameters.</summary>
    public sealed record VanillaDetail(string Name, string Value);

    /// <summary>"QuestsTaskComplete" -> "Quests Task Complete".</summary>
    private static string Spaced(string name)
    {
        var built = new System.Text.StringBuilder(name.Length + 8);
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                built.Append(' ');
            built.Append(name[i]);
        }
        return built.ToString();
    }

    /// <summary>
    /// Game Creator's nested shapes as flat lines.
    /// <para/>
    /// The catalog has already read the chains down to what they say, so a
    /// value is a literal, a named object or a variable. Those three are worth
    /// a line each; the wrappers around them are not.
    /// </summary>
    private static void Flatten(Newtonsoft.Json.Linq.JToken token, string path,
                                List<VanillaDetail> into)
    {
        if (into.Count >= 12) return;          // a row, not a document

        if (token is Newtonsoft.Json.Linq.JObject holder)
        {
            string? kind = (string?)holder["kind"];
            if (kind == "value" && holder["value"] != null)
            {
                into.Add(new VanillaDetail(Label(path), holder["value"]!.ToString()));
                return;
            }
            if (kind == "object")
            {
                into.Add(new VanillaDetail(Label(path),
                    (string?)holder["path"] ?? (string?)holder["name"] ?? Loc.T("common.none")));
                return;
            }
            if (kind == "none")
            {
                into.Add(new VanillaDetail(Label(path), Loc.T("common.none")));
                return;
            }
            if (kind == "variable" && holder["variable"] is Newtonsoft.Json.Linq.JObject v)
            {
                string list = (string?)v["list"] ?? "";
                string name = (string?)v["name"] ?? (string?)v["pick"] ?? "";
                into.Add(new VanillaDetail(Label(path),
                    list.Length > 0 ? list + "[" + name + "]" : name));
                return;
            }

            foreach (var pair in holder)
            {
                if (pair.Key.StartsWith("$", StringComparison.Ordinal)) continue;
                Flatten(pair.Value!, path.Length == 0 ? pair.Key : path + "." + pair.Key, into);
            }
            return;
        }

        if (token is Newtonsoft.Json.Linq.JArray items)
        {
            into.Add(new VanillaDetail(Label(path), items.Count + " item(s)"));
            return;
        }

        into.Add(new VanillaDetail(Label(path), token.ToString()));
    }

    /// <summary>"m_GameObject" -> "Game Object"; a nested path keeps its
    /// last part, which is the one that names anything.</summary>
    private static string Label(string path)
    {
        if (string.IsNullOrEmpty(path)) return "value";
        int dot = path.LastIndexOf('.');
        string last = dot < 0 ? path : path.Substring(dot + 1);
        if (last.StartsWith("m_", StringComparison.Ordinal)) last = last.Substring(2);
        return Spaced(last);
    }

    public string VarName
    {
        get => GetParam("name");
        set
        {
            SetParam("name", value);
            OnPropertyChanged();
            // Picking a different variable can change which editor belongs in
            // the value cell, so the row has to be told to re-evaluate.
            RefreshVariableKind();
        }
    }

    /// <summary>Everything that follows from which variable this row names.
    /// Called when the name changes AND when the side it reads from does:
    /// the same word can be a flag in the pack and a number in the game.</summary>
    private void RefreshVariableKind()
    {
        OnPropertyChanged(nameof(VarKind));
        OnPropertyChanged(nameof(VarKindNote));
        OnPropertyChanged(nameof(VarValueIsBool));
        OnPropertyChanged(nameof(VarValueIsText));
        OnPropertyChanged(nameof(VarValueBool));
    }

    // ── Bool variables get True / False, not a text field ───────────────
    //
    // "true" and "false" are the only two values a Bool accepts, and typing
    // them by hand is the step in this editor most likely to go wrong: True,
    // TRUE, 1 and yes all look reasonable and none of them match, because the
    // runtime compares the stored string. A pair of buttons cannot be spelled
    // wrong - the same pair the condition row has.
    //
    // Resolved through a hook rather than a reference to the pack: an action
    // row is constructed from a NodeActionDef alone and has no route to the
    // variable catalog. MainViewModel installs the lookup at startup.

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

    /// <summary>True when the named variable is a yes/no and this operation
    /// writes a value to it.</summary>
    public bool VarValueIsBool =>
        !IsIncrement && !IsRandomFromList && Model.Type != NodeActionTypes.ChangeVariable
        && VarKind == SMSModForge.Model.VariableKind.YesNo;

    /// <summary>The complement, for the text box that would otherwise show
    /// alongside it.</summary>
    public bool VarValueIsText => !VarValueIsBool;

    /// <summary>
    /// The value as the True / False pair.
    /// <para/>
    /// Anything that is not exactly "true" reads as false, matching the
    /// runtime's own comparison, and writing always produces the lower-case
    /// spelling the runtime looks for.
    /// </summary>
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

            // Same as the condition side: the True/False radios read this
            // through VarValueBool, and a write nobody tells them about leaves
            // the pair showing the old answer.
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
    /// <remarks>The fallback counts too: it takes a <c>$name</c> on the same
    /// terms, and is read from the same store.</remarks>
    public bool ValueNamesAVariable
        => (VarValue ?? "").Contains('$') || (VarFallback ?? "").Contains('$') || VarValueTo.Contains('$');
    public string VarDelta { get => GetParam("delta"); set { SetParam("delta", value); OnPropertyChanged(); } }

    /// <summary>
    /// Set-Active category, stored in the canonical <c>kind</c> param.
    /// <para/>
    /// HIDDEN ROWS WRITE NOTHING. An action's row holds the boxes of every
    /// kind of action, collapsed but alive, and two of them edit the same
    /// params: the Set-Active Category/Target/Level here and the Fade/Move/
    /// Spin ones (<see cref="GoCategory"/>, <see cref="GoTarget"/>,
    /// <see cref="GoOverlayLevel"/>). A collapsed box whose list did not hold
    /// the value wrote an empty one back, and the Level an author had chosen
    /// was gone - found running the window tests under an EX theme (1.8.0),
    /// whose templates settle in another order. So each of these setters takes
    /// a value only from a row the action shows.
    /// </summary>
    public string Category
    {
        get => Model.Params.TryGetValue("kind", out var k) && !string.IsNullOrEmpty(k) ? NormalizeCategory(k) : CatPath;
        set { if (IsSetActiveFamily && value != Category) SetCategory(value); }
    }

    /// <summary>Unified target — a scene key (Scene category) or a GameObject
    /// name / hierarchy path (everything else). Canonical <c>target</c> param.</summary>
    public string Target
    {
        get => Model.Params.TryGetValue("target", out var t) ? t : "";
        set
        {
            if (!IsSetActiveFamily) return;   // hidden rows write nothing: see Category
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("target");
            else Model.Params["target"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            NotifyPreview();
        }
    }

    // ── What the switch does ─────────────────────────────────────
    //
    // Three states in one param. On and Off are the booleans the field always
    // held; Flip is the thing a boolean cannot say — "whatever it is now, make
    // it the other one" — which is a light switch rather than a light setting.
    // Stored in the same 'active' param so nothing about the manifest changes
    // shape, and anything that is not "toggle" still parses as a bool.

    public const string SwitchOn = "Activate";
    public const string SwitchOff = "Deactivate";
    public const string SwitchFlip = "Toggle";

    public static IReadOnlyList<string> SwitchModes { get; } =
        new[] { SwitchOn, SwitchOff, SwitchFlip };

    /// <summary>The stored value: <c>true</c>, <c>false</c> or <c>toggle</c>.</summary>
    public string SwitchMode
    {
        get
        {
            if (!Model.Params.TryGetValue("active", out var v) || string.IsNullOrEmpty(v))
                return SwitchOn;   // absent has always meant on
            if (string.Equals(v, "toggle", StringComparison.OrdinalIgnoreCase)) return SwitchFlip;
            return bool.TryParse(v, out var b) && !b ? SwitchOff : SwitchOn;
        }
        set
        {
            Model.Params["active"] = value == SwitchFlip ? "toggle"
                                   : value == SwitchOff ? "false" : "true";
            OnPropertyChanged();
            OnPropertyChanged(nameof(Active));
            OnPropertyChanged(nameof(SwitchHelp));
            OnPropertyChanged(nameof(Display));
        }
    }

    /// <summary>A line under the picker saying what the chosen state does. Flip
    /// is the one that needs explaining, and explaining it once beside the
    /// control beats a tooltip nobody opens.</summary>
    public string SwitchHelp => SwitchMode switch
    {
        SwitchOff => Loc.T("action.switch.off.help"),
        SwitchFlip => Loc.T("action.switch.flip.help"),
        _ => Loc.T("action.switch.on.help"),
    };

    /// <summary>The old boolean view of the same param, kept because the
    /// Display summary and existing bindings read it. Flip reports as true,
    /// which is the closest a boolean gets to a state it cannot represent.</summary>
    public bool Active
    {
        get => SwitchMode != SwitchOff;
        set { SwitchMode = value ? SwitchOn : SwitchOff; }
    }

    /// <summary>
    /// Level Overlay category only: which level the overlay lives in, as a level
    /// token (canonical <c>overlayLevel</c> param). Set this to the level you're
    /// transitioning <em>into</em> so the runtime resolves the overlay inside
    /// that level rather than a same-named GameObject left active in the previous
    /// one. Empty = resolve the overlay globally (the legacy behaviour).
    /// </summary>
    public string OverlayLevel
    {
        get => Model.Params.TryGetValue("overlayLevel", out var l) ? l : "";
        set
        {
            if (!IsSetActiveFamily) return;   // hidden rows write nothing: see Category
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("overlayLevel");
            else Model.Params["overlayLevel"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OverlayOptions)); OnPropertyChanged(nameof(OverlayOptionsGrouped));
            OnPropertyChanged(nameof(NpcOptions)); OnPropertyChanged(nameof(NpcOptionsGrouped));
            OnPropertyChanged(nameof(IsOverlayTargetEnabled));
            NotifyPreview();
        }
    }

    /// <summary>Whether the Level field shows: a category looked up inside
    /// one level.</summary>
    public bool ShowsOverlayLevel => IsLevelScoped(Category);

    /// <summary>Levels offered in the Set-Active row's Level dropdown — only
    /// ones that actually carry GameObjects (pack places + vanilla
    /// extensions). Same provider as the Fade/Move/Spin family.</summary>
    public IEnumerable<NavigatorTargetOption> OverlayLevelOptions =>
        (Category == CatNpcs ? NpcLevelProvider : OverlayLevelProvider)?.Invoke()
        ?? Array.Empty<NavigatorTargetOption>();

    /// <summary><see cref="OverlayLevelOptions"/>: the pack's places, and the
    /// game's levels it extends.</summary>
    public System.ComponentModel.ICollectionView OverlayLevelOptionsGrouped
        => OptionGroups.Levels(OverlayLevelOptions.ToList());

    /// <summary>Target combo enable gate for the Set-Active row: the Extra
    /// GameObjects target list is level-scoped, so it's disabled until a
    /// Level is chosen. Other categories always enabled.</summary>
    public bool IsOverlayTargetEnabled =>
        !IsLevelScoped(Category) || !string.IsNullOrEmpty(OverlayLevel);

    /// <summary>
    /// Resolves a level token to its overlay GameObject names (empty token →
    /// every overlay in the pack). Set once by the MainViewModel so a Level
    /// Overlay row can list the overlays of the level chosen in
    /// <see cref="OverlayLevel"/> — "pick the level first, the overlay second".
    /// </summary>
    public static Func<string, IEnumerable<string>>? OverlayProvider;

    /// <summary>
    /// Strict variant of <see cref="OverlayProvider"/>: exactly the given
    /// level's overlay names, empty for an empty/unknown token — no
    /// whole-pack fallback. Backs the Set-Active GameObjects target,
    /// which is disabled until a level is chosen, so it must never offer
    /// names that can't resolve inside the chosen level.
    /// </summary>
    public static Func<string, IEnumerable<string>>? StrictOverlayProvider;

    /// <summary>Level tokens that actually carry GameObjects — feeds
    /// the Set-Active row's level dropdown. Set once by the MainViewModel.</summary>
    public static Func<IEnumerable<NavigatorTargetOption>>? OverlayLevelProvider;

    /// <summary>Level tokens with NPCs placed in them - the NPCs category's
    /// level list. Set once by the MainViewModel.</summary>
    public static Func<IEnumerable<NavigatorTargetOption>>? NpcLevelProvider;

    /// <summary>
    /// The NPCs placed in a level, by the name the game gives each one's
    /// GameObject - the placement's name, or the NPC's key when it has none.
    /// A name used twice in the level is listed by its path instead, so each
    /// entry finds exactly one. Set once by the MainViewModel.
    /// </summary>
    public static Func<string, IEnumerable<string>>? NpcProvider;

    /// <summary>Which of a level's GameObject paths are the game's own, for
    /// the headings of the GameObjects list. Set once by the MainViewModel.</summary>
    public static Func<string, ICollection<string>>? GamesOverlayProvider;

    /// <summary>Which of a level's NPC entries are the game's own NPCs rather
    /// than ones the pack placed. Set once by the MainViewModel.</summary>
    public static Func<string, ICollection<string>>? GamesNpcProvider;

    /// <summary>A level's objects or NPCs under whose each is.</summary>
    internal static System.ComponentModel.ICollectionView ByOrigin(
        IEnumerable<string> items, string level, Func<string, ICollection<string>>? games)
        => OptionGroups.ByOrigin(items.ToList(),
               string.IsNullOrEmpty(level) || games == null ? new HashSet<string>() : games(level));

    /// <summary>
    /// The selected node's inferred level — the overlay-list fallback when an
    /// action's <see cref="OverlayLevel"/> isn't set yet. Maintained by the
    /// MainViewModel on each selected-node change.
    /// </summary>
    public static string InferredOverlayLevel = "";

    /// <summary>Overlay names for the Set-Active GameObjects target
    /// dropdown — STRICTLY the chosen <see cref="OverlayLevel"/>'s (the combo
    /// is disabled until one is picked, see <see cref="IsOverlayTargetEnabled"/>,
    /// so no inferred-level or whole-pack fallback applies here).</summary>
    public IEnumerable<string> OverlayOptions =>
        string.IsNullOrEmpty(OverlayLevel)
            ? Array.Empty<string>()
            : StrictOverlayProvider?.Invoke(OverlayLevel) ?? Array.Empty<string>();

    /// <summary><see cref="OverlayOptions"/> under whose each object is.</summary>
    public System.ComponentModel.ICollectionView OverlayOptionsGrouped
        => ByOrigin(OverlayOptions, OverlayLevel, GamesOverlayProvider);

    /// <summary>The NPCs of the chosen level, for the NPCs category's list.</summary>
    public IEnumerable<string> NpcOptions =>
        string.IsNullOrEmpty(OverlayLevel)
            ? Array.Empty<string>()
            : NpcProvider?.Invoke(OverlayLevel) ?? Array.Empty<string>();

    /// <summary><see cref="NpcOptions"/>: the pack's placed NPCs, and the game's.</summary>
    public System.ComponentModel.ICollectionView NpcOptionsGrouped
        => ByOrigin(NpcOptions, OverlayLevel, GamesNpcProvider);

    // ── Category + Target for GameObject-targeting actions ────────────────
    //
    // Animate has a Category + Target (+ Level for overlays) row — the same
    // idea as Set-Active, but keeping its own params (the animation and what
    // it takes). 'kind' + 'target' + 'overlayLevel' are canonical; an action
    // with only 'path'/'target' and no 'kind' still resolves (Direct Path
    // tolerates a level token at runtime).

    public bool IsGoCategoryFamily => Model.Type == NodeActionTypes.Animate;

    public static IReadOnlyList<string> GoCategories { get; } =
        new[] { CatCharacter, CatBust, CatOverlay, CatNpcs, CatPlaces, CatScene, CatUi, CatPath };

    public string GoCategory
    {
        get => Model.Params.TryGetValue("kind", out var k) && !string.IsNullOrEmpty(k) ? NormalizeCategory(k) : CatPath;
        set
        {
            if (!IsGoCategoryFamily) return;   // hidden rows write nothing: see Category
            if (value == GoCategory) return;
            if (value == CatPath) Model.Params.Remove("kind"); else Model.Params["kind"] = value;
            if (!IsLevelScoped(value)) Model.Params.Remove("overlayLevel");
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsGoOverlayCategory));
            OnPropertyChanged(nameof(IsGoLevelScoped));
            OnPropertyChanged(nameof(GoNpcOptions)); OnPropertyChanged(nameof(GoNpcOptionsGrouped));
            OnPropertyChanged(nameof(GoOverlayOptions)); OnPropertyChanged(nameof(GoOverlayOptionsGrouped));
            OnPropertyChanged(nameof(GoOverlayLevelOptions)); OnPropertyChanged(nameof(GoOverlayLevelOptionsGrouped));
            OnPropertyChanged(nameof(IsGoOverlayTargetEnabled));
            OnPropertyChanged(nameof(Display));
            NotifyPreview();
        }
    }
    public bool IsGoOverlayCategory => GoCategory == CatOverlay;

    /// <summary>Whether this row's Level field shows.</summary>
    public bool IsGoLevelScoped => IsLevelScoped(GoCategory);

    /// <summary>Canonical target; falls back to the 'path' a fade once had, for display.</summary>
    public string GoTarget
    {
        get => Model.Params.TryGetValue("target", out var t) ? t
             : Model.Params.TryGetValue("path", out var p) ? p : "";
        set
        {
            if (!IsGoCategoryFamily) return;   // hidden rows write nothing: see Category
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("target");
            else Model.Params["target"] = value;
            Model.Params.Remove("path");   // migrate off the legacy key on first edit
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            NotifyPreview();
        }
    }

    public string GoOverlayLevel
    {
        get => Model.Params.TryGetValue("overlayLevel", out var l) ? l : "";
        set
        {
            if (!IsGoCategoryFamily) return;   // hidden rows write nothing: see Category
            if (string.IsNullOrEmpty(value)) Model.Params.Remove("overlayLevel");
            else Model.Params["overlayLevel"] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GoOverlayOptions)); OnPropertyChanged(nameof(GoOverlayOptionsGrouped));
            OnPropertyChanged(nameof(GoNpcOptions)); OnPropertyChanged(nameof(GoNpcOptionsGrouped));
            OnPropertyChanged(nameof(IsGoOverlayTargetEnabled));
            OnPropertyChanged(nameof(Display));
            NotifyPreview();
        }
    }

    /// <summary>Overlay names for the GameObjects target dropdown —
    /// STRICTLY the chosen level's (no whole-pack fallback; the combo is
    /// disabled until a level is picked, see <see cref="IsGoOverlayTargetEnabled"/>).</summary>
    public IEnumerable<string> GoOverlayOptions =>
        string.IsNullOrEmpty(GoOverlayLevel)
            ? Array.Empty<string>()
            : StrictOverlayProvider?.Invoke(GoOverlayLevel) ?? Array.Empty<string>();

    public System.ComponentModel.ICollectionView GoOverlayOptionsGrouped
        => ByOrigin(GoOverlayOptions, GoOverlayLevel, GamesOverlayProvider);

    /// <summary>Levels offered in the Set-Active row's level dropdown — only
    /// ones that actually carry GameObjects.</summary>
    public IEnumerable<NavigatorTargetOption> GoOverlayLevelOptions =>
        (GoCategory == CatNpcs ? NpcLevelProvider : OverlayLevelProvider)?.Invoke()
        ?? Array.Empty<NavigatorTargetOption>();

    public System.ComponentModel.ICollectionView GoOverlayLevelOptionsGrouped
        => OptionGroups.Levels(GoOverlayLevelOptions.ToList());

    /// <summary>The NPCs of this row's chosen level.</summary>
    public IEnumerable<string> GoNpcOptions =>
        string.IsNullOrEmpty(GoOverlayLevel)
            ? Array.Empty<string>()
            : NpcProvider?.Invoke(GoOverlayLevel) ?? Array.Empty<string>();

    public System.ComponentModel.ICollectionView GoNpcOptionsGrouped
        => ByOrigin(GoNpcOptions, GoOverlayLevel, GamesNpcProvider);

    /// <summary>The target combo is a dead end for the GameObjects
    /// category until a level is chosen (targets are level-scoped), so it's
    /// disabled then. Every other category keeps it enabled.</summary>
    public bool IsGoOverlayTargetEnabled =>
        !IsGoLevelScoped || !string.IsNullOrEmpty(GoOverlayLevel);

    /// <summary>Switch the action into the unified Set-Active form for
    /// <paramref name="category"/>, keeping the existing target and clearing any
    /// legacy keys.</summary>
    private void SetCategory(string category)
    {
        var carried = Target;
        // Keep the row's OWN action. Two actions share this category row —
        // SetGameObjectActive and SetSprite — and unconditionally stamping the
        // former here silently converted a sprite swap into an activation the
        // moment its category (or its type) was picked. The row then showed the
        // Active checkbox and no Sprite field, while the Type combo still read
        // "SetSprite", because the correcting notification fires mid-binding and
        // WPF discards it. Anything else (a legacy ActivateScene) still
        // normalises to the unified action.
        if (Model.Type != NodeActionTypes.SetSprite)
            Model.Type = NodeActionTypes.SetGameObjectActive;
        Model.Params["kind"] = category;
        if (string.IsNullOrEmpty(carried)) Model.Params.Remove("target");
        else Model.Params["target"] = carried;
        // A sprite swap has nothing to activate — the row hides the checkbox, so
        // carrying the param would only put a key in the manifest that nothing
        // reads and that shows up in every save diff.
        if (Model.Type == NodeActionTypes.SetSprite) Model.Params.Remove("active");
        else if (!Model.Params.ContainsKey("active")) Model.Params["active"] = "true";
        // Drop any legacy keys so the row never round-trips a stale encoding.
        Model.Params.Remove("path");
        Model.Params.Remove("scene");
        Model.Params.Remove("targetKind");
        // overlayLevel only means something for a category looked up in a level.
        if (!IsLevelScoped(category)) Model.Params.Remove("overlayLevel");
        // …and a layer only means something for a whole level.
        if (category != CatPlaces) Model.Params.Remove("layer");
        OnPropertyChanged(nameof(Type));
        OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(PlaceLayer));
        OnPropertyChanged(nameof(PlaceLayerShown));
        OnPropertyChanged(nameof(ShowsPlaceLayer));
        OnPropertyChanged(nameof(IsSceneCategory));
        NotifyPreview();
        OnPropertyChanged(nameof(Target));
        OnPropertyChanged(nameof(Active));
        OnPropertyChanged(nameof(OverlayLevel));
        OnPropertyChanged(nameof(OverlayOptions)); OnPropertyChanged(nameof(OverlayOptionsGrouped));
        OnPropertyChanged(nameof(NpcOptions)); OnPropertyChanged(nameof(NpcOptionsGrouped));
        OnPropertyChanged(nameof(OverlayLevelOptions)); OnPropertyChanged(nameof(OverlayLevelOptionsGrouped));
        OnPropertyChanged(nameof(ShowsOverlayLevel));
        OnPropertyChanged(nameof(IsOverlayTargetEnabled));
        OnPropertyChanged(nameof(Display));
        NotifySetActiveFamily();
    }

    /// <summary>A Multiple Actions row, drawn as a stack of them (2.0.0, Arco).</summary>
    public bool IsActionSet => Model.Type == NodeActionTypes.RunActionSet;

    private void NotifySetActiveFamily()
    {
        OnPropertyChanged(nameof(DisplayType));
        OnPropertyChanged(nameof(IsActionSet));
        OnPropertyChanged(nameof(Family));
        OnPropertyChanged(nameof(IsInFamily));
        OnPropertyChanged(nameof(FamilyMembers));
        OnPropertyChanged(nameof(FamilyLabel));
        OnPropertyChanged(nameof(FamilyMember));
        OnPropertyChanged(nameof(Categories));   // the two actions offer different ones
        OnPropertyChanged(nameof(IsSetActiveFamily));
        OnPropertyChanged(nameof(ShowsActiveToggle));
        OnPropertyChanged(nameof(IsSceneCategory));
        NotifyPreview();
        // Variable family too, so its row hides/shows the moment the Type
        // changes (otherwise Source/Operation linger until the row rebinds).
        OnPropertyChanged(nameof(IsVariableFamily));
        OnPropertyChanged(nameof(VarOperation));
        OnPropertyChanged(nameof(IsIncrement));
        OnPropertyChanged(nameof(IsRandomFromList));
        OnPropertyChanged(nameof(VarFromList));
        OnPropertyChanged(nameof(VarSource));
        OnPropertyChanged(nameof(IsVanillaSource));
        NotifyVariableChange();
        RefreshVariableKind();
        OnPropertyChanged(nameof(IsDiceFamily));
        // GameObject category/target family (Fade/Move/Spin).
        OnPropertyChanged(nameof(IsGoCategoryFamily));
        OnPropertyChanged(nameof(GoCategory));
        OnPropertyChanged(nameof(IsGoOverlayCategory));
        OnPropertyChanged(nameof(IsGoLevelScoped));
        OnPropertyChanged(nameof(GoTarget));
        OnPropertyChanged(nameof(GoOverlayLevel));
        OnPropertyChanged(nameof(GoOverlayOptions)); OnPropertyChanged(nameof(GoOverlayOptionsGrouped));
        OnPropertyChanged(nameof(GoNpcOptions)); OnPropertyChanged(nameof(GoNpcOptionsGrouped));
        OnPropertyChanged(nameof(GoOverlayLevelOptions)); OnPropertyChanged(nameof(GoOverlayLevelOptionsGrouped));
        OnPropertyChanged(nameof(IsGoOverlayTargetEnabled));
        NotifyQuestFamily();
    }

    // ── Quest ────────────────────────────────────────────────────────────
    //
    // One action for everything a pack does to a quest, with an Operation
    // picker, the way Variable is one action with Set / Increment. Which quest
    // and which task come from the shared picker, so the action and the two
    // quest conditions cannot disagree about what a quest row offers.

    /// <summary>True for the Quest action.</summary>
    public bool IsQuestFamily => Model.Type == NodeActionTypes.Quest;

    private QuestPickerViewModel? _questPicker;

    /// <summary>Source, quest and task for this row. Built on first use and
    /// kept: it holds nothing but a view of the params.</summary>
    public QuestPickerViewModel QuestPicker => _questPicker ??= new QuestPickerViewModel(
        Model.Params, () => OnPropertyChanged(nameof(Display)), offersWholeQuest: false)
    {
        ShowsTask = QuestTakesTask,
    };

    public static IReadOnlyList<string> QuestOperations => Shared.QuestVocabulary.Operations;

    /// <summary>What the action does. Absent reads as starting the quest,
    /// which is what the runtime does with it too.</summary>
    public string QuestOperation
    {
        get
        {
            string op = GetParam(Shared.QuestVocabulary.OperationParam);
            return string.IsNullOrEmpty(op) ? Shared.QuestVocabulary.Start : op;
        }
        set
        {
            if (value == QuestOperation) return;
            Model.Params[Shared.QuestVocabulary.OperationParam] = value ?? Shared.QuestVocabulary.Start;
            // A task and a number belong to the operations that take them. Left
            // behind by an operation that does not, they would be a silent
            // second meaning in the manifest and a warning nobody understands.
            if (!Shared.QuestVocabulary.TakesTask(QuestOperation)) Model.Params.Remove(Shared.QuestVocabulary.TaskParam);
            if (!Shared.QuestVocabulary.TakesValue(QuestOperation)) Model.Params.Remove(Shared.QuestVocabulary.ValueParam);
            OnPropertyChanged();
            OnPropertyChanged(nameof(QuestTakesTask));
            OnPropertyChanged(nameof(QuestTakesValue));
            OnPropertyChanged(nameof(QuestValue));
            OnPropertyChanged(nameof(QuestOperationHelp));
            OnPropertyChanged(nameof(Display));
            QuestPicker.ShowsTask = QuestTakesTask;
            QuestPicker.RaiseAll();
        }
    }

    public bool QuestTakesTask => Shared.QuestVocabulary.TakesTask(QuestOperation);
    public bool QuestTakesValue => Shared.QuestVocabulary.TakesValue(QuestOperation);

    /// <summary>The number for Set / Add. A $variable works, as it does on
    /// every other number an action takes.</summary>
    public string QuestValue
    {
        get => GetParam(Shared.QuestVocabulary.ValueParam);
        set { SetParam(Shared.QuestVocabulary.ValueParam, value); OnPropertyChanged(); }
    }

    /// <summary>One line on what the chosen operation does in the game,
    /// including the part the game does on its own.</summary>
    public string QuestOperationHelp => QuestOperation switch
    {
        Shared.QuestVocabulary.Start => Loc.T("action.quest.start.help"),
        Shared.QuestVocabulary.CompleteTask => Loc.T("action.quest.completeTask.help"),
        Shared.QuestVocabulary.FailTask => Loc.T("action.quest.failTask.help"),
        Shared.QuestVocabulary.SetCounter => Loc.T("action.quest.setCounter.help"),
        Shared.QuestVocabulary.AddToCounter => Loc.T("action.quest.addToCounter.help"),
        Shared.QuestVocabulary.Track => Loc.T("action.quest.track.help"),
        Shared.QuestVocabulary.Untrack => Loc.T("action.quest.untrack.help"),
        Shared.QuestVocabulary.Reset => Loc.T("action.quest.reset.help"),
        _ => "",
    };

    private void NotifyQuestFamily()
    {
        // What the row shows is what gets saved.
        if (IsQuestFamily && !Model.Params.ContainsKey(Shared.QuestVocabulary.OperationParam))
            Model.Params[Shared.QuestVocabulary.OperationParam] = Shared.QuestVocabulary.Start;

        OnPropertyChanged(nameof(IsQuestFamily));
        OnPropertyChanged(nameof(QuestOperation));
        OnPropertyChanged(nameof(QuestTakesTask));
        OnPropertyChanged(nameof(QuestTakesValue));
        OnPropertyChanged(nameof(QuestValue));
        OnPropertyChanged(nameof(QuestOperationHelp));
        if (IsQuestFamily) QuestPicker.RaiseAll();
    }

    public Dictionary<string, string> Params => Model.Params;

    /// <summary>Convenience for reading/writing a named param from XAML.</summary>
    public string GetParam(string key) => Model.Params.TryGetValue(key, out var v) ? v : "";
    public void SetParam(string key, string value)
    {
        if (string.IsNullOrEmpty(value)) Model.Params.Remove(key);
        else Model.Params[key] = value;
        OnPropertyChanged(nameof(Display));
    }

    /// <summary>What the action does, in a sentence (<see cref="RowSentences"/>).</summary>
    public string Display => RowSentences.Plain(Sentence);

    /// <inheritdoc/>
    public string Sentence => RowSentences.Heading(Model);

    private bool _isOpen = true;
    /// <inheritdoc/>
    public bool IsOpen { get => _isOpen; set => SetField(ref _isOpen, value); }

    protected override bool TouchesPack(string? name) => name is not (nameof(IsOpen) or nameof(Sentence));

    public override string ToString() => Display;

    /// <summary>
    /// The params dictionary round-tripped through a single multi-line string,
    /// one <c>key=value</c> per line. Kept on the VM for the rare consumer
    /// that wants a raw fallback view; the editor's main row template no
    /// longer renders it.
    /// </summary>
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
            // ParamRows reads from Model.Params, but our row VMs cache
            // values internally between writes — rebuild so they pick
            // up the just-parsed dict contents.
            RebuildParamRows();
        }
    }
}

/// <summary>
/// One weighted branch of a DiceRoll action row: an editable chance (with
/// text backing so partial input isn't reformatted mid-typing) plus a nested
/// full <see cref="NodeActionViewModel"/> for the branch's single action.
/// The nested action's remove button removes the whole branch.
/// </summary>
public sealed class DiceBranchViewModel : ObservableObject
{
    public DiceBranchDef Model { get; }
    private readonly NodeActionViewModel _owner;

    public DiceBranchViewModel(DiceBranchDef model, NodeActionViewModel owner)
    {
        Model = model;
        _owner = owner;
        Action = new NodeActionViewModel(model.Action, _ => owner.RemoveDiceBranch(this));
        RemoveCommand = new RelayCommand(() => owner.RemoveDiceBranch(this));
    }

    /// <summary>Nested action editor for what this branch does when rolled.</summary>
    public NodeActionViewModel Action { get; }

    public RelayCommand RemoveCommand { get; }

    public int Chance
    {
        get => Model.Chance;
        set
        {
            if (Model.Chance == value) return;
            Model.Chance = value;
            _chanceText = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ChanceText));
            _owner.NotifyDiceTotals();
        }
    }

    // Raw-text backing (same pattern as the SFX volume fields) so a
    // mid-edit value isn't snapped back while typing.
    private string? _chanceText;
    public string ChanceText
    {
        get => _chanceText ??= Model.Chance.ToString(System.Globalization.CultureInfo.InvariantCulture);
        set
        {
            _chanceText = value ?? "";
            if (int.TryParse(_chanceText.Trim(), out var n) && n >= 0)
            {
                Model.Chance = n;
                _owner.NotifyDiceTotals();
            }
            OnPropertyChanged();
        }
    }
}
