-- Sun Rồng (501), Kỳ Lân (508) and Xèng (404) leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2A; the lead's V730, EF
-- 20261221010000): no client of Hitclub or Go88 plays them and no host drives them. What a game needs to open a round goes with it:
--   * its switch, and the rows that point at the switch: a maintenance window scheduled for it, its crowd settings;
--   * its lease row: a lease with no switch is a GameHasItsSwitch violation, and a host of the code before this one that loses the
--     row gives the lease up and opens no round.
-- What stays until step 4 drops it: the games' tables of rounds, bets and admin rows, their ledger accounts and reference kinds.
--
-- Refused, nothing changed, when one of the three has a round not yet settled or voided (its stakes still in its escrow), or a crowd
-- pool (a crowd player whose coins are the game's): those are ended through the ledger first.

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM game.sunrong_round WHERE game_id = 501 AND status IN (1, 2, 5))
       OR EXISTS (SELECT 1 FROM game.qilin_round WHERE game_id = 508 AND status IN (1, 2, 5))
       OR EXISTS (SELECT 1 FROM game.xeng_round WHERE game_id = 404 AND status IN (1, 2, 5)) THEN
        RAISE EXCEPTION 'a round of 501, 508 or 404 is still live: settle or void it before their switches go';
    END IF;

    IF EXISTS (SELECT 1 FROM game.crowd_pool WHERE game_id IN (404, 501, 508)) THEN
        RAISE EXCEPTION 'a crowd pool of 501, 508 or 404 exists: its coins are ended through the ledger before their switches go';
    END IF;
END
$$;

DELETE FROM game.maintenance_window WHERE game_id IN (404, 501, 508);

DELETE FROM game.crowd_settings WHERE game_id IN (404, 501, 508);

DELETE FROM game.lease WHERE game_id IN (404, 501, 508);

DELETE FROM game.game_switch WHERE game_id IN (404, 501, 508);
