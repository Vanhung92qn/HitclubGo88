-- V483 (stamp 20261123130000): the lobby ticker's lines, written by the admin ("Notify"; News & Mail lane; owner 2026-11-23,
-- lead-reviewed). The owner rethought Phase 2a: the ticker no longer shows win lines (virtual or real) — only the announcements the
-- admin adds, such as "Xu ảo, bảo mật tối đa tại DOMAIN.COM", where DOMAIN.COM becomes the site's host, upper-case, when a game host
-- builds the lines (from Platform:PublicOrigin — never stored here, so a new domain changes every line by itself).
--
--   * game.lobby_notify_line: one row a line, in order (position, then id), each on or off. At most 10 rows; a line is 1 to 100
--     characters, trimmed, plain text: no control character, nothing outside the BMP (an emoji may draw as a box in the client and a
--     cut could split it). The game hosts (platform_app) read the enabled lines every few seconds and push cmd 104 when the set changed.
--   * Written like the automatic-news settings (V481): configuration, not a lobby row — so through SECURITY DEFINER functions of
--     news_mail_writer (V480: member of nothing, owns these), with the admin host's audit row; read through admin_board_reader's.
--
-- No money, no RefKind/AccountKind. Live: a table, five functions and grants; nothing that serves a player reads it until a game host
-- of this version does.

CREATE TABLE game.lobby_notify_line (
    id         bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    text       text        NOT NULL,
    enabled    boolean     NOT NULL DEFAULT true,
    position   integer     NOT NULL,
    created_by text        NOT NULL,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_by text,
    updated_at timestamptz,
    CONSTRAINT ck_lobby_notify_text CHECK (char_length(text) BETWEEN 1 AND 100 AND text = btrim(text, ' ')),
    -- Plain text the client's label draws: no control character (a new line, a tab), no code point past U+FFFF (an emoji).
    CONSTRAINT ck_lobby_notify_plain CHECK (text !~ '[[:cntrl:]]' AND text !~ '[\U00010000-\U0010FFFF]'),
    CONSTRAINT ck_lobby_notify_updated CHECK ((updated_at IS NULL) = (updated_by IS NULL))
);

-- ---------------------------------------------------------------------------------------------------
-- The admin's writes (SECURITY DEFINER, news_mail_writer). One lock serialises them, so the cap of 10 and the order hold under two
-- admins at once.
-- ---------------------------------------------------------------------------------------------------

-- Adds a line at the end, on. Raises NTF01 when there are 10 already.
CREATE FUNCTION game.admin_add_notify_line(p_text text, p_by text) RETURNS bigint
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_id bigint;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_notify_line'));
    IF (SELECT count(*) FROM game.lobby_notify_line) >= 10 THEN
        RAISE EXCEPTION 'The ticker holds at most 10 lines.' USING ERRCODE = 'NTF01';
    END IF;

    INSERT INTO game.lobby_notify_line (text, enabled, position, created_by)
    VALUES (p_text, true, coalesce((SELECT max(l.position) FROM game.lobby_notify_line AS l), 0) + 1, p_by)
    RETURNING id INTO v_id;
    RETURN v_id;
END
$$;

-- Changes a line's words and whether it is on. False when there is no such line.
CREATE FUNCTION game.admin_update_notify_line(p_id bigint, p_text text, p_enabled boolean, p_by text) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_notify_line'));
    UPDATE game.lobby_notify_line
       SET text = p_text, enabled = p_enabled, updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id;
    RETURN FOUND;
END
$$;

-- Removes a line and returns what it said (for the admin host's audit row); NULL when there is no such line.
CREATE FUNCTION game.admin_delete_notify_line(p_id bigint) RETURNS text
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_text text;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_notify_line'));
    DELETE FROM game.lobby_notify_line WHERE id = p_id RETURNING text INTO v_text;
    RETURN v_text;
END
$$;

-- Moves a line one place up (p_up) or down: the list is numbered 1..n in its order, then the line swaps with its neighbour. False
-- when there is no such line, or it is already first (up) / last (down).
CREATE FUNCTION game.admin_move_notify_line(p_id bigint, p_up boolean, p_by text) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_place integer;
    v_other bigint;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('game.lobby_notify_line'));
    UPDATE game.lobby_notify_line AS l
       SET position = n.place
      FROM (SELECT x.id, row_number() OVER (ORDER BY x.position, x.id)::integer AS place FROM game.lobby_notify_line AS x) AS n
     WHERE l.id = n.id AND l.position <> n.place;

    SELECT l.position INTO v_place FROM game.lobby_notify_line AS l WHERE l.id = p_id;
    IF NOT FOUND THEN
        RETURN false;
    END IF;

    SELECT l.id INTO v_other FROM game.lobby_notify_line AS l WHERE l.position = (CASE WHEN p_up THEN v_place - 1 ELSE v_place + 1 END);
    IF v_other IS NULL THEN
        RETURN false;
    END IF;

    UPDATE game.lobby_notify_line SET position = (CASE WHEN p_up THEN v_place - 1 ELSE v_place + 1 END), updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = p_id;
    UPDATE game.lobby_notify_line SET position = v_place, updated_by = p_by, updated_at = clock_timestamp()
     WHERE id = v_other;
    RETURN true;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- The page's read (admin_board_reader): every line, in order, on or off.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_notify_lines() RETURNS jsonb
    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(
               jsonb_build_object('id', l.id, 'text', l.text, 'enabled', l.enabled, 'createdBy', l.created_by, 'createdAt', l.created_at,
                                  'updatedBy', l.updated_by, 'updatedAt', l.updated_at)
               ORDER BY l.position, l.id), '[]'::jsonb)
      FROM game.lobby_notify_line AS l
$$;

-- ---------------------------------------------------------------------------------------------------
-- Grants
-- ---------------------------------------------------------------------------------------------------

-- The game hosts read the enabled lines; nothing of the runtime writes them.
GRANT SELECT ON game.lobby_notify_line TO platform_app;

GRANT SELECT, DELETE ON game.lobby_notify_line TO news_mail_writer;
GRANT INSERT (text, enabled, position, created_by) ON game.lobby_notify_line TO news_mail_writer;
GRANT UPDATE (text, enabled, position, updated_by, updated_at) ON game.lobby_notify_line TO news_mail_writer;
ALTER FUNCTION game.admin_add_notify_line(text, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_update_notify_line(bigint, text, boolean, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_delete_notify_line(bigint) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_move_notify_line(bigint, boolean, text) OWNER TO news_mail_writer;

GRANT SELECT ON game.lobby_notify_line TO admin_board_reader;
ALTER FUNCTION game.admin_notify_lines() OWNER TO admin_board_reader;

-- backoffice_app EXECUTEs the functions, and nothing else of the table.
REVOKE ALL ON FUNCTION game.admin_add_notify_line(text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_update_notify_line(bigint, text, boolean, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_delete_notify_line(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_move_notify_line(bigint, boolean, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_notify_lines() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_add_notify_line(text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_update_notify_line(bigint, text, boolean, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_delete_notify_line(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_move_notify_line(bigint, boolean, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_notify_lines() TO backoffice_app;
