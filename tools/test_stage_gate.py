"""Tests of deploy/scripts/stage-gate.sh: production changes only to a pair — server commit, client release — that passed
staging together (docs/THIET-KE-P4.md §4.10; review P4.6 round 1). The same rule as client_release.ProductionGate. And only
to a commit whose CI passed (review P5.6, C-4), as deploy/scripts/ci-record.py records it — unless production ran the commit
lately, or it is from before CI recorded anything."""
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

from hermetic import argv, needs, reached, refusing, symlink

GATE =pathlib.Path(__file__).resolve().parent.parent / "deploy" / "scripts" / "stage-gate.sh"
COMMIT = "a" * 40
OTHER_COMMIT = "b" * 40
LIVE = "0123456789abcdef"
OTHER = "fedcba9876543210"


@needs("bash")
class StageGateTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.store = os.path.join(self.tmp, "client")
        self.results = os.path.join(self.tmp, "stage-results")
        self.ci = os.path.join(self.tmp, "ci-results")
        self.state = os.path.join(self.tmp, "deploy-state")
        os.makedirs(os.path.join(self.store, "releases", LIVE))
        os.makedirs(os.path.join(self.store, "releases", OTHER))
        os.makedirs(self.results)
        os.makedirs(self.ci)
        symlink(self, "releases/" + LIVE, os.path.join(self.store, "current"))
        # docker as PATH finds it — in CI on the VPS, production's own: reached only through a variable the gate no longer
        # reads (a DOCKER, IMAGE_IDS or APPLIED_MIGRATIONS_CMD misspelt), and then it asked production's containers and
        # database (review P4.6 round 10, C10-3).
        self.path_first = refusing(os.path.join(self.tmp, "path-first"), "docker")
        self.reached = os.path.join(self.tmp, "reached")

    def passed(self, commit, client, name=None, images=None, ci="PASS"):
        """The record deploy/scripts/stage.sh writes for a pair that passed; images: {ref: id} it ran (None: an older record).
        ci: the commit's CI result beside it (ci_result) — PASS unless the test is about CI; None: no CI result at all."""
        tail = "" if images is None else ',"images":{%s}' % ",".join('"%s":"%s"' % kv for kv in images.items())
        pathlib.Path(self.results, name or "%s.%s.json" % (commit, client)).write_text(
            '{"commit":"%s","client":"%s","passedAt":"2026-10-08T00:00:00Z","suites":["boot-to-login"]%s}\n' % (commit, client, tail), newline="\n")
        if ci is not None:
            self.ci_result(commit, ci)

    def ci_result(self, commit, verdict, name=None):
        """The record deploy/scripts/ci-record.py writes for a commit's CI run: its first bytes are what the gate reads."""
        pathlib.Path(self.ci, name or "%s.json" % commit).write_text(
            '{"commit":"%s","ci":"%s","finishedAt":"2026-10-09T00:00:00Z","python":{"status":0,"ran":215,"failed":0,"skipped":3},'
            '"caddy":{"status":0},"backend":{"status":0,"total":1105,"failed":0,"succeeded":1104,"skipped":1}}\n' % (commit, verdict), newline="\n")

    def production_ran(self, *commits):
        """Production's history (deploy/scripts/production-record.sh): the last commits it ran, one a line."""
        os.makedirs(self.state, exist_ok=True)
        pathlib.Path(self.state, "production.history").write_text("".join(commit + "\n" for commit in commits), newline="\n")

    def local_images(self, images):
        """The images the VPS holds, by name: the gate reads them instead of docker's (IMAGE_IDS)."""
        path = os.path.join(self.tmp, "images.txt")
        pathlib.Path(path).write_text("".join("%s %s\n" % kv for kv in images.items()), newline="\n")
        return path

    def gate(self, *arguments, applied=None, images=None, docker=None):
        """applied: the shell command that prints the migrations production's database has applied (one per line);
        images: the local images file (local_images); docker: a stand-in for docker (docker_with)."""
        # Hermetic: on the VPS, the default ~/deploy-state is production's own (review P4.6 round 6).
        environment = dict(os.environ, CLIENT_STORE=self.store, STAGE_RESULTS=self.results, CI_RESULTS=self.ci,
                           DEPLOY_STATE=self.state, HOME=os.path.join(self.tmp, "home"),
                           PATH=self.path_first + os.pathsep + os.environ["PATH"], REACHED=self.reached)
        if applied is not None:
            environment["APPLIED_MIGRATIONS_CMD"] = applied
        if images is not None:
            environment["IMAGE_IDS"] = images
        if docker is not None:
            environment["DOCKER"] = docker
        result = subprocess.run(argv("bash", str(GATE), *arguments), capture_output=True, text=True, env=environment)
        self.assertEqual("", reached(self.reached), result.stderr)
        return result

    def test_a_commit_staged_with_the_live_client_passes(self):
        self.passed(COMMIT, LIVE)
        result = self.gate(COMMIT)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("staging PASS on record", result.stdout)

    # --- The owner's lab policy (2026-10-11): a deploy without staging, CI still asked ---------------------------
    def lab(self, *arguments):
        old = os.environ.get("GATE_WITHOUT_STAGING")
        os.environ["GATE_WITHOUT_STAGING"] = "1"
        try:
            return self.gate(*arguments)
        finally:
            if old is None:
                del os.environ["GATE_WITHOUT_STAGING"]
            else:
                os.environ["GATE_WITHOUT_STAGING"] = old

    def test_under_the_lab_policy_a_deploy_that_passed_ci_goes_without_staging(self):
        self.ci_result(COMMIT, "PASS")
        result = self.lab(COMMIT)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("staging NOT asked: the owner's lab policy", result.stdout)
        self.assertIn('CI PASS on record: {"commit":"%s","ci":"PASS",' % COMMIT, result.stdout)
        # Without the policy the same commit is refused, as before.
        self.assertEqual(1, self.gate(COMMIT).returncode)

    def test_under_the_lab_policy_ci_is_still_asked(self):
        self.ci_result(COMMIT, "FAIL")
        result = self.lab(COMMIT)
        self.assertEqual(1, result.returncode)
        self.assertIn("did not pass CI (its last CI run did not pass)", result.stderr)

    def test_the_lab_policy_never_lets_a_rollback_go_without_staging(self):
        self.ci_result(COMMIT, "PASS")
        result = self.lab(COMMIT, "--knows", "20261011120000_CardTables")
        self.assertEqual(1, result.returncode)
        self.assertIn("never passed staging", result.stderr)

    # --- The owner's lab policy for small changes (2026-10-13): a deploy without CI too, said out loud ---------------
    def lab_without_ci(self, *arguments, staging=True):
        names = ["GATE_WITHOUT_CI"] + (["GATE_WITHOUT_STAGING"] if staging else [])
        old = {name: os.environ.get(name) for name in names}
        for name in names:
            os.environ[name] = "1"
        try:
            return self.gate(*arguments)
        finally:
            for name, value in old.items():
                if value is None:
                    del os.environ[name]
                else:
                    os.environ[name] = value

    def test_under_the_small_change_policy_a_deploy_goes_without_ci_and_says_so(self):
        result = self.lab_without_ci(COMMIT)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("staging NOT asked: the owner's lab policy", result.stdout)
        self.assertIn("CI NOT asked: the owner's lab policy for small changes", result.stdout)

    def test_a_ci_pass_on_record_is_still_told_under_the_small_change_policy(self):
        self.ci_result(COMMIT, "PASS")
        result = self.lab_without_ci(COMMIT)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn('CI PASS on record: {"commit":"%s","ci":"PASS",' % COMMIT, result.stdout)

    def test_without_ci_alone_asks_ci_and_never_lets_a_rollback_go(self):
        # Not under the lab policy: CI is asked as ever (and staging).
        self.passed(COMMIT, LIVE, ci=None)
        alone = self.lab_without_ci(COMMIT, staging=False)
        self.assertEqual(1, alone.returncode)
        self.assertIn("did not pass CI (it has no CI result)", alone.stderr)
        # A rollback: neither staging nor CI is let go.
        rollback = self.lab_without_ci(COMMIT, "--knows", "20261011120000_CardTables")
        self.assertEqual(1, rollback.returncode)
        self.assertIn("did not pass CI", rollback.stderr)

    # --- CI: the commit's own result, saying PASS (review P5.6, C-4) ---------------------------------------------
    def test_a_commit_ci_passed_on_has_its_ci_record_told_beside_the_staging_one(self):
        self.passed(COMMIT, LIVE)
        result = self.gate(COMMIT)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn('CI PASS on record: {"commit":"%s","ci":"PASS",' % COMMIT, result.stdout)

    def test_a_commit_ci_never_ran_on_is_refused_though_it_passed_staging(self):
        # What went through before: stage plays two clean rounds a codec; recovery or a race test may be red, or never run.
        self.passed(COMMIT, LIVE, ci=None)
        result = self.gate(COMMIT)
        self.assertEqual(1, result.returncode)
        self.assertIn("did not pass CI (it has no CI result)", result.stderr)
        self.assertIn("tools/vps.sh test", result.stderr)
        self.assertEqual("", result.stdout)

    def test_a_commit_whose_ci_failed_is_refused(self):
        self.passed(COMMIT, LIVE, ci="FAIL")
        result = self.gate(COMMIT)
        self.assertEqual(1, result.returncode)
        self.assertIn("did not pass CI (its last CI run did not pass)", result.stderr)

    def test_a_ci_record_that_names_another_commit_or_is_torn_proves_nothing(self):
        # Another commit's PASS under this one's name; then a record cut short of its verdict.
        self.passed(COMMIT, LIVE, ci=None)
        self.ci_result(OTHER_COMMIT, "PASS", name="%s.json" % COMMIT)
        self.assertEqual(1, self.gate(COMMIT).returncode)
        pathlib.Path(self.ci, "%s.json" % COMMIT).write_text('{"commit":"%s","ci":"PA' % COMMIT, newline="\n")
        self.assertEqual(1, self.gate(COMMIT).returncode)
        # A PASS somewhere else in the record is not the record's verdict.
        pathlib.Path(self.ci, "%s.json" % COMMIT).write_text('{"commit":"%s","ci":"FAIL","why":["\\"ci\\":\\"PASS\\","]}\n' % COMMIT, newline="\n")
        self.assertEqual(1, self.gate(COMMIT).returncode)

    def test_ci_is_asked_of_another_commit_s_deploy_whatever_passed_for_this_one(self):
        self.passed(COMMIT, LIVE)
        self.passed(OTHER_COMMIT, LIVE, ci=None)
        self.assertEqual(0, self.gate(COMMIT).returncode)
        self.assertEqual(1, self.gate(OTHER_COMMIT).returncode)

    def test_a_commit_production_ran_lately_is_not_asked_for_ci_again(self):
        # The rollback an incident reaches for: it passed the gate of its day, and its CI record may have gone since —
        # pruned, taken away by a later run that failed, or never written (a commit from before CI recorded anything).
        self.passed(COMMIT, LIVE, ci=None)
        self.production_ran(OTHER_COMMIT, COMMIT)
        result = self.gate(COMMIT)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("CI not asked again: production ran %s" % COMMIT, result.stdout)
        # Only the commit named, whole: another one's place in the history, or a longer line, is no pass.
        self.production_ran(OTHER_COMMIT, COMMIT + "0")
        self.assertEqual(1, self.gate(COMMIT).returncode)

    def test_a_failed_ci_run_does_not_stop_the_rollback_to_a_commit_production_ran(self):
        self.passed(COMMIT, LIVE, ci="FAIL")
        self.production_ran(COMMIT)
        self.assertEqual(0, self.gate(COMMIT, "--knows", "20261001000000_A", applied="true").returncode)

    def test_a_rollback_is_asked_for_ci_like_a_deploy(self):
        # `rollback <the commit not yet deployed>` is no way around CI.
        self.passed(COMMIT, LIVE, ci=None)
        result = self.gate(COMMIT, "--knows", "20261001000000_A", applied="true")
        self.assertEqual(1, result.returncode)
        self.assertIn("did not pass CI", result.stderr)

    def test_a_commit_from_before_ci_recorded_its_results_is_not_asked_for_one_when_the_tool_says_so(self):
        # tools/vps.sh rollback says so for a commit whose tree has no deploy/scripts/ci-record.py: it cannot have a record.
        self.passed(COMMIT, LIVE, ci=None)
        result = self.gate(COMMIT, "--before-ci-records", "--knows", "20261001000000_A", applied="true")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("CI not asked: %s is from before CI recorded its results" % COMMIT, result.stdout)
        self.assertEqual(0, self.gate(COMMIT, LIVE, "--before-ci-records").returncode)
        # The flag waives CI and nothing else: the pair still has to have passed staging, the schema to be known.
        self.assertEqual(1, self.gate(COMMIT, OTHER, "--before-ci-records").returncode)
        refused = self.gate(COMMIT, "--before-ci-records", "--knows", "20261001000000_A", applied="printf '20261002000000_B\\n'")
        self.assertEqual(1, refused.returncode)
        self.assertIn("20261002000000_B", refused.stderr)
        # After --knows it is a migration's name, not the flag.
        self.assertEqual(1, self.gate(COMMIT, "--knows", "--before-ci-records", applied="true").returncode)

    def test_the_pair_is_refused_before_ci_is_looked_at(self):
        self.ci_result(COMMIT, "PASS")
        result = self.gate(COMMIT)
        self.assertEqual(1, result.returncode)
        self.assertIn("never passed staging", result.stderr)

    def test_a_record_production_kept_a_copy_of_passes_once_staging_pruned_its_own(self):
        # Review P4.6 round 5 (C5-2): an older commit's stage.sh keeps its newest records only, by count.
        state = os.path.join(self.tmp, "deploy-state")
        self.passed(COMMIT, LIVE)
        os.makedirs(os.path.join(state, "records"))
        os.replace(os.path.join(self.results, "%s.%s.json" % (COMMIT, LIVE)), os.path.join(state, "records", "%s.%s.json" % (COMMIT, LIVE)))
        result = self.gate(COMMIT)
        self.assertEqual(0, result.returncode, result.stderr)

    def test_a_commit_staged_with_another_client_than_the_live_one_is_refused(self):
        self.passed(COMMIT, OTHER)
        result = self.gate(COMMIT)
        self.assertEqual(1, result.returncode)
        self.assertIn("never passed staging with client release %s" % LIVE, result.stderr)

    def test_the_client_named_is_the_one_checked(self):
        self.passed(COMMIT, OTHER)
        self.assertEqual(0, self.gate(COMMIT, OTHER).returncode)
        self.assertEqual(1, self.gate(COMMIT, LIVE).returncode)

    def test_a_commit_never_staged_is_refused(self):
        self.passed(OTHER_COMMIT, LIVE)
        self.assertEqual(1, self.gate(COMMIT).returncode)

    def test_a_record_of_before_p46_counts_for_the_client_it_names_and_no_other(self):
        self.passed(COMMIT, LIVE, name="%s.json" % COMMIT)
        self.assertEqual(0, self.gate(COMMIT).returncode)
        self.assertEqual(1, self.gate(COMMIT, OTHER).returncode)

    def test_a_record_that_names_another_pair_proves_nothing(self):
        # OTHER's record under LIVE's name, and another commit's under this commit's.
        self.passed(COMMIT, OTHER, name="%s.%s.json" % (COMMIT, LIVE))
        self.passed(OTHER_COMMIT, LIVE, name="%s.json" % COMMIT)
        self.assertEqual(1, self.gate(COMMIT).returncode)

    def test_the_live_client_is_read_through_the_current_link(self):
        self.passed(COMMIT, OTHER)
        os.remove(os.path.join(self.store, "current"))
        symlink(self, "releases/" + OTHER, os.path.join(self.store, "current"))
        self.assertEqual(0, self.gate(COMMIT).returncode)

    # --- the very images the pair passed with (review P4.6 round 2) -----------------------------------------------
    API = "platform/api:" + "1" * 40
    CADDY = "caddy:2"

    def test_a_pair_whose_images_are_those_it_passed_with_passes(self):
        tested = {self.API: "sha256:" + "a" * 64, self.CADDY: "sha256:" + "c" * 64}
        self.passed(COMMIT, LIVE, images=tested)
        result = self.gate(COMMIT, images=self.local_images(tested))
        self.assertEqual(0, result.returncode, result.stderr)

    def test_a_pair_whose_image_was_rebuilt_or_pruned_since_is_refused(self):
        # Pruned, then built again from base images that moved: the same tag, not what staging tested.
        self.passed(COMMIT, LIVE, images={self.API: "sha256:" + "a" * 64, self.CADDY: "sha256:" + "c" * 64})
        result = self.gate(COMMIT, images=self.local_images({self.API: "sha256:" + "b" * 64, self.CADDY: "sha256:" + "c" * 64}))
        self.assertEqual(1, result.returncode)
        self.assertIn(self.API, result.stderr)
        self.assertNotIn(self.CADDY, result.stderr)
        result = self.gate(COMMIT, images=self.local_images({self.CADDY: "sha256:" + "c" * 64}))
        self.assertEqual(1, result.returncode)
        self.assertIn("gone or were rebuilt", result.stderr)

    def test_an_older_record_without_images_is_taken_as_before(self):
        self.passed(COMMIT, LIVE)
        self.assertEqual(0, self.gate(COMMIT, images=self.local_images({})).returncode)

    # --- a rollback: the database may be ahead of the commit (review P4.6 round 2) -------------------------------
    def test_a_rollback_to_a_commit_that_knows_every_migration_applied_passes(self):
        self.passed(COMMIT, LIVE)
        result = self.gate(COMMIT, "--knows", "20261001000000_A", "20261002000000_B", "20261003000000_C",
                           applied="printf '20261001000000_A\\n20261002000000_B\\n'")
        self.assertEqual(0, result.returncode, result.stderr)

    def test_a_rollback_to_a_commit_that_does_not_know_a_migration_applied_is_refused(self):
        # It passed staging on a fresh database, its own schema; the migrator never goes back.
        self.passed(COMMIT, LIVE)
        result = self.gate(COMMIT, "--knows", "20261001000000_A", applied="printf '20261001000000_A\\n20261002000000_B\\n'")
        self.assertEqual(1, result.returncode)
        self.assertIn("20261002000000_B", result.stderr)
        # An id is matched whole: one migration's name inside another's is no match.
        result = self.gate(COMMIT, "--knows", "20261001000000_LoginLimit", applied="printf '20261001000000_Login\\n'")
        self.assertEqual(1, result.returncode)

    def test_a_rollback_whose_database_cannot_be_read_is_refused(self):
        self.passed(COMMIT, LIVE)
        result = self.gate(COMMIT, "--knows", "20261001000000_A", applied="exit 3")
        self.assertEqual(1, result.returncode)
        self.assertIn("cannot read the migrations", result.stderr)

    def docker_with(self, container, volume, migrations=(), down=False):
        """docker as the gate asks it: production's database container and volume there or not (other ones beside them),
        its applied migrations; down: a daemon that cannot be asked."""
        stub = os.path.join(self.tmp, "docker")
        pathlib.Path(stub).write_text(
            '#!/usr/bin/env bash\n'
            '[ %d = 1 ] && { echo "Cannot connect to the Docker daemon" >&2; exit 1; }\n'
            'case "$1 $2" in\n'
            '  "ps -a") echo platform-api-1; %s ;;\n'
            '  "volume ls") echo platform_caddydata; %s ;;\n'
            '  "exec platform-postgres-1") printf "%%s\\n" %s ;;\n'
            '  *) exit 1 ;;\n'
            'esac\n'
            % (1 if down else 0, "echo platform-postgres-1" if container else "true", "echo platform_pgdata" if volume else "true",
               " ".join(migrations)), newline="\n")
        os.chmod(stub, 0o755)
        return stub

    def test_a_rollback_reads_the_migrations_from_production_s_database_container(self):
        self.passed(COMMIT, LIVE)
        docker = self.docker_with(container=True, volume=True, migrations=("20261001000000_A", "20261002000000_B"))
        result = self.gate(COMMIT, "--knows", "20261001000000_A", docker=docker)
        self.assertEqual(1, result.returncode)
        self.assertIn("20261002000000_B", result.stderr)
        self.assertEqual(0, self.gate(COMMIT, "--knows", "20261001000000_A", "20261002000000_B", docker=docker).returncode)

    def test_a_rollback_on_a_new_vps_passes_with_neither_database_container_nor_volume(self):
        self.passed(COMMIT, LIVE)
        self.assertEqual(0, self.gate(COMMIT, "--knows", "20261001000000_A", docker=self.docker_with(container=False, volume=False)).returncode)

    def test_a_rollback_is_refused_when_the_database_volume_is_there_without_its_container(self):
        # Review P4.6 round 3: removed by hand, or a recreate that failed half-way — a database that may be ahead of the
        # target, which nothing can read, passed as a new VPS.
        self.passed(COMMIT, LIVE)
        result = self.gate(COMMIT, "--knows", "20261001000000_A", docker=self.docker_with(container=False, volume=True))
        self.assertEqual(1, result.returncode)
        self.assertIn("cannot read the migrations", result.stderr)

    def test_a_rollback_is_refused_when_docker_cannot_be_asked(self):
        # Review P4.6 round 4: an inspect that failed read as "no container, no volume" — a new VPS — and the rollback passed.
        self.passed(COMMIT, LIVE)
        result = self.gate(COMMIT, "--knows", "20261001000000_A", docker=self.docker_with(container=True, volume=True, down=True))
        self.assertEqual(1, result.returncode)
        self.assertIn("cannot be asked", result.stderr)

    def test_a_deploy_does_not_ask_the_database(self):
        self.passed(COMMIT, LIVE)
        self.assertEqual(0, self.gate(COMMIT, applied="exit 3").returncode)

    def test_the_pair_is_checked_before_the_schema_and_a_client_may_be_named_beside_it(self):
        self.passed(COMMIT, OTHER)
        self.assertEqual(1, self.gate(COMMIT, "--knows", "20261001000000_A", applied="true").returncode)
        self.assertEqual(0, self.gate(COMMIT, OTHER, "--knows", "20261001000000_A", applied="true").returncode)

    def test_arguments_that_are_no_commit_or_release_are_refused(self):
        self.passed(COMMIT, LIVE)
        self.assertEqual(2, self.gate("HEAD").returncode)
        self.assertEqual(2, self.gate(COMMIT, "../" + LIVE).returncode)
        self.assertEqual(2, self.gate(COMMIT, LIVE, "extra").returncode)
        os.remove(os.path.join(self.store, "current"))
        self.assertEqual(2, self.gate(COMMIT).returncode)


if __name__ == "__main__":
    unittest.main()
