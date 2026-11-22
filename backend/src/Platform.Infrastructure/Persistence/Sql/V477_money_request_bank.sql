-- V477 — the bank the client's deposit screen shows (docs/THIET-KE-NAP-RUT.md §4; the owner, 2026-11-23).
--
-- Phase 2 (V476) hard-coded one "bank" in the server (Cashier.cs: name "XuAo", holder "QUỸ XU ẢO", a note saying "xu ảo"). The owner:
-- the player's deposit screen should look like a real bank — the bank, its account holder, number, branch and note configured in the
-- admin, no "xu ảo" label on the client — while the coins stay virtual. So the display moves into game.money_request_settings, and
-- fetchBankAccounts (Cashier.BankAccountsAsync) reads it.
--
--   * bank_key is one of a small catalog of real banks (BankCatalog.cs: vietcombank · techcombank · mbbank · acb), each with a shipped
--     icon (deploy/caddy/rs/static/lb_icon_bank_<key>.png — the client lists only a bank whose icon loads, NTP:299-321). The catalog is
--     C#'s; the DB only bounds the text (a bad key hides the bank, no money is touched), and the admin endpoint rejects a key off the
--     catalog.
--   * account_name, account_number, bank_branch, bank_note are the admin's to type; name and number are never both empty (an account
--     with neither is "under maintenance", TP:399).

-- ---------------------------------------------------------------------------------------------------
-- The bank the deposit screen shows: five columns on the one settings row.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.money_request_settings
    ADD COLUMN bank_key        text NOT NULL DEFAULT 'vietcombank',
    ADD COLUMN account_name    text NOT NULL DEFAULT 'CHU TAI KHOAN',
    ADD COLUMN account_number  text NOT NULL DEFAULT '0000000000',
    ADD COLUMN bank_branch     text NOT NULL DEFAULT '',
    ADD COLUMN bank_note       text NOT NULL DEFAULT 'Nhập số xu muốn nạp. Ô người gửi và ghi chú điền gì cũng được. Admin duyệt xong, xu vào ví.',
    ADD CONSTRAINT ck_money_request_bank_key CHECK (char_length(bank_key) BETWEEN 1 AND 40),
    ADD CONSTRAINT ck_money_request_account_name CHECK (char_length(account_name) BETWEEN 1 AND 60),
    ADD CONSTRAINT ck_money_request_account_number CHECK (char_length(account_number) BETWEEN 1 AND 40),
    ADD CONSTRAINT ck_money_request_bank_branch CHECK (char_length(bank_branch) <= 60),
    ADD CONSTRAINT ck_money_request_bank_note CHECK (char_length(bank_note) <= 200);

-- ---------------------------------------------------------------------------------------------------
-- The admin's write of the rules now carries the bank too: a new signature, so the old function is dropped and made again.
-- ---------------------------------------------------------------------------------------------------

DROP FUNCTION game.admin_set_money_request_settings(boolean, bigint, bigint, bigint, bigint, smallint, text);

CREATE FUNCTION game.admin_set_money_request_settings(
    p_open boolean, p_deposit_least bigint, p_deposit_most bigint, p_withdraw_least bigint, p_withdraw_most bigint, p_pending_most smallint,
    p_bank_key text, p_account_name text, p_account_number text, p_bank_branch text, p_bank_note text, p_by text)
    RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.money_request_settings
       SET open = p_open, deposit_least = p_deposit_least, deposit_most = p_deposit_most, withdraw_least = p_withdraw_least,
           withdraw_most = p_withdraw_most, pending_most = p_pending_most,
           bank_key = p_bank_key, account_name = p_account_name, account_number = p_account_number,
           bank_branch = p_bank_branch, bank_note = p_bank_note,
           changed_by = p_by, changed_at = clock_timestamp()
     WHERE id = 1
    RETURNING true
$$;

-- The read returns the bank too (the admin page fills its fields; the same return type, so replaced in place).
CREATE OR REPLACE FUNCTION game.admin_money_request_settings()
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'open', s.open, 'depositLeast', s.deposit_least, 'depositMost', s.deposit_most,
               'withdrawLeast', s.withdraw_least, 'withdrawMost', s.withdraw_most, 'pendingMost', s.pending_most,
               'bankKey', s.bank_key, 'accountName', s.account_name, 'accountNumber', s.account_number,
               'bankBranch', s.bank_branch, 'bankNote', s.bank_note,
               'changedBy', s.changed_by, 'changedAt', s.changed_at,
               'awaiting', (SELECT count(*) FROM game.admin_money_adjust AS a WHERE a.status = 0),
               'awaitingDeposits', (SELECT count(*) FROM game.admin_money_adjust AS a WHERE a.status = 0 AND a.amount > 0),
               'awaitingWithdrawals', (SELECT count(*) FROM game.admin_money_adjust AS a WHERE a.status = 0 AND a.amount < 0),
               'held', (SELECT coalesce(sum(h.balance), 0) FROM ledger.account AS h WHERE h.kind = 91))
      FROM game.money_request_settings AS s
     WHERE s.id = 1
$$;

-- ---------------------------------------------------------------------------------------------------
-- Who may do what — the new write function owned and granted like the old one, plus UPDATE on the bank columns.
-- ---------------------------------------------------------------------------------------------------

GRANT UPDATE (bank_key, account_name, account_number, bank_branch, bank_note) ON game.money_request_settings TO money_adjuster;
ALTER FUNCTION game.admin_set_money_request_settings(
    boolean, bigint, bigint, bigint, bigint, smallint, text, text, text, text, text, text) OWNER TO money_adjuster;
ALTER FUNCTION game.admin_money_request_settings() OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_set_money_request_settings(
    boolean, bigint, bigint, bigint, bigint, smallint, text, text, text, text, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_money_request_settings(
    boolean, bigint, bigint, bigint, bigint, smallint, text, text, text, text, text, text) TO backoffice_app;

-- admin_board_reader already has table-level SELECT (V476); platform_app already reads the row for the deposit screen's bank.
