using System.Collections.Generic;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// One pack-authored wallpaper for the in-game PC. The runtime clones
/// the vanilla base wallpaper (under <c>Desktop/Wallpaper/Wallpaper (0)</c>)
/// and its selector button (under <c>Wallpaperselection/UI_Core/List/WallpaperButton (0)</c>),
/// swaps both sprites to <see cref="SpritePath"/>, and gates the button's
/// visibility on a pack condition.
/// <para/>
/// Mirrors the host mod's <c>Wallpaper.CreateWallpaper</c> pattern. Pack
/// wallpapers live as siblings of the vanilla ones in the same panel —
/// the player picks them the same way they pick vanilla wallpapers.
/// </summary>
public sealed class WallpaperDef : IWallpaperPicture
{
    /// <summary>
    /// Pack-local key. Becomes the wallpaper GO name at runtime
    /// (prefixed with the pack id so two packs can both define a
    /// <c>"swimsuit"</c> without colliding).
    /// </summary>
    [JsonProperty("key", Order = 1)]
    public string Key { get; set; } = "wallpaper1";

    /// <summary>Human-facing label shown in the editor's wallpaper list.</summary>
    [JsonProperty("displayName", Order = 2)]
    public string DisplayName { get; set; } = "New Wallpaper";   // English on purpose: the value a pack file without one loads with, which must be the same in every language.

    /// <summary>
    /// Relative path (from pack root) to the wallpaper: a still, or - 2.0.0 -
    /// a GIF or a video (<see cref="Shared.MediaKinds"/>). Stretched over the
    /// whole screen, whatever its shape; the game's are 1920×1080.
    /// </summary>
    [JsonProperty("spritePath", Order = 3, NullValueHandling = NullValueHandling.Ignore)]
    public string? SpritePath { get; set; }

    /// <summary>
    /// Legacy second place for the picture, read only (2.0.0): packs once
    /// borrowed the old mod's files by their full path. On load
    /// <c>PackMigration.WallpapersWithOnePicture</c> makes it the
    /// <see cref="SpritePath"/> where that has none, and takes it out.
    /// </summary>
    [JsonProperty("externalSpritePath", Order = 4, NullValueHandling = NullValueHandling.Ignore)]
    public string? ExternalSpritePath { get; set; }

    /// <summary>
    /// Legacy single-condition gate. Older packs carried one condition
    /// object here; on load it's folded into <see cref="UnlockConditions"/>
    /// (see the deserialize hook below) and the field is nulled so writes
    /// always emit the list form. Never authored anymore.
    /// </summary>
    [JsonProperty("unlockCondition", Order = 5, NullValueHandling = NullValueHandling.Ignore)]
    public NodeConditionDef? UnlockCondition { get; set; }

    /// <summary>
    /// Gate for the selector button's visibility — the standard condition
    /// list (AND semantics, group support, same vocabulary as everywhere
    /// else). Re-evaluated each frame by the runtime; while it fails the
    /// button is hidden (matches the host mod's <c>SetActive(Event_Seen…)</c>
    /// pattern). Empty = always visible.
    /// </summary>
    [JsonProperty("unlockConditions", Order = 6)]
    public List<NodeConditionDef> UnlockConditions { get; set; } = new();
    public bool ShouldSerializeUnlockConditions() => UnlockConditions.Count > 0;

    /// <summary>
    /// The game's wallpaper this one changes (2.0.0), by its object's name - "Wallpaper (8)", <see cref="GameWallpapers"/>.
    /// Null: a wallpaper of the pack's own, added after the game's. A change leaves what it does not say: no picture keeps
    /// the game's, and its conditions are on top of the game's own lock.
    /// </summary>
    [JsonProperty("changes", Order = 7, NullValueHandling = NullValueHandling.Ignore)]
    public string? Changes { get; set; }

    /// <summary>With <see cref="Changes"/>: the game's wallpaper is never offered.</summary>
    [JsonProperty("hidden", Order = 8, DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool Hidden { get; set; }

    /// <summary>With <see cref="Changes"/>: offered whether or not the game's story has unlocked it.</summary>
    [JsonProperty("ignoreLock", Order = 9, DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool IgnoreLock { get; set; }

    // ── What it does while it is up (2.0.0, Arco's visual round 2: "I definitely want more options there") ──

    /// <summary>With a video: how loud its own sound is, 0 to 1. Not said: silent.</summary>
    [JsonProperty("videoVolume", Order = 10, DefaultValueHandling = DefaultValueHandling.Ignore)]
    public double VideoVolume { get; set; }

    /// <summary>Other pictures while their conditions hold; the first that does.</summary>
    [JsonProperty("pictures", Order = 11)]
    public List<WallpaperPictureDef> Pictures { get; set; } = new();
    public bool ShouldSerializePictures() => Pictures.Count > 0;

    /// <summary>
    /// How far the picture goes with the mouse at the edge of the screen, in pixels of the game's 1920; half as far up and
    /// down, as the game's rooms do. Above 0 it goes the other way from the mouse, as the rooms' do; below 0 with it.
    /// It is drawn just enough larger for its edges to stay out of sight.
    /// </summary>
    [JsonProperty("move", Order = 12, DefaultValueHandling = DefaultValueHandling.Ignore)]
    public double Move { get; set; }

    /// <summary>Relative path (from pack root) to the mask of what jiggles, painted as a character's. None: nothing does.</summary>
    [JsonProperty("jiggleMask", Order = 13, NullValueHandling = NullValueHandling.Ignore)]
    public string? JiggleMask { get; set; }

    /// <summary>How it jiggles; not said: a character's way, less of it (<see cref="Shared.WallpaperMotion"/>).</summary>
    [JsonProperty("jiggle", Order = 14, NullValueHandling = NullValueHandling.Ignore)]
    public JiggleParams? Jiggle { get; set; }

    /// <summary>Pictures over it, under the icons, from the back.</summary>
    [JsonProperty("layers", Order = 15)]
    public List<WallpaperLayerDef> Layers { get; set; } = new();
    public bool ShouldSerializeLayers() => Layers.Count > 0;

    /// <summary>The PC's desktop while it is up.</summary>
    [JsonProperty("desktop", Order = 16, NullValueHandling = NullValueHandling.Ignore)]
    public DesktopLookDef? Desktop { get; set; }

    /// <summary>The sound played as the player puts it up: one of the pack's effects by its key, or one of the game's by
    /// its name.</summary>
    [JsonProperty("sound", Order = 17, NullValueHandling = NullValueHandling.Ignore)]
    public string? Sound { get; set; }

    /// <summary>The track played while the PC is open with it up: one of the pack's by its key, or one of the game's by
    /// its name. The room's music waits and goes on from where it was.</summary>
    [JsonProperty("music", Order = 18, NullValueHandling = NullValueHandling.Ignore)]
    public string? Music { get; set; }

    /// <summary>Every file of the pack's it names, and where in it: "pictures[0].spritePath". An empty one is there only
    /// where it is something left out - its own picture, another picture's, a layer's - and not a mask, which is a choice.</summary>
    public IEnumerable<(string? Path, string Where)> Files()
    {
        yield return (SpritePath, "spritePath");
        if (!string.IsNullOrWhiteSpace(JiggleMask)) yield return (JiggleMask, "jiggleMask");
        for (int i = 0; i < Pictures.Count; i++) yield return (Pictures[i].SpritePath, $"pictures[{i}].spritePath");
        for (int i = 0; i < Layers.Count; i++)
        {
            yield return (Layers[i].SpritePath, $"layers[{i}].spritePath");
            if (!string.IsNullOrWhiteSpace(Layers[i].JiggleMask)) yield return (Layers[i].JiggleMask, $"layers[{i}].jiggleMask");
        }
        foreach (var icon in Desktop?.Pictures ?? new List<DesktopIconDef>())
            if (!string.IsNullOrWhiteSpace(icon.SpritePath)) yield return (icon.SpritePath, $"desktop.pictures[{icon.Icon}].spritePath");
    }

    [System.Runtime.Serialization.OnDeserialized]
    internal void OnDeserializedMigrateUnlock(System.Runtime.Serialization.StreamingContext _)
    {
        // Promote the legacy single condition to the list so the rest of
        // the editor sees one canonical field; drop the legacy slot so a
        // re-save emits only the list form.
        if (UnlockCondition != null)
        {
            UnlockConditions.Insert(0, UnlockCondition);
            UnlockCondition = null;
        }
    }
}
