-- Step 13 of the data lifecycle (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.6, §12 step 13; the lead's choice A, 2026-11-26): nine of the
-- tables P7b deletes from every night — the lead's list, its biggest — are vacuumed once 2 % of them is dead, not 20 %.
--
-- At the default autovacuum_vacuum_scale_factor (0.2) a table waits for a fifth of its rows to be dead. P7b takes a few per cent of the
-- big tables a night, so ledger.entry (6.3 million rows on 26/11) would wait six to nine nights, its dead rows heaping up to a fifth of
-- it before each vacuum — and every scan of it walking them, the reconciliation's among them. At 0.02 a night's deletes are vacuumed
-- within about a day.
--   ledger.entry, ledger.transaction                      the books' rows of the rounds compacted
--   game.bet, game.crowd_chunk, game.round_player         Tài Xỉu's bets, crowd chunks and round players
--   game.xocdia_round                                     Xóc Đĩa's rounds, updated at every phase too
--   game.card_round, game.card_round_seat, game.card_seat the card games': card_round and card_round_seat compacted with their rounds
--                                                         (P7b's kind "cards"), card_seat with the closed tables from 28/11; card_round
--                                                         and card_seat updated at every change of status too
-- Every other table P7b deletes from keeps the default (game.card_table among them: the lead's choice).
--
-- A storage parameter: ALTER TABLE … SET takes SHARE UPDATE EXCLUSIVE, which no reader or writer waits for. It does wait for an
-- autovacuum at work on the same table: the migrator gives way (LiveMigration) and tries again, and one that outlasts its 60 tries
-- (~90 s — the biggest tables' can) stops the rollout before anything else is touched. Before deploying, look at
-- pg_stat_progress_vacuum (docs/VAN-HANH.md). Nothing else changes.

ALTER TABLE ledger.entry SET (autovacuum_vacuum_scale_factor = 0.02);
ALTER TABLE ledger.transaction SET (autovacuum_vacuum_scale_factor = 0.02);
ALTER TABLE game.bet SET (autovacuum_vacuum_scale_factor = 0.02);
ALTER TABLE game.crowd_chunk SET (autovacuum_vacuum_scale_factor = 0.02);
ALTER TABLE game.round_player SET (autovacuum_vacuum_scale_factor = 0.02);
ALTER TABLE game.xocdia_round SET (autovacuum_vacuum_scale_factor = 0.02);
ALTER TABLE game.card_round SET (autovacuum_vacuum_scale_factor = 0.02);
ALTER TABLE game.card_round_seat SET (autovacuum_vacuum_scale_factor = 0.02);
ALTER TABLE game.card_seat SET (autovacuum_vacuum_scale_factor = 0.02);
