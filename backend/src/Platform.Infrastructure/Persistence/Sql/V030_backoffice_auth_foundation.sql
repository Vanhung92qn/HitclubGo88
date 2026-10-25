-- Backoffice (P8 admin panel) — authentication foundation. The admin panel is a SEPARATE host (Platform.Admin, its own
-- origin admin.<site>) with a login of its own: a password AND a TOTP code, an opaque server-side session, and an
-- append-only audit trail. It is the single owner's panel for a virtual-coin sandbox (sign-up closed); it never faces
-- players, and the player-facing api never carries its auth.
--
-- Declared here:
--   * a login role of its own, backoffice_app, that the admin host connects as — NEVER platform_app. In Phase 1 it may
--     read and write the backoffice tables it owns the lifecycle of and APPEND to the audit log, and nothing else: no
--     ledger, no identity, no game control. Later phases widen its grants in their own migrations (a player-label column
--     in Phase 2, a game switch in Phase 3, a ledger adjustment in Phase 4), never here.
--   * no secret is stored in the clear: a password only as its PBKDF2 hash (as identity.player), a session or CSRF token
--     only as its SHA-256 (as identity's tokens), a TOTP shared secret only AES-GCM-sealed by the host — the sealing key
--     is configuration (ADMIN_TOTP_KEY), never in the database, and the plaintext secret never is either.
--   * the audit log is append-only to the runtime role: it may INSERT and SELECT, never UPDATE or DELETE. The owner role,
--     which runs migrations, still can — for a retention job in a later phase.
--   * authorization is by role. A role may be marked superadmin, which passes every permission check (the bootstrap admin
--     holds one); finer roles hold explicit permissions. The permission list is a closed list, like the ledger's kinds
--     (V002): adding one is a migration, never an ad-hoc insert. Phase 1 seeds only what Phase 1 shows.
--
-- Live-safe (LiveMigration): new schemas, new tables, a new role and its grants — nothing touches an existing table or
-- takes a lock the running game needs.

-- ---------------------------------------------------------------------------------------------------
-- Role: the admin host's login. Password is set by Platform.Migrator from configuration (a SCRAM verifier), so no secret
-- lives in a migration — exactly as platform_app (V002).
-- ---------------------------------------------------------------------------------------------------
DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'backoffice_app') THEN
        CREATE ROLE backoffice_app;
    END IF;

    -- A member of backoffice_app would borrow its rights; backoffice_app a member of another role would borrow that
    -- role's. Refused loudly, never revoked silently (as V002/V017).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'backoffice_app'::regrole OR m.roleid = 'backoffice_app'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'backoffice_app must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE backoffice_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT
    CONNECTION LIMIT 20;
-- The admin host is one process with a small pool; a stuck session must not hold locks or run forever (as platform_app).
ALTER ROLE backoffice_app SET idle_in_transaction_session_timeout = '30s';
ALTER ROLE backoffice_app SET lock_timeout = '5s';
ALTER ROLE backoffice_app SET statement_timeout = '30s';

-- ---------------------------------------------------------------------------------------------------
-- Schemas
-- ---------------------------------------------------------------------------------------------------
CREATE SCHEMA backoffice;
CREATE SCHEMA audit;
GRANT USAGE ON SCHEMA backoffice, audit TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------
-- Permissions and roles. The permission list is a closed list (adding one is a migration); a role either bypasses the
-- permission check (superadmin) or holds explicit permissions (role_permission).
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE backoffice.permission (
    code         smallint  PRIMARY KEY,
    name         text      NOT NULL UNIQUE,
    description  text      NOT NULL
);

-- Phase 1 shows only the dashboard; later phases add their own permissions here.
INSERT INTO backoffice.permission (code, name, description) VALUES
    (1, 'dashboard.view', 'See the admin dashboard');

CREATE TABLE backoffice.role (
    id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name           text        COLLATE "C" NOT NULL UNIQUE,
    description    text        NOT NULL DEFAULT '',
    -- A superadmin role passes every permission check; finer roles hold explicit permissions (role_permission).
    is_superadmin  boolean     NOT NULL DEFAULT false,
    created_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_role_name CHECK (name ~ '^[a-z0-9_]{3,32}$')
);

INSERT INTO backoffice.role (name, description, is_superadmin) VALUES
    ('superadmin', 'Full access to the admin panel', true);

CREATE TABLE backoffice.role_permission (
    role_id         bigint   NOT NULL REFERENCES backoffice.role (id) ON DELETE CASCADE,
    permission_code smallint NOT NULL REFERENCES backoffice.permission (code),
    PRIMARY KEY (role_id, permission_code)
);

-- ---------------------------------------------------------------------------------------------------
-- Admin users
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE backoffice.admin_user (
    id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- COLLATE "C": byte order owned by PostgreSQL, out of reach of glibc collation changes (as identity.player).
    username       text        COLLATE "C" NOT NULL UNIQUE,
    display_name   text        NOT NULL,
    -- ASP.NET Core PasswordHasher v3 (PBKDF2-HMAC-SHA512), the same hashing as identity.player.
    password_hash  text        NOT NULL,
    -- The TOTP shared secret (RFC 6238), AES-GCM-sealed by the host: nonce || ciphertext || tag. The sealing key is
    -- configuration (ADMIN_TOTP_KEY), never in the database; the plaintext secret never is either.
    totp_secret    bytea       NOT NULL,
    -- 1 active, 2 disabled. An admin is never deleted; disabling is status = 2.
    status         smallint    NOT NULL DEFAULT 1,
    created_at     timestamptz NOT NULL DEFAULT now(),
    last_login_at  timestamptz,
    -- The TOTP step (counter) last accepted: a code cannot be used again within its window (RFC 6238 §5.2). NULL until
    -- the first login. The login consumes it atomically (SET ... WHERE totp_last_step < new), so a replay updates no row.
    totp_last_step bigint,
    CONSTRAINT ck_admin_user_username CHECK (username ~ '^[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_admin_user_password_hash CHECK (length(password_hash) BETWEEN 20 AND 500),
    CONSTRAINT ck_admin_user_totp_secret CHECK (octet_length(totp_secret) BETWEEN 32 AND 256),
    CONSTRAINT ck_admin_user_status CHECK (status IN (1, 2))
);

CREATE TABLE backoffice.user_role (
    user_id  bigint NOT NULL REFERENCES backoffice.admin_user (id) ON DELETE CASCADE,
    role_id  bigint NOT NULL REFERENCES backoffice.role (id) ON DELETE CASCADE,
    PRIMARY KEY (user_id, role_id)
);

-- ---------------------------------------------------------------------------------------------------
-- Sessions. Opaque and server-side: the host sends a 32-byte random token in a __Host- cookie and keeps only its
-- SHA-256 here (as identity's tokens), and the CSRF token bound to the session likewise. A login issues a NEW row
-- (no session fixation); logout and any password/TOTP reset revoke every row of the user.
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE backoffice.session (
    id                  bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    user_id             bigint      NOT NULL REFERENCES backoffice.admin_user (id),
    token_hash          bytea       NOT NULL UNIQUE,
    csrf_hash           bytea       NOT NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    last_seen_at        timestamptz NOT NULL DEFAULT now(),
    -- Two ends: absolute (created_at + absolute lifetime) and sliding (last_seen_at + idle timeout); the earlier wins.
    absolute_expires_at timestamptz NOT NULL,
    idle_expires_at     timestamptz NOT NULL,
    revoked_at          timestamptz,
    revoke_reason       text,
    client_ip           inet,
    user_agent          text,
    CONSTRAINT ck_session_token_hash CHECK (octet_length(token_hash) = 32),
    CONSTRAINT ck_session_csrf_hash CHECK (octet_length(csrf_hash) = 32)
);

CREATE INDEX ix_session_user ON backoffice.session (user_id);
-- Housekeeping deletes ended sessions by their absolute end.
CREATE INDEX ix_session_absolute_expires ON backoffice.session (absolute_expires_at);

-- ---------------------------------------------------------------------------------------------------
-- Audit log. Append-only to the runtime role (INSERT + SELECT, never UPDATE/DELETE). occurred_at is the server's clock,
-- not the caller's: INSERT is granted without it, so it always defaults to now() and no entry can be backdated.
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE audit.event (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    occurred_at   timestamptz NOT NULL DEFAULT now(),
    -- The admin who acted, or NULL for an act with no known actor (a failed login for an unknown username, a bootstrap).
    actor_user_id bigint      REFERENCES backoffice.admin_user (id),
    -- A dotted verb: 'login.success', 'login.failure', 'session.revoke', 'admin_user.create', ...
    action        text        NOT NULL,
    -- What was acted on, free text across schemas: 'player:12345', 'game_switch:9', 'admin_user:2', or NULL.
    target        text,
    -- Structured extra, never a secret.
    detail        jsonb,
    client_ip     inet,
    CONSTRAINT ck_audit_event_action CHECK (action ~ '^[a-z0-9_.]{3,64}$')
);

CREATE INDEX ix_audit_event_occurred ON audit.event (occurred_at);
CREATE INDEX ix_audit_event_actor ON audit.event (actor_user_id) WHERE actor_user_id IS NOT NULL;

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the admin runtime role (backoffice_app). Phase 1 EXACT set: enough to bootstrap an admin, log in and
-- out, keep sessions, and audit — and nothing more. Column-level INSERT where a column must only ever be the server's
-- to set (created_at, occurred_at, generated ids). Role and permission WRITES wait for the role-management phase;
-- ledger, identity and game grants wait for their phases.
-- ---------------------------------------------------------------------------------------------------
-- Closed lists and the role graph: read only in Phase 1.
GRANT SELECT ON backoffice.permission, backoffice.role, backoffice.role_permission TO backoffice_app;

-- Admin users: create and read; update only the mutable columns (never the username — the stable login handle — nor id
-- or created_at). last_login_at is stamped on each login.
GRANT SELECT ON backoffice.admin_user TO backoffice_app;
GRANT INSERT (username, display_name, password_hash, totp_secret, status) ON backoffice.admin_user TO backoffice_app;
GRANT UPDATE (display_name, password_hash, totp_secret, status, last_login_at, totp_last_step) ON backoffice.admin_user TO backoffice_app;

-- Who holds which role: the bootstrap assigns the first admin to superadmin. Un-assigning waits for role management.
GRANT SELECT, INSERT ON backoffice.user_role TO backoffice_app;

-- Sessions: create, read, update the mutable columns, and delete (housekeeping of ended sessions). token_hash, csrf_hash
-- and the two ends are set once at creation; created_at/last_seen_at default to now().
GRANT SELECT ON backoffice.session TO backoffice_app;
GRANT INSERT (user_id, token_hash, csrf_hash, absolute_expires_at, idle_expires_at, client_ip, user_agent)
    ON backoffice.session TO backoffice_app;
GRANT UPDATE (last_seen_at, idle_expires_at, revoked_at, revoke_reason) ON backoffice.session TO backoffice_app;
GRANT DELETE ON backoffice.session TO backoffice_app;

-- Audit: append and read, never change or remove. occurred_at is omitted on purpose (see the table's note).
GRANT SELECT ON audit.event TO backoffice_app;
GRANT INSERT (actor_user_id, action, target, detail, client_ip) ON audit.event TO backoffice_app;
