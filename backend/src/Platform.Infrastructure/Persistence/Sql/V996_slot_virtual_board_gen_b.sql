-- V996: the virtual jackpot history of the generation-B Kim Cương (2202) and Thần Tài (2204), on (chat 13; the owner, 2026-12-26: Mini Poker,
-- Kim Cương, Trên Dưới and Thần Tài show pops of virtual people; docs/THIET-KE-SLOT-LON.md §19). Mini Poker's (199) has been on since V350.
-- V571 and V608 brought the two games in without a row, which is off. Trên Dưới is no slot and has no row here: its virtual pops go by its
-- top's switch in the bot settings (V995).
-- Display only: the pops are in the jackpot history's answer, and their winners on the day's ranking; no row, no jackpot, no money. An
-- operator turns a game's off on its page (game.admin_set_slot_virtual_board); a row set before this migration stays as it was set.
-- Live-safe: two rows at most.
INSERT INTO game.slot_virtual_board (game_id, enabled, changed_by)
VALUES (2202, true, 'V996'), (2204, true, 'V996')
ON CONFLICT (game_id) DO NOTHING;
