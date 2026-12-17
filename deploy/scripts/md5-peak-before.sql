-- Before deploying V773 (Tài Xỉu MD5 at its peak, its virtual top; Phiếu B M4, 2026-12-18): what the version V773 would make takes of
-- the crowd's names, on this portal's own settings. Read-only. Run on each portal with psql -x (one row):
--   placed_after    the seats' and guests' share with 2100's guests at 2,000 for 20 minutes (CrowdUses.MostPlaced: at most 0.5)
--   placeable_after the share no virtual top races, with 2100's 20 racers (CrowdUses.LeastPlaceable: at least 0.5)
--   verdict         'go', or 'STOP' (a host would refuse V773's version whole and keep the one before; tell the lane)
-- md5_* is game 2100's row in the standing version (the newest not cancelled); guests_as_v771 / top_as_v771 false means the owner
-- changed that group by hand since V771, and V773 keeps it (a NOTICE in the migrator's log says so; both false: no version at all).
-- The arithmetic is CrowdUses.Share and CrowdUses.Placeable's: a place holds Size × 20 ÷ stay minutes names, racers their number, each
-- out of the reserve less the big names (CrowdBigNames.PerMille, 10 ‰); hidden games count as well.
WITH standing AS (
         SELECT v.version, v.reserve, v.reserve * (1 - 10 / 1000.0) AS drawable
           FROM game.bot_settings_version AS v
          WHERE v.version = (SELECT max(s.version) FROM game.bot_settings_version AS s
                              WHERE NOT EXISTS (SELECT 1 FROM game.bot_settings_cancel AS c WHERE c.version = s.version))),
     md5 AS (
         SELECT g.guests_size, g.guests_stay, g.racers, g.top_on, g.leader_least, g.leader_most,
                g.guests_size = 150 AND g.guests_stay = 15 AS guests_as_v771,
                g.racers = 0 AND g.top_on IS NULL AND g.leader_least IS NULL AND g.leader_most IS NULL AS top_as_v771
           FROM game.bot_game_settings AS g JOIN standing ON g.version = standing.version
          WHERE g.game_id = 2100),
     rows_after AS (
         SELECT g.seats_size, g.seats_stay,
                CASE WHEN g.game_id = 2100 AND md5.guests_as_v771 THEN 2000 ELSE g.guests_size END AS guests_size,
                CASE WHEN g.game_id = 2100 AND md5.guests_as_v771 THEN 20 ELSE g.guests_stay END AS guests_stay,
                CASE WHEN g.game_id = 2100 AND md5.top_as_v771 THEN 20 ELSE g.racers END AS racers,
                g.guests_size AS guests_now, g.guests_stay AS guests_stay_now
           FROM game.bot_game_settings AS g JOIN standing ON g.version = standing.version LEFT JOIN md5 ON true),
     shares AS (
         SELECT sum(r.seats_size * 20 / r.seats_stay + r.guests_now * 20 / r.guests_stay_now) / standing.drawable AS placed_now,
                sum(r.seats_size * 20 / r.seats_stay + r.guests_size * 20 / r.guests_stay) / standing.drawable AS placed_after,
                exp(sum(ln(greatest(1e-12, 1 - least(1, r.racers / standing.drawable))))) AS placeable_after
           FROM rows_after AS r, standing
          GROUP BY standing.drawable)
SELECT standing.version AS standing_version, standing.reserve,
       md5.guests_size AS md5_guests, md5.guests_stay AS md5_stay, md5.racers AS md5_racers, md5.top_on AS md5_top_on,
       md5.leader_least AS md5_leader_least, md5.leader_most AS md5_leader_most, md5.guests_as_v771, md5.top_as_v771,
       round(shares.placed_now, 4) AS placed_now, round(shares.placed_after, 4) AS placed_after,
       round(shares.placeable_after, 4) AS placeable_after,
       CASE WHEN md5.guests_size IS NULL THEN 'STOP: no row for 2100 (V771 not applied?)'
            WHEN shares.placed_after > 0.5 OR shares.placeable_after < 0.5 THEN 'STOP'
            ELSE 'go' END AS verdict
  FROM standing CROSS JOIN shares LEFT JOIN md5 ON true;
