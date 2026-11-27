#!/usr/bin/env python3
"""The VPS's sampler (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15; docs/VAN-HANH.md "Theo dõi máy chủ"). Run by the deploy user's cron every
minute, it measures what the machine is doing — CPU, memory, swap, load, network, disk I/O, every container, the busiest processes —
and leaves it, ONE JSON object, as a file the worker picks up (HostSampleService) into report.host_sample for the admin's page
"Máy chủ". It never reaches the database and holds no password; it takes no lock but its own, never the deploy's: a run still going
when the next one starts makes the next one skip, and a deploy never waits on it.

  host-sample.py            measure, write the sample's file, drop the files older than an hour; exit 0 when the sample is written,
                            1 when the previous run still holds the lock (skipped), 2 when no sample could be written
  host-sample.py --print    measure over one second and print the object: nothing is written, no lock is taken (by hand)

What it reads, and nothing else:
  * /proc/stat, /proc/meminfo, /proc/loadavg, /proc/uptime, /proc/net/route, /proc/net/dev, /proc/diskstats,
    /proc/sys/kernel/random/boot_id;
  * of each process, /proc/PID/stat (its name, state and CPU time), /proc/PID/statm (its memory, in pages) and /proc/PID/cgroup (its
    container) — NEVER its command line, environment, executable, working directory or files: those may hold a password. The processes
    of one name in one container go over as one line, with their count;
  * of each container, its cgroup's cpu.stat, memory.current and memory.stat (cgroup v2, readable without root);
  * `docker ps` for the containers' names and states, bounded in time — never `docker stats` (slow).
CPU and the rates are averaged over the minute since the previous run (its counters kept in a state file); without a previous run of
the same boot (the kernel's boot id) taken 10 seconds to five minutes before, over one second. A process started within the window has
all its time counted. A group it could not measure — or whose counters went back (an interface reset, a container restarted) — goes
over as null, never as 0. The whole run is bounded in time: past it, no sample is written. A sample it cannot write (a full disk) is
dropped, and nothing else is touched.
"""
import fcntl
import json
import os
import re
import signal
import subprocess
import sys
import time

# The machine's root: a test's stand-in for /proc and /sys (HOST_SAMPLE_ROOT), "/" on the VPS.
ROOT = os.environ.get("HOST_SAMPLE_ROOT", "/")
STATE_DIR = os.path.join(os.path.expanduser("~"), "deploy-state")
# The directory the worker mounts read-only (deploy/compose.yml): sample files only, nothing else of the script's.
SAMPLES = os.path.join(STATE_DIR, "host-sample")
STATE = os.path.join(STATE_DIR, "host-sample.state")
LOCK = os.path.join(STATE_DIR, "host-sample.lock")

MOST_SECONDS = 40
DOCKER_SECONDS = 10
# The state's format: a state of another one (an older script's) is not read — measured over one second instead.
STATE_FORMAT = 2
# A previous run younger than this (a run by hand just after the cron's) is not a window: measured over one second instead.
STATE_LEAST_SECONDS = 10
WINDOW_SECONDS = 1.0
STATE_KEPT_SECONDS = 300
KEEP_MS = 3600 * 1000
MOST_FILES = 120
TOP = 10
MOST_CONTAINERS = 200
PROCESS_NAME_LENGTH = 32

SAMPLE_FILE = re.compile(r"^sample-(\d{13})\.json$")
PID = re.compile(r"^\d+$")
CONTAINER_NAME = re.compile(r"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$")
CONTAINER_ID = re.compile(r"^[0-9a-f]{64}$")
CONTAINER_STATES = {"created", "restarting", "running", "removing", "paused", "exited", "dead"}
RUNNING_STATES = ("running", "restarting", "paused")
SCOPE = re.compile(r"docker-([0-9a-f]{64})\.scope")
BOOT_ID = re.compile(r"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")
# Whole disks, not their partitions: sda, vda, xvda, nvme0n1, mmcblk0.
WHOLE_DISK = re.compile(r"^(?:[shv]d[a-z]+|xvd[a-z]+|nvme\d+n\d+|mmcblk\d+)$")
INTERFACE = re.compile(r"^[a-zA-Z0-9_.:@-]{1,15}$")
SECTOR = 512

TICKS = os.sysconf("SC_CLK_TCK")
PAGE = os.sysconf("SC_PAGE_SIZE")


class Refused(Exception):
    pass


class OutOfTime(Exception):
    pass


def path(*parts):
    return os.path.join(ROOT, *parts)


def read(*parts):
    with open(path(*parts), "rb") as stream:
        return stream.read().decode("ascii", "replace")


# --------------------------------------------------------------------------------------------------------------------------------------
# What one look at the machine reads: counters, kept as they are; sample() turns two looks into the object.
# --------------------------------------------------------------------------------------------------------------------------------------

def cpu():
    """The machine's CPU time (ticks) busy and in all, and its cores."""
    cores, busy, total = 0, None, None
    for line in read("proc", "stat").splitlines():
        if line.startswith("cpu "):
            fields = [int(field) for field in line.split()[1:9]]
            if len(fields) < 5:
                raise Refused("/proc/stat: the cpu line is short")
            # user nice system idle iowait irq softirq steal: idle and iowait are not busy (guest is within user already).
            total = sum(fields)
            busy = total - fields[3] - fields[4]
        elif re.match(r"^cpu\d+ ", line):
            cores += 1
    if total is None or cores == 0:
        raise Refused("/proc/stat has no cpu line")
    return {"busy": busy, "total": total, "cores": cores}


def memory():
    values = {}
    for line in read("proc", "meminfo").splitlines():
        name, _, rest = line.partition(":")
        words = rest.split()
        if words and words[0].isdigit():
            values[name] = int(words[0]) * (1024 if len(words) > 1 and words[1] == "kB" else 1)
    if "MemTotal" not in values or "MemAvailable" not in values:
        raise Refused("/proc/meminfo lacks MemTotal or MemAvailable")
    return {
        "memory_bytes": values["MemTotal"],
        "memory_available_bytes": min(values["MemAvailable"], values["MemTotal"]),
        "swap_bytes": values.get("SwapTotal", 0),
        "swap_free_bytes": min(values.get("SwapFree", 0), values.get("SwapTotal", 0)),
    }


def hundredths(word):
    whole, _, fraction = word.partition(".")
    if not whole.isdigit() or (fraction and not fraction.isdigit()):
        raise Refused("%r is not a load" % word)
    fraction = (fraction + "00")[:2]
    return int(whole) * 100 + int(fraction)


def load():
    words = read("proc", "loadavg").split()
    if len(words) < 3:
        raise Refused("/proc/loadavg is short")
    return [hundredths(word) for word in words[:3]]


def uptime():
    return int(float(read("proc", "uptime").split()[0]))


def since_boot():
    """Seconds since the machine started, to the hundredth: when a look was taken, on the clock a process's start is told by."""
    return float(read("proc", "uptime").split()[0])


def boot():
    """This boot's own id (the kernel's): a previous run's counters are of this boot only when its id is this one."""
    try:
        text = read("proc", "sys", "kernel", "random", "boot_id").strip()
        return text if BOOT_ID.match(text) else None
    except OSError:
        return None


def network():
    """The bytes received and sent by the interface of the default route, or None when it cannot be told."""
    try:
        interface = None
        for line in read("proc", "net", "route").splitlines()[1:]:
            words = line.split()
            if len(words) > 1 and words[1] == "00000000" and INTERFACE.match(words[0]):
                interface = words[0]
                break
        if interface is None:
            return None
        for line in read("proc", "net", "dev").splitlines()[2:]:
            name, _, rest = line.partition(":")
            if name.strip() == interface:
                words = rest.split()
                return {"interface": interface, "rx": int(words[0]), "tx": int(words[8])}
    except (OSError, ValueError, IndexError):
        pass
    return None


def disk_io():
    """Bytes read and written by the whole disks, or None when there is none to read."""
    try:
        read_sectors = written_sectors = 0
        seen = False
        for line in read("proc", "diskstats").splitlines():
            words = line.split()
            if len(words) > 9 and WHOLE_DISK.match(words[2]):
                read_sectors += int(words[5])
                written_sectors += int(words[9])
                seen = True
        if seen:
            return {"read": read_sectors * SECTOR, "written": written_sectors * SECTOR}
    except (OSError, ValueError):
        pass
    return None


def containers():
    """Every container docker knows — its id, name and state — or None when docker could not be asked in time."""
    try:
        answer = subprocess.run(
            ["docker", "ps", "-a", "--no-trunc", "--format", "{{.ID}}\t{{.Names}}\t{{.State}}"],
            capture_output=True, text=True, timeout=DOCKER_SECONDS)
    except (OSError, subprocess.TimeoutExpired):
        return None
    if answer.returncode != 0:
        return None
    found = {}
    for line in answer.stdout.splitlines():
        words = line.split("\t")
        if len(words) != 3 or not CONTAINER_ID.match(words[0]) or not CONTAINER_NAME.match(words[1]):
            continue
        state = words[2] if words[2] in CONTAINER_STATES else "dead"
        found[words[0]] = {"name": words[1], "state": state}
    if len(found) > MOST_CONTAINERS:
        # docker lists the newest first: past the bound, the running ones are kept, never the services that run for stopped leftovers.
        ranked = sorted(found.items(), key=lambda item: item[1]["state"] not in RUNNING_STATES)
        found = dict(ranked[:MOST_CONTAINERS])
    return found


def cgroup(identity):
    """A container's CPU time (µs) and its memory as docker counts it (current less the inactive file cache), or None."""
    scope = ("sys", "fs", "cgroup", "system.slice", "docker-%s.scope" % identity)
    try:
        usage = None
        for line in read(*scope, "cpu.stat").splitlines():
            words = line.split()
            if len(words) == 2 and words[0] == "usage_usec":
                usage = int(words[1])
        current = int(read(*scope, "memory.current").strip())
        inactive = 0
        for line in read(*scope, "memory.stat").splitlines():
            words = line.split()
            if len(words) == 2 and words[0] == "inactive_file":
                inactive = int(words[1])
        if usage is None:
            return None
        return {"usage_usec": usage, "memory": max(current - inactive, 0)}
    except (OSError, ValueError):
        return None


def name_of(stat):
    """A process's name as the kernel keeps it (comm, 15 bytes at most), printable: between the first '(' and the last ')'."""
    opening, closing = stat.find("("), stat.rfind(")")
    if opening < 0 or closing < opening:
        return None, None
    name = "".join(c if " " <= c <= "~" else "?" for c in stat[opening + 1:closing])[:PROCESS_NAME_LENGTH]
    return (name or "?"), stat[closing + 2:].split()


def processes():
    """Every process: its name, CPU time (ticks), private memory (bytes) and container id; how many there are, and the zombies among
    them. Private memory is what it alone holds (statm's resident less its shared pages): Postgres's backends each map the shared
    buffers, and counted whole each would seem to hold gigabytes."""
    found, count, zombies = {}, 0, 0
    for entry in os.listdir(path("proc")):
        if not PID.match(entry):
            continue
        try:
            name, fields = name_of(read("proc", entry, "stat"))
            if name is None or len(fields) < 22:
                continue
            state = fields[0]
            ticks = int(fields[11]) + int(fields[12])
            started = int(fields[19])
            pages = read("proc", entry, "statm").split()
            private = max(int(pages[1]) - int(pages[2]), 0) * PAGE
            identity = None
            match = SCOPE.search(read("proc", entry, "cgroup"))
            if match:
                identity = match.group(1)
        except (OSError, ValueError, IndexError):
            continue  # gone since it was listed
        count += 1
        if state == "Z":
            zombies += 1
        found["%s:%d" % (entry, started)] = {"name": name, "ticks": ticks, "started": started, "memory": private, "container": identity}
    return {"count": count, "zombies": zombies, "each": found}


def look(listed):
    """One look at the machine's counters; `listed` is what docker said (None: not asked in time)."""
    return {
        "cpu": cpu(),
        "network": network(),
        "disk": disk_io(),
        "containers": None if listed is None else {identity: cgroup(identity) for identity, c in listed.items()
                                                  if c["state"] in RUNNING_STATES},
        "processes": processes(),
        "uptime": since_boot(),
    }


# --------------------------------------------------------------------------------------------------------------------------------------
# Two looks, the seconds between them and what docker said: the sample.
# --------------------------------------------------------------------------------------------------------------------------------------

def per_second(after, before, seconds):
    return int((after - before) / seconds)


class WentBack(ValueError):
    """The machine's own CPU counters are lower than the previous look's: not the same machine's run of time."""


def sample(before, after, seconds, listed, steady, taken_at_ms):
    """The object the worker reads. `steady` holds what one look tells: memory, load, uptime."""
    cores = after["cpu"]["cores"]
    most = cores * 1000
    spent = after["cpu"]["total"] - before["cpu"]["total"]
    if spent < 0:
        raise WentBack("the CPU counters went back")
    busy = after["cpu"]["busy"] - before["cpu"]["busy"]
    cpu_milli = min(max(int(busy * most / spent), 0), most) if spent > 0 else 0

    # A counter that went back (an interface reset, a disk gone) says nothing of the window: the group is not measured.
    net = None
    a, b = after["network"], before.get("network")
    if a and b and a["interface"] == b["interface"] and a["rx"] >= b["rx"] and a["tx"] >= b["tx"]:
        net = {"interface": a["interface"], "rx_bytes_per_second": per_second(a["rx"], b["rx"], seconds),
               "tx_bytes_per_second": per_second(a["tx"], b["tx"], seconds)}
    io = None
    a, b = after["disk"], before.get("disk")
    if a and b and a["read"] >= b["read"] and a["written"] >= b["written"]:
        io = {"read_bytes_per_second": per_second(a["read"], b["read"], seconds),
              "write_bytes_per_second": per_second(a["written"], b["written"], seconds)}

    names = {} if listed is None else {identity: c["name"] for identity, c in listed.items()}
    shown = None
    if listed is not None and after["containers"] is not None:
        shown = []
        earlier = before.get("containers") or {}
        for identity, c in listed.items():
            now = after["containers"].get(identity)
            then = earlier.get(identity)
            cpu_of = None
            # A container restarted under the same id has a new cgroup, its counter from 0: not measured this minute, never 0.
            if now is not None and then is not None and now["usage_usec"] >= then["usage_usec"]:
                cpu_of = min(int((now["usage_usec"] - then["usage_usec"]) * 1000 / (seconds * 1e6)), most)
            shown.append({"name": c["name"], "state": c["state"], "cpu_milli": cpu_of,
                          "memory_bytes": None if now is None else now["memory"]})
        shown.sort(key=lambda c: (-(c["cpu_milli"] or 0), -(c["memory_bytes"] or 0), c["name"]))

    # The processes of one name in one container are one line: Postgres's dozen backends, Chrome's renderers.
    groups = {}
    earlier = before["processes"]["each"]
    started_after = before.get("uptime")
    for key, p in after["processes"]["each"].items():
        then = earlier.get(key)
        if then is not None:
            ticks = max(p["ticks"] - then["ticks"], 0)
        elif started_after is not None and p["started"] / TICKS >= started_after:
            # Started within the window: all of its time is the window's (Chrome's renderers come and go).
            ticks = p["ticks"]
        else:
            ticks = 0
        container = names.get(p["container"])
        group = groups.setdefault((p["name"], container), {"name": p["name"], "container": container, "count": 0, "ticks": 0, "memory_bytes": 0})
        group["count"] += 1
        group["ticks"] += ticks
        group["memory_bytes"] += p["memory"]
    each = [{"name": g["name"], "container": g["container"], "count": g["count"],
             "cpu_milli": min(int(g["ticks"] * 1000 / (TICKS * seconds)), most), "memory_bytes": g["memory_bytes"]} for g in groups.values()]
    busiest = sorted(each, key=lambda p: (-p["cpu_milli"], -p["memory_bytes"], p["name"]))[:TOP]
    largest = sorted(each, key=lambda p: (-p["memory_bytes"], -p["cpu_milli"], p["name"]))[:TOP]
    top = busiest + [p for p in largest if p not in busiest]
    top.sort(key=lambda p: (-p["cpu_milli"], -p["memory_bytes"], p["name"]))

    return {
        "taken_at_ms": taken_at_ms,
        "window_ms": int(seconds * 1000),
        "cores": cores,
        "cpu_milli": cpu_milli,
        "memory_bytes": steady["memory_bytes"],
        "memory_available_bytes": steady["memory_available_bytes"],
        "swap_bytes": steady["swap_bytes"],
        "swap_free_bytes": steady["swap_free_bytes"],
        "load_hundredths": steady["load"],
        "uptime_seconds": steady["uptime"],
        "processes": after["processes"]["count"],
        "zombies": after["processes"]["zombies"],
        "network": net,
        "disk_io": io,
        "containers": shown,
        "top": top,
    }


# --------------------------------------------------------------------------------------------------------------------------------------
# The run.
# --------------------------------------------------------------------------------------------------------------------------------------

def say(words):
    print("host-sample: %s" % words, file=sys.stderr)


def write_atomically(target, text):
    """The whole file or none: written beside it under a dot name, then renamed over it — the worker never reads half a sample."""
    directory, name = os.path.split(target)
    temporary = os.path.join(directory, ".%s.tmp" % name)
    descriptor = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o644)
    try:
        with os.fdopen(descriptor, "w", encoding="ascii") as stream:
            stream.write(text)
        os.chmod(temporary, 0o644)
        os.replace(temporary, target)
    except BaseException:
        try:
            os.unlink(temporary)
        except OSError:
            pass
        raise


def prune(now_ms):
    """The samples older than an hour go, the oldest beyond MOST_FILES too, and a half-written one left by a run that died."""
    try:
        entries = os.listdir(SAMPLES)
    except OSError:
        return
    kept = []
    for entry in entries:
        match = SAMPLE_FILE.match(entry)
        full = os.path.join(SAMPLES, entry)
        try:
            if match:
                if int(match.group(1)) < now_ms - KEEP_MS:
                    os.unlink(full)
                else:
                    kept.append((int(match.group(1)), full))
            elif entry.startswith(".") and entry.endswith(".tmp") and os.path.getmtime(full) < now_ms / 1000 - 600:
                os.unlink(full)
        except OSError:
            pass
    kept.sort()
    for _, full in kept[:max(len(kept) - MOST_FILES, 0)]:
        try:
            os.unlink(full)
        except OSError:
            pass


def previous(boot_id):
    """The look the previous run left and the seconds since, when it is of this boot (the kernel's boot id), of this script's format, and
    taken between STATE_LEAST_SECONDS and five minutes ago; else None."""
    if boot_id is None:
        return None
    try:
        with open(STATE, "r", encoding="ascii") as stream:
            state = json.load(stream)
        seconds = time.monotonic() - state["monotonic"]
        if state["format"] == STATE_FORMAT and state["boot"] == boot_id and STATE_LEAST_SECONDS <= seconds <= STATE_KEPT_SECONDS:
            return state["look"], seconds
    except (OSError, ValueError, KeyError, TypeError):
        pass
    return None


def out_of_time(signum, frame):
    raise OutOfTime()


def steady():
    """What one look tells: memory, swap, load and uptime."""
    return {**memory(), "load": load(), "uptime": uptime()}


def measure(printing):
    """The sample, the look it ends on (the next run's start) and this boot's id."""
    listed = containers()
    boot_id = boot()
    earlier = None if printing else previous(boot_id)
    after = None
    if earlier is not None:
        before, seconds = earlier
        after = look(listed)
        now = steady()
        try:
            return sample(before, after, seconds, listed, now, int(time.time() * 1000)), after, boot_id
        except (KeyError, TypeError, ValueError, ZeroDivisionError, AttributeError):
            pass  # a state it cannot read after all, or counters that went back: measured over one second, from the look just taken
    before = after if after is not None else look(listed)
    started = time.monotonic()
    time.sleep(WINDOW_SECONDS)
    after = look(listed)
    seconds = time.monotonic() - started
    now = steady()
    return sample(before, after, seconds, listed, now, int(time.time() * 1000)), after, boot_id


def main(arguments):
    if arguments not in ([], ["--print"]):
        say("usage: host-sample.py [--print]")
        return 2
    printing = arguments == ["--print"]
    signal.signal(signal.SIGALRM, out_of_time)
    signal.alarm(MOST_SECONDS)
    try:
        if printing:
            print(json.dumps(measure(True)[0], separators=(",", ":")))
            return 0

        os.makedirs(STATE_DIR, exist_ok=True)
        with open(LOCK, "a") as lock:
            try:
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            except BlockingIOError:
                say("skipped: the previous run still holds the lock")
                return 1
            return locked_run()
    except OutOfTime:
        say("no sample: the run took more than %d s" % MOST_SECONDS)
        return 2
    except Refused as error:
        say("no sample: %s" % error)
        return 2
    except Exception as error:  # noqa: BLE001 — a cron line says what stopped it, in one line, and the next minute tries again
        say("no sample: %s" % type(error).__name__)
        return 2
    finally:
        signal.alarm(0)


def locked_run():
    """Under the sampler's own lock: the sample, the state the next run starts from, the sample's file, the old files gone. Exit 0 once
    the sample is written, 2 when it could not be (dropped: said, nothing else touched)."""
    found, after, boot_id = measure(False)
    try:
        write_atomically(STATE, json.dumps({"format": STATE_FORMAT, "monotonic": time.monotonic(), "boot": boot_id, "look": after},
                                           separators=(",", ":")))
    except OSError as error:
        say("the state could not be written (%s): the next run measures over one second" % (error.strerror or type(error).__name__))

    written = 0
    try:
        os.makedirs(SAMPLES, mode=0o755, exist_ok=True)
        write_atomically(os.path.join(SAMPLES, "sample-%013d.json" % found["taken_at_ms"]), json.dumps(found, separators=(",", ":")))
    except OSError as error:
        say("no sample: it could not be written (%s)" % (error.strerror or type(error).__name__))
        written = 2
    prune(found["taken_at_ms"])
    return written


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
