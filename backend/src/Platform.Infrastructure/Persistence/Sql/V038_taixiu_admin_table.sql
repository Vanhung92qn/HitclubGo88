-- Tài Xỉu (gid 100) ADMIN live-table read for the chỉnh cầu page (P8 level 2). The admin panel shows the current round
-- like the game board — phiên, trạng thái, giờ, tổng cược + số người mỗi cửa, danh sách người đang cược, lịch sử — so the
-- operator sees who is on the table before setting a result. The admin host (backoffice_app) is pinned OFF the round and
-- bet tables (BackofficeSchemaTests); this ONE read-only SECURITY DEFINER function is its only window onto them, returning
-- a bounded JSON summary and nothing else. It never writes, and it exposes no username or login — only a player's id,
-- display name, kind and stake.
--
-- Live-safe (LiveMigration): a new function and its grant — nothing touches an existing table. Numbered V038 (owner's
-- order 2026-10-22; Phase 4 moves to V039). The player-facing settlement is unchanged; this is display only.

CREATE FUNCTION game.taixiu_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        -- The round on the table now: open, closed (dice drawn, paying) or frozen — never a settled one, which is history.
        SELECT r.id, r.sid, r.status, r.opens_at, r.closes_at, r.die1, r.die2, r.die3
          FROM game.round AS r
         WHERE r.game_id = p_game_id AND r.status IN (1, 2, 5)
         ORDER BY r.sid DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.sid,
                       l.status,
                       l.opens_at  AS "opensAt",
                       l.closes_at AS "closesAt",
                       l.die1, l.die2, l.die3,
                       coalesce((SELECT s.stake   FROM game.round_side AS s WHERE s.round_id = l.id AND s.side = 1), 0) AS "taiStake",
                       coalesce((SELECT s.players FROM game.round_side AS s WHERE s.round_id = l.id AND s.side = 1), 0) AS "taiPlayers",
                       coalesce((SELECT s.stake   FROM game.round_side AS s WHERE s.round_id = l.id AND s.side = 2), 0) AS "xiuStake",
                       coalesce((SELECT s.players FROM game.round_side AS s WHERE s.round_id = l.id AND s.side = 2), 0) AS "xiuPlayers"
                  FROM live AS l
            ) AS x
        ),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', rp.player_id,
                       'name', p.display_name,
                       'kind', p.kind,
                       'side', rp.side,
                       'stake', rp.stake)
                   ORDER BY rp.stake DESC)
              FROM game.round_player AS rp
              JOIN identity.player   AS p ON p.id = rp.player_id
              JOIN live              AS l ON l.id = rp.round_id
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('sid', h.sid, 'die1', h.die1, 'die2', h.die2, 'die3', h.die3)
                   ORDER BY h.sid DESC)
              FROM (
                SELECT r.sid, r.die1, r.die2, r.die3
                  FROM game.round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.sid DESC
                 LIMIT 20
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.die1, o.die2, o.die3, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.taixiu_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        )
    );
$$;

-- A SECURITY DEFINER function is EXECUTE-to-PUBLIC by default; close that and grant only the admin role.
REVOKE ALL ON FUNCTION game.taixiu_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.taixiu_admin_table(smallint) TO backoffice_app;
