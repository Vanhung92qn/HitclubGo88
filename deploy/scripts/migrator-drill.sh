#!/usr/bin/env bash
# The drill of a migrator that gives up (review P5.6 round 3, M3-1; docs/VAN-HANH.md, "Triển khai"): on the staging stack
# `stage --keep` left up, a rollout whose migrator cannot have the lock it needs. While it gives way — sixty times, a
# minute and a half — and once it has given up, everything that served must still serve: the api and the worker the very
# containers they were, the api answering, the game host's colour and Caddy untouched; and the rollout must have failed,
# and said why.
#
# How the rollout is made to fail, on staging alone and with nothing left behind:
#   - a commit made in the staging checkout, never pushed: this one plus a new file in the api's and in the worker's
#     project — their tags move, as they do with every migration (the migrations' project is an input of both), so an
#     `up` that named them would recreate them;
#   - the newest row of staging's "__EFMigrationsHistory" is taken out: the migrator finds that migration pending again;
#   - a session of the drill's own holds that table in ACCESS SHARE mode, as a backup does: the migrator asks for it
#     ACCESS EXCLUSIVE before it applies anything (EF Core), gives way each time (LiveMigration), and never runs a statement
#     of the migration.
# Afterwards, whatever happened: the session is ended, the row put back, the checkout returned to this commit and rolled
# out, the images built for the drill removed — and staging is checked to run this checkout again.
#
#   --old-order   the drill's own self-test, and the proof of M3-1 on staging: the commit also carries rollout.sh with its
#                 ONE `up` of before (postgres, migrator, api, worker and caddy together). The verdict must then FAIL —
#                 the api and the worker replaced and never started, the api not answering, nothing said — and nowhere
#                 else: the exit code is 0 when it failed exactly there.
#
# Prints one line a check (ok / FAIL), then PASS or FAIL. Exit code: 0 on PASS (with --old-order: on the failure
# expected), 1 otherwise, 2 when the drill could not begin. Files in ~/load-reports/migrator-drill-<UTC stamp>/:
# rollout.log (the failed rollout, the migrator's lines in it), migrator.log, samples.txt (a look a second: when it began,
# the api's and the worker's container and state, whether the api answered, when it ended), back.log, verdict.txt.
# Runs on the VPS as `deploy`, invoked by tools/vps.sh migrator-drill. Holds the staging lock throughout. About 5 min:
# two images built, the migrator's minute and a half, the way back. Staging only: the project is named here.
# Usage: bash deploy/scripts/migrator-drill.sh [--old-order]
#        bash deploy/scripts/migrator-drill.sh --old-order-program   (prints the sed program of --old-order; nothing is run)
set -uo pipefail
cd "$(dirname "$0")/../.."

# rollout.sh as it was before the migrator ran alone: one `up` for the six, and nothing asked of the migrator itself.
old_order_program='s/^"\${compose\[@\]}" up -d --no-build --wait postgres$/"${compose[@]}" up -d --no-build --wait postgres migrator api worker admin caddy/
/^migrator="\$project-migrator-1"$/,/^fi$/d
/^"\${compose\[@\]}" up -d --no-build --no-deps --wait api worker admin caddy$/d'
old_order=false
case "${1:-}" in
  --old-order-program) echo "$old_order_program"; exit 0 ;;
  --old-order) old_order=true; shift ;;
esac
[ $# -eq 0 ] || { echo "usage: migrator-drill.sh [--old-order]" >&2; exit 2; }

STAGING_DIR="$HOME/staging"
project=platform-staging
state="$STAGING_DIR/gamehost.env"
env_file="$STAGING_DIR/.env"
compose=(docker compose -p "$project" -f deploy/compose.yml -f deploy/compose.staging.yml --env-file "$env_file")
# The session that holds the history table, by the name it gives itself; and how long it holds it at most, should the
# drill be killed before it ends it: the builds, the migrator's minute and a half, and room.
holder=migrator-drill
hold_seconds=1800

[ -f "$env_file" ] || { echo "migrator-drill: no staging stack (tools/vps.sh stage --keep first)" >&2; exit 2; }
if [ -n "$(git status --porcelain)" ]; then
  echo "migrator-drill: the staging checkout has changes: refusing to commit the drill's probe on top of them" >&2
  exit 2
fi
# The lock of stage.sh and load.sh — found on fd 9 when tools/vps.sh took it before moving the checkout.
if [ "$(readlink -f /proc/self/fd/9 2>/dev/null)" != "$(readlink -f "$STAGING_DIR/.lock")" ]; then
  exec 9> "$STAGING_DIR/.lock"
fi
flock 9

here="$(git rev-parse HEAD)"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
out="$HOME/load-reports/migrator-drill-$stamp"
mkdir -p "$out"
rollout() { ( source deploy/scripts/tags.sh "$project" "$state" && bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}" ); }
if ! bash deploy/scripts/verify-revision.sh "$project" "$state" > "$out/before.log" 2>&1; then
  echo "migrator-drill: staging does not run this checkout ($here): tools/vps.sh stage --keep on this commit first" >&2
  exit 2
fi

# Every statement of the drill, on STAGING's database: psql in its own container, as the owner over the local socket.
sql() { docker exec "$project-postgres-1" psql -U platform_owner -d platform -At -v ON_ERROR_STOP=1 -c "$1"; }
id_of() { docker inspect -f '{{.Id}}' "$project-$1-1" 2>/dev/null || echo missing; }
status_of() { docker inspect -f '{{.State.Status}}' "$project-$1-1" 2>/dev/null || echo missing; }
# REST, asked where Caddy asks it: the api by its name on the stack's network.
answers() { docker exec "$project-caddy-1" wget -q -T 2 -O /dev/null http://api:8080/health/version > /dev/null 2>&1; }
look() { # one line: when it began, the api's container and state, the worker's, whether the api answered, when it ended
  local began
  began="$(date -u +%s)"
  printf '%s %s %s %s %s %s %s\n' "$began" "$(id_of api)" "$(status_of api)" "$(id_of worker)" "$(status_of worker)" \
    "$(answers && echo answered || echo unanswered)" "$(date -u +%s)"
}

colour_tags="$(bash deploy/scripts/gamehost.sh env "$project" "$state")"
eval "$colour_tags"
colour="gamehost-$GAMEHOST_ACTIVE"
before="$(id_of api) $(status_of api) $(id_of worker) $(status_of worker) $(id_of "$colour") $(status_of "$colour") $(id_of caddy) $(status_of caddy)"
read -r api_before api_status worker_before worker_status colour_before colour_status caddy_before caddy_status <<< "$before"
if [ "$api_status $worker_status $colour_status $caddy_status" != "running running running running" ] || ! answers; then
  echo "migrator-drill: the api, the worker, $colour and Caddy do not all run and answer before the drill: $before" >&2
  exit 2
fi

# The newest migration on record: its row is what the drill takes out, and puts back.
newest="$(sql 'SELECT "MigrationId" || chr(124) || "ProductVersion" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1' 2>> "$out/drill.log")"
if ! [[ "$newest" =~ ^([0-9]{14}_[A-Za-z0-9]+)\|([0-9A-Za-z.+-]+)$ ]]; then
  echo "migrator-drill: staging's database names no newest migration ('$newest'): nothing to make pending" >&2
  exit 2
fi
migration="${BASH_REMATCH[1]}"
product="${BASH_REMATCH[2]}"

# The probe: made without touching the working tree (a temporary index, then commit-tree) — written there first, a run
# killed before its commit leaves an untracked file that makes service_tags.py refuse every later stage (review P4.6
# round 2, as load.sh's V10 probe).
index="$(mktemp)"
GIT_INDEX_FILE="$index" git read-tree HEAD
for service in Api Worker; do
  blob="$(printf 'the probe of migrator-drill %s\n' "$stamp" | git hash-object -w --stdin)"
  GIT_INDEX_FILE="$index" git update-index --add --cacheinfo "100644,$blob,backend/src/Platform.$service/migrator-drill-probe.txt"
done
if [ "$old_order" = true ]; then
  blob="$(sed "$old_order_program" deploy/scripts/rollout.sh | git hash-object -w --stdin)"
  if [ "$blob" = "$(git rev-parse HEAD:deploy/scripts/rollout.sh)" ]; then
    rm -f "$index"
    echo "migrator-drill: --old-order changes nothing in deploy/scripts/rollout.sh (did its lines change?)" >&2
    exit 2
  fi
  GIT_INDEX_FILE="$index" git update-index --add --cacheinfo "100644,$blob,deploy/scripts/rollout.sh"
fi
tree="$(GIT_INDEX_FILE="$index" git write-tree)"
rm -f "$index"
probe="$(git -c user.name=migrator-drill -c user.email=migrator-drill@localhost commit-tree "$tree" -p "$here" -m "the probe of migrator-drill (staging only, never pushed)")"

sampler=""
restored=false
restore() { # the way back, once: whatever the drill reached
  [ "$restored" = false ] || return 0
  restored=true
  [ -z "$sampler" ] || kill "$sampler" 2> /dev/null || true
  # In the select list, over the holder's own rows — never in a WHERE clause.
  sql "SELECT pg_terminate_backend(pid) FROM (SELECT pid FROM pg_stat_activity WHERE application_name = '$holder') AS held" >> "$out/drill.log" 2>&1 || true
  sql "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('$migration', '$product') ON CONFLICT DO NOTHING" >> "$out/drill.log" 2>&1 ||
    echo "WARNING: the row of $migration could not be put back into staging's \"__EFMigrationsHistory\": tools/vps.sh stage --keep again" >&2
  git checkout --quiet --force --detach "$here"
  rollout > "$out/back.log" 2>&1 || echo "WARNING: rolling back after the drill failed ($out/back.log): tools/vps.sh stage --keep again" >&2
}
trap restore EXIT

# From here staging says "one migration pending", and nobody may lock its history table but to read it.
sql "DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '$migration'" >> "$out/drill.log" 2>&1 ||
  { echo "migrator-drill: the row of $migration could not be taken out" >&2; exit 2; }
sql "SET application_name = '$holder'; BEGIN; LOCK TABLE \"__EFMigrationsHistory\" IN ACCESS SHARE MODE; SELECT pg_sleep($hold_seconds)" >> "$out/drill.log" 2>&1 &
held=0
for _ in $(seq 1 40); do
  held="$(sql "SELECT count(*) FROM pg_locks AS l JOIN pg_stat_activity AS a ON a.pid = l.pid WHERE a.application_name = '$holder' AND l.relation = '\"__EFMigrationsHistory\"'::regclass AND l.mode = 'AccessShareLock' AND l.granted" 2>> "$out/drill.log" || echo 0)"
  [ "$held" != 1 ] || break
  sleep 0.5
done
if [ "$held" != 1 ]; then
  echo "migrator-drill: its session did not get to hold staging's \"__EFMigrationsHistory\": nothing was rolled out" >&2
  exit 2
fi

look > "$out/samples.txt"
( while true; do sleep 1; look >> "$out/samples.txt"; done ) &
sampler=$!
git checkout --quiet --force --detach "$probe"
started="$(date -u +%s)"
since="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
rollout_exit=0
rollout > "$out/rollout.log" 2>&1 || rollout_exit=$?
ended="$(date -u +%s)"
# Its lines, asked of its container: the rollout of --old-order prints none of them.
docker logs --since "$since" "$project-migrator-1" > "$out/migrator.log" 2>&1 || true
# And once it has given up: three looks more, each begun after the rollout had ended.
for _ in $(seq 1 120); do
  [ "$(awk -v ended="$ended" '$1 > ended' "$out/samples.txt" | grep -c . || true)" -lt 3 ] || break
  sleep 0.5
done
kill "$sampler" 2> /dev/null || true
wait "$sampler" 2> /dev/null || true
sampler=""
look >> "$out/samples.txt"
after="$(id_of "$colour") $(status_of "$colour") $(id_of caddy) $(status_of caddy)"
# The images the rollout built for the probe: the api's and the worker's, by the probe's own tags.
probe_images="$( (source deploy/scripts/tags.sh "$project" "$state" && echo "platform/api:$API_TAG platform/worker:$WORKER_TAG") 2>> "$out/drill.log" || true)"

restore
back=false
if [ "$(sql "SELECT count(*) FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '$migration'" 2>> "$out/drill.log" || echo 0)" = 1 ] &&
   bash deploy/scripts/verify-revision.sh "$project" "$state" > "$out/after.log" 2>&1; then
  back=true
fi
for image in $probe_images; do
  docker image rm "$image" >> "$out/drill.log" 2>&1 || true
done

# --- the verdict ------------------------------------------------------------------------------------------------------
failed=0
checks=0
check() { # $1 = true|false, $2 = text
  checks=$((checks + 1))
  if [ "$1" = true ]; then echo "ok   $2"; else echo "FAIL $2"; failed=$((failed + 1)); fi
}
is() { if "$@"; then echo true; else echo false; fi; }
gave_way() { [ "$rollout_exit" -ne 0 ] && grep -q "The migration gave way 60 times" "$out/migrator.log"; }
said() { grep -q "^rollout: the migrator did not complete (exit [0-9]*): STOPPED before anything else was touched" "$out/rollout.log"; }
# The looks that fell in the rollout, wholly or in part; and how many the migrator's own lines call for: one for every two
# times it gave way (a look a second, and its pause of a second after each attempt) — thirty for its sixty.
inside="$(awk -v from="$started" -v to="$ended" '$7 >= from && $1 <= to' "$out/samples.txt" | grep -c . || true)"
gave="$(grep -c "The migration gave way to a session" "$out/migrator.log" || true)"
looks_at_least=$(( gave / 2 > 0 ? gave / 2 : 1 ))
moved="$(awk -v api="$api_before" -v worker="$worker_before" '$2 != api || $3 != "running" || $4 != worker || $5 != "running"' "$out/samples.txt" | grep -c . || true)"
unanswered="$(awk '$6 != "answered"' "$out/samples.txt" | grep -c . || true)"
all="$(grep -c . "$out/samples.txt" || true)"
last="$(tail -n 1 "$out/samples.txt")"
{
  check "$(is gave_way)" "the rollout failed at the migrator, which gave way sixty times: rollout exit $rollout_exit ($out/rollout.log, migrator.log)"
  check "$(is said)" "the rollout said that the migrator did not complete, and that nothing else was touched"
  check "$(is [ "$inside" -ge "$looks_at_least" ])" "the drill looked while the migrator gave way, once for every two times at least: $inside looks in the rollout's $((ended - started)) s for $gave times ($all looks in all)"
  check "$(is [ "$moved" -eq 0 ])" "the api and the worker stayed the containers they were, running, at every look: $moved of $all looks say otherwise (the last: $last)"
  check "$(is [ "$unanswered" -eq 0 ])" "the api answered at every look: $unanswered of $all looks went unanswered"
  check "$(is [ "$after" = "$colour_before running $caddy_before running" ])" "the game host's colour ($colour) and Caddy were not touched"
  check "$back" "staging is back on this checkout, its newest migration ($migration) on record again: $out/back.log, after.log"
  if [ "$failed" -eq 0 ]; then echo "PASS T6 (migrator-drill): $checks checks"; else echo "FAIL T6 (migrator-drill): $checks checks"; fi
} | tee "$out/verdict.txt"
failed="$(grep -c '^FAIL ' "$out/verdict.txt" || true)"

if [ "$old_order" = true ]; then
  # The order of before: the old api and worker stopped and removed before the migrator had started, the new ones never
  # started, and the rollout silent about it. Exactly that — and staging back as it was.
  if difference="$(python3 -B deploy/scripts/load-verdict.py --failed-exactly "$out/verdict.txt" \
       "the rollout said that the migrator did not complete" "the api and the worker stayed the containers they were" \
       "the api answered at every look" 2>&1)"; then
    echo "PASS migrator-drill --old-order: under the one \`up\` of before the verdict fails where M3-1 says, and nowhere else; files in $out"
    exit 0
  fi
  echo "FAIL migrator-drill --old-order: ${difference:-no verdict}; files in $out"
  exit 1
fi
echo "migrator-drill: files in $out"
[ "$failed" -eq 0 ] || exit 1
exit 0
