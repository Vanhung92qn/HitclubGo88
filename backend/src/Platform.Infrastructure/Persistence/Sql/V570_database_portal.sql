-- Step 1.1 of the Hitclub and Go88 portals (docs/cong/KE-HOACH-HITCLUB-GO88.md §5): the database's portal. One codebase serves several
-- portals, each a deployment of its own with its own PostgreSQL (docs/cong/README.md §1). The database says which portal it belongs to, and
-- a process of another portal refuses it before it reads or writes anything else (Platform.Infrastructure.Hosting.Portal, PortalGuard).
--
--   * platform.portal: one row (id true) — the portal's name, and when the database was stamped. Stamped HERE, in the transaction that
--     creates the table, so no moment exists when it is there unstamped: with the portal the migrator's session names (the setting
--     platform.portal, which Platform.Migrator gives every session of its pool — PortalStamp.ForMigrator), else sunwin. A database from
--     before portals is sunwin's: it was the only portal there was, and only sunwin's migrator may migrate it past here
--     (PortalStamp.RefusalBeforeMigratingAsync). A test fixture that migrates without the migrator gets the portal a process naming none is.
--   * Written once: no UPDATE, DELETE or TRUNCATE succeeds, whoever asks (the triggers below), so a database never changes hands.
--   * The name: what Portal.IsName accepts — a lower-case letter, then lower-case letters or digits, 2 to 32 characters.
--
-- Read by the runtime roles alone: the api, the game hosts and the worker (platform_app) and the admin host (backoffice_app) check it at
-- startup. Not PUBLIC, not the live monitor's reader (LiveMonitorReaderTests: it reads the round mirror and nothing else).
--
-- Live-safe: a new schema and a new table nobody uses yet.

CREATE SCHEMA platform;

CREATE TABLE platform.portal (
    id         boolean PRIMARY KEY DEFAULT true CHECK (id),
    name       text NOT NULL CHECK (name ~ '^[a-z][a-z0-9]{1,31}$'),
    stamped_at timestamptz NOT NULL DEFAULT now()
);

INSERT INTO platform.portal (name) VALUES (coalesce(nullif(current_setting('platform.portal', true), ''), 'sunwin'));

CREATE FUNCTION platform.portal_is_written_once() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    RAISE EXCEPTION 'the database''s portal is written once: % refused', TG_OP
        USING ERRCODE = 'check_violation', CONSTRAINT = TG_NAME;
END
$$;

CREATE TRIGGER trg_portal_written_once
    BEFORE UPDATE OR DELETE ON platform.portal
    FOR EACH ROW EXECUTE FUNCTION platform.portal_is_written_once();

CREATE TRIGGER trg_portal_never_truncated
    BEFORE TRUNCATE ON platform.portal
    FOR EACH STATEMENT EXECUTE FUNCTION platform.portal_is_written_once();

GRANT USAGE ON SCHEMA platform TO platform_app, backoffice_app;
GRANT SELECT ON platform.portal TO platform_app, backoffice_app;
