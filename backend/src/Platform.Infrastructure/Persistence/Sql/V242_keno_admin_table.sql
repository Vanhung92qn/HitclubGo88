-- Keno's ADMIN board read, V242 — the chỉnh cầu page laid out like the game's table (docs/THIET-KE-KENO.md §4.13). As Roulette's board (V192): ONE read-only SECURITY DEFINER
-- window for backoffice_app, which stays pinned off the round, bet and ticket tables (BackofficeSchemaTests), owned by admin_board_reader (V140: never the role that migrates). It
-- writes nothing, and exposes no token, password or refresh material.
--
-- What it gives the page, for a version of the family by its game_id (gid 415):
--   * round: the game's NEWEST round whatever its status, with its schedule (the page draws the phases from the database's clock, "now"), whether a lever chose its balls, and how
--     many players hold money in it. 🔴 Its balls only once its bets are closed (status 2 closed, 3 settled): they do not exist before, and a refunded round has none.
--   * gates: the round's money per side gate (game.keno_round_gate) and how many players hold a bet on each.
--   * tickets: every ticket of the round — its owner, numbers, price — so that what a set of ten balls would leave the house is worked out by the game's own rules
--     (KenoResultAdmin: RoundRules.Settle), never by a second copy of them in SQL or in the page.
--   * bettors: the round's real players (kind 1), each with what a Super Admin needs to recognise who is on the table, as Roulette's board: username, label, balance (main + safe),
--     lifetime net (report.player_lifetime, never a scan of ledger.entry), the latest login's IP; its stake on each gate, its tickets' count and price, its whole stake, what the
--     settlement gave back (once settled).
--   * history: the newest 150 settled rounds' balls in the order they fell, newest first: the largest block the statistics popup shows.
--   * pending: the set result waiting for the next close; and the newest one a close cancelled, with its reason (a set that would have hit a jackpot ticket in full).
--
-- Cheap on every refresh (the page polls no faster than every 2 s): the newest round by the (game_id, gn) key, its gates, bets and tickets by round_id, a handful of real bettors
-- with keyed lookups, 150 settled rounds by the same key. Live-safe (LiveMigration): one function, its grants and its owner — nothing a running round holds a lock on.

CREATE FUNCTION game.keno_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.ends_at, r.balls, r.steered
          FROM game.keno_round AS r
         WHERE r.game_id = p_game_id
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
                       l.ends_at    AS "endsAt",
                       l.steered,
                       CASE WHEN l.status IN (2, 3) THEN to_jsonb(l.balls) END AS balls,
                       (SELECT count(*) FROM game.keno_round_player AS p WHERE p.round_id = l.id) AS players
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', g.stake,
                       'players', (SELECT count(DISTINCT b.player_id) FROM game.keno_bet AS b WHERE b.round_id = g.round_id AND b.gate = g.gate))
                   ORDER BY g.gate)
              FROM game.keno_round_gate AS g JOIN live AS l ON l.id = g.round_id
        ), '[]'::jsonb),
        'tickets', coalesce((
            SELECT jsonb_agg(jsonb_build_object('player', t.player_id, 'index', t.ticket_index, 'numbers', to_jsonb(t.numbers), 'amount', t.amount)
                   ORDER BY t.player_id, t.ticket_index)
              FROM game.keno_ticket AS t JOIN live AS l ON l.id = t.round_id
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
                       'gates', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('gate', s.gate, 'stake', s.stake) ORDER BY s.gate)
                             FROM (SELECT b.gate, sum(b.amount)::bigint AS stake
                                     FROM game.keno_bet AS b
                                    WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id
                                    GROUP BY b.gate) AS s
                       ), '[]'::jsonb),
                       'tickets', (SELECT count(*) FROM game.keno_ticket AS t WHERE t.round_id = rp.round_id AND t.player_id = rp.player_id),
                       'ticketStake', coalesce((SELECT sum(t.amount) FROM game.keno_ticket AS t
                                                 WHERE t.round_id = rp.round_id AND t.player_id = rp.player_id), 0)::bigint,
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM game.keno_round_player AS rp
              JOIN identity.player AS p ON p.id = rp.player_id
              JOIN live            AS l ON l.id = rp.round_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'balls', to_jsonb(h.balls), 'steered', h.steered) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.balls, r.steered
                  FROM game.keno_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 150
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT to_jsonb(o.balls) AS balls, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.keno_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'refused', (
            SELECT to_jsonb(z) FROM (
                SELECT to_jsonb(o.balls) AS balls, o.created_by AS "createdBy", o.created_at AS "createdAt", o.reason
                  FROM game.keno_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 3 AND o.reason IS NOT NULL
                 ORDER BY o.id DESC
                 LIMIT 1
            ) AS z
        )
    );
$$;

REVOKE ALL ON FUNCTION game.keno_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.keno_admin_table(smallint) TO backoffice_app;

-- What the board reads beyond V241's grants (game.keno_round, game.keno_round_player): the gates, the bets' gate and amount by player and the tickets' numbers and price by
-- player (not their request ids, logins or commands), the set results.
GRANT SELECT ON game.keno_round_gate, game.keno_result_override TO admin_board_reader;
GRANT SELECT (round_id, player_id, gate, amount) ON game.keno_bet TO admin_board_reader;
GRANT SELECT (round_id, player_id, ticket_index, numbers, amount) ON game.keno_ticket TO admin_board_reader;
ALTER FUNCTION game.keno_admin_table(smallint) OWNER TO admin_board_reader;
