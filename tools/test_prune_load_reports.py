"""Tests of deploy/scripts/prune-load-reports.sh: the 20 newest load reports stay, and every one the documents cite as
evidence, whatever its age (review P4.6 round 5)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

from hermetic import argv, needs

PRUNE = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "prune-load-reports.sh"


@needs("bash")
class PruneLoadReportsTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.reports = os.path.join(self.tmp, "load-reports")
        self.docs = os.path.join(self.tmp, "docs")
        os.makedirs(self.docs)
        # 25 runs, a day apart: 20261001T000000Z the oldest.
        self.stamps = ["202610%02dT000000Z" % day for day in range(1, 26)]
        for stamp in self.stamps:
            os.makedirs(os.path.join(self.reports, stamp))
        os.makedirs(os.path.join(self.reports, "notes"))

    def prune(self):
        result = subprocess.run(argv("bash", str(PRUNE), self.reports, self.docs), capture_output=True, text=True)
        self.assertEqual(0, result.returncode, result.stderr)
        return set(os.listdir(self.reports))

    def test_the_twenty_newest_stay_and_the_rest_go(self):
        self.assertEqual(set(self.stamps[5:]) | {"notes"}, self.prune())

    def test_a_report_the_documents_cite_stays_however_old(self):
        pathlib.Path(self.docs, "THIET-KE-P4.md").write_text("V12: `%s/verdict.txt`; V8: %s\n" % (self.stamps[0], self.stamps[2]), newline="\n")
        left = self.prune()
        self.assertIn(self.stamps[0], left)
        self.assertIn(self.stamps[2], left)
        self.assertNotIn(self.stamps[1], left)


if __name__ == "__main__":
    unittest.main()
