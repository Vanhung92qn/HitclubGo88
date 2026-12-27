-- The Witcher (620), the first Ktek slot of the Hitclub + Go88 line and the third version of the cc30 slot family
-- (docs/cong/go88/KHAO-SAT-KTEK.md; docs/cong/go88/THIET-KE-SLOT-WITCHER.md). V960: chat 35's own number; EF 20261228160000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283): a session is a paid spin and the eight free spins it may
-- open, a step is a row, the compaction takes a session over 30 days and keeps its pops. Cleanup 2C (V732) took the ten Sunwin
-- versions out and left every table standing; nothing of it blocks a new gid, and no row of 620 can exist before this.
--
-- New here:
--   * its one jackpot, "Săn Tiền Thưởng" (Sprites/Info_4.png of bundle ktek_slot_9985): a GRAND pool of each of its five bet
--     levels, seeded 10,000 coins and fed 1 % of every paid spin's bet. A coin is a twentieth of a spin (Config9985.js
--     TOTAL_BET_CREDIT 20), so the seed is 500 spins of the level: 500,000 at bet level 1 and 50,000,000 at level 5 - what the
--     client's own trial pool starts from (Config9985.js DEFAULT_TRIAL_JACKPOT GRAND 5e7). Games.Slots.Witcher.WitcherGame.Pools
--     says the same; Cc30SlotSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 620 open). No lease: nothing drives a session, each player's own
--     spin does.
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpot: GRAND (tier 4) of each bet level, seeded 10,000 coins of the level, fed 100 parts of ten thousand.
-- The coins are Games.Slots.Witcher.WitcherGame.Ladder: 50, 250, 500, 1,500, 5,000.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 620, level.key, 4::smallint, 10000::bigint * level.coin, 100
  FROM (VALUES (1::smallint, 50::bigint), (2::smallint, 250::bigint), (3::smallint, 500::bigint),
               (4::smallint, 1500::bigint), (5::smallint, 5000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as Na Tra's and Ông Đồ's were (V280, V283).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (620, false, now(), 'migration V960', 'The Witcher is brought in closed: it opens with game-switch 620 open');

INSERT INTO game.session_game (game_id) VALUES (620);
