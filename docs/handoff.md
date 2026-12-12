# Handoff: DrainSimMapEditor (DrainSim level editor)

Last updated: 2026-12-09 (project folder renamed `DrainSimEditor` -> `Sluice` -> `DrainSimMapEditor`)

## Goal
Build a standalone level editor for DrainSim (Steam appid 2963800, UE 5.6) that runs on Linux and Windows.
It writes the same scene files the in-game editor writes, so players can build levels faster and with more
freedom than the in-game editor allows: terrain sculpting, pre-filled water, puzzle gates, batch placement.

The methods are proven by a Python prototype. It is kept outside this repository, in the sibling folder `../DrainSimMapEditor-dev/python/` (local only, not published; it reads workshop files for testing). Its test level `02_construction_site` was played
in the real game (2026-12-09) and worked:
- the box truck spawned;
- basin B started full;
- A and C were filled by the river through the puzzle gaps;
- the player blocked both river inlets with dirt;
- the player drained all three basins through the embedded drains.

## Folder layout
| path | what |
|---|---|
| `godot/` | the editor (Godot 4 .NET project) |
| `tools/` | local Godot 4.7.2 .NET editor download (SHA-512 checked); git-ignored |
| `../DrainSimMapEditor-dev/python/` | **outside the repo:** Python prototype, file-format modules, level generators, game bridge, calibration notes |
| `../DrainSimMapEditor-dev/python/templates/` | base scene `testlevel_first` (from the user's own editor save) that generators start from |
| `../DrainSimMapEditor-dev/backups/barns_original/` | **outside the repo:** original files of the subscribed workshop map "Barns", used as the test slot |
| `../DrainSimMapEditor-dev/previews/` | **outside the repo:** in-game screenshots of the base-world presets (reference only) |
| `docs/handoff.md` | this file |

Run the prototype (from `../DrainSimMapEditor-dev/`) with `python3 python/build_construction_site.py` (`02_construction_site`) or
`python3 python/build_feature_test.py` (`03_feature_test`). They need no extra packages, take about 4 s, and write to SaveScenes.

### Feature test map `03_feature_test` (installed in the Barns slot, partly played 2026-12-09)
The construction site plus an east extension with everything else the prototype can place:
- **Basin D** with standing water and no drain: the player has to pump it out (pump on the rim, generator next to it).
  A delayed, timed source (`DelayAtStart` 90 s, `Duration` 20 s) refills it once.
- **Tool yard** (bucket, wrench, rake) beside the player start.
- **Jobs:** three mud piles, a broken pipe, a hydrant, an interactable grate, an on/off switch, and a dig area over the dirt pile.
  - Broken pipe: Summit's group (riser pipe, copper fittings, one spout 40 uu up) copied with `features.cluster`. Repairing with wrench + F works in game.
  - On/off switch (`BP_UtilityBox`, 50 uu up): works in game. It switches the electricity on and the street light reacts. Its start state can't be set from the file.
- **Lights:** a street light sunk 500 uu so its head is just above the floor, a spot light under the head pointing down
  (pole height 550 and arm 150 uu are estimates; the cone's alignment is not confirmed), a point light and a rect light.
- **Object showcase:** cube, sphere, cylinder and plane in all ten materials, plus the stairs blueprint.
  `BP_Wall` was removed: copies of it have no collision.
- **Green corner:** grass hills (meshes), trees and bushes.

`python/features.py` clones any gameplay blueprint from the smallest example in the workshop maps:
- attached actors come along (pump and generator outlets are stored in world coordinates);
- the height above the ground is taken from the example. Untested ones are set by hand: the pump floats without gravity, so it is set 5 uu above the ground.

Fixed on 2026-12-09: the dirt packed beside culvert pipes was not limited to the channel. It dammed the river,
raised part of basin C's floor and plugged B's outlet channel. Packing now stays within 6 voxels of the pipe.

## Game paths (Linux, Steam via Flatpak + Proton; `<SteamLibrary>` = the library DrainSim is installed in)
- Editor scenes: `<SteamLibrary>/steamapps/compatdata/2963800/pfx/drive_c/users/steamuser/Documents/DrainSim/SaveScenes/`
- Workshop maps: `<SteamLibrary>/steamapps/workshop/content/2963800/<item id>/`
- Editor voxel temp (used as a binary template): `.../AppData/Local/DrainSim/Saved/SaveGames/00_Editor_Temp_Voxel.sav`
- On Windows the same folders are under `%USERPROFILE%\Documents\DrainSim\SaveScenes` and `%LOCALAPPDATA%\DrainSim\Saved`.
  The editor must find both through settings or auto-detection; nothing may be hard-coded.

## Scene format (what the editor has to write)
A scene is a set of files that share one name:

| file | content | prototype module |
|---|---|---|
| `<name>.json` | actors (static meshes, gameplay blueprints), camera, materials | `scene.py` |
| `<name>_voxel.sav` | diggable dirt terrain: GVAS save holding a zlib-compressed Voxel Plugin world | `voxel_save.py` |
| `<name>_Ground.exr` | water-sim ground capture: 1024², float RGBA, uncompressed | `exr_io.py` |
| `<name>_Height.exr` | water-sim water surface | `exr_io.py` |
| `<name>_Velocity.exr` | R,G = flow (0.5 = still), B = water depth (uu), A = 0 | `exr_io.py` |
| `<name>_Thumbnail.jpg` | menu picture | |
| `<name>_minimap.jpg` | 768² top-down map, workshop items only, same area as the EXRs | |

### Coordinates (`python/world.py`)
- 1 voxel = 30 uu. Voxel (0,0) = world (0,0). Voxel z=0 = world z -3195. The default dirt surface is at voxel z 0.304 (world about -3186).
- EXR pixel = 511.5 + world / 15.36 (it covers about ±7860 uu). Image y increases with world +Y.
- Capture value = world_z + 1741. `Ground.exr` stores 4491 − capture.
- Voxel values are int16: negative = solid, positive = air, -32768 = untouched.
  The default slab value is `-2491 + 8191.43 * (z - surface)`. Chunks are 16³.
  A full save holds 32768 chunk records in the game's own order. The prototype copies that order from a workshop save;
  the new editor must generate it itself.

### Water (confirmed in the real game)
Use the Pools 2 workshop map's format:
- dry pixel: `Height` = ground;
- wet pixel: `Height` = ground + depth + 9, with `Velocity.B` = depth.

Other variants tried and rejected:
- **Flat-base dry Height:** dry pixels at a flat low value (about -1445). This came out inverted or left no standing water.
- **Moat-style:** a flat water surface with depth 0. This left no standing water in the real game.
- **Timed water sources:** sources that pour from above to fill a basin. They overfilled it, and water ran over the walls.

### Objects and gameplay actors
- Clone real instances from workshop JSON (`scene.asset`) so materials and settings are valid.
- Set `CollisionProfileName` to `BlockAll`: workshop copies can carry `NoCollision`.
- `FluxHide` tag: the water sim ignores the mesh. Without the tag the mesh counts as ground.
  Pipes and culverts need `FluxHide` plus an open slot in the dirt beneath them, because the sim is a heightfield.
- `BP_DS_WaterSource`: negative `Intensity` makes a drain, and `Duration` -1 means forever. Place sources well above the ground.
- `BP_MeasureVolume`:
  - `AreaSize` is a half-extent.
  - `MaxHeight` is the start level and `TargetHeight` the goal.
  - `ScanSize` = AreaSize / 151.7.
  - Give it the tags `CheckWaterHeight`, `FluxHide` and `Objective`.
- `BP_VehicleLoader` (the box truck) works on the concrete slab, 20 uu above it.
  It did not appear in play while it stood on the dirt plateau among other objects.

### Game bridge and base-world previews (2026-12-09)
`python/bridge/` drives the real game from outside (KDE Wayland, Steam Flatpak + Proton):
- `vinput.py`: virtual keyboard + mouse through `/dev/uinput` (the user has rw via ACL); KWin flat acceleration set over D-Bus so pointer moves are 1:1.
  In a level the pointer is captured, so only relative moves (`look:`) and `clickhere` may be used: `click:x:y` first slams the pointer into a corner and turns the camera.
- `shot.py`: screenshots with `spectacle -b -n` (full desktop is rendered at 2x; the game monitor DP-1 is 2294x960 logical).
- `game.py`: start through `flatpak run com.valvesoftware.Steam -applaunch 2963800`: it skips the launch-option dialog and uses the default (DX12); `steam://rungameid/` shows the dialog every time. Then title -> Play -> Continue -> board -> workshop icon -> Workshop tab -> Barns -> Start Mission. Boot about 35 s, level load about 70 s.
- `capture_previews.py`: per preset writes Barns (`build_preview.py`), reloads via Esc -> Back to Garage -> Yes -> E -> board ..., aims and saves `previews/<preset>.png`. Menu clicks get 0.5 s; the garage load (about 5 s) and the level load (about 70 s) are detected by the blue map-name bar of the loading screen (look-image pixel 300,365).
Findings:
- A level without a measuring area over water hangs forever on "Loading Meshes...". `build_preview.py` adds a small water pit with a `BP_MeasureVolume` whose `TargetHeight` is -100, so the goal is never met.
- The player start's rotation is ignored: the player always spawns facing +X. Aim with the mouse: 310 counts = 45 deg yaw; 3000 down clamps to straight down, then 300 up.
- The dirt square is smaller than the +-7680 uu voxel grid: a platform at (-6600, -6600) stands outside its corner.
- `CustomLevel` story levels: neither the package path (`/Game/DrainSim/LevelEditor/SubLevels/StoryLevels/01_HomeStreetEditor`) nor the bare name (`01_HomeStreetEditor`) loads anything, in the editor or in game (2026-12-09): the level looks like `blank`. `Level` 1 with the path (as North Works does) only loads `Level` 1 (flat grass, identical to `level1`), so the story levels are not offered as base worlds. Probably `CustomLevel` only resolves maps inside a mounted workshop `.pak`. Untested: the `Package.Asset` form.
- Previews of all 13 presets are in `previews/` (4588x1920, game monitor at full resolution; the "Water Level Overall" panel is still in the top-left corner). A full run (`capture_previews.py --start`) takes about 18 min: level load 48 s, about 93 s per preset.

### Editor bridge (2026-12-10, game v0.5.1.02)
`python/bridge/editor.py` drives DrainSim's own level editor, so "open it in the in-game editor and save it" no longer needs the user.
- The level editor is the Steam launch option "Launch Level Editor" = `DrainSim.exe -DrainSimEditor` (found in Steam's `appinfo.vdf`).
  `-applaunch 2963800 -DrainSimEditor` starts it without the launch dialog. There is no way into it from the garage or the title menu.
- The mouse is free in the editor, so absolute `click:` works everywhere. Ready check: the orange "DS" logo (look pixel 8,5). Boot about 45 s.
- Commands: `start`, `open <scene> [out.png]`, `saveas <name>`, `roundtrip <scene> [<name>]` (open, save as `<scene>_ingame`; refuses to overwrite the source),
  `play` / `stop` (Shift+P / Ctrl+P), `look <png>`, `quit`. Opening uses File > Open Scene and types the name into the dialog's "Level Name" field.
- `vinput.type_text` types through the user's German layout (y/z swapped, `_` = Shift + the `-` key; `DRAINSIM_BRIDGE_LAYOUT=us` for US).
  `drive.py` gained `type:<text>`, `combo:ctrl:s` and `fly:<key>:<sec>[:dx:dy]` (right button held: WASD flight and turning in the editor viewport).
- Opening a scene takes under 2 s and no longer rewrites its files. Save As writes json, three EXRs and thumbnail within 0.2 s.
- `game.py` / `editor.py` match the game process with `[W]in64-Shipping.exe DrainSim`: the plain pattern made `pkill -f` kill its own shell.
- Open question: Save As of `lamps_test` and `water_test` (both have our `_voxel.sav`, the pool's dirt walls show in the editor) wrote **no** `_voxel.sav`
  for the copy. Reopened `water_test_ingame` (after `lamps_test`): the dirt pool and the dirt floor are gone, only the grey blank-level floor
  and the pool's outline show. So Save As of an unedited scene loses dirt we wrote (caveat: the editor carries some state over from the
  previous scene). Next: dig once in the editor before saving to see whether the game then writes a `_voxel.sav`.

### Asset survey and zones (2026-12-10)
Results in `docs/asset-survey.md` (what loads, recommended / not recommended prefabs, how each zone works).
- Method: generated scenes `SaveScenes/zz_assets_00..07` (294 blueprints), opened and re-saved by the game (`*_ingame`):
  276 kept, 18 dropped. `zz_picks` = 51 gameplay candidates for a look; `zz_zones` = zone play test (inconclusive, see survey).
  Scripts for these are in the session scratchpad only; the method is simple to redo (one actor per class, transform + empty tags).
- The game's Content Browser: Root has AllContent (100 mesh packs), BasicAssets (7: grid material + basic shapes), DrainSim
  (= pak `LevelEditor/EditorAssets`: 15 blueprints + Lamps 3 + Required 3), Materials. Search covers all folders; the type
  filter "Blueprint" shows nothing (game bug). Dragging a tile into the viewport places it.
- **Test-scene gotchas:** the game's New Scene template ("Basic Stuff" folder) contains a water source that pours forever and an
  example goal that is met at once (rating screen). Remove both in test scenes. In the editor's play mode the player drops in
  below the editor camera, not at the player start. `FluxHide` on a mesh = the water sim ignores it.
- Bridge additions: `editor.py new`, the "save changes?" prompt (answered No; it can appear up to about 4 s late), the
  "classes not found" warning (screenshot kept, Ok clicked); `drive.py` `dclick:`, `rclick:`, `drag:`, `wheel:`; all letters
  and digits as key names. `pak_index.read_file` pads the Oodle output buffer (it crashed with "corrupted size vs. prev_size").
- Flood zone cannot fill water (no logic, minimap only). Story levels use FluidFlux source actors in a `_Water` sub-level.
  Our water source has Mode 0/1/2 = Add/Set/Adjust (plugin enum `BE_FluxMode`) and a box area from its scale: that is the
  "area that fills slowly". **Tested in game (Barns, 2026-12-10):** Add spreads water from a round patch over the whole floor;
  Set holds its round patch at a level = Intensity (1 keeps it dry, 150 floods the surroundings like a reservoir). Details and
  what is still untested: `docs/asset-survey.md`. Barns now holds the Set-only test map (`barns_set.py` in the session scratchpad).
- Open Scene asks "save changes?" **after** pressing Open (New Scene asks before); `editor.open_scene` checks both times.
- Never `pkill -f` with a pattern that also appears in the command line itself (killed the running shell twice); use `[x]` tricks.

### Reading the game's packages (checked 2026-12-09)
- 23 `pakchunk0*-Windows.pak` files, pak **version 11**, index **not encrypted** (no AES key needed), compression **Oodle**.
- Every landscape file is Oodle-compressed (`LVL_0n_LandscapeN.umap/.uexp/.ubulk`; the `.ubulk` is 695272 bytes uncompressed for each landscape,
  probably the heightmap textures). Listing tool: `../DrainSimMapEditor-dev/python/pak_index.py <pak> [filter]` (reads the pak v11 directory index).
- The game has no separate Oodle library (it is linked into the exe). Open-source decoders exist (`powzix/ooz`, `baconwaifu/ooz`,
  the Rust crate `oozextract`), but none of them has a license file, so none is shipped in this repo.
  CUE4Parse itself expects the official `oo2core` library.
- **Landscape heights (user's decision 2026-12-09: decode with Oodle, publish only the heights):** `godot/data/landscapes/level1..7.r16` + `landscapes.json`.
  Made by `../DrainSimMapEditor-dev/python/extract_landscapes.py` with a local build of `baconwaifu/ooz` (dev folder only).
  - Storage: `LandscapeTextureStorageProvider` heightmap = big-endian int16 deltas, running sum over the stream from 32768, top mip 512 x 512.
  - Tiles of 63 x 63 quads share edge pixels; unique grid 505 x 505 (504 quads per side).
  - Placement: location (-25200, -25200, z0), scale 100: the landscape spans +-25200 uu around the world origin.
    z0 = -3140 for all levels; z = z0 + (h - 32768) * 100 / 128. The other (-25200, -25200, z) triplet in the level is the bounding box
    (min, size); Level 4's box (-3168.125 .. +1614.69) equals the decoded height range exactly, which confirms the formula.
  - Levels 3 and 7 have the same heights as 2 and 6 (they only add trees). Level 1 is flat at -3140, 46 uu above the default dirt surface,
    which is why the dirt square is hidden in the `level1` preview.
  - Check against the in-game previews: the Godot viewer rendered from the preview camera (UE eye (-6600, -6600, 2474), yaw 45, pitch -7,
    horizontal FOV 90) gives the same horizon as the game for Levels 2, 5 and 6 (peak positions match). Level 4 matches in peaks and rock bands,
    but the game shows its left side higher (unexplained; possibly a different aim in that capture run).
  - Textures, materials and foliage are not extracted; the editor uses its own.

## Feature catalogue for the editor
Compared on 2026-12-09: every actor class and setting in the 19 other workshop maps against `03_feature_test`.
The editor's catalogue should offer all of these.

### Already proven in the prototype
- **Terrain:** voxel dirt (raise, carve, ramps, gates, plugs, piles), hard-dirt panels, concrete slabs, ramps, boulders.
- **Water:** standing water (Pools 2 format), river with source and infinite drain, embedded drains,
  timed and delayed sources (`Duration`, `DelayAtStart`), measuring areas (`BP_MeasureVolume`).
- **Pipes:** culvert pipes over an open dirt slot.
- **Gameplay objects:** truck (`BP_VehicleLoader`), player start, pump with outlets (`BP_Interaction_Pump`), generator (`BP_Generator_MK2`),
  bucket, wrench, rake, mud (`BP_FluxNiagaraActorMud`), dig area (`BP_FluxNiagaraActorDig`), broken pipe (`BP_FluxNiagaraActor_Fountain`),
  hydrant, interactable grate (`BP_Grate`), on/off switch (`BP_UtilityBox`), stairs (`BP_Stairs`).
- **Lights:** street light, `BP_QuietPointLight`, `BP_QuietSpotLight`, `BP_RectLight`.
- **Decoration:** primitives (cube, sphere, cylinder, plane) in ten materials, any static mesh copied from a workshop map, vegetation.

### Still to add (seen in workshop maps, not in the prototype yet)
Helper objects:

| Class | Used in | Purpose (from names and settings; not tested) |
|---|---|---|
| `WaterBlocker_C` | 5 maps (Dome, Jade Citadel, ...) | Thin cube walls (about 0.1 thick, 7.8 high) with no player collision. Probably an invisible wall for water only. |
| `BP_PlayerBlocker_C` | 4 maps | Invisible wall that only stops the player (collision profile `Pawn`). |
| `BP_NavLink_C` + `BP_NavLinkTarget_C` | 3 maps | Pairs named "Excavation hose crossing": points where pump hoses may cross obstacles. |
| `BP_NavmeshBlocker_C` | 2 maps | Huge boxes named "woodland hose limit": areas hoses can't be laid in. |
| `BP_FluxNiagaraActorParticles_C` | 2 Harbourline maps | Named "Drain water effect": the visual effect at drains. |

More of the same kind:
- other lights: `BP_Spotlight_C`, `BP_FluorescentLight_01_C` / `_02_C`, `BP_PointLight_C`, the plain engine `RectLight`;
- the older generator `BP_Generator_C` (32 outlets);
- buildings `House03_C` and `House05_C` (Pools 2 only);
- `BP_Measure_C`: 19 hidden cubes in Pools 2 only, purpose unknown;
- `BP_Wall_C`: copies have no collision, so the editor must set collision itself or leave it out.

Map-wide settings (one value per map):
- **Weather** (`BP_WeatherProxy`): `WeatherPreset` (0, 3, 4, 7, 12 seen), `RainParticles`, `ThunderLightning`, `WindIntensity`,
  `TimeOfDay` (820 to 1730 seen), `ExposureBiasDay` / `ExposureBiasNight`, `Saturation`, `WaterTypes` (0, 3, 4, 7, 8 seen).
- **Base world** (`BP_EditorStreamLevelLoader`): `Level`, `Background` (0 to 3), and `CustomLevel` / `CustomLocation` for a world from a custom package.
- **Directional water sources:** `Velocity` on `BP_DS_WaterSource` (2 maps), plus `WaveIntervals` (never non-zero in the maps).
- **Level controller:** `RatingMin` / `RatingMax` (already written, but not exposed as a setting).
- **Custom content:** `MountedPaks` (asset packages shipped with the map) and `DynamicMaterialLibrary` / `Materials` (tinted material instances,
  referenced by GUID from the actors). Both need assets made in Unreal 5.6.

### Placement rules learned in game
- Copy a blueprint together with its attached actors, and move them as one group.
- Take the height above the ground from the workshop example, then check it in game:
  - pump: 5 uu, it has no gravity and floats;
  - broken pipe: within reach, about 40 uu, with nothing in front of or under it;
  - on/off switch: about 50 uu;
  - street light: about 16 uu into the ground.
- Rotate the root and its children around the root pivot.

## How to test in the real game
- **Quick check:** load the scene in the in-game editor. Restart the game, or load another scene first: the editor carries the previous scene's water and terrain over, and rewrites a scene's EXRs when it loads it.
- **Real game:** copy the files into a subscribed workshop item folder and rename them to that item's file name.
  The test slot is Barns: `.../workshop/content/2963800/3846326208/barns.*`.
  - A Steam "verify files" or an item update restores the original.
  - The original files are also kept in `backups/barns_original/`.
  - The leftover folder `.../workshop/content/2963800/9999999901/` (a made-up ID) is unused and can be deleted.

## Known rough edges
- The thumbnail is copied from the base scene; the minimap is a simple colored height render.
- `voxel_save.py` needs two game-written files as binary templates: the editor's temp voxel save, and a workshop save for the chunk order.
  - The editor must ship its own template bytes. It must not depend on other players' workshop content.
- The old experiment scripts (`build_terrain*.py`, `build_wavy*.py`, `build_sculpture.py`) read SaveScenes directly and are partly broken.
- Prefilled river water sits on a slope, so it starts flowing at once. That is fine for a river, but it is not standing water.

## Godot viewer (started 2026-12-09)
`godot/` is a Godot 4.7.2 .NET project (C#, .NET 8 target):
- `scripts/Landscape.cs`: loads `data/landscapes/level<n>.r16` + `landscapes.json`, builds a 505 x 505 mesh and a HeightMapShape3D collider.
- `scripts/WorldCoords.cs`: Unreal (cm, Z up, left-handed) -> Godot (m, Y up): (x, y, z)_ue -> (x, z, y)_godot / 100; not mirrored.
- `shaders/terrain.gdshader`: our own look (procedural noise grass, dry patches, rock by slope); no game textures.
- `scripts/EditorScreen.cs` (was `Main.cs`): sky, sun, fog, the level's base world, fly camera (`FlyCamera.cs`: horizontal FOV 90 like Unreal).
  Command line: `Godot --path godot -- --level N --shot out.png [--size 1600x670] [--cam x,y,z,yaw,pitch] [--zscale 100]` renders a view and quits.
- `scripts/DirtAreas.cs`: dirt areas on the voxel grid (rectangles, 30 uu cells), drawn following the ground and raised `RaiseUu` (50 uu)
  above it; plus the default dirt slab (+-7680 uu at -3186). Tool: "Place dirt" + left-drag on the ground.
- `scripts/SceneExporter.cs` + `scripts/Formats/` (C# port of the prototype's writers): "Export to Barns test map" writes
  barns.json / _voxel.sav / _Ground/_Height/_Velocity.exr / _Thumbnail.jpg into the Barns slot (`GamePaths.cs` derives every path from
  the DrainSim folder; auto-detected from Steam's libraryfolders.vdf, saved in user://settings.json).
  - Voxel save: GVAS wrapper from the game's own `Saved/SaveGames/default_voxel.sav` (fallback `00_Editor_Temp_Voxel.sav`); chunk order =
    Morton curve over the 32^3 chunk grid (bit b of x, y, z -> bits 3b, 3b+1, 3b+2; verified equal to the game's order). No workshop file needed.
  - EXR: header and offset table byte-identical to the game's own captures (chromaticities 0.68/0.32, 0.265/0.69, 0.15/0.06, 0.3127/0.329).
  - Scene: base_scene.json (the user's own `testlevel_first`) reduced to the required actors + a water pit with a measuring area that can
    never be met (TargetHeight -100); player start on the first dirt area.
  - Command line: `--level 2 --dirt -20,-20,20,20 --game <DrainSim dir> --export-barns` exports without the UI.
- Export targets: "Export to level editor" (SaveScenes/<name>, `--export-scene NAME`) and "Export to Barns test map" (`--export-barns`).
- Exported dirt works (2026-12-09, after a long hunt): see "Voxel dirt in play mode" below for the two conditions.
- Still missing for the base worlds: trees of Levels 3/7, the distant backdrop of `Background` 1/2, the area beyond +-25200 uu.

### Editor UI, phase 1 (built 2026-12-09, not yet tested by the product owner)
Target and decisions: `docs/ui-spec.md`. Phase 1 = the frame around the editor:
- `scripts/App.cs` (main scene `scenes/App.tscn`): switches between the menu screens and the editor. Command line:
  `--screen start|setup|browser|create`, `--open FOLDER`, `--create-level "Title:N"`, `--projects DIR` and `--scenes DIR`
  (this run only, not saved), `--ui-shot out.png` (window with UI, then quit). The old editor options (`--level`, `--dirt`,
  `--export-scene` ...) still open a temporary level.
- `scripts/Ui/`: `UiTheme.cs` (dark water blue, built in code; controls under a CanvasLayer do not inherit the window theme, so every
  screen/HUD root sets `Theme = UiTheme.Shared`), `Widgets.cs`, `StartScreen`, `SetupScreen` (first run + Settings), `BrowserScreen`,
  `CreateScreen`.
- `scripts/AppSettings.cs`: user://settings.json (DrainSim folder, level editor folder override, project folder, autosave minutes and
  backups, mouse sensitivity, invert Y, fly speed, FOV, UI scale). Default project folder: `~/Documents/DrainSimMapEditor/projects`.
- `scripts/LevelProject.cs`: `projects/<slug>/level.json` (format 1: title, description, base_world, dates, last_exported, camera,
  dirt areas and spheres), `thumbnail.jpg` (640 x 360 from the editor camera on every save), `backups/level_<time>.json` (previous
  versions, newest N kept). Folder name = slug of the title = scene name on export. Rename moves the folder.
- Editor: saves on Ctrl+S, on autosave (only when changed), on "Save and exit to menu" and when the window closes. Esc menu: resume,
  save, export, exit. Export asks before replacing a scene in SaveScenes that this level never wrote. Thumbnails come from a second
  camera in a SubViewport, so the HUD never flickers.
- `data/previews/level0..7.jpg`: base-world previews rendered by the editor (bird's-eye `--cam -24000,-24000,9000,45,-24`,
  level 0 `--cam -14500,-14500,5200,45,-22`). Levels 3/7 look like 2/6 because trees are not drawn yet.
- Tested here: all screens rendered and checked by screenshot; create -> export -> re-export run end to end into scratch folders
  (folder slug, backups, thumbnail, scene files). Not tested: clicking through the UI by hand, native folder dialogs, autosave timer.
- Release note for later: `.r16`, `.json` and the preview images are read as raw files; the export preset must include them.
- Old test scenes 04-14 and 16-34 were deleted from SaveScenes (user's request). Kept: `00_reload`, `02_construction_site`,
  `03_feature_test`, `15_debug_Voxel_dirt`.

### Phase 1 feedback round (2026-12-09)
Product owner's test of phase 1, and what changed:
- "Level editor folder" is now "SaveScenes folder" with a one-line explanation.
- Create level cards: `data/previews/level<n>.jpg` = render from inside the play area (`--cam -12000,-12000,<ground+2200>,45,-7`,
  level 0 from outside), `level<n>_map.png` = relief map from the heights with the play area outlined, drawn as an overlay.
  Made by `python/make_preview_cards.py` in the dev folder. "+ trees in game" badge on 3/7. "3D view" opens `Ui/WorldPreview.cs`
  (own World3D in a SubViewport, orbit/zoom, play area frame).
- **Bug: dirt placed away from the cursor.** The landscape collider sat one corner height (31.4 m) below the drawn terrain:
  `a + b with { Y = 0 }` applies `with` to `b` only. Fixed with parentheses in `Landscape.cs`. Probe test
  `--open <level> --probe-dirt` prints click vs drawn-dirt screen positions: 30-170 px off before, 2-5 px after.
- "Finish level" (`EditorScreen.Finish.cs`): description, preview picture (photo mode or image file -> `preview.jpg`, 1920 x 1080,
  exported as the scene thumbnail), checks, export, publish steps. Tests: `--take-photo`, `--finish`, `--photo`.
- One place per action: Save/Export left the HUD; Esc menu has resume, save, quick export, exit; Finish level is top right.
  The level browser's header "Create level" button is gone (still shown when there are no levels).
- Flying: Space up, Shift down, Ctrl faster (forward/up/down only, so Ctrl shortcuts never move the camera), WASD by key
  position. Test `--test-fly` feeds real key events: Space +3.3 m, Shift -3.4 m, Ctrl+S 0, Ctrl+W 4x forward.
- Start screen: "Continue" column with the three latest levels and their pictures.
- Not done: the Tab prefab menu (phase 2).

### Phase 1 feedback round 2 (2026-12-09)
- **Dirt far away "misaligned":** reproduced with `--probe-dirt` (now also near the horizon). Inside the dirt square the dirt
  lands under the cursor; beyond it the click hits ground outside the voxel world and `MakeArea` clamps the area to the
  square's edge, so it shows up elsewhere. Dirt cannot exist outside the 153.6 m square (game limit), so: the editor draws the
  square (`DirtAreas.BoundsFrame`, blue line following the ground), the crosshair turns into a red X with "Dirt only fits
  inside the blue frame", and a click there places nothing (classic mode: "not allowed" mouse cursor). A drag that starts
  inside may end outside; the area stops at the frame.
- **Mouse-look flying:** the mouse is captured in the editor and always looks around; crosshair in the middle; dirt is
  placed at the crosshair (press, look/fly, release). Alt (hold), menus and dialogs free the cursor. Classic hold-right-mouse
  mode is a setting ("Look only while holding the right mouse button"). Test `--test-dirt-drag`: press, strafe, release gave
  the area (-15,-148)-(-1,-73); aimed outside the frame, nothing was added.
- Finish level checks have more spacing.
- **Open issue (fix later):** quick export writes into SaveScenes only; testing it in play mode needs a workshop item id
  (the dev route uses the Barns item) or another way to start an exported scene in the game. Also in `docs/ui-spec.md`.

### Phase 1 feedback round 3 (2026-12-09)
- **Note for later (product owner): invisible walls.** In game, some interactions hit invisible walls. Every invisible object the
  editor exports (or will export) gets a visible outline in the editor, and the product owner tests each one in game to find out
  what it does. Candidates in today's export: the measuring area over the hidden water pit (`BP_MeasureVolume`, far corner), the
  hidden spawn pad (`Editor_SpawnPad`, FluxHide but BlockAll collision), and the template's other volumes (post-process volume).
  Not investigated yet.
- **Undo/redo:** `DirtAreas` keeps snapshots (200 steps): Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z by key label, plus Undo/Redo buttons.
  Test `--test-stack` sends real key events.
- **Map border:** the blue line is now a wall around the dirt square, 6 m high, accent blue fading from 75 % at the ground to
  clear at the top (`DirtAreas.BoundsFrame`); texts say "map border".
- **Scale:** geometry is right (the earlier horizon check), but the view was narrower than the game's. DrainSim's own settings
  (`Saved/Config/MenuSystemConfig.json`) have `FieldOfViewHorizontal: 90` with `DisplayAspectRatio: 16:9`, and the game keeps the
  vertical angle on wider screens (an ultrawide shows about 107 degrees). The editor now does the same (`FlyCamera.ApplyGameFov`:
  KeepHeight, vertical = 2 atan(tan(FOV/2) * 9/16)) and takes its default FOV from the game's settings file. A fit against the
  old in-game capture `previews/level2.png` (4588 x 1920) matched best at about FOV 120 on that rule; the capture's exact camera
  spot is uncertain, so this is not proven. Also added close-up grass detail (10-50 cm) to the terrain shader for human scale.
  Ideas if it still feels small: lower default fly speed (20 m/s), start the camera nearer the ground, reference objects (truck,
  player), walk mode (phase 2).
- **Window:** opens on the screen chosen under Settings > Display ("Where it was last" by default; screen, maximized state saved
  on quit). Under XWayland here: screen 0 = 3440 x 1440 (main), screen 1 = 2880 x 1620 (the 1920 x 1080 monitor at 150 %). The
  product owner's settings were set to screen 1.
- **Dirt on dirt stacks:** each area's top = what lies under it (ground or earlier areas in that column) + its raise, per column
  (`DirtAreas.TopUu`, cached per column). Areas get collision, so the crosshair aims at dirt tops. The spawn pad and the EXR tops use
  the highest surface. Checked: editor heights -3185.9 / -3135.9 / -3085.9 uu for 0/1/2 layers equal the zero crossings in the
  exported `_voxel.sav`.

### Thumbnail badge (2026-12-09)
- `Ui/Badge.cs`: "Made with DrainSimMapEditor" / "Map editor by Sejiko" (the second line credits the tool, not the map) with a
  drain-grate logo, drawn by the editor into a transparent SubViewport once and blended into the bottom-right corner of the
  exported `_Thumbnail.jpg` (scaled to the picture's width). Per level `badge` in level.json, default on; checkbox in Finish level,
  whose preview shows the stamped picture. Checked: badge off leaves the corner identical to the chosen picture.
- Found while testing: pictures included the map border. Editor-only helpers now sit on render layer 2
  (`DirtAreas.EditorOnlyLayer`) and the picture camera leaves that layer out.

### Phase 2: editor basics (built 2026-12-09, waiting for the in-game test)
- Prefabs (`Objects/Prefabs.cs`): wall, floor, block, ramp, pillar, pipe section, ball (the level editor's basic shapes
  `/Game/QuietRuntimeEditor/UserContent/BasicAssets/SM_Cube|SM_Cylinder|SM_Sphere`, 100 uu, centred pivot), dirt area (selects the dirt
  tool), player start, truck spawn (one each). Ten game materials (`MI_ConcreteStreet`, `MI_Cement`, `MI_Cubic*`, `MI_Rock01`, `MI_Soil`,
  `MI_Grass_Smol`) drawn in a lookalike colour. Lookalike models per game object come in phase 3.
- `Objects/PlacedObject.cs`: Unreal location (uu), yaw/pitch/roll, size; Unreal's FRotationMatrix for the Godot transform and
  FRotator->FQuat for export. Saved as `objects` in level.json.
- Export: meshes become StaticMeshActors (`Editor_<prefab>_<n>`, scale = size/100, no FluxHide unless "water flows around it" is off).
  A placed player start sets the start and the spawn pad (feet height); a placed truck spawn sets the VehicleLoader (+20 uu, its yaw).
- `EditorScreen.Tools.cs`: Tab menu (search; point + 1-9 assigns the hotbar, saved in settings), hotbar 1-9, ghost at the crosshair
  (snap 0.5 m, sits on ground/dirt/objects), right click selects (Ctrl adds), middle click takes that prefab, toolbelt wheel on Q/G
  (select, move, rotate, scale, dirt, duplicate, delete, snap), wheel turns/scales (X/Y/Z hold = axis), move = hold left and look,
  Ctrl+D / Del, properties panel (position, turn, size, material, water), keymap top right (H), one undo history for dirt and objects.
- Walk mode (`FlyCamera`): double Space; capsule 1.8 m, eye 1.65 m, 4.5 m/s (Ctrl 7.5), jump 5.5 m/s, gravity 20; the default dirt square
  got a collider for it.
- Tests: `--test-tools` (place, select, rotate, scale, duplicate, delete, undo/redo, spawns, export: wall exported with quaternion
  z 0.866 w 0.5 for yaw 120), `--test-walk` (eye lands 1.65 m above the blank world's dirt), plus the earlier ones. Screenshot flags
  `--hold <prefab>`, `--wheel`, `--tab`, `--select <i>`.
- In-game test scene for the product owner: `phase2_build_test` in SaveScenes (blank world, two walls, floor, tilted ramp, pillar,
  ball, dirt area, placed player start and truck spawn).
- Known gaps: box multi-select, the selection outline is a blue glow.
- **Feedback round (2026-12-09):** walking runs with Shift; hotbar slots and menu icons are drawn pictures of each shape;
  the truck spawn has chassis, wheels, cab and its 9 x 9 m keep-free square (editor only); Tab menu = groups left, items right,
  search over all; ramp starts tilted 15°; the wheel has tool symbols, explains each tool, marks the active tool and snap;
  rotate/scale/duplicate/delete act on the selection or else on the object under the crosshair (hover glow + hint under the
  crosshair). In-game check by the product owner: everything placed appeared in the game's editor.
- **Game objects:** `templates/objects.json` (27 entries made by `python/extract_object_templates.py` in the dev folder from the
  prototype scenes: structure only) for stairs, drain grate, grate cover, water source, hydrant, broken pipe, pump (6 attached parts),
  generator (12 outlets), bucket, wrench, rake, utility box, cone, road closed sign, construction light, pallets, concrete/storage/copper
  pipe, street/point/spot light, beech, two firs, bush, fern. Export: template with new ids, location = base point, rotation, scale =
  template scale x size / default size; attached actors keep their offset in the object's frame. Lookalike sizes are estimates until
  phase 3 measures them. Left out on purpose: dig/mud actors (the "floating drains"), the goal area (comes with the water tools).
- **Dirt options:** Dirt area (as before), Dirt sphere (click; wheel = radius, centre 0.4 r below the surface), Dirt column
  (sweep; wheel = height; `Area.Column`, written with `VoxelWriter.SetColumn` after the distance field: plain columns, one dig removes
  a column). Checked in the exported `_voxel.sav`: a linear column with no side gradient.

### Phase 2 feedback round 2 (2026-12-09)
- Product owner: loading the exported scene in the game works; the placed objects appear in the game's editor.
- **Real sizes from the game: not solved yet.** The paks are cooked with unversioned properties (no property names in the
  .uasset name table, e.g. SM_Cube has no "ExtendedBounds" name), so bounds cannot be found by name. A pattern search for the
  FBoxSphereBounds block (`../DrainSimMapEditor-dev/python/mesh_bounds.py`: 7 doubles, max(extent) <= radius <= |extent|, stored
  twice) is right for SM_Cube/SM_Sphere (50/50/50), the generator (about 117 x 55 x 108 cm) and the grate frame, but wrong for
  SM_Cylinder, the cone and the cargo van, so its numbers are not used. Next: read the LOD0 position vertex buffer of each mesh
  (or the render-data Bounds right after the LOD/Nanite data) instead of pattern matching. Then lookalike sizes and pivots come
  from the game, which also fixes the remaining placement offsets of game objects.
- Found on the way: the vehicle loader previews `/Game/Background_Cars/Meshes/SM_Cargo_Van_Car` and draws its floor with
  `/Game/YI_ModularVehicles/Demo/Geometry/Meshes/1M_Cube_Chamfer` (material `M_NavLinkPreview_VehicleFloor`); the floor's scale is in
  the unversioned blueprint data. The editor shows a van (5.3 x 2.3 x 2.4 m, estimate) on a 9 x 9 m square until measured.
- Walk mode uses Unreal's default character (capsule r 0.42 m, 1.92 m, eyes 1.6 m, jump 4.2 m/s, gravity 9.8 = 0.9 m jump) until
  the game's values are known. The test scene has a jump row (0.5 / 0.75 / 1.0 / 1.25 / 1.5 m blocks) for the product owner, and a
  ruler of 1 m segments from the truck spawn along +X and +Y to compare with the game editor's vehicle area.
- Placement: snapping reads the surface height again at the snapped spot (checked on two Level 4 slopes: wall bottom = ground).
  Water sources and lights hang with their centre above the aimed point, with a thin guide line down (editor only).
- Ramp: while placing it, the wheel tilts it in 5° steps (0-45°); Z + wheel turns it.

### Real prefab sizes from the game (solved 2026-12-09)
- `../DrainSimMapEditor-dev/python/mesh_vertices.py` reads each cooked static mesh's position vertex buffer
  (`FPositionVertexBuffer`: int32 stride 12, int32 NumVertices, int32 element size 12, int32 count, count x float3; in .uexp or .ubulk,
  the largest buffer = LOD0) and takes min/max. Checked: SM_Cube/SM_Cylinder/SM_Sphere/1M_Cube_Chamfer are exactly +-50 uu.
- `python/measure_prefabs.py` writes `godot/data/prefab_sizes.json` (numbers only: min/max in uu at the template's scale) for 23 prefabs.
  Examples: cone 20 x 20 x 42.5 (pivot at the bottom), van 230 x 525 x 195 (long along Y), generator 75 x 102 x 66, pump hangs 70 below
  its pivot, stairs start at a corner (0..300 x 0..290 x 0..200), street light 10.8 m, beech 16 m, large fir 36 m.
  Dropped: the wrench (2 cm: a sub-part). Doubtful: the drain grate frame (2.1 x 4.1 m; the blueprint may scale it), to check in game.
  No mesh: water source, lights, broken pipe (estimates stay).
- Editor: `Prefab.Size` and `Prefab.Offset` (box centre relative to the pivot) come from the file; models are drawn inside that box,
  the van turned along its long side; placement lifts the pivot so the box bottom touches the surface (also when turned);
  export scale = template scale x size / measured size.
- The player's capsule/jump and the vehicle area's size are blueprint data (unversioned), still unknown: the jump row and the
  ruler in `phase2_build_test` are for the product owner to measure.

### In-game measurements (product owner, 2026-12-10)
- Jump: the 0.75 m block can be jumped onto, 1.0 m not; 1.0-1.5 m work with the game's climb. Walk mode: jump height 0.85 m
  (measured 0.82 m in `--test-climb`), Space in front of a ledge up to 1.6 m climbs onto it (1.25 m block: eye exactly 1.25 m higher;
  2 m wall: no climb). Jump and climb fire once per key press.
- Vehicle area in the game's editor: about 15 m long (twice the 7 m ruler plus one bar) and 6 m wide, along the van's long side
  (Unreal Y), centred on the spawn point. `SceneExporter.VehicleAreaX/Y` = 600 x 1500 uu: drawn in the editor and kept free of dirt
  when the editor places the truck itself (then with a straight rotation).
- Drain grate size (checked 2026-12-10): in game about 1.2 x 0.65 m next to a 1 m ball, so the grate blueprint shows `sm_grateFrame`
  (2.1 x 4.1 m) at about 0.3x; `prefab_sizes.json` stores the grate and grate cover at 0.3x (estimate from the screenshot).
- Van direction (checked 2026-12-10 with a fence around the area): in game the van and its 15 m area lie along the vehicle loader's
  own X axis (the loader turns the van mesh, which is modelled along Y, by 90 degrees). `prefab_sizes.json` stores the van turned;
  `VehicleAreaX/Y` = 1500 x 600.
- Fine fit (2026-12-10, fence + ruler screenshot, about +-0.3 m): the area is off-centre, X -7.3..+5.8 m (long side = van side),
  Y -2.9..+1.9 m (`VehicleAreaMin/MaxX/Y`); the van runs from about +1 m to -4.25 m along X. Whether the van side is local -X or +X
  comes from the screenshot's camera direction; the product owner checks it with the fence in `build_test`.
- Final (2026-12-10): widened for margin as the product owner asked (length +0.75 m at both ends, +0.25 m each side):
  X -8.05..+6.55 m, Y -3.15..+2.15 m (14.6 x 5.3 m).
- Note: weather must be selectable somewhere (see `docs/ui-spec.md`, Notes for later).
- The product owner's own editor projects (`sda`, `slide_v2`, `waterslide`) were moved to the desktop trash on request and replaced with
  the test levels `build_test` (phase 2 test), `test_run` and `water_slide`.

### Water source settings, spout, material picker (2026-12-10)
- `BP_DS_WaterSource` settings are editable per object (properties panel, "Game settings"): Intensity (below 0 removes water;
  the prototype used -40 / -400 as drains), Velocity x/y (push; the product owner's "spout" = rainbow/waterfall source), Duration (-1 =
  forever), DelayAtStart, Edge, Volume, Mode. Stored as `settings` in level.json, written onto the actor on export.
- New prefabs: Water spout (Velocity x 300, untested value) and Water sink (Intensity -40), both from the water source template.
- Prefab menu: material picker in the top-right corner for new building pieces.
- Vehicle area moved 0.25 m forward: X -7.8..+6.8 m.
- Missing prefabs (from the game's editor folders): dam breach, flood zone, measure volume (goal), water blocker, dirt blocker,
  player blocker, overlap hint, nav link, navmesh blocker, dig/mud, lamp post, street light (DrainSim), town-square street light, the
  multiplayer editor's lights/floor/wall, SM_Cone/SM_Plane and the "cubic" decoration set. Plan: the product owner saves one of each in
  the game's editor; their structure is read from that scene.

### Leak = the game's fountain actor (2026-12-10)
- The "fix a leak" object (seen in the workshop map Summit, 5 of them at pipe ends) is `BP_FluxNiagaraActor_Fountain` with tags
  Interact / brokenPipes / NiceInteractable and no settings: our "Leak (broken pipe)" prefab. Works in play mode (Barns).
- In the editor it is a 40 x 40 cm plate that sticks to any surface (`Prefab.Sticks`): placing and moving put the pivot on the aimed
  point and turn the object's X along the surface normal (`PlacedObject.FaceAlong`); an arrow shows X (assumed spray direction,
  to confirm in game). The guessed "water spout" preset was removed.

### Water and goals, part 1 (2026-12-10)
- `asset_dump` (saved by the product owner in the game's editor) gave the structure of: BP_DamBreachActor (BreachTime),
  BP_DirtBlocker (tag NoPlace), BP_FloodZone, BP_NavLink + attached BP_NavLinkTarget (1 m along Y), WaterBlocker, BP_FluxNiagaraActorDig
  (FluxMultiplier, TraceRadius). All six are prefabs now (Water: flood zone, dam breach, water blocker; Helpers: dirt blocker, hose
  crossing, dig spot), drawn as see-through outlined boxes (invisible in game). Sizes of the volumes are placeholders.
  Not in the dump (not placeable?): player blocker, overlap hint, navmesh blocker, lamps, mud.
- **Standing water** (`WaterLayer.cs`, tool "Standing water" in Tab > Water): sweep a rectangle; its surface = lowest ground in it +
  depth (wheel, 10-500 cm); every column below the surface is wet. Saved as `water` in level.json, part of undo; follows dirt changes.
  Export writes Height = ground + depth + 9 and Velocity.B = depth (checked in `water_test`: 60 cm pool, walls and outside dry).
- **Goal area** (prefab, Water): a box; export as BP_MeasureVolume with AreaSize = half size, MaxHeight = deepest standing water in
  it, TargetHeight from its setting (cm, default 5), Location "Goal N". With at least one goal the hidden never-met pit is dropped.
- Finish level checks: no goal (warning), goal without water (error, the game would hang), goal already met (error).
- Test level `water_test` (product owner's projects folder; also in SaveScenes and the Barns slot): 6 x 6 m pool, 60 cm, dirt walls,
  goal to 5 cm, pump, generator, spawns. Tried in game (2026-12-10): water stands in the pool, the goal works. The product owner
  asked for the goal box a bit higher (a thin film pumps badly; many levels have that problem): goal setting `Raise` (default 30 cm; 10 and 20 cm were still too low: draining from a corner took much longer than from the middle and left an almost invisible film). Open question: the game may ignore the box height (its own example goal is 15 m tall and reaches 2 m below the ground); if 30 cm changes nothing, the lever is `TargetHeight`. In game at 30 cm (2026-12-10): OK, the goal clears just as the pump stalls; the dirt layer may make the last film a bit worse
  lifts the box's bottom above the ground.

### Lookalike details and the showcase map (2026-12-10)
- **Detail models** (`Objects/ObjectLayer.Details.cs`, game objects only): grate (frame, bars, dark hole), grate cover (bars), pump
  (body, motor, handle, outlet), generator (tube frame, control panel, outlets, exhaust), bucket (tapered, rim, handle), wrench (jaw),
  rake (handle, toothed head), light switch box (door seam, lever, warning sign on the front -Y), road closed (striped board on two
  A-frames), pallet stack (decks on runners), hydrant (flange, body, dome, nozzles), construction light (tripod mast, two lamp heads),
  concrete / storage pipe (dark openings). All drawn inside the measured box.
- **Showcase** (`EditorScreen.Showcase.cs`, `--build-showcase` on an open level, e.g. `--create-level "Showcase:0" --build-showcase`):
  one of everything in rows along X, Blank world. Rows (Unreal Y): -4800 spawns + building pieces; -3300 machines, tools, props;
  -1800 lamps, town square lamp on a 7 m pillar, wall with spot light + switch box, ramp with both cones standing on it; -300 nature;
  1300 dirt (area, stacked areas, sphere, column); 3200 water (goal pool 60 cm, sink pool 40 cm, water source for 30 s over two
  grates, leak on a wall); 5600 invisible helpers. Project `showcase` in the product owner's projects folder, exported to SaveScenes
  and the Barns slot. Building-tool tests come next session.
- In-game check of the showcase (product owner): switch box faced the wall -> its front is the mesh's +Y side; `MountAt` now turns
  +Y out of the wall and puts the back face (mesh min Y) on it. Copper pipe showed about 100x too big at scale 1 (the vertex data
  says 24 cm; the mesh must carry a build scale) -> template scale 0.01. Grate cover is the bare `sm_grate` (2 x 4 m) -> template
  scale 0.3 to match the grate (whose blueprint shrinks the same mesh). Both to check again in game.
- **To check in game (product owner): the invisible helpers' effects.** Flood zone, dam breach, water blocker, dirt blocker, hose
  crossing (nav link) and dig spot are placed and exported (row 7 of the showcase), but what each does in play is not verified yet.

### In-game check, switch box, test slot (2026-12-10)
- Checked in game (product owner): weather export works (the player's own game settings can override it); all lamps light up.
- **Light switch box**: the "red box on/off" from workshop maps is `BP_UtilityBox` (blueprint: ToggleAllLights, TurnOnOffLights,
  power switch). The existing `utility_box` prefab moved to Lights as "Light switch box" (red). In `lamps_test` to try.
- Lamp blueprints: `TogglePower`, Sunrise/Sunset events; `BP_StreetLight` has an `Enum_Streetlight` variant (Default, Double,
  TelephonePole), probably the property `Variant`; not exposed until a saved example shows the property names.
- **Test slot** (product owner's choice: option 2, one shared empty workshop map): DrainSim's own level editor spawns no truck, so it
  is no real test. Esc > "Test in game (test slot)" exports into `workshop/content/2963800/<GamePaths.TestSlotItem>` under the scene
  name found in that folder (works like the Barns route; checked against Barns with `--test-slot 3846326208 --export-test-slot`).
  `TestSlotItem` is empty until the product owner publishes the map (page text and steps: `docs/test-slot-workshop.md`); until then
  the button explains this. Settings override: "test_slot" in settings.json. "Quick export" is now "Quick export to the level editor".
  The product owner wants the test slot done last (after the build tools).
- **Spot light** sticks like the leak (`Sticks`): on walls, ceilings, ground; X = beam direction, drawn as a housing with an
  editor-only beam cone. Assumes the game's spot light shines along the actor's X (to check in game).
- **Cones** (traffic cone, basic cone) `StandsOn`: on slopes and ramps up to 60° they stand along the surface normal, keeping their turn
  (`PlacedObject.StandOn`, bottom on the aimed point); steeper surfaces: upright as before.
- In game: the switch box only turned off the spot light (Quiet point/spot lights); the DrainSim lamps follow day and night.
  Point and spot light templates had a purple / blue LightColor from the prototype scene: now warm white (1, 0.9, 0.75).
- **Switch box** `WallMount`: on walls its back (mesh -Y side, pivot plane) goes against the wall, upright, centred on the aimed
  point (`PlacedObject.MountOn`); on the ground it stands as before.
- `lamps_test`: switch box on the wall (earlier: raised onto a 1 m block (the thunderstorm's rain flooded the floor and cut the power), spot light on a wall,
  both cones on a 15° ramp.

### Lamps, basic cone and plane, export tutorial, weather (2026-12-10)
- **Lamps** (Tab > Lights): the game's own editor lamps `DrainSim/LevelEditor/EditorAssets/Lamps/BP_LampPost`, `BP_StreetLight` and
  `BP_StreetLight_Townsquare`; the old "Street light" is now "City street light" (Downtown_West prop). Sizes measured from their meshes
  (SM_LampPost, SM_LampPost01_a, SM_UtilityPole_Lamp; the town square lamp is only an arm 6.5-7.8 m up, no pole). Their templates are
  **guessed**: class only, no component overrides (`"guessed": true` in templates/objects.json); the lamps reference Ultra Dynamic Sky
  and power cords, so they may only light at night or with power. To check in game (`lamps_test`, also in Barns).
  Lamp drawing: pole on the pivot, arm to the far side of the box, light at its end; a hanging lamp gets an editor-only guide line.
- **Basic cone and flat plane** (Building): `QuietRuntimeEditor/UserContent/BasicAssets/SM_Cone` (100 uu, centred) and `SM_Plane`
  (100 x 100, zero thickness, seen from above), material picker like the other basic shapes (`Prefab.MeshOverride` for the plane).
- Note: data/prefab_sizes.json and templates/objects.json have hand edits (truck, grate, lamps); re-running measure_prefabs.py /
  extract_object_templates.py would drop them (the lamp entries are in both scripts now, the truck/grate corrections are not).
- **Export tutorial**: Finish level first asks "Do you want a short export tutorial?" (Yes / No, skip / "Don't ask again" ->
  `show_export_tutorial`); three pages (finish here, export to DrainSim, test and publish there). "How does export work?" in the
  Finish form opens it any time. Test hook `--tutorial-page N`.
- **Weather** (`Weathers.cs`): the game's enum `E_Weather` (read from the asset): 0 ClearSkies, 1 Cloudy, 2 Foggy, 3 Overcast,
  4 PartlyCloudy, 5 Rain, 6 RainLight, 7 Rain_Thunderstorm, 8 SandDustCalm, 9 SandDustStorm, 10 Snow, 11 SnowBlizzard, 12 SnowLight.
  Picked on Create level (cards with a painted sky) and in the Esc menu; saved as `weather` in level.json; the 3D world preview uses it.
  The editor sets sky colours, sun strength, fog and falling rain / snow / dust around the camera (editor-only layer, not in pictures).
  Export writes `WeatherPreset` plus RainParticles / ThunderLightning / WindIntensity: thunderstorm 10/10/10 (seen in a workshop map),
  the others guessed (rain 6/0/2, light rain 3/0/1, blizzard and sand storm wind 8). `lamps_test` uses Thunderstorm to check this.
  Also found: `E_WaterTypes` (water colour: RiverGrey, Blood, Lava, OceanBlue, OceanGreen, RiverBlue, RiverYellow, ShoreBlue,
  ShoreDirt1-3, ShoreGreen) for `WaterTypes` on the proxy; TimeOfDay (820-1910 seen) is not exposed yet.

### Voxel dirt in play mode (solved 2026-12-09)
Symptom: dirt areas exported by the editor never appear when the map is played through the Barns slot: no mesh, no collision
(walking through a 15 m "tower" works). The user reports the columns do show in the game's own map preview / editor.
What was checked (each in game through the bridge, `../DrainSimMapEditor-dev/python/bridge/`):
- The game reads our file: on every load it copies `barns_voxel.sav` byte for byte into `Saved/SaveGames/00_Editor_Temp_Voxel.sav`.
- Our C# writer and the Python prototype writer produce byte-identical files from the same chunks.
- The prototype's `02_construction_site_voxel.sav` (full save, all columns raised to voxel 9.3 and basins carved below) renders in play mode
  with our JSON and EXRs. So JSON, EXRs, player start and slot are fine; the difference is in the voxel content.
- Not the cause: chunk layers above 8, the water pit, explicit vs untouched (-32768) cells, the default-slab pattern, the area order,
  raised vs lowered areas, full (32768 records) vs sparse saves, a one-load lag, save games.
- A uniform plain at voxel 9.3 (written like the construction site's outside chunks) renders; areas above or below it in the same file do not.
  A plain at the default height (0.3) is hidden under the blank level's own floor (about -3140 uu, its tile-patterned "dirt square").
- Game-written workshop saves (structure only): current maps are sparse (only changed chunks get records, Morton-sorted, records with value
  index -1 also occur), store shapes in layers 8..88, and some recent ones carry an extra material block after the values
  (`pre` starts with a count, then int16 data). The exporter now writes sparse saves like these.
**Bisection result (2026-12-09 evening, user-tested in the in-game editor):**
- Full saves (all 32768 records, every column of layers -8/8 written explicitly, prototype value rule) show; a raised block works
  both with its surface at the top of layer 8 and inside it (`21_A`, `23_C`; also in play mode through Barns).
- Sparse saves (records only for changed chunks) show nothing (`22_B`, `24`, `25`).
- The exporter now writes full saves with that rule (`VoxelWriter.AddGround` + `SetColumn` over the whole column).
  `26_D`/`27_E`/`28_F` (full, but wrapper from the game's current `default_voxel.sav`) still showed nothing.
- Second condition: the wrapper. Working files have the older GVAS front (2015 bytes, engine build byte 52 = 87, raw head GUID
  `d533c122...`); the current game's `default_voxel.sav` has a newer one (2071 bytes, build 89, GUID `2f0dbffd...`), which
  presumably announces the newer raw layout with a material block (as in Torrent/Dome). Our data is the old layout.
  Fix: the editor ships `godot/templates/voxel_template.sav` (2174 bytes, empty world in the old format, made from our own prototype save;
  the string `CpITqi` in it is a constant found in every DrainSim save, not user data).
  **User-tested in the in-game editor: `29_G` (3 m block + pit), `30_H` (+ 10 m tower, layers up to 40) and `31_I` (axes + wall) all show their dirt.**
  Rule for the exporter: full save (all 32768 records, layers -8/8 explicit) + old-format wrapper.
  **Play mode confirmed by the bridge (2026-12-09):** blank world: 10 m tower, X/Y axes and 5 m wall stand as dirt at the expected places
  (not mirrored: from the pad at (-9, -9) m facing +X, the tower is ahead right, the X axis runs off to the right, the wall is behind);
  Level 2: the area on the slope shows as dirt following the landscape, with grass growing through.
  Digging works (user, 2026-12-09), but column-built dirt dug oddly (a dig removed a whole column): its values only held the
  vertical distance and jumped from solid to air at the sides. The exporter now writes a real 3D distance field (game scale about
  8191 per voxel, `VoxelWriter.SetDistance`): areas are terrain-following boxes with rounded edges (`DirtAreas.AreaDistance`,
  radius 1 voxel), plus dirt spheres (`--sphere x,y,z,r`, like the game editor's brush), combined with the default ground by min().
  Test map `32_J_sdf_spheres` (also in Barns): tower of 10 stacked spheres, sphere snake, rounded 5 m wall.
  **Dig results (user, 2026-12-09):** spheres on the ground dig exactly like the game's own dirt. Stacks behave like columns
  (`33_K_stack_tests`): touching stacks collapse when the bottom is dug, both inside the lower layer and across layers; spheres stacked
  with gaps stay (the upper ones change only slightly). So the game's dig removes the connected dirt above the dug spot (the water sim
  sees one ground height per position); not a file problem. Editor consequence: build dirt from the ground up; tall connected shapes
  are "fast removable walls"; later, warn about overhangs/stacks in the preview.
  Overhangs from spheres only (`34_L_sphere_overhangs`: arch, ledge, mushroom): user verdict "works close enough, nothing that would
  feel off for a map maker"; bigger spheres probably smooth it further. Dirt export is considered done for now.
  The vehicle loader is now placed next to the player start on free ground (first spot on rings around the
  start where a 9 x 9 m square touches no dirt area), 20 uu above the ground: the template spot could end up inside dirt.
- Open question for later: write the newer layout (with materials) so the current wrapper can be used.
- The floating "drains" were the template's dig/mud actors; they are no longer exported.
- Bridge: input pause switch `~/.cache/drainsim-bridge.pause`, toggled by `bridge/toggle_pause.sh`.
- The player spawns before the voxels are built; a mesh spawn pad (`Editor_SpawnPad`) at the dirt top keeps the player from falling in.
Next step: `SaveScenes/16_editor_dirt_test` (blank world, pad, 15 m tower, 1/2/3 m strips) was exported for the user to open and save
in the in-game editor; the game then writes its own voxel save for the same dirt, which can be compared value by value with ours.
More tests in SaveScenes (2026-12-09 evening):
- `17_axes_wall_test` (blank): X axis 60 m (1 m wide), Y axis 30 m (3 m wide), Z tower 10 m at the origin, 5 m wall at x = -18 m.
  In play mode (Barns) only dark lines show on the blank level's floor; they come from our EXRs. Their positions match the Godot render
  from the same camera (`--cam x,y,z,yaw,pitch`), so the EXRs are not mirrored, and the player starts facing +X.
- `18_level2_dirt_on_terrain` (Level 2): one 36 x 33 m area on a slope at y -69..-36 m, dirt 15 uu above the landscape.
  In play mode it shows as a lighter, sandy patch that follows the slope (the game seems to draw voxels near the landscape with the
  landscape's material). Not yet confirmed by digging.

## Product decisions (user, 2026-12-09)
- **One folder setting:** the user picks their DrainSim install folder; everything else is derived from it, with a manual override only as a fallback.
  - Linux/Proton: the editor folders are in the Proton prefix of the same Steam library:
    `<library>/steamapps/compatdata/2963800/pfx/drive_c/users/steamuser/Documents/DrainSim/SaveScenes` and `.../AppData/Local/DrainSim/Saved`
    (`<library>` = the folder above `steamapps/common/DrainSim`).
  - Windows: `%USERPROFILE%\Documents\DrainSim\SaveScenes` and `%LOCALAPPDATA%\DrainSim\Saved`.
- **Only the game install and the level editor paths, no workshop content.** The editor never reads other players' workshop maps:
  not for the object catalogue, not as templates, not for the voxel chunk order.
- **Output = SaveScenes.** The editor writes the map into the level editor folder. Publishing is done by the user through the game's own
  editor (it has an upload-to-workshop screen, `WBP_UploadToWorkshop`). The editor has no workshop install or upload button.
- **Base-world previews are rendered inside the Godot editor** from terrain rebuilt out of the user's own game files, and shown in the menus.
  The in-game screenshots in `previews/` are only reference material for checking that rendering: never ship or commit them.
- Intent: the editor distributes no game assets and no other players' content.
- **What workshop maps may be used for:** structure only. They show what the format allows: how actors, areas, water sources,
  measuring areas and map settings are written in the JSON, which classes and settings exist, and which values work.
  That knowledge goes into the editor as code and numbers. Their assets, files and content are never copied, shipped or committed.

### What the prototype still takes from the workshop (must be replaced)
| prototype dependency | replacement |
|---|---|
| object templates cloned from workshop JSON (`scene.asset`, `features.py`, `compare_workshop.py`) | catalogue from the game pak index (asset paths and blueprint classes) read with CUE4Parse; default settings from the blueprint's class defaults, else from the user's own editor saves |
| voxel chunk order copied from a workshop save (`Mystery*_voxel.sav`) | generate the order in code (32768 records); derive the rule from the game's own `00_Editor_Temp_Voxel.sav` |
| test slot Barns (workshop item folder) | dev-only test route; the editor itself only writes SaveScenes |
| measured placement heights taken from workshop examples | keep as plain numbers in the editor's catalogue (they are measurements, not content) |

## Suggested stack
**Recommendation: Godot 4 (.NET / C#)**
- **Cross-platform:** one codebase exports to Linux and Windows. Godot is MIT-licensed and needs no engine fees.
- **Built-in 3D:** it has a 3D viewport, transform gizmos and a camera, which is what an editor needs. The terrain can be meshed from the voxel values with marching cubes.
- **Speed:** C# handles the heavy loops (8M voxel values, three 1M-pixel float images) fast enough. GDScript would be too slow for that.
- **Porting:** port `world.py`, `voxel_save.py`, `exr_io.py` and `scene.py` to C#.
  - Use the prototype's output files as golden tests: the port must produce byte-identical files from the same input.
- **Game meshes** (decided 2026-12-09, no contact with the developers):
  1. Start with placeholders: boxes labelled with the asset path. The object catalogue is built from the game's pak index in the user's install (no workshop JSONs, see "Product decisions").
  2. Later, load real meshes and textures at runtime from the user's own DrainSim install with CUE4Parse (C#, Apache-2.0), and cache them locally.
     The editor never ships or uploads game files. A quick check suggests the game paks are not encrypted (unconfirmed).
  3. Custom assets: Unreal 5.6 content packs (`.pak`) like `BucksCastleAssets.pak`, listed in a scene's `MountedPaks`. Unreal is only needed for this, not for the editor.
- **Unreal for the editor itself:** rejected. It can't open the game's cooked assets, it is a 50–100 GB toolchain, and a small tool built with it is large.

Alternatives:
- **Python + PySide6 (+ pyvista/VTK):** keeps the prototype code as it is, so it is fastest to a first version.
  - 3D editing feels weaker.
  - Shipping needs PyInstaller on each OS.
- **Tauri (Rust core) + three.js UI:** small binaries and a strong file-format core in Rust.
  - It means two languages, and 3D editing tools have to be built by hand.

## Next steps
**Current plan: `docs/ui-spec.md`, phases 1-4.** Phase 1 is built (see "Editor UI, phase 1"); next is the product owner's test of it, then
phase 2 (captured-mouse flying, prefab menu, placement, toolbelt wheel, undo, hotbar). The numbered list below is older and partly replaced.

0. **Feature ideas from play tests (user, 2026-12-09):**
   - "Fast removable dirt wall": dirt built from plain columns (heightfield values, no side gradient) comes out in one dig;
     useful as a quick-to-clear barrier. Keep the old column writer as an option for that.
   - Sphere brush in the editor UI (spheres on the ground dig exactly like the game's own dirt).
   - Mark overhangs and stacked dirt in the preview: digging from below removes the connected dirt above (game rule).
1. Stack: Godot 4 .NET (editor in `tools/`). Public repository: https://github.com/Sejiko/DrainSimMapEditor (no game assets, see "Product decisions").
2. Port the format layer and pass golden tests against the Python prototype's output.
3. Build a minimal editor:
   - top-down terrain brush (raise, lower, flatten) writing voxels and the matching `Ground.exr`;
   - water fill tool (pick a region and a level, writing Pools 2 format);
   - object placement from a catalogue built out of the user's game install (see "Feature catalogue" and "Product decisions");
   - map settings panel: weather, time of day, base world, rating.
4. Add an "Export to SaveScenes" button. No workshop install button: the user publishes through the game's editor.
5. **Done 2026-12-09:** base worlds for the dropdown are `Level` 0–7 and `Background` 0–2 (results below and in "Game bridge and base-world previews"); story levels can't be loaded. Next: rebuild the seven landscapes in Godot (height + material from the game files via CUE4Parse; a cheaper first test is reading the scene's `_Ground.exr` after loading a landscape level with all dirt removed) and render the dropdown previews there.
   - The game pak index (`DrainSim/LevelEditor/SubLevels/`) lists `LVL_00_Blank`, `LVL_01_Landscape1` … `LVL_07_Landscape7`,
     `LVL_Background_00` … `_03`, and `StoryLevels/01_HomeStreetEditor` … `11_ConstructionEditor` (no 09). Enums: `E_EditorStreamingLevels`, `E_EditorStreamingBackgrounds`.
   - Workshop maps use only `Level` 0/1 and `Background` 0/1/2. `CustomLevel` takes a bare map name or a package path (North Works: `/MuehlenbachHoseRouting/Maps/...` with `CustomLocation` z -1950).
   - Test route: `python3 python/build_baseworld_test.py <step>` installs `03_feature_test` into Barns with one loader value changed (20 steps: Background 1–3, Level 1–7, story levels via `CustomLevel`). Each step adds a viewing platform (12 m concrete deck with railings) 10 × lamp height (5500 uu) above the ground at the player start, and the player starts on it. Results: `Background` 1 and 2 = distant hills drawn as a flat 2D backdrop; `Background` 3 = empty void (nothing loads). `Level` 1 = flat grass terrain (nice). `Level` 2 = grass hills with real elevation (nice). `Level` 3 = grass hills with trees. `Level` 4 = higher hills, no trees. `Level` 5 = rougher, bumpier hills, a bit lower than 4. `Level` 6 = one big grass basin, like a meteor crater. `Level` 7 = the Level 6 basin with trees. `Background` 1 (in-game preview) = distant mountain ridge around a flat grass plain. Story levels (steps 11–20) written as empty in-game editor scenes `04_bw_01_HomeStreet` … `14_bw_11_Construction` (`--scenes 11`: only the required actors — loader, player start, weather, level controller, vehicle loader, post-process volume — plus the default dirt slab, dry flat water state and the viewing platform); `05_bw_01_HomeStreet_barename` tries the bare map name instead of the package path. Barns still holds step 11. Not checked yet.
   - Find out what `Level` and `Background` (0 to 3) on `BP_EditorStreamLevelLoader` load. Test each value in game.
   - Check whether the `CustomLevel` maps (`Dome`, `Asian_Village_Demo`, `map_village_day`) only work with their workshop `.pak`.
   - If it's feasible, add a base-world dropdown to the map settings panel, with a preview picture per world.

### Casual prefab catalogue, helper signs, blocker and dam breach maps (2026-12-10)
- **Catalogue** (`Objects/Prefabs.cs`): 6 menu groups (Build 6, Dirt 3, Water 8, Gameplay 8, Decoration 13, Helpers 8) instead of 9.
  Prefabs not suited to casual map making are `Legacy` (hidden from the menu, still load and export): pipe section, ball,
  basic cone, flat plane, grate cover, storage/copper pipe, town square lamp, city street light, medium fir, fern, dig spot.
  New: **Flood inflow** (water source in Mode 1 = hold a level, tested), **Dam wall** (wall mesh tagged `BreachActor`),
  **Player blocker**, **Hose blocker** (BP_NavMeshBlocker), **Hint area** (BP_OverlapHint, text under "Hint text" in the
  properties panel, exported as the actor's `Volume`). Templates for the three helpers came from the game's own save.
  Default hotbar: "ball" replaced by "stairs".
- **Helper sizes:** helpers are now centred on the pivot (the game's boxes are; before they sat half underground in game).
  `Prefab.UnitSize` = the game's box at scale 1 (blockers and hint: Unreal's default box, 64 uu; water blocker: 100 uu cube;
  read from the blueprints, which store no BoxExtent). Export scale = size / UnitSize. Helper zones can be resized in the
  properties panel. Longer helper descriptions in the menu cards and the properties panel.
- **Signs** (`Objects/ZoneSymbols.cs`): round signs drawn per pixel: blockers show what they stop crossed out in red (water drop,
  person, dirt pile with shovel, hose); hint "!", flood waves, cracked dam, hose crossing. Billboards on the zone boxes
  (editor only) and on the menu icons. `--tab --tab-group Helpers` opens the menu on a group (for UI shots).
- **Test maps** (`EditorScreen.TestMaps.cs`, `--create-level "Name:0" --build-blocker-test | --build-dam-breach`), in the
  projects folder and exported to SaveScenes (`blocker_test`, `dam_breach`); Barns holds `dam_breach`.
  - `blocker_test`: a wall with six doorways (counted by small cubes 1-6 beside each): 1 none, 2 player blocker, 3 water
    blocker with 80 cm of water in its room, 4 dirt blocker with a dirt pile in front, 5 hose blocker with 50 cm of water in its
    room and a grate outside, 6 hint area. **For the product owner to test in game.**
  - `dam_breach`: reservoir (2 m water) behind 8 dam walls, Dam breach 45 s, walled yard with goal, flood zone, van, hint.
    **Tested in game:** countdown "Time till flood" shown, the dam walls vanish at 0:00, the yard floods. The hint at the player
    start did not show (the player spawns inside it; it probably triggers only on walking in).

### Survey assets imported, Advanced switch (2026-12-10)
- **25 game assets from the survey** (`docs/asset-survey.md`) are prefabs now, with templates taken from the game's own save
  (`zz_assets_*_ingame`, attached outlets included), sizes from the meshes their blueprints use (added by hand to
  `data/prefab_sizes.json`; fridge, radio, safe, water vacuum, box pile are estimates), and low-poly lookalikes
  (`ObjectLayer.Details.cs`).
  - Casual groups: Gameplay + shovel, sandbag, squeegee, water vacuum, inflatable barrier, site light; Decoration + box pile,
    wheelbarrow, police car, car, fountain.
  - **Advanced switch** (bottom left of the Tab menu, saved as `advanced_prefabs` in settings.json) adds five groups:
    More building (pipe section, ball, cone, flat plane), More tools (pump MK2/MK3/MK4, small generator), Vehicles & buildings
    (passenger van, bulldozer, windmill, water tank), More props (fridge, TV, radio, safe, grate cover, storage/copper pipe,
    medium fir, fern), More lights (flood light trailer, hanging lamp, town square lamp, city street light).
    Only the dig spot stays hidden (`Legacy`). Left out: barn and wooden bridge (assembled from many meshes / a spline).
  - Not checked in game yet: whether the placed tools (shovel, squeegee, vacuum, inflatable barrier, sandbag) can be picked up.
- `--build-gallery` (with `--create-level "Prefab gallery:0"`): every menu prefab incl. Advanced in rows, for checking models.
- The product owner is testing `blocker_test` in game (loaded through Barns, 2026-12-10).

### Door map round 2 (2026-12-10, product owner's results)
- Results of round 1: door 2 (player blocker) let the player through; door 3 had no water; door 4 (dirt blocker) did not stop
  dumping dirt; door 5 (hose blocker) works, a bit janky like all hoses; door 6 (hint area) works.
- **Player blocker fix:** our template had the blueprint default (QueryOnly, WorldDynamic), which character movement passes.
  The workshop maps that use it set `CollisionProfileName: "Pawn"` (no CollisionEnabled/ObjectType); the template now does the same.
- **Dirt blocker:** the character blueprint uses `NoPlace` in its placement code (f_PlaceHose, f_PlaceCord, f_PlaceInflateable,
  f_PlacementPosition), not in dumping dirt. Renamed in the menu to **No-placing zone**, sign = crossed-out plug; untested.
- **Water rooms:** the exported water map did hold 80 cm (room 3) and 50 cm (room 5), so the water left in game. Room 5 could
  never hold it (its doorway only had the hose blocker). Now: all walls 60 cm (were 30), the water blocker fills the doorway's
  full 4 m height and is 1 m thick, room 5 has a 40 cm curb and 25 cm of water. The player starts on a 4.5 m tower in front
  of doors 3/4 to look into the rooms. Door 4 has a dirt hump inside the zone (dig test).
- In-game check of round 2 not done: the product owner was using the desktop while the bridge ran (frames show the KDE
  launcher). The map is in Barns and the game is in it.

### Dirt lift and superflat (2026-12-10)
- Round 2 of the door map (product owner): player blocker, water room, curb room all work now. Next topic: the dirt blocker.
- **Dirt lift:** a thin gap showed between walls and the dirt in game. The voxel writer now writes all dirt (default ground,
  areas, spheres, columns) `GameUnits.DirtLift` = 0.5 voxel (15 uu) higher than the surface objects are placed on, so objects
  sink a little into it. The editor's ground heights are unchanged.
- **Superflat** (Create level checkbox, Esc menu checkbox, `--superflat` with `--create-level`; `superflat` in level.json): no
  default dirt layer (layers -8/8 written as explicit air), the game's base floor is the ground; dirt only where areas are
  placed. The editor draws the base floor grey. **Base floor height measured in game: -3200 uu** (`GameUnits.BaseFloorZ`;
  map `floor_probe`: plates at -3200 ... -3120, the -3200 one lay flush, the floor is the orange-sand tiled ground).
  Not yet played: a superflat level with dirt areas and water (the hidden measuring pit sits in the floor there).
- Careful: an editor window left open on a level saves its own copy over the project (it reverted the door map once).

### Drain grate, hose blocker, dirt blocker (2026-12-10, round 3)
- In game (product owner): dirt lift fixed the wall gap; the hose blocker also blocks **power cables** (description updated).
- **Drain grate did nothing:** `BP_Grate` is only the openable grate (sound MS_GrateOpen), not a drain. The prototype's working
  drains were a water source with Intensity -40 (scale 0.6) under a grate. The `grate` template now carries that sink as an
  attached actor (offset +5 uu), so every Drain grate drains. Not yet confirmed in game.
- **Dirt blocker = no-dig zone:** in BP_Character's bytecode the `NoPlace` checks sit next to `DirtlHit`, `BlockingDig`, `DigHeight`,
  `ShovelFail`, `ShovelLocation` and the voxel `RemoveBox`/`RemoveSphere` calls (variables `DigNotBlocking`, `PlaceTarget`): when
  the shovel's dig trace hits an actor tagged NoPlace, the dig fails. Dumping dirt is not affected (tested). Name back to
  "Dirt blocker" with the dirt-and-shovel sign; description says it protects dirt from being dug and must reach above the dirt.
  Door 4 has a 60 cm mound inside the zone (should not be diggable) and the pile in front outside it (diggable). To confirm in game.

### Dig lab (2026-12-10, round 4)
- In game: the Drain grate (grate + attached sink) works. The dirt blocker still did not stop digging the mound at door 4.
- The bytecode only shows that the dig code checks the hit actor of its dig trace (`DirtlHit`) for the tag NoPlace and then sets
  `BlockingDig` / `ShovelFail`; which trace (channel or object types) is not readable. So the door map got a **dig lab**: six
  60 cm mounds at x = -2000 (left of the tower view), counted by white cubes: 1 nothing, 2 dirt blocker as the game makes it,
  3 dirt blocker with collision profile BlockAll (template `dirt_blocker_blockall`), 4 dirt blocker as ECC_WorldStatic
  (`dirt_blocker_static`), 5 a 40 cm dirt blocker slab lying in the mound's surface, 6 a visible metal plate tagged NoPlace
  (`noplace_plate`) on the mound. The three test prefabs are hidden (Legacy). The van moved to x = -3600 (its square was on the lab).

### Dirt blocker: collision profile (2026-12-10, round 5)
- Round 4 results (product owner): only mound 3 (dirt blocker with profile **BlockAll**) stopped digging from the top (the shovel
  plays the stone sound); it could still be dug from the sides, and the player can climb the box. Mound 6 (a metal plate tagged
  NoPlace) also blocks, like any solid object. The game's default dirt blocker, WorldStatic and the thin slab did nothing.
- The game's DefaultEngine.ini (in the pak): custom object channels Tool (GameTraceChannel1), Interactable (2), Vaultable (4);
  trace channels LookAtTrace (3), QuietGizmo (5), SceneThumbnails (6). The default dirt blocker is QueryOnly with object type
  Interactable and ignores the common trace channels, so the shovel's dig trace (a channel trace: object type WorldStatic alone did
  nothing) never hits it.
- New default for the Dirt blocker template: **IgnoreOnlyPawn** (UE profile: QueryOnly, ignores Pawn and Vehicle, blocks all
  other channels), so it should stop the dig trace but let the player through. Description says to make it reach above the dirt
  and past its edges.
- Dig lab round 5 (door map, white cubes): 1 nothing, 2 IgnoreOnlyPawn, 3 UI (blocks only Visibility), 4 BlockAll, 5 IgnoreOnlyPawn
  1 m larger than the mound on all sides, 6 BlockAll without the NoPlace tag. Door 4 uses the new default too.

### Dirt blocker round 6 (2026-12-10)
- Round 5 results: only BlockAll stopped digging (mound 4 with NoPlace: climbable; mound 6 without NoPlace: not climbable, not
  walkable). IgnoreOnlyPawn (blocks every channel except Pawn and Vehicle) and UI failed, so the dig trace runs on **Pawn or
  Vehicle**. The NoPlace tag does not matter for digging (it seems to allow climbing).
- **Dirt blocker default now: BlockAll without NoPlace** (tested: no dig, solid, not climbable). Description: an invisible solid
  box for dirt walls, dams and mounds, not for paths. Door 4 is therefore closed by it.
- Round 6 lab (5 mounds): 1 nothing, 2 Ragdoll (QueryAndPhysics, PhysicsBody, ignores Pawn and Visibility, blocks Vehicle),
  3 Ragdoll 1 m bigger, 4 default, 5 default 1 m bigger. If Ragdoll stops digging and lets the player through, it becomes the
  default; if not, the dig trace is Pawn and a walkable no-dig zone is not possible with the game's profiles.

### No-dig options (2026-12-10, round 7)
- Round 6 results: Ragdoll (ignores Pawn, blocks Vehicle) did not stop digging, so the **dig trace runs on the Pawn channel**: a
  no-dig zone the player can walk through is not possible with the game's profiles. The default BlockAll box mostly blocked but
  some angles got through; the **box 1 m bigger than the mound blocked everything**.
- Product owner's decision: offer both no-dig options.
  - **Dirt blocker** (box zone, BlockAll, no tag): description says make it ~1 m bigger than the dirt on every side, keep it off
    paths (solid, not climbable), resize with the scale tool (X/Y/Z) or the size fields.
  - **No-dig plate** (new, `nodig_plate`, template `dirt_blocker`, `Sticks`): a 30 uu thick invisible plate stuck onto any dirt
    surface, wall or object; it reaches from 5 uu inside the surface to 25 uu out (the game draws the dirt 15 uu higher than the
    editor), so it sits 10 cm above the dirt and can be walked on. Several plates wrap a dirt wall or dam.
  - Zone export: the game's boxes are centred on the actor, so the exporter now places zone actors at the drawn box centre
    (pivot + rotated offset; only the plate has an offset).
- Dig lab round 7: 1 nothing, 2 Dirt blocker 1 m bigger, 3 one plate on top, 4 plates on top and all four sides.

### No-dig plates round 8 (2026-12-10)
- Round 7 results: mounds 1-3 as expected (Dirt blocker box 1 m bigger: no digging; one top plate: top protected). Mound 4
  (plates on top and four sides, 180 wide on a 150 mound) could still be dug diagonally at corners and edges: the plates stand
  out from the dirt, so a diagonal trace passes between two plate ends.
- Mound 4 now: plates 240 wide (45 cm past each dirt edge), side plates 110 high reaching into the top plate. The plate's
  description tells map makers to overlap plates like this, and that the Dirt blocker box is simpler for whole areas.

### No-dig plates round 9 (2026-12-10)
- Round 8: mound 4 (overlapping plates) could still be dug. Product owner: plates should stand further off the surface by
  default, and descriptions should not give units ("bigger than you would expect").
- The No-dig plate now stands 10 uu off the surface (box from 10 to 40 uu out; was from 5 uu inside to 25 uu out). Dirt blocker
  and No-dig plate descriptions say "clearly bigger" / "overlap well" without numbers.
- **Builder bug found in round 9:** `--build-*` on an existing project placed objects on the *old* dirt (the previous build's
  mounds were still loaded), so in round 8 all of mound 4's plates (and the round-8 box) floated one mound height (60 uu) too high:
  round 8's "still diggable" result is not valid. The builders now clear the dirt first; round 9 is exported with correct heights.
- **Round 9 result (product owner): mound 4 "not perfect but good enough".** Final state of the no-dig tools: Dirt blocker box
  (BlockAll, clearly bigger than the dirt) is the reliable option; No-dig plates (off the surface, overlapping) mostly hold but a
  determined player can still find an angle. Door 4 of the door map is closed by a solid dirt blocker (its room is empty).

### Map creation test (2026-12-10)
- The product owner runs a full by-hand editor test: `docs/map-creation-test.md`. It has 13 steps (0 to 12), and each
  explains a tool and its keys before the tool is used. The PO writes their findings into the Notes lines.
- The reference map is "Flooded workshop", project `flooded_workshop_reference`, built by `--build-practice`
  (`EditorScreen.TestMaps.cs`). It has 33 objects, 3 dirt areas, 3 spheres, one water body and Rain. Keep the builder
  and the guide's table in step. Screenshots are in `docs/images/map-test/`.
- Seen while building it (not fixed): the dirt label says "The player starts on the first area." even when a Player
  start is placed.

### Feedback round 1 fixes (2026-12-10)
- The product owner's first map creation test gave 18 findings. `docs/feedback-round-1.md` groups them into six core
  issues, with how other editors solve each and the fix.
- **Readability:**
  - Fonts went up: 18 base, 16 small, 19/27/44 headers. Panels are wider. Interface size now goes to 200%.
  - The Create screen stacks title over description and has **Ground** cards (Dirt ground / Superflat, `GroundSwatch`)
    above Base world.
- **Camera** (`FlyCamera`):
  - Level flying by default; Space/E up, Shift/C down. "Fly where you look" is a setting (`fly_along_view`).
  - F toggles walking. The fly/walk badge (`ModeIcon`) sits in the top panel.
  - On window focus loss the camera stops ("Click to continue editing"), and the first mouse jump after capture is
    skipped. Alt+Tab no longer opens the prefab menu.
- **Menus:**
  - New **Map settings** window (`EditorScreen.MapSettings.cs`: title, description, weather, ground), opened from a
    top-panel button (hold Alt) and the Esc menu.
  - The Esc menu has Finish level and Map settings; weather and superflat moved out of it.
  - The top panel shows a tool icon (`ToolIcon`; the prefab's icon while placing).
- **Prefab menu:** about 86% of the screen, a grid of tiles (columns fit the width) with a detail bar at the bottom.
  Building-piece icons (menu and hotbar) take the chosen material (`PrefabIcon.PlaceMaterial`).
- **Handles** (`EditorScreen.Handles.cs`):
  - Gizmo for Move (world arrows), Rotate (yaw/pitch/roll rings) and Scale (own-axis handles and a centre cube).
    It is drawn with an ImmediateMesh, picked in screen space, and dragged with relative mouse motion while the camera
    is held still.
  - A **Ctrl tap** (`EditorKeys.AxisToggle`) cycles the Scale and Rotate axis; the wheel and the handles use it.
  - **Paint** tool in the toolbelt: the wheel picks, a click paints, a middle click copies. The material list left the
    properties panel.
  - **Edge snapping** of box building pieces: top edge to top edge; the same prefab takes the target's turn.
  - **Zoop:** hold and pull to place up to 20 pieces in a row.
- **Water:**
  - A click fills the enclosed room: a flood fill over voxel columns that stops at Mesh pieces with BlocksWater and at
    water blockers. The rays use `HitFromInside`, since they start inside walls. The fill refuses when the water would
    reach the map edge or 40,000 cells. It is stored as merged rectangles.
  - Right click or Del removes a connected body; middle click takes its depth.
  - Water bodies have sides.
- **Goal:** a Size row (and scale handles), and a **Name** that is exported as the measuring area's `Location`
  (default "Goal N").
- **Self-test:** `--level 0 --test-round1 DIR` runs 15 checks (fill, open-room refusal, removal, gizmo move, rotate and
  scale, axis toggle, paint, ramp snap, zoop, goal panel) and saves screenshots. All pass.
- Already broken before this round (same result at 7dac5a6): `--test-dirt-drag` adds no area, and `--test-tools`
  throws and hangs.
- `docs/map-creation-test.md` is updated for the retest.

### Feedback round 2 fixes (2026-12-10)
- **Delete tool:** the toolbelt's Delete is now a tool (`Tool.Delete`): a left click removes only the aimed object; Del
  still removes the selection. **Esc > Exit without saving** asks first. Level cards have a visible red **Delete**,
  which asks first and moves the level to the trash. **F11** toggles fullscreen anywhere (`fullscreen` setting).
- **Create screen:** two columns (form and ground on the left; worlds and weather on the right). It fits 2294x960 at
  125% without scrolling. "3D view" is a real button; the world notes became tooltips.
- **Camera:** flying down to the ground, or into it, lands and walks (`FlyCamera.LandOnGround`, ground layer 1 only).
  The superflat floor has a 1 m / 5 m grid (shader in `DirtAreas.GridFloor`).
- **Snap and zoop:**
  - An edge snaps only within a quarter of the piece across that edge (80 cm max), so the middle of a top stacks.
  - The snapped edge is drawn yellow.
  - Zoop adds piece i at 0.1 into it, i.e. 60% across the gap; the direction locks after the first copy.
- **Dirt spheres:** hold and sweep lays a line, one ball per 3/4 radius, at the stroke's height (a stroke does not climb
  itself). A stroke is one undo step. Balls mostly inside existing ones are skipped (`DirtAreas.SphereCovered`). The
  exporter now checks only the spheres near each column, so many spheres stay fast.
- **Water:** `ComputeFill` serves both the click and a live preview (1 ray per column, at most 4,000 columns, refreshed
  when the aim moves). The preview is blue; a leak shows a red X. `WaterHowTo` shows a picture card above the hotbar.
- **Required items:** a **Needs** bar (`EditorScreen.Required.cs`) sits right of the top-left panel. Player start, truck
  spawn and goal show orange when missing (a click takes one in hand) and ticked when placed (a click flies there).
  Placed ones get light beams (editor-only layer).
- **Tutorial:** 4 pages. Page 3 is the test slot (with the in-game path to Workshop maps), page 4 gives exact steps in
  DrainSim's editor (launch option, File > Open Scene, Shift+P / Ctrl+P, Upload tab). The done page follows.
- **Photo mode:** releases button focus and captures the mouse at once; its buttons are not focusable.
- **Test slot:** Settings > Test in game takes the Workshop link or id. `docs/test-slot-workshop.md` has the publish
  steps and page text.
- **Self-test:** `--level 0 --test-round2 DIR` runs 18 checks; all pass, and round 1 still passes. A test window's
  centre must be read after it settles; a size that does not fit the screen is resized.
- **Test slot published** (2026-12-10, private for now): Workshop item `3853867804`, scene "DrainSimMapEditor Test Slot" (the
  name has spaces; no `_voxel.sav` or minimap in the item). It is now `GamePaths.TestSlotItem`, so Test in game works with
  no setting. DrainSim's upload screen warns that empty or test submissions may be removed: keep it private until launch,
  then make it a small playable level and set it to public.
- **Barns route removed** (2026-12-10): the Esc button, `ExportBarns`, `--export-barns` and `GamePaths.Barns*` are gone; the
  test slot replaces them. Older notes in this file that mention Barns are history.

### Feedback round 3 fixes (2026-12-10)
- **Hotbar scrolling:** the wheel scrolls the hotbar in tools that don't use it; Ctrl + wheel scrolls it in every tool.
  Fly speed moved to Alt + wheel.
- **Test in game** first shows the steps (`TestInGame`, setting `show_test_tutorial`, "Don't show this again"), then
  exports.
- **Water to the brim:** a column a wall only partly covers was dropped, which left a dry strip of up to 30 cm along
  walls off the grid. Such columns now get water too, but the fill does not spread on from them, so thin walls still
  hold (`WaterBlockedRays`).
- **Needs bar:** it kept its widest size and covered the key list. It now removes its old items at once and shrinks.
- The goal area's Size row, Name field and scale handles were already in round 1.
- Round 2 self-test: 22 checks, all pass; round 1 still passes.
- **Corner snapping** (`SnapToCorner`): a piece held at 90° to the aimed one, aimed within 80 cm (or a quarter of its
  length) of that piece's end, at any height. It butts against the side the crosshair is on: its end touches that side
  face, its outer face is flush with the end face, the bottoms line up. The corner is drawn yellow. It needs a target
  1.5 times longer than it is thick; with Snap off, nothing snaps. Self-test check: "corner snap: flush, no gap".

### Feedback round 4 fixes (2026-12-10)
- The product owner's own level worked in game through the test slot.
- **Hotbar:** only Ctrl + wheel scrolls it now; the plain wheel belongs to the tool, and fly speed is Alt + wheel.
- **Typing:** with a text field focused, no flying or walking, and no Q/G/Tab (C used to sink the camera to the ground).
- **Zoop:** long pieces (walls) and tilted ramps zoop only along their length (pulling forward stacked thin wall
  copies); square pieces go either way.
- **Snapping after a corner:** for upright pieces the distance to an end is measured across the ground, so aiming
  anywhere up a wall's end continues it (before, only the top edge counted: half way up the end was 1.5 m away).
- **Water:**
  - The fill preview reuses its last search while the aim stays inside it at the same ground height. Before, it ran
    again every 150 ms and every second.
  - Export writes no water in columns whose centre is inside a water-blocking piece (`SceneExporter.WaterInsidePiece`),
    against the sloshing at walls in game. Not yet checked in game.
- **Goal:**
  - A selected goal shows a pillar and a yellow plane at TargetHeight; dragging its handle sets it (5 cm steps with
    Snap).
  - A goal placed on dirt sits above the highest dirt under its footprint plus the dirt lift (`LiftGoalOverDirt`).
- **Climb rungs** (Helpers, sticks to walls, `climb_rungs`): exported as invisible BlockAll ledges (the dirt blocker
  template). They are 50 cm deep, 10 cm thick, every 1.2 m, with the last one at the top (`SceneExporter.Rungs`). The
  earlier dirt-blocker boxes could be climbed in game; the ledges themselves are untested in game.
- **Minimap:**
  - Workshop maps ship `<scene>_minimap.jpg` (1024 x 1024). Without one, the game shows an old picture.
  - Measured on the original Barns minimap: pixel = 511.5 - world / 29.297 on both axes (+X left, +Y up, about 300 m
    across), checked with its water blockers, trees and parked cars.
  - The export now renders one (`CaptureMinimap`: orthographic, straight down, its own fog-free environment); the dirt
    square lands on pixels 250..774 like Barns'.
- Self-tests: round 2 has 29 checks, all pass; round 1 passes.

### Feedback round 5 (2026-12-10)
- **Removing dirt and water:** the Delete tool, Del (with nothing selected or aimed) and right click in the dirt tools
  now remove the dirt or water under the crosshair (`AimedTerrain`, `RemoveAimedTerrain`).
  - The order: water in that column, then the dirt ball the ground ray hits (within 1.5 voxels of its surface), then
    the topmost dirt area there.
  - Ctrl+Z brings it back. Before this, only Undo or Clear dirt (everything) removed dirt.
- **Dirt ball strokes are slower:** one ball per 1.2 radii (was 3/4) and at most one per 0.1 s.
- Self-test round 2: 33 checks, all pass.

### Feedback round 6 (2026-12-10)
- **Water sloshing at level start:** the water-sim start images (`_Ground/_Height/_Velocity.exr`) only held the dirt, and
  15 cm too low (the voxels get `DirtLift`). Walls, floors and blocks were missing, so the start state did not match the
  world.
  - `WriteImages` now lifts dirt pixels by DirtLift and raises the ground to the top face of every water-blocking
    building piece that stands on the ground (`RasterTop`; hanging pieces such as lintels are skipped, so doorways stay
    open).
  - Water depth = body level (`WaterLayer.LevelAt`) minus that ground, so the surface matches the editor. On dirt the
    water is 15 cm shallower than the editor's depth number.
  - Goal MaxHeight uses the same ground.
  - Checked in the exported images of the reference map: walls at their top, doorway open, flat surface. Not yet
    played in game.
  - Also fixed: round 4's WaterInsidePiece got the level in capture units (+1741).
- **Water tool marker:** a ring on the aimed column and a stick up to the water level (red where a click would run
  out); while sweeping, the start corner in yellow.
- **Selection:** Ctrl+click selects every object of the same prefab, size and material; Shift+click adds one.
- **Goal (findings, not changed yet):** `BP_MeasureVolume` spawns measure points over its footprint (`MeasurePoints`,
  `ScanSize`) and reads the water sim's height there (`Get Readback Indexed Position Height`). It has `Money`,
  `MeasureReduction` and `Drained`.
  - Workshop goals are tall boxes (AreaSize z about 970 to 1040, about 20 m), with TargetHeight 13 to 25. Their
    MaxHeight values look like absolute readings, not depths.
  - So the box height probably does not matter: our 30 cm Raise and the dirt lift only move the drawn box.
  - The upload screen says "Reward is amount of measure zones multiplied by 50". No workshop map sets `Money`.
- **Goal target plane** (round 7, the product owner's choice): drawn inside the goal box, measured from the box's bottom
  (`BoxBottom` = pivot + Raise). Dragging stays between the box's bottom and top. Only the drawing changed; the exported
  TargetHeight number is the same.

### Feedback round 8 (2026-12-10)
- **Water tool X:**
  - The fill preview tested only each column's centre. A 30 cm wall exactly on the 30 cm grid (every 1.5 m with Snap's
    0.5 m grid) covers no centre, so the preview leaked and showed the red X in real rooms. It now uses the same five
    rays as the fill.
  - The water tool no longer shows the red X crosshair at all; the ring marker and the hint say it.
  - Self-test checks 30 cm walls at six offsets.
- **Prefab menu stuck:**
  - Its search box holds the keyboard, and round 4's "no tool keys while typing" swallowed Tab and Esc too. With the
    menu open, they work again.
  - A click outside the panel also closes it (`PrefabMenu.CloseRequested`).

### Feedback round 9: played the product owner's FloodedHouse (2026-12-10)
- Played through the editor bridge, on a copy with a 5 m viewing tower and the start on it (`scratchpad/fh/floodedhouse_view`,
  exported to the test slot; the product owner's project is untouched). The house holds 2.5 m of water.
- As built (30 cm walls, a 60 cm water blocker in the doorway): water bursts out at the doorway at once, the level sinks
  until the house is empty (about 30 s), and the goal counts as won (5 stars, reward $50).
- With 60 cm walls and a 1 m thick, 4 m high water blocker: waves inside for the first seconds, foam at the wall bases,
  then calm; the water stays for the whole 108 s.
- So the game's water grid (about 15 cm per pixel) lets deep water through 30 cm walls and thin blockers.
  - The defaults are now: Wall 60 cm thick, Water blocker 1 m x 4 m.
  - Finish level warns about walls thinner than 60 cm next to standing water, and water blockers thinner than 1 m.
- The waves at the start are smaller but not gone. Next to look at: whether the game takes our start Height or rebuilds
  the water from depth over its own ground.
- **Reward:** one goal paid $50 (the upload screen's "measure zones x 50").
- **Spawn pad:** 5 cm over the game's dirt (it z-fought: it was 10 cm under it).
- **Goal on dirt:** 5 cm over the game's dirt.
- Retry on the result card reloads the scene files, so a re-export plus Retry tests a change without going back to the
  garage. Retry needed a second click: the first one only woke the cursor.

### Feedback round 10: water in game, floors, rungs (2026-12-10)
- **Water outside the walls at the start** (product owner: "corners leak"): our start Height gave every pixel under a
  wall the wall top. Where the game rasterizes the wall a pixel narrower, that became a wall-high column of water: spill
  outside, splashes inside. `WriteImages` now gives pixels under a piece the surface of the water next to them (inner
  side, 2 px reach) or the bare ground (outer side). In game the spill along the walls is gone.
- **Floor pieces hold water** (round 10 bug): `WaterBlockedRays` counted any piece below the surface, so a floor under
  water counted as a wall and the export wrote depth 0 (the game then started no water; a goal over it hung "Loading
  Meshes"). Now only a piece whose top reaches the surface blocks (the ray hit is at its start). The fill measures its
  depth from the aimed surface (`WaterStartGround`), and `RasterTop` runs bottom-up so walls on floors count.
- **Superflat tests** (scratchpad `wt/`): A = 60 cm walls on the base floor, 2 m water; B = walls on a 1 m raised floor
  of floor pieces, 2 m water. Both hold in game; B starts with small ripples for a few seconds, then calm.
- **Still open: blocky start on dirt maps.** On the product owner's FloodedHouse (dirt ground), the water starts as
  blocks about 4-5 m wide at different heights that slosh for ~10 s (sometimes over the far corner). It stays the same
  with a floor under the water and with the water blocker replaced by a wall; it does not happen on superflat. The game
  ignores our `_Ground.exr` as start ground (+1 m there changed nothing). Guess: the sim starts tile by tile while the
  voxel chunks mesh. Next: the same house on superflat with dirt only where placed.
- **Water blocker size is right:** it is `/Engine/BasicShapes/Cube` (100 uu, centred pivot), as we export it.
- **Climb rungs:** the dirt-blocker ledges are not climbable in game (round 6 lab), and stacked 1.2 m apart the next ledge
  is at head height (player 1.8 m, climbs 1.6 m). Now hidden BlockAll cubes (`HiddenInGame`), alternating left/right
  (`ObjectLayer.RungLayout`: 70 cm wide, 20 cm gap), default width 1.6 m. Not yet climbed in game.

### Measurements: editor vs game (2026-12-10, round 10)
- **Rounding:** `measure_map` (every build block, helper and gameplay piece at odd positions, sizes and angles: 0.37 uu,
  12.345°, +0.25 uu sizes) exported, opened in DrainSim's level editor and saved there. All 93 actors came back with the
  same translation, scale and rotation (worst 0.000002°). The game does not round anything.
- **Build block meshes** (vertices read from the paks): SM_Cube, SM_Cylinder, SM_Sphere, SM_Cone are 100 uu, centred;
  SM_Plane is 100 x 100 x 0, centred. The water blocker is `/Engine/BasicShapes/Cube` (100 uu, centred). All as the
  editor assumes.
- **Helpers** (`helper_measure`: each at default size, 2 m up, with 4 cm posts at the corners the editor computes):
  - Wireframes in the game editor match the posts for: player blocker, dirt blocker, hose blocker, no-dig plate (Box
    components with the engine default 64 uu), water blocker (grid cube). Goal: the game shows Area Size = half our size.
  - No border in the game editor: hint area (Box 64 uu, default extent), flood zone (no volume at all: Arrow + Scene
    only), dam breach (no volume: uses the bounds of BreachActor walls and a Radius), dig spot (Box + Capsule, extent not
    set in the blueprint; our 320 uu unit is unconfirmed), climb rungs (our hidden cubes).
- **Round-trip differences** (game-saved vs ours): water and hose blocker CollisionEnabled becomes NoCollision; the
  hint text (`Volume`) is empty in the editor's save (the product owner saw the text in game before, so play is fine).
- **Export fixes this round:** water over floor pieces; wall pixels on the water side start at the water surface (also
  for walls on floors); wet/dry is decided per image pixel (the per-voxel check left a dry 15 cm strip in front of walls
  whose face cut a voxel); water blockers rasterized per pixel; pieces rasterized bottom-up.
- **Grid basins** (`grid_basins`: walls on vs half a pixel off the 15.36 cm water grid): both hold; the product owner
  found the right one calmer. Which basin that is still needs the material swap (off-grid = concrete) to tell.
- **Basin comparison in game** (scratchpad `wt/basins_flat`, `wt/basins_dirt`; 2 m water each):
  - Superflat, on the 15.36 cm water grid (metal): no spill, small waves inside.
  - Superflat, half a pixel off the grid (concrete): water runs down its outer face and pools at a corner at the start.
  - Superflat, turned 45° (white): the worst, a puddle all around it.
  - Raised-dirt ring on superflat: spills over one side at the start.
  - Raised-dirt ring on dirt ground: calm, no spill.
  - The construction site (`02_construction_site`, mostly 60 cm deep) starts with a thin sheet of water over all the
    ground that drains within ~20 s.
  - So the start spill comes from wall faces that do not lie on the water grid (off-grid, turned), not from dirt.
- **Player start facing:** now exported (it never was), but the game ignores the PlayerStart rotation: the player always
  spawns looking along +X.
- **Climb rungs as dirt balls (round 10, final, climbed by the product owner):** hidden cubes (any depth), solid rock balls
  (45 cm out, 60 and 75 cm out) did not climb well; only dirt worked. Tested walls (scratchpad `wt/dirt_*`):
  - 30 cm dirt balls against the wall: no; 45 cm: yes, but at 90-180 cm spacing the next ball sat over the head.
  - 30 cm balls with the centre 30 cm in front of the wall (sticking out 60 cm): best. 120 cm left/right spacing with 1.4 m
    steps climbed to the top; 1.5-1.8 m steps only with jump and timing; spacing 100 cm works by walking into the next
    ball and pressing Space; 90 cm and less: the next ball blocks the head.
  - Export now (`SceneExporter.RungSpheres`, `AllSpheres`): each climb_rungs helper adds dirt balls to the voxel world (and
    the water images); no actors. r = 30 cm, outer side at the helper's front (default depth 60), centres at the left/right
    edge (`RungWidth` 60 = ball diameter; default width 160 -> 1 m apart), tops at 1.3 m, then every 1.4 m, last one at the
    helper's top (`RungFirst` 130, `RungStep` 140). Default helper 60 x 160 x 400. The editor draws the balls.
  - Checked: the helper's voxel file is byte-identical to the hand-placed balls of the climbed wall. Balls can be dug.
  - Clean-up (end of round 10): the Climb rungs helper now uses the Ladder's values (r 30, 65 cm out, 1.1 m apart, first
    1.3 m, every 1.8 m; default 65 x 170 x 490) and the same blocker cores (`SceneExporter.BallCores`).
- **Climb rungs, cube attempt (product owner, by hand):** 10 cm thick, 40 cm wide, 1.2 m apart, alternating left/right with
  a 50 cm gap (helper default 40 x 130 x 360). 30 cm deep was "barely" climbable; now 40 cm deep (to confirm).
- **Climb rungs (round 10, earlier attempts):** the game climbs with ALS v4 mantling (`advancedlocomotionv4`, mantle_1m/2m).
  Rungs are now 80 x 80 cm hidden cubes, 10 cm thick, 1.2 m apart, alternating at the left and right edge (`RungLayout`,
  `RungWidth` 80; a helper wider than 160 leaves the middle open); you climb sideways from one rung onto the next.
  The bridge cannot test climbing: Space from the virtual input did not climb even a plain 1.2 m block (control), so all
  automated climb runs are inconclusive. The test slot holds `climb_a` (rungs made visible) for a manual test.
- **Water grid snap (round 10):** with Snap on, water-blocking building pieces turned in 90° steps put their edges on the
  15.36 uu water grid; placing and scaling also round width and length to whole grid steps (`EditorScreen.WaterGrid.cs`).
  Defaults: wall 399.36 x 61.44 x 300, floor 399.36 x 399.36 x 20, dam wall like the wall. Finish level warns about
  off-grid or turned walls and floors at standing water. No dry rim in the export (the map maker fixes the walls).
- **Ladder prefab** (`ladder`, Build menu, round 10, from the product owner's best test wall): a rock-coloured wall
  184.32 x 61.44 x 850 (on the water grid) with dirt balls on its +Y face: r 30 cm, 65 cm out, 110 cm apart left/right,
  tops at 1.3 m then every 1.8 m (`Prefabs.Climb*`, `ObjectLayer.LadderBalls`, `SceneExporter.LadderSpheres`). Export also
  puts a 70 cm dirt blocker cube (BlockAll) in the core of every ball (45 and 60 cm still climbed but left too much dirt to dig; at 70 the faces are 10 cm under the ball surface as the game builds it, r 30 + 15 dirt lift, the corners poke out); the bottom ball (reachable from the ground, its side was still diggable) gets a second core turned 45° (`SceneExporter.LadderCores`, `Prefabs.ClimbCore`):
  inside the dirt, so the surface stays climbable; a dug ball keeps its core as a foothold. (A box around all balls was
  the first idea; dropped because the round-6 blocker box was "solid, not climbable".) Not yet tested in game. Test slot: `wt/ladder`.

### Build area legend and red border (2026-12-10)
- A base world's landscape spans about 504 x 504 m (+-25200 uu), but dirt, digging and standing water only work in the
  153.6 m square in the middle (voxel world 512 x 30 uu; water images 1024 x 15.36 uu). Same for every workshop map.
- Create screen: a legend under "Base world" (red swatch + text). The base worlds' relief maps mark that square in red
  (regenerated with `../DrainSimMapEditor-dev/python/make_preview_cards.py`, outline now red).
- Editor: the map border (`DirtAreas.BoundsFrame`) is red (`UiTheme.Error`); the dirt/water messages say "red border".
- Not fixed: at 1920 x 1080 with 125 % UI scale the Create screen's right column is wider than the window (cards and
  weather row cut off on the right; also before this change).

### Stacking, zoop, rotation steps (2026-12-11)
- **Walls stack:** aimed at the top of an upright building piece, the held piece stands on it (`StackOnPiece`); same
  footprint (also turned 90°): exactly on top with the same turn. Before, the 0.5 m grid snap read the height off the thin
  top and the wall landed on the ground. Edge snapping still wins near the edges. `UpdateGhost` now aims with `AimPoint()`.
- **Zoop:** ends as soon as the left button is up (`UpdateGhost`), not only on the release event: a release over a panel
  left the editor in zoop mode, so nothing snapped. Not confirmed that this was the product owner's case; the self-test
  "zoop then snap" passes (tests hold the button through `_testLeftHeld`).
- **Rotation steps:** 5° with Snap (was 15°), 1° without (`AngleStep`), for the wheel and the rotate gizmo.

### Drains high on a wall (2026-12-11, unfinished; product owner fixes the water himself)
- Report: drains (`water_sink`) placed high on the bigDam wall empty the reservoir to the bottom. Cause: the game's water is a
  height field; a source in Mode 0 (Add) with negative intensity removes the whole water column at its spot, whatever its Z.
- Game tests (superflat, metal basins): Mode 1 (Set) Intensity 150 flooded the map to ~15 m over a floor at z -3100, so Set's
  level is an **absolute capture height** (world z + 1741), not a depth. Set / Adjust with a negative level (drain height on that
  low floor) emptied their basins, also half-full ones. Untested: Set/Adjust with a positive level at drain height (basins
  lifted 18 m; test map generator `drain_map.py` in that session's scratchpad). Possible fix: export a drain as Mode 1 with
  Intensity = Capture(drain z); risk: it may add water when the lake is lower than the drain.
- Flood inflow's "Level" is therefore also an absolute height, not cm of depth (hint text is wrong).

### Standing water on hills: box sweep (2026-12-11)
- Report: a swept water rectangle did not work on hill terrain (base world 4): the water level was the lowest ground in the
  rectangle + depth, so on a slope only the low corner got water.
- Now (`EditorScreen.Tools.cs` `WaterReach` / `SweptWater`, `WaterLayer.MakeBody(.., top)` / `LowestGround`): while holding
  left, the box's far corner follows the cursor at most **5 m in front of the camera** (the aimed surface when it is closer,
  else the point in the air). The water rises to the box's higher corner (start point or cursor point), at least the wheel
  depth over the lowest ground. A click (aimed column unchanged) still fills a room. The marker shows a cube at the corner.
- Self-test round 2 "water sweep: corner 5 m ahead in the air, water up to it" passes; round 1 passes. Not tried by the
  product owner on the hill map yet.
- Follow-up (same day, screenshot: a swept box over the bigDam valley filled both sides of the dam and could not be fitted to
  the dam at an angle): the box is now a **fill clipped to the box**. On release, `ComputeFill(start, .., clip: box)` spreads
  from the pressed column at the box's level, stays inside the box (its edge limits, it is no leak) and stops at walls and
  higher ground. A 60 x 60 m box took 2.6 s (5 rays per column); `BlockerTiles()` (4 m tiles near water-blocking pieces)
  skips the rays elsewhere: 58 ms. Self-tests: wall across the box stops the water; 60 m box under 2 s. Placed water still
  cannot be resized afterwards (right click removes it, then sweep again).

### Standing water limit (2026-12-11, played by the product owner)
- Test maps (superflat, metal basins with 0.61 m walls, wall top 1 m over the water; generators `both_map*.py`,
  `one_map_wider.py` in that session's scratchpad): single walled basins of 4 to 100 m depth mostly started calm, but
  spikes moved between basins from load to load (once the 48 m one, later the 16 / 32 m ones) and the basins lost water fast
  (thin walls for that depth, likely). Then one basin: 200 m deep at 6.1 / 30.7 / 61.4 m width, lowered step by step.
- **Limit found:** one basin 52.2 x 52.2 m (340 water-grid steps), 50 m deep = about **136,000 m³** started without spikes.
- Editor: `WaterLayer.VolumeLimitM3` (136,000) and `VolumeM3()` (each 30 cm column once, highest body over its ground);
  `WaterVolumeWarning()` is added to the status after a fill / box fill and to Finish level as a Warning. Self-test round 2
  "water volume" passes.
- Not tested: whether the limit is per connected water body or for the whole level (the warning counts the whole level),
  the columns test (many touching bodies), and the split (cross-walled) basins (looked dry in the coarse run).

### bigDam map check (2026-12-11)
- The product owner's lake behind the dam was made with the box sweep: two sides were straight cut edges standing in open
  terrain (nothing held them), so that water fell out at the start. Fixed on a copy, project `bigdam_breach_fixed`
  ("(water refilled)"): one fill from inside the lake at the same level (-1372 uu), held by the hills and the dam only.
  Export: 1903 m², 18.3 m deep, ~34,800 m³ (under the 136,000 m³ limit); in the test slot. Not played yet.
- New dev flag `--refill-water "X,Y[,LEVEL]"` (`EditorScreen.DevWater.cs`): replaces the standing water with that fill,
  prints cells / volume / cells at the build-area edge, saves, quits.
- Left as is (design): the dam and 3 walls are turned (-25° / 65°), off the water grid, so some splash at the dam at the start
  stays possible; 6 water drains stand outside the build area (x about -8800) where no water can reach; 54 water columns of
  the fill touch the build-area edge at the west end of the wall.
- Played the refill: huge water spikes. The fill reached the build-area edge at x -7600, y -990..630 (a saddle west of the
  wall end). `bigdam_breach_fixed` now has a closing wall there (concrete, x -7557..-7496, y -1306..937, z -2600..-1200,
  on the water grid) and the refill at -1372 has 0 cells at the edge (1883 m², ~34,400 m³ exported). Without the wall,
  -1500 is the highest level that stays off the edge (900 m²). Suspected, not confirmed: water at the build-area / water-sim
  edge makes the spikes.
- **Exporter bug found (slopes):** `SceneExporter.WriteImages` started every pixel's ground at the flat base floor and only
  raised dirt areas, so the base world's landscape (hills) was missing from the start images. On hills Velocity.B (water
  depth) was measured from the flat floor (bigDam: 18.3 m max, ~34,400 m³ instead of 11.5 m, ~6,300 m³); the game builds the
  start water from its own ground + B, which threw the huge spikes. Fixed: ground per pixel = landscape height
  (`Dirt.Landscape.HeightAtUnreal`, superflat: the landscape itself, else max(landscape, default dirt)); landscape pixels get no
  dirt lift. Superflat basin unchanged (50.0 m, 136,367 m³); rounds 1 and 2 pass. bigDam re-exported, not played yet.
- Hard-walled variant (on request, not yet in a project): dev flag `--wall-water "MINDEPTH_CM"` keeps the standing water at
  least that deep on a 61.44 uu grid and rings it with concrete wall columns (none where a piece already holds the water, so
  the dam breach still works). bigDam at 2 m: 692 m², 106 wall pieces (scratchpad copy `dam3`).
- Played with the slope fix: lake much calmer, but curtains of water fell from the top of the long -30° wall and spikes rose
  at its west end. Cause (as round 10): the game draws turned walls on its own pixels, so water next to one partly lands on
  its top. Export now leaves a **2-pixel (30 cm) dry strip along water-holding pieces that are not turned in 90° steps**
  (`turned` mask from `RasterTop(.., mark)`, also where the piece hangs over lower ground); grid pieces keep no strip.
  bigDam re-exported: 1799 m², 11.4 m, ~5,960 m³. Not played yet.
- Played with the strip: spikes still rose along the turned wall face. On request the turned wall line was rebuilt straight:
  project `bigdam_breach_straight` ("(straight walls)"), the 6 turned pieces (2 blocks -30°, dam -25°, 3 walls 65°) replaced
  by 52 axis-aligned steps on the water grid, ~4 m each, overlapping (scratchpad `stairs.py`); the dam became 9 dam_wall steps
  (all tagged BreachActor). Lake refilled at -1372: 1720 m², 11.5 m, ~5,620 m³; no piece turned off 90° steps. Not played yet.
- Played straight walls: still water on top of the wall steps, pouring down and stirring up the lake. Cause: `RasterTop`
  skips a piece where its bottom hangs >30 cm over the ground (water may pass below), and the bodies' 30 cm columns put water
  in those pixels; the game has one water height per pixel and sees the piece's top there. Fix: `pieceTop` (highest piece
  top per pixel, also where it hangs); no start water where a piece reaches over the surface. bigDam straight: 360 pixels
  (8.5 m², ~65 m³) removed; 1712 m², ~5,560 m³. Grid/scaling ruled out (positions round-trip exactly, steps on the grid).
- Played again: still water on the wall tops, the stir started on one side. On request: **dry margin of 3 pixels (46 cm)
  next to every piece that reaches over the water surface** (`WallMargin`, `NearPiece` in `SceneExporter`), for all maps and
  all pieces, grid-aligned too (this replaces the round 10 "no dry rim for grid pieces" choice). bigDam straight: 1615 m²,
  ~5,140 m³, 11.2 m. Rounds 1 and 2 pass. Not played yet.
- Recorded in game (straight walls, margin): spikes all over the map within the first second, not only at the lake. Cause:
  since the landscape fix, dry pixels wrote our hill height as the start Height; where our hills are a little above the game's
  terrain the game made a film of water on every slope. Fix: dry landscape pixels (and the dry side of the wall rule) start
  `LandDrop` = 100 uu below our ground; dirt and flat ground unchanged. Re-exported bigDam straight; rounds 1 and 2 pass.
  Not played yet.
- Played (new export): same pattern every time: after load water lies on top of the dam wall, pours down, stirs the lake,
  then spikes. Our start images put no water within 3 pixels of any wall (checked pixel by pixel), wall edges sit on pixel
  borders and every size is whole pixels, so neither our images nor the user's scaling put it there; source still unknown.
  On request: project `bigdam_breach_long` (dam line as 22 straight walls of ~12 m, `stairs2.py ... 1200`; lake 1392 m²,
  10 m, ~4,270 m³) is in the test slot; fallback project `bigdam_breach_pool` (`--wall-water "200,300"`: flat concrete floor
  3 m under the surface, ring walls; 366 m²) not exported yet. Neither played.
- Isolation tests on flat ground (`tall_map.py`, `deep_map.py`): 3 m water by 20 m walls: tall walls stay dry on top, only
  walls 50 cm over the water spill. 10 m water: 1 m freeboard spills (outside wet), a 4 m thick far wall sloshes more than a
  thin one (no overspill), thin 20 m wall calm. So wall height / depth do not put water on wall tops.
- Pool without the water source: no explosion (the source's flow down the hill pushed it over); still water running down the
  dam face from its top. The dam and long walls float over the valley on 2179 m² (bottom above the landscape): the export
  wrote them as "hanging" (lintel rule: landscape ground, water may pass below) while the game sees solid wall. Fix: a piece
  only hangs when its bottom is above the highest standing water (`solidBelow` in `RasterTop`); the export prints the
  hanging-pixel count. Pool (no source) exported with it; rounds 1 and 2 pass. Not played yet.
- Stray: a diagnostic `--export-scene hangcheck` wrote 7 `hangcheck*` files into the game's SaveScenes (to remove on OK).
- **Wall gap bisected (played, long-wall lake ~10 m deep, no water source):** 5 m and 2 m gaps calm, pillars dry; 1 m
  exploded after a while, also with the pillars sunk into the ground (hanging was not the trigger). The export's dry margin
  is now **a fifth of the deepest water of that surface level** (`MarginFor`, `deepest` per level), min 3 px (46 cm), max
  3 m; env `DSME_WALL_MARGIN_M` sets a fixed gap for tests. bigDam long walls -> 2 m gap (1110 m², ~3,080 m³, same as the
  played 2 m test). Rounds 1 and 2 pass.
- Still open on bigDam: the water source on the hill makes thin flows down the slopes (spikes); the solid-hanging and
  wall-gap fixes are in the exporter for all maps.
- Gap rule changed on request (one number per lake would give a shallow pool corner of a big lake the deep lake's gap):
  the gap is a fifth of the **deepest water within ~3 m** (`NearDeepPx` = 20 px, `MaxFilter`), min 46 cm, max 5 m (the
  widest gap played). Long-wall lake: 1265 m² (between the played 2 m = 1110 and 1 m = 1286 m²): the shallower wall
  stretches now get smaller gaps; not played yet.
- 2x water on request: project `bigdam_breach_2x` (long walls, no water source, level -372 = twice the depth, closing wall
  raised to -272 and lengthened to y -3702..906). Export: 3883 m², 18.6 m, ~26,400 m³; in the test slot. Not played yet.
- bigDam 2x follow-ups (all played by the product owner unless noted): 5 m gap at 2x water still splashed into a starting
  spike; pillars raised by 1/3 and then to 2x their height (tops +2228..+2367, spawn on top): no help; 45° water-blocker splash
  guards on the pillar tops: helped slightly; pillars rebuilt as thin 61 cm walls: (result not reported). Last test (not played
  yet): massive pillars back, plus a broken line of water blockers 2.5 m in front of the lake-side faces (3 m segments,
  1 m gaps, from 6 m under to 2 m over the surface: gaps between and below) to break the first surge. Backups of the guard
  and thin-wall versions in the session scratchpad.
  Then on request: three such rows 1.5 / 3 / 4.5 m out, every other row shifted half a period (checkerboard), 223 segments;
  in the test slot, not played yet.
  Moved out to 6 / 8 / 10 m (in the water, past the 5 m gap); in the test slot, not played yet.
- bigDam work stopped here (product owner: out of ideas). The dev flags `--refill-water` / `--wall-water`, the
  `DSME_WALL_MARGIN_M` knob and the hanging-pixel print are removed from the code; copies of `EditorScreen.DevWater.cs`,
  the map generators, the gd helper scripts and the backups are in `~/Documents/DrainSimMapEditor/water-tests/`.

### Cleanup, review, building tools, prefabs (2026-12-11)
- **Cleanup** (commit fbe07a8): history notes (rounds, dates, "product owner") dropped from comments, keeping the reasons;
  analyzer warnings fixed (unused usings and assignments, `PrefabIcon.Draw` -> `DrawPrefab`, bad XML); hidden dirt blocker
  test variants and their templates removed (levels that still have them get a Finish warning: not exported).
- **Senior C# review** (subagent) of that commit, fixed:
  - a water sweep released while aiming at the sky was taken for a click (room fill); click vs sweep now uses the same
    corner as the preview;
  - doc comments sitting on the wrong members;
  - export speed: one per-pixel water level array (`WaterLayer.LevelGrid`), Chebyshev distance maps instead of square scans
    for the wall margin and the turned-wall strip (bigDam export 18 s -> 14 s, Height and Velocity byte-identical);
  - a piece "hangs" unless standing water within ~3 m reaches its bottom (was: the highest water anywhere on the map);
  - small ones: the swept box computed once per frame, no array per BFS cell, `LowestGround` samples the last row/column.
- **Building tools** (all checked by the new `--test-build DIR`; rounds 1 and 2 still pass):
  - Toolbelt: Q opens it, a **click** picks; letting go of Q, right click or Esc pick nothing; a quick tap keeps it open.
    G is no longer a toolbelt key.
  - Move by grab point: the point you grabbed follows the aimed surface (no jump to the centre; grabbed high up, the object
    sinks into the ground). The wheel still raises / lowers while dragging.
  - Move arrows follow the object's own axes (a turned wall moves along its length); tap Ctrl for world axes.
  - Zoop on any axis (length, width, up); the axis follows the cursor (nearest axis line on screen, 16 px hysteresis), no
    lock-in. Lying axes use where the cursor meets the ground plane, the upright one the closest point on its line.
  - Face snapping: a piece of another size aimed at a side or the bottom of an upright box piece sits flush at the aimed
    spot (0.5 m steps from the target's edge, whole pieces for equal sizes), turned like the target in 90° steps of its own
    turn. Same pieces still snap edge to edge (rows) and corners as before.
  - Key list: the tool's keys first, then four lines; the earlier "Ctrl / Alt + wheel", "Alt", "Esc" rows merged.
- **Prefabs:** "Clogged drain" (Water) = the game's mud drain `BP_FluxNiagaraActorMud` (leaves/mud the player clears,
  then it drains; template from the prototype scene). New casual group **Farm**: Barn 1-6, Barn 6 roof, windmill, water tank
  1-3 (templates from `zz_assets_00_ingame`; barn sizes estimated at 16 x 11 x 10 m, the meshes could not be measured).
  "Vehicles & buildings" is now the Advanced group "Vehicles". None of these checked in game yet.
- **UX list:** `docs/ux-issues.md` (26 items, the fixed ones marked).

### Water tool lag, prefab icons (2026-12-11)
- **Water tool lag** reproduced with the new `--test-water-lag` (on an opened level: holds the tool, sweeps the aim for 240
  frames, times each part). The click preview searched the room again for every new aimed spot with physics raycasts
  (5 rays x up to 4 queries per column): 100-150 ms stalls, 9 per 4 s of aiming on `bigdam_breach_2x`. Taking the tool and
  sweeping a box were fine (~4 ms frames). Fix: `WaterBlockedRays` tests the five sample points against the water-blocking
  pieces' boxes (the colliders are those same boxes) from a 4 m tile index (`BlockerIndex`) instead of raycasting. Same
  answers (rounds 1 and 2 pass, incl. the thin-wall and dam-across-the-box fills); preview search time on that run
  863 -> 81 ms, worst frame 147 -> 29 ms, no frame over 33 ms; the 60 x 60 m box fill 58 -> 33 ms. Unused `WaterBlocked`
  removed.
- **Prefab icons:** `Ui/PrefabPictures.cs` draws real pictures for the game objects that were plain boxes or identical
  glows: water source (tap), flood inflow (rising waves), water drain (swirl), grate, clogged drain, leak, hydrant, dam wall,
  pump, generator, wrench, rake, shovel, squeegee, bucket, sandbag, vacuum, inflatable barrier, site light, road sign,
  pallets, box pile, wheelbarrow, cars, van, bulldozer, fountain, switch box, fridge, TV, radio, safe, lights, windmill,
  water tanks and the six barns (each a little different). Others keep the shape drawing. Hotbar labels use the full name
  when it fits, else a short name ("Sign", "Cone", "Leak") instead of the first word ("Road", "Traffic").
- Free model sources (question from the product owner, not used yet): CC0 = Poly Haven, Kenney, Quaternius (no credit,
  can be committed); Poly Pizza / Sketchfab are per model (CC-BY needs a credits file; skip NC/ND). Never game assets.

### Placeholder models: candidates to choose from (2026-12-11)
- The product owner wants real models instead of the drawn placeholders, from **Sketchfab and Polyfork**, looking like the
  game's own assets (realistic, textured). Cinevva (app.cinevva.com) is only a search over other libraries and grants no
  licence; each model's own licence counts.
- Licences: Sketchfab results filtered to downloadable **CC0 or CC Attribution** only. Polyfork low-poly GLBs are free,
  **CC BY 4.0 with its credit line** (the .mjs source and HD editions are not redistributable; don't commit those).
  Every committed CC-BY model needs a line in a `CREDITS.md` (name, author, link, licence).
- 52 prefab slots (barns 3-5 share Barn 2, pumps MK2-4 the Pump, the small generator the Generator, medium fir the Fir),
  3 candidates each, chosen from about 16 search results per slot by looking at the thumbnails. Picker page:
  https://claude.ai/artifact/KA7QQXbQo1ZtetV8gyTjSJ (picks are stored in its database, collection `picks`, doc per prefab id:
  `choice` 0-2, -1 = none fit, `note`). The candidate list (`models.json`) is published with the page.
- Not done yet: downloading the chosen models (Sketchfab downloads need a free account / API token; Polyfork GLBs need
  none), scaling them to the prefab sizes, and loading them in the editor instead of the shape drawings.

### Delete, water removal, zoop steadiness (2026-12-11)
- New `--test-delete` (on an opened level, here a copy of the product owner's "test" map): every object deleted with the
  Delete tool and with Del through the viewport's full input path (GUI included), Del after typing in the properties panel,
  water removed by aiming at its surface from steep and shallow angles with the delete tool, the water tool (right click)
  and Del, and a pool (water over a floor slab).
- **Water removal (reproduced, fixed):** water has no collider, so the ground ray went through it; at a low angle it landed
  past the water's edge and "Aim at water" came back (3 of 5 aims failed). `AimedWater` intersects the view ray with each
  body's surface over wet columns (unless something solid is nearer). The delete tool, Del and the delete hint take water in
  front of the aimed object first (`WaterBeforeObject`); the water tool's right click / Del / middle click use it too.
- **"Delete works 1 in 10 times" (not reproduced):** all 21 objects of that map went with 21 clicks and 21 Del presses. The
  map has a twin wall beside the last wall of the row and one stacked on it (from zoop/face snap), which makes a deleted
  piece look like it is still there. Defensive change: while the mouse is captured, `_Input` hands mouse buttons straight to
  the tool handler, so no panel under the hidden pointer can take a click. Needs a try by hand.
- **Zoop:** lying axes blend the ground point (looking along the row or steeply down) with the row's foot line nearest the
  aim ray (looking across it at a low angle), so aiming a little higher no longer adds pieces; the upright axis is skipped
  when looking nearly along it; switching axis needs a 1.6-piece pull and 48 px; stacking starts at 1.4 pieces; the count
  keeps 0.25 pieces of hysteresis. New `--test-build` checks (wobble, no flicker at a step) fail on the old code, pass now.
  Rounds 1, 2, build and delete all pass.

### Model picks so far, reference scene (2026-12-11)
- Picker results (artifact database `picks`): chosen for barn_2 (also 3-5), barn_6, beech_tree, bucket, bulldozer, bush,
  concrete_pipe, cone, construction_light, copper_pipe, fern, fir_large, hydrant, pallets, rake, road_closed, safe, shovel,
  site_light, squeegee, storage_pipe, truck_spawn, water_depot, windmill, wrench (and player_start, "normal standing pose").
  Notes from the product owner: broken_pipe keep a simple shape (in game it is only the water effect); stairs keep the
  current block model (closer to the game's); generator: "Portable Generator" + the low-poly one, MK1 yellow, MK2 red;
  pump: the game's pumps stand, with a bigger base; inflatable barrier: three rubber tubes stacked; water vacuum: a
  backpack vacuum; grate: "old drain grate" is good but the game has several versions. The rest wait for a look at the
  game's own objects.
- `--build-model-reference` (TestMaps) builds "Model reference" (projects/model_reference, Blank world): the game's
  objects for the undecided prefabs in six rows (drains and stairs; pumps, generators, sandbag, barrier, vacuum; box pile,
  wheelbarrow, flood lights, switch box, fridge, TV, radio; the three cars; the lamps and the fountain; barns 1-6 and the
  roof), each with a hint area in front showing its name. Exported to SaveScenes as `model_reference`.

### F11 when run inside the Godot editor; candidates matched to the game (2026-12-11)
- F11 works in a normal run (`--test-delete` now also toggles it). The product owner runs the app in the Godot editor's
  Game tab, where Godot refuses fullscreen ("Embedded window only supports Windowed mode" in the log) and every F11 press
  still saved `fullscreen: true`. Now, when `Engine.IsEmbeddedInEditor()`: F11 says how to get fullscreen (Game tab menu:
  turn off "Embed Game on Next Play" or use "Make Game Workspace Floating") and saves nothing; the start skips placing the
  window and the window memory on close. Not tried inside the Godot editor (needs the editor's Game tab).
  Their settings.json still has `fullscreen: true` from those presses: a normal run starts fullscreen until F11.
- From the product owner's screenshots of `model_reference` in DrainSim, new candidates (marked "matches the game") were
  appended to the picker for 17 slots, after the old options so the earlier picks keep their index; a Barn 5 (long
  corrugated shed) slot was added. Nothing free matched the light-tower trailer, a backpack vacuum or three stacked rubber
  tubes: suggested drawn stand-ins.

### Reference map round 2, hint text, clogged drain look (2026-12-11)
- **Hint areas showed "example hint" in game.** The exporter wrote the text only to `Volume`, the one property the game's
  saves carry for BP_OverlapHint, but that name is not in the blueprint; the text it shows is its `Hint` (FText, default
  "example hint", from the extracted BP_OverlapHint name table). The exporter now writes `Hint` too. Not yet seen in game.
- **Clogged drain:** the game's mud drain is only the mud effect, so it looked like a mud heap without a drain. The
  exporter now also places the grate cover mesh (no sink, so it stays clogged) on the ground under it.
- **Reference map** (projects/model_reference, now superflat, scene `model_reference`): the leak (it sprayed water) and the
  stairs are out; drains and pumps stand in two walled pools of 30 cm water; small items packed with 150-250 uu gaps; the
  barns in their own row 15 m apart.
- **Picker notes acted on:** new candidates for an 80s radio, a more crumpled sandbag, a lamp head for the town square
  lamp, a fridge with its door open (two from the first search); "Light Tower by krambulini" added to the flood light
  trailer and set as its pick (also the construction light's pick). Notes to apply when importing: car lighter grey,
  hanging lamp red, Barn 2 model flipped, Barn 6 option 1.

### Barn sizes, Move/Rotate aiming, hint text still open (2026-12-11)
- **Barns:** the game's barns are blueprints of many parts, most of them below the actor origin (floors 1.9 to 3.6 m
  under it), so placed at the ground they sank and the editor's 16 x 11 x 10 m guess was far off (real: up to 38 x 39 m,
  7.4 to 13.2 m high). `python/bp_bounds2.py` in the dev folder reads a cooked blueprint's component templates (export
  table ranges, relative location / rotation / scale, mesh import) and boxes all parts; results for barns 1-6, the Barn 6
  roof, the windmill and the three water tanks are in data/prefab_sizes.json (Barn 3/4 parts attached to the root
  assumed). The editor now draws those boxes and the export raises each origin so the barn stands on the ground.
- **Move:** the three arrows all started at the object's middle, so a click there on a selected object grabbed an arrow
  (the object slid along one axis) instead of the object. Arrows are now picked on their outer 65 %. **Rotate/Scale wheel:**
  the selection won over the aimed object; now the aimed object wins unless it is part of the selection. Both reproduced in
  `--test-build` first.
- **Hint text "example hint":** the extra `Hint` key is removed again; the export is back to `Volume` only, exactly like the
  door map (`blocker_test`), whose hint showed its text in real play. DrainSim's own level editor never shows our hint text
  (it also drops `Volume` when it saves, see "Round-trip differences"), so check hints in play through the test slot, not
  in the level editor. `model_reference` was put into the test slot (3853867804) for that.
  **Still "example hint" in play (product owner, test slot).** Findings: our project and export carry the text (`Volume`,
  same format as the door map). The blueprint's name table has no `Volume`; on walk-in it calls `ShowHintPlayer` with its
  `Hint` FText (default "example hint"); its `Json`/`Command` events have no field-name strings. Writing `Hint` as well did
  not help either. The game's own editor saves `"Volume": ""` for a hint. Likely the game itself cannot set hint text from a
  save (only the default shows). The product owner then saved a hint from DrainSim's own editor (`hint_sejiko`): text under
  `Volume`, same as ours; the only differences are `QuietComponent.Name` "" (ours `Editor_hint_area_N`) and scale 1. The
  exporter now writes an empty name for hint areas; `model_reference` re-exported and put into the test slot. To check in play.
- **Hint text confirmed unsupported by DrainSim** (product owner, in game and in its own editor: always "example hint").
  The hint area stays in the editor; `Prefab.NotInGame` crosses its icon out with a red X and shows the note in its panel.
  New flag `--shot-ui` keeps the interface in a `--shot` picture.
- SaveScenes cleaned (product owner's choice): everything except `model_reference` and `hint_sejiko` moved to the system
  trash (2.6 GB). The test maps can be rebuilt from their projects or the `--build-*` flags.
- Picker: game sizes per item, a "Keep the editor shape" choice (set for stairs and the leak, from the notes), a summary.

### Barn model review, one barn at a time (2026-12-11)
Product owner's picks (Sketchfab candidates in the scratchpad `barn1/sel.json`; to import later, scaled to the game size):
- **Barn 1** (game 27.8 x 39.1 x 7.6 m, a long steel barn with a side lean-to): "Large Metal Barn" by rhcreations (CC-BY,
  222 tris, uid 2f8e8dcb15db4cc78a86a78336856dba) is closest; the game's is much longer: stretch to the game size.
  The game's Barn 1 also has an open horse stable hut beside it: "Horse Stable Animal" by 00amza (CC-BY, 298 tris, uid bfb8a392534b412b9be2743529b93288),
  placed beside the barn.
- **Barn 2** (game 24.9 x 33.1 x 13.2 m): "a mix between" Barn by patrakeevasveta (wooden barn with a lower side wing) and
  Wooden Storage Hangar by Everex. Pick: "Horse Barn" by rhcreations (CC-BY, 6921 tris, uid 72fb1d4d684348f2855284859e52fa36).
- **Barn 3** (game 25.6 x 30.1 x 10.0 m): "Red Barn" by volvor (CC-BY, 22830 tris, uid 906b74a1b8d7443eb66545dcc8a1b1c7) is closest; the game's has side
  wings like "Big Red Barn" by Maggatron: two "Open-Sided Machine Shed" (Polyfork, CC-BY, 12 x 8 x 4.61 m, glb
  polyfork.dev/cdn/open-sided-machine-shed-ca6577.glb) placed against its sides.
- **Barn 4** (game 25.4 x 26.1 x 12.4 m): "Big Red Barn" by Maggatron (CC-BY, 1318 tris, uid 6390f74a24fd4e14868cb6938dfe9563) is very close.
- **Barn 4 floated** in game: its walls reach 3.03 m under its origin but its doors start at -0.69 m (the game buries the
  rest). The floor of each barn is now the bottom of its doors (`prefab_sizes.json` min Z: barn_1 -187, barn_2 -184,
  barn_3 -256, barn_4 -69, barn_5 -351; barn_6 has no door, unchanged). Only barn 4 moved noticeably (2.37 m lower).
- `model_reference`: the barns did not fit the 153.6 m build area in one row. Barns 1-4 are a row (6 m gaps), barns 5, 6 and
  the roof a second row beside the small rows. Re-exported and put into the test slot.
- **Barn 5** (game 38.1 x 27.1 m): one blueprint of three gabled bays side by side (each ~12 m wide, 20 m deep, shared walls,
  ridges parallel), the middle bay taller (walls 7.9 m vs 6.1 m), doors on both long fronts of each bay. Pick: three copies
  of the Barn 3 "Red Barn" (volvor; wood walls, metal roof, open doors) side by side, the middle one taller. Not the
  Gabled Field Barn: closed and all wood, while the game's is wood and metal.
- **Barn 6 / Barn 6 roof** are two different buildings: `BP_Barn_6` = walls with 8 windows on 21 concrete pillars (2.5 m),
  no roof; `BP_Barn_6_Roof` = a complete closed gabled barn (front walls, 4 doors, interior frame, roof, 9.9 m high).
  The roof one floated ~5 m: an invisible light blocker 5.2 m under it counted as its lowest part; its floor is now its
  wall bottom (-4). Prefab renamed "Barn 6 with roof". Re-exported, test slot updated.
- Product owner in game: Barn 6 "looks broken" (walls with 8 windows on pillars, no roof); "Barn 7" (= Barn 6 with roof)
  stands on the ground now and looks like an open barn, closest to the Red Barn (volvor) -> **pick: Red Barn (volvor)**.
  They are two buildings, not one stacked barn. Barn 6's 2.5 m pillars are now buried like Barn 4's lower walls (floor =
  wall bottom, -4). Re-exported, test slot updated. Barn 6's model still open.
- **Barn 6 removed** (product owner): the roofless shell (`BP_Barn_6`) is gone from the prefab list, sizes, templates and the
  reference map (old levels warn "a kind this editor no longer has"). `barn_6_roof` is now shown as "Barn 6": an open-sided
  gabled barn (gable ends with doors, no long side walls); icon drawn with open sides. Its pick so far: Red Barn (volvor),
  but the game's has open sides; open-sided candidates offered.
- **Open-sided Red Barn (for the open "Barn 6"):** the Polyfork Red Barn (CC-BY, polyfork.dev/cdn/red-barn-d41683.glb,
  548 tris, one body mesh + 2 door leaves) with its long side walls cut out: triangles on |x| >= 2.3 m below 5.35 m,
  except the gable ends (|z| >= 3.25), sloped roof faces and the eave beam (164 removed); material set double-sided so the
  roof underside and inner walls show. Script and result in the session scratchpad (`openbarn.py`, `red-barn-open.glb`);
  to be redone at import time.
- `--test-wheel`: Q toolbelt through the full input path before/after zooping a wall row, also with the mouse captured.
  The product owner's case was: hold Q, move onto Delete, let go -> nothing picked, the wall stayed held and the next
  click placed a wall. **Toolbelt reworked (product owner's spec, 2026-12-11):** open only while Q is held (no tap mode);
  an arrow cursor moves inside the ring from the middle (mouse px x 200/120); a no-choice circle (35 px, Warning colour,
  "No change") in the middle; letting go of Q or a click picks the slot the cursor points at (any slot, Snap and Duplicate
  too); right click / Esc cancel; Q is ignored while a mouse button is held; the status line confirms the tool.
  `--wheel --wheel-at x,y` previews it pointed at a spot.
  Round 2 (product owner: letting go still picked nothing in the Game tab): suspected X11 key repeat, which sends release +
  press pairs while Q is held, so the ring closed early and reopened empty. A release now counts only if no press follows
  within 60 ms (`WatchWheelRelease`); `--test-wheel` checks repeat pairs. Q events are logged as `[wheel] Q down/up ...`
  and `[wheel] let go: picks ...` in the app log, to read if it still fails. The arrow cursor was removed (the highlight
  is enough); the no-choice circle is 30 px (50 px drawn) with "No change" inside, the hint text below it.
  Round 3: the pointing line is back (from the circle's edge towards the slot; yellow inside the circle, blue on a slot).
  `--test-wheel` also checks pick Delete -> turn the camera -> click -> a wall is deleted (captured mouse).
  Round 4 (product owner's rule): letting go of Q or clicking a highlighted slot only selects; nothing acts until a click
  in the world on what you look at. **Duplicate is now a tool** (`Tool.Duplicate`): a left click copies the aimed object
  into your hand (like a middle click; then Place). Ctrl+D still copies the selection at once. Snap still toggles (it has
  nothing to aim at). The no-choice circle is bigger (45 mouse px, 75 px drawn), no border, blue (#24506E, #2E6A92 when
  the pointer is in it), "No change" in white; the line is blue.
  Round 5: a bigger circle with the text inside and a gradient was tried and rejected (the gradient looked blocky); back to
  the round 4 circle (45 mouse px, flat blue, text below it), without the "No change" label.
  Round 6: the circle is smaller (30 mouse px, 50 px drawn) with a dark border (#122A3C, 3 px); the line has a fixed length
  (45 px from the circle's edge).
  Round 7: the no-choice zone is no longer drawn (it still works: 30 mouse px); the line starts in the middle, fixed
  length 95 px (dimmer while inside the zone).
  `--test-wheel`, rounds 1-2, build and delete tests pass.

### Tool fixes round (2026-12-11, product owner's list)
- **Move:** a grabbed object kept sinking into the ground (the grabbed point followed the aimed surface). Now the grabbed
  point slides on a level plane at the height where it was grabbed (`GrabPlanePoint`; beyond 150 m or above the horizon:
  150 m out in the looking direction): the object keeps its height, the grabbed point stays under the crosshair; the
  wheel still raises/lowers. Wall-mounted, standing and sticking objects keep their surface sliding.
- **Rotate:** the three rings were on one sphere, so blue and green crossed and were hard to grab. Sizes now differ
  (`RingSize`: yaw 0.95, pitch 0.72, roll 0.5 of the handle length); where they still cross on screen, the active
  (solid) ring wins a near tie.
- **Scale:** the red and green handles sit on the side facing the camera (`TowardsCamera`); dragging outward still grows.
- **Paint:** "the highlight on a floating wall is never removed" was not reproduced (glow on and off, aiming at the sky
  or the ground, also after a paint click; build test checks it). Waiting for the exact steps.
- **Dirt area / columns:** the far corner follows the cursor at most 5 m ahead like the water box (`DirtCorner` =
  `WaterReach`), also aiming at the sky (it was one column before).
- **Snap:** G toggles it; removed from the toolbelt (8 slots); the key list shows "Q / G / Tab / 1-9".
- Tests: build test checks move height + crosshair, scale handles facing, paint glow, dirt corner; wheel test checks G.

### Tool fixes round 2 (2026-12-11, product owner's list)
- **Move:** the grabbed point is held on the view ray at the horizontal distance where it was grabbed (`HeldPoint`), but
  never below the grab height: looking down it slides on the floor at that height (closer), looking up it is lifted at
  the holding distance; the two meet without a jump. Aiming at a spot further away at the same height therefore lifts
  it a little: to carry it further, walk/fly or push it with the **wheel (now push away / pull closer, x1.1 per notch;
  it was raise / lower)**. Arrow drags with Snap put props on the 0.5 m grid itself (pieces: edges on the water grid,
  as before).
- **Rotate:** like Move's arrows: three axis lines (yaw = world up, pitch = own Y, roll = own X) each ending in a small
  ring around that axis (`RingAt` 1.0, `RingR` 0.3 of the length); the ring is grabbed. Replaces the big rings.
- **Scale:** blue up, red to the right on screen (`TowardsRight`), green towards the player (`TowardsCamera`).
- **Highlight:** picking a tool from the toolbelt clears the selection and the hover glow (the old tool's glow hid the
  paint). Internal switches (Ctrl+D -> Move) keep their selection.
- **Dirt area:** the top rises to the sweep's far corner when that is higher than the usual 0.5 m (fly up while
  sweeping); `DirtCorner` keeps the corner height, `MakeDirt` sets `Raise`.
- **Duplicate:** holding left on an object makes a copy on it and grabs it like Move (follows the crosshair, drops on
  release); the tool stays Duplicate; one undo step.
- Tests: build test (move lift/wheel/arrow grid, rotate rings apart + each turns its own angle, scale directions, dirt
  rise), wheel test (glow cleared on a pick, duplicate drag, undo). The paint/dirt/scale checks lost in an earlier edit
  of the build test are back.

### Tool fixes round 3 (2026-12-11)
- **Move:** looking down lowers the object until it rests on what is below it (ground or another object; `SupportZ`
  casts down from the object's lowest point, `_moveBottom`), then it slides closer on that. So a floating piece can be
  put down by looking down (it stopped at the grab height before). Looking up still lifts; the wheel pushes / pulls.
- **Rotate:** the axes come from the turn only (`YawFrame`: up, turned Y, turned X), so they stay level / upright when
  the object is tilted, and the centre and axes hold still while a ring is dragged (`_rotateCentre`, start yaw).
  Longer arms and bigger rings (`RingAt` 1.45, `RingR` 0.38).
- **Duplicate:** the copy starts beside the original (to the right on screen, its width + 20 cm away), then moves like
  Move (so it can also be lowered).
- **Dirt size (question):** the game's dirt is 30 cm voxels, so 30 cm is the smallest footprint (with the 1-voxel edge
  rounding a tiny area looks like a bump); the 0.5 m height is the editor's default (`RaiseUu`), not a game limit.
- **Scale "all sides":** the white centre cube was hard to find. Product owner's choice (option A): a fourth, white arm
  between red, green and blue (`AllSidesDir` = red + green/2 + blue; green counts half so it does not point at the camera)
  with an arrow head, picked and dragged like the others (outward grows every side by the same factor). `--select N --scale-tool` opens a level with Scale on that object (shots).

### Gizmo facing and origin (2026-12-11)
- **Move and Rotate:** every axis is drawn on the end that points towards the camera (`Facing`), so the corner where the
  three lines meet faces the player and no line hides behind the object (up/down included). Dragging an arrow outward
  therefore moves along -X when that end faces you (tests accept either sign).
- **Gizmo position** (product owner's screenshot of the Move gizmo): every tool's gizmo sits on the middle of the box;
  while a Rotate ring or a Scale handle is dragged it holds still where the drag started (`_rotateCentre`), since the
  middle moves when an object turns or grows around its origin. (An origin-point version was tried first and replaced.)
- **Duplicate:** the copy starts on the player's side of the original (its depth towards the camera + 20 cm away).

### Gizmo rules (product owner, 2026-12-11; replaces the facing / origin / static rounds above)
- Move, Rotate and Scale: **one arrow per axis, always in the same relation on screen** (`ViewFrame`): red on the end
  pointing right on screen, green on the end pointing towards the player (against the looking direction), blue up. It
  depends on where you look, not where you stand: walking sideways past the object flips nothing, and from behind it
  you still look into the inner corner (the product owner's front/back screenshots). Rotate's arms are yaw / pitch /
  roll (`RotateFrame` applies the same rule in that order; the turn-only frame is held during a ring drag).
- **Move on tilted objects** (`MoveFrame`): built from the turn only, like Rotate: red level along the length, green level
  across, blue straight up (the object's own tilted axes tilted the arrows); the view rule picks the ends. Scale uses the
  same frame (each handle still sizes the object's own length / width / height); Rotate already had it.
- **Next round (product owner):** Rotate's arms are fixed (straight up, world Y, world X), so its red and green arms no
  longer turn with the object; its rings and the wheel turn around those fixed directions (`Turn` turns the object's
  three axes around the world direction, `SetAngles` reads yaw / pitch / roll back; straight up / down puts the turn
  into the yaw). Scale is the one gizmo relative to the object: its own axes, ends by the view rule (red right, green
  towards you, blue up).
- **The gizmo always sits on the object's centre** (box middle), also while dragging.
- The build test's "dirt aimed at the sky" check failed once (no area made) and passed on two reruns: a timing flake to
  watch.
- Scale's white arm is the diagonal of the three. `--select N --move-tool` / `--scale-tool` (default Rotate) for shots.
- Tests: red right / green towards / blue up from four sides, and walking 6 m left and right flips nothing.

### Dirt modes, Scale stretch, gizmo contrast (2026-12-11)
- **Dirt** works like the paint gun: a strip at the bottom shows Area / Sphere / Block (`DirtModeIcon`), the wheel
  switches between them. **Sphere** is a brush like the game editor's: holding left keeps painting where the crosshair
  hits (the new dirt included, so holding still builds up; every 0.08 s once moved half a radius, else every 0.25 s);
  its size is on **+ / -** (Shift + wheel flew the view down). Organic strokes (round 2): stamps every quarter radius
  along the path between frames (spacing measured sideways only: counting height made its own dirt trigger a runaway
  pile), a third of a radius sunk into the hit surface, holding still raises the pile 0.12 radii per 0.1 s; a stamp adds
  only its own mesh (`AddSphereNode`) instead of rebuilding all dirt; the export blends spheres with a smooth union
  (`SmoothMin`, 1 voxel) so the game's dirt has no dents between them.
  **Round 3 (product owner: it spammed spheres and looked ribbed): the stroke is a spline placed on release.** While held
  the brush only records the aimed path (a point per quarter radius sideways) and shows a see-through tube
  (`ShowStrokePreview`); on release the path is thinned to points 0.75 radii apart, a Catmull-Rom spline runs through
  them, and a sphere is placed every quarter radius along it (`FinishStroke`). The spheres share a stroke number
  (`Sphere.Stroke`, saved as "s" in level.json): one undo step, drawn as one smooth tube with round ends
  (`BuildTube`, colliders per sphere), right click removes the whole stroke. A press in place makes one sphere,
  taller the longer it is held (0.12 radii per 0.1 s, at most 4 radii). A second stroke over a first sits on top.
  The yellow preview tube is the same spline (`SmoothStroke`, shared with the placing), so it is smooth while painting
  (it showed every wobble of the aim before).
- **Blob** (4th dirt mode, the old single ball; `Tool.DirtBlob`): a click puts one ball on top of the aimed surface
  (bottom a tenth of a radius sunk so it joins), **B** sinks it in halfway (centre on the surface), **+ / -** size
  (shared with Sphere). The wheel cycles Area / Sphere / Block / Blob.
  Its preview (`ShowBlobPreview`) is a lit, see-through ball that the ground hides where it is buried, plus a bright
  ring (drawn on top) where it meets the surface: on top = whole ball, small ring under it; sunk = a dome with a big ring. **Block** (was "columns": straight sides, digs away
  quickly) is swept like an area and rises with the sweep's far corner; the separate column height is gone.
- **Scale with Shift:** the three coloured handles become arrow heads and a drag stretches (`_stretchDrag`): the dragged
  side follows, the opposite side stays; with Snap the size is rounded when you let go (pieces' length / width to the
  water grid, else 10 cm), still keeping the opposite side. The white arm is unchanged.
- **Contrast:** the selection glow is half as strong (emission 0.25 / hover 0.12); gizmo arms and rings have a dark
  outline (`OLine`), the cubes and arrow heads too (`OCube`, `OCone`); inactive axes 55 % instead of 30 %.
- The build test now quits with "BUILD CRASHED" if it throws (a crash left its window open, which looked like a hang).


### Open models map, review continues (2026-12-11)
- Still open in the picker (`picks`; barn picks there are outdated, the barn review above counts): none fit (-1) for pump,
  generator, water vacuum, inflatable barrier, town square light, fridge; "need reference" for crate pile, wheelbarrow,
  lamp post, DrainSim street light, street light; doubts on grate (game has several) and sandbag (more crumpled).
- `--build-open-models` (TestMaps; `--create-level "Open models:0" --superflat --build-open-models`): those game objects in
  three rows of six, facing the player start; hint text does not work in game, so black cubes in front count the place in
  the row (1 = left). Rows: 1 pump, MK2, MK3, MK4, generator, small generator; 2 water vacuum, inflatable barrier, fridge,
  sandbag, grate, grate cover; 3 crate pile, wheelbarrow, lamp post, DrainSim street light, street light, town square light;
  4 squeegee, shovel, site light, wrench (pick-up check after the tag fix).
  Project `open_models`, exported to SaveScenes and the test slot (3853867804).
- Pump candidates (new search, standing pumps): sheet and list in the scratchpad `pump/sel.jpg(.json)`.
- **Pump:** the game's pump looks like a stainless submersible dirty-water pump (product owner's reference: Clarke PVP11A:
  stainless drum, wider base ring with round holes, black outlet on the front, wire handle, blue float switch on a cable).
  Three searches (well pumps, hand pumps, submersible pumps) found no free model like it, so we build our own from the
  product owner's in-game screenshots: done as a drawn detail model (`ObjectLayer.Details.cs`, case "pump", also MK2-4):
  ground ring, four legs to an intake plate, flared lower housing, steel body, band, cap with carry handle, ribbed hose
  stub. Coloured parts use the prefab colour (product owner: Pump grey, MK2 blue, MK3 yellow, MK4 red). Replaces the short-lived "Old water pump" pick.
- **Water vacuum pick:** "Vacuum Cleaner" by Rescue3D Assets (yellow wet vacuum on wheels, CC-BY, 4571 tris,
  uid ff52b849a1c84e7d89a9319977a6cdbc). Flamethrower and proton-pack backpacks were offered; not chosen.
- Generator counts as decided by its picker note (Portable Generator + Low poly generator; MK1 yellow, MK2 red).
- **Inflatable barrier pick:** the game's is an orange folded rubber mat. "Folded Towel Set" by paikfest (CC-BY, 6006 tris,
  uid e19a76c4c94a4412be6e858fa8e14716), retextured as orange rubber at import. The drawn three-tube draft was reverted
  (product owner: search models first, build only when nothing fits).
- **Fridge pick:** "Fridge" by Bora Özakaltun (white, door open, CC-BY, 27334 tris, uid 517e1f1e66d14d3db379e92351a2a283).
- **Fridge turned around (product owner: "the door is angled wrong"):** `BP_Fridge` (read with bp_bounds2.py): body
  `SM_Fridge` 73 x 107 x 200 cm, pivot at the floor; both doors (`SM_FridgeDoorTop/Bottom`, closed) hang on its **-X**
  side, hinged at -Y. The editor guessed 80 x 75 x 180 and drew the doors on +X, so a fridge facing the player in the
  editor showed its back in game. Now: measured box in prefab_sizes.json, size 79 x 107 x 200, handles and seam on -X.
  The export is unchanged (yaw as placed); fridges in older levels now show in the editor which way they really face.
  `open_models` rebuilt (fridge yaw 0 so its doors face the player start), exported to SaveScenes and the test slot.
- **Placement fixes (product owner, in game): the water vacuum and the inflatable barrier sink into the ground.**
  - `data/prefab_sizes.json` entries live under `"prefabs"`; the fridge entry added earlier had landed at the top level and
    was ignored (moved; the fridge's measured box now applies).
  - Water vacuum: the game's item is a backpack vacuum (`SK_FluidVac_Complete_Resting2`, skeletal) on an `Item` box
    (`Cube_Nanite`, 1 m, at -3, 2, -28). Its bottom is 82 cm under the actor origin, and we placed the origin on the
    ground. Measured box added (min Z -82.3); the export now lifts it 82 cm (`open_models`: z -3200 -> -3117.7).
    Not seen in game yet.
  - Inflatable barrier: `Tube_Folded` spans Z 0..27 from the origin (`Item` at 0, 0, 0), so the data says it already sits
    on the ground. The cause of its sinking is still open (asked the product owner how deep it goes).
  - Fridge: the game's fridge door is static (product owner); "door open at a natural angle" is a note for the import.
- `open_models` rebuilt and exported to SaveScenes and the test slot after these fixes.
- **Town square light pick:** "Double guy arm streetlight 2" by Streetlights & ETC (CC-BY, 47682 tris,
  uid 952fffd5b6504261a9a77bdc981000c7). **At import: cut out the pole**, keep only the arm with its head and brace rod.
- **Town square light sits 6.5 m too low (checked, not fixed yet):** `BP_StreetLight_Townsquare` = `SM_UtilityPole_Lamp`
  (an arm for a utility pole) at Z 653..778 above its origin. The measured box makes the editor rest the arm on the
  ground, so the export puts the origin 6.5 m under it (`open_models`: z -3852.6 on ground -3200). Possible fix: origin
  on the ground so the arm hangs at its own 6.5 m (needs a pole or wall under it).
- **Box pile pick:** "Pile of Cardbored Box" by 4mecharmi (CC-BY, 7396 tris, uid daf5f4a329f946d08a7407001ec463c2),
  cardboard box stacks on a pallet (game: `BP_CratesPile_04`).
- **Wheelbarrow pick:** "Rusted Wheelbarrow" by Anna Rymarczyk (CC-BY, 2380 tris, uid 09fb4ec7b6134f13a765c5f540b4a982).
- **Lamp post pick:** "Old English Street Lamp (.obj)" by rhcreations (CC-BY, 10408 tris, uid 6341be23fc704d19967944359a410d68).
- **DrainSim street light pick (product owner's link):** "Street Light" by Frid.blend (CC-BY, 5660 tris,
  uid 9b28be34cf754b71b54a1b6151b24a3c).
- **City street light (`street_light`, BP_light_streetlight):** no free model fit (three searches); per the product owner's
  screenshot it is now drawn in the editor (`ObjectLayer.Details.cs`, case "street_light"): base plate with bolts, tapered
  grey pole with an access hatch, collar, short arm, flat round head with an orange lens, inside the measured box.
- **Sandbag pick (more crumpled):** "Sandbag" by xylvnking (CC-BY, 4501 tris, uid ead56376605b473693b902df2266d8d2).
- **Drain grate / grate cover:** drawn low-poly from the product owner's in-game screenshot (`ObjectLayer.Details.cs`, case
  "grate"/"grate_cover"): steel frame, round 6-sided bars both ways (13 x 10 openings); the drain keeps a dark hole under it.
- **Inflatable barrier export raise** (`SceneExporter.ExportRaiseUu`): raised 2 m it landed in play but upside down and
  could not be picked up; now 30 cm. Whether it is upright and can be picked up is not checked yet.
- **Inflatable barrier could not be picked up:** our template had no `Tags`; the game's own editor saves the barrier with
  `Pickup, ToolMinimap, Inflateable, WorkTools, NiceInteractable` (product owner's scene `barrier_test`). Template fixed,
  test slot updated; **confirmed in play: it can be picked up now.** The same gap (no tags in the template) exists for squeegee,
  small generator, pump MK2-4, sandbag, shovel, site light and water vacuum; the game's tags for them are unknown
  (pattern: Pickup, ToolMinimap, <kind>, WorkTools, NiceInteractable; pump/generator also FluxHide).
- **Tool tags from the game (editor bridge, scene `tools_tags` -> `tools_tags_ingame`):** a scene with the nine untagged
  tools and the `Tags` key left out, opened and re-saved in DrainSim's editor; the game filled in each blueprint's tags.
  Copied into the templates: squeegee, shovel, site light, water vacuum (`Water Vacuum`), small generator (`Generator`),
  pump MK2-4 (`Pump`): FluxHide, Pickup, ToolMinimap, <kind>, WorkTools, NiceInteractable; sandbag: Pickup,
  NiceInteractable. Outlets already matched. Pick-up in play not yet checked for these.
  Trick for later: leave `Tags` out and the game's own save restores a blueprint's defaults.
- Product owner: the inflatable barrier just drops down to the ground in play, so the 30 cm export raise
  (`ExportRaiseUu`) is removed; it is exported at its placed height again. The sandbag is only a prop in the game
  (`BP_Sandbag`): it cannot be picked up, as expected.
- **Pick-up check in play (product owner):** pumps MK2-4, small generator, water vacuum, squeegee, shovel, wrench and the
  barrier can be picked up. Sandbag: should not be picked up (product owner); with `NiceInteractable` only it still
  showed "E to pick up", so its tags are now empty (confirmed in play: no prompt).
- **Site light** can be picked up, but a power cable would not connect (product owner unsure whether it ever does).
  Compared with the game's own save (`tools_tags_ingame`): same tags, same outlet (also parked 100000 uu below, like the
  game's); only the root's collision differs (game: NoCollision / WorldStatic / no step-up; ours: QueryAndPhysics /
  GameTraceChannel1). Resolved (product owner): the current game has no cable for it; press E and it turns on.
- **Town square lamp hangs on walls (product owner's screenshot):** `BP_StreetLight_Townsquare` is a wall-mounted arm; its
  mount (the arm's foot and the brace rod's anchor) is the local +Y side (Y -9), the arm points along -Y.
  New `Prefab.MountBackPlusY` (WallMount variant): yaw = wall normal + 90, the +Y face against the wall (a 1 cm inset was
  tried and dropped: not needed), the box centred on the
  aimed point in height (pivot 7.15 m under it). Move tool slides it along walls the same way. `open_models` row 3 slot 6:
  a 9 m wall with the lamp's mount 7 m up, arm towards the player start; exported to SaveScenes and the test slot.
  Import note in the picker: cut the chosen model's pole away at the mount line.
- Town square lamp editor model: only the wall arm inside its measured box (mount plate, arm, flat head with lens, brace
  rod); no pole and no guide line to the ground.

### Model files: manifest, references, downloads (2026-12-12)
- `python/models_manifest.py` writes `godot/assets/models/manifest.json` and `REFERENCE.md` (prefab, model, author, link,
  licence, notes for the import) from the final picks (picker + barn review). 52 models, all downloadable, all CC-BY or CC0.
  Generator: Portable Generator (KalelJuarez) for the big MK2 (red), Low poly generator (creosine) for the small MK1
  (yellow): that assignment is assumed. Drawn in the editor, no download: pumps, city street light, grates; editor shapes:
  stairs, leak, clogged drain.
- `python/fetch_models.py` downloads into `godot/assets/models/<prefab id>/`. The 6 Polyfork GLBs are in (barn 3 side
  sheds, barn 6 red barn, bulldozer, cone, pallets, delivery van). The 46 Sketchfab models need the product owner's API
  token: `SKETCHFAB_API_TOKEN=... python3 python/fetch_models.py`, or by hand: checklist in `godot/assets/models/DOWNLOAD.md`
  (product owner downloads the .glb from each page). Generator assignment confirmed by the product owner.
- **All 52 model files are in** (product owner ran fetch_models.py with their token; the script now waits and retries on
  Sketchfab's 429 rate limit). 148 MB of .glb; Godot's import (`--headless --import`, 39 s) extracts textures next to
  them and writes `.import` files.
- **The editor draws the downloaded models** (`Objects/AssetModels.cs`): the first model of each prefab in the manifest,
  loaded through Godot's importer (LODs, VRAM-compressed textures, one mesh shared by every copy), scaled uniformly into
  the prefab's game box, centred and standing on its bottom; objects under 2 m stop drawing beyond 150 m. Drawn models
  and shapes stay as the fallback. Not applied yet: rotations, cuts, recolours and the second models (barn side sheds,
  horse stable, three barns for Barn 5).
  First try loaded the raw .glb at run time (GltfDocument): no LODs, and the exit hung or crashed; replaced.
- `--build-asset-gallery` (`--gallery-copies N` for a stress test): every prefab with a model, sorted by size.
  `--fps-probe SECONDS` (with `--open`, `--cam`) prints the average and worst frame. Measured: one of each 240 fps
  (worst 7.8 ms); ten of each, 557 objects, about 5 M triangles: 180-220 fps (worst 8-14 ms).
- **Exit crash with big maps fixed:** raycast queries are now disposed (`using var`), and `App._ExitTree` runs the .NET
  garbage collector before quitting; with hundreds of objects, finalisers after the C# shutdown aborted the exit
  ("script_bindings" FATAL, core dump). Clean exits since.
- **Scale stretch on Ctrl** (product owner, was Shift; hints and `--test-build` updated). Ctrl is also the axis-toggle
  tap; a mouse press cancels the tap, so Ctrl + drag never switches the axis.
- **No auto landing:** flying into the ground no longer lands and switches to walking; the camera keeps flying and stops
  0.5 m above the ground (`FlyCamera.KeepAboveGround`, `FloorClearance`). `--test-round2` checks it.
- **White models fixed** (`AssetModels.FixMaterials`, once per model): Polyfork models keep their colours in vertex
  colours, which Godot's imported material ignored (white pallets, cone, Barn 6): now used. The bucket's file has no
  colour at all: painted the editor's bucket blue (`AssetModels.Paint`). Untextured pure white is toned to 0.86 so its
  shading shows. The fridge is a white fridge by design (looks plain: its open side faces away until rotations are done).
  Barn 6 now uses the cut-open copy (`*_open_sides.glb` wins over the original in a prefab folder).
- **Model scaling and turning** (`AssetModels.BestTurn`): before the uniform fit each model is turned in 90° steps so its
  proportions match the game's box. Upright models stay upright (only turned about the vertical); a model is laid down
  only when its height-to-width ratio is more than 3x off the box's (wrench, copper pipe, rake, squeegee). Comparing the
  fit error alone tipped the bulldozer, bucket and Barn 6 over. `Stretch` (barn_1, storage_pipe, copper_pipe) fills the
  box on every axis; `Stack` (pallets) stacks copies up to the box's height. `DSME_MODEL_DEBUG=1` prints each fit.
  Left: the wrench model lies at a slant in its file, so it stays small in its box; front/back (180°) is not guessed.
- **Review proposals applied** (`AssetModels.Layouts`, `Tint`): Barn 1 = metal barn stretched + horse stable hut beside it
  (-Y side quarter); Barn 2 flipped 180°; Barn 3 = red barn in the middle half + an open machine shed on each side;
  Barn 5 = three red barns side by side along Y, the middle one full height, the outer ones 78 %. Recolours: wrench,
  switch box, hanging lamp, big generator red; small generator yellow; inflatable barrier orange. Not done: the town
  square lamp's pole cut, the fridge door angle, the player figure's pose, car lighter grey, rake head grey.
- **Box markers (F2, `--box-markers`)**: thin see-through walls on each game object's box (editor only, not exported),
  coloured by side, with a legend bottom left: front +X green, back -X red, right +Y blue, left -Y yellow, wall side of
  wall-mounted objects purple, bottom grey. For the product owner's per-model playtest (size, turn, front).
- Asset gallery exported to SaveScenes (`asset_gallery`) and the test slot, for comparing the editor models with the game's objects in both editors.
- **In-game box corners (`--box-corners` with an export, `SceneExporter.BoxCorners`)**: four 1.5 cm black posts on the
  vertical edges of each game object's editor box, full box height, no collision, `FluxHide`. Dev aid for comparing the
  editor's box/model with the game's own object in play and in DrainSim's editor; off by default. Asset gallery exported
  with them to SaveScenes (`asset_gallery`) and the test slot (236 posts).

### Per-model review fixes (product owner's playtest of the asset gallery, 2026-12-12)
- **Fixed turns** (`AssetModels.Turn`, extra yaw after the automatic turn): windmill +90 (faced right/blue, now front/green),
  passenger van 180 (faced back/red), hydrant +90 (pumper nozzle to the left/yellow), site light -90 (lamps faced
  left/yellow, now front/green), squeegee 180 (blade to the right/blue), fridge -90 (opened to the right/blue; the game's
  opens to the back/red). Pumps (drawn model): hose stub moved to the left (-Y, yellow).
- **Wrench**: `AssetModels.Pre` straightens a model that lies at a slant in its file (wrench 41.1° about x, from the
  vertices' main axis; box then measured on the vertices), `Orient` gives a fixed turn as axis mapping
  (`"x>+Y z>-X"`: lying flat, head to the back/red). It now fills its box's length.
- **Fits**: `Stretch` adds Barn 6, bulldozer, flood light trailer (fill the box on every axis); `StretchLong` (rake) fills
  the box's longest side only. Barns are never tipped over by the automatic turn (Barn 6's roof faced the front).
- **Box sizes** (`data/prefab_sizes.json`): box pile measured from `BP_CratesPile_04` (86 x 125 x 54, was 120 x 80 x 80,
  i.e. turned 90°); clogged drain from the mud mesh at the template's mud scale (125 x 180 x 63, was 80 x 80 x 25);
  water vacuum 15 % bigger, drain grate 10 % bigger, hydrant 2.5 cm longer at front and back (in-game look). Existing
  placed objects keep their stored size, so the asset gallery's sizes were updated by hand (backup in its `backups/`).
- Barn 5 "six houses": the gallery had two Barn 5 objects 1 m apart; the second one is removed.
- **Safe invisible in game**: `BP_DS_Safe` has no mesh of its own (its children `BP_Safe01..03` add door, handles and
  lock only; the bodies `SM_Safe01..03` are plain meshes). Test scene `zz_safe_pipe_test` has the variants.
- **Copper pipe invisible in game**: exported at scale 0.01 after an earlier "100x too big" sighting; test scene has
  0.01, 0.1 and 1.
- Not done: construction light needs a different model (later); the fridge model's door looks wrong (model geometry).
- **Second in-game round (2026-12-12):**
  - `Prefab.GameYaw`: the exported actor is turned that much more about its own up axis (quaternion product). Fridge and
    water vacuum use 180 (their meshes face -X); their measured boxes in `prefab_sizes.json` are mirrored into the editor's
    frame. Editor fridge model now opens to the front (Turn +90).
  - Wrench box measured from `BP_Interaction_Wrench` (42 x 4 x 11: on its edge); model `Orient` "y>-Y z>-X" (jaw up,
    head to the back). Vacuum 10 cm wider; grate another 10 %; clogged drain box 100 x 130 x 35 (estimate, the
    measured mud was too big).
  - Construction light drawn with the site light's model (`AssetModels.ModelOf`; the game's look the same).
  - Water tank: its file name has "²", which `FilesFor`'s spelling dropped, so the drawn tank showed; a folder's only .glb
    is now used as a fallback. Never tipped over.
  - Copper pipe (0.1, 1) and safe (body `SM_Safe02`, door `BP_Safe02`, both) variants were added to the exported gallery
    and test slot by a scratch script (in a line towards -X from the originals, each with a 2 m post); the
    `zz_safe_pipe_test` scene was not found by the product owner.
- **Barn outlines map** (`--create-level "Barn outlines:0" --superflat --build-barn-outlines`, project `barn_outlines`):
  the six barns in two rows of three, all facing +X, each with the 12 edges of its editor box as 3 cm black blocks
  placed in the editor (ordinary objects, not blocking water; solid in game). Exported to SaveScenes (`barn_outlines`)
  and the test slot, for checking in game that each barn fills its box. The test slot no longer holds the asset gallery.
  A leftover `SceneExporter.BoxOutline` line from an abandoned export-side attempt was removed from `EditorScreen.cs`.
- **Barn outlines with the game's walls and doors:** `python/barn_markers.py` (needs the dev folder's pak readers)
  measures each game barn blueprint: wall corners = footprint of the wall meshes' vertices in the lowest metre (roofs,
  windows, doors, interior left out), doors = each door leaf's hinge (component origin) and height. Saved to
  `godot/data/barn_markers.json`. `--build-barn-outlines` adds green 5 cm posts on the wall corners and brown 8 cm posts
  on the door hinges, with a bar over each pair of hinges on one wall line up to 8 m apart. Project `barn_outlines_2`
  (160 objects; `barn_outlines` is the first version without them), exported to `barn_outlines` and the test slot.
- **Barns fitted to the game's buildings, checked with the editor bridge (2026-12-12).** Method: copies of the scene
  with the viewport `Camera` set (`zz_cam_b*` in SaveScenes, scratch script) open in DrainSim's level editor at that
  view (`editor.py open`), and our editor shoots the same view (`--cam`); side by side in `docs/barns_game_vs_editor.png` (local only, not committed).
  Regions in `AssetModels.Layouts` come from each blueprint's parts (positions and mesh boxes, roofs/walls/sheds):
  - Barn 1: metal barn along Y (door end +Y), wooden stable as the open shed at the front (+X), a small one at the +Y end.
  - Barn 3: red barn along Y, open shed at +X right of the middle, one at -X flush with the +Y end.
  - Barn 4: one barn on the measured walls (stretched; was small on its model's 14 m grass plane, now hidden by `Hide`).
  - Barn 5: three red barns side by side along X, each along Y with doors to +-Y, middle one taller. Not drawn: the
    game's small lean-to at the +Y end.
  - Barn 6: the walls are 20.5 m of the 32 m box (a light blocker reaches -Y): the model fills only the walls.
  - `Part.Orient` gives one part a fixed turn; `Hide` drops model nodes by name (Barn 4 grass, red barn decorations).
  Box sizes are unchanged (they hold swung-open doors and helpers; changing them would rescale placed barns on export).
- **In-game check of the barn markers (level editor via bridge, close-ups from outside each barn):** posts made 15 cm,
  wall corners black, door hinges white (green/brown 5-8 cm ones did not show). The corner posts stand on the wall
  corners of Barns 1, 2, 3, 5, 6 (Barn 1's +X corners mark the front shed, its footprint is L-shaped). Barn 4 sat
  2.7 m further to -X in game than its parts list says (top view and door view agree): its box in `prefab_sizes.json`
  and its markers are shifted -270 in X (offset only, size unchanged, so exports do not rescale). After that, its
  corner posts sit on the side storages' corners and the white door frames frame both doors. Camera scenes deleted.
- **Barn review round 3 (2026-12-12):** Barn 1's metal barn turned 180 (`Orient "x>-X y>+Y"`, door end to -Y); Barn 3's
  three buildings and Barn 5's three barns each turned 180 in place; Barn 2's model yaw 270 (its side that faced the
  back/red now faces right/blue). **Barn 6 box re-measured** without the light blocker (walls, roof, doors:
  -679..698, -1063..1054, -4..992; was 32 m long). `Prefabs.OldSizes` + `PlacedObject.FromJson`: a loaded Barn 6 that
  still has the old default size gets the new one (both export at scale 1); a resized one keeps its size. Checked in
  the level editor (bridge): the new box fits the game's Barn 6 (`docs/barns_check_*.png`, game vs ours).
- Barn 2 "sits too low" (our editor): not in the ground (the model's lowest point is 0.5 % below its floor, about 2 cm);
  after the 90° turn its proportions no longer matched the box, so the even scale left it squat beside the game's barn.
  Now stretched onto the measured walls (x -730..1621, y -1442..1504) like the other barns.

### `--test-round1` "remove water" failure fixed (2026-12-12)
- The test took the screen centre once at its start (window 1280 x 720 -> 640, 360); on the product owner's display the
  window then grows to 2304 x 1296, so the aim pointed beside the filled room and `AimedWater` found nothing (the
  previous commit failed the same way). Round 1 now works the centre out from the current window size each time.
  All five tests pass (round 1, round 2, build, wheel, delete).
- Test setup note: `--projects` needs a folder *of* projects (`<dir>/<project>/level.json`), not a project folder.

### To do (product owner, 2026-12-12)
- **Player start slab: done.** Our editor draws the concrete spawn pad the export puts under the player
  (`SceneExporter.SpawnPadSize/Thick`, 2.4 m square, 30 cm, top 5 cm above the feet).
- Player start model: left out for now (product owner); the manifest has one (`player_start`, pose change still open).
- Construction light: a different model later (for now it borrows the site light's).

### Refactor (2026-12-12)
- `AssetModels`: the ten per-prefab tables (Layouts, Stretch, StretchLong, Pre, Orient, Turn, Stack, Paint, Tint, Hide,
  ModelOf) are one `Looks` table of `Look` records (parts, fit, turns, recolours, hidden parts, stack, borrowed model).
  Checked: all 69 fits of the asset gallery and the barn map print the same numbers before and after
  (`DSME_MODEL_DEBUG=1`). Unused `Enabled` and `FileFor` removed.

- **Prefab icons** (2026-12-12): `--render-icons res://assets/icons` (with `--open <project>`) renders every prefab's editor
  look to `godot/assets/icons/<id>.png` (EditorScreen.Icons.cs); PrefabIcon draws those, falls back to the drawn pictures.
  Re-run after model changes. storage_pipe.png is cropped from a showcase screenshot (--cam -1450,-3420,-3110,18,-16) and skipped by the renderer.
  `--prefab-menu` opens the prefab menu (for --ui-shot).
- **Paint material textures** (2026-12-12): `PaintMaterials.cs` gives building pieces CC0 Poly Haven textures
  (godot/assets/textures/<material>/, credits in CREDITS.md; picked by the product owner: concrete_floor_02, grey_plaster_02,
  rock_boulder_dry, dirt, forrest_ground_01, plastered_wall_05 for the four colours, tinted). Metal: smooth shiny procedural
  (no texture yet; owner wanted smoother/shinier than Poly Haven's). Test map: `--create-level "Materials:0" --build-material-test`.
  Note for shots: walls seen from their shaded side look blue (sky light only).

### Performance pass (2026-12-12)
- `ObjectLayer.Rebuild` is incremental: objects keyed by their look (`LookKey`: prefab, size, material, text, settings, F2 markers); unchanged ones are only moved, nodes of removed objects are reused for look-alike new ones (undo), only the rest is built.
- Selection/hover glow is a shared additive `MaterialOverlay` (no rebuild); `Glows()` reads the entry state.
- Materials shared: `ObjectLayer.Shared` cache, `PaintMaterials.Make` cached per (paint, colour) — callers must not change them.
- `AssetModels`: each (file, look) prepared once (Strip/Keep/Clip/Cut/Morph/Recolor) and `Duplicate()`d per object.
- `DirtAreas.Rebuild` keeps area meshes+trimesh colliders whose shape and tops are unchanged, and stroke tube meshes. Water still rebuilds fully on a dirt change (cheap).
- `--test-build`, `--test-delete`, `--test-wheel` pass. Exit "leaked" messages come from the static caches.
- Test findings list: `docs/test-findings.md`.

### Controls rework (2026-12-12, product owner's choices)
- "Hold right to look" (classic) removed: the mouse always looks (`MouseLook` is a const).
- Alt no longer frees the cursor; the HUD's Undo / Redo / Clear dirt / Map settings buttons are gone. **E (hold)** opens an action ring like Q: Map settings, Clear dirt, Test in game, Finish level. Undo/redo are Ctrl+Z / Ctrl+Y only. Needs chips are no longer clickable.
- Fly: Space up, Shift down (E and C no longer move). Speed ramps from `FlySpeedMin` to `FlySpeedMax` over 2.5 s while a move key is held (Setup: "Fly speed at start" / "after 2.5 s"; defaults 5 / 40). Ctrl held stops movement (shortcuts); Ctrl fast-fly and Alt+wheel speed removed.
- Removed: the Ctrl axis tap (the wheel turns yaw / scales all sides; hold X/Y/Z for one axis; Move arrows follow the object's axes), double-Space walk toggle (F only), Backspace delete (Del only), Shift+click add to selection.
- Added: box select in the Select tool (`EditorScreen.SelectBox.cs`, like the water box: hold left and sweep, corner at most 5 m ahead, selects every object whose position is inside the ground rectangle); numpad 1-9 picks hotbar slots; Enter / Esc leave a text field.
- Tests: new `--test-controls`; `--test-fly` prints the ramp. `--test-controls`, `--test-fly`, `--test-wheel`, `--test-build`, `--test-round1` pass.

### Open points round (2026-12-12, product owner's choices)
- Key list: only the current tool's keys; F1 toggles the full list (H still hides it). Needs chips live inside the top-left panel under the title (`HFlowContainer`, flat `NeedGlyph` symbols, bigger text; no longer buttons).
- Prefab menu: the group list scrolls, so the menu fits a 900 px window.
- First-start tour (`EditorScreen.Tour.cs`, 4 cards; `TourSeen` setting; Esc menu "Show the tour"); not shown in command-line runs.
- Ctrl+D removed (Duplicate is in the Q ring). Undo/redo restore the selection (`Snapshot.Selected`).
- Selection / hover: green outline (grown back-face shell as `MaterialOverlay`), hover thinner.
- E ring also has Hide selection / Show all / Lock selection / Unlock all (`PlacedObject.Hidden/Locked`, saved in level.json, still exported; hidden or locked objects can't be picked or box-selected).
- Export: owner mark `<scene>.dsme` (project `Id`) decides whether "Replace scene?" asks; scene names checked against Windows rules; player start and truck spawn export only their turn.
- Water meshes cached by (body, all bodies, ground under it); sweep previews (water box, dirt area) rebuilt only when they change.
- Save: newer `format` refused on load; one save-failed dialog on close; export reported ok when only the later save failed. Text edits refresh the object; prefab search waits 150 ms.
- Icons touched up by `DrainSimMapEditor-dev/icon_touchup.py` (storage pipe cut out, light rims on dark icons, thicker thin lamps, glow behind the two lights, green/red dot on the tanks). **A new `--render-icons` run overwrites them**: run the script again afterwards (input = the rendered PNGs).
- Tests passing: `--test-controls`, `--test-wheel`, `--test-build`, `--test-round1`, `--test-round2`, `--test-delete` (on a copy of the "test" map).

### E settings dialog, position bubble, blue dialogs (2026-12-12)
- The E ring is gone. E opens "Object settings" (`EditorScreen.ObjectSettings.cs`) for the aimed object (or the selection): position, turn, size, texts, game settings, material, water, Hide / Lock / Delete. The old top-right props panel lives inside that dialog (`_props`).
- Esc menu: Map settings, Test in game, Finish as before, plus Show all hidden, Unlock all, Clear dirt, Show the tour.
- Top right: a position bubble (tool, aimed point, selected object, metres in game axes) and the key bubble under it.
- Dialogs: blue theme (`UiTheme` Window/AcceptDialog/ConfirmationDialog styles; `_ui.ChildEnteredTree` gives every dialog `UiTheme.Shared`).
- Outline: a shader that grows the shell along the direction from each mesh's origin (continuous, so no gaps at box corners); not yet seen on screen.
- New flag `--object-settings` (with `--select N`) for screenshots of the dialog.
