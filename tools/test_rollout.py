"""Tests of deploy/scripts/rollout.sh: the ORDER in which a stack is brought to a checkout (review P5.6 round 3, M3-1).
The migrator runs alone and to its end before anything that serves is recreated, and the rollout takes ITS exit code: a
migrator that fails — it gives way to a backup for a minute and a half, then gives up — stops the rollout with the api,
the worker, Caddy and the game host's colour as they were. In one `up` with its dependents, Compose had stopped and
removed the old api and worker before the migrator had even started.

And its END (review P5.6 round 4): once what runs is this checkout, the games are asked whether they MOVE
(deploy/scripts/game-probe.sh — its own tests are tools/test_game_probe.py), and a game that does not fails the rollout,
with nothing undone.

The real rollout.sh runs in a sandbox whose docker is the stand-in (tools/staging_stand_in.py) and whose gamehost.sh,
verify-revision.sh and game-probe.sh only say that they ran. What is held here is what the script asks of docker, in which
order, and what it makes of the migrator's exit code. What Compose itself does with each command is Compose's (docs/VAN-HANH.md says
which of it was read, and deploy/scripts/migrator-drill.sh shows it on staging)."""
import os
import pathlib
import re
import shutil
import subprocess
import tempfile
import unittest

import staging_stand_in
from hermetic import argv, needs, reached, refusing

REPO = pathlib.Path(__file__).resolve().parent.parent
PROJECT = "platform-staging"
MIGRATOR = PROJECT + "-migrator-1"
TAGS = {"API_TAG": "a" * 40, "GAMEHOST_TAG": "b" * 40, "MIGRATOR_TAG": "c" * 40, "WORKER_TAG": "d" * 40, "ADMIN_TAG": "e" * 40}
SAYS_IT_RAN = '#!/usr/bin/env bash\necho "%s $*" >> "$TRACE"\nexit "${%s_EXIT:-0}"\n'
GAVE_UP = ["Pending migrations: 1 [20261010120000_Probe]",
           "The migration gave way to a session that holds what it must lock (attempt 1 of 60): 55P03 canceling statement due to lock timeout",
           "Unhandled exception. System.InvalidOperationException: The migration gave way 60 times to sessions that hold what it must lock"]


@needs("bash")
class RolloutTests(unittest.TestCase):
    def setUp(self):
        self.tmp = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        scripts = self.tmp / "checkout" / "deploy" / "scripts"
        scripts.mkdir(parents=True)
        shutil.copy(REPO / "deploy" / "scripts" / "rollout.sh", scripts / "rollout.sh")
        # The three scripts the rollout ends with: here they only say that they ran, and with what.
        for name, said in (("gamehost.sh", "gamehost"), ("verify-revision.sh", "verify"), ("game-probe.sh", "probe")):
            (scripts / name).write_text(SAYS_IT_RAN % (said, said.upper()), newline="\n")
        self.trace = self.tmp / "trace"
        self.state = (self.tmp / "gamehost.env").as_posix()
        self.stand_in = str(self.tmp / "stand-in")
        self.reached = str(self.tmp / "reached")
        # Whatever else the script might reach in CI on the VPS: refused, and noted.
        refusing(self.stand_in, "ssh", "curl")
        self.compose = ["docker", "compose", "-p", PROJECT, "-f", "deploy/compose.yml", "--env-file", (self.tmp / "env").as_posix()]

    def rollout(self, migrator=None, arguments=None, **environment):
        """Runs rollout.sh against a stack whose migrator ends this way (None: it completes, with nothing to say)."""
        staging_stand_in.install(self.stand_in, {"containers": {}, "tag": TAGS["MIGRATOR_TAG"], "migrator": migrator or {}})
        env = dict(os.environ, PATH=self.stand_in + os.pathsep + os.environ["PATH"], REACHED=self.reached, TRACE=self.trace.as_posix(),
                   HOME=(self.tmp / "home").as_posix())
        env.update(TAGS)
        env.update(environment)
        result = subprocess.run(argv("bash", "deploy/scripts/rollout.sh", *(arguments if arguments is not None else [PROJECT, self.state, "--", *self.compose])),
                                cwd=self.tmp / "checkout", capture_output=True, text=True, encoding="utf-8", env=env)
        self.assertEqual("", staging_stand_in.unexpected(self.stand_in), result.stdout + result.stderr)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def asked(self):
        """What the script asked of docker, in order — but whether it has each image, which it asks first of all."""
        return [call for call in staging_stand_in.calls(self.stand_in) if not call.startswith("image inspect ")]

    def traced(self):
        return self.trace.read_text(encoding="utf-8").splitlines() if self.trace.exists() else []

    def up(self, *what):
        return " ".join(self.compose[1:]) + " up -d --no-build " + " ".join(what)

    def test_the_database_then_the_migrator_alone_to_its_end_and_only_then_what_serves(self):
        result = self.rollout(migrator={"log": ["Pending migrations: 1 [20261010120000_Probe]", "Schema is current: 12 migrations applied"]})
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        asked = self.asked()
        self.assertEqual(6, len(asked), asked)
        self.assertEqual(self.up("--wait", "postgres"), asked[0])
        # Alone: no service that serves is named beside it, and none it depends on or that depends on it is touched.
        self.assertEqual(self.up("--no-deps", "migrator"), asked[1])
        # Its own lines, of this run alone, as it writes them; then its exit code — asked of the container, not of `up`.
        self.assertRegex(asked[2], r"^logs --follow --since \d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ %s$" % MIGRATOR)
        self.assertEqual("wait " + MIGRATOR, asked[3])
        # Only then the api, the worker and Caddy — and without the migrator: started again here, it would run once more
        # with the old api and worker already stopped.
        self.assertEqual(self.up("--no-deps", "--wait", "api", "worker", "admin", "caddy"), asked[4])
        self.assertEqual("exec %s-caddy-1 caddy reload --config /etc/caddy/Caddyfile --adapter caddyfile" % PROJECT, asked[5])
        # ... the game host through its colours, what runs checked — and, last, whether the games move.
        self.assertEqual(["gamehost deploy %s %s %s -- %s" % (PROJECT, self.state, TAGS["GAMEHOST_TAG"], " ".join(self.compose)),
                          "verify %s %s" % (PROJECT, self.state), "probe %s" % PROJECT], self.traced())
        self.assertIn("migrator: Pending migrations: 1 [20261010120000_Probe]\nmigrator: Schema is current: 12 migrations applied\n", result.stdout)

    def test_the_migrator_is_never_started_in_an_up_that_names_or_reaches_a_service_that_serves(self):
        self.rollout()
        ups = [call for call in self.asked() if " up " in call]
        self.assertEqual(3, len(ups), ups)
        for call in ups:
            services = set(re.search(r" up (.*)$", call).group(1).split()) & {"postgres", "migrator", "api", "worker", "admin", "caddy"}
            with self.subTest(up=sorted(services)):
                if "migrator" in services:
                    self.assertEqual({"migrator"}, services)
                    self.assertIn(" --no-deps ", call)
                if services & {"api", "worker", "caddy"}:
                    # Its dependencies are not Compose's to start here: the migrator is one of them.
                    self.assertIn(" --no-deps ", call)

    def test_a_migrator_that_fails_stops_the_rollout_before_anything_that_serves_is_touched(self):
        result = self.rollout(migrator={"exit": 134, "log": GAVE_UP})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        asked = self.asked()
        self.assertEqual([self.up("--wait", "postgres"), self.up("--no-deps", "migrator"), "wait " + MIGRATOR], asked[:2] + asked[3:])
        self.assertEqual([], [call for call in asked if "api" in call or "worker" in call or "admin" in call or "caddy" in call or "gamehost" in call])
        # No colour of the game host, and no "what runs is what was deployed": nothing was deployed.
        self.assertEqual([], self.traced())
        # What blocked it, in its own words — and what the rollout did about it, and what to do.
        for line in GAVE_UP:
            self.assertIn("migrator: " + line + "\n", result.stdout)
        self.assertIn("rollout: the migrator did not complete (exit 134)", result.stderr)
        self.assertIn("STOPPED before anything else was touched", result.stderr)
        self.assertIn("deploy again", result.stderr)

    def test_an_exit_code_that_cannot_be_read_is_no_success(self):
        # Its container is not there to ask (the `up` left none): not "0".
        result = self.rollout(migrator={"missing": True})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("rollout: the migrator did not complete (exit unknown)", result.stderr)
        self.assertEqual([], [call for call in self.asked() if "api" in call])
        self.assertEqual([], self.traced())

    def test_a_step_after_the_migrator_that_fails_still_fails_the_rollout(self):
        result = self.rollout(GAMEHOST_EXIT="1")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["gamehost"], [line.split()[0] for line in self.traced()])

    def test_a_game_that_does_not_move_fails_the_rollout_after_everything_was_rolled_out_and_nothing_is_undone(self):
        passed = self.rollout()
        self.assertEqual(0, passed.returncode, passed.stdout + passed.stderr)
        everything = self.asked()
        self.trace.unlink()
        result = self.rollout(PROBE_EXIT="1")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        # Asked last, once what runs was checked ...
        self.assertEqual(["gamehost", "verify", "probe"], [line.split()[0] for line in self.traced()])
        # ... and the rollout did to the stack what a rollout that passes does — no more: nothing is stopped, removed or
        # taken back because a game stands still.
        self.assertEqual([re.sub(r"--since \S+", "--since T", call) for call in everything],
                         [re.sub(r"--since \S+", "--since T", call) for call in self.asked()])

    def test_the_games_are_not_asked_of_a_stack_that_does_not_run_this_checkout(self):
        result = self.rollout(VERIFY_EXIT="1")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["gamehost", "verify"], [line.split()[0] for line in self.traced()])

    def test_arguments_it_does_not_know_and_tags_not_set_are_refused_before_docker_is_asked_anything(self):
        for arguments, environment in (([PROJECT, self.state], {}), ([PROJECT, self.state, "docker", "compose"], {}),
                                       (None, {"MIGRATOR_TAG": ""})):
            with self.subTest(arguments=arguments, environment=environment):
                result = self.rollout(arguments=arguments, **environment)
                self.assertNotEqual(0, result.returncode)
                self.assertEqual([], staging_stand_in.calls(self.stand_in))
                self.assertEqual([], self.traced())


if __name__ == "__main__":
    unittest.main()
