#!/usr/bin/env bash
# A portal's stack (deploy/compose.portal.yml; docs/cong/KE-HOACH-HITCLUB-GO88.md step 1.2; docs/HUONG-DAN-DEPLOY.md "Stack cổng"): made,
# brought to this checkout, or shown. Runs on the VPS as `deploy`, in the portal's own checkout ($HOME/portals/<portal>/repo), from
# tools/vps.sh portal <portal> init|deploy|ps.
#   init    the portal's directory ($HOME/portals/<portal>): its .env — the portal, its game site's host, its client store, and secrets made
#           here for this stack alone (mode 600, never printed) — and its client store (objects/, releases/, manifests/, incoming/ for
#           tools/client_release.py --portal), with a placeholder page as its release until the first. Makes only what is missing: an
#           existing .env is never rewritten.
#   deploy  the stack to this checkout, as production's deploy.sh brings Sunwin's (deploy/scripts/rollout.sh): what Compose renders is
#           checked first, with Sunwin's side of platform-edge (deploy/scripts/portal-guard.py), then the images, the migrator alone, the
#           services, the gamehost's colours, the revision and the games (game-probe.sh).
#   ps      its containers and its gamehost colour.
# Never Sunwin's stack: the names sunwin and platform, Sunwin's .env, Sunwin's deploy checkout are refused before anything is touched; and
# no staging gate: a portal is the owner's sandbox, tested by the owner on its site (owner, 12/12).
# Usage: portal.sh init|deploy|ps <portal>
set -euo pipefail
cd "$(dirname "$0")/../.."

usage() {
  echo "usage: portal.sh init|deploy|ps <portal>" >&2
  exit 2
}
refuse() {
  echo "portal.sh: refused: $*. Nothing was changed." >&2
  exit 1
}
[ $# -eq 2 ] || usage
action="$1"
portal="$2"
case "$action" in init | deploy | ps) ;; *) usage ;; esac

# Lowercase letters and digits: the portal's Compose project, its directory, its door's alias on platform-edge, its colour state. Never
# sunwin — production's portal, deploy.sh's — nor platform, production's Compose project.
if ! [[ "$portal" =~ ^[a-z][a-z0-9]{1,31}$ ]] || [ "$portal" = sunwin ] || [ "$portal" = platform ]; then
  refuse "'$portal' is not a portal's name (lowercase letters and digits, 2 to 32; never sunwin, never platform)"
fi
# Sunwin's deploy checkout moves with each of Sunwin's deploys, and the door mounts its Caddyfile from the checkout it was brought up from.
if [ "$(pwd -P)" = /opt/platform ]; then
  refuse "this is Sunwin's deploy checkout (/opt/platform): a portal runs from its own ($HOME/portals/$portal/repo, tools/vps.sh portal)"
fi

dir="$HOME/portals/$portal"
env_file="$dir/.env"
client="$dir/client"
project="$portal"
state="$HOME/deploy-state/$project-gamehost.env"
# The portal's game site is <portal>.<Sunwin's host>, as Sunwin's Caddyfile routes it (its portals' sites).
sunwin_host="$(sed -n 's/^ *PLATFORM_SITE_HOST: *"\([a-z0-9.-]*\)" *$/\1/p' deploy/compose.yml)"
if [ -z "$sunwin_host" ] || [ "$(printf '%s\n' "$sunwin_host" | wc -l)" -ne 1 ]; then
  refuse "deploy/compose.yml names no single PLATFORM_SITE_HOST"
fi
site_host="$portal.$sunwin_host"

# One run of a portal at a time: tools/vps.sh takes this lock before the checkout moves and hands it over on fd 8.
lock="$HOME/portals/.lock-$portal"
mkdir -p "$HOME/portals" "$HOME/deploy-state"
if [ "$(readlink -f /proc/self/fd/8 2> /dev/null)" != "$(readlink -f "$lock")" ]; then
  exec 8> "$lock"
  flock -n 8 || {
    echo "waiting for portal $portal's lock (another run of it is in progress)" >&2
    flock 8
  }
fi

if [ "$action" = ps ]; then
  bash deploy/scripts/gamehost.sh status "$project" "$state"
  docker ps -a --filter "label=com.docker.compose.project=$project" --format 'table {{.Names}}\t{{.Image}}\t{{.Status}}'
  exit 0
fi

if [ "$action" = init ]; then
  (
    umask 077
    mkdir -p "$dir"
    if [ -e "$env_file" ]; then
      echo "portal.sh: $env_file exists: kept as it is"
    else
      # Hex: Compose reads $ in a .env as the start of a variable (a bcrypt hash once lost its tail so). Each made apart, and checked: a
      # failure inside $(…) given straight to echo would be lost, and the .env written with an empty password.
      secrets=()
      for _ in 1 2 3 4; do
        secret="$(openssl rand -hex 32)"
        [[ "$secret" =~ ^[0-9a-f]{64}$ ]] || refuse "openssl made no secret"
        secrets+=("$secret")
      done
      written="$(mktemp "$dir/.env.XXXXXX")"
      {
        echo "# Portal $portal's stack (deploy/compose.portal.yml), written by deploy/scripts/portal.sh init: mode 600, never printed, never in the repo."
        echo "PLATFORM_PORTAL=$portal"
        echo "PORTAL_SITE_HOST=$site_host"
        echo "PORTAL_CLIENT_DIR=$client"
        echo "POSTGRES_PASSWORD=${secrets[0]}"
        echo "PLATFORM_APP_PASSWORD=${secrets[1]}"
        echo "PLATFORM_BACKOFFICE_PASSWORD=${secrets[2]}"
        echo "ADMIN_TOTP_KEY=${secrets[3]}"
      } > "$written"
      mv "$written" "$env_file"
      echo "portal.sh: wrote $env_file (mode 600; its secrets were made here and are not printed)"
    fi
  )
  # The client store's own directories, as tools/client_release.py --portal publishes into them (Sunwin's are made by
  # client-store-init.sh): made when missing, so an init run again completes a store an earlier init made.
  for part in objects releases manifests incoming; do
    if [ ! -d "$client/$part" ]; then
      (umask 022 && mkdir -p "$client/$part")
      echo "portal.sh: made the client store's $part/"
    fi
  done
  if [ ! -e "$client/current" ]; then
    (
      umask 022
      mkdir -p "$client/releases/placeholder"
      printf '<!doctype html>\n<meta charset="utf-8">\n<title>%s</title>\n<p>%s: stack của cổng đã chạy; client chưa phát hành.</p>\n' \
        "$portal" "$portal" > "$client/releases/placeholder/index.html"
      ln -s releases/placeholder "$client/current"
    )
    echo "portal.sh: made the client store $client, its release a placeholder page"
  fi
  echo "portal.sh: portal $portal is ready to deploy (tools/vps.sh portal $portal deploy)"
  exit 0
fi

# deploy: the portal's own .env, never Sunwin's.
[ -f "$env_file" ] || refuse "$env_file does not exist (tools/vps.sh portal $portal init makes it)"
[ "$(readlink -f "$env_file")" != /opt/platform-env/.env ] || refuse "$env_file is Sunwin's .env"
[ -O "$env_file" ] && [ "$(stat -c %a "$env_file")" = 600 ] || refuse "$env_file is not $(id -un)'s alone (mode 600)"
for line in "PLATFORM_PORTAL=$portal" "PORTAL_SITE_HOST=$site_host" "PORTAL_CLIENT_DIR=$client"; do
  grep -qxF "$line" "$env_file" || refuse "$env_file is not portal $portal's: no line $line"
done
[ -d "$client" ] || refuse "there is no client store $client (portal.sh init makes it)"

# A receiver of Sunwin's live rounds when its .env names the source (step 1.4): the relay's override over the portal's stack.
relay="$(bash deploy/scripts/relay-role.sh --portal "$portal" "$env_file" "${PLATFORM_LIVE_MONITOR_DIR:-/opt/live-monitor}")"
read -r -a relay_files <<< "$relay"

# The door joins platform-edge, which the machine's edge stack makes: never made here — Compose would then refuse it to the edge.
docker network inspect platform-edge > /dev/null 2>&1 \
  || refuse "the network platform-edge does not exist: the machine's edge Caddy makes it (its own stack, /opt/edge), and the portal's door joins it — the edge comes first"

compose=(docker compose -p "$project" -f deploy/compose.yml -f deploy/compose.portal.yml ${relay_files[@]+"${relay_files[@]}"} --env-file "$env_file")
source deploy/scripts/tags.sh "$project" "$state"

# What Compose will run, both colours included, held to what a portal's stack must be — before anything is built or started. The file
# holds the stack's passwords: the deploy user's alone, removed on exit, never printed. Beside it, Sunwin's stack as this checkout declares
# it, for the other side of platform-edge (its caddy alone there): nothing interpolated, so Sunwin's .env is never read.
rendered="$(mktemp)"
sunwin_rendered="$(mktemp)"
trap 'rm -f "$rendered" "$sunwin_rendered"' EXIT
"${compose[@]}" --profile blue --profile green config --format json > "$rendered"
docker compose -f deploy/compose.yml --profile blue --profile green config --no-interpolate --format json > "$sunwin_rendered"
python3 -B deploy/scripts/portal-guard.py "$rendered" "$sunwin_rendered" "$portal" "$site_host"

# The machine's samples, which the worker mounts read-only (deploy.sh makes it for production's): made as deploy, never by Docker as root.
mkdir -p "$HOME/deploy-state/host-sample" 2> /dev/null || true
python3 -B deploy/scripts/platform-logs.py keep "$project" -- bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}"

docker ps -a --filter "label=com.docker.compose.project=$project" --format 'table {{.Names}}\t{{.Image}}\t{{.Status}}'
