-- Live core lane, the relay's step 2 (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1): the relay's source reads the round mirror's rows by the
-- transaction that wrote them (game.live_round.written_xid, V550) — a long poll of every receiving server, about once a second. V551
-- (stamp 20261128101000), one index a migration (the lead, 2026-11-25).
--
-- Built CONCURRENTLY, as V507 and V508: the feed writes game.live_round every second, and a plain CREATE INDEX holds SHARE on the
-- table while it reads it whole — the feed's writes would wait (production: the mirror keeps about thirty days of rounds). CONCURRENTLY
-- runs in no transaction block: the migration suppresses its transaction, a command a statement, each safe to run twice (LiveMigration
-- repeats a migration that gave way WHOLE): the DROP takes away the INVALID index a build that gave way left, a finished one is built
-- again. Partial: the rows written before V550 have no writer and are never read by it.
-- Statements end at a line "-- end of statement" (EmbeddedSql.ReadStatements).

DROP INDEX CONCURRENTLY IF EXISTS game.ix_live_round_written_xid;
-- end of statement

CREATE INDEX CONCURRENTLY ix_live_round_written_xid ON game.live_round (written_xid) WHERE written_xid IS NOT NULL;
-- end of statement
