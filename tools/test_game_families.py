"""Tests of tools/game_families.py: a file is one family's, wherever the restructure puts it, by the rules sunwin_frozen.py reads by;
the lanes of step C hold every family once (docs/KE-HOACH-BUOC-C.md §2, §7)."""
import io
import os
import pathlib
import sys
import unittest
from contextlib import redirect_stderr, redirect_stdout

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import game_families as gf  # noqa: E402

REPOSITORY = pathlib.Path(__file__).resolve().parent.parent


class FamilyOfTests(unittest.TestCase):
    def assertFamily(self, path, family):
        self.assertEqual(gf.family_of(path), family, path)

    def test_a_family_folder_in_every_layout(self):
        self.assertFamily("backend/src/Games.BauCua/BauCuaRules.cs", "BauCua")
        self.assertFamily("backend/tests/Games.BauCua.Tests/BauCuaRulesTests.cs", "BauCua")
        self.assertFamily("backend/src/Platform.GameHost/Games/BauCua/LocThu/BauCuaLocThuCommands.cs", "BauCua")
        self.assertFamily("backend/platform/src/Platform.GameHost/Games/BauCua/LocThu/BauCuaLocThuCommands.cs", "BauCua")
        self.assertFamily("backend/sunwin/src/Sunwin.Games.BauCua.Hosting/LocThu/BauCuaLocThuCommands.cs", "BauCua")
        self.assertFamily("backend/hitclubgo88/tests/HitclubGo88.Games.TaiXiu.Tests/Md5/Md5SettlementTests.cs", "TaiXiu")

    def test_a_name_is_the_family_only_before_a_capital_a_digit_a_dot_or_an_underscore(self):
        self.assertFamily("backend/src/Platform.Admin/web/src/Chan.tsx", "Chan")
        self.assertFamily("backend/src/Platform.Admin/AdminChanEndpoints.cs", "Chan")
        self.assertFamily("backend/src/Platform.GameHost/Realtime/Channel.cs", None)
        self.assertFamily("backend/src/Platform.Infrastructure/Reconciliation/LedgerReconciler.PokerAof.cs", "Poker")

    def test_a_machine_of_the_slots_is_the_slots_never_poker(self):
        self.assertFamily("backend/src/Games.Slots/MiniPoker/MiniPokerMachine.cs", "Slots")
        self.assertFamily("backend/src/Platform.GameHost/Games/Slots/MiniPoker/MiniPokerSimmsJsonWire.cs", "Slots")
        self.assertFamily("backend/src/Platform.Admin/web/src/MiniSlot.tsx", "Slots")

    def test_xeng_tai_xiu_is_xeng(self):
        self.assertFamily("backend/src/Platform.Admin/web/src/XengTaiXiu.tsx", "Xeng")

    def test_a_partial_or_a_test_helper_named_for_the_family(self):
        self.assertFamily("backend/tests/Platform.GameHost.Tests/SocketGatewayTests.BauCuaLive.cs", "BauCua")
        self.assertFamily("backend/tests/Platform.GameHost.Tests/NoXocDiaRounds.cs", "XocDia")
        self.assertFamily("backend/tests/Platform.GameHost.Tests/SocketGatewayTests.GenerationBLobby.cs", None)

    def test_a_migration_by_the_words_of_its_name(self):
        self.assertFamily("backend/src/Platform.Infrastructure/Persistence/Sql/V260_xihoanggia.sql", "XiDach")
        self.assertFamily("backend/src/Platform.Infrastructure/Persistence/Sql/V170_minislot.sql", "Slots")
        self.assertFamily("backend/src/Platform.Infrastructure/Persistence/Sql/V002_ledger_foundation.sql", None)

    def test_an_e2e_script_by_the_start_of_its_name(self):
        self.assertFamily("e2e/c5taixiujackpot-flow.mjs", "TaiXiu")
        self.assertFamily("e2e/baccaratlive-flow.mjs", "Baccarat")
        self.assertFamily("e2e/boot-to-login.mjs", None)


class AreaTests(unittest.TestCase):
    def test_the_rules_and_the_hosting_block_of_a_line(self):
        self.assertEqual(gf.area_of("backend/src/Games.BauCua/BauCuaRules.cs"), "rules")
        self.assertEqual(gf.area_of("backend/sunwin/src/Sunwin.Games.BauCua/BauCuaRules.cs"), "rules")
        self.assertEqual(gf.area_of("backend/sunwin/src/Sunwin.Games.BauCua.Hosting/BauCuaHosting.cs"), "hosting")
        self.assertEqual(gf.area_of("backend/hitclubgo88/tests/HitclubGo88.Games.BauCua.Hosting.Tests/X.cs"), "hosting-tests")
        self.assertEqual(gf.block_of("backend/hitclubgo88/src/HitclubGo88.Games.BauCua/BauCuaRules.cs"), "hitclubgo88")
        self.assertEqual(gf.block_of("backend/src/Games.BauCua/BauCuaRules.cs"), "platform")

    def test_the_platforms_projects_before_and_after_b5(self):
        self.assertEqual(gf.area_of("backend/src/Platform.Infrastructure/Reconciliation/LedgerReconciler.Sicbo.cs"), "reconcile")
        self.assertEqual(gf.area_of("backend/platform/src/Platform.Admin/web/src/Sicbo.tsx"), "admin-web")
        self.assertEqual(gf.area_of("backend/platform/tests/Platform.Ledger.Tests/Sicbo/SicboWorld.cs"), "tests:Ledger")


class LaneTests(unittest.TestCase):
    def test_every_family_is_in_exactly_one_lane(self):
        listed = [f for lane in gf.LANES.values() for f in lane]
        self.assertEqual(sorted(listed), sorted(gf.FAMILIES))
        self.assertEqual(len(gf.FAMILIES), 28)


class ThisRepositoryTests(unittest.TestCase):
    """The tool on this checkout: it must see what it counts, or a clean count proves nothing."""

    def run_tool(self, *args):
        out, err = io.StringIO(), io.StringIO()
        with redirect_stdout(out), redirect_stderr(err):
            code = gf.main(["--repo", str(REPOSITORY), *args])
        return code, out.getvalue(), err.getvalue()

    def test_every_family_has_its_rules_and_the_count_sees_thousands_of_files(self):
        files = gf.tracked(REPOSITORY)
        self.assertEqual(gf.missing_families(files), [])
        owned = [f for f in files if gf.family_of(f) is not None]
        self.assertGreater(len(owned), 2000)
        code, out, _ = self.run_tool("count")
        self.assertEqual(code, 0)
        self.assertIn("| BauCua |", out)

    def test_a_family_whose_rules_are_gone_is_stale_not_clean(self):
        files = [f for f in gf.tracked(REPOSITORY) if not (gf.family_of(f) == "Keno" and gf.area_of(f) == "rules")]
        self.assertEqual(gf.missing_families(files), ["Keno"])

    def test_the_lanes_share_no_file_of_a_family(self):
        code, out, _ = self.run_tool("lanes")
        self.assertEqual(code, 0)
        self.assertIn("files in two lanes: 0", out)

    def test_an_unknown_family_is_refused(self):
        code, _, err = self.run_tool("list", "Tetris")
        self.assertEqual(code, 2)
        self.assertIn("no family", err)


if __name__ == "__main__":
    unittest.main()
