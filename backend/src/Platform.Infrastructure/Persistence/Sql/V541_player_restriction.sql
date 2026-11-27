-- V541 (stamp 20261127121000): the admin's player detail page, part B1 — the account (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3, §6; the
-- owner, 2026-11-27, §9.0).
--
--   * identity.player_restriction: the admin's restrictions of a person, one row each, never deleted — 1 a lock (until a time, or
--     for good), 2 a ban from one game (part B2), 3 a ban from chat (part B3: every game, or one), 4 the account closed for good. A row
--     is in force while not lifted and not past its until; a change lifts the row in force and writes another, so the history stays.
--   * identity.player.status gains 3, CLOSED: locked for good (LoginStateSql reads any status but 1 as locked: every sign-in, socket
--     and REST request refuses it — an access token is judged by its login each request — and so do the money transactions that ask
--     the login's state inside them; those that do not — Blackjack's, Xì Dách's, Poker AOF's, Chắn's, Cờ Úp's, Bắn Cá's top-up, the
--     safe's, a giftcode's, the cashier's — run on a socket the bus and the sweep close, or a REST request authenticated just before);
--     the boards hide it. The owner's Q8.
--   * identity.login.revoke_reason gains 8, ENDED BY AN ADMIN (a lock, a forced logout, a new password, a new name): LoginEnd.AdminEnded,
--     its words "Phiên đăng nhập đã kết thúc. Vui lòng đăng nhập lại." (§8). A build that does not know it reads it as ended.
--   * The admin host writes through SECURITY DEFINER functions owned by player_admin, a new NOLOGIN role, a member of nothing; each
--     takes the player's row first (an UPDATE of it, or FOR NO KEY UPDATE where nothing of it changes: the password sign-in's FOR NO
--     KEY UPDATE waits for either, and a sign-in that took it first is revoked after — docs/THIET-KE-P4.md:697-706), then revokes the
--     player's logins, in READ COMMITTED (a fresh snapshot after the wait); the admin host writes its audit.event
--     in that same transaction and tells the game hosts after COMMIT (player.locked, login.ended).
--   * The display name of a person changes (the owner, Q3, 2026-11-27): V017's "a person's names are theirs and never change behind
--     them" no longer holds for an admin — with its forced logout and its audit row; the bots' renamer is untouched.
--   * The worker lifts the locks past their time (identity.lift_expired_locks): a lock outlives its until while no worker runs.
--
-- Live: a role, a table, functions and grants; two CHECKs widened. A CHECK replaced takes ACCESS EXCLUSIVE on identity.player, then on
-- identity.login, until the migration commits (its one transaction), and scans each: both are small (people, bots and crowd names; logins
-- 180 days back), the scans take milliseconds, and the sign-ins and money transactions that wait for them wait that long.

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'player_admin') THEN
        CREATE ROLE player_admin NOLOGIN;
    END IF;

    -- A member of the role would borrow its writes of a player's status, password and name; the role a member of anything could do
    -- more than this file says. Refused loudly, both ways, never revoked silently.
    IF EXISTS (
        SELECT 1
          FROM pg_catalog.pg_auth_members AS m
          JOIN pg_catalog.pg_roles AS r ON r.oid = 'player_admin'::regrole
         WHERE m.member = r.oid OR m.roleid = r.oid)
    THEN
        RAISE EXCEPTION 'player_admin must not be a member of any role, nor have members';
    END IF;
END
$$;

ALTER ROLE player_admin NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

-- 3: closed for good.
ALTER TABLE identity.player DROP CONSTRAINT ck_player_status, ADD CONSTRAINT ck_player_status CHECK (status IN (1, 2, 3));

-- 8: ended by an admin.
ALTER TABLE identity.login DROP CONSTRAINT ck_login_revoke_reason, ADD CONSTRAINT ck_login_revoke_reason CHECK (revoke_reason IN (1, 2, 3, 8));

CREATE TABLE identity.player_restriction (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    player_id    bigint      NOT NULL,
    player_kind  smallint    NOT NULL DEFAULT 1,
    -- 1 a lock · 2 a ban from a game · 3 a ban from chat · 4 closed for good.
    what         smallint    NOT NULL,
    -- The game of a game ban (always), of a chat ban (or NULL: every game); never of a lock or a closing.
    game_id      smallint,
    -- NULL: for good.
    until        timestamptz,
    reason       text        NOT NULL,
    set_at       timestamptz NOT NULL DEFAULT clock_timestamp(),
    set_by       bigint      NOT NULL,
    -- Lifted by an admin (lifted_by), or by the machine when its time came (lifted_by NULL).
    lifted_at    timestamptz,
    lifted_by    bigint,
    lift_reason  text,
    CONSTRAINT fk_player_restriction_person FOREIGN KEY (player_id, player_kind) REFERENCES identity.player (id, kind),
    CONSTRAINT ck_player_restriction_person CHECK (player_kind = 1),
    CONSTRAINT ck_player_restriction_what CHECK (what IN (1, 2, 3, 4)),
    CONSTRAINT ck_player_restriction_game CHECK (CASE what WHEN 2 THEN game_id IS NOT NULL WHEN 3 THEN true ELSE game_id IS NULL END),
    CONSTRAINT ck_player_restriction_closed CHECK (what <> 4 OR (until IS NULL AND lifted_at IS NULL)),
    CONSTRAINT ck_player_restriction_until CHECK (until IS NULL OR until > set_at),
    CONSTRAINT ck_player_restriction_reason CHECK (reason = btrim(reason) AND char_length(reason) BETWEEN 1 AND 500),
    CONSTRAINT ck_player_restriction_lift CHECK (
        (lifted_at IS NULL AND lifted_by IS NULL AND lift_reason IS NULL)
        OR (lifted_at IS NOT NULL AND (lift_reason IS NULL OR (lift_reason = btrim(lift_reason) AND char_length(lift_reason) BETWEEN 1 AND 500))))
);

-- One row not lifted a player, a kind of restriction and a game (0: none, or every game).
CREATE UNIQUE INDEX uq_player_restriction_in_force ON identity.player_restriction (player_id, what, coalesce(game_id, 0)) WHERE lifted_at IS NULL;
-- A player's history, newest first.
CREATE INDEX ix_player_restriction_player ON identity.player_restriction (player_id, id DESC);
-- The worker's pick: the locks with a time, not lifted.
CREATE INDEX ix_player_restriction_due ON identity.player_restriction (until) WHERE lifted_at IS NULL AND what = 1 AND until IS NOT NULL;

GRANT USAGE ON SCHEMA identity TO player_admin;
GRANT SELECT (id, kind, username, status) ON identity.player TO player_admin;
GRANT UPDATE (status, password_hash, display_name) ON identity.player TO player_admin;
GRANT SELECT (id, player_id, revoked_at) ON identity.login TO player_admin;
GRANT UPDATE (revoked_at, revoke_reason) ON identity.login TO player_admin;
GRANT SELECT, INSERT ON identity.player_restriction TO player_admin;
GRANT UPDATE (lifted_at, lifted_by, lift_reason) ON identity.player_restriction TO player_admin;

-- The game hosts and the sign-in read what is in force (part B2's gates, the lock's until in the sign-in's words); the admin page reads it.
GRANT SELECT (id, player_id, what, game_id, until, lifted_at) ON identity.player_restriction TO platform_app;
GRANT SELECT ON identity.player_restriction TO admin_board_reader;

-- Revokes the player's logins not revoked yet, as ended by an admin: their ids, for login.ended after COMMIT.
CREATE FUNCTION identity.end_player_logins(p_player bigint)
    RETURNS bigint[]
    LANGUAGE sql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        UPDATE identity.login AS l
           SET revoked_at = clock_timestamp(), revoke_reason = 8
         WHERE l.player_id = p_player AND l.revoked_at IS NULL
        RETURNING l.id)
    SELECT coalesce(array_agg(ended.id ORDER BY ended.id), '{}') FROM ended
$$;

-- The reason a write carries, trimmed: 1 to 500 characters, or 22023.
CREATE FUNCTION identity.restriction_reason(p_reason text)
    RETURNS text
    LANGUAGE plpgsql
    IMMUTABLE
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF p_reason IS NULL OR char_length(btrim(p_reason)) NOT BETWEEN 1 AND 500 THEN
        RAISE EXCEPTION 'a reason of 1 to 500 characters' USING ERRCODE = '22023';
    END IF;
    RETURN btrim(p_reason);
END
$$;

-- Locks a person, until a time or for good, and ends its logins. The lock in force, if any, is lifted and replaced (its history kept).
-- PLR01: no such person. PLR02: the account is closed for good (nothing to lock).
CREATE FUNCTION identity.admin_lock_player(p_player bigint, p_until timestamptz, p_reason text, p_by bigint)
    RETURNS TABLE (restriction_id bigint, ended_logins bigint[])
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    why  text := identity.restriction_reason(p_reason);
    made bigint;
BEGIN
    IF p_until IS NOT NULL AND p_until <= clock_timestamp() THEN
        RAISE EXCEPTION 'a lock''s time must be ahead' USING ERRCODE = '22023';
    END IF;

    -- The player's row first, before anything else: the sign-in's lock waits for it.
    UPDATE identity.player AS p SET status = 2 WHERE p.id = p_player AND p.kind = 1 AND p.status IN (1, 2);
    IF NOT FOUND THEN
        IF EXISTS (SELECT 1 FROM identity.player AS p WHERE p.id = p_player AND p.kind = 1 AND p.status = 3) THEN
            RAISE EXCEPTION 'player % is closed', p_player USING ERRCODE = 'PLR02';
        END IF;
        RAISE EXCEPTION 'no person %', p_player USING ERRCODE = 'PLR01';
    END IF;

    UPDATE identity.player_restriction AS r
       SET lifted_at = clock_timestamp(), lifted_by = p_by, lift_reason = 'Thay bằng lần khoá mới'
     WHERE r.player_id = p_player AND r.what = 1 AND r.lifted_at IS NULL;
    INSERT INTO identity.player_restriction (player_id, what, until, reason, set_by)
    VALUES (p_player, 1, p_until, why, p_by)
    RETURNING id INTO made;

    RETURN QUERY SELECT made, identity.end_player_logins(p_player);
END
$$;

-- Unlocks a locked person: every lock lifted, the status active again. Its logins stay ended (revoked at the lock): it signs in again.
-- False: not locked (active already). PLR01: no such person. PLR02: closed for good — a closing is never undone here.
CREATE FUNCTION identity.admin_unlock_player(p_player bigint, p_reason text, p_by bigint)
    RETURNS boolean
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    why text := identity.restriction_reason(p_reason);
    was smallint;
BEGIN
    SELECT p.status INTO was FROM identity.player AS p WHERE p.id = p_player AND p.kind = 1 FOR NO KEY UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'no person %', p_player USING ERRCODE = 'PLR01';
    ELSIF was = 3 THEN
        RAISE EXCEPTION 'player % is closed', p_player USING ERRCODE = 'PLR02';
    ELSIF was = 1 THEN
        RETURN false;
    END IF;

    UPDATE identity.player_restriction AS r
       SET lifted_at = clock_timestamp(), lifted_by = p_by, lift_reason = why
     WHERE r.player_id = p_player AND r.what = 1 AND r.lifted_at IS NULL;
    UPDATE identity.player AS p SET status = 1 WHERE p.id = p_player AND p.status = 2;
    RETURN true;
END
$$;

-- Ends a person's logins (a forced logout): its ids. PLR01: no such person.
CREATE FUNCTION identity.admin_end_logins(p_player bigint)
    RETURNS bigint[]
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    -- The row first, as every write here: a sign-in racing it opens its login before or after, never between.
    PERFORM 1 FROM identity.player AS p WHERE p.id = p_player AND p.kind = 1 FOR NO KEY UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'no person %', p_player USING ERRCODE = 'PLR01';
    END IF;
    RETURN identity.end_player_logins(p_player);
END
$$;

-- A new password's hash (computed by the admin host, never the password), and the person's logins ended. PLR01: no such person.
CREATE FUNCTION identity.admin_set_password(p_player bigint, p_hash text)
    RETURNS bigint[]
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF p_hash IS NULL OR char_length(p_hash) NOT BETWEEN 20 AND 500 THEN
        RAISE EXCEPTION 'not a password hash' USING ERRCODE = '22023';
    END IF;
    UPDATE identity.player AS p SET password_hash = p_hash WHERE p.id = p_player AND p.kind = 1;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'no person %', p_player USING ERRCODE = 'PLR01';
    END IF;
    RETURN identity.end_player_logins(p_player);
END
$$;

-- A new display name (V003's rules hold it: a-z0-9, 6 to 15, unique, not the username — their violations raise as they are), and the
-- person's logins ended so that the new name shows at once. PLR01: no such person.
CREATE FUNCTION identity.admin_rename_player(p_player bigint, p_display_name text)
    RETURNS bigint[]
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    UPDATE identity.player AS p SET display_name = p_display_name WHERE p.id = p_player AND p.kind = 1;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'no person %', p_player USING ERRCODE = 'PLR01';
    END IF;
    RETURN identity.end_player_logins(p_player);
END
$$;

-- Closes a person's account for good (the owner's Q8: locked for good, hidden from the boards; its money stays): status 3, the lock in
-- force lifted and a closing written, its logins ended. PLR01: no such person. PLR02: closed already.
CREATE FUNCTION identity.admin_close_player(p_player bigint, p_reason text, p_by bigint)
    RETURNS TABLE (restriction_id bigint, ended_logins bigint[])
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    why  text := identity.restriction_reason(p_reason);
    made bigint;
BEGIN
    UPDATE identity.player AS p SET status = 3 WHERE p.id = p_player AND p.kind = 1 AND p.status IN (1, 2);
    IF NOT FOUND THEN
        IF EXISTS (SELECT 1 FROM identity.player AS p WHERE p.id = p_player AND p.kind = 1 AND p.status = 3) THEN
            RAISE EXCEPTION 'player % is closed', p_player USING ERRCODE = 'PLR02';
        END IF;
        RAISE EXCEPTION 'no person %', p_player USING ERRCODE = 'PLR01';
    END IF;

    UPDATE identity.player_restriction AS r
       SET lifted_at = clock_timestamp(), lifted_by = p_by, lift_reason = 'Đóng tài khoản vĩnh viễn'
     WHERE r.player_id = p_player AND r.what = 1 AND r.lifted_at IS NULL;
    INSERT INTO identity.player_restriction (player_id, what, reason, set_by)
    VALUES (p_player, 4, why, p_by)
    RETURNING id INTO made;

    RETURN QUERY SELECT made, identity.end_player_logins(p_player);
END
$$;

-- The worker's turn: the locks past their time lifted by the machine, and each of their players active again when no lock is in force
-- (a closed one never). The players' rows are taken in id order, as every write here takes one: no turn waits on another in a circle.
-- Returns how many players came back.
CREATE FUNCTION identity.lift_expired_locks()
    RETURNS integer
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    due    bigint[];
    active integer;
BEGIN
    SELECT coalesce(array_agg(p.id ORDER BY p.id), '{}')
      INTO due
      FROM (SELECT p.id
              FROM identity.player AS p
             WHERE p.id IN (SELECT r.player_id FROM identity.player_restriction AS r
                             WHERE r.what = 1 AND r.lifted_at IS NULL AND r.until IS NOT NULL AND r.until <= clock_timestamp())
             ORDER BY p.id
               FOR NO KEY UPDATE OF p) AS p;
    IF cardinality(due) = 0 THEN
        RETURN 0;
    END IF;

    UPDATE identity.player_restriction AS r
       SET lifted_at = clock_timestamp()
     WHERE r.player_id = ANY (due) AND r.what = 1 AND r.lifted_at IS NULL AND r.until IS NOT NULL AND r.until <= clock_timestamp();
    UPDATE identity.player AS p
       SET status = 1
     WHERE p.id = ANY (due) AND p.status = 2
       AND NOT EXISTS (SELECT 1 FROM identity.player_restriction AS r
                        WHERE r.player_id = p.id AND r.what IN (1, 4) AND r.lifted_at IS NULL);
    GET DIAGNOSTICS active = ROW_COUNT;
    RETURN active;
END
$$;

-- A player's restrictions, newest first: the page's history and what is in force (the admin host reads them through admin_board_reader).
CREATE FUNCTION identity.admin_player_restrictions(p_player bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'id', r.id, 'what', r.what, 'gameId', r.game_id, 'until', r.until, 'reason', r.reason, 'setAt', r.set_at, 'setBy', r.set_by,
               'liftedAt', r.lifted_at, 'liftedBy', r.lifted_by, 'liftReason', r.lift_reason,
               'inForce', r.lifted_at IS NULL AND (r.until IS NULL OR r.until > clock_timestamp()))
             ORDER BY r.id DESC), '[]'::jsonb)
      FROM identity.player_restriction AS r
     WHERE r.player_id = p_player
$$;

ALTER FUNCTION identity.end_player_logins(bigint) OWNER TO player_admin;
ALTER FUNCTION identity.restriction_reason(text) OWNER TO player_admin;
ALTER FUNCTION identity.admin_lock_player(bigint, timestamptz, text, bigint) OWNER TO player_admin;
ALTER FUNCTION identity.admin_unlock_player(bigint, text, bigint) OWNER TO player_admin;
ALTER FUNCTION identity.admin_end_logins(bigint) OWNER TO player_admin;
ALTER FUNCTION identity.admin_set_password(bigint, text) OWNER TO player_admin;
ALTER FUNCTION identity.admin_rename_player(bigint, text) OWNER TO player_admin;
ALTER FUNCTION identity.admin_close_player(bigint, text, bigint) OWNER TO player_admin;
ALTER FUNCTION identity.lift_expired_locks() OWNER TO player_admin;
ALTER FUNCTION identity.admin_player_restrictions(bigint) OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION identity.end_player_logins(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.restriction_reason(text) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_lock_player(bigint, timestamptz, text, bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_unlock_player(bigint, text, bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_end_logins(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_set_password(bigint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_rename_player(bigint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_close_player(bigint, text, bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.lift_expired_locks() FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_player_restrictions(bigint) FROM PUBLIC;

GRANT EXECUTE ON FUNCTION identity.admin_lock_player(bigint, timestamptz, text, bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_unlock_player(bigint, text, bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_end_logins(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_set_password(bigint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_rename_player(bigint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_close_player(bigint, text, bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_player_restrictions(bigint) TO backoffice_app;
-- The worker's turn runs as the runtime role.
GRANT EXECUTE ON FUNCTION identity.lift_expired_locks() TO platform_app;
