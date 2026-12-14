"""Tests of tools/frompack_rename.py (C3 of the gen-B clients, docs/cong/hitclub/VA-CLIENT.md): the decompiled assets in
`_frompack` folders get their original names back, each file with its .meta, and the uuids every reference goes by stay as
they were. Proven on a small client repository made here: what the plan names, that a dry run changes nothing, and that the
check after the move goes red on each way a rename can go wrong (a .meta uuid changed, a file's content changed, two names
in one folder that differ only in case, an editor's unstaged rewrite of a .meta)."""
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

TOOL = os.path.join(os.path.dirname(os.path.abspath(__file__)), "frompack_rename.py")

U_ICOLINE = "e2d28446-dd73-45ba-9c1f-1c3811a4fb75"
U_CLIP = "aef63429-5105-4302-9b58-c871f89cbf18"
U_CHAT_1 = "1035339f-d056-43e3-8935-29a387d9a7bd"
U_CHAT_2 = "2035339f-d056-43e3-8935-29a387d9a7bd"
U_EMPTY = "3a0e3f41-0000-4000-8000-000000000001"
U_ATLAS = "4b0e3f41-0000-4000-8000-000000000002"
U_FRAME = "4b0e3f41-0000-4000-8000-0000000000f1"
U_REAL = "ffffffff-0000-4000-8000-000000000003"


def git(repo, *arguments):
    return subprocess.run(["git", "-C", repo, *arguments], check=True, capture_output=True, text=True).stdout


def meta(uuid, sub=None):
    body = {"ver": "1.0.0", "uuid": uuid, "subMetas": {}}
    if sub:
        body["subMetas"] = {"frame": {"ver": "1.0.4", "uuid": sub}}
    return json.dumps(body, indent=2)


@unittest.skipUnless(shutil.which("git"), "git")
class FrompackRenameTests(unittest.TestCase):

    def setUp(self):
        self.repo = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.repo, ignore_errors=True)
        git(self.repo, "init", "-q")
        git(self.repo, "config", "user.email", "tests@localhost")
        git(self.repo, "config", "user.name", "tests")
        git(self.repo, "config", "core.autocrlf", "false")
        self.write({
            "assets/_frompack.meta": meta("00000000-0000-4000-8000-0000000000aa"),
            # renamed in place
            "assets/_frompack/Icoline_e2d28446.prefab": '[{"__type__": "cc.Prefab", "_name": "Icoline"}]',
            "assets/_frompack/Icoline_e2d28446.prefab.meta": meta(U_ICOLINE),
            # a clip: its name comes from its own _name
            "assets/_frompack/aef63429_aef63429.anim": '{"__type__": "cc.AnimationClip", "_name": "animLoading"}',
            "assets/_frompack/aef63429_aef63429.anim.meta": meta(U_CLIP),
            # two of one name: each into its own <uuid8>/ folder
            "assets/_frompack/ChatItem_1035339f.prefab": '[{"_name": "ChatItem"}]',
            "assets/_frompack/ChatItem_1035339f.prefab.meta": meta(U_CHAT_1),
            "assets/_frompack/ChatItem_2035339f.prefab": '[{"_name": "ChatItem", "x": 2}]',
            "assets/_frompack/ChatItem_2035339f.prefab.meta": meta(U_CHAT_2),
            # clashes, in another case, with a name already in the folder
            "assets/_frompack/Empty.prefab": "[]",
            "assets/_frompack/Empty.prefab.meta": meta("00000000-0000-4000-8000-0000000000bb"),
            "assets/_frompack/empty_3a0e3f41.prefab": '[{"_name": "empty"}]',
            "assets/_frompack/empty_3a0e3f41.prefab.meta": meta(U_EMPTY),
            # a .meta with a sub-asset uuid
            "assets/_frompack/atlas_4b0e3f41.plist": "<plist/>",
            "assets/_frompack/atlas_4b0e3f41.plist.meta": meta(U_ATLAS, U_FRAME),
            # a real name that ends like a suffix but is not its own uuid: left as it is
            "assets/_frompack/Tile_12345678.prefab": "[]",
            "assets/_frompack/Tile_12345678.prefab.meta": meta(U_REAL),
            "assets/Lobby.fire": '[{"__uuid__": "%s"}]' % U_ICOLINE,
            "assets/Lobby.fire.meta": meta("00000000-0000-4000-8000-0000000000cc"),
        })
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "decompiled")
        self.base = git(self.repo, "rev-parse", "HEAD").strip()
        plans = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, plans, ignore_errors=True)
        self.plan = os.path.join(plans, "plan.json")

    def write(self, files):
        for path, text in files.items():
            full = os.path.join(self.repo, path)
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, "w", encoding="utf-8", newline="\n") as handle:
                handle.write(text)

    def run_tool(self, *arguments):
        result = subprocess.run([sys.executable, "-B", TOOL, *arguments], capture_output=True, text=True)
        return result.returncode, result.stdout + result.stderr

    def planned(self):
        code, out = self.run_tool("plan", self.repo, self.plan)
        self.assertEqual(code, 0, out)
        with open(self.plan, encoding="utf-8") as handle:
            return json.load(handle)

    def applied(self):
        self.planned()
        code, out = self.run_tool("apply", self.repo, self.plan)
        self.assertEqual(code, 0, out)
        return out

    def test_plan_names_each_file_and_sends_clashes_to_a_uuid_folder(self):
        the_plan = self.planned()
        moves = {it["from"]: it["to"] for it in the_plan["items"]}
        self.assertEqual(moves, {
            "assets/_frompack/Icoline_e2d28446.prefab": "assets/_frompack/Icoline.prefab",
            "assets/_frompack/aef63429_aef63429.anim": "assets/_frompack/animLoading.anim",
            "assets/_frompack/ChatItem_1035339f.prefab": "assets/_frompack/1035339f/ChatItem.prefab",
            "assets/_frompack/ChatItem_2035339f.prefab": "assets/_frompack/2035339f/ChatItem.prefab",
            "assets/_frompack/empty_3a0e3f41.prefab": "assets/_frompack/3a0e3f41/empty.prefab",
            "assets/_frompack/atlas_4b0e3f41.plist": "assets/_frompack/atlas.plist",
        })
        self.assertEqual(the_plan["summary"]["clashGroups"], 2)
        self.assertEqual(the_plan["summary"]["leftAsTheyAre"], 1)
        self.assertEqual(the_plan["head"], self.base)
        self.assertEqual(git(self.repo, "status", "--porcelain"), "")

    def test_dry_run_counts_and_changes_nothing(self):
        self.planned()
        code, out = self.run_tool("apply", self.repo, self.plan, "--dry-run")
        self.assertEqual(code, 0, out)
        self.assertIn("would move 6 files", out)
        self.assertIn("would make 3 folders", out)
        self.assertEqual(git(self.repo, "status", "--porcelain"), "")

    def test_apply_moves_and_its_own_check_passes_and_holds_after_the_commit(self):
        out = self.applied()
        self.assertIn("moved 6 files", out)
        self.assertIn("12 renames at 100 %, 3 new folder .meta", out)  # six files and their six .meta
        meta_path = os.path.join(self.repo, "assets/_frompack/1035339f/ChatItem.prefab.meta")
        with open(meta_path, encoding="utf-8") as handle:
            self.assertEqual(json.load(handle)["uuid"], U_CHAT_1)
        git(self.repo, "commit", "-q", "-m", "renamed")
        code, out = self.run_tool("check", self.repo, self.base)
        self.assertEqual(code, 0, out)
        code, out = self.run_tool("apply", self.repo, self.plan, "--dry-run")
        self.assertIn("would move 0 files (+ their .meta), 6 already moved", out)

    def test_check_is_red_when_a_moved_meta_has_another_uuid(self):
        self.applied()
        self.write({"assets/_frompack/Icoline.prefab.meta": meta("f2d28446-dd73-45ba-9c1f-1c3811a4fb75")})
        git(self.repo, "add", "-A")
        code, out = self.run_tool("check", self.repo, self.base)
        self.assertEqual(code, 1, out)
        self.assertIn("uuid gone from every .meta: " + U_ICOLINE, out)

    def test_check_is_red_when_a_sub_asset_uuid_goes(self):
        self.applied()
        self.write({"assets/_frompack/atlas.plist.meta": meta(U_ATLAS)})
        git(self.repo, "add", "-A")
        code, out = self.run_tool("check", self.repo, self.base)
        self.assertEqual(code, 1, out)
        self.assertIn("uuid gone from every .meta: " + U_FRAME, out)

    def test_check_is_red_when_a_renamed_file_changes(self):
        self.applied()
        self.write({"assets/_frompack/animLoading.anim": '{"__type__": "cc.AnimationClip", "_name": "animLoadinG"}'})
        git(self.repo, "add", "-A")
        code, out = self.run_tool("check", self.repo, self.base)
        self.assertEqual(code, 1, out)
        self.assertIn("aef63429_aef63429.anim", out)

    def test_check_is_red_on_names_that_differ_only_in_case(self):
        self.applied()
        blob = git(self.repo, "rev-parse", ":assets/_frompack/Icoline.prefab").strip()
        git(self.repo, "update-index", "--add", "--cacheinfo", "100644,%s,assets/_frompack/ICOLINE.prefab" % blob)
        code, out = self.run_tool("check", self.repo, self.base)
        self.assertEqual(code, 1, out)
        self.assertIn("differ only in case", out)

    def test_check_is_red_when_the_working_tree_holds_a_rewritten_meta(self):
        self.applied()
        self.write({"assets/_frompack/Icoline.prefab.meta": meta(U_ICOLINE) + "\n"})
        code, out = self.run_tool("check", self.repo, self.base)
        self.assertEqual(code, 1, out)
        self.assertIn("working tree and the index: assets/_frompack/Icoline.prefab.meta", out)

    def test_apply_refuses_when_head_moved_since_the_plan(self):
        self.planned()
        self.write({"assets/Other.txt": "x"})
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "later")
        code, out = self.run_tool("apply", self.repo, self.plan)
        self.assertEqual(code, 1, out)
        self.assertIn("HEAD moved", out)
        self.assertTrue(os.path.exists(os.path.join(self.repo, "assets/_frompack/Icoline_e2d28446.prefab")))

    def test_a_pilot_then_the_rest(self):
        self.planned()
        code, out = self.run_tool("apply", self.repo, self.plan, "--only", "aef63429,1035339f")
        self.assertEqual(code, 0, out)
        self.assertIn("moved 2 files", out)
        code, out = self.run_tool("apply", self.repo, self.plan)
        self.assertEqual(code, 0, out)
        self.assertIn("moved 4 files (+ their .meta), 2 already moved", out)


if __name__ == "__main__":
    unittest.main()
