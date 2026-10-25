# Defines record_production and restore_production_records, the record of what production runs — sourced, never run:
# tools/vps.sh's deploy and rollback send this file's text to the VPS, where the deploy checkout may be an older commit's,
# without it.
#   record_production "unknown <commit>"   before the deploy checkout moves: no commit a client can be paired with
#   record_production <commit>             once deploy.sh went through
# For a commit, also:
#   - production.history gets it as its last line, once: a commit deployed again moves to the end instead of taking a second
#     line — ten lines are ten commits, whose images deploy/scripts/prune-images.sh keeps (review P4.6 round 5: each
#     redeploy and each toggle of an incident took a line, and the oldest of the ten lost their protection);
#   - its staging PASS records are copied to records/, where no stage.sh prunes: a rollback's recovery stages an older
#     commit with that commit's own stage.sh, which keeps its 50 or 100 newest records and nothing else (review P4.6
#     round 5). The copies of commits that left the last ten go. Each copy is written whole, then renamed into place: a
#     reader never sees half of one (review P4.6 round 7).
# Returns non-zero when a write fails: the caller stops (review P4.6 round 3).
# Environment (tests): DEPLOY_STATE, STAGE_RESULTS.
record_production() {
  local state="${DEPLOY_STATE:-$HOME/deploy-state}" results="${STAGE_RESULTS:-$HOME/stage-results}"
  local record name kept
  printf '%s\n' "$1" > "$state/production.commit.tmp" && mv "$state/production.commit.tmp" "$state/production.commit" || return 1
  [[ "$1" =~ ^[0-9a-f]{40}$ ]] || return 0
  { { grep -vxF -- "$1" "$state/production.history" 2> /dev/null || true; } | tail -n 9; echo "$1"; } > "$state/production.history.tmp" \
    && mv "$state/production.history.tmp" "$state/production.history" || return 1
  mkdir -p "$state/records" || return 1
  for record in "$results/$1".*.json; do
    if [ -e "$record" ]; then
      name="$(basename "$record")"
      cp -p -- "$record" "$state/records/.$name.tmp" && mv -f -- "$state/records/.$name.tmp" "$state/records/$name" || return 1
    fi
  done
  kept="$(cat "$state/production.history")"
  for record in "$state/records"/*.json; do
    [ -e "$record" ] || continue
    name="$(basename "$record")"
    if ! grep -qxF -- "${name%%.*}" <<< "$kept"; then
      rm -f -- "$record"
    fi
  done
}

# restore_production_records: production's copies — the PASS records of its last ten commits — put back in stage-results
# wherever staging's own is missing or does not name its pair, under production's lock, after the gate and before the
# deploy checkout moves. Every reader then finds them: the target's own stage-gate.sh, which deploy.sh runs (one older than
# these copies reads stage-results only); the target's own prune-images.sh, which keeps the images of every commit of the
# history by its records (an older one reads stage-results only); and tools/client_release.py. Read by this tool's gate
# alone, a rollback passed on a copy, then the target's own gate refused it with the checkout already moved (review P4.6
# round 6); restored for the target alone, an older target's pruning dropped the images of the other commits (round 7). A
# record of staging's that names its pair is never overwritten: staging may have staged the pair again since.
restore_production_records() {
  local state="${DEPLOY_STATE:-$HOME/deploy-state}" results="${STAGE_RESULTS:-$HOME/stage-results}"
  local record name commit client
  mkdir -p "$results" || return 1
  for record in "$state/records"/*.json; do
    [ -e "$record" ] || continue
    name="$(basename "$record")"
    commit="${name%%.*}"
    client="${name#*.}"
    client="${client%.json}"
    if ! grep -qF "\"commit\":\"$commit\",\"client\":\"$client\"," "$results/$name" 2> /dev/null; then
      cp -p -- "$record" "$results/.$name.tmp" && mv -f -- "$results/.$name.tmp" "$results/$name" || return 1
    fi
  done
}
