-- Cào Rùa (604), a family Sunwin has not (docs/cong/go88/HOP-DONG-CAO-RUA.md §1, §16 R5; the lead approved the contract and the
-- plan 2026-12-17): the canonical id the lead gave in the lane's ticket (docs/cong/README.md §5). The gen-B clients send 15 for it,
-- and their wire maps 15 to 604 both ways (SocketDialects); the Sunwin wire has no 604 and never tells it. V763: the lane's own
-- number (V761 / V762 are the house's leg it needs); its stamp (20261222130000) follows theirs.
--
-- On EVERY database: the migrations are one for all portals, and nothing here asks which portal it runs on (CLAUDE.md §9). Where no
-- gen-B wire serves it, the game stays closed and is never shown to a player.
--
-- Its rounds are its tables' as every card game's are (V013): a round's hold, settlement and void, its table stacks and the house's
-- rake are the card tables', and every table that names a game refers to game.card_game: no CHECK of the card tables lists games,
-- nothing to open. Here: its row of game.card_game — money model 1, the default (a hold per round, one stake: the most a seat
-- loses, HOP-DONG-CAO-RUA §12), and house_bonus_stakes 3: the house pays the seat dealt J♥ Q♥ K♥ three stakes in the round's own
-- settlement (§18; the C# rules' TableRules.HouseBonusStakes, which a test holds equal to this row). The bound only ever goes UP
-- (V761): a game that should pay no bonus changes its C# rules, never this row. And its switch CLOSED. No row of
-- game.card_bot_settings (no row: its bots off) nor of game.card_deal_bias: the admin writes them when a portal turns them on.
-- Money never moves here, and no ledger account is made: the card tables' kinds and references and the house's capital (kind 31)
-- serve it (§17, §18.2). Live-safe: new rows only, no table altered, nothing a running round reads or holds is locked. The switch
-- goes first: game.card_game.game_id refers to game.game_switch (V013).

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (604, false, now(), 'migration V763',
        'Cào Rùa, for the gen-B portals, is brought in closed: it opens with game-switch 604 open');

INSERT INTO game.card_game (game_id, house_bonus_stakes) VALUES (604, 3);
