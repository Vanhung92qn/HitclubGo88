-- Tiến Lên StakeMultiples (3001), Miền Nam of the Hitclub and Go88 portals (docs/cong/go88/THIET-KE-BAN-CHOI.md §4, step B5): the
-- canonical id of docs/cong/README.md §5, 3000 + 1 for the second version of Tiến Lên that the portals alone have (Sunwin's gid of
-- Tiến Lên is 1; 2001 is the first). The gen-B clients send 11 for it, and their wire maps 11 to 3001 both ways; the Sunwin wire has no
-- 3001 and never tells it (a lobby answers only the game a client asks for). V584: the lane's own number; its stamp (20261215101000, from the range the portal lead
-- gave the lane 2026-12-15, 20261215101000-101959) sorts after V583's (20261215100000).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on
-- (CLAUDE.md §9). Where no gen-B wire serves it, the game stays closed and is never shown to a player.
--
-- Its rounds are its tables' as Sunwin's Tiến Lên's are (V013): a round's hold, settlement and void, its table stacks and the house's
-- rake are the card tables', the same for every card game, and every table that names a game refers to game.card_game: no CHECK of the
-- card tables lists games, nothing to open. Here: its row of game.card_game (money model 1, the default: a hold per round, as Sunwin's
-- Tiến Lên) and its switch CLOSED. No row of game.card_bot_settings (no row: its bots off; no bot plays 3001) nor of game.card_deal_bias:
-- the admin writes them when a portal turns them on. Money never moves here, and no ledger account is made.
-- Live-safe: new rows only, no table altered, nothing a running round reads or holds is locked. The switch goes first, as in V572:
-- game.card_game.game_id refers to game.game_switch (V013).

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (3001, false, now(), 'migration V584',
        'Tien Len StakeMultiples (Mien Nam), for the gen-B portals, is brought in closed: it opens with game-switch 3001 open');

INSERT INTO game.card_game (game_id) VALUES (3001);
