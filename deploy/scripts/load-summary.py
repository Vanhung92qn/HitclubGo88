#!/usr/bin/env python3
"""Summary of a load run (deploy/scripts/load.sh): the generator's report per phase, next to what the containers did in
that phase (docker stats samples), the database connections, and what the game host itself measured (its metrics lines,
RealtimeMetricsLog). Memory per socket = (memory at the end of a hold minus the idle baseline sampled before the first
socket) / sockets logged in then. The game host's lines cover 5 s each: its "p99" is the worst 5-second p99 of the phase;
with both gamehost colours in the run (a switch), each colour's lines are shown apart. A reconnecting run also shows,
per phase, the sockets brought back (by the code they had ended with), the time that took, and the lobby balances kept.
With box.json (deploy/scripts/load-box.py), each phase also shows the BOX — the host's CPU and what the hypervisor stole
of it — and the summary ends with what the box was over the hold: its steal, a reference that does not depend on our
code, pinned or not; in load-box.py's own sentences, the ones the verdict notes.
Standard library only.
Usage: load-summary.py report.json stats.jsonl [metrics.log [box.json]]"""
import json
import re
import sys
from datetime import datetime

UNITS = {"B": 1 / 1048576, "KiB": 1 / 1024, "kB": 1 / 1024, "MiB": 1, "MB": 1, "GiB": 1024, "GB": 1024}


def mib(usage):
    """'123.4MiB / 4GiB' -> 123.4"""
    match = re.match(r"\s*([0-9.]+)\s*([A-Za-z]+)", usage)
    if not match or match.group(2) not in UNITS:
        raise ValueError("unreadable memory usage %r" % usage)
    return float(match.group(1)) * UNITS[match.group(2)]


def when(text):
    """ISO 8601; .NET writes 7 fractional digits, Python reads at most 6."""
    return datetime.fromisoformat(re.sub(r"(\.\d{6})\d+", r"\1", text.strip().replace("Z", "+00:00")))


def server_lines(path):
    """The game hosts' metrics lines — JSON console entries, each named with its container by load.sh — as
    (container, end of the interval it covers, snapshot)."""
    lines = []
    for raw in open(path, encoding="utf-8"):
        if raw.strip():
            entry = json.loads(raw)
            lines.append((entry.get("Container", "gamehost"), when(entry["Timestamp"]), json.loads(entry["State"]["Snapshot"])))
    return lines


def server_views(lines, start, end):
    """What each game host measured in a phase: the lines whose interval ended inside it, container by container."""
    containers = sorted({container for container, _, _ in lines})
    view = []
    for container in containers or ["gamehost"]:
        mine = [snapshot for name, at, snapshot in lines if name == container and start < at <= end]
        if len(containers) > 1:
            if not mine:
                continue
            view.append("    %s:" % container)
        view.extend(server_view(mine))
    return view or ["    gamehost: no metrics line in this phase"]


def server_view(mine):
    """One game host's lines of a phase."""
    if not mine:
        return ["    gamehost: no metrics line in this phase"]

    def total(prefix):
        return sum(value for snapshot in mine for key, value in snapshot["counts"].items() if key.startswith(prefix))

    def samples(prefix):
        return sum(timing["count"] for snapshot in mine for key, timing in snapshot["timings"].items() if key.startswith(prefix))

    def worst(prefix, field):
        values = [timing[field] for snapshot in mine for key, timing in snapshot["timings"].items()
                  if key.startswith(prefix) and timing[field] is not None]
        return "%.1f" % max(values) if values else "-"

    def tagged(prefix, skip=()):
        counts = {}
        for snapshot in mine:
            for key, value in snapshot["counts"].items():
                if key.startswith(prefix + "|") and value:
                    tag = key.split("|", 1)[1]
                    if tag not in skip:
                        counts[tag] = counts.get(tag, 0) + value
        return " ".join("%s=%d" % kv for kv in sorted(counts.items())) or "none"

    def deepest(name, field):
        values = [snapshot["sizes"][name][field] for snapshot in mine if name in snapshot.get("sizes", {})]
        return max(values) if values else 0

    seconds = sum(snapshot["seconds"] for snapshot in mine)
    last = mine[-1]["counts"]
    return [
        "    gamehost pong p99 %s ms max %s ms (%d)  frames in %.0f/s out %.0f/s (%.0f KiB/s)  send queue p99 %d max %d  "
        "logins %d p99 %s ms" % (
            worst("realtime.pong.duration", "p99"), worst("realtime.pong.duration", "max"), samples("realtime.pong.duration"),
            total("realtime.frames.received|") / seconds, total("realtime.frames.sent|") / seconds,
            total("realtime.bytes.sent") / 1024 / seconds,
            deepest("realtime.send.depth", "p99"), deepest("realtime.send.depth", "max"),
            samples("realtime.login.duration|"), worst("realtime.login.duration|", "p99")),
        "    gamehost db gate wait p99 %s ms max %s ms, in use max %d  gc pause %.0f ms gen2 %d heap after gc max %.0f MiB  "
        "cpu avg %.0f%% max %.0f%%  threads max %d  pool queue max %d" % (
            worst("realtime.db.gate.wait", "p99"), worst("realtime.db.gate.wait", "max"), max(s["gateInUse"] for s in mine),
            sum(s["gc"]["pauseMs"] for s in mine), sum(s["gc"]["gen2"] for s in mine), max(s["gc"]["heapAfterGcMb"] for s in mine),
            sum(s["cpuPercent"] for s in mine) / len(mine), max(s["cpuPercent"] for s in mine),
            max(s["threads"] for s in mine), max(s["threadPoolQueue"] for s in mine)),
        "    gamehost at the end: sockets %d, zones logged in %d  closes %s  openings refused %s" % (
            sum(v for k, v in last.items() if k.startswith("realtime.sockets|")),
            sum(v for k, v in last.items() if k.startswith("realtime.sessions|")),
            tagged("realtime.closes"), tagged("realtime.admissions", skip=("accepted",))),
    ]


def box_line(box, name):
    """The box in one phase (box.json): the host's CPU, all CPUs together, and the share the hypervisor took."""
    of = ((box or {}).get("phases") or {}).get(name) or {}
    if not of.get("windows"):
        return None
    steal = of["steal"]
    return "    box cpu user %.1f%% system %.1f%% iowait %.1f%% idle %.1f%%  steal avg %.2f%% p99 %.2f%% max %.2f%%  (%d windows of the host's /proc/stat)" % (
        of["user"], of["system"], of["iowait"], of["idle"], steal["avg"], steal["p99"], steal["max"], of["windows"])


def main(report_path, stats_path, metrics_path=None, box_path=None):
    box = None
    if box_path:
        try:
            box = json.load(open(box_path, encoding="utf-8"))
        except (OSError, ValueError):
            box = None
    report = json.load(open(report_path, encoding="utf-8"))
    samples = [json.loads(line) for line in open(stats_path, encoding="utf-8") if line.strip()]
    containers = [s for s in samples if "Name" in s]
    connections = [s for s in samples if "database_connections" in s]
    if not containers:
        raise SystemExit("no container sample: the summary would prove nothing")
    first_at = min(when(s["at"]) for s in containers)
    baseline = {s["Name"]: mib(s["MemUsage"]) for s in containers if when(s["at"]) == first_at}
    server = server_lines(metrics_path) if metrics_path else None

    print("load run %s .. %s  settings %s" % (report["startedAt"], report["endedAt"], json.dumps(report["settings"])))
    # The run's own problems — what the generator's exit code was made of, phases summed, and the run-level ones no phase
    # line shows (*.missing.at.end, reconnecting.at.end, run.cut.short) (review P4.6 round 2).
    print("run problems (the generator's exit): %s" % (" ".join("%s=%d" % kv for kv in sorted((report.get("problems") or {}).items())) or "none"))
    print("idle baseline (MiB): " + ", ".join("%s %.0f" % (name.split("-", 2)[-1], value) for name, value in sorted(baseline.items())))
    if server is not None:
        print("game host metrics lines: %d" % len(server))
    for phase in report["phases"]:
        start, end = when(phase["startedAt"]), when(phase["endedAt"])
        pong = phase["pong"]
        print()
        print("%-14s %5.0fs  sockets %6d  players %6d  pong p50 %s p99 %s p999 %s max %s ms (%d)  login p99 %s ms  %s" % (
            phase["name"], (end - start).total_seconds(), phase["socketsAtEnd"], phase["playersAtEnd"],
            pong["p50"], pong["p99"], pong["p999"], pong["max"], pong["count"], phase["logIn"]["p99"],
            " ".join("%s=%d" % kv for kv in sorted(phase["events"].items())) or "no problem"))
        # The generator's own pauses land in its pong times like the server's do (docs/THIET-KE-P4.md §12.1).
        own = phase.get("generatorGc")
        if own:
            print("    generator gc pause %.0f ms  collections gen0 %d gen1 %d gen2 %d  allocated %.0f MiB  %s gc, %d heaps" % (
                own["pauseMs"], own["gen0"], own["gen1"], own["gen2"], own["allocatedMb"],
                "server" if own["serverGc"] else "workstation", own["heaps"]))
        # Tài Xỉu (V16): the bets and their answers as the clients saw them, and how the narrator's frames reached them.
        taixiu = phase.get("taiXiu")
        if taixiu and (taixiu["rounds"] or taixiu["sent"] or (report["settings"].get("taiXiu") or {}).get("betsPerSecond")):
            confirm, opened, result = taixiu["confirm"], taixiu["newRoundSpread"], taixiu["resultSpread"]
            print("    taixiu rounds %d  bets sent %d taken %d (%d) refused %s skipped %d (%d for pending bets) lost %d unanswered at end %d "
                  "(%d when the sockets closed)  notices %d"
                  % (taixiu["rounds"], taixiu["sent"], taixiu["taken"], taixiu["staked"],
                     " ".join("%s=%d" % kv for kv in sorted(taixiu["refused"].items())) or "none",
                     taixiu["skipped"], taixiu.get("skippedPending", 0), taixiu["lost"], taixiu["overdueAtEnd"], taixiu.get("pendingAtEnd", 0),
                     taixiu["notices"]))
            print("    taixiu confirm p50 %s p99 %s max %s ms (%d)  1002 spread p99 %s max %s ms (%d)  1003 spread p99 %s max %s ms (%d)"
                  % (confirm["p50"], confirm["p99"], confirm["max"], confirm["count"], opened["p99"], opened["max"], opened["count"],
                     result["p99"], result["max"], result["count"]))
            # What the clients do around a round (a report from before P5.6 has none of it): each lobby's balance refreshes,
            # the snapshots — one a socket, more when the narrator sent one to a socket that fell behind — and the chat.
            refresh, chat = taixiu.get("refresh"), taixiu.get("chat")
            if refresh and chat:
                print("    taixiu 310 sent %d answered %d unanswered %d  p50 %s p99 %s max %s ms (%d)  snapshots %d (again %d)  "
                      "chat sent %d skipped %d refused %d, 1011 received %d"
                      % (refresh["sent"], refresh["answered"], refresh["unanswered"], refresh["latency"]["p50"], refresh["latency"]["p99"],
                         refresh["latency"]["max"], refresh["latency"]["count"], taixiu["snapshots"], taixiu["resnapshots"],
                         chat["sent"], chat["skipped"], chat["refused"], chat["received"]))
        if report["settings"].get("reconnect"):
            reconnect = phase["reconnect"]
            print("    reconnected %d (after: %s)  from end to [1,true] p50 %s p95 %s max %s ms  not back at the end %d  "
                  "lobby balances kept %d" % (
                      reconnect["count"], " ".join("%s=%d" % kv for kv in sorted(phase["recovered"].items())) or "none",
                      reconnect["p50"], reconnect["p95"], reconnect["max"], phase["reconnectingAtEnd"], phase["balancesKept"]))
        inside = [s for s in containers if start <= when(s["at"]) <= end]
        for name in sorted({s["Name"] for s in inside}):
            mine = [s for s in inside if s["Name"] == name]
            cpu = [float(s["CPUPerc"].rstrip("%")) for s in mine]
            memory = [mib(s["MemUsage"]) for s in mine]
            last = mib(max(mine, key=lambda s: when(s["at"]))["MemUsage"])
            line = "    %-34s cpu avg %6.1f%% max %6.1f%%  mem max %8.1f MiB" % (name, sum(cpu) / len(cpu), max(cpu), max(memory))
            if phase["name"].startswith("hold-") and phase["socketsAtEnd"] > 0 and name in baseline:
                line += "  (%.1f KiB per socket over idle)" % ((last - baseline[name]) * 1024 / phase["socketsAtEnd"])
            print(line)
        db = [s["database_connections"] for s in connections if start <= when(s["at"]) <= end and s["database_connections"] is not None]
        if db:
            print("    database connections (runtime role) max %d" % max(db))
        if box_line(box, phase["name"]):
            print(box_line(box, phase["name"]))
        if server is not None:
            for line in server_views(server, start, end):
                print(line)
    if box_path:
        print()
        print("the box (deploy/scripts/load-box.py, box.json):")
        for note in (box or {}).get("notes") or ["the box: nothing was recorded of it for this run (no box.json)"]:
            print("    " + note)


if __name__ == "__main__":
    if len(sys.argv) not in (3, 4, 5):
        raise SystemExit(__doc__)
    main(*sys.argv[1:])
