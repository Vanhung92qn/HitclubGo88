-- Xì Tố UncappedThreeStreets (2007), the Hitclub and Go88 version of Xì Tố: no cap on a raise, and betting from the third card, three
-- betting streets (docs/cong/SO-LUAT-NHOM-A.md section 16.1, step X2; the portal lead approved the plan 2026-12-15): the canonical id of
-- docs/cong/README.md section 5, 2000 + 7. The gen-B clients send 7 for it, and their wire, which maps 7 to 2007 both ways, is a later
-- lane's (card games 2); the Sunwin wire has no 2007 and never tells it (a lobby answers only the game a client asks for). V607: the number
-- the portal lead gave the lane; its stamp (20261215108000, from the range 20261215108000-108959 the portal lead gave the lane 2026-12-15)
-- sorts after every stamp main had when it was written (20261215105000, V604's).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on
-- (CLAUDE.md section 9). Where no gen-B wire serves it, the game stays closed and is never shown to a player.
--
-- Its rounds are its tables' as Sunwin's Xì Tố's are (V120): a game of the TABLE STACK, money model 2 (V050) - a seat buys its chips
-- into its player's table stack and plays them across rounds; a round's deal, settlement and void, the stacks and the house's rake are
-- the card tables', the same for every card game, and every table that names a game refers to game.card_game: no CHECK of the card
-- tables lists games, nothing to open. Here: its row of game.card_game under money model 2, as Sunwin's Xì Tố (V050's trigger refuses a
-- round of it dealt under another model), and its switch CLOSED. No row of game.card_bot_settings (no row: its bots off) nor of
-- game.card_deal_bias: the admin writes them when a portal turns them on. Money never moves here, and no ledger account is made.
-- Live-safe: two new rows only, no table altered, no row updated (nothing to backfill), nothing a running round reads or holds is
-- locked. The switch goes first, as in V120: game.card_game.game_id refers to game.game_switch (V013).

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2007, false, now(), 'migration V607',
        'Xi To UncappedThreeStreets, for the gen-B portals, is brought in closed: it opens with game-switch 2007 open');

INSERT INTO game.card_game (game_id, money_model) VALUES (2007, 2);
