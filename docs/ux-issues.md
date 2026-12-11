# Clunky tools: UX problem list

What makes building a map hard today, from the feedback rounds, the map creation test and the bigDam work.
Sorted by how much it gets in the way. **Fixed** items were done on 2026-12-11 and are covered by `--test-build`;
they have not been tried by hand yet.

## Building (placing, moving, snapping)

| # | Problem | Status |
|---|---|---|
| 1 | Grabbing an object moved it by its centre: it jumped under the crosshair, so you could not drag it from the spot you grabbed. | **Fixed:** the grabbed point follows the crosshair. |
| 2 | A grabbed object always landed on top of the surface, so a pillar could not be sunk into the ground by dragging. | **Fixed:** the grabbed point follows the surface, so an object grabbed high up sinks in. The wheel still raises and lowers it while dragging. |
| 3 | The Move arrows were always world X/Y/Z, so a turned wall could not be moved along its own length. | **Fixed:** the arrows follow the object's turn. Tap Ctrl to switch to world axes. |
| 4 | Zoop picked its axis on the first copy and never changed it. Walls only went along their length, and nothing went upwards. | **Fixed:** the axis follows the cursor (X, Y or Z, with a little hysteresis). Rows can go up. |
| 5 | Snapping only knew top edges and wall corners. A block aimed at the side of a wall jumped to the wall's middle, at the top. Blocks did not line up with turned pieces. | **Fixed:** face snapping. Aim at any side or the bottom of a box piece and the new piece sits flush at the aimed spot (0.5 m steps, or whole pieces when the sizes match), turned like the target. |
| 6 | The water grid silently resizes walls, floors and blocks to multiples of 15.36 cm (a 1 m block becomes 1.075 m) and nudges positions by a few cm. It is needed for calm water, but surprising. | Open: show it, for example "sized to the water grid" next to the size in the panel. |
| 7 | There is no box select, no group, lock or hide, and no align or distribute. Selecting many pieces means Shift-clicking each one. | Open |
| 8 | Rotate and Scale have hidden modes: tap Ctrl cycles the axis. Ctrl is also "fly faster" and Ctrl+click "same kind", so taps get lost or fire by accident. | Open: a visible axis switch in the panel, or X/Y/Z held like in Move. |
| 9 | Scaling with the wheel goes in 10% steps on all sides. Exact sizes only go through the properties panel, which needs Alt to use. | Open |
| 10 | Duplicate (Ctrl+D) puts the copy 1 m off diagonally instead of "in hand" to place. | Open: duplicate into the hand, like middle click. |

## Tool switching and keys

| # | Problem | Status |
|---|---|---|
| 11 | The toolbelt (Q) ran the hovered item when Q was released. A slightly moved mouse switched tools, duplicated or toggled Snap by accident. | **Fixed:** a click picks. Letting go of Q, right click or Esc cancel, and a quick tap keeps the ring open. |
| 12 | G was a second toolbelt key, and the key list had 15+ lines that covered the top right. | **Fixed:** G removed. The list shows the tool's keys first, then four lines for the rest. |
| 13 | Right click means "select" in some tools and "stop placing" or "remove dirt or water" in others. Middle click means "take prefab", "copy material" or "take water depth". | Open: one meaning per button. |
| 14 | The mouse is captured for flying, so every panel (properties, map settings, needs bar) needs Alt held to click. | Open: free the mouse while a panel is hovered, or show a cursor toggle on screen. |
| 15 | The key list and the properties panel overlap the NEEDS bar at the top on 1600 px wide windows. | Open |

## Dirt

| # | Problem | Status |
|---|---|---|
| 16 | Three dirt tools (area, sphere, column) hide under Tab > Dirt, and the wheel means something different in each. | Open |
| 17 | Dirt and water only work inside the red border. You find out on the click (status text), not while aiming. | Open: tint the crosshair outside the border. |
| 18 | The game removes all dirt above a dug spot. Overhangs and tall shapes behave unlike the editor's view, and nothing warns about it. | Open |

## Water

| # | Problem | Status |
|---|---|---|
| 19 | Standing water has two gestures on one button: a click fills a room, a sweep makes a box. The box corner "5 m ahead" is hard to predict on hills. | Open |
| 20 | The game throws water spikes for reasons the editor cannot show. The causes are deep water next to walls, water landing on pieces, terrain differences and sources pouring down a hill. The editor only warns above the volume limit, and the dry margin at walls is invisible. | Open: draw the dry margin in the preview and warn about deep water within 2 m of walls. |
| 21 | Water source settings are raw game numbers: Mode 0/1/2, an Intensity that changes meaning with the mode, and a Volume nobody understands. | Open: presets ("pour", "hold level", "drain") instead of the raw numbers. |
| 22 | Drains (sink, grate) take water from the whole column, not only at their height. Nothing says so. | Open |

## Testing a map

| # | Problem | Status |
|---|---|---|
| 23 | Testing in game means the shared test slot, a game restart and a long load. The loop from a change to seeing the water is several minutes. | Open |
| 24 | Finish level is a multi-step dialog, and its warnings (thin walls, water volume, unknown objects) only show there. | Open: show the warnings live in the needs bar. |
| 25 | Many game assets have estimated sizes (barns, box pile, fridge and more), so they may not line up with walls in game. | Open: measure in game. |

## Prefabs and speed

| # | Problem | Status |
|---|---|---|
| 26 | Clogged drains and barns were missing. | **Fixed:** "Clogged drain" (the game's mud drain) is in Water. A new Farm group has Barn 1 to 6, the Barn 6 roof, the windmill and three water tanks. Vehicles are their own Advanced group. Not checked in game yet. |
| 27 | The standing water tool stalled 100-150 ms whenever the aim moved to a new spot (the click preview raycast every column). | **Fixed:** box test instead of raycasts; no frame over 33 ms on bigDam 2x. |
| 28 | Prefab icons were plain boxes for most game objects (tools, vehicles, barns), and the three water sources looked the same. | **Fixed:** drawn pictures per object; clearer hotbar labels. |
| 29 | Water could not be removed: aimed at from a low angle, the editor looked for water where the aim hit the ground behind it (past the water's edge). The delete tool also took the pool floor under the water instead of the water. | **Fixed:** the aim finds the water where it crosses the surface; water in front of an object goes first. `--test-delete` |
| 30 | Delete "worked 1 in 10 times". Not reproduced: in the test every click and every Del press deletes one object. Likely part of it: zoop left a twin wall beside the last one and a wall stacked on it, so a deleted piece had a look-alike behind it. | **Changed:** while the mouse is captured, clicks go to the tools before any panel can take them. Zoop below. Not tried by hand yet. |
| 31 | Zoop was jumpy: the row length came from where the aim met the ground, which moves metres for a slightly higher aim at low angles; another axis (often upwards) took over on a 16 px difference. | **Fixed:** across the view the length follows the row's line; an axis switch needs a 1.6-piece pull and 48 px; stacking upwards starts at 1.4 pieces; the length changes only 0.25 pieces past a step. |
| 32 | With Move, a click on the middle of a selected object grabbed a Move arrow, so the object slid along one axis. With Rotate and Scale, the wheel turned the selected object, not the one aimed at. | **Fixed:** arrows are picked on their outer part; the aimed object wins over the selection. |
| 33 | Barns were boxes of a guessed size and sank 2-3.6 m into the ground in game. | **Fixed:** sizes and pivots measured from all parts of the game's barns. |
| 34 | Hint areas show "example hint" in game. | **Game limit:** DrainSim does not load custom hint text (checked in game). Icon crossed out, note in the panel. |
| 35 | Holding Q, moving onto a tool and letting go did nothing, so the held wall stayed and the next click placed a wall instead of deleting (since item 11, only a click picked). | **Fixed:** the ring is open while Q is held; a cursor points, letting go of Q (or a click) picks what it points at; a no-choice circle in the middle (letting go there changes nothing); Q waits while a mouse button is held; no tap mode. |
| 36 | A grabbed wall went straight into the ground while moving. | **Fixed:** it keeps its height; the grabbed point stays under the crosshair. |
| 37 | Rotate: the blue and green rings overlapped at their edges, hard to pick one. | **Fixed:** the rings have different sizes; the active ring wins where they cross on screen. |
| 38 | Scale: the green handle often pointed away from the player. | **Fixed:** red and green handles sit on the side facing the camera. |
| 39 | Paint: on a floating wall the highlight was never removed. | **Fixed** (it was the previous tool's selection glow; see below). |
| 40 | Dirt area: the corner jumped far away or stuck when aiming at the sky. | **Fixed:** the corner follows the cursor at most 5 m ahead, like the water box. |
| 41 | Snap was a toolbelt slot. | **Changed:** G toggles Snap; the slot is gone. |
| 42 | Move: looking up did not lift a grabbed object; arrows with Snap moved props in 0.5 m steps from an off-grid start. | **Fixed:** looking up lifts it, looking down slides it on the floor; the wheel pushes / pulls; arrows land props on the grid. |
| 43 | Rotate: big rings around the middle were hard to tell apart. | **Changed:** axis lines like Move, each with a small ring at its end. |
| 44 | Scale: handle directions depended on the object's turn. | **Changed:** blue up, red to the right, green towards the player. |
| 45 | Paint: the previous tool's highlight stayed and hid the paint. | **Fixed:** picking a tool clears the selection and hover glow. |
| 46 | Dirt area: could not be raised while sweeping. | **Fixed:** flying up while sweeping raises it to the corner's height. |
| 47 | Duplicate put the copy in the hand (snapped to the ground like placing). | **Changed:** the copy appears on the original and moves like with Move. |
| 48 | Scale: the white "all sides" cube in the middle was hard to find. | **Fixed:** a white arm between the three with an arrow head, used like the coloured handles. |
| 49 | Move / Rotate: an axis pointing away from the player was hidden behind the object. | **Fixed:** every axis is drawn on the end facing the player. |
| 50 | Rotate / Scale: the gizmo moved when the object turned (it sat on the box centre). | **Fixed:** it sits on the box middle like Move's and holds still while a ring or handle is dragged. |
| 51 | Duplicate: the copy started to the right. | **Changed:** it starts on the player's side of the original. |
| 52 | Gizmo arrows flipped with the view and the gizmo moved off the centre while dragging. | **Fixed:** one arrow per axis, always red right / green towards you / blue up (walking sideways flips nothing); the gizmo always on the object's centre. |
| 53 | Dirt modes (area, ball, columns) were three entries under Tab > Dirt. | **Changed:** a strip like the paint gun (Area / Sphere / Block); the wheel switches; the sphere is a paint brush, + / - set its size; the block rises with the sweep. |
| 54 | Scale could only grow both sides. | **Added:** Shift + drag stretches one side (the opposite side stays); Snap rounds on release. |
| 55 | The gizmo was hard to see on a selected (glowing) object. | **Fixed:** softer selection glow, outlined gizmo lines. |
