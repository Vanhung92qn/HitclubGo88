-- Lộc Mã Như Ý (333), the cc30 slot family's tenth version (docs/THIET-KE-LOC-MA-NHU-Y.md, approved 2026-11-20). V420: the lane's own number;
-- its stamp (20261121100000) follows main's newest when the lead assigned it (20261120170000, V394 Momotaro).
--
-- The family's tables carry it as they are (V280, V283, V390, V391): a session is a paid spin and the free spins its two Scatters open. Each
-- bet level's board — the Horses that walk from one paid spin to the next — is a row of game.cc30_slot_carry (V283), written in the paid
-- spin's transaction. New here, rows only:
--   * its 10 jackpots (one GRAND a bet, levels 1 to 9 and "a");
--   * its switch CLOSED, served by each player's session.
--
-- Live: rows of three reference tables; no lock a running session holds.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (Q3): a seed of 500 total bets (DEFAULT_TRIAL_JACKPOT, LM:r001/GameConfig9756.ts:96-108: 5e5 … 5e8), fed 1% of every paid
-- spin (the client's tutorial: 7_GRAND 50,001,000 after a spin of 100,000). A coin is the line bet, a twentieth of the total.
-- Games.Slots.LocMaNhuY.LocMaNhuYGame.Pools says the same; Cc30SlotSchemaTests holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 333, level.key, 4, 10000 * level.coin, 100
  FROM (VALUES (1::smallint, 50::bigint), (2::smallint, 100::bigint), (3::smallint, 250::bigint), (4::smallint, 500::bigint),
               (5::smallint, 1000::bigint), (6::smallint, 2500::bigint), (7::smallint, 5000::bigint), (8::smallint, 10000::bigint),
               (9::smallint, 25000::bigint), (10::smallint, 50000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 333 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (333, false, now(), 'migration V420', 'Lộc Mã Như Ý is brought in closed: it opens with game-switch 333 open');

-- Served by each player's own session, as Na Tra (V280): the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (333);
