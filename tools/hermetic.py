"""What the tests of the deploy tools share to stay hermetic. CI runs them on the VPS itself, as `deploy`: a script under
test that reached production's docker, the VPS's own ssh or curl, or a path of the VPS — through a variable misspelt, a
command sent whole and run — acted on production (review P4.6 rounds 10 to 12).

Run as a script, it checks a command read on stdin: `python hermetic.py check <sandbox>` exits 1, naming the paths, when the
command names a path outside the sandbox — for a stand-in of ssh to refuse before it runs anything.

And what lets the same tests run on a workstation — Windows, with Git Bash — as far as that machine can run them (needs, argv,
workstation_tools, seen_by_bash, symlink, removes_open_files): a test is skipped there only for a tool or a rule of the
system the machine really lacks, named in its message, and never asks less of a script there than it does on the VPS."""
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

# A command PATH finds that the script under test must never reach — in CI on the VPS, production's docker, the VPS's own
# ssh and curl: refused, and noted in $REACHED.
REFUSED = """#!/usr/bin/env bash
printf '%s %s\\n' "$(basename "$0")" "$*" >> "$REACHED"
echo "$(basename "$0") reached from a test: $*" >&2
exit 97
"""

# The VPS's top-level directories, wherever they stand once the sandbox's own paths are set aside: after a redirection, in a
# default, glued to an option, in a brace (review P4.6 round 11: only a path after a space, a quote, = ; or ( was seen).
VPS_ROOTS = re.compile(
    r"/(?:bin|boot|data|dev|etc|home|lib|lib32|lib64|media|mnt|opt|proc|root|run|sbin|snap|srv|sys|tmp|usr|var)(?![\w.-])")
# A ~user: that user's real home, not HOME.
TILDE_USER = re.compile(r"~[A-Za-z_]")
# Any other absolute path after a separator — a URL's // aside.
ABSOLUTE = re.compile(r"""(?:^|[\s"'=;(<>|&{,:])(/(?!/)[^\s"';)]*)""")
# A double-quoted expansion — "$state/records" — that a path may follow: relative to it, not absolute.
EXPANSION = re.compile(r'"\$[^"]*"')


def needs(*tools):
    """A decorator for a test or a class of tests: skipped on a machine whose PATH lacks one of these tools, its message
    naming which. CI on the VPS has them all. A workstation's Git Bash has bash, git, GNU sed, grep and awk, and openssl;
    it has no flock and no python3 — workstation_tools stands in for those two where a script merely calls them."""
    lacking = [tool for tool in tools if shutil.which(tool) is None]
    return unittest.skipIf(lacking, "this machine has no %s" % " and no ".join(lacking))


def needs_gnu_sed():
    """A decorator: skipped where `sed` is not GNU sed — `sed -i` with no suffix, as the scripts and their tests call it."""
    try:
        version = subprocess.run(["sed", "--version"], capture_output=True, text=True).stdout
    except OSError:
        version = ""
    return unittest.skipUnless(version.startswith("sed (GNU sed)"), "this machine's sed is not GNU sed (sed -i with no suffix)")


def argv(*words):
    """What to hand subprocess (run, Popen) for a program of Git Bash — bash, sed — to be given these words AS THEY ARE.
    On Linux: the list, as ever. On Windows a process is started with ONE command line. Python writes it from the list
    and puts between quotes only the words with a blank in them; Git Bash (MSYS) then reads that line by rules of its
    own, much as a shell reads a line typed to it: in a word left bare a quote is taken away and swallows the word after
    it (a'b next arrives as "ab next", and a"b fares no better), and *, ~ and {a,b} are expanded. A test that hands a
    script a word it must refuse then sees some other word refused — and passes. Written with every word between double
    quotes, the line leaves MSYS nothing to read into it (tools/test_hermetic.py holds forty such words to that)."""
    if os.name == "posix":
        return list(words)
    return " ".join(_between_quotes(str(word)) for word in words)


def _between_quotes(word):
    """A word of a Windows command line between double quotes: a quote inside it escaped, and the backslashes before a
    quote doubled — the rule of the C runtime, which MSYS follows inside quotes."""
    written, backslashes = ['"'], 0
    for character in word:
        if character == "\\":
            backslashes += 1
            continue
        if character == '"':
            written.append("\\" * (2 * backslashes + 1))
        else:
            written.append("\\" * backslashes)
        written.append(character)
        backslashes = 0
    written.append("\\" * (2 * backslashes) + '"')
    return "".join(written)


def workstation_tools(directory):
    """Stand-ins, written into directory (made if missing: put it first on PATH), for what the scripts under test call
    and a workstation's Git Bash lacks — each only where this machine's PATH finds none, so CI on the VPS runs the real one:
      python3  the workstation's Python is `python`: this interpreter, in UTF-8 mode — as python3 is on the VPS, where what
               a script prints does not depend on a Windows code page
      flock    granted at once: no lock at all. For a script that takes its lock with nobody else after it; what the lock
               does when two runs meet is tested with the real flock alone (needs("flock"))
    Returns the names it stood in for."""
    path = pathlib.Path(directory)
    path.mkdir(parents=True, exist_ok=True)
    stand_ins = {"python3": '#!/usr/bin/env bash\nPYTHONUTF8=1 exec "%s" "$@"\n' % pathlib.Path(sys.executable).as_posix(),
                 "flock": "#!/usr/bin/env bash\nexit 0\n"}
    written = [name for name in stand_ins if shutil.which(name) is None]
    for name in written:
        (path / name).write_text(stand_ins[name], encoding="utf-8", newline="\n")
        os.chmod(path / name, 0o755)
    return written


def seen_by_bash(path):
    """A path of the test's own as a bash script comes to hold it. On Linux: the path. Under Git Bash, MSYS rewrites the
    Windows paths a script is started with — HOME among them — into its own form (C:\\Users\\x\\AppData\\Local\\Temp\\t is
    /tmp/t there), and what the script then writes down is that form: asked of cygpath, never guessed."""
    if os.name == "posix":
        return str(path)
    return subprocess.run(["cygpath", "-u", str(path)], check=True, capture_output=True, text=True).stdout.strip()


def symlink(test, target, link):
    """os.symlink for a test's fixture. Where this account may not create a symbolic link — Windows without elevation or
    Developer Mode — the test is skipped and says so: the script under test reads a link, and nothing else stands for one."""
    try:
        os.symlink(target, link)
    except OSError as error:
        # ERROR_PRIVILEGE_NOT_HELD: the one refusal that is the account's and not the test's.
        if getattr(error, "winerror", None) != 1314:
            raise
        test.skipTest("this account may not create symbolic links (Windows: not elevated, no Developer Mode)")


def removes_open_files():
    """Whether this system removes a file while a process holds it open — POSIX's rule, and what lets a checkout replace a
    script that is running. Windows refuses."""
    with tempfile.TemporaryDirectory() as scratch:
        held = os.path.join(scratch, "held")
        with open(held, "w"):
            try:
                os.remove(held)
            except OSError:
                return False
    return True


def needs_read_only_directories():
    """A decorator: skipped where a directory made read-only (mode 555) takes a write all the same — as root, and on
    Windows, where chmod takes no write access from a directory (and an elevated Git Bash writes past a deny ACL too:
    tried with icacls). Asked of the system, as the test will ask it."""
    with tempfile.TemporaryDirectory() as scratch:
        closed = os.path.join(scratch, "closed")
        os.mkdir(closed)
        os.chmod(closed, 0o555)
        try:
            with open(os.path.join(closed, "written"), "w"):
                refused = False
        except OSError:
            refused = True
        os.chmod(closed, 0o755)
    return unittest.skipUnless(refused, "a directory made read-only takes a write all the same here: as root, and on Windows, which has no such mode")


def refusing(directory, *names):
    """A refusing stand-in (REFUSED) for each name, written into directory (made if missing): put it first on PATH, with
    REACHED naming the file the calls are noted in. Returns the directory."""
    path = pathlib.Path(directory)
    path.mkdir(parents=True, exist_ok=True)
    for name in names:
        (path / name).write_text(REFUSED, newline="\n")
        os.chmod(path / name, 0o755)
    return str(path)


def reached(path):
    """What reached a refusing stand-in, noted in its REACHED file; empty when nothing did."""
    noted = pathlib.Path(path)
    return noted.read_text() if noted.exists() else ""


def outside_paths(command, sandbox):
    """The paths of a command outside its sandbox: the sandbox's own set aside, and /dev/null, which is harmless."""
    rest = command.replace(sandbox + "/", "SANDBOX:").replace("/dev/null", "DEVNULL")
    return VPS_ROOTS.findall(rest) + TILDE_USER.findall(rest) + ABSOLUTE.findall(EXPANSION.sub("EXPANDED", rest))


if __name__ == "__main__":
    if len(sys.argv) != 3 or sys.argv[1] != "check":
        sys.exit("usage: hermetic.py check <sandbox>  (the command on stdin)")
    outside = outside_paths(sys.stdin.read(), sys.argv[2])
    if outside:
        print("names a path outside the sandbox %s: %s" % (sys.argv[2], " ".join(outside)), file=sys.stderr)
        sys.exit(1)
