#!/usr/bin/env python3
"""Give the assets the decompile left in `_frompack` folders their original names back (gen-B clients Go88 and Hitclub, C3:
docs/cong/hitclub/VA-CLIENT.md, section "C3").

The decompile named every asset whose source path was lost "<original>_<uuid8>.<ext>", and an animation clip
"<uuid8>_<uuid8>.anim" with its original name only inside the clip's "_name". Cocos Creator 2.4 takes asset.name from the file
name, so the client's lookups by name (cc.Animation.play("animLoading"), the lobby's prefab map) find nothing. Each file moves
with its .meta: the uuid inside the .meta, which every reference goes by, does not change. A new name that clashes in its
folder (case-insensitively: the editor runs on Windows) goes into a "<uuid8>/" subfolder instead.

  python3 -B tools/frompack_rename.py plan   PROJECT PLAN.json [--at REV]
      write the rename list from commit REV (default HEAD) and print how many files would change; PROJECT is not touched
  python3 -B tools/frompack_rename.py apply  PROJECT PLAN.json [--only UUID8,...] [--dry-run]
      move each planned file and its .meta with `git mv`, write a folder .meta for each new "<uuid8>/" folder, then run verify
      and check; --dry-run changes nothing and prints how many files it would move
  python3 -B tools/frompack_rename.py verify PROJECT PLAN.json [--only UUID8,...]
      every planned file has left its old path and sits at its new one, its .meta holding its own uuid
  python3 -B tools/frompack_rename.py check  PROJECT BASE
      from commit BASE to the index (after the commit: HEAD) only renames at 100 % and new folder .meta files; every .meta
      uuid of BASE is still there, a new one only in a new folder .meta; no two names in one folder differ only in case; no
      .meta differs between the working tree and the index (an editor that rewrote one)

Run it with the editor closed; the editor re-imports the moved assets by itself on its next start. Exit status 0 = every rule
holds, 1 = a rule broke (each one printed), 2 = usage. Python 3 standard library and git only.
"""
import json
import os
import re
import subprocess
import sys
import uuid as uuidlib
from collections import Counter

RESERVED = {"con", "prn", "aux", "nul"} | {"com%d" % i for i in range(1, 10)} | {"lpt%d" % i for i in range(1, 10)}
BAD_CHARACTERS = re.compile(r'[<>:"/\\|?*\x00-\x1f]')
DECOMPILED = re.compile(r"^(.*)_([0-9a-f]{8})$")
UUID = re.compile(rb'"uuid":\s*"([0-9a-f-]{36})"')
CLIP_NAME = re.compile(rb'"_name":\s*"([^"]*)"')
FOLDER_IMPORTER = re.compile(rb'"importer":\s*"folder"')
# The folder .meta Cocos Creator 2.4.15 writes, field for field as the clients' own folder .meta files have it.
FOLDER_META = ('{\n  "ver": "1.1.3",\n  "uuid": "%s",\n  "importer": "folder",\n  "isBundle": false,\n  "bundleName": "",\n'
               '  "priority": 1,\n  "compressionType": {},\n  "optimizeHotUpdate": {},\n  "inlineSpriteFrames": {},\n'
               '  "isRemoteBundle": {},\n  "subMetas": {}\n}')


def git(project, *arguments, data=None):
    result = subprocess.run(["git", "-C", project, "-c", "core.quotepath=false", *arguments], input=data, capture_output=True)
    if result.returncode != 0:
        raise SystemExit("git %s failed: %s" % (" ".join(arguments), result.stderr.decode("utf-8", "replace").strip()))
    return result.stdout


def commit_of(project, rev):
    return git(project, "rev-parse", "--verify", rev + "^{commit}").decode().strip()


def tracked(project, rev=None):
    """The paths of commit REV, or of the index when REV is None."""
    out = git(project, "ls-tree", "-r", "-z", "--name-only", rev) if rev else git(project, "ls-files", "-z")
    return [path for path in out.decode("utf-8").split("\0") if path]


def contents(project, specs):
    """The bytes of each "REV:path" (":path" is the index), in the order asked."""
    if not specs:
        return []
    out = git(project, "cat-file", "--batch", data=("\n".join(specs) + "\n").encode("utf-8"))
    found, at = [], 0
    for spec in specs:
        end = out.index(b"\n", at)
        header = out[at:end].split()
        if header[-1] == b"missing":
            raise SystemExit("not in git: " + spec)
        size = int(header[2])
        found.append(out[end + 1:end + 1 + size])
        at = end + 1 + size + 1
    return found


def uuids_of(blob):
    return [u.decode() for u in UUID.findall(blob)]


def plan(project, out, rev):
    head = commit_of(project, rev)
    paths = tracked(project, head)
    pathset = set(paths)
    candidates, broken, left = [], [], 0
    for path in paths:
        if "/_frompack/" not in "/" + path or path.endswith(".meta"):
            continue
        folder, name = path.rsplit("/", 1) if "/" in path else ("", path)
        base, ext = os.path.splitext(name)
        match = DECOMPILED.match(base)
        if not match:
            continue
        if path + ".meta" not in pathset:
            broken.append("no .meta tracked: " + path)
            continue
        candidates.append((path, folder, base, ext, match))
    metas = contents(project, ["%s:%s.meta" % (head, c[0]) for c in candidates])
    clips = {c[0]: blob for c, blob in zip([c for c in candidates if c[3] == ".anim"],
                                           contents(project, ["%s:%s" % (head, c[0]) for c in candidates if c[3] == ".anim"]))}
    items = []
    for (path, folder, base, ext, match), meta in zip(candidates, metas):
        own = uuids_of(meta)
        if not own:
            broken.append("no uuid in " + path + ".meta")
            continue
        if match.group(2) != own[0][:8]:
            left += 1  # a real name that happens to end in "_" and eight hex digits: not the decompile's
            continue
        if ext == ".anim":
            found = CLIP_NAME.search(clips[path])
            original = found.group(1).decode("utf-8") if found else ""
        else:
            original = match.group(1)
        if (not original or BAD_CHARACTERS.search(original) or original != original.strip() or original.endswith(".")
                or original.split(".")[0].lower() in RESERVED):
            broken.append("unusable original name %r for %s" % (original, path))
            continue
        items.append({"from": path, "dir": folder, "orig": original, "ext": ext, "uuid": own[0]})
    planned = {it["from"] for it in items} | {it["from"] + ".meta" for it in items}
    # The names that stay in each folder: files and folders alike, compared lower-case.
    staying = {}
    for path in paths:
        if path in planned:
            continue
        parts = path.split("/")
        for depth in range(1, len(parts) + 1):
            staying.setdefault("/".join(parts[:depth - 1]), set()).add(parts[depth - 1].lower())
    groups = {}
    for it in items:
        groups.setdefault((it["dir"], (it["orig"] + it["ext"]).lower()), []).append(it)
    new_folders = set()
    for (folder, lower), members in groups.items():
        kept = staying.get(folder, set())
        clash = len(members) > 1 or lower in kept or (lower + ".meta") in kept
        for it in members:
            it["subfolder"] = clash
            if clash:
                sub = folder + "/" + it["uuid"][:8]
                new_folders.add(sub)
                it["to"] = sub + "/" + it["orig"] + it["ext"]
            else:
                it["to"] = folder + "/" + it["orig"] + it["ext"]
    targets = Counter(it["to"].lower() for it in items) + Counter(it["to"].lower() + ".meta" for it in items)
    for sub in new_folders:
        folder, name = sub.rsplit("/", 1)
        if name.lower() in staying.get(folder, set()) or (name + ".meta").lower() in staying.get(folder, set()):
            broken.append("new folder clashes with a name already there: " + sub)
        targets[sub.lower()] += 1
        targets[sub.lower() + ".meta"] += 1
    for target, count in targets.items():
        if count > 1:
            broken.append("two renames land on " + target)
    summary = {
        "files": len(items), "inPlace": sum(1 for it in items if not it["subfolder"]),
        "intoSubfolder": sum(1 for it in items if it["subfolder"]), "newFolders": len(new_folders),
        "clashGroups": sum(1 for members in groups.values() if members[0]["subfolder"]),
        "leftAsTheyAre": left, "byExtension": dict(sorted(Counter(it["ext"] for it in items).items())),
    }
    with open(out, "w", encoding="utf-8", newline="\n") as handle:
        json.dump({"head": head, "summary": summary, "items": items, "newFolders": sorted(new_folders)}, handle,
                  indent=1, ensure_ascii=False)
    print("plan at %s: %d files would change (+ their .meta), %d new folders (+ .meta); %s"
          % (head[:12], len(items), len(new_folders), json.dumps(summary, ensure_ascii=False)))
    for line in broken:
        print("  FAIL  " + line)
    return 1 if broken else 0


def selected(the_plan, only):
    if not only:
        return the_plan["items"], the_plan["newFolders"]
    keys = set(only.split(","))
    items = [it for it in the_plan["items"] if it["uuid"][:8] in keys]
    return items, sorted({it["to"].rsplit("/", 1)[0] for it in items if it["subfolder"]})


def apply(project, the_plan, only, dry_run):
    items, folders = selected(the_plan, only)
    exists = lambda path: os.path.exists(os.path.join(project, path))  # noqa: E731
    to_move = [it for it in items if exists(it["from"])]
    moved_before = [it for it in items if not exists(it["from"]) and exists(it["to"])]
    lost = [it for it in items if not exists(it["from"]) and not exists(it["to"])]
    to_make = [folder for folder in folders if not exists(folder + ".meta")]
    for it in lost:
        print("  FAIL  neither the old nor the new path is there: " + it["from"])
    if dry_run:
        print("dry run: would move %d files (+ their .meta), %d already moved; would make %d folders (+ .meta); nothing changed"
              % (len(to_move), len(moved_before), len(to_make)))
        return 1 if lost else 0
    if lost:
        return 1
    if commit_of(project, "HEAD") != the_plan["head"]:
        print("  FAIL  HEAD moved since the plan was made (plan %s)" % the_plan["head"][:12])
        return 1
    for folder in to_make:
        os.makedirs(os.path.join(project, folder), exist_ok=True)
        with open(os.path.join(project, folder + ".meta"), "w", encoding="utf-8", newline="\n") as handle:
            handle.write(FOLDER_META % uuidlib.uuid4())
        git(project, "add", "--", folder + ".meta")
    for it in to_move:
        git(project, "mv", "--", it["from"], it["to"])
        git(project, "mv", "--", it["from"] + ".meta", it["to"] + ".meta")
    print("moved %d files (+ their .meta), %d already moved; made %d folders (+ .meta)"
          % (len(to_move), len(moved_before), len(to_make)))
    failed = verify(project, the_plan, only)
    return 1 if check(project, the_plan["head"]) or failed else 0


def verify(project, the_plan, only):
    items, folders = selected(the_plan, only)
    broken = []
    for it in items:
        if os.path.exists(os.path.join(project, it["from"])):
            broken.append("old path still there: " + it["from"])
        meta = os.path.join(project, it["to"] + ".meta")
        if not os.path.exists(os.path.join(project, it["to"])) or not os.path.exists(meta):
            broken.append("missing at its new path: " + it["to"])
            continue
        with open(meta, "rb") as handle:
            own = uuids_of(handle.read())
        if not own or own[0] != it["uuid"]:
            broken.append("uuid changed: " + it["to"] + ".meta")
    for folder in folders:
        if not os.path.exists(os.path.join(project, folder + ".meta")):
            broken.append("folder without its .meta: " + folder)
    print("verify: %d planned files, %d planned folders" % (len(items), len(folders)))
    for line in broken:
        print("  FAIL  " + line)
    return 1 if broken else 0


def check(project, base):
    base = commit_of(project, base)
    broken = []
    status = git(project, "-c", "diff.renameLimit=1000000", "diff", "--cached", "-z", "-M100%", "--name-status", base)
    fields = [field for field in status.decode("utf-8").split("\0") if field]
    renames, added_folders, at = 0, [], 0
    while at < len(fields):
        kind = fields[at]
        if kind[0] in "RC":
            old, new = fields[at + 1], fields[at + 2]
            at += 3
            if kind == "R100":
                renames += 1
            else:
                broken.append("not a pure rename (%s): %s -> %s" % (kind, old, new))
            continue
        path = fields[at + 1]
        at += 2
        if kind == "A" and path.endswith(".meta"):
            added_folders.append(path)
        else:
            broken.append("not a rename nor a new folder .meta (%s): %s" % (kind, path))
    index_paths = tracked(project)
    index_set = set(index_paths)
    folder_blobs = contents(project, [":" + path for path in added_folders])
    for path, blob in zip(added_folders, folder_blobs):
        holds = path[:-len(".meta")] + "/"
        if not FOLDER_IMPORTER.search(blob) or not any(p.startswith(holds) for p in index_paths):
            broken.append("added .meta that is not a folder's: " + path)
    base_metas = [path for path in tracked(project, base) if path.endswith(".meta")]
    index_metas = [path for path in index_paths if path.endswith(".meta")]
    before = Counter(u for blob in contents(project, ["%s:%s" % (base, p) for p in base_metas]) for u in uuids_of(blob))
    after = Counter(u for blob in contents(project, [":" + p for p in index_metas]) for u in uuids_of(blob))
    in_folders = Counter(u for blob in folder_blobs for u in uuids_of(blob))
    lost, extra = before - after, after - before
    for u in sorted(lost):
        broken.append("uuid gone from every .meta: " + u)
    if extra != in_folders:
        for u in sorted((extra - in_folders) + (in_folders - extra)):
            broken.append("uuid added outside a new folder .meta, or a folder .meta uuid not new: " + u)
    names = {}
    for path in index_set:
        parts = path.split("/")
        for depth in range(1, len(parts) + 1):
            names.setdefault(("/".join(parts[:depth - 1]), parts[depth - 1].lower()), set()).add(parts[depth - 1])
    for (folder, _), spelled in sorted(names.items()):
        if len(spelled) > 1:
            broken.append("names that differ only in case in %s/: %s" % (folder, ", ".join(sorted(spelled))))
    unstaged = [path for path in git(project, "diff", "-z", "--name-only").decode("utf-8").split("\0") if path.endswith(".meta")]
    for path in unstaged:
        broken.append(".meta differs between the working tree and the index: " + path)
    print("check %s..index: %d renames at 100 %%, %d new folder .meta; uuids in %d .meta: %d before, %d after; %d paths, "
          "%d names per folder" % (base[:12], renames, len(added_folders), len(index_metas), sum(before.values()),
                                   sum(after.values()), len(index_set), len(names)))
    for line in broken:
        print("  FAIL  " + line)
    return 1 if broken else 0


def main(argv):
    def option(name, takes_value=True):
        if name not in argv:
            return None
        at = argv.index(name)
        value = argv[at + 1] if takes_value and at + 1 < len(argv) else True
        del argv[at:at + (2 if takes_value else 1)]
        return value

    only, at, dry_run = option("--only"), option("--at"), option("--dry-run", takes_value=False)
    if len(argv) != 3 or argv[0] not in ("plan", "apply", "verify", "check"):
        print(__doc__)
        return 2
    mode, project, path = argv
    if mode == "plan":
        return plan(project, path, at or "HEAD")
    if mode == "check":
        return check(project, path)
    with open(path, encoding="utf-8") as handle:
        the_plan = json.load(handle)
    if mode == "apply":
        return apply(project, the_plan, only, bool(dry_run))
    return verify(project, the_plan, only)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
