# 09 Object midpoints

- **Source:** Fixes.md 9 "Object Midpoints"
- **Type:** feature + investigation (pivot vs centre)
- **Priority:** medium
- **Related:** 05 (Rotate), 06 (gizmo), 08

## Goal
A visible marker at every object's real centre that stays correct when the object moves, turns or is resized;
and an answer to "do pivots match the geometric centres?".

## Findings: pivot vs centre
- An object's `Position` is its **pivot**, the game actor's location.
  - Basic shapes (walls, floors, blocks…): pivot = box centre (`Prefabs.cs:15`).
  - Game objects, spawns, goals: pivot at the **base** (`Prefab.BasePivot`, `Prefabs.cs:66`); measured meshes
    also have a sideways offset (`Prefab.Offset` from `data/prefab_sizes.json`, `Prefabs.cs:25`).
  - Sticking objects (lights, plates): pivot on the surface, centre in front of it (`Prefabs.cs:191`, `:276`).
- The visual centre is `Position + TurnedOffset()` (`PlacedObject.cs:66-84`).
- **Inconsistency:** the Rotate gizmo is drawn at the visual centre (`GizmoCentre`,
  `EditorScreen.Handles.cs:92`), but `Turn()` (`EditorScreen.Handles.cs:421`) only changes the angles, so the
  object turns about its **pivot**. For base-pivot objects a pitch or roll swings the object around its foot,
  not around the rings you drag; objects with a sideways offset also shift when yawed.

## Change
1. **Midpoint marker** for every object: a small cross of three short lines in the object's own axis colours
   (red X, green Y, blue Z) at `Position + TurnedOffset()`; constant screen size (about 10 px), drawn on top
   (centres are inside the objects), faint by default, full strength for hovered and selected objects.
2. **Pivot marker** when the pivot is more than 1 cm from the centre: a small hollow ring at the pivot, joined
   to the centre by a thin line (only for hovered/selected, to keep the view calm).
3. Visible within about 30 m, fading out; toggle key **F4** (F1/F2 used, F3 planned for grid spikes, 03-3);
   default on.
4. Updated every frame from the object's transform (so moving, turning, scaling and undo keep it right); one
   `MultiMesh` or the gizmo's `ImmediateMesh`, editor-only layer.
5. **Decide the turn centre:** recommended: the Rotate tool (rings and wheel) turns about the **visual centre**
   (move `Position` so the centre stays put), matching the gizmo; typed angles in the E dialog stay about the
   pivot (they are the game's actor values).

## Acceptance criteria
- Every object shows its centre; for a 1 m block it is the block's middle; for a pump it is the middle of its
  box, with the pivot ring at its foot.
- Turning a pump with the pitch ring keeps its centre where the rings are (if the recommendation is approved).
- No frame-time change with 300 objects (`--build-asset-gallery`, `--fps-probe`).

## Decision needed
- Turn about the visual centre (recommended) or keep turning about the pivot and draw the gizmo at the pivot?
