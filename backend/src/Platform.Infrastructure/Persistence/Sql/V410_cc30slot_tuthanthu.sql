-- Tứ Thần Thú (411, service "9966"), a cc30 slot version of the cascade lane (docs/THIET-KE-SLOT-CC30-CASCADE.md §7, approved
-- 2026-11-19). V410: the cascade lane's own number (V410-V419); its stamp (20261120120000) follows main's newest when written
-- (20261120112000, Cc30SlotBiNgo) and is stamped again at the hand-over if main has moved on.
--
-- The family's tables carry it as they are (V280, V283, V390, V391): a session is a paid spin and its chain of later steps, each tumble
-- or guardian one fg; a step that pays is its own ledger transaction, as every later step of the family. It carries nothing between
-- sessions (its bar starts at 0 each paid spin): no game.cc30_slot_carry row is ever written for it. New here, rows only:
--   * its 8 jackpots (one GRAND a bet, levels 1 to 8);
--   * its switch CLOSED, served by each player's session.
--
-- Live: rows of three reference tables; no lock a running session holds.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (C4): a seed of 1,000 total bets - 20,000 coins, a coin a twentieth of the total (TutorialData9948.json trialJpl:
-- 1,000,000 ... 500,000,000), fed 1% of every paid spin (trialJpl at level 4: +200 a spin of 20,000).
-- Games.Slots.TuThanThu.TuThanThuGame.Pools says the same; Cc30SlotSchemaTests holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 411, level.key, 4, 20000 * level.coin, 100
  FROM (VALUES (1::smallint, 50::bigint), (2::smallint, 250::bigint), (3::smallint, 500::bigint), (4::smallint, 1000::bigint),
               (5::smallint, 2500::bigint), (6::smallint, 5000::bigint), (7::smallint, 10000::bigint), (8::smallint, 25000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 411 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (411, false, now(), 'migration V410', 'Tứ Thần Thú is brought in closed: it opens with game-switch 411 open');

-- Served by each player's own session, as Na Tra (V280): the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (411);
