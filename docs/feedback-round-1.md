# Editor feedback, round 1: core issues and fixes

This round comes from the product owner's first full map creation test (`docs/map-creation-test.md`, 2026-12-10), run
with the UI scale at 125%. The 18 findings group into six core issues. Each issue lists the findings it covers, how other
editors handle it, and what we changed.

## 1. Readability: the UI is too small and the screens look unbalanced
Findings: text too small even at 125%; title and description side by side look odd; superflat is easy to miss.

- **Others:** editor UIs grow their base font together with the scale setting. Settings that change a whole level (game
  mode, ground type) appear as large picture cards, like the base world and weather cards we already have, not as a
  checkbox line.
- **Fix:**
  - Base font 16 → 18, small text 14 → 16, headers bigger; the in-editor overlays follow.
  - The Create screen stacks title over description.
  - Superflat becomes a **Ground** choice of two cards, "Dirt ground" and "Superflat", placed right under Base world.

## 2. Camera control is unclear
Findings: tabbing out should stop the camera; fly up/down with Shift/Space, "flying with camera"; fly vs walk mode
needs a visible indicator.

- **Others:**
  - Unreal, Unigine and Blender fly with WASD along the view, with Q/E (Blender: Q/E, Unigine: Q/E) for down/up in
    world space and the wheel for speed. ([Unreal viewport controls](https://dev.epicgames.com/documentation/unreal-engine/viewport-controls-in-unreal-engine), [Unigine navigation](https://developer.unigine.com/en/docs/2.18/editor2/navigation), [Blender fly/walk](https://docs.blender.org/manual/en/2.83/editors/3dview/navigate/walk_fly.html), [Blender Q/E discussion](https://projects.blender.org/blender/blender/issues/38561))
  - Creative-mode games fly level: W never changes height, Space/Shift do.
  - Every FPS-style editor stops looking when the window loses focus and asks for a click to resume.
- **Fix:**
  - **Level flying**, the new default: W/S stay horizontal; Space/Shift (or E/C) change height. "Fly where you look"
    is a setting.
  - **F** switches flying and walking (double Space still works). A **mode badge** shows a wing or boot icon with
    "Flying" / "Walking" in the top panel.
  - **Focus:** when the window loses focus the camera stops and the mouse is freed. Clicking into the view resumes, and
    the first mouse jump is ignored. Alt+Tab no longer opens the prefab menu.

## 3. Menus: one place for every setting
Findings: Finish level also in the Esc menu; split map settings from the Esc menu, with a button reached via Alt+click;
the top panel should show the tool icon.

- **Others:** Fortnite Creative and Roblox Studio keep island/place settings in their own window, apart from the pause
  menu.
- **Fix:**
  - The Esc menu has Resume, Save, Test in game, Quick export, **Finish level**, **Map settings** and Save and exit.
  - **Map settings** is a window with title, description, weather and ground (superflat), opened by a button in the
    top panel (hold Alt and click it) or from the Esc menu.
  - The top panel shows a **tool icon** next to the tool name; while placing, it shows the prefab's icon.

## 4. Prefab menu: too small, one column, icons ignore the material
- **Others:** creative inventories (Minecraft, Fortnite, Satisfactory) show a grid of tiles with big icons; the
  description appears for the tile under the mouse.
- **Fix:**
  - The menu fills about 85% of the screen.
  - Prefabs show as a grid of tiles (icon and name, as many columns as fit), with a detail strip at the bottom for the
    hovered one.
  - Building-piece icons in the menu and hotbar take the chosen material's colour.

## 5. Placing and changing objects needs direct handles
Findings: ramps need to connect (zoop or snap); arrows for position and rotation, with the properties panel only for
precise values; a scale axis toggle with a visual indicator (Ctrl by default, rebindable later); a material tool
instead of the material list.

- **Others:**
  - [Satisfactory zoop](https://satisfactory.wiki.gg/wiki/Construction_Tool): hold and drag to place up to 10 pieces in
    a line, ramps diagonally. Its foundations and ramps snap edge to edge.
    ([ramps](https://satisfactory.wiki.gg/wiki/Ramps))
  - Gizmos are the standard. [Unreal](https://dev.epicgames.com/documentation/unreal-engine/transforming-actors-in-unreal-engine)
    uses red/green/blue arrows for X/Y/Z, rings for rotate and cube ends for scale, drawn at a constant size on screen.
    In-game editors use the same idea.
  - Roblox Studio's [Material Manager](https://create.roblox.com/docs/parts/materials) has a paint mode: pick a
    material, then click parts to paint them.
- **Fix:**
  - **Edge snapping** for building pieces (walls, floors, blocks, ramps). Aiming near an edge of another piece lines
    the new piece up with that edge, so a ramp continues a ramp, meets a platform edge, or a wall continues a wall.
  - **Zoop:** hold left while placing a building piece and pull. It previews a row of copies (up to 20) end to end
    along the piece, a rising chain for ramps; letting go places them.
  - **Gizmo:** for the Move, Rotate and Scale tools.
    - Move: X/Y/Z arrows. Rotate: three rings. Scale: three handles with cubes.
    - Aim at a handle and hold left to drag. Snap gives 0.5 m and 15° steps.
    - The old ways (free drag, wheel) still work.
  - **Axis toggle:** tap **Ctrl** in the Scale or Rotate tool to cycle the axis: all / X / Y / Z for Scale,
    yaw / pitch / roll for Rotate.
    - The HUD shows the axis, and the gizmo lights it up.
    - The wheel and the handles use it.
    - The key lives in one place (`EditorKeys`) so it can be rebound later.
  - **Paint tool** (toolbelt): the wheel picks a material from a strip of swatches, left click paints the object you
    aim at (or the selection), middle click copies an object's material. The material list leaves the properties panel.
    New pieces use the paint material too.

## 6. Water and goals
Findings: standing water is awkward to use and its visual is missing; the goal area cannot be resized and needs a name.

- **Others:**
  - Roblox's [Sea Level tool](https://create.roblox.com/docs/studio/terrain-editor) fills a region up to one level.
  - Atlas (0 A.D.) clicks the terrain to set a water plane.
  - Unreal draws water bodies as volumes.
- **Fix:**
  - **Click to fill:** one click inside a room or basin fills it up to the chosen depth, stopped by walls and other
    pieces with "Water flows around it" on. Sweeping a rectangle still works.
  - **Right click** (or Del) on water removes that body; **middle click** on water takes its depth.
  - The water now has **sides**, so it reads as a volume.
  - The preview shows the size and depth.
  - **Goal area:** a Size row in the properties panel and scale handles, and a **Name** field ("Goal 1" by default)
    that the game shows as the goal's location.
