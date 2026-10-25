#!/usr/bin/env python3
"""The paths a game must not touch when it plugs into the card tables (docs/THIET-KE-P6.md §8 V26, §11.1).

A game — its rules, its class behind the table's seam, its frames — is added beside the ledger, the identity, the socket
gateway and the tables' own frame, never inside them. This says, for two commits, which files under those paths differ:

  python3 tools/protected_paths.py BASE [TIP]     the protected files that differ between BASE and TIP (default HEAD),
                                                  one per line; exit status 1 when there is one, 0 when there is none
  python3 tools/protected_paths.py --hash [REF]   one sha256 over the protected paths as REF (default HEAD) has them

The gate of a game's step: BASE is where the step was cut (the tag of the frame, `p6-framework`, once it exists), TIP its
last commit — and nothing is printed. Python 3 standard library only; runs in a checkout.
"""
import hashlib
import subprocess
import sys

PROTECTED = {
    "the ledger": [
        "backend/src/Platform.Core/Ledger",
        "backend/src/Platform.Infrastructure/Ledger",
        "backend/src/Platform.Infrastructure/Outbox",
        "backend/src/Platform.Infrastructure/Reconciliation",
        "backend/src/Platform.Infrastructure/Persistence",
    ],
    "the identity": [
        "backend/src/Platform.Core/Identity",
        "backend/src/Platform.Infrastructure/Identity",
        "backend/src/Platform.Api/Identity",
    ],
    "the socket gateway": [
        "backend/src/Platform.GameHost/Realtime",
        "backend/src/Platform.Protocol/WireCodec.cs",
        "backend/src/Platform.Protocol/Heartbeat.cs",
    ],
    "the card tables' frame": [
        "backend/src/Platform.GameHost/Tables",
        "backend/src/Platform.Infrastructure/Tables",
        "backend/src/Platform.Protocol/Tables",
    ],
}


class PathsError(Exception):
    pass


def paths():
    return [path for group in PROTECTED.values() for path in group]


def git(repo, *arguments):
    result = subprocess.run(["git", "-C", repo, *arguments], capture_output=True, text=True)
    if result.returncode != 0:
        raise PathsError("git %s failed: %s" % (" ".join(arguments), result.stderr.strip()))
    return result.stdout


def listing(repo, ref, path):
    """Every file under PATH as REF has it: mode, object and name, one per line."""
    return git(repo, "ls-tree", "-r", ref, "--", path)


def missing(repo, ref="HEAD"):
    """The protected paths REF does not have: a path that names nothing protects nothing."""
    return [path for path in paths() if not listing(repo, ref, path).strip()]


def changed(repo, base, tip="HEAD"):
    """The protected files that differ between BASE and TIP, sorted."""
    return sorted(line for line in git(repo, "diff", "--name-only", base, tip, "--", *paths()).splitlines() if line)


def tree_hash(repo, ref="HEAD"):
    """One sha256 over every protected file as REF has it: the same hash, the same files with the same content."""
    return hashlib.sha256("".join(listing(repo, ref, path) for path in paths()).encode("utf-8")).hexdigest()


def main(argv=None):
    arguments = list(sys.argv[1:] if argv is None else argv)
    try:
        if arguments[:1] == ["--hash"] and len(arguments) <= 2:
            print(tree_hash(".", *arguments[1:]))
            return 0
        if len(arguments) not in (1, 2):
            print(__doc__.strip(), file=sys.stderr)
            return 2
        gone = missing(".", arguments[-1] if len(arguments) == 2 else "HEAD")
        if gone:
            raise PathsError("protected paths that name nothing: %s" % ", ".join(gone))
        differing = changed(".", *arguments)
        print("\n".join(differing), end="\n" if differing else "")
        return 1 if differing else 0
    except PathsError as error:
        print("FAIL: %s" % error, file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
