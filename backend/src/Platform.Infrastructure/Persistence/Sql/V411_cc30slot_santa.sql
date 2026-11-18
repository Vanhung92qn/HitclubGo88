-- Santa Hậu Đậu (431, service "9780"), the cascade lane's second cc30 slot version (docs/THIET-KE-SLOT-CC30-CASCADE.md §8, approved
-- 2026-11-19). V411: the cascade lane's own number (V410-V419); its stamp (20261120140000) sorts after main's newest when written
-- (20261120130000, Cc30SlotLanSinh) and is stamped again at the hand-over if main has moved on.
--
-- The family's tables carry it as they are (V280, V283, V390, V391): a session is a paid spin - or a bought free game, the bet's extra
-- level 1 at 100 total bets - and its chain of later steps, each tumble one rg and each free spin one fg; a step that pays is its own
-- ledger transaction, as every later step of the family. It carries nothing between sessions: no game.cc30_slot_carry row is ever
-- written for it. New here, rows only:
--   * its 10 jackpots (one GRAND a bet, levels 1 to 9 and "a");
--   * its switch CLOSED, served by each player's session.
--
-- Live: rows of three reference tables; no lock a running session holds.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (C4, SA2): a seed of 500 total bets - 10,000 coins, a coin a twentieth of the total (DEFAULT_TRIAL_JACKPOT,
-- Config9780.ts:41-52: 5,000,000 at level 4, a coin of 500), fed 1% of every paid spin, a bought free game's price among them
-- (TutorialData9780.json trialJpl at level 4: +100 a spin of 10,000). Games.Slots.Santa.SantaGame.Pools says the same;
-- Cc30SlotSchemaTests holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 431, level.key, 4, 10000 * level.coin, 100
  FROM (VALUES (1::smallint, 50::bigint), (2::smallint, 100::bigint), (3::smallint, 250::bigint), (4::smallint, 500::bigint),
               (5::smallint, 1000::bigint), (6::smallint, 2500::bigint), (7::smallint, 5000::bigint), (8::smallint, 10000::bigint),
               (9::smallint, 25000::bigint), (10::smallint, 50000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 431 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (431, false, now(), 'migration V411', 'Santa Hậu Đậu is brought in closed: it opens with game-switch 431 open');

-- Served by each player's own session, as the family's other versions: the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (431);
