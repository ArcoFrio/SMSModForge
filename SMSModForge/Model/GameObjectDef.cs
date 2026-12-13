using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// One GameObject in a <see cref="PlaceDef"/>'s scene hierarchy — the unified,
/// data-driven building block for everything the pack layers onto a level.
/// A node with a <see cref="Sprite"/> is a sprite GameObject (a backdrop, prop,
/// portal, cameo…); a sprite-less node is a pure container (an empty transform
/// that groups children and can carry components). Nodes nest via
/// <see cref="Children"/>, and NPC placements hang under them via
/// <see cref="Npcs"/>, so one tree describes the whole scene.
/// <para/>
/// The runtime builds each node under its parent, applies the transform /
/// sorting / parallax / alpha below, and names the GameObject after
/// <see cref="Name"/> so dialogue actions (<c>SetGameObjectActive</c>,
/// <c>FadeSprite</c>, <c>MoveGameObject</c>, <c>SpinGameObject</c>) can target
/// it by that bare name.
/// </summary>
public sealed class GameObjectDef
{
    /// <summary>The forced NPCs-container node's <see cref="Role"/>: it grafts
    /// onto the level's built-in <c>NPCs</c> object instead of creating a new
    /// GameObject, and its subtree uses LOCAL (composing) transforms.</summary>
    public const string RoleNpcRoot = "npcRoot";

    /// <summary>GameObject name — what dialogue actions target. Keep it unique
    /// across the pack (e.g. "MyOverlay", "a prop").</summary>
    [JsonProperty("name", Order = 1)]
    public string Name { get; set; } = "GameObject";

    /// <summary>Relative path (from pack root) to the sprite PNG. Any size —
    /// the runtime reads the image's own dimensions. Blank = a pure container
    /// GameObject (no SpriteRenderer).</summary>
    [JsonProperty("sprite", Order = 2)]
    public string Sprite { get; set; } = "";

    /// <summary>World X position (the level's centre is ~0).</summary>
    [JsonProperty("x", Order = 3)]
    public float X { get; set; } = 0f;

    /// <summary>World Y position (positive = up). Overlays the pan reveals sit
    /// above the visible area, e.g. y = 15. The object parents to the level so
    /// it rides along when the level pans.</summary>
    [JsonProperty("y", Order = 4)]
    public float Y { get; set; } = 0f;

    /// <summary>Z rotation in degrees (in-plane spin). GameObjects are full
    /// transforms, so they can be rotated / scaled like any sprite.</summary>
    [JsonProperty("rotationZ", Order = 5)]
    public float RotationZ { get; set; } = 0f;

    /// <summary>Local X scale (1 = native sprite size; negative mirrors).</summary>
    [JsonProperty("scaleX", Order = 6)]
    public float ScaleX { get; set; } = 1f;

    /// <summary>Local Y scale (1 = native sprite size).</summary>
    [JsonProperty("scaleY", Order = 7)]
    public float ScaleY { get; set; } = 1f;

    /// <summary>SpriteRenderer sorting order. Lower draws further back; the
    /// overlay stack uses -9 for stacked overlays.</summary>
    [JsonProperty("sortingOrder", Order = 8)]
    public int SortingOrder { get; set; } = 0;

    /// <summary>Disable the cloned ParallaxMouseEffect so the object stays put
    /// as the mouse moves (true for almost every overlay). When false, the
    /// effect runs with the three settings below.</summary>
    [JsonProperty("parallaxDisabled", Order = 9)]
    public bool ParallaxDisabled { get; set; } = true;

    /// <summary>
    /// How far this object shifts with the cursor, once parallax is enabled.
    /// <para/>
    /// Read as depth relative to the level's main sprite, which every vanilla
    /// level fixes at 0.75: below that the object sits further away and lags
    /// behind the room, above it the object sits nearer and overshoots.
    /// Vanilla's own objects use 0.1, 0.5, 0.75 and 1.5.
    /// <para/>
    /// Null inherits the level's own strength, which is what a created object
    /// got before this setting existed — it is cloned from the level's sprite,
    /// component and all. That keeps an overlay in a 0.05 room drifting with
    /// the room rather than jumping to some default of its own.
    /// </summary>
    [JsonProperty("parallaxStrength", Order = 10, NullValueHandling = NullValueHandling.Ignore)]
    public float? ParallaxStrength { get; set; }

    /// <summary>
    /// Move WITH the cursor instead of against it. Null: as the effect the object is given has it - for an object the
    /// pack makes, the level's back picture's (it is cloned from it, or given a copy of its effect: PlaceFactory), not
    /// reversed where the level has none.
    /// <para/>
    /// Written whenever it is set, false too (after 1.10.0). It was a plain true-or-false written only when true, so an
    /// unticked Reversed was the same as unset: in a place whose back picture is reversed - the usual case - an
    /// object's own drift went the other way in the game whatever the tick said, and a "false" written by hand was
    /// dropped by the next save (FROM-PACK-TESTING #21).
    /// </para>
    /// </summary>
    [JsonProperty("parallaxReversed", Order = 11, NullValueHandling = NullValueHandling.Ignore)]
    public bool? ParallaxReversed { get; set; }

    /// <summary>
    /// Treat the object as UI, which switches the effect to canvas coordinates.
    /// <para/>
    /// Only correct for something parented under a Canvas — vanilla sets it on
    /// exactly two objects, both inside a level's button canvas. A pack's own
    /// GameObjects are world-space sprites, so this normally stays off; it
    /// exists because a bound node can be addressing a canvas object.
    /// </summary>
    [JsonProperty("parallaxIsUI", Order = 12)]
    public bool ParallaxIsUI { get; set; } = false;

    /// <summary>Whether the object starts visible. False for things a dialogue
    /// reveals later (Flash, Portal); true for an always-on backdrop (Sky).</summary>
    [JsonProperty("startActive", Order = 13)]
    public bool StartActive { get; set; } = true;

    /// <summary>Initial alpha (0..1). Start at 0 for an object a dialogue fades
    /// in with <c>FadeSprite</c> (e.g. the Portal).</summary>
    [JsonProperty("startAlpha", Order = 14)]
    public float StartAlpha { get; set; } = 1f;

    /// <summary>
    /// Renderer tint as hex RGB, or blank for none.
    /// <para/>
    /// Preview-only for a BOUND node, where it's seeded from the vanilla
    /// object's own renderer colour. Reading only that colour's alpha and
    /// discarding its RGB is what left the game's street reflections previewing
    /// at full sprite colour — they're mauve (#AD92AA), and without the tint a
    /// reflection reads as a second character rather than something on the
    /// pavement.
    /// </summary>
    [JsonProperty("tint", Order = 15, NullValueHandling = NullValueHandling.Ignore)]
    public string Tint { get; set; } = "";

    [JsonIgnore]
    public bool HasTint => !string.IsNullOrWhiteSpace(Tint);

    /// <summary>
    /// Pixels-per-unit this object's sprite is built at — how many texture
    /// pixels make one world unit, and so how big it draws.
    /// <para/>
    /// Preview-only and never serialized: for an object the PACK creates the
    /// runtime fixes it at 70.32, and for a bound one it belongs to the vanilla
    /// sprite and is seeded from the catalog. It has to be per object because
    /// the game's own are all over the place — Mall's NPCs alone run 51.35,
    /// 51.98, 52.67 and 100. Treating it as one global constant drew every
    /// vanilla sprite as though it were 100, which shrank them by nearly half.
    /// </summary>
    [JsonIgnore]
    public float SpritePpu { get; set; } = 70.32f;

    /// <summary>Where the sprite is pivoted, as a share of its rect, (0,0) its bottom-left: the centre for the
    /// pack's own art (the runtime builds its sprites pivoted on their centre), and for a bound object the vanilla
    /// sprite's, seeded from the catalog (<see cref="VanillaLevelCatalog.RendererInfo.Pivot"/>). Preview only.</summary>
    [JsonIgnore]
    public float SpritePivotX { get; set; } = 0.5f;

    [JsonIgnore]
    public float SpritePivotY { get; set; } = 0.5f;

    /// <summary>Optional relative path to a mask PNG: what moves the object's picture, read by the pass
    /// <see cref="MaskKind"/> says. Blank = no mask of its own.</summary>
    [JsonProperty("mask", Order = 16)]
    public string Mask { get; set; } = "";

    /// <summary>The object's picture still.</summary>
    public const string MaskNone = "none";
    /// <summary>Moved by the place's back layer's mask, read at the object's own picture (what every object without
    /// a mask did before a place said <see cref="PlaceDef.ObjectMasks"/>: they were cloned from the back layer).</summary>
    public const string MaskBackLayer = "backLayer";
    /// <summary>Moved by its own mask through the level's pass (water, foliage: its alpha).</summary>
    public const string MaskLevel = "level";
    /// <summary>Moved by its own mask through the characters' jiggle (bounce, wave, noise: R, G, B), with
    /// <see cref="Jiggle"/>'s settings.</summary>
    public const string MaskJiggle = "jiggle";

    /// <summary>
    /// How the object's picture moves (after 1.10.0, the author: "a way to add masks to other GOs in the place ...
    /// choose between the jiggle and level masks"): <see cref="MaskNone"/>, <see cref="MaskBackLayer"/>,
    /// <see cref="MaskLevel"/> or <see cref="MaskJiggle"/>. Written only when it is not what the object says without
    /// it: level with a mask, none without one.
    /// </summary>
    [JsonProperty("maskKind", Order = 33)]
    public string MaskKind { get; set; } = "";

    /// <summary>What the object's mask comes to: <see cref="MaskKind"/>, or without it level with a mask and none
    /// without one.</summary>
    [JsonIgnore]
    public string MaskMeans => !string.IsNullOrEmpty(MaskKind) ? MaskKind : string.IsNullOrEmpty(Mask) ? MaskNone : MaskLevel;

    /// <summary>The jiggle's settings, for a <see cref="MaskJiggle"/> mask: the NPCs' (NpcDef.NewNpcJiggle) unless
    /// changed.</summary>
    [JsonProperty("jiggle", Order = 34)]
    public JiggleParams? Jiggle { get; set; }

    /// <summary>
    /// Generic utility components attached to this GameObject. Each is added +
    /// configured at build time and reacts to the GameObject being activated.
    /// See <see cref="ComponentDef"/>.
    /// </summary>
    [JsonProperty("components", Order = 17)]
    public List<ComponentDef> Components { get; set; } = new();

    /// <summary>
    /// Nested GameObjects parented under this one, forming the hierarchy. The
    /// runtime builds each child under this object's transform (recursively),
    /// so a child rides along with its parent. Same shape as this node.
    /// </summary>
    [JsonProperty("children", Order = 18)]
    public List<GameObjectDef> Children { get; set; } = new();

    /// <summary>
    /// NPC placements parented directly under this GameObject — each references
    /// an <see cref="NpcDef"/> from the pack's NPCs tab and carries its own
    /// local transform. Typically authored under the forced NPCs-root node's
    /// subtree (containers), but any node may host them.
    /// </summary>
    [JsonProperty("npcs", Order = 19)]
    public List<NpcPlacementDef> Npcs { get; set; } = new();

    /// <summary>
    /// Optional role marker. <see cref="RoleNpcRoot"/> designates the single
    /// forced node that maps to the level's built-in <c>NPCs</c> container
    /// (grafted onto rather than created; its subtree uses local transforms).
    /// Blank for ordinary GameObjects.
    /// </summary>
    [JsonProperty("role", Order = 20)]
    public string Role { get; set; } = "";

    /// <summary>
    /// Optional conditions that drive whether this GameObject is active. When
    /// empty (the default) the object simply keeps <see cref="StartActive"/>
    /// forever and nothing re-evaluates it.
    /// <para/>
    /// When set, the runtime re-checks them and switches the object on as they
    /// pass — so "show this when the story is at X" is authored on the object
    /// itself rather than as a rule that has to remember what it last touched.
    /// Objects whose conditions are mutually exclusive therefore take turns
    /// automatically, with no cascade and no bookkeeping.
    /// </summary>
    [JsonProperty("activeConditions", Order = 21)]
    public List<NodeConditionDef> ActiveConditions { get; set; } = new();

    /// <summary>
    /// Whether the object is switched back OFF once
    /// <see cref="ActiveConditions"/> stop passing. True (the default) gates it
    /// continuously — the object is active exactly while the conditions hold.
    /// False latches it: it turns on the first time they pass and stays on,
    /// for one-way reveals. Ignored when there are no conditions.
    /// </summary>
    [JsonProperty("deactivateWhenUnmet", Order = 22)]
    public bool DeactivateWhenUnmet { get; set; } = true;

    /// <summary>
    /// Bind to an EXISTING GameObject instead of creating one. The runtime
    /// resolves <see cref="Name"/> (a bare name or a path) under this node's
    /// parent and applies only what's authored here — so a pack can reach into
    /// a scene it doesn't own, most usefully a vanilla level, without
    /// rebuilding the structure that's already there.
    /// <para/>
    /// A bound node always applies its <see cref="Components"/>,
    /// <see cref="ActiveConditions"/>, <see cref="Children"/> and
    /// <see cref="Npcs"/>, since those are additions either way. Everything
    /// that would otherwise CLOBBER the existing object is opt-in:
    /// <see cref="OverrideTransform"/> and <see cref="OverrideActive"/>. That
    /// way an untouched bound node is a pure no-op on the vanilla object.
    /// <para/>
    /// When the object can't be found the subtree is skipped with a warning
    /// rather than created — "bind" is a claim that it already exists, and
    /// silently creating one would mask a renamed or moved target.
    /// </summary>
    [JsonProperty("bind", Order = 23)]
    public bool Bind { get; set; } = false;

    /// <summary>Apply this node's position / rotation / scale to the bound
    /// object (as LOCAL values). Off = leave the existing transform alone.
    /// Only meaningful with <see cref="Bind"/>.</summary>
    [JsonProperty("overrideTransform", Order = 24)]
    public bool OverrideTransform { get; set; } = false;

    /// <summary>Apply this node's <see cref="StartActive"/> to the bound
    /// object. Off = leave it however the scene had it. Only meaningful with
    /// <see cref="Bind"/> — and unnecessary when
    /// <see cref="ActiveConditions"/> are driving the object.</summary>
    [JsonProperty("overrideActive", Order = 25)]
    public bool OverrideActive { get; set; } = false;

    /// <summary>
    /// Make this object a copy of one of the game's: the path of the original
    /// in the game's scene, as <c>5_Levels/5_MyRoom/PlayerRoom_ButtonCanvas</c>
    /// or <c>6_Effects/CFXR2 Expression Loving (Timed)</c>, switched on or not.
    /// The copy is made each time the game loads, as places are, under this
    /// node's parent - or beside the original, with <see cref="CopyBeside"/>.
    /// <para/>
    /// From there it is treated like a <see cref="Bind">bound</see> object: it
    /// keeps the place, size and on/off it was copied with unless
    /// <see cref="OverrideTransform"/> / <see cref="OverrideActive"/> say
    /// otherwise, its children with Bind reach the copy's own children by name
    /// (to move a button, soften a parallax), and new children are added to it.
    /// Until 1.8.3 a pack could create objects or change the game's, never copy
    /// one - a host mod copied them in code, and a pack without it lost them.
    /// </summary>
    [JsonProperty("copyOf", Order = 26)]
    public string CopyOf { get; set; } = "";

    /// <summary>Put the copy beside its original, under the original's parent,
    /// instead of in this place - for something that is not the place's, like
    /// an effect the pack's dialogues switch on by its path.</summary>
    [JsonProperty("copyBeside", Order = 27)]
    public bool CopyBeside { get; set; }

    /// <summary>The colour this object's particles start in, as hex RGB or
    /// RGBA - on a copy or a bound object that has particles (the game's
    /// effects). Its own particle system only: a part of it with particles of
    /// its own takes a child node of its own.</summary>
    [JsonProperty("particleColor", Order = 28)]
    public string ParticleColor { get; set; } = "";

    /// <summary>Apply <see cref="ParallaxStrength"/> to the parallax the
    /// object already has - a bound or copied one that drifts with the mouse,
    /// softened or strengthened. Off (the default) leaves it as the game made
    /// it; an object with no parallax is left alone either way.</summary>
    [JsonProperty("overrideParallax", Order = 29)]
    public bool OverrideParallax { get; set; }

    /// <summary>
    /// A 2D light on this object (1.10.0), or null for none. On an object the
    /// pack makes, the light is made with it. On a bound one (the template
    /// level's light in a pack place, a lamp of the game's in a vanilla
    /// extension) the editor seeds it from the catalog (<see cref="VanillaDelta.Rebase"/>)
    /// and the manifest carries it only when it differs: the game's light is
    /// then given every setting here and keeps the rest (its layers, shadows).
    /// </summary>
    [JsonProperty("light", Order = 30, NullValueHandling = NullValueHandling.Ignore)]
    public LightDef? Light { get; set; }

    /// <summary>Switch off the light the bound object already has (a lamp of
    /// the game's, the template level's light) - the object itself stays.
    /// Only meaningful with <see cref="Bind"/> or a copy.</summary>
    [JsonProperty("removeLight", Order = 31)]
    public bool RemoveLight { get; set; }

    /// <summary>
    /// An effect this object plays (1.10.0, the author: "some effects are actual level-related ones, similar to
    /// the seagulls we offer for Places. Do you think we could implement those options for Places too?"), or null
    /// for none: one of the FX tab's templates, at the object, shown while the object is - with its place, and by
    /// its own conditions. Its key, name and when-it-plays are the object's own, so none is written.
    /// </summary>
    [JsonProperty("effect", Order = 32, NullValueHandling = NullValueHandling.Ignore)]
    public EffectDef? Effect { get; set; }

    /// <summary>
    /// The blink given to one of the game's objects (2.0.0, the game's people on the NPCs tab): a closed-eyes picture
    /// laid over its own, as an NPC's of the pack's. Null for none; only read with <see cref="Bind"/> - a character of
    /// the pack's has its blink on its NPC.
    /// </summary>
    [JsonProperty("blink", Order = 35, NullValueHandling = NullValueHandling.Ignore)]
    public NpcBlinkDef? Blink { get; set; }

    // ── What a bound object's own picture fields give the game's (2.0.0, Arco: "change everything about the vanilla
    //    game"). Until then they were shown on a bound object and did nothing: neither written nor read by the plugin.

    /// <summary>The game's object drawn with a picture of the pack's.</summary>
    [JsonIgnore]
    public bool GivesPicture => Bind && !string.IsNullOrWhiteSpace(Sprite);

    /// <summary>The game's object moved by a mask of the pack's, through the level's pass or the characters' jiggle, in
    /// place of whatever moved it in the game.</summary>
    [JsonIgnore]
    public bool GivesMovement => Bind && MaskMeans is MaskLevel or MaskJiggle;

    /// <summary>The game's object blinks.</summary>
    [JsonIgnore]
    public bool GivesBlink => Bind && !string.IsNullOrWhiteSpace(Blink?.Sprite);

    /// <summary>The light the game's object has, as the catalog read it: null
    /// for an object the pack makes, or one of the game's with no light.</summary>
    [JsonIgnore]
    public LightDef? BaselineLight => Baseline?.ComponentValues
        .Where(c => c.Type == "Light2D").Select(c => LightDef.FromCatalog(c.Params)).FirstOrDefault(l => l != null);

    /// <summary>A copy of one of the game's objects (and not bound, which
    /// takes precedence: a bound object is the original itself).</summary>
    [JsonIgnore]
    public bool IsCopy => !Bind && !string.IsNullOrWhiteSpace(CopyOf);

    /// <summary>Keeps what it finds: an object already there, or one copied -
    /// either way the pack applies only what it changes.</summary>
    [JsonIgnore]
    public bool KeepsWhatItFinds => Bind || IsCopy;

    /// <summary>
    /// Absolute path to this object's EXTRACTED vanilla art, filled in when a
    /// vanilla extension is seeded from the catalog. Preview-only and never
    /// serialized — it's a machine-local path, and the sprite belongs to the
    /// object already in the scene, not to the pack. Kept separate from
    /// <see cref="Sprite"/> so un-binding a node can't leak it into the
    /// manifest.
    /// </summary>
    [JsonIgnore]
    public string VanillaArtPath { get; set; } = "";

    /// <summary>What the preview should draw: the pack's own sprite when there
    /// is one, otherwise the extracted vanilla art.</summary>
    [JsonIgnore]
    public string PreviewSprite => !string.IsNullOrWhiteSpace(Sprite) ? Sprite : VanillaArtPath;

    /// <summary>
    /// The vanilla object this node was seeded from, when it came from the
    /// extracted catalog. Never serialized — it's editor state — but it's what
    /// lets the editor say "this differs from vanilla" WHILE you're editing,
    /// rather than only discovering it at save time when the override flags get
    /// computed.
    /// </summary>
    [JsonIgnore]
    public VanillaLevelCatalog.Node? Baseline { get; set; }

    /// <summary>
    /// The name of that object of the game's, in the editor's own copies of the pack only (an undo step, a
    /// record copied; never in the file - see VanillaPlaceExtensionDef.Working). A row renamed, or told it
    /// is no longer the game's, is still the row that was filled in from that object: read back, it is found
    /// by this, and the game's object is not filled in a second time beside it (1.10.0).
    /// </summary>
    [JsonProperty("baselineName", Order = 98)]
    public string? BaselineName { get; set; }

    public bool ShouldSerializeBaselineName() => !string.IsNullOrEmpty(BaselineName) && !WritingTheFile;

    /// <summary>True for the forced NPCs-container node.</summary>
    [JsonIgnore]
    public bool IsNpcRoot => Role == RoleNpcRoot;

    // ── Serialization ─────────────────────────────────────────────────────
    //
    // A bound node is a DELTA against an object that already exists, so it only
    // writes what it actually applies. Without this the manifest would carry a
    // full transform and startActive for every bound node — inert at runtime
    // (the builder skips them) but reading as though the node sets them, which
    // is exactly the confusion binding exists to avoid. For an ordinary
    // create-a-GameObject node every one of these is true, so nothing changes.

    /// <summary>
    /// True only while a MANIFEST WRITE is in flight.
    /// <para/>
    /// Reducing a bound node to its delta is right for the file and wrong for
    /// everything else, because Newtonsoft honours <c>ShouldSerialize*</c> on
    /// every serialize — including the one behind undo snapshots
    /// (<see cref="PackRepository.Serialize"/>). Ungated, an undo/redo round-trip
    /// silently dropped x/y/scale/sprite/sortingOrder/startActive from every
    /// bound node and restored them as CLR defaults: position 0, scale 1. Same
    /// for any other in-memory round-trip.
    /// <para/>
    /// So the delta is opt-in per serialization, via <see cref="SaveScope"/>.
    /// Thread-static because it is scoped state, not configuration.
    /// </summary>
    [ThreadStatic] private static bool _pruningForSave;

    /// <summary>Mark the enclosing serialization as a manifest write, so bound
    /// nodes reduce to their delta. Dispose restores the previous state.</summary>
    public static IDisposable SaveScope() => new DeltaScope();

    /// <summary>Whether what is being written now is the pack's file (see <see cref="SaveScope"/>), rather
    /// than the editor's own copy of the pack - an undo step, a record copied.</summary>
    internal static bool WritingTheFile => _pruningForSave;

    private sealed class DeltaScope : IDisposable
    {
        private readonly bool _previous;
        public DeltaScope() { _previous = _pruningForSave; _pruningForSave = true; }
        public void Dispose() => _pruningForSave = _previous;
    }

    /// <summary>Whether a bind-gated field may be omitted right now. Outside a
    /// save the answer is always no — fidelity beats brevity everywhere the
    /// output is read back into the editor.</summary>
    private static bool MayOmit(bool isDelta) => !_pruningForSave || isDelta;

    /// <summary>True when this node applies its own transform — always for a
    /// created object, opt-in for a bound or copied one.</summary>
    [JsonIgnore]
    public bool AppliesTransform => !KeepsWhatItFinds || OverrideTransform;

    /// <summary>True when this node owns renderer-ish properties (sprite,
    /// sorting, alpha, mask, parallax). A bound or copied node never does —
    /// those belong to the object that's already there, or was copied - save
    /// the picture, mask and blink a bound one is given
    /// (<see cref="GivesPicture"/>).</summary>
    [JsonIgnore]
    public bool AppliesOwnVisuals => !KeepsWhatItFinds;

    // Bind-gated: omitted only when writing the manifest. See MayOmit.
    public bool ShouldSerializeSprite() => MayOmit(AppliesOwnVisuals || GivesPicture);
    public bool ShouldSerializeX() => MayOmit(AppliesTransform);
    public bool ShouldSerializeY() => MayOmit(AppliesTransform);
    public bool ShouldSerializeRotationZ() => MayOmit(AppliesTransform) && RotationZ != 0f;
    public bool ShouldSerializeScaleX() => MayOmit(AppliesTransform) && ScaleX != 1f;
    public bool ShouldSerializeScaleY() => MayOmit(AppliesTransform) && ScaleY != 1f;
    public bool ShouldSerializeSortingOrder() => MayOmit(AppliesOwnVisuals);
    public bool ShouldSerializeParallaxDisabled() => MayOmit(AppliesOwnVisuals);
    // The settings only mean anything while the effect runs, so a node that
    // switched it off writes the switch alone rather than three dead values.
    // An unset strength is absence, not a number — see ParallaxStrength.
    public bool ShouldSerializeParallaxStrength() => ParallaxStrength.HasValue
        && (MayOmit(AppliesOwnVisuals) && !ParallaxDisabled || KeepsWhatItFinds && OverrideParallax);
    public bool ShouldSerializeParallaxReversed() => MayOmit(AppliesOwnVisuals) && !ParallaxDisabled && ParallaxReversed.HasValue;
    public bool ShouldSerializeParallaxIsUI() => MayOmit(AppliesOwnVisuals) && !ParallaxDisabled && ParallaxIsUI;
    public bool ShouldSerializeStartActive() => MayOmit(!KeepsWhatItFinds || OverrideActive);
    public bool ShouldSerializeStartAlpha() => MayOmit(AppliesOwnVisuals);
    public bool ShouldSerializeMask() => MayOmit(AppliesOwnVisuals || GivesMovement) && !string.IsNullOrEmpty(Mask);
    // Only what the mask alone would not say: a back layer's or a jiggle, or a kind that disagrees with the mask.
    public bool ShouldSerializeMaskKind() => MayOmit(AppliesOwnVisuals || GivesMovement) && !string.IsNullOrEmpty(MaskKind)
        && MaskKind != (string.IsNullOrEmpty(Mask) ? MaskNone : MaskLevel);
    public bool ShouldSerializeJiggle() => MayOmit(AppliesOwnVisuals || GivesMovement) && Jiggle != null && MaskKind == MaskJiggle;
    public bool ShouldSerializeBlink() => MayOmit(GivesBlink);
    // Value-defaulted: an omitted empty list or empty string reads back as
    // itself, so these are safe to drop on any serialization.
    public bool ShouldSerializeComponents() => Components.Count > 0;
    public bool ShouldSerializeChildren() => Children.Count > 0;
    public bool ShouldSerializeNpcs() => Npcs.Count > 0;
    public bool ShouldSerializeRole() => !string.IsNullOrEmpty(Role);
    public bool ShouldSerializeActiveConditions() => ActiveConditions.Count > 0;
    // Only meaningful alongside conditions — keeps unconditioned objects clean.
    // Gated too: it defaults to TRUE, so dropping it would flip an unticked box.
    public bool ShouldSerializeDeactivateWhenUnmet() => MayOmit(ActiveConditions.Count > 0);
    public bool ShouldSerializeBind() => Bind;
    // The override flags mean nothing without Bind or a copy, so they stay out
    // of the manifest for the ordinary create-a-GameObject case.
    public bool ShouldSerializeOverrideTransform() => MayOmit(KeepsWhatItFinds);
    public bool ShouldSerializeOverrideActive() => MayOmit(KeepsWhatItFinds);
    public bool ShouldSerializeCopyOf() => IsCopy;
    public bool ShouldSerializeCopyBeside() => IsCopy && CopyBeside;
    public bool ShouldSerializeParticleColor() => !string.IsNullOrWhiteSpace(ParticleColor);
    public bool ShouldSerializeOverrideParallax() => KeepsWhatItFinds && OverrideParallax;
    public bool ShouldSerializeRemoveLight() => KeepsWhatItFinds && RemoveLight;
}
