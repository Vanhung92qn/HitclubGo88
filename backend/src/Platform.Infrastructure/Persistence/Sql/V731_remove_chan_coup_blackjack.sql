-- Chắn (408), Cờ Úp (402) and Blackjack (13) leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2B; the lead's V731, EF
-- 20261221020000): no client of Hitclub or Go88 plays them and no host drives them. What a game needs to open a round goes with it:
--   * its switch, and every row that points at the switch: a maintenance window scheduled for it, its crowd settings, its levers
--     (Chắn's settings and hand orders; Cờ Úp's bot settings, bias, arrangement and void orders) and a row of the card tables' or
--     Poker AOF's levers, should one name these games;
--   * a Chắn round's steer or a Cờ Úp round's rigging that names one of those orders: the order goes, and so does the row naming it;
--   * its lease row: a lease with no switch is a GameHasItsSwitch violation, and a host of the code before this one that loses the
--     row gives the lease up and opens no round.
-- What stays until step 4 drops it: the games' tables of rounds, seats, moves and admin rows, their ledger accounts and reference kinds.
--
-- Refused, nothing changed, when one of the three has a round not yet settled or voided (its stakes still in its escrow), a crowd
-- pool (a crowd player whose coins are the game's) or a house fund (a ledger account of the game's): those are ended through the
-- ledger first. Live is: Chắn 1 (playing); Cờ Úp 1 (played) and 2 (ended, not settled); Blackjack all but 6 (settled) and 8 (voided).

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM game.chan_round WHERE game_id = 408 AND status = 1)
       OR EXISTS (SELECT 1 FROM game.coup_round WHERE game_id = 402 AND status IN (1, 2))
       OR EXISTS (SELECT 1 FROM game.blackjack_round WHERE game_id = 13 AND status NOT IN (6, 8)) THEN
        RAISE EXCEPTION 'a round of 408, 402 or 13 is still live: settle or void it before their switches go';
    END IF;

    IF EXISTS (SELECT 1 FROM game.crowd_pool WHERE game_id IN (13, 402, 408)) THEN
        RAISE EXCEPTION 'a crowd pool of 408, 402 or 13 exists: its coins are ended through the ledger before their switches go';
    END IF;

    IF EXISTS (SELECT 1 FROM game.house_fund WHERE game_id IN (13, 402, 408)) THEN
        RAISE EXCEPTION 'a house fund of 408, 402 or 13 exists: its account is ended through the ledger before their switches go';
    END IF;
END
$$;

DELETE FROM game.chan_steer
 WHERE order_id IN (SELECT id FROM game.chan_hand_order WHERE game_id IN (13, 402, 408));

DELETE FROM game.coup_rigging
 WHERE order_id IN (SELECT id FROM game.coup_arrangement_order WHERE game_id IN (13, 402, 408));

DELETE FROM game.maintenance_window WHERE game_id IN (13, 402, 408);

DELETE FROM game.crowd_settings WHERE game_id IN (13, 402, 408);

DELETE FROM game.card_game WHERE game_id IN (13, 402, 408);

DELETE FROM game.poker_bot_settings WHERE game_id IN (13, 402, 408);

DELETE FROM game.poker_deal_bias WHERE game_id IN (13, 402, 408);

DELETE FROM game.poker_hole_order WHERE game_id IN (13, 402, 408);

DELETE FROM game.chan_settings WHERE game_id IN (13, 402, 408);

DELETE FROM game.chan_hand_order WHERE game_id IN (13, 402, 408);

DELETE FROM game.coup_bot_settings WHERE game_id IN (13, 402, 408);

DELETE FROM game.coup_bias WHERE game_id IN (13, 402, 408);

DELETE FROM game.coup_arrangement_order WHERE game_id IN (13, 402, 408);

DELETE FROM game.coup_void_order WHERE game_id IN (13, 402, 408);

DELETE FROM game.lease WHERE game_id IN (13, 402, 408);

DELETE FROM game.game_switch WHERE game_id IN (13, 402, 408);
