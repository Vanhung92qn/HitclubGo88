"""Tests of deploy/scripts/switch-drill.sh: the drill of the operator's switch (docs/VAN-HANH.md "Tạm dừng một game"), run
whole in a sandbox — a git repository of its own, a HOME of its own, and a `docker` that plays one game by a clock of
its own (tools/game_stand_in.py). The real drill, its real verdict (switch-drill-verdict.py) and load-verdict.py's
--failed-exactly; the rollout, the tags and the check of what runs are stood in for here (the self-test's rollout tells
the game whether its host still knows the switch: by the very line the mutation deletes).

What each check of the verdict takes to fail is tools/test_switch_drill_verdict.py's; here: what the SCRIPT does — the
order of its commands, that it stops before changing a game it finds closed, that a switch it closed is opened again
whatever becomes of the drill, and that its self-test passes only on a verdict that failed where the mutation says.

Everything the game answers is the stand-in's fiction; no wall clock decides anything (the script's sleeps move the
game's clock, and nothing waits)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

import game_stand_in
from hermetic import argv, needs

REPO = pathlib.Path(__file__).resolve().parent.parent
PROJECT = "platform-staging"
WORKER = PROJECT + "-worker-1"
STORE = "backend/src/Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs"
NONE_OPENED = "no round opens while closed"
NEVER_TRUE = "game-status never said the driver ignores the switch"
CANNOT_TELL = "game-status said it could not tell until a round was due"
HONOURS = "game-status came to say the driver honours the switch"
# What a host that opens rounds whatever the switch says fails: the self-test's three.
IGNORED = [NONE_OPENED, NEVER_TRUE, HONOURS]
CHECKS = 14
TAGS = """#!/usr/bin/env bash
# Stand-in: the game host's tag moves with the file the self-test mutates.
export GAMEHOST_TAG="$(git rev-parse "HEAD:%s" | cut -c1-12)"
""" % STORE
ROLLOUT = """#!/usr/bin/env bash
# Stand-in: notes the commit rolled out, and tells the game whether the host that drives it now still has the switch's
# condition in its opening statement — read from the checkout, as a build would compile it.
echo "rollout $(git rev-parse HEAD)" >> "$TRACE"
if grep -qF 'AND {GameSwitchStore.IsOpen("$4")}' %s; then docker stand-in rolled-out false; else docker stand-in rolled-out true; fi
exit "$(cat "$HOME/rollout-exit" 2> /dev/null || echo 0)"
""" % STORE
VERIFY = """#!/usr/bin/env bash
# Stand-in: staging runs this checkout, unless the test says otherwise.
echo "verify $(git rev-parse HEAD)" >> "$TRACE"
exit "$(cat "$HOME/verify-exit" 2> /dev/null || echo 0)"
"""


def git(*arguments, cwd):
    return subprocess.run(["git", *arguments], cwd=cwd, capture_output=True, text=True, check=True).stdout.strip()


@needs("bash", "git")
class SwitchDrillTests(unittest.TestCase):
    def setUp(self):
        self.tmp = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.checkout = self.tmp / "checkout"
        self.home = self.tmp / "home"
        self.trace = self.tmp / "trace"
        (self.home / "staging").mkdir(parents=True)
        (self.home / "staging" / ".env").write_text("", newline="\n")
        for name in ("switch-drill.sh", "switch-drill-verdict.py", "game_status.py", "load-verdict.py"):
            target = self.checkout / "deploy" / "scripts" / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy(REPO / "deploy" / "scripts" / name, target)
        for name, text in (("tags.sh", TAGS), ("rollout.sh", ROLLOUT), ("verify-revision.sh", VERIFY)):
            (self.checkout / "deploy" / "scripts" / name).write_text(text, newline="\n")
        (self.checkout / STORE).parent.mkdir(parents=True)
        shutil.copy(REPO / STORE, self.checkout / STORE)
        git("init", "--quiet", "-b", "main", str(self.checkout), cwd=self.tmp)
        git("-C", str(self.checkout), "add", "-A", cwd=self.tmp)
        git("-c", "user.name=t", "-c", "user.email=t@t", "-C", str(self.checkout), "commit", "--quiet", "-m", "c", cwd=self.tmp)
        self.head = git("-C", str(self.checkout), "rev-parse", "HEAD", cwd=self.tmp)

    def game(self, speed=40, found=None, **faults):
        """The game the drill will find: one that does what the design says, but for these faults. speed: how many seconds
        of the game pass between two of the drill's looks. found: how many ms ago its round #41 opened (default: a fifth
        of its betting time ago — it takes bets)."""
        game = dict({"faults": faults}, **({} if found is None else {"openedAgoMs": found}))
        self.stand_in = game_stand_in.install(self.tmp / "bin", {"project": PROJECT, "speed": speed, "game": game})
        game_stand_in.shims(self.stand_in)

    def met(self):
        """The round that took bets when the drill closed the switch."""
        return int((self.report() / "met.sid").read_text().strip())

    def drill(self, *arguments):
        environment = dict(os.environ, HOME=self.home.as_posix(), TRACE=self.trace.as_posix(),
                           PATH=self.stand_in + os.pathsep + os.environ["PATH"])
        result = subprocess.run(argv("bash", "deploy/scripts/switch-drill.sh", *arguments), cwd=self.checkout, capture_output=True, text=True,
                                encoding="utf-8", env=environment, timeout=900)
        self.assertEqual("", game_stand_in.unexpected(self.stand_in), result.stderr)
        return result

    def report(self):
        reports = sorted((self.home / "load-reports").glob("switch-drill-*"))
        self.assertEqual(1, len(reports), reports)
        return reports[0]

    def verdict(self):
        return (self.report() / "verdict.txt").read_text(encoding="utf-8").splitlines()

    def failed(self):
        return [line[5:] for line in self.verdict()[:-1] if line.startswith("FAIL ")]

    def switch(self):
        """The game's switch as the model has it now: (open, who changed it last)."""
        _, open_, by, _ = game_stand_in.read_state(self.stand_in)["switch"][-1]
        return open_, by

    def commands(self):
        """What the drill asked of the worker, in order — each command's words after the worker's own."""
        prefix = "exec %s dotnet Platform.Worker.dll " % WORKER
        return [call[len(prefix):] for call in game_stand_in.calls(self.stand_in) if call.startswith(prefix)]

    # --- the drill ------------------------------------------------------------------------------------------------------
    def test_a_game_that_does_what_the_design_says_passes_the_drill_and_is_left_open(self):
        self.game()
        result = self.drill()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        lines = self.verdict()
        self.assertEqual("PASS C2 (switch-drill): %d checks" % CHECKS, lines[-1])
        self.assertEqual(CHECKS, sum(1 for line in lines if line.startswith("ok   ")), lines)
        self.assertIn(lines[-1], result.stdout)
        self.assertEqual((True, "switch-drill"), self.switch())
        # In this order, each once: closed, closed again by another name, opened — and the two the worker must refuse.
        asked = [command for command in self.commands() if not command.startswith("game-status 100")]
        self.assertEqual(["game-switch 100 close --by switch-drill", "game-switch 100 close --by switch-drill-again", "game-switch 100 open --by switch-drill",
                          "game-status 32767", "no-such-command"], [" ".join(command.split(" --note ")[0].split()) for command in asked])
        # The close came while a round took bets, by the game's own looks: the look before it saw one open.
        looks = [line.split("\t") for line in (self.report() / "looks.tsv").read_text(encoding="utf-8").splitlines()]
        self.assertEqual(["before", "wait", "closed", "opened", "after"], [phase for index, (phase, _, _) in enumerate(looks) if index == 0 or looks[index - 1][0] != phase])
        self.assertIn('"status": "open"', [answer for phase, _, answer in looks if phase == "wait"][-1])
        # Nothing rolled out, nothing checked out: a plain drill changes the game's switch and nothing of staging.
        self.assertEqual(["verify " + self.head], self.trace.read_text().splitlines())
        self.assertEqual(self.head, git("rev-parse", "HEAD", cwd=self.checkout))

    def test_a_game_found_while_its_round_is_paid_is_closed_only_once_a_round_takes_bets(self):
        # Round #41 closed ten seconds ago: settled, and the next not yet due. Closed at once, the switch would meet no
        # round that takes bets — and the drill would show nothing of "the round it met is played to its end".
        self.game(speed=10, found=60_000)
        result = self.drill()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("PASS C2 (switch-drill): %d checks" % CHECKS, self.verdict()[-1])
        looks = [line.split("\t") for line in (self.report() / "looks.tsv").read_text(encoding="utf-8").splitlines()]
        waited = [answer for phase, _, answer in looks if phase == "wait"]
        self.assertIn('"status": "settled"', waited[0])
        self.assertIn('"status": "open"', waited[-1])
        self.assertGreater(self.met(), 41)

    def test_a_round_in_its_last_seconds_of_betting_is_not_the_one_the_switch_is_closed_in(self):
        # Five seconds of betting left: the close, a command of its own, could land after them. The drill takes the next
        # round that has two fifths of its betting time ahead.
        self.game(speed=10, found=45_000)
        result = self.drill()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("PASS C2 (switch-drill): %d checks" % CHECKS, self.verdict()[-1])
        self.assertGreater(self.met(), 41)

    def test_a_host_that_opens_rounds_whatever_the_switch_says_fails_the_drill_at_that_and_at_what_its_status_says(self):
        self.game(ignoresSwitch=True)
        result = self.drill()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        failed = self.failed()
        self.assertEqual(IGNORED, [line.split(":")[0] for line in failed], failed)
        self.assertEqual("FAIL C2 (switch-drill): %d checks" % CHECKS, self.verdict()[-1])
        self.assertEqual((True, "switch-drill"), self.switch())

    # --- afterwards, whatever happened ------------------------------------------------------------------------------------
    def test_a_switch_the_drill_could_not_open_is_opened_on_the_way_out_and_the_drill_still_fails(self):
        # Its `open` is refused once (the database did not answer): the game stays closed through the drill's wait for a
        # round — and the way out asks, finds it closed, and opens it.
        self.game(refusesOpen=1)
        result = self.drill()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["the switch was opened", "once open, the next round opened as soon as it could"], [line.split(":")[0] for line in self.failed()])
        self.assertEqual((True, "switch-drill"), self.switch())
        self.assertEqual("0", (self.report() / "reopen.exit").read_text().strip())
        self.assertIn("opened again on the way out", " ".join(self.commands()))

    def test_a_switch_that_cannot_be_opened_at_all_is_said_to_be_left_closed(self):
        self.game(refusesOpen=-1)
        result = self.drill()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        failed = self.failed()
        self.assertEqual("afterwards the switch is open", failed[-1].split(":")[0])
        self.assertIn("it is closed by switch-drill", failed[-1])
        self.assertIn("WARNING: the switch of game 100 could not be opened again", result.stderr)
        self.assertIn("game-switch 100 open --by <name>", result.stderr)
        self.assertEqual((False, "switch-drill"), self.switch())

    def test_a_game_found_closed_is_not_the_drills_to_open_and_nothing_is_changed(self):
        self.game()
        state = game_stand_in.read_state(self.stand_in)
        state["switch"].append([state["now"] - 60_000, False, "an operator", "maintenance"])
        (pathlib.Path(self.stand_in) / "state.json").write_text(__import__("json").dumps(state), encoding="utf-8", newline="\n")
        result = self.drill()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("nothing was changed", result.stderr)
        # Not one command that writes: looked at twice — before, and after.
        self.assertEqual(["game-status 100", "game-status 100"], self.commands())
        self.assertEqual((False, "an operator"), self.switch())
        failed = self.failed()
        self.assertEqual(CHECKS, len(failed), failed)
        self.assertIn("CLOSED by an operator", failed[0])
        self.assertIn("it is closed by an operator", failed[-1])

    # --- the self-test ------------------------------------------------------------------------------------------------------
    def test_the_self_test_rolls_out_a_host_without_the_condition_and_passes_when_the_verdict_fails_there_alone(self):
        self.game()
        result = self.drill("--self-test")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("PASS switch-drill --self-test:", result.stdout.splitlines()[-1])
        self.assertEqual(IGNORED, [line.split(":")[0] for line in self.failed()])
        # ... and game-status said so at every look that found a round opened after the close.
        self.assertRegex(result.stdout.splitlines()[-1], r"each of the \d+ looks that found a round later than #\d+ said switch_unknown_to_driver")
        # The probe rolled out — a commit of this one's, carrying the mutation and nothing else — then this commit again.
        traced = self.trace.read_text().splitlines()
        self.assertEqual(["verify " + self.head, "rollout", "rollout " + self.head, "verify " + self.head],
                         [traced[0], traced[1].split()[0], traced[2], traced[3]])
        probe = traced[1].split()[1]
        self.assertNotEqual(self.head, probe)
        self.assertEqual(self.head, git("rev-parse", probe + "^", cwd=self.checkout))
        self.assertEqual([STORE], git("diff", "--name-only", self.head, probe, cwd=self.checkout).splitlines())
        self.assertEqual("-               AND {GameSwitchStore.IsOpen(\"$4\")}",
                         [line for line in git("diff", self.head, probe, cwd=self.checkout).splitlines() if line.startswith(("-  ", "+  "))][0])
        # And staging as it was: the checkout back, clean, no branch made, the game's host knowing the switch, the game open.
        self.assertEqual(self.head, git("rev-parse", "HEAD", cwd=self.checkout))
        self.assertEqual("", git("status", "--porcelain", cwd=self.checkout))
        self.assertEqual("main", git("for-each-ref", "--format=%(refname:short)", "refs/heads", cwd=self.checkout))
        self.assertFalse(game_stand_in.read_state(self.stand_in)["faults"]["ignoresSwitch"])
        self.assertEqual((True, "switch-drill"), self.switch())
        # The image built for the probe goes.
        self.assertIn("image rm platform/gamehost:", "\n".join(game_stand_in.calls(self.stand_in)))

    def test_the_self_test_fails_when_the_mutated_host_shows_nothing(self):
        # The rollout that does not reach the game (here: the stub is told the host knows the switch whatever the checkout
        # says): the verdict passes, and a self-test whose mutation failed nothing is a failure.
        self.game()
        rollout = self.checkout / "deploy" / "scripts" / "rollout.sh"
        rollout.write_text(ROLLOUT.replace("docker stand-in rolled-out true", "docker stand-in rolled-out false"), newline="\n")
        git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "--quiet", "-am", "a rollout that changes nothing", cwd=self.checkout)
        result = self.drill("--self-test")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("FAIL switch-drill --self-test: expected to FAIL exactly at %s" % IGNORED, result.stdout.splitlines()[-1])
        self.assertEqual("PASS C2 (switch-drill): %d checks" % CHECKS, self.verdict()[-1])

    def test_the_self_test_fails_when_game_status_does_not_tell_of_the_host_that_ignores_the_switch(self):
        # Rounds open under the closed switch, and the worker's own word for it never comes: the verdict fails at one of
        # two of the three checks only ("cannot tell", for good) — and the self-test says which it missed.
        self.game(neverTells=True)
        result = self.drill("--self-test")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual([NONE_OPENED, HONOURS], [line.split(":")[0] for line in self.failed()])
        self.assertIn("did not (once) at ['%s']" % NEVER_TRUE, result.stdout.splitlines()[-1])
        self.assertEqual((True, "switch-drill"), self.switch())
        self.assertEqual(self.head, git("rev-parse", "HEAD", cwd=self.checkout))

    def test_the_self_test_fails_when_game_status_does_not_tell_at_every_look_that_found_a_round_opened_after_the_close(self):
        # The verdict fails at all three checks — game-status does say it, at some looks — but for half a minute after
        # each round opens it says "cannot tell": an operator who looked then would not have been told.
        # (A look every ten seconds of the game: some fall in that half minute.)
        self.game(speed=10, tellsLateMs=30_000)
        result = self.drill("--self-test")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(IGNORED, [line.split(":")[0] for line in self.failed()])
        self.assertIn("game-status did not say so at every look that found a round opened after the close", result.stdout.splitlines()[-1])
        self.assertIn("(they said null)", result.stdout.splitlines()[-1])

    def test_a_status_that_says_honours_before_a_round_was_due_fails_the_drill_at_that_word_alone(self):
        # The field as it was first made (review P5.6 round 4): false from the close on. Round 5: before a round could have
        # been due nobody can tell, and "false" then is a wrong word to an operator.
        self.game(saysFalseEarly=True)
        result = self.drill()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual([CANNOT_TELL], [line.split(":")[0] for line in self.failed()])
        self.assertIn("switch_unknown_to_driver was false", self.failed()[0])

    def test_a_self_test_that_cannot_roll_its_host_out_changes_no_switch_and_comes_back(self):
        self.game()
        (self.home / "rollout-exit").write_text("1\n", newline="\n")
        result = self.drill("--self-test")
        self.assertEqual(2, result.returncode, result.stdout + result.stderr)
        self.assertIn("could not be rolled out", result.stderr)
        self.assertEqual([], [command for command in self.commands() if command.startswith("game-switch")])
        self.assertEqual(self.head, git("rev-parse", "HEAD", cwd=self.checkout))
        self.assertEqual((True, "migration V012"), self.switch())

    # --- what it refuses to begin on, and --check -----------------------------------------------------------------------------
    def test_it_does_not_begin_without_its_staging_stack_on_this_checkout_or_with_a_word_it_does_not_know(self):
        self.game()
        for arguments in (["--old-order"], ["--self-test", "more"], ["100"]):
            result = self.drill(*arguments)
            self.assertEqual((2, "usage: switch-drill.sh [--self-test | --check | --self-test-program]"), (result.returncode, result.stderr.strip()))
        (self.checkout / "untracked.txt").write_text("left by somebody\n", newline="\n")
        self.assertEqual(2, self.drill().returncode)
        (self.checkout / "untracked.txt").unlink()
        (self.home / "verify-exit").write_text("1\n", newline="\n")
        result = self.drill()
        self.assertEqual(2, result.returncode)
        self.assertIn("staging does not run this checkout", result.stderr)
        (self.home / "verify-exit").unlink()
        (self.home / "staging" / ".env").unlink()
        result = self.drill()
        self.assertEqual(2, result.returncode)
        self.assertIn("no staging stack", result.stderr)
        self.assertEqual([], game_stand_in.calls(self.stand_in))

    def test_the_check_tells_whether_the_mutation_still_finds_its_line_and_touches_nothing(self):
        self.game()
        result = self.drill("--check")
        self.assertEqual((0, "ok   switch-drill --self-test: its mutation changes %s\n" % STORE), (result.returncode, result.stdout))
        program = self.drill("--self-test-program")
        self.assertEqual(STORE, program.stdout.split("\t")[0])
        # The line rewritten, the mutation changes nothing: told here, not at the end of a build on staging.
        store = self.checkout / STORE
        text = store.read_text(encoding="utf-8")
        store.write_text(text.replace('AND {GameSwitchStore.IsOpen("$4")}', 'AND {GameSwitchStore.IsOpen("$4")} -- reworded'), encoding="utf-8", newline="\n")
        gone = self.drill("--check")
        self.assertEqual(1, gone.returncode)
        self.assertIn("its mutation changes nothing", gone.stdout)
        self.assertEqual([], game_stand_in.calls(self.stand_in))
        self.assertFalse((self.home / "load-reports").exists())

    def test_this_checkouts_opening_statement_still_carries_the_line_the_self_test_deletes(self):
        result = subprocess.run(argv("bash", "deploy/scripts/switch-drill.sh", "--check"), cwd=REPO, capture_output=True, text=True)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        # One line, and the statement left whole around it: the line before and the line after it are the statement's own.
        lines = (REPO / STORE).read_text(encoding="utf-8").splitlines()
        found = [index for index, line in enumerate(lines) if line.strip() == 'AND {GameSwitchStore.IsOpen("$4")}']
        self.assertEqual(1, len(found), found)
        self.assertTrue(lines[found[0] - 1].strip().startswith("WHERE "), lines[found[0] - 1])
        self.assertTrue(lines[found[0] + 1].strip().startswith("AND NOT EXISTS"), lines[found[0] + 1])


if __name__ == "__main__":
    unittest.main()
