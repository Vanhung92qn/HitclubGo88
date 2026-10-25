"""tools/vps.sh, run for real in a scratch repository with a local "vps" remote and stand-ins for ssh and curl that record
what the tool sends: a CI or e2e run's slot is named after the branch and refused for a detached HEAD before anything is
pushed; the slot's lock is taken on the VPS before its checkout moves, and a second run of the slot waits for it; the run
pushes its own ref, which is there during the run and gone after it, even when the push itself failed half-way; the run
sweeps the refs past runs left with production's copy of the sweep, never its own; a staging run — stage, stage-down, load,
load-self-test, taixiu-server-self-test — holds the staging lock before its checkout moves and cleans it; a deploy puts production's copies of its
records back before its checkout moves (review P4.6 rounds 5 to 7). Each lock is proved by running the command sent whole,
twice, in a sandbox, its run stood in for: the second waits from before the first's checkout to the end of the first's run,
and nothing moves the first's checkout under it (rounds 10-11); the sandbox starts a command where ssh does, in HOME, and
refuses docker, ssh, curl and any path of the VPS it does not move (rounds 11-12; tools/hermetic.py).
tools/test_vps_production.py runs deploy and rollback for real."""
import os
import pathlib
import shutil
import signal
import subprocess
import tempfile
import time
import unittest

from hermetic import argv, needs, outside_paths, reached, refusing

TOOLS = pathlib.Path(__file__).resolve().parent
REPO = TOOLS.parent

# ssh as tools/vps.sh calls it (`ssh varder4-deploy "<command>" ["<more>"...]`): the command — its words joined with spaces,
# as ssh joins them — recorded with the remote's refs at that moment, nothing run.
SSH = """#!/usr/bin/env bash
{ printf '%s\\n' "${*:2}"; printf '%s\\n' '--- refs ---'; git -C "$REMOTE" for-each-ref --format='%(refname)'; printf '%s\\n' '=== end ==='; } >> "$SSH_LOG"
"""
# curl for the deploy's check from outside: an api revision that is not the deployed one (the test stops there).
CURL = """#!/usr/bin/env bash
echo '{"revision":"stand-in"}'
"""
# The run a command ends with — the CI, a stage, a load run, an e2e run — as the lock tests stand it in: its start and its
# end noted, each with the commit its checkout is on, $HOLD seconds apart.
RUN = """#!/usr/bin/env bash
echo "$WHO start $(git rev-parse HEAD)" >> "$ORDER"
sleep "${HOLD:-0}"
echo "$WHO end $(git rev-parse HEAD)" >> "$ORDER"
"""
RUNS = ("deploy/scripts/ci.sh", "deploy/scripts/stage.sh", "deploy/scripts/load.sh", "deploy/scripts/load-self-test.sh",
        "deploy/scripts/taixiu-server-self-test.sh", "deploy/scripts/migrator-drill.sh", "deploy/scripts/switch-drill.sh", "e2e/run.sh")
# git in the lock tests' sandbox: the first run's checkout waits there until the test lets it go — once the second run waits
# for the lock, so the second is queued on it through the first's whole window from its checkout to its run's end (review
# P4.6 round 11: a second started only once the first's run had came after a lock released and taken again before it).
# Parked 120 s at most: a test that died without its cleanups left this git polling for good (round 12).
SANDBOX_GIT = """#!/usr/bin/env bash
if [ "${WHO:-}" = first ] && [ "${1:-}" = checkout ]; then
  : > "$PARKED"
  while [ ! -e "$GO" ]; do
    if [ "$SECONDS" -ge 120 ]; then
      echo "the sandbox's git: parked 120 s and never let go" >&2
      exit 1
    fi
    sleep 0.05
  done
fi
exec "$REAL_GIT" "$@"
"""


def git(*arguments, cwd):
    return subprocess.run(["git", *arguments], cwd=cwd, capture_output=True, text=True, check=True).stdout.strip()


@needs("bash", "git")
class VpsToolTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.repo = os.path.join(self.tmp, "repo")
        self.remote = os.path.join(self.tmp, "platform.git")
        bin_dir = os.path.join(self.tmp, "bin")
        os.makedirs(os.path.join(self.repo, "tools"))
        os.makedirs(os.path.join(self.repo, "deploy", "scripts"))
        os.makedirs(bin_dir)
        shutil.copy(TOOLS / "vps.sh", os.path.join(self.repo, "tools", "vps.sh"))
        for script in ("stage-gate.sh", "production-record.sh"):
            shutil.copy(REPO / "deploy" / "scripts" / script, os.path.join(self.repo, "deploy", "scripts", script))
        for run in RUNS:
            pathlib.Path(self.repo, run).parent.mkdir(parents=True, exist_ok=True)
            pathlib.Path(self.repo, run).write_text(RUN, newline="\n")
        for name, text in (("ssh", SSH), ("curl", CURL)):
            pathlib.Path(bin_dir, name).write_text(text, newline="\n")
            os.chmod(os.path.join(bin_dir, name), 0o755)
        self.ssh_log = os.path.join(self.tmp, "ssh.log")
        git("init", "--quiet", "--bare", self.remote, cwd=self.tmp)
        git("init", "--quiet", "-b", "p46-r2", self.repo, cwd=self.tmp)
        git("-c", "user.name=t", "-c", "user.email=t@t", "-C", self.repo, "add", "-A", cwd=self.tmp)
        git("-c", "user.name=t", "-c", "user.email=t@t", "-C", self.repo, "commit", "--quiet", "-m", "c", cwd=self.tmp)
        git("-C", self.repo, "remote", "add", "vps", self.remote, cwd=self.tmp)
        self.sha = git("-C", self.repo, "rev-parse", "HEAD", cwd=self.tmp)
        self.environment = dict(os.environ, PATH=bin_dir + os.pathsep + os.environ["PATH"], SSH_LOG=self.ssh_log, REMOTE=self.remote)

    def vps(self, *arguments, **extra):
        return subprocess.run(argv("bash", "tools/vps.sh", *arguments), cwd=self.repo, capture_output=True, text=True,
                              env=dict(self.environment, **extra))

    def sent(self):
        """Each ssh call: (the command, the remote's refs while it ran)."""
        if not os.path.exists(self.ssh_log):
            return []
        calls = []
        for block in pathlib.Path(self.ssh_log).read_text().split("=== end ===\n"):
            if block.strip():
                command, refs = block.split("--- refs ---\n")
                calls.append((command, refs.split()))
        return calls

    def sent_by(self, *arguments, **extra):
        """Runs the tool once, which must succeed and send exactly one command: (that command, the remote's refs while it
        ran). Judged on the last command sent, a run that sent nothing passed on the one before it (review P4.6 round 10)."""
        before = len(self.sent())
        result = self.vps(*arguments, **extra)
        self.assertEqual(0, result.returncode, (arguments, result.stderr))
        calls = self.sent()
        self.assertEqual(before + 1, len(calls), (arguments, calls[before:]))
        return calls[-1]

    def test_a_detached_head_names_no_slot_and_is_refused_before_anything_is_pushed(self):
        git("-C", self.repo, "checkout", "--quiet", "--detach", cwd=self.tmp)
        for command in ("test", "e2e"):
            result = self.vps(command)
            self.assertEqual(2, result.returncode, result.stderr)
            self.assertIn("a detached HEAD names no slot", result.stderr)
        self.assertEqual("", git("for-each-ref", cwd=self.remote))
        self.assertEqual([], self.sent())

    def test_a_detached_head_runs_in_the_slot_it_names(self):
        git("-C", self.repo, "checkout", "--quiet", "--detach", cwd=self.tmp)
        self.assertEqual(0, self.vps("test", "mine").returncode)
        self.assertEqual(0, self.vps("e2e", SLOT="mine").returncode)
        commands = [command for command, _ in self.sent()]
        self.assertIn("/home/deploy/ci/mine", commands[0])
        self.assertIn("/home/deploy/e2e/mine", commands[1])

    def test_each_run_holds_its_slot_s_lock_before_its_checkout_moves_sweeps_and_pushes_a_ref_of_its_own(self):
        for command, family in (("test", "ci"), ("e2e", "e2e")):
            sent, refs = self.sent_by(command)
            lock = 'exec 8> "$HOME/%s/.lock-p46-r2"' % family
            self.assertIn(lock, sent)
            self.assertLess(sent.index("flock -n 8"), sent.index("git checkout"))
            self.assertLess(sent.index("git checkout"), sent.index("prune-run-refs.sh"))
            # Its own ref while it ran, gone once the tool ended.
            mine = [ref for ref in refs if ref.startswith("refs/heads/%s/p46-r2/%s-" % (family, self.sha))]
            self.assertEqual(1, len(mine), refs)
            self.assertEqual("", git("for-each-ref", "refs/heads/" + family, cwd=self.remote))

    def test_a_sweep_that_fails_stops_no_run(self):
        # Review P4.6 round 6 (C6-1): the sweep is housekeeping. Under the remote set -e, a sweep that lost a race to another
        # ended the whole run before its tests, which read as a failure of what was under test.
        sent, _ = self.sent_by("test")
        # The sweep's slice, run in the sandbox like every sent command (review P4.6 round 12: it ran with the host's PATH).
        sandbox, _ = self.sandbox()
        pathlib.Path(sandbox, "opt", "platform", "deploy", "scripts", "prune-run-refs.sh").write_text("exit 1\n", newline="\n")
        sweep = self.sandboxed(sent[sent.index("{ [ ! -f /opt/platform/deploy/scripts/prune-run-refs.sh ]"):sent.index("CI_SLOT=")],
                               sandbox)
        result = self.start("set -e; " + sweep + " echo the run goes on", sandbox, stdout=subprocess.PIPE,
                            stderr=subprocess.PIPE, text=True)
        out, errors = result.communicate(timeout=60)
        self.assertEqual(0, result.returncode, errors)
        self.assertEqual("", reached(pathlib.Path(sandbox, "reached")))
        self.assertIn("the run goes on", out)
        self.assertIn("the refs of past runs were not swept", errors)

    def test_every_run_sweeps_with_production_s_copy_never_its_own(self):
        # Review P4.6 round 7 (C7-3): the run's own copy is the commit under test — an edit of the sweep ran against the
        # shared repository before its own tests, and could delete another run's ref, or main.
        for arguments, extra in ((["test"], {}), (["e2e"], {}), (["stage"], {}), (["load-self-test"], {})):
            sent, _ = self.sent_by(*arguments, **extra)
            self.assertIn("bash /opt/platform/deploy/scripts/prune-run-refs.sh", sent)
            self.assertNotIn("bash deploy/scripts/prune-run-refs.sh", sent)

    def test_each_staging_run_holds_the_staging_lock_before_its_checkout_moves_cleans_it_and_pushes_a_ref_of_its_own(self):
        # Review P4.6 round 7 (C7-2): the staging family had no test. The lock after the checkout let a waiting run move it
        # under the one holding it (round 1); an untracked file left in it refused every later run (round 2).
        for arguments in (["stage"], ["stage-down"], ["load", "--steps", "1"], ["load-self-test"], ["taixiu-server-self-test"], ["migrator-drill"], ["switch-drill"]):
            sent, refs = self.sent_by(*arguments)
            self.assertIn('exec 9> "$HOME/staging/.lock"', sent)
            self.assertLess(sent.index("flock -n 9"), sent.index("git checkout"))
            self.assertLess(sent.index("git checkout"), sent.index("git clean -fdq"))
            mine = [ref for ref in refs if ref.startswith("refs/heads/staged/%s-" % self.sha)]
            self.assertEqual(1, len(mine), (arguments, refs))
            self.assertEqual("", git("for-each-ref", "refs/heads/staged", cwd=self.remote))

    def words_handed_to(self, script, sent):
        """The arguments the VPS's shell hands the staging script a command ends with: the line's tail, read by a shell."""
        run = "bash deploy/scripts/%s.sh" % script
        self.assertEqual(1, sent.count(run), sent)
        tail = sent[sent.index(run) + len(run):].rstrip("\n")
        counted = subprocess.run(argv("bash", "-c", "words() { printf '%s\\n' \"$#\" \"$@\"; }; words" + tail),
                                 capture_output=True, text=True, check=True)
        lines = counted.stdout.split("\n")[:-1]
        self.assertEqual(int(lines[0]), len(lines) - 1, counted.stdout)
        return lines[1:]

    def test_a_staging_script_given_no_argument_is_handed_none_and_given_some_is_handed_each_as_it_was(self):
        # T-5: `printf ' %q' "$@"` prints its format once even with nothing to print — '' —, so with no argument the script
        # was handed ONE, the empty word: taixiu-server-self-test, for which no names means all four mutations, answered
        # "no mutation ''" (load-self-test's default list hid it there: ${@:-...} takes one empty word for no word).
        for script in ("load", "load-self-test", "taixiu-server-self-test", "migrator-drill", "switch-drill"):
            with self.subTest(script=script):
                self.assertEqual([], self.words_handed_to(script, self.sent_by(script)[0]))
        self.assertEqual(["settle-early", "no-void"],
                         self.words_handed_to("taixiu-server-self-test", self.sent_by("taixiu-server-self-test", "settle-early", "no-void")[0]))
        self.assertEqual(["--steps", "2500", "--final-hold", "300s"],
                         self.words_handed_to("load", self.sent_by("load", "--steps", "2500", "--final-hold", "300s")[0]))
        # A word a shell would split, expand or run arrives as the one word it was — and so does an empty one that WAS given.
        words = ["a b", "$(id)", "", "*", "a;b", "a'b"]
        self.assertEqual(words, self.words_handed_to("load-self-test", self.sent_by("load-self-test", *words)[0]))

    def test_stage_hands_its_flags_to_stage_sh_as_they_are_and_sends_nothing_a_shell_reads_as_more_than_a_word(self):
        # The loop for a failing suite (review P5.6, first run on the real client): the suites named, the stack kept, the
        # run going on past a failure — handed over whole, under the staging lock like every staging run.
        sent, _ = self.sent_by("stage", "--keep", "--suites", "taixiu-flow-json,taixiu-scenarios-msgpack", "--continue")
        self.assertTrue(sent.rstrip().endswith("bash deploy/scripts/stage.sh --keep --suites taixiu-flow-json,taixiu-scenarios-msgpack --continue"), sent[-200:])
        self.assertIn('exec 9> "$HOME/staging/.lock"', sent)
        sent, _ = self.sent_by("stage", "--client", "0123456789abcdef", "--upgrade-from", "production", "--taixiu-self-test")
        self.assertTrue(sent.rstrip().endswith("bash deploy/scripts/stage.sh --client 0123456789abcdef --upgrade-from production --taixiu-self-test"), sent[-200:])
        # The line is sent to a shell as it is: an argument that is not a plain word is refused here, and nothing is sent.
        before = len(self.sent())
        for argument in ("a;id", "$(id)", "a b", "a|b", "`id`", "A,B", "a,,b", "taixiu-flow-json,", "--suites=x", ">x", "a&b", "a'b", 'a"b', "*", "~", "{a,b}"):
            result = self.vps("stage", "--suites", argument)
            self.assertEqual(2, result.returncode, (argument, result.stderr))
            self.assertIn("usage: tools/vps.sh stage", result.stderr)
        self.assertEqual(before, len(self.sent()))
        self.assertEqual("", git("for-each-ref", "refs/heads/staged", cwd=self.remote))

    def test_stage_hands_the_card_tables_flag_to_stage_sh(self):
        # The thin slice on staging (P6.L): the lead's `stage --tables --keep`, and its loop on one Tiến Lên suite.
        sent, _ = self.sent_by("stage", "--tables", "--keep")
        self.assertTrue(sent.rstrip().endswith("bash deploy/scripts/stage.sh --tables --keep"), sent[-200:])
        sent, _ = self.sent_by("stage", "--tables", "--keep", "--suites", "tienlen-flow-json", "--continue")
        self.assertTrue(sent.rstrip().endswith("bash deploy/scripts/stage.sh --tables --keep --suites tienlen-flow-json --continue"), sent[-200:])
        self.assertIn("[--tables]", self.vps("stage", "a;b").stderr)

    def test_a_run_whose_push_failed_half_way_leaves_no_ref(self):
        # The push wrote the ref, then failed: its trap was set before the push, so the ref still goes (review P4.6 rounds 5
        # and 7 — set after, a push that failed half-way left a ref no trap deleted).
        git_path = pathlib.Path(shutil.which("git")).as_posix()
        failing = os.path.join(self.tmp, "bin", "git")
        pathlib.Path(failing).write_text(
            '#!/usr/bin/env bash\n"%s" "$@"; status=$?\n'
            'if [ "$1" = push ] && [[ "${4:-}" == HEAD:refs/heads/ci/* ]]; then exit 1; fi\nexit $status\n' % git_path, newline="\n")
        os.chmod(failing, 0o755)

        result = self.vps("test")

        self.assertNotEqual(0, result.returncode)
        self.assertEqual([], self.sent())
        self.assertEqual("", git("for-each-ref", "refs/heads/ci", cwd=self.remote))

    @needs("flock")
    def test_a_second_run_of_a_slot_waits_for_the_first_and_says_so(self):
        # Each command of the family, its own line run (review P4.6 round 9: e2e's could stop waiting unseen).
        for command in ("test", "e2e"):
            self.assert_a_second_holder_waits(self.sent_by(command)[0], "waiting for the slot")

    @needs("flock")
    def test_a_second_staging_run_waits_for_the_first_and_says_so(self):
        # Review P4.6 round 8 (C8-2): the staging lock was checked by the order of its text alone — one that no longer
        # waited let a second stage or load run move the checkout under the one holding it (round 1's defect). Each command
        # of the family, its own line run (round 9: load's could stop waiting unseen, and load.sh re-checks no HEAD).
        for arguments in (["stage"], ["stage-down"], ["load", "--steps", "1"], ["load-self-test"], ["taixiu-server-self-test"], ["migrator-drill"], ["switch-drill"]):
            self.assert_a_second_holder_waits(self.sent_by(*arguments)[0], "waiting for the staging lock")

    def assert_a_second_holder_waits(self, sent, message):
        """Runs the command whole, twice, in a sandbox, its run stood in for (RUN): the first is held at its checkout by the
        sandbox's git until the second, of a later commit, says it waits for the lock; then the first goes on through its
        checkout, housekeeping and run (2 s). The second must start its run only after the first's end, and never move the
        first's checkout. Whole, not its lock alone: a lock released anywhere from the checkout to the run's end — flock -u,
        its descriptor closed or opened again, its file removed — let the second move the checkout under the first; the text
        between lock and checkout missed every release past it (review P4.6 round 10); a second started only once the
        first's run had missed a release taken again before the run (round 11)."""
        sandbox, later = self.sandbox()
        command = self.sandboxed(sent, sandbox)
        self.assertIn(self.sha, command)
        order, parked, go, first_errors, second_errors = (
            pathlib.Path(sandbox, name) for name in ("order", "parked", "go", "first.err", "second.err"))
        runs = []
        # Whatever happens: the parked checkout let go, every run and all it started ended.
        self.addCleanup(self.end_runs, go, runs)
        with first_errors.open("w") as errors:
            first = self.start(command, sandbox, {"WHO": "first", "HOLD": "2"}, stdout=subprocess.DEVNULL, stderr=errors)
        runs.append(first)
        self.wait_for(parked.exists, first, "the first run never came to its checkout", first_errors)
        with second_errors.open("w") as errors:
            second = self.start(command.replace(self.sha, later), sandbox, {"WHO": "second"}, stdout=subprocess.DEVNULL,
                                stderr=errors)
        runs.append(second)
        self.wait_for(lambda: message in second_errors.read_text(), second, "the second run never waited for the lock",
                      first_errors, second_errors)
        go.touch()
        first.wait(timeout=60)
        second.wait(timeout=60)
        self.assertEqual(0, first.returncode, first_errors.read_text())
        self.assertEqual(0, second.returncode, second_errors.read_text())
        self.assertEqual("", reached(pathlib.Path(sandbox, "reached")))
        # The first's checkout on its commit from its run's start to its end; the second's run only after that end.
        self.assertEqual(["first start " + self.sha, "first end " + self.sha, "second start " + later, "second end " + later],
                         order.read_text().splitlines())

    def wait_for(self, condition, run, failure, *evidence):
        """Waits up to 60 s for condition; fails at once if the run ended first — telling what the runs wrote to the evidence
        files, which go with the sandbox (review P4.6 round 12: the failure told an exit code alone)."""
        deadline = time.monotonic() + 60
        while not condition():
            if run.poll() is not None or time.monotonic() > deadline:
                told = "".join("\n--- %s:\n%s" % (path.name, path.read_text()) for path in evidence)
                self.fail("%s (exit %s)%s" % (failure, run.poll(), told))
            time.sleep(0.05)

    @staticmethod
    def end_runs(go, runs):
        go.touch()
        for run in runs:
            if run.poll() is None:
                # The run and all it started — flock, the parked git — ended together (its own session: start).
                if hasattr(os, "killpg"):
                    os.killpg(run.pid, signal.SIGKILL)
                else:
                    run.kill()
            run.wait()

    @staticmethod
    def start(command, sandbox, extra=None, **popen):
        """A sandboxed command, started as ssh starts one: by bash, in HOME — the sandbox's /home/deploy, where a path
        relative to it stays (review P4.6 round 12: started in the test's own directory, in CI the checkout under test, such
        a path fell outside the sandbox) — with the sandbox's bin first on PATH, in a session of its own (end_runs)."""
        environment = dict(os.environ, HOME=sandbox + "/home/deploy", ORDER=sandbox + "/order", PARKED=sandbox + "/parked",
                           GO=sandbox + "/go", REACHED=sandbox + "/reached",
                           REAL_GIT=pathlib.Path(shutil.which("git")).as_posix(),
                           PATH=sandbox + "/bin" + os.pathsep + os.environ["PATH"], **(extra or {}))
        return subprocess.Popen(argv("bash", "-c", command), cwd=sandbox + "/home/deploy", env=environment,
                                start_new_session=True, **popen)

    def sandbox(self):
        """The VPS's paths a command names, in a directory of the test's own: /home/deploy, where HOME is; /srv/git with the
        bare repository — this commit and a later one; /opt/platform with a sweep that does nothing; bin, first on PATH,
        with the sandbox's git (SANDBOX_GIT) and a refusing docker, ssh and curl (tools/hermetic.py). Returns the
        directory, POSIX-spelled, and the later commit."""
        sandbox = pathlib.Path(tempfile.mkdtemp(dir=self.tmp))
        (sandbox / "home" / "deploy").mkdir(parents=True)
        bare = sandbox / "srv" / "git" / "platform.git"
        git("clone", "--quiet", "--bare", self.repo, str(bare), cwd=self.tmp)
        later = git("-c", "user.name=t", "-c", "user.email=t@t", "commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", "later",
                    cwd=bare)
        git("update-ref", "refs/heads/later", later, cwd=bare)
        sweep = sandbox / "opt" / "platform" / "deploy" / "scripts" / "prune-run-refs.sh"
        sweep.parent.mkdir(parents=True)
        sweep.write_text("exit 0\n", newline="\n")
        refusing(sandbox / "bin", "docker", "ssh", "curl")
        (sandbox / "bin" / "git").write_text(SANDBOX_GIT, newline="\n")
        os.chmod(sandbox / "bin" / "git", 0o755)
        return sandbox.as_posix(), later

    def sandboxed(self, sent, sandbox):
        """The command with the VPS's paths moved into the sandbox. It names no other path of the VPS (outside_paths): run
        in CI on the VPS itself, a path left as it was is the VPS's own (review P4.6 round 7, C7-1: this test ran a clone and
        a fetch in the real checkout)."""
        command = sent
        for path in ("/home/deploy", "/srv/git", "/opt/platform"):
            command = command.replace(path, sandbox + path)
        self.assertEqual([], outside_paths(command, sandbox), command)
        return command

    def test_a_sandboxed_command_starts_where_ssh_starts_it(self):
        # Review P4.6 round 12 (C12-1): ssh starts a command in HOME, the sandbox started it in the test's own directory — in
        # CI, the checkout under test — so a path relative to HOME fell outside the sandbox, where outside_paths, reading the
        # text, cannot see it.
        sandbox, _ = self.sandbox()
        run = self.start("mkdir -p staging && : > staging/where", sandbox)
        self.assertEqual(0, run.wait(timeout=60))
        self.assertTrue(pathlib.Path(sandbox, "home", "deploy", "staging", "where").exists())

    def test_a_command_naming_a_path_the_sandbox_does_not_move_is_never_run(self):
        # Review P4.6 round 11 (C11-2): only a path after a space, a quote, = ; or ( was seen — a redirection, a default, a
        # glued option, a brace or a ~user (that user's real home) went through to the VPS's own files.
        for sandbox in ("/tmp/tmpab12/tmpcd34", "C:/Users/someone/tmpcd34"):
            moved = "mkdir -p %s/home/deploy/ci; cd %s/home/deploy/stage; bash %s/opt/platform/deploy/scripts/x.sh" % (
                (sandbox,) * 3)
            # Today's spellings pass — production-record.sh's "$state/records"/*.json too, a path after a quoted expansion
            # (review P4.6 round 12).
            self.assertEqual([], outside_paths(moved + ' 2> /dev/null; git fetch origin "+refs/heads/*:refs/remotes/origin/*";'
                                                       ' exec 9> "$HOME/staging/.lock"; e2e/run.sh https://varder4.online/;'
                                                       ' for r in "$state/records"/*.json; do :; done', sandbox))
            for spelling in ("exec 9>/var/lock/x", "echo 2>>/var/tmp/x", "cat </srv/client/a", "${CLIENT_STORE:-/srv/client}",
                             "tar -C/srv/client", "echo a{/srv/client/x,}", "cd ~deploy/stage", "cat /data/x", "ls /etc",
                             "cp a /backup/b", 'cat "/backup/x"', 'echo "${CLIENT_STORE:-/srv/client}"'):
                self.assertNotEqual([], outside_paths(moved + "; " + spelling, sandbox), spelling)

    def test_a_deploy_puts_production_s_copies_of_the_target_s_records_back_before_its_checkout_moves(self):
        git("-C", self.repo, "branch", "-m", "main", cwd=self.tmp)
        self.vps("deploy")
        deploy = [command for command, _ in self.sent() if "deploy/scripts/deploy.sh" in command]
        self.assertEqual(1, len(deploy), self.sent())
        sent = deploy[0]
        restore = sent.index("restore_production_records ||")
        self.assertLess(sent.index("bash -s --"), restore)
        self.assertLess(restore, sent.index("record_production 'unknown %s'" % self.sha))
        self.assertLess(restore, sent.index("git checkout"))
        self.assertLess(sent.index("git checkout"), sent.index("bash deploy/scripts/deploy.sh"))
        self.assertLess(sent.index("bash deploy/scripts/deploy.sh"), sent.index("record_production '%s'" % self.sha))
        # The backup's lock (T-7): asked for once production's is held — a deploy queued behind another holds nothing a
        # backup needs while it waits — without waiting, and before the gate under the lock or anything that moves.
        self.assertLess(sent.index("flock 7"), sent.index('exec 6< "$HOME/backups/.lock"'))
        self.assertLess(sent.index('exec 6< "$HOME/backups/.lock"'), sent.index("flock -n 6 ||"))
        self.assertLess(sent.index("flock -n 6 ||"), sent.index("bash -s --"))
        self.assertEqual(1, sent.count("flock -n 6"))
        self.assertNotIn("flock 6", sent)
        # No other command of the tool takes it: staging's runs and CI run no migration on production.
        for arguments in (["stage"], ["load", "--steps", "1"], ["test"]):
            self.assertNotIn("backups/.lock", self.sent_by(*arguments)[0], arguments)


if __name__ == "__main__":
    unittest.main()
