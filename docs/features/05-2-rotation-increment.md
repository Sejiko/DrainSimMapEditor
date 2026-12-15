# 05-2 Rotation lands on multiples of 5°

- **Source:** Fixes.md 5.2 "Default Rotation Increment"
- **Type:** fix
- **Priority:** low effort

## Product owner decision (2026-12-15)
With Snap on, turning should **land on multiples of 5°** (0, 5, 10…), even when the object started at an
odd angle.

## Current behaviour
- The step is already 5° with Snap on (the default, `_snap = true`, `EditorScreen.Tools.cs:24`) and 1° with
  Snap off (`AngleStep`, `EditorScreen.Tools.cs:86`).
- Steps are **relative**: the wheel adds ±5° to the current angle (`OnWheel`, `EditorScreen.Tools.cs:746`,
  and the held piece at `:714`); the gizmo ring snaps the dragged *amount* (`EditorScreen.Handles.cs:468`).
  An object at 3° goes to 8°, 13°…
- Rotate turns about fixed world axes and reads yaw/pitch/roll back from the turned axes (`Turn`,
  `EditorScreen.Handles.cs:421`), so a pitch or roll turn can change all three angles of a tilted object.

## Change
- **Yaw** (turn about up, the common case; wheel, ring, held piece): with Snap on, the result is rounded to
  the next multiple of 5° in the turn's direction (3° + one notch -> 5°, then 10°). Gizmo drag: the target
  angle (start + drag) is snapped, not the amount.
- **Pitch / roll** (world Y / X): when the object's other angles are multiples of 90° (upright or flat
  pieces), snap the changed angle the same way. For compound angles keep relative 5° steps and say so in the
  hint ("5° steps from the current angle").
- Snap off: unchanged (1°).
- The E dialog's Turn fields stay exact (typed values are not rounded).

## Acceptance criteria
- An object at yaw 3°: one wheel notch -> 5°, next -> 10°; one notch back from 3° -> 0°.
- Ring drag on an object at 3° shows and applies 5°, 10°… (hint "+2°" for the first step is fine, or show the
  absolute angle).
- Held piece: its yaw stays on multiples of 5° (it starts on 90° steps, 03-1).
- `./run_tests.sh` unchanged.
