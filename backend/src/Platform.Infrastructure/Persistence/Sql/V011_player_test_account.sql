-- Test accounts (review P5.6, C-10; the owner's decision of 2026-10-09). The end-to-end harness plays on production, among
-- real players; the accounts it plays with are marked as test accounts and kept out of the daily ranking
-- (TaiXiuRankingStore). Nothing else reads the mark: to the ledger and its reconciliation a test account is an account
-- like any other, and its coins are coins.
--
-- Declared here:
--   * only a player named as the harness names its own (e2e + 9 digits) can carry the mark, whoever writes it. That name
--     is not reserved — the sign-up rules admit it — so marking stays a decision, taken in one place: the worker's
--     e2e-mark-test-account command (Platform.Infrastructure.Operations.TestAccountMark), which also refuses a player
--     that has already bet. A username never changes (V003 grants no UPDATE on it): a mark cannot be carried onto
--     another name by renaming its player.
--   * the runtime role may set this one column on a player that exists, and nothing more: a player is never inserted
--     marked (V003 grants INSERT column by column, this column not among them), and no other column became writable.
--     It may clear the mark as well; nothing does.
--
-- Beside the live game: one more column with a constant default (no rewrite), and a check every existing row passes —
-- identity.player is read whole once, under the lock the ALTER holds. A table of thousands of rows: milliseconds.
ALTER TABLE identity.player
    ADD COLUMN is_test_account boolean NOT NULL DEFAULT false,
    ADD CONSTRAINT ck_player_test_account_is_harness CHECK (NOT is_test_account OR username ~ '^e2e[0-9]{9}$');

-- Reading it needs no grant: SELECT on identity.player is the table's (V003), and covers a column added later.
GRANT UPDATE (is_test_account) ON identity.player TO platform_app;
