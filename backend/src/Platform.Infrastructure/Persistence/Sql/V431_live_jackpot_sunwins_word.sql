-- Live core lane, live-core-8 (docs/THIET-KE-LIVE.md §5.17): a jackpot pop stands only on a Dealer round Sunwin ITSELF popped
-- (game.live_round.is_jackpot, written once with the result). On 13/11 Xóc Đĩa Live's rules took four alike slot faces for a pop whatever
-- the result; Sunwin popped only when that face's gate won (prod: round 2586621, slot 3,3,3,3 and result 3, is_jackpot false, the jackpot
-- went on growing; round 2586636, slot 1,1,1,1 and result 1, is_jackpot true, the next round back at its seed). The code now asks
-- is_jackpot first (LiveJackpotStore.GatesOf); this migration takes away what the old reading wrote on rounds Sunwin did not pop:
--   - a pop of our table that PAID anything on such a round is not touched: the migration stops, the deploy fails, the lead decides;
--   - a pop of our table that paid nothing (only guests, or nobody, on its gates): removed with its shares — no coin moved (no ledger
--     transfer is written for a pop that paid 0, and its round was never marked paid);
--   - a pop recorded for the history (V430): removed.
DO $$
DECLARE
    paid_on_no_pop bigint;
BEGIN
    SELECT count(*) INTO paid_on_no_pop
      FROM game.live_jackpot_pop AS p
      JOIN game.live_round AS l ON l.game_id = p.game_id AND l.session_id = p.session_id
     WHERE NOT l.is_jackpot AND p.paid > 0;
    IF paid_on_no_pop > 0 THEN
        RAISE EXCEPTION 'V431: % live jackpot pop(s) PAID on a Dealer round Sunwin did not pop: nothing is removed, the lead decides', paid_on_no_pop
            USING ERRCODE = 'GAM02';
    END IF;
END
$$;

DELETE FROM game.live_jackpot_share AS s
 USING game.live_jackpot_pop AS p, game.live_round AS l
 WHERE s.game_id = p.game_id AND s.session_id = p.session_id
   AND l.game_id = p.game_id AND l.session_id = p.session_id
   AND NOT l.is_jackpot AND p.paid = 0;

DELETE FROM game.live_jackpot_pop AS p
 USING game.live_round AS l
 WHERE l.game_id = p.game_id AND l.session_id = p.session_id
   AND NOT l.is_jackpot AND p.paid = 0;

DELETE FROM game.live_sunwin_pop AS s
 USING game.live_round AS l
 WHERE l.game_id = s.game_id AND l.session_id = s.session_id
   AND NOT l.is_jackpot;
