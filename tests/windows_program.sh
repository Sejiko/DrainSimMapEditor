#!/bin/bash
# Stands in for the program in run_tests.sh on Windows (Git Bash): a program with a window has no output there, so its log file is printed.
# DSME_EXE: the program. Used by .github/workflows/release.yml.
log=$(mktemp); args=()
for a in "$@"; do case $a in /*) a=$(cygpath -w "$a") ;; esac; args+=("$a"); done
MSYS2_ARG_CONV_EXCL='*' "$(cygpath -u "$DSME_EXE")" --log-file "$(cygpath -w "$log")" "${args[@]}" > /dev/null 2>&1; rc=$?
cat "$log"; rm -f "$log"; exit $rc
