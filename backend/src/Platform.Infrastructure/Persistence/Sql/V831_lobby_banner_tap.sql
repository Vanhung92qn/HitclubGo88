-- V831 (stamp 20261228000100): what a tap on a lobby banner does on the GENERATION-B wire (Hitclub, Go88; ticket 01 of batch 4, work 3;
-- the owner 2026-12-26). V530 made game.lobby_banner for Sunwin's client, whose BannerView reads one command STRING; the generation-B
-- clients read an object instead -- bannerInfo.configBanner[].action.{web,mobile}.gameid -- and dispatch that name through a closed switch
-- (Client/hitclub/assets/scripts/T588/BannerActionHandler.ts:49-121, handleBannerAction; Go88's T588 the same), falling through to "open
-- this lobby tile" for any name it does not know (:118-119, openGame). Sunwin's action/link/game_id stay as they are, unread on this line.
--
--   * tap: which case of that switch, a closed list this line's C# names (Platform.Infrastructure.Lobby.BannerTap). 0 none, 1 a link,
--     2 a lobby tile, then the popups the two clients really have.
--   * tap_arg: that case's one argument, and nothing for every other case -- the https link (1), the tile's id as the client's lobby
--     spells it (2, "vgmn_100", "qs_txgo-101", "gp-slot-aztec"), the settings popup's key (17, PopupSetting.ts:27-32). The id and the key
--     are CLOSED LISTS in C# (BannerTapTargets); here the shape alone, so nothing with a space or a control character is stored.
--   * The clients draw at most FIVE banners (the lobby prefab's nodeBanner: _frompack/NewLobby.prefab, five page_N nodes of 253 x 399 in
--     Hitclub, 254 x 396 in Go88) and silently drop the rest, so the page warns past five; the table's cap of ten stays.
--
-- No money, no RefKind/AccountKind. Live: two columns with a constant default, one CHECK (a table of at most ten rows), one function made
-- and one replaced, grants. V530's admin_update_lobby_banner is left in place, unread by this line's page.

ALTER TABLE game.lobby_banner
    ADD COLUMN tap     smallint NOT NULL DEFAULT 0,
    ADD COLUMN tap_arg text;

-- The argument belongs to the three cases that take one, and to no other; its shape only -- which one of the closed list it must be is
-- C#'s word. The link's expression is ck_lobby_banner_link's, so one link cannot pass here and fail there.
ALTER TABLE game.lobby_banner
    ADD CONSTRAINT ck_lobby_banner_tap CHECK (
        tap BETWEEN 0 AND 17
        AND CASE tap
            WHEN 1 THEN tap_arg IS NOT NULL AND char_length(tap_arg) <= 500
                        AND tap_arg ~ '^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?([/?#][!-~]*)?$'
            WHEN 2 THEN tap_arg IS NOT NULL AND tap_arg ~ '^[A-Za-z0-9][A-Za-z0-9_-]{1,39}$'
            WHEN 17 THEN tap_arg IS NOT NULL AND tap_arg ~ '^[a-zA-Z]{1,40}$'
            ELSE tap_arg IS NULL
        END);

-- ---------------------------------------------------------------------------------------------------
-- The admin's write (SECURITY DEFINER, news_mail_writer), beside V530's: what a tap does on this line's wire, whether the banner is on and
-- its window. False when there is no such banner. One lock serialises it with V530's writes, so the order and the cap still hold.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_set_lobby_banner_tap(
    p_id bigint, p_tap smallint, p_tap_arg text, p_enabled boolean, p_starts_at timestamptz, p_ends_at timestamptz, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_banner'));
    UPDATE game.lobby_banner
       SET tap = p_tap, tap_arg = p_tap_arg, enabled = p_enabled, starts_at = p_starts_at, ends_at = p_ends_at,
           updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id;
    RETURN FOUND;
END
$$;

-- The page's list, V530's with the tap in it.
CREATE OR REPLACE FUNCTION game.admin_lobby_banners() RETURNS jsonb
    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(
               jsonb_build_object(
                   'id', b.id, 'imageType', b.image_type, 'imageHash', encode(b.image_hash, 'hex'), 'bytes', octet_length(b.image),
                   'width', b.width, 'height', b.height, 'action', b.action, 'link', b.link, 'gameId', b.game_id,
                   'tap', b.tap, 'tapArg', b.tap_arg, 'enabled', b.enabled, 'startsAt', b.starts_at, 'endsAt', b.ends_at,
                   'showing', b.enabled AND (b.starts_at IS NULL OR b.starts_at <= now()) AND (b.ends_at IS NULL OR b.ends_at > now()),
                   'createdBy', b.created_by, 'createdAt', b.created_at, 'updatedBy', b.updated_by, 'updatedAt', b.updated_at)
               ORDER BY b.position, b.id), '[]'::jsonb)
      FROM game.lobby_banner AS b
$$;

-- ---------------------------------------------------------------------------------------------------
-- Grants. The Api already SELECTs the whole table; the writer and the reader need the two new columns named.
-- ---------------------------------------------------------------------------------------------------

GRANT UPDATE (tap, tap_arg) ON game.lobby_banner TO news_mail_writer;
ALTER FUNCTION game.admin_set_lobby_banner_tap(bigint, smallint, text, boolean, timestamptz, timestamptz, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_lobby_banners() OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_set_lobby_banner_tap(bigint, smallint, text, boolean, timestamptz, timestamptz, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_lobby_banners() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_lobby_banner_tap(bigint, smallint, text, boolean, timestamptz, timestamptz, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_lobby_banners() TO backoffice_app;
