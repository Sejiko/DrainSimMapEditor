# Code review, pass 2 (2026-12-19)

Scope: `main` at 208976b, compared to f554d35 (before the first review's fixes). I re-read every file the refactor
touched (Aim, Picking, Delete, Undo, WaterTool, WaterFill, PoolGizmo, TerrainEdit, Midpoints, Props, Moving, Gizmo,
WaterLayer, Landscape, DirtAreas, SceneExporter, ObjectLayer, SelfTests/EditorScreen.Jobs.cs) and spot-checked the rest.
`dotnet build`: 0 errors, 0 warnings. Costs marked "estimate" are from reading the code, not measured. The deferred
items (tabs/spaces, mutable statics, class extraction, gizmo ImmediateMesh, SurfaceTool on the worker, DirtAreas node
snapshots) are not repeated here.

## Verdict

Real progress. The dead export pass is gone, water redraws for dirt edits and undo go through the background pass, aim
answers are computed once per frame, the fill search is a pure static class, background jobs are cancelled and awaited,
tests and batch jobs left the main files, and the build is warning-free. The job table keeps the old start order; the
only move is `--probe-dirt`, which now starts before `--wheel` / `--select` / `--hold`. It awaits 10 physics frames
first, so that is harmless.

What is still wrong is mostly about **invalidation**. The new caches (the `Blockers` index, `PoolKey`, the midpoint key,
`AimMemo`) depend on version counters. Some code paths change the data without bumping them. Two of these are
regressions from the refactor: the blocker cache misses the "Water flows around it" toggle, and the midpoint dots no
longer follow an object moved by `UpdateTransform`. One big synchronous water pass is also left: dragging a dirt or
water box with the gizmo still redraws all the water on the main thread every frame. The split left water-tool state
in `Undo.cs`, and the 210-line input method still sits in `Tools.cs`.

The fix for most of the invalidation bugs is the same: give `DirtAreas` and `ObjectLayer` one version that their own
mutation methods bump, and key every cache on those versions instead of on hand-placed calls.

## Top 20, ranked by value for effort

### 1. Blocker cache ignores the "Water flows around it" toggle (regression)
- Problem: `Blockers` is cached on `(_objects.ShapeVersion, _objects.Objects.Count)` (`EditorScreen.WaterTool.cs:53-59`).
  The props checkbox changes `BlocksWater` and calls only `ObjectsChanged()`:
  `water.Toggled += on => { Remember(); foreach (var x in sel) x.BlocksWater = on; ObjectsChanged(); };`
  (`EditorScreen.Props.cs:119`). Neither bumps `ShapeVersion`. Result: after you untick a wall, the Pool fill, the
  Pool preview and the pool gauge (`PiecesIn`, `PoolGizmo.cs:88`) still treat it as a wall. The drawn water is right
  (it goes through `WaterShapeKey`), so the editor disagrees with itself. Before the refactor the index was built
  fresh for each fill, so this worked.
- Change: bump `ShapeVersion` from `ObjectsChanged` when `WaterShapeKey` changes (add `ObjectLayer.ShapeChanged()`), or
  key `Blockers` on the water-shape key's hash.
- Effort S. Risk low.

### 2. Dragging a dirt or water box redraws all water synchronously, every frame
- Problem: `SyncTerrainProxies` runs every frame (`Tools.cs:990`). When a selected box moved, it does
  `if (dirt) _dirt.Rebuild();` then `else _water.Rebuild();` and `if (!lifted) ObjectsChanged();`
  (`EditorScreen.TerrainEdit.cs:251-258`). `_water.Rebuild()` is the full export water pass on the main thread (its own
  comment in WaterLayer puts that pass at about 0.4 s on the dam level). `ObjectsChanged` then rebuilds the props panel
  and the needs bar, and builds the water-shape string. This happens on every frame of a gizmo drag or wheel step on a
  stroke, blob, dirt area or non-pool water box. Review fix 3 did not reach this path.
- Change: set `_waterStale = true` instead of `_water.Rebuild()`. Call `ObjectsChanged()` once on drag end
  (`EndGizmoDrag` already calls it). While dragging, call only `InvalidateAim()`.
- Effort S. Risk low (the pool lift path stays as it is).

### 3. Dirt edits that bypass `DirtAreas.Changed` leave `PoolKey` and the aim memo stale
- Problem: `_dirtVersion` is bumped only in the `Changed` handler (`EditorScreen.cs:141`). These paths change dirt
  without firing it: the terrain-proxy edits (`TerrainEdit.cs:197-198`, `241`, then `_dirt.Rebuild()` at `251`), the
  proxy delete (`TerrainEdit.cs:368-374`), the ground switch (`MapSettings.cs:123`) and `SetBaseWorld`
  (`MapSettings.cs:186`). So `PoolKey` (`PoolGizmo.cs:64`) keeps the old floor and spill after you move a dirt area
  next to a pool. Since this key was introduced to fix exactly that, the fix is half done.
- Change: add `public int Version` to `DirtAreas`, bumped in `Rebuild()`. Use `_dirt.Version` in `PoolKey` and in
  the aim memo (see #6). Delete `_dirtVersion`.
- Effort S. Risk low.

### 4. Midpoint dots lag behind a moved object (regression)
- Problem: the midpoint mesh is rebuilt only when
  `(off, _objects.Version, Objects.Count, camera transform, viewport size)` changes (`EditorScreen.Midpoints.cs:72-74`).
  Moving uses `_objects.UpdateTransform(o)` (`Moving.cs:67`, `75`, `83`, `100`; `Gizmo.cs:705`), which does not bump
  `Version` (`ObjectLayer.cs:122-125`). With a still camera, wheel push/pull while moving (`Tools.cs:823`) or an X/Y/Z
  axis lock moves the object, and its dot stays behind until the camera moves or the move ends.
- Change: `Version++` in `UpdateTransform`. Note that the key also changes whenever the camera moves, so while flying
  the mesh is still rebuilt every frame. The saving only applies with a still camera.
- Effort S. Risk low.

### 5. Typing a position or size in the props panel does not redraw the water (old bug, still there)
- Problem: `Row3`'s handler does `Remember(...)`, `set(...)`, `_objects.Refresh(x)`, `_dirty = true` and nothing else
  (`EditorScreen.Props.cs:157-164`). The settings spin box does the same (`Props.cs:96`). There is no
  `ObjectsChanged()`, so `WaterShapeKey` is never compared: type a new X for a wall and the drawn water keeps the old
  shape. `InvalidateAim` and `UpdateRequired` are skipped too. This was the same before the refactor
  (`f554d35:EditorScreen.Tools.cs:2062-2065`).
- Change: call `ObjectsChanged()` at the end of both handlers. Spin boxes fire per step, and with #7 that call becomes
  cheap.
- Effort S. Risk low.

### 6. Key the aim memo on versions, not on hand-placed `InvalidateAim` calls
- Problem: `AimMemo` is cleared per frame and by `InvalidateAim()`, which is called only from the dirt `Changed`
  handler and `ObjectsChanged` (`EditorScreen.Aim.cs:54`, `EditorScreen.cs:141`, `Undo.cs:90`). But
  `PickCandidatesNow` orders by `_objects.Selected.Contains(...)` (`Aim.cs:127-128`), and `SetSelection` does not
  invalidate. Water body edits that skip `ObjectsChanged` (the pool level drag) do not invalidate either. Each new
  mutation path is another chance to forget the call.
- Change: store `(frame, _objects.Version, _dirt.Version, _water.Version)` with the memo and clear it when any of
  them differs. Keep `InvalidateAim` only as a shortcut. Add a cheap `Version` to `WaterLayer`, bumped where `Bodies`
  is changed through its methods.
- Effort S. Risk low.

### 7. `ObjectsChanged` does too much for a per-change hook
- Problem: each call builds a string over every water-holding object and every water body (`WaterShapeKey`,
  `Undo.cs:78-86`; `string.Join` of settings per object), rebuilds the needs bar (`UpdateRequired` destroys and
  recreates every chip, `Required.cs:158-176`), and rebuilds the props panel (`UpdateProps` frees every control,
  `Props.cs:17-21`). `UndoRedo` calls `UpdateProps()` itself (`Undo.cs:41`) and then again through `ObjectsChanged`
  (`Undo.cs:46`).
- Change: make `WaterShapeKey` an `int` built with `HashCode`. Drop the extra `UpdateProps` in `UndoRedo`. Rebuild the
  needs bar only when the placed or missing state of the three needs changes.
- Effort S. Risk low.

### 8. Scale and stretch drags rebuild the model on every mouse move
- Problem: the gizmo sets `o.Size` and calls `_objects.Refresh(o)` per drag event (`Gizmo.cs:600-624`). `Refresh`
  rebuilds when `LookKey(o)` changed, and `LookKey` contains `o.Size` (`ObjectLayer.cs:29-30`). So every drag step
  reloads the model. That is heavy for pak models and street lamps (estimate: several ms per frame per object). This is
  already filed in `docs/test-findings.md:132`.
- Change: during a scale drag, scale the existing node (`Node.Scale`) and rebuild once in `EndGizmoDrag`, which
  already calls `_objects.Rebuild()` (`Gizmo.cs:714`).
- Effort M. Risk medium (boxes with UV tiling may look stretched until release; that is acceptable while dragging).

### 9. `RebuildSoon` redraws every pool synchronously
- Problem: `RebuildSoon` calls `RebuildPools()` first (`WaterLayer.cs:310-311`). That frees and recreates the meshes of
  every pool (`WaterLayer.cs:219-235`) and calls `PoolFloorOf` for each. `PoolFloor` samples up to 64 × 64 columns per
  rectangle, and each `FloorUnder` walks the blocker tiles (`PoolGizmo.cs:131-146`). A pool fill is often 10 to 40
  rectangles. This runs on the main thread after every dirt edit, undo or wall move, even when no pool is touched.
  Estimate: tens of ms per call on a level with large pools.
- Change: cache each pool's floor and mesh under `(group key, its rects, ShapeVersion, dirt version)`, and rebuild only
  the pools whose key changed.
- Effort M. Risk low.

### 10. The worker water pass resolves prefabs through a non-thread-safe dictionary
- Problem: the background pass runs `SceneExporter.WaterPixels` on cloned objects (`EditorScreen.cs:77-82`). It reads
  `o.Prefab`, which is `Prefabs.Get` (`PlacedObject.cs:27`), which falls back to `PakLibrary.Get`. That method writes
  `_prefabs[id] = new Prefab(...)` for a missing pak (`PakLibrary.cs:418-425`). `BuildPrefabs` assigns
  `_prefabs = new()` before filling it (`PakLibrary.cs:392`). The main thread uses the same dictionary. A concurrent
  write and read can corrupt a `Dictionary` and hang a thread. It is rare (only the first lookup of a missing pak id),
  but it is a hang, not a glitch.
- Change: resolve the prefab on the main thread. Cache it in `PlacedObject` (set in `Clone` and when `PrefabId`
  changes), or have `PixelJob` pass a `Prefab[]` beside the clones. Build `_prefabs` into a local and assign it last.
- Effort S to M. Risk low.

### 11. `WithZones` scans every object on every call
- Problem: `WithZones` runs `_objects.Objects.Where(o => o.Prefab?.Shape is Zone or Glow)`, then `BodiesOf`, and copies
  everything into a new Godot array on each call (`Aim.cs:167-173`). It is called from `SupportZ` (up to 4 times a frame
  while moving, `Moving.cs:136` via `HeldPoint`), from `Snapped` (`Picking.cs:68`), and from each grid-spike ray
  (`GridSpikes.cs:34`, up to 5 rays for about 40 dots per cell change).
- Change: cache the zone RIDs keyed on `ShapeVersion`, and append `exclude` to a copy only when it is non-null.
- Effort S. Risk low.

### 12. `DialogOpen` walks the whole UI tree every frame
- Problem: `_Process` calls `UpdateMouseMode` (`EditorScreen.cs:631`), which calls
  `_ui.FindChildren("*", "Window", true, false).Any(...)` (`EditorScreen.cs:568`). That is a recursive tree walk and
  an array allocation every frame.
- Change: count open dialogs. Increment where `Confirm` / `NeedsDialog` / `AcceptDialog` popups open, decrement on
  close. Or check `GetViewport().GuiGetFocusOwner()`'s window.
- Effort S. Risk low.

### 13. `UpdateIntersections` uploads shader arrays every frame
- Problem: called every frame (`Tools.cs:989`). It always calls `Neighbours` twice and sets four array uniforms of
  16 entries, even with nothing selected (`ObjectLayer.cs:333-363`). With a selection, it reads `GlobalTransform` of
  every box mesh in the level.
- Change: return early when `Selected` is empty and the last count was 0. Otherwise recompute only when `Version`
  (after #4, which also covers `UpdateTransform`) or the hover changed.
- Effort S. Risk low.

### 14. `AimedBall` scores every dirt sphere every frame
- Problem: `AimedTerrains` is part of the V cycle key, so `PickObject` calls it every frame. `AimedBall` is memoized
  per frame but still runs `StrokeDistance` over every stroke and loose ball, with `_dirt.Spheres.GetRange(...)` per
  stroke (`EditorScreen.Delete.cs:64-71`). On a map with many brush strokes that is thousands of distance evaluations
  per frame (estimate).
- Change: keep a per-stroke bounding box list keyed on the dirt version (SceneExporter already computes the same boxes,
  `SceneExporter.cs:150`). Skip strokes whose box, grown by 1.5 voxels, does not contain the hit point.
- Effort S to M. Risk low.

### 15. File-split leftovers and dead constants
- Problem:
  - Water-tool state lives in `Undo.cs`: `WaterDepthStep`, `_waterPool`, `PoolCap`, `PreviewCap`, `_fillTried`,
    `_waterStale`, `WaterShapeKey`, `ObjectsChanged` (`EditorScreen.Undo.cs:49-103`). The body of `WaterDepthStep` is
    indented by 12 spaces.
  - `SweptWater` and `LogWaterDots` are in `Tools.cs:84-140`; `SweptDirt` and `MakeDirt` in `EditorScreen.cs:505-540`.
  - `PreviewCap` (`Undo.cs:71`) is unused, and its doc ("the aim preview searches about 340 m²") is no longer true.
    `_fillTried` is only ever assigned `PoolCap` (`Undo.cs:72`, `WaterTool.cs:129`), so the hint at `Tools.cs:948`
    could use the constant.
- Change: move the water members to `WaterTool.cs`, the dirt sweep to a dirt file, and `ObjectsChanged` /
  `WaterShapeKey` to their own small file. Delete `PreviewCap` and `_fillTried`.
- Effort S. Risk none.

### 16. `WaterLayer.Pixels` survives only as a flag
- Problem: in production `Pixels` is only null-checked (`WaterLayer.cs:222`, `310`, `347`). Drawing uses
  `DrawPixels ?? Pixels`, and `DrawPixels` is always set. Only `SelfTests/EditorScreen.TestAim.cs:165`, `192` and
  `202` call it. The comment at `WaterLayer.cs:222` ("without the export's pass every body is drawn by Rebuild")
  describes the per-body path that was deleted.
- Change: delete `Pixels` and the null checks. Let TestAim build its own `SceneExporter{...}.WaterPixels()`, or expose
  a test helper. Fix the comment.
- Effort S. Risk low.

### 17. Export: pit check and tube filter still run per column
- Problem: the voxel export loop still reads the `UsePit` property per column, and it filters `tubes` before that
  skip: `var near = tubes.FindAll(...)` then `if (UsePit && ...) continue;` (`SceneExporter.cs:154-155`). `UsePit`
  scans all objects, and `Prefab` is a dictionary lookup. Fix 2 only covered the water-pixel loop (`L308`).
- Change: `bool usePit = UsePit;` before the loop, and do the pit `continue` before the `FindAll`.
- Effort S. Risk none.

### 18. `HandleToolInput` is still one 210-line method
- Problem: `EditorScreen.Tools.cs:588-798` handles every key and mouse button for every tool in one method. `Tools.cs`
  is still 1,036 lines. `UpdateHoverAndHint` (`Tools.cs:902-972`) is a second long per-tool switch.
- Change: a per-tool handler (`Dictionary<Tool, Func<InputEvent, bool>>` or one method per tool in the tool's own
  partial), with the shared keys (undo, snap, wheel, menus) handled first.
- Effort M. Risk medium (input order matters; the self-tests cover most of it).

### 19. Test hooks still inside production code, and a known-broken job in the table
- Problem: `_testLeftHeld` (`Placing.cs:194`, read in `Moving.cs:46`, `Placing.cs:21`, `204`, `SelectBox.cs:67`,
  `Tools.cs:488`), `_testSizeHeld` (`Tools.cs:44`, `54`), `_testZoopNow` (`Snapping.cs:233`, `246`) and `_previewSync`
  (`WaterTool.cs:121`) stay in shipping code paths. The `SelfTests/` files still compile into the editor as partials.
  `--test-tools` is documented as broken (`docs/handoff.md:75`) but still listed (`SelfTests/EditorScreen.Jobs.cs:61`).
- Change: one `IEditorInput` (mouse held, key held, now) with a real implementation and a test one; the tests swap it.
  Delete `--test-tools` and its method. Optionally exclude `SelfTests/**` from release builds via a `DefineConstants`
  switch.
- Effort M. Risk low.

### 20. Docs and comments point at files that no longer exist
- Problem: `docs/handoff.md:54` and `:75-77` refer to `EditorScreen.Test*.cs` and to "EditorScreen.cs ~line 970".
  `docs/test-findings.md:132` refers to `Handles.cs:500` and `Tools.cs:670`. 71 product-owner references remain in
  non-test code (most in `Gizmo.cs` 8, `SceneExporter.cs` 7, `ObjectLayer.cs` 5, `Tools.cs` 5), many of them dated.
- Change: update the paths in both docs. Remove the dated "PO 2026-12-xx" parts and keep the reason sentences.
- Effort S. Risk none.

## Smaller notes (not in the top 20)

- `Landscape.Load` sets `_grid = null` before loading the new grid. A water pass running then sees "no landscape". Keep
  the old grid until the new one is assigned.
- `_previewCancel` (`CancellationTokenSource`) is replaced without `Dispose()` (`WaterTool.cs:163`).
- `Crosshair._Draw` still allocates a `StyleBoxFlat` per redraw (`EditorScreen.cs:1006`).
- `PoolKey` is a string built with the record's `ToString()` on every frame a pool is selected (`PoolGizmo.cs:64`). An
  `int` hash is enough.
- `DirtAreas.Restore` has one caller (`SetState`) and could be inlined.
