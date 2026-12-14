-- Phỏm RisingEats (2008), the Hitclub and Go88 version of Phỏm (docs/cong/SO-LUAT-NHOM-A.md §17; step 3, the portal lead approved the
-- plan 2026-12-14): the canonical id the lead confirmed (docs/cong/README.md §5). The gen-B clients send 8 for it; their wire, which
-- maps 8 to 2008 both ways, is a later lane's. The Sunwin wire has no 2008 and never tells it (a lobby answers only the game a client
-- asks for). V579: the lane's own number; its stamp (20261214055000, from the portal lead's reserve) sorts after every stamp main had
-- when it was written (20261214041000, V588's) and after V581's (20261214053000), which reaches main first.
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on
-- (CLAUDE.md §9). Where no gen-B wire serves it, the game stays closed and is never shown to a player.
--
-- Its rounds are its tables' as Sunwin's Phỏm's are (V070): a round's hold, settlement and void, its table stacks and the house's
-- rake are the card tables' (V013), the same for every card game, and every table that names a game refers to game.card_game: no
-- CHECK of the card tables lists games, nothing to open. Here: its row of game.card_game (money model 1, the default: a hold per
-- round, as Sunwin's Phỏm) and its switch CLOSED. No row of game.card_bot_settings (no row: its bots off) nor of
-- game.card_deal_bias: the admin writes them when a portal turns them on. Money never moves here, and no ledger account is made.
-- Live-safe: new rows only, no table altered, nothing a running round reads or holds is locked. The switch goes first, as in V070:
-- game.card_game.game_id refers to game.game_switch (V013).

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2008, false, now(), 'migration V579',
        'Phom RisingEats, for the gen-B portals, is brought in closed: it opens with game-switch 2008 open');

INSERT INTO game.card_game (game_id) VALUES (2008);
