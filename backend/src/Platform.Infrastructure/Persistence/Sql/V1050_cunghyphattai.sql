-- Cung Hỷ Phát Tài (629), a Ktek slot of the Hitclub + Go88 line and the seventh version of the cc30 slot family
-- (docs/cong/go88/THIET-KE-SLOT-CUNG-HY-PHAT-TAI.md, docs/cong/go88/HOP-DONG-CUNG-HY-PHAT-TAI.md). V1050: chat 45's own
-- number; EF 20261229050000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963, V1000): a session is a paid spin, the
-- free round it may open and the spins of the jackpot wheel that round may owe; a step is a row; the compaction takes a
-- session over 30 days and keeps its pops. Nothing new is created here; no row of 629 can exist before this, because its
-- switch does not exist yet.
--
-- New here:
--   * its jackpots, FOUR tiers at EVERY one of its six bet levels - twenty-four pools, the most of any version so far. Its
--     client reads a key for each (FTGONG_JP_<betKey>_<TIER>, Config9968.js:8-10 JP_PREFIX_EVENT and JP_NAMES), and its own
--     trial figures name all twenty-four (Config9968.js:94-119 DEFAULT_TRIAL_JACKPOT). A coin is a fiftieth of a spin
--     (Config9968.js:35-36 PAY_LINE_LENGTH and TOTAL_BET_CREDIT are both 50), so the seeds below are 1,000 / 4,000 / 20,000
--     and 100,000 coins of each level. The recorded pop fixes the Grand exactly: jpInfo "FTGONG_JP_5_GRAND;1.0000025E9" paid
--     1,000,002,500, and bet level 5's coin is 10,000. Games.Slots.CungHyPhatTai.CungHyPhatTaiGame.Pools says the same;
--     CungHyPhatTaiSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 629 open). No lease: nothing drives a session, each player's own
--     spin does, so game.session_game carries it for the deploy's probe and the admin (GameStatusCoverageTests).
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: MINI (1), MINOR (2), MAJOR (3) and GRAND (4) at each of the six bet levels, each seeded so many coins of its
-- own level and fed its own share. The coins are Games.Slots.CungHyPhatTai.CungHyPhatTaiGame.Ladder: 20, 100, 500, 2,000,
-- 10,000, 20,000 - a spin of fifty coins, so 1,000 to 1,000,000. The pool a session plays for is its own bet level
-- (ICc30Slot.PoolBet; cc30_slot_session.pool_level, V961).
--
-- The shares are whole tenths of a percent (30, 20, 20 and 50 parts of ten thousand, 1.2 % in all) so that EVERY level feeds
-- them in whole coins: the smallest spin is 1,000, and 1,000 x 30 / 10,000 = 3 with nothing left over. No level loses a coin
-- of its pools to rounding, which is what lets one measure of the return stand for all six.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 629, level.key, tier.code, tier.seed_coins * level.coin, tier.bp
  FROM (VALUES (1::smallint, 20::bigint), (2::smallint, 100::bigint), (3::smallint, 500::bigint),
               (4::smallint, 2000::bigint), (5::smallint, 10000::bigint), (6::smallint, 20000::bigint)) AS level(key, coin)
 CROSS JOIN (VALUES (1::smallint, 1000::bigint, 30), (2::smallint, 4000::bigint, 20),
                    (3::smallint, 20000::bigint, 20), (4::smallint, 100000::bigint, 50)) AS tier(code, seed_coins, bp);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as The Witcher's was (V960).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (629, false, now(), 'migration V1050', 'Cung Hỷ Phát Tài is brought in closed: it opens with game-switch 629 open');

INSERT INTO game.session_game (game_id) VALUES (629);
