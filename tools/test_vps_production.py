"""tools/vps.sh deploy and rollback, run for real against a sandbox VPS (review P4.6 round 7: the tests before read the
command the tool sends, never ran it, and a gate made advisory or a restore that failed went unseen). A local bare
repository stands for /srv/git/platform.git, a directory for the deploy checkout /opt/platform, another for the deploy
user's home; ssh runs what it is sent there, the paths rewritten. Each commit's deploy.sh is a stand-in that does what the
real one does first — its OWN commit's gate — then lists the commits of production's history whose staging record it can
read (what an older image pruning would keep) and marks the deploy done. What is pinned: a gate that refuses, before the
lock or under it, moves nothing and pushes nothing; a restore that fails moves nothing; a rollback to an older commit whose
record only production kept goes through, its own gate and pruning reading stage-results only, and so does one whose
staging record is broken. And CI (review P5.6, C-4): a commit without a CI PASS is deployed by neither command, except one
production ran lately or one from before CI recorded its results — which the tool tells the gate from the commit's tree.
And the backup (T-7): a deploy or a rollback does not start while deploy/scripts/backup.sh holds its lock, and holds that
lock itself for as long as it runs — a backup started meanwhile finds its own lock taken and exits. The real backup.sh
is run for that, up to its lock and no further: docker is refused."""
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest

import time

from hermetic import argv, needs, needs_read_only_directories, reached, refusing, symlink

TOOLS = pathlib.Path(__file__).resolve().parent
REPO = TOOLS.parent
CLIENT = "0123456789abcdef"

# ssh as tools/vps.sh calls it (`ssh varder4-deploy "<command>" ["<more>"...]`): the command runs here, its VPS paths
# rewritten into the sandbox, from HOME — the deploy user's, where ssh starts it; stdin passes through (the gate's script for
# `bash -s`). A command that names any other path of the VPS is refused before it runs (tools/hermetic.py: in CI on the VPS
# such a path is the VPS's own; review P4.6 round 12). Counted; with DROP_AFTER_FIRST_CALL, that file goes once the first
# call — the gate checked from outside — has run.
SSH = r"""#!/usr/bin/env bash
shopt -u patsub_replacement 2> /dev/null || true
shift
command="$*"
command="${command//\/opt\/platform/$SANDBOX/opt/platform}"
command="${command//\/srv\/git\/platform.git/$SANDBOX/srv/git/platform.git}"
command="${command//\/home\/deploy/$SANDBOX/home/deploy}"
command="${command//mkdir -p \/opt;/mkdir -p $SANDBOX/opt;}"
printf '%s' "$command" | "$PYTHON" "$HERMETIC" check "$SANDBOX" || exit 98
cd "$SANDBOX/home/deploy" || exit 98
calls=$(( $(cat "$SANDBOX/ssh.calls" 2> /dev/null || echo 0) + 1 ))
echo "$calls" > "$SANDBOX/ssh.calls"
HOME="$SANDBOX/home/deploy" CLIENT_STORE="$SANDBOX/srv/client" IMAGE_IDS="$SANDBOX/images.txt" APPLIED_MIGRATIONS_CMD=true \
  bash -c "$command"
status=$?
if [ "$calls" = 1 ] && [ -n "${DROP_AFTER_FIRST_CALL:-}" ]; then
  rm -f -- "$DROP_AFTER_FIRST_CALL"
fi
exit "$status"
"""
# The deploy's check from outside: a revision that is no commit's (the tool fails there, after everything this pins).
CURL = """#!/usr/bin/env bash
echo '{"revision":"stand-in"}'
"""
# flock, where the system has none (a workstation's Git Bash) — `flock [-n|--nonblock] <fd>` alone, as the scripts here call
# it. The lock is on the FILE the caller's descriptor is, and is held while the process that asked lives: by it and by
# what it starts, which inherits the descriptor as with the real one. Enough for scripts that take a lock for their whole
# run, which is all these do; what it cannot play — a lock outliving the process that took it in a child, a second
# descriptor of the holder's own on the same file — no test here asks. On the VPS the same tests meet the real flock.
FLOCK = r"""#!/usr/bin/env bash
nonblock=false
fd=""
for argument in "$@"; do
  case "$argument" in
    -n | --nonblock) nonblock=true ;;
    *[!0-9]* | "") echo "the flock stand-in: flock $*: it plays only [-n|--nonblock] <fd>" >&2; exit 64 ;;
    *) fd="$argument" ;;
  esac
done
file="$(readlink -f "/proc/$PPID/fd/$fd")" || { echo "the flock stand-in: descriptor $fd of its caller is no file" >&2; exit 64; }
mkdir -p "$SANDBOX/flock"
record="$SANDBOX/flock/${file//[^A-Za-z0-9]/_}"
held_by_the_caller() { # $1 = the holder: the caller, or a process it descends from
  local pid="$PPID"
  while [ -n "$pid" ] && [ "$pid" -gt 1 ]; do
    [ "$pid" != "$1" ] || return 0
    pid="$(cat "/proc/$pid/ppid" 2> /dev/null || true)"
  done
  return 1
}
# Waited for 150 s at most: a wait that never ends (a lock nobody lets go, in a test gone wrong) ends by itself.
while [ "$SECONDS" -lt 150 ]; do
  # One at a time through the look-and-take: a directory is made by one process alone.
  if mkdir "$record.turn" 2> /dev/null; then
    holder="$(cat "$record" 2> /dev/null || true)"
    if [ -z "$holder" ] || ! kill -0 "$holder" 2> /dev/null || held_by_the_caller "$holder"; then
      [ -n "$holder" ] && kill -0 "$holder" 2> /dev/null || echo "$PPID" > "$record"
      rmdir "$record.turn"
      exit 0
    fi
    rmdir "$record.turn"
    [ "$nonblock" = false ] || exit 1
  fi
  sleep 0.05
done
echo "the flock stand-in: waited 150 s for $file" >&2
exit 1
"""
DEPLOY = """#!/usr/bin/env bash
# Stand-in: the real deploy.sh's first step — this commit's own gate — then what an older image pruning keeps (the history's
# commits whose staging record it can read) and a mark that the deploy went through.
set -euo pipefail
cd "$(dirname "$0")/../.."
bash deploy/scripts/stage-gate.sh "$(git rev-parse HEAD)" > /dev/null
for commit in $(cat "$HOME/deploy-state/production.history" 2> /dev/null); do
  if ls "$HOME/stage-results/$commit".*.json > /dev/null 2>&1; then
    echo "$commit" >> "$HOME/protected"
  fi
done
# What its descriptor 6 is — handed down by the tool, which this script knows nothing of (T-7): the backup's lock, the
# very file, or something else.
if [ /proc/self/fd/6 -ef "$HOME/backups/.lock" ]; then echo the-backups-lock >> "$HOME/descriptor-6"; else echo other >> "$HOME/descriptor-6"; fi
# A deploy in progress, for as long as a test wants one: parked here until let go.
if [ -e "$HOME/park" ]; then
  : > "$HOME/parked"
  while [ -e "$HOME/park" ]; do sleep 0.05; done
fi
git rev-parse HEAD >> "$HOME/deployed"
"""
# The gate of a commit older than production's copies: it reads stage-results only.
OLD_GATE = """#!/usr/bin/env bash
set -euo pipefail
commit="$1"
client="$(basename "$(readlink -f "${CLIENT_STORE:-/srv/client}/current")")"
if ! grep -qF "\\"commit\\":\\"$commit\\",\\"client\\":\\"$client\\"," "$HOME/stage-results/$commit.$client.json" 2> /dev/null; then
  echo "refused: commit $commit never passed staging with client release $client" >&2
  exit 1
fi
echo "staging PASS on record"
"""


def git(*arguments, cwd):
    return subprocess.run(["git", *arguments], cwd=cwd, capture_output=True, text=True, check=True).stdout.strip()


def write(path, text, mode=None):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    pathlib.Path(path).write_text(text, newline="\n")
    if mode is not None:
        os.chmod(path, mode)


def record(commit):
    return '{"commit":"%s","client":"%s","passedAt":"2026-10-08T00:00:00Z","suites":["boot-to-login"]}\n' % (commit, CLIENT)


@needs("bash", "git")
class VpsProductionTests(unittest.TestCase):
    def setUp(self):
        self.sandbox = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.sandbox, ignore_errors=True)
        self.home = os.path.join(self.sandbox, "home", "deploy")
        self.state = os.path.join(self.home, "deploy-state")
        self.results = os.path.join(self.home, "stage-results")
        self.bare = os.path.join(self.sandbox, "srv", "git", "platform.git")
        self.deployed_checkout = os.path.join(self.sandbox, "opt", "platform")
        self.work = os.path.join(self.sandbox, "ws")
        bin_dir = os.path.join(self.sandbox, "bin")
        os.makedirs(os.path.join(self.state, "records"))
        os.makedirs(self.results)
        os.makedirs(os.path.join(self.sandbox, "srv", "client", "releases", CLIENT))
        os.makedirs(os.path.join(self.sandbox, "opt"))
        symlink(self, os.path.join("releases", CLIENT), os.path.join(self.sandbox, "srv", "client", "current"))
        pathlib.Path(self.sandbox, "images.txt").write_text("", newline="\n")
        for name, text in (("ssh", SSH), ("curl", CURL)) + ((("flock", FLOCK),) if shutil.which("flock") is None else ()):
            write(os.path.join(bin_dir, name), text, 0o755)
        # Production's docker, which every command sent runs beside in CI on the VPS: refused, and noted (round 12).
        refusing(bin_dir, "docker")
        self.reached = os.path.join(self.sandbox, "reached")

        # Two commits of main: an older one, T, whose gate reads stage-results only, and the tool's own, P.
        git("init", "--quiet", "-b", "main", self.work, cwd=self.sandbox)
        for name, text in (("deploy/scripts/deploy.sh", DEPLOY), ("deploy/scripts/gamehost.sh", "# the colours\n"),
                           ("deploy/scripts/stage-gate.sh", OLD_GATE)):
            write(os.path.join(self.work, name), text)
        self.older = self.commit("an older commit")
        # ci-record.py too: its presence in a commit's tree is how the tool knows the commit can have a CI record.
        for name in ("tools/vps.sh", "deploy/scripts/stage-gate.sh", "deploy/scripts/production-record.sh", "deploy/scripts/ci-record.py"):
            os.makedirs(os.path.dirname(os.path.join(self.work, name)), exist_ok=True)
            shutil.copy(REPO / name, os.path.join(self.work, name))
        self.current = self.commit("the tool's commit")
        git("init", "--quiet", "--bare", self.bare, cwd=self.sandbox)
        git("-C", self.work, "remote", "add", "vps", self.bare, cwd=self.sandbox)
        git("-C", self.work, "push", "--quiet", "vps", "main:refs/heads/main", cwd=self.sandbox)
        # Forward slashes: the stand-in's substitutions are bash's, which a backslash would escape (Windows paths).
        self.environment = dict(os.environ, PATH=bin_dir + os.pathsep + os.environ["PATH"],
                                SANDBOX=pathlib.Path(self.sandbox).as_posix(), REACHED=self.reached,
                                PYTHON=pathlib.Path(sys.executable).as_posix(), HERMETIC=(TOOLS / "hermetic.py").as_posix())

    def commit(self, message):
        git("-C", self.work, "add", "-A", cwd=self.sandbox)
        git("-c", "user.name=t", "-c", "user.email=t@t", "-C", self.work, "commit", "--quiet", "-m", message, cwd=self.sandbox)
        return git("-C", self.work, "rev-parse", "HEAD", cwd=self.sandbox)

    def production_runs(self, commit, history):
        """Production as the tool left it: the deploy checkout at the commit, its record and its history."""
        git("clone", "--quiet", self.bare, self.deployed_checkout, cwd=self.sandbox)
        git("-C", self.deployed_checkout, "checkout", "--quiet", "--detach", commit, cwd=self.sandbox)
        pathlib.Path(self.state, "production.commit").write_text(commit + "\n", newline="\n")
        pathlib.Path(self.state, "production.history").write_text("".join(c + "\n" for c in history), newline="\n")

    def staged(self, commit, where="results", ci=True):
        """The pair's staging PASS, in staging's records or among production's copies; ci: the commit's CI PASS beside it,
        as deploy/scripts/ci-record.py writes it in the deploy user's ~/ci-results."""
        directory = self.results if where == "results" else os.path.join(self.state, "records")
        pathlib.Path(directory, "%s.%s.json" % (commit, CLIENT)).write_text(record(commit), newline="\n")
        if ci:
            os.makedirs(os.path.join(self.home, "ci-results"), exist_ok=True)
            pathlib.Path(self.home, "ci-results", "%s.json" % commit).write_text(
                '{"commit":"%s","ci":"PASS","finishedAt":"2026-10-09T00:00:00Z"}\n' % commit, newline="\n")

    def vps(self, *arguments, timeout=None, **extra):
        result = subprocess.run(argv("bash", "tools/vps.sh", *arguments), cwd=self.work, capture_output=True, text=True,
                                env=dict(self.environment, **extra), timeout=timeout)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    # --- the backup's lock (T-7) -------------------------------------------------------------------------------------
    def wait_for(self, condition, what):
        """Until the condition holds. The deadline is no margin a test passes by: it only ends a wait that would never end."""
        deadline = time.monotonic() + 120
        while not condition():
            self.assertLess(time.monotonic(), deadline, what)
            time.sleep(0.05)

    def backup_lock(self):
        return os.path.join(self.home, "backups", ".lock")

    def a_backup_runs(self):
        """A backup under way: its lock held as backup.sh holds it — a descriptor on the file, flock on it — by a process of
        the test's, until the test lets it end (the function returned) or is over."""
        lock, holding = self.backup_lock(), os.path.join(self.sandbox, "a-backup-runs")
        os.makedirs(os.path.dirname(lock), exist_ok=True)
        holder = subprocess.Popen(
            argv("bash", "-c", 'exec 9> "$1"; flock --nonblock 9 || exit 1; : > "$2"; while [ -e "$2" ]; do sleep 0.05; done',
                 "bash", pathlib.Path(lock).as_posix(), pathlib.Path(holding).as_posix()), env=self.environment)

        def ends():
            if os.path.exists(holding):
                os.remove(holding)
            holder.wait(timeout=120)
        self.addCleanup(ends)
        self.wait_for(lambda: os.path.exists(holding) or holder.poll() is not None, "the stand-in for a backup never took the backup's lock")
        self.assertIsNone(holder.poll(), "the stand-in for a backup could not take the backup's lock")
        return ends

    def backup(self):
        """The real backup.sh, as the deploy user would run it on production: with the defaults, in its home. It gets as far
        as its lock, or to docker — refused here, and noted."""
        environment = dict(self.environment, HOME=pathlib.Path(self.home).as_posix())
        for name in ("PG_CONTAINER", "BACKUP_DIR", "BACKUP_TEST_PAUSE_SECONDS"):
            environment.pop(name, None)
        # (The limit is no margin: a backup that WAITED for its lock would wait for as long as the test has it held.)
        return subprocess.run(argv("bash", (REPO / "deploy" / "scripts" / "backup.sh").as_posix()), cwd=self.home, capture_output=True, text=True,
                              env=environment, timeout=120)

    def test_a_deploy_while_a_backup_runs_is_refused_and_moves_nothing(self):
        # pg_dump holds every table until it is done: a migration gives way to it sixty times, then gives up. So a deploy
        # does not START beside a backup — and does not wait for it either: it says so and leaves.
        git("-C", self.work, "push", "--quiet", "--force", "vps", "%s:refs/heads/main" % self.older, cwd=self.sandbox)
        self.production_runs(self.older, [self.older])
        self.staged(self.current)
        the_backup_ends = self.a_backup_runs()

        # (The limit is no margin: a deploy that WAITED for the backup would wait for as long as this test holds the lock.)
        result = self.vps("deploy", timeout=120)

        self.assertNotEqual(0, result.returncode)
        self.assertIn("refused: a backup is running", result.stderr)
        self.assertIn("backups/.lock", result.stderr)
        self.assertEqual(self.older, self.production_commit())
        self.assertEqual(self.older, self.checked_out())
        self.assertEqual([], self.read(self.home, "deployed"))
        self.assertEqual([], self.read(self.home, "descriptor-6"))
        # The backup over, the same deploy goes through.
        the_backup_ends()
        self.vps("deploy")
        self.assertEqual(self.current, self.production_commit())
        self.assertEqual([self.current], self.read(self.home, "deployed"))

    def test_a_rollback_while_a_backup_runs_is_refused_and_moves_nothing(self):
        # To a commit whose own deploy.sh knows nothing of the backup: the tool refuses, before that script is reached.
        self.production_runs(self.current, [self.older, self.current])
        self.staged(self.older, where="copies")
        the_backup_ends = self.a_backup_runs()

        result = self.vps("rollback", self.older, timeout=120)

        self.assertNotEqual(0, result.returncode)
        self.assertIn("refused: a backup is running", result.stderr)
        self.assertEqual(self.current, self.production_commit())
        self.assertEqual(self.current, self.checked_out())
        self.assertEqual([], self.read(self.home, "deployed"))
        the_backup_ends()
        self.vps("rollback", self.older)
        self.assertEqual(self.older, self.production_commit())

    def test_a_deploy_and_a_rollback_hand_the_backups_lock_down_to_the_deploy_script_of_whatever_commit(self):
        # Held on a descriptor the commit's own deploy.sh inherits: the lock lasts as long as that script runs, whether it
        # knows of it or not — the older commit's does not.
        git("-C", self.work, "push", "--quiet", "--force", "vps", "%s:refs/heads/main" % self.older, cwd=self.sandbox)
        self.production_runs(self.older, [self.older])
        self.staged(self.current)
        self.staged(self.older)
        self.vps("deploy")
        self.vps("rollback", self.older)
        self.assertEqual([self.current, self.older], self.read(self.home, "deployed"))
        self.assertEqual(["the-backups-lock"] * 2, self.read(self.home, "descriptor-6"))
        # The lock's file is the deploy user's alone, like the directory backup.sh makes for its dumps.
        if os.name == "posix":
            self.assertEqual((0o700, 0o600), (os.stat(os.path.dirname(self.backup_lock())).st_mode & 0o777, os.stat(self.backup_lock()).st_mode & 0o777))

    def test_a_backup_started_during_a_deploy_exits_at_its_lock_and_one_started_after_it_does_not(self):
        git("-C", self.work, "push", "--quiet", "--force", "vps", "%s:refs/heads/main" % self.older, cwd=self.sandbox)
        self.production_runs(self.older, [self.older])
        self.staged(self.current)
        park, parked = (pathlib.Path(self.home, name) for name in ("park", "parked"))
        park.touch()
        deploy = subprocess.Popen(argv("bash", "tools/vps.sh", "deploy"), cwd=self.work, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                  env=self.environment)

        def let_go():
            if park.exists():
                park.unlink()
            deploy.wait(timeout=120)
        self.addCleanup(let_go)
        self.wait_for(lambda: parked.exists() or deploy.poll() is not None, "the deploy never reached its deploy.sh")
        self.assertIsNone(deploy.poll(), "the deploy ended before its deploy.sh")

        during = self.backup()

        # As when another backup runs: exit 1, nothing on stdout (a path there is a dump's), docker never asked.
        self.assertEqual(1, during.returncode, during.stderr)
        self.assertEqual("", during.stdout)
        self.assertIn("FAIL: another backup.sh, or a deploy or rollback (tools/vps.sh), holds", during.stderr)
        self.assertEqual("", reached(self.reached))
        self.assertIsNone(deploy.poll(), "the deploy did not outlast the backup that met it")
        self.assertEqual([], [name for name in os.listdir(os.path.dirname(self.backup_lock())) if name != ".lock"])
        # Not waited for by the deploy either, which goes on to its end.
        let_go()
        self.assertEqual(self.current, self.production_commit())

        after = self.backup()

        # Past its lock now: it goes on to docker, which this sandbox refuses.
        self.assertNotIn("holds", after.stderr)
        self.assertIn("docker", reached(self.reached))

    def test_a_backup_that_meets_another_backup_exits_as_before(self):
        self.a_backup_runs()
        result = self.backup()
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertEqual("", result.stdout)
        self.assertIn("holds", result.stderr)
        self.assertIn("backups/.lock", result.stderr)
        self.assertEqual("", reached(self.reached))

    def read(self, *path):
        try:
            return pathlib.Path(*path).read_text().split()
        except FileNotFoundError:
            return []

    def production_commit(self):
        return pathlib.Path(self.state, "production.commit").read_text().strip()

    def checked_out(self):
        return git("-C", self.deployed_checkout, "rev-parse", "HEAD", cwd=self.sandbox)

    def test_a_deploy_with_its_pair_staged_goes_through_and_records_its_commit(self):
        # The baseline every other case departs from: the tool's own gate twice, then the commit's own in deploy.sh.
        git("-C", self.work, "push", "--quiet", "--force", "vps", "%s:refs/heads/main" % self.older, cwd=self.sandbox)
        self.production_runs(self.older, [self.older])
        self.staged(self.current)

        self.vps("deploy")

        self.assertEqual(self.current, self.production_commit())
        self.assertEqual([self.older, self.current], self.read(self.state, "production.history"))
        self.assertEqual([self.current], self.read(self.home, "deployed"))
        self.assertEqual(self.current, self.checked_out())
        self.assertTrue(pathlib.Path(self.state, "records", "%s.%s.json" % (self.current, CLIENT)).exists())
        self.assertEqual(self.current, git("rev-parse", "main", cwd=self.bare))

    def test_a_deploy_its_gate_refuses_from_outside_pushes_nothing_and_moves_nothing(self):
        git("-C", self.work, "push", "--quiet", "--force", "vps", "%s:refs/heads/main" % self.older, cwd=self.sandbox)
        self.production_runs(self.older, [self.older])

        result = self.vps("deploy")

        self.assertEqual(1, result.returncode, result.stderr)
        self.assertIn("never passed staging", result.stderr)
        self.assertEqual(self.older, git("rev-parse", "main", cwd=self.bare))
        self.assertEqual(self.older, self.production_commit())
        self.assertEqual(self.older, self.checked_out())
        self.assertEqual([], self.read(self.home, "deployed"))

    def test_a_deploy_its_gate_refuses_under_the_lock_moves_nothing(self):
        # The record is gone between the gate checked from outside and the one under the production lock.
        git("-C", self.work, "push", "--quiet", "--force", "vps", "%s:refs/heads/main" % self.older, cwd=self.sandbox)
        self.production_runs(self.older, [self.older])
        self.staged(self.current)

        result = self.vps("deploy", DROP_AFTER_FIRST_CALL=os.path.join(self.results, "%s.%s.json" % (self.current, CLIENT)))

        self.assertNotEqual(0, result.returncode)
        self.assertIn("never passed staging", result.stderr)
        self.assertEqual(self.older, self.production_commit())
        self.assertEqual(self.older, self.checked_out())
        self.assertEqual([], self.read(self.home, "deployed"))

    # --- CI (review P5.6, C-4) -----------------------------------------------------------------------------------
    def test_a_deploy_of_a_commit_without_a_ci_pass_pushes_nothing_and_moves_nothing(self):
        git("-C", self.work, "push", "--quiet", "--force", "vps", "%s:refs/heads/main" % self.older, cwd=self.sandbox)
        self.production_runs(self.older, [self.older])
        self.staged(self.current, ci=False)

        result = self.vps("deploy")

        self.assertEqual(1, result.returncode, result.stderr)
        self.assertIn("did not pass CI", result.stderr)
        self.assertEqual(self.older, git("rev-parse", "main", cwd=self.bare))
        self.assertEqual(self.older, self.production_commit())
        self.assertEqual(self.older, self.checked_out())
        self.assertEqual([], self.read(self.home, "deployed"))

    def test_a_ci_pass_taken_away_between_the_two_gates_stops_the_deploy_under_the_lock(self):
        # A CI run of the commit started meanwhile (it takes the record away, and gives it back only with a PASS).
        git("-C", self.work, "push", "--quiet", "--force", "vps", "%s:refs/heads/main" % self.older, cwd=self.sandbox)
        self.production_runs(self.older, [self.older])
        self.staged(self.current)

        result = self.vps("deploy", DROP_AFTER_FIRST_CALL=os.path.join(self.home, "ci-results", "%s.json" % self.current))

        self.assertNotEqual(0, result.returncode)
        self.assertIn("did not pass CI", result.stderr)
        self.assertEqual(self.older, self.production_commit())
        self.assertEqual(self.older, self.checked_out())
        self.assertEqual([], self.read(self.home, "deployed"))

    def test_a_rollback_is_no_way_around_ci_for_a_commit_production_never_ran(self):
        # `rollback <the commit under review>` in place of `deploy`: asked for CI all the same.
        self.production_runs(self.older, [self.older])
        self.staged(self.current, ci=False)

        result = self.vps("rollback", self.current)

        self.assertNotEqual(0, result.returncode)
        self.assertIn("did not pass CI", result.stderr)
        self.assertEqual(self.older, self.production_commit())
        self.assertEqual(self.older, self.checked_out())
        self.assertEqual([], self.read(self.home, "deployed"))

        self.staged(self.current)
        self.vps("rollback", self.current)
        self.assertEqual(self.current, self.production_commit())

    def test_a_rollback_to_a_commit_from_before_ci_records_goes_through_though_production_did_not_run_it_lately(self):
        # The older commit's tree has no deploy/scripts/ci-record.py: it cannot have a CI result, whoever runs CI on it. The
        # tool reads that from the commit and tells the gate; without the word, no rollback to such a commit ever passes.
        self.production_runs(self.current, [self.current])
        self.staged(self.older, ci=False)

        self.vps("rollback", self.older)

        self.assertEqual(self.older, self.production_commit())
        self.assertEqual([self.older], self.read(self.home, "deployed"))

    def test_a_rollback_to_an_older_commit_whose_records_only_production_kept_goes_through(self):
        # C6-2 and C7-4 (review P4.6 rounds 6 and 7): staging lost both records — an older stage.sh pruned them by count —
        # and production kept copies. The older commit's own gate and image pruning read stage-results only: every copy
        # goes back before its deploy.sh runs, the other commits' as well as the target's.
        self.production_runs(self.current, [self.older, self.current])
        self.staged(self.older, where="copies")
        self.staged(self.current, where="copies")

        self.vps("rollback", self.older)

        self.assertEqual(self.older, self.production_commit())
        self.assertEqual([self.current, self.older], self.read(self.state, "production.history"))
        self.assertEqual([self.older], self.read(self.home, "deployed"))
        self.assertEqual(self.older, self.checked_out())
        self.assertEqual(sorted([self.older, self.current]), sorted(self.read(self.home, "protected")))

    def test_a_rollback_whose_staging_record_is_broken_has_it_repaired_from_production_s_copy(self):
        # A record that names no pair (a torn copy) proves nothing to any gate; production's copy of it does.
        self.production_runs(self.current, [self.older, self.current])
        self.staged(self.older, where="copies")
        pathlib.Path(self.results, "%s.%s.json" % (self.older, CLIENT)).write_text('{"commit":"', newline="\n")

        self.vps("rollback", self.older)

        self.assertEqual(self.older, self.production_commit())
        self.assertEqual(record(self.older), pathlib.Path(self.results, "%s.%s.json" % (self.older, CLIENT)).read_text())

    @needs_read_only_directories()
    def test_a_restore_that_fails_moves_nothing(self):
        self.production_runs(self.current, [self.older, self.current])
        self.staged(self.older, where="copies")
        os.chmod(self.results, 0o555)
        self.addCleanup(os.chmod, self.results, 0o755)

        result = self.vps("rollback", self.older)

        self.assertNotEqual(0, result.returncode)
        self.assertIn("cannot put back the staging records production keeps", result.stderr)
        self.assertEqual(self.current, self.production_commit())
        self.assertEqual(self.current, self.checked_out())
        self.assertEqual([], self.read(self.home, "deployed"))


if __name__ == "__main__":
    unittest.main()
