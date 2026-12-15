# 01-2 Target indicator (yellow dot)

- **Source:** Fixes.md 1.2
- **Type:** feature
- **Priority:** medium
- **Depends on:** 00-a (the dot must show the same hit the tool acts on)

## Goal
A small, subtle yellow dot on the surface the current tool targets, at the real hit position. Hidden when
there is no valid target.

## Current behaviour
- The crosshair (`Crosshair`, `EditorScreen.cs:1047`) is a plus or a red X with one hint line. Objects under
  the crosshair glow (hover), dirt/water tools have their own previews, the water tool draws a ring at the
  start column (`DrawWaterAim`, `EditorScreen.Handles.cs:979`).
- Nothing shows *where* on a surface the ray hit, or that it hit nothing.

## Design
- While the mouse is captured the aim ray goes through the screen centre, so the hit always projects onto the
  crosshair. A flat 2D dot would hide behind it. So the dot is drawn **in 3D on the surface**: a small disc
  lying on the hit surface (oriented by the hit normal), constant on-screen size (about 6 px), yellow with a
  thin dark rim, drawn on top (no depth test) with about 80 % opacity. It tells "there is a target, and this
  is its surface"; on slopes and walls the disc's tilt shows the surface angle.
- When the cursor is free (menus, dialogs, select box) the aim follows the mouse and the dot follows it too.
- Hidden when: the ray hits nothing (sky), the hit is beyond the tool's reach, a menu/wheel/dialog is open,
  or the current tool cannot act there (e.g. Select aimed at bare ground: decide per tool via 00-a).
- Colour: a softer yellow than the gizmo's hot colour (`HotColor`, `EditorScreen.Handles.cs:50`) so it is not
  read as a grabbed handle.
- Editor-only render layer (`DirtAreas.EditorOnlyLayer`), not in pictures or exports.

## Acceptance criteria
- Aimed at an object, dirt, ground or water surface: a small yellow disc lies on that surface.
- Aimed at the sky or out of reach: no disc.
- The disc sits on the same point the tool uses (00-a), also for water (where the ray crosses the water
  surface, not the ground behind it).
- No visible frame-time change (`--fps-probe` on bigDam 2x).

## Tests
- Self-test: aim at a wall, the sky and water; read the dot node's visibility and position.

## Option (not asked for, consider later)
- For tools whose effective point differs from the hit (Snap to the 0.5 m grid, brush column, zoop), a second
  faint marker at the snapped point.
