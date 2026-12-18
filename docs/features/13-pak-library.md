# 13 Pak library: place models from the user's own cooked paks

- **Source:** PO, 2026-12-18 (after the Eldwick terrain research, `docs/handoff.md` "Pak import idea").
- **Type:** feature. **Approved and built 2026-12-18** (PO: "implement feature 13"). Stages 2-5 are in the editor;
  stage 1 (the game test) is still open: nothing here has been checked in the game yet.
- **Priority:** next big feature (V2). Replaces option C of [12 Custom assets V2](12-custom-assets-v2.md), which
  assumed DrainSim had no pak mounting: it has.
- **Depends on:** nothing new in the export schema (`MountedPaks` already exists in our base scene).

## Goal
The user adds `.pak` files they cooked themselves (for example a Fab pack cooked with Unreal Engine 5.6). The editor
checks each pak, lists its models, shows them **with the right orientation and a basic colour**, lets the user place
them like any other object, and on export lists the pak in the scene and copies it next to the scene file.

## Product owner decisions (2026-12-18)
- **Licence is the user's responsibility:** we ship no pak and share nothing; the user uploads the map. The editor shows
  a **hint** that using other people's content can be troublesome (Fab licence, other mappers' paks).
- **Must work:** model orientation and a basic colour. Exact materials are not needed.
- **Size is fine:** big paks are normal (Eldwick ships 2.5 GB). Show the size, don't limit it.
- **Requirement check:** a pak that the game would refuse is **rejected on import** with the reason.

## What the game does (QuietPak Selective Import 1.1.6, read from the game's strings)
- A scene lists paks by **file name** under `"MountedPaks"`; the game looks for them **beside the scene JSON**.
- It mounts a checked, filtered private copy and writes `Logs/QuietPakImportReport.txt` / `QuietPakImportBlocked.txt`.
- Accepted: a classic `.pak` (no IoStore `.utoc`/`.ucas`), **unencrypted** index and entries, compression none / Zlib /
  Gzip / Oodle, cooked **Windows** content of the **matching engine (UE 5.6.0 today)**, exactly **one content plugin**
  `…/Plugins/<Name>/` with exactly one `AssetRegistry.bin` at its root, every entry inside `Plugins/<Name>/Content/`,
  only `uasset umap uexp ubulk uptnl` files.
- Refused: config / binaries, `/Game` `/Engine` `/Script` `/Temp` `/Memory` roots, replacing existing content, case
  aliases or `..` in paths, a plugin root already owned by another imported pak (until a restart), memory-mapped bulk
  stored compressed. **Blueprint classes are not supported**: only static content (meshes, materials, textures).
- Placed models are ordinary StaticMeshActors with `"StaticMesh": "/Script/Engine.StaticMesh'/<Name>/<path>/SM_X.SM_X'"`
  (Eldwick: `/EldwickScenery/Groundwork/SM_Eldwick`).

## Design

### 1. Pak library (app level)
- Stored in `AppSettings` / `user://pak_library.json`: per pak its absolute path, file size, modified time, SHA-256
  (computed in the background), plugin name, engine version found, check result, and the model list (cache).
- **Paks are not copied into the library**: we only remember where they are (they can be many GB). A moved or deleted
  pak shows as "missing" with a "Locate…" button.
- UI: a "Paks" page reachable from the start screen and the editor's place menu: Add pak… (file dialog), list with
  name, size, status (ok / rejected + reason / missing), number of models, Remove (forgets it, deletes nothing).
- First add shows the licence hint once (and it stays as a line on the page):
  "Only use paks you may share. Fab assets and other mappers' paks have licences; publishing a map uploads the pak with
  it. You are responsible for what you upload."

### 2. Requirement check (reject like the game)
`PakCheck` (C#, port of `pak_index.py` without Oodle): reads the footer and index, never the whole file.
| check | reject message |
|---|---|
| pak version 11 (UE 5.x), index unencrypted, no encrypted entries | "Encrypted or unsupported pak: rebuild unencrypted with Unreal 5.6." |
| no `.utoc` / `.ucas` beside it is needed; the file is a `.pak` | "IoStore packages are not supported: cook to a classic .pak." |
| exactly one `Plugins/<Name>/AssetRegistry.bin`, every entry under `Plugins/<Name>/Content/` | "The pak must hold exactly one content plugin." |
| only uasset / umap / uexp / ubulk / uptnl | "The pak contains files the game refuses (config or code): <file>." |
| plugin name is not `Game`, `Engine`, `Script`, `Temp`, `Memory`, and no two library paks share it | "Plugin name <Name> is taken / reserved." |
| package headers are cooked, unversioned UE5, engine version 5.6 | "Cooked for Unreal <x>; DrainSim needs 5.6." |
| at least one StaticMesh package | "No models found (Blueprints are not supported by the game)." |
Compression: Zlib / Gzip / none are read; **Oodle** paks are accepted (the game reads them) but we can't decode the
models: they are listed and placed as **sized boxes** (bounds from the asset registry if present, else 1 m) with a note.

### 3. Model list
- From the asset registry (`AssetRegistry.bin`: asset path, class) or, if that fails, from the package headers
  (export class `StaticMesh`). Skip Blueprints and levels (listed as "not usable" in the pak's details).
- Each model gets a library prefab id `pak:<Name>:<path>` and appears in a place-menu group "Paks" (sub-group per pak),
  with a generated picture (rendered by us, `--render-icons` path, cached in `user://pak_cache/<hash>/`).

### 4. Reading a model (orientation + basic colour)
- Geometry from the cooked `StaticMesh`: LOD render data (position buffer, index buffer, sections) of the lowest LOD
  that is not empty: **LOD0 for classic meshes, the Nanite fallback mesh** for Nanite meshes (Eldwick's `SM_Deck`
  keeps a 264-vertex fallback in its `.uexp`). Normals from the tangent buffer, or computed flat if unread.
- **Orientation:** vertices are in Unreal local space (X forward, Y right, Z up, cm). They go through
  `WorldCoords.FromUnreal` like every other object, and the placed actor's rotation and scale use the same
  `PlacedObject` transform the export writes, so editor and game agree. The pivot is the mesh's own origin (not its
  box centre): export position = placed position, no offset.
- **Basic colour:** per section, the material slot's material (instance): first a `BaseColor`-like vector parameter;
  else the base-colour texture's smallest mip (BC1/BC3/BC7 decoded, or loaded via Godot's DXT/BPTC formats), averaged;
  else a neutral grey. Cached per material.
- Fallback when the mesh can't be read (Oodle, unknown layout): a box of the asset's bounds, marked "preview only".
- Results cached in `user://pak_cache/<pak hash>/` (mesh as Godot `.res`, colour, bounds) so big paks parse once.

### 5. Placing and saving
- Placed like a mesh prefab (Move / Rotate / Scale, snapping, selection, undo). Collision in the editor = the read mesh
  (trimesh) or its box.
- `level.json`: the object keeps `prefab = "pak:<Name>:<path>"` plus `pak = <file name>` and the pak's hash. A level
  whose pak is missing still opens: the objects show as red boxes "Pak missing: <file>" and are kept on save
  (as unknown prefabs are kept today).

### 6. Export
- `SceneExporter.WriteJson`: each used pak's **file name** goes into `"MountedPaks"` (only paks with placed objects).
- Each object becomes a StaticMeshActor with `/<Name>/<path>.<asset>`; Movable, collision `BlockAll` by default (an
  object setting can turn it off, as Eldwick's terrain uses NoCollision + water blockers).
- The pak is **copied beside the scene JSON** (SaveScenes and the test slot), skipped when a file with the same name and
  hash is already there; a different file with the same name asks before replacing. Copy runs in the background with
  progress (GBs).
- The Finish window lists the paks with their sizes ("Upload size about 2.6 GB").
- Water: pak models are not water blockers unless the object says so (the water sim's ground comes from the capture;
  test in game what a pak mesh does to the water).

## What was built (2026-12-18)
- `godot/scripts/Paks/`: `PakFile` (v11 index, full directory index, stored / Zlib / Gzip files), `UPackage` (cooked
  UE 5 package headers: names, imports, exports), `PakContent` (a plugin's packages by path), `PakMesh` (LOD0 or the
  Nanite fallback: positions, normals from the tangent buffer, indices, sections, material slots), `PakColors` (colour
  per material), `PakLibrary` (check, library file, mesh cache, prefabs, copy on export), `PakIcons` (menu pictures),
  `PakCli` (`--pak-check`, `--pak-add`, `--pak-library`), `PakWriter` (test paks).
- UI: start screen **Paks**, prefab menu **Manage paks...** / **+ Models from paks...**, a **Pak: &lt;plugin&gt;** group per
  pak under PAKS. The page (`Ui/PaksPanel.cs`) adds (licence hint first), checks again, locates a missing pak, removes.
- Read on the dev machine: all models of 4 Workshop paks (Winter Wonderland 16, Bucks Castle 27, Eldwick 112, Medieval
  Village 463), each in under 2 s. Shapes, turn and colours look right in the editor (textures' 1 x 1 mip: the autumn
  trees come out orange-brown).
- Export: StaticMeshActor at the object's pivot (the mesh origin), its rotation, scale = placed size / mesh size, no
  `Materials` (the pak's own), `BlockAll`; `MountedPaks` = the used paks' file names; the paks copied beside the scene in
  the background (skipped when size and time match). Finish window: paks with sizes, missing paks, the licence hint.
- **Changed from the plan:** the cache key is plugin + size + file time (a SHA-256 of a 2.5 GB pak takes too long);
  `level.json` keeps only the prefab id `pak:<Plugin>:<asset>` (the plugin finds the pak in the library); Oodle paks are
  accepted with 1 m boxes for files named `SM_*` and a note to cook with Zlib; the engine version can't be read from
  cooked (unversioned) packages, so the check is "package format -9, cooked, unversioned" plus pak version 11.
- Tests: `--test-paks` (33 checks: 12 reject rules, a good pak's model, box and colour, prefab and menu, a 90° turn
  stretched x2 drawn like the export, MountedPaks, the copy, a missing pak).

## Stages (each ends with tests and a PO check)
1. **Manual game test (before any code):** cook or take a small pak, copy it beside an exported scene, add it to
   `MountedPaks`, add one StaticMeshActor by hand, play. Read the game's import report. Confirms the folder rule,
   the asset path form, collision and how the water treats the mesh. (The PO provides the pak.)
2. **Library + check:** `PakCheck`, library page, reject messages, licence hint. Tests with small paks we write in
   tests (good one, encrypted flag, two plugins, config file, IoStore name, wrong engine version).
3. **Model list + boxes:** registry / header reading, place-menu group, sized boxes, export with `MountedPaks` and
   copy. Game test: a box-previewed model lands in the right place and turn.
4. **Real geometry + colour:** mesh reader (classic LOD0, Nanite fallback), colour from material, cache, pictures.
   Test: a model with an obvious front (arrow / letter) is turned the same in editor and game.
5. **Polish:** missing-pak handling, Locate…, Finish window sizes, background copy progress.

## Acceptance criteria
- A pak the game would refuse is rejected on Add with a message naming the rule.
- A valid pak's models appear in the place menu; a placed model has the same position, turn and scale in game as in
  the editor (checked with an asymmetric model in all three axes).
- Every readable model shows its shape with a basic colour per section; unreadable ones show a sized box.
- Export lists exactly the used paks in `MountedPaks` and copies them beside the scene JSON; nothing is copied for
  unused paks; the game's import report shows the pak accepted.
- A level whose pak went missing opens, keeps the objects, and says which pak is missing.
- The licence hint is shown before the first pak is added.

## Tests
- `--test-paks` (built): generated paks for each reject rule + one good pak; place, draw, export, copy, missing pak.
- Mesh reader unit check against the dev tool (`mesh_vertices.py`) bounds on a few Workshop paks (dev machine only;
  no Workshop content in the repo).

## Risks and open questions
- **Mesh layout across engine versions:** the reader is tied to UE 5.6; a game update to 5.7 needs re-checking (and
  users must re-cook their paks anyway).
- **Nanite-only meshes** without a fallback: boxes only.
- **Material colours** from complex master materials may be wrong; acceptable for "basic colour" (PO).
- **Two maps with the same plugin name** in one game session: the game refuses the second until restart; the library
  refuses duplicate names but can't see other people's maps.
- Does the Workshop upload take paks from the scene folder automatically? Eldwick's item has them, so very likely;
  confirm in stage 1.
- Does the game need `MountedPaks` before the actors that use them? (order in the JSON; Eldwick lists them at the end.)
