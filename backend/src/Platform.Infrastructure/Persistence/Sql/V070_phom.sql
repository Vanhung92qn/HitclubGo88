-- Phỏm (gid 8): its switch - inserted CLOSED - and its row of game.card_game (docs/HOP-DONG-PHOM.md). The numbers V070 to
-- V079 are the Phỏm lane's (lead, 2026-10-26).
--
-- A card game hosted by its tables (V013): its rounds are rows of game.card_round with game_id 8, its money the frame's
-- hold-per-round transactions (TableHold / Settle / VoidRefund, reference kind TableRound), its rake the house_rake_pending
-- shards - no table, no account kind, no reference kind of its own. The compaction and the statistics already keep each
-- game's newest card round (V016). An operator opens it (`Platform.Worker game-switch 8 open --by <name>`): no game opens
-- itself at a deploy.

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (8, false, now(), 'migration V070', 'Phỏm: closed until an operator opens it');

INSERT INTO game.card_game (game_id) VALUES (8);
