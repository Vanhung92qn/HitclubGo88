"""Tests of deploy/scripts/prune-images.sh: production's old images go, except the five newest per repository, what a
container uses, what production ran before the deploy, and what the staging PASS records of production's last ten commits
name — a rollback must find exactly what staging tested (review P4.6 round 3)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

from hermetic import argv, needs, reached, refusing

PRUNE =pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "prune-images.sh"

# docker as prune-images.sh asks it: the containers' images, a repository's images, and removals, recorded.
STUB = """#!/usr/bin/env bash
case "$1 $2" in
  "ps -a") cat "$STUB/in-use" ;;
  "image ls") grep -F "|$3:" "$STUB/images" || true ;;
  "image rm") shift 2; printf '%s\\n' "$@" >> "$STUB/removed" ;;
  *) echo "unexpected: $*" >&2; exit 2 ;;
esac
"""


@needs("bash")
class PruneImagesTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.stub = os.path.join(self.tmp, "stub")
        os.makedirs(self.stub)
        self.docker = os.path.join(self.tmp, "docker")
        pathlib.Path(self.docker).write_text(STUB, newline="\n")
        os.chmod(self.docker, 0o755)
        # docker as PATH finds it — in CI on the VPS, production's own: reached only through a DOCKER the script no longer
        # reads (one misspelt), and then it listed and removed production's images (review P4.6 round 10, C10-3).
        self.path_first = refusing(os.path.join(self.tmp, "path-first"), "docker")
        self.reached = os.path.join(self.tmp, "reached")
        self.state = os.path.join(self.tmp, "deploy-state")
        self.results = os.path.join(self.tmp, "stage-results")
        os.makedirs(self.state)
        os.makedirs(self.results)
        pathlib.Path(self.stub, "in-use").write_text("", newline="\n")
        # Seven api images a minute apart, api:t1 the oldest: t3..t7 are the five newest.
        lines = ["2026-10-08 10:%02d:00 +0000 UTC|platform/api:t%d" % (i, i) for i in range(1, 8)]
        pathlib.Path(self.stub, "images").write_text("\n".join(lines) + "\n", newline="\n")

    def prune(self, before=None):
        arguments = ["bash", str(PRUNE)]
        if before is not None:
            path = os.path.join(self.tmp, "before")
            pathlib.Path(path).write_text("".join(ref + "\n" for ref in before), newline="\n")
            arguments.append(path)
        # HOME the test's own: on the VPS, CI runs as deploy, whose HOME holds production's records (review P4.6 round 9).
        environment = dict(os.environ, DOCKER=self.docker, STUB=self.stub, DEPLOY_STATE=self.state, STAGE_RESULTS=self.results,
                           HOME=os.path.join(self.tmp, "home"), PATH=self.path_first + os.pathsep + os.environ["PATH"],
                           REACHED=self.reached)
        result = subprocess.run(argv(*arguments), capture_output=True, text=True, env=environment)
        self.assertEqual("", reached(self.reached), result.stderr)
        self.assertEqual(0, result.returncode, result.stderr)
        removed = pathlib.Path(self.stub, "removed")
        return sorted(removed.read_text().split()) if removed.exists() else []

    def passed(self, commit, refs):
        """The record deploy/scripts/stage.sh writes, with the images the tested containers ran."""
        images = ",".join('"%s":"sha256:%s"' % (ref, "a" * 64) for ref in refs)
        pathlib.Path(self.results, "%s.0123456789abcdef.json" % commit).write_text(
            '{"commit":"%s","client":"0123456789abcdef","passedAt":"x","suites":["s"],"images":{%s}}\n' % (commit, images), newline="\n")

    def production_ran(self, *commits):
        """production.history as tools/vps.sh writes it, the oldest first."""
        pathlib.Path(self.state, "production.history").write_text("".join(commit + "\n" for commit in commits), newline="\n")

    def test_beyond_the_five_newest_the_old_images_go(self):
        self.assertEqual(["platform/api:t1", "platform/api:t2"], self.prune())

    def test_an_image_a_container_uses_stays(self):
        pathlib.Path(self.stub, "in-use").write_text("platform/api:t1\n", newline="\n")
        self.assertEqual(["platform/api:t2"], self.prune())

    def test_what_production_ran_before_the_deploy_stays(self):
        self.assertEqual(["platform/api:t2"], self.prune(before=["platform/api:t1"]))

    def test_the_images_production_s_last_commits_passed_with_stay(self):
        older, newer, staged_only = "a" * 40, "b" * 40, "c" * 40
        self.passed(older, ["platform/api:t1"])
        self.passed(newer, ["platform/api:t2"])
        self.passed(staged_only, ["platform/api:t1"])
        self.production_ran(older, newer)
        self.assertEqual([], self.prune())

    def test_the_images_of_a_record_production_kept_a_copy_of_stay_once_staging_pruned_its_own(self):
        # Review P4.6 round 5 (C5-2): an older commit's stage.sh keeps its newest records only, by count.
        commit = "a" * 40
        self.passed(commit, ["platform/api:t1"])
        records = os.path.join(self.state, "records")
        os.makedirs(records)
        name = "%s.0123456789abcdef.json" % commit
        os.replace(os.path.join(self.results, name), os.path.join(records, name))
        self.production_ran(commit)
        self.assertEqual(["platform/api:t2"], self.prune())

    def test_a_commit_staged_but_never_production_protects_nothing(self):
        self.passed("c" * 40, ["platform/api:t1"])
        self.production_ran("b" * 40)
        self.assertEqual(["platform/api:t1", "platform/api:t2"], self.prune())

    def test_only_production_s_last_ten_commits_count(self):
        oldest = "a" * 40
        self.passed(oldest, ["platform/api:t1"])
        self.production_ran(oldest, *[("%040x" % i) for i in range(1, 11)])
        self.assertEqual(["platform/api:t1", "platform/api:t2"], self.prune())


if __name__ == "__main__":
    unittest.main()
