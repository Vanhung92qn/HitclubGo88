-- Sắc Xuân Chợ Tết (622), the Ktek slot ktek_slot_9906 of the Hitclub + Go88 line and a version of the cc30 slot family
-- (docs/cong/go88/THIET-KE-SLOT-SAC-XUAN-CHO-TET.md, docs/cong/go88/HOP-DONG-SAC-XUAN-CHO-TET.md). V1015: chat 38's own
-- number; EF 20261228220000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963, V1000): a session is a paid spin, the
-- falls it sets off and the free spins it may open, a step is a row, the compaction takes a session over 30 days and keeps its
-- pops. Nothing is created here; no row of 622 can exist before this, because its switch does not exist yet. No new round
-- table and no new account kind, so ClosedSwitchSql, RoundReconciliationTests and CardTableSchemaTests are untouched.
--
-- New here:
--   * its jackpot, one GRAND at EVERY one of the seven bet levels. The client reads all seven keys between its two readers:
--     the lobby's bet-tier rows name 9906_1_GRAND, _2_, _3_ and _5_ (go88.capturedLobby.json :403, :664, :865;
--     hitclub.capturedLobby.json :162, :399 - they skip 4) and Platform.Api's jackpotConfig.json:63 names _4_, _6_ and _7_.
--     The seed is 20,000 coins OF THE LEVEL (800 spins: a coin is a twenty-fifth of a spin, Config9906.js:113
--     TOTAL_BET_CREDIT 25), fed 100 parts of ten thousand of every paid spin staked at it. The recorded session proves both
--     ends to the coin: its trialJpl shows 9906_1_GRAND at 800,000 and 9906_7_GRAND at 800,010,000, which is 800,000,000 plus
--     one per cent of the 1,000,000 spin it had just taken (_frompack/TutorialData9906.json).
--     Games.Slots.SacXuanChoTet.SacXuanChoTetGame.Pools and .Ladder say the same; SacXuanChoTetSchemaTests holds the two
--     together, level by level, so the table and the rules cannot drift apart;
--   * its switch, CLOSED: an operator opens it (game-switch 622 open). No lease: nothing drives a session, each player's own
--     spin does, so game.session_game carries it for the deploy's game probe and the admin (GameStatusCoverageTests).
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: GRAND (tier 4) at each of the seven bet levels, seeded 20,000 coins of the level, fed 100 parts of ten
-- thousand. The coins are Games.Slots.SacXuanChoTet.SacXuanChoTetGame.Ladder: 40, 200, 400, 2,000, 4,000, 20,000, 40,000 -
-- spins of 1,000 to 1,000,000, the last of them the client's MAX_BET (Config9906.js:112). The pool a session plays for is its
-- own bet level (ICc30Slot.PoolBet; cc30_slot_session.pool_level, V961).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 622, level.key, 4::smallint, 20000::bigint * level.coin, 100
  FROM (VALUES (1::smallint, 40::bigint), (2::smallint, 200::bigint), (3::smallint, 400::bigint),
               (4::smallint, 2000::bigint), (5::smallint, 4000::bigint), (6::smallint, 20000::bigint),
               (7::smallint, 40000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as The Witcher's was (V960) and Nhịp Điệu Sân Cỏ's (V1060).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (622, false, now(), 'migration V1015', 'Sắc Xuân Chợ Tết is brought in closed: it opens with game-switch 622 open');

INSERT INTO game.session_game (game_id) VALUES (622);
