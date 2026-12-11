#!/usr/bin/env python3
"""The stack's container logs, kept past a deploy and searched (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.3; docs/VAN-HANH.md "Log qua
deploy"). Docker keeps a container's log only as long as the container — json-file, 5 × 50 MB a container (daemon.json) — and a deploy
recreates the api, the worker, the admin, the migrator and a game host colour: their logs went with them. Nothing here adds a container
or touches Docker's settings: it reads `docker logs --timestamps` and writes gzip files under <root>/<project>/<service>/ (root:
$HOME/deploy-state/logs, readable by the deploy user alone), each line as Docker printed it — its instant to the nanosecond, then the
line. An archive is named <from>--<until>--<container>.log.gz: it holds every line that container wrote in [from, until].

  platform-logs.py [--root DIR] save <project>
      The nightly cron (21:15 UTC, 04:15 VN): every container of the Compose project, running or stopped, saved from where its last save
      ended — a container never saved: its last 24 h, or since it was made. Archives that ended more than 14 days ago are removed. Exit 0;
      1 when a container could not be saved, or none could be listed: said, and the next night saves it from where it stood.
  platform-logs.py [--root DIR] keep <project> -- <command>...
      Around a command that recreates or removes the project's containers — deploy.sh's rollout, switch.sh's colour switch. Before it,
      each container's lines since its last save; while it runs, what each one writes to its end, the containers the command makes
      included, from their first line (a colour that never came up and was removed); after it, what belonged to the containers that are
      GONE is written as archives, and the rest is dropped — Docker still holds it, for the nightly save. Never in the command's way: the
      command runs once whatever becomes of the keeping, and its exit code is this script's.
  platform-logs.py [--root DIR] search [--project P] [--service S]... [--level L] [--since T] [--until T] [--grep RE] [-i]
                                       [--archive-only]
      The lines of the archives and of the containers as they run now (what no archive holds yet), merged by instant and printed as
      "<service> <instant> <line>". --level L: the lines of that level and above — the hosts' JSON "LogLevel", Caddy's "level",
      PostgreSQL's severity (its DETAIL, HINT, STATEMENT and the lines that carry a statement on take the level of the message they
      follow) — and the lines whose level cannot be read (not JSON, no severity: what a runtime prints as it dies), never hidden.
      T: an instant with its offset (2026-12-12T10:00:00+07:00, or …Z) or a span back from now (90m, 6h, 2d).
Standard library only."""
import argparse
import datetime
import fcntl
import gzip
import heapq
import itertools
import json
import os
import re
import shutil
import signal
import subprocess
import sys
import threading
import time
from calendar import timegm
from collections import namedtuple

PROJECT_LABEL = "com.docker.compose.project"
SERVICE_LABEL = "com.docker.compose.service"
NS = 10 ** 9
DAY_NS = 24 * 3600 * NS
FIRST_NS = DAY_NS            # a container never saved: its last 24 h
KEEP_NS = 14 * DAY_NS        # an archive that ended longer ago than this is removed
# What a running container wrote this recently may not be in Docker's file yet (a line is stamped as Docker reads it, then written):
# a save ends that long before now, and the next one starts where it ended.
MARGIN_NS = 2 * NS
LEFTOVER_NS = DAY_NS         # the part files of a run that died, removed by the nightly save once this old
# Less free than this on the archive's disk — the database's — and nothing is written: a log is never worth a full disk.
FLOOR_BYTES = 5 * 1024 ** 3
SAVE_LOCK_SECONDS = 3600     # the nightly save waits for a deploy's keep to end
KEEP_LOCK_SECONDS = 120      # a deploy does not wait longer for the nightly save: its logs are then not kept
LIST_SECONDS = 30
LOGS_SECONDS = 600
HISTORY_SECONDS = 180        # keep: the whole look back, before the command starts
END_SECONDS = 30             # keep: what the follower of a container gone with the command is given to end
LOOK_SECONDS = 1.0           # keep: between looks for the containers the command makes

PROJECT = re.compile(r"^[a-z0-9][a-z0-9_-]{0,62}$")
SERVICE = re.compile(r"^[a-z0-9][a-z0-9_.-]{0,62}$")
CONTAINER_ID = re.compile(r"^[0-9a-f]{64}$")
# docker logs --timestamps: RFC 3339 with nine digits and Z (RFC3339NanoFixed, in UTC), a space, the line. Fixed width: compared as bytes.
STAMP = re.compile(rb"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{9}Z ")
STAMP_LENGTH = 30
INSTANT = re.compile(r"^(\d{4})-(\d\d)-(\d\d)[T ](\d\d):(\d\d):(\d\d)(?:\.(\d{1,9}))?(Z|[+-]\d\d:\d\d)$")
COMPACT = re.compile(r"^(\d{4})(\d\d)(\d\d)T(\d\d)(\d\d)(\d\d)\.(\d{9})Z$")
ARCHIVE = re.compile(r"^(\d{8}T\d{6}\.\d{9}Z)--(\d{8}T\d{6}\.\d{9}Z)--([0-9a-f]{12})\.log\.gz$")
LEFTOVER = re.compile(r"^\.[0-9a-f]{12}-\d+\.(?:part\.gz|follow)$")
SPAN = re.compile(r"^(\d{1,6})([smhd])$")
SPAN_UNITS = {"s": 1, "m": 60, "h": 3600, "d": 86400}
INSPECT = ('{{.Id}}|{{.Name}}|{{index .Config.Labels "%s"}}|{{index .Config.Labels "%s"}}|{{.Created}}|{{.State.Running}}'
           % (PROJECT_LABEL, SERVICE_LABEL))

# Levels, one scale for the three kinds of line: the hosts' JSON (Microsoft.Extensions.Logging), Caddy's (zap), PostgreSQL's severities.
LEVELS = {"trace": 0, "debug": 1, "information": 2, "info": 2, "warning": 3, "warn": 3, "error": 4, "dpanic": 4, "critical": 5,
          "panic": 5, "fatal": 5}
POSTGRES = re.compile(rb"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d(?:\.\d+)? \S+ \[\d+\] ([A-Z][A-Z0-9]*):\s")
POSTGRES_LEVELS = {b"DEBUG1": 1, b"DEBUG2": 1, b"DEBUG3": 1, b"DEBUG4": 1, b"DEBUG5": 1, b"INFO": 2, b"NOTICE": 2, b"LOG": 2,
                   b"WARNING": 3, b"ERROR": 4, b"FATAL": 5, b"PANIC": 5}
# What PostgreSQL writes after a message, about it: the level of that message.
POSTGRES_FOLLOWING = {b"DETAIL", b"HINT", b"CONTEXT", b"STATEMENT", b"QUERY", b"LOCATION"}
JSON_LINE = object()

Container = namedtuple("Container", "id name service created running")


class Failed(Exception):
    """What a step could not do, said in one line."""


def say(text):
    print("platform-logs: " + text, flush=True)


def warn(text):
    print("platform-logs: " + text, file=sys.stderr, flush=True)


def first_line(data):
    text = data.decode("utf-8", "replace") if isinstance(data, bytes) else data
    lines = [line.strip() for line in text.splitlines() if line.strip()]
    return lines[0][:300] if lines else ""


def megabytes(size):
    return "%.1f MB" % (size / 1e6)


# ---- Instants: integer nanoseconds since the epoch, never a float ------------------------------------------------------------------

def instant(ns):
    """RFC 3339 with nine digits and Z: what docker logs --timestamps prints, and what its --since and --until take."""
    seconds, fraction = divmod(ns, NS)
    return time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime(seconds)) + ".%09dZ" % fraction


def compact(ns):
    """An instant in an archive's name: no colon (a file name), nine digits."""
    seconds, fraction = divmod(ns, NS)
    return time.strftime("%Y%m%dT%H%M%S", time.gmtime(seconds)) + ".%09dZ" % fraction


def nanoseconds(year, month, day, hour, minute, second, fraction):
    # datetime refuses a month 13 or a 31 February that timegm would carry over.
    datetime.datetime(year, month, day, hour, minute, second)
    return timegm((year, month, day, hour, minute, second, 0, 0, 0)) * NS + int(fraction.ljust(9, "0"))


def read_instant(text):
    match = INSTANT.match(text.strip())
    if not match:
        raise ValueError("%r is not an instant with its offset (2026-12-12T10:00:00+07:00, or …Z)" % text)
    fields = [int(group) for group in match.groups()[:6]]
    ns = nanoseconds(*fields, match.group(7) or "")
    offset = match.group(8)
    if offset != "Z":
        sign = 1 if offset[0] == "+" else -1
        ns -= sign * (int(offset[1:3]) * 3600 + int(offset[4:6]) * 60) * NS
    return ns


def read_compact(text):
    match = COMPACT.match(text)
    if not match:
        raise ValueError("%r is not an archive's instant" % text)
    return nanoseconds(*[int(group) for group in match.groups()[:6]], match.group(7))


def read_when(text, now):
    """--since / --until: a span back from now (90m, 6h, 2d) or an instant with its offset. One without an offset is refused: the
    machine's logs are in UTC, the operator's clock in Vietnam's — a guess between the two is seven hours wrong."""
    match = SPAN.match(text)
    if match:
        return now - int(match.group(1)) * SPAN_UNITS[match.group(2)] * NS
    return read_instant(text)


# ---- Docker ----------------------------------------------------------------------------------------------------------------------

def docker(arguments, seconds):
    """(exit code, what docker printed, the first line of what it said on stderr). No docker call here reads the stdin it would
    inherit — a script piped to bash over ssh is read from it (docker exec -i once swallowed the rest of one)."""
    try:
        done = subprocess.run(["docker"] + arguments, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                              timeout=seconds)
    except subprocess.TimeoutExpired:
        raise Failed("docker %s did not answer within %d s" % (arguments[0], seconds))
    except OSError as error:
        raise Failed("docker could not be run (%s)" % (error.strerror or type(error).__name__))
    return done.returncode, done.stdout.decode("utf-8", "replace"), first_line(done.stderr)


def listed(project):
    """Every container of the Compose project, running or not."""
    code, out, said = docker(["ps", "-aq", "--no-trunc", "--filter", "label=%s=%s" % (PROJECT_LABEL, project)], LIST_SECONDS)
    if code != 0:
        raise Failed("docker ps said: %s" % (said or "exit %d" % code))
    ids = out.split()
    if not all(CONTAINER_ID.match(each) for each in ids):
        raise Failed("docker ps printed what is not a container id")
    return inspected(project, ids)


def inspected(project, ids):
    """The containers among ids, as each one's own inspect tells it — its project told again here, not only by the filter docker ps was
    asked with: no other project's container is ever read (the VPS is shared). One gone between the two calls is docker's "No such
    object", the others printed all the same."""
    if not ids:
        return []
    code, out, said = docker(["inspect", "-f", INSPECT] + list(ids), LIST_SECONDS)
    found = []
    for line in out.splitlines():
        if not line.strip():
            continue
        fields = line.split("|")
        if len(fields) != 6:
            raise Failed("docker inspect printed %r" % line[:200])
        container_id, name, label, service, created, running = fields
        if label != project or not service:
            continue
        if not CONTAINER_ID.match(container_id) or not SERVICE.match(service) or running not in ("true", "false"):
            raise Failed("docker inspect printed %r" % line[:200])
        try:
            made = read_instant(created)
        except ValueError:
            raise Failed("docker inspect printed %r" % line[:200])
        found.append(Container(container_id, name.lstrip("/"), service, made, running == "true"))
    if code != 0 and not found:
        raise Failed("docker inspect said: %s" % (said or "exit %d" % code))
    return found


def logs_into(container, since, until, target, seconds):
    """The container's lines in [since, until], as docker logs --timestamps prints them, appended to the gzip file target. Returns how
    many; Failed when docker did not give them all — what was appended is then the caller's to drop."""
    command = ["docker", "logs", "--timestamps", "--since", instant(since), "--until", instant(until), container.id]
    try:
        process = subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    except OSError as error:
        raise Failed("docker could not be run (%s)" % (error.strerror or type(error).__name__))
    timer = threading.Timer(seconds, process.kill)
    timer.start()
    lines, said, code = 0, [], None
    try:
        with gzip.open(target, "ab", compresslevel=6) as archive:
            for line in process.stdout:
                # Every line of the container carries its instant; what does not is docker's own word (an error).
                if STAMP.match(line):
                    archive.write(line if line.endswith(b"\n") else line + b"\n")
                    lines += 1
                elif len(said) < 2:
                    said.append(first_line(line))
        code = process.wait()
    finally:
        timer.cancel()
        if process.poll() is None:
            process.kill()
            process.wait()
    if code != 0:
        if code == -signal.SIGKILL:
            raise Failed("docker logs of %s did not end within %d s" % (container.name, seconds))
        raise Failed("docker logs of %s said: %s" % (container.name, "; ".join(item for item in said if item) or "exit %d" % code))
    return lines


def follower(container, since, raw):
    """docker logs --follow of the container from since, into the file raw: it ends when the container stops."""
    with open(raw, "wb") as out:
        return subprocess.Popen(["docker", "logs", "--timestamps", "--follow", "--since", instant(since), container.id],
                                stdin=subprocess.DEVNULL, stdout=out, stderr=subprocess.STDOUT)


def ended_within(process, seconds):
    try:
        process.wait(timeout=seconds)
        return True
    except subprocess.TimeoutExpired:
        return False


def stop(process):
    if process.poll() is None:
        process.kill()
    process.wait()


# ---- The archive -----------------------------------------------------------------------------------------------------------------

def remove(path):
    try:
        os.remove(path)
    except FileNotFoundError:
        pass


def read_state(directory, set_aside):
    """{container id: {"until", "name", "service"}}: where each container's last save ended. A state that cannot be read is said loudly
    — and set aside by a run that writes, for whoever looks: its containers are then saved as never saved (their last 24 h)."""
    path = os.path.join(directory, "state.json")
    try:
        with open(path, encoding="utf-8") as handle:
            data = json.load(handle)
        state = {}
        for container_id, seen in data["containers"].items():
            if not CONTAINER_ID.match(container_id) or not isinstance(seen["until"], int) or isinstance(seen["until"], bool):
                raise ValueError("a container's entry is not one this script writes")
            state[container_id] = seen
        return state
    except FileNotFoundError:
        return {}
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
        text = "the state %s could not be read (%s)" % (path, error)
        if set_aside:
            aside = "%s.unread-%d" % (path, time.time_ns())
            try:
                os.replace(path, aside)
                text += ": set aside as " + aside
            except OSError:
                pass
            text += "; each container is saved as one never saved (its last 24 h)"
        warn(text)
        return {}


def write_state(directory, state):
    path = os.path.join(directory, "state.json")
    with open(path + ".tmp", "w", encoding="utf-8", newline="\n") as handle:
        json.dump({"containers": state}, handle, sort_keys=True, separators=(",", ":"))
    os.replace(path + ".tmp", path)


def locked(directory, seconds):
    """The archive's own lock — never the deploy's: deploy.sh holds production.lock around keep — waited for up to seconds; None when it
    was not had."""
    handle = open(os.path.join(directory, ".lock"), "a")
    deadline = time.monotonic() + seconds
    while True:
        try:
            fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
            return handle
        except BlockingIOError:
            if time.monotonic() >= deadline:
                handle.close()
                return None
            time.sleep(1)


def made(directory):
    """The project's archive directory, the deploy user's alone (it holds what the hosts log) — by its own mode, not by a umask the
    command keep runs would inherit."""
    os.makedirs(directory, mode=0o700, exist_ok=True)
    os.chmod(directory, 0o700)


def room(directory):
    free = shutil.disk_usage(directory).free
    if free < FLOOR_BYTES:
        raise Failed("%s free on the archive's disk, less than %s: nothing is written (the database shares this disk)"
                     % (megabytes(free), megabytes(FLOOR_BYTES)))


def parts_of(directory, container):
    """Where a run writes a container's archive before it is whole: a gzip part and a follower's raw file, hidden by their dot."""
    folder = os.path.join(directory, container.service)
    stem = ".%s-%d" % (container.id[:12], os.getpid())
    return os.path.join(folder, stem + ".part.gz"), os.path.join(folder, stem + ".follow")


def archive_of(directory, container, since, until):
    return os.path.join(directory, container.service, "%s--%s--%s.log.gz" % (compact(since), compact(until), container.id[:12]))


def since_of(container, state, now):
    seen = state.get(container.id)
    if seen is not None:
        return seen["until"] + 1
    return max(container.created, now - FIRST_NS)


def prune(directory, now):
    """The archives that ended more than 14 days ago go, and the part files of a run that died a day ago; nothing else is touched.
    Returns (removed, kept, bytes kept)."""
    removed = kept = size = 0
    for service in sorted(os.listdir(directory)):
        folder = os.path.join(directory, service)
        if not SERVICE.match(service) or not os.path.isdir(folder):
            continue
        for name in sorted(os.listdir(folder)):
            path = os.path.join(folder, name)
            match = ARCHIVE.match(name)
            if match:
                if read_compact(match.group(2)) < now - KEEP_NS:
                    remove(path)
                    removed += 1
                else:
                    kept += 1
                    size += os.path.getsize(path)
            elif LEFTOVER.match(name) and os.stat(path).st_mtime_ns < now - LEFTOVER_NS:
                remove(path)
    return removed, kept, size


# ---- save: the nightly cron ------------------------------------------------------------------------------------------------------

def save(directory, project):
    made(directory)
    lock = locked(directory, SAVE_LOCK_SECONDS)
    if lock is None:
        warn("the archive's lock was held for %d s (a deploy's keep): nothing saved; the next night saves from where each stood"
             % SAVE_LOCK_SECONDS)
        return 1
    try:
        now = time.time_ns()
        until = now - MARGIN_NS
        failed = 0
        state = read_state(directory, set_aside=True)
        try:
            containers = listed(project)
        except Failed as error:
            warn("the containers of %s could not be listed (%s): nothing saved; the next night saves from where each stood" % (project, error))
            containers = None
            failed = 1
        if containers is not None:
            say("%s %s: %d containers" % (instant(now)[:19] + "Z", project, len(containers)))
            for container in sorted(containers, key=lambda each: (each.service, each.name)):
                since = since_of(container, state, now)
                if since > until:
                    continue
                try:
                    room(directory)
                    save_one(directory, container, since, until)
                    state[container.id] = {"until": until, "name": container.name, "service": container.service}
                except (Failed, OSError) as error:
                    failed = 1
                    warn("%s not saved (%s): the next night saves it from %s" % (container.name, error, instant(since)))
            present = {container.id for container in containers}
            write_state(directory, {container_id: seen for container_id, seen in state.items() if container_id in present})
        removed, kept, size = prune(directory, now)
        say("removed %d archives ended more than %d days ago; %d archives kept, %s" % (removed, KEEP_NS // DAY_NS, kept, megabytes(size)))
        return failed
    finally:
        lock.close()


def save_one(directory, container, since, until):
    os.makedirs(os.path.join(directory, container.service), exist_ok=True)
    part, _ = parts_of(directory, container)
    remove(part)
    try:
        lines = logs_into(container, since, until, part, LOGS_SECONDS)
    except BaseException:
        remove(part)
        raise
    if lines == 0:
        remove(part)
        return
    final = archive_of(directory, container, since, until)
    os.replace(part, final)
    say("saved %s: %d lines, %s" % (container.name, lines, megabytes(os.path.getsize(final))))


# ---- keep: around a deploy -------------------------------------------------------------------------------------------------------

class Followed:
    """A container followed around the command: since when its archive would hold every line, the part file with its lines up to the
    command, and its follower from there."""

    def __init__(self, container, since, part, raw, process, lines):
        self.container, self.since, self.part, self.raw, self.process, self.lines = container, since, part, raw, process, lines


class Watcher(threading.Thread):
    """The containers the command makes, looked for every second and followed from their first line: one it makes and removes — a
    colour that never came up — leaves its log here and nowhere else."""

    def __init__(self, directory, project, known, followed):
        super().__init__(daemon=True)
        self.directory, self.project, self.known, self.followed = directory, project, set(known), followed
        self.stopping = threading.Event()
        self.guard = threading.Lock()

    def run(self):
        while not self.stopping.wait(LOOK_SECONDS):
            try:
                self.look()
            except (Failed, OSError):
                pass  # the next look tries again

    def look(self):
        code, out, _ = docker(["ps", "-aq", "--no-trunc", "--filter", "label=%s=%s" % (PROJECT_LABEL, self.project)], LIST_SECONDS)
        new = [each for each in out.split() if CONTAINER_ID.match(each) and each not in self.known] if code == 0 else []
        if not new:
            return
        for container in inspected(self.project, new):
            if self.stopping.is_set():
                return  # told to stop while docker answered: no follower is started that nothing would ever stop
            part, raw = parts_of(self.directory, container)
            os.makedirs(os.path.dirname(part), exist_ok=True)
            remove(part)
            process = follower(container, container.created, raw)
            with self.guard:
                self.followed.append(Followed(container, container.created, part, raw, process, 0))
            self.known.add(container.id)
        # One inspect did not find was gone before it could be followed: known, so as not to be asked again.
        self.known.update(new)

    def finish(self):
        self.stopping.set()
        if self.ident is not None:
            self.join(2 * LIST_SECONDS + 5)


def prepare(directory, project, followed):
    """Before the command: each container's lines since its last save, up to a moment ago, into its part file — and its follower from
    there, added to followed as it starts (keep stops them all, whatever happens next). Returns the ids of all that were there."""
    state = read_state(directory, set_aside=True)
    containers = listed(project)
    now = time.time_ns()
    until = now - MARGIN_NS
    deadline = time.monotonic() + HISTORY_SECONDS
    for container in sorted(containers, key=lambda each: (each.service, each.name)):
        since = since_of(container, state, now)
        part, raw = parts_of(directory, container)
        try:
            os.makedirs(os.path.dirname(part), exist_ok=True)
            remove(part)
            lines = 0
            if since <= until:
                left = deadline - time.monotonic()
                if left <= 0:
                    raise Failed("no time left of the %d s the look back is given" % HISTORY_SECONDS)
                lines = logs_into(container, since, until, part, max(1, int(left)))
            process = follower(container, max(since, until + 1), raw)
            followed.append(Followed(container, since, part, raw, process, lines))
        except (Failed, OSError) as error:
            remove(part)
            remove(raw)
            warn("%s: its log is not kept should the command remove it (%s)" % (container.name, error))
    return {container.id for container in containers}


def settle(directory, project, followed):
    """After the command: what belonged to a container now gone is written as its archive; the rest is dropped — Docker still holds it.
    Containers that cannot be listed: those whose follower ended (stopped or gone) are kept, the others dropped, and no entry of the
    state moves."""
    try:
        present = {container.id for container in listed(project)}
    except Failed as error:
        present = None
        warn("the containers could not be listed after the command (%s): what each stopped one wrote is kept" % error)
    state = read_state(directory, set_aside=True)
    now = time.time_ns()
    for item in followed:
        container = item.container
        try:
            gone = container.id not in present if present is not None else item.process.poll() is not None
            if not gone:
                stop(item.process)
                remove(item.raw)
                remove(item.part)
                continue
            if not ended_within(item.process, END_SECONDS):
                stop(item.process)
                warn("%s: its follower did not end within %d s of the command: its last lines may be missing" % (container.name, END_SECONDS))
            lines = item.lines + appended(item.raw, item.part)
            remove(item.raw)
            if lines:
                final = archive_of(directory, container, item.since, now)
                os.replace(item.part, final)
                say("kept %s, gone with the command: %d lines, %s" % (container.name, lines, megabytes(os.path.getsize(final))))
            else:
                remove(item.part)
            if present is not None:
                state.pop(container.id, None)
        except (Failed, OSError) as error:
            warn("%s: what it wrote could not be kept (%s)" % (container.name, error))
    write_state(directory, state)


def appended(raw, part):
    """A follower's lines appended to the part file, as a member of its own (a gzip file of several members reads as one)."""
    lines = 0
    with open(raw, "rb") as source, gzip.open(part, "ab", compresslevel=6) as archive:
        for line in source:
            if STAMP.match(line):
                archive.write(line if line.endswith(b"\n") else line + b"\n")
                lines += 1
    return lines


def run(command):
    """The command, once, its streams the caller's; its exit code, a signal's as a shell gives it. A SIGTERM sent to this script is passed
    on; an interrupt or a hang-up from the terminal reaches the command itself (one process group), and this script waits for it."""
    try:
        child = subprocess.Popen(command)
    except OSError as error:
        warn("%s could not be run (%s)" % (command[0], error.strerror or type(error).__name__))
        return 127

    def forward(signum, _frame):
        try:
            child.send_signal(signum)
        except OSError:
            pass

    before = {signal.SIGTERM: signal.signal(signal.SIGTERM, forward),
              signal.SIGINT: signal.signal(signal.SIGINT, lambda *_: None),
              signal.SIGHUP: signal.signal(signal.SIGHUP, lambda *_: None)}
    try:
        code = child.wait()
    finally:
        for signum, handler in before.items():
            signal.signal(signum, handler)
    return code if code >= 0 else 128 - code


def keep(directory, project, command):
    lock, followed, watcher = None, [], None
    try:
        try:
            made(directory)
            lock = locked(directory, KEEP_LOCK_SECONDS)
            if lock is None:
                raise Failed("the archive's lock is held (the nightly save) and was not had within %d s" % KEEP_LOCK_SECONDS)
            room(directory)
            known = prepare(directory, project, followed)
            watcher = Watcher(directory, project, known, followed)
            watcher.start()
            say("following %d containers of %s while the command runs" % (len(followed), project))
        except Exception as error:  # noqa: BLE001 — nothing that goes wrong here may stand in the command's way
            warn("the logs are not kept around this command: %s" % (error if isinstance(error, (Failed, OSError))
                                                                   else "%s: %s" % (type(error).__name__, error)))
            if watcher is not None:
                watcher.finish()
                watcher = None
            for item in followed:
                stop(item.process)
                remove(item.raw)
                remove(item.part)
            del followed[:]
        code = run(command)
        try:
            if watcher is not None:
                watcher.finish()
            if followed:
                settle(directory, project, followed)
        except BaseException as error:  # noqa: BLE001 — the command ran: its exit code is the answer, whatever became of the keeping
            warn("what was followed could not be settled (%s: %s)" % (type(error).__name__, error))
        return code
    finally:
        if watcher is not None:
            watcher.stopping.set()
        for item in list(followed):
            if item.process.poll() is None:
                stop(item.process)
            remove(item.raw)
        if lock is not None:
            lock.close()


# ---- search ----------------------------------------------------------------------------------------------------------------------

def archive_lines(path):
    try:
        with gzip.open(path, "rb") as handle:
            for line in handle:
                yield line if line.endswith(b"\n") else line + b"\n"
    except (OSError, EOFError) as error:
        warn("%s could not be read to its end (%s)" % (path, error))


def live_lines(container, since, until):
    command = ["docker", "logs", "--timestamps", "--since", instant(since)] + (["--until", instant(until)] if until is not None else [])
    process = subprocess.Popen(command + [container.id], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    try:
        for line in process.stdout:
            if STAMP.match(line):
                yield line if line.endswith(b"\n") else line + b"\n"
        if process.wait() != 0:
            warn("docker logs of %s ended with exit %d" % (container.name, process.returncode))
    finally:
        if process.poll() is None:
            process.kill()
            process.wait()


def marked(service, lines):
    """(instant, service, line, mark) of each line of one source, in its order. mark: JSON_LINE (its level is in it), or the level of
    the PostgreSQL message the line belongs to (None when it belongs to none: its level cannot be read)."""
    postgres = None
    for line in lines:
        content = line[STAMP_LENGTH + 1:]
        if content[:1] == b"{":
            postgres = None
            yield line[:STAMP_LENGTH], service, line, JSON_LINE
            continue
        match = POSTGRES.match(content)
        if match and match.group(1) not in POSTGRES_FOLLOWING:
            postgres = POSTGRES_LEVELS.get(match.group(1))
        yield line[:STAMP_LENGTH], service, line, postgres


def level_of(line, mark):
    if mark is not JSON_LINE:
        return mark
    try:
        row = json.loads(line[STAMP_LENGTH + 1:])
    except ValueError:
        return None
    value = row.get("LogLevel", row.get("level")) if isinstance(row, dict) else None
    return LEVELS.get(value.lower()) if isinstance(value, str) else None


def search(directory, project, services, least, since, until, pattern, archive_only):
    state = read_state(directory, set_aside=False) if os.path.isdir(directory) else {}
    # A container's archives follow one another without overlap, its log as it runs now after them: one stream a container, in its
    # order. Two containers' streams overlap in time (the old api's last lines, the new one's first): merged by instant.
    sources = {}
    if os.path.isdir(directory):
        for service in sorted(os.listdir(directory)):
            folder = os.path.join(directory, service)
            if not SERVICE.match(service) or not os.path.isdir(folder) or (services and service not in services):
                continue
            for name in os.listdir(folder):
                match = ARCHIVE.match(name)
                if not match:
                    continue
                start, end = read_compact(match.group(1)), read_compact(match.group(2))
                if (since is not None and end < since) or (until is not None and start > until):
                    continue
                sources.setdefault(match.group(3), (service, []))[1].append((start, archive_lines(os.path.join(folder, name))))
    if not archive_only:
        try:
            containers = listed(project)
        except Failed as error:
            warn("the containers of %s could not be listed (%s): the archives alone" % (project, error))
            containers = []
        for container in containers:
            if services and container.service not in services:
                continue
            # What no archive holds yet: from where its last save ended.
            start = since_of(container, state, 0) if container.id in state else container.created
            if since is not None:
                start = max(start, since)
            if until is not None and start > until:
                continue
            sources.setdefault(container.id[:12], (container.service, []))[1].append((start, live_lines(container, start, until)))
    streams = [marked(service, itertools.chain.from_iterable(lines for _, lines in sorted(found, key=lambda item: item[0])))
               for _, (service, found) in sorted(sources.items())]
    low = instant(since).encode() if since is not None else None
    high = instant(until).encode() if until is not None else None
    out = sys.stdout.buffer
    shown = 0
    for stamp, service, line, mark in heapq.merge(*streams, key=lambda item: item[0]):
        if (low is not None and stamp < low) or (high is not None and stamp > high):
            continue
        if pattern is not None and not pattern.search(line[STAMP_LENGTH + 1:].decode("utf-8", "replace")):
            continue
        if least is not None:
            level = level_of(line, mark)
            if level is not None and level < least:
                continue
        out.write(service.encode() + b" " + line)
        shown += 1
    out.flush()
    return shown


# ---- The command line ------------------------------------------------------------------------------------------------------------

def default_root():
    return os.path.join(os.environ.get("HOME") or os.path.expanduser("~"), "deploy-state", "logs")


def usage():
    warn("usage: platform-logs.py [--root DIR] save <project> | keep <project> -- <command>... | search [--project P] [--service S]..."
         " [--level L] [--since T] [--until T] [--grep RE] [-i] [--archive-only]")
    return 2


def main(arguments):
    root = default_root()
    if arguments[:1] == ["--root"] and len(arguments) >= 2:
        root, arguments = arguments[1], arguments[2:]
    if not arguments:
        return usage()
    verb, rest = arguments[0], arguments[1:]
    if verb == "save":
        if len(rest) != 1 or not PROJECT.match(rest[0]):
            return usage()
        return save(os.path.join(root, rest[0]), rest[0])
    if verb == "keep":
        if len(rest) < 3 or not PROJECT.match(rest[0]) or rest[1] != "--":
            return usage()
        return keep(os.path.join(root, rest[0]), rest[0], rest[2:])
    if verb != "search":
        return usage()
    parser = argparse.ArgumentParser(prog="platform-logs.py search")
    parser.add_argument("--project", default="platform")
    parser.add_argument("--service", action="append", default=[])
    parser.add_argument("--level", choices=sorted(LEVELS))
    parser.add_argument("--since")
    parser.add_argument("--until")
    parser.add_argument("--grep")
    parser.add_argument("-i", dest="ignore_case", action="store_true")
    parser.add_argument("--archive-only", action="store_true")
    options = parser.parse_args(rest)
    if not PROJECT.match(options.project) or not all(SERVICE.match(service) for service in options.service):
        return usage()
    now = time.time_ns()
    try:
        since = read_when(options.since, now) if options.since else None
        until = read_when(options.until, now) if options.until else None
        pattern = re.compile(options.grep, re.IGNORECASE if options.ignore_case else 0) if options.grep else None
    except (ValueError, re.error) as error:
        warn(str(error))
        return 2
    try:
        search(os.path.join(root, options.project), options.project, set(options.service),
               LEVELS[options.level] if options.level else None, since, until, pattern, options.archive_only)
    except BrokenPipeError:
        # Read through a pipe that closed early (| head): nothing more is wanted.
        os.dup2(os.open(os.devnull, os.O_WRONLY), sys.stdout.fileno())
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
