-- V605's award CHECK validated, and the golden god's items indexed (step P4b, the portal lead's 15/12; docs/THIET-KE-BAN-CA.md §2.9), in a
-- migration of their own after V605 — as V602 after V601 — because the migrator runs each migration in one transaction: V605 added the
-- CHECK NOT VALID (no row read under its ACCESS EXCLUSIVE lock), and this reads every row with none of the game's writes waiting.
-- On EVERY database, Sunwin's too (CLAUDE.md §9).
--
--   * ck_banca_award_kind VALIDATEd: a scan of game.banca_award under SHARE UPDATE EXCLUSIVE, which no INSERT of a batch waits for. Every
--     row written before V605 holds it (kinds 1–4 as V601 had them).
--   * ix_banca_award_god_item: the golden god's items (kind 5), the reconciliation's BanCaGodItemsOfItsRoom reads them through it — not
--     every award of every desk each run. Partial: no award of 400's is in it. CONCURRENTLY: no write waits for the build.
--
-- Outside a transaction (CONCURRENTLY runs in none; EF Core suppresses this migration's), a command a statement, each safe to run twice
-- — LiveMigration repeats a migration that gave way WHOLE (V507): VALIDATE of a valid constraint does nothing, the DROP takes away what
-- a build that gave way left INVALID, and a build that had finished is simply built again.
-- Statements end at a line "-- end of statement" (EmbeddedSql.ReadStatements).

ALTER TABLE game.banca_award VALIDATE CONSTRAINT ck_banca_award_kind;
-- end of statement

DROP INDEX CONCURRENTLY IF EXISTS game.ix_banca_award_god_item;
-- end of statement

CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_banca_award_god_item ON game.banca_award (desk_id) WHERE kind = 5;
-- end of statement
