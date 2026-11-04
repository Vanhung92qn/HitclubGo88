-- The admin's card games section, step 5 (docs/THIET-KE-ADMIN-GAME-BAI.md §7; plan approved by the owner 2026-11-03: a
-- table's round seen live WITH every hand — "Hiện cả bài úp" —, and the actions "close a table", "void a stuck round").
--
--   * game.card_table_watch — the admin's page asks to watch a table: one row a table, its newest ask. The host that plays
--     the table writes its live record only while that ask is fresh (TableLiveWriter): nothing is written for a table
--     nobody watches.
--   * game.card_table_live — the round in play at a watched table, as its record so far: the same bytes a settlement
--     writes into game.card_round.record (the deal, every hand, every move), read by the admin's replay reader. Written by
--     the host (platform_app), deleted once nobody watches or no round plays. Read by the admin alone.
--   * game.card_void_order — the admin orders an operator's void of a round (quarantined, in doubt, or whose host is
--     gone): the worker carries it out with the operator void it already has (CardTableStore.OperatorVoidAsync, as
--     tables-void does) and writes the answer. One order a round; a refused one may be ordered again.
--   * card_table_actor — the NOLOGIN owner of the three functions the admin calls (CLAUDE.md §3.3).
--
-- No foreign key to game.card_round or game.card_table: P7b compaction deletes old rounds (a void order outlives its
-- round), and a key to card_table would lock that busy table at the deploy. The functions check what they name.
-- Live-safe: new tables, a role, functions and grants; no lock a running round holds.

CREATE TABLE game.card_table_watch (
    table_id  bigint      PRIMARY KEY,
    asked_at  timestamptz NOT NULL,
    asked_by  text        NOT NULL,
    CONSTRAINT ck_card_table_watch_by CHECK (length(btrim(asked_by)) BETWEEN 1 AND 100)
);

CREATE TABLE game.card_table_live (
    table_id      bigint      PRIMARY KEY,
    round_id      bigint      NOT NULL,
    written_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    record_format smallint    NOT NULL,
    record        bytea       NOT NULL
);

CREATE TABLE game.card_void_order (
    round_id    bigint      PRIMARY KEY,
    asked_by    text        NOT NULL,
    note        text        NOT NULL,
    asked_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- 0 waiting · 1 voided · 2 refused (answer says why).
    status      smallint    NOT NULL DEFAULT 0,
    answer      text,
    -- The worker's passes over it: each one with an outcome it could not tell leaves it waiting, under the same round.
    tries       integer     NOT NULL DEFAULT 0,
    answered_at timestamptz,
    CONSTRAINT ck_card_void_order_status CHECK (status IN (0, 1, 2) AND (status = 0) = (answered_at IS NULL)),
    -- What card_round.voided_by / void_note take (ck_card_round_voided_by).
    CONSTRAINT ck_card_void_order_by     CHECK (length(btrim(asked_by)) BETWEEN 1 AND 100 AND length(btrim(note)) BETWEEN 1 AND 500),
    CONSTRAINT ck_card_void_order_tries  CHECK (tries >= 0)
);

CREATE INDEX ix_card_void_order_waiting ON game.card_void_order (asked_at) WHERE status = 0;

-- ---------------------------------------------------------------------------------------------------
-- card_table_actor: the NOLOGIN owner of the three functions, a member of nothing.
-- ---------------------------------------------------------------------------------------------------
DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'card_table_actor') THEN
        CREATE ROLE card_table_actor;
    END IF;

    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'card_table_actor'::regrole OR m.roleid = 'card_table_actor'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'card_table_actor must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE card_table_actor NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

-- ---------------------------------------------------------------------------------------------------
-- watch: an open table's watch asked again now; false for a table that is not open.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_watch_card_table(p_table bigint, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.card_table AS t WHERE t.id = p_table AND t.status = 1) THEN
        RETURN false;
    END IF;

    INSERT INTO game.card_table_watch AS w (table_id, asked_at, asked_by)
    VALUES (p_table, clock_timestamp(), p_by)
    ON CONFLICT (table_id) DO UPDATE SET asked_at = excluded.asked_at, asked_by = excluded.asked_by;
    RETURN true;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- close: asks the host of an open table to close it (TableHost reads close_requested_at at its heartbeat; the table voids
-- and refunds a round still playing, then closes). 'asking' when this call asked, 'asked' when an ask was there already,
-- 'closed' for a closed table, 'none' for no table.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_close_card_table(p_table bigint)
    RETURNS text
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_status smallint;
BEGIN
    -- The state moves by a conditional update, its row count the answer (CLAUDE.md rule 18).
    UPDATE game.card_table AS t
       SET close_requested_at = clock_timestamp()
     WHERE t.id = p_table AND t.status = 1 AND t.close_requested_at IS NULL;
    IF FOUND THEN
        RETURN 'asking';
    END IF;

    SELECT t.status INTO v_status FROM game.card_table AS t WHERE t.id = p_table;
    RETURN CASE WHEN v_status IS NULL THEN 'none' WHEN v_status = 1 THEN 'asked' ELSE 'closed' END;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- void order: the worker's operator void of a round, ordered. 'ordered' when this call ordered it (anew after a refusal),
-- 'waiting' when an order waits already, 'settled' / 'voided' for a round that ended so, 'none' for no round.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_order_card_void(p_round bigint, p_by text, p_note text)
    RETURNS text
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_status smallint;
BEGIN
    SELECT r.status INTO v_status FROM game.card_round AS r WHERE r.id = p_round;
    IF v_status IS NULL THEN
        RETURN 'none';
    ELSIF v_status = 2 THEN
        RETURN 'settled';
    ELSIF v_status = 3 THEN
        RETURN 'voided';
    END IF;

    INSERT INTO game.card_void_order AS o (round_id, asked_by, note)
    VALUES (p_round, p_by, p_note)
    ON CONFLICT (round_id) DO UPDATE
        SET asked_by = excluded.asked_by, note = excluded.note, asked_at = clock_timestamp(),
            status = 0, answer = NULL, answered_at = NULL, tries = 0
      WHERE o.status = 2;
    RETURN CASE WHEN FOUND THEN 'ordered' ELSE 'waiting' END;
END
$$;

REVOKE ALL ON FUNCTION game.admin_watch_card_table(bigint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_close_card_table(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_order_card_void(bigint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_watch_card_table(bigint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_close_card_table(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_order_card_void(bigint, text, text) TO backoffice_app;

GRANT USAGE ON SCHEMA game TO card_table_actor;
GRANT SELECT (id, status, close_requested_at), UPDATE (close_requested_at) ON game.card_table TO card_table_actor;
GRANT SELECT (id, status) ON game.card_round TO card_table_actor;
GRANT SELECT, INSERT (table_id, asked_at, asked_by), UPDATE (asked_at, asked_by) ON game.card_table_watch TO card_table_actor;
GRANT SELECT, INSERT (round_id, asked_by, note), UPDATE (asked_by, note, asked_at, status, answer, answered_at, tries)
    ON game.card_void_order TO card_table_actor;
ALTER FUNCTION game.admin_watch_card_table(bigint, text) OWNER TO card_table_actor;
ALTER FUNCTION game.admin_close_card_table(bigint) OWNER TO card_table_actor;
ALTER FUNCTION game.admin_order_card_void(bigint, text, text) OWNER TO card_table_actor;

-- The admin reads; the game host writes the live records of its tables; the worker answers the orders.
GRANT SELECT ON game.card_table_watch, game.card_table_live, game.card_void_order TO backoffice_app;
GRANT SELECT ON game.card_table_watch TO platform_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON game.card_table_live TO platform_app;
GRANT SELECT, UPDATE (status, answer, answered_at, tries) ON game.card_void_order TO platform_app;
