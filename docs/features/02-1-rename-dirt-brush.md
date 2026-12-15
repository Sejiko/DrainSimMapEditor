# 02-1 Rename "Dirt sphere" to "Dirt brush"

- **Source:** Fixes.md 2.1
- **Type:** fix (text only)
- **Priority:** low effort, do early

## Change
Every user-visible "sphere" that means the brush tool becomes "brush". Blob stays "Dirt blob".

| where | today | new |
|---|---|---|
| `EditorScreen.Tools.cs:188` tool label | "Tool: Dirt sphere" | "Tool: Dirt brush" |
| `EditorScreen.Tools.cs:688` `DirtModeName` | "Sphere" | "Brush" (status "Dirt: Brush", paint strip) |
| `EditorScreen.Tools.cs:283-287` key list | "mode: area / sphere / block / blob" (4 lines) | "mode: area / brush / block / blob" |
| `EditorScreen.Tools.cs:551` status | "Sphere size … m" | "Brush size … m" |
| `EditorScreen.Tools.cs:1737` crosshair hint | "Hold: paint dirt, sphere … m wide" | "Hold: paint dirt, brush … m wide" |
| `Objects/Prefabs.cs:135` prefab name | "Dirt sphere" | "Dirt brush" (keep "sphere" in its hint so the prefab search still finds it) |
| `EditorScreen.Finish.cs:294` | "… area(s), … sphere(s)" | count strokes and blobs: "… areas, … brush strokes, … blobs" (today it counts every ball of a stroke) |
| `EditorScreen.Finish.cs:299` | "dirt sphere(s) float above the ground" | "brush dirt or blobs float above the ground" |
| `EditorScreen.cs:402` Clear dirt | "Remove all dirt areas and spheres?" | "Remove all dirt (areas, blocks, brush strokes, blobs)?" |
| `EditorScreen.Handles.cs:576` paint strip | size suffix for the sphere mode | same text, mode name from `DirtModeName` |
| docs | `docs/handoff.md` (Dirt modes), `docs/map-creation-test.md:50,268,278`, `docs/ui-spec.md` | "brush" |

## Keep unchanged (compatibility)
- Prefab id `dirt_sphere` (saved in hotbars in `settings.json` and in levels).
- `level.json` key `dirt.spheres` and the `Sphere` record (format 1).
- Command-line flag `--sphere`.
- Recommended but optional: rename the internal enums `Tool.DirtSphere` and `PrefabKind.DirtSphere` to
  `DirtBrush` so code and UI use one word (internal only; no data uses the enum names; check with a build).

## Acceptance criteria
- `grep -ri "sphere"` over user-visible strings finds no tool name left (test code and internal names excepted).
- Old projects and settings still load; the hotbar slot with `dirt_sphere` shows "Dirt brush".
- `./run_tests.sh` passes as before.
