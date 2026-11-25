-- V501: a Xì Dách table remembers its newest round (docs/THIET-KE-VONG-DOI-DU-LIEU.md section 8 #2), as a Blackjack room does (V500).
--
-- The driver's look at the tables (XiDachRoundStore.LookAtTablesAsync, every 200 ms) found each table's newest round with a LATERAL
-- "ORDER BY id DESC LIMIT 1". The planner cannot see which table a LATERAL asks for, and with nearly every round on table 1 (the one that
-- plays with nobody) it walked xidach_round backwards by its primary key for each other table: 104 ms and 224,371 buffers a look on
-- production (EXPLAIN ANALYZE, 2026-11-25), though ix_xidach_round_table serves the question. The table now holds the id, written in the
-- transaction that opens the round, and the look reads the round by its primary key.
--
-- No foreign key, on purpose: ledger compaction (P7b, kind 23) may delete a table's newest round once it ended 30 days ago and is not the
-- game's newest. The look joins the round LEFT: an id it cannot find reads as "no round" - what the walk read for that table as well.
ALTER TABLE game.xidach_table ADD COLUMN latest_round_id bigint;

-- The table's assert trigger (V260) lets an update through only when seq grows: the backfill moves seq too, as every change of a table does.
UPDATE game.xidach_table AS t
   SET latest_round_id = m.id, seq = t.seq + 1
  FROM (SELECT o.table_id, max(o.id) AS id FROM game.xidach_round AS o GROUP BY o.table_id) AS m
 WHERE m.table_id = t.id;

GRANT UPDATE (latest_round_id) ON game.xidach_table TO platform_app;
