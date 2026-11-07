-- Sun Rong (gid 501): the jackpot pool's numbers, the owner's of 2026-11-08 (docs/THIET-KE-SUN-RONG.md section 10). The pool grew too
-- fast on its first two days: seed 50,000,000 and 650 basis points of every round's stakes - the virtual table's are nearly all of
-- them - came to about 1,790,000 a round, 4,786,089,150 at the first pop. Now: seed 10,000,000, 100 basis points of every round's
-- stakes (still the players' and the virtual table's: the pool shows a table that plays), no cap; the pool starts again at the new
-- seed.
--
-- The pool is a number shown beside the game, not money (V031): no ledger account moves. A round's close reads the row FOR UPDATE
-- (JackpotStore), so this update and a close running beside it take turns on the row: whichever comes second sees the other's
-- amount, none is lost. A pop decided already keeps its amount and its shares (game.jackpot_pop, game.jackpot_share): what its round
-- pays at the settlement is there, not here. Data only, one row: no lock a running round holds for long.
UPDATE game.jackpot_pool
   SET seed = 10000000, contribution_bps = 100, cap = NULL, amount = 10000000, updated_at = clock_timestamp()
 WHERE game_id = 501;
