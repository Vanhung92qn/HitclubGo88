#!/usr/bin/env bash
# A colour switch by hand on production: the serving gamehost restarted onto its idle colour, same tag, without dropping a
# socket (docs/VAN-HANH.md). Run in the deploy checkout by tools/vps.sh switch, piped over ssh under production's lock
# (fd 7; taken here when not handed over): run by hand during a deploy, it started a colour from the files of a checkout
# the deploy was moving (review P4.6 round 2). And only while that checkout is at the commit production's record names —
# the colour is built from the checkout's files, which a deploy that did not go through has moved to a commit production
# does not run.
set -euo pipefail

ENV_FILE="${PLATFORM_ENV_FILE:-/opt/platform-env/.env}"
if [ ! -f "$ENV_FILE" ]; then
  echo "missing $ENV_FILE (see deploy/.env.example)" >&2
  exit 1
fi

# A relay's receiving server runs its override over the stack (deploy/scripts/relay-role.sh, HUONG-DAN-DEPLOY/README.md §12); a .env that
# names a relay source on the source itself — production — is refused here, before anything changes.
relay="$(bash deploy/scripts/relay-role.sh "$ENV_FILE" "${PLATFORM_LIVE_MONITOR_DIR:-/opt/live-monitor}")"
read -r -a relay_files <<< "$relay"

lock="$HOME/deploy-state/production.lock"
mkdir -p "$HOME/deploy-state"
if [ "$(readlink -f /proc/self/fd/7 2>/dev/null)" != "$(readlink -f "$lock")" ]; then
  exec 7> "$lock"
fi
flock 7

recorded="$(cat "$HOME/deploy-state/production.commit" 2>/dev/null || true)"
head="$(git rev-parse HEAD)"
if [ "$recorded" != "$head" ]; then
  echo "switch: production's record says '${recorded:-nothing}', the deploy checkout is at $head: deploy or roll back first" >&2
  exit 1
fi

project=platform
state="$HOME/deploy-state/$project-gamehost.env"
source deploy/scripts/tags.sh "$project" "$state"
# The colour started anew takes its old container's log with it, and one that never comes up is removed: both kept first
# (deploy/scripts/platform-logs.py, as deploy.sh keeps its rollout's). The switch runs whatever becomes of that.
python3 -B deploy/scripts/platform-logs.py keep "$project" -- \
  bash deploy/scripts/gamehost.sh switch "$project" "$state" -- docker compose -p "$project" -f deploy/compose.yml ${relay_files[@]+"${relay_files[@]}"} --env-file "$ENV_FILE"
