-- Bot logins (P7, 2026-10-13): a login ends 30 days after it opened however active it is (LoginPolicy.LoginLifetime) —
-- right for a person, who signs in again; a bot never signs in (it has no password sign-in), so every bot login ended
-- on its 30th day and every bot bet was refused from then on ("session ended"). Production's 200 bot logins would all
-- have ended 2026-11-10 between 16:59 and 17:08 UTC. The bot directors already kept their bots' logins from going idle
-- (last_used_at); now they keep them alive as well, through identity.keep_bot_logins, a SECURITY DEFINER function — the
-- runtime role still cannot write expires_at — that does so for bots and nothing else:
--   * only a login not revoked of a player of kind 2 (bot, V003): a person's login keeps its lifetime, and a revoked
--     login stays ended                                                                       (WHERE kind = 2 AND revoked_at)
--   * last_used_at and expires_at only move forward — to the time given, and to that time plus a lifetime of at most
--     30 days — never back; a bot login that had expired lives again from that time                        (GREATEST)
--   * the time is the caller's application clock, as every time of a login is (V003: "never mixed with the database's
--     now()"); a lifetime outside (0, 30 days] is refused                                                   (RAISE)
-- The function belongs to a NOLOGIN role of its own that may read what it judges and write the two times, and nothing
-- else — as V017's bot_renamer.
--
-- Live: a role, column grants on identity.player and identity.login, and a function. A grant waits for no row; a lock it
-- cannot have it gives way to and is tried again, as any migration here (LiveMigration).

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'bot_login_keeper') THEN
        CREATE ROLE bot_login_keeper;
    END IF;

    -- A member of bot_login_keeper could keep any bot logged in; bot_login_keeper a member of anything could do more than
    -- this file says. Refused loudly, never revoked silently (as V002 does for its roles).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'bot_login_keeper'::regrole OR m.roleid = 'bot_login_keeper'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'bot_login_keeper must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE bot_login_keeper NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

GRANT USAGE ON SCHEMA identity TO bot_login_keeper;
GRANT SELECT (id, kind) ON identity.player TO bot_login_keeper;
GRANT SELECT (player_id, revoked_at, last_used_at, expires_at), UPDATE (last_used_at, expires_at) ON identity.login TO bot_login_keeper;

-- Keeps the logins of the bots among p_players in use at p_now and alive until p_now + p_lifetime; returns how many
-- logins it kept (a person among p_players is left as is).
CREATE FUNCTION identity.keep_bot_logins(p_players bigint[], p_now timestamptz, p_lifetime interval) RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    kept integer;
BEGIN
    IF p_now IS NULL OR p_lifetime IS NULL OR p_lifetime <= interval '0' OR p_lifetime > interval '30 days' THEN
        RAISE EXCEPTION 'identity.keep_bot_logins: a time, and a lifetime of more than nothing and at most 30 days, not % and %',
            p_now, p_lifetime
            USING ERRCODE = '22023';
    END IF;

    UPDATE identity.login AS l
       SET last_used_at = greatest(l.last_used_at, p_now),
           expires_at = greatest(l.expires_at, p_now + p_lifetime)
      FROM identity.player AS p
     WHERE p.id = l.player_id
       AND p.kind = 2
       AND l.player_id = ANY (p_players)
       AND l.revoked_at IS NULL;
    GET DIAGNOSTICS kept = ROW_COUNT;
    RETURN kept;
END
$$;

ALTER FUNCTION identity.keep_bot_logins(bigint[], timestamptz, interval) OWNER TO bot_login_keeper;
REVOKE ALL ON FUNCTION identity.keep_bot_logins(bigint[], timestamptz, interval) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION identity.keep_bot_logins(bigint[], timestamptz, interval) TO platform_app;
