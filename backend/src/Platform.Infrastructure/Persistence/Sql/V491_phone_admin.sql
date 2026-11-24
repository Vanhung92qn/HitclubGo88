-- V491 (stamp 20261124110000): the admin's view of the players' phones (docs/THIET-KE-XAC-MINH-SDT.md §9, Phase 2; the owner, 2026-11-25).
--
--   * The admin host reads the links, a player's events and the bot's day, and removes a link for a player who lost their Telegram —
--     only through SECURITY DEFINER functions owned by phone_admin, a new NOLOGIN role, a member of nothing (as money_adjuster, V475, and
--     telegram_bot_admin, V490). backoffice_app may EXECUTE them and reads no table of the phone verification.
--   * identity.phone_event gains kind 3, the admin's unlink: who did it and why are written with it, and the chat the link was made from,
--     for the bot to tell its owner (the owner chose "bot báo", 2026-11-25). The worker sends that notice — the admin host never calls
--     Telegram — and keeps its outcome in notice: 0 to send · 1 sent · 2 could not be sent · 3 too old to send. platform_app may write
--     those two columns and nothing else of an event.
--   * The admin's unlink removes the link by its player (a conditional DELETE: a player's own unlink racing it removes it once, and the
--     second finds nothing), voids the account's live unlink code (it would remove nothing now) and writes the event, in one transaction;
--     the admin host writes its audit.event in that same transaction (BackofficeAudit).
--
-- Live: a role, four functions and grants; identity.phone_event gains nullable columns and CHECKs (a small, cold table: its brief lock
-- holds no game, and identity.player is not touched).

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'phone_admin') THEN
        CREATE ROLE phone_admin NOLOGIN;
    END IF;

    -- A member of the role would borrow its reads of every number and its delete; the role a member of anything could do more than
    -- this file says. Refused loudly, both ways, never revoked silently.
    IF EXISTS (
        SELECT 1
          FROM pg_catalog.pg_auth_members AS m
          JOIN pg_catalog.pg_roles AS r ON r.oid = 'phone_admin'::regrole
         WHERE m.member = r.oid OR m.roleid = r.oid)
    THEN
        RAISE EXCEPTION 'phone_admin must not be a member of any role, nor have members';
    END IF;
END
$$;

ALTER ROLE phone_admin NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

ALTER TABLE identity.phone_event
    ADD COLUMN telegram_chat_id bigint,
    -- The backoffice user who removed the link, and why (kind 3 only).
    ADD COLUMN admin_id         bigint,
    ADD COLUMN reason           text,
    -- The bot's notice of an admin's unlink: 0 to send · 1 sent · 2 could not be sent · 3 too old to send (kind 3 only).
    ADD COLUMN notice           smallint,
    ADD COLUMN notice_at        timestamptz;

ALTER TABLE identity.phone_event DROP CONSTRAINT ck_phone_event_kind;
ALTER TABLE identity.phone_event
    ADD CONSTRAINT ck_phone_event_kind CHECK (kind IN (1, 2, 3)),
    -- The admin's unlink, and only it, says who, why and where to tell; the players' own say none of it.
    ADD CONSTRAINT ck_phone_event_admin CHECK (
        (kind = 3) = (admin_id IS NOT NULL AND reason IS NOT NULL AND telegram_chat_id IS NOT NULL AND notice IS NOT NULL)
        AND (kind = 3 OR (admin_id IS NULL AND reason IS NULL AND telegram_chat_id IS NULL AND notice IS NULL AND notice_at IS NULL))),
    ADD CONSTRAINT ck_phone_event_reason CHECK (reason IS NULL OR (reason = btrim(reason) AND char_length(reason) BETWEEN 1 AND 500)),
    ADD CONSTRAINT ck_phone_event_notice CHECK (notice IS NULL OR (notice IN (0, 1, 2, 3) AND (notice = 0) = (notice_at IS NULL)));

-- The worker's pick: the notices still to send.
CREATE INDEX ix_phone_event_notice ON identity.phone_event (id) WHERE notice = 0;

GRANT USAGE ON SCHEMA identity TO phone_admin;
GRANT SELECT, DELETE ON identity.phone_link TO phone_admin;
GRANT SELECT, INSERT ON identity.phone_event TO phone_admin;
GRANT SELECT ON identity.phone_code TO phone_admin;
GRANT UPDATE (state) ON identity.phone_code TO phone_admin;

-- The worker sends the notice and keeps its outcome; an event says nothing else after it is written.
GRANT UPDATE (notice, notice_at) ON identity.phone_event TO platform_app;

-- Every link, or one player's: the number in full — the admin host masks it for the list and for an admin who is not a superadmin.
CREATE FUNCTION identity.admin_phone_links(p_player bigint DEFAULT NULL)
    RETURNS TABLE (player_id bigint, phone text, telegram_user_id bigint, linked_at timestamptz)
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT l.player_id, l.phone, l.telegram_user_id, l.linked_at
      FROM identity.phone_link AS l
     WHERE p_player IS NULL OR l.player_id = p_player
$$;

-- A player's links and unlinks, newest first (the last 100).
CREATE FUNCTION identity.admin_phone_events(p_player bigint)
    RETURNS TABLE (id bigint, kind smallint, phone text, telegram_user_id bigint, at timestamptz, admin_id bigint, reason text,
                   notice smallint, notice_at timestamptz)
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT e.id, e.kind, e.phone, e.telegram_user_id, e.at, e.admin_id, e.reason, e.notice, e.notice_at
      FROM identity.phone_event AS e
     WHERE e.player_id = p_player
     ORDER BY e.at DESC, e.id DESC
     LIMIT 100
$$;

-- The admin removes a player's link: no row when there is none (removed already, or never made). The reason is required, at most 500
-- characters once trimmed. p_at is the admin host's clock (its TimeProvider), as every phone event's is the API's and the worker's: the
-- events of a day are on one clock.
CREATE FUNCTION identity.admin_unlink_phone(p_admin bigint, p_player bigint, p_reason text, p_at timestamptz)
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
    -- code, then deletes the link). The other order deadlocked (40P01) with a player typing the code at that moment. Now whoever holds
    -- the code goes first: the player's unlink wins and this one finds no link; or this one voids the code and the player's finds none.
    -- (phone_admin cannot lock identity.player as the player's paths do: that needs UPDATE on it.) A code voided with no link to remove
    -- is rolled back with the empty answer by the admin host.
    UPDATE identity.phone_code AS c SET state = 3 WHERE c.purpose = 2 AND c.player_id = p_player AND c.state = 0;

    -- By its player only: a player's own unlink that went first removed it, and this finds nothing.
    DELETE FROM identity.phone_link AS l
     WHERE l.player_id = p_player
    RETURNING l.phone, l.telegram_user_id, l.telegram_chat_id INTO v_phone, v_user, v_chat;

    IF NOT FOUND THEN
        RETURN;
    END IF;

    INSERT INTO identity.phone_event (player_id, kind, phone, telegram_user_id, telegram_chat_id, at, admin_id, reason, notice)
    VALUES (p_player, 3, v_phone, v_user, v_chat, p_at, p_admin, v_reason, 0)
    RETURNING identity.phone_event.id INTO v_event;

    RETURN QUERY SELECT v_event, v_phone;
END
$$;

-- What the bot and the players did in [p_from, p_to): the codes by their purpose and how they ended, and the links made and removed.
-- Codes are kept 7 days (PhoneStore.RequestRetention), events for good.
CREATE FUNCTION identity.admin_phone_stats(p_from timestamptz, p_to timestamptz)
    RETURNS TABLE (link_codes bigint, link_codes_used bigint, unlink_codes bigint, unlink_codes_used bigint, codes_dead bigint,
                   codes_undelivered bigint, links bigint, player_unlinks bigint, admin_unlinks bigint)
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT (SELECT count(*) FROM identity.phone_code c WHERE c.purpose = 1 AND c.created_at >= p_from AND c.created_at < p_to),
           (SELECT count(*) FROM identity.phone_code c WHERE c.purpose = 1 AND c.state = 1 AND c.created_at >= p_from AND c.created_at < p_to),
           (SELECT count(*) FROM identity.phone_code c WHERE c.purpose = 2 AND c.created_at >= p_from AND c.created_at < p_to),
           (SELECT count(*) FROM identity.phone_code c WHERE c.purpose = 2 AND c.state = 1 AND c.created_at >= p_from AND c.created_at < p_to),
           (SELECT count(*) FROM identity.phone_code c WHERE c.state = 2 AND c.created_at >= p_from AND c.created_at < p_to),
           (SELECT count(*) FROM identity.phone_code c WHERE c.state = 4 AND c.created_at >= p_from AND c.created_at < p_to),
           (SELECT count(*) FROM identity.phone_event e WHERE e.kind = 1 AND e.at >= p_from AND e.at < p_to),
           (SELECT count(*) FROM identity.phone_event e WHERE e.kind = 2 AND e.at >= p_from AND e.at < p_to),
           (SELECT count(*) FROM identity.phone_event e WHERE e.kind = 3 AND e.at >= p_from AND e.at < p_to)
$$;

ALTER FUNCTION identity.admin_phone_links(bigint) OWNER TO phone_admin;
ALTER FUNCTION identity.admin_phone_events(bigint) OWNER TO phone_admin;
ALTER FUNCTION identity.admin_unlink_phone(bigint, bigint, text, timestamptz) OWNER TO phone_admin;
ALTER FUNCTION identity.admin_phone_stats(timestamptz, timestamptz) OWNER TO phone_admin;

REVOKE ALL ON FUNCTION identity.admin_phone_links(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_phone_events(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_unlink_phone(bigint, bigint, text, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_phone_stats(timestamptz, timestamptz) FROM PUBLIC;

GRANT EXECUTE ON FUNCTION identity.admin_phone_links(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_phone_events(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_unlink_phone(bigint, bigint, text, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_phone_stats(timestamptz, timestamptz) TO backoffice_app;
