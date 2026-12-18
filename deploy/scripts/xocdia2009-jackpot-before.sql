-- Before deploying V803 and V804 (Xóc Đĩa 2009's jackpot "Hũ Phụng", its Phoenix room 9 alone; the lead approved the plan 2026-12-18):
-- whether the portal's database is what V803 was written for, and what it would read. Read-only. Run on each portal with psql -x (one row):
--   pool_2009          2009's row in game.jackpot_pool: 0 (V803 inserts it; a row there stops the migrator on its key, nothing changed)
--   pops_2009          2009's rows in game.jackpot_pop: 0 (nothing asks or pops 2009 before V803)
--   rule_pops          pops by a game's rule (origin 2), every game: information (V774 measured hitclub 0, go88 2)
--   rule_pops_not_100  of those, not Tài Xỉu's: 0 (V774's CHECK refuses them; V803 drops it and adds it widened to 2009)
--   rule_check_is_v774 ck_jackpot_pop_rule_game is V774's own: true (V803 replaces exactly that one)
--   slot_columns       game.xocdia_round's slot1..slot4: 0 (V803 adds them)
--   v802_applied       20261225100200 (V802, the house rooms' guests) in the migrations' history: true (V803 follows it)
--   v803_applied       20261225100300 (V803) there: false (true: deployed already, nothing to check)
--   phoenix_rounds     2009's room 9 rounds by status: information (V804 validates the cells' CHECK over them: none has cells before V803)
--   verdict            'go'; 'none' (V803 is applied already); or 'STOP: …' naming what is not as V803 expects — tell the lane, deploy nothing
WITH facts AS (
         SELECT (SELECT count(*) FROM game.jackpot_pool WHERE game_id = 2009) AS pool_2009,
                (SELECT count(*) FROM game.jackpot_pop WHERE game_id = 2009) AS pops_2009,
                (SELECT count(*) FROM game.jackpot_pop WHERE origin = 2) AS rule_pops,
                (SELECT count(*) FROM game.jackpot_pop WHERE origin = 2 AND game_id <> 100) AS rule_pops_not_100,
                coalesce((SELECT pg_get_constraintdef(c.oid) = 'CHECK (((origin = 1) OR (game_id = 100)))'
                            FROM pg_constraint AS c
                           WHERE c.conrelid = 'game.jackpot_pop'::regclass AND c.conname = 'ck_jackpot_pop_rule_game'), false) AS rule_check_is_v774,
                (SELECT count(*) FROM information_schema.columns
                  WHERE table_schema = 'game' AND table_name = 'xocdia_round' AND column_name IN ('slot1', 'slot2', 'slot3', 'slot4')) AS slot_columns,
                EXISTS (SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261225100200_XocDiaSevenGatesBotSettings') AS v802_applied,
                EXISTS (SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261225100300_XocDiaSevenGatesJackpot') AS v803_applied,
                coalesce((SELECT string_agg(format('status %s: %s', r.status, r.n), ', ' ORDER BY r.status)
                            FROM (SELECT status, count(*) AS n FROM game.xocdia_round WHERE game_id = 2009 AND room = 9 GROUP BY status) AS r),
                         'none') AS phoenix_rounds)
SELECT facts.*,
       CASE WHEN facts.v803_applied THEN 'none: V803 is applied already'
            WHEN NOT facts.v802_applied THEN 'STOP: V802 is not applied (deploy the house rooms'' guests first)'
            WHEN facts.pool_2009 <> 0 THEN 'STOP: 2009 has a pool already'
            WHEN facts.pops_2009 <> 0 THEN 'STOP: 2009 has pops already'
            WHEN facts.rule_pops_not_100 <> 0 THEN 'STOP: a pop by a rule of another game than 100'
            WHEN NOT facts.rule_check_is_v774 THEN 'STOP: ck_jackpot_pop_rule_game is not V774''s'
            WHEN facts.slot_columns <> 0 THEN 'STOP: game.xocdia_round has slot columns already'
            ELSE 'go' END AS verdict
  FROM facts;
