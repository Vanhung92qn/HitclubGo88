#!/usr/bin/env bash
# Compaction drill (docs/THIET-KE-P7B.md §10): on a RESTORED COPY of production — the throwaway PostgreSQL of
# restore-drill.sh — proves that the ledger's compaction keeps every balance and every player's history, that the books
# reconcile before and after it, and that a key it forgot cannot move money again. Runs on the VPS as `deploy`, through
# restore-drill.sh, which hands it the copy's container once the copy has passed:
#
#   DRILL_THEN=/opt/platform/deploy/scripts/compaction-drill.sh restore-drill.sh <dump-path>
#
# or by hand on a throwaway restore-drill.sh left running:  compaction-drill.sh <restore-drill-container>
#
# 1. Refuse anything but a restore drill's throwaway (its label), a copy without V016, a copy rolled up already.
# 2. Move the rounds of the copy DRILL_SHIFT_DAYS (default 32) days back — every instant of game.round, game.sicbo_round,
#    game.baucua_round, game.xocdia_round, game.rongho_round, game.lode_draw (Lô Đề's draws) and game.card_round: when a round
#    ended is all that makes it compactable and names its business day. As the owner,
#    triggers off — what no role of the platform can do. Only on the copy. (The ledger's and the bets' own times are left:
#    nothing compaction decides reads them, and rewriting millions of rows would fill the copy's RAM with dead ones.)
# 3. Read what must not change: every balance, every player's lifetime per game (report.player_lifetime), row counts.
# 4. `reconcile` (timed), then `ledger-compact --by compaction-drill` — the worker's image, in a container that joins the
#    copy's network namespace (it has no other network) — then `reconcile` again (timed). The books' verdict is the
#    command's (it runs the reconciliation itself before and after); the plain reconcile also lists the running
#    checks a copy always breaks (no host drives it: schedules, a lease, an outbox) — measured, not judged.
# 5. Compare: balances and lifetimes identical, the rounds and transactions gone, the newest round of each game kept.
# 6. Send a key again: the oldest Tài Xỉu (and Sicbo) bet's key, forgotten with its round, is taken by the ledger again —
#    and the bet's row is refused by its round's absence (foreign key): the second guard, on production's own data.
#
# WORKER_IMAGE: the worker's image to run (default: the running worker container's — WORKER_CONTAINER, default
# platform-worker-1). It must list ledger-compact (label platform.worker.commands).
#
# Exit status: 0 drill passed · 1 drill failed · 2 usage.
set -euo pipefail

if [ "$#" -ne 1 ]; then
  echo "usage: compaction-drill.sh <restore-drill-container>   (or DRILL_THEN=this script restore-drill.sh <dump>)" >&2
  exit 2
fi
drill="$1"
shift_days="${DRILL_SHIFT_DAYS:-32}"
worker_container="${WORKER_CONTAINER:-platform-worker-1}"
role=platform_owner
database=platform
tab=$'\t'

fail() { echo "FAIL: $*" >&2; exit 1; }

workdir="$(mktemp -d)"
trap 'rm -rf -- "$workdir"' EXIT

[[ "$shift_days" =~ ^[0-9]+$ ]] && [ "$shift_days" -ge 31 ] && [ "$shift_days" -le 3650 ] \
  || { echo "usage: DRILL_SHIFT_DAYS is a number of days from 31 to 3650 (got '$shift_days')" >&2; exit 2; }

# --- 1. Only a restore drill's throwaway: never production.
[ "$(docker inspect -f '{{.State.Running}}' "$drill" 2>/dev/null || true)" = true ] || fail "no running container $drill"
[ "$(docker inspect -f '{{index .Config.Labels "platform.restore-drill"}}' "$drill")" = 1 ] \
  || fail "$drill is not a restore drill's throwaway (label platform.restore-drill=1): refusing to touch it"
[ "$(docker inspect -f '{{.HostConfig.NetworkMode}}' "$drill")" = none ] \
  || fail "$drill has a network: a restore drill's throwaway has none"

image="${WORKER_IMAGE:-$(docker inspect -f '{{.Config.Image}}' "$worker_container" 2>/dev/null || true)}"
[ -n "$image" ] || fail "no worker image: set WORKER_IMAGE, or run the worker container $worker_container"
commands="$(docker image inspect -f '{{index .Config.Labels "platform.worker.commands"}}' "$image")"
[[ " $commands " == *" ledger-compact "* ]] || fail "the worker image $image has no ledger-compact (deploy P7b first): it lists: $commands"

# SQL always arrives on stdin, so docker exec never swallows the caller's own stdin.
copy_psql() {
  docker exec -i "$drill" psql -X -q -At -w -v ON_ERROR_STOP=1 -F "$tab" -U "$role" -d "$database"
}

# The worker, as production runs it: the runtime role, its timeouts, the business time zone. The copy trusts local
# connections (restore-drill.sh), so no password is needed — none is passed.
worker() {
  docker run --rm --network "container:$drill" \
    -e "ConnectionStrings__Platform=Host=127.0.0.1;Database=$database;Username=platform_app;GSS Encryption Mode=Disable" \
    -e "BusinessCalendar__TimeZoneId=Asia/Ho_Chi_Minh" \
    --entrypoint dotnet "$image" Platform.Worker.dll "$@"
}

[ "$(copy_psql <<<"SELECT to_regclass('report.player_day') IS NOT NULL")" = t ] \
  || fail "the copy has no report.player_day: its backup predates V016 (deploy P7b, back up again, drill that)"
[ "$(copy_psql <<<"SELECT count(*) FROM report.rollup_day")" = 0 ] \
  || fail "the copy has days rolled up already: this drill moves time on a copy that has none (run it before the first compaction)"

echo "== compaction drill on $drill (worker image $image, shift $shift_days days)"

# --- 2. Every instant of a round moves back together, so each CHECK between two of them still holds.
shift_started=$SECONDS
copy_psql <<SQL
BEGIN;
SET LOCAL session_replication_role = replica;
SET LOCAL drill.shift_days = '$shift_days';
DO \$\$
DECLARE
    t record;
BEGIN
    FOR t IN
        SELECT c.table_schema, c.table_name,
               string_agg(format('%I = %I - %s * interval ''1 day''', c.column_name, c.column_name,
                                 current_setting('drill.shift_days')), ', ') AS sets
          FROM information_schema.columns AS c
          JOIN information_schema.tables AS b ON b.table_schema = c.table_schema AND b.table_name = c.table_name
         WHERE b.table_type = 'BASE TABLE'
           AND c.table_schema = 'game'
           AND c.table_name IN ('round', 'sicbo_round', 'baucua_round', 'xocdia_round', 'rongho_round', 'lode_draw', 'card_round')
           AND c.data_type = 'timestamp with time zone'
         GROUP BY c.table_schema, c.table_name
    LOOP
        EXECUTE format('UPDATE %I.%I SET %s', t.table_schema, t.table_name, t.sets);
    END LOOP;
END
\$\$;
COMMIT;
SQL
echo "ok: every round's instants moved $shift_days days back in $(( SECONDS - shift_started ))s"

# --- 3. What must not change, and what must.
snapshot() {
  copy_psql <<'SQL'
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT 'balances', md5(coalesce(string_agg(id || ':' || balance, ',' ORDER BY id), ''))
  FROM ledger.account WHERE kind NOT IN (20, 21, 22, 23, 25, 26);
SELECT 'lifetimes', md5(coalesce(string_agg(concat_ws(':', p.id, l.game_id, l.rounds, l.voided_rounds, l.staked, l.voided,
                                                     l.refunded, l.won, l.lost, l.rake, l.table_stake), ',' ORDER BY p.id, l.game_id), ''))
  FROM identity.player AS p CROSS JOIN LATERAL report.player_lifetime(p.id) AS l;
SELECT 'sum of balances', sum(balance) FROM ledger.account;
SELECT 'players', count(*) FROM identity.player;
SELECT 'taixiu rounds', count(*) FROM game.round;
SELECT 'sicbo rounds', count(*) FROM game.sicbo_round;
SELECT 'baucua rounds', count(*) FROM game.baucua_round;
SELECT 'xocdia rounds', count(*) FROM game.xocdia_round;
SELECT 'rongho rounds', count(*) FROM game.rongho_round;
SELECT 'lode draws', count(*) FROM game.lode_draw;
SELECT 'card rounds', count(*) FROM game.card_round;
SELECT 'ledger transactions', count(*) FROM ledger.transaction;
SELECT 'ledger entries', count(*) FROM ledger.entry;
SELECT 'taixiu bets', count(*) FROM game.bet;
SELECT 'sicbo bets', count(*) FROM game.sicbo_bet;
SELECT 'baucua bets', count(*) FROM game.baucua_bet;
SELECT 'xocdia bets', count(*) FROM game.xocdia_bet;
SELECT 'rongho bets', count(*) FROM game.rongho_bet;
SELECT 'lode tickets', count(*) FROM game.lode_ticket;
SELECT 'non-round transactions', count(*) FROM ledger.transaction WHERE reference_kind IS NULL OR reference_kind NOT IN (2, 3, 5, 6, 7, 12, 13);
COMMIT;
SQL
}
value() { awk -F "$tab" -v key="$1" '$1 == key { print $2 }' "$2"; }
before="$workdir/before.tsv"
after="$workdir/after.tsv"
snapshot > "$before"
echo "before:"; sed 's/^/  /' "$before"
[ "$(value 'sum of balances' "$before")" = 0 ] || fail "the copy's balances do not sum to 0 before the compaction"
[ "$(value 'taixiu rounds' "$before")" -gt 1 ] || fail "the copy has no Tài Xỉu round to compact: a drill that saw nothing proves nothing"

# The keys sent again in step 6, read while they are still there: the oldest bet of each game, with its round.
copy_psql > "$workdir/keys.tsv" <<'SQL'
SELECT t.reference_kind, t.reference_id, t.idempotency_key
  FROM ledger.transaction AS t
 WHERE t.id IN (SELECT min(x.id) FROM ledger.transaction AS x WHERE x.kind = 20 AND x.reference_kind IN (2, 5) GROUP BY x.reference_kind)
 ORDER BY t.reference_kind;
SQL

# --- 4. Reconcile, compact, reconcile.
reconcile() { # $1 = label; prints the timing line, saves the output
  local started=$SECONDS status=0
  worker reconcile > "$workdir/reconcile-$1.out" 2> "$workdir/reconcile-$1.err" || status=$?
  echo "reconcile $1: exit $status in $(( SECONDS - started ))s — $(head -c 300 "$workdir/reconcile-$1.out")"
  [ "$status" -le 1 ] || fail "reconcile $1 could not run (exit $status): $(cat "$workdir/reconcile-$1.err")"
  sed -n 's/^Reconciliation violation of \([A-Za-z]*\) .*/\1/p' "$workdir/reconcile-$1.err" | sort | uniq -c | sed 's/^/    /'
}
reconcile before

compact_started=$SECONDS
status=0
worker ledger-compact --by compaction-drill > "$workdir/compact.out" 2> "$workdir/compact.err" || status=$?
echo "ledger-compact: exit $status in $(( SECONDS - compact_started ))s"
cat "$workdir/compact.out"
# The timings the drill is also for (THIET-KE-P7B §14.1, Q8): the reconciliations the command ran around the compaction,
# and the slowest batch of each game — a batch is one statement under the runtime role's 30 s statement timeout.
grep -o '"reconciliation_[a-z]*":{"violations":[0-9]*,"books_violations":[0-9]*,"seconds":[0-9.]*' "$workdir/compact.out" \
  | sed 's/^"reconciliation_\([a-z]*\)":.*"seconds":\(.*\)$/  timing: reconciliation \1 the compaction took \2 s/' || true
grep -o '"game":"[a-z]*"[^}]*}[^}]*"slowest_batch_seconds":[0-9.]*' "$workdir/compact.out" \
  | sed 's/^"game":"\([a-z]*\)".*"slowest_batch_seconds":\(.*\)$/  timing: slowest \1 batch \2 s/' || true
[ "$status" = 0 ] || fail "ledger-compact exited $status: $(cat "$workdir/compact.err")"
grep -q '"outcome":"done"' "$workdir/compact.out" || fail "ledger-compact did not say done"
[ "$(grep -o '"books_violations":0,' "$workdir/compact.out" | wc -l)" = 2 ] \
  || fail "the books did not reconcile both before and after the compaction (books_violations above)"

reconcile after

# --- 5. Compare.
snapshot > "$after"
echo "after:"; sed 's/^/  /' "$after"
problems=0
for key in balances lifetimes 'sum of balances' players 'non-round transactions'; do
  if [ "$(value "$key" "$before")" = "$(value "$key" "$after")" ]; then
    echo "  ok        $key unchanged"
  else
    echo "  MISMATCH  $key: before $(value "$key" "$before"), after $(value "$key" "$after")" >&2
    problems=1
  fi
done
for key in 'taixiu rounds' 'ledger transactions' 'ledger entries'; do
  if [ "$(value "$key" "$after")" -lt "$(value "$key" "$before")" ]; then
    echo "  ok        $key: $(value "$key" "$before") -> $(value "$key" "$after")"
  else
    echo "  MISMATCH  $key did not go down: $(value "$key" "$before") -> $(value "$key" "$after")" >&2
    problems=1
  fi
done
# At most the newest ended round of each game is left — of each ROOM of a Xóc Đĩa version: a version is its game_id, a room
# an index within it (room 0 of game 9 is not room 0 of game 14) — and of each STREAM (303) or station (302) of Lô Đề.
# Counted per game and part from the copy's own rows, so no game, room or stream the copy holds needs naming here.
left="$(copy_psql <<'SQL'
WITH ended AS (
    SELECT 'taixiu' AS game, r.game_id, '0' AS room FROM game.round AS r WHERE r.status IN (3, 4)
    UNION ALL SELECT 'sicbo', r.game_id, '0' FROM game.sicbo_round AS r WHERE r.status IN (3, 4)
    UNION ALL SELECT 'baucua', r.game_id, '0' FROM game.baucua_round AS r WHERE r.status IN (3, 4)
    UNION ALL SELECT 'xocdia', r.game_id, r.room::text FROM game.xocdia_round AS r WHERE r.status IN (3, 4)
    UNION ALL SELECT 'rongho', r.game_id, '0' FROM game.rongho_round AS r WHERE r.status IN (3, 4)
    UNION ALL SELECT 'lode', r.game_id, r.stream FROM game.lode_draw AS r WHERE r.status IN (3, 4)
), parts AS (
    SELECT e.game, e.game_id, e.room, count(*) AS left_over FROM ended AS e GROUP BY e.game, e.game_id, e.room
)
SELECT coalesce(sum(p.left_over), 0), count(*), count(*) FILTER (WHERE p.left_over > 1),
       coalesce(string_agg(format('%s-%s-room-%s:%s', p.game, p.game_id, p.room, p.left_over), ',' ORDER BY p.game, p.game_id, p.room)
                FILTER (WHERE p.left_over > 1), '-')
  FROM parts AS p
SQL
)"
read -r kept parts over overlist <<<"$left"
if [ "$over" = 0 ]; then
  echo "  ok        ended rounds left: $kept, at most one in each of the $parts games, Xóc Đĩa rooms and Lô Đề streams that have one (the newest)"
else
  echo "  MISMATCH  ended rounds left: $kept in $parts games, Xóc Đĩa rooms and Lô Đề streams; more than the newest in $over of them: $overlist" >&2
  problems=1
fi

# --- 6. A forgotten key sent again: the ledger takes the key, the round's absence refuses the bet. Rolled back either way.
while IFS="$tab" read -r kind round key; do
  [ -n "$kind" ] || continue
  if [ "$kind" = 2 ]; then
    bet="INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES ($round, (SELECT min(id) FROM identity.player), 1, 1000, 1);"
  else
    bet="INSERT INTO game.sicbo_round_player (round_id, player_id, stake) VALUES ($round, (SELECT min(id) FROM identity.player), 1000);"
  fi
  out="$(docker exec -i "$drill" psql -X -q -At -w -v ON_ERROR_STOP=1 -v VERBOSITY=verbose -U platform_app -d "$database" 2>&1 <<SQL || true
\set VERBOSITY verbose
BEGIN;
INSERT INTO ledger.transaction (idempotency_key, kind, intent_hash, reference_kind, reference_id)
VALUES ('$key', 20, decode(repeat('00', 32), 'hex'), $kind, $round);
SELECT 'key taken again';
$bet
ROLLBACK;
SQL
)"
  if grep -q '^key taken again$' <<<"$out" && grep -Eq '23503|GAM03' <<<"$out"; then
    echo "  ok        key $key of compacted round $round (kind $kind): taken again by the ledger, the bet refused by the round's absence"
  else
    echo "  MISMATCH  key $key of round $round (kind $kind) sent again: $out" >&2
    problems=1
  fi
done < "$workdir/keys.tsv"
[ -s "$workdir/keys.tsv" ] || { echo "  MISMATCH  no bet key was read before the compaction: nothing was sent again" >&2; problems=1; }

[ "$problems" = 0 ] || fail "compaction drill found problems (above)"
echo "PASS: compaction drill — balances and lifetimes unchanged, books reconcile before and after, forgotten keys move nothing"
