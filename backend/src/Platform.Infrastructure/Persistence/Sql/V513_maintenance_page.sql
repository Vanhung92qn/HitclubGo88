-- V513: the data lifecycle lane, step 15 (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, §7.8): the admin's page "Bảo trì" reads the newest
-- runs of the ledger's compaction and of the data retention beside the nightly host reports (V512) and the reconciliation's runs (V212)
-- — as backoffice_app, which already reads report.reconcile_run and report.host_check, and already has USAGE on both schemas (V034,
-- V212). The two logs of runs hold no money: their times, cutoffs, counts and who ran them.
-- Live-safe: grants only.

GRANT SELECT ON ledger.compaction_run, report.retention_run TO backoffice_app;
