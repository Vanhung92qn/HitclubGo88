-- Live core lane (docs/THIET-KE-LIVE.md §4.7 (a)): the live monitor's own login role, read-only. V355; it applies after V354 by
-- its stamp (20261112170200). No money here, no ledger kind.
--
-- The upstream feeds only the newest socket of a token, so ONE process holds the seed's Sunwin sockets — the worker (the owner's
-- Q13 = A) —, and the live monitor's 305/306 tiles read the round mirror game.live_round instead of a socket of their own. It
-- reads that table and nothing else, through this role. Created WITHOUT a password, like every login role here (no secret in a
-- migration): the migrator sets one from the VPS .env (LIVE_MONITOR_DB_PASSWORD) on every run — or clears it when that is not
-- set, and then the role cannot log in.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'live_monitor_reader') THEN
        CREATE ROLE live_monitor_reader;
    END IF;

    -- Both directions (CLAUDE.md §3.3): a member of it would borrow its rights, and it, a member of another role, would borrow
    -- that role's — a dashboard's login borrowing platform_app's could move money. Refused loudly, never revoked silently (V030).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'live_monitor_reader'::regrole OR m.roleid = 'live_monitor_reader'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'live_monitor_reader must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

-- Lowered explicitly, even if it already existed (CLAUDE.md §3.3). One poller: a few connections. Read-only by default, and every
-- statement bounded: a stuck dashboard must never hold a lock or a transaction.
ALTER ROLE live_monitor_reader LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT
    CONNECTION LIMIT 3;
-- Its settings are exactly these, whatever the role held before (a role outlives a database: its settings are the cluster's).
ALTER ROLE live_monitor_reader RESET ALL;
ALTER ROLE live_monitor_reader SET default_transaction_read_only = on;
ALTER ROLE live_monitor_reader SET statement_timeout = '2s';
ALTER ROLE live_monitor_reader SET lock_timeout = '1s';
ALTER ROLE live_monitor_reader SET idle_in_transaction_session_timeout = '5s';

-- The round mirror, and only it. (Schema game's functions that PUBLIC may run are invoker functions — they run with these rights —
-- and its SECURITY DEFINER ones are granted by name, none to PUBLIC: LiveMonitorReaderTests holds both.)
GRANT USAGE ON SCHEMA game TO live_monitor_reader;
GRANT SELECT ON game.live_round TO live_monitor_reader;
