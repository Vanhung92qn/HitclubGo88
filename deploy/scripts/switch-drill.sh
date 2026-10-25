#!/usr/bin/env bash
# The drill of the operator's switch (docs/VAN-HANH.md "Tạm dừng một game"; docs/THIET-KE-P5.md §4.14): on the staging
# stack `stage --keep` left up, Tài Xỉu is closed while a round takes bets, watched, and opened again — and what was seen
# is judged (deploy/scripts/switch-drill-verdict.py), one line a check:
#   before the drill the game ran — its switch open, its lease held, a round live or young;
#   the switch was closed while a round took bets (game-switch close: changed:true);
#   the round it met was played to its end — closed, then settled, never voided;
#   no round opens while closed — looked at for a round and a half of that round's own length past its paying time;
#   what game-status itself says of the host that drives (switch_unknown_to_driver), at every look while closed: never
#   true; null — "cannot tell" — until a round could have been due; false — "honours the switch" — from the instant
#   `game-switch close` said it could tell (tell_after_seconds) on;
#   the lease was kept all along — one holder, holding it since one instant, held at every look;
#   a second close, by another name, changed nothing (changed:false; who closed it, and when, untouched);
#   the switch was opened (changed:true), and the next round opened as soon as it could — within two of the driver's
#   polls of a closed game (RoundDriver.PausedPoll);
#   a game that does not exist is refused by game-status' exit code and leaves nothing; a word that is no command is
#   refused, and starts nothing;
#   afterwards the switch is open.
# AFTERWARDS, WHATEVER HAPPENED (a trap): a switch this drill closed is opened again, and the verdict's last check says
# how the switch was left — a drill that leaves staging's game closed makes every later load run fail for a reason
# nobody will look for. A game found closed BEFORE the drill is not this drill's to open: it stops there, and says who
# closed it.
#
#   --self-test   the drill's own self-test: a commit made in the staging checkout, never pushed — a game host whose
#                 statement that opens a round has lost the switch's condition (TaiXiuRoundStore.OpenAsync) — is rolled
#                 out, the drill run on it, and the verdict must FAIL at exactly three checks — "no round opens while
#                 closed", "game-status never said the driver ignores the switch", "game-status came to say the driver
#                 honours the switch" — and game-status must have said switch_unknown_to_driver at EVERY look that
#                 found a round opened after the close. The exit code is 0 when all of that held. Then this commit is
#                 rolled out again.
#   --check       touches nothing: only tells whether the self-test's mutation still changes the file it names (the
#                 line rewritten, it changes nothing — found by tools/test_switch_drill.py, not at the end of a build).
#   --self-test-program   prints the mutation's file and its sed program; nothing is run.
#
# Prints one line a check (ok / FAIL), then PASS or FAIL. Exit code: 0 on PASS (with --self-test: on the failure
# expected), 1 otherwise, 2 when the drill could not begin. Files in ~/load-reports/switch-drill-<UTC stamp>/: looks.tsv
# (each game-status asked: the phase, its exit code, its answer), rounds.tsv (the rounds' rows as the database had them),
# each command's .out, .err and .exit, verdict.txt.
# Runs on the VPS as `deploy`, invoked by tools/vps.sh switch-drill. Holds the staging lock throughout. About 4 min: a
# round with betting time left, its end, a round and a half more. Staging only: the project is named here.
# Every instant the verdict compares is the database's own; nothing here is decided by how long a command took.
# Usage: bash deploy/scripts/switch-drill.sh [--self-test | --check | --self-test-program]
set -uo pipefail
cd "$(dirname "$0")/../.."

# The self-test's mutation: the one line of the opening statement that makes the database refuse a round of a closed game.
mutated=backend/src/Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs
mutation='/^[[:space:]]*AND {GameSwitchStore\.IsOpen("\$4")}$/d'
self_test=false
case "${1:-}" in
  --self-test-program) printf '%s\t%s\n' "$mutated" "$mutation"; exit 0 ;;
  --check)
    if [ ! -f "$mutated" ] || sed "$mutation" "$mutated" | cmp -s - "$mutated"; then
      echo "FAIL switch-drill --self-test: its mutation changes nothing in $mutated (did its line change?)"
      exit 1
    fi
    echo "ok   switch-drill --self-test: its mutation changes $mutated"
    exit 0 ;;
  --self-test) self_test=true; shift ;;
esac
[ $# -eq 0 ] || { echo "usage: switch-drill.sh [--self-test | --check | --self-test-program]" >&2; exit 2; }

STAGING_DIR="$HOME/staging"
project=platform-staging
state="$STAGING_DIR/gamehost.env"
env_file="$STAGING_DIR/.env"
compose=(docker compose -p "$project" -f deploy/compose.yml -f deploy/compose.staging.yml --env-file "$env_file")
worker="$project-worker-1"
# Tài Xỉu; and a game no migration brings.
game=100
no_game=32767
# Who closes; who tries again. The verdict knows the first by this name.
by=switch-drill
verdict=deploy/scripts/switch-drill-verdict.py

[ -f "$env_file" ] || { echo "switch-drill: no staging stack (tools/vps.sh stage --keep first)" >&2; exit 2; }
if [ -n "$(git status --porcelain)" ]; then
  echo "switch-drill: the staging checkout has changes: refusing to run (and to commit the self-test's mutation) on top of them" >&2
  exit 2
fi
# The lock of stage.sh and load.sh — found on fd 9 when tools/vps.sh took it before moving the checkout.
if [ "$(readlink -f /proc/self/fd/9 2>/dev/null)" != "$(readlink -f "$STAGING_DIR/.lock")" ]; then
  exec 9> "$STAGING_DIR/.lock"
fi
flock 9

here="$(git rev-parse HEAD)"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
out="$HOME/load-reports/switch-drill-$stamp"
mkdir -p "$out"
rollout() { ( source deploy/scripts/tags.sh "$project" "$state" && bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}" ); }
if ! bash deploy/scripts/verify-revision.sh "$project" "$state" > "$out/before.log" 2>&1; then
  echo "switch-drill: staging does not run this checkout ($here): tools/vps.sh stage --keep on this commit first" >&2
  exit 2
fi

# The worker's two commands, each run once in its container, as an operator runs them — each written out by its name:
# the guard of the worker's commands (tools/test_worker_commands.py) reads here what this script asks a worker for.
game_status() { docker exec "$worker" dotnet Platform.Worker.dll game-status "$@"; }
game_switch() { docker exec "$worker" dotnet Platform.Worker.dll game-switch "$@"; }
# Every statement of the drill, on STAGING's database: psql in its own container, as the owner over the local socket.
sql() { docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -v ON_ERROR_STOP=1 -c "$1"; }
field() { python3 -B "$verdict" field "$1"; }
# The database's clock as a rounds document carries it; nothing when there is no document.
db_now() { [ -z "$1" ] || printf '%s' "$1" | field nowMs 2>> "$out/drill.log"; }
# One command, kept whole: NAME.out, NAME.err, NAME.exit. Never fails the script: the verdict reads what it left.
keep() { # $1 = name, then game_status or game_switch and its arguments
  local name="$1" code=0
  shift
  "$@" > "$out/$name.out" 2> "$out/$name.err" || code=$?
  echo "$code" > "$out/$name.exit"
}
# One look: the game as game-status tells it — the phase, the exit code, the line. Prints the line.
look() { # $1 = phase
  local answer code=0
  answer="$(game_status "$game" 2>> "$out/drill.log")" || code=$?
  printf '%s\t%s\t%s\n' "$1" "$code" "$answer" >> "$out/looks.tsv"
  printf '%s\n' "$answer"
}
# The rounds from a session number on, as the database has them at one instant of its own clock.
ms() { echo "(extract(epoch FROM $1) * 1000)::bigint"; }
rounds() { # $1 = label, $2 = the first session number: prints the document
  local document
  document="$(sql "SELECT json_build_object('nowMs', $(ms 'clock_timestamp()'), 'rounds', coalesce((SELECT json_agg(json_build_object(
      'sid', r.sid, 'status', r.status, 'betMs', r.bet_ms, 'payMs', r.pay_ms, 'opensAtMs', $(ms r.opens_at), 'closesAtMs', $(ms r.closes_at),
      'closedAtMs', $(ms r.closed_at), 'settledAtMs', $(ms r.settled_at), 'voidedAtMs', $(ms r.voided_at)) ORDER BY r.sid)
    FROM game.round AS r WHERE r.game_id = $game AND r.sid >= $2), '[]'::json))" 2>> "$out/drill.log")" || document=""
  printf '%s\t%s\n' "$1" "$document" >> "$out/rounds.tsv"
  printf '%s\n' "$document"
}

# --- the self-test's commit, rolled out -------------------------------------------------------------------------------
probe=""
probe_image=""
if [ "$self_test" = true ]; then
  # Made without touching the working tree (a temporary index, then commit-tree), as migrator-drill's probe: a run killed
  # before its commit leaves no file behind that would make service_tags.py refuse every later stage.
  blob="$(sed "$mutation" "$mutated" | git hash-object -w --stdin)"
  if [ "$blob" = "$(git rev-parse "HEAD:$mutated")" ]; then
    echo "switch-drill: --self-test changes nothing in $mutated (did its line change?)" >&2
    exit 2
  fi
  index="$(mktemp)"
  GIT_INDEX_FILE="$index" git read-tree HEAD
  GIT_INDEX_FILE="$index" git update-index --add --cacheinfo "100644,$blob,$mutated"
  tree="$(GIT_INDEX_FILE="$index" git write-tree)"
  rm -f "$index"
  probe="$(git -c user.name=switch-drill -c user.email=switch-drill@localhost commit-tree "$tree" -p "$here" \
    -m "the self-test of switch-drill: a round opens whatever the switch says (staging only, never pushed)")"
fi

closed_by_the_drill=false
restored=false
restore() { # the way back, once: whatever the drill reached
  [ "$restored" = false ] || return 0
  restored=true
  if [ "$closed_by_the_drill" = true ]; then
    # Opened again unless it is open: asked, not assumed — and said when it could not be.
    if [ "$(game_status "$game" 2>> "$out/drill.log" | field switch.open 2>> "$out/drill.log")" != true ]; then
      keep reopen game_switch "$game" open --by "$by" --note "switch-drill $stamp: opened again on the way out"
      [ "$(cat "$out/reopen.exit")" = 0 ] ||
        echo "WARNING: the switch of game $game could not be opened again ($out/reopen.err): docker exec $worker dotnet Platform.Worker.dll game-switch $game open --by <name>" >&2
    fi
  fi
  if [ -n "$probe" ]; then
    git checkout --quiet --force --detach "$here"
    rollout > "$out/back.log" 2>&1 || echo "WARNING: rolling back after the self-test failed ($out/back.log): tools/vps.sh stage --keep again" >&2
  fi
}
trap restore EXIT

if [ -n "$probe" ]; then
  git checkout --quiet --force --detach "$probe"
  if ! rollout > "$out/rollout.log" 2>&1; then
    echo "switch-drill: the self-test's game host could not be rolled out ($out/rollout.log)" >&2
    exit 2
  fi
  probe_image="$( (source deploy/scripts/tags.sh "$project" "$state" && echo "platform/gamehost:$GAMEHOST_TAG") 2>> "$out/drill.log" || true)"
fi

# --- the drill ---------------------------------------------------------------------------------------------------------
drill() {
  local answer newest length_ms need_ms met document opened_from from now misses

  # Before: the game as it stands, and its newest round's own length.
  answer="$(look before)"
  newest="$(printf '%s' "$answer" | field round.sid 2>> "$out/drill.log")"
  [ -n "$newest" ] && document="$(rounds before "$newest")" || document=""
  if [ "$(printf '%s' "$answer" | field switch.open 2>> "$out/drill.log")" != true ] ||
     [ "$(printf '%s' "$answer" | field lease.held 2>> "$out/drill.log")" != true ] || [ -z "$document" ]; then
    echo "switch-drill: the game does not run as the drill needs it (its switch open, its lease held, a round on record): nothing was changed" >&2
    return 0
  fi
  length_ms=$(( $(printf '%s' "$document" | field rounds.-1.betMs) + $(printf '%s' "$document" | field rounds.-1.payMs) ))
  # A round that still takes bets for two fifths of its betting time: room for the close to land well inside it.
  need_ms=$(( $(printf '%s' "$document" | field rounds.-1.betMs) * 2 / 5 ))

  # A round that takes bets, with that much betting left: waited for through two rounds at the most. How long a wait
  # lasts is counted on the DATABASE's clock, like everything here (a rounds document's nowMs); a database that does not
  # answer is asked thirty times, a second apart, and no more.
  met=""
  from="$(db_now "$document")"
  misses=0
  while [ "$misses" -lt 30 ]; do
    answer="$(look wait)"
    if [ "$(printf '%s' "$answer" | field round.status 2>> "$out/drill.log")" = open ] &&
       python3 -B -c 'import sys; sys.exit(0 if float(sys.argv[1] or 0) * 1000 >= int(sys.argv[2]) else 1)' \
         "$(printf '%s' "$answer" | field round.closes_in_seconds 2>> "$out/drill.log")" "$need_ms"; then
      met="$(printf '%s' "$answer" | field round.sid)"
      break
    fi
    now="$(db_now "$(rounds wait "$newest")")"
    if [ -z "$now" ]; then misses=$((misses + 1)); elif [ $((now - from)) -ge $((2 * length_ms + 30000)) ]; then break; fi
    sleep 1
  done
  if [ -z "$met" ]; then
    echo "switch-drill: no round took bets with $((need_ms / 1000)) s of betting left in two rounds' time: nothing was changed" >&2
    return 0
  fi
  echo "$met" > "$out/met.sid"

  # Closed. From this line on the switch is the drill's to open again, whatever becomes of the command.
  closed_by_the_drill=true
  keep close game_switch "$game" close --by "$by" --note "switch-drill $stamp"
  from="$(db_now "$(rounds met "$met")")"

  # The round it met, to its end; then a round and a half of its own length with no round after it. A look a second, the
  # rounds' rows with each: the watch ends by what the database says — four rounds' time at the most, by its clock.
  misses=0
  while [ "$misses" -lt 30 ]; do
    look closed > /dev/null
    document="$(rounds closed "$met")"
    now="$(db_now "$document")"
    if [ -z "$now" ]; then
      misses=$((misses + 1))
    elif printf '%s' "$document" | python3 -B "$verdict" watched "$met"; then
      break
    elif [ $((now - ${from:=$now})) -ge $((4 * length_ms + 60000)) ]; then
      break
    fi
    sleep 1
  done
  document="$(rounds at-open "$met")"
  opened_from="$(printf '%s' "$document" | field rounds.-1.sid 2>> "$out/drill.log")"
  from="$(db_now "$document")"

  # A second close, by another name: nothing may change.
  keep close-again game_switch "$game" close --by "$by-again" --note "switch-drill $stamp: a second close"

  # Opened: the next round, as soon as it may open — waited for through one round more at the most.
  keep open game_switch "$game" open --by "$by" --note "switch-drill $stamp: opened again"
  misses=0
  while [ "$misses" -lt 30 ]; do
    look opened > /dev/null
    document="$(rounds opened "$met")"
    now="$(db_now "$document")"
    if [ -z "$now" ]; then
      misses=$((misses + 1))
    elif [ -n "$opened_from" ] && [ "$(printf '%s' "$document" | field rounds.-1.sid 2>> "$out/drill.log")" != "$opened_from" ]; then
      break
    elif [ $((now - ${from:=$now})) -ge $((2 * length_ms + 30000)) ]; then
      break
    fi
    sleep 1
  done

  # A game that does not exist: refused, and nothing of it written.
  keep unknown-game game_status "$no_game"
  sql "SELECT count(*) FROM game.game_switch WHERE game_id = $no_game" > "$out/unknown-game.rows" 2>> "$out/drill.log" || true
  # A word that is no command: refused, and nothing started — the processes of the worker's container, before and after.
  # (Under a limit: a worker that took the word for "start the worker" never answers.)
  docker top "$worker" > "$out/top-before.txt" 2>> "$out/drill.log" || true
  local code=0
  timeout 60 docker exec "$worker" dotnet Platform.Worker.dll no-such-command > "$out/unknown-command.out" 2> "$out/unknown-command.err" || code=$?
  echo "$code" > "$out/unknown-command.exit"
  docker top "$worker" > "$out/top-after.txt" 2>> "$out/drill.log" || true
}
drill

# --- the way back, then the verdict -------------------------------------------------------------------------------------
restore
look after > /dev/null
back=true
if [ -n "$probe" ]; then
  bash deploy/scripts/verify-revision.sh "$project" "$state" > "$out/after.log" 2>&1 || back=false
  [ -z "$probe_image" ] || docker image rm "$probe_image" >> "$out/drill.log" 2>&1 || true
fi

python3 -B "$verdict" judge "$out" | tee "$out/verdict.txt"
failed="$(grep -c '^FAIL ' "$out/verdict.txt" || true)"

if [ "$self_test" = true ]; then
  # A host that opens rounds whatever the switch says: the verdict fails at that and at the two checks of what
  # game-status says of such a host (it says "ignores", and never comes to say "honours"), and at nothing else — it still
  # said "cannot tell" until a round was due; game-status said "ignores" at every look that found a round opened after
  # the close; and staging is back on this checkout.
  difference=""
  if [ "$back" != true ]; then
    difference="staging is not back on this checkout ($out/back.log, after.log): tools/vps.sh stage --keep again"
  elif ! difference="$(python3 -B deploy/scripts/load-verdict.py --failed-exactly "$out/verdict.txt" \
         "no round opens while closed" "game-status never said the driver ignores the switch" \
         "game-status came to say the driver honours the switch" 2>&1)"; then
    : "${difference:=no verdict}"
  elif ! told="$(python3 -B "$verdict" told "$out" 2>&1)"; then
    difference="game-status did not say so at every look that found a round opened after the close: $told"
  else
    echo "PASS switch-drill --self-test: with the switch's condition gone from the opening statement the verdict fails at 'no round opens while closed' and at the two checks of what game-status says of such a host, and nowhere else; $told; files in $out"
    exit 0
  fi
  echo "FAIL switch-drill --self-test: $difference; files in $out"
  exit 1
fi
echo "switch-drill: files in $out"
[ "$failed" -eq 0 ] || exit 1
exit 0
