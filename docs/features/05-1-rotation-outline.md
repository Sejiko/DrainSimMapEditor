# 05-1 Rotate gizmo: solid outline

- **Source:** Fixes.md 5.1 "Rotation Outline"
- **Type:** bug
- **Priority:** medium (visual)

## Problem
The Rotate gizmo's black outline does not look like one solid line.

## Findings (code)
- The gizmo is one `ImmediateMesh` surface, unshaded, **no depth test, alpha blending**, render priority 100
  (`BuildGizmo`, `EditorScreen.Handles.cs:59`).
- Each ring is 48 straight segments; each segment is drawn by `OLine` (`EditorScreen.Handles.cs:309`) as
  **a dark quad (alpha 0.75) and then the coloured quad**, segment after segment.
- Effects of that order:
  1. the dark quad of segment *i+1* is drawn **over** the coloured quad of segment *i* where they overlap, so
     dark ticks cross the coloured ring at every joint (a dashed look);
  2. two semi-transparent dark quads overlap at each joint and blend twice: darker blobs;
  3. segments are separate quads with no joins: small notches on the outer side of the curve;
  4. `Line` turns each quad towards the camera from its own start point (`EditorScreen.Handles.cs:315`), so
     neighbouring quads twist differently where the ring is seen edge-on.
- The Move/Scale arrows use the same `OLine`, but a single straight shaft has no joints, which is why only the
  rings show it.

## Fix
- Draw **all outlines first, then all colours** (two passes over the same geometry), or two surfaces with
  the outline at a lower render priority.
- Build each ring as one **continuous strip** with shared vertices at the joints (camera-facing per vertex,
  using the average of the neighbouring directions), so there are no overlaps or notches.
- Make the outline opaque (or draw it once as one strip) so overlaps cannot darken.
- Keep the axis lines and the hot/locked colours as they are.

## Acceptance criteria
- Rings and their outlines look continuous from any angle, also edge-on and when hot (1.6x thick).
- Screenshot check: `--select N --shot` with the Rotate tool from three angles, before/after.
- No change to picking (`_handles` stay as they are).
