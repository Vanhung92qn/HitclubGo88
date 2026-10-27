-- Liêng (gid 5): a card game of the TABLE STACK — a seat buys its chips into its player's table stack and plays them across
-- rounds (docs/THIET-KE-LIENG.md; its money path is the card tables' second model, V050: docs/THIET-KE-VI-BAN.md). The
-- game itself is the game host's (Platform.GameHost/Games/Lieng); its tables, rounds, seats and money are the card tables'
-- (V013, V050). It brings two rows, nothing else:
--
--   * its switch, inserted CLOSED: an operator opens it (`game-switch 5 open`) — no game opens itself at a deploy (V012);
--   * its row among the games the card tables host, under money model 2: a round of game 5 is dealt from the table stack
--     and nothing else (V050's trigger refuses a round of another model), and the rollout's probe knows it as a card game.
--
-- Live: two new rows in two small tables of reference data — no lock on a row the running games hold.

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (5, false, now(), 'migration V060', 'Liêng: closed until an operator opens it');

INSERT INTO game.card_game (game_id, money_model) VALUES (5, 2);
