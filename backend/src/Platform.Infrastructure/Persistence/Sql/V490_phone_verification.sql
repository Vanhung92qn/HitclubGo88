-- V490 (stamp 20261124100000): phone verification over the players' Telegram bot (docs/THIET-KE-XAC-MINH-SDT.md §7; owner 2026-11-24,
-- lead-approved). No money: no ledger account, no reference kind. Everything lives in the identity schema, written by the runtime role
-- only: the Api (requests, unlink codes, links) and the worker's bot (link codes, the Telegram updates it has handled).
--
--   * identity.phone_link: an account's verified number — one per account (PK player_id) and ONE ACCOUNT PER NUMBER (UNIQUE phone): two
--     accounts racing for a number are decided by the constraint, never by a check in the code. kind = 1 with the foreign key
--     (player_id, kind) to identity.player (id, kind): a bot (kind 2) or a crowd name (kind 3) can never hold a number.
--   * identity.phone_request: "this account wants that number" (getOTPCode type 1); one open request per account.
--   * identity.phone_code: a 6-digit code, stored only as SHA-256(salt || code). purpose 1 = link, issued by the bot for a number its
--     owner shared (one live per number); purpose 2 = unlink, issued by the Api to the account's linked chat (one live per account).
--     state 0 live · 1 used · 2 dead of wrong tries · 3 replaced by a newer code · 4 not delivered (Telegram refused or did not say).
--   * identity.phone_miss: one row per wrong code typed by an account — its hourly limit, kept across restarts.
--   * identity.phone_event: links and unlinks, for good (the admin's page reads it in Phase 2).
--   * identity.telegram_update: the updates the bot has handled (PK bot_id, update_id — each bot numbers its own): Telegram sends again
--     what was not confirmed, and the key keeps a resent update from being handled twice.
--   * identity.telegram_bot (one row): the players' bot as the admin's "Bot Telegram" page sets it (owner, 2026-11-24: the bot is changed
--     from the admin page, not the .env). The token is stored SEALED (AES-256-GCM; the key is TELEGRAM_BOT_KEY of the hosts' .env, never
--     the database): a backup or a reader of the table does not get it, and the page can write it but never read it back. Each new token
--     is a new version; the worker checks it (getMe) and writes what it learned against that version only.
--
-- Times are the application's clock (TimeProvider), passed in as parameters, never the database's now(): one clock, as identity.login
-- (V003). The admin's changed_at, shown and never compared, is the database's (as every admin function's). Live-safe (LiveMigration):
-- new tables; the one change to an existing table is the UNIQUE (id, kind) below.

-- The anchor of phone_link's foreign key (player_id, kind): a link names the player's kind, and that kind must be the player's own. A
-- plain unique INDEX, not ADD CONSTRAINT: CREATE INDEX holds a SHARE lock, so every read of identity.player (each LogIn, each paygate
-- call) goes on while it is built and only writes (sign-ups, avatar changes) wait — ALTER TABLE ADD UNIQUE would hold ACCESS EXCLUSIVE.
-- PostgreSQL lets a foreign key reference a non-partial unique index on plain columns.
CREATE UNIQUE INDEX uq_player_id_kind ON identity.player (id, kind);

CREATE TABLE identity.phone_link (
    player_id         bigint      PRIMARY KEY,
    kind              smallint    NOT NULL DEFAULT 1,
    -- 84 + the 9 digits of a Vietnamese mobile number (03x, 05x, 07x, 08x, 09x): PhoneNumbers.Normalize writes nothing else.
    phone             text        COLLATE "C" NOT NULL,
    telegram_user_id  bigint      NOT NULL,
    telegram_chat_id  bigint      NOT NULL,
    linked_at         timestamptz NOT NULL,
    CONSTRAINT uq_phone_link_phone UNIQUE (phone),
    CONSTRAINT ck_phone_link_person CHECK (kind = 1),
    CONSTRAINT ck_phone_link_phone CHECK (phone ~ '^84[35789][0-9]{8}$'),
    CONSTRAINT ck_phone_link_telegram CHECK (telegram_user_id > 0),
    CONSTRAINT fk_phone_link_player FOREIGN KEY (player_id, kind) REFERENCES identity.player (id, kind)
);

CREATE TABLE identity.phone_request (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    phone       text        COLLATE "C" NOT NULL,
    created_at  timestamptz NOT NULL,
    expires_at  timestamptz NOT NULL,
    -- 0 open · 1 done (the account got the number) · 2 closed (replaced by another request, or expired).
    state       smallint    NOT NULL DEFAULT 0,
    CONSTRAINT ck_phone_request_phone CHECK (phone ~ '^84[35789][0-9]{8}$'),
    CONSTRAINT ck_phone_request_state CHECK (state IN (0, 1, 2)),
    CONSTRAINT ck_phone_request_life CHECK (expires_at > created_at)
);

CREATE UNIQUE INDEX uq_phone_request_open ON identity.phone_request (player_id) WHERE state = 0;
CREATE INDEX ix_phone_request_created ON identity.phone_request (created_at);

CREATE TABLE identity.phone_code (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    purpose           smallint    NOT NULL,
    phone             text        COLLATE "C" NOT NULL,
    telegram_user_id  bigint      NOT NULL,
    telegram_chat_id  bigint      NOT NULL,
    -- An unlink code's account (the one asking); NULL for a link code, which any account that asked for its number may use.
    player_id         bigint      REFERENCES identity.player (id),
    salt              bytea       NOT NULL,
    hash              bytea       NOT NULL,
    created_at        timestamptz NOT NULL,
    expires_at        timestamptz NOT NULL,
    wrong_attempts    smallint    NOT NULL DEFAULT 0,
    state             smallint    NOT NULL DEFAULT 0,
    -- The account that used a link code: the activePhone that asks again finds its own answer.
    used_by           bigint      REFERENCES identity.player (id),
    CONSTRAINT ck_phone_code_purpose CHECK (purpose IN (1, 2)),
    CONSTRAINT ck_phone_code_owner CHECK ((purpose = 2) = (player_id IS NOT NULL)),
    CONSTRAINT ck_phone_code_phone CHECK (phone ~ '^84[35789][0-9]{8}$'),
    CONSTRAINT ck_phone_code_salt CHECK (octet_length(salt) = 16),
    CONSTRAINT ck_phone_code_hash CHECK (octet_length(hash) = 32),
    CONSTRAINT ck_phone_code_state CHECK (state IN (0, 1, 2, 3, 4)),
    CONSTRAINT ck_phone_code_wrong CHECK (wrong_attempts >= 0),
    CONSTRAINT ck_phone_code_used CHECK (used_by IS NULL OR (purpose = 1 AND state = 1)),
    CONSTRAINT ck_phone_code_life CHECK (expires_at > created_at)
);

CREATE UNIQUE INDEX uq_phone_code_live_link ON identity.phone_code (phone) WHERE purpose = 1 AND state = 0;
CREATE UNIQUE INDEX uq_phone_code_live_unlink ON identity.phone_code (player_id) WHERE purpose = 2 AND state = 0;
CREATE INDEX ix_phone_code_phone ON identity.phone_code (phone, created_at);
CREATE INDEX ix_phone_code_telegram ON identity.phone_code (telegram_user_id, created_at);
CREATE INDEX ix_phone_code_player ON identity.phone_code (player_id, created_at) WHERE player_id IS NOT NULL;
CREATE INDEX ix_phone_code_created ON identity.phone_code (created_at);

CREATE TABLE identity.phone_miss (
    id         bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    at         timestamptz NOT NULL
);

CREATE INDEX ix_phone_miss_player ON identity.phone_miss (player_id, at);

CREATE TABLE identity.phone_event (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    player_id         bigint      NOT NULL REFERENCES identity.player (id),
    -- 1 linked · 2 unlinked by the player (a code from its chat). The admin's unlink comes with Phase 2 (V491).
    kind              smallint    NOT NULL,
    phone             text        COLLATE "C" NOT NULL,
    telegram_user_id  bigint      NOT NULL,
    at                timestamptz NOT NULL,
    CONSTRAINT ck_phone_event_kind CHECK (kind IN (1, 2))
);

CREATE INDEX ix_phone_event_player ON identity.phone_event (player_id, at);

CREATE TABLE identity.telegram_update (
    bot_id       bigint      NOT NULL,
    update_id    bigint      NOT NULL,
    received_at  timestamptz NOT NULL,
    PRIMARY KEY (bot_id, update_id)
);

CREATE INDEX ix_telegram_update_received ON identity.telegram_update (received_at);

CREATE TABLE identity.telegram_bot (
    only_row         boolean     PRIMARY KEY DEFAULT true,
    -- The admin's switch and token (identity.admin_set_telegram_bot_*). The feature is open only when this is on, the token is set, the
    -- worker found the current version's token good, and the host holds the sealing key — anything less is closed (rule 16).
    enabled          boolean     NOT NULL DEFAULT false,
    token_sealed     bytea,
    version          integer     NOT NULL DEFAULT 0,
    changed_at       timestamptz,
    changed_by       bigint,
    -- What the worker learned of the token of checked_version (getMe): the bot's id and @username, or why it is not good.
    checked_version  integer,
    bot_id           bigint,
    username         text        COLLATE "C",
    check_error      text,
    checked_at       timestamptz,
    -- The poller's last word, for the page: when it last heard from Telegram, and its last error (no token in it, ever).
    last_poll_at     timestamptz,
    poll_error       text,
    CONSTRAINT ck_telegram_bot_one CHECK (only_row),
    CONSTRAINT ck_telegram_bot_enabled CHECK (NOT enabled OR token_sealed IS NOT NULL),
    -- nonce (12) + a token (at least the bot id, ':' and 35 characters) + tag (16); a token is at most a few dozen characters.
    CONSTRAINT ck_telegram_bot_sealed CHECK (token_sealed IS NULL OR octet_length(token_sealed) BETWEEN 64 AND 256),
    CONSTRAINT ck_telegram_bot_version CHECK (version >= 0 AND (checked_version IS NULL OR checked_version BETWEEN 1 AND version)),
    CONSTRAINT ck_telegram_bot_username CHECK (username IS NULL OR username ~ '^[A-Za-z0-9_]{5,32}$'),
    CONSTRAINT ck_telegram_bot_checked CHECK ((username IS NULL) OR (bot_id IS NOT NULL AND check_error IS NULL))
);

INSERT INTO identity.telegram_bot DEFAULT VALUES;

-- The admin's page writes through its own NOLOGIN role (V030's boundary: backoffice_app only executes SECURITY DEFINER functions), as
-- money_adjuster (V475) and news_mail_writer (V480): it must be no one's member and have no member — a member of it would inherit the
-- right to change the bot's token.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'telegram_bot_admin') THEN
        CREATE ROLE telegram_bot_admin NOLOGIN;
    END IF;

    IF EXISTS (
        SELECT 1
          FROM pg_catalog.pg_auth_members AS m
          JOIN pg_catalog.pg_roles AS r ON r.oid = 'telegram_bot_admin'::regrole
         WHERE m.member = r.oid OR m.roleid = r.oid)
    THEN
        RAISE EXCEPTION 'telegram_bot_admin must not be a member of any role, nor have members';
    END IF;
END
$$;

ALTER ROLE telegram_bot_admin NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

GRANT USAGE ON SCHEMA identity TO telegram_bot_admin;
GRANT SELECT ON identity.telegram_bot TO telegram_bot_admin;
GRANT UPDATE (enabled, token_sealed, version, changed_at, changed_by) ON identity.telegram_bot TO telegram_bot_admin;

-- A new token: sealed by the admin host (it holds the key), a new version for the worker to check. The previous token is gone for good.
CREATE FUNCTION identity.admin_set_telegram_bot_token(p_admin bigint, p_sealed bytea)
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

    UPDATE identity.telegram_bot
       SET token_sealed = p_sealed, version = version + 1, changed_at = now(), changed_by = p_admin
     WHERE only_row
    RETURNING version INTO v_version;

    IF v_version IS NULL THEN
        RAISE EXCEPTION 'identity.telegram_bot has no row';
    END IF;

    RETURN v_version;
END
$$;

-- The switch. On without a token is refused by ck_telegram_bot_enabled.
CREATE FUNCTION identity.admin_set_telegram_bot_enabled(p_admin bigint, p_enabled boolean)
    RETURNS void
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF p_admin IS NULL OR p_enabled IS NULL THEN
        RAISE EXCEPTION 'an admin and a switch are required' USING ERRCODE = '22004';
    END IF;

    UPDATE identity.telegram_bot
       SET enabled = p_enabled, changed_at = now(), changed_by = p_admin
     WHERE only_row;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'identity.telegram_bot has no row';
    END IF;
END
$$;

-- What the page shows: everything but the token (only whether there is one).
CREATE FUNCTION identity.admin_telegram_bot()
    RETURNS TABLE (
        enabled boolean, has_token boolean, version integer, changed_at timestamptz, changed_by bigint, checked_version integer,
        bot_id bigint, username text, check_error text, checked_at timestamptz, last_poll_at timestamptz, poll_error text)
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT b.enabled, b.token_sealed IS NOT NULL, b.version, b.changed_at, b.changed_by, b.checked_version,
           b.bot_id, b.username, b.check_error, b.checked_at, b.last_poll_at, b.poll_error
      FROM identity.telegram_bot AS b
$$;

ALTER FUNCTION identity.admin_set_telegram_bot_token(bigint, bytea) OWNER TO telegram_bot_admin;
ALTER FUNCTION identity.admin_set_telegram_bot_enabled(bigint, boolean) OWNER TO telegram_bot_admin;
ALTER FUNCTION identity.admin_telegram_bot() OWNER TO telegram_bot_admin;

REVOKE ALL ON FUNCTION identity.admin_set_telegram_bot_token(bigint, bytea) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_set_telegram_bot_enabled(bigint, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_telegram_bot() FROM PUBLIC;
GRANT USAGE ON SCHEMA identity TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_set_telegram_bot_token(bigint, bytea) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_set_telegram_bot_enabled(bigint, boolean) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_telegram_bot() TO backoffice_app;

-- The runtime role. A link is made or removed, never edited (no UPDATE); the events are never edited nor removed. Old requests, codes,
-- misses and updates are swept (DELETE) after their retention.
GRANT SELECT, INSERT, DELETE ON identity.phone_link TO platform_app;
GRANT SELECT, INSERT, DELETE ON identity.phone_request TO platform_app;
GRANT UPDATE (state) ON identity.phone_request TO platform_app;
GRANT SELECT, INSERT, DELETE ON identity.phone_code TO platform_app;
GRANT UPDATE (state, wrong_attempts, used_by) ON identity.phone_code TO platform_app;
GRANT SELECT, INSERT, DELETE ON identity.phone_miss TO platform_app;
GRANT SELECT, INSERT ON identity.phone_event TO platform_app;
GRANT SELECT, INSERT, DELETE ON identity.telegram_update TO platform_app;
-- The bot as the Api and the worker read it (the sealed token, opened with the hosts' key); the worker writes what it learned of a token
-- and its poller's last word — never the token, the version or the switch.
GRANT SELECT ON identity.telegram_bot TO platform_app;
GRANT UPDATE (checked_version, bot_id, username, check_error, checked_at, last_poll_at, poll_error) ON identity.telegram_bot TO platform_app;
