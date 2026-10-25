#!/usr/bin/env python3
"""Rewrite text files in the repository to UTF-8 without BOM and LF line endings.

Generators on Windows (dotnet ef migrations, dotnet new) write BOM + CRLF; the repository runs on Linux.
Run after generating files:  python tools/normalize_text.py
The same rule is enforced by backend/tests/Platform.Architecture.Tests/RepositoryHygieneTests.cs.
"""
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
FOLDERS = ["backend", "deploy", "docs", "tools", "e2e"]
ROOT_FILES = ["CLAUDE.md", "README.md", ".gitignore", ".gitattributes", ".editorconfig"]
IGNORED_FOLDERS = {"bin", "obj", ".vs", "TestResults", "node_modules", "__pycache__"}
TEXT_EXTENSIONS = {".cs", ".csproj", ".props", ".targets", ".slnx", ".json", ".yml", ".yaml", ".md", ".sh",
                   ".sql", ".conf", ".xml", ".txt", ".py", ".ps1", ".example", ".dockerignore",
                   ".editorconfig", ".gitignore", ".gitattributes", ".js", ".mjs"}
TEXT_NAMES = {"Dockerfile", "Caddyfile"}
BOM = b"\xef\xbb\xbf"


def candidates():
    for name in ROOT_FILES:
        path = ROOT / name
        if path.is_file():
            yield path
    for folder in FOLDERS:
        base = ROOT / folder
        if not base.is_dir():
            continue
        for path in base.rglob("*"):
            if any(part in IGNORED_FOLDERS for part in path.relative_to(ROOT).parts):
                continue
            if path.is_file() and (path.name in TEXT_NAMES or path.suffix.lower() in TEXT_EXTENSIONS):
                yield path


def main():
    changed = 0
    for path in candidates():
        data = path.read_bytes()
        fixed = data[len(BOM):] if data.startswith(BOM) else data
        fixed = fixed.replace(b"\r\n", b"\n")
        if b"\r" in fixed:
            print(f"refusing: lone CR in {path.relative_to(ROOT)}", file=sys.stderr)
            return 1
        if fixed != data:
            path.write_bytes(fixed)
            changed += 1
            print(f"normalized {path.relative_to(ROOT).as_posix()}")
    print(f"{changed} file(s) normalized")
    return 0


if __name__ == "__main__":
    sys.exit(main())
