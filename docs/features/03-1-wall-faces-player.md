# 03-1 Held wall faces the player

- **Source:** Fixes.md 3.1 "Default Wall Orientation"
- **Type:** feature
- **Priority:** medium

## Product owner decision (2026-12-15)
While held, the piece **follows the view in 90° steps** (its broad side faces the player) until the player
turns it with the wheel; from then on its turn is fixed until a prefab is picked again.

## Current behaviour
- `Hold()` sets the held template's yaw **once**, when the prefab is picked:
  `round(-cameraYaw / 90) * 90 - 90` (`EditorScreen.Tools.cs:252`). Looking around afterwards does not change it.
- The wheel turns the held piece by `AngleStep` (5° with Snap, 1° without; `EditorScreen.Tools.cs:714`).
- Several placement rules set the yaw themselves and must keep winning: stacking on a piece of the same size
  (`StackOnPiece`, `EditorScreen.Tools.cs:912`), edge/corner/face snapping (`SnapToPiece` etc. in
  `EditorScreen.Handles.cs`), sticking and wall-mounted objects (`FaceAlong`, `MountAt`).
- Middle click "take prefab" copies the aimed object's turn (`Hold(src.Prefab, src)`).

## Change
1. Add `_yawFollowsView`. `Hold()` with `like == null` sets it true; a wheel turn while placing, middle-click
   take (copies a turn), and the start of a zoop set it false.
2. While true, `UpdateGhost` recomputes the template yaw from the camera every frame with the same 90° rule.
3. Check the rule itself: the piece's long axis (its X, e.g. the wall's 3.99 m length) must be
   perpendicular to the horizontal view direction for camera yaws 0, 90, 180, 270, 44 and 46°. If an object
   has a front (`Prefab.GameYaw`, fridge, lamps), its front faces the player.
4. 90° steps keep water-holding pieces on the water grid (`OnWaterGridShape` needs yaw in 90° steps).
5. Key list for Place: "Wheel: turn (fixes the turn; until then it faces you)".
6. Applies to every held prefab that has no own orientation rule (sticking, wall-mounted and standing ones
   keep theirs).

## Acceptance criteria
- Pick a wall, look around: the wall keeps its broad side towards you, switching at 45°.
- Scroll once: it turns 5° and stays put when you look around.
- Placing, stacking and edge snapping work as before (`./run_tests.sh build round2`).
- Rotating after placement (Rotate tool) unchanged.

## Tests
- Self-test: hold a wall, set camera yaw to the six angles above, check the ghost's X axis against the view;
  scroll once and turn the camera, check the yaw is unchanged.

## Done (2026-12-15)
- `_followYaw` / `ViewYaw()` / `FollowView()` in `EditorScreen.Tools.cs`. Any change to the held yaw that the follow logic
  did not make (wheel, a test, a taken prefab) stops the following; the wheel also refreshes the key list.
- Check of step 3 found the old rule wrong: `- 90` put the wall's length **along** the view. Now
  `round(-cameraYaw / 90) * 90`; the side facing the player is the piece's +Y side. Fronted objects (`GameYaw`: fridge,
  water vacuum) now face 90° differently than before; not checked in game.
- Self-test in `--test-wheel` (six camera yaws, then a wheel turn fixes the turn). Its two failures
  (duplicate a cone, captured zoop) were already failing on 148d118.
