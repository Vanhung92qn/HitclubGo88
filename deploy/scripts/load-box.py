#!/usr/bin/env python3
"""What the BOX was during a load run (deploy/scripts/load.sh) — the machine under the run, not our code — written to
box.json in the run's directory, where the summary (load-summary.py) and the verdict (load-verdict.py) read it:

  - the host's CPU by window, from the counters of /proc/stat the run's sampler wrote into stats.jsonl with every
    sample: user, system, iowait, idle and STEAL as shares of all CPUs, and each CPU's own. The VPS is a guest: the
    hypervisor takes cycles from it (steal), and nothing else a run records says how many — two runs of the same commit
    then differ in every latency, and neither can be held to a target (V16 runs 3, 4 and 5: the same frames, Caddy at
    106, 128 and 179 % CPU). A window is two consecutive samples; the counters are the kernel's own, so a sampler that
    stopped and started leaves a longer window, not a wrong one — and a window whose counters went backwards (the host
    restarted, a counter wrapped) is dropped and counted, never guessed;
  - a reference that does not depend on our code at all, to lay two runs side by side: Caddy's and the generator's CPU
    per thousand frames in the hold (neither changes with a commit of the game host's);
  - whether the run was PINNED (load.sh --pin), with its cpusets — a pinned run is never compared with an unpinned one;
  - a pinned run's slow statements, from PostgreSQL's own log: counted by kind — the first two words of a statement
    (COMMIT, INSERT INTO, SELECT …), never more of its text — with their durations, and how many fell in the hold and in
    its bet lines (the game host's five-second metrics lines in which it confirmed bets).

    load-box.py record <run directory>
        writes <run directory>/box.json from its stats.jsonl, report.json and metrics.log — and pin.json and slow.json
        when the run left them — and prints nothing
    load-box.py slow <report.json> <metrics.log> <threshold ms>
        PostgreSQL's log on stdin; the count by kind on stdout, one JSON document. Nothing of a statement beyond its
        first two words leaves this process, and no line of the log is written anywhere
    load-box.py cpus <set>
        how many CPUs a set names (0-2: 3; 0,4-7: 5); exit 2 for what is no set

Standard library only."""
import json
import math
import pathlib
import re
import sys
from datetime import datetime, timedelta, timezone

# The fields of a /proc/stat line the sampler writes, in the kernel's order (proc(5)); guest time is inside user already.
FIELDS = ("user", "nice", "system", "idle", "iowait", "irq", "softirq", "steal")
# Above either, a run's latencies are the box's as much as the code's: the average steal of the hold, or one window's.
STEAL_AVERAGE_PERCENT = 1.0
STEAL_WINDOW_PERCENT = 5.0
# A pinned run's driving side — the generator and Caddy — this busy on its own cores has no headroom left: what the
# generator timed carries its own queueing.
DRIVERS_BUSY_PERCENT = 90.0
# The game host's timing a bet line is told by.
BET_TIMING = "taixiu.bet.confirm"
# A duration line of PostgreSQL's log under the image's log_line_prefix ('%m [%p] '): when, how long, which step of the
# protocol, and the statement's first line.
DURATION = re.compile(
    r"^(?P<at>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}) (?P<zone>\S+) \[\d+\] LOG:\s+duration: (?P<ms>\d+(?:\.\d+)?) ms"
    r"(?:\s+(?P<step>statement|parse|bind|execute)(?: [^:]*)?:[ \t]?(?P<text>.*))?$")
# A statement's bind parameters, were they logged (log_parameter_max_length above 0): counted, never read.
PARAMETERS = re.compile(r"^\d{4}-\d\d-\d\d \S+ \S+ \[\d+\] DETAIL:\s+[Pp]arameters:")
# The second word of a kind: a name — a keyword, a table, a column — and nothing a value could be.
NAME = re.compile(r'^[A-Za-z_"][A-Za-z0-9_."]*')


def when(text):
    """ISO 8601; .NET writes 7 fractional digits, Python reads at most 6."""
    return datetime.fromisoformat(re.sub(r"(\.\d{6})\d+", r"\1", text.strip().replace("Z", "+00:00")))


def percentile(values, share):
    """Nearest rank: the smallest value with that share of the values at or under it."""
    ordered = sorted(values)
    return ordered[max(int(math.ceil(share * len(ordered))) - 1, 0)] if ordered else None


def rounded(value, digits=2):
    return None if value is None else round(value, digits)


# --- the host's CPU -----------------------------------------------------------------------------------------------------
def proc_stat_samples(samples):
    """The sampler's readings of /proc/stat, in the order taken: (instant, {cpu name: counters})."""
    readings = []
    for sample in samples:
        counters = sample.get("proc_stat")
        if not isinstance(counters, dict) or not isinstance(counters.get("cpu"), list):
            continue
        usable = {name: values for name, values in counters.items()
                  if isinstance(values, list) and len(values) == len(FIELDS) and all(isinstance(v, (int, float)) and not isinstance(v, bool) for v in values)}
        if "cpu" in usable:
            try:
                readings.append((when(sample["at"]), usable))
            except (KeyError, ValueError):
                continue
    return readings


def shares(before, after):
    """What one CPU line did between two readings, as shares of its time in percent — or None when a counter went
    backwards or no time passed on it: such a window says nothing."""
    deltas = [b - a for a, b in zip(before, after)]
    whole = sum(deltas)
    if whole <= 0 or any(delta < 0 for delta in deltas):
        return None
    of = dict(zip(FIELDS, deltas))
    percent = lambda *names: 100.0 * sum(of[name] for name in names) / whole
    return {"user": percent("user", "nice"), "system": percent("system", "irq", "softirq"), "iowait": percent("iowait"),
            "idle": percent("idle"), "steal": percent("steal"), "ticks": whole, "busy": 100.0 - percent("idle", "iowait")}


def windows_of(readings):
    """(windows, dropped): each pair of consecutive readings as {"from", "to", "cpus": {name: shares}} — dropped, and
    counted, when the box's own line went backwards."""
    windows, dropped = [], 0
    for (start, before), (end, after) in zip(readings, readings[1:]):
        whole = shares(before["cpu"], after["cpu"])
        if whole is None:
            dropped += 1
            continue
        cpus = {"cpu": whole}
        for name in after:
            if name != "cpu" and name in before:
                one = shares(before[name], after[name])
                if one is not None:
                    cpus[name] = one
        windows.append({"from": start, "to": end, "cpus": cpus})
    return windows, dropped


def cpu_number(name):
    return int(name[3:]) if name[3:].isdigit() else -1


def usage(windows, start, end):
    """The box between two instants, from the windows that lie wholly inside: each share averaged over their time (the
    counters' own sums, so a long window weighs what it lasted), steal also at its p99 and its worst window, and each
    CPU's steal and how busy it was."""
    inside = [w for w in windows if start <= w["from"] and w["to"] <= end]
    if not inside:
        return {"windows": 0}

    def average(name, field):
        mine = [w["cpus"][name] for w in inside if name in w["cpus"]]
        ticks = sum(one["ticks"] for one in mine)
        return sum(one[field] * one["ticks"] for one in mine) / ticks if ticks else None

    steals = [w["cpus"]["cpu"]["steal"] for w in inside]
    names = sorted({name for w in inside for name in w["cpus"] if name != "cpu"}, key=cpu_number)
    per_cpu = {}
    for name in names:
        mine = [w["cpus"][name] for w in inside if name in w["cpus"]]
        per_cpu[name] = {"steal": rounded(average(name, "steal")), "stealMax": rounded(max(one["steal"] for one in mine)),
                         "busy": rounded(average(name, "busy")), "busyMax": rounded(max(one["busy"] for one in mine))}
    return {"windows": len(inside), "from": inside[0]["from"].isoformat(), "to": inside[-1]["to"].isoformat(),
            "user": rounded(average("cpu", "user")), "system": rounded(average("cpu", "system")), "iowait": rounded(average("cpu", "iowait")),
            "idle": rounded(average("cpu", "idle")),
            "steal": {"avg": rounded(average("cpu", "steal")), "p99": rounded(percentile(steals, 0.99)), "max": rounded(max(steals))},
            "perCpu": per_cpu}


def stolen(of):
    """Whether the box was stolen from over a period: by its average, or in any one window."""
    steal = (of or {}).get("steal")
    return bool(steal) and (steal["avg"] > STEAL_AVERAGE_PERCENT or steal["max"] > STEAL_WINDOW_PERCENT)


def cpus_of(text):
    """The CPUs a set names (0-2 -> [0, 1, 2]; 0,4-7), or None for what is no set."""
    numbers = []
    if not isinstance(text, str) or not re.fullmatch(r"\d+(-\d+)?(,\d+(-\d+)?)*", text):
        return None
    for part in text.split(","):
        first, _, last = part.partition("-")
        first, last = int(first), int(last or first)
        if last < first:
            return None
        numbers.extend(range(first, last + 1))
    return sorted(set(numbers))


def side(of, cpus):
    """A pinned side's own cores over a period: how busy they were and what was stolen from them, cores averaged."""
    mine = [of["perCpu"]["cpu%d" % number] for number in cpus if "cpu%d" % number in (of.get("perCpu") or {})]
    if not mine or len(mine) != len(cpus):
        return None
    mean = lambda field: rounded(sum(one[field] for one in mine) / len(mine))
    return {"busy": mean("busy"), "busyMax": rounded(max(one["busyMax"] for one in mine)), "steal": mean("steal"),
            "stealMax": rounded(max(one["stealMax"] for one in mine))}


# --- the reference ------------------------------------------------------------------------------------------------------
def metrics_lines(path):
    """The game hosts' metrics lines: (end of the interval a line covers, its snapshot)."""
    lines = []
    try:
        raw_lines = pathlib.Path(path).read_text(encoding="utf-8").splitlines()
    except OSError:
        return lines
    for raw in raw_lines:
        if not raw.strip():
            continue
        try:
            entry = json.loads(raw)
            message = entry["Message"]
            lines.append((when(entry["Timestamp"]), json.loads(message[message.find("{"):])))
        except (ValueError, KeyError, TypeError):
            continue
    return lines


def reference(samples, lines, start, end):
    """Caddy's and the generator's CPU per thousand frames between two instants: their containers' CPU as docker stats
    sampled it, over the frames every game host read and sent then (its metrics lines). None for what was not there."""
    seconds = (end - start).total_seconds()
    frames = sum(value for at, snapshot in lines if start < at <= end for key, value in snapshot.get("counts", {}).items()
                 if key.startswith(("realtime.frames.received|", "realtime.frames.sent|")))
    per_second = frames / seconds if seconds > 0 else 0
    found = {"framesPerSecond": rounded(per_second, 1)}
    for role, marker in (("caddy", "-caddy-"), ("generator", "-loadgen-")):
        cpu = []
        for sample in samples:
            if marker not in str(sample.get("Name", "")):
                continue
            try:
                if start <= when(sample["at"]) <= end:
                    cpu.append(float(str(sample["CPUPerc"]).rstrip("%")))
            except (KeyError, ValueError):
                continue
        average = sum(cpu) / len(cpu) if cpu else None
        # cpu % of one core is that many hundredths of a CPU-second a second; over the frames of that second, in ms a thousand.
        found[role] = {"cpuPercent": rounded(average, 1),
                       "cpuMsPerThousandFrames": rounded(average * 10_000 / per_second) if average is not None and per_second > 0 else None}
    return found


# --- PostgreSQL's slow statements ---------------------------------------------------------------------------------------
def kind_of(step, words):
    """A statement's kind: its first two words — the verb, and the name after it when it is one. Never a value: a word
    that is no name (a number, a quoted text, a placeholder) is told as "..."."""
    if not words:
        return "(no text)"
    verb = words[0].upper() if re.fullmatch(r"[A-Za-z]+", words[0]) else "?"
    kind = verb
    if len(words) > 1:
        name = NAME.match(words[1])
        kind = "%s %s" % (verb, name.group(0) if name else "...")
    return kind if step in (None, "execute", "statement") else "%s [%s]" % (kind, step)


def slow(log, hold, bet_lines, threshold):
    """PostgreSQL's log, line by line, as the count of its duration lines by kind. hold: (start, end) or None. bet_lines:
    the intervals (start, end] of the hold's lines in which the game host confirmed bets."""
    entries = []
    parameter_lines = 0
    open_entry = None
    for raw in log:
        line = raw.rstrip("\r\n")
        if open_entry is not None and line.startswith("\t"):
            # The statement goes on: only to find its first two words, when its first line had fewer.
            if len(open_entry["words"]) < 2:
                open_entry["words"].extend(line.split()[:2 - len(open_entry["words"])])
            continue
        open_entry = None
        if PARAMETERS.match(line):
            parameter_lines += 1
            continue
        match = DURATION.match(line)
        if not match:
            continue
        at = None
        if match.group("zone") in ("UTC", "GMT"):
            at = datetime.strptime(match.group("at"), "%Y-%m-%d %H:%M:%S.%f").replace(tzinfo=timezone.utc)
        open_entry = {"at": at, "ms": float(match.group("ms")), "step": match.group("step"), "words": (match.group("text") or "").split()[:2]}
        entries.append(open_entry)

    by_kind = {}
    for entry in entries:
        by_kind.setdefault(kind_of(entry["step"], entry["words"]), []).append(entry["ms"])

    def durations(values):
        return {"count": len(values), "p50": rounded(percentile(values, 0.5), 1), "p99": rounded(percentile(values, 0.99), 1),
                "max": rounded(max(values), 1) if values else None}

    timed = [entry for entry in entries if entry["at"] is not None]
    in_hold = [entry for entry in timed if hold and hold[0] <= entry["at"] <= hold[1]]
    in_bet_lines = [entry for entry in in_hold if any(start < entry["at"] <= end for start, end in bet_lines)]
    return {"thresholdMs": threshold, "all": durations([entry["ms"] for entry in entries]),
            "byKind": [dict({"kind": kind}, **durations(values)) for kind, values in sorted(by_kind.items(), key=lambda item: (-len(item[1]), item[0]))],
            "untimed": len(entries) - len(timed), "inHold": len(in_hold) if hold else None,
            "inBetLines": len(in_bet_lines) if hold else None, "betLines": len(bet_lines) if hold else None,
            "parameterLines": parameter_lines}


def hold_of(report):
    """The hold of the run's last step, as (phase, start, end) — or None: the run did not get there."""
    measured = [phase for phase in report.get("phases", []) if phase.get("name") != "shutdown"]
    if not measured or not str(measured[-1].get("name", "")).startswith("hold-"):
        return None
    try:
        return measured[-1], when(measured[-1]["startedAt"]), when(measured[-1]["endedAt"])
    except (KeyError, ValueError):
        return None


def bet_lines_of(lines, start, end):
    """The intervals of the metrics lines, ended inside the hold, in which a game host confirmed bets."""
    return [(at - timedelta(seconds=snapshot.get("seconds") or 0), at) for at, snapshot in lines
            if start < at <= end and ((snapshot.get("timings") or {}).get(BET_TIMING) or {}).get("count")]


# --- what is said of it ---------------------------------------------------------------------------------------------------
STOLEN = "THE BOX WAS STOLEN FROM during this run"


def said(value, form="%.2f"):
    return "?" if value is None else form % value


def notes_of(box):
    """The box in sentences, written ONCE: the summary prints them and the verdict notes them, word for word. ASCII."""
    notes = []
    hold = box.get("hold")
    if hold is None:
        notes.append("the box: the run did not reach the hold of its last step - nothing is said of the box over it")
    elif not hold.get("windows"):
        notes.append("the box: its CPU was NOT recorded over the hold (no two readings of /proc/stat inside it; %d in all, %d window(s) dropped): "
                     "nothing says whether the box was stolen from" % (box.get("samples") or 0, box.get("dropped") or 0))
    else:
        steal = hold["steal"]
        notes.append("the box over %s (host /proc/stat, %s CPUs, %d windows%s): cpu user %s %% system %s %% iowait %s %% idle %s %%; "
                     "steal avg %s %% p99 %s %% max %s %%"
                     % (hold.get("name"), box.get("cpus"), hold["windows"],
                        "; %d dropped in the run: their counters went backwards" % box["dropped"] if box.get("dropped") else "",
                        said(hold["user"], "%.1f"), said(hold["system"], "%.1f"), said(hold["iowait"], "%.1f"), said(hold["idle"], "%.1f"),
                        said(steal["avg"]), said(steal["p99"]), said(steal["max"])))
        per_cpu = hold.get("perCpu") or {}
        if per_cpu:
            notes.append("the box, each CPU over the hold - steal avg (worst window) / busy avg: " + "  ".join(
                "%s %s %% (%s %%) / %s %%" % (name, said(one["steal"]), said(one["stealMax"]), said(one["busy"], "%.0f"))
                for name, one in sorted(per_cpu.items(), key=lambda item: cpu_number(item[0]))))
    if hold is not None:
        found = hold.get("reference") or {}
        caddy, generator = found.get("caddy") or {}, found.get("generator") or {}
        notes.append("the box's reference over the hold (no line of ours in it): Caddy %s ms of CPU per 1,000 frames (cpu avg %s %%), the generator "
                     "%s ms (cpu avg %s %%), at %s frames a second through the game host"
                     % (said(caddy.get("cpuMsPerThousandFrames")), said(caddy.get("cpuPercent"), "%.1f"), said(generator.get("cpuMsPerThousandFrames")),
                        said(generator.get("cpuPercent"), "%.1f"), said(found.get("framesPerSecond"), "%.0f")))
        if hold.get("stolen"):
            notes.append("%s (steal avg %s %% over the hold, worst window %s %%; the bounds: %g %% on average, %g %% in a window): its latency "
                         "numbers are not comparable with another run's"
                         % (STOLEN, said(hold["steal"]["avg"]), said(hold["steal"]["max"]), STEAL_AVERAGE_PERCENT, STEAL_WINDOW_PERCENT))
    if box.get("pinned"):
        sets = box.get("cpusets") or {}
        sides = (hold or {}).get("sides") or {}

        def side_said(name):
            one = sides.get(name)
            return "" if not one else " (busy avg %s %%, its worst core's worst window %s %%; steal avg %s %%)" % (
                said(one["busy"], "%.0f"), said(one["busyMax"], "%.0f"), said(one["steal"]))
        notes.append("PINNED run: the generator and Caddy on CPUs %s%s, the game host and PostgreSQL on CPUs %s%s - its numbers are never to be "
                     "compared with an unpinned run's. Production runs on the same machine, on every CPU: a pin reserves nothing"
                     % (sets.get("drivers"), side_said("drivers"), sets.get("served"), side_said("served")))
        drivers = sides.get("drivers")
        if drivers and drivers["busy"] is not None and drivers["busy"] >= DRIVERS_BUSY_PERCENT:
            notes.append("CAVEAT the driving side had no headroom: the generator's and Caddy's cores were %s %% busy over the hold (%g %% and more): "
                         "what the generator timed carries its own queueing - read the game host's own timings"
                         % (said(drivers["busy"], "%.0f"), DRIVERS_BUSY_PERCENT))
        if box.get("generatorPinned") is not True:
            notes.append("CAVEAT the generator's container was NOT pinned (pin.log): it ran on every CPU, the served side's among them")
        back = box.get("putBack")
        if isinstance(back, dict) and all(back.get(name) is True for name in ("cpusets", "postgres", "runtime")):
            notes.append("the pin was put back: the cpusets, the runtime role's log settings, the runtime settings")
        else:
            notes.append("WARNING the pin was NOT put back whole: %s (pin.log; the run's output says what to do by hand)" % json.dumps(back, sort_keys=True))
        slow_statements = box.get("slowStatements")
        if not isinstance(slow_statements, dict):
            notes.append("slow statements: PostgreSQL's log was not read (pin.log)")
        else:
            everything = slow_statements.get("all") or {}
            notes.append("slow statements (PostgreSQL's log from %s ms; the runtime role's sessions opened for the run - the game host's, every one): "
                         "%s in the run, p50 %s p99 %s max %s ms; %s in the hold, %s of them in its bet lines (%s five-second lines in which the host "
                         "confirmed bets)%s"
                         % (slow_statements.get("thresholdMs"), everything.get("count"), said(everything.get("p50"), "%.1f"),
                            said(everything.get("p99"), "%.1f"), said(everything.get("max"), "%.1f"), slow_statements.get("inHold"),
                            slow_statements.get("inBetLines"), slow_statements.get("betLines"),
                            "; %s without an instant (a log not in UTC)" % slow_statements["untimed"] if slow_statements.get("untimed") else ""))
            kinds = slow_statements.get("byKind") or []
            if kinds:
                notes.append("slow statements by kind (a statement's first two words, never more): " + "; ".join(
                    "%s %s (p50 %s p99 %s max %s ms)" % (one.get("kind"), one.get("count"), said(one.get("p50"), "%.1f"), said(one.get("p99"), "%.1f"),
                                                         said(one.get("max"), "%.1f")) for one in kinds))
            if slow_statements.get("parameterLines"):
                notes.append("WARNING PostgreSQL logged the parameters of %s statement(s) during the run (log_parameter_max_length was not 0 for "
                             "their session): none was read into this report, and the database's own log holds them" % slow_statements["parameterLines"])
    return [note.encode("ascii", "replace").decode("ascii") for note in notes]


# --- the commands -------------------------------------------------------------------------------------------------------
def read_json(path):
    try:
        return json.loads(pathlib.Path(path).read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return None


def record(directory):
    directory = pathlib.Path(directory)
    samples = []
    try:
        for line in (directory / "stats.jsonl").read_text(encoding="utf-8").splitlines():
            try:
                sample = json.loads(line)
            except ValueError:
                continue
            if isinstance(sample, dict):
                samples.append(sample)
    except OSError:
        pass
    report = read_json(directory / "report.json") or {}
    lines = metrics_lines(directory / "metrics.log")
    pin = read_json(directory / "pin.json") or {}
    if not isinstance(pin, dict):
        pin = {}
    readings = proc_stat_samples(samples)
    windows, dropped = windows_of(readings)
    box = {"cpus": len([name for name in readings[-1][1] if name != "cpu"]) if readings else None,
           "samples": len(readings), "windows": len(windows), "dropped": dropped,
           "bounds": {"stealAveragePercent": STEAL_AVERAGE_PERCENT, "stealWindowPercent": STEAL_WINDOW_PERCENT, "driversBusyPercent": DRIVERS_BUSY_PERCENT},
           "pinned": pin.get("pinned") is True, "cpusets": pin.get("cpusets") if pin.get("pinned") is True else None,
           "putBack": pin.get("putBack"), "generatorPinned": pin.get("generatorPinned"), "phases": {}, "hold": None,
           "slowStatements": read_json(directory / "slow.json")}
    for phase in report.get("phases", []):
        try:
            box["phases"][phase["name"]] = usage(windows, when(phase["startedAt"]), when(phase["endedAt"]))
        except (KeyError, ValueError):
            continue
    hold = hold_of(report)
    if hold is not None:
        phase, start, end = hold
        held = usage(windows, start, end)
        held["name"] = phase["name"]
        held["stolen"] = stolen(held)
        held["reference"] = reference(samples, lines, start, end)
        if box["pinned"] and held["windows"]:
            sets = box["cpusets"] or {}
            held["sides"] = {name: side(held, cpus_of(sets.get(name)) or []) for name in ("drivers", "served")}
        box["hold"] = held
    box["notes"] = notes_of(box)
    (directory / "box.json").write_text(json.dumps(box, indent=1, sort_keys=True) + "\n", encoding="utf-8", newline="\n")
    return 0


def slow_command(report_path, metrics_path, threshold):
    report = read_json(report_path) or {}
    hold = hold_of(report)
    lines = metrics_lines(metrics_path)
    bet_lines = bet_lines_of(lines, hold[1], hold[2]) if hold else []
    log = (raw.decode("utf-8", errors="replace") for raw in sys.stdin.buffer)
    counted = slow(log, (hold[1], hold[2]) if hold else None, bet_lines, threshold)
    sys.stdout.write(json.dumps(counted, sort_keys=True) + "\n")
    return 0


def main(arguments):
    if len(arguments) == 2 and arguments[0] == "record":
        return record(arguments[1])
    if len(arguments) == 4 and arguments[0] == "slow" and re.fullmatch(r"\d+", arguments[3]):
        return slow_command(arguments[1], arguments[2], int(arguments[3]))
    if len(arguments) == 2 and arguments[0] == "cpus":
        cpus = cpus_of(arguments[1])
        if cpus is None:
            sys.stderr.write("load-box.py: '%s' is no set of CPUs (0-2, 0,4-7)\n" % arguments[1])
            return 2
        print(len(cpus))
        return 0
    sys.stderr.write("usage: load-box.py record <run directory> | slow <report.json> <metrics.log> <threshold ms> | cpus <set>\n")
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
