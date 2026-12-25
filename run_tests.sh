#!/bin/bash
# Runs the editor's self-tests (the --test-* flags with PASS / FAIL checks) side by side, each in its own Godot window.
# Usage: ./run_tests.sh [--no-build] [-j N] [test ...]      e.g. ./run_tests.sh round1 build
# At most N run at once (default 10, fewer on a small computer), the slowest first. fit and snap-feel run as three parts each.
# Tests: round1 round2 round3 round4 round5 round6 round7 round8 round9 round10 round11 round12 round13 fit build pipe delete wheel controls water-sweep dirt-delete rename brush gizmo aim terrain block-snap snap-feel paks import crumble mcp settings (default: all of them).
# Logs and screenshots go to $DSME_TEST_OUT (default: a new folder under /tmp). delete and wheel run on a copy of
# the "test" level from the projects folder in settings.json (or $DSME_TEST_MAP); without it they are skipped.
# Exit code: 0 when every test passed.
set -u
REPO=$(cd "$(dirname "$0")" && pwd)
GODOT=${GODOT:-$REPO/tools/Godot_v4.7.2-stable_mono_linux_x86_64/Godot_v4.7.2-stable_mono_linux.x86_64}
# a released program instead of the source: DSME_PROGRAM=path/to/DrainSimMapEditor.exe (used by .github/workflows/release.yml)
if [ -n "${DSME_PROGRAM:-}" ]; then PROGRAM=("$DSME_PROGRAM"); GAME=1; else PROGRAM=("$GODOT" --path "$REPO/godot"); fi
ALL="round1 round2 round3 round4 round5 round6 round7 round8 round9 round10 round11 round12 round13 fit build pipe delete wheel controls water-sweep dirt-delete rename brush gizmo aim terrain block-snap snap-feel paks import crumble mcp settings"

build=1; [ -n "${DSME_PROGRAM:-}" ] && build=0
tests=()
jobs=$(( $(nproc) / 3 )); [ $jobs -gt 10 ] && jobs=10; [ $jobs -lt 2 ] && jobs=2
while [ $# -gt 0 ]; do
  case $1 in
    --no-build) build=0 ;;
    -j) jobs=$2; shift ;;
    -h|--help) sed -n 2,8p "$0"; exit 0 ;;
    *) tests+=("$1") ;;
  esac
  shift
done
[ ${#tests[@]} -eq 0 ] && read -ra tests <<< "$ALL"
# the slowest first, so none of them starts when the others are done
SLOW="build wheel round7 round2 controls round6 round5 fit snap-feel pipe mcp round3"
first=(); rest=()
for t in $SLOW; do [[ " ${tests[*]} " == *" $t "* ]] && first+=("$t"); done
for t in "${tests[@]}"; do [[ " $SLOW " == *" $t "* ]] || rest+=("$t"); done
tests=("${first[@]}" "${rest[@]}")

OUT=${DSME_TEST_OUT:-$(mktemp -d /tmp/dsme-tests.XXXXXX)}
mkdir -p "$OUT"
start=$(date +%s.%N)

if [ $build = 1 ]; then
  (cd "$REPO/godot" && dotnet build -v q -nologo > "$OUT/build.log" 2>&1) || { cat "$OUT/build.log"; echo "BUILD FAILED"; exit 1; }
fi

# the level delete and wheel run on (the product owner's "test" map, copied so the test can't change it)
map=${DSME_TEST_MAP:-$REPO/tests/level}   # a fixed level in the repo (was the PO's own "test" map, which changes)

game=(); if [ -n "${GAME:-}" ]; then mkdir -p "$OUT/game/steamapps/common/DrainSim"; touch "$OUT/game/steamapps/common/DrainSim/DrainSim.exe"; game=(--game "$OUT/game/steamapps/common/DrainSim"); fi   # a PC without DrainSim: an empty stand-in
run() {   # one test in its own window; writes $OUT/<test>.log and $OUT/<test>.time
  local t=$1 d=$OUT/$1 args
  rm -rf "$d"   # a folder of an earlier run (rename found its own level there)
  mkdir -p "$d/projects"
  case $t in
    settings) args=(--level 0 --test-settings "$d/shots") ;;
    mcp) args=(--level 0 --test-mcp "$d/shots") ;;
    round3|round4|round5|round6|round7|round8|round9|round10|round11|round12|round13) args=(--create-level "Round 3:0" "--test-$t" "$d/shots") ;;   # a saved level: the publish page needs one
    round1|round2|build|pipe|crumble) args=(--level 0 "--test-$t" "$d/shots") ;;
    fit-[123]) args=(--create-level "Round 3:0" --test-fit "$d/shots" --part "${t##*-}") ;;
    snap-feel-[123]) args=(--level 0 --test-snap-feel --part "${t##*-}") ;;
    delete|wheel|rename) cp -r "$map" "$d/map"; args=(--open "$d/map" "--test-$t") ;;
    *) args=(--level 0 "--test-$t") ;;
  esac
  local s=$(date +%s.%N)
  timeout ${DSME_TIMEOUT:-180} "${PROGRAM[@]}" -- "${game[@]}" --projects "$d/projects" "${args[@]}" > "$OUT/$t.log" 2>&1
  echo $? > "$OUT/$t.rc"
  awk "BEGIN { print $(date +%s.%N) - $s }" > "$OUT/$t.time"
}

ran=()
for t in "${tests[@]}"; do
  case " $ALL " in *" $t "*) ;; *) echo "unknown test: $t (known: $ALL)"; exit 2 ;; esac
  if [[ $t == delete || $t == wheel || $t == rename ]] && [ ! -f "$map/level.json" ]; then
    echo "$t: skipped (no test level at '$map'; set DSME_TEST_MAP to a level folder)"; continue
  fi
  parts=("$t"); [[ $t == snap-feel || $t == fit ]] && parts=("$t-1" "$t-2" "$t-3")
  for p in "${parts[@]}"; do
    while [ "$(jobs -rp | wc -l)" -ge "$jobs" ]; do wait -n; done
    run "$p" &
    ran+=("$p")
  done
done
wait

verdict_of() {   # ok, FAIL or TIMEOUT for one finished test
  local log=$OUT/$1.log rc=$(cat "$OUT/$1.rc")
  if [ "$rc" = 124 ]; then echo TIMEOUT
  elif grep -q '^FAIL' "$log" || [ "$rc" != 0 ] || grep -qE 'CRASHED|Unhandled exception|System\.[A-Za-z]+Exception' "$log"; then echo FAIL
  elif grep -qE '^PASS|ALL PASS' "$log"; then echo ok
  else echo "FAIL (no checks ran)"; fi
}
# many windows at once can starve one of frames (a missed click, a limit in milliseconds): the failed ones run once more,
# three at a time, and what still fails a third time alone; only that counts
retried=()
for round in 3 1; do
  again=()
  for t in "${ran[@]}"; do [ "$(verdict_of "$t")" = ok ] || again+=("$t"); done
  [ ${#again[@]} -eq 0 ] && break
  for t in "${again[@]}"; do
    while [ "$(jobs -rp | wc -l)" -ge "$round" ]; do wait -n; done
    [ "$round" = 3 ] && cp "$OUT/$t.log" "$OUT/$t.first.log"
    run "$t" &
  done
  wait
  for t in "${again[@]}"; do [ "$(verdict_of "$t")" = ok ] && retried+=("$t"); done
done

failed=0
for t in "${ran[@]}"; do
  log=$OUT/$t.log; rc=$(cat "$OUT/$t.rc")
  pass=$(grep -c '^PASS' "$log"); fails=$(grep -c '^FAIL' "$log")
  verdict=$(verdict_of "$t")
  [[ " ${retried[*]} " == *" $t "* ]] && verdict="ok"; flaky=""; [[ " ${retried[*]} " == *" $t "* ]] && flaky="  (failed once with all windows open, passed when repeated: $t.first.log)"
  [ "$verdict" != ok ] && failed=$((failed + 1))
  printf "%-12s %-8s %5.1f s  %3d passed, %d failed%s\n" "$t" "$verdict" "$(cat "$OUT/$t.time")" "$pass" "$fails" "$flaky"
  [ "$verdict" != ok ] && grep -E '^FAIL|CRASHED|Exception' "$log" | head -5 | sed 's/^/    /'
done
printf "%d of %d failed, %.1f s in all. Logs: %s\n" "$failed" "${#ran[@]}" "$(awk "BEGIN { print $(date +%s.%N) - $start }")" "$OUT"
grep -lq "llvmpipe" "$OUT"/*.log 2>/dev/null && echo "WARNING: Godot drew on llvmpipe (software, no GPU): tests run at low fps. NVIDIA driver/kernel module mismatch? nvidia-smi tells." 
[ $failed = 0 ]
