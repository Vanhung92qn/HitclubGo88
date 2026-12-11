#!/usr/bin/env bash
# Brings the production stack to the current checkout (deploy/scripts/rollout.sh): only the services whose content tag
# moved are recreated, and the gamehost goes through its colours — a deploy that leaves the gamehost's inputs alone
# leaves its sockets alone, and one that changes them drains them onto the new colour (docs/THIET-KE-P4.md §4.7).
# Runs on the VPS as `deploy`. Invoked by tools/vps.sh after it has checked out the exact commit that was pushed.
set -euo pipefail
cd "$(dirname "$0")/../.."

ENV_FILE=/opt/platform-env/.env
if [ ! -f "$ENV_FILE" ]; then
  echo "missing $ENV_FILE (see deploy/.env.example)" >&2
  exit 1
fi

# A relay's receiving server runs its override over the stack (deploy/scripts/relay-role.sh, HUONG-DAN-DEPLOY/README.md §12); a .env that
# names a relay source on the source itself — production — is refused here, before anything changes.
relay="$(bash deploy/scripts/relay-role.sh "$ENV_FILE" "${PLATFORM_LIVE_MONITOR_DIR:-/opt/live-monitor}")"
read -r -a relay_files <<< "$relay"

# Production changes one at a time — a deploy, a rollback, a client published or rolled back (tools/client_release.py):
# tools/vps.sh takes this lock before the deploy checkout moves and hands it over on fd 7. Two deploys at once moved the
# checkout under each other's rollout (review P4.6 round 1).
lock="$HOME/deploy-state/production.lock"
mkdir -p "$HOME/deploy-state"
# The machine's samples (deploy/scripts/host-sample.py, the cron every minute): made here as deploy, before the stack comes up — the
# worker mounts it read-only (deploy/compose.yml), and Docker would make a missing one as root, which the script could not write into.
# One that is not deploy's stops no deploy (the page "Máy chủ" turns red without samples): said loudly, with what to run.
samples="$HOME/deploy-state/host-sample"
mkdir -p "$samples" 2>/dev/null || true
if [ ! -O "$samples" ] || [ ! -w "$samples" ]; then
  echo "WARNING: $samples is not deploy's own, or not writable: host-sample.py cannot leave its samples there (the page Máy chủ stays red)." >&2
  echo "WARNING: fix it once with: sudo chown $(id -un): $samples && chmod 755 $samples" >&2
fi
if [ "$(readlink -f /proc/self/fd/7 2>/dev/null)" != "$(readlink -f "$lock")" ]; then
  exec 7> "$lock"
fi
flock 7

# The commit, for its staging record. Images are tagged by content (tags.sh), not by it.
GIT_SHA="$(git rev-parse HEAD)"

# Only a commit that passed staging WITH the live client is deployed (deploy/scripts/stage.sh, through tools/vps.sh stage):
# the e2e suites ran on its very images, beside that very client, before production sees them (P4 entry condition 7,
# docs/THIET-KE-P4.md §4.10) — and only one whose CI passed (deploy/scripts/ci.sh, through tools/vps.sh test; review P5.6,
# C-4), unless production ran it among its last ten commits.
bash deploy/scripts/stage-gate.sh "$GIT_SHA"

# What production ran before this deploy: never pruned below (prune-images.sh) — the rollback an incident reaches for first.
before="$(mktemp)"
trap 'rm -f "$before"' EXIT
docker ps -a --format '{{.Image}}' | sort -u > "$before"

project=platform
# Which gamehost colour serves, and each colour's tag (gamehost.sh). Outside the checkout: a checkout never moves it.
state="$HOME/deploy-state/$project-gamehost.env"
compose=(docker compose -p "$project" -f deploy/compose.yml ${relay_files[@]+"${relay_files[@]}"} --env-file "$ENV_FILE")
source deploy/scripts/tags.sh "$project" "$state"
# Docker keeps a container's log only as long as the container: every one the rollout recreates or removes — the api, the worker, the
# admin, the migrator, a game host colour, one it makes and removes — leaves what it wrote, to its last line, in the archive first
# (deploy/scripts/platform-logs.py; docs/VAN-HANH.md "Log qua deploy"). The rollout runs whatever becomes of that, and its exit code is
# the deploy's.
python3 -B deploy/scripts/platform-logs.py keep "$project" -- bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}"

# Old images go, except what a container uses, what production ran before, and what the PASS records of production's last
# commits name: a rollback runs exactly what staging tested, and the gate refuses one whose images are gone (review P4.6
# round 3 — "an image pruned since is built again from it" stopped being true once the records named their images).
bash deploy/scripts/prune-images.sh "$before" || echo "warning: pruning old images failed" >&2

docker ps -a --filter "label=com.docker.compose.project=$project" --format 'table {{.Names}}\t{{.Image}}\t{{.Status}}'
