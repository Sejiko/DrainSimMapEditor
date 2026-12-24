# Editor UI and workflow spec

Agreed with the product owner on 2026-12-09. This is the target for the editor; `docs/handoff.md` tracks what is built.

## Decisions
1. **Levels live in our own project folders.** `projects/<name>/` holds the editor's data. The game's level editor folder
   (SaveScenes) is only written on *Export*. The scene name is the project folder name.
2. **Prefabs are our own lookalike models.** Each game variant (every drain/grate/outlet type) gets its own model,
   matching the game's shape, proportions and colour by about 90%. Size and pivot are measured from the game; only
   those numbers go into the repo, never meshes or textures. Loading the game's real models is not planned.
3. **Controls follow Minecraft creative** (see the key table below): mouse always captured, always flying.
4. **Build order:** four phases, each tested by the product owner before the next starts.

## Project folder
```
projects/
  waterslide/
    level.json      editor data: base world, dirt areas and spheres, prefabs, goals, settings, camera
    thumbnail.jpg   preview for the level browser
    backups/        autosaves (auto_*) and the previous saves (level_*), the last N of each
```
Export writes `<name>.json`, `<name>_voxel.sav`, the three EXRs and `<name>_Thumbnail.jpg` into SaveScenes.
Importing scenes made in the game's editor is a later addition (phase 4): known objects become prefabs, dirt
becomes one baked layer.

## Screens
- **Start menu:** Create level, Edit level, Settings, Quit. Version and GitHub link in the footer. On the right,
  "Continue": the three most recent levels with their pictures (one click opens them).
- **Setup** (first launch, later via Settings):
  DrainSim folder (auto-detected, checked), SaveScenes folder (where DrainSim's level editor keeps its maps; derived,
  can be changed), project folder,
  autosave interval (off / 1 / 2 / 5 / 10 min) and number of backups, mouse sensitivity, invert Y, fly speed,
  field of view (same rule as the game, default read from DrainSim's settings), UI scale, which screen to open on
  ("where it was last" or a chosen screen). Later: warning when the game version changed since the format was last confirmed.
- **Level browser** ("Edit level"): cards with thumbnail, title, base world, last edited; search, sorting, folders ("+" makes one). Open, duplicate,
  rename, delete (to the trash), open the projects folder.
- **Create level:** title, optional description, base world chosen from cards: a render from inside the play area, a
  small relief map with the play area outlined, "+ trees in game" where the game adds trees, and a "3D view" popup
  (orbit and zoom a live view of the world). Later: starting template (empty, or with player start and truck spawn).

## In the editor
| Key | Action |
|---|---|
| W A S D | move |
| Space / Shift | fly up / down |
| Ctrl (hold) | fly faster (base speed is set in the settings) |
| Double-tap Space | switch between flying and walk mode (gravity, player-sized body) |
| Left click | use tool / place held prefab |
| Right click | one step back: cancel the drag, put the tool away, clear the selection |
| Middle click | pick the prefab under the crosshair |
| Double click / Ctrl+click | select the connected pieces of the same kind / add or take out one |
| Wheel | change the tool's value (dirt height, water depth, brush height, turn, scale); + / -: brush size; Ctrl + wheel: hotbar |
| R | type of the dirt tool (area, fill, brush, block, blob) or water tool (box, pool) |
| E | settings of the aimed object, dirt or water |
| Q | toolbelt wheel: point at a tool and click it (Q held and let go without a click, right click or Esc: nothing) |
| Tab | prefab menu |
| 1-9 | hotbar |
| X / Y / Z | lock to one axis while moving or scaling |
| Alt (hold) | free the cursor (properties panel) |
| Ctrl+Z / Ctrl+Y | undo / redo |
| Ctrl+D / Del | duplicate / delete (what you aim at; the selection only while it is in view) |
| Ctrl+S | save |
| H | show/hide the keymap |
| M | top-down map view |
| Esc | menu |

Shortcuts follow the key labels (Ctrl+Z is the key printed "Z" on any layout); movement uses key positions.
All keys can be rebound. The old "hold right mouse to look" mode stays as an option.

- **Toolbelt wheel:** select / multi-select, move (follows the crosshair on surfaces, wheel pushes/pulls,
  X/Y/Z lock), rotate (wheel in 15° steps with Snap, 1° without, Alt free), scale (wheel uniform, X/Y/Z per axis), duplicate, delete,
  snap (grid, angle, surface), align to ground, dirt (brush/box add/remove, area, dirt wall),
  water (sources, fill a basin to a level), goal area (measure volume with a target level), measure tape.
- **Prefab menu (Tab):** groups in a sidebar on the left, the group's prefabs on the right, search over all; point + 1-9 puts one
  on the hotbar. Later: recent and favourites.

  | Group | Contents |
  |---|---|
  | Building | wall, floor, slab, block, cylinder, stairs, concrete pipe, container, pallets |
  | Dirt | dirt area, dirt brush, dirt wall |
  | Water | water source, outlet, grate/drain (each variant), water blocker, hydrant, fountain |
  | Goals | measure area |
  | Machines & tools | pump, generator, bucket, wrench, rake, utility box |
  | Spawns | player start, truck spawn (one each) |
  | Props | cones, road-closed sign, construction light, street light, trees, bushes |
  | Lights | point, spot, area |
- **HUD:** crosshair with the tool icon, hotbar (9 slots), keymap top right (changes with the tool),
  properties panel for the selection (exact numbers), status bar (coordinates, tool, "saved 2 min ago", warnings).
- **Finish level** (one button, top right of the editor; product owner 2026-12-09): description, preview picture
  (taken in the editor from an angle the user flies to, with a 16:9 frame and thirds grid, or an image file cropped
  to 16:9), checks (required pieces placed, dirt, floating dirt, description, picture, scene name), then "Finish and
  export" and the steps to publish from DrainSim's level editor, with "Copy description".
  Badge (product owner, 2026-12-09): a small "Made with DrainSimMapEditor / Map editor by Sejiko" badge with a drain-grate logo
  in the bottom-right corner of the exported picture; a checkbox per level, on by default. Editor-only helpers (map border,
  drag preview) never show in pictures.
- **Tutorial:** cards under the key chip, 36 steps in chapters. Enter: skip / next, Backspace: back, Page Down / Page Up: next / last chapter, Esc › Tutorial: list of all steps.
- **Esc menu:** resume, save, test in game (test slot, Workshop item 3853867804), preview in the level editor (`<scene>_preview`),
  finish level, map settings, save and exit, exit without saving. Finish level and Test in game exist only here. Layout to follow Plasma's editor menu (screenshot from the product owner pending).
  Every action has one place: no button appears both in the HUD and in the Esc menu.
- **Level settings:** title, description, weather and time of day (if the format allows), goals, thumbnail from the camera.
- **Export (inside Finish level):** checks first (player start, truck spawn on free ground, a goal area over water, floating or
  overhanging dirt, dirt above the height limit, objects out of bounds), asks before replacing a scene it did not
  write, writes to SaveScenes, then shows the publish tutorial (open the level editor, load, test, publish to the
  Workshop; "don't show again", also under Help). Illustrated with text and our own icons, no game screenshots.

## Notes for later
- **Check the invisible helpers in game** (product owner, 2026-12-10): flood zone, dam breach, water blocker, dirt blocker, hose
  crossing and dig spot show in the editor and export, but their effects in play still need a test (showcase row 7).
- **Weather must be selectable** (product owner, 2026-12-10): weather (and time of day) need a place in the editor, e.g. Level settings
  or the Create level page. The scene's `BP_WeatherProxy` has WeatherPreset, RainParticles, ThunderLightning, WindIntensity, TimeOfDay,
  exposure, saturation and water types.
- **Invisible walls** (product owner, 2026-12-09): in game, some interactions hit invisible walls. Every invisible object in an
  exported level gets a visible outline in the editor; the product owner then tests what each one does in game.
- Dirt placed on dirt stacks up (each area sits on what is under it). The map border is a blue wall fading upwards.

## Theme
Dark water blue, one Godot Theme for all screens.

| Role | Colour |
|---|---|
| Background | `#0B1A24` |
| Panels | `#12293A` |
| Accent | `#3BB3DB` |
| Hover | `#5FD0F0` |
| Text | `#DCEBF2` |
| Warning | `#F2B544` |
| Error | `#E8645A` |

## Phases
1. **Frame:** theme, start menu, setup page, level browser, create level with base-world previews, project folder
   format with autosave, export from the project with today's exporter. Today's dirt tools keep working.
2. **Editor basics:** captured-mouse flying and walk mode, keymap overlay, Tab prefab menu (simple shapes, player
   start, truck spawn), placing and selecting, toolbelt wheel (move, rotate, scale, duplicate, delete, snap),
   properties panel, undo/redo, hotbar.
3. **Content:** dirt tools (brush, area, dirt wall), water sources and goal areas, full prefab catalog with lookalike
   models, export checks, export tutorial, thumbnail from the camera.
4. **Polish and release:** map view, measure tape, key rebinding, Esc menu in Plasma style, import from the game's
   editor, Linux and Windows release builds.

From phase 2 on, each phase ends with an export played in DrainSim.
