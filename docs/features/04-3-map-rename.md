# 04-3 Map renaming (make it findable, also inside the editor)

- **Source:** Fixes.md 4.3
- **Type:** feature (mostly UI; the rename logic exists)
- **Priority:** medium

## Product owner input (2026-12-15)
Did not know renaming exists. So the gap is discoverability, plus renaming from inside the editor.

## Current behaviour
- **Level browser:** card menu (⋮) > Rename (`Ui/BrowserScreen.cs:90`, `:134`) calls
  `LevelProject.Rename` (`LevelProject.cs:243`): new title, the **folder moves** to the new slug, so the
  **export scene name follows** (`SceneName` = folder name, `EditorScreen.cs:336`). The project `Id` (GUID)
  stays.
- **Inside the editor:** Map settings > Title (`EditorScreen.MapSettings.cs:40-44`) changes the title only;
  the folder and scene name stay ("The project folder stays projects/<name>").
- Finish says "rename the level in the level browser to change it" (`EditorScreen.Finish.cs:75`).

## Change
1. **Browser:** a visible rename on each card (pencil button, or double-click on the title) in addition to the
   ⋮ menu entry.
2. **Map settings:** next to Title a **"Rename level…"** button that does the full rename (title, folder,
   scene name) with the same `LevelProject.Rename`; the Title field keeps meaning "title only". The text under
   it shows the current folder/scene name and what Rename changes.
3. Renaming while the level is open: save first; after the folder move update everything that holds the path
   (project folder, autosave target, thumbnail/preview/backups paths, window title `App.cs:201`, Finish texts).
4. References that must survive: `Id` unchanged (owner marks `<scene>.dsme` use it, so "Replace scene?" logic
   keeps working); test slot export is unaffected (it uses the slot's own scene name).
5. The old exported scene in SaveScenes keeps the old name. After a rename of an exported level, say so once:
   "DrainSim's editor still has the old scene <old>; the next export writes <new>." (Optional later: offer to
   rename/delete the old scene files; that touches game files, so ask the product owner first.)

## Acceptance criteria
- Rename from the browser card (without the ⋮ menu) and from Map settings.
- After rename + save + close + reopen: title, folder and scene name are the new ones; `Id` is unchanged.
- Export after rename writes `<new>.json` and owner mark; no "Replace scene?" prompt for a free new name.

## Tests
- Self-test on a copy in a temp `--projects` folder: rename an open level, save, reload, check title,
  folder, `Id`, `SceneName`.

## Done (2026-12-15)
- Browser card: a "Rename" button next to the title (the ✎ glyph is not in the UI font), same prompt as the ••• entry.
- Map settings: under Title "Title only. Folder and scene name: <name>" and a **Rename level…** button
  (`EditorScreen.RenameLevel`): saves, `LevelProject.Rename` moves the folder, then the HUD title / folder line and the
  window title update. Every project path is derived from `Folder`, so autosave, thumbnail, preview and backups follow.
  After renaming an exported level the status says the old scene stays in DrainSim and the next export writes the new one.
- Finish text points to Map settings > Rename level.
- Self-test `./run_tests.sh rename` (on a copy of the "test" level): folder, scene name, HUD, reload with same Id, paths.
- Not done: renaming / deleting the old exported scene files (touches game files; ask first).
