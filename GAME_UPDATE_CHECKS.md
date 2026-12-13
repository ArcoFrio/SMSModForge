# What to recheck when Starmaker Story updates

ModForge copies, reads and hooks into Starmaker Story in many places. Everything
here was made or checked against **1.8E**. When the game updates (1.9 reworks
nearly everything but its frameworks, the UI included), go down this list
before releasing a ModForge for it, and re-extract what the "how" column says.

**Add to this file in the same change** whenever something leans on how the
game is built: a name, a path, a number, a reflected field, a script read by
hand. A line nobody adds is a break nobody finds until a player does.

Game install used for 1.8E: the author's game, `StarmakerGame` in the local
`%USERPROFILE%\.sms\game.props` (CLAUDE.md, "Game installs"; the plugin build's
output, through `Directory.Build.props`). Extracted project: the
author's AssetRipper export (they will say where the 1.9 one is).

---

## 1. Data shipped with the editor, made from the game

Each is a snapshot; a new game version needs each one re-made and diffed.

| Data | Where it lives | How it was made |
|---|---|---|
| Bust art, per character/outfit | `SMSModForge/Resources/VanillaBustArt/` | Unity bust extractor (`Tools/UnityEditor/`), `Tools/regen_vanilla_busts.py` |
| Level sprites' pivots (1.9.2): 217 of 512 sprites are off their rect's centre | both `vanilla_levels.json` (renderers' `"pivot"`) | `Tools/Scenes/level-sprite-pivots.py` from the AssetRipper export (the extractor writes them too now) |
| Level lights' target sorting layers (1.9.2): what a lamp lights; one of 144 (the PC's room's, intensity 25) lights no level | both catalogs, each Light2D's `m_ApplyToSortingLayers` | `Tools/Scenes/level-light-layers.py` from the scene YAML (a hex string with `*`/`+` for `a`/`b`) and the TagManager |
| Level video screens and their stills (1.9.2): the Inside Car's sunset, the Subway Train's tunnel | both catalogs' `"videoScreen"`; `Video.PNG` beside each level's art (full and 480 px) | `Tools/Scenes/level-video-stills.py` from the scene YAML, materials and VideoClip folder, with ffmpeg |
| The five bust backdrops (1.9.1; captured again at rest in 1.9.2) | `SMSModForge/Resources/Backdrops/` | in-game S4/S7 then `Tools/Game/backdrop-from-game.py`; the suite holds the levels at rest (`parallax rest`), and its test packs touch no backdrop level |
| Full-size faces (blink, mouths, expressions) | `Resources/VanillaBustFaces/` | `Tools/MakeFullSizeFaces.py` |
| Which busts have which faces | `Shared/VanillaBustExpressions.cs` | `Tools/regen_vanilla_expressions.py` |
| Bust list, names, characters | `SMSModForge/Model/VanillaBusts.cs`, `Shared/VanillaCastData.cs` | extractor output |
| Where the game's own texts name a character, tied to it (renaming a game character, 1.9.0): 2,203 places (1,766 in lines, 227 in quests, 210 on screens), each with a hash of its text, so a text the update changed is simply skipped until the table is remade | `Shared/VanillaNameMentions.cs`; `Tools/Names/reviewed.tsv` holds the 173 hand verdicts for names that are also words | `python Tools/Names/game_mentions.py --review <texts.tsv>` then `--write`; texts.tsv is a research run's `game/texts.tsv` (Tools/Research/Variables collect). A text whose words changed loses its verdict and is listed again (each verdict carries its text's hash; one added by hand takes the hash `--review` prints). Measured in 1.8E: `Node.Text` is null until a line plays (it is `NodeText.Value`, filled by `Init`); the words are `Node.m_Text.m_Text` (`VanillaDialogueInjector.RawText`). In-game check K10 |
| Which Actor asset speaks for each character, by the ASSET's name (renaming a game character, 1.9.0): 86 of 118, two by its rule 2 (Judge Benjamin = `V_Judge`, Fan: Jeff = `S_Jeff`) | `Shared/VanillaCastActors.cs` | `python Tools/Names/cast_actors.py <F10 dialogue-actors dump>`; it reads the conversations too. Measured in 1.8E: a speaker label's text starts with `<noparse></noparse>` before the name (in-game check K8 matches after it) |
| The game's scenes a pack can change (1.9.0): 1,255 of the 1,335 children of the six `4_CG_Manager-*` roots, each by its path, with a 128 px picture, its frame (SexyFrame or PhotoFrame), its trigger's signal and whether it is a photo; the 80 the game never shows are left out (no entry, no picture) | `SMSModForge/Resources/VanillaScenes/index.json` + `Thumbs/` | `powershell -File Tools/Scenes/dump-scenes.ps1 -Out <folder outside the repo>` (the test copy, Debug bridge `scene-catalog`), then `python Tools/Scenes/make_scene_catalog.py <dump> <research run's game folder> <the Gallery's UnusedContent.base.txt>`; it stops if the Gallery's unused list and the scan disagree. The dump is the game's art: keep it out of the repo, delete it after |
| How the plugin changes one of the game's scenes in place (1.9.0): found as a root object's child by name (names measured unique in 1.8E); picture on `Core/Art`, frame on `Core`; sound = the root `Trigger`'s `InstructionLogicRaiseSignal` (`m_Signal.m_String` rewritten, or `TPolymorphicItem.m_IsEnabled` false for silent); a game photo is told by an instruction titled `...PhotoBonus...`; `17_M1Poolpose5` is the one scene whose 512 px art is drawn at scale 0.5 (reset to 1 when its picture is replaced) | `SMSModForge.PackPlugin/VanillaSceneExtensions.cs` | In-game check D3 (bridge `game-scene <path>`, `signals`); if GC2's field names move, `ilspycmd` the game's GameCreator.Runtime.Core.dll |
| The Scene category reaching one of the game's scenes by where it sits (1.9.0): a target starting `4_CG_Manager-` with a slash is found as above (after the pack's own keys); shown or hidden by switching the object, its own `Trigger` raising its sound and taking a photo; "hide every scene this pack showed" hides the ones the pack switched on. A sprite swap on any scene paints `Core/Art` (the root's own renderer is `FotoColBox` in all 1,335 scenes, measured 2026-11-15), fitted at 256 px / 100 ppu, art scale 1 | `SMSModForge.PackPlugin/ActionRuntime.cs` (`GameScene`, `ToggleScene`, SetSprite), `ConditionEvaluator.cs` | In-game check D6 (`4_CG_Manager-Sexy_Four/EmmaXBigfoot (0)`, untouched by the suite's packs, raises `kiss`) |
| A scene's sound and effect played apart (2026-12-08): what the game's `kiss` and `flash` signals do, measured in 1.8E from their receivers `6_Effects/KissFlash` and `6_Effects/Camera_Flash` - switch `10_Gameplay/SkipUntilPhotoCheck` on (it turns itself off in the same frame, and puts `Core_2[2025dialoguespeed]` from 3, Skip Until Photo, back to 0); play `kiss1`/`kiss2` at 0.5 or `Communications_Cameras_Camera_Flash_Pop_Sizzle_Short_SDCLBRY_20439` at 1 on GC2's SoundEffect channel; fade `6_Effects/Effect_Canvas/Pink` (0.3) or `White` (1) over 0.1 s up and 2 s down. The game sounds the Scenes tab offers are a curated list by clip name | `Shared/SceneShow.cs`, `Shared/Effects.cs` (`GameFlashes`), `SMSModForge.PackPlugin/SceneShowing.cs`, `SMSModForge/ViewModel/SceneShowOptions.cs` (`GameSounds`, `GameEffects`) | In-game check D7 (bridge `scene-show`: flash peaks, sounds started, the skip check's OnEnable count; game scenes `ameliastrip` (control, kiss), `ameliajog`, `AmeliaBeach`). A clip missing from the game logs a warning naming it |
| Speech: expression variable + numbers (0 neutral, 1 Happy, 2 Angry, 3 Sad, 4 Flirty), typewriter voice, skin, name colours | `Shared/VanillaSpeech.cs` | `Tools/regen_vanilla_speech.py` from the plugin's Debug F10/F11 dumps; name colours from `TMPWordColorizer` (sharedassets1, GameObject "Actor", path id 11339): 37 words, default #FFFFFF, player "you" #B0B0B0 |
| Levels: art + hierarchy + transforms | `Resources/VanillaLevelArt/` (`vanilla_levels.json`, 146 levels / 1310 nodes) | `Tools/UnityEditor/SMSModForgeLevelExtractor.cs` in the game's Unity project |
| Places list, world-map districts, room talks | `Model/VanillaPlaces.cs`, `Model/WorldMapDistricts.cs`, `Model/VanillaRoomTalks.cs` | from the level catalog / hierarchy dump |
| The game's conversations (folders, lines, keys) | `Resources/VanillaDialogues/`, `Shared/VanillaDialogueKeys.cs` | `Tools/Dialogue`, `Tools/Convert` (GC2 extract) |
| The game's quests and what references them | `Resources/VanillaQuests/references.json`, `Shared/QuestIds.cs` | `Tools/regen_vanilla_quests.py`. **Quest ids key players' saved progress** — `QuestIdsTests` pins them; a renumbered quest needs a migration, not an edit |
| Global name variables (GNV) catalog | `Model/VanillaGameVariables.cs` | `Tools/Research/Variables/collect.ps1` + `update_catalog.py`, from the running test copy (1.9.0). Names are **case-sensitive** (GC2 `NameVariableRuntime` is a plain Dictionary: `Mei-corrupted` and `mei-corrupted` are two variables). The catalog's list order must match the game's search order, `VariablesRepository.NameVariables` (bridge `glists`): a name in several lists is reached in the first; all 121 matched on 2026-11-13 |
| What each variable does (the picker's hints) | `Languages/*.txt` `[The game's variables]`, `Model/VanillaVariableHints.Data.cs` | `Tools/Research/Variables` (README): evidence, writers, checkers, judges, then `finalize.py` + `ship_hints.py`. Every hint is about 1.8E: rerun the evidence and diff it on a new version, then re-check the hints whose evidence changed |
| Music tracks | `Model/VanillaMusic.cs` | `12_AudioPlayer` children |
| The song each of the game's tracks plays (2026-12-08): each `12_AudioPlayer` child's AudioSource clip name in 1.8E's CoreGameScene (Beach, Suburban, RoyalMusic and KenMusic all "Rich and Luxury"). `Music` alone picks at random: its Game Creator trigger (EventOnEnable) sets `Core[Random-music]` to `Random10[Random]`, its Conditions set Cafe Lounge - Loop / In Chill Hop / lo fi / Lounge Music / Relaxing Barber Shop - Loop for 1-5 and NS-Funky 2 otherwise, then it plays. The plugin's `MusicHold` puts a replacing pack track's clip back after it | `Model/VanillaMusic.cs` (`Recordings`, `DefaultSongs`), `SMSModForge.PackPlugin/MusicSwitch.cs` (`MusicHold`) | the 1.8E scene dump and `Tools/Research/Variables/runs/*/game/scripts.txt` (grep `12_AudioPlayer`); in game, bridge `music <track,...>` prints each track's clip, and L3 checks a pack track holds `Music` |
| How the game switches music, which a pack's replacing, loops and fades ride on (2026-12-08): every child of `12_AudioPlayer` off, then one `SetActive(true)` (its DisableChildren); a track sounds because its AudioSource has playOnAwake; pack tracks clone `Beach`; `12_AudioPlayer` is made again with each scene load, so a replaced track needs no putting back. A loop part is a streamed `AudioClip.Create` (PCMReaderCallback) over the loaded clip's samples, read with `AudioClip.GetData` (a WAV/OGG/MP3 loaded by `UnityWebRequestMultimedia` decompressed) | `SMSModForge.PackPlugin/MusicSwitch.cs` (`MusicSwitch`, `MusicFade`, `MusicLoop`), `MusicFactory.cs` (`Replace`), `GameAudio.cs` (`Samples`) | In-game check L3 (gamecheck dialogue `loops`: pitch per part, volumes while fading, `KenMusic` playing the pack's, the game's Music its own). A clip whose samples cannot be read logs a warning and loops whole |
| UI screens and their objects | `Resources/VanillaUi/`, `Rendering/VanillaUiLibrary.cs` | `Tools/Ui` |
| UI art, fonts (TMP assets + TTFs) | `Resources/VanillaOverlays/` | AssetRipper export. Dynamic TMP atlases are snapshots: missing glyphs are baked from the TTF by `Rendering/TmpGlyphBaker.cs` — check each dynamic font still has its TTF shipped |
| Photo frames | `Resources/VanillaFrames/` (also in the plugin bundle) | game sprites PhotoFrame, SexyFrame. A NEW scene defaults to SexyFrame + the kiss sound because the game's own scenes under `4_CG_Manager-Sexy` are made that way (author, 1.8.0; `MainViewModel.AddScene`) - recheck that they still are |
| Art thumbnails | `Resources/VanillaArtThumbs/` | from the bust/level art |
| Direct Path examples (objects packs switch most) | `Model/GamePathExamples.cs` | counted from `VanillaDialogues` |
| Signals and what they set off | `Model/VanillaSignals.cs` | read from the game's signal receivers: drink = blink + sound; flash = sound + white canvas; kiss = flash + random SFX; FadeUI / ForceEnableUI = interface out / back |
| Components (game scripts, Unity's own) | `VanillaComponentCatalog` | game assemblies |
| Full scene hierarchy (reference) | `SMSAndroids/ReferenceClasses/CoreGameScene_Hierarchy_1.8E.txt` | the plugin's dump |

## 2. Numbers read from the game's files

- [ ] **Loudness** (`Model/GameLoudness.cs`): one AudioMixer "CoreAudio"
      (sharedassets0), Master snapshot **-10.414 dB**; GC2 `AudioBuffer.Rescale`
      squares the volume; pack music clones `12_AudioPlayer/Beach` at volume
      **0.5**; pack SFX play on GC2's UI channel.
- [ ] **Name colours** — see the table above; re-read the colorizer.
- [ ] **Where the levels stand from the camera** (`VanillaLevelCatalog.LevelsX/LevelsY`,
      1.9.2): `5_Levels` at world **(0.685, -0.2)**, scale 1, the Main Camera at the
      origin - read in game with the bridge's `find` (each level's own place under it
      is in the extraction). The place preview draws a game level there; the levels
      follow the mouse (`ParallaxMouseEffect`: half its strength in local units at the
      screen's edge), so the in-game suite holds them at rest (`parallax rest`).
      Recheck with the camera throwaway's `find 5_Levels` / `find Main Camera`, and
      `PlaceExportTests.ALevelsOwnArtIsDrawnAtTheGamesSize` (shift and scale against
      the backdrops' room.png).
- [ ] **Text in brackets** (`Rendering/DialogueLook.BracketHex`, the rule in
      `DialogueLinePreview.Pieces`): the game's `ParenthesesHighlighter`
      (Assembly-CSharp; decompiled 2026-10-22) wraps an opening bracket to its
      partner - nesting counted, unclosed to the end - in one colour tag.
      Set to **#99D0FF** on `Dialogue_Default_Speech`, **#A2D4FF** on
      `Dialogue_Cyberpunk_Choice/Content/Text` (choices), **#FD8FFF** on
      `Journal_Quest/Title` (sharedassets1) and #FF72D9 on a `Title` in level1.
      Read with UnityPy: each MonoBehaviour's `m_Script` -> `m_ClassName`, the
      colour is the 16 bytes after `m_Name` in its raw data. 1.9's new UI may
      move or recolour them - re-probe and re-decompile.
- [ ] **TMP colour tags** the game accepts (`Rendering/TmpColor.cs`): #RGB,
      #RGBA, #RRGGBB, #RRGGBBAA and 10 names, from `Unity.TextMeshPro.dll`
      (`TMP_Text.ValidateHtmlTag`). Re-read if TMP is upgraded.
- [ ] **Dialogue box and main menu measurements** (1.6.0 `LayoutDump`, Debug):
      canvas 1920x1080 reference, dialogue box TMP rect/margins/auto-size, the
      Settings panel and Exit button positions the language flags sit by. 1.9's
      new UI will move all of it — re-run the dump.
- [ ] **Transition canvases' sort orders**: game transitions 100, Effect_Canvas
      5, Transition_TravelNew -1; the dialogue SpeechUI canvas is built at
      runtime (`TransitionRuntime` raises the chosen canvas above everything).
- [ ] **Typewriter timing** (`TypewriterTiming.cs`, `Shared/VanillaSpeech.cs`).
- [ ] **When a line's sounds start** (1.8.0, `SfxRegistry.PlayLine`/`RunLine`):
      GC2 runs a node as `Story.EventStartNext` -> the node's On Start
      instructions -> `Node.EventStartText`, and only at that last one does
      `SpeechUI.OnStartText` put the line in the box (`m_Text.Text`,
      `CharactersVisible = 0`). The sounds wait for `EventStartText`; a sound
      "when typed" reads `SpeechUI.Current.m_Text.CharactersVisible`, which
      `SpeechUI.Update` sets from `Typewriter.GetCharactersVisible` - linear,
      `floor(elapsed * m_Frequency)`. Checked in game with `cuecheck`
      (`InGameCuePackTests`): a sound 0.5 s after a 0.5 s one at 1.000 s, a
      typed one 40 letters in at 20 a second at 2.10 s.

## 3. Where the plugin hooks into the game

- [ ] **Harmony patches**: `grep -rn "HarmonyPatch\|\.Patch(" SMSModForge.PackPlugin`
      — GC2 `Node.CanRun`, `NodeTypeChoice.GetChoices`, Typewriter
      (`TypewriterTiming.cs`), `PackNodeConditions.cs`, `QuestPlaceRules.cs`.
      A renamed or re-signatured method fails silently (the patch just does not
      apply): check the BepInEx log for Harmony errors on first start.
- [ ] **GC2 private fields read by reflection** (break silently if renamed):
      `Node.m_Text/m_Acting/m_Conditions/m_Duration/m_Jump/m_NodeType/m_Tag/m_Timeout`,
      `Actor.m_Actant/m_Typewriter`, `Actant.m_Name`,
      `Typewriter.m_Frequency/m_Gibberish/m_Pitch/m_UseTypewriter` and
      `GetDuration`, `TextReference.AreAllCharactersVisible`, `SpeechUI.m_Text` (1.8.0),
      `ConditionList/RunConditionsList.m_Conditions`, `Branch.m_InstructionList`,
      `BranchList.m_Branches`, `Journal.m_Tasks`, `QuestsList.m_QuestsLut/m_TasksLut`,
      `TwoCateCode.ConditionChance.m_Threshold` (a game-specific condition).
      Unity: `AudioClip.GetData/SetData` (float[] overloads, by reflection).
      URP (1.9.1, `ShadowShapes.cs`): `ShadowCaster2D.m_ShadowMesh`,
      `ShadowMesh2D.m_Mesh`, `ShadowCaster2D.m_ForceShadowMeshRebuild`,
      `m_ShadowCastingSource` (ShapeEditor = 1, ShapeProvider = 2) and
      `m_ShapePath` - a pack bust's caster gets `Shared/ShadowOutline`'s
      outline of its art, in a mesh of its own. Renamed, the BepInEx log warns
      once and pack busts throw the cloned game bust's shadow again; in-game
      check S5 fails either way (it compares the caster's points with the
      outline's).
- [ ] **Moving pictures drawn whole** (after 1.10.1, `WholePictureMeshes.cs`):
      while a frame is drawn (URP's `RenderPipelineManager.beginContextRendering`
      to `endContextRendering`) every sprite on a renderer whose material has
      `_MaskTex` and `_JiggleStrength` (the characters' jiggle, the levels' own)
      takes a mesh over its whole rect by `Sprite.OverrideGeometry`, and its own
      back after. Not for good, because URP's
      `ShadowShape2DProvider_SpriteRenderer` remakes a caster's shape from the
      sprite's mesh whenever the renderer's sprite changes (a square shadow).
      If an update renames the two properties, or draws outside those two
      events, pictures are cut at Unity's outline again: in-game check S40
      fails (its control turns the meshes off), and S5 still holds the game
      bust's own mesh outside drawing.
      And past the picture's own edge (`PastTheEdge.cs`): for materials that
      also have `_NoiseStrength` (the characters' jiggle; the levels' own
      clamps its uv), a MeshRenderer under "SMSModForge PastTheEdge" draws
      strips beyond each empty stretch of each edge with the sprite's own
      material, its uv carried past 0..1 - relying on the jiggle shader's
      vertex stage being uv x `_MaskTex_ST` and its art read clamped (Repeat
      pictures are skipped). The game's pictures' edges are read back with
      `AsyncGPUReadback`. S41 measures a square carried past its picture's
      edge (control `past-edge off`); S42 holds Anna's bust identical inside
      her picture with and without them.
- [ ] **The preview's room lamp and shadow** (1.9.1, `GameLamp`, `BustShadow`,
      checks S3 and S6): URP 2D's point light, light texture (the screen at the
      2D renderer's Light Render Texture Scale, 0.4, B10G11R11, truncated),
      ShadowProjected2D's vertex program, the falloff and light lookup
      textures (Light2DLookupTexture), the light shader's
      `col * (1 - k) + col * L2DShadowIntensity * k`, the light volume added
      after the top-most layer it lights, and the fake GI's background copied
      from one pixel of every 4x4 (the one at (1, 1)). A URP update can change
      any of these; S6 compares the room and that background with the game's.
      Where the glow falls (1.9.2, `LampSettings.GlowWithTheRoom`, read from
      the decompiled 2D runtime of Unity 6000.0.64): `DrawLight2DPass` draws a
      light's volume with the layer batch whose `endLayerValue` is its
      `GetTopMostLitLayer()`, and `Renderer2D`'s render graph copies the fake
      GI's background after that batch's volumes when the batch holds the
      copy's layer - `m_CameraSortingLayersTextureBound: 0`, Default, in
      `Renderer2D.asset`; sorting layers Default, Bust, Photos, Foreground in
      `TagManager.asset`. So a lamp lighting only Default (the Beach's) glows
      under the busts and inside that background; the PC's room's (Default and
      Photos) glows over them. The backdrop's lamp carries its `"layers"`
      (`backdrop-from-game.py`, from `lights-list`); `GameLampGlowTests` and S8
      on the Beach show a change.
      The lamp's numbers and the room's captures come from S4
      (`Tools/Game/backdrop-from-game.py`), as does the GPU's sRGB decode table
      (`lookupDecode`) the preview reads bust art with.
- [ ] **Which list holds a game variable is remembered** (1.9.0,
      `GameVariableBridge.FindRuntime`): assumes GC2's
      `GlobalNameVariablesManager.Values` is only ever ADDED to (a list made
      the first time it is asked for) and that loading a save writes values
      in place, so the runtime holding a name never changes while the
      dictionary keeps its identity and size. If an update replaces runtimes
      in place (same count), reads would go to the old one: `ilspycmd`
      GameCreator.Runtime.Core.dll and read `GlobalNameVariablesManager`
      (`OnCreate`, `RequireInit`, `OnLoad`). In-game checks that read game
      variables (the Variable conditions' vanilla source) exercise it.
- [ ] **GameObject names and paths looked up by name** (110 lookups in 1.8E):
      `grep -rhoE "(Find|FindDeep|FindChild|FindByPath)\(\"[^\"]+\"" SMSModForge.PackPlugin`.
      Most used: `5_Levels`, `9_MainCanvas`, `2_Bust_Manager` (+ `Mouth`,
      `Blink`, `Expressions`, `MBase1`), `12_AudioPlayer`/`Beach`, `6_Effects`,
      `Effect_Canvas/AFewMinutesLater`, `Effect_Canvas/Game_Saved/Saved`,
      `8_Room_Talk`, `Navigator`/`MapButtons`, `10_Gameplay`, `TransferScene`,
      weather `Prefab_Rainy_Day/Rain_Core`, `Prefab_Snowy_Day/Snow_Core`,
      main menu `Canvas_MM`, `MainMenu`, save list `Right/Save 0001`,
      `AfterSleepEvents`, `4_CG_Manager-Sexy`. Each is a place 1.9 may have moved.
- [ ] **NPCs** are recognised by material `NPCCore*` (`VanillaLevelCatalog.IsNpc`).
- [ ] **Bust faces follow a global variable**: each bust resets its face from
      its character's number under `Expressions` whenever any GNV changes. If
      1.9 changes this, `ActionRuntime`'s expression handling must follow.
- [ ] **Speaker labels**: the player's Actor is named the constant "You".
- [ ] **PlayDialogue on one of the game's conversations** (`DialogueDispatcher.PlayGameConversation`)
      finds it by its scene path - the catalog's ids (`Resources/VanillaDialogues`) - and
      calls `Dialogue.Play` on it with its own GameObject, inactive under its room talk as it
      normally is; the room's script does not run. In-game suite J6 plays
      `8_Room_Talk/Kitchen/Annanotthere` that way. A renamed or moved conversation needs
      the catalog re-extracted.
- [ ] **When the game is about to speak on arrival** (`GameRoomTalks`,
      `DialogueDispatcher.IsStartBlocked`): a pack dialogue that starts by itself
      waits while `Start-Transfer` is true (a journey), while any child of
      `8_Room_Talk` has its own Trigger running (`Trigger.IsRunning` - the room's
      arrival script deciding, leading in, playing its conversation), and while
      one of ModForge's journeys has a room talk still to switch on. Measured with
      the bridge's `timeline` (1.8E, gas station, car-wash day): the level and
      its room talk come up in the same frame, the room raises Lock-Game, the
      journey script (`10_Gameplay/Trigger_Change_Level`) clears it again 0.8 s
      later, mid lead-in, and the conversation starts 2 s in - so Lock-Game is
      not enough. It is safe to wait on because every room talk ends by itself:
      all 93 start on enable and use only fixed waits, their own conversations
      and scripts they run (no wait-until, no loop). After an update, re-run the
      scan of the room talks' instruction types on a fresh F10 dump, and the
      in-game suite's J5.
- [ ] **Travel** (1.8.3, `NavigatorRuntime.RequestTravel`) makes the journey a
      navigator button makes - `Upcoming-Level`, `Start-Transfer` and
      `10_Gameplay/TransferScene`'s Trigger - and waits on the same things as
      above plus a conversation on screen. That script (1.8E, read with the
      bridge's `scripts`) raises its fade, the signal `FadeIn2025`, between
      setting Active-Level and switching the level, which is why Travel has no
      fade-less option: re-read it if the game's journey changes. Its
      `10_Gameplay/Travel_Failsave` cancels a journey (Start-Transfer back to
      false) while `Core_NoSave2[travel-failsavecheckbool]` or
      `[2025-fadein-travelblock]` holds, while `Dialogue_Default_Dialogue(Clone)`
      is active, and while one of a list of its screens is (ShopCore, Starmaker,
      SaveLoadSystem, Desktop, Payout, Return_Home...); Travel waits on the first
      three (`NavigatorRuntime.GameWouldRefuse`) and retries after the rest. A
      pack place's room talk comes up only once its level is up
      (`SchedulePendingRoomTalk`). In-game suite B8.
- [ ] **A copy of one of the game's objects** (1.8.3, `PlaceFactory`, `copyOf`)
      finds the original by its scene path through `ResolveGameObject`
      (`Transform.Find`, inactive included) and `Object.Instantiate`s it; its
      parallax override sets `ParallaxMouseEffect.parallaxStrength`. A moved or
      renamed original is skipped with a warning - packs name these paths
      themselves, so a game update can break theirs. In-game suite B9.
- [ ] **A UI object's press and loop** (1.8.3, `UiOverlay`, `UiPress`, `UiLoop`)
      are drawn over what the object is: put back in Update at
      `DefaultExecutionOrder(-30000)`, before the game's scripts, and applied
      in LateUpdate. They compose with the game's `UIHoverBounce` because it
      sets its scale in Update (measured: hovered 1.05, held 0.945). If the
      game's components ever set scale in LateUpdate, recheck. In-game suite
      F8 and F9.
- [ ] **Upright UI objects** (1.8.3, `UiUpright`) are levelled in LateUpdate,
      after the game's own scripts have turned their parents that frame (the
      world map's district groups turn by a GC2 transition). If the game ever
      turns them later in the frame, the object would lag a frame. In-game
      suite F7.
- [ ] **A grid fitted to what it holds** (1.8.3, `UiCenteredGrid.FitToContent`)
      changes only the size the grid asks for: it relies on Unity's
      `GridLayoutGroup` placing a fixed-column grid's cells for as many columns
      as it has children (`SetCellsAlongAxis` clamps to the child count, Unity
      2019 on). A Unity upgrade could change that. In-game suite F6.
- [ ] **Saves**: GC2 save layout (SAVE.GZ: GNVs, lists, one local set, quest
      journal); ModForge writes every running pack's file into the slot the
      game saved, on `SaveLoadManager.EventAfterSave` (2.0.0, `GameSaves.cs`,
      found by `FindObjectOfType<SaveLoadManager>`, polled every 0.5 s - it
      logs "following the game's saves" once hooked; without that line no pack
      is saved at all); `Shared/SaveLoadChecks.cs`, `SaveRecord.cs`,
      `SaveSlotFile.cs`, `VanillaSaveSlot.cs`.
- [ ] **How the game saves** (SAVE_SYSTEM.md, measured on 1.8E): every save -
      the morning autosave (prefab `Save_game`, slot 1; `Save_game_week`, slot
      2), a new save or an overwrite from NanoSave, the new game's START in
      `GameStart` (slot 1) - is `SaveLoadManager.Save(slot)` of the LIVE state,
      raising `EventAfterSave(slot)` in the same frame (NanoSave's `Commit` is
      synchronous); loads raise `EventBeforeLoad(slot)` before the scene comes
      up, quitting and endings are `Restart` (-1) with no save. Re-read
      `instr-prefab Save_game`, `instr-prefab SaveSlots`, `instr-prefab
      EmptySaveSlot` and the quit/ending lists in the Gallery's test copy; a
      new save route, or a save that stops being a `Save` call, breaks every
      mod file that follows these events. Also: 41 of the 65 global name
      variable assets are saved; the other 24 (`Cooldown*`, `*NoSave*`,
      `Expressions`, `Payout`, the minigames') reset on every load (section
      3a lists them). Re-run 3a's round trip (`gnv-dump` before the play,
      after it, after the load) and compare the lists.
- [ ] **The morning, the week and a new game, as ModForge follows them**
      (measured 2026-12-10, 1.8E; in-game suite W1, W6, Y1):
      - The morning's save (`EventAfterSave(1)`) comes the frame BEFORE
        `6_Effects/Effect_Canvas/Game_Saved/Saved` shows, which is where the
        packs' day turns (`Plugin.TickSleepAutosave`, latched by
        `9_MainCanvas/AfterSleepEvents`): `GameSaves` holds that save and
        writes it two frames after the turn, or after 5 s if the turn never
        comes. If the notice moves, every morning's save is written 5 s late
        with yesterday's pack day (the next load catches the day up).
      - The week has five days: `Core[Day]` runs 1-5, `10_Gameplay/Day_Editor`
        puts 6 back to 1 (Monday); `Save_game/Weekcheck` makes the week's save
        (slot 2) when `Core[Day] = 1`, 1-2 s after the morning's. A Friday
        night opens the weekend picker (`Select_Weekend_UI`, "Stay").
      - A pack's day is keyed on `Core[DaysPassed]` (2.0.0, `Shared/DayRefreshKey`):
        0 on a new game's first day (the title's value), saved with the game,
        and raised only together with `Core[Day]`: +1 by `10_Gameplay/Sleeping`,
        +1 to +3 by `5_MyRoom/SkipToFriday_Condition` (then a night), +1 by
        an editor-only key. If an update ever sets it back, resets it within a
        playthrough or moves it apart from the nights, a pack's day turns on
        the wrong mornings; the day-change rules' log line says
        "daily refresh for day N of the game".
      - What ends a session (SAVE_SYSTEM.md 2 and 2a): quitting and the four
        endings 1.8E can reach (0, 1, 5, 8) save nothing; no minigame loss
        saves, loads or leaves by itself (the barista game's leads to a room
        that autosaves as on any visit). A new ending, game over
        or save button in an update: look it up there before trusting
        ModForge's saves with it.
      - A new game: START saves slot 1 in `GameStart`, then loads
        `CoreGameScene` with `SlotLoaded` -1 for the whole session
        (`Plugin.StartNewGame`). If START ever loads the slot instead, the new
        game's packs would be bound like a loaded save's - harmless - but
        `GameSaves` would no longer write their starting state there.
      - The save menu (in-game suite W3, W4): it opens from
        `9_MainCanvas/OtherHud/TopUIBar/List/saveandload/Image (2)` (the
        `List` shows as the mouse nears the top, `DistanceMouseCheck`); rows
        under `NanoSave/Content/Content/List/Viewport/Content` are
        `EmptySaveSlot(Clone)` (its `Button` makes a new save) and one
        `SaveSlots(Clone)` per save, newest first, each with a
        `SaveSlotComponent` whose `slotNumber` ('0001') the bridge's
        `save-row` reads; `Image (1)/Button (1)` overwrites. The menu stays open after a
        save, the top bar hidden under it (the suite's `OpenSaveMenu` uses it as it is).

## 4. Test tooling (1.8.0, Debug only)

`Tools/Game` (launch / bridge / stop / setup-test-game) and the plugin's
`DebugBridge.cs`. After an update: `setup-test-game.ps1 -Build`, then
`launch.ps1` + `bridge.ps1 -Commands "wait-ingame 120;ping"` must answer
`scene=CoreGameScene loaded=True slot=1` within ~10 s (1.8E: 8.2 s from launch,
6.2 s of it the engine starting).

- [ ] Scene names: the menu is `GameStart`, the game `CoreGameScene`.
- [ ] Loading: GC2 `SaveLoadManager.Instance.Load(slot)` / `HasSaveAt` /
      `IsLoading` - the same call the menu's Load button makes. It changes the
      scene FIRST and restores the save's variables after, so anything set "on
      arrival" must wait for `IsLoading` false (measured: set too early, the save
      overwrote it).
- [ ] Unity keeps window size/mode/monitor in `HKCU\Software\Arvus Games\Starmaker
      Story` (`Screenmanager*`, `UnitySelectMonitor*`) - shared by every copy of
      the game; `launch.ps1` puts them back when the test copy exits.
- [ ] Unity's top-level window class `UnityWndClass` (used by `-Visible`), and
      that Unity activates its window while starting (why the game runs on a
      desktop of its own).
- [ ] `rt-save _CameraTarget` (1.9.1) reads URP's `Renderer2D.m_CurrentColorHandle`
      (static) to pick `_CameraTargetAttachmentA` or `B`: the 2D renderer takes
      turns between them, every frame while post-processing runs, so a fixed
      name read a stale frame about half the time. Renamed, `rt-save` falls
      back to A and HDR captures can be stale again (S6's control would then
      pass for the shadow: check it fails).
- [ ] Rendering works on that desktop: `shot` gives a real picture once the
      load's fade-in is over (the first second is black).
- [ ] `UnityEngine.ScreenCapture` in `UnityEngine.ScreenCaptureModule`
      (reflection); `screen` uses `CaptureScreenshotAsTexture` at end of frame.
- [ ] The in-game checks of 1.8.0 (`InGameCheckPacksTests` exports `gamecheck`
      and `gameorder` into the test copy's `Mods`; results 2026-10-24):
      - Wait and Transitions on the real clock, to the frame: Wait 1 s = 0.994 s;
        a fade to black covers in 1.006 s and is gone 3.0 s after it began; the
        black screen with words covers in 0.751 s. Raised, the game's
        `Transition Root` sorts 251 and the plugin's own canvas 252, over the
        dialogue box (`Dialogue_Default_Dialogue(Clone)`, order 125); `screen`
        reads the frame fully black over a showing line.
      - A line a pack adds to one of the game's conversations
        (`8_Room_Talk/Kitchen/Annanotthere`) plays its sound, and its speaker
        label is the game's "You" in #B0B0B0.
      - Speaker labels: the TMP text carrying `TMPWordColorizer`; drawn colour
        = its colour. The colorizer holds one entry per word, so the last
        written wins - every paint must be all packs in load order
        (`SpeechColorApplier`). Main menu rows are `SMSModForgeBanner_<n>`.
      - ModForge's own load warning comes up over everything, transitions too;
        `click Continue` answers it.
      - ModForge's in-game look (1.8.0, `ForgeLook`, `ForgeEmblem`): the
        game's sprites `Semi Rounded`, `Semi Rounded - Stroke 2px`, `Rounded`,
        `Circle - 256`, fonts `Barton SDF` (titles) and `Curse Casual SDF`;
        each drawn or stood in for when missing. The blur behind a window is a
        copy of the game's own volume: `blur volume` (under NanoSave, main
        menu) or `NanoSave_Volume` (in the game; the Quest Journal's too),
        Beautify. The game renders in linear light: a black of alpha 0.7 only
        halves brightness (measured 255 -> 112 at 0.84), so dims are set high.
      - The main-menu notice: kept in the plugin's settings, `[Notices] Last
        shown`; `click Got it` closes it (bridge). Rows of the pack list are
        `SMSModForgeBanner_<n>`, its header buttons `..._About` / `..._Folder`
        (never clicked by a test: Explorer opens on the author's desktop).
      - `setup-test-game.ps1` mirrors the author's `BepInEx\config` into the
        test copy each time, so a test's own setting there (language, order,
        Last shown) is reset by the next build.
      - The test save (2026-10-24, IN_GAME_LOOK.md): the product name
        `Starmaker Story` once each in `Starmaker Story_Data\globalgamemanagers`
        (length-prefixed, after `Arvus Games`) and `app.info`, renamed to
        `Starmaker Tests` in the test copy - Unity's persistentDataPath and
        registry key follow it. Game Creator lists the save slots in slot 0
        (`NANOSAVE_0000\SAVE.GZ`, key `data-0000-slots`); a save's title is
        `m_Title` in `game_data.meta` (rich text shown in the Load window).
      - Measuring sound inside the game: a filter on each AudioSource is called
        ~47 times a second, but with `AudioListener.volume` 0 (`-mfMute`) every
        sample it gets is 0, though Unity culls none of the sources
        (`isVirtual` false). So `listen` hears nothing in a game muted that way.
        With `mute off` (the game's own volume up) and Windows' mute of the test
        copy left on (checked before and after; a process with no sound reads
        empty, the control) it measures, after the source's volume
        (2026-10-24): line sounds go by the SQUARE of their volume - 150 % =
        2.28x, 50 % = 0.25x, 200 % = 4.04x the 100 % level (GC2's channel
        squares; `GameAudio.Louder` scales the clip past 1); a line whose
        pattern has no sound plays nothing. Pack music is plain gain - 50 % =
        0.50x, 200 % = 2.00x (`SoundGain`). Pitch read back 440/880/330 Hz.
        Line sounds play on the pooled `User Interface/Audio Source`, music on
        `12_AudioPlayer/<key>`.
- [ ] The in-game suite (12.13, `Tools/Game/ingame-suite.ps1`,
      `InGameSuiteTests`) leans on these of the game's, 1.8E (2026-10-24):
      - Places: `5_Levels` children; a level drifts with the mouse
        (`ParallaxMouseEffect.startPosition`, private); journeys through
        `Upcoming-Level` / `Start-Transfer` and `10_Gameplay/TransferScene`'s
        Trigger; the Storage Room (`32_StorageRoom`) starts no conversation on
        arrival, the Beach (a date) and the hallway (small talk) can;
        Downtown's `NPCs` switches its crowd off on arrival (DisableChildren).
      - The World Map: `World_Map/Canvas/Core/Radial_Buttons/<district>`; a
        click during its opening fade goes nowhere (its CanvasGroup).
        Its look (2.0.0, MapLookRuntime, B8): the picture is `Core/Map_Big`'s twelve SpriteRenderer children
        (`Part1`, `Part1 (1)`...), each faded in by `FadeInAlpha` (private `fadeDuration`, 1 s, through the
        material's `_Alpha`); each ring is laid out by `ArrangeInCircle` (public `radius` 100, `flattenVertically`
        false, method `ArrangeChildrenInCircle`, children evenly round from angle 0). If any is renamed, the map's
        look silently stays the game's. While the map is closed `World_Map/Canvas` has scale 0 (measured, 1.8E):
        anything worked out through world matrices then is nothing, so the plugin places the pack's picture by the
        parts' own position, rotation and scale up to `Map_Big`; it logs a warning when the parts cover no space.
      - The night: `5_Levels/5_MyRoom/PlayerRoom_ButtonCanvas/Player_Room_Buttons/
        SleepButton`, on a Friday the weekend's `Stay`, then the payout's
        `Confirm`, then the morning's choice (`Relax`), then
        `6_Effects/Effect_Canvas/Game_Saved/Saved` - the packs' day turns
        there, and the morning's save gets them two frames later. Pack files:
        `Saves/NANOSAVE_0001/SMSModForge_<pack>.json` (and `.bak`, the one
        before).
      - Scenes under `4_CG_Manager-Sexy` (`pack:<id>.<key>/Core/Art`); the
        Starmaker gallery row `9_MainCanvas/Starmaker/Starmaker_Core/Gallery/
        Scrollarea/CoreGallery`; wallpapers `9_MainCanvas/Desktop/Wallpaper`
        and `9_MainCanvas/Wallpaperselection/UI_Core/List`, the chosen one's
        place in `Core[Wallpaper]`, read again by the desktop's own script each
        time it opens; the game's own are the first children, each named
        `Wallpaper (<its place>)` (`ChosenWallpaper.GamesOwn`, W7); busts under
        `2_Bust_Manager` (body on `MBase1`); a game screen patched:
        `vanillaui:9_MainCanvas/Quitagme`, further down too (1.8.3): its
        `Button/Text (TMP)` ("Desktop"), `Button (2)/Text (TMP)` ("Main Menu")
        and `Slider/Fill Area/Fill`; pack screens on the gameplay canvas
        `9_MainCanvas`.
      - Copies (1.8.3): the Pool's potted plant `5_Levels/8_Pool/8_Pool (2)`
        (sprite `PottedPlant`, a ParallaxMouseEffect), and the effect
        `6_Effects/CFXR2 Expression Loving (Timed)` with its child `Hearts`,
        both with a ParticleSystem.
      - Conversations: the skin's box is a root `Dialogue_*` (speech under
        `/Speech/`, choices under `/Choices/`, speaker `Actor`); Game Creator's
        `Story.Continue()` is a player's click; `Story.m_CurrentId` the line.
        The skin SKIPS a chosen option (NodeTypeChoice.GetNext) - ModForge runs
        its actions itself; every root plays in turn; a jump replays the
        target's plain-line ancestors (Story.StackFromJump).
      - A pack meeting a save for the first time catches the day up: its
        Daily refresh and on-day-change rules run once at load.

## The UI preview's copy of the game (1.8.3)

F10 and F11 in the in-game suite compare the editor's preview with screenshots of
the game. If either starts failing after an update, the game's art or fonts have
probably moved. Refresh the editor's copy from the running game:

- In the test copy, through the bridge: `font-atlas *`, `font-spacing`, `selectable-tints`, and
  `sprite-dump` (with `sprites-wanted.txt` beside the results, one sprite name per
  line). They write into the bridge's `shots` folder.
- `python Tools/Game/preview-data-from-game.py <shots folder>` puts them in
  `Resources/VanillaOverlays`: the coloured atlases of fonts with a "Custom Atlas"
  material, sprites in full colour where that costs little, each sprite's whole size
  and padding in its index, and each object's resting tint in its surface. Re-run it
  after re-extracting surfaces or sprites too: the extractors do not write these.

Assumed by the preview, and measured in 1.8E: the game renders in linear colour
space; TextMeshPro draws no uGUI Shadow or Outline; the last-resort font is
`LiberationSans SDF`.

## The FX tab's effects (1.10.0)

`Shared/Effects.cs` names the game's effects a template copies, by where they sit in CoreGameScene; the in-game
suite's P1 plays a pack's effects and changes the game's own points. If P1 or an effect stops showing after an
update, check, in the test copy through the bridge (DebugBridgeFx.cs):

- Each template's `GamePath` still exists (`fx-survey` lists every particle system; `fx-show <path>` plays a copy).
  The effect's own scripts are taken off its copy, so a copy cannot run the game's logic - a new script on one is
  fine.
- The social points: `Attractor_Canvas/Attractor_Follower` and `Attractor_Subscriber`, each an
  `ExplosiveUIParticleAttractor` (`particlePrefab`, `startPoint`, `endPoint`, `parentCanvas`, `explosionRadius`,
  `floatDuration`, `travelDuration`; `TriggerExplosion(int count)` - Harmony-patched for "how many"). `PhotoBonus`
  calls it (5 and 2, more with traits, cameras and ads) whenever one of `4_CG_Manager-Photos`'s photos turns on
  (`scripts PhotoBonus` writes what it does, UnityEvent calls included). Icons (`fx-icon`): "User" #8FDCFF,
  "Heart" #FF8FF8, 45 px.
- Sorting layers `Default`, `Bust`, `Photos`, `Foreground`; the room's art at Default -15..-1; every screen of the
  game a ScreenSpaceOverlay canvas (6_Effects/Effect_Canvas at 5, a conversation at 125) - `fx-layers`.
- The camera: orthographic, 5.4 high, at 0,0,-10 (`fx-layers`).
- ModForge's own particles copy a material of the game's that draws their picture, else
  `Mobile/Particles/Alpha Blended` / `Additive`; the Cartoon FX pictures keep their shape in the red channel.
- The pop-up words use `Curse Casual SDF Outline`.
- The editor's preview pictures (`Resources/VanillaFx`) come from the game: `png-save` and `fx-icon` into the
  bridge's shots folder, then `python -I Tools/Fx/fx-pictures-from-game.py <shots folder>`.

## The wet effects (after 1.10.0)

Every wet NPC and pack bust clones game objects by name; the preview's numbers are theirs. In-game checks S17 (an
NPC's towel), S20 (a bust's towel), S21 (an NPC's shower, every setting, the floor) and S22 (a bust's shower) fail
if any of this moves. Read them with the bridge's `particles <path>` and `particles-live <parent>`:

- [ ] **The towel**: `2_Bust_Manager/Anna_Towel/MBase1/Particle System` (rate 2, life 5, size3D 0.04 x 0.5, Box
      3.21 x 8.45, local 0,0, Particles/Standard Unlit, Bust/10) and `.../Particle System (1)` (rate 6, size3D
      0.08 x 0.8, local 0,-0.51 under MBase1 scaled 4). `WetDrops.TowelFirst/TowelSecond`, `WetEffects.TowelSecondShift`.
- [ ] **The shower**: `5_Levels/4_Bath/AnnaInShower/Particle System (1)` - by its whole path:
      `8_Room_Talk/Bath/AnnaInShower` is a talk's condition with the same name and no drops. Rate 200, max 400,
      life 2, prewarm, gravity 0.7, size3D 0.01..0.005 x 0.5..0.2, colour #2B3C6F3C..#6D81A4AC, alpha 1 to 0.77,
      Box 2 x 1 at -0.3,7.7, own scale 1.05321, Sprite-Lit-Default, Default/15. `WetDrops.Shower`.
- [ ] Both scale Local and simulate Local: only their own object's scale is in the box and the drops.

## A level's own canvases over the place preview (after 1.10.0)

The place preview draws a level's screen canvases - a copy of one in a pack's place, or the game's own in an
extension of its level - from the UI extraction (`Rendering/LevelCanvas`, `PlacePreview.LevelCanvas`). In-game check
S23 (a copy of the player's room's buttons, one moved, one switched off) fails if any of this moves:

- [ ] **The player's room's buttons**: `5_Levels/5_MyRoom/PlayerRoom_ButtonCanvas`, Screen Space Overlay, 1920x1080,
      sort order -3 (the interface, `9_MainCanvas`, is 0), its CanvasGroup faded in on arrival; under it
      `Player_Room_Buttons` (ParallaxMouseEffect) with `SleepButton`, `SkipToFridayButton`, `PCButton` ("Sit down"),
      `CalendarButton`, each anchored at its parent's middle, so a pack's X and Y (localPosition) are its anchored
      position. Re-extract the UI (`VanillaUi`) after an update, then run S23.


## The game's ambience: seagulls, beach sound, weather (after 1.10.0)

The place preview plays the game's own seagulls, beach loop and weather from `Resources/VanillaAmbience`, made by
`Tools/Ambience/ambience-from-game.py` from the bridge's `particles-json` / `audio-json` dumps (kept in `dumps/`).
Refresh it after an update (`Tools/Ambience/README.md`); `VanillaAmbienceDataTests` fails if a system, picture or
clip is gone or a clip's length is not the game's. Names this relies on:

- [ ] **`seagulls`** = `5_Levels/14_Beach/Particle System (2)`: sorting `Default/0`, multiply, picture BirdFlapAnim.
- [ ] **`rainOutside`** = `Weather_System_Outside/Prefab_Rainy_Day/Rain_Core/CFXR4 Rain Falling (Intense)`: sorting `Default/-1`, alpha, picture cfxr stretch rain blur.
- [ ] **`snowOutside`** = `Weather_System_Outside/Prefab_Snowy_Day/Snow_Core/CFXR4 Snow Falling`: sorting `Default/-2`, additive, picture procedural glow.
- [ ] **`windOutside`** = `Weather_System_Outside/Prefab_Snowy_Day/Snow_Core/CFXR4 Wind Trails(Clone)`: sorting `Default/0`, alpha, picture flat + trails cfxr stretch smoke fume.
- [ ] **`rainInside`** = `Weather_System_Inside/Prefab_Rainy_Day/Rain_Core/CFXR4 Rain Falling`: sorting `Default/-13`, alpha, picture cfxr stretch rain blur.
- [ ] **`rainInsideDrops`** = `Weather_System_Inside/Prefab_Rainy_Day/Rain_Core/Particle System`: sorting `Default/-13`, alpha, picture flat + trails cfxr sword trail mask light.
- [ ] **`snowInside`** = `Weather_System_Inside/Prefab_Snowy_Day/Snow_Core/CFXR4 Snow Falling`: sorting `Default/-13`, additive, picture procedural glow.
- [ ] **`windInside`** = `Weather_System_Inside/Prefab_Snowy_Day/Snow_Core/CFXR4 Wind Trails(Clone)`: sorting `Default/-13`, alpha, picture flat + trails cfxr stretch smoke fume.
- [ ] **`snowDriving`** = `Weather_System_Driving/Prefab_Snowy_Day/Snow_Core/CFXR4 Snow Falling` and **`windDriving`** = its
      `CFXR4 Wind Trails(Clone)`: the FX tab's `vanilla:snow` (its GamePath is that Snow_Core). Measured 2026-12-01: they differ
      from `snowInside`/`windInside` (rate 555, speed 15, Cone shape), so they are their own ids.
- [ ] **`windCar`** = `5_Levels/22_InsideCar/CFXR4 Wind Trails`: the FX tab's `vanilla:speedLines`; differs from the weather's winds
      (its bursts, rate, Cone shape; sorting `Default/-15`).
- [ ] `vanilla:rain`'s GamePath is the inside weather's `Rain_Core`, so its effect is `rainInside` + `rainInsideDrops`, each at its
      local position under Rain_Core times Rain_Core's scale (0.76) and the effect's Scale (the plugin copies the whole Rain_Core).
      `FX.GameSystemsOf` maps each template to its ids; the first is the one the effect's box is for.
- [ ] S36 (2026-12-01) holds each weather's systems to the game's, recorded with `particles-record` on each core switched on by
      `set-active` in a place set to no weather. Measured there: the weather's velocity-over-lifetime speed modifier (0.25 at
      birth to 1 at death) IS applied, and so is each system's simulation speed (the outside rain's 1.5): young drops fall at
      14.6, old ones at 35.2. The recorder's frame clock lags the particles' own under the rain's thousand particles (frames of
      22-25 ms: the particles age 3-12% more than the frame's clock), so S36 puts the game's moments on the particles' clock
      (their ages). A wind particle the game keeps after it dies, for its trail (dieWithParticles false), is a quad of no size
      that stays put: half the wind's records, left out. The winds' few random bursts make their count a matter of chance.
- [ ] S37: each weather's AudioSource as sounds.json has it. S38: with rainy-day on, a place set to Outside gets the outside
      rain from the plugin, and a place set to none after it has no weather (the game switches the cores off on the way:
      WeatherRuntime only ever switches them on, and needs nothing more).
- [ ] An effect's Area (after 1.10.1) stretches each system's `shape.scale` on the axis that lies along the screen's width and the
      one along its height once turned (`FX.AreaAxes`: the system's world rotation, then the shape's own, as Unity turns the
      shape). It relies on the game's camera being square to the world (looking down z): a turned camera would need its turn
      put in first. `rainInside`'s rectangle is turned 90 degrees about x (its y goes into the screen), so its Area height
      stretches its z, which has no size; the winds (`windInside`/`windOutside`) are turned 91 degrees about y, so their Area
      width is their depth (z). If an update turns any of these differently, `EffectAreaTests` says which. S39 reads the
      copies' shapes back with `particles-json` (the rain's `CFXR4 Rain Falling` and `Particle System` under its copy) and
      the rain's drops across with `particles-live`.

Sounds (each the AudioSource named, its clip read live by `audio-json`):

- [ ] **`beach`** = `5_Levels/14_Beach/Audio Source`: clip `soundjay_beach_main-01` (168.0 s), volume 0.4, loop True, group Master, spatial blend 0.0.
- [ ] **`rainOutside`** = `Weather_System_Outside/Prefab_Rainy_Day/Rain_Core/Audio Source`: clip `Light Rain` (130.8 s), volume 0.13, loop True, group Master, spatial blend 0.0.
- [ ] **`snowOutside`** = `Weather_System_Outside/Prefab_Snowy_Day/Snow_Core/Audio Source`: clip `Wind Loop NEW` (14.1 s), volume 0.06, loop True, group Master, spatial blend 0.0.
- [ ] **`rainInside`** = `Weather_System_Inside/Prefab_Rainy_Day/Rain_Core/Audio Source`: clip `heavy-rain-on-window` (15.1 s), volume 0.1, loop True, group Master, spatial blend 0.0.
- [ ] **`snowInside`** = `Weather_System_Inside/Prefab_Snowy_Day/Snow_Core/Audio Source`: clip `Wind Loop NEW` (14.1 s), volume 0.02, loop True, group Master, spatial blend 0.0.

- [ ] Rain_Core and Snow_Core are inactive in the scene and read anyway; the weather's place is its world position minus
      the main camera's (`weather.position`). The listener sits on the camera (listenerDistance 10 for the beach, 12.5 for weather).
- [ ] The preview's weather button (Task 9a of the ambience plan, 2026-11-30) plays a place's form as the plugin switches it
      (`WeatherRuntime.Tick`: Weather Inside = `Weather_System_Inside`'s cores, Outside = `Weather_System_Outside`'s): every
      system whose `weather` block names the form and kind (`GameParticleSystem.VanillaWeather`), standing at `weather.position`
      from the canvas's middle (the camera), not drifting with the level - both weather systems are at the scene's root. Its
      sound is sounds.json's `<kind><Form>` (`rainOutside`...). The button sits under the game's interface's day and mood,
      placed from the interface's drawn pixels (no position of them is assumed).

How the game's Unity (6000.0.64) draws and sets these, measured by the in-game suite (S28-S34, after 1.10.1; the bridge's
`particles-record` reads each quad the renderer bakes). After an engine update, run them again:

- [ ] The seagulls' picture BirdFlapAnim is read **Point**, with **one mip** (no smaller copies): the card reads its nearest
      texel (`PlaceSampling.Full`), WPF NearestNeighbor - S31 fails if either changes.
- [ ] At equal sorting layer and order (Default/0), the place's own seagulls draw **behind** an object's picture and an
      object's effect's birds **in front** of it (each renderer's tie) - S31; the preview sorts the ambience at tie 1 and
      effects at tie 3.

- [ ] A billboard aligned to its direction (`shape.alignToDirection`, the seagulls) is a card turned in 3D by
      `LookRotation(-startDirection, up)`, seen along the camera's axis (narrow, or mirrored from behind) - S28, `GameParticles`.
- [ ] A system scaling `Local` ignores every parent's scale, the level root's 0.79 too: its particles are in world units - S28.
- [ ] A curve's `*Multiplier` on a `TwoConstants` curve is its upper constant alone (Amount 2 on the seagulls' 2..1 rate was
      2..2 through it) - S30. Amount (S32), Size, Speed and Lifetime (S33) no longer go through it: every value of the
      curve is scaled. Only Gravity still sets a multiplier (`EffectSettingsOnSystem.SetCurve` follows).

The weather's modules, as the player reads them from systems.json (Task 7 of the ambience plan, 2026-11-30; read from the
running test copy and the game's files, not yet compared in the game - that is S31-S34 of step 2). After an update, refresh
the data and check:

- [ ] The weather's pictures are read **Bilinear with mips** (cfxr stretch rain blur 7, cfxr stretch smoke fume 7, cfxr sword
      trail mask light 8), unlike the seagulls' Point/1: `textureFilter`/`textureMipmaps` in systems.json, the player's
      `TextureFilter`/`TextureMips` - `GameParticlesTests.EachPictureIsReadAsTheGameReadsIt`.
- [ ] **Cartoon FX/Remaster/Particle Procedural Glow** (the snow's `cfxr proc glow soft p4 add`): its **Universal2D** pass (the one
      the 2D renderer runs; the UniversalForward pass adds a soft-particle depth fade the 2D pass does not have) draws
      alpha = min(1, min(30g, 1) x clamp(lerp(_GlowMin, _GlowMax, g), 0, _MaxValue) x colour alpha), g = max(0, 1 - r^2)^P,
      P from `_CFXR_GLOW_POW` (KeywordEnum P0/P2/P4/P8; the snow's 2 = P4, its only compiled variants P4 and P8); colour x
      `_HdrMultiply` when above 0. Snow: _GlowMin 0, _GlowMax 1.5, _MaxValue 2, _HdrMultiply 0. Read from the shader's compiled
      program (`Tools/Shaders/extract.py`, `sharedassets1.assets`, path id 4470 in 1.8E) - `GlowSettings`. A shader update
      may change the formula: extract it again and read the Universal2D fragment.
- [ ] The wind's own material **cfxr hidden** clips every pixel below alpha 1 (`_ALPHATEST_ON`, `_Cutoff` 1) and its particles'
      alpha is 0.2: the wind draws only its **trails** (PerParticle, textureMode Stretch, dieWithParticles **false**: a trail
      stays a second after its particle). The inside drops' own material (Sprite-Lit-Default) is at alpha 0: they draw only
      their trails (`cfxr sword trail bubbles hit`, which also dissolves through `cfxr sword trail noise bubbles` and boosts
      HDR x6 - not drawn yet).
- [ ] The wind systems are turned **91.29 degrees about y** (`transform.rot`): their box emits along its depth, which the turn
      sends across the screen - `GameParticlesTests.TheSystemsOwnTurnSendsTheWindAcross`.
- [ ] A system scaling **`Shape`** puts the whole hierarchy's scale (the weather's lossy 0.76) on where its particles start only;
      sizes and motion are unscaled - Unity's documented rule, not yet measured in the game.
- [ ] Stretched billboards are legacy (`freeformStretching` false, `rotateWithStretchDirection` true). Measured on the quads
      the renderer bakes (bridge `particles-record` with Rain_Core switched on by `set-active`; every drop of both rains, Task 7
      fix round 1). If an engine update moves any of these, the rain draws turned or shifted:
      - the picture's **u** (its width: the 64-px fade of the 64x8 `cfxr stretch rain blur`) runs **back along the motion**
        on the screen (+u edge at 180.000 degrees to the motion, sd 0.0001). The particle is the streak's **head**: u = 0 is
        on it and the middle is half a length behind (-0.50000 lengths at pivot 0). Its **v** is the width (|+v| = the
        particle's size) and lies **to the motion's right** in every drop. Out of the screen's plane it leans by up to 41
        degrees (median 10) for the outside rain's depth velocity, invisible on a streak under 2 px wide;
      - its length = width x `lengthScale` + **on-screen** speed x `velocityScale`. The ratio is uncorrelated with the depth's
        share of the speed (r -0.03; the speed in 3D gives -0.48). It runs 1-2% short, growing with age (r 0.91): the
        renderer uses the previous step's speed modifier;
      - the renderer's **pivot** (0, 2.5, 0) of the rain and snow, set to 0 with the bridge's `particles-pivot` as the
        control: a stretched quad moves **forward along its motion by 2 x pivot.y x size** (5.00 sizes inside, rms 0.00002;
        4.93 outside); a billboard (the snow) moves **pivot x size along its own edges** (2.500 sizes up, sd 0.0001). The
        player applies both (`GameParticle.OffsetX/Y`); a stretched quad's pivot x is unmeasured (0 everywhere).
      `GameParticlesTests.AStretchedRainDropIsDrawnAsTheGameDrawsIt`.

The weathers' colour (Task 8 of the ambience plan, 2026-11-30): each weather's core switched on through the bridge in the
PC's room, its particles off, by the in-game check **S35** (`InGameSuiteTests.Weather.cs`), then
`python Tools/Game/backdrop-from-game.py --weather <looks>` writes `VanillaAmbience/grading-<Form><Kind>.json` and its LUT
picture (`GamePost.Settings.ForWeather`). S35 holds the shipped files to the game and the game's frame, through the
preview's post-processing with them, to the game's screen (1.8E: within three levels at 99.80% outside, 99.98% inside, the
card 99.70%/99.97%; through the clear settings 0%). After an update run S35; when it fails, run the tool and S35 again.

- [ ] **Outside rain** = `Weather_System_Outside/Prefab_Rainy_Day/Rain_Core/rainy_day_vol` (profile `rainy_day_vol Profile`),
      **outside snow** = `.../Prefab_Snowy_Day/Snow_Core/Snowy_day_vol` (`Snowy_Day_Vol`): Volumes **global, priority 50, weight 1**.
      **Inside rain and inside snow** = `Weather_System_Inside/.../Rain_Core/Rain_Vol_Interior` and `.../Snow_Core/Rain_Vol_Interior`:
      both the profile `Rain_Vol_Interior Profile`, **global, priority 55, weight 1** - the same settings to the byte.
      Over `Core_Volume` (priority 5), the game's every frame.
- [ ] Every weather Volume holds **Beautify alone**: URP's grading (`_InternalGradingLut`, UberPost's `_Lut_Params`) is the
      level's with any weather on - the preview keeps the backdrop's table. The tool refuses otherwise.
- [ ] What each changes in Beautify's material (`Hidden/Kronnect/Beautify`, against no weather):
      - outside rain: tonemapExposurePre 0.6 (was 1), tonemapBrightnessPost 1 (was 1.3) - `_FXColor` (0.6, 1, 1000, 0.75);
        colorTemp 40000 K at blend 1 - `_ColorTemp` (40000, 1); Beautify's own **LUT `Dreamy LUT #10` at 0.75**; bloom
        intensity 0.5, threshold 0.75 (`_Bloom` 0.5001, ..., 0.5625), tint (0.476, 1, 0.983, 0.333), conservative threshold;
        `_AFData.x` 0.3999 (Beautify divides the flares' 0.2 by the bloom's intensity). Keywords added:
        `BEAUTIFY_LUT`, `BEAUTIFY_COLOR_TWEAKS`, `BEAUTIFY_BLOOM_PROP_THRESHOLDING`, `BEAUTIFY_ANAMORPHIC_FLARES_USE_LAYER`;
      - outside snow: as the rain, but **LUT `Matte LUT #2` at 0.5**, contrast 1.107 (`_ColorBoost.y` 1.0486), bloom tint
        (1, 1, 1, 0.333);
      - inside (both): **LUT `Dreamy LUT #19` at 0.5**, bloom intensity 0.2 (`_AFData.x` 0.9995), tint (0, 0.687, 1, 0.525);
        exposure and brightness the level's. Keywords added: `BEAUTIFY_LUT`, `BEAUTIFY_ANAMORPHIC_FLARES_USE_LAYER`.
- [ ] The three LUTs (sharedassets1 in 1.8E: path ids 4433, 647, 1133) are **1024x32 R8G8B8_UNorm, not sRGB, Bilinear,
      Clamp, one mip** (bridge `texture-save`): the preview reads them so (`GamePost.LutAt`, Post.hlsl `S2`).
- [ ] The programs the weathers' keywords run, extracted keyword set by keyword set from `globalgamemanagers.assets` (path id
      667 in 1.8E) and translated by `Tools/Shaders/dxbc_to_cs.py` + `dxbc_to_hlsl.py` into `GamePostWeatherProgram.g.cs` /
      `.hlsl`: pass 2 (the final pass) `p2_ps_16289` (+LUT, the inside weathers) and `p2_ps_16313` (+LUT +colour tweaks,
      the outside ones); pass 3 (the bloom's threshold) `p3_ps_20568` (+BLOOM_PROP_THRESHOLDING). The every-frame ones,
      extracted the same way (`p2_ps_14561`, `p3_ps_20567`), came out as `GamePostProgram.g.cs` has them, to the byte. The
      other bloom passes (5, 6, 7, 8, 9, 11, 12) have one variant each. `GamePost.Settings.UnreadKeywords` names a keyword
      none of these is for (`GamePostWeatherTests.EveryShippedPostIsReadWhole`).
- [ ] **The flares' left-out layers** (`BEAUTIFY_ANAMORPHIC_FLARES_USE_LAYER`, pass 17 `p17_ps_20638`): the Volumes let Beautify
      have the depth texture (ignoreDepthTexture False), so Core_Volume's anamorphicFlaresExclusionLayerMask **33 (Default|UI)**
      takes effect: Beautify draws what is on those layers into a picture of its own (`TempBuffer`, 960x540 R8G8B8A8) and
      the flares leave out where it is above 0.01. Measured with the outside rain on: **only the weather's own particles**
      are in it (1.8% of the screen, the drops) - the 2D renderer's sprites are not. With no particle drawn the program is
      the every-frame one times 1, so the preview's colour needs nothing of it; the particles' part is the weather button's
      (Task 9).

The weather's trails (Task 9c of the ambience plan, 2026-11-30): measured in the test copy with the bridge's
`particles-trails <seconds> <path>` (Debug only: `ParticleSystemRenderer.BakeTrailsMesh`, every vertex with its uv channels,
colour and the triangles, and the renderer's vertex streams) on the game's own `Snow_Core` and `Rain_Core` switched on with
`set-active`, and with `fx-show-centre` copies drawn in front (`fx-sort Default 32000`), the game frozen (`freeze on`,
`postfx off`) and `_CameraTarget` saved with the copy's renderer on and off (`fx-renderers on|off`). The analysis scripts
were the session's; the facts are these:

- [ ] **The trail mesh** (PerParticle, textureMode Stretch, both the wind and the inside drops): two vertices a trail point,
      **u 0 at the head (the particle) to 1 at the tail by the length along it** (u against length 3e-6 at worst; against the
      points' count 0.33), **v 1 on the side to the motion's right, 0 on its left** (177 of 177 wind sweeps), the two the
      particle's **current size** apart (times widthOverTrail; 1.0000 of the size on every wind sweep), laid across the trail's
      way in the screen's plane (the wind's to 1e-5; the drops' at 1.00-1.03 of the size where they turn). Triangles (i, i+2,
      i+1), (i+1, i+2, i+3): a strip over the pairs. The head is the particle's position; its pair is there twice when a vertex
      was laid that frame. **Vertices are laid forward and stay where they were laid** (a laid vertex moved 0 from one frame to
      the next at the median and the 90th percentile): one a frame once the particle is minVertexDistance from the last (the
      wind's 0.1 at 20 units/s: every frame, 0.17 apart at the copy's ~120 fps); the **tail moves smoothly** (a dead sweep's tail
      at 19.9 units/s), between the last two. The editor lays its points on a fixed grid of the particle's ages
      (`GameParticleSystem.TrailStep`) and walks them forward from the birth (`GameParticles.Trail`).
- [ ] The renderers' **trail vertex streams are Position, Normal, Color, UV** (`GetActiveTrailVertexStreams`), and the baked mesh
      has no uv1/uv2 and no normals. Its vertex colours are linear (the drops' colorOverTrail 0.4056 is 35/255), alpha as is.
- [ ] **The trail materials' program** is the Cartoon FX Ubershader's (`sharedassets1.assets` path id **4469** in 1.8E,
      extracted with `Tools/Shaders/extract.py`): its pass 0 is UniversalForward, its **pass 1 Universal2D** - the one the 2D
      renderer draws (URP 2D's `Universal2D` and `SRPDefaultUnlit` tags). The wind's trail (`_FADING_ON _ALPHABLEND_ON`) runs
      `p1_ps_72`: white x the vertex colour, alpha the picture's red x the vertex alpha (`_HdrMultiply` 0: x 1) - measured
      over the room: alpha scale 0.97-0.98, colour 1.03-1.06 of white. The drops' (`_CFXR_DISSOLVE _CFXR_LIGHTING_DIRECT
      _ALPHABLEND_ON`) runs **`p1_ps_71`**: colour = vertex colour x `_HdrMultiply` 6 x lerp(`_ShadowColor`, `_LightColor0`, a
      ramp of N.L) + four vertex lights - **the 2D renderer sets none of those lights** (`_LightColor0`, `_WorldSpaceLightPos0`,
      `_MainLightColor` all 0, read live), `_ShadowColor` is black: **the drops' trails are black** (in the game's frame they
      only darken: 0 of 28,556 pixels brighter; a fit of a constant colour gave under 0.03 of white, its sign changing across
      the screen). Its **dissolve reads TEXCOORD1, which the trail mesh does not carry: the card reads the trail's own uv
      there, (u, v, 0, 0)** - against the drops' darkening in the game's frame that reading fits with correlation 0.92 (none:
      0.26; z 0.5: 0.45; z 1: 0.25), alpha scale 1.01. So `_DissolveTex` (`cfxr sword trail noise bubbles`, path id 3224, BC4
      128x128, scale 1 x 0.15, scrolling -0.4 along u) plays no part (TEXCOORD1.z x it); what is left is the band from
      **u 1/2.1 to (1 + v)/2.1** (`_DissolveSmooth` 0.05, `_DoubleDissolve` 1; the game drew no pixel nearer the head than u
      0.45, the first at 0.48-0.50 on every trail). `GameParticleSystem.TrailDissolve`, `TrailSettings.ColourScale`; a trail
      material switching on another of the Ubershader's variant keywords is named in `UnreadModules` ("trailMaterial:...").
- [ ] **The flares' left-out layer** (Beautify's `BeautifyAnamorphicFlaresLumMaskPass`, decompiled): it draws the renderers on
      the Default and UI layers with their **SRPDefaultUnlit / UniversalForward** passes into an **ARGB32 picture the camera's
      size** (`TempBuffer`, R8G8B8A8_UNorm: linear bytes), cleared to black, against the camera's depth - the 2D renderer's
      sprites write none, so **what the scene hides is in it too**. Measured (`rt-save TempBuffer 78`): under the outside snow,
      its flakes and the wind's trails; under the inside rain, **its streaks all over the screen** (only the window shows them)
      and nothing of the drops' trails (black there too). The flares' threshold `p17_ps_20638` (now in
      `GamePostWeatherProgram.g.cs` / `.hlsl`) leaves out where that picture's brightest channel, read between texels, is 0.01
      or more. The preview draws the picture from its own game particles and trails (`GpuPlaceScene.FlaresLayer`,
      `PlacePreview.FlaresLayerNow`).
- [ ] **ModForge's own blur hides the flares' layer**: while a ModForge window is up in the game (the "Before you continue"
      notice at the test save's start), the plugin's copy of the game's blur Volume ("SMSModForge blur", priority 125) sets
      ignoreDepthTexture True over every weather's Volume, and the flares leave nothing out. Close the window (`click Continue`)
      before measuring anything of the weather's post-processing.

## The game's own wallpapers, sounds and tracks a pack changes (2.0.0)

- [ ] **Wallpapers** (`Model/GameWallpapers.cs`, plugin `WallpaperFactory`, checked by E3): 14, `Wallpaper (0)` .. `(13)`, each with
      its button `9_MainCanvas/Wallpaperselection/UI_Core/List/WallpaperButton (<number>)`. What unlocks each is listed by
      hand in `GameWallpapers.cs` from the button's `Trigger`; "Offer it even while the game keeps it locked" switches
      those `Trigger`s off. 12's lock has no variable behind it, so the game never offers it. If an update adds one, add its
      number, its picture and its lock.
- [ ] **What a wallpaper does to the desktop** (plugin `WallpaperShow.cs`, editor `Rendering/GameDesktop.cs`, checked by E6-E8):
      `9_MainCanvas/Desktop` has `Wallpaper` (the game switches all of them off and the chosen one on each time the PC opens,
      which is what starts and stops a wallpaper's own doings), `Internetbar` (its first child is the bar, its second the
      address box, the pictures after it the signs), `Buttons` and `Buttons (1)` (each icon with an `Image` and a
      `Text (TMP)`), and last an `Image` whose material `CRTOverlayWebsite` draws the lines (`_HologramStripeColor`, `_Alpha`).
      The icons are named in a pack by their objects' names.
- [ ] **The list of recordings** = `Resources/VanillaSounds/sounds.json` (255 in 1.8E), made again by
      `python -P Tools/Sounds/build_sound_list.py` from the test copy, then the copies by
      `SceneSoundPreviewTests.Make_the_copies_from_the_games_files`. A pack names a recording by Unity's name for it, so a
      renamed one is left alone and the editor's check says so. The groups are listed by hand in the script: a new recording
      it cannot place lands by the objects that play it.
- [ ] **Every way the game plays a sound goes through two methods** (`GameSoundChanges`, checked by E4):
      `AudioSource.resource`'s setter (`clip` goes through it) and `AudioSource.PlayOneShotHelper`. Game Creator's channel
      stops and asks by clip (`TAudioChannel.Stop` / `IsPlaying`), patched too. A new Unity version can rename any of the
      four; the log says so and the game's sounds stay its own.
- [ ] **A recording of the game's is told from a pack's of the same name** by its instance id: positive for what came from the
      game's files, negative for what a plugin made.
- [ ] **Tracks** (`GameMusicChanges`, checked by E5): a change is set on the AudioSource of the `12_AudioPlayer` child of that
      name (`Model/VanillaMusic.cs`), after the packs' own tracks are built. Its volume is times the game's own
      (`VanillaMusic`'s volumes, in the preview; the source's own in the game). `Music` sets one of its songs at each
      start, so it takes no loop marks.

## The Map tab's World Map (2.0.0)

The Map tab draws the game's World Map from `SMSModForge/Resources/VanillaMap/` (`map.json` and the parts' PNGs), made by
`python -P Tools/Map/map-from-game.py <test copy> SMSModForge/Resources/VanillaArtThumbs/VanillaLevelArt/vanilla_levels.json <out>`
from the game's files (it prints "12 parts, 34 scripts, 26 ring buttons" for 1.8E). Re-make it after an update and diff
`map.json`. Names and numbers this relies on:

- [ ] **The picture** = `World_Map/Canvas/Core/Map_Big`: 12 sprite parts `Part1` .. `Part1 (11)` at position (-379, 85),
      scale 100, each with its sprite's mesh (the tight outline, not the rect) and point/bilinear filter.
- [ ] **Its material**: AllIn1 Sprite Shader's program `p0_ps_258` with doodle, outline distort (`outline-distort.png`),
      gradient and FadeInAlpha (`Rendering/WorldMapMaterial.cs` is a port of it; `map-from-game.py` fails on another set
      of keywords). Resting `_GradBlend` 0.96, `_Alpha` 1, colours read as linear (the game runs in linear space).
- [ ] **Core** rests at (0, -50); a district's click scales it to 2 and moves it to its own target over 1 s at once, the
      1 s wait coming after (the button locked meanwhile); Return puts it back over 2 s (`WorldMapPreview.Run` plays
      the instruction lists as `map.json` has them).
- [ ] **The order of a list's steps** is the list's own array of references (an int32 count, then that many int64 ids),
      which comes before Game Creator's registry; the registry holds them in another order. `map-from-game.py` reads
      the array and fails when it cannot find one that names every step. Read in the registry's order (before
      2026-12-10) a district's click lit the district clicked before it and waited before zooming, which the game
      does not do (its screen at 0.25 s and 0.5 s: the ring opening and the district lit on the first click). All 58
      lists in `map.json` were held to the running game's (bridge `scripts World_Map`): the same steps in the same
      order.
- [ ] **The rings** = `World_Map/Canvas/Core/Radial_Buttons/<ring>`: 11 rings; each ring button's destination level
      (`map.json` `rings`, e.g. Seaside/Beach = `14_Beach`) is the number its click sets the global `Upcoming-Level` to,
      matched to the level catalog (the extractor fails on a number that matches no level, or several).
- [ ] **The district buttons** = `Core/District_Buttons/<name>`: 12 (Canyon starts off); each click shows the ring its
      instructions name (`WorldMapData.RingOpenedBy`), sets the global `worldmap-district` to its part and then lights
      it (`_GradBlend` to 0 over 1 s). If an update swaps the two, `WorldMapPreviewTests` fails on Seaside's blend.
- [ ] **Hover**: the district buttons scale to 1.3 over 0.3 s; ring buttons tint their label by (1, 0.278, 0.501)
      (`RadialButtonRuntime`, the same as the plugin's).
- [ ] **Its look on the screen**: the map is drawn by the main camera, so the room's post-processing is over it
      (`Core_Volume`: Beautify's tonemapping, vignette, bloom and light streaks). The preview puts the map through
      the same passes as the place preview (`WorldMapPreview.Look`, `PreviewBackdropManager.GameLook`). Compared with
      the running game side by side (2026-12-10, at rest and with Seaside open, the room switched off so the map is
      alone as the preview draws it): within 2 levels at Badlands, Evergreen and Foundry
      (`WorldMapPreviewTests.TheMapIsDrawnThroughTheGamesLook_AsTheGameShowsIt` holds those numbers). With the room
      shown its sunset window's bloom adds red near it (Foundry's red 56, not 42); the preview draws no room.
- [ ] **The game's own buttons a pack changes** (`gameMapButtons`, `GameMapRuntime`, checked by B10): each is named by its
      path under `World_Map/Canvas/Core`: `District_Buttons/<12>` and `Radial_Buttons/<ring>/<button>`; a renamed one is
      left alone, with a line in the log and a warning in the editor's checks. Relied on: the words are in a child
      `Text (TMP)`; a press is the one `Button` on it (`ButtonInstructions`), replaced when the pack leads it elsewhere;
      a ring's `EnableChildren` switches all its buttons on and `ArrangeInCircle` lays every child out, switched off or
      not, in sibling order - so one never shown is moved out of the ring.
- [ ] **Locks**: a locked place's button carries `Trigger`s (EventOnEnable) that only switch it off again, and "Show it
      even while the game hides it" switches those components off. If such a trigger ever does something else as well,
      that is lost with it. Which buttons have one is listed by hand in `Rendering/GameMapButtons.LockedOnes` (13;
      Foundry's Harbor has one too, on `Events_10[bafarm-unlocked]`, which is in no list, so it never locks);
      `Canyon` is the one district switched off in the scene, and nothing in the game switches it on.

## The people in the game's rooms (2.0.0)

`Model/GamePeople.cs` lists them, `PackPlugin/GamePictures.cs` changes them, `View/Controls/PlacePreview.GamePictures.cs`
draws the same; S43 checks them in the game (the Mall's Group_2).

- [ ] **Who they are**: what is drawn with a material named `NPCCoreMat*` (`VanillaLevelCatalog.IsNpc`), less the ones whose
      sprite is `Shadow` and a copy of a person under them: 152 in 20 rooms (`GamePeopleTests` holds the numbers, so it
      fails after an update that adds some: look at them, then change the number).
- [ ] **Groups**: children named `Group_*` that all start off are the game's choice of one on arrival (eight rooms).
- [ ] **Where a picture lies in its file** = `file` in `vanilla_levels.json`, made by `Tools/Scenes/level-sprite-files.py`:
      run it again after `vanilla_levels.json` is made again, or pictures cut from wide files (the `*_NPC_Rework_*` ones)
      go in as if they were whole.
- [ ] **Reflections**: what hangs under a person upside down (scale y below 0), and what stands beside it in a material
      whose name holds `Reflection` with the person's picture or one of those under it. In the Mall six people were given
      new pictures and their reflections still show the old ones; one (Group_2's `NPC (15)`) shows a picture nobody has.
- [ ] **What a mask replaces**: `NPCCoreMat` and `NPCCoreMatNoOutline` draw the picture as it is, one with a thin outline
      (`OUTBASE_ON`), lit by the room and tinted by the renderer's colour. Its wind is switched off. If an update switches
      it on, a mask would take that away too, and the mask box's note must say so.
