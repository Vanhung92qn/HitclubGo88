-- V601's checks validated and the boss's pieces made unique (step B3b, the portal lead's 15/12; docs/THIET-KE-BAN-CA.md §2.8), in a
-- migration of their own after V601 — as V587 and V588 — because the migrator runs each migration in one transaction: V601 added the
-- CHECKs NOT VALID (no row read under its ACCESS EXCLUSIVE locks), and this reads every row with none of the game's writes waiting.
-- On EVERY database, Sunwin's too (CLAUDE.md §9).
--
--   * ck_banca_award_kind and ck_banca_kill_lucky VALIDATEd: a scan of game.banca_award and game.banca_kill under SHARE UPDATE
--     EXCLUSIVE, which no INSERT and no UPDATE of a batch waits for. Every row written before V601 holds them (kinds 1–3 as V343 had
--     them; lucky 1, its default).
--   * uq_banca_award_piece: each piece of a boss once — (desk, boss, ordinal) of kind 4 above the fin's 1. The conditional update of
--     game.banca_miniboss already holds it (CLAUDE.md rule 18); this is the database's second word. Built CONCURRENTLY: no write waits
--     for the build.
--   * ix_banca_kill_lucky: the lucky fish's kills (lucky above 1), the reconciliation's BanCaLuckyFishOfItsVersion reads them through
--     it — not every kill of every desk each run. Partial: a kill that is not lucky (all of 400's) is never in it. CONCURRENTLY too.
--
-- Outside a transaction (CONCURRENTLY runs in none; EF Core suppresses this migration's), a command a statement, each safe to run twice
-- — LiveMigration repeats a migration that gave way WHOLE (V507): VALIDATE of a valid constraint does nothing, the DROP takes away what
-- a build that gave way left INVALID, and a build that had finished is simply built again.
-- Statements end at a line "-- end of statement" (EmbeddedSql.ReadStatements).

ALTER TABLE game.banca_award VALIDATE CONSTRAINT ck_banca_award_kind;
-- end of statement

ALTER TABLE game.banca_kill VALIDATE CONSTRAINT ck_banca_kill_lucky;
-- end of statement

DROP INDEX CONCURRENTLY IF EXISTS game.uq_banca_award_piece;
-- end of statement

CREATE UNIQUE INDEX CONCURRENTLY IF NOT EXISTS uq_banca_award_piece ON game.banca_award (desk_id, boss_fish_id, ordinal) WHERE kind = 4 AND ordinal > 1;
-- end of statement

DROP INDEX CONCURRENTLY IF EXISTS game.ix_banca_kill_lucky;
-- end of statement

CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_banca_kill_lucky ON game.banca_kill (session_id) WHERE lucky > 1;
-- end of statement
