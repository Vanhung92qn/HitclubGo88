"""The VPS's sampler (deploy/scripts/host-sample.py; docs/THIET-KE-VONG-DOI-DU-LIEU.md §15), run against a stand-in machine — /proc and
/sys under HOST_SAMPLE_ROOT, a docker first on PATH — and its sums checked by hand. What is held: a sample says what the machine's counters
say over the minute since the previous run, or over one second without one (another boot, another format, too old); the processes of one
name in one container are one line; a process's command line, environment or any other file of it but stat, statm and cgroup is never
opened (each file opened is noted) and never ends up in a sample or the state; a held lock skips the run and writes nothing; the files
older than an hour go and never more than 120 stay; a sample that cannot be written is dropped and said, in one line; docker that fails
or hangs leaves the containers not measured (null), never empty; the run is bounded in time; --print writes nothing at all. Runs under
Linux (WSL Ubuntu on the machine this is written on): /proc, fcntl and SIGALRM are the system's."""
import importlib.util
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import time
import unittest
from unittest import mock

TOOLS = pathlib.Path(__file__).resolve().parent
REPO = TOOLS.parent
SCRIPT = REPO / "deploy" / "scripts" / "host-sample.py"
LINUX = sys.platform.startswith("linux")
NOT_LINUX = "this machine has no /proc, no fcntl and no SIGALRM: not Linux"

SECRET = "SECRET-7f3a9c-password"
BOOT = "5c1d0e8a-3f6b-4a2e-9d71-0b8c2f4e6a10"
OTHER_BOOT = "0f0e0d0c-0b0a-4909-8807-060504030201"
UPTIME = 2795229
POSTGRES = "a" * 64
WORKER = "b" * 64
STOPPED = "c" * 64
MB = 1024 * 1024
PAGE = os.sysconf("SC_PAGE_SIZE") if LINUX else 4096
TICKS = os.sysconf("SC_CLK_TCK") if LINUX else 100

# What the worker's reader takes (Platform.Infrastructure.Maintenance.HostSamples): every field, and nothing else.
FIELDS = {"taken_at_ms", "window_ms", "cores", "cpu_milli", "memory_bytes", "memory_available_bytes", "swap_bytes", "swap_free_bytes",
          "load_hundredths", "uptime_seconds", "processes", "zombies", "network", "disk_io", "containers", "top"}

DOCKER = r'''#!/usr/bin/env bash
# The stand-in docker: what `docker ps` would say ($DOCKER_PS), or a daemon that refuses (fail) or does not answer (hang).
case "${DOCKER_MODE:-answer}" in
  fail) echo "Cannot connect to the Docker daemon at unix:///var/run/docker.sock" >&2; exit 1 ;;
  hang) exec sleep 30 ;;
esac
cat "$DOCKER_PS"
'''


def load(root):
    """The script as a module, its machine at `root` (not run: its __name__ is not __main__)."""
    spec = importlib.util.spec_from_file_location("host_sample", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    module.ROOT = str(root)
    return module


def stat_line(pid, name, state, utime, stime, started):
    # After the name: state, ppid … utime (14th field), stime (15th) … starttime (22nd), as /proc/PID/stat has them.
    fields = [state, "1", str(pid), str(pid), "0", "-1", "4194560", "0", "0", "0", "0", str(utime), str(stime), "0", "0", "20", "0",
              "1", "0", str(started), "1000000", "500"] + ["0"] * 30
    return "%d (%s) %s\n" % (pid, name, " ".join(fields))


class Machine:
    """A stand-in for /proc and /sys, its counters set by each call of set()."""

    def __init__(self, root):
        self.root = pathlib.Path(root)

    def write(self, relative, text):
        target = self.root / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(text)

    def set(self, *, cpu_busy, cpu_idle, rx, tx, read_sectors, written_sectors, postgres_usec, worker_usec, ticks, uptime=UPTIME,
            late=()):
        # user nice system idle iowait irq softirq steal: busy in user, idle in idle.
        self.write("proc/stat", "cpu  %d 0 0 %d 0 0 0 0 0 0\n" % (cpu_busy, cpu_idle)
                   + "".join("cpu%d 1 0 0 1 0 0 0 0 0 0\n" % i for i in range(8)) + "intr 1 2 3\nctxt 4\n")
        self.write("proc/meminfo", "MemTotal:       16375780 kB\nMemFree:         2000000 kB\nMemAvailable:    9826720 kB\n"
                                   "SwapTotal:       4194300 kB\nSwapFree:        3464560 kB\n")
        self.write("proc/loadavg", "1.11 2.29 2.97 4/853 3260767\n")
        self.write("proc/uptime", "%d.12 22000000.00\n" % uptime)
        self.write("proc/sys/kernel/random/boot_id", BOOT + "\n")
        self.write("proc/net/route", "Iface\tDestination\tGateway\tFlags\tRefCnt\tUse\tMetric\tMask\tMTU\tWindow\tIRTT\n"
                                     "docker0\tAC110000\t00000000\t0001\t0\t0\t0\t0000FFFF\t0\t0\t0\n"
                                     "eth0\t00000000\t01C1334F\t0003\t0\t0\t0\t00000000\t0\t0\t0\n")
        self.write("proc/net/dev", "Inter-|   Receive |  Transmit\n face |bytes packets|bytes packets\n"
                                   "    lo: 999999 1 0 0 0 0 0 0 999999 1 0 0 0 0 0 0\n"
                                   "  eth0: %d 10 0 0 0 0 0 0 %d 20 0 0 0 0 0 0\n" % (rx, tx))
        self.write("proc/diskstats", "253 0 vda 100 0 %d 50 300 0 %d 60 0 100 110\n" % (read_sectors, written_sectors)
                                     + "253 1 vda1 100 0 99999 50 300 0 99999 60 0 100 110\n   7 0 loop0 1 0 99999 0 0 0 0 0 0 0 0\n")
        for identity, usec, current, inactive in ((POSTGRES, postgres_usec, 2300 * MB, 100 * MB), (WORKER, worker_usec, 180 * MB, 10 * MB)):
            scope = "sys/fs/cgroup/system.slice/docker-%s.scope/" % identity
            self.write(scope + "cpu.stat", "usage_usec %d\nuser_usec 1\nsystem_usec 1\n" % usec)
            self.write(scope + "memory.current", "%d\n" % current)
            self.write(scope + "memory.stat", "anon 1\nfile 2\ninactive_file %d\nactive_file 3\n" % inactive)
        # Three Postgres processes, the worker's dotnet, a zombie on the host, and a name with a ")" in it.
        processes = [
            (101, "postgres", "S", POSTGRES, ticks[0], 5000, 3000, 1101),
            (102, "postgres", "S", POSTGRES, ticks[1], 5000, 3000, 1102),
            (103, "postgres", "S", POSTGRES, ticks[2], 9000, 1000, 1103),
            (201, "dotnet", "S", WORKER, ticks[3], 40000, 10000, 1201),
            (301, "defunct", "Z", None, 0, 0, 0, 1301),
            (302, "sd)pam (x", "S", None, ticks[4], 2000, 1000, 1302),
        ] + list(late)
        for pid, name, state, container, spent, resident, shared, started in processes:
            self.write("proc/%d/stat" % pid, stat_line(pid, name, state, spent, 0, started))
            self.write("proc/%d/statm" % pid, "100000 %d %d 10 0 2000 0\n" % (resident, shared))
            self.write("proc/%d/cgroup" % pid, "0::/system.slice/docker-%s.scope\n" % container if container else "0::/user.slice\n")
            # What may hold a password: present, never to be read.
            self.write("proc/%d/cmdline" % pid, "%s\0-c\0password=%s\0" % (name, SECRET))
            self.write("proc/%d/environ" % pid, "PGPASSWORD=%s\0HOME=/home/%s\0" % (SECRET, SECRET))
            self.write("proc/%d/status" % pid, "Name:\t%s\nUid:\t1000\n" % name)
        self.write("proc/self/stat", "not a process directory\n")


@unittest.skipUnless(LINUX, NOT_LINUX)
class SamplerRun(unittest.TestCase):
    """The script run as cron runs it, against the stand-in machine."""

    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        base = pathlib.Path(scratch.name)
        self.home = base / "home"
        self.state_dir = self.home / "deploy-state"
        self.samples = self.state_dir / "host-sample"
        self.bin = base / "bin"
        self.bin.mkdir()
        (self.bin / "docker").write_text(DOCKER)
        (self.bin / "docker").chmod(0o755)
        self.ps = base / "docker-ps"
        self.ps.write_text("%s\tplatform-postgres-1\trunning\n%s\tplatform-worker-1\trunning\n%s\tplatform-gamehost-green-1\texited\n"
                           "%s\tnot a name\trunning\n" % (POSTGRES, WORKER, STOPPED, "d" * 64))
        self.machine = Machine(base / "root")
        self.machine.set(cpu_busy=1000, cpu_idle=9000, rx=1_000_000, tx=2_000_000, read_sectors=1000, written_sectors=2000,
                         postgres_usec=10_000_000, worker_usec=5_000_000, ticks=(100, 100, 100, 100, 100))

    def run_script(self, *arguments, docker="answer"):
        environment = {**os.environ, "HOME": str(self.home), "HOST_SAMPLE_ROOT": str(self.machine.root),
                       "PATH": "%s:%s" % (self.bin, os.environ.get("PATH", "")), "DOCKER_PS": str(self.ps), "DOCKER_MODE": docker}
        return subprocess.run([sys.executable, "-B", str(SCRIPT), *arguments], env=environment, capture_output=True, text=True, timeout=60)

    def written(self):
        return sorted(self.samples.glob("sample-*.json")) if self.samples.is_dir() else []

    def previous_run(self, seconds_ago=60, state_format=2, boot=BOOT):
        """The state a run `seconds_ago` left: the machine's counters as they are now, before set() moves them on."""
        module = load(self.machine.root)
        with mock.patch.dict(os.environ, {"PATH": "%s:%s" % (self.bin, os.environ.get("PATH", "")), "DOCKER_PS": str(self.ps)}):
            look = module.look(module.containers())
        self.state_dir.mkdir(parents=True, exist_ok=True)
        (self.state_dir / "host-sample.state").write_text(json.dumps(
            {"format": state_format, "monotonic": time.monotonic() - seconds_ago, "boot": boot, "look": look}))

    def test_a_run_writes_one_sample_of_the_minute_since_the_previous_run(self):
        self.previous_run(seconds_ago=60)
        # A minute on: a quarter of the CPU busy, 6 MB in and 12 MB out, the disk read and written, Postgres a core and a half, the worker
        # half a core, its process the same.
        self.machine.set(cpu_busy=3500, cpu_idle=16500, rx=7_000_000, tx=14_000_000, read_sectors=1000 + 60 * 2000,
                         written_sectors=2000 + 60 * 4000, postgres_usec=10_000_000 + 90_000_000, worker_usec=5_000_000 + 30_000_000,
                         ticks=(100 + 3000, 100 + 3000, 100 + 3000, 100 + 3000, 100))
        answer = self.run_script()
        self.assertEqual(0, answer.returncode, answer.stderr)
        self.assertEqual("", answer.stderr)
        files = self.written()
        self.assertEqual(1, len(files))
        found = json.loads(files[0].read_text())
        self.assertEqual(FIELDS, set(found))
        self.assertEqual("sample-%013d.json" % found["taken_at_ms"], files[0].name)
        self.assertAlmostEqual(60000, found["window_ms"], delta=1500)
        self.assertEqual(8, found["cores"])
        # 2,500 busy ticks of 10,000: a quarter of 8 cores — a ratio, exact whatever the seconds.
        self.assertEqual(2000, found["cpu_milli"])
        self.assertEqual(16375780 * 1024, found["memory_bytes"])
        self.assertEqual(9826720 * 1024, found["memory_available_bytes"])
        self.assertEqual([4194300 * 1024, 3464560 * 1024], [found["swap_bytes"], found["swap_free_bytes"]])
        self.assertEqual([111, 229, 297], found["load_hundredths"])
        self.assertEqual(2795229, found["uptime_seconds"])
        self.assertEqual((6, 1), (found["processes"], found["zombies"]))
        seconds = found["window_ms"] / 1000
        self.assertEqual("eth0", found["network"]["interface"])
        self.assertAlmostEqual(6_000_000 / seconds, found["network"]["rx_bytes_per_second"], delta=2000)
        self.assertAlmostEqual(12_000_000 / seconds, found["network"]["tx_bytes_per_second"], delta=4000)
        # vda only: its partition and the loop device are not counted.
        self.assertAlmostEqual(60 * 2000 * 512 / seconds, found["disk_io"]["read_bytes_per_second"], delta=20000)
        self.assertAlmostEqual(60 * 4000 * 512 / seconds, found["disk_io"]["write_bytes_per_second"], delta=40000)
        containers = {c["name"]: c for c in found["containers"]}
        self.assertEqual(["platform-postgres-1", "platform-worker-1", "platform-gamehost-green-1"], [c["name"] for c in found["containers"]])
        self.assertAlmostEqual(1500, containers["platform-postgres-1"]["cpu_milli"], delta=30)
        self.assertEqual(2200 * MB, containers["platform-postgres-1"]["memory_bytes"])  # current less the inactive file cache
        self.assertAlmostEqual(500, containers["platform-worker-1"]["cpu_milli"], delta=15)
        self.assertEqual(("exited", None, None), (containers["platform-gamehost-green-1"]["state"],
                                                 containers["platform-gamehost-green-1"]["cpu_milli"], containers["platform-gamehost-green-1"]["memory_bytes"]))
        top = {(p["name"], p["container"]): p for p in found["top"]}
        postgres = top[("postgres", "platform-postgres-1")]
        self.assertEqual(3, postgres["count"])
        self.assertAlmostEqual(3 * 3000 * 1000 / (TICKS * seconds), postgres["cpu_milli"], delta=30)
        # Private memory: resident less shared, summed over the three.
        self.assertEqual(((5000 - 3000) * 2 + (9000 - 1000)) * PAGE, postgres["memory_bytes"])
        self.assertEqual(1, top[("dotnet", "platform-worker-1")]["count"])
        self.assertIn(("sd)pam (x", None), top)
        self.assertIn(("defunct", None), top)
        self.assertEqual(sorted(found["top"], key=lambda p: (-p["cpu_milli"], -p["memory_bytes"], p["name"])), found["top"])
        # The next run starts from this one's look, of this boot.
        state = json.loads((self.state_dir / "host-sample.state").read_text())
        self.assertEqual((2, BOOT), (state["format"], state["boot"]))

    def test_a_process_started_within_the_minute_has_all_its_time_counted(self):
        self.previous_run(seconds_ago=60)
        # A renderer that started half a minute ago and has burnt half a core since; one that started long before, unseen by the previous
        # run (it was not read then): its time is not the window's, it counts nothing.
        late = [(401, "chrome", "S", None, 1500, 30000, 1000, (UPTIME + 30) * TICKS),
                (402, "chrome", "S", None, 99999, 30000, 1000, 5000)]
        self.machine.set(cpu_busy=3500, cpu_idle=16500, rx=7_000_000, tx=14_000_000, read_sectors=1000, written_sectors=2000,
                         postgres_usec=10_000_000, worker_usec=5_000_000, ticks=(100, 100, 100, 100, 100), late=late)
        answer = self.run_script()
        self.assertEqual(0, answer.returncode, answer.stderr)
        found = json.loads(self.written()[0].read_text())
        chrome = next(p for p in found["top"] if p["name"] == "chrome")
        self.assertEqual(2, chrome["count"])
        self.assertAlmostEqual(1500 * 1000 / (TICKS * found["window_ms"] / 1000), chrome["cpu_milli"], delta=15)

    def test_counters_that_went_back_since_the_previous_run_measure_over_one_second_or_say_not_measured(self):
        # The machine's CPU behind the previous run's: not the same run of time — measured over one second instead.
        self.machine.set(cpu_busy=900_000, cpu_idle=9_000_000, rx=1_000_000, tx=2_000_000, read_sectors=1000, written_sectors=2000,
                         postgres_usec=10_000_000, worker_usec=5_000_000, ticks=(100, 100, 100, 100, 100))
        self.previous_run(seconds_ago=60)
        self.machine.set(cpu_busy=1000, cpu_idle=9000, rx=1_000_000, tx=2_000_000, read_sectors=1000, written_sectors=2000,
                         postgres_usec=10_000_000, worker_usec=5_000_000, ticks=(100, 100, 100, 100, 100))
        answer = self.run_script()
        self.assertEqual(0, answer.returncode, answer.stderr)
        self.assertAlmostEqual(1000, json.loads(self.written()[0].read_text())["window_ms"], delta=500)

    def test_without_a_previous_run_of_this_boot_and_format_it_measures_over_one_second(self):
        for case, state in (("no state", None), ("another format", {"state_format": 1}), ("another boot", {"boot": OTHER_BOOT}),
                            ("too old", {"seconds_ago": 400}), ("too young: a run by hand just after", {"seconds_ago": 3})):
            with self.subTest(case):
                for leftover in self.written():
                    leftover.unlink()
                (self.state_dir / "host-sample.state").unlink(missing_ok=True)
                if state is not None:
                    self.previous_run(**state)
                answer = self.run_script()
                self.assertEqual(0, answer.returncode, answer.stderr)
                found = json.loads(self.written()[-1].read_text())
                self.assertAlmostEqual(1000, found["window_ms"], delta=500)

    def test_a_command_line_or_an_environment_never_reaches_a_sample_or_the_state(self):
        self.previous_run()
        answer = self.run_script()
        self.assertEqual(0, answer.returncode, answer.stderr)
        texts = [path.read_text() for path in self.written()] + [(self.state_dir / "host-sample.state").read_text()]
        self.assertEqual(2, len(texts))
        for text in texts:
            self.assertIn("postgres", text)  # it saw the processes
            self.assertNotIn(SECRET, text)
            self.assertNotIn("password", text)

    def test_a_held_lock_skips_the_run_and_writes_nothing(self):
        import fcntl
        self.state_dir.mkdir(parents=True)
        with open(self.state_dir / "host-sample.lock", "a") as lock:
            fcntl.flock(lock, fcntl.LOCK_EX)
            answer = self.run_script()
        self.assertEqual(1, answer.returncode)
        self.assertIn("skipped: the previous run still holds the lock", answer.stderr)
        self.assertEqual([], self.written())
        self.assertFalse((self.state_dir / "host-sample.state").exists())

    def test_the_deploy_lock_is_not_its_lock(self):
        # tools/vps.sh and deploy.sh hold production.lock through a whole deploy: the sampler must run on regardless.
        import fcntl
        self.state_dir.mkdir(parents=True)
        with open(self.state_dir / "production.lock", "a") as lock:
            fcntl.flock(lock, fcntl.LOCK_EX)
            answer = self.run_script()
        self.assertEqual(0, answer.returncode, answer.stderr)
        self.assertEqual(1, len(self.written()))

    def test_files_older_than_an_hour_go_and_no_more_than_120_stay(self):
        self.samples.mkdir(parents=True)
        now = int(time.time() * 1000)
        old = [self.samples / ("sample-%013d.json" % (now - 2 * 3600 * 1000 - i)) for i in range(3)]
        recent = [self.samples / ("sample-%013d.json" % (now - 60_000 * (i + 1))) for i in range(3)]
        for path in old + recent:
            path.write_text("{}")
        half = self.samples / ".sample-1.json.tmp"
        half.write_text("{")
        os.utime(half, (time.time() - 1200, time.time() - 1200))
        other = self.samples / "notes.txt"
        other.write_text("kept")
        self.assertEqual(0, self.run_script().returncode)
        self.assertTrue(all(not path.exists() for path in old))
        self.assertTrue(all(path.exists() for path in recent))
        self.assertFalse(half.exists())
        self.assertTrue(other.exists())
        self.assertEqual(4, len(self.written()))

        many = [self.samples / ("sample-%013d.json" % (now - 1000 * (i + 1))) for i in range(130)]
        for path in many:
            path.write_text("{}")
        self.assertEqual(0, self.run_script().returncode)
        kept = self.written()
        self.assertEqual(120, len(kept))
        # The newest stay: the one just written among them.
        self.assertEqual(max(int(p.name[7:20]) for p in kept), int(kept[-1].name[7:20]))
        self.assertGreater(int(kept[-1].name[7:20]), now)

    def test_a_sample_that_cannot_be_written_is_dropped_and_said(self):
        self.state_dir.mkdir(parents=True)
        # Where its directory should be, a file: as a full disk, every write refused.
        self.samples.write_text("in the way")
        answer = self.run_script()
        self.assertEqual(2, answer.returncode)
        self.assertIn("no sample: it could not be written", answer.stderr)
        self.assertNotIn("Traceback", answer.stderr)
        self.assertEqual(1, len(answer.stderr.strip().splitlines()))
        self.assertTrue((self.state_dir / "host-sample.state").exists())

    def test_docker_that_refuses_leaves_the_containers_not_measured(self):
        self.previous_run()
        answer = self.run_script(docker="fail")
        self.assertEqual(0, answer.returncode, answer.stderr)
        found = json.loads(self.written()[0].read_text())
        self.assertIsNone(found["containers"])
        self.assertTrue(all(p["container"] is None for p in found["top"]))
        self.assertGreater(found["cpu_milli"], -1)

    def test_print_measures_and_writes_nothing(self):
        answer = self.run_script("--print")
        self.assertEqual(0, answer.returncode, answer.stderr)
        found = json.loads(answer.stdout)
        self.assertEqual(FIELDS, set(found))
        self.assertAlmostEqual(1000, found["window_ms"], delta=500)
        self.assertFalse(self.state_dir.exists())

    def test_an_argument_it_does_not_know_is_refused(self):
        answer = self.run_script("--now")
        self.assertEqual(2, answer.returncode)
        self.assertIn("usage", answer.stderr)
        self.assertFalse(self.state_dir.exists())


@unittest.skipUnless(LINUX, NOT_LINUX)
class SamplerParts(unittest.TestCase):
    """The parts, in this process: what it opens, how it bounds docker and itself, how it sums."""

    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.base = pathlib.Path(scratch.name)
        self.machine = Machine(self.base / "root")
        self.machine.set(cpu_busy=1000, cpu_idle=9000, rx=1, tx=2, read_sectors=3, written_sectors=4, postgres_usec=5, worker_usec=6,
                         ticks=(1, 2, 3, 4, 5))
        self.bin = self.base / "bin"
        self.bin.mkdir()
        (self.bin / "docker").write_text(DOCKER)
        (self.bin / "docker").chmod(0o755)
        self.ps = self.base / "docker-ps"
        self.ps.write_text("%s\tplatform-postgres-1\trunning\n%s\tplatform-worker-1\trunning\n" % (POSTGRES, WORKER))
        self.module = load(self.machine.root)
        patch = mock.patch.dict(os.environ, {"PATH": "%s:%s" % (self.bin, os.environ.get("PATH", "")), "DOCKER_PS": str(self.ps)})
        patch.start()
        self.addCleanup(patch.stop)

    def test_of_a_process_only_stat_statm_and_cgroup_are_opened(self):
        opened = []
        real_open = open

        def noting(file, *arguments, **keywords):
            opened.append(str(file))
            return real_open(file, *arguments, **keywords)

        with mock.patch("builtins.open", noting):
            listed = self.module.containers()
            self.module.look(listed)
            self.module.steady()
        root = str(self.machine.root)
        of_processes = [p[len(root):] for p in opened if p.startswith(root + "/proc/") and p[len(root) + 6:].split("/")[0].isdigit()]
        # It looked: the three files of each of the six processes.
        self.assertEqual(18, len(of_processes), opened)
        self.assertEqual({"stat", "statm", "cgroup"}, {p.rsplit("/", 1)[1] for p in of_processes})
        segments = [p[len(root):].split("/") for p in opened if p.startswith(root)]
        self.assertEqual(len(opened), len(segments), opened)
        for word in ("cmdline", "environ", "status", "exe", "cwd", "root", "fd", "maps", "smaps", "mounts", "mountinfo", "io", "task"):
            self.assertFalse([s for s in segments if word in s], word)

    def test_docker_that_does_not_answer_in_time_is_not_measured(self):
        self.module.DOCKER_SECONDS = 0.5
        with mock.patch.dict(os.environ, {"DOCKER_MODE": "hang"}):
            started = time.monotonic()
            self.assertIsNone(self.module.containers())
            self.assertLess(time.monotonic() - started, 5)

    def test_a_run_past_its_time_writes_no_sample(self):
        home = self.base / "home"
        module = self.module
        module.STATE_DIR = str(home / "deploy-state")
        module.SAMPLES = str(home / "deploy-state" / "host-sample")
        module.STATE = str(home / "deploy-state" / "host-sample.state")
        module.LOCK = str(home / "deploy-state" / "host-sample.lock")
        module.MOST_SECONDS = 1
        module.DOCKER_SECONDS = 10
        errors = []
        with mock.patch.dict(os.environ, {"DOCKER_MODE": "hang"}), mock.patch.object(module, "say", errors.append):
            self.assertEqual(2, module.main([]))
        self.assertEqual(["no sample: the run took more than 1 s"], errors)
        self.assertFalse((home / "deploy-state" / "host-sample").exists())

    def test_two_looks_make_the_sums_of_the_minute(self):
        module = self.module
        listed = module.containers()
        before = module.look(listed)
        self.machine.set(cpu_busy=1000 + 4000, cpu_idle=9000 + 4000, rx=1 + 600, tx=2 + 1200, read_sectors=3 + 60, written_sectors=4 + 120,
                         postgres_usec=5 + 120_000_000, worker_usec=6 + 600_000_000, ticks=(1 + 60, 2 + 60, 3 + 60, 4 + 12000, 5))
        after = module.look(listed)
        steady = module.steady()
        found = module.sample(before, after, 60.0, listed, steady, 1_795_770_000_000)
        self.assertEqual(4000, found["cpu_milli"])  # half of 8 cores
        self.assertEqual((10, 20), (found["network"]["rx_bytes_per_second"], found["network"]["tx_bytes_per_second"]))
        self.assertEqual((512, 1024), (found["disk_io"]["read_bytes_per_second"], found["disk_io"]["write_bytes_per_second"]))
        containers = {c["name"]: c for c in found["containers"]}
        self.assertEqual(2000, containers["platform-postgres-1"]["cpu_milli"])
        # 600 s of CPU in 60 s is ten cores on a machine of eight: never more than the machine.
        self.assertEqual(8000, containers["platform-worker-1"]["cpu_milli"])
        top = {(p["name"], p["container"]): p for p in found["top"]}
        self.assertEqual(round(180 * 1000 / (TICKS * 60)), top[("postgres", "platform-postgres-1")]["cpu_milli"])
        self.assertEqual(min(round(12000 * 1000 / (TICKS * 60)), 8000), top[("dotnet", "platform-worker-1")]["cpu_milli"])
        self.assertEqual(60000, found["window_ms"])

    def test_counters_that_went_back_are_not_measured_and_the_machines_cpu_refuses_the_window(self):
        module = self.module
        listed = module.containers()
        before = module.look(listed)
        # An interface reset, a disk gone and back, both containers restarted under their ids: nothing of them measured — never a 0.
        self.machine.set(cpu_busy=1000 + 400, cpu_idle=9000 + 400, rx=0, tx=0, read_sectors=0, written_sectors=0, postgres_usec=0,
                         worker_usec=0, ticks=(0, 0, 0, 0, 0))
        found = module.sample(before, module.look(listed), 60.0, listed, module.steady(), 1)
        self.assertEqual(4000, found["cpu_milli"])
        self.assertIsNone(found["network"])
        self.assertIsNone(found["disk_io"])
        self.assertEqual([None, None], [c["cpu_milli"] for c in found["containers"]])
        self.assertEqual([170 * MB, 2200 * MB], sorted(c["memory_bytes"] for c in found["containers"]))
        self.assertTrue(all(p["cpu_milli"] == 0 for p in found["top"]))
        # The machine's own CPU behind: the window is refused (the run measures over one second instead).
        self.machine.set(cpu_busy=500, cpu_idle=100, rx=0, tx=0, read_sectors=0, written_sectors=0, postgres_usec=0, worker_usec=0,
                         ticks=(0, 0, 0, 0, 0))
        with self.assertRaises(module.WentBack):
            module.sample(before, module.look(listed), 60.0, listed, module.steady(), 1)

    def test_past_the_bound_of_containers_the_running_ones_are_kept(self):
        module = self.module
        module.MOST_CONTAINERS = 2
        self.ps.write_text("%s\tleftover-1\texited\n%s\tleftover-2\tcreated\n%s\tplatform-postgres-1\trunning\n%s\tplatform-worker-1\trunning\n"
                           % ("e" * 64, "f" * 64, POSTGRES, WORKER))
        self.assertEqual(["platform-postgres-1", "platform-worker-1"], sorted(c["name"] for c in module.containers().values()))

    def test_a_machine_without_a_default_route_or_a_disk_leaves_them_not_measured(self):
        module = self.module
        self.machine.write("proc/net/route", "Iface\tDestination\tGateway\n")
        self.machine.write("proc/diskstats", "   7 0 loop0 1 0 99999 0 0 0 0 0 0 0 0\n")
        listed = module.containers()
        found = module.sample(module.look(listed), module.look(listed), 60.0, listed, module.steady(), 1)
        self.assertIsNone(found["network"])
        self.assertIsNone(found["disk_io"])


if __name__ == "__main__":
    unittest.main()
