"""Tests of deploy/scripts/load-verdict.py's checks of the card tables (docs/THIET-KE-P6.md §5.18, step P6.8): M5, GW-M2
and M4 of a run on a stack staged with the tables, and V25 and V21 of a run that seated players at them (load.sh
--tienlen-players) — each passes a run that meets it and fails one that does not. The runs are test_load_verdict's V16 run
and good switch, with the tables' numbers added."""
import copy
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import unittest

import test_load_verdict as base

lv = base.lv
PLAYERS = base.PLAYERS
# 80 of the 100 players seated, every 10th of them also a bettor (8), 10 at tables of four: about 37 tables.
SEATED, SEATED_BETTORS, AT_FOUR = 80, 8, 10
TABLES = (SEATED - AT_FOUR) // 2 + AT_FOUR // 4
# The hold lasts 300 s: 37 tables owe a round each every 120 s — 92; they played 120, the ramp 10 and the wind-down 30.
HOLD_ROUNDS, RAMP_ROUNDS, WIND_DOWN_ROUNDS = 120, 10, 30
SEEN = HOLD_ROUNDS + RAMP_ROUNDS + WIND_DOWN_ROUNDS
BLUE, GREEN = "s-gamehost-blue-1", "s-gamehost-green-1"


def table_numbers(rounds, moves=0, **more):
    """A phase's numbers of the tables, as TienLenLoad reports them: every move answered in 12 ms at p99."""
    numbers = {"joined": 0, "rounds": rounds, "moves": moves, "stoodUp": 0, "left": 0, "startsRefused": 0, "alone": 0, "missed": {},
               "move": base.timed(moves, 0.8, 12.0, 30.0) if moves else dict(base.NO_SAMPLE),
               "finish": dict(base.NO_SAMPLE), "deal": base.timed(rounds, 2.0, 9.0, 11.0) if rounds else dict(base.NO_SAMPLE)}
    numbers.update(more)
    return numbers


def seat(report, bettors=SEATED_BETTORS):
    """The run seats SEATED players; its phases carry their numbers."""
    report["settings"]["tables"] = {"players": SEATED, "bettors": bettors, "atFour": AT_FOUR, "stake": 100, "thinkLeastMs": 300.0, "thinkMostMs": 1500.0}
    ramp, hold, shutdown = report["phases"]
    ramp["tables"] = table_numbers(RAMP_ROUNDS, 260, joined=SEATED)
    hold["tables"] = table_numbers(HOLD_ROUNDS, 3_100)
    shutdown["tables"] = table_numbers(WIND_DOWN_ROUNDS, 700, left=SEATED)


def database(**more):
    """load-tables.sh after: every round of the run settled, nothing left open."""
    after = {"rounds": {"playing": 0, "settled": SEEN, "voided": 0, "quarantined": 0}, "voidReasons": {}, "machineTurns": 0,
             "openTables": 0, "openSeats": 0, "stacks": 0, "switch": None, "atMs": 9}
    after.update(more)
    return after


def connections(*peaks):
    """The samples of each colour's database connections (load.sh's sampler): the colours named, rising to their peaks."""
    return [{name: peak // 2 for name, peak in peaks}, {name: peak for name, peak in peaks}]


def tables_v16():
    """V16 with 80 of its players seated, 8 of whom bet: of the lobbies that bet nowhere (100 - 10 - 72 = 18), each cmd 310
    showed its own gold."""
    report, facts, metrics = copy.deepcopy(base.RUNS["v16"])
    seat(report)
    report["phases"][1]["taiXiu"]["refresh"]["kept"] = 3 * 4 * (PLAYERS - base.BETTORS - (SEATED - SEATED_BETTORS))
    facts["tables"] = {"after": database(), "connections": connections((BLUE, 31)), "reconciliationClean": True, "reconciliation": base.CLEAN}
    return report, facts, metrics


def v16_baseline():
    """The same V16 run on a stack without the tables: its bets confirmed at 31 ms at p99, as the run with them."""
    report, facts, _ = copy.deepcopy(base.RUNS["v16"])
    return "20261011T090000Z", report, facts


def tables_switch():
    """The good switch (V9) with 80 players seated: the herd of 100 lobby LogIns timed in the hold — 180 ms at p99 —, the
    new colour's lines with a standing read a lobby and a seat, the tables' switch from slot 1 to slot 2 in the database."""
    report, facts = copy.deepcopy(base.GOOD["switch"])
    for name, start, end in (("ramp-%d" % PLAYERS, "2026-10-06T09:59:50Z", "2026-10-06T10:00:00Z"),):
        report["phases"][0].update(name=name, startedAt=start, endedAt=end)
    seat(report, bettors=0)
    hold = report["phases"][1]
    hold.update(lobbyLogIn=base.timed(PLAYERS, 40.0, 180.0, 250.0), lobbyWithRoom=12)
    hold["tables"]["stoodUp"] = 30
    facts["tables"] = {"after": database(switch={"atMs": 7, "from": 1, "to": 2, "inProgress": {"playing": 0, "settled": 31, "voided": 0, "quarantined": 0},
                                                 "seatsAfter": {"from": 0, "to": 75}, "roundsAfter": {"from": 0, "to": 90}}),
                       "connections": connections((BLUE, 30), (GREEN, 35)), "reconciliationClean": True, "reconciliation": base.CLEAN}
    standing = dict(base.BUS_AT_REST, **{"cluster.bus.connections": 1, "realtime.standing.reads|read": PLAYERS + SEATED, "realtime.standing.reads|unread": 0})
    metrics = [base.metrics_line(BLUE, "2026-10-06T10:00:30.000Z", counts=dict(base.BUS_AT_REST)),
               base.metrics_line(GREEN, "2026-10-06T10:01:15.000Z", counts=standing)]
    return report, facts, metrics


def switch_baseline():
    """The same switch on a stack without the tables: the herd's lobby LogIns at 120 ms at p99."""
    report, facts = copy.deepcopy(base.GOOD["switch"])
    report["phases"][1]["lobbyLogIn"] = base.timed(PLAYERS, 30.0, 120.0, 200.0)
    return "20261011T080000Z", report, facts


RUNS = {"v16": (tables_v16, v16_baseline), "switch": (tables_switch, switch_baseline)}
M5 = "M5: each game host's database connections stayed within"
GW_M2_READ = "GW-M2: every lobby LogIn of the herd read its standing"
GW_M2_TIMED = "GW-M2: the herd's lobby LogIns were timed in the hold"
GW_M2 = "GW-M2: the herd's lobby LogIn p99"
M4_BOTH = "M4: seated players bet on Tai Xiu too"
M4 = "M4: the hold's bet confirmation p99"
ROUNDS = "V25: the seats played whole rounds in the hold"
MOVES = "V25: the hold's moves were answered with their 251"
TROUBLES = "V25: no move refused, no table socket lost"
MISSED = "V25: every tile in the hold gave its seat and no seat was stood up"
WIND_DOWN = "V25: every round being played at the end was played out in the wind-down"
SETTLED = "V25: every round the seated players were dealt in was settled"
ROUND_FOR_ROUND = "V25: the database settled the rounds the run saw end"
MACHINE = "V25: the machine played no turn for a seat"
NOTHING_LEFT = "V25: at the end nothing was left"
RECONCILED = "V25: the ledger and the rounds, the tables' among them, reconciled clean"
PLAYED_OUT = "V21: the rounds in progress at the switch played out on slot 1"
NEW_SLOT = "V21: from a few seconds after the switch every new seat and round was slot 2's"


class TablesVerdictTests(base.VerdictCase):
    def judge(self, kind, change=None, baseline=True):
        build, compared = RUNS[kind]
        report, facts, metrics = build()
        before = compared() if baseline else None
        if change:
            change(report, facts, metrics, before)
        return lv.judge(report, facts, metrics, None, before)

    def assertFailsExactlyAt(self, kind, change, *checks, baseline=True):
        lines = self.judge(kind, change, baseline).lines
        self.assertIsNone(lv.failed_exactly(lines, list(checks)), "\n".join(lines))

    def test_a_run_with_seated_players_passes_under_its_names(self):
        for kind, name in (("v16", "PASS V16+V25 (v16)"), ("switch", "PASS V9+V21 (switch)")):
            with self.subTest(kind=kind):
                verdict = self.judge(kind)
                self.assertFalse(verdict.failed, "\n".join(verdict.lines))
                self.assertTrue(verdict.lines[-1].startswith(name), verdict.lines[-1])

    def test_m5_a_colour_past_its_pool_and_two_or_never_sampled_fails(self):
        def past(report, facts, metrics, before):
            # One past the design's 40 + 2 (§5.18), written here: a bound read from the verdict would move with it.
            facts["tables"]["connections"].append({GREEN: 43})
        self.assertFailsExactlyAt("switch", past, M5)

        def never(report, facts, metrics, before):
            facts["tables"]["connections"] = []
        self.assertFailsExactlyAt("v16", never, M5)

    def test_gw_m2_a_lobby_login_answered_without_its_standing_or_a_herd_that_read_too_little_fails(self):
        def unread(report, facts, metrics, before):
            metrics.append(base.metrics_line(BLUE, "2026-10-06T10:00:55.000Z", counts=dict(base.BUS_AT_REST, **{"realtime.standing.reads|unread": 1})))
        self.assertFailsExactlyAt("switch", unread, GW_M2_READ)

        def too_few(report, facts, metrics, before):
            metrics[1]["Message"] = metrics[1]["Message"].replace('"realtime.standing.reads|read": %d' % (PLAYERS + SEATED),
                                                                  '"realtime.standing.reads|read": %d' % (PLAYERS - 1))
        self.assertFailsExactlyAt("switch", too_few, GW_M2_READ)

    def test_gw_m2_the_herds_p99_is_held_to_twice_the_same_herds_without_the_tables(self):
        def slower(report, facts, metrics, before):
            report["phases"][1]["lobbyLogIn"]["p99"] = 2 * 120.0 + 1
        self.assertFailsExactlyAt("switch", slower, GW_M2)

        def untimed(report, facts, metrics, before):
            report["phases"][1]["lobbyLogIn"] = dict(base.NO_SAMPLE)
        self.assertFailsExactlyAt("switch", untimed, GW_M2_TIMED, GW_M2)

    def test_a_comparison_without_a_baseline_or_against_a_run_that_is_not_its_own_without_the_tables_fails(self):
        self.assertFailsExactlyAt("switch", None, GW_M2, baseline=False)
        self.assertFailsExactlyAt("v16", None, M4, baseline=False)

        def with_tables(report, facts, metrics, before):
            before[2]["tables"] = {"after": None}
        self.assertFailsExactlyAt("switch", with_tables, GW_M2)
        verdict = self.judge("switch", with_tables)
        self.assertIn("the baseline is no such run: its stack had the tables", "\n".join(verdict.lines))

        def other_steps(report, facts, metrics, before):
            before[1]["settings"]["steps"] = [PLAYERS // 2]
        self.assertFailsExactlyAt("v16", other_steps, M4)

    def test_m4_confirmations_slower_than_a_fifth_more_or_no_seated_bettor_fail(self):
        def slower(report, facts, metrics, before):
            report["phases"][1]["taiXiu"]["confirm"]["p99"] = 1.2 * 31.0 + 1
        self.assertFailsExactlyAt("v16", slower, M4)

        def apart(report, facts, metrics, before):
            report["settings"]["tables"]["bettors"] = 0
        self.assertFailsExactlyAt("v16", apart, M4_BOTH)

    def test_v25_too_few_rounds_or_slow_moves_fail(self):
        def few(report, facts, metrics, before):
            report["phases"][1]["tables"]["rounds"] = TABLES * 300 // lv.TABLE_ROUND_SECONDS - 1
            facts["tables"]["after"]["rounds"]["settled"] = SEEN - HOLD_ROUNDS + report["phases"][1]["tables"]["rounds"]
        self.assertFailsExactlyAt("v16", few, ROUNDS)

        def slow(report, facts, metrics, before):
            report["phases"][1]["tables"]["move"]["p99"] = 51.0  # §5.18: under 50 ms
        self.assertFailsExactlyAt("v16", slow, MOVES)

    def test_v25_a_table_problem_fails_in_any_phase_the_wind_down_included(self):
        def in_the_wind_down(report, facts, metrics, before):
            report["phases"][2]["events"]["table.move.refused"] = 1
        self.assertFailsExactlyAt("v16", in_the_wind_down, TROUBLES)

        def missed(report, facts, metrics, before):
            report["phases"][1]["tables"]["missed"] = {"join:refused:busy": 1}
        self.assertFailsExactlyAt("v16", missed, MISSED)

        def late(report, facts, metrics, before):
            report["phases"][2]["tables"]["missed"] = {lv.LATE_WIND_DOWN: 1}
        self.assertFailsExactlyAt("v16", late, WIND_DOWN)

    def test_v25_seats_the_ramps_herd_of_joins_left_busy_are_printed_and_judged_by_nothing(self):
        # As the ramp's latencies: the seat taps again, as a player does; a seat that never sat shows in the rounds.
        def ramp(report, facts, metrics, before):
            report["phases"][0]["tables"]["missed"] = {"join:refused:busy": 100}
        verdict = self.judge("v16", ramp)
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))
        self.assertIn("(the ramp's, judged by nothing: {'join:refused:busy': 100})", "\n".join(verdict.lines))

    def test_v25_the_database_must_hold_every_round_settled_round_for_round_and_nothing_left(self):
        def voided(report, facts, metrics, before):
            facts["tables"]["after"]["rounds"].update(settled=SEEN - 1, voided=1)
            facts["tables"]["after"]["voidReasons"] = {"3": 1}
        self.assertFailsExactlyAt("v16", voided, SETTLED, ROUND_FOR_ROUND)

        def one_more(report, facts, metrics, before):
            facts["tables"]["after"]["rounds"]["settled"] = SEEN + 1
        self.assertFailsExactlyAt("v16", one_more, ROUND_FOR_ROUND)

        def machine(report, facts, metrics, before):
            facts["tables"]["after"]["machineTurns"] = 2
        self.assertFailsExactlyAt("v16", machine, MACHINE)

        for left in ("openTables", "openSeats", "stacks"):
            def change(report, facts, metrics, before, left=left):
                facts["tables"]["after"][left] = 1
            with self.subTest(left=left):
                self.assertFailsExactlyAt("v16", change, NOTHING_LEFT)

    def test_v25_unread_tables_or_a_record_without_them_fail(self):
        def unread(report, facts, metrics, before):
            facts["tables"]["after"] = None
        self.assertFailsExactlyAt("v16", unread, SETTLED, ROUND_FOR_ROUND, MACHINE, NOTHING_LEFT)

        def no_tables(report, facts, metrics, before):
            del facts["tables"]
        self.assertFailsExactlyAt("v16", no_tables, "the record carries the tables' facts")

    def test_v25_a_switch_without_bets_is_held_to_the_tables_own_reconciliation(self):
        def dirty(report, facts, metrics, before):
            facts["tables"]["reconciliationClean"] = False
        self.assertFailsExactlyAt("switch", dirty, RECONCILED)

    def test_v21_a_round_in_progress_voided_by_the_switch_fails(self):
        def voided(report, facts, metrics, before):
            after = facts["tables"]["after"]
            after["switch"]["inProgress"].update(settled=30, voided=1)
            after["rounds"].update(settled=SEEN - 1, voided=1)
            after["voidReasons"] = {"2": 1}
        self.assertFailsExactlyAt("switch", voided, PLAYED_OUT, SETTLED, ROUND_FOR_ROUND)

        def none(report, facts, metrics, before):
            facts["tables"]["after"]["switch"]["inProgress"]["settled"] = 0
        self.assertFailsExactlyAt("switch", none, PLAYED_OUT)

    def test_v21_a_seat_or_a_round_on_the_old_slot_after_the_switch_fails(self):
        for what in ("seatsAfter", "roundsAfter"):
            def change(report, facts, metrics, before, what=what):
                facts["tables"]["after"]["switch"][what]["from"] = 1
            with self.subTest(what=what):
                self.assertFailsExactlyAt("switch", change, NEW_SLOT)

        def unrecorded(report, facts, metrics, before):
            facts["tables"]["after"]["switch"] = None
        self.assertFailsExactlyAt("switch", unrecorded, "V21: the database holds the tables' colour switch of the run")

    def test_a_switch_stands_seats_up_and_turns_some_away_but_never_leaves_a_round_unplayed(self):
        def turned_away(report, facts, metrics, before):
            report["phases"][1]["tables"]["missed"] = {"join:words": 3, "connect:http-502": 1}
        self.assertFalse(self.judge("switch", turned_away).failed)

        def late(report, facts, metrics, before):
            report["phases"][2]["tables"]["missed"] = {lv.LATE_WIND_DOWN: 1}
        self.assertFailsExactlyAt("switch", late, WIND_DOWN)

    def test_a_lobby_at_a_table_is_not_held_to_its_first_gold(self):
        # The V16 run's kept count is the 18 lobbies that bet nowhere: held to the 82 that do not bet, it would fail.
        verdict = self.judge("v16")
        self.assertFalse(verdict.failed, "\n".join(verdict.lines))

    def test_the_command_line_reads_the_baseline_from_its_run_directory(self):
        work = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(lambda: __import__("shutil").rmtree(work, ignore_errors=True))
        report, facts, metrics = tables_switch()
        stamp, base_report, base_facts = switch_baseline()
        (work / stamp).mkdir()
        for path, content in ((work / stamp / "report.json", base_report), (work / stamp / "disruption.json", base_facts),
                              (work / "report.json", report), (work / "disruption.json", facts)):
            path.write_text(json.dumps(content), encoding="utf-8")
        (work / "metrics.log").write_text("".join(json.dumps(line) + "\n" for line in metrics), encoding="utf-8")
        paths = [str(work / name) for name in ("report.json", "disruption.json", "metrics.log")]
        run = lambda *baseline: subprocess.run([sys.executable, "-B", str(base.SCRIPT), *baseline, *paths], capture_output=True, text=True, encoding="utf-8")
        passed = run("--baseline", str(work / stamp))
        self.assertEqual(0, passed.returncode, passed.stdout + passed.stderr)
        self.assertIn("(run %s)" % stamp, passed.stdout)
        self.assertEqual(1, run().returncode)


if __name__ == "__main__":
    unittest.main()
