-- V956 (stamp 20261228170100): Bầu Cua Bonus (3012) on the family's chỉnh-cầu page — the cells an admin sets, and the cells the board
-- shows (P8; docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §2, §9; the owner's ticket of 2026-12-27).
--   * game.baucua_result_override gains the cells a set may carry: the gates they light, how many dice each names, and what each pays.
--     A payout left out (NULL in the array) is drawn from the version's table at the close, as an unset round's is. Only a version that
--     draws cells reads them (BauCuaRoundStore.Bonus CloseAsync); 2012 never sets them and its rows keep them null.
--   * game.baucua_admin_table (replaced, same signature; V048, V640, V982) and game.baucua_admin_round (replaced, same signature; V982)
--     carry a round's cells — the running round's only once it is closed, as its dice are —, the last sixty rounds' and the pending set's.
-- Live-safe: three nullable columns, two grants, two functions replaced; nothing a bet reads or holds is touched, and no row is rewritten.

-- ---------------------------------------------------------------------------------------------------
-- The cells a set carries. Two of them, on two different gates: what this version's table gives a round (BonusTable.CellsPerRound,
-- Games.BauCua/Bonus/BauCuaBonusGame.cs). A payout element may be null — "draw this one from the table".
-- ---------------------------------------------------------------------------------------------------
ALTER TABLE game.baucua_result_override
    ADD COLUMN bonus_gates   smallint[],
    ADD COLUMN bonus_dice    smallint[],
    ADD COLUMN bonus_payouts integer[];

ALTER TABLE game.baucua_result_override
    ADD CONSTRAINT ck_bcro_cells CHECK (
        (bonus_gates IS NULL AND bonus_dice IS NULL AND bonus_payouts IS NULL)
        OR (
            cardinality(bonus_gates) = 2 AND cardinality(bonus_dice) = 2 AND cardinality(bonus_payouts) = 2
            AND bonus_gates[1] BETWEEN 0 AND 5 AND bonus_gates[2] BETWEEN 0 AND 5 AND bonus_gates[1] <> bonus_gates[2]
            AND bonus_dice[1] BETWEEN 1 AND 3 AND bonus_dice[2] BETWEEN 1 AND 3
            AND bonus_gates[1] IS NOT NULL AND bonus_gates[2] IS NOT NULL
            AND bonus_dice[1] IS NOT NULL AND bonus_dice[2] IS NOT NULL
            AND (bonus_payouts[1] IS NULL OR bonus_payouts[1] BETWEEN 2 AND 1000000)
            AND (bonus_payouts[2] IS NULL OR bonus_payouts[2] BETWEEN 2 AND 1000000)
        )
    );

-- The admin host writes them with the rest of a set (V047 granted the columns one by one).
GRANT INSERT (bonus_gates, bonus_dice, bonus_payouts) ON game.baucua_result_override TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------
-- The board: V982's, with every round's cells beside its dice.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.baucua_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH newest AS (
        SELECT r.*
          FROM game.baucua_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.gn DESC
         LIMIT 1
    ),
    held AS (
        SELECT b.player_id, b.gate, sum(b.amount)::bigint AS amount
          FROM newest AS n
          JOIN game.baucua_bet AS b ON b.round_id = n.id
         GROUP BY b.player_id, b.gate
    ),
    shown AS (
        SELECT v.people, t.gate, t.stake, t.people AS holders
          FROM newest AS n
          JOIN game.virtual_table_shown AS v ON v.game_id = n.game_id AND v.room = '' AND v.round_id = n.id
          LEFT JOIN LATERAL jsonb_to_recordset(v.gates) AS t(gate integer, stake bigint, people integer) ON true
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT n.gn,
                       n.status,
                       n.opens_at   AS "opensAt",
                       n.betting_at AS "bettingAt",
                       n.closes_at  AS "closesAt",
                       n.reveals_at AS "revealsAt",
                       n.settles_at AS "settlesAt",
                       n.ends_at    AS "endsAt",
                       CASE WHEN n.status IN (2, 3) THEN n.die1 END AS die1,
                       CASE WHEN n.status IN (2, 3) THEN n.die2 END AS die2,
                       CASE WHEN n.status IN (2, 3) THEN n.die3 END AS die3,
                       CASE WHEN n.status IN (2, 3) AND n.reel1 IS NOT NULL
                            THEN array_remove(ARRAY[n.reel1, n.reel2, n.reel3, n.reel4], NULL) END AS reels,
                       -- The cells are drawn in the close (V710): shown with the dice, never before them.
                       CASE WHEN n.status IN (2, 3) AND n.bonus_gates IS NOT NULL THEN (
                            SELECT jsonb_agg(jsonb_build_object('gate', c.gate, 'dice', c.dice, 'payout', c.payout) ORDER BY c.at)
                              FROM unnest(n.bonus_gates, n.bonus_dice, n.bonus_payouts) WITH ORDINALITY AS c(gate, dice, payout, at)
                       ) END AS cells,
                       EXISTS (SELECT 1 FROM game.baucua_result_override AS o
                                WHERE o.game_id = p_game_id AND o.applied_round_id = n.id) AS "set",
                       (SELECT coalesce(sum(p.stake), 0) FROM game.baucua_round_player AS p WHERE p.round_id = n.id)::bigint AS stake,
                       (SELECT sum(p.returned) FROM game.baucua_round_player AS p WHERE p.round_id = n.id)::bigint AS returned
                  FROM newest AS n
            ) AS x
        ),
        'gates', (
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', coalesce((SELECT sum(h.amount) FROM held AS h WHERE h.gate = g.gate), 0)::bigint,
                       'players', (SELECT count(*) FROM held AS h WHERE h.gate = g.gate),
                       'virtualStake', coalesce((SELECT s.stake FROM shown AS s WHERE s.gate = g.gate), 0),
                       'virtualPlayers', coalesce((SELECT s.holders FROM shown AS s WHERE s.gate = g.gate), 0))
                   ORDER BY g.gate)
              FROM generate_series(0, 5) AS g(gate)
        ),
        -- The guests in the room, betting or not; null when no host has told this round's.
        'guests', (SELECT max(s.people) FROM shown AS s),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', p.player_id, 'name', i.display_name, 'username', i.username, 'label', coalesce(i.label, i.kind),
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = p.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'stake', p.stake, 'returned', p.returned, 'firstBetAt', p.first_bet_at,
                       'gates', coalesce((SELECT jsonb_agg(jsonb_build_object('gate', h.gate, 'amount', h.amount) ORDER BY h.gate)
                                            FROM held AS h WHERE h.player_id = p.player_id), '[]'::jsonb))
                   ORDER BY p.stake DESC, p.player_id)
              FROM newest AS n
              JOIN game.baucua_round_player AS p ON p.round_id = n.id
              JOIN identity.player AS i ON i.id = p.player_id
        ), '[]'::jsonb),
        'pop', (
            SELECT jsonb_build_object(
                       'gate', k.gate, 'amount', k.amount,
                       'shares', (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id),
                       'real', coalesce((SELECT jsonb_agg(jsonb_build_object('playerId', s.player_id, 'stake', s.stake, 'won', s.won)
                                                          ORDER BY s.won DESC, s.player_id)
                                           FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet), '[]'::jsonb))
              FROM newest AS n
              JOIN game.jackpot_pop AS k ON k.game_id = n.game_id AND k.round_id = n.id AND k.status = 2
        ),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn, 'die1', h.die1, 'die2', h.die2, 'die3', h.die3, 'reels', h.reels, 'cells', h.cells,
                       'set', h.set, 'popped', h.popped,
                       'endedAt', h.settled_at, 'stake', h.stake, 'returned', h.returned, 'players', h.players)
                   ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.die1, r.die2, r.die3, r.settled_at,
                       CASE WHEN r.reel1 IS NOT NULL THEN array_remove(ARRAY[r.reel1, r.reel2, r.reel3, r.reel4], NULL) END AS reels,
                       CASE WHEN r.bonus_gates IS NOT NULL THEN (
                            SELECT jsonb_agg(jsonb_build_object('gate', c.gate, 'dice', c.dice, 'payout', c.payout) ORDER BY c.at)
                              FROM unnest(r.bonus_gates, r.bonus_dice, r.bonus_payouts) WITH ORDINALITY AS c(gate, dice, payout, at)
                       ) END AS cells,
                       EXISTS (SELECT 1 FROM game.baucua_result_override AS o
                                WHERE o.game_id = p_game_id AND o.applied_round_id = r.id) AS set,
                       EXISTS (SELECT 1 FROM game.jackpot_pop AS k
                                WHERE k.game_id = p_game_id AND k.round_id = r.id AND k.status = 2) AS popped,
                       coalesce(m.stake, 0)::bigint AS stake, coalesce(m.returned, 0)::bigint AS returned, m.players
                  FROM (SELECT * FROM game.baucua_round AS b
                         WHERE b.game_id = p_game_id AND b.status = 3
                         ORDER BY b.gn DESC
                         LIMIT 60) AS r
                 CROSS JOIN LATERAL (SELECT sum(p.stake) AS stake, sum(p.returned) AS returned, count(*) AS players
                                       FROM game.baucua_round_player AS p WHERE p.round_id = r.id) AS m
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.die1, o.die2, o.die3, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note,
                       CASE WHEN o.bonus_gates IS NOT NULL THEN (
                            SELECT jsonb_agg(jsonb_build_object('gate', c.gate, 'dice', c.dice, 'payout', c.payout) ORDER BY c.at)
                              FROM unnest(o.bonus_gates, o.bonus_dice, o.bonus_payouts) WITH ORDINALITY AS c(gate, dice, payout, at)
                       ) END AS cells
                  FROM game.baucua_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'jackpot', (
            SELECT jsonb_build_object(
                       'pot', j.amount, 'seed', j.seed, 'cap', j.cap, 'contributionBps', j.contribution_bps,
                       'asks', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'id', a.id, 'gn', a.gn, 'gate', a.gate, 'status', a.status, 'askedBy', a.asked_by,
                                      'askedAt', a.asked_at, 'decidedAt', a.decided_at, 'reason', a.reason, 'amount', a.amount,
                                      'realShares', a.real_shares, 'realPaid', a.real_paid)
                                  ORDER BY a.id DESC)
                             FROM (
                               SELECT k.id, k.gn, k.gate, k.status, k.asked_by, k.asked_at, k.decided_at, k.reason, k.amount,
                                      (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet) AS real_shares,
                                      (SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s
                                        WHERE s.pop_id = k.id AND s.wallet)::bigint AS real_paid
                                 FROM game.jackpot_pop AS k
                                WHERE k.game_id = p_game_id
                                ORDER BY k.id DESC
                                LIMIT 10
                             ) AS a
                       ), '[]'::jsonb))
              FROM game.jackpot_pool AS j
             WHERE j.game_id = p_game_id
        )
    );
$$;

-- ---------------------------------------------------------------------------------------------------
-- One round by its number: V982's, with its cells.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.baucua_admin_round(p_game_id smallint, p_gn bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH one AS (
        SELECT r.*
          FROM game.baucua_round AS r
         WHERE r.game_id = p_game_id AND r.gn = p_gn
    )
    SELECT jsonb_build_object(
        'round', to_jsonb(x),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'playerId', p.player_id, 'name', i.display_name, 'username', i.username, 'label', coalesce(i.label, i.kind),
                       'stake', p.stake, 'returned', p.returned, 'firstBetAt', p.first_bet_at,
                       'gates', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('gate', h.gate, 'amount', h.amount) ORDER BY h.gate)
                             FROM (SELECT b.gate, sum(b.amount)::bigint AS amount
                                     FROM game.baucua_bet AS b
                                    WHERE b.round_id = p.round_id AND b.player_id = p.player_id
                                    GROUP BY b.gate) AS h
                       ), '[]'::jsonb))
                   ORDER BY p.stake DESC, p.player_id)
              FROM one AS n
              JOIN game.baucua_round_player AS p ON p.round_id = n.id
              JOIN identity.player AS i ON i.id = p.player_id
        ), '[]'::jsonb),
        'pop', (
            SELECT jsonb_build_object(
                       'gate', k.gate, 'amount', k.amount, 'askedBy', k.asked_by, 'askedAt', k.asked_at,
                       'shares', (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id),
                       'real', coalesce((SELECT jsonb_agg(jsonb_build_object('playerId', s.player_id, 'stake', s.stake, 'won', s.won)
                                                          ORDER BY s.won DESC, s.player_id)
                                           FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet), '[]'::jsonb))
              FROM one AS n
              JOIN game.jackpot_pop AS k ON k.game_id = n.game_id AND k.round_id = n.id AND k.status = 2
        ),
        'set', (
            SELECT to_jsonb(y) FROM (
                SELECT o.created_by AS "createdBy", o.created_at AS "createdAt"
                  FROM one AS n
                  JOIN game.baucua_result_override AS o ON o.game_id = n.game_id AND o.applied_round_id = n.id
                 ORDER BY o.id DESC
                 LIMIT 1
            ) AS y
        )
    )
      FROM (
        SELECT n.gn, n.status,
               n.opens_at AS "opensAt", n.closes_at AS "closesAt", n.settled_at AS "settledAt", n.voided_at AS "voidedAt",
               CASE WHEN n.status IN (2, 3) THEN n.die1 END AS die1,
               CASE WHEN n.status IN (2, 3) THEN n.die2 END AS die2,
               CASE WHEN n.status IN (2, 3) THEN n.die3 END AS die3,
               CASE WHEN n.status IN (2, 3) AND n.reel1 IS NOT NULL
                    THEN array_remove(ARRAY[n.reel1, n.reel2, n.reel3, n.reel4], NULL) END AS reels,
               CASE WHEN n.status IN (2, 3) AND n.bonus_gates IS NOT NULL THEN (
                    SELECT jsonb_agg(jsonb_build_object('gate', c.gate, 'dice', c.dice, 'payout', c.payout) ORDER BY c.at)
                      FROM unnest(n.bonus_gates, n.bonus_dice, n.bonus_payouts) WITH ORDINALITY AS c(gate, dice, payout, at)
               ) END AS cells
          FROM one AS n
      ) AS x;
$$;
