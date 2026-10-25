-- Pruning the outbox (P7 ops, 2026-10-13): a delivered message is deleted once it is older than a retention, by the
-- worker on a timer and by its one-shot command (outbox-prune). outbox.message was the biggest table of production —
-- 151 MB, 329,000 rows after 29 hours of bots — and nothing reads a delivered row: the relay claims and marks pending
-- rows only (processed_at IS NULL), the monitor and the reconciliation count pending rows only.
--
-- The runtime role still cannot DELETE: it is every host's (api, gamehost, worker), and a DELETE grant would let any of
-- them lose a message not yet delivered — a balance never pushed, a consumer never told. It may only EXECUTE
-- outbox.prune_delivered, a SECURITY DEFINER function that deletes what this file says may go and nothing else:
--   * only a DELIVERED row (processed_at IS NOT NULL): one the relay will never claim again (it claims processed_at IS
--     NULL, and marks a row WHERE processed_at IS NULL); one being marked in a transaction not yet committed is still
--     undelivered to every other reader, this function included                                              (WHERE)
--   * only one delivered longer ago than the retention it is given — and that retention is one hour at the least  (RAISE)
--   * in a bounded batch (10,000 rows at the most): one short transaction a call; the caller loops            (RAISE + LIMIT)
-- The function belongs to a NOLOGIN role of its own that can read and delete outbox.message and nothing else — as the
-- ledger's definer functions belong to ledger_definer (V002), never to the role that runs migrations.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'outbox_pruner') THEN
        CREATE ROLE outbox_pruner;
    END IF;

    -- A member of outbox_pruner could delete any message; outbox_pruner a member of anything could do more than this file
    -- says. Refused loudly, never revoked silently (as V002 does for its roles).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'outbox_pruner'::regrole OR m.roleid = 'outbox_pruner'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'outbox_pruner must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE outbox_pruner NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

GRANT USAGE ON SCHEMA outbox TO outbox_pruner;
GRANT SELECT, DELETE ON outbox.message TO outbox_pruner;

-- Deletes up to `batch` delivered messages delivered longer ago than `retention`, the oldest ids first; returns how many
-- it deleted. Fewer than `batch`: nothing more is due now.
CREATE FUNCTION outbox.prune_delivered(retention interval, batch integer) RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    deleted integer;
BEGIN
    IF retention IS NULL OR retention < interval '1 hour' THEN
        RAISE EXCEPTION 'outbox.prune_delivered: a retention of one hour at the least, not %', retention
            USING ERRCODE = '22023';
    END IF;
    IF batch IS NULL OR batch < 1 OR batch > 10000 THEN
        RAISE EXCEPTION 'outbox.prune_delivered: a batch of 1 to 10000 rows, not %', batch
            USING ERRCODE = '22023';
    END IF;

    -- The oldest ids first: delivered rows long past the retention sit at the low end of the primary key, so the scan
    -- stops at the batch.
    DELETE FROM outbox.message AS m
     WHERE m.id IN (SELECT o.id
                      FROM outbox.message AS o
                     WHERE o.processed_at IS NOT NULL
                       AND o.processed_at < clock_timestamp() - retention
                     ORDER BY o.id
                     LIMIT batch);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    RETURN deleted;
END
$$;

ALTER FUNCTION outbox.prune_delivered(interval, integer) OWNER TO outbox_pruner;
REVOKE ALL ON FUNCTION outbox.prune_delivered(interval, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION outbox.prune_delivered(interval, integer) TO platform_app;
