#!/usr/bin/env bash
# The rollout's last step (rollout.sh, once verify-revision.sh has said that what runs is this checkout): do the games
# MOVE? A stack at the right revision whose game host never took its lease, whose round nobody follows, or whose closed
# game goes on opening rounds, is healthy containers and a game that stands still (review P5.6 round 4: nothing between
# "deployed" and "the players say so" looked).
#
# Every game that has a switch row is asked of the database (game.game_switch — no game is named here), and of each the
# worker's own `game-status` is asked, a look a second, until its word is final (game-probe.py, where the rule is: a lease
# held and not on offer; an open game's newest round taking bets or just moved; a closed game passes — paused on purpose —
# unless its status says the host that drives it does not know the switch; "cannot tell yet" is waited out for as long as
# game-status itself says it takes, then passes saying so; a game HOSTED BY ITS TABLES — the card games: the database
# says which, game.card_game — is not judged by a lease, and passes, an open one saying that its tables are not judged
# yet). What fails is looked at again for about ten seconds first.
#
# A failure FAILS the command that ran the rollout — after everything was rolled out. This script undoes nothing: it says
# what it saw, what state the stack is in, and what the operator does. Read-only: three SELECTs, `docker inspect` of the
# worker once a round of looks (a live game's feed runs in it: one that stops or restarts while the probe looks fails the
# probe; a young one gives a live game's feed time to come up), and `game-status`. Its wait is bounded: 300 s after the first
# answer by the answers' clock (game-probe.py), and 360 s of this script's own time — then what still waits is judged.
# Runs on the VPS as `deploy`, from rollout.sh (deploy.sh and stage.sh alike), or by hand to ask again.
# Usage: bash deploy/scripts/game-probe.sh <project>
set -uo pipefail
cd "$(dirname "$0")/../.."

if [ $# -ne 1 ] || [ -z "$1" ]; then
  echo "usage: game-probe.sh <project>" >&2
  exit 2
fi
project="$1"
worker="$project-worker-1"
judge=deploy/scripts/game-probe.py
# What one look may take before it counts as unanswered: the command starts a runtime, opens a connection and reads one
# row under its own statement timeout of 2 s.
answer_within=30

looks="$(mktemp)"
errors="$(mktemp)"
trap 'rm -f "$looks" "$errors"' EXIT

tries="$(python3 -B "$judge" tries)" || exit 1
# The step's whole time (bash's SECONDS, from this script's start): past it, no more looks — the verdict judges what still waits.
most="$(python3 -B "$judge" most)" || exit 1

# The worker's container as one line: its status, its RestartCount and when it started; "gone - -" when docker says there is
# no such container, "unknown - -" for any other failure (a daemon that does not answer in time among them). Bounded as a look is.
inspect_worker() {
  local seen
  if seen="$(timeout "$answer_within" docker inspect -f '{{.State.Status}} {{.RestartCount}} {{.State.StartedAt}}' "$worker" 2> "$errors")"; then
    seen="$(printf '%s\n' "$seen" | tr -d '\r\t' | sed -n '1p')"
    printf '%s\n' "${seen:-unknown - -}"
  elif grep -qi 'no such' "$errors"; then
    echo "gone - -"
  else
    echo "unknown - -"
  fi
}

# Which games: asked as often as a game is looked at before it fails — the database was up for the migrator a moment ago.
games=""
listed=false
for _ in $(seq 1 "$tries"); do
  if games="$(docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c \
      "SELECT game_id FROM game.game_switch ORDER BY game_id" 2> "$errors")"; then
    listed=true
    break
  fi
  sleep 1
done
if [ "$listed" != true ]; then
  python3 -B "$judge" stopped "$project" "the database did not say which games have a switch ($tries asks, a second apart; psql said: $(head -n 1 "$errors" | cut -c1-300))"
  exit 1
fi
games="$(printf '%s\n' "$games" | tr -d '\r' | sed '/^[[:space:]]*$/d')"
if [ -z "$games" ]; then
  python3 -B "$judge" stopped "$project" "no game has a switch row (game.game_switch is empty): a game without one opens no round"
  exit 1
fi
if printf '%s\n' "$games" | grep -qv '^[0-9]\{1,5\}$'; then
  python3 -B "$judge" stopped "$project" "the database's list of games is not one of game ids ($(printf '%s' "$games" | head -n 1 | cut -c1-80))"
  exit 1
fi

# Which of them NO LEASE DRIVES, as the database says it: hosted by their tables (game.card_game, V013; Poker AOF's cc30
# tables, game.poker_level, V310; Chắn, gid 408, whose rounds start only when people sit: its groups, game.chan_group, V320;
# Cờ Úp, gid 402, whose rounds start only when two people sit: its one row of bot settings, game.coup_bot_settings, V332)
# or played spin by spin (game.slot_pool, V170). What a game LACKS cannot say
# it: a lease-driven game whose host never came up has no lease and no round either — and that one must fail.
hosted=""
listed=false
for _ in $(seq 1 "$tries"); do
  if hosted="$(docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c \
      "SELECT game_id FROM game.card_game UNION SELECT game_id FROM game.poker_level UNION SELECT DISTINCT 408::smallint FROM game.chan_group UNION SELECT game_id FROM game.coup_bot_settings UNION SELECT game_id FROM game.slot_pool ORDER BY game_id" 2> "$errors")"; then
    listed=true
    break
  fi
  sleep 1
done
if [ "$listed" != true ]; then
  python3 -B "$judge" stopped "$project" "the database did not say which games are hosted by their tables ($tries asks, a second apart; psql said: $(head -n 1 "$errors" | cut -c1-300))"
  exit 1
fi
hosted=" $(printf '%s\n' "$hosted" | tr -d '\r' | grep '^[0-9]\{1,5\}$' | paste -sd' ' -) "

# Which are SERVED BY EACH PLAYER'S OWN SESSION (game.session_game, V180): no driver, no round to judge. Asked as the line above.
sessions=""
listed=false
for _ in $(seq 1 "$tries"); do
  if sessions="$(docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -c \
      "SELECT game_id FROM game.session_game ORDER BY game_id" 2> "$errors")"; then
    listed=true
    break
  fi
  sleep 1
done
if [ "$listed" != true ]; then
  python3 -B "$judge" stopped "$project" "the database did not say which games are served by players' sessions ($tries asks, a second apart; psql said: $(head -n 1 "$errors" | cut -c1-300))"
  exit 1
fi
sessions=" $(printf '%s\n' "$sessions" | tr -d '\r' | grep '^[0-9]\{1,5\}$' | paste -sd' ' -) "

pending="$(printf '%s\n' "$games" | paste -sd' ' -)"
out=""
while [ -n "$pending" ]; do
  if [ "$SECONDS" -ge "$most" ]; then
    out=out
    break
  fi
  # Once a round of looks: the judge fails at once a worker that is not running, not there, or restarted since the first.
  worker_is="$(inspect_worker)"
  for game in $pending; do
    answer="$(timeout "$answer_within" docker exec "$worker" dotnet Platform.Worker.dll game-status "$game" 2> "$errors")"
    code=$?
    case "$hosted" in *" $game "*) by=tables ;; *) by=lease ;; esac
    case "$sessions" in *" $game "*) by=sessions ;; esac
    printf '%s\t%s\t%s\t%s\t%s\t%s\n' "$game" "$code" "$(printf '%s' "$answer" | head -n 1 | tr '\t\r' '  ')" \
      "$(head -n 1 "$errors" | tr '\t\r' '  ' | cut -c1-300)" "$by" "$worker_is" >> "$looks"
  done
  # A judge that cannot run ends the looking: the verdict below then fails the probe, or says the same.
  pending="$(python3 -B "$judge" pending "$looks")" || pending=""
  [ -z "$pending" ] || sleep 1
done

# The worker once more, now that the looks are over: one that restarted during the last round fails the probe too.
printf '#worker\t%s\n' "$(inspect_worker)" >> "$looks"
python3 -B "$judge" verdict "$project" "$looks" $out
