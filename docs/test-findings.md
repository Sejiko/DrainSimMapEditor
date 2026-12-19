# Editor test findings (2026-12-12)

Seven tester roles checked the editor. Most of it was done by reading code; only the first-time user and visual testers took screenshots. **C** = confirmed or seen, **S** = suspected from code. Tick each box when the item is done. Boxes ticked in commits `79a4bce` and the performance commit after it are fixed but not yet tested in the editor.

Partly fixed in the same commit: two saves in the same second no longer overwrite each other's backup (Low → Saving).

The screenshots were kept in a temporary folder (`usability/`, `visual/`) and are not in the repository.
**Problems while testing:** no crashes. Both Godot runs exited cleanly, and the build has 0 warnings.

## High
- [x] **Export:** an already-exported project renamed to the name of another scene overwrites it without a warning (EditorScreen.cs:673, Finish.cs:354). C
- [x] **Export:** game files are overwritten with no backup (SceneExporter.cs:38-56). C
- [x] **Performance:** every place, move, duplicate or undo rebuilds all objects and their models (ObjectLayer.cs:27, Tools.cs:840/1332/1346). This is the likely remaining cause of the street-lamp slowdown. S
- [x] **Controls:** with "hold right to look" on, a right click both looks and selects, and in Place it drops the held prefab (FlyCamera.cs:83, Tools.cs:558). S
- [x] **UI:** HUD buttons (Undo, Redo, Map settings, needs chips) only react while Alt is held, and nothing on screen says so (EditorScreen.cs:273, :497). C
- [x] **UI:** the key list overlaps the needs bar. At 1100x680 the help panel also covers Map settings, and the paint strip covers the "Saved" line. C (screenshots)
- [x] **UI:** at 900 px window height the prefab menu is cut off, and its footer hint (how to fill the hotbar) can't be seen (EditorWidgets.cs:542). C
- [x] **UI:** there is no first-run help, tour or F1 key list. Q, Tab, Alt, and the Esc menu holding Test and Finish are never explained. C
- [ ] **Workflow:** (box select done) no Select all; no copy/paste; undo clears the selection (Tools.cs:296, 743). C
- [x] **Workflow:** Ctrl+D always offsets the copy by 1 m and switches to Move (Tools.cs:1344). C
- [ ] **Visual:** red and amber needs chips differ by color only, which fails for color-blind users (Required.cs:171). C
- [x] **Icons:**
  - storage_pipe has an opaque background.
  - drainsim_street_light, hanging_light and radio are too dark to see on the UI. C

## Medium
- [x] **Save:** if saving fails while the window closes, the editor quits anyway and the work is lost (EditorScreen.cs:565). S
- [x] **Load:**
  - Objects that can't be read are dropped and then deleted by the next save (LevelProject.cs:132).
  - One bad dirt or water entry stops the whole project from loading (:119-129). S
- [ ] **Export:** not all-or-nothing; a failure part-way leaves a mix of old and new files (SceneExporter). C
- [x] **Export:** the Finish UI can get stuck on "Exporting…" if the preview or badge step throws (EditorScreen.cs:761). S
- [ ] **Export:** the test slot skips the "goal needs standing water" check, so the level may hang while loading. C
- [x] **Export:** scene names are checked against Linux rules only; names with `: * ? " < > |` would break under Windows/Proton (EditorScreen.cs:666). C
- [x] **Performance:**
  - Hover and selection re-instantiate the glb (ObjectLayer.cs:64, 113).
  - A new material is made for every object (PaintMaterials.cs:75).
  - Each water tank makes its own concrete and metal materials (AssetModels.cs:301). S
- [x] **Performance:** any dirt edit rebuilds all dirt and all water (DirtAreas.cs:249). S
- [x] **Controls:** Ctrl has too many meanings: fast fly, axis tap, stretch, same-kind select, hotbar wheel. A quick Ctrl tap changes the axis by accident. S
- [x] **Controls:** Shift sinks the camera during Shift+click and Ctrl+Shift+Z. S
- [x] **Controls:** Alt+drag and Alt+wheel clash with KDE/KWin. Alt+wheel fly speed has no limit, no feedback, and isn't saved. S
- [x] **Controls:** pressing Space twice quickly switches to walking by accident. S
- [ ] **Controls:** the key list leaves out E/C, Ctrl fast fly, Alt+wheel, Ctrl+wheel, H, F11, Ctrl+S, and Shift/Ctrl + right click. C
- [ ] **Controls:** keys are read three ways (physical position, logical key, printed label); one rule should cover them. Holding Z or Y is a long reach on QWERTZ. S
- [ ] **Workflow:**
  - No key to focus the selection.
  - No hide, lock, layers or groups.
  - Grid size is fixed at 0.5 m.
  - Move, Rotate and Scale have no direct hotkeys.
  - Picking a tool from the Q wheel clears the selection. C
- [ ] **Workflow:** undo keeps up to 200 full copies of every object (memory use on big maps). S
- [ ] **UI:** Test and Finish are reachable only through Esc; the Q wheel isn't shown on screen. C
- [ ] **UI:** right click means different things in each tool; the Select tool lists it twice. C
- [ ] **UI:** needs chips have no legend. Use full names, e.g. "✗ Water (required)". C
- [ ] **UI:** "Clear dirt" sits next to Undo as a normal button but is destructive. C
- [ ] **UI:** the dirt-border hint uses jargon. The Water tool hint is about 70 words. C
- [ ] **Visual:** many fonts are hard-coded at 13–15 px (theme default is 18). Help text is hard to read over bright terrain. C
- [ ] **Visual:** the "emits light" hint floats away from its tile. Black swatch is almost invisible; Concrete, Cement and Rock look the same. C
- [ ] **Icons:**
  - street_light and townsquare_light are hairline-thin.
  - water_depot_2 and water_depot_3 look identical.
  - pillar/pipe and wall/dam_wall look alike.
  - point_light and spot_light don't read as lights.
  - water_sink and flood_inflow are dark. C

## Low
- [ ] **Saving:**
  - The format version is never checked on load.
  - Two saves in the same second overwrite each other's backup.
  - Closing the window during an autosave starts a second save. S
- [ ] **Export:**
  - A second export while one is running fails silently.
  - The test-slot scene is "the first .json found".
  - Objects outside the world give no warning. C/S
- [ ] **Export:**
  - The player start and truck spawn export pitch and roll.
  - The hint "always facing +X in game" is out of date (Prefabs.cs:154). C
- [ ] **Export:**
  - GameYaw=180 also turns fridges and vacuums in old projects.
  - Settings values are not type-checked. S
- [ ] **Controls:**
  - "Ctrl" should read "Strg" on a German keyboard.
  - Ctrl+S does nothing on a temporary map, with no message.
  - Backspace deletes the selection.
  - Typing digits in prefab search can assign a hotbar slot. S
- [ ] **Controls:**
  - A debug print runs on every Q press (Tools.cs:350).
  - Sensitivity and fly speed can only be changed on the Setup screen. C
- [ ] **Workflow:**
  - No "Saved" message on Ctrl+S.
  - Duplicate is refused when the player start is in the selection.
  - No array tool.
  - No ruler.
  - No recent prefabs; Enter in search doesn't take the first result. C
- [ ] **UI:**
  - Advanced group names overlap the basic ones.
  - The material link between prefab menu and paint tool is hidden.
  - The prefab menu's detail strip is empty until you hover.
  - "H hides this" gives no way back.
  - The two export buttons in the Esc menu are unclear. C
- [ ] **Visual:**
  - No automatic HiDPI scale.
  - The Needs dialog styling differs from the other dialogs.
  - Plain primitives don't match the textured style.
  - Icon framing is uneven: some fill the frame, others are tiny. C

## Checked and OK
- The ghost (in-hand preview) cache looks correct and leaks nothing; it is not measured at runtime.
- Unit conversion and rotation math are correct.
- AssetModels Turn doesn't affect export.
- Saving writes a temp file and then moves it into place.
- Text fields block flying and tool keys.
- QWERTZ: undo is the key printed Z; Q, Tab, 1-9 and +/- work.

---

# Round 2 (2026-12-12, after commits 79a4bce, 5cd0297 and cb022de)

The same seven roles checked the fixes for regressions and looked for new issues. Items listed above that are still open are not repeated here.

**Fixed during the round:**
- [x] Prepared models were copied with `UseInstantiation`, so cut and hidden parts came back and Godot logged errors (QA and performance testers, confirmed). Fixed in `cb022de`: the showcase loads with no errors and its models render. The town square lamp was not seen clearly in a screenshot.
- [x] Harmless `MeshDataTool` errors on non-triangle surfaces in CutAll (cb022de).

## High
- [x] **Controls:** with "hold right to look" on, a right click also aims at the **screen centre**, because the mouse is captured first. Starting to look can select, or remove water or dirt, at the centre of the screen (FlyCamera.cs:83-87, Tools.cs:552-560). C
- [x] **UI:** at 1280x720 the left panel and the key list cover about 55% of the width, and hover tooltips are cut off under the key list. C (screenshot)
- [ ] **Visual:** a selected object that is off-screen has no cue, such as an edge arrow or a "frame selection" key. C

## Medium
- [x] **Performance:** stretching with the gizmo rebuilt the model on every frame, because Size is part of LookKey. Fixed 2026-12-19: the node is stretched while dragging (`ObjectLayer.ResizeLive`) and rebuilt on release. Ctrl+wheel scaling (`OnWheel` in EditorScreen.Tools.cs) still rebuilds per tick. C
- [x] **Performance:** every dirt change still rebuilds all water, and costs grow with the number of water bodies squared (EditorScreen.cs:117, WaterLayer.cs:149). C
- [ ] **Performance:** the colliders of brush-stroke spheres are rebuilt on each dirt edit; the cell hash covers every area each time (DirtAreas.cs:399-428). S
- [x] **Performance:** the sweep box mesh is rebuilt every frame while dragging, about 3.7 ms per frame (measured). C
- [ ] **Dirt cache:** the key misses the ground height, so a changed base world, superflat or landscape can keep old dirt meshes. Fix: add a ground/level version to the key. S
- [ ] **Export backups:** they share one pool of 30 for all scenes, so exporting scene A 30 times deletes B's only backup. Test-slot exports fill the pool. There is no size cap. S
- [ ] **Export backups:** if cleaning up old backups fails, the whole export aborts. Fix: try/catch around the cleanup only. C
- [x] **Replace warning:**
  - Old projects (no stored scene name) still count every scene name as their own.
  - Once another project overwrites the scene, the old project still counts it as its own.
  - Fix: write a project marker into the exported .json and compare against it. C/S
- [x] **Visual:** the additive glow is weak on light and light-blue objects, and hover vs selected differ only in strength. Fix: a rim or outline. S
- [ ] **Visual:** the glow overlay also lights the see-through editor parts (zone volume, beam, vehicle area). Fix: skip transparent or editor-only geometry. S
- [ ] **UI:** an unmet chip (Water) has no ✗ mark, only red colour. C
- [ ] **UI:** a HUD label ("…P ON") shows through behind the needs bar at 1600x900. C
- [ ] **UI:** the key list says "Ctrl+D … copy" (it duplicates), and "Right click — select" repeats left click. C
- [x] **Controls:**
  - Double-tapping Space while walking switches back to flying.
  - Alt+wheel fly speed has no limit and may go to a panel instead of the camera.
  - Holding Ctrl blocks S/A/D/C/E. C/S

## Low
- [ ] **Undo:** wheel rotate/scale steps on different objects within 0.9 s merge into one undo step (Tools.cs:278, 663). C
- [x] **Text fields:** editing goal or hint text doesn't refresh the object's look (Tools.cs:1466, 1477). S
- [x] **Prefab search:** rebuilds the grid on every keystroke (EditorWidgets.cs:474). S
- [ ] **LookKey:** misses global inputs (a model file appearing, the look data, the material colour table). Fix: a look-version number in the key. S
- [x] **Save-failed dialog on close:** can stack if the window close is clicked again. S
- [ ] **Controls:**
  - Numpad 1-9 doesn't pick hotbar slots.
  - The quick Ctrl tap that changes the axis also fires after a fast-fly nudge.
  - After typing in a field, the camera doesn't move until you click the view. C/S
- [ ] **UI:**
  - "0 area(s), 31 sphere(s)" is jargon.
  - The Advanced toggle and the search focus look the same.
  - The hint text over the scene has low contrast. C
- [ ] **Performance:**
  - LookKey is built twice per object per rebuild.
  - `Objects.Contains` in Refresh is a linear search.
  - Undo clones everything (200 steps). S
- [x] **Export:** if saving fails after an export that worked, the export is reported as failed (EditorScreen.cs:782). C
- [x] **Self-test:** removed 2026-12-19. `--test-tools` didn't finish (it reads `Objects[0]` when nothing was placed). It was already broken before (handoff: "Already broken before this round"). C

**Problems while testing:** no crashes. Each run exits with Godot "leaked at exit" messages from the static caches; they don't affect the user.
**Measured (performance tester, showcase map with 57 objects):** aim sweep median 4.2 ms per frame with 0 frames over 33 ms; box drag median 4.8 ms.
**Self-tests passing after the fixes:** `--test-build`, `--test-delete`, `--test-wheel`.
