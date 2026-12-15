#!/usr/bin/env python3
"""The admin panel's web, said the same at two commits (docs/KE-HOACH-TAI-CAU-TRUC.md §4, step B3; steps C and D prove with it that a
line's admin shows what it showed): the menu, and every page's first drawing, from the shell's own code.

    python -B tools/admin_web_snapshot.py <before> <after> [--keep DIR]

<before>, <after>: a commit (anything git names) or WORKTREE (the files on disk, uncommitted changes included). It needs the web's own
packages, installed from its lock file (`npm ci` in backend/src/Platform.Admin/web): the bundler (esbuild, Vite's) and React. Nothing
is added. Exit 0: the two say the same, byte for byte. Exit 1: they differ (the first differing lines are printed; --keep DIR writes
both whole). Exit 2: nothing was compared (a patch that did not land, a menu without items, a missing package) — never "the same".

What it reads, at each commit, from backend/src/Platform.Admin/web/src:
  W1 the menu: the shell's NAV (group, view, label, icon) and CONTROL ("Chỉnh cầu": view, label, icon, portalGame), in their order;
  W2 the shell drawn on the server (react-dom/server) once for every view of the menu, with the portal's games [] and then [2100]:
     the sidebar, the topbar and the page's first drawing — before any effect runs, so no request is sent. The clock is frozen and
     Math.random seeded the same before each drawing.

THE THREE PATCHES. To reach the shell from outside, a copy of App.tsx is patched at exactly three fixed places. Each must be found
EXACTLY ONCE, or the tool stops with exit 2 — a patch that matched nothing would compare a shell nobody drew:
  P1 `useState<View>('dashboard')`       -> the view to draw (the shell's first view);
  P2 `useState<readonly number[]>([])`   -> the portal's games (what /api/admin/portal-games would answer);
  P3 `export { Shell, NAV, CONTROL }` added at the end — `function Shell(`, `const NAV` and `const CONTROL` declared once each.
A change of App.tsx keeps these three as they are, or changes this tool in the same commit.
"""

import argparse
import difflib
import io
import pathlib
import shutil
import subprocess
import sys
import tarfile
import tempfile

WEB = "backend/src/Platform.Admin/web"
HARNESS = pathlib.Path(__file__).with_name("admin_web_snapshot.mjs")

PATCHES = [
    ("P1", "useState<View>('dashboard')", "useState<View>((globalThis as any).__SNAPSHOT_VIEW__)"),
    ("P2", "useState<readonly number[]>([])", "useState<readonly number[]>((globalThis as any).__SNAPSHOT_PORTAL_GAMES__)"),
]
DECLARED_ONCE = ["function Shell(", "const NAV", "const CONTROL"]


class Refused(Exception):
    """Nothing was compared."""


def git(root, *args, binary=False):
    out = subprocess.run(["git", *args], cwd=root, capture_output=True, check=False)
    if out.returncode != 0:
        raise Refused(f"git {' '.join(args)}: {out.stderr.decode(errors='replace').strip()}")
    return out.stdout if binary else out.stdout.decode()


def tree_at(root, rev, into):
    """The web's src/ at rev (or on disk), copied into `into`."""
    if rev == "WORKTREE":
        shutil.copytree(root / WEB / "src", into)
        return
    archive = git(root, "archive", "--format=tar", rev, "--", f"{WEB}/src", binary=True)
    with tarfile.open(fileobj=io.BytesIO(archive)) as tar:
        for member in tar.getmembers():
            if member.isfile():
                relative = pathlib.PurePosixPath(member.name).relative_to(f"{WEB}/src")
                target = into / pathlib.Path(*relative.parts)
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(tar.extractfile(member).read())
    if not (into / "App.tsx").is_file():
        raise Refused(f"{rev}: no {WEB}/src/App.tsx")


def patch(app, rev):
    text = app.read_text(encoding="utf-8")
    for name, old, new in PATCHES:
        count = text.count(old)
        if count != 1:
            raise Refused(f"{rev}: patch {name} `{old}` found {count} times in App.tsx (exactly once wanted)")
        text = text.replace(old, new)
    for declaration in DECLARED_ONCE:
        count = text.count(declaration)
        if count != 1:
            raise Refused(f"{rev}: patch P3 needs `{declaration}` declared once in App.tsx, found {count} times")
    app.write_text(text + "\nexport { Shell, NAV, CONTROL }\n", encoding="utf-8", newline="\n")


def snapshot(root, rev):
    with tempfile.TemporaryDirectory(prefix="admin-web-snapshot-") as work:
        work = pathlib.Path(work)
        src = work / "src"
        tree_at(root, rev, src)
        patch(src / "App.tsx", rev)
        out = work / "snapshot.txt"
        run = subprocess.run(["node", str(HARNESS), str(src), str(root / WEB), str(out)], capture_output=True, text=True, check=False)
        if run.returncode != 0:
            raise Refused(f"{rev}: the harness failed ({run.returncode}):\n{run.stdout}{run.stderr}")
        text = out.read_text(encoding="utf-8")
    lines = text.splitlines()
    nav = sum(1 for line in lines if line.startswith("nav | "))
    control = sum(1 for line in lines if line.startswith("control | "))
    drawings = sum(1 for line in lines if line.startswith("# W2 "))
    # A check that saw nothing proves nothing: a menu of items, a drawing of each, a known item.
    if nav == 0 or control == 0 or drawings == 0 or not any(line.startswith("control | result | Tài Xỉu |") for line in lines):
        raise Refused(f"{rev}: the snapshot holds {nav} menu items, {control} items of Chỉnh cầu, {drawings} drawings")
    return text, f"{nav} menu items, {control} items of Chỉnh cầu, {drawings} drawings, {len(text.encode())} bytes"


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("before")
    parser.add_argument("after")
    parser.add_argument("--keep", type=pathlib.Path, help="write both snapshots into this folder")
    args = parser.parse_args()
    # The menu is Vietnamese: print it as UTF-8 whatever the console's code page (Windows' is not).
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
    root = pathlib.Path(git(pathlib.Path.cwd(), "rev-parse", "--show-toplevel").strip())
    for package in ["esbuild", "react", "react-dom"]:
        if not (root / WEB / "node_modules" / package / "package.json").is_file():
            raise Refused(f"{WEB}/node_modules/{package} is missing: run `npm ci` in {WEB}")

    before, said_before = snapshot(root, args.before)
    after, said_after = snapshot(root, args.after)
    print(f"{args.before}: {said_before}")
    print(f"{args.after}: {said_after}")
    if args.keep:
        args.keep.mkdir(parents=True, exist_ok=True)
        (args.keep / "before.txt").write_text(before, encoding="utf-8", newline="\n")
        (args.keep / "after.txt").write_text(after, encoding="utf-8", newline="\n")
    if before == after:
        print("the same, byte for byte")
        return 0
    diff = list(difflib.unified_diff(before.splitlines(), after.splitlines(), args.before, args.after, lineterm="", n=1))
    print(f"DIFFERENT: {sum(1 for line in diff if line[:1] in '+-' and line[:3] not in ('+++', '---'))} lines")
    print("\n".join(diff[:60]))
    return 1


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Refused as refused:
        print(f"NOTHING COMPARED: {refused}", file=sys.stderr)
        sys.exit(2)
