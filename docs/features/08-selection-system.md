# 08 Selection system (investigation + proposal, needs approval)

- **Source:** Fixes.md 8 "Selection System"
- **Type:** investigation and brainstorm. **Document problems and proposal first; do not replace the system
  before approval.**
- **Priority:** high (several other points build on it)
- **Depends on:** 00-a (aim model). Relates to 07-1 (dirt selectable), 06 (gizmo), 09.

## How it works today
- Picking: `PickObject` = first physics hit on `PickLayer` (objects only) along the aim ray
  (`EditorScreen.Tools.cs:784`); `ObjectOf` drops hidden and locked objects (`ObjectLayer.cs:120`).
- Colliders: one static body per part of an object's model (boxes, per slab for slabbed pieces,
  `ObjectLayer.cs:262` and `:296`); hidden objects get collision layer 0 (`ObjectLayer.cs:80`).
- Selection list: `ObjectLayer.Selected`; click selects, Ctrl+click selects all of the same kind
  (`SelectAt`), Select tool sweeps a box (`EditorScreen.SelectBox.cs`); Move/Rotate/Scale select on press.
- Gizmo first: goal drag, then gizmo handles (screen-space, 16 px; `PickHandle`, `EditorScreen.Handles.cs:286`),
  then the tool; a press near the gizmo's middle grabs the object (`StartGizmoDrag`).
- E dialog has its own pick that also finds hidden objects by a ray/box test (`EditorScreen.ObjectSettings.cs:38`).
- Water has no collider; `AimedWater` finds it by maths. Dirt has colliders on layer 1.

## Problems found
1. **Dirt does not hide objects from selection**: `PickObject` only looks at `PickLayer`, so an object behind a
   dirt mound is selected/moved/deleted through the dirt.
2. **Locked objects block clicks**: their collider stays on `PickLayer`; the ray stops there and `ObjectOf`
   returns null, so nothing behind is picked. The E dialog promises "Lock: clicks pass through it".
3. **Three ways to pick** (physics ray, the E dialog's box test for hidden objects, screen-space gizmo) plus
   per-tool masks and lengths (00-a). Hover, click and E can disagree.
4. **Overlapping objects**: coincident faces (stacked duplicates, a floor inside a wall) give whichever collider
   physics reports first; there is no way to reach the other one except hiding.
5. **Collision boxes vs what you see**: downloaded models are drawn fitted into a box; thin parts can be hard to
   hit, big empty boxes (barns) catch clicks in empty space.
6. Known open items: right click means different things per tool (`docs/ux-issues.md` #13); picking a tool from
   the Q wheel clears the selection (`docs/test-findings.md:51`).

## Answers to the Fixes.md questions (proposal)
- **Overlapping objects:** nearest hit wins. For hits within 2 cm of each other: the already selected one wins
  (so a click keeps the selection), then the smaller box, then the most recently placed.
- **Same position:** click again on the same spot (or Alt+click) **cycles** to the next object along the ray;
  the status line says "2 of 3 objects here". Box select takes all.
- **Geometry for picking:** dedicated selection boxes = the game's box (what F2 shows and what is exported),
  per part for many-part models (barns), with a minimum thickness of 10 cm. Predictable and matches the export.
- **Terrain, water, objects:** objects are selectable; dirt areas/blocks become selectable with 07-1; water is
  targeted by the water and delete tools only; ground never. Dirt and ground **occlude** objects; water does not
  occlude objects for selection (you see through it) but is in front for the water/delete tools (as today).
- **Locked:** decide: (a) not selectable and **transparent to clicks** (as the dialog says; recommended), or
  (b) not selectable but **blocks** clicks. Hidden: transparent (as today), E finds it through the same query.
- **Gizmo:** gizmo handles first, then the object under the gizmo's middle (grab), then normal picking. No
  picking or hover changes while a drag runs.

## Proposal (staged)
1. Build on 00-a's `AimQuery`: one ordered hit list; selection = first selectable object not occluded by dirt or
   ground; locked/hidden handled by the decision above; E uses the same query.
2. Click cycling for coincident hits.
3. Selection boxes from the game box (replace model-part colliders for picking; keep model colliders for
   walking if needed).
4. With 07-1: dirt areas join the selection.

## Acceptance criteria (stage 1)
- Self-test `--test-select`: object behind dirt not picked; object behind a locked one picked (if (a)); two
  coincident blocks reachable by clicking twice; E opens the same object a click selects.
- `./run_tests.sh delete round2 build` still pass.

## Decision needed
- Locked objects: (a) click-through or (b) blocking? Approve the staged plan.

## Result (2026-12-16)
- Locked: (a) click-through (00-a). Stage 1 done with 00-a (`Aim`, `--test-aim`).
- Stage 2: PO wanted "better keys" than Alt+click (KDE moves windows with Alt+drag): **V** picks the next object at the
  spot (`CycleAimedObject`, `PickCandidates`); the status says "2 of 3 objects here". Ties within 2 cm: the selected
  one first, then the smaller, then the newest. Hover, click, Move, Delete all use the cycled one (`PickObject`). In
  the key list of the object tools.
- Stage 3: already in place: every object's pick collider is its game box (min 20 cm), slabbed pieces one box per slab
  (`ObjectLayer.cs` `Collider` / slabs). Downloaded models never had model-shaped colliders.
- `--test-aim`: V reaches two coincident blocks and one behind, wraps; at a tie the selected one comes first.
