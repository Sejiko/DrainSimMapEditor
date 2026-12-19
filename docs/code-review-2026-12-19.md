# Code review, 2026-12-19

Scope: everything under `godot/scripts` (about 23,500 lines of C#), plus `run_tests.sh`. I read the core in full
(EditorScreen and its partials, WaterLayer, DirtAreas, SceneExporter, ObjectLayer, Landscape) and skimmed the rest
(Ui, Paks, Formats, App, LevelProject, the Test* partials). I built with `dotnet build`: 0 errors, 1 warning.
Performance numbers marked "estimate" are my reading of the code, not measurements.

## Verdict

The editor works, and the domain logic is careful. The structure is not. `EditorScreen` is one class of roughly
40 partial files and about 15,000 lines. It holds the UI, the tools, the gizmo, water fill algorithms, undo, export
triggers, 59 `...AndQuit` command-line jobs and about 4,200 lines of self-tests. Partial files hide the size, they do
not reduce it. Every new feature adds fields to the same object, so every method can touch every piece of state, and
it does. The per-frame path repeats the same physics and pick work several times. Water is redrawn synchronously in
places that could debounce, sometimes twice in a row. There is real dead code in the export hot path. Comments are
plentiful and mostly useful, but 115 of them are a dated change log ("PO 2026-12-16") that belongs in git. None of
this is a rewrite. Most of the value is in a handful of small, low-risk changes, listed first below.

## Top 10 refactorings, ranked by value for effort

### 1. Delete the dead "dry margin" code in `SceneExporter.WriteImages`
- Problem: `offGridTop` is allocated and filled with `double.MinValue`, then never written.
  `SceneExporter.cs:284-285`:
  ```
  var offGridTop = new double[n];
  Array.Fill(offGridTop, double.MinValue);
  ```
  So `ChebyshevDistance(s, i => offGridTop[i] > double.MinValue)` (L326) returns "far" for every pixel, and the margin
  test at L351 (`pieceDist[i] <= MarginFor(near[i]) && NearPiece(...)`) can never be true. `d0` and
  `near = MaxFilter(d0, s, NearDeepPx)` (L317-325) are computed only to feed that test. The array `turned` (L275,
  filled via `RasterTop(... mark: turned ...)` L280) is written and never read.
- Cost: these run on every water redraw of the 1024² grid. The code's own comment puts `MaxFilter` at about 0.4 s
  over the whole map; the distance transform adds a few more 1M-element passes (estimate).
- Change: delete `offGridTop`, `turned`, `d0`, `near`, `pieceDist`, `MaxFilter`, `ChebyshevDistance`, `NearPiece`,
  `MarginFor`, and the dead clause at L351. Check the pool tests still pass.
- Effort S. Risk low (the code has no effect today; tests prove it).

### 2. Hoist `UsePit` out of the per-pixel and per-column loops
- Problem: `SceneExporter.cs:52` `bool UsePit => !Objects.Any(o => o.Prefab?.Kind == ...Goal);` is a property that
  scans all objects, and `o.Prefab` is itself a dictionary lookup (`PlacedObject.Prefab => Prefabs.Get(PrefabId)`).
  It is read inside the 1024² pixel loop (L335) and inside the column loop (L153).
- Cost: pixels × objects. With 200 objects that is about 200 million lookups per export (estimate: seconds).
- Change: compute `bool usePit = UsePit;` once at the top of each method and use the local.
- Effort S. Risk very low.

### 3. One water redraw per change, and through `RebuildSoon`
- Problem: dirt changes trigger a synchronous full water pass, and some paths then trigger a second one.
  - `EditorScreen.cs:140`: `_dirt.Changed += () => { ...; _water.Rebuild(); };`
  - `EditorScreen.Tools.cs:436-437` (UndoRedo): `_dirt.SetState(...)` calls `Restore`, which fires `Changed`
    (`DirtAreas.cs:282`), which runs `_water.Rebuild()`; the next line calls `_water.Rebuild()` again.
  - `EditorScreen.Tools.cs:1890-1894` (RemoveAimedTerrain): `_dirt.RemoveSphere(i)` / `RemoveArea(i)` fire
    `Changed` (`DirtAreas.cs:286`, `292`), then `_water.Rebuild()` runs again.
  - `MapSettings` ground switch and `SetBaseWorld`: `_dirt.Rebuild(); _water.Rebuild();` (sync), and
    `TerrainEdit` delete does the same.
- Cost: `Rebuild()` is the full synchronous export-image pass on the main thread. Doing it twice doubles a visible
  hitch on every undo of a dirt change (estimate: hundreds of ms on a large map).
- Change: make the `_dirt.Changed` handler set `_waterStale = true` (or call `RebuildSoon()`), and remove the explicit
  `_water.Rebuild()` calls that follow a dirt mutation. Keep one synchronous `Rebuild` only at load.
- Effort S. Risk low to medium: a test may read water state on the same frame; those tests need one awaited frame.

### 4. Compute aim and pick state once per frame
- Problem: `PickObject` (`EditorScreen.Tools.cs:1005-1017`) builds candidates, computes `AimedTerrains`, then
  `TerrainCycleKey(AimedTerrains)` and `WaterBeforeObject` (another `AimedWater` and `ObjectDist`). It is called
  several times per frame: `UpdateHoverAndHint` (L2085), `UpdateGhost` via `StackOnPiece` (L1139), `SnapToPiece` in
  Handles (L889) and L1124. `AimedBall` scans every dirt sphere and allocates `_dirt.Spheres.GetRange(...)` per stroke
  (L1830-1837). The ray cache in `Aim.cs` (L35-67) helps, but is bypassed when `maxM < AimMaxM` or an exclude set is
  given, which `DirtReach` does every frame.
- Change: one `FrameAim` record built at the start of `ProcessTools` (hits, candidates, aimed terrain, aimed water,
  aimed ball, cycle key). Every consumer reads it. Invalidate on object/dirt change.
- Effort M. Risk medium: pick order is subtle and tested; keep the same functions, just call them once.

### 5. Move the self-tests and batch jobs out of `EditorScreen`
- Problem: about 4,200 lines in 21 `EditorScreen.Test*.cs` files, plus Showcase, MiniSite, DrainTest and Icons
  (another 590), compile into the shipped class. `_Ready` (`EditorScreen.cs:67-229`) parses about 60 flags and
  starts these jobs; there are 59 `AndQuit` references in that file alone. Probes also live in the main file
  (`EditorScreen.cs:959-1215`: TestFly, TestWalk, TestClimb, ProbeDirt, ...). Production state carries test-only
  fields (`_testLeftHeld`, `_testSizeHeld`, `_testZoopNow`) and the profiler `Prof` is defined in
  `EditorScreen.TestWaterLag.cs:15` but called from production code (`Tools.cs:2138`, `2152`).
- Change: a `SelfTests` node that receives the `EditorScreen` and drives it through a small internal API (press key,
  click, frames, read state). A table `flag -> job` instead of the `if` ladder. Optionally exclude the folder from
  release builds with a `#if SELFTEST` or a separate assembly.
- Effort M (mechanical, many files). Risk low if done file by file with the runner green after each.

### 6. Pull the water fill / pool logic into a pure `WaterFill` class
- Problem: the flood fill (`BlockerIndex` L1378, `ComputeFill` L1405, `RunFill` L1449, `BlockedRays` L1580) and the
  pool gauge (`PoolGizmo.cs`: `PoolFloor`, `PoolFloorMax`, `LowestBarrier`, `FindSpill`) live in UI partials.
  `ComputeFill` passes the blocker index through the field `_blockerIndex` with `try/finally` reset, and
  `PiecesIn` lazily does `_blockerIndex ??= ...`. That is a hidden parameter; a nested call resets it for the outer
  caller. The `_poolInfo` cache key is `Count:{first body}` (`PoolGizmo.cs:62`) and is not cleared by
  `ObjectsChanged`, so moving a wall leaves a stale spill height in the gauge. `PoolInfo` carries an `Unused`
  member, passed `double.NaN` (L73). `RunFill`'s cancel check `(wet.Count & 4095) == 0` (L1459) only runs when a
  cell gets wet, so a long dry search cannot be cancelled. The preview worker builds its own ground sampler
  `(x, y) => d.SurfaceUu(x >> 1, y >> 1)` (L1525-1561), a copy of `WaterLayer.Ground`.
- Change: `static class WaterFill` with explicit `index` and `ground` arguments; one ground sampler shared by
  WaterLayer and the preview; check cancellation per BFS step count, not per wet cell; drop the cache or key it on
  `_waterShapeKey`; delete `Unused`.
- Effort M. Risk medium (core feature, but `RunFill` is already static and has tests).

### 7. Give background jobs plain data and clean shutdown
- Problem: worker tasks read Godot `Node` objects. `_dirt.Snapshot()` returns a `DirtAreas` node used as a data
  bag on the pool preview worker. `WaterLayer.StartJob` (L324-349) builds `SurfaceTool`s inside `Task.Run`.
  `EditorScreen` has no `_ExitTree` cleanup for `_previewJob` / `_previewDirt`, so a snapshot node can leak and a
  task can outlive the scene. `Landscape.Load` sets `_gridZ = null` and then reassigns it while workers may read
  it. The pool preview worker calls `GD.Print` and `OS.HasEnvironment`.
- Change: `DirtSnapshot` / `GroundGrid` as immutable C# records with arrays; build `SurfaceTool` on the main thread
  from arrays the worker returns; one `CancellationTokenSource` per job, cancelled and awaited in `_ExitTree`;
  replace `_gridZ` atomically (build a new array, then assign).
- Effort M to L. Risk medium (threading).

### 8. Stop rebuilding ImmediateMeshes every frame when nothing changed
- Problem: `UpdateGizmo` (`Handles.cs:192-293`) clears and rebuilds its ImmediateMesh every frame, vertex by
  vertex (48-segment rings, several strips). `Midpoints.cs` does the same for every object within 50 m (two
  16-triangle discs each, with `WorldPerPixel` and `GlobalBasis` interop per disc). `UpdateTerrainOutline`
  (`TerrainEdit.cs`) calls `ClearSurfaces` every frame. `SyncTerrainProxies` runs `OfType().ToList()` per frame.
- Cost: estimate thousands of managed-to-native calls per frame for the gizmo, tens of thousands for midpoints on a
  busy map.
- Change: build once into an `ArrayMesh` and move or scale the node; rebuild only when the key inputs change
  (selection, tool, camera distance bucket). Midpoints as a `MultiMesh` with a billboard shader.
- Effort M. Risk low (visual only; screenshot tests catch regressions).

### 9. Split `EditorScreen` by responsibility and delete dead members
- Problem: `Tools.cs` (2,211 lines) holds the tool enum, hotbar, keymap, undo, water fill, terrain picking, props
  panel and the per-frame loop. `Handles.cs` (1,429) also holds the paint tool, edge snapping, zoop, goal areas,
  water aim drawing and a `DirtModeIcon` control; its name says "handles". Dead or vestigial members:
  - `UpdateToolLabel` is empty (`Handles.cs:31-34`) but still called (`Tools.cs:273`).
  - `WaterHowTo` widget is created only to be hidden (`Handles.cs:740-758`).
  - `const bool MouseLook = true` (`EditorScreen.cs:46`) guards branches that can never be false.
  - `_tool == Tool.Move ||` at `Handles.cs:278` is unreachable.
  - `DirtAreas` has its own `_undo/_redo/Undo/Redo/CanUndo` that the editor never uses; the class doc still says it
    owns undo. `AddSphereToStroke`, `MakeWaterArea`, `WaterInside` are unused.
  - `WaterLayer.Rebuild` keeps a per-body mesh path (`_built`, `BuildMesh`, `Wet`) that cannot run because `Pixels`
    is always set; `_water.Pixels` is only used as a non-null flag next to `PixelJob` and `DrawPixels`
    (`EditorScreen.cs:75-88`). `ShowPreviewMany` is only called with `null`.
- Change: first delete the dead members (S). Then extract classes that own their state: `UndoHistory`,
  `PaintTool`, `GizmoView`, `Snapping`, `Hud` (needs bar, keymap, labels). Rename `Handles.cs`.
- Effort S for deletions, L for the split. Risk: deletions low; split medium.

### 10. Comment and style hygiene
- Problem:
  - 16 places with two `<summary>` blocks stacked on one member, so the IDE shows the wrong doc: AppSettings:26,
    LevelProject:36, Landscape:32, SceneExporter:35/177/886, DirtAreas:26/299, Tools:1820, WaterLayer:226 (the
    `RebuildSoon` doc sits on `DrawPixels`), Handles:392, EditorScreen:798, Prefabs:11, PaintMaterials:75,
    ObjectLayer:66/416. `Handles.cs:103-106` documents the wrong member.
  - 115 comments cite the product owner, 74 with dates. They record why a choice was made on a given day, not what
    the code does now. Several now describe removed behaviour (`SceneExporter.cs:343`).
  - 7 files use tabs, 79 spaces; no `.editorconfig`.
  - `DrainSimMapEditor.Objects.PrefabKind` is spelled out repeatedly in SceneExporter because its field `Objects`
    shadows the namespace.
  - Mutable statics used as settings: `SceneExporter.BoxCorners` (set from args, `EditorScreen.cs:155`),
    `ObjectLayer.BoxMarkers`, `GizmoFollows` / `GizmoViewFollows` (Handles L394-397), `PrefabIcon.PlaceMaterial`.
  - `ToolWheel.Scale` hides `Control.Scale` (the one compiler warning, `Ui/EditorWidgets.cs:208`).
- Change: fix the stacked docs; move dated PO notes into commit messages or `docs/decisions.md`; add an
  `.editorconfig` and reformat in one commit; `using PrefabKind = DrainSimMapEditor.Objects.PrefabKind;`; rename
  `Scale` to `RingScale`; turn the statics into instance settings passed in.
- Effort S to M. Risk low.

## Findings by goal

### Readability

- High. `EditorScreen` is about 15,000 lines over 40 partial files. File sizes: Tools 2,211, Handles 1,429,
  EditorScreen 1,310, SceneExporter 1,146, ObjectLayer 887, EditorWidgets 768. Partials let unrelated features share
  private state freely; there is no boundary to read against.
- High. `ObjectLayer.Build()` is one method of about 350 lines with per-prefab special cases. Adding a prefab means
  editing the middle of it.
- Medium. Change-log comments (see Top 10 #10). They make every function longer and go stale.
- Medium. `UpdateKeymap` is a long `switch` over tool names as strings. The tool set already exists as `enum Tool`
  (`Tools.cs:18`); the wheel and glyphs (`EditorWidgets.cs` `ToolGlyph`) also key on strings ("Select", "Move",
  ...). A typo silently draws nothing.
- Medium. `Ray()` (`Tools.cs:994-1001`) is a shim that turns an `AimHit` back into a
  `Godot.Collections.Dictionary`; callers still read `hit["position"]`. Two aim APIs side by side. Same for
  `KindsOfMask` in `Aim.cs:153`.
- Medium. `ViewFrame` (`Handles.cs:140-164`) is a getter with side effects and builds a `string.Join` of hash codes
  on every call.
- Low. Magic numbers in tool code without names: `0.0225` (m², `Tools.cs`), 600 ms and 900 ms merge windows,
  the 0.3 / 0.15 / 0.6 unit factors in 19 places.
- Low. `Handles.cs:1309` "an empty surface is an error: one tiny cube far below" is a hack worth a named helper.
- Low. Misindentation at `EditorScreen.cs:372-375`; garbled duplicate comment at L564; `ok = true` twice at
  L944/947; stale duplicate comment `Tools.cs:126`.
- Low. `MapSettings` writes `System.Linq.Enumerable.Count(System.Linq.Enumerable.Distinct(System.Linq.Enumerable.Select(...)))`
  twice; a `using System.Linq;` would make it `_water.Bodies.Select(b => b.Group).Distinct().Count()`.
- Low. `run_tests.sh`: `map=${DSME_TEST_MAP:-$REPO/tests/level}` is never empty, so the following
  `if [ -z "$map" ]` block that reads settings.json is dead.

### Design ("does it make sense")

- High. Test code in the production class (Top 10 #5). It also shapes production code: test-only fields, a
  profiler defined in a test file, and `_Ready` as a flag dispatcher. `App.cs` has a second flag table
  (`EditorArgs`) that must be kept in sync with EditorScreen by hand.
- High. Water follows dirt by a synchronous event handler (Top 10 #3). The coupling direction is fine; the
  synchronous full pass is not.
- High. Hidden-parameter field `_blockerIndex` (Top 10 #6). Re-entrancy hazard, and the stale `_poolInfo` cache is a
  real visible bug: move a wall of an existing pool and the gauge keeps the old spill height until the water body
  count or first body changes.
- Medium. Undo is a full clone of every object, all water and all dirt per change, up to 200 snapshots
  (`Tools.cs:409-441`). `Capture` also maps the selection to indexes with LINQ `IndexOf` per selected object. Fine
  for small maps; on a 2,000-object map that is 400,000 cloned objects held in memory (estimate). A command or diff
  history would scale; at minimum, share unchanged object instances between snapshots (they are cloned only on
  edit).
- Medium. `DirtAreas` and `WaterLayer` are Godot nodes that also serve as data models, and are snapshotted as nodes
  for worker threads (Top 10 #7).
- Medium. `ObjectLayer` depends on `SceneExporter` constants (`SpawnPadSize`, `VehicleArea*`). Shared game
  constants belong in `GameUnits` or a `GameRules` class, not in the exporter.
- Medium. `SceneExporter.WaterPixels` (L180-185) switches mode with a `_keep` flag field. One instance serves two
  purposes depending on a flag set before the call.
- Low. `ObjectLayer.cs:694` mutates a material taken from the shared cache (`dm.Transparency = Alpha` on the result
  of `Mat(...)`). Today the key includes the alpha, so only this caller sees it; the next caller of the same colour
  would inherit it silently.
- Low. Number parsing: `EditorScreen.cs:217` `float.Parse(xy[0])` without `CultureInfo.InvariantCulture`. On a German
  locale `"0.5"` parses as 5. It is a test flag, but the pattern will be copied. `LevelProject.Save` correctly uses
  invariant culture and writes via temp file plus move.
- Low. 54 `async void` methods. App adds a 30 s watchdog because exceptions in them are swallowed
  (`App.cs` `StartTestWatchdog`). That is treating the symptom; `async Task` plus one top-level `try/catch` that
  prints FAIL would report the real exception.
- Low. Swallowed exceptions returning null: `SceneExporter.cs:66`, `PakLibrary.cs:326`, `PakMesh.cs:62`. At least log
  the message once.
- Low. `UpdateRequired` (`Required.cs:158`) destroys and recreates the whole needs bar each call, and the chip
  tooltips duplicate the `MissingMeans` texts at L22 with slightly different wording.

### Performance

- High. Dead export work every water redraw (Top 10 #1) and `UsePit` in the pixel loop (Top 10 #2).
- High. `WriteImages` allocates about 15 arrays of 1M elements per editor water redraw (estimate about 100 MB of
  garbage per redraw). Pool and reuse them across redraws; the grid size is fixed.
- High. Repeated pick work per frame (Top 10 #4).
- Medium. Per-frame ImmediateMesh rebuilds (Top 10 #8).
- Medium. `DialogOpen()` (`EditorScreen.cs:609`) calls `_ui.FindChildren("*", "Window", true, false)` every frame
  from `UpdateMouseMode` (L589). That walks the whole UI tree and allocates an array per frame. Track open dialogs in
  a counter or a list when they open.
- Medium. `UpdateCrosshair` (`EditorScreen.cs:612-626`) runs a `GroundVoxel` ray every frame and `SweptDirt` every
  frame while dragging; `UpdatePositionBubble` (`Tools.cs:2180`) casts another ray. These should read `FrameAim`.
- Medium. `UpdateIntersections` (`ObjectLayer.cs:323-354`) uploads four array uniforms every frame even with nothing
  selected, and reads `GlobalTransform` of every node while something is selected. Skip when the selection and its
  transforms did not change.
- Medium. `GridSpikes.DotFoot`: up to 5 rays per dot, each calling `WithZones`, which iterates all objects and
  allocates `BodiesOf`. About 40 dots per aimed-cell change (estimate: 200 rays and 200 object scans per cell
  change). `WithZones` is also called from `Snapped` / `SupportZ` in `HeldPoint`, 4 times a frame while moving.
  Build the zone list once per frame.
- Medium. `DirtAreas.Rebuild` (L520-575) hashes every column of every area on each rebuild, recreates loose spheres
  and stroke capsules every time, and does `string.Join(";", list)` twice per stroke for keys. `_tops`
  (`Dictionary<(int,int), double[]>`) grows without bound.
- Medium. `WaterLayer.VolumeM3` / `LevelGrid` allocate a 1024² `double[]` (8 MB) per call; `GroupOf` is O(n²) for
  group 0.
- Low. `Crosshair._Draw` (`EditorScreen.cs:1305`) allocates a new `StyleBoxFlat` every redraw.
- Low. `ObjectLayer.Refresh` uses `Objects.Contains` (O(n)) per selected object per drag event: O(n·k) per mouse
  move.
- Low. `PlacedObject.Prefab` is a dictionary lookup with a PakLibrary fallback on every access; it is read in many
  loops. Cache the reference on the object and refresh it when `PrefabId` changes.
- Low. `UpdateProps` (`Tools.cs:1919`) and `UpdatePaintStrip` (`Handles.cs:742`) rebuild whole control trees per
  call.
- Low. `FitProxy` (`TerrainEdit.cs`) brute-forces 89 angles; fine for one object, worth noting if it is ever run in a
  loop.

## Things done well

- The per-frame aim ray cache in `EditorScreen.Aim.cs`, with the aim rules written down in one place.
- `ObjectLayer.Rebuild` reuses nodes by a look key instead of rebuilding the scene.
- `DirtAreas` caches area meshes and colliders; `WaterLayer.ShowPreview` and `DirtAreas.ShowPreview` rebuild only on
  change; `GridSpikes` uses a MultiMesh and rebuilds only when the aimed cell changes.
- `ObjectsChanged` compares a `WaterShapeKey` and skips water redraws when only lamps or props moved.
- `RunFill` is static and pure; it is the right shape for the extraction in Top 10 #6.
- Saving is safe: temp file then move, rotating backups, invariant culture (`LevelProject.Save`); save-on-close
  handles failure (`EditorScreen.cs:693-710`); export keeps backups (`SceneExporter.BackUp`); `SafeSceneName`
  respects Windows rules.
- A real end-to-end self-test harness with PASS/FAIL output, a watchdog, and one retry for flaky runs.
- Only one compiler warning in 23,500 lines.
- Comments explain why, not what. The problem is their volume and dating, not their intent.
