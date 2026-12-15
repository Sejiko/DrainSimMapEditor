# 06-1 Gizmo drag: direct vs smoothed (experiment)

- **Source:** Fixes.md 6.1 "Mouse Movement Behavior"
- **Type:** experiment: build both variants, test, then decide (do not commit to one before testing)
- **Priority:** medium

## Current behaviour
- Gizmo drags are direct: mouse motion accumulates (`_dragAcc`), is projected on the handle's screen
  direction and applied at once (`FeedGizmoDrag`, `EditorScreen.Handles.cs:442`); Snap rounds the amount.
- The free grab (hold 250 ms on an object, Move/Duplicate) moves the object so the grabbed point stays under
  the crosshair (`UpdateMove`, `EditorScreen.Tools.cs:1327`), also direct.

## Build
- Setting `GizmoFollow` = **Direct** (A) | **Smoothed** (B), plus `GizmoSmoothMs` (default 60 ms, range
  20-200). Switchable at runtime for side-by-side testing: a dev key (e.g. F6) and the settings screen.
- B smooths only what is **shown**: each frame the shown value moves towards the target value with an
  exponential filter (`shown += (target - shown) * (1 - exp(-dt / tau))`). The target is computed exactly as
  today (Snap included). On release the object gets the **target**, never the smoothed value, so B cannot
  lose precision at the end.
- Apply to arrow, ring and scale drags, and to the free grab.
- With Snap on, B makes the object glide between grid steps instead of jumping.

## Test protocol (product owner, both variants, same tasks)
1. Put a 1 m block flush against a wall's edge, 5 times.
2. Move a block exactly 0.5 m along an arrow with Snap on, and 7 cm with Snap off.
3. Rotate a wall to 45° with the ring.
4. Drag a stack of 10 pieces across the map.
Note per variant: time, overshoots, how it felt (precision, responsiveness, small moves). Write the result into
this file and pick A, B (with a tau), or "B only for the free grab".

## Acceptance criteria (for the experiment build)
- Both variants selectable without a restart; Direct is exactly today's behaviour.
- In B the final position always equals what A would give for the same mouse input (self-test: feed the same
  drag to both, compare after release).
