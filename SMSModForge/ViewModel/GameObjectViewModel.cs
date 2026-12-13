using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SMSModForge.Model;
using SMSModForge.Services;
using SMSModForge.Localization;

namespace SMSModForge.ViewModel;

/// <summary>
/// Wraps a <see cref="GameObjectDef"/> with INPC for the Places editor's unified
/// GameObjects tree. One node type covers everything: a sprite object, a
/// sprite-less container, or the forced NPCs-root node. Two-way bound by the
/// per-row editor (name, sprite path, transform, sorting, flags), and owns its
/// nested child GameObjects and NPC placements so one tree renders recursively.
/// </summary>
public sealed class GameObjectViewModel : ObservableObject, IDrifts
{
    private readonly Action<GameObjectViewModel>? _removeCallback;
    private readonly bool _parentInNpcSubtree;
    private readonly ObservableCollection<GameObjectViewModel>? _parentCollection;
    private readonly List<GameObjectDef>? _parentModels;

    public GameObjectDef Model { get; }

    /// <param name="parentCollection">The rows this one is among, and <paramref name="parentModels"/> the
    /// pack's list they show: what Paste puts a copy beside this row in. Every row is given both, however it
    /// was made (1.10.0): only a child added by hand in the same session had the rows - so Paste did nothing
    /// on any other row - and none had the list, so what Paste did add went into the pack as a child of the
    /// row it showed beside. A row made by filling in a game's level also did not know it was under the
    /// level's NPCs object, which a row read back from the pack does: the same object offered "+ Add NPC
    /// child" after an undo and not before it (found by the walk over every control).</param>
    public GameObjectViewModel(GameObjectDef model, Action<GameObjectViewModel>? removeCallback = null,
                               bool parentInNpcSubtree = false, ObservableCollection<GameObjectViewModel>? parentCollection = null,
                               List<GameObjectDef>? parentModels = null)
    {
        Model = model;
        _removeCallback = removeCallback;
        _parentInNpcSubtree = parentInNpcSubtree;
        _parentCollection = parentCollection;
        _parentModels = parentModels;
        // A light of the game's that is nothing but a light (the template
        // level's, a lamp of a vanilla level) is removed by switching it off:
        // dropping the node would only bring it back when the pack is next
        // opened, the game's light untouched (1.10.0).
        // To the place's recycle bin - one of the game's own switched off, the bin keeping how to switch it back on
        // (PlaceObjects.Delete). A row of no place's (a test's) as before.
        RemoveCommand = new RelayCommand(
            () => { if (Tree != null) Tree.Delete(this); else if (IsGameLightOnly) RemoveLight(); else _removeCallback?.Invoke(this); },
            () => _removeCallback != null && (Tree?.CanDelete(this) ?? (!IsNpcRoot && !(IsGameLightOnly && Model.RemoveLight))));
        Components = new ObservableCollection<ComponentRowViewModel>(
            model.Components.Select(c => new ComponentRowViewModel(c, RemoveComponent)));
        AddComponentCommand = new RelayCommand(() => AddComponent());
        Children = new ObservableCollection<GameObjectViewModel>();
        foreach (var child in model.Children) Children.Add(Child(child));
        AddChildCommand = new RelayCommand(() => AddChild());
        Npcs = new ObservableCollection<NpcPlacementViewModel>(
            model.Npcs.Select(n => new NpcPlacementViewModel(n, RemoveNpc)));
        AddNpcCommand = new RelayCommand(() => AddNpc());
        // Polled every frame by the runtime, so a one-shot Random roll here
        // would re-roll constantly — same context the integration rules use.
        ActiveConditions = new ObservableCollection<NodeConditionViewModel>(
            model.ActiveConditions.Select(c => new NodeConditionViewModel(
                c, RemoveActiveCondition, context: ConditionContext.Rule)));
        AddActiveConditionCommand = new RelayCommand(() => AddActiveCondition());
        ActiveConditionsClip = new ConditionClip(() => Model.ActiveConditions, ActiveConditions,
            c => new NodeConditionViewModel(c, RemoveActiveCondition, context: ConditionContext.Rule),
            () => { OnPropertyChanged(nameof(HasActiveConditions)); RefreshVanillaChange(); });
        CopyCommand = new RelayCommand(() => EditorClipboard.SetItem(Model), () => Model != null);
        PasteCommand = new RelayCommand(() => PasteAsSibling(), () => EditorClipboard.Has<GameObjectDef>());
    }

    // ── Activation conditions ─────────────────────────────────────────────
    /// <summary>Conditions driving whether this GameObject is active. Empty =
    /// it just keeps <see cref="StartActive"/> forever.</summary>
    public ObservableCollection<NodeConditionViewModel> ActiveConditions { get; }
    public RelayCommand AddActiveConditionCommand { get; }

    /// <summary>Copy, paste and overwrite for the conditions, and their group, as every condition list has them
    /// (2.0.0).</summary>
    public ConditionClip ActiveConditionsClip { get; }

    public NodeConditionViewModel AddActiveCondition()
    {
        var def = new NodeConditionDef { Type = NodeConditionTypes.VariableEquals };
        Model.ActiveConditions.Add(def);
        var vm = new NodeConditionViewModel(def, RemoveActiveCondition, context: ConditionContext.Rule);
        ActiveConditions.Add(vm);
        OnPropertyChanged(nameof(HasActiveConditions));
        RefreshVanillaChange();
        return vm;
    }

    public void RemoveActiveCondition(NodeConditionViewModel vm)
    {
        Model.ActiveConditions.Remove(vm.Model);
        ActiveConditions.Remove(vm);
        OnPropertyChanged(nameof(HasActiveConditions));
        RefreshVanillaChange();
    }

    /// <summary>True once the object is condition-gated — the "switch back off"
    /// choice only means anything then.</summary>
    public bool HasActiveConditions => ActiveConditions.Count > 0;

    /// <summary>Switch the object back off when the conditions stop passing
    /// (continuous gating), vs latching it on the first time they pass.</summary>
    public bool DeactivateWhenUnmet
    {
        get => Model.DeactivateWhenUnmet;
        set { Model.DeactivateWhenUnmet = value; OnPropertyChanged(); }
    }

    // ── Bind to an existing object ────────────────────────────────────────

    /// <summary>Reach an object that already exists in the scene instead of
    /// creating one — the way a pack modifies a level it doesn't own.</summary>
    public bool Bind
    {
        get => Model.Bind;
        set
        {
            if (Model.Bind == value) return;
            Model.Bind = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCreated));
            OnPropertyChanged(nameof(IsCopy));
            OnPropertyChanged(nameof(KeepsWhatItFinds));
            OnPropertyChanged(nameof(IsGamePicture));
            // Binding a node named "NPCs" turns it into the NPC host, which the
            // "+ Add NPC child" button keys off.
            OnPropertyChanged(nameof(IsNpcHost));
            OnPropertyChanged(nameof(CanHostNpcs));
            RefreshVanillaChange();
        }
    }

    /// <summary>Neither bound nor a copy — the sprite / sorting / parallax
    /// fields only mean something for an object this pack actually creates.</summary>
    public bool IsCreated => !Model.KeepsWhatItFinds;

    // ── A copy of one of the game's objects ───────────────────────────────

    /// <summary>The path of the game's object this one is a copy of - see
    /// <see cref="GameObjectDef.CopyOf"/>.</summary>
    public string CopyOf
    {
        get => Model.CopyOf;
        set
        {
            if (Model.CopyOf == value) return;
            Model.CopyOf = value ?? "";
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCopy));
            OnPropertyChanged(nameof(IsCreated));
            OnPropertyChanged(nameof(KeepsWhatItFinds));
        }
    }

    public bool CopyBeside
    {
        get => Model.CopyBeside;
        set { Model.CopyBeside = value; OnPropertyChanged(); }
    }

    public string ParticleColor
    {
        get => Model.ParticleColor;
        set { Model.ParticleColor = value ?? ""; OnPropertyChanged(); }
    }

    /// <summary>Apply the parallax strength to the object's own parallax - see
    /// <see cref="GameObjectDef.OverrideParallax"/>. Switched on, the strength
    /// shown is the one saved.</summary>
    public bool OverrideParallax
    {
        get => Model.OverrideParallax;
        set
        {
            Model.OverrideParallax = value;
            if (value) Model.ParallaxStrength ??= 0.75f;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ParallaxStrength));
        }
    }

    public bool IsCopy => Model.IsCopy;

    /// <summary>Bound or a copy: what it is stays as found unless overridden.</summary>
    public bool KeepsWhatItFinds => Model.KeepsWhatItFinds;

    /// <summary>One of the game's own NPCs, in a level of the game's this pack
    /// extends - listed under the NPCs category rather than GameObjects, beside
    /// the pack's own (1.6.3).</summary>
    public bool IsGameNpc => Model.Bind && VanillaLevelCatalog.IsNpc(Model.Baseline);

    /// <summary>
    /// True while this node actually changes the vanilla object it's bound to.
    /// Compared live against the seeded baseline — the override flags are only
    /// computed at save, so relying on those would leave the row unmarked until
    /// you saved. False for objects the pack creates: those are additions, not
    /// changes to the game's own scene.
    /// </summary>
    public bool HasVanillaChange => VanillaDelta.IsLiveVanillaChange(Model);

    /// <summary>Re-read <see cref="HasVanillaChange"/>. Called from every edit
    /// that can flip it, so the row's highlight tracks typing.</summary>
    public void RefreshVanillaChange() => OnPropertyChanged(nameof(HasVanillaChange));

    /// <summary>True when there's a vanilla state to go back to — a bound node
    /// with a baseline attached from the extracted catalog.</summary>
    public bool CanResetToVanilla => Model.Bind && Model.Baseline != null;

    /// <summary>Discard this node's edits and restore the values the vanilla
    /// level actually has. Not a reset to zero — the baseline is the extracted
    /// object's own transform, active state and sorting.</summary>
    public RelayCommand ResetToVanillaCommand => _resetToVanilla ??= new RelayCommand(
        () => { if (VanillaDelta.ResetToBaseline(Model)) RefreshFromModel(); },
        () => CanResetToVanilla);
    private RelayCommand? _resetToVanilla;

    /// <summary>
    /// Re-read every field something rewrote on the model behind this VM's back.
    /// Needed after <see cref="VanillaDelta.Rebase"/>, which anchors a bound node
    /// to its baseline by assigning the model directly — the property setters
    /// never run, so nothing would raise <c>PropertyChanged</c> and the boxes,
    /// the preview and the gizmo would all keep showing the stale defaults.
    /// </summary>
    public void RefreshFromModel()
    {
        OnPropertyChanged(nameof(X));
        OnPropertyChanged(nameof(Y));
        OnPropertyChanged(nameof(RotationZ));
        OnPropertyChanged(nameof(ScaleX));
        OnPropertyChanged(nameof(ScaleY));
        OnPropertyChanged(nameof(StartActive));
        OnPropertyChanged(nameof(SortingOrder));
        OnPropertyChanged(nameof(Sprite));
        OnPropertyChanged(nameof(PreviewSprite));
        OnPropertyChanged(nameof(Mask));
        OnPropertyChanged(nameof(MaskKind));
        OnPropertyChanged(nameof(MaskIsOwn));
        OnPropertyChanged(nameof(MaskIsJiggle));
        OnPropertyChanged(nameof(BlinkSprite));
        OnPropertyChanged(nameof(HasBlink));
        OnPropertyChanged(nameof(BlinkMinWait));
        OnPropertyChanged(nameof(BlinkMaxWait));
        OnPropertyChanged(nameof(BlinkHold));
        RefreshLight();
    }

    public bool OverrideTransform
    {
        get => Model.OverrideTransform;
        set { Model.OverrideTransform = value; OnPropertyChanged(); RefreshVanillaChange(); }
    }

    public bool OverrideActive
    {
        get => Model.OverrideActive;
        set { Model.OverrideActive = value; OnPropertyChanged(); RefreshVanillaChange(); }
    }

    /// <summary>
    /// The level's NPCs container. Either the forced role node a pack place
    /// carries, or — in a vanilla extension — the level's own "NPCs" object,
    /// reached by BINDING rather than by role, which is why matching on the
    /// role alone left an extension with no way to place an NPC.
    /// <para/>
    /// Deliberately not folded into <see cref="IsNpcRoot"/>: that one marks the
    /// node the pack owns and cannot delete, and a bound node stays removable.
    /// </summary>
    public bool IsNpcHost => IsNpcRoot ||
        (Model.Bind && string.Equals(Model.Name, "NPCs", System.StringComparison.OrdinalIgnoreCase));

    /// <summary>True for the NPCs container and everything nested under it —
    /// the part of the tree whose transforms compose locally and where NPC
    /// placements belong.</summary>
    public bool IsInNpcSubtree => IsNpcHost || _parentInNpcSubtree;

    /// <summary>Only nodes inside the NPCs subtree offer "+ Add NPC child".</summary>
    public bool CanHostNpcs => IsInNpcSubtree;

    /// <summary>Removes this GameObject row from its parent (place or parent node).
    /// Disabled for the forced NPCs-root node.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Deep-clone this GameObjectDef into the editor clipboard for paste elsewhere.</summary>
    public RelayCommand CopyCommand { get; }

    /// <summary>Paste the clipboard's GameObjectDef as a sibling of this row.</summary>
    public RelayCommand PasteCommand { get; }

    /// <summary>True for the forced NPCs-container node — its name is locked and
    /// it can't be removed, but it still carries a transform, components, and
    /// children.</summary>
    public bool IsNpcRoot => Model.IsNpcRoot;

    /// <summary>False for the forced NPCs-root node (name locked to <c>NPCs</c>).</summary>
    public bool CanEditIdentity => !IsNpcRoot;

    // ── Nested child GameObjects (hierarchy) ──────────────────────────────
    /// <summary>GameObjects nested under this one. Same VM type, so the editor
    /// renders them recursively with the full set of controls.</summary>
    public ObservableCollection<GameObjectViewModel> Children { get; }
    public RelayCommand AddChildCommand { get; }

    /// <summary>The row of one of this object's children: made the same way whoever makes it.</summary>
    private GameObjectViewModel Child(GameObjectDef def) => new(def, RemoveChild, IsInNpcSubtree, Children, Model.Children) { Tree = Tree };

    private PlaceObjects? _tree;

    /// <summary>
    /// The objects of the place, or of the game's level, this row is one of: what its Remove sends to the recycle
    /// bin through. Given to everything under it, as it is given (the rows under it are made before it knows).
    /// Null for a row of no place's (a test's).
    /// </summary>
    internal PlaceObjects? Tree
    {
        get => _tree;
        set
        {
            _tree = value;
            foreach (var child in Children) child.Tree = value;
            foreach (var npc in Npcs) npc.Tree = value;
        }
    }

    /// <summary>Out of its parent, as its remove did before the recycle bin: the bin keeps what it was first.</summary>
    internal void TakeOut() => _removeCallback?.Invoke(this);

    /// <summary>Whether it has a parent to be taken out of (a pack place's forced NPCs object refuses).</summary>
    internal bool CanTakeOut => _removeCallback != null && !IsNpcRoot;

    /// <summary>A child given to this object at <paramref name="index"/> among its children (the end when past it).</summary>
    internal GameObjectViewModel AdoptAt(GameObjectDef def, int index)
    {
        index = Math.Clamp(index, 0, Children.Count);
        int entry = index < Children.Count ? Model.Children.IndexOf(Children[index].Model) : Model.Children.Count;
        Model.Children.Insert(entry < 0 ? Model.Children.Count : entry, def);
        var vm = Child(def);
        Children.Insert(index, vm);
        RefreshVanillaChange();
        return vm;
    }

    /// <summary>A character standing on this object at <paramref name="index"/> among those that do.</summary>
    internal NpcPlacementViewModel AddNpcAt(NpcPlacementDef def, int index)
    {
        index = Math.Clamp(index, 0, Npcs.Count);
        int entry = index < Npcs.Count ? Model.Npcs.IndexOf(Npcs[index].Model) : Model.Npcs.Count;
        Model.Npcs.Insert(entry < 0 ? Model.Npcs.Count : entry, def);
        var vm = new NpcPlacementViewModel(def, RemoveNpc) { Tree = Tree };
        Npcs.Insert(index, vm);
        RefreshVanillaChange();
        return vm;
    }

    /// <summary>A row for an object that is to go under this one (GameObjectRows puts it there).</summary>
    internal GameObjectViewModel RowFor(GameObjectDef def) => Child(def);

    /// <summary>
    /// The object given another's saved values, staying the object - and this the row - it is (1.10.0, an undo
    /// or a redo put back where it is shown). What is under it is not part of what it is given and stays; its
    /// light stays the light it was, given the values, because the preview's panel holds on to it; and what
    /// it keeps of the game's beside what is saved (the object it was filled in from, its picture) is its own
    /// still.
    /// </summary>
    internal void TakeValues(GameObjectDef read)
    {
        var children = Model.Children;
        var under = children.ToList();
        var light = Model.Light;
        if (!ModelAssign.Into(Model, read)) return;
        // The very list: the rows under this one hold on to it (a copy pasted beside one goes into it).
        if (!ReferenceEquals(Model.Children, children)) Model.Children = children;
        if (!children.SequenceEqual(under)) { children.Clear(); children.AddRange(under); }
        if (light != null && Model.Light != null && !ReferenceEquals(light, Model.Light) && ModelAssign.Into(light, Model.Light))
        {
            Model.Light = light;
            Light?.RefreshAll();
        }
        ReadAgain();
    }

    /// <summary>
    /// Everything read from the object again: the rows of its lists - its components, the characters standing
    /// on it, when it shows - made again wherever the object's lists are no longer the ones they show, and
    /// every value said to have changed.
    /// </summary>
    internal void ReadAgain()
    {
        static bool Shows<TRow, TDef>(IList<TRow> rows, IList<TDef> defs, Func<TRow, TDef> of) where TDef : class
        {
            if (rows.Count != defs.Count) return false;
            for (int i = 0; i < rows.Count; i++)
                if (!ReferenceEquals(of(rows[i]), defs[i])) return false;
            return true;
        }
        if (!Shows(Components, Model.Components, r => r.Model))
        {
            Components.Clear();
            foreach (var c in Model.Components) Components.Add(new ComponentRowViewModel(c, RemoveComponent));
        }
        if (!Shows(Npcs, Model.Npcs, r => r.Model))
        {
            Npcs.Clear();
            foreach (var n in Model.Npcs) Npcs.Add(new NpcPlacementViewModel(n, RemoveNpc) { Tree = Tree });
        }
        if (!Shows(ActiveConditions, Model.ActiveConditions, r => r.Model))
        {
            ActiveConditions.Clear();
            foreach (var c in Model.ActiveConditions) ActiveConditions.Add(new NodeConditionViewModel(c, RemoveActiveCondition, context: ConditionContext.Rule));
        }
        OnPropertyChanged(string.Empty);
        RefreshFromModel();
        OnPropertyChanged(nameof(HasActiveConditions));
    }

    public GameObjectViewModel AddChild() => Adopt(new GameObjectDef());

    /// <summary>A child given to this object, with its row - a new one, or one of the game's level being
    /// filled in.</summary>
    public GameObjectViewModel Adopt(GameObjectDef def)
    {
        Model.Children.Add(def);
        var vm = Child(def);
        Children.Add(vm);
        return vm;
    }

    public void RemoveChild(GameObjectViewModel vm)
    {
        Model.Children.Remove(vm.Model);
        Children.Remove(vm);
    }

    /// <summary>Paste the clipboard's GameObjectDef as a sibling of this row.</summary>
    public void PasteAsSibling()
    {
        var cloned = EditorClipboard.GetItem<GameObjectDef>();
        if (cloned == null) return;
        // Generate a unique name to avoid conflicts.
        var baseName = cloned.Name ?? "GameObject";
        var existingNames = _parentCollection?.Select(g => g.Model.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n)) ?? Array.Empty<string>();
        cloned.Name = UniqueName(baseName, existingNames);
        if (_parentCollection == null || _parentModels == null) return;
        // Beside this row, in the pack's list and among the rows alike - before it when it is the forced NPCs
        // node, which stays last. A row like its neighbours: removable the way they are, under what they are.
        int row = _parentCollection.IndexOf(this), entry = _parentModels.IndexOf(Model);
        if (row < 0 || entry < 0) return;
        int shift = IsNpcRoot ? 0 : 1;
        _parentModels.Insert(entry + shift, cloned);
        _parentCollection.Insert(row + shift, new GameObjectViewModel(cloned, _removeCallback, _parentInNpcSubtree, _parentCollection, _parentModels) { Tree = Tree });
    }

    private static string UniqueName(string baseName, IEnumerable<string> existing)
    {
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "GameObject";
        var set = new HashSet<string>(existing, System.StringComparer.OrdinalIgnoreCase);
        if (!set.Contains(baseName)) return baseName;
        var root = System.Text.RegularExpressions.Regex.Replace(baseName, @"_copy\d*$", "");
        for (int i = 1; ; i++)
        {
            var cand = i == 1 ? root + "_copy" : root + "_copy" + i;
            if (!set.Contains(cand)) return cand;
        }
    }

    // ── NPC placements parented here ──────────────────────────────────────
    /// <summary>NPC placements hung directly under this GameObject.</summary>
    public ObservableCollection<NpcPlacementViewModel> Npcs { get; }
    public RelayCommand AddNpcCommand { get; }

    public NpcPlacementViewModel AddNpc()
    {
        var def = new NpcPlacementDef();
        Model.Npcs.Add(def);
        var vm = new NpcPlacementViewModel(def, RemoveNpc) { Tree = Tree };
        Npcs.Add(vm);
        RefreshVanillaChange();
        return vm;
    }

    public void RemoveNpc(NpcPlacementViewModel vm)
    {
        Model.Npcs.Remove(vm.Model);
        Npcs.Remove(vm);
        RefreshVanillaChange();
    }

    // ── Utility components ────────────────────────────────────────────────
    public ObservableCollection<ComponentRowViewModel> Components { get; }
    public RelayCommand AddComponentCommand { get; }

    public ComponentRowViewModel AddComponent()
    {
        var def = new ComponentDef();
        Model.Components.Add(def);
        var vm = new ComponentRowViewModel(def, RemoveComponent);
        Components.Add(vm);
        RefreshVanillaChange();
        return vm;
    }

    public void RemoveComponent(ComponentRowViewModel vm)
    {
        Model.Components.Remove(vm.Model);
        Components.Remove(vm);
        RefreshVanillaChange();
    }

    public string Name
    {
        get => Model.Name;
        set { Model.Name = value; OnPropertyChanged(); OnPropertyChanged(nameof(Display)); }
    }

    public string Sprite
    {
        get => Model.Sprite;
        set { Model.Sprite = value; OnPropertyChanged(); OnPropertyChanged(nameof(PreviewSprite)); RefreshVanillaChange(); }
    }

    /// <summary>What the preview draws — the pack's sprite, else this object's
    /// extracted vanilla art (see <see cref="GameObjectDef.VanillaArtPath"/>).</summary>
    public string PreviewSprite => Model.PreviewSprite;

    public float X
    {
        get => Model.X;
        set { Model.X = value; OnPropertyChanged(); RefreshVanillaChange(); }
    }

    public float Y
    {
        get => Model.Y;
        set { Model.Y = value; OnPropertyChanged(); RefreshVanillaChange(); }
    }

    public float RotationZ
    {
        get => Model.RotationZ;
        set { Model.RotationZ = value; OnPropertyChanged(); RefreshVanillaChange(); }
    }

    public float ScaleX
    {
        get => Model.ScaleX;
        set { Model.ScaleX = value; OnPropertyChanged(); RefreshVanillaChange(); }
    }

    public float ScaleY
    {
        get => Model.ScaleY;
        set { Model.ScaleY = value; OnPropertyChanged(); RefreshVanillaChange(); }
    }

    public int SortingOrder
    {
        get => Model.SortingOrder;
        set { Model.SortingOrder = value; OnPropertyChanged(); }
    }

    public bool ParallaxDisabled
    {
        get => Model.ParallaxDisabled;
        set
        {
            Model.ParallaxDisabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ParallaxEnabled));
            OnPropertyChanged(nameof(Drift));
        }
    }

    public const string DriftBack = Drifting.Back, DriftFront = Drifting.Front, DriftOwn = Drifting.Own;

    /// <summary>How the object drifts as the cursor moves, as "Moves with" offers it (<see cref="Drifting"/>).</summary>
    public string Drift => Drifting.Of(this);

    /// <summary>Drift as <paramref name="kind"/> (<see cref="Drifting.Apply"/>).</summary>
    public void DriftWith(string kind, float backStrength = 0.75f) => Drifting.Apply(this, kind, backStrength);

    /// <summary>Positive sense of <see cref="ParallaxDisabled"/>, so the editor
    /// can offer "Parallax" as something you switch ON and hang its settings
    /// off, rather than a double negative.</summary>
    public bool ParallaxEnabled
    {
        get => !Model.ParallaxDisabled;
        set => ParallaxDisabled = !value;
    }

    /// <summary>Whether this object just drifts with the level, which is what a
    /// created object did before it could say otherwise.</summary>
    public bool ParallaxInherits
    {
        get => Model.ParallaxStrength == null;
        set
        {
            Model.ParallaxStrength = value ? null : 0.75f;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ParallaxStrength));
            OnPropertyChanged(nameof(Drift));
        }
    }

    /// <summary>The object's own strength; 0.75 stands in for display while it
    /// inherits, since that is what every vanilla level's sprite uses. Setting
    /// it always means "I want my own value".</summary>
    public float ParallaxStrength
    {
        get => Model.ParallaxStrength ?? 0.75f;
        set
        {
            Model.ParallaxStrength = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ParallaxInherits));
            OnPropertyChanged(nameof(Drift));
        }
    }

    /// <summary>
    /// Whether it drifts reversed, as it will in the game: its own setting, or, unset, the level's back picture's
    /// (<see cref="PlaceObjects.BackReversed"/>) - one of the game's objects as the game has it. Setting it is a
    /// reversal of its own, false too (after 1.10.0: unticked was unset, and in a place whose back picture is reversed
    /// it drifted reversed whatever the tick showed).
    /// </summary>
    public bool ParallaxReversed
    {
        get => Model.ParallaxReversed ?? (!Model.KeepsWhatItFinds && (Tree?.BackReversed ?? false));
        set
        {
            if (value == ParallaxReversed) return;
            Model.ParallaxReversed = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Its own reversal, null as the back picture's (see <see cref="ParallaxReversed"/>).</summary>
    public bool? ParallaxReversedOwn
    {
        get => Model.ParallaxReversed;
        set
        {
            if (value == Model.ParallaxReversed) return;
            Model.ParallaxReversed = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ParallaxReversed));
        }
    }

    /// <summary>The back picture's reversal changed (<see cref="PlaceObjects.BackReversalChanged"/>): an object that
    /// takes it shows it.</summary>
    internal void ReversalMayHaveChanged()
    {
        if (Model.ParallaxReversed == null) OnPropertyChanged(nameof(ParallaxReversed));
    }

    public bool ParallaxIsUI
    {
        get => Model.ParallaxIsUI;
        set { Model.ParallaxIsUI = value; OnPropertyChanged(); }
    }

    public bool StartActive
    {
        get => Model.StartActive;
        set { Model.StartActive = value; OnPropertyChanged(); RefreshVanillaChange(); }
    }

    public float StartAlpha
    {
        get => Model.StartAlpha;
        set { Model.StartAlpha = value; OnPropertyChanged(); }
    }

    /// <summary>Renderer tint, seeded from the vanilla object for a bound node.</summary>
    public string Tint
    {
        get => Model.Tint;
        set { Model.Tint = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasTint)); }
    }

    public bool HasTint => Model.HasTint;

    /// <summary>This object's sprite ppu — the pack's own for a created object,
    /// the vanilla sprite's for a bound one. Drives how large it previews.</summary>
    public float SpritePpu => Model.SpritePpu;

    public string Mask
    {
        get => Model.Mask;
        set { Model.Mask = value; OnPropertyChanged(); OnPropertyChanged(nameof(MaskKind)); OnPropertyChanged(nameof(MaskIsOwn)); OnPropertyChanged(nameof(MaskIsJiggle)); RefreshVanillaChange(); }
    }

    // ── How its picture moves (after 1.10.0) ──────────────────────────────

    /// <summary>
    /// How the object's picture moves (the author: "a way to add masks to other GOs in the place ... choose between
    /// the jiggle and level masks, and edit like we'd edit either"): <see cref="GameObjectDef.MaskNone"/>,
    /// <see cref="GameObjectDef.MaskBackLayer"/>, <see cref="GameObjectDef.MaskLevel"/> or
    /// <see cref="GameObjectDef.MaskJiggle"/>. A jiggle starts from an NPC's settings.
    /// </summary>
    public string MaskKind
    {
        get => Model.MaskMeans;
        set
        {
            if (string.IsNullOrEmpty(value) || value == Model.MaskMeans) return;
            Model.MaskKind = value;
            if (value == GameObjectDef.MaskJiggle && Model.Jiggle == null) Model.Jiggle = NpcDef.NewNpcJiggle();
            OnPropertyChanged();
            OnPropertyChanged(nameof(MaskIsOwn));
            OnPropertyChanged(nameof(MaskIsJiggle));
            RaiseJiggleChanged();
            RefreshVanillaChange();
        }
    }

    // ── The blink given to one of the game's (2.0.0) ─────────────────────────────

    /// <summary>One of the game's objects that is drawn: it can be given another picture, a mask in place of what moves
    /// it, and a blink (an NPC of the pack's has its own).</summary>
    public bool IsGamePicture => Model.Bind && Model.Baseline?.SpriteRenderer != null;

    private NpcBlinkDef Blinks => Model.Blink ?? NoBlink;
    private static readonly NpcBlinkDef NoBlink = new();

    /// <summary>One of its own only once something is typed: an object looked at has not changed.</summary>
    private NpcBlinkDef OwnBlink => Model.Blink ??= new NpcBlinkDef();

    public string BlinkSprite
    {
        get => Blinks.Sprite;
        set
        {
            if (value == Blinks.Sprite) return;
            OwnBlink.Sprite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasBlink));
            RefreshVanillaChange();
        }
    }

    public bool HasBlink => !string.IsNullOrWhiteSpace(Blinks.Sprite);
    public float BlinkMinWait { get => Blinks.MinWait; set { if (value == Blinks.MinWait) return; OwnBlink.MinWait = value; OnPropertyChanged(); } }
    public float BlinkMaxWait { get => Blinks.MaxWait; set { if (value == Blinks.MaxWait) return; OwnBlink.MaxWait = value; OnPropertyChanged(); } }
    public float BlinkHold { get => Blinks.Hold; set { if (value == Blinks.Hold) return; OwnBlink.Hold = value; OnPropertyChanged(); } }

    /// <summary>The kinds offered, in order.</summary>
    public static IReadOnlyList<string> MaskKinds { get; } = new[]
        { GameObjectDef.MaskNone, GameObjectDef.MaskBackLayer, GameObjectDef.MaskLevel, GameObjectDef.MaskJiggle };

    /// <summary>The object moves by a mask of its own (a file to choose and paint).</summary>
    public bool MaskIsOwn => MaskKind is GameObjectDef.MaskLevel or GameObjectDef.MaskJiggle;

    public bool MaskIsJiggle => MaskKind == GameObjectDef.MaskJiggle;

    private JiggleParams Jiggles => Model.Jiggle ??= NpcDef.NewNpcJiggle();

    public float JiggleSpeed     { get => Jiggles.Speed;         set { Jiggles.Speed = value; OnPropertyChanged(); } }
    public float JiggleStrength  { get => Jiggles.Strength;      set { Jiggles.Strength = value; OnPropertyChanged(); } }
    public float JiggleFrequency { get => Jiggles.Frequency;     set { Jiggles.Frequency = value; OnPropertyChanged(); } }
    public float NoiseScale      { get => Jiggles.NoiseScale;    set { Jiggles.NoiseScale = value; OnPropertyChanged(); } }
    public float NoiseSpeed      { get => Jiggles.NoiseSpeed;    set { Jiggles.NoiseSpeed = value; OnPropertyChanged(); } }
    public float NoiseStrength   { get => Jiggles.NoiseStrength; set { Jiggles.NoiseStrength = value; OnPropertyChanged(); } }

    private void RaiseJiggleChanged()
    {
        OnPropertyChanged(nameof(JiggleSpeed));
        OnPropertyChanged(nameof(JiggleStrength));
        OnPropertyChanged(nameof(JiggleFrequency));
        OnPropertyChanged(nameof(NoiseScale));
        OnPropertyChanged(nameof(NoiseSpeed));
        OnPropertyChanged(nameof(NoiseStrength));
    }

    private byte[]? _liveMask;

    /// <summary>The object's mask as the mask studio is painting it, or null: the preview draws it at once. Not the
    /// pack's - the studio's buffer, mutated as strokes land (as <see cref="PlaceViewModel.LiveBaseMask"/>).</summary>
    public byte[]? LiveMask
    {
        get => _liveMask;
        set { if (ReferenceEquals(_liveMask, value)) return; _liveMask = value; OnPropertyChanged(); }
    }

    /// <summary>The mask studio's way into this object's mask: its picture, its mask's file, its live buffer, and
    /// which kind of mask it paints (a level's alpha, or a jiggle's R/G/B).</summary>
    public IMaskEditorHost MaskHost => new ObjectMaskHost(this);

    private sealed class ObjectMaskHost : IMaskEditorHost
    {
        private readonly GameObjectViewModel _o;
        public ObjectMaskHost(GameObjectViewModel o) => _o = o;
        public string Key => string.IsNullOrWhiteSpace(_o.Name) ? "object" : _o.Name;
        // The picture it is drawn with: the pack's, or the game's for one of the game's people with none of the pack's.
        public string PoseSpritePath => _o.Model.PreviewSprite;
        public string MaskPath { get => _o.Mask; set => _o.Mask = value; }
        public byte[]? LiveMaskBgra { get => _o.LiveMask; set => _o.LiveMask = value; }
        public int LiveMaskRevision { get; set; }
        public Rendering.MaskKind MaskKind => _o.MaskIsJiggle ? Rendering.MaskKind.BustRgb : Rendering.MaskKind.LevelAlpha;
        // The same object, whichever host was made for it: the studio does not open twice on one mask.
        public override bool Equals(object? obj) => obj is ObjectMaskHost h && ReferenceEquals(h._o, _o);
        public override int GetHashCode() => _o.GetHashCode();
    }

    /// <summary>Short label for headers / tooltips.</summary>
    public string Display => string.IsNullOrWhiteSpace(Name) ? Loc.T("gameObject.unnamed") : Name;

    // ── Its light (1.10.0) ────────────────────────────────────────────────

    private LightViewModel? _light;

    /// <summary>The object's light, or null for none.</summary>
    public LightViewModel? Light
    {
        get
        {
            if (Model.Light == null) return _light = null;
            if (_light == null || !ReferenceEquals(_light.Model, Model.Light))
                _light = new LightViewModel(Model.Light, OnLightEdited);
            return _light;
        }
    }

    public bool HasLight => Model.Light != null;

    // ── Its effect (1.10.0) ───────────────────────────────────────────────

    private EffectViewModel? _effect;

    /// <summary>The effect the object plays, or null for none (as the light: read again from the model each
    /// time, so a step put back reaches the panel).</summary>
    public EffectViewModel? Effect
    {
        get
        {
            if (Model.Effect == null) return _effect = null;
            if (_effect == null || !ReferenceEquals(_effect.Model, Model.Effect))
                _effect = new EffectViewModel(Model.Effect);
            return _effect;
        }
    }

    public bool HasEffect => Model.Effect != null;

    public RelayCommand AddEffectCommand => _addEffect ??= new RelayCommand(() => AddEffect(), () => Model.Effect == null);
    private RelayCommand? _addEffect;

    public RelayCommand RemoveEffectCommand => _removeEffect ??= new RelayCommand(RemoveEffect, () => Model.Effect != null);
    private RelayCommand? _removeEffect;

    public EffectViewModel AddEffect(EffectDef? effect = null)
    {
        Model.Effect = effect ?? EffectDef.ForAPlace();
        RefreshEffect();
        return Effect!;
    }

    public void RemoveEffect()
    {
        Model.Effect = null;
        RefreshEffect();
    }

    public void RefreshEffect()
    {
        OnPropertyChanged(nameof(Effect));
        OnPropertyChanged(nameof(HasEffect));
        RefreshVanillaChange();
    }

    /// <summary>A bound object's light switched off (<see cref="GameObjectDef.RemoveLight"/>).</summary>
    public bool LightRemoved => Model.RemoveLight;

    /// <summary>One of the game's objects that is a light and nothing else: the
    /// template level's light in a pack place, most of a vanilla level's lamps.</summary>
    public bool IsGameLightOnly => Model.KeepsWhatItFinds && Model.Baseline is { } b
        && b.SpriteRenderer == null && Model.BaselineLight != null;

    /// <summary>Whether the light can be put back to the game's: it was removed,
    /// or changed.</summary>
    public bool CanRestoreLight => Model.KeepsWhatItFinds && Model.BaselineLight != null
        && (Model.RemoveLight || VanillaDelta.LightDiffers(Model));

    /// <summary>The template level's light, in a pack place.</summary>
    public bool IsTemplateLight => TemplateLight.Is(Model) && Model.Baseline != null;

    /// <summary>Give the object a light: a round white one at half strength.</summary>
    public RelayCommand AddLightCommand => _addLight ??= new RelayCommand(() => AddLight(), () => Model.Light == null);
    private RelayCommand? _addLight;

    public RelayCommand RemoveLightCommand => _removeLight ??= new RelayCommand(RemoveLight, () => Model.Light != null);
    private RelayCommand? _removeLight;

    public RelayCommand RestoreLightCommand => _restoreLight ??= new RelayCommand(RestoreLight, () => CanRestoreLight);
    private RelayCommand? _restoreLight;

    public LightViewModel AddLight(LightDef? light = null)
    {
        Model.RemoveLight = false;
        Model.Light = light ?? new LightDef();
        RefreshLight();
        return Light!;
    }

    /// <summary>Take the light off. The game's own is switched off rather than
    /// forgotten, so it stays off in the game.</summary>
    public void RemoveLight()
    {
        Model.RemoveLight = Model.KeepsWhatItFinds && Model.BaselineLight != null;
        Model.Light = null;
        RefreshLight();
    }

    /// <summary>The game's light back as the game has it.</summary>
    public void RestoreLight()
    {
        Model.RemoveLight = false;
        Model.Light = Model.BaselineLight;
        RefreshLight();
    }

    private void OnLightEdited()
    {
        OnPropertyChanged(nameof(Light));
        OnPropertyChanged(nameof(CanRestoreLight));
        RefreshVanillaChange();
    }

    /// <summary>Re-read the light after it was replaced on the model.</summary>
    public void RefreshLight()
    {
        OnPropertyChanged(nameof(Light));
        OnPropertyChanged(nameof(HasLight));
        OnPropertyChanged(nameof(LightRemoved));
        OnPropertyChanged(nameof(CanRestoreLight));
        OnPropertyChanged(nameof(IsGameLightOnly));
        RefreshVanillaChange();
    }
}
