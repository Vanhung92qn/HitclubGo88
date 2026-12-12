#!/usr/bin/env bash
# Which stack this server runs (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11, docs/HUONG-DAN-DEPLOY.md §12). A relay's receiving server — its .env
# names its source, LIVE_RELAY_URL — runs deploy/compose.relay.yml over deploy/compose.yml; every other server runs the production stack
# alone. Prints the extra compose arguments: nothing, or "-f deploy/compose.relay.yml". deploy.sh and switch.sh call it before they change
# anything, so a colour switch of a receiver keeps the receiver's settings too.
#
# Refuses (exit 1) a .env naming a source on a machine that IS one — the live monitor's directory holds more than the empty seed directory
# every worker's mount leaves behind (its relogin, its seed, its scripts): one mistyped .env line must never turn the source, production,
# into a receiver whose worker no longer takes the operators' rounds. A directory it cannot read is refused too: it cannot tell.
#
# A portal's stack (--portal <name>, from deploy/scripts/portal.sh; docs/cong/KE-HOACH-HITCLUB-GO88.md step 1.2) is a receiver BY DESIGN, on the
# source machine itself: its own .env, its own Docker project, deploy/compose.portal.yml turning every operator switch off by name — it never
# holds an operator's account, so it can never take one from the source. Its .env must name that same portal (PLATFORM_PORTAL=<name>, which
# production's .env never sets) and the name is never sunwin: production's stack never comes here, and keeps the refusal above — deploy.sh
# and switch.sh never pass --portal.
#
# Usage: relay-role.sh [--portal <name>] <env file> [<live monitor directory>]   (default /opt/live-monitor)
set -euo pipefail

portal=""
if [ "${1:-}" = --portal ]; then
  portal="${2:-}"
  shift 2 || true
  if ! [[ "$portal" =~ ^[a-z][a-z0-9]{1,31}$ ]] || [ "$portal" = sunwin ]; then
    echo "relay-role: refused: --portal '$portal' is not a portal's stack (lowercase letters and digits, 2-32, never sunwin). Nothing was changed." >&2
    exit 1
  fi
fi

env_file="${1:?usage: relay-role.sh [--portal <name>] <env file> [<live monitor directory>]}"
monitor="${2:-/opt/live-monitor}"

if [ ! -r "$env_file" ]; then
  echo "relay-role: cannot read $env_file" >&2
  exit 1
fi

if [ -n "$portal" ] && ! grep -Eq "^PLATFORM_PORTAL=${portal}[[:space:]]*\$" "$env_file"; then
  echo "relay-role: refused: $env_file is not portal $portal's (no line PLATFORM_PORTAL=$portal). Nothing was changed." >&2
  exit 1
fi

# A line that sets it, not a comment, not an empty value.
if ! grep -Eq '^[[:space:]]*LIVE_RELAY_URL=[^[:space:]#]' "$env_file"; then
  exit 0
fi

if [ -n "$portal" ]; then
  echo "-f deploy/compose.relay.yml"
  exit 0
fi

refuse() {
  echo "relay-role: refused: $env_file names a relay source (LIVE_RELAY_URL), but $1 — this machine is a source. Remove LIVE_RELAY_URL from $env_file, or run the receiver elsewhere. Nothing was changed." >&2
  exit 1
}

if [ -e "$monitor" ] || [ -L "$monitor" ]; then
  [ -d "$monitor" ] && [ -r "$monitor" ] && [ -x "$monitor" ] || refuse "$monitor cannot be read"
  other="$(find "$monitor" -mindepth 1 -maxdepth 1 ! -name seed -print -quit)" || refuse "$monitor cannot be read"
  [ -z "$other" ] || refuse "the live monitor runs here ($other)"
  if [ -e "$monitor/seed" ] || [ -L "$monitor/seed" ]; then
    [ -d "$monitor/seed" ] && [ ! -L "$monitor/seed" ] && [ -r "$monitor/seed" ] && [ -x "$monitor/seed" ] || refuse "$monitor/seed cannot be read"
    seed="$(find "$monitor/seed" -mindepth 1 -print -quit)" || refuse "$monitor/seed cannot be read"
    [ -z "$seed" ] || refuse "the live monitor's seed is here ($seed)"
  fi
fi

echo "-f deploy/compose.relay.yml"
