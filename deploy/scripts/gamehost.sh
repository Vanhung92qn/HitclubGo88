#!/usr/bin/env bash
# Blue/green for the gamehost (docs/THIET-KE-P4.md §4.7.2). Runs on the VPS as `deploy`, from rollout.sh (deploy.sh,
# stage.sh), from tags.sh (env), and from load.sh for the staging switch of V9.
#
#   bash deploy/scripts/gamehost.sh deploy <project> <state-file> <tag> -- <compose command…>
#       Serve <tag>. Unchanged — the serving colour runs, as Compose would make it now, image tag and configuration
#       alike — nothing happens (V10). Otherwise the idle colour starts with <tag>, is healthy, runs <tag>; only then
#       does the serving colour get SIGTERM — its drain (SocketDrain) closes its sockets with 1012 within 10 s, and the
#       clients reconnect to the new colour. A failure before that removes the new colour and leaves the serving one
#       untouched.
#       With the card tables (each colour holding a table-server slot: Tables__Slot), the serving colour is stopped only
#       once its slot has retired — its rounds played out (docs/THIET-KE-P6.md §4.4; the steps are written where the
#       tables' part of this script begins).
#   bash deploy/scripts/gamehost.sh switch <project> <state-file> -- <compose command…>
#       The same, to the idle colour with the serving colour's own tag: a restart without a dropped socket (V9).
#       GAMEHOST_BEFORE_DRAIN=<command>, set by load.sh alone: run once the new colour serves, before the old one is
#       told to stop — a load run's switch waits there for the moment of the game it aims at. A deploy never runs it.
#   bash deploy/scripts/gamehost.sh status <project> <state-file>
#   bash deploy/scripts/gamehost.sh env <project> <state-file>
#       GAMEHOST_ACTIVE (blue, green or none), GAMEHOST_BLUE_TAG and GAMEHOST_GREEN_TAG (empty for a colour that never
#       ran), one assignment per line, to eval.
#
# <project> is the Compose project (platform, platform-staging): containers are <project>-gamehost-<colour>-1.
# <compose command…> is the stack's own (docker compose -p … -f … --env-file …); --profile is added here.
# The state file (KEY=value lines, written whole) says which colour serves and each colour's tag: no compose command
# run by hand can tell, and one that starts the wrong colour recreates it under its sockets (risk P4-R7).
# A drained colour is stopped, not removed: its logs stay readable until that colour next starts.
# The first run of a stack whose gamehost still is the single service of before (container <project>-gamehost-1) starts
# blue, then stops that container the same way — SIGTERM, 90 s — and removes it.
set -euo pipefail

usage() {
  echo "usage: gamehost.sh deploy <project> <state-file> <tag> -- <compose…> | switch <project> <state-file> -- <compose…>" \
       "| status <project> <state-file> | env <project> <state-file>" >&2
  exit 2
}

[ $# -ge 3 ] || usage
action="$1"
project="$2"
state="$3"
shift 3
[[ "$project" =~ ^[a-z0-9][a-z0-9_-]*$ ]] || usage
tag=""
if [ "$action" = deploy ]; then
  [ $# -ge 1 ] || usage
  tag="$1"
  shift
  [[ "$tag" =~ ^[0-9a-f]{40}$ ]] || { echo "gamehost.sh: tag must be a commit hash, not '$tag'" >&2; exit 2; }
fi
case "$action" in
  deploy | switch)
    [ "${1:-}" = "--" ] || usage
    shift
    [ $# -ge 1 ] || usage
    compose=("$@")
    ;;
  status | env) [ $# -eq 0 ] || usage ;;
  *) usage ;;
esac

# Production's Compose project (deploy.sh, switch.sh). GAMEHOST_BEFORE_DRAIN is a load run's, on staging: a command taken
# from the environment never runs between the two halves of production's switch — refused here, before anything is touched.
PRODUCTION_PROJECT=platform
if [ "$action" = switch ] && [ -n "${GAMEHOST_BEFORE_DRAIN:-}" ] && [ "$project" = "$PRODUCTION_PROJECT" ]; then
  echo "gamehost.sh: GAMEHOST_BEFORE_DRAIN is a load run's, on staging: refused for $project" >&2
  exit 2
fi

ACTIVE=none
BLUE_TAG=""
GREEN_TAG=""
read_state() {
  [ -f "$state" ] || return 0
  local key value
  while IFS='=' read -r key value; do
    case "$key" in
      ACTIVE) [[ "$value" =~ ^(blue|green)$ ]] && ACTIVE="$value" ;;
      BLUE_TAG) [[ "$value" =~ ^[0-9a-f]{40}$ ]] && BLUE_TAG="$value" ;;
      GREEN_TAG) [[ "$value" =~ ^[0-9a-f]{40}$ ]] && GREEN_TAG="$value" ;;
    esac
  done < "$state"
  if [ "$ACTIVE" = none ]; then
    echo "gamehost.sh: $state names no serving colour: refusing to guess" >&2
    exit 1
  fi
}
write_state() { # $1 = serving colour
  printf 'ACTIVE=%s\nBLUE_TAG=%s\nGREEN_TAG=%s\n' "$1" "$BLUE_TAG" "$GREEN_TAG" > "$state.tmp"
  mv "$state.tmp" "$state"
}
other() { [ "$1" = blue ] && echo green || echo blue; }

# One colour operation at a time on a stack (a deploy, the switch of a load run); readers wait for it to end.
mkdir -p "$(dirname "$state")"
exec 8> "$state.lock"
flock 8

read_state
case "$action" in
  status)
    echo "serving: $ACTIVE (blue ${BLUE_TAG:-none}, green ${GREEN_TAG:-none})"
    exit 0
    ;;
  env)
    printf 'GAMEHOST_ACTIVE=%s\nGAMEHOST_BLUE_TAG=%s\nGAMEHOST_GREEN_TAG=%s\n' "$ACTIVE" "$BLUE_TAG" "$GREEN_TAG"
    exit 0
    ;;
esac

container_of() { echo "$project-gamehost-$1-1"; }
revision_of() { docker inspect -f '{{index .Config.Labels "org.opencontainers.image.revision"}}' "$1" 2>/dev/null || echo missing; }
running() { [ "$(docker inspect -f '{{.State.Running}}' "$1" 2>/dev/null)" = true ]; }

if [ "$action" = switch ]; then
  [ "$ACTIVE" != none ] || { echo "gamehost.sh: nothing serves yet: deploy first" >&2; exit 1; }
  if [ "$ACTIVE" = blue ]; then tag="$BLUE_TAG"; else tag="$GREEN_TAG"; fi
fi

# Compose renders the whole file, both colours included: both tags must be set — each colour's own, a colour that never
# ran given the one being deployed.
export_tags() {
  export GAMEHOST_BLUE_TAG="${BLUE_TAG:-$tag}" GAMEHOST_GREEN_TAG="${GREEN_TAG:-$tag}"
}
export_tags

# Starts colour $1 with the tag, waits until healthy and checks what runs; on failure removes it and exits.
start_colour() {
  local colour="$1"
  if [ "$colour" = blue ]; then BLUE_TAG="$tag"; else GREEN_TAG="$tag"; fi
  export_tags
  echo "gamehost: starting $colour at $tag"
  # --no-deps: the rest of the stack is the caller's (rollout.sh brought it up); the migrator is not run again.
  if ! "${compose[@]}" --profile "$colour" up -d --no-build --no-deps --wait "gamehost-$colour" \
     || ! running "$(container_of "$colour")" || [ "$(revision_of "$(container_of "$colour")")" != "$tag" ]; then
    echo "gamehost: $colour did not come up at $tag: removed; what served is untouched" >&2
    "${compose[@]}" --profile "$colour" rm -sf "gamehost-$colour" >/dev/null 2>&1 || true
    exit 1
  fi
}

# SIGTERM, then 90 s (stop_grace_period) before Docker kills it: the drain closes its sockets with 1012 within 10 s.
drain() { # $1 = container
  if ! running "$1"; then
    echo "gamehost: $1 is not running"
    return 0
  fi
  echo "gamehost: draining $1 (SIGTERM; its sockets close with 1012 within 10 s)"
  docker stop -t 90 "$1" >/dev/null
}

# ---- The card tables (docs/THIET-KE-P6.md §4.4) -------------------------------------------------------------------------
# A colour that holds a table-server slot (Tables__Slot, one slot a colour: blue 1, green 2) has rounds in its memory: it
# is never stopped under them. The deploy reads every decision from the DATABASE (the worker's tables-list), never from the
# state file, so that a run killed anywhere goes on from there when run again — the serving colour included: the one
# whose slot serves, whatever the state file says;
#   0. a slot found RETIRING is the switch of a run that died: that colour is waited for and stopped first;
#   1. the idle colour starts only if its slot is STOPPED (never a colour that still serves or retires), and is waited
#      for until healthy and its slot READY — held, swept and beating;
#   2. `worker tables-switch`: the new slot serves, the old one retires with GAMEHOST_TABLES_LIMIT_SECONDS (600) before
#      the rounds it still runs are voided and refunded. Whatever it answers, a colour whose slot the database says
#      serves is never removed (an answer lost after the switch was applied);
#   3. the old slot is waited for until it says STOPPED (its rounds played out, its tables closed, its rows written) —
#      by the slot's own retire_by and 30 s at the most, then it is drained all the same (its drain voids and refunds
#      what is left). A retiring slot whose colour is not running has nobody to end it: that colour is started — its
#      start claims the slot, sweeps what the earlier epoch left and says the slot has stopped. A slot that serves again
#      (switched back to) is not drained: its colour serves, and the run ends there;
#   4. the old colour is drained as before.
# GAMEHOST_RETIRE_NOW=<n> retires at once (a limit of 0: the rounds in progress are voided and refunded now) — only when n
# is exactly the number of rounds the serving slot plays as this run reads it: whoever asks says what it costs.
worker="$project-worker-1"
limit_seconds="${GAMEHOST_TABLES_LIMIT_SECONDS:-600}"
ready_seconds="${GAMEHOST_TABLES_READY_SECONDS:-120}"
[[ "$limit_seconds" =~ ^[0-9]+$ ]] || { echo "gamehost.sh: GAMEHOST_TABLES_LIMIT_SECONDS must be a number of seconds" >&2; exit 2; }

slot_of() { # $1 = colour: the table-server slot Compose gives it (Tables__Slot), or nothing
  { "${compose[@]}" --profile "$1" config "gamehost-$1" 2>/dev/null || true; } | sed -n 's/^ *Tables__Slot: *"\{0,1\}\([1-9]\)"\{0,1\} *$/\1/p' | head -n 1
}
slots_line=""
read_slots() { # the worker's tables-list, one JSON line; false when it could not tell
  slots_line="$(docker exec "$worker" dotnet Platform.Worker.dll tables-list 2>/dev/null)"
}
# Its fields (Platform.Infrastructure/Tables/SlotCommands.cs): state is "stopped", "serving" or "retiring"; ready is held,
# swept and beating — what tables-switch judges a target by.
field() { # $1 = slot, $2 = field (state, ready, rounds_playing) of the last read: its value, or nothing
  python3 -c 'import json, sys
row = [s for s in json.loads(sys.argv[1]).get("slots", []) if s.get("slot") == int(sys.argv[2])]
value = row[0].get(sys.argv[3], "") if row else ""
print(str(value).lower() if isinstance(value, bool) else value)' "$slots_line" "$1" "$2" 2>/dev/null || true
}
state_of() { read_slots && field "$1" state; }
slot_for() { [ "$1" = blue ] && echo "$blue_slot" || echo "$green_slot"; }

blue_slot="$(slot_of blue)"
green_slot="$(slot_of green)"
tables=0
if [ -n "$blue_slot$green_slot" ]; then
  if [ -z "$blue_slot" ] || [ -z "$green_slot" ] || [ "$blue_slot" = "$green_slot" ]; then
    echo "gamehost.sh: the card tables take one slot a colour (blue '${blue_slot}', green '${green_slot}'): refused" >&2
    exit 1
  fi
  tables=1
fi

# Seconds from now to the instant $1 (a retire_by of tables-list), 0 once it has passed; nothing when it cannot be read.
seconds_until() {
  python3 -c 'import sys
from datetime import datetime, timezone
left = datetime.fromisoformat(sys.argv[1].replace("Z", "+00:00")) - datetime.now(timezone.utc)
print(max(0, int(left.total_seconds()) + 1))' "$1" 2>/dev/null || true
}

# The colour of the slot that retires is stopped only once that slot says it has stopped: its rounds played out — by the
# slot's own retire_by and 30 s at the most (the limit of the run that switched, not this run's).
# A slot that serves again — switched back to while it retired — is not drained: its colour serves, and the run ends.
# A slot that retires with its colour not running (it died, or was drained past its time) has nobody to end it: its
# rounds would stay held and every later deploy be refused. That colour is started, once — its start claims the slot,
# sweeps what the earlier epoch left (voiding and refunding the rounds still playing) and says the slot has stopped.
finish_retiring() { # $1 = colour, $2 = its slot
  local colour="$1" slot="$2" container within="" waited=0 started=0 seen
  container="$(container_of "$colour")"
  while :; do
    read_slots || slots_line=""
    seen="$(field "$slot" state)"
    case "$seen" in
      stopped)
        drain "$container"
        return 0
        ;;
      serving)
        echo "gamehost: slot $slot serves again (switched back to while it retired): $colour is not drained, and serves; run again to deploy" >&2
        ACTIVE="$colour"
        write_state "$colour"
        exit 1
        ;;
    esac
    if [ -z "$within" ] && [ "$seen" = retiring ]; then
      within="$(seconds_until "$(field "$slot" retire_by)")"
      [ -z "$within" ] || within=$((waited + within + 30))
    fi
    if [ "$seen" = retiring ] && [ "$started" -eq 0 ] && ! running "$container"; then
      echo "gamehost: $colour (slot $slot) is not running: started, to sweep it"
      start_colour "$colour"
      started=1
      within=$((waited + ready_seconds))
    elif [ "$waited" -ge "${within:-$((limit_seconds + 30))}" ]; then
      if running "$container"; then
        echo "gamehost: slot $slot is '${seen:-unknown}' past its retire_by and 30 s: $colour is drained all the same (its drain voids and refunds what is left)" >&2
        drain "$container"
      fi
      # Drained while it still retires: the next look starts it, to sweep — once.
      if [ "$seen" != retiring ] || [ "$started" -eq 1 ]; then
        echo "gamehost: slot $slot is '${seen:-unknown}', not stopped: left so (a run that finds it retiring starts $colour to sweep it)" >&2
        return 0
      fi
    elif [ $((waited % 30)) -eq 0 ]; then
      echo "gamehost: slot $slot is '${seen:-unknown}', waiting for it to stop ($(field "$slot" rounds_playing) round(s) playing)"
    fi
    sleep 2
    waited=$((waited + 2))
  done
}

# The idle colour, started: holding its slot and swept — what the switch refuses to make serve otherwise.
wait_ready() { # $1 = colour, $2 = its slot
  local waited=0
  while :; do
    if read_slots && [ "$(field "$2" ready)" = true ]; then
      return 0
    fi
    if [ "$waited" -ge "$ready_seconds" ]; then
      echo "gamehost: $1 never held slot $2 swept within ${ready_seconds} s: removed; what served is untouched" >&2
      "${compose[@]}" --profile "$1" rm -sf "gamehost-$1" >/dev/null 2>&1 || true
      exit 1
    fi
    sleep 2
    waited=$((waited + 2))
  done
}

# The worker's tables-switch: 0 done, 3 refused (nothing changed), 4 cannot tell (asked again: it is idempotent). Whatever it
# answers, the DATABASE decides: a switch whose answer was lost may have been applied — a colour whose slot serves is
# never removed, nor one whose slot cannot be read.
switch_to() { # $1 = colour that serves from now, $2 = its slot
  local limit="$limit_seconds" code attempt
  if [ -n "${GAMEHOST_RETIRE_NOW:-}" ]; then
    local playing="unknown" serving_slot
    serving_slot="$(slot_for "$(other "$1")")"
    read_slots && playing="$(field "$serving_slot" rounds_playing)"
    if [ "$GAMEHOST_RETIRE_NOW" != "$playing" ]; then
      echo "gamehost.sh: GAMEHOST_RETIRE_NOW=$GAMEHOST_RETIRE_NOW, and slot $serving_slot plays ${playing} round(s): set it to exactly that number to void and refund them now" >&2
      "${compose[@]}" --profile "$1" rm -sf "gamehost-$1" >/dev/null 2>&1 || true
      exit 1
    fi
    limit=0
  fi
  for attempt in 1 2 3 4 5; do
    code=0
    docker exec "$worker" dotnet Platform.Worker.dll tables-switch --to "$2" --limit "$limit" --by gamehost.sh || code=$?
    [ "$code" -ne 0 ] || return 0
    read_slots || slots_line=""
    if [ "$(field "$2" state)" = serving ]; then
      echo "gamehost: tables-switch --to $2 answered $code, and slot $2 serves: the switch was applied"
      return 0
    fi
    [ "$code" -eq 4 ] || break
    sleep 2
  done
  if [ -z "$(field "$2" state)" ]; then
    echo "gamehost: tables-switch --to $2 answered $code, and the slots cannot be read: $1 is left as it is (its slot may serve); run again" >&2
    exit 1
  fi
  echo "gamehost: tables-switch --to $2 answered $code: $1 removed; what served is untouched" >&2
  "${compose[@]}" --profile "$1" rm -sf "gamehost-$1" >/dev/null 2>&1 || true
  exit 1
}

if [ "$tables" -eq 1 ]; then
  # The serving colour is the one whose slot serves: a run killed after its switch, before its record, left the state file
  # behind. That colour's tag is what its container runs.
  read_slots || slots_line=""
  slots_at_start="$slots_line"
  serving_colours=""
  for colour in blue green; do
    [ "$(field "$(slot_for "$colour")" state)" != serving ] || serving_colours="$serving_colours $colour"
  done
  colour="${serving_colours# }"
  if [[ "$colour" =~ ^(blue|green)$ ]] && [ "$colour" != "$ACTIVE" ]; then
    echo "gamehost: slot $(slot_for "$colour") serves: $colour is the serving colour (the state file said $ACTIVE)"
    ACTIVE="$colour"
    at="$(revision_of "$(container_of "$colour")")"
    if [[ "$at" =~ ^[0-9a-f]{40}$ ]]; then
      if [ "$colour" = blue ]; then BLUE_TAG="$at"; else GREEN_TAG="$at"; fi
    fi
    if [ "$action" = switch ]; then
      if [ "$ACTIVE" = blue ]; then tag="$BLUE_TAG"; else tag="$GREEN_TAG"; fi
      [ -n "$tag" ] || { echo "gamehost.sh: $ACTIVE serves and its tag is not known: deploy first" >&2; exit 1; }
    fi
    export_tags
    write_state "$ACTIVE"
  fi

  # 0. The switch of a run that died: its retiring colour is finished first — and the other one serves.
  for colour in blue green; do
    slots_line="$slots_at_start"
    if [ "$(field "$(slot_for "$colour")" state)" = retiring ]; then
      echo "gamehost: slot $(slot_for "$colour") ($colour) still retires: a switch that was not finished — finished now"
      finish_retiring "$colour" "$(slot_for "$colour")"
      ACTIVE="$(other "$colour")"
      write_state "$ACTIVE"
    fi
  done
fi

if [ "$ACTIVE" = none ]; then
  start_colour blue
  if [ "$tables" -eq 1 ]; then
    wait_ready blue "$blue_slot"
    switch_to blue "$blue_slot"
  fi
  write_state blue
  # The single gamehost of before blue/green, if it still exists: drained the same way, then removed (Compose no
  # longer knows its service).
  legacy="$project-gamehost-1"
  if docker inspect "$legacy" >/dev/null 2>&1; then
    drain "$legacy"
    docker rm "$legacy" >/dev/null
  fi
  echo "gamehost: blue serves $tag"
  exit 0
fi

serving="$ACTIVE"
idle="$(other "$serving")"
if [ "$action" = deploy ]; then
  # The serving colour as Compose would make it now, the new tag in place: equal to what runs, running and healthy,
  # nothing to do. Not running (stopped by hand, failing) or not healthy, the deploy goes through the idle colour like a
  # change — verify-revision.sh wants it healthy, and left alone every deploy failed there with no way through but a
  # switch by hand (review P4.6 round 2).
  if [ "$serving" = blue ]; then want_blue="$tag"; want_green="${GREEN_TAG:-$tag}"; else want_blue="${BLUE_TAG:-$tag}"; want_green="$tag"; fi
  want="$(GAMEHOST_BLUE_TAG="$want_blue" GAMEHOST_GREEN_TAG="$want_green" "${compose[@]}" --profile "$serving" config --hash "gamehost-$serving" | awk '{print $2}')"
  have="$(docker inspect -f '{{index .Config.Labels "com.docker.compose.config-hash"}}' "$(container_of "$serving")" 2>/dev/null || echo none)"
  health="$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$(container_of "$serving")" 2>/dev/null || echo missing)"
  if [ -n "$want" ] && [ "$want" = "$have" ] && running "$(container_of "$serving")" && { [ "$health" = healthy ] || [ "$health" = none ]; }; then
    echo "gamehost: unchanged — $serving serves $tag"
    exit 0
  fi
fi

if [ "$tables" -eq 1 ]; then
  # 1. Never a colour whose slot still serves or retires: starting it again would void the very rounds being protected.
  idle_state="$(state_of "$(slot_for "$idle")")"
  if [ "$idle_state" != stopped ]; then
    echo "gamehost.sh: slot $(slot_for "$idle") of $idle is '${idle_state:-unknown}', not stopped: $idle is not started" >&2
    exit 1
  fi
fi

start_colour "$idle"
if [ "$tables" -eq 1 ]; then
  wait_ready "$idle" "$(slot_for "$idle")"
  # 2. The new slot serves, the old one retires: from here new seats are the new colour's.
  switch_to "$idle" "$(slot_for "$idle")"
fi
# The new colour serves from here (both run until the old one is stopped): recorded before the old one is touched.
write_state "$idle"
if [ "$action" = switch ] && [ -n "${GAMEHOST_BEFORE_DRAIN:-}" ]; then
  # A load run aims its switch at a moment of the game (load.sh --taixiu-phase): its command waits here, both colours
  # serving, and the old one is told to stop the instant it returns — whatever it returns: the new colour serves already.
  echo "gamehost: before draining $serving: $GAMEHOST_BEFORE_DRAIN"
  bash -c "$GAMEHOST_BEFORE_DRAIN" || echo "gamehost: that command failed; $serving is drained all the same" >&2
fi
if [ "$tables" -eq 1 ]; then
  # 3-4. The old colour plays its rounds out, then is drained.
  finish_retiring "$serving" "$(slot_for "$serving")"
else
  drain "$(container_of "$serving")"
fi
echo "gamehost: $idle serves $tag; $serving drained (stopped, kept for its logs)"
