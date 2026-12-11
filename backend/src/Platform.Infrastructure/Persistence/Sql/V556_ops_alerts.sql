-- V556 (stamp 20261211100000): B1 of the operations upgrade (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17; the owner, 2026-12-11). What the
-- admin's pages "Bảo trì" and "Máy chủ" warn of is told to the owner on Telegram — nobody has to open them — and healthchecks.io is
-- pinged after every round the worker judged, so a worker or a database that stops judging is told by healthchecks.io itself (a dead
-- man's switch: silence is the alarm).
--
--   * report.ops_bot (one row): the operations bot — ANOTHER bot than the players' (identity.telegram_bot, V490): its token, the chat
--     the alerts go to, healthchecks.io's ping URL, the quiet hours. The token and the ping URL are stored SEALED (AES-256-GCM under
--     TELEGRAM_BOT_KEY of the hosts' .env, each with a purpose of its own): a reader of the table or of a dump does not get them, and
--     the admin's page can write them but never read them back (report.admin_ops_bot returns everything else). Each new token is a new
--     version, checked by the worker (getMe); a new token also forgets the chat, which belonged to the old bot. The chat is bound by a
--     one-time code the page shows as a link (t.me/<bot>?start=<code>), kept here only as its SHA-256, live for 15 minutes. The switch
--     is on only with a token AND a chat (ck_ops_bot_enabled): a new token or an unbind turns it off, so "on" never means "told nobody".
--   * report.ops_alert: the alerts open now, one row each (the worker's state between rounds): when first and last seen, how many
--     rounds in a row seen or missed, and at what level it was last told. A row goes when the alert has been missed three rounds in a
--     row — after its "resolved" message was sent, when it had been told.
--   * report.ops_alert_message: the messages the bot sent (a round's alerts, a test, the binding's confirmation): the page's record,
--     and the hour's cap counts them. The worker deletes its own rows older than 30 days — at most 20 a hour, the table stays small.
--
-- Writers. The admin's page (backoffice_app) through the SECURITY DEFINER functions of a NOLOGIN role of its own, ops_alert_admin (V030's
-- boundary; V490's pattern), each change audited by the page in the same transaction. The worker as the runtime role, straight: what it
-- learned of a token, the chat it bound, its sends and pings, the alerts' state — never the token, the version, the switch, the ping
-- URL or the quiet hours. To judge as the pages do, the runtime role is given SELECT on the three report tables it could not read yet
-- (host_check V512, compaction_attempt V514, host_sample V515); it reads the others already.
--
-- Times: the database's clock (now(), clock_timestamp()), as every row the pages judge was stamped by it. Live-safe: a new role, new
-- tables and functions, and grants; no lock a running round holds.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'ops_alert_admin') THEN
        CREATE ROLE ops_alert_admin;
    END IF;

    -- A member of ops_alert_admin could change the bot's token or redirect its alerts; ops_alert_admin a member of anything could do more
    -- than this file says. Refused loudly, never revoked silently (V490, V512).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'ops_alert_admin'::regrole OR m.roleid = 'ops_alert_admin'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'ops_alert_admin must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE ops_alert_admin NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

CREATE TABLE report.ops_bot (
    only_row            boolean     PRIMARY KEY DEFAULT true,
    -- The admin's switch: alerts are sent only when it is on, the token checked good, a chat bound, and the host holds the key. On only
    -- with a token and a chat (ck_ops_bot_enabled); a new token or an unbind turns it off.
    enabled             boolean     NOT NULL DEFAULT false,
    token_sealed        bytea,
    version             integer     NOT NULL DEFAULT 0,
    changed_at          timestamptz,
    changed_by          bigint,
    -- What the worker learned of the token of checked_version (getMe): the bot's id and @username, or why it is not good — "key" (this
    -- host's key does not open it), "unauthorized", "not-a-bot", "player-bot" (it is the players' bot: two pollers would steal each
    -- other's updates).
    checked_version     integer,
    bot_id              bigint,
    username            text        COLLATE "C",
    check_error         text,
    checked_at          timestamptz,
    -- The one-time code of a binding the page started (its SHA-256), and the chat it bound.
    bind_hash           bytea,
    bind_expires_at     timestamptz,
    chat_id             bigint,
    chat_bound_at       timestamptz,
    -- healthchecks.io: the ping URL (sealed), and the worker's last ping.
    ping_sealed         bytea,
    ping_changed_at     timestamptz,
    last_ping_at        timestamptz,
    ping_error          text,
    -- Warnings are sent without a sound from quiet_from to quiet_until, Vietnam's hours (BusinessCalendar); urgent ones always ring.
    -- Equal hours: no quiet hours.
    quiet_from          smallint    NOT NULL DEFAULT 23,
    quiet_until         smallint    NOT NULL DEFAULT 7,
    -- A test message the page asked for, and what became of it.
    test_asked_at       timestamptz,
    test_done_at        timestamptz,
    test_error          text,
    -- The sender's last word: the last message delivered, and since when sending fails (the kind of failure, never a URL or a token).
    last_sent_at        timestamptz,
    send_error          text,
    send_failing_since  timestamptz,
    CONSTRAINT ck_ops_bot_one CHECK (only_row),
    CONSTRAINT ck_ops_bot_enabled CHECK (NOT enabled OR (token_sealed IS NOT NULL AND chat_id IS NOT NULL)),
    -- nonce (12) + a token (the bot id, ':' and 30 to 64 characters) + tag (16).
    CONSTRAINT ck_ops_bot_sealed CHECK (token_sealed IS NULL OR octet_length(token_sealed) BETWEEN 64 AND 256),
    CONSTRAINT ck_ops_bot_version CHECK (version >= 0 AND (checked_version IS NULL OR checked_version BETWEEN 1 AND version)),
    CONSTRAINT ck_ops_bot_username CHECK (username IS NULL OR username ~ '^[A-Za-z0-9_]{5,32}$'),
    CONSTRAINT ck_ops_bot_checked CHECK (username IS NULL OR (bot_id IS NOT NULL AND check_error IS NULL)),
    CONSTRAINT ck_ops_bot_bind CHECK ((bind_hash IS NULL) = (bind_expires_at IS NULL) AND (bind_hash IS NULL OR octet_length(bind_hash) = 32)),
    CONSTRAINT ck_ops_bot_chat CHECK ((chat_id IS NULL) = (chat_bound_at IS NULL)),
    -- nonce (12) + https://hc-ping.com/<uuid> or /<ping key>/<slug> (44 to 143 characters) + tag (16).
    CONSTRAINT ck_ops_bot_ping CHECK (ping_sealed IS NULL OR octet_length(ping_sealed) BETWEEN 64 AND 256),
    CONSTRAINT ck_ops_bot_quiet CHECK (quiet_from BETWEEN 0 AND 23 AND quiet_until BETWEEN 0 AND 23),
    CONSTRAINT ck_ops_bot_words CHECK (
        coalesce(char_length(check_error), 0) <= 64 AND coalesce(char_length(ping_error), 0) <= 64
        AND coalesce(char_length(test_error), 0) <= 64 AND coalesce(char_length(send_error), 0) <= 64)
);

INSERT INTO report.ops_bot DEFAULT VALUES;

CREATE TABLE report.ops_alert (
    -- source/kind[/subject]: OpsAlertPolicy.KeyOf — the subject only where it names the thing (a retention table, a container, a
    -- group not measured), never a failure's words, which change from night to night.
    key              text        COLLATE "C" PRIMARY KEY,
    source           text        COLLATE "C" NOT NULL,
    kind             text        COLLATE "C" NOT NULL,
    subject          text,
    -- 1 warning · 2 urgent (AlertLevel), as last seen; words: what it said then, in the pages' Vietnamese.
    level            smallint    NOT NULL,
    words            text        NOT NULL,
    first_seen_at    timestamptz NOT NULL,
    last_seen_at     timestamptz NOT NULL,
    seen_streak      integer     NOT NULL,
    absent_streak    integer     NOT NULL,
    -- The level it was last told at and when (null: not told yet).
    announced_level  smallint,
    announced_at     timestamptz,
    CONSTRAINT ck_ops_alert_source CHECK (source IN ('maintenance', 'server')),
    CONSTRAINT ck_ops_alert_key CHECK (char_length(key) BETWEEN 3 AND 300),
    CONSTRAINT ck_ops_alert_level CHECK (level IN (1, 2) AND (announced_level IS NULL OR announced_level IN (1, 2))),
    CONSTRAINT ck_ops_alert_announced CHECK ((announced_level IS NULL) = (announced_at IS NULL)),
    CONSTRAINT ck_ops_alert_streaks CHECK (seen_streak >= 1 AND absent_streak >= 0),
    CONSTRAINT ck_ops_alert_seen CHECK (last_seen_at >= first_seen_at),
    CONSTRAINT ck_ops_alert_words CHECK (char_length(words) BETWEEN 1 AND 2000)
);

CREATE TABLE report.ops_alert_message (
    id       bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    sent_at  timestamptz NOT NULL DEFAULT now(),
    -- 1 a round's alerts · 2 a test · 3 the binding's confirmation.
    purpose  smallint    NOT NULL,
    -- Sent with a sound, or silently (a warning in the quiet hours).
    loud     boolean     NOT NULL,
    keys     text[]      NOT NULL,
    body     text        NOT NULL,
    CONSTRAINT ck_ops_alert_message_purpose CHECK (purpose IN (1, 2, 3)),
    CONSTRAINT ck_ops_alert_message_keys CHECK ((purpose = 1) = (cardinality(keys) > 0)),
    -- Telegram's limit for one message.
    CONSTRAINT ck_ops_alert_message_body CHECK (char_length(body) BETWEEN 1 AND 4096)
);

CREATE INDEX ix_ops_alert_message_sent ON report.ops_alert_message (sent_at);

-- ----- the admin's page -----

GRANT USAGE ON SCHEMA report TO ops_alert_admin;
GRANT SELECT ON report.ops_bot TO ops_alert_admin;
GRANT UPDATE (enabled, token_sealed, version, changed_at, changed_by, bind_hash, bind_expires_at, chat_id, chat_bound_at, ping_sealed,
              ping_changed_at, last_ping_at, ping_error, quiet_from, quiet_until, test_asked_at, send_error, send_failing_since)
    ON report.ops_bot TO ops_alert_admin;

-- A new token (sealed by the admin host, which holds the key): a new version for the worker to check. The chat and a binding in
-- progress were the old bot's, and so were its failures to send: all forgotten, and the switch is off until a chat is bound again. The
-- previous token is gone for good.
CREATE FUNCTION report.admin_set_ops_bot_token(p_admin bigint, p_sealed bytea)
    RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_version integer;
BEGIN
    IF p_admin IS NULL OR p_sealed IS NULL THEN
        RAISE EXCEPTION 'an admin and a sealed token are required' USING ERRCODE = '22004';
    END IF;

    UPDATE report.ops_bot
       SET token_sealed = p_sealed, version = version + 1, changed_at = now(), changed_by = p_admin, enabled = false,
           chat_id = NULL, chat_bound_at = NULL, bind_hash = NULL, bind_expires_at = NULL, send_error = NULL, send_failing_since = NULL
     WHERE only_row
    RETURNING version INTO v_version;

    IF v_version IS NULL THEN
        RAISE EXCEPTION 'report.ops_bot has no row';
    END IF;

    RETURN v_version;
END
$$;

-- The switch. False when it is not turned on: there is no token, or no chat to tell (ck_ops_bot_enabled would refuse it).
CREATE FUNCTION report.admin_set_ops_bot_enabled(p_admin bigint, p_enabled boolean)
    RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF p_admin IS NULL OR p_enabled IS NULL THEN
        RAISE EXCEPTION 'an admin and a switch are required' USING ERRCODE = '22004';
    END IF;

    UPDATE report.ops_bot SET enabled = p_enabled, changed_at = now(), changed_by = p_admin
     WHERE only_row AND (NOT p_enabled OR (token_sealed IS NOT NULL AND chat_id IS NOT NULL));

    RETURN FOUND;
END
$$;

-- A binding: the SHA-256 of a one-time code the page shows as a link, live 15 minutes; a newer one replaces it. Null when there is no
-- token to bind with (the page asks for one first).
CREATE FUNCTION report.admin_start_ops_bot_bind(p_admin bigint, p_hash bytea)
    RETURNS timestamptz
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_until timestamptz;
BEGIN
    IF p_admin IS NULL OR p_hash IS NULL OR octet_length(p_hash) <> 32 THEN
        RAISE EXCEPTION 'an admin and a code''s SHA-256 are required' USING ERRCODE = '22004';
    END IF;

    UPDATE report.ops_bot
       SET bind_hash = p_hash, bind_expires_at = now() + interval '15 minutes', changed_at = now(), changed_by = p_admin
     WHERE only_row AND token_sealed IS NOT NULL
    RETURNING bind_expires_at INTO v_until;

    RETURN v_until;
END
$$;

-- The chat forgotten, and a binding in progress too: the switch goes off, nothing is sent until a chat is bound and the switch on again.
CREATE FUNCTION report.admin_unbind_ops_bot(p_admin bigint)
    RETURNS void
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF p_admin IS NULL THEN
        RAISE EXCEPTION 'an admin is required' USING ERRCODE = '22004';
    END IF;

    UPDATE report.ops_bot
       SET enabled = false, chat_id = NULL, chat_bound_at = NULL, bind_hash = NULL, bind_expires_at = NULL, changed_at = now(),
           changed_by = p_admin
     WHERE only_row;
END
$$;

-- healthchecks.io's ping URL, sealed by the admin host; null takes it away. The last ping's word belonged to the previous URL.
CREATE FUNCTION report.admin_set_ops_ping(p_admin bigint, p_sealed bytea)
    RETURNS void
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF p_admin IS NULL THEN
        RAISE EXCEPTION 'an admin is required' USING ERRCODE = '22004';
    END IF;

    UPDATE report.ops_bot
       SET ping_sealed = p_sealed, ping_changed_at = now(), last_ping_at = NULL, ping_error = NULL, changed_at = now(), changed_by = p_admin
     WHERE only_row;
END
$$;

-- The quiet hours (0–23, Vietnam's): equal hours mean none. Out of range is refused by ck_ops_bot_quiet.
CREATE FUNCTION report.admin_set_ops_quiet_hours(p_admin bigint, p_from smallint, p_until smallint)
    RETURNS void
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF p_admin IS NULL OR p_from IS NULL OR p_until IS NULL THEN
        RAISE EXCEPTION 'an admin and two hours are required' USING ERRCODE = '22004';
    END IF;

    UPDATE report.ops_bot SET quiet_from = p_from, quiet_until = p_until, changed_at = now(), changed_by = p_admin WHERE only_row;
END
$$;

-- A test message: the worker sends one within seconds — even while the switch is off — and writes what became of it. False when there
-- is no token or no chat to send it to.
CREATE FUNCTION report.admin_ask_ops_test(p_admin bigint)
    RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF p_admin IS NULL THEN
        RAISE EXCEPTION 'an admin is required' USING ERRCODE = '22004';
    END IF;

    UPDATE report.ops_bot SET test_asked_at = now()
     WHERE only_row AND token_sealed IS NOT NULL AND chat_id IS NOT NULL;

    RETURN FOUND;
END
$$;

-- What the page shows: everything but the token, the ping URL and the binding's code (only whether there are ones), and the database's
-- clock to tell ages by.
CREATE FUNCTION report.admin_ops_bot()
    RETURNS TABLE (
        db_now timestamptz, enabled boolean, has_token boolean, version integer, changed_at timestamptz, checked_version integer,
        bot_id bigint, username text, check_error text, checked_at timestamptz, bind_expires_at timestamptz, chat_bound boolean,
        chat_bound_at timestamptz, has_ping boolean, ping_changed_at timestamptz, last_ping_at timestamptz, ping_error text,
        quiet_from smallint, quiet_until smallint, test_asked_at timestamptz, test_done_at timestamptz, test_error text,
        last_sent_at timestamptz, send_error text, send_failing_since timestamptz)
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT clock_timestamp(), b.enabled, b.token_sealed IS NOT NULL, b.version, b.changed_at, b.checked_version,
           b.bot_id, b.username, b.check_error, b.checked_at, b.bind_expires_at, b.chat_id IS NOT NULL,
           b.chat_bound_at, b.ping_sealed IS NOT NULL, b.ping_changed_at, b.last_ping_at, b.ping_error,
           b.quiet_from, b.quiet_until, b.test_asked_at, b.test_done_at, b.test_error,
           b.last_sent_at, b.send_error, b.send_failing_since
      FROM report.ops_bot AS b
$$;

ALTER FUNCTION report.admin_set_ops_bot_token(bigint, bytea) OWNER TO ops_alert_admin;
ALTER FUNCTION report.admin_set_ops_bot_enabled(bigint, boolean) OWNER TO ops_alert_admin;
ALTER FUNCTION report.admin_start_ops_bot_bind(bigint, bytea) OWNER TO ops_alert_admin;
ALTER FUNCTION report.admin_unbind_ops_bot(bigint) OWNER TO ops_alert_admin;
ALTER FUNCTION report.admin_set_ops_ping(bigint, bytea) OWNER TO ops_alert_admin;
ALTER FUNCTION report.admin_set_ops_quiet_hours(bigint, smallint, smallint) OWNER TO ops_alert_admin;
ALTER FUNCTION report.admin_ask_ops_test(bigint) OWNER TO ops_alert_admin;
ALTER FUNCTION report.admin_ops_bot() OWNER TO ops_alert_admin;

REVOKE ALL ON FUNCTION report.admin_set_ops_bot_token(bigint, bytea) FROM PUBLIC;
REVOKE ALL ON FUNCTION report.admin_set_ops_bot_enabled(bigint, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION report.admin_start_ops_bot_bind(bigint, bytea) FROM PUBLIC;
REVOKE ALL ON FUNCTION report.admin_unbind_ops_bot(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION report.admin_set_ops_ping(bigint, bytea) FROM PUBLIC;
REVOKE ALL ON FUNCTION report.admin_set_ops_quiet_hours(bigint, smallint, smallint) FROM PUBLIC;
REVOKE ALL ON FUNCTION report.admin_ask_ops_test(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION report.admin_ops_bot() FROM PUBLIC;

GRANT EXECUTE ON FUNCTION report.admin_set_ops_bot_token(bigint, bytea) TO backoffice_app;
GRANT EXECUTE ON FUNCTION report.admin_set_ops_bot_enabled(bigint, boolean) TO backoffice_app;
GRANT EXECUTE ON FUNCTION report.admin_start_ops_bot_bind(bigint, bytea) TO backoffice_app;
GRANT EXECUTE ON FUNCTION report.admin_unbind_ops_bot(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION report.admin_set_ops_ping(bigint, bytea) TO backoffice_app;
GRANT EXECUTE ON FUNCTION report.admin_set_ops_quiet_hours(bigint, smallint, smallint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION report.admin_ask_ops_test(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION report.admin_ops_bot() TO backoffice_app;

-- The alerts and the messages as the page lists them.
GRANT SELECT ON report.ops_alert TO backoffice_app;
GRANT SELECT ON report.ops_alert_message TO backoffice_app;

-- ----- the worker (the runtime role) -----

GRANT SELECT ON report.ops_bot TO platform_app;
GRANT UPDATE (checked_version, bot_id, username, check_error, checked_at, bind_hash, bind_expires_at, chat_id, chat_bound_at, last_ping_at,
              ping_error, test_done_at, test_error, last_sent_at, send_error, send_failing_since)
    ON report.ops_bot TO platform_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON report.ops_alert TO platform_app;
GRANT SELECT, INSERT, DELETE ON report.ops_alert_message TO platform_app;

-- What the pages judge, read by the worker to judge the same: the nightly host reports, the compaction's attempts, the machine's samples.
GRANT SELECT ON report.host_check TO platform_app;
GRANT SELECT ON report.compaction_attempt TO platform_app;
GRANT SELECT ON report.host_sample TO platform_app;
