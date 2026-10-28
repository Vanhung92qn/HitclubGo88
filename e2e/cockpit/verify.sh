#!/usr/bin/env bash
# Read-only report on the latest card rounds of one game on the VPS (ssh alias varder4-deploy, docs/VAN-HANH.md): the
# rounds, every seat (net, rake, chips, the moves the machine made for it) and each settled round's sum — the seats' nets
# plus the round's rake must be 0 (CLAUDE.md §3 rule 7). A report that saw nothing proves nothing (CLAUDE.md §4): it
# FAILS when no settled round is found.
# Usage: bash e2e/cockpit/verify.sh <game_id> [rounds=3]
# Exit code: 0 = every settled round sums to 0 · 1 = one does not, or none was found · 2 = usage, or the query did not run.
set -euo pipefail

gid="${1:-}"
rounds="${2:-3}"
if [[ ! "$gid" =~ ^[0-9]+$ || ! "$rounds" =~ ^[0-9]+$ || "$rounds" -lt 1 ]]; then
  echo "usage: bash e2e/cockpit/verify.sh <game_id> [rounds=3]" >&2
  exit 2
fi

out="$(mktemp)"
trap 'rm -f "$out"' EXIT
# docker exec needs -i: psql reads this script on stdin (an exec without -i runs nothing and still exits 0). The verdict
# is read from the output file, never through a pipe (a pipe's exit code is its last command's).
if ! ssh varder4-deploy "docker exec -i platform-postgres-1 psql -U platform_owner -d platform -X -q -v ON_ERROR_STOP=1 -P pager=off -v gid=$gid -v n=$rounds" >"$out" 2>&1 <<'SQL'
\echo === rounds
SELECT id, table_id, status, money_model, stake, collected, rake, ended_at
  FROM game.card_round WHERE game_id = :gid ORDER BY id DESC LIMIT :n;
\echo === seats
SELECT s.round_id, s.seat, p.username, s.hold, s.net, s.rake, s.chips_after, s.balance_after, s.turns, s.machine_turns
  FROM game.card_round_seat s JOIN identity.player p ON p.id = s.player_id
 WHERE s.round_id IN (SELECT id FROM game.card_round WHERE game_id = :gid ORDER BY id DESC LIMIT :n)
 ORDER BY s.round_id DESC, s.seat;
\echo === settled rounds: the seats' nets plus the round's rake
SELECT r.id, sum(s.net) + r.rake AS must_be_zero
  FROM game.card_round r JOIN game.card_round_seat s ON s.round_id = r.id
 WHERE r.id IN (SELECT id FROM game.card_round WHERE game_id = :gid ORDER BY id DESC LIMIT :n) AND r.status = 2
 GROUP BY r.id, r.rake ORDER BY r.id DESC;
SELECT count(*) AS checked, count(*) FILTER (WHERE t.total <> 0) AS broken
  FROM (SELECT r.id, sum(s.net) + r.rake AS total
          FROM game.card_round r JOIN game.card_round_seat s ON s.round_id = r.id
         WHERE r.id IN (SELECT id FROM game.card_round WHERE game_id = :gid ORDER BY id DESC LIMIT :n) AND r.status = 2
         GROUP BY r.id, r.rake) t \gset
\echo settled rounds checked: :checked, not summing to 0: :broken
SELECT (:checked = 0 OR :broken > 0) AS failed \gset
\if :failed
\echo VERDICT FAIL
\else
\echo VERDICT PASS
\endif
SQL
then
  cat "$out"
  echo "verify: the query did not run (ssh, docker or psql)" >&2
  exit 2
fi
cat "$out"
grep -qx 'VERDICT PASS' "$out"
