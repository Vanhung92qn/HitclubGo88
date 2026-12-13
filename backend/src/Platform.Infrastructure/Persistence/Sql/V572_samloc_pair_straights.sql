-- Sâm Lốc PairStraights (2002), the Hitclub and Go88 version of Sâm Lốc (docs/cong/SO-LUAT-NHOM-A.md §12.6; step 2d, the lead approved
-- the plan 2026-12-13): the canonical id the lead registered (docs/cong/README.md §5). The gen-B clients send 2 for it, and their wire
-- maps 2 to 2002 both ways; the Sunwin wire has no 2002 and never tells it (a lobby answers only the game a client asks for). V572: the
-- lane's own number; its stamp (20261212202000, the lane's range 20261212202000-205959 from the lead) sorts after every stamp
-- production had applied when it was written (20261212201000, V571's).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on
-- (CLAUDE.md §9). Where no gen-B wire serves it, the game stays closed and is never shown to a player.
--
-- Its rounds are its tables' as Sunwin's Sâm Lốc's are (V051): a round's hold, settlement and void, its table stacks and the house's
-- rake are the card tables' (V013), the same for every card game, and every table that names a game refers to game.card_game: no
-- CHECK of the card tables lists games, nothing to open. Here: its row of game.card_game (money model 1, the default: a hold per
-- round, as Sunwin's Sâm Lốc) and its switch CLOSED. No row of game.card_bot_settings (no row: its bots off) nor of
-- game.card_deal_bias: the admin writes them when a portal turns them on. Money never moves here, and no ledger account is made.
-- Live-safe: new rows only, no table altered, nothing a running round reads or holds is locked. The switch goes first, as in V051:
-- game.card_game.game_id refers to game.game_switch (V013).

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2002, false, now(), 'migration V572',
        'Sam Loc PairStraights, for the gen-B portals, is brought in closed: it opens with game-switch 2002 open');

INSERT INTO game.card_game (game_id) VALUES (2002);
