"""Tests of deploy/scripts/production-record.sh: what production runs, its last ten distinct commits, and its own copies of
their staging records — out of reach of any stage.sh's pruning (review P4.6 round 5) — put back where every reader looks
(rounds 6 and 7)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

from hermetic import argv, needs, needs_read_only_directories

SCRIPT = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "production-record.sh"
CLIENT = "0123456789abcdef"


@needs("bash")
class ProductionRecordTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.state = os.path.join(self.tmp, "deploy-state")
        self.results = os.path.join(self.tmp, "stage-results")
        os.makedirs(self.state)
        os.makedirs(self.results)

    def record(self, what, function="record_production", failing_copies=False):
        script = 'source "$1"; %s "$2"' % function
        # HOME the test's own too (review P4.6 round 9): on the VPS, CI runs as deploy, whose HOME holds production's
        # deploy-state — a variable name mistyped in the script wrote there before the test turned red.
        environment = dict(os.environ, DEPLOY_STATE=self.state, STAGE_RESULTS=self.results, HOME=os.path.join(self.tmp, "home"))
        if failing_copies:
            # A cp that fails, as on a full disk: every copy the script makes fails, whoever runs it (root included).
            bin_dir = os.path.join(self.tmp, "failing-bin")
            os.makedirs(bin_dir, exist_ok=True)
            pathlib.Path(bin_dir, "cp").write_text("#!/usr/bin/env bash\necho 'cp: no space left on device' >&2\nexit 1\n",
                                                   newline="\n")
            os.chmod(os.path.join(bin_dir, "cp"), 0o755)
            environment["PATH"] = bin_dir + os.pathsep + environment["PATH"]
        return subprocess.run(argv("bash", "-c", script, "record", str(SCRIPT), what), capture_output=True, text=True, env=environment)

    def staged(self, commit, client=CLIENT):
        pathlib.Path(self.results, "%s.%s.json" % (commit, client)).write_text('{"commit":"%s","client":"%s"}\n' % (commit, client),
                                                                                newline="\n")

    def history(self):
        return pathlib.Path(self.state, "production.history").read_text().split()

    def test_an_unknown_commit_is_recorded_as_such_and_touches_no_history(self):
        result = self.record("unknown " + "a" * 40)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual("unknown " + "a" * 40 + "\n", pathlib.Path(self.state, "production.commit").read_text())
        self.assertFalse(pathlib.Path(self.state, "production.history").exists())

    def test_a_commit_deployed_again_moves_to_the_end_and_ten_lines_are_ten_commits(self):
        commits = ["%040x" % i for i in range(1, 11)]
        for commit in commits:
            self.assertEqual(0, self.record(commit).returncode)
        # Toggles of an incident: 9 and 10 deployed again and again.
        for commit in [commits[8], commits[9]] * 3:
            self.record(commit)
        self.assertEqual(commits[:8] + [commits[8], commits[9]], self.history())
        self.record(commits[0])
        self.assertEqual(commits[1:] + [commits[0]], self.history())

    def test_the_records_of_production_s_commits_are_copied_and_kept_while_it_ran_them_lately(self):
        commits = ["%040x" % i for i in range(1, 12)]
        for commit in commits:
            self.staged(commit)
            self.assertEqual(0, self.record(commit).returncode)
        kept = sorted(os.listdir(os.path.join(self.state, "records")))
        # The first commit left the last ten: its copy went; the staging record itself is stage.sh's business.
        self.assertEqual(["%s.%s.json" % (commit, CLIENT) for commit in commits[1:]], kept)
        self.assertTrue(pathlib.Path(self.results, "%s.%s.json" % (commits[0], CLIENT)).exists())

    def test_every_client_s_record_of_the_commit_is_copied(self):
        commit = "a" * 40
        self.staged(commit)
        self.staged(commit, client="fedcba9876543210")
        self.assertEqual(0, self.record(commit).returncode)
        self.assertEqual(["%s.%s.json" % (commit, CLIENT), "%s.fedcba9876543210.json" % commit],
                         sorted(os.listdir(os.path.join(self.state, "records"))))

    def test_every_copy_goes_back_where_staging_lost_it_or_kept_one_that_names_no_pair_and_no_other_is_overwritten(self):
        # Review P4.6 rounds 6 and 7 (C6-2, C7-4): every reader must find them — an older commit's own gate and image pruning
        # read stage-results only, for every commit of the history, not the target alone. A record staging kept that names
        # its pair may be newer than the copy (the pair staged again): kept. One that names no pair proves nothing: repaired.
        commit, earlier, other = "a" * 40, "b" * 40, "fedcba9876543210"
        for each in (earlier, commit):
            self.staged(each)
            self.assertEqual(0, self.record(each).returncode)
        self.staged(commit, client=other)
        self.assertEqual(0, self.record(commit).returncode)
        lost = pathlib.Path(self.results, "%s.%s.json" % (earlier, CLIENT))
        lost.unlink()
        broken = pathlib.Path(self.results, "%s.%s.json" % (commit, CLIENT))
        broken.write_text('{"commit":"', newline="\n")
        newer = pathlib.Path(self.results, "%s.%s.json" % (commit, other))
        newer.write_text('{"commit":"%s","client":"%s","passedAt":"later"}\n' % (commit, other), newline="\n")

        self.assertEqual(0, self.record("", function="restore_production_records").returncode)

        self.assertEqual('{"commit":"%s","client":"%s"}\n' % (earlier, CLIENT), lost.read_text())
        self.assertEqual('{"commit":"%s","client":"%s"}\n' % (commit, CLIENT), broken.read_text())
        self.assertIn('"passedAt":"later"', newer.read_text())
        self.assertEqual([], [name for name in os.listdir(self.results) if name.startswith(".")])

    def test_a_copy_that_fails_fails_the_record_and_the_restore_wherever_it_falls_in_the_loop(self):
        # Review P4.6 round 8 (C8-1): with the failing copy the loop's last command, its status was the function's even
        # without the explicit return — a failure followed by a record staging kept read as success, and a rollback went on
        # to a gate that refused after its checkout moved. And no case made a record_production copy fail at all.
        failing, kept = "a" * 40, "b" * 40
        for commit in (failing, kept):
            self.staged(commit)
            self.assertEqual(0, self.record(commit).returncode)
        os.remove(os.path.join(self.results, "%s.%s.json" % (failing, CLIENT)))
        # Staging's own record of the other names its pair as stage.sh writes it (a field after the client): nothing to copy
        # after the failure, so the failure is the function's to tell.
        pathlib.Path(self.results, "%s.%s.json" % (kept, CLIENT)).write_text(
            '{"commit":"%s","client":"%s","passedAt":"2026-10-08T00:00:00Z"}\n' % (kept, CLIENT), newline="\n")

        self.assertNotEqual(0, self.record("", function="restore_production_records", failing_copies=True).returncode)

        self.staged("c" * 40)
        self.assertNotEqual(0, self.record("c" * 40, failing_copies=True).returncode)

    def test_a_restore_that_cannot_write_fails(self):
        commit = "a" * 40
        self.staged(commit)
        self.assertEqual(0, self.record(commit).returncode)
        shutil.rmtree(self.results)
        pathlib.Path(self.results).write_text("a file where the directory goes\n", newline="\n")
        self.assertNotEqual(0, self.record("", function="restore_production_records").returncode)

    @needs_read_only_directories()
    def test_a_restore_whose_copy_fails_fails(self):
        commit = "a" * 40
        self.staged(commit)
        self.assertEqual(0, self.record(commit).returncode)
        os.remove(os.path.join(self.results, "%s.%s.json" % (commit, CLIENT)))
        os.chmod(self.results, 0o555)
        self.addCleanup(os.chmod, self.results, 0o755)
        self.assertNotEqual(0, self.record("", function="restore_production_records").returncode)

    def test_a_record_that_cannot_be_written_fails(self):
        # A directory where the file goes: no write can succeed, whoever runs it (root included).
        os.makedirs(os.path.join(self.state, "production.commit.tmp"))
        self.assertNotEqual(0, self.record("a" * 40).returncode)
        self.assertFalse(pathlib.Path(self.state, "production.commit").exists())


if __name__ == "__main__":
    unittest.main()
