# Handoff: DrainSimMapEditor (DrainSim level editor)

Last updated: 2026-12-25 (version 0.5.0: second tutorial test, Windows test, new README and license; before that the user's own UX test run, 22 points; before that UX round 7 and a refactor of the whole code, see "Latest work"; before that a new piece: Crumbling dam wall, falling rocks checked in game by the PO; importing other makers' maps: water, pak floors and goals survive, see "Water, floor and goals of imported maps"; water, goals and floor checked in game by the PO; the floating bricks too; before that UX round 5: its bugs are fixed, own keys and the other answers built, J stays as it is, cut tool moved to V2, see `ux-round-5.md`; before that new settings page; tutorial with every hidden helper, texts that fit, faster tests, MCP server, crash on exit fixed; before that playtests 5 and 6; playtest 4 of the user built, plan for playtest 5: `ux-test-plan.md`; before that playtest 3; before that playtest 1, UX round 4, 21 findings; before that 27 picks of UX round 3 built, Python tools moved out of the repo, test plan for the open questions; see Latest work). First compacted 2026-12-15. Compacted on that day from a 1,900-line round-by-round log into the current state. The full log
(every feedback round, experiment and rejected idea) is in git: `git show 19e8a20:docs/handoff.md`. Commit messages carry
the details of each change since.

## Goal
A standalone level editor for DrainSim (Steam appid 2963800, UE 5.6) for Linux and Windows. It writes the same scene files
DrainSim's own level editor writes, so players build levels faster and with more freedom: terrain, pre-filled water,
puzzle gates, batch placement. A human product owner sets the direction, decides what gets built, and tests every feature
in the real game. Public repository: https://github.com/Sejiko/DrainSimMapEditor.

**The review rounds are not in git any more** (user, 2026-12-25): UX rounds, feedback rounds, proposals, code reviews, question pages and the lists of findings
(`ux-round-*.md`, `feedback-round-*.md`, `proposal-round-*`, `code-review-*`, `ux-issues.md`, `test-findings.md` ...) lie in `../DrainSimMapEditor-dev/review-rounds/`.
New ones go there too, never into `docs/`.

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
| `docs/features/` | plans for later: custom assets, pak library (built), cut tool; the files of the 2026-12-15 round are in the dev folder (`review-rounds/features`) |
| `docs/` | this file, `ui-spec.md` (UI plan, phases 1-4), `asset-survey.md`, `map-creation-test.md` (product owner's by-hand test, 13 steps), `test-slot-workshop.md` |
| `../DrainSimMapEditor-dev/` | **outside the repo, never published:** Python prototype and format modules, pak readers (`pak_index.py`, `mesh_vertices.py`, `measure_prefabs.py`, `bp_bounds2.py`, `extract_landscapes.py`, `extract_object_templates.py`, `make_preview_cards.py`), the model download (`models_manifest.py`, `fetch_models.py`, `barn_markers.py`; moved here 2026-12-23), the game bridge (`python/bridge/`), `icon_touchup.py`, Barns backups, in-game previews |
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
  `--tutorial-page N`, `--onboarding-step N` (a tutorial step), `--esc`, `--map-settings`, `--box-markers` (F2: object boxes coloured by side + frame rate).
- Dev aids: `--render-icons res://assets/icons` (then run `icon_touchup.py` again: a render overwrites the touch-ups),
  `--fps-probe SECONDS`, `--box-corners` (black posts on each game object's box in the export), `DSME_MODEL_DEBUG=1`
  (prints every model fit), `--list-screens`.
- Test-map builders (`SelfTests/EditorScreen.TestMaps.cs`, `SelfTests/EditorScreen.Showcase.cs`; use with `--create-level "Name:0"`):
  `--build-showcase`, `--build-gallery`, `--build-asset-gallery [--gallery-copies N]`, `--build-model-reference`,
  `--build-open-models`, `--build-barn-outlines`, `--build-material-test`, `--build-blocker-test`, `--build-dam-breach`,
  `--build-floor-probe`, `--build-practice` (the map-creation-test reference "Flooded workshop"). Builders clear the dirt
  first. Careful: an editor window left open on a level saves its own copy over the project.

### Tests
- **`./run_tests.sh [--no-build] [test ...]`**: builds, then runs the PASS/FAIL self-tests side by side (all 31 windows without names, 25 to 29 s), each in its own
  window and `--projects` folder: `round1 round2 round3 round4 round5 round6 round7 round8 build pipe delete wheel controls water-sweep dirt-delete rename brush gizmo aim terrain block-snap snap-feel paks import mcp settings fit`. One line per
  test, failing checks under it, exit 1 on failure. `-j N` = how many at once (default a third of the processors). `delete` and `wheel` run on a copy of the `test`
  level from the projects folder in settings.json (or `$DSME_TEST_MAP`). Logs: `$DSME_TEST_OUT`, else a new /tmp folder.
- **Run only the tests for the area you changed** (product owner's rule), e.g. `./run_tests.sh gizmo build`. Which test covers what:
  gizmo drags / handles: `gizmo round1 build`; placing, snapping, zoop, toolbelt: `build block-snap snap-feel wheel`; selection,
  E ring, keys: `controls`; aim / picking: `aim`; delete: `delete dirt-delete`; water tool and water drawing:
  `water-sweep round1`; dirt brush / blobs: `brush`; dirt / water boxes: `terrain`; pipes: `pipe`; map rename / save:
  `rename`; paks: `paks`; general tools: `round2`; groups, dirt Fill, settings windows, Tab menu, tutorial, publish checks: `round3`; playtest 1 (solid dirt, held nudges, hotbar materials, autosave and versions): `round4`; playtest 2 (level dirt tops, room scaling, moved pieces snap, pools to the rim, level list, preview scene, walls with openings): `round5`; playtest 3: `round6`; playtest 4 (moving without jumps, floor levels, misclicks, gauge tab): `round7`. A change with no test of its own (a model's look, an outline shader):
  check it with `--shot` pictures instead.
- Self-test runs use 600 physics ticks a second and no vsync (`App.IsSelfTest`, `App.SpeedUpSelfTest`): most checks wait for
  physics frames. Before: 111 s for all 16 flags in a row (round2 9 s alone, now ~4 s).
- Print-only diagnostics, not in the runner: `--test-fly`, `--test-walk`, `--test-climb` (these three count frames as time,
  so they keep the normal rate), `--test-stack`, `--test-dirt-drag` (adds no area since 2026-12-10), `--test-water-lag`, `--test-gizmo-lag` (on an opened level with water, e.g. a copy of projects/dam: frame times around a gizmo drag and release, and checks the background water redraw)
  (profiles the water tool on an opened level), `--probe-dirt`. (`--test-tools`, broken for long, was removed on 2026-12-19;
  `--test-build` covers it.)
- Test code: `SelfTests/EditorScreen.Test*.cs`. Tests feed real input events (`_aimOverride`, `_test.LeftHeld` and the other
  `TestHooks`, `_focusLost`); read the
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
- **Walking border:** the player is stopped 73.0 m from the middle, 3.8 m inside the red border (corners rounded, 4 m): invisible walls of
  `BP_Blocking_Border` (14600 x 14600, thickness 128 uu, origin 0, 0) in the game's `QuietRuntimeEditor/Maps/UltraDynamicLevel`, which the
  level loader opens. Read from the pak on 2026-12-25, not measured by walking. `GameUnits.WalkHalf`, `WalkCorner`.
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
- **DrainSim only loads a level that has water** (standing water, a source or a flood inflow); an earlier note
  here said that a level without a goal over water hangs on "Loading Meshes..."; the PO (2026-12-23): only the map needs water, the
  goal does not. The editor follows the PO (no water: red, blocks; dry goals: yellow); checked by the PO in the game (playtest 2, 9b): the level loads, but with a dry goal it cannot be finished; the hint says so. The exporter adds a hidden never-met goal pit in the far corner when no goal is placed.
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
- Player start: the player spawns facing the start's own +X (its yaw is exported; pitch and roll are dropped). The
  editor's worker model faced +Y until 2026-12-19, so starts looked 90° turned in game (PO). It spawns before the voxels are built, so the
  exporter puts a concrete spawn pad (2.4 m, 30 cm, top 5 cm above the feet) under it.
- Truck `BP_VehicleLoader`: 20 uu above a free spot; the van and its area lie along the loader's own X. Area
  X -7.8..+6.8 m, Y -3.15..+2.15 m (`SceneExporter.VehicleArea*`), kept free of dirt.
- Player: jumps 0.85 m (0.75 m block yes, 1.0 m no), climbs ledges up to 1.6 m (ALS v4 mantling).
- **Blockers:** player blocker needs `CollisionProfileName: "Pawn"`. The shovel's dig trace runs on the **Pawn** channel, so a
  walk-through no-dig zone is impossible: Dirt blocker = BlockAll box clearly bigger than the dirt (solid, not climbable);
  No-dig plates (stuck 10 uu off the surface, overlapping) mostly hold. `NoPlace` tag = no placing of hoses/cords/barriers;
  hose blocker (`BP_NavMeshBlocker`) also blocks power cables.
  Hose blocker only steers the route between a hose's ends; it does not stop placing an end in it. **No-hose plate**
  (2026-12-16, works in game against hoses; BlockAll also blocked the player, now `IgnoreOnlyPawn`, untested): `BP_DirtBlocker` (FluxHide) + tag `NoPlace` (Prefab.ExtraTags, now written on
  game actors too); meant to hang over a drain grate so the hose must lie beside it. On the mini site: 2 x 2.5 m, centre
  25 cm over the plinth top.
- **Climbable dirt:** only dirt balls climb well. Ladder and Climb rungs = dirt balls r 30 cm, 65 cm out, 1.1 m apart
  left/right, tops at 1.3 m then every 1.8 m, each with a 70 cm BlockAll core (bottom one doubled at 45°) so a dug ball
  keeps a foothold. Ladder not yet tried in game.
- **Hint text is not supported by DrainSim** (always "example hint"); the hint area is marked `NotInGame`.
- Drain grate: `BP_Grate` is only the openable grate; our template carries a sink (Intensity -40) as an attached actor.
  Clogged drain = `BP_FluxNiagaraActorMud` + grate cover mesh. Leak = `BP_FluxNiagaraActor_Fountain` (repair with wrench + F).
- Dam breach `BP_DamBreachActor` (BreachTime) removes walls tagged `BreachActor` (works in game).
  Its blueprint names no impulse or force, only GetAllActorsWithTag and K2_DestroyActor. **Falling bricks** (one Workshop map): the tagged wall is
  hollow, a 5 cm front, 92 cm of air, a 1.4 m back; in the air 54 meshes with `SimulatePhysics`, `Gravity`, profile `Ragdoll`, tag
  FluxHide only. Physics runs from the level's start (a solid box round them threw them out at once), so the wall only holds them back.
  Not seen by us: the moment it breaks. Our own piece for this: the Crumbling dam wall (Latest work).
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
- `EditorScreen*.cs`: the editor, one partial class, a file per job. The frame: `EditorScreen` (fields, `_Ready`, the per-frame loop, Esc and
  mouse mode), `StartFlags` (command-line flags), `Scene` (sky, weather), `Hud`, `EscMenu`, `Saving` (autosave, versions, minimap), `Export`
  (scene, test slot, F5). Tools: `Tools` (setup, `SetTool`, `ProcessTools`), `ToolInput` (`HandleToolInput` -> `ToolKey` / `ToolClick`),
  `Hand` (what is held), `Wheel`, `Keymap` (F1 list, `ToolChips`), `Hints` (crosshair hint, glow), `Undo`, `Changes` (`ObjectsChanged` /
  `ObjectsEdited`, `WaterShapeKey`), `Aim` (per-frame aim memo keyed on frame + object / dirt / water versions), `Picking`, `SelectBox`,
  `Placing`, `Snapping` (direct rules), `Magnet` (near misses, beside, push out), `Moving` (incl. Duplicate), `Delete`, `Paint`,
  `Gizmo` + `GizmoDrawing` + `GizmoDrag`, `PoolGizmo`, `GoalArea`, `TerrainEdit` (dirt and water as boxes), `DirtSweep`, `DirtFill`,
  `WaterTool` (Box / Pool, preview job, `WaterToolClick`), `WaterGrid`, `GridSpikes`, `Groups`, `Midpoints`, `MoveStops`, `SnapPoints`, `StepBack`. Windows: `Props` (E window's fields), `NumberDrag`, `ObjectSettings`,
  `MapSettings`, `Required` (needs bar), `Finish` (Publish) with `Checks`, `ExportTutorial`, `PublishPicture`, `Photo`; `Onboarding`, `Tour`.
  `TestHooks`: the few test stand-ins for real input. `WaterFill.cs`: the pure flood-fill (blocker index, BFS, cancellable).
- `SelfTests/`: self-tests, probes, builders and the job tables (`StartJobs`, `BuildJobs` / `TestJobs`). `TestKit` has what they share:
  `Check`, `Frames` (physics + drawn), `PhysicsFrames`, `ProcessFrames`, `Shot` (after `ShotsInto(dir)`), `Look`.
- Caches and their keys: `ObjectLayer.Version` (objects, transforms, selection, hover), `ObjectLayer.ShapeVersion`
  (object shapes; also bumped by `ShapeChanged()` when a water-shape setting changes), `DirtAreas.Version` (every dirt
  rebuild), `WaterLayer.Version`. A new way of changing objects, dirt or water must end in one of those bumps
  (`Refresh`, `Rebuild`, `UpdateTransform`, `ObjectsChanged`, `_dirt.Rebuild()`, `RebuildSoon` / `Rebuild`).
- `DirtAreas.cs` (areas, spheres/strokes, columns, map border, superflat grid, undo snapshots; `.Shapes` distances for the export,
  `.Drawing`, `.Meshes`), `WaterLayer.cs` (bodies, volume; `.Drawing` previews, pool boxes, exact pixels), `Landscape.cs`, `FlyCamera.cs`, `WorldCoords.cs` (UE cm Z-up -> Godot m Y-up, not mirrored),
  `GamePaths.cs` (all paths from the DrainSim folder; `TestSlotItem` = 3853867804), `BaseWorlds.cs`, `Weathers.cs`.
- `Objects/`: `Prefabs.cs` (catalogue, groups, Advanced, Legacy), `PlacedObject.cs` (UE transform, FRotator/FQuat), `ObjectLayer`
  (`.LookBuilder` draws a piece, `.Details` the drawn models, `.Outline` glow and edges, `.Rungs`), `AssetModels.cs` (downloaded models; `.Looks`:
  table of fits, turns, recolours, cuts, stacks; `.Reshape`),
  `PaintMaterials.cs` (Poly Haven textures), `Slabs.cs`, `ZoneSymbols.cs`.
- `SceneExporter.cs` (files, voxels; `.Scene` the JSON, `.Actors` one piece as actors, `.Water` the start pictures, `.DirtBalls`) + `Formats/`
  (`VoxelWriter`, `ExrWriter`, `GameUnits`): export to SaveScenes or the test slot; backs up
  replaced game files to `user://export_backups/` (30 kept); owner mark `<scene>.dsme` decides which question Publish asks ("Replace scene?" or "Replace your earlier export?").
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
- **Placing:** snap to the 15 cm water grid, held Alt = the other way round; near misses count for the piece; edge, corner, stack and face snapping for building pieces; aimed at a wall's side it
  stands on the floor beside it; **zoop** rows only after holding 0.3 s (any axis, follows the cursor); rotation 15° with Snap, 1° without; a freshly picked piece keeps its broad side to the player (90° steps) until the wheel turns it (3.1).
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
- Dev folder, `python/models_manifest.py` -> `godot/assets/models/manifest.json` + `REFERENCE.md` (picks, authors, licences, import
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
  under the scene name found in that folder; play it from Workshop maps. Now a small playable level, "Mini construction site" (`--build-mini-site`, 2026-12-16: storm night; 1.8 m basement, neighbour pit behind soil dam walls breaks at 180 s, van on the road, only drain = grate on a 1.5 m plinth by the gate, one small generator, climb rungs out, no hint, no water source);
  made public by the product owner through DrainSim's Upload tab (texts in `docs/test-slot-workshop.md`). The editor's texts no longer call it an empty map; they name it by `GamePaths.TestSlotTitle` ("DrainSimMapEditor Test Slot") and say a Steam update brings the original level back. Retry on the result card reloads the files after a re-export.
- Quick check: open the SaveScenes export in DrainSim's level editor (see "In DrainSim's own editor").
- The Barns route is gone; its originals are in the dev folder's `backups/barns_original/`. The unused workshop folder
  `9999999901` can be deleted.

## Open points
- **Legal, to talk about with the PO before a wider release (PO 2026-12-23):** loading other people's levels and paks (scene importer, pak
  library, copying paks next to an export, uploading them again). Today: a licence hint in the paks page, nothing else.
- `--test-dirt-drag` adds no area (see Tests).
- Flakes under the parallel runner (pass alone): `brush` (timing checks I/J), `block-snap` ("Shift flies down again"), and
  since 2026-12-19 `wheel` three times in eight full runs (Q-ring checks that wait on real timers; not seen in two runs of the
  code before the second review pass, so not proven unrelated).
- Not done from the reviews: mutable statics as settings, UndoHistory / Hud classes, gizmo mesh caching, SurfaceTool
  building inside Task.Run, tabs vs spaces (owner's call). Pool drag worst frame ~16 ms is one .NET gen-1 GC.
- **Water:** blocky start that sloshes ~10 s on dirt-ground maps (FloodedHouse; not on superflat), cause unknown. bigDam
  (stopped, product owner out of ideas): water appears on top of the dam walls and pours down, the hill water source makes
  spikes; suspected: water touching the build-area edge. Not played yet: hard-walled pool and the 2x variants.
- Not yet checked in game: Wall pipe, Spillway drain, new Water drain, Ladder, Climb rungs, copper pipe scale, the
  invisible helpers' effects (flood zone, dig spot), whether placed tools other than those listed can be picked up.
- Save As in DrainSim's editor loses our dirt (see above). Newer voxel layout with materials not written.
- Exposing more map settings: time of day, water colour, rating, street light variant.
- Open items in `test-findings.md` (select all / copy-paste, colour-only needs chips, export not all-or-nothing, test
  slot skips the "goal needs water" check, key list gaps, workflow gaps) and `ux-issues.md`.
- Create screen at 1920 x 1080 with 125 % UI: right column wider than the window (as of 2026-12-10).
- Invisible objects: every invisible thing the export writes should have a visible outline in the editor.

## Latest work

### Version 0.5.0: second tutorial test, Windows test, README, license (2026-12-25, night)
- **Tutorial (39 steps now):** new step 5 "Select and deselect", before the first step that needs it; all later numbers are one higher. Step 21 (stretch) explains the coloured handles and the
  white arrow; step 29 (B) has the player select the dirt first.
- **Duplicate:** the copy is held at the point the original was grabbed at (`StartMove(copyOf, beside)`: `_moveStart` = the originals' places, the copy starts beside and catches up within
  0.6 of that way, `CopyCatchUp`). Until the crosshair has left the originals once it looks through them (`MovedBodies`). With X or Y held a copy stays in line with its original.
- **Esc menu:** "Key hints" is a list to choose from.
- **Bug that only the released program had:** export, preview and publish failed with "JsonSerializerOptions instance must specify a TypeInfoResolver". The release carries .NET 8, from source
  a newer .NET runs. All JSON is written with `JsonText` now. **Before a release run the suites on the exported program:** `DSME_PROGRAM=path ./run_tests.sh` (dev folder `ux-round-9`:
  `export.sh`, `lint.sh` = Linux with an empty home, `wint.sh` = Windows under Proton).
- **Windows:** all 37 suites pass on the exported program under Proton 11 (drawing on the real graphics card). The release workflow runs a part of them on GitHub's Windows machine (software
  drawing; its result does not stop a release). Steam's folder is read from the registry (`GamePaths.Detect`). There every check that ran passed (Direct3D 12, software
  drawing); most suites ran into their own 30 s limit, so the job only runs `crumble paks rename`. Not checked: DrainSim itself on Windows, a real Windows PC with a graphics card.
- **Repository:** review rounds moved out (see above), README rewritten for players, building from source is in `CONTRIBUTING.md`, `LICENSE` (GPL 3 or later since the user's decision of 2026-12-25; 0.5.0 was
  published a second time the same evening to have it in the zips; the README asks people not to split the project into many versions), `THIRD-PARTY.md` (goes into the zips, CC BY asks for it), forms for ideas and bugs. Release notes: `docs/releases/<tag>.md`.
### The user's tutorial test (2026-12-25, night): 12 points
Tests at the end of `round13`; all suites passed. Checked by script and picture, not yet by the user.
- **Ready-made examples** (`EditorScreen.TutorialExamples.cs`): hard steps find something to try them on in front of the player (`OnbStep.Example`: pieces, basin, pool, window, source,
  hills). Taken away after their steps, never saved nor exported (`PlacedObject.Example`, dirt and water of `ExampleGroup`), undo does not bring them back; `Clone()` drops the mark, so copies are
  the player's own. "B" first asks for a hilly ground (Map settings) and gives the level its own ground back afterwards (`GroundBack`).
- **Closing a room:** `Closings` in `EditorScreen.CloseGap.cs`: the last wall snaps across the opening from every aim (the corner snap cut into the wall opposite). The basin step counts all walls of the level.
- **Carrying:** a standing piece keeps the grabbed point under the crosshair (`Standing` in `EditorScreen.Moving.cs`; its middle went to the ground seen behind it).
- **X / Y + wheel in Move:** wheel down comes towards you (`WheelAway`), whichever way the arrow points.
- **E window:** keeps its height and is see-through while a number is dragged (`SeeThrough`); the water-grid line says "not on the grid" instead of vanishing.
- **Tests:** `fit` checks the small windows at 75 % (no cap on the interface size any more); `round5` and `fit` no longer depend on the player's own hotbar and size.

### The user's own UX test run (2026-12-25, evening): 22 points
Test: `round13` (one check per point where a check is possible). Checked by script and picture, not yet by the user.
- **Water and pools:** depth steps 10 cm up to 5 m; the pole keeps the set height (blue up to the rim, red over it); a level line on the walls for Pool and
  dirt Fill (`DrawLevelLine`). The red gap (`WaterFill.WayOut.cs`) is measured between the two wall ends (`Sides`), is found up to 14 m wide (was 6 m) and is the
  same from every spot and depth; over the walls it is measured at chest height (`ChestUu`), the sheet ends at the walls' top.
- **Grid dots:** a floor piece that ends exactly at a wall let the corner's dot fall through the slit (`DotFoot`).
- **Placing and moving:** a wall goes into the gap between two walls (`EditorScreen.CloseGap.cs`); a fresh wall starts at 0 or 90 degrees; Esc or Tab while dragging puts the
  piece back; the selection box follows the ground, not the pieces; doors scaled small and back stay symmetric; V reaches every water at one spot.
- **E window:** stays open after Lock, unlocks a whole selection; several pieces have Position and Above ground (they move together).
- **Lets water through:** thicker dashes and a faint blue tint on exactly the part that does not block (`AddWaterTint`).
- **Only for testing (levels and paks):** `LevelProject.TestOnly` ("test_only" in level.json), asked at the import of a scene from outside the own SaveScenes folder; such a level (or one with
  such a pak) can be played, but `ExportScene`, Publish and Preview refuse it (`TestOnlyText`). "I may publish it" in the checks lifts it.
- **Ground:** Flat grass > Blank left everything 46 cm in the air (levels changed before this keep that gap: select all, E, Above ground 0). Between flat worlds all of it now moves with the ground; hills keep the heights as decided
  on 2026-12-16. The red and yellow lines lie on the real Superflat floor.
- **Publish:** `EditorScreen.Description.cs`: Steam tags from buttons, "Show as on Steam"; the window keeps its size; click the picture to enlarge it. Texts say that DrainSim cuts long
  descriptions short: paste them on the Steam page.
- **Settings:** "Reset to defaults" in every block. **First start:** the tutorial is asked right after the settings; new card for the red and the yellow line.
- **After it:** the "openings" warning is out of the Esc menu (Publish checks only); long tooltips are broken into lines (`Ui/Tooltips.cs`, for all of them).
- **Interface size (user: no limit, no notes in the list):** every size from 75 to 300 % is used as chosen (`App.ApplyScale`). So that Settings stays in reach, the start and Esc menus scroll when too tall (`Widgets.ScrollIfTall`),
  settings rows put the control under the name when narrow, and the start page hides "Continue" when it would cover the buttons.
- **Full screen** is a switch in the first setup and in Settings › Screen (`App.SetFullscreen`, same as F11; at once, remembered).
- **Tutorial texts (user: short and precise, nobody should get bored):** a card is one or two short sentences plus the keys it needs (2,041 words before, about 750 now); the publishing pages and the "Play in DrainSim" steps too. Keep new cards that short.
- **Tests (user):** run them only right before a push.
- **Publish asks before it replaces the level's own earlier export** ("Replace your earlier export?", `FinishAndExport`); the preview copy is still replaced without asking.


### Refactor of the whole code (2026-12-25)
- The user asked for it; nothing about how the editor behaves was meant to change. Files over 600 lines are split by job (largest now 563,
  was 1,408): see "Editor (godot/scripts)" for the layout. `Ui/EditorWidgets.cs` is now one file per control.
- Long functions in steps: drawing a piece (`ObjectLayer.LookBuilder`), the start pictures (`WriteImages`), the scene file (`WriteJson`), `_Ready`,
  `SyncTerrainProxies`, the pak check. Left long on purpose: tables of small drawings (`DetailModel`, `PrefabPictures.Draw`) and the tests.
- Dead code, unused imports and comments that sat on the wrong member are cleaned up; the tests share `TestKit`.
- Checked against the build before it: five levels, a gallery of every piece, the model gallery, the practice level and a dam export
  the same files (only the random ids differ), all 169 piece pictures are byte for byte the same, screens match. All 36 test runs pass.

### UX round 7 (2026-12-25)
- Ten testers, 28 points, 25 fixed: `ux-round-7.md`. Test: `round12`.
- **Waiting for the user (3):** Esc drops a number still being typed in the E window; the Ladder cannot be climbed when walking in the editor;
  importing an own level brings the default start and truck the export wrote.
- Walking: `FlyCamera.StepUp` goes up edges to 45 cm; `ObjectLayer.WalkLayer` is what the walker meets (stairs: a slope), `PickLayer` what is aimed at.
- `.dsme` notes beside an export now hold walls with openings and pools, so an own level comes back whole (`LevelProject.EditorNotes`).
- Not checked: the real game, a real mouse.

### Walking border, pools on slopes, faster pool search (2026-12-25)
- **Yellow dotted line** (`DirtAreas.WalkFrame`, a child of the red border): how far players can walk. Within 40 m it shows faintly through
  pieces and water; not in pictures. Explained on the new-level page and in the large world picture.
- **Pool could not be raised** (user's `NewLevel`: "holds at least 0.56 m", walls 2.7 m): the overflow search tried five barriers, and up
  a hillside in the basin that is a few centimetres. Now `WaterFill.Spill`: one flood that always goes over the lowest barrier, to the edge
  of the map; it only stops at a wide spread (450 m²) when that is behind a wall.
- **Pool search faster:** ground heights kept between searches (`DirtAreas.WaterGrid`, shared with the copy the worker reads), walls marked
  once per search (`MarkWalls`), arrays instead of LINQ, the way up to the rim (`PoolToRim`, was `CapAtRim`) on the worker, not in the frame,
  and `<Optimize>` in the csproj (the normal build was unoptimised). 7,800 m² basin: 340 -> 75 ms, deeper than its walls 980 -> 270 ms; the
  dam: 1,400 -> about 200 ms, selecting its pool 900 -> 30 ms.
- Test: `round11`.

### UX round 6 (2026-12-25)
- Five testers, 26 points, all fixed except the button order in question windows (taste): `ux-round-6.md`. Test: `round10`.
- Editor marks stay out of pictures by `DirtAreas.EditorOnlyLayer`: the outline shaders ask `CAMERA_VISIBLE_LAYERS`, hidden pieces move to that layer.
- E window lines that follow the numbers: `LiveLine` (EditorScreen.Props.cs). Windows where something is lost: `Confirm(..., careful: true)`.
- Not checked: photo mode, the real game. `ux-round-6/play.sh` in the dev folder runs scripts at 1920 x 1080
  on a frozen copy of the program (`PROG=` for another one).

### Interface at 1920 x 1080, 100 % (2026-12-25)
- The size that has to look good (PO): 1920 x 1080 at 100 %. Every tool, menu, page and settings window looked through at
  that size: nothing cut off, no open panels over each other. An upright 1080 x 1920 screen is not a goal (there the paint
  strip covers part of the key hints and Create level is 34 px too wide).
- Fixed: the F1 KEYS chip stayed 415 px wide after F2 on and off. The top right column now fits itself when any part of it
  is shown or hidden (`right.MinimumSizeChanged` in `EditorScreen.Tools.cs`); checked in `--test-fit` with the real key.
- Open: `--test-fit` says "100 %" but from the settings pages on it runs at the interface size saved on this computer
  (`DefaultsForTests` leaves `UiScale` alone; the settings page applies it). `Settings.UiScale = scale` in the test cures it.

### Crumbling dam wall (2026-12-25)
The user asked for it ("crumbling wall with debris blocks, don't use pak things"). **Tested in the game by the user (2026-12-25), first with plain cubes, then with rocks: "looks good".**
- `crumbling_wall` (Build, `Objects/CrumblingWall.cs`): one box in the editor, for the water and for picking, with cracks drawn on it in the editor only. The export makes about 20 to 65 pieces of it
  (`SceneExporter.CrumblingActors`): an 8 cm shell and thin shelves, all tagged `BreachActor`, and at most 48 loose blocks with physics. Under 0.4 m thick it is a plain dam wall.
- **Why shelves:** physics runs from the start of the level, blocks without them would lie in a heap at the bottom long before the breach. They lean to the front and back in turn, so that the blocks
  tip over instead of landing flat on each other (the breach gives no push). No block touches the shell: overlapping pieces are thrown out at once.
- **Rocks:** the game's own `/Game/ConstructionSite/Meshes/Ground/SM_Rock01` to `07` in their own material (`MI_Rock01`), whatever the wall is painted with; each is scaled to fill its block's box
  (`CrumblingWall.RockFor`, at most about 2 x stretched). One convex hull each, read from the game's files; 08 to 14 are pebbles or several hulls. No pak needed.
- If blocks hang in the air in the game they stayed asleep; if they stay stacked, lean the shelves more (`Lean`). Damping is set in `CrumblingActors`.
- The import makes one wall of the parts again (by their names). `--test-crumble` checks shapes, tags and the import. **No physics in the editor, not in tests either (user's rule).**
- Test level: `3_crumbling_wall` in `~/ux-test-7` (`./play.sh test`; `../DrainSimMapEditor-dev/ux-test-levels/make9.py`): crumbling wall on the left, plain dam wall on the right, both break after 60 s.

### UX round 5: the user's answers built (2026-12-24)
Not committed when this was written. Answers to A to K in `ux-round-5.md`. New suite `round9` (31 checks). Not checked: the real game, Windows, a real mouse and keyboard.
- **Own keys (H):** `Keys.cs` lists every action (`Act`) with its default key; Settings > Keys changes them, `settings.json` keeps only the changed ones (`"keys"`). The code still asks for the
  **default** keys everywhere: `Keys.In(event)` turns the player's key into the default one where input comes in (`_Input`, `_UnhandledInput`, camera, E window, prefab menu, F11). With nothing changed events pass
  untouched. Held keys: `Keys.Held(Act.X)`, never `Input.IsKeyPressed`. Texts are written with the default keys and go through `Keys.Say`. **A new key needs:** an `Act`, a row in `Keys.All`, and its word in `Keys.Words`
  when texts name it. Esc is fixed. A key in use changes places with the other one (or leaves it without a key, when the old one does not suit it).
- **B (B):** `FlushAreas`: with a dirt tool in hand the area aimed at. **Tutorial (F):** `ShowOnbSteps` also when it does not run; `tour_step` in the settings remembers the step.
- **Level list and Create level (D, E):** right click on a folder; `Widgets.EscFrom`: a focused text field keeps the first Esc, with this it goes where the page's Esc goes.
- **Rows (I):** `IsRowModel`: scenery models (fences, hedges, trees, ...) can be pulled in rows now, each standing on the ground under it; walls, floors and blocks keep one height.
- **F2 (K):** the Details panel of DrainSim's level editor shows the plain world position (its blueprint has no unit conversion), so F2 shows the same cm; "(0.5 m up)" = the underside over the ground.
- **A, windows:** the game's water knows one height per spot, so a piece over an opening is solid down to the floor unless its "Blocks water" switch is off (`FluxHide`; the switch was called "Water flows around it" until 2026-12-25). `wall_window` does that by itself, a window built by hand does
  not. That would explain "sometimes it flows, sometimes it stays at the top". **Confirmed in the game by the user (2026-12-24):** 1, 3 and 4 let water through, 2 and 5 do not. `./play.sh test` (`~/ux-test-7`, `../DrainSimMapEditor-dev/ux-test-levels/make7.py`) has five numbered windows.
  **The warning (user: only in the publish checks, not in the Esc menu, and explained in the tutorial):** `WaterFill.ClosedOpenings` finds them when the publish page opens, only in levels with water;
  floors and roofs over a room are not looked at, although the same rule should hold for them (not tested in the game). No one-click fix.
  **The mark:** a piece with "Blocks water" off, and the part above our own doors and windows, has thin dashed light blue edges (`ObjectLayer.AddWaterMark`; up to 40 m away, not in pictures).
- **A, pools:** `RunPool` also searches near the floor when the water gets out through a gap, so a room with a window fills up to its sill (`CapAtRim`); a door still shows its gap.
- **C, double click:** connected pieces of the same kind and material, every size. **G, cut tool:** V2, planning only.
**J decided (2026-12-25):** the blue height handle stays as it is: it grows both ways, Ctrl keeps the foot. No question of round 5 is open.

### UX round 5: tested, then its bugs fixed (2026-12-24)
Not committed when this was written. Ten testers, one area each, with real input on the state of `bdcc2cd`: 55 issues in `ux-round-5.md`, each marked
fixed / partly / open. The user's rule for this round: plain bugs first, **anything with a new key, function or way of building is their decision first** (A to K at the
end of that file).
New suite `round8` (22 checks) covers the ones that lost work. Not checked: the real game, Windows, a real mouse.
What to know when working on it:
- **Water and brush dirt:** `DirtAreas.WaterGroundUu` = the ground water stands on, brush and blob dirt included. `WaterFill.WithRim` finds the highest level a basin with sloping banks holds,
  `HoldsUpTo` the depth of a room with a window, `OpenPools` the pools that lost a wall (publish checks).
- **Scaling:** `ScaledAll` / `ResizeOnFoot`: the foot stays, a wall keeps its thickness and never gets smaller than about twice that.
- **Ground switch:** `MoveWithGround` (editor and AI tools) moves everything standing on it; one undo step.
- **Turns:** `_wheelTurned` = turned by hand; such a turn is kept near and on top of other walls.
- **`<scene>.dsme`** has a second line now: `LevelProject.EditorNotes` (title, description, badge, locked, hidden) for importing an own level again.
- **AI tools:** piece ids live in `ai_ids.json` beside level.json, matched by kind and place; unknown fields are refused against the tool's own schema (`CheckFields`); setting limits come from
  `Prefabs.SettingLimits`, the same as in the E window.
- Vertex colours need `VertexColorIsSrgb`, else they come out washed out (the pink border).
Harness, scripts, findings with file and line: `../DrainSimMapEditor-dev/ux-round-5/` (`BRIEF.md`, `play.sh` = frozen copy, `after.sh NAME SCRIPT [flags]` = the current build, `mcp-client.mjs`
with `PROG=<repo>/godot` = the current build, `<area>/findings.json`).

### Settings page (2026-12-24)
`Ui/SetupScreen.cs` (also the first start's setup): seven pages on the left (files and saving, mouse and flying, keys, building, screen, graphics, DrainSim and help), one row a setting
(`Switch`, `Number`, `Choice`). A new setting needs: a field with its default in `AppSettings` (+ `Load`, `Save`, one of the `Reset...`), a row, and its effect in `EditorScreen.ApplySettings` /
`ApplyLook` or `App.ApplyDisplaySettings`. Works on a copy; Save takes over only what changed (`TakeChanges`), leaving with changes asks. Self-tests run on the defaults
(`DefaultsForTests`). Suite `settings` (also checks that settings.json keeps every field), pictures in `fit`. New choices: undo steps, wheel step, hold times, put away after placing,
snap / dots / expert view at the start, message time, crosshair, beams, frame rate, frame limits, V-Sync, edges, shadows, sharpness, falling weather, haze. Own keys: see above.

### Tutorial, texts that fit, faster tests, MCP server (2026-12-24)
Not committed when this was written. Not checked: Windows, and the levels made here in the real game.
- **Tutorial:** 37 steps in 6 chapters (`EditorScreen.Onboarding.cs`): first steps, four "Hidden" chapters (placing; moving and changing; dirt and water; keys and
  menus), finish. Page Down / Page Up = next / last chapter. A step ticks itself off through `Saw("name")`, called where the thing really happens. A new hidden helper needs a step here.
- **Texts that fit:** suite `fit` (`TestFit.cs`, 330 checks) opens every page, window, tutorial card and tool at three window sizes and finds text that is cut off, runs out of
  the view or covers something. Fixed with it: hints at the edges, the full key list, name tags and scale labels, world names on the new-level page.
- **Tests:** 40.8 s -> 25 to 29 s, although `fit` and `mcp` came on top. Pictures are packed in the background (`App.SavePicture`), slowest suites start first, `fit` and `snap-feel` run in three parts,
  a suite that fails is repeated with fewer beside it. A test window without the focus now draws like one with it (`_selfTest`): that was the cause of most of the flakes.
- **MCP server** (`godot/scripts/Mcp/`, `mcp.sh`, README "Let an AI build levels"): the editor itself, headless, `--mcp`. 17 tools; `LevelTools.Schema.cs` holds the texts the AI reads. It works on
  `LevelProject` without `EditorScreen`; pictures come from a second editor with a minimized window (`--background --shot-list`, `--no-markers`). Speaks protocol 2026-07-28 (`server/discover`) and
  the older ones (`initialize`). stdout carries only the protocol: the server keeps its own copy of it and sends everything else to stderr. Units for the AI are metres and degrees.
  Refuses to change a level that is open in an editor. Suite `mcp`. Tried by hand with both handshakes and connected to Claude Code; **no AI has built a level with it yet** (the sign-in for a
  test run had expired).
- **Crash on exit (found on the way):** the released program crashed or hung while closing when a level with a 3D model had been open, every time. `AssetModels._prepared` holds nodes outside
  the scene tree that nobody freed; `AssetModels.Release()` in `App._ExitTree` does. The self-tests do not see this kind of thing: **try a real export before a release.**
- White blobs at the top of the start / van / goal light beams: `pow` of a negative number in `BeamShader`.

### UX round 4 (2026-12-23, evening)
Sonnet testers checked the round 3 changes in a frozen copy (`../DrainSimMapEditor-dev/ux-round-4`: `BRIEF.md`, `play.sh`,
one folder and `findings.json` per area). Result, merged with the open questions of round 3 and sorted by weight: `ux-test-plan.md`: 9 problems caused by round 3 (worst: floors
no longer lie on walls edited with E; lifting a piece throws it far away), 12 older ones (worst: "Save and exit" leaves although
saving failed), all 17 open questions still open. **Not covered: dirt and water** (that tester was stopped; the user tries it first in the plan). Nothing fixed yet.
The plan's three levels: `../DrainSimMapEditor-dev/ux-test-levels` (`make.py`, `levels/`), copied to `~/ux-test` for `./play.sh test`.
The wrong gap number (`WaterFill.FindWay`): the ring is in the right place, the width is not; cause not found yet, and
`--test-round3` lets it pass (it only asks for 0.5 to 2 m).
### UX round 3: 27 picks built (2026-12-23)
The PO picked on the decision page (`proposal-round-3/index.html`; picks in `../DrainSimMapEditor-dev/ux-round-3/doc/`): 27 to
build, 15 stay as they are (1 6 9 15 20 23 28 29 31 38 42 46 47 48 49), 17 without an answer. **Next: the PO goes through
`ux-test-plan.md`** (`./play.sh test`) and answers the 17. Checked with the self-tests and pictures, **not in the real game** and not
yet by hand.
- **Keys (13, 24, 39, 40, 43):** right click = `StepBack` (drag, tool, selection); Del (`DeleteKey`) takes the aimed thing, the selection only
  while in view; Ctrl+click adds, double click = same kind; wheel = height / depth / size in every tool, R = type (`NextType`),
  Ctrl + wheel = hotbar.
- **Move (7):** the grabbed piece stands on what the crosshair is on (`OnSurface`), without a jump (the grab offset fades); sky,
  wheel or X/Y/Z hold it in the air (`InHand`). **Groups (8):** `EditorScreen.Groups.cs`, always from the drag's start poses.
- **Dirt and water like pieces (14, 16, 25, 32):** selection box, copies, wheel, nudge, E window (`TerrainProps`). A single dirt area
  resizes from its low edge, so typed widths hit whole 30 cm columns.
- **Dirt Fill (26)** `EditorScreen.DirtFill.cs`: `WaterFill.Run` at the dirt's height, several areas with one `Area.Group`
  (saved as `"group"` in level.json; older editors ignore it). **Way out (30, 33)** `WaterFill.WayOut.cs`: the widest way out, its tightest
  spot = the gap (red line, ring, width), for Fill and Pool. Open map: 0.3-0.4 s in the background for Pool.
- **Snapping (4, 5):** `LieOnWall` (slab on a wall's top), `FrontOf` (fronts read from the game's vertex data: couch, TVs +X; chair -X;
  toilet -Y; shelves +Y; fridge, snowman and radio from the editor's own pictures).
- **Windows (35, 36, 41):** "Above ground" instead of z, a new height keeps the underside; several of one kind share fields with
  "mixed"; Esc > Settings = `SetupScreen` with `close` over the level.
- **Menu, tutorial, publish (2, 3, 18, 19, 21, 22, 44, 50):** `PrefabSearch` (order, German and other words), slots in Tab
  (`MenuSlot`; an emptied slot is saved as ""), one picture per prefab with a material dot, Tutorial on the start screen, Backspace and
  a step list, bigger key hints, X/Y/Z on the arrows, red checks first with the reason beside the button.
- **Python out of the repo:** the three scripts lie in the dev folder; the old versions stay in the git history.
- Known: on a view under about 700 px high the Esc menu's last button is cut off (was so before).

### Playtest 6 built (2026-12-23)
The user's answers to playtest 6. Not committed when this was written. Tests: additions in `round7`.
- **Walls stop a dragged piece (1a):** `EditorScreen.MoveStops.cs`. A piece held in the air or pushed with the wheel went through walls. Now it slides along other building
  pieces, over them or round their end, and through openings it fits (`SlideTo`, `HeldBack`; with X / Y / Z held `StopAlong`). A spot the crosshair is on is reached at once
  when there is room. Freed again it catches up at 15 m/s, no drop of 3 m in one step. `_moveRaw` is the place before the snap: going on from the snapped place it never got
  off a snap. Snap off (G, or Alt held) goes through on purpose; so do the arrows of the Move tool. Only building pieces stop it, not game objects or pak models.
- **Placing a block at a wall (1b, "sticks to floor"):** it left the floor only within 30 cm of the middle dot, which does not show while placing. A block at most 60 % as high as the
  wall now takes the nearest of bottom, middle and top, like floors do (`LevelAt`). Other pieces still stand on what is below, except at the middle dot.
- **Goal centre (0b):** a yellow dot with an orange ring, up to 50 m away, in every tool. The orange ring and line at an object's origin are gone for all objects.
- **Window:** 0.75 x 1.85 m. Tried in the game by the user: 0.90 and 0.75 m wide fit at 1.85 m high; 0.60 m wide does not, nor do 1.65, 1.50 and 1.35 m high (1.05 wide).
  Existing window walls get the smaller opening too.

### Playtest 5 built (2026-12-23)
The user's answers to playtest 5. Not committed when this was written. Tests: additions in `round7` and `import`.
- **Dirt of imported scenes was wrong:** the user asked to check Brookvale Park against its file. Its 23 heaps are 1.5 to 3 m thick and lie in the air of the dirt file (on the
  pak's ground), with air below. The importer read only the top of each column and made pillars of 33 to 49 m; exporting wrote them too. Now `VoxelReader.Runs` reads every
  solid stretch (top and underside), `HillMap` has an underside per column (`UnderAt`, `Floats`, `hill_under` in level.json), used by `AreaDistance`, `BuildHill`, `OutlineOf`
  and the box. -32768 is far from any surface: solid only below voxel z -4, air everywhere else. A heap in the air is written without `DirtLift`.
  Checked by export and comparison with the original: same 3,066 columns (33 more are 7 cm thin), 448 m³ against 438, tops 0.4 cm off in the median, 95 % within 6 cm.
  Levels imported before keep the pillars: import again. **Not tested in the game.**
- **Storm drain with dirt:** its ball is neither shown nor exported where dirt lies over it already (`SceneExporter.DirtOver`): it stuck out of imported heaps.
- **Gauge tab:** has its own mesh over the ruler (`_tabMesh`, priority 102); two surfaces of one mesh have no fixed order. The old test measured a spot beside the tab
  (pictures are larger than the canvas); now 18 views, and it fails with the old order.
- **Fewer hints at a gauge:** no second label at the crosshair (goals too), no dots; "overflows at" while dragging only within 40 cm.
- **Orange ring and line:** an object's origin and its middle, nothing to do with goals. No longer at pak models, whose origin can lie anywhere.
- **Middle of a wall (1b):** `Detent` has the middle beside the ends; aimed within 30 cm of the middle of a side a lower piece hangs there (`OnFaceMiddle`), held in the air
  also half way up. Elsewhere it stands, as decided in round 2.
- **Window:** 1.05 x 1.85 m is fine in the game (user). Level 3 of round 6 has six smaller ones; set the size in `Slabs.Opening` by the answer.
- **Open:** pak models are picked by their outer box, so big ones lie "in front of" the heaps in Brookvale Park (V goes on to the next piece).
- Playtest 6: three levels (`make6.py`, `~/ux-test-6`, `./play.sh test`); the answer page saves into `answers/playtest-6`.

### Playtest 4 built (2026-12-23)
The user's answers to playtest 4. Not committed when this was written. Tests: `round7`, additions in `import` and `paks` (23 suites in all).
- **Moving (4a, 4b "jumps around everywhere"):** one rule: the piece hangs on an arm of fixed length (`_moveArm`, `Carried`), a nearer floor takes it, a roof settles
  on walls within 31 cm (`SettleOn`). Steps over 30 cm are drawn as a quick glide (`_moveGlide`). This replaces `OnSurface` / `InHand` / `_moveHigh` of the
  sections below. Measured over six slow sweeps: 134 jumps before, 0 for a slab after.
- **Floors:** aimed at a side, a floor takes the bottom, middle or top of that piece (`LevelAt`; every 3 m on high walls), and the middle of a side. `IsSlab` = at most
  60 cm thick: a 3 x 3 x 1 m block counted as a floor and gave no levels.
- **Fewer hints:** only the taken snap point is drawn, with its name; no sentences while placing or dragging.
- **Misclick (5a):** `Misclick` keeps a selection of several; Ctrl+Z right after brings a lost selection back (`SelectionBack`).
- **Imported dirt:** one piece per connected hill, `Area.Map` (`HillMap`: a height per column; `hill`, `hill_w`, `hill_h` in level.json), drawn as one skin (`BuildHill`), exported
  with its real heights (`RimOf` gives the rounded rim). Brookvale Park: 23 pieces instead of 2,927 (their heights were wrong, see playtest 5). `Raise` is the highest column, changing it lifts the whole
  hill. Levels imported earlier keep their boxes: import again. Older editors read a hill as a plain box.
- **Missing pak at import:** the importer left the models out and only said so in its report, so the level never asked for the pak. Now `NeededPaks` and a window before the
  import (`ImportPanel.AskForPaks`), which finds the pak beside the scene.
- **Numbered models:** Unreal keeps "SM_Grass_2" as text + number; `UPackage` dropped the number. Those models were left out of pak maps (11,151 copies in Brookvale Park) and
  exported under a wrong name when placed. Libraries of older versions are corrected on reading (`PakModel.Name`). **Not tested in the game.**
- **Paks for testing (6a, 0b):** `PakInfo.TestOnly`; the question for every pak names the maker's rights and has "Only for testing"; Publish warns.
- **Folder dialog (0a):** says what the ticks do; the button counts the levels it will move.
- **Window (7b):** 1.05 x 1.85 m. Not lower: the player is 1.80 m. **Not tested in the game.**
- Playtest 5: five levels (`make5.py`, `~/ux-test-5`, `./play.sh test`); the answer page saves into `answers/playtest-5`.

### Playtest 3 built (2026-12-23)
The user's answers to the eight levels of playtest 3. Not committed when this was written. Tests: `round6` (22 suites in all).
- **Dirt preview and box (1a):** start on the dirt below, beside it on the ground (`DirtAreas.ShowPreview` bottom, `FitProxy`).
- **Gauge (1c, 2c):** decided by the user over four pictures: every gauge (dirt, pool, water box, goal) stands on the middle of the box's bottom and runs
  along the world's Z axis, from every view (`OnGauge`, `PieceFloor`). Do not turn it towards the screen again: upright on the screen looked
  as if it leaned out of the box. Seen from straight above it is nearly a point; the drag then goes up and down the screen (`GaugeDragDir`).
  Dirt partly on older dirt: the foot is on the ground, the label says both heights ("3.50 m high, 2.00 m on the dirt"; the second is the
  one that is set). Drawn over its own dirt, faint behind other things (`GaugeHidden`).
- **Dirt outline (same picture):** the orange lines follow the dirt itself, not a box: down to the ground beside old dirt, stepping up where they meet it,
  one line around a Fill of several areas (`DirtAreas.OutlineOf`, kept per dirt version in `DirtLines`). Hidden edges are faint. The orange
  volume while sweeping does the same. Brush strokes, blobs and water keep their box.
- **Pool check (2a):** `WaterFill.RunsOff` looks along straight lines to the map's edge first: open ground is red in a few ms (was about 1 s).
  The start cell inside a wall off the water grid gave 0 cells = "valid": `FreeCell` takes the nearest free one. `CellSet` replaces hash sets.
- **Water sources (3a, 7a):** Spout is gone, **Torrent** = Intensity 18 (9 x steady; **strength not tested in the game**). The push fields only show on
  sources that have one; picking a strength takes the push out.
- **Holding (4b):** the hand's distance is straight, not level (`ArmFar`, `AlongRay`). A piece grabbed high up with nothing under its middle
  (`_moveHigh`, a slab on two walls) stays in the hand unless the aimed spot is nearer than the hand or about as high as the piece was.
- **Landscape seam:** a ray exactly along a line of the landscape's 1 m grid slips through the height map onto the slab 46 cm below; `AimHits` casts
  again 0.5 mm beside it. Rare by hand, common in scripts that look due north from whole metres. The self-tests run on the flat world: load
  `_landscape.Load(1)` where the grass matters.
- **Degrees (4c):** "Turned 45 degrees" at the crosshair (`AngleText`). **Ctrl stretch (5a):** no per-piece snapping after a group stretch.
- **Paks (6a):** `Paks/PakFinder.cs` lists the paks in Workshop items, SaveScenes, Downloads, import folders and known pak folders, one click to
  add; a level's missing pak is matched by its plugin name. This replaces the PO's decision of 2026-12-18 not to list them. The question about
  the licence stays for every pak. Import scene: search, Downloads as a source.
- **Folders (0b):** "+" in the level list; `folders.json` beside the levels keeps empty ones.
- **Window (8b; since playtest 4 1.05 x 1.85 m):** opening 1.35 x 1.95 m (was 1.20 high; the player is 1.80 m). **Swimming through is not tested in the game.**
- **Other people's work (L, decided):** loading stays easy; a line on Import scene, a note at its first opening (`ImportNoticeSeen`), a question per pak.
  **D, decided:** dirt of older levels stays as it is.
- Playtest 4: seven levels (`make4.py`, `~/ux-test-4`, `./play.sh test`); the answer page saves into `answers/playtest-4`.

### Playtest 2 built (2026-12-23)
The user's answers to the ten levels of playtest 2 and the ten decisions. Not committed when this was written.
- **Dirt on dirt (1a):** a new area that touches earlier dirt gets one level top, its height counted from the highest dirt under it
  (`DirtAreas.OnTop`), down to the ground beside it. Its number in the E window counts from that dirt too (`TerrainProxy.Below`).
- **Gauges (1a, 2a-2c):** smaller on small pieces, upright, not through dirt (`_gaugeMesh`). Pool has the box's pole: arrow at the screen edge
  when the depth is off screen. **A depth over the walls fills to the rim** (`CapAtRim`, second search 30 cm over the floor in `RunPool`);
  it said "No basin here" inside closed rooms, and kept saying so when the aim came in from open ground.
- **Water source (3c, 10a):** one setting per row, picture buttons (`Ui/StreamPreset.cs`), every source shows its stream and strength in the
  editor. Spout pushes with 100 (300 made spikes in a 4 m basin); **100 is not tested in the game**.
- **Moving (4c, 10):** in the hand only a surface nearer than the hand takes the piece back. Moved building pieces snap like placed ones
  (`SnapMoved`), their turn stays; G or Alt = free. Wheel step 15°.
- **Room scaling (5b):** `JoinGroup`: walls keep their thickness, the lengths take the change, corners stay closed, turned rooms too.
- **Walls with a door / window (W):** `wall_door`, `wall_window`: one piece in the editor (`Slabs.Opening`, the opening keeps its size), plain walls
  in the export and for the water (`Slabs.Plain`; the part above the opening gets FluxHide, or it would fill the opening).
- **Level list (58):** search, sorting (`AppSettings.LevelSort`), folders = `"list_folder"` in level.json, nothing moves on disk.
- **Preview (B):** writes `<scene>_preview`, no checks, does not count as an export. **53:** only DrainSim's editor can update a Workshop level; the card
  says "saved since" with the steps in its tooltip.
- **Key 6** = the dirt type used last (while the bar has one dirt slot). **Missing pak (6a):** "Find the pak ..." in the E window.
- Steam and other people's content, looked up 2026-12-23 (no legal advice): the Subscriber Agreement makes the uploader confirm the rights; Valve can
  remove items and restrict accounts. Decision L is open again on the answer page.
- **Later (PO):** a prefab creator whose prefabs are always present, in every level (instead of copy between levels).
- `brush` J measures without .NET's memory clean-up: one pause of ~12 ms fell into the loop, the brush itself needs under 3 ms.
- Playtest 3: eight levels (`../DrainSimMapEditor-dev/ux-test-levels/make3.py OUT`, in `~/ux-test-3`, `./play.sh test`). The answer page
  `ux-answers/index.html` saves into its artifact's database (`answers/playtest-3`), read with `db_get`.
- **Not verified:** nothing was run in the game. Open: decision D (dirt of older levels) had no answer, they stay as they are.

### Playtest 1 built (2026-12-23)
The user's own notes on the first plan, plus the known bugs of UX round 4. Not committed when this was written.
- **Dirt:** new areas are `Solid`: Raise counts from the ground and overlaps are one block, the higher top wins. Areas of older levels
  (no `solid` in level.json) still stack. Brush: wheel = height, + / - = size. A height pole shows the height before placing.
- **Water:** gap search closes the narrowest places and takes the shortest run (doorway: 0.9 m, was 3.18). A placed pool, water box, dirt
  area and goal keep a gauge. Dirt Fill shows no leak. Water source: presets (`SourcePresets`; **numbers untested in game**) and Advanced.
- **Numbers in the E window:** `InNumber` holds back the rebuild of the window while a number changes. The rebuild took the field away
  under the mouse: one step, and Godot's "Unable to start the timer" error.
- **Moving:** X / Y / Z + wheel stay on their piece until the view turns 2.5° or moves 0.3 m (`HoldTargets`), along the arrows drawn
  (yaw only, as before). Reach 4x the grab distance (15 m at least). Duplicate copies after a 250 ms hold.
  Double click takes connected pieces of one kind (`Touches`).
- **NEEDS / Publish:** Water is red without any water (blocks), yellow when no goal touches water (exports, hint on the last page).
- **Saving:** autosaves are files of their own (`backups/auto_*.json`), level.json only changes on Save; no backup without a change;
  `VersionsPanel` (Esc and the level list) loads any of them; `.open` holds the pid of the window that has the level: left behind =
  offer the newer autosave, alive = "open twice". A failed save on leaving asks. Unreadable levels have a card with the reason.
- **Paks:** opening a level names the missing paks and leads to "Find it..."; a pak failing "Check again" is marked and counts as missing.
- **Tab / tutorial:** each hotbar slot has its own material (`hotbar_materials`), the bar is centred, Enter takes the first hit; the tutorial
  runs with `DefaultHotbar` and gives the player's back. It is only offered on the start screen now.
- The interface size was capped so that menus fit the window; not any more since 2026-12-25 (the user's wish).
- **Pool's gap belonged to the wrong room** (found with the round 2 levels): a leak result was used again for every cell the leaking water
  had reached, so a closed room showed its neighbour's gap and an open room "No basin here". `WaterFill.Way.Same` now names the cells it holds for.
- New suite `round4`. Playtest 2: ten levels (`../DrainSimMapEditor-dev/ux-test-levels/make2.py OUT`, in `~/ux-test-2`, `./play.sh test`) and
  the answer page `ux-answers/index.html` with the ten open decisions. `--play` scripts: `click left double`.
- **Not verified:** in the game nothing was run. Holding a number field's arrow could only be checked up to the rebuild (the virtual
  mouse has no real position).

### Paks, Tab groups, game models, snapping, tutorial (2026-12-22)
PO: seven points in one message. Committed as 0ef18fc. Nothing of this checked in the real game.
- **Paks load faster.** Measured with Vesper.pak (1.49 GB, 188 models), warm disk cache:
  | | before | after |
  |---|---|---|
  | check when added | 5.9-6.2 s | 1.6 s (peak memory 1.44 -> 1.95 GB: 8 threads) |
  | first opening of its Tab group, pictures cached | 3.2 s freeze | 0.17 s |
  | same without cached pictures | 6.4 s freeze | 2.1 s in the background, longest frame 257 ms |
  | GPU buffers | 530 MB | 29-45 MB |

  How: one open file handle with positioned reads (`PakFile`, thread-safe, `IDisposable`), only a texture's ends read for
  its colour, a surface keeps only its own vertices (`PakMesh.Surface`), `PakLibrary.Check` in parallel, `PrepareAsync` /
  `Preload`, pictures read in the background and rendered by 6 booths within ~4 ms a frame (`PakIcons`). Same cache files,
  byte for byte: old caches stay valid. Taking a huge model (160 m) in hand the first time: one 62-108 ms frame.
- **Tab:** groups by purpose under three headings (`Prefabs.Sections`): Shape the level (Build, Dirt, Water), Play (Start &
  goal, Hand tools, Pumps & power, Helpers), Scenery (Lights, Street & site, Furniture & props, Nature, Vehicles, Farm). All
  eight hand tools in one group. Rare variants: `AdvancedIds` (single prefabs, no longer whole groups; it must stand above
  `All` in the file: static fields start in text order). The **material picker** sits in the Build page's title row and
  nowhere else; everything paintable is in Build.
- **68 models of the game** (`godot/data/game_props.json`, `Prefab.GameMesh`): the game editor's own curated list
  (`DA_MeshCollection_BasementProps`) and plain meshes that 22 local Workshop maps use (only names and counts taken from
  those). Only mesh paths, names and measured boxes ship, no game files. Exported as a StaticMeshActor with the mesh's own
  materials (`SceneExporter.OwnMeshActor`), imported back by mesh. In the editor most are plain boxes of the right size.
  **Next: a candidate sheet of free models for them** (the PO's rule: search first, show candidates).
  Fixed with it: the importer threw away objects whose id ends in "grate" (`_grate_` = the exporter's own drain covers).
- **Snapping** (`EditorScreen.Magnet.cs` new). Measured first: `--test-snap-feel` sweeps the crosshair over pieces with
  wall, floor, block and ramp in hand (43,936 spots, ~10 s; in run_tests.sh, fails above limits):
  | spots where the held piece ... | before | after |
  |---|---|---|
  | runs off to the ground far behind | 4.20 % (14 % at a raised floor) | 0 % |
  | sticks in another piece | 3.84 % (40 % at a turned wall) | 0.07 % |
  | leaves a small gap | 2.96 % | 0.22 % |
  | is buried | 2.09 % (12 % at a slab's edge) | 0 % |

  (Ramps: gap and buried are measured more leniently in the second run.) Rules: a near miss (4.5 % of the screen height)
  counts for the piece when the ray ends far behind it (`NearMiss` / `SnapToMissed`); a taller piece aimed at a top's edge
  stands on it (`StandOnTop`; it hung down into the ground); beside a piece turned another way the held one turns along
  unless its turn was set by hand (`TurnAlong` / `HandTurned`); ends line up within 45 cm (`Detent`); aimed past a wall's
  end the row goes on in line; a piece that would stick into another moves out (`PushOut`); **Alt held while placing =
  Snap the other way round** (was Ctrl for a few hours: Ctrl + wheel scrolls the hotbar). About 0.2 ms per frame.
- **Tutorial:** 20 steps (was 15). New: Alt to place freely, many at once, X / Y / Z + wheel, own hotbar, the wheel's
  modes; steps 11-17 carry "Hidden helpers". The needs (goal) come second to last, after
  every step that clicks walls: the goal box covers them. The level is Flat grass (was Grass hills) and starts 5 m up. Fixed: it said H hides the aimed object (H is the key list; Hide is in E),
  and named the old group "Gameplay".
- **`--play FILE`** (`ScriptPlayer`, SelfTests/EditorScreen.PlayScript.cs): runs a list of real keys, clicks and wheel
  turns on any screen, takes pictures, prints the visible texts and the state. With `kwin_wayland --virtual` it runs
  off-screen. Used by the twelve UX testers.
- **UX test:** twelve agents, one area each: `proposal-round-3/index.html` (59 problems, how others solve them, 1-5
  solutions each, recommendation). **Waiting for the PO's picks.** Sources to rebuild the page (findings, scripts, `play.sh`
  for the hidden display, `doc/make_curate.py`, `doc/build.py`): `../DrainSimMapEditor-dev/ux-round-3/`. Its `program/` is a
  copy of the editor from that night, to compare old and new; it can be deleted.
- **Faults from the test, already fixed (2026-12-23):** a floor pulled away from you became a pile (`UpdateZoop`: no upward
  row for thin slabs); the wall closing a corner on a slab jumped off it (`ShareCorner`: walls may share the corner on a
  slab's edge); a ramp down from a platform turned up (`MeetEdge`: only when its middle would be buried; its foot may sink
  in, so `snap-feel` counts a ramp as buried only from its middle on); number fields took no comma (`Widgets.CommaIsDot`)
  and wrote back all three rounded values (`Row3`: only the edited axis, 1 cm steps); the export message was wiped by the
  save after it; the status line stayed red after an error; material "default" did not reset the held piece; Ctrl+Z of a
  level's only water left it drawn; Publish named the wrong Tab group for the goal.
- Test fixed: `paks` still expected a placed wall to redraw the water (the rule changed in round 2).
- Tests, last runs: snap-feel 12, build 52, block-snap 20, pipe 12, aim 20, round1 23, round2 64, wheel 27, controls 72,
  gizmo 10, water-sweep 10, import 92, paks 38, all passed. Not run: delete, dirt-delete, rename, brush, terrain. Not tried
  by hand. The status line's red was fixed from the code, not replayed.

### Tools act on the whole selection (2026-12-22)
- PO: "when things are selected use the tools also on all of them." Reproduced in `controls` (three checks failed):
  a click in Rotate / Scale on one of several selected objects kept only that one; the Delete tool deleted only the
  aimed object ("never the selection"); the Duplicate tool copied only the aimed object.
- Rule now (`AimedInSelection`, EditorScreen.Picking.cs): a click on an object (or dirt / water piece) that is part of
  the selection acts on the whole selection; a click on something else acts on that alone (Delete leaves the selection,
  Rotate / Scale select it). Already so before: the gizmo, the wheel in Move / Rotate / Scale, Paint, Del, Ctrl+D.
  - Rotate / Scale / Move (on dirt): the selection stays.
  - Delete: `DeleteSelection()`; dirt / water and objects selected together now go together as one undo step (the
    objects stayed behind before).
  - Duplicate: all selected objects are copied, placed beside the group on the player's side, and grabbed together.
  - Key chips say it: "delete all N selected", "copy all N selected and move", "paint all N selected".
- Also fixed, found by the new test: after switching from Scale to Move / Rotate while aiming at Scale's all-sides
  handle, `HandleChips` and the hint threw IndexOutOfRange every frame (`"XYZ"[3]`).
- Tests: controls 64 (4 new checks), delete, wheel, gizmo, round1, round2, build, pipe, brush, terrain, water-sweep,
  aim, block-snap. Not tried by hand.
### Selection holds across tools; a wall pulled up stacks up, not behind (2026-12-22)
- PO: "make selection hold when switching tools." The Q menu cleared the selection on every pick (an earlier PO
  finding: it hid the paint), and so did picking a hotbar piece; both keep it now. In Move / Rotate / Scale the gizmo
  follows the look only while the selection is one made by looking (`_lookSelected`); a click, a box or a selection
  brought from another tool holds (`SelectAt` marks it on purpose). The `wheel` check "picking a tool removes the
  selection glow" now checks the opposite.
- PO: "dragging a wall up should not stack behind it." Pulling a row of walls up on screen, from the front or at an
  angle, picked the wall's thin depth (it also points up on screen) every time: copies stacked behind it. Reproduced in
  `build` (views -20, -35, -55 degrees: axis 1 in every step). Now a thin lying side (under a quarter of the longest)
  only counts when looking steeply down (round 2's "sideways copies from above" still works); the row goes up.
  The `pipe` zoop check pulls sideways now (it pulled forward, along the thin depth).
- Tests: controls 60, build 52, round1, round2, pipe, wheel, delete, water-sweep, brush, gizmo, aim, terrain,
  block-snap. Not by hand. If "dragging up" meant the Move tool's hold-drag instead of a row: not changed, say so.
### Dragging walls: no lag; everything drawn as it is (2026-12-22)
- PO: "same for walls that are dragged, there is a noticeable lag. Make the rule: everything is drawn how it is and
  later on export deals with exactly exporting what was drawn."
- Probe `--test-drag-lag` (SelfTests/EditorScreen.TestDragLag.cs, on an opened level): frame times while a wall is
  held and dragged with Move, while a row of walls is pulled out, and the releases, with `Prof` parts.
- Measured on the PO's `bigdam_breach_2x` (382 objects, 184 water pieces): dragging 9.9 ms median a frame, of it 8.9 ms
  "intersections" (the crossing and seam scans of `ObjectLayer` read every object's box parts through the engine on
  each change); release frame 44 ms, of it 19 ms water redraw (a moved wall marked the water stale, and every pool's
  floor was measured again). Small levels were smooth (2 ms).
- Fixes: `ObjectLayer.PartBoxes` keeps each object's part boxes until it moves (signature of position, size, turn,
  node), and the scans skip parts outside the outlined boxes' bounds. Water is drawn as placed: only a water change
  redraws it (or the exact water on screen, which a wall / dirt change makes out of date); pool and box-water floors
  are measured once per piece (`_poolFloors` keyed by the rectangles only, `WaterLayer.BoxFloor`).
- After: dragging 2.0 ms median (intersections 0.9 ms), release frame 18 ms (gizmo 5.7, objects changed 4, rebuild
  1.6; no water). The first drag frame is still ~20 ms (one frame). Export unchanged: it writes the placed objects,
  dirt and water, and computes the exact water there.
- Tests: water-sweep 10 (a moved wall leaves the water; with the exact water shown it goes back to boxes), round1,
  round2, build, pipe, delete, wheel, controls, dirt-delete, brush, gizmo, aim, terrain, block-snap (flaky once with
  all windows, passed alone). Not by hand in the editor.
### Nothing to compute while editing: water and dirt drawn directly (2026-12-22)
- PO: "water takes too long to show up after drawn"; "there should be nothing to compute, every calculation should
  happen on export, same with dirt. Editor only draws where stuff is. Export computes or on escape."
- Water: every piece is drawn as boxes over its filled rectangles (`WaterLayer.RebuildPools`, also for box water now);
  `Rebuild` / `RebuildSoon` no longer run the export's per-pixel pass. Before: after letting go of a box nothing showed
  until that whole-map pass finished in the background (~90 ms on an empty level, ~0.45 s on the dam), and the
  following `ObjectsChanged` queued a second pass. Now the release takes ~6.5 ms with the water on screen, no pass.
  The exact water (clipped at wall faces, as exported) runs in the background when the Esc menu opens
  (`ShowExact`) and replaces the box water until the next change; tests use `RebuildExactNow`. The export computes its
  own as before.
- Dirt: `DirtAreas.Rebuild` redid every area (hashing all their columns) on any change: ~100 ms per added / removed
  area on a map with 3000 areas. Now `RebuildAreas` is incremental: the added / removed areas, every area within one
  column of them, and on from each area whose own top moved (stacked dirt, flat tops). 3000 areas: add 6.5 ms, remove
  3 ms. `ClearCache` (base world swap) and a RaiseUu / Superflat change rebuild all.
- Tests: water-sweep 8 (drawn at once, no pass; Esc shows the exact water; the next change boxes again), terrain
  (3000-area timing, neighbours only, a change two deep under stacked dirt redraws the top one), aim (wall clipping via
  the exact water), round1, round2, build, pipe, delete, wheel, controls, dirt-delete, brush, gizmo, block-snap,
  import. Not by hand: the look of box water beside walls (it is no longer clipped at wall faces until Esc).
### Dirt area: B for a flush (level) top, on selected areas (2026-12-22)
- PO: a dirt area's top can be flat instead of curving with the terrain; B switches it, on selections only (not for new
  sweeps). In Select / Move / Rotate / Scale, B with dirt areas selected (`ToggleFlush`): any that follows the ground ->
  all flush, else all follow again; one undo step; the boxes refit. `Area.Flat`: one level top, its raise above the
  highest ground (and earlier dirt) it covers (`DirtAreas.FlatTopUu`, cached per area, cleared with the column tops).
  Export goes through `TopUu`, so the game gets the flat top. The selection box: top = level, bottom = lowest ground.
  Saved as `"flat": true`.
- Key list with a dirt area selected: "B · flush top / follow ground" (second line); F1 lists it.
- Tests: terrain 23 (a new sweep ignores B, B on a selected area over a 1.5 m step, key list line, box, B back, undo,
  save / load), controls, round1, round2, brush, delete, wheel, aim, gizmo, import. controls failed once with all test
  windows open (the key-hint corner checks in a small window) and passed alone. Shot `terrain/dirt_flush_top`.

### Selection outline: no gaps where selected pieces meet (2026-12-22)
- PO screenshot: two selected walls end to end had a gap / notch in their long edges at the joint and uneven lines.
  The edge shader (`ObjectLayer.Edges`) drew only the nearest edge of each face pixel; near the joint that was the
  seam between the two selected walls (left out), so the long edge beside it went missing for a line's width; on a
  narrow face (a wall's top) each edge only got half the face. Now `edge_line()` works out both edges of the face and
  the stronger one is drawn. Reproduced with probe shots `outline_multi` / `outline_multi_close` in `controls` (notch
  before, straight lines after).
- `controls`: the axis checks put the camera near their block (earlier probe shots left it far away: one failure).
- Tests: controls 58, round1, round2, build, gizmo, aim, block-snap, pipe. Not by hand: a big selection with many
  joints (the shader keeps 24 neighbour boxes).
### Gizmo follows the look, live box select, joined outlines, hotbar hint (2026-12-22)
- Move / Rotate / Scale: the gizmo goes to the object looked at, no click (`GizmoToAimed`); it stays while the
  crosshair is within 40 px of its own handles, while dragging, and with several objects selected; dirt / water still
  take a click. A hold-and-drag move takes the gizmo along (`GizmoCentre` during `_moving`, `EndMove` keeps it there):
  it stayed at the old click point.
- Box select: what the box would take is lit (hover look) while sweeping (`ObjectLayer.SetPreview`), cleared on release.
- Selection outline: an edge was left out wherever any box touched it, so a selected wall against an unselected one had
  an open border. Now only edges between outlined pieces are seams (`nb_own` in the edge shader). Probe shots
  `outline_front / steep / above` in `controls`.
- Key list: "X / Y / Z + scroll" lines shortened ("nudge", "one axis"). Ctrl + scroll for the hotbar: a small pill on
  the hotbar's top right (`DrawHotbarHint`), left out with key hints Off or where the key list is.
- Tests: controls 58, round1, round2, build, gizmo, pipe, aim, terrain, block-snap, delete, brush, wheel (block-snap and
  brush failed once with all windows open, passed alone). Not by hand: the gizmo following while flying around a busy
  scene.
- Open for the next round (PO): snapping needs fixing (no details yet).
### Key list stays on gizmo handles; box select fixed (2026-12-22)
- PO: "gizmo handle hides keys, fix that" (the earlier change hid the list on a handle). Now `HandleChips()`: on a
  handle the list's first line says what it does ("Hold LMB: move along X", "turn about Z", "resize width" plus
  "Hold Ctrl: one side only", pool "water level", goal "target water depth"), then the tool's other keys; while
  dragging only the handle's own lines. The "This handle: …" hint shows only when the key list is Off.
- PO: "select area does only work half the time". Reproduced in `controls` first, two causes:
  - Box select (`EditorScreen.SelectBox.cs`): an object counted only when its pivot was inside a 3 m box that started
    20 cm under the lower corner, so a block up on a wall (or a tall piece) was missed. Now: its middle inside the swept
    rectangle and any part of its height inside the box; the box reaches 5 m (was 3, wheel as before) over the higher
    corner, from 50 cm under the lower one. Then (PO): everything that touches the box is selected (`Touches`: the
    object's turned box against the upright box, separating axes), so a wall reaching in counts; a turned wall whose
    bounds overlap but which does not touch stays out. Floors under the box are taken too (PO chose this).
  - A click had to keep the exact same view; a hair of mouse movement (0.6°) made it a tiny box of nothing. Now a
    click when the start point is still within 24 px of the crosshair.
- Tests: controls 52, round1, round2, build, gizmo, aim, terrain, pipe, block-snap, delete. Not by hand.
### Moving a dirt area no longer stretches it (2026-12-22)
- PO screenshot: a selected dirt area moved with the gizmo grew. Two causes in `SyncTerrainProxies`
  (`EditorScreen.TerrainEdit.cs`): moving up raised the area's top (its Raise, height above the ground), so it grew
  from the ground; and each edge was rounded to the 30 cm columns on its own (round half to even), so half a column
  across made it a column wider or narrower. Reproduced in `terrain` first (raise 150 -> 270, width 11 -> 10 columns).
- Now a change that keeps the box's size is a move: whole columns from the last applied place, width kept; a dirt area
  keeps its height above the ground of the new place and its box sits there. A single water rectangle moves the same
  way (its level still follows the box's top). Resizing (Scale, the box's top) works as before.
- Move's up arrow is locked (grey) for a dirt area: its height is Scale's.
- Tests: terrain 16 (three moves, a real arrow drag in small steps), gizmo, round1, round2, aim, brush, dirt-delete,
  water-sweep, controls. Not by hand: a free drag (hold left) of a dirt area over uneven ground.
### Key hints: any corner, hidden on handles, X / Y / Z + wheel everywhere (2026-12-22)
- `AppSettings.KeyHints`: Bottom left (default) / Bottom right / Top left (under the info panel `_topLeft`) / Top
  right (under the key column `_rightCol`, so under the tutorial card too) / Beside the crosshair / Off. Settings >
  Display and the Esc button step through them. Bottom corners move up above the hotbar when they would touch it.
- The list hides while the crosshair is on a gizmo handle or one is dragged (the "This handle: …" line says what it
  does) and while the H / F1 list is open.
- X / Y / Z now mean one thing in Move, Rotate and Scale: hold + wheel = nudge along (Move, 10 cm or a grid step
  with Snap, new) / turn about (Rotate) / size along (Scale) that axis; held during a Move drag = only along it. Shown
  as "X / Y / Z + SCROLL (mouse)" lines; F1 lists name it for all three.
- Fixed with it: Z held during a Move drag froze the object (now up / down by looking); with Snap the grid shifted an
  axis-locked drag sideways (the lock now applies after the grid); Rotate with Z held could take the last ring's axis.
- Lines reworded to say what happens ("stop placing", "place a row", "object settings", "draw dirt", "remove water",
  "box / pool", "take its material", "next object here", "Hold Ctrl: drag one side only").
- Test `aim`: the delete check read the removed "Click to delete the X" hint; it now checks the aimed object.
- Tests: controls 50, round1 23, round2 64, build 49, gizmo 10, pipe 12, block-snap 20, aim 20.
- Not by hand: the X / Y / Z keys on the German keyboard (labels, so Z should be the Z key), the Esc button, the
  Settings row.
### Key list in the bottom right corner, setting to hide it (2026-12-22)
- PO: the list beside the crosshair felt like it moved with the cursor; "one axis" (X / Y / Z) was wrong; wanted a
  setting to hide it. Now fixed in the bottom right corner right of the hotbar by default (`Crosshair.ChipsWhere`,
  `RefreshChips()`); hidden while the H / F1 key list is open. The live-value hint stays under the crosshair.
- `AppSettings.KeyHints` (`key_hints`: 0 bottom right, 1 beside the crosshair, 2 off). Settings page > Display > "Key
  hints" (not on first start), and Esc menu "Key hints: …" steps through the three (saved at once).
- Move: no X / Y / Z line any more (X / Y / Z only acts during a drag; the F1 list still names it).
- Tests: controls 43 (corner, off, no axis line), round1 23, round2 64. Not seen: the Settings row on screen (the page
  is taller than the window in the shot), the Esc button by hand.
### Key list checked against the input code, less clutter (2026-12-22)
- PO: too much clutter, the list sat too high, the tag showed two values, bottom hints doubtful, some keys wrong.
- The list's first line is now level with the crosshair and the list goes down (`DrawChips`, `top = c.Y - Row / 2`).
- `ToolChips()` rewritten against the real input code; it follows the state (placing a row, box select, dragging,
  sweeping dirt, drawing water). Were wrong: Rotate "turn freely" (it is: wheel turns, hold left drags a ring),
  Scale had no drag line, Paint middle click is "pick material", Place lacked hold-for-a-row, Water / brush / blob
  lacked right click remove, B and + / -. Ramp: + / - tilt. Delete: V next piece here.
- Bottom hints: kept only for live values (sizes, depths, tilt, snap state, pool state, what the aimed handle does),
  drawn as one small line under the list (`DrawHint`). Removed every hint that repeated keys ("Click to place…",
  "Hold left and drag: …", "Hold left to move the X" and so on).
- Name tags: only the aimed object gets one, one style, name only (no size line). Dots smaller (9 → 6 px).
- Test `pipe`: the gizmo-anchor check still expected the gizmo to stay put while dragging; since finding 7 it travels
  with the object, so the check now expects that (it failed with the round-2 work, passed on HEAD).
- Tests: controls 40, round1 23, round2 64, build 49, pipe 12, gizmo 10.
- Not checked by hand: the list mid-sweep / mid-drag, a busy scene, the snap Label3D next to the list.
### Cursor helpers redone after a building game's look, then decluttered (2026-12-21)
- `Crosshair.DrawChips`: the tool's actions as a list right of the crosshair on a thin amber bar; pills of one width,
  the ACTION in capitals left, the keys in one right-aligned column: amber key or amber mouse (pressed button cyan),
  a small cyan HOLD for held keys and SCROLL for the wheel. With a tool hint the list ends above it, else centred.
  The hint has the same pill look. Smaller and more see-through than the first try (PO: cluttered).
- No big info card any more (PO: too intrusive, odd place): the aimed object's name tag sits at its yellow dot,
  a bit brighter, a thin yellow edge on the dot's side, its size (W × D × H m, locked / hidden) in a small second line.
  Tags that would cut into the list move to the left of their dot (`MidTags.Avoid`). The Select hint "Click to select
  the X" is gone.
- Tests: controls 40 (list right of the crosshair, the aimed tag with its size, nothing on the list).
- Tutorial step 7 said "fly up while sweeping" for the dirt height; it is the wheel while holding left (fixed).
### Setup page rework (2026-12-21)
- PO: the setup page needed rework; its fields stay empty until the editor detects DrainSim. `Ui/SetupScreen.cs`:
  one centred column (at most 920 wide; nothing cut off at the right at 125-133 %), folder rows with the label
  above the field, long notes and checkboxes wrap, Back / Save / Continue in a footer that stays on screen.
- First start: three cards (1 Text size, 2 DrainSim, 3 Your levels); the rest only under Settings. The fields start
  empty; 0.4 s after the page opens the Steam libraries are searched ("Looking for DrainSim…"), then the DrainSim
  folder, the SaveScenes status and the project folder fill in. Not found: a note to Browse. "Open the editor on"
  only with two screens or more. Continue says what it still needs.
- Dev: `--ui-shot-wait S` waits S seconds more before a `--ui-shot`.
### B4 tutorial replaces the tour; no Oodle (2026-12-21)
- `EditorScreen.Onboarding.cs`: learn-by-doing tutorial, 15 steps, ticks itself off; hidden keys (V, middle click,
  Ctrl+Z, H, F2, F3...) included; inverted-mouse question in step 1. First start asks; Esc › Tutorial. The tour file
  is deleted. Details: `round-2-plan.md` (B4). Hand test still to do: first start, "My first level".
- `play.sh` (repo root, builds first): `./play.sh` as usual; `./play.sh clean` moves settings.json aside
  (`settings.json.bak-DATE`) for a first start; `./play.sh tutorial` (new App flag `--tutorial`) opens a new
  "My first level" with the tutorial running. Extra arguments go through to the editor.
- Godot editor toolbar: addon `godot/addons/dsme_run` (enabled in project.godot) adds a run-mode picker and
  "▶ Run mode": Normal, Clean start, Tutorial, Clean start + tutorial, Setup page preview. It sets
  `editor/run/main_run_args` only for that run. Godot's "Customize Run Instances" was not used: it starts every
  configured instance at once. New app flag `--clean-start` (settings.json → settings.json.bak-DATE, then a first start).
- PO: no Oodle/ooz decoder at all (licence). Game story levels are not importable; that stays.
### Mud count and grow time on clogged drains (2026-12-21)
- PO follow-up: GrowTime (template default 10) is in the E menu too; MudLift is no longer shown (fixed at 10 cm,
  `SceneExporter.MudDrainLift`; a value saved earlier still applies).
- PO: the E menu of a drain sets its mud amount. `MudCount` (the game's field on the mud actor, template default 100,
  Eldwick 170) is now a setting of the clogged drains (`clogged_drain`, `_open`, `_v2`) and goes into the export as is.
  Drains placed before get the prefab's missing settings when their E menu opens (`EditorScreen.Props.cs`). Not checked
  in game: whether a different count changes how long clearing takes. Test: `controls`.
### Round 2 findings 4, 5, 7 (2026-12-21)
- Water strip hint "Sources & drains: Tab › Water". Esc menu: Play in DrainSim (F5) / Save / Preview in DrainSim's level (was: Send to)
  editor / Publish (map name) (`PublishLabel`); Finish screen says PUBLISH / Export for publishing / READY TO PUBLISH.
- Gizmo always follows the object (`GizmoFollows` true at start); F6 removed; camera follow is
  `AppSettings.CameraFollowsGizmo` under Settings › Experimental. Tests: `controls gizmo round1 round2`.
### Default hotbar cleaned up (2026-12-21)
- Round 2 B5: wall, floor, ramp, stairs, block, dirt area, standing water, water source, drain grate. Saved hotbars are
  replaced once (`AppSettings.HotbarVersion` 3, `MigrateHotbar`). Slot look unchanged; chips lift over the mode strip.
### Object dots only near the cursor, with name tags (2026-12-21)
- Round 2 finding 3: `UpdateMidpoints` keeps the dots within 20 % of the screen height of the aim point (hovered /
  selected: always) and within 20 m of the camera (selected: 50 m); the 5 nearest get name tags (`MidTags`, a HUD control). The key chips now sit above the hotbar.
  Test: `controls`.
### Interface size from the screen on first start (2026-12-21)
- Round 2 C1: `AppSettings.DetectUiScale` (screen height / desktop scale, 75-300 %), preselected and applied live on the
  first-start Setup page (Display card first). `--screen setup-first --screen-height H` shows it without saving.
### Key chips under the crosshair (2026-12-21)
- Round 2 B1: `Crosshair.Chips` draws the current tool's main keys plus "Q tools" as key caps under the hint;
  `ToolChips()` in `EditorScreen.Tools.cs` (set from `UpdateKeymap`). Test: `controls`.
### Slim HUD, keys on F1, expert view on F2 (2026-12-21)
- Round 2 findings 1 / 8 and B2: the key panel starts closed ("F1 KEYS" chip; F1 cycles tool keys / all keys / closed);
  the top-left panel is needs, title and one row (mode + tool, the description as hover hint). F2 = expert view
  (`_expert`, `ApplyExpertView` in `EditorScreen.Tools.cs`): folder, dirt numbers, position bubble, box markers, FPS.
  Test: `controls` (saves hud_*.png under `$DSME_SHOTS/controls` when set).
### Placement: every placement is supported (2026-12-21)
- PO round 2: "aimed at the floor it stands on the floor, aimed at an object it sits on a snap point" (snap points left
  to us). Aimed at a side, any held object touches that side at the aimed spot and drops onto what is under it
  (`PlaceAgainst` / `DropToSupport` in `EditorScreen.Placing.cs`; `SnapToFace` drops too); an underside puts it on the
  floor below; tops and top edges stack as before. Lying pipes still go through walls (`IsLaidPipe`). Snap dots with a
  name tag on the aimed object: `EditorScreen.SnapPoints.cs` (`MidDisc` now takes a mesh). Details in
  `round-2-plan.md`. Build suite: the wall-side face-snap check now expects the block on the ground; 2 new checks.
### Round 2 decisions, Q wheel on top (2026-12-21)
- PO answered the round-2 proposals: decisions and order in `round-2-plan.md` (placement rule to confirm; findings
  4, 5, 7 to discuss). Done: the Q wheel opens above the HUD and dims the screen (`ToolWheel.Open` / `_Draw`); wheel
  27 and controls 9 checks pass.
### Import scene: any folder or file (2026-12-21)
- PO: the import needs a path choice, so maps from other places can be used too. `Ui/ImportPanel.cs` has two new buttons:
  "Add a folder…" (saved in settings.json as `import_dirs`; the folder is searched itself and one level down, and each one
  has a Remove button) and "Import a file…" (any scene .json). Scenes found twice are listed once. Dev: `--import-panel
  --import-dir DIR` (this run only). Import suite: 23 passed (2 new checks on the list). The system file dialogs were
  not clicked by hand.
### Outside tester feedback, fix proposals (2026-12-21, no code changed)
- Tester's video notes triaged in `feedback-round-2.md`; proposals page with screenshots in
  `proposal-round-2/index.html` (also an artifact, private to the PO). PO said: plan first, no fixes until agreed.
- Floating ghost (video 3:45) reproduced on a flat showcase level: aimed at a wall's side, a held block or pump hangs on
  the face. Causes: `UpdateGhost` side-face branch (`EditorScreen.Placing.cs:47`, non-pieces centred at the aimed
  height) and face snapping for pieces (ux-issues #5). Recommended: gravity first (drop to the floor below, Alt keeps
  height) plus a drop line.
- Walk-through findings: the KEYS / info panels cover the selected object and its gizmo at 1920x1080; the Q wheel draws
  under the KEYS panel (Select / Move / Rotate hidden); midpoint dots everywhere; "Water" in Tab and in Q; three export
  buttons in Esc without a hint; "F6 (experiment)" in the Move key list.
### Pak levels, smooth dirt seams (2026-12-20)
- PO: Vesper Hollow's pak models were not placed. That scene loads a level from its pak as its world (stream loader
  `CustomLevel` "/Vesper/Maps/Vault"); the scene JSON only holds the valley model. `Paks/PakLevel.cs` reads the cooked
  level (.umap + .uexp) from the pak: StaticMeshComponents (unversioned properties of this engine: StaticMesh at schema
  index 4, location / rotation / scale at 161 / 162 / 163 as doubles, one-byte flags after, 20 bytes of tail; read from
  the end and checked), foliage (the instance list: element size 128, count, one double matrix per copy) and a count of
  the rest (lights). The importer places them when the pak is in the library (else a note says to add it), at the
  loader's CustomLocation: 3095 models + 16905 foliage copies; `LevelBudget` 20000 keeps the biggest copies (34000 grass
  copies left out, noted). Lights are listed as left out. `--pak-extract PAK --match TEXT --out DIR` (developer) writes
  pak entries out for study.
- The yellow dots that covered the imported map were the editor's object midpoints (one per object within 50 m): pak
  models now get one only when hovered or selected.
- PO: imported dirt was chunky. It came in as dirt blocks (straight columns in game too) and every area is drawn with a
  flat top, so a slope was a staircase. Now plain areas, and `DirtAreas.BuildMesh` draws a seam between neighbouring
  dirt whose tops differ by at most `SmoothSeamUu` (30 cm) as a slope (corner = mean of the tops around it). Blocks and
  the placing preview keep straight edges; one area alone looks as before.
- Checked: import suite 21/21 (new: rotator and foliage matrix -> quaternion), terrain, brush, aim, block-snap,
  dirt-delete, water-sweep, round1, round2, paks all ok. Vesper Hollow imports in 2 s and opens in 8 s at 1.9 GB.
  Not checked: an imported pak level exported and played in game; the PO's own vesper_hollow levels were imported before
  the fix (import again).

### Scene importer (2026-12-19)
- Start menu > **Import scene** (`Ui/ImportPanel.cs`) lists the scenes in SaveScenes and the subscribed Workshop items;
  `SceneImporter.cs` makes a new level from one: base world, weather, start, truck, goals, boxes (material by path; a box at
  a building piece's default size becomes that piece), the game's objects (by template class or mesh, settings, text),
  pak models when the pak is in the library, dirt and standing water. It undoes the exporter's own additions (spawn pad,
  hidden pit, grates, cores, the player start's dirt lift). The report lists what was left out (meshes with no prefab,
  other materials). `--import-scene path.json` imports from the command line; `--import-panel` opens the list (pictures).
- Dirt: `Formats/VoxelReader.cs` reads both voxel layouts: ours (every chunk) and the game's newer one (after the values
  an int32 count + int16 values of uniform chunks, then 20 bytes, the record count, records; only changed chunks). The
  top per column is the zero crossing (v = 8191.43 per voxel); editor exports lie `DirtLift` higher, game saves do not.
  Columns become plain dirt areas (merged within 15 cm, coarser on slopes; not blocks, which export as straight
  columns). Dug holes are reported, not imported. A thin layer with air under it (dirt lying on a model, e.g. a cave
  floor) becomes dirt down to the ground: hidden inside the model, not floating.
- Water: `Formats/ExrReader.cs`; wet pixels (Velocity.B > 0) give the surface (Height - 9 - 1741), merged into rectangles
  that may cover dry ground above them (no overlaps).
- Budgets: at most 3000 dirt areas and 3000 water rectangles (rounded coarser, then only the biggest kept, with a note).
  All 21 Workshop maps on the PO's disk import in about 2 s each, under 1.3 GB.
- Memory fix in `DirtAreas.ColumnTops`: the per-column cache held a slot for every area (24 KB per column with 3000
  areas, about 6 GB for a map's water pass). Now only the covering areas, found through a 16-voxel block index. A
  3000 + 3000 map opens in under 5 s at 2.3 GB (before: over 4 GB, never finished).
- Run real scenes and big maps one at a time under a memory cap (`systemd-run --user --scope -p MemoryMax=4G ...`):
  six imports in parallel plus a huge map once used all the RAM.
- Test: `./run_tests.sh import` (round trip: export a small level, import it, compare objects, dirt per column, water
  per pixel; quaternion -> rotator). Not tested: the Import button clicked by hand, and imported maps played in game.

### Water, floor and goals of imported maps (2026-12-25)
PO: imported a Workshop map, exported it, "water/goals/bottom didnt work". Causes and what is done now:
- **Water:** 5 of 22 Workshop maps on the PO's disk have an empty depth picture (Velocity.B = 0 everywhere). Then depth =
  Height - ground - 9 (`SceneImporter.ReadWater`; in the 17 others Height - ground = depth + 9 holds).
- **The game's pictures lie 12 to 15 cm over the real models** (six maps). `PictureOffset` measures it per scene (median
  under the water, over the ground our export writes) and lowers the water by it, so the depth stays the same.
- **Bottom:** a pak model without the tag FluxHide is the water's ground. The importer keeps that (`BlocksWater`, now also
  a checkbox for pak models; placed ones stay off), and `Paks/PakFloor.cs` draws the model's triangles from above, 15 cm
  per pixel: used by `WaterLayer.Ground` (`Floor`), the start pictures and the goals' start depth.
- **`PlacedObject.Kept`** (level.json `kept`): what a scene says about a piece and the editor has no field for: tags
  (BreachActor), collision, physics, lamp colours, a crossing's far end, a goal's ScanSize / ScanLocation / MaxHeight.
  Written back by `WithKept` / `GoalArea`; MaxHeight only while the water level over the goal is unchanged.
- **What a scene leaves out stays out** (`Kept` NoComponent / Without). The PO saw the bricks hidden in the map's dam float
  over the wall: its two dirt blockers have no ComponentsTree (game default), our template wrote `BlockAll`, so the box round
  the dam was solid and threw them out (it also blocked the player). Fixed, checked in game by the PO (the dam breaking itself: not reported).
- Drains from other makers' scenes get no extra grate (`Cover` 0). The report says how much water is lost in dug pits and
  how much stands on models that were left out.
- Checked: five maps imported and exported again, picture against picture. The PO's map: 218,642 of 218,788 wet pixels, same
  depth, goals identical. Still lost: BP_NavmeshBlocker, water in dug pits, floors whose pak is not under Paks. A level
  imported before this has to be imported again.

### Tour covers every main menu (2026-12-19)
- The first-start tour (`EditorScreen.Tour.cs`, Esc: "Show the tour") has nine cards, each a lead and key -> meaning
  rows: look and fly, Q toolbelt, Tab prefab menu, placing, E object settings, selecting, dirt and water, Esc menu,
  what a level needs. Back / Skip / Next; the old card said "hold E for actions" (E opens the object settings now).
  Check in the controls suite (Back, Next, Skip).
- Editor shadows: the sun's shadow over 200 m (was 600) and at least 0.6 opacity in bad weather. SSAO did not show in
  the editor (computed, not applied; works in a bare scene in this project), left out.

### Code review refactor, two passes (2026-12-19)
- An independent reviewer wrote `code-review-2026-12-19.md` (top 10) and, after those were done,
  `code-review-2026-12-19-pass2.md` (top 20). All 30 are done (commits 636e8c7 .. "Review pass 2, 19-20").
- Pass 1: dead export code gone; dirt edits / undo redraw water once in the background; aim answers once per frame;
  midpoints / outline rebuilt on change only; `WaterFill.cs` with a cached blocker index and a cancellable Pool preview
  job; tests and jobs to `SelfTests/` started from tables; Tools.cs / Handles.cs split (see Editor); comment cleanup.
- Pass 2 fixes: "water flows around it" now reaches the fill and gauge (regression; round2 check, shown to fail without
  the fix); dirt / water box drags no longer redraw all water per frame; version counters on dirt, water and object moves
  (pool overflow key, aim memo, midpoints); typing in the properties panel updates water (`ObjectsEdited`); cheaper
  `ObjectsChanged` (hash key, needs bar on change); scale drags stretch the node and build once on release (gizmo check);
  unchanged pool boxes and floors are kept; pak prefabs in a ConcurrentDictionary (background water pass);
  zones / dialogs / intersections / dirt-ball aim cached; export pit check hoisted; split leftovers moved;
  `WaterLayer.Pixels` removed (tests: `ExportWaterPixels()`); `HandleToolInput` split; test hooks in `TestHooks`;
  `--test-tools` removed; dated "PO yyyy-mm-dd" tags stripped from comments (reasons kept).
- All 16 suites pass (flakes above). Not measured on the dam level after pass 2.

### Gizmo release no longer freezes; box outline at grazing angles (2026-12-19)
- Moving a water-holding piece redrew the water on the main thread: the export's water pass runs over the whole
  1024 x 1024 map, ~0.4 s on the dam level, one frozen frame after every gizmo release (PO: "gizmo lags after using it").
  Object changes now redraw it on a worker thread (`WaterLayer.RebuildSoon`, copies of dirt / water / objects from
  `DirtAreas.Snapshot`, `WaterLayer.Snapshot`); the new water shows ~0.5 s later. `Rebuild()` stays synchronous (dirt edits,
  tests, export) and discards a background result that is older. Measured: release frame 437 ms -> 8 ms.
- Box-part outline (selection / hover): the line width is measured across its own edge in pixels; at grazing angles the
  far edges grew into wide yellow wedges.
- Player start worker model turned to face the start's +X (`AssetModels` Turn 270, was 180): in the editor it faced +Y,
  90° left of where the game puts the player. Its picture in the prefab menu was not re-rendered.
- Outline seams: an edge of the hovered / selected box part whose face lies against another box part (gap under 7 mm) or
  inside one is not drawn (`ObjectLayer.Neighbours`, up to 24 boxes within 1 cm, every frame; shader `in_neighbour`).
  Flush walls showed a line where they meet (PO 2026-12-19). Edges deep inside a block (over 1.2 cm) are drawn through
  that block, white at 60 % (PO chose "outline through the block"); the shader does its own depth test for this and
  only shows a hidden edge when what hides it is the surface of the block it is buried in. The crossing lines (inside
  corners where the selection enters a block) stay, now white instead of yellow (PO).
- Outline line widths are in pixels everywhere (PO 2026-12-19: "make line thickness everywhere work"): crossing lines
  measure their width with the screen gradient of the signed distance (of abs() it cancelled out on the line and its
  middle showed dark dots) (were metres per pixel along the face: wide at grazing
  views), a buried edge is split between its two faces like a visible one (was drawn full width by both), and the 4 mm
  minimum is gone (lines got thicker close up).
- Height magnet (PO 2026-12-19: "I don't get this properly aligned vertically", dam walls 25/26 with tops 15 cm apart):
  with Snap on, Move along the up arrow, Scale on height (both sides) and Ctrl-stretch of the top or bottom put the
  moving face exactly on the top or bottom of an upright box piece within 2 m beside it, when it comes within 12 cm
  (`SnapHeight`). The 15 cm steps count from the start (Move) or keep the middle (Scale), so a face could not meet a
  neighbour's face off those steps. A stretched height is no longer rounded to 15 cm on release (only width / length,
  for the water grid). Check in `--test-build`.
- Pool gizmo: the gauge (PO 2026-12-19 picked B; the arrow A and its F7 switch are removed). History: two styles to try (PO 2026-12-19 "make the pool gizmo simpler, the only thing we change is the
  height"; asked to test A and B). A selected Pool shows only its rim (no box down to the ground) and one level handle
  with any gizmo tool; F7 switches A (one up / down arrow on the surface) and B (a gauge from the floor to the
  overflow, a tab at the level, red dashes where it overflows). Tags show level, depth, floor, overflow. Code:
  `EditorScreen.PoolGizmo.cs` (hooks at the top of StartGizmoDrag / FeedGizmoDrag / EndGizmoDrag and in UpdateGizmo).
  The floor counts floor pieces (the dirt under them is not the floor); the overflow is the lowest barrier around the
  pool, checked with a fill just above it (dam: 100 ms, once per selection). A drag stops at the floor + 5 cm and at
  the wall top; on release the basin is filled again at the new level (covers / uncovers low steps). Undo works.
  Picking: water whose surface is in front of the aimed object wins the click (PickObject / TerrainProxyAt; V then
  cycles to the object). Before, a click on the dam's pool selected the floor piece under it (water has no collider),
  so after picking Move from the Q wheel the pool got no level gizmo and F7 seemed to do nothing (PO report).
  Water tool, Pool mode (PO: "when Pool is picked with the wheel the gizmo doesn't change with F7"): a Pool click fills
  and selects the new pool, a click on an existing pool selects it (no second fill on top); its level gizmo shows and
  drags there too (`PoolInWaterTool`, `PoolToolClick`). Box mode shows no gizmo.
  Checked in round1 (10 checks, both styles; 2 for the pick; 2 for the Water tool).
  Level drag speed (PO: "fix the water redraw, it's only a box"): each 15 cm step redrew the whole map's water (the
  export pixel pass, ~0.45 s on the dam; its mesh only ~20 ms). Now WaterLayer keeps the last pass (`_lastPixels`);
  at drag start `BeginLift` splits it into the pool's own mesh and the rest (~45 ms once), the drag only moves the
  pool's mesh (`LiftTo`), and on release the real pass runs in the background (RebuildSoon), which hides the lift
  mesh when it lands. The refill on release is skipped when the outline cannot change (going up below the lowest
  barrier around it, going down above the highest floor in it). Dam: drag 2.4 ms/frame (was 0.5 s hitches per step),
  release ~55 ms, selecting ~0.1 s once (overflow search). Also fixed: a one-rectangle pool lost its Pool mark and
  group on any level change (SyncTerrainProxies built a new Body). Probe: `--test-pool-lag` (`--mid-shot`,
  `--after-shot` PNGs). Debug prints: DSME_POOL_DEBUG.
- Pool placement (PO 2026-12-19): in the Water tool's Pool mode the aimed basin is searched on a worker thread
  (`RunFill`, the fill search without editor state: blocker index + dirt snapshot; ComputeFill uses it too) up to
  PoolCap; the result is kept while the aim stays in it at the same level. Only a blue circle with a label (area,
  depth, "click fills") shows, on the planned surface at the crosshair (PO picked that over the basin's middle) - no
  blue area, no grid spikes, no midpoint dots while aiming. A click inside places from that search (no second one)
  and selects the new pool, whose gauge then drags the level. Aiming at an existing pool shows no preview.
- Pools are drawn as boxes (PO: "it renders the 15 cm grid, make it only a simple box"): `WaterLayer.RebuildPools`,
  a top per rectangle at the level, sides down to the pool's floor where it ends, a light rim line (editor only).
  The export's per-pixel pass (`DrawPixels`, the background `PixelJob`) leaves pools out; the export itself is
  unchanged. A level drag moves the pool's box (BeginLift/LiftTo), redrawn at release. Dam: drag ~2.3 ms/frame,
  release ~60 ms, water redraw with only the pool ~1 ms (was ~0.45 s).
- Pick order (PO 2026-12-19 "on goal / floor the floor was selected first"): the nearest hit comes first, volumes
  (goal area, glow) too; they used to go last, so a goal area on a floor piece lost to the floor. An object inside or
  behind a volume: V. Check: aim 8b.
- Pool limit 2,250 -> 9,000 m² (`PoolCap` 400,000 cells; PO 2026-12-19 "can't add a pool into the dam": the dam basin is
  3,776 m², closed by its walls, and was refused as "not enclosed"). The fill takes ~240 ms there; a click on open
  ground stops at the cap in ~0.6 s at most. The refusal now says whether the water ran out of the build area (and
  where) or hit the size limit. `--fill-water` aims the camera straight down at the spot first, so it starts on a
  floor piece's top like a click (it started on the dirt under the floor and found nothing to fill).
- Open: `WaterLayer.VolumeM3` counts depth from the dirt ground, not from floor pieces: the dam pool, 3 m deep, reads
  135,000 m³ (really ~11,000), just under the 136,000 m³ warning.
- Not checked by hand: the gizmo feel in the real editor; the water now lags the moved piece by about half a second.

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
- Selected box parts draw **white (were yellow) lines where they cut into another block** (`ObjectLayer.UpdateIntersections`, every frame;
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
The product owner's `Fixes.md` (12 sections; removed after the split) is turned into feature files in `review-rounds/features/` (dev folder), one per
point, plus two shared foundations: 00-a one aim query for all tools, 00-b one grid module. Nothing implemented
yet. Findings worth knowing before touching the code:
- Suspected **half-voxel shift**: exported dirt areas may sit 15 cm towards -X/-Y of where the editor draws them
  (`AreaDistance` edges at X0-0.5..X1+0.5 vs the mesh at X0..X1+1). Not yet checked in game (00-b, 07-2).
- Locked objects keep their colliders and **block** clicks to what is behind them; `PickObject` ignores dirt, so
  objects behind dirt can be picked (08).
- Water is edited per 30 cm voxel column but exported per 15.36 cm pixel, with a different ground model and
  invisible dry margins (10). The product owner wants water exactly on the water grid.
- The Rotate gizmo is drawn at the visual centre but turns objects about their pivot (09).
- Order, decisions of the day and open decisions: `review-rounds/features/README.md` (dev folder).

### Faster self-tests (2026-12-15)
`run_tests.sh` and the self-test speed-up (see "Tests"). Same results as before at 60 ticks; the two `--test-wheel`
failures and the broken `--test-tools` were there before.

## Release builds (2026-12-16)
- `.github/workflows/release.yml`: on a `v*` tag (or by hand) downloads Godot 4.7.2 .NET and its export templates
  (SHA-512 checked), exports the presets "Linux" and "Windows" (`godot/export_presets.cfg`), puts `godot/assets/` loose
  next to the program (without `.import` files) and zips both; a tag also publishes a GitHub release.
- Models are packed in the .pck (imported); `AssetModels.FilesFor` lists them through `ResourceLoader.ListDirectory`,
  not System.IO. `assets/icons` and `assets/textures` are excluded from the .pck and shipped loose next to the program,
  because they are read with System.IO: `LooseFiles.Path` maps `res://assets/...` to the project folder in the editor and
  to the program's folder in an export. Data files read
  through FileAccess (`*.json`, `*.r16`, `*.sav`) go into the .pck via the include filter.
- `godot/DrainSimMapEditor.sln` is required: without it the .NET export silently leaves out the C# code (the build then
  shows only the background colour).
- Tested 2026-12-16: the Windows export, copied to a clean folder, runs under Proton 11.0 in a fresh prefix: the setup
  page (DrainSim not found) and the editor on a copy of the mini site with models, textures, icons and water. Two bugs
  found and fixed: an empty DrainSim folder crashed the start (`GamePaths` called `GetFullPath("")`; blue screen only on a
  new PC), and the Water chip stayed red after opening a level (chips were built before the water loaded).
- **Not yet run**: the Linux export and the workflow on GitHub. Export templates are installed locally
  (`~/.local/share/godot/export_templates/4.7.2.stable.mono`).
- Personal paths: tracked files hold none (checked 2026-12-16); game paths come from the chosen DrainSim folder.
- Setup page: the Test in game note wrapped after every letter (it sat in the row without width); now on its own line.
  `--scroll-end` scrolls the setup page down for UI shots. Fake DrainSim folder for tests: an empty `DrainSim.exe` in
  `<x>/steamapps/common/DrainSim/` passes the setup page without touching the real game.

## PO fixes (2026-12-16, second list)
- **Blocks:** aimed at the ground beside an upright box piece, a held piece goes flush against it (`SnapBesidePiece`;
  same size: in line). Face snapping steps are 45 cm (3 water grid cells, was 50 cm), and after any snap to a piece on
  the water grid the held piece is put back on the grid (`SnapToPiece` -> `SnapToPieceRaw`). Test: `--test-block-snap`
  (also in `run_tests.sh`); `--test-build`'s face snap check now expects 45 cm steps.
- **Drains** (Water menu): *Open drain* (`open_grate`: new template = `sm_grateFrame` as a StaticMeshActor with the
  grate's sink, no lid), *Drain grate (to open)* (`grate`, unchanged: BP_Grate, lid opened with E), *Earth drain*
  (`earth_drain`: a water source at -40, scale 0.6 x 0.6, no frame), *Clogged drain* (unchanged). Export checked;
  **open drain and earth drain not yet played**. BP_Grate has no "open at start" setting (checked in the blueprint's names).
- **Goal area:** no ground ring under its beacon; the box is drawn where it is placed (bottom on the ground), the export
  still lifts the game's measuring box by Raise (default 30 cm) and a light frame inside the box shows that height.
  Zones (goal, glow) are picked only after real objects along the aim (`PickCandidates`).
- **Typing in the E dialog:** the camera ignored keys only when the main window had a focused text field; the dialog is
  its own window, so Shift (capital letters) flew down. `FlyCamera.Typing()` checks the embedded windows too (tested:
  0.158 m -> 0).

## PO fixes (2026-12-16, third list)
- **Blocks at 90°:** a held block turned 90° to the aimed block kept being turned back to its turn (row snapping): now
  only a piece in line (same turn or half round) continues the row; at 90° it keeps its turn and goes flush (T or L).
  Ramps still always continue the ramp (`round1` checks that). Tests in `--test-block-snap` (T and L).
- **Dialogs:** `Widgets.Confirm / Info / Prompt` now use `UiTheme.Shared` (the base world warning was Godot's gray
  default dialog).
- **E window open:** the camera takes no movement keys while any dialog window is open, focused field or not
  (`FlyCamera.Typing`); tested in `--test-block-snap`.
- **Dirt brush size:** + / - held now grows / shrinks the brush smoothly after 0.25 s (8 voxels a second), a tap is one
  step; the preview balls are one unit mesh scaled (a new mesh at every size). Measured before: a size step 1.9 ms, a
  long big stroke 2.4 ms a step, letting go 2 ms, so no slow code was found; the jumpy size was the likely stutter.
  `--test-brush` I, J, K.
- **Drain test map:** `--build-drain-test` with `--create-level "Drain test:0"`: four basins (4.2 m, 80 cm water), open
  drain / grate to open / earth drain on 15 cm dirt / clogged drain, a goal per basin named after its drain, player,
  van, generator and pump. Built into the PO's projects folder as `drain_test`. **Not played yet.**
- `--scroll-end` also scrolls the Finish form (screenshots of its checks).

## Drains after the PO's game test (2026-12-16)
- **Drain grate (open it) was open at start:** `BP_Grate` only swings its lid (its blueprint has no tag lookup, unlike
  `BP_FloodTrigger`), so the sink we attach always drains. The game has no closed grate; the drain the player opens is
  the **Clogged drain**. The grate is now just "Drain grate". PO (later): the openable grate is a way in (a hatch into a
  building), not a drain; its hint says so, and that our sink under it drains regardless.
- **Open drain (looked weird) and Earth drain (strange, not needed):** removed (prefabs, icons, the `open_grate`
  template, the frame look).
- **Clogged drain sat too low:** the mud actor is now exported 50 cm over the drain's bottom (`MudDrainLift`, was the
  box centre, 17.5 cm). The game's own test level has it 0 to 76 cm over its ground. **Estimate, check in game.**
- Drain test map: two basins now (grate, clogged drain); rebuilt into the PO's `drain_test` (the four-drain version is in
  its `backups` as `level_four_drains_*.json`).

## Drain variants (2026-12-16, PO's list after the second game test)
- **Eldwick** (Workshop 3855550727, on disk under steamapps/workshop/content/2963800/) uses two drain actors: the mud
  drain `BP_FluxNiagaraActorMud` (8; MudCount 170, GrowTime 3.53 = 600 / MudCount, FluxMultiplier 5.8) and the dig drain
  `BP_FluxNiagaraActorDig` (5; FluxMultiplier 10 / 16, TraceRadius 37). The mud blueprint has GrowTimer /
  f_GrowOverTime (cleared mud grows back); the dig blueprint traces a capsule for dirt and drains once it is dug out.
- **Water menu now:** Drain grate; *Storm drain* (`storm_drain`: BP_Grate at scale 2, the attached sink scales with it,
  box in prefab_sizes.json); *Storm drain (dirt in it)* (`storm_drain_dirt`: the dig drain (dig_spot template, scale
  1.5 x 3, FluxMultiplier 16, TraceRadius 60) under a big sm_grate cover with NoCollision, plus a dirt ball exported
  into the voxel save, `SceneExporter.StormDirt`); *Clogged drain (clogs again)* (`clogged_drain`, template GrowTime 10);
  *Clogged drain (stays open)* (`clogged_drain_open`: GrowTime 100000). Both clogged drains get the sm_grate cover.
- Attached actors (the grate's sink) now scale with the object's size in X / Y.
- **Mud height:** a per-drain setting `MudLift` (editor only, not written to the game), default 30 cm over the drain's
  bottom: 17.5 looked too low and 50 floated (PO's screenshot). The drain test map has three mud drains at 20 / 30 / 40
  cm north of the basins to settle it.
- Drains sit on the surface the editor places them on: on the dirt (z -3185.9) or on the floor without dirt (-3200);
  checked in both exports.
- Drain test maps in the PO's projects: `drain_test` (dirt ground, rebuilt; earlier version in its backups) and
  `drain_test_flat` (superflat without dirt); `--build-drain-test`, add `--superflat`. **None of the new variants played yet.**

## Mud height and flicker (2026-12-16, PO's third drain test)
- Both mud drains floated at MudLift 30 (and at 50 before); the first "too low" was the grate cover sunk in the ground.
  `MudDrainLift` is now 0 (Eldwick has its mud at the ground). The test maps' check row is at -10 / 0 / 10 cm.
- The grate cover under a clogged drain flickered: its bars lay exactly on the ground. Covers (`CoverClearance`, 2 cm)
  and the grate / storm drain frames now export 2 cm clear of the ground. **Not yet checked in game.**
- The PO's two drain maps were edited in place (MudLift values; old files in their backups as `level_mud30_*`).
- `run_tests.sh` starts all suites at once (15 Godot windows, a lot of RAM with the PO's editor open): run suites one at
  a time when the machine is busy, and `dotnet build-server shutdown` afterwards.
- Drain test maps: the clogging drain's basin is 8.4 x 8.4 m (the others 4.2 m); rebuilt into the PO's two maps, ids
  kept, old files in their backups as `level_small_basin_*`.
- **Mud height settled:** in the check row (-10 / 0 / 10 cm) the 10 cm one looks right in game (PO's screenshot); 0 and
  -10 sank into the grate. `MudDrainLift` and both clogged drains' default `MudLift` are 10 cm.
- The clogging drain's basin is now 12.6 x 12.6 m (three times the others): it works in game; the PO saw occasional
  flickering there (unclear what flickers: water, mud effect or the cover; open).

## Mud flicker on the clogging drain (2026-12-16, game side: not fixable in the export)
- PO: only the clogging mud drain (GrowTime 10) flickers / looks see-through, also in other maps; the stays-open one
  (GrowTime 100000) does not.
- Survey of the 16 Workshop maps with mud drains (steamapps/workshop/content/2963800/*/*.json): two setting families,
  the older default (ours: Scale 0.46 / 0.4 / 0.6, SpawnTransform z 0.7; Village Classic, North Works, Dome) and a newer
  one (Scale 0.4 / 0.39 / 0.43, ScaleOnLow 0.04 / 0.047 / 0.4, SpawnTransform 0.07 / 0.1 / 0.28, SourceAdjustOnLow 1.5;
  Eldwick, Lenny's Arcade, Bucks Castle, Glasshouse Cascade). Every other map has the mud actor **under** the ground
  (older settings -13 to -21 cm, newer -7 to -9 cm; from each map's Ground.exr, terrain z = 2750 - value, checked on
  our own upload: -10 / 0 / 10 exactly). Ours is the only one above (+10).
- Flicker check basin in both drain test maps (48 x 24 m: x -2400..2400, y 1200..3600; drains 9 m apart at y 2400),
  left to right from the player start (A at x +1800):
  A ours +10 cm, B ours +10 cm without the grate, C ours -15 cm, D newer settings +10 cm (`clogged_drain_v2`, legacy
  prefab, template `mud_drain_2`), E newer -7 cm. Editor-only settings `MudLift` and `Cover` (0 = no grate) are not
  written to the game. **Waiting for the PO's game test.**
- **Result (PO's game test):** A and B flickered (so not the grate), C and E were under the ground (not visible), D (newer
  settings at +10 cm) did not flicker. The `clogged_drain` template now has the newer settings, so both clogged drains
  (and every saved level) export with them; MudLift stays 10 cm. `mud_drain_2` / `clogged_drain_v2` are the same now
  (kept for the check basin). The PO edited `drain_test_flat` (flicker basin walls raised, a ladder): rebuild it only
  with their OK. **Re-test the clogging drain in game.**
- **Re-test:** still A and B flicker, D not. The exported A and D are identical except position and name, so the settings
  were not it. Every flickering drain so far stood at +X (basin +600, A, B, mini site +700), the calm one at -X (D).
- **Position check:** in both drain maps (edited in place, the PO's walls and ladder kept; old files in backups as
  `level_before_xrow_*`) the check basin now holds nine identical clogging drains (A's settings, +10 cm, with grate) at
  x -2000 to +2000, every 5 m, y 2400. Waiting for the PO's result.
- **Position check result:** of the nine identical drains (left to right from the player start = x +2000 to -2000)
  only no. 2 (x +1500) flickered, and it stopped once its mud had grown bigger. Earlier A, B flickered and D not, at
  other places. So: random per drain, only while the regrowing mud is small, also in other people's maps; the export
  is identical for all. Taken as the game's own rendering of the small regrowing mud. Kept: the newer mud settings
  (harmless), MudLift 10. The drain maps' check basin still has the nine drains (old files in their backups).
- **Dry drain row on the dirt ground** (`--add-drain-row` with `--open`; added to the PO's `drain_test`, old file in its
  backups as `level_before_dryrow_*`): the five drains at y -2200, 6 m apart, left to right from the player start grate,
  storm drain, storm drain (dirt in it), clogged (clogs again), clogged (stays open). Export: frames and covers 2 cm over
  the dirt, mud actors 10 cm, the dig drain at the dirt with its ball. Waiting for the PO's look in game.
- PO: the metal still sat slightly in the dirt: `CoverClearance` 2 -> 3 cm (grate covers and the grate / storm drain
  frames). Export only; the maps are unchanged.

## Church flood stone and custom terrain (2026-12-17, research only)
- **Church stone** = `BP_FloodTrigger` (`/Game/DrainSim/Blueprints`, same folder as `BP_Grate`, so a scene can probably
  spawn it). Mesh: Megascans small stone Var5, interactable (`DS_Interact_Flood`). Its code (name constants and calls read
  from the cooked uexp, scratch tool `names3.py`): `GetAllActorsWithTag("cutSceneSystem")`, then on each the
  `BPI_StartOnTag` calls `SkipSequenceTo` and `AdjustTimer`; the stone turns physical, gets an impulse and is destroyed.
  In 07_Church the tagged actor is `BP_CutsceneSystem`, which plays `Sequence_07_Church_Flood` (turns on
  `BP_FluxModifierSourceActor` 1/2/4/5 = the water, `BP_SuperDigger` destroys voxels, sounds, player teleport). That
  sequence is bound to the church map's own actors, and scenes can't bring new sequences: the stone alone floods nothing
  in a custom scene. Open: whether any editor actor (fountain, water source, dam breach) reacts when tagged
  `cutSceneSystem` (all carry the interface stubs; whether they implement `SkipSequenceTo` can't be told from names).
  Needs a game test. No Workshop map uses `BP_FloodTrigger`.
- **Custom terrain:** the voxel save already holds a real 3D distance field over the 153.6 m square, so any shape of
  diggable dirt (hills, valleys, slopes, from a heightmap image too) is possible with what `VoxelWriter` writes. Limits: it
  is all dirt (diggable; near the landscape drawn with the landscape's material), the water sim sees one ground height
  per position, digging drops the dirt above. Hard (undiggable) custom ground would need the newer voxel layout with a
  material block (not written yet) or meshes. The base world landscapes are fixed (Level 0-7), new ones impossible.
  Proposal only (needs PO approval).

- **How Eldwick has custom terrain (2026-12-17):** not voxels: it ships its own Unreal content paks in the Workshop item
  (`EldwickScenery.pak` 121 MB, `MedievalVillageScenery.pak` 2.4 GB, mounted as `DrainSim/Plugins/<Name>`), listed in the
  scene JSON under `"MountedPaks"`. The terrain is one StaticMeshActor `/EldwickScenery/Groundwork/SM_Eldwick` (117 MB
  mesh, NoCollision) plus riverbed / deck / limit meshes; the water is held by 411 `WaterBlocker`s; dirt and digging
  still come from its `_voxel.sav`. 14 other Workshop items ship paks the same way (Dome, Asian Village, Muehlenbach,
  Highway Valley, Bucks Castle, Lenny's Arcade, Glasshouse Cascade, Deadwood, ...). Making such a pak needs Unreal Editor
  (cooked assets for the game's engine version); our editor could at most reference an existing pak's meshes. Not built.
- **Pak import idea (PO 2026-12-18, research only, not approved/built):** the game has a checked importer
  ("QuietPak Selective Import 1.1.6", strings in `DrainSim-Win64-DebugGame.exe`): a scene's `MountedPaks` are file
  names **beside the scene JSON**; only legacy `.pak` (no IoStore), unencrypted, cooked Windows content of the matching
  engine (the game is UE 5.6.0); exactly one content plugin `Plugins/<Name>/` with one `AssetRegistry.bin`; only
  uasset/umap/uexp/ubulk/uptnl (no config, no binaries); `/Game`, `/Engine`, `/Script` roots refused, existing content
  can't be replaced; **imported Blueprint classes are not supported** (meshes, materials, textures only); it mounts a
  filtered private copy and writes `Logs/QuietPakImportReport.txt` / `QuietPakImportBlocked.txt`. Asset paths in the
  scene look like `/EldwickScenery/Groundwork/SM_Eldwick`. Workshop paks seen use Zlib (we can read it; Oodle only with
  the dev-only decoder). Eldwick's meshes: positions readable (`SM_Deck` 264 vertices in the uexp; the 700 KB ubulk is
  probably Nanite data, not decoded). Fab gives uncooked assets: someone must cook them in UE 5.6.
- Plan written: `docs/features/13-pak-library.md` (PO decisions: licence is the user's, show a hint; orientation and
  basic colour must work; size unlimited; reject paks the game would refuse). Waiting for approval; stage 1 is a manual
  game test with a pak from the PO. Snowwie88 avatar model: none found online (2026-12-18).

## Snowwie and the pak library (2026-12-18)

Later the same day:
- Game crash (solved 20:50): DrainSim quit about 10 s after every Steam start since its update at 18:39, before any map loads. Proton log: `vkQueuePresentKHR Exception 0xc0000005`, 4 s after the Steam overlay hooked in; started without Steam's launcher it ran. Fix: `DISABLE_VK_LAYER_VALVE_steam_overlay_1=1` in DrainSim's Steam launch options (the overlay's Vulkan layer crashes on present). Not our export. Launch options now also carry PROTON_LOG=1 (log in /mnt/games-fast/SteamLibrary/dsme_protonlog/); localconfig backup in ~/Documents/DrainSimMapEditor/localconfig.vdf.bak_2026-12-18. The test slot files were moved to ~/Documents/DrainSimMapEditor/removed_test_slot_2026-12-18/, saves backed up to savegames_backup_2026-12-18_1935/.
- Tint materials now use 32-hex GUID keys (MD5 of the colour) and the game's naming (MID_MI_CubicMetal_<n>, MI_CubicMetal_Child); every Workshop map uses such keys.
- Snowwie reshaped after the profile picture (900 px version): crooked tall hat, small round eyes, long carrot to the viewer's left, lopsided grin, scarf end with stripes and fringe on the viewer's right, forked arms, four buttons. Face parts are stuck to the head along its surface normal (Stuck/On/Om in Snowman.cs) so they read from every side; the grin is a chain of thin rods with beads, running into a sunken dark mouth with a white tooth, with a curled corner. He waves the shovel: raised in his -Y hand (the viewer's right), blade up and facing forward; it reaches about 2.7 m, above the object's 2.32 m box. 63 actors. In Snowman.cs +Y is his right (Unreal). Checked from 6 angles plus face close-ups; icon re-rendered.
- Snowwie's body measured on the 900 px picture (1 px = 0.262 uu): balls round seen from above but lower than wide (bottom 143 x 84, middle 105 x 76, head 74 round), hat pulled down over his head (brim at z 181), nose straight forward, face scaled onto the bigger head, mouth = thin wavy line into a set-in black triangle with a white tooth, scarf end follows the balls' surface (Front()), crooked tapering twig arms with forks and side twigs (Branch()). DefaultSize is now 145 x 210 x 226 (was 90 x 170 x 232): a snowman placed earlier keeps its old size and looks squashed until its size is reset (the dam level has one).
- **Snowwie (snowman)** prefab in Decoration (`Objects/Snowman.cs`): three snow balls, top hat with a purple band, carrot
  nose, coal eyes / smile / buttons, red-green scarf, twig arms and the game's shovel (`SM_Shovel_01`, for looks: the
  player can't pick it up) in his right hand. Exported as ~30 basic-shape actors with dynamic `MI_CubicMetal` tints
  (`templates/tint_material.json`, keys `EDITORTINT<hex>` in `Materials` / `DynamicMaterialLibrary`). Icon rendered.
  Not checked in game (the tint materials follow the Workshop maps' working pattern).
- **Feature 13 built** (`docs/features/13-pak-library.md`, "What was built"): pak library, check like the game's importer,
  models with their shape and colour in the menu, export with `MountedPaks` and the copy beside the scene. **Not checked
  in game.** First game test: add a Workshop pak (e.g. Winter Wonderland's) under Paks, place a model with an obvious
  front, Test in game, compare turn / place / scale; read `Logs/QuietPakImportReport.txt`.
- Dev: `--pak-library FILE` (another library and cache), `--pak-check PAK`, `--pak-add PAK`, `--paks-page` (UI shot).

## Game input tooling and in-game model check (2026-12-18, evening)
- `game_input.py` (in /mnt/games/projects/DrainSimMapEditor-dev/, outside the repo): keys, text (German layout), clicks, double-clicks, drags and the wheel for the game, through a
  virtual device on `/dev/uinput` (the user has rw on it; nothing installed). Coordinates are logical desktop pixels
  (DP-1 2294x960 at 0,0 is the game's monitor; `spectacle -b -n -m` grabs it at 1.5x). Used to get past "press any key",
  decline the crash-report prompt and drive the whiteboard and the game's level editor.
- The game's level editor is `DrainSim.exe -DrainSimEditor` (`flatpak run com.valvesoftware.Steam -applaunch 2963800
  -DrainSimEditor`). File > Open Scene lists SaveScenes. Outliner search + click selects (Details shows the transform);
  a double-click frames it, but the camera often lags one selection behind or frames from far away.
- Pak test from another map: Villagetest.pak (Fantastic Village Pack) models placed in our editor show placed and turned
  the same in the game's level editor and in the test slot map (Workshop item 3853867804).
- `--build-model-outlines` (TestMaps): all 64 game-model prefabs except barns, each in a black frame of our box with a
  white cube at its +X face; `--shot-list FILE` (lines `path x y z yaw pitch`) takes many pictures in one run without
  gizmo or midpoint dots. Result in game (scene dsme_models): 41 fit their frame and stand on the ground, long axes
  along the frame (cone, shovel, radio, pump, hydrant, hanging lamp, light switch box, lamp post, sandbag, fern, site
  light, construction light, inflatable barrier, both generators, fridge, pallets, grate cover, box pile, city street
  light, road closed, TV, wheelbarrow, snowman, bush, the three water tanks, town square lamp, street light, stairs,
  flood light trailer, concrete pipe, police car, car, passenger van, fountain, windmill, both firs, tree). Not seen
  clearly (camera): copper pipe, leak, wrench, bucket, safe, water vacuum, both clogged drains, rake, squeegee, drain
  grate, storm drain, storm drain (dirt), pump MK2-4, spillway, storage pipe, bulldozer. No model in game: point and
  spot light, water source, flood inflow.
- Findings: water_depot's stand-in (a water tower on stilts) does not look like the game's (a horizontal tank on a low
  wooden stand); its box matches. The light switch box's door stands open in game. The game's bush is smaller than its
  box.
- Scale handle fix (PO: "scaling on the red axis only scales to the right"): with Snap on a water-grid piece the
  handle grew the size in 15 cm steps and then aligned the edges to the grid; half a step per side rounded (half to
  even) back onto the same left edge every frame, so the piece only grew to one side. Now `ScaleBothSides` measures
  from the drag's start and changes water-grid pieces in 30 cm steps (15 cm each side). Check in the gizmo suite (fails
  on the old code: left 15, right 135 out).
- Paks page readability (PO 2026-12-18): the intro is a lead line plus short bullets; the licence warning sits in its
  own box as bullets (`PakLibrary.LicenceLines`); each pak card shows name, size, plugin, model count and "Workshop map
  <id>" instead of the long path. New "Open Workshop folder" button (`GamePaths.WorkshopDir`,
  steamapps/workshop/content/2963800, one folder per item with its .pak); Add pak... starts the file picker there.
  Shared Confirm / Info dialogs are 600 px wide with more line spacing. Dev: `--paks-page --paks-dialog` shoots the
  dialog shown before the first pak.
- Paks page, second pass (PO: "a human with simple knowledge should understand"): plain intro ("A pak is a file with
  3D models inside ... Tab menu under PAKS"), box "Who may use these models" (`LicenceLines`, also the dialog before the first pak),
  "Your paks". A one-click list of every downloaded Workshop map's paks was tried and removed (PO 2026-12-18: own maps
  only; publishing re-uploads the pak). "Open Workshop folder" is a bordered button under the intro (own published
  maps keep their pak there); "Add pak..." starts its picker there and asks "Did you make this pak, or did its maker
  allow you to use it?" (Yes, add it / Cancel) before every pak, not only the first (`hint_seen` is still written). "Your
  own models" note at the bottom (Unreal 5.6, one content plugin, Use Io Store and encryption off).
  `PakLibrary.Put/Remove` now reset the prefab list (a newly added pak's models were only offered after closing).
- Placing lag (PO: "placing models down is laggy af"): every placed object redrew the level's water (the whole export
  water image, ~0.6 s on the dam level). `ObjectsChanged` now redraws it only when water-holding pieces, water blockers
  or water bodies changed (`WaterShapeKey`). Dam level copy, 30 pak models placed: 30 frames over 33 ms (max 0.8 s)
  -> none (max 19 ms). Walls still redraw (~0.6 s there). Dev: `--test-pak-lag` (opened level + pak library) prints
  frame times. Checks in the paks suite (Workshop Add; water left alone for a pak model, redrawn for a wall).
- Paks page, third pass (PO 2026-12-18: "description is not readable", "open workshop folder is stupid", "Add pak
  should first select then agree that you own license"): header "Paks / Extra 3D models for your maps", one lead
  sentence, then "Your paks (N)" as cards (name without .pak, size, model count, "From your Workshop map X" or "In
  <folder>"; plugin and left-out blueprints in the card's tooltip; Check again / Remove stacked on the right; a missing
  pak says "File not found ... Locate..."). Empty library: a "No paks yet" card. Three short muted lines at the bottom
  (licence, export copies paks next to the scene, keep the original where it is, making your own). The licence box and the "Open Workshop folder" button are
  gone. "Add pak..." opens the file picker first (starts in the last folder picked, `last_dir` in pak_library.json,
  else Downloads); then `AddPakFile` asks "Can you use these models?" naming the file (Yes, add it / Cancel), every
  time; then the check. `PakLibrary.LicenceLines` and `PaksPanel.ShowLicenceDialog` removed. Refusal dialog: "This pak
  can't be used ... Why: <reason>". Dev: `--paks-page --paks-dialog` now shows the question for a sample file. Paks
  suite: 38 passed (picker first, the question names the file, Cancel adds nothing, no Workshop button).
- Pak card location line (PO: "the description for a pak's folder location is a bit weird"): now "Location: Steam
  Workshop › Village Classic" or "Location: ~/Downloads/..." (home as ~ on Linux); a missing pak says "Last location:
  <path>". Full path stays in the card's tooltip.
