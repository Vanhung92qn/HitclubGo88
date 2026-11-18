-- Momotaro (432), the cc30 slot family's fifth version on the respin lane (docs/THIET-KE-SLOT-CC30-RESPIN.md §9, approved 2026-11-18). V394: the
-- respin lane's own number; its stamp (20261120141000) follows V393's.
--
-- The family's tables carry it as they are (V280, V283, V390, V391): a session is a paid spin, the dog's respin and the free spins against the
-- Oni King its bar opens; what a player carries of a bet level (game.cc30_slot_carry) is the level's Oni bar. New here, rows only:
--   * its 10 jackpots (one GRAND a bet, levels 1 to 9 and "a");
--   * its switch CLOSED, served by each player's session.
--
-- Live: rows of three reference tables; no lock a running session holds.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (R3): a seed of 800 total bets (DEFAULT_TRIAL_JACKPOT, Config9812.ts:41-52: 8e5 … 8e8), fed 1% of every paid spin
-- (TutorialData9812VND.json trialJpl: 400,000,000 to 400,005,000 at a spin of 500,000). A coin is the line bet, a twenty-fifth of the total.
-- Games.Slots.Momotaro.MomotaroGame.Pools says the same; Cc30SlotSchemaTests holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 432, level.key, 4, 20000 * level.coin, 100
  FROM (VALUES (1::smallint, 40::bigint), (2::smallint, 80::bigint), (3::smallint, 200::bigint), (4::smallint, 400::bigint),
               (5::smallint, 800::bigint), (6::smallint, 2000::bigint), (7::smallint, 4000::bigint), (8::smallint, 8000::bigint),
               (9::smallint, 20000::bigint), (10::smallint, 40000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 432 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (432, false, now(), 'migration V394', 'Momotaro is brought in closed: it opens with game-switch 432 open');

-- Served by each player's own session, as Na Tra (V280): the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (432);
