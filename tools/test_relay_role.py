"""Tests of deploy/scripts/relay-role.sh: which stack a server runs (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11). A relay's receiving server — its
.env names its source — gets deploy/compose.relay.yml over the production stack; every other server the stack alone; a .env naming a source
on a machine where the live monitor runs (the source, production) is refused before deploy.sh or switch.sh changes anything. Run on a
directory of the test's own: never the machine's /opt/live-monitor (CI runs these on the source itself)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

from hermetic import argv, needs

ROLE = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "relay-role.sh"
RELAY = "-f deploy/compose.relay.yml"


def unreadable_directories():
    """A decorator: skipped where a directory with no permission at all is listed all the same — as root, and on Windows."""
    with tempfile.TemporaryDirectory() as scratch:
        closed = os.path.join(scratch, "closed")
        os.mkdir(closed)
        os.chmod(closed, 0)
        try:
            os.listdir(closed)
            refused = False
        except OSError:
            refused = True
        os.chmod(closed, 0o755)
    return unittest.skipUnless(refused, "a directory with no permission is listed all the same here: as root, and on Windows")


@needs("bash", "find", "grep")
class RelayRoleTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.env_file = os.path.join(self.tmp, "platform.env")
        self.monitor = os.path.join(self.tmp, "live-monitor")

    def env(self, text):
        pathlib.Path(self.env_file).write_text(text, newline="\n")

    def role(self, *portal):
        return subprocess.run(argv("bash", str(ROLE), *portal, self.env_file, self.monitor), capture_output=True, text=True)

    def monitor_runs(self):
        os.makedirs(os.path.join(self.monitor, "seed"), exist_ok=True)
        pathlib.Path(self.monitor, "seed", "seed.json").write_text("{}", newline="\n")

    def test_a_server_whose_env_names_no_source_runs_the_stack_alone_even_where_the_monitor_runs(self):
        # Production: the live monitor's directory full, no LIVE_RELAY_URL — or one commented out, or one with no value.
        os.makedirs(os.path.join(self.monitor, "seed"))
        pathlib.Path(self.monitor, "seed", "seed.json").write_text("{}", newline="\n")
        for text in ("LIVE_ENABLED=true\n", "# LIVE_RELAY_URL=https://source.example\n", "LIVE_RELAY_URL=\n", "LIVE_RELAY_URLS=x\n"):
            self.env(text)
            result = self.role()
            self.assertEqual((0, ""), (result.returncode, result.stdout), text + result.stderr)

    def test_a_receiver_runs_the_relay_override_with_no_monitor_or_only_the_empty_seed_directory_the_workers_mount_leaves(self):
        self.env("LIVE_ENABLED=false\nLIVE_RELAY_URL=https://source.example\nLIVE_RELAY_KEY=k\n")
        result = self.role()
        self.assertEqual((0, RELAY), (result.returncode, result.stdout.strip()), result.stderr)
        os.makedirs(os.path.join(self.monitor, "seed"))
        result = self.role()
        self.assertEqual((0, RELAY), (result.returncode, result.stdout.strip()), result.stderr)

    def test_a_env_naming_a_source_on_a_machine_where_the_monitor_runs_is_refused(self):
        self.env("LIVE_RELAY_URL=https://source.example\n")
        os.makedirs(os.path.join(self.monitor, "seed"))
        # Its seed, its relogin's secrets, any file of its own beside the seed directory.
        for made in (("seed", "seed.json"), ("relogin.env",), ("refresh.sh",)):
            path = pathlib.Path(self.monitor, *made)
            path.write_text("x", newline="\n")
            result = self.role()
            self.assertEqual((1, ""), (result.returncode, result.stdout), made)
            self.assertIn("this machine is a source", result.stderr)
            self.assertIn("Nothing was changed", result.stderr)
            path.unlink()
        self.assertEqual(0, self.role().returncode)

    def test_a_seed_that_is_not_a_directory_is_refused(self):
        self.env("LIVE_RELAY_URL=https://source.example\n")
        os.makedirs(self.monitor)
        pathlib.Path(self.monitor, "seed").write_text("{}", newline="\n")
        result = self.role()
        self.assertEqual(1, result.returncode)
        self.assertIn("cannot be read", result.stderr)

    @unreadable_directories()
    def test_a_monitor_directory_it_cannot_read_is_refused(self):
        self.env("LIVE_RELAY_URL=https://source.example\n")
        os.makedirs(self.monitor)
        os.chmod(self.monitor, 0)
        self.addCleanup(os.chmod, self.monitor, 0o755)
        result = self.role()
        self.assertEqual(1, result.returncode)
        self.assertIn("cannot be read", result.stderr)

    def test_an_env_file_it_cannot_read_is_refused(self):
        result = self.role()
        self.assertEqual(1, result.returncode)
        self.assertIn("cannot read", result.stderr)

    # A portal's stack (docs/cong/KE-HOACH-HITCLUB-GO88.md step 1.2): a receiver by design, on the source machine itself.

    def test_a_portal_receiver_runs_the_relay_override_on_the_machine_where_the_monitor_runs(self):
        self.monitor_runs()
        self.env("PLATFORM_PORTAL=hitclub\nLIVE_RELAY_URL=https://source.example\nLIVE_RELAY_KEY=k\n")
        result = self.role("--portal", "hitclub")
        self.assertEqual((0, RELAY), (result.returncode, result.stdout.strip()), result.stderr)

    def test_a_portal_whose_env_names_no_source_runs_its_stack_alone(self):
        self.monitor_runs()
        self.env("PLATFORM_PORTAL=go88\n")
        result = self.role("--portal", "go88")
        self.assertEqual((0, ""), (result.returncode, result.stdout), result.stderr)

    def test_production_which_never_passes_portal_is_still_refused_whatever_its_env_says(self):
        self.monitor_runs()
        for text in ("LIVE_RELAY_URL=https://source.example\n", "PLATFORM_PORTAL=hitclub\nLIVE_RELAY_URL=https://source.example\n"):
            self.env(text)
            result = self.role()
            self.assertEqual((1, ""), (result.returncode, result.stdout), text)
            self.assertIn("this machine is a source", result.stderr)

    def test_a_portal_mode_that_is_not_a_portals_own_stack_is_refused(self):
        self.monitor_runs()
        # Production's .env names no portal; another portal's .env names another; a name that is no portal's, or sunwin.
        for portal, text in (("hitclub", "LIVE_RELAY_URL=https://source.example\n"),
                             ("hitclub", "PLATFORM_PORTAL=go88\nLIVE_RELAY_URL=https://source.example\n"),
                             ("hitclub", "PLATFORM_PORTAL=hitclubs\nLIVE_RELAY_URL=https://source.example\n"),
                             ("hitclub", "# PLATFORM_PORTAL=hitclub\nLIVE_RELAY_URL=https://source.example\n"),
                             ("sunwin", "PLATFORM_PORTAL=sunwin\nLIVE_RELAY_URL=https://source.example\n"),
                             ("Hit-Club", "PLATFORM_PORTAL=Hit-Club\n"),
                             ("", "PLATFORM_PORTAL=\n")):
            self.env(text)
            result = self.role("--portal", portal)
            self.assertEqual((1, ""), (result.returncode, result.stdout), (portal, text, result.stderr))
            self.assertIn("refused", result.stderr)
            self.assertIn("Nothing was changed", result.stderr)


if __name__ == "__main__":
    unittest.main()
