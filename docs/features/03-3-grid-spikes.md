# 03-3 Green grid spikes for dirt and water

- **Source:** Fixes.md 3.3 "Grid Indicators for Dirt and Water" (+ product owner note on 10: "green spikes on
  water pixels")
- **Type:** feature
- **Priority:** medium (helps verify 07-2 and 10)
- **Depends on:** 00-b (which point of a cell is the true grid position: edge or centre)

## Product owner decisions (2026-12-15)
- Spikes on the **dirt grid** (one per 30 cm voxel) and on the **water grid** (one per 15.36 cm water pixel).
- **Both** ways to show them: on by default while a dirt or water tool is held, and a toggle key that shows
  them in any tool.

## Design
- Thin green vertical poles, about **1 m** tall, standing on the surface (ground, dirt or floor top) at each
  grid position around the aim point.
- Dirt tools (Area, Block, Brush, Blob): voxel grid. Water tool: water-pixel grid. Toggle in another tool:
  the grid of the last dirt/water tool, or both in two greens (decide while building).
- Radius about 3 m around the aimed point, fading out towards the edge (dirt about 20 x 20 poles, water about
  40 x 40). The aimed cell's poles are brighter.
- Grid positions: cell **edges** (the corners where cells meet), because area and water edges sit there. If
  00-b finds the exported dirt edges at cell centres, use what the game does and fix the editor first.
- Toggle key **F3** (F1 key list and F2 box markers exist; F3 is free). Listed in the full key list.
- Drawn with one `MultiMeshInstance3D` per grid, unshaded, editor-only render layer
  (`DirtAreas.EditorOnlyLayer`), never in pictures or exports. Rebuilt only when the aimed cell changes.
- Optional later: the 0.5 m object grid while placing/moving with Snap (3.2).

## Acceptance criteria
- Dirt tool: poles every 0.30 m on the surface around the aim; water tool: every 0.1536 m.
- F3 shows/hides them in any tool; leaving a dirt/water tool hides the default ones.
- A water rectangle's and a dirt area's edges in the editor fall exactly on poles (after 00-b / 10).
- No frame-time change on bigDam 2x (`--fps-probe`).
- Not visible in `--shot` pictures or exported thumbnails.

## Done (2026-12-15)
- `EditorScreen.GridSpikes.cs`: green poles, 1 m tall, 1.5 cm thick, on the cell **corners** within 3 m of the aim,
  standing on the surface below (one downward ray each, starting 1.5 m above the aimed height). Dirt tools: 30 cm voxel
  grid (green); Water tool: 15 cm water-pixel grid (mint; 15 cm since the 15.36 correction). The aimed cell's four corners
  are white; the rest fade towards the edge. Rebuilt only when the aimed cell changes; editor-only layer.
- F3: spikes in every tool (the grid of the last dirt / water tool); in the full key list.
- `--tool NAME` start flag for pictures with a tool held.
- bigDam 2x `--fps-probe 8`: 180 FPS with and without (worst frame 7.6 -> 11 ms, the one rebuild).
- To decide with the product owner: the water grid at 3 m is dense (~1,250 poles) and hides the ground up close;
  a smaller water radius (e.g. 1.5 m) may read better.

## Product owner round (2026-12-15)
- No spikes on walls: each pole's ray starts 4 m above the aim; a foot more than 0.5 m above the aimed surface (a wall
  or piece top) is left out.
- Radius 1.5 m for both grids.
- **Snap to spike** (with Snap, G): dirt area / block and water sweeps run from the spike nearest the press to the spike
  nearest the far corner (voxel corners; `CornerOf`, `CornerCells`, `SweptDirt`, `SweptWaterCells`). The white spike is the
  one a sweep would snap to. Water spikes are 15 cm but water bodies are still per voxel (feature 10), so water snaps to
  every second spike (the 30 cm corners).
- Water sweep like the select box: the far corner is the aimed ground (sky keeps the last one), the rectangle is flat,
  and the wheel sets the depth while sweeping (status "Water depth"). The old rule (water rises to the far corner's
  height, 5 m ahead in the sky) is gone.
- Water aim indicator smaller: ring 15 cm (was 40), lines 2 px (was 4), sweep corner cube on the ground.

## Product owner round 3 (2026-12-15)
- **Dots, not poles:** 2.5 cm dots on the surface; the snap dot is white and twice the size.
- Dots left on wall faces / corners (the spot itself missed the wall top and found its foot) are gone: each dot probes its
  spot and 3 cm around it, and is left out when a probe lands on a placed object, unless that object's top is what you
  aim at from above (a floor you build on).
- Water marker: a white circle (12 cm) around the snapped point (nearest 30 cm corner with Snap, else the aimed column's
  centre) and a blue 30 cm square at the water's height there; while sweeping, a circle at the start and the far corner.
  The red ring and stick are gone (the hint text still says when a click would run out).
- Round 4: the water circle is red. Dots on a wall's face line or corner stay (any probe on open ground keeps the dot, at
  the exact corner), so sweeps can start at the inner corner. Limit until feature 10: water snaps to 30 cm corners, so a
  wall face on an odd 15 cm line (FeatureTests' +X wall at -2025) has no water snap point on it.
- Round 5: the water circle snaps to **every** water dot (15 cm, `WaterCornerOf`), not only the 30 cm corners, so the
  dots on odd 15 cm lines (FeatureTests' +X wall face) can be reached. A swept rectangle covers the 30 cm water columns it
  touches (`WaterCornerCells`); the export stops the water at wall faces per pixel. Wall-face dots stay drawn; the product
  owner tests in game whether water placed from them works.
- Debug (product owner wants to verify which dots a sweep used): every water sweep that fills writes its two snapped dots
  (metres), the columns and the level to the status line, stdout (`water-dots:`) and `water-dots.log` in the project
  folder (`EditorScreen.LogWaterDots`). Remove once 10 is done.
- Round 6: dot radius **0.5 m**. Faster rebuild: a dot casts only its own ray on open ground; the 4 probes around it run
  only when that ray lands on a piece (face lines). Measured: 8-35 dots in 1-2 ms per rebuild (only when the aimed dot
  changes).
- **Played (product owner, 2026-12-15):** FeatureTests water swept exactly corner dot to corner dot (logged
  (-39.60, -24.00) to (-20.25, -0.60) m, 2 m deep): **perfectly still**. Swept one dot (15 cm) inside: slight ripples.
  The 15 cm water dots on the wall faces are the right grid; keep the wall-face dots.
