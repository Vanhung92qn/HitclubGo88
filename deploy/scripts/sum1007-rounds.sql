-- For deploy/scripts/sum1007.mjs: every big name with a settled big entry in today's business day (from 00:00 Vietnam, as
-- the top counts it), and the rounds of those entries with each round's rake: { "<display name>": [{ "sid", "bp" }, …] }.
-- Read-only. Run with psql -A -t -q, its output written to ~/probe/rounds.json.
WITH d AS (SELECT (date_trunc('day', now() AT TIME ZONE 'Asia/Ho_Chi_Minh') AT TIME ZONE 'Asia/Ho_Chi_Minh') AS from_utc)
SELECT coalesce(json_object_agg(dn, sids), '{}'::json) FROM (
  SELECT p.display_name AS dn, jsonb_agg(DISTINCT jsonb_build_object('sid', r.sid, 'bp', r.rake_bp)) AS sids
    FROM game.crowd_chunk c
    JOIN game.round r ON r.id = c.round_id AND r.status = 3 AND r.settled_at >= (SELECT from_utc FROM d)
    JOIN identity.player p ON p.id = c.identity_ids[1]
   WHERE c.big GROUP BY p.display_name) s;
