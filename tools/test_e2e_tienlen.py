"""The Tiến Lên harness's lists against the harness itself (docs/THIET-KE-P6.md §8, V11, V12, V13, V15, V17, V39). Its
self-test (node e2e/tienlen-self-test.mjs, on a workstation: real browsers against the local stub) runs one case per
mutation of the stand-in host and reads the step that must fail first; a mutation the host knows and no case names is a
check nobody ever saw fail, a hook the harness asks that nothing answers is a run that stops on staging, and a suite of
stage.sh that names a scenario the harness does not have fails after a build. Read from the files as text: nothing is
run here — a browser is not something this step has."""
import pathlib
import re
import unittest

REPO = pathlib.Path(__file__).resolve().parent.parent
FLOW = (REPO / "e2e" / "tienlen-flow.mjs").read_text(encoding="utf-8")
HOST = (REPO / "e2e" / "stub" / "tienlen-host.mjs").read_text(encoding="utf-8")
SELF_TEST = (REPO / "e2e" / "tienlen-self-test.mjs").read_text(encoding="utf-8")
RUN = (REPO / "e2e" / "run.sh").read_text(encoding="utf-8")
STAGE = (REPO / "deploy" / "scripts" / "stage.sh").read_text(encoding="utf-8")


def host_mutations():
    """The keys of stub/tienlen-host.mjs's HOST_MUTATIONS, `none` aside."""
    body = re.search(r"\nexport const HOST_MUTATIONS = \{\n(.*?)\n\};\n", HOST, re.DOTALL)
    assert body, "stub/tienlen-host.mjs has no HOST_MUTATIONS"
    keys = [quoted or bare for quoted, bare in re.findall(r"^  (?:'([^']+)'|([A-Za-z0-9_]+)): ", body.group(1), re.MULTILINE)]
    assert "none" in keys
    return [key for key in keys if key != "none"]


def cases():
    """(mutation, the step that must fail first) of every mutated case of tienlen-self-test.mjs."""
    return [(name, single or double) for name, single, double in re.findall(
        r"\{ mutation: '([^']+)', (?:(?:books: true|scenario: '[a-z]+'), )*expect: (?:'((?:[^'\\]|\\.)*)'|\"((?:[^\"\\]|\\.)*)\") \}", SELF_TEST)]


def scenarios():
    """Each scenario of tienlen-flow.mjs and how many players it signs up."""
    body = re.search(r"\nconst SCENARIOS = \{\n(.*?)\n\};\n", FLOW, re.DOTALL)
    assert body, "tienlen-flow.mjs has no SCENARIOS"
    return {name: int(players) for name, players in re.findall(r"^  ([a-z]+): \{ seats: \d, players: (\d),", body.group(1), re.MULTILINE)}


class TienLenSelfTestListTests(unittest.TestCase):
    def test_every_mutation_of_the_host_has_one_case_and_every_case_its_mutation(self):
        names = [name for name, _ in cases()]
        self.assertEqual(sorted(host_mutations()), sorted(names))
        self.assertEqual(len(names), len(set(names)), "a mutation has two cases")
        self.assertGreaterEqual(len(names), 15)

    def test_the_mutations_the_design_names_are_all_there(self):
        # V11's and V12's lists, the part a stub can play: paid to the wrong seat, no rake, a 252 without fP, no echo of
        # cmd 5, a deal of twelve cards, a pass told as a play of no cards. V13: lr dropped, rmT counted from the join,
        # pS of a passed seat not told. V17: the refusal one character off. V15: a deal before tfeg. V39: no margin.
        for name in ("pay-wrong-seat", "rake-zero", "result-without-fp", "no-ready-echo", "deal-12-cards", "pass-as-empty-play",
                     "no-lr", "rmT-from-join", "resume-pass-forgotten", "leave-refusal-changed", "deal-during-result", "machine-early"):
            self.assertIn(name, host_mutations())

    def test_every_case_names_a_step_the_harness_has(self):
        for name, step in cases():
            with self.subTest(name):
                self.assertRegex(step, r"^round [12]: ")
                # A step's name is built with the round and the players in it: every stretch of the expected text
                # between those must be written in the harness.
                for piece in re.split(r"round \d|player [A-E]", step):
                    piece = piece.strip(" :")
                    if len(piece) > 12:
                        self.assertIn(piece, FLOW, piece)

    def test_every_mutation_is_played_by_the_host(self):
        for name in host_mutations():
            with self.subTest(name):
                self.assertRegex(HOST, r"is\('%s'\)" % re.escape(name))

    def test_what_the_harness_asks_of_the_host_is_answered_by_the_script_and_by_the_stub(self):
        asked = sorted(set(re.findall(r"op: '([a-z-]+)'", FLOW)))
        self.assertEqual(["tienlen-rounds", "tienlen-wallets"], asked)
        for op in asked:
            with self.subTest(op):
                self.assertRegex(RUN, r"(?m)^        %s\) answer=" % re.escape(op))
                self.assertIn("request.op === '%s'" % op, HOST)
        # The books are asked behind ONE switch, off unless a run turns it on: in mid-round, after a result, after leaving.
        self.assertIn("process.env.E2E_TIENLEN_HOST_BOOKS || '0'", FLOW)
        self.assertEqual(5, FLOW.count("hostHook(cfg, { op:"), "a question to the host outside the three places that ask the books")
        self.assertEqual(2, len(re.findall(r"(?m)^  if \(cfg\.books\) \{$", FLOW)))
        self.assertEqual(1, FLOW.count("  if (!cfg.books) return;"))

    def test_every_tien_len_suite_of_staging_runs_a_scenario_the_harness_has_and_counts_its_sign_ups(self):
        # stage.sh names a suite; run.sh hands its scenario to the harness, which refuses one it does not know — a typo
        # would fail on staging, after a build. And the Tài Xỉu self-test's pacing counts every sign-up of a suite.
        known = scenarios()
        self.assertEqual({"rounds": 2, "four": 5, "flows": 2}, known)
        suites = re.findall(r"(?m)^    (tienlen-flow-[a-z-]+)\) printf '%s\\n' tienlen-flow \"\$base\" (msgpack|json) books ?([a-z]*) ;;$", STAGE)
        self.assertEqual(6, len(suites), suites)
        for name, codec, scenario in suites:
            with self.subTest(name):
                self.assertTrue(name.endswith(codec))
                self.assertIn(scenario or "rounds", known)
        self.assertIn('case "$scenario" in rounds | four | flows) ;;', RUN)
        self.assertIn("    tienlen-flow-four-*) echo %d ;;" % known["four"], STAGE)
        self.assertLess(STAGE.index("tienlen-flow-four-*) echo"), STAGE.index("| tienlen-flow-*) echo 2 ;;"))

    def test_the_browser_container_is_never_handed_the_local_stub_s_switch(self):
        # E2E_TIENLEN_STUB=1 swaps the stack for the local stub and its stand-in host: no run of e2e/run.sh may be the
        # stub's. The harness refuses an address beside the stub, and a host mutation without it.
        self.assertNotIn("E2E_TIENLEN_STUB", RUN)
        self.assertNotIn("STUB_FIRST_ROUND", RUN)
        self.assertNotIn("STUB_POLL_ANSWER", RUN)
        self.assertNotIn("STUB_PUSH_AT", RUN)
        self.assertNotIn("STUB_SERVER_MUTATION", RUN[RUN.index("tienlen_flow() {"):RUN.index('if [ "$mode" = taixiu-flow ]')])
        self.assertIn("if (STUB && process.env.BASE_URL) return { error:", FLOW)
        self.assertIn("if (!STUB && stubMutation !== 'none') return { error:", FLOW)


if __name__ == "__main__":
    unittest.main()
