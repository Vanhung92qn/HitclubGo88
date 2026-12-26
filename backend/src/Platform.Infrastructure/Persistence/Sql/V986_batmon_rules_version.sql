-- V986 (stamp 20261227210100): the version of the paytable a Bát Môn round was paid by (ticket 10, package 3; docs/cong/go88/HOP-DONG-BAT-MON.md
-- §2). Three wheels on a gate give back five times the stake from now on, as the client prints on its table, not four; one, two and four as they
-- were. A settled round is settled again from its cells by two readers — the reconciliation and the player's bet history, which fails when the
-- rules do not give what was paid — so each round keeps the version it was paid by.
--
--   * game.batmon_round.rules_version: 1 (2, 3, 4, 5 times: every round settled until now, and any the colour still serving settles during the
--     switch: it does not know the column) or 2 (2, 3, 5, 5 times), written by the settlement itself (BatMonRoundStore, Paytable.Version). A
--     round that is not settled has 1 and nothing reads it. A settled round goes nowhere more (batmon_round_assert_transition), so its version
--     never changes.
--   * platform_app may write the column, as it writes the others a transition writes.
--
-- Live-safe: a column with a constant default rewrites nothing; its CHECK reads the game's rounds once, some tens of thousands of rows.
ALTER TABLE game.batmon_round
    ADD COLUMN rules_version smallint NOT NULL DEFAULT 1,
    ADD CONSTRAINT ck_batmon_round_rules CHECK (rules_version = 1 OR (rules_version = 2 AND status = 3));

GRANT UPDATE (rules_version) ON game.batmon_round TO platform_app;
