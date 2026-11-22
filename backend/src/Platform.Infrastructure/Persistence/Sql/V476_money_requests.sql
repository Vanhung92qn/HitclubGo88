-- V476 (stamp 20261123001000): money adjustments, phase 2 — a player's request to add coins (nạp) or take them (rút), sent from the
-- client's own cashier screens, decided by an admin (docs/THIET-KE-NAP-RUT.md §4; the owner, 2026-11-22).
--
--   * A request is a row of game.admin_money_adjust with source 2 and requested_by = player_id, written by the API (platform_app) in
--     status 0, "awaiting the admin's decision". A deposit request moves nothing. A WITHDRAWAL request holds its coins at once: ONE
--     ledger transfer from the player's main account into the request's own hold — a new account kind 91, money_request_hold, owned by
--     the request's id, never below zero — referenced (35, id), keyed money-request:<id>:hold, the row written in that same
--     transaction. Short of coins: refused, nothing written.
--   * The admin decides through game.admin_decide_money_request: a deposit's refusal ends it (status 3, nothing moved); an approval, or a
--     withdrawal's refusal, hands it to the worker (status 1) with the decision — the worker issues the coins (a deposit, as phase 1),
--     takes the held coins out of circulation (an approved withdrawal: hold → coin_issuance, keyed admin-adjust:<id>) or gives them
--     back (a refused withdrawal: hold → main account, keyed money-request:<id>:return).
--   * The rules a request is admitted under live in game.money_request_settings (one row, the admin's to change; the owner: not hard
--     coded): open or closed, each direction's least and most, and how many requests of a direction may wait at once. They are brought
--     in CLOSED: the admin opens them. Whatever they say, one adjustment never moves more than V475's bound.
--   * The API draws a request's id before its transaction (the hold is owned by it and the ledger references it): the identity's
--     sequence, with OVERRIDING SYSTEM VALUE.
--
-- Live: an account kind, five nullable columns and their CHECKs on a table of a few rows, one table, three functions and grants; nothing a
-- running round holds is locked.

-- The name is the snake_case of AccountKind.MoneyRequestHold (LedgerSmokeTests compares the two).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (91, 'money_request_hold', false, false);

ALTER TABLE game.admin_money_adjust
    ADD COLUMN decision    smallint,
    ADD COLUMN decided_by  text,
    ADD COLUMN decided_at  timestamptz,
    ADD COLUMN slip_name   text,
    ADD COLUMN slip_number text,
    ADD COLUMN slip_code   text,
    -- 1 approved · 2 refused, with who and when — a request's only, and once it left "awaiting".
    ADD CONSTRAINT ck_admin_money_adjust_decision CHECK (decision IS NULL OR decision IN (1, 2)),
    ADD CONSTRAINT ck_admin_money_adjust_decided CHECK ((decision IS NULL) = (decided_at IS NULL) AND (decided_at IS NULL) = (decided_by IS NULL)),
    ADD CONSTRAINT ck_admin_money_adjust_decided_request CHECK (CASE WHEN source = 1 THEN decision IS NULL ELSE (status = 0) = (decision IS NULL) END),
    -- A refusal never ends done; a deposit's refusal ends at once (nothing to give back), a withdrawal's waits for its coins to go back.
    ADD CONSTRAINT ck_admin_money_adjust_refused_request CHECK (decision IS DISTINCT FROM 2 OR (status IN (1, 3, 4) AND (amount < 0 OR status = 3))),
    -- A refusal says why, from the decision on: the player reads it in the client's history, and the refused withdrawal's return
    -- (status 3) could not be written without it (ck_admin_money_adjust_refused).
    ADD CONSTRAINT ck_admin_money_adjust_refused_note CHECK (decision IS DISTINCT FROM 2 OR note IS NOT NULL),
    -- What the player typed in the client's slip (sender, account number, note): a request's only, 100 characters at the most.
    ADD CONSTRAINT ck_admin_money_adjust_slip CHECK (
        (source = 2 OR (slip_name IS NULL AND slip_number IS NULL AND slip_code IS NULL))
        AND coalesce(char_length(slip_name), 0) <= 100 AND coalesce(char_length(slip_number), 0) <= 100 AND coalesce(char_length(slip_code), 0) <= 100);

-- The admin's queue: the requests awaiting a decision, oldest first.
CREATE INDEX ix_admin_money_adjust_awaiting ON game.admin_money_adjust (id) WHERE status = 0;

-- ---------------------------------------------------------------------------------------------------
-- The rules a request is admitted under: one row.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.money_request_settings (
    id             smallint    PRIMARY KEY DEFAULT 1,
    open           boolean     NOT NULL,
    deposit_least  bigint      NOT NULL,
    deposit_most   bigint      NOT NULL,
    withdraw_least bigint      NOT NULL,
    withdraw_most  bigint      NOT NULL,
    -- Requests of one direction a player may have awaiting at once (the client has no cancel: a mistaken one is sent again).
    pending_most   smallint    NOT NULL,
    changed_by     text        NOT NULL,
    changed_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_money_request_settings_one CHECK (id = 1),
    CONSTRAINT ck_money_request_settings_deposit CHECK (1 <= deposit_least AND deposit_least <= deposit_most AND deposit_most <= 1000000000000),
    CONSTRAINT ck_money_request_settings_withdraw CHECK (1 <= withdraw_least AND withdraw_least <= withdraw_most AND withdraw_most <= 1000000000000),
    CONSTRAINT ck_money_request_settings_pending CHECK (pending_most BETWEEN 1 AND 20)
);

-- The owner's numbers (2026-11-22), brought in closed.
INSERT INTO game.money_request_settings (id, open, deposit_least, deposit_most, withdraw_least, withdraw_most, pending_most, changed_by)
VALUES (1, false, 10000, 500000000, 50000, 500000000, 3, 'migration V476');

-- ---------------------------------------------------------------------------------------------------
-- The admin's writes: a decision on a request, and the rules.
-- ---------------------------------------------------------------------------------------------------

-- The request's new status, or NULL when it awaits no decision (decided already, not a request, gone): a conditional update of a request
-- still awaiting (CLAUDE.md rule 18), never a read-then-write.
CREATE FUNCTION game.admin_decide_money_request(p_id bigint, p_approve boolean, p_note text, p_by text)
    RETURNS smallint
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.admin_money_adjust AS a
       SET decision = CASE WHEN p_approve THEN 1 ELSE 2 END,
           decided_by = p_by,
           decided_at = clock_timestamp(),
           status = CASE WHEN p_approve OR a.amount < 0 THEN 1 ELSE 3 END,
           note = p_note,
           done_at = CASE WHEN NOT p_approve AND a.amount > 0 THEN clock_timestamp() END
     WHERE a.id = p_id AND a.source = 2 AND a.status = 0
    RETURNING a.status
$$;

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

-- ---------------------------------------------------------------------------------------------------
-- The admin's reads: the orders and requests (V475's list, with the request's columns and two more filters), and the rules with how
-- many requests await.
-- ---------------------------------------------------------------------------------------------------

DROP FUNCTION game.admin_money_adjust_list(bigint, bigint, bigint, integer);

CREATE FUNCTION game.admin_money_adjust_list(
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
                   'slipName', a.slip_name, 'slipNumber', a.slip_number, 'slipCode', a.slip_code,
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

CREATE FUNCTION game.admin_money_request_settings()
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
               'held', (SELECT coalesce(sum(h.balance), 0) FROM ledger.account AS h WHERE h.kind = 91))
      FROM game.money_request_settings AS s
     WHERE s.id = 1
$$;

-- ---------------------------------------------------------------------------------------------------
-- Who may do what
-- ---------------------------------------------------------------------------------------------------

-- money_adjuster decides (only the decision's columns, of a request awaiting one) and sets the rules.
GRANT SELECT (id, source, status, amount) ON game.admin_money_adjust TO money_adjuster;
GRANT UPDATE (decision, decided_by, decided_at, status, note, done_at) ON game.admin_money_adjust TO money_adjuster;
GRANT SELECT (id), UPDATE (open, deposit_least, deposit_most, withdraw_least, withdraw_most, pending_most, changed_by, changed_at)
    ON game.money_request_settings TO money_adjuster;
ALTER FUNCTION game.admin_decide_money_request(bigint, boolean, text, text) OWNER TO money_adjuster;
ALTER FUNCTION game.admin_set_money_request_settings(boolean, bigint, bigint, bigint, bigint, smallint, text) OWNER TO money_adjuster;

-- admin_board_reader reads the orders (V475), the rules, the players' main accounts and the holds (ledger.account since V140).
GRANT SELECT (is_test_account) ON identity.player TO admin_board_reader;
GRANT SELECT ON game.money_request_settings TO admin_board_reader;
ALTER FUNCTION game.admin_money_adjust_list(bigint, bigint, bigint, integer, smallint, smallint, smallint) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_money_request_settings() OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_decide_money_request(bigint, boolean, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_set_money_request_settings(boolean, bigint, bigint, bigint, bigint, smallint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_money_adjust_list(bigint, bigint, bigint, integer, smallint, smallint, smallint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_money_request_settings() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_decide_money_request(bigint, boolean, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_set_money_request_settings(boolean, bigint, bigint, bigint, bigint, smallint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_money_adjust_list(bigint, bigint, bigint, integer, smallint, smallint, smallint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_money_request_settings() TO backoffice_app;

-- The API writes a request (its id drawn first; the status it is born in, awaiting) and reads the rules; the worker answers it.
GRANT USAGE ON SEQUENCE game.admin_money_adjust_id_seq TO platform_app;
GRANT INSERT (id, request_id, player_id, amount, reason, source, requested_by, created_by, status, slip_name, slip_number, slip_code)
    ON game.admin_money_adjust TO platform_app;
GRANT SELECT ON game.money_request_settings TO platform_app;
