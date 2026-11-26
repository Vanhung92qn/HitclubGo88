-- V514: the data lifecycle lane (docs/THIET-KE-VONG-DOI-DU-LIEU.md §14): every attempt of the ledger's compaction, written down.
--
-- LedgerCompactor.RunAsync wrote nothing of an attempt that compacted nothing — refused (another run held the advisory lock COMPACT1,
-- or the books did not reconcile before it), a night with nothing due, a dry run, one that threw — and the verdict of one that did
-- (done; done but the books not clean after it; done partly, the card tables stopped) went to its caller and the worker's log alone:
-- the admin's page "Bảo trì" (step 15) could not tell them apart. Now every attempt ends with ONE row here, written by the worker as
-- the runtime role through ONE function, on the connection the attempt held its advisory lock on, after every batch of it committed —
-- never inside one. The compaction's own functions, transactions and rows are not touched (ledger.compact_rounds,
-- ledger.compact_card_tables, ledger.compaction_run). A row that could not be written is logged; it never changes the attempt's
-- verdict, nor what the attempt throws (the lead, 2026-11-26).
--
-- The function belongs to a NOLOGIN role of its own, compaction_reporter, which may insert into this table and do nothing else: no
-- right on ledger.* — the run a row names is checked by the foreign key, which runs as the run table's owner, not as the inserter.
-- Read by the admin's page "Bảo trì" (backoffice_app). A few rows a day: nothing deletes them.
-- Live-safe: a new role, a new table, a new function and grants; no lock a running round holds. Its foreign key takes SHARE ROW EXCLUSIVE
-- on ledger.compaction_run for a moment, which waits for a compaction opening or finishing its run: deployed outside 04:30–05:00, as always.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'compaction_reporter') THEN
        CREATE ROLE compaction_reporter;
    END IF;

    -- A member of compaction_reporter could write attempts no compaction made; compaction_reporter a member of anything could do more
    -- than this file says. Refused loudly, never revoked silently (as V512 does for host_reporter).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'compaction_reporter'::regrole OR m.roleid = 'compaction_reporter'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'compaction_reporter must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE compaction_reporter NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

CREATE TABLE report.compaction_attempt (
    id        bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- When the attempt ended, on the database's clock: never the worker's.
    ended_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- How long the attempt took, its first statement to its last (the worker's stopwatch).
    took_ms   bigint      NOT NULL,
    -- Who asked: the schedule's name, or the person a manual run names (ledger-compact --by).
    asked_by  text        NOT NULL,
    dry_run   boolean     NOT NULL,
    -- 1 done (compacted what was due, or nothing was: then no run) · 2 done, the books NOT clean after it · 3 refused · 4 done partly
    -- (every kind of round, but the card tables stopped) · 5 planned (a dry run) · 6 failed (it threw).
    verdict   smallint    NOT NULL,
    -- Why it was refused — only a refusal has one: 1 another compaction held COMPACT1 · 2 the books did not reconcile before it.
    refusal   smallint,
    -- What a person needs to know of it, in a few words: the refusal, the card tables that stopped, the violations after it, the
    -- error's kind. NULL when there is nothing to say (done, planned).
    why       text,
    -- The run it opened, when it compacted anything (ledger.compaction_run, V016).
    run_id    bigint      REFERENCES ledger.compaction_run (id),
    CONSTRAINT ck_compaction_attempt_took CHECK (took_ms >= 0),
    CONSTRAINT ck_compaction_attempt_by CHECK (length(btrim(asked_by)) BETWEEN 1 AND 100),
    CONSTRAINT ck_compaction_attempt_verdict CHECK (verdict BETWEEN 1 AND 6),
    CONSTRAINT ck_compaction_attempt_refusal CHECK ((refusal IS NOT NULL) = (verdict = 3) AND (refusal IS NULL OR refusal IN (1, 2))),
    -- Only a dry run plans; a dry run plans, is refused, or fails — it never compacts.
    CONSTRAINT ck_compaction_attempt_dry CHECK ((verdict <> 5 OR dry_run) AND (NOT dry_run OR verdict IN (3, 5, 6))),
    -- A run is opened by a real attempt that compacts: it ends done, not clean, partly — or fails after it opened.
    CONSTRAINT ck_compaction_attempt_run CHECK (run_id IS NULL OR (NOT dry_run AND verdict IN (1, 2, 4, 6))),
    CONSTRAINT ck_compaction_attempt_why CHECK (why IS NULL OR length(why) BETWEEN 1 AND 500)
);

GRANT USAGE ON SCHEMA report TO compaction_reporter;
-- Every column but the two the row takes from the database itself (id, ended_at); RETURNING reads back the id.
GRANT INSERT (took_ms, asked_by, dry_run, verdict, refusal, why, run_id) ON report.compaction_attempt TO compaction_reporter;
GRANT SELECT (id) ON report.compaction_attempt TO compaction_reporter;

-- Writes one row of what an attempt was, and says its id. A NULL where the table wants a value, or anything its CHECKs refuse, is the
-- table's own error: nothing is written (and the worker logs it; the attempt's verdict stands).
CREATE FUNCTION report.record_compaction_attempt(
    p_took_ms  bigint,
    p_asked_by text,
    p_dry_run  boolean,
    p_verdict  smallint,
    p_refusal  smallint,
    p_why      text,
    p_run      bigint)
    RETURNS bigint
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO report.compaction_attempt AS a (took_ms, asked_by, dry_run, verdict, refusal, why, run_id)
    VALUES (p_took_ms, btrim(p_asked_by), p_dry_run, p_verdict, p_refusal, p_why, p_run)
    RETURNING a.id
$$;

ALTER FUNCTION report.record_compaction_attempt(bigint, text, boolean, smallint, smallint, text, bigint) OWNER TO compaction_reporter;
REVOKE ALL ON FUNCTION report.record_compaction_attempt(bigint, text, boolean, smallint, smallint, text, bigint) FROM PUBLIC;
-- The runtime role is the one LedgerCompactor runs as (the worker's data source: V016 grants it the compaction's functions).
GRANT EXECUTE ON FUNCTION report.record_compaction_attempt(bigint, text, boolean, smallint, smallint, text, bigint) TO platform_app;

-- The admin's page "Bảo trì" reads it (step 15's page, §14).
GRANT SELECT ON report.compaction_attempt TO backoffice_app;
