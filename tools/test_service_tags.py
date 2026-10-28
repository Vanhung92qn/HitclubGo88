"""Tests of tools/service_tags.py: each service's image tag follows its own inputs, and only them (docs/THIET-KE-P4.md
§4.7.3, risk R7: a deploy that changes only the api must leave the gamehost and its sockets alone)."""
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import service_tags as st  # noqa: E402

REPOSITORY = pathlib.Path(__file__).resolve().parent.parent


def project(*references):
    items = "".join('    <ProjectReference Include="..\\%s\\%s.csproj" />\n' % (name, name) for name in references)
    return '<Project Sdk="Microsoft.NET.Sdk">\n  <ItemGroup>\n%s  </ItemGroup>\n</Project>\n' % items


class TagTests(unittest.TestCase):
    """A repository laid out like this one, its history made commit by commit."""

    def setUp(self):
        self.repo = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.repo, ignore_errors=True)
        self.git("init", "-q")
        self.git("config", "user.email", "tests@localhost")
        self.git("config", "user.name", "tests")
        self.git("config", "core.autocrlf", "false")
        self.write({
            "backend/.dockerignore": "**/bin/",
            "backend/.editorconfig": "root = true",
            "backend/Directory.Build.props": "<Project />",
            "backend/Directory.Packages.props": "<Project />",
            "backend/Dockerfile": "FROM scratch",
            "backend/global.json": "{}",
            "backend/src/Platform.Core/Platform.Core.csproj": project(),
            "backend/src/Platform.Core/Money.cs": "class Money {}",
            "backend/src/Platform.Protocol/Platform.Protocol.csproj": project(),
            "backend/src/Platform.Infrastructure/Platform.Infrastructure.csproj": project("Platform.Core"),
            "backend/src/Platform.Api/Platform.Api.csproj": project("Platform.Infrastructure"),
            "backend/src/Platform.Admin/Platform.Admin.csproj": project("Platform.Infrastructure"),
            "backend/src/Platform.GameHost/Platform.GameHost.csproj": project("Platform.Infrastructure", "Platform.Protocol"),
            "backend/src/Platform.Worker/Platform.Worker.csproj": project("Platform.Infrastructure"),
            "backend/src/Platform.Migrator/Platform.Migrator.csproj": project("Platform.Infrastructure"),
            "backend/src/Platform.LoadGen/Platform.LoadGen.csproj": project("Platform.Protocol"),
            "docs/NOTES.md": "notes",
        })
        self.base = self.commit("base")

    def git(self, *arguments):
        return subprocess.run(["git", "-C", self.repo, *arguments], check=True, capture_output=True, text=True).stdout

    def write(self, files):
        for path, text in files.items():
            target = os.path.join(self.repo, *path.split("/"))
            os.makedirs(os.path.dirname(target), exist_ok=True)
            with open(target, "w", encoding="utf-8", newline="\n") as handle:
                handle.write(text)

    def commit(self, message):
        self.git("add", "-A")
        self.git("commit", "-q", "-m", message)
        return self.git("rev-parse", "HEAD").strip()

    def tags(self):
        return {service: st.tag(self.repo, service) for service in st.SERVICES}

    def test_a_change_to_the_api_alone_moves_the_api_tag_alone(self):
        self.write({"backend/src/Platform.Api/Program.cs": "// a new endpoint"})
        changed = self.commit("api")

        self.assertEqual({"api": changed, "admin": self.base, "gamehost": self.base, "migrator": self.base, "worker": self.base, "loadgen": self.base},
                         self.tags())

    def test_a_project_reached_through_another_moves_every_service_that_reaches_it(self):
        # Core is reached through Infrastructure only: transitively.
        self.write({"backend/src/Platform.Core/Money.cs": "class Money { long amount; }"})
        changed = self.commit("core")

        self.assertEqual({"api": changed, "admin": changed, "gamehost": changed, "migrator": changed, "worker": changed, "loadgen": self.base},
                         self.tags())

    def test_each_common_build_file_moves_every_tag(self):
        for path in st.COMMON:
            with self.subTest(path=path):
                self.write({path: "changed " + path})
                changed = self.commit(path)
                self.assertEqual({service: changed for service in st.SERVICES}, self.tags())

    def test_a_change_outside_every_input_moves_no_tag(self):
        self.write({"docs/NOTES.md": "more notes", "e2e/login-flow.mjs": "// a new step", "deploy/compose.yml": "services: {}"})
        self.commit("not an input")

        self.assertEqual({service: self.base for service in st.SERVICES}, self.tags())

    def test_a_reference_added_later_counts_from_then_on(self):
        self.write({"backend/src/Platform.LoadGen/Platform.LoadGen.csproj": project("Platform.Protocol", "Platform.Infrastructure")})
        referenced = self.commit("loadgen references infrastructure")
        self.assertEqual(referenced, st.tag(self.repo, "loadgen"))

        self.write({"backend/src/Platform.Infrastructure/Bus.cs": "class Bus {}"})
        changed = self.commit("infrastructure")
        self.assertEqual(changed, st.tag(self.repo, "loadgen"))

    def test_uncommitted_changes_to_an_input_are_refused(self):
        self.write({"backend/src/Platform.Infrastructure/Bus.cs": "class Bus {}"})

        with self.assertRaisesRegex(st.TagError, "uncommitted"):
            st.tag(self.repo, "gamehost")
        # Not an input of the loadgen.
        self.assertEqual(self.base, st.tag(self.repo, "loadgen"))

    def test_a_file_under_the_source_tree_outside_every_project_moves_every_tag(self):
        # The Dockerfile copies all of src/: a Directory.Build.props there builds into every image (review P4.6 round 1).
        self.write({"backend/src/Directory.Build.props": "<Project />"})
        added = self.commit("props for every project")
        self.assertEqual({service: added for service in st.SERVICES}, self.tags())

        os.remove(os.path.join(self.repo, "backend", "src", "Directory.Build.props"))
        removed = self.commit("props gone")
        self.assertEqual({service: removed for service in st.SERVICES}, self.tags())

    def test_a_directory_beside_the_projects_moves_every_tag(self):
        self.write({"backend/src/Shared/Clock.cs": "class Clock {}"})
        changed = self.commit("shared sources")
        self.assertEqual({service: changed for service in st.SERVICES}, self.tags())

    def test_a_project_no_service_reaches_moves_no_tag(self):
        self.write({"backend/src/Platform.Tools/Platform.Tools.csproj": project("Platform.Core"),
                    "backend/src/Platform.Tools/Tool.cs": "class Tool {}"})
        self.commit("a project of its own")
        self.assertEqual({service: self.base for service in st.SERVICES}, self.tags())

    def test_uncommitted_files_beside_the_projects_are_refused(self):
        self.write({"backend/src/Directory.Build.props": "<Project />"})
        with self.assertRaisesRegex(st.TagError, "uncommitted"):
            st.tag(self.repo, "loadgen")

    def test_a_reference_outside_the_source_tree_is_refused(self):
        self.write({"backend/src/Platform.Api/Platform.Api.csproj":
                    '<Project><ItemGroup><ProjectReference Include="..\\..\\..\\elsewhere\\Other.csproj" /></ItemGroup></Project>'})
        self.commit("odd reference")

        with self.assertRaisesRegex(st.TagError, "not a project under"):
            st.tag(self.repo, "api")


class RealRepositoryTests(unittest.TestCase):
    def test_the_gamehost_is_built_from_the_source_tree_but_the_projects_it_does_not_reach_and_the_common_files(self):
        # Games.TienLen was out of every image while no host served the game. Since step P6.5a the game host references
        # it (the game class behind the card tables): the rules are in its image, and a change of them moves its tag.
        # Games.Baccarat is out the same way until its table plugs into the host (docs/THIET-KE-BACCARAT.md §7, step E).
        self.assertEqual(
            ["backend/src", ":(exclude)backend/src/Games.Baccarat", ":(exclude)backend/src/Platform.Admin",
             ":(exclude)backend/src/Platform.Api", ":(exclude)backend/src/Platform.LoadGen", ":(exclude)backend/src/Platform.Migrator",
             ":(exclude)backend/src/Platform.Worker"] + st.COMMON,
            st.inputs(str(REPOSITORY), "gamehost"))
        # No other host reaches them: the api, the worker and the migrator are built without the game's rules.
        for service in ("api", "worker", "migrator"):
            self.assertIn(":(exclude)backend/src/Games.TienLen", st.inputs(str(REPOSITORY), service))
        # The load generator does since P6.8: its seated players play by them (TienLenLoad).
        self.assertNotIn(":(exclude)backend/src/Games.TienLen", st.inputs(str(REPOSITORY), "loadgen"))

    def test_every_service_and_input_exists(self):
        for service in st.SERVICES:
            for path in st.inputs(str(REPOSITORY), service):
                with self.subTest(service=service, path=path):
                    self.assertTrue((REPOSITORY / path.replace(":(exclude)", "")).exists())

    def test_the_dockerfile_restores_every_project_a_host_it_publishes_without_restore_reaches(self):
        # The build stage copies the project files one by one, restores, then copies src/ and publishes with --no-restore
        # (a layer that survives a change of code). A project a host starts to reference and the list does not name is
        # compiled without ever having been restored: NETSDK1004, no image, no rollout. Neither the solution's build nor
        # the tests see it - only the image's build does; staging stopped on it the day the game host first referenced
        # Games.TienLen (2026-10-10).
        lines = (REPOSITORY / "backend" / "Dockerfile").read_text(encoding="utf-8").splitlines()
        whole_tree = lines.index("COPY src/ src/")
        copied = set()
        for line in lines[:whole_tree]:
            words = line.split()
            if len(words) == 3 and words[0] == "COPY" and words[1].startswith("src/") and words[1].endswith(".csproj"):
                project = words[1].split("/")[1]
                self.assertEqual(["COPY", "src/%s/%s.csproj" % (project, project), "src/%s/" % project], words)
                copied.add(project)
        text = "\n".join(lines)
        published = [name for name in st.SERVICES.values()
                     if "dotnet publish src/%s/%s.csproj -c Release --no-restore" % (name, name) in text]
        self.assertEqual(["Platform.Admin", "Platform.Api", "Platform.GameHost", "Platform.Migrator", "Platform.Worker"], sorted(published))
        for host in published:
            self.assertIn("dotnet restore src/%s/%s.csproj" % (host, host), "\n".join(lines[:whole_tree]))
            reached, queue = set(), [host]
            while queue:
                project = queue.pop()
                if project not in reached:
                    reached.add(project)
                    queue.extend(st.references(str(REPOSITORY), project))
            with self.subTest(host=host):
                self.assertEqual([], sorted(reached - copied))
        self.assertEqual([], sorted(copied - set(st.projects(str(REPOSITORY)))))


if __name__ == "__main__":
    unittest.main()
