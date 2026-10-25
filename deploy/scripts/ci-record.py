#!/usr/bin/env python3
"""The record of one CI run (deploy/scripts/ci.sh), read by the production gate (deploy/scripts/stage-gate.sh): production
changes only to a commit whose CI passed (review P5.6, C-4: CI was not required, and staging plays happy paths).

    ci-record.py <results dir> <commit> <logs dir>
    ci-record.py --retry <logs dir>     the commands that run the backend's failed tests once more, each alone (ci.sh);
                                        exit 1, and why on stderr, when the run is not one to retry

The logs directory holds, for each step ci.sh ran, <step>.log (its whole output) and <step>.status (its exit status); a
step that did not run has neither. Steps: python (the tools' unittest suite), caddy (the Caddyfile self-test), backend
(dotnet test of the whole solution, on PostgreSQL), and retry — only after a backend step that failed.

The retry is a safety net, never a hiding place (the lab policy of 2026-10-11: CI passed is a deploy; five CI runs in a
row had failed on five tests that hung on real time, each green alone). A backend step that failed is retried only when
its own summary failed NO MORE THAN MAX_RETRIED tests and named each of them with its assembly: each is run once more,
ALONE, by xUnit's own runner — its summary must show it ran and passed. A test that fails twice fails CI. One that passes
alone is a PASS whose record names it ("retried": [...]) and whose summary line says so: a flaky test stays in sight.

Writes <results dir>/<commit>.json — one line, whole, then renamed into place — and prints the verdict. A PASS needs
every step to have run and exited 0, AND its own summary to say so with at least a floor of tests passed: an exit 0
alone has lied before (`| tail`, a run from the wrong directory that found 0 tests, a suite that skipped its database).
The Python step is held to its own checkout besides: every test tools/test_*.py define was run, and no more of them
skipped than this machine may skip — a floor that follows every test written, and that a skip cannot hide under.
And so is the backend's (G-3): at least as many tests ran as backend/tests define by their attributes, no more were
skipped than the checkout has opt-in measurements, and every test dotnet names as skipped is one of those.
The record begins {"commit":"<commit>","ci":"PASS", — the gate looks for exactly that — or "ci":"FAIL" with the reasons.
Keeps the newest KEEP records. Exit 0 for a PASS, 1 for a FAIL, 2 for arguments it cannot use.
"""
import ast
import json
import os
import pathlib
import re
import sys
import time

# Tests that must have PASSED for a run to count — a floor, raised now and then, never a target. Measured on the VPS at
# ce31b0c: Python 215 ran, 3 skipped (they need a client build the VPS has none of); .NET 1,105, 1 skipped on purpose.
MIN_PYTHON_PASSED = 200
MIN_BACKEND_PASSED = 1000
# The Python tests skip by design where a tool is missing (tools/hermetic.py: a workstation with no flock, no symbolic
# links...). The CI machine misses none of them, and the same helper deciding wrongly THERE would hide the tests it guards
# under any floor that is not raised with every test written. So a run is held to its own checkout instead: it ran every
# test the checkout defines (defined_tests), and skipped no more than this. What the CI machine has not is a finished
# client build: tools/test_client_release.py skips three tests for it (test_the_real_build_yields_twenty_png_avatars, and
# the two of RealBuildTests) — tools/test_ci.py counts them from their decorators and holds this number to that count.
# One skip more is a FAIL. Not a number to raise until CI is green: find what the machine skipped and why; raise it only
# with a test that truly cannot run there, in the commit that adds it.
MAX_PYTHON_SKIPPED = 3
KEEP = 200
# A backend step that failed this many tests at the most is retried (see above); more is no flake, but a red tree.
MAX_RETRIED = 5

ANSI = re.compile(r"\x1b\[[0-9;]*[A-Za-z]")

# The backend's tests, read from their sources (backend_tests). One test at the least for each of these attributes, alone
# on its line: a [Fact] is a test, each [InlineData] a row of its theory, and a [MemberData] or a [ClassData] hands its
# theory one row or more. ([Theory] itself is not counted: its rows are.)
TEST_ATTRIBUTE = re.compile(r"(?m)^[ \t]*\[(?:Fact|InlineData|MemberData|ClassData)(?:\]|\(|,)")
# A measurement that runs only when asked — the one way a backend test may be skipped in CI: its first statement is
# `if (Environment.GetEnvironmentVariable("X") != "1") { Assert.Skip("...not a CI check..."); }` — "1", or the word that
# asks for this very measurement (DEAD_CONNECTION=keeper). The other Assert.Skip of the tests, the fixture's on a machine
# without a database, has no such gate: CI has the database, and a test that skipped itself there did not run.
OPT_IN_GATE = re.compile(r'if \(Environment\.GetEnvironmentVariable\("[A-Z0-9_]+"\) != "[A-Za-z0-9_-]+"\)\s*\{\s*Assert\.Skip\(')
CS_NAMESPACE = re.compile(r"(?m)^namespace ([\w.]+);")
CS_CLASS = re.compile(r"(?m)^[ \t]*(?:(?:public|internal|sealed|static|abstract|partial)\s+)*class (\w+)")
CS_METHOD = re.compile(r"(?m)^[ \t]*public (?:async )?[\w<>\[\]?.]+ (\w+)\(")
# dotnet test (Microsoft.Testing.Platform) names each test it skipped on a line of its own, above its summary; a row of a
# theory with its arguments after the name.
SKIPPED_TEST = re.compile(r"(?m)^skipped ([A-Za-z_][\w.+`]*\.[\w`]+)(?:\(.*\))?[ \t]*$")
# Each test it FAILED likewise, with how long it took, and on the next line the assembly it is in.
FAILED_TEST = re.compile(r"(?m)^failed ([A-Za-z_][\w.+`]*\.[\w`]+)(?:\(.*\))? \([0-9][0-9a-z ]*\)[ \t]*\n[ \t]+from (/[\w./+-]+\.dll) \(")
# xUnit's own runner, run on one assembly (the retry): its summary line.
XUNIT_SUMMARY = re.compile(r"(?m)^[ \t]*\S+[ \t]+Total: (\d+), Errors: (\d+), Failed: (\d+), Skipped: (\d+), Not Run: (\d+), Time:")
# The retry's own marks around each test it runs (retry_commands), and the exit status after it.
RETRY_BEGIN = "ci-retry: begin "
RETRY_END = re.compile(r"(?m)^ci-retry: end (\S+) (\d+)[ \t]*$")


def read_step(logs, name):
    """(status, text) of a step; (None, "") when it did not run."""
    try:
        status = int(pathlib.Path(logs, name + ".status").read_text().strip())
    except (OSError, ValueError):
        return None, ""
    try:
        text = pathlib.Path(logs, name + ".log").read_text(encoding="utf-8", errors="replace")
    except OSError:
        text = ""
    return status, ANSI.sub("", text)


def python_summary(text):
    """unittest's last summary: {"ran", "failed", "skipped", "ok"}, or None without one."""
    ran = None
    for match in re.finditer(r"^Ran (\d+) tests? in ", text, re.MULTILINE):
        ran = match
    if ran is None:
        return None
    verdict = re.search(r"^(OK|FAILED)(?: \(([^)]*)\))?\s*$", text[ran.end():], re.MULTILINE)
    if verdict is None:
        return None
    counts = dict(pair.split("=", 1) for pair in verdict.group(2).split(", ")) if verdict.group(2) else {}
    try:
        failed = int(counts.get("failures", 0)) + int(counts.get("errors", 0)) + int(counts.get("unexpected successes", 0))
        skipped = int(counts.get("skipped", 0))
    except ValueError:
        return None
    return {"ran": int(ran.group(1)), "failed": failed, "skipped": skipped, "ok": verdict.group(1) == "OK"}


def defined_tests(tools):
    """(how many tests the test files of a tools/ directory define, the files that could not be read as Python).
    Read from the source — the functions named test* of the classes at a file's top level, which is what unittest's
    loader collects of a module — and never by importing it: a record is not written by running the code it judges. A
    class two others inherit runs its tests twice, so a run may count MORE than this; fewer, and tests did not run."""
    count, unread = 0, []
    for path in sorted(pathlib.Path(tools).glob("test_*.py")):
        try:
            tree = ast.parse(path.read_text(encoding="utf-8"))
        except (OSError, SyntaxError, ValueError):  # ValueError: not UTF-8, or a null byte in the source
            unread.append(path.name)
            continue
        for node in tree.body:
            if isinstance(node, ast.ClassDef):
                count += sum(1 for item in node.body
                             if isinstance(item, (ast.FunctionDef, ast.AsyncFunctionDef)) and item.name.startswith("test"))
    return count, unread


def backend_summary(text):
    """dotnet test's last summary (Microsoft.Testing.Platform): {"total", "failed", "succeeded", "skipped", "ok"}, or None."""
    summary = None
    for match in re.finditer(r"^Test run summary: (.*)$", text, re.MULTILINE):
        summary = match
    if summary is None:
        return None
    counts = {}
    for name in ("total", "failed", "succeeded", "skipped"):
        found = re.search(r"^\s+%s: (\d+)\s*$" % name, text[summary.end():], re.MULTILINE)
        if found is None:
            return None
        counts[name] = int(found.group(1))
    counts["ok"] = summary.group(1).strip() == "Passed!"
    return counts


def backend_tests(tests):
    """(the least number of tests the sources under a backend/tests directory define, the opt-in measurements among them
    by full name, the files that could not be read). From the text, never by building anything: the attributes that
    make a test (TEST_ATTRIBUTE) counted, and each opt-in gate (OPT_IN_GATE) named after the namespace, class and
    method it stands in — the name dotnet test prints when it skips it — ONCE FOR EACH TEST that method is: one for a
    [Fact], one for each [InlineData] row of a [Theory] (dotnet test skips each row by the method's name). A gated
    theory fed by [MemberData] or [ClassData] has rows the text does not count: named among what could not be read.
    `bin` and `obj` are no sources."""
    defined, opt_in, unread = 0, [], []
    root = pathlib.Path(tests)
    for path in sorted(root.rglob("*.cs")):
        if {"bin", "obj"} & set(path.relative_to(root).parts):
            continue
        try:
            source = path.read_text(encoding="utf-8")
        except (OSError, ValueError):
            unread.append(path.relative_to(root).as_posix())
            continue
        defined += len(TEST_ATTRIBUTE.findall(source))
        for gate in OPT_IN_GATE.finditer(source):
            before = source[:gate.start()]
            names = [found[-1] if found else "?" for found in (pattern.findall(before) for pattern in (CS_NAMESPACE, CS_CLASS, CS_METHOD))]
            # The attributes of the method the gate stands in: the lines of [..] right above its signature.
            methods = list(CS_METHOD.finditer(before))
            attributes = []
            for line in reversed(before[:methods[-1].start()].splitlines() if methods else []):
                if not line.strip().startswith("["):
                    break
                attributes.append(line)
            written = "\n".join(attributes)
            uncounted = re.search(r"\[(MemberData|ClassData)\b", written)
            if uncounted:
                unread.append("%s (the opt-in measurement %s is a theory fed by %s: its rows cannot be counted from the source - give it "
                              "[InlineData] rows)" % (path.relative_to(root).as_posix(), names[-1], uncounted.group(1)))
            opt_in.extend([".".join(names)] * max(len(TEST_ATTRIBUTE.findall(written)), 1))
    return defined, opt_in, unread


def retry_plan(status, summary, text):
    """([(assembly, test)], None) — the tests a backend step that failed is retried with, each test once, theory rows
    under their method — or (None, why not). Only a step whose own summary is there and failed, no more than
    MAX_RETRIED tests, every one of them named with its assembly: a crash, a build that broke, a summary that names fewer
    failures than it counts, are no flakes."""
    if status in (None, 0):
        return None, "the backend tests did not fail"
    if summary is None:
        return None, "the backend tests left no summary"
    named = FAILED_TEST.findall(text)
    if summary["failed"] == 0:
        return None, "the backend tests' summary failed no test"
    if len(named) != summary["failed"]:
        return None, "the backend tests' summary failed %d tests and named %d" % (summary["failed"], len(named))
    plan = list(dict.fromkeys((assembly, test) for test, assembly in named))
    if len(plan) > MAX_RETRIED:
        return None, "%d backend tests failed: more than the %d a run retries" % (len(plan), MAX_RETRIED)
    return plan, None


def retry_commands(plan):
    """The bash the test container runs for a retry: each test alone, between its marks."""
    import shlex
    lines = []
    for assembly, test in plan:
        lines.append("echo %s; dotnet %s -noColor -method %s; echo \"ci-retry: end %s $?\""
                     % (shlex.quote(RETRY_BEGIN + test), shlex.quote(assembly), shlex.quote(test), test))
    return "\n".join(lines) + "\n"


def retried(logs, plan):
    """{test: None when it passed alone, else why not} for each test of the plan, from the retry step's log."""
    status, text = read_step(logs, "retry")
    outcomes = {}
    for _, test in plan:
        begin = text.find(RETRY_BEGIN + test + "\n")
        end = next((m for m in RETRY_END.finditer(text) if m.group(1) == test and m.start() > begin), None) if begin >= 0 else None
        if status is None or begin < 0 or end is None:
            outcomes[test] = "it was not retried"
            continue
        counts = XUNIT_SUMMARY.findall(text[begin:end.start()])
        if end.group(2) != "0" or len(counts) != 1:
            outcomes[test] = "its retry exited %s" % end.group(2)
            continue
        total, errors, failed, skipped, not_run = (int(n) for n in counts[0])
        if total < 1 or errors or failed or skipped or not_run:
            outcomes[test] = "its retry ran %d, %d failed, %d errors, %d skipped, %d not run" % (total, failed, errors, skipped, not_run)
            continue
        outcomes[test] = None
    return outcomes


def judge(logs, tools, backend):
    """(record fields, reasons): no reason is a PASS. `tools`: the directory of the checkout's Python tests; `backend`:
    that of its backend's (backend/tests)."""
    reasons = []
    fields = {}

    status, text = read_step(logs, "python")
    summary = python_summary(text)
    defined, unread = defined_tests(tools)
    fields["python"] = {"status": status, **({k: summary[k] for k in ("ran", "failed", "skipped")} if summary else {})}
    if status is None:
        reasons.append("the Python tests did not run")
    elif status != 0:
        reasons.append("the Python tests exited %d" % status)
    elif summary is None:
        reasons.append("the Python tests left no summary")
    elif not summary["ok"] or summary["failed"] != 0:
        reasons.append("the Python tests failed (%d)" % summary["failed"])
    elif unread:
        reasons.append("the tests of %s cannot be counted (not read as Python): a run cannot be held to them"
                       % ", ".join("tools/" + name for name in unread))
    elif summary["ran"] < defined:
        reasons.append("only %d Python tests ran: fewer than the %d this checkout defines (tools/test_*.py)" % (summary["ran"], defined))
    elif summary["skipped"] > MAX_PYTHON_SKIPPED:
        reasons.append("%d Python tests were skipped: more than the %d this machine may skip (ci-record.py, MAX_PYTHON_SKIPPED): "
                       "a skip that hides tests is no pass" % (summary["skipped"], MAX_PYTHON_SKIPPED))
    elif summary["ran"] - summary["skipped"] < MIN_PYTHON_PASSED:
        reasons.append("only %d Python tests passed (%d ran, %d skipped): fewer than the floor of %d"
                       % (summary["ran"] - summary["skipped"], summary["ran"], summary["skipped"], MIN_PYTHON_PASSED))

    status, _ = read_step(logs, "caddy")
    fields["caddy"] = {"status": status}
    if status is None:
        reasons.append("the Caddyfile self-test did not run")
    elif status != 0:
        reasons.append("the Caddyfile self-test exited %d" % status)

    status, text = read_step(logs, "backend")
    summary = backend_summary(text)
    backend_defined, opt_in, backend_unread = backend_tests(backend)
    # The tests the log names as skipped, and those of them that are no measurement of this checkout.
    named = SKIPPED_TEST.findall(text)
    strangers = sorted(set(named) - set(opt_in))
    fields["backend"] = {"status": status, **({k: summary[k] for k in ("total", "failed", "succeeded", "skipped")} if summary else {})}
    # The tests the step failed, each retried alone: all of them passed then, or the step stays failed.
    plan, _ = retry_plan(status, summary, text)
    outcomes = retried(logs, plan) if plan else {}
    again = {test: why for test, why in outcomes.items() if why is not None}
    cleared = bool(outcomes) and not again
    if outcomes:
        fields["retried"] = list(outcomes)
    if status is None:
        reasons.append("the backend tests did not run")
    elif status != 0 and not cleared:
        reasons.append("the backend tests exited %d%s" % (status, "; retried alone, they failed again: %s" % "; ".join(
            "%s (%s)" % item for item in again.items()) if again else ""))
    elif summary is None:
        reasons.append("the backend tests left no summary")
    elif (not summary["ok"] or summary["failed"] != 0) and not cleared:
        reasons.append("the backend tests failed (%d)" % summary["failed"])
    elif summary["total"] != summary["failed"] + summary["succeeded"] + summary["skipped"]:
        reasons.append("the backend tests' summary does not add up")
    elif backend_unread:
        reasons.append("the backend tests of %s cannot be counted (not read as text): a run cannot be held to them"
                       % ", ".join("backend/tests/" + name for name in backend_unread))
    elif summary["total"] < backend_defined:
        reasons.append("only %d backend tests ran: fewer than the %d this checkout's sources define at the least (backend/tests: a "
                       "[Fact], a row of [InlineData], a [MemberData] each count one)" % (summary["total"], backend_defined))
    elif summary["skipped"] > len(opt_in):
        reasons.append("%d backend tests were skipped: more than the %d this checkout defines as opt-in measurements (backend/tests: an "
                       "Assert.Skip behind an environment gate): a test that skipped itself did not run"
                       % (summary["skipped"], len(opt_in)))
    elif strangers:
        reasons.append("a backend test was skipped that is no opt-in measurement of this checkout: %s" % ", ".join(strangers))
    elif summary["succeeded"] + (summary["failed"] if cleared else 0) < MIN_BACKEND_PASSED:
        reasons.append("only %d backend tests passed (%d skipped): fewer than the floor of %d"
                       % (summary["succeeded"] + (summary["failed"] if cleared else 0), summary["skipped"], MIN_BACKEND_PASSED))

    fields["floors"] = {"python": MIN_PYTHON_PASSED, "pythonDefined": defined, "pythonSkipped": MAX_PYTHON_SKIPPED,
                        "backend": MIN_BACKEND_PASSED, "backendDefined": backend_defined, "backendOptIn": len(opt_in)}
    # How many of its skips the log named: 0 from a reporter that names none — the run was then held to their number alone.
    fields["backendSkips"] = {"named": len(named)}
    return fields, reasons


def prune(results):
    """The newest KEEP records stay; the gate refuses a commit whose record went, and CI runs again."""
    records = sorted(pathlib.Path(results).glob("*.json"), key=lambda p: p.stat().st_mtime, reverse=True)
    for old in records[KEEP:]:
        try:
            old.unlink()
        except OSError:
            pass


def main(argv):
    if len(argv) == 3 and argv[1] == "--retry" and os.path.isdir(argv[2]):
        status, text = read_step(argv[2], "backend")
        plan, why = retry_plan(status, backend_summary(text), text)
        if plan is None:
            print("ci: no retry: %s" % why, file=sys.stderr)
            return 1
        sys.stdout.write(retry_commands(plan))
        return 0
    if len(argv) != 4 or not re.fullmatch(r"[0-9a-f]{40}", argv[2]) or not os.path.isdir(argv[3]):
        print("usage: ci-record.py <results dir> <commit> <logs dir>", file=sys.stderr)
        return 2
    results, commit, logs = argv[1], argv[2], argv[3]
    # The tests of the checkout this script is run from: deploy/scripts/ci-record.py -> tools/, backend/tests/.
    checkout = pathlib.Path(__file__).resolve().parents[2]
    fields, reasons = judge(logs, checkout / "tools", checkout / "backend" / "tests")
    # commit and ci first, in this order: the gate looks for the record's first bytes.
    record = {"commit": commit, "ci": "FAIL" if reasons else "PASS",
              "finishedAt": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()), **fields}
    if reasons:
        record["why"] = reasons
    os.makedirs(results, exist_ok=True)
    path = os.path.join(results, commit + ".json")
    with open(path + ".tmp", "w", encoding="utf-8", newline="\n") as handle:
        handle.write(json.dumps(record, separators=(",", ":"), ensure_ascii=True) + "\n")
    os.replace(path + ".tmp", path)
    prune(results)
    python, backend = fields["python"], fields["backend"]
    counts = "python %s/%s, backend %s/%s" % (
        python.get("ran", 0) - python.get("skipped", 0) if "ran" in python else "-", python.get("ran", "-"),
        backend.get("succeeded", "-"), backend.get("total", "-"))
    if reasons:
        print("ci: FAIL %s — %s (%s) — recorded in %s" % (commit, "; ".join(reasons), counts, path), file=sys.stderr)
        return 1
    flaky = " — RETRIED alone and passed: %s" % ", ".join(fields["retried"]) if "retried" in fields else ""
    print("ci: PASS %s — %s%s — recorded in %s" % (commit, counts, flaky, path))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
