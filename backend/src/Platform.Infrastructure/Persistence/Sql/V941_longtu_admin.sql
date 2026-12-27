-- Long Tu 612's ADMIN read, V941 (ticket 25 of đợt 4, step "trang admin"; docs/cong/go88/HOP-DONG-LONG-TU.md §8.3) — the chỉnh cầu page,
-- as Tam Hoa's (V792, of which this is a copy without the jackpot: Long Tu has no pool of any kind, contract §1). backoffice_app stays
-- pinned off the round and bet tables (BackofficeSchemaTests) and reaches them through one SECURITY DEFINER window owned by
-- admin_board_reader, the NOLOGIN role of V140 (never the role that migrates). The window exposes no token, no password and no refresh
-- material, and it writes nothing.
--
-- 🔴 Where Long Tu differs from every game before it: THREE of each side's four cards are face up on the player's screen while the round
-- runs, so the board must show them — the admin picks a result from the standing on the table, and a lever may miss (contract §8.3). So
-- this board's owner IS granted drawn_blue and drawn_red, unlike Tam Hoa's, and the secret is kept by the SLICE instead:
--   * a live round hands over drawn_blue[1:up] and drawn_red[1:up], where `up` is how many cards each side has turned over on the
--     DATABASE's clock — the very expression the players' own reads use (LongTuRoundStore.TurnedNowSql), never more than three. The fourth
--     card of each side, the one a lever may still swap, is never in the board
--   * a closed or settled round hands over the cards SHOWN, which the client already has, with the result and its source
--   * result_key is granted to NOBODY: the function cannot read it, so no edit of this board can publish the commitment's key before the
--     round reveals it (contract §7). Every column is named one by one for that reason — "r.*" would ask for the key.
-- LongTuAdminTests holds all of this over real rounds.
--
-- game.longtu_admin_table(game, counter) — admin_board_reader. The round numbered `counter`, or the game's NEWEST round when it is null:
--   * round: its schedule (the page draws the phases from the database's clock, "now"), its status, the betting turn the clock is in, the
--     cards up on each side, the six quotes it published at its open, how many real players hold money in it, and — once its bets are
--     closed (status 2 closed, 3 settled) — its result and where the result came from (1 the deal, 2 the admin's set result, 3 auto-lose).
--   * cells: the round's six cells (turn 0..2 × side 1 blue, 2 red) with the quote each was published at and the real money on it. What a
--     result would leave the house is worked out by the game's own rules (LongTuResultAdmin: RoundRules.Settle), never by a second copy of
--     them here — and so is which results a lever can still reach (Lever.Reachable).
--   * bettors: the round's real players (kind 1), as Tam Hoa's board: name, label, balance (main + safe), lifetime net
--     (report.player_lifetime), the latest login's IP; its stake on each cell with the quote it was taken at, its whole stake, and what the
--     settlement gave back (once settled).
--   * history: the newest 100 settled rounds: result, source, the cards shown, the real players' stakes and returns.
--   * pending: the set result waiting for a close it fits, with how many closes have passed it by (missed); sets: the newest ten.
--
-- Cheap on every refresh (the page polls no faster than every 2 s): the round by its (game_id, counter) key, its bets and positions by
-- round_id, a handful of real bettors with keyed lookups, 100 settled rounds by ix_longtu_round_settled. Live-safe (LiveMigration): one
-- function, its grants and its owner — nothing a running round holds a lock on.

CREATE FUNCTION game.longtu_admin_table(p_game_id smallint, p_counter bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.counter, r.status, r.opens_at, r.closes_at, r.settles_at, r.ends_at, r.closed_at, r.settled_at, r.voided_at,
               r.drawn_blue, r.drawn_red, r.odds_blue, r.odds_red, r.shown_blue, r.shown_red, r.result, r.result_source,
               -- How many cards each side has turned over, on the database's clock: one at the open and one more each turn gone by, never
               -- fewer than one or more than three (LongTuRoundStore.TurnedNowSql, the same expression the players' reads slice by).
               LEAST(3, GREATEST(1, 1 + floor(extract(epoch from (clock_timestamp() - r.opens_at)) * 3
                                              / extract(epoch from (r.settles_at - r.opens_at)))::int)) AS up
          FROM game.longtu_round AS r
         WHERE r.game_id = p_game_id AND (p_counter IS NULL OR r.counter = p_counter)
         ORDER BY r.counter DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.counter,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.closes_at  AS "closesAt",
                       l.settles_at AS "settlesAt",
                       l.ends_at    AS "endsAt",
                       l.closed_at  AS "closedAt",
                       l.settled_at AS "settledAt",
                       l.voided_at  AS "voidedAt",
                       -- The betting turn the clock is in, 0 first; null once the round takes no more bets.
                       CASE WHEN l.status = 1 THEN l.up - 1 END AS turn,
                       -- 🔴 The cards UP: all four once they are shown, otherwise only the ones turned over.
                       to_jsonb(CASE WHEN l.status IN (2, 3) THEN l.shown_blue ELSE l.drawn_blue[1:l.up] END) AS blue,
                       to_jsonb(CASE WHEN l.status IN (2, 3) THEN l.shown_red  ELSE l.drawn_red[1:l.up]  END) AS red,
                       to_jsonb(l.odds_blue) AS "oddsBlue",
                       to_jsonb(l.odds_red)  AS "oddsRed",
                       CASE WHEN l.status IN (2, 3) THEN l.result END        AS result,
                       CASE WHEN l.status IN (2, 3) THEN l.result_source END AS source,
                       (SELECT count(*) FROM game.longtu_round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id
                         WHERE rp.round_id = l.id AND p.kind = 1) AS players
                  FROM live AS l
            ) AS x
        ),
        'cells', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'turn', c.turn, 'side', c.side, 'odds', c.odds,
                       'stake', coalesce(m.stake, 0), 'players', coalesce(m.players, 0))
                   ORDER BY c.turn, c.side)
              FROM live AS l
              CROSS JOIN LATERAL (
                  SELECT t.turn, s.side,
                         (CASE WHEN s.side = 1 THEN l.odds_blue[t.turn + 1] ELSE l.odds_red[t.turn + 1] END) AS odds
                    FROM generate_series(0, 2) AS t(turn), generate_series(1, 2) AS s(side)
              ) AS c
              LEFT JOIN LATERAL (
                  SELECT sum(b.amount)::bigint AS stake, count(DISTINCT b.player_id) AS players
                    FROM game.longtu_bet AS b
                    JOIN identity.player AS p ON p.id = b.player_id
                   WHERE b.round_id = l.id AND p.kind = 1 AND b.turn = c.turn AND b.side = c.side
              ) AS m ON true
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', rp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'kind', p.kind,
                       'effLabel', coalesce(p.label, p.kind),
                       'stake', rp.stake,
                       'returned', rp.returned,
                       'cells', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('turn', s.turn, 'side', s.side, 'stake', s.stake, 'odds', s.odds)
                                  ORDER BY s.turn, s.side)
                             FROM (SELECT b.turn, b.side, sum(b.amount)::bigint AS stake, max(b.odds) AS odds
                                     FROM game.longtu_bet AS b
                                    WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id
                                    GROUP BY b.turn, b.side) AS s
                       ), '[]'::jsonb),
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM game.longtu_round_player AS rp
              JOIN identity.player AS p ON p.id = rp.player_id
              JOIN live            AS l ON l.id = rp.round_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'counter', h.counter, 'result', h.result, 'source', h.result_source,
                       'blue', to_jsonb(h.shown_blue), 'red', to_jsonb(h.shown_red),
                       'settledAt', h.settled_at, 'players', h.players, 'stake', h.stake, 'returned', h.returned)
                   ORDER BY h.settled_at DESC, h.counter DESC)
              FROM (
                SELECT r.counter, r.result, r.result_source, r.shown_blue, r.shown_red, r.settled_at, m.players, m.stake, m.returned
                  FROM game.longtu_round AS r
                  CROSS JOIN LATERAL (
                      SELECT count(*) AS players, coalesce(sum(rp.stake), 0)::bigint AS stake, coalesce(sum(rp.returned), 0)::bigint AS returned
                        FROM game.longtu_round_player AS rp
                        JOIN identity.player AS p ON p.id = rp.player_id
                       WHERE rp.round_id = r.id AND p.kind = 1) AS m
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.settled_at DESC
                 LIMIT 100
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.result, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note, o.missed
                  FROM game.longtu_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        -- 🔴 What became of the levers asked for: a set result that no close could lay waits, and its misses are counted. The page says so
        -- plainly instead of leaving the admin to wonder why the round ended the other way (contract §8.3).
        'sets', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', o.id, 'result', o.result, 'status', o.status, 'createdBy', o.created_by, 'createdAt', o.created_at,
                       'note', o.note, 'missed', o.missed, 'appliedAt', o.applied_at,
                       'appliedCounter', (SELECT ar.counter FROM game.longtu_round AS ar WHERE ar.id = o.applied_round_id))
                   ORDER BY o.id DESC)
              FROM (
                SELECT k.id, k.result, k.status, k.created_by, k.created_at, k.note, k.missed, k.applied_at, k.applied_round_id
                  FROM game.longtu_result_override AS k
                 WHERE k.game_id = p_game_id
                 ORDER BY k.id DESC
                 LIMIT 10
              ) AS o
        ), '[]'::jsonb)
    );
$$;

REVOKE ALL ON FUNCTION game.longtu_admin_table(smallint, bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.longtu_admin_table(smallint, bigint) TO backoffice_app;

-- What the board reads of Long Tu: its rounds' columns 🔴 but result_key, which no role may read; its positions and set results; the bets'
-- cell, amount and quote by player (not their request ids or logins). The players, accounts, logins and lifetime report are
-- admin_board_reader's since V140/V192.
GRANT SELECT (id, game_id, counter, status, opens_at, closes_at, settles_at, ends_at, closed_at, settled_at, voided_at,
              drawn_blue, drawn_red, odds_blue, odds_red, shown_blue, shown_red, result, result_source)
    ON game.longtu_round TO admin_board_reader;
GRANT SELECT ON game.longtu_round_player, game.longtu_result_override TO admin_board_reader;
GRANT SELECT (round_id, player_id, turn, side, amount, odds) ON game.longtu_bet TO admin_board_reader;
ALTER FUNCTION game.longtu_admin_table(smallint, bigint) OWNER TO admin_board_reader;
