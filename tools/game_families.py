#!/usr/bin/env python3
"""The files of each game family, wherever the restructure has put them (docs/KE-HOACH-BUOC-C.md §2, §7).

    python -B tools/game_families.py count             each family's tracked files, by area (a markdown table)
    python -B tools/game_families.py list <Family>     a family's tracked files, one per line
    python -B tools/game_families.py strays            the platform's files that name a family's namespace, with the families
    python -B tools/game_families.py lanes             step C's lanes: each lane's files, and the platform's files more than one lane
                                                       names (the shared files whose edits are queued, docs/KE-HOACH-BUOC-C.md §7)

A file is a family's by where it is and what it is called, the rule tools/sunwin_frozen.py reads by:
  - a folder of its path is the family's: <Family>, Games.<Family>, Games.<Family>.Tests, or a line's
    (Sunwin.Games.<Family>, HitclubGo88.Games.<Family>.Hosting.Tests, ...); a Slots folder of one machine (MiniPoker, KimCuong...)
    is Slots';
  - or its name is the family's: the name, then a capital, a digit, a dot or an underscore (Chan.tsx, ChanRest.cs, never
    Channel.cs), also after Admin or LedgerReconciler.;
  - a migration (Persistence/Sql, Persistence/Migrations) by its name's words (V021_baucua.sql); an e2e script by its name's start.
A file no rule matches is the platform's; `strays` lists those of them that still name a family's namespace (Games.<Family>,
....Games.<Family>), the files to cut into a seam or to move with the family.

Reads the tree git tracks (git ls-files), from the repository this file is in, or --repo. Exit 0: done. Exit 2: nothing to trust —
git refused, or a family of the list has no rules project anywhere the rules look (a family renamed, a layout this tool does not
know): fix the list before trusting a count.

Python 3 standard library only.
"""

from __future__ import annotations

import argparse
import re
import subprocess
import sys
from collections import defaultdict
from pathlib import Path

# The 28 families (backend/src/Games.* on main b0dffbbb; docs/KE-HOACH-BUOC-C.md §1).
FAMILIES = [
    "Aviator", "Baccarat", "BanCa", "BauCua", "Blackjack", "Chan", "CoUp", "Keno", "Lieng", "LoDe", "MauBinh", "Phom", "Poker", "Qilin",
    "RongHo", "Roulette", "SamLoc", "Sicbo", "Slots", "SunRong", "TaiXiu", "TienLen", "TrenDuoi", "Volta", "Xeng", "XiDach", "XiTo", "XocDia",
]

# Names that stand for a family besides its own: Slots' machines and their admin, Xì Dách's Sunwin version.
ALIASES = {
    "Slots": ["Slot", "MiniSlot", "BigSlot", "Cc30Slot", "MiniPoker", "KimCuong", "ThanTai", "ThuyCung", "HaiTac", "Avenger", "DragonBall",
              "LanSinh", "LocMaNhuY", "TuThanThu", "TayDu", "OngDo", "NaTra", "BiNgo", "Santa", "Momotaro", "Frankenstein"],
    "XiDach": ["XiHoangGia"],
}

# The words of a migration's name that stand for a family (V170_minislot.sql, V260_xihoanggia.sql).
MIGRATION_WORDS = {
    "Slots": ["minislot", "bigslot", "cc30slot", "thuycung", "avenger", "haitac", "thantai", "kimcuong", "slot"],
    "XiDach": ["xihoanggia", "xidach"],
    "Poker": ["poker", "pokeraof"],
}

# The starts of an e2e script's name that stand for a family (baucualive-flow.mjs, c5taixiujackpot-local.mjs).
E2E_STARTS = {
    "Slots": ["bigslot", "minislot", "slot", "bingo", "frankenstein", "momotaro", "santa", "natra", "ongdo", "taydu", "tuthanthu",
              "lansinh", "locmanhuy", "minipoker", "kimcuong", "thantai", "thuycung", "haitac", "avenger", "dragonball", "cc30"],
    "TaiXiu": ["c5taixiujackpot", "txmd5", "taixiumd5"],
    "XiDach": ["xihoanggia"],
    "Poker": ["pokeraof"],
}

# Step C's lanes (docs/KE-HOACH-BUOC-C.md §7), each family in one.
LANES = {
    "S": ["SunRong", "Qilin", "Xeng", "CoUp", "Chan", "Keno", "XiDach", "Blackjack", "LoDe", "Aviator"],
    "B": ["XiTo", "Lieng", "SamLoc", "TienLen", "MauBinh", "Phom", "Poker"],
    "M": ["TrenDuoi", "Slots", "BanCa", "TaiXiu"],
    "L": ["Volta", "RongHo", "Roulette", "Sicbo", "Baccarat", "BauCua", "XocDia"],
}

AREAS = ["rules", "rules-tests", "hosting", "hosting-tests", "protocol", "gamehost", "infra", "reconcile", "backoffice", "migrations",
         "admin", "admin-web", "worker", "api", "loadgen", "core", "tests:GameHost", "tests:Ledger", "tests:Admin", "tests:Api",
         "tests:Architecture", "tests:Core", "tests:Identity", "e2e", "other"]

LINE_ROOT = r"(?:Sunwin\.|HitclubGo88\.)?"
FAMILY_NAMES = "|".join(FAMILIES)
# A folder that is a family's project: Games.BauCua, Games.BauCua.Tests, Sunwin.Games.BauCua.Hosting, HitclubGo88.Games.BauCua.Hosting.Tests.
PROJECT_FOLDER = re.compile(rf"^{LINE_ROOT}Games\.({FAMILY_NAMES})(\.Hosting)?(\.Tests)?$")
NAMESPACE = re.compile(rf"\b(?:{LINE_ROOT}Games|\w+\.Games)\.({FAMILY_NAMES})\b")


def _prefixes(family: str) -> list[str]:
    return sorted([family, *ALIASES.get(family, [])], key=len, reverse=True)


def family_of(path: str) -> str | None:
    """The family a tracked file is, or None: the platform's (or no game's)."""
    parts = path.split("/")
    name, folders = parts[-1], parts[:-1]
    for folder in folders:
        match = PROJECT_FOLDER.match(folder)
        if match:
            return match.group(1)
    for folder in folders:
        for family in FAMILIES:
            if folder in _prefixes(family):
                return family
    for family in sorted(FAMILIES, key=lambda f: -max(len(p) for p in _prefixes(f))):
        for prefix in _prefixes(family):
            # Admin<Family>…, LedgerReconciler.<Family>…, a test's No<Family>Rounds, a partial's <Class>.<Family>… (SocketGatewayTests.BauCuaLive.cs).
            if re.match(rf"^(?:Admin|No|[A-Za-z0-9]+\.)?{prefix}(?=[A-Z0-9._])", name):
                return family
    lowered = name.lower()
    if "/Persistence/Sql/" in path or "/Persistence/Migrations/" in path:
        stem = re.sub(r"^(v\d+_|\d+_)", "", lowered)
        for family in FAMILIES:
            for word in MIGRATION_WORDS.get(family, [family.lower()]):
                if re.search(rf"(^|_){word}($|_|\.)", stem) or ("/Migrations/" in path and word in stem):
                    return family
    if path.startswith("e2e/"):
        best = None
        for family in FAMILIES:
            for start in [family.lower(), *E2E_STARTS.get(family, [])]:
                if lowered.startswith(start) and (best is None or len(start) > len(best[1])):
                    best = (family, start)
        return best[0] if best else None
    return None


def block_of(path: str) -> str:
    """The block a path is in: platform, sunwin, hitclubgo88 — backend/src and backend/tests are the platform's until step C empties them."""
    match = re.match(r"backend/(platform|sunwin|hitclubgo88)/", path)
    if match:
        return match.group(1)
    return "platform" if path.startswith("backend/") else "other"


def area_of(path: str) -> str:
    """What part of a family a file is: its pure rules, its hosting block, or which of the platform's projects holds it."""
    if path.startswith("e2e/"):
        return "e2e"
    match = re.match(r"backend/(?:(?:platform|sunwin|hitclubgo88)/)?(src|tests)/([^/]+)/", path)
    if not match:
        return "other"
    kind, project = match.groups()
    family_project = PROJECT_FOLDER.match(project)
    if family_project:
        hosting = family_project.group(2) is not None
        tests = family_project.group(3) is not None
        return ("hosting" if hosting else "rules") + ("-tests" if tests else "")
    if "/Persistence/Sql/" in path or "/Persistence/Migrations/" in path:
        return "migrations"
    if kind == "tests":
        short = re.sub(r"^Platform\.|\.Tests$", "", project)
        return f"tests:{short}" if f"tests:{short}" in AREAS else "other"
    if project.startswith("Platform.Admin"):
        return "admin-web" if "/web/" in path else "admin"
    if "/Reconciliation/" in path:
        return "reconcile"
    if "/Backoffice/" in path:
        return "backoffice"
    for prefix, area in (("Platform.GameHost", "gamehost"), ("Platform.Infrastructure", "infra"), ("Platform.Protocol", "protocol"),
                         ("Platform.Api", "api"), ("Platform.Worker", "worker"), ("Platform.LoadGen", "loadgen"), ("Platform.Core", "core")):
        if project.startswith(prefix):
            return area
    return "other"


def tracked(repo: Path) -> list[str]:
    out = subprocess.run(["git", "-C", str(repo), "ls-files", "backend", "e2e"], capture_output=True, text=True, encoding="utf-8", check=True)
    return [line for line in out.stdout.split("\n") if line]


def missing_families(files: list[str]) -> list[str]:
    """Families with no rules file anywhere: the list or the layout is stale, and a count would be a count of the wrong thing."""
    seen = {family_of(f) for f in files if area_of(f) == "rules"}
    return [f for f in FAMILIES if f not in seen]


def strays(repo: Path, files: list[str]) -> dict[str, list[str]]:
    """The platform's C# files (no family's by the rules) that name a family's namespace — migrations aside, which stay."""
    found = {}
    for path in files:
        if not path.endswith(".cs") or family_of(path) is not None or "/Persistence/" in path or not path.startswith("backend/"):
            continue
        text = (repo / path).read_text(encoding="utf-8", errors="replace")
        families = sorted(set(NAMESPACE.findall(text)))
        if families:
            found[path] = families
    return found


def lane_of(family: str) -> str:
    return next(lane for lane, families in LANES.items() if family in families)


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--repo", default=str(Path(__file__).resolve().parent.parent))
    parser.add_argument("command", choices=["count", "list", "strays", "lanes"])
    parser.add_argument("family", nargs="?")
    arguments = parser.parse_args(argv)
    # Windows consoles default to a code page: the table's Vietnamese header must still print.
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    repo = Path(arguments.repo)
    if sorted(f for lane in LANES.values() for f in lane) != sorted(FAMILIES):
        print("the lanes do not hold every family exactly once: fix LANES", file=sys.stderr)
        return 2
    try:
        files = tracked(repo)
    except (subprocess.CalledProcessError, OSError) as error:
        print(f"git refused to list the tree: {error}", file=sys.stderr)
        return 2
    missing = missing_families(files)
    if missing:
        print(f"no rules project found for {', '.join(missing)}: the list or the layout is stale - nothing counted", file=sys.stderr)
        return 2

    by_family: dict[str, list[str]] = defaultdict(list)
    for path in files:
        family = family_of(path)
        if family is not None:
            by_family[family].append(path)

    if arguments.command == "list":
        if arguments.family not in FAMILIES:
            print(f"no family {arguments.family!r}: one of {', '.join(FAMILIES)}", file=sys.stderr)
            return 2
        print("\n".join(by_family[arguments.family]))
        return 0

    if arguments.command == "count":
        used = [a for a in AREAS if any(area_of(p) == a for f in FAMILIES for p in by_family[f])]
        print("| Họ | " + " | ".join(used) + " | tổng |")
        print("|---|" + "---|" * (len(used) + 1))
        for family in FAMILIES:
            counts = defaultdict(int)
            for path in by_family[family]:
                counts[area_of(path)] += 1
            print(f"| {family} | " + " | ".join(str(counts[a]) for a in used) + f" | {len(by_family[family])} |")
        total = sum(len(v) for v in by_family.values())
        print(f"\n{total} of {len(files)} tracked files under backend/ and e2e/ are a family's.", file=sys.stderr)
        return 0

    found = strays(repo, files)
    if arguments.command == "strays":
        for path, families in sorted(found.items()):
            print(f"{path}: {' '.join(families)}")
        print(f"\n{len(found)} platform files name a family's namespace.", file=sys.stderr)
        return 0

    # lanes
    for lane, families in LANES.items():
        count = sum(len(by_family[f]) for f in families)
        print(f"lane {lane}: {count} files - {', '.join(families)}")
    owners = defaultdict(set)
    for path in files:
        family = family_of(path)
        if family is not None:
            owners[path].add(lane_of(family))
    overlapping = [p for p, lanes in owners.items() if len(lanes) > 1]
    print(f"files in two lanes: {len(overlapping)}")
    shared = {p: sorted({lane_of(f) for f in fams}) for p, fams in found.items()}
    print("platform files that name the families of more than one lane (queued edits):")
    for path, lanes in sorted(shared.items()):
        if len(lanes) > 1:
            print(f"  {path}: {' '.join(lanes)}")
    print("platform files that name the families of one lane (that lane's to cut or move):")
    for path, lanes in sorted(shared.items()):
        if len(lanes) == 1:
            print(f"  {path}: {lanes[0]}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
