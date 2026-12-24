# Feature files for the Fixes.md round (2026-12-15)

One file per point of the product owner's `Fixes.md` list (removed after this split; its content lives in these
files, the "Source" line of each names the original point), plus two shared foundation files (00-a, 00-b) where several
points have the same root cause. Each file is one unit of work for an implementation iteration: what the code
does today (with file:line), the product owner's decisions, the change, acceptance criteria and tests.

## Rules for the implementing iteration
- Fixes.md's engineering constraint: look at the shared systems first, fix root causes, keep the DrainSim export
  schema (scene JSON, voxel save, EXR images) unless a change is approved, and **do not implement
  brainstorm/approval items before the product owner approves the proposal**.
- Reproduce a bug before fixing it; say when a fix could not be verified (in game included).
- Report each item as done / not verified / skipped; update `docs/handoff.md` at the end of a work block.
- Line numbers were checked on 2026-12-15 (commit `30c20fc`); re-check before editing.

## Index
| id | file | type | status | priority | depends on |
|---|---|---|---|---|---|
| 00-a | [Shared aim model](00-a-aim-model.md) | refactor | done (AimQuery; --test-aim) | high | - |
| 00-b | [Shared grid model](00-b-grid-model.md) | investigation + refactor | decided: A (water grid), may be revisited | high | - |
| 1.1 | [Dirt sweep reach](01-1-dirt-sweep-reach.md) | fix | done (40 m setting) | medium | - |
| 1.2 | [Target indicator](01-2-target-indicator.md) | feature | dropped (built, PO removed it 2026-12-16) | medium | 00-a |
| 2.1 | [Rename to Dirt brush](02-1-rename-dirt-brush.md) | fix (text) | done | low effort | - |
| 2.2 | [Brush lands on the floor](02-2-brush-placement-hint.md) | bug | done (PO ok) | high | (00-a) |
| 2.3 | [Brush lift](02-3-brush-lift.md) | feature | done (B: 3 heights) | medium | 2.1, 2.2 |
| 3.1 | [Held wall faces the player](03-1-wall-faces-player.md) | feature | done: walls PO ok; ramps run along the view, rising away (2026-12-16, PO tests) | medium | - |
| 3.2 | [Grid and size mismatch](03-2-grid-object-size-mismatch.md) | investigation + fix | done (PO: fixed) | high | 00-b |
| 3.3 | [Green grid spikes](03-3-grid-spikes.md) | feature | done; water edges confirmed in game | medium | 00-b |
| 4.1 | [Width / Depth / Height labels](04-1-dimension-labels.md) | fix (UI) | done | low effort | - |
| 4.2 | [Dialog close button](04-2-dialog-close-button.md) | fix (theme) | done | low effort | - |
| 4.3 | [Map rename](04-3-map-rename.md) | feature (UI) | done (PO ok) | medium | - |
| 4.4 | [Change base world](04-4-base-world-swap.md) | feature | done (PO ok 2026-12-16) | medium | (10) |
| 5.1 | [Rotate gizmo outline](05-1-rotation-outline.md) | bug | done | medium | - |
| 5.2 | [Rotation lands on 5°](05-2-rotation-increment.md) | fix | done (10° steps, PO) | low effort | - |
| 6.1 | [Gizmo direct vs smoothed](06-1-gizmo-follow-experiment.md) | experiment | kept as is (PO) | medium | - |
| 6.2 | [Sphere handles (Move)](06-2-gizmo-sphere-handles.md) | experiment | done: spheres | medium | - |
| 7.1 | [Movable dirt](07-1-movable-dirt.md) | brainstorm | done: stand-in boxes (strokes, blobs, water, areas) | medium | 00-b, 08 |
| 7.2 | [Dirt and wall alignment](07-2-dirt-wall-alignment.md) | investigation + fix | done: PO saw dirt flush with a wall in game (2026-12-16) | high | 00-b |
| 8 | [Selection system](08-selection-system.md) | investigation + brainstorm | done: stages 1-3 (00-a; V cycles; game-box colliders were already in) | high | 00-a |
| 9 | [Object midpoints](09-object-midpoints.md) | feature + investigation | done (PO ok) | medium | - |
| 10 | [Water on the water grid](10-water-placement.md) | investigation + build | done (PO ok 2026-12-16) | **critical** | 00-b, 3.3 |
| 11 | [Water source visualization](11-water-source-visualization.md) | design only | do not implement | low | 10 |
| 12 | [Custom assets V2](12-custom-assets-v2.md) | planning only | do not implement | later | - |
| 13 | [Pak library](13-pak-library.md) | feature | built 2026-12-18 (stages 2-5); not yet checked in game | next (V2) | `--test-paks` |
| 14 | [Cut tool V2](14-cut-tool.md) | planning only | do not implement | later | - |

## Suggested order
1. **Quick, independent fixes:** 2.1, 4.1, 4.2, 5.1, 5.2, 1.1, 3.1, 4.3.
2. **Foundations and reproductions:** 00-b probe map in DrainSim's editor (answers 3.2, 7.2 and part of 10),
   00-a aim model, 2.2 reproduction.
3. **Built on them:** 1.2, 2.2 fix, 2.3, 3.2, 3.3, 7.2 fix, 9; the 6.1 / 6.2 experiment build for the product
   owner to test.
4. **After approval:** 10, 8, 7.1, 4.4.
5. **Later:** 11, 12.

## Shared root causes (why 00-a and 00-b exist)
- **Aim:** each tool casts its own ray with its own mask and length (objects-only, objects+dirt, everything,
  5 m). This is behind the short dirt reach (1.1), the brush picking the floor (2.2), picking through dirt and
  locked objects blocking clicks (8), and what the target dot (1.2) must show.
- **Grids:** 0.5 m snap, 15.36 cm water grid, 30 cm voxel grid and 1 m floor lines do not line up, and some
  things are drawn on one grid and exported on another (suspected half-voxel shift of exported dirt areas, water
  drawn per voxel but exported per pixel). Behind 3.2, 3.3, 7.2 and 10.

## Product owner decisions (2026-12-15)
- 1.1: the short range is the **dirt sweep corner** (5 m).
- 2.2: the brush **landed on the floor; the dirt in front was wanted**.
- 2.3: brush height = **lift above the surface**.
- 3.1: held piece **follows the view in 90° steps** until turned with the wheel.
- 3.3: spikes on the dirt grid and on **water pixels**; **on in dirt/water tools plus a toggle key**.
- 4.3: renaming exists but was **not found**: make it visible, add it to the editor.
- 4.4: = **change the base world** of an existing map.
- 5.2: with Snap, turns **land on multiples of 5°**.
- 6.2: spheres for the **Move gizmo only**.
- 7.1: **Dirt Block (walls) and Dirt Area** should be movable.
- 10: water **exactly on the water grid, no offsets**; test in the editor and DrainSim's editor; the corner
  water was seen **in the editor**.

## Open decisions (collected)
- 00-b: grid for building pieces, A / B / C.
- 1.1: default reach 40 m or unlimited.
- 2.2: should painting over the current stroke stack on it (recommended yes)?
- 4.4: default "keep positions" or "follow the ground"; move whole stacks?
- 7.1: option A / B / C; stacking rule when moving; rotation needed?
- 8: locked objects click-through or blocking; approve the staged plan.
- 9: turn about the visual centre (recommended) or the pivot.
- 10: which map showed the corner water; were the edge bodies in `shattered_wall` / `last_reservoir` intended;
  approve the pixel model and `level.json` format 2.
- 11, 12: questions at the end of each file.
