-- Baccarat Classic, canonical id 2420 (2000 + 420, docs/cong/README.md §5): the generation-B clients' Baccarat, bundle ktek_rng_3997,
-- scene R3997 on the cc30 socket of Hitclub and Go88 (docs/cong/go88/HOP-DONG-BACCARAT-3997.md; ticket 43 of đợt 4, the lead 2026-12-27;
-- range V1040-V1044, EF 2026122903xxxx).
--
-- The family's version that this line plays, beside Kim Tài (420, Sunwin's, whose switch no portal here opens) and the two Live versions.
-- It brings no table and no kind of its own: the five gates, what each pays and how a round settles are the family's (Games.Baccarat), and
-- every row of a round is already keyed by game_id — game.baccarat_round, game.baccarat_round_player, game.baccarat_round_gate,
-- game.baccarat_bet, game.baccarat_result_override (V150). The escrow account kind (baccarat_round_escrow) and the ledger reference are the
-- family's too, so the four places that count a game's rounds already read Baccarat by its game_id and need nothing added:
-- LedgerReconciler.GameSwitches.ClosedSwitchSql, GameSwitchStore.StatusSql's game.baccarat_round arm, RoundReconciliationTests' list of
-- tables, and the account kinds of CardTableSchemaTests. The admin board reads a version by its id as well (V152,
-- game.baccarat_admin_table(p_game_id)).
--
-- 🔴 What IS this version's own is its paytable and its DECK COUNT, and they are one decision: its rules image pays each pair 16 times the
-- stake, which returns 94.12 % out of one deck and 119.52 % out of eight, so Classic deals ONE deck where Kim Tài deals eight
-- (Games.Baccarat.BaccaratVariants, docs/THIET-KE-BACCARAT.md §4.1). Neither is written here — no round of this game has been dealt yet, and
-- the host reads both from the code — but a reader of this file should know the pair gates are only safe at one deck.
--
-- What this file brings: the game's lease row and its switch, CLOSED. An operator opens it (game-switch 2420 open). Nothing else: no table,
-- no column, no grant — the runtime role's rights on the family's tables are V150's and already cover every game_id.
--
-- Live-safe: two inserted rows, no lock any running round waits on.

INSERT INTO game.lease (game_id) VALUES (2420);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2420, false, now(), 'migration V1040', 'Baccarat Classic (gen-B 3997) is brought in closed: it opens with game-switch 2420 open');
