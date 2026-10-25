"""Tests of deploy/scripts/taixiu-server-self-test.sh's mutations (review P5.6, C-3): each is one sed program over one file
of the server, applied on staging in a commit that is rolled out. A program that no longer matches — the line was
reworded — changes nothing: on staging that is found after a stack was kept up and a self-test started. Here every
program is applied to this checkout's own file: it must change exactly one line, and the line it makes must be the one the
mutation is named for. Nothing is rolled out and no docker is reached: the script only lists (--list)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

from hermetic import argv, needs, needs_gnu_sed, reached, refusing

REPO = pathlib.Path(__file__).resolve().parent.parent
SCRIPT = REPO / "deploy" / "scripts" / "taixiu-server-self-test.sh"
# What each mutation's one changed line must read afterwards, and the harness step that must fail first under it
# (e2e/taixiu-flow.mjs: the step's name begins with it).
EXPECTED = {
    "pay-the-loser": ("if (side != winner)", "round 1: the database stored what the rules give"),
    "rake-doubled": ("rake = RakeOf(playerMatched, rakeBasisPoints * 2);", "round 1: the database stored what the rules give"),
    "rake-rate": ("public const int DefaultRakeBasisPoints = 400;", "round 1: played under the approved rules"),
    # The constant itself: the driver schedules with it AND hands it to the settlement's statement, which holds it on the
    # database's clock — changed at the line that schedules alone, the database says "not yet" and nothing settles early.
    "settle-early": ("public static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(3);",
                     "round 1 player A: no balance moved before its own reveal"),
}


@needs("bash", "git")
@needs_gnu_sed()
class TaiXiuServerMutationTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        # Listing reaches nothing: a docker first on PATH that refuses, and says so.
        self.path_first = refusing(os.path.join(self.tmp, "path-first"), "docker", "ssh")
        self.reached = os.path.join(self.tmp, "reached")
        self.environment = dict(os.environ, HOME=os.path.join(self.tmp, "home"), REACHED=self.reached,
                                PATH=self.path_first + os.pathsep + os.environ["PATH"])

    def listed(self):
        result = subprocess.run(argv("bash", str(SCRIPT), "--list"), capture_output=True, text=True, env=self.environment)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual("", reached(self.reached))
        return [line.split("|") for line in result.stdout.splitlines()]

    def test_the_list_is_the_four_mutations_each_with_its_file_program_and_step(self):
        mutations = self.listed()
        self.assertEqual(sorted(EXPECTED), sorted(fields[0] for fields in mutations))
        for fields in mutations:
            self.assertEqual(4, len(fields), fields)
            name, file, program, step = fields
            self.assertTrue((REPO / file).is_file(), file)
            self.assertTrue(program.startswith("s/") and program.endswith("/"), program)
            self.assertEqual(EXPECTED[name][1], step)

    def test_every_mutation_changes_exactly_one_line_of_this_checkout_into_the_line_it_is_named_for(self):
        for name, file, program, _ in self.listed():
            with self.subTest(name):
                copy = os.path.join(self.tmp, name + ".cs")
                shutil.copy(REPO / file, copy)
                before = pathlib.Path(copy).read_text(encoding="utf-8").split("\n")
                # As the script applies it on staging: sed -i "<program>" <file>.
                subprocess.run(argv("sed", "-i", program, copy), check=True, env=self.environment)
                after = pathlib.Path(copy).read_text(encoding="utf-8").split("\n")
                self.assertEqual(len(before), len(after))
                changed = [(old, new) for old, new in zip(before, after) if old != new]
                self.assertEqual(1, len(changed), "%s must change one line of %s, changed %d" % (name, file, len(changed)))
                self.assertIn(EXPECTED[name][0], changed[0][1])
                self.assertNotIn(EXPECTED[name][0], changed[0][0])

    def test_a_name_that_is_no_mutation_is_refused_before_anything_runs(self):
        result = subprocess.run(argv("bash", str(SCRIPT), "pay-the-winner"), capture_output=True, text=True, env=self.environment)
        self.assertEqual(2, result.returncode)
        self.assertIn("no mutation 'pay-the-winner'", result.stderr)
        self.assertEqual("", reached(self.reached))

    def test_without_a_staging_stack_it_stops_before_it_touches_the_checkout_or_docker(self):
        # HOME is the test's own: no ~/staging/.env there.
        before = subprocess.run(["git", "-C", str(REPO), "status", "--porcelain"], capture_output=True, text=True).stdout
        result = subprocess.run(argv("bash", str(SCRIPT), "rake-rate"), capture_output=True, text=True, env=self.environment)
        self.assertEqual(2, result.returncode)
        self.assertIn("no staging stack", result.stderr)
        self.assertEqual("", reached(self.reached))
        self.assertEqual(before, subprocess.run(["git", "-C", str(REPO), "status", "--porcelain"], capture_output=True, text=True).stdout)


if __name__ == "__main__":
    unittest.main()
