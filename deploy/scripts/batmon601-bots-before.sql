-- Before deploying V985 (Bát Môn 601's guests; games 404, 415 and 501 emptied — ticket 10 of 2026-12-26): what the version V985 would make
-- takes of the crowd's names, on this portal's own settings. Read-only. Run on each portal with psql -x (one row):
--   placed_now         the seats' and guests' share in the standing version (the newest not cancelled)
--   freed_404_415_501  what those three games hold now, emptied by V985 (repository HitclubGo88 hosts none)
--   added_601          what 601's row takes: 600 guests for 15 minutes
--   placed_after       the share after V985 (CrowdUses.MostPlaced: at most 0.5), before any other ticket's version
--   verdict            'go'; 'STOP' (V985 would stop the migrator, nothing changed — tell the lane); or 'none' (the standing version has a
--                      row for 601 already: V985 makes no version)
-- The arithmetic is CrowdUses.Share's, and V985's own guard: a place holds Size × 20 ÷ stay minutes names, out of the reserve less the
-- big names (CrowdBigNames.PerMille, 10 ‰); hidden games count as well.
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
                coalesce(sum(r.names) FILTER (WHERE r.game_id IN (404, 415, 501)), 0) / standing.drawable AS freed_404_415_501,
                (600 * 20 / 15.0) / standing.drawable AS added_601,
                bool_or(r.game_id = 601) AS has_601
           FROM rows_now AS r, standing
          GROUP BY standing.drawable)
SELECT standing.version AS standing_version, standing.reserve,
       round(shares.placed_now, 4) AS placed_now, round(shares.freed_404_415_501, 4) AS freed_404_415_501, round(shares.added_601, 4) AS added_601,
       round(shares.placed_now - shares.freed_404_415_501 + shares.added_601, 4) AS placed_after,
       CASE WHEN shares.has_601 THEN 'none: the standing version has a row for 601 already'
            WHEN shares.placed_now - shares.freed_404_415_501 + shares.added_601 > 0.5 THEN 'STOP'
            ELSE 'go' END AS verdict
  FROM standing CROSS JOIN shares;
