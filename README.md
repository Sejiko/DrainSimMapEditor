# DrainSimMapEditor

A standalone map editor for [DrainSim](https://store.steampowered.com/app/2963800/DrainSim/), for Linux and Windows.

It writes the same scene files as the game's built-in level editor, so maps made here open in the game like any other
editor map. The goal is to build maps faster and with more freedom than the in-game editor allows: terrain sculpting,
pre-filled water, puzzle gates and batch placement.

> **Status: early development.** The file formats are worked out and proven in game. The Godot editor has a start menu,
> setup page and level browser, shows DrainSim's seven base worlds with its own terrain look, lets you mark areas of diggable
> dirt, and exports a playable map. The plan for the full editor is in [docs/ui-spec.md](docs/ui-spec.md).

![Base world 2 in the editor](docs/images/godot_base_world_level2.jpg)

## How it works
- You point the editor at your DrainSim install folder once. Everything else (the level editor's scene folder, the game's
  models and textures) is found from there, on your own PC.
- Maps are saved into DrainSim's level editor folder (`SaveScenes`). Open them in the game's editor to test them,
  and publish them to the Steam Workshop from there.
- The editor ships **no game files**. Models and textures are read at runtime from your own DrainSim install. The only
  game-derived data in this repository are the height grids of the seven base worlds (see below); the editor draws them with its own textures.
  Workshop maps by other players are never read or copied; they only taught us how the scene format works.

## Repository contents
- `docs/handoff.md`: the reverse-engineered scene format, what has been proven in game, and the roadmap.
- `docs/ui-spec.md`: how the editor will look and work, and the order it is built in.
- `godot/data/landscapes/`: height data of DrainSim's seven editor base worlds (`Level` 1-7), 505 x 505 16-bit grids with their
  placement in `landscapes.json`. Only heights: no textures, models or other game files.

## Built with AI
More than 99% of this project, code and documentation alike, was written by AI (Claude, by Anthropic).
A human product owner sets the direction, decides what gets built, and tests every feature in the real game
before it counts as done.

## Requirements (running from source)
- **DrainSim** installed through Steam (the editor reads your install; it does not work without it)
- **Godot 4.7.2, .NET edition** ([download](https://godotengine.org/download/archive/4.7.2-stable/), the "Godot Engine - .NET" build)
- **.NET SDK 8.0 or newer** ([download](https://dotnet.microsoft.com/download))
- **git**
- Linux (x86_64) or Windows 10/11 (x64)

## Running from source
```bash
git clone https://github.com/Sejiko/DrainSimMapEditor.git
```
1. Start the Godot .NET editor and import `godot/project.godot`.
2. Build the C# project (the hammer icon, or *Project > Tools > C# > Build*), then press *Run*.
3. On first start, check the folders on the setup page (DrainSim is found automatically when possible) and press *Continue*.
4. *Create level*: enter a title, pick a base world, press *Create and open*. Your levels are kept in the project folder
   (`Documents/DrainSimMapEditor/projects` by default); *Edit level* lists them.
5. The mouse looks around (hold Alt to use it on the panels), W/A/S/D move, Space/Shift go up/down, Ctrl goes faster.
   Turn on *Place dirt*, then hold the left mouse button and sweep the crosshair over the ground to mark diggable dirt
   (only inside the blue map border; dirt placed on dirt stacks up). Ctrl+Z / Ctrl+Y undo and redo, Ctrl+S saves; the
   editor also saves automatically. Prefer the old "hold right mouse to
   look"? It is under *Settings > Controls*.
   Building: *Tab* opens the prefabs (or keys 1-9 for the hotbar); the piece follows the crosshair, left click places it.
   Right click goes one step back (cancel, put the tool away, clear the selection), *Q* and a click for the toolbelt (move,
   rotate, scale, duplicate, delete, snap), the mouse wheel turns or resizes, *R* changes the type of the dirt and water
   tools, *E* opens the settings of what you aim at. Double-tap *Space* to walk with gravity. The keys for the current tool are listed at the top right (*H* hides them).
6. Press *Finish level* (top right): add a description and a preview picture, check the list, and export. In DrainSim,
   open the level editor, load the scene with your level's name and publish it from there.
   (*Esc > Quick export* writes the level without the finishing steps, for quick tests in game.)


## Releases
Ready-to-run builds for **Linux** and **Windows** are on the
[Releases](https://github.com/Sejiko/DrainSimMapEditor/releases) page. Download the zip for your system, unpack it anywhere
and start `DrainSimMapEditor.exe` (Windows) or `DrainSimMapEditor.x86_64` (Linux). Keep the `assets` folder next to it.
No Godot or .NET install is needed.

Maintainers: pushing a tag such as `v0.1.0` builds both zips with GitHub Actions (`.github/workflows/release.yml`) and
publishes the release; *Actions > Release > Run workflow* builds them without publishing.

**Windows: the release `.exe` is not code-signed.** Windows SmartScreen will warn that it "protected your PC"
from an unrecognised app, and some antivirus tools may flag it as well. This is a common issue for small open-source tools
without a paid signing certificate. To run it anyway, click *More info* > *Run anyway*. If you would rather not,
build it yourself from source as described above.

**Linux:** after downloading, make the file executable (`chmod +x DrainSimMapEditor.x86_64`).

## Not affiliated
DrainSimMapEditor is a fan project. It is not made, endorsed or supported by Codepeas, the developers of DrainSim.
DrainSim and its content belong to their owners.
