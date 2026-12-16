"""Tests of tools/doc_refs.py's game catalog (docs/KE-HOACH-DON-SUNWIN.md step 0.4): the games docs/README.md must list are the
games the migrations leave a switch — those an INSERT INTO game.game_switch gives one, less those a DELETE FROM game.game_switch
takes away. Proven on migrations and a map of the test's own, and held against THIS checkout's migrations."""
import os
import pathlib
import shutil
import sys
import tempfile
import unittest
from collections import Counter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import doc_refs  # noqa: E402

REPOSITORY = pathlib.Path(__file__).resolve().parent.parent

MAP = """# Map

## 3. Games

| Game | gid | Notes |
|---|---|---|
{rows}

## 4. Other
"""


class SwitchedGamesTests(unittest.TestCase):
    """A repository of migrations that give switches and take some away, and a map that lists games."""

    def setUp(self):
        self.root = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.root, ignore_errors=True)
        self.migration("V010_games.sql", """
            INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
            VALUES (100, true, now(), 'migration', 'opens'), (501, false, now(), 'migration', 'shut'), (508, false, now(), 'migration', '');
            INSERT INTO game.game_switch (game_id) VALUES (404);
            """)

    def migration(self, name, text):
        folder = self.root / doc_refs.MIGRATIONS
        folder.mkdir(parents=True, exist_ok=True)
        (folder / name).write_text(text, encoding="utf-8", newline="\n")

    def map_listing(self, *games):
        (self.root / "docs").mkdir(exist_ok=True)
        rows = "\n".join(f"| Game {game} | {game} | |" for game in games)
        (self.root / doc_refs.MAP).write_text(MAP.format(rows=rows), encoding="utf-8", newline="\n")

    def check_map(self):
        return doc_refs.check_map(self.root, [], Counter())

    def test_a_deleted_switch_takes_its_game_out_of_the_catalog(self):
        self.migration("V730_switch_delete.sql", "DELETE FROM game.game_switch WHERE game_id IN (501, 508);")
        self.migration("V731_switch_delete.sql", "DELETE FROM game.game_switch\n WHERE game_id = 404;")
        problems = []
        self.assertEqual({100}, doc_refs.switched_games(self.root, problems))
        self.assertEqual([], problems)

    def test_a_map_without_the_deleted_games_is_whole(self):
        self.migration("V730_switch_delete.sql", "DELETE FROM game.game_switch WHERE game_id IN (501, 508, 404);")
        self.map_listing(100)
        self.assertEqual([], self.check_map())

    def test_a_map_that_still_lists_a_deleted_game_is_refused(self):
        self.migration("V730_switch_delete.sql", "DELETE FROM game.game_switch WHERE game_id IN (501, 508, 404);")
        self.map_listing(100, 501)
        self.assertEqual(["docs/README.md: the catalog lists game 501, which no migration gives a switch"], self.check_map())

    def test_without_the_delete_the_map_must_list_every_game(self):
        self.map_listing(100)
        self.assertEqual(
            [f"docs/README.md: game {game} has a switch in the migrations and no row in the catalog (section 3)" for game in (404, 501, 508)],
            self.check_map())

    def test_a_delete_of_another_form_is_refused_as_unknown(self):
        self.migration("V730_switch_delete.sql", "DELETE FROM game.game_switch WHERE game_id > 500;")
        problems = []
        doc_refs.switched_games(self.root, problems)
        self.assertEqual(1, len(problems))
        self.assertIn("V730_switch_delete.sql: a DELETE FROM game.game_switch not of the form", problems[0])

    def test_a_delete_of_another_table_is_not_a_switchs(self):
        self.migration("V730_other.sql", "DELETE FROM game.game_switch_note WHERE game_id > 500;")
        problems = []
        self.assertEqual({100, 404, 501, 508}, doc_refs.switched_games(self.root, problems))
        self.assertEqual([], problems)


class ThisCheckoutTests(unittest.TestCase):
    """The real migrations read without a problem, and the games every portal keeps are there (the read saw the migrations)."""

    def test_the_migrations_switches_read(self):
        problems = []
        games = doc_refs.switched_games(REPOSITORY, problems)
        self.assertEqual([], problems)
        self.assertTrue({100, 2100, 2001} <= games, sorted(games))


class HistoryTests(unittest.TestCase):
    """Migrations that have run are history: their pointers to docs are counted, not checked, as the journal's are."""

    def test_the_sql_and_ef_migrations_are_history(self):
        for path in (f"{doc_refs.MIGRATIONS}/V230_sunrong.sql",
                     "backend/src/Platform.Infrastructure/Persistence/Migrations/20261001000000_Example.cs"):
            self.assertTrue(path.startswith(doc_refs.HISTORY), path)

    def test_the_rest_of_the_source_is_not(self):
        for path in ("backend/src/Platform.Infrastructure/Persistence/LedgerStore.cs", "docs/README.md", "tools/vps.sh"):
            self.assertFalse(path.startswith(doc_refs.HISTORY), path)


if __name__ == "__main__":
    unittest.main()
