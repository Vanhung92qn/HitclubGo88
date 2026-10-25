"""The Bầu Cua harness's lists against the harness itself (docs/THIET-KE-BAU-CUA.md §12, step 7), as test_e2e_sicbo.py holds
Sicbo's. e2e/run.sh baucua-self-test runs one mutated run per line of its list and reads the step that must fail first: a
mutation the harness knows and the list does not is a check nobody ever saw fail; a line naming a step the harness never takes
passes no run. The harness names its steps from templates — each version's name and command numbers filled in — so a listed
step must be one of those templates, filled. A hook the harness asks and run.sh does not serve is a run that stops on staging;
a suite of stage.sh run.sh does not know fails after a build. Read from the files as text: nothing is run here."""
import pathlib
import re
import unittest

REPO = pathlib.Path(__file__).resolve().parent.parent
FLOW = (REPO / "e2e" / "baucua-flow.mjs").read_text(encoding="utf-8")
RUN = (REPO / "e2e" / "run.sh").read_text(encoding="utf-8")
STAGE = (REPO / "deploy" / "scripts" / "stage.sh").read_text(encoding="utf-8")


def harness_mutations():
    """The keys of baucua-flow.mjs's MUTATIONS, `none` aside."""
    body = re.search(r"\nconst MUTATIONS = \{\n(.*?)\n\};\n", FLOW, re.DOTALL)
    assert body, "baucua-flow.mjs has no MUTATIONS"
    keys = [quoted or bare for quoted, bare in re.findall(r"^  (?:'([^']+)'|([A-Za-z0-9_]+)): ", body.group(1), re.MULTILINE)]
    assert "none" in keys
    return [key for key in keys if key != "none"]


def listed():
    """(mutation, the step that must fail first) of run.sh's BAUCUA_SPECS."""
    body = re.search(r"<< 'BAUCUA_SPECS'\n(.*?)\nBAUCUA_SPECS\n", RUN, re.DOTALL)
    assert body, "run.sh has no BAUCUA_SPECS list"
    return [tuple(line.split("|")) for line in body.group(1).split("\n")]


def function(text, name):
    """The body of a bash function, from its line to the first line that is a lone }."""
    start = text.index("%s() {" % name)
    return text[start:text.index("\n}\n", start)]


def step_patterns():
    """Every step the harness takes, as a pattern: the template of its rec.step, each ${…} any text."""
    templates = re.findall(r"rec\.step\(`([^`]+)`", FLOW)
    assert len(templates) >= 20, templates
    return [re.compile("".join(re.escape(part) if i % 2 == 0 else ".+?"
                               for i, part in enumerate(re.split(r"(\$\{[^}]*\})", template))))
            for template in templates]


class BauCuaSelfTestListTests(unittest.TestCase):
    def test_every_mutation_of_the_harness_has_one_line_and_every_line_its_mutation(self):
        names = [fields[0] for fields in listed()]
        self.assertEqual(sorted(harness_mutations()), sorted(names))
        self.assertEqual(len(names), len(set(names)), "a mutation is listed twice")
        self.assertLessEqual(len(names), 10, "the lead, 2026-10-17: ten at most")

    def test_every_line_names_a_step_the_harness_takes_whole_and_of_a_version(self):
        patterns = step_patterns()
        for fields in listed():
            with self.subTest(fields[0]):
                self.assertEqual(2, len(fields), fields)
                step = fields[1]
                self.assertTrue(step.strip() == step and len(step) > 10, step)
                self.assertRegex(step, r"^(Lộc Thú|Classic): ")
                self.assertTrue(any(pattern.fullmatch(step) for pattern in patterns), step)

    def test_every_mutation_the_harness_plays_is_one_it_knows_and_every_one_it_knows_is_played(self):
        # A mutation is played where the harness compares the run's MUTATION by name (mutate): a name misspelt there is a
        # mutated run that changes nothing. A hook-* mutation is played by run.sh (the test below).
        played = set(re.findall(r"mutation === '([a-z0-9-]+)'", FLOW))
        known = set(harness_mutations())
        self.assertTrue(played <= known, played - known)
        self.assertEqual({name for name in known if not name.startswith("hook-")}, played)

    def test_every_hook_mutation_is_played_by_the_host_and_the_host_plays_no_other(self):
        hook = function(RUN, "hook_baucua_round")
        played = set(re.findall(r"(?m)^    ([a-z0-9-]+)\) ", hook))
        wanted = {name for name in harness_mutations() if name.startswith("hook-")}
        self.assertTrue(wanted, "no hook mutation")
        self.assertEqual(wanted, played)

    def test_every_hook_the_harness_asks_is_served_and_the_round_is_only_the_harness_players(self):
        asked = set(re.findall(r"op: '([a-z-]+)'", FLOW))
        self.assertEqual({"baucua-round", "taixiu-balances"}, asked)
        served = function(RUN, "serve_hooks")
        for op in asked:
            with self.subTest(op):
                self.assertRegex(served, r"(?m)^        %s\) answer=" % re.escape(op))
        hook = function(RUN, "hook_baucua_round")
        self.assertIn('hook_own_usernames "$1"', hook)
        self.assertIn("^(12|16)$", hook)
        self.assertIn("p.username ~ '^e2e[0-9]{9}\\$'", hook)

    def test_the_self_test_paces_its_sign_ups(self):
        block = RUN[RUN.index('if [ "$mode" = baucua-self-test ]; then'):]
        block = block[:block.index("\nfi\n")]
        self.assertIn("  signups_before\n", block)
        self.assertEqual(2, block.count("    pace_signups 2\n"), "before the baseline and before each mutated run")

    def test_the_baucua_suites_of_staging_are_run_sh_s_and_count_their_sign_ups(self):
        self.assertIn("    baucua-flow) printf '%s\\n' baucua-flow \"$base\" ;;", STAGE)
        self.assertIn("    baucua-self-test) printf '%s\\n' baucua-self-test \"$base\" ;;", STAGE)
        self.assertIn('if [ "$mode" = baucua-flow ]; then', RUN)
        self.assertIn('if [ "$mode" = baucua-self-test ]; then', RUN)
        self.assertIn("    baucua-flow) echo 2 ;;", STAGE)
        # The self-test signs two players up a run: the baseline and each mutation.
        self.assertIn("    baucua-self-test) echo %d ;;" % (2 * (1 + len(harness_mutations()))), STAGE)
        self.assertIn('if [ "$name" = baucua-self-test ]; then export E2E_SIGNUPS_BEFORE="$signups"; fi', STAGE)

    def test_games_16_and_12_are_opened_for_a_baucua_suite_the_flow_is_a_default_suite_and_its_self_test_by_name_only(self):
        # The owner's rule (2026-10-13, Sicbo's): a new flow runs by name only until it passed three staging runs in a row;
        # then it joins the default suites (2026-10-17) — its self-test never.
        self.assertRegex(STAGE, r"grep -qxE 'baucua-flow\|baucua-self-test'; then\n  for gid in 16 12; do\n")
        self.assertIn('game-switch "$gid" open --by stage --note "baucua suite"', STAGE)
        default = re.search(r"(?m)^  wanted=\((boot-to-login [^)]*)\)$", STAGE)
        self.assertIsNotNone(default)
        self.assertEqual("baucua-flow", default.group(1).split()[-1])
        self.assertNotIn("baucua-self-test", default.group(1))


if __name__ == "__main__":
    unittest.main()
