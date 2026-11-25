-- Data lifecycle, step 12 part (b): game.card_round (table_id), for the foreign key that checks each card table
-- ledger.compact_card_tables deletes (fk_card_round_table names (table_id, game_id, host_slot, host_epoch, stake): table_id alone
-- picks a table's few rounds) and for the function's and the candidates' reads of a table's rounds. Why, and how it is built —
-- CONCURRENTLY, outside a transaction, each statement a command of its own and safe twice —: V507_card_seat_table_index.sql.
-- Statements end at a line "-- end of statement" (EmbeddedSql.ReadStatements).

DROP INDEX CONCURRENTLY IF EXISTS game.ix_card_round_table;
-- end of statement

CREATE INDEX CONCURRENTLY ix_card_round_table ON game.card_round (table_id);
-- end of statement
