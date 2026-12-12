-- V560 (stamp 20261212100000): B7 of the operations upgrade (docs/THIET-KE-VONG-DOI-DU-LIEU.md §20; the owner, 2026-12-12). The two
-- nightly tasks that delete data — the ledger compaction (P7b, LedgerCompactor) and the data retention (V504, DataRetention) — get a page:
-- a dry run, a run now, a pause and a resume of the schedule, each an order of the admin, from the panel instead of a command typed on
-- the VPS with a name typed by hand (2.4 of the review).
--
--   * report.background_task (one row a task: 1 the compaction, 2 the retention): the worker's schedule as it last said it (on or off
--     by its configuration, at what business-time hour, the next start), and the admin's pause of it. Paused, the worker skips its
--     scheduled turns; an order to run now still runs (a paused task can still be tried once).
--   * report.background_order: every order of the admin, one row each — under the request id the page made for it (the order's
--     idempotency key: sent again, the first answer; another order under its id is refused loudly, BGT01). A dry run or a run now waits
--     for a worker (status 0), which claims it with FOR UPDATE SKIP LOCKED (1) and writes what came of it: done with the task's summary
--     (2), or failed with the kind of its error (3). An order no worker took within 10 minutes expires (4) — the admin asked for a run
--     then, not hours later; one whose worker went away mid-run is lost (5). A dry run or a run now that finds one of the same task and
--     action waiting is merged into it (6): a second click runs nothing twice. A pause or a resume is applied at once (2) — or changes
--     nothing (7): the task was paused, or was not. The worker deletes the rows older than 30 days.
--
-- Writers. The admin's page (backoffice_app) through report.admin_order_background, a SECURITY DEFINER function of a NOLOGIN role of its
-- own, background_task_admin (V030's boundary; V490's, V556's pattern), the order audited by the page in the same transaction. The worker
-- as the runtime role, straight: the schedule it says, the orders it claims and ends, the old ones it deletes — never an order's content,
-- never the pause.
--
-- Times: the database's clock (now()), as every row the page judges was stamped by it. Live-safe: a new role, new tables, a function and
-- grants; no lock a running round holds.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'background_task_admin') THEN
        CREATE ROLE background_task_admin;
    END IF;

    -- A member of background_task_admin could pause the compaction or order runs as any admin; background_task_admin a member of anything
    -- could do more than this file says. Refused loudly, never revoked silently (V490, V512, V556).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'background_task_admin'::regrole OR m.roleid = 'background_task_admin'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'background_task_admin must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE background_task_admin NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

CREATE TABLE report.background_task (
    -- 1 the ledger compaction (LedgerCompactor, 04:30) · 2 the data retention (DataRetention, 05:15).
    task         smallint    PRIMARY KEY,
    -- The worker's schedule as it last said it, at its start and after each scheduled turn: on or off (Compaction:ScheduleEnabled,
    -- Retention:ScheduleEnabled), at what hour in the business time zone, its next start (NULL while off). NULL until a worker said it.
    schedule_on  boolean,
    schedule_at  time,
    next_run_at  timestamptz,
    said_at      timestamptz,
    -- The admin's pause of the schedule, and who and why. NULL: not paused.
    paused_at    timestamptz,
    paused_by    bigint,
    pause_note   text,
    CONSTRAINT ck_background_task_task CHECK (task IN (1, 2)),
    CONSTRAINT ck_background_task_said CHECK ((said_at IS NULL) = (schedule_on IS NULL) AND (schedule_on IS NOT NULL OR next_run_at IS NULL)),
    CONSTRAINT ck_background_task_next CHECK (schedule_on IS NOT TRUE OR (schedule_at IS NOT NULL AND next_run_at IS NOT NULL)),
    CONSTRAINT ck_background_task_off CHECK (schedule_on IS NOT FALSE OR next_run_at IS NULL),
    CONSTRAINT ck_background_task_pause CHECK ((paused_at IS NULL) = (paused_by IS NULL) AND (paused_at IS NOT NULL OR pause_note IS NULL)),
    CONSTRAINT ck_background_task_note CHECK (pause_note IS NULL OR length(pause_note) BETWEEN 1 AND 200)
);

INSERT INTO report.background_task (task) VALUES (1), (2);

CREATE TABLE report.background_order (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The order's idempotency key: made by the page for one click, sent again unchanged.
    request_id       uuid        NOT NULL,
    task             smallint    NOT NULL REFERENCES report.background_task (task),
    -- 1 a dry run · 2 a run now · 3 a pause of the schedule · 4 its resume.
    action           smallint    NOT NULL,
    note             text,
    -- The admin who ordered it (backoffice.admin_user), and the name the run is written as (who asks: "admin:<username>").
    ordered_by       bigint      NOT NULL,
    ordered_by_name  text        NOT NULL,
    ordered_at       timestamptz NOT NULL DEFAULT now(),
    -- 0 waiting for a worker · 1 running · 2 done (a run: its summary in outcome; a pause or resume: applied) · 3 failed (error) ·
    -- 4 expired (no worker took it within 10 minutes) · 5 lost (its worker went away mid-run) · 6 merged into the one waiting (merged_into)
    -- · 7 unchanged (a pause of a paused task, a resume of one not paused).
    status           smallint    NOT NULL,
    -- The order waiting it was merged into; NULL once that one is deleted with its age.
    merged_into      bigint      REFERENCES report.background_order (id) ON DELETE SET NULL,
    claimed_at       timestamptz,
    -- The worker that claimed it: its host and a token of its life (a restarted worker is another one).
    worker           text,
    -- When it ended: done, failed, expired, lost, merged, unchanged (a pause or resume: when it was applied).
    finished_at      timestamptz,
    -- What the run came to, as the page shows it (the task's own summary, small): a done run only.
    outcome          jsonb,
    -- The kind of its error and the first line of what was said (never a stack): a failed run only.
    error            text,
    CONSTRAINT uq_background_order_request UNIQUE (request_id),
    CONSTRAINT ck_background_order_action CHECK (action BETWEEN 1 AND 4),
    CONSTRAINT ck_background_order_status CHECK (status BETWEEN 0 AND 7),
    CONSTRAINT ck_background_order_note CHECK (note IS NULL OR length(note) BETWEEN 1 AND 200),
    CONSTRAINT ck_background_order_name CHECK (length(ordered_by_name) BETWEEN 1 AND 64),
    -- A pause or a resume is applied, or changes nothing, at once; a run never "changes nothing", and a pause is never merged.
    CONSTRAINT ck_background_order_kinds CHECK (CASE WHEN action IN (1, 2) THEN status BETWEEN 0 AND 6 ELSE status IN (2, 7) END),
    CONSTRAINT ck_background_order_merged CHECK (merged_into IS NULL OR status = 6),
    -- Claimed: running, failed, lost — or done, for a run.
    CONSTRAINT ck_background_order_claimed CHECK (
        (claimed_at IS NULL) = (worker IS NULL)
        AND (claimed_at IS NOT NULL) = (status IN (1, 3, 5) OR (status = 2 AND action IN (1, 2)))),
    CONSTRAINT ck_background_order_worker CHECK (worker IS NULL OR length(worker) BETWEEN 1 AND 100),
    CONSTRAINT ck_background_order_finished CHECK ((finished_at IS NOT NULL) = (status NOT IN (0, 1))),
    CONSTRAINT ck_background_order_outcome CHECK (
        (outcome IS NOT NULL) = (status = 2 AND action IN (1, 2)) AND (outcome IS NULL OR pg_column_size(outcome) <= 4096)),
    CONSTRAINT ck_background_order_error CHECK ((error IS NOT NULL) = (status = 3) AND (error IS NULL OR length(error) BETWEEN 1 AND 500))
);

-- At most one order of a task and an action waiting: what a second click is merged into.
CREATE UNIQUE INDEX ux_background_order_waiting ON report.background_order (task, action) WHERE status = 0;
-- The worker's look: the orders waiting or running.
CREATE INDEX ix_background_order_open ON report.background_order (id) WHERE status IN (0, 1);
-- The page's 30 days, newest first; the worker's deletion of the older ones.
CREATE INDEX ix_background_order_ordered ON report.background_order (ordered_at);

-- An order of the admin (the page, backoffice_app): its row written — and, a pause or a resume, the task's pause set or cleared — in the
-- caller's transaction, which writes its audit row too. The task's row is locked first: two orders of one task, or a pause racing a run,
-- are one after the other. Sent again under its request id, the first answer (replayed); another order under that id, BGT01.
CREATE FUNCTION report.admin_order_background(
    p_admin bigint, p_admin_name text, p_request uuid, p_task smallint, p_action smallint, p_note text)
    RETURNS TABLE (order_id bigint, order_status smallint, merged_order bigint, replayed boolean)
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_paused timestamptz;
    v_found  record;
    v_status smallint;
    v_merged bigint;
    v_id     bigint;
BEGIN
    IF p_admin IS NULL OR p_admin_name IS NULL OR p_request IS NULL OR p_task IS NULL OR p_action IS NULL THEN
        RAISE EXCEPTION 'an admin, its name, a request, a task and an action are required' USING ERRCODE = '22004';
    END IF;

    SELECT t.paused_at INTO v_paused FROM report.background_task AS t WHERE t.task = p_task FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'there is no background task %', p_task USING ERRCODE = 'BGT02';
    END IF;

    -- After the lock: a first copy of this request committed meanwhile is seen here.
    SELECT o.id, o.task, o.action, o.note, o.ordered_by, o.status, o.merged_into
      INTO v_found
      FROM report.background_order AS o
     WHERE o.request_id = p_request;

    IF FOUND THEN
        IF v_found.task <> p_task OR v_found.action <> p_action OR v_found.ordered_by <> p_admin OR v_found.note IS DISTINCT FROM p_note THEN
            RAISE EXCEPTION 'request % was another order (%)', p_request, v_found.id USING ERRCODE = 'BGT01';
        END IF;

        RETURN QUERY SELECT v_found.id, v_found.status, v_found.merged_into, true;
        RETURN;
    END IF;

    IF p_action IN (1, 2) THEN
        SELECT o.id INTO v_merged FROM report.background_order AS o WHERE o.task = p_task AND o.action = p_action AND o.status = 0;
        v_status := CASE WHEN v_merged IS NULL THEN 0 ELSE 6 END;
    ELSIF p_action = 3 THEN
        IF v_paused IS NULL THEN
            UPDATE report.background_task SET paused_at = now(), paused_by = p_admin, pause_note = p_note WHERE task = p_task;
            v_status := 2;
        ELSE
            v_status := 7;
        END IF;
    ELSIF p_action = 4 THEN
        IF v_paused IS NOT NULL THEN
            UPDATE report.background_task SET paused_at = NULL, paused_by = NULL, pause_note = NULL WHERE task = p_task;
            v_status := 2;
        ELSE
            v_status := 7;
        END IF;
    ELSE
        RAISE EXCEPTION 'there is no action %', p_action USING ERRCODE = '22023';
    END IF;

    INSERT INTO report.background_order (request_id, task, action, note, ordered_by, ordered_by_name, status, merged_into, finished_at)
    VALUES (p_request, p_task, p_action, p_note, p_admin, p_admin_name, v_status, v_merged, CASE WHEN v_status = 0 THEN NULL ELSE now() END)
    RETURNING id INTO v_id;

    RETURN QUERY SELECT v_id, v_status, v_merged, false;
END
$$;

ALTER FUNCTION report.admin_order_background(bigint, text, uuid, smallint, smallint, text) OWNER TO background_task_admin;
REVOKE ALL ON FUNCTION report.admin_order_background(bigint, text, uuid, smallint, smallint, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION report.admin_order_background(bigint, text, uuid, smallint, smallint, text) TO backoffice_app;

-- The function's owner: the task's row read and locked, its pause set and cleared; an order written and read. Nothing else.
GRANT USAGE ON SCHEMA report TO background_task_admin;
GRANT SELECT, UPDATE (paused_at, paused_by, pause_note) ON report.background_task TO background_task_admin;
GRANT SELECT, INSERT (request_id, task, action, note, ordered_by, ordered_by_name, status, merged_into, finished_at)
    ON report.background_order TO background_task_admin;

-- The page reads both.
GRANT SELECT ON report.background_task, report.background_order TO backoffice_app;

-- The worker: the schedule it says; the orders it claims, ends, expires, loses and deletes — never their content, never the pause.
GRANT SELECT, UPDATE (schedule_on, schedule_at, next_run_at, said_at) ON report.background_task TO platform_app;
GRANT SELECT, UPDATE (status, claimed_at, worker, finished_at, outcome, error), DELETE ON report.background_order TO platform_app;
