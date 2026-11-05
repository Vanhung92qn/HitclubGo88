-- Keno's (gid 415) jackpots JP6 and JP8, model A version 2 (docs/THIET-KE-HU.md; docs/THIET-KE-KENO.md section 4.15, the owner's choice I-1 of
-- 2026-11-06), LAB ONLY. Two pools in the shared core (V031), one a tier, each under its own id: 10 x the game + the tier - 4156 for JP6 (a ticket of
-- six numbers, all six drawn), 4158 for JP8 (eight, all eight). 🔴 A pool id is NOT a game id: the game's switch (Jackpot:Games:415:Enabled), its
-- rounds, its admin page and the worker's jackpot-pop name the game 415 and a tier; what the core keys by game_id - the pool, its asks and pops, their
-- shares - is the tier's pool.
--
--   * The pools: seeds 50,000,000 and 500,000,000 (the rules image shows ~52.6 M and ~500 M), 100 basis points of the round's tickets OF THE TIER (the
--     players' and those the virtual table shows), no cap. Inserted here only: the runtime role moves an amount, never makes a pool (V031).
--   * The admin's ask, game.admin_ask_keno_jackpot(game, tier, by, note): SECURITY DEFINER, owned by jackpot_asker (V140), EXECUTE for backoffice_app,
--     answering in jsonb as Roulette's (V193): {"id", "gn"}, or {"refused": "gate" | "no_pool" | "closed" | "forced" | "standing", "gn"?}. One ask a
--     round over BOTH tiers - an ask of either tier that stands refuses the other ('standing') -, none while a set result waits ('forced'). No wallet
--     refuses it: version 2, the real players share a pop.
--   * The guard of a pop (GAM02), a BEFORE trigger with no side effect (CLAUDE.md section 3.3): a pop of 4156 or 4158 is on its tier's gate (6 or 8);
--     its results are the popping ticket's numbers - as many as the tier, different balls of 1..40 - all among its round's ten balls (the close writes
--     the balls before it decides the ask, in the same transaction).
--   * What the history shows that the core does not keep: the round's ten balls (game.keno_jackpot_round) and each winner's ticket
--     (game.keno_jackpot_ticket): the client's jackpot history requires both (PopupHistoryJP3995.ts: extDt.result, pl[].extDt.betNumbers). No foreign
--     key to a round: rounds leave with the compaction (P7b), a jackpot's history stays, as the core's (V031).
--   * The admin board (V242's game.keno_admin_table, replaced): the two pools and the newest asks of both.
--
-- Live-safe: two rows, two small tables, two functions and a trigger on game.jackpot_pop (a few rows), one function replaced, grants; no lock a
-- running round holds.

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES
    (4156, 50000000, 50000000, 100, NULL, now()),
    (4158, 500000000, 500000000, 100, NULL, now());

-- ---------------------------------------------------------------------------------------------------
-- What a pop's history shows beside the core's rows.
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.keno_jackpot_round (
    pop_id  bigint     PRIMARY KEY REFERENCES game.jackpot_pop (id),
    -- The round's ten balls, in the order they fell.
    balls   smallint[] NOT NULL,
    CONSTRAINT ck_keno_jackpot_round_balls CHECK (cardinality(balls) = 10)
);

CREATE TABLE game.keno_jackpot_ticket (
    pop_id     bigint     NOT NULL,
    player_id  bigint     NOT NULL,
    -- The numbers of the ticket the share was won with, rising: of several, the first bought (a player's lowest index; a name of the virtual
    -- table's, the first it was shown buying).
    numbers    smallint[] NOT NULL,
    PRIMARY KEY (pop_id, player_id),
    CONSTRAINT fk_keno_jackpot_ticket_share FOREIGN KEY (pop_id, player_id) REFERENCES game.jackpot_share (pop_id, player_id),
    CONSTRAINT ck_keno_jackpot_ticket_numbers CHECK (cardinality(numbers) IN (6, 8))
);

-- The game hosts write both in the close that pops, and read them for the history; nothing updates or deletes them.
GRANT SELECT, INSERT ON game.keno_jackpot_round, game.keno_jackpot_ticket TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- The guard of a pop (GAM02). It reads as the role that pops (platform_app reads the rounds already, V240).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.keno_jackpot_assert_pop() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.gate <> NEW.game_id % 10
       OR NEW.results IS NULL
       OR cardinality(NEW.results) <> NEW.gate
       OR (SELECT count(DISTINCT n) FILTER (WHERE n BETWEEN 1 AND 40) FROM unnest(NEW.results) AS n) <> NEW.gate
       OR NOT EXISTS (SELECT 1
                        FROM game.keno_round AS r
                       WHERE r.id = NEW.round_id AND r.game_id = NEW.game_id / 10 AND r.balls IS NOT NULL AND NEW.results <@ r.balls) THEN
        RAISE EXCEPTION 'keno jackpot pop % pops only a ticket of its tier, every number of it among its round''s balls', NEW.id
            USING ERRCODE = 'GAM02';
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_keno_jackpot_assert_pop
    BEFORE INSERT OR UPDATE OF status ON game.jackpot_pop
    FOR EACH ROW
    WHEN (NEW.game_id IN (4156, 4158) AND NEW.status = 2)
    EXECUTE FUNCTION game.keno_jackpot_assert_pop();

-- ---------------------------------------------------------------------------------------------------
-- The admin's ask.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_ask_keno_jackpot(p_game_id smallint, p_tier smallint, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_pool  integer;
    v_round bigint;
    v_gn    bigint;
    v_id    bigint;
BEGIN
    IF p_tier NOT IN (6, 8) THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    v_pool := p_game_id::integer * 10 + p_tier;
    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = v_pool) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.keno_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF EXISTS (SELECT 1 FROM game.keno_result_override AS o WHERE o.game_id = p_game_id AND o.status = 1) THEN
        RETURN jsonb_build_object('refused', 'forced', 'gn', v_gn);
    END IF;

    -- One pop a round: an ask of the other tier that stands takes the round.
    IF EXISTS (SELECT 1 FROM game.jackpot_pop AS k
                WHERE k.game_id = p_game_id::integer * 10 + (14 - p_tier) AND k.round_id = v_round AND k.status IN (1, 2)) THEN
        RETURN jsonb_build_object('refused', 'standing', 'gn', v_gn);
    END IF;

    INSERT INTO game.jackpot_pop AS p (game_id, round_id, gn, gate, asked_at, asked_by, note, status)
    VALUES (v_pool, v_round, v_gn, p_tier, clock_timestamp(), p_by, p_note, 1)
    ON CONFLICT (game_id, round_id) WHERE status IN (1, 2) DO NOTHING
    RETURNING p.id INTO v_id;
    IF v_id IS NULL THEN
        RETURN jsonb_build_object('refused', 'standing', 'gn', v_gn);
    END IF;

    RETURN jsonb_build_object('id', v_id, 'gn', v_gn);
END
$$;

REVOKE ALL ON FUNCTION game.admin_ask_keno_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_keno_jackpot(smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (id, gn, game_id, status, closes_at) ON game.keno_round TO jackpot_asker;
GRANT SELECT (game_id, status) ON game.keno_result_override TO jackpot_asker;
ALTER FUNCTION game.admin_ask_keno_jackpot(smallint, smallint, text, text) OWNER TO jackpot_asker;

-- ---------------------------------------------------------------------------------------------------
-- The admin board: V242's, and the jackpots - each pool as it stands (its tier, amount, seed, rate) and the newest ten asks of both, with what came of
-- them and how much of a pop the real players got. admin_board_reader reads the pools, asks and shares already (V203). CREATE OR REPLACE keeps the
-- owner (admin_board_reader) and the grants.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.keno_admin_table(p_game_id smallint)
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
        ),
        'jackpot', jsonb_build_object(
            'pools', coalesce((
                SELECT jsonb_agg(jsonb_build_object('tier', j.game_id - p_game_id * 10, 'amount', j.amount, 'seed', j.seed, 'rate', j.contribution_bps)
                       ORDER BY j.game_id)
                  FROM game.jackpot_pool AS j
                 WHERE j.game_id IN (p_game_id * 10 + 6, p_game_id * 10 + 8)
            ), '[]'::jsonb),
            'asks', coalesce((
                SELECT jsonb_agg(to_jsonb(a) ORDER BY a.id DESC)
                  FROM (
                    SELECT k.id,
                           k.gate       AS tier,
                           k.gn,
                           k.status,
                           k.asked_by   AS "askedBy",
                           k.asked_at   AS "askedAt",
                           k.decided_at AS "decidedAt",
                           k.reason,
                           k.amount,
                           k.note,
                           (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id) AS shares,
                           (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet) AS "realShares",
                           coalesce((SELECT sum(s.won) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet), 0)::bigint AS "realWon"
                      FROM game.jackpot_pop AS k
                     WHERE k.game_id IN (p_game_id * 10 + 6, p_game_id * 10 + 8)
                     ORDER BY k.id DESC
                     LIMIT 10
                  ) AS a
            ), '[]'::jsonb)
        )
    );
$$;
