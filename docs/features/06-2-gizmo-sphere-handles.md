# 06-2 Move gizmo: spheres instead of arrow heads (experiment)

- **Source:** Fixes.md 6.2
- **Type:** experiment: build behind a switch, compare with arrows, then decide
- **Priority:** medium
- **Can share the test session with 06-1.**

## Product owner decision (2026-12-15)
**Move only.** Scale keeps its cubes (they read as "resize"); its Ctrl-stretch cones stay too.

## Why
Arrow heads suggest "drag in this direction", but the drag follows the axis's on-screen direction, which can be
sideways or vertical depending on the camera. A sphere says "grab this axis" without promising a direction.

## Current behaviour
- Move draws per axis a shaft (`OLine`) and a cone head (`OCone`) at the end (`UpdateGizmo`,
  `EditorScreen.Handles.cs:191`, line `if (_tool == Tool.Move …) OCone(…)`).
- Picking is screen-space: the outer 65 % of the shaft, 16 px tolerance (`PickHandle`,
  `EditorScreen.Handles.cs:286`); the middle grabs the object itself.
- Ends chosen by the view rule: red right, green towards the player, blue up (`ViewFrame`).

## Build
- Setting `MoveHandles` = **Arrows** | **Spheres** (runtime switch, same dev key/settings as 06-1).
- Spheres: a ball at each shaft's end, about 9 px radius (like the cone), axis colour, dark outline ring,
  hot = bigger + hot colour; the shaft stays (thin) so the axis direction is still visible.
- Picking: the sphere's screen circle (radius + 6 px) **or** the shaft as today, whichever is nearer.
- Draw the sphere as a screen-facing disc with shading (cheap in the ImmediateMesh) or a low-poly sphere.

## Evaluate
- Same tasks as 06-1 plus: pick each axis from 5 camera angles (front, side, top, low, behind); count
  misses and wrong-axis grabs. Note whether spheres feel clearer than arrows. Write the result here.

## Acceptance criteria (for the experiment build)
- Both styles selectable at runtime; Arrows is today's look.
- Sphere handles grab the right axis at least as reliably as arrows in the self-test that clicks each handle's
  screen position (`--test-build` has gizmo drags to extend).

## Experiment build (2026-12-16)
- **F6** switches the drag between Direct and Smoothed (60 ms glide, `ObjectLayer.Smooth` / `SmoothMs`); **F7** switches the
  Move handles between arrows and spheres (`EditorScreen.MoveSpheres`). Both are saved in settings.json
  (`gizmo_smoothed`, `move_spheres`) and shown in the full key list (F1). Self-tests always start with Direct + arrows.
- Smoothed only delays the *drawing* while a gizmo drag or free grab runs; the object's values are always exact, so
  release equals Direct (`--test-gizmo`). Scale drags that change the size rebuild the mesh and are not smoothed.
- Spheres: shaded ball with outline at each arm's end; picking = the shaft as before or the ball's circle (+6 px).
  `--test-gizmo`: 12 clicks from front / side / top / low / behind, 0 wrong axis. `--move-spheres` for pictures.
- **Result: open, waiting for the product owner's test protocol above.**
