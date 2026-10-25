#!/usr/bin/env bash
# The gate every change of production passes (docs/THIET-KE-P4.md §4.10): the pair production would run — a server commit
# and a client release — must have passed staging TOGETHER (deploy/scripts/stage.sh records each pair it passes). Before
# P4.6 only the commit was checked: a server deployed beside a client it was never staged with, or a client published
# beside a server it was never staged with, ran untested (review P4.6 round 1).
# The record names the images the pair passed with, by id (since P4.6 round 2): each must still be what its name gives —
# a tag pruned and built again since, from base images that moved, is not what staging tested ($IMAGE_IDS: a file of
# "<ref> <id>" lines standing for the local images, tests). A record without images (older) is taken as before.
# A rollback (--knows) passes a third gate: the commit passed staging on a fresh database, its own schema, and the
# migrator never goes back — production's database must hold no migration the commit does not know, or it runs on a schema
# it was never tested on (review P4.6 round 2).
# And the commit itself must have passed CI (since P5.6, review C-4): the whole test suite, recorded per commit by
# deploy/scripts/ci.sh in ~/ci-results/<commit>.json. Staging plays a handful of clean rounds — a commit that broke
# recovery or a race test, or that CI never ran on, passed it. Two commits are not asked for a CI record: one production
# ran among its last ten (production.history: it passed the gate of its day, and its record may have gone since — the
# rollback an incident reaches for must not wait for a test run), and one from before CI wrote records, which cannot
# have one (--before-ci-records: tools/vps.sh rollback says so when the commit's tree has no deploy/scripts/ci-record.py).
# THE OWNER'S LAB POLICY (2026-10-11, while no real player plays: docs/VAN-HANH.md): GATE_WITHOUT_STAGING=1 lets a DEPLOY
# (never a rollback: --knows) go without a staging PASS; the commit must still have passed CI. Set only by
# tools/vps.sh deploy --without-staging, which exports it for every gate of that deploy, deploy.sh's included.
# And for SMALL changes (owner, 2026-10-13: the dev server; a change of the core logic still runs CI): GATE_WITHOUT_CI=1,
# under that same policy only, lets the deploy go without a CI PASS too — said in the gate's answer, never silent. Set only by
# tools/vps.sh deploy --without-staging --without-ci. Never a rollback.
# Used by deploy.sh, and by tools/vps.sh deploy|rollback under the production lock BEFORE the deploy checkout moves (piped
# from the workstation's checkout). tools/client_release.py checks the same pairs in Python before it switches the live
# client (the commit beside a new client is the one production runs: its CI is not asked again).
# Usage: stage-gate.sh <commit> [<client release id>] [--before-ci-records] [--knows <migration id>...]
#   client: default the live release, $CLIENT_STORE/current. --knows: the migrations the commit knows, as
#   __EFMigrationsHistory names them; production's applied ones are read with $APPLIED_MIGRATIONS_CMD if set (tests).
#   Environment (tests): CLIENT_STORE, STAGE_RESULTS, CI_RESULTS, DEPLOY_STATE, DOCKER, IMAGE_IDS.
# Exit 0 with the records on stdout; 1 with the reason on stderr; 2 for an argument that is neither.
set -euo pipefail

commit="${1:-}"
[ $# -eq 0 ] || shift
named_client=""
if [ $# -gt 0 ] && [ "$1" != --knows ] && [ "$1" != --before-ci-records ]; then
  named_client="$1"
  shift
fi
before_ci_records=0
if [ "${1:-}" = --before-ci-records ]; then
  before_ci_records=1
  shift
fi
knows=0
known=()
if [ $# -gt 0 ]; then
  if [ "$1" != --knows ]; then
    echo "stage-gate: unexpected argument '$1'" >&2
    exit 2
  fi
  shift
  knows=1
  known=("$@")
fi
store="${CLIENT_STORE:-/srv/client}"
results="${STAGE_RESULTS:-$HOME/stage-results}"
ci_results="${CI_RESULTS:-$HOME/ci-results}"
state="${DEPLOY_STATE:-$HOME/deploy-state}"
client="${named_client:-$(basename "$(readlink -f "$store/current" 2>/dev/null || true)")}"
if ! [[ "$commit" =~ ^[0-9a-f]{40}$ ]]; then
  echo "stage-gate: not a commit: '$commit'" >&2
  exit 2
fi
if ! [[ "$client" =~ ^[0-9a-f]{16}$ ]]; then
  echo "stage-gate: not a client release: '$client' (is $store/current a release?)" >&2
  exit 2
fi

# The id of a local image; empty when there is none.
image_id() {
  if [ -n "${IMAGE_IDS:-}" ]; then
    awk -v ref="$1" '$1 == ref { print $2 }' "$IMAGE_IDS"
  else
    "$DOCKER" image inspect --format '{{.Id}}' "$1" 2> /dev/null || true
  fi
}

DOCKER="${DOCKER:-docker}"

# The migrations production's database has applied; none on a new VPS — neither its container nor its volume. A volume
# without its container (removed by hand, a recreate that failed half-way) holds a database that may be ahead of the
# target, and nothing can read it: refused (review P4.6 round 3: it passed as a new VPS). Both asked by listing: a docker
# that cannot be asked fails here — an inspect that failed read as "no container, no volume" (review P4.6 round 4).
applied_migrations() {
  if [ -n "${APPLIED_MIGRATIONS_CMD:-}" ]; then
    bash -c "$APPLIED_MIGRATIONS_CMD"
    return
  fi
  local containers volumes
  if ! containers="$("$DOCKER" ps -a --format '{{.Names}}')" || ! volumes="$("$DOCKER" volume ls -q)"; then
    echo "stage-gate: docker cannot be asked about production's database" >&2
    return 1
  fi
  if grep -qx 'platform-postgres-1' <<< "$containers"; then
    "$DOCKER" exec platform-postgres-1 psql -U platform_owner -d platform -At -v ON_ERROR_STOP=1 -c 'SELECT "MigrationId" FROM "__EFMigrationsHistory"'
  elif grep -qx 'platform_pgdata' <<< "$volumes"; then
    echo "stage-gate: production's database volume exists, its container does not" >&2
    return 1
  fi
}

# One record per pair; before P4.6 one per commit, naming the client it passed with — still read, for a rollback to such a
# commit. Each must name exactly this pair: a record copied or renamed proves nothing. Production's copy of a record of its
# own (deploy/scripts/production-record.sh) counts too: an older commit's stage.sh, staged to recover a rollback, prunes
# the staging records by count (review P4.6 round 5).
without_staging=0
if [ "${GATE_WITHOUT_STAGING:-}" = 1 ] && [ "$knows" -eq 0 ]; then
  without_staging=1
fi
without_ci=0
if [ "${GATE_WITHOUT_CI:-}" = 1 ] && [ "$without_staging" -eq 1 ]; then
  without_ci=1
fi
passed=""
for record in "$results/$commit.$client.json" "$state/records/$commit.$client.json" "$results/$commit.json"; do
  if grep -qF "\"commit\":\"$commit\",\"client\":\"$client\"," "$record" 2>/dev/null; then
    passed="$record"
    break
  fi
done
if [ -z "$passed" ] && [ "$without_staging" -eq 0 ]; then
  if [ -n "$named_client" ]; then
    hint="tools/vps.sh stage --client $client"
  else
    hint="tools/vps.sh stage (it serves the live client)"
  fi
  echo "refused: commit $commit never passed staging with client release $client: $hint on that commit first" >&2
  exit 1
fi

# CI: the commit's own record, saying PASS — its first bytes, as ci-record.py writes them: a record of another commit under
# this one's name, or one that says FAIL, proves nothing. A run that started since and did not pass took the record away.
ci_record="$ci_results/$commit.json"
if grep -qF "{\"commit\":\"$commit\",\"ci\":\"PASS\"," "$ci_record" 2>/dev/null; then
  ci="CI PASS on record: $(cat "$ci_record")"
elif grep -qxF -- "$commit" "$state/production.history" 2>/dev/null; then
  ci="CI not asked again: production ran $commit among its last ten commits"
elif [ "$before_ci_records" -eq 1 ]; then
  ci="CI not asked: $commit is from before CI recorded its results"
elif [ "$without_ci" -eq 1 ]; then
  ci="CI NOT asked: the owner's lab policy for small changes (GATE_WITHOUT_CI=1, tools/vps.sh deploy --without-staging --without-ci)"
else
  if [ -e "$ci_record" ]; then
    why="its last CI run did not pass"
  else
    why="it has no CI result"
  fi
  echo "refused: commit $commit did not pass CI ($why): tools/vps.sh test on that commit first" >&2
  exit 1
fi

changed=()
while IFS= read -r pair; do
  ref="${pair%%\":\"sha256:*}"
  ref="${ref#\"}"
  id="sha256:${pair##*\":\"sha256:}"
  id="${id%\"}"
  if [ "$(image_id "$ref")" != "$id" ]; then
    changed+=("$ref")
  fi
done < <([ -z "$passed" ] || grep -o '"[^"]*":"sha256:[0-9a-f]\{64\}"' "$passed" || true)
if [ ${#changed[@]} -gt 0 ]; then
  echo "refused: the images commit $commit passed staging with are gone or were rebuilt since: ${changed[*]} — tools/vps.sh stage on that commit again" >&2
  exit 1
fi

if [ "$knows" -eq 1 ]; then
  if ! applied="$(applied_migrations)"; then
    echo "refused: cannot read the migrations production's database has applied" >&2
    exit 1
  fi
  unknown=()
  for migration in $applied; do
    case " ${known[*]} " in
      *" $migration "*) ;;
      *) unknown+=("$migration") ;;
    esac
  done
  if [ ${#unknown[@]} -gt 0 ]; then
    echo "refused: production's database has applied migration(s) commit $commit does not know: ${unknown[*]} — it passed staging on an older schema, and the migrator never goes back" >&2
    exit 1
  fi
fi

if [ -n "$passed" ]; then
  echo "staging PASS on record: $(cat "$passed")"
else
  echo "staging NOT asked: the owner's lab policy (GATE_WITHOUT_STAGING=1, tools/vps.sh deploy --without-staging)"
fi
echo "$ci"
exit 0
