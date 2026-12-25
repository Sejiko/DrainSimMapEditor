# UX round 5: 55 issues, the bugs are fixed

24 December 2026. Ten testers (AI, Sonnet) used the editor with real mouse and key input, one area each: start and level list, settings, placing, moving, dirt, water and goals, menus, tutorial, saving and publishing, and building with the AI tools.

Each finding was checked against the code or its picture before it went in here, and doubles were joined. The brush dirt ring, the lost number, the water source and tutorial step 27 were also tried a second time. **State (24 December 2026, evening): every plain bug is fixed.** What would add a key, a function or a new way of building was left alone; it is under "Your decision" at the end.

## Fix first (8)

You can lose work here, or the level does not come out as you built it.

### 1. Export replaces another scene without asking

If DrainSim already has a scene with your level's name that this level did not write (an own old map, or one from another level), Esc > Publish > Export overwrites it with one click. The only sign is a yellow line in the checks. (The editor does keep a copy of the old files in its data folder, export_backups; the testers did not know.) The preview export does ask.

**Fix:** Ask "Replace scene?" here too.

**Fixed.**

### 2. A ring of brush dirt does not hold water

Paint a closed ring 2 m high with the dirt brush (or use blobs), then try to fill it with Pool: "No basin here". The Water tool does not see brush and blob dirt at all, although the exported level has it. Dirt from Area, Fill and Block works.

**Fix:** Let the Water tool count brush and blob dirt as ground.

**Fixed.**

### 3. A typed number gets lost in the E window

Type a new height, then click beside the window instead of pressing Enter: the window closes and the old value stays. Closing with the X keeps the new value.

**Fix:** Take over the typed number before the window closes.

**Fixed.**

### 4. Scaling one wall with the wheel lifts it off the floor and makes it thin

After 10 steps smaller, the wall hangs 0.92 m over the ground and is 0.23 m thick instead of 0.60 m. Walls that thin leak in the game. Scaling several walls together keeps their thickness, and the E window keeps the foot on the floor.

**Fix:** Keep the underside where it is, and keep the thickness unless you scale only that side.

**Fixed.**

### 5. A deleted pool can come back

Click a pool, aim at its water, press Del. The water goes, but its yellow tab stays. Drag the tab and the water is back.

**Fix:** Let go of the pool when it is deleted.

**Fixed.**

### 6. Switching the ground to Superflat leaves everything floating

Walls, start and truck stay 14 cm above the new ground. The message only mentions water, Publish says nothing, and Ctrl+Z does not take it back.

**Fix:** Move everything that stood on the ground down with it.

**Fixed.**

### 7. Water stays when its walls are gone, and Publish says all is fine

Fill a room, then delete one wall: the water stands there as a free block. The chips stay green and the checks do not mention it.

**Fix:** Check at publish time whether each pool is still closed.

**Fixed.**

### 8. The truck can stand 2.5 m under water without a warning

The Truck chip turns green and Publish finds nothing wrong. The AI tools already warn about this.

**Fix:** Use the same check in Publish.

**Fixed.**

## Costs time or misleads (24)

### 9. The turn you gave a wall is ignored near other walls

Turn a wall by 90° and aim at the top of another wall: it lies parallel again. Turn it by 45° and aim at a wall's side: it stands straight. The text still says "Turned 270°" or "Turned 315°". Only holding Alt helps.

**Fix:** Keep a turn made by hand, and show the turn the piece really has.

**Fixed.**

### 10. Ctrl+Z does nothing while the E window is open

You change a value, press Ctrl+Z, and nothing happens. It works again once the window is closed.

**Fix:** Pass Ctrl+Z and Ctrl+Y on to the editor.

**Fixed.**

### 11. Number fields accept impossible values

A wall can be moved to 5,000 m, made 100,000 m high, and a goal can get a target of -50 cm.

**Fix:** Give every field sensible limits.

**Fixed.**

### 12. E on empty ground opens a piece you cannot see

If a wall behind you is still selected, E on empty ground opens that wall's settings, with a Delete button.

**Fix:** Only use the selection when it is in view.

**Fixed.**

### 13. Nobody tells you why the Water chip is yellow

It means that no goal touches the water. That text is only a tooltip, and you cannot point at it while flying. With two goals, one of them dry, both chips are green.

**Fix:** Write the reason under the chips and check every goal.

**Fixed.**

### 14. A pool in a room with a window is refused

At 2.5 m it says "gap of 0.75 m, close it". At 0.8 m the same room fills fine. Nothing says that a lower depth would work.

**Fix:** Fill up to the window sill, as it already does at a low wall.

**Partly fixed:** the message now says how deep the room holds ("Up to 0.9 m deep it holds: turn the wheel down"). One click fills up to the sill since 2026-12-25 (decision A); the game does let water over the sill of "Wall with window" (tested 2026-12-24).

### 15. Settings of Flood inflow and others use unclear words

Flood inflow shows "Intensity 150"; it is really the water level in cm. Its help text speaks of a field "Level" that does not exist. Dam breach and Wall also name things that are called something else on screen.

**Fix:** Call it "Water level (cm)" and correct the texts.

**Fixed.**

### 16. The picture in Publish is not the one that gets uploaded

Without an own picture, the window shows the view from the last save, but the level gets the view you have right now, for example mostly sky.

**Fix:** Show the current view there.

**Fixed.**

### 17. Rename level also saves the level

After renaming, "Exit without saving" keeps your unsaved changes, although it promises to throw them away.

**Fix:** Say so in the rename window, or save only the name.

**Fixed:** the rename window says that it also saves the level.

### 18. Importing your own exported level loses details

Title, description, locked and hidden pieces and the badge switch are not brought back, and the report does not say so. Pieces, water, goal and weather are fine.

**Fix:** Store these in the editor's own file beside the scene.

**Fixed.**

### 19. Dirt Fill does not show where the gap is

It only says "Not walled in". The Water tool marks the same gap red and gives its width.

**Fix:** Use the same red mark for dirt.

**Fixed.**

### 20. B (level top) does nothing while the dirt tool is in hand

You must put the tool away first. There is no message.

**Fix:** Allow B right after drawing dirt.

**Built on 2026-12-24** (decision B).

### 21. The height label covers the tool's message

With dirt selected, "0.50 m high" lies on top of "Not walled in" or the brush size.

**Fix:** Hide the label while the tool shows a message.

**Fixed.**

### 22. No size while scaling with the wheel, no distance while carrying

You have to open E to see the size. Several walls only show percent.

**Fix:** Show width x depth x height, and the metres moved.

**Fixed.**

### 23. Double click says that nothing touches the wall

In a room with 4.8 m and 3.6 m walls, a double click selects one wall and says "no piece of its kind touches it". It only counts walls of exactly the same size.

**Fix:** Also take walls of other sizes, or say "same size".

**Partly fixed:** the message now says "of the same kind, size and material". Since 2026-12-25 it takes every size of the same kind and material (decision C).

### 24. Big interface sizes do nothing

In a 1600x900 window, 150 % and 300 % look the same, because the window has no room for more. The page still says 300 %.

**Fix:** Say so next to the setting: "shows 114 % in this window".

**Fixed.**

### 25. A folder with levels cannot be renamed or removed

Rename does not exist, and Remove only appears when the folder is empty.

**Fix:** Right click on a folder: Rename, Remove (levels stay).

**Built on 2026-12-24** (decision D).

### 26. Two levels can have the same name

Renaming and importing accept a name that is already used. In the list you cannot tell them apart.

**Fix:** Add a 2 to the name.

**Fixed.**

### 27. Esc does not work the same everywhere

It does nothing in the level list and on the Create level page. In the 3D world view and on the Paks page only the second Esc works. Settings close with the first.

**Fix:** One Esc = one page back, everywhere.

**Partly fixed:** the 3D view and the Paks page close with the first Esc. Leaving the level list and the Create level page with Esc: **built on 2026-12-24** (decision E).

### 28. E on a water source only works at the top

The blue stream and the ring on the floor do not react: E says "Aim at an object". Only the pale box 3 m up does. Tutorial step 28 asks you to do exactly this.

**Fix:** Make the whole stream clickable.

**Fixed.**

### 29. Tutorial step 27 cannot be done as written

It says: click a dirt area, press B. In the tutorial level that dirt is under water, so the click takes the water and B does nothing, without a message. It works after pressing V, which the card does not say.

**Fix:** Add V to the card, or let B say what is missing.

**Fixed:** the card says to press V first when water stands over the dirt.

### 30. "Offer the tutorial again" does nothing

This switch in Settings > DrainSim and help has no effect: the question it should bring back no longer exists.

**Fix:** Remove the switch.

**Fixed.**

### 31. The tutorial cannot be continued after stopping

Esc > Tutorial starts at step 1 in a new level. The last card promises a list of all steps there, but the list only exists while the tutorial runs.

**Fix:** Show the list always, with "Start at this step".

**Built on 2026-12-24** (decision F).

### 32. The full key list and the tutorial card cover the hotbar

In a 1280x720 window, slots 6 to 9 are hidden. In a smaller one the card runs off the screen.

**Fix:** Fold the card away while the full list is open.

**Fixed.**

## Small things (16)

### 33. Start speed above top speed changes the top speed

Top speed 10 and start speed 30 become 30 and 30 after saving, without a word.

**Fix:** Move the other slider along while dragging.

**Fixed.**

### 34. "Grid dots in every tool" does nothing to the open level

It only counts for the next level you open. F3 calls the dots "Grid spikes".

**Fix:** Switch them at once, and use one name.

**Fixed.**

### 35. Key hints beside the crosshair cover the snap word

"beside" is cut off when the hints are set to "Beside the crosshair".

**Fix:** Move the hints further right.

**Fixed.**

### 36. The test slot field accepts any text

"my slot" is saved without a warning. The F5 help also names a settings page that is now called "DrainSim and help".

**Fix:** Mark wrong entries, and correct the name.

**Fixed.**

### 37. Right click is missing in the key list for walls

It cancels a row and puts the wall away, but the list does not say so. The row is called "Zoop", a word nobody knows.

**Fix:** Add the line and write "Row: 4 pieces".

**Fixed.**

### 38. The turn display is confusing

A room turned by 45° shows "+15°" (only the last step), a wall turned by 30° shows "Turned 210°".

**Fix:** Show the whole turn since you started.

**Fixed.**

### 39. "Move and let go to drop" stays after dropping a copy

It looks as if you were still holding something.

**Fix:** Replace it with "Copied 4 pieces".

**Fixed.**

### 40. The white scale arrow lies on the red one

From many angles only the end of the red arrow can be grabbed.

**Fix:** Point the white one away from the others.

**Fixed.**

### 41. The Move button in "Move to folder" does nothing

Clicking a folder already moves the level. The button only works for a new name, otherwise it just closes the window.

**Fix:** Grey it out until a name is typed.

**Fixed.**

### 42. Very long level names end in a system error

Rename has no limit; Create level stops at 60 letters.

**Fix:** Same limit in both.

**Fixed.**

### 43. Export and import messages use developer words

For example "1 dirt areas, 0 blobs (928 columns), base world 0".

**Fix:** Say the level's name and what to do next.

**Fixed.**

### 44. Photo mode shows things that are not in the photo

Goal box, light beams and water sources are in view, but the finished picture does not have them.

**Fix:** Hide them while taking a picture.

**Fixed.**

### 45. Tab search does not know some German words

Pumpen, Lampen, Wände, Schlauch and Hinweis find nothing; Pumpe, Lampe and Wand do.

**Fix:** Add plurals and the missing words.

**Fixed.**

### 46. The last groups in the Tab menu are hidden

Furniture, Nature, Vehicles, Farm and "Models from paks" only show after scrolling.

**Fix:** Make the buttons lower so that all fit.

**Fixed.**

### 47. The red border is hard to see

It is pale pink in front of a pink sky.

**Fix:** Draw a solid red line on the ground.

**Fixed.**

### 48. The tutorial leaves a broken basin

Steps 17 and 18 have you move basin walls. If you do not put them back, a wall hangs 1.65 m too high at the end, and the last card still says the level is built.

**Fix:** Add "then Ctrl+Z" to these cards.

**Fixed.**

## AI tools (MCP server) (7)

Only matters when an AI builds a level.

### 49. A door put into a finished wall stays blocked

The old wall stays inside the doorway. The answer and check_level do not mention it, and the picture looks almost open.

**Fix:** Cut the wall under a door or window.

**Partly fixed:** the answer and check_level name the blocked door and the wall in it. Cutting the wall by itself: V2 (decision G).

### 50. Piece numbers change between sessions

The same barn was o31 and later o1. An old number can hit another piece.

**Fix:** Save the numbers with the level.

**Fixed.**

### 51. check_level does not see big pieces inside each other

A barn standing through a house counts as fine.

**Fix:** Warn when big pieces overlap deeply.

**Fixed:** check_level lists what a building or vehicle stands through. It goes by their boxes, so things meant to stand inside a barn are listed too.

### 52. Wrong entries are accepted without a word

"rotation" instead of "yaw" is ignored, a bush at x = 500 and 1,000 copies are accepted.

**Fix:** Refuse unknown names and places outside the map.

**Fixed.**

### 53. The leak answer is misleading

It gives the height of the surface as if it were the depth, and often no place where the water runs out.

**Fix:** Say "surface at", and always name a place.

**Fixed.**

### 54. Dirt and water are counted wrong

One brush stroke counts as 4 or 5 pieces in undo and list_levels.

**Fix:** Count strokes and pools.

**Fixed.**

### 55. Tree heights contradict each other

The fir is listed as 36 m high, its note says 15 m.

**Fix:** Correct the notes.

**Fixed.**

## Your decision

The first option is the recommended one.

**Answered on 2026-12-24.** Built: A, B, C, D, E, F, H (every key, more than the options below), I, K. G: moved to V2, [14-cut-tool.md](features/14-cut-tool.md). J: tried on 2026-12-25, stays as it is (2). Nothing is open.

**New keys and ways to use them**

- **B, level top (20). Built (1).** 1: B also works while the dirt tool is in hand, on the dirt you just drew or aim at. 2: only a message "put the tool away first (right click)".
- **E, Esc on the menu pages (27). Built (1).** 1: Esc = one page back in the level list and on Create level; it asks first when a title or description is typed. 2: leave it, Back button only.
- **H, own keys. Built: Settings > Keys, all keys and mouse buttons.** 1: later, as a job of its own (keys are checked in many places). 2: now. 3: not at all.

**New ways of building**

- **A, room with a window (14). Built (1). Tested in the game: a normal piece over an opening closes it for water, with its water switch off (as in "Wall with window") it does not. Built: the switch is called "Blocks water", the Esc menu and the publish checks name closed openings, the tutorial explains it, dashed light blue edges mark pieces that let water through.** 1: one click fills up to the window sill and says so, as it already does at low walls. 2: leave it, the message with the depth is enough.
- **C, double click (23). Built (1).** 1: takes connected walls of every size, same kind and material. 2: only the same size, as now.
- **G, door in a finished wall (49). A cut tool of its own, moved to V2.** 1: putting a door or window onto a wall cuts the wall into the pieces beside it, by hand and for the AI tools; Ctrl+Z takes all of it back. 2: AI tools only. 3: leave it, warning only.
- **I, rows on a slope. Built (1).** 1: walls stay level, fences, hedges and other things without water follow the ground. 2: everything stays level, as now. 3: a switch while you pull the row.
- **J, dragging the blue height handle of one piece. Decided 2026-12-25: 2, as now.** It grows up and down at the same time; the wheel and groups keep the foot on the ground. 1: the foot stays here too. 2: as now, Ctrl for one side only.

**New functions**

- **D, folders in the level list (25). Built (1).** 1: right click on a folder: Rename, Remove (the levels stay). 2: leave it.
- **F, going on with the tutorial (31). Built (1).** 1: Esc > Tutorial always shows the list of steps, with "Start at this step". 2: only "Continue where I stopped".
- **K, expert view (F2). Built: the numbers of DrainSim's level editor (cm), and the height over the ground behind them.** 1: heights count from the ground (flat ground = 0 m). 2: as the game counts them, flat ground = -31.4 m.

## Not tested

- Playing in the real DrainSim, uploading to the Workshop, and Windows.
- Loading real pak files, and the system windows for choosing files.
- How it feels with a real mouse: flying speed, dragging rows, carrying.
- Whether a goal area on top of a wall, above the water, works in the game.
- Dam wall and dam breach in use, turning water, the same level open twice, autosave timing.
