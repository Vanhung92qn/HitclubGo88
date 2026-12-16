-- Poker AOF (426), Keno (415) and Xì Dách Hoàng Gia (422) leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2D; the lead's
-- V733, EF 20261221040000): no client of Hitclub or Go88 plays them and no host drives them. What a game needs to open a round goes
-- with it:
--   * its switch, and every row that points at the switch: a maintenance window scheduled for it, its crowd settings, Poker AOF's
--     levers (bot settings, deal bias, hole-card orders) and a row of the card tables', Chắn's or Cờ Úp's levers, should one name
--     these games;
--   * a Chắn round's steer or a Cờ Úp round's rigging that names one of those orders: the order goes, and so does the row naming it;
--   * its lease row: a lease with no switch is a GameHasItsSwitch violation, and a host of the code before this one that loses the
--     row gives the lease up and opens no round.
-- What stays until step 4 drops it: the games' tables of rounds, seats, tickets and admin rows (game.keno_*, game.poker_*, 422's
-- rows of game.xidach_*), their ledger accounts and kinds (KenoRound 21, PokerHand 27, PokerSeat 31; KenoRoundEscrow 64,
-- PokerSeatStack 69). Xì Dách's tables keep serving 2422.
--
-- Refused, nothing changed, while one of the three holds coins — a Keno round's escrow (64), a Poker AOF seat's stack (69) or the
-- escrow (66) of a 422 round — or has a crowd pool (a crowd player whose coins are the game's) or a house fund (a ledger account of
-- the game's): those are ended through the ledger first.

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM ledger.account WHERE kind IN (64, 69) AND balance <> 0) THEN
        RAISE EXCEPTION 'a Keno 415 round escrow or a Poker AOF 426 seat stack holds coins: pay them out before their switches go';
    END IF;

    IF EXISTS (
        SELECT 1
          FROM ledger.account AS a
          JOIN game.xidach_round AS r ON r.id = a.owner_id
         WHERE a.kind = 66 AND r.game_id = 422 AND a.balance <> 0) THEN
        RAISE EXCEPTION 'a Xi Dach Hoang Gia 422 round escrow holds coins: pay it out before its switch goes';
    END IF;

    IF EXISTS (SELECT 1 FROM game.crowd_pool WHERE game_id IN (415, 422, 426)) THEN
        RAISE EXCEPTION 'a crowd pool of 426, 415 or 422 exists: its coins are ended through the ledger before their switches go';
    END IF;

    IF EXISTS (SELECT 1 FROM game.house_fund WHERE game_id IN (415, 422, 426)) THEN
        RAISE EXCEPTION 'a house fund of 426, 415 or 422 exists: its account is ended through the ledger before their switches go';
    END IF;
END
$$;

DELETE FROM game.chan_steer
 WHERE order_id IN (SELECT id FROM game.chan_hand_order WHERE game_id IN (415, 422, 426));

DELETE FROM game.coup_rigging
 WHERE order_id IN (SELECT id FROM game.coup_arrangement_order WHERE game_id IN (415, 422, 426));

DELETE FROM game.maintenance_window WHERE game_id IN (415, 422, 426);

DELETE FROM game.crowd_settings WHERE game_id IN (415, 422, 426);

DELETE FROM game.card_game WHERE game_id IN (415, 422, 426);

DELETE FROM game.poker_bot_settings WHERE game_id IN (415, 422, 426);

DELETE FROM game.poker_deal_bias WHERE game_id IN (415, 422, 426);

DELETE FROM game.poker_hole_order WHERE game_id IN (415, 422, 426);

DELETE FROM game.chan_settings WHERE game_id IN (415, 422, 426);

DELETE FROM game.chan_hand_order WHERE game_id IN (415, 422, 426);

DELETE FROM game.coup_bot_settings WHERE game_id IN (415, 422, 426);

DELETE FROM game.coup_bias WHERE game_id IN (415, 422, 426);

DELETE FROM game.coup_arrangement_order WHERE game_id IN (415, 422, 426);

DELETE FROM game.coup_void_order WHERE game_id IN (415, 422, 426);

DELETE FROM game.lease WHERE game_id IN (415, 422, 426);

DELETE FROM game.game_switch WHERE game_id IN (415, 422, 426);
