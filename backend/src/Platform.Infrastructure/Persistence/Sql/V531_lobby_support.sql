-- V531 (stamp 20261127111000): the lobby's customer-care links ("CSKH"), set at the admin panel ("Banner & CSKH"; News & Mail lane; the
-- owner 2026-11-27, lead-approved). The client's live-chat button opens get-bid's liveChatUrl, or vipLiveChatUrl for a player the
-- /gameapi/public/user/vip call says is VIP (LobbyViewController.ts:495-525, BEConfigLoaderView.ts:316-317); get-bid reads them here.
--
--   * game.lobby_support: ONE row (id = 1), seeded with no link. Each link is NULL or https with a host and printable ASCII only, at
--     most 500 characters — the same rule as a banner's link (V530). Unset, get-bid says "" (the client then reloads the page on a click:
--     the original's behaviour with an empty link, accepted by the owner — no client patch); an unset VIP link falls back to the plain
--     one at the Api, so a VIP player never gets "" while a link is set.
--   * Written through a SECURITY DEFINER function of news_mail_writer with the admin host's audit row; read by the page through
--     admin_board_reader's; the Api (platform_app) reads the table.
--
-- No money. Live: a table of one row, two functions and grants.

CREATE TABLE game.lobby_support (
    id            smallint    PRIMARY KEY DEFAULT 1,
    chat_url      text,
    vip_chat_url  text,
    updated_by    text,
    updated_at    timestamptz,
    CONSTRAINT ck_lobby_support_one CHECK (id = 1),
    CONSTRAINT ck_lobby_support_chat CHECK (
        chat_url IS NULL OR (char_length(chat_url) <= 500 AND chat_url ~ '^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?([/?#][!-~]*)?$')),
    CONSTRAINT ck_lobby_support_vip CHECK (
        vip_chat_url IS NULL OR (char_length(vip_chat_url) <= 500 AND vip_chat_url ~ '^https://[A-Za-z0-9.-]+(:[0-9]{1,5})?([/?#][!-~]*)?$')),
    CONSTRAINT ck_lobby_support_updated CHECK ((updated_at IS NULL) = (updated_by IS NULL))
);

INSERT INTO game.lobby_support (id) VALUES (1);

-- Sets both links (NULL = unset) and returns what they were, for the admin host's audit row.
CREATE FUNCTION game.admin_set_lobby_support(p_chat_url text, p_vip_chat_url text, p_by text) RETURNS jsonb
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_was jsonb;
BEGIN
    SELECT jsonb_build_object('chatUrl', s.chat_url, 'vipChatUrl', s.vip_chat_url) INTO v_was
      FROM game.lobby_support AS s WHERE s.id = 1 FOR UPDATE;
    UPDATE game.lobby_support
       SET chat_url = p_chat_url, vip_chat_url = p_vip_chat_url, updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = 1;
    RETURN v_was;
END
$$;

CREATE FUNCTION game.admin_lobby_support() RETURNS jsonb
    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT jsonb_build_object('chatUrl', s.chat_url, 'vipChatUrl', s.vip_chat_url, 'updatedBy', s.updated_by, 'updatedAt', s.updated_at)
      FROM game.lobby_support AS s WHERE s.id = 1
$$;

-- The Api reads the links; nothing of the runtime writes them.
GRANT SELECT ON game.lobby_support TO platform_app;

GRANT SELECT ON game.lobby_support TO news_mail_writer;
GRANT UPDATE (chat_url, vip_chat_url, updated_by, updated_at) ON game.lobby_support TO news_mail_writer;
ALTER FUNCTION game.admin_set_lobby_support(text, text, text) OWNER TO news_mail_writer;

GRANT SELECT ON game.lobby_support TO admin_board_reader;
ALTER FUNCTION game.admin_lobby_support() OWNER TO admin_board_reader;

-- backoffice_app EXECUTEs the functions, and nothing else of the table.
REVOKE ALL ON FUNCTION game.admin_set_lobby_support(text, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_lobby_support() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_lobby_support(text, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_lobby_support() TO backoffice_app;
