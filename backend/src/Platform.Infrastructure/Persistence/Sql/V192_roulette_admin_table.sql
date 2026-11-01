-- Roulette's ADMIN board read, V192 — the chỉnh cầu page laid out like the game's table (docs/THIET-KE-ROULETTE.md §4.13). As Baccarat's board (V152): ONE read-only SECURITY DEFINER
-- window for backoffice_app, which stays pinned off the round and bet tables (BackofficeSchemaTests), owned by admin_board_reader (V140: never the role that migrates). It writes
-- nothing, and exposes no token, password or refresh material.
--
-- What it gives the page, for a version of the family by its game_id (3D is gid 427):
--   * round: the game's NEWEST round whatever its status, with its schedule (the page draws the phases from the database's clock, "now"), whether a lever chose its number, and how
--     many players hold a bet in it. 🔴 Its number only once its bets are closed (status 2 closed, 3 settled): it does not exist before, and a refunded round has none.
--   * gates: the round's money per gate (game.roulette_round_gate), a gate cancelled to nothing included, and how many players hold a LIVE bet on each: real money only, the virtual
--     table writes nothing. RouletteResultAdmin adds each gate's name and what each number would leave the house, by the game's own rules.
--   * bettors: the round's real players (kind 1), each with what a Super Admin needs to recognise who is on the table, as Baccarat's board: username, label, balance (main + safe),
--     lifetime net (report.player_lifetime, never a scan of ledger.entry), the latest login's IP; and its live stake on each gate, its total, what it cancelled, what the settlement
--     gave back (once settled). A player who cancelled all it held is shown with a stake of 0: what it did is what the page is for.
--   * history: the newest 150 settled rounds' numbers, newest first: the largest block the statistics popups show.
--   * pending: the set result waiting for the next close.
--   * jackpot: the pool's amount, and the newest round's ask: its gate and what became of it.
--
-- Cheap on every refresh (the page polls no faster than every 2 s): the newest round by the (game_id, gn) key, its gates and bets by round_id, a handful of real bettors with keyed
-- lookups, 150 settled rounds by the same key. Live-safe (LiveMigration): one function, its grants and its owner — nothing a running round holds a lock on.

CREATE FUNCTION game.roulette_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.settles_at, r.ends_at, r.result, r.steered
          FROM game.roulette_round AS r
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
                       l.settles_at AS "settlesAt",
                       l.ends_at    AS "endsAt",
                       l.steered,
                       CASE WHEN l.status IN (2, 3) THEN l.result END AS result,
                       (SELECT count(*) FROM game.roulette_round_player AS p WHERE p.round_id = l.id AND p.stake > 0) AS players
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', g.stake,
                       'players', (SELECT count(DISTINCT b.player_id) FROM game.roulette_bet AS b
                                    WHERE b.round_id = g.round_id AND b.gate = g.gate AND b.cancelled_by IS NULL))
                   ORDER BY g.gate)
              FROM game.roulette_round_gate AS g JOIN live AS l ON l.id = g.round_id
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', rp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'kind', p.kind,
                       'effLabel', coalesce(p.label, p.kind),
                       'stake', rp.stake,
                       'cancelled', rp.cancelled,
                       'returned', rp.returned,
                       'gates', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('gate', s.gate, 'stake', s.stake) ORDER BY s.gate)
                             FROM (SELECT b.gate, sum(b.amount)::bigint AS stake
                                     FROM game.roulette_bet AS b
                                    WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id AND b.cancelled_by IS NULL
                                    GROUP BY b.gate) AS s
                       ), '[]'::jsonb),
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM game.roulette_round_player AS rp
              JOIN identity.player AS p ON p.id = rp.player_id
              JOIN live            AS l ON l.id = rp.round_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'number', h.result, 'steered', h.steered) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.result, r.steered
                  FROM game.roulette_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 150
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.number, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.roulette_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'jackpot', (SELECT j.amount FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id),
        'ask', (
            SELECT to_jsonb(z) FROM (
                SELECT a.gate, a.status, a.reason, a.amount, a.asked_by AS "askedBy"
                  FROM game.jackpot_pop AS a JOIN live AS l ON l.id = a.round_id
                 WHERE a.game_id = p_game_id
                 ORDER BY a.id DESC
                 LIMIT 1
            ) AS z
        )
    );
$$;

REVOKE ALL ON FUNCTION game.roulette_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.roulette_admin_table(smallint) TO backoffice_app;

-- What the board reads beyond V191's grants (game.roulette_round, game.roulette_round_player): the gates, the bets' gate and amount by player (not their request ids or logins), the
-- pending set result.
GRANT SELECT ON game.roulette_round_gate, game.roulette_result_override TO admin_board_reader;
GRANT SELECT (round_id, player_id, gate, amount, cancelled_by) ON game.roulette_bet TO admin_board_reader;
ALTER FUNCTION game.roulette_admin_table(smallint) OWNER TO admin_board_reader;
