-- Bí Mật Cleopatra (630), the Ktek slot of the Hitclub + Go88 line and the fifth version of the cc30 slot family
-- (docs/cong/go88/THIET-KE-SLOT-BI-MAT-CLEOPATRA.md, docs/cong/go88/HOP-DONG-BI-MAT-CLEOPATRA.md). V1056: chat 46's own
-- number; EF 20261229061000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963, V1000, V1055): a session is a paid
-- spin with the ten free spins and the hold-and-respin bonus it may open, OR one gamble round of its own (V1055); a step is
-- a row; the compaction takes a session over 30 days and keeps its pops. Nothing new is created here; no row of 630 can
-- exist before this, because its switch does not exist yet.
--
-- New here:
--   * its jackpot, one GRAND at EVERY bet level. Its client reads five keys, AICAP_JP_1_GRAND to AICAP_JP_5_GRAND, and its
--     own trial figures are 10,000 coins of each level to the coin (T511/Config9988.js:127-133 DEFAULT_TRIAL_JACKPOT: level 1
--     is 250,000 and level 5 is 50,000,000). A coin is a twentieth of a spin (T511/Config9988.js:87 TOTAL_BET_CREDIT 20), so
--     the seed is 500 spins of the level: 250,000 at bet level 1 and 50,000,000 at level 5. The recorded frames say the same
--     from the other side - AICAP_JP_4_GRAND went 5,000,100 to 5,000,200 over a spin of 10,000, which is 100 parts of ten
--     thousand, and the pop put AICAP_JP_5_GRAND back to 50,000,000. Games.Slots.Cleopatra.CleopatraGame.Pools says the same;
--     CleopatraSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 630 open). No lease: nothing drives a session, each player's own
--     spin does, so game.session_game carries it for the deploy's probe and the admin (GameStatusCoverageTests).
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: GRAND (tier 4) of each of the five bet levels, seeded 10,000 coins of the level, fed 100 parts of ten
-- thousand. The coins are Games.Slots.Cleopatra.CleopatraGame.Ladder: 25, 50, 250, 500, 5,000. The pool a session plays for
-- is its own bet level (ICc30Slot.PoolBet; cc30_slot_session.pool_level, V961).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 630, level.key, 4::smallint, 10000::bigint * level.coin, 100
  FROM (VALUES (1::smallint, 25::bigint), (2::smallint, 50::bigint), (3::smallint, 250::bigint),
               (4::smallint, 500::bigint), (5::smallint, 5000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as The Witcher's was (V960).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (630, false, now(), 'migration V1056', 'Bi Mat Cleopatra is brought in closed: it opens with game-switch 630 open');

INSERT INTO game.session_game (game_id) VALUES (630);
