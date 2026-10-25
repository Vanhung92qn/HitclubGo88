#!/usr/bin/env python3
"""Image tags by content (docs/THIET-KE-P4.md §4.7.3, risk R7).

Each service's image is tagged with the last commit that touched what goes into it — the source tree but the projects
the service does not reach (its project and every project it references, transitively, from the .csproj files, are in;
so is anything under src/ that belongs to no project: the Dockerfile copies all of src/, and a Directory.Build.props
there builds into every image), and what the Dockerfile copies besides src/ (backend/global.json, Directory.*.props,
.editorconfig) or builds with (the Dockerfile, .dockerignore) — never with HEAD. A deploy that changes only the api leaves
the gamehost's tag, and so its container and sockets, alone.

  python3 tools/service_tags.py                  API_TAG=…, GAMEHOST_TAG=…, MIGRATOR_TAG=…, WORKER_TAG=…, LOADGEN_TAG=…
                                                 (one per line, to `eval` or export)
  python3 tools/service_tags.py --inputs SERVICE the git pathspecs that make SERVICE's tag, one per line

Python 3 standard library only. Runs in a checkout (git log); a working tree with changes to an input is refused: the
tag would name a commit that is not what gets built.
"""
import argparse
import os
import posixpath
import re
import subprocess
import sys

SERVICES = {
    "api": "Platform.Api",
    "gamehost": "Platform.GameHost",
    "migrator": "Platform.Migrator",
    "worker": "Platform.Worker",
    "admin": "Platform.Admin",
    "loadgen": "Platform.LoadGen",
}
# What the Dockerfile copies into its build stage outside src/, and what decides what it copies.
COMMON = [
    "backend/.dockerignore",
    "backend/.editorconfig",
    "backend/Directory.Build.props",
    "backend/Directory.Packages.props",
    "backend/Dockerfile",
    "backend/global.json",
]
SOURCE_ROOT = "backend/src"
PROJECT_REFERENCE = re.compile(r'<ProjectReference\s+Include="([^"]+)"')
SHA = re.compile(r"^[0-9a-f]{40}$")


class TagError(Exception):
    pass


def project_file(repo, project):
    return os.path.join(repo, *SOURCE_ROOT.split("/"), project, project + ".csproj")


def references(repo, project):
    """The projects a .csproj references directly, by name: each must be a project under backend/src."""
    path = project_file(repo, project)
    try:
        with open(path, encoding="utf-8-sig") as handle:
            text = handle.read()
    except FileNotFoundError:
        raise TagError("no project file %s" % path) from None
    names = []
    for include in PROJECT_REFERENCE.findall(text):
        target = posixpath.normpath(posixpath.join(SOURCE_ROOT, project, include.replace("\\", "/")))
        parent, file_name = posixpath.split(target)
        if posixpath.dirname(parent) != SOURCE_ROOT or file_name != posixpath.basename(parent) + ".csproj":
            raise TagError("%s references %s, which is not a project under %s" % (project, include, SOURCE_ROOT))
        names.append(posixpath.basename(parent))
    return names


def projects(repo):
    """Every project under the source tree: a directory that holds <name>/<name>.csproj."""
    root = os.path.join(repo, *SOURCE_ROOT.split("/"))
    return sorted(name for name in os.listdir(root) if os.path.isfile(os.path.join(root, name, name + ".csproj")))


def inputs(repo, service):
    """Every path whose change must give SERVICE a new image, as git pathspecs: the source tree but the projects SERVICE
    does not reach, then the common files. Listing the projects it reaches instead missed what belongs to none — a file or
    a directory added under src/ beside them, or removed from there — though the Dockerfile copies all of src/: no tag
    moved, rollout.sh built no image, and the change never ran (review P4.6 round 1)."""
    if service not in SERVICES:
        raise TagError("unknown service %r (one of %s)" % (service, ", ".join(SERVICES)))
    seen, queue = set(), [SERVICES[service]]
    while queue:
        project = queue.pop()
        if project in seen:
            continue
        seen.add(project)
        queue.extend(references(repo, project))
    unreached = [project for project in projects(repo) if project not in seen]
    return [SOURCE_ROOT] + [":(exclude)%s/%s" % (SOURCE_ROOT, project) for project in unreached] + COMMON


def git(repo, *arguments):
    result = subprocess.run(["git", "-C", repo, *arguments], capture_output=True, text=True)
    if result.returncode != 0:
        raise TagError("git %s failed: %s" % (" ".join(arguments), result.stderr.strip()))
    return result.stdout


def tag(repo, service):
    paths = inputs(repo, service)
    if git(repo, "status", "--porcelain", "--", *paths).strip():
        raise TagError("uncommitted changes in the inputs of %s: commit first" % service)
    commit = git(repo, "log", "-1", "--format=%H", "--", *paths).strip()
    if not SHA.match(commit):
        raise TagError("no commit touches the inputs of %s" % service)
    return commit


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("--repo", default=".", help="the checkout (default: the current directory)")
    parser.add_argument("--inputs", metavar="SERVICE", help="print the paths that make SERVICE's tag instead")
    arguments = parser.parse_args(argv)
    try:
        if arguments.inputs:
            print("\n".join(inputs(arguments.repo, arguments.inputs)))
        else:
            # All or nothing: a caller that evals a partial list would build with tags left over from elsewhere.
            tags = {service: tag(arguments.repo, service) for service in SERVICES}
            for service, commit in tags.items():
                print("%s_TAG=%s" % (service.upper(), commit))
    except TagError as error:
        print("FAIL: %s" % error, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
