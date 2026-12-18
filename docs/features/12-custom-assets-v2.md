# 12 Custom assets (V2, planning only)

- **Source:** Fixes.md 12 "Future Development – Version 2"
- **Type:** planning. **Not part of the current fixes; do not implement.**
- **Priority:** later

## Constraints (handoff)
- The export writes DrainSim scene files: actors reference the **game's own** meshes and blueprints
  (`/Engine/BasicShapes/Cube`, `BP_…`, `SM_…`). The game loads cooked assets from its paks; a scene file cannot
  bring a new mesh or texture (story levels cannot even be loaded through `CustomLevel`; a mounted `.pak` is
  probably needed, and we ship no Oodle compressor).
- Project rule: no game assets and no other players' content are shipped or copied.
- Materials are limited to the game's materials (`Prefabs.Materials`); the editor's look-alike models are
  editor-only stand-ins (`AssetModels`), not exported.

## What "custom assets" can mean
| kind | in game? | notes |
|---|---|---|
| **A. User prefabs / kits**: save a group of placed objects (e.g. a pump house) and place it again | yes, it is made of game actors | references by prefab id, relative transforms, materials, settings; works with today's export |
| **B. Editor-only reference models** (glTF import): show a model as a guide while building | no | exported like `NotInGame` helpers (nothing), clearly marked |
| **C. Real custom meshes/textures in the game** | yes, through paks (2026-12-18) | DrainSim mounts a scene's `MountedPaks` itself: see [13 Pak library](13-pak-library.md) |

## Recommendation
V2 "custom assets" = **A (user prefabs)**, optionally **B** as a building aid. C only if DrainSim adds mod
support.

## Plan for A (to refine later)
- Library folder next to the projects (`~/Documents/DrainSimMapEditor/library/<name>.json` + icon), shared by
  all levels; versioned format.
- Save: selection -> pivot (centre of the bottom of its box, or a chosen point), objects with transforms
  relative to it, materials, game settings, water-blocking flags; dirt areas once 07-1 makes them editable.
- Place: like a prefab in the menu (own "My prefabs" group, hotbar slots), Move/Rotate/Scale as a group
  (uniform scale only; non-uniform scale of turned children is not a box any more), snapping like pieces.
- After placing: plain objects (no link to the library) for V2; "linked instances" updated from the library are
  a later option.
- Persistence: unknown prefab ids are kept unread (as `LevelProject` does today), so a library made with a newer
  editor does not break older ones.

## Questions for the product owner (later)
- A, B or both? Linked instances needed?
- Share libraries between people (export/import a file)?
