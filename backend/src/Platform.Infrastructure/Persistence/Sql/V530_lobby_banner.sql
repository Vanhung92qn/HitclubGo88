-- V530 (stamp 20261127110000): the lobby's banners, managed at the admin panel ("Banner & CSKH"; News & Mail lane; the owner
-- 2026-11-27, lead-approved). The client asks fetchBanner after a login and shows data.items[] of {image, url} (BannerView.ts:303-338);
-- the admin adds, changes, orders and removes them here, with no client build.
--
--   * game.lobby_banner: one row a banner, in order (position, then id), on or off, with an optional window (starts_at, ends_at). At
--     most 10 rows. The picture lives IN the row (a backup holds it, and the admin host and the Api run in containers that share no
--     disk): PNG or JPEG only, its magic bytes checked here as in C#, at most 2 MB, each side 100..2048 pixels; image_hash is the
--     sha256 of the bytes, computed by the database, so the URL that names it (id + hash) can never name other bytes.
--   * What a click does (BannerView.ts:83-202) is stored as structure — action, link, game_id — never as the client's command string:
--     the Api builds the string (Platform.Infrastructure.Lobby.BannerCommands), so a command the client reads another way (14-character
--     "banner_cashout" opens the deposit) cannot be stored.
--       0 nothing · 1 open a link (https only) · 2 open a game (gid 1..999) · 3 deposit · 4 withdraw · 5 phone activation.
--   * Written like the ticker's lines (V483): SECURITY DEFINER functions of news_mail_writer with the admin host's audit row; read by the
--     page through admin_board_reader's; the Api (platform_app) reads the table.
--
-- No money, no RefKind/AccountKind. Live: a table, seven functions and grants; nothing that serves a player reads it until an Api of this
-- version does.

CREATE TABLE game.lobby_banner (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    position    integer     NOT NULL,
    image       bytea       NOT NULL,
    -- 1 PNG, 2 JPEG.
    image_type  smallint    NOT NULL,
    image_hash  bytea       NOT NULL GENERATED ALWAYS AS (sha256(image)) STORED,
    width       integer     NOT NULL,
    height      integer     NOT NULL,
    action      smallint    NOT NULL DEFAULT 0,
    link        text,
    game_id     smallint,
    enabled     boolean     NOT NULL DEFAULT false,
    starts_at   timestamptz,
    ends_at     timestamptz,
    created_by  text        NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_by  text,
    updated_at  timestamptz,
    CONSTRAINT ck_lobby_banner_size CHECK (octet_length(image) BETWEEN 1 AND 2097152),
    -- The bytes are what their type says: PNG's eight-byte signature, JPEG's SOI and a marker.
    CONSTRAINT ck_lobby_banner_type CHECK (
        (image_type = 1 AND substring(image FROM 1 FOR 8) = '\x89504e470d0a1a0a'::bytea)
        OR (image_type = 2 AND substring(image FROM 1 FOR 3) = '\xffd8ff'::bytea)),
    CONSTRAINT ck_lobby_banner_sides CHECK (width BETWEEN 100 AND 2048 AND height BETWEEN 100 AND 2048),
    CONSTRAINT ck_lobby_banner_action CHECK (action BETWEEN 0 AND 5),
    -- A link exactly for "open a link": https, a host, then printable ASCII only (no space, no control character), at most 500.
    CONSTRAINT ck_lobby_banner_link CHECK (
        (action = 1) = (link IS NOT NULL)
        AND (link IS NULL OR (char_length(link) <= 500 AND link ~ '^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?([/?#][!-~]*)?$'))),
    -- A game exactly for "open a game": the client encodes 1..99 in two digits and 100..999 in three (BannerView.ts:161-186).
    CONSTRAINT ck_lobby_banner_game CHECK ((action = 2) = (game_id IS NOT NULL) AND (game_id IS NULL OR game_id BETWEEN 1 AND 999)),
    CONSTRAINT ck_lobby_banner_window CHECK (starts_at IS NULL OR ends_at IS NULL OR ends_at > starts_at),
    CONSTRAINT ck_lobby_banner_updated CHECK ((updated_at IS NULL) = (updated_by IS NULL))
);

-- The picture is PNG or JPEG, compressed already: TOAST keeps it out of line without trying to compress it again.
ALTER TABLE game.lobby_banner ALTER COLUMN image SET STORAGE EXTERNAL;

-- ---------------------------------------------------------------------------------------------------
-- The admin's writes (SECURITY DEFINER, news_mail_writer). One lock serialises them, so the cap of 10 and the order hold under two
-- admins at once.
-- ---------------------------------------------------------------------------------------------------

-- Adds a banner at the end, OFF and doing nothing on a click: the admin chooses what it does, then turns it on. Raises BNR01 when there
-- are 10 already.
CREATE FUNCTION game.admin_add_lobby_banner(p_image bytea, p_type smallint, p_width integer, p_height integer, p_by text) RETURNS bigint
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_id bigint;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    IF (SELECT count(*) FROM game.lobby_banner) >= 10 THEN
        RAISE EXCEPTION 'The lobby holds at most 10 banners.' USING ERRCODE = 'BNR01';
    END IF;

    INSERT INTO game.lobby_banner (position, image, image_type, width, height, created_by)
    VALUES (coalesce((SELECT max(b.position) FROM game.lobby_banner AS b), 0) + 1, p_image, p_type, p_width, p_height, p_by)
    RETURNING id INTO v_id;
    RETURN v_id;
END
$$;

-- Replaces a banner's picture (its URL changes with its hash). False when there is no such banner.
CREATE FUNCTION game.admin_set_lobby_banner_image(p_id bigint, p_image bytea, p_type smallint, p_width integer, p_height integer, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner
       SET image = p_image, image_type = p_type, width = p_width, height = p_height, updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id;
    RETURN FOUND;
END
$$;

-- Sets what a banner does on a click, whether it is on and its window. False when there is no such banner.
CREATE FUNCTION game.admin_update_lobby_banner(
    p_id bigint, p_action smallint, p_link text, p_game_id smallint, p_enabled boolean, p_starts_at timestamptz, p_ends_at timestamptz,
    p_by text) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner
       SET action = p_action, link = p_link, game_id = p_game_id, enabled = p_enabled, starts_at = p_starts_at, ends_at = p_ends_at,
           updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id;
    RETURN FOUND;
END
$$;

-- Removes a banner and returns what it was (for the admin host's audit row); NULL when there is no such banner.
CREATE FUNCTION game.admin_delete_lobby_banner(p_id bigint) RETURNS jsonb
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_was jsonb;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    DELETE FROM game.lobby_banner WHERE id = p_id
    RETURNING jsonb_build_object('imageHash', encode(image_hash, 'hex'), 'action', action, 'link', link, 'gameId', game_id, 'enabled', enabled)
         INTO v_was;
    RETURN v_was;
END
$$;

-- Moves a banner one place up (p_up) or down: the list is numbered 1..n in its order, then the banner swaps with its neighbour. False
-- when there is no such banner, or it is already first (up) / last (down).
CREATE FUNCTION game.admin_move_lobby_banner(p_id bigint, p_up boolean, p_by text) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_place integer;
    v_other bigint;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner AS b
       SET position = n.place
      FROM (SELECT x.id, row_number() OVER (ORDER BY x.position, x.id)::integer AS place FROM game.lobby_banner AS x) AS n
     WHERE b.id = n.id AND b.position <> n.place;

    SELECT b.position INTO v_place FROM game.lobby_banner AS b WHERE b.id = p_id;
    IF NOT FOUND THEN
        RETURN false;
    END IF;

    SELECT b.id INTO v_other FROM game.lobby_banner AS b WHERE b.position = (CASE WHEN p_up THEN v_place - 1 ELSE v_place + 1 END);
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

-- ---------------------------------------------------------------------------------------------------
-- The page's reads (admin_board_reader): every banner in order without its bytes (showing = on and inside its window now), and one
-- banner's picture for the page's preview (the admin site's CSP takes images from its own origin only).
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_lobby_banners() RETURNS jsonb
    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(
               jsonb_build_object(
                   'id', b.id, 'imageType', b.image_type, 'imageHash', encode(b.image_hash, 'hex'), 'bytes', octet_length(b.image),
                   'width', b.width, 'height', b.height, 'action', b.action, 'link', b.link, 'gameId', b.game_id, 'enabled', b.enabled,
                   'startsAt', b.starts_at, 'endsAt', b.ends_at,
                   'showing', b.enabled AND (b.starts_at IS NULL OR b.starts_at <= now()) AND (b.ends_at IS NULL OR b.ends_at > now()),
                   'createdBy', b.created_by, 'createdAt', b.created_at, 'updatedBy', b.updated_by, 'updatedAt', b.updated_at)
               ORDER BY b.position, b.id), '[]'::jsonb)
      FROM game.lobby_banner AS b
$$;

CREATE FUNCTION game.admin_lobby_banner_image(p_id bigint) RETURNS TABLE (image bytea, image_type smallint, image_hash bytea)
    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT b.image, b.image_type, b.image_hash FROM game.lobby_banner AS b WHERE b.id = p_id
$$;

-- ---------------------------------------------------------------------------------------------------
-- Grants
-- ---------------------------------------------------------------------------------------------------

-- The Api reads the banners; nothing of the runtime writes them.
GRANT SELECT ON game.lobby_banner TO platform_app;

-- The writer reads what its UPDATE and DELETE name (V486's lesson: a WHERE needs SELECT on its columns).
GRANT SELECT, DELETE ON game.lobby_banner TO news_mail_writer;
GRANT INSERT (position, image, image_type, width, height, created_by) ON game.lobby_banner TO news_mail_writer;
GRANT UPDATE (position, image, image_type, width, height, action, link, game_id, enabled, starts_at, ends_at, updated_by, updated_at)
    ON game.lobby_banner TO news_mail_writer;
ALTER FUNCTION game.admin_add_lobby_banner(bytea, smallint, integer, integer, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_set_lobby_banner_image(bigint, bytea, smallint, integer, integer, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_update_lobby_banner(bigint, smallint, text, smallint, boolean, timestamptz, timestamptz, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_delete_lobby_banner(bigint) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_move_lobby_banner(bigint, boolean, text) OWNER TO news_mail_writer;

GRANT SELECT ON game.lobby_banner TO admin_board_reader;
ALTER FUNCTION game.admin_lobby_banners() OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_lobby_banner_image(bigint) OWNER TO admin_board_reader;

-- backoffice_app EXECUTEs the functions, and nothing else of the table.
REVOKE ALL ON FUNCTION game.admin_add_lobby_banner(bytea, smallint, integer, integer, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_set_lobby_banner_image(bigint, bytea, smallint, integer, integer, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_update_lobby_banner(bigint, smallint, text, smallint, boolean, timestamptz, timestamptz, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_delete_lobby_banner(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_move_lobby_banner(bigint, boolean, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_lobby_banners() FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_lobby_banner_image(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_add_lobby_banner(bytea, smallint, integer, integer, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_set_lobby_banner_image(bigint, bytea, smallint, integer, integer, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_update_lobby_banner(bigint, smallint, text, smallint, boolean, timestamptz, timestamptz, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_delete_lobby_banner(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_move_lobby_banner(bigint, boolean, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_lobby_banners() TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_lobby_banner_image(bigint) TO backoffice_app;
