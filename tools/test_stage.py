"""deploy/scripts/stage.sh, run whole in a sandbox (review P5.6, C-4). A local repository of two commits stands for the
staging checkout: an older one — "production's" — and the one under test, which carries the real stage.sh and
prune-records.sh. Everything stage.sh reaches is stood in for and leaves a trace: each commit's own tags.sh, rollout.sh and
gamehost.sh (so the trace says WHOSE scripts ran, and on which commit the checkout stood), e2e/run.sh (a suite passes, or
fails when the test says so; the upgrade suite keeps its side of the handshake), and docker (accepts everything; hands over
a certificate for the staging CA and seven images). What is pinned:
  - the pair's PASS record goes when a run starts and comes back only with a PASS: a run that fails, or is cut off, leaves
    none — a PASS no longer outlives a later failure;
  - the record lists every suite, the second Tài Xỉu scenario in both codecs among them;
  - --upgrade-from: the stack starts at the older commit by THAT commit's scripts, the harness (this commit's, from a copy)
    logs a player in, this commit is rolled out by its own rollout, the harness is told, the suites run on it and the
    record says where it was upgraded from; a rollout that fails or a harness that ends early records nothing, and the
    checkout is back on the commit under test either way;
  - --suites: only the suites named, in their order, on the stack `--keep` left up when verify-revision.sh says it is this
    checkout's, serves the client asked for and carries no load run's settings — else on a fresh one; NO PASS recorded
    whatever they say, and the pair's earlier PASS gone all the same;
  - --continue: a suite that fails is not the run's end; the failures are listed, the run fails, nothing is recorded;
  - the rollout's own end: with the REAL rollout.sh and its probe of the games (game-probe.sh) in the commit under test, a
    stage of a commit whose game does not move fails at its rollout — no suite runs, nothing is recorded;
  - --tables: the stack starts with the card tables' one switch (tables.env, which compose.staging.yml reads for the api
    and both game host colours), game 1 is opened by the worker's game-switch before any suite — a switch that cannot be
    opened fails the run there —, the two Tiến Lên suites run after the others, and NOTHING is recorded; a run without it
    is today's, and a stack left up is used as it is only by a run that asks for the tables it was started with."""
import os
import pathlib
import re
import shutil
import subprocess
import tempfile
import time
import unittest

from hermetic import argv, needs, removes_open_files, symlink, workstation_tools

REPO = pathlib.Path(__file__).resolve().parent.parent
CLIENT = "0123456789abcdef"
OTHER_CLIENT = "fedcba9876543210"
SUITES = ["boot-to-login", "taixiu-flow-msgpack", "taixiu-flow-json", "taixiu-scenarios-msgpack", "taixiu-scenarios-json",
          "login-flow-msgpack", "login-flow-json", "sicbo-flow", "baucua-flow"]
# The same suites as e2e/run.sh is asked for them; and the card tables' two (--tables), with the host's books.
SUITE_RUNS = ["boot-to-login", "taixiu-flow msgpack", "taixiu-flow json", "taixiu-scenarios msgpack", "taixiu-scenarios json",
              "login-flow msgpack", "login-flow json", "sicbo-flow", "baucua-flow"]
TIENLEN_RUNS = ["tienlen-flow msgpack books", "tienlen-flow json books"]
# The operator's command that opens game 1, as stage.sh --tables runs it in the worker's container.
OPEN_GAME_1 = "docker exec platform-staging-worker-1 dotnet Platform.Worker.dll game-switch 1 open --by stage --note thin slice"
# The one that opens game 407 (Sicbo), as every run with a Sicbo suite — sicbo-flow is a default suite — runs it.
OPEN_GAME_407 = "docker exec platform-staging-worker-1 dotnet Platform.Worker.dll game-switch 407 open --by stage --note sicbo suite"
# The two that open games 16 and 12 (Bầu Cua's two versions), as every run with a Bầu Cua suite — baucua-flow is a default
# suite — runs them.
OPEN_BAUCUA = ["docker exec platform-staging-worker-1 dotnet Platform.Worker.dll game-switch %d open --by stage --note baucua suite" % gid
               for gid in (16, 12)]

# Each commit's own scripts: MARK says whose. tags.sh is sourced: it exports what rollout.sh asks for.
TAGS = """echo "tags MARK @$(git rev-parse HEAD)" >> "$TRACE"
export API_TAG=MARK GAMEHOST_TAG=MARK MIGRATOR_TAG=MARK WORKER_TAG=MARK ADMIN_TAG=MARK LOADGEN_TAG=MARK GAMEHOST_BLUE_TAG=MARK GAMEHOST_GREEN_TAG=MARK
"""
# The rollout: fails when the test says this commit's must; else the gamehost serves blue on a fresh stack, and changes
# colour when the tag it is asked for is not the one that serves.
ROLLOUT = """#!/usr/bin/env bash
set -euo pipefail
echo "rollout MARK @$(git rev-parse HEAD) tags=$API_TAG" >> "$TRACE"
if [ "${FAIL_ROLLOUT:-}" = MARK ]; then exit 1; fi
state="$2"
if [ ! -f "$state" ]; then
  printf 'ACTIVE=blue\\nTAG=MARK\\n' > "$state"
elif ! grep -qx 'TAG=MARK' "$state"; then
  if grep -qx 'ACTIVE=blue' "$state"; then colour=green; else colour=blue; fi
  printf 'ACTIVE=%s\\nTAG=MARK\\n' "$colour" > "$state"
fi
"""
GAMEHOST = """#!/usr/bin/env bash
[ "$1" = env ] || exit 2
echo "GAMEHOST_ACTIVE=$(sed -n 's/^ACTIVE=//p' "$3" 2> /dev/null || true)"
"""
# verify-revision.sh: whether the stack that runs is this checkout's — as the test says (KEPT_STACK=this-checkout).
VERIFY = """#!/usr/bin/env bash
echo "verify MARK @$(git rev-parse HEAD)" >> "$TRACE"
[ "${KEPT_STACK:-}" = this-checkout ]
"""
# e2e/run.sh: a suite, as stage.sh runs it. MARK says whose harness it is; the trace also says where it ran from, and the
# commit the checkout stood on.
E2E = """#!/usr/bin/env bash
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
suite="$1${3:+ $3}${4:+ $4}"
echo "e2e MARK [$suite] @$(git -C "$CHECKOUT" rev-parse HEAD) from $here signups=${E2E_SIGNUPS_BEFORE:-} network=${E2E_NETWORK:-}" >> "$TRACE"
if [ -n "${HOLD_SUITE:-}" ] && [ "$suite" = "$HOLD_SUITE" ]; then
  for _ in $(seq 1 600); do [ -e "$GO" ] && break; sleep 0.1; done
fi
if [ "$1" = taixiu-upgrade ]; then
  [ -d "${E2E_UPGRADE_SIGNAL:-}" ] || exit 2
  if [ -n "${UPGRADE_ENDS_EARLY:-}" ]; then exit 1; fi
  : > "$E2E_UPGRADE_SIGNAL/ready"
  for _ in $(seq 1 600); do
    if [ -e "$E2E_UPGRADE_SIGNAL/done" ]; then
      echo "upgrade told: $(cat "$E2E_UPGRADE_SIGNAL/done") @$(git -C "$CHECKOUT" rev-parse HEAD)" >> "$TRACE"
      if [ -n "${UPGRADE_FAILS_LATE:-}" ]; then exit 1; fi
      exit 0
    fi
    if [ -e "$E2E_UPGRADE_SIGNAL/failed" ]; then echo "upgrade told: failed" >> "$TRACE"; exit 1; fi
    sleep 0.1
  done
  exit 1
fi
case ";${FAIL_SUITE:-};" in *";$suite;"*) exit 1 ;; esac
exit 0
"""
# docker: everything is accepted and noted. The CA's two certificates are handed over (docker cp), production's seven
# services are listed running — one gamehost colour — each with an image of its own. The worker's game-switch is noted
# in the trace too (where it falls among the rollouts and suites), and exits $SWITCH_EXIT when the test sets it.
DOCKER = """#!/usr/bin/env bash
echo "docker $*" >> "$DOCKER_LOG"
case "$1" in
  cp) cp "$CERT" "$4" ;;
  exec)
    case " $* " in
      *" Platform.Worker.dll game-switch "*)
        echo "docker $*" >> "$TRACE"
        if [ -n "${SWITCH_EXIT:-}" ]; then echo "game-switch: game 1 has no switch" >&2; exit "$SWITCH_EXIT"; fi
        echo '{"game":1,"changed":true,"before":{"open":false},"after":{"open":true}}'
        ;;
    esac
    ;;
  ps)
    service="$(printf '%s\\n' "$@" | sed -n 's/^label=com.docker.compose.service=//p')"
    [ "$service" = gamehost-green ] || echo "$service-id running"
    ;;
  inspect)
    id="${@: -1}"
    case "$id" in postgres-id) n=1 ;; migrator-id) n=2 ;; api-id) n=3 ;; worker-id) n=4 ;; caddy-id) n=5 ;; *) n=6 ;; esac
    printf '"platform/%s":"sha256:%064d"\\n' "${id%-id}" "$n"
    ;;
esac
exit 0
"""
FLOCK = """#!/usr/bin/env bash
exit 0
"""
# For the one test that stages with the REAL rollout.sh and its probe of the games. gamehost.sh: the rollout's `deploy`
# leaves a fresh stack serving blue; stage.sh's `env` reads it back.
GAMEHOST_DEPLOYS = """#!/usr/bin/env bash
state="$3"
case "$1" in
  deploy) echo "gamehost deploy @$(git rev-parse HEAD)" >> "$TRACE"; [ -f "$state" ] || printf 'ACTIVE=blue\\nTAG=real\\n' > "$state" ;;
  env) echo "GAMEHOST_ACTIVE=$(sed -n 's/^ACTIVE=//p' "$state" 2> /dev/null || true)" ;;
  *) exit 2 ;;
esac
"""
# docker, for what the real rollout and its probe ask beside what stage.sh does: the migrator's exit code, the games that
# have a switch (one: 100), that game's status — the line the test wrote into $GAME_STATUS — and the worker as the probe
# inspects it (running, never restarted, started long ago). Everything else: DOCKER.
PROBED_DOCKER = """#!/usr/bin/env bash
if [ "$1" = wait ]; then echo "docker $*" >> "$DOCKER_LOG"; echo 0; exit 0; fi
if [ "$1" = inspect ] && [ "${2:-}" = -f ] && [ "${3:-}" = '{{.State.Status}} {{.RestartCount}} {{.State.StartedAt}}' ]; then
  echo "docker $*" >> "$DOCKER_LOG"
  echo "running 0 2026-10-10T08:00:00.000000000Z"
  exit 0
fi
if [ "$1" = exec ] && [ "${3:-}" = psql ]; then
  echo "docker $*" >> "$DOCKER_LOG"
  case "$*" in *"FROM game.game_switch"*) echo 100 ;; esac
  exit 0
fi
if [ "$1" = exec ] && [ "${5:-}" = game-status ]; then echo "docker $*" >> "$DOCKER_LOG"; cat "$GAME_STATUS"; exit 0; fi
exec "$BASE_DOCKER" "$@"
"""
# One line of the worker's `game-status 100` (GameCommands.cs): a game that moves, and one nobody drives.
GAME_MOVES = ('{"game":100,"at":"2026-10-10T09:12:31.482Z","switch":{"open":true,"changed_at":"2026-10-10T09:00:00.000Z","changed_by":"migration V012",'
              '"note":null},"lease":{"holder_host":"gamehost-blue","epoch":1,"held":true,"offered":false,"held_seconds":4.0,"expires_in_seconds":9.5},'
              '"round":{"sid":1,"status":"open","age_seconds":2.5,"closes_in_seconds":47.5},"switch_unknown_to_driver":false}')
GAME_STANDS_STILL = GAME_MOVES.replace('"lease":{"holder_host":"gamehost-blue","epoch":1,"held":true,"offered":false,"held_seconds":4.0,'
                                       '"expires_in_seconds":9.5}', '"lease":null').replace(
                                           '"round":{"sid":1,"status":"open","age_seconds":2.5,"closes_in_seconds":47.5}', '"round":null')


def git(*arguments, cwd):
    return subprocess.run(["git", *arguments], cwd=cwd, capture_output=True, text=True, check=True).stdout.strip()


def write(path, text, mode=None):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    pathlib.Path(path).write_text(text, newline="\n")
    if mode is not None:
        os.chmod(path, mode)



@needs("bash", "git", "openssl")
class StageTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        # One certificate for every test: what stage.sh takes the staging CA's key hashes from.
        cls.shared = tempfile.mkdtemp()
        cls.cert = os.path.join(cls.shared, "ca.crt")
        subprocess.run(["openssl", "req", "-x509", "-newkey", "ec", "-pkeyopt", "ec_paramgen_curve:prime256v1", "-nodes",
                        "-keyout", os.path.join(cls.shared, "ca.key"), "-out", cls.cert, "-subj", "/CN=stage-test", "-days", "2"],
                       check=True, capture_output=True)

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.shared, ignore_errors=True)

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.home = os.path.join(self.tmp, "home", "deploy")
        self.work = os.path.join(self.tmp, "stage")
        self.store = os.path.join(self.tmp, "client")
        self.results = os.path.join(self.home, "stage-results")
        self.state = os.path.join(self.home, "deploy-state")
        self.trace = os.path.join(self.tmp, "trace")
        self.docker_log = os.path.join(self.tmp, "docker.log")
        bin_dir = os.path.join(self.tmp, "bin")
        for directory in (self.results, self.state):
            os.makedirs(directory)
        for release in (CLIENT, OTHER_CLIENT):
            write(os.path.join(self.store, "releases", release, "index.html"), "<!doctype html>\n")
        symlink(self, os.path.join("releases", CLIENT), os.path.join(self.store, "current"))
        write(os.path.join(bin_dir, "docker"), DOCKER, 0o755)
        if shutil.which("flock") is None:
            write(os.path.join(bin_dir, "flock"), FLOCK, 0o755)

        git("init", "--quiet", "-b", "main", self.work, cwd=self.tmp)
        self.older = self.commit_scripts("old", stage=False)
        # A commit of before the rollout existed: nothing of it can be staged by its own scripts.
        os.remove(os.path.join(self.work, "deploy", "scripts", "rollout.sh"))
        self.ancient = self.commit("no rollout yet")
        self.current = self.commit_scripts("new", stage=True)
        self.environment = dict(os.environ, HOME=self.home, CLIENT_STORE=self.store, DEPLOY_STATE=self.state, TRACE=self.trace,
                                DOCKER_LOG=self.docker_log, CERT=self.cert, CHECKOUT=pathlib.Path(self.work).as_posix(),
                                GO=pathlib.Path(self.tmp, "go").as_posix(), PATH=bin_dir + os.pathsep + os.environ["PATH"])

    def commit_scripts(self, mark, stage):
        for name, text in (("deploy/scripts/tags.sh", TAGS), ("deploy/scripts/rollout.sh", ROLLOUT), ("deploy/scripts/gamehost.sh", GAMEHOST),
                           ("deploy/scripts/verify-revision.sh", VERIFY),
                           ("e2e/run.sh", E2E), ("deploy/compose.yml", "# %s\n" % mark), ("deploy/compose.staging.yml", "# %s\n" % mark)):
            write(os.path.join(self.work, name), text.replace("MARK", mark))
        if stage:
            for name in ("stage.sh", "prune-records.sh"):
                shutil.copy(REPO / "deploy" / "scripts" / name, os.path.join(self.work, "deploy", "scripts", name))
        return self.commit("the %s commit" % mark)

    def commit(self, message):
        git("-C", self.work, "add", "-A", cwd=self.tmp)
        git("-c", "user.name=t", "-c", "user.email=t@t", "-C", self.work, "commit", "--quiet", "-m", message, cwd=self.tmp)
        return git("-C", self.work, "rev-parse", "HEAD", cwd=self.tmp)

    def stage(self, *arguments, **extra):
        environment = dict(self.environment, **extra)
        if "--upgrade-from" not in arguments or removes_open_files():
            return subprocess.run(argv("bash", "deploy/scripts/stage.sh", *arguments), cwd=self.work, capture_output=True, text=True,
                                  env=environment)
        # An upgrade checks the older commit out, and this one again, under a stage.sh that is running — and the older
        # commit has no stage.sh: git removes the running script, then writes it anew. POSIX lets it. Windows keeps a file
        # that is open: the first checkout leaves it pending and the second fails ("unable to create file
        # deploy/scripts/stage.sh: File exists") — five of these tests then fail, and the two that expect the run to fail
        # anyway pass on a checkout that is no longer whole. There, and for an upgrade alone, bash is given the script's
        # TEXT instead of the file: read whole from its standard input, run under the same name ($0) with the same words.
        # Every assertion stands as it is; what such a run cannot show — bash going on with a script that is replaced under
        # it — no run on that system can, and CI on the VPS does.
        script = pathlib.Path(self.work, "deploy", "scripts", "stage.sh").read_bytes()
        result = subprocess.run(argv("bash", "-c", 'eval "$(cat)"', "deploy/scripts/stage.sh", *arguments), cwd=self.work, input=script,
                                capture_output=True, env=environment)
        result.stdout, result.stderr = result.stdout.decode("utf-8"), result.stderr.decode("utf-8")
        return result

    def record_path(self, client=CLIENT):
        return pathlib.Path(self.results, "%s.%s.json" % (self.current, client))

    def recorded(self, client=CLIENT):
        """An earlier PASS of the pair, as stage.sh left it."""
        self.record_path(client).write_text(
            '{"commit":"%s","client":"%s","passedAt":"2026-10-08T00:00:00Z","suites":["boot-to-login"],"images":{}}\n' % (self.current, client),
            newline="\n")

    def traced(self):
        return pathlib.Path(self.trace).read_text().splitlines() if os.path.exists(self.trace) else []

    def head(self):
        return git("-C", self.work, "rev-parse", "HEAD", cwd=self.tmp)

    def suites_run(self):
        return [line.split("[")[1].split("]")[0] for line in self.traced() if line.startswith("e2e ")]

    # --- the record -----------------------------------------------------------------------------------------------
    def test_a_run_that_passes_records_the_pair_with_every_suite_and_the_seven_images(self):
        result = self.stage()
        self.assertEqual(0, result.returncode, result.stderr)
        record = self.record_path().read_text()
        self.assertTrue(record.startswith('{"commit":"%s","client":"%s","passedAt":"' % (self.current, CLIENT)), record)
        self.assertIn('"suites":["%s"]' % '","'.join(SUITES), record)
        self.assertNotIn("upgradedFrom", record)
        self.assertEqual(7, record.count('":"sha256:'))
        # Each suite as e2e/run.sh takes it: the second Tài Xỉu scenario after the first, both codecs.
        self.assertEqual(["boot-to-login", "taixiu-flow msgpack", "taixiu-flow json", "taixiu-scenarios msgpack", "taixiu-scenarios json",
                          "login-flow msgpack", "login-flow json", "sicbo-flow", "baucua-flow"], self.suites_run())
        self.assertIn("rollout new @%s tags=new" % self.current, self.traced())
        self.assertIn("stage: PASS %s with client release %s" % (self.current, CLIENT), result.stdout)

    def test_a_pass_does_not_outlive_a_later_run_that_fails(self):
        # The pair passed once; its next run fails — an intermittent failure. The gate must find no record.
        self.recorded()
        self.recorded(OTHER_CLIENT)
        result = self.stage(FAIL_SUITE="taixiu-scenarios json")
        self.assertEqual(1, result.returncode)
        self.assertIn("FAIL at e2e taixiu-scenarios-json", result.stderr)
        self.assertFalse(self.record_path().exists(), "the earlier PASS outlived the run that failed")
        # Another pair of the same commit is another record: this run says nothing about it.
        self.assertTrue(self.record_path(OTHER_CLIENT).exists())

    def test_every_suite_can_fail_the_run_and_none_after_it_runs(self):
        for failing in ("boot-to-login", "taixiu-flow msgpack", "taixiu-scenarios msgpack", "login-flow json"):
            with self.subTest(failing):
                pathlib.Path(self.trace).unlink(missing_ok=True)
                self.recorded()
                result = self.stage(FAIL_SUITE=failing)
                self.assertEqual(1, result.returncode)
                self.assertFalse(self.record_path().exists())
                self.assertEqual(failing, self.suites_run()[-1])

    def test_the_record_is_gone_while_a_run_is_under_way_and_comes_back_only_with_its_pass(self):
        self.recorded()
        run = subprocess.Popen(argv("bash", "deploy/scripts/stage.sh"), cwd=self.work, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                               env=dict(self.environment, HOLD_SUITE="boot-to-login"))
        self.addCleanup(run.wait)
        self.addCleanup(lambda: pathlib.Path(self.tmp, "go").touch())
        deadline = time.monotonic() + 60
        while not self.suites_run() and time.monotonic() < deadline:
            time.sleep(0.05)
        self.assertEqual(["boot-to-login"], self.suites_run())
        self.assertFalse(self.record_path().exists(), "the earlier PASS is still on record while a later run is under way")
        pathlib.Path(self.tmp, "go").touch()
        self.assertEqual(0, run.wait(timeout=120))
        self.assertIn('"suites":["boot-to-login","taixiu-flow-msgpack"', self.record_path().read_text())

    def test_taking_a_stack_down_touches_no_record(self):
        self.recorded()
        result = self.stage("--down")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue(self.record_path().exists())
        self.assertEqual([], self.suites_run())

    def test_the_client_named_is_the_pair_recorded_and_one_not_in_the_store_is_refused_before_any_record_goes(self):
        self.recorded()
        result = self.stage("--client", OTHER_CLIENT)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertTrue(self.record_path(OTHER_CLIENT).exists())
        self.assertTrue(self.record_path().exists())
        self.assertEqual(2, self.stage("--client", "0000000000000000").returncode)
        self.assertTrue(self.record_path().exists())

    def test_the_self_test_is_told_the_sign_ups_the_suites_made_before_it(self):
        result = self.stage("--taixiu-self-test")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("taixiu-self-test", self.record_path().read_text())
        self_test = [line for line in self.traced() if "[taixiu-self-test]" in line]
        self.assertEqual(1, len(self_test))
        # Two a Tài Xỉu run (four runs), one a login run (two), two the Sicbo run, two the Bầu Cua run.
        self.assertIn("signups=14 ", self_test[0])

    # --- the upgrade suite ----------------------------------------------------------------------------------------
    def test_an_upgrade_starts_at_the_older_commit_by_its_own_scripts_then_rolls_this_one_out_under_a_logged_in_player(self):
        result = self.stage("--upgrade-from", self.older)
        self.assertEqual(0, result.returncode, result.stderr)
        trace = self.traced()
        started = "rollout old @%s tags=old" % self.older
        harness = [line for line in trace if line.startswith("e2e new [taixiu-upgrade msgpack] @%s from " % self.older)]
        rolled = "rollout new @%s tags=new" % self.current
        told = "upgrade told: switched @%s" % self.current
        # The older commit's own rollout, on its own checkout and tags; then THIS commit's harness — from its copy, the
        # checkout still on the older commit — then this commit's own rollout; then the harness is told the colour changed.
        self.assertEqual(1, len(harness), trace)
        self.assertTrue(harness[0].split(" from ")[1].split(" ")[0].endswith("/home/deploy/staging/upgrade/e2e"), harness)
        order = [trace.index(started), trace.index(harness[0]), trace.index(rolled), trace.index(told)]
        self.assertEqual(sorted(order), order, trace)
        self.assertNotIn("rollout new @%s tags=new" % self.older, trace)
        self.assertEqual(1, sum(line.startswith("rollout new") for line in trace))
        # Every suite afterwards runs this commit's harness from the checkout, back on this commit.
        suites = [line for line in trace if line.startswith("e2e new [") and "taixiu-upgrade" not in line]
        self.assertEqual(len(SUITES), len(suites))
        self.assertTrue(all("@%s from " % self.current in line for line in suites), suites)
        self.assertGreater(trace.index(suites[0]), trace.index(told))
        self.assertEqual(self.current, self.head())
        record = self.record_path().read_text()
        self.assertIn('"suites":["taixiu-upgrade","boot-to-login"', record)
        self.assertIn(',"upgradedFrom":"%s","images":{' % self.older, record)
        self.assertTrue(record.startswith('{"commit":"%s","client":"%s",' % (self.current, CLIENT)))

    def test_production_s_own_commit_is_what_the_word_production_upgrades_from(self):
        pathlib.Path(self.state, "production.commit").write_text(self.older + "\n", newline="\n")
        result = self.stage("--upgrade-from", "production")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn('"upgradedFrom":"%s"' % self.older, self.record_path().read_text())

    def test_an_upgrade_that_cannot_start_is_refused_before_any_record_goes_or_anything_runs(self):
        self.recorded()
        cases = (
            (["--upgrade-from", "production"], "production's commit is not on record"),          # no production.commit
            (["--upgrade-from", self.current], "there is nothing to upgrade"),
            (["--upgrade-from", self.ancient], "predates deploy/scripts/rollout.sh"),
            (["--upgrade-from", "f" * 40], "is not here"),
        )
        for arguments, message in cases:
            with self.subTest(message):
                result = self.stage(*arguments)
                self.assertEqual(2, result.returncode, result.stderr)
                self.assertIn(message, result.stderr)
                self.assertTrue(self.record_path().exists())
                self.assertEqual([], self.traced())
        # A deploy that did not go through left "unknown <commit>": no commit production is known to run.
        pathlib.Path(self.state, "production.commit").write_text("unknown %s\n" % self.older, newline="\n")
        self.assertEqual(2, self.stage("--upgrade-from", "production").returncode)
        self.assertEqual(2, self.stage("--upgrade-from", "main").returncode)
        self.assertEqual(self.current, self.head())

    def test_a_rollout_that_fails_under_the_player_records_nothing_tells_the_harness_and_puts_the_checkout_back(self):
        self.recorded()
        result = self.stage("--upgrade-from", self.older, FAIL_ROLLOUT="new")
        self.assertEqual(1, result.returncode)
        self.assertIn("the rollout of %s over %s failed" % (self.current, self.older), result.stderr)
        self.assertIn("upgrade told: failed", self.traced())
        self.assertFalse(self.record_path().exists())
        self.assertEqual(self.current, self.head())
        self.assertEqual([], [line for line in self.traced() if line.startswith("e2e new [boot-to-login]")])

    def test_a_harness_that_ends_before_its_player_is_logged_in_fails_the_run_and_this_commit_is_never_rolled_out(self):
        self.recorded()
        result = self.stage("--upgrade-from", self.older, UPGRADE_ENDS_EARLY="1")
        self.assertEqual(1, result.returncode)
        self.assertIn("it ended before its player was logged in", result.stderr)
        self.assertEqual([], [line for line in self.traced() if line.startswith("rollout new")])
        self.assertFalse(self.record_path().exists())
        self.assertEqual(self.current, self.head())

    def test_the_older_commit_s_rollout_failing_fails_the_run_with_the_checkout_back_on_this_commit(self):
        result = self.stage("--upgrade-from", self.older, FAIL_ROLLOUT="old")
        self.assertNotEqual(0, result.returncode)
        self.assertEqual([], self.suites_run())
        self.assertFalse(self.record_path().exists())
        self.assertEqual(self.current, self.head())

    def test_an_upgrade_s_self_test_counts_the_upgrade_s_two_sign_ups_too(self):
        result = self.stage("--upgrade-from", self.older, "--taixiu-self-test")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("signups=16 ", [line for line in self.traced() if "[taixiu-self-test]" in line][0])

    # --- the loop for a failing suite: --suites, --continue ---------------------------------------------------------
    def rollouts(self):
        return [line for line in self.traced() if line.startswith("rollout ")]

    def env_file(self):
        return pathlib.Path(self.home, "staging", ".env")

    def test_suites_runs_only_those_named_in_their_order_and_records_no_pass_though_they_pass(self):
        self.recorded()
        result = self.stage("--suites", "taixiu-scenarios-json,boot-to-login,taixiu-flow-msgpack")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(["taixiu-scenarios json", "boot-to-login", "taixiu-flow msgpack"], self.suites_run())
        # No stack was up: a fresh one, as always.
        self.assertEqual(1, len(self.rollouts()))
        # The pair's earlier PASS went when the run started, and none came back: a part of the gate is not the gate.
        self.assertFalse(self.record_path().exists())
        self.assertEqual([], list(pathlib.Path(self.results).glob("*.json")))
        last = result.stdout.strip().splitlines()[-1]
        self.assertIn("NO PASS recorded", last)
        self.assertIn("(taixiu-scenarios-json boot-to-login taixiu-flow-msgpack)", last)
        self.assertNotIn("stage: PASS", result.stdout)

    def test_suites_stops_at_the_first_failure_unless_told_to_continue(self):
        result = self.stage("--suites", "boot-to-login,taixiu-flow-json,login-flow-json", FAIL_SUITE="taixiu-flow json")
        self.assertEqual(1, result.returncode)
        self.assertEqual(["boot-to-login", "taixiu-flow json"], self.suites_run())
        self.assertIn("FAIL at e2e taixiu-flow-json", result.stderr)

    def test_continue_runs_every_suite_past_a_failure_lists_the_failures_and_records_nothing(self):
        self.recorded()
        result = self.stage("--continue", FAIL_SUITE="taixiu-flow msgpack;login-flow msgpack")
        self.assertEqual(1, result.returncode)
        self.assertEqual(["boot-to-login", "taixiu-flow msgpack", "taixiu-flow json", "taixiu-scenarios msgpack", "taixiu-scenarios json",
                          "login-flow msgpack", "login-flow json", "sicbo-flow", "baucua-flow"], self.suites_run())
        self.assertRegex(result.stderr, r"FAIL at e2e taixiu-flow-msgpack \S+ going on \(--continue\)")
        last = result.stderr.strip().splitlines()[-1]
        self.assertIn("FAIL at e2e taixiu-flow-msgpack login-flow-msgpack", last)
        self.assertIn("2 of 9 suite(s) failed", last)
        self.assertIn("no PASS recorded", last)
        self.assertFalse(self.record_path().exists())

    def test_continue_with_every_suite_green_records_the_pass_as_ever(self):
        result = self.stage("--continue")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn('"suites":["%s"]' % '","'.join(SUITES), self.record_path().read_text())

    def test_suites_and_continue_together_run_the_named_ones_all_and_fail_with_any(self):
        result = self.stage("--suites", "taixiu-flow-json,taixiu-scenarios-msgpack,taixiu-scenarios-json", "--continue",
                            FAIL_SUITE="taixiu-flow json")
        self.assertEqual(1, result.returncode)
        self.assertEqual(["taixiu-flow json", "taixiu-scenarios msgpack", "taixiu-scenarios json"], self.suites_run())
        self.assertIn("1 of 3 suite(s) failed (passed: taixiu-scenarios-msgpack taixiu-scenarios-json)", result.stderr)
        self.assertNotIn("NO PASS recorded", result.stdout)

    def test_suites_uses_the_stack_left_up_as_it_is_when_it_is_this_checkout_s(self):
        self.assertEqual(0, self.stage("--keep").returncode)
        kept = self.env_file().read_text()
        docker_before = pathlib.Path(self.docker_log).read_text()
        self.assertEqual(1, len(self.rollouts()))
        self.recorded()

        result = self.stage("--keep", "--suites", "taixiu-flow-json", KEPT_STACK="this-checkout")

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("using the stack left up for this checkout as it is (client release %s)" % CLIENT, result.stdout)
        # No build and no boot: the rollout did not run again; the stack was not taken down, its database not removed, and
        # its passwords are the ones it was started with.
        self.assertEqual(1, len(self.rollouts()))
        docker_since = pathlib.Path(self.docker_log).read_text()[len(docker_before):]
        self.assertNotIn(" down ", docker_since)
        self.assertNotIn("volume rm", docker_since)
        self.assertEqual(kept, self.env_file().read_text())
        self.assertEqual("taixiu-flow json", self.suites_run()[-1])
        self.assertFalse(self.record_path().exists())
        self.assertIn("NO PASS recorded", result.stdout.strip().splitlines()[-1])

    def test_a_stack_left_up_that_is_not_this_checkout_s_is_replaced_by_a_fresh_one(self):
        self.assertEqual(0, self.stage("--keep").returncode)
        kept = self.env_file().read_text()
        # verify-revision.sh says no: another commit's services, an unhealthy one, another Caddyfile.
        result = self.stage("--keep", "--suites", "boot-to-login")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertNotIn("using the stack left up", result.stdout)
        self.assertEqual(2, len(self.rollouts()))
        self.assertNotEqual(kept, self.env_file().read_text())
        self.assertIn("verify new @%s" % self.current, self.traced())

    def test_a_stack_left_up_with_another_client_or_a_load_run_s_settings_is_not_used_as_it_is(self):
        self.assertEqual(0, self.stage("--keep").returncode)
        # Another client asked for: a stack serving this one cannot answer for it.
        result = self.stage("--keep", "--suites", "boot-to-login", "--client", OTHER_CLIENT, KEPT_STACK="this-checkout")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertNotIn("using the stack left up", result.stdout)
        self.assertEqual(2, len(self.rollouts()))
        self.assertIn("STAGING_CLIENT_ROOT=%s/releases/%s" % (self.store, OTHER_CLIENT), self.env_file().read_text().splitlines())
        # None asked for: the stack is used with the client it serves — that pair's PASS is the one that goes.
        self.recorded()
        self.recorded(OTHER_CLIENT)
        result = self.stage("--keep", "--suites", "boot-to-login", KEPT_STACK="this-checkout")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("using the stack left up for this checkout as it is (client release %s)" % OTHER_CLIENT, result.stdout)
        self.assertEqual(2, len(self.rollouts()))
        self.assertFalse(self.record_path(OTHER_CLIENT).exists())
        self.assertTrue(self.record_path().exists())
        # A load run left its runtime settings on the stack: it no longer runs as a staged commit does.
        pathlib.Path(self.home, "staging", "runtime-gamehost.env").write_text("X=1\n", newline="\n")
        result = self.stage("--keep", "--suites", "boot-to-login", KEPT_STACK="this-checkout")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertNotIn("using the stack left up", result.stdout)
        self.assertEqual(3, len(self.rollouts()))
        self.assertFalse(pathlib.Path(self.home, "staging", "runtime-gamehost.env").exists())

    def test_a_full_run_never_uses_a_stack_left_up(self):
        self.assertEqual(0, self.stage("--keep").returncode)
        result = self.stage(KEPT_STACK="this-checkout")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(2, len(self.rollouts()))
        self.assertTrue(self.record_path().exists())

    def test_suites_refuses_what_is_no_suite_and_the_flags_it_cannot_go_with_before_any_record_goes(self):
        self.recorded()
        cases = (
            (["--suites", "boot-to-login,nope"], "no suite 'nope'"),
            (["--suites", "taixiu-upgrade"], "no suite 'taixiu-upgrade'"),
            (["--suites", "boot-to-login", "--upgrade-from", self.older], "usage: stage.sh"),
            (["--suites", "boot-to-login", "--taixiu-self-test"], "usage: stage.sh"),
            (["--suites", "boot-to-login", "--self-test"], "usage: stage.sh"),
            (["--suites", ""], "usage: stage.sh"),
            (["--suites", "boot-to-login,"], "usage: stage.sh"),
            (["--suites"], "usage: stage.sh"),
            (["--down", "--continue"], "usage: stage.sh"),
            (["--down", "--suites", "boot-to-login"], "usage: stage.sh"),
        )
        for arguments, message in cases:
            with self.subTest(arguments):
                result = self.stage(*arguments)
                self.assertEqual(2, result.returncode, result.stderr)
                self.assertIn(message, result.stderr)
                self.assertTrue(self.record_path().exists())
                self.assertEqual([], self.traced())

    def test_a_self_test_named_among_the_suites_is_told_the_sign_ups_of_those_before_it(self):
        result = self.stage("--suites", "taixiu-flow-json,login-flow-json,taixiu-self-test,taixiu-scenarios-json")
        self.assertEqual(0, result.returncode, result.stderr)
        self_test = [line for line in self.traced() if "[taixiu-self-test]" in line]
        self.assertEqual(1, len(self_test))
        self.assertIn("signups=3 ", self_test[0])

    # --- the rollout's own end: do the games move ---------------------------------------------------------------------
    def with_the_real_rollout(self):
        """The commit under test now carries the REAL rollout.sh and its probe of the games; its gamehost.sh still stands
        in, and docker answers the three things they ask more. Returns what a run's environment needs for them."""
        scripts = os.path.join(self.work, "deploy", "scripts")
        for name in ("rollout.sh", "game-probe.sh", "game-probe.py", "game_status.py"):
            shutil.copy(REPO / "deploy" / "scripts" / name, os.path.join(scripts, name))
        write(os.path.join(scripts, "gamehost.sh"), GAMEHOST_DEPLOYS)
        self.current = self.commit("the new commit, with the rollout production uses")
        probed = os.path.join(self.tmp, "probed-bin")
        write(os.path.join(probed, "docker"), PROBED_DOCKER, 0o755)
        # The probe's second between two looks: noted, not waited. And python3, where this machine has none.
        write(os.path.join(probed, "sleep"), '#!/usr/bin/env bash\necho "$1" >> "$(dirname "$0")/slept"\n', 0o755)
        workstation_tools(probed)
        return {"PATH": probed + os.pathsep + self.environment["PATH"], "BASE_DOCKER": pathlib.Path(self.tmp, "bin", "docker").as_posix(),
                "GAME_STATUS": pathlib.Path(self.tmp, "game-status.json").as_posix(), "KEPT_STACK": "this-checkout"}

    def test_a_stage_of_a_commit_whose_game_does_not_move_fails_at_its_rollout_and_records_nothing(self):
        # stage.sh brings its stack up by the rollout production uses — and that rollout ends by asking whether the games
        # move. A commit whose game host never takes its lease is healthy containers at the right revision: before the
        # probe, such a stage went on to its suites, and only they could say.
        real = self.with_the_real_rollout()
        status = pathlib.Path(real["GAME_STATUS"])
        status.write_text(GAME_MOVES + "\n", newline="\n")
        moving = self.stage(**real)
        self.assertEqual(0, moving.returncode, moving.stdout + moving.stderr)
        self.assertIn("game-probe: game 100 moves: open, driven by gamehost-blue", moving.stdout)
        self.assertEqual(len(SUITES), len(self.suites_run()))
        self.assertTrue(self.record_path().exists())

        pathlib.Path(self.trace).unlink()
        status.write_text(GAME_STANDS_STILL + "\n", newline="\n")
        still = self.stage(**real)
        self.assertEqual(1, still.returncode, still.stdout + still.stderr)
        # (ASCII only: this file's runs are read in the machine's own encoding.)
        self.assertIn("game-probe: FAIL game 100 does not move", still.stderr)
        self.assertIn("nobody drives it: it has no lease", still.stderr)
        self.assertIn("at the last of 11 looks, a second apart", still.stderr)
        self.assertIn("this was found AFTER everything was rolled out", still.stderr)
        # At the rollout: its game host was brought up and what runs was checked, and no suite ran on a game that stands
        # still ...
        self.assertEqual(["tags", "tags", "gamehost", "verify"], [line.split()[0] for line in self.traced()])
        self.assertEqual([], self.suites_run())
        # ... no PASS — the pair's earlier one is gone too — and the stack was taken down as after any run that fails.
        self.assertFalse(self.record_path().exists())
        self.assertNotIn("stage: PASS", still.stdout)
        downs = [line for line in pathlib.Path(self.docker_log).read_text().splitlines() if " down --volumes --remove-orphans" in line]
        self.assertEqual("docker compose -p platform-staging", downs[-1][:len("docker compose -p platform-staging")])
        asked = [line for line in pathlib.Path(self.docker_log).read_text().splitlines() if "game-status 100" in line]
        self.assertEqual(1 + 11, len(asked))

    def test_continue_goes_on_past_an_upgrade_harness_that_fails_after_the_rollout_and_stops_for_one_that_never_logged_in(self):
        result = self.stage("--upgrade-from", self.older, "--continue", UPGRADE_FAILS_LATE="1")
        self.assertEqual(1, result.returncode)
        # The stack is this commit's: the other suites still say what they find on it.
        self.assertEqual(len(SUITES) + 1, len(self.suites_run()))
        self.assertIn("1 of 10 suite(s) failed (passed: boot-to-login", result.stderr)
        self.assertFalse(self.record_path().exists())
        self.assertEqual(self.current, self.head())
        # A harness that ended before its player was logged in: this commit was never rolled out — nothing to go on with.
        pathlib.Path(self.trace).unlink()
        result = self.stage("--upgrade-from", self.older, "--continue", UPGRADE_ENDS_EARLY="1")
        self.assertEqual(1, result.returncode)
        self.assertEqual(["taixiu-upgrade msgpack"], self.suites_run())

    # --- the card tables' thin slice: --tables ------------------------------------------------------------------------
    def tables_env(self):
        return pathlib.Path(self.home, "staging", "tables.env")

    def colour_env(self, colour):
        return pathlib.Path(self.home, "staging", "tables-%s.env" % colour)

    def switched(self):
        return [line for line in self.traced() if " game-switch " in line]

    def test_tables_starts_the_stack_with_the_slot_opens_game_1_runs_the_two_suites_last_and_records_nothing(self):
        self.recorded()
        result = self.stage("--tables", "--keep")
        self.assertEqual(0, result.returncode, result.stderr)
        # The table servers the api lists and the slot each colour holds (compose.staging.yml), left with the stack.
        self.assertEqual("Tables__Servers=1,2\n", self.tables_env().read_text())
        self.assertEqual(("Tables__Slot=1\n", "Tables__Slot=2\n"), (self.colour_env("blue").read_text(), self.colour_env("green").read_text()))
        # Game 1 opened by the operator's command once the stack is up, before the first suite; the two Tiến Lên suites
        # after the seven, with the host's books.
        trace = self.traced()
        self.assertEqual([OPEN_GAME_1, OPEN_GAME_407, *OPEN_BAUCUA], self.switched())
        first_suite = min(i for i, line in enumerate(trace) if line.startswith("e2e "))
        self.assertLess(trace.index("rollout new @%s tags=new" % self.current), trace.index(OPEN_GAME_1))
        self.assertLess(trace.index(OPEN_GAME_1), first_suite)
        self.assertEqual(SUITE_RUNS + TIENLEN_RUNS, self.suites_run())
        # Nothing recorded — production does not run what it tested — and the pair's earlier PASS gone, as after any run.
        self.assertEqual([], list(pathlib.Path(self.results).glob("*.json")))
        self.assertNotIn("stage: PASS", result.stdout)
        self.assertIn("NO PASS recorded: production does not run the tables", result.stdout.strip().splitlines()[-1])
        self.assertIn("a colour switch of this stack retires the old slot and plays its rounds out", result.stdout)

        # The next run without it: a fresh stack, today's — no file, game 1's switch not touched (Sicbo's and Bầu Cua's
        # opened, as every run with sicbo-flow and baucua-flow opens them), no Tiến Lên suite, a PASS.
        pathlib.Path(self.trace).unlink()
        result = self.stage("--keep")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertFalse(self.tables_env().exists() or self.colour_env("blue").exists() or self.colour_env("green").exists())
        self.assertEqual([OPEN_GAME_407, *OPEN_BAUCUA], self.switched())
        self.assertEqual(SUITE_RUNS, self.suites_run())
        self.assertTrue(self.record_path().exists())

    def test_a_switch_that_cannot_be_opened_fails_the_run_before_any_suite(self):
        self.recorded()
        result = self.stage("--tables", SWITCH_EXIT="3")
        self.assertEqual(1, result.returncode)
        self.assertIn("FAIL game 1 (Tien Len) could not be opened: game-switch exited 3 (game-switch: game 1 has no switch)", result.stderr)
        self.assertEqual([], self.suites_run())
        self.assertFalse(self.record_path().exists())
        # Taken down as after any run that fails, its file with it.
        self.assertFalse(self.tables_env().exists())

    def test_a_stack_left_up_is_used_as_it_is_only_by_a_run_that_asks_for_the_tables_it_was_started_with(self):
        self.assertEqual(0, self.stage("--tables", "--keep").returncode)
        # Asked for again: used as it is (its file is no load run's settings), and game 1 opened again — already open.
        result = self.stage("--tables", "--keep", "--suites", "tienlen-flow-json", KEPT_STACK="this-checkout")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("using the stack left up for this checkout as it is", result.stdout)
        self.assertEqual(1, len(self.rollouts()))
        # The first run's four (games 1, 407, 16 and 12) and this run's game 1: no Sicbo or Bầu Cua suite named.
        self.assertEqual(5, len(self.switched()))
        self.assertEqual("tienlen-flow json books", self.suites_run()[-1])
        self.assertIn("NO PASS recorded: production does not run the tables", result.stdout.strip().splitlines()[-1])
        # Not asked for: a fresh stack, without them.
        result = self.stage("--keep", "--suites", "boot-to-login", KEPT_STACK="this-checkout")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertNotIn("using the stack left up", result.stdout)
        self.assertEqual(2, len(self.rollouts()))
        self.assertFalse(self.tables_env().exists())
        self.assertEqual(5, len(self.switched()))
        # A stack without them is not used by a run that asks for them.
        result = self.stage("--tables", "--keep", "--suites", "tienlen-flow-msgpack", KEPT_STACK="this-checkout")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertNotIn("using the stack left up", result.stdout)
        self.assertEqual(3, len(self.rollouts()))
        self.assertEqual("Tables__Servers=1,2\n", self.tables_env().read_text())

    def test_tables_is_refused_with_the_upgrade_and_down_and_its_suites_without_it_before_any_record_goes(self):
        self.recorded()
        cases = (
            (["--tables", "--upgrade-from", self.older], "--tables is not run with --upgrade-from"),
            (["--tables", "--down"], "usage: stage.sh"),
            (["--suites", "tienlen-flow-json"], "suite 'tienlen-flow-json' needs the card tables: add --tables"),
            (["--suites", "boot-to-login,tienlen-flow-msgpack"], "suite 'tienlen-flow-msgpack' needs the card tables"),
        )
        for arguments, message in cases:
            with self.subTest(arguments):
                result = self.stage(*arguments)
                self.assertEqual(2, result.returncode, result.stderr)
                self.assertIn(message, result.stderr)
                self.assertTrue(self.record_path().exists())
                self.assertEqual([], self.traced())

    def test_the_files_stage_sh_writes_are_the_ones_compose_reads_for_the_api_and_each_colour(self):
        # A name that differs on either side and --tables changes nothing: the suites would find no table, a build later.
        stage = (REPO / "deploy" / "scripts" / "stage.sh").read_text(encoding="utf-8")
        self.assertIn('tables_env="$STAGING_DIR/tables.env"', stage)
        self.assertIn('echo "Tables__Slot=1" > "$STAGING_DIR/tables-blue.env"', stage)
        self.assertIn('echo "Tables__Slot=2" > "$STAGING_DIR/tables-green.env"', stage)
        lines = (REPO / "deploy" / "compose.staging.yml").read_text(encoding="utf-8").splitlines()
        readers, service = {}, None
        for number, line in enumerate(lines):
            header = re.match(r"^  ([a-z][a-z0-9-]*):", line)
            if header:
                service = header.group(1)
            found = re.fullmatch(r'- path: "\$\{STAGING_DIR:\?STAGING_DIR is not set\}/(tables[a-z-]*\.env)"', line.strip())
            if found:
                self.assertEqual("required: false", lines[number + 1].strip())
                readers.setdefault(found.group(1), []).append(service)
        # One slot a colour: each colour reads its own file — and green its runtime settings too, as blue does.
        self.assertEqual({"tables.env": ["api"], "tables-blue.env": ["gamehost-blue"], "tables-green.env": ["gamehost-green"]}, readers)
        self.assertIn("  gamehost-blue: &staging-gamehost", lines)
        self.assertIn("    <<: *staging-gamehost", lines)


if __name__ == "__main__":
    unittest.main()
