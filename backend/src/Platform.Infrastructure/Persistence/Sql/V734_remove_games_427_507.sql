-- Roulette 3D (427) and Rồng Hổ on the Dual socket (507) leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2E; the
-- lead's V734, EF 20261221050000): no client of Hitclub or Go88 plays them and no host drives them. What a game needs to open a round
-- goes with it:
--   * its switch, and every row that points at the switch: a maintenance window scheduled for it, its crowd settings, a row of the
--     card tables', Poker's, Chắn's or Cờ Úp's levers, should one name these games;
--   * a Chắn round's steer or a Cờ Úp round's rigging that names one of those orders: the order goes, and so does the row naming it;
--   * its lease row: a lease with no switch is a GameHasItsSwitch violation, and a host of the code before this one that loses the
--     row gives the lease up and opens no round.
-- What stays: Roulette's tables of rounds, bets and admin rows (game.roulette_*), its ledger accounts and kinds (RouletteRound 17,
-- RouletteRoundEscrow 60), until step 4 drops them; Rồng Hổ's round store, its tables (game.rongho_*) and its reconciliation and
-- compaction, which a later version of the family takes under its own gid; both games' jackpot pools and bot rows, until step 4.
--
-- Refused, nothing changed, while one of the two holds coins — a Roulette round's escrow (60) or a Rồng Hổ round's (25) — while a
-- Rồng Hổ round is still open, closed or voiding (its store stays, and no host would end it), or while one of them has a crowd pool (a
-- crowd player whose coins are the game's) or a house fund (a ledger account of the game's): those are ended first.

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM ledger.account WHERE kind IN (25, 60) AND balance <> 0) THEN
        RAISE EXCEPTION 'a Roulette 427 or Rong Ho 507 round escrow holds coins: pay it out before their switches go';
    END IF;

    IF EXISTS (SELECT 1 FROM game.rongho_round WHERE game_id = 507 AND status IN (1, 2, 5)) THEN
        RAISE EXCEPTION 'a Rong Ho 507 round is not ended: settle or void it before its switch goes';
    END IF;

    IF EXISTS (SELECT 1 FROM game.crowd_pool WHERE game_id IN (427, 507)) THEN
        RAISE EXCEPTION 'a crowd pool of 427 or 507 exists: its coins are ended through the ledger before their switches go';
    END IF;

    IF EXISTS (SELECT 1 FROM game.house_fund WHERE game_id IN (427, 507)) THEN
        RAISE EXCEPTION 'a house fund of 427 or 507 exists: its account is ended through the ledger before their switches go';
    END IF;
END
$$;

DELETE FROM game.chan_steer
 WHERE order_id IN (SELECT id FROM game.chan_hand_order WHERE game_id IN (427, 507));

DELETE FROM game.coup_rigging
 WHERE order_id IN (SELECT id FROM game.coup_arrangement_order WHERE game_id IN (427, 507));

DELETE FROM game.maintenance_window WHERE game_id IN (427, 507);

DELETE FROM game.crowd_settings WHERE game_id IN (427, 507);

DELETE FROM game.card_game WHERE game_id IN (427, 507);

DELETE FROM game.poker_bot_settings WHERE game_id IN (427, 507);

DELETE FROM game.poker_deal_bias WHERE game_id IN (427, 507);

DELETE FROM game.poker_hole_order WHERE game_id IN (427, 507);

DELETE FROM game.chan_settings WHERE game_id IN (427, 507);

DELETE FROM game.chan_hand_order WHERE game_id IN (427, 507);

DELETE FROM game.coup_bot_settings WHERE game_id IN (427, 507);

DELETE FROM game.coup_bias WHERE game_id IN (427, 507);

DELETE FROM game.coup_arrangement_order WHERE game_id IN (427, 507);

DELETE FROM game.coup_void_order WHERE game_id IN (427, 507);

DELETE FROM game.lease WHERE game_id IN (427, 507);

DELETE FROM game.game_switch WHERE game_id IN (427, 507);
