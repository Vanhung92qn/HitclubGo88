#!/usr/bin/env bash
# Fails unless every app container runs the image of its service's content tag in this checkout (tools/service_tags.py,
# docs/THIET-KE-P4.md §4.7.3) and is healthy, the gamehost runs as one colour — the one its colour state names — at the
# gamehost's tag, with no other gamehost running, and Caddy runs this checkout's Caddyfile.
# Exists because `docker compose up -d --build --wait` once exited 0 while the old containers kept running — and Caddy
# served a Caddyfile two commits old on production (a single-file mount kept the inode git had replaced).
# Usage: verify-revision.sh <compose-project> <gamehost state file>   (platform: deploy.sh; platform-staging: stage.sh)
set -euo pipefail
cd "$(dirname "$0")/../.."

project="${1:?usage: verify-revision.sh <compose-project> <gamehost state file>}"
state="${2:?usage: verify-revision.sh <compose-project> <gamehost state file>}"
service_tags="$(python3 tools/service_tags.py)"
eval "$service_tags"
colour_tags="$(bash deploy/scripts/gamehost.sh env "$project" "$state")"
eval "$colour_tags"
status=0

running() { [ "$(docker inspect -f '{{.State.Running}}' "$1" 2>/dev/null)" = true ]; }
# Its healthcheck's verdict: a container that runs is not yet one that serves. A deploy that left the gamehost's tag alone
# left an unhealthy serving colour alone too, and reported success (review P4.6 round 1).
health() { docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$1" 2>/dev/null || echo missing; }
check() { # $1 = container, $2 = the revision it must run
  local actual
  actual="$(docker inspect -f '{{index .Config.Labels "org.opencontainers.image.revision"}}' "$1" 2>/dev/null || echo missing)"
  if [ "$actual" != "$2" ]; then
    echo "FAIL: $1 runs revision '$actual', expected '$2'" >&2
    status=1
  elif ! running "$1"; then
    echo "FAIL: $1 is at '$2' but not running" >&2
    status=1
  elif [ "$(health "$1")" != healthy ]; then
    echo "FAIL: $1 runs $2 but is $(health "$1"), not healthy" >&2
    status=1
  else
    echo "ok: $1 runs $2"
  fi
}

check "$project-api-1" "$API_TAG"
check "$project-worker-1" "$WORKER_TAG"
check "$project-admin-1" "$ADMIN_TAG"
if [ "$GAMEHOST_ACTIVE" = none ]; then
  echo "FAIL: $state names no serving gamehost colour" >&2
  status=1
else
  check "$project-gamehost-$GAMEHOST_ACTIVE-1" "$GAMEHOST_TAG"
  idle="$([ "$GAMEHOST_ACTIVE" = blue ] && echo green || echo blue)"
  for other in "$project-gamehost-$idle-1" "$project-gamehost-1"; do
    if running "$other"; then
      echo "FAIL: $other runs beside the serving colour ($GAMEHOST_ACTIVE)" >&2
      status=1
    fi
  done
fi

# The configuration Caddy runs (its admin API) against deploy/caddy/Caddyfile as Caddy adapts it now, in the container
# (the directory mount shows the checkout's file, and the container's environment fills its placeholders).
caddy="$project-caddy-1"
loaded="$(docker exec "$caddy" wget -qO- http://127.0.0.1:2019/config/ 2>/dev/null || true)"
adapted="$(docker exec "$caddy" caddy adapt --config /etc/caddy/Caddyfile --adapter caddyfile 2>/dev/null || true)"
if python3 -c 'import json, sys; sys.exit(0 if json.loads(sys.argv[1]) == json.loads(sys.argv[2]) else 1)' "$loaded" "$adapted" 2>/dev/null; then
  echo "ok: $caddy runs deploy/caddy/Caddyfile of this checkout"
else
  echo "FAIL: $caddy does not run deploy/caddy/Caddyfile of this checkout (caddy reload, or rollout.sh)" >&2
  status=1
fi

exit "$status"
