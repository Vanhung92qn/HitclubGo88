"""Tests of deploy/scripts/ci.sh and deploy/scripts/ci-record.py: CI records its result per commit, and the production gate
(deploy/scripts/stage-gate.sh) deploys only a commit whose record says PASS (review P5.6, C-4). Pinned here: a PASS needs
every step to have run, exited 0 AND said so in its own summary, with a floor of tests passed — an exit status alone, or a
summary alone, has lied before (CLAUDE.md §4); the commit's record goes when a run starts and comes back only with that
run's result, so that a PASS never outlives a later run that failed or was killed.

ci.sh is run whole in a sandbox repository, its three steps stood in for by commands that print what the real ones print
(CI_PYTHON_TESTS, CI_CADDY_SELFTEST, CI_BACKEND_TESTS): CI runs these tests on the VPS itself, where the real steps are
this very suite and production's docker."""
import ast
import importlib.util
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import time
import unittest

from hermetic import argv, needs, reached, refusing, symlink, workstation_tools

REPO = pathlib.Path(__file__).resolve().parent.parent
SCRIPTS = REPO / "deploy" / "scripts"
CLIENT = "0123456789abcdef"

spec = importlib.util.spec_from_file_location("ci_record", SCRIPTS / "ci-record.py")
ci_record = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ci_record)

# unittest's own last lines, and dotnet test's (Microsoft.Testing.Platform, several test assemblies): copied from real runs.
PYTHON_OK = "..........s..\n----------------------------------------------------------------------\nRan 215 tests in 11.776s\n\nOK (skipped=3)\n"
BACKEND_OK = (
    "Test run summary: Passed!\n"
    "  /repo/backend/tests/Platform.Api.Tests/bin/Release/net10.0/Platform.Api.Tests.dll (net10.0|x64) passed (6s 279ms)\n"
    "  /repo/backend/tests/Platform.Ledger.Tests/bin/Release/net10.0/Platform.Ledger.Tests.dll (net10.0|x64) passed (2m 13s)\n"
    "\n"
    "  total: 1105\n  failed: 0\n  succeeded: 1104\n  skipped: 1\n  duration: 2m 45s 993ms\n")


def python_log(ran=215, verdict="OK", detail="skipped=3"):
    return "....\n%s\nRan %d tests in 1.000s\n\n%s%s\n" % ("-" * 70, ran, verdict, " (%s)" % detail if detail else "")


def backend_log(total=1105, failed=0, succeeded=1104, skipped=1, verdict="Passed!", named=()):
    """dotnet test's last lines; `named`: the tests it says it skipped, as it prints each above its summary — its name, the
    reason it was given, the assembly (copied from a real run)."""
    skips = "".join("skipped %s\n  Performance baseline, not a CI check: runs only with X=1.\n"
                    "  from /repo/backend/tests/T/bin/Release/net10.0/T.dll (net10.0|x64)\n" % name for name in named)
    return ("%sTest run summary: %s\n  /repo/x.dll (net10.0|x64) passed (1s)\n\n  total: %d\n  failed: %d\n  succeeded: %d\n  skipped: %d\n"
            "  duration: 1s\n" % (skips, verdict, total, failed, succeeded, skipped))


# A test CI failed once on the VPS, as dotnet test names it (b76f2fe), and the assembly it is in, in the test container.
FLAKY = "Platform.GameHost.Tests.LoadGeneratorTests.The_clients_pause_is_spread_at_random_so_a_drained_host_gets_no_storm_of_reconnects"
GAMEHOST_DLL = "/repo/backend/tests/Platform.GameHost.Tests/bin/Release/net10.0/Platform.GameHost.Tests.dll"


def failed_backend_log(*names, total=1105, skipped=1, counted=None):
    """dotnet test's last lines when it failed tests: each named with its time, its assembly on the next line, its message
    (copied from a real run); `counted`: the failures its summary counts, when not as many as it names."""
    failures = "".join("failed %s (2s 719ms)\n  from %s (net10.0|x64)\n  Assert.Empty() Failure: Collection was not empty\n"
                       % (name, GAMEHOST_DLL) for name in names)
    failed = len(names) if counted is None else counted
    return ("%sTest run summary: Failed!\n  %s (net10.0|x64) failed with %d error(s) (6m 49s)\n\n  total: %d\n  failed: %d\n"
            "  succeeded: %d\n  skipped: %d\n  duration: 7m\n" % (failures, GAMEHOST_DLL, failed, total, failed, total - failed - skipped, skipped))


def retry_log(*runs):
    """The retry step's output: each (test, exit status, tests run, failed) between the marks ci-record.py --retry writes,
    xUnit's own runner's summary inside (copied from a real run)."""
    return "".join("ci-retry: begin %s\nxUnit.net v3 In-Process Runner v4.0.1 (64-bit .NET 10.0.11)\n=== TEST EXECUTION SUMMARY ===\n"
                   "   Platform.GameHost.Tests  Total: %d, Errors: 0, Failed: %d, Skipped: 0, Not Run: 0, Time: 2.033s\n"
                   "ci-retry: end %s %d\n" % (test, ran, failed, test, status) for test, status, ran, failed in runs)


def opt_in_test(method, variable):
    """A test that runs only when asked, as the backend writes them: a [Fact] whose first statement is the gate."""
    return ('    [Fact]\n    public async Task %s()\n    {\n        if (Environment.GetEnvironmentVariable("%s") != "1")\n        {\n'
            '            Assert.Skip("A measurement, not a CI check: runs only with %s=1, on a machine doing nothing else.");\n        }\n\n'
            '        await Task.Yield();\n    }\n\n' % (method, variable, variable))


def opt_in_theory(method, variable, rows, fed_by="InlineData"):
    """A measurement that is a theory: one gate, and a test — skipped by its own name — for each row."""
    attributes = "".join("    [%s(%s)]\n" % (fed_by, row) for row in rows)
    return ('    [Theory]\n%s    public async Task %s(int positions)\n    {\n        if (Environment.GetEnvironmentVariable("%s") != "1")\n        {\n'
            '            Assert.Skip("A measurement, not a CI check: runs only with %s=1, on a machine doing nothing else.");\n        }\n\n'
            '        await Task.Yield();\n    }\n\n' % (attributes, method, variable, variable))


def test_class(namespace, name, body):
    return "using Xunit;\n\nnamespace %s;\n\npublic sealed class %s(PostgresFixture fixture)\n{\n%s}\n" % (namespace, name, body)


def write_backend_tests(checkout, **files):
    """backend/tests of a sandbox checkout: {"Project/Path/File": source}."""
    for name, text in files.items():
        path = pathlib.Path(checkout, "backend", "tests", name + ".cs")
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n")


# The one measurement the checkout of BACKEND_OK's run had, skipped there on purpose: with it a sandbox checkout defines
# what that run skipped, as the real one did.
LEDGER_BENCH = {"Platform.Ledger.Tests/Performance/LedgerBenchmarkTests": test_class(
    "Platform.Ledger.Tests.Performance", "LedgerBenchmarkTests", opt_in_test("Transfer_and_settlement_throughput_and_latency", "LEDGER_BENCH"))}


class CiRecordTests(unittest.TestCase):
    """ci-record.py alone: what it reads out of the steps' logs, and what it takes for a PASS."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.logs = os.path.join(self.tmp, "logs")
        self.results = os.path.join(self.tmp, "ci-results")
        os.makedirs(self.logs)
        self.commit = "c" * 40
        # The script in a checkout of its own, as ci.sh runs it: the tests it holds a run to are that checkout's
        # (tools/test_*.py beside it) — none here, until a test writes some.
        self.checkout = pathlib.Path(self.tmp, "checkout")
        self.script = self.checkout / "deploy" / "scripts" / "ci-record.py"
        self.script.parent.mkdir(parents=True)
        shutil.copy(SCRIPTS / "ci-record.py", self.script)
        # And the backend's tests it holds a run to are that checkout's too (backend/tests): the one measurement here.
        write_backend_tests(self.checkout, **LEDGER_BENCH)

    def step(self, name, status, text=""):
        pathlib.Path(self.logs, name + ".log").write_text(text, encoding="utf-8", newline="\n")
        pathlib.Path(self.logs, name + ".status").write_text("%d\n" % status, newline="\n")

    def tools(self, **files):
        """The checkout's tools/: each file written as given."""
        tools = self.checkout / "tools"
        tools.mkdir(exist_ok=True)
        for name, text in files.items():
            (tools / (name + ".py")).write_text(text, encoding="utf-8", newline="\n")

    def record(self):
        """Runs the record's main on the logs; (exit code, the record written — a dict — and its raw line)."""
        code = subprocess.run([sys.executable, "-B", str(self.script), self.results, self.commit, self.logs],
                              capture_output=True, text=True)
        raw = pathlib.Path(self.results, self.commit + ".json").read_text(encoding="utf-8")
        import json
        return code, json.loads(raw), raw

    def green(self):
        self.step("python", 0, PYTHON_OK)
        self.step("caddy", 0, "caddy-selftest: PASS\n")
        self.step("backend", 0, BACKEND_OK)

    def test_three_green_steps_are_a_pass_recorded_with_their_counts_the_verdict_first(self):
        self.green()
        code, record, raw = self.record()
        self.assertEqual(0, code.returncode, code.stderr)
        # The gate reads the record's first bytes (stage-gate.sh).
        self.assertTrue(raw.startswith('{"commit":"%s","ci":"PASS",' % self.commit), raw)
        self.assertTrue(raw.endswith("\n") and raw.count("\n") == 1)
        self.assertEqual({"status": 0, "ran": 215, "failed": 0, "skipped": 3}, record["python"])
        self.assertEqual({"status": 0, "total": 1105, "failed": 0, "succeeded": 1104, "skipped": 1}, record["backend"])
        self.assertEqual({"status": 0}, record["caddy"])
        self.assertNotIn("why", record)
        self.assertIn("ci: PASS %s" % self.commit, code.stdout)
        self.assertEqual([self.commit + ".json"], os.listdir(self.results))

    def assert_fail(self, *reasons):
        code, record, raw = self.record()
        self.assertEqual(1, code.returncode)
        self.assertTrue(raw.startswith('{"commit":"%s","ci":"FAIL",' % self.commit), raw)
        for reason in reasons:
            self.assertTrue(any(reason in why for why in record["why"]), (reason, record["why"]))
        self.assertIn("ci: FAIL", code.stderr)
        return record

    def test_a_step_that_exited_non_zero_fails_whatever_its_summary_says(self):
        self.green()
        self.step("backend", 1, BACKEND_OK)
        self.assert_fail("the backend tests exited 1")
        self.green()
        self.step("python", 1, PYTHON_OK)
        self.assert_fail("the Python tests exited 1")
        self.green()
        self.step("caddy", 3)
        self.assert_fail("the Caddyfile self-test exited 3")

    def test_an_exit_0_whose_summary_says_failed_fails(self):
        # `| tail` made a red run exit 0 once: the summary is asked too.
        self.green()
        self.step("backend", 0, backend_log(failed=2, succeeded=1102, verdict="Failed!"))
        self.assert_fail("the backend tests failed (2)")
        self.green()
        self.step("python", 0, python_log(verdict="FAILED", detail="failures=1, errors=1, skipped=3"))
        self.assert_fail("the Python tests failed (2)")

    def test_an_exit_0_with_no_summary_fails(self):
        # dotnet test outside backend/ ran 0 tests and exited 0; unittest that found nothing says "NO TESTS RAN".
        self.green()
        self.step("backend", 0, "Build succeeded.\n")
        self.assert_fail("the backend tests left no summary")
        self.green()
        self.step("python", 0, "\n----------------------------------------------------------------------\nRan 0 tests in 0.000s\n\nNO TESTS RAN\n")
        self.assert_fail("the Python tests left no summary")

    def test_fewer_tests_passed_than_the_floor_fails_an_empty_or_skipped_run_cannot_pass(self):
        # This very machine without a database: 1,105 tests, 402 of them skipped, exit 0, "Passed!".
        self.green()
        self.step("backend", 0, backend_log(succeeded=703, skipped=402))
        # Told by what it is — the database tests skipped themselves — before the floor of tests passed is even asked (G-3).
        record = self.assert_fail("402 backend tests were skipped: more than the 1 this checkout defines as opt-in measurements")
        self.assertEqual(402, record["backend"]["skipped"])
        self.green()
        # (No more skipped than the machine may skip: a run that skipped more fails at that, whatever passed.)
        self.step("python", 0, python_log(ran=ci_record.MIN_PYTHON_PASSED + 2, detail="skipped=3"))
        self.assert_fail("only %d Python tests passed (%d ran, 3 skipped)" % (ci_record.MIN_PYTHON_PASSED - 1, ci_record.MIN_PYTHON_PASSED + 2))
        # The floors themselves: one test fewer than each fails, the floor passes.
        self.green()
        self.step("backend", 0, backend_log(total=ci_record.MIN_BACKEND_PASSED, succeeded=ci_record.MIN_BACKEND_PASSED - 1, skipped=1))
        self.assert_fail("fewer than the floor")
        self.step("backend", 0, backend_log(total=ci_record.MIN_BACKEND_PASSED, succeeded=ci_record.MIN_BACKEND_PASSED, skipped=0))
        self.step("python", 0, python_log(ran=ci_record.MIN_PYTHON_PASSED, detail=""))
        self.assertEqual(0, self.record()[0].returncode)
        self.step("python", 0, python_log(ran=ci_record.MIN_PYTHON_PASSED - 1, detail=""))
        self.assert_fail("fewer than the floor")

    def test_more_python_tests_skipped_than_this_machine_may_skip_fails_however_many_passed(self):
        # The suite skips by design where a tool is missing — a workstation (tools/hermetic.py). The same helper deciding
        # wrongly on the CI machine hides the tests it guards: 600 ran, 150 skipped, 450 passed — over any floor of tests
        # passed that is not raised with every test written.
        self.green()
        self.step("python", 0, python_log(ran=600, detail="skipped=150"))
        record = self.assert_fail("150 Python tests were skipped: more than the %d this machine may skip" % ci_record.MAX_PYTHON_SKIPPED)
        self.assertEqual(150, record["python"]["skipped"])
        # The allowance itself: one more is a FAIL, the allowance and fewer pass.
        self.step("python", 0, python_log(ran=600, detail="skipped=%d" % (ci_record.MAX_PYTHON_SKIPPED + 1)))
        self.assert_fail("%d Python tests were skipped" % (ci_record.MAX_PYTHON_SKIPPED + 1))
        self.step("python", 0, python_log(ran=600, detail="skipped=%d" % ci_record.MAX_PYTHON_SKIPPED))
        code, record, _ = self.record()
        self.assertEqual(0, code.returncode, code.stderr)
        self.assertEqual(ci_record.MAX_PYTHON_SKIPPED, record["floors"]["pythonSkipped"])
        self.step("python", 0, python_log(ran=600, detail=""))
        self.assertEqual(0, self.record()[0].returncode)

    def test_a_run_of_fewer_python_tests_than_the_checkout_defines_fails(self):
        # The floor that follows every test written, with nobody to raise it: what tools/test_*.py of the checkout define.
        many = "import unittest\n\n\nclass ManyTests(unittest.TestCase):\n" + "".join("    def test_%03d(self):\n        pass\n\n" % n for n in range(450))
        self.tools(test_many=many)
        self.green()
        self.step("python", 0, python_log(ran=449, detail=""))
        record = self.assert_fail("only 449 Python tests ran: fewer than the 450 this checkout defines")
        self.assertEqual(450, record["floors"]["pythonDefined"])
        self.step("python", 0, python_log(ran=450, detail=""))
        self.assertEqual(0, self.record()[0].returncode)
        # More than defined is no failure: a test inherited by two classes runs twice.
        self.step("python", 0, python_log(ran=470, detail="skipped=3"))
        self.assertEqual(0, self.record()[0].returncode)
        # A skipped test was run, as unittest counts: the skips are held to their own allowance, not twice.
        self.step("python", 0, python_log(ran=450, detail="skipped=3"))
        self.assertEqual(0, self.record()[0].returncode)

    def test_the_tests_a_checkout_defines_are_the_test_methods_of_its_test_files_top_level_classes(self):
        self.tools(
            test_one=("import unittest\n\n\nclass A(unittest.TestCase):\n    def test_a(self):\n        pass\n\n"
                      "    async def test_b(self):\n        pass\n\n    def testC(self):\n        pass\n\n"
                      "    def helper(self):\n        pass\n\n    def tests_are_not_named_so(self):\n        pass\n"),
            # What unittest's loader does not collect is not counted: a function of the module, a class made inside a
            # function (a fixture of a test), the text of a test file written by a test.
            test_two=("import unittest\n\n\ndef test_of_the_module():\n    pass\n\n\nclass B(unittest.TestCase):\n"
                      "    def test_d(self):\n        class Inner(unittest.TestCase):\n            def test_inner(self):\n                pass\n"
                      "        text = \"\"\"\nclass Written(unittest.TestCase):\n    def test_written(self):\n        pass\n\"\"\"\n"),
            # Not a test file by its name: unittest discovers test_*.py.
            helper="import unittest\n\n\nclass C(unittest.TestCase):\n    def test_e(self):\n        pass\n",
            a_test="import unittest\n\n\nclass D(unittest.TestCase):\n    def test_f(self):\n        pass\n")
        self.assertEqual((5, []), ci_record.defined_tests(self.checkout / "tools"))
        # No tools/ at all (a checkout of before them, a sandbox): nothing defined, nothing to hold a run to.
        self.assertEqual((0, []), ci_record.defined_tests(self.checkout / "nowhere"))
        # A file that cannot be read as Python is named, not skipped over: the run is held to tests nobody could count.
        self.tools(test_broken="class Broken(:\n")
        self.assertEqual((5, ["test_broken.py"]), ci_record.defined_tests(self.checkout / "tools"))
        self.green()
        self.step("python", 0, python_log(ran=215, detail=""))
        self.assert_fail("the tests of tools/test_broken.py cannot be counted")

    def test_this_checkout_defines_no_more_tests_than_unittest_finds_in_it(self):
        # The count is read from the source, never by running a checkout's code to write its own record. Here it is held
        # to the loader's: a class of tests nobody collects — a mixin no test class uses, a helper with a method named
        # test... — would make every CI run of the commit FAIL as "fewer tests ran than defined"; found here first.
        defined, unread = ci_record.defined_tests(REPO / "tools")
        self.assertEqual([], unread)
        found = unittest.TestLoader().discover(str(REPO / "tools"), "test_*.py").countTestCases()
        self.assertGreater(defined, ci_record.MIN_PYTHON_PASSED)
        self.assertLessEqual(defined, found)

    def test_the_skips_the_ci_machine_is_allowed_are_the_tests_that_ask_for_a_real_client_build(self):
        # MAX_PYTHON_SKIPPED is not a number to raise when CI turns red: it is the count of the tests that ask for what
        # the CI machine has not — a finished client build (tools/test_client_release.py, REAL_BUILD). Read here from the
        # decorators themselves: a test added under one of them changes this count, and the allowance with it, knowingly.
        asking = 0
        for path in sorted((REPO / "tools").glob("test_*.py")):
            source = path.read_text(encoding="utf-8")
            for node in ast.parse(source).body:
                if not isinstance(node, ast.ClassDef):
                    continue
                tests = [item for item in node.body if isinstance(item, (ast.FunctionDef, ast.AsyncFunctionDef)) and item.name.startswith("test")]
                whole = any("REAL_BUILD" in ast.get_source_segment(source, decorator) for decorator in node.decorator_list)
                asking += sum(1 for test in tests
                              if whole or any("REAL_BUILD" in ast.get_source_segment(source, decorator) for decorator in test.decorator_list))
        self.assertEqual(asking, ci_record.MAX_PYTHON_SKIPPED)
        self.assertEqual(3, asking)

    # --- the backend's skips and its floor, from the checkout's own sources (G-3) --------------------------------------
    def test_more_backend_tests_skipped_than_the_checkout_has_opt_in_measurements_fails_however_many_passed(self):
        # The backend's tests skip themselves in two ways: a measurement that runs only when asked (an environment gate),
        # and — on a machine without a database — every database test. CI's machine has the database: one skip more than
        # the measurements the checkout defines is a test that did not run, under any floor of tests passed.
        write_backend_tests(self.checkout, **{"Platform.GameHost.Tests/Bench": test_class(
            "Platform.GameHost.Tests", "Bench", opt_in_test("A_herd", "BALANCE_BENCH") + opt_in_test("A_herd_as_a_host_meets_it", "BALANCE_BENCH_HERD"))})
        self.green()
        self.step("backend", 0, backend_log(total=2000, succeeded=1996, skipped=4))
        record = self.assert_fail("4 backend tests were skipped: more than the 3 this checkout defines as opt-in measurements")
        self.assertEqual(3, record["floors"]["backendOptIn"])
        self.step("backend", 0, backend_log(total=2000, succeeded=1997, skipped=3))
        self.assertEqual(0, self.record()[0].returncode)
        # Fewer is no failure: a measurement asked for ran.
        self.step("backend", 0, backend_log(total=2000, succeeded=2000, skipped=0))
        self.assertEqual(0, self.record()[0].returncode)

    def test_a_measurement_that_is_a_theory_is_as_many_skips_as_it_has_rows(self):
        # One gate, three rows: dotnet test skips three tests, each named after the method with its arguments. Counted as
        # one, a checkout that broke nothing failed its CI (the narrator's benchmark, 2026-10-10: a [Theory] of three).
        write_backend_tests(self.checkout, **{"Platform.GameHost.Tests/Bench": test_class(
            "Platform.GameHost.Tests", "Bench", opt_in_test("A_herd", "BALANCE_BENCH")
            + opt_in_theory("A_close_of_many_positions", "NARRATOR_BENCH", ("1_000", "10_000", "46_000")))})
        rows = ["Platform.GameHost.Tests.Bench.A_close_of_many_positions(positions: %d)" % positions for positions in (1000, 10000, 46000)]
        named = ["Platform.Ledger.Tests.Performance.LedgerBenchmarkTests.Transfer_and_settlement_throughput_and_latency", "Platform.GameHost.Tests.Bench.A_herd"] + rows
        self.green()
        self.step("backend", 0, backend_log(total=2000, succeeded=1995, skipped=5, named=named))
        code, record, _ = self.record()
        self.assertEqual(0, code.returncode, code.stderr)
        self.assertEqual((5, 5), (record["floors"]["backendOptIn"], record["backendSkips"]["named"]))
        # One skip more than its rows and the two facts is still a test that did not run.
        self.step("backend", 0, backend_log(total=2000, succeeded=1994, skipped=6))
        self.assert_fail("6 backend tests were skipped: more than the 5 this checkout defines as opt-in measurements")
        defined, opt_in, unread = ci_record.backend_tests(self.checkout / "backend" / "tests")
        self.assertEqual(3, opt_in.count("Platform.GameHost.Tests.Bench.A_close_of_many_positions"))
        self.assertEqual((5, []), (len(opt_in), unread))

    def test_a_measurement_whose_rows_cannot_be_counted_from_its_source_is_no_pass(self):
        # A gated theory fed by a member or a class: how many tests it skips is not in the text. Said, and failed — the
        # cap on skips would otherwise be a guess.
        for fed_by, row in (("MemberData", "nameof(Cases)"), ("ClassData", "typeof(Cases)")):
            with self.subTest(fed_by=fed_by):
                write_backend_tests(self.checkout, **{"Platform.GameHost.Tests/Bench": test_class(
                    "Platform.GameHost.Tests", "Bench", opt_in_theory("A_close_of_many_positions", "NARRATOR_BENCH", (row,), fed_by=fed_by))})
                _, _, unread = ci_record.backend_tests(self.checkout / "backend" / "tests")
                self.assertEqual(["Platform.GameHost.Tests/Bench.cs (the opt-in measurement A_close_of_many_positions is a theory fed by %s: its rows "
                                  "cannot be counted from the source - give it [InlineData] rows)" % fed_by], unread)
                self.green()
                self.step("backend", 0, backend_log(total=2000, succeeded=1998, skipped=2))
                self.assert_fail("the backend tests of backend/tests/Platform.GameHost.Tests/Bench.cs (the opt-in measurement A_close_of_many_positions")

    def test_a_backend_test_named_as_skipped_that_is_no_opt_in_measurement_fails_within_the_count_too(self):
        # dotnet test names each test it skipped, above its summary. Three skipped, three measurements defined — and one of
        # the three skipped is a test of the ledger, a measurement having run in its place: the count alone would pass it.
        write_backend_tests(self.checkout, **{"Platform.GameHost.Tests/Bench": test_class(
            "Platform.GameHost.Tests", "Bench", opt_in_test("A_herd", "BALANCE_BENCH") + opt_in_test("A_herd_as_a_host_meets_it", "BALANCE_BENCH_HERD"))})
        measurements = ["Platform.Ledger.Tests.Performance.LedgerBenchmarkTests.Transfer_and_settlement_throughput_and_latency",
                        "Platform.GameHost.Tests.Bench.A_herd", "Platform.GameHost.Tests.Bench.A_herd_as_a_host_meets_it"]
        self.green()
        self.step("backend", 0, backend_log(total=2000, succeeded=1997, skipped=3, named=measurements))
        code, record, _ = self.record()
        self.assertEqual(0, code.returncode, code.stderr)
        self.assertEqual(3, record["backendSkips"]["named"])
        self.step("backend", 0, backend_log(total=2000, succeeded=1997, skipped=3,
                                            named=measurements[:2] + ["Platform.Ledger.Tests.Correctness.PostingTests.A_transfer_moves_coins"]))
        self.assert_fail("a backend test was skipped that is no opt-in measurement of this checkout: "
                         "Platform.Ledger.Tests.Correctness.PostingTests.A_transfer_moves_coins")
        # A row of a theory is named with its arguments: it is that theory's.
        self.step("backend", 0, backend_log(total=2000, succeeded=1999, skipped=1, named=["Platform.GameHost.Tests.Bench.A_herd(asks: 10000)"]))
        code, record, _ = self.record()
        self.assertEqual((0, 1), (code.returncode, record["backendSkips"]["named"]))
        self.step("backend", 0, backend_log(total=2000, succeeded=1999, skipped=1, named=["Platform.GameHost.Tests.Bench.Another(asks: 10000)"]))
        self.assert_fail("is no opt-in measurement of this checkout: Platform.GameHost.Tests.Bench.Another")
        # A log that names none of its skips (another reporter) is held to the count alone, and the record says so.
        self.step("backend", 0, backend_log(total=2000, succeeded=1997, skipped=3))
        code, record, _ = self.record()
        self.assertEqual((0, 0), (code.returncode, record["backendSkips"]["named"]))

    def test_a_run_of_fewer_backend_tests_than_the_sources_define_at_the_least_fails(self):
        # A floor that follows the tests written: a [Fact] is one test, a row of [InlineData] one, a [MemberData] one at
        # the least. 1,200 of them here (and the measurement): a run of 1,200 stopped short of one.
        many = "".join("    [Fact]\n    public void Fact_%04d()\n    {\n    }\n\n" % n for n in range(700))
        many += "    [Theory]\n" + "".join("    [InlineData(%d)]\n" % n for n in range(498)) + "    [InlineData]\n"
        many += "    public void Rows(params int[] n)\n    {\n    }\n\n"
        many += "    [Theory]\n    [MemberData(nameof(Cases))]\n    public void Cases_of(int n)\n    {\n    }\n"
        write_backend_tests(self.checkout, **{"Platform.Core.Tests/Many": test_class("Platform.Core.Tests", "Many", many)})
        self.green()
        self.step("backend", 0, backend_log(total=1200, succeeded=1199, skipped=1))
        record = self.assert_fail("only 1200 backend tests ran: fewer than the 1201 this checkout's sources define at the least")
        self.assertEqual(1201, record["floors"]["backendDefined"])
        self.step("backend", 0, backend_log(total=1201, succeeded=1200, skipped=1))
        self.assertEqual(0, self.record()[0].returncode)
        # More is the rule: a [MemberData] has many rows.
        self.step("backend", 0, backend_log(total=1500, succeeded=1499, skipped=1))
        self.assertEqual(0, self.record()[0].returncode)

    def test_what_the_backends_sources_define_is_read_from_their_attributes_and_their_gates(self):
        source = test_class("Platform.Api.Tests.Lobby", "Sample",
                            "    [Fact]\n    public void One()\n    {\n    }\n\n"
                            "    [Fact(Timeout = 5000)]\n    public async Task Two()\n    {\n        await Task.Yield();\n    }\n\n"
                            "    // [Fact]\n    /// [Fact] in a comment is no test\n    public void Helper()\n    {\n        var text = \"[Fact]\";\n    }\n\n"
                            "    [Theory]\n    [InlineData(1)]\n    [InlineData(2, \"x\")]\n    public void Rows(int n, string s = \"\")\n    {\n    }\n\n"
                            "    [Theory]\n    [MemberData(nameof(Cases))]\n    [MemberData(nameof(More))]\n    public void Members(int n)\n    {\n    }\n\n"
                            "    [Theory]\n    [ClassData(typeof(Cases))]\n    public void Classes(int n)\n    {\n    }\n\n"
                            + opt_in_test("A_measurement", "SAMPLE_BENCH")
                            # A skip that is no opt-in gate: the fixture's, on a machine without a database.
                            + "    public void Create()\n    {\n        if (_admin is null)\n        {\n            Assert.Skip(\"No PostgreSQL configured.\");\n        }\n    }\n")
        # The gate written on one line, as a formatter may leave it — and one asked for by a word of its own, not "1".
        one_line = test_class("Platform.Core.Tests", "Tight",
                              "    [Fact]\n    public void Tight_measurement()\n    {\n"
                              "        if (Environment.GetEnvironmentVariable(\"TIGHT\") != \"1\") { Assert.Skip(\"not a CI check\"); }\n    }\n\n"
                              "    [Fact]\n    public void Asked_for_by_a_word()\n    {\n"
                              "        if (Environment.GetEnvironmentVariable(\"TIGHT\") != \"keeper\")\n        {\n"
                              "            Assert.Skip(\"not a CI check: runs only with TIGHT=keeper\");\n        }\n    }\n")
        write_backend_tests(self.checkout, **{"Platform.Api.Tests/Lobby/Sample": source, "Platform.Core.Tests/Tight": one_line,
                                              # Built output and intermediate files are no sources.
                                              "Platform.Api.Tests/bin/Release/Generated": source, "Platform.Api.Tests/obj/Generated": source})
        defined, opt_in, unread = ci_record.backend_tests(self.checkout / "backend" / "tests")
        # 2 facts + 2 rows + 2 member data + 1 class data + the measurement here; the two tight ones; and LedgerBenchmarkTests'.
        self.assertEqual((8 + 2 + 1, []), (defined, unread))
        self.assertEqual(["Platform.Api.Tests.Lobby.Sample.A_measurement", "Platform.Core.Tests.Tight.Asked_for_by_a_word",
                          "Platform.Core.Tests.Tight.Tight_measurement",
                          "Platform.Ledger.Tests.Performance.LedgerBenchmarkTests.Transfer_and_settlement_throughput_and_latency"], sorted(opt_in))
        # No backend/tests at all (a sandbox, a checkout of before them): nothing defined, nothing to hold a run to.
        self.assertEqual((0, [], []), ci_record.backend_tests(self.checkout / "nowhere"))
        # A source that cannot be read as text is named, not passed over: the run is held to tests nobody could count.
        broken = self.checkout / "backend" / "tests" / "Platform.Core.Tests" / "Broken.cs"
        broken.write_bytes(b"    [Fact]\n    public void \xff\xfe()\n")
        self.assertEqual((11, ["Platform.Core.Tests/Broken.cs"]), ci_record.backend_tests(self.checkout / "backend" / "tests")[::2])
        self.green()
        self.step("backend", 0, backend_log(total=2000, succeeded=1999, skipped=1))
        self.assert_fail("the backend tests of backend/tests/Platform.Core.Tests/Broken.cs cannot be counted")

    def test_this_checkouts_opt_in_measurements_are_each_a_fact_or_a_theory_of_inline_rows_behind_its_own_gate(self):
        # What ci-record.py counts must be what dotnet test skips: one test for a [Fact]'s gate, one for each [InlineData]
        # row of a [Theory]'s. A gate in a helper two tests call skips more tests than it is counted for — and CI fails on
        # a commit that broke nothing. Found here first, where the gate is written.
        defined, opt_in, unread = ci_record.backend_tests(REPO / "backend" / "tests")
        self.assertEqual([], unread)
        self.assertGreater(defined, ci_record.MIN_BACKEND_PASSED)
        gates = 0
        for path in sorted((REPO / "backend" / "tests").rglob("*.cs")):
            if {"bin", "obj"} & set(path.relative_to(REPO).parts):
                continue
            source = path.read_text(encoding="utf-8")
            for gate in re.finditer(r"Assert\.Skip\(", source):
                before = source[:gate.start()]
                signature = list(re.finditer(r"(?m)^((?:    \[[^\n]*\]\n)*)    public [^\n(]* (\w+)\(", before))
                if "GetEnvironmentVariable" not in before[before.rindex("\n    {"):]:
                    continue  # the fixture's skip: no environment gate above it in its method
                attributes = signature[-1].group(1).split() if signature else []
                # Its own: a [Fact], or a [Theory] every row of which is written out.
                rows = [attribute for attribute in attributes if attribute.startswith("[InlineData(")]
                self.assertTrue(attributes == ["[Fact]"] or (attributes[:1] == ["[Theory]"] and rows and len(rows) == len(attributes) - 1),
                                "%s: the gate before %r is not a [Fact]'s own, nor a [Theory]'s of [InlineData] rows: %s"
                                % (path.name, source[gate.start():gate.start() + 60], attributes))
                gates += max(len(rows), 1)
                self.assertIn("not a CI check", source[gate.start():gate.start() + 200])
        # Two spellings of "an opt-in measurement", counted apart, agree.
        self.assertEqual(gates, len(opt_in))
        self.assertGreater(gates, 0)

    # --- the retry: a safety net, never a hiding place -------------------------------------------------------------------
    def test_a_backend_test_that_failed_and_passed_retried_alone_is_a_pass_that_names_it(self):
        self.green()
        self.step("backend", 2, failed_backend_log(FLAKY))
        self.step("retry", 0, retry_log((FLAKY, 0, 1, 0)))
        code, record, raw = self.record()
        self.assertEqual(0, code.returncode, code.stderr)
        self.assertTrue(raw.startswith('{"commit":"%s","ci":"PASS",' % self.commit), raw)
        # Named in the record and in the summary line; the first run's own failure stays in its counts.
        self.assertEqual([FLAKY], record["retried"])
        self.assertEqual({"status": 2, "total": 1105, "failed": 1, "succeeded": 1103, "skipped": 1}, record["backend"])
        self.assertIn("RETRIED alone and passed: " + FLAKY, code.stdout)
        # A run that needed none says nothing of it.
        self.green()
        self.step("retry", 0, retry_log((FLAKY, 0, 1, 0)))
        code, record, _ = self.record()
        self.assertEqual(0, code.returncode, code.stderr)
        self.assertNotIn("retried", record)
        self.assertNotIn("RETRIED", code.stdout)

    def test_a_backend_test_that_fails_again_alone_or_does_not_run_fails_ci(self):
        self.green()
        self.step("backend", 2, failed_backend_log(FLAKY))
        for runs, said in ((((FLAKY, 1, 1, 1),), "its retry exited 1"),
                           # xUnit's runner exits 0 when its filter matched nothing: a retry that ran no test passed nothing.
                           (((FLAKY, 0, 0, 0),), "its retry ran 0"),
                           ((), "it was not retried")):
            with self.subTest(said=said):
                self.step("retry", 1 if runs and runs[0][1] else 0, retry_log(*runs))
                record = self.assert_fail("the backend tests exited 2; retried alone, they failed again: %s (%s" % (FLAKY, said))
                self.assertEqual([FLAKY], record["retried"])
        # No retry step at all: the first run's failure, as before.
        pathlib.Path(self.logs, "retry.log").unlink()
        pathlib.Path(self.logs, "retry.status").unlink()
        self.assert_fail("the backend tests exited 2")

    def test_only_a_run_that_failed_a_few_tests_each_named_is_retried_and_each_alone(self):
        def retry(log, status=2):
            self.step("backend", status, log)
            return subprocess.run([sys.executable, "-B", str(self.script), "--retry", self.logs], capture_output=True, text=True)

        two = retry(failed_backend_log(FLAKY, FLAKY.replace("spread", "spread2") + "(json: True)"))
        self.assertEqual(0, two.returncode, two.stderr)
        # One dotnet a test, its theory rows under its method, between the marks the record reads.
        runs = [line for line in two.stdout.splitlines() if " dotnet " in line]
        self.assertEqual(2, len(runs))
        self.assertIn("dotnet %s -noColor -method %s; echo \"ci-retry: end %s $?\"" % (GAMEHOST_DLL, FLAKY, FLAKY), runs[0])
        self.assertIn("-method %s;" % FLAKY.replace("spread", "spread2"), runs[1])
        for log, said in ((failed_backend_log(FLAKY, counted=2), "failed 2 tests and named 1"),
                          (failed_backend_log(*("%s%d" % (FLAKY, n) for n in range(ci_record.MAX_RETRIED + 1))),
                           "more than the %d a run retries" % ci_record.MAX_RETRIED),
                          ("Build FAILED.\n", "left no summary")):
            with self.subTest(said=said):
                refused = retry(log)
                self.assertEqual(1, refused.returncode)
                self.assertIn(said, refused.stderr)
                # Whatever a retry step says then, the run is the first run.
                self.step("retry", 0, retry_log((FLAKY, 0, 1, 0)))
                self.green_but_backend()
                self.assert_fail("the backend tests exited 2")
        self.assertEqual(1, retry(BACKEND_OK, status=0).returncode)

    def green_but_backend(self):
        self.step("python", 0, PYTHON_OK)
        self.step("caddy", 0, "caddy-selftest: PASS\n")

    def test_a_summary_that_does_not_add_up_fails(self):
        self.green()
        self.step("backend", 0, backend_log(total=1200, succeeded=1104, skipped=1))
        self.assert_fail("does not add up")

    def test_a_step_that_never_ran_fails_and_is_told_so(self):
        self.step("python", 1, python_log(verdict="FAILED", detail="failures=1"))
        record = self.assert_fail("the Python tests exited 1", "the Caddyfile self-test did not run", "the backend tests did not run")
        self.assertEqual({"status": None}, record["caddy"])
        self.assertEqual({"status": None}, record["backend"])

    def test_the_last_summary_of_a_log_is_the_run_s_and_colour_codes_do_not_hide_it(self):
        # A test that prints another run's output (this suite does), and a terminal that colours the summary.
        self.green()
        self.step("python", 0, python_log(verdict="FAILED", detail="failures=9") + PYTHON_OK)
        self.step("backend", 0, backend_log(failed=5, verdict="Failed!") + "\x1b[32mTest run summary: Passed!\x1b[0m\n\n  total: 1105\n  failed: 0\n"
                  "  succeeded: 1104\n  skipped: 1\n")
        self.assertEqual(0, self.record()[0].returncode)

    def test_the_newest_records_are_kept_and_the_oldest_go(self):
        os.makedirs(self.results)
        for index in range(ci_record.KEEP + 5):
            path = pathlib.Path(self.results, "%040x.json" % index)
            path.write_text("{}\n", newline="\n")
            os.utime(path, (1_700_000_000 + index, 1_700_000_000 + index))
        self.green()
        self.assertEqual(0, self.record()[0].returncode)
        left = sorted(os.listdir(self.results))
        self.assertEqual(ci_record.KEEP, len(left))
        self.assertIn(self.commit + ".json", left)
        self.assertNotIn("%040x.json" % 0, left)
        self.assertIn("%040x.json" % (ci_record.KEEP + 4), left)

    def test_arguments_that_name_no_commit_or_no_logs_are_refused(self):
        for arguments in ([self.results, "HEAD", self.logs], [self.results, self.commit, os.path.join(self.tmp, "nowhere")], [self.results]):
            code = subprocess.run([sys.executable, "-B", str(SCRIPTS / "ci-record.py"), *arguments], capture_output=True, text=True)
            self.assertEqual(2, code.returncode)
        self.assertFalse(os.path.exists(self.results))


def git(*arguments, cwd):
    return subprocess.run(["git", *arguments], cwd=cwd, capture_output=True, text=True, check=True).stdout.strip()


def printing(text, status=0):
    """A shell command that prints the text and exits with the status: a stand-in for a step of ci.sh."""
    return "printf '%%s' '%s'; exit %d" % (text.replace("'", "'\\''"), status)


@needs("bash", "git")
class CiTests(unittest.TestCase):
    """ci.sh whole, in a sandbox repository, its steps stood in for."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.work = os.path.join(self.tmp, "checkout")
        self.results = os.path.join(self.tmp, "ci-results")
        os.makedirs(os.path.join(self.work, "deploy", "scripts"))
        for name in ("ci.sh", "ci-record.py", "stage-gate.sh"):
            shutil.copy(SCRIPTS / name, os.path.join(self.work, "deploy", "scripts", name))
        pathlib.Path(self.work, "tracked.txt").write_text("as committed\n", newline="\n")
        write_backend_tests(self.work, **LEDGER_BENCH)
        git("init", "--quiet", "-b", "main", self.work, cwd=self.tmp)
        git("-C", self.work, "add", "-A", cwd=self.tmp)
        git("-c", "user.name=t", "-c", "user.email=t@t", "-C", self.work, "commit", "--quiet", "-m", "c", cwd=self.tmp)
        self.commit = git("-C", self.work, "rev-parse", "HEAD", cwd=self.tmp)
        self.record = pathlib.Path(self.results, self.commit + ".json")
        # docker as PATH finds it — in CI on the VPS, production's own: a step no longer stood in for reaches it, and is
        # refused and noted. python3 where the machine has only python (a workstation), for the record's script.
        bin_dir = refusing(os.path.join(self.tmp, "bin"), "docker")
        workstation_tools(bin_dir)
        self.reached = os.path.join(self.tmp, "reached")
        self.environment = dict(os.environ, HOME=os.path.join(self.tmp, "home"), CI_RESULTS=self.results, REACHED=self.reached,
                                PATH=bin_dir + os.pathsep + os.environ["PATH"])
        self.environment.pop("CI_SLOT", None)

    def ci(self, python=printing(PYTHON_OK), caddy="true", backend=printing(BACKEND_OK), **extra):
        result = subprocess.run(argv("bash", "deploy/scripts/ci.sh"), cwd=self.work, capture_output=True, text=True,
                                env=dict(self.environment, CI_PYTHON_TESTS=python, CI_CADDY_SELFTEST=caddy, CI_BACKEND_TESTS=backend, **extra))
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def gate(self):
        """The production gate on the sandbox's commit, staged with the live client: only CI is in question."""
        store = os.path.join(self.tmp, "client")
        stage_results = os.path.join(self.tmp, "stage-results")
        os.makedirs(os.path.join(store, "releases", CLIENT), exist_ok=True)
        os.makedirs(stage_results, exist_ok=True)
        if not os.path.lexists(os.path.join(store, "current")):
            symlink(self, "releases/" + CLIENT, os.path.join(store, "current"))
        pathlib.Path(stage_results, "%s.%s.json" % (self.commit, CLIENT)).write_text(
            '{"commit":"%s","client":"%s","passedAt":"2026-10-09T00:00:00Z","suites":["boot-to-login"]}\n' % (self.commit, CLIENT), newline="\n")
        result = subprocess.run(argv("bash", "deploy/scripts/stage-gate.sh", self.commit), cwd=self.work, capture_output=True, text=True,
                                env=dict(self.environment, CLIENT_STORE=store, STAGE_RESULTS=stage_results,
                                         DEPLOY_STATE=os.path.join(self.tmp, "deploy-state")))
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def test_a_green_run_records_a_pass_for_the_checkout_s_commit_and_the_gate_opens(self):
        self.assertEqual(1, self.gate().returncode)
        result = self.ci()
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue(self.record.read_text().startswith('{"commit":"%s","ci":"PASS",' % self.commit))
        # The steps' own output still reaches whoever runs CI.
        self.assertIn("Ran 215 tests", result.stdout)
        self.assertIn("Test run summary: Passed!", result.stdout)
        self.assertIn("ci: PASS %s" % self.commit, result.stdout)
        gate = self.gate()
        self.assertEqual(0, gate.returncode, gate.stderr)
        self.assertIn("CI PASS on record", gate.stdout)

    def test_a_pass_does_not_outlive_a_later_run_that_fails(self):
        # The intermittent failure: green, then red on the same commit. The record is the last run's, and the gate closes.
        self.assertEqual(0, self.ci().returncode)
        self.assertEqual(0, self.gate().returncode)
        result = self.ci(backend=printing(backend_log(failed=1, succeeded=1103, verdict="Failed!"), status=2))
        self.assertEqual(1, result.returncode)
        self.assertTrue(self.record.read_text().startswith('{"commit":"%s","ci":"FAIL",' % self.commit))
        gate = self.gate()
        self.assertEqual(1, gate.returncode)
        self.assertIn("did not pass CI (its last CI run did not pass)", gate.stderr)

    def test_the_record_goes_when_a_run_starts_so_a_run_that_is_killed_leaves_none(self):
        self.assertEqual(0, self.ci().returncode)
        self.assertTrue(self.record.exists())
        # The second run stands in its first step until let go — or killed there, as a run cut off is.
        go = os.path.join(self.tmp, "go")
        self.addCleanup(lambda: pathlib.Path(go).touch())
        waiting = 'for _ in $(seq 1 600); do [ -e "%s" ] && break; sleep 0.1; done; exit 1' % pathlib.Path(go).as_posix()
        run = subprocess.Popen(argv("bash", "deploy/scripts/ci.sh"), cwd=self.work, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                               env=dict(self.environment, CI_PYTHON_TESTS=waiting, CI_CADDY_SELFTEST="true", CI_BACKEND_TESTS="true"))
        self.addCleanup(run.wait)
        self.addCleanup(run.kill)
        deadline = time.monotonic() + 30
        while self.record.exists() and time.monotonic() < deadline:
            time.sleep(0.05)
        self.assertFalse(self.record.exists(), "the earlier PASS is still on record while a later run is under way")
        self.assertEqual(1, self.gate().returncode)
        run.kill()
        run.wait()
        self.assertFalse(self.record.exists())
        self.assertEqual(1, self.gate().returncode)

    def test_the_first_step_that_fails_ends_the_run_and_the_record_says_which_never_ran(self):
        marks = [pathlib.Path(self.tmp, name).as_posix() for name in ("caddy-ran", "backend-ran")]
        result = self.ci(python=printing(python_log(verdict="FAILED", detail="failures=1"), status=1),
                         caddy=": > '%s'" % marks[0], backend=": > '%s'" % marks[1])
        self.assertEqual(1, result.returncode)
        self.assertEqual([False, False], [os.path.exists(mark) for mark in marks])
        text = self.record.read_text()
        self.assertTrue(text.startswith('{"commit":"%s","ci":"FAIL",' % self.commit))
        self.assertIn("the backend tests did not run", text)

    def test_a_step_s_own_status_is_the_run_s_never_the_pipe_s(self):
        # Each step's output goes through tee: the pipe's status is tee's, always 0.
        for step in ("python", "caddy", "backend"):
            with self.subTest(step):
                result = self.ci(**{step: "echo 'a step that fails after it printed'; exit 7"})
                self.assertEqual(1, result.returncode)
                self.assertIn("exited 7", self.record.read_text())

    def test_an_exit_0_alone_is_no_pass(self):
        # The steps exit 0 and say nothing: no summary, no floor reached.
        result = self.ci(python="true", backend="true")
        self.assertEqual(1, result.returncode)
        self.assertIn('"ci":"FAIL"', self.record.read_text())
        self.assertEqual(1, self.gate().returncode)

    def test_the_python_step_is_held_to_the_tests_of_the_checkout_it_ran_on(self):
        # ci-record.py counts the tests of the checkout it is run from — ci.sh's own, not some other tree's.
        tools = pathlib.Path(self.work, "tools")
        tools.mkdir()
        (tools / "test_many.py").write_text("import unittest\n\n\nclass ManyTests(unittest.TestCase):\n"
                                            + "".join("    def test_%03d(self):\n        pass\n\n" % n for n in range(450)), newline="\n")
        result = self.ci(python=printing(python_log(ran=449, detail="")))
        self.assertEqual(1, result.returncode)
        self.assertIn("only 449 Python tests ran: fewer than the 450 this checkout defines", self.record.read_text())
        self.assertEqual(1, self.gate().returncode)
        result = self.ci(python=printing(python_log(ran=450, detail="")))
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(0, self.gate().returncode)

    def test_the_backend_step_is_held_to_the_measurements_of_the_checkout_it_ran_on(self):
        # ci-record.py reads the backend's tests of the checkout it is run from: one opt-in measurement here.
        result = self.ci(backend=printing(backend_log(total=1105, succeeded=1103, skipped=2)))
        self.assertEqual(1, result.returncode)
        self.assertIn("2 backend tests were skipped: more than the 1 this checkout defines as opt-in measurements", self.record.read_text())
        self.assertEqual(1, self.gate().returncode)
        result = self.ci(backend=printing(backend_log(total=1105, succeeded=1104, skipped=1)))
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(0, self.gate().returncode)

    def test_a_backend_step_that_failed_a_test_runs_it_once_more_alone_and_its_record_names_it(self):
        failing = printing(failed_backend_log(FLAKY), status=2)
        result = self.ci(backend=failing, CI_BACKEND_RETRY=printing(retry_log((FLAKY, 0, 1, 0))))
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("ci: the backend step failed 1 test(s), named: each once more, alone", result.stdout)
        self.assertIn("RETRIED alone and passed: " + FLAKY, result.stdout)
        self.assertIn('"retried":["%s"]' % FLAKY, self.record.read_text())
        self.assertEqual(0, self.gate().returncode)
        # Failed again: CI fails, and the gate stays shut.
        result = self.ci(backend=failing, CI_BACKEND_RETRY=printing(retry_log((FLAKY, 1, 1, 1)), status=1))
        self.assertEqual(1, result.returncode)
        self.assertIn("they failed again", result.stderr)
        self.assertEqual(1, self.gate().returncode)

    def test_a_checkout_that_changed_under_the_run_records_nothing(self):
        self.assertEqual(0, self.ci().returncode)
        result = self.ci(backend="echo edited >> tracked.txt; " + printing(BACKEND_OK))
        self.assertEqual(1, result.returncode)
        self.assertIn("the checkout moved or changed during the run", result.stderr)
        self.assertFalse(self.record.exists())

    def test_the_real_backend_step_would_use_the_slot_s_own_docker_project_and_take_it_down(self):
        # Not stood in for, the backend step reaches docker: the refusing one here, which notes what it was asked.
        result = subprocess.run(argv("bash", "deploy/scripts/ci.sh"), cwd=self.work, capture_output=True, text=True,
                                env=dict(self.environment, CI_PYTHON_TESTS=printing(PYTHON_OK), CI_CADDY_SELFTEST="true", CI_SLOT="p56"))
        self.assertEqual(1, result.returncode)
        asked = reached(self.reached)
        self.assertIn("docker compose -p platform-test-p56 -f deploy/compose.test.yml run --rm tests", asked)
        self.assertIn("docker compose -p platform-test-p56 -f deploy/compose.test.yml down --volumes --remove-orphans", asked)
        self.assertIn("the backend tests exited 97", self.record.read_text())


if __name__ == "__main__":
    unittest.main()
