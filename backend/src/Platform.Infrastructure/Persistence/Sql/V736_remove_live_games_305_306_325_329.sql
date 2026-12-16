-- Tài Xỉu Live (305), Xóc Đĩa Live (306), Volta S (325) and Xóc Đĩa Jackpot (329) leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2,
-- package 2G; V736, EF 20261221070000): Sunwin-only Live games, no client of Hitclub or Go88 plays them and no host drives them. What a
-- game needs to open a round goes with it:
--   * its switch, and the rows that point at the switch: a maintenance window scheduled for it, its crowd settings;
--   * its lease row: a lease with no switch is a GameHasItsSwitch violation, and a host of the code before this one that loses the
--     row gives the lease up and opens no round.
-- What stays until step 4 drops it: the Live tables' rows of the four (game.live_round, game.live_bet_round, game.live_video_token,
-- game.live_jackpot_start, game.live_sunwin_pop, game.volta_match, game.volta_feed), the CHECKs that admit them, their bot settings, the
-- ledger and its kinds. None of those tables has a foreign key to the switch: a receiver of the code before this one, which still
-- names the four (its applier serves fifteen games), goes on writing their Dealer rows through the relay after this, and the rows of
-- every other game beside them.
--
-- Refused, nothing changed, when one of the four has a betting round not yet settled or voided (open, closed or frozen to void: its
-- stakes in its escrow), a round escrow (73) that holds coins, or a crowd pool (a crowd player whose coins are the game's): those are
-- ended through the ledger first. A house fund of one of them holds an account too: its foreign key refuses the switch's DELETE (23503).

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM game.live_bet_round WHERE game_id IN (305, 306, 325, 329) AND status IN (1, 2, 5)) THEN
        RAISE EXCEPTION 'a betting round of 305, 306, 325 or 329 is still live: settle or void it before their switches go';
    END IF;

    IF EXISTS (
        SELECT 1
          FROM ledger.account AS a
          JOIN game.live_bet_round AS r ON r.id = a.owner_id
         WHERE a.kind = 73 AND r.game_id IN (305, 306, 325, 329) AND a.balance <> 0) THEN
        RAISE EXCEPTION 'a round escrow of 305, 306, 325 or 329 holds coins: it is paid out before their switches go';
    END IF;

    IF EXISTS (SELECT 1 FROM game.crowd_pool WHERE game_id IN (305, 306, 325, 329)) THEN
        RAISE EXCEPTION 'a crowd pool of 305, 306, 325 or 329 exists: its coins are ended through the ledger before their switches go';
    END IF;
END
$$;

DELETE FROM game.maintenance_window WHERE game_id IN (305, 306, 325, 329);

DELETE FROM game.crowd_settings WHERE game_id IN (305, 306, 325, 329);

DELETE FROM game.lease WHERE game_id IN (305, 306, 325, 329);

DELETE FROM game.game_switch WHERE game_id IN (305, 306, 325, 329);
