# 07-2 Dirt and wall alignment in game

- **Source:** Fixes.md 7.2 "Dirt and Wall Alignment"
- **Type:** investigation, then fix
- **Priority:** high
- **Depends on:** 00-b (the probe map and grid module are shared)

## Problem
A flat dirt surface and a flat wall placed next to each other look aligned in the editor but stick out in the
exported game.

## Candidate causes (from the code; confirm in game)
1. **Half-voxel shift of exported areas** (00-b, conflict 3): the editor draws an area over
   `[30·X0, 30·(X1+1)]` uu, the export's distance field over `[30·X0-15, 30·X1+15]` if voxel sample *n* is at
   world 30·*n*. A dirt edge would then stick **15 cm out towards -X/-Y** and stop 15 cm short on +X/+Y.
   Blocks (`SetColumn` per voxel column) would shift the same way. Brush spheres do not.
2. **Dirt lift:** the game builds dirt 15 uu above the editor's top (`GameUnits.DirtLift`, on purpose so
   objects sink in a little). A dirt top flush with a wall top in the editor is **15 cm higher** in game.
3. **Grids:** dirt edges on 30 cm, wall faces on 15.36 cm (water grid) or 0.5 m; they meet only every 19.2 m.
   Next to a wall there is a gap or overlap of up to 15 cm that the editor shows truthfully but is easy to miss.
4. **Rounded edges:** areas have a 1-voxel (30 cm) edge rounding (`EdgeRound`, `DirtAreas.cs:31`), and the
   game's surface is interpolated between 30 cm samples: a dirt edge against a wall is a rounded lip, not a
   flat corner.
5. **Pivot/size of walls:** basic shapes are 100 uu cubes, centred (`Prefabs.cs:15`); the game rounds nothing
   (handoff). Unlikely, but the probe will show it.

## Investigation steps
1. Probe map (`--build-grid-probe`, 00-b) with, for Area and Block, on superflat and on dirt ground:
   - a wall face exactly on a dirt edge on each side (+X, -X, +Y, -Y),
   - a dirt top exactly at a wall top,
   - `--box-corners` posts at the wall corners, and spheres (control: no shift expected).
2. Export to the test slot and SaveScenes; look in DrainSim's editor and in play (bridge screenshots from
   fixed camera spots).
3. For each candidate say: editor, export or game interpretation. Write the measured offsets into
   `docs/handoff.md` (Game facts).

## Fix directions (choose after measuring)
- Cause 1: fix the half-voxel convention in **one** place (the `Grid` module, 00-b) so the editor mesh, the
  distance field and the water images agree.
- Cause 2: when a dirt top is meant to be flush with an adjacent piece's top (within 2 cm in the editor), export
  that area without the lift; or draw the lift in the editor (then objects placed on dirt need the lift too).
- Cause 3: "align to wall": snap a dirt area's edge to the nearest wall face (needs sub-voxel area edges,
  00-b option C; Blocks cannot, they stay on 30 cm), or snap walls next to dirt to the voxel grid.
- Cause 4: smaller `EdgeRound` where an edge touches a piece (keep 1 voxel elsewhere; it digs like the game's
  own dirt).

## Acceptance criteria
- In DrainSim, a dirt area and a wall that touch in the editor touch in game within 2 cm on all four sides,
  and a flush top is flush (within 2 cm), for Area and Block, superflat and dirt ground.
- The probe map is kept as a builder flag for later checks.

## Result (2026-12-16)
The product owner checked in DrainSim: a dirt face and a wall face meet flush (screenshot, one side). No code change
for 7.2 itself; likely settled by the 15 cm water-grid snap (00-b option A), which puts wall faces on the 30 cm dirt
columns' edges. Not measured: the other three sides, a flush top (the 15 uu `DirtLift`), Block vs Area, dirt
ground. Reopen if one of those sticks out.
