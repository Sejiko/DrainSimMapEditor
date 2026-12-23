# UX test plan, round 3 (about 40 minutes)

Goal: check the 27 picks that are built, and settle the 17 questions you left open. Numbers are the ones on the decision page
(`docs/proposal-round-3/index.html`). Answer with a number and a letter, e.g. `12A, 45A, 17 leave`; **bold** is my suggestion.

Start it with its own level folder, so none of your levels can be harmed:

```bash
./play.sh test
```

## 1. What is new (15 min): does it feel right?
Build one small room with a pool while you do these. Note only what annoys you.

| Try | Expected |
|---|---|
| Start screen > Tutorial, do 3 steps, Backspace, Esc > Tutorial | goes back a step; the list jumps to any step (2, 3) |
| Four walls, then a Floor aimed at a wall's top | it lies on the wall, edge flush (4) |
| Couch, Stairs, Toilet in hand | front to you, stairs climb away from you (5) |
| Move tool: hold a wall, aim at the floor, at another wall, at the sky | stands on the floor, beside the wall, in the air; no jump (7) |
| Box round the room, then Rotate and Scale with the wheel | turns and grows as one piece (8) |
| Dirt (6), R for Fill, click in the room; then open a gap | fills to the walls; red line and gap width (26, 30, 33) |
| Box over dirt and water, then Duplicate | both are selected and copied (13, 14) |
| E on dirt, on water, on a wall, on two walls | metres, "above ground", "mixed" (25, 32, 35, 36) |
| Right click twice; Del while looking away from the selection | one step back each; nothing is deleted (39, 40) |
| Tab: type `leiter`, `pump 2`; drag a tile onto a slot | right hits first; slots change (18, 19, 21) |
| Esc > Settings; Esc > Publish | page over the level; red reason beside the button (41, 50) |

Main question: **is the wheel for size and R for the type (24, 43) better than before?** It is the biggest change of habit.

## 2. Open questions: try, then choose (15 min)

| No. | Try | Choose |
|---|---|---|
| **12** high | Two walls behind each other. Select the front one, hold Z, scroll down 10 notches: the back one sinks too | **A first notch keeps the target** · B your selection always wins · C selection wins while in view |
| **45** high | Put a goal beside the water, look at NEEDS (green), press F5 | **A one check for NEEDS, F5 and Publish** · B chip turns red · C red goal box · D offer a goal with the water · E export repairs it |
| 10 | Move a wall turned by 30° to another one's end | **A snaps like placing** · B pick up and place again · C snap key · D align buttons |
| 11 | Hold X, scroll up, look which way the red arrow points | **A along the arrow you see** · B arrow keys · C scroll on the arrow |
| 17 | Duplicate tool: click a block 3 times | A copy hangs in the hand · **B copy only after a short hold** · C copies in a row |
| 27 | Dirt brush: hold still for 3 s, let go | A show the growth live · **B wheel sets the height, not time** · C remove it |
| 34 | Fill a pool, read the gauge | **A count from the pool's floor** · B one label · C ground = 0 everywhere |
| 37 | E on a Water source: make it "a small leak" | **A words (trickle to flood) plus the number** · B flood level as a line · C time to fill · D ready-made sources · E handle in the world |
| 52 | Settings: autosave 1 min. Place a wall, wait, Exit without saving, open again: the wall is there | **A autosave in its own file** · B "back to how I opened it" · C older versions in the list |

## 3. Open questions: just choose (10 min)

| No. | What happens now | Choose |
|---|---|---|
| **54** high | A damaged level vanishes from the list | A card with the reason · **B card with "open last good version"** · C repairs itself |
| **55** high | 5 backups are gone after about 10 minutes of autosave | **A spread them (session, day)** · B "earlier versions" window · C named save points |
| **56** high | Models of a missing pak are left out of the export silently | A say it in the message · **B ask before exporting** · C tell on opening |
| 51 | After F5 / Send nothing says what to do next | A better message · **B card with "Start DrainSim"** · C straight into the level |
| 53 | Nothing says that DrainSim has an older version | A yellow line · **B button becomes "Update in DrainSim"** · C checklist |
| 57 | After an import and "Back to the menu" the new level is not listed; the report counts digging that is not there | **A refresh and correct** · B open it at once · C ask before creating |
| 58 | Many levels: no search, no sorting | **A search and sort** · B looking does not count as editing · C small cards · D folders |
| 59 | A pak that fails "Check again" still looks fine | **A mark it red, treat as missing on export** · B check by itself when the file changed |

Short of time? Do **12, 45, 54, 55, 56**: these can cost work or hang the game.
