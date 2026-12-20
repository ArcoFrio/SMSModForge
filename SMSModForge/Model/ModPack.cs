using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace SMSModForge.Model;

/// <summary>
/// Root document of a mod pack. One per folder under
/// <c>BepInEx\plugins\the host mod\ModPacks\&lt;packId&gt;\modpack.json</c>.
/// <para/>
/// A pack carries every modular content slice for one mod author bundle:
/// busts, places, and (future) dialogues. Loaders should ignore unknown keys
/// so v1 readers tolerate v2+ additions. The legacy filename
/// <c>bustpack.json</c> with schema <c>smsbustforge/bustpack/v1</c> is still
/// accepted on read for packs authored before the rename.
/// </summary>
public sealed class ModPack
{
    /// <summary>
    /// Schema marker. Bump when making breaking changes. Loaders should reject
    /// packs with a higher major version than they understand.
    /// </summary>
    [JsonProperty("$schema", Order = 0)]
    public string Schema { get; set; } = "smsmodforge/modpack/v1";

    /// <summary>
    /// Unique identifier for the pack — also the folder name. Used to namespace
    /// every authored key (outfits and places) at load time so two packs can
    /// both define a "newgirl" or "beach" key without colliding.
    /// </summary>
    /// <summary>
    /// Validation issues this author has decided not to hear about: either a
    /// whole code (<c>art.bustSize</c>) or one occurrence of it
    /// (<c>art.bustSize@characters[Anna].outfits[swim].baseSprite</c>).
    /// <para/>
    /// Stored in the pack rather than as an editor preference because the
    /// judgement is about the pack's own content — "yes, this bust is meant to
    /// be that size" — and anyone else opening the pack should not have to
    /// make it again. The game never reads it.
    /// </summary>
    [JsonProperty("ignoredIssues", Order = 98, NullValueHandling = NullValueHandling.Ignore)]
    public List<string> IgnoredIssues { get; set; } = new();

    public bool ShouldSerializeIgnoredIssues() => IgnoredIssues.Count > 0;

    /// <summary>
    /// The pack's own words the editor wrote by machine translation (2.1.0), by
    /// text key: a text typed in another language and moved into that
    /// language's translation gets its default words from Google. Each is
    /// listed as a warning for as long as the text still says what the machine
    /// wrote, so the author reads every one. The game never reads it.
    /// </summary>
    [JsonProperty("machineWords", Order = 97, NullValueHandling = NullValueHandling.Ignore)]
    public Dictionary<string, MachineWords> MachineWords { get; set; } = new();

    public bool ShouldSerializeMachineWords() => MachineWords.Count > 0;

    /// <summary>The picture shown before the pack's name, in the game's pack list and
    /// on the ModForge tab, and how it is framed (2.1.0); null for none.</summary>
    [JsonProperty(Shared.PackIcon.Field, Order = 5, NullValueHandling = NullValueHandling.Ignore)]
    public PackIconDef? Icon { get; set; }

    public bool ShouldSerializeIcon() => Icon != null && !string.IsNullOrWhiteSpace(Icon.Picture);

    [JsonProperty("packId", Order = 1)]
    public string PackId { get; set; } = "Untitled";

    /// <summary>
    /// The game version the editor targets. Hardcoded and manually bumped
    /// whenever ModForge is made compatible with a new game build; stamped
    /// into <see cref="GameVersion"/> on every save so each pack records
    /// what it was authored against. The runtime's menu banner compares a
    /// pack's stamp to the version in the vanilla main-menu header and
    /// paints mismatches red.
    /// </summary>
    public const string CurrentGameVersion = Shared.ForgeVersion.GameBuild;

    /// <summary>Game version this pack was authored against (see
    /// <see cref="CurrentGameVersion"/>). Written automatically on save —
    /// not user-editable. Empty on packs saved by older editors.</summary>
    [JsonProperty("gameVersion", Order = 1)]
    public string GameVersion { get; set; } = "";

    public bool ShouldSerializeGameVersion() => !string.IsNullOrEmpty(GameVersion);

    /// <summary>
    /// The pack's OWN version — what a player sees beside its name, and what
    /// tells them whether the copy they have is the current one.
    /// <para/>
    /// Distinct from <see cref="GameVersion"/>, which records the game this was
    /// authored against. This one is the author's to move; see
    /// <see cref="PackVersion"/> for what each part means.
    /// <para/>
    /// Always written once a pack has one, so a player is never shown a blank
    /// where a version should be.
    /// </summary>
    [JsonProperty("version", Order = 3)]
    public string Version { get; set; } = "";

    public bool ShouldSerializeVersion() => !string.IsNullOrEmpty(Version);

    /// <summary>
    /// The version of ModForge that wrote this pack.
    /// <para/>
    /// Not the author's number and not the game's: this is the TOOL's, and it
    /// exists so the runtime can say something useful when the two do not line
    /// up. A pack written by a newer ModForge may use an action or a field this
    /// runtime has never heard of, and the failure that produces - a pack that
    /// loads and quietly does less than it should - is the one worth catching.
    /// <para/>
    /// Stamped on every save, so it always names the build that actually wrote
    /// the file. Absent means a pack from before ModForge recorded it, and
    /// nothing is claimed about those.
    /// </summary>
    [JsonProperty("forgeVersion", Order = 4)]
    public string ForgeVersion { get; set; } = "";

    public bool ShouldSerializeForgeVersion() => !string.IsNullOrEmpty(ForgeVersion);

    /// <summary>
    /// The language the pack's own words are written in - the ones every
    /// translation is made from, and what a player reads when the pack has no
    /// translation into their language.
    /// <para/>
    /// Written only when it is not English. Every pack made before a pack could
    /// say was written in English, so leaving it out means the same thing it
    /// always did, and saving an English pack does not add a line to it.
    /// </summary>
    [JsonProperty(Shared.PackTexts.LanguageField, Order = 4)]
    public string Language { get; set; } = Shared.PackTexts.DefaultLanguage;

    public bool ShouldSerializeLanguage()
        => !string.IsNullOrWhiteSpace(Language)
           && !string.Equals(Language.Trim(), Shared.PackTexts.DefaultLanguage, System.StringComparison.OrdinalIgnoreCase);

    /// <summary><see cref="Language"/>, or English when it is blank or not a code.</summary>
    [JsonIgnore]
    public string OwnLanguage
    {
        get
        {
            string code = (Language ?? "").Trim();
            return code.Length > 0 && Shared.TextFile.IsKey(code) ? code : Shared.PackTexts.DefaultLanguage;
        }
    }

    /// <summary>The version as a number rather than as text. Unreadable or
    /// absent reads as 0.0.0, which is what a pack that has never been
    /// versioned is.</summary>
    [JsonIgnore]
    public PackVersion PackVersion
    {
        get => Model.PackVersion.Read(Version, Model.PackVersion.New);
        set => Version = value.ToString();
    }

    [JsonProperty("characters", Order = 2)]
    public List<CharacterDef> Characters { get; set; } = new();

    /// <summary>
    /// Custom places authored by this pack. Each one becomes a new entry under
    /// <c>5_Levels</c> in <c>CoreGameScene</c> at mod load time, alongside a
    /// matching map button and roomtalk node. See <see cref="PlaceDef"/>.
    /// </summary>
    [JsonProperty("places", Order = 3)]
    public List<PlaceDef> Places { get; set; } = new();

    /// <summary>
    /// Pack-authored buttons that hang off a <em>vanilla</em> place's
    /// navigator strip — typically the "entry point" buttons that let the
    /// player reach this pack's custom places from existing levels.
    /// See <see cref="VanillaPlaceExtensionDef"/>.
    /// </summary>
    [JsonProperty("vanillaExtensions", Order = 4)]
    public List<VanillaPlaceExtensionDef> VanillaExtensions { get; set; } = new();

    /// <summary>
    /// Pack-authored radial buttons added to the World Map (e.g. a
    /// "House for Sale" button under the Foundry district that travels
    /// to a custom a place button place). Modelled after
    /// the host mod's a place button radial button.
    /// See <see cref="MapButtonDef"/>.
    /// </summary>
    [JsonProperty("mapButtons", Order = 9)]
    public List<MapButtonDef> MapButtons { get; set; } = new();

    /// <summary>
    /// How the World Map looks where the pack changes it: its picture, its fade, its rings of buttons (2.0.0).
    /// Absent = the game's. See <see cref="MapLookDef"/>.
    /// </summary>
    [JsonProperty("mapLook", Order = 34, NullValueHandling = NullValueHandling.Ignore)]
    public MapLookDef MapLook { get; set; } = new();
    public bool ShouldSerializeMapLook() => MapLook != null && !MapLook.IsEmpty;

    /// <summary>
    /// What the pack changes on the game's own map buttons, its districts and the places in their rings (2.0.0):
    /// a name, where one leads, when it shows. See <see cref="GameMapButtonDef"/>.
    /// </summary>
    [JsonProperty("gameMapButtons", Order = 35)]
    public List<GameMapButtonDef> GameMapButtons { get; set; } = new();
    public bool ShouldSerializeGameMapButtons() => GameMapButtons != null && GameMapButtons.Count > 0;

    /// <summary>
    /// Speakers for this pack's dialogues. Decoupled from GC2 Actor SOs so
    /// packs don't need a custom asset bundle just to add a new character
    /// line. See <see cref="ActorDef"/>.
    /// </summary>
    [JsonProperty("actors", Order = 5)]
    public List<ActorDef> Actors { get; set; } = new();

    /// <summary>
    /// Legacy only. Actors fold into <see cref="Characters"/> on load, so a
    /// merged pack has none and writes no array at all rather than an empty one
    /// that reads like a section someone forgot to fill in.
    /// </summary>
    public bool ShouldSerializeActors() => Actors.Count > 0;

    /// <summary>
    /// Pack-defined variables, used by dialogue conditions and actions.
    /// Per-pack save file at <c>BepInEx/plugins/SMSModForge/Saves/&lt;packId&gt;.json</c>.
    /// See <see cref="PackVariableDef"/>.
    /// </summary>
    [JsonProperty("variables", Order = 6)]
    public List<PackVariableDef> Variables { get; set; } = new();

    /// <summary>
    /// Dialogues authored by this pack. Each becomes a runtime GC2
    /// <c>Dialogue</c> MonoBehaviour parented under its target roomtalk.
    /// See <see cref="DialogueDef"/>.
    /// </summary>
    [JsonProperty("dialogues", Order = 7)]
    public List<DialogueDef> Dialogues { get; set; } = new();

    /// <summary>
    /// CG / story scenes authored by this pack. Each becomes a
    /// GameObject under <c>4_CG_Manager-Sexy</c> at runtime, driven by
    /// <c>ActivateScene</c> / <c>DeactivateAllScenes</c> node actions.
    /// See <see cref="SceneDef"/>.
    /// </summary>
    [JsonProperty("scenes", Order = 8)]
    public List<SceneDef> Scenes { get; set; } = new();

    /// <summary>
    /// Pack-authored desktop wallpapers for the in-game PC. Each clones
    /// the vanilla base wallpaper + selector button, swaps the sprite,
    /// and is gated by an optional unlock condition (typically an
    /// Event_Seen* flag, matching the host mod's wallpaper unlocks).
    /// See <see cref="WallpaperDef"/>.
    /// </summary>
    [JsonProperty("wallpapers", Order = 10)]
    public List<WallpaperDef> Wallpapers { get; set; } = new();

    /// <summary>
    /// Pack-authored music tracks. Each becomes a sibling of vanilla
    /// music under <c>12_AudioPlayer</c>, picked up by the existing
    /// <c>SwitchMusic</c> action's name lookup. See <see cref="MusicDef"/>.
    /// </summary>
    [JsonProperty("music", Order = 11)]
    public List<MusicDef> Music { get; set; } = new();

    /// <summary>
    /// Pack-authored sound effects. Loaded from disk into an
    /// <see cref="UnityEngine.AudioClip"/> at pack init; triggered
    /// by the <c>PlaySFX</c> node action (single clip, optional
    /// delay, optional volume — stack multiple actions for layered
    /// or sequenced playback). See <see cref="SfxDef"/>.
    /// </summary>
    [JsonProperty("sfx", Order = 12)]
    public List<SfxDef> Sfx { get; set; } = new();

    /// <summary>
    /// Free-floating "<c>if</c>" rules evaluated by the pack runtime
    /// per-frame. Authored in the editor's Integration tab; the
    /// runtime treats each rule as a conditions+actions pair with
    /// edge-trigger semantics (see <see cref="UpdateRuleTriggerMode"/>).
    /// Used for pack-side orchestration that doesn't belong on a
    /// single dialogue — rebuilding lists on day change, mirroring
    /// derived state, etc.
    /// </summary>
    [JsonProperty("integrationRules", Order = 13)]
    public List<UpdateRuleDef> IntegrationRules { get; set; } = new();

    /// <summary>
    /// Names of pack-authored custom roomtalks, addressed as
    /// <c>vanilla:&lt;name&gt;</c> on a dialogue. The runtime creates the
    /// roomtalk node on the fly (clones an existing one); this list just
    /// records the intent so the editor lists them in the roomtalk picker and
    /// the validator doesn't flag them as unknown vanilla names. Omitted from
    /// JSON when empty.
    /// </summary>
    [JsonProperty("customRoomTalks", Order = 14)]
    public List<string> CustomRoomTalks { get; set; } = new();

    public bool ShouldSerializeCustomRoomTalks() => CustomRoomTalks != null && CustomRoomTalks.Count > 0;

    /// <summary>
    /// Editor-only cosmetic grouping of dialogues into (nestable) folders for
    /// the Dialogues-tab tree. The runtime plugin ignores this key entirely —
    /// it only affects how the editor displays the flat <see cref="Dialogues"/>
    /// list. Omitted from JSON when empty. See <see cref="DialogueFolderDef"/>.
    /// </summary>
    [JsonProperty("dialogueFolders", Order = 15)]
    public List<DialogueFolderDef> DialogueFolders { get; set; } = new();

    public bool ShouldSerializeDialogueFolders() => DialogueFolders != null && DialogueFolders.Count > 0;

    /// <summary>
    /// Editor-only cosmetic grouping of variables into (nestable) folders for
    /// the Variables-tab tree. The runtime ignores this key — it only affects
    /// how the editor displays the flat <see cref="Variables"/> list. Omitted
    /// from JSON when empty. See <see cref="VariableFolderDef"/>.
    /// </summary>
    [JsonProperty("variableFolders", Order = 16)]
    public List<VariableFolderDef> VariableFolders { get; set; } = new();

    public bool ShouldSerializeVariableFolders() => VariableFolders != null && VariableFolders.Count > 0;

    /// <summary>
    /// Editor-only cosmetic grouping of integration rules into (nestable)
    /// folders for the Integration-tab tree. The runtime ignores this key — it
    /// only affects how the editor displays the flat
    /// <see cref="IntegrationRules"/> list. Omitted from JSON when empty.
    /// See <see cref="IntegrationFolderDef"/>.
    /// </summary>
    [JsonProperty("integrationFolders", Order = 17)]
    public List<IntegrationFolderDef> IntegrationFolders { get; set; } = new();

    public bool ShouldSerializeIntegrationFolders() => IntegrationFolders != null && IntegrationFolders.Count > 0;

    // ── Shared-shape unit folders (editor-only, one list per tab) ─────────
    // Same idea as the three trees above, but through the generic
    // UnitFolderDef / UnitTreeController infrastructure. The runtime ignores
    // all of these keys.

    [JsonProperty("actorFolders", Order = 18)]
    public List<UnitFolderDef> ActorFolders { get; set; } = new();
    public bool ShouldSerializeActorFolders() => ActorFolders != null && ActorFolders.Count > 0;

    [JsonProperty("placeFolders", Order = 19)]
    public List<UnitFolderDef> PlaceFolders { get; set; } = new();
    public bool ShouldSerializePlaceFolders() => PlaceFolders != null && PlaceFolders.Count > 0;

    [JsonProperty("sceneFolders", Order = 20)]
    public List<UnitFolderDef> SceneFolders { get; set; } = new();
    public bool ShouldSerializeSceneFolders() => SceneFolders != null && SceneFolders.Count > 0;

    [JsonProperty("wallpaperFolders", Order = 21)]
    public List<UnitFolderDef> WallpaperFolders { get; set; } = new();
    public bool ShouldSerializeWallpaperFolders() => WallpaperFolders != null && WallpaperFolders.Count > 0;

    [JsonProperty("musicFolders", Order = 22)]
    public List<UnitFolderDef> MusicFolders { get; set; } = new();
    public bool ShouldSerializeMusicFolders() => MusicFolders != null && MusicFolders.Count > 0;

    [JsonProperty("sfxFolders", Order = 23)]
    public List<UnitFolderDef> SfxFolders { get; set; } = new();
    public bool ShouldSerializeSfxFolders() => SfxFolders != null && SfxFolders.Count > 0;

    /// <summary>
    /// Level NPC definitions (the NPCs tab). Reusable pose/outfit variants;
    /// where each appears is authored per-place via
    /// <see cref="PlaceDef.Npcs"/>.
    /// </summary>
    [JsonProperty("npcs", Order = 24)]
    public List<NpcDef> Npcs { get; set; } = new();
    public bool ShouldSerializeNpcs() => Npcs != null && Npcs.Count > 0;

    [JsonProperty("npcFolders", Order = 25)]
    public List<UnitFolderDef> NpcFolders { get; set; } = new();
    public bool ShouldSerializeNpcFolders() => NpcFolders != null && NpcFolders.Count > 0;

    /// <summary>
    /// The pack's UI: screens of its own, and changes to screens the game
    /// already has. One list, because from the author's side they are the same
    /// thing and most real ones are a bit of both — see <see cref="UiDef"/>.
    /// </summary>
    [JsonProperty("uis", Order = 26)]
    public List<UiDef> Uis { get; set; } = new();
    public bool ShouldSerializeUis() => Uis != null && Uis.Count > 0;

    /// <summary>
    /// Read-only migration for packs written while UI extensions were a list of
    /// their own. They are the same thing now - a UI with a source - so anything
    /// found here is folded into <see cref="Uis"/> on load and never written
    /// back. Nothing has shipped with the old key, but a locally saved pack may
    /// carry it, and losing an author's work to a rename is not a trade worth
    /// making to save ten lines.
    /// </summary>
    [JsonProperty("vanillaUiExtensions", Order = 27)]
    public List<UiDef>? LegacyVanillaUiExtensions { get; set; }
    public bool ShouldSerializeLegacyVanillaUiExtensions() => false;

    /// <summary>Fold the old list into the new one. Called after load.</summary>
    public void MigrateUi()
    {
        if (LegacyVanillaUiExtensions == null) return;
        foreach (var old in LegacyVanillaUiExtensions)
            if (old != null && !Uis.Contains(old)) Uis.Add(old);
        LegacyVanillaUiExtensions = null;
    }

    [JsonProperty("uiFolders", Order = 28)]
    public List<UnitFolderDef> UiFolders { get; set; } = new();
    public bool ShouldSerializeUiFolders() => UiFolders != null && UiFolders.Count > 0;

    /// <summary>
    /// The pack's own quests, shown in the game's journal beside the game's.
    /// Started, advanced and asked about with the Quest action and the two
    /// quest conditions. See <see cref="QuestDef"/>.
    /// </summary>
    [JsonProperty("quests", Order = 29)]
    public List<QuestDef> Quests { get; set; } = new();
    public bool ShouldSerializeQuests() => Quests != null && Quests.Count > 0;

    [JsonProperty("questFolders", Order = 30)]
    public List<UnitFolderDef> QuestFolders { get; set; } = new();
    public bool ShouldSerializeQuestFolders() => QuestFolders != null && QuestFolders.Count > 0;

    /// <summary>
    /// The pack's effects (the FX tab, 1.10.0): particles, the social points, a flash, words that float up -
    /// made from a template, played by an action or by what happens in the game. See <see cref="EffectDef"/>.
    /// </summary>
    [JsonProperty(SMSModForge.Shared.Effects.ListKey, Order = 32)]
    public List<EffectDef> Effects { get; set; } = new();
    public bool ShouldSerializeEffects() => Effects != null && Effects.Count > 0;

    [JsonProperty(SMSModForge.Shared.Effects.FoldersKey, Order = 33)]
    public List<UnitFolderDef> EffectFolders { get; set; } = new();
    public bool ShouldSerializeEffectFolders() => EffectFolders != null && EffectFolders.Count > 0;

    /// <summary>The pack's sets of actions (the Integration tab, 2.0.0), run from any action list by name. See
    /// <see cref="ActionSetDef"/>.</summary>
    [JsonProperty(SMSModForge.Shared.ActionSets.ListKey, Order = 36)]
    public List<ActionSetDef> ActionSets { get; set; } = new();
    public bool ShouldSerializeActionSets() => ActionSets != null && ActionSets.Count > 0;

    [JsonProperty(SMSModForge.Shared.ActionSets.FoldersKey, Order = 37)]
    public List<UnitFolderDef> ActionSetFolders { get; set; } = new();
    public bool ShouldSerializeActionSetFolders() => ActionSetFolders != null && ActionSetFolders.Count > 0;

    /// <summary>
    /// Conditions the pack takes out of the game's own scripts - a room's
    /// branch that plays a conversation, most often. Edited from the Quests
    /// tab (a place that starts or resets a quest) and the Dialogues tab (what
    /// the game checks before playing a conversation). See
    /// <see cref="GameGateEditDef"/>.
    /// </summary>
    [JsonProperty(SMSModForge.Shared.GameConditionEdits.GatesKey, Order = 31)]
    public List<GameGateEditDef> VanillaGates { get; set; } = new();
    public bool ShouldSerializeVanillaGates() => VanillaGates != null && VanillaGates.Any(g => g.Removed.Count > 0);
}

/// <summary>Default words the editor wrote by machine translation (2.1.0): what
/// they were translated from, and what the machine made of it.</summary>
public sealed class MachineWords
{
    /// <summary>The language the text was typed in, and moved to.</summary>
    [JsonProperty("from")]
    public string From { get; set; } = "";

    /// <summary>What the machine wrote as the pack's own words.</summary>
    [JsonProperty("text")]
    public string Text { get; set; } = "";
}
