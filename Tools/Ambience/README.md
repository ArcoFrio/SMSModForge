# Tools/Ambience

The game's own seagulls, beach sound and weather, as the editor's place preview plays them.
`ambience-from-game.py` turns what the running game reports and what its asset files hold into
`SMSModForge/Resources/VanillaAmbience`:

| File | What |
| --- | --- |
| `systems.json` | the eleven particle systems (`seagulls`, `rainOutside`, `snowOutside`, `windOutside`, `rainInside`, `rainInsideDrops`, `snowInside`, `windInside`, and the FX tab's game snow and speed lines: `snowDriving`, `windDriving`, `windCar`), every module with full curves and gradients; each material's live shader properties (`properties`) and how the game reads each of its pictures (`textureFilter`, `textureMipmaps`, `textureInfo`) |
| `sounds.json` | the five sounds (`beach`, `rainOutside`, `rainInside`, `snowOutside`, `snowInside`) |
| `*.png`, `*.ogg` | the pictures the systems' materials name (every texture property: the inside drops' trail's dissolve picture too, though its program multiplies it by 0 - GAME_UPDATE_CHECKS.md, the weather's trails) and the clips, named after their texture and after their sound id; each material's `textureFiles` maps its properties to the files |
| `dumps/` | the bridge's raw files - the script's source |

## After a game update

1. Update the test copy and build the Debug plugin into it (never into the author's game):
   `powershell -File Tools\Game\setup-test-game.ps1 -Build`
2. Start the test copy (only if the author's own game is not running):
   `powershell -File Tools\Game\launch.ps1`, then `powershell -File Tools\Game\bridge.ps1 -Commands "wait-ingame 150"`.
3. Dump each system and sound with the bridge. The first word is the id, the rest the game path
   (the paths are in `GAME_UPDATE_CHECKS.md`, "The game's ambience"):

   ```
   particles-json seagulls 5_Levels/14_Beach/Particle System (2)
   particles-json rainOutside Weather_System_Outside/Prefab_Rainy_Day/Rain_Core/CFXR4 Rain Falling (Intense)
   ... (one per id)
   audio-json beach 5_Levels/14_Beach/Audio Source
   ... (one per sound id)
   ```

   Each writes `particles-json-<id>.json` / `audio-json-<id>.json` into the test copy's
   `BepInEx\plugins\SMSModForge\DebugBridge\b0` folder. Copy them into `SMSModForge/Resources/VanillaAmbience/dumps`.
   Rain_Core and Snow_Core are inactive in the scene; they are read anyway.
4. `powershell -File Tools\Game\stop.ps1`
5. Make the files (UnityPy; `-P`, not `-I`, since UnityPy is in the user's packages):

   ```
   C:\ProgramData\anaconda3\python.exe -P Tools\Ambience\ambience-from-game.py <test copy> SMSModForge\Resources\VanillaAmbience\dumps SMSModForge\Resources\VanillaAmbience
   ```

   `<test copy>` is the `StarmakerModForgeTest` property of `%USERPROFILE%\.sms\game.props`. The script is
   deterministic (the OGG muxer is told to be bit-exact): a second run writes the same bytes, so a diff shows only
   what the game changed. It needs `ffmpeg` on PATH.
6. `dotnet test SMSModForge.Tests --filter VanillaAmbienceDataTests`

A clip's `length` and every number come from the running game, not from the files: a static read of an AudioSource's
clip reference came back empty, which is why `audio-json` reads it live.
