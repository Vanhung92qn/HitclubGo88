"""Tests of deploy/scripts/load-box.py: what the BOX was during a load run — the host's CPU by window with what the
hypervisor stole (from the /proc/stat counters the run's sampler wrote), a reference that does not depend on our code
(Caddy's and the generator's CPU per thousand frames), whether the run was pinned, and a pinned run's slow statements
by kind.

Every number here is worked from counters written in the test: a /proc/stat with steal, one without, one whose
counters go backwards. No clock, no machine: the samples carry their own instants."""
import importlib.util
import json
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest
from datetime import datetime, timedelta, timezone

import staging_stand_in
import test_load_chaos

REPO = pathlib.Path(__file__).resolve().parent.parent
SCRIPT = REPO / "deploy" / "scripts" / "load-box.py"
spec = importlib.util.spec_from_file_location("load_box", SCRIPT)
box = importlib.util.module_from_spec(spec)
spec.loader.exec_module(box)

T0 = datetime(2026, 10, 10, 11, 0, 0, tzinfo=timezone.utc)


def at(seconds):
    return T0 + timedelta(seconds=seconds)


def iso(seconds):
    return at(seconds).strftime("%Y-%m-%dT%H:%M:%SZ")


class Box:
    """A machine of some CPUs whose counters the test moves: `run` adds what each CPU did since the last sample — ticks
    of user, nice, system, idle, iowait, irq, softirq, steal — and returns the sample the sampler would write then."""

    def __init__(self, cpus=2):
        self.counters = [[1000 * (n + 1), 10, 500, 90000, 40, 5, 6, 70] for n in range(cpus)]

    def sample(self, seconds):
        total = [sum(cpu[field] for cpu in self.counters) for field in range(8)]
        stat = {"cpu": total}
        stat.update({"cpu%d" % number: list(cpu) for number, cpu in enumerate(self.counters)})
        return {"at": iso(seconds), "proc_stat": stat}

    def run(self, seconds, *each, **every):
        """each: one dict per CPU; or every=...: the same for all."""
        for number, cpu in enumerate(self.counters):
            did = each[number] if each else every
            for field, name in enumerate(box.FIELDS):
                cpu[field] += did.get(name, 0)
        return self.sample(seconds)


def windows(samples):
    return box.windows_of(box.proc_stat_samples(samples))


class ProcStatTests(unittest.TestCase):
    def test_a_window_is_two_samples_and_its_shares_are_the_counters_own(self):
        machine = Box(cpus=2)
        samples = [machine.sample(0), machine.run(5, {"user": 300, "nice": 100, "system": 50, "irq": 30, "softirq": 20, "iowait": 100, "idle": 300, "steal": 100},
                                                 {"idle": 1000})]
        found, dropped = windows(samples)
        self.assertEqual((1, 0), (len(found), dropped))
        self.assertEqual((at(0), at(5)), (found[0]["from"], found[0]["to"]))
        # All CPUs: 2,000 ticks, of which 400 user (nice is user's), 100 system (the interrupts are system's), 100 iowait,
        # 1,300 idle, 100 stolen.
        whole = found[0]["cpus"]["cpu"]
        self.assertEqual({"user": 20.0, "system": 5.0, "iowait": 5.0, "idle": 65.0, "steal": 5.0},
                         {name: whole[name] for name in ("user", "system", "iowait", "idle", "steal")})
        self.assertEqual(100.0, sum(whole[name] for name in ("user", "system", "iowait", "idle", "steal")))
        # Each CPU its own: the first was stolen from — 10 % of ITS time, twice what the average says — the second idle.
        self.assertEqual((10.0, 60.0), (found[0]["cpus"]["cpu0"]["steal"], found[0]["cpus"]["cpu0"]["busy"]))
        self.assertEqual((0.0, 0.0), (found[0]["cpus"]["cpu1"]["steal"], found[0]["cpus"]["cpu1"]["busy"]))

    def test_steal_over_a_period_is_averaged_by_time_and_told_at_its_p99_and_its_worst_window(self):
        machine = Box(cpus=1)
        samples = [machine.sample(0)]
        # Nine windows of 500 ticks with nothing stolen, then one of 1,000 ticks with 10 % stolen.
        for second in range(5, 50, 5):
            samples.append(machine.run(second, idle=400, user=100))
        samples.append(machine.run(60, idle=700, user=200, steal=100))
        found, _ = windows(samples)
        of = box.usage(found, at(0), at(60))
        self.assertEqual(10, of["windows"])
        # 100 stolen ticks of 5,500: weighed by what each window lasted, not a tenth of 10 %.
        self.assertEqual({"avg": round(100 * 100 / 5500, 2), "p99": 10.0, "max": 10.0}, of["steal"])
        self.assertEqual((round(100 * 1100 / 5500, 2), round(100 * 4300 / 5500, 2), 0.0, 0.0), (of["user"], of["idle"], of["system"], of["iowait"]))
        # The p99 of a hundred windows leaves the single worst one out; the max does not.
        many = Box(cpus=1)
        samples = [many.sample(0)]
        for second in range(1, 100):
            samples.append(many.run(second, idle=99, steal=1))
        samples.append(many.run(100, idle=50, steal=50))
        of = box.usage(windows(samples)[0], at(0), at(100))
        self.assertEqual((1.0, 50.0), (of["steal"]["p99"], of["steal"]["max"]))

    def test_a_box_that_is_not_stolen_from_says_zero_and_is_not_called_stolen(self):
        machine = Box(cpus=2)
        samples = [machine.sample(0)] + [machine.run(second, user=250, system=50, idle=200) for second in (5, 10, 15)]
        of = box.usage(windows(samples)[0], at(0), at(15))
        self.assertEqual({"avg": 0.0, "p99": 0.0, "max": 0.0}, of["steal"])
        self.assertFalse(box.stolen(of))
        self.assertEqual({"cpu0": {"steal": 0.0, "stealMax": 0.0, "busy": 60.0, "busyMax": 60.0}, "cpu1": {"steal": 0.0, "stealMax": 0.0, "busy": 60.0, "busyMax": 60.0}},
                         of["perCpu"])

    def test_stolen_is_an_average_above_one_percent_or_any_window_above_five(self):
        self.assertEqual((1.0, 5.0), (box.STEAL_AVERAGE_PERCENT, box.STEAL_WINDOW_PERCENT))
        for average, worst, expected in ((1.0, 5.0, False), (1.01, 2.0, True), (0.4, 5.01, True), (0.0, 0.0, False)):
            with self.subTest(average=average, worst=worst):
                self.assertEqual(expected, box.stolen({"windows": 3, "steal": {"avg": average, "p99": worst, "max": worst}}))
        # Nothing recorded is not "not stolen": it is nothing — and no sentence is made of it.
        self.assertFalse(box.stolen({"windows": 0}))
        self.assertFalse(box.stolen(None))

    def test_counters_that_go_backwards_drop_their_window_and_no_other(self):
        machine = Box(cpus=2)
        samples = [machine.sample(0), machine.run(5, idle=450, steal=50)]
        # The host restarted: every counter starts again near nothing.
        machine.counters = [[10, 0, 5, 300, 1, 0, 0, 2], [12, 0, 4, 310, 0, 0, 0, 1]]
        samples.append(machine.sample(10))
        samples.append(machine.run(15, idle=480, steal=20))
        found, dropped = windows(samples)
        self.assertEqual((2, 1), (len(found), dropped))
        self.assertEqual([(at(0), at(5)), (at(10), at(15))], [(w["from"], w["to"]) for w in found])
        self.assertEqual([10.0, 4.0], [w["cpus"]["cpu"]["steal"] for w in found])
        # One counter alone that wrapped — steal lower than it was, the others on: the window says nothing either.
        wrapped = Box(cpus=1)
        samples = [wrapped.sample(0)]
        wrapped.counters[0][7] -= 60
        wrapped.counters[0][3] += 500
        samples.append(wrapped.sample(5))
        self.assertEqual(([], 1), windows(samples))
        # No time at all between two samples (the same reading twice): nothing to divide by.
        still = Box(cpus=1)
        self.assertEqual(([], 1), windows([still.sample(0), still.sample(5)]))

    def test_one_cpu_whose_line_went_backwards_is_left_out_of_that_window_and_the_box_is_kept(self):
        machine = Box(cpus=2)
        first = machine.sample(0)
        second = machine.run(5, idle=400, steal=100)
        # cpu1's own line, corrupted in the sample: lower than before. The box's line still adds up.
        second["proc_stat"]["cpu1"][3] -= 5000
        found, dropped = windows([first, second])
        self.assertEqual((1, 0), (len(found), dropped))
        self.assertEqual(["cpu", "cpu0"], sorted(found[0]["cpus"]))

    def test_a_sampler_that_stopped_and_started_leaves_one_longer_window(self):
        machine = Box(cpus=1)
        samples = [machine.sample(0), machine.run(5, idle=500), machine.run(65, idle=5400, steal=600), machine.run(70, idle=500)]
        found, dropped = windows(samples)
        self.assertEqual((3, 0), (len(found), dropped))
        of = box.usage(found, at(0), at(70))
        self.assertEqual({"avg": round(100 * 600 / 7000, 2), "p99": 10.0, "max": 10.0}, of["steal"])

    def test_only_the_windows_wholly_inside_a_period_are_its_own(self):
        machine = Box(cpus=1)
        samples = [machine.sample(0), machine.run(5, idle=50, steal=50), machine.run(10, idle=100), machine.run(15, idle=100), machine.run(20, idle=20, steal=80)]
        found, _ = windows(samples)
        # A hold from 4 to 16: the window that began before it and the one that ended after it are not its own.
        of = box.usage(found, at(4), at(16))
        self.assertEqual((2, 0.0), (of["windows"], of["steal"]["max"]))
        self.assertEqual({"windows": 0}, box.usage(found, at(6), at(9)))

    def test_what_is_no_reading_of_proc_stat_is_passed_over(self):
        machine = Box(cpus=1)
        good = machine.sample(0)
        samples = [{"at": iso(0), "Name": "platform-staging-caddy-1", "CPUPerc": "1.00%"}, {"at": iso(0), "database_connections": 4},
                   {"at": iso(1), "proc_stat": {}}, {"at": iso(2), "proc_stat": {"cpu": [1, 2, 3]}}, {"at": iso(3), "proc_stat": {"cpu": ["a"] * 8}},
                   {"at": "never", "proc_stat": good["proc_stat"]}, {"proc_stat": good["proc_stat"]}, {"at": iso(4), "proc_stat": None}, good]
        readings = box.proc_stat_samples(samples)
        self.assertEqual([at(0)], [instant for instant, _ in readings])
        # A CPU's line of another shape is left out; the box's stands.
        odd = machine.run(5, idle=100)
        odd["proc_stat"]["cpu0"] = [1, 2]
        self.assertEqual(["cpu"], sorted(box.proc_stat_samples([odd])[0][1]))


class ReferenceTests(unittest.TestCase):
    def metrics(self, seconds, received, sent):
        return (at(seconds), {"seconds": 5, "counts": {"realtime.frames.received|lobby": received, "realtime.frames.sent|minigame": sent, "realtime.bytes.sent": 9},
                              "timings": {}})

    def stats(self, seconds, name, cpu):
        return {"at": iso(seconds), "Name": name, "CPUPerc": "%.2f%%" % cpu, "MemUsage": "100MiB / 4GiB"}

    def test_caddys_and_the_generators_cpu_per_thousand_frames_over_the_hold(self):
        # A hold of 20 s: 550,000 frames in its four lines — 27,500 a second — with Caddy at 106 % and the generator at 101 %.
        lines = [self.metrics(second, 37_500, 100_000) for second in (5, 10, 15, 20)]
        samples = [self.stats(second, "platform-staging-caddy-1", cpu) for second, cpu in ((2, 100.0), (8, 112.0), (14, 106.0))]
        samples += [self.stats(second, "platform-staging-loadgen-run-0f3a", 101.0) for second in (2, 8, 14)]
        samples += [self.stats(8, "platform-staging-gamehost-blue-1", 139.0), self.stats(30, "platform-staging-caddy-1", 900.0)]
        found = box.reference(samples, lines + [self.metrics(25, 1, 1), self.metrics(0, 1, 1)], at(0), at(20))
        self.assertEqual(27_500.0, found["framesPerSecond"])
        # 1.06 CPU-seconds a second over 27,500 frames a second: 38.55 ms of CPU a thousand frames.
        self.assertEqual({"cpuPercent": 106.0, "cpuMsPerThousandFrames": 38.55}, found["caddy"])
        self.assertEqual({"cpuPercent": 101.0, "cpuMsPerThousandFrames": 36.73}, found["generator"])

    def test_what_was_not_there_is_none_and_never_a_number(self):
        found = box.reference([], [], at(0), at(20))
        self.assertEqual({"framesPerSecond": 0.0, "caddy": {"cpuPercent": None, "cpuMsPerThousandFrames": None},
                          "generator": {"cpuPercent": None, "cpuMsPerThousandFrames": None}}, found)
        # A container sampled, and no frame counted: its CPU, and no ratio.
        found = box.reference([self.stats(5, "platform-staging-caddy-1", 3.0)], [], at(0), at(20))
        self.assertEqual({"cpuPercent": 3.0, "cpuMsPerThousandFrames": None}, found["caddy"])


class CpuSetTests(unittest.TestCase):
    def test_a_set_names_its_cpus(self):
        self.assertEqual([0, 1, 2], box.cpus_of("0-2"))
        self.assertEqual([3, 4, 5, 6, 7], box.cpus_of("3-7"))
        self.assertEqual([0, 4, 5, 6, 7], box.cpus_of("0,4-7"))
        self.assertEqual([5], box.cpus_of("5"))
        for text in ("", "a", "3-1", "0-2;rm", "0-", "-2", "0 - 2", None, "0-2\n"):
            with self.subTest(text=text):
                self.assertIsNone(box.cpus_of(text))

    def test_the_command_counts_them_and_refuses_what_is_no_set(self):
        counted = subprocess.run([sys.executable, "-B", str(SCRIPT), "cpus", "3-7"], capture_output=True, text=True)
        self.assertEqual((0, "5"), (counted.returncode, counted.stdout.strip()))
        refused = subprocess.run([sys.executable, "-B", str(SCRIPT), "cpus", "3-x"], capture_output=True, text=True)
        self.assertEqual((2, ""), (refused.returncode, refused.stdout))
        self.assertEqual(2, subprocess.run([sys.executable, "-B", str(SCRIPT), "what"], capture_output=True, text=True).returncode)

    def test_a_pinned_sides_own_cores(self):
        machine = Box(cpus=4)
        samples = [machine.sample(0), machine.run(5, {"user": 90, "idle": 10}, {"user": 70, "idle": 20, "steal": 10}, {"idle": 100}, {"user": 20, "idle": 80})]
        of = box.usage(windows(samples)[0], at(0), at(5))
        self.assertEqual({"busy": 85.0, "busyMax": 90.0, "steal": 5.0, "stealMax": 10.0}, box.side(of, [0, 1]))
        self.assertEqual({"busy": 10.0, "busyMax": 20.0, "steal": 0.0, "stealMax": 0.0}, box.side(of, [2, 3]))
        # A core the box does not have: no number is made of the others.
        self.assertIsNone(box.side(of, [3, 4]))
        self.assertIsNone(box.side(of, []))


# What a log of PostgreSQL holds beside its duration lines, and values that must never leave the process that reads it.
SECRETS = ("7412345", "250000", "pbkdf2-sha256$i=600000$c2FsdA", "203.0.113.9", "nguyenvana")
LOG = """2026-10-10 11:00:07.120 UTC [77] LOG:  duration: 23.456 ms  execute <unnamed>: COMMIT
2026-10-10 11:00:07.300 UTC [77] LOG:  duration: 41.000 ms  execute _auto12: INSERT INTO game.bet (round_id, player_id, amount) VALUES ($1, $2, $3)
2026-10-10 11:00:07.301 UTC [77] DETAIL:  Parameters: $1 = '41', $2 = '7412345', $3 = '250000'
2026-10-10 11:00:08.000 UTC [78] LOG:  duration: 30.100 ms  statement: SELECT 7412345, 'nguyenvana'
2026-10-10 11:00:09.500 UTC [79] LOG:  duration: 120.900 ms  execute <unnamed>: WITH
\tclock AS (SELECT clock_timestamp() AS at)
\tSELECT s.game_id FROM game.game_switch AS s WHERE s.changed_by = 'nguyenvana'
2026-10-10 11:00:12.250 UTC [77] LOG:  duration: 20.500 ms  execute <unnamed>: COMMIT
2026-10-10 11:00:13.000 UTC [80] LOG:  duration: 55.000 ms  bind <unnamed>: INSERT INTO identity.player (name, password_hash, ip) VALUES ($1, $2, $3)
2026-10-10 11:00:13.001 UTC [80] DETAIL:  parameters: $1 = 'nguyenvana', $2 = 'pbkdf2-sha256$i=600000$c2FsdA', $3 = '203.0.113.9'
2026-10-10 11:00:14.000 UTC [81] LOG:  checkpoint starting: time
2026-10-10 11:00:14.900 UTC [77] LOG:  duration: 26.000 ms  execute <unnamed>: COMMIT
2026-10-10 11:00:31.000 UTC [77] LOG:  duration: 99.000 ms  execute <unnamed>: COMMIT
2026-10-10 18:00:16.000 +07 [82] LOG:  duration: 21.000 ms  statement: UPDATE game.round SET status = 2 WHERE id = 7412345
2026-10-10 11:00:17.000 UTC [83] LOG:  duration: 22.000 ms
2026-10-10 11:00:18.000 UTC [84] ERROR:  duplicate key value violates unique constraint "player_name_key"
2026-10-10 11:00:18.000 UTC [84] STATEMENT:  INSERT INTO identity.player (name) VALUES ('nguyenvana')
"""


class SlowStatementTests(unittest.TestCase):
    HOLD = (at(5), at(20))
    # The lines of the hold in which the host confirmed bets: 5-10 s and 10-15 s (each line covers the 5 s before its instant).
    BET_LINES = [(at(5), at(10)), (at(10), at(15))]

    def counted(self, log=LOG):
        return box.slow(log.splitlines(keepends=True), self.HOLD, self.BET_LINES, 20)

    def test_a_kind_is_the_first_two_words_and_never_a_value(self):
        for step, text, kind in (("execute", "COMMIT", "COMMIT"), ("execute", "INSERT INTO game.bet (a) VALUES ($1)", "INSERT INTO"),
                                 ("statement", "select count(*) from game.bet", "SELECT count"), ("execute", "SELECT $1", "SELECT ..."),
                                 ("statement", "SELECT 7412345, 'x'", "SELECT ..."), ("statement", "SELECT 'nguyenvana'", "SELECT ..."),
                                 ("execute", "UPDATE game.round SET status = 2", "UPDATE game.round"), ("execute", 'UPDATE "game"."round" SET', 'UPDATE "game"."round"'),
                                 ("statement", "-- 7412345\nSELECT 1", "? ..."), ("statement", "7412345", "?"), ("execute", "", "(no text)"),
                                 (None, "", "(no text)"), ("bind", "INSERT INTO game.bet", "INSERT INTO [bind]"), ("parse", "COMMIT", "COMMIT [parse]")):
            with self.subTest(text=text):
                self.assertEqual(kind, box.kind_of(step, text.split()[:2]))

    def test_the_duration_lines_are_counted_by_kind_with_their_durations(self):
        counted = self.counted()
        self.assertEqual(20, counted["thresholdMs"])
        self.assertEqual({"count": 10, "p50": 26.0, "p99": 120.9, "max": 120.9}, counted["all"])
        self.assertEqual([{"kind": "COMMIT", "count": 4, "p50": 23.5, "p99": 99.0, "max": 99.0},
                          {"kind": "(no text)", "count": 1, "p50": 22.0, "p99": 22.0, "max": 22.0},
                          {"kind": "INSERT INTO", "count": 1, "p50": 41.0, "p99": 41.0, "max": 41.0},
                          {"kind": "INSERT INTO [bind]", "count": 1, "p50": 55.0, "p99": 55.0, "max": 55.0},
                          {"kind": "SELECT ...", "count": 1, "p50": 30.1, "p99": 30.1, "max": 30.1},
                          {"kind": "UPDATE game.round", "count": 1, "p50": 21.0, "p99": 21.0, "max": 21.0},
                          # A statement whose first line had one word: its second is the next line's first.
                          {"kind": "WITH clock", "count": 1, "p50": 120.9, "p99": 120.9, "max": 120.9}], counted["byKind"])

    def test_how_many_fell_in_the_hold_and_in_its_bet_lines(self):
        counted = self.counted()
        # In the hold (5 to 20 s): every timed one — nine of the ten — but the COMMIT of 11:00:31. In the bet lines (5 to
        # 15 s): the seven up to 11:00:14.9; the one at 11:00:17 fell in a line without bets.
        self.assertEqual((8, 7, 2), (counted["inHold"], counted["inBetLines"], counted["betLines"]))
        # A line whose zone is not UTC has no instant here: counted, by kind, and said to be untimed.
        self.assertEqual(1, counted["untimed"])
        # A run that never reached its hold: nothing is said to have fallen anywhere.
        none = box.slow(LOG.splitlines(keepends=True), None, [], 20)
        self.assertEqual((None, None, None, 10), (none["inHold"], none["inBetLines"], none["betLines"], none["all"]["count"]))

    def test_a_statement_falls_in_the_bet_line_that_ends_at_its_instant_not_in_the_one_that_starts_there(self):
        entry = "2026-10-10 11:00:%s UTC [77] LOG:  duration: 25.000 ms  execute <unnamed>: COMMIT\n"
        # One bet line, from 10 to 15 s: a statement logged at 15.000 is its own, one at 10.000 is the line before's.
        for instant, inside in (("15.000", 1), ("10.000", 0), ("10.001", 1), ("15.001", 0)):
            with self.subTest(instant=instant):
                self.assertEqual(inside, box.slow([entry % instant], self.HOLD, [(at(10), at(15))], 20)["inBetLines"])
        # The hold's own ends are in it.
        for instant, inside in (("05.000", 1), ("20.000", 1), ("04.999", 0), ("20.001", 0)):
            with self.subTest(instant=instant):
                self.assertEqual(inside, box.slow([entry % instant], self.HOLD, [], 20)["inHold"])

    def test_the_bet_lines_are_the_holds_lines_in_which_the_host_confirmed_bets_each_as_long_as_it_says(self):
        lines = [(at(10), {"seconds": 5, "timings": {"taixiu.bet.confirm": {"count": 40}}}),
                 (at(15), {"seconds": 5, "timings": {"taixiu.bet.confirm": {"count": 0}}}),
                 (at(20), {"seconds": 4, "timings": {"taixiu.bet.confirm": {"count": 3}, "realtime.pong.duration": {"count": 9}}}),
                 (at(25), {"seconds": 5, "timings": {"taixiu.bet.confirm": {"count": 7}}}),
                 (at(5), {"seconds": 5, "timings": {"taixiu.bet.confirm": {"count": 7}}}),
                 (at(12), {"seconds": 5, "timings": {"realtime.pong.duration": {"count": 9}}}), (at(13), {"seconds": 5})]
        self.assertEqual([(at(5), at(10)), (at(16), at(20))], box.bet_lines_of(lines, at(5), at(20)))

    def test_no_value_of_a_statement_leaves_the_count(self):
        counted = self.counted()
        # The parameters were logged in this log (they are not, with log_parameter_max_length = 0): counted, to be told.
        self.assertEqual(2, counted["parameterLines"])
        written = json.dumps(counted)
        for secret in SECRETS:
            self.assertNotIn(secret, written)
        # Nothing but kinds, counts and durations.
        self.assertEqual({"all", "betLines", "byKind", "inBetLines", "inHold", "parameterLines", "thresholdMs", "untimed"}, set(counted))
        for kind in counted["byKind"]:
            self.assertEqual({"kind", "count", "p50", "p99", "max"}, set(kind))
            self.assertLessEqual(len(kind["kind"].split()), 3)

    def test_a_log_with_no_slow_statement_counts_none(self):
        counted = self.counted("2026-10-10 11:00:14.000 UTC [81] LOG:  checkpoint starting: time\n")
        self.assertEqual(({"count": 0, "p50": None, "p99": None, "max": None}, [], 0, 0), (counted["all"], counted["byKind"], counted["inHold"], counted["inBetLines"]))

    def test_the_command_reads_the_log_on_its_input_and_writes_the_count_alone(self):
        directory = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, directory, ignore_errors=True)
        report = {"phases": [{"name": "ramp-20", "startedAt": iso(0), "endedAt": iso(5)}, {"name": "hold-20", "startedAt": iso(5), "endedAt": iso(20)},
                             {"name": "shutdown", "startedAt": iso(20), "endedAt": iso(21)}]}
        (directory / "report.json").write_text(json.dumps(report), encoding="utf-8")
        lines = [metrics_line(10, bets=40), metrics_line(15, bets=12), metrics_line(20, bets=0), metrics_line(25, bets=9)]
        (directory / "metrics.log").write_text("".join(json.dumps(line) + "\n" for line in lines), encoding="utf-8")
        result = subprocess.run([sys.executable, "-B", str(SCRIPT), "slow", str(directory / "report.json"), str(directory / "metrics.log"), "20"],
                                input=LOG.encode("utf-8") + b"\xff\xfe not utf-8 at all\n", capture_output=True)
        self.assertEqual((0, b""), (result.returncode, result.stderr))
        counted = json.loads(result.stdout)
        self.assertEqual((10, 8, 7, 2), (counted["all"]["count"], counted["inHold"], counted["inBetLines"], counted["betLines"]))
        for secret in SECRETS:
            self.assertNotIn(secret.encode(), result.stdout)
        # Nothing was written beside what it was given.
        self.assertEqual(["metrics.log", "report.json"], sorted(path.name for path in directory.iterdir()))


def metrics_line(seconds, bets=0, received=1000, sent=4000, container="platform-staging-gamehost-blue-1"):
    """A game host's metrics line as load.sh keeps it (a JSON console entry, named with its container)."""
    # Everything a line of the game host's carries (the stand-in's own snapshot), with this line's frames and bets.
    snapshot = dict(staging_stand_in.SNAPSHOT, seconds=5, counts={"realtime.frames.received|minigame": received, "realtime.frames.sent|minigame": sent},
                    timings={"taixiu.bet.confirm": {"count": bets, "p50": 2.0, "p99": 9.0, "max": 30.0}} if bets else {})
    text = json.dumps(snapshot, separators=(",", ":"))
    return {"Container": container, "Timestamp": at(seconds).strftime("%Y-%m-%dT%H:%M:%S.0000000Z"), "Category": "Platform.GameHost.Realtime.RealtimeMetricsLog",
            "Message": "Realtime metrics " + text, "State": {"Message": "Realtime metrics " + text, "Snapshot": text}}


class RunDirectory:
    """A run's directory as load.sh leaves it for load-box.py: a ramp of ten seconds, a hold of twenty, on a box of four
    CPUs sampled every five."""

    def run_directory(self, pin=None, slow=None, with_proc_stat=True, steal=20, drivers_user=400, report=None, torn=True):
        directory = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, directory, ignore_errors=True)
        self.directory = directory
        report = report or {"phases": [{"name": "ramp-20", "startedAt": iso(0), "endedAt": iso(10)}, {"name": "hold-20", "startedAt": iso(10), "endedAt": iso(30)},
                                       {"name": "shutdown", "startedAt": iso(30), "endedAt": iso(31)}]}
        (directory / "report.json").write_text(json.dumps(report), encoding="utf-8")
        machine = Box(cpus=4)
        samples = []
        for second in range(0, 36, 5):
            if with_proc_stat:
                busy = {"user": drivers_user, "idle": 500 - drivers_user - steal, "steal": steal}
                samples.append(machine.run(second, busy, busy, {"user": 100, "idle": 400}, {"user": 100, "idle": 400}) if second else machine.sample(0))
            samples.append({"at": iso(second), "Name": "platform-staging-caddy-1", "CPUPerc": "106.00%", "MemUsage": "100MiB / 4GiB"})
            samples.append({"at": iso(second), "Name": "platform-staging-loadgen-run-1", "CPUPerc": "101.00%", "MemUsage": "100MiB / 4GiB"})
            samples.append({"at": iso(second), "database_connections": 12})
        (directory / "stats.jsonl").write_text("".join(json.dumps(sample) + "\n" for sample in samples) + ("not json at all\n[1, 2]\n" if torn else ""), encoding="utf-8")
        lines = [metrics_line(second, bets=10, received=37_500, sent=100_000) for second in (15, 20, 25, 30)]
        (directory / "metrics.log").write_text("".join(json.dumps(line) + "\n" for line in lines), encoding="utf-8")
        if pin is not None:
            (directory / "pin.json").write_text(json.dumps(pin), encoding="utf-8")
        if slow is not None:
            (directory / "slow.json").write_text(json.dumps(slow), encoding="utf-8")
        result = subprocess.run([sys.executable, "-B", str(SCRIPT), "record", str(directory)], capture_output=True, text=True)
        self.assertEqual((0, "", ""), (result.returncode, result.stdout, result.stderr))
        return json.loads((directory / "box.json").read_text(encoding="utf-8"))



class RecordTests(RunDirectory, unittest.TestCase):
    def test_a_runs_box_its_cpu_by_phase_the_hold_with_its_steal_and_its_reference(self):
        recorded = self.run_directory()
        self.assertEqual((4, 8, 7, 0), (recorded["cpus"], recorded["samples"], recorded["windows"], recorded["dropped"]))
        self.assertEqual({"stealAveragePercent": 1.0, "stealWindowPercent": 5.0, "driversBusyPercent": 90.0}, recorded["bounds"])
        self.assertEqual((False, None, None), (recorded["pinned"], recorded["cpusets"], recorded["slowStatements"]))
        self.assertEqual(["hold-20", "ramp-20", "shutdown"], sorted(recorded["phases"]))
        self.assertEqual((2, 4, 0), tuple(recorded["phases"][name]["windows"] for name in ("ramp-20", "hold-20", "shutdown")))
        hold = recorded["hold"]
        self.assertEqual(("hold-20", 4, True), (hold["name"], hold["windows"], hold["stolen"]))
        # Two CPUs of four lose 20 ticks in 500 each: 2 % of the box, 4 % of each of them.
        self.assertEqual({"avg": 2.0, "p99": 2.0, "max": 2.0}, hold["steal"])
        self.assertEqual(([4.0, 4.0, 0.0, 0.0], [84.0, 84.0, 20.0, 20.0]),
                         ([hold["perCpu"]["cpu%d" % n]["steal"] for n in range(4)], [hold["perCpu"]["cpu%d" % n]["busy"] for n in range(4)]))
        self.assertEqual({"framesPerSecond": 27_500.0, "caddy": {"cpuPercent": 106.0, "cpuMsPerThousandFrames": 38.55},
                          "generator": {"cpuPercent": 101.0, "cpuMsPerThousandFrames": 36.73}}, hold["reference"])
        self.assertNotIn("sides", hold)

    def test_a_box_that_was_not_stolen_from(self):
        hold = self.run_directory(steal=0)["hold"]
        self.assertEqual(({"avg": 0.0, "p99": 0.0, "max": 0.0}, False), (hold["steal"], hold["stolen"]))

    def test_a_run_whose_sampler_read_no_proc_stat_says_so_by_having_no_window(self):
        recorded = self.run_directory(with_proc_stat=False)
        self.assertEqual((None, 0, 0), (recorded["cpus"], recorded["samples"], recorded["windows"]))
        self.assertEqual((0, False), (recorded["hold"]["windows"], recorded["hold"]["stolen"]))
        self.assertNotIn("steal", recorded["hold"])
        # The reference stands on docker's samples and the game host's lines: it is there all the same.
        self.assertEqual(38.55, recorded["hold"]["reference"]["caddy"]["cpuMsPerThousandFrames"])

    def test_a_pinned_run_says_so_with_its_cpusets_each_sides_cores_and_its_slow_statements(self):
        pin = {"pinned": True, "cpusets": {"drivers": "0-1", "served": "2-3"}, "putBack": {"cpusets": True, "postgres": True}}
        slow = {"thresholdMs": 20, "all": {"count": 3, "p50": 23.0, "p99": 41.0, "max": 41.0}, "byKind": [{"kind": "COMMIT", "count": 3, "p50": 23.0, "p99": 41.0, "max": 41.0}],
                "untimed": 0, "inHold": 3, "inBetLines": 2, "betLines": 4, "parameterLines": 0}
        recorded = self.run_directory(pin=pin, slow=slow)
        self.assertEqual((True, {"drivers": "0-1", "served": "2-3"}, {"cpusets": True, "postgres": True}, slow),
                         (recorded["pinned"], recorded["cpusets"], recorded["putBack"], recorded["slowStatements"]))
        self.assertEqual({"drivers": {"busy": 84.0, "busyMax": 84.0, "steal": 4.0, "stealMax": 4.0},
                          "served": {"busy": 20.0, "busyMax": 20.0, "steal": 0.0, "stealMax": 0.0}}, recorded["hold"]["sides"])
        # Nothing said the generator's container was pinned: a caveat, not a silence.
        self.assertIn("CAVEAT the generator's container was NOT pinned (pin.log): it ran on every CPU, the served side's among them", recorded["notes"])
        # A pin file that does not say "pinned": true pins nothing.
        self.assertEqual((False, None), tuple(self.run_directory(pin={"pinned": "yes", "cpusets": {"drivers": "0-1"}})[key] for key in ("pinned", "cpusets")))

    # --- what is said of it: the sentences the summary prints and the verdict notes -------------------------------------------
    STOLEN = ("THE BOX WAS STOLEN FROM during this run (steal avg 2.00 % over the hold, worst window 2.00 %; the bounds: 1 % on average, 5 % in a "
              "window): its latency numbers are not comparable with another run's")

    def test_a_stolen_box_is_said_in_one_plain_sentence_beside_its_cpu_and_its_reference(self):
        notes = self.run_directory()["notes"]
        self.assertEqual([
            "the box over hold-20 (host /proc/stat, 4 CPUs, 4 windows): cpu user 50.0 % system 0.0 % iowait 0.0 % idle 48.0 %; steal avg 2.00 % "
            "p99 2.00 % max 2.00 %",
            "the box, each CPU over the hold - steal avg (worst window) / busy avg: cpu0 4.00 % (4.00 %) / 84 %  cpu1 4.00 % (4.00 %) / 84 %  "
            "cpu2 0.00 % (0.00 %) / 20 %  cpu3 0.00 % (0.00 %) / 20 %",
            "the box's reference over the hold (no line of ours in it): Caddy 38.55 ms of CPU per 1,000 frames (cpu avg 106.0 %), the generator "
            "36.73 ms (cpu avg 101.0 %), at 27500 frames a second through the game host",
            self.STOLEN], notes)

    def test_a_box_that_was_not_stolen_from_gets_no_such_sentence(self):
        notes = self.run_directory(steal=0)["notes"]
        self.assertEqual(3, len(notes))
        self.assertIn("steal avg 0.00 % p99 0.00 % max 0.00 %", notes[0])
        self.assertFalse([note for note in notes if "STOLEN" in note])
        # A steal under both bounds - one tick in 500 on two CPUs of four: 0.1 % of the box, in every window - is none either.
        self.assertFalse([note for note in self.run_directory(steal=1)["notes"] if "STOLEN" in note])

    def test_a_box_nobody_recorded_is_said_to_be_unknown_never_quiet(self):
        notes = self.run_directory(with_proc_stat=False)["notes"]
        self.assertEqual("the box: its CPU was NOT recorded over the hold (no two readings of /proc/stat inside it; 0 in all, 0 window(s) dropped): "
                         "nothing says whether the box was stolen from", notes[0])
        self.assertFalse([note for note in notes if "STOLEN" in note])
        self.assertTrue(notes[1].startswith("the box's reference over the hold"))

    def test_a_pinned_run_says_pinned_what_each_side_had_and_that_it_is_never_compared(self):
        pin = {"pinned": True, "cpusets": {"drivers": "0-1", "served": "2-3"}, "generatorPinned": True, "putBack": {"cpusets": True, "postgres": True, "runtime": True}}
        slow = {"thresholdMs": 20, "all": {"count": 3, "p50": 23.0, "p99": 41.0, "max": 41.0},
                "byKind": [{"kind": "COMMIT", "count": 2, "p50": 23.0, "p99": 26.0, "max": 26.0}, {"kind": "INSERT INTO", "count": 1, "p50": 41.0, "p99": 41.0, "max": 41.0}],
                "untimed": 0, "inHold": 3, "inBetLines": 2, "betLines": 4, "parameterLines": 0}
        notes = self.run_directory(pin=pin, slow=slow)["notes"]
        self.assertEqual([
            "PINNED run: the generator and Caddy on CPUs 0-1 (busy avg 84 %, its worst core's worst window 84 %; steal avg 4.00 %), the game host and "
            "PostgreSQL on CPUs 2-3 (busy avg 20 %, its worst core's worst window 20 %; steal avg 0.00 %) - its numbers are never to be compared with an "
            "unpinned run's. Production runs on the same machine, on every CPU: a pin reserves nothing",
            "the pin was put back: the cpusets, the runtime role's log settings, the runtime settings",
            "slow statements (PostgreSQL's log from 20 ms; the runtime role's sessions opened for the run - the game host's, every one): 3 in the run, "
            "p50 23.0 p99 41.0 max 41.0 ms; 3 in the hold, 2 of them in its bet lines (4 five-second lines in which the host confirmed bets)",
            "slow statements by kind (a statement's first two words, never more): COMMIT 2 (p50 23.0 p99 26.0 max 26.0 ms); INSERT INTO 1 (p50 41.0 "
            "p99 41.0 max 41.0 ms)"], notes[4:])
        self.assertEqual(self.STOLEN, notes[3])

    def test_a_pinned_run_says_what_went_wrong_with_its_pin(self):
        # The generator was never pinned; the way back was not whole; the log was not read; parameters were logged.
        pin = {"pinned": True, "cpusets": {"drivers": "0-1", "served": "2-3"}, "generatorPinned": False, "putBack": {"cpusets": False, "postgres": True, "runtime": True}}
        notes = self.run_directory(pin=pin, steal=0)["notes"]
        self.assertIn("CAVEAT the generator's container was NOT pinned (pin.log): it ran on every CPU, the served side's among them", notes)
        self.assertIn('WARNING the pin was NOT put back whole: {"cpusets": false, "postgres": true, "runtime": true} (pin.log; the run\'s output says what to do by hand)',
                      notes)
        self.assertIn("slow statements: PostgreSQL's log was not read (pin.log)", notes)
        self.assertFalse([note for note in notes if note.startswith("the pin was put back")])
        slow = {"thresholdMs": 20, "all": {"count": 0, "p50": None, "p99": None, "max": None}, "byKind": [], "untimed": 2, "inHold": 0, "inBetLines": 0, "betLines": 4,
                "parameterLines": 3}
        notes = self.run_directory(pin=dict(pin, generatorPinned=True, putBack=None), slow=slow, steal=0)["notes"]
        self.assertIn("WARNING the pin was NOT put back whole: null (pin.log; the run's output says what to do by hand)", notes)
        self.assertTrue([note for note in notes if note.startswith("slow statements (PostgreSQL's log from 20 ms") and "0 in the run, p50 ? p99 ? max ? ms" in note
                         and note.endswith("; 2 without an instant (a log not in UTC)")], notes)
        self.assertFalse([note for note in notes if note.startswith("slow statements by kind")])
        self.assertIn("WARNING PostgreSQL logged the parameters of 3 statement(s) during the run (log_parameter_max_length was not 0 for their session): none "
                      "was read into this report, and the database's own log holds them", notes)

    def test_a_driving_side_with_no_headroom_is_a_caveat_on_what_the_generator_timed(self):
        self.assertEqual(90.0, box.DRIVERS_BUSY_PERCENT)
        pin = {"pinned": True, "cpusets": {"drivers": "0-1", "served": "2-3"}, "generatorPinned": True, "putBack": {"cpusets": True, "postgres": True, "runtime": True}}
        caveat = "CAVEAT the driving side had no headroom: the generator's and Caddy's cores were 90 % busy over the hold (90 % and more)"
        # 450 of 500 ticks busy on each of the driving side's cores: at the bound. One tick fewer: under it.
        for busy, said in ((450, True), (449, False)):
            with self.subTest(busy=busy):
                notes = self.run_directory(pin=pin, steal=0, drivers_user=busy)["notes"]
                self.assertEqual(said, any(note.startswith(caveat) for note in notes), notes)

    def test_every_sentence_is_ascii_and_a_run_that_never_reached_its_hold_says_so(self):
        pin = {"pinned": True, "cpusets": {"drivers": "0-1", "served": "2-3"}, "generatorPinned": True, "putBack": {"cpusets": True, "postgres": True, "runtime": True}}
        slow = {"thresholdMs": 20, "all": {"count": 1, "p50": 23.0, "p99": 23.0, "max": 23.0}, "byKind": [{"kind": "SELECT \u2026", "count": 1, "p50": 23.0, "p99": 23.0, "max": 23.0}],
                "untimed": 0, "inHold": 1, "inBetLines": 1, "betLines": 4, "parameterLines": 0}
        for note in self.run_directory(pin=pin, slow=slow)["notes"]:
            self.assertTrue(note.isascii(), note)
        self.assertEqual("the box: the run did not reach the hold of its last step - nothing is said of the box over it",
                         box.notes_of({"hold": None, "pinned": False})[0])

    def test_windows_that_were_dropped_are_told_with_the_box(self):
        recorded = {"cpus": 4, "samples": 9, "dropped": 2, "pinned": False,
                    "hold": {"name": "hold-20", "windows": 3, "user": 50.0, "system": 1.0, "iowait": 0.0, "idle": 49.0, "steal": {"avg": 0.0, "p99": 0.0, "max": 0.0},
                             "perCpu": {}, "stolen": False, "reference": {}}}
        self.assertIn("(host /proc/stat, 4 CPUs, 3 windows; 2 dropped in the run: their counters went backwards)", box.notes_of(recorded)[0])

    def test_a_run_that_never_reached_its_hold_has_no_hold(self):
        directory = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, directory, ignore_errors=True)
        (directory / "report.json").write_text(json.dumps({"phases": [{"name": "ramp-20", "startedAt": iso(0), "endedAt": iso(10)}]}), encoding="utf-8")
        self.assertEqual(0, subprocess.run([sys.executable, "-B", str(SCRIPT), "record", str(directory)], capture_output=True).returncode)
        recorded = json.loads((directory / "box.json").read_text(encoding="utf-8"))
        self.assertEqual((None, 0, {"ramp-20": {"windows": 0}}), (recorded["hold"], recorded["windows"], recorded["phases"]))
        # ... and one that left nothing at all still leaves a box that says so.
        empty = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, empty, ignore_errors=True)
        self.assertEqual(0, subprocess.run([sys.executable, "-B", str(SCRIPT), "record", str(empty)], capture_output=True).returncode)
        self.assertEqual((None, {}, False), tuple(json.loads((empty / "box.json").read_text(encoding="utf-8"))[key] for key in ("hold", "phases", "pinned")))


class SummaryTests(RunDirectory, unittest.TestCase):
    """What load-summary.py prints of the box in each phase (the sentences at its end are load-box.py's own)."""

    def test_the_summary_of_a_run_shows_the_box_in_each_phase_and_ends_with_its_sentences(self):
        # The generator's own report of a run of twenty players (tools/test_load_chaos.py), its instants those of the run
        # directory here: a ramp from 0 to 10 s, a hold to 30 s.
        text = json.dumps(test_load_chaos.generator_report(reconnect=False, bettors=0))
        for word, seconds in (("@ramp", 0), ("@hold", 10), ("@end", 30), ("@shutdown", 31)):
            text = text.replace(word, iso(seconds))
        recorded = self.run_directory(report=json.loads(text), torn=False)
        files = [str(self.directory / name) for name in ("report.json", "stats.jsonl", "metrics.log", "box.json")]
        script = str(REPO / "deploy" / "scripts" / "load-summary.py")
        result = subprocess.run([sys.executable, "-B", script, *files], capture_output=True, text=True, encoding="utf-8")
        self.assertEqual((0, ""), (result.returncode, result.stderr))
        lines = result.stdout.splitlines()
        # Under each phase that had a window of its own: the box, with its steal.
        hold = lines.index(next(line for line in lines if line.startswith("hold-20 ")))
        own = lines[hold:lines.index("", hold)]
        self.assertIn("    box cpu user 50.0% system 0.0% iowait 0.0% idle 48.0%  steal avg 2.00% p99 2.00% max 2.00%  (4 windows of the host's /proc/stat)", own)
        self.assertEqual(2, sum(1 for line in lines if line.startswith("    box cpu user ")), result.stdout)
        # At its end, the box in load-box.py's own sentences — the stolen box among them.
        self.assertEqual(["the box (deploy/scripts/load-box.py, box.json):"] + ["    " + note for note in recorded["notes"]], lines[-1 - len(recorded["notes"]):])
        self.assertTrue(lines[-1].startswith("    THE BOX WAS STOLEN FROM during this run"), lines[-1])
        # Without a box named, the summary is the one it always was: not a line about it.
        without = subprocess.run([sys.executable, "-B", script, *files[:3]], capture_output=True, text=True, encoding="utf-8")
        self.assertEqual(0, without.returncode, without.stderr)
        self.assertNotIn("box", without.stdout)
        # A box named and not there: said, in one line.
        missing = subprocess.run([sys.executable, "-B", script, *files[:3], str(self.directory / "none.json")], capture_output=True, text=True, encoding="utf-8")
        self.assertEqual(["the box (deploy/scripts/load-box.py, box.json):", "    the box: nothing was recorded of it for this run (no box.json)"],
                         missing.stdout.splitlines()[-2:])

    @classmethod
    def setUpClass(cls):
        summary_spec = importlib.util.spec_from_file_location("load_summary", REPO / "deploy" / "scripts" / "load-summary.py")
        cls.summary = importlib.util.module_from_spec(summary_spec)
        summary_spec.loader.exec_module(cls.summary)

    def test_a_phase_shows_the_hosts_cpu_and_what_was_stolen_of_it(self):
        recorded = {"phases": {"hold-20": {"windows": 48, "user": 41.2, "system": 12.04, "iowait": 0.3, "idle": 44.06, "steal": {"avg": 2.4, "p99": 6.1, "max": 7.0}},
                               "ramp-20": {"windows": 0}}}
        self.assertEqual("    box cpu user 41.2% system 12.0% iowait 0.3% idle 44.1%  steal avg 2.40% p99 6.10% max 7.00%  (48 windows of the host's /proc/stat)",
                         self.summary.box_line(recorded, "hold-20"))
        # A phase no window lay inside, a phase the box does not know, and a run without a box: no line, and no number.
        for box_, name in ((recorded, "ramp-20"), (recorded, "shutdown"), (None, "hold-20"), ({}, "hold-20")):
            with self.subTest(name=name):
                self.assertIsNone(self.summary.box_line(box_, name))


if __name__ == "__main__":
    unittest.main()
