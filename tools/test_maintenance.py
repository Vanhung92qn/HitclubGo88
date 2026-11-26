"""The VPS's nightly maintenance (deploy/scripts/maintenance.sh and its helper maintenance.py; docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7,
step 14), run for real against stand-ins first on PATH — docker, df, timeout and git — that answer from a JSON state and note every
call. What is held: only the exited containers labelled platform.scratch=1 that ended more than a week ago are removed, whatever docker
ps answers; a dry run removes nothing; every call is bounded in time; what could not be measured goes over as not measured, never as 0;
the worker's host-report is handed the one JSON object on stdin and its answer is read back; a held lock skips the night; nothing the
script runs carries a password. Runs under Linux (WSL Ubuntu on the machine this is written on): bash, flock and mktemp are the real
ones."""
import json
import os
import pathlib
import signal
import subprocess
import sys
import tempfile
import time
import unittest

from hermetic import needs

TOOLS = pathlib.Path(__file__).resolve().parent
REPO = TOOLS.parent
SCRIPT = REPO / "deploy" / "scripts" / "maintenance.sh"
HELPER = REPO / "deploy" / "scripts" / "maintenance.py"
sys.path.insert(0, str(HELPER.parent))
import maintenance  # noqa: E402

DAY = 24 * 3600
COMMIT = "0123456789abcdef0123456789abcdef01234567"
SYSTEM_DF = [
    {"Active": "12", "Reclaimable": "4.435GB (42%)", "Size": "10.41GB", "TotalCount": "34", "Type": "Images"},
    {"Active": "10", "Reclaimable": "40.96kB (0%)", "Size": "168.6MB", "TotalCount": "15", "Type": "Containers"},
    {"Active": "3", "Reclaimable": "0B (0%)", "Size": "6.04GB", "TotalCount": "3", "Type": "Local Volumes"},
    {"Active": "0", "Reclaimable": "32.6GB", "Size": "39.97GB", "TotalCount": "797", "Type": "Build Cache"},
]
# Production's disk on 2026-11-26 (df -B1 of DockerRootDir).
DF = {"size": 92487929856, "used": 73748566016, "avail": 18722586624}

# The stand-ins: one program, told apart by the name it is called by.
STAND_IN = r'''#!/usr/bin/env python3
import json, os, sys, time
state_path = os.environ["MAINT_STATE"]
name = os.path.basename(sys.argv[0])
args = sys.argv[1:]
state = json.load(open(state_path))
with open(state_path + ".calls", "a") as calls:
    calls.write(json.dumps([name] + args) + "\n")

def save():
    json.dump(state, open(state_path, "w"))

def fail(code, line):
    sys.stderr.write(line + "\n")
    sys.exit(code)

if name == "timeout":
    command = args[1:]
    for word in state.get("hang", []):
        if word in " ".join(command):
            sys.exit(124)
    os.execvp(command[0], command)

if name == "git":
    if state.get("revision") is None:
        fail(128, "fatal: not a git repository")
    print(state["revision"])
    sys.exit(0)

if name == "df":
    if state.get("df") is None:
        fail(1, "df: cannot read the filesystem")
    df = state["df"]
    print("     1B-blocks        Used       Avail")
    print("%14d %11d %11d" % (df["size"], df["used"], df["avail"]))
    sys.exit(0)

assert name == "docker", name
containers = state.setdefault("containers", {})
if args[:2] == ["info", "-f"]:
    if state.get("root") is None:
        fail(1, "Cannot connect to the Docker daemon")
    print(state["root"])
elif args[:2] == ["system", "df"]:
    if state.get("system_df") is None:
        fail(1, "Error response from daemon: a disk usage operation is already running")
    for row in state["system_df"]:
        print(json.dumps(row))
elif args[:1] == ["ps"]:
    if state.get("ps") == "fail":
        fail(1, "Cannot connect to the Docker daemon")
    for name_, c in containers.items():
        if not state.get("ps_ignores_filters") and not (c["status"] == "exited" and c.get("labels", {}).get("platform.scratch") == "1"):
            continue
        print(c["id"][:12])
elif args[:1] == ["inspect"]:
    if state.get("inspect") == "fail":
        fail(1, "Error response from daemon: the daemon is shutting down")
    template, wanted = args[2], args[3:]
    assert template == '{{.Id}}|{{.Name}}|{{.State.Status}}|{{index .Config.Labels "platform.scratch"}}|{{.State.FinishedAt}}', template
    for short in wanted:
        found = [(n, c) for n, c in containers.items() if c["id"].startswith(short)]
        if not found:
            fail(1, "Error: No such object: " + short)
        n, c = found[0]
        print("%s|/%s|%s|%s|%s" % (c["id"], n, c["status"], c.get("labels", {}).get("platform.scratch", ""), c["finished_at"]))
elif args[:1] == ["rm"]:
    found = [n for n, c in containers.items() if c["id"] == args[-1]]
    if not found or containers[found[0]]["status"] == "running":
        fail(1, "Error response from daemon: cannot remove " + args[-1])
    del containers[found[0]]
    save()
    print(args[-1])
elif args[:2] == ["exec", "-i"]:
    assert args[3:] == ["dotnet", "Platform.Worker.dll", "host-report"], args
    state["handed"] = sys.stdin.read()
    state["worker"] = args[2]
    save()
    answer = state.get("answer")
    if isinstance(answer, dict) and "exit" in answer:
        fail(answer["exit"], answer.get("error", ""))
    print(answer if isinstance(answer, str) else json.dumps(answer))
else:
    fail(97, "the stand-in does not know: docker " + " ".join(args))
'''


def iso(seconds_ago):
    return time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime(time.time() - seconds_ago)) + ".123456789Z"


def container(identity, status, labelled, ended_days_ago):
    return {"id": (identity * 64)[:64], "status": status, "labels": {"platform.scratch": "1"} if labelled else {"com.docker.compose.project": "platform"},
            "finished_at": "0001-01-01T00:00:00Z" if ended_days_ago is None else iso(ended_days_ago * DAY)}


def answer(identity=7, dry_run=False, removed=(), unmeasured=(), alerts=()):
    return {"command": "host-report", "id": identity, "checked_at": "2026-11-26T21:00:03.1234567Z", "db_bytes": 5_380_000_000,
            "dry_run": dry_run, "removed": list(removed), "unmeasured": list(unmeasured), "alerts": list(alerts)}


@needs("bash", "flock", "python3")
class MaintenanceRun(unittest.TestCase):
    def setUp(self):
        self.directory = pathlib.Path(tempfile.mkdtemp(prefix="maintenance-"))
        self.bin = self.directory / "bin"
        self.bin.mkdir()
        for name in ("docker", "df", "timeout", "git"):
            path = self.bin / name
            path.write_text(STAND_IN, encoding="utf-8", newline="\n")
            path.chmod(0o755)
        self.home = self.directory / "home"
        self.home.mkdir()
        self.state_path = self.directory / "state.json"

    def tearDown(self):
        subprocess.run(["rm", "-rf", str(self.directory)], check=False)

    def run_script(self, state, *arguments, hold_lock=False):
        state.setdefault("root", "/var/lib/docker")
        state.setdefault("df", DF)
        state.setdefault("system_df", SYSTEM_DF)
        state.setdefault("revision", COMMIT)
        state.setdefault("answer", answer())
        self.state_path.write_text(json.dumps(state), encoding="utf-8")
        environment = dict(os.environ, HOME=str(self.home), MAINT_STATE=str(self.state_path),
                           PATH="%s:%s" % (self.bin, os.environ.get("PATH", "/usr/bin:/bin")))
        command = ["bash", str(SCRIPT), *arguments]
        if hold_lock:
            lock = self.home / "deploy-state" / "production.lock"
            lock.parent.mkdir(parents=True, exist_ok=True)
            # Its own process group: flock's sleep holds the lock too, and goes with it.
            holder = subprocess.Popen(["flock", str(lock), "sleep", "30"], start_new_session=True)
            try:
                time.sleep(0.3)
                result = subprocess.run(command, env=environment, capture_output=True, text=True, timeout=60)
            finally:
                os.killpg(holder.pid, signal.SIGKILL)
                holder.wait()
        else:
            result = subprocess.run(command, env=environment, capture_output=True, text=True, timeout=60)
        self.state = json.loads(self.state_path.read_text(encoding="utf-8"))
        calls_path = pathlib.Path(str(self.state_path) + ".calls")
        self.calls = [json.loads(line) for line in calls_path.read_text(encoding="utf-8").splitlines()] if calls_path.exists() else []
        return result

    def handed(self):
        return json.loads(self.state["handed"])

    def removed_ids(self):
        removals = [call for call in self.calls if call[:2] == ["docker", "rm"]]
        # With their anonymous volumes, never forced (a postgres image declares a VOLUME: docs/VAN-HANH.md, scratch containers).
        for call in removals:
            self.assertEqual(["docker", "rm", "-v"], call[:3], call)
            self.assertEqual(4, len(call), call)
        return [call[-1] for call in removals]

    def test_a_night_removes_only_the_labelled_exited_containers_past_their_week_and_hands_what_it_saw_to_the_worker(self):
        containers = {
            "sport-cap": container("a", "exited", True, 8),
            "c5-jp-324": container("b", "exited", True, 2),
            "platform-gamehost-green-1": container("c", "exited", False, 30),
            "probe-live": container("d", "running", True, None),
            "hit-keeper": container("e", "created", True, None),
        }
        result = self.run_script({"containers": containers, "answer": answer(removed=["sport-cap"])}, "platform")

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual([containers["sport-cap"]["id"]], self.removed_ids())
        self.assertEqual({"c5-jp-324", "platform-gamehost-green-1", "probe-live", "hit-keeper"}, set(self.state["containers"]))
        self.assertEqual("platform-worker-1", self.state["worker"])
        self.assertEqual({
            "dry_run": False,
            "disk": {"bytes": DF["size"], "used_bytes": DF["used"], "free_bytes": DF["avail"]},
            "docker": {"images_bytes": 10_410_000_000, "containers_bytes": 168_600_000, "volumes_bytes": 6_040_000_000,
                       "build_cache_bytes": 39_970_000_000, "build_cache_reclaimable_bytes": 32_600_000_000},
            "removed": ["sport-cap"],
            "listed": True,
            "revision": COMMIT,
        }, self.handed())
        self.assertIn("maintenance: removed sport-cap", result.stdout)
        self.assertIn("maintenance: written #7 at 2026-11-26T21:00:03.1234567Z", result.stdout)

    def test_a_dry_run_removes_nothing_and_says_what_it_would_have(self):
        containers = {"sport-cap": container("a", "exited", True, 8)}
        result = self.run_script({"containers": containers, "answer": answer(dry_run=True, removed=["sport-cap"])}, "platform", "--dry-run")

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual([], self.removed_ids())
        self.assertIn("sport-cap", self.state["containers"])
        self.assertTrue(self.handed()["dry_run"])
        self.assertEqual(["sport-cap"], self.handed()["removed"])
        self.assertIn("maintenance: would remove sport-cap (a dry run)", result.stdout)

    def test_a_container_without_the_label_is_never_removed_even_when_docker_ps_answers_it(self):
        containers = {
            "platform-gamehost-blue-1": container("a", "exited", False, 40),
            "sport-cap": container("b", "exited", True, 9),
            "probe-live": container("c", "running", True, None),
        }
        result = self.run_script({"containers": containers, "ps_ignores_filters": True}, "platform")

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual([containers["sport-cap"]["id"]], self.removed_ids())
        ps = [call for call in self.calls if call[:2] == ["docker", "ps"]]
        self.assertEqual([["docker", "ps", "-aq", "--filter", "label=platform.scratch=1", "--filter", "status=exited"]], ps)

    def test_labelled_containers_that_could_not_be_listed_or_read_go_over_as_not_listed_and_none_is_removed(self):
        for failing in ("ps", "inspect"):
            with self.subTest(failing=failing):
                containers = {"sport-cap": container("a", "exited", True, 8)}
                result = self.run_script({"containers": containers, failing: "fail", "answer": answer(unmeasured=["containers"])}, "platform")

                self.assertEqual(0, result.returncode, result.stderr)
                self.assertEqual([], self.removed_ids())
                self.assertFalse(self.handed()["listed"])
                self.assertEqual([], self.handed()["removed"])
                self.assertIn("nothing removed", result.stdout)

    def test_ten_containers_a_night_at_the_most_the_rest_the_next(self):
        containers = {"scratch-%02d" % i: container("%x" % (i % 16), "exited", True, 8 + i) for i in range(12)}
        for i, name in enumerate(containers):
            containers[name]["id"] = ("%02x" % i) * 32
        result = self.run_script({"containers": containers}, "platform")

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(10, len(self.removed_ids()))
        self.assertEqual(2, len(self.state["containers"]))
        self.assertEqual(10, len(self.handed()["removed"]))
        self.assertIn("maintenance: 2 more are due: the next night goes on", result.stdout)

    def test_what_could_not_be_measured_goes_over_as_not_measured_and_never_as_a_zero(self):
        result = self.run_script({"df": None, "hang": ["system df"], "answer": answer(unmeasured=["disk", "docker"])}, "platform")

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIsNone(self.handed()["disk"])
        self.assertIsNone(self.handed()["docker"])
        self.assertIn("maintenance: the disk is not measured: df said df: cannot read the filesystem", result.stdout)
        self.assertIn("maintenance: docker is not measured", result.stdout)
        self.assertIn("not measured: disk, docker", result.stdout)

    def test_a_docker_that_does_not_say_where_it_keeps_its_data_leaves_the_disk_not_measured(self):
        result = self.run_script({"root": None}, "platform")

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIsNone(self.handed()["disk"])
        self.assertEqual([], [call for call in self.calls if call[:1] == ["df"]])

    def test_every_call_is_bounded_in_time(self):
        self.run_script({"containers": {"sport-cap": container("a", "exited", True, 8)}}, "platform")

        timeouts = [call for call in self.calls if call[0] == "timeout"]
        bounded = [call[2:] for call in timeouts]
        asked = [call for call in self.calls if call[0] in ("docker", "df", "git")]
        # info, df, system df, ps, inspect, rm, git, exec: each one under a timeout of its own, none past two minutes.
        self.assertEqual(8, len(asked), asked)
        for call in asked:
            self.assertIn(call, bounded)
        for call in timeouts:
            self.assertTrue(1 <= int(call[1]) <= 120, call)

    def test_the_disk_at_ninety_percent_goes_over_as_measured_and_the_workers_alerts_are_said_a_line_each(self):
        disk = {"size": 100_000_000_000, "used": 90_000_000_000, "avail": 10_000_000_000}
        urgent = {"level": "urgent", "kind": "disk", "percent": 90.0,
                  "words": "the disk is 90.0 % full, 0.0 GB of build cache BuildKit can give back not counted (urgent above 85 %)"}
        result = self.run_script({"df": disk, "system_df": [dict(row, Reclaimable="0B") if row["Type"] == "Build Cache" else row for row in SYSTEM_DF],
                                  "answer": answer(alerts=[urgent])}, "platform")

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual({"bytes": 100_000_000_000, "used_bytes": 90_000_000_000, "free_bytes": 10_000_000_000}, self.handed()["disk"])
        self.assertEqual(0, self.handed()["docker"]["build_cache_reclaimable_bytes"])
        self.assertIn("maintenance: ALERT urgent disk: the disk is 90.0 % full", result.stderr)

    def test_a_worker_that_does_not_write_the_report_fails_the_night(self):
        result = self.run_script({"answer": {"exit": 4, "error": "host-report: the report could not be written: the database is down"}}, "platform")

        self.assertEqual(1, result.returncode)
        self.assertIn("maintenance: FAIL the worker did not write the report: host-report: the report could not be written", result.stderr)

    def test_an_answer_that_is_not_host_reports_own_fails_the_night(self):
        for said in ("", "Hello", json.dumps({"command": "game-status", "id": 3, "alerts": []}), json.dumps(answer()) + "\n" + json.dumps(answer())):
            with self.subTest(said=said[:40]):
                result = self.run_script({"answer": said}, "platform")
                self.assertEqual(1, result.returncode)
                self.assertIn("not host-report's own", result.stderr)

    def test_a_night_whose_lock_is_held_is_skipped_and_asks_docker_nothing(self):
        result = self.run_script({}, "platform", hold_lock=True)

        self.assertEqual(1, result.returncode)
        self.assertIn("maintenance: skipped: something holds", result.stderr)
        self.assertEqual([], [call for call in self.calls if call[0] in ("docker", "df")])

    def test_words_that_are_no_stack_or_no_flag_are_refused_before_anything_is_asked(self):
        for arguments in ((), ("production",), ("platform", "--now"), ("platform", "--dry-run", "x")):
            with self.subTest(arguments=arguments):
                result = self.run_script({}, *arguments)
                self.assertEqual(1, result.returncode)
                self.assertIn("usage: maintenance.sh", result.stderr)
                self.assertEqual([], self.calls)

    def test_nothing_the_script_runs_carries_a_password_and_it_reads_no_env_file(self):
        self.run_script({"containers": {"sport-cap": container("a", "exited", True, 8)}}, "platform")

        text = SCRIPT.read_text(encoding="utf-8") + HELPER.read_text(encoding="utf-8")
        for word in ("PASSWORD", "Password", "platform-env", ".env", "psql"):
            self.assertNotIn(word, text)
        for call in self.calls:
            self.assertNotRegex(" ".join(call), r"(?i)password|secret")


class HelperWords(unittest.TestCase):
    def test_dockers_sizes_are_read_exactly_and_nothing_else_is_taken_for_one(self):
        self.assertEqual(10_410_000_000, maintenance.size("10.41GB"))
        self.assertEqual(40_960, maintenance.size("40.96kB"))
        self.assertEqual(0, maintenance.size("0B"))
        self.assertEqual(4_435_000_000, maintenance.size("4.435GB (42%)"))
        self.assertEqual(1_234, maintenance.size("1.234kB"))
        for word in ("", "10.41 GB", "1.5GiB", "-1B", "1e3B", "12", "GB"):
            with self.subTest(word=word):
                with self.assertRaises(maintenance.Refused):
                    maintenance.size(word)

    def test_df_is_read_only_as_its_header_and_one_line_that_fit(self):
        self.assertEqual({"bytes": 100, "used_bytes": 60, "free_bytes": 30}, maintenance.disk("1B-blocks Used Avail\n100 60 30\n"))
        for text in ("", "100 60 30\n", "1B-blocks Used Avail\n100 60\n", "1B-blocks Used Avail\n100 80 30\n", "1B-blocks Used Avail\n0 0 0\n"):
            with self.subTest(text=text):
                with self.assertRaises(maintenance.Refused):
                    maintenance.disk(text)

    def test_docker_system_df_must_say_its_four_types_once_each(self):
        lines = "\n".join(json.dumps(row) for row in SYSTEM_DF)
        self.assertEqual(32_600_000_000, maintenance.docker(lines)["build_cache_reclaimable_bytes"])
        with self.assertRaises(maintenance.Refused):
            maintenance.docker("\n".join(json.dumps(row) for row in SYSTEM_DF[:3]))
        with self.assertRaises(maintenance.Refused):
            maintenance.docker(lines + "\n" + json.dumps(SYSTEM_DF[0]))
        with self.assertRaises(maintenance.Refused):
            maintenance.docker(lines.replace('"10.41GB"', '"ten"'))
        # Two rounded words: what it could give back is never said above what it holds.
        clamped = [dict(row, Reclaimable="40.1GB") if row["Type"] == "Build Cache" else row for row in SYSTEM_DF]
        self.assertEqual(39_970_000_000, maintenance.docker("\n".join(json.dumps(row) for row in clamped))["build_cache_reclaimable_bytes"])

    def test_a_container_is_due_only_exited_labelled_and_ended_more_than_a_week_ago(self):
        now = 1_800_000_000
        week = 7 * DAY

        def line(status, label, ended):
            return "%s|/one|%s|%s|%s" % ("a" * 64, status, label, time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime(ended)))

        self.assertEqual(["%s one" % ("a" * 64)], maintenance.due(now, line("exited", "1", now - week - 1)))
        self.assertEqual([], maintenance.due(now, line("exited", "1", now - week + 1)))
        self.assertEqual([], maintenance.due(now, line("exited", "", now - 30 * DAY)))
        self.assertEqual([], maintenance.due(now, line("exited", "true", now - 30 * DAY)))
        self.assertEqual([], maintenance.due(now, line("running", "1", now - 30 * DAY)))
        self.assertEqual([], maintenance.due(now, line("created", "1", now - 30 * DAY)))
        with self.assertRaises(maintenance.Refused):
            maintenance.due(now, "a|b|c")

    def test_the_report_is_refused_rather_than_sent_wrong(self):
        self.assertEqual({"dry_run": True, "disk": None, "docker": None, "removed": [], "listed": True, "revision": None},
                         maintenance.report("true", "true", "-", "-", "", "-"))
        self.assertFalse(maintenance.report("false", "false", "-", "-", "", "-")["listed"])
        for arguments in (("yes", "true", "-", "-", "", "-"), ("false", "true", "-", "-", "a b\n", "-"), ("false", "true", "-", "-", "", "HEAD"),
                          ("false", "maybe", "-", "-", "", "-"), ("false", "false", "-", "-", "sport-cap\n", "-")):
            with self.subTest(arguments=arguments):
                with self.assertRaises(maintenance.Refused):
                    maintenance.report(*arguments)


if __name__ == "__main__":
    unittest.main()
