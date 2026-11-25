-- V492 (stamp 20261124120000): the bot's own link for one request, and the player's email (docs/THIET-KE-XAC-MINH-SDT.md §2.8, §2.9;
-- the owner, 2026-11-25).
--
--   * identity.phone_request.start_hash: SHA-256 of the request's start code, the payload of https://t.me/<bot>?start=<code> that the
--     game's "MỞ TELEGRAM" opens (client patch #64). Only the hash is kept, and a /start finds its request through the unique index on
--     it, never by comparing codes. A code opens the bot's greeting while its request is open and unexpired, until a link code is issued
--     through it: start_hash is then NULL, and the same link says it is spent.
--   * identity.phone_request.telegram_user_id: the Telegram user that opened the code last. The latest opener wins: a link someone else
--     opened is not burnt for the account's owner, who only opens it again. It chooses the bot's words and nothing else — the greeting
--     with the account's name, and "this is not the number you typed in the game" for a contact of another number. A link code is
--     still for the number's owner only, as before (V490): opening someone's link gives no code for their number.
--   * identity.player_email: the email a player typed in the game. The owner chose "lưu thẳng, không xác thực": no code is sent; one
--     address per player, a person only, replaced when typed again.
--
-- Live-safe: two nullable columns of a small table (no rewrite), a CHECK and an index on it, a new table.

ALTER TABLE identity.phone_request
    ADD COLUMN start_hash       bytea,
    ADD COLUMN telegram_user_id bigint;

ALTER TABLE identity.phone_request
    ADD CONSTRAINT ck_phone_request_start CHECK (start_hash IS NULL OR octet_length(start_hash) = 32),
    ADD CONSTRAINT ck_phone_request_telegram CHECK (telegram_user_id IS NULL OR telegram_user_id > 0);

-- A /start finds its request by the hash; two requests never share one (a 192-bit random code).
CREATE UNIQUE INDEX uq_phone_request_start ON identity.phone_request (start_hash) WHERE start_hash IS NOT NULL;

-- A contact finds the open request its sharer opened last.
CREATE INDEX ix_phone_request_telegram ON identity.phone_request (telegram_user_id) WHERE state = 0 AND telegram_user_id IS NOT NULL;

GRANT UPDATE (start_hash, telegram_user_id) ON identity.phone_request TO platform_app;

CREATE TABLE identity.player_email (
    player_id  bigint      PRIMARY KEY,
    kind       smallint    NOT NULL DEFAULT 1,
    -- EmailAddresses.Normalize writes nothing else: trimmed, the domain in lower case, at most 254 characters.
    email      text        COLLATE "C" NOT NULL,
    set_at     timestamptz NOT NULL,
    CONSTRAINT ck_player_email_person CHECK (kind = 1),
    CONSTRAINT ck_player_email_form CHECK (
        char_length(email) <= 254
        AND email ~ '^[A-Za-z0-9._%+-]{1,64}@[a-z0-9-]+(\.[a-z0-9-]+)*\.[a-z]{2,}$'),
    CONSTRAINT fk_player_email_player FOREIGN KEY (player_id, kind) REFERENCES identity.player (id, kind)
);

GRANT SELECT, INSERT ON identity.player_email TO platform_app;
GRANT UPDATE (email, set_at) ON identity.player_email TO platform_app;
