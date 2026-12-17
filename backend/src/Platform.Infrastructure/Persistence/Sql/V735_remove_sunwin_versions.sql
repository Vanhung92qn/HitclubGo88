-- Sunwin's versions of four families leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2F; the lead's V735, EF
-- 20261221060000): Bầu Cua Lộc Thú (16) and Classic (12), Xóc Đĩa Tứ Linh (14) and Classic (9), Lô Đề Nhanh (303) and Aviator Sun
-- Phụng (506). The families stay with the versions the line keeps: Bầu Cua 2012 and 3012, Xóc Đĩa 2009 and 2306, Lô Đề 302 and 2303,
-- Aviator 2506, and the Live versions. What a version needs to open a round goes with it:
--   * its switch, and every row that points at the switch: a maintenance window scheduled for it, its crowd settings, and a row of the
--     card tables', Poker AOF's, Chắn's or Cờ Úp's levers should one name it (with a steer or a rigging naming such an order);
--   * its lease row: a lease with no switch is a GameHasItsSwitch violation, and a host of the code before this one that loses the
--     row gives the lease up and opens no round.
-- What stays until step 4 drops it: the versions' rows in the families' tables (rounds, draws, sessions, rooms, jackpots, settings),
-- their jackpot pools and bot settings.
--
-- Refused, nothing changed, when one of the six has something still open on the ledger:
--   * a round or a draw not yet settled or voided (its stakes still in its escrow): Bầu Cua's, Xóc Đĩa's and Aviator's 1 (open),
--     2 (closed) and 5 (frozen to be refunded); Lô Đề's 1 and 2;
--   * a crowd pool (a crowd player whose coins are the game's) or a house fund (a ledger account of the game's).

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM game.baucua_round WHERE game_id IN (12, 16) AND status IN (1, 2, 5))
       OR EXISTS (SELECT 1 FROM game.xocdia_round WHERE game_id IN (9, 14) AND status IN (1, 2, 5))
       OR EXISTS (SELECT 1 FROM game.aviator_round WHERE game_id = 506 AND status IN (1, 2, 5))
       OR EXISTS (SELECT 1 FROM game.lode_draw WHERE game_id = 303 AND status IN (1, 2)) THEN
        RAISE EXCEPTION 'a round or draw of 16, 12, 14, 9, 303 or 506 is still live: settle or void it before their switches go';
    END IF;

    IF EXISTS (SELECT 1 FROM game.crowd_pool WHERE game_id IN (9, 12, 14, 16, 303, 506)) THEN
        RAISE EXCEPTION 'a crowd pool of 16, 12, 14, 9, 303 or 506 exists: its coins are ended through the ledger before their switches go';
    END IF;

    IF EXISTS (SELECT 1 FROM game.house_fund WHERE game_id IN (9, 12, 14, 16, 303, 506)) THEN
        RAISE EXCEPTION 'a house fund of 16, 12, 14, 9, 303 or 506 exists: its account is ended through the ledger before their switches go';
    END IF;
END
$$;

DELETE FROM game.chan_steer
 WHERE order_id IN (SELECT id FROM game.chan_hand_order WHERE game_id IN (9, 12, 14, 16, 303, 506));

DELETE FROM game.coup_rigging
 WHERE order_id IN (SELECT id FROM game.coup_arrangement_order WHERE game_id IN (9, 12, 14, 16, 303, 506));

DELETE FROM game.maintenance_window WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.crowd_settings WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.card_game WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.poker_bot_settings WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.poker_deal_bias WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.poker_hole_order WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.chan_settings WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.chan_hand_order WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.coup_bot_settings WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.coup_bias WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.coup_arrangement_order WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.coup_void_order WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.lease WHERE game_id IN (9, 12, 14, 16, 303, 506);

DELETE FROM game.game_switch WHERE game_id IN (9, 12, 14, 16, 303, 506);
