#!/usr/bin/env bash
# deploy/scripts/maintenance.sh <project> [--dry-run] — the VPS's nightly maintenance (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 14;
# docs/VAN-HANH.md "Bảo trì định kỳ"). Run on the host, from the checkout, by the deploy user's cron at 21:00 UTC (04:00 VN):
#   1. takes the stack's lock without waiting: a deploy, rollback, switch or client change that holds it skips this night, said, exit 1;
#   2. measures what only the host sees — the disk Docker keeps its data on (df), and what Docker's images, containers, volumes and build
#      cache hold (docker system df) — each call bounded in time; what could not be measured is said so, never a 0. The build cache is
#      containerd's (/var/lib/containerd), on the same filesystem as DockerRootDir on this VPS: the page takes it off that disk's use;
#   3. removes the exited containers labelled platform.scratch=1 that ended more than 7 days ago, ten a night at the most, with their
#      anonymous volumes (docker rm -v; never -f) — a dry run names them — and NO other container (a stopped blue/green colour is kept to
#      read its logs), no image, no build cache (the owner keeps it, 2026-11-25). Labelled containers it could not list or read: said so
#      in the report ("containers" not measured), never "nothing was due";
#   4. hands what it saw, ONE JSON object on stdin, to the worker's host-report — the script never reaches the database and reads no
#      password: the worker writes the row as its runtime role (V512) — and prints the worker's answer, an alert a line on stderr.
# Exit 0 once the report is written, alerts or not (the admin's page "Bảo trì" shows them); 1 when the night is skipped or the report could
# not be written (the page turns red when no report is younger than 26 h).
set -uo pipefail

usage() {
  echo "usage: maintenance.sh <project> [--dry-run]   (project: platform | platform-staging)" >&2
  exit 1
}

[ $# -ge 1 ] && [ $# -le 2 ] || usage
project="$1"
dry_run=false
if [ $# -eq 2 ]; then
  [ "$2" = "--dry-run" ] || usage
  dry_run=true
fi
case "$project" in
  platform) lock="$HOME/deploy-state/production.lock" ;;
  platform-staging) lock="$HOME/staging/.lock" ;;
  *) usage ;;
esac

here="$(cd "$(dirname "$0")" && pwd)"
helper="$here/maintenance.py"
worker="$project-worker-1"
say() { echo "maintenance: $*"; }
first_line() { head -n 1 "$1" 2>/dev/null | tr -d '\r' | cut -c1-300; }

# 1. The lock a deploy, rollback, switch or client change of the stack holds (tools/vps.sh, deploy.sh): never waited for. A lock file that
# cannot be made is said as that, not as a lock someone holds.
if ! mkdir -p "$(dirname "$lock")" || ! touch "$lock"; then
  echo "maintenance: FAIL the lock file $lock cannot be made: the night is not run" >&2
  exit 1
fi
exec 7> "$lock"
if ! flock -n 7; then
  echo "maintenance: skipped: something holds $lock (a deploy, rollback, switch or client change); the next night runs again" >&2
  exit 1
fi

# A full disk is the night this matters most: no temporary directory is said as that, not as every step failing for its own reason.
if ! work="$(mktemp -d)" || [ -z "$work" ] || [ ! -d "$work" ]; then
  echo "maintenance: FAIL no temporary directory (is the disk full?): the night is not run" >&2
  exit 1
fi
trap 'rm -rf "$work"' EXIT
say "$(date -u +%FT%TZ) $project$([ "$dry_run" = true ] && echo ' — a dry run: nothing is removed')"

# 2. What only the host sees. A call that fails, or does not answer in time, leaves its group not measured.
disk=-
if root="$(timeout 30 docker info -f '{{.DockerRootDir}}' 2> "$work/info.err")" && [ -n "$root" ]; then
  if timeout 30 df -B1 --output=size,used,avail "$root" > "$work/df" 2> "$work/df.err"; then
    disk="$(python3 -B "$helper" disk "$work/df" 2> "$work/disk.err")" || disk=-
    [ "$disk" = - ] && say "the disk is not measured: $(first_line "$work/disk.err")"
  else
    say "the disk is not measured: df said $(first_line "$work/df.err")"
  fi
else
  say "the disk is not measured: docker info did not say where Docker keeps its data ($(first_line "$work/info.err"))"
fi

docker_sizes=-
if timeout 120 docker system df --format '{{json .}}' > "$work/system-df" 2> "$work/system-df.err"; then
  docker_sizes="$(python3 -B "$helper" docker "$work/system-df" 2> "$work/docker.err")" || docker_sizes=-
  [ "$docker_sizes" = - ] && say "docker is not measured: $(first_line "$work/docker.err")"
else
  say "docker is not measured: docker system df said $(first_line "$work/system-df.err")"
fi

# 3. The labelled one-off containers past their week: asked by label and status, then told again from each one's own inspect. Ten a night
# at the most: each removal is bounded, and the lock a deploy waits on is held while they go.
: > "$work/removed"
listed=true
most_a_night=10
if ids="$(timeout 30 docker ps -aq --filter label=platform.scratch=1 --filter status=exited 2> "$work/ps.err")"; then
  if [ -n "$ids" ]; then
    # shellcheck disable=SC2086 # the ids, a word each
    if timeout 30 docker inspect -f '{{.Id}}|{{.Name}}|{{.State.Status}}|{{index .Config.Labels "platform.scratch"}}|{{.State.FinishedAt}}' $ids \
        > "$work/finished" 2> "$work/inspect.err" \
      && python3 -B "$helper" due "$(date +%s)" "$work/finished" > "$work/due" 2> "$work/due.err"; then
      handled=0
      due="$(grep -c . "$work/due")"
      while read -r id name; do
        if [ "$handled" -ge "$most_a_night" ]; then
          say "$((due - handled)) more are due: the next night goes on"
          break
        fi
        handled=$((handled + 1))
        if [ "$dry_run" = true ]; then
          say "would remove $name (a dry run)"
          echo "$name" >> "$work/removed"
        elif timeout 60 docker rm -v "$id" > /dev/null 2> "$work/rm.err"; then
          say "removed $name"
          echo "$name" >> "$work/removed"
        else
          say "could not remove $name: $(first_line "$work/rm.err")"
        fi
      done < "$work/due"
    else
      listed=false
      say "the labelled containers could not be read: nothing removed ($(first_line "$work/inspect.err")$(first_line "$work/due.err"))"
    fi
  fi
else
  listed=false
  say "the labelled containers could not be listed: nothing removed ($(first_line "$work/ps.err"))"
fi

# 4. The report, written by the worker.
revision="$(timeout 10 git -C "$here/../.." rev-parse HEAD 2> /dev/null)" || revision=-
[ -n "$revision" ] || revision=-
if ! python3 -B "$helper" report "$dry_run" "$listed" "$disk" "$docker_sizes" "$work/removed" "$revision" > "$work/report.json" 2> "$work/report.err"; then
  echo "maintenance: FAIL the report could not be put together: $(first_line "$work/report.err")" >&2
  exit 1
fi
if ! timeout 120 docker exec -i "$worker" dotnet Platform.Worker.dll host-report < "$work/report.json" > "$work/answer" 2> "$work/answer.err"; then
  echo "maintenance: FAIL the worker did not write the report: $(first_line "$work/answer.err") — the page \"Bảo trì\" turns red when no report is younger than 26 h" >&2
  exit 1
fi
if ! python3 -B "$helper" answer "$work/answer"; then
  exit 1
fi
exit 0
