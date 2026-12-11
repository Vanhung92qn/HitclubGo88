"""The stack's logs kept past a deploy (deploy/scripts/platform-logs.py; docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.3), run against a stand-in
docker: containers of several Compose projects, each with its lines and instants, that a test changes while the script runs — a command
under `keep` stops, removes and makes containers as Compose does, and `docker logs --follow` ends when its container stops, as the real
one does (both read on Docker 29 against a throwaway project before this was written: docs/NHAT-KY.md 2026-12-12). What is held here: every
line once — no line twice where one save ends and the next begins, none lost between keep's look back and its follower, none of a
container the command removes, its last lines included; no other project's container ever read; the command run once, its exit code
the script's whatever becomes of the keeping, with the stdin and the umask it was given — no docker call reads that stdin; the
archive's age, its mode and the disk's floor. Linux only (the script locks with fcntl): WSL on a
workstation, and CI on the VPS."""
import gzip
import importlib.util
import json
import os
import pathlib
import re
import stat
import subprocess
import sys
import tempfile
import time
import unittest
from unittest import mock

REPO = pathlib.Path(__file__).resolve().parent.parent
SCRIPT = REPO / "deploy" / "scripts" / "platform-logs.py"
LINUX = sys.platform.startswith("linux")
NOT_LINUX = "the script locks with fcntl: Linux only (WSL on a workstation)"
NS = 10 ** 9

API = "a1" * 32
API_AGAIN = "a2" * 32
WORKER = "b1" * 32
POSTGRES = "c1" * 32
CADDY = "d1" * 32
BLUE = "e1" * 32
GREEN = "e2" * 32
CASINO = "f1" * 32

# The stand-in docker. It answers what the script asks — ps, inspect with the script's template, logs with --timestamps — and the
# `fake-compose` steps a test runs as keep's command; anything else is refused (exit 97) and noted.
FAKE = r'''
import fcntl, json, os, re, sys, time

HOME = os.environ["FAKE_DOCKER"]
STATE = os.path.join(HOME, "state.json")
INSTANT = re.compile(r"^(\d{4})-(\d\d)-(\d\d)T(\d\d):(\d\d):(\d\d)\.(\d{1,9})Z$")


def instant(ns):
    seconds, fraction = divmod(ns, 10 ** 9)
    return time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime(seconds)) + ".%09dZ" % fraction


def parse(text):
    import calendar
    match = INSTANT.match(text)
    if not match:
        raise SystemExit("unexpected instant %r" % text)
    fields = [int(group) for group in match.groups()[:6]]
    return calendar.timegm(fields + [0, 0, 0]) * 10 ** 9 + int(match.group(7).ljust(9, "0"))


def read():
    with open(STATE, encoding="utf-8") as handle:
        return json.load(handle)


def change(how):
    with open(os.path.join(HOME, "lock"), "a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        state = read()
        how(state)
        with open(STATE + ".tmp", "w", encoding="utf-8") as handle:
            json.dump(state, handle)
        os.replace(STATE + ".tmp", STATE)


def note(arguments, file="calls.log"):
    with open(os.path.join(HOME, file), "a", encoding="utf-8") as handle:
        handle.write(" ".join(arguments) + "\n")


def printed(line):
    return ("%s %s\n" % (instant(line[0]), line[1])).encode()


def logs(arguments):
    follow = "--follow" in arguments
    if "--timestamps" not in arguments:
        return 97
    since = parse(arguments[arguments.index("--since") + 1]) if "--since" in arguments else 0
    until = parse(arguments[arguments.index("--until") + 1]) if "--until" in arguments else None
    container_id = arguments[-1]
    state = read()
    if container_id in state.get("hang_logs", []):
        time.sleep(3600)
    if container_id in state.get("fail_logs", []):
        sys.stderr.write("Error response from daemon: the log could not be read\n")
        return 1
    container = state["containers"].get(container_id)
    if container is None:
        sys.stderr.write("Error response from daemon: No such container: %s\n" % container_id)
        return 1
    out = sys.stdout.buffer
    if follow:
        os.makedirs(os.path.join(HOME, "followers"), exist_ok=True)
        mark = os.path.join(HOME, "followers", str(os.getpid()))
        open(mark, "w").close()
    shown = 0
    while True:
        container = read()["containers"].get(container_id)
        lines = container["lines"] if container else []
        for line in lines[shown:]:
            if line[0] >= since and (until is None or line[0] <= until):
                out.write(printed(line))
        out.flush()
        shown = len(lines)
        if not follow or container is None or not container["running"]:
            break
        time.sleep(0.02)
    if follow:
        os.remove(mark)
    return 0


def compose(arguments):
    step = arguments[0]
    now = time.time_ns
    if step == "recreate":
        old, new, last = arguments[1], arguments[2], arguments[3:]

        def stop(state):
            container = state["containers"][old]
            container["lines"] += [[now(), text] for text in last]
            container["running"] = False
        change(stop)
        time.sleep(0.3)

        def replace(state):
            gone = state["containers"].pop(old)
            made = now()
            state["containers"][new] = dict(gone, created=made, running=True, lines=[[made + 1000, "started again"]])
        change(replace)
        return 0
    if step == "make-and-remove":
        container_id, name, service = arguments[1:4]

        def make(state):
            made = now()
            state["containers"][container_id] = {"name": name, "project": "platform", "service": service, "created": made,
                                                 "running": True, "lines": [[made + 1000, "first line"]]}
        change(make)
        time.sleep(2.5)

        def fail(state):
            container = state["containers"][container_id]
            container["lines"].append([now(), "never healthy"])
            container["running"] = False
        change(fail)
        time.sleep(0.3)
        change(lambda state: state["containers"].pop(container_id))
        return 0
    if step == "ran":
        note(["ran"], "ran.log")
        sys.stdout.write("the command speaks\n")
        return int(arguments[1])
    return 97


def main(arguments):
    note(arguments)
    state = read()
    if state.get("read_stdin"):
        taken = sys.stdin.read()
        if taken:
            note([repr(taken)], "stdin.log")
    if arguments[:1] == ["ps"]:
        if state.get("fail_ps"):
            sys.stderr.write("Cannot connect to the Docker daemon at unix:///var/run/docker.sock\n")
            return 1
        wanted = arguments[arguments.index("--filter") + 1].split("=", 2)[2]
        ids = [cid for cid, c in sorted(state["containers"].items()) if state.get("ignore_filter") or c["project"] == wanted]
        sys.stdout.write("".join(cid + "\n" for cid in ids))
        return 0
    if arguments[:2] == ["inspect", "-f"] and "com.docker.compose.service" in arguments[2]:
        missing = 0
        for cid in arguments[3:]:
            c = state["containers"].get(cid)
            if c is None:
                sys.stderr.write("Error: No such object: %s\n" % cid)
                missing += 1
                continue
            sys.stdout.write("%s|/%s|%s|%s|%s|%s\n" % (cid, c["name"], c["project"], c["service"], instant(c["created"]),
                                                        "true" if c["running"] else "false"))
        return 1 if missing else 0
    if arguments[:1] == ["logs"]:
        return logs(arguments[1:])
    if arguments[:1] == ["fake-compose"]:
        return compose(arguments[1:])
    note(arguments, "unexpected.log")
    return 97


sys.exit(main(sys.argv[1:]))
'''


def load():
    """The script as a module (not run: its __name__ is not __main__)."""
    spec = importlib.util.spec_from_file_location("platform_logs", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def stamp(ns):
    seconds, fraction = divmod(ns, NS)
    return time.strftime("%Y-%m-%dT%H:%M:%S", time.gmtime(seconds)) + ".%09dZ" % fraction


def compact(ns):
    seconds, fraction = divmod(ns, NS)
    return time.strftime("%Y%m%dT%H%M%S", time.gmtime(seconds)) + ".%09dZ" % fraction


@unittest.skipUnless(LINUX, NOT_LINUX)
class Stack(unittest.TestCase):
    """A stand-in docker with its containers, an archive's root, and the script run as the cron and deploy.sh run it."""

    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.base = pathlib.Path(scratch.name)
        self.docker_home = self.base / "docker"
        self.docker_home.mkdir()
        self.bin = self.base / "bin"
        self.bin.mkdir()
        (self.bin / "docker").write_text("#!%s\n%s" % (sys.executable, FAKE), encoding="utf-8")
        (self.bin / "docker").chmod(0o755)
        self.root = self.base / "logs"
        self.archive = self.root / "platform"
        self.state = {"containers": {}}
        self.write()
        self.now = time.time_ns()

    def environment(self):
        return {**os.environ, "PATH": "%s:%s" % (self.bin, os.environ.get("PATH", "")), "FAKE_DOCKER": str(self.docker_home)}

    def write(self):
        (self.docker_home / "state.json").write_text(json.dumps(self.state), encoding="utf-8")

    def read(self):
        self.state = json.loads((self.docker_home / "state.json").read_text(encoding="utf-8"))
        return self.state

    def add(self, container_id, name, service, lines, project="platform", running=True, created=None):
        self.state["containers"][container_id] = {
            "name": name, "project": project, "service": service, "running": running,
            "created": created if created is not None else self.now - 3 * 24 * 3600 * NS,
            "lines": [[ns, text] for ns, text in lines]}
        self.write()

    def append(self, container_id, *lines):
        self.read()["containers"][container_id]["lines"] += [[ns, text] for ns, text in lines]
        self.write()

    def run_script(self, *arguments, timeout=120):
        return subprocess.run([sys.executable, "-B", str(SCRIPT), "--root", str(self.root), *arguments], env=self.environment(),
                              capture_output=True, text=True, timeout=timeout)

    def archives(self, service):
        folder = self.archive / service
        return sorted(name for name in os.listdir(folder) if not name.startswith(".")) if folder.is_dir() else []

    def lines(self, service, name=None):
        """The lines of a service's archives, in the order of their names (their windows), each as Docker printed it."""
        found = []
        for archive in [name] if name else self.archives(service):
            with gzip.open(self.archive / service / archive, "rt", encoding="utf-8") as handle:
                found += handle.read().splitlines()
        return found

    def texts(self, service):
        return [line.split(" ", 1)[1] for line in self.lines(service)]

    def saved_state(self):
        return json.loads((self.archive / "state.json").read_text(encoding="utf-8"))["containers"]

    def calls(self, file="calls.log"):
        path = self.docker_home / file
        return path.read_text(encoding="utf-8").splitlines() if path.exists() else []

    def leftovers(self):
        return [path.name for path in self.archive.rglob(".*") if path.name not in (".lock",)] if self.archive.exists() else []

    def assertNothingUnexpected(self):
        self.assertEqual([], self.calls("unexpected.log"))

    def alive_followers(self):
        """The stand-in's `docker logs --follow` processes that still run (each notes its pid as it starts)."""
        alive = []
        folder = self.docker_home / "followers"
        for pid in os.listdir(folder) if folder.is_dir() else []:
            try:
                os.kill(int(pid), 0)
                alive.append(pid)
            except ProcessLookupError:
                pass
        return alive


class SaveTests(Stack):
    """The nightly cron: each container saved from where its last save ended."""

    def test_a_container_never_saved_gives_its_last_day_then_each_save_starts_where_the_last_one_ended(self):
        hour = 3600 * NS
        self.add(API, "platform-api-1", "api", [(self.now - 30 * hour, "older than a day"), (self.now - 2 * hour, "one"),
                                                 (self.now - hour, "two")])
        first = self.run_script("save", "platform")
        self.assertEqual(0, first.returncode, first.stderr)
        self.assertEqual(["one", "two"], self.texts("api"))
        [name] = self.archives("api")
        start, end, short = re.match(r"^(.+)--(.+)--([0-9a-f]{12})\.log\.gz$", name).groups()
        self.assertEqual(API[:12], short)
        until = self.saved_state()[API]["until"]
        self.assertEqual(compact(until), end)
        # Its window: the last day (24 h before the run), to two seconds before the run.
        self.assertLess(abs(time.time_ns() - 2 * NS - until), 10 * NS)
        self.assertLess(abs(load().read_compact(start) - (until + 2 * NS - 24 * hour)), 10 * NS)

        # A line now, then a save once it is older than the margin: that line alone, in an archive that starts where the last ended.
        self.append(API, (time.time_ns(), "three"))
        time.sleep(2.2)
        second = self.run_script("save", "platform")
        self.assertEqual(0, second.returncode, second.stderr)
        self.assertEqual(["one", "two", "three"], self.texts("api"))
        later = sorted(self.archives("api"))[1]
        self.assertTrue(later.startswith(compact(until + 1) + "--"), later)
        self.assertNothingUnexpected()

    def test_the_archive_is_the_deploy_users_alone(self):
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        result = subprocess.run([sys.executable, "-B", str(SCRIPT), "--root", str(self.root), "save", "platform"],
                                env=self.environment(), capture_output=True, text=True, timeout=120, umask=0o022)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(0o700, stat.S_IMODE(self.archive.stat().st_mode))

    def test_a_container_made_after_the_day_began_is_saved_from_its_first_line(self):
        made = self.now - 3 * 3600 * NS
        self.add(GREEN, "platform-gamehost-green-1", "gamehost-green", [(made + NS, "first"), (self.now - 3600 * NS, "later")], created=made)
        result = self.run_script("save", "platform")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(["first", "later"], self.texts("gamehost-green"))
        self.assertTrue(self.archives("gamehost-green")[0].startswith(compact(made) + "--"))

    def test_a_stopped_container_is_saved_and_no_other_projects_container_is_ever_read(self):
        self.add(BLUE, "platform-gamehost-blue-1", "gamehost-blue", [(self.now - 3600 * NS, "drained")], running=False)
        self.add(CASINO, "casino-dev-api-1", "api", [(self.now - 3600 * NS, "not ours")], project="casino-dev")
        # A docker ps that lists every container, whatever its filter: the project is told again from each one's own inspect.
        self.state["ignore_filter"] = True
        self.write()
        result = self.run_script("save", "platform")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(["drained"], self.texts("gamehost-blue"))
        self.assertEqual([], self.archives("api"))
        self.assertEqual([], [call for call in self.calls() if call.startswith("logs") and CASINO in call])
        self.assertEqual({BLUE}, set(self.saved_state()))

    def test_a_container_that_could_not_be_saved_is_said_and_the_next_night_saves_it_from_where_it_stood(self):
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        self.add(WORKER, "platform-worker-1", "worker", [(self.now - 3600 * NS, "worker line")])
        self.state["fail_logs"] = [WORKER]
        self.write()
        failed = self.run_script("save", "platform")
        self.assertEqual(1, failed.returncode, failed.stdout)
        self.assertIn("platform-worker-1 not saved", failed.stderr)
        self.assertIn("the log could not be read", failed.stderr)
        self.assertEqual(["api line"], self.texts("api"))
        self.assertEqual([], self.archives("worker"))
        self.assertEqual({API}, set(self.saved_state()))

        self.read()["fail_logs"] = []
        self.write()
        again = self.run_script("save", "platform")
        self.assertEqual(0, again.returncode, again.stderr)
        self.assertEqual(["worker line"], self.texts("worker"))
        self.assertEqual(["api line"], self.texts("api"))

    def test_containers_that_cannot_be_listed_save_nothing_and_say_so(self):
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        self.state["fail_ps"] = True
        self.write()
        result = self.run_script("save", "platform")
        self.assertEqual(1, result.returncode)
        self.assertIn("could not be listed", result.stderr)
        self.assertIn("Cannot connect to the Docker daemon", result.stderr)
        self.assertEqual([], self.archives("api"))

    def test_archives_that_ended_more_than_fourteen_days_ago_are_removed_and_nothing_else(self):
        day = 24 * 3600 * NS
        folder = self.archive / "worker"
        folder.mkdir(parents=True)
        old = "%s--%s--%s.log.gz" % (compact(self.now - 16 * day), compact(self.now - 15 * day), WORKER[:12])
        kept = "%s--%s--%s.log.gz" % (compact(self.now - 14 * day + 3600 * NS), compact(self.now - 13 * day), WORKER[:12])
        for name in (old, kept, "notes.txt", ".%s-41.part.gz" % WORKER[:12], ".%s-42.follow" % WORKER[:12]):
            (folder / name).write_bytes(b"x")
        stale = (self.now - 2 * day) // NS
        os.utime(folder / (".%s-41.part.gz" % WORKER[:12]), (stale, stale))
        result = self.run_script("save", "platform")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(sorted([kept, "notes.txt", ".%s-42.follow" % WORKER[:12]]), sorted(os.listdir(folder)))
        self.assertIn("removed 1 archives ended more than 14 days ago; 1 archives kept", result.stdout)

    def test_nothing_is_written_below_the_disks_floor(self):
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        module = load()
        with mock.patch.dict(os.environ, self.environment()), mock.patch.object(module, "FLOOR_BYTES", 1 << 62):
            code = module.save(str(self.archive), "platform")
        self.assertEqual(1, code)
        self.assertEqual([], self.archives("api"))
        self.assertNotIn(API, self.saved_state())

    def test_a_state_that_cannot_be_read_is_set_aside_and_said(self):
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        self.archive.mkdir(parents=True)
        (self.archive / "state.json").write_text("{not json", encoding="utf-8")
        result = self.run_script("save", "platform")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("could not be read", result.stderr)
        self.assertEqual(1, len(list(self.archive.glob("state.json.unread-*"))))
        self.assertEqual(["api line"], self.texts("api"))
        self.assertIn(API, self.saved_state())


class KeepTests(Stack):
    """Around a command that recreates and removes containers: what the gone ones wrote, to their last line."""

    def keep(self, *command, timeout=120):
        return self.run_script("keep", "platform", "--", "docker", "fake-compose", *command, timeout=timeout)

    def test_a_container_the_command_recreates_keeps_its_log_to_its_last_line_and_the_rest_is_left_to_docker(self):
        hour = 3600 * NS
        self.add(API, "platform-api-1", "api", [(self.now - hour, "an hour ago"), (self.now - 3 * NS, "just before"),
                                                 (self.now - NS, "a moment ago")])
        self.add(WORKER, "platform-worker-1", "worker", [(self.now - hour, "the worker runs on")])
        result = self.keep("recreate", API, API_AGAIN, "shutting down", "stopped")
        self.assertEqual(0, result.returncode, result.stderr)
        # One archive, every line once: what keep looked back on, what its follower saw — the line of a moment ago, which the look back
        # left to it — and the lines written as Compose stopped the container.
        self.assertEqual(["an hour ago", "just before", "a moment ago", "shutting down", "stopped"], self.texts("api"))
        self.assertIn("kept platform-api-1, gone with the command: 5 lines", result.stdout)
        # The api's new container and the worker: still in Docker, for the nightly save — nothing kept, no entry moved.
        self.assertEqual([], self.archives("worker"))
        self.assertEqual({}, self.saved_state())
        self.assertEqual([], self.leftovers())
        self.assertNothingUnexpected()

    def test_the_gone_containers_entry_goes_and_the_others_stay_where_they_were(self):
        self.archive.mkdir(parents=True)
        saved = self.now - 3600 * NS
        (self.archive / "state.json").write_text(json.dumps({"containers": {
            API: {"until": saved, "name": "platform-api-1", "service": "api"},
            WORKER: {"until": saved, "name": "platform-worker-1", "service": "worker"}}}), encoding="utf-8")
        self.add(API, "platform-api-1", "api", [(saved, "saved already"), (self.now - 60 * NS, "since the save")])
        self.add(WORKER, "platform-worker-1", "worker", [(self.now - 60 * NS, "worker")])
        result = self.keep("recreate", API, API_AGAIN, "bye")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(["since the save", "bye"], self.texts("api"))
        self.assertTrue(self.archives("api")[0].startswith(compact(saved + 1) + "--"))
        self.assertEqual({WORKER: {"until": saved, "name": "platform-worker-1", "service": "worker"}}, self.saved_state())

    def test_a_container_the_command_makes_and_removes_leaves_its_log(self):
        self.add(BLUE, "platform-gamehost-blue-1", "gamehost-blue", [(self.now - 3600 * NS, "serving")])
        result = self.keep("make-and-remove", GREEN, "platform-gamehost-green-1", "gamehost-green")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(["first line", "never healthy"], self.texts("gamehost-green"))
        self.assertEqual([], self.archives("gamehost-blue"))

    def test_the_command_runs_once_and_its_exit_code_is_the_scripts_whatever_becomes_of_the_keeping(self):
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        kept = self.keep("ran", "0")
        self.assertEqual(0, kept.returncode, kept.stderr)
        self.assertIn("the command speaks", kept.stdout)

        self.read()["fail_ps"] = True
        self.write()
        unkept = self.keep("ran", "7")
        self.assertEqual(7, unkept.returncode)
        self.assertIn("the logs are not kept around this command", unkept.stderr)
        self.assertIn("the command speaks", unkept.stdout)
        self.assertEqual(["ran", "ran"], self.calls("ran.log"))

        missing = self.run_script("keep", "platform", "--", str(self.base / "no-such-command"))
        self.assertEqual(127, missing.returncode)

    def test_the_command_has_the_stdin_and_umask_keep_was_given_and_no_docker_call_reads_that_stdin(self):
        # A deploy may be a script bash reads from ssh's stdin: a docker call that read it would swallow the rest of the deploy, as
        # `docker exec -i` once did. The command reads a second late: the followers keep started before it, had one taken that stdin,
        # would have taken it first. And the archive's mode is its own, not a umask the rollout would inherit.
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        self.read()["read_stdin"] = True
        self.write()
        out = self.base / "out"
        out.mkdir()
        command = 'sleep 1; cat > "%s/stdin"; umask > "%s/umask"' % (out, out)
        result = subprocess.run([sys.executable, "-B", str(SCRIPT), "--root", str(self.root), "keep", "platform", "--",
                                 "sh", "-c", command], env=self.environment(), input="the rest of the deploy\n",
                                capture_output=True, text=True, timeout=120, umask=0o022)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("following 1 containers of platform", result.stdout)
        self.assertEqual("the rest of the deploy\n", (out / "stdin").read_text(encoding="utf-8"))
        self.assertEqual("0022", (out / "umask").read_text(encoding="utf-8").strip())
        self.assertEqual([], self.calls("stdin.log"))
        self.assertEqual(0o700, stat.S_IMODE(self.archive.stat().st_mode))

    def test_a_held_lock_lets_the_command_run_unkept(self):
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        module = load()
        self.archive.mkdir(parents=True)
        with mock.patch.dict(os.environ, self.environment()), mock.patch.object(module, "KEEP_LOCK_SECONDS", 1):
            held = module.locked(str(self.archive), 1)
            self.addCleanup(held.close)
            code = module.keep(str(self.archive), "platform", ["docker", "fake-compose", "ran", "3"])
        self.assertEqual(3, code)
        self.assertEqual(["ran"], self.calls("ran.log"))
        self.assertEqual([], [call for call in self.calls() if call.startswith("logs")])

    def test_no_follower_outlives_the_command(self):
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        self.add(WORKER, "platform-worker-1", "worker", [(self.now - 3600 * NS, "worker line")])
        result = self.keep("recreate", API, API_AGAIN, "bye")
        self.assertEqual(0, result.returncode, result.stderr)
        followers = [call for call in self.calls() if call.startswith("logs") and "--follow" in call]
        self.assertGreaterEqual(len(followers), 2, self.calls())
        self.assertEqual([], self.alive_followers())

    def test_an_error_nobody_foresaw_before_the_command_lets_it_run_unkept_and_stops_what_was_started(self):
        # The api's follower is started, then the worker's look back fails as nothing here foresaw, then the watcher cannot start:
        # either way the command runs, once, with its exit code, and no follower is left to run on (a running container's would
        # never end).
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api line")])
        self.add(WORKER, "platform-worker-1", "worker", [(self.now - 3600 * NS, "worker line")])
        module = load()
        real = module.logs_into

        def the_second_fails(container, *rest):
            if container.service == "worker":
                raise ValueError("nobody foresaw this")
            return real(container, *rest)

        def no_thread(_self):
            raise RuntimeError("can't start new thread")

        started = []
        real_follower = module.follower

        def counted(*arguments):
            started.append(real_follower(*arguments))
            return started[-1]

        for name, patch, followers in (("logs_into", mock.patch.object(module, "logs_into", the_second_fails), 1),
                                       ("Watcher.start", mock.patch.object(module.Watcher, "start", no_thread), 2)):
            del started[:]
            with self.subTest(failing=name), mock.patch.dict(os.environ, self.environment()), patch, \
                    mock.patch.object(module, "follower", counted):
                code = module.keep(str(self.archive), "platform", ["docker", "fake-compose", "ran", "3"])
                self.assertEqual(3, code)
                self.assertEqual(followers, len(started))
                self.assertEqual([], [process.pid for process in started if process.poll() is None])
                self.assertEqual([], self.alive_followers())
                self.assertEqual([], self.leftovers())
        self.assertEqual(["ran", "ran"], self.calls("ran.log"))


class SearchTests(Stack):
    """The archives and the containers as they run now, merged by instant."""

    def search(self, *arguments):
        result = self.run_script("search", *arguments)
        self.assertEqual(0, result.returncode, result.stderr)
        return [line.split(" ", 2)[0] + " " + line.split(" ", 2)[2] for line in result.stdout.splitlines()]

    def test_the_archives_and_the_live_log_are_merged_by_instant_each_line_once(self):
        self.add(API, "platform-api-1", "api", [(self.now - 3600 * NS, "api archived")])
        self.add(WORKER, "platform-worker-1", "worker", [(self.now - 1800 * NS, "worker archived")])
        self.assertEqual(0, self.run_script("save", "platform").returncode)
        later = time.time_ns()
        self.append(API, (later, "api live"), (later + 2000, "api live again"))
        self.append(WORKER, (later + 1000, "worker live, between the api's two"))
        self.assertEqual(["api api archived", "worker worker archived", "api api live", "worker worker live, between the api's two",
                          "api api live again"], self.search())
        self.assertEqual(["worker worker archived"], self.search("--service", "worker", "--archive-only"))

    def test_level_reads_json_caddy_and_postgres_and_never_hides_a_line_it_cannot_read(self):
        t = self.now - 600 * NS
        pg = "2026-12-11 20:39:09.775 UTC [30] "
        self.add(POSTGRES, "platform-postgres-1", "postgres", [
            (t + 1, pg + "LOG:  checkpoint starting: time"), (t + 2, pg + "ERROR:  duplicate key value"),
            (t + 3, pg + "STATEMENT:  INSERT INTO game.x"), (t + 4, "\tVALUES ($1)"), (t + 5, pg + "LOG:  duration: 612.3 ms"),
            (t + 6, "\tLIMIT $1")])
        self.add(WORKER, "platform-worker-1", "worker", [
            (t + 7, '{"LogLevel":"Information","Message":"settled"}'), (t + 8, '{"LogLevel":"Warning","Message":"slow"}'),
            (t + 9, '{"LogLevel":"Error","Message":"failed"}'), (t + 10, "Unhandled exception. System.Exception: boom")])
        self.add(CADDY, "platform-caddy-1", "caddy", [(t + 11, '{"level":"info","msg":"handled"}'), (t + 12, '{"level":"error","msg":"dial"}')])
        self.assertEqual(["postgres " + pg + "ERROR:  duplicate key value", "postgres " + pg + "STATEMENT:  INSERT INTO game.x",
                          "postgres \tVALUES ($1)", 'worker {"LogLevel":"Warning","Message":"slow"}', 'worker {"LogLevel":"Error","Message":"failed"}',
                          "worker Unhandled exception. System.Exception: boom", 'caddy {"level":"error","msg":"dial"}'],
                         self.search("--level", "warning"))
        self.assertEqual(12, len(self.search()))

    def test_since_until_service_and_grep(self):
        hour = 3600 * NS
        self.add(API, "platform-api-1", "api", [(self.now - 3 * hour, "Three hours"), (self.now - 90 * 60 * NS, "ninety minutes"),
                                                 (self.now - 30 * 60 * NS, "THIRTY minutes")])
        self.add(WORKER, "platform-worker-1", "worker", [(self.now - 60 * 60 * NS, "worker minutes")])
        self.assertEqual(["api ninety minutes", "worker worker minutes", "api THIRTY minutes"], self.search("--since", "2h"))
        vietnam = time.strftime("%Y-%m-%dT%H:%M:%S+07:00", time.gmtime((self.now - 2 * hour) // NS + 7 * 3600))
        self.assertEqual(["api ninety minutes", "api THIRTY minutes"], self.search("--since", vietnam, "--service", "api"))
        self.assertEqual(["api Three hours"], self.search("--until", stamp(self.now - 2 * hour)))
        self.assertEqual(["api THIRTY minutes"], self.search("--grep", "thirty", "-i"))
        self.assertEqual([], self.search("--grep", "thirty"))

    def test_an_instant_without_its_offset_is_refused(self):
        result = self.run_script("search", "--since", "2026-12-12T10:00:00")
        self.assertEqual(2, result.returncode)
        self.assertIn("is not an instant with its offset", result.stderr)


class DeployScriptTests(unittest.TestCase):
    """deploy.sh runs its rollout under keep: every container the rollout recreates or removes — the api, the worker, the admin, the
    migrator, a game host colour, one it makes and removes — leaves its log first."""

    def test_the_deploy_runs_its_rollout_under_keep(self):
        text = (REPO / "deploy" / "scripts" / "deploy.sh").read_text(encoding="utf-8")
        runs = [line for line in text.splitlines() if "rollout.sh" in line and not line.lstrip().startswith("#")]
        self.assertEqual(['python3 -B deploy/scripts/platform-logs.py keep "$project" -- bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}"'],
                         runs)


if __name__ == "__main__":
    unittest.main()
