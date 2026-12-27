-- V862: Meo Tai Loc's (605) virtual jackpot history, on (chat 31; the owner, 2026-12-26: a slot's jackpot history shows pops of
-- virtual people beside the real ones; docs/THIET-KE-SLOT-LON.md §19). V996 did the same for Kim Cuong (2202) and Than Tai (2204)
-- and V871 for Tay Du Ky (606); V860 brought 605 in without a row, which is off.
-- Display only: the pops are in the jackpot history's answer, and their winners on the day's ranking; no row, no jackpot, no money.
-- An operator turns the game's off on its page (game.admin_set_slot_virtual_board); a row set before this migration stays as it was set.
-- Live-safe: one row at most.
INSERT INTO game.slot_virtual_board (game_id, enabled, changed_by)
VALUES (605, true, 'V862')
ON CONFLICT (game_id) DO NOTHING;
