"""Tests of deploy/scripts/switch.sh: a colour switch by hand on production, under production's lock, and only while the
deploy checkout is at the commit production's record names (review P4.6 round 2)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import time
import unittest

from hermetic import argv, needs, reached, refusing, seen_by_bash, workstation_tools

SWITCH = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "switch.sh"
# Which stack the server runs (a relay's receiving server, or the production stack alone): the real script, in the stub checkout.
RELAY_ROLE = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "relay-role.sh"
# The stub of platform-logs.py (its own tests: tools/test_platform_logs.py): it notes how keep was asked, then runs the command it wraps.
KEEP = """import os, subprocess, sys
arguments = sys.argv[1:]
cut = arguments.index("--")
with open(os.path.join(os.environ["HOME"], "kept"), "w", encoding="utf-8", newline="\\n") as noted:
    noted.write("\\n".join(arguments[:cut]) + "\\n")
sys.exit(subprocess.run(arguments[cut + 1:]).returncode)
"""


@needs("bash", "git")
class SwitchTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.home = os.path.join(self.tmp, "home")
        os.makedirs(os.path.join(self.home, "deploy-state"))
        # A deploy checkout whose tags.sh and gamehost.sh are stubs: the second records how it was called.
        self.checkout = os.path.join(self.tmp, "platform")
        scripts = os.path.join(self.checkout, "deploy", "scripts")
        os.makedirs(scripts)
        pathlib.Path(scripts, "tags.sh").write_text("export GAMEHOST_TAG=stub-tag\n", newline="\n")
        pathlib.Path(scripts, "gamehost.sh").write_text('printf "%s\\n" "$GAMEHOST_TAG" "$@" > "$HOME/called"\n', newline="\n")
        pathlib.Path(scripts, "platform-logs.py").write_text(KEEP, newline="\n")
        shutil.copyfile(RELAY_ROLE, os.path.join(scripts, "relay-role.sh"))
        # The live monitor's directory as the scripts see it: the test's own, never the machine's.
        self.monitor = os.path.join(self.tmp, "live-monitor")
        for arguments in (["init", "-q"], ["config", "user.email", "tests@localhost"], ["config", "user.name", "tests"],
                          ["add", "-A"], ["commit", "-qm", "checkout"]):
            subprocess.run(["git", "-C", self.checkout] + arguments, check=True, capture_output=True)
        self.head = subprocess.run(["git", "-C", self.checkout, "rev-parse", "HEAD"], check=True, capture_output=True, text=True).stdout.strip()
        self.env_file = os.path.join(self.tmp, "platform.env")
        pathlib.Path(self.env_file).write_text("X=1\n", newline="\n")
        # Production's docker, which switch.sh runs beside in CI on the VPS: refused, and noted (review P4.6 round 12).
        self.path_first = refusing(os.path.join(self.tmp, "path-first"), "docker")
        # The lock is taken with nobody else after it, but in the one test that says otherwise.
        workstation_tools(self.path_first)
        self.reached = os.path.join(self.tmp, "reached")

    def record(self, text):
        pathlib.Path(self.home, "deploy-state", "production.commit").write_text(text + "\n", newline="\n")

    def switch(self):
        environment = dict(os.environ, HOME=self.home, PLATFORM_ENV_FILE=self.env_file, PLATFORM_LIVE_MONITOR_DIR=self.monitor,
                           PATH=self.path_first + os.pathsep + os.environ["PATH"], REACHED=self.reached)
        result = subprocess.run(argv("bash", str(SWITCH)), cwd=self.checkout, capture_output=True, text=True, env=environment)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def called(self):
        path = pathlib.Path(self.home, "called")
        return path.read_text().splitlines() if path.exists() else None

    def kept(self):
        path = pathlib.Path(self.home, "kept")
        return path.read_text().splitlines() if path.exists() else None

    def test_at_productions_recorded_commit_the_serving_colour_is_switched(self):
        self.record(self.head)
        result = self.switch()
        self.assertEqual(0, result.returncode, result.stderr)
        # The state file as the script names it: under its HOME.
        state = seen_by_bash(self.home) + "/deploy-state/platform-gamehost.env"
        self.assertEqual(["stub-tag", "switch", "platform", state, "--", "docker", "compose", "-p", "platform", "-f", "deploy/compose.yml",
                          "--env-file", self.env_file], self.called())
        # Run under keep: the colour started anew, or removed, leaves its old container's log first.
        self.assertEqual(["keep", "platform"], self.kept())

    def test_the_switchs_exit_code_comes_through_keep(self):
        self.record(self.head)
        pathlib.Path(self.checkout, "deploy", "scripts", "gamehost.sh").write_text("exit 5\n", newline="\n")
        result = self.switch()
        self.assertEqual(5, result.returncode, result.stderr)
        self.assertEqual(["keep", "platform"], self.kept())

    def test_a_relay_receiver_switches_with_its_override_and_a_source_naming_a_relay_is_refused_before_anything(self):
        self.record(self.head)
        pathlib.Path(self.env_file).write_text("LIVE_RELAY_URL=https://source.example" + chr(10), newline=chr(10))
        result = self.switch()
        self.assertEqual(0, result.returncode, result.stderr)
        state = seen_by_bash(self.home) + "/deploy-state/platform-gamehost.env"
        self.assertEqual(["stub-tag", "switch", "platform", state, "--", "docker", "compose", "-p", "platform", "-f", "deploy/compose.yml",
                          "-f", "deploy/compose.relay.yml", "--env-file", self.env_file], self.called())

        # The same .env on the source: the live monitor's seed is here. Refused, nothing called.
        pathlib.Path(self.home, "called").unlink()
        pathlib.Path(self.home, "kept").unlink()
        os.makedirs(os.path.join(self.monitor, "seed"))
        pathlib.Path(self.monitor, "seed", "seed.json").write_text("{}", newline=chr(10))
        result = self.switch()
        self.assertEqual(1, result.returncode)
        self.assertIn("this machine is a source", result.stderr)
        self.assertIsNone(self.called())
        self.assertIsNone(self.kept())

    def test_while_a_deploy_has_not_gone_through_nothing_is_switched(self):
        # The checkout holds the files of a commit production does not run.
        self.record("unknown " + self.head)
        result = self.switch()
        self.assertEqual(1, result.returncode)
        self.assertIn("deploy or roll back first", result.stderr)
        self.assertIsNone(self.called())

    def test_a_checkout_at_another_commit_than_the_recorded_one_is_not_switched(self):
        self.record("b" * 40)
        self.assertEqual(1, self.switch().returncode)
        self.assertIsNone(self.called())

    def test_with_no_record_nothing_is_switched(self):
        self.assertEqual(1, self.switch().returncode)
        self.assertIsNone(self.called())

    @needs("flock")
    def test_the_switch_waits_for_productions_lock(self):
        # A deploy holds it while it moves the checkout and rolls out.
        self.record(self.head)
        lock = os.path.join(self.home, "deploy-state", "production.lock")
        holder = subprocess.Popen(["flock", lock, "sleep", "3"])
        self.addCleanup(holder.wait)
        time.sleep(0.5)
        started = time.monotonic()
        result = self.switch()
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertGreaterEqual(time.monotonic() - started, 2.0)


if __name__ == "__main__":
    unittest.main()
