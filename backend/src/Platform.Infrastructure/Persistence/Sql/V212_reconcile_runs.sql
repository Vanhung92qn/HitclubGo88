-- The admin's card games section, step 6 (docs/THIET-KE-ADMIN-GAME-BAI.md §8): the ledger reconciliation's runs, kept for a
-- week. Until now a run only wrote its log lines (LedgerReconciler.LogReport); the admin's "Vận hành" page shows the newest
-- runs, and every violation and notice in them — the card tables' own checks (R1–R4) among them.
--
-- Written by the worker after each run (platform_app; a run that could not happen is one row too, with why), pruned by the
-- same statement after seven days. Read by the admin. Nothing reads it to decide anything: the reconciliation stays what
-- it was, and a row that could not be written is said in the worker's log and changes nothing else.
-- Live-safe: a new table and grants; no lock a running round holds.

CREATE TABLE report.reconcile_run (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    ran_at        timestamptz NOT NULL DEFAULT clock_timestamp(),
    clean         boolean     NOT NULL,
    accounts      bigint      NOT NULL,
    transactions  bigint      NOT NULL,
    entries       bigint      NOT NULL,
    -- [{check, subject, detail}], as the run reported them.
    violations    jsonb       NOT NULL,
    -- [{subject, detail}]: what the run says without it being a violation.
    notices       jsonb       NOT NULL,
    -- A run that could not happen: the kind of its failure (never its message). Not clean then, and nothing counted.
    failed        text,
    CONSTRAINT ck_reconcile_run_failed CHECK (failed IS NULL OR (NOT clean AND accounts = 0 AND transactions = 0 AND entries = 0)),
    CONSTRAINT ck_reconcile_run_counts CHECK (accounts >= 0 AND transactions >= 0 AND entries >= 0)
);

CREATE INDEX ix_reconcile_run_ran_at ON report.reconcile_run (ran_at);

GRANT SELECT, INSERT (clean, accounts, transactions, entries, violations, notices, failed), DELETE ON report.reconcile_run TO platform_app;
GRANT USAGE ON SCHEMA report TO backoffice_app;
GRANT SELECT ON report.reconcile_run TO backoffice_app;
