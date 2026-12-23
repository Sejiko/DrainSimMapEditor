#!/bin/bash
# Starts the editor to play with it (builds first).
#   ./play.sh            as usual (your settings)
#   ./play.sh clean      like a first start: settings.json is moved aside (settings.json.bak-DATE), so the setup page,
#                        the interface size and later the tutorial question come again. Levels stay.
#   ./play.sh test       with its own, separate level folder ~/ux-test: your levels and settings.json stay untouched
#   ./play.sh tutorial   straight into the tutorial, in a new level "My first level" (your settings stay)
set -u
REPO=$(cd "$(dirname "$0")" && pwd)
GODOT=${GODOT:-$REPO/tools/Godot_v4.7.2-stable_mono_linux_x86_64/Godot_v4.7.2-stable_mono_linux.x86_64}

args=()
case "${1:-}" in
  clean) args+=(--clean-start) ;;   # the app moves settings.json aside itself
  test) mkdir -p "$HOME/ux-test"; args+=(--projects "$HOME/ux-test") ;;
  tutorial) args+=(--tutorial) ;;
  "") ;;
  *) sed -n 2,8p "$0"; exit 1 ;;
esac

(cd "$REPO/godot" && dotnet build -v q -nologo > /dev/null) || { echo "Build failed: cd godot && dotnet build"; exit 1; }
exec "$GODOT" --path "$REPO/godot" -- "${args[@]}" "${@:2}"
