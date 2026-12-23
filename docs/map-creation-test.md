# Map creation test: "Flooded workshop"

> Keys changed on 2026-12-23 (UX round 3): right click = one step back (it no longer selects or removes), Del removes dirt and
> water, Ctrl+click adds to the selection, double click = all of the same kind, wheel = size / height / depth, R = type.
> The current keys are in the editor (F1) and in `ui-spec.md`; the steps below still name the old ones.

A full run through the editor. You rebuild a small map by hand, one tool at a time. Each step first says what the tool does
and which keys it uses, then what to build. Write anything that bothered you or needs fixing in the **Notes** line of the
step (or under "Overall" at the end). Exact values don't matter much; close is fine.

**Reference:** the finished map is the project **Flooded workshop (reference)** under **Edit level**. You can open it to
look around, but don't change it (it is only a reference). To rebuild it from scratch:

```bash
tools/Godot_v4.7.2-stable_mono_linux_x86_64/Godot_v4.7.2-stable_mono_linux.x86_64 --path godot -- --open ~/Documents/DrainSimMapEditor/projects/flooded_workshop_reference --build-practice
```

![Overview from behind the start](images/map-test/overview.png)

## The map

A small concrete workshop is flooded with 50 cm of water. The player starts 25 m west of it, with the van beside them.
Their goal is to pump the room dry. A leak in the east wall and a water source that switches on after 30 s add more water.
The generator stands dry on a platform inside. Around the workshop: a dirt mound, three dirt balls, a dirt column wall,
cones, lights, a car and a tree. The weather is rain.

**Directions.** The player start always faces **+X** in game, so "forward" from the start is +X (east). +Y is to the
left of that view (north). The **Properties panel** shows positions in metres. In this guide a position is written as
**(X, Y)**, measured from the middle of the map. Ignore Z: objects are placed on the ground.

![Top view (up = +X, right = +Y)](images/map-test/top.png)

| What | Where (X, Y) in m | Size / settings |
|---|---|---|
| Player start | (-25, 0) | |
| Truck spawn | (-25, -16) | keep its orange square free |
| Workshop walls, cement | West wall X = 0, east X = 10; north Y = 6, south Y = -6 | 3 m high, **0.6 m thick** |
| Doorway | West wall, Y -1 to +1 | 2 m wide, lintel 0.5 m high with its bottom at 2.5 m |
| Water blocker | Doorway (0, 0) | 2.4 x 1 x 3 m, across the doorway |
| Standing water | Inside the workshop | 50 cm deep |
| Platform (Block, grey) | (8, 4) | 3 x 3 x 1 m |
| Ramp (metal) | (4.6, 4) | default 4 m ramp at 15°, high end on the platform |
| Generator | On the platform, (8, 4) | |
| Pallet stack | (2, -4) | turned 90° |
| Leak (broken pipe) | Inside of the east wall, Y = -2 | 1.5 m above the ground |
| Water source | (3, 2), 3.5 m above the ground | DelayAtStart 30, Duration 40 |
| Goal area | (5, 0) | 8 x 10 x 2 m |
| Flood zone | (5, 0) | 10 x 12 m |
| Hint area | (-2.5, 0), in front of the door | 3 x 3 x 2.5 m, text: "Pump the workshop dry. The generator waits on the platform." |
| Pump | (-4, -4) | |
| Drain grate | (-6, 5) | |
| Player blocker | A line at X = -35, Y -20 to +20 | 3 m high (behind the start) |
| Dirt mound | X -18 to -10, Y 9 to 15 | two dirt areas stacked: the second one smaller (X -16.5 to -11.5, Y 10.5 to 13.5) |
| Dirt brush dabs | (-20, -7), (-17, -7), (-14, -7) | default size (1.8 m) |
| Dirt column wall | X -10 to +10, at Y -12 | 1.5 m high, about 1 m thick |
| Traffic cones | Y = -15, X = -8, -4, 0, 4, 8 | 4 m apart |
| Road closed sign | (-13, -15) | turned 90° |
| Lamp post | (-7, -8) | |
| Construction light | (-15, -2) | |
| Car | (18, -19) | |
| Tree | (20, 15) | |
| Bushes | (15, 9) and (17, 6.5) | |
| Weather | Rain | |

---

## Step 0: Create the level

**Screen: Create level.** On the start screen press **Create level**. Fill in a title, pick a **base world** (the
landscape around the dirt square) and a weather, then press **Create and open**. Under **Ground**, two cards choose
the normal **Dirt ground** or **Superflat** (no dirt layer). Keep Dirt ground for this map. (**Edit level** on the start screen opens the level browser, which is
where the reference is.)

**Do:** title **Flooded workshop**, ground **Dirt ground**, base world **Blank**, any weather (you set Rain later in Step 11).
Press Create and open.

**Notes:**
-

## Step 1: Camera and screen

**Tool: fly camera.** It is always on.

| Key | Does |
|---|---|
| Mouse | look around (the crosshair in the middle is where tools aim) |
| W A S D | move |
| Space / Shift (or E / C) | fly up / down. W and S stay level; "Fly where you look" in Settings changes that |
| Ctrl | fly faster |
| F (or double Space) | switch to walking with gravity (Space jumps, Shift runs); F again flies |
| Alt (hold) | free mouse cursor, for clicking panels and buttons |
| H | hide / show the key list on the right |
| Esc | menu (save, test in game, finish level, map settings) |
| Ctrl+S | save |
| Ctrl+Z / Ctrl+Y | undo / redo (also the Undo / Redo buttons top left) |
| F11 | fullscreen on / off |

The panel at the top left shows a **Flying / Walking** badge, the **Map settings** button (hold Alt and click it), the
current tool with its icon, a short hint, undo / redo, **Clear dirt**, and the save state. **Finish level** and **Test in
game** are in the Esc menu. The **Needs** bar at the top shows the three things every level needs (player start, truck spawn,
goal area): orange when missing (hold Alt and click to take one in hand), ticked when placed (click flies there; a light
beam marks them in the view). If you Alt+Tab away, the camera stops; click into the view to go on. Flying down to the
ground lands you and switches to walking.

**Do:** fly to the middle of the map and back. Try walking (F), then fly again and watch the badge. Alt+Tab out and
back in. Hold Alt and hover the buttons.

**Notes:**
-

## Step 2: Prefab menu and hotbar

**Tool: prefab menu (Tab).** It shows everything you can place as a grid of tiles, in groups: Build, Dirt, Water,
Start & goal, Hand tools, Pumps & power, Helpers and the scenery groups. **Advanced** (top right) also shows the rare variants. The search box searches
all prefabs. The bar at the bottom describes the tile under the mouse. The material list (only in Build) sets the material
for new building pieces; their icons change colour with it.
- **Click** a prefab to hold it (the Place tool).
- **Hover a prefab and press 1 to 9** to put it in that hotbar slot.
- **Tab** or **Esc** closes the menu.

**Hotbar (1 to 9).** Bottom of the screen. Press a number to hold that prefab. It starts with Wall, Floor, Block,
Ramp, Pillar, Stairs, Dirt, Player start and Truck.

**Do:** open the menu, look through the groups, switch Advanced on and off, search for "cone". Put **Traffic cone** on 5 and
**Standing water** on 6.

**Notes:**
-

## Step 3: Place tool, Snap and the spawns

**Tool: Place** (holding a prefab). A see-through copy follows the crosshair.

| Key | Does |
|---|---|
| Left click | place it |
| Wheel | turn it (1° steps, 5° with Snap) |
| Ramp only: wheel / Z + wheel | tilt / turn |
| Right click | stop placing (back to Select) |
| Middle click on an object | hold a copy of that object (same size, material and settings) |

**Toolbelt (Q).** A ring of tools appears. Move the mouse toward one and click it (releasing Q alone picks nothing). It has
Select, Move, Rotate, Scale, **Paint**, Dirt, Duplicate, Delete and **Snap**. Snap lines building pieces up with the edges
of other pieces, puts objects on a 0.5 m grid and turns them in
5° steps.

**Do:** check Snap in the key list (top right, "SNAP ON"). Turn it off and on again with the toolbelt and
leave it on. From Start & goal, place the **Player start** at (-25, 0) and the **Truck spawn**
at (-25, -16).

**Notes:**
-

## Step 4: Walls, Properties panel and middle click

**Properties panel.** Select an object to open it: right click it, or use the Select tool. **Hold Alt** to use the
panel with the mouse. It has:
- Position (m), Turn (yaw / pitch / roll) and Size (m), all as number fields, for exact values
- the material (shown only; the **Paint** tool changes it)
- "Water flows around it"
- Game settings for game objects (water source, goal...)
- Hint text for hint areas, Name for goal areas

**Tool: Select.** Left click selects an object, Shift + click adds more, Ctrl + click selects every object of the same kind
(same prefab, size and material). Right click selects in every tool.

**Do:**
**Tool: Paint** (toolbelt). A strip of materials appears above the hotbar. The **wheel** picks one, **left click**
paints the building piece you aim at (or the whole selection), **middle click** on a piece copies its material. New
building pieces take the painted material too.

1. Place one **Wall**. Select it and, with Alt held, set its size to **5 x 0.6 x 3**. Put it at (0, -3.5), turned 90°.
   This is the left part of the west wall. Paint it **Cement** with the Paint tool.
2. **Middle click** that wall to hold a copy. Place the right part at (0, 3.5).
3. Build the north (Y = 6), east (X = 10) and south (Y = -6) walls the same way. They are 10 or 12 m long, so set
   their length in the panel. Use the wheel while placing to turn them.

**Notes:**
-

## Step 5: Move, Scale, Duplicate: the lintel

**Handles.** With Move, Rotate or Scale, the selected object shows handles: red = X, green = Y, blue = Z. Aim at
one (it turns yellow), **hold left and drag**. With Snap on, moves go in 0.5 m steps and turns in 5° steps.

**Tool: Move.** Drag an **arrow** to move along it. Or aim at an object, **hold left** and look where it should go.

| Key | Does |
|---|---|
| Wheel while dragging | raise / lower |
| X or Y (hold) | move only along X or Y |
| Z (hold) | move only up / down |

**Tool: Scale.** Drag a **handle** (the cube ends) to change one side; the white centre cube changes all sides. Or aim
at an object (or select some) and scroll: bigger / smaller. **Tap Ctrl** to choose the axis the wheel uses: all sides
→ X → Y → Z. The top panel and the key list show it, and the handles of the other axes fade.

**Duplicate: Ctrl+D** (or the toolbelt). It copies the selection, or the object you aim at, 1 m to the side. It then
switches to Move.

**Delete: Del** removes the selection, or the object you aim at. The toolbelt's **Delete** is a tool: it removes only
what you left click (the object glows when aimed at).

**Do:** duplicate one wall part. With the Scale handles (or Ctrl to pick the axis, then the wheel) make it 2 m long and
0.5 m high. Then drag its blue **Move** arrow up so it sits 2.5 m above the ground, and its arrows to put it in the
doorway. Place one
extra block and delete it with Del. Try Ctrl+Z / Ctrl+Y.

**Notes:**
-

## Step 6: Platform, ramp and Rotate

**Tool: Rotate.** Drag a **ring**: blue turns (yaw), green tilts (pitch), red rolls. Or aim at an object (or select
some) and scroll; **tap Ctrl** to switch the wheel between yaw, pitch and roll.

**Snapping building pieces.** With Snap on, a wall, floor, block or ramp you hold lines up with the edge of the piece
under the crosshair: a ramp continues a ramp, meets the edge of a platform, a wall continues a wall. A wall turned 90°
and aimed at another wall's end makes a clean corner (no gap). The yellow line shows where they meet.
**Zoop:** hold left while placing a building piece and pull. A row of copies follows (up to 20), end to end; ramps
climb. Let go to place them all.

**Do:**
1. **Block** (hotbar 3): place it at (8, 4), size **3 x 3 x 1**, paint it **Grey**.
2. **Ramp** (Build): aim at the platform's west top edge so the ramp snaps to it, running down toward the door. While
   placing, the wheel tilts it and **Z + wheel** turns it. Paint it **Metal**.
3. Somewhere outside, try zoop: hold left with a ramp and pull to place a rising row of 3 or 4. Then delete them.
4. From Pumps & power, place the **Generator** on top of the platform. Turn it 180° with the Rotate tool.
5. From Street & site, place a **Pallet stack** at (2, -4), turned 90°.

![The platform and ramp](images/map-test/ramp.png)

**Notes:**
-

## Step 7: Water

**Tool: Standing water** (Water group).
- **Click** inside a room or basin: it fills up to the depth, stopped by walls and other pieces with "Water flows
  around it" (and water blockers). If the water could run out (a gap, no walls), it says so and adds nothing.
- **Hold left and sweep** a rectangle: water over that rectangle, as before.
- While you aim, a **blue preview** shows what a click would fill; a red X means the water would run out there.
  A picture card above the hotbar shows the three ways to use the tool.
- The **wheel** sets the depth in 10 cm steps (default 50 cm). **Right click** (or Del) on water removes it,
  **middle click** on water takes its depth.

**Water objects:**
- **Water blocker** (Helpers): an invisible wall for water only. The player walks through it.
- **Leak (broken pipe)**: sticks to the surface you aim at. The player fixes it with the wrench.
- **Water source**: hangs in the air and pours water. In the Properties panel, **DelayAtStart** (seconds before it
  starts) and **Duration** (seconds it runs, -1 = forever).
- **Drain grate**: water that reaches it runs away.

**Do:**
1. Put a **Water blocker** across the doorway: 2.4 m wide, 1 m thick, 3 m high.
2. Take **Standing water** (hotbar 6) and **click** inside the workshop, 50 cm deep. (The water blocker from 1
   closes the doorway.)
3. Stick a **Leak** on the inside of the east wall, about 1.5 m up, at Y = -2.
4. Hang a **Water source** at (3, 2), about 3.5 m up. Set **DelayAtStart 30** and **Duration 40**.
5. Place a **Drain grate** at (-6, 5).

![Inside the workshop](images/map-test/inside.png)

**Notes:**
-

## Step 8: Dirt

**Tool: Dirt area** (toolbelt "Dirt", or the Dirt group). **Hold left and sweep** a rectangle over the ground. It adds
50 cm of dirt on top of what is already there, so a second sweep over the first makes a step.

**Tool: Dirt brush** (Dirt group). **Left click** places a ball of dirt. The **wheel** changes its size.

**Tool: Dirt column** (Dirt group). **Hold left and sweep**: a quick-to-dig wall, where one dig removes a whole column.
The **wheel** sets the height in 0.5 m steps (default 2 m).

**Removing dirt:** right click on dirt (in the dirt tools), or the **Delete** tool, removes the dirt area or ball you
aim at. **Clear dirt** (top left panel) removes all dirt. Ctrl+Z brings it back.

**Do:**
1. Sweep a dirt area from (-18, 9) to (-10, 15), then a smaller one on top of it (X -16.5 to -11.5, Y 10.5 to 13.5).
2. Place three **dirt brush dabs** at the default size, at (-20, -7), (-17, -7) and (-14, -7).
3. Sweep a **dirt column** wall, **1.5 m** high and about 1 m thick, from (-10, -12) to (10, -12).
4. Press **Clear dirt**, then Ctrl+Z.

**Notes:**
-

## Step 9: Goal and helpers

Helpers are invisible in the game. In the editor they are see-through boxes with a round sign. A sign that is crossed
out means the helper blocks something. Select one to read its description in the Properties panel.

**Do:**
1. **Goal area** (Start & goal): over the inside of the workshop, size **8 x 10 x 2** (Size row, or the Scale handles).
   Give it the **Name** *Workshop*. Its yellow plane shows the target water depth: drag the handle on the middle
   pillar (or type TargetHeight); leave it at 5 cm.
2. **Flood zone** (Helpers): over the whole workshop, 10 x 12 m. It marks the flooded area on the player's tablet.
3. **Hint area** (Helpers): in front of the door at (-2.5, 0), 3 x 3 x 2.5 m. Under **Hint text** type: *Pump the
   workshop dry. The generator waits on the platform.*
4. **Player blocker** (Helpers): a 40 m line behind the start at X = -35, 3 m high. Stretch it with Scale + X or the
   panel.

**Notes:**
-

## Step 10: Gameplay items and decoration

**Do:**
1. **Pump** at (-4, -4).
2. **Traffic cones** (hotbar 5): place one at (-8, -15), then **Ctrl+D** and move the copies to X = -4, 0, 4 and 8.
   Ctrl + click one cone to select all five and move them together a little, then back.
3. **Road closed sign** at (-13, -15), turned 90°.
4. **Lamp post** at (-7, -8), **Construction light** at (-15, -2).
5. **Car** at (18, -19), **Tree** at (20, 15), two **Bushes** at (15, 9) and (17, 6.5).

**Notes:**
-

## Step 11: Weather, save, compare

**Esc menu:** Resume, Save, Test in game, Quick export to the level editor, **Finish level**, **Map settings**, Save and
exit. **Map settings** (also the button in the top panel) holds the title, description, weather and ground.

**Do:**
1. Hold Alt, click **Map settings** in the top panel and set the weather to **Rain**. Save (Ctrl+S).
2. Compare with the reference: Esc, **Save and exit to menu**, open **Flooded workshop (reference)** and look around.
   Then go back to your map.

**Notes:**
-

## Step 12: Play it

**Test in game** (Esc menu): writes the level into DrainSim's test slot and starts it with the van and all tools.
**Finish level** (Esc menu): the steps for publishing (description, photo, export, Workshop).

**Do:** Esc, **Test in game**. In the game, check:
- The workshop holds its water, and the doorway lets you in.
- The hint appears at the door.
- The water source starts after about 30 s.
- The leak sprays, and the wrench fixes it.
- The generator on the platform stays dry.
- The dirt mound, the brush dirt and the column wall can be dug.
- The goal completes once the room is pumped dry.

Then open **Finish level** and go through it once. You don't need to publish.

**Notes:**
-

---

## Overall

What bothered you most? What was missing? What took too long?

-

Severity hint: **[block]** can't continue, **[bug]** wrong result, **[ux]** works but awkward, **[idea]** nice to have.
