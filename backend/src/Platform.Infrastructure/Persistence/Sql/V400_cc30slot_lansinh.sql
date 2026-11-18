-- Lân Sinh Phú Quý (330), the cc30 slot family's fourth version (docs/THIET-KE-SLOT-CC30-WAYS.md §3, approved 2026-11-19). V400: the
-- ways lane's own number (V400-V409); its stamp (20261120130000) sorts after main's newest when written (20261120112000, Bí Ngô's
-- V392) and is stamped again at the hand-over if main has moved on.
--
-- The family's tables carry it as they are (V280, V283, V390, V391): a session is a paid spin, the free spins it opens and the picks of
-- Lì Xì Phát Lộc, which may come between them; what a player carries of a bet level (game.cc30_slot_carry) is the Wilds its Lân
-- gathered. New here, rows only:
--   * its 40 jackpots (MINI, MINOR, MAJOR, GRAND of each of its ten bets, levels 1 to 9 and "a");
--   * its switch CLOSED, served by each player's session.
--
-- Live: rows of three reference tables; no lock a running session holds.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: seeds of 1,000 · 2,000 · 10,000 · 20,000 coins (DEFAULT_TRIAL_JACKPOT, Config9738.ts:41-82: 1e6 · 2e6 · 1e7 · 2e7 at
-- level 5, a coin of 1,000), fed MAJOR 0.3% and GRAND 0.5% of every paid spin, MINI and MINOR nothing (TutorialData9738.json trialJpl:
-- +60 and +100 a spin of 20,000). A coin is a twentieth of a bet. Games.Slots.LanSinh.LanSinhGame.Pools says the same;
-- Cc30SlotSchemaTests holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 330, level.key, tier.code, tier.seed_coins * level.coin, tier.bp
  FROM (VALUES (1::smallint, 50::bigint), (2::smallint, 100::bigint), (3::smallint, 250::bigint), (4::smallint, 500::bigint),
               (5::smallint, 1000::bigint), (6::smallint, 2500::bigint), (7::smallint, 5000::bigint), (8::smallint, 10000::bigint),
               (9::smallint, 25000::bigint), (10::smallint, 50000::bigint)) AS level(key, coin)
 CROSS JOIN (VALUES (1::smallint, 1000::bigint, 0), (2::smallint, 2000::bigint, 0),
                    (3::smallint, 10000::bigint, 30), (4::smallint, 20000::bigint, 50)) AS tier(code, seed_coins, bp);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 330 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (330, false, now(), 'migration V400', 'Lân Sinh Phú Quý is brought in closed: it opens with game-switch 330 open');

-- Served by each player's own session, as the family's other versions: the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (330);
