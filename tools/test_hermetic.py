"""Tests of tools/hermetic.py, the guard the deploy tools' tests share (review P4.6 round 12): blind, every test that leans
on it — a refusing docker, ssh or curl first on PATH, a command checked for paths outside its sandbox — passes while the
script under test reaches production's docker or files in CI on the VPS. And of what lets the same tests run on a workstation
(Windows, Git Bash) as far as it can run them: a skip that names what the machine lacks, a stand-in written only where the
machine has none, a path told as the script holds it."""
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest
import unittest.mock

from hermetic import argv, needs, outside_paths, reached, refusing, removes_open_files, seen_by_bash, symlink, workstation_tools

HERMETIC = pathlib.Path(__file__).resolve().parent / "hermetic.py"


@needs("bash")
class HermeticTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)

    def test_a_refusing_stand_in_refuses_and_notes_the_call(self):
        noted = os.path.join(self.tmp, "reached")
        first = refusing(os.path.join(self.tmp, "bin"), "docker", "ssh")
        environment = dict(os.environ, PATH=first + os.pathsep + os.environ["PATH"], REACHED=noted)
        self.assertEqual("", reached(noted))

        # Calls that do nothing even where the guard is broken and they reach the real programs: no such docker command, a
        # host that never resolves (.invalid, RFC 2606).
        result = subprocess.run(argv("bash", "-c", "docker p46-hermetic-probe; ssh -o BatchMode=yes p46-hermetic.invalid true"),
                                capture_output=True, text=True, env=environment)

        self.assertEqual(97, result.returncode)
        self.assertEqual("docker p46-hermetic-probe\nssh -o BatchMode=yes p46-hermetic.invalid true\n", reached(noted))
        self.assertIn("docker reached from a test", result.stderr)

    def test_the_check_refuses_a_command_naming_a_path_outside_its_sandbox_before_anything_runs(self):
        sandbox = pathlib.Path(self.tmp).as_posix()
        check = [sys.executable, str(HERMETIC), "check", sandbox]
        inside = subprocess.run(check, input="cd %s/home/deploy && ls 2> /dev/null" % sandbox, capture_output=True, text=True)
        outside = subprocess.run(check, input="ls %s/home/deploy /var/lib/docker" % sandbox, capture_output=True, text=True)

        self.assertEqual(0, inside.returncode, inside.stderr)
        self.assertEqual(1, outside.returncode)
        self.assertIn("/var/lib/docker", outside.stderr)
        self.assertEqual(outside_paths("ls /var/lib/docker", sandbox)[0], "/var")


class NeedsTests(unittest.TestCase):
    """Guarded by nothing: a `needs` that skipped whatever the machine has would skip its own test with the rest — and a
    run in which everything is skipped is green."""

    def test_needs_skips_only_for_a_tool_the_machine_lacks_and_names_it(self):
        # A PATH of the test's own, with one tool on it — under the name every system finds it by.
        first = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, first, ignore_errors=True)
        for name in ("p5-here", "p5-here.bat"):
            pathlib.Path(first, name).write_text("exit 0\n", newline="\n")
            os.chmod(os.path.join(first, name), 0o755)
        ran = []
        with unittest.mock.patch.dict(os.environ, PATH=first):
            @needs("p5-here")
            def with_what_is_here():
                ran.append("ran")

            @needs("p5-here", "p5-not-here", "nor-this-one")
            def with_what_is_not():
                ran.append("ran though a tool is missing")

        try:
            with_what_is_here()
        except unittest.SkipTest as skipped:
            self.fail("skipped though the machine has the tool: %s" % skipped)
        with self.assertRaises(unittest.SkipTest) as skipped:
            with_what_is_not()
        self.assertEqual(["ran"], ran)
        self.assertEqual("this machine has no p5-not-here and no nor-this-one", str(skipped.exception))


@needs("bash")
class WorkstationTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)

    def test_a_stand_in_is_written_only_for_a_tool_the_machine_lacks_and_does_what_a_script_asks_of_it(self):
        first = os.path.join(self.tmp, "bin")
        written = workstation_tools(first)
        self.assertEqual(sorted(name for name in ("flock", "python3") if shutil.which(name) is None), sorted(written))
        self.assertEqual(sorted(written), sorted(os.listdir(first)))
        environment = dict(os.environ, PATH=first + os.pathsep + os.environ["PATH"])
        # What the stand-in itself makes of python3, whatever the shell running the tests has set for Python.
        for name in ("PYTHONIOENCODING", "PYTHONUTF8"):
            environment.pop(name, None)
        # Whichever answers — the machine's own or the stand-in — python3 runs a script and a lock nobody holds is granted.
        script = 'python3 -c "print(\'T\\u00e0i X\\u1ec9u\')" && exec 9> "$1" && flock 9'
        result = subprocess.run(argv("bash", "-c", script, "sh", pathlib.Path(self.tmp, "lock").as_posix()), capture_output=True, env=environment)
        self.assertEqual(0, result.returncode, result.stderr)
        if "python3" in written:
            # The stand-in's words are UTF-8, as python3's are on the VPS — not the workstation's code page.
            self.assertEqual("T\u00e0i X\u1ec9u", result.stdout.decode("utf-8").strip())

    # Words a shell would make something else of — and so does MSYS, of a Windows command line that leaves them bare.
    WORDS = ["a'b", 'a"b', "it's", "'", '"', "a'b\"c", "a\\b", "a\\", "\\", 'a\\"b', "a b", "", " ", "a\tb", "*", "a*", "?", "[a]", "~", "{a,b}",
             "$HOME", "$(id)", "`id`", "a;id", "a|b", "a&b", ">x", "<x", "!x", "#x", "%PATH%", "^", "a^b", "\u00e9", "T\u00e0i X\u1ec9u",
             "C:\\Users\\x", "/tmp/x", "//x", "a=b", "@x", "--suites=x", "a,,b"]

    def test_every_word_reaches_a_script_as_the_test_wrote_it(self):
        show = 'for word in "$@"; do printf "%s\\0" "$word"; done'

        def given(*words):
            shown = subprocess.run(argv("bash", "-c", show, "sh", *words), capture_output=True, cwd=self.tmp)
            self.assertEqual(0, shown.returncode, shown.stderr)
            return shown.stdout.decode("utf-8").split("\0")[:-1]
        for word in self.WORDS:
            with self.subTest(word=word):
                # With a word after it: a quote left open would swallow that one too.
                self.assertEqual([word, "next"], given(word, "next"))
        self.assertEqual(self.WORDS, given(*self.WORDS))
        if os.name == "posix":
            self.assertEqual(["bash", "a'b", "*"], argv("bash", "a'b", "*"))

    def test_a_path_is_told_as_a_bash_script_holds_it(self):
        home = os.path.join(self.tmp, "home")
        os.makedirs(home)
        result = subprocess.run(argv("bash", "-c", 'printf %s "$HOME"'), capture_output=True, text=True, env=dict(os.environ, HOME=home))
        self.assertEqual(seen_by_bash(home), result.stdout)
        if os.name == "posix":
            self.assertEqual(home, seen_by_bash(home))

    def test_a_link_this_account_may_not_make_skips_the_test_and_any_other_refusal_is_the_tests_own(self):
        link = os.path.join(self.tmp, "link")
        # Skips here where the account may not make one: there is nothing more to hold then.
        symlink(self, "target", link)
        self.assertEqual("target", os.readlink(link))
        # This account makes links: a link that cannot be made now is the test's own mistake — an error, never a skip.
        try:
            symlink(self, "target", os.path.join(self.tmp, "no-such-directory", "link"))
        except unittest.SkipTest:
            self.fail("a refusal that is not the account's was made a skip")
        except OSError:
            pass
        else:
            self.fail("a link in a directory that is not there was made")

    def test_whether_an_open_file_can_be_removed_is_asked_of_the_system(self):
        self.assertEqual(os.name == "posix", removes_open_files())
