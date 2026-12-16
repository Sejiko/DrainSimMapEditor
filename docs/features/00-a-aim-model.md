# 00-a Shared aim model (foundation)

- **Source:** cross-cutting; needed by Fixes.md 1.1, 1.2, 2.2, 8
- **Type:** refactor (foundation). No visible feature on its own.
- **Priority:** high (do before 1.2, 2.2 and 8)
- **Approval:** the shape below is a proposal; confirm it before building on it.

## Why
Fixes.md asks to fix root causes, not symptoms. Five of the points (reach, target dot, brush hint,
selection, water picking) are the same question: *what does the crosshair hit?* Today every tool answers
it with its own ray, mask and length, so the answers disagree.

## Current state (code facts)
All rays start at the camera and go through `AimPoint()` (screen centre while the mouse is captured;
`_aimOverride` in tests).

| helper | file:line | collision mask | length | used for |
|---|---|---|---|---|
| `Ray(screen, mask)` | `EditorScreen.Tools.cs:776` | caller's | 3000 m | base helper |
| `PickObject` | `EditorScreen.Tools.cs:784` | `PickLayer` (objects only) | 3000 m | select, move, rotate, scale, delete, duplicate, middle click, hover |
| `SurfaceAt` / `SurfaceHitAt` | `EditorScreen.Tools.cs:791` | `1 | PickLayer` | 3000 m | placing, brush height, gizmo anchor |
| `GroundVoxel` | `EditorScreen.cs:556` | all layers; falls back to the default dirt plane | 3000 m | dirt/water column, crosshair red X |
| `DirtReach` | `EditorScreen.cs:500` | all layers | **5 m** | dirt sweep corner (see 01-1) |
| `WaterReach` | `EditorScreen.Tools.cs:45` | all layers | 3000 m, sky: 5 m | water box corner |
| `AimedWater` | `EditorScreen.Tools.cs:1245` | none (maths on water planes) | - | water removal, middle click |
| `OpenObjectSettings` | `EditorScreen.ObjectSettings.cs:38` | `PickLayer` + ray/box test of hidden objects | 200 m | E dialog |
| position bubble | `EditorScreen.Tools.cs:1781` | `uint.MaxValue` | 3000 m | "Aim: x y z" readout |
| gizmo handles | `EditorScreen.Handles.cs:286` | screen space, 16 px | - | gizmo drags |

Problems this causes:
- `PickObject` ignores dirt (layer 1), so an object behind a dirt mound can be selected, moved or deleted
  through the dirt.
- Locked objects keep their collider on `PickLayer` (`ObjectLayer.cs:80` only clears it for hidden
  objects). `ObjectOf` then returns null (`ObjectLayer.cs:120`), so a locked object *blocks* clicks to what is
  behind it, although the E dialog says "Lock: clicks pass through it".
- The dirt brush takes its column from `GroundVoxel` (all layers) and its height from `SurfaceAt`
  (`1 | PickLayer`): two rays that can disagree (see 02-2).
- Several rays per frame for the same aim (hint, crosshair, preview, bubble).

## Proposal
One `AimQuery` per frame (and on demand inside input events):
- One ray through all layers that returns an **ordered list of hits**, each tagged: `Object` (with
  pickable / locked / hidden), `Dirt` (area, stroke, blob), `Ground` (landscape, slab, superflat floor),
  `Water` (analytic surface, as `AimedWater` does), `Sky`.
- Tools ask for "the first hit of kinds K, where kinds O occlude". Examples: Select = first `Object`,
  occluded by `Dirt` and `Ground`; brush = first `Dirt | Ground | Object`; water fill = first `Ground |
  Dirt | Object` column.
- One maximum distance constant, overridable per tool (01-1 needs this).
- The target dot (01-2) draws exactly the hit the current tool will use, so what you see is what acts.
- Keep `_aimOverride` working (all self-tests feed it).

## Acceptance criteria
- Every tool reads its target from `AimQuery`; no other `IntersectRay` from the camera remains (rays
  that are not aim rays, e.g. `Snapped`'s downward probe, stay).
- An object behind dirt cannot be selected through it (decide in 08 whether dirt occludes).
- Locked objects behave as the decision in 08 says (pass-through or occluding), consistently.
- `./run_tests.sh` passes as before (the two known `--test-wheel` failures excepted).

## Tests
- New self-test `--test-aim`: object behind a dirt block, locked object in front of another, water in
  front of a floor; checks which hit each tool gets.

## Result (2026-12-16, PO approved the shape)
- `EditorScreen.Aim.cs`: `AimHits(screen)` casts one ray through all layers and returns up to 8 hits, nearest first,
  tagged `Object`, `Locked`, `Dirt`, `Ground` (cached per frame). `Aim(screen, kinds, blockers, maxM)` gives the first
  hit of `kinds` unless a `blockers` hit comes first.
- `Ray(screen, mask)` now reads from it: objects-only = pickable objects blocked by dirt and ground (no picking through
  dirt); locked objects let picks pass but stay surfaces; layer 1 = dirt and ground. `WaterReach`,
  `WaterGroundCorner`, `GroundPoint`, `GroundAt` (select box) and `DirtReach` (40 m) use `Aim` too. The E dialog
  still finds locked objects (read only).
- Downward probes (`Snapped`, `SupportZ`, grid-spike feet) and the camera's own collision rays stay as they are.
- `--test-aim`: dirt in front of a block (order, no pick through, surface is the dirt), locked wall in front of a
  block (pick passes, surface is the wall), shared per-frame query. Water stays analytic (`AimedWater`).
