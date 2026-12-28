-- Su Tu Ho Ve / Guardian Lions Giga Reel (634), the third Ktek slot v3 of the Hitclub + Go88 line and the eleventh version
-- of the cc30 slot family (docs/cong/go88/THIET-KE-SLOT-SU-TU-HO-VE.md). V1081: chat 51's own number; EF 20261229131000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963, V1000, V1080): a session is a paid
-- spin, the chain of respins it may win and the free round it may open; a step is a row; the compaction takes a session over
-- 30 days and keeps its pops. Nothing new is created here; no row of 634 can exist before this, because its switch does not
-- exist yet.
--
-- New here:
--   * its jackpot, one GRAND at EVERY bet level, over THIRTEEN levels - the first version of the family to use the twelfth
--     and thirteenth, which V1080 widened the four CHECKs for. Its client reads thirteen keys, 9775_1_GRAND to
--     9775_d_GRAND, and the lobby's own mucCuocJackpots carries 9775_a_GRAND to 9775_d_GRAND among them. A coin is a
--     fortieth of a spin (GameConfig9775.ts TOTAL_BET_CREDIT 40), and the seed is a thousand spins of the level: the
--     recorded tutorial seeds bId "40" (coin 125, spin 5,000) at 5,000,000 in VND and the same level at 2,000 against a
--     spin of 2.00 in USD, which is 40,000 coins either way. Games.Slots.GuardianLions.GuardianLionsGame.Pools says the
--     same; GuardianLionsSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 634 open). No lease: nothing drives a session, each player's own
--     spin does, so game.session_game carries it for the deploy's probe and the admin (GameStatusCoverageTests), and
--     game.cc30_slot_version (V1071) carries it for the admin panel's list of the family (Cc30SlotVersionTests).
--
-- Live: rows of four reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: GRAND (tier 4) of each of the thirteen bet levels, seeded 40,000 coins of the level, fed 100 parts of ten
-- thousand - one per cent, which the recorded trial pool of bId "40" shows: 5,000,050, fifty over its seed, after the one spin
-- of 5,000 the session had played. The coins are Games.Slots.GuardianLions.GuardianLionsGame.Ladder: 25, 50, 75, 125, 250, 500, 750, 1,250, 2,500,
-- 5,000, 7,500, 12,500, 25,000. The pool a session plays for is its own bet level (ICc30Slot.PoolBet;
-- cc30_slot_session.pool_level, V961).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 634, level.key, 4::smallint, 40000::bigint * level.coin, 100
  FROM (VALUES (1::smallint, 25::bigint), (2::smallint, 50::bigint), (3::smallint, 75::bigint),
               (4::smallint, 125::bigint), (5::smallint, 250::bigint), (6::smallint, 500::bigint),
               (7::smallint, 750::bigint), (8::smallint, 1250::bigint), (9::smallint, 2500::bigint),
               (10::smallint, 5000::bigint), (11::smallint, 7500::bigint), (12::smallint, 12500::bigint),
               (13::smallint, 25000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as The Witcher's was (V960).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (634, false, now(), 'migration V1081', 'Su Tu Ho Ve is brought in closed: it opens with game-switch 634 open');

INSERT INTO game.session_game (game_id) VALUES (634);

-- The family's own list of its versions (V1071): the admin panel reads it, never the pool table, because a version need not keep
-- a pool. Cc30SlotVersionTests holds it against Games.Slots.Cc30.Cc30Slots.All.
INSERT INTO game.cc30_slot_version (game_id) VALUES (634);
