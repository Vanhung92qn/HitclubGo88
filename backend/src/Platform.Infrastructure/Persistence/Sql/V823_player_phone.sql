-- V823 (stamp 20261228033000): the phone number a player activates in the generation-B account popup (chat 03 of the fourth round,
-- package 3b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.12).
--
-- SANDBOX, and the table is built for it: NO SMS is ever sent. The six digits live here IN THE CLEAR, because the two places that
-- must show them are the player's own inbox (lobby.mail, written by the same transaction that draws the code) and the admin's
-- player page. A hash would hide the code from the admin, which is the one thing this sandbox is for; the code still dies in five
-- minutes, at its fifth wrong try, and the moment it is used.
--
--   * One row per player, made when the first code is asked for. phone / activated_at hold the number once it is confirmed; before
--     that they are null and the row is only the open code and the counters.
--   * code / code_phone / code_at / code_until: the open code and the number it was asked for. All four go together — the CHECK
--     keeps "a code" and "no code" from ever being half-true. Clearing the code clears all four.
--   * wrong_tries counts the wrong guesses of the OPEN code (PhoneActivationPolicy.WrongTriesPerCode kills it), window_from /
--     window_codes count the codes drawn in one hour (PhoneActivationPolicy.CodesPerWindow), so a restart does not hand out more.
--   * One number belongs to ONE player (ux_player_phone_number): two players racing the same number meet that index, and the one
--     that loses is told the number is taken rather than quietly sharing it.
--
-- identity.admin_player_profile (V540) grows a 'phoneGenB' object beside its Telegram 'phone', so the admin page shows the number,
-- the open code and when it dies. The Telegram phone_link of the Sunwin dialect is untouched; it holds nothing in a generation-B
-- portal (that dialect never loads there).
--
-- Live-safe (LiveMigration): one new table, one function replaced, no backfill and no other table touched.

CREATE TABLE identity.player_phone (
    player_id    bigint      PRIMARY KEY,
    kind         smallint    NOT NULL DEFAULT 1,
    phone        text,
    activated_at timestamptz,
    code         text,
    code_phone   text,
    code_at      timestamptz,
    code_until   timestamptz,
    wrong_tries  smallint    NOT NULL DEFAULT 0,
    window_from  timestamptz,
    window_codes smallint    NOT NULL DEFAULT 0,
    CONSTRAINT ck_player_phone_person CHECK (kind = 1),
    -- The stored form, as PhoneNumbers.Normalize makes it: 84 and the nine digits of a Vietnamese mobile number.
    CONSTRAINT ck_player_phone_number CHECK (phone IS NULL OR phone ~ '^84[35789][0-9]{8}$'),
    CONSTRAINT ck_player_phone_code_number CHECK (code_phone IS NULL OR code_phone ~ '^84[35789][0-9]{8}$'),
    CONSTRAINT ck_player_phone_code CHECK (code IS NULL OR code ~ '^[0-9]{6}$'),
    CONSTRAINT ck_player_phone_activated CHECK ((phone IS NULL) = (activated_at IS NULL)),
    CONSTRAINT ck_player_phone_open CHECK (
        (code IS NULL) = (code_phone IS NULL)
        AND (code IS NULL) = (code_at IS NULL)
        AND (code IS NULL) = (code_until IS NULL)),
    CONSTRAINT ck_player_phone_code_life CHECK (code_until IS NULL OR code_until > code_at),
    CONSTRAINT ck_player_phone_tries CHECK (wrong_tries BETWEEN 0 AND 100),
    CONSTRAINT ck_player_phone_window CHECK (window_codes BETWEEN 0 AND 1000 AND (window_codes = 0 OR window_from IS NOT NULL)),
    -- A person only, as identity.player_email (V492) and identity.player_totp (V821) say it: a bot and a crowd name have no popup.
    CONSTRAINT fk_player_phone_player FOREIGN KEY (player_id, kind) REFERENCES identity.player (id, kind)
);

CREATE UNIQUE INDEX ux_player_phone_number ON identity.player_phone (phone) WHERE phone IS NOT NULL;

GRANT SELECT, INSERT ON identity.player_phone TO platform_app;
GRANT UPDATE (phone, activated_at, code, code_phone, code_at, code_until, wrong_tries, window_from, window_codes)
    ON identity.player_phone TO platform_app;

-- What the admin's own reader may see of it (V140: an admin page's SECURITY DEFINER function belongs to the NOLOGIN role
-- admin_board_reader, so the role itself needs the read). The counters are the store's business, not the page's.
GRANT SELECT (player_id, phone, activated_at, code, code_phone, code_until) ON identity.player_phone TO admin_board_reader;

-- The admin's player page (V540), its function REPLACED and its owner (admin_board_reader) kept, as V104 and V105 replace theirs:
-- the generation-B number beside the Telegram one, with the code that is open right now — this
-- sandbox sends no SMS, so the admin reading the code here is how a number is activated when the inbox is not at hand.
CREATE OR REPLACE FUNCTION identity.admin_player_profile(p_player bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'id', p.id, 'username', p.username, 'displayName', p.display_name, 'kind', p.kind, 'label', p.label,
               'effectiveLabel', coalesce(p.label, p.kind), 'status', p.status, 'isTestAccount', p.is_test_account,
               'createdAt', p.created_at, 'createdIp', host(p.created_ip), 'avatarId', p.avatar_id,
               'phone', (SELECT jsonb_build_object('phone', l.phone, 'telegramUserId', l.telegram_user_id, 'linkedAt', l.linked_at)
                           FROM identity.phone_link AS l WHERE l.player_id = p.id),
               'phoneGenB', (SELECT jsonb_build_object('phone', ph.phone, 'activatedAt', ph.activated_at,
                                                       'code', ph.code, 'codePhone', ph.code_phone, 'codeUntil', ph.code_until)
                               FROM identity.player_phone AS ph WHERE ph.player_id = p.id),
               'email', (SELECT jsonb_build_object('email', e.email, 'setAt', e.set_at)
                           FROM identity.player_email AS e WHERE e.player_id = p.id),
               -- The newest login, by its player index; whether it lives is the admin host's reading (the application's clock).
               'login', (SELECT jsonb_build_object('id', l.id, 'createdAt', l.created_at, 'lastUsedAt', l.last_used_at,
                                                   'expiresAt', l.expires_at, 'revokedAt', l.revoked_at, 'revokeReason', l.revoke_reason)
                           FROM identity.login AS l WHERE l.player_id = p.id ORDER BY l.id DESC LIMIT 1))
      FROM identity.player AS p
     WHERE p.id = p_player
$$;
