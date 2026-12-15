# 02-3 Adjustable brush height (lift above the surface)

- **Source:** Fixes.md 2.3 "Adjustable Brush Height"
- **Type:** feature
- **Priority:** medium
- **Depends on:** 02-1 (name), 02-2 (centre along the normal)

## Product owner decision (2026-12-15)
"Height" means **how high the brush sits relative to the aimed surface** (lift), not stretching the ball
and not the build-up limit.

## Current behaviour
- Brush centre = aimed surface height − 0.35 × radius ("a third sunk": a gentle bump),
  `DirtSphereAt`, `EditorScreen.Tools.cs:932`. Not adjustable.
- The Blob mode has a two-state version of this: B toggles "on top" (+0.9 r) and "sunk in halfway" (0)
  (`BlobAt`, `EditorScreen.Tools.cs:947`).
- Size: + / − change the radius in voxels (`_sphereRadius`, 2-30, default 6 = 1.8 m radius).

## Change
- New brush setting **Lift**: the height of the brush centre above the aimed surface, in metres
  (negative = sunk in). Independent of the size: changing the size keeps the lift.
- Default = today's look at the default size: −0.6 m (≈ −0.35 × 1.8 m). At use time it is clamped to
  −radius..+radius so the ball always touches the surface.
- Keys: **Page Up / Page Down** ±0.1 m, with Shift ±0.5 m (+ / − are size; Alt + wheel is skipped by the
  wheel handler, `EditorScreen.Tools.cs:561`; the plain wheel switches dirt modes). Show it in the key list
  (`EditorScreen.Tools.cs:286`), the crosshair hint, the paint strip and a status line ("Brush lift +0.3 m").
- Lift is measured along the surface normal once 02-2 places the centre along the normal (on a wall the brush
  then sits out from the wall by the lift).
- The preview ball and its contact ring show the lifted position; strokes and hold-still build-up start from
  the lifted centre.
- Session setting (like size); not saved in the level.
- Optional follow-up: Blob's B toggle becomes two presets of the same lift setting.

## Data / export
No change: spheres keep absolute centres in `level.json`; the export is a voxel distance field as before.

## Acceptance criteria
- Page Up raises the preview ball by 0.1 m per press; Page Down lowers it; the placed dirt matches the preview.
- Changing the size keeps the lift in metres (until the clamp applies).
- Default behaviour (no key pressed) looks as today.

## Tests
- Self-test: set lift +0.5 m, place on flat ground, check the sphere centre is 0.5 m above the surface.
