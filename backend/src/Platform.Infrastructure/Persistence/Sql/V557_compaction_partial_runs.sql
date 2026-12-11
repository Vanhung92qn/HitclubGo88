-- V557 (stamp 20261211110000): B3 of the operations upgrade (docs/THIET-KE-VONG-DOI-DU-LIEU.md §16.5) — a compaction run that does not
-- finish is closed for what it was, and a slot day is held to its raw rows only while none of them went.
--
-- Before it, LedgerCompactor stopped at the first kind of round the database refused, and a run that did not finish stayed open for good.
-- ledger.compaction_run's compacted_until — the horizon the slots' daily summary took for "raw rows whole from here on" — stays where the
-- last finished run left it, while the slots' batches of the run that stopped had already deleted spins after it. The reconciliation
-- (SlotDayMatchesItsRawRows) then held a built day to raw rows that were gone: a violation of the books, which refuses every later run
-- before it changes anything, the kind mended or not — a deadlock only a person could undo, at the cost of the day's summary. Shown on
-- pg-test on 2026-12-12, for a kind after the slots that fails and for a run cancelled after them. The incident of 2026-11-29 escaped it
-- only because Lô Đề comes before the slots.
--
-- Now:
--   * ledger.compaction_run says how a run that did not finish ended (ended_at, ended_as): 1 partly — it went through every kind of round
--     and names the ones the database refused (failed_kinds); it does not finish, so that compacted_until stays true of every kind —
--     2 abandoned — a later attempt, holding the compaction's lock, found it open: its worker died, was stopped, or threw. A run either
--     finishes or ends, never both: a CHECK, so ledger.finish_compaction refuses an ended run without being touched.
--   * ledger.end_compaction(p_run, p_failed): the run closes itself partly. ledger.abandon_compactions(): the runs a dead attempt left
--     open, marked abandoned — only by the session that holds COMPACT1, so a run still going is never marked.
--   * report.build_slot_day: a day a batch of the slots' kinds reached (15 spins, 19 gambles, 25 cc30 sessions) is never written again,
--     whether that batch's run finished or not — a batch and its deletes are one transaction, so the batches say what went.
--   * game.slot_admin_stats (V473, the Slot section's statistics): a day with no build is read from its raw rows only while no batch of
--     the slots' kinds reached it — from its net otherwise, as a day the horizon passed. Its owner (admin_board_reader) reads the two
--     columns of ledger.compaction_batch that says so.
--   The reconciliation's check and notice of the slot days take the same horizon (LedgerReconciler.SlotDay.cs).
-- ledger.compact_rounds is not touched.
--
-- Not while a compaction runs (as V509, V555): the compactor's advisory lock, taken first, makes this wait for a run in progress and
-- refuses one that would start meanwhile, until this commits. Live-safe: three nullable columns (no rewrite) and a CHECK on a table of a
-- few rows, two new functions, two replaced, grants.
SELECT pg_advisory_xact_lock(4850180330788967473);

ALTER TABLE ledger.compaction_run
    -- When a run that did not finish was closed: by itself (partly) or by a later attempt (abandoned). NULL while open, and once finished.
    ADD COLUMN ended_at     timestamptz,
    -- 1 partly (it closed itself: kinds of round stopped, failed_kinds names them) · 2 abandoned (a later attempt found it open).
    ADD COLUMN ended_as     smallint,
    -- The kinds of round the database refused in a run that ended partly, by their names in LedgerCompactor.Kinds ('trenduoi', …).
    ADD COLUMN failed_kinds text[],
    ADD CONSTRAINT ck_compaction_run_ended CHECK (
        (ended_at IS NULL) = (ended_as IS NULL)
        AND (ended_at IS NULL OR finished_at IS NULL)
        AND (ended_as IS NULL OR ended_as IN (1, 2))
        AND (ended_as IS NOT DISTINCT FROM 1) = (failed_kinds IS NOT NULL)
        AND (failed_kinds IS NULL OR (cardinality(failed_kinds) BETWEEN 1 AND 30 AND array_ndims(failed_kinds) = 1)));

-- A run that went through every kind of round, some of which the database refused, closes itself: it does not finish — compacted_until
-- stays the last finished run's, true of every kind — and names the kinds that stopped. Nothing else changes: its batches stay as they went.
CREATE FUNCTION ledger.end_compaction(p_run bigint, p_failed text[])
    RETURNS void
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    run ledger.compaction_run;
BEGIN
    IF p_failed IS NULL OR cardinality(p_failed) NOT BETWEEN 1 AND 30 OR array_ndims(p_failed) <> 1
       OR EXISTS (SELECT 1 FROM unnest(p_failed) AS k WHERE k IS NULL OR k !~ '^[a-z0-9]{1,30}$')
       OR (SELECT count(DISTINCT k) FROM unnest(p_failed) AS k) <> cardinality(p_failed) THEN
        RAISE EXCEPTION 'compaction run %: a run ends partly naming 1 to 30 distinct kinds that stopped', p_run USING ERRCODE = 'LDG07';
    END IF;

    SELECT * INTO run FROM ledger.compaction_run AS r WHERE r.id = p_run FOR UPDATE;
    IF NOT FOUND OR run.finished_at IS NOT NULL OR run.ended_at IS NOT NULL THEN
        RAISE EXCEPTION 'compaction run % is not open', p_run USING ERRCODE = 'LDG07';
    END IF;

    UPDATE ledger.compaction_run AS r SET ended_at = clock_timestamp(), ended_as = 1, failed_kinds = p_failed WHERE r.id = p_run;
END
$$;

-- The runs a dead attempt left open — its worker killed, stopped by a deploy, or it threw — marked abandoned by the next attempt that holds
-- the compaction's lock: one session at a time holds it, so no run still going is ever marked. 4850180330788967473 is LedgerCompactor.LockKey
-- ('COMPACT1'): a bigint advisory lock shows its high 32 bits as classid, its low 32 bits as objid. Their batches stay as they went (the slot
-- days read the batches, never the runs). Says which runs it marked, oldest first.
CREATE FUNCTION ledger.abandon_compactions()
    RETURNS bigint[]
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    marked bigint[];
BEGIN
    IF NOT EXISTS (SELECT 1
                     FROM pg_catalog.pg_locks AS l
                    WHERE l.locktype = 'advisory'
                      AND l.pid = pg_catalog.pg_backend_pid()
                      AND l.database = (SELECT d.oid FROM pg_catalog.pg_database AS d WHERE d.datname = pg_catalog.current_database())
                      AND l.classid::bigint = (4850180330788967473 >> 32)
                      AND l.objid::bigint = (4850180330788967473 & 4294967295)
                      AND l.objsubid = 1
                      AND l.granted) THEN
        RAISE EXCEPTION 'only the session that holds the compaction''s lock (COMPACT1) marks a run abandoned' USING ERRCODE = 'LDG07';
    END IF;

    WITH open_runs AS (
        UPDATE ledger.compaction_run AS r
           SET ended_at = clock_timestamp(), ended_as = 2
         WHERE r.finished_at IS NULL AND r.ended_at IS NULL
        RETURNING r.id
    )
    SELECT coalesce(array_agg(o.id ORDER BY o.id), '{}') INTO marked FROM open_runs AS o;
    RETURN marked;
END
$$;

-- The function as V472 defines it, with one block added: the batches of the slots' kinds reach a day too, their run finished or not. A test
-- takes V472's definition and compares the two but for that block.
CREATE OR REPLACE FUNCTION report.build_slot_day(p_day date, p_from timestamptz, p_until timestamptz, p_by text)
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

    -- slots' batches (V557): begin
    -- A batch of the slots' kinds reached the day — its run finished or not (it may have stopped after the slots): a row of the day went
    -- if it ended at or before the batch's ended_until (a spin when it was spun, a gamble when it ended, a cc30 session when it finished:
    -- never before its business day starts).
    SELECT max(b.ended_until) INTO compacted FROM ledger.compaction_batch AS b WHERE b.reference_kind IN (15, 19, 25);
    IF compacted IS NOT NULL AND p_from <= compacted THEN
        RETURN NULL;
    END IF;
    -- slots' batches (V557): end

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
-- Owners and privileges: ledger_compactor's functions, as V016's; the runtime role EXECUTEs them (LedgerCompactor).
-- ---------------------------------------------------------------------------------------------------
GRANT UPDATE (ended_at, ended_as, failed_kinds) ON ledger.compaction_run TO ledger_compactor;
ALTER FUNCTION ledger.end_compaction(bigint, text[]) OWNER TO ledger_compactor;
ALTER FUNCTION ledger.abandon_compactions() OWNER TO ledger_compactor;
REVOKE ALL ON FUNCTION ledger.end_compaction(bigint, text[]) FROM PUBLIC;
REVOKE ALL ON FUNCTION ledger.abandon_compactions() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ledger.end_compaction(bigint, text[]) TO platform_app;
GRANT EXECUTE ON FUNCTION ledger.abandon_compactions() TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- game.slot_admin_stats: V473's, but for the horizon of a day with no build — the batches of the slots' kinds too, as report.build_slot_day
-- above. Same signature, owner and grants (CREATE OR REPLACE).
-- ---------------------------------------------------------------------------------------------------
GRANT SELECT (reference_kind, ended_until) ON ledger.compaction_batch TO admin_board_reader;

CREATE OR REPLACE FUNCTION game.slot_admin_stats(p_days date[], p_since timestamptz[], p_until timestamptz[], p_games smallint[]) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH horizon AS (
        SELECT coalesce(max(r.compacted_until), '-infinity'::timestamptz) AS compacted,
               coalesce((SELECT max(x.ended_until) FROM ledger.compaction_batch AS x WHERE x.reference_kind IN (15, 19, 25)),
                        '-infinity'::timestamptz) AS reached
          FROM ledger.compaction_run AS r
    ),
    slot_games AS (
        SELECT DISTINCT p.game_id FROM game.slot_pool AS p
        UNION
        SELECT DISTINCT p.game_id FROM game.cc30_slot_pool AS p
    ),
    days AS (
        SELECT u.day, u.since, u.until,
               CASE WHEN b.business_day IS NOT NULL THEN 'built' WHEN u.since >= h.compacted AND u.since > h.reached THEN 'raw' ELSE 'net' END AS kind
          FROM unnest(p_days, p_since, p_until) AS u(day, since, until)
         CROSS JOIN horizon AS h
          LEFT JOIN report.slot_day_build AS b ON b.business_day = u.day
    ),
    rows AS (
        SELECT d.business_day AS day, d.game_id, d.level, d.extra_level, d.bot, d.source, d.plays, d.players, d.bet, d.paid, d.contribution,
               d.top_up, d.pops, d.popped, d.free_played, d.free_won, d.bonus_rounds, d.bonus_won, d.option_steps, d.free_steps, d.pick_steps,
               d.respin_steps, d.with_option, d.with_free, d.with_pick, d.with_respin, d.open_plays
          FROM days AS k
          JOIN report.slot_day AS d ON d.business_day = k.day
         WHERE k.kind = 'built'
        UNION ALL
        SELECT k.day, r.*
          FROM days AS k
         CROSS JOIN LATERAL report.slot_day_rows(k.day, k.since, k.until) AS r
         WHERE k.kind = 'raw'
    ),
    kept AS (
        SELECT r.* FROM rows AS r WHERE p_games IS NULL OR r.game_id = ANY (p_games)
    ),
    game_rows AS (
        SELECT g.business_day AS day, g.game_id, g.bot, g.plays, g.players, g.gambles, g.gamble_staked, g.gamble_paid, g.gambles_lost
          FROM days AS k
          JOIN report.slot_day_game AS g ON g.business_day = k.day
         WHERE k.kind = 'built' AND (p_games IS NULL OR g.game_id = ANY (p_games))
        UNION ALL
        SELECT k.day, r.*
          FROM days AS k
         CROSS JOIN LATERAL report.slot_day_game_rows(k.day, k.since, k.until) AS r
         WHERE k.kind = 'raw' AND (p_games IS NULL OR r.game_id = ANY (p_games))
    ),
    nets AS (
        SELECT d.business_day AS day, d.game_id, p.kind = 2 AS bot, sum(d.rounds)::bigint AS plays, count(DISTINCT d.player_id) AS players,
               sum(d.lost - d.won)::bigint AS house_net
          FROM days AS k
          JOIN report.player_day AS d ON d.business_day = k.day
          JOIN slot_games AS s ON s.game_id = d.game_id
          JOIN identity.player AS p ON p.id = d.player_id
         WHERE k.kind = 'net' AND (p_games IS NULL OR d.game_id = ANY (p_games))
         GROUP BY d.business_day, d.game_id, p.kind = 2
    )
    SELECT jsonb_build_object(
        'compactedUntil', (SELECT CASE WHEN h.compacted = '-infinity' THEN NULL ELSE h.compacted END FROM horizon AS h),
        'days', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                             'day', k.day,
                             'kind', k.kind,
                             'people', jsonb_build_object(
                                 'plays', coalesce(x.plays, n.plays, 0),
                                 'players', coalesce(gp.players, n.players, 0),
                                 'bet', CASE WHEN k.kind = 'net' THEN NULL ELSE coalesce(x.bet, 0) END,
                                 'paid', CASE WHEN k.kind = 'net' THEN NULL ELSE coalesce(x.paid, 0) END,
                                 'houseNet', CASE WHEN k.kind = 'net' THEN coalesce(n.house_net, 0) ELSE coalesce(x.bet, 0) - coalesce(x.paid, 0) END,
                                 'pops', coalesce(x.pops, 0),
                                 'popped', coalesce(x.popped, 0)),
                             'bots', jsonb_build_object(
                                 'plays', coalesce(xb.plays, nb.plays, 0),
                                 'bet', CASE WHEN k.kind = 'net' THEN NULL ELSE coalesce(xb.bet, 0) END,
                                 'paid', CASE WHEN k.kind = 'net' THEN NULL ELSE coalesce(xb.paid, 0) END,
                                 'houseNet', CASE WHEN k.kind = 'net' THEN coalesce(nb.house_net, 0) ELSE coalesce(xb.bet, 0) - coalesce(xb.paid, 0) END)) ORDER BY k.day), '[]'::jsonb)
                   FROM days AS k
                   LEFT JOIN (SELECT r.day, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid, sum(r.pops) AS pops, sum(r.popped) AS popped
                                FROM kept AS r WHERE NOT r.bot GROUP BY r.day) AS x ON x.day = k.day
                   LEFT JOIN (SELECT r.day, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid
                                FROM kept AS r WHERE r.bot GROUP BY r.day) AS xb ON xb.day = k.day
                   LEFT JOIN (SELECT g.day, sum(g.players) AS players FROM game_rows AS g WHERE NOT g.bot GROUP BY g.day) AS gp ON gp.day = k.day
                   LEFT JOIN (SELECT n.day, sum(n.plays) AS plays, sum(n.players) AS players, sum(n.house_net) AS house_net
                                FROM nets AS n WHERE NOT n.bot GROUP BY n.day) AS n ON n.day = k.day
                   LEFT JOIN (SELECT n.day, sum(n.plays) AS plays, sum(n.house_net) AS house_net
                                FROM nets AS n WHERE n.bot GROUP BY n.day) AS nb ON nb.day = k.day),
        'games', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                              'gameId', x.game_id, 'bot', x.bot, 'plays', x.plays, 'playerDays', coalesce(gp.player_days, 0),
                              'bet', x.bet, 'paid', x.paid, 'contribution', x.contribution, 'topUp', x.top_up, 'pops', x.pops, 'popped', x.popped,
                              'freePlayed', x.free_played, 'freeWon', x.free_won, 'bonusRounds', x.bonus_rounds, 'bonusWon', x.bonus_won,
                              'optionSteps', x.option_steps, 'freeSteps', x.free_steps, 'pickSteps', x.pick_steps, 'respinSteps', x.respin_steps,
                              'withOption', x.with_option, 'withFree', x.with_free, 'withPick', x.with_pick, 'withRespin', x.with_respin,
                              'openPlays', x.open_plays,
                              'gambles', coalesce(gp.gambles, 0), 'gambleStaked', coalesce(gp.gamble_staked, 0), 'gamblePaid', coalesce(gp.gamble_paid, 0),
                              'gamblesLost', coalesce(gp.gambles_lost, 0),
                              'netOnly', coalesce(n.house_net, 0), 'netOnlyPlays', coalesce(n.plays, 0)) ORDER BY x.game_id, x.bot), '[]'::jsonb)
                    FROM (SELECT r.game_id, r.bot, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid, sum(r.contribution) AS contribution,
                                 sum(r.top_up) AS top_up, sum(r.pops) AS pops, sum(r.popped) AS popped, sum(r.free_played) AS free_played,
                                 sum(r.free_won) AS free_won, sum(r.bonus_rounds) AS bonus_rounds, sum(r.bonus_won) AS bonus_won,
                                 sum(r.option_steps) AS option_steps, sum(r.free_steps) AS free_steps, sum(r.pick_steps) AS pick_steps,
                                 sum(r.respin_steps) AS respin_steps, sum(r.with_option) AS with_option, sum(r.with_free) AS with_free,
                                 sum(r.with_pick) AS with_pick, sum(r.with_respin) AS with_respin, sum(r.open_plays) AS open_plays
                            FROM kept AS r GROUP BY r.game_id, r.bot
                          UNION
                          -- A game with net-only days alone still gets its line.
                          SELECT n.game_id, n.bot, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
                            FROM nets AS n
                           WHERE NOT EXISTS (SELECT 1 FROM kept AS r WHERE r.game_id = n.game_id AND r.bot = n.bot)
                           GROUP BY n.game_id, n.bot) AS x
                    LEFT JOIN (SELECT g.game_id, g.bot, sum(g.players) AS player_days, sum(g.gambles) AS gambles, sum(g.gamble_staked) AS gamble_staked,
                                      sum(g.gamble_paid) AS gamble_paid, sum(g.gambles_lost) AS gambles_lost
                                 FROM game_rows AS g GROUP BY g.game_id, g.bot) AS gp ON gp.game_id = x.game_id AND gp.bot = x.bot
                    LEFT JOIN (SELECT n.game_id, n.bot, sum(n.plays) AS plays, sum(n.house_net) AS house_net
                                 FROM nets AS n GROUP BY n.game_id, n.bot) AS n ON n.game_id = x.game_id AND n.bot = x.bot),
        'sources', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                                'gameId', x.game_id, 'source', x.source, 'plays', x.plays, 'bet', x.bet, 'paid', x.paid, 'pops', x.pops) ORDER BY x.game_id, x.source), '[]'::jsonb)
                      FROM (SELECT r.game_id, r.source, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid, sum(r.pops) AS pops
                              FROM kept AS r WHERE NOT r.bot GROUP BY r.game_id, r.source) AS x),
        'levels', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                               'gameId', x.game_id, 'level', x.level, 'extraLevel', x.extra_level, 'plays', x.plays, 'bet', x.bet, 'paid', x.paid,
                               'pops', x.pops, 'popped', x.popped) ORDER BY x.game_id, x.level, x.extra_level), '[]'::jsonb)
                     FROM (SELECT r.game_id, r.level, r.extra_level, sum(r.plays) AS plays, sum(r.bet) AS bet, sum(r.paid) AS paid,
                                  sum(r.pops) AS pops, sum(r.popped) AS popped
                             FROM kept AS r WHERE NOT r.bot GROUP BY r.game_id, r.level, r.extra_level) AS x));
$$;
