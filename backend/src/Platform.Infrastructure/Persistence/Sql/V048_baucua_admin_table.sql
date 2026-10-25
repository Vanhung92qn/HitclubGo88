-- Bầu Cua (gid 12/16) ADMIN board read, V048 — the live table the redesigned chỉnh-cầu page shows (round + countdown +
-- per-gate stakes + recent results + pending set-result + jackpot meter). The ONE read-only SECURITY DEFINER window for
-- backoffice_app (it writes nothing and stays pinned off the round/bet/jackpot tables); display only. Mirrors
-- game.taixiu_admin_table (V040). The page polls it on an interval, never faster than 2 s.
--
-- The result (three animals) is shown only once the round is CLOSED (status 2): an open round's result is the draw that an
-- admin intervention may still override at the close, so it is not revealed early. 'now' is the database clock, for the
-- page's countdown. Live-safe: a new function + grant; no table touched, no lock a running round holds. Numbered V048.

CREATE FUNCTION game.baucua_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.die1, r.die2, r.die3
          FROM game.baucua_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (1, 2, 5)
         ORDER BY r.gn DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.gn,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.betting_at AS "bettingAt",
                       l.closes_at  AS "closesAt",
                       l.reveals_at AS "revealsAt",
                       l.settles_at AS "settlesAt",
                       CASE WHEN l.status = 2 THEN l.die1 END AS die1,
                       CASE WHEN l.status = 2 THEN l.die2 END AS die2,
                       CASE WHEN l.status = 2 THEN l.die3 END AS die3
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake) ORDER BY g.gate)
              FROM game.baucua_round_gate AS g JOIN live AS l ON l.id = g.round_id
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'die1', h.die1, 'die2', h.die2, 'die3', h.die3) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.die1, r.die2, r.die3
                  FROM game.baucua_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 20
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.die1, o.die2, o.die3, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.baucua_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'jackpot', (
            SELECT to_jsonb(z) FROM (
                SELECT pl.amount AS pot, pl.seed, pl.cap
                  FROM game.jackpot_pool AS pl
                 WHERE pl.game_id = p_game_id
            ) AS z
        )
    );
$$;

REVOKE ALL ON FUNCTION game.baucua_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.baucua_admin_table(smallint) TO backoffice_app;
