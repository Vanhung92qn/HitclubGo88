#!/usr/bin/env bash
# Tài Xỉu's side of a load run (deploy/scripts/load.sh; docs/THIET-KE-P5.md §7: V5, V6, V7, V16): what the staging database
# holds of the game — its live round, its lease — read at the moments a disruption needs them, and the ledger reconciled
# once the run has ended. EVERY SQL statement a load run sends about the game is in this file, and each only reads.
# Runs on the VPS as `deploy`: load.sh calls it, and so does gamehost.sh for load.sh (GAMEHOST_BEFORE_DRAIN), between the
# two halves of a colour switch. Times are the DATABASE's clock, in milliseconds since the epoch: the clock that decides
# a round (TaiXiuRoundStore) — and the host's too, which the database's container shares.
#
#   load-taixiu.sh now <project> [round id]
#       The game at this instant, on one line:  seen <live round's id> <lease epoch> 0 <json>
#       The id is 0 when no round is live (between a settlement and the next round). The JSON:
#       {"round": {"id","sid","status","betMs","payMs","opensAtMs","closesAtMs"} or null,
#        "watched": the status of [round id] or null, "leaseEpoch", "atMs"}
#   load-taixiu.sh wait <project> betting|paying|closing|guard
#       Waits until the live round is in that phase, then prints the same line, its third number the seconds waited:
#         betting  open, at least 5 s after it opened and at least 15 s before it closes: a host restarted now is back
#                  before the close (the owner's E7: the round goes on)
#         paying   closed, not yet settled (9 s: it acts at once)
#         closing  open, 0.3 to 0.8 s before it closes: a host killed now is not back for the close (E7: the round is
#                  voided and refunded)
#         guard    open, 2 to 4 s before it closes: a driver told to stop now no longer hands its round over — it closes
#                  the round itself, at its time, and whoever takes the lease after that only settles it
#       Not seen within two rounds:  unseen 0 0 <seconds waited> <why>  and exit 1.
#   load-taixiu.sh lease <project> <epoch> <round id> <seconds>
#       Watches the lease until its epoch is no longer <epoch> — another process drives the rounds — or <seconds> have
#       passed; one JSON line: {"before","after" (null: never),"firstChangedMs" (when it was first seen changed),
#       "lastUnchangedOpenMs","lastUnchangedClosedMs" (when it was last seen unchanged with <round id> still open, and
#       with it closed: by then the process that held <epoch> had or had not closed the round)}.
#   load-taixiu.sh after <project> <round id> <since ms> <after ms>
#       Once the run has ended, one JSON line: {"round": {"id","sid","status","closedAtMs","settledAtMs","voidedAtMs"} or
#       null (the round a disruption met, as it ended), "settled","voided" (rounds settled, voided since <since ms>),
#       "openedAfter" (rounds opened after <after ms>), "stuck" (live rounds past their schedule), "leaseEpoch",
#       "leaseAcquiredAtMs" (when the lease was taken under that epoch; null: before that was noted, V010), "atMs",
#       "roundMs" (the newest round's length: its betting and its paying time), "bets": {"count","staked"} (the bets the
#       load generator's players placed since <since ms>, and their sum: what the run's report must agree with, V16)}.
#   load-taixiu.sh reconcile <project> <log file>
#       The ledger and the rounds reconciled now, by the worker's one-shot command in its container (its own role and
#       settings):  true|false|null <its line>  — true: clean; false: violations, each in the log file; null: it could not
#       run, which is never clean.
#   load-taixiu.sh settled <project> <seconds>
#       Before a run: waits until no bet of the load generator's players is in a round still to be settled (open, closed
#       or frozen to be refunded) — an earlier run's last round, whose payout or refund would move a lobby this run
#       compares with its first login (refresh.balance.changed, balance.changed). One line: "settled <seconds waited>",
#       or "unsettled <bets> <seconds waited>" and exit 1 once <seconds> have passed.
#   load-taixiu.sh record <file> <after json> <true|false|null> <line>
#       Adds "taiXiuAfter", "reconciliationClean" and "reconciliation" to the JSON object in <file> (a disruption's record),
#       or makes the file with them.
set -euo pipefail

# Tài Xỉu's gid, and its row in game.lease (TaiXiuRoundStore.GameId).
game_id=100
# The players the load generator seeds, by their usernames (Seeder.cs: "lg", a tag of three, seven digits) — nobody else's
# can look so: a sign-up through the api takes a name of its player's choosing, and staging has no other player who bets
# while a run holds the staging lock.
seeded_username='^lg[a-z0-9]{3}[0-9]{7}$'
# betting: far enough from the round's opening that its bets have begun, and from its close that a host killed now —
# Docker restarts it within a few seconds — holds the lease again before the close.
betting_after_open_seconds=5
betting_before_close_seconds=15
# closing: a kill decided here lands before the close (at least 0.3 s to send it) and the host is not back before it (at
# most 0.8 s left: a killed gamehost listened again 1.3 s later, docs/THIET-KE-P4.md §7, V13).
closing_at_most_ms=800
closing_at_least_ms=300
# guard: the last seconds of betting, in which a driver told to stop no longer offers its open round to another host
# (RoundDriver.HandOverGuard: with less than 5 s left it closes the round itself, at its time, and the lease is taken
# over a closed round). A switch or a stop is aimed at them (load.sh --taixiu-phase closing), and judged on WHEN the
# old host was told to stop: load-verdict.py wants that 4 to 1.5 s before the close (GUARD_SENT_AT_MOST_MS,
# GUARD_SENT_AT_LEAST_MS, with the reasons). Seen 4 s before the close at the earliest — a second inside the driver's
# guard: its drain reads the round after the stop reached it, with less time left still. And 2 s before it at the
# latest: half a second for this look's way back and the call of `docker stop`, before the 1.5 s the verdict wants left.
guard_at_most_ms=4000
guard_at_least_ms=2000
# Between two looks at the database: with the time of a `docker exec … psql`, a look every 0.2 s or so.
poll_seconds=0.1
# A phase comes once a round: not seen within this many rounds, the game stands still.
wait_rounds=2
# How long past its schedule a live round may be before it counts as stuck: longer than the lease's lifetime (10 s,
# LeaseTiming.Production), the longest a healthy game waits for a driver.
stuck_tolerance_seconds=15

usage() {
  echo "usage: load-taixiu.sh now <project> [round id] | wait <project> betting|paying|closing|guard | lease <project> <epoch> <round id> <seconds>" \
       "| after <project> <round id> <since ms> <after ms> | reconcile <project> <log file> | settled <project> <seconds>" \
       "| record <file> <after json> <true|false|null> <line>" >&2
  exit 2
}
number() { [[ "${1:-}" =~ ^[0-9]+$ ]] || usage; }

[ $# -ge 2 ] || usage
action="$1"
project="$2"
if [ "$action" != record ]; then
  [[ "$project" =~ ^[a-z0-9][a-z0-9_-]*$ ]] || usage
fi

# The route load.sh takes for every fact it reads from the staging database: psql in the database's own container, as the
# owner over the local socket — no password leaves the container, none is printed.
sql() { docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -v ON_ERROR_STOP=1 -c "$1"; }

# ---------------------------------------------------------------------------------------------------------------------
# The SQL. Columns as V006_taixiu_rounds.sql declares them; status 1 open, 2 closed, 3 settled, 5 frozen to void, 4 voided.
# ---------------------------------------------------------------------------------------------------------------------

ms() { printf '(extract(epoch FROM %s) * 1000)::bigint' "$1"; }    # a timestamptz, in milliseconds since the epoch
at_ms() { printf 'to_timestamp(%s / 1000.0)' "$1"; }                # and back

# The game at one instant: the live round (at most one: uq_round_live), the lease's epoch, the database's clock. Three
# columns — the live round's id (0: none), the epoch, the JSON. $1: what must hold of the live round for a row to come
# back ("true": always one row); $2: a round whose status is reported whether it is live or not (0: none).
moment_sql() {
  echo "SELECT coalesce(r.id, 0), l.epoch,
               json_build_object(
                 'round', CASE WHEN r.id IS NULL THEN NULL ELSE json_build_object(
                            'id', r.id, 'sid', r.sid, 'status', r.status, 'betMs', r.bet_ms, 'payMs', r.pay_ms,
                            'opensAtMs', $(ms r.opens_at), 'closesAtMs', $(ms r.closes_at)) END,
                 'watched', (SELECT w.status FROM game.round AS w WHERE w.id = $2),
                 'leaseEpoch', l.epoch,
                 'atMs', $(ms 'clock_timestamp()'))
          FROM game.lease AS l
          LEFT JOIN game.round AS r ON r.game_id = l.game_id AND r.status IN (1, 2, 5)
         WHERE l.game_id = $game_id AND ($1)"
}

# What must hold of the live round in each phase, on the database's clock.
phase_sql() {
  case "$1" in
    betting) echo "r.status = 1 AND clock_timestamp() >= r.opens_at + interval '$betting_after_open_seconds seconds'
                   AND clock_timestamp() <= r.closes_at - interval '$betting_before_close_seconds seconds'" ;;
    paying) echo "r.status = 2" ;;
    closing) echo "r.status = 1 AND clock_timestamp() >= r.closes_at - interval '$closing_at_most_ms milliseconds'
                   AND clock_timestamp() <= r.closes_at - interval '$closing_at_least_ms milliseconds'" ;;
    guard) echo "r.status = 1 AND clock_timestamp() >= r.closes_at - interval '$guard_at_most_ms milliseconds'
                 AND clock_timestamp() <= r.closes_at - interval '$guard_at_least_ms milliseconds'" ;;
    *) usage ;;
  esac
}

# The length of the game's newest round, in milliseconds: its betting and its paying time.
round_length_sql() { echo "SELECT r.bet_ms + r.pay_ms FROM game.round AS r WHERE r.game_id = $game_id ORDER BY r.id DESC LIMIT 1"; }

# The lease's epoch, the status of round $1 (0: no such round) and the clock: epoch|status|ms.
lease_sql() {
  echo "SELECT l.epoch, coalesce((SELECT r.status FROM game.round AS r WHERE r.id = $1), 0), $(ms 'clock_timestamp()')
          FROM game.lease AS l WHERE l.game_id = $game_id"
}

# The game once the run has ended. $1: the round a disruption met (0: none); $2: when the run started; $3: the instant
# after which a new round must have opened. Stuck: a live round whose next step is overdue — the close of an open one
# (closes_at), the settlement of a closed one (due before the next round would open: closed_at + pay_ms), the refund of a
# frozen one (due at once). Bets: every bet of the game a seeded player placed since the run started, taken for good — a
# bet is a row once its batch has committed, and stays one whatever its round becomes. The lease's acquisition time is the
# database's clock at the acquisition that set its epoch (V010): against the met round's close, it tells who closed it.
after_sql() {
  local late="interval '$stuck_tolerance_seconds seconds'"
  echo "SELECT json_build_object(
                 'round', (SELECT json_build_object('id', r.id, 'sid', r.sid, 'status', r.status, 'closedAtMs', $(ms r.closed_at),
                                                    'settledAtMs', $(ms r.settled_at), 'voidedAtMs', $(ms r.voided_at))
                             FROM game.round AS r WHERE r.id = $1),
                 'settled', (SELECT count(*) FROM game.round AS r
                              WHERE r.game_id = $game_id AND r.status = 3 AND r.settled_at >= $(at_ms "$2")),
                 'voided', (SELECT count(*) FROM game.round AS r
                             WHERE r.game_id = $game_id AND r.status = 4 AND r.voided_at >= $(at_ms "$2")),
                 'openedAfter', (SELECT count(*) FROM game.round AS r WHERE r.game_id = $game_id AND r.opens_at > $(at_ms "$3")),
                 'stuck', (SELECT count(*) FROM game.round AS r
                            WHERE r.game_id = $game_id
                              AND ((r.status = 1 AND clock_timestamp() > r.closes_at + $late)
                                OR (r.status = 2 AND clock_timestamp() > r.closed_at + r.pay_ms * interval '1 millisecond' + $late)
                                OR (r.status = 5 AND clock_timestamp() > r.closed_at + $late))),
                 'leaseEpoch', (SELECT l.epoch FROM game.lease AS l WHERE l.game_id = $game_id),
                 'leaseAcquiredAtMs', (SELECT CASE WHEN isfinite(l.acquired_at) THEN $(ms l.acquired_at) END
                                         FROM game.lease AS l WHERE l.game_id = $game_id),
                 'atMs', $(ms 'clock_timestamp()'),
                 'roundMs', ($(round_length_sql)),
                 'bets', (SELECT json_build_object('count', count(*), 'staked', coalesce(sum(b.amount), 0)::bigint)
                            FROM game.bet AS b
                            JOIN game.round AS r ON r.id = b.round_id
                            JOIN identity.player AS p ON p.id = b.player_id
                           WHERE r.game_id = $game_id AND b.placed_at >= $(at_ms "$2") AND p.username ~ '$seeded_username'))"
}

# ---------------------------------------------------------------------------------------------------------------------

# The bets of the generator's players in a round still to be settled: open, closed, or frozen to be refunded.
unsettled_sql() {
  echo "SELECT count(*) FROM game.bet AS b
          JOIN game.round AS r ON r.id = b.round_id
          JOIN identity.player AS p ON p.id = b.player_id
         WHERE r.game_id = $game_id AND r.status IN (1, 2, 5) AND p.username ~ '$seeded_username'"
}

# Prints a moment's line from the three columns psql answered; fails when it answered none.
seen() { # $1 = psql's answer, $2 = seconds waited
  local id epoch json
  IFS='|' read -r id epoch json <<< "$1"
  [[ "$id" =~ ^[0-9]+$ && "$epoch" =~ ^[0-9]+$ && -n "$json" ]] || return 1
  echo "seen $id $epoch $2 $json"
}

case "$action" in
  now)
    [ $# -le 3 ] || usage
    watched="${3:-0}"
    number "$watched"
    answer="$(sql "$(moment_sql true "$watched")")" || answer=""
    seen "$answer" 0 || { echo "unseen 0 0 0 the database did not answer"; exit 1; }
    ;;

  wait)
    [ $# -eq 3 ] || usage
    condition="$(phase_sql "$3")"
    length_ms="$(sql "$(round_length_sql)")" || length_ms=""
    if ! [[ "$length_ms" =~ ^[0-9]+$ ]]; then
      echo "unseen 0 0 0 the database holds no round of the game"
      exit 1
    fi
    patience=$(( wait_rounds * length_ms / 1000 ))
    started=$SECONDS
    while [ $(( SECONDS - started )) -lt "$patience" ]; do
      answer="$(sql "$(moment_sql "$condition" 0)")" || answer=""
      if seen "$answer" $(( SECONDS - started )); then
        exit 0
      fi
      sleep "$poll_seconds"
    done
    echo "unseen 0 0 $(( SECONDS - started )) no round was seen in its $3 phase within $wait_rounds rounds ($patience s)"
    exit 1
    ;;

  lease)
    [ $# -eq 5 ] || usage
    number "$3"; number "$4"; number "$5"
    before="$3"
    after=null first_changed=null last_open=null last_closed=null
    started=$SECONDS
    while [ $(( SECONDS - started )) -lt "$5" ]; do
      answer="$(sql "$(lease_sql "$4")")" || answer=""
      if [[ "$answer" =~ ^([0-9]+)\|([0-9]+)\|([0-9]+)$ ]]; then
        epoch="${BASH_REMATCH[1]}" status="${BASH_REMATCH[2]}" at="${BASH_REMATCH[3]}"
        if [ "$epoch" != "$before" ]; then
          after="$epoch" first_changed="$at"
          break
        fi
        case "$status" in
          1) last_open="$at" ;;
          2) last_closed="$at" ;;
        esac
      fi
      sleep "$poll_seconds"
    done
    printf '{"before":%s,"after":%s,"firstChangedMs":%s,"lastUnchangedOpenMs":%s,"lastUnchangedClosedMs":%s}\n' \
      "$before" "$after" "$first_changed" "$last_open" "$last_closed"
    ;;

  after)
    [ $# -eq 5 ] || usage
    number "$3"; number "$4"; number "$5"
    sql "$(after_sql "$3" "$4" "$5")"
    ;;

  reconcile)
    [ $# -eq 3 ] || usage
    log="$3"
    status=0
    line="$(docker exec "$project-worker-1" dotnet Platform.Worker.dll reconcile 2>> "$log")" || status=$?
    line="${line##*$'\n'}"
    echo "exit $status: $line" >> "$log"
    # Its exit code AND its words: an exit code alone is also what a `docker exec` that never reached the command returns.
    if [ "$status" -eq 0 ] && [[ "$line" == "Reconciliation clean: "* ]]; then
      echo "true $line"
    elif [ "$status" -eq 1 ] && [[ "$line" == "Reconciliation NOT clean: "* ]]; then
      echo "false $line"
    else
      echo "null $line"
    fi
    ;;

  settled)
    [ $# -eq 3 ] || usage
    number "$3"
    started=$SECONDS
    while :; do
      left="$(sql "$(unsettled_sql)" || true)"
      if [ "$left" = 0 ]; then
        echo "settled $(( SECONDS - started ))"
        exit 0
      fi
      if [ $(( SECONDS - started )) -ge "$3" ]; then
        echo "unsettled ${left:-unknown} $(( SECONDS - started ))"
        exit 1
      fi
      sleep 1
    done
    ;;
  record)
    [ $# -eq 5 ] || usage
    file="$2" after="$3" clean="$4" line="$5"
    [[ "$clean" =~ ^(true|false|null)$ ]] || usage
    [[ "$after" == \{*\} || "$after" == null ]] || usage
    # The worker's own line, kept to what a JSON string takes as it stands.
    line="${line//\\/}"
    line="${line//\"/}"
    members="\"taiXiuAfter\":$after,\"reconciliationClean\":$clean,\"reconciliation\":\"$line\""
    if [ -s "$file" ]; then
      record="$(cat "$file")"
      if [[ "$record" != \{*\"*\} ]]; then
        echo "load-taixiu.sh: $file does not hold one JSON object: left as it is" >&2
        exit 1
      fi
      printf '%s,%s}\n' "${record%\}}" "$members" > "$file.tmp"
    else
      printf '{%s}\n' "$members" > "$file.tmp"
    fi
    mv "$file.tmp" "$file"
    ;;

  *) usage ;;
esac
