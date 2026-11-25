-- Data lifecycle, step 12 part (b), the review's round 2: every game.card_table row ledger.compact_card_tables deletes (V506) is
-- checked against the rows that reference it — a NO ACTION foreign key runs one check per deleted row:
--   SELECT 1 FROM ONLY game.card_seat WHERE table_id = $1 FOR KEY SHARE, and the same on game.card_round (its key names
--   (table_id, game_id, host_slot, host_epoch, stake)) and game.card_report.
-- Neither card_seat nor card_round had an index a check could use (theirs on table_id are partial: open sittings, live rounds),
-- so each deleted table read both whole — 548,000 sittings and 196,000 rounds on production, 2026-11-25 —, a batch of 1,000
-- tables far beyond the runtime role's 30 s, and the batch rolled back at every run. With these two, a check is one lookup; the
-- function's own reads of a batch's sittings and rounds, and the candidates' (ledger.compactable_card_tables), go through them
-- too. card_round's is V508's, a migration of its own (the lead, 2026-11-25: one index a migration). card_report stays
-- without one: a table of a few rows (empty on 2026-11-25), and a reported table is never compacted.
--
-- Built CONCURRENTLY: no write of the game waits for the build (a plain CREATE INDEX holds SHARE on the table while it reads it
-- whole: sitting down, leaving, dealing and settling would wait — LiveMigration.cs: "not one for a deploy beside the running
-- game"). CONCURRENTLY runs in no transaction block, so this migration suppresses its transaction (EF Core), and each statement
-- is a command of its own (several statements sent at once make one transaction). LiveMigration repeats a migration that gave
-- way WHOLE — every statement here is safe twice: the DROP takes away what a build that gave way left INVALID (a CONCURRENTLY
-- build waits for the transactions older than it, and gives way to one that outlasts the lock timeout: the reconciliation's
-- snapshot lives about a minute), and a build that had finished is simply built again.
-- Statements end at a line "-- end of statement" (EmbeddedSql.ReadStatements).

DROP INDEX CONCURRENTLY IF EXISTS game.ix_card_seat_table;
-- end of statement

CREATE INDEX CONCURRENTLY ix_card_seat_table ON game.card_seat (table_id);
-- end of statement
