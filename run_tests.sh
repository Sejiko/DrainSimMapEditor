#!/bin/bash
# Runs the editor's self-tests (the --test-* flags with PASS / FAIL checks) side by side, each in its own Godot window.
# Usage: ./run_tests.sh [--no-build] [test ...]      e.g. ./run_tests.sh round1 build
# Tests: round1 round2 build pipe delete wheel controls water-sweep dirt-delete rename brush gizmo (default: all of them).
# Logs and screenshots go to $DSME_TEST_OUT (default: a new folder under /tmp). delete and wheel run on a copy of
# the "test" level from the projects folder in settings.json (or $DSME_TEST_MAP); without it they are skipped.
# Exit code: 0 when every test passed.
set -u
REPO=$(cd "$(dirname "$0")" && pwd)
GODOT=${GODOT:-$REPO/tools/Godot_v4.7.2-stable_mono_linux_x86_64/Godot_v4.7.2-stable_mono_linux.x86_64}
ALL="round1 round2 build pipe delete wheel controls water-sweep dirt-delete rename brush gizmo"

build=1
tests=()
for a in "$@"; do
  case $a in
    --no-build) build=0 ;;
    -h|--help) sed -n 2,7p "$0"; exit 0 ;;
    *) tests+=("$a") ;;
  esac
done
[ ${#tests[@]} -eq 0 ] && read -ra tests <<< "$ALL"

OUT=${DSME_TEST_OUT:-$(mktemp -d /tmp/dsme-tests.XXXXXX)}
mkdir -p "$OUT"
start=$(date +%s.%N)

if [ $build = 1 ]; then
  (cd "$REPO/godot" && dotnet build -v q -nologo > "$OUT/build.log" 2>&1) || { cat "$OUT/build.log"; echo "BUILD FAILED"; exit 1; }
fi

# the level delete and wheel run on (the product owner's "test" map, copied so the test can't change it)
map=${DSME_TEST_MAP:-}
if [ -z "$map" ]; then
  settings=$HOME/.local/share/godot/app_userdata/DrainSimMapEditor/settings.json
  pd=$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1])).get("projects_dir",""))' "$settings" 2>/dev/null)
  [ -n "$pd" ] && map=$pd/test
fi

run() {   # one test in its own window; writes $OUT/<test>.log and $OUT/<test>.time
  local t=$1 d=$OUT/$1 args
  mkdir -p "$d/projects"
  case $t in
    round1|round2|build|pipe) args=(--level 0 "--test-$t" "$d/shots") ;;
    delete|wheel|rename) cp -r "$map" "$d/map"; args=(--open "$d/map" "--test-$t") ;;
    *) args=(--level 0 "--test-$t") ;;
  esac
  local s=$(date +%s.%N)
  timeout 180 "$GODOT" --path "$REPO/godot" -- --projects "$d/projects" "${args[@]}" > "$OUT/$t.log" 2>&1
  echo $? > "$OUT/$t.rc"
  echo "$(date +%s.%N) - $s" | bc > "$OUT/$t.time"
}

ran=()
for t in "${tests[@]}"; do
  case " $ALL " in *" $t "*) ;; *) echo "unknown test: $t (known: $ALL)"; exit 2 ;; esac
  if [[ $t == delete || $t == wheel || $t == rename ]] && [ ! -f "$map/level.json" ]; then
    echo "$t: skipped (no test level at '$map'; set DSME_TEST_MAP to a level folder)"; continue
  fi
  run "$t" &
  ran+=("$t")
done
wait

failed=0
for t in "${ran[@]}"; do
  log=$OUT/$t.log; rc=$(cat "$OUT/$t.rc")
  pass=$(grep -c '^PASS' "$log"); fails=$(grep -c '^FAIL' "$log")
  if [ "$rc" = 124 ]; then verdict="TIMEOUT"
  elif [ "$fails" -gt 0 ] || [ "$rc" != 0 ] || grep -qE 'CRASHED|Unhandled exception|System\.[A-Za-z]+Exception' "$log"; then verdict="FAIL"
  elif [ "$pass" -gt 0 ] || grep -q 'ALL PASS' "$log"; then verdict="ok"
  else verdict="FAIL (no checks ran)"; fi
  [ "$verdict" != ok ] && failed=$((failed + 1))
  printf "%-12s %-8s %5.1f s  %3d passed, %d failed\n" "$t" "$verdict" "$(cat "$OUT/$t.time")" "$pass" "$fails"
  [ "$verdict" != ok ] && grep -E '^FAIL|CRASHED|Exception' "$log" | head -5 | sed 's/^/    /'
done
printf "%d of %d failed, %.1f s in all. Logs: %s\n" "$failed" "${#ran[@]}" "$(echo "$(date +%s.%N) - $start" | bc)" "$OUT"
[ $failed = 0 ]
