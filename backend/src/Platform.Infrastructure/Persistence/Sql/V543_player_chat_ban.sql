-- V543 (stamp 20261127123000): the admin's player detail page, part B3 — a person whose chat is closed, everywhere or game by game
-- (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §5; the owner's Q6, 2026-11-27).
--
--   * A chat ban is identity.player_restriction's row of what 3 (V541, whose ck_player_restriction_game lets it name a game or none):
--     game_id NULL closes the person's chat in every game, a game_id closes it in that game. In force while not lifted and not past its
--     until; its time passing lifts nothing. The unique index of V541 keeps one row not lifted for everywhere and one per game.
--   * identity.admin_ban_chat closes the chat everywhere, or in the games named (the page's "the whole family"); a ban not lifted of the
--     same reach is lifted and replaced. identity.admin_lift_chat_bans lifts the everywhere row and/or the games' rows. Both owned by
--     player_admin (V541), each takes the player's row first (FOR NO KEY UPDATE), executed by the admin host only, which audits in that
--     same transaction and says player.restricted after COMMIT.
--   * The game hosts read the chat bans in force with the game bans (V541's column grants to platform_app) and refuse a line of chat,
--     an emotion and Aviator's brag at their six gates; no statement of money reads them. A tip is no chat: never refused.
--   * A bot (kind 2) or a crowd name (kind 3) is never banned: V541's foreign key (player_id, kind = 1).
--
-- Live: two functions and their grants; nothing locked but the catalog.

-- Closes a person's chat everywhere (p_everywhere, no game named) or in the games named (1 to 64 distinct ids above 0), until a time or
-- for good. A chat ban not lifted of the same reach is lifted and replaced. The new rows' ids (by game; the everywhere row alone).
-- PLR01: no such person. PLR02: closed for good.
CREATE FUNCTION identity.admin_ban_chat(
    p_player bigint, p_everywhere boolean, p_games smallint[], p_until timestamptz, p_reason text, p_by bigint)
    RETURNS bigint[]
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    why  text := identity.restriction_reason(p_reason);
    was  smallint;
    made bigint[];
BEGIN
    IF p_everywhere IS NULL
       OR (p_everywhere AND cardinality(coalesce(p_games, '{}')) <> 0)
       OR (NOT p_everywhere AND (p_games IS NULL OR cardinality(p_games) NOT BETWEEN 1 AND 64
           OR EXISTS (SELECT 1 FROM unnest(p_games) AS g WHERE g IS NULL OR g <= 0)
           OR (SELECT count(DISTINCT g) FROM unnest(p_games) AS g) <> cardinality(p_games)))
    THEN
        RAISE EXCEPTION 'games of 1 to 64 distinct ids above 0, or everywhere and no game' USING ERRCODE = '22023';
    END IF;
    IF p_until IS NOT NULL AND p_until <= clock_timestamp() THEN
        RAISE EXCEPTION 'a ban''s time must be ahead' USING ERRCODE = '22023';
    END IF;

    SELECT p.status INTO was FROM identity.player AS p WHERE p.id = p_player AND p.kind = 1 FOR NO KEY UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'no person %', p_player USING ERRCODE = 'PLR01';
    ELSIF was = 3 THEN
        RAISE EXCEPTION 'player % is closed', p_player USING ERRCODE = 'PLR02';
    END IF;

    UPDATE identity.player_restriction AS r
       SET lifted_at = clock_timestamp(), lifted_by = p_by, lift_reason = 'Thay bằng lần khoá mới'
     WHERE r.player_id = p_player AND r.what = 3 AND r.lifted_at IS NULL
       AND CASE WHEN p_everywhere THEN r.game_id IS NULL ELSE r.game_id = ANY (p_games) END;
    IF p_everywhere THEN
        INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by)
        VALUES (p_player, 3, NULL, p_until, why, p_by)
        RETURNING ARRAY[id] INTO made;
    ELSE
        WITH added AS (
            INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by)
            SELECT p_player, 3, g, p_until, why, p_by FROM unnest(p_games) AS g ORDER BY g
            RETURNING id, game_id)
        SELECT array_agg(added.id ORDER BY added.game_id) INTO made FROM added;
    END IF;
    RETURN made;
END
$$;

-- Lifts the person's chat bans not lifted: the everywhere row (p_everywhere) and/or those of the games named (1 to 64 distinct ids above
-- 0) — one of the two at least. How many it lifted (0: none was there). PLR01: no such person. A closed account's bans are lifted all
-- the same.
CREATE FUNCTION identity.admin_lift_chat_bans(p_player bigint, p_everywhere boolean, p_games smallint[], p_reason text, p_by bigint)
    RETURNS integer
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    why    text := identity.restriction_reason(p_reason);
    named  smallint[] := coalesce(p_games, '{}');
    lifted integer;
BEGIN
    IF p_everywhere IS NULL
       OR (NOT p_everywhere AND cardinality(named) = 0)
       OR (cardinality(named) <> 0 AND (cardinality(named) > 64
           OR EXISTS (SELECT 1 FROM unnest(named) AS g WHERE g IS NULL OR g <= 0)
           OR (SELECT count(DISTINCT g) FROM unnest(named) AS g) <> cardinality(named)))
    THEN
        RAISE EXCEPTION 'games of 1 to 64 distinct ids above 0, or everywhere' USING ERRCODE = '22023';
    END IF;

    PERFORM 1 FROM identity.player AS p WHERE p.id = p_player AND p.kind = 1 FOR NO KEY UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'no person %', p_player USING ERRCODE = 'PLR01';
    END IF;

    UPDATE identity.player_restriction AS r
       SET lifted_at = clock_timestamp(), lifted_by = p_by, lift_reason = why
     WHERE r.player_id = p_player AND r.what = 3 AND r.lifted_at IS NULL
       AND ((p_everywhere AND r.game_id IS NULL) OR r.game_id = ANY (named));
    GET DIAGNOSTICS lifted = ROW_COUNT;
    RETURN lifted;
END
$$;

ALTER FUNCTION identity.admin_ban_chat(bigint, boolean, smallint[], timestamptz, text, bigint) OWNER TO player_admin;
ALTER FUNCTION identity.admin_lift_chat_bans(bigint, boolean, smallint[], text, bigint) OWNER TO player_admin;

REVOKE ALL ON FUNCTION identity.admin_ban_chat(bigint, boolean, smallint[], timestamptz, text, bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_lift_chat_bans(bigint, boolean, smallint[], text, bigint) FROM PUBLIC;

GRANT EXECUTE ON FUNCTION identity.admin_ban_chat(bigint, boolean, smallint[], timestamptz, text, bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_lift_chat_bans(bigint, boolean, smallint[], text, bigint) TO backoffice_app;
