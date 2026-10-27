-- Mậu Binh (gid 4): a card game hosted by its tables — its switch, inserted CLOSED, and its row of game.card_game
-- (docs/THIET-KE-MAU-BINH.md §5). An operator opens it (`Platform.Worker game-switch 4 open --by <name>`): no game opens
-- itself at a deploy (V012).
--
-- Nothing else: its rounds are rows of the card tables' own tables (V013) — game.card_round with its record (format 1 of
-- Games.MauBinh.RoundTranscript), game.card_round_seat with each seat's hold and net —, its money the hold-per-round path
-- every card game shares (reference kind TableRound). Two inserts, no lock a running round holds.

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (4, false, now(), 'migration V080', 'Mậu Binh: closed until an operator opens it');

INSERT INTO game.card_game (game_id) VALUES (4);
