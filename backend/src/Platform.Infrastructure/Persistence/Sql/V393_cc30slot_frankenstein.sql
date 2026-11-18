-- Frankenstein (433), the cc30 slot family's fourth version (docs/THIET-KE-SLOT-CC30-RESPIN.md §8, approved 2026-11-18). V393: the
-- respin lane's own number; its stamp (20261120140000) follows main's newest when it was handed over (V400 Lân Sinh, 20261120130000).
--
-- The family's tables carry it as they are (V280, V283, V390, V391): a session is a paid spin, the free spins its whole Mega pin opens
-- and the respins their Mini pins hold. It carries nothing from one session to the next. New here, rows only:
--   * its 10 jackpots (one GRAND a bet, levels 1 to 9 and "a");
--   * its switch CLOSED, served by each player's session.
--
-- Live: rows of three reference tables; no lock a running session holds.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (R3): a seed of 750 total bets (DEFAULT_TRIAL_JACKPOT, FR:r001/GameConfig97652.ts:31-40: 75e4 … 75e7), fed 1% of every
-- paid spin (TutorialData9765.json trialJpl: 7,500,000 to 7,500,100 at a spin of 10,000). A coin is the line bet, a twentieth of the
-- total. Games.Slots.Frankenstein.FrankensteinGame.Pools says the same; Cc30SlotSchemaTests holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 433, level.key, 4, 15000 * level.coin, 100
  FROM (VALUES (1::smallint, 50::bigint), (2::smallint, 100::bigint), (3::smallint, 250::bigint), (4::smallint, 500::bigint),
               (5::smallint, 1000::bigint), (6::smallint, 2500::bigint), (7::smallint, 5000::bigint), (8::smallint, 10000::bigint),
               (9::smallint, 25000::bigint), (10::smallint, 50000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 433 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (433, false, now(), 'migration V393', 'Frankenstein is brought in closed: it opens with game-switch 433 open');

-- Served by each player's own session, as Na Tra (V280): the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (433);
