-- Thỏ Ngố — "Bánh Vàng Của Thỏ Ngố" (632), the second Ktek slot v3 of the Hitclub + Go88 line and the fifth version of the
-- cc30 slot family (docs/cong/go88/THIET-KE-SLOT-THO-NGO.md, docs/cong/go88/HOP-DONG-THO-NGO.md). V1065: chat 48's own
-- number; EF 20261229080000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963, V1000): a session is a paid spin and
-- the six free spins it may open, a step is a row, the compaction takes a session over 30 days and keeps its pops. The gift
-- boxes a player carries between sessions ride in game.cc30_slot_carry (V963), one row a bet level, which needs nothing new
-- either. Nothing is created here; no row of 632 can exist before this, because its switch does not exist yet.
--
-- New here:
--   * its jackpot, one GRAND at EVERY bet level, as Nhịp Điệu Sân Cỏ's (V1060) and unlike The Witcher's single pool (V961).
--     Its client reads ten keys, 9697_1_GRAND to 9697_a_GRAND, and its own trial figures are 12,500 coins of each level to
--     the coin (GameConfig9697.ts DEFAULT_TRIAL_JACKPOT.VND: 500,000 at level 1 … 500,000,000 at level 10). A coin is a
--     twenty-fifth of a spin (9697_Info_7.png, "Tổng cược = 25 x Mức cược"), so the seed is 500 spins of the level. The
--     recorded session proves both the seed and the share: nine of its ten trialJpl figures sit exactly on the seed while
--     9697_7_GRAND reads 50,001,000 — the 50,000,000 seed and 1 % of the one 100,000 spin that had been played.
--     Games.Slots.ThoNgo.ThoNgoGame.Pools says the same; ThoNgoSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 632 open). No lease: nothing drives a session, each player's own
--     spin does, so game.session_game carries it for the deploy's probe and the admin (GameStatusCoverageTests).
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: GRAND (tier 4) of each of the ten bet levels, seeded 12,500 coins of the level, fed 100 parts of ten
-- thousand. The coins are Games.Slots.ThoNgo.ThoNgoGame.Ladder: 40, 80, 200, 400, 800, 2,000, 4,000, 8,000, 20,000, 40,000.
-- The pool a session plays for is its own bet level (ICc30Slot.PoolBet; cc30_slot_session.pool_level, V961).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 632, level.key, 4::smallint, 12500::bigint * level.coin, 100
  FROM (VALUES (1::smallint, 40::bigint), (2::smallint, 80::bigint), (3::smallint, 200::bigint),
               (4::smallint, 400::bigint), (5::smallint, 800::bigint), (6::smallint, 2000::bigint),
               (7::smallint, 4000::bigint), (8::smallint, 8000::bigint), (9::smallint, 20000::bigint),
               (10::smallint, 40000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round
-- to judge, as Nhịp Điệu Sân Cỏ's had none (V1060).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (632, false, now(), 'migration V1065', 'Thỏ Ngố is brought in closed: it opens with game-switch 632 open');

INSERT INTO game.session_game (game_id) VALUES (632);
