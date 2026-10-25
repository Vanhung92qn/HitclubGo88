#!/usr/bin/env bash
# Runs the whole test suite, including PostgreSQL-backed tests, against the current checkout, and RECORDS the result for
# its commit: ~/ci-results/<commit>.json (deploy/scripts/ci-record.py). The production gate (stage-gate.sh) deploys only a
# commit whose record says PASS (review P5.6, C-4: staging plays a handful of clean rounds; a commit that broke recovery or
# a race test, or one CI never ran on, went through).
# Runs on the VPS as `deploy`, invoked by tools/vps.sh after it has checked out the pushed commit.
# CI_SLOT isolates concurrent runs: each slot gets its own Docker project (database, network, containers).
# A PASS never outlives a later run: the commit's record goes when a run STARTS and comes back only with that run's
# result — a run that is killed leaves none, and the gate refuses.
# The first step that fails ends the run, as before (the steps after it prove nothing about a tree that is already red);
# the record says FAIL and which steps never ran. One exception, a safety net and never a hiding place: a backend step that
# failed a few tests, each named, runs them once more, each ALONE (ci-record.py --retry decides which, and judges them): a
# test that fails twice fails CI; one that passes alone is a PASS whose record and summary line name it.
# Environment (tests): CI_RESULTS (the records' directory); CI_PYTHON_TESTS, CI_CADDY_SELFTEST, CI_BACKEND_TESTS,
# CI_BACKEND_RETRY — a command each, run in place of the step.
set -euo pipefail
cd "$(dirname "$0")/../.."

results="${CI_RESULTS:-$HOME/ci-results}"
commit="$(git rev-parse HEAD)"
mkdir -p "$results"
rm -f -- "$results/$commit.json"

slot="${CI_SLOT:-default}"
compose=(docker compose -p "platform-test-$slot" -f deploy/compose.test.yml)
logs="$(mktemp -d)"
started_backend=0
cleanup() {
  rm -rf -- "${logs:?}"
  if [ "$started_backend" -eq 1 ]; then
    "${compose[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

# Client release tool (generators + the store's POSIX half) and the deploy tools. -B: never run stale bytecode of an
# edited file.
python_tests() { python3 -B -m unittest discover -s tools -p "test_*.py"; }
# The Caddyfile against a real Caddy, in scratch containers.
caddy_selftest() { bash deploy/scripts/caddy-selftest.sh; }
backend_tests() {
  mkdir -p "$HOME/.nuget-ci"
  "${compose[@]}" run --rm tests
}
# The tests the backend step failed, each once more, alone, in the same test container (ci-record.py --retry wrote them).
backend_retry() { "${compose[@]}" run --rm tests bash -c "$(cat "$logs/retry.sh")"; }

# One step: its output shown and kept whole (<name>.log), its OWN exit status kept beside it (<name>.status) and
# returned — the step's (PIPESTATUS[0]), read by name rather than left to what the shell makes of a pipe that ends in
# tee (CLAUDE.md §4).
run_step() { # $1 = name, $2 = the command run in its place (tests), or empty, $3 = the step
  local name="$1" stand_in="$2" status
  set +e
  if [ -n "$stand_in" ]; then
    bash -c "$stand_in" 2>&1 | tee "$logs/$name.log"
    status="${PIPESTATUS[0]}"
  else
    "$3" 2>&1 | tee "$logs/$name.log"
    status="${PIPESTATUS[0]}"
  fi
  set -e
  echo "$status" > "$logs/$name.status"
  return "$status"
}

failed=""
run_step python "${CI_PYTHON_TESTS:-}" python_tests || failed=python
if [ -z "$failed" ]; then
  run_step caddy "${CI_CADDY_SELFTEST:-}" caddy_selftest || failed=caddy
fi
if [ -z "$failed" ]; then
  # Set here, not in the step: the step runs in the pipe's subshell, and the test stack goes whatever happens to it.
  [ -n "${CI_BACKEND_TESTS:-}" ] || started_backend=1
  run_step backend "${CI_BACKEND_TESTS:-}" backend_tests || failed=backend
fi
if [ "$failed" = backend ] && python3 -B deploy/scripts/ci-record.py --retry "$logs" > "$logs/retry.sh"; then
  echo "ci: the backend step failed $(grep -c '^echo ' "$logs/retry.sh") test(s), named: each once more, alone"
  run_step retry "${CI_BACKEND_RETRY:-}" backend_retry || true
fi

# The checkout is still the commit the steps ran on (tools/vps.sh holds the slot's lock from before it moved it; this
# catches anything that moved or edited it without the lock): a record names a commit, and must be about it.
if [ "$(git rev-parse HEAD)" != "$commit" ] || [ -n "$(git status --porcelain --untracked-files=no)" ]; then
  echo "ci: FAIL the checkout moved or changed during the run ($commit -> $(git rev-parse HEAD)) — no result recorded" >&2
  exit 1
fi
python3 -B deploy/scripts/ci-record.py "$results" "$commit" "$logs"
