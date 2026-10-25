#!/usr/bin/env bash
# Staging's PASS records (~/stage-results), pruned after each stage (stage.sh): the 100 most recent are kept, and so is every
# record of a commit production ran lately — its last ten in ~/deploy-state/production.history, and the one
# ~/deploy-state/production.commit names (even as "unknown <commit>"). The gate needs them to roll back, and
# prune-images.sh keeps their images only while they exist: the same ten commits for both. Counted alone, a busy fortnight
# of stages deleted them — the oldest first, the legacy records and their copies (mtime kept) before all (review P4.6
# round 4).
# Usage: prune-records.sh   (environment, tests: STAGE_RESULTS, DEPLOY_STATE)
set -euo pipefail

results="${STAGE_RESULTS:-$HOME/stage-results}"
state="${DEPLOY_STATE:-$HOME/deploy-state}"

production="$({ tail -n 10 "$state/production.history" 2> /dev/null || true; sed 's/^unknown //' "$state/production.commit" 2> /dev/null || true; } \
  | grep -E '^[0-9a-f]{40}$' | sort -u || true)"
{ ls -1t "$results"/*.json 2> /dev/null || true; } | tail -n +101 | while read -r record; do
  name="$(basename "$record")"
  if grep -qxF -- "${name%%.*}" <<< "$production"; then
    continue
  fi
  rm -f -- "$record"
done
