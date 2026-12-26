-- V821 (stamp 20261228031000): the authenticator (TOTP) a player registers in the generation-B security tab (chat 03 of the fourth
-- round, package 1b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.10).
--
--   * identity.player_totp holds ONE authenticator per person: the shared secret sealed with AES-256-GCM (TotpSecretProtector over
--     Identity:TotpKey, a key of the host's environment and never of this database — a reader of this table alone derives nobody's
--     codes), the step a code was last accepted at, and the three switches the tab shows.
--   * A row exists from the moment the tab is opened (the QR has to show a secret before the player confirms one), so
--     confirmed_at tells a registered authenticator from a pending one. Opening the tab again before confirming draws a new secret
--     over the pending row; after confirming, a new one needs an unbind first.
--   * last_step: the step (RFC 6238 §5.2) of the last code taken. A code is never taken twice, so a code read over the player's
--     shoulder is useless the moment the player has used it.
--   * login_action: 0 never, 1 every login, 2 a device not seen before ([H] T627/LayerUserSecurityEAuthen.ts:18-22). The login does
--     not read it yet (package 1b-2); the tab stores and shows it.
--
-- Live-safe (LiveMigration): one new table, no backfill and nothing else touched.

CREATE TABLE identity.player_totp (
    player_id     bigint      PRIMARY KEY,
    kind          smallint    NOT NULL DEFAULT 1,
    -- nonce(12) || ciphertext(20, Totp.SecretBytes) || tag(16) = 48 bytes; the range leaves room for another sealing.
    secret        bytea       NOT NULL,
    made_at       timestamptz NOT NULL,
    confirmed_at  timestamptz,
    last_step     bigint,
    login_action  smallint    NOT NULL DEFAULT 0,
    withdraw      boolean     NOT NULL DEFAULT false,
    withdraw_safe boolean     NOT NULL DEFAULT false,
    CONSTRAINT ck_player_totp_person CHECK (kind = 1),
    CONSTRAINT ck_player_totp_secret CHECK (octet_length(secret) BETWEEN 33 AND 128),
    CONSTRAINT ck_player_totp_login_action CHECK (login_action BETWEEN 0 AND 2),
    CONSTRAINT ck_player_totp_step CHECK (last_step IS NULL OR last_step > 0),
    CONSTRAINT ck_player_totp_confirmed CHECK (confirmed_at IS NULL OR confirmed_at >= made_at),
    -- A person only: a bot and a crowd name have no security tab, as identity.player_email (V492) says it.
    CONSTRAINT fk_player_totp_player FOREIGN KEY (player_id, kind) REFERENCES identity.player (id, kind)
);

GRANT SELECT, INSERT, DELETE ON identity.player_totp TO platform_app;
GRANT UPDATE (secret, made_at, confirmed_at, last_step, login_action, withdraw, withdraw_safe) ON identity.player_totp TO platform_app;
