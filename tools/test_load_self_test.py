"""Tests of deploy/scripts/load-self-test.sh --check: every mutation the self-test would commit on staging still changes
the file it names in THIS checkout. A mutation is a sed program aimed at one line of the code; the line rewritten, the
mutation changes nothing — and until now that was found on staging, after a build, as "the mutation changed nothing".
Here it is found by the tests of the commit that rewrote the line. What a mutation does to a load run is staging's to
show (tools/vps.sh load-self-test); whether the mutated code still compiles is the build's there.

The script never runs in the checkout itself: each test runs a COPY of it, in a tree of its own that holds nothing but
the script and the files it mutates. A check that went wrong — one that ran its sed for real — would edit the source
files of whoever runs the tests (it did, once, to this file's first version, under a mutation of the script)."""
import copy
import hashlib
import os
import pathlib
import re
import shutil
import subprocess
import tempfile
import unittest

import test_load_verdict as verdicts
from hermetic import argv, reached, refusing

REPO = pathlib.Path(__file__).resolve().parent.parent
SCRIPT = "deploy/scripts/load-self-test.sh"
# Every mutation of the script, as --check names it.
MUTATIONS = ["v9-no-drain", "v10-head-tags", "v11-no-stream-close-delay", "v8-no-gate", "v8-no-spread", "bus-no-resync",
             "v6-void-no-hand-over", "v6-guard-open-round-handed-over", "v7-open-round-left", "v7-early-settlement", "v5-recover-no-refund",
             "v16-closed-round-view", "v16-no-new-round", "v16-slow-bets", "v16-slow-refresh", "v16-no-refresh-answer",
             "v16-narrator-held-back"]
CHANGES = re.compile(r"^ok   (\S+): changes (\S+)$")
NOTHING = re.compile(r"^FAIL (\S+): the mutation changes nothing in (\S+) \(did its line change\?\)$")


@unittest.skipUnless(shutil.which("bash") and shutil.which("sed") and shutil.which("cmp"), "a bash script that runs sed and cmp")
class LoadSelfTestCheckTests(unittest.TestCase):
    def setUp(self):
        self.tmp = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        # Whatever a check must never reach: the staging stack's docker, its lock, git, the network.
        self.refused = refusing(self.tmp / "refused", "docker", "git", "flock", "ssh", "curl")
        self.reached = str(self.tmp / "reached")
        # The script alone, in a tree of its own: it finds none of its files there, and names each one it looks for.
        self.root = self.tmp / "checkout"
        (self.root / SCRIPT).parent.mkdir(parents=True)
        shutil.copy(REPO / SCRIPT, self.root / SCRIPT)
        bare = self.run_script("--check")
        self.targets = dict(match.groups() for match in map(NOTHING.match, bare.stdout.splitlines()) if match)
        self.assertEqual(MUTATIONS, list(self.targets), bare.stdout + bare.stderr)
        # Then the files, as this checkout has them.
        for path in set(self.targets.values()):
            (self.root / path).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy(REPO / path, self.root / path)

    def run_script(self, *arguments):
        # No staging stack to find either: a HOME with nothing in it.
        environment = dict(os.environ, PATH=self.refused + os.pathsep + os.environ["PATH"], REACHED=self.reached, HOME=(self.tmp / "home").as_posix())
        result = subprocess.run(argv("bash", SCRIPT, *arguments), cwd=self.root, capture_output=True, text=True, encoding="utf-8", env=environment)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def hashes(self):
        return {path: hashlib.sha256((self.root / path).read_bytes()).hexdigest() for path in sorted(set(self.targets.values()))}

    def test_every_mutation_still_changes_the_file_it_names(self):
        result = self.run_script("--check")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        lines = result.stdout.splitlines()
        self.assertEqual([(name, self.targets[name]) for name in MUTATIONS], [CHANGES.match(line).groups() for line in lines[:-1]], result.stdout)
        self.assertEqual("load-self-test: 0 mutation(s) that change nothing", lines[-1])

    def test_a_check_changes_no_file_and_needs_no_staging_stack(self):
        before = self.hashes()
        self.assertEqual(0, self.run_script("--check").returncode)
        self.assertEqual(before, self.hashes())
        self.assertEqual(before, {path: hashlib.sha256((REPO / path).read_bytes()).hexdigest() for path in before})
        self.assertFalse((self.tmp / "home").exists())

    def test_a_mutation_whose_line_was_rewritten_is_told_and_the_others_are_not(self):
        view = self.root / self.targets["v16-closed-round-view"]
        text = view.read_text(encoding="utf-8")
        self.assertIn("time.GetUtcNow() < round.ClosesAt ? round : null;", text)
        view.write_text(text.replace("time.GetUtcNow() < round.ClosesAt ? round : null;", "now < round.ClosesAt ? round : null;"),
                        encoding="utf-8", newline="\n")
        result = self.run_script("--check")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        failed = [line for line in result.stdout.splitlines() if line.startswith("FAIL ")]
        self.assertEqual(["FAIL v16-closed-round-view: the mutation changes nothing in %s (did its line change?)" % self.targets["v16-closed-round-view"]],
                         failed)
        self.assertEqual(len(MUTATIONS) - 1, sum(1 for line in result.stdout.splitlines() if CHANGES.match(line)))
        self.assertEqual("load-self-test: 1 mutation(s) that change nothing", result.stdout.splitlines()[-1])

    def test_a_mutation_whose_file_is_gone_is_told(self):
        (self.root / self.targets["v9-no-drain"]).unlink()
        result = self.run_script("--check", "v9")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertTrue(result.stdout.startswith("FAIL v9-no-drain: the mutation changes nothing in "), result.stdout)

    def test_the_cases_are_chosen_by_name_as_for_a_real_run(self):
        result = self.run_script("--check", "v16-lag", "v7-open")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["v16-narrator-held-back", "v7-open-round-left"],
                         [match.group(1) for match in map(CHANGES.match, result.stdout.splitlines()) if match])
        unknown = self.run_script("--check", "v99")
        self.assertEqual(1, unknown.returncode)
        self.assertIn("FAIL unknown mutation v99", unknown.stdout)

    # --- --list: what a mutation is, and what its run must fail at ---------------------------------------------------
    def rows(self, *names):
        result = self.run_script("--list", *names)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        rows = [line.split("\t") for line in result.stdout.splitlines()]
        self.assertEqual([5] * len(rows), [len(row) for row in rows], result.stdout)
        return rows

    def listed(self, *names):
        """The script's own account of its mutations: [(name, file, [check, ...], sed program)]."""
        return [(name, file, expected.split("|"), program) for name, file, expected, program, _ in self.rows(*names)]

    def test_a_mutation_of_the_round_driver_runs_under_the_one_drill_it_shows_under(self):
        # A mutation is its line AND the run it is put under. An open round handed over shows only when the switch comes in
        # the round's last seconds — in the middle of betting the hand-over is what the design asks for —, a settlement
        # three seconds after the close only when the stop meets the close: under another drill the run passes, and the
        # self-test reports the mutation as one that failed nothing, after a build and five minutes of staging.
        runs = {name: arguments for name, _, _, _, arguments in self.rows()}
        self.assertEqual(MUTATIONS, list(runs))
        drills = {"v6-void-no-hand-over": "--switch-after 30s --taixiu-phase betting",
                  "v6-guard-open-round-handed-over": "--switch-after 30s --taixiu-phase closing",
                  "v7-open-round-left": "--stop-after 30s --taixiu-phase betting",
                  "v7-early-settlement": "--stop-after 30s --taixiu-phase closing",
                  "v5-recover-no-refund": "--kill-after 30s --taixiu-phase closing"}
        bets = re.compile(r"^--steps 250 --ramp-per-second 100 --step-hold 10s --final-hold 300s --taixiu-bets-per-second \d+")
        for name, arguments in runs.items():
            with self.subTest(mutation=name):
                if name in drills:
                    self.assertTrue(bets.match(arguments), arguments)
                    self.assertEqual(drills[name], bets.sub("", arguments).strip())
                elif name.startswith("v16-"):
                    # V16 is the run that bets with NO disruption.
                    self.assertTrue(bets.fullmatch(arguments), arguments)
                else:
                    self.assertEqual(1, len(re.findall(r"--[a-z-]+-after ", arguments)), arguments)
                    self.assertNotIn("--taixiu", arguments)

    def test_the_list_names_every_mutation_its_file_and_its_program_and_touches_nothing(self):
        before = self.hashes()
        listed = self.listed()
        self.assertEqual(MUTATIONS, [name for name, *_ in listed])
        self.assertEqual(self.targets, {name: file for name, file, *_ in listed})
        # The program listed is the one applied: run by hand on a copy, it changes the file — as --check says it does.
        for name, file, _, program in listed:
            with self.subTest(mutation=name):
                changed = subprocess.run(argv("sed", program, (self.root / file).as_posix()), capture_output=True)
                self.assertEqual(0, changed.returncode, changed.stderr)
                self.assertNotEqual((self.root / file).read_bytes(), changed.stdout)
        self.assertEqual(before, self.hashes())
        self.assertFalse((self.tmp / "home").exists())
        # Chosen by name, as a run is; and a name it does not know is an error, not an empty list.
        self.assertEqual(["v16-narrator-held-back", "v7-open-round-left"], [name for name, *_ in self.listed("v16-lag", "v7-open")])
        unknown = self.run_script("--list", "v99")
        self.assertEqual((1, "FAIL unknown mutation v99\n"), (unknown.returncode, unknown.stdout))

    def test_what_a_mutations_run_must_fail_at_is_what_the_verdicts_tests_hold_such_a_run_to(self):
        # One table, in tools/test_load_verdict.py, where the tests of the verdict model each mutation's run and hold it to
        # exactly these checks: a check that begins to fail under such a run changes the table — and this script with it.
        self.assertEqual(verdicts.SELF_TEST, {name: expected for name, _, expected, _ in self.listed()})

    def test_every_check_a_run_must_fail_at_is_one_check_of_a_verdict(self):
        # As the verdict words it today: the start of exactly one check of some run it judges. A check reworded there is no
        # longer what --failed-exactly finds, and the mutation's run "fails elsewhere" — on staging, after a build.
        verdict_checks = []
        for report, facts, *rest in verdicts.RUNS.values():
            lines = verdicts.lv.judge(copy.deepcopy(report), copy.deepcopy(facts), copy.deepcopy(rest[0]) if rest else None).lines
            verdict_checks.append([line[5:] for line in lines if line.startswith(("ok   ", "FAIL "))])
        for name, _, expected, _ in self.listed():
            for check in expected:
                with self.subTest(mutation=name, check=check):
                    self.assertTrue([1 for checks in verdict_checks if sum(1 for text in checks if text.startswith(check)) == 1],
                                    "no verdict has exactly one check that begins so")

    def test_without_check_the_script_still_wants_its_staging_stack_first(self):
        before = self.hashes()
        result = self.run_script("v16-lag")
        self.assertEqual(2, result.returncode, result.stdout + result.stderr)
        self.assertIn("no staging stack", result.stderr)
        self.assertEqual(before, self.hashes())


if __name__ == "__main__":
    unittest.main()
