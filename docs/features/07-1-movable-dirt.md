# 07-1 Movable dirt walls and areas (brainstorm, needs approval)

- **Source:** Fixes.md 7.1 "Movable Dirt Walls"
- **Type:** brainstorm -> proposal. **Do not implement before the product owner approves an option.**
- **Priority:** medium
- **Depends on:** 00-b (grid), 08 (selection), relates to 07-2 and 04-4

## Product owner input (2026-12-15)
**Dirt Block ("walls") and Dirt Area** should be movable like objects. (Brush strokes and blobs not asked.)

## Current state (code facts)
- Dirt areas are records in `DirtAreas.Areas`: `Area(X0, Y0, X1, Y1, Raise, Column)`, integer voxel
  rectangles (`DirtAreas.cs:19`). `Column = true` is a Block.
- Their **top is relative**: ground (or the areas placed before it in that column) + `Raise`
  (`ColumnTops`, `DirtAreas.cs:189`). Areas stack in placing order.
- They cannot be selected, moved, scaled, duplicated, hidden or locked; only made (sweep) and removed (right
  click, Delete tool, Clear dirt). Undo already covers them (shared `Snapshot`, `EditorScreen.Tools.cs:75`).
- Objects (`PlacedObject`) have float position/size/turn, selection, gizmo, E dialog, box select, duplicate,
  hide/lock.
- Export: Areas become a distance field (`AreaDistance`, any shape possible, even sub-voxel edges);
  Blocks become plain voxel columns (`VoxelWriter.SetColumn`), so a Block is always whole 30 cm columns.
- `level.json` (format 1) stores areas as voxel rectangles (`dirt.areas`).

## Questions from Fixes.md, answered
- *Same transformation system as objects?* The same **interaction** (selection, gizmo, undo, box select,
  duplicate, delete, E dialog), but with dirt's own limits: axis-aligned, X/Y in grid steps, height as Raise.
- *Every tool-generated element a movable box?* Areas and Blocks: yes. Brush strokes: move as a whole later.
  Water bodies: no (a fill is defined by the walls around it; moving it means filling again; see 10).
- *Would a shared system simplify selection, movement, alignment?* Yes: one selection list, one gizmo path,
  one undo path, one alignment code (00-b).
- *Export limits?* None in the game's schema: dirt is written as a voxel field, any shape works. Blocks stay
  whole voxel columns (that is what makes them dig away in one go). `level.json` only changes if areas get
  rotation or sub-voxel edges.

## Options
| | what | pros | cons |
|---|---|---|---|
| **A** Dirt as objects | new `PrefabKind.DirtBox` placed object | rotation, free sizes and all object tools for free | top becomes absolute (no stacking on terrain), level.json migration, export changes, two kinds of dirt for a while |
| **B** Selectable areas | keep `Area` records, add select + move/resize in voxel steps | smallest change, format unchanged, tops stay relative | dirt-only code paths for selection and gizmo |
| **C (recommended)** Shared `IEditable` | one interface (bounds, move, resize, clone, delete, snapshot) implemented by `PlacedObject` and dirt `Area` (later strokes) | one selection/gizmo/undo path; dirt keeps its data model; leaves room for A later | a refactor of selection and gizmo code (`ObjectLayer.Selected`, `EditorScreen.Handles.cs`) |

## Proposal (C, staged)
1. `IEditable` + selection that can hold objects and dirt areas (hover glow / outline for areas too).
2. Move: X/Y in voxel steps (30 cm), the Move gizmo's red/green arrows and the free grab; up/down arrow changes
   `Raise` in 0.5 m steps (or 10 cm without Snap). Scale: each side in voxel steps. No rotation (axis-aligned).
3. Duplicate, Delete, box select, E dialog (Width / Depth / Height per 04-1, Block on/off) for areas.
4. Later: brush strokes (move as a whole), sub-voxel area edges (00-b option C) for flush walls.

## Decisions needed
1. Option A, B or C?
2. Stacking when moving: the moved area keeps its Raise over what is under it at the new spot, and areas that
   stood on it drop to what is under them (recommended), **or** all tops are frozen to absolute heights?
3. Is rotation of dirt needed (only option A gives it)?

## Acceptance criteria (for C, stage 2)
- Select a Block, drag the red arrow 3 m: it moves in 0.3 m steps, the export writes it at the new place.
- Undo/redo, box select and Delete work on mixed selections (objects + dirt).
- Old projects load unchanged.

## Result (2026-12-16)
PO asked for brushes and water (then all dirt) to get a box that the tools move / scale / rotate, outlined in blue,
with a lock on every axis a kind can't use. Limits checked first (strokes/blobs any transform but even scale; water
and areas whole 30 cm columns, axis-aligned; water level = box top).
- `TerrainProxy` (`EditorScreen.TerrainEdit.cs`): a box standing in for a stroke, blob, water body or dirt area, held in
  the selection but never in `Objects` (not saved or exported). `SyncTerrainProxies` writes box changes into the dirt /
  water each frame from the state at selection (no drift); water and areas snap to whole columns and the box shows it.
- Rules: stroke moves, turns, scales evenly (one side dragged leads); blob moves, scales evenly; water and areas move
  and resize, top = level / raise, never turn. `AxisAllowed` greys locked axes with a padlock (`DrawLock`) and
  `PickHandle` skips them; a turn on a non-turnable box is undone.
- Blue outline (`UpdateTerrainOutline`): the box's edges, drawn on top; faint on hover.
- Select click, Move press, right click select them; Delete removes; undo drops the boxes. Duplicate refuses them for now.
- `AimedTerrain` nudges the hit 2 cm into the dirt (a hit on an area's side fell into the next column).
- `--test-terrain` (runner: 14 tests); `--terrain-shot <png>` takes a picture of the box and padlocks.
- Not done: duplicate of dirt/water; the "water not enclosed" warning; box select does not take dirt/water.
