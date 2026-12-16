# Handoff: DrainSimMapEditor (DrainSim level editor)

Last updated: 2026-12-15. Compacted on that day from a 1,900-line round-by-round log into the current state. The full log
(every feedback round, experiment and rejected idea) is in git: `git show 19e8a20:docs/handoff.md`. Commit messages carry
the details of each change since.

## Goal
A standalone level editor for DrainSim (Steam appid 2963800, UE 5.6) for Linux and Windows. It writes the same scene files
DrainSim's own level editor writes, so players build levels faster and with more freedom: terrain, pre-filled water,
puzzle gates, batch placement. A human product owner sets the direction, decides what gets built, and tests every feature
in the real game. Public repository: https://github.com/Sejiko/DrainSimMapEditor.

## Product decisions (user)
- **One folder setting:** the user picks the DrainSim install folder; everything else is derived from it (manual override
  only as a fallback). Linux/Proton: `<library>/steamapps/compatdata/2963800/pfx/drive_c/users/steamuser/Documents/DrainSim/SaveScenes`
  and `.../AppData/Local/DrainSim/Saved` (`<library>` = the folder above `steamapps/common/DrainSim`). Windows:
  `%USERPROFILE%\Documents\DrainSim\SaveScenes` and `%LOCALAPPDATA%\DrainSim\Saved`. Nothing hard-coded.
- **Output = SaveScenes.** Publishing goes through the game's own editor (upload screen `WBP_UploadToWorkshop`); the editor
  has no workshop upload. Exception: "Test in game" exports into the editor's own test-slot workshop item (below).
- **No game assets, no other players' content.** Workshop maps are used for structure only (which classes and settings
  exist, which values work); their files are never copied, shipped or committed. Game meshes are not shipped either; the
  editor draws its own models (free CC0 / CC-BY models, credited in `CREDITS.md` / `godot/assets/models/REFERENCE.md`).
  Landscape *heights* decoded from the user's own install are shipped (user's decision 2026-12-09); textures are not.
- Stack: Godot 4.7.2 .NET (C#). Unreal for the editor was rejected (can't open cooked assets, huge toolchain).
- Models: search free models first and show candidates; draw an own model only when nothing fits.

## Folder layout
| path | what |
|---|---|
| `godot/` | the editor (Godot 4 .NET project, main scene `scenes/App.tscn`) |
| `run_tests.sh` | runs the self-tests (see "Tests") |
| `tools/` | local Godot 4.7.2 .NET download (SHA-512 checked); git-ignored |
| `docs/features/` | one feature file per point of `Fixes.md` (2026-12-15 round), index and decisions in its `README.md` |
| `docs/` | this file, `ui-spec.md` (UI plan, phases 1-4), `asset-survey.md`, `map-creation-test.md` (product owner's by-hand test, 13 steps), `test-findings.md` and `ux-issues.md` (open lists), `test-slot-workshop.md`, `feedback-round-1.md` |
| `python/` | local-only helpers, git-ignored: `models_manifest.py`, `fetch_models.py`, `barn_markers.py` |
| `../DrainSimMapEditor-dev/` | **outside the repo, never published:** Python prototype and format modules, pak readers (`pak_index.py`, `mesh_vertices.py`, `measure_prefabs.py`, `bp_bounds2.py`, `extract_landscapes.py`, `extract_object_templates.py`, `make_preview_cards.py`), the game bridge (`python/bridge/`), `icon_touchup.py`, Barns backups, in-game previews |
| `~/Documents/DrainSimMapEditor/projects/` | the product owner's level projects (`<slug>/level.json`) |
| `~/Documents/DrainSimMapEditor/water-tests/` | bigDam water experiments: map generators, removed dev code (`EditorScreen.DevWater.cs`), backups |

## Build, run, test
- Build: `cd godot && dotnet build`. Godot does not rebuild C# when started from the command line.
- Run: `tools/Godot_v4.7.2-stable_mono_linux_x86_64/Godot_v4.7.2-stable_mono_linux.x86_64 --path godot -- <flags>`.
  The product owner usually runs it inside the Godot editor's Game tab (embedded: no fullscreen, so F11 only explains how).
- App flags: `--screen start|setup|browser|create`, `--open FOLDER`, `--create-level "Title:N"` (+ `--superflat`),
  `--projects DIR` (a folder *of* projects; also stops settings.json from being written) and `--scenes DIR` (this run only),
  `--level N` / `--dirt x0,y0,x1,y1[,raise]` / `--sphere x,y,z,r` (temporary level), `--fill-water x,y,depth` (Water tool fill at an Unreal spot, saved; runs before `--export-scene`), `--export-scene NAME`,
  `--export-test-slot`, `--test-slot ID`.
- Pictures: `--shot out.png [--size WxH] [--cam x,y,z,yaw,pitch] [--shot-ui]`, `--ui-shot out.png`, `--tab [--tab-group G]`,
  `--wheel [--wheel-at x,y]`, `--select N [--move-tool|--scale-tool]`, `--tool NAME`, `--object-settings`, `--prefab-menu`, `--finish`,
  `--tutorial-page N`, `--esc`, `--map-settings`, `--box-markers` (F2: object boxes coloured by side + frame rate).
- Dev aids: `--render-icons res://assets/icons` (then run `icon_touchup.py` again: a render overwrites the touch-ups),
  `--fps-probe SECONDS`, `--box-corners` (black posts on each game object's box in the export), `DSME_MODEL_DEBUG=1`
  (prints every model fit), `--list-screens`.
- Test-map builders (`EditorScreen.TestMaps.cs`, `EditorScreen.Showcase.cs`; use with `--create-level "Name:0"`):
  `--build-showcase`, `--build-gallery`, `--build-asset-gallery [--gallery-copies N]`, `--build-model-reference`,
  `--build-open-models`, `--build-barn-outlines`, `--build-material-test`, `--build-blocker-test`, `--build-dam-breach`,
  `--build-floor-probe`, `--build-practice` (the map-creation-test reference "Flooded workshop"). Builders clear the dirt
  first. Careful: an editor window left open on a level saves its own copy over the project.

### Tests
- **`./run_tests.sh [--no-build] [test ...]`**: builds, then runs the ten PASS/FAIL self-tests side by side, each in its own
  window and `--projects` folder: `round1 round2 build pipe delete wheel controls water-sweep dirt-delete rename brush gizmo`. One line per
  test, failing checks under it, exit 1 on failure, about 7 s in all. `delete` and `wheel` run on a copy of the `test`
  level from the projects folder in settings.json (or `$DSME_TEST_MAP`). Logs: `$DSME_TEST_OUT`, else a new /tmp folder.
- Self-test runs use 600 physics ticks a second and no vsync (`App.IsSelfTest`, `App.SpeedUpSelfTest`): most checks wait for
  physics frames. Before: 111 s for all 16 flags in a row (round2 9 s alone, now ~4 s).
- Print-only diagnostics, not in the runner: `--test-fly`, `--test-walk`, `--test-climb` (these three count frames as time,
  so they keep the normal rate), `--test-stack`, `--test-dirt-drag` (adds no area since 2026-12-10), `--test-water-lag`
  (profiles the water tool on an opened level), `--probe-dirt`. `--test-tools` is broken (throws on an empty list at its
  first click, EditorScreen.cs ~line 970) and replaced by `--test-build`.
- Test code: `EditorScreen.Test*.cs`. Tests feed real input events (`_aimOverride`, `_testLeftHeld`, `_focusLost`); read the
  screen centre from the current window size each time (the window can grow after start).
- **Failing as of 2026-12-15:** `--test-wheel`, 2 checks ("holding left on a wall makes a copy beside it", "captured: the zoop
  placed a row"), probably out of date after the 0.3 s zoop hold and the Move/gizmo grab changes. Known flake: the build
  test's "dirt aimed at the sky" failed once.

## Game facts (confirmed unless marked)
### Paths
- Editor scenes: `<SteamLibrary>/steamapps/compatdata/2963800/pfx/drive_c/users/steamuser/Documents/DrainSim/SaveScenes/`.
- Workshop items: `<SteamLibrary>/steamapps/workshop/content/2963800/<item id>/`. Voxel saves: `.../AppData/Local/DrainSim/Saved/SaveGames/`.
- DrainSim's settings: `Saved/Config/MenuSystemConfig.json` (`FieldOfViewHorizontal: 90`, `DisplayAspectRatio: 16:9`).
- The level editor is the launch option `DrainSim.exe -DrainSimEditor` (`-applaunch 2963800 -DrainSimEditor`); there is no
  way into it from the game's menus.

### Scene format
| file | content |
|---|---|
| `<name>.json` | actors (static meshes, gameplay blueprints), camera, materials |
| `<name>_voxel.sav` | diggable dirt: GVAS save holding a zlib-compressed Voxel Plugin world |
| `<name>_Ground.exr` / `_Height.exr` / `_Velocity.exr` | water-sim start state, 1024², float RGBA, uncompressed. Velocity R,G = flow (0.5 = still), B = depth (uu) |
| `<name>_Thumbnail.jpg` | menu picture (exported 1920 x 1080, optional badge "Made with DrainSimMapEditor" bottom right) |
| `<name>_minimap.jpg` | 1024² top-down map (without one the game shows an old picture) |

- **Coordinates:** 1 voxel = 30 uu; voxel (0,0) = world (0,0); voxel z 0 = world z -3195; default dirt surface voxel z 0.304
  (world about -3186). EXR pixel = 511.5 + world / 15 (±7680 uu = the voxel world, image y grows with world +Y; was 15.36 until 2026-12-15, see Latest work). Capture value =
  world z + 1741; `Ground.exr` stores 4491 − capture. Minimap pixel = 511.5 − world / 29.297 on both axes (+X left, +Y up).
- **Build area:** dirt, digging and standing water only work in the 153.6 m square in the middle (voxel world 512 x 30 uu);
  the base world's landscape spans ±25200 uu. The editor draws a red border. The dirt square is smaller than the voxel grid
  near its corners.
- **Voxel save rules** (found by bisection, user-tested): write a **full** save (all 32768 chunk records, chunks 16³, Morton
  order over the 32³ chunk grid: bit b of x, y, z -> bits 3b, 3b+1, 3b+2; layers -8/8 explicit) inside the **old-format GVAS
  wrapper** shipped as `godot/templates/voxel_template.sav` (2174 bytes; build byte 87; the current game's
  `default_voxel.sav` has a newer wrapper announcing a layout with a material block, and our data then shows nothing). Sparse
  saves show nothing. Values int16: negative = solid, positive = air, -32768 = untouched; a real 3D distance field, about
  8191 per voxel (`VoxelWriter.SetDistance`). Open: writing the newer layout.
- **Dirt in game:** spheres dig like the game's own dirt; digging removes the connected dirt above the dug spot (the water sim
  has one ground per position), so stacks collapse; overhangs from spheres are "close enough". Plain columns (no side
  gradient) come out in one dig = fast removable walls (Block mode). The game draws dirt near the landscape with the
  landscape's material. The game draws our dirt `DirtLift` = 15 uu higher than objects are placed (closes wall gaps).
- **Superflat base floor:** -3200 uu (`GameUnits.BaseFloorZ`), orange-sand tiles.
- The game rounds nothing: 93 actors at odd positions, sizes and angles round-tripped exactly through its editor.

### Water
- Start state = Pools 2 format: dry pixel `Height` = ground; wet pixel `Height` = ground + depth + 9, `Velocity.B` = depth.
  The game builds the start water from **its own ground + B** and ignores our `_Ground.exr` as ground. Rejected: flat-base dry
  Height, moat style (depth 0), timed sources pouring from above.
- The water grid is 15 cm (was taken as 15.36 cm until 2026-12-15). Deep water passes 30 cm walls and thin blockers: defaults are Wall 60 cm thick, Water blocker
  1 m x 4 m (Finish warns below that). Wall faces off the grid or turned make the start spill; Snap puts water-blocking
  pieces turned in 90° steps on the grid (`EditorScreen.WaterGrid.cs`; wall 405 x 60 x 300, floor 405² x 20: whole 15 cm pixels).
- **Volume limit:** one basin 52.2 x 52.2 m, 50 m deep (about 136,000 m³) started without spikes (`WaterLayer.VolumeLimitM3`;
  warning after fills and in Finish). Unknown whether the limit is per body or per level.
- **Water source** `BP_DS_WaterSource`: Mode 0/1/2 = Add/Set/Adjust (`BE_FluxMode`), box area from its scale. Add spreads from a
  round patch; Set holds its patch at a level = Intensity, which is an **absolute capture height** (world z + 1741), not a
  depth (so the Flood inflow's "level" is absolute too). Negative Intensity drains, and in Add mode it removes the whole water
  column at its spot whatever its Z (a drain high on a wall empties the lake). Duration -1 = forever; `DelayAtStart`; Velocity
  pushes. Untested: Set/Adjust with a positive level at drain height.
- **DrainSim only loads a level that has water** (standing water, a source or a flood inflow); a level without a goal over
  water hangs on "Loading Meshes...". The exporter adds a hidden never-met goal pit in the far corner when no goal is placed.
- **Goal** `BP_MeasureVolume`: AreaSize = half size, `MaxHeight` = start level, `TargetHeight` = goal, `ScanSize` = AreaSize /
  151.7, tags `CheckWaterHeight`, `FluxHide`, `Objective`. It reads the water height at measure points over its footprint;
  the box height probably does not matter. Reward: $50 per goal.
- Flood zone has no water logic (minimap only). Water blocker = `/Engine/BasicShapes/Cube` (100 uu, centred). `FluxHide` on a
  mesh = the water sim ignores it (else it counts as ground); pipes need FluxHide plus an open dirt slot beneath.

### Actors and objects
- Clone templates (`godot/templates/objects.json`) made from the game's own saves; set `CollisionProfileName` `BlockAll`
  where workshop copies carry `NoCollision`. Trick: leave `Tags` out and DrainSim's editor fills in a blueprint's default
  tags when it saves the scene.
- Pick-up needs tags: `Pickup, ToolMinimap, <kind>, WorkTools, NiceInteractable` (pumps / generators also `FluxHide`).
  Confirmed pick-up: pumps MK2-4, small generator, water vacuum, squeegee, shovel, wrench, inflatable barrier. Sandbag is a
  prop (empty tags). The site light has no power cable in the current game (E turns it on).
- Player start: its rotation is ignored (the player always faces +X); it spawns before the voxels are built, so the
  exporter puts a concrete spawn pad (2.4 m, 30 cm, top 5 cm above the feet) under it.
- Truck `BP_VehicleLoader`: 20 uu above a free spot; the van and its area lie along the loader's own X. Area
  X -7.8..+6.8 m, Y -3.15..+2.15 m (`SceneExporter.VehicleArea*`), kept free of dirt.
- Player: jumps 0.85 m (0.75 m block yes, 1.0 m no), climbs ledges up to 1.6 m (ALS v4 mantling).
- **Blockers:** player blocker needs `CollisionProfileName: "Pawn"`. The shovel's dig trace runs on the **Pawn** channel, so a
  walk-through no-dig zone is impossible: Dirt blocker = BlockAll box clearly bigger than the dirt (solid, not climbable);
  No-dig plates (stuck 10 uu off the surface, overlapping) mostly hold. `NoPlace` tag = no placing of hoses/cords/barriers;
  hose blocker (`BP_NavMeshBlocker`) also blocks power cables.
- **Climbable dirt:** only dirt balls climb well. Ladder and Climb rungs = dirt balls r 30 cm, 65 cm out, 1.1 m apart
  left/right, tops at 1.3 m then every 1.8 m, each with a 70 cm BlockAll core (bottom one doubled at 45°) so a dug ball
  keeps a foothold. Ladder not yet tried in game.
- **Hint text is not supported by DrainSim** (always "example hint"); the hint area is marked `NotInGame`.
- Drain grate: `BP_Grate` is only the openable grate; our template carries a sink (Intensity -40) as an attached actor.
  Clogged drain = `BP_FluxNiagaraActorMud` + grate cover mesh. Leak = `BP_FluxNiagaraActor_Fountain` (repair with wrench + F).
- Dam breach `BP_DamBreachActor` (BreachTime) removes walls tagged `BreachActor` (works in game).
- Lamps follow day and night; the switch box (`BP_UtilityBox`) only switches the Quiet point/spot lights. Lamp templates are
  guessed (class only). `BP_StreetLight` has a variant enum (Default, Double, TelephonePole), not exposed.
- Weather: `E_Weather` 0 ClearSkies … 12 SnowLight (`Weathers.cs`); thunderstorm RainParticles/ThunderLightning/Wind 10/10/10
  (seen), the rest guessed. Not exposed: `TimeOfDay` (820-1910 seen), `WaterTypes` (`E_WaterTypes`), rating min/max.
- Safe: `BP_DS_Safe` has no body mesh; the export adds `SM_Safe02` beside it. Copper pipe scale (0.01 vs 0.1 vs 1) to check.
- Collision channels (DefaultEngine.ini): Tool (GameTraceChannel1), Interactable (2), LookAtTrace (3), Vaultable (4),
  QuietGizmo (5), SceneThumbnails (6).

### Base worlds and packages
- `BP_EditorStreamLevelLoader` `Level` 0-7 (0 blank, 1 flat grass, 2 hills, 3 = 2 + trees, 4 higher hills, 5 rough hills,
  6 crater basin, 7 = 6 + trees) and `Background` 0-2 (1/2 distant 2D backdrop, 3 = empty void). Story levels can't be loaded
  through `CustomLevel` (probably needs a mounted `.pak`).
- Paks: 23 `pakchunk0*-Windows.pak`, version 11, index not encrypted, Oodle-compressed; cooked with unversioned properties
  (no names: sizes come from vertex buffers, `mesh_vertices.py`). Landscapes: `godot/data/landscapes/level1..7.r16` +
  `landscapes.json` (505 x 505, ±25200 uu, z = -3140 + (h − 32768) · 100/128). No Oodle decoder ships (no licence).

### In DrainSim's own editor
- Load a scene after a restart or another scene: it carries water and terrain over and rewrites a scene's EXRs on load.
- Save As of an unedited scene wrote **no** `_voxel.sav` and lost our dirt (open: dig once before saving?). Its saves drop
  hint text and set water/hose blocker collision to NoCollision. Retry on the result card reloads the scene files.
- The New Scene template has a forever water source and a goal met at once: remove both in test scenes.

## Editor (godot/scripts)
- `App.cs` screens and flags; `AppSettings.cs` (user://settings.json); `LevelProject.cs` (`projects/<slug>/level.json`
  format 1, `thumbnail.jpg`, `preview.jpg`, `backups/`; newer formats refused; unreadable entries kept on save).
- `EditorScreen*.cs`: the editor (partial class): `Tools` (tools, input, placing, water/dirt tools), `Handles` (gizmos),
  `SelectBox`, `ObjectSettings` (E dialog), `MapSettings`, `Required` (needs bar), `Finish` (finish level, photo, export,
  tutorial), `WaterGrid`, `Icons`, `Tour`, `Showcase`, `TestMaps`, `Test*`.
- `DirtAreas.cs` (areas, spheres/strokes, columns, map border, superflat grid, undo snapshots), `WaterLayer.cs` (bodies,
  fill, previews, volume), `Landscape.cs`, `FlyCamera.cs`, `WorldCoords.cs` (UE cm Z-up -> Godot m Y-up, not mirrored),
  `GamePaths.cs` (all paths from the DrainSim folder; `TestSlotItem` = 3853867804), `BaseWorlds.cs`, `Weathers.cs`.
- `Objects/`: `Prefabs.cs` (catalogue, groups, Advanced, Legacy), `PlacedObject.cs` (UE transform, FRotator/FQuat), `ObjectLayer`
  (+ `.Details.cs` drawn models), `AssetModels.cs` (downloaded models: `Looks` table of fits, turns, recolours, cuts, stacks),
  `PaintMaterials.cs` (Poly Haven textures), `Slabs.cs`, `ZoneSymbols.cs`.
- `SceneExporter.cs` + `Formats/` (`VoxelWriter`, `ExrWriter`, `GameUnits`): export to SaveScenes or the test slot; backs up
  replaced game files to `user://export_backups/` (30 kept); owner mark `<scene>.dsme` decides whether "Replace scene?" asks.
- `Ui/`: `UiTheme` (built in code; every root under a CanvasLayer sets `Theme = UiTheme.Shared`), screens, `PrefabPictures`,
  `Badge`, `WorldPreview`.
- Data: `data/prefab_sizes.json` (measured boxes under `"prefabs"`; hand edits for truck, grate, lamps, barns, fridge: re-running
  `measure_prefabs.py` / `extract_object_templates.py` would drop them), `data/barn_markers.json`, `data/previews/`,
  `assets/models/` (52 models, `manifest.json`, `REFERENCE.md`), `assets/icons/`, `assets/textures/`. Release note: `.r16`,
  `.json` and preview images are read as raw files; the export preset must include them.

### How the editor works now (product owner's choices)
- **Camera:** mouse always looks (captured); Space up, Shift down, WASD by key position; fly speed ramps from min to max over
  3.5 s (settings, defaults 5 / 40); F walks (capsule 1.8 m, eye 1.65 m); flying stops 0.5 m above the ground. FOV keeps
  the vertical angle like the game (default from the game's settings). Background window: at most 20 fps.
- **Tools:** Q held opens the toolbelt (release or click picks; acting only on the next click in the world); G toggles Snap;
  Tab prefab menu (search, groups, Advanced toggle, 1-9 assigns hotbar); hotbar 1-9 / numpad, Ctrl+wheel scrolls; middle
  click takes the aimed prefab; E opens the aimed object's settings (Hide / Lock / Delete inside; hidden or locked objects
  read-only); Esc menu: Map settings, Test in game, Finish, Show all hidden, Unlock all, Clear dirt, tour; F1 full key list,
  H hides it; Ctrl+Z / Ctrl+Y (undo keeps the selection); Del; F11 fullscreen; box select in the Select tool.
- **Placing:** snap 0.5 m; edge, corner, stack and face snapping for building pieces; placing on a wall's side centres on the
  aimed spot; **zoop** rows only after holding 0.3 s (any axis, follows the cursor); rotation 10° with Snap, 1° without; a freshly picked piece keeps its broad side to the player (90° steps) until the wheel turns it (3.1).
  Sticking objects (leak, spot/point light, plates, rungs), standing ones (cones), wall-mounted ones (switch box; town square
  lamp with its +Y face on the wall).
- **Move / Rotate / Scale:** a press on an object selects it, holding 600 ms grabs it (the grabbed point stays under the
  crosshair; looking down sets it down on what is below; wheel pushes / pulls). Gizmo arrows choose their ends on a click
  (red right, green towards the player, blue up) and do not flip while walking or dragging; Move and Scale gizmos sit where
  clicked, Rotate's in the middle; a press at the gizmo's middle grabs the object. Rotate turns about fixed world axes;
  Scale uses the object's own axes, Ctrl + drag stretches one side, the white arm scales all sides.
- **Paint:** the wheel picks a material (textures in `assets/textures/`), a click paints, a middle click copies.
  **Duplicate:** holding left on an object makes a copy beside it that moves like with Move. **Delete:** a click removes
  the aimed object (or the water / dirt in front of it).
- **Dirt** (wheel switches modes): Area and Block (swept; the corner reaches at most 5 m ahead; the wheel sets the height in
  0.5 m steps while sweeping), Brush (spline stroke placed on release; holding still builds up; + / - size), Blob (one ball,
  B sinks it). Delete / right click removes the aimed water, ball / stroke or area.
- **Water:** a click fills the enclosed room (flood fill over voxel columns, stops at water-blocking pieces; refuses at the
  map edge or 40,000 cells; live preview); a sweep makes a fill clipped to a flat box whose corner follows the aimed ground at any
  distance (sky keeps the last corner; wheel = depth; with Snap spike to spike). Water drain = a box scaled like a hitbox with touching round patches inside, exported one drain each. Wall pipe
  (hollow, made of wall slabs) and Spillway drain (slab funnel with a drain in its throat) are new; not yet tried in game.
- **Needs** (player start, truck spawn, goal) in the top panel; Test in game refuses without water and lists what is missing.
- **Export water images** (`SceneExporter.WriteImages`), each rule from an in-game finding: ground per pixel = landscape
  (dry landscape pixels 100 uu lower, `LandDrop`, against films on slopes) or dirt + DirtLift; water-blocking pieces raise
  the ground to their top (`RasterTop`, bottom-up; a piece only "hangs" if its bottom is above nearby standing water); pixels
  under a piece get the water surface on the inner side; **no margin at pieces on the water grid (water touches their face, 2026-12-15; not yet played); dry margin next to every other piece reaching over the surface = a fifth
  of the deepest water within ~3 m (min 46 cm, max 5 m)** only at turned pieces; off-grid pieces in 90° steps: only partly covered pixels dry (a 1 m gap exploded, 2 m held); turned pieces keep a 2-px dry
  strip; wet/dry decided per pixel.

### Models
- `python/models_manifest.py` -> `godot/assets/models/manifest.json` + `REFERENCE.md` (picks, authors, licences, import
  notes); `python/fetch_models.py` downloads them (Sketchfab needs `SKETCHFAB_API_TOKEN`). Picker page with the product
  owner's choices: https://claude.ai/artifact/KA7QQXbQo1ZtetV8gyTjSJ (database collection `picks`).
- `AssetModels` fits each model into the game's measured box (turned in 90° steps to match proportions; `Stretch`,
  `StretchLong`, `Stack`, `Orient`, `Pre`, `Turn`, `Paint`, `Tint`, `Hide`, `ModelOf`); `Prefab.GameYaw` turns the exported
  actor (fridge, water vacuum: 180). Drawn instead of downloaded: pumps (MK grey/blue/yellow/red), city street light, grates;
  editor shapes: stairs, leak, clogged drain.
- Barns are many-part blueprints; their boxes come from `bp_bounds2.py`, floors = door bottoms; layouts fitted against the
  game with the editor bridge (`docs/barns_*.png`, local only). Barn 4's box shifted -270 X; old Barn 6 boxes are updated on
  load (`Prefabs.OldSizes`). The roofless `BP_Barn_6` was removed; "Barn 6" is the roofed one.
- Not done: fridge door angle, player figure pose, car lighter grey, rake head grey, a different construction light model.

### Game bridge (dev folder, `python/bridge/`)
Drives the real game and DrainSim's editor from outside (KDE Wayland, Steam Flatpak + Proton): `vinput.py` (uinput keyboard
and mouse; German layout typing), `shot.py` (spectacle), `game.py` (start via `flatpak run com.valvesoftware.Steam
-applaunch 2963800`; boot ~35 s, level load ~70 s), `editor.py` (`start`, `open`, `saveas`, `roundtrip`, `play`/`stop`,
`new`, `quit`), `drive.py`. Pause switch `~/.cache/drainsim-bridge.pause`. Never `pkill -f` with a pattern that is in the
command line itself. Climbing can't be tested through it (virtual Space doesn't mantle).

## How to test in the real game
- **Test slot:** Esc > Test in game exports into the private workshop item **3853867804** ("DrainSimMapEditor Test Slot"),
  under the scene name found in that folder; play it from Workshop maps. Keep it private until launch, then make it a small
  playable level. Retry on the result card reloads the files after a re-export.
- Quick check: open the SaveScenes export in DrainSim's level editor (see "In DrainSim's own editor").
- The Barns route is gone; its originals are in the dev folder's `backups/barns_original/`. The unused workshop folder
  `9999999901` can be deleted.

## Open points
- `--test-wheel` 2 failures, `--test-tools` broken, `--test-dirt-drag` adds no area (see Tests).
- **Water:** blocky start that sloshes ~10 s on dirt-ground maps (FloodedHouse; not on superflat), cause unknown. bigDam
  (stopped, product owner out of ideas): water appears on top of the dam walls and pours down, the hill water source makes
  spikes; suspected: water touching the build-area edge. Not played yet: hard-walled pool and the 2x variants.
- Not yet checked in game: Wall pipe, Spillway drain, new Water drain, Ladder, Climb rungs, copper pipe scale, the
  invisible helpers' effects (flood zone, dig spot), whether placed tools other than those listed can be picked up.
- Save As in DrainSim's editor loses our dirt (see above). Newer voxel layout with materials not written.
- Exposing more map settings: time of day, water colour, rating, street light variant.
- Open items in `docs/test-findings.md` (select all / copy-paste, colour-only needs chips, export not all-or-nothing, test
  slot skips the "goal needs water" check, key list gaps, workflow gaps) and `docs/ux-issues.md`.
- Create screen at 1920 x 1080 with 125 % UI: right column wider than the window (as of 2026-12-10).
- Invisible objects: every invisible thing the export writes should have a visible outline in the editor.

## Latest work
### Grab hand, F6 in the Move key list (2026-12-16)
- The crosshair turns into an open hand over a gizmo handle (Move, Rotate, Scale; not over the Move/Scale middle, which
  grabs the object) and a closed hand while dragging one (`GrabState`, `Crosshair.SetGrab`; `--grab-hand N` for pictures).
- Frame cap with focus = the monitor refresh rate (180 Hz here; was 60), 20 in the background.
- **Dirt and water editable (7.1):** strokes, blobs, water, dirt areas get a blue stand-in box (`TerrainProxy`) the gizmo /
  wheel / Delete work on, within the game's limits; locked axes show a padlock. See the 07-1 page "Result".
  Outline dark blue (PO). **V also cycles dirt / water (PO 2026-12-16, done):** after the objects at the spot comes the
  stroke, blob, water or dirt area behind them (`TerrainCycleKey`; `PickObject` returns null on that step so
  `SelectAt` takes its blue box). Test: --test-aim 7b. Object selection outline and the dirt / water box are orange (PO; the box colour is sRGB vertex colour, it showed yellow before); a 7 px dark rim under the 4 px orange core keeps it visible next to water; the box draws after the water (RenderPriority 127) and water draws only its outside faces (stripes and teeth on its far walls, reproduced with --terrain-shot ...-stripes.png, gone). V also cycles between several dirt / water pieces at one spot (AimedTerrains; water over a dirt area). Superflat floor
  lines lie on the 15 cm water grid (fine lines fade with distance; 1.5 m and 7.5 m lines stronger).
  Slow tests (2026-12-16): Godot fell back to llvmpipe (NVIDIA kernel module 620.73 vs libraries 620.85, needs a
  reboot / akmods rebuild); run_tests.sh now warns when a log shows llvmpipe.
  **Water in 15 cm cells (feature 10, 2026-12-16):** bodies in 15 cm cells (format 2), the editor draws the export's
  own per-pixel water (`SceneExporter.WaterPixels`, ~0.1 s per redraw), hidden pit on the landscape surface. Test map
  for brush dirt / floors under water: `--create-level "Water under:0" --superflat --build-water-under` (PO tests in game).
  Water is on the Q wheel; a fill is one piece (`group`). Water tool modes (wheel): Box (drag) and Pool (click; keeps water up to turned walls; `pool` flag per body); + / -
  depth; light outline around placed water. Test map `--build-water-45` (PO tests 45° basins in game).
  Flying on a landscape map passes through hills and stops only at the map's lowest point (FlyCamera.FlyFloorY);
  Superflat keeps the old above-the-ground stop; walking collides as before.
  Base world trees (3, 7): painted foliage at fixed spots (not random), read by `../DrainSimMapEditor-dev/python/extract_trees.py`
  into `data/landscapes/trees.json`; `LandscapeTrees.cs` draws own low-poly cedars (one per spot; the game's L/M/S cedar
  share spots) and thin far pines (world 3's background cards). Tree heights are guesses (cedar 11 m, pine 18 m); no collision.
  Open features: 10 (water model, critical) and 4.4 (base world swap) wait for PO approval. 7.2 done: PO saw dirt flush
  with a wall in game (one side; tops / other sides not measured).
- Zones (goal area, glow) are pickable but no surface: placing aims and height probes pass through them (`AimKind.Zone`,
  `WithZones`), so pieces land on the ground inside a goal area (PO: nothing could be placed there). V is in the
  object tools' key list: "objects on top of each other: aim at the next one".
- **Feature 8 done:** V = next object at the crosshair's spot (coincident or behind each other), ties: selected, smaller,
  newest. Pick colliders were already the game boxes.
- Aim ray skips colliders that are no live object (a just-deleted object until its node is freed, ghosts): it stopped
  at objects that were not there (PO, reproduced in --test-aim). Delete hint vs click over a goal on water: not reproduced
  (5 angles agree, check in --test-aim).
- **00-a shared aim model done:** `EditorScreen.Aim.cs` (`AimHits`, `Aim`); objects can't be picked through dirt, locked
  objects let clicks pass but are surfaces; `--test-aim` in the runner (13 tests).
- Selected box parts draw **yellow lines where they cut into another block** (`ObjectLayer.UpdateIntersections`, every frame;
  up to 16 boxes, overlap > 2 cm on every axis so flush neighbours don't count). Where both tops are level the
  overlap on the top is outlined in yellow (no filled patch); the outline is drawn slightly towards the camera (no z-fighting).
- **Tests all green** (5 full runs): delete / wheel / rename use a fixed level in the repo (`tests/level`, 7 walls; was the
  PO's own `test` map, `DSME_TEST_MAP` still overrides). Removed the captured-mouse zoop check (the test's moves turn
  the view there, it never placed a row). The runner reruns a failed test once alone and marks it
  "failed once with all windows open" (load flakes: dirt-sky, water delete, F11). Dirt-sky retries up to 3 times.
- Box outline: full width where the other face is hidden (seams, depth test), bright core with dark rim.
- Selection / hover outline on box parts (walls, floors, blocks) is drawn on the box's own edges (~2.5 px, antialiased, half the width on each face so an edge seen on two faces is not doubled; `ObjectLayer.EdgeOverlays`,
  instance uniform `half_size`); the grown shell stuck out 2-4 cm and made flush walls look offset (PO test map,
  black and white walls meet exactly at y −195). Other shapes keep the shell.
- **Snap = the 15 cm water grid everywhere** (PO): placing, Move arrows and hold-grab, middle-scale and stretch sizes
  (were 0.5 m for positions and 10 cm for sizes). Snap's tooltip and status say so.
- Scale with Ctrl (stretch): with Snap the size lands on the grid while dragging (was only on release); plain scale
  still grows from the middle. Move and middle-scale already snapped during the drag.
- F6 stays an experiment and is listed in the Move tool's short key list ("F6 (experiment)"). Not saved: every start has the gizmo
  staying put (PO); the old `gizmo_follows` keys in settings.json are ignored.
- Move: holding left on an object fills a green ring around the crosshair until the free grab starts (600 ms, PO: longer than the first 250 ms;
  `HoldProgress`, `Crosshair.Progress`; `--hold-ring` with `--grab-hand 0` for pictures).

### 6.1 / 6.2 gizmo experiments built (2026-12-16)
- 6.2 decided: Move handles are **spheres** (no switch). 6.1 (PO: the test is the gizmo moving along the drag axis; a
  smoothing build was removed): **F6** cycles the Move gizmo: stays put / travels with the object / travels and the view follows so the
  crosshair stays on the grabbed handle (`GizmoFollows`, `GizmoViewFollows`; saved). New `--test-gizmo` in the runner (4 checks). 6.1 waits for the PO's test.

### Brush lift (B), strokes exported as tubes, 60 fps cap, test watchdog (2026-12-16)
- 2.3 (PO: three states): **B** cycles the brush centre **0 / 0.4 / 0.65 of the radius** above the aimed surface
  (`BrushLifts`, `_brushLift`, session only; first 0.333 / 0.5, then 0.4 / 0.6, PO: "a tiny bit" higher each time). Default 0 = half sunk. Checks F.
- Strokes are **stored simplified**: `DirtAreas.SimplifyStroke` (Douglas-Peucker, 5 % of the radius) on release and for
  every stroke when a level loads; a wavy stroke keeps ~9 % of its points, a straight one 2 (check H). The tube runs
  straight between points (editor mesh, export `StrokeDistance`); editor colliders are a capsule per segment; aiming at a
  stroke uses its whole tube. The dirt panel counts brush strokes and blobs (it said "413 balls").
- Export: brush balls were never exported as objects (only voxel dirt). Each stroke is now **one tube along its spline**
  in the voxel field and the water images (`DirtAreas.StrokeDistance` / `StrokeTop`, `StrokesOf`), exactly the editor's
  tube; the old smooth union of ~4 balls per radius made strokes ~9 cm fatter (check G). Not checked in game.
- The editor drew ~180 fps with the focus (GPU at full load): capped at 60 (`App.FocusMaxFps`; 20 in the background).
- Self-tests are `async void`: an exception left the window open until the runner's 180 s timeout. `App.StartTestWatchdog`
  fails and quits after 30 s. `delete` / `wheel` fail fast when the `test` level has no objects (the current one is empty).

### 2.2 Brush lands on the floor behind dirt (2026-12-16)
- Reproduced with `--test-brush` (new, in the runner): aimed at placed strokes and raised area faces the brush already
  landed on the dirt; it fell to the floor (C) going back over the stroke **being painted** (no colliders until let go) and
  (D) with the camera **inside a dirt ball** (rays do not see a shape they start in: it went to the sky / far ground).
- Fix (`DirtSphereAt`): one aimed point for column and height, the nearest of the physics hit, the stroke being painted
  (ray-sphere tests; its last 2.5 radii are skipped so a forward stroke does not climb its own end, check E) and the inner
  wall of a ball the camera is in. Painting back over the current stroke stacks on it (the doc's recommended answer).
- Preview: brush ball and stroke tube are drawn normally where in sight and only faint where dirt hides them
  (two-pass material; was always on top). Not looked at in a picture yet.
- Not done from the feature file: placing along the hit normal and exact hit X/Y (step 3), the contact ring; brush lift is 2.3.

### 9 Object midpoints (2026-12-16)
- Every object shows a yellow dot (dark rim, 9 px radius; lighter and larger when hovered/selected) at its visual centre
  (Position + TurnedOffset), on top, constant screen size, within 50 m, fading over the last 8 m (was a cross, too small); hovered/selected ones full strength plus an orange ring at the pivot when it is more
  than 1 cm away. Always on, no key (PO: part of the default view; F4 toggle removed).
  `EditorScreen.Midpoints.cs`; editor-only layer, so `--shot` pictures do not show it (`--ui-shot` does).
- PO decision: the Rotate rings and wheel turn about the **visual centre** (`TurnAboutCentre`); base-pivot objects no longer
  swing around their foot. Typed E-dialog angles stay the game's pivot values. Build test checks the centre stays put.
- Not checked: frame time with 300 objects (`--build-asset-gallery --fps-probe`), by-hand ring drag feel.

### Water height limit found; off-grid walls; no depth cap (2026-12-16)
- 2026-12-16: export dry rule unified: every water-holding piece off the 15 cm grid, at any angle, keeps only the pixels it partly covers dry (the 46 cm+ margin and the 30 cm strip at turned pieces are gone). The strip was added because the game put water on turned walls' tops and it poured down as curtains: check turned walls in game. Dam map (projects/dam): 46 floor blocks from a picture, table heights −24 m (45 m dam top → 21 m, under the water ceiling).
- **DrainSim's water sees no ground above about 21 m world height.** The game's own capture of shattered_wall kept every
  piece top up to 21.15 m and lost every one from 22.9 m up (it saw the landscape under them), so water on Shattered Dam
  Wall's 35.6 m basin floor fell through in the playtest. `GameUnits.WaterCeilingZ` = 2115; Finish warns about water-holding
  pieces at standing water reaching above it, and the water tool warns after a sweep on a floor that high.
- Export: off-grid walls in 90° steps get no dry margin any more, only the pixels they partly cover stay dry (gap under
  15 cm; Shattered Dam top basin: 5-10 cm). Turned walls keep the margin.
- Water wheel: no 5 m cap (10 cm steps to 2 m, 50 cm to 10 m, then 1 m).

### Shattered Dam Wall: top basin sweep gave one column (2026-12-15)
Its walls are 1 m thick with faces 5 cm off the 15 cm water grid, so the dot next to a face lies just inside the wall; the
sweep started from that partly-wall column, which gets wet but never spreads (the "thin walls still hold" rule), so the box
became one column. Box sweeps now start from the nearest wall-free column in the box (`FreeStart`); the same sweep fills
the basin (29,262 columns). Level: on a raised floor the surface is the floor top + the wheel depth, and the wheel stops
at 5 m (10-500 cm), so there is no fixed 53 m maximum. Open: these walls are off the water grid, so the export keeps the
old dry margin (at least 46 cm) along them; only walls on the grid (Snap) get water flush to the face.

### Water edges: corner dots confirmed in game (2026-12-15)
Water swept from wall-corner dot to wall-corner dot (15 cm water dots) starts **perfectly still**; one dot inside makes
slight ripples. Grid dots: 0.5 m radius, water snap on every 15 cm dot, `water-dots.log` debug per sweep (remove after 10).

### 3.3 grid spikes (2026-12-15)
Green poles on the dirt (30 cm) / water (15 cm) cell corners around the aim with the dirt and water tools; F3 shows them in
every tool. New picture flag `--tool NAME`. Round 2: no spikes on walls, 1.5 m radius, sweeps snap to spikes (Snap on),
water sweep is a flat ground rectangle with the wheel setting the depth, smaller water aim marker.

### 4.3 map rename (2026-12-15)
Rename button on each browser card and "Rename level…" in Map settings (full rename: title, folder, scene name; saves
first). New self-test `rename` in `run_tests.sh`. Waits for the product owner's test.

### Water pixel is 15 uu, not 15.36 (2026-12-15)
FeatureTests (22 walls, 2.5 m of water) showed the water shifted in game: dry gap along two walls, water over the other two.
Our export was symmetric (4 px margin each side). The game's own capture of that scene (it rewrites the EXRs on load) put
all four wall bands exactly where pixel = 511.5 + world / **15.0** puts them; 15.36 missed each by 3-6 px, growing with the
distance from the map centre (probably also bigDam's water on its dam walls). `GameUnits.CapturePixel` = 15.0; the water
grid is 15 cm, default sizes wall 400 x 60 x 300, floor 400², dam wall 400 x 60, ladder 180 x 60. Existing levels with
399.36 walls are now slightly off the grid (Finish warns). In game the water then kept an even 60 cm gap (the exporter's dry
margin). Product owner: the water must reach the wall. So pieces exactly on the grid (`SceneExporter.OnPixelGrid`) get **no
dry margin**; off-grid or turned pieces keep it. Defaults wall 405 x 60, floor 405² (Snap rounded 400 to 405 anyway).
FeatureTests' walls moved onto the grid and refilled (before: scratchpad copy). **Not yet played**: the margin was once
needed against start spills, which may have been the 15.36 error.

### 3.2 grid decision and size readout (2026-12-15)
Product owner chose 00-b option A (water grid for water-holding pieces; may be revisited). Snapping already followed it;
added the water-grid size note (E dialog) and Scale hint. The visible grid is still missing (3.3).

### 3.1 held piece faces the player (2026-12-15)
Implemented (`FollowView` in `EditorScreen.Tools.cs`); the old pick-time rule put the wall's length along the view and is
fixed. Fronted objects (fridge, water vacuum) now start 90° differently; not checked in game. Waits for the product
owner's test. Tests: all pass except the two known `--test-wheel` failures.

### Fixes.md round planned (2026-12-15)
The product owner's `Fixes.md` (12 sections; removed after the split) is turned into feature files in `docs/features/`, one per
point, plus two shared foundations: 00-a one aim query for all tools, 00-b one grid module. Nothing implemented
yet. Findings worth knowing before touching the code:
- Suspected **half-voxel shift**: exported dirt areas may sit 15 cm towards -X/-Y of where the editor draws them
  (`AreaDistance` edges at X0-0.5..X1+0.5 vs the mesh at X0..X1+1). Not yet checked in game (00-b, 07-2).
- Locked objects keep their colliders and **block** clicks to what is behind them; `PickObject` ignores dirt, so
  objects behind dirt can be picked (08).
- Water is edited per 30 cm voxel column but exported per 15.36 cm pixel, with a different ground model and
  invisible dry margins (10). The product owner wants water exactly on the water grid.
- The Rotate gizmo is drawn at the visual centre but turns objects about their pivot (09).
- Order, decisions of the day and open decisions: `docs/features/README.md`.

### Faster self-tests (2026-12-15)
`run_tests.sh` and the self-test speed-up (see "Tests"). Same results as before at 60 ticks; the two `--test-wheel`
failures and the broken `--test-tools` were there before.
