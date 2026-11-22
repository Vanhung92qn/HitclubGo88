-- V478 — many banks on the cashier, the player's choice recorded, the VietQR (docs/THIET-KE-NAP-RUT.md §8; the owner, 2026-11-23).
--
-- V477 showed ONE bank (five columns on game.money_request_settings). The owner: many banks, the player picks any; a QR on the deposit
-- screen; the admin's deposit, withdrawal and settings pages apart. The client lists every bank fetchBankAccounts gives — each with one
-- account for deposits, and those that support withdrawals for withdrawals (TopupPopup.ts:352-412) — so the banks move to a table of
-- their own, one row per bank of the catalog (BankCatalog.cs) the admin configured; a bank without a row takes the catalog's defaults
-- (withdrawals open, deposits closed). The QR is made from the row at read time (VietQr.cs), never stored.
--
--   * game.money_request_bank: per bank — taking deposits (with an account: holder, number, branch, note), taking withdrawals, order.
--     The DB bounds the text; the catalog (a key with a shipped icon) is C#'s, as in V477.
--   * game.admin_money_adjust.bank_key: the bank a player's request chose (a deposit's receiving bank, a withdrawal's paying-to bank);
--     every request has one (backfilled from V477's one bank). An admin's own order has none.
--   * The settings write is the rules again (V476's signature); a bank is written on its own; the settings read lists the banks.
--   * V477's five bank columns stay, unused: the running code reads them until the new one replaces it (a later migration drops them).

-- ---------------------------------------------------------------------------------------------------
-- The banks the admin configured.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.money_request_bank (
    bank_key       text        PRIMARY KEY,
    deposit_open   boolean     NOT NULL DEFAULT false,
    withdraw_open  boolean     NOT NULL DEFAULT true,
    account_name   text        NOT NULL DEFAULT '',
    account_number text        NOT NULL DEFAULT '',
    bank_branch    text        NOT NULL DEFAULT '',
    bank_note      text        NOT NULL DEFAULT '',
    sort_order     smallint    NOT NULL DEFAULT 0,
    changed_by     text        NOT NULL,
    changed_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_money_request_bank_key CHECK (bank_key ~ '^[a-z0-9]{2,40}$'),
    CONSTRAINT ck_money_request_bank_account_name CHECK (char_length(account_name) <= 60),
    -- Digits only, up to 19: a VietQR's account (VietQr.MostAccountDigits).
    CONSTRAINT ck_money_request_bank_account_number CHECK (account_number ~ '^[0-9]{0,19}$'),
    CONSTRAINT ck_money_request_bank_branch CHECK (char_length(bank_branch) <= 60),
    CONSTRAINT ck_money_request_bank_note CHECK (char_length(bank_note) <= 200),
    CONSTRAINT ck_money_request_bank_sort CHECK (sort_order BETWEEN 0 AND 999),
    CONSTRAINT ck_money_request_bank_changed_by CHECK (char_length(changed_by) BETWEEN 1 AND 100),
    -- A bank taking deposits shows an account: a holder and a number of six digits or more (an account with neither is "under
    -- maintenance" to the client, TP:399).
    CONSTRAINT ck_money_request_bank_deposit_account CHECK (
        NOT deposit_open OR (char_length(btrim(account_name)) >= 1 AND char_length(account_number) >= 6))
);

-- V477's one bank becomes the first: taking deposits when its account is one a VietQR can carry, withdrawals open.
INSERT INTO game.money_request_bank
    (bank_key, deposit_open, withdraw_open, account_name, account_number, bank_branch, bank_note, sort_order, changed_by)
SELECT s.bank_key,
       char_length(btrim(s.account_name)) BETWEEN 1 AND 60
           AND char_length(regexp_replace(s.account_number, '[^0-9]', '', 'g')) BETWEEN 6 AND 19,
       true,
       left(s.account_name, 60),
       left(regexp_replace(s.account_number, '[^0-9]', '', 'g'), 19),
       left(s.bank_branch, 60),
       left(s.bank_note, 200),
       0,
       'migration V478'
  FROM game.money_request_settings AS s
 WHERE s.id = 1 AND s.bank_key ~ '^[a-z0-9]{2,40}$';

-- ---------------------------------------------------------------------------------------------------
-- The bank a player's request chose.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.admin_money_adjust
    ADD COLUMN bank_key text,
    ADD CONSTRAINT ck_admin_money_adjust_bank_key CHECK (bank_key IS NULL OR bank_key ~ '^[a-z0-9]{2,40}$');

-- Every request so far went to V477's one bank (a deposit to it; a withdrawal named it, the one bank listed) — or the catalog's default,
-- should that row ever hold something else: the migration never fails on old data.
UPDATE game.admin_money_adjust AS a
   SET bank_key = coalesce(
           (SELECT CASE WHEN s.bank_key ~ '^[a-z0-9]{2,40}$' THEN s.bank_key END FROM game.money_request_settings AS s WHERE s.id = 1),
           'vietcombank')
 WHERE a.source = 2 AND a.bank_key IS NULL;

-- A player's request always names its bank; an admin's own order never does.
ALTER TABLE game.admin_money_adjust
    ADD CONSTRAINT ck_admin_money_adjust_request_bank CHECK ((source = 2) = (bank_key IS NOT NULL));

-- ---------------------------------------------------------------------------------------------------
-- The admin's writes: the rules (V476's signature again), and one bank.
-- ---------------------------------------------------------------------------------------------------

DROP FUNCTION game.admin_set_money_request_settings(boolean, bigint, bigint, bigint, bigint, smallint, text, text, text, text, text, text);

CREATE FUNCTION game.admin_set_money_request_settings(
    p_open boolean, p_deposit_least bigint, p_deposit_most bigint, p_withdraw_least bigint, p_withdraw_most bigint, p_pending_most smallint, p_by text)
    RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.money_request_settings
       SET open = p_open, deposit_least = p_deposit_least, deposit_most = p_deposit_most, withdraw_least = p_withdraw_least,
           withdraw_most = p_withdraw_most, pending_most = p_pending_most, changed_by = p_by, changed_at = clock_timestamp()
     WHERE id = 1
    RETURNING true
$$;

-- One bank, written whole (a row made the first time, replaced after).
CREATE FUNCTION game.admin_set_money_request_bank(
    p_bank_key text, p_deposit_open boolean, p_withdraw_open boolean, p_account_name text, p_account_number text, p_bank_branch text,
    p_bank_note text, p_sort_order smallint, p_by text)
    RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.money_request_bank AS b
        (bank_key, deposit_open, withdraw_open, account_name, account_number, bank_branch, bank_note, sort_order, changed_by)
    VALUES (p_bank_key, p_deposit_open, p_withdraw_open, p_account_name, p_account_number, p_bank_branch, p_bank_note, p_sort_order, p_by)
    ON CONFLICT (bank_key) DO UPDATE
       SET deposit_open = excluded.deposit_open, withdraw_open = excluded.withdraw_open, account_name = excluded.account_name,
           account_number = excluded.account_number, bank_branch = excluded.bank_branch, bank_note = excluded.bank_note,
           sort_order = excluded.sort_order, changed_by = excluded.changed_by, changed_at = clock_timestamp()
    RETURNING true
$$;

-- ---------------------------------------------------------------------------------------------------
-- The admin's reads: the rules, how many await, and the configured banks (the admin host merges them with the catalog); the list's
-- lines name their bank.
-- ---------------------------------------------------------------------------------------------------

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
               'changedBy', s.changed_by, 'changedAt', s.changed_at,
               'awaiting', (SELECT count(*) FROM game.admin_money_adjust AS a WHERE a.status = 0),
               'awaitingDeposits', (SELECT count(*) FROM game.admin_money_adjust AS a WHERE a.status = 0 AND a.amount > 0),
               'awaitingWithdrawals', (SELECT count(*) FROM game.admin_money_adjust AS a WHERE a.status = 0 AND a.amount < 0),
               'held', (SELECT coalesce(sum(h.balance), 0) FROM ledger.account AS h WHERE h.kind = 91),
               'banks', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                                    'key', b.bank_key, 'depositOpen', b.deposit_open, 'withdrawOpen', b.withdraw_open,
                                    'accountName', b.account_name, 'accountNumber', b.account_number, 'bankBranch', b.bank_branch,
                                    'bankNote', b.bank_note, 'sortOrder', b.sort_order, 'changedBy', b.changed_by, 'changedAt', b.changed_at)
                                    ORDER BY b.sort_order, b.bank_key), '[]'::jsonb)
                           FROM game.money_request_bank AS b))
      FROM game.money_request_settings AS s
     WHERE s.id = 1
$$;

CREATE OR REPLACE FUNCTION game.admin_money_adjust_list(
    p_player bigint, p_id bigint, p_before bigint, p_limit integer, p_source smallint, p_status smallint, p_direction smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT a.id, jsonb_build_object(
                   'id', a.id, 'playerId', a.player_id, 'username', p.username, 'displayName', p.display_name, 'isTestAccount', p.is_test_account,
                   'amount', a.amount, 'reason', a.reason, 'source', a.source, 'status', a.status, 'createdBy', a.created_by,
                   'createdAt', a.created_at, 'balanceAfter', a.balance_after, 'doneAt', a.done_at, 'note', a.note,
                   'decision', a.decision, 'decidedBy', a.decided_by, 'decidedAt', a.decided_at,
                   'slipName', a.slip_name, 'slipNumber', a.slip_number, 'slipCode', a.slip_code, 'bankKey', a.bank_key,
                   'main', (SELECT m.balance FROM ledger.account AS m WHERE m.kind = 1 AND m.owner_id = a.player_id),
                   'held', (SELECT h.balance FROM ledger.account AS h WHERE h.kind = 91 AND h.owner_id = a.id)) AS line
              FROM game.admin_money_adjust AS a
              JOIN identity.player AS p ON p.id = a.player_id
             WHERE (p_player IS NULL OR a.player_id = p_player)
               AND (p_id IS NULL OR a.id = p_id)
               AND (p_before IS NULL OR a.id < p_before)
               AND (p_source IS NULL OR a.source = p_source)
               AND (p_status IS NULL OR a.status = p_status)
               -- 1: coins in (a deposit, an addition) · -1: coins out (a withdrawal, a taking): the admin page lists them apart.
               AND (p_direction IS NULL OR sign(a.amount) = p_direction)
             ORDER BY a.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 50), 200))) AS o
$$;

-- ---------------------------------------------------------------------------------------------------
-- Who may do what
-- ---------------------------------------------------------------------------------------------------

-- money_adjuster writes the rules (its V476 grant) and the banks.
GRANT SELECT, INSERT, UPDATE ON game.money_request_bank TO money_adjuster;
ALTER FUNCTION game.admin_set_money_request_settings(boolean, bigint, bigint, bigint, bigint, smallint, text) OWNER TO money_adjuster;
ALTER FUNCTION game.admin_set_money_request_bank(text, boolean, boolean, text, text, text, text, smallint, text) OWNER TO money_adjuster;

-- admin_board_reader reads the banks (the orders' bank_key through its V475 table-wide grant).
GRANT SELECT ON game.money_request_bank TO admin_board_reader;
ALTER FUNCTION game.admin_money_request_settings() OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_money_adjust_list(bigint, bigint, bigint, integer, smallint, smallint, smallint) OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_set_money_request_settings(boolean, bigint, bigint, bigint, bigint, smallint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_set_money_request_bank(text, boolean, boolean, text, text, text, text, smallint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_money_request_settings(boolean, bigint, bigint, bigint, bigint, smallint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_set_money_request_bank(text, boolean, boolean, text, text, text, text, smallint, text) TO backoffice_app;

-- The API reads the banks (the cashier's list, a slip's bank) and writes the bank a request chose.
GRANT SELECT ON game.money_request_bank TO platform_app;
GRANT INSERT (bank_key) ON game.admin_money_adjust TO platform_app;
