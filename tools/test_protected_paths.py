"""Tests of tools/protected_paths.py (docs/THIET-KE-P6.md §8 V26): a game plugs into the card tables without touching the
ledger, the identity, the socket gateway or the tables' own frame. The tool says which protected files differ between two
commits; here it is proven on a repository made commit by commit — and held against THIS checkout: what the branch at
hand adds to `main` touches none of them."""
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import protected_paths as pp  # noqa: E402

REPOSITORY = str(pathlib.Path(__file__).resolve().parent.parent)
TOOL = os.path.join(REPOSITORY, "tools", "protected_paths.py")


def git(repo, *arguments, check=True):
    return subprocess.run(["git", "-C", repo, *arguments], check=check, capture_output=True, text=True)


@unittest.skipUnless(shutil.which("git"), "git")
class ProtectedPathsTests(unittest.TestCase):
    """A repository with a file under every protected path, one beside each, and a game's own files."""

    def setUp(self):
        self.repo = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.repo, ignore_errors=True)
        git(self.repo, "init", "-q")
        git(self.repo, "config", "user.email", "tests@localhost")
        git(self.repo, "config", "user.name", "tests")
        git(self.repo, "config", "core.autocrlf", "false")
        self.protected = {}
        for path in pp.paths():
            # A path that ends in a file's name is that file; any other is a directory with a file in it.
            self.protected[path] = path if path.endswith(".cs") else path + "/Kept.cs"
        self.write({file: "class Kept {}" for file in self.protected.values()})
        self.write({
            "backend/src/Games.TienLen/Round.cs": "class Round {}",
            "backend/src/Platform.GameHost/Games/TienLen/TienLenGame.cs": "class TienLenGame {}",
            "backend/src/Platform.Protocol/TienLen/TienLenFrames.cs": "class TienLenFrames {}",
            "backend/src/Platform.GameHost/Platform.GameHost.csproj": "<Project />",
            "docs/NHAT-KY.md": "notes",
        })
        self.base = self.commit("the frame")

    def write(self, files):
        for path, text in files.items():
            target = os.path.join(self.repo, *path.split("/"))
            os.makedirs(os.path.dirname(target), exist_ok=True)
            with open(target, "w", encoding="utf-8", newline="\n") as handle:
                handle.write(text)

    def commit(self, message):
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "--allow-empty", "-m", message)
        return git(self.repo, "rev-parse", "HEAD").stdout.strip()

    def run_tool(self, *arguments):
        return subprocess.run([sys.executable, "-B", TOOL, *arguments], cwd=self.repo, capture_output=True, text=True)

    def test_a_game_added_beside_the_protected_paths_changes_none_of_them(self):
        before = pp.tree_hash(self.repo)
        self.write({
            "backend/src/Games.TienLen/RoundView.cs": "class RoundView {}",
            "backend/src/Platform.GameHost/Games/TienLen/TienLenRound.cs": "class TienLenRound {}",
            "backend/src/Platform.GameHost/Games/TienLen/TienLenGame.cs": "class TienLenGame { int gid; }",
            "backend/src/Platform.GameHost/Platform.GameHost.csproj": "<Project><ItemGroup /></Project>",
            "docs/NHAT-KY.md": "more notes",
        })
        self.commit("the game")

        self.assertEqual([], pp.changed(self.repo, self.base))
        self.assertEqual(before, pp.tree_hash(self.repo))
        answered = self.run_tool(self.base)
        self.assertEqual((0, ""), (answered.returncode, answered.stdout))

    def test_a_file_changed_added_or_removed_under_any_protected_path_is_named(self):
        self.assertEqual(sorted(pp.PROTECTED), ["the card tables' frame", "the identity", "the ledger", "the socket gateway"])
        for path, file in self.protected.items():
            with self.subTest(path=path):
                before = self.commit("before")
                unchanged = pp.tree_hash(self.repo)

                # Changed.
                self.write({file: "class Kept { int changed; } // " + path})
                self.commit("changed " + path)
                self.assertEqual([file], pp.changed(self.repo, before))
                self.assertNotEqual(unchanged, pp.tree_hash(self.repo))
                answered = self.run_tool(before, "HEAD")
                self.assertEqual((1, file + "\n"), (answered.returncode, answered.stdout))

                # Added beside it, for a directory; removed.
                before = self.commit("again")
                if file != path:
                    self.write({path + "/Added.cs": "class Added {}"})
                    self.commit("added under " + path)
                    self.assertEqual([path + "/Added.cs"], pp.changed(self.repo, before))
                    before = git(self.repo, "rev-parse", "HEAD").stdout.strip()
                os.remove(os.path.join(self.repo, *file.split("/")))
                self.commit("removed " + file)
                self.assertEqual([file], pp.changed(self.repo, before))
                self.write({file: "class Kept {}"})

    def test_the_hash_is_of_a_commit_and_the_same_files_give_the_same_hash(self):
        first = pp.tree_hash(self.repo, self.base)
        self.write({self.protected["backend/src/Platform.GameHost/Realtime"]: "class Kept { }"})
        changed = self.commit("gateway")
        self.assertNotEqual(first, pp.tree_hash(self.repo, changed))
        self.assertEqual(first, pp.tree_hash(self.repo, self.base))
        self.assertEqual(first + "\n", self.run_tool("--hash", self.base).stdout)

        # Put back: the same content is the same hash, whatever the history in between.
        self.write({self.protected["backend/src/Platform.GameHost/Realtime"]: "class Kept {}"})
        self.commit("back")
        self.assertEqual(first, pp.tree_hash(self.repo))

    def test_a_protected_path_that_names_nothing_is_an_error_not_a_pass(self):
        shutil.rmtree(os.path.join(self.repo, "backend", "src", "Platform.Core", "Identity"))
        self.commit("the identity moved")

        self.assertEqual(["backend/src/Platform.Core/Identity"], pp.missing(self.repo))
        answered = self.run_tool(self.base)
        self.assertEqual(2, answered.returncode)
        self.assertIn("name nothing", answered.stderr)

    def test_without_two_commits_to_compare_it_says_how_it_is_used(self):
        self.assertEqual(2, self.run_tool().returncode)
        self.assertEqual(2, self.run_tool("a", "b", "c").returncode)
        self.assertEqual(2, self.run_tool("no-such-commit").returncode)


@unittest.skipUnless(shutil.which("git"), "git")
class ThisCheckoutTests(unittest.TestCase):
    def test_every_protected_path_names_files_of_this_repository(self):
        self.assertEqual([], pp.missing(REPOSITORY))
        self.assertEqual(64, len(pp.tree_hash(REPOSITORY)))

    def test_the_list_is_the_one_the_design_names_and_a_path_leaves_it_only_here(self):
        # The ledger, the identity and the gateway (V26), and the frame a game plugs into. Taking a path out is a decision
        # somebody reads in a diff of this test - never a side effect of editing the tool.
        self.assertEqual([
            "backend/src/Platform.Core/Ledger",
            "backend/src/Platform.Infrastructure/Ledger",
            "backend/src/Platform.Infrastructure/Outbox",
            "backend/src/Platform.Infrastructure/Reconciliation",
            "backend/src/Platform.Infrastructure/Persistence",
            "backend/src/Platform.Core/Identity",
            "backend/src/Platform.Infrastructure/Identity",
            "backend/src/Platform.Api/Identity",
            "backend/src/Platform.GameHost/Realtime",
            "backend/src/Platform.Protocol/WireCodec.cs",
            "backend/src/Platform.Protocol/Heartbeat.cs",
            "backend/src/Platform.GameHost/Tables",
            "backend/src/Platform.Infrastructure/Tables",
            "backend/src/Platform.Protocol/Tables",
        ], pp.paths())

    # No test here runs the gate of a game's step on "this checkout": the gate needs the commit the step was cut at, and
    # nothing in a checkout says it. Guessed from a branch `main`, it judged the wrong thing on a CI checkout (whose
    # `main` is as old as its clone) and on a branch that carries a step beside other work; asked for in a variable, it
    # was one more skipped test, and CI allows no skip but those that ask for a client build (tools/test_ci.py). The gate
    # is run by whoever merges the step, on the step's own tip: `python tools/protected_paths.py BASE TIP` prints nothing
    # and exits 0. What the tool answers for two commits is held by the tests above.


if __name__ == "__main__":
    unittest.main()
