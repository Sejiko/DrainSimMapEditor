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
  No Workshop map of another player is in this repository. The editor can open the ones on your own computer; to publish
  something with their work in it you need the maker's permission.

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
   (`Documents/DrainSimMapEditor/projects` by default); *Edit level* lists them, with search, sorting and
   folders (*••• > Move to folder*).
5. The mouse looks around (hold Alt to use it on the panels), W/A/S/D move, Space/Shift go up/down, Ctrl goes faster.
   Turn on *Place dirt*, then hold the left mouse button and sweep the crosshair over the ground to mark diggable dirt
   (only inside the blue map border; dirt placed over dirt gets one level top). Ctrl+Z / Ctrl+Y undo and redo, Ctrl+S saves; the
   editor also autosaves; *Esc > Earlier versions* loads an autosave or an older save. Prefer the old "hold right mouse to
   look"? It is under *Settings > Controls*.
   Building: *Tab* opens the prefabs (or keys 1-9 for the hotbar); the piece follows the crosshair, left click places it.
   Right click goes one step back (cancel, put the tool away, clear the selection), *Q* and a click for the toolbelt (move,
   rotate, scale, duplicate, delete, snap), the mouse wheel turns or resizes, *R* changes the type of the dirt and water
   tools, *E* opens the settings of what you aim at. *F* walks with gravity, *F* again flies. Every key can be changed under Settings › Keys. The keys for the current tool are listed at the top right (*H* hides them).
6. Press *Esc > Publish*: add a description and a preview picture, check the list, and export. In DrainSim,
   open the level editor, load the scene with your level's name and publish it from there.
   (*Esc > Preview in DrainSim's level editor* writes a copy named `<level>_preview` without the finishing steps; *Esc > Play in
   DrainSim* lets you test it in the game itself.)


## Let an AI build levels
The editor is also an [MCP](https://modelcontextprotocol.io) server: Claude Code, Claude Desktop or another AI program that
speaks MCP can make a level, place walls and objects, shape dirt, fill in water, check what is missing and look at pictures of the result.

From source (Linux, after a build; `./play.sh` makes one):
```bash
claude mcp add drainsim -- /path/to/DrainSimMapEditor/mcp.sh
```
With a downloaded release (on Windows `DrainSimMapEditor.exe`):
```bash
claude mcp add drainsim -- /path/to/DrainSimMapEditor.x86_64 --headless --quiet --no-header -- --mcp
```
Other programs ask for a command and its arguments: use the part after the first `--`. Add `--projects DIR` at the end for another level folder.

Then ask for what you want: *"Build a flooded farmhouse with two rooms under water."*
- It works on your saved levels, in the folder the editor uses. Every change is saved at once; *undo* takes changes back, and
  the level as it was before is under *Esc > Earlier versions*.
- **Close the level in the editor first.** While it is open there, the AI can look at it but not change it.
- Pictures need a desktop session with a graphics card. Everything else works without a window.
- It cannot delete levels, export, publish or play. Open the level in the editor, look it over, and press *F5*.
- Tried on Linux. Not tried on Windows yet.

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
