#!/usr/bin/env python3
"""Sunwin stands still (CLAUDE.md §9; docs/KE-HOACH-TAI-CAU-TRUC.md §2.7): list the files a range of commits changed that are Sunwin's.

    python -B tools/sunwin_frozen.py <from>..<to>

Run by the lead before merging a lane's package. Exit 0: the range touches nothing of Sunwin's. Exit 1: it does; the files are listed
and the merge stops until the owner says. Exit 2: nothing was examined (an empty or unknown range, a stale watch list) — never "clean".

What is Sunwin's:
  - everything under backend/sunwin/ (the Sunwin line, from step C on);
  - until step C moves them there, by the portal lead's interim list (2026-12-15): the 13 game families only Sunwin plays
    (docs/KE-HOACH-TAI-CAU-TRUC.md §3.2) wherever their code is — a folder named for the family, Games.<Family>, Games.<Family>.Tests,
    a file named for it (Sicbo*.cs, LoDeClassic.tsx), Admin<Family>*, LedgerReconciler.<Family>.* —, Sunwin's socket dialects, and
    Sunwin's stack (deploy/compose.yml, deploy/caddy/).
Families both lines play (Tài Xỉu, Bắn Cá, the card games...) are not listed: the lead weighs their files by hand until step C.
"""

import re
import subprocess
import sys
from pathlib import Path

SUNWIN_ONLY_FAMILIES = [
    "Aviator", "Baccarat", "Blackjack", "Chan", "CoUp", "Keno", "LoDe", "Qilin", "RongHo", "Roulette", "Sicbo", "SunRong", "Xeng",
]

WATCHED_PREFIXES = [
    "backend/sunwin/",
    "backend/src/Platform.GameHost/Realtime/Dialects/Sunwin",
    "deploy/caddy/",
]

WATCHED_FILES = ["deploy/compose.yml"]

ROOT = Path(__file__).resolve().parent.parent


def git(*args: str) -> str:
    return subprocess.run(["git", *args], cwd=ROOT, check=True, capture_output=True, text=True, encoding="utf-8").stdout


def family_of(path: str) -> str | None:
    parts = path.split("/")
    name = parts[-1]
    for family in SUNWIN_ONLY_FAMILIES:
        if any(p in (family, f"Games.{family}", f"Games.{family}.Tests") for p in parts[:-1]):
            return family
        # A file named for the family: the name, then a capital, a digit, a dot or an underscore (Chan.tsx, ChanRest.cs — never Channel.cs).
        tail = rf"(?=[A-Z0-9._])"
        if re.match(rf"^(?:Admin|LedgerReconciler\.)?{family}{tail}", name):
            return family
    return None


def stale_watch_list() -> list[str]:
    """A family the list names must still be somewhere the list looks: under backend/src as Games.<Family>, or moved to backend/sunwin."""
    stale = []
    for family in SUNWIN_ONLY_FAMILIES:
        if not (ROOT / "backend" / "src" / f"Games.{family}").is_dir() and not any((ROOT / "backend" / "sunwin").rglob(f"*{family}*")):
            stale.append(family)
    for prefix in WATCHED_PREFIXES:
        if prefix.endswith("/"):
            if not (ROOT / prefix).is_dir():
                stale.append(prefix)
        elif not any((ROOT / prefix).parent.glob(Path(prefix).name + "*")):
            stale.append(prefix)
    for file in WATCHED_FILES:
        if not (ROOT / file).is_file():
            stale.append(file)
    return stale


def main() -> int:
    if len(sys.argv) != 2 or ".." not in sys.argv[1]:
        print("usage: python -B tools/sunwin_frozen.py <from>..<to>", file=sys.stderr)
        return 2
    span = sys.argv[1]

    stale = stale_watch_list()
    if stale:
        print(f"the watch list is stale - not where it looks: {', '.join(stale)}; fix the list before trusting it", file=sys.stderr)
        return 2

    try:
        commits = git("rev-list", "--no-merges", span).split()
        merges = git("rev-list", "--merges", span).split()
        changed = git("log", "--name-only", "--format=", "--diff-merges=first-parent", "--no-renames", span).split("\n")
    except subprocess.CalledProcessError as error:
        print(f"git refused the range {span}: {error.stderr.strip()}", file=sys.stderr)
        return 2

    files = sorted({f for f in changed if f})
    if not commits and not merges:
        print(f"{span}: no commit in the range - nothing examined", file=sys.stderr)
        return 2

    hits: list[tuple[str, str]] = []
    for path in files:
        if path in WATCHED_FILES or any(path.startswith(p) for p in WATCHED_PREFIXES):
            hits.append((path, "Sunwin's line, dialect or stack"))
        elif (family := family_of(path)) is not None:
            hits.append((path, f"{family} (Sunwin only)"))

    print(f"{span}: {len(commits)} commits, {len(merges)} merges, {len(files)} files examined; {len(hits)} of Sunwin's")
    for path, why in hits:
        print(f"  {path}  - {why}")
    if hits:
        print("Sunwin stands still: stop the merge and ask the owner (CLAUDE.md section 9).")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
