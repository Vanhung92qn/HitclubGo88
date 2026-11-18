-- Bí Ngô Ma Quái (429), the cc30 slot family's third version (docs/THIET-KE-SLOT-CC30-RESPIN.md §7, approved 2026-11-18). V392: the
-- respin lane's own number; its stamp (20261120112000) follows V391's.
--
-- The family's tables carry it as they are (V280, V283, V390, V391): a session is a paid spin, the respins its Wilds hold and the free
-- spins its moon opens; what a player carries of a bet level (game.cc30_slot_carry) is the level's moon. New here, rows only:
--   * its 10 jackpots (one GRAND a bet, levels 1 to 9 and "a");
--   * its switch CLOSED, served by each player's session.
--
-- Live: rows of three reference tables; no lock a running session holds.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots (R3): a seed of 10,000 line bets (DEFAULT_TRIAL_JACKPOT, Config9801.ts:44-55: 1e8 at level 7, a line bet of 10,000),
-- fed 1% of every paid spin (TutorialData9801.json trialJpl: +1,500 a spin of 150,000). A coin is the line bet, a fifteenth of the
-- total. Games.Slots.BiNgo.BiNgoGame.Pools says the same; Cc30SlotSchemaTests holds the two together.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 429, level.key, 4, 10000 * level.coin, 100
  FROM (VALUES (1::smallint, 100::bigint), (2::smallint, 200::bigint), (3::smallint, 400::bigint), (4::smallint, 1000::bigint),
               (5::smallint, 2000::bigint), (6::smallint, 4000::bigint), (7::smallint, 10000::bigint), (8::smallint, 20000::bigint),
               (9::smallint, 40000::bigint), (10::smallint, 100000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: an operator opens it (game-switch 429 open). No lease: nothing drives a session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (429, false, now(), 'migration V392', 'Bí Ngô Ma Quái is brought in closed: it opens with game-switch 429 open');

-- Served by each player's own session, as Na Tra (V280): the deploy's game probe has no driver and no round to judge.
INSERT INTO game.session_game (game_id) VALUES (429);
