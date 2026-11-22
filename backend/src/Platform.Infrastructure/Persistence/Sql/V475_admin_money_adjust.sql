-- V475 (stamp 20261123000000): money adjustments of a player's main account (docs/THIET-KE-NAP-RUT.md; owner 2026-11-22, P8).
-- Phase 1: the admin adds coins to a person's main account or takes them back — one step, with a reason, audited.
--
--   * game.admin_money_adjust holds each adjustment as an ORDER. The admin host never touches the ledger (backoffice_app is
--     never platform_app, V030): it writes the order through game.admin_order_money_adjust, and the worker carries it out in
--     ONE ledger transaction with the order's row — the khuôn of V182 (Trên Dưới's jackpot order) and V211 (the card void
--     order). The money is a coin_issue (V002: only coin_issue touches coin_issuance) between coin_issuance and the player's
--     main account, referenced (35, the order's id) and keyed admin-adjust:<id>: done ⇔ the coins moved.
--   * status: 0 awaiting approval (a player's request, phase 2) · 1 to carry out · 2 done · 3 refused (nothing moved; the
--     note says why) · 4 stuck (the key is applied by another intent: an operator looks). source: 1 the admin directly ·
--     2 a player's request (phase 2; requested_by is that player). Both columns are here now so that phase 2 adds to this
--     table, never re-shapes it.
--   * request_id is the admin page's id of one click: the same request with the same content is the same order; with
--     another content it is an error (CLAUDE.md rule 3), raised loudly as ADJ01.
--   * The amount is signed, never 0, and at most 1.000.000.000.000 either way (the owner, 2026-11-22): coin_issuance may owe
--     2^53 − 1 in all (docs/HOP-DONG-DANG-NHAP.md §2), and one huge adjustment would break every coin issue after it.
--
-- Who may do what: game.admin_order_money_adjust is SECURITY DEFINER owned by money_adjuster — a new NOLOGIN role, a member of
-- nothing, that may only insert an order and read back the columns it compares (CLAUDE.md §3.3); game.admin_money_adjust_list is
-- owned by admin_board_reader (V140). backoffice_app may EXECUTE the two and nothing else of the table. platform_app (the worker)
-- reads the orders and writes only their outcome columns: who, how much and why never change once written.
--
-- Live: a role, a new table, two functions and grants; nothing a running round holds is locked.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'money_adjuster') THEN
        CREATE ROLE money_adjuster;
    END IF;

    -- A member of the role would borrow its insert; the role a member of anything could do more than this file says.
    -- Refused loudly, never revoked silently (as V002, V017 and V140 do for theirs).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'money_adjuster'::regrole OR m.roleid = 'money_adjuster'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'money_adjuster must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE money_adjuster NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

CREATE TABLE game.admin_money_adjust (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    request_id    uuid        NOT NULL,
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    amount        bigint      NOT NULL,
    reason        text        NOT NULL,
    source        smallint    NOT NULL,
    requested_by  bigint      REFERENCES identity.player (id),
    created_by    text        NOT NULL,
    created_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    status        smallint    NOT NULL,
    balance_after bigint,
    done_at       timestamptz,
    note          text,
    CONSTRAINT uq_admin_money_adjust_request UNIQUE (request_id),
    CONSTRAINT ck_admin_money_adjust_amount CHECK (amount <> 0 AND amount BETWEEN -1000000000000 AND 1000000000000),
    CONSTRAINT ck_admin_money_adjust_reason CHECK (char_length(reason) BETWEEN 1 AND 200),
    CONSTRAINT ck_admin_money_adjust_created_by CHECK (char_length(created_by) BETWEEN 1 AND 100),
    CONSTRAINT ck_admin_money_adjust_source CHECK (source IN (1, 2)),
    -- A player's request is the player's own, and only a request has a requester.
    CONSTRAINT ck_admin_money_adjust_requested_by CHECK ((source = 2) = (requested_by IS NOT NULL) AND (requested_by IS NULL OR requested_by = player_id)),
    CONSTRAINT ck_admin_money_adjust_status CHECK (status IN (0, 1, 2, 3, 4)),
    CONSTRAINT ck_admin_money_adjust_awaiting CHECK (status <> 0 OR source = 2),
    CONSTRAINT ck_admin_money_adjust_done CHECK ((status = 2) = (balance_after IS NOT NULL)),
    CONSTRAINT ck_admin_money_adjust_ended CHECK ((status IN (2, 3, 4)) = (done_at IS NOT NULL)),
    CONSTRAINT ck_admin_money_adjust_refused CHECK (status NOT IN (3, 4) OR note IS NOT NULL),
    CONSTRAINT ck_admin_money_adjust_balance_after CHECK (balance_after IS NULL OR balance_after BETWEEN 0 AND 9007199254740991)
);

-- The worker's pick (the orders to carry out, oldest first) and a player's history on the page.
CREATE INDEX ix_admin_money_adjust_to_carry_out ON game.admin_money_adjust (id) WHERE status = 1;
CREATE INDEX ix_admin_money_adjust_player ON game.admin_money_adjust (player_id, id);

-- ---------------------------------------------------------------------------------------------------
-- The admin's write: one order per request id.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_order_money_adjust(p_request uuid, p_player bigint, p_amount bigint, p_reason text, p_by text)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    made bigint;
BEGIN
    INSERT INTO game.admin_money_adjust (request_id, player_id, amount, reason, source, created_by, status)
    VALUES (p_request, p_player, p_amount, p_reason, 1, p_by, 1)
    ON CONFLICT (request_id) DO NOTHING
    RETURNING id INTO made;

    IF made IS NOT NULL THEN
        RETURN made;
    END IF;

    -- The request is an order already (a click sent again): the same order if it says the same, an error if not — never
    -- the old order answered for a different one (CLAUDE.md rule 3).
    SELECT a.id INTO made
      FROM game.admin_money_adjust AS a
     WHERE a.request_id = p_request AND a.source = 1
       AND a.player_id = p_player AND a.amount = p_amount AND a.reason = p_reason AND a.created_by = p_by;

    IF made IS NULL THEN
        RAISE EXCEPTION 'request % is already an order with another content', p_request USING ERRCODE = 'ADJ01';
    END IF;

    RETURN made;
END;
$$;

-- ---------------------------------------------------------------------------------------------------
-- The admin's read: the newest orders — of one player (p_player), or one order (p_id, which the page asks after a click until
-- it is carried out), or every order; p_before pages back by id.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_money_adjust_list(p_player bigint, p_id bigint, p_before bigint, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT a.id, jsonb_build_object(
                   'id', a.id, 'playerId', a.player_id, 'username', p.username, 'displayName', p.display_name,
                   'amount', a.amount, 'reason', a.reason, 'source', a.source, 'status', a.status, 'createdBy', a.created_by,
                   'createdAt', a.created_at, 'balanceAfter', a.balance_after, 'doneAt', a.done_at, 'note', a.note) AS line
              FROM game.admin_money_adjust AS a
              JOIN identity.player AS p ON p.id = a.player_id
             WHERE (p_player IS NULL OR a.player_id = p_player)
               AND (p_id IS NULL OR a.id = p_id)
               AND (p_before IS NULL OR a.id < p_before)
             ORDER BY a.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 50), 200))) AS o
$$;

-- ---------------------------------------------------------------------------------------------------
-- Who may do what
-- ---------------------------------------------------------------------------------------------------

GRANT USAGE ON SCHEMA game TO money_adjuster;
GRANT INSERT (request_id, player_id, amount, reason, source, created_by, status) ON game.admin_money_adjust TO money_adjuster;
GRANT SELECT (id, request_id, player_id, amount, reason, source, created_by) ON game.admin_money_adjust TO money_adjuster;
ALTER FUNCTION game.admin_order_money_adjust(uuid, bigint, bigint, text, text) OWNER TO money_adjuster;

-- admin_board_reader already reads identity.player (id, username, display_name) since V140.
GRANT SELECT ON game.admin_money_adjust TO admin_board_reader;
ALTER FUNCTION game.admin_money_adjust_list(bigint, bigint, bigint, integer) OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_order_money_adjust(uuid, bigint, bigint, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_money_adjust_list(bigint, bigint, bigint, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_order_money_adjust(uuid, bigint, bigint, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_money_adjust_list(bigint, bigint, bigint, integer) TO backoffice_app;

-- The worker: an order is its to read and to answer; who, how much and why are not its to change.
GRANT SELECT ON game.admin_money_adjust TO platform_app;
GRANT UPDATE (status, balance_after, done_at, note) ON game.admin_money_adjust TO platform_app;
