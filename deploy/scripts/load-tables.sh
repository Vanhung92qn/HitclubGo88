#!/usr/bin/env bash
# The card tables' side of a load run (deploy/scripts/load.sh --tienlen-players; docs/THIET-KE-P6.md §5.18, step P6.8):
# what the staging database holds of the rounds the run's seated players played, and the game host colours' own
# database connections while it runs (M5). EVERY SQL statement a load run sends about the tables is in this file, and
# each only reads. Runs on the VPS as `deploy`: load.sh calls it. Times are the DATABASE's clock, in milliseconds since
# the epoch — the host's too, which the database's container shares.
#
#   load-tables.sh connections <project>
#       The database connections of each game host colour that has an address now (a stopped one has none), counted by
#       that address in pg_stat_activity — its pool, its bus's listener, the tables' heartbeat: one JSON object
#       {"<container>": n, ...}. The sampler of load.sh asks every 4 s; a peak between two samples is not seen.
#   load-tables.sh after <project> <since ms>
#       Once the run has ended — and once no seat row and no table is open any more, or AFTER_PATIENCE_SECONDS have
#       passed: a table closes and a seat row ends in the registry writer's own time — one JSON line:
#       {"rounds": {"playing","settled","voided","quarantined"} (the rounds a seeded player was dealt in, held since
#        <since ms>), "voidReasons": {reason: n}, "machineTurns" (turns the machine played for a seat in them),
#        "openTables", "openSeats" (all of staging's: nobody else plays under the staging lock), "stacks" (table stacks
#        — ledger kind 3 — whose balance is not 0), "switch": null or the newest colour switch of the tables since
#        <since ms> {"atMs","from","to", "inProgress": {"playing","settled","voided","quarantined"} (the rounds of the
#        slot switched FROM held before it and not ended by then), "seatsAfter", "roundsAfter": {"from","to"} (seat rows
#        begun, rounds held, on each of the two slots from AFTER_SWITCH_SECONDS after it)}, "atMs"}.
#   load-tables.sh settled <project> <seconds>
#       Before a run: waits until no card round is still being played and every table stack is empty — an earlier run's
#       table, whose settlement would move a lobby this run compares with its first login. Staging's whole: nobody else
#       plays under the staging lock. One line: "settled <seconds waited>", or "unsettled <rounds and stacks> <seconds
#       waited>" and exit 1 once <seconds> have passed.
#   load-tables.sh record <file> <after json> <stats.jsonl> <true|false|null> <line>
#       Adds "tables": {"after", "connections": [every sample's {"<container>": n}], "reconciliationClean",
#       "reconciliation"} to the JSON object in <file> (the run's record), or makes the file with it.
set -euo pipefail

# The players the load generator seeds, by their usernames (Seeder.cs; the same as load-taixiu.sh's).
seeded_username='^lg[a-z0-9]{3}[0-9]{7}$'
# The rounds and seats a colour switch sends to the new slot: from this long after it. The lobby reads which slot takes
# new seats at most once a second (LobbyTables.ServingFor), and the retiring host learns of its retirement by its own
# look at its slot (TableHost.SlotsEvery, 1 s): a tile answered — or a start pressed — in between is the old slot's, and
# plays out there. Twice both, and a second.
after_switch_seconds=5
# A seat row ends and a table closes through the registry writer, after the seat's leave was answered: this long at most.
after_patience_seconds=30
usage() {
  echo "usage: load-tables.sh connections <project> | after <project> <since ms> | settled <project> <seconds>" \
       "| record <file> <after json> <stats.jsonl> <true|false|null> <line>" >&2
  exit 2
}
[ $# -ge 2 ] || usage
action="$1"
project="$2"
if [ "$action" != record ]; then
  [[ "$project" =~ ^[a-z0-9][a-z0-9_-]*$ ]] || usage
fi
# As load-taixiu.sh: psql in the database's own container, as the owner over the local socket — no password leaves it.
sql() { docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -v ON_ERROR_STOP=1 -c "$1"; }
ms() { printf '(extract(epoch FROM %s) * 1000)::bigint' "$1"; }
at_ms() { printf 'to_timestamp(%s / 1000.0)' "$1"; }

# ---------------------------------------------------------------------------------------------------------------------
# The SQL. Columns as V013_card_tables.sql declares them: card_round status 1 playing, 2 settled, 3 voided,
# 4 quarantined; card_table status 1 open; a seat row is open while left_at is NULL; ledger kind 3 a table stack.
# ---------------------------------------------------------------------------------------------------------------------
statuses() { # $1 = a set of rounds (a FROM item named r): their count by status, as one JSON object
  echo "(SELECT json_build_object('playing', count(*) FILTER (WHERE r.status = 1), 'settled', count(*) FILTER (WHERE r.status = 2),
                                  'voided', count(*) FILTER (WHERE r.status = 3), 'quarantined', count(*) FILTER (WHERE r.status = 4))
           FROM $1)"
}
# Rounds still being played and table stacks not empty: what an earlier run may still settle.
unsettled_sql() {
  echo "SELECT (SELECT count(*) FROM game.card_round WHERE status = 1) + (SELECT count(*) FROM ledger.account WHERE kind = 3 AND balance <> 0)"
}
open_sql() {
  echo "SELECT (SELECT count(*) FROM game.card_seat WHERE left_at IS NULL) + (SELECT count(*) FROM game.card_table WHERE status = 1)"
}
after_sql() { # $1 = since, in ms
  local later="interval '$after_switch_seconds seconds'"
  echo "WITH run AS (
          SELECT r.* FROM game.card_round AS r
           WHERE r.held_at >= $(at_ms "$1")
             AND EXISTS (SELECT 1 FROM game.card_round_seat AS s JOIN identity.player AS p ON p.id = s.player_id
                          WHERE s.round_id = r.id AND p.username ~ '$seeded_username')),
        switched AS (
          SELECT w.switched_at, w.from_slot, w.to_slot FROM game.card_host_switch AS w
           WHERE w.switched_at >= $(at_ms "$1") ORDER BY w.id DESC LIMIT 1)
        SELECT json_build_object(
                 'rounds', $(statuses "run AS r"),
                 'voidReasons', coalesce((SELECT json_object_agg(v.void_reason, v.n)
                                            FROM (SELECT r.void_reason, count(*) AS n FROM run AS r WHERE r.status = 3 GROUP BY r.void_reason) AS v),
                                         '{}'::json),
                 'machineTurns', (SELECT coalesce(sum(s.machine_turns), 0)::bigint FROM game.card_round_seat AS s JOIN run AS r ON r.id = s.round_id),
                 'openTables', (SELECT count(*) FROM game.card_table WHERE status = 1),
                 'openSeats', (SELECT count(*) FROM game.card_seat WHERE left_at IS NULL),
                 'stacks', (SELECT count(*) FROM ledger.account WHERE kind = 3 AND balance <> 0),
                 'switch', (SELECT json_build_object(
                                     'atMs', $(ms w.switched_at), 'from', w.from_slot, 'to', w.to_slot,
                                     'inProgress', $(statuses "run AS r WHERE r.host_slot = w.from_slot AND r.held_at < w.switched_at
                                                                AND (r.ended_at IS NULL OR r.ended_at > w.switched_at)"),
                                     'seatsAfter', (SELECT json_build_object('from', count(*) FILTER (WHERE t.host_slot = w.from_slot),
                                                                             'to', count(*) FILTER (WHERE t.host_slot = w.to_slot))
                                                      FROM game.card_seat AS s
                                                      JOIN game.card_table AS t ON t.id = s.table_id
                                                      JOIN identity.player AS p ON p.id = s.player_id
                                                     WHERE s.seated_at > w.switched_at + $later AND p.username ~ '$seeded_username'),
                                     'roundsAfter', (SELECT json_build_object('from', count(*) FILTER (WHERE r.host_slot = w.from_slot),
                                                                              'to', count(*) FILTER (WHERE r.host_slot = w.to_slot))
                                                       FROM run AS r WHERE r.held_at > w.switched_at + $later))
                              FROM switched AS w),
                 'atMs', $(ms 'clock_timestamp()'))"
}
# ---------------------------------------------------------------------------------------------------------------------

case "$action" in
  connections)
    [ $# -eq 2 ] || usage
    pairs=""
    for colour in blue green; do
      container="$project-gamehost-$colour-1"
      address="$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$container" 2>/dev/null || true)"
      [[ "$address" =~ ^[0-9a-f.:]+$ ]] || continue
      count="$(sql "SELECT count(*) FROM pg_stat_activity WHERE usename = 'platform_app' AND client_addr = '$address'" 2>/dev/null || true)"
      [[ "$count" =~ ^[0-9]+$ ]] || count=null
      pairs+="${pairs:+,}\"$container\":$count"
    done
    echo "{$pairs}"
    ;;
  after)
    [ $# -eq 3 ] || usage
    [[ "$3" =~ ^[0-9]+$ ]] || usage
    started=$SECONDS
    while [ $(( SECONDS - started )) -lt "$after_patience_seconds" ]; do
      if [ "$(sql "$(open_sql)" || true)" = 0 ]; then break; fi
      sleep 1
    done
    sql "$(after_sql "$3")"
    ;;
  settled)
    [ $# -eq 3 ] || usage
    [[ "$3" =~ ^[0-9]+$ ]] || usage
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
    [ $# -eq 6 ] || usage
    file="$2" after="$3" stats="$4" clean="$5" line="$6"
    [[ "$clean" =~ ^(true|false|null)$ ]] || usage
    [[ "$after" == \{*\} || "$after" == null ]] || usage
    # Each sample's object as the sampler wrote it: {"at":"…","gamehost_connections":{…}}.
    connections="$(sed -n 's/^{"at":"[^"]*","gamehost_connections":\({.*}\)}$/\1/p' "$stats" 2>/dev/null | paste -sd, - || true)"
    line="${line//\\/}"
    line="${line//\"/}"
    members="\"tables\":{\"after\":$after,\"connections\":[$connections],\"reconciliationClean\":$clean,\"reconciliation\":\"$line\"}"
    if [ -s "$file" ]; then
      record="$(cat "$file")"
      if [[ "$record" != \{*\"*\} ]]; then
        echo "load-tables.sh: $file does not hold one JSON object: left as it is" >&2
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
