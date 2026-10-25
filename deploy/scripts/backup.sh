#!/usr/bin/env bash
# Logical backup of the `platform` database as one SET of files; keeps the newest 14 sets. Runs on the VPS
# as `deploy`. A set, all owner-only, named by its UTC stamp:
#   platform-<stamp>.dump          pg_dump --format=custom, streamed out of the PostgreSQL container
#   platform-<stamp>.roles.sql     pg_dumpall --roles-only --no-role-passwords. Roles are cluster-wide, so the
#                                  dump does not hold them: attributes, CONNECTION LIMIT, ALTER ROLE ... SET and
#                                  memberships live only here. Passwords are NOT included.
#   platform-<stamp>.manifest.tsv  exact COUNT(*) per table, object and privilege counts, role attributes and
#                                  memberships, read in the SAME snapshot as the dump: what restore-drill.sh
#                                  compares the restored copy against
#   platform-<stamp>.dump.sha256   one sha256sum line per file above:  cd <dir> && sha256sum -c <this file>
# On success the dump path is the ONLY line on stdout, so:  restore-drill.sh "$(backup.sh)"
# Not done here yet: offsite copies and scheduling (see docs/VAN-HANH.md).
# PG_CONTAINER and BACKUP_DIR exist for the drill's own tests; production uses the defaults.
# BACKUP_TEST_PAUSE_SECONDS (tests only; refused against the production container) sleeps between the
# snapshot export and pg_dump, so a test can write rows inside that window deterministically.
set -euo pipefail

production_container=platform-postgres-1
container="${PG_CONTAINER:-$production_container}"
backup_dir="${BACKUP_DIR:-$HOME/backups}"
test_pause="${BACKUP_TEST_PAUSE_SECONDS:-}"
database=platform
role=platform_owner
keep=14
tab=$'\t'

fail() { echo "FAIL: $*" >&2; exit 1; }

# A test hook must never change how production is backed up. Container IDs are compared, not names, so the
# production container is refused under any spelling.
if [ -n "$test_pause" ]; then
  [[ "$test_pause" =~ ^[0-9]+$ ]] || fail "BACKUP_TEST_PAUSE_SECONDS must be a whole number of seconds"
  target_id="$(docker inspect -f '{{.Id}}' "$container")" || fail "no such container: $container"
  production_id="$(docker inspect -f '{{.Id}}' "$production_container" 2>/dev/null || true)"
  [ "$target_id" != "$production_id" ] \
    || fail "BACKUP_TEST_PAUSE_SECONDS is a test hook; refusing it against the production container $production_container"
fi

# A dump is a full copy of the database: owner-only, from the first byte on.
umask 077
mkdir -p "$backup_dir"
chmod 700 "$backup_dir"

# One backup at a time: two runs in the same second would write the same files. And none beside a deploy or a rollback,
# which hold this lock for as long as they run (tools/vps.sh): a migration gives way to a pg_dump, then gives up. Not
# waited for: whoever schedules backups runs this again.
exec 9>"$backup_dir/.lock"
flock --nonblock 9 || fail "another backup.sh, or a deploy or rollback (tools/vps.sh), holds $backup_dir/.lock"

base="$backup_dir/platform-$(date -u +%Y%m%dT%H%M%SZ)"
dump="$base.dump"
roles="$base.roles.sql"
manifest="$base.manifest.tsv"
sums="$dump.sha256"
for file in "$dump" "$roles" "$manifest" "$sums"; do
  [ ! -e "$file" ] || fail "$file already exists"
done
trap 'rm -f -- "$dump.partial" "$roles.partial" "$manifest.partial" "$sums.partial"' EXIT

# The manifest: one line per fact, section<TAB>key<TAB>value. restore-drill.sh runs a copy of these queries on
# the restored copy and compares line by line, so the two copies must stay identical; any drift shows up
# there as a MISMATCH or a "missing" line, never as a pass.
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

# --- 1. ONE transaction on the source holds the snapshot for the whole backup. REPEATABLE READ fixes the
# snapshot at its first statement, which exports it; pg_dump imports it (--snapshot), and the manifest is read
# in this same transaction afterwards: dump and manifest describe the same instant, so rows written meanwhile
# never show up as a difference in the drill.
# Unix-socket auth inside the container is `trust` (pg_hba.conf "local all all trust", checked 2026-10-05);
# --no-password turns a future change of that into an error instead of a prompt that hangs.
coproc session { docker exec -i "$container" psql -X -q -At -w -v ON_ERROR_STOP=1 -F "$tab" -U "$role" -d "$database"; }
session_pid=$session_PID
# Own copies of both pipe ends: bash closes the coproc's when it reaps the process, possibly before its last
# output has been read.
exec {to_session}>&"${session[1]}" {from_session}<&"${session[0]}"
# The session sits idle in its transaction while pg_dump runs: switch off the timeouts that could end it, as
# pg_dump does for its own session.
printf '%s\n' \
  'SET statement_timeout = 0; SET lock_timeout = 0; SET idle_in_transaction_session_timeout = 0; SET transaction_timeout = 0;' \
  'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;' \
  'SELECT pg_catalog.pg_export_snapshot();' >&"$to_session"
snapshot=""
IFS= read -r -t 60 snapshot <&"$from_session" || fail "the source session exported no snapshot"
[[ "$snapshot" =~ ^[0-9A-F]+-[0-9A-F]+-[0-9]+$ ]] || fail "unexpected snapshot id from the source session: $snapshot"

# --- 2. Roles, right after the export. pg_dumpall has no --snapshot; a role changed in this short window
# shows up in the drill as a role MISMATCH, never as a pass.
docker exec "$container" pg_dumpall --roles-only --no-role-passwords --no-password --username="$role" \
  --database="$database" > "$roles.partial"

if [ -n "$test_pause" ]; then
  echo "!!! TEST PAUSE: ${test_pause}s between the snapshot export and pg_dump (BACKUP_TEST_PAUSE_SECONDS)" >&2
  sleep "$test_pause"
fi

# --- 3. The dump, in the exported snapshot.
# Never `docker exec -t`: a TTY rewrites LF bytes as CRLF and silently corrupts the binary archive.
docker exec "$container" pg_dump --format=custom --no-password --username="$role" --dbname="$database" \
  --snapshot="$snapshot" > "$dump.partial"

# --- 4. The manifest, still in the held transaction; then COMMIT and quit. The session must exit 0:
# ON_ERROR_STOP ends it at the first failed query, which would leave a truncated manifest.
manifest_sql >&"$to_session"
printf '%s\n' 'COMMIT;' '\q' >&"$to_session"
exec {to_session}>&-
cat <&"$from_session" > "$manifest.partial"
exec {from_session}<&-
wait "$session_pid" || fail "the source session failed (see above); the manifest is incomplete"

# --- 5. Each file must hold what it is for.
# The archive must be readable and must hold the data of a table every migrated database has.
toc="$(docker exec -i "$container" pg_restore --list < "$dump.partial")"
grep -q ' TABLE DATA public __EFMigrationsHistory ' <<<"$toc" \
  || fail "the archive holds no data for public.__EFMigrationsHistory"
grep -qxF "CREATE ROLE $role;" "$roles.partial" \
  || fail "the roles file has no line 'CREATE ROLE $role;': pg_dumpall wrote no roles"
grep -q "^table${tab}public\.\"__EFMigrationsHistory\"${tab}[1-9]" "$manifest.partial" \
  || fail "the manifest counts no row in public.__EFMigrationsHistory"

sync "$dump.partial" "$roles.partial" "$manifest.partial"
mv -- "$dump.partial" "$dump"
mv -- "$roles.partial" "$roles"
mv -- "$manifest.partial" "$manifest"
# Written last: a set is complete exactly when its checksum file exists.
(cd "$backup_dir" && sha256sum -- "$(basename "$dump")" "$(basename "$roles")" "$(basename "$manifest")") \
  > "$sums.partial"
sync "$sums.partial"
mv -- "$sums.partial" "$sums"

# Retention: the newest $keep sets by name (the UTC stamp sorts chronologically). Only files whose name this
# script writes are ever deleted.
mapfile -t dumps < <(find "$backup_dir" -maxdepth 1 -type f -name 'platform-*.dump' -printf '%f\n' \
  | grep -E '^platform-[0-9]{8}T[0-9]{6}Z\.dump$' | LC_ALL=C sort)
excess=$(( ${#dumps[@]} - keep ))
for (( i = 0; i < excess; i++ )); do
  old="$backup_dir/${dumps[i]%.dump}"
  rm -f -- "$old.dump" "$old.dump.sha256" "$old.roles.sql" "$old.manifest.tsv"
  echo "pruned ${dumps[i]} with its .dump.sha256, .roles.sql and .manifest.tsv" >&2
done

echo "backup: snapshot $snapshot; dump $(stat -c %s "$dump") bytes; roles.sql $(grep -c '^CREATE ROLE ' "$roles") role(s);" \
  "manifest.tsv $(wc -l < "$manifest") line(s)" >&2
sed 's/^/  sha256 /' "$sums" >&2
echo "$dump"
