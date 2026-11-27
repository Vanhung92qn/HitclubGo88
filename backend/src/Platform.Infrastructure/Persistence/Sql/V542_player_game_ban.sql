-- V542 (stamp 20261127122000): the admin's player detail page, part B2 — a person banned from games, one row per game
-- (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4; the owner's Q4, Q5, 2026-11-27).
--
--   * A ban is identity.player_restriction's row of what 2 (V541), with its game_id: in force while not lifted and not past its until.
--     Its time passing lifts nothing: a ban past its until is not in force, and the next ban of that game lifts it (its history kept).
--   * identity.admin_ban_games bans a person from one game or several (the page's "the whole family"); identity.admin_lift_game_bans
--     lifts them. Both owned by player_admin (V541), each takes the player's row first (FOR NO KEY UPDATE: nothing of it changes),
--     executed by the admin host only. The admin host audits in that same transaction and says player.restricted after COMMIT.
--   * The game hosts read the bans in force (V541's column grants to platform_app: id, player_id, what, game_id, until, lifted_at),
--     every two seconds and on player.restricted; the card tables' hold and deal ask the same in their own transaction.
--   * A bot (kind 2) or a crowd name (kind 3) is never banned: V541's foreign key (player_id, kind = 1).
--
-- Live: two functions and their grants; nothing locked but the catalog.

-- Bans a person from the games named (1 to 64 distinct ids above 0), until a time or for good. A ban not lifted of one of these games
-- is lifted and replaced. The new rows' ids, by game. PLR01: no such person. PLR02: closed for good.
CREATE FUNCTION identity.admin_ban_games(p_player bigint, p_games smallint[], p_until timestamptz, p_reason text, p_by bigint)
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
    IF p_games IS NULL OR cardinality(p_games) NOT BETWEEN 1 AND 64
       OR EXISTS (SELECT 1 FROM unnest(p_games) AS g WHERE g IS NULL OR g <= 0)
       OR (SELECT count(DISTINCT g) FROM unnest(p_games) AS g) <> cardinality(p_games)
    THEN
        RAISE EXCEPTION 'games of 1 to 64 distinct ids above 0' USING ERRCODE = '22023';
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
       SET lifted_at = clock_timestamp(), lifted_by = p_by, lift_reason = 'Thay bằng lần cấm mới'
     WHERE r.player_id = p_player AND r.what = 2 AND r.game_id = ANY (p_games) AND r.lifted_at IS NULL;
    WITH added AS (
        INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by)
        SELECT p_player, 2, g, p_until, why, p_by FROM unnest(p_games) AS g ORDER BY g
        RETURNING id, game_id)
    SELECT array_agg(added.id ORDER BY added.game_id) INTO made FROM added;
    RETURN made;
END
$$;

-- Lifts the person's bans not lifted of the games named (1 to 64 distinct ids above 0): how many it lifted (0: none was there).
-- PLR01: no such person. A closed account's bans are lifted all the same: nothing of it plays.
CREATE FUNCTION identity.admin_lift_game_bans(p_player bigint, p_games smallint[], p_reason text, p_by bigint)
    RETURNS integer
    LANGUAGE plpgsql
    VOLATILE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    why    text := identity.restriction_reason(p_reason);
    lifted integer;
BEGIN
    IF p_games IS NULL OR cardinality(p_games) NOT BETWEEN 1 AND 64
       OR EXISTS (SELECT 1 FROM unnest(p_games) AS g WHERE g IS NULL OR g <= 0)
       OR (SELECT count(DISTINCT g) FROM unnest(p_games) AS g) <> cardinality(p_games)
    THEN
        RAISE EXCEPTION 'games of 1 to 64 distinct ids above 0' USING ERRCODE = '22023';
    END IF;

    PERFORM 1 FROM identity.player AS p WHERE p.id = p_player AND p.kind = 1 FOR NO KEY UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'no person %', p_player USING ERRCODE = 'PLR01';
    END IF;

    UPDATE identity.player_restriction AS r
       SET lifted_at = clock_timestamp(), lifted_by = p_by, lift_reason = why
     WHERE r.player_id = p_player AND r.what = 2 AND r.game_id = ANY (p_games) AND r.lifted_at IS NULL;
    GET DIAGNOSTICS lifted = ROW_COUNT;
    RETURN lifted;
END
$$;

ALTER FUNCTION identity.admin_ban_games(bigint, smallint[], timestamptz, text, bigint) OWNER TO player_admin;
ALTER FUNCTION identity.admin_lift_game_bans(bigint, smallint[], text, bigint) OWNER TO player_admin;

REVOKE ALL ON FUNCTION identity.admin_ban_games(bigint, smallint[], timestamptz, text, bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_lift_game_bans(bigint, smallint[], text, bigint) FROM PUBLIC;

GRANT EXECUTE ON FUNCTION identity.admin_ban_games(bigint, smallint[], timestamptz, text, bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_lift_game_bans(bigint, smallint[], text, bigint) TO backoffice_app;
