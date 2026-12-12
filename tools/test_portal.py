"""Tests of a portal's stack (docs/cong/KE-HOACH-HITCLUB-GO88.md step 1.2): deploy/scripts/portal-guard.py over what Compose renders of
deploy/compose.portal.yml and of Sunwin's deploy/compose.yml. The overlay as it is passes, and each thing that would let a portal reach into
Sunwin's stack, or Sunwin's into a portal's over platform-edge, is refused. Run on directories of the test's own: never the VPS's portals."""
import json
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

REPOSITORY = pathlib.Path(__file__).resolve().parent.parent
GUARD = REPOSITORY / "deploy" / "scripts" / "portal-guard.py"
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


if __name__ == "__main__":
    unittest.main()
