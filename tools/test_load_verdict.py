"""Tests of deploy/scripts/load-verdict.py: each check of V8, V9, V10, V11, V13 and the bus loss (docs/THIET-KE-P4.md §7, §8),
and of V5, V6, V7 and V16 of a run that bets on Tài Xỉu (docs/THIET-KE-P5.md §7), passes a run that meets it and fails one
that does not — a verdict that cannot fail proves nothing."""
import copy
import importlib.util
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from datetime import datetime, timedelta, timezone

SCRIPT = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "load-verdict.py"
spec = importlib.util.spec_from_file_location("load_verdict", SCRIPT)
lv = importlib.util.module_from_spec(spec)
spec.loader.exec_module(lv)

PLAYERS = 100
SOCKETS = 2 * PLAYERS


def phase(name, start, end, events=None, recovered=None, p95=None, kept=0, reconnecting=0):
    return {
        "name": name, "startedAt": start, "endedAt": end, "socketsAtEnd": SOCKETS, "playersAtEnd": PLAYERS,
        "events": events or {}, "recovered": recovered or {}, "balancesKept": kept, "reconnectingAtEnd": reconnecting,
        "reconnect": {"count": sum((recovered or {}).values()), "p50": None, "p90": None, "p95": p95, "p99": None, "p999": None, "max": None},
    }


def run(reconnect, hold=None, problems=None):
    """A run of PLAYERS players with both sockets: a ramp, its hold (10:00:00 to 10:05:00), the shutdown."""
    return {
        "settings": {"steps": [PLAYERS], "miniGame": True, "reconnect": reconnect},
        "problems": problems or {},
        "phases": [
            phase("ramp-%d" % PLAYERS, "2026-10-06T09:59:50Z", "2026-10-06T10:00:00Z"),
            hold or phase("hold-%d" % PLAYERS, "2026-10-06T10:00:00Z", "2026-10-06T10:05:00Z"),
            phase("shutdown", "2026-10-06T10:05:00Z", "2026-10-06T10:05:01Z"),
        ],
    }


def second(text):
    """Unix time of an ISO instant, as the generator keys its reconnect attempts."""
    return int(datetime.fromisoformat(text.replace("Z", "+00:00")).timestamp())


def metrics_line(container, at, counts=None, timings=None):
    """One line of a game host's metrics log as load.sh collects it (the container's name added)."""
    snapshot = {"seconds": 5, "counts": counts or {}, "timings": {k: {"count": n, "p50": 1, "p99": 1, "max": 1} for k, n in (timings or {}).items()}}
    return {"Container": container, "Timestamp": at, "Message": "Realtime metrics " + json.dumps(snapshot)}


def db_restart_run():
    report = run(True, problems={"connect.failed:http-503": 300, "login.closed:none": 2},
                 hold=phase("hold-%d" % PLAYERS, "2026-10-06T10:00:00Z", "2026-10-06T10:05:00Z",
                            events={"connect.failed:http-503": 300, "login.closed:none": 2}, recovered={"none": SOCKETS}, kept=PLAYERS))
    # Patch 5.1's spread: each socket's first attempt within 2 s, then the ping loop's every 10 s.
    first = second("2026-10-06T10:01:06Z")
    report["reconnectAttempts"] = {str(first): SOCKETS // 2, str(first + 1): SOCKETS // 2,
                                   str(first + 10): SOCKETS // 2, str(first + 11): SOCKETS // 2}
    return report


# The bus's counters every metrics line carries, at 0 too (RealtimeMetricsLog, since P4.6 round 3).
BUS_AT_REST = {"cluster.bus.connections": 0, "cluster.bus.unreadable": 0, "cluster.bus.overflowed": 0}

GOOD = {
    "switch": (
        run(True, hold=phase("hold-%d" % PLAYERS, "2026-10-06T10:00:00Z", "2026-10-06T10:05:00Z", recovered={"1012": SOCKETS}, p95=2600.0)),
        {"kind": "switch", "at": "2026-10-06T10:01:00.000Z", "done": "2026-10-06T10:01:20.000Z", "ok": True,
         "before": {"container": "s-gamehost-blue-1", "id": "a", "runningAfter": False},
         "after": {"container": "s-gamehost-green-1", "id": "b"}}),
    "deploy-api": (
        run(False),
        {"kind": "deploy-api", "at": "2026-10-06T10:01:00.000Z", "done": "2026-10-06T10:03:00.000Z", "ok": True,
         "gamehost": {"before": "g", "probe": "g", "after": "g"}, "api": {"before": "a1", "probe": "a2", "after": "a3"}}),
    "caddy-reload": (
        run(False),
        {"kind": "caddy-reload", "at": "2026-10-06T10:01:00.000Z", "done": "2026-10-06T10:01:01.000Z", "ok": True}),
    "kill": (
        run(True, problems={"connect.failed:http-502": 40, "login.closed:none": 3},
            hold=phase("hold-%d" % PLAYERS, "2026-10-06T10:00:00Z", "2026-10-06T10:05:00Z",
                       events={"connect.failed:http-502": 40, "login.closed:none": 3}, recovered={"none": SOCKETS}, kept=PLAYERS)),
        {"kind": "kill", "at": "2026-10-06T10:01:00.000Z", "done": "2026-10-06T10:01:05.000Z", "ok": True,
         "container": "s-gamehost-blue-1", "restartsBefore": 0, "restartsAfter": 1, "healthyAgain": True, "leftoverConnections": 0}),
    "db-restart": (
        db_restart_run(),
        {"kind": "db-restart", "at": "2026-10-06T10:01:00.000Z", "killedAt": "2026-10-06T10:01:05.000Z",
         "startedAt": "2026-10-06T10:01:30.000Z", "done": "2026-10-06T10:03:00.000Z", "ok": True, "container": "s-gamehost-blue-1",
         "databaseAnswered": True, "connectionsPeak": 27, "connections": [3, 27, 26], "healthyAgain": True}),
    "bus-loss": (
        run(False),
        {"kind": "bus-loss", "at": "2026-10-06T10:01:00.000Z", "done": "2026-10-06T10:01:40.000Z", "ok": True,
         "container": "s-gamehost-blue-1", "losses": 3, "listenersEnded": [1, 1, 1], "listenersBack": [True, True, True]},
        [metrics_line("s-gamehost-blue-1", "2026-10-06T10:01:%02d.000Z" % s,
                      counts=dict(BUS_AT_REST, **{"realtime.bus.resyncs": 1, "cluster.bus.connections": 1}),
                      timings={"realtime.lobby.resync.duration": 1})
         for s in (5, 25, 45)]),
}

# --- Tài Xỉu (docs/THIET-KE-P5.md §7: V5, V6, V7) ----------------------------------------------------------------------
# Every 10th player bets. The round a disruption meets: #41, 50 s of betting and 15 s of paying — its times in
# milliseconds, on a clock of the tests' own (the verdict only compares them with one another).
BETTORS = PLAYERS // 10
OPENS_MS = 1_000_000
CLOSES_MS = OPENS_MS + 50_000
CLEAN = "Reconciliation clean: examined 2600 accounts, 9000 transactions, 30000 entries; outbox 0 pending, oldest 00:00:00"


def game(status, at_ms, epoch=7, watched=None):
    """The game at one instant, as load-taixiu.sh tells it: its live round (status None: none is live), the lease."""
    live = {"id": 41, "sid": 41, "status": status, "betMs": 50_000, "payMs": 15_000, "opensAtMs": OPENS_MS, "closesAtMs": CLOSES_MS}
    return {"round": live if status else None, "watched": watched, "leaseEpoch": epoch, "atMs": at_ms}


def ended_as(status, **counts):
    """The game once the run has ended (load-taixiu.sh after): how round #41 ended, and what the run counted."""
    tally = {"round": {"id": 41, "sid": 41, "status": status, "closedAtMs": CLOSES_MS, "settledAtMs": None, "voidedAtMs": None},
             "settled": 4, "voided": 0, "openedAfter": 3, "stuck": 0, "leaseEpoch": 8, "atMs": CLOSES_MS + 200_000}
    tally.update(counts)
    return tally


def bets(report, facts, aim, then, tally, **more):
    """A run that bets, its disruption aimed at a phase of the round: the record's part about the game, and a reconciliation
    that came out clean."""
    report["settings"]["taiXiu"] = {"betsPerSecond": 50, "bettorEvery": 10, "bettors": BETTORS, "windowSeconds": 45}
    facts.update(taiXiu=dict({"phase": aim, "wait": {"ok": True, "waitedSeconds": 12}, "then": then}, **more),
                 taiXiuAfter=tally, reconciliationClean=True, reconciliation=CLEAN)
    return report, facts


def taixiu_kill(aim):
    report, facts = copy.deepcopy(GOOD["kill"])
    report["phases"][1]["balancesKept"] = PLAYERS - BETTORS
    if aim == "betting":
        # Killed 20 s into the round; the restarted process holds the lease 1.7 s later, long before the close: settled.
        dead = OPENS_MS + 20_300
        return bets(report, facts, aim, game(lv.OPEN, OPENS_MS + 20_000), ended_as(lv.SETTLED), killedMs=dead,
                    lease={"before": 7, "after": 8, "firstChangedMs": dead + 1_700, "lastUnchangedOpenMs": dead + 1_500, "lastUnchangedClosedMs": None})
    if aim == "closing":
        # Killed 0.4 s before the close; 0.9 s past it the round is still open and the lease not taken back: voided.
        dead = CLOSES_MS - 400
        return bets(report, facts, aim, game(lv.OPEN, CLOSES_MS - 600), ended_as(lv.VOIDED, voided=1), killedMs=dead,
                    lease={"before": 7, "after": 8, "firstChangedMs": CLOSES_MS + 1_100, "lastUnchangedOpenMs": CLOSES_MS + 900, "lastUnchangedClosedMs": None})
    # Killed between the close and the settlement: settled, whenever the driver is back.
    dead = CLOSES_MS + 700
    return bets(report, facts, aim, game(lv.CLOSED, CLOSES_MS + 300), ended_as(lv.SETTLED), killedMs=dead,
                lease={"before": 7, "after": 8, "firstChangedMs": dead + 1_700, "lastUnchangedOpenMs": None, "lastUnchangedClosedMs": dead + 1_500})


# A switch or a stop aimed at the round's last seconds (load.sh --taixiu-phase closing): the round seen 3.8 s before its
# close, the old host told to stop 3.6 s before it; the round closed 40 ms after its time and settled 9.02 s after that.
SENT_BEFORE_CLOSE_MS = 3_600
CLOSED_MS = CLOSES_MS + 40
SETTLED_MS = CLOSED_MS + 9_020


def closed_by_the_old_driver(**counts):
    """The game once such a run has ended: round #41 closed at its time and settled once the clients had revealed."""
    tally = ended_as(lv.SETTLED, **counts)
    tally["round"].update(closedAtMs=CLOSED_MS, settledAtMs=SETTLED_MS)
    return tally


def last_seconds(**more):
    """What such a run's record says of its moment: the game when it was seen, and when the stop was sent."""
    return dict(stopSentMs=CLOSES_MS - SENT_BEFORE_CLOSE_MS, sentBeforeCloseMs=SENT_BEFORE_CLOSE_MS, **more)


def taixiu_switch(aim):
    report, facts = copy.deepcopy(GOOD["switch"])
    if aim == "closing":
        # The old colour closes the round itself; the new one takes the lease half a second after that close, and settles.
        return bets(report, facts, aim, game(lv.OPEN, CLOSES_MS - 3_800), closed_by_the_old_driver(leaseAcquiredAtMs=CLOSED_MS + 500),
                    **last_seconds())
    then = game(lv.OPEN, OPENS_MS + 20_000) if aim == "betting" else game(lv.CLOSED, CLOSES_MS + 200)
    return bets(report, facts, aim, then, ended_as(lv.SETTLED))


def taixiu_stop(aim):
    # While its only gamehost drains, then is down: openings refused, and a socket it still admitted closed at once.
    cost = {"connect.failed:http-502": 300, "login.closed:1012": 2}
    report = run(True, problems=dict(cost), hold=phase("hold-%d" % PLAYERS, "2026-10-06T10:00:00Z", "2026-10-06T10:05:00Z",
                                                       events=dict(cost), recovered={"1012": SOCKETS}, kept=PLAYERS - BETTORS))
    facts = {"kind": "stop", "at": "2026-10-06T10:01:00.000Z", "stoppedAt": "2026-10-06T10:01:14.000Z", "done": "2026-10-06T10:01:20.000Z",
             "ok": True, "container": "s-gamehost-blue-1", "exited": True, "exitCode": 0, "healthyAgain": True}
    if aim == "betting":
        # An open round, nobody to take it: refunded before the process exits.
        return bets(report, facts, aim, game(lv.OPEN, OPENS_MS + 20_000), ended_as(lv.VOIDED, voided=1),
                    atExit=game(None, OPENS_MS + 34_000, watched=lv.VOIDED))
    if aim == "closing":
        # Its last seconds: closed at its time, nobody to take it, settled once the clients had revealed — then the exit.
        return bets(report, facts, aim, game(lv.OPEN, CLOSES_MS - 3_800), closed_by_the_old_driver(),
                    **last_seconds(atExit=game(None, SETTLED_MS + 300, watched=lv.SETTLED)))
    # A closed one: settled when it is due, nine seconds after its close — the drain waits for that — before the process exits.
    tally = ended_as(lv.SETTLED)
    tally["round"].update(settledAtMs=CLOSES_MS + 9_050)
    return bets(report, facts, aim, game(lv.CLOSED, CLOSES_MS + 200), tally, atExit=game(None, CLOSES_MS + 14_200, watched=lv.SETTLED))


# A stop is always Tài Xỉu's (V7): its good run is the one aimed at betting.
GOOD["stop"] = taixiu_stop("betting")
TAIXIU = {
    "kill-betting": taixiu_kill("betting"), "kill-closing": taixiu_kill("closing"), "kill-paying": taixiu_kill("paying"),
    "switch-betting": taixiu_switch("betting"), "switch-paying": taixiu_switch("paying"), "switch-closing": taixiu_switch("closing"),
    "stop-betting": taixiu_stop("betting"), "stop-paying": taixiu_stop("paying"), "stop-closing": taixiu_stop("closing"),
}
RUNS = dict(GOOD, **TAIXIU)


class VerdictCase(unittest.TestCase):
    def judge(self, kind, change=None):
        report, facts, *rest = copy.deepcopy(RUNS[kind])
        metrics = rest[0] if rest else None
        if change:
            change(report, facts) if metrics is None else change(report, facts, metrics)
        return lv.judge(report, facts, metrics)

    def assertFailsAt(self, kind, change, words):
        verdict = self.judge(kind, change)
        self.assertTrue(verdict.failed, "\n".join(verdict.lines))
        failed = [line for line in verdict.lines if line.startswith("FAIL ")]
        self.assertTrue(any(words in line for line in failed), "no FAIL mentions %r:\n%s" % (words, "\n".join(verdict.lines)))

    def assertFailsExactlyAt(self, kind, change, *checks):
        """As load-self-test.sh holds a mutation's run: these checks fail, each once, and no other does."""
        lines = self.judge(kind, change).lines
        self.assertIsNone(lv.failed_exactly(lines, list(checks)), "\n".join(lines))


class VerdictTests(VerdictCase):
    def test_each_good_run_passes(self):
        for kind, name in lv.NAMES.items():
            with self.subTest(kind=kind):
                verdict = self.judge(kind)
                self.assertFalse(verdict.failed, "\n".join(verdict.lines))
                self.assertTrue(verdict.lines[-1].startswith("PASS %s (%s)" % (name, kind)))

    # --- common -------------------------------------------------------------------------------------------------
    def test_a_disruption_that_failed_fails_every_check(self):
        for kind in lv.NAMES:
            with self.subTest(kind=kind):
                self.assertFailsAt(kind, lambda r, f, *m: f.update(ok=False), "ran and succeeded")

    def test_a_disruption_outside_the_last_hold_fails(self):
        for kind in lv.NAMES:
            with self.subTest(kind=kind):
                self.assertFailsAt(kind, lambda r, f, *m: f.update(at="2026-10-06T09:59:55.000Z"), "began inside the last hold")

    def test_a_hold_that_ends_too_soon_after_the_disruption_fails(self):
        for kind in lv.NAMES:
            with self.subTest(kind=kind):
                self.assertFailsAt(kind, lambda r, f, *m: f.update(done="2026-10-06T10:04:59.000Z"), "the hold lasted")

    def test_a_run_whose_last_phase_is_not_its_hold_fails(self):
        def stopped_early(report, facts):
            del report["phases"][1]
        self.assertFailsAt("caddy-reload", stopped_early, "last measured phase")

    # --- V9 -----------------------------------------------------------------------------------------------------
    def test_v9_a_socket_cut_off_instead_of_drained_fails(self):
        # The mutation of V9: no drain, the old colour's sockets die with the process (no close frame).
        def cut(report, facts):
            report["phases"][1]["recovered"] = {"1012": SOCKETS - 5, "none": 5}
        self.assertFailsAt("switch", cut, "every socket ended with 1012")

    def test_v9_a_refused_opening_fails(self):
        self.assertFailsAt("switch", lambda r, f: r.update(problems={"connect.failed:http-502": 1}), "no opening refused")

    def test_v9_sockets_that_did_not_all_come_back_fail(self):
        def few(report, facts):
            report["phases"][1]["recovered"] = {"1012": SOCKETS - 1}
        self.assertFailsAt("switch", few, "sockets came back")

    def test_v9_sockets_that_all_came_back_undrained_fail_at_the_drain_alone(self):
        # The self-test's V9 mutation: a run whose sockets came back but not from the drain fails there only; one in which
        # none came back fails at both (review P4.6 round 2: both failed exactly alike).
        def undrained(report, facts):
            report["phases"][1]["recovered"] = {"none": SOCKETS}
            report["phases"][1]["events"] = {}
        failed = [line for line in self.judge("switch", undrained).lines if line.startswith("FAIL ")]
        self.assertIsNone(lv.failed_exactly(failed, SELF_TEST["v9-no-drain"]), failed)

        def gone(report, facts):
            report["phases"][1]["recovered"] = {}
        failed = [line for line in self.judge("switch", gone).lines if line.startswith("FAIL ")]
        self.assertIsNotNone(lv.failed_exactly(failed, ["every socket ended with 1012"]), failed)

    def test_v9_a_slow_reconnect_fails(self):
        def slow(report, facts):
            report["phases"][1]["reconnect"]["p95"] = 3100.0
        self.assertFailsAt("switch", slow, "reconnect p95")

    def test_v9_reconnects_outside_the_hold_fail(self):
        def split(report, facts):
            report["phases"][0]["recovered"] = {"1012": 1}
        self.assertFailsAt("switch", split, "every reconnect fell in the last hold")

    def test_v9_a_colour_that_did_not_change_or_did_not_stop_fails(self):
        self.assertFailsAt("switch", lambda r, f: f["after"].update(container=f["before"]["container"]), "serving colour changed")
        self.assertFailsAt("switch", lambda r, f: f["before"].update(runningAfter=True), "old colour is stopped")

    def test_v9_a_generator_that_did_not_reconnect_fails(self):
        self.assertFailsAt("switch", lambda r, f: r["settings"].update(reconnect=False), "patch 5.1")

    # --- V10 ----------------------------------------------------------------------------------------------------
    def test_v10_a_recreated_gamehost_fails(self):
        # The mutation of V10: HEAD as every image's tag — the api-only commit moves the gamehost's too.
        self.assertFailsAt("deploy-api", lambda r, f: f["gamehost"].update(probe="g2", after="g2"), "gamehost's container stayed")

    def test_v10_a_dropped_socket_fails(self):
        self.assertFailsAt("deploy-api", lambda r, f: r.update(problems={"closed:1012": 3}), "not one socket ended")

    def test_v10_an_api_that_was_not_redeployed_fails(self):
        self.assertFailsAt("deploy-api", lambda r, f: f["api"].update(probe="a1"), "api's container was new")

    # --- V11 ----------------------------------------------------------------------------------------------------
    def test_v11_a_socket_closed_by_the_reload_fails(self):
        # The mutation of V11: no stream_close_delay — Caddy closes every socket at the reload (1001).
        self.assertFailsAt("caddy-reload", lambda r, f: r.update(problems={"closed:1001": SOCKETS}), "not one socket ended")

    def test_v11_a_generator_that_reconnected_fails(self):
        self.assertFailsAt("caddy-reload", lambda r, f: r["settings"].update(reconnect=True), "every end as a problem")

    # --- V13 ----------------------------------------------------------------------------------------------------
    def test_v13_any_problem_but_refused_openings_and_cut_logins_fails(self):
        for problem in ("login.refused", "balance.changed", "balance.missing", "ping.timeout", "reconnecting.at.end"):
            with self.subTest(problem=problem):
                self.assertFailsAt("kill", lambda r, f, p=problem: r["problems"].update({p: 1}), "no problem but")

    def test_v13_and_v8_a_close_the_server_sent_during_a_login_fails(self):
        # Review P4.6 round 2: any login.closed:<code> passed as "a login cut off" — a gamehost closing 500 re-logins with
        # 1008 or 1011 passed V8 and V13 once the retry brought the sockets back.
        for kind in ("kill", "db-restart"):
            for problem in ("login.closed:1008", "login.closed:1011", "login.closed:1013", "connect.failed:http-401",
                            "connect.failed:http-429", "connect.failed:tls", "connect.failed:InvalidOperationException"):
                with self.subTest(kind=kind, problem=problem):
                    self.assertFailsAt(kind, lambda r, f, p=problem: r["problems"].update({p: 500}), "no problem but")

    def test_v13_and_v8_pass_with_the_refusals_and_cuts_an_outage_brings(self):
        allowed = {"connect.failed:http-502": 40, "connect.failed:http-503": 900, "connect.failed:socket-ConnectionRefused": 3,
                   "connect.failed:WebSocketException": 2, "connect.failed:abandoned": 7, "login.closed:none": 5,
                   "login.closed:abandoned": 4}
        for kind in ("kill", "db-restart"):
            with self.subTest(kind=kind):
                verdict = self.judge(kind, lambda r, f: r["problems"].update(allowed))
                self.assertFalse(verdict.failed, "\n".join(verdict.lines))

    def test_v13_sockets_that_did_not_all_come_back_fail(self):
        def few(report, facts):
            report["phases"][1]["recovered"] = {"none": SOCKETS - 1}
        self.assertFailsAt("kill", few, "sockets came back")

    def test_v13_lobbies_whose_gold_was_not_checked_fail(self):
        def unchecked(report, facts):
            report["phases"][1]["balancesKept"] = PLAYERS - 1
        self.assertFailsAt("kill", unchecked, "gold it showed first")

    def test_v13_a_container_docker_did_not_restart_fails(self):
        self.assertFailsAt("kill", lambda r, f: f.update(restartsAfter=0), "Docker restarted")
        self.assertFailsAt("kill", lambda r, f: f.update(healthyAgain=False), "Docker restarted")

    def test_v13_a_connection_left_by_the_dead_process_fails(self):
        self.assertFailsAt("kill", lambda r, f: f.update(leftoverConnections=2), "no database connection")
        self.assertFailsAt("kill", lambda r, f: f.update(leftoverConnections=None), "no database connection")

    # --- V8 -----------------------------------------------------------------------------------------------------
    def test_v8_connections_past_the_gate_fail(self):
        # The mutation of V8: no gate — the sockets that waited fill the pool (40).
        self.assertFailsAt("db-restart", lambda r, f: f.update(connectionsPeak=40), "stayed within its gate")
        self.assertFailsAt("db-restart", lambda r, f: f.update(connectionsPeak=lv.CONNECTION_BUDGET + 1), "stayed within its gate")
        self.assertFailsAt("db-restart", lambda r, f: f.update(connectionsPeak=0), "stayed within its gate")

    def test_v8_attempts_all_in_one_second_fail(self):
        # The mutation of V8: no spread — every socket knocks in the same second.
        def clumped(report, facts):
            first = second("2026-10-06T10:01:06Z")
            report["reconnectAttempts"] = {str(first): SOCKETS, str(first + 10): SOCKETS}
        self.assertFailsAt("db-restart", clumped, "attempts at the door were spread")

    def test_v8_attempts_outside_the_outage_do_not_count(self):
        def elsewhere(report, facts):
            report["reconnectAttempts"] = {str(second("2026-10-06T10:04:00Z")): SOCKETS}
        self.assertFailsAt("db-restart", elsewhere, "attempts at the door were spread")

    def test_v8_a_socket_closed_with_1008_fails(self):
        def closed(report, facts):
            report["phases"][1]["recovered"] = {"none": SOCKETS - 1, "1008": 1}
        self.assertFailsAt("db-restart", closed, "no socket closed with 1008")

    def test_v8_a_login_closed_with_1008_fails_as_a_close_with_1008(self):
        self.assertFailsAt("db-restart", lambda r, f: r["problems"].update({"login.closed:1008": 500}), "no socket closed with 1008")

    def test_v8_sockets_that_did_not_all_log_in_again_fail(self):
        def few(report, facts):
            report["phases"][1]["recovered"] = {"none": SOCKETS - 1}
        self.assertFailsAt("db-restart", few, "every socket logged in again")

    def test_v8_lobbies_whose_gold_was_not_checked_fail(self):
        def unchecked(report, facts):
            report["phases"][1]["balancesKept"] = PLAYERS - 1
        self.assertFailsAt("db-restart", unchecked, "gold it showed first")

    def test_v13_and_v8_a_bettors_lobby_is_not_held_to_its_first_gold(self):
        # Tai Xiu (P5.5): every 10th player bets, its gold moves; the other 90 lobbies must still come back to theirs.
        def betting(kept):
            def change(report, facts):
                report["settings"]["taiXiu"] = {"betsPerSecond": 100, "bettorEvery": 10, "bettors": PLAYERS // 10, "windowSeconds": 45}
                report["phases"][1]["balancesKept"] = kept
            return change
        for kind in ("kill", "db-restart"):
            with self.subTest(kind=kind):
                verdict = self.judge(kind, betting(PLAYERS - PLAYERS // 10))
                self.assertFalse(verdict.failed, "\n".join(verdict.lines))
                self.assertFailsAt(kind, betting(PLAYERS - PLAYERS // 10 - 1), "gold it showed first")

    def test_v8_any_problem_but_refused_openings_and_cut_logins_fails(self):
        for problem in ("login.refused", "balance.changed", "ping.timeout", "reconnecting.at.end"):
            with self.subTest(problem=problem):
                self.assertFailsAt("db-restart", lambda r, f, p=problem: r["problems"].update({p: 1}), "no problem but")

    def test_v8_a_database_that_did_not_answer_or_a_host_not_healthy_fails(self):
        self.assertFailsAt("db-restart", lambda r, f: f.update(databaseAnswered=False), "the database answered")
        self.assertFailsAt("db-restart", lambda r, f: f.update(healthyAgain=False), "the database answered")

    def test_v8_a_generator_that_did_not_reconnect_fails(self):
        self.assertFailsAt("db-restart", lambda r, f: r["settings"].update(reconnect=False), "patch 5.1")

    # --- bus loss -----------------------------------------------------------------------------------------------
    def test_bus_a_socket_that_ended_fails(self):
        self.assertFailsAt("bus-loss", lambda r, f, m: r.update(problems={"closed:1011": 1}), "not one socket ended")

    def test_bus_a_cut_that_ended_no_listener_fails(self):
        self.assertFailsAt("bus-loss", lambda r, f, m: f.update(listenersEnded=[1, 1, 0]), "each cut ended")
        # Three in all, but two in one cut and none in another (review P4.6 round 1: the sum passed it).
        self.assertFailsAt("bus-loss", lambda r, f, m: f.update(listenersEnded=[2, 1, 0]), "each cut ended")
        self.assertFailsAt("bus-loss", lambda r, f, m: f.update(listenersEnded=[1, 1]), "each cut ended")

    def test_bus_a_cut_the_listener_never_came_back_from_fails_whatever_else_resynced(self):
        # A resync that was no reconnection — a payload unread or dropped — passed for one (review P4.6 round 2).
        def no_reconnect(report, facts, metrics):
            metrics[2]["Message"] = metrics_line("s-gamehost-blue-1", metrics[2]["Timestamp"],
                                                 counts=dict(BUS_AT_REST, **{"realtime.bus.resyncs": 1}),
                                                 timings={"realtime.lobby.resync.duration": 1})["Message"]
        self.assertFailsAt("bus-loss", no_reconnect, "the bus came back")

    def test_bus_a_last_cut_the_listener_never_came_back_from_fails_though_the_totals_add_up(self):
        # Review P4.6 round 3: two reconnections after the first cut, one after the second, none after the third — three
        # connections and three re-reads for three cuts passed. Seen from the database, per cut.
        def flapped_then_gone(report, facts, metrics):
            facts["listenersBack"] = [True, True, False]
            for line, n in zip(metrics, (2, 1, 0)):
                line["Message"] = metrics_line("s-gamehost-blue-1", line["Timestamp"], counts=dict(BUS_AT_REST, **{"cluster.bus.connections": n}),
                                               timings={"realtime.lobby.resync.duration": n})["Message"]
        self.assertFailsAt("bus-loss", flapped_then_gone, "the listener was back")
        self.assertFailsAt("bus-loss", lambda r, f, m: f.update(listenersBack=[True, True]), "the listener was back")
        self.assertFailsAt("bus-loss", lambda r, f, m: f.pop("listenersBack"), "the listener was back")

    def test_bus_a_connection_with_no_lobby_reread_fails_though_every_cut_had_one(self):
        # Four connections (one extra after a cut), three re-reads: one connection resynced no lobby (review P4.6 round 3).
        def extra(report, facts, metrics):
            metrics[0]["Message"] = metrics_line("s-gamehost-blue-1", metrics[0]["Timestamp"], counts=dict(BUS_AT_REST, **{"cluster.bus.connections": 2}),
                                                 timings={"realtime.lobby.resync.duration": 1})["Message"]
        self.assertFailsAt("bus-loss", extra, "the lobbies resynced after each")

    def test_a_gamehost_started_anew_whose_bus_never_connected_fails(self):
        # Review P4.6 round 3: the colour switched to, the process restarted after a kill, the one restarted beside the
        # database — a bus that never connected there kicks nobody and pushes no balance, and nothing else saw it.
        for kind, container in (("switch", "s-gamehost-green-1"), ("kill", "s-gamehost-blue-1"), ("db-restart", "s-gamehost-blue-1"),
                                ("stop", "s-gamehost-blue-1")):
            report, facts = copy.deepcopy(GOOD[kind])
            moment = facts["at"].replace(":00.000Z", ":10.000Z")
            connected = [metrics_line(container, moment, counts=dict(BUS_AT_REST, **{"cluster.bus.connections": 1}))]
            verdict = lv.judge(copy.deepcopy(report), copy.deepcopy(facts), connected)
            self.assertFalse(any(line.startswith("FAIL ") and "connected to the bus" in line for line in verdict.lines), "\n".join(verdict.lines))
            quiet = [metrics_line(container, moment, counts=BUS_AT_REST)]
            verdict = lv.judge(report, facts, quiet)
            self.assertTrue(any(line.startswith("FAIL ") and "connected to the bus" in line for line in verdict.lines), kind + "\n" + "\n".join(verdict.lines))

    def test_lines_that_carry_no_bus_number_fail_any_run(self):
        # Review P4.6 round 3: "every payload read" read 0 for a bus no line showed — none given, or none reaching them.
        def bare(report, facts, metrics):
            for line in metrics:
                line["Message"] = metrics_line(line["Container"], line["Timestamp"], counts={"cluster.bus.connections": 1},
                                               timings={"realtime.lobby.resync.duration": 1})["Message"]
        self.assertFailsAt("bus-loss", bare, "the gamehosts' lines carry their bus's numbers")
        report, facts = copy.deepcopy(GOOD["kill"])
        verdict = lv.judge(report, facts, [])
        self.assertTrue(any(line.startswith("FAIL ") and "carry their bus's numbers" in line for line in verdict.lines), "\n".join(verdict.lines))

    def test_bus_a_reconnect_with_no_resync_after_it_fails(self):
        # load-self-test's mutation of the bus loss: no resync after LISTEN — the listener comes back, no lobby re-reads.
        def no_resync(report, facts, metrics):
            metrics[0]["Message"] = metrics_line("s-gamehost-blue-1", metrics[0]["Timestamp"],
                                                 counts=dict(BUS_AT_REST, **{"cluster.bus.connections": 1}))["Message"]
        self.assertFailsAt("bus-loss", no_resync, "the lobbies resynced")

    def test_a_payload_a_bus_could_not_read_or_dropped_on_arrival_fails_any_run(self):
        # Review P4.6 round 2: each is followed by a resync whose kicks and pushes pass every other check in time.
        for key in ("cluster.bus.unreadable", "cluster.bus.overflowed"):
            self.assertFailsAt("bus-loss", lambda r, f, m, key=key: m.append(
                metrics_line("s-gamehost-green-1", "2026-10-06T10:04:00.000Z", counts={key: 1})), "the bus read every payload")
        report, facts = copy.deepcopy(GOOD["kill"])
        verdict = lv.judge(report, facts, [metrics_line("s-gamehost-blue-1", "2026-10-06T10:02:00.000Z", counts={"cluster.bus.unreadable": 2})])
        self.assertTrue(any(line.startswith("FAIL ") and "the bus read every payload" in line for line in verdict.lines), "\n".join(verdict.lines))

    def test_bus_another_colours_lines_do_not_count(self):
        def elsewhere(report, facts, metrics):
            for line in metrics:
                line["Container"] = "s-gamehost-green-1"
        self.assertFailsAt("bus-loss", elsewhere, "the lobbies resynced")

    def test_bus_without_the_metrics_lines_fails(self):
        verdict = lv.judge(*copy.deepcopy(GOOD["bus-loss"][:2]))
        self.assertTrue(any(line.startswith("FAIL ") and "metrics lines were given" in line for line in verdict.lines), "\n".join(verdict.lines))

    def test_bus_a_generator_that_reconnected_fails(self):
        self.assertFailsAt("bus-loss", lambda r, f, m: r["settings"].update(reconnect=True), "every end as a problem")


def ends(status, **counts):
    """A change of a run: round #41 ended otherwise, the run counted otherwise."""
    def change(report, facts):
        facts["taiXiuAfter"]["round"]["status"] = status
        facts["taiXiuAfter"].update(counts)
    return change


def lease(**looks):
    """A change of a kill's run: what the looks at the lease saw."""
    def change(report, facts):
        facts["taiXiu"]["lease"].update(looks)
    return change


def both(*changes):
    def change(report, facts):
        for one in changes:
            one(report, facts)
    return change


# The checks of a run that bets, as their FAIL lines begin.
E7 = "the round the kill met ended as the owner's E7 decides"
BACK = "the kill fell in betting and the driver was back before the round's close"
MISSED = "the kill made the driver miss the round's close"
STUCK = "no round is stuck past its schedule"
RECONCILED = "the ledger and the rounds reconciled clean after the run"
NONE_VOIDED = "not one round was voided during the run"
SWITCH_SETTLED = "the round live at the switch was settled"
HANDED_OVER = "the new colour took the lease"
ENDED_BEFORE_EXIT = "the round the stop met was ended before the container had exited"
NONE_LIVE_AT_EXIT = "no round was live once the container had exited"
NEW_ROUND = "a new round opened after the restart"
SWITCH_IN_GUARD = "the old colour was told to stop inside the driver's guard"
STOP_IN_GUARD = "the stop was sent inside the driver's guard"
CLOSED_AT_ITS_TIME = "the round it met was closed at its time, never frozen to be refunded"
TAKEN_ONCE_CLOSED = "the old colour had closed the round when the new one took the lease"
SETTLED_AFTER_REVEAL = "the round it met was settled no earlier than 9000 ms after it closed"


class TaiXiuVerdictTests(VerdictCase):
    """V5, V6 and V7 of docs/THIET-KE-P5.md §7, on the facts load.sh reads from the staging database (load-taixiu.sh)."""

    def test_each_good_run_that_bets_passes_under_both_its_names(self):
        names = {"kill": "V13+V5", "switch": "V9+V6", "stop": "V7"}
        for name in TAIXIU:
            with self.subTest(run=name):
                verdict = self.judge(name)
                self.assertFalse(verdict.failed, "\n".join(verdict.lines))
                kind = name.split("-")[0]
                self.assertTrue(verdict.lines[-1].startswith("PASS %s (%s): " % (names[kind], kind)), verdict.lines[-1])

    # --- every run that bets --------------------------------------------------------------------------------------
    def test_a_stuck_round_fails_any_run_that_bet(self):
        for name in TAIXIU:
            with self.subTest(run=name):
                self.assertFailsExactlyAt(name, lambda r, f: f["taiXiuAfter"].update(stuck=1), STUCK)
                # Not read is not "none".
                self.assertFailsAt(name, lambda r, f: f["taiXiuAfter"].pop("stuck"), STUCK)
                self.assertFailsAt(name, lambda r, f: f.update(taiXiuAfter=None), STUCK)

    def test_a_reconciliation_that_was_not_clean_or_did_not_run_fails_any_run_that_bet(self):
        for name in TAIXIU:
            for outcome in (False, None, "true"):
                with self.subTest(run=name, outcome=outcome):
                    self.assertFailsExactlyAt(name, lambda r, f, o=outcome: f.update(reconciliationClean=o), RECONCILED)
            with self.subTest(run=name, outcome="not recorded"):
                self.assertFailsAt(name, lambda r, f: f.pop("reconciliationClean"), RECONCILED)

    def test_a_run_that_bet_under_another_disruption_is_held_to_its_reconciliation_and_its_schedule_too(self):
        def bet(clean, stuck):
            def change(report, facts):
                facts.update(taiXiuAfter=ended_as(None, stuck=stuck), reconciliationClean=clean, reconciliation=CLEAN)
            return change
        verdict = self.judge("caddy-reload", bet(True, 0))
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        self.assertTrue(verdict.lines[-1].startswith("PASS V11 (caddy-reload)"), verdict.lines[-1])
        self.assertFailsExactlyAt("caddy-reload", bet(False, 0), RECONCILED)
        self.assertFailsExactlyAt("caddy-reload", bet(True, 2), STUCK)
        # A run that did not bet records neither, and is judged as before.
        self.assertFalse(any(STUCK in line or RECONCILED in line for line in self.judge("caddy-reload").lines))

    def test_the_hold_lasts_the_whole_round_a_kill_or_a_switch_met(self):
        # 50 s + 15 s and the margin after the disruption ended: read sooner, a round still on its way reads as one that
        # never ended.
        def until(end):
            def change(report, facts):
                report["phases"][1]["endedAt"] = end
            return change
        for name, exactly, short in (("kill-betting", "2026-10-06T10:02:20Z", "2026-10-06T10:02:19Z"),
                                     ("switch-betting", "2026-10-06T10:02:35Z", "2026-10-06T10:02:34Z")):
            with self.subTest(run=name):
                verdict = self.judge(name, until(exactly))
                self.assertFalse(verdict.failed, "\n".join(verdict.lines))
                self.assertFailsExactlyAt(name, until(short), "the hold lasted 75 s more")
        # A stop's round has ended when its container exits: its own 60 s.
        self.assertFalse(self.judge("stop-betting", until("2026-10-06T10:02:20Z")).failed)

    # --- V5 -------------------------------------------------------------------------------------------------------
    def test_v5_a_round_whose_driver_was_back_before_the_close_must_be_settled(self):
        for status in (lv.VOIDED, lv.VOIDING, lv.CLOSED, lv.OPEN, None):
            with self.subTest(status=status):
                self.assertFailsExactlyAt("kill-betting", ends(status), E7)

    def test_v5_a_round_closed_when_the_kill_fell_must_be_settled(self):
        for status in (lv.VOIDED, lv.CLOSED):
            with self.subTest(status=status):
                self.assertFailsExactlyAt("kill-paying", ends(status), E7)

    def test_v5_a_round_whose_close_was_missed_must_be_voided(self):
        # Settled all the same: recovery closed it late instead of freezing it.
        self.assertFailsExactlyAt("kill-closing", ends(lv.SETTLED, voided=0), E7)
        # The self-test's mutation v5-recover — recovery never refunds the round it froze: it stays frozen, the game stands
        # still, and the reconciliation says so.
        self.assertFailsExactlyAt("kill-closing", both(ends(lv.VOIDING, voided=0, stuck=1), lambda r, f: f.update(reconciliationClean=False)),
                                  *SELF_TEST["v5-recover-no-refund"])

    def test_v5_betting_wants_the_driver_back_before_the_close(self):
        # Back 100 ms after it: E7 voids the round, and it was — the run proved the other half of E7, not this one.
        late = both(lease(firstChangedMs=CLOSES_MS + 100, lastUnchangedOpenMs=CLOSES_MS + 50), ends(lv.VOIDED, voided=1))
        self.assertFailsExactlyAt("kill-betting", late, BACK)
        # And settled then, it fails E7 as well.
        self.assertFailsExactlyAt("kill-betting", lease(firstChangedMs=CLOSES_MS + 100, lastUnchangedOpenMs=CLOSES_MS + 50), BACK, E7)

    def test_v5_closing_wants_the_close_missed(self):
        # The restarted process held the lease 100 ms before the close: the round went on, rightly.
        in_time = both(lease(firstChangedMs=CLOSES_MS - 100, lastUnchangedOpenMs=CLOSES_MS - 300), ends(lv.SETTLED, voided=0))
        self.assertFailsExactlyAt("kill-closing", in_time, MISSED)
        # The process that died had closed the round first: the kill fell after the close.
        closed_first = both(lease(lastUnchangedOpenMs=None, lastUnchangedClosedMs=CLOSES_MS + 600), ends(lv.SETTLED, voided=0))
        self.assertFailsExactlyAt("kill-closing", closed_first, MISSED)

    def test_v5_a_round_still_open_past_its_close_before_the_kill_had_returned_proves_no_missed_close(self):
        # A driver a few milliseconds late was still alive then: only a look after the kill tells that nobody was there.
        def early_look(report, facts):
            facts["taiXiu"]["killedMs"] = CLOSES_MS + 500
            facts["taiXiu"]["lease"].update(lastUnchangedOpenMs=CLOSES_MS + 100, firstChangedMs=CLOSES_MS + 2_000)
        self.assertFailsExactlyAt("kill-closing", early_look, MISSED, E7)

    def test_v5_looks_that_cannot_tell_fail_rather_than_guess(self):
        # The last look before the close saw the old epoch, the next one — after it — the new: taken back before or after?
        unclear = lease(firstChangedMs=CLOSES_MS + 200, lastUnchangedOpenMs=CLOSES_MS - 100)
        for name, status in (("kill-betting", lv.SETTLED), ("kill-betting", lv.VOIDED), ("kill-closing", lv.VOIDED)):
            with self.subTest(run=name, status=status):
                verdict = self.judge(name, both(unclear, ends(status)))
                self.assertTrue(any(line.startswith("FAIL " + E7) and "no look at the lease fell" in line for line in verdict.lines), "\n".join(verdict.lines))
        # No look at all (the watch was not recorded), or a lease that never came back.
        self.assertFailsAt("kill-betting", lambda r, f: f["taiXiu"].update(lease=None), E7)
        self.assertFailsAt("kill-betting", lease(firstChangedMs=None, after=None, lastUnchangedOpenMs=CLOSES_MS - 100), E7)

    def test_v5_a_kill_outside_its_phase_fails(self):
        def met(status):
            def change(report, facts):
                facts["taiXiu"]["then"] = game(status, CLOSES_MS + 300)
            return change
        self.assertFailsAt("kill-betting", met(lv.CLOSED), BACK)
        self.assertFailsAt("kill-closing", met(lv.CLOSED), MISSED)
        self.assertFailsAt("kill-paying", met(lv.OPEN), "the kill fell between the round's close and its settlement")
        self.assertFailsAt("kill-paying", met(None), "the kill fell between the round's close and its settlement")

    def test_v5_any_problem_of_the_bets_fails(self):
        for problem in ("taixiu.bet.unanswered", "taixiu.bet.refused:busy", "taixiu.bet.refused:session-ended", "taixiu.bet.refused:funds",
                        "taixiu.bet.refused:other", "taixiu.bet.failed:IOException"):
            for name in ("kill-betting", "kill-closing", "kill-paying"):
                with self.subTest(run=name, problem=problem):
                    self.assertFailsExactlyAt(name, lambda r, f, p=problem: r["problems"].update({p: 1}), "no problem but")

    def test_v5_without_a_phase_the_round_the_kill_happened_to_meet_is_judged_by_the_same_rule(self):
        def unaimed(report, facts):
            facts["taiXiu"].update(phase=None, wait={"ok": True, "waitedSeconds": 0})
        for name in ("kill-betting", "kill-closing", "kill-paying"):
            with self.subTest(run=name):
                verdict = self.judge(name, unaimed)
                self.assertFalse(verdict.failed, "\n".join(verdict.lines))
                self.assertTrue(any(line.startswith("ok   " + E7) for line in verdict.lines), "\n".join(verdict.lines))
                self.assertFalse(any(BACK in line or MISSED in line for line in verdict.lines))
        self.assertFailsExactlyAt("kill-betting", both(unaimed, ends(lv.VOIDED, voided=1)), E7)
        self.assertFailsExactlyAt("kill-closing", both(unaimed, ends(lv.SETTLED, voided=0)), E7)

    def test_v5_a_kill_that_met_no_live_round_says_so_and_judges_the_rest(self):
        # Between a settlement and the next round: nothing for E7 to end.
        def gap(report, facts):
            facts["taiXiu"].update(phase=None, then=game(None, CLOSES_MS + 9_000), lease={"before": 7, "after": 8, "firstChangedMs": CLOSES_MS + 11_000,
                                                                                         "lastUnchangedOpenMs": None, "lastUnchangedClosedMs": None})
            facts["taiXiuAfter"]["round"] = None
        verdict = self.judge("kill-paying", gap)
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        self.assertIn("note no round was live when the kill fell: none for E7 to end", verdict.lines)
        self.assertFalse(any(E7 in line for line in verdict.lines if not line.startswith("note ")))
        # A note is no check: the count is of the checks — that note, the box's (nothing was recorded of it here) and the
        # summary aside.
        checks = sum(1 for line in verdict.lines[:-1] if line.startswith(("ok   ", "FAIL ")))
        self.assertEqual(len(verdict.lines) - 3, checks)
        self.assertEqual(2, sum(1 for line in verdict.lines if line.startswith("note ")))
        self.assertTrue(verdict.lines[-1].endswith(": %d checks" % checks), verdict.lines[-1])
        self.assertFailsExactlyAt("kill-paying", both(gap, lambda r, f: f["taiXiuAfter"].update(stuck=1)), STUCK)

    # --- V6 -------------------------------------------------------------------------------------------------------
    def test_v6_a_round_voided_during_the_run_fails_whichever_round_it_was(self):
        for name in ("switch-betting", "switch-paying"):
            with self.subTest(run=name):
                self.assertFailsExactlyAt(name, lambda r, f: f["taiXiuAfter"].update(voided=1), NONE_VOIDED)

    def test_v6_none_voided_among_no_round_at_all_proves_nothing(self):
        self.assertFailsExactlyAt("switch-betting", lambda r, f: f["taiXiuAfter"].update(settled=0), NONE_VOIDED)
        self.assertFailsAt("switch-betting", lambda r, f: f["taiXiuAfter"].pop("voided"), NONE_VOIDED)

    def test_v6_the_round_live_at_the_switch_voided_fails_at_both_as_the_self_test_expects(self):
        # The self-test's mutation v6-void: the draining driver ends its round instead of handing it over.
        self.assertFailsExactlyAt("switch-betting", ends(lv.VOIDED, voided=1), *SELF_TEST["v6-void-no-hand-over"])

    def test_v6_the_round_live_at_the_switch_not_settled_fails(self):
        for status in (lv.CLOSED, lv.OPEN, None):
            with self.subTest(status=status):
                self.assertFailsExactlyAt("switch-paying", ends(status), SWITCH_SETTLED)

    def test_v6_a_lease_whose_epoch_did_not_move_fails(self):
        self.assertFailsExactlyAt("switch-betting", lambda r, f: f["taiXiuAfter"].update(leaseEpoch=7), HANDED_OVER)
        self.assertFailsAt("switch-betting", lambda r, f: f["taiXiu"]["then"].pop("leaseEpoch"), HANDED_OVER)

    def test_v6_a_switch_outside_its_phase_fails(self):
        def met(status):
            def change(report, facts):
                facts["taiXiu"]["then"] = game(status, CLOSES_MS + 300)
            return change
        self.assertFailsExactlyAt("switch-betting", met(lv.CLOSED), "the old colour was told to stop in the round's betting phase")
        self.assertFailsExactlyAt("switch-paying", met(lv.OPEN), "the old colour was told to stop in the round's paying phase")

    def test_v6_a_bet_refused_fails_the_switch_as_any_problem_does(self):
        self.assertFailsExactlyAt("switch-betting", lambda r, f: r["problems"].update({"taixiu.bet.refused:busy": 1}), "no opening refused")

    def test_v6_a_switch_that_met_no_live_round_says_so(self):
        def gap(report, facts):
            facts["taiXiu"].update(phase=None, then=game(None, CLOSES_MS + 9_000))
            facts["taiXiuAfter"]["round"] = None
        verdict = self.judge("switch-paying", gap)
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        self.assertIn("note no round was live when the old colour was told to stop: none to hand over", verdict.lines)
        self.assertFailsExactlyAt("switch-paying", both(gap, lambda r, f: f["taiXiuAfter"].update(voided=1)), NONE_VOIDED)

    # --- V7 -------------------------------------------------------------------------------------------------------
    def test_v7_a_round_left_open_at_the_exit_fails_at_both_as_the_self_test_expects(self):
        # The self-test's mutation v7-open: nobody took the lease, and the driver left without ending its round. The host
        # started again took it up: whichever way it ended later, it was live when the container had exited.
        def left_open(report, facts):
            facts["taiXiu"]["atExit"] = game(lv.OPEN, OPENS_MS + 34_000, watched=lv.OPEN)
        for later in (lv.SETTLED, lv.VOIDED):
            with self.subTest(later=later):
                self.assertFailsExactlyAt("stop-betting", both(left_open, ends(later)), *SELF_TEST["v7-open-round-left"])

    def test_v7_an_open_round_far_from_its_close_must_be_refunded_not_settled(self):
        self.assertFailsExactlyAt("stop-betting", lambda r, f: f["taiXiu"]["atExit"].update(watched=lv.SETTLED), ENDED_BEFORE_EXIT)

    def test_v7_a_closed_round_must_be_settled_before_the_exit(self):
        def still_closed(report, facts):
            facts["taiXiu"]["atExit"] = game(lv.CLOSED, CLOSES_MS + 14_200, watched=lv.CLOSED)
        self.assertFailsExactlyAt("stop-paying", still_closed, ENDED_BEFORE_EXIT, NONE_LIVE_AT_EXIT)

    def test_v7_a_closed_round_settled_before_its_nine_seconds_fails_whether_the_stop_was_aimed_at_it_or_met_it(self):
        # A drain that ends its round settles it when it is due, like any settlement: this host's sockets are open until
        # the drain is done, and a balance pushed to them must not come before the dice.
        early = lambda r, f: f["taiXiuAfter"]["round"].update(settledAtMs=CLOSES_MS + 8_999)
        unaimed = lambda r, f: f["taiXiu"].update(phase=None)
        self.assertFalse(self.judge("stop-paying", lambda r, f: f["taiXiuAfter"]["round"].update(settledAtMs=CLOSES_MS + 9_000)).failed)
        self.assertFailsExactlyAt("stop-paying", early, SETTLED_AFTER_REVEAL)
        self.assertFalse(self.judge("stop-paying", unaimed).failed)
        self.assertFailsExactlyAt("stop-paying", both(unaimed, early), SETTLED_AFTER_REVEAL)
        # At once, as a drain did before review round 2 (three seconds after the close: the wait for a successor).
        at_once = lambda r, f: f["taiXiuAfter"]["round"].update(settledAtMs=CLOSES_MS + 3_050)
        line = [line for line in self.judge("stop-paying", at_once).lines if line.startswith("FAIL " + SETTLED_AFTER_REVEAL)]
        self.assertEqual(1, len(line))
        self.assertIn("settled 3050 ms after", line[0])
        # A round the database does not show settled has no such delay to tell.
        self.assertFailsExactlyAt("stop-paying", lambda r, f: f["taiXiuAfter"]["round"].update(settledAtMs=None), SETTLED_AFTER_REVEAL)

    def test_v7_an_open_round_an_unaimed_stop_closed_and_settled_is_held_to_the_nine_seconds_too(self):
        # No phase asked, and the stop met the round in its last seconds all the same: the driver closed it at its time and
        # settled it — E7 allows an unaimed stop that —, and this settlement is no earlier than any other.
        unaimed = lambda r, f: f["taiXiu"].update(phase=None)
        lines = self.judge("stop-closing", unaimed).lines
        self.assertFalse(self.judge("stop-closing", unaimed).failed, lines)
        self.assertEqual(1, sum(1 for line in lines if SETTLED_AFTER_REVEAL in line), lines)
        # Not asked of the moment it was sent at, nor of who closed the round: it was aimed at nothing.
        self.assertFalse([line for line in lines if CLOSED_AT_ITS_TIME in line or STOP_IN_GUARD in line], lines)
        self.assertFailsExactlyAt("stop-closing", both(unaimed, round_after(settledAtMs=CLOSED_MS + 3_050)), SETTLED_AFTER_REVEAL)
        # Refunded instead — E7 allows an unaimed stop that too: there is no settlement to ask about.
        refunded = both(unaimed, ends(lv.VOIDED, voided=1), round_after(settledAtMs=None, voidedAtMs=CLOSED_MS + 60),
                        lambda r, f: f["taiXiu"]["atExit"].update(watched=lv.VOIDED))
        lines = self.judge("stop-closing", refunded).lines
        self.assertFalse(self.judge("stop-closing", refunded).failed, lines)
        self.assertFalse([line for line in lines if SETTLED_AFTER_REVEAL in line], lines)

    def test_v7_an_open_round_refunded_is_asked_no_settlement(self):
        for name in ("stop-betting",):
            lines = self.judge(name).lines
            self.assertFalse([line for line in lines if SETTLED_AFTER_REVEAL in line], lines)
        unaimed = lambda r, f: f["taiXiu"].update(phase=None)
        self.assertFalse([line for line in self.judge("stop-betting", unaimed).lines if SETTLED_AFTER_REVEAL in line])

    def test_v7_a_game_not_read_at_the_exit_fails(self):
        self.assertFailsExactlyAt("stop-betting", lambda r, f: f["taiXiu"].update(atExit=None), ENDED_BEFORE_EXIT, NONE_LIVE_AT_EXIT)

    def test_v7_no_new_round_after_the_restart_fails(self):
        self.assertFailsExactlyAt("stop-betting", lambda r, f: f["taiXiuAfter"].update(openedAfter=0), NEW_ROUND)
        self.assertFailsAt("stop-paying", lambda r, f: f["taiXiuAfter"].pop("openedAfter"), NEW_ROUND)

    def test_v7_a_gamehost_killed_at_the_end_of_its_grace_or_not_back_fails(self):
        for change in (dict(exitCode=137), dict(exited=False, exitCode=None), dict(healthyAgain=False)):
            with self.subTest(change=change):
                self.assertFailsExactlyAt("stop-betting", lambda r, f, c=change: f.update(c), "s-gamehost-blue-1 stopped by itself within its grace")

    def test_v7_passes_with_what_a_stop_costs_and_fails_at_any_other_problem(self):
        allowed = {"connect.failed:http-502": 900, "connect.failed:http-503": 3, "connect.failed:socket-ConnectionRefused": 3,
                   "connect.failed:abandoned": 7, "login.closed:none": 5, "login.closed:abandoned": 4, "login.closed:1012": 9}
        verdict = self.judge("stop-betting", lambda r, f: r["problems"].update(allowed))
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        for problem in ("login.closed:1008", "login.closed:1011", "balance.changed", "reconnecting.at.end", "taixiu.bet.refused:busy",
                        "taixiu.bet.unanswered", "connect.failed:http-401"):
            with self.subTest(problem=problem):
                self.assertFailsExactlyAt("stop-betting", lambda r, f, p=problem: r["problems"].update({p: 1}), "no problem but")

    def test_v7_sockets_and_lobbies_that_did_not_all_come_back_fail(self):
        def few(report, facts):
            report["phases"][1]["recovered"] = {"1012": SOCKETS - 1}
        self.assertFailsExactlyAt("stop-betting", few, "all %d sockets came back" % SOCKETS)

        def unchecked(report, facts):
            report["phases"][1]["balancesKept"] = PLAYERS - BETTORS - 1
        self.assertFailsExactlyAt("stop-betting", unchecked, "every lobby that does not bet")

    def test_v7_a_generator_that_did_not_reconnect_fails(self):
        self.assertFailsAt("stop-betting", lambda r, f: r["settings"].update(reconnect=False), "patch 5.1")

    def test_v7_a_record_without_the_games_facts_fails(self):
        self.assertFailsAt("stop-betting", lambda r, f: f.pop("taiXiu"), "the stop's record carries the game's facts")

    def test_v7_a_stop_outside_its_phase_fails(self):
        def met(status):
            def change(report, facts):
                facts["taiXiu"]["then"] = game(status, CLOSES_MS + 300)
            return change
        self.assertFailsAt("stop-betting", met(lv.CLOSED), "the stop met the round in its betting phase")
        self.assertFailsAt("stop-paying", met(lv.OPEN), "the stop met the round in its paying phase")

    def test_v7_without_a_phase_an_open_round_ends_either_way_but_ends(self):
        # Met in its last 8 s, an open round is closed at its time and settled; earlier, refunded.
        def unaimed(watched):
            def change(report, facts):
                facts["taiXiu"].update(phase=None)
                facts["taiXiu"]["atExit"].update(watched=watched)
                if watched == lv.SETTLED:
                    # Settled at the exit, the round is settled in the database too: closed at its time, and settled when
                    # that was due — an unaimed stop's settlement is held to the nine seconds as any other.
                    facts["taiXiuAfter"]["round"].update(status=lv.SETTLED, closedAtMs=CLOSED_MS, settledAtMs=SETTLED_MS)
            return change
        for watched in (lv.SETTLED, lv.VOIDED):
            with self.subTest(watched=watched):
                self.assertFalse(self.judge("stop-betting", unaimed(watched)).failed)
        self.assertFailsExactlyAt("stop-betting", unaimed(lv.OPEN), ENDED_BEFORE_EXIT)
        self.assertFailsExactlyAt("stop-betting", unaimed(lv.VOIDING), ENDED_BEFORE_EXIT)


def sent(before_close):
    """A change of a run aimed at the last seconds: the stop was sent that long before the round's close."""
    def change(report, facts):
        facts["taiXiu"].update(stopSentMs=CLOSES_MS - before_close, sentBeforeCloseMs=before_close)
    return change


def round_after(**fields):
    """A change of a run: what the database holds of round #41 once the run has ended."""
    def change(report, facts):
        facts["taiXiuAfter"]["round"].update(fields)
    return change


class LastSecondsTests(VerdictCase):
    """A switch and a stop aimed at a round's last seconds of betting (load.sh --taixiu-phase closing): the driver, told
    to stop inside its guard, closes the round itself — and a run that was not told inside it is no run of the drill."""

    BOTH = (("switch-closing", SWITCH_IN_GUARD), ("stop-closing", STOP_IN_GUARD))

    def test_the_stop_must_be_sent_between_four_and_one_and_a_half_seconds_before_the_close(self):
        for name, check in self.BOTH:
            for before in (4_000, 3_999, 1_501, 1_500):
                with self.subTest(run=name, before=before):
                    self.assertFalse(self.judge(name, sent(before)).failed)
            for before in (4_001, 20_000, 1_499, 300, 0, -1, -2_500):
                with self.subTest(run=name, before=before):
                    self.assertFailsExactlyAt(name, sent(before), check)

    def test_a_stop_sent_outside_the_guard_is_said_to_have_missed_its_moment(self):
        for name, check in self.BOTH:
            with self.subTest(run=name):
                early = [line for line in self.judge(name, sent(4_600)).lines if line.startswith("FAIL " + check)]
                self.assertEqual(1, len(early), early)
                self.assertIn("it missed its moment: sent 4600 ms before round #41's close", early[0])
                self.assertIn("run it again", early[0])
                late = [line for line in self.judge(name, sent(-700)).lines if line.startswith("FAIL " + check)]
                self.assertIn("it missed its moment: sent 700 ms AFTER round #41's close", late[0])
                good = [line for line in self.judge(name).lines if line.startswith("ok   " + check)]
                self.assertEqual(1, len(good), good)
                self.assertIn("3600 ms before round #41's close", good[0])
                self.assertNotIn("missed", good[0])

    def test_the_moment_is_the_instant_the_stop_was_sent_against_the_rounds_close_not_a_number_the_record_states(self):
        # sentBeforeCloseMs is the record's own subtraction, for its reader: the verdict makes it again from the two instants.
        for name, check in self.BOTH:
            with self.subTest(run=name):
                self.assertFailsExactlyAt(name, lambda r, f: f["taiXiu"].update(stopSentMs=CLOSES_MS - 4_500), check)
                self.assertFalse(self.judge(name, lambda r, f: f["taiXiu"].update(sentBeforeCloseMs=99_999)).failed)

    def test_a_record_that_does_not_say_when_the_stop_was_sent_is_no_run_of_the_drill(self):
        for name, check in self.BOTH:
            for missing in (None, "soon", True):
                with self.subTest(run=name, missing=missing):
                    self.assertFailsExactlyAt(name, lambda r, f, m=missing: f["taiXiu"].update(stopSentMs=m), check)
            with self.subTest(run=name):
                self.assertFailsExactlyAt(name, lambda r, f: f["taiXiu"].pop("stopSentMs"), check)

    def test_a_round_no_longer_open_when_it_was_seen_fails_at_the_phase_and_at_the_moment(self):
        def closed_already(report, facts):
            facts["taiXiu"]["then"] = game(lv.CLOSED, CLOSES_MS + 300)
            facts["taiXiu"].update(stopSentMs=CLOSES_MS + 500)
        self.assertFailsExactlyAt("switch-closing", closed_already, "the old colour was told to stop in the round's closing phase", SWITCH_IN_GUARD)
        self.assertFailsExactlyAt("stop-closing", closed_already, "the stop met the round in its closing phase", STOP_IN_GUARD)

    def test_no_live_round_at_the_moment_fails_at_the_phase_and_at_the_moment(self):
        def gap(report, facts):
            facts["taiXiu"]["then"] = game(None, CLOSES_MS + 12_000)
            facts["taiXiuAfter"]["round"] = None
        self.assertFailsExactlyAt("switch-closing", gap, "the old colour was told to stop in the round's closing phase", SWITCH_IN_GUARD)
        self.assertFailsExactlyAt("stop-closing", gap, "the stop met the round in its closing phase", STOP_IN_GUARD)

    def test_a_round_that_was_frozen_and_refunded_instead_fails_every_check_of_how_it_ended(self):
        voided = both(ends(lv.VOIDED, voided=1), round_after(settledAtMs=None, voidedAtMs=CLOSED_MS + 60))
        self.assertFailsExactlyAt("switch-closing", voided, NONE_VOIDED, SWITCH_SETTLED, CLOSED_AT_ITS_TIME, TAKEN_ONCE_CLOSED, SETTLED_AFTER_REVEAL)
        at_the_exit = both(voided, lambda r, f: f["taiXiu"]["atExit"].update(watched=lv.VOIDED))
        self.assertFailsExactlyAt("stop-closing", at_the_exit, ENDED_BEFORE_EXIT, CLOSED_AT_ITS_TIME, SETTLED_AFTER_REVEAL)

    def test_a_round_closed_before_its_close_time_fails(self):
        early = round_after(closedAtMs=CLOSES_MS - 1, settledAtMs=CLOSES_MS - 1 + 9_020)
        on_time = round_after(closedAtMs=CLOSES_MS, settledAtMs=CLOSES_MS + 9_020)
        for name in ("switch-closing", "stop-closing"):
            with self.subTest(run=name):
                self.assertFailsExactlyAt(name, early, CLOSED_AT_ITS_TIME)
                self.assertFalse(self.judge(name, on_time).failed)
                self.assertFailsExactlyAt(name, round_after(closedAtMs=None), *(
                    [CLOSED_AT_ITS_TIME, SETTLED_AFTER_REVEAL] + ([TAKEN_ONCE_CLOSED] if name == "switch-closing" else [])))

    def test_a_round_settled_sooner_than_nine_seconds_after_its_close_fails(self):
        for name in ("switch-closing", "stop-closing"):
            with self.subTest(run=name):
                self.assertFalse(self.judge(name, round_after(settledAtMs=CLOSED_MS + 9_000)).failed)
                self.assertFailsExactlyAt(name, round_after(settledAtMs=CLOSED_MS + 8_999), SETTLED_AFTER_REVEAL)
                self.assertFailsExactlyAt(name, round_after(settledAtMs=None), SETTLED_AFTER_REVEAL)

    def test_v7_a_drain_that_settles_early_fails_at_the_settlement_alone_as_the_self_test_expects(self):
        # The self-test's mutation v7-early — every settlement 3 s after its close: nobody took the lease within 3 s of the
        # close, and the driver settles the round then and there, before the clients have shown the dice. (So did a drain
        # before review round 2, which settled at once.)
        at_once = both(round_after(settledAtMs=CLOSED_MS + 3_050),
                       lambda r, f: f["taiXiu"].update(atExit=game(None, CLOSED_MS + 3_400, watched=lv.SETTLED)))
        self.assertFailsExactlyAt("stop-closing", at_once, *SELF_TEST["v7-early-settlement"])
        self.assertEqual([SETTLED_AFTER_REVEAL], SELF_TEST["v7-early-settlement"])
        line = [line for line in self.judge("stop-closing", at_once).lines if line.startswith("FAIL " + SETTLED_AFTER_REVEAL)][0]
        self.assertIn("settled 3050 ms after", line)

    def test_v7_the_round_must_be_settled_before_the_container_has_exited(self):
        def still(status):
            def change(report, facts):
                facts["taiXiu"]["atExit"] = game(status, CLOSED_MS + 3_400, watched=status)
            return change
        # Left closed for the host started again to settle, or left open: live at the exit either way.
        for status in (lv.CLOSED, lv.OPEN):
            with self.subTest(status=status):
                self.assertFailsExactlyAt("stop-closing", still(status), ENDED_BEFORE_EXIT, NONE_LIVE_AT_EXIT)
        # Refunded before the exit: an open round met inside the guard is closed, not refunded (unaimed, either would do).
        self.assertFailsExactlyAt("stop-closing", lambda r, f: f["taiXiu"]["atExit"].update(watched=lv.VOIDED), ENDED_BEFORE_EXIT)

    def test_v6_the_lease_must_be_taken_after_the_round_was_closed(self):
        def acquired(at):
            return lambda r, f: f["taiXiuAfter"].update(leaseAcquiredAtMs=at)
        self.assertFalse(self.judge("switch-closing", acquired(CLOSED_MS + 1)).failed)
        # Taken before the close — an open round handed over: the new colour closed it. At the very instant: not after.
        for at in (CLOSED_MS, CLOSED_MS - 1, CLOSES_MS - 3_000, None):
            with self.subTest(at=at):
                self.assertFailsExactlyAt("switch-closing", acquired(at), TAKEN_ONCE_CLOSED)
        line = [line for line in self.judge("switch-closing", acquired(CLOSES_MS - 3_000)).lines if line.startswith("FAIL " + TAKEN_ONCE_CLOSED)][0]
        self.assertIn("3040 ms BEFORE the close", line)

    def test_v6_an_open_round_handed_over_in_its_last_seconds_fails_at_who_closed_it_alone_as_the_self_test_expects(self):
        # The self-test's mutation v6-guard: the drain offers its OPEN round 3.3 s before the close; the new colour takes
        # the lease within a second, closes the round at its time and settles it nine seconds later. Nothing is voided,
        # nothing is late — only who closed the round is not who should have.
        handed_over = lambda r, f: f["taiXiuAfter"].update(leaseAcquiredAtMs=CLOSES_MS - 2_400)
        self.assertFailsExactlyAt("switch-closing", handed_over, *SELF_TEST["v6-guard-open-round-handed-over"])
        self.assertEqual([TAKEN_ONCE_CLOSED], SELF_TEST["v6-guard-open-round-handed-over"])

    def test_v6_a_lease_whose_epoch_moved_more_than_once_is_judged_by_its_stamp_like_any_other(self):
        # Review P5.6 round 4, D4-1: a holder that asks again for the lease it was given and never heard of (the answer
        # lost, a COMMIT that stalled) moves the epoch and KEEPS the stamp — a healthy hand-over can show the epoch two
        # higher. "Up by more than one" used to fail here as "the stamp is the last acquisition's, it cannot tell": it is
        # the instant since which the lease's holder has held it without a gap, and THAT is held to the round's close.
        twice = lambda r, f: f["taiXiuAfter"].update(leaseEpoch=9)
        self.assertFalse(self.judge("switch-closing", twice).failed)
        line = [line for line in self.judge("switch-closing", twice).lines if line[5:].startswith(TAKEN_ONCE_CLOSED)][0]
        self.assertIn("500 ms after the close", line)
        self.assertIn("epoch 7 -> 9", line)
        # Its stamp before the close is the new colour holding the lease when the round was closed, however often it asked.
        before = both(twice, lambda r, f: f["taiXiuAfter"].update(leaseAcquiredAtMs=CLOSES_MS - 3_000))
        self.assertFailsExactlyAt("switch-closing", before, TAKEN_ONCE_CLOSED)
        self.assertFailsExactlyAt("switch-closing", both(twice, lambda r, f: f["taiXiuAfter"].update(leaseAcquiredAtMs=None)), TAKEN_ONCE_CLOSED)
        # An epoch that did not move — nobody took the lease — or that the record does not carry: no stamp of a new holder to read.
        self.assertFailsExactlyAt("switch-closing", lambda r, f: f["taiXiuAfter"].update(leaseEpoch=7), HANDED_OVER, TAKEN_ONCE_CLOSED)
        self.assertFailsExactlyAt("switch-closing", lambda r, f: f["taiXiuAfter"].update(leaseEpoch=6), HANDED_OVER, TAKEN_ONCE_CLOSED)
        self.assertFailsExactlyAt("switch-closing", lambda r, f: f["taiXiuAfter"].pop("leaseEpoch"), HANDED_OVER, TAKEN_ONCE_CLOSED)

    def test_a_switch_or_a_stop_aimed_elsewhere_is_asked_none_of_this(self):
        for name in ("switch-betting", "switch-paying", "stop-betting", "stop-paying"):
            with self.subTest(run=name):
                lines = self.judge(name).lines
                # But the settlement's delay of a stop that met a closed round: the stopping driver settles that one too.
                asked = {SETTLED_AFTER_REVEAL} if name == "stop-paying" else set()
                for check in (SWITCH_IN_GUARD, STOP_IN_GUARD, CLOSED_AT_ITS_TIME, TAKEN_ONCE_CLOSED, SETTLED_AFTER_REVEAL):
                    self.assertEqual(1 if check in asked else 0, sum(1 for line in lines if check in line), check)
        for name in ("switch-closing", "stop-closing"):
            with self.subTest(run=name):
                checks = sum(1 for line in self.judge(name).lines if line.startswith("ok   "))
                unaimed = sum(1 for line in self.judge(name.replace("closing", "betting")).lines if line.startswith("ok   "))
                self.assertEqual({"switch-closing": 4, "stop-closing": 3}[name], checks - unaimed)

    def test_the_window_is_inside_the_drivers_guard_and_the_wait_inside_the_window(self):
        root = SCRIPT.parent.parent.parent
        driver = (root / "backend" / "src" / "Platform.GameHost" / "Games" / "TaiXiu" / "RoundDriver.cs").read_text(encoding="utf-8")
        guard_ms = 1000 * int(re.search(r"TimeSpan HandOverGuard = TimeSpan\.FromSeconds\((\d+)\);", driver).group(1))
        waits = (SCRIPT.parent / "load-taixiu.sh").read_text(encoding="utf-8")
        seen_at_most, seen_at_least = (int(re.search(r"^guard_%s_ms=(\d+)$" % bound, waits, re.M).group(1)) for bound in ("at_most", "at_least"))
        # Sent inside the guard, with room: the driver reads the round after the stop reached it.
        self.assertLess(lv.GUARD_SENT_AT_MOST_MS, guard_ms)
        # The wait never returns a moment the verdict would refuse as too early, and leaves the stop time to be sent.
        self.assertLessEqual(seen_at_most, lv.GUARD_SENT_AT_MOST_MS)
        self.assertGreater(seen_at_least, lv.GUARD_SENT_AT_LEAST_MS)
        self.assertLess(seen_at_least, seen_at_most)
        self.assertGreater(lv.GUARD_SENT_AT_LEAST_MS, 0)

    def test_the_settlement_is_held_to_the_drivers_own_delay(self):
        root = SCRIPT.parent.parent.parent
        driver = (root / "backend" / "src" / "Platform.GameHost" / "Games" / "TaiXiu" / "RoundDriver.cs").read_text(encoding="utf-8")
        parameters = (root / "backend" / "src" / "Games.TaiXiu" / "RoundParameters.cs").read_text(encoding="utf-8")
        self.assertIn("TimeSpan SettleDelay = RoundParameters.ClientRevealDelay + RevealMargin;", driver)
        margin = int(re.search(r"TimeSpan RevealMargin = TimeSpan\.FromSeconds\((\d+)\);", driver).group(1))
        shake = int(re.search(r"TimeSpan ClientRevealDelay = TimeSpan\.FromSeconds\((\d+)\);", parameters).group(1))
        self.assertEqual(1000 * (shake + margin), lv.SETTLE_AFTER_CLOSE_MS)


# --- V16 (docs/THIET-KE-P5.md §7): a run that bets on Tài Xỉu, nothing disrupted -----------------------------------------
# 100 players, every 10th betting: 10 bets a second over the 45 s window of each round — 450 a round — for a hold of
# 300 s. A round lasts 65 s: four fit in the hold whole.
PER_ROUND = 450
NO_SAMPLE = {"count": 0, "p50": None, "p90": None, "p95": None, "p99": None, "p999": None, "max": None}


def timed(count, p50, p99, largest):
    return {"count": count, "p50": p50, "p90": p99, "p95": p99, "p99": p99, "p999": largest, "max": largest}


def game_phase(name, start, end, rounds=0, sent=0, taken=None, closed=0, confirm=None, logins=0, **more):
    """A phase of a run that bets: every bet sent taken, at 10,000 each, but the ones refused "closed"."""
    taken = sent - closed if taken is None else taken
    answered = sent and timed(sent, 8.0, 31.0, 64.0)
    taixiu = {
        "rounds": rounds, "sent": sent, "taken": taken, "staked": taken * 10_000, "refused": {"closed": closed} if closed else {},
        "skipped": 0, "skippedPending": 0, "lost": 0, "notices": 0, "overdueAtEnd": 0, "pendingAtEnd": 0,
        "snapshots": 0, "resnapshots": 0, "confirm": confirm or answered or dict(NO_SAMPLE),
        "newRoundSpread": timed(rounds * PLAYERS, 1.0, 9.0, 14.0) if rounds else dict(NO_SAMPLE),
        "resultSpread": timed(rounds * PLAYERS, 1.0, 9.0, 14.0) if rounds else dict(NO_SAMPLE),
        # Each lobby at each round's 1002, 1004 and reveal, and a bettor's after each bet taken.
        "refresh": {"sent": 3 * rounds * PLAYERS + taken, "answered": 3 * rounds * PLAYERS + taken, "unanswered": 0,
                    "latency": timed(3 * rounds * PLAYERS, 4.0, 22.0, 40.0) if rounds else dict(NO_SAMPLE),
                    # Each cmd 310 of a lobby that does not bet showed the gold of its login.
                    "kept": 3 * rounds * (PLAYERS - BETTORS)},
        "chat": {"sent": 0, "skipped": 0, "received": 0, "refused": 0},
    }
    taixiu.update(more)
    return dict(phase(name, start, end), logIn=timed(logins, 6.0, 30.0, 45.0) if logins else dict(NO_SAMPLE),
                connect=timed(logins, 3.0, 12.0, 20.0) if logins else dict(NO_SAMPLE),
                generatorGc={"pauseMs": 90.0, "gen0": 12, "gen1": 3, "gen2": 0, "allocatedMb": 420.0, "serverGc": False, "heaps": 1},
                taiXiu=taixiu)


def lag_line(at, close=None, opened=None, confirm=None, counts=None):
    """A gamehost's metrics line in which the narrator told a close, a new round, with these lags (ms) — and the host
    answered a round's balances: every lobby's at its 1002, at its 1004 and at its reveal."""
    timings = {}
    for key, value in (("taixiu.narrator.lag|close", close), ("taixiu.narrator.lag|open", opened), ("taixiu.bet.confirm", confirm)):
        if value is not None:
            timings[key] = {"count": 1, "p50": value, "p99": value, "max": value}
    snapshot = {"seconds": 5, "counts": dict(BUS_AT_REST, **{"realtime.balance.asks|answered": 3 * PLAYERS}, **(counts or {})), "timings": timings}
    return {"Container": "s-gamehost-blue-1", "Timestamp": at, "Message": "Realtime metrics " + json.dumps(snapshot)}


def held_by_the_database(report, facts):
    """The database's count and sum of the run's bets, as the report has them."""
    facts["taiXiuAfter"]["bets"] = {"count": sum(p["taiXiu"]["taken"] for p in report["phases"]),
                                    "staked": sum(p["taiXiu"]["staked"] for p in report["phases"])}


def v16_run():
    report = {
        "settings": {"steps": [PLAYERS], "miniGame": True, "reconnect": False,
                     "taiXiu": {"betsPerSecond": 10, "bettorEvery": 10, "bettors": BETTORS, "windowSeconds": 45, "bunchSeconds": 0,
                                "refreshMoney": True, "chatPerSecond": 0, "skippedShare": 0.01, "minStake": 1_000, "maxStake": 20_000}},
        "problems": {},
        "phases": [
            # The ramp met a round half-way (its snapshot): no 1002 of it, some of its bets.
            game_phase("ramp-%d" % PLAYERS, "2026-10-06T09:59:50Z", "2026-10-06T10:00:00Z", sent=90, logins=SOCKETS, snapshots=PLAYERS),
            # Four rounds opened in the hold; two bets reached the host as betting closed.
            game_phase("hold-%d" % PLAYERS, "2026-10-06T10:00:00Z", "2026-10-06T10:05:00Z", rounds=4, sent=4 * PER_ROUND, closed=2),
            game_phase("shutdown", "2026-10-06T10:05:00Z", "2026-10-06T10:05:01Z"),
        ],
    }
    facts = {"kind": "v16", "reconciliationClean": True, "reconciliation": CLEAN,
             "taiXiuAfter": {"round": None, "settled": 5, "voided": 0, "openedAfter": 5, "stuck": 0, "leaseEpoch": 7, "atMs": 9, "roundMs": 65_000}}
    held_by_the_database(report, facts)
    # A round every 65 s from 10:00:10 on: its new round told 190 ms after it opened, its close 210 ms after it closed.
    metrics = []
    for index, minute_second in enumerate(("00:10", "01:15", "02:20", "03:25")):
        metrics.append(lag_line("2026-10-06T10:%s.000Z" % minute_second, opened=190.0, confirm=12.0))
        metrics.append(lag_line("2026-10-06T10:%s.000Z" % ("01:00", "02:05", "03:10", "04:15")[index], close=210.0, confirm=14.0))
    return report, facts, metrics


RUNS["v16"] = v16_run()

# The checks of V16, as their FAIL lines begin.
NO_PROBLEM = "the generator ended with no problem of its own"
NO_LOGIN = "no login fell in the hold"
ROUNDS_SEEN = "the hold saw the game's rounds"
BET_EVERY_ROUND = "the bettors bet in every round the hold saw"
TAKEN = "the host took the bets of the rounds the hold lasted"
CLOSED_CAP = "betting closed refused no more than"
CONFIRM = "the hold's bets were answered within"
REFRESH = "the hold's balance refreshes (cmd 310) were all answered, within"
HOST_ANSWERED = "the host answered every balance asked of it in the hold"
DATABASE = "the database holds the bets the run calls taken"
TOLD_CLOSE = "the narrator told every close within"
TOLD_OPEN = "the narrator told every new round within"
LATE_ZONES = "the zones a close or a new round came too late for were no more than"


def hold_bets(**fields):
    """A change of the V16 run: the hold's Tài Xỉu numbers, the database agreeing with the report again."""
    def change(report, facts, metrics):
        report["phases"][1]["taiXiu"].update(fields)
        if "taken" in fields and "staked" not in fields:
            report["phases"][1]["taiXiu"]["staked"] = fields["taken"] * 10_000
        held_by_the_database(report, facts)
    return change


def hold_refreshes(**fields):
    """A change of the V16 run: the hold's balance refreshes (cmd 310)."""
    def change(report, facts, metrics):
        report["phases"][1]["taiXiu"]["refresh"].update(fields)
    return change


def together(*changes):
    def change(report, facts, metrics):
        for one in changes:
            one(report, facts, metrics)
    return change


def lags(kind, value, keep=4):
    """A change of the V16 run: the lag of the first `keep` closes ("close") or new rounds ("open") the narrator told;
    value None: those lines carry none."""
    def change(report, facts, metrics):
        mine = [line for line in metrics if "taixiu.narrator.lag|" + kind in line["Message"]]
        for index, line in enumerate(mine):
            snapshot = json.loads(line["Message"][line["Message"].find("{"):])
            if index >= keep or value is None:
                del snapshot["timings"]["taixiu.narrator.lag|" + kind]
            else:
                snapshot["timings"]["taixiu.narrator.lag|" + kind].update(p99=value, max=value)
            line["Message"] = "Realtime metrics " + json.dumps(snapshot)
    return change


# What the box was during a run, as deploy/scripts/load-box.py records it (box.json): stolen from during the hold; not;
# and pinned. The verdict reads "hold.stolen", the hold's steal, and the notes — sentences load-box.py wrote.
STOLEN_BOX = {"pinned": False, "hold": {"name": "hold-100", "windows": 48, "stolen": True, "steal": {"avg": 2.4, "p99": 6.1, "max": 7.0}},
              "notes": ["the box over hold-100 (host /proc/stat, 8 CPUs, 48 windows): cpu user 41.2 % system 12.0 % iowait 0.3 % idle 44.1 %; "
                        "steal avg 2.40 % p99 6.10 % max 7.00 %",
                        "the box's reference over the hold (no line of ours in it): Caddy 38.55 ms of CPU per 1,000 frames (cpu avg 106.0 %), the "
                        "generator 36.73 ms (cpu avg 101.0 %), at 27500 frames a second through the game host",
                        "THE BOX WAS STOLEN FROM during this run (steal avg 2.40 % over the hold, worst window 7.00 %; the bounds: 1 % on average, "
                        "5 % in a window): its latency numbers are not comparable with another run's"]}
QUIET_BOX = {"pinned": False, "hold": {"name": "hold-100", "windows": 48, "stolen": False, "steal": {"avg": 0.1, "p99": 0.4, "max": 0.5}},
             "notes": ["the box over hold-100 (host /proc/stat, 8 CPUs, 48 windows): cpu user 41.2 % system 12.0 % iowait 0.3 % idle 46.4 %; "
                       "steal avg 0.10 % p99 0.40 % max 0.50 %"]}
PINNED_BOX = dict(QUIET_BOX, pinned=True, cpusets={"drivers": "0-2", "served": "3-7"}, notes=QUIET_BOX["notes"] + [
    "PINNED run: the generator and Caddy on CPUs 0-2, the game host and PostgreSQL on CPUs 3-7 - its numbers are never to be compared with an "
    "unpinned run's. Production runs on the same machine, on every CPU: a pin reserves nothing",
    "slow statements (PostgreSQL's log from 20 ms; the runtime role's sessions opened for the run - the game host's, every one): 3 in the run, "
    "p50 23.0 p99 41.0 max 41.0 ms; 3 in the hold, 2 of them in its bet lines (4 five-second lines in which the host confirmed bets)"])


class V16Tests(VerdictCase):
    def test_a_run_that_bet_through_every_round_passes(self):
        verdict = self.judge("v16")
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        self.assertEqual("PASS V16 (v16): 19 checks", verdict.lines[-1])
        for check in (NO_PROBLEM, NO_LOGIN, ROUNDS_SEEN, BET_EVERY_ROUND, TAKEN, CLOSED_CAP, CONFIRM, REFRESH, DATABASE, NONE_VOIDED, STUCK,
                      RECONCILED, TOLD_CLOSE, TOLD_OPEN, LATE_ZONES, HOST_ANSWERED):
            with self.subTest(check=check):
                self.assertEqual(1, sum(1 for line in verdict.lines if line.startswith("ok   " + check)), "\n".join(verdict.lines))

    def test_the_first_real_run_of_ten_thousand_players_would_have_failed_at_its_latency_alone(self):
        # 2026-10-09, report 20261009T135509Z: 28 rounds in 30 min, 125,998 bets, all taken, 1,322,724,000 staked and in the
        # database, the narrator within 294 ms — and a bet confirmed in 150 to 380 ms at p99, not 50.
        def first_run(report, facts, metrics):
            report["settings"]["taiXiu"].update(betsPerSecond=100, bettors=1_000)
            ramp, hold = report["phases"][0], report["phases"][1]
            ramp["taiXiu"].update(sent=0, taken=0, staked=0, confirm=dict(NO_SAMPLE))
            hold.update(endedAt="2026-10-06T10:30:00Z")
            hold["taiXiu"].update(rounds=28, sent=125_998, taken=125_998, staked=1_322_724_000, refused={}, confirm=timed(125_998, 21.0, 380.0, 912.0))
            # That run's generator asked no lobby for its balance yet (it learned to after it): given here what its 28 rounds
            # owe, answered in time, so that the test still shows the one thing the run measured and missed.
            hold["taiXiu"]["refresh"].update(sent=3 * 28 * PLAYERS + 125_998, answered=3 * 28 * PLAYERS + 125_998, latency=timed(3 * 28 * PLAYERS, 4.0, 22.0, 40.0))
            facts["taiXiuAfter"].update(settled=28, bets={"count": 125_998, "staked": 1_322_724_000})
            del metrics[:]
            for index in range(27):
                at = datetime(2026, 10, 6, 10, 0, 30, tzinfo=timezone.utc) + timedelta(seconds=65 * index)
                metrics.append(lag_line(at.isoformat(), opened=292.0, close=294.0))
        self.assertFailsExactlyAt("v16", first_run, CONFIRM)

    def test_the_second_real_run_fails_at_its_ramps_refusals_at_its_bets_and_at_its_refreshes(self):
        # 2026-10-09, report 20261009T185451Z, the first run that asked for balances as the client does: 27 rounds in the hold,
        # 125,894 bets all taken, the money exact — a bet confirmed in 709 ms at p99, and a balance refresh, one read each
        # through the database gate's 24 permits, in 723 ms at p50 and 2,280 ms at p99; 391 bets refused "too fast" in the
        # ramp, where the generator asked of its first bettors what no player does.
        def second_run(report, facts, metrics):
            report["settings"]["taiXiu"].update(betsPerSecond=100, bettors=1_000, bunchSeconds=15, chatPerSecond=2)
            report["problems"].update({"taixiu.bet.refused:too-fast": 391})
            ramp, hold = report["phases"][0], report["phases"][1]
            ramp["taiXiu"].update(rounds=1, sent=3_247, taken=2_856, staked=30_176_000, refused={"too-fast": 391}, confirm=timed(3_247, 33.6, 211.8, 308.7))
            hold.update(endedAt="2026-10-06T10:30:00Z")
            hold["taiXiu"].update(rounds=27, sent=125_894, taken=125_894, staked=1_320_836_000, refused={}, confirm=timed(125_894, 67.2, 708.8, 2_203.7))
            hold["taiXiu"]["refresh"].update(sent=955_894, answered=955_894, unanswered=0, latency=timed(955_630, 722.9, 2_279.9, 4_129.5))
            facts["taiXiuAfter"].update(settled=29, bets={"count": 128_750, "staked": 1_351_012_000})
            del metrics[:]
            for index in range(27):
                at = datetime(2026, 10, 6, 10, 0, 30, tzinfo=timezone.utc) + timedelta(seconds=65 * index)
                metrics.append(lag_line(at.isoformat(), opened=393.7, close=474.1))
        self.assertFailsExactlyAt("v16", second_run, NO_PROBLEM, CONFIRM, REFRESH)

    # --- the generator's own problems, the phases ---------------------------------------------------------------------
    def test_any_problem_of_the_generators_own_fails(self):
        for problem in ("closed:1012", "ping.timeout", "taixiu.bet.unanswered", "taixiu.bet.late", "taixiu.bet.skipped",
                        "taixiu.bet.refused:funds", "lobby.refresh.unanswered", "frame.undecoded", "taixiu.chat.refused"):
            with self.subTest(problem=problem):
                self.assertFailsExactlyAt("v16", lambda r, f, m, p=problem: r["problems"].update({p: 1}), NO_PROBLEM)

    def test_a_run_whose_last_phase_is_not_its_hold_fails_and_judges_what_it_still_can(self):
        def stopped_early(report, facts, metrics):
            del report["phases"][1]
            held_by_the_database(report, facts)
        verdict = self.judge("v16", stopped_early)
        self.assertIn("FAIL the run's last measured phase is the hold of its last step", verdict.lines)
        self.assertTrue(any(line.startswith("ok   " + DATABASE) for line in verdict.lines), "\n".join(verdict.lines))
        self.assertFalse(any(CONFIRM in line or ROUNDS_SEEN in line for line in verdict.lines))

    def test_a_login_or_an_opening_in_the_hold_fails_the_latencies_are_the_held_loads_alone(self):
        for field in ("logIn", "connect"):
            with self.subTest(field=field):
                self.assertFailsExactlyAt("v16", lambda r, f, m, k=field: r["phases"][1].update({k: timed(1, 5.0, 5.0, 5.0)}), NO_LOGIN)

    def test_the_ramp_is_printed_apart_and_judged_by_nothing(self):
        # A ramp whose bets took a second each: said, and no check looks at it.
        def slow_ramp(report, facts, metrics):
            report["phases"][0]["taiXiu"]["confirm"] = timed(90, 800.0, 1_200.0, 1_500.0)
        verdict = self.judge("v16", slow_ramp)
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        ramp = [line for line in verdict.lines if line.startswith("note ramp-100 (10 s, kept apart: judged by nothing)")]
        self.assertEqual(1, len(ramp), "\n".join(verdict.lines))
        self.assertIn("confirm p50 800.0 p99 1200.0 max 1500.0 ms (90); logins 200 p99 30.0 ms", ramp[0])
        self.assertTrue(any(line.startswith("note hold-100 (300 s): rounds 4, bets sent 1800 taken 1798 staked 17980000, refused closed=2")
                            for line in verdict.lines), "\n".join(verdict.lines))

    # --- the rounds -------------------------------------------------------------------------------------------------
    def test_a_hold_that_saw_fewer_rounds_than_fit_in_it_fails(self):
        # Four rounds of 65 s fit in 300 s whole: three at least open in it. The bets left as they are: only the rounds lack.
        self.assertFailsExactlyAt("v16", hold_bets(rounds=2, sent=3 * PER_ROUND, taken=3 * PER_ROUND), ROUNDS_SEEN)
        verdict = self.judge("v16", hold_bets(rounds=3, sent=3 * PER_ROUND, taken=3 * PER_ROUND))
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))

    def test_the_rounds_length_is_the_databases_not_a_number_written_in_the_verdict(self):
        # Rounds of 30 s: ten fit, nine at least must open — four is the narrator gone quiet.
        self.assertFailsAt("v16", lambda r, f, m: f["taiXiuAfter"].update(roundMs=30_000), ROUNDS_SEEN)
        # Not read: nothing to hold the rounds to.
        self.assertFailsAt("v16", lambda r, f, m: f["taiXiuAfter"].pop("roundMs"), ROUNDS_SEEN + ": 4 opened in its 300 s, a round lasting ? s")
        self.assertFailsAt("v16", lambda r, f, m: f.pop("taiXiuAfter"), ROUNDS_SEEN)

    def test_a_hold_shorter_than_two_rounds_shows_none_whole(self):
        def short(report, facts, metrics):
            report["phases"][1].update(endedAt="2026-10-06T10:02:00Z")
            report["phases"][1]["taiXiu"].update(rounds=2)
        self.assertFailsAt("v16", short, ROUNDS_SEEN)

    # --- the bets ---------------------------------------------------------------------------------------------------
    def test_bets_sent_are_held_to_the_rate_the_window_and_the_rounds_seen(self):
        # Four rounds seen: between three rounds' worth less 2 % (1,323) and five rounds' worth (2,250).
        for sent, passes in ((1_323, True), (1_322, False), (2_250, True), (2_251, False)):
            with self.subTest(sent=sent):
                change = hold_bets(sent=sent, taken=1_323, refused={})
                if passes:
                    self.assertFalse(self.judge("v16", change).failed, "\n".join(self.judge("v16", change).lines))
                else:
                    self.assertFailsExactlyAt("v16", change, BET_EVERY_ROUND)

    def test_a_run_asked_for_no_bet_a_round_fails(self):
        self.assertFailsAt("v16", lambda r, f, m: r["settings"]["taiXiu"].update(betsPerSecond=0), BET_EVERY_ROUND)
        # And one that then sent none: nothing owed and nothing sent is no run that bet.
        def nothing(report, facts, metrics):
            report["settings"]["taiXiu"].update(betsPerSecond=0)
            hold_bets(sent=0, taken=0, refused={}, confirm=dict(NO_SAMPLE))(report, facts, metrics)
        self.assertFailsAt("v16", nothing, BET_EVERY_ROUND)

    def test_bets_taken_are_held_to_what_the_whole_rounds_of_the_hold_owe(self):
        # Three whole rounds of 450, less 2 %: 1,323.
        self.assertFailsExactlyAt("v16", hold_bets(taken=1_322), TAKEN)
        self.assertFalse(self.judge("v16", hold_bets(taken=1_323)).failed)

    def test_a_host_that_refuses_every_bet_as_closed_fails_as_the_self_test_expects(self):
        # The self-test's mutation v16-closed: the host's view of the round never shows one taking bets.
        self.assertFailsExactlyAt("v16", hold_bets(taken=0, refused={"closed": 4 * PER_ROUND}), *SELF_TEST["v16-closed-round-view"])

    def test_betting_closed_is_held_to_three_a_round(self):
        # Four rounds in the run: twelve.
        self.assertFalse(self.judge("v16", hold_bets(taken=4 * PER_ROUND - 12, refused={"closed": 12})).failed)
        self.assertFailsExactlyAt("v16", hold_bets(taken=4 * PER_ROUND - 13, refused={"closed": 13}), CLOSED_CAP)

    def test_betting_closed_is_counted_over_the_whole_run(self):
        def in_the_ramp(report, facts, metrics):
            report["phases"][0]["taiXiu"]["refused"] = {"closed": 13}
        self.assertFailsExactlyAt("v16", in_the_ramp, CLOSED_CAP)

    # --- the latency ------------------------------------------------------------------------------------------------
    def test_a_p99_over_fifty_milliseconds_fails(self):
        self.assertFalse(self.judge("v16", hold_bets(confirm=timed(1_800, 9.0, 50.0, 300.0))).failed)
        # The self-test's mutation v16-slow-bets: every answer waits.
        self.assertFailsExactlyAt("v16", hold_bets(confirm=timed(1_800, 108.0, 131.0, 300.0)), *SELF_TEST["v16-slow-bets"])
        self.assertFailsExactlyAt("v16", hold_bets(confirm=timed(1_800, 9.0, 50.001, 300.0)), CONFIRM)

    def test_a_p99_over_too_few_answers_fails(self):
        # Half of what three whole rounds owe: 675.
        self.assertFalse(self.judge("v16", hold_bets(confirm=timed(675, 9.0, 31.0, 60.0))).failed)
        self.assertFailsExactlyAt("v16", hold_bets(confirm=timed(674, 9.0, 31.0, 60.0)), CONFIRM)
        self.assertFailsExactlyAt("v16", hold_bets(confirm=dict(NO_SAMPLE)), CONFIRM)

    def test_a_p99_needs_a_hundred_answers_however_few_the_run_owes(self):
        # One bet a second: 45 a round, and half of three rounds' worth is 67 — fewer than a p99 can be read from.
        def few(answers):
            def change(report, facts, metrics):
                report["settings"]["taiXiu"].update(betsPerSecond=1)
                hold_bets(sent=180, taken=180, refused={}, confirm=timed(answers, 9.0, 31.0, 60.0))(report, facts, metrics)
            return change
        self.assertFalse(self.judge("v16", few(100)).failed, "\n".join(self.judge("v16", few(100)).lines))
        self.assertFailsExactlyAt("v16", few(99), CONFIRM)

    def test_a_narrator_that_never_tells_a_new_round_fails_as_the_self_test_expects(self):
        # The self-test's mutation v16-no-1002: the bettors bet on the round their snapshot showed, and never again.
        self.assertFailsExactlyAt("v16", hold_bets(rounds=0, sent=300, taken=300, confirm=timed(300, 8.0, 31.0, 64.0),
                                                   newRoundSpread=dict(NO_SAMPLE)), *SELF_TEST["v16-no-new-round"])

    # --- the balance refreshes (cmd 310) ------------------------------------------------------------------------------
    def test_a_refresh_p99_over_a_quarter_second_fails(self):
        self.assertEqual(250, lv.REFRESH_P99_MS)
        self.assertFalse(self.judge("v16", hold_refreshes(latency=timed(1_200, 12.0, 250.0, 900.0))).failed)
        self.assertFailsExactlyAt("v16", hold_refreshes(latency=timed(1_200, 12.0, 250.001, 900.0)), REFRESH)
        # One read each through the database gate: half the house still waits when a second has gone.
        lines = self.judge("v16", hold_refreshes(latency=timed(1_200, 722.9, 2_279.9, 4_129.5))).lines
        self.assertIsNone(lv.failed_exactly(lines, [REFRESH]), "\n".join(lines))
        self.assertIn("FAIL the hold's balance refreshes (cmd 310) were all answered, within 250 ms at p99: 0 of 2998 unanswered, p99 2279.9 ms "
                      "(p50 722.9, max 4129.5) over 1200 answers (at least 450); 1080 were compared and right (at least 405) - compared is "
                      "a lobby that does not bet, with the gold of its first login: a balance read before its ask is that same number and "
                      "passes, and a bettor's is compared with nothing", lines)

    def test_a_refresh_given_up_fails_however_fast_the_others_were_answered(self):
        # One lobby waited out its patience: the label it shows is not the ledger's. The generator calls it a problem of its
        # own too — and a report that did not would still fail here.
        self.assertFailsExactlyAt("v16", hold_refreshes(answered=2_997, unanswered=1), REFRESH)
        self.assertFailsExactlyAt("v16", together(hold_refreshes(answered=2_997, unanswered=1),
                                                  lambda r, f, m: r["problems"].update({"lobby.refresh.unanswered": 1})), NO_PROBLEM, REFRESH)

    def test_a_refresh_p99_over_too_few_answers_fails(self):
        # Every lobby asks three times a round: half of what three whole rounds owe a hundred players is 450.
        self.assertFalse(self.judge("v16", hold_refreshes(latency=timed(450, 4.0, 22.0, 40.0))).failed)
        self.assertFailsExactlyAt("v16", hold_refreshes(latency=timed(449, 4.0, 22.0, 40.0)), REFRESH)
        self.assertFailsExactlyAt("v16", hold_refreshes(latency=dict(NO_SAMPLE)), REFRESH)

    def test_a_run_that_asked_no_lobby_for_its_balance_fails_it_is_not_the_clients_load(self):
        # --taixiu-refresh-money false: the bets are those of V16, the three bursts a round from every player are not.
        def not_asked(report, facts, metrics):
            report["settings"]["taiXiu"].update(refreshMoney=False)
            for phase in report["phases"]:
                phase["taiXiu"]["refresh"].update(sent=0, answered=0, unanswered=0, latency=dict(NO_SAMPLE))
        self.assertFailsExactlyAt("v16", not_asked, REFRESH)

    def test_the_refreshes_of_the_ramp_are_judged_by_nothing(self):
        def slow_ramp(report, facts, metrics):
            report["phases"][0]["taiXiu"]["refresh"].update(sent=300, answered=299, unanswered=1, latency=timed(299, 900.0, 3_000.0, 4_000.0))
        verdict = self.judge("v16", slow_ramp)
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        self.assertIn("note ramp-100: balance refreshes (cmd 310) sent 300 answered 299 unanswered 1, p50 900.0 p99 3000.0 max 4000.0 ms (299 answers); "
                      "0 were compared and right", verdict.lines)

    def test_a_host_that_never_answers_a_refresh_fails_at_the_generators_problem_and_at_the_refreshes(self):
        # The self-test's mutation v16-no-310: only the pushes a bet sets off still reach a bettor's lobby — every other
        # refresh waits out its patience. What load-self-test.sh must expect of that run: these two checks, and no other.
        def never_answered(report, facts, metrics):
            report["problems"].update({"lobby.refresh.unanswered": 1_200})
            report["phases"][1]["taiXiu"]["refresh"].update(answered=1_798, unanswered=1_200, latency=timed(1_798, 60.0, 180.0, 400.0))
        self.assertFailsExactlyAt("v16", never_answered, *SELF_TEST["v16-no-refresh-answer"])

    def test_a_refresh_that_showed_a_lobby_another_gold_than_its_own_fails(self):
        # Answered in 20 ms, every one — with a number that is not the player's: the generator's problem, and the refreshes'.
        def another(report, facts, metrics):
            report["problems"].update({"refresh.balance.changed": 1})
            report["phases"][1]["taiXiu"]["refresh"].update(kept=3 * 4 * (PLAYERS - BETTORS) - 1)
        self.assertFailsExactlyAt("v16", another, NO_PROBLEM)

    def test_a_run_that_compared_no_refresh_with_its_lobbys_gold_fails_none_wrong_is_not_what_it_saw(self):
        # 90 lobbies that do not bet, three whole rounds of the four: 405 is half of what those owe them.
        self.assertFalse(self.judge("v16", hold_refreshes(kept=405)).failed)
        self.assertFailsExactlyAt("v16", hold_refreshes(kept=404), REFRESH)
        self.assertFailsExactlyAt("v16", hold_refreshes(kept=0), REFRESH)

        def older(report, facts, metrics):
            del report["phases"][1]["taiXiu"]["refresh"]["kept"]
        self.assertFailsExactlyAt("v16", older, REFRESH)

    def test_a_run_in_which_every_player_bets_compares_no_refresh_and_fails_nothing_compared_is_not_right(self):
        # Review B2-2: with nobody idle the floor of the comparison was 0 — met by a run that compared nothing. It has the
        # least of every floor here, a hundred: a run's "right" stands on refreshes that were compared.
        self.assertEqual(100, lv.CONFIRM_SAMPLES_MIN)

        def all_bet(compared):
            def change(report, facts, metrics):
                report["settings"]["taiXiu"].update(bettors=PLAYERS, bettorEvery=1)
                report["phases"][1]["taiXiu"]["refresh"].update(kept=compared)
            return change
        self.assertFailsExactlyAt("v16", all_bet(0), REFRESH)
        self.assertFailsExactlyAt("v16", all_bet(99), REFRESH)
        self.assertFalse(self.judge("v16", all_bet(100)).failed)
        lines = self.judge("v16", all_bet(0)).lines
        self.assertTrue(any("; 0 were compared and right (at least 100) - compared is a lobby that does not bet" in line for line in lines), "\n".join(lines))

    def test_the_refreshes_check_says_in_its_own_line_what_its_comparison_cannot_see(self):
        # B2-2: "right" is not freshness. The line a reader of the verdict sees says so, passed or failed.
        for change in (lambda r, f, m: None, hold_refreshes(kept=0)):
            line = next(line for line in self.judge("v16", change).lines if REFRESH in line)
            self.assertIn("a balance read before its ask is that same number and passes, and a bettor's is compared with nothing", line)

    def test_a_balance_the_host_failed_or_gave_up_in_the_hold_fails_whatever_the_generator_saw(self):
        # The generator took a push for the answer, or the next herd's: its numbers are whole. The host's own are not.
        for outcome in ("failed", "late"):
            with self.subTest(outcome=outcome):
                def one(report, facts, metrics, outcome=outcome):
                    metrics.append(lag_line("2026-10-06T10:02:30.000Z", counts={"realtime.balance.asks|" + outcome: 1}))
                self.assertFailsExactlyAt("v16", one, HOST_ANSWERED)

    def test_a_balance_the_host_failed_in_the_ramp_is_judged_by_nothing(self):
        def before(report, facts, metrics):
            metrics.append(lag_line("2026-10-06T09:59:55.000Z", counts={"realtime.balance.asks|failed": 40}))
        self.assertFalse(self.judge("v16", before).failed)

    def test_a_balance_the_host_failed_in_the_holds_last_seconds_fails_its_line_is_stamped_after_the_hold(self):
        # Review B2-2: a line counts the five seconds BEFORE its stamp. The hold ends at 10:05:00; the line stamped at
        # 10:05:03 counts 10:04:58 to 10:05:03 — two seconds of the hold, which a look at the stamps alone left unjudged.
        for outcome in ("failed", "late"):
            with self.subTest(outcome=outcome):
                def last_seconds(report, facts, metrics, outcome=outcome):
                    metrics.append(lag_line("2026-10-06T10:05:03.000Z", counts={"realtime.balance.asks|" + outcome: 1}))
                self.assertFailsExactlyAt("v16", last_seconds, HOST_ANSWERED)

        # A line that begins at the hold's end, or after it, counts nothing of the hold.
        def after(report, facts, metrics):
            metrics.append(lag_line("2026-10-06T10:05:05.000Z", counts={"realtime.balance.asks|failed": 40}))
            metrics.append(lag_line("2026-10-06T10:05:10.000Z", counts={"realtime.balance.asks|late": 40}))
        self.assertFalse(self.judge("v16", after).failed, "\n".join(self.judge("v16", after).lines))

        # What that last line answered counts for the hold as well: the floor is met with it, and not without.
        def few_and_one_more(last):
            def change(report, facts, metrics):
                metrics.append(lag_line("2026-10-06T10:05:04.999Z"))
                for line in metrics:
                    snapshot = json.loads(line["Message"][line["Message"].find("{"):])
                    snapshot["counts"]["realtime.balance.asks|answered"] = last if line is metrics[-1] else 56
                    line["Message"] = "Realtime metrics " + json.dumps(snapshot)
            return change
        self.assertFalse(self.judge("v16", few_and_one_more(2)).failed)
        self.assertFailsExactlyAt("v16", few_and_one_more(1), HOST_ANSWERED)

    def test_lines_that_count_no_balance_answered_fail_none_failed_is_not_what_they_say(self):
        # Half of what three whole rounds owe a hundred players is 450: eight lines of 56 are two short.
        def few(count):
            def change(report, facts, metrics):
                for line in metrics:
                    snapshot = json.loads(line["Message"][line["Message"].find("{"):])
                    snapshot["counts"]["realtime.balance.asks|answered"] = count
                    line["Message"] = "Realtime metrics " + json.dumps(snapshot)
            return change

        def none(report, facts, metrics):
            for line in metrics:
                snapshot = json.loads(line["Message"][line["Message"].find("{"):])
                del snapshot["counts"]["realtime.balance.asks|answered"]
                line["Message"] = "Realtime metrics " + json.dumps(snapshot)
        self.assertFalse(self.judge("v16", few(57)).failed)
        self.assertFailsExactlyAt("v16", few(56), HOST_ANSWERED)
        self.assertFailsExactlyAt("v16", none, HOST_ANSWERED)

    def test_a_host_whose_every_balance_read_waits_fails_at_the_refreshes_alone_as_the_self_test_expects(self):
        # The self-test's mutation v16-slow-310: the reader that answers cmd 310 waits 400 ms before each read. Every
        # refresh is still answered — nothing is the generator's problem — and none within the quarter second; the bets do
        # not go through that reader.
        slow = hold_refreshes(latency=timed(1_200, 430.0, 790.0, 830.0))
        self.assertFailsExactlyAt("v16", slow, *SELF_TEST["v16-slow-refresh"])
        self.assertEqual([REFRESH], SELF_TEST["v16-slow-refresh"])

    # --- the database -----------------------------------------------------------------------------------------------
    def test_the_database_must_hold_every_bet_the_run_calls_taken_and_their_sum(self):
        def held(count=0, staked=0):
            def change(report, facts, metrics):
                facts["taiXiuAfter"]["bets"]["count"] += count
                facts["taiXiuAfter"]["bets"]["staked"] += staked
            return change
        for change in (held(count=-1, staked=-10_000), held(staked=-1), held(staked=1), held(count=1, staked=10_000)):
            self.assertFailsExactlyAt("v16", change, DATABASE)
        self.assertFailsExactlyAt("v16", lambda r, f, m: f["taiXiuAfter"].pop("bets"), DATABASE)
        self.assertFailsExactlyAt("v16", lambda r, f, m: f["taiXiuAfter"]["bets"].update(count=None), DATABASE)

    def test_the_database_may_hold_as_many_more_bets_as_were_lost_or_unanswered_and_no_more(self):
        def more(count, staked, lost=0, pending=0):
            def change(report, facts, metrics):
                report["phases"][1]["taiXiu"]["lost"] = lost
                report["phases"][2]["taiXiu"]["pendingAtEnd"] = pending
                facts["taiXiuAfter"]["bets"]["count"] += count
                facts["taiXiuAfter"]["bets"]["staked"] += staked
            return change
        # One bet lost with its socket, one unanswered when the run ended: the host may have taken either, at 1,000 to 20,000.
        for change in (more(0, 0, lost=1, pending=1), more(1, 1_000, lost=1), more(1, 20_000, pending=1), more(2, 21_000, lost=1, pending=1)):
            verdict = self.judge("v16", change)
            self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        for change in (more(3, 30_000, lost=1, pending=1), more(1, 999, lost=1), more(1, 20_001, lost=1), more(1, 0, lost=1)):
            self.assertFailsExactlyAt("v16", change, DATABASE)

    # --- the rounds' end, the reconciliation --------------------------------------------------------------------------
    def test_a_round_voided_none_settled_a_round_stuck_or_a_reconciliation_not_clean_fails(self):
        self.assertFailsExactlyAt("v16", lambda r, f, m: f["taiXiuAfter"].update(voided=1), NONE_VOIDED)
        self.assertFailsExactlyAt("v16", lambda r, f, m: f["taiXiuAfter"].update(settled=0), NONE_VOIDED)
        self.assertFailsExactlyAt("v16", lambda r, f, m: f["taiXiuAfter"].update(stuck=1), STUCK)
        for clean in (False, None):
            self.assertFailsExactlyAt("v16", lambda r, f, m, c=clean: f.update(reconciliationClean=c), RECONCILED)

    # --- the narrator -----------------------------------------------------------------------------------------------
    def test_a_close_or_a_new_round_told_later_than_half_a_second_fails(self):
        for kind, check in (("close", TOLD_CLOSE), ("open", TOLD_OPEN)):
            with self.subTest(kind=kind):
                self.assertFalse(self.judge("v16", lags(kind, 500.0)).failed)
                self.assertFailsExactlyAt("v16", lags(kind, 500.5), check)

    def test_a_narrator_held_back_fails_at_both_as_the_self_test_expects(self):
        # The self-test's mutation v16-lag: a close or a new round is told only once it is 0.55 s old — over the half
        # second, under the 0.7 s of a retell: every one is still told as frames, and no zone is late for them.
        self.assertFailsExactlyAt("v16", together(lags("close", 607.0), lags("open", 582.0)), TOLD_CLOSE, TOLD_OPEN)

    def test_a_lag_nobody_measured_or_measured_for_too_few_rounds_fails(self):
        for kind, check in (("close", TOLD_CLOSE), ("open", TOLD_OPEN)):
            with self.subTest(kind=kind):
                self.assertFailsExactlyAt("v16", lags(kind, None), check)
                # Four rounds fit in the hold: three told at least.
                self.assertFalse(self.judge("v16", lags(kind, 200.0, keep=3)).failed)
                self.assertFailsExactlyAt("v16", lags(kind, 200.0, keep=2), check)

    def test_a_lag_counted_without_its_percentile_is_no_lag_measured(self):
        # A line that says how many it told and not how late: nothing to hold to the bound, so the check fails.
        def bare(report, facts, metrics):
            for line in metrics:
                snapshot = json.loads(line["Message"][line["Message"].find("{"):])
                for timing in snapshot["timings"].values():
                    timing.update(p99=None, max=None)
                line["Message"] = "Realtime metrics " + json.dumps(snapshot)
        self.assertFailsExactlyAt("v16", bare, TOLD_CLOSE, TOLD_OPEN)

    def test_zones_a_close_or_a_new_round_came_too_late_for_fail_past_one_percent_a_round(self):
        # 100 minigame sockets, four whole rounds in the hold and so five it touches: five zones late is the bound.
        def late(zones, at="2026-10-06T10:02:30.000Z", reason="late"):
            def change(report, facts, metrics):
                metrics.append(lag_line(at, counts={"taixiu.watch.behind|" + reason: zones}))
            return change
        verdict = self.judge("v16", late(5))
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        self.assertIn("ok   the zones a close or a new round came too late for were no more than 1 % a round: 5 were sent a snapshot instead in "
                      "the hold's lines (at most 5: 100 minigame sockets, 5 rounds)", verdict.lines)
        self.assertFailsExactlyAt("v16", late(6), LATE_ZONES)
        # In several lines: their sum.
        self.assertFailsExactlyAt("v16", together(late(3), late(3, at="2026-10-06T10:03:30.000Z")), LATE_ZONES)
        # A zone behind for another reason — more told than may wait, a full work queue — is not this check's.
        for reason in ("overflow", "queue-full"):
            with self.subTest(reason=reason):
                self.assertFalse(self.judge("v16", late(600, reason=reason)).failed)
        # Nor is one outside the hold: the ramp's sockets are still logging in.
        self.assertFalse(self.judge("v16", late(600, at="2026-10-06T09:59:55.000Z")).failed)

    def test_only_the_holds_lines_count(self):
        def before_the_hold(report, facts, metrics):
            for line in metrics:
                line["Timestamp"] = line["Timestamp"].replace("T10:", "T09:")
        verdict = self.judge("v16", before_the_hold)
        self.assertTrue(any(line.startswith("FAIL " + TOLD_CLOSE) for line in verdict.lines), "\n".join(verdict.lines))
        self.assertTrue(any(line.startswith("FAIL " + TOLD_OPEN) for line in verdict.lines), "\n".join(verdict.lines))

    def test_without_the_gamehosts_lines_the_run_fails(self):
        report, facts, _ = copy.deepcopy(RUNS["v16"])
        verdict = lv.judge(report, facts, None)
        self.assertIn("FAIL the gamehost's metrics lines were given", verdict.lines)

    def test_a_bus_that_lost_a_payload_fails(self):
        def lost(report, facts, metrics):
            metrics.append(lag_line("2026-10-06T10:02:00.000Z", counts={"cluster.bus.unreadable": 1}))
        self.assertFailsExactlyAt("v16", lost, "the bus read every payload")

    # --- the box: what the machine was during the run (deploy/scripts/load-box.py) ------------------------------------------
    def judged_on(self, box, change=None):
        report, facts, metrics = copy.deepcopy(RUNS["v16"])
        if change:
            change(report, facts, metrics)
        return lv.judge(report, facts, metrics, box)

    def test_what_the_box_was_is_noted_word_for_word_and_judged_by_nothing(self):
        for box in (STOLEN_BOX, QUIET_BOX, PINNED_BOX):
            with self.subTest(notes=box["notes"][-1][:20]):
                verdict = self.judged_on(box)
                # A run on a box that was stolen from — or pinned — is still a run: the same checks, not one more, all ok.
                self.assertFalse(verdict.failed, "\n".join(verdict.lines))
                self.assertEqual("PASS V16 (v16): 19 checks", verdict.lines[-1])
                self.assertEqual(["note " + note for note in box["notes"]], verdict.lines[-1 - len(box["notes"]):-1])
        # A pinned run says so, and that it is never laid beside an unpinned one.
        pinned = [line for line in self.judged_on(PINNED_BOX).lines if line.startswith("note PINNED run:")]
        self.assertEqual(1, len(pinned))
        self.assertIn("never to be compared with an unpinned run's", pinned[0])

    def test_a_run_whose_box_nobody_recorded_says_so_and_is_judged_as_ever(self):
        for box in (None, "not a record", []):
            with self.subTest(box=box):
                verdict = self.judged_on(box)
                self.assertEqual("PASS V16 (v16): 19 checks", verdict.lines[-1])
                self.assertEqual("note the box: nothing was recorded of it for this run (no box.json): nothing says whether it was stolen from, or pinned",
                                 verdict.lines[-2])
        self.assertEqual("note the box: its record says nothing (box.json has no notes)", self.judged_on({"hold": None}).lines[-2])

    def test_a_latency_check_that_fails_on_a_stolen_box_says_so_in_its_own_line(self):
        said = "; THE BOX WAS STOLEN FROM during the hold (steal avg 2.4 %, worst window 7.0 %): this number is not comparable with another run's"

        def slow_bets(report, facts, metrics):
            report["phases"][1]["taiXiu"]["confirm"] = timed(1_798, 23.1, 167.0, 420.0)

        def slow_refreshes(report, facts, metrics):
            report["phases"][1]["taiXiu"]["refresh"]["latency"].update(p50=243.0, p99=642.0, max=900.0)

        for slow, check in ((slow_bets, CONFIRM), (slow_refreshes, REFRESH)):
            with self.subTest(check=check):
                lines = self.judged_on(STOLEN_BOX, slow).lines
                # The same check fails, alone — a stolen box fails nothing by itself, and excuses nothing ...
                self.assertIsNone(lv.failed_exactly(lines, [check]), "\n".join(lines))
                failed = [line for line in lines if line.startswith("FAIL " + check)]
                # ... and its own line says what its reader must know, without opening the notes.
                self.assertTrue(failed[0].endswith(said), failed[0])
                # On a box that was not stolen from, or that nobody recorded, the line ends as it always did.
                for box in (QUIET_BOX, None, {"hold": {"stolen": "yes", "steal": {"avg": 9, "max": 9}}, "notes": []}):
                    quiet = [line for line in self.judged_on(box, slow).lines if line.startswith("FAIL " + check)]
                    self.assertEqual(1, len(quiet))
                    self.assertNotIn("STOLEN", quiet[0])

    def test_a_latency_check_that_passes_and_every_other_check_say_nothing_of_the_box_in_their_lines(self):
        lines = self.judged_on(STOLEN_BOX).lines
        self.assertEqual([], [line for line in lines if line.startswith(("ok   ", "FAIL ")) and "STOLEN" in line])
        # A check that is no latency fails on a stolen box as on any other: its line carries no excuse.
        voided = self.judged_on(STOLEN_BOX, lambda report, facts, metrics: facts["taiXiuAfter"].update(voided=1)).lines
        failed = [line for line in voided if line.startswith("FAIL ")]
        self.assertEqual(2, len(failed), "\n".join(voided))
        self.assertTrue(failed[0].startswith("FAIL " + NONE_VOIDED), failed[0])
        self.assertNotIn("STOLEN", failed[0])

    def test_a_disruptions_verdict_notes_the_box_too_and_counts_no_check_more(self):
        report, facts, *rest = copy.deepcopy(RUNS["switch"])
        without = lv.judge(copy.deepcopy(report), copy.deepcopy(facts), copy.deepcopy(rest[0]) if rest else None)
        with_box = lv.judge(report, facts, rest[0] if rest else None, STOLEN_BOX)
        self.assertEqual(without.lines[-1], with_box.lines[-1])
        self.assertFalse(with_box.failed, "\n".join(with_box.lines))
        self.assertEqual(["note " + note for note in STOLEN_BOX["notes"]], with_box.lines[-1 - len(STOLEN_BOX["notes"]):-1])

    def test_the_command_reads_the_box_it_is_given_and_one_it_cannot_read_fails_nothing(self):
        directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, directory, ignore_errors=True)
        report, facts, metrics = copy.deepcopy(RUNS["v16"])
        paths = {name: os.path.join(directory, name) for name in ("report.json", "taixiu.json", "metrics.log", "box.json")}
        for name, content in (("report.json", report), ("taixiu.json", facts)):
            with open(paths[name], "w", encoding="utf-8") as written:
                json.dump(content, written)
        with open(paths["metrics.log"], "w", encoding="utf-8") as written:
            written.write("".join(json.dumps(line) + "\n" for line in metrics))
        script = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "deploy", "scripts", "load-verdict.py")
        run = lambda *arguments: subprocess.run([sys.executable, "-B", script, paths["report.json"], paths["taixiu.json"], *arguments],
                                                capture_output=True, text=True, encoding="utf-8")
        with open(paths["box.json"], "w", encoding="utf-8") as written:
            json.dump(STOLEN_BOX, written)
        given = run(paths["metrics.log"], paths["box.json"])
        self.assertEqual(0, given.returncode, given.stdout + given.stderr)
        self.assertIn("note " + STOLEN_BOX["notes"][-1], given.stdout.splitlines())
        # No box named, one that is not there, one that is no JSON: the verdict is the same, and says nothing was recorded.
        with open(paths["box.json"], "w", encoding="utf-8") as written:
            written.write("{ torn")
        for arguments in ((paths["metrics.log"],), (paths["metrics.log"], paths["box.json"]), (paths["metrics.log"], os.path.join(directory, "none.json"))):
            with self.subTest(arguments=len(arguments)):
                result = run(*arguments)
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertEqual("PASS V16 (v16): 19 checks", result.stdout.splitlines()[-1])
                self.assertIn("note the box: nothing was recorded of it for this run (no box.json)", result.stdout)

    # --- what it prints beside the checks -----------------------------------------------------------------------------
    def test_it_prints_the_refreshes_the_snapshots_the_chat_and_the_gamehosts_own_numbers(self):
        def busy(report, facts, metrics):
            hold = report["phases"][1]["taiXiu"]
            hold.update(resnapshots=7, snapshots=7, pendingAtEnd=0, notices=2)
            hold["chat"].update(sent=600, skipped=40, received=60_000)
            metrics.append(lag_line("2026-10-06T10:02:30.000Z", confirm=44.0, counts={"taixiu.watch.behind|slow": 7}))
        lines = self.judge("v16", busy).lines
        self.assertIn("note hold-100: balance refreshes (cmd 310) sent 2998 answered 2998 unanswered 0, p50 4.0 p99 22.0 max 40.0 ms (1200 answers); "
                      "1080 were compared and right", lines)
        self.assertIn("note hold-100: 1002 spread p99 9.0 max 14.0 ms (400), 1003 spread p99 9.0 max 14.0 ms (400); snapshots 7, of them 7 sent again "
                      "to a socket that fell behind", lines)
        # 60,000 frames over 100 minigame sockets in 300 s: two a socket a second.
        self.assertIn("note hold-100: chat lines sent 600 (skipped 40, refused 0), 1011 received 60000: 2.000 a socket a second over 100 minigame sockets", lines)
        self.assertIn("note the gamehost's own, over the hold: taixiu.bet.confirm worst p99 44.0 max 44.0 ms (9 bets); zones that fell behind and were "
                      "sent a snapshot, the whole run: 7", lines)
        self.assertIn("note bets still unanswered when the run's sockets closed: 0; refund notices: 2", lines)
        self.assertTrue(any(line.startswith('note the database after the run: {"atMs": 9, "bets": {"count": 1888, "staked": 18880000}') for line in lines), "\n".join(lines))

    def test_the_generators_collections_are_printed_phase_by_phase_and_a_caveat_past_half_a_percent(self):
        def paused(milliseconds):
            def change(report, facts, metrics):
                report["phases"][1]["generatorGc"].update(pauseMs=milliseconds, allocatedMb=33_000.0, gen2=4)
            return change
        # 1,500 ms of 300 s is the half percent: no caveat yet.
        lines = self.judge("v16", paused(1_500.0)).lines
        self.assertIn("note hold-100: the generator's own collections paused it 1500 ms (0.50 % of the phase), gen0 12 gen1 3 gen2 4, 33000 MB allocated", lines)
        self.assertIn("note ramp-100: the generator's own collections paused it 90 ms (0.90 % of the phase), gen0 12 gen1 3 gen2 0, 420 MB allocated", lines)
        self.assertEqual(["ramp-100"], [line.split()[2].rstrip(":") for line in lines if line.startswith("note CAVEAT")])
        # Past it: said of the hold — and the verdict is what its checks make it, no more.
        verdict = self.judge("v16", paused(1_501.0))
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        self.assertIn("note CAVEAT hold-100: the generator was paused by its own collector for more than 0.5 % of the phase: the latencies it timed "
                      "there carry its pauses, and its p99 may be its own", verdict.lines)
        self.assertEqual("PASS V16 (v16): 19 checks", verdict.lines[-1])

    def test_the_command_line_judges_the_runs_record_and_says_so_by_its_exit(self):
        report, facts, metrics = copy.deepcopy(RUNS["v16"])
        directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, directory, ignore_errors=True)
        paths = [os.path.join(directory, name) for name in ("report.json", "taixiu.json", "metrics.log")]

        def judged(report, facts):
            for path, content in zip(paths, (json.dumps(report), json.dumps(facts), "\n".join(json.dumps(line) for line in metrics) + "\n")):
                pathlib.Path(path).write_text(content, encoding="utf-8", newline="\n")
            return subprocess.run([sys.executable, "-B", str(SCRIPT), *paths], capture_output=True, text=True, encoding="utf-8")
        passed = judged(report, facts)
        self.assertEqual((0, "PASS V16 (v16): 19 checks"), (passed.returncode, passed.stdout.strip().splitlines()[-1]), passed.stdout + passed.stderr)
        facts["taiXiuAfter"]["voided"] = 1
        failed = judged(report, facts)
        self.assertEqual((1, "FAIL V16 (v16): 19 checks"), (failed.returncode, failed.stdout.strip().splitlines()[-1]), failed.stdout + failed.stderr)
        # Its summary line is no failing check to the self-test.
        self.assertIsNone(lv.failed_exactly(failed.stdout.splitlines(), [NONE_VOIDED]))
        # No record at all: nothing to judge, and that is a FAIL.
        os.remove(paths[1])
        missing = subprocess.run([sys.executable, "-B", str(SCRIPT), *paths], capture_output=True, text=True, encoding="utf-8")
        self.assertEqual(1, missing.returncode, missing.stdout + missing.stderr)
        self.assertIn("FAIL the run left no record to judge", missing.stdout)


# What deploy/scripts/load-self-test.sh expects of each mutation's run (its --list): exactly these checks fail. Held here,
# where the tests above model such a run and hold it to them, and held to the script by tools/test_load_self_test.py: a
# check that begins to fail under a mutation's run changes this table — and the script with it, or neither changes.
SELF_TEST = {
    "v9-no-drain": ["every socket ended with 1012"],
    "v10-head-tags": ["the gamehost's container stayed the same throughout", "not one socket ended or failed"],
    "v11-no-stream-close-delay": ["not one socket ended or failed"],
    "v8-no-gate": ["the gamehost's database connections stayed within its gate"],
    "v8-no-spread": ["the attempts at the door were spread"],
    "bus-no-resync": ["the lobbies resynced after each"],
    "v6-void-no-hand-over": [NONE_VOIDED, SWITCH_SETTLED],
    "v6-guard-open-round-handed-over": [TAKEN_ONCE_CLOSED],
    "v7-open-round-left": [ENDED_BEFORE_EXIT, NONE_LIVE_AT_EXIT],
    "v7-early-settlement": [SETTLED_AFTER_REVEAL],
    "v5-recover-no-refund": [E7, STUCK, RECONCILED],
    "v16-closed-round-view": [TAKEN, CLOSED_CAP],
    "v16-no-new-round": [ROUNDS_SEEN, TAKEN, CONFIRM],
    "v16-slow-bets": [CONFIRM],
    "v16-slow-refresh": [REFRESH],
    "v16-no-refresh-answer": [NO_PROBLEM, REFRESH],
    "v16-narrator-held-back": [TOLD_CLOSE, TOLD_OPEN],
}


class FailedExactlyTests(unittest.TestCase):
    """load-self-test.sh's rule: a mutation fails its own checks, and no other (review P4.6 round 2)."""
    LINES = ["ok   the switch ran and succeeded (disruption.log)", "FAIL every socket ended with 1012, the drain's: {'none': 500}",
             "ok   all 500 sockets came back (500)", "FAIL V9 (switch): 12 checks"]

    def test_exactly_the_expected_checks_pass_the_summary_aside(self):
        self.assertIsNone(lv.failed_exactly(self.LINES, ["every socket ended with 1012"]))

    def test_no_check_of_a_run_begins_as_another_check_of_that_run_does(self):
        # An expected check is the START of one FAIL line: a check whose words — up to the colon, where what the run showed
        # begins — also begin another check would be counted at both, and "exactly these" could not be said of either.
        for name, (report, facts, *rest) in RUNS.items():
            verdict = lv.judge(copy.deepcopy(report), copy.deepcopy(facts), copy.deepcopy(rest[0]) if rest else None)
            checks = [line[5:] for line in verdict.lines if line.startswith(("ok   ", "FAIL "))]
            for index, check in enumerate(checks):
                begins = check.split(":")[0]
                with self.subTest(run=name, check=begins):
                    self.assertEqual([], [other for place, other in enumerate(checks) if place != index and other.startswith(begins)])

    def test_the_summary_of_a_run_under_both_its_names_is_no_failing_check(self):
        # A kill or a switch that bets on Tài Xỉu: "V13+V5", "V9+V6".
        lines = ["ok   the kill ran and succeeded (disruption.log)", "FAIL no round is stuck past its schedule: 1", "FAIL V13+V5 (kill): 17 checks"]
        self.assertIsNone(lv.failed_exactly(lines, ["no round is stuck past its schedule"]))

    def test_an_expected_check_that_did_not_fail_is_reported(self):
        self.assertIn("did not (once) at ['the attempts at the door were spread']",
                      lv.failed_exactly(self.LINES, ["every socket ended with 1012", "the attempts at the door were spread"]))

    def test_another_check_that_failed_too_is_reported(self):
        lines = self.LINES + ["FAIL all 500 sockets came back (0)"]
        self.assertIn("also failed at ['all 500 sockets came back (0)']", lv.failed_exactly(lines, ["every socket ended with 1012"]))

    def test_the_command_line_says_so_by_its_exit(self):
        with tempfile.NamedTemporaryFile("w", suffix=".txt", delete=False, encoding="utf-8") as verdict:
            verdict.write("\n".join(self.LINES) + "\n")
        self.addCleanup(os.remove, verdict.name)
        script = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "deploy", "scripts", "load-verdict.py")
        run = lambda *checks: subprocess.run([sys.executable, "-B", script, "--failed-exactly", verdict.name, *checks], capture_output=True, text=True)
        self.assertEqual(0, run("every socket ended with 1012").returncode)
        self.assertEqual(1, run("the attempts at the door were spread").returncode)


if __name__ == "__main__":
    unittest.main()
