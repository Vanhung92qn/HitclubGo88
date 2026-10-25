-- Owner's Bầu Cua jackpot pool config (2026-10-26): Lộc Thú (gid 16) seed 50,000,000, cap unlimited; Bầu Cua thường
-- (gid 12) seed 5,000,000, cap unlimited. The pool amount is kept at least the new seed (CHECK ck_jackpot_pool_amount:
-- amount >= seed). cap NULL = no ceiling. A data UPDATE only — no schema change, no lock a running round holds. V049.

UPDATE game.jackpot_pool SET seed = 50000000, cap = NULL, amount = GREATEST(amount, 50000000), updated_at = now() WHERE game_id = 16;
UPDATE game.jackpot_pool SET seed = 5000000, cap = NULL, amount = GREATEST(amount, 5000000), updated_at = now() WHERE game_id = 12;
