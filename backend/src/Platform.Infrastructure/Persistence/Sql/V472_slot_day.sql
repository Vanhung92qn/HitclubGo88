-- V472 (stamp 20261122002000): the slot games' daily summary, kept for good (docs/THIET-KE-ADMIN-SLOT.md §6; owner 2026-11-21, S4). A spin or a
-- session leaves the database 30 days after it ended, with its transactions (P7b: V171, V281), and report.player_day keeps only a
-- player's net; this keeps a day's bets, pays, pops and features by game, level, people or bots and where the outcome came from. A report,
-- not a book: no money moves, nothing reads it to decide anything; the reconciliation holds it to the raw rows while they last
-- (SlotDayMatchesItsRawRows).
--
--   * report.slot_day: one row a business day × game × level (a spin's stake, a session's bet level) × extra level (a session's; 0 for a
--     spin) × people or bots × where the outcome came from (1 drawn, 2 an order, 3 the auto-lose).
--   * report.slot_day_game: one row a business day × game × people or bots: what no row of slot_day adds up to — the players of the whole
--     day (a player who played two levels is one) — and X2, which belongs to no spin's row once a gamble ends on another day than its spin.
--   * report.slot_day_build: one row a built day, its bounds as the business calendar gave them (CLAUDE.md rule 14: SQL never converts a
--     time zone) and when it was built.
--   * report.slot_day_rows(p_day, p_from, p_until), report.slot_day_game_rows(...): a day's rows from the raw rows — the builder's, and the
--     admin statistics' for a day not built yet (V473). The reconciliation counts the raw rows with its own SQL.
--   * report.build_slot_day(p_day, p_from, p_until, p_by): a day built again, whole, in one transaction (its rows deleted and written
--     again: idempotent); refused for a day not over (+15 minutes, the roll-up's grace); a day the compaction reached (its start before
--     ledger.compaction_run's compacted_until) is never written again — NULL says so. The worker builds the days that ended (SlotDayBuilder).
-- What a day holds: a spin on the day it was spun (its bet nothing when it was free; its pay its lines, bonus round and pop); a session on
-- the business day of its paid spin (its bet; its pay everything it paid, pops and boosts in, as far as it went — an open session's grows,
-- so its day is built again while sessions of it move); a gamble on the day it ended.
--
-- Owned by ledger_compactor (NOLOGIN, V016), as the roll-up of report.player_day: the runtime role only EXECUTEs the builder, it never
-- writes a row itself. admin_board_reader reads the three tables (V473). Live-safe: new tables, functions and grants.

CREATE TABLE report.slot_day (
    business_day  date        NOT NULL,
    game_id       smallint    NOT NULL,
    -- A spin's stake (game.slot_spin.stake); a session's bet level (game.cc30_slot_session.bet_level).
    level         bigint      NOT NULL,
    -- A session's extra level; 0 for a spin.
    extra_level   smallint    NOT NULL,
    bot           boolean     NOT NULL,
    -- Where the outcome came from (Games.Slots.OutcomeSource): 1 drawn, 2 an order, 3 the auto-lose.
    source        smallint    NOT NULL,
    -- Spins, or sessions; the distinct players of the row.
    plays         integer     NOT NULL,
    players       integer     NOT NULL,
    -- What the players put in, and what they were paid: pops and boosts in.
    bet           bigint      NOT NULL,
    paid          bigint      NOT NULL,
    -- What the plays fed the pools, what the house added to bring them to their seeds; the pops and what they paid (boosts in).
    contribution  bigint      NOT NULL,
    top_up        bigint      NOT NULL,
    pops          integer     NOT NULL,
    popped        bigint      NOT NULL,
    -- A spin game's: free spins played, free spins awarded, bonus rounds and what they paid. A cc30 game's: steps of each command
    -- (fo, fg, mg, rg) and the sessions with at least one of it (the page names them by version: a cascade's fg is a tumble).
    free_played   integer     NOT NULL,
    free_won      integer     NOT NULL,
    bonus_rounds  integer     NOT NULL,
    bonus_won     bigint      NOT NULL,
    option_steps  integer     NOT NULL,
    free_steps    integer     NOT NULL,
    pick_steps    integer     NOT NULL,
    respin_steps  integer     NOT NULL,
    with_option   integer     NOT NULL,
    with_free     integer     NOT NULL,
    with_pick     integer     NOT NULL,
    with_respin   integer     NOT NULL,
    -- Sessions still open when the row was built: their pay may grow.
    open_plays    integer     NOT NULL,
    built_at      timestamptz NOT NULL,
    PRIMARY KEY (business_day, game_id, level, extra_level, bot, source),
    CONSTRAINT ck_slot_day_source CHECK (source IN (1, 2, 3)),
    CONSTRAINT ck_slot_day_counts CHECK (plays >= 1 AND players BETWEEN 1 AND plays AND open_plays BETWEEN 0 AND plays),
    CONSTRAINT ck_slot_day_money CHECK (bet >= 0 AND paid >= 0 AND contribution >= 0 AND top_up >= 0 AND pops >= 0 AND popped >= 0
                                        AND free_played >= 0 AND free_won >= 0 AND bonus_rounds >= 0 AND bonus_won >= 0)
);

CREATE TABLE report.slot_day_game (
    business_day  date        NOT NULL,
    game_id       smallint    NOT NULL,
    bot           boolean     NOT NULL,
    plays         integer     NOT NULL,
    players       integer     NOT NULL,
    -- X2 ended that day: how many, what their first picks staked, what was collected, how many were lost.
    gambles       integer     NOT NULL,
    gamble_staked bigint      NOT NULL,
    gamble_paid   bigint      NOT NULL,
    gambles_lost  integer     NOT NULL,
    built_at      timestamptz NOT NULL,
    PRIMARY KEY (business_day, game_id, bot),
    CONSTRAINT ck_slot_day_game_counts CHECK (plays >= 0 AND players >= 0 AND gambles >= 0 AND gambles_lost BETWEEN 0 AND gambles
                                              AND gamble_staked >= 0 AND gamble_paid >= 0 AND (plays > 0 OR gambles > 0))
);

CREATE TABLE report.slot_day_build (
    business_day  date        PRIMARY KEY,
    day_from      timestamptz NOT NULL,
    day_until     timestamptz NOT NULL,
    built_at      timestamptz NOT NULL,
    built_by      text        NOT NULL,
    -- Rows of report.slot_day written by the latest build.
    rows          integer     NOT NULL,
    CONSTRAINT uq_slot_day_build_from UNIQUE (day_from),
    CONSTRAINT ck_slot_day_build_bounds CHECK (day_from < day_until AND day_until - day_from <= interval '25 hours'),
    CONSTRAINT ck_slot_day_build_rows CHECK (rows >= 0),
    CONSTRAINT ck_slot_day_build_by CHECK (length(btrim(built_by)) BETWEEN 1 AND 100)
);

-- ---------------------------------------------------------------------------------------------------
-- A day's rows from the raw rows.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION report.slot_day_rows(p_day date, p_from timestamptz, p_until timestamptz)
    RETURNS TABLE (game_id smallint, level bigint, extra_level smallint, bot boolean, source smallint, plays integer, players integer,
                   bet bigint, paid bigint, contribution bigint, top_up bigint, pops integer, popped bigint,
                   free_played integer, free_won integer, bonus_rounds integer, bonus_won bigint,
                   option_steps integer, free_steps integer, pick_steps integer, respin_steps integer,
                   with_option integer, with_free integer, with_pick integer, with_respin integer, open_plays integer)
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT s.game_id, s.stake, 0::smallint, p.kind = 2, s.outcome_from,
           count(*)::integer, count(DISTINCT s.player_id)::integer,
           sum(CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END)::bigint, sum(s.won + s.bonus_won + s.jackpot_won)::bigint,
           sum(s.contribution)::bigint, sum(s.top_up)::bigint, count(*) FILTER (WHERE s.jackpot_won > 0)::integer, sum(s.jackpot_won)::bigint,
           count(*) FILTER (WHERE s.free_spin)::integer, sum(s.free_spins_won)::integer,
           count(*) FILTER (WHERE s.bonus_multiplier IS NOT NULL)::integer, sum(s.bonus_won)::bigint,
           0, 0, 0, 0, 0, 0, 0, 0, 0
      FROM game.slot_spin AS s
      JOIN identity.player AS p ON p.id = s.player_id
     WHERE s.created_at >= p_from AND s.created_at < p_until
     GROUP BY s.game_id, s.stake, p.kind = 2, s.outcome_from
    UNION ALL
    SELECT s.game_id, s.bet_level::bigint, s.extra_level, p.kind = 2, s.outcome_from,
           count(*)::integer, count(DISTINCT s.player_id)::integer,
           sum(s.total_bet)::bigint, sum(s.won)::bigint,
           sum(t.contribution)::bigint, sum(t.top_up)::bigint, sum(t.pops)::integer, sum(t.popped)::bigint,
           0, 0, 0, 0,
           sum(t.options)::integer, sum(t.frees)::integer, sum(t.picks)::integer, sum(t.respins)::integer,
           count(*) FILTER (WHERE t.options > 0)::integer, count(*) FILTER (WHERE t.frees > 0)::integer,
           count(*) FILTER (WHERE t.picks > 0)::integer, count(*) FILTER (WHERE t.respins > 0)::integer,
           count(*) FILTER (WHERE s.status = 1)::integer
      FROM game.cc30_slot_session AS s
      JOIN identity.player AS p ON p.id = s.player_id
     CROSS JOIN LATERAL (SELECT coalesce(sum(st.contribution), 0) AS contribution, coalesce(sum(st.top_up), 0) AS top_up,
                                count(*) FILTER (WHERE st.jackpot_tier IS NOT NULL) AS pops,
                                coalesce(sum(st.jackpot_won + st.boost), 0) AS popped,
                                count(*) FILTER (WHERE st.command = 2) AS options, count(*) FILTER (WHERE st.command = 3) AS frees,
                                count(*) FILTER (WHERE st.command = 4) AS picks, count(*) FILTER (WHERE st.command = 5) AS respins
                           FROM game.cc30_slot_step AS st
                          WHERE st.session_id = s.id) AS t
     WHERE s.business_day = p_day
     GROUP BY s.game_id, s.bet_level, s.extra_level, p.kind = 2, s.outcome_from
$$;

CREATE FUNCTION report.slot_day_game_rows(p_day date, p_from timestamptz, p_until timestamptz)
    RETURNS TABLE (game_id smallint, bot boolean, plays integer, players integer, gambles integer, gamble_staked bigint, gamble_paid bigint,
                   gambles_lost integer)
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH played AS (
        SELECT s.game_id, p.kind = 2 AS bot, s.player_id
          FROM game.slot_spin AS s
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.created_at >= p_from AND s.created_at < p_until
        UNION ALL
        SELECT s.game_id, p.kind = 2, s.player_id
          FROM game.cc30_slot_session AS s
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.business_day = p_day
    ),
    gambled AS (
        SELECT g.game_id, p.kind = 2 AS bot, count(*) AS gambles, sum(g.base) AS staked,
               sum(CASE WHEN g.status = 3 THEN g.credit ELSE 0 END) AS paid, count(*) FILTER (WHERE g.status = 4) AS lost
          FROM game.slot_gamble AS g
          JOIN identity.player AS p ON p.id = g.player_id
         WHERE g.status <> 2 AND g.ended_at >= p_from AND g.ended_at < p_until
         GROUP BY g.game_id, p.kind = 2
    ),
    keys AS (
        SELECT DISTINCT x.game_id, x.bot FROM played AS x
        UNION
        SELECT x.game_id, x.bot FROM gambled AS x
    )
    SELECT k.game_id, k.bot,
           (SELECT count(*) FROM played AS x WHERE x.game_id = k.game_id AND x.bot = k.bot)::integer,
           (SELECT count(DISTINCT x.player_id) FROM played AS x WHERE x.game_id = k.game_id AND x.bot = k.bot)::integer,
           coalesce(g.gambles, 0)::integer, coalesce(g.staked, 0)::bigint, coalesce(g.paid, 0)::bigint, coalesce(g.lost, 0)::integer
      FROM keys AS k
      LEFT JOIN gambled AS g ON g.game_id = k.game_id AND g.bot = k.bot
$$;

-- ---------------------------------------------------------------------------------------------------
-- A day built again, whole.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION report.build_slot_day(p_day date, p_from timestamptz, p_until timestamptz, p_by text)
    RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    compacted timestamptz;
    known     report.slot_day_build;
    written   integer;
BEGIN
    IF p_day IS NULL OR p_from IS NULL OR p_until IS NULL OR p_by IS NULL OR length(btrim(p_by)) NOT BETWEEN 1 AND 100 THEN
        RAISE EXCEPTION 'slot day %: a day, its bounds and who asks are required', p_day USING ERRCODE = 'invalid_parameter_value';
    END IF;

    IF p_from >= p_until OR p_until - p_from > interval '25 hours' THEN
        RAISE EXCEPTION 'slot day %: [%, %) is no business day', p_day, p_from, p_until USING ERRCODE = 'invalid_parameter_value';
    END IF;

    -- A day is built once it is over, with the roll-up's grace for the transactions still in flight (LedgerCompactor.RollUpGrace).
    IF p_until + interval '15 minutes' > clock_timestamp() THEN
        RAISE EXCEPTION 'slot day %: it is not over', p_day USING ERRCODE = 'invalid_parameter_value';
    END IF;

    -- One build at a time: two would delete each other's rows.
    PERFORM pg_advisory_xact_lock(hashtext('report.build_slot_day'));

    -- The compaction reached the day: its raw rows are no longer whole, and what was built from them is kept as it is.
    SELECT max(r.compacted_until) INTO compacted FROM ledger.compaction_run AS r;
    IF compacted IS NOT NULL AND p_from < compacted THEN
        RETURN NULL;
    END IF;

    SELECT * INTO known FROM report.slot_day_build AS b WHERE b.business_day = p_day;
    IF FOUND AND (known.day_from, known.day_until) IS DISTINCT FROM (p_from, p_until) THEN
        RAISE EXCEPTION 'slot day %: built before as [%, %), now asked as [%, %)', p_day, known.day_from, known.day_until, p_from, p_until
            USING ERRCODE = 'invalid_parameter_value';
    END IF;

    DELETE FROM report.slot_day AS d WHERE d.business_day = p_day;
    DELETE FROM report.slot_day_game AS d WHERE d.business_day = p_day;

    INSERT INTO report.slot_day (business_day, game_id, level, extra_level, bot, source, plays, players, bet, paid, contribution, top_up,
                                 pops, popped, free_played, free_won, bonus_rounds, bonus_won, option_steps, free_steps, pick_steps,
                                 respin_steps, with_option, with_free, with_pick, with_respin, open_plays, built_at)
    SELECT p_day, r.*, now() FROM report.slot_day_rows(p_day, p_from, p_until) AS r;
    GET DIAGNOSTICS written = ROW_COUNT;

    INSERT INTO report.slot_day_game (business_day, game_id, bot, plays, players, gambles, gamble_staked, gamble_paid, gambles_lost, built_at)
    SELECT p_day, r.*, now() FROM report.slot_day_game_rows(p_day, p_from, p_until) AS r;

    INSERT INTO report.slot_day_build (business_day, day_from, day_until, built_at, built_by, rows)
    VALUES (p_day, p_from, p_until, now(), p_by, written)
    ON CONFLICT (business_day) DO UPDATE SET built_at = EXCLUDED.built_at, built_by = EXCLUDED.built_by, rows = EXCLUDED.rows;

    RETURN written;
END;
$$;

-- ---------------------------------------------------------------------------------------------------
-- Owners and privileges.
-- ---------------------------------------------------------------------------------------------------
REVOKE ALL ON FUNCTION report.slot_day_rows(date, timestamptz, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION report.slot_day_game_rows(date, timestamptz, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION report.build_slot_day(date, timestamptz, timestamptz, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION report.slot_day_rows(date, timestamptz, timestamptz) TO ledger_compactor, admin_board_reader;
GRANT EXECUTE ON FUNCTION report.slot_day_game_rows(date, timestamptz, timestamptz) TO ledger_compactor, admin_board_reader;
GRANT EXECUTE ON FUNCTION report.build_slot_day(date, timestamptz, timestamptz, text) TO platform_app;
ALTER FUNCTION report.slot_day_rows(date, timestamptz, timestamptz) OWNER TO ledger_compactor;
ALTER FUNCTION report.slot_day_game_rows(date, timestamptz, timestamptz) OWNER TO ledger_compactor;
ALTER FUNCTION report.build_slot_day(date, timestamptz, timestamptz, text) OWNER TO ledger_compactor;

-- The builder writes; the runtime role reads (the reconciliation compares) and never writes; the admin reads.
GRANT SELECT, INSERT, DELETE ON report.slot_day, report.slot_day_game TO ledger_compactor;
GRANT SELECT, INSERT, UPDATE ON report.slot_day_build TO ledger_compactor;
GRANT SELECT ON report.slot_day, report.slot_day_game, report.slot_day_build TO platform_app, admin_board_reader;
GRANT USAGE ON SCHEMA report TO admin_board_reader;
GRANT USAGE ON SCHEMA identity TO ledger_compactor;
GRANT SELECT (id, kind) ON identity.player TO ledger_compactor;
GRANT SELECT (bet_level, extra_level, outcome_from, business_day) ON game.cc30_slot_session TO ledger_compactor;
GRANT SELECT (command, jackpot_tier, contribution, top_up) ON game.cc30_slot_step TO ledger_compactor;
