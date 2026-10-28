"""Tests of deploy/scripts/migrator-drill.sh (review P5.6 round 3, M3-1): the staging drill of a migrator that gives up.
The real drill, rollout.sh, gamehost.sh and load-verdict.py run in a sandbox whose docker is the stand-in
(tools/staging_stand_in.py) and whose checkout is a git repository of its own. Held here: what the drill does to staging
and in which order — the row out, the table held, the rollout, and the way back whatever happened — and that its verdict
passes the rollout of today and fails, exactly where M3-1 says, the one `up` of before. What Compose does to the api and
the worker under each order is scripted, not played: that is what the drill is run on staging to see."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

import staging_stand_in
from hermetic import argv, needs, reached, refusing

REPO = pathlib.Path(__file__).resolve().parent.parent
SCRIPTS = ["migrator-drill.sh", "rollout.sh", "gamehost.sh", "load-verdict.py"]
PROJECT = "platform-staging"
BLUE, API, WORKER, CADDY, POSTGRES = (PROJECT + suffix for suffix in ("-gamehost-blue-1", "-api-1", "-worker-1", "-caddy-1", "-postgres-1"))
TAG = "a" * 40
PROBE_API, PROBE_WORKER = "1" * 40, "2" * 40
MIGRATION = "20261009230000_TaiXiuLeaseAcquiredAt"
# The tags of the checkout: the api's and the worker's move with the drill's probe, as they would with a migration.
TAGS = """api=%s; worker=%s
[ ! -f backend/src/Platform.Api/migrator-drill-probe.txt ] || api=%s
[ ! -f backend/src/Platform.Worker/migrator-drill-probe.txt ] || worker=%s
export API_TAG=$api WORKER_TAG=$worker GAMEHOST_TAG=%s MIGRATOR_TAG=%s ADMIN_TAG=%s LOADGEN_TAG=%s GAMEHOST_BLUE_TAG=%s GAMEHOST_GREEN_TAG=%s
""" % ((TAG, TAG, PROBE_API, PROBE_WORKER) + (TAG,) * 6)
GAVE_UP = ["Pending migrations: 1 [%s]" % MIGRATION] + [
    "The migration gave way to a session that holds what it must lock (attempt %d of 60): 55P03 canceling statement due to lock timeout" % n
    for n in (1, 2)] + ["Unhandled exception. System.InvalidOperationException: The migration gave way 60 times to sessions that hold what it must lock"]
# What Compose does to the api and the worker in the one `up` of before, by the time the migrator has run: the old
# containers stopped and removed, the new ones created and never started.
REPLACED = {"containers": {name: {"running": False, "status": "created", "restarts": 1} for name in (API, WORKER)}}
SAID = "the rollout said that the migrator did not complete"
STAYED = "the api and the worker stayed the containers they were"
ANSWERED = "the api answered at every look"


@needs("bash", "git")
class MigratorDrillTests(unittest.TestCase):
    def setUp(self):
        self.tmp = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.home = self.tmp / "home"
        staging = self.home / "staging"
        staging.mkdir(parents=True)
        (staging / ".env").write_text("X=1\n", newline="\n")
        (staging / "gamehost.env").write_text("ACTIVE=blue\nBLUE_TAG=%s\nGREEN_TAG=\n" % TAG, newline="\n")
        self.checkout = self.tmp / "checkout"
        scripts = self.checkout / "deploy" / "scripts"
        scripts.mkdir(parents=True)
        for name in SCRIPTS:
            shutil.copy(REPO / "deploy" / "scripts" / name, scripts / name)
        (scripts / "tags.sh").write_text(TAGS, newline="\n")
        (scripts / "verify-revision.sh").write_text('exit "$(cat "$HOME/verify-exit" 2> /dev/null || echo 0)"\n', newline="\n")
        # The rollout's last step — the games are asked whether they move: its own tests are tools/test_game_probe.py.
        (scripts / "game-probe.sh").write_text("exit 0\n", newline="\n")
        for name in ("compose.yml", "compose.staging.yml"):
            (self.checkout / "deploy" / name).write_text("services: {}\n", newline="\n")
        for arguments in (["init", "-q"], ["config", "user.email", "tests@localhost"], ["config", "user.name", "tests"],
                          ["config", "core.autocrlf", "false"], ["add", "-A"], ["commit", "-qm", "checkout"]):
            subprocess.run(["git", "-C", str(self.checkout)] + arguments, check=True, capture_output=True)
        self.here = self.git("rev-parse", "HEAD")
        self.stand_in = str(self.tmp / "stand-in")
        self.reached = str(self.tmp / "reached")
        # Whatever else the scripts might reach in CI on the VPS: refused, and noted.
        refusing(self.stand_in, "ssh", "curl")
        staging_stand_in.shims(self.stand_in, short_sleeps=True)

    def git(self, *arguments):
        return subprocess.run(["git", "-C", str(self.checkout), *arguments], check=True, capture_output=True, text=True).stdout.strip()

    def drill(self, *arguments, migrator=None, on=None, answers=None):
        """Runs the drill against a staging stack whose migrator ends this way (None: it gives up), with what the test
        scripts to come of the migrator's start."""
        running = {"running": True, "restarts": 0, "exit": 0, "revision": TAG}
        # The migrator's start lasts: the looks that fall in the rollout are taken while it runs. And once the row is back
        # on record, a migrator finds nothing pending: the way back's completes.
        events = {"up migrator": dict(on or {}, seconds=2),
                  "look restored": {"migrator": {"exit": 0, "log": ["Pending migrations: 0 []", "Schema is current: 12 migrations applied"]}}}
        state = {"home": str(self.home), "tag": TAG, "containers": {name: dict(running) for name in (BLUE, API, WORKER, CADDY, POSTGRES)},
                 "migrator": {"exit": 134, "log": GAVE_UP} if migrator is None else migrator, "on": events,
                 "answers": dict({"history": [MIGRATION + "|10.0.0"], "locked": ["0", "1"], "recorded": ["1"]}, **(answers or {}))}
        staging_stand_in.install(self.stand_in, state)
        environment = dict(os.environ, HOME=self.home.as_posix(), PATH=self.stand_in + os.pathsep + os.environ["PATH"], REACHED=self.reached)
        result = subprocess.run(argv("bash", "deploy/scripts/migrator-drill.sh", *arguments), cwd=self.checkout, capture_output=True, text=True,
                                encoding="utf-8", env=environment)
        self.assertEqual("", staging_stand_in.unexpected(self.stand_in), result.stdout + result.stderr)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def out(self):
        runs = list((self.home / "load-reports").iterdir())
        self.assertEqual(1, len(runs), runs)
        return runs[0]

    def verdict(self):
        return (self.out() / "verdict.txt").read_text(encoding="utf-8").splitlines()

    def failed(self):
        return [line for line in self.verdict()[:-1] if line.startswith("FAIL ")]

    def place(self, text):
        noted = staging_stand_in.calls(self.stand_in)
        places = [i for i, call in enumerate(noted) if text in call]
        self.assertTrue(places, "no call contains %r:\n%s" % (text, "\n".join(noted)))
        return places

    def assertStagingAsItWas(self):
        """The way back, whatever the drill met: its session ended, the row back, this commit checked out and rolled out."""
        self.assertEqual(self.here, self.git("rev-parse", "HEAD"))
        self.assertEqual("", self.git("status", "--porcelain"))
        self.assertFalse((self.checkout / "backend").exists())
        self.assertEqual((REPO / "deploy" / "scripts" / "rollout.sh").read_bytes(), (self.checkout / "deploy" / "scripts" / "rollout.sh").read_bytes())
        ended = self.place("SELECT pg_terminate_backend(pid) FROM (SELECT pid FROM pg_stat_activity WHERE application_name = 'migrator-drill') AS held")[-1]
        back = self.place('INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES (\'%s\', \'10.0.0\') ON CONFLICT DO NOTHING' % MIGRATION)[-1]
        rolled_back = self.place("up -d --no-build --no-deps migrator")[-1]
        self.assertLess(ended, back)
        self.assertLess(back, rolled_back)

    def test_under_the_rollout_of_today_everything_still_serves_and_the_drill_passes(self):
        result = self.drill()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual([], self.failed(), "\n".join(self.verdict()))
        self.assertEqual("PASS T6 (migrator-drill): 7 checks", self.verdict()[-1])
        # The row out, then the table held — seen to be held — and only then the rollout; the way back after it.
        out = self.place('DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" = \'%s\'' % MIGRATION)
        held = self.place("SET application_name = 'migrator-drill'; BEGIN; LOCK TABLE \"__EFMigrationsHistory\" IN ACCESS SHARE MODE; SELECT pg_sleep(")
        seen = self.place("pg_locks")
        migrators = self.place("up -d --no-build --no-deps migrator")
        self.assertEqual((1, 1, 2, 2), (len(out), len(held), len(seen), len(migrators)))
        self.assertLess(out[0], held[0])
        self.assertLess(seen[1], migrators[0])
        self.assertStagingAsItWas()
        # The rollout it judged was the probe's: the api's and the worker's tags had moved — and its images are gone again.
        for image in ("platform/api:" + PROBE_API, "platform/worker:" + PROBE_WORKER):
            self.assertLess(migrators[1], self.place("image rm " + image)[0])
        self.assertIn("rollout: the migrator did not complete (exit 134)", (self.out() / "rollout.log").read_text(encoding="utf-8"))
        # Nothing that serves was asked for by the failed rollout: the one `up` of api, worker, admin and Caddy is the way back's.
        self.assertEqual(1, len(self.place("up -d --no-build --no-deps --wait api worker admin caddy")))
        self.assertGreater(self.place("up -d --no-build --no-deps --wait api worker admin caddy")[0], migrators[1])
        # It looked, before, during and after.
        looks = [line.split() for line in (self.out() / "samples.txt").read_text(encoding="utf-8").splitlines()]
        self.assertGreaterEqual(len(looks), 5)
        self.assertEqual({("id-of-%s-0" % API, "running", "id-of-%s-0" % WORKER, "running", "answered")}, {tuple(look[1:6]) for look in looks})

    def test_under_the_one_up_of_before_the_verdict_fails_where_m3_1_says_and_that_is_the_self_tests_pass(self):
        result = self.drill("--old-order", on=REPLACED)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("PASS migrator-drill --old-order", result.stdout)
        self.assertEqual([SAID, STAYED, ANSWERED], [line[5:].split(":")[0].split(",")[0] for line in self.failed()], "\n".join(self.verdict()))
        # The rollout played was the one of before: the six in one `up`, and nothing asked of the migrator itself.
        self.assertEqual(1, len(self.place("up -d --no-build --wait postgres migrator api worker admin caddy")))
        self.assertEqual(1, len(self.place("wait %s-migrator-1" % PROJECT)))
        self.assertStagingAsItWas()

    def test_the_self_test_fails_when_the_order_of_before_shows_nothing(self):
        # A Compose that left the old api and worker alone: M3-1 would not be — and the drill does not say it is.
        result = self.drill("--old-order")
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertIn("FAIL migrator-drill --old-order", result.stdout)
        self.assertEqual([SAID], [line[5:].split(":")[0].split(",")[0] for line in self.failed()])
        self.assertStagingAsItWas()

    def test_an_api_and_a_worker_replaced_under_the_rollout_of_today_fail_the_drill(self):
        result = self.drill(on=REPLACED)
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual([STAYED, ANSWERED], [line[5:].split(":")[0].split(",")[0] for line in self.failed()], "\n".join(self.verdict()))
        self.assertEqual("FAIL T6 (migrator-drill): 7 checks", self.verdict()[-1])
        self.assertStagingAsItWas()

    def test_a_worker_replaced_alone_fails_the_drill_though_the_api_never_stopped_answering(self):
        result = self.drill(on={"containers": {WORKER: REPLACED["containers"][WORKER]}})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual([STAYED], [line[5:].split(":")[0].split(",")[0] for line in self.failed()], "\n".join(self.verdict()))

    def test_a_rollout_that_went_on_past_a_migrator_that_gave_up_fails_the_drill(self):
        # A rollout.sh that does not look at the migrator's exit code — this checkout's, for this test: it goes on, and
        # exits 0. The migrator's lines say it gave up all the same: they are not what "the rollout failed" is read from.
        script = self.checkout / "deploy" / "scripts" / "rollout.sh"
        text = script.read_text(encoding="utf-8")
        self.assertEqual(1, text.count('if [ "$code" != 0 ]; then\n'))
        script.write_text(text.replace('if [ "$code" != 0 ]; then\n', "if false; then\n"), encoding="utf-8", newline="\n")
        self.git("commit", "-qam", "a rollout that goes on")
        result = self.drill()
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["the rollout failed at the migrator", SAID], [line[5:].split(":")[0].split(",")[0] for line in self.failed()],
                         "\n".join(self.verdict()))
        self.assertIn("rollout exit 0", self.failed()[0])

    def test_a_migrator_that_failed_otherwise_than_by_giving_way_is_no_run_of_the_drill(self):
        # The table was not held after all, and the newest migration was applied a second time: it fails, at once.
        result = self.drill(migrator={"exit": 1, "log": ["Pending migrations: 1 [%s]" % MIGRATION, "42701: column \"acquired_at\" of relation \"lease\" already exists"]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["the rollout failed at the migrator"], [line[5:].split(":")[0].split(",")[0] for line in self.failed()],
                         "\n".join(self.verdict()))
        self.assertStagingAsItWas()

    def test_a_migrator_that_did_not_give_up_is_no_run_of_the_drill_and_staging_is_put_back_all_the_same(self):
        result = self.drill(migrator={"exit": 0, "log": ["Pending migrations: 1 [%s]" % MIGRATION, "Schema is current"]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["the rollout failed at the migrator", SAID], [line[5:].split(":")[0].split(",")[0] for line in self.failed()],
                         "\n".join(self.verdict()))
        self.assertStagingAsItWas()

    def test_a_staging_that_did_not_come_back_fails_the_drill_whatever_else_passed(self):
        # The row is not on record again when the drill asks.
        result = self.drill(answers={"recorded": ["0"]})
        self.assertEqual(1, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["staging is back on this checkout"], [line[5:].split(":")[0].split(",")[0] for line in self.failed()])

    def test_it_does_not_begin_without_its_staging_stack_on_this_checkout_or_with_a_word_it_does_not_know(self):
        def refused(result, said):
            self.assertEqual(2, result.returncode, result.stdout + result.stderr)
            self.assertIn(said, result.stderr)
            self.assertEqual([], [call for call in staging_stand_in.calls(self.stand_in) if "__EFMigrationsHistory" in call or " up " in call])
            self.assertEqual(self.here, self.git("rev-parse", "HEAD"))
        refused(self.drill("--order-of-before"), "usage: migrator-drill.sh [--old-order]")
        (self.home / "verify-exit").write_text("1\n", newline="\n")
        refused(self.drill(), "staging does not run this checkout")
        (self.home / "verify-exit").unlink()
        (self.checkout / "left-behind.txt").write_text("x\n", newline="\n")
        refused(self.drill(), "the staging checkout has changes")
        (self.checkout / "left-behind.txt").unlink()
        (self.home / "staging" / ".env").unlink()
        refused(self.drill(), "no staging stack")

    def test_the_order_of_before_is_still_made_of_the_rollout_of_today(self):
        # Its sed program against this checkout's rollout.sh: the three `up` become the one, and the migrator is asked nothing.
        program = subprocess.run(argv("bash", str(REPO / "deploy" / "scripts" / "migrator-drill.sh"), "--old-order-program"),
                                 capture_output=True, text=True, encoding="utf-8").stdout
        before = subprocess.run(argv("sed", program, (REPO / "deploy" / "scripts" / "rollout.sh").as_posix()), capture_output=True, text=True,
                                encoding="utf-8").stdout.splitlines()
        code = [line for line in before if line and not line.startswith("#")]
        self.assertEqual(['"${compose[@]}" up -d --no-build --wait postgres migrator api worker admin caddy'], [line for line in code if " up " in line])
        self.assertEqual([], [line for line in code if "docker wait" in line or "docker logs" in line or "migrator did not complete" in line])
        self.assertIn('bash deploy/scripts/gamehost.sh deploy "$project" "$state" "$GAMEHOST_TAG" -- "${compose[@]}"', code)
        self.assertEqual(0, subprocess.run(argv("bash", "-n"), input="\n".join(before) + "\n", capture_output=True, text=True, encoding="utf-8").returncode)


if __name__ == "__main__":
    unittest.main()
