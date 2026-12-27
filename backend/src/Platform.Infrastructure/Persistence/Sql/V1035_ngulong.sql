-- Ngũ Long (627), the second Ktek slot of the Hitclub + Go88 line and the fourth version of the cc30 slot family
-- (docs/cong/go88/KHAO-SAT-KTEK.md; docs/cong/go88/THIET-KE-SLOT-NGU-LONG.md; docs/cong/go88/HOP-DONG-NGU-LONG.md).
-- V1035: chat 42's own number (V1035-V1039); EF 20261229020000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961's pool_level): a session is a paid spin and the free
-- spins it opens, a step is a row, the compaction takes a session over 30 days and keeps its pops. No row of 627 can exist
-- before this.
--
-- New here:
--   * its TWO jackpots, KIM TÀI (GRAND, five jackpot symbols) and NGÂN LỘC (MAJOR, four) - Sprites/9987_Info_6.png of bundle
--     ktek_slot_9987 - as a pool of each EXTRA bet level, not of each bet level. The extra bet ("Cược Xu") is what multiplies
--     the jackpot: Jackpot9987.renderJackpot keys the pool it draws by the extra level (T504/Jackpot9987.js:36-58, overriding
--     T322/Jackpot.js:98-112 which keys it by the bet level), the recorded frames of the real server moved
--     FDRAGON_JP_1_* on a 50,000 bet and FDRAGON_JP_2_* on a 500,000 one - the levels of the extra bet in both cases, not of
--     the bet (_frompack/TutorialData9987.json trialJpl) - and the lobby reads FDRAGON_JP_3_GRAND to _5_GRAND. So the pool
--     level a session plays for is its extra level (Games.Slots.NguLong.NguLongGame.PoolBet, V961's pool_level column), and
--     these ten rows are keyed 1 to 5 by it;
--   * its switch, CLOSED: an operator opens it (game-switch 627 open). No lease: nothing drives a session, each player's own
--     spin does.
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its two jackpots, at each of the five extra bet levels. The seed is in coins of the level: a level stakes 50 credits of the
-- bet level's coin price times the extra step (Config9987.js TOTAL_BET_CREDIT 50, EXTRA_BET_STEPS 1, 2, 4, 6, 10), so the
-- level's own coin count is 50, 100, 200, 300 and 500 - Games.Slots.NguLong.NguLongGame.Ladder's extras. GRAND is seeded
-- 200,000 of them and fed 100 parts of ten thousand of every paid spin; MAJOR 2,000 and 50. At the top level that is a GRAND
-- starting at 100,000,000, the number the client's own trial pool starts from (Config9987.js DEFAULT_TRIAL_JACKPOT GRAND
-- 1e8 at extra step 10); MAJOR starts at 1,000,000 where the trial starts it at 10,000,000, the lane's own choice for a 95 %
-- return (THIET-KE-SLOT-NGU-LONG.md section 5). NguLongGame.Pools says the same; Cc30SlotSchemaTests holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 627, level.key, tier.id, tier.seed_coins * level.coins, tier.bp
  FROM (VALUES (1::smallint, 50::bigint), (2::smallint, 100::bigint), (3::smallint, 200::bigint),
               (4::smallint, 300::bigint), (5::smallint, 500::bigint)) AS level(key, coins)
 CROSS JOIN (VALUES (3::smallint, 2000::bigint, 50), (4::smallint, 200000::bigint, 100)) AS tier(id, seed_coins, bp);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as the Witcher's was (V960).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (627, false, now(), 'migration V1035', 'Ngu Long is brought in closed: it opens with game-switch 627 open');

INSERT INTO game.session_game (game_id) VALUES (627);
