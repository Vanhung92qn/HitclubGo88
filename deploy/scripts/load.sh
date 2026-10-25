#!/usr/bin/env bash
# A load run against the staging stack that `tools/vps.sh stage --keep` left up, for the SAME commit: seeds players once
# per stack (through the real sign-up code, in process), runs the load generator on the staging network, and samples
# every staging container's CPU and memory (docker stats) and the database's connections while it runs.
# With --taixiu-bets-per-second and no disruption, the run is V16 of docs/THIET-KE-P5.md §7 and has its verdict
# (deploy/scripts/load-verdict.py: the rounds seen, the bets sent and taken, their p99 on the hold, the database's own
# count and sum of them, the narrator's lag, the reconciliation).
# With one disruption under the load, its verdict too (docs/THIET-KE-P4.md §7, deploy/scripts/load-verdict.py):
#   --switch-after D        V9: the gamehost switches colours (gamehost.sh switch); the generator reconnects as the
#                           client with patch 5.1 does
#   --deploy-api-after D    V10: an api-only commit — made in this checkout, never pushed — is rolled out, then this
#                           commit again; no socket may drop
#   --caddy-reload-after D  V11: Caddy reloads its configuration (forced); no socket may drop
#   --kill-after D          V13: the serving gamehost's process is killed (SIGKILL from the host, as a crash or the OOM
#                           killer would); Docker restarts it; the generator reconnects
#   --bus-loss-after D      the serving gamehost's bus listener is cut from the database's side three times, 20 s
#                           apart: not one socket may end, and each loss is followed by a reconnect and a resync
#   --db-restart-after D    V8: the database stops (fast shutdown, as a restart), the serving gamehost's process is killed
#                           5 s later — every socket opens and logs in again through a database that is down, as after a
#                           host reboot — and the database starts 30 s after it stopped; the generator reconnects; the
#                           gamehost's database connections are counted once a second from the start
#   --stop-after D          V7 of docs/THIET-KE-P5.md: the serving gamehost is stopped whole — SIGTERM and its grace, no
#                           other colour to take over — and, once its container has exited, started again; the generator
#                           reconnects. Goes with --taixiu-bets-per-second: the verdict is about the round it had to end
# D (like 90s or 3m) counts from the generator's start; the verdict wants it inside the last hold, with time left.
# With --taixiu-bets-per-second, a kill, a switch or a stop also records what became of Tài Xỉu (docs/THIET-KE-P5.md §7: V5,
# V6, V7; the owner's E7), read from the staging database by deploy/scripts/load-taixiu.sh: the round live when the
# disruption met the game, who drove the rounds afterwards, how that round ended, the rounds voided and stuck — and its
# verdict judges them. Then:
#   --taixiu-phase P        the disruption waits, after D, for the live round to be in a phase, and acts at once (not seen
#                           within two rounds: nothing is done, and the record says so):
#                             betting  taking bets, 5 s after it opened at the earliest and 15 s before it closes at the
#                                      latest — a host killed now is back before the close: the round goes on
#                             paying   closed, not yet settled (9 s) — whatever happens, the round is settled
#                             closing  the round's last moments of betting, by what the disruption does there:
#                                      --kill-after: 0.3 to 0.8 s before the close — the host is not back for the close:
#                                      the round is voided and refunded;
#                                      --switch-after, --stop-after: 4 to 2 s before the close — inside the last 5 s, in
#                                      which a driver told to stop no longer hands its open round over (RoundDriver.
#                                      HandOverGuard): it closes the round itself, at its time; the new colour only
#                                      settles it (a switch), or the driver settles it before its host exits (a stop).
#                                      The record says when the old host was told to stop and how long before the close
#                                      that was (taiXiu.stopSentMs, sentBeforeCloseMs): outside 4 to 1.5 s the verdict
#                                      fails — the run missed its moment, as a kill that did not make the driver miss
#                                      the close: run it again
#                           A switch waits between its two halves: the new colour serves, then the old one is told to stop.
# Every run that bets ends with the ledger and the rounds reconciled once (the worker's `reconcile`, in its container):
# reconciliationClean, with what the game looks like then (taiXiuAfter: the rounds settled, voided and stuck, a round's
# length, the bets the database holds of the generator's players since the run began), in disruption.json — or, without a
# disruption, in taixiu.json, the record V16's verdict judges.
#   --runtime S:NAME=VALUE  a runtime setting of service S for this run alone, repeatable, to compare runtime
#                           configurations (THIET-KE-P4 §12): .NET's (DOTNET_NAME) for gamehost or loadgen, Go's memory
#                           limit or collector target (GOMEMLIMIT, GOGC) for caddy. Each run states all of its own; without
#                           any, the image's own, as production — a setting production's compose file makes wins over it.
#                           Before the run the gamehost is brought to them through a colour switch, Caddy recreated, each
#                           only if they changed; runtime.txt records what they really ran with.
#   --pin                   a PINNED run (review P5.6, P-7), with no disruption: the driving side — the generator and
#                           Caddy — on CPUs 0-2, the served side — the game host and PostgreSQL — on CPUs 3-7, so that
#                           neither takes the other's cycles; and PostgreSQL's slow-statement log for the run. How:
#                             - each container's cpuset is changed IN PLACE (docker update --cpuset-cpus): nothing is
#                               recreated for it, the stack stays the one `stage --keep` left, and the way back is one
#                               command a container. A staging compose override would recreate PostgreSQL, Caddy and the
#                               game host twice — to pin and to put back — and a run killed between the two would leave a
#                               stack that is no longer the staged one (verify-revision.sh);
#                             - a runtime that sizes itself by the CPUs it sees is told its own count, through this
#                               run's runtime settings (as --runtime does): DOTNET_PROCESSOR_COUNT for the game host and
#                               the generator, GOMAXPROCS for Caddy — unless the run states them itself. The game host
#                               thus starts as a new colour, with sessions of its own;
#                             - the slow-statement log: log_min_duration_statement (--pin-slow-ms N; 20 by default) and
#                               log_parameter_max_length = 0 — no parameter value of a statement is logged — set for
#                               the RUNTIME ROLE's new sessions (ALTER ROLE ... SET: the server's own value is given on
#                               its command line, which ALTER SYSTEM cannot override), on staging's database alone.
#                           Everything is PUT BACK when the run ends, and in a trap when it is killed: the cpusets, the
#                           role's settings (read back from a new session), the runtime settings — the game host through
#                           one more colour switch, so that no session opened for the run outlives it. The verdict's
#                           checks do not change; its notes say PINNED, and a pinned run's numbers are never laid beside
#                           an unpinned run's. PRODUCTION runs on the same machine, unpinned: its processes, the kernel
#                           and Docker still run on every core — a pin keeps staging's two sides off each other, it
#                           reserves nothing (box.json has each core's own use and steal).
#   --pin-slow-ms N         the slow-statement log's threshold for a pinned run, in ms (default 20).
# The card tables (docs/THIET-KE-P6.md §5.18, step P6.8), on a stack staged with them (stage.sh --keep --tables:
# $STAGING_DIR/tables.env):
#   --tienlen-players N     the first N players also sit at Tiến Lên's tables and play whole rounds, again and again
#                           (--tienlen-four-every N: every Nth of them at a table of four, 5th by default; --tienlen-think
#                           A-B: a seat's think, 300ms-1500ms by default, 250 ms at least; --tienlen-seats-per-second R:
#                           their first tiles at most R a second, 20 by default — a ramp is no stream of players sitting
#                           down, and the host reads "busy" to a herd of joins of one pool). Goes with
#                           --taixiu-bets-per-second (V25 at its size, M4: a seated player who also bets is the same
#                           account) or with --switch-after (V21: rounds in progress play out on the old slot; GW-M2: the
#                           herd of lobby logins at a switch pays a standing read each)
#   --baseline STAMP        the run under $HOME/load-reports/STAMP that THIS run is compared with: the same steps and the
#                           same disruption, on a stack WITHOUT the card tables. M4 (a V16 run) and GW-M2 (a switch) are
#                           judged against it; without it they FAIL — a ratio needs both sides
# On a stack with the tables, every run that has a verdict also records what the database holds of the tables once it has
# ended (deploy/scripts/load-tables.sh after: the rounds the seeded players played by status, the machine's turns, open
# tables and seat rows, table stacks, the colour switch of the tables and the rounds and seats on each side of it) and
# each game host colour's own database connections, sampled with the rest (M5) — in the record, as "tables", with the
# ledger reconciled once more; and its verdict judges them.
# Every run starts on accounts nothing else moves: a lobby that neither bets nor sits is held to the gold of its first login
# (refresh.balance.changed, balance.changed are the generator's problems), and the run's players are the stack's seeded
# ones, the same from run to run. So before the first socket the run waits — SETTLE_SECONDS at most, then it stops — until
# no bet of theirs is in a round still to be settled (load-taixiu.sh settled: an earlier run's last round, paid or refunded
# minutes after that run ended) and no card round is still played nor any table stack full (load-tables.sh settled).
# Every run records what the BOX did (deploy/scripts/load-box.py -> box.json): the host's CPU by window from /proc/stat —
# user, system, iowait, idle and STEAL, all CPUs and each — and Caddy's and the generator's CPU per thousand frames in
# the hold: a reference that does not depend on our code. The VPS is a guest; when the hypervisor takes its cycles, no
# latency of the run can be laid beside another run's, and the summary and the verdict say so.
# Report: /home/deploy/load-reports/<UTC stamp>/ — report.json (the generator's, per phase), stats.jsonl (samples),
# metrics.log (the gamehost colours' own metrics lines, one every 5 s on staging), box.json (the box: its CPU and steal,
# the reference, pinned or not — and a pinned run's pin.json, pin.log and slow.json: the slow statements by kind, never
# their text), summary.txt (all of them, per phase:
# latency seen by the clients and by the server, container peaks, memory per socket, the game host's runtime), and with
# a disruption: disruption.json (what was done, when, what changed), disruption.log, verdict.txt. A run that bets on Tài Xỉu
# adds taixiu.log (what reading the game's facts met), reconcile.log (the reconciliation's line and each violation) and,
# with a kill, lease.json; with no disruption, taixiu.json and verdict.txt, the verdict also at the end of summary.txt.
# Runs on the VPS as `deploy`, invoked by tools/vps.sh load. Exit code: the verdict's with a disruption or with bets on Tài
# Xỉu (V16), else the generator's (1 = any socket failed). A run with the tables adds tables.log (what reading them met).
# Usage: bash deploy/scripts/load.sh --steps P1,P2,... --ramp-per-second R --step-hold D [--final-hold D]
#                                    [--codec msgpack|json] [--minigame true|false] [--reconnect true|false]
#                                    [--taixiu-bets-per-second R [--taixiu-bettor-every N] [--taixiu-window D]
#                                     [--taixiu-bunch-last D] [--taixiu-chat-per-second R]]
#                                    [--taixiu-refresh-money true|false]
#                                    [--switch-after D | --deploy-api-after D | --caddy-reload-after D | --kill-after D |
#                                     --db-restart-after D | --bus-loss-after D | --stop-after D]
#                                    [--taixiu-phase betting|paying|closing]
#                                    [--runtime gamehost|loadgen:DOTNET_NAME=value | caddy:GOMEMLIMIT|GOGC=value ...]
#                                    [--pin [--pin-slow-ms N]]
#                                    [--tienlen-players N [--tienlen-four-every N] [--tienlen-think A-B]
#                                     [--tienlen-seats-per-second R]] [--baseline STAMP]
#   Players per step, each with a lobby and a minigame socket; durations like 90s, 3m, 30m. --reconnect goes with no
#   disruption only: each disruption sets it (on for V7, V8, V9 and V13, off for V10 and V11). --taixiu-bets-per-second: every
#   Nth player (10th by default) bets on Tài Xỉu while a round takes bets (the first 45 s after its 1002 by default) — V16
#   of docs/THIET-KE-P5.md; a refusal other than "betting closed", a bet answered after 5 s or unanswered at the end fails
#   the run. R is the average over the window: evenly, or — --taixiu-bunch-last D — all of a round's bets in the window's
#   last D (docs/THIET-KE-P5.md §4.12: players bet late). --taixiu-chat-per-second: the bettors' sockets write chat lines,
#   one socket a line in 3 s at most. Every minigame socket watches the game and every lobby asks for its balance (cmd
#   310) where the client does — at each 1002, each 1004, 6 s after each 1003, after each bet taken — unless
#   --taixiu-refresh-money false.
set -euo pipefail
cd "$(dirname "$0")/../.."

STAGING_DIR="$HOME/staging"
project=platform-staging
env_file="$STAGING_DIR/.env"
state="$STAGING_DIR/gamehost.env"
compose=(docker compose -p "$project" -f deploy/compose.yml -f deploy/compose.staging.yml --env-file "$env_file")
# The helper that kills a gamehost's process from the host's PID namespace (V13): the CI image, already on the VPS.
helper_image="mcr.microsoft.com/dotnet/sdk:10.0"
# A gamehost's grace between SIGTERM and Docker's kill, as its drain is given (gamehost.sh; stop_grace_period in compose.yml).
gamehost_grace_seconds=90
# After a kill, how long the lease is watched for the restarted process to take it back (it does within seconds).
lease_watch_seconds=60
# The helper of a kill aimed at a round's close runs this long at most: the wait for that moment (two rounds), and room.
killer_seconds=300
# A pinned run (--pin): the CPUs of the driving side — the generator and Caddy — and of the served side — the game host
# and PostgreSQL. The VPS has 8.
pin_drivers=0-2
pin_served=3-7
# The role whose new sessions a pinned run's slow-statement log is set for: the api's, the worker's and the game host's.
runtime_role=platform_app
# The host's CPU counters, read with every sample (tests name a file of their own).
proc_stat="${LOAD_PROC_STAT:-/proc/stat}"

usage() { echo "load.sh: $1" >&2; exit 2; }
seconds() { # 90s, 3m -> seconds
  [[ "$1" =~ ^([0-9]+)(s|m)$ ]] || usage "a disruption delay is like 90s or 3m, not '$1'"
  if [ "${BASH_REMATCH[2]}" = m ]; then echo $(( 10#${BASH_REMATCH[1]} * 60 )); else echo $(( 10#${BASH_REMATCH[1]} )); fi
}
steps=""
reconnect=""
disruption=""
delay=0
taixiu_bets=false
taixiu_phase=""
pin=false
pin_slow_ms=""
tienlen=false
baseline=""
args=()
runtime_gamehost=()
runtime_loadgen=()
runtime_caddy=()
while [ $# -gt 0 ]; do
  case "$1" in
    --steps) steps="$2"; args+=("$1" "$2"); shift 2 ;;
    --taixiu-bets-per-second)
      # Any rate but zero: the run bets, and what became of the game is read from the database (load-taixiu.sh).
      if [[ "${2:-}" =~ [1-9] ]]; then taixiu_bets=true; fi
      args+=("$1" "$2")
      shift 2
      ;;
    --ramp-per-second | --step-hold | --final-hold | --codec | --minigame | --taixiu-bettor-every | --taixiu-window | \
      --taixiu-bunch-last | --taixiu-refresh-money | --taixiu-chat-per-second)
      args+=("$1" "$2"); shift 2 ;;
    --reconnect) reconnect="$2"; shift 2 ;;
    --tienlen-players)
      # Any number but zero: players sit at the tables, and what became of their rounds is read (load-tables.sh).
      if [[ "${2:-}" =~ [1-9] ]]; then tienlen=true; fi
      args+=("$1" "$2")
      shift 2
      ;;
    --tienlen-four-every | --tienlen-think | --tienlen-seats-per-second) args+=("$1" "$2"); shift 2 ;;
    --baseline)
      [[ "${2:-}" =~ ^[0-9]{8}T[0-9]{6}Z$ ]] || usage "--baseline STAMP: a run's directory under load-reports, like 20261011T101500Z, not '${2:-}'"
      baseline="$2"
      shift 2
      ;;
    --pin) pin=true; shift ;;
    --pin-slow-ms)
      [[ "${2:-}" =~ ^[1-9][0-9]{0,4}$ ]] || usage "--pin-slow-ms N: a whole number of milliseconds, 1 to 99999, not '${2:-}'"
      pin_slow_ms="$2"
      shift 2
      ;;
    --taixiu-phase)
      [[ "${2:-}" =~ ^(betting|paying|closing)$ ]] || usage "--taixiu-phase betting|paying|closing, not '${2:-}'"
      taixiu_phase="$2"
      shift 2
      ;;
    --switch-after | --deploy-api-after | --caddy-reload-after | --kill-after | --db-restart-after | --bus-loss-after | --stop-after)
      [ -z "$disruption" ] || usage "one disruption per run"
      disruption="${1#--}"
      disruption="${disruption%-after}"
      delay="$(seconds "$2")"
      shift 2
      ;;
    --runtime)
      if [[ "${2:-}" =~ ^(gamehost|loadgen):(DOTNET_[A-Za-z0-9_]+=[A-Za-z0-9._]+)$ ]]; then
        if [ "${BASH_REMATCH[1]}" = gamehost ]; then runtime_gamehost+=("${BASH_REMATCH[2]}"); else runtime_loadgen+=("${BASH_REMATCH[2]}"); fi
      elif [[ "${2:-}" =~ ^caddy:((GOMEMLIMIT|GOGC)=[A-Za-z0-9._]+)$ ]]; then
        runtime_caddy+=("${BASH_REMATCH[1]}")
      else
        usage "--runtime gamehost|loadgen:DOTNET_NAME=value or caddy:GOMEMLIMIT|GOGC=value, not '${2:-}'"
      fi
      shift 2
      ;;
    *) usage "unknown argument $1" ;;
  esac
done
[[ "$steps" =~ ^[0-9]+(,[0-9]+)*$ ]] || usage "--steps P1,P2,... is required"
players="${steps##*,}"
case "$disruption" in
  "") reconnect="${reconnect:-false}" ;;
  switch | kill | db-restart | stop) [ -z "$reconnect" ] || usage "--reconnect goes with no disruption"; reconnect=true ;;
  deploy-api | caddy-reload | bus-loss) [ -z "$reconnect" ] || usage "--reconnect goes with no disruption"; reconnect=false ;;
esac
[[ "$reconnect" =~ ^(true|false)$ ]] || usage "--reconnect true|false"
args+=(--reconnect "$reconnect")
if [ "$disruption" = stop ] && [ "$taixiu_bets" != true ]; then
  usage "--stop-after goes with --taixiu-bets-per-second: its verdict (V7) is about the round the stop ends"
fi
if [ -n "$taixiu_phase" ]; then
  [[ "$disruption" =~ ^(kill|switch|stop)$ ]] || usage "--taixiu-phase goes with --kill-after, --switch-after or --stop-after"
  [ "$taixiu_bets" = true ] || usage "--taixiu-phase goes with --taixiu-bets-per-second"
fi
if [ "$pin" = true ]; then
  [ -z "$disruption" ] || usage "--pin goes with no disruption: one starts or restarts containers, and they come back unpinned"
  pin_slow_ms="${pin_slow_ms:-20}"
elif [ -n "$pin_slow_ms" ]; then
  usage "--pin-slow-ms goes with --pin"
fi
# The card tables: on when the stack was staged with them. Players seated at them only there, and only where a verdict
# judges what became of their rounds: V16 (bets) or a switch.
tables_on=false
if [ -f "$STAGING_DIR/tables.env" ]; then tables_on=true; fi
if [ "$tienlen" = true ]; then
  [ "$tables_on" = true ] || usage "--tienlen-players needs a stack with the card tables (tools/vps.sh stage --keep --tables)"
  if [ "$taixiu_bets" != true ] && [ "$disruption" != switch ]; then
    usage "--tienlen-players goes with --taixiu-bets-per-second or --switch-after: the verdicts that judge the tables"
  fi
  if [ -n "$disruption" ] && [ "$disruption" != switch ]; then
    usage "--tienlen-players goes with no disruption but --switch-after (a kill under the tables, M3, is not built)"
  fi
fi
baseline_dir=""
if [ -n "$baseline" ]; then
  if [ "$taixiu_bets" != true ] && [ -z "$disruption" ]; then usage "--baseline goes with a run that has a verdict: --taixiu-bets-per-second or a disruption"; fi
  baseline_dir="$HOME/load-reports/$baseline"
  [ -f "$baseline_dir/report.json" ] || usage "--baseline $baseline: no run's report at $baseline_dir/report.json"
fi
# What load-taixiu.sh is asked to wait for: the phase — but a round's last moments are not the same for a kill, which
# must leave the host no time to be back for the close (closing), and for a switch or a stop, which act through the
# driver's drain and must reach it while it still closes the round itself (guard).
taixiu_wait="$taixiu_phase"
if [ "$taixiu_phase" = closing ] && [ "$disruption" != kill ]; then taixiu_wait=guard; fi

[ -f "$env_file" ] || { echo "load.sh: no staging stack (tools/vps.sh stage --keep first)" >&2; exit 1; }
# The staging lock (stage.sh, load-self-test.sh): taken here, unless a caller holding it runs this inside it — then fd 9 is
# that lock already, and opening the file again would wait for it forever.
if [ "$(readlink -f /proc/self/fd/9 2>/dev/null)" != "$(readlink -f "$STAGING_DIR/.lock")" ]; then
  exec 9> "$STAGING_DIR/.lock"
fi
flock 9

source deploy/scripts/tags.sh "$project" "$state"
# The stack must run this very checkout: a load run measures what is staged, not a mix.
if ! bash deploy/scripts/verify-revision.sh "$project" "$state" >/dev/null; then
  echo "load.sh: staging does not run this checkout ($(git rev-parse HEAD)): tools/vps.sh stage --keep on this commit first" >&2
  exit 1
fi

stamp="$(date -u +%Y%m%dT%H%M%SZ)"
reports="$HOME/load-reports"
out="$reports/$stamp"
mkdir -p "$out"
# The 20 most recent runs kept, and every one the documents cite (review P4.6 round 5).
bash deploy/scripts/prune-load-reports.sh "$reports" docs

# This run's runtime settings, each file written whole (empty: the image's own). The serving gamehost is brought to them
# the way a deploy would (gamehost.sh: unchanged — same tag, same configuration — nothing happens; else the idle colour
# starts with them and the serving one drains), before the idle baseline is sampled.
write_runtime() { # $1 = service, then its settings
  local file="$STAGING_DIR/runtime-$1.env"
  shift
  if [ $# -gt 0 ]; then printf '%s\n' "$@"; fi > "$file.tmp"
  mv "$file.tmp" "$file"
}
serving_colour() { bash deploy/scripts/gamehost.sh env "$project" "$state" | sed -n 's/^GAMEHOST_ACTIVE=//p'; }

# --- a pinned run (--pin): what it changes, and the way back ----------------------------------------------------------------
# The run's own runtime settings, as it would have them without --pin: what the stack is brought back to.
own_gamehost=("${runtime_gamehost[@]}")
own_loadgen=("${runtime_loadgen[@]}")
own_caddy=("${runtime_caddy[@]}")
sampler=""
watchdog=""
disruptor=""
pinner=""
pin_began=false
put_back_done=false
role_set=false
pinned_containers=()
all_cpus=""
before_slow=""
before_parameters=""
proof=""
by_session=false
owner_sql() { docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c "$1"; }
# What a NEW session of the runtime role is given for a setting, in the setting's own unit (pg_settings: ms, bytes) —
# asked of such a session (the image trusts its own socket) or, where none can be opened, of the role's entry in the
# catalog: pin.json says which proof it was.
role_setting() { # $1 = the setting's name
  if [ "$by_session" = true ]; then
    docker exec "$project-postgres-1" psql -U "$runtime_role" -d platform -At -c "SELECT setting FROM pg_settings WHERE name = '$1'" 2>> "$out/pin.log"
  else
    owner_sql "SELECT coalesce((SELECT split_part(setting, '=', 2) FROM unnest(rolconfig) AS setting WHERE setting LIKE '$1=%'), 'server default') FROM pg_roles WHERE rolname = '$runtime_role'" 2>> "$out/pin.log"
  fi
}
has_setting() { # $1 = a variable's name, then settings NAME=value
  local name="$1" setting
  shift
  for setting in "$@"; do
    if [ "${setting%%=*}" = "$name" ]; then return 0; fi
  done
  return 1
}
cpuset_of() { docker inspect -f '{{.HostConfig.CpusetCpus}}' "$1" 2>> "$out/pin.log"; }
pin_container() { # $1 = container, $2 = its CPUs: changed in place, and read back
  pinned_containers+=("$1")
  docker update --cpuset-cpus "$2" "$1" >> "$out/pin.log" 2>&1 && [ "$(cpuset_of "$1")" = "$2" ]
}
# The way back, once, whatever the run reached — at its end, and from the trap of a run that was killed: every cpuset this
# run narrowed is widened to all CPUs again (Docker cannot clear one: all of them is what "none" means), the role's
# settings are reset and read back from a new session, and the game host and Caddy are brought to the run's own runtime
# settings — a new colour and a new Caddy, sized by the box, unpinned by their creation, with sessions of their own.
put_back() {
  if [ "$pin" != true ] || [ "$pin_began" != true ] || [ "$put_back_done" = true ]; then return 0; fi
  put_back_done=true
  local cpusets=true postgres=true runtime=true name containers="" slow_after parameters_after
  if [ -n "$pinner" ]; then kill "$pinner" 2>/dev/null || true; fi
  for name in "${pinned_containers[@]}"; do
    containers+="${containers:+,}\"$name\""
    docker inspect "$name" > /dev/null 2>&1 || continue
    docker update --cpuset-cpus "$all_cpus" "$name" >> "$out/pin.log" 2>&1 && [ "$(cpuset_of "$name")" = "$all_cpus" ] || cpusets=false
  done
  if [ "$role_set" = true ]; then
    owner_sql "ALTER ROLE $runtime_role RESET log_min_duration_statement" >> "$out/pin.log" 2>&1 || postgres=false
    owner_sql "ALTER ROLE $runtime_role RESET log_parameter_max_length" >> "$out/pin.log" 2>&1 || postgres=false
    slow_after="$(role_setting log_min_duration_statement || true)"
    parameters_after="$(role_setting log_parameter_max_length || true)"
    if [ "$slow_after" != "$before_slow" ] || [ "$parameters_after" != "$before_parameters" ]; then postgres=false; fi
  fi
  write_runtime gamehost "${own_gamehost[@]}"
  write_runtime loadgen "${own_loadgen[@]}"
  write_runtime caddy "${own_caddy[@]}"
  bash deploy/scripts/gamehost.sh deploy "$project" "$state" "$GAMEHOST_TAG" -- "${compose[@]}" >> "$out/pin.log" 2>&1 || runtime=false
  "${compose[@]}" up -d --no-deps --wait caddy >> "$out/pin.log" 2>&1 || runtime=false
  printf '{"pinned":true,"cpus":%s,"cpusets":{"drivers":"%s","served":"%s"},"containers":[%s],"generatorPinned":%s,"slowStatementsMs":%s,"role":"%s","before":{"log_min_duration_statement":"%s","log_parameter_max_length":"%s"},"proof":"%s","putBack":{"cpusets":%s,"postgres":%s,"runtime":%s}}\n' \
    "${cpus_on_box:-null}" "$pin_drivers" "$pin_served" "$containers" "$([ -s "$out/pin-generator.txt" ] && echo true || echo false)" "$pin_slow_ms" \
    "$runtime_role" "$before_slow" "$before_parameters" "$proof" "$cpusets" "$postgres" "$runtime" > "$out/pin.json"
  if [ "$cpusets" != true ] || [ "$postgres" != true ] || [ "$runtime" != true ]; then
    echo "load: WARNING: the pinned run was NOT put back whole (cpusets: $cpusets, the role's settings: $postgres, the runtime settings: $runtime) — see $out/pin.log." \
         "By hand: docker update --cpuset-cpus $all_cpus <container> for each of ${pinned_containers[*]:-none};" \
         "docker exec $project-postgres-1 psql -U platform_owner -d platform -c 'ALTER ROLE $runtime_role RESET log_min_duration_statement' (and RESET log_parameter_max_length);" \
         "then any load run without --pin brings the game host and Caddy back." >&2
  fi
}
leave() {
  put_back || true
  # shellcheck disable=SC2086 # each a process id, or nothing
  kill $sampler $watchdog $disruptor $pinner 2>/dev/null || true
}
trap leave EXIT

if [ "$pin" = true ]; then
  # A run that is killed still goes back: the signal ends the script through its EXIT trap.
  trap 'exit 129' HUP
  trap 'exit 130' INT
  trap 'exit 143' TERM
  cpus_on_box="${LOAD_CPUS:-$(nproc --all)}"
  drivers_count="$(python3 -B deploy/scripts/load-box.py cpus "$pin_drivers")"
  served_count="$(python3 -B deploy/scripts/load-box.py cpus "$pin_served")"
  if ! [[ "$cpus_on_box" =~ ^[0-9]+$ ]] || [ "$cpus_on_box" -lt $((drivers_count + served_count)) ]; then
    echo "load.sh: --pin gives the driving side CPUs $pin_drivers and the served side CPUs $pin_served: this machine has ${cpus_on_box:-no known number of} CPUs" >&2
    exit 1
  fi
  all_cpus="0-$((cpus_on_box - 1))"
  : > "$out/pin.log"
  if docker exec "$project-postgres-1" psql -U "$runtime_role" -d platform -At -c "SELECT 1" > /dev/null 2>> "$out/pin.log"; then
    by_session=true
    proof="a new session of $runtime_role"
  else
    proof="the role's entry in the catalog (no session of $runtime_role could be opened from the database's own socket)"
  fi
  # A role's settings left by a pinned run that was killed outright (no trap runs then): reset first, and said — "before"
  # is what the server gives, not what such a run left.
  if owner_sql "SELECT coalesce(array_to_string(rolconfig, ','), '') FROM pg_roles WHERE rolname = '$runtime_role'" 2>> "$out/pin.log" |
       grep -Eq 'log_min_duration_statement=|log_parameter_max_length='; then
    echo "load: role $runtime_role still carried a pinned run's log settings (a run killed before it could put them back): reset first"
    owner_sql "ALTER ROLE $runtime_role RESET log_min_duration_statement" >> "$out/pin.log" 2>&1
    owner_sql "ALTER ROLE $runtime_role RESET log_parameter_max_length" >> "$out/pin.log" 2>&1
  fi
  before_slow="$(role_setting log_min_duration_statement)" && before_parameters="$(role_setting log_parameter_max_length)" ||
    { echo "load.sh: the runtime role's log settings could not be read ($out/pin.log): nothing was changed" >&2; exit 1; }
  # From this line on there is a way back to take, whatever becomes of the run.
  pin_began=true
  role_set=true
  owner_sql "ALTER ROLE $runtime_role SET log_min_duration_statement = $pin_slow_ms" >> "$out/pin.log" 2>&1 &&
    owner_sql "ALTER ROLE $runtime_role SET log_parameter_max_length = 0" >> "$out/pin.log" 2>&1 ||
    { echo "load.sh: the slow-statement log could not be set for role $runtime_role ($out/pin.log)" >&2; exit 1; }
  slow_now="$(role_setting log_min_duration_statement || true)"
  parameters_now="$(role_setting log_parameter_max_length || true)"
  if [ "$slow_now" != "$pin_slow_ms" ] || [ "$parameters_now" != 0 ]; then
    echo "load.sh: a new session of role $runtime_role is not given the slow-statement log asked for (log_min_duration_statement: '$slow_now' ms, wanted $pin_slow_ms; log_parameter_max_length: '$parameters_now', wanted 0): the run would log nothing, or a statement's parameters" >&2
    exit 1
  fi
  # Each runtime is told the CPUs it will have — it sizes its heaps, its workers and its schedulers by the count it sees
  # when it starts, and its cpuset is narrowed only after — unless the run states the count itself.
  has_setting DOTNET_PROCESSOR_COUNT "${runtime_gamehost[@]}" || runtime_gamehost+=("DOTNET_PROCESSOR_COUNT=$served_count")
  has_setting DOTNET_PROCESSOR_COUNT "${runtime_loadgen[@]}" || runtime_loadgen+=("DOTNET_PROCESSOR_COUNT=$drivers_count")
  has_setting GOMAXPROCS "${runtime_caddy[@]}" || runtime_caddy+=("GOMAXPROCS=$drivers_count")
fi
# Which colour serves before this run's settings are applied: a pinned run's game host must be another process afterwards.
colour_before=""
if [ "$pin" = true ]; then colour_before="$(serving_colour)"; fi
write_runtime gamehost "${runtime_gamehost[@]}"
write_runtime loadgen "${runtime_loadgen[@]}"
write_runtime caddy "${runtime_caddy[@]}"
bash deploy/scripts/gamehost.sh deploy "$project" "$state" "$GAMEHOST_TAG" -- "${compose[@]}" > "$out/runtime.log" 2>&1 ||
  { cat "$out/runtime.log" >&2; echo "load.sh: the gamehost did not take this run's runtime settings" >&2; exit 1; }
if [ "$pin" = true ] && [ "$(serving_colour)" = "$colour_before" ]; then
  # The serving colour already ran these settings (a pinned run killed before its way back): its sessions were opened
  # under whatever the role had then. A pinned run's game host is a new process — every session its own, opened now.
  bash deploy/scripts/gamehost.sh switch "$project" "$state" -- "${compose[@]}" >> "$out/runtime.log" 2>&1 ||
    { cat "$out/runtime.log" >&2; echo "load.sh: the gamehost did not switch to a colour of this run's own" >&2; exit 1; }
fi
# Caddy: recreated only if its configuration changed (no socket is open between runs).
"${compose[@]}" up -d --no-deps --wait caddy >> "$out/runtime.log" 2>&1 ||
  { cat "$out/runtime.log" >&2; echo "load.sh: Caddy did not take this run's runtime settings" >&2; exit 1; }
source deploy/scripts/tags.sh "$project" "$state"
# Only the serving colour: the colour tags tags.sh exported stay as they are (a colour that never ran has none).
active="$(serving_colour)"
if [ "$pin" = true ]; then
  # The cpusets, in place, each read back. The generator's container does not exist yet: it is pinned as it appears.
  pin_container "$project-gamehost-$active-1" "$pin_served" && pin_container "$project-postgres-1" "$pin_served" &&
    pin_container "$project-caddy-1" "$pin_drivers" ||
    { echo "load.sh: a container did not take its cpuset ($out/pin.log): the run is not started" >&2; exit 1; }
  echo "load: PINNED — the generator and Caddy on CPUs $pin_drivers, the game host and PostgreSQL on CPUs $pin_served; slow statements of role $runtime_role logged from $pin_slow_ms ms (before: $before_slow)"
fi
# What the serving gamehost's process really has (DOTNET_ variables only: never the connection string), and what the
# generator was given (its report says, phase by phase, which collector it ran).
{
  printf 'runtime: gamehost-%s %s\n' "$active" "$(docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' \
    "$project-gamehost-$active-1" | grep -E '^DOTNET_' | sort | paste -sd ' ')"
  printf 'runtime: loadgen %s\n' "${runtime_loadgen[*]:-(image defaults)}"
  printf 'runtime: caddy %s\n' "$(docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' "$project-caddy-1" |
    grep -E '^GO(MEMLIMIT|GC)=' | sort | paste -sd ' ')"
} > "$out/runtime.txt"
cat "$out/runtime.txt"

if ! docker image inspect "platform/loadgen:$LOADGEN_TAG" >/dev/null 2>&1; then
  "${compose[@]}" --profile load build --quiet loadgen
fi

credentials="$STAGING_DIR/loadgen/credentials.jsonl"
have=0
if [ -f "$credentials" ]; then have="$(grep -c . "$credentials" || true)"; fi
if [ "$have" -lt "$players" ]; then
  echo "load: seeding $players players (staging has $have)"
  "${compose[@]}" --profile load run --rm --no-deps loadgen seed --players "$players" --out /data/credentials.jsonl
fi

# The earlier runs' money, settled before the first socket (see the header): two rounds of Tài Xỉu and a margin (tests
# name a patience of their own).
settle_seconds="${LOAD_SETTLE_SECONDS:-150}"
waited=""
for side in taixiu tables; do
  if ! settled="$(bash "deploy/scripts/load-$side.sh" settled "$project" "$settle_seconds" 2>> "$out/$side.log")"; then
    echo "load.sh: an earlier run's money is not settled after ${settle_seconds}s (load-$side.sh: ${settled:-no answer}): a lobby that does not bet would see its gold move — nothing was started" >&2
    exit 1
  fi
  waited+="${waited:+, }$side ${settled#settled }s"
done
echo "load: the earlier runs' bets and tables are settled (waited: $waited)"

sample() { # every running container of the stack (both gamehost colours, the generator) and the runtime role's database connections, stamped
  local now ids
  now="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  ids="$(docker ps -q --filter "label=com.docker.compose.project=$project")"
  if [ -n "$ids" ]; then
    # shellcheck disable=SC2086 # one argument per id
    docker stats --no-stream --format '{{json .}}' $ids 2>/dev/null | sed "s/^{/{\"at\":\"$now\",/"
  fi
  printf '{"at":"%s","database_connections":%s}\n' "$now" \
    "$(docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c "SELECT count(*) FROM pg_stat_activity WHERE usename = 'platform_app'" 2>/dev/null || echo null)"
  # The host's CPU counters as the kernel has them now — all CPUs, then each: user, nice, system, idle, iowait, irq,
  # softirq, STEAL. Raw: load-box.py makes windows of two consecutive readings, so nothing here remembers anything.
  # Digit for digit (no %d: an awk that counts in 32 bits would cap a counter the kernel keeps in 64); a field an older
  # kernel does not have is 0.
  printf '{"at":"%s","proc_stat":{%s}}\n' "$now" "$(awk '$1 ~ /^cpu[0-9]*$/ {
      line = ""
      for (i = 2; i <= 9; i++) line = line (i > 2 ? "," : "") ($i ~ /^[0-9]+$/ ? $i : 0)
      printf "%s\"%s\":[%s]", sep, $1, line
      sep = ","
    }' "$proc_stat" 2>/dev/null || true)"
  # With the card tables: each game host colour's own database connections (M5), by its address.
  if [ "$tables_on" = true ]; then
    printf '{"at":"%s","gamehost_connections":%s}\n' "$now" "$(bash deploy/scripts/load-tables.sh connections "$project" 2>/dev/null || echo '{}')"
  fi
}
sample > "$out/stats.jsonl"   # the idle baseline, before the first socket
( while true; do sample >> "$out/stats.jsonl"; sleep 4; done ) &
sampler=$!
# The VPS is production's too (risk P4-R4): should its available memory fall under LOAD_MIN_AVAILABLE_MB (default 1500),
# the generator is killed — the run ends there, its report says so — before the kernel's OOM killer picks a process,
# maybe production's.
min_available="${LOAD_MIN_AVAILABLE_MB:-1500}"
(
  while true; do
    available="$(awk '/^MemAvailable:/ { print int($2 / 1024) }' /proc/meminfo)"
    if [ "$available" -lt "$min_available" ]; then
      ids="$(docker ps -q --filter "label=com.docker.compose.project=$project" --filter "label=com.docker.compose.service=loadgen")"
      if [ -n "$ids" ]; then
        # shellcheck disable=SC2086 # one argument per id
        docker kill $ids >/dev/null 2>&1 || true
        printf '{"at":"%s","availableMiB":%s,"limitMiB":%s}\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$available" "$min_available" >> "$out/memory-abort.json"
      fi
    fi
    sleep 2
  done
) &
watchdog=$!

now() { date -u +%Y-%m-%dT%H:%M:%S.%3NZ; }
container_id() { docker inspect -f '{{.Id}}' "$1" 2>/dev/null || echo none; }
running() { [ "$(docker inspect -f '{{.State.Running}}' "$1" 2>/dev/null)" = true ]; }
serving() { # the serving colour's container
  local colour_tags
  colour_tags="$(bash deploy/scripts/gamehost.sh env "$project" "$state")"
  eval "$colour_tags"
  echo "$project-gamehost-$GAMEHOST_ACTIVE-1"
}
rollout() { # this checkout, onto the staging stack
  source deploy/scripts/tags.sh "$project" "$state"
  bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}"
}
now_ms() { date -u +%s%3N; } # the host's clock, which the database's container shares: comparable with load-taixiu.sh's times

# Tài Xỉu's facts, read from the staging database (deploy/scripts/load-taixiu.sh, where all the SQL is). What reading
# them met goes to taixiu.log.
taixiu() { bash deploy/scripts/load-taixiu.sh "$1" "$project" "${@:2}" 2>> "$out/taixiu.log"; }
# A kill, a switch or a stop of a run that bets meets the game (docs/THIET-KE-P5.md §7: V5, V6, V7): as it is now, or once
# its live round is in --taixiu-phase. Each of those disruptions declares five variables local, set from here: tx_then
# (the game at that instant, JSON), tx_round (its live round's id, 0: none), tx_epoch (the lease's), tx_wait (how the
# wait went, JSON) and tx_from (that instant on the host's clock: the rounds opened after it are counted once the run has
# ended — a stop moves it to when its container had exited).
taixiu_meet() { # $1 = a line of load-taixiu.sh now|wait; fails when the game was not seen (in its phase)
  local seen waited rest
  read -r seen tx_round tx_epoch waited rest <<< "$1" || true
  tx_from="$(now_ms)"
  if [ "$seen" = seen ]; then
    tx_then="$rest"
    tx_wait="{\"ok\":true,\"waitedSeconds\":$waited}"
    return 0
  fi
  tx_round=0 tx_epoch=0 tx_then=null
  tx_wait="{\"ok\":false,\"waitedSeconds\":${waited:-0},\"reason\":\"${rest:-load-taixiu.sh did not answer}\"}"
  return 1
}
taixiu_aim() {
  if [ -n "$taixiu_phase" ]; then
    taixiu_meet "$(taixiu wait "$taixiu_wait" || true)"
  else
    taixiu_meet "$(taixiu now || true)"
  fi
}
taixiu_facts() { # $1 = more members, each led by a comma: the "taiXiu" member of a disruption's record (nothing: no bets)
  [ "$taixiu_bets" = true ] || return 0
  local phase=null
  if [ -n "$taixiu_phase" ]; then phase="\"$taixiu_phase\""; fi
  # roundId and fromMs first, as written here: the end of the run reads them back from the record (taixiu_met).
  printf ',"taiXiu":{"roundId":%s,"fromMs":%s,"phase":%s,"wait":%s,"then":%s%s}' "$tx_round" "$tx_from" "$phase" "$tx_wait" "$tx_then" "${1:-}"
}
taixiu_met='"taiXiu":\{"roundId":([0-9]+),"fromMs":([0-9]+),'
# A switch or a stop: when the old host was told to stop — the instant `docker stop` was called, on the host's clock — and
# how long before the close of the round it met that was (negative: after it; null: no round was live, or no instant).
# What a run aimed at a round's last seconds is judged on first (load-verdict.py: outside its window it missed its moment).
taixiu_sent() { # $1 = that instant, in milliseconds (nothing: it was not noted); reads tx_then
  local sent=null before=null
  if [[ "${1:-}" =~ ^[0-9]+$ ]]; then
    sent="$1"
    if [[ "$tx_then" =~ \"closesAtMs\"[[:space:]]*:[[:space:]]*([0-9]+) ]]; then before=$(( BASH_REMATCH[1] - sent )); fi
  fi
  printf ',"stopSentMs":%s,"sentBeforeCloseMs":%s' "$sent" "$before"
}
taixiu_missed() { # $1 = kind: the record of a disruption that did nothing — the game was not seen (in its phase)
  local at
  at="$(now)"
  printf '{"kind":"%s","at":"%s","done":"%s","ok":false,"reason":"the game was not seen%s: nothing was done"%s}\n' \
    "$1" "$at" "$at" "${taixiu_phase:+ in its $taixiu_phase phase}" "$(taixiu_facts)"
}

# Each disruption prints what it did and what changed (disruption.json); its commands write to disruption.log.
disrupt_switch() {
  local before before_id at ok=true done after gate=""
  local tx_round=0 tx_epoch=0 tx_then=null tx_wait=null tx_from=0 tx_sent=""
  before="$(serving)"
  before_id="$(container_id "$before")"
  at="$(now)"
  if [ "$taixiu_bets" = true ]; then
    # The switch meets the game between its two halves (gamehost.sh, GAMEHOST_BEFORE_DRAIN): the new colour serves, then —
    # now, or once the live round is in --taixiu-phase — the old one is told to stop. Whatever the wait answers, the old
    # colour is drained: the new one serves already. The command notes the instant it returns — `docker stop` is what
    # gamehost.sh does next — and returns what the wait did.
    if [ -n "$taixiu_phase" ]; then gate="wait $project $taixiu_wait"; else gate="now $project"; fi
    gate="bash deploy/scripts/load-taixiu.sh $gate > $(printf '%q' "$out/switch-moment.txt") 2>> $(printf '%q' "$out/taixiu.log"); seen=\$?"
    gate="$gate; date -u +%s%3N > $(printf '%q' "$out/switch-sent.txt"); exit \$seen"
  fi
  GAMEHOST_BEFORE_DRAIN="$gate" bash deploy/scripts/gamehost.sh switch "$project" "$state" -- "${compose[@]}" >> "$out/disruption.log" 2>&1 || ok=false
  done="$(now)"
  if [ "$taixiu_bets" = true ]; then
    taixiu_meet "$(cat "$out/switch-moment.txt" 2>/dev/null || true)" || ok=false
    tx_sent="$(cat "$out/switch-sent.txt" 2>/dev/null || true)"
  fi
  after="$(serving)"
  printf '{"kind":"switch","at":"%s","done":"%s","ok":%s,"before":{"container":"%s","id":"%s","runningAfter":%s},"after":{"container":"%s","id":"%s"}%s}\n' \
    "$at" "$done" "$ok" "$before" "$before_id" "$(running "$before" && echo true || echo false)" "$after" "$(container_id "$after")" \
    "$(taixiu_facts "$(taixiu_sent "$tx_sent")")"
}
disrupt_deploy_api() {
  local here gamehost_before api_before at ok=true gamehost_probe api_probe done
  here="$(git rev-parse HEAD)"
  gamehost_before="$(container_id "$(serving)")"
  api_before="$(container_id "$project-api-1")"
  at="$(now)"
  # An api-only commit: one new file in the api's project, so its tag moves and no other service's does. Never pushed;
  # the checkout returns to this commit afterwards. Made without touching the working tree (a temporary index, then
  # commit-tree): written there first, a run killed before its commit left an untracked file that made service_tags.py
  # refuse every later stage, load and stage-down (review P4.6 round 2). Checked out, the file is tracked: the next
  # checkout of any commit removes it.
  local index blob tree probe
  index="$(mktemp)"
  blob="$(printf 'V10 probe of load run %s\n' "$stamp" | git hash-object -w --stdin)"
  GIT_INDEX_FILE="$index" git read-tree HEAD
  GIT_INDEX_FILE="$index" git update-index --add --cacheinfo "100644,$blob,backend/src/Platform.Api/v10-probe.txt"
  tree="$(GIT_INDEX_FILE="$index" git write-tree)"
  rm -f "$index"
  probe="$(git -c user.name=load.sh -c user.email=load@localhost commit-tree "$tree" -p "$here" -m "V10 probe (staging only, never pushed)")"
  git checkout --quiet --force --detach "$probe"
  ( rollout ) >> "$out/disruption.log" 2>&1 || ok=false
  gamehost_probe="$(container_id "$(serving)")"
  api_probe="$(container_id "$project-api-1")"
  git checkout --quiet --force --detach "$here"
  ( rollout ) >> "$out/disruption.log" 2>&1 || ok=false
  done="$(now)"
  printf '{"kind":"deploy-api","at":"%s","done":"%s","ok":%s,"gamehost":{"before":"%s","probe":"%s","after":"%s"},"api":{"before":"%s","probe":"%s","after":"%s"}}\n' \
    "$at" "$done" "$ok" "$gamehost_before" "$gamehost_probe" "$(container_id "$(serving)")" \
    "$api_before" "$api_probe" "$(container_id "$project-api-1")"
}
disrupt_caddy_reload() {
  local at ok=true done
  at="$(now)"
  docker exec "$project-caddy-1" caddy reload --config /etc/caddy/Caddyfile --adapter caddyfile --force >> "$out/disruption.log" 2>&1 || ok=false
  done="$(now)"
  printf '{"kind":"caddy-reload","at":"%s","done":"%s","ok":%s}\n' "$at" "$done" "$ok"
}
disrupt_kill() {
  local target pid address restarts_before at ok=true healthy=false done leftover
  local tx_round=0 tx_epoch=0 tx_then=null tx_wait=null tx_from=0 killer="" watcher="" killed_ms lease=null
  target="$(serving)"
  pid="$(docker inspect -f '{{.State.Pid}}' "$target")"
  address="$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$target")"
  restarts_before="$(docker inspect -f '{{.RestartCount}}' "$target")"
  if [ "$taixiu_bets" = true ]; then
    if [ "$taixiu_phase" = closing ]; then
      # Aimed at the last moments before a close, the kill has no time for a container to start: its helper runs already,
      # and the kill is a `docker exec` away. It removes itself, at the latest when its sleep ends; one that a run killed
      # outright left behind would still hold the name.
      killer="$project-load-killer"
      docker rm -f "$killer" >> "$out/disruption.log" 2>&1 || true
      docker run -d --rm --pid=host --network none --label platform.scratch=1 --name "$killer" "$helper_image" sleep "$killer_seconds" \
        >> "$out/disruption.log" 2>&1 || ok=false
    fi
    if ! taixiu_aim; then
      if [ -n "$killer" ]; then docker rm -f "$killer" >> "$out/disruption.log" 2>&1 || true; fi
      taixiu_missed kill
      return
    fi
    # Who drives the rounds, look by look from before the kill: when the lease's epoch moved — the restarted process took
    # it back — and whether the round was still open, or closed, at the last look before that (the verdict tells from
    # these whether a driver was there when betting had to close).
    taixiu lease "$tx_epoch" "$tx_round" "$lease_watch_seconds" > "$out/lease.json" &
    watcher=$!
  fi
  at="$(now)"
  # From the host's PID namespace, as a crash or the OOM killer would end it: Docker did not stop it, so its restart
  # policy brings it back (`docker kill` counts as a stop by hand: no restart).
  if [ -n "$killer" ]; then
    docker exec "$killer" bash -c "kill -9 $pid" >> "$out/disruption.log" 2>&1 || ok=false
  else
    docker run --rm --pid=host --network none --label platform.scratch=1 "$helper_image" bash -c "kill -9 $pid" >> "$out/disruption.log" 2>&1 || ok=false
  fi
  # The process is dead from here on, at the latest.
  killed_ms="$(now_ms)"
  if [ -n "$killer" ]; then docker rm -f "$killer" >> "$out/disruption.log" 2>&1 || true; fi
  for _ in $(seq 1 120); do
    if [ "$(docker inspect -f '{{.RestartCount}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' "$target")" = "$((restarts_before + 1)) healthy" ]; then
      healthy=true
      break
    fi
    sleep 0.5
  done
  done="$(now)"
  if [ -n "$watcher" ]; then
    wait "$watcher" || true
    lease="$(cat "$out/lease.json" 2>/dev/null || true)"
    [[ "$lease" == \{*\} ]] || lease=null
  fi
  # A connection the killed process held that the database never let go of: from its address, older than the kill.
  sleep 30
  leftover="$(docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c \
    "SELECT count(*) FROM pg_stat_activity WHERE client_addr = '$address' AND backend_start < '$at'" 2>>"$out/disruption.log" || echo null)"
  printf '{"kind":"kill","at":"%s","done":"%s","ok":%s,"container":"%s","restartsBefore":%s,"restartsAfter":%s,"healthyAgain":%s,"leftoverConnections":%s%s}\n' \
    "$at" "$done" "$ok" "$target" "$restarts_before" "$(docker inspect -f '{{.RestartCount}}' "$target")" "$healthy" "${leftover:-null}" \
    "$(taixiu_facts ",\"killedMs\":$killed_ms,\"lease\":$lease")"
}
disrupt_stop() {
  local target at ok=true exited=false exit_code=null stopped healthy=false done line
  local tx_round=0 tx_epoch=0 tx_then=null tx_wait=null tx_from=0 tx_exit=null tx_sent=""
  target="$(serving)"
  if ! taixiu_aim; then
    taixiu_missed stop
    return
  fi
  at="$(now)"
  # A full stop, as `docker compose stop` or a maintenance: SIGTERM and the grace a drain gets, no other colour started.
  # Nobody takes the lease the driver offers, so it ends the round itself — an open one refunded, a closed one settled —
  # before the process exits (docs/THIET-KE-P5.md §4.8). Docker does not restart a container stopped by hand.
  tx_sent="$(now_ms)"
  docker stop -t "$gamehost_grace_seconds" "$target" >> "$out/disruption.log" 2>&1 || ok=false
  if ! running "$target"; then
    exited=true
    exit_code="$(docker inspect -f '{{.State.ExitCode}}' "$target" 2>>"$out/disruption.log" || echo null)"
  fi
  stopped="$(now)"
  # The game at the instant its only host had gone: no process can move it until one starts — and a round opened from
  # here on is the restarted host's.
  tx_from="$(now_ms)"
  line="$(taixiu now "$tx_round" || true)"
  if [ "${line%% *}" = seen ]; then read -r _ _ _ _ tx_exit <<< "$line"; fi
  docker start "$target" >> "$out/disruption.log" 2>&1 || ok=false
  for _ in $(seq 1 120); do
    if [ "$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{end}}' "$target")" = healthy ]; then
      healthy=true
      break
    fi
    sleep 0.5
  done
  done="$(now)"
  printf '{"kind":"stop","at":"%s","stoppedAt":"%s","done":"%s","ok":%s,"container":"%s","exited":%s,"exitCode":%s,"healthyAgain":%s%s}\n' \
    "$at" "$stopped" "$done" "$ok" "$target" "$exited" "${exit_code:-null}" "$healthy" \
    "$(taixiu_facts "$(taixiu_sent "$tx_sent"),\"atExit\":$tx_exit")"
}
disrupt_bus_loss() {
  local target address at ok=true round ended each="" cut back backs="" waited done
  target="$(serving)"
  address="$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$target")"
  at="$(now)"
  # The serving gamehost's bus listener (PostgresClusterBus.ListenerName) cut from the database's side, three times,
  # 20 s apart: each time it must come back, spread, and the lobbies and the sweep reconcile. pg_terminate_backend in the
  # select list over the listener's own row, never in a WHERE clause.
  for round in 1 2 3; do
    # The database's clock at the cut: the listener back is a session that started after it.
    cut="$(docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c "SELECT clock_timestamp()" 2>>"$out/disruption.log" || true)"
    ended="$(docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c \
      "SELECT pg_terminate_backend(pid) FROM (SELECT pid FROM pg_stat_activity WHERE application_name = 'platform-bus-listener' AND client_addr = '$address') AS listener" \
      2>>"$out/disruption.log" | grep -c '^t$' || true)"
    echo "round $round: $ended listener(s) ended" >> "$out/disruption.log"
    # Per cut, never summed: two in one and none in another add up to three as well (review P4.6 round 1).
    each="$each${each:+,}$ended"
    # Back and LISTENing within 15 s, seen from the database: the ends above show the listener was up before each cut; this
    # shows it came back after each — after the last one too, which no later cut looks at (review P4.6 round 3: connections
    # summed over the window passed a last cut the listener never came back from).
    back=false
    for waited in $(seq 1 30); do
      sleep 0.5
      if [ "$(docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c \
        "SELECT count(*) FROM pg_stat_activity WHERE application_name = 'platform-bus-listener' AND client_addr = '$address' AND query LIKE 'LISTEN%' AND backend_start > '$cut'" \
        2>>"$out/disruption.log" || echo 0)" = 1 ]; then
        back=true
        break
      fi
    done
    echo "round $round: listener back: $back after ${waited} x 0.5 s" >> "$out/disruption.log"
    backs="$backs${backs:+,}$back"
    [ "$round" -eq 3 ] || sleep $((20 - waited / 2))
  done
  done="$(now)"
  printf '{"kind":"bus-loss","at":"%s","done":"%s","ok":%s,"container":"%s","losses":3,"listenersEnded":[%s],"listenersBack":[%s]}\n' \
    "$at" "$done" "$ok" "$target" "$each" "$backs"
}
disrupt_db_restart() {
  local target pid at ok=true killed started answered=false address count peak=0 samples="" healthy=false done
  target="$(serving)"
  at="$(now)"
  # As a restart: PostgreSQL's fast shutdown (the image's stop signal) ends every connection; the name `postgres` is gone
  # from the network until it starts again.
  docker stop -t 60 "$project-postgres-1" >> "$out/disruption.log" 2>&1 || ok=false
  sleep 5
  # Then every socket must open and log in again through a database that is down, as after a host reboot: the serving
  # gamehost's process is killed from the host's PID namespace (V13's way) and Docker restarts it.
  pid="$(docker inspect -f '{{.State.Pid}}' "$target")"
  killed="$(now)"
  docker run --rm --pid=host --network none --label platform.scratch=1 "$helper_image" bash -c "kill -9 $pid" >> "$out/disruption.log" 2>&1 || ok=false
  sleep 25
  started="$(now)"
  docker start "$project-postgres-1" >> "$out/disruption.log" 2>&1 || ok=false
  # From the database's start, once a second for 90 s: the gamehost's connections (by its address: Docker restarted the
  # same container), while the sockets that waited come back through its gate.
  for _ in $(seq 1 90); do
    address="$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$target")"
    count="$(docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c \
      "SELECT count(*) FROM pg_stat_activity WHERE client_addr = '$address'" 2>/dev/null || true)"
    if [[ "$count" =~ ^[0-9]+$ ]]; then
      answered=true
      samples+="${samples:+,}$count"
      if [ "$count" -gt "$peak" ]; then peak="$count"; fi
    else
      samples+="${samples:+,}null"
    fi
    sleep 1
  done
  if [ "$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{end}}' "$target")" = healthy ]; then healthy=true; fi
  done="$(now)"
  printf '{"kind":"db-restart","at":"%s","killedAt":"%s","startedAt":"%s","done":"%s","ok":%s,"container":"%s","databaseAnswered":%s,"connectionsPeak":%s,"connections":[%s],"healthyAgain":%s}\n' \
    "$at" "$killed" "$started" "$done" "$ok" "$target" "$answered" "$peak" "$samples" "$healthy"
}
if [ -n "$disruption" ]; then
  ( sleep "$delay"; "disrupt_${disruption//-/_}" > "$out/disruption.json" ) &
  disruptor=$!
fi

echo "load: run ${args[*]} against https://staging.platform.internal ($(git rev-parse HEAD))${disruption:+, $disruption after ${delay}s}; report in $out"
started="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
started_ms="$(now_ms)"
if [ "$pin" = true ]; then
  # The generator's container, pinned the moment Docker lists it — its runtime already knows its count of CPUs, and no
  # socket is open yet. pin-generator.txt says that it was.
  (
    for _ in $(seq 1 600); do
      ids="$(docker ps -q --filter "label=com.docker.compose.project=$project" --filter "label=com.docker.compose.service=loadgen")"
      if [ -n "$ids" ]; then
        # shellcheck disable=SC2086 # one argument per id
        docker update --cpuset-cpus "$pin_drivers" $ids >> "$out/pin.log" 2>&1 && echo "$pin_drivers" > "$out/pin-generator.txt"
        break
      fi
      sleep 0.2
    done
  ) &
  pinner=$!
fi
status=0
"${compose[@]}" --profile load run --rm --no-deps loadgen run --credentials /data/credentials.jsonl \
  --origin https://staging.platform.internal --ca /trust/root.crt --report "/data/report-$stamp.json" "${args[@]}" |
  tee "$out/generator.txt" || status=${PIPESTATUS[0]}
kill "$sampler" "$watchdog" 2>/dev/null || true
if [ -f "$out/memory-abort.json" ]; then
  echo "load: ABORTED — the VPS ran low on memory, the generator was killed: $(head -1 "$out/memory-abort.json")" >&2
fi
wait "$sampler" 2>/dev/null || true
if [ -n "$disruptor" ]; then
  # A disruption still going (a rollout that builds, the wait after a kill) is waited for: the verdict needs its record.
  wait "$disruptor" || true
fi
sample >> "$out/stats.jsonl"
if [ ! -f "$STAGING_DIR/loadgen/report-$stamp.json" ]; then
  echo "load: the generator wrote no report (exit $status): see $out/generator.txt" >&2
  exit "$(( status == 0 ? 1 : status ))"
fi
mv "$STAGING_DIR/loadgen/report-$stamp.json" "$out/report.json"

# What each gamehost colour itself saw over the same time (RealtimeMetricsLog): its pong timing, gate, closes, GC and
# CPU. A drained colour is stopped, not removed: its lines are still there. Each line names its container.
: > "$out/metrics.log"
for colour in blue green; do
  container="$project-gamehost-$colour-1"
  docker inspect "$container" >/dev/null 2>&1 || continue
  docker logs --since "$started" "$container" 2>&1 |
    grep -F '"Category":"Platform.GameHost.Realtime.RealtimeMetricsLog"' |
    sed "s/^{/{\"Container\":\"$container\",/" >> "$out/metrics.log" || true
done

# The card tables as the database holds them once every seat has left — read first: the reconciliation below then sees
# every round ended.
tables_after=null
if [ "$tables_on" = true ] && { [ "$taixiu_bets" = true ] || [ -n "$disruption" ]; }; then
  tables_after="$(bash deploy/scripts/load-tables.sh after "$project" "$started_ms" 2>> "$out/tables.log" || true)"
  [[ "$tables_after" == \{*\} ]] || tables_after=null
fi

# A run that bet on Tài Xỉu: the game as the database holds it now that the run has ended — how the round a disruption met
# ended, the rounds settled, voided and stuck, the bets of the generator's players — and the ledger and the rounds
# reconciled once more, now. Added to the disruption's record for its verdict; without a disruption they are the record
# of the run itself, taixiu.json, which V16's verdict judges.
taixiu_line=""
judged=""
clean=null
reconciliation=""
if [ -n "$disruption" ]; then judged="$out/disruption.json"; fi
if [ "$taixiu_bets" = true ]; then
  record="$out/taixiu.json"
  round_id=0
  from_ms="$started_ms"
  if [ -n "$disruption" ]; then
    record="$out/disruption.json"
    # The round the disruption met, and the instant from which the rounds opened afterwards are counted (taixiu_facts).
    if [[ "$(cat "$record" 2>/dev/null || true)" =~ $taixiu_met ]]; then
      round_id="${BASH_REMATCH[1]}"
      from_ms="${BASH_REMATCH[2]}"
    fi
  else
    printf '{"kind":"v16","startedMs":%s}\n' "$started_ms" > "$record"
    judged="$record"
  fi
  after="$(taixiu after "$round_id" "$started_ms" "$from_ms" || true)"
  [[ "$after" == \{*\} ]] || after=null
  read -r clean reconciliation <<< "$(bash deploy/scripts/load-taixiu.sh reconcile "$project" "$out/reconcile.log" 2>> "$out/taixiu.log" || echo null)"
  if [ -n "$disruption" ] && [ ! -s "$record" ]; then
    # Its verdict says so; a record made here of these facts alone would read as a disruption's.
    echo "load: the disruption left no record: Tài Xỉu's facts are not added to it" >&2
  else
    bash deploy/scripts/load-taixiu.sh record "$record" "$after" "$clean" "$reconciliation" 2>> "$out/taixiu.log" ||
      echo "load: Tài Xỉu's facts could not be added to $record ($out/taixiu.log)" >&2
  fi
  taixiu_line="taixiu after the run: reconciliation clean: $clean ($reconciliation)  the game: $after"
fi
tables_line=""
if [ "$tables_on" = true ] && [ -n "$judged" ]; then
  # The ledger reconciled once — here, unless the run bet and it was above.
  if [ "$taixiu_bets" != true ]; then
    read -r clean reconciliation <<< "$(bash deploy/scripts/load-taixiu.sh reconcile "$project" "$out/reconcile.log" 2>> "$out/tables.log" || echo null)"
  fi
  if [ -n "$disruption" ] && [ ! -s "$judged" ]; then
    echo "load: the disruption left no record: the tables' facts are not added to it" >&2
  else
    bash deploy/scripts/load-tables.sh record "$judged" "$tables_after" "$out/stats.jsonl" "$clean" "$reconciliation" 2>> "$out/tables.log" ||
      echo "load: the tables' facts could not be added to $judged ($out/tables.log)" >&2
  fi
  tables_line="tables after the run: reconciliation clean: $clean  the tables: $tables_after"
fi

if [ "$pin" = true ]; then
  # PostgreSQL's own log of the run, read once and counted by kind: no line of it, and nothing of a statement beyond its
  # first two words, is written anywhere (load-box.py slow).
  docker logs --since "$started" "$project-postgres-1" 2>&1 |
    python3 -B deploy/scripts/load-box.py slow "$out/report.json" "$out/metrics.log" "$pin_slow_ms" > "$out/slow.json" 2>> "$out/pin.log" ||
    { rm -f "$out/slow.json"; echo "load: PostgreSQL's log could not be read ($out/pin.log): the run has no count of its slow statements" >&2; }
  put_back
fi
python3 -B deploy/scripts/load-box.py record "$out" || echo "load: what the box did could not be recorded (box.json)" >&2

{
  cat "$out/runtime.txt"
  python3 -B deploy/scripts/load-summary.py "$out/report.json" "$out/stats.jsonl" "$out/metrics.log" "$out/box.json"
  if [ -n "$taixiu_line" ]; then echo; echo "$taixiu_line"; fi
  if [ -n "$tables_line" ]; then echo; echo "$tables_line"; fi
} | tee "$out/summary.txt"
if [ -n "$judged" ]; then
  # A disruption's verdict — or V16's, of a run that bet with nothing disrupted: the generator's own exit is one of its
  # checks, and a run that only printed its numbers and exited 0 would pass whatever they were.
  verdict=0
  python3 -B deploy/scripts/load-verdict.py ${baseline_dir:+--baseline "$baseline_dir"} "$out/report.json" "$judged" "$out/metrics.log" "$out/box.json" |
    tee "$out/verdict.txt" ||
    verdict=${PIPESTATUS[0]}
  if [ -z "$disruption" ]; then
    # V16's verdict prints every number it judged and the ones it only reports: with the summary, one file to read.
    { echo; echo "verdict (verdict.txt):"; cat "$out/verdict.txt"; } >> "$out/summary.txt"
  fi
  echo "load: generator exit $status, verdict exit $verdict; files in $out"
  exit "$verdict"
fi
echo "load: generator exit $status; files in $out"
exit "$status"
