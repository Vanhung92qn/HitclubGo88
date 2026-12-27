-- V824 (stamp 20261229120000): ONE home for a player's number — identity.phone_link (ticket 03 of the fourth round, package 4; the
-- owner, 2026-12-27: "tôi muốn kích hoạt số điện thoại qua telegram").
--
-- The generation-B account popup now activates a number through the players' Telegram bot (PhoneStore, V490), and falls back to the
-- sandbox's inbox code (PlayerPhoneStore, V823) only while the bot is closed. Both paths write the SAME table from here on, so "one
-- number belongs to ONE account" is uq_phone_link_phone and the primary key player_id — decided by the database, inside the insert
-- itself, never by reading first. The login, the session check, the admin's player page and the admin's unlink all read that one row.
--
--   * phone_link.telegram_user_id / telegram_chat_id become nullable TOGETHER: an activation through the inbox has no Telegram user
--     and no chat to write. ck_phone_link_telegram now says "both, or neither, and positive when there", so half a link is still
--     impossible.
--   * phone_event.telegram_user_id likewise (the kind-1 event of an inbox activation names no Telegram user), and the kind-3 CHECK no
--     longer demands a chat: an admin may unlink a number that was activated without Telegram.
--   * identity.admin_unlink_phone is REPLACED for exactly that: the event of a link with no chat is written with notice 2 (nobody to
--     tell) instead of 0 (to send), because the worker's notice needs a chat to send to. Owner (phone_admin), privileges and the
--     locking order of its body are kept.
--   * Backfill: every number already activated in identity.player_phone becomes a phone_link row with no Telegram user, and a kind-1
--     event at the moment it was activated. phone_link is EMPTY on both generation-B portals — the Sunwin dialect that writes it is
--     never loaded there (RestDialects) and the bot has never been open —, so this moves only what was activated through the inbox
--     since V823. A conflict would mean the two paths had already disagreed: the insert fails loudly and the deploy stops before
--     anything else changes.
--   * identity.player_phone KEEPS phone, activated_at and ux_player_phone_number (the lead, 2026-12-27): a rolling deploy runs this
--     migration before the new API is up, and the API of the version before reads player_phone.phone at every login and session
--     check. The new code neither reads nor writes those two columns, and they are dropped by the round's cleanup (ticket 26).
--   * identity.admin_player_profile (V823) is REPLACED so that nothing live reads those two columns either: its 'phoneGenB' object
--     keeps only the code open right now, and the number itself is its 'phone' object — the one row, whichever way it was activated.
--
-- Live-safe (LiveMigration): two cold tables lose a NOT NULL and swap a CHECK, one function is replaced, and the backfill inserts the
-- rows of a sandbox. No game table is touched, and identity.player is not touched.

-- An inbox activation has no Telegram user and no chat; a Telegram one has both. Never one without the other.
ALTER TABLE identity.phone_link
    ALTER COLUMN telegram_user_id DROP NOT NULL,
    ALTER COLUMN telegram_chat_id DROP NOT NULL;

ALTER TABLE identity.phone_link DROP CONSTRAINT ck_phone_link_telegram;
ALTER TABLE identity.phone_link
    ADD CONSTRAINT ck_phone_link_telegram CHECK (
        (telegram_user_id IS NULL) = (telegram_chat_id IS NULL)
        AND (telegram_user_id IS NULL OR telegram_user_id > 0));

ALTER TABLE identity.phone_event
    ALTER COLUMN telegram_user_id DROP NOT NULL;

-- As V491 wrote it, minus "a kind-3 event has a chat": the number may have been activated without Telegram, and then there is no chat
-- to tell. Everything else holds — the admin's unlink, and only it, says who and why, and carries the notice.
ALTER TABLE identity.phone_event DROP CONSTRAINT ck_phone_event_admin;
ALTER TABLE identity.phone_event
    ADD CONSTRAINT ck_phone_event_admin CHECK (
        (kind = 3) = (admin_id IS NOT NULL AND reason IS NOT NULL AND notice IS NOT NULL)
        AND (kind = 3 OR (admin_id IS NULL AND reason IS NULL AND telegram_chat_id IS NULL AND notice IS NULL AND notice_at IS NULL)));

-- The numbers activated through the inbox before this (V823): their one home from now on. No ON CONFLICT — a number already linked to
-- another account here would be a contradiction this migration must not paper over.
INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at)
SELECT ph.player_id, ph.kind, ph.phone, NULL, NULL, ph.activated_at
  FROM identity.player_phone AS ph
 WHERE ph.phone IS NOT NULL;

INSERT INTO identity.phone_event (player_id, kind, phone, telegram_user_id, at)
SELECT ph.player_id, 1, ph.phone, NULL, ph.activated_at
  FROM identity.player_phone AS ph
 WHERE ph.phone IS NOT NULL;

-- V491's function, with one change: a link that has no chat leaves nobody to tell, so its event is written already told (notice 2)
-- instead of waiting for a notice the worker could not send. The rest is V491 word for word, the locking order included.
CREATE OR REPLACE FUNCTION identity.admin_unlink_phone(p_admin bigint, p_player bigint, p_reason text, p_at timestamptz)
    RETURNS TABLE (event_id bigint, phone text)
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_phone   text;
    v_user    bigint;
    v_chat    bigint;
    v_event   bigint;
    v_reason  text := btrim(p_reason);
BEGIN
    IF p_admin IS NULL OR p_player IS NULL OR p_at IS NULL OR v_reason IS NULL OR char_length(v_reason) NOT BETWEEN 1 AND 500 THEN
        RAISE EXCEPTION 'an admin, a player, a time and a reason of 1 to 500 characters are required' USING ERRCODE = '22023';
    END IF;

    -- The account's live unlink code first, then its link: the order a player's own unlink takes them (PhoneStore.UnlinkAsync locks the
    -- code, then deletes the link). The other order deadlocked (40P01) with a player typing the code at that moment.
    UPDATE identity.phone_code AS c SET state = 3 WHERE c.purpose = 2 AND c.player_id = p_player AND c.state = 0;

    -- By its player only: a player's own unlink that went first removed it, and this finds nothing.
    DELETE FROM identity.phone_link AS l
     WHERE l.player_id = p_player
    RETURNING l.phone, l.telegram_user_id, l.telegram_chat_id INTO v_phone, v_user, v_chat;

    IF NOT FOUND THEN
        RETURN;
    END IF;

    -- notice 2 ("could not be sent") the moment it is written when there is no chat: the number was activated through the player's
    -- inbox, so the bot has nowhere to tell it. notice_at goes with it (ck_phone_event_notice).
    INSERT INTO identity.phone_event (player_id, kind, phone, telegram_user_id, telegram_chat_id, at, admin_id, reason, notice, notice_at)
    VALUES (p_player, 3, v_phone, v_user, v_chat, p_at, p_admin, v_reason,
            CASE WHEN v_chat IS NULL THEN 2 ELSE 0 END,
            CASE WHEN v_chat IS NULL THEN p_at END)
    RETURNING identity.phone_event.id INTO v_event;

    RETURN QUERY SELECT v_event, v_phone;
END
$$;

-- The admin's player page (V540, V823), its function REPLACED and its owner (admin_board_reader) kept: 'phone' is the one row of
-- phone_link (telegramUserId null when the number was activated through the inbox), and 'phoneGenB' is only the code open right now —
-- this sandbox sends no SMS, so the admin reading the code here is how a number is activated when the inbox is not at hand. The two
-- columns the page used to read (player_phone.phone, player_phone.activated_at) are read by nothing from here on.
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
               'phoneGenB', (SELECT jsonb_build_object('code', ph.code, 'codePhone', ph.code_phone, 'codeUntil', ph.code_until)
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
