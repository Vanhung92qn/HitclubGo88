-- V512: the data lifecycle lane, step 14 (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, §12): what the VPS's nightly maintenance saw.
--
-- deploy/scripts/maintenance.sh measures what only the host sees — the disk Docker keeps its data on; what Docker's images, containers,
-- volumes and build cache hold — removes the exited one-off containers labelled platform.scratch=1, and hands what it saw, ONE JSON
-- object on stdin, to the worker's command host-report. The script never reaches the database itself: no password is in it nor in
-- the crontab (the lead, 2026-11-26). The worker writes the row as the runtime role, through ONE function: it may EXECUTE
-- report.record_host_check and nothing else here. The function belongs to a NOLOGIN role of its own, host_reporter, which may insert
-- into this table and do nothing else; it stamps the row with the database's own clock and the database's own size — neither is the
-- script's to say.
--
-- Read by the admin's page "Bảo trì" (step 15, backoffice_app). One row a night: nothing deletes it.
-- Live-safe: a new role, a new table, a new function and grants; no lock a running round holds.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'host_reporter') THEN
        CREATE ROLE host_reporter;
    END IF;

    -- A member of host_reporter could write rows the script never measured; host_reporter a member of anything could do more than
    -- this file says. Refused loudly, never revoked silently (as V504 does for retention_pruner).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'host_reporter'::regrole OR m.roleid = 'host_reporter'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'host_reporter must not be a member of any role, nor have members: %', offending;
    END IF;

    -- pg_database_size() wants CONNECT on the database it measures (or pg_read_all_stats): said here rather than left to PUBLIC's.
    EXECUTE format('GRANT CONNECT ON DATABASE %I TO host_reporter', current_database());
END
$$;

ALTER ROLE host_reporter NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

CREATE TABLE report.host_check (
    id                            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The database's clock when the row was written: never the script's.
    checked_at                    timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- A dry run removed nothing: `removed` says what it would have.
    dry_run                       boolean     NOT NULL,
    -- The filesystem Docker keeps its data on (docker info: DockerRootDir), in bytes as df tells them: its size, what is used, what
    -- anyone but root may still use. NULL, the three, when it could not be measured — never a 0 for "not known".
    disk_bytes                    bigint,
    disk_used_bytes               bigint,
    disk_free_bytes               bigint,
    -- docker system df, in Docker's own rounded words (four digits): what the images, the containers' writable layers, the local
    -- volumes and the build cache hold, and how much of the build cache BuildKit could give back. NULL, the five, when it could not
    -- be measured.
    images_bytes                  bigint,
    containers_bytes              bigint,
    volumes_bytes                 bigint,
    build_cache_bytes             bigint,
    build_cache_reclaimable_bytes bigint,
    -- pg_database_size() of this database, read by the function that wrote the row.
    db_bytes                      bigint      NOT NULL,
    -- The containers the script removed (a dry run: would have): exited, labelled platform.scratch=1, ended more than 7 days before.
    removed                       text[]      NOT NULL,
    -- What could not be measured: 'disk', 'docker'; 'containers' when the labelled containers could not be listed or read — none was
    -- removed then, and whether any was due is not known (never an empty list that reads as "nothing was due").
    unmeasured                    text[]      NOT NULL,
    -- The commit of the checkout the script ran from, or NULL when git could not say.
    revision                      text,
    -- A group is NULL whole or measured whole. The IS NOT NULLs are not idle: a CHECK passes on NULL, and `used >= 0` of a NULL used is
    -- NULL — without them, a disk measured in part would pass.
    CONSTRAINT ck_host_check_disk CHECK (
        (disk_bytes IS NULL AND disk_used_bytes IS NULL AND disk_free_bytes IS NULL)
        OR (disk_bytes IS NOT NULL AND disk_used_bytes IS NOT NULL AND disk_free_bytes IS NOT NULL
            AND disk_bytes > 0 AND disk_used_bytes BETWEEN 0 AND disk_bytes AND disk_free_bytes BETWEEN 0 AND disk_bytes - disk_used_bytes)),
    CONSTRAINT ck_host_check_docker CHECK (
        (images_bytes IS NULL AND containers_bytes IS NULL AND volumes_bytes IS NULL AND build_cache_bytes IS NULL
            AND build_cache_reclaimable_bytes IS NULL)
        OR (images_bytes IS NOT NULL AND containers_bytes IS NOT NULL AND volumes_bytes IS NOT NULL AND build_cache_bytes IS NOT NULL
            AND build_cache_reclaimable_bytes IS NOT NULL
            AND images_bytes >= 0 AND containers_bytes >= 0 AND volumes_bytes >= 0 AND build_cache_bytes >= 0
            AND build_cache_reclaimable_bytes BETWEEN 0 AND build_cache_bytes)),
    -- What is NULL is what was not measured, and the other way round: each name once (as many names as groups left NULL, and 'containers'
    -- when it is there).
    CONSTRAINT ck_host_check_unmeasured CHECK (
        unmeasured <@ ARRAY['disk', 'docker', 'containers']::text[]
        AND array_position(unmeasured, NULL) IS NULL
        AND ('disk' = ANY (unmeasured)) = (disk_bytes IS NULL)
        AND ('docker' = ANY (unmeasured)) = (images_bytes IS NULL)
        AND cardinality(unmeasured) = (CASE WHEN disk_bytes IS NULL THEN 1 ELSE 0 END) + (CASE WHEN images_bytes IS NULL THEN 1 ELSE 0 END)
                                      + (CASE WHEN 'containers' = ANY (unmeasured) THEN 1 ELSE 0 END)),
    -- The labelled containers not listed: none was removed.
    CONSTRAINT ck_host_check_removed CHECK (
        cardinality(removed) <= 100 AND array_position(removed, NULL) IS NULL
        AND (NOT ('containers' = ANY (unmeasured)) OR cardinality(removed) = 0)),
    CONSTRAINT ck_host_check_revision CHECK (revision IS NULL OR revision ~ '^[0-9a-f]{40}$'),
    CONSTRAINT ck_host_check_db CHECK (db_bytes > 0)
);

GRANT USAGE ON SCHEMA report TO host_reporter;
-- Every column but the two the row takes from the database itself (id, checked_at); RETURNING reads back what the worker prints.
GRANT INSERT (dry_run, disk_bytes, disk_used_bytes, disk_free_bytes, images_bytes, containers_bytes, volumes_bytes, build_cache_bytes,
    build_cache_reclaimable_bytes, db_bytes, removed, unmeasured, revision) ON report.host_check TO host_reporter;
GRANT SELECT (id, checked_at, db_bytes) ON report.host_check TO host_reporter;

-- Writes one row of what the script saw, and says its id, its instant and the database's size. A NULL where the table wants a value,
-- or anything its CHECKs refuse, is the table's own error: nothing is written.
CREATE FUNCTION report.record_host_check(
    p_dry_run                       boolean,
    p_disk_bytes                    bigint,
    p_disk_used_bytes               bigint,
    p_disk_free_bytes               bigint,
    p_images_bytes                  bigint,
    p_containers_bytes              bigint,
    p_volumes_bytes                 bigint,
    p_build_cache_bytes             bigint,
    p_build_cache_reclaimable_bytes bigint,
    p_removed                       text[],
    p_unmeasured                    text[],
    p_revision                      text)
    RETURNS TABLE (id bigint, checked_at timestamptz, db_bytes bigint)
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO report.host_check AS h (dry_run, disk_bytes, disk_used_bytes, disk_free_bytes, images_bytes, containers_bytes,
                                        volumes_bytes, build_cache_bytes, build_cache_reclaimable_bytes, db_bytes, removed, unmeasured,
                                        revision)
    VALUES (p_dry_run, p_disk_bytes, p_disk_used_bytes, p_disk_free_bytes, p_images_bytes, p_containers_bytes, p_volumes_bytes,
            p_build_cache_bytes, p_build_cache_reclaimable_bytes, pg_database_size(current_database()), p_removed, p_unmeasured,
            p_revision)
    RETURNING h.id, h.checked_at, h.db_bytes
$$;

ALTER FUNCTION report.record_host_check(boolean, bigint, bigint, bigint, bigint, bigint, bigint, bigint, bigint, text[], text[], text)
    OWNER TO host_reporter;
REVOKE ALL ON FUNCTION report.record_host_check(boolean, bigint, bigint, bigint, bigint, bigint, bigint, bigint, bigint, text[], text[], text)
    FROM PUBLIC;
GRANT EXECUTE ON FUNCTION report.record_host_check(boolean, bigint, bigint, bigint, bigint, bigint, bigint, bigint, bigint, text[], text[], text)
    TO platform_app;

-- The admin's page "Bảo trì" reads it (step 15), as the "Vận hành" page reads report.reconcile_run (V212).
GRANT SELECT ON report.host_check TO backoffice_app;
