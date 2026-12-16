# 10 Water placement on the game's water grid (critical)

- **Source:** Fixes.md 10 "Water System – Critical Investigation"
- **Type:** investigation + brainstorm -> proposal. **Present the approach and get approval before changing the
  water model** (Fixes.md: no workaround before the coordinate system and export are understood).
- **Priority:** high
- **Depends on:** 00-b (grid module), 03-3 (spikes on water pixels). Relates to 04-4, 07-2, 11.

## Product owner input (2026-12-15)
- Water placement must be **exact on the grid, no odd offsets**.
- Test every change **in the editor and in DrainSim's own editor** (and in play).
- **Green spikes on water pixels** (03-3) to see the grid.
- The water "floating near a map corner" was seen **in the editor** (so it is not the export's hidden pit).

## Coordinate facts
- Water grid = the game's water-sim pixels, 15.36 uu. Pixel *p* has its centre at world `(p - 511.5)·15.36`,
  so pixel **edges** are at multiples of 15.36 uu (`GameUnits.WorldToPixel`). The build area (±7680 uu) is
  1000 x 1000 pixels.
- Voxel grid = 30 uu. 30 / 15.36 = 1.953 pixels per voxel: voxel edges fall at arbitrary pixel fractions.
- Editor axes: Godot X = UE X, Godot Z = UE Y, Godot Y = UE Z, metres (`WorldCoords`, not mirrored). The
  water node sits at the origin; bodies are in world coordinates, not relative to any parent.
- Levels are absolute heights (uu).

## How water works today
| step | today | file |
|---|---|---|
| storage | `Body(X0, Y0, X1, Y1, Level)`: **voxel** rectangles (30 cm) + absolute level | `WaterLayer.cs:16` |
| wet test | a column is wet if its ground `SurfaceUu` (landscape + dirt areas; **not** spheres, **not** floors) is below the level | `WaterLayer.cs` `LevelGrid`, `Wet` |
| drawing | one quad per wet cell; bodies over 100 voxels drawn in coarser cells (step = span / 100), wet test and side height from the cell's middle sample | `WaterLayer.BuildMesh` `:197` |
| click fill | flood fill over voxel columns from the aimed column, level = start ground + depth; pieces tested at 5 points per column; a partly blocked column is wet but does not spread; leak at the border or > 40,000 columns | `ComputeFillInner` `EditorScreen.Tools.cs:1128`, `WaterBlockedRays` `:1222` |
| click or sweep | decided on release: box corner within 1 **voxel** of the start = click, else sweep | `EditorScreen.Tools.cs:585-590` |
| sweep | far corner = aimed surface at any distance (sky: 5 m ahead); rectangle **clamped silently** to the build area; level = max(start height, far corner height, lowest ground + depth) | `SweptWater` `:56`, `WaterLayer.MakeBody` `:103`, `DirtAreas.MakeArea` |
| export | per pixel: level from the **voxel** column under the pixel centre; ground per pixel from landscape, dirt (+15 uu lift), spheres, piece tops; then dry rules: under/inside pieces, 2-px strip along turned pieces, **dry margin up to 5 m next to pieces**, inside water blockers | `SceneExporter.WriteImages` `:158` |
| hidden pit | no goal placed: 2.7 x 2.7 m pit of water in the -X/-Y corner, not drawn in the editor | `SceneExporter.cs:20`, `:35` |

## Root causes found so far
1. **Two grids.** The editor edits and draws water in 30 cm voxel columns; the game and the export work in
   15.36 cm pixels. Water edges in game can differ by up to a pixel from the editor; walls on the water grid cut
   voxel columns in parts ("dry strip along walls off the 30 cm grid" in the code), so gaps and rooms about
   30 cm wide fill unreliably.
2. **Two ground models.** The editor's wet test ignores brush dirt and floor pieces (except at the start
   column, `WaterStartGround`), the export includes them plus the dirt lift. The editor's water and the
   exported water disagree where those are.
3. **Invisible export rules.** The dry margins (up to 5 m) and strips are not shown in the editor
   (`docs/ux-issues.md` #20).
4. **Click turns into a box.** A small aim movement during the click (more than one voxel at the aimed
   distance; far away that is a tiny mouse movement) makes a swept box instead of a room fill.
5. **Sweeps reach the border silently** and take their level from the far point: aiming at a high hill or the
   crater rim beyond the border makes a box to the border with a very high level.
6. **Absolute levels vs changing ground.** Changing dirt, Superflat (and later the base world, 04-4) leaves
   bodies at their old level; columns go dry or deep, leaving patches.
7. **Coarse drawing of big bodies.** A 500-voxel body is drawn in 1.5 m cells sampled at their middle: on slopes
   this shows stepped slabs that can look like floating water.

### The corner water (not reproduced yet)
Your two newest dam maps have bodies running to the build-area edge:
- `shattered_wall` (crater world 6, superflat): one fill of two rectangles, x -252..251, y 173..250, level
  +4365 uu (about 75 m above the base floor), on the crater slope near the +Y edge.
- `last_reservoir` (flat grass, superflat): x -247..250, y -254..-177, level -447 uu (27.5 m above the floor).
If these are the intended reservoirs, causes 5 and 7 are the best candidates for the "floating" look on the
crater slope. **First step: open the map where you saw it and take pictures at the corner** (or tell the next
iteration which map).

## Brainstorm questions from Fixes.md, with recommendations
1. *Cells, regions or both?* Regions (rectangles of one level, as today) stored in **water pixels**, grouped
   per fill so one click removes one fill; wet/dry decided per pixel.
2. *Same grid as dirt?* No: water uses the game's water grid, dirt the voxel grid; both through the shared
   `Grid` module (00-b). The ground under each water pixel is sampled from the dirt the same way the export does.
3. *Explicit origin and dimensions?* Yes: pixel indices (origin = pixel edge, size = whole pixels); world
   positions only through the `Grid` module; no implicit offsets.
4. *Overlapping regions?* Per pixel the highest level wins (as `LevelGrid` does now). A new fill touching water
   of the same level joins it; of a different level: refuse with a message (or ask).
5. *Small distances, irregular boundaries?* At pixel resolution a 30 cm gap is 2 pixels; walls on the water
   grid sit exactly on pixel edges, so no partial cells; turned walls block pixels whose centre is inside them
   (as the export).
6. *Grid-constrained or finer?* Constrained to the water grid: the game cannot hold finer water.

## Proposal (for approval)
1. **One ground-and-water model per pixel**, extracted from `WriteImages`, used by the fill, the editor's
   drawing and the export. The editor then shows exactly the exported wet pixels, including the dry margins
   (drawn as a hatched or paler band).
2. **Water bodies in pixel rectangles** (`level.json` format 2). Old voxel bodies convert on load to the pixels
   whose centres lie inside them: that is what the export already writes, so old maps export unchanged.
   The game's export schema (EXR files) does not change.
3. **Fill over pixels** (scanline flood fill; keep the blocker box test); limits scaled (40,000 voxels ≈
   160,000 pixels); keep the preview under 33 ms on bigDam 2x.
4. **Click vs sweep by mouse travel** (e.g. more than 8 px on screen), not by world distance.
5. **Sweeps:** refuse or warn when the far corner is outside the build area (no silent clamp); show the level
   over the lowest ground while sweeping (exists) and warn when it is more than 10 m.
6. Draw big bodies per pixel block without middle-sample stepping (or with a finer cap); draw the hidden pit's
   outline in the editor when no goal is placed (handoff: every invisible export thing gets an outline).
7. When the ground under water changes (dirt, Superflat, 04-4): recompute wet pixels and tell the user which
   bodies changed.

## Tests (product owner: editor + DrainSim's editor)
- Self-test `--test-water-grid`: for the practice map, `flooded_workshop`, `bigdam_breach_2x`: the editor's wet
  mask equals the exported `Velocity.B > 0` mask pixel for pixel; fill a 30 cm channel between grid walls;
  click with a 2 px mouse wobble stays a click; a sweep aimed beyond the border is refused/warned.
- Probe map in DrainSim's editor and in play (test slot): basin with walls on the grid, a 30 cm channel, water
  against dirt, water at a build-area corner; compare against the editor's spikes (03-3).

## Open questions
- Were the edge bodies in `shattered_wall` / `last_reservoir` intended? Which map showed the corner water?
- Approve the pixel model and `level.json` format 2?

## Findings from FeatureTests (2026-12-15)
- **The water pixel is 15 uu, not 15.36** (`GameUnits.CapturePixel`; measured from the game's own capture). With 15.36 the
  water landed squeezed towards the map centre (dry gap on far walls, water over near walls).
- Walls on the 15 cm grid (60 cm thick, 405 cm long) now get **no dry margin**: played in game, 2.5 m of water touching all
  four walls started **perfectly still** (product owner). Off-grid or turned pieces keep the margin.
- **Editor drawing is off, export is right:** the editor draws water per 30 cm voxel column, so where a wall face cuts a
  column (FeatureTests' +X wall at -2025, column -2040..-2010) the editor shows water 15 cm *inside* the wall, while the
  game (15 cm pixels, wall pixels excluded) stops it at the face. Fix for this feature: draw the water on the 15 cm pixels,
  clipped at the wall faces exactly as `SceneExporter.WriteImages` does (small version: clip only the drawn mesh).

## Re-check against the code (2026-12-16)
- Cause 1 (two grids): **still open.** Storage and drawing are still per 30 cm voxel column (`WaterLayer.Body`,
  `BuildMesh`); the export is per 15 cm pixel (since FeatureTests: on-grid walls touch the water in game).
- Cause 2 (two ground models): **still open.** `Wet` uses `SurfaceUu` (landscape + areas), not brush dirt or floors.
- Cause 3 (invisible export rules): **partly fixed.** On-grid, 90°-turned pieces get no dry margin; off-grid or turned
  pieces still get one, not drawn in the editor.
- Cause 4 (click turns into a box): **resolved by the modes** (2026-12-16): Pool is click only, Box is drag only.
- Cause 5 (sweep level from the far point): **fixed.** The sweep's level is the wheel depth over the lowest ground in
  the box. Silent clamp at the build area: not re-checked.
- Cause 6 (absolute levels): **decided** (PO 2026-12-16): water keeps its height (Superflat water never changes); on a
  ground change the editor says so and the user fixes source and depth.
- Cause 7 (coarse drawing of big bodies): **fixed** (the editor draws the export's own per-pixel water).
- PO question 2026-12-16 ("is water an actor?"): standing water is no actor; it is written into the game's
  water-sim start images (Height / Velocity EXR). The game starts with that water standing there and lets it flow;
  a box swept on open ground stands as a block for the first moment, then runs off (PO's 2nd picture). Water
  sources are actors (the game's own spring; PO's 1st picture: one pouring forever).

## Built (2026-12-16, PO: "concentrate on the water mismatch in the editor first")
- **Water stored in 15 cm cells** (`WaterLayer.Body` in cells; cell c = Unreal 15 c .. 15 c + 15 = water pixel c + 512;
  `level.json` format 2; format 1 maps load with every 30 cm column as 2 x 2 cells). Fill, sweep, aiming, the
  dirt / water box and the export all work on cells; the ground under a cell is its 30 cm column's.
- **The editor draws the export's own water** (`SceneExporter.WaterPixels`): what is drawn is what the game starts
  with, cut at wall faces. Redrawn after water, dirt and piece changes (pieces: once per frame at most).
  Test: --test-aim 9 (wall face at x -2025 cutting a column: export and drawing both stop at -2025).
- **Freeze:** the export's water pass took ~540 ms for the editor; now ~0.1 s (the dry-margin filter only around
  the water, dry pixels skipped in the editor's pass).
- **Hidden pit on the landscape:** it stood 9 m under the hill on world 2 (the "water source" column in tttteest).
- Point 2 (brush dirt and floors under water): test map `--build-water-under` (basins A bare, B blob, C floor) for the
  PO to check in game before changing anything.
- Point 2 tested by the PO in game: water flows around brush dirt and floor pieces: fine, nothing to change.
- **Two water modes on the wheel (PO 2026-12-16):** **Box** (drag a rectangle; walls inside stop it) and **Pool** (click
  one point: filled at that height to the walls around it, one sample per 15 cm cell at its centre; the export keeps
  every such cell, also along turned walls, so 45° basins hold water up to the wall with slight ripples). + / - set
  the depth (the wheel while dragging a box). Bodies carry `pool` in level.json.
- **Outline:** the editor draws a light line around the water shape it worked out (editor only).
- Test map `--build-water-45`: two basins turned 45°, A Pool, B Box. Test: --test-aim 10.
- **Water on the Q wheel** (it was only reachable through the hotbar prefab). A fill is **one piece**: its rectangles
  share a `group` (level.json); select, move, change level and delete act on the whole fill. Old levels: touching
  rectangles of one level count as one piece.
- **Pool (PO, later 2026-12-16):** a single click, no box. It needs an enclosing basin: the map edge is no border,
  and more than 100,000 cells (~2,250 m²) counts as not enclosed (the cap; an open area froze the editor). The blue
  preview shows only once the search found the basin closed; otherwise the hint says "not enclosed".
- The selection box of a fill turns to fit it (a pool in a 45° basin: a 45° box like the basin). Moving keeps shape and turn.
- Pool aim: only a blue circle floating at the water surface. The preview searches at most 15,000 cells (~340 m², ~6 ms);
  bigger basins show no preview, the click checks up to the 2,250 m² cap. Hints name the cap.
