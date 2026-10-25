"""Tests of deploy/scripts/load.sh where a disruption meets Tài Xỉu (docs/THIET-KE-P5.md §7: V5, V6, V7, V16): the real
load.sh, load-taixiu.sh, gamehost.sh, load-summary.py and load-verdict.py run in a sandbox whose docker is a stand-in
(tools/staging_stand_in.py) scripted with what the staging stack would answer. They hold the scripts to what they do and
in which order — wait for the phase, then act; read the game when the container has exited, then start it — to a record
the verdict can read, and to the verdict's exit code. What Docker, PostgreSQL and the game host really do is staging's to
show (tools/vps.sh load); here a wrong answer is scripted to see the run fail."""
import importlib.util
import json
import os
import pathlib
import re
import shutil
import subprocess
import tempfile
import unittest

import staging_stand_in
from hermetic import argv, reached, refusing
from test_gamehost import slots

REPO = pathlib.Path(__file__).resolve().parent.parent
SCRIPTS =["load.sh", "load-taixiu.sh", "load-tables.sh", "load-verdict.py", "load-summary.py", "load-box.py", "gamehost.sh", "prune-load-reports.sh"]
spec = importlib.util.spec_from_file_location("load_verdict", REPO / "deploy" / "scripts" / "load-verdict.py")
lv = importlib.util.module_from_spec(spec)
spec.loader.exec_module(lv)

PROJECT = "platform-staging"
BLUE = PROJECT + "-gamehost-blue-1"
GREEN = PROJECT + "-gamehost-green-1"
KILLER = PROJECT + "-load-killer"
TAG = "a" * 40
PLAYERS = 20
SOCKETS = 2 * PLAYERS
BETTORS = PLAYERS // 10
CLEAN = "Reconciliation clean: examined 30 accounts, 90 transactions, 300 entries; outbox 0 pending, oldest 00:00:00"
NOT_CLEAN = "Reconciliation NOT clean: 1 violations after examining 30 accounts, 90 transactions, 300 entries; outbox 0 pending, oldest 00:00:00"
LATENCY = {"count": 10, "p50": 1.0, "p90": 2.0, "p95": 2.0, "p99": 3.0, "p999": 4.0, "max": 5.0}


def moment(status, closes="@now+30000", watched="null", epoch=7):
    """A row of load-taixiu.sh's moment: the live round's id (status None: none is live), the lease's epoch, the JSON."""
    live = "null"
    if status:
        live = ('{"id" : 41, "sid" : 41, "status" : %d, "betMs" : 50000, "payMs" : 15000, "opensAtMs" : @now-20000, "closesAtMs" : %s}'
                % (status, closes))
    return '%d|%d|{"round" : %s, "watched" : %s, "leaseEpoch" : %d, "atMs" : @now}' % (41 if status else 0, epoch, live, watched, epoch)


def after(status, voided=0, opened=2, stuck=0, epoch=8):
    """The row of load-taixiu.sh's `after`: how round #41 ended, and what the run counted."""
    return ('{"round" : {"id" : 41, "sid" : 41, "status" : %d, "closedAtMs" : 1, "settledAtMs" : null, "voidedAtMs" : null}, "settled" : 4, '
            '"voided" : %d, "openedAfter" : %d, "stuck" : %d, "leaseEpoch" : %d, "atMs" : @now}' % (status, voided, opened, stuck, epoch))


def last_seconds(closes):
    """A row of the moment for a run aimed at round #41's last seconds: open, and closing that many ms after this look —
    @t0, the stand-in's clock when it is first asked: what the run reads at its end is told from the same instant."""
    return moment(lv.OPEN, closes="@t0+%d" % closes)


def after_the_close(closes, settled=9_020, epoch=8, acquired=500):
    """The row of `after` for such a run: round #41 closed 40 ms after its close time and settled that long after it closed;
    the lease taken — once: epoch 8 — half a second after the close."""
    closed = closes + 40
    return ('{"round" : {"id" : 41, "sid" : 41, "status" : 3, "closedAtMs" : @t0%+d, "settledAtMs" : @t0%+d, "voidedAtMs" : null}, "settled" : 4, '
            '"voided" : 0, "openedAfter" : 2, "stuck" : 0, "leaseEpoch" : %d, "leaseAcquiredAtMs" : @t0%+d, "atMs" : @now}'
            % (closed, closed + settled, epoch, closed + acquired))


def phase_report(name, start, end, sockets, players, **more):
    """A phase of the generator's report, as Platform.LoadGen writes it."""
    taixiu = {"rounds": 2, "sent": 100, "taken": 95, "staked": 950000, "refused": {"closed": 5}, "skipped": 0, "skippedPending": 0, "lost": 3,
              "notices": 0, "overdueAtEnd": 0, "pendingAtEnd": 0, "snapshots": players, "resnapshots": 0, "confirm": LATENCY,
              "newRoundSpread": LATENCY, "resultSpread": LATENCY,
              "refresh": {"sent": 60, "answered": 60, "unanswered": 0, "latency": LATENCY}, "chat": {"sent": 4, "skipped": 1, "received": 80, "refused": 0}}
    report = {"name": name, "startedAt": start, "endedAt": end, "socketsAtEnd": sockets, "playersAtEnd": players, "pong": LATENCY,
              "connect": LATENCY, "logIn": LATENCY, "events": {}, "reconnectingAtEnd": 0, "reconnect": dict(LATENCY, count=0), "recovered": {},
              "balancesKept": 0, "taiXiu": taixiu,
              "generatorGc": {"pauseMs": 12.0, "gen0": 3, "gen1": 1, "gen2": 0, "allocatedMb": 64.0, "serverGc": False, "heaps": 1}}
    report.update(more)
    return report


def generator_report(recovered=None, problems=None, kept=0, reconnect=True, bettors=BETTORS):
    """What the generator reports of a run of PLAYERS players: the stand-in sets its instants (the hold: from now, an hour)."""
    recovered = recovered or {}
    hold = phase_report("hold-%d" % PLAYERS, "@hold", "@end", SOCKETS, PLAYERS, events=dict(problems or {}), recovered=recovered, balancesKept=kept,
                        reconnect=dict(LATENCY, count=sum(recovered.values()), p95=2000.0))
    return {"startedAt": "@ramp", "endedAt": "@shutdown", "problems": dict(problems or {}), "reconnectAttempts": {}, "cutShort": False,
            "settings": {"steps": [PLAYERS], "rampPerSecond": 100, "miniGame": True, "reconnect": reconnect,
                         "taiXiu": {"betsPerSecond": 5 if bettors else 0, "bettorEvery": 10, "bettors": bettors, "windowSeconds": 45}},
            "phases": [phase_report("ramp-%d" % PLAYERS, "@ramp", "@hold", SOCKETS, PLAYERS), hold, phase_report("shutdown", "@end", "@shutdown", 0, 0)]}


# --- V16: a run that bets with nothing disrupted. The stand-in's hold lasts an hour: 55 rounds of 65 s fit in it, each owed
# 5 bets a second over 45 s.
V16_ROUNDS = 55
V16_BETS = V16_ROUNDS * 5 * 45
NO_SAMPLE = dict(LATENCY, count=0)


def v16_report(problems=None, **hold_taixiu):
    """What the generator reports of a run that bet in every round of its hold, every bet taken at 10,000."""
    def bets(rounds, sent):
        taixiu = phase_report("", "", "", 0, 0)["taiXiu"]
        taixiu.update(rounds=rounds, sent=sent, taken=sent, staked=sent * 10_000, refused={}, lost=0, confirm=dict(LATENCY, count=sent))
        return taixiu
    report = generator_report(reconnect=False, problems=problems)
    report["settings"]["taiXiu"].update(minStake=1_000, maxStake=20_000)
    ramp, hold, shutdown = report["phases"]
    ramp["taiXiu"], hold["taiXiu"], shutdown["taiXiu"] = bets(0, 0), dict(bets(V16_ROUNDS, V16_BETS), **hold_taixiu), bets(0, 0)
    # Every lobby asked for its balance at each round's 1002, 1004 and reveal, a bettor's after each bet taken too; all answered.
    asked = 3 * V16_ROUNDS * PLAYERS + V16_BETS
    hold["taiXiu"]["refresh"] = {"sent": asked, "answered": asked, "unanswered": 0, "latency": dict(LATENCY, count=3 * V16_ROUNDS * PLAYERS),
                                 "kept": 3 * V16_ROUNDS * (PLAYERS - BETTORS)}
    # Every player was in before the hold began.
    hold.update(logIn=NO_SAMPLE, connect=NO_SAMPLE)
    return report


def v16_after(count=V16_BETS, staked=V16_BETS * 10_000, **counts):
    """The row of load-taixiu.sh's `after` for such a run: no round met, the rounds settled, the bets the database holds."""
    tally = dict({"settled": V16_ROUNDS, "voided": 0, "stuck": 0}, **counts)
    return ('{"round" : null, "settled" : %d, "voided" : %d, "openedAfter" : %d, "stuck" : %d, "leaseEpoch" : 7, "atMs" : @now, "roundMs" : 65000, '
            '"bets" : {"count" : %d, "staked" : %d}}' % (tally["settled"], tally["voided"], V16_ROUNDS, tally["stuck"], count, staked))


# What the serving gamehost's metrics line says of the narrator over the run: every close and new round told, in time.
V16_METRICS = {"timings": {"taixiu.narrator.lag|close": {"count": V16_ROUNDS, "p50": 120.0, "p99": 210.0, "max": 230.0},
                           "taixiu.narrator.lag|open": {"count": V16_ROUNDS, "p50": 110.0, "p99": 190.0, "max": 200.0},
                           "taixiu.bet.confirm": {"count": V16_BETS, "p50": 2.0, "p99": 9.0, "max": 30.0}},
               # ... and of the balances it was asked: each lobby's at each round's 1002, 1004 and reveal, all answered.
               "counts": {"realtime.balance.asks|answered": 3 * V16_ROUNDS * PLAYERS}}

# A look at the lease by load-taixiu.sh, up to the round it asks about.
LEASE_LOOK = "SELECT l.epoch, coalesce((SELECT r.status FROM game.round AS r"
# What a kill sets off in the stand-in, so that the watch on the lease is held to WHEN it runs: Docker restarts the
# container only when the lease is looked at after the kill. A watch that began once the container was back — after the
# very seconds it is there to see — would wait for a restart that never comes, and the run would not pass.
RESTARTED_UNDER_THE_WATCH = {"look lease": {"containers": {BLUE: {"restarts": 1}}}}
# The looks of a wait at a round's last moments: the kill's, and a switch's or a stop's (load-taixiu.sh closing, guard).
KILL_MOMENT = "r.closes_at - interval '800 milliseconds'"
GUARD_MOMENT = "r.closes_at - interval '4000 milliseconds'"
SWITCH_IN_GUARD = "the old colour was told to stop inside the driver's guard"
STOP_IN_GUARD = "the stop was sent inside the driver's guard"
CRASH = dict(recovered={"none": SOCKETS}, problems={"connect.failed:http-502": 7}, kept=PLAYERS - BETTORS)
SWITCH = dict(recovered={"1012": SOCKETS})
STOP = dict(recovered={"1012": SOCKETS}, problems={"connect.failed:http-502": 30}, kept=PLAYERS - BETTORS)
BETS = ["--taixiu-bets-per-second", "5"]
# The host's CPU counters as the kernel writes them (/proc/stat), for the sampler to read: all CPUs, then each of eight —
# user, nice, system, idle, iowait, irq, softirq, steal, guest, guest_nice — and lines that are no CPU's.
PROC_STAT = "cpu  8000 80 4000 720000 320 40 48 560 0 0\n" + "".join(
    "cpu%d 1000 10 500 90000 40 5 6 70 0 0\n" % number for number in range(8)) + "intr 123456 7 8\nctxt 99\nbtime 1760000000\n"
ROLE = "platform_app"
CADDY = PROJECT + "-caddy-1"
POSTGRES = PROJECT + "-postgres-1"
GENERATOR = "id-of-the-generator"
# What PostgreSQL's log of a pinned run holds (log_min_duration_statement at 20 ms) — with what must never reach a report:
# here its parameters were logged too, and a statement carries a value in its own text.
SECRETS = ("7412345", "250000", "nguyenvana")
POSTGRES_LOG = [
    "2026-10-10 11:00:07.120 UTC [77] LOG:  duration: 23.456 ms  execute <unnamed>: COMMIT",
    "2026-10-10 11:00:07.300 UTC [77] LOG:  duration: 41.000 ms  execute _auto12: INSERT INTO game.bet (round_id, player_id, amount) VALUES ($1, $2, $3)",
    "2026-10-10 11:00:07.301 UTC [77] DETAIL:  Parameters: $1 = '41', $2 = '7412345', $3 = '250000'",
    "2026-10-10 11:00:08.000 UTC [78] LOG:  duration: 30.100 ms  statement: SELECT 7412345, 'nguyenvana'",
    "2026-10-10 11:00:12.250 UTC [77] LOG:  duration: 20.500 ms  execute <unnamed>: COMMIT",
    "2026-10-10 11:00:14.000 UTC [81] LOG:  checkpoint starting: time"]
# --- The card tables (docs/THIET-KE-P6.md §5.18, P6.8): 16 of the 20 players seated, 2 of them bettors; the run without
# the tables that a run with them is compared with (load.sh --baseline).
SEATED = 16
TABLES_BASELINE = "20261011T080000Z"


def seated(report, bettors=2, hold_rounds=300, wind_down=10):
    """A generator's report whose first SEATED players sat at the tables: 8 tables, 300 rounds in the hour of the hold."""
    report["settings"]["tables"] = {"players": SEATED, "bettors": bettors, "atFour": 0, "stake": 100, "thinkLeastMs": 300.0, "thinkMostMs": 1500.0}
    for phase, rounds in zip(report["phases"], (0, hold_rounds, wind_down)):
        phase["tables"] = {"joined": 0, "rounds": rounds, "moves": 10 * rounds, "stoodUp": 0, "left": 0, "startsRefused": 0, "alone": 0,
                           "missed": {}, "move": dict(LATENCY, count=10 * rounds), "finish": NO_SAMPLE, "deal": NO_SAMPLE}
    return report


def tables_after(settled=310, voided=0, switch="null"):
    """The row of load-tables.sh's `after`: the seated players' rounds, nothing left open."""
    return ('{"rounds" : {"playing" : 0, "settled" : %d, "voided" : %d, "quarantined" : 0}, "voidReasons" : {}, "machineTurns" : 0, '
            '"openTables" : 0, "openSeats" : 0, "stacks" : 0, "switch" : %s, "atMs" : @now}' % (settled, voided, switch))


# Runs load.sh behind the scenes and lets its generator end only once the run has pinned it — or the run has ended
# without starting one; SEND, when set, is a signal sent to load.sh while the generator still runs.
HELD = """bash deploy/scripts/load.sh "$@" > "$CAPTURE/stdout" 2> "$CAPTURE/stderr" &
pid=$!
until compgen -G "$HOME/load-reports/*/pin-generator.txt" > /dev/null || ! kill -0 "$pid" 2> /dev/null; do sleep 0.05; done
if [ -n "${SEND:-}" ]; then kill -s "$SEND" "$pid"; fi
: > "$RELEASE"
wait "$pid"
echo "$?" > "$CAPTURE/code"
"""


@unittest.skipUnless(shutil.which("bash") and shutil.which("git"), "bash scripts in a git checkout")
class LoadChaosTests(unittest.TestCase):
    def setUp(self):
        self.tmp = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.home = self.tmp / "home"
        staging = self.home / "staging"
        (staging / "loadgen").mkdir(parents=True)
        # A staging stack left up by `stage --keep`: its env file, blue serving, players seeded.
        (staging / ".env").write_text("X=1\n", newline="\n")
        (staging / "gamehost.env").write_text("ACTIVE=blue\nBLUE_TAG=%s\nGREEN_TAG=\n" % TAG, newline="\n")
        (staging / "loadgen" / "credentials.jsonl").write_text("{}\n" * PLAYERS, newline="\n")
        # The checkout: the real scripts under test; the ones that tag and verify images are stubs.
        self.checkout = self.tmp / "checkout"
        scripts = self.checkout / "deploy" / "scripts"
        scripts.mkdir(parents=True)
        (self.checkout / "docs").mkdir()
        for name in SCRIPTS:
            shutil.copy(REPO / "deploy" / "scripts" / name, scripts / name)
        for name in ("compose.yml", "compose.staging.yml"):
            (self.checkout / "deploy" / name).write_text("services: {}\n", newline="\n")
        (scripts / "tags.sh").write_text(
            "export API_TAG=%s GAMEHOST_TAG=%s MIGRATOR_TAG=%s WORKER_TAG=%s LOADGEN_TAG=%s GAMEHOST_BLUE_TAG=%s GAMEHOST_GREEN_TAG=%s\n" % ((TAG,) * 7),
            newline="\n")
        (scripts / "verify-revision.sh").write_text("exit 0\n", newline="\n")
        for arguments in (["init", "-q"], ["config", "user.email", "tests@localhost"], ["config", "user.name", "tests"],
                          ["config", "core.autocrlf", "false"], ["add", "-A"], ["commit", "-qm", "checkout"]):
            subprocess.run(["git", "-C", str(self.checkout)] + arguments, check=True, capture_output=True)
        self.stand_in = str(self.tmp / "stand-in")
        self.reached = str(self.tmp / "reached")
        # Whatever else the scripts might reach in CI on the VPS: refused, and noted.
        refusing(self.stand_in, "ssh", "curl")
        staging_stand_in.shims(self.stand_in, short_sleeps=True)

    def load(self, *arguments, answers=None, on=None, reconcile=(0, CLEAN), report=None, metrics=None, generator_exit=0, pinned=None, send=None,
             stack=None, **environment):
        """Runs load.sh in the sandbox against a stack scripted this way; returns its result. pinned: what the stand-in holds
        for a pinned run ({"role", "pin", "postgres_log"}) — its generator then runs until the run has pinned it (or has
        ended without starting one), and `send` is a signal sent to load.sh while it still runs. stack: more of the stand-in's
        state (its "slots" and "tables": a stack with the card tables)."""
        running = {"running": True, "restarts": 0, "exit": 0, "revision": TAG}
        state = {"home": str(self.home), "tag": TAG, "answers": dict({"length": ["65000"]}, **(answers or {})), "on": on or {}, "metrics": metrics,
                 "containers": {name: dict(running) for name in (BLUE, PROJECT + "-postgres-1", PROJECT + "-worker-1", PROJECT + "-caddy-1")},
                 "reconcile": {"exit": reconcile[0], "line": reconcile[1], "errors": ["a violation"] if reconcile[0] == 1 else []},
                 "generator": {"seconds": 1, "exit": generator_exit, "report": report or generator_report()}}
        state.update(stack or {})
        release = self.tmp / "release"
        release.unlink(missing_ok=True)
        if pinned is not None:
            for name, fields in pinned.get("containers", {}).items():
                state["containers"][name].update(fields)
            state.update({key: value for key, value in pinned.items() if key != "containers"})
            state["generator"].update(seconds=0, until=str(release))
        staging_stand_in.install(self.stand_in, state)
        # The host's CPU counters and its count of CPUs: the sandbox's own, never the machine's that runs the tests.
        (self.tmp / "proc-stat").write_text(PROC_STAT, newline="\n")
        # No memory watchdog: it is the VPS's to protect (LOAD_MIN_AVAILABLE_MB), and reads the machine running the tests.
        environment = dict(dict(os.environ, HOME=self.home.as_posix(), PATH=self.stand_in + os.pathsep + os.environ["PATH"], REACHED=self.reached,
                                LOAD_MIN_AVAILABLE_MB="0", LOAD_PROC_STAT=(self.tmp / "proc-stat").as_posix(), LOAD_CPUS="8"), **environment)
        words = ["--steps", str(PLAYERS), "--ramp-per-second", "100", "--step-hold", "1s", *arguments]
        if pinned is None:
            result = subprocess.run(argv("bash", "deploy/scripts/load.sh", *words), cwd=self.checkout, capture_output=True, text=True, encoding="utf-8",
                                    env=environment)
        else:
            capture = self.tmp / "capture"
            shutil.rmtree(capture, ignore_errors=True)
            capture.mkdir()
            (self.tmp / "held.sh").write_text(HELD, newline="\n")
            environment.update(CAPTURE=capture.as_posix(), RELEASE=release.as_posix(), SEND=send or "")
            held = subprocess.run(argv("bash", (self.tmp / "held.sh").as_posix(), *words), cwd=self.checkout, capture_output=True, text=True,
                                  encoding="utf-8", env=environment, timeout=600)
            self.assertEqual("", held.stderr)
            result = subprocess.CompletedProcess(words, int((capture / "code").read_text().strip()), (capture / "stdout").read_text(encoding="utf-8"),
                                                 (capture / "stderr").read_text(encoding="utf-8"))
        self.assertEqual("", staging_stand_in.unexpected(self.stand_in), result.stdout + result.stderr)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def out(self):
        """The run's report directory (the baseline of a run with the tables is another run's)."""
        runs = [run for run in (self.home / "load-reports").iterdir() if run.name != TABLES_BASELINE]
        self.assertEqual(1, len(runs), runs)
        return runs[0]

    def record(self):
        return json.loads((self.out() / "disruption.json").read_text(encoding="utf-8"))

    def verdict(self):
        return (self.out() / "verdict.txt").read_text(encoding="utf-8").splitlines()

    def places(self, text, after=0):
        """Where the calls containing a text stand among the stand-in's calls, from a place on: one at least.
        The log is written by every process of the run at once — the disruption, the sampler's loop (three calls a
        sample), the watch on the lease: only what the script under test does in sequence has an order in it. Two places
        tell which call came first; how far apart they stand tells nothing."""
        noted = staging_stand_in.calls(self.stand_in)
        places = [i for i, call in enumerate(noted) if i >= after and text in call]
        self.assertTrue(places, "no call contains %r after %d:\n%s" % (text, after, "\n".join(noted)))
        return places

    def first(self, text, after=0):
        """Where the first call containing a text stands among the stand-in's calls, from a place on."""
        return self.places(text, after)[0]

    def assertPassed(self, result, summary):
        self.assertEqual(0, result.returncode, result.stdout + result.stderr + "\n".join(self.verdict()))
        self.assertTrue(self.verdict()[-1].startswith("PASS " + summary), self.verdict()[-1])

    # --- V5: kill ---------------------------------------------------------------------------------------------------
    def kill_in_betting(self, ended):
        return self.load(
            "--final-hold", "10s", *BETS, "--kill-after", "1s", "--taixiu-phase", "betting", report=generator_report(**CRASH),
            # The round is not in betting at the first look; the lease is taken back at the second look after the kill.
            answers={"betting": ["", moment(lv.OPEN)], "lease": ["7|1|@now"], "after": [after(ended, voided=1 if ended == lv.VOIDED else 0)]},
            on={"kill": {"answers": {"lease": ["7|1|@now", "8|1|@now"]}, "on": RESTARTED_UNDER_THE_WATCH}})

    def test_a_kill_waits_for_betting_watches_the_lease_and_passes_when_the_round_went_on(self):
        result = self.kill_in_betting(lv.SETTLED)
        # Healthy again, which the stand-in's container only is once the lease was looked at after the kill.
        self.assertPassed(result, "V13+V5 (kill)")
        # It looked until the round was in betting, and only then killed.
        seen = self.first("r.opens_at + interval", after=self.first("r.opens_at + interval") + 1)
        killed = self.first("--pid=host --network none --label platform.scratch=1 mcr.microsoft.com/dotnet/sdk:10.0 bash -c kill -9 4242")
        self.assertLess(seen, killed)
        # The watch on the lease: begun once the round was seen, it looked after the kill, and its last look came before
        # the disruption's next step — the connections the dead process left.
        looks = self.places(LEASE_LOOK + " WHERE r.id = 41)")
        self.assertLess(seen, looks[0])
        self.assertGreater(looks[-1], killed)
        self.assertLess(looks[-1], self.first("backend_start <"))
        record = self.record()
        self.assertEqual(("betting", True, 41, lv.OPEN), (record["taiXiu"]["phase"], record["taiXiu"]["wait"]["ok"],
                                                          record["taiXiu"]["then"]["round"]["id"], record["taiXiu"]["then"]["round"]["status"]))
        lease = record["taiXiu"]["lease"]
        self.assertEqual((7, 8), (lease["before"], lease["after"]))
        self.assertLessEqual(lease["firstChangedMs"], record["taiXiu"]["then"]["round"]["closesAtMs"])
        self.assertGreater(record["taiXiu"]["killedMs"], record["taiXiu"]["then"]["atMs"] - 1000)
        self.assertEqual((lv.SETTLED, True, CLEAN), (record["taiXiuAfter"]["round"]["status"], record["reconciliationClean"], record["reconciliation"]))
        # The reconciliation ran in the worker's container, after the generator had gone.
        self.assertLess(self.first("loadgen run --credentials"), self.first("exec %s-worker-1 dotnet Platform.Worker.dll reconcile" % PROJECT))
        self.assertIn("taixiu after the run: reconciliation clean: true (%s)" % CLEAN, (self.out() / "summary.txt").read_text(encoding="utf-8"))
        self.assertIn("exit 0: " + CLEAN, (self.out() / "reconcile.log").read_text(encoding="utf-8"))

    def test_a_kill_in_betting_whose_round_was_voided_fails_its_verdict(self):
        result = self.kill_in_betting(lv.VOIDED)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIsNone(lv.failed_exactly(self.verdict(), ["the round the kill met ended as the owner's E7 decides"]), "\n".join(self.verdict()))

    def test_a_kill_aimed_at_the_close_has_its_helper_running_before_it_waits_and_passes_when_the_round_was_voided(self):
        result = self.load(
            "--final-hold", "10s", *BETS, "--kill-after", "1s", "--taixiu-phase", "closing", report=generator_report(**CRASH),
            # Seen half a second before its close; eight looks after the kill — more than that half second — find the round
            # still open under the old epoch, then the restarted process holds the lease and has frozen the round.
            answers={"closing": ["", moment(lv.OPEN, closes="@now+500")], "lease": ["7|1|@now"], "after": [after(lv.VOIDED, voided=1)]},
            on={"kill": {"answers": {"lease": ["7|1|@now"] * 8 + ["8|5|@now"]}, "on": RESTARTED_UNDER_THE_WATCH}})
        self.assertPassed(result, "V13+V5 (kill)")
        helper = self.first("run -d --rm --pid=host --network none --label platform.scratch=1 --name %s mcr.microsoft.com/dotnet/sdk:10.0 sleep 300" % KILLER)
        # The kill's own last moments — not the seconds a switch or a stop is aimed at.
        seen = self.first(KILL_MOMENT)
        self.assertEqual(self.places(KILL_MOMENT), self.places("milliseconds'"))
        killed = self.first("exec %s bash -c kill -9 4242" % KILLER)
        self.assertLess(helper, seen)
        self.assertLess(seen, killed)
        # And it is gone once it has killed.
        self.first("rm -f " + KILLER, after=killed)
        taixiu = self.record()["taiXiu"]
        self.assertGreaterEqual(taixiu["lease"]["lastUnchangedOpenMs"], max(taixiu["then"]["round"]["closesAtMs"], taixiu["killedMs"]))
        self.assertTrue(any(line.startswith("ok   the kill made the driver miss the round's close") for line in self.verdict()), self.verdict())

    def test_a_phase_that_never_comes_is_recorded_and_nothing_is_killed(self):
        # Rounds of 1 s: two of them, and no betting phase in either.
        result = self.load("--final-hold", "10s", *BETS, "--kill-after", "1s", "--taixiu-phase", "betting", report=generator_report(**CRASH),
                           answers={"length": ["1000"], "betting": [""], "after": [after(lv.SETTLED)]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        record = self.record()
        self.assertEqual((False, "the game was not seen in its betting phase: nothing was done"), (record["ok"], record["reason"]))
        self.assertEqual((False, None), (record["taiXiu"]["wait"]["ok"], record["taiXiu"]["then"]))
        self.assertIn("no round was seen in its betting phase within 2 rounds (2 s)", record["taiXiu"]["wait"]["reason"])
        self.assertFalse([call for call in staging_stand_in.calls(self.stand_in) if "kill -9" in call])
        self.assertTrue(self.verdict()[0].startswith("FAIL the kill ran and succeeded"), self.verdict())

    def test_a_kill_of_a_run_that_does_not_bet_reads_nothing_of_the_game(self):
        # V13 as before P5.5c.
        result = self.load("--final-hold", "10s", "--kill-after", "1s", report=generator_report(bettors=0, recovered={"none": SOCKETS}, kept=PLAYERS),
                           on={"kill": {"containers": {BLUE: {"restarts": 1}}}})
        self.assertPassed(result, "V13 (kill)")
        record = self.record()
        self.assertFalse({"taiXiu", "taiXiuAfter", "reconciliationClean"} & set(record), record)
        noted = staging_stand_in.calls(self.stand_in)
        # Nothing of the game but the look every run takes first: the earlier runs' bets, settled.
        self.assertFalse([call for call in noted if ("game." in call and "r.status IN (1, 2, 5)" not in call
                                                     and "game.card_round WHERE status = 1" not in call) or "reconcile" in call], noted)
        self.assertFalse((self.out() / "taixiu.json").exists())

    # --- V6: switch -------------------------------------------------------------------------------------------------
    def test_a_switch_waits_for_its_phase_between_the_new_colours_start_and_the_old_ones_stop(self):
        result = self.load("--final-hold", "10s", *BETS, "--switch-after", "1s", "--taixiu-phase", "paying", report=generator_report(**SWITCH),
                           answers={"paying": ["", "", moment(lv.CLOSED)], "after": [after(lv.SETTLED)]})
        self.assertPassed(result, "V9+V6 (switch)")
        started = self.first("--profile green up -d --no-build --no-deps --wait gamehost-green")
        # The third look saw the round closed: the old colour is stopped after it, and after no other.
        looks = self.places("AND (r.status = 2)")
        stopped = self.first("stop -t 90 " + BLUE)
        self.assertLess(started, looks[0])
        self.assertEqual(3, len(looks), looks)
        self.assertLess(looks[2], stopped)
        record = self.record()
        self.assertEqual((BLUE, GREEN, False), (record["before"]["container"], record["after"]["container"], record["before"]["runningAfter"]))
        self.assertEqual(("paying", lv.CLOSED, 7), (record["taiXiu"]["phase"], record["taiXiu"]["then"]["round"]["status"], record["taiXiu"]["then"]["leaseEpoch"]))
        self.assertEqual("ACTIVE=green", (self.home / "staging" / "gamehost.env").read_text().splitlines()[0])

    def test_a_switch_that_voided_its_round_fails_its_verdict(self):
        result = self.load("--final-hold", "10s", *BETS, "--switch-after", "1s", "--taixiu-phase", "betting", report=generator_report(**SWITCH),
                           answers={"betting": [moment(lv.OPEN)], "after": [after(lv.VOIDED, voided=1)]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIsNone(lv.failed_exactly(self.verdict(), ["not one round was voided during the run", "the round live at the switch was settled"]),
                          "\n".join(self.verdict()))

    def test_a_switch_whose_phase_never_comes_still_drains_the_old_colour_and_says_so(self):
        result = self.load("--final-hold", "10s", *BETS, "--switch-after", "1s", "--taixiu-phase", "paying", report=generator_report(**SWITCH),
                           answers={"length": ["1000"], "paying": [""], "after": [after(lv.SETTLED)]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        # The new colour serves already: the old one goes, in its phase or not.
        self.first("stop -t 90 " + BLUE)
        record = self.record()
        self.assertEqual((False, False, None), (record["ok"], record["taiXiu"]["wait"]["ok"], record["taiXiu"]["then"]))

    def test_a_switch_without_a_phase_reads_the_game_when_the_old_colour_is_told_to_stop(self):
        result = self.load("--final-hold", "10s", *BETS, "--switch-after", "1s", report=generator_report(**SWITCH),
                           answers={"now": [moment(lv.OPEN)], "after": [after(lv.SETTLED)]})
        self.assertPassed(result, "V9+V6 (switch)")
        self.assertLess(self.first("--wait gamehost-green"), self.first("AND (true)"))
        self.assertLess(self.first("AND (true)"), self.first("stop -t 90 " + BLUE))
        self.assertIsNone(self.record()["taiXiu"]["phase"])

    # --- V7: stop ---------------------------------------------------------------------------------------------------
    def stop_in_betting(self, at_the_exit, ended):
        return self.load("--final-hold", "10s", *BETS, "--stop-after", "1s", "--taixiu-phase", "betting", report=generator_report(**STOP),
                         answers={"betting": ["", moment(lv.OPEN)], "after": [after(ended, voided=1 if ended == lv.VOIDED else 0)]},
                         on={"stop " + BLUE: {"answers": {"now": [at_the_exit]}}})

    def test_a_stop_reads_the_game_once_the_container_has_exited_then_starts_it_again(self):
        result = self.stop_in_betting(moment(None, watched="4"), lv.VOIDED)
        self.assertPassed(result, "V7 (stop)")
        seen = self.first("r.opens_at + interval", after=self.first("r.opens_at + interval") + 1)
        stopped = self.first("stop -t 90 " + BLUE)
        exited = self.first("FROM game.round AS w WHERE w.id = 41)")
        started = self.first("start " + BLUE, after=stopped)
        self.assertLess(seen, stopped)
        self.assertLess(stopped, exited)
        self.assertLess(exited, started)
        # No other colour was started: nobody to take the rounds over.
        self.assertFalse([call for call in staging_stand_in.calls(self.stand_in) if "gamehost-green" in call and " up " in call])
        record = self.record()
        self.assertEqual((True, 0, True, BLUE), (record["exited"], record["exitCode"], record["healthyAgain"], record["container"]))
        self.assertEqual((None, lv.VOIDED), (record["taiXiu"]["atExit"]["round"], record["taiXiu"]["atExit"]["watched"]))
        self.assertEqual("ACTIVE=blue", (self.home / "staging" / "gamehost.env").read_text().splitlines()[0])
        # "A new round opened after the restart" counts from when the container had exited — not from when the stop began: a
        # round the stopping host itself opened would count.
        statement = staging_stand_in.calls(self.stand_in)[self.first("'stuck'")]
        counted_from = int(re.search(r"r\.opens_at > to_timestamp\((\d+) / 1000\.0\)", statement).group(1))
        self.assertGreaterEqual(counted_from, lv.when(record["stoppedAt"]).timestamp() * 1000)
        # And the round asked about once the run has ended is the one the stop met.
        self.assertIn("FROM game.round AS r WHERE r.id = 41)", statement)

    def test_a_stop_that_left_its_round_open_fails_its_verdict(self):
        result = self.stop_in_betting(moment(lv.OPEN, watched="1"), lv.SETTLED)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIsNone(lv.failed_exactly(self.verdict(), ["the round the stop met was ended before the container had exited",
                                                             "no round was live once the container had exited"]), "\n".join(self.verdict()))

    # --- V6, V7: a round's last seconds ---------------------------------------------------------------------------------
    def assertJudgedOnItsMoment(self, result, check, name):
        """A run aimed at a round's last seconds: what its record says of the moment the old host was told to stop, and
        its verdict held to exactly that. How long this machine took from the look to the stop is not the test's to
        assume: sent inside the window, the run passes; sent later, it fails at the moment's check and at no other."""
        taixiu = self.record()["taiXiu"]
        self.assertEqual(("closing", True, lv.OPEN), (taixiu["phase"], taixiu["wait"]["ok"], taixiu["then"]["round"]["status"]))
        # Sent after the look that saw the round, on the clock that look was taken on; and the record subtracts as it says.
        self.assertGreaterEqual(taixiu["stopSentMs"], taixiu["then"]["atMs"])
        self.assertEqual(taixiu["then"]["round"]["closesAtMs"] - taixiu["stopSentMs"], taixiu["sentBeforeCloseMs"])
        self.assertLessEqual(taixiu["sentBeforeCloseMs"], lv.GUARD_SENT_AT_MOST_MS)
        in_time = taixiu["sentBeforeCloseMs"] >= lv.GUARD_SENT_AT_LEAST_MS
        lines = self.verdict()
        self.assertEqual(1, sum(1 for line in lines if line.startswith(("ok   " if in_time else "FAIL ") + check)), "\n".join(lines))
        if in_time:
            self.assertPassed(result, name)
        else:
            self.assertEqual(1, result.returncode, result.stdout + result.stderr)
            self.assertIsNone(lv.failed_exactly(lines, [check]), "\n".join(lines))
        return taixiu

    def assertMissedItsMoment(self, result, check):
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIsNone(lv.failed_exactly(self.verdict(), [check]), "\n".join(self.verdict()))
        missed = [line for line in self.verdict() if line.startswith("FAIL " + check)][0]
        self.assertIn("it missed its moment: sent ", missed)
        self.assertLess(self.record()["taiXiu"]["sentBeforeCloseMs"], lv.GUARD_SENT_AT_LEAST_MS)

    def switch_at_the_close(self, closes, **after_run):
        # The old colour takes a second to stop (its drain): what is noted once it has stopped is a second late.
        return self.load("--final-hold", "10s", *BETS, "--switch-after", "1s", "--taixiu-phase", "closing", report=generator_report(**SWITCH),
                         answers={"closing": ["", last_seconds(closes)], "after": [after_the_close(closes, **after_run)]},
                         on={"stop " + BLUE: {"seconds": 1}})

    def test_a_switch_whose_new_colour_asked_for_the_lease_twice_is_judged_by_the_leases_stamp(self):
        # D4-1: the first answer lost, the new colour asks again — the epoch two higher, the stamp where it was, after the
        # close. The run passes at who closed the round (sent in time or not, the moment's check is the moment's).
        result = self.switch_at_the_close(3_900, epoch=9)
        closer = [line for line in self.verdict() if "the old colour had closed the round when the new one took the lease" in line]
        self.assertEqual(1, len(closer), self.verdict())
        self.assertTrue(closer[0].startswith("ok   ") and "epoch 7 -> 9" in closer[0], closer)
        self.assertEqual(9, self.record()["taiXiuAfter"]["leaseEpoch"])
        self.assertIn(result.returncode, (0, 1))

    def test_a_switch_whose_new_colour_held_the_lease_before_the_close_fails_however_often_it_asked(self):
        self.switch_at_the_close(3_900, epoch=9, acquired=-2_400)
        closer = [line for line in self.verdict() if "the old colour had closed the round when the new one took the lease" in line]
        self.assertEqual(1, len(closer), self.verdict())
        self.assertTrue(closer[0].startswith("FAIL ") and "2400 ms BEFORE the close" in closer[0], closer)

    def test_a_switch_aimed_at_the_close_waits_for_the_drivers_guard_and_notes_when_it_told_the_old_colour_to_stop(self):
        result = self.switch_at_the_close(3_900)
        self.assertJudgedOnItsMoment(result, SWITCH_IN_GUARD, "V9+V6 (switch)")
        # The new colour serves; then the looks, at the seconds a draining driver closes its round in — the kill's own last
        # moments are not asked for; and the old colour is told to stop after the look that saw them.
        started = self.first("--profile green up -d --no-build --no-deps --wait gamehost-green")
        looks = self.places(GUARD_MOMENT)
        self.assertEqual(looks, self.places("milliseconds'"))
        self.assertIn("clock_timestamp() <= r.closes_at - interval '2000 milliseconds'", staging_stand_in.calls(self.stand_in)[looks[0]])
        self.assertEqual(2, len(looks), looks)
        self.assertLess(started, looks[0])
        self.assertLess(looks[1], self.first("stop -t 90 " + BLUE))
        # The instant noted is the one the old colour was TOLD to stop at: its whole stop — a second here — lies after it.
        record = self.record()
        self.assertGreaterEqual(lv.when(record["done"]).timestamp() * 1000 - record["taiXiu"]["stopSentMs"], 1000)
        # What the verdict judged beside the moment, from the database once the run had ended.
        self.assertEqual((8, record["taiXiuAfter"]["round"]["closedAtMs"] + 500), (record["taiXiuAfter"]["leaseEpoch"], record["taiXiuAfter"]["leaseAcquiredAtMs"]))
        for check in ("the round it met was closed at its time", "the old colour had closed the round when the new one took the lease",
                      "the round it met was settled no earlier than 9000 ms after it closed"):
            self.assertEqual(1, sum(1 for line in self.verdict() if line.startswith("ok   " + check)), "\n".join(self.verdict()))

    def test_a_switch_that_told_the_old_colour_to_stop_too_close_to_the_close_missed_its_moment(self):
        # Seen a second before its close — where the wait's own statement would not have seen it: whatever this machine
        # takes to stop the old colour from there, it is told less than 1.5 s before the close.
        self.assertMissedItsMoment(self.switch_at_the_close(1_000), SWITCH_IN_GUARD)

    def stop_at_the_close(self, closes, **after_run):
        return self.load("--final-hold", "10s", *BETS, "--stop-after", "1s", "--taixiu-phase", "closing", report=generator_report(**STOP),
                         answers={"closing": ["", last_seconds(closes)], "after": [after_the_close(closes, **after_run)]},
                         on={"stop " + BLUE: {"answers": {"now": [moment(None, watched="3")]}, "seconds": 1}})

    def test_a_stop_aimed_at_the_close_waits_for_the_drivers_guard_and_notes_when_it_was_sent(self):
        result = self.stop_at_the_close(3_900)
        taixiu = self.assertJudgedOnItsMoment(result, STOP_IN_GUARD, "V7 (stop)")
        looks = self.places(GUARD_MOMENT)
        self.assertEqual(looks, self.places("milliseconds'"))
        self.assertEqual(2, len(looks), looks)
        stopped = self.first("stop -t 90 " + BLUE)
        self.assertLess(looks[1], stopped)
        # Settled when the container had exited: read then, before it was started again.
        self.assertEqual((None, lv.SETTLED), (taixiu["atExit"]["round"], taixiu["atExit"]["watched"]))
        self.assertLess(stopped, self.first("FROM game.round AS w WHERE w.id = 41)"))
        # The instant noted is the one the stop was SENT at: the whole stop — a second here, its drain — lies after it.
        self.assertGreaterEqual(lv.when(self.record()["stoppedAt"]).timestamp() * 1000 - taixiu["stopSentMs"], 1000)

    def test_a_stop_sent_too_close_to_the_close_missed_its_moment(self):
        self.assertMissedItsMoment(self.stop_at_the_close(1_000), STOP_IN_GUARD)

    def test_a_stop_at_the_close_whose_round_was_settled_at_once_fails_at_the_settlement(self):
        # As a drain settled before review round 2, and as load-self-test.sh's v7-early makes it settle: 3 s after the close.
        result = self.stop_at_the_close(1_000, settled=3_050)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIsNone(lv.failed_exactly(self.verdict(), [STOP_IN_GUARD, "the round it met was settled no earlier than 9000 ms after it closed"]),
                          "\n".join(self.verdict()))

    def stop_in_paying(self, settled):
        """A stop aimed at paying: round #41 met closed two seconds ago, settled that long after its close — by the
        stopping driver, nobody else is there —, and the game read once the container had exited: settled."""
        return self.load("--final-hold", "10s", *BETS, "--stop-after", "1s", "--taixiu-phase", "paying", report=generator_report(**STOP),
                         answers={"paying": ["", moment(lv.CLOSED, closes="@t0-2040")], "after": [after_the_close(-2_040, settled=settled)]},
                         on={"stop " + BLUE: {"answers": {"now": [moment(None, watched="3")]}}})

    def test_a_stop_that_met_a_closed_round_is_held_to_the_nine_seconds_of_any_settlement(self):
        result = self.stop_in_paying(9_020)
        self.assertPassed(result, "V7 (stop)")
        record = self.record()
        self.assertEqual(("paying", lv.CLOSED), (record["taiXiu"]["phase"], record["taiXiu"]["then"]["round"]["status"]))
        asked = [line for line in self.verdict() if "settled no earlier than 9000 ms after it closed" in line]
        self.assertEqual(1, len(asked), self.verdict())
        self.assertIn("settled 9020 ms after", asked[0])

    def test_a_stop_that_met_a_closed_round_settled_at_once_fails_at_the_settlement_alone(self):
        result = self.stop_in_paying(3_050)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIsNone(lv.failed_exactly(self.verdict(), ["the round it met was settled no earlier than 9000 ms after it closed"]),
                          "\n".join(self.verdict()))

    def test_a_stop_aimed_elsewhere_notes_the_instant_too_and_is_not_judged_on_it(self):
        result = self.stop_in_betting(moment(None, watched="4"), lv.VOIDED)
        self.assertPassed(result, "V7 (stop)")
        taixiu = self.record()["taiXiu"]
        self.assertEqual(taixiu["then"]["round"]["closesAtMs"] - taixiu["stopSentMs"], taixiu["sentBeforeCloseMs"])
        self.assertFalse([line for line in self.verdict() if "driver's guard" in line or "missed its moment" in line])

    # --- V16: no disruption -----------------------------------------------------------------------------------------
    def v16(self, *arguments, report=None, after_run=None, answers_more=None, **scripted):
        return self.load("--final-hold", "2s", *BETS, *arguments, report=report or v16_report(),
                         answers=dict({"after": [after_run or v16_after()]}, **(answers_more or {})), metrics=V16_METRICS, **scripted)

    def test_a_run_that_bets_without_a_disruption_is_judged_by_v16s_verdict_and_passes(self):
        result = self.v16()
        self.assertPassed(result, "V16 (v16): 19 checks")
        facts = json.loads((self.out() / "taixiu.json").read_text(encoding="utf-8"))
        self.assertEqual(("v16", True, CLEAN, None, 65000, {"count": V16_BETS, "staked": V16_BETS * 10_000}),
                         (facts["kind"], facts["reconciliationClean"], facts["reconciliation"], facts["taiXiuAfter"]["round"],
                          facts["taiXiuAfter"]["roundMs"], facts["taiXiuAfter"]["bets"]))
        self.assertFalse((self.out() / "disruption.json").exists())
        # No round met; the rounds and the bets are counted from the run's own start, on the host's clock.
        statement = staging_stand_in.calls(self.stand_in)[self.first("FROM game.round AS r WHERE r.id = 0)")]
        self.assertIn("b.placed_at >= to_timestamp(%d / 1000.0)" % facts["startedMs"], statement)
        self.assertIn("r.settled_at >= to_timestamp(%d / 1000.0)" % facts["startedMs"], statement)
        self.assertLess(abs(facts["startedMs"] - facts["taiXiuAfter"]["atMs"]), 120_000)
        # One file to read: the summary carries the generator's numbers, the game after the run and the whole verdict.
        summary = (self.out() / "summary.txt").read_text(encoding="utf-8")
        self.assertIn("taixiu after the run: reconciliation clean: true (%s)" % CLEAN, summary)
        self.assertIn("    taixiu 310 sent 60 answered 60 unanswered 0  p50 1.0 p99 3.0 max 5.0 ms (10)  snapshots 0 (again 0)  "
                      "chat sent 4 skipped 1 refused 0, 1011 received 80", summary)
        self.assertTrue(summary.rstrip().endswith("verdict (verdict.txt):\n" + "\n".join(self.verdict())), summary[-600:])
        self.assertIn("load: generator exit 0, verdict exit 0; files in ", result.stdout)

    def test_the_verdicts_exit_is_the_runs_whatever_the_generator_said(self):
        # The generator found nothing wrong; the database holds one bet fewer than it calls taken.
        result = self.v16(after_run=v16_after(count=V16_BETS - 1, staked=(V16_BETS - 1) * 10_000))
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIsNone(lv.failed_exactly(self.verdict(), ["the database holds the bets the run calls taken"]), "\n".join(self.verdict()))
        self.assertIn("load: generator exit 0, verdict exit 1; files in ", result.stdout)
        self.assertIn("FAIL V16 (v16): 19 checks", (self.out() / "summary.txt").read_text(encoding="utf-8"))

    def test_a_problem_of_the_generators_own_fails_the_verdict_at_its_check(self):
        result = self.v16(report=v16_report(problems={"lobby.refresh.unanswered": 3}), generator_exit=1)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIsNone(lv.failed_exactly(self.verdict(), ["the generator ended with no problem of its own"]), "\n".join(self.verdict()))

    def test_a_run_that_bets_fails_unless_its_reconciliation_is_clean(self):
        for outcome, wanted in (((1, NOT_CLEAN), False), ((2, "Reconciliation could not run, so the ledger is NOT known to be consistent: x"), None)):
            with self.subTest(outcome=outcome):
                shutil.rmtree(self.home / "load-reports", ignore_errors=True)
                result = self.v16(reconcile=outcome)
                self.assertEqual(1, result.returncode, result.stdout + result.stderr)
                self.assertIsNone(lv.failed_exactly(self.verdict(), ["the ledger and the rounds reconciled clean after the run"]), "\n".join(self.verdict()))
                self.assertIs(wanted, json.loads((self.out() / "taixiu.json").read_text(encoding="utf-8"))["reconciliationClean"])

    def test_a_game_that_could_not_be_read_after_the_run_fails_the_verdict(self):
        result = self.v16(after_run="!")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        failed = [line for line in self.verdict() if line.startswith("FAIL ")]
        for check in ("the hold saw the game's rounds", "the database holds the bets the run calls taken", "no round is stuck past its schedule"):
            self.assertTrue(any(line.startswith("FAIL " + check) for line in failed), "\n".join(self.verdict()))
        self.assertIsNone(json.loads((self.out() / "taixiu.json").read_text(encoding="utf-8"))["taiXiuAfter"])

    def test_the_generators_options_for_tai_xiu_reach_it(self):
        result = self.v16("--taixiu-bunch-last", "15s", "--taixiu-chat-per-second", "2", "--taixiu-refresh-money", "false", "--taixiu-window", "40s")
        generator = staging_stand_in.calls(self.stand_in)[self.first("loadgen run --credentials")]
        for option in ("--taixiu-bets-per-second 5", "--taixiu-bunch-last 15s", "--taixiu-chat-per-second 2", "--taixiu-refresh-money false",
                       "--taixiu-window 40s", "--reconnect false"):
            self.assertIn(option, generator)
        self.assertPassed(result, "V16 (v16)")

    def test_a_run_that_does_not_bet_reconciles_nothing_and_has_no_verdict(self):
        result = self.load("--final-hold", "2s", report=generator_report(reconnect=False, bettors=0))
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertFalse((self.out() / "taixiu.json").exists())
        self.assertFalse((self.out() / "verdict.txt").exists())
        self.assertFalse([call for call in staging_stand_in.calls(self.stand_in)
                          if "reconcile" in call or ("game." in call and "r.status IN (1, 2, 5)" not in call and "game.card_round WHERE status = 1" not in call)])
        # Its exit is the generator's own.
        shutil.rmtree(self.home / "load-reports", ignore_errors=True)
        self.assertEqual(1, self.load("--final-hold", "2s", report=generator_report(reconnect=False, bettors=0), generator_exit=1).returncode)

    # --- the card tables (P6.8) ------------------------------------------------------------------------------------------
    def with_tables(self, baseline, kind):
        """A stack staged with the card tables (stage.sh --tables), and the same run without them, kept under its stamp."""
        (self.home / "staging" / "tables.env").write_text("Tables__Servers=1,2\n", newline="\n")
        before = self.home / "load-reports" / TABLES_BASELINE
        before.mkdir(parents=True)
        (before / "report.json").write_text(json.dumps(baseline), encoding="utf-8")
        (before / ("taixiu.json" if kind == "v16" else "disruption.json")).write_text(json.dumps({"kind": kind}), encoding="utf-8")

    def test_a_run_with_seated_players_records_the_tables_and_its_connections_and_is_judged_on_them(self):
        self.with_tables(v16_report(), "v16")
        result = self.load("--final-hold", "2s", *BETS, "--tienlen-players", str(SEATED), "--baseline", TABLES_BASELINE, report=seated(v16_report()),
                           answers={"after": [v16_after()], "tables": [tables_after()], "connections": ["31"]}, metrics=V16_METRICS)
        self.assertPassed(result, "V16+V25 (v16)")
        self.assertTrue(any(line.startswith("ok   M4: the hold's bet confirmation") and "(run %s)" % TABLES_BASELINE in line for line in self.verdict()),
                        "\n".join(self.verdict()))
        tables = json.loads((self.out() / "taixiu.json").read_text(encoding="utf-8"))["tables"]
        self.assertEqual((310, True, CLEAN), (tables["after"]["rounds"]["settled"], tables["reconciliationClean"], tables["reconciliation"]))
        # Every sample counted the serving colour's own connections (green never ran).
        self.assertTrue(len(tables["connections"]) >= 2 and all(sample == {BLUE: 31} for sample in tables["connections"]), tables["connections"])
        # Read once no seat row and no table was open any more, and before the run's one reconciliation: it sees them ended.
        reconciled = self.places("Platform.Worker.dll reconcile")
        self.assertEqual(1, len(reconciled))
        self.assertLess(self.first("left_at IS NULL) + (SELECT count(*) FROM game.card_table"), self.first("'machineTurns'"))
        self.assertLess(self.first("'machineTurns'"), reconciled[0])
        generator = staging_stand_in.calls(self.stand_in)[self.first("loadgen run --credentials")]
        self.assertIn("--tienlen-players %d" % SEATED, generator)
        self.assertIn("tables after the run: reconciliation clean: true", (self.out() / "summary.txt").read_text(encoding="utf-8"))

    def test_a_switch_with_seated_players_plays_the_old_slots_rounds_out_and_is_judged_on_both_sides_of_it(self):
        baseline = generator_report(**SWITCH)
        baseline["phases"][1]["lobbyLogIn"] = dict(LATENCY, count=PLAYERS, p99=120.0)
        self.with_tables(baseline, "switch")
        report = seated(generator_report(**SWITCH), bettors=0)
        report["phases"][1].update(lobbyLogIn=dict(LATENCY, count=PLAYERS, p99=180.0), lobbyWithRoom=4)
        switch = ('{"atMs" : 7, "from" : 1, "to" : 2, "inProgress" : {"playing" : 0, "settled" : 6, "voided" : 0, "quarantined" : 0}, '
                  '"seatsAfter" : {"from" : 0, "to" : 14}, "roundsAfter" : {"from" : 0, "to" : 40}}')
        # Blue holds slot 1 and serves; green, once up, holds slot 2; the switch retires slot 1, which plays its rounds out.
        result = self.load("--final-hold", "10s", "--switch-after", "1s", "--tienlen-players", str(SEATED), "--baseline", TABLES_BASELINE, report=report,
                           answers={"tables": [tables_after(switch=switch)], "connections": ["30"]},
                           metrics={"counts": {"realtime.standing.reads|read": PLAYERS + SEATED, "realtime.standing.reads|unread": 0}},
                           stack={"slots": {"gamehost-blue": 1, "gamehost-green": 2},
                                  "tables": {"list": [slots((1, 1, True, True, 6), (2, 0, False, True, 0))], "switch": [0]}},
                           on={"up gamehost-green": {"tables": {"list": [slots((1, 1, True, True, 6), (2, 0, True, True, 0))]}},
                               "switch": {"tables": {"list": [slots((1, 2, True, True, 3), (2, 1, True, True, 0)),
                                                              slots((1, 0, True, True, 0), (2, 1, True, True, 2))]}}})
        self.assertPassed(result, "V9+V21 (switch)")
        self.assertLess(self.first("tables-switch --to 2"), self.first("stop -t 90 " + BLUE))
        # Nothing was bet: the run's one reconciliation is the tables' own.
        record = self.record()
        self.assertEqual(1, len(self.places("Platform.Worker.dll reconcile")))
        self.assertEqual((True, CLEAN, 6), (record["tables"]["reconciliationClean"], record["tables"]["reconciliation"],
                                            record["tables"]["after"]["switch"]["inProgress"]["settled"]))
        self.assertNotIn("reconciliationClean", record)
        self.assertTrue(any(line.startswith("ok   GW-M2: the herd's lobby LogIn p99 180.0 ms") for line in self.verdict()), "\n".join(self.verdict()))

    # --- every run: the earlier runs' money settled before the first socket -------------------------------------------
    def test_a_run_waits_for_the_earlier_runs_bets_and_tables_to_settle_before_its_first_socket(self):
        # An earlier run's last round still holds 4 bets of the seeded players at the first two looks; a card round is
        # still played at the first look of the tables'.
        result = self.v16(answers_more={"unsettled": ["4", "4", "0"], "tables-unsettled": ["1", "0"]})
        self.assertPassed(result, "V16 (v16)")
        looks = self.places("r.status IN (1, 2, 5) AND p.username")
        tables = self.places("FROM game.card_round WHERE status = 1")
        generator = self.first("loadgen run --credentials")
        self.assertEqual((3, 2), (len(looks), len(tables)))
        self.assertLess(looks[-1], tables[0])
        self.assertLess(tables[-1], generator)
        # Before the first socket: before even the idle baseline's sample.
        self.assertLess(tables[-1], self.first("stats --no-stream"))
        self.assertIn("load: the earlier runs' bets and tables are settled (waited: taixiu ", result.stdout)

    def test_a_run_whose_earlier_bets_never_settle_starts_nothing(self):
        result = self.load("--final-hold", "2s", *BETS, answers={"unsettled": ["2"]}, LOAD_SETTLE_SECONDS="3")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("an earlier run's money is not settled after 3s (load-taixiu.sh: unsettled 2 ", result.stderr)
        self.assertEqual([], [call for call in staging_stand_in.calls(self.stand_in) if "loadgen run" in call])

    def test_seated_players_need_the_tables_and_a_verdict_that_judges_them_and_a_baseline_that_exists(self):
        for arguments, said, tables in (
                ([*BETS, "--tienlen-players", "4"], "--tienlen-players needs a stack with the card tables", False),
                (["--tienlen-players", "4"], "--tienlen-players goes with --taixiu-bets-per-second or --switch-after", True),
                ([*BETS, "--kill-after", "30s", "--tienlen-players", "4"], "--tienlen-players goes with no disruption but --switch-after", True),
                (["--baseline", TABLES_BASELINE], "--baseline goes with a run that has a verdict", True),
                ([*BETS, "--baseline", "yesterday"], "--baseline STAMP: a run's directory under load-reports", True),
                ([*BETS, "--baseline", "20261011T070000Z"], "--baseline 20261011T070000Z: no run's report at", True)):
            with self.subTest(arguments=arguments):
                (self.home / "staging" / "tables.env").unlink(missing_ok=True)
                if tables:
                    (self.home / "staging" / "tables.env").write_text("Tables__Servers=1,2\n", newline="\n")
                result = self.load(*arguments)
                self.assertEqual(2, result.returncode, result.stdout + result.stderr)
                self.assertIn(said, result.stderr)
                self.assertEqual([], staging_stand_in.calls(self.stand_in))
                self.assertFalse((self.home / "load-reports").exists())

    # --- the box: every run records the host's CPU ------------------------------------------------------------------------
    def test_every_run_samples_the_hosts_cpu_counters_and_records_what_the_box_was(self):
        result = self.v16()
        self.assertPassed(result, "V16 (v16): 19 checks")
        samples = [json.loads(line) for line in (self.out() / "stats.jsonl").read_text(encoding="utf-8").splitlines()]
        counters = [sample["proc_stat"] for sample in samples if "proc_stat" in sample]
        # With every sample — the idle baseline before the first socket, and the one after the last — the kernel's own
        # counters, all CPUs and each, digit for digit; nothing that is no CPU's line.
        self.assertGreaterEqual(len(counters), 2)
        self.assertEqual(len([sample for sample in samples if "database_connections" in sample]), len(counters))
        for reading in counters:
            self.assertEqual(["cpu"] + ["cpu%d" % number for number in range(8)], sorted(reading))
            self.assertEqual([8000, 80, 4000, 720000, 320, 40, 48, 560], reading["cpu"])
            self.assertEqual([1000, 10, 500, 90000, 40, 5, 6, 70], reading["cpu7"])
        box = json.loads((self.out() / "box.json").read_text(encoding="utf-8"))
        self.assertEqual((8, len(counters), False, None, None), (box["cpus"], box["samples"], box["pinned"], box["cpusets"], box["slowStatements"]))
        self.assertTrue(box["notes"])
        # The summary ends its own part with the box, and the verdict notes it: word for word what box.json says.
        summary = (self.out() / "summary.txt").read_text(encoding="utf-8")
        self.assertIn("the box (deploy/scripts/load-box.py, box.json):\n" + "".join("    %s\n" % note for note in box["notes"]), summary)
        self.assertEqual(["note " + note for note in box["notes"]], [line for line in self.verdict() if line.startswith("note the box")])
        # An unpinned run pins nothing, sets nothing, and leaves no pin's files.
        calls = staging_stand_in.calls(self.stand_in)
        self.assertEqual([], [call for call in calls if call.startswith("update ") or "ALTER ROLE" in call or "pg_roles" in call])
        self.assertEqual([], sorted(path.name for path in self.out().iterdir() if path.name.startswith(("pin", "slow"))))

    def test_a_run_without_a_verdict_records_the_box_too(self):
        result = self.load("--final-hold", "2s", report=generator_report(reconnect=False, bettors=0))
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("the box (deploy/scripts/load-box.py, box.json):", (self.out() / "summary.txt").read_text(encoding="utf-8"))
        self.assertFalse(json.loads((self.out() / "box.json").read_text(encoding="utf-8"))["pinned"])

    def test_a_machine_whose_cpu_counters_cannot_be_read_still_runs_and_says_that_nothing_was_recorded(self):
        result = self.v16(LOAD_PROC_STAT=(self.tmp / "no-such-file").as_posix())
        self.assertPassed(result, "V16 (v16): 19 checks")
        samples = [json.loads(line) for line in (self.out() / "stats.jsonl").read_text(encoding="utf-8").splitlines()]
        self.assertEqual([{}], [sample["proc_stat"] for sample in samples if "proc_stat" in sample][:1])
        box = json.loads((self.out() / "box.json").read_text(encoding="utf-8"))
        self.assertEqual((None, 0), (box["cpus"], box["samples"]))
        self.assertTrue(any("its CPU was NOT recorded over the hold" in line for line in self.verdict()), "\n".join(self.verdict()))

    # --- a pinned run (--pin) ---------------------------------------------------------------------------------------------
    def pinned(self, *arguments, role=None, faults=None, log=None, containers=None, server=None, **scripted):
        """A pinned run that bets. role: what the runtime role carries before it; faults: the stand-in's (its "pin");
        log: what PostgreSQL's log holds; containers: what a container of the stack carries more ({name: {...}}); server:
        the settings the database gives a session by itself, where they are not production's."""
        return self.v16("--pin", *arguments, pinned={"role": dict(role or {}), "pin": dict(faults or {}), "postgres_log": POSTGRES_LOG if log is None else log,
                                                     "containers": containers or {}, "server": dict(server or {})}, **scripted)

    def state(self):
        return staging_stand_in.read_state(self.stand_in)

    def runtime(self, service):
        return (self.home / "staging" / ("runtime-%s.env" % service)).read_text().split()

    def assertPutBack(self):
        """The way back was taken, whole: no cpuset narrower than the box on any container that still stands, the role's log
        settings gone, the runtime settings the run's own (none), the game host a colour made without the pin's."""
        state = self.state()
        self.assertEqual({}, state["role"])
        for name, container in state["containers"].items():
            self.assertIn(container.get("cpuset", ""), ("", "0-7"), name)
        self.assertEqual(([], [], []), tuple(self.runtime(service) for service in ("gamehost", "loadgen", "caddy")))
        serving = [name for name in (BLUE, GREEN) if state["containers"].get(name, {}).get("running")]
        self.assertEqual(1, len(serving), state["containers"])
        self.assertNotIn("+", state["containers"][serving[0]].get("hash", ""))
        self.assertNotIn("+", state["containers"][CADDY].get("hash", ""))
        pin = json.loads((self.out() / "pin.json").read_text(encoding="utf-8"))
        self.assertEqual({"cpusets": True, "postgres": True, "runtime": True}, pin["putBack"])
        return pin

    def test_a_pinned_run_pins_each_side_logs_slow_statements_and_puts_everything_back(self):
        result = self.pinned()
        # The verdict's checks are those of any run: not one more, not one less.
        self.assertPassed(result, "V16 (v16): 19 checks")
        slow, parameters = "ALTER ROLE %s SET log_min_duration_statement = 20" % ROLE, "ALTER ROLE %s SET log_parameter_max_length = 0" % ROLE
        # The role's settings FIRST: the game host that serves the run is a colour started after them — every session of
        # the run is opened under them — and it is started with its count of CPUs.
        colour = self.first("--profile green up -d --no-build --no-deps --wait gamehost-green")
        self.assertLess(self.first(slow), self.first(parameters))
        self.assertLess(self.first(parameters), colour)
        # Then the cpusets, in place — the new colour's, the database's, Caddy's — before the generator starts ...
        generator = self.first("loadgen run --credentials")
        for container, cpus in ((GREEN, "3-7"), (POSTGRES, "3-7"), (CADDY, "0-2")):
            pin = self.first("update --cpuset-cpus %s %s" % (cpus, container))
            self.assertLess(colour, pin)
            self.assertLess(pin, generator)
        # ... and the generator's own, as soon as Docker lists it.
        self.assertLess(generator, self.first("update --cpuset-cpus 0-2 " + GENERATOR))
        self.assertEqual("0-2", self.state()["generator_cpuset"])
        self.assertEqual("0-2", (self.out() / "pin-generator.txt").read_text().strip())
        # Each runtime was told the CPUs it would have: the generator in its settings, the game host's colour and Caddy
        # made with theirs.
        self.assertIn("runtime: loadgen DOTNET_PROCESSOR_COUNT=3\n", (self.out() / "runtime.txt").read_text())
        self.assertIn("load: PINNED — the generator and Caddy on CPUs 0-2, the game host and PostgreSQL on CPUs 3-7; slow statements of role "
                      "platform_app logged from 20 ms (before: 500)", result.stdout)
        # The way back, after the generator has ended: the cpusets widened to the whole box, the role's settings reset,
        # the game host and Caddy made anew without the pin's settings — blue again.
        for container in (GREEN, POSTGRES, CADDY):
            self.assertLess(generator, self.first("update --cpuset-cpus 0-7 " + container))
        for setting in ("log_min_duration_statement", "log_parameter_max_length"):
            self.assertLess(generator, self.first("ALTER ROLE %s RESET %s" % (ROLE, setting)))
        self.assertLess(self.first("ALTER ROLE %s RESET log_parameter_max_length" % ROLE),
                        self.first("--profile blue up -d --no-build --no-deps --wait gamehost-blue"))
        state = self.state()
        self.assertEqual(("hash-of-%s+DOTNET_PROCESSOR_COUNT=5" % GREEN, False, True),
                         (state["containers"][GREEN]["hash"], state["containers"][GREEN]["running"], state["containers"][BLUE]["running"]))
        # What was made, in order: the run's colour and its Caddy with their counts of CPUs; then, on the way back, a
        # colour and a Caddy without.
        self.assertEqual(["hash-of-%s+DOTNET_PROCESSOR_COUNT=5" % GREEN, "hash-of-%s+GOMAXPROCS=3" % CADDY, "hash-of-" + BLUE, "hash-of-" + CADDY], state["made"])
        pin = self.assertPutBack()
        self.assertEqual((True, 8, {"drivers": "0-2", "served": "3-7"}, True, 20, ROLE, {"log_min_duration_statement": "500", "log_parameter_max_length": "0"},
                          "a new session of platform_app", [GREEN, POSTGRES, CADDY]),
                         (pin["pinned"], pin["cpus"], pin["cpusets"], pin["generatorPinned"], pin["slowStatementsMs"], pin["role"], pin["before"], pin["proof"],
                          pin["containers"]))
        # What the report says: pinned, with its cpusets — and never to be laid beside an unpinned run.
        box = json.loads((self.out() / "box.json").read_text(encoding="utf-8"))
        self.assertEqual((True, {"drivers": "0-2", "served": "3-7"}, True, {"cpusets": True, "postgres": True, "runtime": True}),
                         (box["pinned"], box["cpusets"], box["generatorPinned"], box["putBack"]))
        said = [line for line in self.verdict() if line.startswith("note PINNED run: the generator and Caddy on CPUs 0-2, the game host and PostgreSQL on CPUs 3-7")]
        self.assertEqual(1, len(said), "\n".join(self.verdict()))
        self.assertIn("never to be compared with an unpinned run's", said[0])
        self.assertIn("note the pin was put back: the cpusets, the runtime role's log settings, the runtime settings", self.verdict())
        self.assertIn("    " + said[0][len("note "):], (self.out() / "summary.txt").read_text(encoding="utf-8"))

    def test_a_pinned_runs_slow_statements_are_counted_by_kind_and_nothing_of_them_reaches_the_report(self):
        result = self.pinned()
        self.assertPassed(result, "V16 (v16)")
        # PostgreSQL's log of the run, asked once, after the generator had gone.
        asked = self.places("logs --since ")
        asked = [place for place in asked if staging_stand_in.calls(self.stand_in)[place].endswith(" " + POSTGRES)]
        self.assertEqual(1, len(asked))
        self.assertLess(self.first("loadgen run --credentials"), asked[0])
        slow = json.loads((self.out() / "slow.json").read_text(encoding="utf-8"))
        self.assertEqual((20, 4, 1), (slow["thresholdMs"], slow["all"]["count"], slow["parameterLines"]))
        self.assertEqual([("COMMIT", 2), ("INSERT INTO", 1), ("SELECT ...", 1)], [(kind["kind"], kind["count"]) for kind in slow["byKind"]])
        self.assertEqual(slow, json.loads((self.out() / "box.json").read_text(encoding="utf-8"))["slowStatements"])
        by_kind = [line for line in self.verdict() if line.startswith("note slow statements by kind")]
        self.assertEqual(1, len(by_kind))
        self.assertIn("COMMIT 2 (p50 20.5 p99 23.5 max 23.5 ms); INSERT INTO 1 (p50 41.0 p99 41.0 max 41.0 ms); SELECT ... 1", by_kind[0])
        # That log printed its statements' parameters: said — and not one value in any file of the report, nor in what the
        # run printed.
        self.assertTrue(any(line.startswith("note WARNING PostgreSQL logged the parameters of 1 statement(s)") for line in self.verdict()))
        for path in self.out().iterdir():
            text = path.read_text(encoding="utf-8", errors="replace")
            for secret in SECRETS:
                self.assertNotIn(secret, text, path.name)
        for secret in SECRETS:
            self.assertNotIn(secret, result.stdout + result.stderr)

    def test_the_threshold_of_the_slow_statement_log_is_the_one_asked_for(self):
        result = self.pinned("--pin-slow-ms", "35", log=[])
        self.assertPassed(result, "V16 (v16)")
        self.first("ALTER ROLE %s SET log_min_duration_statement = 35" % ROLE)
        self.assertEqual(35, self.assertPutBack()["slowStatementsMs"])
        slow = json.loads((self.out() / "slow.json").read_text(encoding="utf-8"))
        self.assertEqual((35, 0), (slow["thresholdMs"], slow["all"]["count"]))

    def test_a_server_that_logs_parameters_by_itself_is_told_not_to_for_the_runs_sessions(self):
        # Production's command line says log_parameter_max_length = 0; a database that says otherwise must not make a
        # pinned run log a statement's values: the role's sessions are told 0 whatever the server gives, and that is read
        # back before the run starts.
        result = self.pinned(server={"log_parameter_max_length": "-1"})
        self.assertPassed(result, "V16 (v16)")
        self.first("ALTER ROLE %s SET log_parameter_max_length = 0" % ROLE)
        self.assertEqual({"log_min_duration_statement": "500", "log_parameter_max_length": "-1"}, self.assertPutBack()["before"])

    def test_a_reset_that_does_not_take_is_said_not_to_be_back(self):
        # The role keeps the run's threshold whatever is reset: a new session read afterwards is not given what it was
        # given before the run. The run's verdict is its own — and what was not put back is said, with what to type.
        result = self.pinned(faults={"reset": "ignored"})
        self.assertPassed(result, "V16 (v16): 19 checks")
        self.assertIn("load: WARNING: the pinned run was NOT put back whole (cpusets: true, the role's settings: false, the runtime settings: true)", result.stderr)
        self.assertIn("psql -U platform_owner -d platform -c 'ALTER ROLE platform_app RESET log_min_duration_statement'", result.stderr)
        self.assertEqual({"cpusets": True, "postgres": False, "runtime": True}, json.loads((self.out() / "pin.json").read_text(encoding="utf-8"))["putBack"])
        self.assertIn('note WARNING the pin was NOT put back whole: {"cpusets": true, "postgres": false, "runtime": true} (pin.log; the run\'s output says what '
                      'to do by hand)', self.verdict())

    def test_a_pinned_run_that_is_killed_still_puts_everything_back(self):
        # Told to end while its generator runs: no summary, no verdict — and the way back taken all the same.
        result = self.pinned(send="TERM")
        self.assertEqual(143, result.returncode, result.stdout + result.stderr)
        self.assertEqual("0-2", self.state()["generator_cpuset"])
        self.assertFalse((self.out() / "summary.txt").exists())
        self.assertFalse((self.out() / "verdict.txt").exists())
        self.assertFalse((self.out() / "box.json").exists())
        for container in (GREEN, POSTGRES, CADDY):
            self.first("update --cpuset-cpus 0-7 " + container, after=self.first("update --cpuset-cpus 0-2 " + GENERATOR))
        self.assertPutBack()

    def test_a_run_states_its_own_count_of_cpus_and_the_pin_leaves_it(self):
        result = self.pinned("--runtime", "loadgen:DOTNET_PROCESSOR_COUNT=2", "--runtime", "gamehost:DOTNET_gcServer=0")
        self.assertPassed(result, "V16 (v16)")
        self.assertIn("runtime: loadgen DOTNET_PROCESSOR_COUNT=2\n", (self.out() / "runtime.txt").read_text())
        state = self.state()
        # The game host's colour of the run: the run's own setting and the pin's count; the way back: the run's own alone.
        self.assertEqual("hash-of-%s+DOTNET_gcServer=0,DOTNET_PROCESSOR_COUNT=5" % GREEN, state["containers"][GREEN]["hash"])
        self.assertEqual("hash-of-%s+DOTNET_gcServer=0" % BLUE, state["containers"][BLUE]["hash"])
        self.assertEqual((["DOTNET_gcServer=0"], ["DOTNET_PROCESSOR_COUNT=2"], []), tuple(self.runtime(service) for service in ("gamehost", "loadgen", "caddy")))
        self.assertEqual({}, state["role"])

    def test_a_serving_colour_that_already_ran_the_pins_settings_is_replaced_all_the_same(self):
        # A pinned run killed outright left its settings on the stack: the serving colour was made with them, and the role
        # still carries a threshold. The next pinned run resets the role first, and its game host is a NEW process — a
        # colour switch — though nothing of its configuration changed: its sessions are opened under this run's settings.
        result = self.pinned(role={"log_min_duration_statement": "35", "log_parameter_max_length": "0"},
                             containers={BLUE: {"hash": "hash-of-%s+DOTNET_PROCESSOR_COUNT=5" % BLUE}})
        self.assertPassed(result, "V16 (v16)")
        self.assertIn("load: role platform_app still carried a pinned run's log settings (a run killed before it could put them back): reset first", result.stdout)
        reset, slow = self.first("ALTER ROLE %s RESET log_min_duration_statement" % ROLE), self.first("ALTER ROLE %s SET log_min_duration_statement = 20" % ROLE)
        self.assertLess(reset, slow)
        self.assertIn("gamehost: unchanged", (self.out() / "runtime.log").read_text())
        self.assertLess(slow, self.first("--profile green up -d --no-build --no-deps --wait gamehost-green"))
        # "Before" is what the server gives, not what the killed run left.
        self.assertEqual("500", self.assertPutBack()["before"]["log_min_duration_statement"])

    def test_a_role_whose_new_sessions_are_not_given_the_log_asked_for_stops_the_run_and_goes_back(self):
        result = self.pinned(faults={"alter": "ignored"})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("load.sh: a new session of role platform_app is not given the slow-statement log asked for (log_min_duration_statement: '500' ms, "
                      "wanted 20", result.stderr)
        calls = staging_stand_in.calls(self.stand_in)
        # Green is never touched. Every gamehost.sh run — the way back's included — renders each colour's configuration
        # first, to read its table-server slot (Tables__Slot): a read, which starts and changes nothing.
        touched = [call for call in calls if "gamehost-green" in call and not call.endswith("--profile green config gamehost-green")]
        self.assertEqual([], [call for call in calls if "loadgen run" in call or call.startswith("update ")] + touched)
        self.first("ALTER ROLE %s RESET log_min_duration_statement" % ROLE)
        self.assertPutBack()

    def test_a_container_that_does_not_take_its_cpuset_stops_the_run_before_it_starts_and_goes_back(self):
        result = self.pinned(faults={"update": "refused"})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("load.sh: a container did not take its cpuset", result.stderr)
        self.assertEqual([], [call for call in staging_stand_in.calls(self.stand_in) if "loadgen run" in call])
        # The way back could not widen what it could not narrow: said, loudly, with what to type.
        self.assertIn("load: WARNING: the pinned run was NOT put back whole (cpusets: false, the role's settings: true, the runtime settings: true)", result.stderr)
        self.assertIn("docker update --cpuset-cpus 0-7 <container>", result.stderr)
        pin = json.loads((self.out() / "pin.json").read_text(encoding="utf-8"))
        self.assertEqual({"cpusets": False, "postgres": True, "runtime": True}, pin["putBack"])
        self.assertEqual({}, self.state()["role"])

    def test_where_no_session_of_the_role_can_be_opened_the_catalog_is_the_proof_and_the_report_says_so(self):
        result = self.pinned(faults={"sessions": "refused"})
        self.assertPassed(result, "V16 (v16)")
        pin = self.assertPutBack()
        self.assertEqual(("the role's entry in the catalog (no session of platform_app could be opened from the database's own socket)",
                          {"log_min_duration_statement": "server default", "log_parameter_max_length": "server default"}), (pin["proof"], pin["before"]))

    def test_a_machine_without_the_cpus_of_both_sides_is_refused_and_nothing_is_changed(self):
        result = self.pinned(LOAD_CPUS="4")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("load.sh: --pin gives the driving side CPUs 0-2 and the served side CPUs 3-7: this machine has 4 CPUs", result.stderr)
        calls = staging_stand_in.calls(self.stand_in)
        self.assertEqual([], [call for call in calls if call.startswith("update ") or "ALTER ROLE" in call or "loadgen run" in call or " up " in call])
        self.assertFalse((self.out() / "pin.json").exists())

    # --- usage ------------------------------------------------------------------------------------------------------
    def test_flags_that_do_not_go_together_are_refused_before_anything_runs(self):
        for arguments, said in (
                (["--stop-after", "30s"], "--stop-after goes with --taixiu-bets-per-second"),
                (["--stop-after", "30s", "--taixiu-bets-per-second", "0"], "--stop-after goes with --taixiu-bets-per-second"),
                ([*BETS, "--taixiu-phase", "betting"], "--taixiu-phase goes with --kill-after, --switch-after or --stop-after"),
                ([*BETS, "--caddy-reload-after", "30s", "--taixiu-phase", "betting"], "--taixiu-phase goes with --kill-after"),
                (["--kill-after", "30s", "--taixiu-phase", "betting"], "--taixiu-phase goes with --taixiu-bets-per-second"),
                ([*BETS, "--db-restart-after", "30s", "--taixiu-phase", "closing"], "--taixiu-phase goes with --kill-after"),
                ([*BETS, "--kill-after", "30s", "--taixiu-phase", "guard"], "--taixiu-phase betting|paying|closing"),
                ([*BETS, "--kill-after", "30s", "--taixiu-phase", "settling"], "--taixiu-phase betting|paying|closing"),
                ([*BETS, "--stop-after", "30s", "--kill-after", "30s"], "one disruption per run"),
                ([*BETS, "--pin", "--kill-after", "30s"], "--pin goes with no disruption"),
                ([*BETS, "--switch-after", "30s", "--pin"], "--pin goes with no disruption"),
                ([*BETS, "--pin-slow-ms", "20"], "--pin-slow-ms goes with --pin"),
                ([*BETS, "--pin", "--pin-slow-ms", "0"], "--pin-slow-ms N: a whole number of milliseconds, 1 to 99999, not '0'"),
                ([*BETS, "--pin", "--pin-slow-ms", "20ms"], "--pin-slow-ms N: a whole number of milliseconds"),
                ([*BETS, "--pin", "--pin-slow-ms"], "--pin-slow-ms N: a whole number of milliseconds"),
                ([*BETS, "--stop-after", "30s", "--reconnect", "false"], "--reconnect goes with no disruption")):
            with self.subTest(arguments=arguments):
                result = self.load(*arguments)
                self.assertEqual(2, result.returncode, result.stdout + result.stderr)
                self.assertIn(said, result.stderr)
                self.assertEqual([], staging_stand_in.calls(self.stand_in))
                self.assertFalse((self.home / "load-reports").exists())


if __name__ == "__main__":
    unittest.main()
