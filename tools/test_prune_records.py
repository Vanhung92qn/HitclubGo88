"""Tests of deploy/scripts/prune-records.sh: the 100 most recent staging records are kept, and every record of a commit
production ran lately (production.history's last ten, production.commit) — the gate needs them to roll back, and
prune-images.sh keeps their images only while they exist (review P4.6 round 4)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

from hermetic import argv, needs

PRUNE = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "prune-records.sh"
CLIENT = "0123456789abcdef"


@needs("bash")
class PruneRecordsTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.results = os.path.join(self.tmp, "stage-results")
        self.state = os.path.join(self.tmp, "deploy-state")
        os.makedirs(self.results)
        os.makedirs(self.state)
        # 110 records, commit 1 the oldest, a minute apart.
        self.commits = ["%040x" % i for i in range(1, 111)]
        for minute, commit in enumerate(self.commits):
            path = pathlib.Path(self.results, "%s.%s.json" % (commit, CLIENT))
            path.write_text('{"commit":"%s","client":"%s"}\n' % (commit, CLIENT), newline="\n")
            os.utime(path, (1_700_000_000 + 60 * minute, 1_700_000_000 + 60 * minute))

    def prune(self):
        # HOME the test's own: on the VPS, CI runs as deploy, whose HOME holds production's records (review P4.6 round 9).
        environment = dict(os.environ, STAGE_RESULTS=self.results, DEPLOY_STATE=self.state, HOME=os.path.join(self.tmp, "home"))
        result = subprocess.run(argv("bash", str(PRUNE)), capture_output=True, text=True, env=environment)
        self.assertEqual(0, result.returncode, result.stderr)
        return {name.split(".")[0] for name in os.listdir(self.results)}

    def test_the_hundred_most_recent_are_kept_and_the_rest_go(self):
        left = self.prune()
        self.assertEqual(set(self.commits[10:]), left)

    def test_the_records_of_production_s_last_commits_stay_however_old(self):
        pathlib.Path(self.state, "production.history").write_text("%s\n%s\n" % (self.commits[0], self.commits[3]), newline="\n")
        left = self.prune()
        self.assertIn(self.commits[0], left)
        self.assertIn(self.commits[3], left)
        self.assertNotIn(self.commits[1], left)

    def test_the_commit_production_runs_stays_even_unknown(self):
        pathlib.Path(self.state, "production.commit").write_text("unknown %s\n" % self.commits[2], newline="\n")
        self.assertIn(self.commits[2], self.prune())

    def test_only_production_s_last_ten_commits_count(self):
        older = self.commits[0]
        pathlib.Path(self.state, "production.history").write_text(older + "\n" + "".join(c + "\n" for c in self.commits[100:110]), newline="\n")
        self.assertNotIn(older, self.prune())


if __name__ == "__main__":
    unittest.main()
