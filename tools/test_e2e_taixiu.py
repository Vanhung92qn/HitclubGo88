"""The Tài Xỉu harness's self-test lists against the harness itself (review P5.6, C-3 and C-9). e2e/run.sh
taixiu-self-test runs one mutated run per line of its list and reads the step that must fail first; a mutation the harness
knows and the list does not is a check nobody ever saw fail, and a line the harness does not know stops the self-test
half-way through, on staging. Read from the files as text: nothing is run here (the runs themselves are
`node e2e/taixiu-self-test.mjs` on a workstation, and stage.sh --taixiu-self-test on staging)."""
import pathlib
import re
import unittest

REPO = pathlib.Path(__file__).resolve().parent.parent
FLOW = (REPO / "e2e" / "taixiu-flow.mjs").read_text(encoding="utf-8")
RUN = (REPO / "e2e" / "run.sh").read_text(encoding="utf-8")
SERVER = (REPO / "deploy" / "scripts" / "taixiu-server-self-test.sh").read_text(encoding="utf-8")


def listed(text, tag):
    """The lines of a quoted here-document, split at |."""
    body = re.search(r"<< '%s'\n(.*?)\n%s\n" % (tag, tag), text, re.DOTALL)
    assert body, "no list '%s'" % tag
    return [line.split("|") for line in body.group(1).split("\n")]


def harness_mutations():
    """The keys of taixiu-flow.mjs's MUTATIONS, `none` aside."""
    body = re.search(r"\nconst MUTATIONS = \{\n(.*?)\n\};\n", FLOW, re.DOTALL)
    assert body, "taixiu-flow.mjs has no MUTATIONS"
    keys = [quoted or bare for quoted, bare in re.findall(r"^  (?:'([^']+)'|([A-Za-z0-9_]+)): ", body.group(1), re.MULTILINE)]
    assert "none" in keys
    return [key for key in keys if key != "none"]


class TaiXiuSelfTestListTests(unittest.TestCase):
    def test_every_mutation_of_the_harness_has_one_line_in_the_staging_list_and_every_line_its_mutation(self):
        specs = listed(RUN, "SPECS")
        names = [fields[0] for fields in specs]
        self.assertEqual(sorted(harness_mutations()), sorted(names))
        self.assertEqual(len(names), len(set(names)), "a mutation is listed twice")

    def test_every_line_names_a_scenario_a_sharing_and_a_step(self):
        for fields in listed(RUN, "SPECS"):
            with self.subTest(fields[0]):
                self.assertEqual(4, len(fields), fields)
                _, scenario, sharing, step = fields
                self.assertIn(scenario, ("rounds", "flows"))
                self.assertIn(sharing, ("alone", "shared"))
                # The second scenario is staging's alone (taixiu-flow.mjs readConfig refuses it shared).
                self.assertFalse(scenario == "flows" and sharing == "shared")
                self.assertTrue(step.strip() == step and len(step) > 10, step)

    def test_a_mutation_of_one_device_only_is_a_mutation_the_harness_knows(self):
        only = re.search(r"const ONLY_PLAYER_B = new Set\(\[(.*?)\]\);", FLOW)
        self.assertIsNotNone(only)
        for name in re.findall(r"'([^']+)'", only.group(1)):
            self.assertIn(name, harness_mutations())

    def test_every_hook_mutation_is_played_by_the_host_s_hooks(self):
        # A hook-* mutation changes what e2e/run.sh's hooks SAY: one the hooks do not know is a run that passes.
        hooks = RUN[RUN.index("hook_mutation=none"):RUN.index("serve_hooks() {")]
        for name in harness_mutations():
            if name.startswith("hook-"):
                with self.subTest(name):
                    self.assertRegex(hooks, r"(?m)\b%s\b" % re.escape(name))

    def test_every_mutation_the_hooks_play_is_one_the_harness_knows(self):
        # The other way round: a mutation renamed in the harness and not in the hooks leaves a branch no run reaches.
        hooks = RUN[RUN.index("hook_mutation=none"):RUN.index("serve_hooks() {")]
        played = set(re.findall(r'"\$hook_mutation" = ([a-z0-9-]+)', hooks)) | set(re.findall(r"(?m)^    ([a-z0-9-]+)\) ", hooks))
        self.assertTrue(played <= set(harness_mutations()), played - set(harness_mutations()))
        # The shared mode's ranking mutation reaches its ranking only with the marking stood in for: staging's worker may
        # not have the command, and the run would stop at its marking — the mutation's check never seen to fail.
        self.assertIn("rank-lists-own", played)
        self.assertIn("hook-mark-noop", played)

    def test_the_server_mutations_name_steps_the_staging_list_also_names_or_the_round_s_own(self):
        # Four mutations of the server; each fails at a step of round 1 — the run is the first scenario's.
        server = listed(SERVER, "MUTATIONS")
        self.assertEqual(["pay-the-loser", "rake-doubled", "rake-rate", "settle-early"], [fields[0] for fields in server])
        for name, file, program, step in server:
            with self.subTest(name):
                self.assertTrue(step.startswith("round 1"), step)
                self.assertTrue((REPO / file).is_file(), file)
                self.assertTrue(program.startswith("s/"))

    def test_the_browser_container_is_never_handed_the_local_stub_s_switch(self):
        # E2E_TAIXIU_STUB=1 swaps the browser for a model of the client (the local self-test): no run of e2e/run.sh may be
        # the model's. The harness refuses the model for any address but its own; run.sh never names the variable.
        self.assertNotIn("E2E_TAIXIU_STUB", RUN)
        self.assertIn("if (STUB !== (url.hostname === STUB_HOST))", FLOW)


if __name__ == "__main__":
    unittest.main()
