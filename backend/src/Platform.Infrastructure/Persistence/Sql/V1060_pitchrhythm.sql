-- Nhịp Điệu Sân Cỏ (631), the Ktek slot v3 of the Hitclub + Go88 line and the fourth version of the cc30 slot family
-- (docs/cong/go88/THIET-KE-SLOT-NHIP-DIEU-SAN-CO.md, docs/cong/go88/HOP-DONG-NHIP-DIEU-SAN-CO.md). V1060: chat 47's own
-- number; EF 20261229070000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963, V1000): a session is a paid spin and
-- the seven free spins it may open, a step is a row, the compaction takes a session over 30 days and keeps its pops. Nothing
-- new is created here; no row of 631 can exist before this, because its switch does not exist yet.
--
-- New here:
--   * its jackpot, one GRAND at EVERY bet level - unlike The Witcher's single pool (V961). Its client reads ten keys,
--     9710_1_GRAND to 9710_a_GRAND, and its own trial figures are 10,000 coins of each level to the coin
--     (GameConfig9710.ts:76-85 DEFAULT_TRIAL_JACKPOT.VND; level 7 is 50,000,000, which the recorded session shows as
--     trialJpl before the pop and again after it). A coin is a twentieth of a spin (GameConfig9710.ts TOTAL_BET_CREDIT 20),
--     so the seed is 500 spins of the level: 500,000 at bet level 1 and 500,000,000 at level 10. Games.Slots.PitchRhythm.
--     PitchRhythmGame.Pools says the same; PitchRhythmSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 631 open). No lease: nothing drives a session, each player's own
--     spin does, so game.session_game carries it for the deploy's probe and the admin (GameStatusCoverageTests).
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: GRAND (tier 4) of each of the ten bet levels, seeded 10,000 coins of the level, fed 100 parts of ten
-- thousand. The coins are Games.Slots.PitchRhythm.PitchRhythmGame.Ladder: 50, 100, 250, 500, 1,000, 2,500, 5,000, 10,000,
-- 25,000, 50,000. The pool a session plays for is its own bet level (ICc30Slot.PoolBet; cc30_slot_session.pool_level, V961).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 631, level.key, 4::smallint, 10000::bigint * level.coin, 100
  FROM (VALUES (1::smallint, 50::bigint), (2::smallint, 100::bigint), (3::smallint, 250::bigint),
               (4::smallint, 500::bigint), (5::smallint, 1000::bigint), (6::smallint, 2500::bigint),
               (7::smallint, 5000::bigint), (8::smallint, 10000::bigint), (9::smallint, 25000::bigint),
               (10::smallint, 50000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as The Witcher's was (V960).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (631, false, now(), 'migration V1060', 'Nhịp Điệu Sân Cỏ is brought in closed: it opens with game-switch 631 open');

INSERT INTO game.session_game (game_id) VALUES (631);
