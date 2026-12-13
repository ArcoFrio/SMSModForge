using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// One level NPC — a posed character sprite that lives inside a place's
/// <c>NPCs</c> hierarchy rather than the bust manager. Structurally a slim
/// bust: a SpriteRenderer with the jiggle material (per-NPC mask + uniforms),
/// an optional eyes-closed <c>Blink</c> overlay that shares the parent's
/// material, an optional <c>Circle</c> shadow (a flat dark ellipse deformed
/// purely by its transform), and an optional <c>Wet</c> droplet particle
/// clone.
/// <para/>
/// The def is the reusable *look* of one pose/outfit variant. WHERE it
/// appears — level, chain path under <c>NPCs</c>, transform, initial
/// active state — is authored per-place as a <see cref="NpcPlacementDef"/>,
/// so the same variant can be placed in several rooms.
/// </summary>
public sealed class NpcDef
{
    /// <summary>Pack-local key placements reference. Required, unique.</summary>
    [JsonProperty("key", Order = 1)]
    public string Key { get; set; } = "newnpc";

    /// <summary>Editor-facing label. Falls back to <see cref="Key"/> when blank.</summary>
    [JsonProperty("displayName", Order = 2)]
    public string DisplayName { get; set; } = "";

    /// <summary>Relative path (from pack root) to the pose PNG. Any size —
    /// the runtime reads the image's own dimensions (100 px/unit).</summary>
    [JsonProperty("sprite", Order = 3)]
    public string Sprite { get; set; } = "";

    /// <summary>Relative path to the jiggle-mask PNG (R=bounce, G=wave,
    /// B=noise, A=intensity — same convention as bust masks).</summary>
    [JsonProperty("mask", Order = 4)]
    public string Mask { get; set; } = "";

    /// <summary>SpriteRenderer sorting order of the NPC itself. The reference
    /// NPCs sit at -1, under the level's props; their Blink is always this
    /// +1 and the shadow uses its own order below.</summary>
    [JsonProperty("sortingOrder", Order = 5)]
    public int SortingOrder { get; set; } = -1;

    /// <summary>Shader uniforms for the jiggle material. Same block busts
    /// use, and the same starting values (<see cref="NewNpcJiggle"/>).</summary>
    [JsonProperty("jiggle", Order = 6)]
    public JiggleParams Jiggle { get; set; } = NewNpcJiggle();

    [JsonProperty("blink", Order = 7)]
    public NpcBlinkDef Blink { get; set; } = new();

    [JsonProperty("shadow", Order = 8)]
    public NpcShadowDef Shadow { get; set; } = new();

    [JsonProperty("wet", Order = 9)]
    public NpcWetDef Wet { get; set; } = new();

    /// <summary>
    /// Mirror the pose downward as a floor reflection — the pattern several
    /// vanilla levels use, where an NPC carries a child holding the same sprite
    /// at scale (1, -1). Off by default; nothing about an NPC implies it wants
    /// one, and it costs a second renderer.
    /// </summary>
    [JsonProperty("reflection", Order = 10)]
    public NpcReflectionDef Reflection { get; set; } = new();

    /// <summary>
    /// The jiggle a new NPC starts with: the busts' (<see cref="JiggleParams.Defaults"/>), which is what each of its
    /// Default buttons puts back. Until after 1.10.1 it was the game's own NPC preset (4 / 0.02 / 2 / 12 / 2 / 0.06,
    /// pixel snap on) while the buttons put back the busts' values; the author chose the buttons' ("use the defaults
    /// that are currently set with the buttons"). Every NPC is saved with its whole jiggle, so one already made keeps
    /// its numbers.
    /// </summary>
    public static JiggleParams NewNpcJiggle() => JiggleParams.Defaults;
}

/// <summary>
/// The eyes-closed overlay child — non-positional properties only. Its
/// transform (offset) lives on the placement. Empty <see cref="Sprite"/> = no
/// Blink child. Shares the parent NPC's material so the jiggle lines up, and
/// renders one sorting step above it. Timing mirrors the vanilla component.
/// </summary>
public sealed class NpcBlinkDef
{
    /// <summary>Relative path to the eyes-closed PNG. Blank = no blink.</summary>
    [JsonProperty("sprite", Order = 1)]
    public string Sprite { get; set; } = "";

    /// <summary>Shortest time the eyes stay open, in seconds.</summary>
    [JsonProperty("minWait", Order = 2)]
    public float MinWait { get; set; } = 2f;

    /// <summary>Longest time the eyes stay open.</summary>
    [JsonProperty("maxWait", Order = 3)]
    public float MaxWait { get; set; } = 5f;

    /// <summary>How long the eyes stay closed per blink.</summary>
    [JsonProperty("hold", Order = 4)]
    public float Hold { get; set; } = 0.2f;
}

/// <summary>
/// A downward mirror of the pose, standing in for a reflection on a wet or
/// polished floor. Reproduces what vanilla levels do by hand: a child of the
/// NPC holding the same sprite, flipped on Y.
/// </summary>
public sealed class NpcReflectionDef
{
    [JsonProperty("enabled", Order = 1)]
    public bool Enabled { get; set; } = false;

    /// <summary>How visible the mirrored copy is. Defaulted to what the game's
    /// own NPCCoreReflectionMat uses (_Alpha 0.58), so an untouched reflection
    /// matches the ones already in the levels.</summary>
    [JsonProperty("alpha", Order = 2)]
    public float Alpha { get; set; } = 0.58f;

    /// <summary>
    /// Tint applied to the mirrored copy. Defaulted to the muted mauve the
    /// game's own street reflections use (#AD92AA on Downtown's) — a reflection
    /// takes the colour of what it's lying on, so an untinted one reads as a
    /// second character rather than something on the pavement.
    /// </summary>
    [JsonProperty("tint", Order = 3)]
    public string Tint { get; set; } = "#AD92AA";

    /// <summary>
    /// Extra vertical nudge, in the NPC's local units, on top of the automatic
    /// placement.
    /// <para/>
    /// The mirror is dropped a full pose height by itself, so its top edge meets
    /// the body's bottom edge whatever size the pose is — mirroring alone would
    /// flip it within its own box and leave it sitting on the character. Vanilla
    /// levels write that height out by hand (Downtown's five carry -2.16 to
    /// -2.46, all close to their sprite heights); deriving it means a pose of any
    /// size lands right with this left at zero.
    /// </summary>
    [JsonProperty("offsetY", Order = 4)]
    public float OffsetY { get; set; } = 0f;

    /// <summary>Sorting order for the mirrored copy. Vanilla puts these in FRONT
    /// of the body — Downtown's bodies sit at -9 and their reflections at 0 —
    /// which is what makes them read as lying on the floor.</summary>
    [JsonProperty("sortingOrder", Order = 5)]
    public int SortingOrder { get; set; } = 0;
}

/// <summary>
/// The soft floor shadow — a procedurally generated dark circle — non-positional
/// properties only. Its transform (offset / rotation / squash) lives on the
/// placement, since the shadow lies differently under each posed instance.
/// </summary>
public sealed class NpcShadowDef
{
    [JsonProperty("enabled", Order = 1)]
    public bool Enabled { get; set; } = true;

    /// <summary>RGBA tint of the circle. Reference shadows are half-transparent black.</summary>
    [JsonProperty("color", Order = 2)]
    public string Color { get; set; } = "#00000082";

    /// <summary>Sorting order — well under the NPC so it never overlaps limbs.</summary>
    [JsonProperty("sortingOrder", Order = 3)]
    public int SortingOrder { get; set; } = -3;
}

/// <summary>
/// The "Wet" droplet particle child, cloned from the same vanilla source busts
/// use — non-positional properties only. Its emitter transform lives on the
/// placement. Off = the child isn't built at all.
/// </summary>
public sealed class NpcWetDef
{
    /// <summary>
    /// Whether the droplet child is built at all. Off by default.
    /// <para/>
    /// It used to default on, inherited from the bust prototype the particle
    /// system is cloned from — but a bust that wants droplets is a swim or
    /// shower variant, and an NPC is usually a dressed figure standing in a
    /// room, where the effect reads as rain indoors. The reference pack bears
    /// that out: 30 of its 33 NPCs turn this off, so the default was wrong for
    /// all but a handful and every one of them had to be corrected by hand.
    /// <para/>
    /// Safe to flip: this property has no ShouldSerialize, so it is always
    /// written out. Every pack authored before this carries an explicit
    /// <c>"enabled"</c> and keeps exactly the behaviour it had — only newly
    /// added NPCs see the new default.
    /// </summary>
    [JsonProperty("enabled", Order = 1)]
    public bool Enabled { get; set; } = false;

    /// <summary>Whether the particle GameObject starts active.</summary>
    [JsonProperty("startActive", Order = 2)]
    public bool StartActive { get; set; } = true;

    // How its drops look (after 1.10.0, the author: "NPC sets them, placements can change"): every placement of the
    // NPC starts from these, and one set on a placement (WetEffectDef) changes that placed character alone. Each
    // optional: absent, the game's own. The box and the shower's top and floor are the room's - the placement's.

    /// <summary>Which of the game's two wet effects: absent the wet (Anna's towel), "shower" the bathroom's.</summary>
    [JsonProperty("kind", Order = 3, NullValueHandling = NullValueHandling.Ignore)] public string? Kind { get; set; }

    /// <summary>A colour (#RRGGBB or #RRGGBBAA) the game's drop colour is multiplied by.</summary>
    [JsonProperty("tint", Order = 4, NullValueHandling = NullValueHandling.Ignore)] public string? Tint { get; set; }

    /// <summary>Times the game's drops a second.</summary>
    [JsonProperty("amount", Order = 5, NullValueHandling = NullValueHandling.Ignore)] public float? Amount { get; set; }

    /// <summary>Times the game's drop size.</summary>
    [JsonProperty("size", Order = 6, NullValueHandling = NullValueHandling.Ignore)] public float? Size { get; set; }

    /// <summary>Times the game's fall.</summary>
    [JsonProperty("fall", Order = 7, NullValueHandling = NullValueHandling.Ignore)] public float? Fall { get; set; }
}
