-- Hắc Thoại Ngộ Không (621), the second Ktek slot of the Hitclub + Go88 line and the first version of the cc30 wire's short
-- dialect (docs/cong/go88/KHAO-SAT-KTEK.md; docs/cong/go88/THIET-KE-SLOT-NGO-KHONG.md). V1001: ticket 36's own number;
-- EF 20261228201000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283; V1000 widened their bet level to eleven): a session is a
-- paid spin and the free spins and respins it opens, a step is a row, the compaction takes a session over 30 days and keeps
-- its pops. No row of 621 can exist before this.
--
-- New here:
--   * its one jackpot, won by killing all six Yêu Vương ("Thu thập đủ Lục Căn: NỔ HŨ", Sprites/9831_Info_3.png of bundle
--     ktek_slot_9831): a GRAND pool of each of its ELEVEN bet levels, seeded 20,000 coins of the level and fed 1 % of every
--     paid spin's bet. A coin is a fiftieth of a spin (9831_Info_5.png: "Tổng cược = 50 × [Giá xu]"), so the seed is 400 spins
--     of the level: 400,000 at bet level 1 and 400,000,000 at level "b" - exactly what the client's own trial pool starts from
--     (TutorialData9831.json trialJpl, every one of the eleven keys). Games.Slots.NgoKhong.NgoKhongGame.Pools says the same;
--     Cc30SlotSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 621 open). No lease: nothing drives a session, each player's own
--     spin does.
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpot: GRAND (tier 4) of each bet level, seeded 20,000 coins of the level, fed 100 parts of ten thousand.
-- The coins are Games.Slots.NgoKhong.NgoKhongGame.Ladder (9831_Info_5.png: 20 | 40 | 60 | 100 | 200 | 400 | 600 | 1,000 |
-- 2,000 | 10,000 | 20,000), levels 1..9 then "a" (10) and "b" (11).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 621, level.key, 4::smallint, 20000::bigint * level.coin, 100
  FROM (VALUES (1::smallint, 20::bigint), (2::smallint, 40::bigint), (3::smallint, 60::bigint),
               (4::smallint, 100::bigint), (5::smallint, 200::bigint), (6::smallint, 400::bigint),
               (7::smallint, 600::bigint), (8::smallint, 1000::bigint), (9::smallint, 2000::bigint),
               (10::smallint, 10000::bigint), (11::smallint, 20000::bigint)) AS level(key, coin);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as The Witcher's was (V960).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (621, false, now(), 'migration V1001', 'Hac Thoai Ngo Khong is brought in closed: it opens with game-switch 621 open');

INSERT INTO game.session_game (game_id) VALUES (621);
