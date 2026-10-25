#!/usr/bin/env bash
# Ledger performance baseline on the VPS, as `deploy`, from a checkout of the commit to measure (e.g. a CI slot).
# Never part of CI; never touches the production project `platform`.
#
# The VPS is shared: other agents' CI stacks (platform-test-*), restore drills, deploys take CPU and disk, and a number
# measured next to them says nothing about the system. So every scenario runs ALONE:
#   * before it: no platform-test-* container runs, and the CPUs are idle NOW (below LEDGER_BENCH_MAX_BUSY_PERCENT,
#     default 10%, over 3 s — the load average lags by minutes);
#   * during it: no container starts or stops, apart from this benchmark's own (checked every second);
#   * after it: all OTHER containers together, production included, used at most LEDGER_BENCH_MAX_OTHER_CPU_PERCENT
#     (default 10) of ONE CPU over the run (cgroup v2 cpu.stat). The idle production stack alone uses about 5%
#     (each app's healthcheck starts a dotnet process every 15 s); an idle container left running elsewhere passes,
#     a CI stack or a restore drill at work does not.
# A measurement that breaks a rule is thrown away and retaken. Every number is printed with its conditions: CPU busy
# before, `uptime` (load average), `nproc`, the other running containers and the CPU they used during the run.
#
#   deploy/scripts/bench-ledger.sh disk    # PostgreSQL 18 on a Docker volume, production settings (compose.bench.yml)
#   deploy/scripts/bench-ledger.sh tmpfs   # the CI database (compose.test.yml): fsync is free, numbers optimistic
# Optional: LEDGER_BENCH_SCENARIOS="Transfer Settlement SettlementWithRake" LEDGER_BENCH_WORKERS="1 8 32 64"
#           LEDGER_BENCH_SECONDS=10 LEDGER_BENCH_NOTIFY="on off" (risk P4-R2: the same measurement with the outbox
#           wake-up's NOTIFYs and without them, one after the other)
set -euo pipefail
cd "$(dirname "$0")/../.."

case "${1:-}" in
  disk) project=platform-bench; file=deploy/compose.bench.yml; service=bench ;;
  tmpfs) project=platform-bench-tmpfs; file=deploy/compose.test.yml; service=tests ;;
  *) echo "usage: deploy/scripts/bench-ledger.sh disk|tmpfs" >&2; exit 2 ;;
esac
compose=(docker compose -p "$project" -f "$file")
scenarios="${LEDGER_BENCH_SCENARIOS:-Transfer Settlement SettlementWithRake}"
worker_counts="${LEDGER_BENCH_WORKERS:-1 8 32 64}"
notify_modes="${LEDGER_BENCH_NOTIFY:-on}"
seconds="${LEDGER_BENCH_SECONDS:-10}"
max_busy="${LEDGER_BENCH_MAX_BUSY_PERCENT:-10}"
max_other_cpu="${LEDGER_BENCH_MAX_OTHER_CPU_PERCENT:-10}"
dll=tests/Platform.Ledger.Tests/bin/Release/net10.0/Platform.Ledger.Tests.dll

mkdir -p "$HOME/.nuget-ci"
work="$(mktemp -d)"
cleanup() {
  "${compose[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

test_stacks() { docker ps --filter name=platform-test- --format '{{.Names}}' | sort | tr '\n' ' '; }
# Full ids of every running container that is not part of this benchmark, sorted.
other_ids() {
  docker ps --no-trunc --format '{{.ID}} {{.Label "com.docker.compose.project"}}' \
    | awk -v own="$project" '$2 != own { print $1 }' | sort
}
# CPU time in microseconds used so far by the given containers, or "gone" if one of them no longer runs.
cpu_usec_of() {
  local id stat total=0
  for id in "$@"; do
    stat="/sys/fs/cgroup/system.slice/docker-$id.scope/cpu.stat"
    if [ ! -r "$stat" ]; then
      echo gone
      return
    fi
    total=$((total + $(awk '$1 == "usage_usec" { print $2 }' "$stat")))
  done
  echo "$total"
}
# Share of all CPUs busy (steal included) over 3 s, from /proc/stat.
cpu_busy_percent() {
  local u1 n1 s1 i1 w1 q1 sq1 st1 u2 n2 s2 i2 w2 q2 sq2 st2 rest busy idle
  read -r _ u1 n1 s1 i1 w1 q1 sq1 st1 rest </proc/stat
  sleep 3
  read -r _ u2 n2 s2 i2 w2 q2 sq2 st2 rest </proc/stat
  busy=$(((u2 + n2 + s2 + q2 + sq2 + st2) - (u1 + n1 + s1 + q1 + sq1 + st1)))
  idle=$(((i2 + w2) - (i1 + w1)))
  echo $((100 * busy / (busy + idle)))
}
conditions() {
  echo "$(uptime) | nproc $(nproc) | other containers: $(docker ps --format '{{.Names}}' | grep -v "^$project-" | sort | tr '\n' ' ')"
}

echo "mode $1, commit $(git rev-parse --short HEAD), $seconds s per measurement; building the test project once"
if ! "${compose[@]}" run --rm "$service" bash -c "dotnet build tests/Platform.Ledger.Tests -c Release" >"$work/build.log" 2>&1; then
  cat "$work/build.log"
  exit 1
fi

settings_printed=false
for scenario in $scenarios; do
  for workers in $worker_counts; do
   for notify in $notify_modes; do
    attempt=0
    while :; do
      attempt=$((attempt + 1))
      while :; do
        stacks="$(test_stacks)"
        busy="$(cpu_busy_percent)"
        if [ -z "$stacks" ] && [ "$busy" -lt "$max_busy" ]; then
          break
        fi
        echo "  waiting for a quiet window: CPU ${busy}% busy, test stacks running: ${stacks:-none}" >&2
        sleep 15
      done

      other_ids >"$work/others.start"
      mapfile -t others <"$work/others.start"
      usage_start="$(cpu_usec_of "${others[@]}")"
      if [ "$usage_start" = gone ]; then
        continue
      fi
      before="CPU ${busy}% busy over 3 s | $(conditions)"
      started="$(date +%s)"
      "${compose[@]}" run --rm -e LEDGER_BENCH=1 -e LEDGER_BENCH_SECONDS="$seconds" \
        -e LEDGER_BENCH_SCENARIOS="$scenario" -e LEDGER_BENCH_WORKERS="$workers" -e LEDGER_BENCH_NOTIFY="$notify" "$service" \
        dotnet "$dll" -method 'Platform.Ledger.Tests.Performance.*' -showLiveOutput -noColor >"$work/run.log" 2>&1 &
      pid=$!
      : >"$work/seen"
      while kill -0 "$pid" 2>/dev/null; do
        { test_stacks; echo; other_ids | comm -3 "$work/others.start" - | tr -d '\t'; } >>"$work/seen"
        sleep 1
      done
      if ! wait "$pid"; then
        cat "$work/run.log"
        exit 1
      fi
      run_seconds=$(($(date +%s) - started))
      usage_end="$(cpu_usec_of "${others[@]}")"
      after="$(conditions)"

      changed="$(tr ' ' '\n' <"$work/seen" | sed '/^$/d' | cut -c1-30 | sort -u | tr '\n' ' ')"
      if [ -n "$changed" ] || [ "$usage_end" = gone ]; then
        echo "  DISCARDED $scenario/$workers/$notify (attempt $attempt): containers started or stopped during it: ${changed:-one exited}" >&2
        continue
      fi
      other_cpu_ms=$(((usage_end - usage_start) / 1000))
      if [ "$other_cpu_ms" -gt $((run_seconds * 10 * max_other_cpu)) ]; then
        echo "  DISCARDED $scenario/$workers/$notify (attempt $attempt): other containers used ${other_cpu_ms} ms CPU in ${run_seconds} s" >&2
        continue
      fi

      if ! $settings_printed; then
        sed -n 's/^.*\[OUTPUT\] //p' "$work/run.log" | sed -n '/^ledger benchmark/,/^$/p'
        settings_printed=true
      fi
      sed -n 's/^.*\[OUTPUT\] \(| [A-Za-z]* | o[nf]* | [0-9].*\)$/\1/p' "$work/run.log" | head -n 1
      echo "    before: $before"
      echo "    after:  $after | other containers used ${other_cpu_ms} ms CPU during the ${run_seconds} s run"
      break
    done
   done
  done
done
