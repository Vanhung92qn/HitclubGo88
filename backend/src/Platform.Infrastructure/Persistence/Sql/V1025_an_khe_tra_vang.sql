-- Ăn Khế Trả Vàng (624), the second Ktek slot of the Hitclub + Go88 line and the fourth version of the cc30 slot family
-- (docs/cong/go88/KHAO-SAT-KTEK.md section 6.1; docs/cong/go88/THIET-KE-SLOT-AN-KHE-TRA-VANG.md). V1025: ticket 40's own
-- number; EF 20261229000000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963): a session is a paid spin and whatever it
-- opens - the free game of three birds, or the mini game of twelve coins - and a step is a row. Nothing new in any table.
--
-- New here:
--   * its four jackpots, "Chim Thần Nhả Ngọc" (Sprites/9998_Info_1.png of bundle ktek_slot_9998): a pool of each tier at each of
--     its five bet levels, twenty in all. Unlike the Witcher (V961), this version's client reads a key PER BET: Jackpot9998b.js
--     renderJackpot builds "AKTV_JP_<totalBet/250>_<TIER>", so each of the five bets carries its own four numbers, and the lobby
--     agrees - kts_9998's tabs read AKTV_JP_4_GRAND (bet 1,000), AKTV_JP_20_GRAND (5,000) and AKTV_JP_400_GRAND (100,000).
--     The seeds are the client's own trial numbers over the coin of the level (Config9998b.js:134-193 DEFAULT_TRIAL_JACKPOT,
--     keyed by that same totalBet/250): 200 coins of Mini, 600 of Minor, 5,000 of Major and 100,000 of Grand, the same number of
--     coins at every level - which is what holds the return at 95 % whatever a spin stakes. The shares feed two parts in a
--     hundred of the bet back through the pools. Games.Slots.AnKheTraVang.AnKheTraVangGame.Pools says the same;
--     Cc30SlotSchemaTests holds the two together;
--   * its switch, CLOSED: an operator opens it (game-switch 624 open). No lease: nothing drives a session, each player's own
--     spin does.
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: the four tiers of each of the five bet levels, each seeded so many coins of its own level and fed its own share.
-- The coins are Games.Slots.AnKheTraVang.AnKheTraVangGame.Ladder: 10, 40, 200, 1,000 and 4,000. A spin is 25 coins
-- (9998_Info_4.png), so the five bets are 250, 1,000, 5,000, 25,000 and 100,000.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.cc30_slot_pool (game_id, bet_level, tier, seed, contribution_bp)
SELECT 624, level.key, tier.id, tier.seed_coins * level.coin, tier.contribution_bp
  FROM (VALUES (1::smallint, 10::bigint), (2::smallint, 40::bigint), (3::smallint, 200::bigint),
               (4::smallint, 1000::bigint), (5::smallint, 4000::bigint)) AS level(key, coin)
 CROSS JOIN (VALUES (1::smallint, 200::bigint, 2), (2::smallint, 600::bigint, 8),
                    (3::smallint, 5000::bigint, 30), (4::smallint, 100000::bigint, 160)) AS tier(id, seed_coins, contribution_bp);

-- What that comes to, so a reader can check the twenty rows against the client without doing the arithmetic:
--   bet 250     (key AKTV_JP_1_...):       2,000 /       6,000 /      50,000 /   1,000,000
--   bet 1,000   (key AKTV_JP_4_...):       8,000 /      24,000 /     200,000 /   4,000,000
--   bet 5,000   (key AKTV_JP_20_...):     40,000 /     120,000 /   1,000,000 /  20,000,000
--   bet 25,000  (key AKTV_JP_100_...):    200,000 /     600,000 /   5,000,000 / 100,000,000
--   bet 100,000 (key AKTV_JP_400_...):    800,000 /   2,400,000 /  20,000,000 / 400,000,000
-- Every one of them is a line of Config9998b.js:134-193, and the last is the 400,000,000 the vendor's own server paid in the
-- recorded session (_frompack/TutorialData9998b.json, jackpotId "AKTV_JP_400_GRAND", jackpot 400,000,600 - the seed plus the
-- 600 the pool had taken in since it was last won).

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session: the deploy's game probe has no driver and no round to
-- judge, as Na Tra's, Ông Đồ's and the Witcher's were (V280, V283, V960).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (624, false, now(), 'migration V1025', 'Ăn Khế Trả Vàng is brought in closed: it opens with game-switch 624 open');

INSERT INTO game.session_game (game_id) VALUES (624);
