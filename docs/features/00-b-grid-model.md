# 00-b Shared grid model (foundation)

- **Source:** cross-cutting; needed by Fixes.md 3.2, 3.3, 7.1, 7.2, 10
- **Type:** investigation + refactor (foundation)
- **Priority:** high (do before 3.2, 3.3, 7.2 and 10)
- **Approval:** the investigation can start now; which grid wins where is a product decision (below).

## Why
"Grid and object size mismatch" (3.2), "dirt and walls stick out" (7.2) and "water placement is not
exact" (10) share one root cause: the editor uses several grids that do not line up, and the editor
sometimes draws a thing on one grid and exports it on another.

## Grids in use today
| grid | step | used by | where |
|---|---|---|---|
| placement snap | 50 uu (0.5 m) | object positions with Snap (G) | `EditorScreen.Tools.cs:810` `Snapped`, Move drag `EditorScreen.Handles.cs:454` |
| water grid | 15.36 uu | edges and sizes of water-holding pieces with Snap; the game's water pixels | `EditorScreen.WaterGrid.cs` |
| voxel grid | 30 uu | dirt areas and blocks, brush centres (voxel centres), **water bodies in the editor**, flood fill | `DirtAreas.VoxelAt` `DirtAreas.cs:175` |
| floor lines | 1 m, strong every 5 m | drawn on the superflat floor only | `DirtAreas.cs:94` `GridFloor` |
| scale snap | 10 uu | Scale drag with Snap | `EditorScreen.Handles.cs:489` |

## Known conflicts
1. **Pieces are moved off the 0.5 m grid.** Move snaps to 0.5 m, then `AlignToWaterGrid` moves water-holding
   pieces so their edges sit on 15.36 uu and resizes them to whole steps: a 1 m block becomes 1.0752 m
   (also `docs/ux-issues.md` #6). The floor lines say 1 m; the piece is not.
2. **Dirt and walls only meet every 19.2 m.** Dirt edges lie on 30 uu, wall faces on 15.36 uu; the two
   coincide only every 1920 uu. In between, a dirt edge and a wall face are up to 15 cm apart.
3. **Suspected half-voxel shift of exported dirt areas.** The editor draws an area over columns
   `X0..X1` as `[30·X0, 30·(X1+1)]` uu (`DirtAreas.BuildMesh`, `DirtAreas.cs:530`). The export's distance
   field puts the surface at sample `X0-0.5 .. X1+0.5` (`DirtAreas.AreaDistance`, `DirtAreas.cs:295`). If
   voxel sample *n* sits at world 30·*n* (handoff: "voxel (0,0) = world (0,0)"), the exported area is
   `[30·X0-15, 30·X1+15]`: **15 cm towards -X/-Y** of what the editor shows. Brush spheres do not have this
   shift (centres at `v + 0.5` on both sides). The water images take the dirt per pixel from the editor's
   extents (`SceneExporter.cs:186`), so in game the water's ground and the visible dirt would be 15 cm apart
   too. **Not yet confirmed in game.**
4. **Dirt height.** The game builds dirt `DirtLift` = 15 uu higher than the editor draws it
   (`GameUnits.cs:21`, on purpose: closes gaps under walls). A dirt top drawn flush with a wall top in the
   editor is 15 cm above it in game.
5. **Water is drawn per 30 cm column but exported per 15.36 cm pixel** (details in 10).

## Proposal
- One `Grid` module (e.g. `godot/scripts/Formats/Grids.cs`) as the only place that knows the steps and
  converts world <-> voxel <-> water pixel, with explicit *cell edge* vs *cell centre* functions (the
  half-voxel question above is exactly an edge/centre mix-up).
- Every tool, preview, the grid spikes (03-3) and the exporter use it. Add unit-style checks in a
  self-test (`--test-grid`): round trips, edges of an area in editor mesh vs export field vs water images.
- Record per tool which grid it snaps to, and show it (spikes, size readout).

## Investigation steps (in order)
1. Build a probe map (`--build-grid-probe`, like `--build-floor-probe`): dirt areas with edges at known
   X, a wall whose face sits exactly on such an edge, a dirt block next to a wall, water rectangles,
   `--box-corners` posts. Export to the test slot and to SaveScenes.
2. Look at it in DrainSim's editor (game bridge screenshots or by hand): where is the dirt edge relative
   to the posts? This settles conflict 3.
3. Write the findings into `docs/handoff.md` (Game facts > Coordinates).

## Decision needed (product owner)
Which grid should building pieces use when Snap is on?
- **A (recommended):** keep the 15.36 cm water grid for water-holding pieces (calm water needs it) and
  make it visible (spikes, "sized to the water grid" readout); the 0.5 m snap stays for everything else.
- **B:** snap everything to a common multiple (e.g. 61.44 cm = 4 water pixels = 2.048 voxels), so pieces
  and grid lines match, at the cost of round metric sizes.
- **C:** let dirt areas take sub-voxel edges on the water grid (possible for distance-field areas,
  not for Block mode columns), so dirt can be flush with walls.

## Acceptance criteria
- One module owns all grid maths; no other `/ 30`, `* 15.36`, `Snapped(…, 50)` scattered in tools.
- The probe map result is written down; conflict 3 is either fixed or ruled out with evidence.

## Decision (product owner, 2026-12-15)
**A: the water grid.** Water-holding building pieces keep their edges and sizes on the 15.36 cm water grid; everything
else keeps the 0.5 m snap. The product owner noted this **may be revisited later** if it does not work out.

## Correction (2026-12-15)
The water grid is **15 cm**, not 15.36 cm: measured from the game's own capture of FeatureTests (see handoff, "Water pixel
is 15 uu"). `GameUnits.CapturePixel` = 15.0; default pieces are 400 x 60 cm again.
