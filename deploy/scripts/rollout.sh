#!/usr/bin/env bash
# Brings a stack to this checkout, service by service (docs/THIET-KE-P4.md §4.7):
#   1. images it does not have yet are built, once per service and content tag (tools/service_tags.py): a tag's image
#      never changes, so a service whose inputs did not move keeps its image — and its container;
#   2. postgres is brought up, then the migrator runs — ALONE, and to its end: nothing that serves is touched until it
#      has completed, and when it fails the rollout stops there, with the api, the worker, Caddy and the game host's
#      colour running as before (review P5.6 round 3, M3-1);
#   3. api, worker and caddy are brought up: Compose recreates only those whose tag or settings moved;
#   4. Caddy reloads its configuration from the checkout — nothing happens when it is unchanged, and the sockets it
#      proxies keep the old one for 5 min (stream_close_delay);
#   5. the gamehost goes through its colours (gamehost.sh): unchanged, untouched; otherwise blue/green with its drain;
#   6. what runs is checked (verify-revision.sh);
#   7. the games are asked whether they MOVE (game-probe.sh): every game with a switch must be driven, and moving or
#      paused on purpose. A game that is not FAILS the rollout — after all of the above, with nothing undone: it says how
#      the stack stands and what the operator does.
# Runs on the VPS as `deploy`, from deploy.sh (production) and stage.sh (staging), after `source deploy/scripts/tags.sh`.
# Never `up --remove-orphans`: whatever Compose would count as an orphan, a colour that serves must not be among them.
# Usage: bash deploy/scripts/rollout.sh <project> <gamehost state file> -- <compose command…>
set -euo pipefail
cd "$(dirname "$0")/../.."

if [ $# -lt 4 ] || [ "$3" != "--" ]; then
  echo "usage: rollout.sh <project> <gamehost state file> -- <compose command…>" >&2
  exit 2
fi
project="$1"
state="$2"
shift 3
compose=("$@")
: "${API_TAG:?source deploy/scripts/tags.sh first}" "${GAMEHOST_TAG:?}" "${MIGRATOR_TAG:?}" "${WORKER_TAG:?}" "${ADMIN_TAG:?}"

missing=()
for service in migrator api worker admin; do
  tag_variable="${service^^}_TAG"
  docker image inspect "platform/$service:${!tag_variable}" >/dev/null 2>&1 || missing+=("$service")
done
# The gamehost's image comes from the blue colour's definition, its tag set to the gamehost's own.
docker image inspect "platform/gamehost:$GAMEHOST_TAG" >/dev/null 2>&1 || missing+=(gamehost-blue)
if [ ${#missing[@]} -gt 0 ]; then
  echo "rollout: building ${missing[*]}"
  GAMEHOST_BLUE_TAG="$GAMEHOST_TAG" "${compose[@]}" --profile blue build "${missing[@]}"
fi

"${compose[@]}" up -d --no-build --wait postgres

# The migrator, alone and to its end, BEFORE anything that serves is recreated. In one `up` with its dependents — as this
# was — Compose first stops and removes the old container of every service whose tag moved, then starts the migrator, then
# waits for it: and the api's and the worker's tags move with every migration (one project holds the migrations and is an
# input of all three). So the old api and worker were gone before the migrator had started — no REST and no outbox relay
# for as long as it ran, a minute and a half when it gives way to a backup — and stayed gone when it failed.
# `up` and not `run --rm`: the migrator's container stays, exited, at this checkout's tag — stage.sh records its image
# among the six it tested, and its log can still be read. --no-deps: postgres is up and healthy, from the line above.
migrator="$project-migrator-1"
since="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
"${compose[@]}" up -d --no-build --no-deps migrator
# Its lines as it writes them, this run's alone (a container that was not recreated keeps those of its earlier runs): a
# migration that gives way says so each time, and what it gave way to (LiveMigration). Then its exit code — the
# container's own: `up -d` does not carry it.
docker logs --follow --since "$since" "$migrator" 2>&1 | sed 's/^/migrator: /' || true
code="$(docker wait "$migrator")" || code=""
if [ "$code" != 0 ]; then
  echo "rollout: the migrator did not complete (exit ${code:-unknown}): STOPPED before anything else was touched — the api," \
       "the worker, Caddy and the game host run as before, on the schema they know (a migration applied before the one" \
       "that failed stays applied: every migration is compatible with the version that runs). Its lines above say what" \
       "held it; clear that, then deploy again." >&2
  exit 1
fi

# --no-deps: the migrator has run. Left to Compose, it is started once more by this `up` — an exited container is — with
# the old api and worker already stopped, and they are left stopped if it fails then. The `depends_on` of compose.yml
# stays, for any `up` that is not this script's.
"${compose[@]}" up -d --no-build --no-deps --wait api worker admin caddy

# The Caddyfile comes from the checkout through a directory mount: git replaces a file it changes (a new inode), which
# a single-file mount would never show.
docker exec "$project-caddy-1" caddy reload --config /etc/caddy/Caddyfile --adapter caddyfile

bash deploy/scripts/gamehost.sh deploy "$project" "$state" "$GAMEHOST_TAG" -- "${compose[@]}"

# The exit code of `compose up` is not proof (it once exited 0 with old containers running): check what runs.
bash deploy/scripts/verify-revision.sh "$project" "$state"

# "This checkout runs" is not "the game runs" (review P5.6 round 4): a game host that never took its lease is a healthy
# container at the right revision. Asked last, of the worker's own game-status, for every game with a switch.
bash deploy/scripts/game-probe.sh "$project"
