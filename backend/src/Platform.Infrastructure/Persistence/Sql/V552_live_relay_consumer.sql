-- Live core lane, the relay's step 3 (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1, §10): the receiving servers a source hands its changes to, each
-- with a key of its own. V552 (stamp 20261128102000). No money here.
--
-- A key is 256 random bits from the cryptographic generator, shown once by the worker's command (live-relay-key add <name>); the table
-- keeps only its SHA-256, as the C5 agent tickets do (V359). One live key a name: revoked (live-relay-key revoke <name>), the name may take
-- a new one; a revoked key is never accepted again. The Api's relay endpoint finds the consumer by the key's hash and notes when it last
-- called (at most once a minute).
--
-- A key is given and revoked through two SECURITY DEFINER functions of a NOLOGIN live_relay_keeper of their own (CLAUDE.md §3.3): the
-- runtime role executes them, and may otherwise only read the consumers and note a call — it inserts no consumer, revokes none and
-- un-revokes none by itself.
-- Live-safe: a new role, table, functions and grants.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'live_relay_keeper') THEN
        CREATE ROLE live_relay_keeper;
    END IF;

    -- A member of live_relay_keeper could give keys outside the functions; live_relay_keeper a member of anything could do more than this
    -- file says. Refused loudly, never revoked silently (V504, V512, V515).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'live_relay_keeper'::regrole OR m.roleid = 'live_relay_keeper'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'live_relay_keeper must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE live_relay_keeper NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

CREATE TABLE game.live_relay_consumer (
    -- SHA-256 of the key (never the key): what a call is found by.
    key_hash     bytea       NOT NULL PRIMARY KEY,
    -- The receiving server, as the operator named it ("staging-a", "vps-2").
    name         text        NOT NULL,
    created_at   timestamptz NOT NULL DEFAULT clock_timestamp(),
    revoked_at   timestamptz,
    -- When the server last called (the Api notes it at most once a minute).
    last_seen_at timestamptz,
    CONSTRAINT ck_live_relay_consumer_key CHECK (length(key_hash) = 32),
    CONSTRAINT ck_live_relay_consumer_name CHECK (name ~ '^[a-z0-9][a-z0-9-]{0,47}$'),
    CONSTRAINT ck_live_relay_consumer_times CHECK ((revoked_at IS NULL OR revoked_at >= created_at) AND (last_seen_at IS NULL OR last_seen_at >= created_at))
);

-- One live key a name.
CREATE UNIQUE INDEX uq_live_relay_consumer_live_name ON game.live_relay_consumer (name) WHERE revoked_at IS NULL;

GRANT USAGE ON SCHEMA game TO live_relay_keeper;
GRANT SELECT (key_hash, name, revoked_at), INSERT (key_hash, name), UPDATE (revoked_at) ON game.live_relay_consumer TO live_relay_keeper;
GRANT SELECT (key_hash, name, created_at, revoked_at, last_seen_at), UPDATE (last_seen_at) ON game.live_relay_consumer TO platform_app;

-- Gives <p_name> the key whose SHA-256 is <p_key_hash>. A name that has a live key keeps it: LRL02, nothing written (revoke it first).
CREATE FUNCTION game.live_relay_add_key(p_name text, p_key_hash bytea) RETURNS void
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM game.live_relay_consumer AS c WHERE c.name = p_name AND c.revoked_at IS NULL) THEN
        RAISE EXCEPTION 'live relay consumer % already has a key: revoke it first', p_name USING ERRCODE = 'LRL02';
    END IF;

    INSERT INTO game.live_relay_consumer (key_hash, name) VALUES (p_key_hash, p_name);
EXCEPTION
    WHEN unique_violation THEN
        -- The live name raced another add, or the very hash exists already (never, for 256 random bits).
        RAISE EXCEPTION 'live relay consumer % already has a key: revoke it first', p_name USING ERRCODE = 'LRL02';
END
$$;

-- Revokes <p_name>'s live key; the number revoked (1, or 0 when it had none).
CREATE FUNCTION game.live_relay_revoke_key(p_name text) RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    revoked integer;
BEGIN
    UPDATE game.live_relay_consumer AS c SET revoked_at = clock_timestamp() WHERE c.name = p_name AND c.revoked_at IS NULL;
    GET DIAGNOSTICS revoked = ROW_COUNT;
    RETURN revoked;
END
$$;

ALTER FUNCTION game.live_relay_add_key(text, bytea) OWNER TO live_relay_keeper;
ALTER FUNCTION game.live_relay_revoke_key(text) OWNER TO live_relay_keeper;
REVOKE ALL ON FUNCTION game.live_relay_add_key(text, bytea) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.live_relay_revoke_key(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.live_relay_add_key(text, bytea) TO platform_app;
GRANT EXECUTE ON FUNCTION game.live_relay_revoke_key(text) TO platform_app;
