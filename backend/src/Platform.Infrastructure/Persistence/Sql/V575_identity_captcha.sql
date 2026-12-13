-- V575 (stamp 20261212220000): the image captcha of the gen-B portals, Hitclub and Go88 (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7;
-- the owner, 2026-12-13: always shown at login, and at sign-up).
--
--   * token_hash: SHA-256 of the token the client holds (c.token), like every credential of identity: the token itself is never
--     stored. A token is 32 random bytes, so two never share a hash.
--   * answer: the four symbols, stored as they are in the folded form (CaptchaAlphabet: a-z less i l o, digits 2-9; the image draws
--     each letter in upper or lower case). 31^4 answers would fall to a search of any hash at once, so hashing would hide nothing;
--     a row lives four minutes and answers once. The CHECK admits exactly CaptchaAlphabet.Symbols (CaptchaStoreTests says so).
--   * expires_at: created_at + CaptchaPolicy.Lifetime, both from the application's clock.
--   * used_at: set by the one conditional UPDATE that spends the token (unspent and unexpired, CLAUDE.md rule 18), right answer or
--     wrong. One kind of captcha serves login and sign-up: no purpose column.
--
-- Housekeeping (Worker) deletes rows an hour after they expired.
--
-- Live-safe: a new table.

CREATE TABLE identity.captcha (
    token_hash  bytea       PRIMARY KEY,
    answer      text        COLLATE "C" NOT NULL,
    created_at  timestamptz NOT NULL,
    expires_at  timestamptz NOT NULL,
    used_at     timestamptz,
    CONSTRAINT ck_captcha_token_hash CHECK (octet_length(token_hash) = 32),
    CONSTRAINT ck_captcha_answer CHECK (answer ~ '^[2-9a-hjkmnp-z]{4}$'),
    CONSTRAINT ck_captcha_lifetime CHECK (expires_at > created_at)
);

CREATE INDEX ix_captcha_expires ON identity.captcha (expires_at);

GRANT SELECT, DELETE ON identity.captcha TO platform_app;
GRANT INSERT (token_hash, answer, created_at, expires_at) ON identity.captcha TO platform_app;
GRANT UPDATE (used_at) ON identity.captcha TO platform_app;
