-- Kho Bau Tu Linh (628), the Ktek slot of ticket 44 and the seventh version of the cc30 slot family
-- (docs/cong/go88/KHAO-SAT-KTEK.md; docs/cong/go88/THIET-KE-SLOT-KHO-BAU-TU-LINH.md; docs/cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md).
-- V1045: chat 44's own number (V1045-V1049); EF 20261229040000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961's pool_level): a session is a paid spin and whatever it
-- opens - the golden bowl, then eight FREE GAME spins or six TOP UP spins - a step is a row, the compaction takes a session over
-- 30 days and keeps its pops. No row of 628 can exist before this.
--
-- New here:
--   * its FOUR jackpots at each of the EIGHT bet levels: thirty-two pools, TL_JP_1_MINI to TL_JP_8_GRAND. The pools are the bet
--     level's, which is the family's own default: T322/Jackpot.js keys the panel by findKeyByValue(STEPS, currentBetData) and
--     T557/Jackpot9991.js does not override it (unlike Ngu Long's, which keys by the extra level), so the thirty-two keys the
--     client reads are the thirty-two of Config9991.js DEFAULT_TRIAL_JACKPOT and of trialJpl in the recorded frames. The seed is
--     in coins of the bet level: MINI 200, MINOR 2,000, MAJOR 20,000, GRAND 200,000 - a MINI of 500,000 at bet level 5, which is
--     what the recorded bowl paid (503,300, the rest of it contributed: _frompack/TutorialData9991.json session 2) and a GRAND of
--     12,500,000,000 at bet level 8, exactly that level's trialJpl. The four shares of a paid spin add to 100 parts of ten
--     thousand, 1 %. Games.Slots.TuLinh.TuLinhGame.Pools says the same; Cc30SlotSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 628 open). No lease: nothing drives a session, each player's own
--     spin does.
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Thirty-two pools: four tiers at each of the eight bet levels, each seeded so many coins of its own level
-- (Games.Slots.TuLinh.TuLinhGame.Ladder's coins: 25, 125, 250, 1,250, 2,500, 12,500, 25,000, 62,500), which is what holds the
-- return at 95 % whatever a spin stakes.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 628, level.key, tier.id, tier.seed_coins * level.coin, tier.bp
  FROM (VALUES (1::smallint, 25::bigint), (2::smallint, 125::bigint), (3::smallint, 250::bigint),
               (4::smallint, 1250::bigint), (5::smallint, 2500::bigint), (6::smallint, 12500::bigint),
               (7::smallint, 25000::bigint), (8::smallint, 62500::bigint)) AS level(key, coin)
 CROSS JOIN (VALUES (1::smallint, 200::bigint, 15), (2::smallint, 2000::bigint, 20),
                    (3::smallint, 20000::bigint, 25), (4::smallint, 200000::bigint, 40)) AS tier(id, seed_coins, bp);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as the Witcher's was (V960).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (628, false, now(), 'migration V1045', 'Kho Bau Tu Linh is brought in closed: it opens with game-switch 628 open');

INSERT INTO game.session_game (game_id) VALUES (628);
