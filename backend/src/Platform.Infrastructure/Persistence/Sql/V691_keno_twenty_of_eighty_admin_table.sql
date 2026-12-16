-- Keno 2415's ADMIN board read, V691 (step K7) — the chỉnh cầu page of the gen-B portals' Keno, as Keno 415's (V242): ONE read-only SECURITY
-- DEFINER window for backoffice_app, which stays pinned off the round and bet tables (BackofficeSchemaTests), owned by admin_board_reader (V140:
-- never the role that migrates). It writes nothing, and exposes no token, password or refresh material. Nothing of Keno 415's is read or granted.
--
-- What it gives the page, for the game (2415) and its one table so far (1, Quick Keno 1):
--   * round: the table's NEWEST round whatever its status, with its schedule (the page draws the phases from the database's clock, "now"),
--     whether a lever chose its balls, and how many players hold money in it. 🔴 Its balls only once its bets are closed (status 2 closed,
--     3 settled): they do not exist before, and a refunded round has none.
--   * gates: the round's money per gate and rate (every bet of a gate at the paytable's rate it was taken at), and how many players hold it —
--     so that what twenty balls would leave the house is worked out by the version's own rules (KenoTwentyOfEightyResultAdmin:
--     TwentyOfEightyRules.Settle), never by a second copy of them in SQL or in the page.
--   * bettors: the round's real players (kind 1), as Keno 415's board: username, label, balance (main + safe), lifetime net
--     (report.player_lifetime), the latest login's IP; its stake on each gate, its whole stake, what the settlement gave back (once settled).
--   * history: the table's newest 100 settled rounds' balls in the order they fell, newest first.
--   * pending: the set result waiting for the table's next close (a close never cancels one: there is no jackpot it could hit).
--
-- Cheap on every refresh (the page polls no faster than every 2 s): the newest round by the (game_id, table_id, counter) key, its bets and
-- positions by round_id, a handful of real bettors with keyed lookups, 100 settled rounds by the settled index. Live-safe (LiveMigration): one
-- function, its grants and its owner — nothing a running round holds a lock on.

CREATE FUNCTION game.keno_twenty_of_eighty_admin_table(p_game_id smallint, p_table_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.counter, r.status, r.opens_at, r.closes_at, r.settles_at, r.ends_at, r.balls, r.steered
          FROM game.keno_twenty_of_eighty_round AS r
         WHERE r.game_id = p_game_id AND r.table_id = p_table_id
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
                       l.steered,
                       CASE WHEN l.status IN (2, 3) THEN to_jsonb(l.balls) END AS balls,
                       (SELECT count(*) FROM game.keno_twenty_of_eighty_round_player AS p WHERE p.round_id = l.id) AS players
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.bet_type, 'rate', g.rate, 'stake', g.stake, 'players', g.players)
                   ORDER BY g.bet_type, g.rate)
              FROM (SELECT b.bet_type, b.rate, sum(b.amount)::bigint AS stake, count(DISTINCT b.player_id) AS players
                      FROM game.keno_twenty_of_eighty_bet AS b
                      JOIN live AS l ON l.id = b.round_id
                     GROUP BY b.bet_type, b.rate) AS g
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
                           SELECT jsonb_agg(jsonb_build_object('gate', s.bet_type, 'stake', s.stake) ORDER BY s.bet_type)
                             FROM (SELECT b.bet_type, sum(b.amount)::bigint AS stake
                                     FROM game.keno_twenty_of_eighty_bet AS b
                                    WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id
                                    GROUP BY b.bet_type) AS s
                       ), '[]'::jsonb),
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM game.keno_twenty_of_eighty_round_player AS rp
              JOIN identity.player AS p ON p.id = rp.player_id
              JOIN live            AS l ON l.id = rp.round_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('counter', h.counter, 'balls', to_jsonb(h.balls), 'steered', h.steered) ORDER BY h.settled_at DESC, h.counter DESC)
              FROM (
                SELECT r.counter, r.balls, r.steered, r.settled_at
                  FROM game.keno_twenty_of_eighty_round AS r
                 WHERE r.game_id = p_game_id AND r.table_id = p_table_id AND r.status = 3
                 ORDER BY r.settled_at DESC
                 LIMIT 100
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT to_jsonb(o.balls) AS balls, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.keno_twenty_of_eighty_result_override AS o
                 WHERE o.game_id = p_game_id AND o.table_id = p_table_id AND o.status = 1
            ) AS y
        )
    );
$$;

REVOKE ALL ON FUNCTION game.keno_twenty_of_eighty_admin_table(smallint, smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.keno_twenty_of_eighty_admin_table(smallint, smallint) TO backoffice_app;

-- What the board reads of Keno 2415: its rounds and positions, the bets' gate, rate and amount by player (not their request ids or logins), the
-- set results. The players, accounts, logins and lifetime report are admin_board_reader's since V140/V192.
GRANT SELECT ON game.keno_twenty_of_eighty_round, game.keno_twenty_of_eighty_round_player, game.keno_twenty_of_eighty_result_override
    TO admin_board_reader;
GRANT SELECT (round_id, player_id, bet_type, amount, rate) ON game.keno_twenty_of_eighty_bet TO admin_board_reader;
ALTER FUNCTION game.keno_twenty_of_eighty_admin_table(smallint, smallint) OWNER TO admin_board_reader;
