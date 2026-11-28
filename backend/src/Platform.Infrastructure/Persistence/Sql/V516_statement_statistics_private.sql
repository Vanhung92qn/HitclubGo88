-- V516: the statement statistics are the owner's alone (docs/THIET-KE-VONG-DOI-DU-LIEU.md section 8 #11; the lead, 2026-11-29).
--
-- V503's CREATE EXTENSION pg_stat_statements kept the extension's own grants: SELECT on its two views (pg_stat_statements,
-- pg_stat_statements_info) and EXECUTE on the functions under them for PUBLIC. So every role of the cluster - the runtime role, the live
-- monitor's login (LiveMonitorReaderTests went red) - could read every statement's calls, times, rows and buffers, of every database and
-- every role: the text of another role's statements is hidden from it, the numbers are not. V503 meant them for the owner alone (docker
-- exec ... psql -U platform_owner).
--
-- This takes PUBLIC's privileges away from every object of the extension, whatever its version names them: the views, and the functions,
-- which a SELECT * FROM pg_stat_statements(true) reaches without the view. The reset function had none for PUBLIC already. Nothing is
-- granted to anyone: the owner, a superuser, needs no grant. Grants and revokes only: no table touched, no lock a running round holds.
--
-- An ALTER EXTENSION pg_stat_statements UPDATE (a newer version in a newer image) runs the extension's own scripts, which grant PUBLIC
-- again on what they recreate: run this file's two blocks again after one (docs/VAN-HANH.md section 6.1). The second block refuses to
-- commit while PUBLIC holds anything of the extension, or while the extension is not there to look at.
DO $$
DECLARE
    member record;
BEGIN
    FOR member IN
        SELECT d.classid, d.objid
          FROM pg_depend AS d
          JOIN pg_extension AS e ON e.oid = d.refobjid
         WHERE d.refclassid = 'pg_extension'::regclass AND d.deptype = 'e' AND e.extname = 'pg_stat_statements'
           AND d.classid IN ('pg_class'::regclass, 'pg_proc'::regclass)
         ORDER BY d.classid, d.objid
    LOOP
        IF member.classid = 'pg_class'::regclass THEN
            EXECUTE format('REVOKE ALL ON TABLE %s FROM PUBLIC', member.objid::regclass);
        ELSE
            EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', member.objid::regprocedure);
        END IF;
    END LOOP;
END
$$;

DO $$
DECLARE
    seen integer;
    left_over text;
BEGIN
    -- What PUBLIC holds on each member: an ACL left NULL is the default one, which for a function is EXECUTE for PUBLIC.
    SELECT count(*),
           string_agg(DISTINCT coalesce(c.oid::regclass::text, p.oid::regprocedure::text), ', ') FILTER (WHERE a.grantee = 0)
      INTO seen, left_over
      FROM pg_depend AS d
      JOIN pg_extension AS e ON e.oid = d.refobjid
      LEFT JOIN pg_class AS c ON d.classid = 'pg_class'::regclass AND c.oid = d.objid
      LEFT JOIN pg_proc AS p ON d.classid = 'pg_proc'::regclass AND p.oid = d.objid
     CROSS JOIN LATERAL aclexplode(coalesce(c.relacl, acldefault('r', c.relowner), p.proacl, acldefault('f', p.proowner))) AS a
     WHERE d.refclassid = 'pg_extension'::regclass AND d.deptype = 'e' AND e.extname = 'pg_stat_statements'
       AND d.classid IN ('pg_class'::regclass, 'pg_proc'::regclass);

    IF seen = 0 THEN
        RAISE EXCEPTION 'V516: pg_stat_statements has no view or function to look at (is V503 applied?)';
    END IF;
    IF left_over IS NOT NULL THEN
        RAISE EXCEPTION 'V516: PUBLIC still holds privileges on %', left_over;
    END IF;
END
$$;
