"""Tests of a portal's stack (docs/cong/KE-HOACH-HITCLUB-GO88.md step 1.2).
- deploy/scripts/portal-guard.py over what Compose renders of deploy/compose.portal.yml and of Sunwin's deploy/compose.yml: the overlay as it
  is passes, and each thing that would let a portal reach into Sunwin's stack, or Sunwin's into a portal's over platform-edge, is refused.
- deploy/scripts/portal.sh's refusals, before it touches anything: a name that is no portal's, a .env that is not the portal's own, a
  machine where Sunwin's stack has not made platform-edge; and its init.
Run on directories of the test's own (HOME among them): never the VPS's portals."""
import json
import os
import pathlib
import shutil
import stat
import subprocess
import tempfile
import unittest

from hermetic import argv, needs

REPOSITORY = pathlib.Path(__file__).resolve().parent.parent
GUARD = REPOSITORY / "deploy" / "scripts" / "portal-guard.py"
PORTAL = REPOSITORY / "deploy" / "scripts" / "portal.sh"
ENV = """PLATFORM_PORTAL=hitclub
PORTAL_SITE_HOST=hitclub.varder4.online
PORTAL_CLIENT_DIR=/home/deploy/portals/hitclub/client
POSTGRES_PASSWORD=owner
PLATFORM_APP_PASSWORD=app
PLATFORM_BACKOFFICE_PASSWORD=backoffice
ADMIN_TOTP_KEY=00
API_TAG=a
GAMEHOST_BLUE_TAG=b
GAMEHOST_GREEN_TAG=c
MIGRATOR_TAG=d
WORKER_TAG=e
ADMIN_TAG=f
"""


def docker_compose():
    """A decorator: skipped where no `docker compose` renders a file (it renders only: `config` starts nothing)."""
    try:
        found = subprocess.run(["docker", "compose", "version"], capture_output=True, text=True).returncode == 0
    except OSError:
        found = False
    return unittest.skipUnless(found, "this machine has no docker compose")


@docker_compose()
class PortalGuardTests(unittest.TestCase):
    """The guard over the real files, rendered by Compose from a copy that each test may break in one place."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.deploy = pathlib.Path(self.tmp, "deploy")
        self.deploy.mkdir()
        for name in ("compose.yml", "compose.portal.yml", "compose.relay.yml"):
            shutil.copy(REPOSITORY / "deploy" / name, self.deploy / name)
        pathlib.Path(self.tmp, "portal.env").write_text(ENV, newline="\n")

    def render(self, *extra):
        files = ["-f", "deploy/compose.yml", "-f", "deploy/compose.portal.yml"]
        for name in extra:
            files += ["-f", "deploy/" + name]
        rendered = subprocess.run(["docker", "compose", "-p", "hitclub", *files, "--env-file", "portal.env", "--profile", "blue",
                                   "--profile", "green", "config", "--format", "json"], cwd=self.tmp, capture_output=True, text=True)
        self.assertEqual(0, rendered.returncode, rendered.stderr)
        path = pathlib.Path(self.tmp, "rendered.json")
        path.write_text(rendered.stdout, encoding="utf-8")
        return path

    def render_sunwin(self, *overlays):
        """Sunwin's stack as portal.sh renders it (nothing interpolated), with overlays of the test's own written into the copy."""
        files = ["-f", "deploy/compose.yml"]
        for index, text in enumerate(overlays):
            name = "sunwin-overlay-%d.yml" % index
            (self.deploy / name).write_text(text, encoding="utf-8", newline="\n")
            files += ["-f", "deploy/" + name]
        rendered = subprocess.run(["docker", "compose", *files, "--profile", "blue", "--profile", "green", "config", "--no-interpolate",
                                   "--format", "json"], cwd=self.tmp, capture_output=True, text=True)
        self.assertEqual(0, rendered.returncode, rendered.stderr)
        path = pathlib.Path(self.tmp, "sunwin.json")
        path.write_text(rendered.stdout, encoding="utf-8")
        return path

    def guard(self, path, portal="hitclub", host="hitclub.varder4.online", sunwin=None):
        sunwin = sunwin or self.render_sunwin()
        return subprocess.run(["python3" if os.name == "posix" else "python", "-B", str(GUARD), str(path), str(sunwin), portal, host],
                              capture_output=True, text=True)

    def edit(self, name, old, new):
        path = self.deploy / name
        text = path.read_text(encoding="utf-8")
        self.assertEqual(1, text.count(old), old)
        path.write_text(text.replace(old, new), encoding="utf-8", newline="\n")

    def assert_refused(self, path, *reasons, sunwin=None):
        result = self.guard(path, sunwin=sunwin)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        for reason in reasons:
            self.assertIn(reason, result.stderr)
        self.assertIn("nothing was changed", result.stderr)

    def test_the_overlay_as_compose_renders_it_holds_and_names_the_door_alone_on_platform_edge(self):
        path = self.render()
        result = self.guard(path)
        self.assertEqual((0, ""), (result.returncode, result.stderr))
        self.assertIn("its door alone on platform-edge", result.stdout)
        # The guard saw the stack: eight services, the door the only one on the edge, as hitclub-door.
        config = json.loads(path.read_text(encoding="utf-8"))
        self.assertEqual(8, len(config["services"]))
        self.assertEqual(["caddy"], [name for name, service in config["services"].items() if "edge" in (service.get("networks") or {})])
        self.assertEqual(["hitclub-door"], config["services"]["caddy"]["networks"]["edge"]["aliases"])
        # A receiver of Sunwin's live rounds passes too: its worker in Relay mode, every operator switch off.
        with open(os.path.join(self.tmp, "portal.env"), "a", newline="\n") as env:
            env.write("LIVE_RELAY_URL=https://varder4.online\nLIVE_RELAY_KEY=k\n")
        path = self.render("compose.relay.yml")
        relay = self.guard(path)
        self.assertEqual(0, relay.returncode, relay.stderr)
        self.assertEqual("Relay", json.loads(path.read_text(encoding="utf-8"))["services"]["worker"]["environment"]["Live__Mode"])

    def test_a_portal_service_beside_the_door_on_platform_edge_is_refused(self):
        # Sunwin's Caddy resolves its `api` from platform-edge first (its name sorts first): a portal's api there takes Sunwin's traffic.
        self.edit("compose.portal.yml", "  api:\n    environment: *portal-app-env\n",
                  "  api:\n    environment: *portal-app-env\n    networks: [backend, edge]\n")
        self.assert_refused(self.render(), "api is on platform-edge")

    def test_a_published_port_is_refused(self):
        self.edit("compose.portal.yml", "    ports: !reset []\n", "    ports: !override [\"8443:443\"]\n")
        self.assert_refused(self.render(), "caddy publishes ports")

    def test_the_live_monitors_seed_mounted_into_the_worker_is_refused(self):
        self.edit("compose.portal.yml", "    volumes: !override\n      - type: bind\n        source: /home/deploy/deploy-state/host-sample",
                  "    volumes: !override\n      - /opt/live-monitor/seed:/live-seed:ro\n      - type: bind\n        source: /home/deploy/deploy-state/host-sample")
        self.assert_refused(self.render(), "worker mounts /opt/live-monitor/seed, a path of Sunwin's")

    def test_an_operator_switch_left_to_the_env_is_refused(self):
        self.edit("compose.portal.yml", '      Live__Volta__Classic__Enabled: "false"\n', "")
        self.assert_refused(self.render(), "the worker's Live__Volta__Classic__Enabled is 'true'")

    def test_a_process_that_serves_another_portal_or_an_unbounded_one_is_refused(self):
        self.edit("compose.portal.yml", "  admin:\n    environment: *portal-env\n", "  admin:\n")
        self.edit("compose.portal.yml", "    # Every container of a portal is bounded (the VPS is Sunwin's and the casino's too); the migrator runs alone, then exits.\n    mem_limit: 512m\n", "")
        self.assert_refused(self.render(), "admin serves portal 'sunwin', not 'hitclub'", "admin's public origin is 'https://varder4.online'",
                            "migrator has no mem_limit")

    def test_another_portals_name_or_host_is_refused(self):
        path = self.render()
        for portal, host in (("go88", "go88.varder4.online"), ("hitclub", "go88.varder4.online"), ("platform", "varder4.online")):
            result = self.guard(path, portal, host)
            self.assertEqual(1, result.returncode, (portal, host))
        # The portal's render given as Sunwin's: refused, not read as a Sunwin with nothing on platform-edge.
        self.assert_refused(path, "Sunwin's render is project 'hitclub'", sunwin=path)

    # Sunwin's side. Each overlay declares platform-edge itself, so it holds whether or not this checkout's compose.yml has it yet.
    EDGE = "networks:\n  edge:\n    name: platform-edge\n"

    def test_a_sunwin_service_beside_its_caddy_on_platform_edge_is_refused(self):
        # A door resolves its own api there: Sunwin's api on platform-edge would answer a portal's api calls.
        sunwin = self.render_sunwin("services:\n  api:\n    networks: [backend, edge]\n" + self.EDGE)
        self.assert_refused(self.render(), "Sunwin's api is on platform-edge", sunwin=sunwin)

    def test_sunwins_caddy_known_on_platform_edge_by_another_name_is_refused(self):
        sunwin = self.render_sunwin("services:\n  caddy:\n    networks:\n      backend: {}\n      edge:\n        aliases: [admin]\n" + self.EDGE)
        self.assert_refused(self.render(), "Sunwin's caddy is known on platform-edge as ['admin'] too", sunwin=sunwin)

    def test_a_door_named_on_platform_edge_as_one_of_sunwins_names_is_refused(self):
        # Sunwin's Caddy, on platform-edge too, would resolve that name of its own stack to the door.
        sunwin = self.render_sunwin("services:\n  gamehost-blue:\n    networks:\n      backend:\n        aliases: [gamehost, hitclub-door]\n")
        self.assert_refused(self.render(), "hitclub-door on platform-edge is a name of Sunwin's stack too", sunwin=sunwin)


@needs("bash", "grep", "sed", "openssl", "flock")
class PortalScriptTests(unittest.TestCase):
    """portal.sh's refusals and its init, in a HOME of the test's own; docker is a stand-in that notes what it is asked."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.home = os.path.join(self.tmp, "home")
        os.makedirs(self.home)
        self.bin = os.path.join(self.tmp, "bin")
        os.makedirs(self.bin)
        self.calls = os.path.join(self.tmp, "docker.calls")
        # docker: `network inspect` answers as the test says; anything else is noted and refused.
        pathlib.Path(self.bin, "docker").write_text(
            '#!/usr/bin/env bash\nprintf "%s\\n" "$*" >> "$DOCKER_CALLS"\n'
            'if [ "$1 $2" = "network inspect" ]; then exit "${EDGE_MISSING:-0}"; fi\nexit 97\n', newline="\n")
        os.chmod(os.path.join(self.bin, "docker"), 0o755)

    def run_portal(self, *words, edge_missing=False):
        env = dict(os.environ, HOME=self.home, DOCKER_CALLS=self.calls, EDGE_MISSING="1" if edge_missing else "0",
                   PATH=self.bin + os.pathsep + os.environ["PATH"], PLATFORM_LIVE_MONITOR_DIR=os.path.join(self.tmp, "live-monitor"))
        return subprocess.run(argv("bash", str(PORTAL), *words), capture_output=True, text=True, env=env)

    def docker_calls(self):
        path = pathlib.Path(self.calls)
        return path.read_text().splitlines() if path.exists() else []

    def test_a_name_that_is_no_portals_is_refused_before_anything_is_made(self):
        for name in ("sunwin", "platform", "Hit-Club", "hitclub-staging", "h", ""):
            for action in ("init", "deploy"):
                result = self.run_portal(action, name)
                self.assertEqual(1, result.returncode, (action, name, result.stderr))
                self.assertIn("is not a portal's name", result.stderr)
                self.assertIn("Nothing was changed", result.stderr)
        self.assertEqual([], os.listdir(self.home))
        self.assertEqual([], self.docker_calls())
        self.assertEqual(2, self.run_portal("up", "hitclub").returncode)

    def test_init_writes_the_portals_env_alone_with_its_own_secrets_and_never_prints_them(self):
        result = self.run_portal("init", "hitclub")
        self.assertEqual(0, result.returncode, result.stderr)
        env_file = pathlib.Path(self.home, "portals", "hitclub", ".env")
        lines = dict(line.split("=", 1) for line in env_file.read_text().splitlines() if line and not line.startswith("#"))
        self.assertEqual("hitclub", lines["PLATFORM_PORTAL"])
        self.assertEqual("hitclub.varder4.online", lines["PORTAL_SITE_HOST"])
        client = pathlib.Path(self.home, "portals", "hitclub", "client")
        self.assertEqual(str(client), lines["PORTAL_CLIENT_DIR"])
        secrets = [lines[key] for key in ("POSTGRES_PASSWORD", "PLATFORM_APP_PASSWORD", "PLATFORM_BACKOFFICE_PASSWORD", "ADMIN_TOTP_KEY")]
        self.assertEqual(4, len(set(secrets)))
        for secret in secrets:
            self.assertRegex(secret, "^[0-9a-f]{64}$")
            self.assertNotIn(secret, result.stdout + result.stderr)
        if os.name == "posix":
            self.assertEqual(0o600, stat.S_IMODE(env_file.stat().st_mode))
        self.assertIn("client chưa phát hành", (client / "current" / "index.html").read_text(encoding="utf-8"))
        # Again: the .env is kept as it is.
        before = env_file.read_text()
        self.assertEqual(0, self.run_portal("init", "hitclub").returncode)
        self.assertEqual(before, env_file.read_text())
        self.assertEqual([], self.docker_calls())

    def test_init_makes_the_client_stores_directories_and_completes_a_store_an_earlier_init_made(self):
        client = pathlib.Path(self.home, "portals", "hitclub", "client")
        parts = ("objects", "releases", "manifests", "incoming")
        result = self.run_portal("init", "hitclub")
        self.assertEqual(0, result.returncode, result.stderr)
        for part in parts:
            self.assertTrue((client / part).is_dir(), part)
        self.assertEqual("releases/placeholder", os.readlink(client / "current"))
        # A store as the first init made it (12/12): the placeholder alone. Init again adds what the release tool needs, keeps the page.
        for part in ("objects", "manifests", "incoming"):
            (client / part).rmdir()
        result = self.run_portal("init", "hitclub")
        self.assertEqual(0, result.returncode, result.stderr)
        for part in parts:
            self.assertTrue((client / part).is_dir(), part)
        self.assertEqual(3, result.stdout.count("made the client store's"), result.stdout)
        self.assertEqual("releases/placeholder", os.readlink(client / "current"))
        self.assertIn("client chưa phát hành", (client / "current" / "index.html").read_text(encoding="utf-8"))
        self.assertEqual(0, self.run_portal("init", "hitclub").stdout.count("made the client store's"))
        self.assertEqual([], self.docker_calls())

    def test_deploy_refuses_a_missing_env_and_an_env_that_is_not_the_portals_own(self):
        result = self.run_portal("deploy", "hitclub")
        self.assertEqual(1, result.returncode)
        self.assertIn("does not exist", result.stderr)
        self.assertEqual(0, self.run_portal("init", "hitclub").returncode)
        env_file = pathlib.Path(self.home, "portals", "hitclub", ".env")
        mine = env_file.read_text()
        for broken in (mine.replace("PLATFORM_PORTAL=hitclub", "PLATFORM_PORTAL=go88"),
                       mine.replace("PORTAL_SITE_HOST=hitclub.varder4.online", "PORTAL_SITE_HOST=varder4.online"),
                       mine.replace("PLATFORM_PORTAL=hitclub", "# PLATFORM_PORTAL=hitclub")):
            env_file.write_text(broken, newline="\n")
            result = self.run_portal("deploy", "hitclub")
            self.assertEqual(1, result.returncode, broken)
            self.assertIn("refused", result.stderr)
        self.assertEqual([], self.docker_calls())

    def test_deploy_refuses_while_sunwins_stack_has_not_made_platform_edge(self):
        self.assertEqual(0, self.run_portal("init", "hitclub").returncode)
        result = self.run_portal("deploy", "hitclub", edge_missing=True)
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertIn("platform-edge does not exist", result.stderr)
        self.assertEqual(["network inspect platform-edge"], self.docker_calls())


if __name__ == "__main__":
    unittest.main()
