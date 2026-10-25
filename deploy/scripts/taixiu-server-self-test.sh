#!/usr/bin/env bash
# Self-test of the Tài Xỉu end-to-end harness against a SERVER that pays wrong (review P5.6, C-3): the harness's money
# verdict used to check that a round's numbers add up — a server that paid the losing side, took another rake or settled
# before the reveal passed it. Each mutation below is applied as a commit in the staging checkout (never pushed) and rolled
# out by the real rollout; one run of the harness (e2e/run.sh taixiu-flow, MessagePack) must then FAIL, and FIRST at the
# check the mutation targets — a step that failed before it means the mutation broke something else, and the target proved
# nothing. Then this commit is rolled out again. The page-side and hook-side mutations are e2e/run.sh taixiu-self-test's.
#   pay-the-loser  the settlement pays the side that lost           -> "the database stored what the rules give"
#   rake-doubled   the rake is taken twice                          -> "the database stored what the rules give"
#   rake-rate      rounds open under 400 bp, not the approved 200   -> "played under the approved rules"
#   settle-early   the settlement runs 3 s after the close — half-way through the client's 6 s shake — not 9 s after it
#                                                                   -> "no balance moved before its own reveal" (V12)
# Each is one line of the server, and compiles (tools/test_taixiu_server_mutations.py applies every one to this checkout's
# files in CI: a mutation that no longer changes its line fails there, not after a rollout).
# settle-early rewrites RoundDriver.SettleDelay itself (its one line: the shake + RevealMargin becomes 3 s). The constant,
# not the line that schedules with it: the driver hands the same delay to the settlement's statement, which holds it on
# the database's clock (closed_at + delay <= now) — a host that only woke early would be told "not yet" and settle on time,
# a mutation that changes nothing. With the constant at 3 s both agree, and the money really moves 3 s after the close.
# It fails every time: a page cannot reveal before 6 s after it heard the dice, the balance moves about 3 s before that,
# and the harness reads the order of the two from the calls the client makes (e2e/taixiu-flow.mjs: hooks, not samples).
# The 0.5 s before the reveal it was first written with left a slow push room to hide it.
# Runs on the VPS as `deploy`, invoked by tools/vps.sh taixiu-server-self-test, on the staging stack `stage --keep` left up
# for this commit. Holds the staging lock throughout. ~12 min a mutation: its images are built, rolled out and rolled back.
# Exit code: failures.
# Usage: bash deploy/scripts/taixiu-server-self-test.sh [pay-the-loser] [rake-doubled] [rake-rate] [settle-early]
#        bash deploy/scripts/taixiu-server-self-test.sh --list   (name|file|sed program|first failing step; nothing is run)
set -uo pipefail
cd "$(dirname "$0")/../.."

# name|file|sed program|the start of the step that must fail first. No "|" inside a field.
mutations() {
  cat << 'MUTATIONS'
pay-the-loser|backend/src/Games.TaiXiu/RoundRules.cs|s/if (side == winner)/if (side != winner)/|round 1: the database stored what the rules give
rake-doubled|backend/src/Games.TaiXiu/RoundRules.cs|s/rake = RakeOf(playerMatched, rakeBasisPoints);/rake = RakeOf(playerMatched, rakeBasisPoints * 2);/|round 1: the database stored what the rules give
rake-rate|backend/src/Platform.GameHost/Games/TaiXiu/TaiXiuOptions.cs|s/public const int DefaultRakeBasisPoints = 200;/public const int DefaultRakeBasisPoints = 400;/|round 1: played under the approved rules
settle-early|backend/src/Platform.GameHost/Games/TaiXiu/RoundDriver.cs|s/public static readonly TimeSpan SettleDelay = RoundParameters.ClientRevealDelay + RevealMargin;/public static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(3);/|round 1 player A: no balance moved before its own reveal
MUTATIONS
}
if [ "${1:-}" = --list ]; then
  mutations
  exit 0
fi
for name in "$@"; do
  if ! mutations | grep -q "^$name|"; then
    echo "taixiu-server-self-test: no mutation '$name'; known: $(mutations | cut -d'|' -f1 | paste -sd' ' -)" >&2
    exit 2
  fi
done

STAGING_DIR="$HOME/staging"
project=platform-staging
state="$STAGING_DIR/gamehost.env"
env_file="$STAGING_DIR/.env"
compose=(docker compose -p "$project" -f deploy/compose.yml -f deploy/compose.staging.yml --env-file "$env_file")

[ -f "$env_file" ] || { echo "taixiu-server-self-test: no staging stack (tools/vps.sh stage --keep first)" >&2; exit 2; }
if [ -n "$(git status --porcelain)" ]; then
  echo "taixiu-server-self-test: the staging checkout has changes: refusing to commit mutations on top of them" >&2
  exit 2
fi
# The lock of stage.sh and load.sh, held for every rollout here — found on fd 9 when tools/vps.sh took it before moving
# the checkout.
if [ "$(readlink -f /proc/self/fd/9 2>/dev/null)" != "$(readlink -f "$STAGING_DIR/.lock")" ]; then
  exec 9> "$STAGING_DIR/.lock"
fi
flock 9

here="$(git rev-parse HEAD)"
logs="$HOME/e2e-artifacts/taixiu-server-self-test-$(date -u +%Y%m%dT%H%M%SZ)"
mkdir -p "$logs"
rollout() { ( source deploy/scripts/tags.sh "$project" "$state" && bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}" ); }
if ! bash deploy/scripts/verify-revision.sh "$project" "$state" > "$logs/before.log" 2>&1; then
  echo "taixiu-server-self-test: staging does not run this checkout ($here): tools/vps.sh stage --keep on this commit first" >&2
  exit 2
fi

# What the harness needs of the staging stack, as stage.sh hands it over: its network, its database and worker, and the
# keys of the CA Caddy made for it (kept in ~/staging/ca by `stage --keep`).
spki_of() { openssl x509 -in "$1" -pubkey -noout | openssl pkey -pubin -outform der | openssl dgst -sha256 -binary | base64; }
if [ ! -s "$STAGING_DIR/ca/root.crt" ] || [ ! -s "$STAGING_DIR/ca/intermediate.crt" ]; then
  echo "taixiu-server-self-test: the staging CA is not in $STAGING_DIR/ca (tools/vps.sh stage --keep first)" >&2
  exit 2
fi
E2E_TRUST_SPKI="$(spki_of "$STAGING_DIR/ca/root.crt"),$(spki_of "$STAGING_DIR/ca/intermediate.crt")"
export E2E_TRUST_SPKI
export E2E_NETWORK="${project}_backend"
export E2E_CA_FILE="$STAGING_DIR/ca/root.crt"
export E2E_DB_CONTAINER="$project-postgres-1"
export E2E_WORKER_CONTAINER="$project-worker-1"
export E2E_NO_GATE_CREDENTIALS=1
base="https://staging.platform.internal/"

restore() { # $1 = name: back to this commit, rolled out
  git checkout --quiet --force --detach "$here"
  rollout > "$logs/$1-back.log" 2>&1 || echo "WARNING: rolling back after $1 failed ($logs/$1-back.log): tools/vps.sh stage --keep again"
}

# The run's artifacts: the directory e2e/run.sh prints on its last line.
mutate() { # $1 = name, $2 = file, $3 = sed program, $4 = the start of the step that must fail first
  local name="$1" file="$2" program="$3" expected="$4" status=0 artifacts first
  echo "=== $name ($file)"
  sed -i "$program" "$file"
  if git diff --quiet; then
    echo "FAIL $name: the mutation changed nothing (did $file change?)"
    return 1
  fi
  git -c user.name=taixiu-server-self-test -c user.email=taixiu-server-self-test@localhost commit --quiet -am "mutation $name (staging only, never pushed)"
  if ! rollout > "$logs/$name-rollout.log" 2>&1; then
    echo "FAIL $name: its rollout failed — does the mutation still compile? ($logs/$name-rollout.log)"
    restore "$name"
    return 1
  fi
  # This commit's harness, against the mutated server: the mutation touched the backend alone.
  bash e2e/run.sh taixiu-flow "$base" msgpack > "$logs/$name-e2e.log" 2>&1 || status=$?
  restore "$name"
  artifacts="$(sed -n 's/^\(PASS\|FAIL\): .* artifacts \(.*\)$/\2/p' "$logs/$name-e2e.log" | tail -n 1)"
  first="$(python3 -c 'import json, sys; print((json.load(open(sys.argv[1]))["failedSteps"] or [""])[0])' "$artifacts/summary.json" 2> /dev/null || true)"
  if [ "$status" -eq 1 ] && [ -n "$first" ] && [ "${first#"$expected"}" != "$first" ]; then
    echo "PASS $name: the harness failed first at '$first', as it must"
    return 0
  fi
  echo "FAIL $name: e2e exit $status, first failed step '${first:-none}' (expected one that starts with '$expected'); $logs/$name-e2e.log"
  return 1
}

failures=0
while IFS='|' read -r name file program expected <&5; do
  if [ $# -gt 0 ] && ! printf '%s\n' "$@" | grep -qxF -- "$name"; then continue; fi
  mutate "$name" "$file" "$program" "$expected" || failures=$((failures + 1))
done 5< <(mutations)
bash deploy/scripts/verify-revision.sh "$project" "$state" > "$logs/after.log" 2>&1 || {
  echo "FAIL staging no longer runs $here after the self-test ($logs/after.log)"
  failures=$((failures + 1))
}
echo "taixiu-server-self-test: $failures failure(s); logs in $logs"
exit "$failures"
