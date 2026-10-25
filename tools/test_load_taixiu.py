"""Tests of deploy/scripts/load-taixiu.sh: what a load run reads of Tài Xỉu from the staging database (docs/THIET-KE-P5.md
§7: V5, V6, V7, V16) — the game at one instant, the wait for a phase, the watch on the lease, the game once the run has
ended, the reconciliation, and the record of them. The database and the worker are a stand-in (tools/staging_stand_in.py):
these tests hold the script to its route, its patience and what it makes of each answer. Its SQL was run on a real
PostgreSQL 18 holding V006's tables when it was written (the commit that added it says how)."""
import json
import os
import pathlib
import shutil
import subprocess
import tempfile
import time
import unittest

import staging_stand_in
from hermetic import argv, reached, refusing

SCRIPT = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "load-taixiu.sh"
PROJECT = "stand-in"
# The usernames of the load generator's players (Seeder.cs).
SEEDED = "^lg[a-z0-9]{3}[0-9]{7}$"
ROUND = ('{"round" : {"id" : 41, "sid" : 41, "status" : %d, "betMs" : 50000, "payMs" : 15000, "opensAtMs" : 1000, "closesAtMs" : 51000}, '
         '"watched" : null, "leaseEpoch" : 7, "atMs" : %d}')


def moment(status=1, at=20000):
    """A row of the moment's statement: the live round's id, the lease's epoch, the JSON."""
    return "41|7|" + ROUND % (status, at)


@unittest.skipUnless(shutil.which("bash"), "a bash script")
class LoadTaiXiuTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.stand_in = os.path.join(self.tmp, "stand-in")
        # Whatever else the script might reach in CI on the VPS: refused, and noted.
        self.reached = os.path.join(self.tmp, "reached")
        refusing(self.stand_in, "ssh", "curl")

    def run_script(self, *arguments, answers=None, reconcile=None):
        staging_stand_in.install(self.stand_in, {"containers": {}, "answers": answers or {}, "reconcile": reconcile or {"exit": 2, "line": ""}})
        environment = dict(os.environ, PATH=self.stand_in + os.pathsep + os.environ["PATH"], REACHED=self.reached)
        result = subprocess.run(argv("bash", str(SCRIPT), *arguments), capture_output=True, text=True, encoding="utf-8", env=environment)
        self.assertEqual("", staging_stand_in.unexpected(self.stand_in), result.stderr)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def statements(self, containing):
        """The statements sent through psql that contain a text, each as the stand-in noted it (on one line)."""
        return [call for call in staging_stand_in.calls(self.stand_in) if containing in call]

    # --- now ----------------------------------------------------------------------------------------------------
    def test_now_tells_the_live_round_the_lease_and_the_clock_by_the_route_load_sh_takes(self):
        result = self.run_script("now", PROJECT, answers={"now": [moment()]})
        self.assertEqual(0, result.returncode, result.stderr)
        seen, round_id, epoch, waited, facts = result.stdout.strip().split(" ", 4)
        self.assertEqual(("seen", "41", "7", "0"), (seen, round_id, epoch, waited))
        self.assertEqual(41, json.loads(facts)["round"]["id"])
        # The database's own container, as the owner, over its local socket: no password anywhere.
        call = staging_stand_in.calls(self.stand_in)[0]
        self.assertTrue(call.startswith("exec stand-in-postgres-1 psql -U platform_owner -d platform -At -v ON_ERROR_STOP=1 -c SELECT"), call)
        self.assertNotIn("assword", " ".join(staging_stand_in.calls(self.stand_in)))
        # Tài Xỉu's row alone, whatever the phase.
        self.assertIn("WHERE l.game_id = 100 AND (true)", call)

    def test_now_with_no_live_round_is_seen_with_round_0(self):
        row = '0|7|{"round" : null, "watched" : null, "leaseEpoch" : 7, "atMs" : 20000}'
        result = self.run_script("now", PROJECT, answers={"now": [row]})
        self.assertEqual("seen 0 7 0 " + row.split("|", 2)[2], result.stdout.strip())

    def test_now_reports_the_status_of_a_round_it_is_given_live_or_not(self):
        self.run_script("now", PROJECT, "41", answers={"now": [moment()]})
        self.assertEqual(1, len(self.statements("FROM game.round AS w WHERE w.id = 41)")))

    def test_now_with_a_database_that_does_not_answer_says_so(self):
        result = self.run_script("now", PROJECT, answers={"now": ["!"]})
        self.assertEqual(1, result.returncode)
        self.assertEqual("unseen 0 0 0 the database did not answer", result.stdout.strip())

    # --- wait ---------------------------------------------------------------------------------------------------
    def test_wait_looks_until_the_round_is_in_its_phase(self):
        result = self.run_script("wait", PROJECT, "betting", answers={"length": ["65000"], "betting": ["", "", moment()]})
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue(result.stdout.startswith("seen 41 7 "), result.stdout)
        looks = self.statements("r.opens_at + interval")
        self.assertEqual(3, len(looks))
        # Open, 5 s after it opened at the earliest, 15 s before it closes at the latest — on the database's clock.
        self.assertIn("r.status = 1 AND clock_timestamp() >= r.opens_at + interval '5 seconds'", looks[0])
        self.assertIn("clock_timestamp() <= r.closes_at - interval '15 seconds'", looks[0])

    def test_wait_for_paying_wants_a_closed_round_and_closing_the_last_moments_before_the_close(self):
        self.run_script("wait", PROJECT, "paying", answers={"length": ["65000"], "paying": [moment(status=2)]})
        self.assertEqual(1, len(self.statements("AND (r.status = 2)")))
        self.run_script("wait", PROJECT, "closing", answers={"length": ["65000"], "closing": [moment()]})
        look = self.statements("milliseconds'")[0]
        self.assertIn("r.status = 1 AND clock_timestamp() >= r.closes_at - interval '800 milliseconds'", look)
        self.assertIn("clock_timestamp() <= r.closes_at - interval '300 milliseconds'", look)

    def test_wait_for_the_guard_wants_the_seconds_in_which_a_draining_driver_closes_its_round_itself(self):
        result = self.run_script("wait", PROJECT, "guard", answers={"length": ["65000"], "closing": ["", moment()]})
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue(result.stdout.startswith("seen 41 7 "), result.stdout)
        looks = self.statements("milliseconds'")
        self.assertEqual(2, len(looks))
        # Open, 4 s before its close at the earliest and 2 s at the latest — on the database's clock.
        self.assertIn("r.status = 1 AND clock_timestamp() >= r.closes_at - interval '4000 milliseconds'", looks[0])
        self.assertIn("clock_timestamp() <= r.closes_at - interval '2000 milliseconds'", looks[0])

    def test_wait_gives_up_after_two_rounds_and_says_why(self):
        # Rounds of 2 s: two of them, then no more. The script counts whole seconds (bash's SECONDS): four of its seconds
        # are more than three real ones — and on a busy machine, more than four: a single look has taken 18 s with every
        # core busy. How many looks fit in the wait is the machine's speed, not the script's: the next test counts them.
        started = time.monotonic()
        result = self.run_script("wait", PROJECT, "paying", answers={"length": ["2000"], "paying": [""]})
        self.assertEqual(1, result.returncode)
        self.assertRegex(result.stdout.strip(), r"^unseen 0 0 ([4-9]|[1-9][0-9]+) no round was seen in its paying phase within 2 rounds \(4 s\)$")
        self.assertGreaterEqual(time.monotonic() - started, 3.0)
        self.assertGreaterEqual(len(self.statements("AND (r.status = 2)")), 1)

    def test_wait_looks_again_and_again_while_no_round_is_in_its_phase(self):
        # Three looks find nothing; the fourth finds the round. Rounds of 65 s: no clock of the machine's decides the count.
        result = self.run_script("wait", PROJECT, "paying", answers={"length": ["65000"], "paying": ["", "", "", moment(status=2)]})
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue(result.stdout.startswith("seen 41 7 "), result.stdout)
        self.assertEqual(4, len(self.statements("AND (r.status = 2)")))

    def test_wait_goes_on_through_a_database_that_fails_for_a_moment(self):
        result = self.run_script("wait", PROJECT, "paying", answers={"length": ["65000"], "paying": ["!", "!", moment(status=2)]})
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue(result.stdout.startswith("seen 41 7 "), result.stdout)

    def test_wait_without_a_round_in_the_database_does_not_wait(self):
        result = self.run_script("wait", PROJECT, "betting", answers={"length": [""]})
        self.assertEqual(1, result.returncode)
        self.assertEqual("unseen 0 0 0 the database holds no round of the game", result.stdout.strip())

    # --- lease --------------------------------------------------------------------------------------------------
    def test_lease_tells_when_the_epoch_moved_and_how_the_round_stood_before(self):
        looks = ["7|1|1000", "7|1|2000", "7|2|3000", "8|2|4000", "9|3|5000"]
        result = self.run_script("lease", PROJECT, "7", "41", "30", answers={"lease": looks})
        self.assertEqual({"before": 7, "after": 8, "firstChangedMs": 4000, "lastUnchangedOpenMs": 2000, "lastUnchangedClosedMs": 3000},
                         json.loads(result.stdout))
        self.assertEqual(4, len(self.statements("SELECT l.epoch, coalesce(")))
        self.assertIn("FROM game.round AS r WHERE r.id = 41)", self.statements("SELECT l.epoch, coalesce(")[0])

    def test_lease_that_never_moves_says_so_when_its_time_is_up(self):
        # Three of the script's whole seconds (bash's SECONDS): more than two real ones, and so more than the two looks.
        result = self.run_script("lease", PROJECT, "7", "41", "3", answers={"lease": ["!", "7|1|1000"]})
        self.assertEqual({"before": 7, "after": None, "firstChangedMs": None, "lastUnchangedOpenMs": 1000, "lastUnchangedClosedMs": None},
                         json.loads(result.stdout))

    # --- after --------------------------------------------------------------------------------------------------
    def test_after_asks_for_the_round_the_rounds_since_the_start_and_the_stuck_ones(self):
        answer = '{"round" : null, "settled" : 4, "voided" : 0, "openedAfter" : 2, "stuck" : 0, "leaseEpoch" : 8, "atMs" : 9}'
        result = self.run_script("after", PROJECT, "41", "1700000000000", "1700000090000", answers={"after": [answer]})
        self.assertEqual(answer, result.stdout.strip())
        statement = self.statements("'stuck'")[0]
        self.assertIn("FROM game.round AS r WHERE r.id = 41)", statement)
        self.assertIn("r.status = 3 AND r.settled_at >= to_timestamp(1700000000000 / 1000.0)", statement)
        self.assertIn("r.status = 4 AND r.voided_at >= to_timestamp(1700000000000 / 1000.0)", statement)
        self.assertIn("r.opens_at > to_timestamp(1700000090000 / 1000.0)", statement)
        # Each live status against its own schedule, 15 s past it.
        self.assertIn("(r.status = 1 AND clock_timestamp() > r.closes_at + interval '15 seconds')", statement)
        self.assertIn("(r.status = 2 AND clock_timestamp() > r.closed_at + r.pay_ms * interval '1 millisecond' + interval '15 seconds')", statement)
        self.assertIn("(r.status = 5 AND clock_timestamp() > r.closed_at + interval '15 seconds')", statement)

    def test_after_counts_the_bets_of_the_seeded_players_since_the_start_and_tells_the_rounds_length(self):
        answer = '{"round" : null, "stuck" : 0, "roundMs" : 65000, "bets" : {"count" : 12, "staked" : 96000}}'
        result = self.run_script("after", PROJECT, "0", "1700000000000", "1700000090000", answers={"after": [answer]})
        self.assertEqual(answer, result.stdout.strip())
        statement = " ".join(self.statements("'stuck'")[0].split())
        # The game's bets, placed since the run started, by the generator's players alone.
        self.assertIn("'bets', (SELECT json_build_object('count', count(*), 'staked', coalesce(sum(b.amount), 0)::bigint) FROM game.bet AS b "
                      "JOIN game.round AS r ON r.id = b.round_id JOIN identity.player AS p ON p.id = b.player_id "
                      "WHERE r.game_id = 100 AND b.placed_at >= to_timestamp(1700000000000 / 1000.0) AND p.username ~ '%s')" % SEEDED, statement)
        self.assertIn("'roundMs', (SELECT r.bet_ms + r.pay_ms FROM game.round AS r WHERE r.game_id = 100 ORDER BY r.id DESC LIMIT 1)", statement)

    def test_after_tells_when_the_lease_was_taken_and_nothing_of_a_lease_from_before_that_was_noted(self):
        self.run_script("after", PROJECT, "41", "1700000000000", "1700000090000", answers={"after": ["{}"]})
        statement = " ".join(self.statements("'stuck'")[0].split())
        # A lease held since before V010 carries '-infinity': no instant, and no number a bigint takes.
        self.assertIn("'leaseAcquiredAtMs', (SELECT CASE WHEN isfinite(l.acquired_at) THEN (extract(epoch FROM l.acquired_at) * 1000)::bigint END "
                      "FROM game.lease AS l WHERE l.game_id = 100)", statement)

    def test_the_seeded_players_are_told_by_the_names_the_seeder_gives_them(self):
        # The pattern the generator's own test holds the seeder's names to (LoadGeneratorTests.cs): a name the seeder
        # changed would no longer be counted — and "the database holds no bet" would be all the verdict could say.
        tests = (SCRIPT.parent.parent.parent / "backend" / "tests" / "Platform.GameHost.Tests" / "LoadGeneratorTests.cs").read_text(encoding="utf-8")
        self.assertIn('Assert.Matches("%s", p.Username)' % SEEDED, tests)
        self.assertIn("seeded_username='%s'\n" % SEEDED, SCRIPT.read_text(encoding="utf-8"))

    # --- reconcile ----------------------------------------------------------------------------------------------
    def reconcile(self, **answer):
        log = os.path.join(self.tmp, "reconcile.log")
        result = self.run_script("reconcile", PROJECT, log, reconcile=answer)
        self.assertEqual(0, result.returncode, result.stderr)
        return result.stdout.strip(), pathlib.Path(log).read_text(encoding="utf-8")

    def test_reconcile_runs_the_workers_command_in_its_container_and_tells_clean(self):
        line = "Reconciliation clean: examined 12 accounts, 3 transactions, 6 entries; outbox 0 pending, oldest 00:00:00"
        answer, log = self.reconcile(exit=0, line=line)
        self.assertEqual("true " + line, answer)
        self.assertIn("exec stand-in-worker-1 dotnet Platform.Worker.dll reconcile", staging_stand_in.calls(self.stand_in))
        self.assertIn("exit 0: " + line, log)

    def test_reconcile_tells_not_clean_and_keeps_each_violation(self):
        line = "Reconciliation NOT clean: 1 violations after examining 12 accounts, 3 transactions, 6 entries; outbox 0 pending, oldest 00:00:00"
        violation = "Reconciliation violation of GameKeepsItsSchedule (subject 41): round 41 is still live"
        answer, log = self.reconcile(exit=1, line=line, errors=[violation])
        self.assertEqual("false " + line, answer)
        self.assertIn(violation, log)

    def test_reconcile_that_could_not_run_is_neither(self):
        line = "Reconciliation could not run, so the ledger is NOT known to be consistent: NpgsqlException: Failed to connect"
        self.assertEqual("null " + line, self.reconcile(exit=2, line=line)[0])

    def test_reconcile_trusts_no_exit_code_without_the_commands_own_words(self):
        # `docker exec` on a container that does not run exits 1 as well, and says nothing on stdout; and a worker that did
        # not know the command would exit 0 some other way.
        self.assertEqual("null", self.reconcile(exit=1, line="")[0])
        self.assertEqual("null Now listening on: http://[::]:8080", self.reconcile(exit=0, line="Now listening on: http://[::]:8080")[0])
        self.assertEqual("null Reconciliation clean: examined 1 accounts", self.reconcile(exit=1, line="Reconciliation clean: examined 1 accounts")[0])

    # --- record -------------------------------------------------------------------------------------------------
    def test_record_adds_its_members_to_a_disruptions_record(self):
        path = os.path.join(self.tmp, "disruption.json")
        pathlib.Path(path).write_text('{"kind":"kill","ok":true,"taiXiu":{"phase":"betting","then":{"round" : {"id" : 41}}}}\n', newline="\n")
        after = '{"round" : {"id" : 41, "status" : 3}, "stuck" : 0}'
        result = self.run_script("record", path, after, "true", "Reconciliation clean: examined 12 accounts")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual({"kind": "kill", "ok": True, "taiXiu": {"phase": "betting", "then": {"round": {"id": 41}}},
                          "taiXiuAfter": {"round": {"id": 41, "status": 3}, "stuck": 0}, "reconciliationClean": True,
                          "reconciliation": "Reconciliation clean: examined 12 accounts"},
                         json.loads(pathlib.Path(path).read_text()))

    def test_record_makes_the_file_of_a_run_without_a_disruption(self):
        path = os.path.join(self.tmp, "taixiu.json")
        self.run_script("record", path, "null", "null", "")
        self.assertEqual({"taiXiuAfter": None, "reconciliationClean": None, "reconciliation": ""}, json.loads(pathlib.Path(path).read_text()))

    def test_record_keeps_the_line_a_json_string(self):
        path = os.path.join(self.tmp, "taixiu.json")
        self.run_script("record", path, "null", "false", 'a "quoted" line with a back\\slash')
        self.assertEqual("a quoted line with a backslash", json.loads(pathlib.Path(path).read_text())["reconciliation"])

    def test_record_leaves_a_file_that_holds_no_json_object_as_it_is(self):
        path = os.path.join(self.tmp, "disruption.json")
        pathlib.Path(path).write_text("Traceback (most recent call last):\n", newline="\n")
        result = self.run_script("record", path, "null", "true", "line")
        self.assertEqual(1, result.returncode)
        self.assertEqual("Traceback (most recent call last):\n", pathlib.Path(path).read_text())

    # --- what it refuses ----------------------------------------------------------------------------------------
    def test_arguments_that_would_reach_the_statements_unchecked_are_refused_before_anything_runs(self):
        for arguments in (["now", "Stand-In; rm"], ["now", PROJECT, "41 OR 1=1"], ["wait", PROJECT, "settling"],
                          ["lease", PROJECT, "7", "41; DROP TABLE game.round", "30"], ["after", PROJECT, "41", "since", "0"],
                          ["after", PROJECT, "41", "0"], ["record", "file", "not json", "true", "line"],
                          ["record", "file", "null", "yes", "line"], ["settle", PROJECT]):
            with self.subTest(arguments=arguments):
                result = self.run_script(*arguments)
                self.assertEqual(2, result.returncode, result.stdout + result.stderr)
                self.assertEqual([], staging_stand_in.calls(self.stand_in))


if __name__ == "__main__":
    unittest.main()
