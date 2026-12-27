-- Sicbo Dragon, canonical id 2407 (2000 + 407, docs/cong/README.md §5): the generation-B clients' Sicbo, bundle ktek_rng_3998, scene
-- R3998 on the cc30 socket of Hitclub and Go88 (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md; ticket 37 of đợt 4, the lead 2026-12-27;
-- range V1005-V1014, EF 2026122821xxxx).
--
-- The family's SECOND version beside Tài Phú (407), and it brings no table and no kind of its own: the 52 gates, what each pays and how
-- a round settles are the family's (Games.Sicbo), and every row of a round is already keyed by game_id — game.sicbo_round,
-- game.sicbo_round_player, game.sicbo_round_gate, game.sicbo_bet, game.sicbo_result_override (V014, V300). The escrow account kind
-- (sicbo_round_escrow = 21) and the ledger reference are the family's too, so the four places that count a game's rounds already read
-- Sicbo by its game_id and need nothing added: LedgerReconciler.GameSwitches.ClosedSwitchSql:54, GameSwitches.StatusSql's
-- game.sicbo_round arm, RoundReconciliationTests' list of tables, and the account kinds of CardTableSchemaTests.
--
-- 🔴 The commitment stays BINDING, as the owner set it on 2026-12-10 by withdrawing V554: key_r holds the dice drawn when the round
-- OPENS and md5 = md5(key_r || '|' || result_key), checked by V554's CHECK on game.sicbo_round and frozen by its transition trigger.
-- Dragon publishes the same hash and reveals the same two halves, written so the client's copy button yields exactly the hashed string
-- (contract §7.3): key_r is "[d1-d2-d3]", seven characters, and the wire's key carries the separator. A round steered at its close
-- therefore no longer opens when a player hashes it again — detectable by design, as 407 and Tài Xỉu MD5 already are (the lead, 2026-12-27).
--
-- What this file brings: the game's lease row and its switch, CLOSED. An operator opens it (game-switch 2407 open). Nothing else: no
-- table, no column, no grant — the runtime role's rights on the family's tables are V014's and already cover every game_id.
--
-- Live-safe: two inserted rows, no lock any running round waits on.

INSERT INTO game.lease (game_id) VALUES (2407);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2407, false, now(), 'migration V1005', 'Sicbo Dragon (gen-B 3998) is brought in closed: it opens with game-switch 2407 open');
