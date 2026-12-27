-- V834 (stamp 20261228000400): the lobby's EVENT POPUP on the generation-B wire (Hitclub, Go88; ticket 01 of batch 4, work 5; the owner
-- 2026-12-26, lead-approved 2026-12-27). The lobby's "Tin tức" button answers "Tính năng sắp ra mắt !" whatever the profile says
-- (Client/hitclub/assets/scripts/T639/HeaderUi.ts:258-266, Go88's T638:310-318 -- BOTH branches), so a news item with a picture is shown
-- where the clients really draw one: the "Sự kiện" tab of the quest popup, which reads profile.popupEventConfig.lsEvents
-- (T607/RMCPopupEventConfig.ts:14-16, T587/TabEventController.ts:37-56).
--
-- It is the same thing as a banner -- a picture the admin uploads, in an order, on or off, with a window, and a tap that opens something --
-- so it lives in game.lobby_banner rather than in a table of its own, and is served by the same picture route and read by the same store:
--
--   * spot: where the picture is drawn. 0 = the lobby's banner strip (every row until now), 1 = the event popup.
--   * title: the event's own line in the popup's left-hand list (ItemEventTitleData.init reads t.title), and nothing for a banner.
--   * A spot-1 row carries NO Sunwin action (that wire has no event popup) and only the three taps the popup's button really knows
--     (T587/TabEventController.ts:70-128 onClickedContentBtn): 0 nothing (the button is dead), 3 the deposit popup, 2 a lobby tile. The
--     switch's other cases want a second configuration this line does not send (bannerfull) or a deposit tab this page does not offer.
--
-- Live-safe (LiveMigration): two columns with a constant default on a table of at most twenty rows, one CHECK, two functions made and
-- three replaced (same signatures, so owners and grants stay), grants. Every row that exists keeps spot 0 and goes on being a banner.

ALTER TABLE game.lobby_banner
    ADD COLUMN spot  smallint NOT NULL DEFAULT 0,
    ADD COLUMN title text;

ALTER TABLE game.lobby_banner
    ADD CONSTRAINT ck_lobby_banner_spot CHECK (
        spot IN (0, 1)
        AND (spot = 1) = (title IS NOT NULL)
        AND (title IS NULL OR length(btrim(title)) BETWEEN 1 AND 30)
        -- An event never speaks to Sunwin's wire, and taps only what its own button can do.
        AND (spot = 0 OR (action = 0 AND link IS NULL AND game_id IS NULL AND tap IN (0, 2, 3))));

-- ---------------------------------------------------------------------------------------------------
-- The admin's writes (SECURITY DEFINER, news_mail_writer). The one lock of V530 serialises them all, so each spot's cap and order hold
-- under two admins at once.
-- ---------------------------------------------------------------------------------------------------

-- V530's add, counting and numbering the BANNERS alone: an event never fills the banner strip's ten places.
CREATE OR REPLACE FUNCTION game.admin_add_lobby_banner(p_image bytea, p_type smallint, p_width integer, p_height integer, p_by text)
    RETURNS bigint
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_id bigint;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    IF (SELECT count(*) FROM game.lobby_banner WHERE spot = 0) >= 10 THEN
        RAISE EXCEPTION 'The lobby holds at most 10 banners.' USING ERRCODE = 'BNR01';
    END IF;

    INSERT INTO game.lobby_banner (position, image, image_type, width, height, created_by)
    VALUES (coalesce((SELECT max(b.position) FROM game.lobby_banner AS b WHERE b.spot = 0), 0) + 1, p_image, p_type, p_width, p_height, p_by)
    RETURNING id INTO v_id;
    RETURN v_id;
END
$$;

-- Adds an event at the end of the popup's list, OFF and with a dead button: the admin chooses what it opens, then turns it on. Raises
-- BNR01 when there are 10 already.
CREATE FUNCTION game.admin_add_lobby_event(p_image bytea, p_type smallint, p_width integer, p_height integer, p_title text, p_by text)
    RETURNS bigint
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_id bigint;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    IF (SELECT count(*) FROM game.lobby_banner WHERE spot = 1) >= 10 THEN
        RAISE EXCEPTION 'The event popup holds at most 10 events.' USING ERRCODE = 'BNR01';
    END IF;

    INSERT INTO game.lobby_banner (spot, title, position, image, image_type, width, height, created_by)
    VALUES (1, p_title, coalesce((SELECT max(b.position) FROM game.lobby_banner AS b WHERE b.spot = 1), 0) + 1,
            p_image, p_type, p_width, p_height, p_by)
    RETURNING id INTO v_id;
    RETURN v_id;
END
$$;

-- V530's picture change, for a BANNER alone: an event's picture has a smaller frame and its own call.
CREATE OR REPLACE FUNCTION game.admin_set_lobby_banner_image(p_id bigint, p_image bytea, p_type smallint, p_width integer, p_height integer, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner
       SET image = p_image, image_type = p_type, width = p_width, height = p_height, updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id AND spot = 0;
    RETURN FOUND;
END
$$;

-- V831's tap, for a BANNER alone: an event's line and button are written by admin_set_lobby_event, which also keeps its title. Without the
-- spot a save meant for one list could land on the other's row (the CHECK would stop the harmful ones, not all).
CREATE OR REPLACE FUNCTION game.admin_set_lobby_banner_tap(
    p_id bigint, p_tap smallint, p_tap_arg text, p_enabled boolean, p_starts_at timestamptz, p_ends_at timestamptz, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner
       SET tap = p_tap, tap_arg = p_tap_arg, enabled = p_enabled, starts_at = p_starts_at, ends_at = p_ends_at,
           updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id AND spot = 0;
    RETURN FOUND;
END
$$;

-- V530's update (Sunwin's action), for a BANNER alone, for the same reason.
CREATE OR REPLACE FUNCTION game.admin_update_lobby_banner(
    p_id bigint, p_action smallint, p_link text, p_game_id smallint, p_enabled boolean, p_starts_at timestamptz, p_ends_at timestamptz, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner
       SET action = p_action, link = p_link, game_id = p_game_id, enabled = p_enabled, starts_at = p_starts_at, ends_at = p_ends_at,
           updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id AND spot = 0;
    RETURN FOUND;
END
$$;

-- Replaces an event's picture (its URL changes with its hash). False when there is no such event.
CREATE FUNCTION game.admin_set_lobby_event_image(p_id bigint, p_image bytea, p_type smallint, p_width integer, p_height integer, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner
       SET image = p_image, image_type = p_type, width = p_width, height = p_height, updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id AND spot = 1;
    RETURN FOUND;
END
$$;

-- V530's delete, with the spot and the line in what it returns for the audit row.
CREATE OR REPLACE FUNCTION game.admin_delete_lobby_banner(p_id bigint) RETURNS jsonb
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_was jsonb;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    DELETE FROM game.lobby_banner WHERE id = p_id
    RETURNING jsonb_build_object('spot', spot, 'title', title, 'imageHash', encode(image_hash, 'hex'), 'action', action, 'link', link,
                                 'gameId', game_id, 'tap', tap, 'tapArg', tap_arg, 'enabled', enabled)
         INTO v_was;
    RETURN v_was;
END
$$;

-- Sets an event's line, what its button opens, whether it is on and its window. False when there is no such EVENT (a banner's id changes
-- nothing: the two are written by their own calls).
CREATE FUNCTION game.admin_set_lobby_event(
    p_id bigint, p_title text, p_tap smallint, p_tap_arg text, p_enabled boolean, p_starts_at timestamptz, p_ends_at timestamptz, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner
       SET title = p_title, tap = p_tap, tap_arg = p_tap_arg, enabled = p_enabled, starts_at = p_starts_at, ends_at = p_ends_at,
           updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id AND spot = 1;
    RETURN FOUND;
END
$$;

-- V530's move, within the row's own spot: the banners are numbered 1..n and the events 1..m, each list on its own, then the row swaps with
-- its neighbour in its list.
CREATE OR REPLACE FUNCTION game.admin_move_lobby_banner(p_id bigint, p_up boolean, p_by text) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_spot  smallint;
    v_place integer;
    v_other bigint;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner AS b
       SET position = n.place
      FROM (SELECT x.id, row_number() OVER (PARTITION BY x.spot ORDER BY x.position, x.id)::integer AS place
              FROM game.lobby_banner AS x) AS n
     WHERE b.id = n.id AND b.position <> n.place;

    SELECT b.spot, b.position INTO v_spot, v_place FROM game.lobby_banner AS b WHERE b.id = p_id;
    IF NOT FOUND THEN
        RETURN false;
    END IF;

    SELECT b.id INTO v_other FROM game.lobby_banner AS b
     WHERE b.spot = v_spot AND b.position = (CASE WHEN p_up THEN v_place - 1 ELSE v_place + 1 END);
    IF v_other IS NULL THEN
        RETURN false;
    END IF;

    UPDATE game.lobby_banner SET position = (CASE WHEN p_up THEN v_place - 1 ELSE v_place + 1 END), updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id;
    UPDATE game.lobby_banner SET position = v_place, updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = v_other;
    RETURN true;
END
$$;

-- The page's list, V831's with the spot and the line in it. One list for both: the page splits it.
CREATE OR REPLACE FUNCTION game.admin_lobby_banners() RETURNS jsonb
    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(
               jsonb_build_object(
                   'id', b.id, 'spot', b.spot, 'title', b.title,
                   'imageType', b.image_type, 'imageHash', encode(b.image_hash, 'hex'), 'bytes', octet_length(b.image),
                   'width', b.width, 'height', b.height, 'action', b.action, 'link', b.link, 'gameId', b.game_id,
                   'tap', b.tap, 'tapArg', b.tap_arg, 'enabled', b.enabled, 'startsAt', b.starts_at, 'endsAt', b.ends_at,
                   'showing', b.enabled AND (b.starts_at IS NULL OR b.starts_at <= now()) AND (b.ends_at IS NULL OR b.ends_at > now()),
                   'createdBy', b.created_by, 'createdAt', b.created_at, 'updatedBy', b.updated_by, 'updatedAt', b.updated_at)
               ORDER BY b.spot, b.position, b.id), '[]'::jsonb)
      FROM game.lobby_banner AS b
$$;

-- ---------------------------------------------------------------------------------------------------
-- Grants. The Api already SELECTs the whole table; the writer and the reader need the two new columns named.
-- ---------------------------------------------------------------------------------------------------

GRANT INSERT (spot, title) ON game.lobby_banner TO news_mail_writer;
GRANT UPDATE (title) ON game.lobby_banner TO news_mail_writer;
ALTER FUNCTION game.admin_add_lobby_event(bytea, smallint, integer, integer, text, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_set_lobby_event(bigint, text, smallint, text, boolean, timestamptz, timestamptz, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_set_lobby_event_image(bigint, bytea, smallint, integer, integer, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_lobby_banners() OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_add_lobby_event(bytea, smallint, integer, integer, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_set_lobby_event(bigint, text, smallint, text, boolean, timestamptz, timestamptz, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_set_lobby_event_image(bigint, bytea, smallint, integer, integer, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_lobby_banners() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_add_lobby_event(bytea, smallint, integer, integer, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_set_lobby_event(bigint, text, smallint, text, boolean, timestamptz, timestamptz, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_set_lobby_event_image(bigint, bytea, smallint, integer, integer, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_lobby_banners() TO backoffice_app;

-- admin_add_lobby_banner, admin_set_lobby_banner_image, admin_set_lobby_banner_tap, admin_update_lobby_banner, admin_delete_lobby_banner and
-- admin_move_lobby_banner are replaced, not created: CREATE OR REPLACE keeps their owner (news_mail_writer) and their EXECUTE grant to
-- backoffice_app.
