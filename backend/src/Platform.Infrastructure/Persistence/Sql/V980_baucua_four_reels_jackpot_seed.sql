-- Bầu Cua 2012's jackpot starts again at 50,000,000 (the owner's ticket of 2026-12-26; V640 brought the classic's 5,000,000). The
-- generation-B lobby's jackpot table hides Bầu Cua's line while its pool is under 50,000,000 (JackpotContent.ts, `min` of
-- configJackpotsNode). The pool keeps what it holds above that; its 650 ten-thousandths of a round's stakes and no cap stay.
--
-- The pool is a number shown beside the game, not money (V031): no ledger account moves. No trigger is on game.jackpot_pool; a round's
-- close reads the row FOR UPDATE (JackpotStore), so this update and a close beside it take turns on the row. V049 and V577 did the same.

UPDATE game.jackpot_pool
   SET seed = 50000000, amount = GREATEST(amount, 50000000), updated_at = clock_timestamp()
 WHERE game_id = 2012;
