-- V975 (stamp 20261227190000): what a game's virtual table shows, for its admin page; Xóc Đĩa's board with it (ticket 08, package 4; the
-- owner, 2026-12-26: "bảy cửa: tiền thật, tiền ảo, số người").
--
--   * game.virtual_table_shown: ONE row a room of a game whose guests are drawn in the game host's memory (no bet, no row, no money): the
--     round, how many guests are there, and by gate the money shown and how many guests with a name hold it (a standing crowd's money has
--     no name). Every game host writes its rooms' rows over, at most every 2 s, when they change (VirtualTablesShown); an older round never
--     replaces a newer one, so the colour leaving at a switch cannot put a finished round back. For any game: a room is the game's own
--     key ('' for a game of one room), the gates its own.
--     UNLOGGED: shown figures, worth nothing after a crash (each host writes them again within 2 s), and a commit that touches nothing
--     else waits for no flush of the log — these writes never stand in line with the money's.
--   * game.xocdia_admin_table (V803's) replaced: every key as it was, and
--       - gates[].people: the round's players on the gate; bettors: its players in all;
--       - virtual: the room's guests and their stakes by gate, null for a room without a row;
--       - history: the newest 100 rounds instead of 20 (the road).
--     Its owner (admin_board_reader) and its grant stay.
--
-- Live-safe: a new table, a function replaced in place, grants. Nothing a running round waits on. The colour still serving meanwhile reads
-- the board's old keys, all here, and writes no row of the new table.

CREATE UNLOGGED TABLE game.virtual_table_shown (
    game_id  smallint    NOT NULL CHECK (game_id >= 1),
    room     text        NOT NULL CHECK (char_length(room) <= 64),
    round_id bigint      NOT NULL,
    people   integer     NOT NULL CHECK (people >= 0),
    -- [{gate, stake, people}], the gates with money alone.
    gates    jsonb       NOT NULL CHECK (jsonb_typeof(gates) = 'array' AND jsonb_array_length(gates) <= 100),
    told_at  timestamptz NOT NULL,
    PRIMARY KEY (game_id, room)
);

COMMENT ON TABLE game.virtual_table_shown IS
    'What each room''s virtual table shows now (guests, their money by gate), written by the game hosts for the admin pages. Shown, never money. V975.';

GRANT SELECT, INSERT, UPDATE ON game.virtual_table_shown TO platform_app;
GRANT SELECT ON game.virtual_table_shown TO admin_board_reader;
GRANT SELECT (round_id, player_id, gate) ON game.xocdia_bet TO admin_board_reader;

CREATE OR REPLACE FUNCTION game.xocdia_admin_table(p_game_id smallint, p_room smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at,
               r.coin1, r.coin2, r.coin3, r.coin4, r.slot1, r.slot2, r.slot3, r.slot4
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
                       CASE WHEN l.status = 2 THEN l.coin1 + l.coin2 + l.coin3 + l.coin4 END AS rt,
                       CASE WHEN l.status = 2 AND l.slot1 IS NOT NULL THEN ARRAY[l.slot1, l.slot2, l.slot3, l.slot4] END AS slots
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake, 'people', (
                       SELECT count(DISTINCT b.player_id) FROM game.xocdia_bet AS b WHERE b.round_id = g.round_id AND b.gate = g.gate)) ORDER BY g.gate)
              FROM game.xocdia_round_gate AS g JOIN live AS l ON l.id = g.round_id
        ), '[]'::jsonb),
        -- The round's players in all: one may stand on several gates.
        'bettors', (SELECT count(*) FROM game.xocdia_round_player AS rp JOIN live AS l ON l.id = rp.round_id),
        'virtual', (
            -- The room's guests as a game host last told them; their stakes only of the round above, never the last one's.
            SELECT jsonb_build_object(
                       'people', v.people,
                       'gates', CASE WHEN v.round_id = (SELECT l.id FROM live AS l) THEN v.gates ELSE '[]'::jsonb END)
              FROM game.virtual_table_shown AS v
             WHERE v.game_id = p_game_id AND v.room = p_room::text
        ),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'rt', h.coin1 + h.coin2 + h.coin3 + h.coin4, 'slots', h.slots) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.coin1, r.coin2, r.coin3, r.coin4,
                       CASE WHEN r.slot1 IS NOT NULL THEN ARRAY[r.slot1, r.slot2, r.slot3, r.slot4] END AS slots
                  FROM game.xocdia_round AS r
                 WHERE r.game_id = p_game_id AND r.room = p_room AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 100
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
            -- Only the jackpot's room keeps a pool: Tứ Linh's room 0 (XocDiaJackpotRoom), 2009's Phoenix room 9; other rooms show none.
            SELECT to_jsonb(z) FROM (
                SELECT pl.amount AS pot, pl.seed, pl.cap,
                       coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'id', a.id, 'gn', a.gn, 'gate', a.gate, 'status', a.status, 'origin', a.origin, 'askedBy', a.asked_by,
                                      'askedAt', a.asked_at, 'decidedAt', a.decided_at, 'reason', a.reason, 'amount', a.amount,
                                      'note', a.note, 'shares', a.shares, 'realShares', a.real_shares, 'realPaid', a.real_paid)
                                  ORDER BY a.id DESC)
                             FROM (
                               SELECT k.id, k.gn, k.gate, k.status, k.origin, k.asked_by, k.asked_at, k.decided_at, k.reason, k.amount, k.note,
                                      (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id) AS shares,
                                      (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet) AS real_shares,
                                      (SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet)::bigint AS real_paid
                                 FROM game.jackpot_pop AS k
                                WHERE k.game_id = p_game_id
                                ORDER BY k.id DESC
                                LIMIT 10
                             ) AS a
                       ), '[]'::jsonb) AS asks
                  FROM game.jackpot_pool AS pl
                 WHERE pl.game_id = p_game_id AND p_room = CASE WHEN p_game_id = 2009 THEN 9 ELSE 0 END
            ) AS z
        )
    );
$$;
