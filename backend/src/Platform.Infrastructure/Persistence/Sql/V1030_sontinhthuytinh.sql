-- Sơn Tinh Thuỷ Tinh (625), the second Ktek slot of the Hitclub + Go88 line and the fourth version of the cc30 slot family
-- (docs/cong/go88/HOP-DONG-SON-TINH-THUY-TINH.md; docs/cong/go88/THIET-KE-SLOT-SON-TINH-THUY-TINH.md). V1030: chat 41's own
-- number; EF 20261229010000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963): a session is a paid spin with the free
-- spins and the chests it opens, a step is a row, the compaction takes a session over 30 days and keeps its pops. No new account
-- kind and no new reference kind: the family's (67, 25) serve it. No row of 625 can exist before this.
--
-- New here:
--   * its one jackpot, "HŨ XU": a GRAND pool at EACH of its six bet levels — the client reads a key a level, the level's coin in
--     it (STTT_JACKPOT_25 … STTT_JACKPOT_25000: T537/Jackpot9999b.js:25, and the three the lobby's bet tabs name) — seeded 10,000
--     coins of the level and fed 1 % of every paid spin's bet. A coin is a twentieth of a spin (twenty fixed lines, one coin
--     each), so the seed is 500 spins of the level: 250,000 at bet level 1 and 250,000,000 at level 6 — exactly what the client's
--     own trial pools start from (Config9999b.js:131-138 DEFAULT_TRIAL_JACKPOT) and what the recorded frames carry
--     (TutorialData9999b.json trialJpl). Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhGame.Pools says the same;
--     Cc30SlotSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 625 open). No lease: nothing drives a session, each player's own spin
--     does.
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction, no DDL at all.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpot: GRAND (tier 4) at every bet level, seeded 10,000 coins of the level, fed 100 parts of ten thousand.
-- The coins are Games.Slots.SonTinhThuyTinh.SonTinhThuyTinhGame.Ladder: 25, 50, 250, 500, 2,500, 25,000.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 625, level.key, 4::smallint, 10000::bigint * level.coin, 100
  FROM (VALUES (1::smallint, 25::bigint), (2::smallint, 50::bigint), (3::smallint, 250::bigint),
               (4::smallint, 500::bigint), (5::smallint, 2500::bigint), (6::smallint, 25000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as Na Tra's, Ông Đồ's and The Witcher's were (V280, V283, V960).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (625, false, now(), 'migration V1030', 'Sơn Tinh Thuỷ Tinh is brought in closed: it opens with game-switch 625 open');

INSERT INTO game.session_game (game_id) VALUES (625);
