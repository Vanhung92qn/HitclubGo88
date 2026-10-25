"""The Sicbo harness's lists against the harness itself (docs/THIET-KE-SICBO.md §6). e2e/run.sh sicbo-self-test runs one
mutated run per line of its list and reads the step that must fail first: a mutation the harness knows and the list does
not is a check nobody ever saw fail; a line naming a step the harness never takes passes no run. A hook the harness asks
and run.sh does not serve is a run that stops on staging; a suite of stage.sh run.sh does not know fails after a build.
Read from the files as text: nothing is run here — a browser is not something this step has."""
import pathlib
import re
import unittest

REPO = pathlib.Path(__file__).resolve().parent.parent
FLOW = (REPO / "e2e" / "sicbo-flow.mjs").read_text(encoding="utf-8")
RUN = (REPO / "e2e" / "run.sh").read_text(encoding="utf-8")
STAGE = (REPO / "deploy" / "scripts" / "stage.sh").read_text(encoding="utf-8")


def harness_mutations():
    """The keys of sicbo-flow.mjs's MUTATIONS, `none` aside."""
    body = re.search(r"\nconst MUTATIONS = \{\n(.*?)\n\};\n", FLOW, re.DOTALL)
    assert body, "sicbo-flow.mjs has no MUTATIONS"
    keys = [quoted or bare for quoted, bare in re.findall(r"^  (?:'([^']+)'|([A-Za-z0-9_]+)): ", body.group(1), re.MULTILINE)]
    assert "none" in keys
    return [key for key in keys if key != "none"]


def listed():
    """(mutation, the step that must fail first) of run.sh's SICBO_SPECS."""
    body = re.search(r"<< 'SICBO_SPECS'\n(.*?)\nSICBO_SPECS\n", RUN, re.DOTALL)
    assert body, "run.sh has no SICBO_SPECS list"
    return [tuple(line.split("|")) for line in body.group(1).split("\n")]


def function(text, name):
    """The body of a bash function, from its line to the first line that is a lone }."""
    start = text.index("%s() {" % name)
    return text[start:text.index("\n}\n", start)]


class SicboSelfTestListTests(unittest.TestCase):
    def test_every_mutation_of_the_harness_has_one_line_and_every_line_its_mutation(self):
        names = [fields[0] for fields in listed()]
        self.assertEqual(sorted(harness_mutations()), sorted(names))
        self.assertEqual(len(names), len(set(names)), "a mutation is listed twice")
        self.assertGreaterEqual(len(names), 6)

    def test_every_line_names_a_step_the_harness_takes(self):
        # A step is built with its players' labels (and a round's number, left out of the list): every stretch of the
        # listed text between the labels must be in the harness as it is written.
        for fields in listed():
            with self.subTest(fields[0]):
                self.assertEqual(2, len(fields), fields)
                step = fields[1]
                self.assertTrue(step.strip() == step and len(step) > 10, step)
                for stretch in re.split(r"player [AB]", step):
                    if len(stretch.strip()) >= 4:
                        self.assertIn(stretch, FLOW)

    def test_every_mutation_the_harness_plays_is_one_it_knows_and_every_one_it_knows_is_played(self):
        # A mutation is played where the harness compares the run's MUTATION by name (mutate, mutateAnswer, the page
        # helpers): a name misspelt there is a mutated run that changes nothing — it fails only as "did not fail first", on
        # staging, an hour into the self-test. A hook-* mutation is played by run.sh (the test above).
        played = set(re.findall(r"mutation === '([a-z0-9-]+)'", FLOW))
        known = set(harness_mutations())
        self.assertTrue(played <= known, played - known)
        self.assertEqual({name for name in known if not name.startswith("hook-")}, played)

    def test_the_self_test_paces_its_sign_ups_under_the_hourly_limit(self):
        # 2 sign-ups a run, 30 an hour an address: past 15 runs a self-test that refused outright could never run at all.
        self.assertGreater(2 * (1 + len(harness_mutations())), 30)
        self.assertEqual(1, RUN.count("pace_signups() {"), "one pacing for every self-test")
        block = RUN[RUN.index('if [ "$mode" = sicbo-self-test ]; then'):]
        block = block[:block.index("\nfi\n")]
        self.assertIn("  signups_before\n", block)
        self.assertEqual(2, block.count("    pace_signups 2\n"), "before the baseline and before each mutated run")
        self.assertNotIn("name fewer, or run it alone", block)

    def test_every_hook_mutation_is_played_by_the_host_and_the_host_plays_no_other(self):
        hook = function(RUN, "hook_sicbo_round")
        played = set(re.findall(r"(?m)^    ([a-z0-9-]+)\) ", hook))
        wanted = {name for name in harness_mutations() if name.startswith("hook-")}
        self.assertTrue(wanted, "no hook mutation")
        self.assertEqual(wanted, played)

    def test_every_hook_the_harness_asks_is_served(self):
        asked = set(re.findall(r"op: '([a-z-]+)'", FLOW))
        self.assertEqual({"sicbo-round", "taixiu-balances"}, asked)
        served = function(RUN, "serve_hooks")
        for op in asked:
            with self.subTest(op):
                self.assertRegex(served, r"(?m)^        %s\) answer=" % re.escape(op))

    def test_the_sicbo_suites_of_staging_are_run_sh_s_and_count_their_sign_ups(self):
        self.assertIn("    sicbo-flow) printf '%s\\n' sicbo-flow \"$base\" ;;", STAGE)
        self.assertIn("    sicbo-self-test) printf '%s\\n' sicbo-self-test \"$base\" ;;", STAGE)
        self.assertIn('if [ "$mode" = sicbo-flow ]; then', RUN)
        self.assertIn('if [ "$mode" = sicbo-self-test ]; then', RUN)
        self.assertIn("    sicbo-flow) echo 2 ;;", STAGE)
        # The self-test signs two players up a run: the baseline and each mutation.
        self.assertIn("    sicbo-self-test) echo %d ;;" % (2 * (1 + len(harness_mutations()))), STAGE)
        self.assertIn('if [ "$name" = taixiu-self-test ] || [ "$name" = sicbo-self-test ]; then export E2E_SIGNUPS_BEFORE', STAGE)

    def test_game_407_is_opened_for_a_sicbo_suite_and_sicbo_flow_is_a_default_suite_its_self_test_by_name(self):
        # The owner (2026-10-12): by name only until the suite passed three runs in a row (and its self-test, 2026-10-13);
        # then a suite of every run — every client release passes Sicbo.
        self.assertRegex(STAGE, r"grep -qxE 'sicbo-flow\|sicbo-self-test'; then\n  switch_code=0\n  switch_said=\"\$\(docker exec \"\$project-worker-1\" dotnet Platform\.Worker\.dll game-switch 407 open --by stage")
        default = re.search(r"(?m)^  wanted=\((boot-to-login [^)]*)\)$", STAGE)
        self.assertIsNotNone(default)
        # Bầu Cua's suite runs after it (the lead, 2026-10-17): the list holds sicbo-flow, never its self-test.
        self.assertIn("sicbo-flow", default.group(1).split())
        self.assertNotIn("sicbo-self-test", default.group(1))


if __name__ == "__main__":
    unittest.main()
