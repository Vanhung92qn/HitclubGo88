#!/usr/bin/env bash
# Which stack this server runs (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11, HUONG-DAN-DEPLOY/README.md §12). A relay's receiving server — its .env
# names its source, LIVE_RELAY_URL — runs deploy/compose.relay.yml over deploy/compose.yml; every other server runs the production stack
# alone. Prints the extra compose arguments: nothing, or "-f deploy/compose.relay.yml". deploy.sh and switch.sh call it before they change
# anything, so a colour switch of a receiver keeps the receiver's settings too.
#
# Refuses (exit 1) a .env naming a source on a machine that IS one — the live monitor's directory holds more than the empty seed directory
# every worker's mount leaves behind (its relogin, its seed, its scripts): one mistyped .env line must never turn the source, production,
# into a receiver whose worker no longer takes the operators' rounds. A directory it cannot read is refused too: it cannot tell.
#
# Usage: relay-role.sh <env file> [<live monitor directory>]   (default /opt/live-monitor)
set -euo pipefail

env_file="${1:?usage: relay-role.sh <env file> [<live monitor directory>]}"
monitor="${2:-/opt/live-monitor}"

if [ ! -r "$env_file" ]; then
  echo "relay-role: cannot read $env_file" >&2
  exit 1
fi

# A line that sets it, not a comment, not an empty value.
if ! grep -Eq '^[[:space:]]*LIVE_RELAY_URL=[^[:space:]#]' "$env_file"; then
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
