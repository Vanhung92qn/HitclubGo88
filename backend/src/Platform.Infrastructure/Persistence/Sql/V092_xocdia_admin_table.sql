-- Xóc Đĩa (gid 14 Tứ Linh / gid 9 Classic) ADMIN board read, V092 — the live table the chỉnh-cầu page shows for ONE room
-- (round + countdown + per-gate stakes + recent results + pending set-cầu + jackpot meter). Per ROOM: the page picks a
-- room and polls this; one read-only SECURITY DEFINER window for backoffice_app (writes nothing, pinned off the
-- round/bet/jackpot tables); display only. Mirrors game.baucua_admin_table (V048), adapted for four coins / seven gates.
--
-- The result (four coins + rt, the white-coin count 0..4) is shown only once the round is CLOSED (status 2): an open
-- round's result is the draw an admin intervention may still override at the close, so it is not revealed early. 'now' is
-- the database clock, for the page's countdown. The jackpot meter is only the jackpot room's (XocDiaJackpotRoom.Room = 0,
-- Tứ Linh) — other rooms show none. Live-safe: a new function + grant; no table touched. Numbered V092.

CREATE FUNCTION game.xocdia_admin_table(p_game_id smallint, p_room smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at,
               r.coin1, r.coin2, r.coin3, r.coin4
          FROM game.xocdia_round AS r
         WHERE r.game_id = p_game_id AND r.room = p_room AND r.status IN (1, 2, 5)
         ORDER BY r.gn DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'room', p_room,
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.gn,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.betting_at AS "bettingAt",
                       l.closes_at  AS "closesAt",
                       l.reveals_at AS "revealsAt",
                       l.settles_at AS "settlesAt",
                       CASE WHEN l.status = 2 THEN l.coin1 END AS coin1,
                       CASE WHEN l.status = 2 THEN l.coin2 END AS coin2,
                       CASE WHEN l.status = 2 THEN l.coin3 END AS coin3,
                       CASE WHEN l.status = 2 THEN l.coin4 END AS coin4,
                       CASE WHEN l.status = 2 THEN l.coin1 + l.coin2 + l.coin3 + l.coin4 END AS rt
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake) ORDER BY g.gate)
              FROM game.xocdia_round_gate AS g JOIN live AS l ON l.id = g.round_id
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'rt', h.coin1 + h.coin2 + h.coin3 + h.coin4) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.coin1, r.coin2, r.coin3, r.coin4
                  FROM game.xocdia_round AS r
                 WHERE r.game_id = p_game_id AND r.room = p_room AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 20
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.coin1, o.coin2, o.coin3, o.coin4, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.xocdia_result_override AS o
                 WHERE o.game_id = p_game_id AND o.room = p_room AND o.status = 1
            ) AS y
        ),
        'jackpot', (
            -- Only the jackpot room (XocDiaJackpotRoom.Room = 0, Tứ Linh) keeps a pool; other rooms show none.
            SELECT to_jsonb(z) FROM (
                SELECT pl.amount AS pot, pl.seed, pl.cap
                  FROM game.jackpot_pool AS pl
                 WHERE pl.game_id = p_game_id AND p_room = 0
            ) AS z
        )
    );
$$;

REVOKE ALL ON FUNCTION game.xocdia_admin_table(smallint, smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.xocdia_admin_table(smallint, smallint) TO backoffice_app;
