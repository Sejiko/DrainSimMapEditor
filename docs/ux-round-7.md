# UX round 7: 28 points, 25 fixed

25 December 2026. Ten testers (AI, Sonnet) used the editor with real key and mouse input at 1920 x 1080, 100 %, told to report only what is
broken. Each fix was checked by running the tester's own script again; `run_tests.sh round12` has a check for most of them.

## Left for the user to decide (3)
1. **E window: Esc drops a number that is still being typed** (a click beside the window or on a button keeps it). Esc often means cancel, so it was left.
2. **The Ladder cannot be climbed when walking in the editor (F).** Its text describes the game. The editor's walker knows no dirt balls 1.8 m apart;
   that would be a new climbing rule.
3. **Importing an own level brings a player start and a truck that were never placed.** The export writes default ones, and the scene really has them.

## Fixed: loses work or breaks a build (6)
4. **Loading the oldest autosave deleted it** and failed: the unsaved work was autosaved first and pushed it out. It is read first now.
5. **Loading an earlier version undid the level's new name and folder.** Name, list folder and last export stay as they are now.
6. **Side walls landed beside the floor** when the back wall already stood (`StandOnTop`: snapped to the middle one way hid the edge the other way).
7. **One dirt click from more than 40 m away made a block 40 m wide and 32 m high.** A sweep begun that far away follows the aimed ground.
8. **Dirt swept over the red border became a thin slab metres high.** It stops at the border at its own height.
9. **Walking (F) could not step onto a floor or ramp, and stairs were a solid box.** Edges up to 45 cm are walked up; stairs have a slope for the
   walker (`ObjectLayer.WalkLayer`), their box stays for aiming.

## Fixed: misleads or gets in the way (12)
10. A pool said "overflows at 2.46 m" after a wall was lowered or deleted: now the real height, or "not closed in: the water runs out".
11. A piece stuck to the crosshair when Esc or Tab was pressed while dragging it: it drops when the button is up.
12. A number typed in the E window was lost by a click on one of its buttons.
13. A wall pipe said "Through the wall" and lay along it.
14. The wheel "turned" a row that did not turn.
15. Tutorial: a slot changed on the hotbar card broke later cards ("Press 6 for dirt").
16. Import of an own level: a pool came back as a box, so the open-pool warning was gone.
17. Import of an own level: a wall with a window or door came back as four blocks. 16 and 17 need a level exported from now on (`.dsme` notes).
18. Esc or Tab while pulling a row placed it: it is cancelled.
19. Ctrl+Z after a change of the base world removed the last piece: it takes the world back.
20. Unlock and Unhide closed the E window.
21. Grabbing a piece without moving it left an empty undo step and wiped redo.

## Fixed: small things (7)
22. "mixed: set all" stayed after all pieces had the same value.
23. A pool on a slope: the message and the gauge named different depths.
24. Level cards cut the export state and the folder name: a line of their own.
25. Settings: the first Esc did nothing while a text field had the focus.
26. Three texts kept the old keys after a key was changed.
27. "Gap 1.5 m" covered "Not closed: 3 gaps".
28. Esc in the middle of a water box left it running.

## Not covered
The real game (F5), feel of a real mouse, folder and image pickers, graphics settings, Workshop upload, climb rungs.

Tester files: `../DrainSimMapEditor-dev/ux-round-8` (brief, scripts, pictures, `findings.json` per area; `fix/` = the runs after the fixes).
