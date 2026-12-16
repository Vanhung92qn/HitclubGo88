-- Game lane #9 (đợt 3), Bầu Cua Bonus (3012: docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §1), stamp 20261220090200: a bonus cell's
-- profit is 2 at least. The contract's pm is "an integer ≥ 2"; V710's shape (ck_baucua_round_bonus) let 1 through — a cell of profit 1
-- returns 2, what one die returns without a cell: a cell that pays nothing more. Games.BauCua BonusCell refuses it (LeastPayout); this
-- is the same wall in the database. V710 is on main and is not edited: a CHECK of its own.
--
-- Live: added NOT VALID, which reads no row — the lock is held for a moment, not for a scan of game.baucua_round; V713 validates it in a
-- transaction of its own under SHARE UPDATE EXCLUSIVE (rounds go on). Every round written before is checked there: none of 16's or 12's
-- has a cell (ck_baucua_round_bonus_version), and 3012 opens no round without a table the owner approved (A16) — none is yet. A round a
-- table of profit 1 closed before this would fail V713: the migrator stops there, V712 kept (no new such cell), and the row is the
-- operator's to look at, never rewritten by a migration (its bets were settled by it).
-- No row is updated, so no trigger runs. Backward compatible with the colour still serving: no table is approved, so it closes no 3012
-- round, and 16's and 12's rounds name no cell. An element NULL makes ALL NULL, which a CHECK passes: ck_baucua_round_bonus refuses it.
ALTER TABLE game.baucua_round
    ADD CONSTRAINT ck_baucua_round_bonus_profit CHECK (bonus_payouts IS NULL OR 2 <= ALL (bonus_payouts)) NOT VALID;
