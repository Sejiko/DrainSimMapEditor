# DrainSim Map Editor

Build your own levels for [DrainSim](https://store.steampowered.com/app/2963800/DrainSim/), faster and with more freedom than in
the game's own level editor. For Windows and Linux, free.

![A flooded basin next to a barn, built in the editor](docs/images/editor.jpg)

- **Build** with walls, floors, windows, doors, ramps and more than 100 props that snap together.
- **Fill in water** with one click: the editor finds out how far it reaches and how deep it gets.
- **Shape dirt** that players can dig away.
- **Play** your level in DrainSim with F5, then **publish** it to the Steam Workshop from the game.
- A **tutorial** shows you everything step by step, with examples to try things on.

You need DrainSim from Steam. The editor contains no files of the game.

> **Good to know**
> - This is a fan project. It is **not affiliated with, endorsed or supported by Codepeas**, the makers of DrainSim.
> - **It was mostly built with AI** (Claude, by Anthropic): almost all of the code and the documentation. A human decides what gets
>   built and tries it out in the real game. Expect a mistake here and there, and please [report it](#ideas-and-bugs).

## Install

Get the newest version from the **[Releases page](https://github.com/Sejiko/DrainSimMapEditor/releases/latest)**. There is
nothing else to install.

### Windows
1. Download the file ending in `-windows.zip`.
2. Right-click it, choose *Extract all*, and pick a folder.
3. Start `DrainSimMapEditor.exe`. Keep it together with the other files in its folder.

Windows may say that it "protected your PC", because the program is not signed (a certificate costs money every year). Click
*More info*, then *Run anyway*.

### Linux
1. Download the file ending in `-linux.zip` and unpack it.
2. Start it:
   ```bash
   chmod +x DrainSimMapEditor.x86_64 && ./DrainSimMapEditor.x86_64
   ```

### First start
The editor looks for DrainSim by itself. If it does not find it, choose the game's folder on the settings page. Then click
**Tutorial**: in a few minutes you have your first small level.

To **update**, unpack the new version over the old one or into a new folder. Your levels and settings are kept somewhere else.

## Where your files are

| | Windows | Linux |
|---|---|---|
| Your levels | `Documents\DrainSimMapEditor\projects` | `~/Documents/DrainSimMapEditor/projects` |
| Settings, logs, model library | `%APPDATA%\Godot\app_userdata\DrainSimMapEditor` | `~/.local/share/godot/app_userdata/DrainSimMapEditor` |

- **Reset the settings:** close the editor and delete `settings.json` in the settings folder.
- **Uninstall:** delete the folder you unpacked and the settings folder. Delete the levels folder only if you do not want your levels
  any more.

(On Windows, paste the path into the address bar of the Explorer.)

## Let an AI build levels (MCP server)

The editor is also an [MCP](https://modelcontextprotocol.io) server. Claude Code, Claude Desktop and other AI programs that speak
MCP can make levels with it: place walls and objects, shape dirt, fill in water, check what is missing, and look at pictures of the
result.

**Claude Code**, on Windows and on Linux (use your own path):
```bash
claude mcp add drainsim -- "C:\Games\DrainSimMapEditor\DrainSimMapEditor.exe" --headless --quiet --no-header -- --mcp
```
```bash
claude mcp add drainsim -- /home/you/DrainSimMapEditor/DrainSimMapEditor.x86_64 --headless --quiet --no-header -- --mcp
```

**Claude Desktop** and most other programs take it as an entry in their settings file:
```json
{
  "mcpServers": {
    "drainsim": {
      "command": "C:\\Games\\DrainSimMapEditor\\DrainSimMapEditor.exe",
      "args": ["--headless", "--quiet", "--no-header", "--", "--mcp"]
    }
  }
}
```

Then ask for what you want, for example: *"Build a flooded farmhouse with two rooms under water."*

- **Close the level in the editor first.** While it is open there, the AI can look at it but not change it.
- The AI works on your saved levels. It can undo its changes, and the level as it was before is under *Esc › Earlier versions*.
- It cannot delete, publish or play levels. That stays with you.

## Ideas and bugs

Everything goes through the [issues](https://github.com/Sejiko/DrainSimMapEditor/issues/new/choose).

**You have an idea? Please explain it in detail.** Write it so that someone who has never talked to you could build it:
1. **What you are building**, and why.
2. **What you do today**, step by step, and where it gets slow or annoying.
3. **What should happen instead**: what you press, what you see, what comes out.
4. **Pictures**, a sketch, or another program that does it well.

One idea per issue. "Make snapping better" cannot be built. "When I hold a wall next to a window, it should line up with the top
of the window" can.

**Something is broken?** Say how to repeat it, which version you have (at the bottom of the start page), and add a picture or the level.

## Do I need a fork?

No, please don't make your own version: several half-finished editors would help nobody. Bring your idea or your change here, so
that everyone gets it. [CONTRIBUTING.md](CONTRIBUTING.md) says how.

## License

[DrainSimMapEditor License](LICENSE), in short:
- You may use the editor for free, for anything, and read and change the code for yourself.
- You may send changes back to this project.
- You may not publish the editor or your own version of it elsewhere, or sell it.
- **Your levels are yours.**

This is not an open source license: the code is public so that you can see what the program does and help to improve it.

The 3D models, textures and other parts made by other people keep their own licenses: [THIRD-PARTY.md](THIRD-PARTY.md).
DrainSim and its content belong to their owners. Levels made by others belong to their makers: ask them before you publish something
with their work in it.
