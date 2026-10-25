#!/usr/bin/env bash
# The load runs' reports (~/load-reports/<UTC stamp>/, written by load.sh): the 20 most recent are kept, and so is every one
# the documents cite as evidence — docs/*.md names it by its stamp (THIET-KE-P4 §12.2: V12, V8, the bus outage, V13, V9).
# Counted alone, a few weeks of runs deleted the evidence the design rests on (review P4.6 round 5). Only directories named
# like the ones load.sh creates are ever removed.
# Usage: prune-load-reports.sh <reports directory> <documents directory>
set -euo pipefail

reports="$1"
docs="$2"
cited="$({ grep -rhoE '[0-9]{8}T[0-9]{6}Z' --include='*.md' "$docs" 2> /dev/null || true; } | sort -u)"
find "$reports" -mindepth 1 -maxdepth 1 -type d -regextype posix-extended -regex '.*/[0-9]{8}T[0-9]{6}Z' -printf '%f\n' |
  sort -r | tail -n +21 | while read -r old; do
    if ! grep -qxF -- "$old" <<< "$cited"; then
      rm -rf -- "${reports:?}/$old"
    fi
  done
