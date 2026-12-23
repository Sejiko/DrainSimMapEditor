# Round 2 plan: decisions on the proposals

Product owner's answers (2026-12-21) to `docs/proposal-round-2/index.html`. Status per item: **decided**, **done**,
**to discuss** or **to confirm**.

## Section 1: placement (done 2026-12-21)
PO's rule: **aimed at the floor, the object stands on the floor. Aimed at an object, it sits on a snap point of that
object.** PO: "improve them yourself". Built as: **every placement is supported.**
- Aimed at an object's **side**: it touches that side at the aimed spot (along the side: 45 cm steps, or whole pieces
  for the same size) and **stands on whatever is under it there**, the floor or a piece. Same for building pieces and
  game objects. No more hanging halfway up a wall.
- Aimed at an object's **top**: stacking and top-edge snapping as before (a floor slab can still hang from a wall's top
  edge: that is a ledge, held by the wall).
- Aimed at an **underside** (a platform from below): on the floor below.
- Walls in a row, L and T corners: as before.
- Exceptions that are held by what they touch: wall-mounted and sticky things (switch box, wall lamps, leaks, lights),
  and **lying pipes**, which go through a wall at the aimed spot (an earlier PO request).
- Visible: the aimed object shows its snap points as small cyan dots (top middle, top edge middles, side feet); the
  one the ghost took is white, with its name to the right ("on top", "top edge", "beside").
Code: `PlaceAgainst`, `DropToSupport`, `IsLaidPipe` (`EditorScreen.Placing.cs`), `SnapToFace` (`EditorScreen.Snapping.cs`),
`EditorScreen.SnapPoints.cs`. Tests: build 49 (2 new), pipe, block-snap, aim, round1, round2, controls, wheel pass.

## Section 2: finding features (decided)
- **B1** key chips at the cursor hint.
- **B2** slim HUD.
- **B4** onboarding as a real game tutorial, like a building game introduces itself: the player builds a small example
  level step by step and uses every required tool on the way (place, pull a row, move, dirt, water, needs, walk,
  test in game). Replaces the tour (finding 6).
- **B5** clean up the default hotbar: only useful things. Candidates: wall, floor, ramp, stairs, dirt area, standing
  water, pump, drain, light. Player start and truck spawn leave it (placed once, the needs bar already leads there).
- B3 (tool strip) not chosen.

## Section 3: text size (decided)
- **C1** scale from the screen on first start, up to 300%.
- The scale choice also sits on the **Setup page at first start** (with the detected value preselected).

## Section 4: controls (decided)
- In the onboarding: a "look up" step. If the player moves the mouse down to look up, a confirm dialog offers inverted
  mouse ("Looks like you fly with an inverted mouse. Switch?"). The same for up/down keys if needed.
- Changeable later in Settings.

## Findings from the walk-through
| # | finding | decision |
|---|---|---|
| 1 | Panels cover the selected object | Key panel closed by default; F1 opens the keymap. Descriptions shorter, or as a hover hint. |
| 2 | Q wheel under the KEYS panel | **Done** 2026-12-21: the wheel opens on top and dims the screen behind it (`ToolWheel.Open`). |
| 3 | Yellow dots everywhere | Only near the cursor, with a name tag to the right of the dot. |
| 4 | "Water" in Tab and in Q | **To discuss.** PO leans to the Q menu. |
| 5 | Three ways to the game in Esc | **To discuss.** Test in game is the main use; rewording may be enough. |
| 6 | Tour forgotten | Remove the tour; learn-by-doing onboarding (B4). |
| 7 | "F6 (experiment)" in the key list | **To discuss** after looking at Blender / CAD. |
| 8 | Internal numbers on screen | Remove; show them in an expert view (F3, or F2). |

## Suggested order
1. ~~Placement rule~~ done.
2. Finding 1 + B2 + finding 8: key panel closed by default, slim HUD, expert view. Tests: `controls round2`.
3. B1 key chips. Tests: `controls`.
4. C1 + Setup page scale. Screenshots at 1080 / 1440 / 2160.
5. Finding 3 dots near the cursor with name tags. Screenshots.
6. B5 hotbar clean-up, then findings 4 / 5 / 7 once discussed. Tests: `wheel water-sweep`.
7. B4 onboarding with the example level and the inverted-mouse question (replaces the tour). Largest piece, last.

## Finding 1, B2, finding 8: slim HUD (done 2026-12-21)
- Key list **closed by default**: a small "F1 KEYS" chip top right. F1: the tool's keys; F1 again: all keys; F1 again:
  closed (H still toggles it). The F6 experiment line is only in the full list.
- Top-left panel: needs, the title, then **one row**: flying / walking and the tool. The tool's description is its
  **hover hint**. Saved state and messages under it.
- **Expert view on F2** (off at start, not saved): project folder, dirt numbers, the aim / selection position bubble,
  the box markers with their legend, FPS. F3 stays the grid spikes.
Tests: controls 15 (6 new: closed by default, F1 cycle, hidden expert parts, hover hint, F2 on / off), round1, round2,
pipe pass.

## B1: key chips under the crosshair (done 2026-12-21)
Above the hotbar (first under the crosshair hint; moved for finding 3), one row of key caps for the current tool: its two or three main keys and **Q tools**
(Place: LMB place · Wheel turn · RMB stop · Q tools; Select: LMB select · Hold LMB box · E settings · Q tools; ...).
They follow the tool, the ramp (+ / - tilt) and the water mode. Hidden while a hold ring, a grab hand or a red "blocked"
cross shows. `Crosshair.Chips`, `ToolChips()` (`EditorScreen.Tools.cs`). Test: controls 17 (2 new).

## C1: interface size from the screen (done 2026-12-21)
- First start: the size is picked from the screen (height 1080 -> 100 %, 1440 -> 133 %, 2160 -> 200 %, up to 300 %;
  the desktop's own scale wins when larger) and preselected on the Setup page, marked "(fits this screen)".
- On the first-start page the **Display card comes first**, and the size **changes at once** when picked (kept only with
  Continue / Save). Sizes offered: 75 % to 300 %.
- Existing settings files keep their saved size.
Code: `AppSettings.DetectUiScale` / `UiScales`, `App.DetectedUiScale`, `SetupScreen`. Dev: `--screen setup-first
--screen-height H` (nothing saved). Test: controls 20 (3 new). Screenshots at 1080 / 1440 / 2160.

## Finding 3: object dots near the cursor, with name tags (done 2026-12-21)
- The yellow centre dots show only inside a circle round the cursor (a fifth of the screen height), fading towards its
  rim; hovered objects keep theirs anywhere on screen. **Distance:** dots show up to 20 m from the camera (fading over the last 5 m); selected objects up to 50 m (PO follow-up: far dots excluded).
- The five dots nearest the cursor get a **name tag to their right** (the prefab's name). The object under the cursor
  always gets one (PO follow-up).
- So that tags are not covered, the **B1 key chips moved from under the crosshair to just above the hotbar**.
Code: `EditorScreen.Midpoints.cs` (`MidTags`), `Crosshair.ChipsAboveBottom`. Test: controls 22 (2 new).

## B5: hotbar clean-up (done 2026-12-21, redone after PO review)
Default hotbar: **Wall, Floor, Ramp, Stairs, Block, Dirt area, Water (standing), Source (water source), Drain (grate)**:
what every level is built from. Left out (all still in Tab): player start and truck spawn (placed once; the needs bar
leads there), signs, pumps (the van brings the player's own), lights and decoration. A hotbar saved before is
**replaced** by this set once (`hotbar_version` 3; PO: old picks like the sign made no sense). Slots look as before
(PO: keep the old visuals). Key chips lift above the mode strip (water, dirt, paint) while it shows.
Code: `DefaultHotbar` / `MigrateHotbar` (`EditorScreen.Tools.cs`). Test: controls, round2, wheel, water-sweep.

## Finding 4: water in Tab, Q as shortcut (done 2026-12-21)
Tab › Water already holds every water thing (standing water, sources, inflow, drains, spillway, grate, storm drain);
Q › Water stays the shortcut for the standing-water tool. Its mode strip now says "Sources & drains: Tab › Water".

## Finding 5: Esc menu wording (done 2026-12-21)
Resume · **Play in DrainSim (F5)** (the main button) · Save · **Send to DrainSim's level editor** · **Publish (map name)**
("Publish map" when the name is long or the level is temporary). Inside: header PUBLISH, button "Export for
publishing", done page READY TO PUBLISH. F5 plays from anywhere in the editor. Test texts and the tour say the same.

## Finding 7: gizmo (done 2026-12-21)
As in Blender, Fusion 360 and Unreal: the Move gizmo starts where the object was clicked and **travels with the
object** while dragging (and stays there after). **F6 is gone.** Settings › Experimental: "Camera follows the Move
gizmo while dragging" (off by default, saved as `camera_follows_gizmo`; read when a level opens).
Tests: controls 30, gizmo 10, round1, round2.

## Game levels: no Oodle decoder (decided 2026-12-21)
PO: no Oodle / ooz decoder, neither bundled nor as an optional helper (licence risk). The game's own story levels
stay out of the scene importer; Workshop paks with Zlib (or none) still import.

## B4: onboarding replaces the tour (done 2026-12-21)
`EditorScreen.Onboarding.cs`. A card under the F1 chip gives one job at a time and ticks itself off when it is done
(✓, then the next step after 1.2 s); Enter skips a step. 15 steps build a small example level: look up (mouse check),
fly, four walls round a basin, E, Q › Move, Ctrl+Z, dirt, water, Tab, the three needs, **V** (the next piece at the
aimed spot), **middle click** (the same prefab again), a card with more hidden keys (G, Del, Ctrl+click, H / Alt+H,
F1, F2, F3, Esc), F walk, F5 play.
- Mouse check (section 4): asked to look up, the view goes down a good way → "Inverted mouse?" (Yes flips and saves
  it; Settings › Controls has the same box).
- First start: a question "New to the editor?" (Start the tutorial / Not now); the tutorial opens a new superflat
  level "My first level". Esc › **Tutorial** starts it (or stops it while it runs). The old tour and `--tour` are gone;
  `--onboarding`, `--onboarding-step N` open it in the opened level (tests, pictures). Uses `tour_seen` as before.
- Tests: controls 38 (first step, mouse check, walls, Ctrl+Z, V, Enter, end), round1, round2, wheel.
- Not checked by hand: the first-start question and opening "My first level" (it replaces the open editor).

## B1 follow-up: cursor helpers (2026-12-21)
After the PO's screenshot of another building game, then decluttered: the actions as small pills right of the
crosshair on a thin amber bar, keys in one column on the right (amber key / mouse, cyan HOLD and SCROLL). The aimed
object's info is its name tag at the yellow dot with a size line; tags step aside from the list.
Then (2026-12-22, PO: still cluttered): the first line level with the crosshair; keys per tool checked against the
input code and following the state; hints only carry live values (one line under the list); only the aimed object
has a tag, name only; smaller dots. Then: the list fixed in the bottom right corner by default (beside the crosshair felt
like it moved with the cursor), a Key hints setting (bottom right / beside the crosshair / off, also in Esc), and no
X / Y / Z line in Move. Then: all four corners (bottom left default), hidden on gizmo handles, and X / Y / Z
back as "X / Y / Z + scroll" with one meaning in Move (nudge, new), Rotate and Scale.

## Next round (PO, 2026-12-22)
- ~~Snapping needs to be fixed~~ done 2026-12-22 (measured with `--test-snap-feel`; see handoff, Latest work).
- Pick solutions in `docs/proposal-round-3/index.html`.
