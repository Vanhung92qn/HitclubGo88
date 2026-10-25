#!/usr/bin/env bash
# Prunes production's image repositories after a deploy (deploy.sh). Per repository the five most recent images are kept,
# and so is every image that:
#   - a container still uses — a drained gamehost colour's too;
#   - production ran before this deploy (the argument: a file of image references, one per line) — the rollback target an
#     incident reaches for first;
#   - the staging PASS records of production's last ten commits name (~/deploy-state/production.history, written by
#     tools/vps.sh; deploy/scripts/stage.sh records the tested images, by id, in ~/stage-results/<commit>.<client>.json,
#     and production keeps a copy of its own in ~/deploy-state/records/ — deploy/scripts/production-record.sh).
# A rollback runs exactly what staging tested and the gate refuses one whose images are gone (stage-gate.sh): load runs and
# self-tests build throwaway images into the same repositories, and the previous commit's were pruned at the end of the
# very deploy that replaced them — its rollback refused until staged again (review P4.6 round 3).
# Usage: prune-images.sh [file of image references production ran before the deploy]
# Environment (tests): DOCKER (the docker command), DEPLOY_STATE, STAGE_RESULTS.
set -euo pipefail

DOCKER="${DOCKER:-docker}"
state="${DEPLOY_STATE:-$HOME/deploy-state}"
results="${STAGE_RESULTS:-$HOME/stage-results}"
before="${1:-/dev/null}"

# The images the PASS records of production's last ten commits name (records of before P4.6 name none).
recorded() {
  [ -f "$state/production.history" ] || return 0
  local commit record
  for commit in $(tail -n 10 "$state/production.history" | grep -E '^[0-9a-f]{40}$' | sort -u || true); do
    for record in "$results/$commit".*.json "$state/records/$commit".*.json; do
      [ -e "$record" ] || continue
      { grep -o '"[^"]*":"sha256:[0-9a-f]\{64\}"' "$record" || true; } | sed 's/^"\(.*\)":"sha256:[0-9a-f]*"$/\1/'
    done
  done
  return 0
}

kept="$({ "$DOCKER" ps -a --format '{{.Image}}'; cat "$before"; recorded; } | sed '/^$/d' | sort -u)"
for repo in platform/api platform/admin platform/gamehost platform/worker platform/migrator platform/loadgen; do
  "$DOCKER" image ls "$repo" --format '{{.CreatedAt}}|{{.Repository}}:{{.Tag}}' \
    | sort -r | tail -n +6 | cut -d'|' -f2 \
    | { grep -vxF -e "$kept" || true; } \
    | xargs -r "$DOCKER" image rm > /dev/null \
    || echo "warning: could not prune old images of $repo" >&2
done
