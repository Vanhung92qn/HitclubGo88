-- Baccarat's ADMIN board read, V152 — the chỉnh cầu page laid out like the game table (owner, 2026-10-29: "làm giao diện
-- kiểu như trang chỉnh bầu cua, tài xỉu, xóc đĩa … mà đẹp hơn"; docs/THIET-KE-BACCARAT.md §4.11). As Rồng Hổ's board
-- (V102), Tài Xỉu's (V040/V042): ONE read-only SECURITY DEFINER window for backoffice_app, which stays pinned off the round
-- and bet tables (BackofficeSchemaTests), owned by admin_board_reader (V140: never the role that migrates). It writes
-- nothing, and exposes no token, password or refresh material.
--
-- What it gives the page, for a version of the family by its game_id (Kim Tài is gid 420):
--   * round: the game's NEWEST round whatever its status — the finish phase of a settled round shows its result until the
--     next round opens, a refunded one shows refunded — with its schedule (the page draws the phases from the database's
--     clock, "now"), its MD5, whether the close steered it, and how many players are in it. 🔴 Its cards only once its bets
--     are closed (status 2 closed, 3 settled): an open round's coup is the one dealt at the opening and may still be steered
--     at the close, and nobody sees a face-down card before the lock (CLAUDE.md rule 17; as V102). A refunded round shows none.
--   * gates: the round's money per gate (game.baccarat_round_gate) and how many players are on each — real money only: the
--     virtual table writes nothing (V150, docs/THIET-KE-BACCARAT.md §4.12).
--   * bettors: the round's real players (kind 1 — the virtual table's names never bet), each with what a Super Admin needs to
--     recognise who is on the table, as Tài Xỉu's board: username, label, balance (main + safe), lifetime net
--     (report.player_lifetime, never a scan of ledger.entry), the latest login's IP; and its stake on each gate, its total, what
--     the settlement gave back (once settled).
--   * history: the newest 200 settled rounds' coups, newest first — the 200 the client's popup draws its roads from (the bead
--     plate's 6 × 15, the big road and the roads derived from it: PopupAnalytic3971.ts over getStatisticBaccarat's 200,
--     BaccaratRest.StatisticRounds), so the page draws them as a player sees them; and the page's statistics.
--   * pending: the set result waiting for the next close.
--
-- Cheap on every refresh (the page polls no faster than every 2 s): the newest round by the (game_id, gn) key, its gates and
-- bets by round_id (ix_baccarat_bet_round), a handful of real bettors with keyed lookups, 200 settled rounds by the same key.
-- Live-safe (LiveMigration): one function, its grants and its owner — nothing a running round holds a lock on.

CREATE FUNCTION game.baccarat_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.ends_at,
               r.player_cards, r.banker_cards, r.md5, r.steered
          FROM game.baccarat_round AS r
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
                       l.md5,
                       l.steered,
                       CASE WHEN l.status IN (2, 3) THEN to_jsonb(l.player_cards) END AS "playerCards",
                       CASE WHEN l.status IN (2, 3) THEN to_jsonb(l.banker_cards) END AS "bankerCards",
                       (SELECT count(*) FROM game.baccarat_round_player AS p WHERE p.round_id = l.id) AS players
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', g.stake,
                       'players', (SELECT count(DISTINCT b.player_id) FROM game.baccarat_bet AS b
                                    WHERE b.round_id = g.round_id AND b.gate = g.gate))
                   ORDER BY g.gate)
              FROM game.baccarat_round_gate AS g JOIN live AS l ON l.id = g.round_id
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
                                     FROM game.baccarat_bet AS b
                                    WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id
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
              FROM game.baccarat_round_player AS rp
              JOIN identity.player AS p ON p.id = rp.player_id
              JOIN live            AS l ON l.id = rp.round_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn,
                       'playerCards', to_jsonb(h.player_cards),
                       'bankerCards', to_jsonb(h.banker_cards),
                       'steered', h.steered)
                   ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.player_cards, r.banker_cards, r.steered
                  FROM game.baccarat_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 200
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.winner, o.player_pair AS "playerPair", o.banker_pair AS "bankerPair",
                       o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.baccarat_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        )
    );
$$;

REVOKE ALL ON FUNCTION game.baccarat_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.baccarat_admin_table(smallint) TO backoffice_app;

-- What the board reads beyond V151's grants (game.baccarat_round, game.baccarat_round_player): the gates, the bets' gate and
-- amount by player (not their request ids or logins), the pending set result.
GRANT SELECT ON game.baccarat_round_gate, game.baccarat_result_override TO admin_board_reader;
GRANT SELECT (round_id, player_id, gate, amount) ON game.baccarat_bet TO admin_board_reader;
ALTER FUNCTION game.baccarat_admin_table(smallint) OWNER TO admin_board_reader;
