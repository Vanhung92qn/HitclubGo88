-- V830 (stamp 20261228000000): how the lobby of a generation-B portal is dressed and where its support menu leads, set at the admin panel
-- ("Mùa & link sảnh"; ticket 01, items 1 and 2; the owner, 2026-12-26). The profile carries both (Platform.Api, SimmsJsonProfile):
-- themeConfig.themeType, the clients' ThemeType (T607/RMCThemeConfig.ts:3-12, the same enum in both), and four links, each read once as a
-- page loads.
--
--   * game.lobby_look: ONE row (id = 1), seeded with the season both portals show today (3, Noel) and no link: nobody sees a change until
--     an admin makes one.
--   * A link is NULL or https with a host and printable ASCII, at most 500 characters (a banner's rule, V530), and never holds "[SESSION]":
--     the lobby's live-chat button writes the player's session id in its place (T589/LobbyViewController.ts, onClickLiveChat), which would
--     hand a login to whoever runs the chat.
--   * hotlines: NULL, or one to five numbers separated by commas, as the client splits them (PopupHotline.ts, loadData).
--   * Written through SECURITY DEFINER functions of news_mail_writer, each returning what it replaced for the admin host's audit row; read
--     by the page through admin_board_reader's; the Api (platform_app) reads the table.
--
-- No money. Live: a table of one row, three functions and grants.

CREATE TABLE game.lobby_look (
    id             smallint    PRIMARY KEY DEFAULT 1,
    season         smallint    NOT NULL DEFAULT 3,
    live_chat_url  text,
    hotlines       text,
    telegram_url   text,
    facebook_url   text,
    season_by      text,
    season_at      timestamptz,
    links_by       text,
    links_at       timestamptz,
    CONSTRAINT ck_lobby_look_one CHECK (id = 1),
    CONSTRAINT ck_lobby_look_season CHECK (season BETWEEN 0 AND 7),
    CONSTRAINT ck_lobby_look_live_chat CHECK (
        live_chat_url IS NULL
        OR (char_length(live_chat_url) <= 500 AND position('[SESSION]' IN live_chat_url) = 0
            AND live_chat_url ~ '^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?([/?#][!-~]*)?$')),
    CONSTRAINT ck_lobby_look_telegram CHECK (
        telegram_url IS NULL
        OR (char_length(telegram_url) <= 500 AND position('[SESSION]' IN telegram_url) = 0
            AND telegram_url ~ '^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?([/?#][!-~]*)?$')),
    CONSTRAINT ck_lobby_look_facebook CHECK (
        facebook_url IS NULL
        OR (char_length(facebook_url) <= 500 AND position('[SESSION]' IN facebook_url) = 0
            AND facebook_url ~ '^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?([/?#][!-~]*)?$')),
    CONSTRAINT ck_lobby_look_hotlines CHECK (
        hotlines IS NULL OR hotlines ~ '^\+?[0-9][0-9.]{4,17}[0-9](,\+?[0-9][0-9.]{4,17}[0-9]){0,4}$'),
    CONSTRAINT ck_lobby_look_season_by CHECK ((season_at IS NULL) = (season_by IS NULL)),
    CONSTRAINT ck_lobby_look_links_by CHECK ((links_at IS NULL) = (links_by IS NULL))
);

INSERT INTO game.lobby_look (id) VALUES (1);

-- Sets the season and returns the one it replaced.
CREATE FUNCTION game.admin_set_lobby_season(p_season smallint, p_by text) RETURNS smallint
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_was smallint;
BEGIN
    SELECT l.season INTO v_was FROM game.lobby_look AS l WHERE l.id = 1 FOR UPDATE;
    UPDATE game.lobby_look SET season = p_season, season_by = p_by, season_at = clock_timestamp() WHERE id = 1;
    RETURN v_was;
END
$$;

-- Sets the four links (NULL = unset) and returns what they were.
CREATE FUNCTION game.admin_set_lobby_links(p_live_chat_url text, p_hotlines text, p_telegram_url text, p_facebook_url text, p_by text)
    RETURNS jsonb
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_was jsonb;
BEGIN
    SELECT jsonb_build_object('liveChatUrl', l.live_chat_url, 'hotlines', l.hotlines, 'telegramUrl', l.telegram_url, 'facebookUrl', l.facebook_url)
      INTO v_was FROM game.lobby_look AS l WHERE l.id = 1 FOR UPDATE;
    UPDATE game.lobby_look
       SET live_chat_url = p_live_chat_url, hotlines = p_hotlines, telegram_url = p_telegram_url, facebook_url = p_facebook_url,
           links_by = p_by, links_at = clock_timestamp()
     WHERE id = 1;
    RETURN v_was;
END
$$;

CREATE FUNCTION game.admin_lobby_look() RETURNS jsonb
    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT jsonb_build_object(
               'season', l.season, 'seasonBy', l.season_by, 'seasonAt', l.season_at,
               'liveChatUrl', l.live_chat_url, 'hotlines', l.hotlines, 'telegramUrl', l.telegram_url, 'facebookUrl', l.facebook_url,
               'linksBy', l.links_by, 'linksAt', l.links_at)
      FROM game.lobby_look AS l WHERE l.id = 1
$$;

-- The Api reads the row; nothing of the runtime writes it.
GRANT SELECT ON game.lobby_look TO platform_app;

GRANT SELECT ON game.lobby_look TO news_mail_writer;
GRANT UPDATE (season, live_chat_url, hotlines, telegram_url, facebook_url, season_by, season_at, links_by, links_at) ON game.lobby_look TO news_mail_writer;
ALTER FUNCTION game.admin_set_lobby_season(smallint, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_set_lobby_links(text, text, text, text, text) OWNER TO news_mail_writer;

GRANT SELECT ON game.lobby_look TO admin_board_reader;
ALTER FUNCTION game.admin_lobby_look() OWNER TO admin_board_reader;

-- backoffice_app EXECUTEs the functions, and nothing else of the table.
REVOKE ALL ON FUNCTION game.admin_set_lobby_season(smallint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_set_lobby_links(text, text, text, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_lobby_look() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_lobby_season(smallint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_set_lobby_links(text, text, text, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_lobby_look() TO backoffice_app;
