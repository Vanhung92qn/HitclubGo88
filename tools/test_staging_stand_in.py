"""Tests of tools/staging_stand_in.py itself: the docker that the tests of load.sh, load-taixiu.sh and gamehost.sh run
against. What it answers is what those tests believe of their scripts — a stand-in that answers differently on one
machine, or forgets an event, makes them pass or fail for a reason that is not the script's."""
import os
import shutil
import subprocess
import sys
import tempfile
import time
import unittest

import staging_stand_in
from hermetic import argv, needs

LEASE ="SELECT l.epoch, coalesce((SELECT r.status FROM game.round AS r WHERE r.id = 41), 0)"


class StagingStandInTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory, ignore_errors=True)

    def install(self, **state):
        staging_stand_in.install(self.directory, dict({"containers": {}}, **state))

    def docker(self, *arguments):
        """One call, as the `docker` it installs makes it: (exit code, what it wrote, as bytes)."""
        result = subprocess.run([sys.executable, "-B", staging_stand_in.__file__, *arguments], capture_output=True,
                                env=dict(os.environ, STAND_IN=self.directory))
        return result.returncode, result.stdout

    def psql(self, statement):
        return self.docker("exec", "s-postgres-1", "psql", "-At", "-c", statement)[1].decode("utf-8").strip()

    def test_it_ends_its_lines_as_docker_does_whatever_the_machine(self):
        # A script reads `docker ps -q` into words: a CR at the end of each (Python's text layer on Windows) is part of the
        # word, and the next call is given names no container has.
        self.install(containers={"a": {"running": True}, "b": {"running": True}, "c": {"running": False}}, answers={"lease": ["7|1|9"]})
        self.assertEqual((0, b"a\nb\n"), self.docker("ps", "-q"))
        self.assertEqual((0, b"7|1|9\n"), self.docker("exec", "s-postgres-1", "psql", "-At", "-c", LEASE))

    def restarts(self):
        return self.docker("inspect", "-f", "{{.RestartCount}}", "s-gamehost-blue-1")[1].decode("utf-8").strip()

    def test_a_look_is_an_event_and_what_it_changes_holds_from_the_next_call_on(self):
        self.install(containers={"s-gamehost-blue-1": {"running": True, "restarts": 0}}, answers={"lease": ["7|1|1"]},
                     on={"look lease": {"answers": {"lease": ["8|1|2"]}, "containers": {"s-gamehost-blue-1": {"restarts": 1}}}})
        self.assertEqual("0", self.restarts())
        # The look that sets it off is answered as scripted before it; the next one, and every other call, sees the change.
        self.assertEqual("7|1|1", self.psql(LEASE))
        self.assertEqual("1", self.restarts())
        self.assertEqual("8|1|2", self.psql(LEASE))
        # Once: the event is spent.
        self.assertEqual("8|1|2", self.psql(LEASE))
        # And a statement of another kind is no look at the lease.
        self.install(containers={"s-gamehost-blue-1": {"running": True, "restarts": 0}},
                     on={"look lease": {"containers": {"s-gamehost-blue-1": {"restarts": 1}}}})
        self.assertEqual("0", self.psql("SELECT count(*) FROM pg_stat_activity"))
        self.assertEqual("0", self.restarts())

    def test_an_event_scripts_the_events_that_follow_it(self):
        # The first look at the lease AFTER the kill restarts the container: no look before the kill does.
        self.install(containers={"s-gamehost-blue-1": {"running": True, "restarts": 0}}, answers={"lease": ["7|1|1"]},
                     on={"kill": {"answers": {"lease": ["7|1|2", "8|1|3"]},
                                  "on": {"look lease": {"containers": {"s-gamehost-blue-1": {"restarts": 1}}}}}})
        self.assertEqual("7|1|1", self.psql(LEASE))
        self.assertEqual("0", self.restarts())
        self.assertEqual(0, self.docker("run", "--rm", "--pid=host", "image", "bash", "-c", "kill -9 4242")[0])
        self.assertEqual("0", self.restarts())
        self.assertEqual("7|1|2", self.psql(LEASE))
        self.assertEqual("1", self.restarts())
        self.assertEqual("8|1|3", self.psql(LEASE))

    def test_a_named_instant_is_the_clock_when_it_was_first_given_whenever_it_is_given_again(self):
        self.install(answers={"lease": ["@t0|@now", "@t0+500|@now"]})
        named, clock = (int(number) for number in self.psql(LEASE).split("|"))
        self.assertEqual(clock, named)
        # Asked until the clock has moved on: the instant has not.
        for _ in range(500):
            again, later = (int(number) for number in self.psql(LEASE).split("|"))
            if later != clock:
                break
        self.assertGreater(later, clock)
        self.assertEqual(named + 500, again)

    def test_an_event_makes_the_call_that_set_it_off_last(self):
        self.install(containers={"s-gamehost-blue-1": {"running": True}}, on={"stop s-gamehost-blue-1": {"seconds": 0.4}})
        started = time.monotonic()
        self.assertEqual((0, b"s-gamehost-blue-1\n"), self.docker("stop", "-t", "90", "s-gamehost-blue-1"))
        self.assertGreaterEqual(time.monotonic() - started, 0.4)
        # That call alone: nothing of it is left for the next one.
        self.assertNotIn("sleep", staging_stand_in.read_state(self.directory))

    def test_the_migrator_runs_to_its_end_when_an_up_names_it_and_tells_its_lines_and_its_exit_code(self):
        self.install(migrator={"exit": 3, "log": ["Pending migrations: 1 [V011]", "The migration gave way 60 times"]}, tag="a" * 40,
                     containers={"s-api-1": {"running": True}}, on={"up migrator": {"containers": {"s-api-1": {"running": False}}}})
        self.assertEqual((1, b""), self.docker("wait", "s-migrator-1"))
        self.assertEqual((0, b""), self.docker("compose", "-p", "s", "up", "-d", "--no-build", "--wait", "postgres"))
        self.assertEqual((1, b""), self.docker("wait", "s-migrator-1"))
        self.assertEqual(b"true\n", self.docker("inspect", "-f", "{{.State.Running}}", "s-api-1")[1])
        self.assertEqual((0, b""), self.docker("compose", "-p", "s", "up", "-d", "--no-build", "--no-deps", "migrator"))
        self.assertEqual((0, b"Pending migrations: 1 [V011]\nThe migration gave way 60 times\n"),
                         self.docker("logs", "--follow", "--since", "2026-10-10T00:00:00Z", "s-migrator-1"))
        self.assertEqual((0, b"3\n"), self.docker("wait", "s-migrator-1"))
        self.assertEqual(b"false\n", self.docker("inspect", "-f", "{{.State.Running}}", "s-migrator-1")[1])
        # What a test scripted to come of its start has come.
        self.assertEqual(b"false\n", self.docker("inspect", "-f", "{{.State.Running}}", "s-api-1")[1])
        # Unless said, it completes; and one that leaves no container has no exit code to tell.
        self.install()
        self.docker("compose", "-p", "s", "up", "-d", "--no-deps", "migrator")
        self.assertEqual((0, b"0\n"), self.docker("wait", "s-migrator-1"))
        self.install(migrator={"missing": True})
        self.docker("compose", "-p", "s", "up", "-d", "--no-deps", "migrator")
        self.assertEqual((1, b""), self.docker("wait", "s-migrator-1"))

    def test_an_up_that_names_the_migrator_with_others_fails_when_it_did_not_complete_and_alone_it_does_not(self):
        self.install(migrator={"exit": 134})
        alone = subprocess.run([sys.executable, "-B", staging_stand_in.__file__, "compose", "-p", "s", "up", "-d", "--no-build", "--no-deps", "migrator"],
                               capture_output=True, env=dict(os.environ, STAND_IN=self.directory))
        self.assertEqual((0, b""), (alone.returncode, alone.stderr))
        together = subprocess.run([sys.executable, "-B", staging_stand_in.__file__, "compose", "-p", "s", "up", "-d", "--no-build", "--wait",
                                   "postgres", "migrator", "api", "worker", "caddy"], capture_output=True, env=dict(os.environ, STAND_IN=self.directory))
        self.assertEqual((1, b'service "migrator" didn\'t complete successfully: exit 134\n'), (together.returncode, together.stderr))
        # One that completed lets the others be.
        self.install()
        self.assertEqual(0, self.docker("compose", "-p", "s", "up", "-d", "--no-build", "--wait", "postgres", "migrator", "api")[0])

    def test_a_container_says_how_it_stands_and_the_api_answers_only_while_it_runs(self):
        self.install(containers={"s-api-1": {"running": True}, "s-worker-1": {"running": False, "status": "created"},
                                 "s-old-1": {"running": False}, "s-caddy-1": {"running": True}})
        status = ["inspect", "-f", "{{.State.Status}}"]
        self.assertEqual([b"running\n", b"created\n", b"exited\n"], [self.docker(*status, name)[1] for name in ("s-api-1", "s-worker-1", "s-old-1")])
        self.assertEqual(1, self.docker(*status, "s-gone-1")[0])
        asked = ["exec", "s-caddy-1", "wget", "-q", "-T", "2", "-O", "/dev/null", "http://api:8080/health/version"]
        self.assertEqual(0, self.docker(*asked)[0])
        self.install(containers={"s-api-1": {"running": False, "status": "created"}, "s-caddy-1": {"running": True}})
        self.assertEqual(1, self.docker(*asked)[0])
        self.install(containers={"s-caddy-1": {"running": True}})
        self.assertEqual(1, self.docker(*asked)[0])

    def test_the_statements_about_the_migrations_on_record_are_answered_by_their_kind(self):
        self.install(answers={"history": ["20261009230000_TaiXiuLeaseAcquiredAt|10.0.0"], "recorded": ["0", "1"], "locked": ["0", "1"]})
        self.assertEqual("20261009230000_TaiXiuLeaseAcquiredAt|10.0.0",
                         self.psql('SELECT "MigrationId" || chr(124) || "ProductVersion" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1'))
        recorded = 'SELECT count(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" = \'20261009230000_TaiXiuLeaseAcquiredAt\''
        self.assertEqual(["0", "1"], [self.psql(recorded), self.psql(recorded)])
        locked = "SELECT count(*) FROM pg_locks AS l JOIN pg_stat_activity AS a ON a.pid = l.pid WHERE a.application_name = 'migrator-drill'"
        self.assertEqual(["0", "1"], [self.psql(locked), self.psql(locked)])
        # Putting a row back is an event of its own: from it on, a migrator ends as the test says.
        self.install(migrator={"exit": 134}, on={"look restored": {"migrator": {"exit": 0}}})
        self.docker("compose", "-p", "s", "up", "-d", "--no-deps", "migrator")
        self.assertEqual(b"134\n", self.docker("wait", "s-migrator-1")[1])
        self.assertEqual("", self.psql("INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('x', '10.0.0') ON CONFLICT DO NOTHING"))
        self.docker("compose", "-p", "s", "up", "-d", "--no-deps", "migrator")
        self.assertEqual(b"0\n", self.docker("wait", "s-migrator-1")[1])
        # Anything else — taking the row out, ending the session — is answered as before.
        self.assertEqual("0", self.psql('DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" = \'x\''))

    @needs("bash")
    def test_a_call_made_from_a_script_is_noted_with_its_arguments_as_the_script_wrote_them(self):
        # Through the `docker` it installs, from bash, as the scripts under test call it: a path of the container's is no
        # path of the machine running the tests, whatever that machine's shell makes of one.
        self.install(containers={"s-caddy-1": {"running": True}})
        called = subprocess.run(argv("bash", "-c", "docker exec s-caddy-1 caddy reload --config /etc/caddy/Caddyfile --adapter caddyfile"),
                                capture_output=True, env=dict(os.environ, PATH=self.directory + os.pathsep + os.environ["PATH"]))
        self.assertEqual((0, b""), (called.returncode, called.stderr))
        self.assertEqual(["exec s-caddy-1 caddy reload --config /etc/caddy/Caddyfile --adapter caddyfile"], staging_stand_in.calls(self.directory))

    def test_a_call_it_does_not_know_is_refused_and_noted(self):
        self.install()
        self.assertEqual((97, b""), self.docker("network", "prune"))
        self.assertEqual("network prune\n", staging_stand_in.unexpected(self.directory))
        self.assertEqual([], staging_stand_in.calls(self.directory))


if __name__ == "__main__":
    unittest.main()
