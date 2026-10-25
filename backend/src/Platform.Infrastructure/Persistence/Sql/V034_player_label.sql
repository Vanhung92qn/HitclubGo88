-- Player labels (P8 Phase 2): an admin-facing classification of an account, INDEPENDENT of kind (identity.player_kind:
-- 1 human, 2 bot, 3 crowd). The owner tags accounts for the admin panel's chips and filters — and, in a later phase out
-- of this one, the card-dealing bias (Cấp 2). A closed list like the kinds: adding a label is a migration, never an
-- ad-hoc insert.
--
-- The label is NULLABLE and NULL means "inherit from kind". Codes 1/2/3 (user/bot/crowd) are deliberately the SAME codes
-- as kind's human/bot/crowd, so COALESCE(label, kind) is the effective label everywhere: existing rows need no backfill
-- write, and an account created later (label unset) still shows a sensible chip. marketing/admin/test/vip (4-7) are only
-- ever set explicitly by an admin.
--
-- Live-safe (LiveMigration): a lookup table, one nullable column with no default (no table rewrite), and grants.

CREATE TABLE identity.player_label (
    code  smallint  PRIMARY KEY,
    name  text      NOT NULL UNIQUE
);

-- Codes 1/2/3 match identity.player_kind on purpose so COALESCE(label, kind) yields the effective label.
INSERT INTO identity.player_label (code, name) VALUES
    (1, 'user'),
    (2, 'bot'),
    (3, 'crowd'),
    (4, 'marketing'),
    (5, 'admin'),
    (6, 'test'),
    (7, 'vip');

ALTER TABLE identity.player
    ADD COLUMN label smallint REFERENCES identity.player_label (code);

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the admin role (backoffice_app, V030). Phase 2 is display, assign and filter only: read players and
-- their balances, and set the label. NO secret column (password_hash is not granted), no ledger write, no bias.
-- ---------------------------------------------------------------------------------------------------
GRANT USAGE ON SCHEMA identity TO backoffice_app;
-- Column by column, deliberately WITHOUT password_hash: the admin never reads a password hash.
GRANT SELECT (id, kind, username, display_name, status, invite_code, referrer_id, referral_path, created_at, created_ip, is_test_account, label)
    ON identity.player TO backoffice_app;
GRANT SELECT ON identity.player_kind, identity.player_label TO backoffice_app;
GRANT UPDATE (label) ON identity.player TO backoffice_app;

-- Balances: a player's spendable balance is the sum of its ledger.account rows of kind 1 (main) + 2 (safe) by owner_id
-- (BotReportQuery). Read only.
GRANT USAGE ON SCHEMA ledger TO backoffice_app;
GRANT SELECT ON ledger.account TO backoffice_app;
