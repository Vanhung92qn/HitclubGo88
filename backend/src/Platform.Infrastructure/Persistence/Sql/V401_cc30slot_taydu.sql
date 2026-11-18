-- Tây Du (412), the cc30 slot family's version of rows that open (docs/THIET-KE-SLOT-CC30-WAYS.md §4, approved 2026-11-19). V401: the ways
-- lane's own number (V400-V409); stamped again at the hand-over (20261120150000) after the respin lane's Frankenstein (V393,
-- 20261120140000), which reached main first with the stamp this one was written with.
--
-- The family's tables carry it as they are (V280, V283, V390): a session is a paid spin, the picks of Tiệc Bàn Đào and the free spins of
-- Đại Náo Thiên Cung, in that order; it carries nothing from one session to the next. New here, rows only:
--   * its 18 jackpots (MINOR, MAJOR, GRAND of each of its six bets);
--   * its switch CLOSED, served by each player's session.
--
-- Live: rows of three reference tables; no lock a running session holds.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: seeds of 2,500 · 10,000 · 50,000 coins — 25, 100 and 500 total bets (TutorialData9947.json trialJpl: 12,500,000 ·
-- 50,000,000 · 250,000,000 at level 6, a coin of 5,000) — fed MINOR 0.2%, MAJOR 0.5% and GRAND 1% of every paid spin (its trialJpl: +1,000,
-- +2,500, +5,000 a spin of 500,000). A coin is a hundredth of a bet. Games.Slots.TayDu.TayDuGame.Pools says the same; Cc30SlotSchemaTests
-- holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 412, level.key, tier.code, tier.seed_coins * level.coin, tier.bp
  FROM (VALUES (1::smallint, 20::bigint), (2::smallint, 50::bigint), (3::smallint, 100::bigint), (4::smallint, 500::bigint),
               (5::smallint, 1000::bigint), (6::smallint, 5000::bigint)) AS level(key, coin)
 CROSS JOIN (VALUES (2::smallint, 2500::bigint, 20), (3::smallint, 10000::bigint, 50), (4::smallint, 50000::bigint, 100)) AS tier(code, seed_coins, bp);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 412 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (412, false, now(), 'migration V401', 'Tây Du is brought in closed: it opens with game-switch 412 open');

-- Served by each player's own session, as the family's other versions: the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (412);
