-- The slow half of V712 (Bầu Cua Bonus, 3012), stamp 20261220090300, in a transaction of its own: VALIDATE reads the rows already there
-- under SHARE UPDATE EXCLUSIVE — the hosts go on opening, closing and settling rounds (as V711 is to V710).
ALTER TABLE game.baucua_round VALIDATE CONSTRAINT ck_baucua_round_bonus_profit;
