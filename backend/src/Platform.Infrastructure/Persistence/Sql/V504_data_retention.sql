-- V504: the data lifecycle lane, step 9 (docs/THIET-KE-VONG-DOI-DU-LIEU.md §5.3, §6.1, §12): rows that hold no money and that nothing
-- reads past a hold are deleted once past it — the owner's holds (2026-11-25):
--   * game.chat_message     (the Tài Xỉu chat)                 7 days: its narrators read a game's newest lines only;
--   * game.live_round       (the mirror of the Dealers' rounds) 30 days: the Live tables read each game's newest 200 results;
--   * game.lode_sheet_fetch (the log of the result-page reads)  30 days.
--
-- As outbox.prune_delivered (V015): the runtime role still cannot DELETE any of them — it is every host's. It may only EXECUTE one
-- SECURITY DEFINER function a table, which deletes what this file says may go and nothing else:
--   * only a row older than the cutoff it is given, and that cutoff no newer than the table's hold                (RAISE + WHERE)
--   * a bounded batch, 5,000 rows at the most, the oldest keys first: one short transaction a call; the caller loops (RAISE + LIMIT)
--   * asked to count (p_count_only), the same rows counted and none deleted: a dry run counts with the deletion's own predicate
-- A Dealer's round stays while anything still names it — our round on it (game.live_bet_round, until the ledger's compaction takes
-- that), a jackpot pop decided on it, Sunwin's word that it popped, a result that disagreed with it, guests still waiting on its pop —
-- and so do each game's newest 200 rounds with a result, whatever their age: what the game's table shows as its road
-- (LiveTables.ResultsKept). The functions belong to a NOLOGIN role of their own that can read and delete these three tables and read
-- the keys that name a Dealer's round, nothing else.
--
-- Each pass of the worker (DataRetention) is written to report.retention_run, a row a table: dry run or not, its cutoff, what went.
-- Live-safe: a new role, a new table, new functions and grants; no lock a running round holds.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'retention_pruner') THEN
        CREATE ROLE retention_pruner;
    END IF;

    -- A member of retention_pruner could delete any of these rows; retention_pruner a member of anything could do more than this file
    -- says. Refused loudly, never revoked silently (as V015 does for outbox_pruner).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'retention_pruner'::regrole OR m.roleid = 'retention_pruner'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'retention_pruner must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE retention_pruner NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

GRANT USAGE ON SCHEMA game TO retention_pruner;
GRANT SELECT, DELETE ON game.chat_message, game.live_round, game.lode_sheet_fetch TO retention_pruner;
-- What names a Dealer's round: its key, nothing more.
GRANT SELECT (game_id, session_id) ON game.live_bet_round, game.live_jackpot_pop, game.live_sunwin_pop, game.live_round_conflict,
    game.live_guest_close TO retention_pruner;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The passes, a row a table each.
-- ---------------------------------------------------------------------------------------------------------------------------------

CREATE TABLE report.retention_run (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The table the row is of: chat_message, live_round or lode_sheet_fetch (DataRetention.Families).
    family      text        NOT NULL,
    -- A dry run counted what would go, and deleted nothing.
    dry_run     boolean     NOT NULL,
    -- Rows older than this went (or would have).
    cutoff      timestamptz NOT NULL,
    -- How many went (a dry run: would have), and in how many batches (a dry run: none).
    rows        bigint      NOT NULL,
    batches     integer     NOT NULL,
    started_at  timestamptz NOT NULL,
    finished_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- Who ran it: the worker's schedule, or the name a person gave its command.
    ran_by      text        NOT NULL,
    -- The pass stopped at this table: the kind of its failure (never its message). The batches before it stay, whole.
    failed      text,
    CONSTRAINT ck_retention_run_family CHECK (family IN ('chat_message', 'live_round', 'lode_sheet_fetch')),
    CONSTRAINT ck_retention_run_counts CHECK (rows >= 0 AND batches >= 0 AND (NOT dry_run OR batches = 0)),
    CONSTRAINT ck_retention_run_by CHECK (length(ran_by) BETWEEN 1 AND 100),
    CONSTRAINT ck_retention_run_failed CHECK (failed IS NULL OR length(failed) BETWEEN 1 AND 200),
    CONSTRAINT ck_retention_run_times CHECK (finished_at >= started_at)
);

GRANT SELECT, INSERT (family, dry_run, cutoff, rows, batches, started_at, ran_by, failed) ON report.retention_run TO platform_app;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The Tài Xỉu chat: 7 days.
-- ---------------------------------------------------------------------------------------------------------------------------------

-- Deletes up to p_batch lines written before p_before, the oldest ids first, and says how many; counts them all instead, deleting
-- none, when p_count_only. Fewer than p_batch: nothing more is due now.
CREATE FUNCTION game.prune_chat_message(p_before timestamptz, p_batch integer, p_count_only boolean) RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    counted bigint;
BEGIN
    IF p_before IS NULL OR p_before > clock_timestamp() - interval '7 days' THEN
        RAISE EXCEPTION 'game.prune_chat_message: the chat keeps 7 days, and % is inside them', p_before
            USING ERRCODE = '22023';
    END IF;
    IF p_batch IS NULL OR p_batch < 1 OR p_batch > 5000 THEN
        RAISE EXCEPTION 'game.prune_chat_message: a batch of 1 to 5000 rows, not %', p_batch
            USING ERRCODE = '22023';
    END IF;
    IF p_count_only IS NULL THEN
        RAISE EXCEPTION 'game.prune_chat_message: count or delete, not neither' USING ERRCODE = '22023';
    END IF;

    -- One predicate for the count and the deletion. The oldest ids first: lines past the hold sit at the low end of the key.
    WITH due AS (SELECT m.id
                   FROM game.chat_message AS m
                  WHERE m.created_at < p_before
                  ORDER BY m.id
                  LIMIT CASE WHEN p_count_only THEN NULL ELSE p_batch END),
         gone AS (DELETE FROM game.chat_message AS m
                   USING due
                   WHERE NOT p_count_only AND m.id = due.id
                  RETURNING 1)
    SELECT CASE WHEN p_count_only THEN (SELECT count(*) FROM due) ELSE (SELECT count(*) FROM gone) END
      INTO counted;
    RETURN counted;
END
$$;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The mirror of the Dealers' rounds: 30 days, but what still names a round, and each game's road.
-- ---------------------------------------------------------------------------------------------------------------------------------

CREATE FUNCTION game.prune_live_round(p_before timestamptz, p_batch integer, p_count_only boolean) RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    counted bigint;
BEGIN
    IF p_before IS NULL OR p_before > clock_timestamp() - interval '30 days' THEN
        RAISE EXCEPTION 'game.prune_live_round: the Dealers'' rounds are kept 30 days, and % is inside them', p_before
            USING ERRCODE = '22023';
    END IF;
    IF p_batch IS NULL OR p_batch < 1 OR p_batch > 5000 THEN
        RAISE EXCEPTION 'game.prune_live_round: a batch of 1 to 5000 rows, not %', p_batch
            USING ERRCODE = '22023';
    END IF;
    IF p_count_only IS NULL THEN
        RAISE EXCEPTION 'game.prune_live_round: count or delete, not neither' USING ERRCODE = '22023';
    END IF;

    WITH RECURSIVE
         -- The games that have rounds, one index probe each.
         games AS (
             (SELECT r.game_id FROM game.live_round AS r ORDER BY r.game_id LIMIT 1)
             UNION ALL
             SELECT (SELECT r.game_id FROM game.live_round AS r WHERE r.game_id > g.game_id ORDER BY r.game_id LIMIT 1)
               FROM games AS g
              WHERE g.game_id IS NOT NULL),
         -- A game's road: its newest 200 rounds with a result (LiveTables.ResultsKept), read as LiveBetStore.ReadResultsAsync reads
         -- them. Below the 200th, a round may go; with fewer than 200, none does (a null floor).
         roads AS (
             SELECT g.game_id,
                    (SELECT x.session_id
                       FROM game.live_round AS x
                      WHERE x.game_id = g.game_id AND x.phase = 2
                      ORDER BY x.session_id DESC
                     OFFSET 199 LIMIT 1) AS floor
               FROM games AS g
              WHERE g.game_id IS NOT NULL),
         due AS (
             SELECT r.game_id, r.session_id
               FROM roads AS k
               JOIN game.live_round AS r ON r.game_id = k.game_id AND r.session_id < k.floor
              WHERE r.first_seen_at < p_before
                AND NOT EXISTS (SELECT 1 FROM game.live_bet_round AS b WHERE b.game_id = r.game_id AND b.session_id = r.session_id)
                AND NOT EXISTS (SELECT 1 FROM game.live_jackpot_pop AS j WHERE j.game_id = r.game_id AND j.session_id = r.session_id)
                AND NOT EXISTS (SELECT 1 FROM game.live_sunwin_pop AS s WHERE s.game_id = r.game_id AND s.session_id = r.session_id)
                AND NOT EXISTS (SELECT 1 FROM game.live_round_conflict AS c WHERE c.game_id = r.game_id AND c.session_id = r.session_id)
                AND NOT EXISTS (SELECT 1 FROM game.live_guest_close AS w WHERE w.game_id = r.game_id AND w.session_id = r.session_id)
              ORDER BY r.game_id, r.session_id
              LIMIT CASE WHEN p_count_only THEN NULL ELSE p_batch END),
         gone AS (
             DELETE FROM game.live_round AS r
              USING due
              WHERE NOT p_count_only AND r.game_id = due.game_id AND r.session_id = due.session_id
             RETURNING 1)
    SELECT CASE WHEN p_count_only THEN (SELECT count(*) FROM due) ELSE (SELECT count(*) FROM gone) END
      INTO counted;
    RETURN counted;
END
$$;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- The log of the result-page reads (Lô Đề 302): 30 days.
-- ---------------------------------------------------------------------------------------------------------------------------------

CREATE FUNCTION game.prune_lode_sheet_fetch(p_before timestamptz, p_batch integer, p_count_only boolean) RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    counted bigint;
BEGIN
    IF p_before IS NULL OR p_before > clock_timestamp() - interval '30 days' THEN
        RAISE EXCEPTION 'game.prune_lode_sheet_fetch: the reads are kept 30 days, and % is inside them', p_before
            USING ERRCODE = '22023';
    END IF;
    IF p_batch IS NULL OR p_batch < 1 OR p_batch > 5000 THEN
        RAISE EXCEPTION 'game.prune_lode_sheet_fetch: a batch of 1 to 5000 rows, not %', p_batch
            USING ERRCODE = '22023';
    END IF;
    IF p_count_only IS NULL THEN
        RAISE EXCEPTION 'game.prune_lode_sheet_fetch: count or delete, not neither' USING ERRCODE = '22023';
    END IF;

    WITH due AS (SELECT f.id
                   FROM game.lode_sheet_fetch AS f
                  WHERE f.fetched_at < p_before
                  ORDER BY f.id
                  LIMIT CASE WHEN p_count_only THEN NULL ELSE p_batch END),
         gone AS (DELETE FROM game.lode_sheet_fetch AS f
                   USING due
                   WHERE NOT p_count_only AND f.id = due.id
                  RETURNING 1)
    SELECT CASE WHEN p_count_only THEN (SELECT count(*) FROM due) ELSE (SELECT count(*) FROM gone) END
      INTO counted;
    RETURN counted;
END
$$;

ALTER FUNCTION game.prune_chat_message(timestamptz, integer, boolean) OWNER TO retention_pruner;
ALTER FUNCTION game.prune_live_round(timestamptz, integer, boolean) OWNER TO retention_pruner;
ALTER FUNCTION game.prune_lode_sheet_fetch(timestamptz, integer, boolean) OWNER TO retention_pruner;
REVOKE ALL ON FUNCTION game.prune_chat_message(timestamptz, integer, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.prune_live_round(timestamptz, integer, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.prune_lode_sheet_fetch(timestamptz, integer, boolean) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.prune_chat_message(timestamptz, integer, boolean) TO platform_app;
GRANT EXECUTE ON FUNCTION game.prune_live_round(timestamptz, integer, boolean) TO platform_app;
GRANT EXECUTE ON FUNCTION game.prune_lode_sheet_fetch(timestamptz, integer, boolean) TO platform_app;
