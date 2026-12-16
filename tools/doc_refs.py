#!/usr/bin/env python3
"""Checks that what the code and the docs point at in the docs still exists.

    python -B tools/doc_refs.py          (from the repository root)

Code comments cite the docs by address: a doc's file name, a rule or section number of CLAUDE.md, a
section of docs/VAN-HANH.md. Renaming a doc or renumbering a rule breaks those addresses silently, so
the docs are reorganised around them, and this script says when an address no longer lands. It reads
every text file git tracks and checks three kinds of pointer:

  1. "CLAUDE.md rule N", "CLAUDE.md rules N, M", "CLAUDE.md §N" or "§N.M": the numbered rule or the
     numbered section must exist in CLAUDE.md.
  2. "VAN-HANH §N" (also "VAN-HANH.md` §N"): section N must exist in docs/VAN-HANH.md.
  3. a doc file: a path ending in ".md" ("docs/THIET-KE-P6.md", "../THIET-KE-P6.md", a markdown link),
     or a bare doc name ("THIET-KE-P6.md"). A path must exist, from the repository root or from the
     file that holds it; a bare name must exist somewhere in the repository.

History is not rewritten when a doc moves (docs/QUY-UOC-TAI-LIEU.md), so file pointers inside the
history (HISTORY below) are counted but not checked. Paths into the client repository ("Client/...")
are not checked: that repository is not tracked here.

It also checks the map, docs/README.md:

  4. its game catalog (section 3) has one row for every game the migrations leave a switch (the games
     an INSERT INTO game.game_switch gives one, less those a DELETE FROM game.game_switch takes away),
     and no row for a game without one;
  5. it links every doc directly in docs/ and in docs/huong-dan-thu/.

Prints how many pointers of each kind it read and every dangling one as file:line. Exits 1 when a
pointer dangles or the map misses something, and also when it read none of a kind it must see (a
check that read nothing proves nothing).
"""

from __future__ import annotations

import re
import subprocess
import sys
from collections import Counter
from pathlib import Path

# History, and what was inherited from the old system as it was: pointers there are counted, not checked. Migrations are history too:
# one that has run is never edited, so a doc of a game removed since (docs/KE-HOACH-DON-SUNWIN.md step 2) leaves its pointer there.
HISTORY = ("docs/NHAT-KY.md", "docs/nhat-ky/", "docs/lich-su/", "docs/soat/", "docs/VA-CLIENT.md", "_ke-thua/",
           "backend/src/Platform.Infrastructure/Persistence/Sql/", "backend/src/Platform.Infrastructure/Persistence/Migrations/")

# Pointers into the client repository, which is not tracked here.
ELSEWHERE = ("Client/",)

# Doc names that are not files of this repository, on purpose.
NOT_HERE = {
    "SERVER-PHU.md": "a file of the secondary server's own copy of the repository (docs/HUONG-DAN-DEPLOY.md)",
    "THIET-KE-VIP.md": "the design to write when VIP levels are built (docs/THIET-KE-BOT-GAME-BAI.md)",
    "KHAO-SAT-LOC-MAN-HUY.md": "the first name of docs/HOP-DONG-LOC-MA-NHU-Y.md, quoted in its header",
}

# Files whose paths are test data, not pointers.
NOT_POINTERS = ("tools/test_service_tags.py", "tools/doc_refs.py")

TEXT_SUFFIXES = {
    ".md", ".cs", ".sql", ".py", ".sh", ".yml", ".yaml", ".json", ".ts", ".tsx", ".js", ".mjs", ".cjs",
    ".css", ".html", ".txt", ".props", ".targets", ".csproj", ".sln", ".slnx", ".toml", ".conf", ".example",
    ".env", ".ps1", ".xml", ".config", ".editorconfig", ".gitattributes", ".gitignore", ".dockerignore",
}
TEXT_NAMES = {"Dockerfile", "Caddyfile", "Makefile"}

RULE_CITE = re.compile(r"CLAUDE\.md[`'\"]?(?:[\s(]*§\s*\d+(?:\.\d+)?)?[\s(,]*rules?\s+"
                       r"(\d+(?:\s*(?:,|and|và|&|/|–|-|or|hoặc)\s*\d+)*)")
SECTION_CITE = re.compile(r"CLAUDE\.md[`'\"]?[\s(]*((?:§\s*\d+(?:\.\d+)?[\s,;/và&and]*)+)")
SECTION_NUMBER = re.compile(r"§\s*(\d+(?:\.\d+)?)")
SECTION_TEXT_CITE = re.compile(r"CLAUDE\.md[`'\"]?\s*§\s*\"([^\"]{2,40})\"")
VAN_HANH_CITE = re.compile(r"VAN-HANH(?:\.md)?[`'\"]?[\s,]{0,3}§\s*(\d+)")
MD_PATH = re.compile(r"(?<![\w/.\-\\])((?:\.\./|\./)*(?:[A-Za-z0-9_.\-]+/)+[A-Za-z0-9_.\-]+\.md)\b")
MD_LINK = re.compile(r"\]\(\s*<?([^)\s<>#]+\.md)(?:#[^)]*)?>?\s*\)")
BARE_NAME = re.compile(r"(?<![\w/.\-\\])([A-Z][A-Z0-9_]*(?:-[A-Z0-9_]+)+\.md)\b")

MAP = "docs/README.md"
MIGRATIONS = "backend/src/Platform.Infrastructure/Persistence/Sql"
SWITCH_INSERT = re.compile(r"INSERT INTO game\.game_switch\b(.*?);", re.IGNORECASE | re.DOTALL)
SWITCH_ROW = re.compile(r"\(\s*(\d+)\s*(?:,\s*(?:true|false)\b|\))", re.IGNORECASE)  # "(100, true, …" or "(305)"
SWITCH_DELETE = re.compile(r"DELETE FROM game\.game_switch\b(.*?);", re.IGNORECASE | re.DOTALL)
# What a switch's DELETE may say: "WHERE game_id = 501" or "WHERE game_id IN (501, 508)". Anything else takes away games unknown.
DELETED_GAMES = re.compile(r"\s*WHERE\s+game_id\s*(?:=\s*(\d+)|IN\s*\(\s*(\d+(?:\s*,\s*\d+)*)\s*\))\s*", re.IGNORECASE)
GIDS = re.compile(r"\d+(?:\s*·\s*\d+)*")


def tracked_files(root: Path) -> list[str]:
    """What git tracks or would track (not ignored), as it is on disk now: a file moved but not yet added counts
    where it lies, and a file deleted but not yet removed from the index does not count."""
    out = subprocess.run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"], cwd=root,
                         capture_output=True, check=True).stdout
    return sorted({p for p in out.decode("utf-8").split("\0") if p and (root / p).is_file()})


def is_text(path: str) -> bool:
    name = path.rsplit("/", 1)[-1]
    if name in TEXT_NAMES or name.startswith(".env"):
        return True
    dot = name.rfind(".")
    return dot >= 0 and name[dot:].lower() in TEXT_SUFFIXES


def claude_addresses(text: str) -> tuple[set[int], set[str], list[str]]:
    """The numbered rules (1., 2. ... in section 3), the numbered sections, and every heading line."""
    rules: set[int] = set()
    sections: set[str] = set()
    headings: list[str] = []
    in_money = False
    for line in text.splitlines():
        if line.startswith("#"):
            headings.append(line)
            m = re.match(r"^##\s+(\d+)\.", line)
            if m:
                sections.add(m.group(1))
                in_money = m.group(1) == "3"
            m = re.match(r"^###\s+(\d+\.\d+)\b", line)
            if m:
                sections.add(m.group(1))
            continue
        if in_money:
            m = re.match(r"^(\d+)\.\s+\*\*", line)
            if m:
                rules.add(int(m.group(1)))
    return rules, sections, headings


def van_hanh_sections(text: str) -> set[str]:
    return {m.group(1) for m in re.finditer(r"^##\s+(\d+)\.", text, re.MULTILINE)}


def switched_games(root: Path, problems: list[str]) -> set[int]:
    """Every game the migrations leave a switch: the ids their INSERT INTO game.game_switch statements give one, less the ids
    their DELETE FROM game.game_switch statements take away (a game's switch, once deleted, is never given again: its id is
    not reused). A DELETE of another form than DELETED_GAMES reads goes into problems: what it takes away is unknown."""
    inserted: set[int] = set()
    deleted: set[int] = set()
    for sql in sorted((root / MIGRATIONS).glob("V*.sql")):
        text = sql.read_text(encoding="utf-8")
        for m in SWITCH_INSERT.finditer(text):
            inserted.update(int(g) for g in SWITCH_ROW.findall(m.group(1)))
        for m in SWITCH_DELETE.finditer(text):
            where = DELETED_GAMES.fullmatch(m.group(1))
            if where is None:
                problems.append(f"{MIGRATIONS}/{sql.name}: a DELETE FROM game.game_switch not of the form "
                                f"\"WHERE game_id = n\" or \"WHERE game_id IN (n, ...)\"")
                continue
            deleted.update(int(g) for g in re.findall(r"\d+", where.group(1) or where.group(2)))
    return inserted - deleted


def catalog_games(text: str) -> list[int]:
    """The game ids of the map's catalog: the second cell of every table row in its section 3."""
    section = re.search(r"^## 3\.(.*?)(?=^## |\Z)", text, re.MULTILINE | re.DOTALL)
    games: list[int] = []
    for line in section.group(1).splitlines() if section else []:
        cells = [c.strip() for c in line.strip().strip("|").split("|")]
        if line.lstrip().startswith("|") and len(cells) > 1 and GIDS.fullmatch(cells[1]):
            games += [int(g) for g in re.findall(r"\d+", cells[1])]
    return games


def check_map(root: Path, files: list[str], seen: Counter) -> list[str]:
    """What the map misses: a game with a switch and no catalog row (or the other way), a doc it does not link."""
    text = (root / MAP).read_text(encoding="utf-8")
    missing: list[str] = []
    switched = switched_games(root, missing)
    listed = catalog_games(text)
    seen["switched game"] = len(switched)
    seen["catalog game"] = len(listed)
    for game in sorted(g for g, n in Counter(listed).items() if n > 1):
        missing.append(f"{MAP}: game {game} has more than one row in the catalog")
    for game in sorted(switched - set(listed)):
        missing.append(f"{MAP}: game {game} has a switch in the migrations and no row in the catalog (section 3)")
    for game in sorted(set(listed) - switched):
        missing.append(f"{MAP}: the catalog lists game {game}, which no migration gives a switch")
    linked = {relative(root, "docs", m.group(1)) for m in MD_LINK.finditer(text)}
    docs = [p for p in files if re.fullmatch(r"docs/(?:huong-dan-thu/)?[^/]+\.md", p) and p != MAP]
    seen["mapped doc"] = len(docs)
    missing += [f"{MAP}: no link to {p}" for p in docs if p not in linked]
    return missing


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")  # "§" and the docs' Vietnamese, whatever the console's code page
    root = Path(subprocess.run(["git", "rev-parse", "--show-toplevel"], capture_output=True, text=True,
                               check=True).stdout.strip())
    files = tracked_files(root)
    present = set(files)
    names = Counter(p.rsplit("/", 1)[-1] for p in files)

    claude = (root / "CLAUDE.md").read_text(encoding="utf-8")
    rules, sections, headings = claude_addresses(claude)
    van_hanh = van_hanh_sections((root / "docs/VAN-HANH.md").read_text(encoding="utf-8"))

    seen = Counter()
    dangling: list[str] = []
    rule16 = 0

    for path in files:
        if not is_text(path):
            continue
        try:
            text = (root / path).read_text(encoding="utf-8")
        except (UnicodeDecodeError, OSError):
            continue
        seen["files"] += 1
        if path in NOT_POINTERS:
            continue
        history = path.startswith(HISTORY)
        folder = path.rsplit("/", 1)[0] if "/" in path else ""
        previous = ""
        for number, line in enumerate(text.splitlines(), 1):
            where = f"{path}:{number}"
            line_before, previous = previous, line
            if history:
                for kind, pattern in (("claude rule", RULE_CITE), ("claude section", SECTION_CITE),
                                      ("van-hanh section", VAN_HANH_CITE), ("md path", MD_PATH),
                                      ("bare name", BARE_NAME)):
                    seen[kind] += len(pattern.findall(line))
                continue
            if "CLAUDE.md" in line and path != "CLAUDE.md":
                for m in RULE_CITE.finditer(line):
                    for n in re.findall(r"\d+", m.group(1)):
                        seen["claude rule"] += 1
                        rule16 += n == "16"
                        if int(n) not in rules:
                            dangling.append(f"{where}: CLAUDE.md has no rule {n}")
                for m in SECTION_CITE.finditer(line):
                    for n in SECTION_NUMBER.findall(m.group(1)):
                        seen["claude section"] += 1
                        if n not in sections:
                            dangling.append(f"{where}: CLAUDE.md has no section §{n}")
                for m in SECTION_TEXT_CITE.finditer(line):
                    seen["claude section"] += 1
                    if not any(m.group(1) in h for h in headings):
                        dangling.append(f"{where}: CLAUDE.md has no heading with \"{m.group(1)}\"")
            if "VAN-HANH" in line and path != "docs/VAN-HANH.md":
                for m in VAN_HANH_CITE.finditer(line):
                    seen["van-hanh section"] += 1
                    if m.group(1) not in van_hanh:
                        dangling.append(f"{where}: docs/VAN-HANH.md has no section §{m.group(1)}")
            if ".md" not in line:
                continue
            spans: list[tuple[int, int]] = []
            for m in MD_LINK.finditer(line):
                target = m.group(1)
                spans.append(m.span(1))
                if "://" in target or target.startswith(ELSEWHERE):
                    continue
                seen["md link"] += 1
                # A link lands from the file that holds it; one written from the root is accepted too.
                if relative(root, folder, target) not in present and \
                        re.sub(r"^(?:\.\./|\./)+", "", target) not in present:
                    dangling.append(f"{where}: link to {target} lands nowhere")
            for m in MD_PATH.finditer(line):
                if any(a <= m.start(1) < b for a, b in spans):
                    continue
                target = m.group(1)
                spans.append(m.span(1))
                stripped = re.sub(r"^(?:\.\./|\./)+", "", target)
                if stripped.startswith(ELSEWHERE) or stripped.rsplit("/", 1)[-1] in NOT_HERE:
                    continue
                seen["md path"] += 1
                if stripped in present or relative(root, folder, target) in present:
                    continue
                # A path written from its own project's folder ("public/aviatorclassic/SOURCES.md" in the admin's web).
                if any(p.endswith("/" + stripped) for p in files):
                    continue
                dangling.append(f"{where}: no file {target}")
            for m in BARE_NAME.finditer(line):
                if any(a <= m.start(1) < b for a, b in spans):
                    continue
                name = m.group(1)
                if name in NOT_HERE:
                    continue
                seen["bare name"] += 1
                if names[name]:
                    continue
                # A path a comment wrapped at a hyphen: "docs/HOP-DONG-" closes the line before.
                wrapped = re.search(r"([A-Za-z0-9_./-]*[A-Z0-9]-)\s*$", line_before) if m.start(1) < 12 else None
                if wrapped and m.start(1) <= len(line) - len(line.lstrip(" /#*-")) + 1:
                    whole = wrapped.group(1) + name
                    if whole in present or whole.rsplit("/", 1)[-1] in names:
                        continue
                dangling.append(f"{where}: no doc named {name}")

    dangling += check_map(root, files, seen)

    print(f"read {seen['files']} files: CLAUDE.md {seen['claude rule']} rule and {seen['claude section']} section "
          f"pointers (rules {min(rules, default=0)}–{max(rules, default=0)}, {len(sections)} sections); "
          f"VAN-HANH {seen['van-hanh section']} section pointers; doc files {seen['md path']} paths, "
          f"{seen['md link']} links, {seen['bare name']} bare names; the map: {seen['catalog game']} games in its "
          f"catalog against {seen['switched game']} switches in the migrations, {seen['mapped doc']} docs to link")
    blind = [kind for kind, least in (("claude rule", 100), ("claude section", 50), ("van-hanh section", 20),
                                      ("md path", 1000), ("bare name", 1000), ("switched game", 50),
                                      ("catalog game", 50), ("mapped doc", 100)) if seen[kind] < least]
    if rule16 == 0:
        blind.append("CLAUDE.md rule 16 (cited in the code)")
    if blind:
        print("FAIL: read too few pointers of: " + ", ".join(blind) + " (looked in the wrong place?)")
        return 1
    for line in dangling:
        print("  " + line)
    if dangling:
        print(f"FAIL: {len(dangling)} pointers land nowhere or the map misses them")
        return 1
    print("OK: every pointer lands")
    return 0


def relative(root: Path, folder: str, target: str) -> str:
    """The repository path that target, written in a file in folder, points at ('' when outside)."""
    try:
        return (root / folder / target).resolve().relative_to(root.resolve()).as_posix()
    except ValueError:
        return ""


if __name__ == "__main__":
    sys.exit(main())
