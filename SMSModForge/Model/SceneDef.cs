using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// Override mode for a scene's sound. The vanilla scene prototype carries a
/// <c>Trigger</c> on the root GO that plays a positional audio clip on
/// activation. Pack scenes can drop that trigger and instead emit a named
/// GC2 signal — <c>kiss</c> or <c>flash</c> — when activated. <see cref="None"/>
/// keeps the cloned trigger intact (rarely what authors want, but available
/// for the case where the prototype's default sound is fine).
/// </summary>
[JsonConverter(typeof(Newtonsoft.Json.Converters.StringEnumConverter))]
public enum SceneSoundMode
{
    /// <summary>No override — keep whatever the cloned prototype carries.</summary>
    None,

    /// <summary>Strip the prototype trigger and emit the <c>kiss</c> signal on activation.</summary>
    Kiss,

    /// <summary>Strip the prototype trigger and emit the <c>flash</c> signal on activation.</summary>
    Flash,

    /// <summary>Strip the prototype trigger and stay silent.</summary>
    Silent,
}

/// <summary>
/// One CG / story scene authored by a pack. At runtime the plugin clones a
/// vanilla scene prototype under <c>4_CG_Manager-Sexy</c>, swaps its
/// <c>Core/Art</c> sprite (the actual scene art) and its <c>Core</c> sprite
/// (the frame), and replaces the prototype's audio trigger per
/// <see cref="Sound"/>.
/// <para/>
/// Pack scenes are kept inactive at build time; dialogue actions
/// (<c>ActivateScene</c> / <c>DeactivateAllScenes</c>) drive
/// <see cref="UnityEngine.GameObject.SetActive(bool)"/> at runtime.
/// </summary>
public sealed class SceneDef
{
    /// <summary>
    /// The game's scene this entry changes in place (1.9.0), by where it sits -
    /// <c>4_CG_Manager-Sexy/AmeliaStretching</c> - or null for a scene of the
    /// pack's own.
    /// <para/>
    /// Such an entry builds nothing: the game's own object is dressed where it
    /// stands, keeping its name and every component, and whatever the entry
    /// leaves empty stays the game's - an empty picture keeps the game's
    /// picture, no frame keeps its frame, <see cref="SceneSoundMode.None"/> its
    /// sound. The game shows it when it always did; a pack can also show it by
    /// its key, as it shows one of its own.
    /// <para/>
    /// Empty, not null, while the author has added one and not picked which:
    /// it is still one of the game's scenes, and stays one through an undo or a
    /// save, rather than turning into a scene of the pack's own with no picture.
    /// <para/>
    /// A plugin older than 1.9.0 does not know the field and takes the entry for
    /// a scene of the pack's own, leaving the game's scene as it is: with no
    /// picture it skips the entry, with one it builds a scene of the pack's own
    /// from it, which the game never shows but the pack's own actions showing it
    /// by its key do.
    /// </summary>
    [JsonProperty("source", Order = 0, NullValueHandling = NullValueHandling.Ignore)]
    public string? Source { get; set; }

    /// <summary>Whether this entry changes one of the game's scenes, chosen or
    /// not yet.</summary>
    [JsonIgnore]
    public bool IsGameScene => Source != null;

    /// <summary>
    /// Pack-local key. Used to address the scene from a dialogue action
    /// (<c>ActivateScene</c> takes <c>scene = &lt;key&gt;</c>). Becomes the
    /// scene GO name at runtime, prefixed with the pack id so two packs
    /// can both define a "kiss01" without colliding.
    /// </summary>
    [JsonProperty("key", Order = 1)]
    public string Key { get; set; } = "scene1";

    /// <summary>Human-facing label shown in the editor's scene list.</summary>
    [JsonProperty("displayName", Order = 2)]
    public string DisplayName { get; set; } = "New Scene";   // English on purpose: the value a pack file without one loads with, which must be the same in every language.

    /// <summary>
    /// Relative path (from pack root) to the scene-art PNG. Mapped onto the
    /// cloned prototype's <c>Core/Art</c> SpriteRenderer at load time —
    /// matches the host mod <c>CreateNewPicScene</c> behaviour. Mutually
    /// exclusive with <see cref="ExternalSpritePath"/>; pack-relative wins
    /// when both are non-empty.
    /// </summary>
    [JsonProperty("sceneSprite", Order = 3)]
    public string SceneSprite { get; set; } = "";

    /// <summary>
    /// Absolute on-disk path to the scene-art PNG. Transitional fallback
    /// for packs porting the host mod content without copying the 135 CG
    /// PNGs into the pack folder. The pack manifest can reference
    /// <c>the host mod's external scene-asset folder</c>
    /// directly. Long-term, prefer <see cref="SceneSprite"/> for
    /// self-contained packs.
    /// </summary>
    [JsonProperty("externalSpritePath", Order = 31, NullValueHandling = NullValueHandling.Ignore)]
    public string? ExternalSpritePath { get; set; }

    /// <summary>
    /// Frame source — exactly one of <see cref="VanillaFrame"/> or
    /// <see cref="CustomFrameSprite"/> should be non-empty.
    /// </summary>
    /// <remarks>
    /// Stable name from <see cref="VanillaFrames"/>. When set, the plugin
    /// loads the matching PNG from its own <c>VanillaFrames\</c> resource
    /// folder (shipped alongside the plugin DLL) and assigns it to the
    /// cloned scene's <c>Core</c> SpriteRenderer.
    /// </remarks>
    [JsonProperty("vanillaFrame", Order = 4, NullValueHandling = NullValueHandling.Ignore)]
    public string? VanillaFrame { get; set; }

    /// <summary>
    /// Relative path (from pack root) to a custom frame PNG. When non-empty
    /// this takes precedence over <see cref="VanillaFrame"/> — the runtime
    /// loads the file from disk and assigns it to the cloned scene's
    /// <c>Core</c> SpriteRenderer.
    /// </summary>
    [JsonProperty("customFrameSprite", Order = 5, NullValueHandling = NullValueHandling.Ignore)]
    public string? CustomFrameSprite { get; set; }

    /// <summary>
    /// How the scene's audio behaves on activation. See <see cref="SceneSoundMode"/>.
    /// Defaults to <see cref="SceneSoundMode.Silent"/> — the prototype's audio is
    /// rarely the right fit for a pack-authored scene.
    /// <para/>
    /// One of the game's scenes is added with <see cref="SceneSoundMode.None"/>,
    /// its own sound, and always written: the default a missing value loads
    /// with is Silent, which would quietly take its sound away.
    /// </summary>
    [JsonProperty("sound", Order = 6)]
    public SceneSoundMode Sound { get; set; } = SceneSoundMode.Silent;

    /// <summary>
    /// A sound played as the scene appears instead of <see cref="Sound"/>'s (2026-12-08): one of the pack's
    /// sounds or one of the game's, by name, as Play SFX takes it. Null: <see cref="Sound"/> says. See
    /// <see cref="SMSModForge.Shared.SceneShow"/>.
    /// </summary>
    [JsonProperty("soundClip", Order = 6, NullValueHandling = NullValueHandling.Ignore)]
    public string? SoundClip { get; set; }

    /// <summary>
    /// The effect shown as the scene appears (2026-12-08): an FX template (<c>vanilla:pinkFlash</c>, one of the
    /// game's effects) or one of the pack's effects by key; empty for none. Null: the one <see cref="Sound"/>'s
    /// signal shows, as before - Kiss the pink flash, Flash the camera's. See
    /// <see cref="SMSModForge.Shared.SceneShow"/>.
    /// </summary>
    [JsonProperty("effect", Order = 6, NullValueHandling = NullValueHandling.Ignore)]
    public string? Effect { get; set; }

    /// <summary>
    /// Whether showing this scene counts as taking a Starmaker photo.
    /// <para/>
    /// The game's photos live under <c>4_CG_Manager-Photos</c>, and each is a
    /// GameObject whose own trigger, on being switched on, records the photo
    /// and switches on <c>PhotoBonus</c> — which is where everything a photo
    /// pays out is worked out: Anna's mood deciding whether the shot came out
    /// good or bad, the photography traits, the camera and lens the player
    /// owns, the adverts running, the skill tree, the day's income and the
    /// photo counts. A pack scene is cloned from a different prototype,
    /// <c>4_CG_Manager-Sexy</c>, which carries none of that, so showing one has
    /// never been a photo in any sense the game recognises.
    /// <para/>
    /// Ticking this puts a scene through the game's own payout when it is shown
    /// - not a copy of it - so everything above applies to it exactly as it
    /// does to one of the game's photos, and keeps applying when the game
    /// changes any of it.
    /// <para/>
    /// Off by default and deliberately per scene. Most scenes are not photos:
    /// a pack whose scenes are story CGs would have every one of them paying
    /// out followers and raising the day's income, which is not a setting
    /// anybody would think to go and turn off.
    /// </summary>
    [JsonProperty("starmakerPhoto", Order = 7, DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool StarmakerPhoto { get; set; }

    /// <summary>
    /// Whether an animated scene repeats.
    /// <para/>
    /// True by default, because a scene stays on screen while the player reads
    /// past it and an animation that stops is nearly always a mistake. A
    /// one-shot holds its last frame rather than disappearing.
    /// <para/>
    /// Means nothing for a still, and is not written for one.
    /// </summary>
    [JsonProperty("loop", Order = 7)]
    public bool Loop { get; set; } = true;

    public bool ShouldSerializeLoop() => IsAnimated && !Loop;

    /// <summary>
    /// How loud a video's own sound track plays, from 0 to 1.
    /// <para/>
    /// Only meaningful for a video that HAS one — the editor reads that from
    /// the file and shows the slider accordingly, so this is never a control
    /// over nothing. Full volume by default: a video with sound was given one
    /// on purpose.
    /// </summary>
    [JsonProperty("volume", Order = 8)]
    public float Volume { get; set; } = 1f;

    public bool ShouldSerializeVolume()
        => SMSModForge.Shared.MediaKinds.KindOf(SceneSprite ?? "")
               == SMSModForge.Shared.MediaKinds.Video
           && Volume < 1f;

    /// <summary>Whether this scene moves — decided by the extension of the art
    /// the author picked, which is the thing they control.</summary>
    [JsonIgnore]
    public bool IsAnimated => SMSModForge.Shared.MediaKinds.IsAnimated(SceneSprite ?? "");

    /// <summary>Whether it is a video specifically, which is the only kind
    /// that can carry sound.</summary>
    [JsonIgnore]
    public bool IsVideo => SMSModForge.Shared.MediaKinds.KindOf(SceneSprite ?? "")
                           == SMSModForge.Shared.MediaKinds.Video;
}
