#!/bin/bash
# The editor as an MCP server (stdin / stdout), so that an AI can build levels: no window, your settings and level folder.
#   claude mcp add drainsim -- /path/to/DrainSimMapEditor/mcp.sh
#   ./mcp.sh --projects DIR    another level folder
# Needs a build (./play.sh makes one). README.md, "Let an AI build levels".
REPO=$(cd "$(dirname "$0")" && pwd)
GODOT=${GODOT:-$REPO/tools/Godot_v4.7.2-stable_mono_linux_x86_64/Godot_v4.7.2-stable_mono_linux.x86_64}
exec "$GODOT" --headless --quiet --no-header --path "$REPO/godot" -- --mcp "$@"
