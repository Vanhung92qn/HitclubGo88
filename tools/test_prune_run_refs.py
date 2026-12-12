"""Tests of deploy/scripts/prune-run-refs.sh: the refs past runs left on the VPS go a day after their run (read from their
name) or, without a stamp, a day after their commit; nothing else is touched (review P4.6 round 5)."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

from hermetic import argv, needs

PRUNE = pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "prune-run-refs.sh"
NOW = 1_791_468_000          # 2026-10-08 14:00:00 UTC
DAY = 86_400
# git as PATH finds it — in CI on the VPS, beside production's bare repository: the sweep reaches another repository only
# through a PLATFORM_GIT it no longer reads (one misspelt), and then it swept /srv/git/platform.git by this test's clock
# (review P4.6 round 10). Only the test's own repository is let through; any other call is refused, and noted.
OWN_GIT = """#!/usr/bin/env bash
if [ "${1:-}" != -C ] || [ "${2:-}" != "$OWN_REPOSITORY" ]; then
  printf '%s\\n' "$*" >> "$REACHED"
  echo "git on another repository than the test's: $*" >&2
  exit 97
fi
exec "$REAL_GIT" "$@"
"""


def git(*arguments, cwd, environment=None):
    return subprocess.run(["git", *arguments], cwd=cwd, capture_output=True, text=True, check=True, env=environment).stdout.strip()


@needs("bash", "git")
class PruneRunRefsTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.repo = os.path.join(self.tmp, "platform.git")
        git("init", "--quiet", "--bare", self.repo, cwd=self.tmp)
        self.path_first = os.path.join(self.tmp, "path-first")
        os.makedirs(self.path_first)
        pathlib.Path(self.path_first, "git").write_text(OWN_GIT, newline="\n")
        os.chmod(os.path.join(self.path_first, "git"), 0o755)
        self.reached = os.path.join(self.tmp, "reached")

    def commit(self, seconds):
        """A commit made at <seconds> since the epoch."""
        environment = dict(os.environ, GIT_AUTHOR_NAME="t", GIT_AUTHOR_EMAIL="t@t", GIT_COMMITTER_NAME="t",
                           GIT_COMMITTER_EMAIL="t@t", GIT_AUTHOR_DATE="@%d +0000" % seconds, GIT_COMMITTER_DATE="@%d +0000" % seconds)
        tree = git("hash-object", "-w", "-t", "tree", "/dev/null", cwd=self.repo)
        return git("commit-tree", tree, "-m", "c%d" % seconds, cwd=self.repo, environment=environment)

    def refs(self, **named):
        for name, commit in named.items():
            git("update-ref", "refs/heads/" + name.replace("__", "/"), commit, cwd=self.repo)

    def sweep(self, **extra):
        """The sweep run on the test's repository; git as PATH finds it lets no other through (OWN_GIT)."""
        result = subprocess.run(argv("bash", str(PRUNE)), capture_output=True, text=True,
                                env=dict(os.environ, PLATFORM_GIT=self.repo, NOW=str(NOW),
                                         PATH=self.path_first + os.pathsep + os.environ["PATH"], OWN_REPOSITORY=self.repo,
                                         REAL_GIT=pathlib.Path(shutil.which("git")).as_posix(), REACHED=self.reached, **extra))
        self.assertFalse(os.path.exists(self.reached), result.stderr)
        return result

    def prune(self, **extra):
        result = self.sweep(**extra)
        self.assertEqual(0, result.returncode, result.stderr)
        return set(git("for-each-ref", "--format=%(refname:short)", cwd=self.repo).split())

    def test_a_run_ref_goes_a_day_after_its_run_whatever_its_commit(self):
        old_commit = self.commit(NOW - 30 * DAY)
        sha = old_commit
        self.refs(**{
            "staged__%s-20261006T120000Z-11" % sha: old_commit,     # its run two days ago
            "staged__%s-20261008T120000Z-12" % sha: old_commit,     # its run today, an old commit
            "ci__p46-r2__%s-20261006T120000Z-13" % sha: old_commit,
            "e2e__main__%s-20261008T100000Z-14" % sha: old_commit,
            "portal__hitclub__%s-20261006T120000Z-15" % sha: old_commit,  # a portal's deploy (tools/vps.sh portal)
        })
        left = self.prune()
        self.assertEqual({"staged/%s-20261008T120000Z-12" % sha, "e2e/main/%s-20261008T100000Z-14" % sha}, left)

    def test_a_ref_of_the_older_shapes_goes_a_day_after_its_commit(self):
        old, new = self.commit(NOW - 2 * DAY), self.commit(NOW - 3600)
        self.refs(**{"staged__" + old: old, "staged__" + new: new, "ci-p4": old, "e2e-main": new, "stage": old})
        self.assertEqual({"staged/" + new, "e2e-main"}, self.prune())

    def test_a_ref_another_sweep_deleted_first_is_no_failure(self):
        # Review P4.6 round 6 (C6-1): sweeps run concurrently, and the one that lost the race to a ref died — under set -e,
        # with its whole CI, stage or e2e run. Here git loses it on purpose: the ref is gone when the sweep deletes it.
        old = self.commit(NOW - 30 * DAY)
        self.refs(**{"staged__" + old: old, "ci-main": old})
        loser = os.path.join(self.tmp, "git-that-loses")
        pathlib.Path(loser).write_text('#!/usr/bin/env bash\n[ "$3" = update-ref ] && git -C "$2" update-ref -d "$5"\nexec git "$@"\n', newline="\n")
        os.chmod(loser, 0o755)
        self.assertEqual(set(), self.prune(GIT=loser))

    def test_a_ref_pushed_again_to_another_commit_meanwhile_is_kept(self):
        # An old tool force-pushes its legacy name again between the sweep's listing and its delete: the delete names the
        # commit it listed, so the new push stays (review P4.6 round 6, C6-3).
        old, new = self.commit(NOW - 30 * DAY), self.commit(NOW - 60)
        self.refs(**{"ci-main": old})
        mover = os.path.join(self.tmp, "git-of-a-push-meanwhile")
        pathlib.Path(mover).write_text('#!/usr/bin/env bash\n[ "$3" = update-ref ] && git -C "$2" update-ref "$5" "$NEW"\nexec git "$@"\n', newline="\n")
        os.chmod(mover, 0o755)
        self.assertEqual({"ci-main"}, self.prune(GIT=mover, NEW=new))
        self.assertEqual(new, git("rev-parse", "refs/heads/ci-main", cwd=self.repo))

    def test_a_ref_that_cannot_be_deleted_is_told_and_the_others_still_go(self):
        # A lost race is no failure, but a ref still there as read is: told, never swallowed (review P4.6 round 6).
        old = self.commit(NOW - 30 * DAY)
        self.refs(**{"staged__" + old: old, "ci-main": old})
        stuck = os.path.join(self.tmp, "git-that-cannot-delete")
        pathlib.Path(stuck).write_text('#!/usr/bin/env bash\n[ "$3" = update-ref ] && [ "$5" = refs/heads/ci-main ] && exit 1\nexec git "$@"\n', newline="\n")
        os.chmod(stuck, 0o755)
        result = self.sweep(GIT=stuck)
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertIn("cannot delete refs/heads/ci-main", result.stderr)
        self.assertEqual({"ci-main"}, set(git("for-each-ref", "--format=%(refname:short)", cwd=self.repo).split()))

    def test_a_listing_that_fails_fails_the_sweep(self):
        # pipefail: what a git that failed to list printed is no listing (review P4.6 round 7, C7-2).
        broken = os.path.join(self.tmp, "git-that-cannot-list")
        pathlib.Path(broken).write_text('#!/usr/bin/env bash\n[ "$3" = for-each-ref ] && exit 128\nexec git "$@"\n', newline="\n")
        os.chmod(broken, 0o755)
        result = self.sweep(GIT=broken)
        self.assertNotEqual(0, result.returncode)

    def test_a_stamp_that_is_not_a_date_is_told_and_the_refs_after_it_still_go(self):
        # It stopped the sweep at that ref under set -e: every ref after it was never swept again (review P4.6 round 7).
        old = self.commit(NOW - 30 * DAY)
        malformed = "ci__p46-r2__%s-20261399T999999Z-1" % old
        self.refs(**{malformed: old, "e2e-main": old, "staged__" + old: old})
        result = self.sweep()
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertIn("cannot read the stamp of refs/heads/%s" % malformed.replace("__", "/"), result.stderr)
        self.assertEqual({malformed.replace("__", "/")}, set(git("for-each-ref", "--format=%(refname:short)", cwd=self.repo).split()))

    def test_nothing_but_run_refs_is_touched(self):
        old = self.commit(NOW - 30 * DAY)
        self.refs(main=old, **{"p46-r2": old, "stage-up": old, "mut-a401": old, "staged-notes": old})
        self.assertEqual({"main", "p46-r2", "stage-up", "mut-a401", "staged-notes"}, self.prune())


if __name__ == "__main__":
    unittest.main()
