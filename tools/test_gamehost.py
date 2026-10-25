"""Tests of deploy/scripts/gamehost.sh's GAMEHOST_BEFORE_DRAIN: the command a load run sets to aim its colour switch at a
moment of the game (load.sh --taixiu-phase) runs between the new colour's start and the old one's stop, in a switch
only — a deploy never runs it — and whatever it returns the old colour is drained. Docker is a stand-in
(tools/staging_stand_in.py)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest
from datetime import datetime, timedelta, timezone

import staging_stand_in
from hermetic import argv, reached, refusing

GAMEHOST = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "gamehost.sh"
PROJECT = "stand-in"
BLUE = PROJECT + "-gamehost-blue-1"
TAG = "a" * 40
NEW_TAG = "b" * 40


@unittest.skipUnless(shutil.which("bash"), "a bash script")
class GamehostBeforeDrainTests(unittest.TestCase):
    def setUp(self):
        self.tmp = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.state = self.tmp / "gamehost.env"
        self.state.write_text("ACTIVE=blue\nBLUE_TAG=%s\nGREEN_TAG=\n" % TAG, newline="\n")
        self.stand_in = str(self.tmp / "stand-in")
        self.reached = str(self.tmp / "reached")
        refusing(self.stand_in, "ssh", "curl")
        staging_stand_in.shims(self.stand_in)

    def gamehost(self, *arguments, before_drain=None, serving=True, tag=TAG):
        staging_stand_in.install(self.stand_in, {"tag": tag, "containers": {BLUE: {"running": serving, "restarts": 0, "exit": 0, "revision": TAG}}})
        environment = dict(os.environ, PATH=self.stand_in + os.pathsep + os.environ["PATH"], REACHED=self.reached)
        environment.pop("GAMEHOST_BEFORE_DRAIN", None)
        if before_drain is not None:
            environment["GAMEHOST_BEFORE_DRAIN"] = before_drain
        result = subprocess.run(argv("bash", str(GAMEHOST), *arguments, "--", "docker", "compose", "-p", PROJECT), capture_output=True, text=True,
                                encoding="utf-8", env=environment)
        self.assertEqual("", staging_stand_in.unexpected(self.stand_in), result.stderr)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def noting(self, then="true"):
        """A command that notes, in the stand-in's own list of calls, that it ran — between the calls around it."""
        return "echo before-drain >> %s/calls.log; %s" % (pathlib.Path(self.stand_in).as_posix(), then)

    def order(self, *texts):
        noted = staging_stand_in.calls(self.stand_in)
        places = [next((i for i, call in enumerate(noted) if text in call), None) for text in texts]
        self.assertNotIn(None, places, "\n".join(noted))
        self.assertEqual(sorted(places), places, "\n".join(noted))

    def test_a_switch_runs_it_once_the_new_colour_serves_and_before_the_old_one_is_told_to_stop(self):
        result = self.gamehost("switch", PROJECT, str(self.state), before_drain=self.noting())
        self.assertEqual(0, result.returncode, result.stderr)
        self.order("--profile green up -d --no-build --no-deps --wait gamehost-green", "before-drain", "stop -t 90 " + BLUE)
        # The new colour was recorded as serving before the command ran.
        self.assertEqual("ACTIVE=green", self.state.read_text().splitlines()[0])

    def test_a_switch_drains_the_old_colour_whatever_the_command_returns(self):
        result = self.gamehost("switch", PROJECT, str(self.state), before_drain=self.noting(then="exit 1"))
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("that command failed; blue is drained all the same", result.stderr)
        self.order("before-drain", "stop -t 90 " + BLUE)

    def test_a_switch_without_it_goes_from_the_start_to_the_stop_as_before(self):
        result = self.gamehost("switch", PROJECT, str(self.state))
        self.assertEqual(0, result.returncode, result.stderr)
        self.order("--wait gamehost-green", "stop -t 90 " + BLUE)
        self.assertNotIn("before draining", result.stdout)

    def test_a_deploy_never_runs_it(self):
        # A deploy to a new tag goes through the idle colour and drains the serving one, as a switch does.
        result = self.gamehost("deploy", PROJECT, str(self.state), NEW_TAG, before_drain=self.noting(), serving=False, tag=NEW_TAG)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("green serves " + NEW_TAG, result.stdout)
        self.assertFalse([call for call in staging_stand_in.calls(self.stand_in) if "before-drain" in call])

    def test_production_refuses_it_before_anything_is_touched(self):
        # The same command in the environment of a switch of PRODUCTION's project: no colour starts, nothing is noted, the
        # state file stays as it was.
        before = self.state.read_text()
        result = self.gamehost("switch", "platform", str(self.state), before_drain=self.noting())
        self.assertEqual(2, result.returncode, result.stderr)
        self.assertIn("refused for platform", result.stderr)
        self.assertEqual([], staging_stand_in.calls(self.stand_in))
        self.assertEqual(before, self.state.read_text())


if __name__ == "__main__":
    unittest.main()


STATES = {0: "stopped", 1: "serving", 2: "retiring"}


def slots(*rows, retire_by=None, beats=True):
    """tables-list's one line (Platform.Infrastructure/Tables/SlotCommands.cs): each row (slot, state 0 / 1 / 2, held,
    ready, rounds playing). A retiring slot's retire_by is ten minutes away unless said; a held slot beats unless said."""
    when = retire_by or (datetime.now(timezone.utc) + timedelta(minutes=10)).isoformat()
    return {"slots": [{"slot": slot, "state": STATES[state], "held": held, "ready": held and ready and beats, "rounds_playing": playing,
                       "heartbeat_age_seconds": (1.0 if beats else 600.0) if held else None,
                       "retire_by": when if state == 2 else None}
                      for slot, state, held, ready, playing in rows]}


GREEN = PROJECT + "-gamehost-green-1"


@unittest.skipUnless(shutil.which("bash"), "a bash script")
class GamehostTablesTests(unittest.TestCase):
    """The colour switch of a stack whose colours hold table-server slots (docs/THIET-KE-P6.md §4.4): the old colour is
    stopped only once its slot has retired — its rounds played out — and every decision is read from the database (the
    worker's tables-list), so that a run killed anywhere goes on when run again."""

    def setUp(self):
        self.tmp = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.state = self.tmp / "gamehost.env"
        self.state.write_text("ACTIVE=blue\nBLUE_TAG=%s\nGREEN_TAG=\n" % TAG, newline="\n")
        self.stand_in = str(self.tmp / "stand-in")
        self.reached = str(self.tmp / "reached")
        refusing(self.stand_in, "ssh", "curl")
        staging_stand_in.shims(self.stand_in, short_sleeps=True)

    def calls(self):
        return staging_stand_in.calls(self.stand_in)

    def index(self, text, start=0):
        noted = self.calls()
        return next(i for i in range(start, len(noted)) if text in noted[i])

    def test_the_old_colour_is_stopped_only_once_its_slot_has_retired_and_stopped(self):
        before = slots((1, 1, True, True, 3), (2, 0, False, True, 0))
        state ={"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2},
                 "tables": {"list": [before], "switch": [0]},
                 "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}},
                 "on": {"up gamehost-green": {"tables": {"list": [slots((1, 1, True, True, 3), (2, 0, True, True, 0))]}},
                        "switch": {"tables": {"list": [slots((1, 2, True, True, 2), (2, 1, True, True, 0)),
                                                       slots((1, 2, True, True, 1), (2, 1, True, True, 0)),
                                                       slots((1, 0, True, True, 0), (2, 1, True, True, 0))]}}}}
        result = self.run_with(state)
        self.assertEqual(0, result.returncode, result.stderr)

        # Green started on its own slot, held it swept; then the switch; then blue was waited for — until its slot said
        # stopped — and only then drained.
        up = self.index("--profile green up -d --no-build --no-deps --wait gamehost-green")
        switch = self.index("tables-switch --to 2 --limit 6 --by gamehost.sh", up)
        stop = self.index("stop -t 90 " + BLUE, switch)
        looks = [i for i, call in enumerate(self.calls()) if "tables-list" in call and switch < i < stop]
        self.assertEqual(3, len(looks), "\n".join(self.calls()))
        self.assertEqual("ACTIVE=green", self.state.read_text().splitlines()[0])

    def test_a_switch_the_database_refuses_removes_the_new_colour_and_leaves_the_serving_one_untouched(self):
        ready = slots((1, 1, True, True, 3), (2, 0, True, True, 0))
        result = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2},
                                "tables": {"list": [ready], "switch": [3]},
                                "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}}})
        self.assertEqual(1, result.returncode)
        self.assertIn("tables-switch --to 2 answered 3", result.stderr)
        self.assertTrue(any("rm -sf gamehost-green" in call for call in self.calls()))
        self.assertFalse(any(call.startswith("stop") for call in self.calls()), "\n".join(self.calls()))
        self.assertEqual("ACTIVE=blue", self.state.read_text().splitlines()[0])

    def test_a_colour_whose_slot_is_not_stopped_is_never_started(self):
        # Slot 2 still serves (a switch by hand, a state file that lies): starting green again would void its rounds.
        result = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2},
                                "tables": {"list": [slots((1, 1, True, True, 3), (2, 1, True, True, 4))]},
                                "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}}})
        self.assertEqual(1, result.returncode)
        self.assertIn("of green is 'serving', not stopped", result.stderr)
        self.assertFalse(any(" up " in call for call in self.calls()), "\n".join(self.calls()))

    def test_a_run_that_died_while_a_slot_retired_finishes_that_switch_before_its_own(self):
        # The state file still names blue (the run died between the switch and its record); the database says slot 1
        # retires and slot 2 serves. Blue is waited for and drained FIRST; then this run's deploy goes from green to blue.
        result = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2},
                                "tables": {"list": [slots((1, 2, True, True, 1), (2, 1, True, True, 2)),
                                                    slots((1, 0, True, True, 0), (2, 1, True, True, 2))], "switch": [0]},
                                "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"},
                                               GREEN: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}},
                                "on": {"up gamehost-blue": {"tables": {"list": [slots((1, 0, True, True, 0), (2, 1, True, True, 2))]}},
                                       "switch": {"tables": {"list": [slots((1, 1, True, True, 0), (2, 0, True, True, 0))]}}}})
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("a switch that was not finished", result.stdout)
        first_stop = self.index("stop -t 90 " + BLUE)
        up_blue = self.index("--profile blue up -d", first_stop)
        switch = self.index("tables-switch --to 1", up_blue)
        self.index("stop -t 90 " + GREEN, switch)
        self.assertEqual("ACTIVE=blue", self.state.read_text().splitlines()[0])

    def test_retire_now_asks_for_the_number_of_rounds_it_voids_and_with_it_retires_at_once(self):
        ready = slots((1, 1, True, True, 3), (2, 0, True, True, 0))
        stopped = slots((1, 0, True, True, 0), (2, 1, True, True, 0))
        wrong = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2}, "tables": {"list": [ready]},
                               "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}}},
                              {"GAMEHOST_RETIRE_NOW": "2"})
        self.assertEqual(1, wrong.returncode)
        self.assertIn("plays 3 round(s)", wrong.stderr)
        self.assertFalse(any("tables-switch" in call for call in self.calls()))

        right = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2}, "tables": {"list": [ready], "switch": [0]},
                               "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}},
                               "on": {"switch": {"tables": {"list": [stopped]}}}},
                              {"GAMEHOST_RETIRE_NOW": "3"})
        self.assertEqual(0, right.returncode, right.stderr)
        self.index("tables-switch --to 2 --limit 0 --by gamehost.sh")

    def test_both_colours_on_one_slot_are_refused(self):
        result = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 1}, "tables": {},
                                "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}}})
        self.assertEqual(1, result.returncode)
        self.assertIn("one slot a colour", result.stderr)

    def run_with(self, state, environment=None):
        self.state.write_text("ACTIVE=blue\nBLUE_TAG=%s\nGREEN_TAG=\n" % TAG, newline="\n")
        staging_stand_in.install(self.stand_in, state)
        env = dict(os.environ, PATH=self.stand_in + os.pathsep + os.environ["PATH"], REACHED=self.reached, GAMEHOST_TABLES_LIMIT_SECONDS="6")
        for name in ("GAMEHOST_BEFORE_DRAIN", "GAMEHOST_RETIRE_NOW"):
            env.pop(name, None)
        env.update(environment or {})
        result = subprocess.run(argv("bash", str(GAMEHOST), "deploy", PROJECT, str(self.state), NEW_TAG, "--", "docker", "compose", "-p", PROJECT),
                                capture_output=True, text=True, encoding="utf-8", env=env)
        self.assertEqual("", staging_stand_in.unexpected(self.stand_in), result.stderr)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    # ---- review rs2: a slot left serving or retiring with no live holder, and the way back to a slot.

    def test_a_slot_that_retires_with_no_colour_running_is_started_swept_and_drained_and_the_deploy_goes_on(self):
        # M1: blue died while its slot retired. Its rounds stay held until something sweeps that slot: blue is STARTED —
        # its start claims, sweeps (voiding and refunding what was left) and marks the slot stopped — then drained.
        retiring = slots((1, 2, True, True, 2), (2, 1, True, True, 0), retire_by=(datetime.now(timezone.utc) + timedelta(minutes=9)).isoformat())
        stopped = slots((1, 0, True, True, 0), (2, 1, True, True, 0))
        result = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2},
                                "tables": {"list": [retiring], "switch": [0]},
                                "containers": {BLUE: {"running": False, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"},
                                               GREEN: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}},
                                "on": {"up gamehost-blue": {"tables": {"list": [stopped]},
                                                            "on": {"up gamehost-blue": {"tables": {"list": [stopped]},
                                                                                        "on": {"switch": {"tables": {"list": [slots((1, 1, True, True, 0), (2, 0, True, True, 0))]}}}}}}}})
        self.assertEqual(0, result.returncode, result.stderr)
        revived = self.index("--profile blue up -d")
        self.index("stop -t 90 " + BLUE, revived)
        self.assertIn("is not running: started, to sweep it", result.stdout)

    def test_a_slot_switched_back_to_while_it_retires_is_not_drained_and_serves_again(self):
        # M2: the run that switched to green waits for blue's slot; the operator switches back to blue (green died). Blue's
        # slot reads serving again: it is not drained, and blue is the colour that serves.
        ready = slots((1, 1, True, True, 3), (2, 0, True, True, 0))
        result = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2},
                                "tables": {"list": [ready], "switch": [0]},
                                "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}},
                                "on": {"switch": {"tables": {"list": [slots((1, 2, True, True, 3), (2, 1, True, True, 0)),
                                                                     slots((1, 1, True, True, 3), (2, 2, True, True, 0))]}}}})
        self.assertEqual(1, result.returncode)
        self.assertIn("slot 1 serves again", result.stderr)
        self.assertFalse(any(call.startswith("stop") for call in self.calls()), "\n".join(self.calls()))
        self.assertEqual("ACTIVE=blue", self.state.read_text().splitlines()[0])

    def test_a_switch_whose_answers_were_lost_but_which_applied_keeps_the_colour_that_now_serves(self):
        # M2: the first attempt applied, every answer lost. The database says green's slot serves: green is not removed.
        ready = slots((1, 1, True, True, 0), (2, 0, True, True, 0))
        result = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2},
                                "tables": {"list": [ready], "switch": [4]},
                                "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}},
                                "on": {"up gamehost-green": {"tables": {"list": [ready,
                                                                                 slots((1, 2, True, True, 0), (2, 1, True, True, 0)),
                                                                                 slots((1, 0, True, True, 0), (2, 1, True, True, 0))]}}}})
        self.assertFalse(any("rm -sf gamehost-green" in call for call in self.calls()), "\n".join(self.calls()))
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual("ACTIVE=green", self.state.read_text().splitlines()[0])

    def test_the_wait_for_a_retiring_slot_is_bounded_by_its_own_retire_by_not_by_this_runs_limit(self):
        # L1: a run resumed with a SHORTER limit than the run that switched: blue's slot retires until 9 minutes from now,
        # and is not drained before that whatever this run's limit says. Its slot stops within the wait: drained then.
        retiring = slots((1, 2, True, True, 1), (2, 1, True, True, 0), retire_by=(datetime.now(timezone.utc) + timedelta(minutes=9)).isoformat())
        stopped = slots((1, 0, True, True, 0), (2, 1, True, True, 0))
        result = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2},
                                "tables": {"list": [retiring] * 22 + [stopped], "switch": [0]},
                                "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"},
                                               GREEN: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}},
                                "on": {"up gamehost-blue": {"tables": {"list": [stopped]}},
                                       "switch": {"tables": {"list": [slots((1, 1, True, True, 0), (2, 2, True, True, 0)),
                                                                      slots((1, 1, True, True, 0), (2, 0, True, True, 0))]}}}},
                              {"GAMEHOST_TABLES_LIMIT_SECONDS": "0"})
        self.assertEqual(0, result.returncode, result.stderr)
        stop = self.index("stop -t 90 " + BLUE)
        looks = [i for i, call in enumerate(self.calls()) if "tables-list" in call and i < stop]
        self.assertGreaterEqual(len(looks), 23, "\n".join(self.calls()))
        self.assertNotIn("did not stop", result.stderr)

    def test_the_serving_colour_is_the_one_the_database_says_serves_not_the_state_files(self):
        # L2: the state file still names blue (a run killed after its switch); the database says green's slot serves and
        # blue's is stopped. The deploy goes from GREEN to blue.
        result = self.run_with({"tag": NEW_TAG, "slots": {"gamehost-blue": 1, "gamehost-green": 2},
                                "tables": {"list": [slots((1, 0, True, True, 0), (2, 1, True, True, 2))], "switch": [0]},
                                "containers": {BLUE: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"},
                                               GREEN: {"running": True, "restarts": 0, "exit": 0, "revision": TAG, "hash": "made-at-an-older-tag"}},
                                "on": {"switch": {"tables": {"list": [slots((1, 1, True, True, 0), (2, 0, True, True, 0))]}}}})
        self.assertEqual(0, result.returncode, result.stderr)
        up = self.index("--profile blue up -d")
        self.index("tables-switch --to 1", up)
        self.index("stop -t 90 " + GREEN, up)
        self.assertEqual("ACTIVE=blue", self.state.read_text().splitlines()[0])
