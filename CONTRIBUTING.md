# Contributing

## Ideas
Open an [issue](https://github.com/Sejiko/DrainSimMapEditor/issues/new/choose) and explain it in detail; the form asks for what is
needed. Ideas that cannot be understood without asking back are closed.

## Code
1. **Open an issue first** and wait for a yes. Changes that nobody agreed on may be turned down, however good the code is.
2. Make your change in a copy of the repository on GitHub and send a pull request. Please don't publish a version of
   your own instead ([why](README.md#please-dont-split-it-into-many-versions)). Your change comes under the project's [license](LICENSE), GPL 3 or later.
3. Run `./run_tests.sh`. Everything has to pass.
4. Say in the pull request what you changed, how you tried it, and add a picture if it can be seen.

Never add files from DrainSim or from other people's levels. Models and textures need a license that allows sharing them, and a line in
[THIRD-PARTY.md](THIRD-PARTY.md) or the list it points to.

## Building from source
You need DrainSim (from Steam), [Godot 4.7.2, .NET edition](https://godotengine.org/download/archive/4.7.2-stable/), the
[.NET SDK 8.0 or newer](https://dotnet.microsoft.com/download) and git.

```bash
git clone https://github.com/Sejiko/DrainSimMapEditor.git
```

1. Start Godot and import `godot/project.godot`.
2. Build the C# project (the hammer icon), then press *Run*.

On Linux, `./play.sh` builds and starts the editor, and `./mcp.sh` starts the MCP server. Both expect Godot in `tools/`, or its path in
the variable `GODOT`.

How the code is laid out, DrainSim's scene format and what was found out about the game: [docs/handoff.md](docs/handoff.md).

## Releases (maintainer)
Set the version in `godot/project.godot`, then push a tag such as `v0.5.0`: GitHub builds both programs and publishes them
(and runs a part of the tests on Windows). *Actions › Release › Run workflow* does the same without publishing.
