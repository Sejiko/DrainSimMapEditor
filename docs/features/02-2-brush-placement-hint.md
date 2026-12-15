# 02-2 Dirt brush lands on the floor instead of the dirt in front

- **Source:** Fixes.md 2.2 "Incorrect Placement Hint"
- **Type:** bug (reproduce first)
- **Priority:** high (core brush behaviour)
- **Depends on:** 00-a helps (one hit for column and height) but is not required for the fix

## Product owner report (2026-12-15)
Aiming at dirt that is between the player and the floor, the brush (preview and result) **landed on the floor
behind it**; the product owner wanted it on the dirt in front.

## Current behaviour (code facts)
- Preview and placement use the same `DirtSphereAt()` (`EditorScreen.Tools.cs:932`), so they agree with each
  other; the problem is which surface is chosen.
- `DirtSphereAt` takes the **column** from `GroundVoxel` (all collision layers, `EditorScreen.cs:556`) and the
  **height** from `SurfaceAt` (`1 | PickLayer`, `EditorScreen.Tools.cs:791`): two separate rays.
- The centre is snapped to the voxel column's centre (`v + 0.5`) and put 0.35 radius **straight down** from
  the hit, whatever the surface's slope.
- While the button is held the stroke is only a see-through preview tube (`ShowStrokePreview`), **without
  colliders**; spheres and colliders are added on release (`FinishStroke`, `EditorScreen.Tools.cs:1000`).
- A *finished* stroke does get colliders: the self-test "a second stroke over the first sits on top of it"
  passes (`EditorScreen.TestRound2.cs:161`).
- The brush preview material ignores depth (`NoDepthTest`, `DirtAreas.cs:58`): the ball is drawn on top of
  dirt that actually hides it.

## Hypotheses (confirm by reproduction, most likely first)
1. **Painting over the stroke you are still drawing.** Its dirt has no collider yet, so the ray passes the
   preview dirt and lands on the floor (e.g. going back over the stroke to build it up, or a stroke that
   curves back in front of you).
2. **The ray starts inside a dirt collider** (camera or walker inside a brush ball): Godot rays do not report
   a convex shape they start in (`HitFromInside` is false), so they pass through it.
3. **The two rays disagree** in some case (a collider on a layer one mask has and the other lacks).
4. The preview drawn through dirt makes a correct result look wrong (perception, not position).

## Steps
1. **Reproduce** with a self-test `--test-brush-over` (and ask the product owner for their exact case if it
   is not 1): paint a stroke, without letting go come back over it; paint while standing inside a ball;
   log `GroundVoxel`, `SurfaceAt` and `DirtSphereAt` per frame.
2. Fix the confirmed cause:
   - for 1: the aim also tests the in-progress stroke (cheap ray-sphere tests against the recorded
     spheres, or temporary colliders), so a stroke can build on itself;
   - for 2: set `HitFromInside = true` on aim rays, or step the ray origin out of the shape;
   - for 3: one hit for column and height (00-a).
3. Place the centre along the **hit normal** (sunk 0.35 r into the surface along the normal, see 02-3 for the
   adjustable lift) and keep the exact hit X/Y instead of the voxel centre (spheres store fractional X/Y
   already).
4. Make the preview honest: depth-tested see-through ball plus an always-on-top contact ring where it meets
   the surface (like the Blob preview, `DirtAreas.ShowBlobPreview`).

## Acceptance criteria
- Aiming at dirt in front of the floor (placed dirt, or the stroke being painted) puts the brush on that dirt.
- The preview ball sits where the dirt will be; hidden parts look hidden.
- The existing brush checks in `--test-round2` still pass.

## Open question
- Should painting over the *current* stroke stack on it (like holding still does)? Recommended: yes.
