# Editor feedback, round 2: first outside tester (video, 2026-12)

Source: the product owner's notes on an outside tester's play-through video. Overall verdict: "great editor". Tester
hardware is high-end (Ryzen 9 9950X3D, RTX 3090 Ti, 64 GB RAM), so performance problems they hit will be worse on
ordinary machines.

## Findings and status
| # | finding | status in the code (2026-12-21) | next step |
|---|---|---|---|
| 1 | Text too small on a 4K monitor; it was the first thing they wanted to change | UI scale exists (Setup screen, `AppSettings.UiScale`, clamped 0.5-2.0 in `App.cs`) | Default the scale from the screen DPI / resolution on first start (`DisplayServer.ScreenGetScale`, `ScreenGetSize`); raise the cap above 200% for 4K |
| 2 | Menus hard to find; keys in the top-left corner go unread | Tour cards (Q, Tab, E, Esc) exist since 9a1dae8 | Ask the tester whether they saw the tour; see "Key discovery" below |
| 3 | "Where is the water?" | Water is a tool in the Q wheel, not on the hotbar (`DefaultHotbar` has no water) | Put water (and the other tools) on screen: a slot on the hotbar or a visible tool strip |
| 4 | Change shape / size | Scale tool in the Q wheel | Same discovery problem as 2/3 |
| 5 | Shift/Space for down/up takes getting used to; wants an alternative scheme | Space/Shift and E/C both work (round 1) | Ask which keys they expect; consider a rebinding screen |
| 6 | At 3:45 the placement ghost jumps when hovering other objects and stays floating | Reproduced 2026-12-21: aimed at a wall's side, objects hang at the aimed height (`Placing.cs:47` side branch; face snap for pieces) | See proposals A1-A4 |
| 7 | Moving dirt is clumsy and slows the PC down | Probably fixed by 41241de (dirt column cache) | Ask the tester to retry with the new version |
| 8 | Key label next to the cursor hint | Not built | Show the key on the cursor hint ("[LMB] place  [R] rotate") |
| 9 | Pilot / mouse look: Y feels inverted | "Invert mouse up/down" setting exists (`AppSettings.InvertY`), off by default | Check whether pilot mode honours it; make the checkbox easier to find |
| 10 | Objects placed in the air should stick to the ground (most objects) | Ghost follows the aimed point | Drop to the ground by default; a key or setting for free air placement (for raised platforms) |
| 11 | More assets | Pak reading and scene levels now work (049e0b6, 5004daf) | Survey what the game's paks still offer (`docs/asset-survey.md`) |

Proposals with screenshots: `docs/proposal-round-2/index.html` (A: placement, B: finding features, C: 4K text, D: controls, plus 8 findings from a walk-through).

## Key discovery (findings 2, 3, 4, 8)
The common thread: the tester did not find features that exist. Ideas, cheapest first:
- Key labels on the cursor hint (finding 8).
- Move the key list from the top-left corner to where the eye already is: bottom centre above the hotbar, or beside the cursor.
- Water and the other Q-wheel tools as visible buttons, with their key printed on them.
- A first-start prompt that offers the tour instead of relying on the player to find it.

## Questions sent back to the tester
- Did you find the Q menu, and did you work out what it does?
- Do you read the top-left corner for keys?
- Did you know walls can be dragged out in a row when placing them (zoop)?
- Which keys would you use for up/down?
- Did you try walking around (F)?
- Any idea how to make the keys easier to find?
- How does the standing-water selection feel (drag, then mouse wheel for height)?

## Release notes for the tester
- The editor is already public as a GitHub release exe: https://github.com/Sejiko/DrainSimMapEditor. What it needs now is
  attention: a short "How to install and use DrainSimMapEditor" video, made together with the tester once the next
  version is out (aimed at before the end of the year).
- The barn models are stand-ins for the game's own barns, so they differ a little. The editor only uses what the game
  or the user provides, to stay clear of legal trouble.
- New since the tested build: pak files are read and a level can be made from a game scene.
