-- Before deploying V802 (Xóc Đĩa 2009's guests in its house rooms; games 9 and 14 emptied — the owner's ticket of 2026-12-18, step D, the
-- lead's option A): what the version V802 would make takes of the crowd's names, on this portal's own settings. Read-only. Run on each
-- portal with psql -x (one row):
--   placed_now      the seats' and guests' share in the standing version (the newest not cancelled)
--   freed_9_14      what games 9 and 14 hold now, emptied by V802 (repository HitclubGo88 hosts neither)
--   added_2009      what 2009's row takes: 32 seat names for 10 minutes, 575 guests for 15
--   placed_after    the share after V802 (CrowdUses.MostPlaced: at most 0.5)
--   verdict         'go'; 'STOP' (V802 would stop the migrator, nothing changed — tell the lane); or 'none' (the standing version has a row
--                   for 2009 already: V802 makes no version)
-- The arithmetic is CrowdUses.Share's, and V802's own guard: a place holds Size × 20 ÷ stay minutes names, out of the reserve less the
-- big names (CrowdBigNames.PerMille, 10 ‰); hidden games count as well. Racers (CrowdUses.Placeable) are not changed by V802.
WITH standing AS (
         SELECT v.version, v.reserve, v.reserve * (1 - 10 / 1000.0) AS drawable
           FROM game.bot_settings_version AS v
          WHERE v.version = (SELECT max(s.version) FROM game.bot_settings_version AS s
                              WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version))),
     rows_now AS (
         SELECT g.game_id, g.seats_size * 20 / g.seats_stay + g.guests_size * 20 / g.guests_stay AS names
           FROM game.bot_game_settings AS g JOIN standing ON g.version = standing.version),
     shares AS (
         SELECT sum(r.names) / standing.drawable AS placed_now,
                coalesce(sum(r.names) FILTER (WHERE r.game_id IN (9, 14)), 0) / standing.drawable AS freed_9_14,
                (32 * 20 / 10.0 + 575 * 20 / 15.0) / standing.drawable AS added_2009,
                bool_or(r.game_id = 2009) AS has_2009
           FROM rows_now AS r, standing
          GROUP BY standing.drawable)
SELECT standing.version AS standing_version, standing.reserve,
       round(shares.placed_now, 4) AS placed_now, round(shares.freed_9_14, 4) AS freed_9_14, round(shares.added_2009, 4) AS added_2009,
       round(shares.placed_now - shares.freed_9_14 + shares.added_2009, 4) AS placed_after,
       CASE WHEN shares.has_2009 THEN 'none: the standing version has a row for 2009 already'
            WHEN shares.placed_now - shares.freed_9_14 + shares.added_2009 > 0.5 THEN 'STOP'
            ELSE 'go' END AS verdict
  FROM standing CROSS JOIN shares;
