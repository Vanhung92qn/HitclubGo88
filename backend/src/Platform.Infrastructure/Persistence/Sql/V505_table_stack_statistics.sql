-- Data lifecycle, step 12 part (a) (docs/THIET-KE-P7B-BAN-BAI.md; the owner, 2026-11-25): the card tables' TABLE-STACK
-- rounds (money model 2: Liêng, Poker, Xì Tố) count in report.player_day as the hold model's do — the bots' P&L, the VIP
-- side and the admin's lifetime nets read them there. The statistics come first: part (b) compacts a closed table only
-- once every day its rounds ended on counts them.
--
-- Structure only. No statistics are written here, and no function the running WORKER calls changes its answer: the
-- worker of the release before this one runs until the deploy recreates it, on THIS schema — it rolls up a day as it
-- always did (report.roll_up_day, without the table stack's rounds) and its reconciliation reads what it always read.
-- report.player_lifetime does change at once, by design: the admin's boards (their lifetime net) count the table stack.
--   * report.stack_round_positions, report.stack_round_contributions: the table stack's rounds, shaped as
--     report.round_positions and report.round_contributions shape a game's (reference kind 9). Apart from them on
--     purpose: what N3 holds a hold-model round to is a main account debited its hold and credited its return; a
--     table-stack round moves the table stacks, and only its sittings' buy-ins and cash-outs move a main account.
--   * report.rollup_supplement: one row a rolled-up day once its table-stack rounds are in report.player_day, with the
--     rows that added (0 for a day without any).
--   * report.supplement_day: adds them, once a day. The worker calls it in the very transaction of each day it rolls up,
--     and — oldest first, one day a transaction — for every rolled-up day without its row, when it starts and at each
--     compaction run: a day the release before rolled up included (StatisticsSupplement).
--   * report.uncounted_stack_positions: the table stack's rounds report.player_day does not count — from the horizon on,
--     and those of a rolled-up day without its supplement. report.player_lifetime adds them: the lifetime net of the
--     admin's boards counts the table stack's games now, exact whatever the supplement's state.
--
-- Live: a table created empty, functions created, one replaced (player_lifetime: an INVOKER read), grants.

CREATE TABLE report.rollup_supplement (
    business_day     date        PRIMARY KEY REFERENCES report.rollup_day (business_day),
    -- Rows of report.player_day it added: the table stack's, one a player and game of the day.
    positions        integer     NOT NULL,
    supplemented_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    supplemented_by  text        NOT NULL,
    CONSTRAINT ck_rollup_supplement_positions CHECK (positions >= 0),
    CONSTRAINT ck_rollup_supplement_by CHECK (length(btrim(supplemented_by)) BETWEEN 1 AND 100)
);

-- A player's position in every ended table-stack round in [p_from, p_until) — of the players in p_players when it is
-- given. Settled 2: the seat's net, after the rake it bore, moved between the table stacks. Voided 3: nothing moved —
-- its chips never left the stack. Staked is the seat's chips at the deal, the most it may lose (the hold model's hold
-- is the same: the most a seat may lose); the wager is table_stake, the table's stake of a settled round.
CREATE FUNCTION report.stack_round_positions(p_from timestamptz, p_until timestamptz, p_players bigint[] DEFAULT NULL)
    RETURNS TABLE (player_id bigint, game_id smallint, reference_kind smallint, round_id bigint, ended_at timestamptz,
                   rounds integer, voided_rounds integer, staked bigint, voided bigint, refunded bigint,
                   won bigint, lost bigint, rake bigint, table_stake bigint)
    LANGUAGE sql
    STABLE
AS $$
    SELECT s.player_id, r.game_id, 9::smallint, r.id, r.ended_at,
           (r.status = 2)::integer, (r.status = 3)::integer,
           s.hold,
           CASE WHEN r.status = 3 THEN s.hold ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           CASE WHEN r.status = 2 THEN s.rake ELSE 0 END,
           CASE WHEN r.status = 2 THEN r.stake ELSE 0 END
      FROM game.card_round AS r
      JOIN game.card_round_seat AS s ON s.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 2 THEN s.net ELSE 0 END AS net) AS n
     WHERE r.status IN (2, 3) AND r.money_model = 2
       AND r.ended_at >= p_from AND r.ended_at < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
$$;

-- Every player x game's sums over the table-stack rounds that ended in [p_from, p_until): report.round_contributions'
-- columns, in its order.
CREATE FUNCTION report.stack_round_contributions(p_from timestamptz, p_until timestamptz)
    RETURNS TABLE (player_id bigint, game_id smallint, rounds bigint, voided_rounds bigint, staked bigint, voided bigint,
                   refunded bigint, won bigint, lost bigint, rake bigint, table_stake bigint)
    LANGUAGE sql
    STABLE
AS $$
    SELECT x.player_id, x.game_id,
           sum(x.rounds)::bigint, sum(x.voided_rounds)::bigint, sum(x.staked)::bigint, sum(x.voided)::bigint,
           sum(x.refunded)::bigint, sum(x.won)::bigint, sum(x.lost)::bigint, sum(x.rake)::bigint, sum(x.table_stake)::bigint
      FROM report.stack_round_positions(p_from, p_until) AS x
     GROUP BY x.player_id, x.game_id
$$;

-- The table-stack positions report.player_day does not count: those that ended from the horizon on, as every game's,
-- and those of a rolled-up day without its supplement (rolled up by a release before this one, not supplemented yet).
-- The second part is read only while such a day exists — normally never: its uncorrelated EXISTS is one test before
-- anything (an InitPlan gating the branch), not a pass over a player's rounds on each of report.player_lifetime's calls.
CREATE FUNCTION report.uncounted_stack_positions(p_players bigint[] DEFAULT NULL)
    RETURNS TABLE (player_id bigint, game_id smallint, reference_kind smallint, round_id bigint, ended_at timestamptz,
                   rounds integer, voided_rounds integer, staked bigint, voided bigint, refunded bigint,
                   won bigint, lost bigint, rake bigint, table_stake bigint)
    LANGUAGE sql
    STABLE
AS $$
    SELECT p.*
      FROM report.horizon() AS h
     CROSS JOIN LATERAL report.stack_round_positions(coalesce(h.rolled_up_until, '-infinity'::timestamptz), 'infinity'::timestamptz, p_players) AS p
    UNION ALL
    SELECT p.*
      FROM report.horizon() AS h
     CROSS JOIN LATERAL report.stack_round_positions('-infinity'::timestamptz, coalesce(h.rolled_up_until, '-infinity'::timestamptz), p_players) AS p
     WHERE EXISTS (SELECT 1 FROM report.rollup_day AS u
                    WHERE NOT EXISTS (SELECT 1 FROM report.rollup_supplement AS s WHERE s.business_day = u.business_day))
       AND EXISTS (SELECT 1 FROM report.rollup_day AS d
                    WHERE d.day_from <= p.ended_at AND d.day_until > p.ended_at
                      AND NOT EXISTS (SELECT 1 FROM report.rollup_supplement AS s WHERE s.business_day = d.business_day))
$$;

-- V016's, with the table stack's rounds report.player_day does not count yet.
CREATE OR REPLACE FUNCTION report.player_lifetime(p_player bigint)
    RETURNS TABLE (game_id smallint, rounds bigint, voided_rounds bigint, staked bigint, voided bigint, refunded bigint,
                   won bigint, lost bigint, rake bigint, table_stake bigint)
    LANGUAGE sql
    STABLE
AS $$
    WITH h AS (SELECT coalesce(x.rolled_up_until, '-infinity'::timestamptz) AS until FROM report.horizon() AS x),
    parts AS (
        SELECT d.game_id, d.rounds, d.voided_rounds, d.staked, d.voided, d.refunded, d.won, d.lost, d.rake, d.table_stake
          FROM report.player_day AS d
         WHERE d.player_id = p_player
        UNION ALL
        SELECT p.game_id, p.rounds, p.voided_rounds, p.staked, p.voided, p.refunded, p.won, p.lost, p.rake, p.table_stake
          FROM h CROSS JOIN LATERAL report.round_positions(h.until, 'infinity'::timestamptz, ARRAY[p_player]) AS p
        UNION ALL
        SELECT p.game_id, p.rounds, p.voided_rounds, p.staked, p.voided, p.refunded, p.won, p.lost, p.rake, p.table_stake
          FROM report.uncounted_stack_positions(ARRAY[p_player]) AS p
    )
    SELECT parts.game_id,
           sum(parts.rounds)::bigint, sum(parts.voided_rounds)::bigint, sum(parts.staked)::bigint, sum(parts.voided)::bigint,
           sum(parts.refunded)::bigint, sum(parts.won)::bigint, sum(parts.lost)::bigint, sum(parts.rake)::bigint,
           sum(parts.table_stake)::bigint
      FROM parts
     GROUP BY parts.game_id
     ORDER BY parts.game_id
$$;

-- Adds rolled-up business day p_day's table-stack rounds to report.player_day, with the day's row in
-- report.rollup_supplement, in one transaction (the caller's: the worker rolls up a day and supplements it in one).
-- Once a day: asked again for a day that has its row, it returns NULL and writes nothing. Returns the rows written.
-- A row already there for a player and game the table stack's rounds count stops it (the primary key): a game whose
-- rounds changed money model — V050 deals each under its game's, and a game's never changes.
CREATE FUNCTION report.supplement_day(p_day date, p_by text)
    RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    rolled  report.rollup_day;
    written integer;
BEGIN
    IF p_day IS NULL OR p_by IS NULL OR length(btrim(p_by)) NOT BETWEEN 1 AND 100 THEN
        RAISE EXCEPTION 'supplement of day %: a day and who asks are required', p_day USING ERRCODE = 'LDG07';
    END IF;

    -- One supplement of a day at a time ("SUPP", the day): a second waits for the first's commit, then finds its row.
    PERFORM pg_advisory_xact_lock(1398100048, p_day - DATE '2000-01-01');

    IF EXISTS (SELECT 1 FROM report.rollup_supplement AS s WHERE s.business_day = p_day) THEN
        RETURN NULL;
    END IF;

    SELECT * INTO rolled FROM report.rollup_day AS d WHERE d.business_day = p_day;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'supplement of day %: it is not rolled up', p_day USING ERRCODE = 'LDG07';
    END IF;

    -- The first day rolled up: a table-stack round that ended before it would never be counted.
    IF NOT EXISTS (SELECT 1 FROM report.rollup_day AS d WHERE d.business_day < p_day)
       AND EXISTS (SELECT 1 FROM report.stack_round_positions('-infinity'::timestamptz, rolled.day_from) AS x) THEN
        RAISE EXCEPTION 'supplement of day %: table-stack rounds ended before it, the first day rolled up', p_day
            USING ERRCODE = 'LDG07';
    END IF;

    INSERT INTO report.player_day (player_id, game_id, business_day, rounds, voided_rounds, staked, voided, refunded, won, lost,
                                   rake, table_stake)
    SELECT c.player_id, c.game_id, p_day, c.rounds, c.voided_rounds, c.staked, c.voided, c.refunded, c.won, c.lost, c.rake,
           c.table_stake
      FROM report.stack_round_contributions(rolled.day_from, rolled.day_until) AS c;
    GET DIAGNOSTICS written = ROW_COUNT;

    INSERT INTO report.rollup_supplement (business_day, positions, supplemented_by)
    VALUES (p_day, written, btrim(p_by));

    RETURN written;
END
$$;

-- The writer belongs to ledger_compactor (V016's rule): the runtime role only EXECUTEs it.
GRANT SELECT, INSERT ON report.rollup_supplement TO ledger_compactor;
ALTER FUNCTION report.supplement_day(date, text) OWNER TO ledger_compactor;
REVOKE ALL ON FUNCTION report.supplement_day(date, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION report.supplement_day(date, text) TO platform_app;

-- The worker's reconciliation and the bots' report read it; so does report.player_lifetime as admin_board_reader (V140).
GRANT SELECT ON report.rollup_supplement TO platform_app, admin_board_reader;
