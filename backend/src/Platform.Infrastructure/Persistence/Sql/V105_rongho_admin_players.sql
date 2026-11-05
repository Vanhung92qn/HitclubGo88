-- Rong Ho (gid 507): the admin board shows who plays (the owner, 2026-11-05: "hien thi ro rang user nao, ten user, so du, lo
-- lai"), as Tai Xiu's and Baccarat's (V152) boards do. game.rongho_admin_table, replaced (its owner, admin_board_reader, and
-- its grant stay):
--   * bettors: the round's real players (kind 1 - the virtual table's names never bet), each with what a Super Admin needs to
--     recognise who is on the table: username, display name, label, balance (main + safe), lifetime net
--     (report.player_lifetime, never a scan of ledger.entry), the latest login's IP; its stake on each gate and its total;
--     once the round is settled what it returned (stake included), and its share of a pop (version 2, V270: paid to wallets).
--   * the round shown is the newest of the game's - the settled one too, until the next opens - so each player's result is
--     there to read; its cards and gems once closed (status 2 or 3), never while it takes bets.
--   * a pop says how many of its shares, and how much of it, went to wallets.
-- Read-only; a definer function replaced and three column grants: no lock a running round holds. Numbered V105 (V100-V104 are
-- the game's).

CREATE OR REPLACE FUNCTION game.rongho_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.dragon_card, r.tiger_card,
               r.gem1, r.gem2, r.gem3, r.gem4, r.gem5
          FROM game.rongho_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (1, 2, 3, 5)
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
                       CASE WHEN l.status IN (2, 3) THEN l.dragon_card END AS "dragonCard",
                       CASE WHEN l.status IN (2, 3) THEN l.tiger_card END AS "tigerCard",
                       CASE WHEN l.status IN (2, 3) THEN jsonb_build_array(l.gem1, l.gem2, l.gem3, l.gem4, l.gem5) END AS gems,
                       (SELECT count(*) FROM game.rongho_round_player AS p WHERE p.round_id = l.id) AS players
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', g.stake,
                       'players', (SELECT count(DISTINCT b.player_id) FROM game.rongho_bet AS b WHERE b.round_id = g.round_id AND b.gate = g.gate))
                   ORDER BY g.gate)
              FROM game.rongho_round_gate AS g JOIN live AS l ON l.id = g.round_id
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
                                     FROM game.rongho_bet AS b
                                    WHERE b.round_id = rp.round_id AND b.player_id = rp.player_id
                                    GROUP BY b.gate) AS s
                       ), '[]'::jsonb),
                       'jackpot', (SELECT s.won
                                     FROM game.jackpot_share AS s JOIN game.jackpot_pop AS j ON j.id = s.pop_id
                                    WHERE j.game_id = p_game_id AND j.round_id = rp.round_id AND j.status = 2
                                      AND s.player_id = rp.player_id AND s.wallet),
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM game.rongho_round_player AS rp
              JOIN identity.player AS p ON p.id = rp.player_id
              JOIN live            AS l ON l.id = rp.round_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn, 'dragonCard', h.dragon_card, 'tigerCard', h.tiger_card,
                       'gems', jsonb_build_array(h.gem1, h.gem2, h.gem3, h.gem4, h.gem5), 'popped', h.popped)
                   ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.dragon_card, r.tiger_card, r.gem1, r.gem2, r.gem3, r.gem4, r.gem5,
                       EXISTS (SELECT 1 FROM game.jackpot_pop AS j WHERE j.game_id = p_game_id AND j.round_id = r.id AND j.status = 2) AS popped
                  FROM game.rongho_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 60
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.coup_kind AS "coupKind", o.dragon_card AS "dragonCard", o.tiger_card AS "tigerCard",
                       o.created_by AS "createdBy", o.created_at AS "createdAt", o.note,
                       (SELECT r.gn FROM game.rongho_round AS r WHERE r.id = o.round_id) AS gn
                  FROM game.rongho_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'lever', (
            SELECT jsonb_build_object(
                'result', (
                    SELECT to_jsonb(y) FROM (
                        SELECT o.status, o.coup_kind AS "coupKind", o.dragon_card AS "dragonCard", o.tiger_card AS "tigerCard",
                               o.created_by AS "createdBy", o.created_at AS "createdAt", o.reason
                          FROM game.rongho_result_override AS o
                         WHERE o.game_id = p_game_id AND o.round_id = l.id
                         ORDER BY o.id DESC
                         LIMIT 1
                    ) AS y
                ),
                'pop', (
                    SELECT to_jsonb(z) FROM (
                        SELECT j.status, j.gate, j.asked_by AS "askedBy", j.asked_at AS "askedAt", j.reason, j.amount,
                               (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = j.id) AS shares,
                               (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = j.id AND s.wallet) AS "walletShares",
                               (SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s WHERE s.pop_id = j.id AND s.wallet)::bigint AS "walletWon"
                          FROM game.jackpot_pop AS j
                         WHERE j.game_id = p_game_id AND j.round_id = l.id
                         ORDER BY j.id DESC
                         LIMIT 1
                    ) AS z
                ))
              FROM live AS l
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

-- What the board reads beyond V104's grants: a bet's amount, a share's player, its amount and whether a wallet took it.
GRANT SELECT (amount) ON game.rongho_bet TO admin_board_reader;
GRANT SELECT (player_id, won, wallet) ON game.jackpot_share TO admin_board_reader;
