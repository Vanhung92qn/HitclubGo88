-- Sâm Lốc (gid 2), a card game hosted by its tables (docs/THIET-KE-SAM-LOC.md §1): its switch — inserted CLOSED: no game
-- opens itself at a deploy (V012); an operator opens it (`Platform.Worker game-switch 2 open --by <name>`) — and its row of
-- game.card_game, the schema's word that its rounds are its tables' (V013). The number is the lane's: V050 is the
-- p6-framework pack's.
--
-- Nothing else: a round's hold, settlement and void, its table stacks and the house's rake are the card tables' (V013),
-- the same for every card game.

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2, false, now(), 'migration V051', 'Sâm Lốc: closed until an operator opens it');

INSERT INTO game.card_game (game_id) VALUES (2);
