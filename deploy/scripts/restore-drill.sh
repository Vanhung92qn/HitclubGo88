#!/usr/bin/env bash
# Restore drill: proves that a backup set written by backup.sh restores into a fresh, empty PostgreSQL and
# holds what the source held AT THE BACKUP'S SNAPSHOT. Runs on the VPS as `deploy`:
#
#   restore-drill.sh <dump-path>        (platform-<stamp>.dump; its .roles.sql, .manifest.tsv and
#                                        .dump.sha256 are found next to it)
#
# 1. Verify the checksum of all three files before anything else.
# 2. Start a throwaway PostgreSQL from the SAME image as the source (data on tmpfs, no network, random name).
# 3. Apply roles.sql (roles with attributes, connection limits, settings, memberships), then pg_restore the
#    dump with --exit-on-error.
# 4. Compare the restored copy with the MANIFEST written in the dump's snapshot: exact COUNT(*) of every table
#    in every non-system schema, counts of schema objects and privileges, role attributes and memberships.
# 5. If the restored copy has a `ledger` schema, check the ledger invariants there — compaction included: entries a
#    compaction removed (docs/THIET-KE-P7B.md) are counted from ledger.compaction_account.
# 6. Only if everything passed and DRILL_THEN names a script: run it with the throwaway container's name, on the copy
#    (deploy/scripts/compaction-drill.sh: reconcile, compact, reconcile, send a key again); its failure fails the drill.
# The source database is never read: rows written to it after the backup cannot make the drill fail, and the
# drill only proves what the backup set holds. PG_CONTAINER is consulted for one thing, its image.
#
# Exit status: 0 drill passed · 1 drill failed (mismatch, violation, any error) · 2 usage ·
#              4 a mutation was applied and no check caught it (the drill itself is broken).
#
# Mutation testing (a check never seen failing is decoration): DRILL_MUTATION_SQL runs its SQL on the
# RESTORED COPY ONLY, after the restore and before the checks, and the run must then fail, e.g.
#   DRILL_MUTATION_SQL='DELETE FROM public."__EFMigrationsHistory"' restore-drill.sh <dump-path>
#
# PG_CONTAINER (default platform-postgres-1) exists for the drill's own tests against a scratch source.
# DRILL_TMPFS_SIZE / DRILL_MEMORY_LIMIT (default 2g / 3g) size the throwaway for a larger database: the copy lives in RAM.
set -euo pipefail

if [ "$#" -ne 1 ] || [[ "$1" != *.dump ]]; then
  echo "usage: restore-drill.sh <dump-path>   (a platform-<stamp>.dump written by backup.sh)" >&2
  exit 2
fi
dump="$1"
roles="${dump%.dump}.roles.sql"
manifest="${dump%.dump}.manifest.tsv"
sums="$dump.sha256"

source_container="${PG_CONTAINER:-platform-postgres-1}"
database=platform
role=platform_owner
mutation_sql="${DRILL_MUTATION_SQL:-}"
# The restored copy lives in RAM: cap it so a large dump cannot starve the live PostgreSQL (mem_limit 6g
# on a 15 GiB host). Outgrowing the cap fails the restore loudly; the drill then needs a disk volume.
tmpfs_size="${DRILL_TMPFS_SIZE:-2g}"
memory_limit="${DRILL_MEMORY_LIMIT:-3g}"
then_script="${DRILL_THEN:-}"
tab=$'\t'

fail() { echo "FAIL: $*" >&2; exit 1; }

for size in "$tmpfs_size" "$memory_limit"; do
  [[ "$size" =~ ^[1-9][0-9]*[mg]$ ]] || { echo "usage: DRILL_TMPFS_SIZE and DRILL_MEMORY_LIMIT are sizes like 2g or 512m (got '$size')" >&2; exit 2; }
done
if [ -n "$then_script" ] && [ ! -r "$then_script" ]; then
  echo "usage: DRILL_THEN names a script that does not exist or cannot be read: $then_script" >&2
  exit 2
fi

drill=""
workdir="$(mktemp -d)"
cleanup() {
  local status=$?
  if [ -n "$drill" ]; then
    docker rm -f -v "$drill" >/dev/null 2>&1 || true
    if docker container inspect "$drill" >/dev/null 2>&1; then
      echo "FAIL: could not remove the throwaway container $drill; run: docker rm -f -v $drill" >&2
      [ "$status" -ne 0 ] || status=1
    fi
  fi
  rm -rf -- "$workdir"
  [ "$status" -eq 0 ] || echo "restore drill FAILED (exit $status)" >&2
  exit "$status"
}
trap cleanup EXIT
trap 'exit 129' HUP
trap 'exit 130' INT
trap 'exit 143' TERM

echo "== restore drill: $dump"
if [ -n "$mutation_sql" ]; then
  echo "!!! MUTATION TEST: DRILL_MUTATION_SQL is set. The RESTORED COPY will be tampered with; this run MUST fail." >&2
fi

# --- 1. Checksums first: never restore bytes that changed since backup.sh hashed them. The checksum file
# must list exactly the three files of the set, each once.
[ -f "$dump" ] || fail "no such file: $dump"
[ -f "$sums" ] || fail "missing checksum file: $sums"
lines="$(wc -l < "$sums")"
[ "$lines" -eq 3 ] || fail "malformed checksum file: $sums has $lines line(s), expected 3 (dump, roles.sql, manifest.tsv)"
for file in "$dump" "$roles" "$manifest"; do
  name="$(basename "$file")"
  [ -f "$file" ] || fail "no such file: $file"
  expected="$(awk -v name="$name" '$2 == name { print $1 }' "$sums")"
  [[ "$expected" =~ ^[0-9a-f]{64}$ ]] || fail "malformed checksum file: $sums has no single valid line for $name"
  actual="$(sha256sum "$file" | cut -d' ' -f1)"
  [ "$actual" = "$expected" ] || fail "sha256 mismatch for $file: expected $expected, actual $actual"
  echo "ok: sha256 $actual  $name"
done

# --- 2. Throwaway PostgreSQL: same image as the source (PostgreSQL 18 catalogs NOT NULL constraints in
# pg_constraint, so another major version would count objects differently). --network none: no port is
# published and nothing can reach it, so trust auth costs nothing and keeps passwords out of `docker inspect`.
image="$(docker inspect -f '{{.Image}}' "$source_container")"
drill="restore-drill-$(od -An -N4 -tx1 /dev/urandom | tr -d ' \n')"
docker run -d --name "$drill" --label platform.restore-drill=1 \
  --network none --tmpfs "/var/lib/postgresql:size=$tmpfs_size" --memory "$memory_limit" \
  -e POSTGRES_USER="$role" -e POSTGRES_DB="$database" -e POSTGRES_HOST_AUTH_METHOD=trust \
  "$image" >/dev/null

# Wait for the FINAL server over TCP: the entrypoint first runs a temporary server on the unix socket
# only, and a restore started then is cut off when it stops (seen on this VPS: socket ready, then gone).
ready=no
for _ in $(seq 1 120); do
  if docker exec "$drill" pg_isready -q -h 127.0.0.1 -U "$role" -d "$database" >/dev/null 2>&1; then
    ready=yes
    break
  fi
  [ "$(docker inspect -f '{{.State.Running}}' "$drill")" = true ] || break
  sleep 0.5
done
if [ "$ready" != yes ]; then
  docker logs --tail 30 "$drill" >&2 || true
  fail "throwaway PostgreSQL $drill did not become ready"
fi
echo "ok: throwaway PostgreSQL $drill (image $image, tmpfs $tmpfs_size, network none)"

# SQL always arrives on stdin, so docker exec never swallows the caller's own stdin.
drill_psql() {
  docker exec -i "$drill" psql -X -q -At -w -v ON_ERROR_STOP=1 -F "$tab" -U "$role" -d "$database"
}

created_at="$(docker exec -i "$drill" pg_restore --list < "$dump" | sed -n 's/^; Archive created at //p')"
echo "ok: archive readable, created at ${created_at:-unknown}"

# --- 3. Roles first: cluster-wide, so the dump does not hold them, yet it names them (owners, grantees).
# roles.sql runs CREATE ROLE for every role, the bootstrap superuser too, which this throwaway already has:
# that one exact line is skipped, and any other error fails the drill.
bootstrap_line="CREATE ROLE $role;"
found="$(grep -cxF -- "$bootstrap_line" "$roles" || true)"
[ "$found" = 1 ] || fail "$(basename "$roles") holds the line '$bootstrap_line' $found time(s), expected exactly once"
grep -vxF -- "$bootstrap_line" "$roles" | drill_psql >/dev/null \
  || fail "$(basename "$roles") did not apply cleanly to the throwaway (error above)"
role_names="$(sed -n 's/^CREATE ROLE \(.*\);$/\1/p' "$roles" | paste -sd ' ' -)"
echo "ok: applied $(basename "$roles"): ${role_names:-no role}"

restore_started=$SECONDS
docker exec -i "$drill" pg_restore --exit-on-error --no-password -U "$role" -d "$database" < "$dump"
echo "ok: pg_restore --exit-on-error finished in $(( SECONDS - restore_started ))s"

if [ -n "$mutation_sql" ]; then
  echo "!!! MUTATION TEST: running on the RESTORED COPY $drill: $mutation_sql" >&2
  docker exec -i "$drill" psql -X -w -v ON_ERROR_STOP=1 -U "$role" -d "$database" <<<"$mutation_sql" >&2
fi

# --- 4. Manifest vs restored copy. The manifest SQL is a copy of backup.sh's: keep the two identical. Any
# drift shows up below as a MISMATCH or a "missing" line, never as a pass.
manifest_sql() {
  cat <<'SQL'
-- Exact COUNT(*) of every table in every non-system schema: row-count metadata (reltuples, pg_stat_*) has lied
-- in cloned databases before.
SELECT format('SELECT %L, %L, count(*) FROM %I.%I',
              'table', format('%I.%I', n.nspname, c.relname), n.nspname, c.relname)
  FROM pg_catalog.pg_class AS c
  JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace
 WHERE c.relkind IN ('r', 'p')
   AND n.nspname <> 'information_schema'
   AND n.nspname NOT LIKE 'pg\_%'
 ORDER BY n.nspname, c.relname
\gexec
WITH s AS (
    SELECT oid FROM pg_catalog.pg_namespace
     WHERE nspname <> 'information_schema' AND nspname NOT LIKE 'pg\_%'
)
SELECT 'object', 'schemas', count(*) FROM s
UNION ALL
SELECT 'object', 'tables', count(*) FROM pg_catalog.pg_class
 WHERE relkind IN ('r', 'p') AND relnamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'views and materialized views', count(*) FROM pg_catalog.pg_class
 WHERE relkind IN ('v', 'm') AND relnamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'sequences', count(*) FROM pg_catalog.pg_class
 WHERE relkind = 'S' AND relnamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'indexes', count(*) FROM pg_catalog.pg_class
 WHERE relkind IN ('i', 'I') AND relnamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'constraints', count(*) FROM pg_catalog.pg_constraint
 WHERE connamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'triggers', count(*) FROM pg_catalog.pg_trigger AS t
  JOIN pg_catalog.pg_class AS c ON c.oid = t.tgrelid
 WHERE NOT t.tgisinternal AND c.relnamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'functions and procedures', count(*) FROM pg_catalog.pg_proc
 WHERE pronamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'privileges on schemas', count(*) FROM pg_catalog.pg_namespace AS n, aclexplode(n.nspacl)
 WHERE n.oid IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'privileges on tables, views, sequences', count(*) FROM pg_catalog.pg_class AS c, aclexplode(c.relacl)
 WHERE c.relnamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'privileges on columns', count(*)
  FROM pg_catalog.pg_attribute AS a
  JOIN pg_catalog.pg_class AS c ON c.oid = a.attrelid, aclexplode(a.attacl)
 WHERE c.relnamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'privileges on functions and procedures', count(*) FROM pg_catalog.pg_proc AS p, aclexplode(p.proacl)
 WHERE p.pronamespace IN (SELECT oid FROM s)
UNION ALL
SELECT 'object', 'default privileges', count(*) FROM pg_catalog.pg_default_acl;
-- Roles are cluster-wide, so never in the dump: every attribute roles.sql restores, passwords aside. rolconfig
-- is sorted and JSON-encoded: order-independent, and never a raw tab or newline in this file.
SELECT 'role', format('%I %s', r.rolname, a.attribute), a.value
  FROM pg_catalog.pg_roles AS r
 CROSS JOIN LATERAL (VALUES
        (1, 'rolsuper', r.rolsuper::text),
        (2, 'rolinherit', r.rolinherit::text),
        (3, 'rolcreaterole', r.rolcreaterole::text),
        (4, 'rolcreatedb', r.rolcreatedb::text),
        (5, 'rolcanlogin', r.rolcanlogin::text),
        (6, 'rolreplication', r.rolreplication::text),
        (7, 'rolbypassrls', r.rolbypassrls::text),
        (8, 'rolconnlimit', r.rolconnlimit::text),
        (9, 'rolconfig', array_to_json(ARRAY(SELECT unnest(r.rolconfig) ORDER BY 1))::text)
       ) AS a (position, attribute, value)
 WHERE r.rolname !~ '^pg_'
 ORDER BY r.rolname, a.position;
-- Memberships with their options. Like pg_dumpall, skip only grants between two predefined pg_* roles: a
-- predefined role granted to one of ours (pg_read_all_data TO platform_app) is listed.
SELECT 'membership',
       format('%I to %I granted by %s', r.rolname, m.rolname, coalesce(quote_ident(g.rolname), a.grantor::text)),
       format('admin_option=%s inherit_option=%s set_option=%s', a.admin_option, a.inherit_option, a.set_option)
  FROM pg_catalog.pg_auth_members AS a
  JOIN pg_catalog.pg_roles AS r ON r.oid = a.roleid
  JOIN pg_catalog.pg_roles AS m ON m.oid = a.member
  LEFT JOIN pg_catalog.pg_roles AS g ON g.oid = a.grantor
 WHERE NOT (r.rolname ~ '^pg_' AND m.rolname ~ '^pg_')
 ORDER BY 2;
SQL
}

{
  echo 'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;'
  manifest_sql
  echo 'COMMIT;'
} | drill_psql > "$workdir/restored.tsv"

# Prints every line of both listings (section<TAB>key<TAB>value); returns 1 if a value differs or a key is
# missing on one side. Every manifest line takes part, whatever its section: nothing in it can be ignored.
# FILENAME, not FNR == NR: with an empty first listing, FNR == NR would read the second one as the first.
compare() { # $1 = manifest, $2 = restored listing
  awk -F "$tab" '
    FILENAME == ARGV[1] { k = $1 FS $2; manifest[k] = $3; order[++n] = k; next }
    { k = $1 FS $2; restored[k] = $3; if (!(k in manifest)) order[++n] = k }
    END {
      bad = 0
      for (i = 1; i <= n; i++) {
        k = order[i]
        split(k, part, FS)
        m = (k in manifest) ? manifest[k] : "missing"
        r = (k in restored) ? restored[k] : "missing"
        if (m == r) {
          printf "  ok        %-10s %s: %s\n", part[1], part[2], m
        } else {
          printf "  MISMATCH  %-10s %s: manifest=%s restored=%s\n", part[1], part[2], m, r
          bad = 1
        }
      }
      exit bad
    }' "$1" "$2"
}

problems=0
echo "== manifest (backup snapshot) vs restored copy: rows per table, objects and privileges, roles and memberships"
compare "$manifest" "$workdir/restored.tsv" || problems=1
tables="$(awk -F "$tab" '$1 == "table"' "$manifest" | wc -l)"
rows="$(awk -F "$tab" '$1 == "table" { total += $3 } END { printf "%d", total }' "$manifest")"
role_count="$(awk -F "$tab" '$1 == "role" && $2 ~ / rolsuper$/' "$manifest" | wc -l)"

# A comparison that saw nothing proves nothing: demand tables, a table every migrated database has, and the
# role that took the backup.
if [ "$tables" -eq 0 ]; then
  echo "FAIL: compared zero tables" >&2
  problems=1
fi
history_rows="$(awk -F "$tab" '$1 == "table" && $2 == "public.\"__EFMigrationsHistory\"" { print $3 }' "$manifest")"
if [ "${history_rows:-0}" -lt 1 ]; then
  echo "FAIL: public.\"__EFMigrationsHistory\" is not among the compared tables (or holds no row)" >&2
  problems=1
fi
if ! awk -F "$tab" -v key="$role rolsuper" '$1 == "role" && $2 == key { found = 1 } END { exit !found }' "$manifest"; then
  echo "FAIL: role $role (it took the backup) is not among the compared roles" >&2
  problems=1
fi

# --- 5. Ledger invariants on the restored copy.
echo "== ledger invariants (restored copy)"
if [ "$(drill_psql <<<"SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname = 'ledger'")" = 1 ]; then
  drill_psql > "$workdir/ledger.tsv" <<'SQL'
-- Entries a compaction removed (docs/THIET-KE-P7B.md) are not there any more: ledger.compaction_account says, per account,
-- what they came to, how many they were and the highest position among them. A copy of before V016 compacted nothing: an
-- empty view stands for the table. Made BEFORE the read-only snapshot (a read-only transaction creates nothing).
SELECT to_regclass('ledger.compaction_account') IS NOT NULL AS has_compaction \gset
\if :has_compaction
CREATE TEMP VIEW compacted AS
    SELECT account_id, sum(credited - debited) AS amount, sum(entries) AS entries, max(last_seq) AS last_seq
      FROM ledger.compaction_account
     GROUP BY account_id;
\else
CREATE TEMP VIEW compacted AS
    SELECT NULL::bigint AS account_id, 0::numeric AS amount, 0::numeric AS entries, 0::bigint AS last_seq
     WHERE false;
\endif
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
WITH per_asset AS (
    SELECT asset, sum(balance) AS total FROM ledger.account GROUP BY asset
), bad AS (
    SELECT asset, total FROM per_asset WHERE total <> 0
)
SELECT 'account balances of each asset sum to 0',
       (SELECT count(*) FROM per_asset) || ' asset(s)',
       (SELECT count(*) FROM bad),
       coalesce((SELECT string_agg(format('asset %s sums to %s', asset, total), '; ' ORDER BY asset)
                   FROM (SELECT * FROM bad ORDER BY asset LIMIT 5) AS sample), '');
WITH per_account AS (
    SELECT a.id, a.balance, coalesce(sum(e.amount), 0) + coalesce(max(c.amount), 0) AS entries
      FROM ledger.account AS a
      LEFT JOIN ledger.entry AS e ON e.account_id = a.id
      LEFT JOIN compacted AS c ON c.account_id = a.id
     GROUP BY a.id, a.balance
), bad AS (
    SELECT id, balance, entries FROM per_account WHERE balance <> entries
)
SELECT 'every account balance equals the sum of its entries, compacted ones included',
       (SELECT count(*) FROM per_account) || ' account(s)',
       (SELECT count(*) FROM bad),
       coalesce((SELECT string_agg(format('account %s balance %s entries %s', id, balance, entries), '; ' ORDER BY id)
                   FROM (SELECT * FROM bad ORDER BY id LIMIT 5) AS sample), '');
-- Per asset, as the schema's own deferred trigger asserts; with one asset it is the plain sum.
WITH per_transaction AS (
    SELECT e.transaction_id, a.asset, sum(e.amount) AS total
      FROM ledger.entry AS e
      JOIN ledger.account AS a ON a.id = e.account_id
     GROUP BY e.transaction_id, a.asset
), bad AS (
    SELECT transaction_id, asset, total FROM per_transaction WHERE total <> 0
)
SELECT 'entries of every transaction sum to 0',
       (SELECT count(*) FROM ledger."transaction") || ' transaction(s)',
       (SELECT count(DISTINCT transaction_id) FROM bad),
       coalesce((SELECT string_agg(format('transaction %s asset %s sums to %s', transaction_id, asset, total), '; '
                                   ORDER BY transaction_id, asset)
                   FROM (SELECT * FROM bad ORDER BY transaction_id, asset LIMIT 5) AS sample), '');
-- Schema v2: each account's history is a chain of positions 1..entry_seq (account_seq), each taken once — by an entry
-- still there, or by one a compaction removed (counted, not listed). Without compaction: the entries numbered 1..n.
WITH kept AS (
    SELECT e.account_id, count(*) AS entries, count(DISTINCT e.account_seq) AS positions,
           min(e.account_seq) AS first_seq, max(e.account_seq) AS last_seq
      FROM ledger.entry AS e
     GROUP BY e.account_id
), per_account AS (
    SELECT a.id, a.entry_seq, coalesce(k.entries, 0) AS kept, coalesce(k.positions, 0) AS positions,
           coalesce(c.entries, 0) AS compacted, coalesce(k.first_seq, 1) AS first_seq, coalesce(k.last_seq, 0) AS last_seq
      FROM ledger.account AS a
      LEFT JOIN kept AS k ON k.account_id = a.id
      LEFT JOIN compacted AS c ON c.account_id = a.id
), bad AS (
    SELECT * FROM per_account
     WHERE kept <> positions OR kept + compacted <> entry_seq OR first_seq < 1 OR last_seq > entry_seq
)
SELECT 'the entries of every account, kept or compacted, take its positions 1..entry_seq once each',
       (SELECT count(*) FROM per_account) || ' account(s)',
       (SELECT count(*) FROM bad),
       coalesce((SELECT string_agg(format('account %s: entry_seq %s, %s entries kept at %s positions (%s..%s), %s compacted',
                                          id, entry_seq, kept, positions, first_seq, last_seq, compacted), '; ' ORDER BY id)
                   FROM (SELECT * FROM bad ORDER BY id LIMIT 5) AS sample), '');
-- balance_after(k) = balance_after(k - 1) + amount(k), from 0 before position 1 — wherever position k - 1 is still there
-- (after a compacted position, the balance check above sums what it removed). Arithmetic in numeric: a corrupt value
-- reports, it does not overflow.
WITH chain AS (
    SELECT e.account_id, e.id, e.account_seq, e.amount, e.balance_after,
           lag(e.account_seq) OVER w AS previous_seq,
           lag(e.balance_after::numeric) OVER w AS previous_balance
      FROM ledger.entry AS e
    WINDOW w AS (PARTITION BY e.account_id ORDER BY e.account_seq, e.id)
), bad AS (
    SELECT account_id, id, account_seq, amount, balance_after, previous_balance FROM chain
     WHERE (account_seq = 1 AND balance_after <> amount)
        OR (previous_seq = account_seq - 1 AND balance_after <> previous_balance + amount)
)
SELECT 'every balance_after equals the previous position''s (0 before the first) plus amount',
       (SELECT count(*) FROM chain) || ' entry(ies)',
       (SELECT count(*) FROM bad),
       coalesce((SELECT string_agg(format('account %s account_seq %s: balance_after %s, expected %s + %s',
                                          account_id, account_seq, balance_after, coalesce(previous_balance, 0), amount),
                                   '; ' ORDER BY account_id, account_seq, id)
                   FROM (SELECT * FROM bad ORDER BY account_id, account_seq, id LIMIT 5) AS sample), '');
WITH last_entry AS (
    SELECT DISTINCT ON (e.account_id) e.account_id, e.account_seq, e.balance_after
      FROM ledger.entry AS e
     ORDER BY e.account_id, e.account_seq DESC, e.id DESC
), per_account AS (
    SELECT a.id, a.balance, a.entry_seq,
           coalesce(l.account_seq, 0) AS last_seq,
           coalesce(l.balance_after, 0) AS last_balance_after
      FROM ledger.account AS a
      LEFT JOIN last_entry AS l ON l.account_id = a.id
), bad AS (
    -- Only where the last position is an entry still there: after a compacted one, the balance check above holds it.
    SELECT id, balance, last_balance_after FROM per_account WHERE last_seq = entry_seq AND balance <> last_balance_after
)
SELECT 'every account balance equals the balance_after of its last position when that entry is kept (0 without entries)',
       (SELECT count(*) FROM per_account) || ' account(s)',
       (SELECT count(*) FROM bad),
       coalesce((SELECT string_agg(format('account %s balance %s, last balance_after %s',
                                          id, balance, last_balance_after), '; ' ORDER BY id)
                   FROM (SELECT * FROM bad ORDER BY id LIMIT 5) AS sample), '');
WITH last_entry AS (
    SELECT e.account_id, max(e.account_seq) AS account_seq
      FROM ledger.entry AS e
     GROUP BY e.account_id
), per_account AS (
    SELECT a.id, a.entry_seq, greatest(coalesce(l.account_seq, 0), coalesce(c.last_seq, 0)) AS last_position
      FROM ledger.account AS a
      LEFT JOIN last_entry AS l ON l.account_id = a.id
      LEFT JOIN compacted AS c ON c.account_id = a.id
), bad AS (
    SELECT id, entry_seq, last_position FROM per_account WHERE entry_seq <> last_position
)
SELECT 'every account entry_seq equals its last position, kept or compacted (0 without entries)',
       (SELECT count(*) FROM per_account) || ' account(s)',
       (SELECT count(*) FROM bad),
       coalesce((SELECT string_agg(format('account %s entry_seq %s, last position %s',
                                          id, entry_seq, last_position), '; ' ORDER BY id)
                   FROM (SELECT * FROM bad ORDER BY id LIMIT 5) AS sample), '');
WITH per_transaction AS (
    SELECT t.id, count(e.id) AS entries
      FROM ledger."transaction" AS t
      LEFT JOIN ledger.entry AS e ON e.transaction_id = t.id
     GROUP BY t.id
), bad AS (
    SELECT id, entries FROM per_transaction WHERE entries < 2
)
SELECT 'every transaction has at least 2 entries',
       (SELECT count(*) FROM per_transaction) || ' transaction(s)',
       (SELECT count(*) FROM bad),
       coalesce((SELECT string_agg(format('transaction %s has %s entry(ies)', id, entries), '; ' ORDER BY id)
                   FROM (SELECT * FROM bad ORDER BY id LIMIT 5) AS sample), '');
COMMIT;
SQL
  [ "$(wc -l < "$workdir/ledger.tsv")" -eq 8 ] || fail "expected 8 ledger invariant results, got $(wc -l < "$workdir/ledger.tsv")"
  while IFS="$tab" read -r name checked violations sample; do
    if [ "$violations" = 0 ]; then
      echo "  ok        $name ($checked)"
    else
      echo "  VIOLATION $name: $violations violation(s) among $checked; first ones: $sample" >&2
      problems=1
    fi
  done < "$workdir/ledger.tsv"
  ledger="checked"
else
  echo "skipped: no ledger schema"
  ledger="skipped (no ledger schema)"
fi

# --- 6. Verdict.
summary="$tables table(s) compared, $rows row(s) compared, $role_count role(s) compared, ledger invariants $ledger, $SECONDS s"
if [ "$problems" -ne 0 ]; then
  fail "restore drill found problems: $summary"
fi
if [ -n "$mutation_sql" ]; then
  echo "FAIL: MUTATION NOT DETECTED: every check passed on a tampered copy; the drill's checks are broken" >&2
  exit 4
fi
echo "PASS: $summary"

# --- 7. What else the copy is for: run only on a copy that passed, never on a tampered one (a mutation exits above).
if [ -n "$then_script" ]; then
  echo "== then: $then_script $drill"
  if ! bash "$then_script" "$drill"; then
    fail "the restore drill passed; $(basename "$then_script") on its copy failed (above)"
  fi
fi
