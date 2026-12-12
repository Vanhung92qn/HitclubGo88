#!/usr/bin/env bash
# The refs past runs left in the VPS's bare repository. tools/vps.sh pushes one per stage, load, CI, e2e or portal run — staged/…,
# ci/<slot>/…, e2e/<slot>/…, portal/<portal>/…, each named <commit>-<UTC stamp>-<pid> — and deletes it when the run ends; a run killed outright
# (SIGKILL runs no trap) leaves it, and the refs of the tool's older shapes (staged/<commit>, ci-<slot>, e2e-<slot>, stage)
# were never deleted (review P4.6 round 5). Each goes a day after its run — read from its name — or, without a stamp, a
# day after its commit. Run by every run of tools/vps.sh, on the VPS, from production's deploy checkout (/opt/platform):
# reviewed, staged and deployed code — never the commit under test, which may carry an edit of this very script, run against
# the shared repository before its own tests (review P4.6 round 7).
# Sweeps run concurrently — a CI slot, an e2e slot and staging hold different locks — so a ref another sweep deleted first,
# or a run pushed again meanwhile, is no failure: the loser of that race killed its whole run under set -e (review P4.6
# round 6). A ref still there as read that cannot be deleted is told, the sweep goes on, and it exits 1: its callers warn
# and go on — a sweep that fails is housekeeping undone, never a run stopped. A stamp that is not a date is told the same
# way: it stopped the sweep at that ref, and every ref after it was never swept again (review P4.6 round 7).
# Usage: prune-run-refs.sh   (environment, tests: PLATFORM_GIT — the bare repository; NOW — seconds since the epoch; GIT —
# the git command)
set -euo pipefail

repo="${PLATFORM_GIT:-/srv/git/platform.git}"
now="${NOW:-$(date -u +%s)}"
day=86400
GIT="${GIT:-git}"

"$GIT" -C "$repo" for-each-ref --format='%(refname) %(objectname) %(committerdate:raw)' \
  refs/heads/staged refs/heads/ci refs/heads/e2e refs/heads/portal 'refs/heads/ci-*' 'refs/heads/e2e-*' refs/heads/stage | {
  failed=0
  while read -r ref object committed _zone; do
    if [[ "$ref" =~ -([0-9]{8})T([0-9]{2})([0-9]{2})([0-9]{2})Z-[0-9]+$ ]]; then
      day_of="${BASH_REMATCH[1]}"
      if ! started="$(date -u -d "${day_of:0:4}-${day_of:4:2}-${day_of:6:2} ${BASH_REMATCH[2]}:${BASH_REMATCH[3]}:${BASH_REMATCH[4]}" +%s 2> /dev/null)"; then
        echo "cannot read the stamp of $ref" >&2
        failed=1
        continue
      fi
    else
      started="$committed"
    fi
    # Only if it still names the commit read: a ref pushed to another commit meanwhile is kept, one gone already is gone.
    if [ $((now - started)) -gt "$day" ] && ! "$GIT" -C "$repo" update-ref -d "$ref" "$object" 2> /dev/null \
      && [ "$("$GIT" -C "$repo" rev-parse --verify --quiet "$ref" || true)" = "$object" ]; then
      echo "cannot delete $ref" >&2
      failed=1
    fi
  done
  exit "$failed"
}
