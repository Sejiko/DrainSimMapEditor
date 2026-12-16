# 04-4 Change a map's base world

- **Source:** Fixes.md 4.4 "World Swapping"
- **Type:** feature with design decisions (present the approach before building, as Fixes.md asks)
- **Priority:** medium
- **Related:** 10 (water keeps absolute levels), `docs/test-findings.md:136` (dirt cache key)

## Product owner decision (2026-12-15)
"World swapping" = **change the base world (landscape) of an existing map**: flat grass, hills, crater…
Today it is fixed when the map is created.

## Current behaviour
- `LevelProject.BaseWorld` (0-7) is chosen on the Create screen (`Ui/CreateScreen.cs:92`, world cards with
  pictures and a 3D preview `Ui/WorldPreview.cs`).
- The editor loads the landscape once at start (`_landscape.Load`, `EditorScreen.cs:95`) and builds the red
  border frame from it once (`EditorScreen.cs:97`).
- Map settings can already switch **Superflat**, which changes the ground under everything and rebuilds dirt
  and water (`EditorScreen.MapSettings.cs`, `Select(flat)`). The base-world swap should use the same path.
- The undo snapshot holds areas, spheres, objects, water and selection, not the ground settings
  (`record Snapshot`, `EditorScreen.Tools.cs:75`).
- What depends on the ground:
  - dirt areas: their top = ground + raise, so they **follow** the new terrain;
  - brush strokes and blobs: absolute centres, so they may end up buried or floating;
  - objects: absolute Z, so they may be buried or floating;
  - water bodies: absolute level (uu), so they may become dry, much deeper, or spill.
- Export picks the world from `BaseWorld` (`BP_EditorStreamLevelLoader` `Level`), so it follows automatically.

## Proposal
1. Map settings gets a **Base world** row: the current world's card; "Change…" opens the same world cards
   as the Create screen (with the 3D preview).
2. Before switching, a confirm dialog lists the impact, computed against the new landscape: "12 objects would
   float or be buried, 3 brush strokes, 2 water bodies change depth (one would spill)". Choices:
   - **Keep positions** (absolute; default),
   - **Follow the ground**: objects and strokes that stood on the old landscape are moved by the height
     difference under them; water bodies keep their depth over their lowest ground.
3. One function `SetGround(baseWorld, superflat)` used by this and the superflat switch: reload the landscape,
   rebuild the border frame, dirt (fix the cache key so ground changes rebuild meshes), water, minimap data.
4. The switch is **one undo step**: add `BaseWorld` and `Superflat` to `Snapshot`.
5. The project is saved before the switch (the existing `backups/` keeps the old version).

## Acceptance criteria
- Switch flat grass -> hills -> back: landscape, border and dirt redraw; undo returns exactly to the start.
- Impact dialog numbers match what changes; "Follow the ground" leaves no object floating that stood on the
  landscape before.
- Export after a switch writes the new `Level` and the water images from the new landscape.

## Open questions
- Default choice in the dialog: keep positions or follow the ground?
- Should "Follow the ground" also move objects standing on other objects (a roof on walls)? Proposal: move
  whole stacks by the height change under their lowest piece.

## Built (2026-12-16)
PO: everything keeps its absolute height; on a change the user fixes water source and depth. Map settings has a
**Base world** list (the 8 worlds). Switching reloads the landscape, the red border, dirt (meshes made anew,
`DirtAreas.ClearCache`), water and the flying floor, and says how many water pieces to check. Export follows
`BaseWorld`. Not built: impact dialog, "follow the ground", undo of the switch (switch back instead).
Test: --test-round2 "base world".
