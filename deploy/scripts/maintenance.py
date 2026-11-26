#!/usr/bin/env python3
"""The helper of deploy/scripts/maintenance.sh (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 14): what the script would say carelessly
in bash — df's numbers and Docker's rounded sizes as bytes, which labelled containers are past their week, the ONE JSON object the
worker's host-report reads, and the worker's answer read back as the night's lines.

  maintenance.py disk FILE                 df -B1 --output=size,used,avail of the disk Docker keeps its data on: {"bytes", "used_bytes",
                                           "free_bytes"}; exit 1 when FILE is not that
  maintenance.py docker FILE               docker system df --format '{{json .}}' (an object a line, a line a type): the five numbers of
                                           host-report's "docker"; exit 1 when a type is missing or a size is not Docker's
  maintenance.py due NOW FILE              the containers to remove: of FILE's lines ID|NAME|STATUS|LABEL|FINISHED_AT (docker inspect),
                                           those exited, labelled platform.scratch=1 and ended more than 7 days before NOW (seconds
                                           since the epoch), as "ID NAME" lines — told again here, not only by the filter docker ps was
                                           asked with: no other container is ever removed
  maintenance.py report DRY LISTED DISK DOCKER REMOVED REVISION
                                           the one JSON object: DRY true|false, LISTED true|false (the labelled containers could be
                                           listed and read), DISK and DOCKER the objects above or "-" (not measured), REMOVED a file of
                                           names, a line each, REVISION a commit or "-"
  maintenance.py answer FILE               the worker's one line read back: what was written on stdout, each alert a line on stderr; exit 1
                                           when it is not host-report's own answer
"""
import datetime
import json
import re
import sys

LABEL = "platform.scratch"
WEEK_SECONDS = 7 * 24 * 3600
MOST_REMOVED = 100
DOCKER_TYPES = {"Images": "images_bytes", "Containers": "containers_bytes", "Local Volumes": "volumes_bytes", "Build Cache": "build_cache_bytes"}
# Docker's sizes (go-units HumanSize): four digits at most and a decimal unit — "10.41GB", "40.96kB", "0B".
SIZE = re.compile(r"^(\d+(?:\.\d+)?)(B|kB|MB|GB|TB|PB)$")
UNITS = {"B": 1, "kB": 10 ** 3, "MB": 10 ** 6, "GB": 10 ** 9, "TB": 10 ** 12, "PB": 10 ** 15}
NAME = re.compile(r"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$")
COMMIT = re.compile(r"^[0-9a-f]{40}$")
# docker inspect's instants: RFC 3339 with up to nine digits of a second.
INSTANT = re.compile(r"^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d{1,9}))?(Z|[+-]\d{2}:\d{2})$")


class Refused(Exception):
    pass


def size(text):
    """Bytes of one of Docker's sizes; a share after it ("4.435GB (42%)") is not part of it."""
    word = text.split(" (")[0].strip()
    match = SIZE.match(word)
    if not match:
        raise Refused("%r is not one of Docker's sizes" % text)
    whole, _, fraction = match.group(1).partition(".")
    unit = UNITS[match.group(2)]
    # Exact: digits and a power of ten, no float.
    return int(whole) * unit + (int(fraction) * unit // 10 ** len(fraction) if fraction else 0)


def disk(text):
    lines = [line for line in text.splitlines() if line.strip()]
    if len(lines) != 2 or lines[0].split() != ["1B-blocks", "Used", "Avail"]:
        raise Refused("df did not print its header and one line")
    fields = lines[1].split()
    if len(fields) != 3 or not all(field.isdigit() for field in fields):
        raise Refused("df's line is not three byte counts: %r" % lines[1])
    total, used, free = (int(field) for field in fields)
    if total <= 0 or used > total or free > total - used:
        raise Refused("df's %d used and %d free do not fit in %d bytes" % (used, free, total))
    return {"bytes": total, "used_bytes": used, "free_bytes": free}


def docker(text):
    seen = {}
    for line in text.splitlines():
        if not line.strip():
            continue
        try:
            row = json.loads(line)
        except ValueError:
            raise Refused("docker system df printed a line that is not JSON: %r" % line[:200])
        kind = row.get("Type") if isinstance(row, dict) else None
        if kind not in DOCKER_TYPES or kind in seen:
            raise Refused("docker system df printed a type it should not, or twice: %r" % kind)
        seen[kind] = row
    if set(seen) != set(DOCKER_TYPES):
        raise Refused("docker system df did not say %s" % ", ".join(sorted(set(DOCKER_TYPES) - set(seen))))
    numbers = {field: size(str(seen[kind].get("Size", ""))) for kind, field in DOCKER_TYPES.items()}
    # Two rounded words of Docker's: what it could give back is never said above what it holds.
    numbers["build_cache_reclaimable_bytes"] = min(size(str(seen["Build Cache"].get("Reclaimable", ""))), numbers["build_cache_bytes"])
    return numbers


def instant(text):
    match = INSTANT.match(text)
    if not match:
        raise Refused("%r is not docker's instant" % text)
    head, fraction, zone = match.groups()
    moment = datetime.datetime.strptime(head, "%Y-%m-%dT%H:%M:%S").replace(
        tzinfo=datetime.timezone.utc if zone == "Z" else datetime.datetime.strptime(zone.replace(":", ""), "%z").tzinfo)
    return moment.timestamp() + (int(fraction) / 10 ** len(fraction) if fraction else 0)


def due(now, text):
    chosen = []
    for line in text.splitlines():
        if not line.strip():
            continue
        fields = line.split("|")
        if len(fields) != 5:
            raise Refused("docker inspect printed %r, not ID|NAME|STATUS|LABEL|FINISHED_AT" % line)
        identity, name, status, label, finished = (field.strip() for field in fields)
        name = name.lstrip("/")
        if status != "exited" or label != "1" or not NAME.match(name) or not re.match(r"^[0-9a-f]{12,64}$", identity):
            continue
        if now - instant(finished) > WEEK_SECONDS:
            chosen.append("%s %s" % (identity, name))
    return chosen[:MOST_REMOVED]


def report(dry_run, listed, disk_word, docker_word, removed_text, revision):
    if dry_run not in ("true", "false"):
        raise Refused("dry run is true or false, not %r" % dry_run)
    if listed not in ("true", "false"):
        raise Refused("listed is true or false, not %r" % listed)
    removed = [line.strip() for line in removed_text.splitlines() if line.strip()]
    if len(removed) > MOST_REMOVED or not all(NAME.match(name) for name in removed):
        raise Refused("the removed containers are at most %d names" % MOST_REMOVED)
    if listed == "false" and removed:
        raise Refused("containers removed though the labelled containers could not be listed")
    if revision != "-" and not COMMIT.match(revision):
        raise Refused("%r is not a commit" % revision)
    return {
        "dry_run": dry_run == "true",
        "disk": None if disk_word == "-" else json.loads(disk_word),
        "docker": None if docker_word == "-" else json.loads(docker_word),
        "removed": removed,
        "listed": listed == "true",
        "revision": None if revision == "-" else revision,
    }


def answer(text):
    lines = [line for line in text.splitlines() if line.strip()]
    try:
        document = json.loads(lines[0]) if len(lines) == 1 else None
    except ValueError:
        document = None
    if (not isinstance(document, dict) or document.get("command") != "host-report" or not isinstance(document.get("id"), int)
            or isinstance(document.get("id"), bool) or not isinstance(document.get("alerts"), list)):
        raise Refused("the worker's answer is not host-report's own: %r" % text[:300])
    removed = document.get("removed") or []
    unmeasured = document.get("unmeasured") or []
    said = ["maintenance: written #%d at %s: the database %s bytes; %s %d container(s)%s" % (
        document["id"], document.get("checked_at"), document.get("db_bytes"),
        "a dry run, would have removed" if document.get("dry_run") else "removed", len(removed),
        "; not measured: %s" % ", ".join(unmeasured) if unmeasured else "")]
    alerts = ["maintenance: ALERT %s %s: %s" % (alert.get("level"), alert.get("kind"), alert.get("words")) for alert in document["alerts"]]
    return said, alerts


def main(arguments):
    try:
        if arguments[:1] == ["disk"] and len(arguments) == 2:
            print(json.dumps(disk(open(arguments[1], encoding="utf-8").read())))
        elif arguments[:1] == ["docker"] and len(arguments) == 2:
            print(json.dumps(docker(open(arguments[1], encoding="utf-8").read())))
        elif arguments[:1] == ["due"] and len(arguments) == 3 and arguments[1].isdigit():
            for line in due(int(arguments[1]), open(arguments[2], encoding="utf-8").read()):
                print(line)
        elif arguments[:1] == ["report"] and len(arguments) == 7:
            print(json.dumps(report(arguments[1], arguments[2], arguments[3], arguments[4], open(arguments[5], encoding="utf-8").read(), arguments[6])))
        elif arguments[:1] == ["answer"] and len(arguments) == 2:
            said, alerts = answer(open(arguments[1], encoding="utf-8").read())
            for line in said:
                print(line)
            for line in alerts:
                print(line, file=sys.stderr)
        else:
            print("maintenance.py: not one of its commands: %s" % " ".join(arguments), file=sys.stderr)
            return 2
    except (Refused, ValueError, OSError) as refusal:
        print("maintenance.py: %s" % refusal, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
