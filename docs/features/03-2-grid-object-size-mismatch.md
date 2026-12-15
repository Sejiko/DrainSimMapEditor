# 03-2 Grid and object size mismatch

- **Source:** Fixes.md 3.2
- **Type:** investigation + fix
- **Priority:** high
- **Depends on:** 00-b (shared grid model and the product decision A/B/C there)

## Problem
With Snap on, placed pieces do not line up with the grid you see, and sizes are not the round numbers you
expect.

## Findings (code)
1. **The pivot is snapped, not the edges.** `Snapped()` (`EditorScreen.Tools.cs:810`) rounds the aimed X/Y to
   0.5 m and `UpdateGhost` puts the piece's pivot there (`EditorScreen.Tools.cs:881`). Basic shapes pivot at
   their centre, so a 1 m block's edges are on the lines but a 3.99 m wall's are not.
2. **Then the water grid moves it again.** `AlignToWaterGrid(_ghost, size: true)` (`EditorScreen.WaterGrid.cs`)
   puts the edges of water-holding pieces on 15.36 uu and rounds their sizes to whole 15.36 uu steps. The
   result is on neither grid: up to 7.7 cm off the 0.5 m lines, and a 1 m block becomes 1.0752 m
   (`docs/ux-issues.md` #6).
3. **The visible grid is a third one.** The superflat floor draws 1 m and 5 m lines (`DirtAreas.cs:94`); on
   dirt-ground maps there are no lines at all.
4. **Default sizes are water-grid sizes.** Wall 399.36 x 61.44 x 300, floor 399.36² x 20 (handoff "Water").
   The E dialog shows them as 3.99 / 0.61 m, which reads like a rounding error.
5. Displayed vs in-game: basic shapes are the engine's 100 uu cube scaled, and the game rounds nothing
   (handoff), so the E dialog's size is the in-game size. The mismatch is grid vs grid, not editor vs game.
   Downloaded models are fitted into the game's measured box; F2 box markers show the real box.
6. Move drags snap the *distance moved* to 0.5 m or 15.36 uu, then world-aligned arrows round the position
   (`EditorScreen.Handles.cs:454`): the same pivot-vs-edge mix.

## Change (after the 00-b decision)
- Snap **edges** (the box's min corner) for box pieces, not the pivot, in placing, moving and zoop.
- Show the grid that applies: lines (or spikes, 03-3) of the active snap grid around the held/moved piece;
  the superflat floor lines match the snap step.
- Size readout says when a size is grid-rounded: "1.08 m (water grid)" next to the field and in the
  Scale hint.
- One snapping code path from the `Grid` module (00-b) for Place, Move, Scale, zoop and Duplicate.

## Acceptance criteria
- With Snap on, a placed default wall's faces lie on the visible grid lines.
- Moving it along an arrow keeps the faces on lines.
- The E dialog size equals the exported size (to 0.01 m) and says when the water grid rounded it.
- Probe map from 00-b checked in DrainSim's editor: faces where the editor showed them.

## Open question
- Decision A/B/C in 00-b (which grid building pieces use).

## Done (2026-12-15, option A)
- Placing, Move (arrows and free move), Scale and zoop already put water-holding pieces' edges on the water grid
  (`AlignToWaterGrid`); checked, no code change needed there. Other objects keep the 0.5 m pivot snap (option A).
- E dialog: a piece on the water grid gets a note under Size with the exact width / depth (4 decimals) and "sized to the
  game's 15.36 cm water grid". Scale hint: "(water grid: 15.36 cm steps)" while Snap is on.
- Not done here: drawing the water grid (that is 3.3, spikes); the superflat 1 m lines still do not match it.
- Not checked: the probe map in DrainSim's editor.
