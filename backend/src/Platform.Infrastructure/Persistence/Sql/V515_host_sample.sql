-- V515: the data lifecycle lane — the admin's page "Máy chủ" (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15; the owner, 2026-11-27): what the
-- machine is doing, a sample a minute.
--
-- deploy/scripts/host-sample.py, the deploy user's cron every minute, measures what only the host sees — CPU, memory, swap, load, network,
-- disk I/O, every container, the busiest processes (their names only: never a command line, an environment or a path) — and leaves ONE
-- JSON object a sample, as a file in a directory the worker mounts read-only. The script never reaches the database. The worker's
-- HostSampleService reads each new file strictly and writes it as the runtime role, through ONE function: it may EXECUTE
-- report.record_host_sample and nothing else here. The function belongs to a NOLOGIN role of its own, host_sampler, which may insert into
-- this table and do nothing else (V512's pattern).
--
-- The key is the instant the script took the sample: the same file read twice — a worker restarted, two at once over a deploy — is one
-- row. The function refuses an instant more than five minutes ahead of the database's own clock (the same machine's: a sample from the
-- future would stand as the newest for good) or older than the seven days the table keeps.
--
-- Seven days, then gone: the data retention's fourth table (V504's pattern), deleted by its own SECURITY DEFINER function of
-- retention_pruner, which refuses a cutoff inside the seven days. Read by the admin's page as backoffice_app.
-- Live-safe: a new role, table and functions, grants, and report.retention_run's family CHECK widened (an ACCESS EXCLUSIVE lock on that
-- table of a few rows for a moment: only the 05:15 pass writes it); no lock a running round holds.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'host_sampler') THEN
        CREATE ROLE host_sampler;
    END IF;

    -- A member of host_sampler could write samples the script never took; host_sampler — or retention_pruner, given more here — a member
    -- of anything could do more than this file says. Refused loudly, never revoked silently (V504, V512).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member IN ('host_sampler'::regrole, 'retention_pruner'::regrole)
        OR m.roleid IN ('host_sampler'::regrole, 'retention_pruner'::regrole);

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'host_sampler and retention_pruner must not be members of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE host_sampler NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

CREATE TABLE report.host_sample (
    -- The instant the script took the sample (the host's clock — the database's machine): the key.
    taken_at                    timestamptz NOT NULL PRIMARY KEY,
    -- The database's clock when the worker wrote it.
    written_at                  timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- What CPU and the rates are averaged over: the minute since the script's previous run, or one second without one.
    window_ms                   integer     NOT NULL,
    cores                       smallint    NOT NULL,
    -- CPU in use, the whole machine's, in thousandths of a core (8,000 on eight cores all busy).
    cpu_milli                   integer     NOT NULL,
    -- /proc/meminfo, in bytes: MemTotal, MemAvailable, SwapTotal, SwapFree.
    memory_bytes                bigint      NOT NULL,
    memory_available_bytes      bigint      NOT NULL,
    swap_bytes                  bigint      NOT NULL,
    swap_free_bytes             bigint      NOT NULL,
    -- /proc/loadavg, in hundredths.
    load1_hundredths            integer     NOT NULL,
    load5_hundredths            integer     NOT NULL,
    load15_hundredths           integer     NOT NULL,
    uptime_seconds              bigint      NOT NULL,
    processes                   integer     NOT NULL,
    zombies                     integer     NOT NULL,
    -- The interface of the default route, and its bytes a second; NULL, the three, when it could not be told — never a 0.
    net_interface               text,
    net_rx_bytes_per_second     bigint,
    net_tx_bytes_per_second     bigint,
    -- The whole disks' bytes read and written a second; NULL, the two, when there was none to read.
    disk_read_bytes_per_second  bigint,
    disk_write_bytes_per_second bigint,
    -- Every container docker knows: [{"name", "state", "cpu_milli", "memory_bytes"}] — NULL when docker could not be asked in time
    -- (never an empty list that reads as "none runs"). Read strictly by the worker before it comes here.
    containers                  jsonb,
    -- The busiest processes, one line for each name in each container: [{"name", "container", "count", "cpu_milli", "memory_bytes"}].
    top                         jsonb       NOT NULL,
    CONSTRAINT ck_host_sample_window CHECK (window_ms BETWEEN 500 AND 600000),
    CONSTRAINT ck_host_sample_cpu CHECK (cores BETWEEN 1 AND 1024 AND cpu_milli BETWEEN 0 AND cores * 1000),
    CONSTRAINT ck_host_sample_memory CHECK (memory_bytes > 0 AND memory_available_bytes BETWEEN 0 AND memory_bytes),
    CONSTRAINT ck_host_sample_swap CHECK (swap_bytes >= 0 AND swap_free_bytes BETWEEN 0 AND swap_bytes),
    CONSTRAINT ck_host_sample_load CHECK (load1_hundredths >= 0 AND load5_hundredths >= 0 AND load15_hundredths >= 0),
    CONSTRAINT ck_host_sample_processes CHECK (uptime_seconds >= 0 AND processes >= 0 AND zombies BETWEEN 0 AND processes),
    -- A group is NULL whole or measured whole. The IS NOT NULLs are not idle: a CHECK passes on NULL (V512).
    CONSTRAINT ck_host_sample_network CHECK (
        (net_interface IS NULL AND net_rx_bytes_per_second IS NULL AND net_tx_bytes_per_second IS NULL)
        OR (net_interface IS NOT NULL AND net_rx_bytes_per_second IS NOT NULL AND net_tx_bytes_per_second IS NOT NULL
            AND net_interface ~ '^[a-zA-Z0-9_.:@-]{1,15}$' AND net_rx_bytes_per_second >= 0 AND net_tx_bytes_per_second >= 0)),
    CONSTRAINT ck_host_sample_disk_io CHECK (
        (disk_read_bytes_per_second IS NULL AND disk_write_bytes_per_second IS NULL)
        OR (disk_read_bytes_per_second IS NOT NULL AND disk_write_bytes_per_second IS NOT NULL
            AND disk_read_bytes_per_second >= 0 AND disk_write_bytes_per_second >= 0)),
    CONSTRAINT ck_host_sample_containers CHECK (
        containers IS NULL OR (jsonb_typeof(containers) = 'array' AND jsonb_array_length(containers) <= 200)),
    CONSTRAINT ck_host_sample_top CHECK (jsonb_typeof(top) = 'array' AND jsonb_array_length(top) <= 20)
);

GRANT USAGE ON SCHEMA report TO host_sampler;
-- Every column but the one the row takes from the database itself (written_at); the conflict on the key and RETURNING read taken_at.
GRANT INSERT (taken_at, window_ms, cores, cpu_milli, memory_bytes, memory_available_bytes, swap_bytes, swap_free_bytes, load1_hundredths,
    load5_hundredths, load15_hundredths, uptime_seconds, processes, zombies, net_interface, net_rx_bytes_per_second,
    net_tx_bytes_per_second, disk_read_bytes_per_second, disk_write_bytes_per_second, containers, top) ON report.host_sample TO host_sampler;
GRANT SELECT (taken_at) ON report.host_sample TO host_sampler;

-- Writes one sample; true when it is new, false when a sample of that instant is there already (the same file read again: nothing
-- changes). An instant five minutes ahead of the database's clock, or older than the seven days kept, is refused (22023); anything the
-- table's CHECKs refuse is the table's own error. Either way, nothing is written.
CREATE FUNCTION report.record_host_sample(
    p_taken_at                    timestamptz,
    p_window_ms                   integer,
    p_cores                       smallint,
    p_cpu_milli                   integer,
    p_memory_bytes                bigint,
    p_memory_available_bytes      bigint,
    p_swap_bytes                  bigint,
    p_swap_free_bytes             bigint,
    p_load1_hundredths            integer,
    p_load5_hundredths            integer,
    p_load15_hundredths           integer,
    p_uptime_seconds              bigint,
    p_processes                   integer,
    p_zombies                     integer,
    p_net_interface               text,
    p_net_rx_bytes_per_second     bigint,
    p_net_tx_bytes_per_second     bigint,
    p_disk_read_bytes_per_second  bigint,
    p_disk_write_bytes_per_second bigint,
    p_containers                  jsonb,
    p_top                         jsonb)
    RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    added boolean;
BEGIN
    IF p_taken_at IS NULL OR p_taken_at > clock_timestamp() + interval '5 minutes' OR p_taken_at < clock_timestamp() - interval '7 days' THEN
        RAISE EXCEPTION 'report.record_host_sample: a sample of % is not of the last seven days (the database says %)', p_taken_at, clock_timestamp()
            USING ERRCODE = '22023';
    END IF;

    WITH added_row AS (
        INSERT INTO report.host_sample AS s (taken_at, window_ms, cores, cpu_milli, memory_bytes, memory_available_bytes, swap_bytes,
                                             swap_free_bytes, load1_hundredths, load5_hundredths, load15_hundredths, uptime_seconds,
                                             processes, zombies, net_interface, net_rx_bytes_per_second, net_tx_bytes_per_second,
                                             disk_read_bytes_per_second, disk_write_bytes_per_second, containers, top)
        VALUES (p_taken_at, p_window_ms, p_cores, p_cpu_milli, p_memory_bytes, p_memory_available_bytes, p_swap_bytes, p_swap_free_bytes,
                p_load1_hundredths, p_load5_hundredths, p_load15_hundredths, p_uptime_seconds, p_processes, p_zombies, p_net_interface,
                p_net_rx_bytes_per_second, p_net_tx_bytes_per_second, p_disk_read_bytes_per_second, p_disk_write_bytes_per_second,
                p_containers, p_top)
        ON CONFLICT (taken_at) DO NOTHING
        RETURNING s.taken_at)
    SELECT EXISTS (SELECT FROM added_row) INTO added;
    RETURN added;
END
$$;

ALTER FUNCTION report.record_host_sample(timestamptz, integer, smallint, integer, bigint, bigint, bigint, bigint, integer, integer, integer,
    bigint, integer, integer, text, bigint, bigint, bigint, bigint, jsonb, jsonb) OWNER TO host_sampler;
REVOKE ALL ON FUNCTION report.record_host_sample(timestamptz, integer, smallint, integer, bigint, bigint, bigint, bigint, integer, integer,
    integer, bigint, integer, integer, text, bigint, bigint, bigint, bigint, jsonb, jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION report.record_host_sample(timestamptz, integer, smallint, integer, bigint, bigint, bigint, bigint, integer, integer,
    integer, bigint, integer, integer, text, bigint, bigint, bigint, bigint, jsonb, jsonb) TO platform_app;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- Seven days, then gone: the data retention's fourth table (V504's pattern).
-- ---------------------------------------------------------------------------------------------------------------------------------

GRANT USAGE ON SCHEMA report TO retention_pruner;
GRANT SELECT, DELETE ON report.host_sample TO retention_pruner;

-- Deletes up to p_batch samples taken before p_before, the oldest first, and says how many; counts them all instead, deleting none, when
-- p_count_only. Fewer than p_batch: nothing more is due now.
CREATE FUNCTION report.prune_host_sample(p_before timestamptz, p_batch integer, p_count_only boolean) RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    counted bigint;
BEGIN
    IF p_before IS NULL OR p_before > clock_timestamp() - interval '7 days' THEN
        RAISE EXCEPTION 'report.prune_host_sample: the samples are kept 7 days, and % is inside them', p_before
            USING ERRCODE = '22023';
    END IF;
    IF p_batch IS NULL OR p_batch < 1 OR p_batch > 5000 THEN
        RAISE EXCEPTION 'report.prune_host_sample: a batch of 1 to 5000 rows, not %', p_batch
            USING ERRCODE = '22023';
    END IF;
    IF p_count_only IS NULL THEN
        RAISE EXCEPTION 'report.prune_host_sample: count or delete, not neither' USING ERRCODE = '22023';
    END IF;

    -- One predicate for the count and the deletion; the oldest first, along the key.
    WITH due AS (SELECT s.taken_at
                   FROM report.host_sample AS s
                  WHERE s.taken_at < p_before
                  ORDER BY s.taken_at
                  LIMIT CASE WHEN p_count_only THEN NULL ELSE p_batch END),
         gone AS (DELETE FROM report.host_sample AS s
                   USING due
                   WHERE NOT p_count_only AND s.taken_at = due.taken_at
                  RETURNING 1)
    SELECT CASE WHEN p_count_only THEN (SELECT count(*) FROM due) ELSE (SELECT count(*) FROM gone) END
      INTO counted;
    RETURN counted;
END
$$;

ALTER FUNCTION report.prune_host_sample(timestamptz, integer, boolean) OWNER TO retention_pruner;
REVOKE ALL ON FUNCTION report.prune_host_sample(timestamptz, integer, boolean) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION report.prune_host_sample(timestamptz, integer, boolean) TO platform_app;

-- A pass of the new table is a row of report.retention_run like the others'.
ALTER TABLE report.retention_run
    DROP CONSTRAINT ck_retention_run_family,
    ADD CONSTRAINT ck_retention_run_family CHECK (family IN ('chat_message', 'live_round', 'lode_sheet_fetch', 'host_sample'));

-- The admin's page "Máy chủ" reads it, as the page "Bảo trì" reads report.host_check (V512).
GRANT SELECT ON report.host_sample TO backoffice_app;
