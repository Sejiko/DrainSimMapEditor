# 01-1 Dirt sweep reach

- **Source:** Fixes.md 1.1 "Increase Player Look Raycast Distance"
- **Type:** fix
- **Priority:** medium
- **Depends on:** nothing (fits 00-a later: per-tool reach)

## Product owner decision (2026-12-15)
The range that feels too short is the **Dirt Area / Dirt Block sweep corner** (5 m). Picking and placing
already reach 3000 m and are not part of this.

## Current behaviour
- `DirtReach` (`EditorScreen.cs:500`) casts the cursor ray only `WaterReachM` = 5 m long
  (`EditorScreen.Tools.cs:41`). A surface counts only when it is closer than 5 m; otherwise the corner is the
  point 5 m ahead in the air.
- That air point also sets the dirt height: "looking over the ground (or up) raises the dirt to that height"
  (`DirtCorner`, `EditorScreen.cs:491`; `MakeDirt` uses `_dirtCornerZ`). So the 5 m limit is doing two jobs:
  the reach on the ground, and the height when aiming into the air.
- The wheel also sets the height in 0.5 m steps while sweeping (`OnWheel`, `EditorScreen.Tools.cs:723`).
- The water sweep shares the constant but already follows the aimed ground at any distance
  (`WaterReach`, `EditorScreen.Tools.cs:45`); only its sky fallback is 5 m.

## Change
1. Split the constant: `DirtGroundReachM` (how far an aimed surface counts) and `AirReachM` (corner
   distance when nothing is hit; stays 5 m for dirt and water).
2. Default `DirtGroundReachM` = **40 m** (proposal; see open question). The sweep is still clamped to the build
   area by `DirtAreas.MakeArea`.
3. Make the reach a setting in the settings screen ("Dirt sweep reach", 5-200 m), stored in
   `AppSettings` like the fly speeds. When 00-a lands, this becomes that tool's reach in `AimQuery`.
4. Keep the height rules: a hit on far ground puts the corner on that ground (no raise); aiming at the sky
   still raises to the air point 5 m ahead; the wheel height still wins as today.
5. Show the swept size while sweeping (crosshair hint, like the water box: "12.3 x 4.5 m, 0.5 m high"),
   because long reaches make big areas easy to make by accident.

## Acceptance criteria
- Aiming at ground 20 m away while sweeping puts the far corner there (preview and result).
- Aiming at the sky behaves as today (corner 5 m ahead, raises the dirt).
- The red X (outside the border) and the wheel height are unchanged.
- `./run_tests.sh build` still passes ("dirt aimed at the sky" check).

## Tests
- Extend `--test-build`: a sweep from the feet to a ground point 20 m away gives an area at least 19 m long.

## Open question
- 40 m default, or unlimited like the water box? (40 m keeps the horizon from making 150 m areas by accident.)
