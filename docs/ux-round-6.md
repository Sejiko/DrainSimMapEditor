# UX round 6: 26 points, 25 fixed

25 December 2026. Five testers (AI, Sonnet) used the editor with real key and mouse input at 1920 x 1080, 100 %: start and
settings, building, dirt and water, tutorial, finishing a level. Doubles are joined. Each point was checked against its picture or
the code; "again" = also done a second time by hand. No point needed a new key or function.

**Fixed on 25 December 2026: all except 25** (button order in question windows, a matter of taste: left as it is). Checked by `run_tests.sh round10`,
by the whole test suite and with pictures. What to know:
- **2:** with the Water tool E opens the water under a goal. With Select it opens the goal in front, as the name tag says; V picks the water, and
  E then opens what V picked. Water that is selected already stays the one E opens.
- **4:** a hidden piece is left out of the picture, a locked one shows without its frame. The game shows both.
- **5:** begun on a wall, the depth counts from the floor beside it, also from a raised floor.
- **7:** Cancel has the focus in "Exit without saving", "Clear dirt", "Replace scene?" and "Leave this page?".
- **10:** the big card on the start page cut names too: two lines now.
- **22:** repeated with the tester's own export: 30 cm too long before, exact now. It comes back as a box, not marked as a Pool.
- **24:** four walls in a row no longer tick the card: two each way are needed.
- **26:** Esc goes back one step everywhere: large picture > Publish > menu > level.

## Fix first (7)
1. **E on water does nothing when a wall is behind it** (again). From above, water lit up, E says "Aim at an object, dirt or water".
   `OpenObjectSettings`: the wall is dropped because the water is in front, but the water is only taken when nothing was hit.
2. **E on water under a goal opens the goal** (picture), with the Water tool too, although the key list says "E on water". Same function.
3. **E on a locked piece shows the numbers of the selected piece.** `SyncPropsNumbers` reads the selection, not the window's piece.
4. **The level picture shows editor marks:** frames of locked and aimed pieces, the ghost of hidden ones; also in the exported thumbnail. `Capture`.
5. **A water box begun on top of a wall is 5.5 m deep in a 3 m basin** (again); the message says the walls stop it. `SweptWater` takes the wall top as floor.
6. **Goal and Water chips stay green for a goal above the water**, for example one that landed on top of the walls. `TouchesWater` ignores the height.
7. **Enter in "Exit without saving" throws the changes away** (again): the red action has the focus. `Widgets.Confirm`.

## Costs time or misleads (6)
8. The key list vanishes while the hand is on a move or scale handle, against our own rule (`HandleChips`). `EditorScreen.cs`, `_grab == 0`.
9. Settings texts and the tutorial's blue help lines keep the old keys after a key was changed. `Keys.Say` is missing there.
10. Level names are cut after about 16 letters in the level list; a copy looks like its original.
11. "Wall with door" and "Wall with window" are both just "Wall" in the hotbar. `Shorts`.
12. Esc on the zoomed picture closes the whole Publish page. `HandleFinishKeys`.
13. Tutorial: "the blue plane" of the goal is yellow (card 36), the water's "yellow tab" is blue (card 26).

## Small things (13)
14. The line about the 15 cm water grid in the E window keeps the old size after a change, with four decimals.
15. The key list drops "R dirt type" or "Del" once a dirt area is selected.
16. Stairs: "Hold Alt: no snapping" is missing in the key list.
17. "Turned 270°" can cover the snap word "beside".
18. Flood inflow's description is a developer note ("tested in game").
19. A Crumbling dam wall thinner than 0.4 m becomes a plain one; only the Tab description says so, the E window does not.
20. The hint in an empty folder names a ••• that is not on screen.
21. Import report: "1 water areas".
22. An own pool comes back from export and import as a box, 30 cm longer on two sides (seen by the tester, not repeated).
23. Tutorial card 24 begins with a leftover sentence ("Now the helpers nobody finds alone").
24. Tutorial card 3 counts any four walls and does not say that a corner takes six wheel steps.
25. Question windows have the action left and Cancel right, the pages the other way round (taste).
26. Esc from Map settings or Publish goes to the level, from Settings or Earlier versions back to the menu (noted by the tester, not repeated).

## Not covered
The real game (F5), feel of a real mouse, water on hills, two goals, the closed-opening warning, 3D view of worlds, most graphics settings,
photo mode, export error windows.

Tester files: `../DrainSimMapEditor-dev/ux-round-6` (brief, scripts, pictures, `findings.json` per area).
