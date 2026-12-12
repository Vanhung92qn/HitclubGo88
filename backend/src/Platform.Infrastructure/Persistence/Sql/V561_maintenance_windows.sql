-- V561 (stamp 20261212110000): B10 of the operations upgrade, the light one (docs/THIET-KE-VONG-DOI-DU-LIEU.md §23; the owner, 2026-12-12).
-- A schedule of maintenance windows, set from the panel instead of a switch flipped by hand at the hour:
--
--   * game.maintenance_window: one window a row, from starts_at to ends_at — of ONE GAME (game_id) or of THE WHOLE SITE (game_id NULL).
--     A game's window closes the game's switch at its start, through the switch's own statement (GameSwitchStore.ToggleAsync, as the
--     admin and the worker's game-switch: no new round opens, a round in play plays on), and opens it again at its end — only when the
--     window's close changed the switch and nobody changed it since: a game the admin had closed by hand stays closed. The site's window
--     ends, at every pass of the worker while it runs, every login of a person (kind 1) who is not on the pass list (revoke_reason 9,
--     MAINTENANCE), and the sign-in refuses such a person while it runs. Bots and crowd names are never touched (the card bots' reserve
--     needs their logins alive; BotLoginKeeper keeps them).
--     Two windows of one target never overlap: an EXCLUDE on (target, period) — the target as a one-point int4range (-1 the site), so no
--     btree_gist — among the windows in force: not cancelled, or cancelled while running and not ended yet by the worker (its game's
--     switch still waits to be opened again by it: a window that began then would find its game closed by another).
--     A cancel before the start: the window never runs. While it runs: the worker ends it at its next pass.
--   * game.maintenance_pass: the persons let in while the site's window runs — an explicit list (CLAUDE.md rule 5: declared, never
--     inferred from a name). Seeded with the owner's four accounts by their exact names (CLAUDE.md, "Bối cảnh dự án": admingame …
--     admingame4); a database without them seeds none. The test accounts (leadqa…, e2e…) are not on it: the owner adds them if they want.
--   * identity.login.revoke_reason gains 9, ENDED FOR A MAINTENANCE: LoginEnd.Maintenance. A build that does not know it reads it as ended.
--
-- Writers. The page (backoffice_app) through SECURITY DEFINER functions of a NOLOGIN role of its own, maintenance_admin (V030's boundary;
-- V490's, V556's, V560's pattern), audited by the page in the same transaction: a window created (idempotent on the page's request id) or
-- cancelled, a person added to the pass list or taken off it. The worker as the runtime role, straight: a window's progress (began_at,
-- closed_switch, ended_at), the switches, the logins. The sign-in (the API) and the game hosts' lobby ticker read (platform_app).
--
-- Times: the database's clock — the worker, the sign-in and the page judge a window by it. Live: a role, two tables, functions and grants;
-- one CHECK widened, which takes ACCESS EXCLUSIVE on identity.login until the migration commits and scans it (logins 180 days back,
-- milliseconds, as V541's).

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'maintenance_admin') THEN
        CREATE ROLE maintenance_admin;
    END IF;

    -- A member of maintenance_admin could schedule a site's window as any admin, or let anyone in; maintenance_admin a member of anything
    -- could do more than this file says. Refused loudly, never revoked silently (V490, V512, V556, V560).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'maintenance_admin'::regrole OR m.roleid = 'maintenance_admin'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'maintenance_admin must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE maintenance_admin NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

ALTER TABLE identity.login DROP CONSTRAINT ck_login_revoke_reason, ADD CONSTRAINT ck_login_revoke_reason CHECK (revoke_reason IN (1, 2, 3, 8, 9));

CREATE TABLE game.maintenance_window (
    id                 bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The window's idempotency key: made by the page for one click, sent again unchanged.
    request_id         uuid        NOT NULL,
    -- The game whose switch the window closes; NULL: the whole site.
    game_id            smallint    REFERENCES game.game_switch (game_id),
    starts_at          timestamptz NOT NULL,
    ends_at            timestamptz NOT NULL,
    note               text,
    -- The admin who scheduled it (backoffice.admin_user) and their name then.
    created_by         bigint      NOT NULL,
    created_by_name    text        NOT NULL,
    created_at         timestamptz NOT NULL DEFAULT now(),
    cancelled_at       timestamptz,
    cancelled_by       bigint,
    cancelled_by_name  text,
    -- The worker's progress. began_at: when it began the window (a game's: closed its switch, or found it closed already). closed_switch:
    -- a game's window, whether that close changed the switch — it opens it again only then. ended_at: when it ended the window (its game's
    -- switch opened again, or left as it was), or found its time gone by while no worker ran (began_at NULL then).
    began_at           timestamptz,
    closed_switch      boolean,
    ended_at           timestamptz,
    CONSTRAINT uq_maintenance_window_request UNIQUE (request_id),
    CONSTRAINT ck_maintenance_window_period CHECK (starts_at < ends_at AND ends_at - starts_at <= interval '7 days'),
    CONSTRAINT ck_maintenance_window_note CHECK (note IS NULL OR length(note) BETWEEN 1 AND 200),
    CONSTRAINT ck_maintenance_window_name CHECK (length(created_by_name) BETWEEN 1 AND 64),
    CONSTRAINT ck_maintenance_window_cancel CHECK (
        (cancelled_at IS NULL) = (cancelled_by IS NULL) AND (cancelled_at IS NULL) = (cancelled_by_name IS NULL)
        AND (cancelled_by_name IS NULL OR length(cancelled_by_name) BETWEEN 1 AND 64)),
    -- Begun: a game's window knows whether its close changed the switch; a site's never says it. Ended after it began, if it began.
    CONSTRAINT ck_maintenance_window_began CHECK (
        CASE WHEN began_at IS NULL OR game_id IS NULL THEN closed_switch IS NULL ELSE closed_switch IS NOT NULL END),
    CONSTRAINT ck_maintenance_window_ended CHECK (ended_at IS NULL OR began_at IS NULL OR ended_at >= began_at),
    CONSTRAINT ex_maintenance_window_overlap EXCLUDE USING gist (
        int4range(coalesce(game_id::integer, -1), coalesce(game_id::integer, -1), '[]') WITH &&,
        tstzrange(starts_at, ends_at) WITH &&)
        WHERE (cancelled_at IS NULL OR (began_at IS NOT NULL AND ended_at IS NULL))
);

-- The page's list, newest first; the worker's look at what is to begin or end is over a few rows a month.
CREATE INDEX ix_maintenance_window_starts ON game.maintenance_window (starts_at);

CREATE TABLE game.maintenance_pass (
    player_id      bigint      PRIMARY KEY,
    kind           smallint    NOT NULL DEFAULT 1,
    -- The admin who added the person (backoffice.admin_user); NULL: this migration's seed.
    added_by       bigint,
    added_by_name  text        NOT NULL,
    added_at       timestamptz NOT NULL DEFAULT now(),
    note           text,
    CONSTRAINT ck_maintenance_pass_person CHECK (kind = 1),
    CONSTRAINT ck_maintenance_pass_name CHECK (length(added_by_name) BETWEEN 1 AND 64),
    CONSTRAINT ck_maintenance_pass_note CHECK (note IS NULL OR length(note) BETWEEN 1 AND 200),
    -- A person, never a bot or a crowd name (V490's anchor uq_player_id_kind).
    CONSTRAINT fk_maintenance_pass_player FOREIGN KEY (player_id, kind) REFERENCES identity.player (id, kind)
);

-- The owner's four accounts, by their exact names (no pattern: a name that merely looks like theirs is nobody's pass).
INSERT INTO game.maintenance_pass (player_id, added_by_name, note)
SELECT p.id, 'migration V561', 'Tài khoản của chủ dự án'
  FROM identity.player AS p
 WHERE p.kind = 1 AND p.username IN ('admingame', 'admingame2', 'admingame3', 'admingame4')
 ORDER BY p.id;

-- A window of the admin (the page, backoffice_app), audited by the page in the same transaction. Sent again under its request id: the first
-- answer (replayed); another window under that id: MNT01. It starts later than now (MNT02), lasts at most 7 days and ends after it starts
-- (MNT03), names a game with a switch or none (MNT04); one that overlaps a window of the same target in force: 23P01 (the EXCLUDE).
CREATE FUNCTION game.admin_create_maintenance_window(
    p_admin bigint, p_admin_name text, p_request uuid, p_game smallint, p_starts timestamptz, p_ends timestamptz, p_note text)
    RETURNS TABLE (window_id bigint, replayed boolean)
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_found record;
    v_id    bigint;
BEGIN
    IF p_admin IS NULL OR p_admin_name IS NULL OR p_request IS NULL OR p_starts IS NULL OR p_ends IS NULL THEN
        RAISE EXCEPTION 'an admin, its name, a request, a start and an end are required' USING ERRCODE = '22004';
    END IF;

    SELECT w.id, w.game_id, w.starts_at, w.ends_at, w.note, w.created_by
      INTO v_found
      FROM game.maintenance_window AS w
     WHERE w.request_id = p_request;

    IF FOUND THEN
        IF v_found.game_id IS DISTINCT FROM p_game OR v_found.starts_at <> p_starts OR v_found.ends_at <> p_ends
           OR v_found.note IS DISTINCT FROM p_note OR v_found.created_by <> p_admin THEN
            RAISE EXCEPTION 'request % was another window (%)', p_request, v_found.id USING ERRCODE = 'MNT01';
        END IF;

        RETURN QUERY SELECT v_found.id, true;
        RETURN;
    END IF;

    IF p_starts <= clock_timestamp() THEN
        RAISE EXCEPTION 'a window starts later than now' USING ERRCODE = 'MNT02';
    END IF;

    IF p_ends <= p_starts OR p_ends - p_starts > interval '7 days' THEN
        RAISE EXCEPTION 'a window ends after it starts, at most 7 days later' USING ERRCODE = 'MNT03';
    END IF;

    IF p_game IS NOT NULL AND NOT EXISTS (SELECT 1 FROM game.game_switch AS s WHERE s.game_id = p_game) THEN
        RAISE EXCEPTION 'game % has no switch', p_game USING ERRCODE = 'MNT04';
    END IF;

    INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, note, created_by, created_by_name)
    VALUES (p_request, p_game, p_starts, p_ends, p_note, p_admin, p_admin_name)
    RETURNING id INTO v_id;

    RETURN QUERY SELECT v_id, false;
END
$$;

-- A cancel of the admin, audited by the page: 1 cancelled (before its start it never runs; while it runs the worker ends it at its next
-- pass) · 2 cancelled already · 3 over already (ended by the worker, or its time gone by). MNT05: no such window.
CREATE FUNCTION game.admin_cancel_maintenance_window(p_admin bigint, p_admin_name text, p_window bigint)
    RETURNS smallint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_found record;
BEGIN
    IF p_admin IS NULL OR p_admin_name IS NULL OR p_window IS NULL THEN
        RAISE EXCEPTION 'an admin, its name and a window are required' USING ERRCODE = '22004';
    END IF;

    SELECT w.cancelled_at, w.ended_at, w.ends_at INTO v_found FROM game.maintenance_window AS w WHERE w.id = p_window FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'there is no window %', p_window USING ERRCODE = 'MNT05';
    END IF;

    IF v_found.cancelled_at IS NOT NULL THEN
        RETURN 2;
    END IF;

    IF v_found.ended_at IS NOT NULL OR v_found.ends_at <= clock_timestamp() THEN
        RETURN 3;
    END IF;

    UPDATE game.maintenance_window
       SET cancelled_at = clock_timestamp(), cancelled_by = p_admin, cancelled_by_name = p_admin_name
     WHERE id = p_window;
    RETURN 1;
END
$$;

-- A person let in while the site's window runs, by their user name (the page's field), audited by the page: the person's id, and whether
-- this added them (false: on the list already). MNT06: no person by that name (a bot or a crowd name is none).
CREATE FUNCTION game.admin_add_maintenance_pass(p_admin bigint, p_admin_name text, p_username text, p_note text)
    RETURNS TABLE (person bigint, added boolean)
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_player bigint;
    v_count  integer;
BEGIN
    IF p_admin IS NULL OR p_admin_name IS NULL OR p_username IS NULL THEN
        RAISE EXCEPTION 'an admin, its name and a user name are required' USING ERRCODE = '22004';
    END IF;

    SELECT p.id INTO v_player FROM identity.player AS p WHERE p.username = lower(btrim(p_username)) AND p.kind = 1;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'there is no person %', p_username USING ERRCODE = 'MNT06';
    END IF;

    INSERT INTO game.maintenance_pass (player_id, added_by, added_by_name, note)
    VALUES (v_player, p_admin, p_admin_name, p_note)
    ON CONFLICT (player_id) DO NOTHING;
    GET DIAGNOSTICS v_count = ROW_COUNT;

    RETURN QUERY SELECT v_player, v_count = 1;
END
$$;

-- A person taken off the list, audited by the page: whether they were on it.
CREATE FUNCTION game.admin_remove_maintenance_pass(p_admin bigint, p_player bigint)
    RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_count integer;
BEGIN
    IF p_admin IS NULL OR p_player IS NULL THEN
        RAISE EXCEPTION 'an admin and a person are required' USING ERRCODE = '22004';
    END IF;

    DELETE FROM game.maintenance_pass WHERE player_id = p_player;
    GET DIAGNOSTICS v_count = ROW_COUNT;
    RETURN v_count = 1;
END
$$;

ALTER FUNCTION game.admin_create_maintenance_window(bigint, text, uuid, smallint, timestamptz, timestamptz, text) OWNER TO maintenance_admin;
ALTER FUNCTION game.admin_cancel_maintenance_window(bigint, text, bigint) OWNER TO maintenance_admin;
ALTER FUNCTION game.admin_add_maintenance_pass(bigint, text, text, text) OWNER TO maintenance_admin;
ALTER FUNCTION game.admin_remove_maintenance_pass(bigint, bigint) OWNER TO maintenance_admin;

REVOKE ALL ON FUNCTION game.admin_create_maintenance_window(bigint, text, uuid, smallint, timestamptz, timestamptz, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_cancel_maintenance_window(bigint, text, bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_add_maintenance_pass(bigint, text, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_remove_maintenance_pass(bigint, bigint) FROM PUBLIC;

GRANT EXECUTE ON FUNCTION game.admin_create_maintenance_window(bigint, text, uuid, smallint, timestamptz, timestamptz, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_cancel_maintenance_window(bigint, text, bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_add_maintenance_pass(bigint, text, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_remove_maintenance_pass(bigint, bigint) TO backoffice_app;

-- The functions' owner: a window written, read and cancelled; a game's switch looked up; a person found by name; the pass list written,
-- read and cut. Nothing else.
GRANT USAGE ON SCHEMA game, identity TO maintenance_admin;
GRANT SELECT, INSERT (request_id, game_id, starts_at, ends_at, note, created_by, created_by_name),
      UPDATE (cancelled_at, cancelled_by, cancelled_by_name)
    ON game.maintenance_window TO maintenance_admin;
GRANT SELECT (game_id) ON game.game_switch TO maintenance_admin;
GRANT SELECT (id, kind, username) ON identity.player TO maintenance_admin;
GRANT SELECT, INSERT (player_id, added_by, added_by_name, note), DELETE ON game.maintenance_pass TO maintenance_admin;

-- The page reads both.
GRANT SELECT ON game.maintenance_window, game.maintenance_pass TO backoffice_app;

-- The worker, the sign-in and the lobby ticker read both; the worker writes a window's progress — never its content, never a cancel.
GRANT SELECT ON game.maintenance_window, game.maintenance_pass TO platform_app;
GRANT UPDATE (began_at, closed_switch, ended_at) ON game.maintenance_window TO platform_app;
